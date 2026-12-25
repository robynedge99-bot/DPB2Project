using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading;
using Dpb2Supervisor.App.Services;
using Dpb2Supervisor.App.Tray;
using Dpb2Supervisor.Core.Lifecycle;
using Dpb2Supervisor.Core.Models;

bool isSmokeCheck = false;
string? customConfigPath = null;
var filteredArgsList = new List<string>();

for (int i = 0; i < args.Length; i++)
{
    string arg = args[i];
    if (string.Equals(arg, "--smoke-check", StringComparison.OrdinalIgnoreCase))
    {
        isSmokeCheck = true;
    }
    else if (string.Equals(arg, "--config", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
    {
        customConfigPath = args[++i];
    }
    else if (arg.StartsWith("--config=", StringComparison.OrdinalIgnoreCase))
    {
        customConfigPath = arg.Substring("--config=".Length);
    }
    else
    {
        filteredArgsList.Add(arg);
    }
}

string[] filteredArgs = filteredArgsList.ToArray();

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = filteredArgs,
    ContentRootPath = AppContext.BaseDirectory
});

if (!string.IsNullOrWhiteSpace(customConfigPath))
{
    string resolvedConfigPath = Path.GetFullPath(customConfigPath);
    if (!File.Exists(resolvedConfigPath))
    {
        Console.Error.WriteLine($"[SupervisorConfig Error] Specified --config file not found: {resolvedConfigPath}");
        Environment.ExitCode = 1;
        return;
    }

    builder.Configuration.Sources.Clear();
    builder.Configuration.AddJsonFile(resolvedConfigPath, optional: false, reloadOnChange: false);
    builder.Configuration.AddEnvironmentVariables();
    if (filteredArgs.Length > 0)
        builder.Configuration.AddCommandLine(filteredArgs);
}

var config = builder.Configuration.GetSection("Supervisor").Get<SupervisorConfig>() ?? new SupervisorConfig();
string activeConfigJsonPath = !string.IsNullOrWhiteSpace(customConfigPath)
    ? Path.GetFullPath(customConfigPath)
    : Path.Combine(AppContext.BaseDirectory, "appsettings.json");
if (File.Exists(activeConfigJsonPath) &&
    !builder.Configuration.GetSection("Supervisor:BackoffSeconds").GetChildren().Any())
{
    try
    {
        if (JsonNode.Parse(File.ReadAllText(activeConfigJsonPath)) is JsonObject rootJson &&
            rootJson["Supervisor"] is JsonObject supJson &&
            supJson["BackoffSeconds"] is JsonArray backoffArr &&
            backoffArr.Count == 0)
        {
            config.BackoffSeconds = Array.Empty<int>();
        }
    }
    catch
    {
    }
}
if (!SupervisorConfigValidator.Validate(config, out var configErrors))
{
    foreach (var err in configErrors)
        Console.Error.WriteLine($"[SupervisorConfig Error] {err}");
    Environment.ExitCode = 1;
    return;
}

Mutex? singleInstanceMutex = null;
if (!isSmokeCheck)
{
    singleInstanceMutex = new Mutex(true, @"Global\Dpb2Supervisor.App.SingleInstance", out bool createdNew);
    if (!createdNew)
    {
        singleInstanceMutex.Dispose();
        try
        {
            Process.Start(new ProcessStartInfo($"http://localhost:{config.SupervisorPort}") { UseShellExecute = true });
        }
        catch
        {
        }
        return;
    }
}

builder.WebHost.UseUrls($"http://localhost:{config.SupervisorPort}");

