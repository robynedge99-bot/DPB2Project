using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using Dpb2Supervisor.Core.Lifecycle;
using Dpb2Supervisor.Core.Logging;
using Dpb2Supervisor.Core.Models;
using Dpb2Supervisor.Core.Reporting;
using Dpb2Supervisor.Core.State;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Hosting;

namespace Dpb2Supervisor.App.Services;

public sealed record SupervisorStatusDto(
    bool AutoHealingPaused,
    bool LoopBreakerTripped,
    string? LoopBreakerReason,
    bool PoeRunning,
    bool DpbRunning,
    bool PobReduxRunning,
    bool MarketAppRunning,
    int ConsecutiveFailures,
    int RecentCrashCount,
    int RecentDeathCount,
    string? ActiveLogFile,
    DateTime LastPollUtc,
    HealthSnapshot? Snapshot,
    SessionMetricsSnapshot Session);

public sealed class SupervisorHostedService : BackgroundService
{
    private readonly SupervisorConfig _config;
    private readonly ProcessLifecycleManager _lifecycle;
    private readonly IMcpEvalClient _mcp;
    private readonly SupervisorEvaluator _evaluator;
    private readonly RecoveryPolicy _policy;
    private readonly LogFileTailer _logTailer;
    private readonly RetryLoopTracker _retryTracker = new();
    private readonly LogLoopTracker _logLoopTracker = new();
    private readonly IncidentReportService _reportService;
    private readonly SessionTracker _sessionTracker = new();
    private readonly PlayScheduler _scheduler;
    private PlayScheduleState? _lastScheduleState;
    private static readonly HttpClient BridgeHttp = new() { Timeout = TimeSpan.FromMilliseconds(900) };
    private readonly IHttpClientFactory? _httpClientFactory;
    private readonly IHubContext<TelemetryHub> _hub;
    private readonly SemaphoreSlim _controlLock = new(1, 1);
    private readonly object _incidentsLock = new();

    private readonly ConcurrentQueue<string> _recentLogs = new();
    private readonly List<SupervisorIncident> _incidents = new();
    private HealthSnapshot? _lastSnapshot;
    private DateTime _lastPollUtc = DateTime.UtcNow;
    private DateTime _cooldownUntilUtc = DateTime.MinValue;
    private int _consecutiveFailures;
    private int _consecutiveMcpFailures;
    private bool _manualPause;
    private int _lastSyncedLevel;
    private int _pobSyncInFlight;
    private bool _wasDead;
    private DateTime _lastNoTasksRanUtc = DateTime.MinValue;

    public SupervisorHostedService(
        SupervisorConfig config,
        ProcessLifecycleManager lifecycle,
        IMcpEvalClient mcp,
        IHubContext<TelemetryHub> hub,
        IHttpClientFactory? httpClientFactory = null)
    {
        _config = config;
        _lifecycle = lifecycle;
        _mcp = mcp;
        _hub = hub;
        _httpClientFactory = httpClientFactory;
        _evaluator = new SupervisorEvaluator(
            stuckThresholdSeconds: config.StuckThresholdSeconds,
            cursorStuckSeconds: config.CursorStuckThresholdSeconds,
            townIdleStallSeconds: config.TownIdleStallSeconds,
            combatStallSeconds: config.CombatStallSeconds,
            mapDeviceStallSeconds: config.MapDeviceStallSeconds);
        _policy = new RecoveryPolicy(
            config.BackoffSeconds,
            config.LoopBreakerWindowMinutes,
            config.MaxCrashesInWindow,
            config.MaxDeathsInWindow);
        _logTailer = new LogFileTailer(Path.Combine(config.Dpb2Dir, "Logs"), startAtEndOfExisting: true, searchPattern: "DreamPoeBot *.txt");
        _reportService = new IncidentReportService(config.ReportsDir);
        _scheduler = new PlayScheduler(config.PlaySchedule);
    }

    public PlayScheduleStatus GetScheduleStatus() => _scheduler.GetStatus();

    public async Task<PlayScheduleStatus> SetScheduleOverrideAsync(ScheduleOverrideMode mode, CancellationToken ct = default)
    {
        _scheduler.SetOverride(mode);
        var status = _scheduler.GetStatus();
        EnqueueLog($"[UK Schedule] Override set to {mode} (State: {status.State}, UK: {status.UkNow:HH:mm:ss})");
        await _hub.Clients.All.SendAsync("ScheduleUpdated", status, ct).ConfigureAwait(false);
        return status;
    }

