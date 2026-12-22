using System.Net.Http;
using ForbiddenRitesMarketApp.Models;
using Newtonsoft.Json.Linq;

namespace ForbiddenRitesMarketApp.Services
{
    public sealed class FlipGuardrailConfig
    {
        public double MinMarginPct { get; set; } = 30.0;
        public double MinProfitEx { get; set; } = 2.0;
        public double MaxBankrollPct { get; set; } = 25.0;
        public double MaxGoldPerExalt { get; set; } = 5000.0;
        public int GoldReserveFloor { get; set; } = 30000;
    }

    /// <summary>
    /// Hybrid Trade2 Flipping + Faustus Currency Arbitrage scanner.
    /// Pulls poe2scout / poe.ninja baselines and data.aurecueil.uk/poe2/current.json bid/ask matrices,
    /// scans securable Trade2 listings (respecting Trade2RateLimiter), and enforces anti-price-fixer
    /// 2nd/3rd floor validation + conservative bankroll &amp; Gold-ROI guardrails.
    /// </summary>
    public sealed class FlipScannerService
    {
        private static readonly string[] DefaultHighVelocityUniques =
        {
            "Ingenuity",
            "Headhunter",
            "Dream Fragments",
            "Hand of Wisdom and Action",
            "Polcirkeln",
            "Ghostwrithe",
            "Pillar of the Caged God",
            "The Vertex",
            "Against the Darkness",
            "Ventor's Gamble"
        };

        private static readonly string[] NinjaCategories =
        {
            "Currency",
            "Fragments",
            "Runes",
            "SoulCores",
            "Ritual",
            "Delirium",
            "Breach",
            "Essences",
            "Abyss",
            "Expedition",
            "UncutGems",
            "Idols"
        };

        private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(12) };
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, FlipTarget> _baselines = new(StringComparer.OrdinalIgnoreCase);
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _lastEtags = new(StringComparer.OrdinalIgnoreCase);

        public IReadOnlyDictionary<string, FlipTarget> Baselines => _baselines;
        public DateTime LastBaselineRefreshUtc { get; private set; } = DateTime.MinValue;

        public async Task<int> RefreshBaselinesAsync(string league, EconomyRateService rates, CancellationToken ct = default)
        {
            await rates.RefreshAsync(league);

            // 1. Try poe2scout.com/api/poe2/* unique baselines
            await TryFetchPoe2ScoutBaselinesAsync(league, rates, ct);

            // 2. Fetch poe.ninja PoE2 exchange baselines across liquid categories
            await FetchPoeNinjaBaselinesAsync(league, rates, ct);

            // 2b. Supplement with EODdb daily arbitrage snapshot (Catalysts, Refined Catalysts, Soul Cores, Delirium, Socketables)
            await TryFetchEoddbBaselinesAsync(league, ct);

            // 3. Ensure curated high-velocity Uniques exist in target list even if external APIs are partial
            foreach (string u in DefaultHighVelocityUniques)
            {
                if (!_baselines.ContainsKey(u))
                {
                    _baselines[u] = new FlipTarget
                    {
                        Name = u,
                        Category = "Unique",
                        BaselineMedianEx = 0,
                        VelocityScore = 50,
                        IsUnique = true
                    };
                }
            }

            LastBaselineRefreshUtc = DateTime.UtcNow;
            return _baselines.Count;
        }