builder.Services.ConfigureHttpJsonOptions(opts =>
{
    opts.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

builder.Services.AddSingleton(config);
builder.Services.AddSingleton<IProcessRunner, WindowsProcessRunner>();
builder.Services.AddHttpClient("bridge", c => c.Timeout = TimeSpan.FromMilliseconds(1500));
builder.Services.AddHttpClient("mcp", c => c.Timeout = TimeSpan.FromSeconds(20));
builder.Services.AddHttpClient("pob", c => c.Timeout = TimeSpan.FromSeconds(4));
builder.Services.AddHttpClient<IMcpEvalClient, HttpMcpEvalClient>();
builder.Services.AddSingleton<ProcessLifecycleManager>();
builder.Services.AddSingleton<Dpb2Supervisor.Core.Isolation.IJobObjectController, JobObjectController>();
builder.Services.AddSingleton<Dpb2Supervisor.Core.Isolation.IIsolationBackend, LocalUserSession1Backend>();
builder.Services.AddSingleton<ApiTokenManager>();
builder.Services.AddSingleton<SlotCredentialStore>();
builder.Services.AddSingleton<HostMetricsService>();
builder.Services.AddSingleton<OrchestratorService>();
builder.Services.AddSingleton<SupervisorHostedService>();
if (!isSmokeCheck)
{
    builder.Services.AddHostedService(sp => sp.GetRequiredService<SupervisorHostedService>());
    builder.Services.AddHostedService<OrchestratorAutoLoginService>();
}
builder.Services.AddSignalR()
    .AddJsonProtocol(opts =>
    {
        opts.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

var app = builder.Build();

static bool IsAllowedLoopbackOrigin(HttpRequest req)
{
    if (!req.Headers.TryGetValue("Origin", out var originVals))
        return true;
    string origin = originVals.FirstOrDefault() ?? string.Empty;
    if (string.IsNullOrWhiteSpace(origin))
        return true;
    if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri))
        return false;
    string host = uri.Host;
    return host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
           host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
           host.Equals("::1", StringComparison.OrdinalIgnoreCase) ||
           host.Equals("[::1]", StringComparison.OrdinalIgnoreCase);
}

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapHub<TelemetryHub>("/hub/telemetry");
app.MapOrchestratorV2Endpoints();

app.MapGet("/api/status", (SupervisorHostedService sup) => Results.Ok(sup.GetStatus()));
app.MapGet("/api/incidents", (SupervisorHostedService sup) => Results.Ok(sup.GetIncidents()));
app.MapPost("/api/incidents/clear", (HttpRequest req, string? category, SupervisorHostedService sup) =>
{
    if (!IsAllowedLoopbackOrigin(req))
        return Results.Json(new { error = "Forbidden origin." }, statusCode: StatusCodes.Status403Forbidden);
    sup.ClearIncidents(category);
    return Results.Ok(new { cleared = category ?? "all" });
});
app.MapDelete("/api/incidents/{id}", (HttpRequest req, string id, SupervisorHostedService sup) =>
{
    if (!IsAllowedLoopbackOrigin(req))
        return Results.Json(new { error = "Forbidden origin." }, statusCode: StatusCodes.Status403Forbidden);
    return sup.DismissIncident(id) ? Results.Ok() : Results.NotFound();
});
app.MapGet("/api/logs/tail", (SupervisorHostedService sup) => Results.Ok(sup.GetRecentLogs()));
app.MapGet("/api/incidents/{id}/prompt", (string id, SupervisorHostedService sup) =>
{
    var prompt = sup.GetAntigravityPrompt(id);
    return prompt is null ? Results.NotFound() : Results.Text(prompt, "text/markdown");
});
app.MapPost("/api/control/{action}", async (HttpRequest req, string action, SupervisorHostedService sup, CancellationToken ct) =>
{
    if (!IsAllowedLoopbackOrigin(req))
        return Results.Json(new { error = "Forbidden origin." }, statusCode: StatusCodes.Status403Forbidden);
    try
    {
        var message = await sup.ExecuteControlAsync(action, ct);
        return Results.Ok(new { action, message });
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { action, error = ex.Message });
    }
    catch (Exception ex)
    {
        return Results.Json(new { action, error = ex.Message }, statusCode: StatusCodes.Status500InternalServerError);
    }
});
app.MapPost("/api/session/reset", async (HttpRequest req, SupervisorHostedService sup, CancellationToken ct) =>
{
    if (!IsAllowedLoopbackOrigin(req))
        return Results.Json(new { error = "Forbidden origin." }, statusCode: StatusCodes.Status403Forbidden);
    await sup.ResetSessionAsync(ct);
    return Results.Ok(new { message = "Session tracker reset." });
});
app.MapGet("/api/learner", async (IHttpClientFactory httpFactory, SupervisorHostedService sup, CancellationToken ct) =>
{
    try
    {
        var client = httpFactory.CreateClient("bridge");
        var json = await client.GetStringAsync($"{sup.MarketBridgeBaseUrl}/api/learner-stats", ct);
        return Results.Content(json, "application/json");
    }
    catch
    {
        return Results.Ok(new { available = false });
    }
});

app.MapGet("/api/radar/static", async (IHttpClientFactory httpFactory, SupervisorHostedService sup, CancellationToken ct) =>
{
    try
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromMilliseconds(1500));
        var client = httpFactory.CreateClient("bridge");
        var json = await client.GetStringAsync($"{sup.MarketBridgeBaseUrl}/radar/static", timeoutCts.Token).ConfigureAwait(false);
        return Results.Content(json, "application/json");
    }
    catch
    {
        return Results.Ok(new { available = false, inGame = false });
    }
});
app.MapGet("/api/radar/live", async (IHttpClientFactory httpFactory, SupervisorHostedService sup, CancellationToken ct) =>
{
    try
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromMilliseconds(1500));
        var client = httpFactory.CreateClient("bridge");
        var json = await client.GetStringAsync($"{sup.MarketBridgeBaseUrl}/radar/live", timeoutCts.Token).ConfigureAwait(false);
        return Results.Content(json, "application/json");
    }
    catch
    {
        return Results.Ok(new { available = false, inGame = false });
    }
});

