using System.IO;
using System.Net.Http;
using System.Text;
using ForbiddenRitesMarketApp.Models;
using Newtonsoft.Json;

namespace ForbiddenRitesMarketApp.Services
{
    /// <summary>
    /// Connects to ForbiddenRitesBot's MarketBridgeService (http://127.0.0.1:17889/)
    /// with automatic fallback to DPB2_Live/Plugins/ForbiddenRitesBot/*.json when the bot is paused.
    /// </summary>
    public sealed class BotBridgeClient
    {
        private const string BaseUrl = "http://127.0.0.1:17889";
        private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(2) };
        private readonly string _pluginDir;

        public bool IsHttpConnected { get; private set; }

        public BotBridgeClient()
        {
            string baseDir = AppContext.BaseDirectory;
            var dir = new DirectoryInfo(baseDir);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "DPB2_Live")))
                dir = dir.Parent;

            _pluginDir = dir != null
                ? Path.Combine(dir.FullName, "DPB2_Live", "Plugins", "ForbiddenRitesBot")
                : Path.Combine(baseDir, "Plugins", "ForbiddenRitesBot");
        }

        public async Task<LiveCharacterSnapshot> GetSnapshotAsync()
        {
            try
            {
                string json = await _http.GetStringAsync($"{BaseUrl}/api/snapshot");
                IsHttpConnected = true;
                return JsonConvert.DeserializeObject<LiveCharacterSnapshot>(json);
            }
            catch
            {
                IsHttpConnected = false;
                string path = Path.Combine(_pluginDir, "LiveCharacterSnapshot.json");
                if (File.Exists(path))
                {
                    try
                    {
                        return JsonConvert.DeserializeObject<LiveCharacterSnapshot>(await File.ReadAllTextAsync(path));
                    }
                    catch { }
                }
                return null;
            }
        }

        public async Task<List<MarketBuyOrder>> GetOrdersAsync()
        {
            try
            {
                string json = await _http.GetStringAsync($"{BaseUrl}/api/orders");
                return JsonConvert.DeserializeObject<List<MarketBuyOrder>>(json) ?? new();
            }
            catch
            {
                string path = Path.Combine(_pluginDir, "PendingMarketBuyQueue.json");
                if (File.Exists(path))
                {
                    try
                    {
                        return JsonConvert.DeserializeObject<List<MarketBuyOrder>>(await File.ReadAllTextAsync(path)) ?? new();
                    }
                    catch { }
                }
                return new();
            }
        }

        public async Task<(bool Ok, string Message)> QueueBuyOrderAsync(MarketBuyOrder order)
        {
            try
            {
                string payload = JsonConvert.SerializeObject(order);
                using var content = new StringContent(payload, Encoding.UTF8, "application/json");
                using var resp = await _http.PostAsync($"{BaseUrl}/api/queue-buy", content);
                string body = await resp.Content.ReadAsStringAsync();
                if (resp.IsSuccessStatusCode)
                    return (true, $"Queued via HTTP bridge (Order {order.OrderId[..8]})");
                return (false, $"Bridge HTTP {(int)resp.StatusCode}: {body}");
            }
            catch
            {
                // Durable file fallback
                try
                {
                    Directory.CreateDirectory(_pluginDir);
                    string path = Path.Combine(_pluginDir, "PendingMarketBuyQueue.json");
                    var list = File.Exists(path)
                        ? JsonConvert.DeserializeObject<List<MarketBuyOrder>>(await File.ReadAllTextAsync(path)) ?? new()
                        : new List<MarketBuyOrder>();
                    list.Add(order);
                    await File.WriteAllTextAsync(path, JsonConvert.SerializeObject(list, Formatting.Indented));
                    return (true, $"Queued to file fallback (bot offline/paused) — Order {order.OrderId[..8]}");
                }
                catch (Exception ex)
                {
                    return (false, $"Queue failed: {ex.Message}");
                }
            }
        }

        public async Task ClearCompletedOrdersAsync()
        {
            try
            {
                using var resp = await _http.PostAsync($"{BaseUrl}/api/orders/clear", new StringContent("{}", Encoding.UTF8, "application/json"));
            }
            catch
            {
                string path = Path.Combine(_pluginDir, "PendingMarketBuyQueue.json");
                if (File.Exists(path))
                {
                    var list = JsonConvert.DeserializeObject<List<MarketBuyOrder>>(await File.ReadAllTextAsync(path)) ?? new();
                    list.RemoveAll(o => o.Status != "Pending" && o.Status != "Teleporting");
                    await File.WriteAllTextAsync(path, JsonConvert.SerializeObject(list, Formatting.Indented));
                }
            }
        }

        public async Task<(bool Ok, string Message)> QueueArbitrageOrderAsync(ArbitrageOrder order)
        {
            try
            {
                string payload = JsonConvert.SerializeObject(order);
                using var content = new StringContent(payload, Encoding.UTF8, "application/json");
                using var resp = await _http.PostAsync($"{BaseUrl}/api/queue-arbitrage", content);
                string body = await resp.Content.ReadAsStringAsync();
                if (resp.IsSuccessStatusCode)
                    return (true, $"Queued Arbitrage via HTTP bridge ({order.PairDisplay}, +{order.NetProfitEx:0.##} Ex)");
                return (false, $"Bridge HTTP {(int)resp.StatusCode}: {body}");
            }
            catch
            {
                try
                {
                    Directory.CreateDirectory(_pluginDir);
                    string path = Path.Combine(_pluginDir, "PendingArbitrageQueue.json");
                    var list = File.Exists(path)
                        ? JsonConvert.DeserializeObject<List<ArbitrageOrder>>(await File.ReadAllTextAsync(path)) ?? new()
                        : new List<ArbitrageOrder>();
                    list.Add(order);
                    await File.WriteAllTextAsync(path, JsonConvert.SerializeObject(list, Formatting.Indented));
                    return (true, $"Queued Arbitrage to file fallback ({order.PairDisplay})");
                }
                catch (Exception ex)
                {
                    return (false, $"Arbitrage queue failed: {ex.Message}");
                }
            }
        }

        public async Task<List<ArbitrageOrder>> GetArbitrageOrdersAsync()
        {
            try
            {
                string json = await _http.GetStringAsync($"{BaseUrl}/api/arbitrage-orders");
                return JsonConvert.DeserializeObject<List<ArbitrageOrder>>(json) ?? new();
            }
            catch
            {
                string path = Path.Combine(_pluginDir, "PendingArbitrageQueue.json");
                if (File.Exists(path))
                {
                    try
                    {
                        return JsonConvert.DeserializeObject<List<ArbitrageOrder>>(await File.ReadAllTextAsync(path)) ?? new();
                    }
                    catch { }
                }
                return new();
            }
        }

        public static bool ValidateOrderSafety(
            MarketBuyOrder order,
            LiveCharacterSnapshot snapshot,
            UpgradeEvaluationOptions options,
            out string rejectReason)
        {
            rejectReason = string.Empty;
            if (order == null)
            {
                rejectReason = "Order is null.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(order.HideoutToken))
            {
                rejectReason = "Missing hideout_token.";
                return false;
            }

            int goldFloor = options?.GoldReserveFloorOverride ?? snapshot?.EffectiveGoldReserveFloor ?? 30000;
            if (snapshot?.Bankroll != null && order.GoldFee > 0 && snapshot.Bankroll.Gold - order.GoldFee < goldFloor)
            {
                rejectReason = $"GoldFee {order.GoldFee} breaches reserve floor {goldFloor:N0} (Gold={snapshot.Bankroll.Gold:N0}).";
                return false;
            }

            if (!order.IsFlipOrder)
            {
                if (snapshot != null &&
                    !snapshot.EternalLifeAllocated &&
                    !string.IsNullOrWhiteSpace(order.ItemName) &&
                    (order.ItemName.Contains("Atziri's Disdain", StringComparison.OrdinalIgnoreCase) ||
                     order.ItemName.Contains("Atziris Disdain", StringComparison.OrdinalIgnoreCase)))
                {
                    rejectReason = "Blocked Atziri's Disdain: Eternal Life passive is not allocated.";
                    return false;
                }

                double? maxEx = options?.MaxExaltBudget ?? (order.MaxExaltBudget > 0 ? order.MaxExaltBudget : null);
                double? maxDiv = options?.MaxDivineBudget ?? (order.MaxDivineBudget >= 0 ? order.MaxDivineBudget : null);
                bool isDivine = (order.PriceCurrency ?? string.Empty).Contains("divine", StringComparison.OrdinalIgnoreCase);

                if (isDivine)
                {
                    if (maxDiv.HasValue && order.PriceAmount > maxDiv.Value)
                    {
                        rejectReason = $"Price {order.PriceAmount:0.##} Div exceeds MaxDiv {maxDiv.Value:0.##}.";
                        return false;
                    }
                    if (!maxDiv.HasValue && maxEx.HasValue && order.NormalizedPriceEx > maxEx.Value)
                    {
                        rejectReason = $"Price {order.NormalizedPriceEx:0.##} Ex exceeds MaxEx {maxEx.Value:0.##}.";
                        return false;
                    }
                }
                else if (maxDiv.HasValue && maxDiv.Value > 0 && (!maxEx.HasValue || maxEx.Value <= 0))
                {
                    double maxExEquiv = maxDiv.Value * 380.0;
                    if (order.NormalizedPriceEx > maxExEquiv)
                    {
                        rejectReason = $"Price {order.NormalizedPriceEx:0.##} Ex exceeds MaxDivEquiv {maxExEquiv:0.##} Ex.";
                        return false;
                    }
                }
                else if (maxEx.HasValue && order.NormalizedPriceEx > maxEx.Value)
                {
                    rejectReason = $"Price {order.NormalizedPriceEx:0.##} Ex exceeds MaxEx {maxEx.Value:0.##}.";
                    return false;
                }
            }

            return true;
        }

        public async Task<(bool Ok, string Message)> StageUpgradeAlertsAsync(IEnumerable<StagedUpgradeAlert> alerts)
        {
            var list = (alerts ?? Enumerable.Empty<StagedUpgradeAlert>()).Where(a => a != null).ToList();
            if (list.Count == 0)
                return (true, "No new upgrades to stage.");

            try
            {
                string payload = JsonConvert.SerializeObject(list);
                using var content = new StringContent(payload, Encoding.UTF8, "application/json");
                using var resp = await _http.PostAsync($"{BaseUrl}/api/stage-upgrades", content);
                string body = await resp.Content.ReadAsStringAsync();
                if (resp.IsSuccessStatusCode)
                    return (true, $"Staged {list.Count} upgrade alert(s) to bot bridge.");
                return (false, $"Stage HTTP {(int)resp.StatusCode}: {body}");
            }
            catch
            {
                try
                {
                    Directory.CreateDirectory(_pluginDir);
                    string path = Path.Combine(_pluginDir, "StagedUpgradeAlerts.json");
                    var existing = File.Exists(path)
                        ? JsonConvert.DeserializeObject<List<StagedUpgradeAlert>>(await File.ReadAllTextAsync(path)) ?? new()
                        : new List<StagedUpgradeAlert>();
                    var seenIds = new HashSet<string>(
                        existing.Select(x => x.ItemId).Where(id => !string.IsNullOrWhiteSpace(id)),
                        StringComparer.OrdinalIgnoreCase);

                    int added = 0;
                    foreach (var a in list)
                    {
                        if (!string.IsNullOrWhiteSpace(a.ItemId) && !seenIds.Add(a.ItemId))
                            continue;
                        existing.Insert(0, a);
                        added++;
                    }
                    while (existing.Count > 100)
                        existing.RemoveAt(existing.Count - 1);

                    await File.WriteAllTextAsync(path, JsonConvert.SerializeObject(existing, Formatting.Indented));
                    return (true, $"Staged {added} upgrade alert(s) to file fallback.");
                }
                catch (Exception ex)
                {
                    return (false, $"Stage failed: {ex.Message}");
                }
            }
        }

        public async Task<List<StagedUpgradeAlert>> GetStagedUpgradeAlertsAsync()
        {
            try
            {
                string json = await _http.GetStringAsync($"{BaseUrl}/api/staged-upgrades");
                return JsonConvert.DeserializeObject<List<StagedUpgradeAlert>>(json) ?? new();
            }
            catch
            {
                string path = Path.Combine(_pluginDir, "StagedUpgradeAlerts.json");
                if (File.Exists(path))
                {
                    try
                    {
                        return JsonConvert.DeserializeObject<List<StagedUpgradeAlert>>(await File.ReadAllTextAsync(path)) ?? new();
                    }
                    catch { }
                }
                return new();
            }
        }

        public async Task ClearStagedUpgradeAlertsAsync()
        {
            try
            {
                using var resp = await _http.PostAsync($"{BaseUrl}/api/staged-upgrades/clear", new StringContent("{}", Encoding.UTF8, "application/json"));
            }
            catch
            {
                string path = Path.Combine(_pluginDir, "StagedUpgradeAlerts.json");
                if (File.Exists(path))
                {
                    try { await File.WriteAllTextAsync(path, "[]"); } catch { }
                }
            }
        }

        public async Task<List<ProfitLedgerEntry>> GetProfitLedgerAsync()
        {
            try
            {
                string json = await _http.GetStringAsync($"{BaseUrl}/api/profit-ledger");
                return JsonConvert.DeserializeObject<List<ProfitLedgerEntry>>(json) ?? new();
            }
            catch
            {
                string path = Path.Combine(_pluginDir, "ProfitLedger.json");
                if (File.Exists(path))
                {
                    try
                    {
                        return JsonConvert.DeserializeObject<List<ProfitLedgerEntry>>(await File.ReadAllTextAsync(path)) ?? new();
                    }
                    catch { }
                }
                return new();
            }
        }
    }
}
