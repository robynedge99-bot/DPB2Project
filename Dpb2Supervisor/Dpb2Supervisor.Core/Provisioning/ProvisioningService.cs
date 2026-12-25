using System.Security.Cryptography;
using Dpb2Supervisor.Core.Isolation;
using Dpb2Supervisor.Core.Models;

namespace Dpb2Supervisor.Core.Provisioning;

/// <summary>
/// One-click multi-client provisioning service: creates/clones slots, allocates non-overlapping ports,
/// provisions isolated workspaces, renders single-source INI/GlobalSettings templates, and performs SHA-256 verified artifact sync.
/// </summary>
public sealed class ProvisioningService
{
    private readonly PortAllocator _portAllocator;
    private readonly SlotWorkspaceManager _workspaceManager;

    public ProvisioningService(
        PortAllocator? portAllocator = null,
        SlotWorkspaceManager? workspaceManager = null)
    {
        _portAllocator = portAllocator ?? new PortAllocator();
        _workspaceManager = workspaceManager ?? new SlotWorkspaceManager();
    }

    public IReadOnlyList<SlotConfig> ProvisionTeam(
        OrchestratorConfig config,
        int followerCount = 5,
        bool includeTradeMule = true,
        string? defaultPoe2ExePath = null,
        bool createJunctions = true)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (followerCount < 0)
            throw new ArgumentOutOfRangeException(nameof(followerCount), "Follower count must be >= 0.");

        var created = new List<SlotConfig>();
        var usedPorts = CollectUsedPorts(config);
        string poeExe = string.IsNullOrWhiteSpace(defaultPoe2ExePath)
            ? @"C:\Program Files (x86)\Grinding Gear Games\Path of Exile 2 - poe2_production\PathOfExile.exe"
            : defaultPoe2ExePath;

        // Leader (i9-13900K P-cores: logical processors 0..15)
        if (!config.Slots.Any(s => s.Role == SlotRole.Leader))
        {
            var leader = BuildSlot(config, usedPorts, "slot-1", "Leader", SlotRole.Leader, poeExe, 0x0000FFFFUL, enableEcoQoS: false, "Leader720p", 0);
            config.Slots.Add(leader);
            InitializeSlotOnDisk(config, leader, createJunctions);
            created.Add(leader);
        }

        // Followers (i9-13900K E-cores: logical processors 16..31)
        ulong[] eCoreMasks = { 0x000F0000UL, 0x00F00000UL, 0x0F000000UL, 0xF0000000UL, 0xFFFF0000UL };
        int existingFollowers = config.Slots.Count(s => s.Role == SlotRole.Follower);
        for (int i = existingFollowers; i < followerCount; i++)
        {
            int slotIndex = i + 2;
            string slotId = $"slot-{slotIndex}";
            ulong mask = eCoreMasks[i % eCoreMasks.Length];
            var follower = BuildSlot(
                config,
                usedPorts,
                slotId,
                $"Follower {i + 1}",
                SlotRole.Follower,
                poeExe,
                mask,
                enableEcoQoS: true,
                "Follower450p",
                playScheduleOffsetMinutes: (i + 1) * 3);
            config.Slots.Add(follower);
            InitializeSlotOnDisk(config, follower, createJunctions);
            created.Add(follower);
        }

        // TradeMule (Hideout trader, pinned to upper E-cores)
        if (includeTradeMule && !config.Slots.Any(s => s.Role == SlotRole.TradeMule))
        {
            var mule = BuildSlot(
                config,
                usedPorts,
                "trademule",
                "TradeMule",
                SlotRole.TradeMule,
                poeExe,
                0xF0000000UL,
                enableEcoQoS: true,
                "TradeMule450p",
                playScheduleOffsetMinutes: 7);
            config.Slots.Add(mule);
            InitializeSlotOnDisk(config, mule, createJunctions);
            created.Add(mule);
        }

