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

Mutex? singleInstanceMutex = null;
if (!isSmokeCheck)
{
    singleInstanceMutex = new Mutex(true, @"Global\Dpb2Supervisor.App.SingleInstance", out bool createdNew);
    if (!createdNew)
    {
        singleInstanceMutex.Dispose();
        try
        {
            Process.Start(new ProcessStartInfo("http://localhost:5150") { UseShellExecute = true });
        }
        catch
        {
        }
        return;
    }
}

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
        singleInstanceMutex?.Dispose();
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
    singleInstanceMutex?.Dispose();
    Environment.ExitCode = 1;
    return;
}

builder.WebHost.UseUrls($"http://localhost:{config.SupervisorPort}");

builder.Services.ConfigureHttpJsonOptions(opts =>
{
    opts.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

builder.Services.AddSingleton(config);
builder.Services.AddSingleton<IProcessRunner, WindowsProcessRunner>();
builder.Services.AddHttpClient<IMcpEvalClient, HttpMcpEvalClient>();
builder.Services.AddSingleton<ProcessLifecycleManager>();
builder.Services.AddSingleton<SupervisorHostedService>();
if (!isSmokeCheck)
{
    builder.Services.AddHostedService(sp => sp.GetRequiredService<SupervisorHostedService>());
}
builder.Services.AddSignalR()
    .AddJsonProtocol(opts =>
    {
        opts.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapHub<TelemetryHub>("/hub/telemetry");

app.MapGet("/api/status", (SupervisorHostedService sup) => Results.Ok(sup.GetStatus()));
app.MapGet("/api/incidents", (SupervisorHostedService sup) => Results.Ok(sup.GetIncidents()));
app.MapPost("/api/incidents/clear", (string? category, SupervisorHostedService sup) =>
{
    sup.ClearIncidents(category);
    return Results.Ok(new { cleared = category ?? "all" });
});
app.MapDelete("/api/incidents/{id}", (string id, SupervisorHostedService sup) =>
    sup.DismissIncident(id) ? Results.Ok() : Results.NotFound());
app.MapGet("/api/logs/tail", (SupervisorHostedService sup) => Results.Ok(sup.GetRecentLogs()));
app.MapGet("/api/incidents/{id}/prompt", (string id, SupervisorHostedService sup) =>
{
    var prompt = sup.GetAntigravityPrompt(id);
    return prompt is null ? Results.NotFound() : Results.Text(prompt, "text/markdown");
});
app.MapPost("/api/control/{action}", async (string action, SupervisorHostedService sup, CancellationToken ct) =>
{
    var message = await sup.ExecuteControlAsync(action, ct);
    return Results.Ok(new { action, message });
});
app.MapPost("/api/session/reset", async (SupervisorHostedService sup, CancellationToken ct) =>
{
    await sup.ResetSessionAsync(ct);
    return Results.Ok(new { message = "Session tracker reset." });
});
var learnerHttp = new HttpClient { Timeout = TimeSpan.FromMilliseconds(1500) };
app.MapGet("/api/learner", async (CancellationToken ct) =>
{
    try
    {
        var json = await learnerHttp.GetStringAsync("http://127.0.0.1:17889/api/learner-stats", ct);
        return Results.Content(json, "application/json");
    }
    catch
    {
        return Results.Ok(new { available = false });
    }
});

var radarHttp = new HttpClient { Timeout = TimeSpan.FromMilliseconds(1500) };
app.MapGet("/api/radar/static", async (CancellationToken ct) =>
{
    try
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromMilliseconds(1500));
        var json = await radarHttp.GetStringAsync("http://127.0.0.1:17889/radar/static", timeoutCts.Token).ConfigureAwait(false);
        return Results.Content(json, "application/json");
    }
    catch
    {
        return Results.Ok(new { available = false, inGame = false });
    }
});
app.MapGet("/api/radar/live", async (CancellationToken ct) =>
{
    try
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromMilliseconds(1500));
        var json = await radarHttp.GetStringAsync("http://127.0.0.1:17889/radar/live", timeoutCts.Token).ConfigureAwait(false);
        return Results.Content(json, "application/json");
    }
    catch
    {
        return Results.Ok(new { available = false, inGame = false });
    }
});

