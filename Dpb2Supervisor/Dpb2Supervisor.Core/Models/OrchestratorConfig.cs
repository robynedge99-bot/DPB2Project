namespace Dpb2Supervisor.Core.Models;

/// <summary>
/// Unified multi-client orchestrator configuration evolving the single-slot <see cref="SupervisorConfig"/>.
/// </summary>
public sealed class OrchestratorConfig
{
    public int SupervisorPort { get; set; } = 5150;
    public int PobReduxMcpPort { get; set; } = 7315;
    public int MarketAppProxyPort { get; set; } = 17890;

    /// <summary>
    /// Master shared DPB2 installation directory used as the read-only/junction source for per-slot workspaces.
    /// </summary>
    public string MasterDpb2Dir { get; set; } = Path.Combine(AppContext.BaseDirectory, "DPB2_Live");

    /// <summary>
    /// Root directory under which isolated per-slot workspaces are created.
    /// </summary>
    public string SlotsRootDir { get; set; } = Path.Combine(AppContext.BaseDirectory, "slots");

    public string ReportsDir { get; set; } = Path.Combine(AppContext.BaseDirectory, "reports", "supervisor");

    public string MarketAppExePath { get; set; } = string.Empty;
    public bool AutoLaunchMarketApp { get; set; } = false;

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

    /// <summary>
    /// Maximum number of PoE2 client launches permitted concurrently (prevents GGPK / shader compile storms).
    /// </summary>
    public int MaxConcurrentLaunches { get; set; } = 1;

    /// <summary>
    /// Minimum delay between consecutive slot launches in seconds.
    /// </summary>
    public int LaunchStaggerSeconds { get; set; } = 25;

    public PlayScheduleConfig PlaySchedule { get; set; } = new();

    public List<SlotConfig> Slots { get; set; } = new();

    /// <summary>
    /// Converts a legacy single-slot <see cref="SupervisorConfig"/> into an equivalent single-slot <see cref="OrchestratorConfig"/>.
    /// </summary>
    public static OrchestratorConfig FromLegacy(SupervisorConfig legacy, string? slotsRootDir = null)
    {
        ArgumentNullException.ThrowIfNull(legacy);

        int mcpPort = TryExtractPort(legacy.McpEvalBaseUrl, fallback: 5100);
        int marketBridgePort = TryExtractPort(legacy.MarketBridgeBaseUrl, fallback: 17889);
        string resolvedSlotsRoot = string.IsNullOrWhiteSpace(slotsRootDir)
            ? Path.Combine(AppContext.BaseDirectory, "slots")
            : slotsRootDir;

        var config = new OrchestratorConfig
        {
            SupervisorPort = legacy.SupervisorPort,
            MasterDpb2Dir = legacy.Dpb2Dir,
            SlotsRootDir = resolvedSlotsRoot,
            ReportsDir = legacy.ReportsDir,
            MarketAppExePath = legacy.MarketAppExePath,
            AutoLaunchMarketApp = legacy.AutoLaunchMarketApp,
            PollIntervalSeconds = legacy.PollIntervalSeconds,
            StuckThresholdSeconds = legacy.StuckThresholdSeconds,
            TownIdleStallSeconds = legacy.TownIdleStallSeconds,
            CombatStallSeconds = legacy.CombatStallSeconds,
            MapDeviceStallSeconds = legacy.MapDeviceStallSeconds,
            CursorStuckThresholdSeconds = legacy.CursorStuckThresholdSeconds,
            LoopBreakerWindowMinutes = legacy.LoopBreakerWindowMinutes,
            MaxCrashesInWindow = legacy.MaxCrashesInWindow,
            MaxDeathsInWindow = legacy.MaxDeathsInWindow,
            BackoffSeconds = legacy.BackoffSeconds is { Length: > 0 }
                ? (int[])legacy.BackoffSeconds.Clone()
                : new[] { 10, 30, 60, 300 },
            PlaySchedule = legacy.PlaySchedule ?? new PlayScheduleConfig()
        };

        config.Slots.Add(new SlotConfig
        {
            SlotId = "slot-1",
            DisplayName = "Leader (Legacy)",
            Enabled = true,
            Role = SlotRole.Leader,
            IsolationMode = SlotIsolationMode.LocalDirectJobObject,
            BotOperatingMode = 0,
            Poe2ExePath = legacy.Poe2ExePath,
            Poe2ProcessName = legacy.Poe2ProcessName,
            SlotWorkspaceDir = Path.Combine(resolvedSlotsRoot, "slot-1"),
            Dpb2ExeName = legacy.Dpb2ExeName,
            Dpb2CliArguments = legacy.Dpb2CliArguments,
            Poe2ToDpb2AttachDelaySeconds = legacy.Poe2ToDpb2AttachDelaySeconds,
            McpEvalPort = mcpPort,
            MarketBridgePort = marketBridgePort,
            IniPreset = "Leader720p"
        });

        return config;
    }

    private static int TryExtractPort(string? url, int fallback)
    {
        if (!string.IsNullOrWhiteSpace(url) &&
            Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) &&
            uri.Port is >= 1 and <= 65535)
        {
            return uri.Port;
        }

        return fallback;
    }
}