app.MapGet("/api/schedule", (SupervisorHostedService sup) => Results.Ok(sup.GetScheduleStatus()));
app.MapPost("/api/schedule/override", async (HttpRequest req, ScheduleOverrideRequest reqBody, SupervisorHostedService sup, CancellationToken ct) =>
{
    if (!IsAllowedLoopbackOrigin(req))
        return Results.Json(new { error = "Forbidden origin." }, statusCode: StatusCodes.Status403Forbidden);
    var status = await sup.SetScheduleOverrideAsync(reqBody.Mode, ct);
    return Results.Ok(status);
});
app.MapPost("/api/schedule/reroll", async (HttpRequest req, SupervisorHostedService sup, CancellationToken ct) =>
{
    if (!IsAllowedLoopbackOrigin(req))
        return Results.Json(new { error = "Forbidden origin." }, statusCode: StatusCodes.Status403Forbidden);
    var status = await sup.RerollScheduleTodayAsync(ct);
    return Results.Ok(status);
});

var configLock = new object();
var configJsonOptions = new JsonSerializerOptions
{
    WriteIndented = true,
    Converters = { new JsonStringEnumConverter() }
};

static object SanitizeConfig(SupervisorConfig cfg) => new
{
    cfg.Poe2ExePath,
    cfg.Poe2ProcessName,
    cfg.Dpb2Dir,
    cfg.Dpb2ExeName,
    cfg.Dpb2CliArguments,
    cfg.MarketAppExePath,
    cfg.AutoLaunchMarketApp,
    cfg.McpEvalBaseUrl,
    cfg.SupervisorPort,
    cfg.ReportsDir,
    cfg.PollIntervalSeconds,
    cfg.StuckThresholdSeconds,
    cfg.TownIdleStallSeconds,
    cfg.CombatStallSeconds,
    cfg.MapDeviceStallSeconds,
    cfg.CursorStuckThresholdSeconds,
    cfg.LoopBreakerWindowMinutes,
    cfg.MaxCrashesInWindow,
    cfg.MaxDeathsInWindow,
    BackoffSeconds = cfg.BackoffSeconds.ToArray(),
    PlaySchedule = new
    {
        cfg.PlaySchedule.Enabled,
        cfg.PlaySchedule.Mode,
        cfg.PlaySchedule.TimeZoneId,
        cfg.PlaySchedule.MinJitterMinutes,
        cfg.PlaySchedule.MaxJitterMinutes
    }
};

app.MapGet("/api/config", (SupervisorConfig cfg) =>
{
    lock (configLock)
    {
        return Results.Ok(SanitizeConfig(cfg));
    }
});