        private async Task TryFetchPoe2ScoutBaselinesAsync(string league, EconomyRateService rates, CancellationToken ct)
        {
            string encodedLeague = Uri.EscapeDataString(league);
            string[] candidateUrls =
            {
                $"https://api.poe2scout.com/poe2/Leagues/{encodedLeague}/Items"
            };

            foreach (string url in candidateUrls)
            {
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Get, url);
                    req.Headers.UserAgent.ParseAdd("ForbiddenRitesMarketApp/1.0");
                    if (_lastEtags.TryGetValue(url, out string etag) && !string.IsNullOrWhiteSpace(etag))
                        req.Headers.TryAddWithoutValidation("If-None-Match", etag);
                    using var resp = await _http.SendAsync(req, ct);
                    if (resp.StatusCode == System.Net.HttpStatusCode.NotModified) break;
                    if (!resp.IsSuccessStatusCode) continue;
                    if (resp.Headers.ETag != null)
                        _lastEtags[url] = resp.Headers.ETag.ToString();

                    string body = await resp.Content.ReadAsStringAsync(ct);
                    if (string.IsNullOrWhiteSpace(body) || body.TrimStart().StartsWith("<")) continue;

                    var token = JToken.Parse(body);
                    JArray items = token as JArray ?? token["items"] as JArray ?? token["data"] as JArray;
                    if (items == null) continue;

                    foreach (var obj in items.OfType<JObject>())
                    {
                        string name = obj["name"]?.ToString() ?? string.Empty;
                        if (string.IsNullOrWhiteSpace(name)) continue;

                        double exVal = obj["currentPrice"]?.Value<double?>()
                                    ?? obj["exaltedValue"]?.Value<double?>()
                                    ?? obj["price"]?.Value<double?>()
                                    ?? 0;
                        if (exVal <= 0)
                        {
                            double divVal = obj["divineValue"]?.Value<double?>() ?? 0;
                            if (divVal > 0) exVal = rates.ToExaltedOrbs(divVal, "divine");
                        }

                        if (exVal <= 0) continue;

                        _baselines[name] = new FlipTarget
                        {
                            Name = name,
                            BaseType = obj["baseType"]?.ToString() ?? obj["type"]?.ToString() ?? string.Empty,
                            Category = obj["category"]?.ToString() ?? "Unique",
                            BaselineMedianEx = Math.Round(exVal, 2),
                            VelocityScore = obj["volume"]?.Value<double?>() ?? 25.0,
                            IsUnique = true
                        };
                    }

                    if (_baselines.Count > 0)
                        break;
                }
                catch
                {
                    // Try next endpoint / fallback to poe.ninja
                }
            }
        }

        private async Task TryFetchEoddbBaselinesAsync(string league, CancellationToken ct)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, "https://eoddb.com/poe2/eoddb_poe2_arbitrage_rates.json");
                req.Headers.UserAgent.ParseAdd("ForbiddenRitesMarketApp/1.0");
                using var resp = await _http.SendAsync(req, ct);
                if (!resp.IsSuccessStatusCode) return;

                string body = await resp.Content.ReadAsStringAsync(ct);
                if (string.IsNullOrWhiteSpace(body) || body.TrimStart().StartsWith("<")) return;

                var root = JObject.Parse(body);
                string feedLeague = root["league"]?.ToString() ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(league) &&
                    !string.IsNullOrWhiteSpace(feedLeague) &&
                    !feedLeague.Equals(league, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                void UpsertEoddbItem(JObject obj, string category)
                {
                    string apiName = obj["api_name"]?.ToString() ?? obj["name"]?.ToString() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(apiName)) return;

                    double exVal = obj["price_exalt"]?.Value<double?>() ?? 0;
                    if (exVal <= 0) return;

                    double vol = obj["volume_traded"]?.Value<double?>() ?? 0;
                    double stock = obj["highest_stock"]?.Value<double?>() ?? 0;
                    double velocity = Math.Max(vol, stock > 0 ? Math.Min(25.0, stock / 10.0) : 0);

                    if (!_baselines.TryGetValue(apiName, out var existing) || existing.BaselineMedianEx <= 0)
                    {
                        _baselines[apiName] = new FlipTarget
                        {
                            Name = apiName,
                            Category = category,
                            BaselineMedianEx = Math.Round(exVal, 2),
                            VelocityScore = Math.Round(velocity, 1),
                            IsUnique = false
                        };
                    }
                }

                if (root["socketables"] is JArray socketables)
                {
                    foreach (var obj in socketables.OfType<JObject>())
                        UpsertEoddbItem(obj, "Socketables");
                }

                if (root["families"] is JObject families)
                {
                    foreach (var famProp in families.Properties())
                    {
                        if (famProp.Value is not JObject famObj) continue;
                        string famLabel = famObj["label"]?.ToString() ?? famProp.Name;
                        if (famObj["items"] is JArray items)
                        {
                            foreach (var obj in items.OfType<JObject>())
                                UpsertEoddbItem(obj, famLabel);
                        }
                    }
                }
            }
            catch
            {
                // EODdb feed is supplemental; ignore transient errors
            }
        }

        private async Task FetchPoeNinjaBaselinesAsync(string league, EconomyRateService rates, CancellationToken ct)
        {
            string encodedLeague = Uri.EscapeDataString(league);
            foreach (string cat in NinjaCategories)
            {
                try
                {
                    string url = $"https://poe.ninja/poe2/api/economy/exchange/current/overview?league={encodedLeague}&type={cat}";
                    using var req = new HttpRequestMessage(HttpMethod.Get, url);
                    req.Headers.UserAgent.ParseAdd("ForbiddenRitesMarketApp/1.0");
                    if (_lastEtags.TryGetValue(url, out string etag) && !string.IsNullOrWhiteSpace(etag))
                        req.Headers.TryAddWithoutValidation("If-None-Match", etag);
                    using var resp = await _http.SendAsync(req, ct);
                    if (resp.StatusCode == System.Net.HttpStatusCode.NotModified) break;
                    if (!resp.IsSuccessStatusCode) continue;
                    if (resp.Headers.ETag != null)
                        _lastEtags[url] = resp.Headers.ETag.ToString();

                    string body = await resp.Content.ReadAsStringAsync(ct);
                    var root = JObject.Parse(body);

                    string primary = root["core"]?["primary"]?.ToString() ?? "divine";
                    double primaryInEx = rates.ToExaltedOrbs(1.0, primary);
                    if (root["core"]?["rates"]?["exalted"] != null && primary.Equals("divine", StringComparison.OrdinalIgnoreCase))
                    {
                        double ninjaDivToEx = root["core"]!["rates"]!["exalted"]!.Value<double>();
                        if (ninjaDivToEx > 0) primaryInEx = ninjaDivToEx;
                    }

                    var itemNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    if (root["items"] is JArray itemsArr)
                    {
                        foreach (var it in itemsArr.OfType<JObject>())
                        {
                            string id = it["id"]?.ToString() ?? string.Empty;
                            string name = it["name"]?.ToString() ?? id;
                            if (!string.IsNullOrWhiteSpace(id))
                                itemNames[id] = name;
                        }
                    }

                    if (root["lines"] is not JArray lines) continue;
                    foreach (var line in lines.OfType<JObject>())
                    {
                        string id = line["id"]?.ToString() ?? string.Empty;
                        if (string.IsNullOrWhiteSpace(id)) continue;

                        double primaryVal = line["primaryValue"]?.Value<double?>() ?? 0;
                        double volPrimary = line["volumePrimaryValue"]?.Value<double?>() ?? 0;
                        double exVal = primaryVal * primaryInEx;
                        if (exVal <= 0) continue;

                        string displayName = itemNames.TryGetValue(id, out string n) ? n : id;
                        _baselines[displayName] = new FlipTarget
                        {
                            Name = displayName,
                            BaseType = displayName,
                            Category = cat,
                            BaselineMedianEx = Math.Round(exVal, 2),
                            VelocityScore = Math.Round(volPrimary * primaryInEx, 1),
                            IsUnique = false
                        };
                    }
                }
                catch
                {
                    // Continue other categories
                }
            }
        }

        public async Task<List<FlipOrder>> ScanTrade2FlipsAsync(
            string league,
            Trade2Client trade2,
            EconomyRateService rates,
            LiveCharacterSnapshot snapshot,
            FlipGuardrailConfig cfg,
            int maxTargets = 8,
            CancellationToken ct = default)
        {
            if (_baselines.Count == 0 || DateTime.UtcNow - LastBaselineRefreshUtc > TimeSpan.FromMinutes(15))
                await RefreshBaselinesAsync(league, rates, ct);

            var targets = new List<FlipTarget>();
            if (snapshot?.TargetUniques != null)
            {
                foreach (string u in snapshot.TargetUniques)
                {
                    if (_baselines.TryGetValue(u, out var b))
                        targets.Add(b);
                    else
                        targets.Add(new FlipTarget { Name = u, Category = "Unique", IsUnique = true, VelocityScore = 60 });
                }
            }

            foreach (var b in _baselines.Values.Where(x => x.IsUnique).OrderByDescending(x => x.VelocityScore))
            {
                if (targets.All(t => !t.Name.Equals(b.Name, StringComparison.OrdinalIgnoreCase)))
                    targets.Add(b);
                if (targets.Count >= maxTargets) break;
            }

            int bankrollEx = snapshot?.Bankroll?.ExaltedOrbs ?? 100;
            int maxSingleFlipEx = Math.Max(1, (int)Math.Floor(bankrollEx * (cfg.MaxBankrollPct / 100.0)));
            int maxGoldFee = snapshot != null ? Math.Max(0, snapshot.Bankroll.Gold - cfg.GoldReserveFloor) : 50000;

            var results = new List<FlipOrder>();
            foreach (var target in targets.Take(maxTargets))
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var search = await trade2.SearchFlipTargetAsync(league, target, maxSingleFlipEx, maxGoldFee > 0 ? maxGoldFee : null, ct);
                    if (search.ResultIds.Count == 0) continue;

                    var listings = await trade2.FetchListingsAsync(search.QueryId, search.ResultIds, 10, ct);
                    if (listings.Count == 0) continue;

                    var sortedPricesEx = listings
                        .Select(l => rates.ToExaltedOrbs(l.PriceAmount, l.PriceCurrency))
                        .Where(p => p > 0)
                        .OrderBy(p => p)
                        .ToList();

                    double secondFloor = sortedPricesEx.Count >= 2 ? sortedPricesEx[1] : (sortedPricesEx.FirstOrDefault());
                    double thirdFloor = sortedPricesEx.Count >= 3 ? sortedPricesEx[2] : secondFloor;
                    double medianEx = target.BaselineMedianEx > 0
                        ? target.BaselineMedianEx
                        : (sortedPricesEx.Count > 0 ? sortedPricesEx[sortedPricesEx.Count / 2] : secondFloor);

                    string searchUrl = !string.IsNullOrWhiteSpace(search.QueryId)
                        ? $"https://www.pathofexile.com/trade2/search/poe2/{Uri.EscapeDataString(league)}/{Uri.EscapeDataString(search.QueryId)}"
                        : string.Empty;

                    foreach (var listing in listings.Take(4))
                    {
                        var deal = EvaluateListing(listing, target, rates, snapshot, cfg, secondFloor, thirdFloor, medianEx, "Scan", searchUrl);
                        results.Add(deal);
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch
                {
                    // Skip failed target and continue scan
                }
            }

            return results
                .OrderByDescending(d => d.PassesGuardrails)
                .ThenByDescending(d => d.EstimatedNetProfitEx)
                .ThenByDescending(d => d.ProfitMarginPct)
                .ToList();
        }

        public FlipOrder EvaluateListing(
            Trade2ListingItem listing,
            FlipTarget target,
            EconomyRateService rates,
            LiveCharacterSnapshot snapshot,
            FlipGuardrailConfig cfg,
            double secondFloorEx = 0,
            double thirdFloorEx = 0,
            double baselineMedianEx = 0,
            string source = "Scan",
            string searchUrl = "")
        {
            double buyEx = Math.Round(rates.ToExaltedOrbs(listing.PriceAmount, listing.PriceCurrency), 2);
            double median = baselineMedianEx > 0 ? baselineMedianEx : (target?.BaselineMedianEx ?? 0);

            // Conservative anti-price-fixer relist target: min of 3rd floor (or 2nd floor) and market median (discounted 2% for fast exit)
            double floorRef = thirdFloorEx > 0 ? thirdFloorEx : secondFloorEx;
            double refPrice = 0;
            if (floorRef > 0 && median > 0)
                refPrice = Math.Min(floorRef, median);
            else if (floorRef > 0)
                refPrice = floorRef;
            else if (median > 0)
                refPrice = median;
            else
                refPrice = buyEx;

            double targetRelist = Math.Round(Math.Max(0, refPrice * 0.98), 2);
            double netProfit = Math.Round(targetRelist - buyEx, 2);
            double marginPct = buyEx > 0 ? Math.Round((netProfit / buyEx) * 100.0, 1) : 0;
            double goldPerEx = netProfit > 0 ? Math.Round(listing.GoldFee / netProfit, 0) : 999999;

            var failures = new List<string>();
            if (string.IsNullOrWhiteSpace(listing.HideoutToken))
                failures.Add("No hideout_token");
            if (buyEx <= 0)
                failures.Add("Zero price");
            if (marginPct < cfg.MinMarginPct)
                failures.Add($"Margin {marginPct:0.#}%<{cfg.MinMarginPct:0.#}%");
            if (netProfit < cfg.MinProfitEx)
                failures.Add($"Profit {netProfit:0.##}<{cfg.MinProfitEx:0.##}Ex");

            if (snapshot != null)
            {
                double maxBankrollEx = snapshot.Bankroll.ExaltedOrbs * (cfg.MaxBankrollPct / 100.0);
                if (snapshot.Bankroll.ExaltedOrbs > 0 && buyEx > maxBankrollEx)
                    failures.Add($"Cost {buyEx:0.##}>{cfg.MaxBankrollPct:0.#}% bankroll ({maxBankrollEx:0.##}Ex)");
                if (listing.GoldFee > 0 && snapshot.Bankroll.Gold - listing.GoldFee < cfg.GoldReserveFloor)
                    failures.Add($"GoldFee {listing.GoldFee} breaches {cfg.GoldReserveFloor:N0} floor");
            }

            if (listing.GoldFee > 0 && goldPerEx > cfg.MaxGoldPerExalt)
                failures.Add($"Gold/Ex {goldPerEx:N0}>{cfg.MaxGoldPerExalt:N0}");

            string itemName = string.IsNullOrWhiteSpace(listing.Name)
                ? listing.TypeLine
                : $"{listing.Name} ({listing.TypeLine})";

            return new FlipOrder
            {
                Listing = listing,
                ItemName = itemName,
                Category = target?.Category ?? listing.Rarity,
                BuyPriceEx = buyEx,
                BaselineMedianEx = Math.Round(median, 2),
                SecondFloorEx = Math.Round(secondFloorEx, 2),
                ThirdFloorEx = Math.Round(thirdFloorEx, 2),
                TargetRelistPriceEx = targetRelist,
                EstimatedNetProfitEx = netProfit,
                ProfitMarginPct = marginPct,
                GoldFee = listing.GoldFee,
                GoldPerExaltRoi = goldPerEx,
                PassesGuardrails = failures.Count == 0,
                GuardrailSummary = failures.Count == 0 ? "OK ★ PASS" : string.Join(", ", failures),
                Source = source,
                SearchUrl = searchUrl,
                DiscoveredUtc = DateTime.UtcNow
            };
        }

        /// <summary>
        /// Estimates PoE2 Currency Exchange Gold fee based on the requested ("I Want") currency and quantity
        /// (120/Exalt, 160/Chaos, 800/Divine, 1000/Chance, 1/Wisdom, scaled fallback for other items).
        /// </summary>
        public static int EstimateCurrencyExchangeGoldFee(string wantCurrency, double wantQuantity, double wantExValue = 0)
        {
            if (wantQuantity <= 0 || string.IsNullOrWhiteSpace(wantCurrency))
                return 0;

            if (CurrencyExchangeGoldFeeService.TryGetPerUnitGoldFee(wantCurrency, out int exactPerUnit))
                return Math.Max(1, (int)Math.Ceiling(wantQuantity * exactPerUnit));

            string key = wantCurrency.Trim().ToLowerInvariant();
            int perUnit = key switch
            {
                "exalted" or "exalted orb" => 120,
                "chaos" or "chaos orb" => 160,
                "divine" or "divine orb" => 800,
                "chance" or "orb of chance" => 1000,
                "wisdom" or "scroll of wisdom" => 1,
                _ => wantExValue > 0 ? Math.Clamp((int)Math.Ceiling(wantExValue * 35.0), 120, 800) : 200
            };

            return Math.Max(1, (int)Math.Ceiling(wantQuantity * perUnit));
        }

        /// <summary>
        /// Computes Faustus Currency Exchange arbitrage opportunities from data.aurecueil.uk/poe2/current.json
        /// across both same-pair Maker bid/ask spreads and cross-currency (Exalted/Chaos/Divine) routes,
        /// subtracting PoE2 per-orb Gold fees and ranking by Profit per 1k Gold.
        /// </summary>
        public async Task<List<ArbitrageOrder>> ScanFaustusArbitrageAsync(
            string league,
            EconomyRateService rates,
            LiveCharacterSnapshot snapshot,
            FlipGuardrailConfig cfg,
            CancellationToken ct = default)
        {
            var opportunities = new List<ArbitrageOrder>();
            await rates.RefreshAsync(league);

            try
            {
                string json = await _http.GetStringAsync("https://data.aurecueil.uk/poe2/current.json", ct);
                var root = JObject.Parse(json);
                var leagues = root["leagues"] as JObject;
                var leagueObj = leagues?[league] as JObject
                             ?? leagues?.Properties().FirstOrDefault(p => p.Name.Equals(league, StringComparison.OrdinalIgnoreCase))?.Value as JObject;
                if (leagueObj == null) return opportunities;

                var currencies = leagueObj["c"]?.ToObject<List<string>>() ?? new List<string>();
                var pairs = leagueObj["r"] as JArray;
                if (currencies.Count == 0 || pairs == null) return opportunities;

                int exIdx = currencies.FindIndex(c => c.Equals("exalted", StringComparison.OrdinalIgnoreCase));
                int bankrollEx = snapshot?.Bankroll?.ExaltedOrbs ?? 100;
                double maxGiveEx = Math.Max(5.0, bankrollEx * (cfg.MaxBankrollPct / 100.0));
                int goldFloor = snapshot?.EffectiveGoldReserveFloor ?? cfg.GoldReserveFloor;
                int availGold = snapshot != null ? Math.Max(0, snapshot.Bankroll.Gold - goldFloor) : 100000;

                // Index all valid pairs for both same-pair and cross-currency lookup
                var pairBook = new Dictionary<(string A, string B), (double BidBPerA, double AskBPerA, double VolA, double VolB)>();

                foreach (var row in pairs.OfType<JArray>())
                {
                    if (row.Count < 10) continue;
                    int idxA = row[0].Value<int>();
                    int idxB = row[1].Value<int>();
                    if (idxA < 0 || idxA >= currencies.Count || idxB < 0 || idxB >= currencies.Count) continue;

                    string curA = currencies[idxA];
                    string curB = currencies[idxB];

                    double bidW = row[4].Value<double>();
                    double bidH = row[5].Value<double>();
                    double sellW = row[6].Value<double>();
                    double sellH = row[7].Value<double>();
                    double volA = row[8].Value<double>();
                    double volB = row[9].Value<double>();

                    if (bidW <= 0 || bidH <= 0 || sellW <= 0 || sellH <= 0) continue;

                    // Bid = curB per 1 curA when buying curA; Ask = curB per 1 curA when selling curA
                    double bidRateBPerA = bidH / bidW;
                    double askRateBPerA = sellH / sellW;
                    pairBook[(curA, curB)] = (bidRateBPerA, askRateBPerA, volA, volB);
                    if (bidRateBPerA > 0 && askRateBPerA > 0)
                        pairBook[(curB, curA)] = (1.0 / askRateBPerA, 1.0 / bidRateBPerA, volB, volA);

                    if (askRateBPerA <= bidRateBPerA) continue;

                    double spreadPct = ((askRateBPerA - bidRateBPerA) / bidRateBPerA) * 100.0;
                    if (spreadPct < 5.0) continue;

                    double curAInEx = rates.ToExaltedOrbs(1.0, curA);
                    double curBInEx = rates.ToExaltedOrbs(1.0, curB);
                    double hourlyVolEx = Math.Max(volA * curAInEx, volB * curBInEx);
                    if (hourlyVolEx < 20.0) continue; // Filter illiquid trap pairs

                    // Trade sizing: buy units of curA with curB at bid, resell at ask
                    double unitBudgetEx = Math.Min(maxGiveEx, Math.Max(2.0, curAInEx));
                    double unitsA = Math.Max(1.0, Math.Floor(unitBudgetEx / Math.Max(0.1, curAInEx)));
                    double giveAmountB = Math.Round(unitsA * bidRateBPerA, 2);
                    double returnAmountB = Math.Round(unitsA * askRateBPerA, 2);

                    double grossProfitEx = (returnAmountB - giveAmountB) * curBInEx;
                    int estGoldFee = EstimateCurrencyExchangeGoldFee(curA, unitsA, curAInEx)
                                   + EstimateCurrencyExchangeGoldFee(curB, returnAmountB, curBInEx);
                    if (snapshot != null && estGoldFee > availGold) continue;

                    double marginPct = giveAmountB * curBInEx > 0
                        ? (grossProfitEx / (giveAmountB * curBInEx)) * 100.0
                        : spreadPct;
                    double profitPer1kGold = estGoldFee > 0 ? (grossProfitEx / estGoldFee) * 1000.0 : 0;

                    if (grossProfitEx < 0.5) continue;

                    opportunities.Add(new ArbitrageOrder
                    {
                        HaveCurrency = exIdx == idxB ? "exalted" : curB,
                        WantCurrency = curA,
                        GiveAmount = giveAmountB,
                        ExpectedReceiveAmount = unitsA,
                        BidRate = Math.Round(bidRateBPerA, 4),
                        AskRate = Math.Round(askRateBPerA, 4),
                        SpreadPct = Math.Round(spreadPct, 1),
                        NetProfitEx = Math.Round(grossProfitEx, 2),
                        ProfitMarginPct = Math.Round(marginPct, 1),
                        GoldFee = estGoldFee,
                        ProfitPer1kGold = Math.Round(profitPer1kGold, 2),
                        HourlyVolumeEx = Math.Round(hourlyVolEx, 0),
                        StatusMessage = $"Same-Pair Maker ({curB} -> {curA} -> {curB})"
                    });
                }

                // Cross-Currency Arbitrage: Buy curA with quoteBuy (e.g. exalted/chaos) and sell for quoteSell (chaos/divine/exalted)
                string[] majorQuotes = { "exalted", "chaos", "divine" };
                foreach (string curA in currencies)
                {
                    if (majorQuotes.Contains(curA, StringComparer.OrdinalIgnoreCase)) continue;
                    double curAInEx = rates.ToExaltedOrbs(1.0, curA);
                    if (curAInEx <= 0) continue;

                    foreach (string quoteBuy in majorQuotes)
                    {
                        if (!pairBook.TryGetValue((curA, quoteBuy), out var buyBook)) continue;
                        double buyQuoteInEx = rates.ToExaltedOrbs(1.0, quoteBuy);
                        if (buyQuoteInEx <= 0 || buyBook.VolA * curAInEx < 15.0) continue;

                        foreach (string quoteSell in majorQuotes)
                        {
                            if (quoteBuy.Equals(quoteSell, StringComparison.OrdinalIgnoreCase)) continue;
                            if (!pairBook.TryGetValue((curA, quoteSell), out var sellBook)) continue;
                            double sellQuoteInEx = rates.ToExaltedOrbs(1.0, quoteSell);
                            if (sellQuoteInEx <= 0 || sellBook.VolA * curAInEx < 15.0) continue;

                            double costInEx = buyBook.BidBPerA * buyQuoteInEx;
                            double revInEx = sellBook.AskBPerA * sellQuoteInEx;
                            if (costInEx <= 0 || revInEx <= costInEx) continue;

                            double crossSpreadPct = ((revInEx - costInEx) / costInEx) * 100.0;
                            if (crossSpreadPct < 8.0) continue;

                            double unitBudgetEx = Math.Min(maxGiveEx, Math.Max(2.0, curAInEx));
                            double unitsA = Math.Max(1.0, Math.Floor(unitBudgetEx / Math.Max(0.1, curAInEx)));
                            double giveAmountBuy = Math.Round(unitsA * buyBook.BidBPerA, 2);
                            double returnAmountSell = Math.Round(unitsA * sellBook.AskBPerA, 2);
                            double grossProfitEx = (revInEx - costInEx) * unitsA;
                            if (grossProfitEx < 1.0) continue;

                            int estGoldFee = EstimateCurrencyExchangeGoldFee(curA, unitsA, curAInEx)
                                           + EstimateCurrencyExchangeGoldFee(quoteSell, returnAmountSell, sellQuoteInEx);
                            if (snapshot != null && estGoldFee > availGold) continue;

                            double profitPer1kGold = estGoldFee > 0 ? (grossProfitEx / estGoldFee) * 1000.0 : 0;
                            double hourlyVolEx = Math.Min(buyBook.VolA, sellBook.VolA) * curAInEx;

                            opportunities.Add(new ArbitrageOrder
                            {
                                HaveCurrency = quoteBuy,
                                WantCurrency = curA,
                                GiveAmount = giveAmountBuy,
                                ExpectedReceiveAmount = unitsA,
                                BidRate = Math.Round(costInEx, 4),
                                AskRate = Math.Round(revInEx, 4),
                                SpreadPct = Math.Round(crossSpreadPct, 1),
                                NetProfitEx = Math.Round(grossProfitEx, 2),
                                ProfitMarginPct = Math.Round(crossSpreadPct, 1),
                                GoldFee = estGoldFee,
                                ProfitPer1kGold = Math.Round(profitPer1kGold, 2),
                                HourlyVolumeEx = Math.Round(hourlyVolEx, 0),
                                StatusMessage = $"Cross-Currency Maker: Buy w/ {quoteBuy} ({buyBook.BidBPerA:0.###}), Sell for {quoteSell} ({sellBook.AskBPerA:0.###})"
                            });
                        }
                    }
                }
            }
            catch
            {
                // Return any collected opportunities
            }

            // Include 3-to-1 Reforging Bench arbitrage across Essences, Runes, Liquid Emotions,
            // plus empirical EODdb weighted families (Catalysts, Refined Catalysts, Soul Cores) and Rune Extraction.
            opportunities.AddRange(ScanReforgeArbitrage(_baselines, snapshot, cfg));
            opportunities.AddRange(ScanEmpiricalWeightedReforgeArbitrage(_baselines, snapshot, cfg));
            opportunities.AddRange(ScanExtractionArbitrage(_baselines, snapshot, cfg));

            return opportunities
                .OrderByDescending(o => o.ProfitPer1kGold)
                .ThenByDescending(o => o.NetProfitEx)
                .ToList();
        }

        // Default uniform family member lists; if the user has linked their own EODdb membership and saved
        // evidence/eoddb-arbitrage-model.json locally, LoadLocalReforgeWeights() applies those weights at runtime.
        private static readonly string[] CatalystFamilyNames =
        {
            "Flesh Catalyst", "Neural Catalyst", "Carapace Catalyst", "Adaptive Catalyst",
            "Xoph's Catalyst", "Tul's Catalyst", "Esh's Catalyst", "Uul-Netol's Catalyst",
            "Reaver Catalyst", "Sibilant Catalyst", "Necrotic Catalyst", "Chayula's Catalyst",
            "Skittering Catalyst"
        };

        private static readonly string[] SoulCoreFamilyNames =
        {
            "Soul Core of Topotante", "Soul Core of Tacati", "Soul Core of Opiloti", "Soul Core of Jiquani",
            "Soul Core of Citaqualotl", "Soul Core of Puhuarte", "Soul Core of Zalati", "Soul Core of Quipolatl",
            "Soul Core of Ticaba", "Soul Core of Tzamoto", "Soul Core of Xopec", "Soul Core of Azcapa",
            "Soul Core of Zantipi", "Soul Core of Cholotl", "Soul Core of Atmohua"
        };

        private static IReadOnlyDictionary<string, double> LoadLocalReforgeWeights(string familyKey, string[] defaultNames)
        {
            try
            {
                string dir = AppContext.BaseDirectory;
                for (int i = 0; i < 6 && !string.IsNullOrEmpty(dir); i++)
                {
                    string candidate = System.IO.Path.Combine(dir, "evidence", "eoddb-arbitrage-model.json");
                    if (System.IO.File.Exists(candidate))
                    {
                        var root = JObject.Parse(System.IO.File.ReadAllText(candidate));
                        if (root["families"]?[familyKey] is JObject famObj)
                        {
                            var loaded = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                            foreach (var p in famObj.Properties())
                            {
                                double w = p.Value?.Value<double?>() ?? 0;
                                if (w > 0) loaded[p.Name] = w;
                            }
                            if (loaded.Count > 0) return loaded;
                        }
                        break;
                    }
                    dir = System.IO.Directory.GetParent(dir)?.FullName ?? string.Empty;
                }
            }
            catch { }

            double uniform = 1.0 / Math.Max(1, defaultNames.Length);
            return defaultNames.ToDictionary(n => n, _ => uniform, StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>
        /// EODdb Salvage formula: salvaging a quality ring yields round(quality / 5) catalysts
        /// across trade search bands 3-7 (1), 8-12 (2), 13-17 (3), 18-20 (4).
        /// </summary>
        public static int EstimateCatalystSalvageCount(int qualityPct)
            => qualityPct < 3 ? 0 : (int)Math.Round(qualityPct / 5.0, MidpointRounding.AwayFromZero);

        /// <summary>
        /// Evaluates 3-to-1 Reforging Bench arbitrage for Catalyst, Refined Catalyst, and Soul Core families
        /// using EODdb empirical outcome weights and 3x cheapest family input cost.
        /// </summary>
        public static List<ArbitrageOrder> ScanEmpiricalWeightedReforgeArbitrage(
            IReadOnlyDictionary<string, FlipTarget> baselines,
            LiveCharacterSnapshot snapshot,
            FlipGuardrailConfig cfg)
        {
            var results = new List<ArbitrageOrder>();
            if (baselines == null || baselines.Count == 0)
                return results;

            int bankrollEx = snapshot?.Bankroll?.ExaltedOrbs ?? 100;
            double maxCostEx = Math.Max(10.0, bankrollEx * (cfg.MaxBankrollPct / 100.0));
            int goldFloor = snapshot?.EffectiveGoldReserveFloor ?? cfg.GoldReserveFloor;
            int availGold = snapshot != null ? Math.Max(0, snapshot.Bankroll.Gold - goldFloor) : 100000;

            void EvaluateFamily(string familyLabel, IReadOnlyDictionary<string, double> weights, string prefix = "")
            {
                FlipTarget cheapest = null;
                double weightedEvEx = 0.0;
                double coveredWeight = 0.0;

                foreach (var kvp in weights)
                {
                    string itemName = string.IsNullOrEmpty(prefix) ? kvp.Key : prefix + kvp.Key;
                    if (!baselines.TryGetValue(itemName, out var target) || target.BaselineMedianEx <= 0)
                        continue;

                    if (target.VelocityScore >= 5.0 && (cheapest == null || target.BaselineMedianEx < cheapest.BaselineMedianEx))
                        cheapest = target;

                    weightedEvEx += target.BaselineMedianEx * kvp.Value;
                    coveredWeight += kvp.Value;
                }

                if (cheapest == null || coveredWeight < 0.70)
                    return;

                double normalizedEvEx = weightedEvEx / coveredWeight;
                double cost3Ex = cheapest.BaselineMedianEx * 3.0;
                if (cost3Ex <= 0 || cost3Ex > maxCostEx)
                    return;

                double profitEx = normalizedEvEx - cost3Ex;
                double marginPct = (profitEx / cost3Ex) * 100.0;
                if (profitEx < Math.Max(1.0, cfg.MinProfitEx) || marginPct < 15.0)
                    return;

                int estGoldFee = EstimateCurrencyExchangeGoldFee(cheapest.Name, 3.0, cheapest.BaselineMedianEx)
                               + EstimateCurrencyExchangeGoldFee("exalted", normalizedEvEx, 1.0);
                if (snapshot != null && estGoldFee > availGold)
                    return;

                double profitPer1kGold = estGoldFee > 0 ? (profitEx / estGoldFee) * 1000.0 : 0;

                results.Add(new ArbitrageOrder
                {
                    HaveCurrency = "exalted",
                    WantCurrency = cheapest.Name,
                    GiveAmount = Math.Round(cost3Ex, 2),
                    ExpectedReceiveAmount = 3,
                    BidRate = Math.Round(cheapest.BaselineMedianEx, 2),
                    AskRate = Math.Round(normalizedEvEx, 2),
                    SpreadPct = Math.Round(marginPct, 1),
                    NetProfitEx = Math.Round(profitEx, 2),
                    ProfitMarginPct = Math.Round(marginPct, 1),
                    GoldFee = estGoldFee,
                    ProfitPer1kGold = Math.Round(profitPer1kGold, 2),
                    HourlyVolumeEx = Math.Round(cheapest.VelocityScore, 0),
                    StatusMessage = $"[CRAFT] {familyLabel} Weighted Reforge: 3x {cheapest.Name} ({cost3Ex:0.##}Ex) -> EV {normalizedEvEx:0.##}Ex"
                });
            }

            var catalystWeights = LoadLocalReforgeWeights("catalysts", CatalystFamilyNames);
            var soulCoreWeights = LoadLocalReforgeWeights("soul_cores", SoulCoreFamilyNames);

            EvaluateFamily("Catalysts", catalystWeights);
            EvaluateFamily("Refined Catalysts", catalystWeights, "Refined ");
            EvaluateFamily("Soul Cores", soulCoreWeights);

            return results;
        }

        /// <summary>
        /// Evaluates EODdb Rune Extraction arbitrage: N-socketed base + N Greater Iron Runes + N Masterwork Runes + Orb of Extraction -> N Perfect Iron Runes.
        /// </summary>
        public static List<ArbitrageOrder> ScanExtractionArbitrage(
            IReadOnlyDictionary<string, FlipTarget> baselines,
            LiveCharacterSnapshot snapshot,
            FlipGuardrailConfig cfg,
            int sockets = 4,
            double baseCostEx = 0.0)
        {
            var results = new List<ArbitrageOrder>();
            if (baselines == null || sockets < 1 || sockets > 6)
                return results;

            if (!baselines.TryGetValue("Greater Iron Rune", out var greater) || greater.BaselineMedianEx <= 0) return results;
            if (!baselines.TryGetValue("Masterwork Rune", out var masterwork) || masterwork.BaselineMedianEx <= 0) return results;
            if (!baselines.TryGetValue("Orb of Extraction", out var extraction) || extraction.BaselineMedianEx <= 0) return results;
            if (!baselines.TryGetValue("Perfect Iron Rune", out var perfect) || perfect.BaselineMedianEx <= 0) return results;

            double totalCostEx = baseCostEx + (sockets * (greater.BaselineMedianEx + masterwork.BaselineMedianEx)) + extraction.BaselineMedianEx;
            double totalSaleEx = sockets * perfect.BaselineMedianEx;
            double profitEx = totalSaleEx - totalCostEx;
            if (totalCostEx <= 0 || profitEx < Math.Max(2.0, cfg.MinProfitEx))
                return results;

            double marginPct = (profitEx / totalCostEx) * 100.0;
            if (marginPct < 15.0)
                return results;

            int goldFloor = snapshot?.EffectiveGoldReserveFloor ?? cfg.GoldReserveFloor;
            int availGold = snapshot != null ? Math.Max(0, snapshot.Bankroll.Gold - goldFloor) : 100000;
            int estGoldFee = EstimateCurrencyExchangeGoldFee("Greater Iron Rune", sockets, greater.BaselineMedianEx)
                           + EstimateCurrencyExchangeGoldFee("Masterwork Rune", sockets, masterwork.BaselineMedianEx)
                           + EstimateCurrencyExchangeGoldFee("Orb of Extraction", 1, extraction.BaselineMedianEx)
                           + EstimateCurrencyExchangeGoldFee("exalted", totalSaleEx, 1.0);
            if (snapshot != null && estGoldFee > availGold)
                return results;

            double profitPer1kGold = estGoldFee > 0 ? (profitEx / estGoldFee) * 1000.0 : 0;

            results.Add(new ArbitrageOrder
            {
                HaveCurrency = "exalted",
                WantCurrency = "Perfect Iron Rune",
                GiveAmount = Math.Round(totalCostEx, 2),
                ExpectedReceiveAmount = sockets,
                BidRate = Math.Round(totalCostEx / sockets, 2),
                AskRate = Math.Round(perfect.BaselineMedianEx, 2),
                SpreadPct = Math.Round(marginPct, 1),
                NetProfitEx = Math.Round(profitEx, 2),
                ProfitMarginPct = Math.Round(marginPct, 1),
                GoldFee = estGoldFee,
                ProfitPer1kGold = Math.Round(profitPer1kGold, 2),
                HourlyVolumeEx = Math.Round(perfect.VelocityScore, 0),
                StatusMessage = $"[CRAFT] Rune Extraction ({sockets}S): Cost {totalCostEx:0.##}Ex -> {sockets}x Perfect Iron Rune ({totalSaleEx:0.##}Ex)"
            });

            return results;
        }

        private static readonly string[] LiquidEmotionChain =
        {
            "Diluted Liquid Ire",
            "Diluted Liquid Guilt",
            "Diluted Liquid Greed",
            "Liquid Paranoia",
            "Liquid Envy",
            "Liquid Disgust",
            "Liquid Despair",
            "Concentrated Liquid Fear",
            "Concentrated Liquid Suffering",
            "Concentrated Liquid Isolation"
        };

        /// <summary>
        /// Scans poe.ninja baselines for profitable 3-to-1 Reforging Bench upgrades
        /// (Essences, Runes, and Liquid Emotions) where Value(1x Tier N+1) > 3 * Value(1x Tier N).
        /// </summary>
        public static List<ArbitrageOrder> ScanReforgeArbitrage(
            IReadOnlyDictionary<string, FlipTarget> baselines,
            LiveCharacterSnapshot snapshot,
            FlipGuardrailConfig cfg)
        {
            var results = new List<ArbitrageOrder>();
            if (baselines == null || baselines.Count == 0)
                return results;

            int bankrollEx = snapshot?.Bankroll?.ExaltedOrbs ?? 100;
            double maxCostEx = Math.Max(10.0, bankrollEx * (cfg.MaxBankrollPct / 100.0));
            int goldFloor = snapshot?.EffectiveGoldReserveFloor ?? cfg.GoldReserveFloor;
            int availGold = snapshot != null ? Math.Max(0, snapshot.Bankroll.Gold - goldFloor) : 100000;

            void TryAddReforgePair(string lowName, string highName)
            {
                if (!baselines.TryGetValue(lowName, out var low) || !baselines.TryGetValue(highName, out var high))
                    return;
                if (low.BaselineMedianEx <= 0 || high.BaselineMedianEx <= 0)
                    return;

                double cost3Ex = low.BaselineMedianEx * 3.0;
                if (cost3Ex > maxCostEx)
                    return;

                double profitEx = high.BaselineMedianEx - cost3Ex;
                double spreadPct = (profitEx / cost3Ex) * 100.0;
                if (profitEx < Math.Max(1.0, cfg.MinProfitEx) || spreadPct < 15.0)
                    return;

                // Filter out zero-velocity traps
                double minVel = Math.Min(low.VelocityScore, high.VelocityScore);
                if (minVel < 10.0)
                    return;

                int estGoldFee = EstimateCurrencyExchangeGoldFee(lowName, 3.0, low.BaselineMedianEx)
                               + EstimateCurrencyExchangeGoldFee("exalted", high.BaselineMedianEx, 1.0);
                if (snapshot != null && estGoldFee > availGold)
                    return;

                double profitPer1kGold = estGoldFee > 0 ? (profitEx / estGoldFee) * 1000.0 : 0;

                results.Add(new ArbitrageOrder
                {
                    HaveCurrency = "exalted",
                    WantCurrency = lowName,
                    GiveAmount = Math.Round(cost3Ex, 2),
                    ExpectedReceiveAmount = 3,
                    BidRate = Math.Round(low.BaselineMedianEx, 2),
                    AskRate = Math.Round(high.BaselineMedianEx, 2),
                    SpreadPct = Math.Round(spreadPct, 1),
                    NetProfitEx = Math.Round(profitEx, 2),
                    ProfitMarginPct = Math.Round(spreadPct, 1),
                    GoldFee = estGoldFee,
                    ProfitPer1kGold = Math.Round(profitPer1kGold, 2),
                    HourlyVolumeEx = Math.Round(minVel, 0),
                    StatusMessage = $"[CRAFT] 3-to-1 Reforge: 3x {lowName} ({cost3Ex:0.##}Ex) -> 1x {highName} ({high.BaselineMedianEx:0.##}Ex)"
                });
            }

            foreach (var kvp in baselines)
            {
                string name = kvp.Key;
                if (name.StartsWith("Lesser Essence of ", StringComparison.OrdinalIgnoreCase))
                    TryAddReforgePair(name, name.Substring("Lesser ".Length));
                else if (name.StartsWith("Essence of ", StringComparison.OrdinalIgnoreCase))
                    TryAddReforgePair(name, "Greater " + name);
                else if (name.StartsWith("Lesser ", StringComparison.OrdinalIgnoreCase) && name.Contains("Rune", StringComparison.OrdinalIgnoreCase))
                    TryAddReforgePair(name, name.Substring("Lesser ".Length));
                else if (name.Contains("Rune", StringComparison.OrdinalIgnoreCase) &&
                         !name.StartsWith("Lesser ", StringComparison.OrdinalIgnoreCase) &&
                         !name.StartsWith("Greater ", StringComparison.OrdinalIgnoreCase))
                    TryAddReforgePair(name, "Greater " + name);
            }

            for (int i = 0; i < LiquidEmotionChain.Length - 1; i++)
                TryAddReforgePair(LiquidEmotionChain[i], LiquidEmotionChain[i + 1]);

            return results;
        }
    }
}
