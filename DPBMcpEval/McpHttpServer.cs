using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DreamPoeBot.Loki.Bot;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.Objects;
using log4net;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace McpEval
{
    /// <summary>
    /// HTTP server implementing MCP protocol with JSON-RPC 2.0.
    /// Adapted from ExportGlobals McpServer.cs for .NET Framework 4.8.
    /// </summary>
    public class McpHttpServer : IDisposable
    {
        private const string ProtocolVersion = "2024-11-05";
        private const string ServerName = "dreampoebot-eval";
        private const string ServerVersion = "1.0.0";
        private const int DefaultTimeoutSeconds = 30;
        private sealed class PendingEvalItem
        {
            public string Code { get; init; }
            public TaskCompletionSource<ScriptCompiler.ScriptResult> Tcs { get; } = new TaskCompletionSource<ScriptCompiler.ScriptResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            public CancellationToken CancellationToken { get; init; }
        }
        private static readonly ConcurrentQueue<PendingEvalItem> PendingEvals = new ConcurrentQueue<PendingEvalItem>();
        private static readonly ScriptCompiler SharedTickCompiler = new ScriptCompiler();
        private static readonly ConcurrentDictionary<string, PropertyInfo> CachedUiIsOpenedProps = new ConcurrentDictionary<string, PropertyInfo>(StringComparer.Ordinal);
        private static readonly ConcurrentDictionary<string, PropertyInfo> CachedInGameStateBoolProps = new ConcurrentDictionary<string, PropertyInfo>(StringComparer.Ordinal);
        private static readonly ConcurrentDictionary<string, bool> CachedUiIsStatic = new ConcurrentDictionary<string, bool>(StringComparer.Ordinal);
        private static readonly ConcurrentDictionary<string, PropertyInfo> CachedUiInstanceProps = new ConcurrentDictionary<string, PropertyInfo>(StringComparer.Ordinal);
        private static Type _cachedAtlasPropsForType;
        private static PropertyInfo _atlasCurrentPhaseProp, _atlasGoalSummaryProp, _atlasCorePtsProp;
        private static FieldInfo _atlasCorePtsField;
        private static MethodInfo _atlasGetTierRangeMi, _atlasGetQuestsMi, _atlasTryParseMonstersMi, _atlasIsDeliriumActiveMi, _atlasIsBossRushMi, _atlasGetMapPoiMi;

        public static void DrainPendingEvals(int maxPerTick = 4)
        {
            int roProcessed = 0;
            while (roProcessed < 8 && PendingReadOnlyActions.TryDequeue(out var ro))
            {
                roProcessed++;
                if (ro.Ct.IsCancellationRequested)
                {
                    ro.Tcs.TrySetCanceled(ro.Ct);
                    continue;
                }
                try { ro.Tcs.TrySetResult(ro.Fn()); }
                catch (Exception ex) { ro.Tcs.TrySetException(ex); }
            }

            int processed = 0;
            while (processed < maxPerTick && PendingEvals.TryDequeue(out var item))
            {
                processed++;
                if (item.CancellationToken.IsCancellationRequested)
                {
                    item.Tcs.TrySetCanceled(item.CancellationToken);
                    continue;
                }
                try
                {
                    var result = SharedTickCompiler.CompileAndExecute(item.Code);
                    item.Tcs.TrySetResult(result);
                }
                catch (Exception ex)
                {
                    item.Tcs.TrySetException(ex);
                }
            }
        }

        private static bool IsLoopbackOrigin(string origin)
        {
            if (string.IsNullOrWhiteSpace(origin))
                return true;
            if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri))
                return false;
            return uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) &&
                   (uri.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
                    uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                    uri.Host.Equals("::1", StringComparison.OrdinalIgnoreCase) ||
                    uri.Host.Equals("[::1]", StringComparison.OrdinalIgnoreCase));
        }

        private static void AddUiIfOpened(List<string> openUis, string name, Func<bool> probe)
        {
            try
            {
                if (probe())
                    openUis.Add(name);
            }
            catch { }
        }

        private const double TickSnapshotPublishIntervalMs = 150.0;
        private const double TickSnapshotFreshnessWindowMs = 3000.0;

        private sealed class CachedTickSnapshot
        {
            public CachedTickSnapshot(
                Dictionary<string, object> payload,
                long capturedTimestamp,
                bool botRunning,
                bool inGame,
                uint areaHash,
                bool isDead)
            {
                Payload = payload;
                CapturedTimestamp = capturedTimestamp;
                BotRunning = botRunning;
                InGame = inGame;
                AreaHash = areaHash;
                IsDead = isDead;
            }

            public Dictionary<string, object> Payload { get; }
            public long CapturedTimestamp { get; }
            public bool BotRunning { get; }
            public bool InGame { get; }
            public uint AreaHash { get; }
            public bool IsDead { get; }
        }

        private static readonly ILog Log = DreamPoeBot.Loki.Common.Logger.GetLoggerInstanceForType();
        private static Dictionary<string, object> _lastDeathSummary;
        private static CachedTickSnapshot _cachedTickSnapshot;
        private static Type _cachedAtlasServiceType;

        private readonly object _lifecycleLock = new object();
        private HttpListener _listener;
        private CancellationTokenSource _cts;
        private Task _serverTask;
        private readonly ScriptCompiler _compiler = new ScriptCompiler();
        private readonly int _port;
        private string _sessionId;

        public bool IsRunning => _listener?.IsListening ?? false;
        public string Endpoint => $"http://localhost:{_port}/mcp";

        public McpHttpServer(int port = 5100)
        {
            _port = port;
        }

        public void Start()
        {
            lock (_lifecycleLock)
            {
                if (IsRunning) return;

                HttpListener listener = null;
                CancellationTokenSource cts = null;
                try
                {
                    listener = new HttpListener();
                    listener.Prefixes.Add($"http://127.0.0.1:{_port}/");
                    listener.Prefixes.Add($"http://localhost:{_port}/");
                    listener.Start();

                    cts = new CancellationTokenSource();
                    var token = cts.Token;
                    _listener = listener;
                    _cts = cts;
                    _serverTask = Task.Run(() => ListenAsync(listener, token), token);

                    Log.Info($"[McpEval] MCP server started on {Endpoint}");
                }
                catch (Exception ex)
                {
                    try { cts?.Cancel(); } catch { }
                    try { listener?.Close(); } catch { }
                    try { cts?.Dispose(); } catch { }
                    _listener = null;
                    _cts = null;
                    _serverTask = null;
                    Log.Error($"[McpEval] Failed to start MCP server: {ex.Message}", ex);
                    throw;
                }
            }
        }

        public void Stop()
        {
            HttpListener listener;
            CancellationTokenSource cts;
            Task serverTask;

            lock (_lifecycleLock)
            {
                listener = _listener;
                cts = _cts;
                serverTask = _serverTask;
                _listener = null;
                _cts = null;
                _serverTask = null;
            }

            if (listener == null && cts == null && serverTask == null)
                return;

            try
            {
                try { cts?.Cancel(); } catch { }
                try { listener?.Stop(); } catch { }
                if (serverTask != null)
                {
                    try { serverTask.Wait(TimeSpan.FromSeconds(2)); } catch { }
                }
                Log.Info("[McpEval] MCP server stopped");
            }
            catch (Exception ex)
            {
                Log.Error($"[McpEval] Error stopping MCP server: {ex.Message}", ex);
            }
            finally
            {
                try { listener?.Close(); } catch { }
                try { cts?.Dispose(); } catch { }
            }
        }

        private async Task ListenAsync(HttpListener listener, CancellationToken ct)
        {
            while (!ct.IsCancellationRequested && listener != null && listener.IsListening)
            {
                try
                {
                    var context = await listener.GetContextAsync().ConfigureAwait(false);
                    var _ = Task.Run(() => HandleRequestAsync(context, ct), ct);
                }
                catch (HttpListenerException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    if (ct.IsCancellationRequested) break;
                    Log.Error($"[McpEval] Listener error: {ex.Message}", ex);
                }
            }
        }

        private async Task HandleRequestAsync(HttpListenerContext context, CancellationToken ct)
        {
            var response = context.Response;
            response.ContentType = "application/json";

            // Security: Block cross-origin browser requests (prevents arbitrary website -> localhost RCE).
            string origin = context.Request.Headers["Origin"];
            if (!IsLoopbackOrigin(origin))
            {
                response.StatusCode = 403;
                response.Close();
                return;
            }
            if (!string.IsNullOrWhiteSpace(origin))
            {
                response.Headers.Add("Access-Control-Allow-Origin", origin);
                response.Headers.Add("Vary", "Origin");
            }
            response.Headers.Add("Access-Control-Allow-Methods", "GET, POST, OPTIONS");
            response.Headers.Add("Access-Control-Allow-Headers",
                "Content-Type, Accept, MCP-Protocol-Version, Mcp-Session-Id");

            try
            {
                if (context.Request.HttpMethod == "OPTIONS")
                {
                    response.StatusCode = 204;
                    response.Close();
                    return;
                }

                var path = context.Request.Url?.AbsolutePath ?? "/";
                if (path == "/health")
                {
                    if (context.Request.HttpMethod != "GET")
                    {
                        response.StatusCode = 405;
                        response.Close();
                        return;
                    }

                    await SendResponseAsync(response, CollectHealthSnapshot(), ct).ConfigureAwait(false);
                    return;
                }

                if (path != "/mcp" && path != "/")
                {
                    response.StatusCode = 404;
                    response.Close();
                    return;
                }

                if (context.Request.HttpMethod != "POST")
                {
                    response.StatusCode = 405;
                    response.Close();
                    return;
                }

                string body;
                var reqEnc = context.Request.ContentEncoding;
                if (reqEnc == null || string.Equals(reqEnc.WebName, "iso-8859-1", StringComparison.OrdinalIgnoreCase))
                    reqEnc = Encoding.UTF8;
                using (var reader = new StreamReader(context.Request.InputStream, reqEnc))
                {
                    body = await reader.ReadToEndAsync(ct).ConfigureAwait(false);
                }

                JObject requestObj;
                try
                {
                    requestObj = JObject.Parse(body);
                }
                catch (JsonException)
                {
                    await SendJsonRpcErrorAsync(response, null, -32700, "Parse error", ct).ConfigureAwait(false);
                    return;
                }

                var id = requestObj["id"];
                var method = requestObj["method"]?.ToString();

                if (string.IsNullOrEmpty(method))
                {
                    await SendJsonRpcErrorAsync(response, id, -32600, "Invalid request", ct).ConfigureAwait(false);
                    return;
                }

                var result = await HandleMethodAsync(method, requestObj["params"], id).ConfigureAwait(false);

                if (result == null)
                {
                    // Notification — no response expected.
                    response.StatusCode = 202;
                    response.Close();
                    return;
                }

                if (_sessionId != null)
                    response.Headers.Add("Mcp-Session-Id", _sessionId);

                await SendResponseAsync(response, result, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                try { response.Close(); } catch { }
            }
            catch (Exception ex)
            {
                Log.Error($"[McpEval] Request error: {ex.Message}", ex);
                try { await SendJsonRpcErrorAsync(response, null, -32603, ex.Message, ct).ConfigureAwait(false); } catch { }
            }
        }

        private async Task<object> HandleMethodAsync(string method, JToken paramsToken, JToken id)
        {
            switch (method)
            {
                case "initialize":
                    return HandleInitialize(id);
                case "initialized":
                case "notifications/initialized":
                    return null;
                case "tools/list":
                    return HandleToolsList(id);
                case "tools/call":
                    return await HandleToolsCallAsync(paramsToken, id).ConfigureAwait(false);
                case "ping":
                    return CreateResponse(id, new Dictionary<string, object>());
                default:
                    return CreateErrorResponse(id, -32601, $"Method not found: {method}");
            }
        }

        private object HandleInitialize(JToken id)
        {
            _sessionId = Guid.NewGuid().ToString("N");

            return CreateResponse(id, new Dictionary<string, object>
            {
                ["protocolVersion"] = ProtocolVersion,
                ["capabilities"] = new Dictionary<string, object>
                {
                    ["tools"] = new Dictionary<string, object> { ["listChanged"] = false }
                },
                ["serverInfo"] = new Dictionary<string, object>
                {
                    ["name"] = ServerName,
                    ["version"] = ServerVersion
                }
            });
        }

        private object HandleToolsList(JToken id)
        {
            return CreateResponse(id, new Dictionary<string, object>
            {
                ["tools"] = GetToolDefinitions()
            });
        }

        private async Task<object> HandleToolsCallAsync(JToken paramsToken, JToken id)
        {
            var toolName = paramsToken?["name"]?.ToString();
            var arguments = paramsToken?["arguments"] as JObject;

            string text;
            bool isError;

            switch (toolName)
            {
                case "get_health":
                    try
                    {
                        var hPayload = GetFreshTickSnapshotPayload() ?? CollectHealthSnapshot();
                        text = JsonConvert.SerializeObject(hPayload, Formatting.None);
                        isError = false;
                    }
                    catch (Exception ex)
                    {
                        text = $"get_health failed: {ex.Message}";
                        isError = true;
                    }
                    break;
                case "list_open_uis":
                    try
                    {
                        var uiPayload = GetFreshTickSnapshotPayload() ?? CollectHealthSnapshot();
                        var uis = uiPayload != null && uiPayload.TryGetValue("OpenUIs", out var uObj) ? uObj : new List<string>();
                        text = JsonConvert.SerializeObject(new { openUIs = uis }, Formatting.None);
                        isError = false;
                    }
                    catch (Exception ex)
                    {
                        text = $"list_open_uis failed: {ex.Message}";
                        isError = true;
                    }
                    break;
                case "get_inventory":
                    try
                    {
                        var invItems = await RunReadOnlyOnTickAsync(() => CollectMainInventorySnapshot(), 5).ConfigureAwait(false);
                        text = JsonConvert.SerializeObject(invItems, Formatting.None);
                        isError = false;
                    }
                    catch (Exception ex)
                    {
                        text = $"get_inventory failed: {ex.Message}";
                        isError = true;
                    }
                    break;
                case "get_nearby_entities":
                    try
                    {
                        float radius = 80f;
                        if (arguments?["radius"] != null && float.TryParse(arguments["radius"].ToString(), out float parsedR))
                            radius = Math.Clamp(parsedR, 10f, 300f);
                        var nearby = await RunReadOnlyOnTickAsync(() => CollectNearbyEntitiesSnapshot(radius), 5).ConfigureAwait(false);
                        text = JsonConvert.SerializeObject(nearby, Formatting.None);
                        isError = false;
                    }
                    catch (Exception ex)
                    {
                        text = $"get_nearby_entities failed: {ex.Message}";
                        isError = true;
                    }
                    break;
                case "get_stash_info":
                    try
                    {
                        var stashInfo = await RunReadOnlyOnTickAsync(() => McpDirectControl.GetStashInfo(), 5).ConfigureAwait(false);
                        text = JsonConvert.SerializeObject(stashInfo, Formatting.None);
                        isError = false;
                    }
                    catch (Exception ex)
                    {
                        text = $"get_stash_info failed: {ex.Message}";
                        isError = true;
                    }
                    break;
                case "switch_stash_tab":
                    try
                    {
                        string tabName = arguments?["tabName"]?.ToString();
                        var res = await McpDirectControl.SwitchStashTabAsync(tabName).ConfigureAwait(false);
                        text = JsonConvert.SerializeObject(res, Formatting.None);
                        isError = false;
                    }
                    catch (Exception ex)
                    {
                        text = $"switch_stash_tab failed: {ex.Message}";
                        isError = true;
                    }
                    break;
                case "stash_withdraw":
                    try
                    {
                        string itemName = arguments?["itemName"]?.ToString();
                        int amount = 1;
                        if (arguments?["amount"] != null && int.TryParse(arguments["amount"].ToString(), out int parsedAmt))
                            amount = parsedAmt;
                        string tabName = arguments?["tabName"]?.ToString();
                        var res = await McpDirectControl.StashWithdrawAsync(itemName, amount, tabName).ConfigureAwait(false);
                        text = JsonConvert.SerializeObject(res, Formatting.None);
                        isError = false;
                    }
                    catch (Exception ex)
                    {
                        text = $"stash_withdraw failed: {ex.Message}";
                        isError = true;
                    }
                    break;
                case "stash_deposit":
                    try
                    {
                        string itemName = arguments?["itemName"]?.ToString();
                        int amount = 0;
                        if (arguments?["amount"] != null && int.TryParse(arguments["amount"].ToString(), out int parsedDepAmt))
                            amount = parsedDepAmt;
                        string tabName = arguments?["tabName"]?.ToString();
                        var res = await McpDirectControl.StashDepositAsync(itemName, amount, tabName).ConfigureAwait(false);
                        text = JsonConvert.SerializeObject(res, Formatting.None);
                        isError = false;
                    }
                    catch (Exception ex)
                    {
                        text = $"stash_deposit failed: {ex.Message}";
                        isError = true;
                    }
                    break;
                case "execute":
                    var code = arguments?["code"]?.ToString();
                    int timeoutSec = DefaultTimeoutSeconds;
                    if (arguments?["timeout"] != null && int.TryParse(arguments["timeout"].ToString(), out int parsedTimeout))
                        timeoutSec = Math.Clamp(parsedTimeout, 1, 300);

                    if (string.IsNullOrEmpty(code))
                    {
                        text = "No code provided.";
                        isError = true;
                    }
                    else
                    {
                        ScriptCompiler.ScriptResult result;
                        if (BotManager.IsRunning)
                        {
                            // Marshal execution onto DPB2's bot tick thread to prevent cross-thread LokiPoe races.
                            using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSec));
                            var work = new PendingEvalItem { Code = code, CancellationToken = timeoutCts.Token };
                            PendingEvals.Enqueue(work);
                            var completed = await Task.WhenAny(work.Tcs.Task, Task.Delay(TimeSpan.FromSeconds(timeoutSec), timeoutCts.Token)).ConfigureAwait(false);
                            if (completed == work.Tcs.Task)
                            {
                                result = await work.Tcs.Task.ConfigureAwait(false);
                            }
                            else
                            {
                                timeoutCts.Cancel();
                                result = new ScriptCompiler.ScriptResult
                                {
                                    Success = false,
                                    Error = $"Execution timed out after {timeoutSec}s waiting for bot tick thread.",
                                    IsCompilationError = false
                                };
                            }
                        }
                        else
                        {
                            using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSec));
                            var evalTask = Task.Run(() => _compiler.CompileAndExecute(code), timeoutCts.Token);
                            var completed = await Task.WhenAny(evalTask, Task.Delay(TimeSpan.FromSeconds(timeoutSec), timeoutCts.Token)).ConfigureAwait(false);
                            if (completed == evalTask)
                            {
                                result = await evalTask.ConfigureAwait(false);
                            }
                            else
                            {
                                timeoutCts.Cancel();
                                result = new ScriptCompiler.ScriptResult
                                {
                                    Success = false,
                                    Error = $"Execution timed out after {timeoutSec}s.",
                                    IsCompilationError = false
                                };
                            }
                        }
                        if (result.Success)
                        {
                            text = "Result: " + (result.Result is string strRes ? strRes : FormatObject(result.Result));
                            isError = false;
                        }
                        else if (result.IsCompilationError)
                        {
                            text = "Compilation failed:\n" + result.Error;
                            isError = true;
                        }
                        else
                        {
                            text = "Execution failed:\n" + result.Error;
                            isError = true;
                        }
                    }
                    break;
                default:
                    text = $"Unknown tool: {toolName}";
                    isError = true;
                    break;
            }

            return CreateResponse(id, new Dictionary<string, object>
            {
                ["content"] = new List<object>
                {
                    new Dictionary<string, object> { ["type"] = "text", ["text"] = text }
                },
                ["isError"] = isError
            });
        }

        public static void PublishTickSnapshot()
        {
            var payload = CollectFullHealthSnapshotOnTickThread(
                out bool botRunning,
                out bool inGame,
                out uint areaHash,
                out bool isDead);
            var snapshot = new CachedTickSnapshot(
                payload,
                Stopwatch.GetTimestamp(),
                botRunning,
                inGame,
                areaHash,
                isDead);
            Volatile.Write(ref _cachedTickSnapshot, snapshot);
        }

        public static void PublishTickSnapshotIfDue()
        {
            var cached = Volatile.Read(ref _cachedTickSnapshot);
            if (cached != null)
            {
                bool botRunning = SafeReadBool(() => BotManager.IsRunning, false);
                bool inGame = SafeReadBool(() => LokiPoe.IsInGame, false);
                uint areaHash = inGame ? SafeReadUInt(() => LokiPoe.LocalData.AreaHash, 0) : 0;
                bool isDead = inGame ? SafeReadBool(() => LokiPoe.Me != null && LokiPoe.Me.IsDead, false) : false;

                if (cached.BotRunning == botRunning &&
                    cached.InGame == inGame &&
                    cached.AreaHash == areaHash &&
                    cached.IsDead == isDead &&
                    Stopwatch.GetElapsedTime(cached.CapturedTimestamp).TotalMilliseconds < TickSnapshotPublishIntervalMs)
                {
                    return;
                }
            }

            PublishTickSnapshot();
        }

        public static void MarkBotStopped()
        {
            var prev = Volatile.Read(ref _cachedTickSnapshot);
            string activeBot = SafeReadString(() => BotManager.Current?.Name, "None");
            var stoppedPayload = CollectMinimalSafeHostSnapshot(botRunning: false, activeBot, prev);
            var stoppedSnapshot = new CachedTickSnapshot(
                stoppedPayload,
                Stopwatch.GetTimestamp(),
                botRunning: false,
                inGame: stoppedPayload.TryGetValue("InGame", out var ig) && ig is bool igb && igb,
                areaHash: stoppedPayload.TryGetValue("AreaHash", out var ah) && ah is uint ahu ? ahu : 0,
                isDead: false);
            Volatile.Write(ref _cachedTickSnapshot, stoppedSnapshot);
        }

        private static Dictionary<string, object> CollectHealthSnapshot()
        {
            bool botRunning = SafeReadBool(() => BotManager.IsRunning, false);
            string activeBot = SafeReadString(() => BotManager.Current?.Name, "None");
            var cached = Volatile.Read(ref _cachedTickSnapshot);

            if (botRunning &&
                cached != null &&
                cached.BotRunning &&
                Stopwatch.GetElapsedTime(cached.CapturedTimestamp).TotalMilliseconds <= TickSnapshotFreshnessWindowMs)
            {
                return cached.Payload;
            }

            return CollectMinimalSafeHostSnapshot(botRunning, activeBot, botRunning ? cached : null);
        }

        private static Dictionary<string, object> CollectMinimalSafeHostSnapshot(
            bool botRunning,
            string activeBot,
            CachedTickSnapshot staleRunningSnapshot)
        {
            bool inGame = SafeReadBool(() => LokiPoe.IsInGame, false);
            bool inLoginScreen = SafeReadBool(() => LokiPoe.IsInLoginScreen, false);
            bool selectChar = SafeReadBool(() => LokiPoe.StateManager.IsSelectCharacterStateActive, false);
            bool createChar = SafeReadBool(() => LokiPoe.StateManager.IsCreateCharacterStateActive, false);
            bool areaLoading = SafeReadBool(() => LokiPoe.StateManager.IsAreaLoadingStateActive, false);
            bool loading = SafeReadBool(() => LokiPoe.StateManager.IsLoadingStateActive, false);
            bool hook = SafeReadBool(() => LokiPoe.ProcessHookManager.IsEnabled, false);

            string areaName = "Not In Game";
            uint areaHash = 0;
            bool isTown = false;
            bool isMyHideoutArea = false;
            bool isMap = false;
            bool pausedGame = false;
            string pos = "None";

            if (inGame && !areaLoading && !loading)
            {
                try
                {
                    var wa = LokiPoe.LocalData.WorldArea;
                    areaName = wa?.Name ?? "Unknown";
                    areaHash = LokiPoe.LocalData.AreaHash;
                    isTown = wa != null && (wa.IsTown || wa.IsHideoutArea);
                    isMyHideoutArea = (wa != null && wa.IsMyHideoutArea) || (LokiPoe.CurrentWorldArea?.IsMyHideoutArea == true);
                    isMap = wa != null && wa.IsMap;
                }
                catch { }

                pausedGame = SafeReadBool(() => LokiPoe.InstanceInfo.IsGamePaused, false);

                // If the bot is still running but its tick thread has not refreshed within the freshness
                // window (e.g. frozen tick thread), preserve last known Position so SupervisorEvaluator
                // can detect PositionStuck instead of seeing "None" and suppressing stuck detection.
                if (botRunning && staleRunningSnapshot?.Payload != null &&
                    staleRunningSnapshot.Payload.TryGetValue("Position", out var cachedPos) &&
                    cachedPos is string posStr &&
                    !string.IsNullOrWhiteSpace(posStr))
                {
                    pos = posStr;
                }
            }

            return new Dictionary<string, object>
            {
                ["TimestampUtc"] = DateTime.UtcNow.ToString("o"),
                ["InGame"] = inGame,
                ["IsInLoginScreen"] = inLoginScreen,
                ["IsSelectCharacterStateActive"] = selectChar,
                ["IsCreateCharacterStateActive"] = createChar,
                ["IsAreaLoadingStateActive"] = areaLoading,
                ["IsLoadingStateActive"] = loading,
                ["ProcessHookEnabled"] = hook,
                ["BotRunning"] = botRunning,
                ["ActiveBot"] = activeBot,
                ["AreaName"] = areaName,
                ["AreaHash"] = areaHash,
                ["IsTown"] = isTown,
                ["IsMyHideoutArea"] = isMyHideoutArea,
                ["IsMap"] = isMap,
                ["PausedGame"] = pausedGame,
                ["NearbyHostiles"] = 0,
                ["Position"] = pos,
                ["IsDead"] = false,
                ["CursorItem"] = "None",
                ["OpenUIs"] = new List<string>(),
                ["Level"] = 0,
                ["Experience"] = 0L,
                ["ExperienceGainedThisLevel"] = 0L,
                ["ExperienceLeftThisLevel"] = 0L,
                ["ExperiencePercent"] = 0.0,
                ["Health"] = 0,
                ["MaxHealth"] = 0,
                ["EnergyShield"] = 0,
                ["EnergyShieldMax"] = 0,
                ["Mana"] = 0,
                ["MaxMana"] = 0,
                ["Gold"] = 0u,
                ["AtlasPhase"] = "Unknown",
                ["TargetTierRange"] = "T1-T16",
                ["CurrentAtlasGoal"] = "None",
                ["ActiveEndgameQuests"] = new List<string>(),
                ["MonstersRemaining"] = -1,
                ["DeliriumActive"] = false,
                ["DeliriumBossRushActive"] = false,
                ["DeliriumRewardLevel"] = 0,
                ["DeliriumRewardProgressPercent"] = null,
                ["DeliriumPlayerProgressPercent"] = null,
                ["DeliriumFogFrontProgressPercent"] = null,
                ["MapPoiSummary"] = "None",
                ["CoreAtlasPointsAllocated"] = 0,
                ["IsReturnToTownButtonShowing"] = false,
                ["LastDeathSummary"] = Volatile.Read(ref _lastDeathSummary)
            };
        }

        private static bool SafeReadBool(Func<bool> reader, bool fallback)
        {
            try { return reader(); } catch { return fallback; }
        }

        private static uint SafeReadUInt(Func<uint> reader, uint fallback)
        {
            try { return reader(); } catch { return fallback; }
        }

        private static string SafeReadString(Func<string> reader, string fallback)
        {
            try { return reader() ?? fallback; } catch { return fallback; }
        }

        private static Dictionary<string, object> CollectFullHealthSnapshotOnTickThread(
            out bool botRunning,
            out bool inGame,
            out uint areaHash,
            out bool isDead)
        {
            inGame = false;
            bool inLoginScreen = false;
            bool selectChar = false;
            bool createChar = false;
            bool areaLoading = false;
            bool loading = false;
            bool hook = false;
            botRunning = false;
            string activeBot = "None";
            string areaName = "Not In Game";
            areaHash = 0;
            bool isTown = false;
            bool isMyHideoutArea = false;
            bool isMap = false;
            bool pausedGame = false;
            int nearbyHostiles = 0;
            string pos = "None";
            isDead = false;
            string cursorItem = "None";
            var openUis = new List<string>();
            int level = 0;
            long experience = 0;
            long experienceGainedThisLevel = 0;
            long experienceLeftThisLevel = 0;
            double experiencePercent = 0;
            int health = 0;
            int maxHealth = 0;
            int energyShield = 0;
            int energyShieldMax = 0;
            int mana = 0;
            int maxMana = 0;
            uint gold = 0;
            string atlasPhase = "Unknown";
            string targetTierRange = "T1-T16";
            string currentAtlasGoal = "None";
            var activeEndgameQuests = new List<string>();
            int monstersRemaining = -1;
            bool deliriumActive = false;
            bool deliriumBossRushActive = false;
            int deliriumRewardLevel = 0;
            double? deliriumRewardProgressPercent = null;
            double? deliriumPlayerProgressPercent = null;
            double? deliriumFogFrontProgressPercent = null;
            string mapPoiSummary = "None";
            int coreAtlasPointsAllocated = 0;
            bool isReturnToTownButtonShowing = false;
            float curFps = 0f;
            float curFrameTime = 0f;
            int curLatency = 0;
            float energyShieldRegen = 0f;

            try { inGame = LokiPoe.IsInGame; } catch { }
            try { inLoginScreen = LokiPoe.IsInLoginScreen; } catch { }
            try { selectChar = LokiPoe.StateManager.IsSelectCharacterStateActive; } catch { }
            try { createChar = LokiPoe.StateManager.IsCreateCharacterStateActive; } catch { }
            try { areaLoading = LokiPoe.StateManager.IsAreaLoadingStateActive; } catch { }
            try { loading = LokiPoe.StateManager.IsLoadingStateActive; } catch { }
            try { hook = LokiPoe.ProcessHookManager.IsEnabled; } catch { }
            try
            {
                botRunning = BotManager.IsRunning;
                activeBot = BotManager.Current?.Name ?? "None";
            }
            catch { }

            if (inGame)
            {
                try
                {
                    var wa = LokiPoe.LocalData.WorldArea;
                    areaName = wa?.Name ?? "Unknown";
                    areaHash = LokiPoe.LocalData.AreaHash;
                    isTown = wa != null && (wa.IsTown || wa.IsHideoutArea);
                    isMyHideoutArea = (wa != null && wa.IsMyHideoutArea) || (LokiPoe.CurrentWorldArea?.IsMyHideoutArea == true);
                    isMap = wa != null && wa.IsMap;
                }
                catch { }

                try
                {
                    pausedGame = LokiPoe.InstanceInfo.IsGamePaused;
                }
                catch { }

                try
                {
                    var monsters = LokiPoe.ObjectManager.GetObjectsByType<Monster>();
                    if (monsters != null)
                    {
                        foreach (var m in monsters)
                        {
                            try
                            {
                                if (m != null && m.IsValid && !m.IsDead && m.IsHostile &&
                                    m.IsTargetable && !m.IsHidden && !m.CannotDie && !m.IsImprisoned &&
                                    m.Distance <= 65f)
                                {
                                    string meta = m.Metadata ?? string.Empty;
                                    string mName = m.Name ?? string.Empty;
                                    if (meta.Contains("Daemon", StringComparison.OrdinalIgnoreCase) ||
                                        meta.Contains("InvisibleFire", StringComparison.OrdinalIgnoreCase) ||
                                        meta.Contains("OfferingSpike", StringComparison.OrdinalIgnoreCase) ||
                                        meta.Contains("MonsterMod", StringComparison.OrdinalIgnoreCase) ||
                                        meta.Contains("DoodadDaemons", StringComparison.OrdinalIgnoreCase) ||
                                        meta.Contains("PossesedDaemon", StringComparison.OrdinalIgnoreCase) ||
                                        meta.Contains("PossessedDaemon", StringComparison.OrdinalIgnoreCase) ||
                                        mName.Contains("Daemon", StringComparison.OrdinalIgnoreCase) ||
                                        mName.Contains("OfferingSpike", StringComparison.OrdinalIgnoreCase))
                                    {
                                        continue;
                                    }

                                    bool dmgImmune = false;
                                    try
                                    {
                                        var stats = m.Stats;
                                        if (stats != null &&
                                            ((stats.TryGetValue(DreamPoeBot.Loki.Game.GameData.StatTypeGGG.CannotBeDamaged, out int v1) && v1 > 0) ||
                                             (stats.TryGetValue(DreamPoeBot.Loki.Game.GameData.StatTypeGGG.BaseCannotBeDamaged, out int v2) && v2 > 0) ||
                                             (stats.TryGetValue((DreamPoeBot.Loki.Game.GameData.StatTypeGGG)136, out int v3) && v3 > 0) ||
                                             (stats.TryGetValue((DreamPoeBot.Loki.Game.GameData.StatTypeGGG)871, out int v4) && v4 > 0)))
                                        {
                                            dmgImmune = true;
                                        }
                                    }
                                    catch { }

                                    if (!dmgImmune)
                                        nearbyHostiles++;
                                }
                            }
                            catch { }
                        }
                    }
                }
                catch { }

                try
                {
                    if (LokiPoe.Me != null)
                    {
                        pos = $"{LokiPoe.Me.Position.X},{LokiPoe.Me.Position.Y}";
                        isDead = LokiPoe.Me.IsDead;
                        level = LokiPoe.Me.Level;
                        experience = LokiPoe.Me.Experience;
                        experienceGainedThisLevel = LokiPoe.Me.ExperienceGainedThisLevel;
                        experienceLeftThisLevel = LokiPoe.Me.ExperienceLeftThisLevel;
                        experiencePercent = LokiPoe.Me.ExperiencePercent;
                        health = LokiPoe.Me.Health;
                        maxHealth = LokiPoe.Me.MaxHealth;
                        energyShield = LokiPoe.Me.EnergyShield;
                        energyShieldMax = LokiPoe.Me.EnergyShieldMax;
                        mana = LokiPoe.Me.Mana;
                        maxMana = LokiPoe.Me.MaxMana;
                    }
                    gold = LokiPoe.InstanceInfo.PlayerGolds;
                }
                catch { }

                try
                {
                    var igs = DreamPoeBot.Loki.Controllers.GameController.Instance?.Game?.IngameState;
                    if (igs != null)
                    {
                        curFps = igs.CurFps;
                        curFrameTime = igs.CurFrameTime;
                        curLatency = (int)Math.Round(igs.CurLatency);
                    }
                }
                catch { }

                try
                {
                    var lifeComp = LokiPoe.Me?.Components?.LifeComponent;
                    if (lifeComp != null)
                        energyShieldRegen = lifeComp.EnergyShieldRegen;
                }
                catch { }

                try
                {
                    Type atlasSvc = _cachedAtlasServiceType;
                    if (atlasSvc == null)
                    {
                        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                        {
                            atlasSvc = asm.GetType("ForbiddenRitesSuite.Bot.AtlasProgressionService", false);
                            if (atlasSvc != null)
                            {
                                _cachedAtlasServiceType = atlasSvc;
                                break;
                            }
                        }
                    }
                    if (atlasSvc != null)
                    {
                        if (_cachedAtlasPropsForType != atlasSvc)
                        {
                            const System.Reflection.BindingFlags pubStatic = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static;
                            const System.Reflection.BindingFlags anyStatic = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
                            _atlasCurrentPhaseProp = atlasSvc.GetProperty("CurrentPhase", pubStatic);
                            _atlasGoalSummaryProp = atlasSvc.GetProperty("CurrentAtlasGoalSummary", pubStatic);
                            _atlasGetTierRangeMi = atlasSvc.GetMethod("GetTargetTierRange", pubStatic);
                            _atlasGetQuestsMi = atlasSvc.GetMethod("GetActiveEndgameQuestsSummary", pubStatic);
                            _atlasTryParseMonstersMi = atlasSvc.GetMethod("TryParseMonstersRemaining", pubStatic);
                            _atlasIsDeliriumActiveMi = atlasSvc.GetMethod("IsRealDeliriumEncounterActive", pubStatic);
                            _atlasIsBossRushMi = atlasSvc.GetMethod("IsBossRushSprintActive", pubStatic);
                            _atlasGetMapPoiMi = atlasSvc.GetMethod("GetMapPoiSummary", pubStatic);
                            _atlasCorePtsProp = atlasSvc.GetProperty("LastKnownCoreAtlasPointsAllocated", anyStatic);
                            _atlasCorePtsField = atlasSvc.GetField("LastKnownCoreAtlasPointsAllocated", anyStatic);
                            _cachedAtlasPropsForType = atlasSvc;
                        }

                        var phaseVal = _atlasCurrentPhaseProp?.GetValue(null);
                        if (phaseVal != null) atlasPhase = phaseVal.ToString();

                        var goalVal = _atlasGoalSummaryProp?.GetValue(null) as string;
                        if (!string.IsNullOrWhiteSpace(goalVal)) currentAtlasGoal = goalVal;

                        if (_atlasGetTierRangeMi != null)
                        {
                            var tierObj = _atlasGetTierRangeMi.Invoke(null, null);
                            if (tierObj is ValueTuple<int, int> tuple)
                                targetTierRange = $"T{tuple.Item1}-T{tuple.Item2}";
                        }

                        if (_atlasGetQuestsMi?.Invoke(null, null) is IEnumerable<string> qList)
                        {
                            foreach (var q in qList)
                            {
                                if (!string.IsNullOrWhiteSpace(q))
                                    activeEndgameQuests.Add(q);
                            }
                        }

                        if (_atlasTryParseMonstersMi != null)
                        {
                            object[] args = new object[] { -1 };
                            if (_atlasTryParseMonstersMi.Invoke(null, args) is bool ok && ok && args[0] is int mr)
                                monstersRemaining = mr;
                        }

                        if (_atlasIsDeliriumActiveMi?.Invoke(null, null) is bool da)
                            deliriumActive = da;

                        if (_atlasIsBossRushMi?.Invoke(null, null) is bool dr)
                            deliriumBossRushActive = dr;

                        try
                        {
                            deliriumRewardLevel = LokiPoe.InstanceInfo.Delirium.ActualRewardLevel;
                            deliriumRewardProgressPercent = LokiPoe.InstanceInfo.Delirium.RewardProgressPercent;
                            deliriumPlayerProgressPercent = LokiPoe.InstanceInfo.Delirium.PlayerProgressPercent;
                            deliriumFogFrontProgressPercent = LokiPoe.InstanceInfo.Delirium.FogFrontProgressPercent;
                        }
                        catch { }

                        if (_atlasGetMapPoiMi != null)
                        {
                            var ps = _atlasGetMapPoiMi.GetParameters();
                            object poiVal = ps.Length == 1 ? _atlasGetMapPoiMi.Invoke(null, new object[] { areaHash }) : _atlasGetMapPoiMi.Invoke(null, null);
                            if (poiVal is string psStr && !string.IsNullOrWhiteSpace(psStr))
                                mapPoiSummary = psStr;
                        }

                        if (_atlasCorePtsProp?.GetValue(null) is int capPts)
                            coreAtlasPointsAllocated = capPts;
                        else if (_atlasCorePtsField?.GetValue(null) is int capFieldPts)
                            coreAtlasPointsAllocated = capFieldPts;
                    }
                    else
                    {
                        try
                        {
                            int nativeMr = LokiPoe.InstanceInfo.MonstersRemaining;
                            if (nativeMr >= 0) monstersRemaining = nativeMr;
                        }
                        catch { }
                    }
                }
                catch { }

                AddUiIfOpened(openUis, "InventoryUi", () => LokiPoe.InGameState.InventoryUi.IsOpened);
                AddUiIfOpened(openUis, "StashUi", () => LokiPoe.InGameState.StashUi.IsOpened);
                AddUiIfOpened(openUis, "WorldUi", () => LokiPoe.InGameState.WorldUi.IsOpened);
                AddUiIfOpened(openUis, "RewardUi", () => LokiPoe.InGameState.RewardUi.IsOpened);
                AddUiIfOpened(openUis, "NpcDialogUi", () => LokiPoe.InGameState.NpcDialogUi.IsOpened);
                AddUiIfOpened(openUis, "NPCBuyWindowUi", () => LokiPoe.InGameState.NPCBuyWindowUi.IsOpened);
                AddUiIfOpened(openUis, "MerchantUI", () => LokiPoe.InGameState.MerchantUI.IsOpened);
                AddUiIfOpened(openUis, "CurrencyExchangeUi", () => LokiPoe.InGameState.CurrencyExchangeUi.IsOpened);
                AddUiIfOpened(openUis, "ReforgingBenchUi", () => LokiPoe.InGameState.ReforgingBenchUi.IsOpened);
                AddUiIfOpened(openUis, "InstillingUi", () => LokiPoe.InGameState.InstillingUi.IsOpened);
                AddUiIfOpened(openUis, "CheckPointUi", () => LokiPoe.InGameState.CheckPointUi.IsOpened);
                AddUiIfOpened(openUis, "SkillGemPanelUi", () => LokiPoe.InGameState.SkillGemPanelUi.IsOpened);
                AddUiIfOpened(openUis, "SkillGemcuttingUi", () => LokiPoe.InGameState.Gemcutting.SkillGemcuttingUi.IsOpened);
                AddUiIfOpened(openUis, "SupportGemcuttingUi", () => LokiPoe.InGameState.Gemcutting.SupportGemcuttingUi.IsOpened);
                AddUiIfOpened(openUis, "TheGenesisTreeUi", () => LokiPoe.InGameState.TheGenesisTreeUi.IsOpened);
                AddUiIfOpened(openUis, "RitualFavorsUi", () => LokiPoe.InGameState.RitualFavorsUi.IsOpened);
                AddUiIfOpened(openUis, "AtlasUi", () => LokiPoe.InGameState.AtlasUi.IsOpened);
                AddUiIfOpened(openUis, "AtlasMapDeviceUi", () => LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.IsOpened);
                AddUiIfOpened(openUis, "AtlasSkillsUi", () => LokiPoe.InGameState.AtlasSkillsUi.IsOpened);
                AddUiIfOpened(openUis, "AtlasResetWarning", () => LokiPoe.InGameState.GlobalWarningDialog.IsAtlasResetWarningOpen);
                AddUiIfOpened(openUis, "DisenchantUi", () => LokiPoe.InGameState.DisenchantUi.IsOpened);
                AddUiIfOpened(openUis, "BattlefieldUi", () => TryGetInGameStateNestedUiOpened("BattlefieldUi"));
                AddUiIfOpened(openUis, "MissionsUi", () => TryGetInGameStateNestedUiOpened("MissionsUi"));
                AddUiIfOpened(openUis, "ItemContainerUi", () => TryGetInGameStateNestedUiOpened("ItemContainerUi"));
                try { isReturnToTownButtonShowing = TryGetInGameStateBoolProp("IsReturnToTownButtonShowing"); } catch { }
                try
                {
                    if (LokiPoe.InGameState.CursorItemOverlay.IsOpened)
                    {
                        openUis.Add("CursorItemOverlay");
                        var cItem = LokiPoe.InGameState.CursorItemOverlay.Item;
                        if (cItem != null) cursorItem = $"{cItem.Name} ({cItem.Class})";
                    }
                }
                catch { }
                try
                {
                    var ds = LokiPoe.InGameState.ResurrectPanel.DeathSummary;
                    if (ds != null)
                    {
                        var summary = new Dictionary<string, object>
                        {
                            ["CapturedAtUtc"] = DateTime.UtcNow.ToString("o"),
                            ["AreaName"] = areaName,
                            ["AreaHash"] = areaHash,
                            ["DurationSeconds"] = Math.Round(ds.DurationSeconds, 2),
                            ["DamageTaken"] = ds.DamageTaken,
                            ["HitsTaken"] = ds.HitsTaken,
                            ["PhysicalTaken"] = ds.Physical.Taken,
                            ["FireTaken"] = ds.Fire.Taken,
                            ["ColdTaken"] = ds.Cold.Taken,
                            ["LightningTaken"] = ds.Lightning.Taken,
                            ["ChaosTaken"] = ds.Chaos.Taken,
                            ["Attackers"] = ds.Attackers == null ? new List<string>() : System.Linq.Enumerable.ToList(System.Linq.Enumerable.Select(System.Linq.Enumerable.Take(ds.Attackers, 5), a => !string.IsNullOrWhiteSpace(a?.Name) ? a.Name : (a?.Metadata ?? "Unknown"))),
                            ["Debuffs"] = ds.Debuffs == null ? new List<string>() : System.Linq.Enumerable.ToList(System.Linq.Enumerable.Select(System.Linq.Enumerable.Where(System.Linq.Enumerable.Take(ds.Debuffs, 6), d => !string.IsNullOrWhiteSpace(d?.Name)), d => d.Name))
                        };
                        Volatile.Write(ref _lastDeathSummary, summary);
                    }
                }
                catch { }
            }

            return new Dictionary<string, object>
            {
                ["TimestampUtc"] = DateTime.UtcNow.ToString("o"),
                ["InGame"] = inGame,
                ["IsInLoginScreen"] = inLoginScreen,
                ["IsSelectCharacterStateActive"] = selectChar,
                ["IsCreateCharacterStateActive"] = createChar,
                ["IsAreaLoadingStateActive"] = areaLoading,
                ["IsLoadingStateActive"] = loading,
                ["ProcessHookEnabled"] = hook,
                ["BotRunning"] = botRunning,
                ["ActiveBot"] = activeBot,
                ["AreaName"] = areaName,
                ["AreaHash"] = areaHash,
                ["IsTown"] = isTown,
                ["IsMyHideoutArea"] = isMyHideoutArea,
                ["IsMap"] = isMap,
                ["PausedGame"] = pausedGame,
                ["NearbyHostiles"] = nearbyHostiles,
                ["Position"] = pos,
                ["IsDead"] = isDead,
                ["CursorItem"] = cursorItem,
                ["OpenUIs"] = openUis,
                ["Level"] = level,
                ["Experience"] = experience,
                ["ExperienceGainedThisLevel"] = experienceGainedThisLevel,
                ["ExperienceLeftThisLevel"] = experienceLeftThisLevel,
                ["ExperiencePercent"] = Math.Round(experiencePercent, 2),
                ["Health"] = health,
                ["MaxHealth"] = maxHealth,
                ["EnergyShield"] = energyShield,
                ["EnergyShieldMax"] = energyShieldMax,
                ["Mana"] = mana,
                ["MaxMana"] = maxMana,
                ["Gold"] = gold,
                ["AtlasPhase"] = atlasPhase,
                ["TargetTierRange"] = targetTierRange,
                ["CurrentAtlasGoal"] = currentAtlasGoal,
                ["ActiveEndgameQuests"] = activeEndgameQuests,
                ["MonstersRemaining"] = monstersRemaining,
                ["DeliriumActive"] = deliriumActive,
                ["DeliriumBossRushActive"] = deliriumBossRushActive,
                ["DeliriumRewardLevel"] = deliriumRewardLevel,
                ["DeliriumRewardProgressPercent"] = deliriumRewardProgressPercent,
                ["DeliriumPlayerProgressPercent"] = deliriumPlayerProgressPercent,
                ["DeliriumFogFrontProgressPercent"] = deliriumFogFrontProgressPercent,
                ["MapPoiSummary"] = mapPoiSummary,
                ["CoreAtlasPointsAllocated"] = coreAtlasPointsAllocated,
                ["IsReturnToTownButtonShowing"] = isReturnToTownButtonShowing,
                ["CurFps"] = Math.Round(curFps, 1),
                ["CurFrameTime"] = Math.Round(curFrameTime, 2),
                ["CurLatency"] = curLatency,
                ["EnergyShieldRegen"] = Math.Round(energyShieldRegen, 1),
                ["LastDeathSummary"] = Volatile.Read(ref _lastDeathSummary)
            };
        }

        private static bool TryGetInGameStateNestedUiOpened(string uiName)
        {
            try
            {
                if (!CachedUiIsOpenedProps.TryGetValue(uiName, out var isOpenedProp))
                {
                    var igsType = typeof(LokiPoe.InGameState);
                    var uiType = igsType.GetNestedType(uiName, BindingFlags.Public | BindingFlags.NonPublic);
                    var staticProp = uiType?.GetProperty("IsOpened", BindingFlags.Public | BindingFlags.Static);
                    if (staticProp != null)
                    {
                        CachedUiIsStatic[uiName] = true;
                        isOpenedProp = staticProp;
                    }
                    else
                    {
                        var uiProp = igsType.GetProperty(uiName, BindingFlags.Public | BindingFlags.Static);
                        if (uiProp != null)
                        {
                            CachedUiInstanceProps[uiName] = uiProp;
                            isOpenedProp = uiProp.PropertyType.GetProperty("IsOpened", BindingFlags.Public | BindingFlags.Instance);
                        }
                        CachedUiIsStatic[uiName] = false;
                    }
                    CachedUiIsOpenedProps[uiName] = isOpenedProp;
                }
                if (isOpenedProp == null) return false;
                if (CachedUiIsStatic.TryGetValue(uiName, out bool isStatic) && isStatic)
                    return isOpenedProp.GetValue(null) is bool b1 && b1;
                if (CachedUiInstanceProps.TryGetValue(uiName, out var instProp))
                {
                    var uiObj = instProp?.GetValue(null);
                    return uiObj != null && isOpenedProp.GetValue(uiObj) is bool b2 && b2;
                }
            }
            catch { }
            return false;
        }

        private static bool TryGetInGameStateBoolProp(string propName)
        {
            try
            {
                var prop = CachedInGameStateBoolProps.GetOrAdd(propName,
                    n => typeof(LokiPoe.InGameState).GetProperty(n, BindingFlags.Public | BindingFlags.Static));
                if (prop?.GetValue(null) is bool b)
                    return b;
            }
            catch { }
            return false;
        }

        private static string FormatObject(object obj)
        {
            if (obj == null) return "null";
            try
            {
                return JsonConvert.SerializeObject(obj, Formatting.Indented,
                    new JsonSerializerSettings
                    {
                        ReferenceLoopHandling = ReferenceLoopHandling.Ignore,
                        MaxDepth = 5
                    });
            }
            catch
            {
                return obj.ToString();
            }
        }

        private static List<object> GetToolDefinitions()
        {
            return new List<object>
            {
                new Dictionary<string, object>
                {
                    ["name"] = "get_health",
                    ["description"] = "Returns live read-only DPB2/PoE2 health, position, zone, FPS/latency, ES regen, open UIs, and atlas telemetry without Roslyn compilation.",
                    ["inputSchema"] = new Dictionary<string, object> { ["type"] = "object", ["properties"] = new Dictionary<string, object>() }
                },
                new Dictionary<string, object>
                {
                    ["name"] = "list_open_uis",
                    ["description"] = "Returns the list of currently open PoE2 UI panels without Roslyn compilation.",
                    ["inputSchema"] = new Dictionary<string, object> { ["type"] = "object", ["properties"] = new Dictionary<string, object>() }
                },
                new Dictionary<string, object>
                {
                    ["name"] = "get_inventory",
                    ["description"] = "Returns main inventory items (name, class, rarity, stack, slot position) as JSON.",
                    ["inputSchema"] = new Dictionary<string, object> { ["type"] = "object", ["properties"] = new Dictionary<string, object>() }
                },
                new Dictionary<string, object>
                {
                    ["name"] = "get_nearby_entities",
                    ["description"] = "Returns nearby monsters, chests, and world items within the specified radius (default 80).",
                    ["inputSchema"] = new Dictionary<string, object>
                    {
                        ["type"] = "object",
                        ["properties"] = new Dictionary<string, object>
                        {
                            ["radius"] = new Dictionary<string, object> { ["type"] = "number", ["default"] = 80 }
                        }
                    }
                },
                new Dictionary<string, object>
                {
                    ["name"] = "get_stash_info",
                    ["description"] = "Returns stash tab list, current open tab name, and items inside the currently open stash tab (CurrencyTab or InventoryControl). Read-only and works when DPB2 is stopped.",
                    ["inputSchema"] = new Dictionary<string, object> { ["type"] = "object", ["properties"] = new Dictionary<string, object>() }
                },
                new Dictionary<string, object>
                {
                    ["name"] = "switch_stash_tab",
                    ["description"] = "Switches the open stash tab by name. Requires DPB2 bot to be STOPPED (BotRunning == false) and StashUi open.",
                    ["inputSchema"] = new Dictionary<string, object>
                    {
                        ["type"] = "object",
                        ["properties"] = new Dictionary<string, object>
                        {
                            ["tabName"] = new Dictionary<string, object> { ["type"] = "string", ["description"] = "Display name of the stash tab (e.g. 'Cur')." }
                        },
                        ["required"] = new[] { "tabName" }
                    }
                },
                new Dictionary<string, object>
                {
                    ["name"] = "stash_withdraw",
                    ["description"] = "Withdraws an item (or exact split-stack quantity) from the open stash tab into main inventory. Requires DPB2 bot to be STOPPED (BotRunning == false), StashUi open, and InventoryUi open.",
                    ["inputSchema"] = new Dictionary<string, object>
                    {
                        ["type"] = "object",
                        ["properties"] = new Dictionary<string, object>
                        {
                            ["itemName"] = new Dictionary<string, object> { ["type"] = "string", ["description"] = "Exact or partial item name (e.g. 'Divine Orb')." },
                            ["amount"] = new Dictionary<string, object> { ["type"] = "integer", ["default"] = 1, ["description"] = "Quantity to withdraw." },
                            ["tabName"] = new Dictionary<string, object> { ["type"] = "string", ["description"] = "Optional stash tab name to switch to first." }
                        },
                        ["required"] = new[] { "itemName" }
                    }
                },
                new Dictionary<string, object>
                {
                    ["name"] = "stash_deposit",
                    ["description"] = "Deposits an item (or exact split-stack quantity, 0 = all matching) from main inventory into the open stash tab. Requires DPB2 bot to be STOPPED (BotRunning == false), StashUi open, and InventoryUi open.",
                    ["inputSchema"] = new Dictionary<string, object>
                    {
                        ["type"] = "object",
                        ["properties"] = new Dictionary<string, object>
                        {
                            ["itemName"] = new Dictionary<string, object> { ["type"] = "string", ["description"] = "Exact or partial item name (e.g. 'Divine Orb')." },
                            ["amount"] = new Dictionary<string, object> { ["type"] = "integer", ["default"] = 0, ["description"] = "Quantity to deposit (0 = entire matching stack/items)." },
                            ["tabName"] = new Dictionary<string, object> { ["type"] = "string", ["description"] = "Optional stash tab name to switch to first." }
                        },
                        ["required"] = new[] { "itemName" }
                    }
                },
                new Dictionary<string, object>
                {
                    ["name"] = "execute",
                    ["description"] =
                        "Execute C# code inside the running DreamPoeBot process with full access to the game API.\n\n" +
                        "## Code Structure\n" +
                        "Your code must define a public class (default name: 'Script') with a public `object Execute()` method.\n\n" +
                        "## CRITICAL: ProcessHookManager Safety\n" +
                        "If your script interacts with the game (mouse clicks, movement, keystrokes), you MUST wrap " +
                        "the interaction logic with `LokiPoe.ProcessHookManager.Enable();` at the start and " +
                        "`LokiPoe.ProcessHookManager.Disable();` at the end. Use a try/finally block to guarantee cleanup. " +
                        "FAILURE TO CALL Disable() WILL PERMANENTLY LOCK THE CHARACTER FROM ALL FUTURE INPUT " +
                        "until DreamPoeBot is restarted.\n\n" +
                        "## Logging\n" +
                        "Use `private static readonly ILog Log = Logger.GetLoggerInstanceForType();` for debug output. " +
                        "Requires `using log4net;` and `using DreamPoeBot.Loki.Common;`.\n\n" +
                        "## Available Global Entry Points (no wrapper needed)\n" +
                        "- `LokiPoe.IsInGame` — check if in game\n" +
                        "- `LokiPoe.IsInLoginScreen` — check if on login screen\n" +
                        "- `LokiPoe.Me` — the player object instance\n" +
                        "- `LokiPoe.InGameState.*` — stash, inventory, skills, chat, UI panels\n" +
                        "- `LokiPoe.ObjectManager.*` — queries returning instances of entities, monsters, items\n" +
                        "- `BotManager.*` — bot state, current bot, enabled plugins\n" +
                        "- `ExilePather.*` — static pathfinding calculations and navigation\n" +
                        "- `PluginManager.*` — enabled plugins, plugin lookup\n\n" +
                        "## Key Namespaces\n" +
                        "- `DreamPoeBot.Loki.Game` — LokiPoe, game objects, game data\n" +
                        "- `DreamPoeBot.Loki.Game.Objects` — Monster, Chest, Item, etc.\n" +
                        "- `DreamPoeBot.Loki.Bot` — BotManager, PluginManager, etc.\n" +
                        "- `DreamPoeBot.Loki.Bot.Pathfinding` — ExilePather\n" +
                        "- `DreamPoeBot.Loki.Common` — Logger, Configuration\n" +
                        "- `DreamPoeBot.BotFramework` — KeyManager, MouseManager\n\n" +
                        "## Example: Read-only query\n" +
                        "```csharp\n" +
                        "using DreamPoeBot.Loki.Game;\n\n" +
                        "public class Script\n" +
                        "{\n" +
                        "    public object Execute()\n" +
                        "    {\n" +
                        "        return new {\n" +
                        "            InGame = LokiPoe.IsInGame,\n" +
                        "            Player = LokiPoe.Me?.Name\n" +
                        "        };\n" +
                        "    }\n" +
                        "}\n" +
                        "```\n\n" +
                        "## Example: Game interaction (with ProcessHookManager)\n" +
                        "```csharp\n" +
                        "using DreamPoeBot.Loki.Game;\n\n" +
                        "public class Script\n" +
                        "{\n" +
                        "    public object Execute()\n" +
                        "    {\n" +
                        "        LokiPoe.ProcessHookManager.Enable();\n" +
                        "        try\n" +
                        "        {\n" +
                        "            // game interaction code here\n" +
                        "            return new { Success = true };\n" +
                        "        }\n" +
                        "        finally\n" +
                        "        {\n" +
                        "            LokiPoe.ProcessHookManager.Disable();\n" +
                        "        }\n" +
                        "    }\n" +
                        "}\n" +
                        "```\n",
                    ["inputSchema"] = new Dictionary<string, object>
                    {
                        ["type"] = "object",
                        ["properties"] = new Dictionary<string, object>
                        {
                            ["code"] = new Dictionary<string, object>
                            {
                                ["type"] = "string",
                                ["description"] =
                                    "C# code defining a public class with a public object Execute() method."
                            },
                            ["timeout"] = new Dictionary<string, object>
                            {
                                ["type"] = "integer",
                                ["description"] = "Timeout in seconds. Default is 30.",
                                ["default"] = 30
                            }
                        },
                        ["required"] = new[] { "code" }
                    }
                }
            };
        }

        private static object CollectMainInventorySnapshot()
        {
            if (!LokiPoe.IsInGame)
                return new { inGame = false, items = new List<object>() };
            var items = new List<object>();
            try
            {
                var inv = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory;
                if (inv?.Items != null)
                {
                    foreach (var it in inv.Items)
                    {
                        if (it == null || !it.IsValid) continue;
                        items.Add(new
                        {
                            localId = it.LocalId,
                            name = it.FullName ?? it.Name,
                            itemClass = it.Class,
                            rarity = it.Rarity.ToString(),
                            stack = it.StackCount,
                            x = it.LocationTopLeft.X,
                            y = it.LocationTopLeft.Y
                        });
                    }
                }
            }
            catch { }
            return new { inGame = true, count = items.Count, items };
        }

        private static object CollectNearbyEntitiesSnapshot(float radius)
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null)
                return new { inGame = false, monsters = new List<object>(), worldItems = new List<object>(), chests = new List<object>() };
            var monsters = new List<object>();
            var worldItems = new List<object>();
            var chests = new List<object>();
            try
            {
                if (LokiPoe.ObjectManager.TryGetObjects(out List<NetworkObject> allObjs) && allObjs != null)
                {
                    foreach (var obj in allObjs)
                    {
                        if (obj == null || !obj.IsValid || obj.Distance > radius) continue;
                        if (obj is Monster m && !m.IsDead && m.IsHostile && monsters.Count < 40)
                        {
                            monsters.Add(new { id = m.Id, name = m.Name, rarity = m.Rarity.ToString(), isMapBoss = m.IsMapBoss, dist = Math.Round(m.Distance, 1), pos = $"{m.Position.X},{m.Position.Y}" });
                        }
                        else if (obj is WorldItem wi && wi.Item != null && worldItems.Count < 40)
                        {
                            worldItems.Add(new { id = wi.Id, name = wi.Item.FullName ?? wi.Item.Name, rarity = wi.Item.Rarity.ToString(), dist = Math.Round(wi.Distance, 1) });
                        }
                        else if (obj is Chest ch && !ch.IsOpened && chests.Count < 25)
                        {
                            chests.Add(new { id = ch.Id, name = ch.Name, dist = Math.Round(ch.Distance, 1) });
                        }
                    }
                }
            }
            catch { }
            return new { inGame = true, radius, monsters, worldItems, chests };
        }

        private static async Task<object> RunReadOnlyOnTickAsync(Func<object> fn, int timeoutSec)
        {
            if (!BotManager.IsRunning)
                return fn();

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSec));
            var tcs = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
            PendingReadOnlyActions.Enqueue((fn, tcs, cts.Token));
            var completed = await Task.WhenAny(tcs.Task, Task.Delay(TimeSpan.FromSeconds(timeoutSec), cts.Token)).ConfigureAwait(false);
            if (completed == tcs.Task)
                return await tcs.Task.ConfigureAwait(false);
            cts.Cancel();
            throw new TimeoutException($"Timed out after {timeoutSec}s waiting for bot tick thread.");
        }

        private static Dictionary<string, object> GetFreshTickSnapshotPayload()
        {
            var snap = Volatile.Read(ref _cachedTickSnapshot);
            if (snap == null) return null;
            double ageMs = (Stopwatch.GetTimestamp() - snap.CapturedTimestamp) * 1000.0 / Stopwatch.Frequency;
            return ageMs <= TickSnapshotFreshnessWindowMs ? snap.Payload : null;
        }

        private static readonly ConcurrentQueue<(Func<object> Fn, TaskCompletionSource<object> Tcs, CancellationToken Ct)> PendingReadOnlyActions =
            new ConcurrentQueue<(Func<object>, TaskCompletionSource<object>, CancellationToken)>();

        private static object CreateResponse(JToken id, object result)
        {
            return new Dictionary<string, object>
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id,
                ["result"] = result
            };
        }

        private static object CreateErrorResponse(JToken id, int code, string message)
        {
            return new Dictionary<string, object>
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id,
                ["error"] = new Dictionary<string, object>
                {
                    ["code"] = code,
                    ["message"] = message
                }
            };
        }

        private async Task SendResponseAsync(HttpListenerResponse response, object result, CancellationToken ct = default)
        {
            var json = JsonConvert.SerializeObject(result, new JsonSerializerSettings
            {
                NullValueHandling = NullValueHandling.Include
            });

            var buffer = Encoding.UTF8.GetBytes(json);
            response.StatusCode = 200;
            response.ContentLength64 = buffer.Length;
            await response.OutputStream.WriteAsync(buffer, 0, buffer.Length, ct).ConfigureAwait(false);
            response.Close();
        }

        private async Task SendJsonRpcErrorAsync(HttpListenerResponse response, JToken id, int code, string message, CancellationToken ct = default)
        {
            var errorResponse = CreateErrorResponse(id, code, message);
            response.StatusCode = 200;
            await SendResponseAsync(response, errorResponse, ct).ConfigureAwait(false);
        }

        public void Dispose()
        {
            Stop();
        }
    }
}
