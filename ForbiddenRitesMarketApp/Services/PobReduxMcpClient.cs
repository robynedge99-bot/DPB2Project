#nullable enable
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using ForbiddenRitesMarketApp.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ForbiddenRitesMarketApp.Services
{
    public sealed class PobRawItemMetadata
    {
        public int Quality { get; set; }
        public string Sockets { get; set; } = string.Empty;
        public string PhysicalDamage { get; set; } = string.Empty;
        public string ElementalDamage { get; set; } = string.Empty;
        public string CriticalHitChance { get; set; } = string.Empty;
        public string AttacksPerSecond { get; set; } = string.Empty;
        public double PhysicalDps { get; set; }
        public double ElementalDps { get; set; }
    }

    internal static class Trade2ListingMetadataCache
    {
        private static readonly ConditionalWeakTable<Trade2ListingItem, PobRawItemMetadata> Table = new();

        public static void Register(Trade2ListingItem item, PobRawItemMetadata metadata)
        {
            if (item == null || metadata == null) return;
            Table.AddOrUpdate(item, metadata);
        }

        public static bool TryGet(Trade2ListingItem item, out PobRawItemMetadata? metadata)
        {
            if (item != null && Table.TryGetValue(item, out var m))
            {
                metadata = m;
                return true;
            }
            metadata = null;
            return false;
        }
    }

    /// <summary>
    /// Lightweight Streamable-HTTP MCP client for local PoB Redux (http://127.0.0.1:7315/mcp).
    /// Simulates candidate Trade2 items via checkpoint -> equip_item_raw -> build_summary -> rollback
    /// so ForbiddenRitesMarketApp displays exact PoB2 DPS, EHP, Spirit, and Resist deltas.
    /// </summary>
    public sealed class PobReduxMcpClient
    {
        private const string DefaultEndpoint = "http://127.0.0.1:7315/mcp";
        private readonly HttpClient _http;
        private readonly string _endpoint;
        private readonly Func<string?> _tokenProvider;
        private readonly SemaphoreSlim _simLock = new(1, 1);
        private string _sessionId = string.Empty;
        private int _rpcId;

        public string CurrentSessionId => _sessionId;

        public PobReduxMcpClient()
        {
            _http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            _endpoint = DefaultEndpoint;
            _tokenProvider = ReadToken;
        }

        public PobReduxMcpClient(HttpMessageHandler handler, Func<string?>? tokenProvider = null, string? endpoint = null)
        {
            _http = new HttpClient(handler ?? throw new ArgumentNullException(nameof(handler)))
            {
                Timeout = TimeSpan.FromSeconds(10)
            };
            _endpoint = string.IsNullOrWhiteSpace(endpoint) ? DefaultEndpoint : endpoint;
            _tokenProvider = tokenProvider ?? ReadToken;
        }

        private static string? ReadToken()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string tokenPath = Path.Combine(appData, "dev.pobredux.desktop", "mcp-token");
            return File.Exists(tokenPath) ? File.ReadAllText(tokenPath).Trim() : null;
        }

        public async Task<bool> EnsureConnectedAsync()
        {
            if (!string.IsNullOrWhiteSpace(_sessionId))
                return true;

            string? token = _tokenProvider();
            if (string.IsNullOrWhiteSpace(token))
                return false;

            try
            {
                var initPayload = new
                {
                    jsonrpc = "2.0",
                    id = Interlocked.Increment(ref _rpcId),
                    method = "initialize",
                    @params = new
                    {
                        protocolVersion = "2025-03-26",
                        capabilities = new { },
                        clientInfo = new { name = "ForbiddenRitesMarketApp", version = "1.0" }
                    }
                };

                using var req = BuildRequest(initPayload, token, null);
                using var resp = await _http.SendAsync(req);
                if (!resp.IsSuccessStatusCode)
                    return false;

                if (resp.Headers.TryGetValues("mcp-session-id", out var values))
                    _sessionId = values.FirstOrDefault() ?? string.Empty;

                if (string.IsNullOrWhiteSpace(_sessionId))
                    return false;

                var notifyPayload = new { jsonrpc = "2.0", method = "notifications/initialized" };
                using var notifyReq = BuildRequest(notifyPayload, token, _sessionId);
                using var _ = await _http.SendAsync(notifyReq);
                return true;
            }
            catch
            {
                _sessionId = string.Empty;
                return false;
            }
        }

        public async Task<int> SimulateTopCandidatesAsync(IList<CandidateUpgradeResult> candidates, int maxToSimulate = 5)
        {
            if (candidates == null || candidates.Count == 0)
                return 0;

            await _simLock.WaitAsync().ConfigureAwait(false);
            try
            {
                if (!await EnsureConnectedAsync())
                    return 0;

                var targets = candidates
                    .Where(c => c.PassesConstraints)
                    .Take(maxToSimulate)
                    .ToList();

                if (targets.Count == 0)
                    return 0;

                string label = "marketapp_sim";
                var cp = await CallToolAsync("checkpoint", new { label });
                if (cp == null)
                    return 0;

                var baseSummary = await CallToolAsync("build_summary", new { });
                double baseMinionDps = baseSummary?["minionDPS"]?.Value<double>() ?? 0.0;

                int simulated = 0;
                foreach (var c in targets)
                {
                    try
                    {
                        string pobSlot = MapSlotToPob(c.SlotName);
                        string rawText = BuildRawItemText(c.Listing);
                        var equip = await CallToolAsync("equip_item_raw", new { slot = pobSlot, item_text = rawText });
                        if (equip?["ok"]?.Value<bool>() == true)
                        {
                            var delta = equip["delta"] as JObject;
                            double dpsDelta = delta?["CombinedDPS"]?.Value<double>() ?? 0.0;
                            if (Math.Abs(dpsDelta) < 0.01)
                                dpsDelta = delta?["FullDPS"]?.Value<double>() ?? 0.0;

                            double minionPct = 0.0;
                            if (Math.Abs(dpsDelta) < 0.01 && baseMinionDps > 0.0)
                            {
                                var afterSummary = await CallToolAsync("build_summary", new { });
                                double afterMinion = afterSummary?["minionDPS"]?.Value<double>() ?? baseMinionDps;
                                minionPct = ((afterMinion - baseMinionDps) / baseMinionDps) * 100.0;
                            }

                            c.PobSummary = FormatPobDelta(delta, dpsDelta, minionPct);
                            simulated++;
                        }
                        else
                        {
                            c.PobSummary = "Sim err";
                        }
                    }
                    catch
                    {
                        c.PobSummary = "Sim err";
                    }
                    finally
                    {
                        await CallToolAsync("rollback", new { label });
                    }
                }

                return simulated;
            }
            finally
            {
                _simLock.Release();
            }
        }

        private async Task<JToken?> CallToolAsync(string toolName, object arguments)
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (string.IsNullOrWhiteSpace(_sessionId) && !await EnsureConnectedAsync())
                    return null;

                string? token = _tokenProvider();
                if (string.IsNullOrWhiteSpace(token))
                    return null;

                var payload = new
                {
                    jsonrpc = "2.0",
                    id = Interlocked.Increment(ref _rpcId),
                    method = "tools/call",
                    @params = new { name = toolName, arguments }
                };

                using var req = BuildRequest(payload, token, _sessionId);
                using var resp = await _http.SendAsync(req);
                string body = await resp.Content.ReadAsStringAsync();

                if (!resp.IsSuccessStatusCode)
                {
                    bool isSessionHttpExpiry = resp.StatusCode == HttpStatusCode.BadRequest ||
                                               resp.StatusCode == HttpStatusCode.NotFound ||
                                               resp.StatusCode == HttpStatusCode.Unauthorized;
                    _sessionId = string.Empty;
                    if (isSessionHttpExpiry && attempt == 0)
                        continue;
                    return null;
                }

                string? jsonLine = ExtractRpcJson(body);
                if (string.IsNullOrWhiteSpace(jsonLine))
                    return null;

                JObject root;
                try { root = JObject.Parse(jsonLine); }
                catch { return null; }

                if (IsSessionInvalidJsonRpc(root))
                {
                    _sessionId = string.Empty;
                    if (attempt == 0)
                        continue;
                    return null;
                }

                if (root["error"] != null || root["result"]?["isError"]?.Value<bool>() == true)
                    return null;

                string? text = root["result"]?["content"]?.FirstOrDefault()?["text"]?.Value<string>();
                if (string.IsNullOrWhiteSpace(text))
                    return null;

                try { return JToken.Parse(text); }
                catch { return null; }
            }

            return null;
        }

        private static bool IsSessionInvalidJsonRpc(JObject root)
        {
            var err = root["error"];
            if (err != null)
            {
                string msg = (err["message"]?.Value<string>() ?? err.ToString()).ToLowerInvariant();
                if (msg.Contains("session") || msg.Contains("not initialized") || msg.Contains("expired"))
                    return true;
            }

            if (root["result"]?["isError"]?.Value<bool>() == true)
            {
                string errText = (root["result"]?["content"]?.FirstOrDefault()?["text"]?.Value<string>() ?? string.Empty).ToLowerInvariant();
                if (errText.Contains("session") || errText.Contains("not initialized") || errText.Contains("expired"))
                    return true;
            }

            return false;
        }

        private HttpRequestMessage BuildRequest(object payload, string token, string? sessionId)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, _endpoint);
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (!string.IsNullOrWhiteSpace(sessionId))
                req.Headers.Add("mcp-session-id", sessionId);

            req.Content = new StringContent(JsonConvert.SerializeObject(payload), Encoding.UTF8, "application/json");
            return req;
        }

        private static string? ExtractRpcJson(string body)
        {
            string trimmed = body.Trim();
            if (trimmed.StartsWith("{"))
                return trimmed;

            string? lastData = null;
            foreach (string line in body.Split('\n'))
            {
                string l = line.Trim();
                if (l.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                    lastData = l[5..].Trim();
            }
            return lastData;
        }

        private static string MapSlotToPob(string slotName)
        {
            return (slotName ?? string.Empty).Trim() switch
            {
                "PrimaryMainHand" or "MainHand" or "Weapon1" or "LeftHand" or "Weapon 1" => "Weapon 1",
                "PrimaryOffHand" or "OffHand" or "Weapon2" or "RightHand" or "OffHand1" or "Weapon 2" => "Weapon 2",
                "Helm" or "Head" or "Helmet" => "Helmet",
                "Chest" or "BodyArmour" or "Body Armour" => "Body Armour",
                "Gloves" => "Gloves",
                "Boots" => "Boots",
                "Neck" or "Amulet" => "Amulet",
                "LeftRing" or "Ring1" or "Ring 1" => "Ring 1",
                "RightRing" or "Ring2" or "Ring 2" => "Ring 2",
                "Belt" => "Belt",
                _ => slotName ?? "Body Armour"
            };
        }

        public static string BuildRawItemText(Trade2ListingItem item)
            => BuildRawItemText(item, null);

        public static string BuildRawItemText(Trade2ListingItem item, PobRawItemMetadata? metadata)
        {
            item ??= new Trade2ListingItem();
            PobRawItemMetadata? cached = null;
            if (metadata == null)
                Trade2ListingMetadataCache.TryGet(item, out cached);

            var meta = metadata ?? cached ?? new PobRawItemMetadata();

            int quality = meta.Quality;
            string sockets = meta.Sockets ?? string.Empty;
            string physDamage = meta.PhysicalDamage ?? string.Empty;
            string elemDamage = meta.ElementalDamage ?? string.Empty;
            string critChance = meta.CriticalHitChance ?? string.Empty;
            string aps = meta.AttacksPerSecond ?? string.Empty;
            double physDps = meta.PhysicalDps;
            double elemDps = meta.ElementalDps;
            int itemLevel = item.ItemLevel;

            var remainingMods = new List<string>();
            if (item.AllMods != null)
            {
                foreach (string rawMod in item.AllMods)
                {
                    if (string.IsNullOrWhiteSpace(rawMod))
                        continue;
                    string mod = rawMod.Trim();

                    if (mod.StartsWith("Quality:", StringComparison.OrdinalIgnoreCase))
                    {
                        if (quality <= 0)
                        {
                            string digits = new string(mod.Where(char.IsDigit).ToArray());
                            if (int.TryParse(digits, out int q)) quality = q;
                        }
                        continue;
                    }
                    if (mod.StartsWith("Sockets:", StringComparison.OrdinalIgnoreCase))
                    {
                        if (string.IsNullOrWhiteSpace(sockets))
                            sockets = mod["Sockets:".Length..].Trim();
                        continue;
                    }
                    if (mod.StartsWith("Item Level:", StringComparison.OrdinalIgnoreCase))
                    {
                        if (itemLevel <= 0)
                        {
                            string digits = new string(mod.Where(char.IsDigit).ToArray());
                            if (int.TryParse(digits, out int il)) itemLevel = il;
                        }
                        continue;
                    }
                    if (mod.StartsWith("Physical Damage:", StringComparison.OrdinalIgnoreCase))
                    {
                        if (string.IsNullOrWhiteSpace(physDamage))
                            physDamage = mod["Physical Damage:".Length..].Trim();
                        continue;
                    }
                    if (mod.StartsWith("Elemental Damage:", StringComparison.OrdinalIgnoreCase))
                    {
                        if (string.IsNullOrWhiteSpace(elemDamage))
                            elemDamage = mod["Elemental Damage:".Length..].Trim();
                        continue;
                    }
                    if (mod.StartsWith("Physical DPS:", StringComparison.OrdinalIgnoreCase))
                    {
                        if (physDps <= 0 && double.TryParse(mod["Physical DPS:".Length..].Trim(), out double pd))
                            physDps = pd;
                        continue;
                    }
                    if (mod.StartsWith("Elemental DPS:", StringComparison.OrdinalIgnoreCase))
                    {
                        if (elemDps <= 0 && double.TryParse(mod["Elemental DPS:".Length..].Trim(), out double ed))
                            elemDps = ed;
                        continue;
                    }
                    if (mod.StartsWith("Critical Hit Chance:", StringComparison.OrdinalIgnoreCase) ||
                        mod.StartsWith("Critical Strike Chance:", StringComparison.OrdinalIgnoreCase))
                    {
                        int colon = mod.IndexOf(':');
                        if (string.IsNullOrWhiteSpace(critChance) && colon >= 0)
                            critChance = mod[(colon + 1)..].Trim();
                        continue;
                    }
                    if (mod.StartsWith("Attacks per Second:", StringComparison.OrdinalIgnoreCase))
                    {
                        if (string.IsNullOrWhiteSpace(aps))
                            aps = mod["Attacks per Second:".Length..].Trim();
                        continue;
                    }

                    remainingMods.Add(mod);
                }
            }

            var sb = new StringBuilder();
            string rarity = string.IsNullOrWhiteSpace(item.Rarity) ? "RARE" : item.Rarity.ToUpperInvariant();
            sb.AppendLine($"Rarity: {rarity}");
            if (!string.IsNullOrWhiteSpace(item.Name))
                sb.AppendLine(item.Name);
            sb.AppendLine(!string.IsNullOrWhiteSpace(item.TypeLine) ? item.TypeLine : item.BaseType);

            bool hasStats = quality > 0 || !string.IsNullOrWhiteSpace(physDamage) || !string.IsNullOrWhiteSpace(elemDamage) ||
                            physDps > 0 || elemDps > 0 || !string.IsNullOrWhiteSpace(critChance) || !string.IsNullOrWhiteSpace(aps) ||
                            item.BaseArmour > 0 || item.BaseEvasion > 0 || item.BaseEnergyShield > 0;
            if (hasStats)
            {
                sb.AppendLine("--------");
                if (quality > 0) sb.AppendLine($"Quality: +{quality}%");
                if (!string.IsNullOrWhiteSpace(physDamage)) sb.AppendLine($"Physical Damage: {physDamage}");
                if (!string.IsNullOrWhiteSpace(elemDamage)) sb.AppendLine($"Elemental Damage: {elemDamage}");
                if (physDps > 0) sb.AppendLine($"Physical DPS: {physDps:0.##}");
                if (elemDps > 0) sb.AppendLine($"Elemental DPS: {elemDps:0.##}");
                if (!string.IsNullOrWhiteSpace(critChance)) sb.AppendLine($"Critical Hit Chance: {critChance}");
                if (!string.IsNullOrWhiteSpace(aps)) sb.AppendLine($"Attacks per Second: {aps}");
                if (item.BaseArmour > 0) sb.AppendLine($"Armour: {item.BaseArmour}");
                if (item.BaseEvasion > 0) sb.AppendLine($"Evasion: {item.BaseEvasion}");
                if (item.BaseEnergyShield > 0) sb.AppendLine($"Energy Shield: {item.BaseEnergyShield}");
            }

            if (item.ReqLevel > 0 || item.ReqStr > 0 || item.ReqDex > 0 || item.ReqInt > 0)
            {
                sb.AppendLine("--------");
                sb.AppendLine("Requirements:");
                if (item.ReqLevel > 0) sb.AppendLine($"Level: {item.ReqLevel}");
                if (item.ReqStr > 0) sb.AppendLine($"Str: {item.ReqStr}");
                if (item.ReqDex > 0) sb.AppendLine($"Dex: {item.ReqDex}");
                if (item.ReqInt > 0) sb.AppendLine($"Int: {item.ReqInt}");
            }

            if (!string.IsNullOrWhiteSpace(sockets))
            {
                sb.AppendLine("--------");
                sb.AppendLine($"Sockets: {sockets}");
            }
            if (itemLevel > 0)
            {
                sb.AppendLine("--------");
                sb.AppendLine($"Item Level: {itemLevel}");
            }

            if (remainingMods.Count > 0)
            {
                sb.AppendLine("--------");
                foreach (string mod in remainingMods)
                    sb.AppendLine(mod);
            }

            if (item.Corrupted)
            {
                sb.AppendLine("--------");
                sb.AppendLine("Corrupted");
            }

            return sb.ToString();
        }

        private static string FormatPobDelta(JObject? delta, double dpsDelta, double minionPct)
        {
            var parts = new List<string>();
            if (Math.Abs(minionPct) >= 0.5)
                parts.Add($"{(minionPct >= 0 ? "+" : "")}{minionPct:0}% MinionDPS");
            else if (Math.Abs(dpsDelta) >= 1.0)
                parts.Add($"{(dpsDelta >= 0 ? "+" : "")}{dpsDelta:0} DPS");

            double ehp = delta?["TotalEHP"]?.Value<double>() ?? 0.0;
            if (Math.Abs(ehp) >= 1.0)
                parts.Add($"{(ehp >= 0 ? "+" : "")}{ehp:0} EHP");

            double spirit = delta?["Spirit"]?.Value<double>() ?? 0.0;
            if (Math.Abs(spirit) >= 1.0)
                parts.Add($"{(spirit >= 0 ? "+" : "")}{spirit:0} Spirit");

            double life = delta?["Life"]?.Value<double>() ?? 0.0;
            if (Math.Abs(life) >= 1.0)
                parts.Add($"{(life >= 0 ? "+" : "")}{life:0} Life");

            double es = delta?["EnergyShield"]?.Value<double>() ?? 0.0;
            if (Math.Abs(es) >= 1.0)
                parts.Add($"{(es >= 0 ? "+" : "")}{es:0} ES");

            return parts.Count > 0 ? string.Join(" | ", parts.Take(3)) : "Neutral";
        }

        public async Task<JToken?> GetCharacterInfoAsync()
        {
            if (!await EnsureConnectedAsync().ConfigureAwait(false))
                return null;
            return await CallToolAsync("get_character", new { }).ConfigureAwait(false);
        }

        public async Task<JToken?> GetWeightedTradeLinkAsync(string slot, string? league = null)
        {
            if (string.IsNullOrWhiteSpace(slot) || !await EnsureConnectedAsync().ConfigureAwait(false))
                return null;
            object args = string.IsNullOrWhiteSpace(league)
                ? new { slot = MapSlotToPob(slot) }
                : new { slot = MapSlotToPob(slot), league };
            return await CallToolAsync("weighted_trade_link", args).ConfigureAwait(false);
        }

        public async Task<JToken?> GetTreeSuggestionsAsync(int count = 5)
        {
            if (!await EnsureConnectedAsync().ConfigureAwait(false))
                return null;
            return await CallToolAsync("tree_suggest", new { count = Math.Clamp(count, 1, 20) }).ConfigureAwait(false);
        }
    }
}