app.MapPost("/api/config", (HttpRequest httpReq, SupervisorConfigUpdateRequest req, SupervisorConfig cfg, SupervisorHostedService sup) =>
{
    if (!IsAllowedLoopbackOrigin(httpReq))
        return Results.Json(new { error = "Forbidden origin." }, statusCode: StatusCodes.Status403Forbidden);

    object sanitized;
    SupervisorConfig snapshotForPersist;
    lock (configLock)
    {
        var candidate = new SupervisorConfig
        {
            Poe2ExePath = cfg.Poe2ExePath,
            Poe2ProcessName = cfg.Poe2ProcessName,
            Dpb2Dir = cfg.Dpb2Dir,
            Dpb2ExeName = cfg.Dpb2ExeName,
            Dpb2CliArguments = cfg.Dpb2CliArguments,
            MarketAppExePath = cfg.MarketAppExePath,
            AutoLaunchMarketApp = cfg.AutoLaunchMarketApp,
            McpEvalBaseUrl = cfg.McpEvalBaseUrl,
            SupervisorPort = cfg.SupervisorPort,
            ReportsDir = cfg.ReportsDir,
            PollIntervalSeconds = cfg.PollIntervalSeconds,
            StuckThresholdSeconds = cfg.StuckThresholdSeconds,
            TownIdleStallSeconds = cfg.TownIdleStallSeconds,
            CombatStallSeconds = cfg.CombatStallSeconds,
            MapDeviceStallSeconds = cfg.MapDeviceStallSeconds,
            CursorStuckThresholdSeconds = cfg.CursorStuckThresholdSeconds,
            LoopBreakerWindowMinutes = cfg.LoopBreakerWindowMinutes,
            MaxCrashesInWindow = cfg.MaxCrashesInWindow,
            MaxDeathsInWindow = cfg.MaxDeathsInWindow,
            BackoffSeconds = cfg.BackoffSeconds.ToArray(),
            PlaySchedule = new PlayScheduleConfig
            {
                Enabled = cfg.PlaySchedule.Enabled,
                Mode = cfg.PlaySchedule.Mode,
                TimeZoneId = cfg.PlaySchedule.TimeZoneId,
                MinJitterMinutes = cfg.PlaySchedule.MinJitterMinutes,
                MaxJitterMinutes = cfg.PlaySchedule.MaxJitterMinutes
            }
        };

        if (!string.IsNullOrWhiteSpace(req.Poe2ExePath))
            candidate.Poe2ExePath = req.Poe2ExePath.Trim();
        if (!string.IsNullOrWhiteSpace(req.Dpb2Dir))
            candidate.Dpb2Dir = req.Dpb2Dir.Trim();
        if (!string.IsNullOrWhiteSpace(req.Dpb2CliArguments))
            candidate.Dpb2CliArguments = req.Dpb2CliArguments.Trim();
        if (req.MarketAppExePath is not null)
            candidate.MarketAppExePath = req.MarketAppExePath.Trim();
        if (req.AutoLaunchMarketApp is bool autoMarket)
            candidate.AutoLaunchMarketApp = autoMarket;
        if (!string.IsNullOrWhiteSpace(req.McpEvalBaseUrl))
            candidate.McpEvalBaseUrl = req.McpEvalBaseUrl.Trim().TrimEnd('/');
        if (req.SupervisorPort is int supPort)
            candidate.SupervisorPort = supPort;
        if (req.PollIntervalSeconds is int poll)
            candidate.PollIntervalSeconds = poll;
        if (req.StuckThresholdSeconds is int stuck)
            candidate.StuckThresholdSeconds = stuck;
        if (req.TownIdleStallSeconds is int town)
            candidate.TownIdleStallSeconds = town;
        if (req.CombatStallSeconds is int combat)
            candidate.CombatStallSeconds = combat;
        if (req.MapDeviceStallSeconds is int mapDev)
            candidate.MapDeviceStallSeconds = mapDev;
        if (req.CursorStuckThresholdSeconds is int cursor)
            candidate.CursorStuckThresholdSeconds = cursor;
        if (req.LoopBreakerWindowMinutes is int window)
            candidate.LoopBreakerWindowMinutes = window;
        if (req.MaxCrashesInWindow is int crashes)
            candidate.MaxCrashesInWindow = crashes;
        if (req.MaxDeathsInWindow is int deaths)
            candidate.MaxDeathsInWindow = deaths;
        if (req.BackoffSeconds is { Length: > 0 } backoff)
            candidate.BackoffSeconds = backoff.ToArray();

        if (req.PlaySchedule is not null)
        {
            if (req.PlaySchedule.Enabled is bool enabled)
                candidate.PlaySchedule.Enabled = enabled;
            if (req.PlaySchedule.Mode is ScheduleOverrideMode mode)
                candidate.PlaySchedule.Mode = mode;
            if (!string.IsNullOrWhiteSpace(req.PlaySchedule.TimeZoneId))
                candidate.PlaySchedule.TimeZoneId = req.PlaySchedule.TimeZoneId.Trim();
            if (req.PlaySchedule.MinJitterMinutes is int minJ)
                candidate.PlaySchedule.MinJitterMinutes = Math.Clamp(minJ, 0, 120);
            if (req.PlaySchedule.MaxJitterMinutes is int maxJ)
                candidate.PlaySchedule.MaxJitterMinutes = Math.Clamp(maxJ, candidate.PlaySchedule.MinJitterMinutes, 180);
            else if (candidate.PlaySchedule.MaxJitterMinutes < candidate.PlaySchedule.MinJitterMinutes)
                candidate.PlaySchedule.MaxJitterMinutes = candidate.PlaySchedule.MinJitterMinutes;
        }

        if (!SupervisorConfigValidator.Validate(candidate, out var validationErrors))
        {
            return Results.BadRequest(new { errors = validationErrors });
        }

        cfg.Poe2ExePath = candidate.Poe2ExePath;
        cfg.Dpb2Dir = candidate.Dpb2Dir;
        cfg.Dpb2CliArguments = candidate.Dpb2CliArguments;
        cfg.MarketAppExePath = candidate.MarketAppExePath;
        cfg.AutoLaunchMarketApp = candidate.AutoLaunchMarketApp;
        cfg.McpEvalBaseUrl = candidate.McpEvalBaseUrl;
        cfg.SupervisorPort = candidate.SupervisorPort;
        cfg.PollIntervalSeconds = candidate.PollIntervalSeconds;
        cfg.StuckThresholdSeconds = candidate.StuckThresholdSeconds;
        cfg.TownIdleStallSeconds = candidate.TownIdleStallSeconds;
        cfg.CombatStallSeconds = candidate.CombatStallSeconds;
        cfg.MapDeviceStallSeconds = candidate.MapDeviceStallSeconds;
        cfg.CursorStuckThresholdSeconds = candidate.CursorStuckThresholdSeconds;
        cfg.LoopBreakerWindowMinutes = candidate.LoopBreakerWindowMinutes;
        cfg.MaxCrashesInWindow = candidate.MaxCrashesInWindow;
        cfg.MaxDeathsInWindow = candidate.MaxDeathsInWindow;
        cfg.BackoffSeconds = candidate.BackoffSeconds.ToArray();
        cfg.PlaySchedule.Enabled = candidate.PlaySchedule.Enabled;
        cfg.PlaySchedule.Mode = candidate.PlaySchedule.Mode;
        cfg.PlaySchedule.TimeZoneId = candidate.PlaySchedule.TimeZoneId;
        cfg.PlaySchedule.MinJitterMinutes = candidate.PlaySchedule.MinJitterMinutes;
        cfg.PlaySchedule.MaxJitterMinutes = candidate.PlaySchedule.MaxJitterMinutes;

        snapshotForPersist = candidate;
        sanitized = SanitizeConfig(cfg);
    }

    sup.ReloadConfig();

    bool persisted = false;
    try
    {
        JsonObject rootObj;
        if (File.Exists(activeConfigJsonPath))
        {
            rootObj = JsonNode.Parse(File.ReadAllText(activeConfigJsonPath)) as JsonObject ?? new JsonObject();
        }
        else
        {
            rootObj = new JsonObject();
        }

        rootObj["Supervisor"] = JsonSerializer.SerializeToNode(snapshotForPersist, configJsonOptions);
        string tmpPath = $"{activeConfigJsonPath}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(tmpPath, rootObj.ToJsonString(configJsonOptions));
        File.Move(tmpPath, activeConfigJsonPath, overwrite: true);
        persisted = true;
    }
    catch
    {
        persisted = false;
    }

    return Results.Ok(new { persisted, config = sanitized });
});