    public async Task<PlayScheduleStatus> RerollScheduleTodayAsync(CancellationToken ct = default)
    {
        _scheduler.RerollToday();
        var status = _scheduler.GetStatus();
        EnqueueLog($"[UK Schedule] Today's schedule rerolled (State: {status.State}, UK: {status.UkNow:HH:mm:ss})");
        await _hub.Clients.All.SendAsync("ScheduleUpdated", status, ct).ConfigureAwait(false);
        return status;
    }

    public void ReloadConfig()
    {
        _evaluator.Reconfigure(
            _config.StuckThresholdSeconds,
            _config.CursorStuckThresholdSeconds,
            _config.TownIdleStallSeconds,
            _config.CombatStallSeconds,
            _config.MapDeviceStallSeconds);
        _policy.Reconfigure(
            _config.BackoffSeconds,
            _config.LoopBreakerWindowMinutes,
            _config.MaxCrashesInWindow,
            _config.MaxDeathsInWindow);
        _scheduler.Reconfigure(_config.PlaySchedule);
    }

    public SupervisorStatusDto GetStatus() => new(
        _manualPause,
        _policy.IsLoopBreakerTripped,
        _policy.TripReason,
        _lifecycle.IsPoeRunning(),
        _lifecycle.IsDpbRunning(),
        _lifecycle.IsPobReduxRunning(),
        _lifecycle.IsMarketAppRunning(),
        _consecutiveFailures,
        _policy.RecentCrashCount,
        _policy.RecentDeathCount,
        _logTailer.CurrentFilePath,
        _lastPollUtc,
        _lastSnapshot,
        _sessionTracker.GetSnapshot());

    public string MarketBridgeBaseUrl => _config.MarketBridgeBaseUrl.TrimEnd('/');

    public async Task ResetSessionAsync(CancellationToken ct = default)
    {
        _sessionTracker.Reset();
        try
        {
            await BridgeHttp.PostAsync($"{_config.MarketBridgeBaseUrl.TrimEnd('/')}/api/session-stats/reset", null, ct).ConfigureAwait(false);
        }
        catch
        {
        }
        await _hub.Clients.All.SendAsync("StatusUpdated", GetStatus(), ct).ConfigureAwait(false);
    }

    private async Task<bool> SyncPobReduxLevelAsync(int level, CancellationToken ct)
    {
        try
        {
            string tokenPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "dev.pobredux.desktop", "mcp-token");
            if (!File.Exists(tokenPath))
                return false;

            string token = (await File.ReadAllTextAsync(tokenPath, ct).ConfigureAwait(false)).Trim();
            if (string.IsNullOrWhiteSpace(token))
                return false;

            using var http = _httpClientFactory?.CreateClient("pob") ?? new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
            http.Timeout = TimeSpan.FromSeconds(4);
            using var initReq = new HttpRequestMessage(HttpMethod.Post, "http://127.0.0.1:7315/mcp")
            {
                Content = new StringContent(
                    System.Text.Json.JsonSerializer.Serialize(new
                    {
                        jsonrpc = "2.0",
                        id = 1,
                        method = "initialize",
                        @params = new
                        {
                            protocolVersion = "2025-03-26",
                            capabilities = new { },
                            clientInfo = new { name = "Dpb2Supervisor", version = "1.0" }
                        }
                    }),
                    System.Text.Encoding.UTF8,
                    "application/json")
            };
            initReq.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            initReq.Headers.Accept.Add(new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));
            initReq.Headers.Accept.Add(new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("text/event-stream"));
            using var initResp = await http.SendAsync(initReq, ct).ConfigureAwait(false);
            if (!initResp.IsSuccessStatusCode || !initResp.Headers.TryGetValues("mcp-session-id", out var sids))
                return false;

            string? sid = sids.FirstOrDefault();
            if (string.IsNullOrWhiteSpace(sid))
                return false;

