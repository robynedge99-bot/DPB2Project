#nullable enable
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using ForbiddenRitesMarketApp.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ForbiddenRitesMarketApp.Services
{
    public sealed class Trade2SearchResponse
    {
        public string QueryId { get; set; } = string.Empty;
        public List<string> ResultIds { get; set; } = new();
        public int Total { get; set; }
        public int Complexity { get; set; }
    }

    public sealed class Trade2PriceCheckStatFilter
    {
        public string Id { get; set; } = string.Empty;
        public double Min { get; set; }
    }

    public sealed class Trade2PriceCheckResult
    {
        public bool Success { get; set; }
        public string QueryId { get; set; } = string.Empty;
        public int TotalMatches { get; set; }
        public int ListingCount { get; set; }
        public double FirstFloorEx { get; set; }
        public double SecondFloorEx { get; set; }
        public double ThirdFloorEx { get; set; }
        public double MedianEx { get; set; }
        public bool RateLimited { get; set; }
        public double RetryAfterSeconds { get; set; }
        public string Error { get; set; } = string.Empty;
    }

    /// <summary>
    /// Authenticated GGG /api/trade2 client synced with WebView2 session cookies (POESESSID / cf_clearance).
    /// Handles PoE2's securable (Instant Buyout) search, batched fetch (10/req), hideout_token extraction,
    /// and PoE2 object-based mod descriptions with [Tag|Label] markup stripping.
    /// </summary>
    public sealed class Trade2Client
    {
        private static readonly Regex MarkupRegex = new(@"\[[^|\]]+\|([^\]]+)\]", RegexOptions.Compiled);
        private static readonly Regex FirstIntRegex = new(@"(\d+)", RegexOptions.Compiled);

        private readonly Trade2RateLimiter _limiter = new();
        private readonly object _httpLock = new();
        private HttpClient? _sharedHttp;
        private string _poeSessId = string.Empty;
        private string _cfClearance = string.Empty;
        private string _userAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

        public bool HasSessionCookie => !string.IsNullOrWhiteSpace(_poeSessId);
        public string PoeSessId => _poeSessId;
        public string CfClearance => _cfClearance;
        public string UserAgent => _userAgent;
        public Trade2RateLimiter RateLimiter => _limiter;

        public void UpdateSessionCookies(string poeSessId, string cfClearance = "", string userAgent = "")
        {
            lock (_httpLock)
            {
                _poeSessId = poeSessId?.Trim() ?? string.Empty;
                _cfClearance = cfClearance?.Trim() ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(userAgent))
                    _userAgent = userAgent.Trim();
                // Reset shared client so new cookies/UA take effect cleanly (socket pool stays healthy).
                _sharedHttp = null;
            }
        }

        private HttpClient GetOrCreateHttpClient()
        {
            lock (_httpLock)
            {
                if (_sharedHttp != null)
                    return _sharedHttp;

                var cookies = new CookieContainer();
                var uri = new Uri("https://www.pathofexile.com");
                if (!string.IsNullOrWhiteSpace(_poeSessId))
                    cookies.Add(uri, new Cookie("POESESSID", _poeSessId));
                if (!string.IsNullOrWhiteSpace(_cfClearance))
                    cookies.Add(uri, new Cookie("cf_clearance", _cfClearance));

                var handler = new SocketsHttpHandler
                {
                    UseCookies = true,
                    CookieContainer = cookies,
                    PooledConnectionLifetime = TimeSpan.FromMinutes(10)
                };
                var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
                client.DefaultRequestHeaders.UserAgent.ParseAdd(_userAgent);
                client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
                _sharedHttp = client;
                return client;
            }
        }

        public async Task<Trade2SearchResponse> SearchSecurableAsync(
            string league,
            EquippedSlotSnapshot slot,
            int charLevel,
            int maxExaltBudget,
            LiveCharacterSnapshot? character = null,
            int? maxGoldFee = null,
            CancellationToken ct = default,
            double? maxDivineBudget = null,
            double divineToExaltRate = 380.0)
        {
            bool useWeighted = HasSessionCookie && character != null;
            var payload = BuildSecurablePayload(slot, charLevel, maxExaltBudget, character, maxGoldFee, useWeighted, maxDivineBudget, divineToExaltRate);

            try
            {
                return await ExecuteSearchAsync(league, payload, ct);
            }
            catch (InvalidOperationException ex) when (useWeighted && ex.Message.Contains("HTTP 400"))
            {
                // Fallback to lean 2-filter 'and' query if GGG complexity cap rejects weighted query
                var leanPayload = BuildSecurablePayload(slot, charLevel, maxExaltBudget, character, maxGoldFee, useWeighted: false, maxDivineBudget, divineToExaltRate);
                return await ExecuteSearchAsync(league, leanPayload, ct);
            }
        }

        private async Task<Trade2SearchResponse> ExecuteSearchAsync(string league, JObject payload, CancellationToken ct, TimeSpan? maxLimiterWait = null)
        {
            if (maxLimiterWait.HasValue)
            {
                bool ok = await _limiter.TryAcquireTurnAsync("trade-search-request-limit", maxLimiterWait.Value, ct).ConfigureAwait(false);
                if (!ok)
                    throw new InvalidOperationException("Trade2 search HTTP 429: Rate limiter window near capacity (fast fail)");
            }
            else
            {
                await _limiter.WaitTurnAsync("trade-search-request-limit", ct);
            }

            var client = GetOrCreateHttpClient();
            string url = $"https://www.pathofexile.com/api/trade2/search/poe2/{Uri.EscapeDataString(league)}";
            using var content = new StringContent(payload.ToString(Formatting.None), Encoding.UTF8, "application/json");
            using var resp = await client.PostAsync(url, content, ct);
            _limiter.RecordResponse("trade-search-request-limit", resp.Headers, (int)resp.StatusCode);

            string body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
                throw new InvalidOperationException($"Trade2 search HTTP {(int)resp.StatusCode}: {body[..Math.Min(250, body.Length)]}");

            var json = JObject.Parse(body);
            var ids = json["result"]?.ToObject<List<string>>() ?? new List<string>();
            return new Trade2SearchResponse
            {
                QueryId = json["id"]?.ToString() ?? string.Empty,
                ResultIds = ids,
                Total = json["total"]?.Value<int>() ?? ids.Count,
                Complexity = json["complexity"]?.Value<int>() ?? 0
            };
        }

        /// <summary>
        /// Executes an arbitrary Trade2 search payload using the synced WebView2 session cookies
        /// and rate limiter, then fetches up to <paramref name="limit"/> raw GGG entries.
        /// </summary>
        public async Task<JObject> ExecuteRawQueryAndFetchAsync(
            string league,
            JObject queryPayload,
            int limit = 5,
            CancellationToken ct = default)
        {
            var search = await ExecuteSearchAsync(league, queryPayload, ct);
            var ids = search.ResultIds.Take(Math.Clamp(limit, 1, 10)).ToList();
            var rawEntries = new JArray();

            if (ids.Count > 0)
            {
                await _limiter.WaitTurnAsync("trade-fetch-request-limit", ct);
                var client = GetOrCreateHttpClient();
                string url = $"https://www.pathofexile.com/api/trade2/fetch/{string.Join(",", ids)}?query={Uri.EscapeDataString(search.QueryId)}";
                using var resp = await client.GetAsync(url, ct);
                _limiter.RecordResponse("trade-fetch-request-limit", resp.Headers, (int)resp.StatusCode);

                string body = await resp.Content.ReadAsStringAsync(ct);
                if (!resp.IsSuccessStatusCode)
                    throw new InvalidOperationException($"Trade2 fetch HTTP {(int)resp.StatusCode}: {body[..Math.Min(250, body.Length)]}");

                var json = JObject.Parse(body);
                if (json["result"] is JArray arr)
                    rawEntries = arr;
            }

            return new JObject
            {
                ["id"] = search.QueryId,
                ["total"] = search.Total,
                ["authenticated"] = HasSessionCookie,
                ["result"] = rawEntries
            };
        }

        /// <summary>
        /// Performs a Tier 3 2nd/3rd-floor price check for a found Unique or Rare item,
        /// trimming Rare stat filters to at most the top 3 value-driving affixes (with automatic
        /// fallback to 2 or 0 filters if GGG returns HTTP 400).
        /// </summary>
        public async Task<Trade2PriceCheckResult> PriceCheckItemAsync(
            string league,
            string itemName,
            string baseType,
            string rarity,
            string category,
            int itemLevel,
            IReadOnlyList<Trade2PriceCheckStatFilter>? statFilters,
            EconomyRateService? rates,
            int limit = 6,
            CancellationToken ct = default)
        {
            if (_limiter.IsRateLimited)
            {
                return new Trade2PriceCheckResult
                {
                    Success = false,
                    RateLimited = true,
                    RetryAfterSeconds = _limiter.GetBlockedRemainingSeconds(),
                    Error = "Rate limited"
                };
            }

            bool isUnique = string.Equals(rarity, "Unique", StringComparison.OrdinalIgnoreCase);
            var trimmedFilters = isUnique
                ? new List<Trade2PriceCheckStatFilter>()
                : (statFilters ?? Array.Empty<Trade2PriceCheckStatFilter>())
                    .Where(f => !string.IsNullOrWhiteSpace(f.Id))
                    .Take(3)
                    .ToList();

            Trade2SearchResponse? search = null;
            int[] filterCaps = isUnique ? new[] { 0 } : new[] { trimmedFilters.Count, 0 };
            int lastCap = -1;

            foreach (int cap in filterCaps)
            {
                if (cap == lastCap) continue;
                lastCap = cap;

                var payload = BuildPriceCheckPayload(itemName, baseType, isUnique, category, itemLevel, trimmedFilters.Take(cap).ToList());
                try
                {
                    search = await ExecuteSearchAsync(league, payload, ct, TimeSpan.FromSeconds(2.5));
                    break;
                }
                catch (InvalidOperationException ex) when (ex.Message.Contains("HTTP 429"))
                {
                    return new Trade2PriceCheckResult
                    {
                        Success = false,
                        RateLimited = true,
                        RetryAfterSeconds = Math.Max(15.0, _limiter.GetBlockedRemainingSeconds()),
                        Error = ex.Message
                    };
                }
                catch (InvalidOperationException ex) when (ex.Message.Contains("HTTP 400") && cap > 0)
                {
                    // Retry with fewer stat filters
                    continue;
                }
            }

            if (search == null)
            {
                return new Trade2PriceCheckResult
                {
                    Success = false,
                    Error = "Search failed"
                };
            }

            if (search.ResultIds.Count == 0)
            {
                return new Trade2PriceCheckResult
                {
                    Success = true,
                    QueryId = search.QueryId,
                    TotalMatches = search.Total,
                    ListingCount = 0
                };
            }

            List<Trade2ListingItem> listings;
            try
            {
                listings = await FetchListingsAsync(search.QueryId, search.ResultIds, Math.Clamp(limit, 3, 10), ct);
            }
            catch (InvalidOperationException ex) when (ex.Message.Contains("HTTP 429"))
            {
                return new Trade2PriceCheckResult
                {
                    Success = false,
                    QueryId = search.QueryId,
                    TotalMatches = search.Total,
                    RateLimited = true,
                    RetryAfterSeconds = Math.Max(15.0, _limiter.GetBlockedRemainingSeconds()),
                    Error = ex.Message
                };
            }

            var rateSvc = rates ?? new EconomyRateService();
            var pricesEx = listings
                .Where(l => l.PriceAmount > 0)
                .Select(l => rateSvc.ToExaltedOrbs(l.PriceAmount, l.PriceCurrency))
                .Where(p => p > 0 && !double.IsNaN(p) && !double.IsInfinity(p))
                .OrderBy(p => p)
                .ToList();

            if (pricesEx.Count == 0)
            {
                return new Trade2PriceCheckResult
                {
                    Success = true,
                    QueryId = search.QueryId,
                    TotalMatches = search.Total,
                    ListingCount = 0
                };
            }

            double firstFloor = pricesEx[0];
            double secondFloor = pricesEx.Count >= 2 ? pricesEx[1] : firstFloor;
            double thirdFloor = pricesEx.Count >= 3 ? pricesEx[2] : secondFloor;
            double median = pricesEx[pricesEx.Count / 2];

            return new Trade2PriceCheckResult
            {
                Success = true,
                QueryId = search.QueryId,
                TotalMatches = search.Total,
                ListingCount = pricesEx.Count,
                FirstFloorEx = Math.Round(firstFloor, 2),
                SecondFloorEx = Math.Round(secondFloor, 2),
                ThirdFloorEx = Math.Round(thirdFloor, 2),
                MedianEx = Math.Round(median, 2)
            };
        }

        private static JObject BuildPriceCheckPayload(
            string itemName,
            string baseType,
            bool isUnique,
            string category,
            int itemLevel,
            IReadOnlyList<Trade2PriceCheckStatFilter> statFilters)
        {
            var typeFilters = new JObject();
            if (!string.IsNullOrWhiteSpace(category))
                typeFilters["category"] = new JObject { ["option"] = category };
            if (isUnique)
                typeFilters["rarity"] = new JObject { ["option"] = "unique" };
            else
                typeFilters["rarity"] = new JObject { ["option"] = "rare" };

            var miscFilters = new JObject
            {
                ["corrupted"] = new JObject { ["option"] = "false" },
                ["mirrored"] = new JObject { ["option"] = "false" }
            };
            if (!isUnique && itemLevel > 0)
                miscFilters["ilvl"] = new JObject { ["min"] = Math.Max(1, itemLevel - 10) };

            var filtersObj = new JObject
            {
                ["type_filters"] = new JObject { ["filters"] = typeFilters },
                ["misc_filters"] = new JObject { ["filters"] = miscFilters }
            };

            var andFilters = new JArray();
            foreach (var sf in statFilters)
            {
                andFilters.Add(new JObject
                {
                    ["id"] = sf.Id,
                    ["value"] = new JObject { ["min"] = Math.Max(1, Math.Floor(sf.Min)) }
                });
            }

            var queryObj = new JObject
            {
                ["status"] = new JObject { ["option"] = "securable" },
                ["stats"] = new JArray
                {
                    new JObject { ["type"] = "and", ["filters"] = andFilters }
                },
                ["filters"] = filtersObj
            };

            if (isUnique && !string.IsNullOrWhiteSpace(itemName))
                queryObj["name"] = itemName;
            else if (isUnique && !string.IsNullOrWhiteSpace(baseType))
                queryObj["type"] = baseType;

            return new JObject
            {
                ["query"] = queryObj,
                ["sort"] = new JObject { ["price"] = "asc" }
            };
        }

        public static JObject BuildQuery(
            EquippedSlotSnapshot slot,
            int charLevel,
            int maxExaltBudget,
            LiveCharacterSnapshot? character = null,
            int? maxGoldFee = null,
            bool useWeighted = false,
            double? maxDivineBudget = null,
            double divineToExaltRate = 380.0)
            => BuildSecurablePayload(slot, charLevel, maxExaltBudget, character, maxGoldFee, useWeighted, maxDivineBudget, divineToExaltRate);

        private static bool IsMartialWeaponCategory(string cat)
        {
            string c = (cat ?? string.Empty).Trim().ToLowerInvariant();
            return c == "weapon.bow" ||
                   c == "weapon.crossbow" ||
                   c == "weapon.warstaff" ||
                   c == "weapon.twomace" ||
                   c == "weapon.onemace" ||
                   c == "weapon.twosword" ||
                   c == "weapon.onesword" ||
                   c == "weapon.twoaxe" ||
                   c == "weapon.oneaxe" ||
                   c == "weapon.spear" ||
                   c == "weapon.flail" ||
                   c == "weapon.dagger" ||
                   c == "weapon.claw";
        }

        private static JObject BuildSecurablePayload(
            EquippedSlotSnapshot slot,
            int charLevel,
            int maxExaltBudget,
            LiveCharacterSnapshot? character,
            int? maxGoldFee,
            bool useWeighted,
            double? maxDivineBudget = null,
            double divineToExaltRate = 380.0)
        {
            slot ??= new EquippedSlotSnapshot();
            string tradeCategory = slot.TradeCategory ?? string.Empty;

            var reqFilters = new JObject
            {
                ["lvl"] = new JObject { ["max"] = Math.Max(1, charLevel) }
            };
            if (!tradeCategory.StartsWith("accessory.", StringComparison.OrdinalIgnoreCase))
            {
                if (slot.MaxUsableStr > 0) reqFilters["str"] = new JObject { ["max"] = slot.MaxUsableStr };
                if (slot.MaxUsableDex > 0) reqFilters["dex"] = new JObject { ["max"] = slot.MaxUsableDex };
                if (slot.MaxUsableInt > 0) reqFilters["int"] = new JObject { ["max"] = slot.MaxUsableInt };
            }

            JObject priceFilter;
            if (maxDivineBudget.HasValue && maxDivineBudget.Value > 0)
            {
                int divEquivCeiling = Math.Max(1, (int)Math.Ceiling(maxDivineBudget.Value * Math.Max(1.0, divineToExaltRate)));
                int combinedCeiling = maxExaltBudget <= 0
                    ? divEquivCeiling
                    : Math.Max(maxExaltBudget, divEquivCeiling);
                priceFilter = new JObject { ["max"] = combinedCeiling };
            }
            else
            {
                int exMax = maxDivineBudget.HasValue && maxDivineBudget.Value == 0
                    ? Math.Max(0, maxExaltBudget)
                    : Math.Max(1, maxExaltBudget);
                priceFilter = new JObject
                {
                    ["option"] = "exalted",
                    ["max"] = exMax
                };
            }

            var tradeFilters = new JObject
            {
                ["collapse"] = new JObject { ["option"] = "true" },
                ["price"] = priceFilter
            };
            if (maxGoldFee.HasValue && maxGoldFee.Value > 0)
                tradeFilters["fee"] = new JObject { ["max"] = maxGoldFee.Value };

            var typeFilterFields = new JObject
            {
                ["rarity"] = new JObject { ["option"] = "rare" }
            };
            if (!string.IsNullOrWhiteSpace(tradeCategory))
                typeFilterFields["category"] = new JObject { ["option"] = tradeCategory.Trim() };

            var filtersObj = new JObject
            {
                ["type_filters"] = new JObject
                {
                    ["filters"] = typeFilterFields
                },
                ["req_filters"] = new JObject { ["filters"] = reqFilters },
                ["misc_filters"] = new JObject
                {
                    ["filters"] = new JObject
                    {
                        ["corrupted"] = new JObject { ["option"] = "false" },
                        ["mirrored"] = new JObject { ["option"] = "false" }
                    }
                },
                ["trade_filters"] = new JObject { ["filters"] = tradeFilters }
            };

            var eqFilters = new JObject();
            if (tradeCategory.Equals("weapon.sceptre", StringComparison.OrdinalIgnoreCase) && slot.RequiredMinSpirit > 0)
                eqFilters["spirit"] = new JObject { ["min"] = slot.RequiredMinSpirit };
            else if (tradeCategory.Equals("armour.chest", StringComparison.OrdinalIgnoreCase) && character != null)
            {
                bool prefersEs = character.ActiveStatWeights == null ||
                                 character.ActiveStatWeights.Count == 0 ||
                                 character.ActiveStatWeights.ContainsKey("EnergyShield");
                if (prefersEs && character.Intelligence >= 60)
                    eqFilters["es"] = new JObject { ["min"] = charLevel >= 40 ? 150 : 80 };
            }

            if (character?.ActiveSlotMinGates != null)
            {
                string gateKey = tradeCategory.ToLowerInvariant() switch
                {
                    "armour.chest" => "BodyArmour",
                    "armour.boots" => "Boots",
                    "armour.gloves" => "Gloves",
                    "armour.focus" => "Focus",
                    "armour.helmet" => "Helmet",
                    "armour.shield" => "Shield",
                    "armour.quiver" => "Quiver",
                    "weapon.wand" => "Wand",
                    "weapon.staff" => "Staff",
                    "weapon.sceptre" => "Sceptre",
                    "weapon.bow" => "Bow",
                    "weapon.crossbow" => "Crossbow",
                    "weapon.warstaff" => "Quarterstaff",
                    "weapon.twomace" => "TwoHandMace",
                    "weapon.onemace" => "OneHandMace",
                    "weapon.twosword" => "TwoHandSword",
                    "weapon.onesword" => "OneHandSword",
                    "weapon.twoaxe" => "TwoHandAxe",
                    "weapon.oneaxe" => "OneHandAxe",
                    "weapon.spear" => "Spear",
                    _ => slot.SlotName
                };

                Dictionary<string, double>? gates = null;
                if (!string.IsNullOrWhiteSpace(gateKey))
                    character.ActiveSlotMinGates.TryGetValue(gateKey, out gates);
                if (gates == null && gateKey.EndsWith("Mace", StringComparison.OrdinalIgnoreCase))
                    character.ActiveSlotMinGates.TryGetValue("Mace", out gates);
                if (gates == null && gateKey.EndsWith("Sword", StringComparison.OrdinalIgnoreCase))
                    character.ActiveSlotMinGates.TryGetValue("Sword", out gates);
                if (gates == null && gateKey.EndsWith("Axe", StringComparison.OrdinalIgnoreCase))
                    character.ActiveSlotMinGates.TryGetValue("Axe", out gates);

                if (gates != null)
                {
                    if (gates.TryGetValue("EnergyShield", out double minEs) && minEs > 0)
                    {
                        int curMin = eqFilters["es"]?["min"]?.Value<int>() ?? 0;
                        if ((int)Math.Floor(minEs) > curMin)
                            eqFilters["es"] = new JObject { ["min"] = (int)Math.Floor(minEs) };
                    }
                    if (gates.TryGetValue("Armour", out double minAr) && minAr > 0)
                        eqFilters["ar"] = new JObject { ["min"] = (int)Math.Floor(minAr) };
                    if (gates.TryGetValue("Evasion", out double minEv) && minEv > 0)
                        eqFilters["ev"] = new JObject { ["min"] = (int)Math.Floor(minEv) };
                }
            }

            if (eqFilters.Count > 0)
                filtersObj["equipment_filters"] = new JObject { ["filters"] = eqFilters };

            var (statsArray, sortObj) = BuildSlotStatsAndSort(slot, character, useWeighted);

            return new JObject
            {
                ["query"] = new JObject
                {
                    ["status"] = new JObject { ["option"] = "securable" },
                    ["stats"] = statsArray,
                    ["filters"] = filtersObj
                },
                ["sort"] = sortObj
            };
        }

        private static (JArray stats, JObject sort) BuildSlotStatsAndSort(
            EquippedSlotSnapshot slot,
            LiveCharacterSnapshot? character,
            bool useWeighted)
        {
            string cat = (slot.TradeCategory ?? string.Empty).ToLowerInvariant();
            var profileWeights = character?.ActiveStatWeights;

            double GetW(string key, double fallback)
                => profileWeights != null && profileWeights.TryGetValue(key, out double v) ? v : fallback;
            bool HasPositiveW(string key)
                => profileWeights != null && profileWeights.TryGetValue(key, out double v) && v > 0;

            bool isAttackArchetype = profileWeights != null &&
                                     (HasPositiveW("AllAttack") ||
                                      HasPositiveW("ProjectileSkillGemLevel") ||
                                      HasPositiveW("MeleeSkillGemLevel") ||
                                      HasPositiveW("PhysicalDamage") ||
                                      HasPositiveW("AttackSpeed") ||
                                      HasPositiveW("ReloadSpeed"));
            bool isCasterArchetype = profileWeights == null ||
                                     profileWeights.Count == 0 ||
                                     HasPositiveW("AllSpell") ||
                                     HasPositiveW("ChaosSpell") ||
                                     HasPositiveW("MinionSkill") ||
                                     HasPositiveW("SpellDamage") ||
                                     HasPositiveW("CastSpeed");

            int penalty = character?.CombatZoneResPenalty ?? 20;
            int fireDef = character != null ? Math.Max(0, 75 + penalty - character.TotalFireRes) : 40;
            int coldDef = character != null ? Math.Max(0, 75 + penalty - character.TotalColdRes) : 20;
            int lightDef = character != null ? Math.Max(0, 75 + penalty - character.TotalLightningRes) : 40;

            if (useWeighted && character != null)
            {
                var wFilters = new JArray();
                void AddW(string id, double w)
                {
                    if (w > 0)
                        wFilters.Add(new JObject { ["id"] = id, ["value"] = new JObject { ["weight"] = w } });
                }

                bool anyResDeficit = fireDef > 0 || coldDef > 0 || lightDef > 0;
                double eleResW = anyResDeficit ? 3.2 : 1.0;

                if (IsMartialWeaponCategory(cat))
                {
                    AddW("explicit.stat_1509134228", GetW("PhysicalDamage", 3.5)); // #% increased Physical Damage
                    AddW("explicit.stat_210067635", GetW("AttackSpeed", 3.5));      // #% increased Attack Speed
                    if (cat == "weapon.bow" || cat == "weapon.crossbow")
                        AddW("explicit.stat_1202301673", HasPositiveW("ProjectileSkillGemLevel") ? GetW("ProjectileSkillGemLevel", 55.0) : GetW("AllAttack", 50.0));
                    if (HasPositiveW("CriticalStrikeChance"))
                        AddW("explicit.stat_587431675", GetW("CriticalStrikeChance", 2.5));
                    if (HasPositiveW("CriticalStrikeMultiplier") || HasPositiveW("CriticalMultiplier"))
                        AddW("explicit.stat_3556824919", Math.Max(GetW("CriticalStrikeMultiplier", 0.0), GetW("CriticalMultiplier", 2.2)));
                }
                else if (cat == "armour.quiver")
                {
                    AddW("explicit.stat_1202301673", HasPositiveW("ProjectileSkillGemLevel") ? GetW("ProjectileSkillGemLevel", 55.0) : GetW("AllAttack", 50.0));
                    AddW("explicit.stat_210067635", GetW("AttackSpeed", 3.5));
                    if (HasPositiveW("CriticalStrikeChance"))
                        AddW("explicit.stat_587431675", GetW("CriticalStrikeChance", 2.5));
                    if (HasPositiveW("CriticalStrikeMultiplier") || HasPositiveW("CriticalMultiplier"))
                        AddW("explicit.stat_3556824919", Math.Max(GetW("CriticalStrikeMultiplier", 0.0), GetW("CriticalMultiplier", 2.0)));
                    AddW("pseudo.pseudo_total_life", GetW("Life", 2.0));
                    if (HasPositiveW("Dexterity"))
                        AddW("pseudo.pseudo_total_dexterity", GetW("Dexterity", 1.2));
                }
                else if (cat == "weapon.sceptre")
                {
                    AddW("explicit.stat_2174054121", GetW("MinionSkill", 60.0)); // +Minion Skills
                    AddW("explicit.stat_3981240776", GetW("Spirit", 5.0));       // Spirit
                    if (HasPositiveW("AllSpell"))
                        AddW("explicit.stat_124131830", GetW("AllSpell", 30.0));
                }
                else if (cat.StartsWith("weapon.wand") || cat == "weapon.staff" || cat == "armour.focus")
                {
                    bool useChaos = profileWeights == null || profileWeights.Count == 0 || HasPositiveW("ChaosSpell") || HasPositiveW("ChaosDamage");
                    if (useChaos)
                        AddW("explicit.stat_4226189338", GetW("ChaosSpell", 90.0)); // +Chaos Spell
                    AddW("explicit.stat_124131830", GetW("AllSpell", 90.0));      // +All Spell
                    AddW("explicit.stat_2974417149", GetW("SpellDamage", 1.8));   // Spell Dmg
                    if (useChaos)
                        AddW("explicit.stat_736967255", GetW("ChaosDamage", 2.0)); // Chaos Dmg
                    AddW("explicit.stat_2891184298", GetW("CastSpeed", 3.4));     // Cast Speed
                    if (!useChaos && HasPositiveW("CriticalStrikeChance"))
                        AddW("explicit.stat_587431675", GetW("CriticalStrikeChance", 2.5));
                    if (cat == "armour.focus")
                    {
                        AddW("pseudo.pseudo_total_energy_shield", GetW("EnergyShield", 1.2));
                        AddW("pseudo.pseudo_total_elemental_resistance", eleResW);
                    }
                }
                else if (cat == "armour.shield")
                {
                    AddW("pseudo.pseudo_total_life", GetW("Life", 2.4));
                    AddW("pseudo.pseudo_total_elemental_resistance", eleResW);
                    AddW("pseudo.pseudo_total_chaos_resistance", GetW("ChaosResist", 1.8));
                    if (HasPositiveW("Strength"))
                        AddW("pseudo.pseudo_total_strength", GetW("Strength", 1.5));
                }
                else if (cat == "accessory.ring")
                {
                    if (isAttackArchetype && !isCasterArchetype)
                    {
                        AddW("explicit.stat_210067635", GetW("AttackSpeed", 5.0));   // Attack Speed
                        AddW("explicit.stat_1509134228", GetW("PhysicalDamage", 3.0));
                        if (HasPositiveW("Strength")) AddW("pseudo.pseudo_total_strength", GetW("Strength", 1.5));
                        if (HasPositiveW("Dexterity")) AddW("pseudo.pseudo_total_dexterity", GetW("Dexterity", 1.5));
                    }
                    else
                    {
                        AddW("explicit.stat_124131830", 140.0); // +1 All Spell Skills (ilvl 45+)
                        AddW("explicit.stat_2891184298", 8.0);  // Cast Speed
                        AddW("explicit.stat_736967255", 3.0);   // Chaos Dmg
                        AddW("explicit.stat_2974417149", 3.0);  // Spell Dmg
                    }
                    AddW("pseudo.pseudo_total_life", GetW("Life", 2.0));
                    AddW("pseudo.pseudo_total_elemental_resistance", eleResW);
                    AddW("pseudo.pseudo_total_chaos_resistance", GetW("ChaosResist", 2.0));
                }
                else if (cat == "accessory.amulet")
                {
                    bool isProjectileBuild = HasPositiveW("ProjectileSkillGemLevel") ||
                        (character.EquippedSlots?.Any(s => s != null && !string.IsNullOrWhiteSpace(s.TradeCategory) &&
                            (s.TradeCategory.Equals("weapon.bow", StringComparison.OrdinalIgnoreCase) ||
                             s.TradeCategory.Equals("weapon.crossbow", StringComparison.OrdinalIgnoreCase) ||
                             s.TradeCategory.Equals("weapon.wand", StringComparison.OrdinalIgnoreCase) ||
                             s.TradeCategory.Equals("armour.quiver", StringComparison.OrdinalIgnoreCase))) ?? false);

                    if (isAttackArchetype && !isCasterArchetype)
                    {
                        if (isProjectileBuild)
                        {
                            AddW("explicit.stat_1202301673", GetW("ProjectileSkillGemLevel", 110.0)); // +Projectile Skills
                        }
                        else if (HasPositiveW("MeleeSkillGemLevel") || HasPositiveW("AllAttack"))
                        {
                            AddW("explicit.stat_3482369889", HasPositiveW("MeleeSkillGemLevel") ? GetW("MeleeSkillGemLevel", 110.0) : GetW("AllAttack", 110.0)); // +Melee Skills
                        }
                        AddW("explicit.stat_587431675", GetW("CriticalStrikeChance", 3.0));
                        AddW("explicit.stat_3556824919", Math.Max(GetW("CriticalStrikeMultiplier", 0.0), GetW("CriticalMultiplier", 2.5)));
                        if (HasPositiveW("Strength")) AddW("pseudo.pseudo_total_strength", GetW("Strength", 1.5));
                        if (HasPositiveW("Dexterity")) AddW("pseudo.pseudo_total_dexterity", GetW("Dexterity", 1.5));
                    }
                    else
                    {
                        AddW("explicit.stat_124131830", 130.0);  // +Spell Skills
                        if (isProjectileBuild)
                            AddW("explicit.stat_1202301673", GetW("ProjectileSkillGemLevel", 110.0)); // +Projectile Skills
                        AddW("explicit.stat_2891184298", 5.0);   // Cast Speed
                        AddW("explicit.stat_2974417149", 2.0);   // Spell Dmg
                    }
                    AddW("explicit.stat_3981240776", GetW("Spirit", 4.5));   // Spirit
                    AddW("pseudo.pseudo_total_life", GetW("Life", 2.0));
                    if (HasPositiveW("EnergyShield") || character.Intelligence >= 60)
                        AddW("pseudo.pseudo_total_energy_shield", GetW("EnergyShield", 1.2));
                    AddW("pseudo.pseudo_total_elemental_resistance", eleResW);
                }
                else
                {
                    AddW("pseudo.pseudo_total_life", GetW("Life", 2.0));
                    AddW("pseudo.pseudo_total_elemental_resistance", eleResW);
                    AddW("pseudo.pseudo_total_chaos_resistance", GetW("ChaosResist", 1.8));
                    if (HasPositiveW("EnergyShield") || character.Intelligence >= 60)
                        AddW("pseudo.pseudo_total_energy_shield", GetW("EnergyShield", 1.2));
                    if (cat == "armour.boots")
                        AddW("explicit.stat_2250533757", GetW("MovementSpeed", 5.0)); // Movement Speed
                    if (cat == "armour.chest")
                        AddW("explicit.stat_3981240776", GetW("Spirit", 4.5)); // Spirit
                    if (cat == "armour.gloves" && isAttackArchetype && HasPositiveW("AttackSpeed"))
                        AddW("explicit.stat_210067635", GetW("AttackSpeed", 3.5)); // Attack Speed on Gloves
                    if (HasPositiveW("Strength"))
                        AddW("pseudo.pseudo_total_strength", GetW("Strength", 1.2));
                    if (HasPositiveW("Dexterity"))
                        AddW("pseudo.pseudo_total_dexterity", GetW("Dexterity", 1.2));
                }

                return (
                    new JArray { new JObject { ["type"] = "weight", ["filters"] = wFilters, ["value"] = new JObject { ["min"] = 40 } } },
                    new JObject { ["statgroup.0"] = "desc" }
                );
            }

            // Lean 2-filter 'and' query (always under GGG unauthenticated complexity cap)
            var andFilters = new JArray();
            if (cat == "weapon.bow" || cat == "weapon.crossbow")
            {
                andFilters.Add(new JObject { ["id"] = "explicit.stat_1509134228", ["value"] = new JObject { ["min"] = 40 } });
                andFilters.Add(new JObject { ["id"] = "explicit.stat_210067635", ["value"] = new JObject { ["min"] = 8 } });
            }
            else if (IsMartialWeaponCategory(cat))
            {
                andFilters.Add(new JObject { ["id"] = "explicit.stat_1509134228", ["value"] = new JObject { ["min"] = 40 } });
                andFilters.Add(new JObject { ["id"] = "explicit.stat_210067635", ["value"] = new JObject { ["min"] = 8 } });
            }
            else if (cat == "weapon.sceptre")
            {
                andFilters.Add(new JObject { ["id"] = "explicit.stat_3981240776", ["value"] = new JObject { ["min"] = 20 } });
                andFilters.Add(new JObject { ["id"] = "explicit.stat_2174054121", ["value"] = new JObject { ["min"] = 1 } });
            }
            else if (cat == "weapon.staff")
            {
                andFilters.Add(new JObject { ["id"] = "explicit.stat_124131830", ["value"] = new JObject { ["min"] = 1 } });
                andFilters.Add(new JObject { ["id"] = "explicit.stat_2974417149", ["value"] = new JObject { ["min"] = 30 } });
            }
            else if (cat.StartsWith("weapon.wand"))
            {
                bool useChaos = profileWeights == null || profileWeights.Count == 0 || HasPositiveW("ChaosSpell") || HasPositiveW("ChaosDamage");
                andFilters.Add(new JObject { ["id"] = useChaos ? "explicit.stat_4226189338" : "explicit.stat_124131830", ["value"] = new JObject { ["min"] = 1 } });
                andFilters.Add(new JObject { ["id"] = "explicit.stat_2974417149", ["value"] = new JObject { ["min"] = 25 } });
            }
            else if (cat == "armour.quiver")
            {
                andFilters.Add(new JObject { ["id"] = "explicit.stat_210067635", ["value"] = new JObject { ["min"] = 6 } });
                andFilters.Add(new JObject { ["id"] = "pseudo.pseudo_total_life", ["value"] = new JObject { ["min"] = 30 } });
            }
            else if (cat == "armour.boots")
            {
                andFilters.Add(new JObject { ["id"] = "explicit.stat_2250533757", ["value"] = new JObject { ["min"] = 15 } });
                andFilters.Add(new JObject { ["id"] = "pseudo.pseudo_total_elemental_resistance", ["value"] = new JObject { ["min"] = 25 } });
            }
            else if (!cat.StartsWith("weapon."))
            {
                andFilters.Add(new JObject { ["id"] = "pseudo.pseudo_total_elemental_resistance", ["value"] = new JObject { ["min"] = 30 } });
                andFilters.Add(new JObject { ["id"] = "pseudo.pseudo_total_life", ["value"] = new JObject { ["min"] = 50 } });
            }

            return (
                new JArray { new JObject { ["type"] = "and", ["filters"] = andFilters } },
                new JObject { ["price"] = "asc" }
            );
        }

        public async Task<Trade2SearchResponse> SearchTargetUniqueAsync(
            string league,
            string uniqueName,
            int charLevel,
            int maxExaltBudget,
            CancellationToken ct = default,
            int? maxGoldFee = null,
            double? maxDivineBudget = null,
            double divineToExaltRate = 380.0)
        {
            JObject priceFilter;
            if (maxDivineBudget.HasValue && maxDivineBudget.Value > 0)
            {
                int divEquivCeiling = Math.Max(1, (int)Math.Ceiling(maxDivineBudget.Value * Math.Max(1.0, divineToExaltRate)));
                int combinedCeiling = maxExaltBudget <= 0
                    ? divEquivCeiling
                    : Math.Max(maxExaltBudget, divEquivCeiling);
                priceFilter = new JObject { ["max"] = combinedCeiling };
            }
            else
            {
                int exMax = maxDivineBudget.HasValue && maxDivineBudget.Value == 0
                    ? Math.Max(0, maxExaltBudget)
                    : Math.Max(1, maxExaltBudget);
                priceFilter = new JObject { ["option"] = "exalted", ["max"] = exMax };
            }

            var tradeFilters = new JObject { ["price"] = priceFilter };
            if (maxGoldFee.HasValue && maxGoldFee.Value > 0)
                tradeFilters["fee"] = new JObject { ["max"] = maxGoldFee.Value };

            var payload = new JObject
            {
                ["query"] = new JObject
                {
                    ["name"] = uniqueName,
                    ["status"] = new JObject { ["option"] = "securable" },
                    ["stats"] = new JArray
                    {
                        new JObject { ["type"] = "and", ["filters"] = new JArray() }
                    },
                    ["filters"] = new JObject
                    {
                        ["req_filters"] = new JObject
                        {
                            ["filters"] = new JObject
                            {
                                ["lvl"] = new JObject { ["max"] = Math.Max(1, charLevel) }
                            }
                        },
                        ["trade_filters"] = new JObject
                        {
                            ["filters"] = tradeFilters
                        }
                    }
                },
                ["sort"] = new JObject { ["price"] = "asc" }
            };

            await _limiter.WaitTurnAsync("trade-search-request-limit", ct);

            var client = GetOrCreateHttpClient();
            string url = $"https://www.pathofexile.com/api/trade2/search/poe2/{Uri.EscapeDataString(league)}";
            using var content = new StringContent(payload.ToString(Formatting.None), Encoding.UTF8, "application/json");
            using var resp = await client.PostAsync(url, content, ct);
            _limiter.RecordResponse("trade-search-request-limit", resp.Headers, (int)resp.StatusCode);

            string body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
                throw new InvalidOperationException($"Trade2 unique search HTTP {(int)resp.StatusCode}: {body[..Math.Min(250, body.Length)]}");

            var json = JObject.Parse(body);
            var ids = json["result"]?.ToObject<List<string>>() ?? new List<string>();
            return new Trade2SearchResponse
            {
                QueryId = json["id"]?.ToString() ?? string.Empty,
                ResultIds = ids,
                Total = json["total"]?.Value<int>() ?? ids.Count,
                Complexity = json["complexity"]?.Value<int>() ?? 0
            };
        }

        public async Task<Trade2SearchResponse> SearchFlipTargetAsync(
            string league,
            FlipTarget target,
            int maxExaltBudget,
            int? maxGoldFee = null,
            CancellationToken ct = default)
        {
            var tradeFilters = new JObject
            {
                ["collapse"] = new JObject { ["option"] = "true" },
                ["price"] = new JObject
                {
                    ["option"] = "exalted",
                    ["max"] = Math.Max(1, maxExaltBudget)
                }
            };
            if (maxGoldFee.HasValue && maxGoldFee.Value > 0)
                tradeFilters["fee"] = new JObject { ["max"] = maxGoldFee.Value };

            var queryObj = new JObject
            {
                ["status"] = new JObject { ["option"] = "securable" },
                ["stats"] = new JArray
                {
                    new JObject { ["type"] = "and", ["filters"] = new JArray() }
                },
                ["filters"] = new JObject
                {
                    ["misc_filters"] = new JObject
                    {
                        ["filters"] = new JObject
                        {
                            ["corrupted"] = new JObject { ["option"] = "false" },
                            ["mirrored"] = new JObject { ["option"] = "false" }
                        }
                    },
                    ["trade_filters"] = new JObject { ["filters"] = tradeFilters }
                }
            };

            if (!string.IsNullOrWhiteSpace(target.Name))
                queryObj["name"] = target.Name;
            if (!string.IsNullOrWhiteSpace(target.BaseType))
                queryObj["type"] = target.BaseType;

            var payload = new JObject
            {
                ["query"] = queryObj,
                ["sort"] = new JObject { ["price"] = "asc" }
            };

            return await ExecuteSearchAsync(league, payload, ct);
        }

        public async Task<List<Trade2ListingItem>> FetchListingsAsync(
            string queryId,
            IEnumerable<string> itemIds,
            int maxToFetch = 30,
            CancellationToken ct = default)
        {
            var results = new List<Trade2ListingItem>();
            var idList = itemIds.Take(maxToFetch).ToList();
            if (idList.Count == 0) return results;

            var client = GetOrCreateHttpClient();
            for (int i = 0; i < idList.Count; i += 10)
            {
                var batch = idList.Skip(i).Take(10).ToList();
                await _limiter.WaitTurnAsync("trade-fetch-request-limit", ct);

                string url = $"https://www.pathofexile.com/api/trade2/fetch/{string.Join(",", batch)}?query={Uri.EscapeDataString(queryId)}";
                using var resp = await client.GetAsync(url, ct);
                _limiter.RecordResponse("trade-fetch-request-limit", resp.Headers, (int)resp.StatusCode);

                string body = await resp.Content.ReadAsStringAsync(ct);
                if (!resp.IsSuccessStatusCode)
                    throw new InvalidOperationException($"Trade2 fetch HTTP {(int)resp.StatusCode}: {body[..Math.Min(250, body.Length)]}");

                var json = JObject.Parse(body);
                if (json["result"] is not JArray arr) continue;

                foreach (var entry in arr.OfType<JObject>())
                {
                    var parsed = ParseListingEntry(entry);
                    if (parsed != null)
                        results.Add(parsed);
                }
            }

            return results;
        }

        public static Trade2ListingItem? ParseListingEntry(JObject entry)
        {
            var listing = entry["listing"] as JObject;
            var item = entry["item"] as JObject;
            if (listing == null || item == null) return null;

            var price = listing["price"] as JObject;
            var result = new Trade2ListingItem
            {
                Id = entry["id"]?.ToString() ?? item["id"]?.ToString() ?? string.Empty,
                Name = CleanMarkup(item["name"]?.ToString() ?? string.Empty),
                TypeLine = CleanMarkup(item["typeLine"]?.ToString() ?? string.Empty),
                BaseType = CleanMarkup(item["baseType"]?.ToString() ?? string.Empty),
                Rarity = item["rarity"]?.ToString() ?? "Rare",
                ItemLevel = item["ilvl"]?.Value<int>() ?? 0,
                Corrupted = item["corrupted"]?.Value<bool>() ?? false,
                PriceAmount = price?["amount"]?.Value<double>() ?? 0,
                PriceCurrency = price?["currency"]?.ToString() ?? "exalted",
                GoldFee = listing["fee"]?.Value<int>() ?? 0,
                HideoutToken = listing["hideout_token"]?.ToString() ?? string.Empty,
                SellerAccount = listing["account"]?["name"]?.ToString() ?? string.Empty,
                IndexedUtc = DateTime.TryParse(listing["indexed"]?.ToString(), out var dt) ? dt.ToUniversalTime() : DateTime.UtcNow
            };

            if (item["requirements"] is JArray reqs)
            {
                foreach (var r in reqs.OfType<JObject>())
                {
                    string rName = CleanMarkup(r["name"]?.ToString() ?? string.Empty);
                    int val = ExtractFirstInt(r["values"]);
                    if (rName.Equals("Level", StringComparison.OrdinalIgnoreCase)) result.ReqLevel = val;
                    else if (rName.Contains("Str", StringComparison.OrdinalIgnoreCase)) result.ReqStr = val;
                    else if (rName.Contains("Dex", StringComparison.OrdinalIgnoreCase)) result.ReqDex = val;
                    else if (rName.Contains("Int", StringComparison.OrdinalIgnoreCase)) result.ReqInt = val;
                }
            }

            var meta = new PobRawItemMetadata();
            var elemRanges = new List<string>();
            double apsVal = 0.0;
            double physAvgSum = 0.0;
            double elemAvgSum = 0.0;

            if (item["properties"] is JArray props)
            {
                foreach (var p in props.OfType<JObject>())
                {
                    string pName = CleanMarkup(p["name"]?.ToString() ?? string.Empty);
                    int val = ExtractFirstInt(p["values"]);
                    var allStrVals = ExtractAllValueStrings(p["values"]);

                    if (pName.Contains("Energy Shield", StringComparison.OrdinalIgnoreCase)) result.BaseEnergyShield = val;
                    else if (pName.Contains("Armour", StringComparison.OrdinalIgnoreCase)) result.BaseArmour = val;
                    else if (pName.Contains("Evasion", StringComparison.OrdinalIgnoreCase)) result.BaseEvasion = val;
                    else if (pName.Contains("Quality", StringComparison.OrdinalIgnoreCase)) meta.Quality = val;
                    else if (pName.Contains("Physical Damage", StringComparison.OrdinalIgnoreCase) && allStrVals.Count > 0)
                    {
                        meta.PhysicalDamage = string.Join(", ", allStrVals);
                        physAvgSum += SumAverageDamageRanges(allStrVals);
                    }
                    else if ((pName.Contains("Elemental Damage", StringComparison.OrdinalIgnoreCase) ||
                              pName.Contains("Fire Damage", StringComparison.OrdinalIgnoreCase) ||
                              pName.Contains("Cold Damage", StringComparison.OrdinalIgnoreCase) ||
                              pName.Contains("Lightning Damage", StringComparison.OrdinalIgnoreCase)) &&
                             allStrVals.Count > 0)
                    {
                        elemRanges.AddRange(allStrVals);
                        elemAvgSum += SumAverageDamageRanges(allStrVals);
                    }
                    else if ((pName.Contains("Critical Hit Chance", StringComparison.OrdinalIgnoreCase) ||
                              pName.Contains("Critical Strike Chance", StringComparison.OrdinalIgnoreCase)) &&
                             allStrVals.Count > 0)
                    {
                        meta.CriticalHitChance = allStrVals[0];
                    }
                    else if (pName.Contains("Attacks per Second", StringComparison.OrdinalIgnoreCase) && allStrVals.Count > 0)
                    {
                        meta.AttacksPerSecond = allStrVals[0];
                        double.TryParse(allStrVals[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out apsVal);
                    }
                }
            }

            if (elemRanges.Count > 0)
                meta.ElementalDamage = string.Join(", ", elemRanges);
            if (apsVal > 0)
            {
                if (physAvgSum > 0) meta.PhysicalDps = Math.Round(physAvgSum * apsVal, 1);
                if (elemAvgSum > 0) meta.ElementalDps = Math.Round(elemAvgSum * apsVal, 1);
            }

            if (item["sockets"] is JArray socketsArr && socketsArr.Count > 0)
            {
                var socketTokens = new List<string>();
                foreach (var s in socketsArr.OfType<JObject>())
                {
                    string attr = s["attr"]?.ToString() ?? string.Empty;
                    socketTokens.Add(string.IsNullOrWhiteSpace(attr) ? "S" : attr.Trim().ToUpperInvariant());
                }
                if (socketTokens.Count > 0)
                    meta.Sockets = string.Join(" ", socketTokens);
            }

            if (meta.Quality > 0 ||
                !string.IsNullOrWhiteSpace(meta.Sockets) ||
                !string.IsNullOrWhiteSpace(meta.PhysicalDamage) ||
                !string.IsNullOrWhiteSpace(meta.ElementalDamage) ||
                !string.IsNullOrWhiteSpace(meta.CriticalHitChance) ||
                !string.IsNullOrWhiteSpace(meta.AttacksPerSecond))
            {
                Trade2ListingMetadataCache.Register(result, meta);
            }

            foreach (string modField in new[] { "implicitMods", "enchantMods", "runeMods", "explicitMods", "desecratedMods", "fracturedMods" })
            {
                if (item[modField] is not JArray modArr) continue;
                foreach (var m in modArr)
                {
                    string? text = m is JObject mo ? mo["description"]?.ToString() : m.ToString();
                    text = CleanMarkup(text ?? string.Empty);
                    if (!string.IsNullOrWhiteSpace(text))
                        result.AllMods.Add(text);
                }
            }

            return result;
        }

        private static List<string> ExtractAllValueStrings(JToken? valuesToken)
        {
            var list = new List<string>();
            if (valuesToken is not JArray arr) return list;
            foreach (var entry in arr)
            {
                string? raw = entry is JArray inner ? inner[0]?.ToString() : entry?.ToString();
                if (!string.IsNullOrWhiteSpace(raw))
                    list.Add(CleanMarkup(raw));
            }
            return list;
        }

        private static double SumAverageDamageRanges(IEnumerable<string> ranges)
        {
            double sum = 0.0;
            foreach (string r in ranges)
            {
                string[] parts = r.Split('-', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 2 &&
                    double.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double lo) &&
                    double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double hi))
                {
                    sum += (lo + hi) * 0.5;
                }
            }
            return sum;
        }

        private static int ExtractFirstInt(JToken? valuesToken)
        {
            if (valuesToken is not JArray arr || arr.Count == 0) return 0;
            string? raw = arr[0] is JArray inner ? inner[0]?.ToString() : arr[0]?.ToString();
            if (string.IsNullOrWhiteSpace(raw)) return 0;
            var m = FirstIntRegex.Match(raw);
            return m.Success && int.TryParse(m.Groups[1].Value, out int n) ? n : 0;
        }

        private static string CleanMarkup(string input)
        {
            if (string.IsNullOrEmpty(input)) return string.Empty;
            return MarkupRegex.Replace(input, "$1").Trim();
        }
    }
}