app.MapGet("/api/market-summary", async (IHttpClientFactory httpFactory, SupervisorHostedService sup, CancellationToken ct) =>
{
    static async Task<JsonNode?> FetchJsonAsync(HttpClient client, string url, CancellationToken token)
    {
        try
        {
            using var res = await client.GetAsync(url, token).ConfigureAwait(false);
            if (!res.IsSuccessStatusCode)
                return null;
            string body = await res.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            return JsonNode.Parse(body);
        }
        catch
        {
            return null;
        }
    }

    static double ReadDouble(JsonObject obj, params string[] keys)
    {
        foreach (var k in keys)
        {
            if (obj.TryGetPropertyValue(k, out var n) && n is JsonValue v)
            {
                if (v.TryGetValue<double>(out var d)) return d;
                if (v.TryGetValue<decimal>(out var m)) return (double)m;
                if (v.TryGetValue<int>(out var i)) return i;
            }
        }
        return 0.0;
    }

    static string ReadString(JsonObject obj, params string[] keys)
    {
        foreach (var k in keys)
        {
            if (obj.TryGetPropertyValue(k, out var n) && n is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s))
                return s;
        }
        return string.Empty;
    }

    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
    timeoutCts.CancelAfter(TimeSpan.FromMilliseconds(1200));

    var client = httpFactory.CreateClient("bridge");
    var baseUrl = sup.MarketBridgeBaseUrl;
    var ratiosTask = FetchJsonAsync(client, $"{baseUrl}/api/live-market-ratios", timeoutCts.Token);
    var ordersTask = FetchJsonAsync(client, $"{baseUrl}/api/arbitrage-orders", timeoutCts.Token);
    var ledgerTask = FetchJsonAsync(client, $"{baseUrl}/api/profit-ledger", timeoutCts.Token);
    await Task.WhenAll(ratiosTask, ordersTask, ledgerTask).ConfigureAwait(false);

    var ratiosNode = await ratiosTask;
    var ordersNode = await ordersTask;
    var ledgerNode = await ledgerTask;
    bool appRunning = Process.GetProcessesByName("ForbiddenRitesMarketApp").Length > 0;

    if (ratiosNode is null && ordersNode is null && ledgerNode is null)
    {
        return Results.Ok(new { available = false, appRunning });
    }

    var rawQuotes = ratiosNode?["quotes"] as JsonArray ?? ratiosNode as JsonArray ?? new JsonArray();
    var normalizedRatios = new List<object>();
    foreach (var qNode in rawQuotes)
    {
        if (qNode is not JsonObject q) continue;
        string want = ReadString(q, "wantCurrency", "WantCurrency");
        string have = ReadString(q, "haveCurrency", "HaveCurrency");
        string pair = ReadString(q, "pair", "Pair");
        if (string.IsNullOrWhiteSpace(pair))
            pair = !string.IsNullOrWhiteSpace(want) && !string.IsNullOrWhiteSpace(have) ? $"{want} / {have}" : "Unknown";
        double bid = ReadDouble(q, "bid", "Bid", "forwardBlockingWantPerHave", "ForwardBlockingWantPerHave");
        double ask = ReadDouble(q, "ask", "Ask", "reverseBlockingWantPerHave", "ReverseBlockingWantPerHave");
        double spreadPct = ReadDouble(q, "spreadPct", "SpreadPct", "liveSpreadPct", "LiveSpreadPct");
        normalizedRatios.Add(new { pair, bid, ask, spreadPct });
    }

    var rawOrders = ordersNode as JsonArray ?? new JsonArray();
    var normalizedOrders = new List<object>();
    foreach (var oNode in rawOrders)
    {
        if (oNode is not JsonObject o) continue;
        string want = ReadString(o, "wantCurrency", "WantCurrency");
        string have = ReadString(o, "haveCurrency", "HaveCurrency");
        string pair = ReadString(o, "pair", "Pair");
        if (string.IsNullOrWhiteSpace(pair))
            pair = !string.IsNullOrWhiteSpace(want) && !string.IsNullOrWhiteSpace(have) ? $"{have} -> {want}" : "Unknown";
        string side = ReadString(o, "side", "Side");
        if (string.IsNullOrWhiteSpace(side))
            side = "Arb";
        double amount = ReadDouble(o, "amount", "Amount", "wantQuantity", "WantQuantity", "haveQuantity", "HaveQuantity");
        double haveQty = ReadDouble(o, "haveQuantity", "HaveQuantity");
        double wantQty = ReadDouble(o, "wantQuantity", "WantQuantity");
        double price = ReadDouble(o, "price", "Price");
        if (price <= 0 && haveQty > 0 && wantQty > 0)
            price = haveQty / wantQty;
        double expectedProfitExVal = ReadDouble(o, "expectedProfitEx", "ExpectedProfitEx");
        normalizedOrders.Add(new { pair, side, amount, price, expectedProfitEx = expectedProfitExVal });
    }

    double realizedProfitEx = ledgerNode?["totalRealizedProfitEx"]?.GetValue<double>() ?? 0.0;
    double expectedProfitEx = ledgerNode?["totalExpectedProfitEx"]?.GetValue<double>() ?? 0.0;
    int tradeCount = ledgerNode?["entryCount"]?.GetValue<int>() ?? 0;

    return Results.Ok(new
    {
        available = true,
        appRunning,
        ratiosCount = normalizedRatios.Count,
        arbitrageCount = normalizedOrders.Count,
        realizedProfitEx,
        expectedProfitEx,
        tradeCount,
        ratios = normalizedRatios,
        orders = normalizedOrders
    });
});

