#nullable enable
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using ForbiddenRitesMarketApp.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ForbiddenRitesMarketApp.Services
{
    /// <summary>
    /// Lightweight Streamable-HTTP MCP client for local PoB Redux (http://127.0.0.1:7315/mcp).
    /// Simulates candidate Trade2 items via checkpoint -> equip_item_raw -> build_summary -> rollback
    /// so ForbiddenRitesMarketApp displays exact PoB2 DPS, EHP, Spirit, and Resist deltas.
    /// </summary>
    public sealed class PobReduxMcpClient
    {
        private const string Endpoint = "http://127.0.0.1:7315/mcp";
        private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10) };
        private string _sessionId = string.Empty;
        private int _rpcId;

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

            string? token = ReadToken();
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

        private async Task<JToken?> CallToolAsync(string toolName, object arguments)
        {
            string? token = ReadToken();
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
            if (!resp.IsSuccessStatusCode)
            {
                _sessionId = string.Empty;
                return null;
            }

            string body = await resp.Content.ReadAsStringAsync();
            string? jsonLine = ExtractRpcJson(body);
            if (string.IsNullOrWhiteSpace(jsonLine))
                return null;

            var root = JObject.Parse(jsonLine);
            string? text = root["result"]?["content"]?.FirstOrDefault()?["text"]?.Value<string>();
            if (string.IsNullOrWhiteSpace(text))
                return null;

            return JToken.Parse(text);
        }

        private static HttpRequestMessage BuildRequest(object payload, string token, string? sessionId)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, Endpoint);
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
                "Weapon1" or "LeftHand" or "Weapon 1" => "Weapon 1",
                "Weapon2" or "RightHand" or "OffHand1" or "Weapon 2" => "Weapon 2",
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

        private static string BuildRawItemText(Trade2ListingItem item)
        {
            var sb = new StringBuilder();
            string rarity = string.IsNullOrWhiteSpace(item.Rarity) ? "RARE" : item.Rarity.ToUpperInvariant();
            sb.AppendLine($"Rarity: {rarity}");
            if (!string.IsNullOrWhiteSpace(item.Name))
                sb.AppendLine(item.Name);
            sb.AppendLine(!string.IsNullOrWhiteSpace(item.TypeLine) ? item.TypeLine : item.BaseType);
            if (item.BaseArmour > 0) sb.AppendLine($"Armour: {item.BaseArmour}");
            if (item.BaseEvasion > 0) sb.AppendLine($"Evasion: {item.BaseEvasion}");
            if (item.BaseEnergyShield > 0) sb.AppendLine($"Energy Shield: {item.BaseEnergyShield}");
            foreach (string mod in item.AllMods)
            {
                if (!string.IsNullOrWhiteSpace(mod))
                    sb.AppendLine(mod);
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
    }
}
