namespace Dpb2Supervisor.Core.Models;

/// <summary>
/// Operational role of a managed PoE2/DPB2 slot inside the unified orchestrator.
/// </summary>
public enum SlotRole
{
    Leader = 0,
    Follower = 1,
    TradeMule = 2
}

/// <summary>
/// Isolation backend strategy assigned to a slot.
/// </summary>
public enum SlotIsolationMode
{
    LocalDirectJobObject = 0,
    ExternalDirectAdapter = 1
}

/// <summary>
/// Per-slot configuration for a single PoE2 client + DreamPoeBot2 instance.
/// </summary>
public sealed class SlotConfig
{
    public string SlotId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
    public SlotRole Role { get; set; } = SlotRole.Leader;
    public SlotIsolationMode IsolationMode { get; set; } = SlotIsolationMode.LocalDirectJobObject;

    /// <summary>
    /// BotOperatingMode enum value wired into ForbiddenRitesBot.json (0 = SoloCampaignAndMaps, 1 = HideoutTradeOnly, 2 = PartyFollowLeader).
    /// </summary>
    public int BotOperatingMode { get; set; } = 0;

    /// <summary>
    /// Character name of the party leader when Role is Follower.
    /// </summary>
    public string PartyLeaderCharacterName { get; set; } = string.Empty;

    /// <summary>
    /// Optional non-secret account label or email identifier for this slot.
    /// </summary>
    public string AccountLabel { get; set; } = string.Empty;

    /// <summary>
    /// Target character name to select when an account has multiple characters.
    /// </summary>
    public string CharacterName { get; set; } = string.Empty;

    public string Poe2ExePath { get; set; } = @"C:\Program Files (x86)\Grinding Gear Games\Path of Exile 2\PathOfExile.exe";
    public string Poe2ProcessName { get; set; } = "PathOfExile";
    public string Poe2LaunchArguments { get; set; } = string.Empty;

    /// <summary>
    /// Isolated per-slot directory holding redirected Documents, Settings, Logs, and junctioned DPB2 runtime.
    /// </summary>
    public string SlotWorkspaceDir { get; set; } = string.Empty;

    public string Dpb2ExeName { get; set; } = "DreamPoeBot.exe";
    public string Dpb2CliArguments { get; set; } = "--autostart --bot:ForbiddenRitesBot --routine:ForbiddenRitesRoutine --mover:ForbiddenRitesMover";
    public int Poe2ToDpb2AttachDelaySeconds { get; set; } = 25;

    public int McpEvalPort { get; set; } = 5100;
    public int MarketBridgePort { get; set; } = 17889;

    public string McpEvalBaseUrl => $"http://127.0.0.1:{McpEvalPort}";
    public string MarketBridgeBaseUrl => MarketBridgePort > 0 ? $"http://127.0.0.1:{MarketBridgePort}" : string.Empty;

    /// <summary>
    /// Optional bitmask for logical processor affinity (0 = inherit / unrestricted).
    /// On i9-13900K (8P+16E), P-cores map to bits 0..15 (0x0000FFFF) and E-cores to bits 16..31 (0xFFFF0000).
    /// </summary>
    public ulong CpuAffinityMask { get; set; } = 0;

    /// <summary>
    /// Whether to apply Windows EcoQoS (PowerThrottling) to this slot when unfocused/background.
    /// </summary>
    public bool EnableEcoQoS { get; set; } = false;

    /// <summary>
    /// Optional cap on memory working-set / process job limits in MiB (0 = unlimited).
    /// </summary>
    public long JobMemoryLimitMiB { get; set; } = 0;

    /// <summary>
    /// Logical INI preset key (e.g. Leader720p, Follower450p, TradeMule450p).
    /// </summary>
    public string IniPreset { get; set; } = "Leader720p";

    /// <summary>
    /// Optional per-slot proxy endpoint URI (e.g. socks5://host:port). Empty = direct host WAN.
    /// </summary>
    public string ProxyUrl { get; set; } = string.Empty;

    /// <summary>
    /// Per-slot phase offset in minutes around the shared PlaySchedule boundaries.
    /// </summary>
    public int PlayScheduleOffsetMinutes { get; set; } = 0;

    public string GetDpb2Dir() =>
        string.IsNullOrWhiteSpace(SlotWorkspaceDir)
            ? string.Empty
            : Path.Combine(SlotWorkspaceDir, "dpb");

    public string GetDpb2ExePath()
    {
        string dpbDir = GetDpb2Dir();
        return string.IsNullOrWhiteSpace(dpbDir) || string.IsNullOrWhiteSpace(Dpb2ExeName)
            ? string.Empty
            : Path.Combine(dpbDir, Dpb2ExeName);
    }

    public string GetRedirectedDocumentsDir() =>
        string.IsNullOrWhiteSpace(SlotWorkspaceDir)
            ? string.Empty
            : Path.Combine(SlotWorkspaceDir, "Documents", "My Games", "Path of Exile 2");

    public string GetConfigIniPath()
    {
        string docs = GetRedirectedDocumentsDir();
        return string.IsNullOrWhiteSpace(docs)
            ? string.Empty
            : Path.Combine(docs, "poe2_production_Config.ini");
    }
}
