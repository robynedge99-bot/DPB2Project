using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Dpb2Supervisor.Core.Isolation;
using Dpb2Supervisor.Core.Lifecycle;
using Dpb2Supervisor.Core.Models;
using Dpb2Supervisor.Core.Provisioning;
using Microsoft.Extensions.Logging;

namespace Dpb2Supervisor.App.Services;

/// <summary>
/// Unified multi-client orchestrator service managing slots, per-slot runtimes, provisioning, and zero-restart hot-reload.
/// </summary>
public sealed class OrchestratorService : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly object _configLock = new();
    private readonly string _configPath;
    private readonly IHttpClientFactory _httpFactory;
    private readonly IIsolationBackend _backend;
    private readonly IJobObjectController _jobs;
    private readonly ProvisioningService _provisioning;
    private readonly HotReloadCoordinator _hotReload;
    private readonly ILogger<OrchestratorService>? _logger;
    private readonly ConcurrentDictionary<string, SlotRuntimeContext> _contexts = new(StringComparer.OrdinalIgnoreCase);

    public OrchestratorConfig Config { get; private set; }

    public OrchestratorService(
        SupervisorConfig legacyConfig,
        IHttpClientFactory httpFactory,
        IIsolationBackend backend,
        IJobObjectController jobs,
        ILogger<OrchestratorService>? logger = null,
        string? orchestratorConfigPath = null)
    {
        _httpFactory = httpFactory ?? throw new ArgumentNullException(nameof(httpFactory));
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
        _jobs = jobs ?? throw new ArgumentNullException(nameof(jobs));
        _logger = logger;
        _provisioning = new ProvisioningService();
        _hotReload = new HotReloadCoordinator();

        _configPath = string.IsNullOrWhiteSpace(orchestratorConfigPath)
            ? Path.Combine(AppContext.BaseDirectory, "orchestrator.json")
            : orchestratorConfigPath;

        Config = LoadOrSeedConfig(legacyConfig);
        SyncContextsWithConfig();
    }

    public IReadOnlyList<SlotConfig> ListSlots()
    {
        lock (_configLock)
        {
            return Config.Slots.ToList();
        }
    }

    public SlotConfig? GetSlot(string slotId)
    {
        lock (_configLock)
        {
            return Config.Slots.FirstOrDefault(s => string.Equals(s.SlotId, slotId, StringComparison.OrdinalIgnoreCase));
        }
    }

    public SlotConfig CreateSlot(SlotConfig request, bool createJunctions = true)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.SlotId))
            throw new ArgumentException("SlotId must not be empty.");

        lock (_configLock)
        {
            if (Config.Slots.Any(s => string.Equals(s.SlotId, request.SlotId, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException($"Slot '{request.SlotId}' already exists.");

            var allocator = new PortAllocator(new[] { Config.SupervisorPort, Config.PobReduxMcpPort, Config.MarketAppProxyPort });
            var used = Config.Slots.SelectMany(s => new[] { s.McpEvalPort, s.MarketBridgePort }).Where(p => p > 0);
            var (mcp, bridge) = allocator.AllocateForSlot(request.Role, used);

            if (request.McpEvalPort <= 0) request.McpEvalPort = mcp;
            if (request.MarketBridgePort < 0) request.MarketBridgePort = bridge;
            if (string.IsNullOrWhiteSpace(request.SlotWorkspaceDir))
                request.SlotWorkspaceDir = Path.Combine(Config.SlotsRootDir, request.SlotId.Trim());
            if (string.IsNullOrWhiteSpace(request.DisplayName))
                request.DisplayName = request.SlotId.Trim();

            Config.Slots.Add(request);
            if (!OrchestratorConfigValidator.Validate(Config, out var errors))
            {
                Config.Slots.Remove(request);
                throw new InvalidOperationException($"Invalid slot configuration: {string.Join("; ", errors)}");
            }

            _provisioning.InitializeSlotOnDisk(Config, request, createJunctions);
            SaveConfigLocked();
        }

        SyncContextsWithConfig();
        return request;
    }

    public SlotConfig UpdateSlot(string slotId, SlotConfigUpdateRequest update)
    {
        ArgumentNullException.ThrowIfNull(update);
        SlotConfig slot;
        lock (_configLock)
        {
            slot = Config.Slots.FirstOrDefault(s => string.Equals(s.SlotId, slotId, StringComparison.OrdinalIgnoreCase))
                ?? throw new KeyNotFoundException($"Slot '{slotId}' not found.");

            // Snapshot previous values so failed validation rolls back cleanly.
            var prevDisplayName = slot.DisplayName;
            var prevRole = slot.Role;
            var prevBotMode = slot.BotOperatingMode;
            var prevLeader = slot.PartyLeaderCharacterName;
            var prevAccount = slot.AccountLabel;
            var prevChar = slot.CharacterName;
            var prevIni = slot.IniPreset;
            var prevMask = slot.CpuAffinityMask;
            var prevEco = slot.EnableEcoQoS;
            var prevMem = slot.JobMemoryLimitMiB;
            var prevPoeArgs = slot.Poe2LaunchArguments;
            var prevDpbArgs = slot.Dpb2CliArguments;
            var prevProxy = slot.ProxyUrl;
            var prevOffset = slot.PlayScheduleOffsetMinutes;
            var prevMcpPort = slot.McpEvalPort;
            var prevBridgePort = slot.MarketBridgePort;

            if (update.DisplayName is not null) slot.DisplayName = update.DisplayName.Trim();
            if (update.Role.HasValue) slot.Role = update.Role.Value;
            if (update.BotOperatingMode.HasValue) slot.BotOperatingMode = update.BotOperatingMode.Value;
            if (update.PartyLeaderCharacterName is not null) slot.PartyLeaderCharacterName = update.PartyLeaderCharacterName.Trim();
            if (update.AccountLabel is not null) slot.AccountLabel = update.AccountLabel.Trim();
            if (update.CharacterName is not null) slot.CharacterName = update.CharacterName.Trim();
            if (update.IniPreset is not null) slot.IniPreset = update.IniPreset.Trim();
            if (update.CpuAffinityMask.HasValue) slot.CpuAffinityMask = update.CpuAffinityMask.Value;
            if (update.EnableEcoQoS.HasValue) slot.EnableEcoQoS = update.EnableEcoQoS.Value;
            if (update.JobMemoryLimitMiB.HasValue) slot.JobMemoryLimitMiB = update.JobMemoryLimitMiB.Value;
            if (update.Poe2LaunchArguments is not null) slot.Poe2LaunchArguments = update.Poe2LaunchArguments.Trim();
            if (update.Dpb2CliArguments is not null) slot.Dpb2CliArguments = update.Dpb2CliArguments.Trim();
            if (update.ProxyUrl is not null) slot.ProxyUrl = update.ProxyUrl.Trim();
            if (update.PlayScheduleOffsetMinutes.HasValue) slot.PlayScheduleOffsetMinutes = update.PlayScheduleOffsetMinutes.Value;
            if (update.McpEvalPort.HasValue) slot.McpEvalPort = update.McpEvalPort.Value;
            if (update.MarketBridgePort.HasValue) slot.MarketBridgePort = update.MarketBridgePort.Value;

            if (!OrchestratorConfigValidator.Validate(Config, out var errors))
            {
                slot.DisplayName = prevDisplayName;
                slot.Role = prevRole;
                slot.BotOperatingMode = prevBotMode;
                slot.PartyLeaderCharacterName = prevLeader;
                slot.AccountLabel = prevAccount;
                slot.CharacterName = prevChar;
                slot.IniPreset = prevIni;
                slot.CpuAffinityMask = prevMask;
                slot.EnableEcoQoS = prevEco;
                slot.JobMemoryLimitMiB = prevMem;
                slot.Poe2LaunchArguments = prevPoeArgs;
                slot.Dpb2CliArguments = prevDpbArgs;
                slot.ProxyUrl = prevProxy;
                slot.PlayScheduleOffsetMinutes = prevOffset;
                slot.McpEvalPort = prevMcpPort;
                slot.MarketBridgePort = prevBridgePort;
                throw new InvalidOperationException($"Invalid slot update: {string.Join("; ", errors)}");
            }

            if (!string.IsNullOrWhiteSpace(slot.SlotWorkspaceDir))
            {
                IniTemplateRenderer.WriteIniAtomic(slot);
                IniTemplateRenderer.WriteGlobalSettingsOverrideAtomic(slot);
            }

            SaveConfigLocked();
        }

        // Refresh cached context if port changed and no processes are attached.
        if (_contexts.TryGetValue(slot.SlotId, out var existing) && existing.Poe2Pid is null && existing.Dpb2Pid is null)
        {
            if (_contexts.TryRemove(slot.SlotId, out var old))
                old.Dispose();
            _contexts.TryAdd(slot.SlotId, BuildContext(slot));
        }

        return slot;
    }

    public SlotConfig CloneSlot(string sourceSlotId, string newSlotId, string? newDisplayName = null, bool createJunctions = true)
    {
        SlotConfig cloned;
        lock (_configLock)
        {
            cloned = _provisioning.CloneSlot(Config, sourceSlotId, newSlotId, newDisplayName, createJunctions);
            SaveConfigLocked();
        }

        SyncContextsWithConfig();
        return cloned;
    }

    public async Task<bool> DeleteSlotAsync(string slotId, CancellationToken ct = default)
    {
        if (_contexts.TryRemove(slotId, out var ctx))
        {
            await ctx.StopAllAsync(5000, ct).ConfigureAwait(false);
            ctx.Dispose();
            _jobs.ReleaseSlotJob(slotId);
        }

        lock (_configLock)
        {
            int removed = Config.Slots.RemoveAll(s => string.Equals(s.SlotId, slotId, StringComparison.OrdinalIgnoreCase));
            if (removed == 0)
                return false;

            SaveConfigLocked();
            return true;
        }
    }

    public IReadOnlyList<SlotConfig> ProvisionTeam(int followerCount = 5, bool includeTradeMule = true, string? defaultPoe2ExePath = null, bool createJunctions = true)
    {
        IReadOnlyList<SlotConfig> created;
        lock (_configLock)
        {
            created = _provisioning.ProvisionTeam(Config, followerCount, includeTradeMule, defaultPoe2ExePath, createJunctions);
            SaveConfigLocked();
        }

        SyncContextsWithConfig();
        return created;
    }

    public IReadOnlyList<ArtifactSyncReport> SyncArtifacts(string sourcePluginsDir, string? sourceItemFiltersDir = null)
    {
        lock (_configLock)
        {
            return _provisioning.SyncArtifactsToAllSlots(Config, sourcePluginsDir, sourceItemFiltersDir);
        }
    }

    public SlotRuntimeContext GetOrCreateContext(string slotId)
    {
        if (_contexts.TryGetValue(slotId, out var existing))
            return existing;

        var slot = GetSlot(slotId) ?? throw new KeyNotFoundException($"Slot '{slotId}' not found.");
        return _contexts.GetOrAdd(slot.SlotId, _ => BuildContext(slot));
    }

    public async Task<object> GetSlotStatusAsync(string slotId, CancellationToken ct = default)
    {
        var ctx = GetOrCreateContext(slotId);
        bool poeAlive = await ctx.IsPoe2AliveAsync(ct).ConfigureAwait(false);
        bool dpbAlive = await ctx.IsDpb2AliveAsync(ct).ConfigureAwait(false);
        HealthSnapshot? health = null;
        if (dpbAlive)
        {
            health = await ctx.McpClient.GetHealthAsync(ct).ConfigureAwait(false);
            if (health is not null)
            {
                ctx.LastHealth = health;
                ctx.LastHealthUtc = DateTimeOffset.UtcNow;
            }
        }

        return new
        {
            ctx.Config.SlotId,
            ctx.Config.DisplayName,
            ctx.Config.Role,
            ctx.Config.McpEvalPort,
            ctx.Config.MarketBridgePort,
            Poe2Pid = ctx.Poe2Pid,
            Dpb2Pid = ctx.Dpb2Pid,
            Poe2Alive = poeAlive,
            Dpb2Alive = dpbAlive,
            Health = health ?? ctx.LastHealth,
            LastHealthUtc = ctx.LastHealthUtc
        };
    }

    public async Task<HotReloadResult> HotReloadDpb2Async(string slotId, bool codeChanged = true, CancellationToken ct = default)
    {
        var ctx = GetOrCreateContext(slotId);
        return await _hotReload.HotReloadDpb2Async(ctx, codeChanged, ct: ct).ConfigureAwait(false);
    }

    private OrchestratorConfig LoadOrSeedConfig(SupervisorConfig legacyConfig)
    {
        try
        {
            if (File.Exists(_configPath))
            {
                string json = File.ReadAllText(_configPath);
                var loaded = JsonSerializer.Deserialize<OrchestratorConfig>(json, JsonOptions);
                if (loaded is not null && OrchestratorConfigValidator.Validate(loaded, out _))
                    return loaded;
            }
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Failed to load orchestrator config from {Path}; seeding from legacy SupervisorConfig.", _configPath);
        }

        return OrchestratorConfig.FromLegacy(legacyConfig);
    }

    private void SaveConfigLocked()
    {
        string json = JsonSerializer.Serialize(Config, JsonOptions);
        IniTemplateRenderer.WriteTextAtomic(_configPath, json);
    }

    private void SyncContextsWithConfig()
    {
        List<SlotConfig> slots;
        lock (_configLock)
        {
            slots = Config.Slots.ToList();
        }

        foreach (var slot in slots)
        {
            _contexts.GetOrAdd(slot.SlotId, _ => BuildContext(slot));
        }
    }

    private SlotRuntimeContext BuildContext(SlotConfig slot)
    {
        var http = _httpFactory.CreateClient("mcp");
        var mcp = new HttpMcpEvalClient(http, slot.McpEvalBaseUrl);
        return new SlotRuntimeContext(slot, mcp, _backend);
    }

    public void Dispose()
    {
        foreach (var ctx in _contexts.Values)
        {
            ctx.Dispose();
        }
        _contexts.Clear();
    }
}
