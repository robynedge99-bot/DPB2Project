using System.IO;
using System.Net.WebSockets;
using System.Text;
using ForbiddenRitesMarketApp.Models;
using Newtonsoft.Json.Linq;

namespace ForbiddenRitesMarketApp.Services
{
    /// <summary>
    /// Authenticated WebSocket live-sniping client for
    /// wss://www.pathofexile.com/api/trade2/live/poe2/{league}/{queryId}.
    /// Sends POESESSID / cf_clearance cookies, auto-reconnects with exponential backoff,
    /// and batches incoming IDs through Trade2Client.FetchListingsAsync (respecting Trade2RateLimiter).
    /// </summary>
    public sealed class Trade2LiveSniper : IDisposable
    {
        private readonly Trade2Client _trade2;
        private CancellationTokenSource _cts;
        private Task _runTask;

        public bool IsRunning => _runTask != null && !_runTask.IsCompleted;
        public string ActiveLeague { get; private set; } = string.Empty;
        public string ActiveQueryId { get; private set; } = string.Empty;

        public event Action<List<Trade2ListingItem>> ListingsReceived;
        public event Action<string> StatusChanged;

        public Trade2LiveSniper(Trade2Client trade2)
        {
            _trade2 = trade2;
        }

        public async Task StartAsync(string league, string queryId)
        {
            await StopAsync();

            if (string.IsNullOrWhiteSpace(_trade2.PoeSessId))
            {
                StatusChanged?.Invoke("Live Sniper requires POESESSID (log in via Tab 3 first).");
                return;
            }
            if (string.IsNullOrWhiteSpace(league) || string.IsNullOrWhiteSpace(queryId))
            {
                StatusChanged?.Invoke("Live Sniper requires both League and Query ID.");
                return;
            }

            ActiveLeague = league.Trim();
            ActiveQueryId = queryId.Trim();
            _cts = new CancellationTokenSource();
            _runTask = RunLoopAsync(ActiveLeague, ActiveQueryId, _cts.Token);
        }

        public async Task StopAsync()
        {
            if (_cts != null)
            {
                try { _cts.Cancel(); } catch { }
                if (_runTask != null)
                {
                    try { await _runTask.ConfigureAwait(false); } catch { }
                }
                _cts.Dispose();
                _cts = null;
                _runTask = null;
            }
            StatusChanged?.Invoke("Live Sniper: Stopped");
        }

        private async Task RunLoopAsync(string league, string queryId, CancellationToken ct)
        {
            int backoffSec = 2;
            string wsUrl = $"wss://www.pathofexile.com/api/trade2/live/poe2/{Uri.EscapeDataString(league)}/{Uri.EscapeDataString(queryId)}";

            while (!ct.IsCancellationRequested)
            {
                using var ws = new ClientWebSocket();
                try
                {
                    string cookieHeader = $"POESESSID={_trade2.PoeSessId}";
                    if (!string.IsNullOrWhiteSpace(_trade2.CfClearance))
                        cookieHeader += $"; cf_clearance={_trade2.CfClearance}";

                    ws.Options.SetRequestHeader("Cookie", cookieHeader);
                    ws.Options.SetRequestHeader("User-Agent", _trade2.UserAgent);
                    ws.Options.SetRequestHeader("Origin", "https://www.pathofexile.com");

                    StatusChanged?.Invoke($"Live Sniper: Connecting to {league}/{queryId}...");
                    await ws.ConnectAsync(new Uri(wsUrl), ct).ConfigureAwait(false);

                    backoffSec = 2;
                    StatusChanged?.Invoke($"Live Sniper: Connected ({league}/{queryId})");

                    var buffer = new byte[16384];
                    while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                    {
                        using var ms = new MemoryStream();
                        WebSocketReceiveResult result;
                        do
                        {
                            result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct).ConfigureAwait(false);
                            if (result.MessageType == WebSocketMessageType.Close)
                            {
                                StatusChanged?.Invoke($"Live Sniper: Server closed ({result.CloseStatus})");
                                break;
                            }
                            if (result.Count > 0)
                                ms.Write(buffer, 0, result.Count);
                        }
                        while (!result.EndOfMessage);

                        if (result.MessageType == WebSocketMessageType.Close)
                            break;

                        string msg = Encoding.UTF8.GetString(ms.ToArray());
                        if (string.IsNullOrWhiteSpace(msg)) continue;

                        await HandleMessageAsync(queryId, msg, ct).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    StatusChanged?.Invoke($"Live Sniper error: {ex.Message} — reconnecting in {backoffSec}s");
                }

                if (ct.IsCancellationRequested) break;
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(backoffSec), ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { break; }
                backoffSec = Math.Min(30, backoffSec * 2);
            }
        }

        private async Task HandleMessageAsync(string queryId, string rawJson, CancellationToken ct)
        {
            try
            {
                var obj = JObject.Parse(rawJson);
                if (obj["new"] is not JArray newArr || newArr.Count == 0)
                    return;

                var ids = newArr.Select(t => t.ToString()).Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
                if (ids.Count == 0) return;

                StatusChanged?.Invoke($"Live Sniper: +{ids.Count} new listing(s) — fetching via rate limiter...");
                var listings = await _trade2.FetchListingsAsync(queryId, ids, Math.Min(10, ids.Count), ct).ConfigureAwait(false);
                if (listings.Count > 0)
                    ListingsReceived?.Invoke(listings);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                StatusChanged?.Invoke($"Live Sniper fetch warning: {ex.Message}");
            }
        }

        public void Dispose()
        {
            try { _cts?.Cancel(); } catch { }
            _cts?.Dispose();
        }
    }
}
