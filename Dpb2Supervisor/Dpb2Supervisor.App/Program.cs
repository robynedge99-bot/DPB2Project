using System.Diagnostics;
using System.Text.Json.Serialization;
using System.Threading;
using Dpb2Supervisor.App.Services;
using Dpb2Supervisor.App.Tray;
using Dpb2Supervisor.Core.Lifecycle;
using Dpb2Supervisor.Core.Models;

using var singleInstanceMutex = new Mutex(true, @"Global\Dpb2Supervisor.App.SingleInstance", out bool createdNew);
if (!createdNew)
{
    try
    {
        Process.Start(new ProcessStartInfo("http://localhost:5150") { UseShellExecute = true });
    }
    catch
    {
    }
    return;
}

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory
});

var config = builder.Configuration.GetSection("Supervisor").Get<SupervisorConfig>() ?? new SupervisorConfig();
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
builder.Services.AddHostedService(sp => sp.GetRequiredService<SupervisorHostedService>());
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

EnsureProcessRunning("pob-redux", Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
    "PoB Redux", "pob-redux.exe"));
// Disabled auto-launch of ForbiddenRitesMarketApp to preserve GGG /api/trade2 3-hour search quota:
// EnsureProcessRunning("ForbiddenRitesMarketApp", Path.GetFullPath(Path.Combine(
//     config.Dpb2Dir, "..", "ForbiddenRitesMarketApp", "bin", "Release", "net10.0-windows", "ForbiddenRitesMarketApp.exe")));

var tray = new TrayIconHost(app.Services.GetRequiredService<SupervisorHostedService>(), config.SupervisorPort);
tray.Start();

app.Run();
tray.Dispose();

public sealed record ScheduleOverrideRequest(ScheduleOverrideMode Mode);
