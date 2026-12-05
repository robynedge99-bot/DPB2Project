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
