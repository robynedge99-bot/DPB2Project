using System.IO;
using System.Net;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ForbiddenRitesMarketApp.Services
{
    /// <summary>
    /// Localhost-only (127.0.0.1:17890) HTTP proxy exposing the WebView2-authenticated
    /// Trade2Client and Trade2RateLimiter to CLI tools (Search-Poe2Trade2.py) without
    /// writing session cookies to plaintext disk.
    /// </summary>
    public sealed class LocalTradeProxyServer : IDisposable
    {
        private readonly Trade2Client _trade2;
        private readonly EconomyRateService? _rates;
        private readonly HttpListener _listener = new();
        private CancellationTokenSource? _cts;
        private Task? _loopTask;

        public LocalTradeProxyServer(Trade2Client trade2, int port = 17890, EconomyRateService? rates = null)
        {
            _trade2 = trade2 ?? throw new ArgumentNullException(nameof(trade2));
            _rates = rates;
            _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        }

        public void Start()
        {
            if (_listener.IsListening) return;
            _cts = new CancellationTokenSource();
            _listener.Start();
            _loopTask = Task.Run(() => AcceptLoopAsync(_cts.Token));
        }

        private async Task AcceptLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested && _listener.IsListening)
            {
                HttpListenerContext ctx;
                try
                {
                    ctx = await _listener.GetContextAsync().ConfigureAwait(false);
                }
                catch (ObjectDisposedException) { break; }
                catch (HttpListenerException) { break; }
                catch { continue; }

                _ = Task.Run(() => HandleRequestAsync(ctx, ct), ct);
            }
        }

        private async Task HandleRequestAsync(HttpListenerContext ctx, CancellationToken ct)
        {
            int statusCode = 200;
            JObject payload;
            try
            {
                string path = ctx.Request.Url?.AbsolutePath?.TrimEnd('/') ?? "";
                string method = ctx.Request.HttpMethod.ToUpperInvariant();

                if (method == "GET" && path == "/api/session/status")
                {
                    payload = new JObject
                    {
                        ["ok"] = true,
                        ["authenticated"] = _trade2.HasSessionCookie,
                        ["hasCfClearance"] = !string.IsNullOrWhiteSpace(_trade2.CfClearance),
                        ["rateLimited"] = _trade2.RateLimiter.IsRateLimited,
                        ["retryAfterSeconds"] = _trade2.RateLimiter.GetBlockedRemainingSeconds()
                    };
                }
                else if (method == "POST" && path == "/api/trade2/query-and-fetch")
                {
                    using var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                    string body = await reader.ReadToEndAsync(ct).ConfigureAwait(false);
                    var reqJson = JObject.Parse(body);
                    string league = reqJson["league"]?.ToString() ?? "Runes of Aldur";
                    var queryObj = reqJson["query"] as JObject ?? throw new ArgumentException("Missing 'query' object.");
                    int limit = reqJson["limit"]?.Value<int>() ?? 5;

                    payload = await _trade2.ExecuteRawQueryAndFetchAsync(league, queryObj, limit, ct).ConfigureAwait(false);
                }
                else if (method == "POST" && path == "/api/trade2/price-check")
                {
                    using var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                    string body = await reader.ReadToEndAsync(ct).ConfigureAwait(false);
                    var reqJson = JObject.Parse(body);
                    string league = reqJson["league"]?.ToString() ?? "Runes of Aldur";
                    string itemName = reqJson["itemName"]?.ToString() ?? string.Empty;
                    string baseType = reqJson["baseType"]?.ToString() ?? string.Empty;
                    string rarity = reqJson["rarity"]?.ToString() ?? "Rare";
                    string category = reqJson["category"]?.ToString() ?? string.Empty;
                    int itemLevel = reqJson["itemLevel"]?.Value<int>() ?? 0;
                    int limit = reqJson["limit"]?.Value<int>() ?? 6;

                    var statFilters = new List<Trade2PriceCheckStatFilter>();
                    if (reqJson["statFilters"] is JArray sfArr)
                    {
                        foreach (var sf in sfArr.OfType<JObject>())
                        {
                            string id = sf["id"]?.ToString() ?? string.Empty;
                            double min = sf["min"]?.Value<double>() ?? 1.0;
                            if (!string.IsNullOrWhiteSpace(id))
                                statFilters.Add(new Trade2PriceCheckStatFilter { Id = id, Min = min });
                        }
                    }

                    var res = await _trade2.PriceCheckItemAsync(
                        league, itemName, baseType, rarity, category, itemLevel, statFilters, _rates, limit, ct).ConfigureAwait(false);

                    if (res.RateLimited)
                        statusCode = 429;

                    payload = JObject.FromObject(res);
                    payload["authenticated"] = _trade2.HasSessionCookie;
                }
                else
                {
                    statusCode = 404;
                    payload = new JObject { ["error"] = "Not found" };
                }
            }
            catch (Exception ex)
            {
                statusCode = ex.Message.Contains("HTTP 400") ? 400 :
                             ex.Message.Contains("HTTP 429") ? 429 : 500;
                payload = new JObject { ["error"] = ex.Message };
            }

            try
            {
                byte[] bytes = Encoding.UTF8.GetBytes(payload.ToString(Formatting.None));
                ctx.Response.StatusCode = statusCode;
                ctx.Response.ContentType = "application/json";
                ctx.Response.ContentLength64 = bytes.Length;
                await ctx.Response.OutputStream.WriteAsync(bytes, ct).ConfigureAwait(false);
                ctx.Response.Close();
            }
            catch { }
        }

        public void Dispose()
        {
            try { _cts?.Cancel(); } catch { }
            try { if (_listener.IsListening) _listener.Stop(); } catch { }
            try { _listener.Close(); } catch { }
            _cts?.Dispose();
        }
    }
}