            using var notifyReq = new HttpRequestMessage(HttpMethod.Post, "http://127.0.0.1:7315/mcp")
            {
                Content = new StringContent("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}", System.Text.Encoding.UTF8, "application/json")
            };
            notifyReq.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            notifyReq.Headers.Add("mcp-session-id", sid);
            notifyReq.Headers.Accept.Add(new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));
            notifyReq.Headers.Accept.Add(new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("text/event-stream"));
            using var _ = await http.SendAsync(notifyReq, ct).ConfigureAwait(false);

            using var lvlReq = new HttpRequestMessage(HttpMethod.Post, "http://127.0.0.1:7315/mcp")
            {
                Content = new StringContent(
                    System.Text.Json.JsonSerializer.Serialize(new
                    {
                        jsonrpc = "2.0",
                        id = 2,
                        method = "tools/call",
                        @params = new { name = "set_level", arguments = new { level } }
                    }),
                    System.Text.Encoding.UTF8,
                    "application/json")
            };
            lvlReq.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            lvlReq.Headers.Add("mcp-session-id", sid);
            lvlReq.Headers.Accept.Add(new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));
            lvlReq.Headers.Accept.Add(new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("text/event-stream"));
            using var lvlResp = await http.SendAsync(lvlReq, ct).ConfigureAwait(false);
            return lvlResp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    public IReadOnlyList<SupervisorIncident> GetIncidents()
    {
        lock (_incidentsLock)
        {
            return _incidents.AsEnumerable().Reverse().ToList();
        }
    }

    public IReadOnlyList<string> GetRecentLogs() => _recentLogs.ToList();

    public void ClearIncidents(string? categoryFilter = null)
    {
        lock (_incidentsLock)
        {
            if (string.IsNullOrWhiteSpace(categoryFilter) || categoryFilter.Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                _incidents.Clear();
                return;
            }

            _incidents.RemoveAll(i => i.Category.ToString().Equals(categoryFilter, StringComparison.OrdinalIgnoreCase));
        }
    }

    public bool DismissIncident(string id)
    {
        lock (_incidentsLock)
        {
            return _incidents.RemoveAll(i => i.Id == id) > 0;
        }
    }

    public string? GetAntigravityPrompt(string id)
    {
        SupervisorIncident? incident;
        lock (_incidentsLock)
        {
            incident = _incidents.FirstOrDefault(i => i.Id == id);
        }
        return incident == null ? null : _reportService.FormatAntigravityPrompt(incident);
    }

    public async Task<string> ExecuteControlAsync(string action, CancellationToken ct = default)
    {
        await _controlLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            switch (action.ToLowerInvariant())
            {
                case "start":
                    _evaluator.ResetTimers();
                    await _lifecycle.StartBotAsync(ct).ConfigureAwait(false);
                    return "Bot start requested.";
                case "stop":
                    _manualPause = true;
                    await _lifecycle.StopBotAsync(ct).ConfigureAwait(false);
                    return "Bot stopped and auto-healing paused.";
                case "restart-dpb2":
                    _manualPause = false;
                    _policy.Reset();
                    _consecutiveFailures = 0;
                    _consecutiveMcpFailures = 0;
                    _wasDead = false;
                    _lastSnapshot = null;
                    _evaluator.ResetTimers(resetBotStarted: true);
                    await _lifecycle.RestartDpb2Async(ct).ConfigureAwait(false);
                    return "DPB2 restarted.";
                case "restart-all":
                    _manualPause = false;
                    _policy.Reset();
                    _consecutiveFailures = 0;
                    _consecutiveMcpFailures = 0;
                    _wasDead = false;
                    _lastSnapshot = null;
                    _evaluator.ResetTimers(resetBotStarted: true);
                    await _lifecycle.RestartAllAsync(ct).ConfigureAwait(false);
                    return "PoE2 and DPB2 restarted.";
                case "pause":
                    _manualPause = true;
                    return "Auto-healing paused.";
                case "resume":
                    _manualPause = false;
                    _policy.Reset();
                    _consecutiveFailures = 0;
                    _cooldownUntilUtc = DateTime.MinValue;
                    return "Auto-healing resumed.";
                default:
                    throw new ArgumentException($"Unknown control action: {action}", nameof(action));
            }
        }
        finally
        {
            _controlLock.Release();
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            _lifecycle.EnsureMarketAppRunning();
        }
        catch (Exception ex)
        {
            EnqueueLog($"[MarketApp Startup] {ex.Message}");
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await PollOnceAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                EnqueueLog($"[Supervisor Error] {ex.Message}");
            }

            await Task.Delay(TimeSpan.FromSeconds(_config.PollIntervalSeconds), stoppingToken).ConfigureAwait(false);
        }
    }

    private async Task<bool> HandleScheduleGateAsync(CancellationToken ct)
    {
        var sched = _scheduler.GetStatus();
        if (_lastScheduleState != sched.State)
        {
            var prev = _lastScheduleState;
            _lastScheduleState = sched.State;
            EnqueueLog($"[UK Schedule] Transition {prev?.ToString() ?? "Init"} -> {sched.State} (Mode: {sched.Mode}, UK: {sched.UkNow:HH:mm:ss})");

            if (sched.State == PlayScheduleState.Break)
            {
                await _controlLock.WaitAsync(ct).ConfigureAwait(false);
                try { await _lifecycle.StopBotAsync(ct).ConfigureAwait(false); }
                finally { _controlLock.Release(); }
            }
            else if (sched.State == PlayScheduleState.Sleeping)
            {
                await _controlLock.WaitAsync(ct).ConfigureAwait(false);
                try { await _lifecycle.StopAllAsync(ct).ConfigureAwait(false); }
                finally { _controlLock.Release(); }
            }
            else if (sched.State == PlayScheduleState.Playing && prev is PlayScheduleState.Break or PlayScheduleState.Sleeping)
            {
                await _controlLock.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    if (_lifecycle.IsPoeRunning() && _lifecycle.IsDpbRunning())
                        await _lifecycle.StartBotAsync(ct).ConfigureAwait(false);
                    else if (_lifecycle.IsPoeRunning())
                        await _lifecycle.RestartDpb2Async(ct).ConfigureAwait(false);
                    else
                        await _lifecycle.RestartAllAsync(ct).ConfigureAwait(false);
                }
                finally { _controlLock.Release(); }
            }

            await _hub.Clients.All.SendAsync("ScheduleUpdated", sched, ct).ConfigureAwait(false);
        }

        return sched.State == PlayScheduleState.Playing;
    }

    public async Task PollOnceAsync(CancellationToken ct = default)
    {
        _lastPollUtc = DateTime.UtcNow;

        if (!await HandleScheduleGateAsync(ct).ConfigureAwait(false))
        {
            // Keep read-only telemetry live during Break/Sleeping without issuing recovery actions.
            if (_lifecycle.IsDpbRunning())
            {
                var readonlySnap = await _mcp.GetHealthAsync(ct).ConfigureAwait(false);
                if (readonlySnap != null)
                {
                    readonlySnap.OpenUIs ??= new List<string>();
                    readonlySnap.ActiveEndgameQuests ??= new List<string>();
                    readonlySnap.Position ??= "None";
                    readonlySnap.AreaName ??= "Not In Game";
                    _lastSnapshot = readonlySnap;
                }
            }
            await _hub.Clients.All.SendAsync("StatusUpdated", GetStatus(), ct).ConfigureAwait(false);
            return;
        }

        // 1. Tail logs and classify any new error lines, retry loops, or repeated log cycles
        var newLines = _logTailer.ReadNewLines();
        LogSeverityKind? logTrigger = null;
        string? triggerLine = null;
        string? retryLoopLine = null;
        LogLoopMatch? logLoopMatch = null;

        foreach (var line in newLines)
        {
            EnqueueLog(line);
            if (line.Contains("runRes=NoTasksRan", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("NoTasksRan", StringComparison.OrdinalIgnoreCase))
            {
                _lastNoTasksRanUtc = DateTime.UtcNow;
            }
            var kind = LogClassifier.Classify(line);
            if (kind != LogSeverityKind.None && (logTrigger == null || kind > logTrigger.Value))
            {
                logTrigger = kind;
                triggerLine = line;
            }
            if (_retryTracker.RecordLine(line, DateTime.UtcNow))
            {
                retryLoopLine = line;
            }
            var loopMatch = _logLoopTracker.RecordLine(line, DateTime.UtcNow);
            if (loopMatch != null && logLoopMatch == null)
            {
                logLoopMatch = loopMatch;
            }
        }

        if (retryLoopLine != null)
        {
            await RecordAndEscalateAsync(
                IncidentKind.InteractionLoop,
                IncidentSeverity.Warning,
                $"Repeated interaction retry loop detected: {retryLoopLine}",
                "Flagged as Improvement",
                ct).ConfigureAwait(false);
        }

        if (logLoopMatch != null && retryLoopLine == null && logTrigger == null)
        {
            await RecordAndEscalateAsync(
                IncidentKind.LogLoop,
                IncidentSeverity.Warning,
                $"Repeated log cycle ({logLoopMatch.Count}x in {logLoopMatch.WindowSeconds:F0}s): {logLoopMatch.Signature}",
                "Flagged as Improvement",
                ct).ConfigureAwait(false);
        }

        if (newLines.Count > 0)
        {
            await _hub.Clients.All.SendAsync("LogsAppended", newLines, ct).ConfigureAwait(false);
        }

        // 2. Sample health from DPBMcpEval & session stats from MarketBridgeService
        bool poeRunning = _lifecycle.IsPoeRunning();
        bool dpbRunning = _lifecycle.IsDpbRunning();
        bool transitionInFlight = _controlLock.CurrentCount == 0;
        var sampledSnapshot = dpbRunning ? await _mcp.GetHealthAsync(ct).ConfigureAwait(false) : null;
        if (sampledSnapshot != null)
        {
            sampledSnapshot.OpenUIs ??= new List<string>();
            sampledSnapshot.ActiveEndgameQuests ??= new List<string>();
            sampledSnapshot.Position ??= "None";
            sampledSnapshot.AreaName ??= "Not In Game";
            _consecutiveMcpFailures = 0;
            sampledSnapshot.RecentNoTasksRan = (DateTime.UtcNow - _lastNoTasksRanUtc).TotalSeconds <= 15.0;
            _lastSnapshot = sampledSnapshot;
        }
        else if (!dpbRunning)
        {
            _consecutiveMcpFailures = 0;
            _lastSnapshot = null;
        }
        else if (!transitionInFlight)
        {
            _consecutiveMcpFailures++;
            if (_consecutiveMcpFailures >= 3)
            {
                _lastSnapshot = null;
            }
        }
        if (_lastSnapshot is { InGame: true, Level: > 0 } &&
            _lastSnapshot.Level != _lastSyncedLevel &&
            Interlocked.Exchange(ref _pobSyncInFlight, 1) == 0)
        {
            int level = _lastSnapshot.Level;
            _ = Task.Run(async () =>
            {
                try
                {
                    if (await SyncPobReduxLevelAsync(level, ct).ConfigureAwait(false))
                    {
                        _lastSyncedLevel = level;
                    }
                }
                finally
                {
                    Interlocked.Exchange(ref _pobSyncInFlight, 0);
                }
            }, ct);
        }
        BotSessionStatsDto? botStats = null;
        if (dpbRunning)
        {
            try
            {
                botStats = await BridgeHttp.GetFromJsonAsync<BotSessionStatsDto>($"{_config.MarketBridgeBaseUrl.TrimEnd('/')}/api/session-stats", ct).ConfigureAwait(false);
            }
            catch
            {
            }
        }
        _sessionTracker.Update(_lastSnapshot, botStats, DateTime.UtcNow);

        await _hub.Clients.All.SendAsync("StatusUpdated", GetStatus(), ct).ConfigureAwait(false);

        if (_manualPause || _policy.IsLoopBreakerTripped || DateTime.UtcNow < _cooldownUntilUtc || transitionInFlight || _controlLock.CurrentCount == 0)
        {
            return;
        }

        // 3. Death edge-trigger tracking (only on fresh non-null snapshot)
        if (sampledSnapshot?.IsDead == true && !_wasDead)
        {
            _wasDead = true;
            if (_policy.RecordDeath(DateTime.UtcNow))
            {
                await RecordAndEscalateAsync(
                    IncidentKind.LoopBreakerTripped,
                    IncidentSeverity.Critical,
                    _policy.TripReason ?? "Death loop detected.",
                    "Paused auto-healing",
                    ct).ConfigureAwait(false);
                return;
            }
        }
        else if (sampledSnapshot?.IsDead == false)
        {
            _wasDead = false;
        }

        // 4. Handle log-based triggers first
        if (logTrigger != null)
        {
            var action = logTrigger is LogSeverityKind.InjectionFailed or LogSeverityKind.StackOverflow
                ? RecoveryAction.RestartAll
                : RecoveryAction.SoftRestartBot;

            var incKind = logTrigger switch
            {
                LogSeverityKind.InjectionFailed => IncidentKind.InjectionFailed,
                LogSeverityKind.StackOverflow => IncidentKind.StackOverflow,
                LogSeverityKind.LoopBreaker => IncidentKind.LoopBreakerTripped,
                _ => IncidentKind.LogException
            };

            await ApplyRecoveryAsync(action, incKind, $"Log trigger: {triggerLine}", ct).ConfigureAwait(false);
            return;
        }

        // 5. Evaluate live state machine
        var evalSnapshot = dpbRunning ? sampledSnapshot : null;
        var decision = _evaluator.Evaluate(evalSnapshot, poeRunning, dpbRunning, DateTime.UtcNow);
        if (decision.Action is not (RecoveryAction.None or RecoveryAction.WaitStartup))
        {
            await ApplyRecoveryAsync(decision.Action, decision.IncidentKind, decision.Reason, ct).ConfigureAwait(false);
        }
        else if (decision.Action == RecoveryAction.None && sampledSnapshot?.BotRunning == true)
        {
            _consecutiveFailures = 0;
        }
    }

    private async Task ApplyRecoveryAsync(
        RecoveryAction action,
        IncidentKind kind,
        string reason,
        CancellationToken ct)
    {
        await _controlLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_manualPause || _policy.IsLoopBreakerTripped || DateTime.UtcNow < _cooldownUntilUtc)
            {
                return;
            }

            if (action is RecoveryAction.RestartDpb2 or RecoveryAction.RestartAll)
            {
                if (_policy.RecordCrash(DateTime.UtcNow))
                {
                    await RecordAndEscalateAsync(
                        IncidentKind.LoopBreakerTripped,
                        IncidentSeverity.Critical,
                        _policy.TripReason ?? "Crash loop detected.",
                        "Paused auto-healing",
                        ct).ConfigureAwait(false);
                    return;
                }
            }

            _consecutiveFailures++;
            var delay = _policy.GetBackoffDelay(_consecutiveFailures);
            _cooldownUntilUtc = DateTime.UtcNow.Add(delay);

            await RecordAndEscalateAsync(kind, IncidentSeverity.Error, reason, action.ToString(), ct).ConfigureAwait(false);

            switch (action)
            {
                case RecoveryAction.SoftRestartBot:
                    _evaluator.ResetTimers();
                    await _lifecycle.SoftRestartBotAsync(ct).ConfigureAwait(false);
                    break;
                case RecoveryAction.RestartDpb2:
                    _evaluator.ResetTimers();
                    _wasDead = false;
                    _lastSnapshot = null;
                    _consecutiveMcpFailures = 0;
                    await _lifecycle.RestartDpb2Async(ct).ConfigureAwait(false);
                    break;
                case RecoveryAction.RestartAll:
                    _evaluator.ResetTimers();
                    _wasDead = false;
                    _lastSnapshot = null;
                    _consecutiveMcpFailures = 0;
                    await _lifecycle.RestartAllAsync(ct).ConfigureAwait(false);
                    break;
                case RecoveryAction.RecoverFromMenu:
                    _evaluator.ResetTimers();
                    await _mcp.RecoverFromMenuAsync(ct).ConfigureAwait(false);
                    break;
            }
        }
        finally
        {
            _controlLock.Release();
        }
    }

    private async Task RecordAndEscalateAsync(
        IncidentKind kind,
        IncidentSeverity severity,
        string summary,
        string actionTaken,
        CancellationToken ct)
    {
        var category = SupervisorIncident.ClassifyCategory(kind, severity);
        var incident = new SupervisorIncident
        {
            TimestampUtc = DateTime.UtcNow,
            Kind = kind,
            Severity = severity,
            Category = category,
            Summary = summary,
            ActionTaken = actionTaken,
            Snapshot = _lastSnapshot,
            RecentLogLines = _recentLogs.TakeLast(40).ToList()
        };
        var diag = IncidentDiagnosisHelper.Diagnose(incident);
        incident.WhatFound = diag.WhatFound;
        incident.WhatSupervisorDid = diag.WhatSupervisorDid;
        incident.WhatNeedsToBeDone = diag.WhatNeedsToBeDone;

        lock (_incidentsLock)
        {
            _incidents.Add(incident);
            while (_incidents.Count > 50)
            {
                _incidents.RemoveAt(0);
            }
        }

        // Only persist disk reports for Major Issues and Improvements (skip routine AutoHandled noise).
        if (category != ReportCategory.AutoHandled)
        {
            _reportService.WriteReport(incident);
        }
        await _hub.Clients.All.SendAsync("IncidentRecorded", incident, ct).ConfigureAwait(false);
    }

    private void EnqueueLog(string line)
    {
        _recentLogs.Enqueue(line);
        while (_recentLogs.Count > 200)
        {
            _recentLogs.TryDequeue(out _);
        }
    }
}
