namespace Dpb2Supervisor.Core.Models;

/// <summary>
/// Configuration for the DPB2 Autonomous Supervisor.
/// </summary>
public sealed class SupervisorConfig
{
    public string Poe2ExePath { get; set; } = @"C:\Program Files (x86)\Grinding Gear Games\Path of Exile 2\PathOfExile.exe";
    public string Poe2ProcessName { get; set; } = "PathOfExile";
    public string Dpb2Dir { get; set; } = Path.Combine(AppContext.BaseDirectory, "DPB2_Live");
    public string Dpb2ExeName { get; set; } = "DreamPoeBot.exe";
    public string Dpb2CliArguments { get; set; } = "--autostart --bot:ForbiddenRitesBot --routine:ForbiddenRitesRoutine --mover:ForbiddenRitesMover";
    public int Poe2ToDpb2AttachDelaySeconds { get; set; } = 25;
    public string MarketAppExePath { get; set; } = string.Empty;
    public bool AutoLaunchMarketApp { get; set; } = false;
    public string McpEvalBaseUrl { get; set; } = "http://localhost:5100";
    public string MarketBridgeBaseUrl { get; set; } = "http://127.0.0.1:17889";
    public int SupervisorPort { get; set; } = 5150;
    public string ReportsDir { get; set; } = Path.Combine(AppContext.BaseDirectory, "reports", "supervisor");
    public int PollIntervalSeconds { get; set; } = 2;
    public int StuckThresholdSeconds { get; set; } = 40;
    public int TownIdleStallSeconds { get; set; } = 60;
    public int CombatStallSeconds { get; set; } = 90;
    public int MapDeviceStallSeconds { get; set; } = 25;
    public int CursorStuckThresholdSeconds { get; set; } = 8;
    public int LoopBreakerWindowMinutes { get; set; } = 10;
    public int MaxCrashesInWindow { get; set; } = 3;
    public int MaxDeathsInWindow { get; set; } = 5;
    public int[] BackoffSeconds { get; set; } = new[] { 10, 30, 60, 300 };
    public PlayScheduleConfig PlaySchedule { get; set; } = new();
}