        return created;
    }

    public SlotConfig CloneSlot(
        OrchestratorConfig config,
        string sourceSlotId,
        string newSlotId,
        string? newDisplayName = null,
        bool createJunctions = true)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (string.IsNullOrWhiteSpace(newSlotId))
            throw new ArgumentException("newSlotId must not be empty.", nameof(newSlotId));
        if (config.Slots.Any(s => string.Equals(s.SlotId, newSlotId, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"Slot '{newSlotId}' already exists.");

        var source = config.Slots.FirstOrDefault(s => string.Equals(s.SlotId, sourceSlotId, StringComparison.OrdinalIgnoreCase))
            ?? throw new KeyNotFoundException($"Source slot '{sourceSlotId}' not found.");

        var usedPorts = CollectUsedPorts(config);
        var (mcpPort, bridgePort) = _portAllocator.AllocateForSlot(source.Role, usedPorts);

        var cloned = new SlotConfig
        {
            SlotId = newSlotId.Trim(),
            DisplayName = string.IsNullOrWhiteSpace(newDisplayName) ? $"{source.DisplayName} (Clone)" : newDisplayName.Trim(),
            Enabled = source.Enabled,
            Role = source.Role,
            IsolationMode = source.IsolationMode,
            BotOperatingMode = source.BotOperatingMode,
            PartyLeaderCharacterName = source.PartyLeaderCharacterName,
            Poe2ExePath = source.Poe2ExePath,
            Poe2ProcessName = source.Poe2ProcessName,
            Poe2LaunchArguments = source.Poe2LaunchArguments,
            SlotWorkspaceDir = Path.Combine(config.SlotsRootDir, newSlotId.Trim()),
            Dpb2ExeName = source.Dpb2ExeName,
            Dpb2CliArguments = source.Dpb2CliArguments,
            Poe2ToDpb2AttachDelaySeconds = source.Poe2ToDpb2AttachDelaySeconds,
            McpEvalPort = mcpPort,
            MarketBridgePort = bridgePort,
            CpuAffinityMask = source.CpuAffinityMask,
            EnableEcoQoS = source.EnableEcoQoS,
            JobMemoryLimitMiB = source.JobMemoryLimitMiB,
            IniPreset = source.IniPreset,
            ProxyUrl = source.ProxyUrl,
            PlayScheduleOffsetMinutes = source.PlayScheduleOffsetMinutes
        };

        config.Slots.Add(cloned);
        InitializeSlotOnDisk(config, cloned, createJunctions);
        return cloned;
    }

    public ArtifactSyncReport SyncArtifactsToSlot(
        SlotConfig slot,
        string sourcePluginsDir,
        string? sourceItemFiltersDir = null)
    {
        ArgumentNullException.ThrowIfNull(slot);
        int copied = 0;
        int skippedUnchanged = 0;

        string targetPluginsDir = Path.Combine(slot.GetDpb2Dir(), "Plugins");
        if (!string.IsNullOrWhiteSpace(sourcePluginsDir) && Directory.Exists(sourcePluginsDir))
        {
            var (c, s) = SyncDirectorySha256(sourcePluginsDir, targetPluginsDir, excludeExtensions: new[] { ".pdb" }, excludeDirNames: new[] { "Settings" });
            copied += c;
            skippedUnchanged += s;
        }

        if (!string.IsNullOrWhiteSpace(sourceItemFiltersDir) && Directory.Exists(sourceItemFiltersDir))
        {
            string targetFiltersDir = slot.GetRedirectedDocumentsDir();
            var (c, s) = SyncDirectorySha256(sourceItemFiltersDir, targetFiltersDir, includeExtensions: new[] { ".filter" });
            copied += c;
            skippedUnchanged += s;
        }

        return new ArtifactSyncReport(slot.SlotId, copied, skippedUnchanged);
    }

    public IReadOnlyList<ArtifactSyncReport> SyncArtifactsToAllSlots(
        OrchestratorConfig config,
        string sourcePluginsDir,
        string? sourceItemFiltersDir = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        var reports = new List<ArtifactSyncReport>();
        foreach (var slot in config.Slots.Where(s => s.Enabled))
        {
            reports.Add(SyncArtifactsToSlot(slot, sourcePluginsDir, sourceItemFiltersDir));
        }
        return reports;
    }

    public void InitializeSlotOnDisk(OrchestratorConfig config, SlotConfig slot, bool createJunctions = true)
    {
        _workspaceManager.EnsureWorkspace(slot, config.MasterDpb2Dir, createJunctions);
        IniTemplateRenderer.WriteIniAtomic(slot);
        IniTemplateRenderer.WriteGlobalSettingsOverrideAtomic(slot);
    }

    private SlotConfig BuildSlot(
        OrchestratorConfig config,
        List<int> usedPorts,
        string slotId,
        string displayName,
        SlotRole role,
        string poeExe,
        ulong cpuAffinityMask,
        bool enableEcoQoS,
        string iniPreset,
        int playScheduleOffsetMinutes)
    {
        var (mcpPort, bridgePort) = _portAllocator.AllocateForSlot(role, usedPorts);
        usedPorts.Add(mcpPort);
        usedPorts.Add(bridgePort);

        int botMode = role switch
        {
            SlotRole.TradeMule => 1,
            SlotRole.Follower => 2,
            _ => 0
        };

        return new SlotConfig
        {
            SlotId = slotId,
            DisplayName = displayName,
            Enabled = true,
            Role = role,
            IsolationMode = SlotIsolationMode.LocalDirectJobObject,
            BotOperatingMode = botMode,
            Poe2ExePath = poeExe,
            SlotWorkspaceDir = Path.Combine(config.SlotsRootDir, slotId),
            McpEvalPort = mcpPort,
            MarketBridgePort = bridgePort,
            CpuAffinityMask = cpuAffinityMask,
            EnableEcoQoS = enableEcoQoS,
            IniPreset = iniPreset,
            PlayScheduleOffsetMinutes = playScheduleOffsetMinutes
        };
    }

    private static List<int> CollectUsedPorts(OrchestratorConfig config)
    {
        var used = new List<int>();
        foreach (var slot in config.Slots)
        {
            if (slot.McpEvalPort > 0) used.Add(slot.McpEvalPort);
            if (slot.MarketBridgePort > 0) used.Add(slot.MarketBridgePort);
        }
        return used;
    }

    private static (int Copied, int Skipped) SyncDirectorySha256(
        string sourceDir,
        string targetDir,
        string[]? includeExtensions = null,
        string[]? excludeExtensions = null,
        string[]? excludeDirNames = null)
    {
        int copied = 0;
        int skipped = 0;
        var excludeDirs = new HashSet<string>(excludeDirNames ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);

        foreach (string srcFile in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(sourceDir, srcFile);
            string[] segments = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (segments.Take(Math.Max(0, segments.Length - 1)).Any(excludeDirs.Contains))
                continue;

            string ext = Path.GetExtension(srcFile);
            if (includeExtensions is { Length: > 0 } && !includeExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
                continue;
            if (excludeExtensions is { Length: > 0 } && excludeExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
                continue;

            string destFile = Path.Combine(targetDir, rel);
            string destDir = Path.GetDirectoryName(destFile) ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(destDir))
                Directory.CreateDirectory(destDir);

            if (File.Exists(destFile) && FilesHaveSameSha256(srcFile, destFile))
            {
                skipped++;
                continue;
            }

            File.Copy(srcFile, destFile, overwrite: true);
            copied++;
        }

        return (copied, skipped);
    }

    private static bool FilesHaveSameSha256(string pathA, string pathB)
    {
        var infoA = new FileInfo(pathA);
        var infoB = new FileInfo(pathB);
        if (infoA.Length != infoB.Length)
            return false;

        using var sha = SHA256.Create();
        using var streamA = File.OpenRead(pathA);
        using var streamB = File.OpenRead(pathB);
        return sha.ComputeHash(streamA).AsSpan().SequenceEqual(sha.ComputeHash(streamB));
    }
}

public sealed record ArtifactSyncReport(string SlotId, int FilesCopied, int FilesUnchanged);