app.MapGet("/api/multiabf", async (IHttpClientFactory httpFactory, CancellationToken ct) =>
{
    try
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string tokenPath = Path.Combine(localAppData, "MultiABF", "data", "api.token");
        if (!File.Exists(tokenPath))
            return Results.Ok(new { available = false, reason = "api.token not found" });

        string token = (await File.ReadAllTextAsync(tokenPath, ct).ConfigureAwait(false)).Trim();
        if (string.IsNullOrWhiteSpace(token))
            return Results.Ok(new { available = false, reason = "empty token" });

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromMilliseconds(1200));
        var client = httpFactory.CreateClient("bridge");

        async Task<JsonNode?> FetchMultiAbfAsync(string path)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:17841{path}");
                req.Headers.TryAddWithoutValidation("X-MultiClient-Token", token);
                using var resp = await client.SendAsync(req, timeoutCts.Token).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) return null;
                var body = await resp.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
                return JsonNode.Parse(body);
            }
            catch
            {
                return null;
            }
        }

        var metricsTask = FetchMultiAbfAsync("/api/v1/metrics/current");
        var instancesTask = FetchMultiAbfAsync("/api/v1/instances");
        await Task.WhenAll(metricsTask, instancesTask).ConfigureAwait(false);
        var metrics = await metricsTask;
        var instances = await instancesTask;
        if (metrics is null && instances is null)
            return Results.Ok(new { available = false });

        return Results.Ok(new { available = true, metrics, instances });
    }
    catch
    {
        return Results.Ok(new { available = false });
    }
});