app.MapGet("/api/schedule", (SupervisorHostedService sup) => Results.Ok(sup.GetScheduleStatus()));
app.MapPost("/api/schedule/override", async (ScheduleOverrideRequest req, SupervisorHostedService sup, CancellationToken ct) =>
{
    var status = await sup.SetScheduleOverrideAsync(req.Mode, ct);
    return Results.Ok(status);
});
app.MapPost("/api/schedule/reroll", async (SupervisorHostedService sup, CancellationToken ct) =>
{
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
    cfg.Poe2ProcessName,
    cfg.Dpb2ExeName,
    cfg.Dpb2CliArguments,
    cfg.MarketAppExePath,
    cfg.McpEvalBaseUrl,
    cfg.SupervisorPort,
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

app.MapPost("/api/config", (SupervisorConfigUpdateRequest req, SupervisorConfig cfg) =>
{
    object sanitized;
    lock (configLock)
    {
        if (!string.IsNullOrWhiteSpace(req.Dpb2CliArguments))
            cfg.Dpb2CliArguments = req.Dpb2CliArguments.Trim();
        if (req.MarketAppExePath is not null)
            cfg.MarketAppExePath = req.MarketAppExePath.Trim();
        if (!string.IsNullOrWhiteSpace(req.McpEvalBaseUrl) && Uri.TryCreate(req.McpEvalBaseUrl.Trim(), UriKind.Absolute, out _))
            cfg.McpEvalBaseUrl = req.McpEvalBaseUrl.Trim().TrimEnd('/');
        if (req.PollIntervalSeconds is int poll)
            cfg.PollIntervalSeconds = Math.Clamp(poll, 1, 60);
        if (req.StuckThresholdSeconds is int stuck)
            cfg.StuckThresholdSeconds = Math.Clamp(stuck, 5, 600);
        if (req.TownIdleStallSeconds is int town)
            cfg.TownIdleStallSeconds = Math.Clamp(town, 5, 600);
        if (req.CombatStallSeconds is int combat)
            cfg.CombatStallSeconds = Math.Clamp(combat, 5, 600);
        if (req.MapDeviceStallSeconds is int mapDev)
            cfg.MapDeviceStallSeconds = Math.Clamp(mapDev, 5, 600);
        if (req.CursorStuckThresholdSeconds is int cursor)
            cfg.CursorStuckThresholdSeconds = Math.Clamp(cursor, 2, 120);
        if (req.LoopBreakerWindowMinutes is int window)
            cfg.LoopBreakerWindowMinutes = Math.Clamp(window, 1, 180);
        if (req.MaxCrashesInWindow is int crashes)
            cfg.MaxCrashesInWindow = Math.Clamp(crashes, 1, 50);
        if (req.MaxDeathsInWindow is int deaths)
            cfg.MaxDeathsInWindow = Math.Clamp(deaths, 1, 100);
        if (req.BackoffSeconds is { Length: > 0 } backoff)
            cfg.BackoffSeconds = backoff.Select(v => Math.Clamp(v, 1, 3600)).ToArray();

        if (req.PlaySchedule is not null)
        {
            if (req.PlaySchedule.Enabled is bool enabled)
                cfg.PlaySchedule.Enabled = enabled;
            if (req.PlaySchedule.Mode is ScheduleOverrideMode mode)
                cfg.PlaySchedule.Mode = mode;
            if (!string.IsNullOrWhiteSpace(req.PlaySchedule.TimeZoneId))
                cfg.PlaySchedule.TimeZoneId = req.PlaySchedule.TimeZoneId.Trim();
            if (req.PlaySchedule.MinJitterMinutes is int minJ)
                cfg.PlaySchedule.MinJitterMinutes = Math.Clamp(minJ, 0, 120);
            if (req.PlaySchedule.MaxJitterMinutes is int maxJ)
                cfg.PlaySchedule.MaxJitterMinutes = Math.Clamp(maxJ, cfg.PlaySchedule.MinJitterMinutes, 180);
            else if (cfg.PlaySchedule.MaxJitterMinutes < cfg.PlaySchedule.MinJitterMinutes)
                cfg.PlaySchedule.MaxJitterMinutes = cfg.PlaySchedule.MinJitterMinutes;
        }

        sanitized = SanitizeConfig(cfg);
    }

    bool persisted = false;
    string appSettingsPath = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
    try
    {
        JsonObject rootObj;
        if (File.Exists(appSettingsPath))
        {
            rootObj = JsonNode.Parse(File.ReadAllText(appSettingsPath)) as JsonObject ?? new JsonObject();
        }
        else
        {
            rootObj = new JsonObject();
        }

        rootObj["Supervisor"] = JsonSerializer.SerializeToNode(cfg, configJsonOptions);
        File.WriteAllText(appSettingsPath, rootObj.ToJsonString(configJsonOptions));
        persisted = true;
    }
    catch
    {
        persisted = false;
    }

    return Results.Ok(new { persisted, config = sanitized });
});

var marketHttp = new HttpClient { Timeout = TimeSpan.FromMilliseconds(1200) };
app.MapGet("/api/market-summary", async (CancellationToken ct) =>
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

    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
    timeoutCts.CancelAfter(TimeSpan.FromMilliseconds(1200));

    var ratiosTask = FetchJsonAsync(marketHttp, "http://127.0.0.1:17889/api/live-market-ratios", timeoutCts.Token);
    var ordersTask = FetchJsonAsync(marketHttp, "http://127.0.0.1:17889/api/arbitrage-orders", timeoutCts.Token);
    var ledgerTask = FetchJsonAsync(marketHttp, "http://127.0.0.1:17889/api/profit-ledger", timeoutCts.Token);
    await Task.WhenAll(ratiosTask, ordersTask, ledgerTask).ConfigureAwait(false);

    var ratiosNode = await ratiosTask;
    var ordersNode = await ordersTask;
    var ledgerNode = await ledgerTask;
    bool appRunning = Process.GetProcessesByName("ForbiddenRitesMarketApp").Length > 0;

    if (ratiosNode is null && ordersNode is null && ledgerNode is null)
    {
        return Results.Ok(new { available = false, appRunning });
    }

    var quotesNode = ratiosNode?["quotes"] ?? (ratiosNode is JsonArray ? ratiosNode : new JsonArray());
    var ordersArr = ordersNode is JsonArray ? ordersNode : new JsonArray();
    double realizedProfitEx = ledgerNode?["totalRealizedProfitEx"]?.GetValue<double>() ?? 0.0;
    double expectedProfitEx = ledgerNode?["totalExpectedProfitEx"]?.GetValue<double>() ?? 0.0;
    int tradeCount = ledgerNode?["entryCount"]?.GetValue<int>() ?? 0;

    return Results.Ok(new
    {
        available = true,
        appRunning,
        realizedProfitEx,
        expectedProfitEx,
        tradeCount,
        ratios = quotesNode,
        orders = ordersArr
    });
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
        // Disabled auto-launch of ForbiddenRitesMarketApp to preserve GGG /api/trade2 3-hour search quota:
        // EnsureProcessRunning("ForbiddenRitesMarketApp", Path.GetFullPath(Path.Combine(
        //     config.Dpb2Dir, "..", "ForbiddenRitesMarketApp", "bin", "Release", "net10.0-windows", "ForbiddenRitesMarketApp.exe")));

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
    string? Dpb2CliArguments,
    string? MarketAppExePath,
    string? McpEvalBaseUrl,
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