static void EnsureProcessRunning(string processName, string exePath)
{
    try
    {
        if (Process.GetProcessesByName(processName).Length > 0 || !File.Exists(exePath))
            return;
        Process.Start(new ProcessStartInfo(exePath)
        {
            WorkingDirectory = Path.GetDirectoryName(exePath) ?? string.Empty,
            UseShellExecute = true
        });
    }
    catch
    {
    }
}

TrayIconHost? tray = null;
try
{
    if (!isSmokeCheck)
    {
        EnsureProcessRunning("pob-redux", Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PoB Redux", "pob-redux.exe"));
        if (config.AutoLaunchMarketApp && !string.IsNullOrWhiteSpace(config.MarketAppExePath))
        {
            EnsureProcessRunning(
                Path.GetFileNameWithoutExtension(config.MarketAppExePath),
                config.MarketAppExePath);
        }

        tray = new TrayIconHost(app.Services.GetRequiredService<SupervisorHostedService>(), app.Lifetime, config.SupervisorPort);
        tray.Start();
    }

    app.Run();
}
finally
{
    tray?.Dispose();
    singleInstanceMutex?.Dispose();
}

public sealed record ScheduleOverrideRequest(ScheduleOverrideMode Mode);

public sealed record PlayScheduleUpdateRequest(
    bool? Enabled,
    ScheduleOverrideMode? Mode,
    string? TimeZoneId,
    int? MinJitterMinutes,
    int? MaxJitterMinutes);

public sealed record SupervisorConfigUpdateRequest(
    string? Poe2ExePath,
    string? Dpb2Dir,
    string? Dpb2CliArguments,
    string? MarketAppExePath,
    bool? AutoLaunchMarketApp,
    string? McpEvalBaseUrl,
    int? SupervisorPort,
    int? PollIntervalSeconds,
    int? StuckThresholdSeconds,
    int? TownIdleStallSeconds,
    int? CombatStallSeconds,
    int? MapDeviceStallSeconds,
    int? CursorStuckThresholdSeconds,
    int? LoopBreakerWindowMinutes,
    int? MaxCrashesInWindow,
    int? MaxDeathsInWindow,
    int[]? BackoffSeconds,
    PlayScheduleUpdateRequest? PlaySchedule);
