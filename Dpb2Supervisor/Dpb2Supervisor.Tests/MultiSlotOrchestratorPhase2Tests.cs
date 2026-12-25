using Dpb2Supervisor.App.Services;
using Dpb2Supervisor.Core.Isolation;
using Dpb2Supervisor.Core.Lifecycle;
using Dpb2Supervisor.Core.Models;
using Dpb2Supervisor.Core.Provisioning;

namespace Dpb2Supervisor.Tests;

public sealed class MultiSlotOrchestratorPhase2Tests
{
    [Fact]
    public void IniTemplateRenderer_Follower450p_ContainsVerifiedKeys()
    {
        string ini = IniTemplateRenderer.Render("Follower450p");

        Assert.Contains("renderer_type=Vulkan", ini);
        Assert.Contains("resolution_width=800", ini);
        Assert.Contains("resolution_height=450", ini);
        Assert.Contains("background_framerate_limit=10", ini);
        Assert.Contains("texture_filtering=1", ini);
        Assert.Contains("shadow_type=Low", ini);
        Assert.Contains("master_volume2=0", ini);
    }

    [Fact]
    public void ProvisioningService_ProvisionTeam_BuildsValidSixPlusOneConfig()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"dpb2-prov-test-{Guid.NewGuid():N}");
        try
        {
            var config = new OrchestratorConfig
            {
                MasterDpb2Dir = Path.Combine(tempRoot, "master"),
                SlotsRootDir = Path.Combine(tempRoot, "slots")
            };
            var service = new ProvisioningService();

            var created = service.ProvisionTeam(config, followerCount: 5, includeTradeMule: true, createJunctions: false);

            Assert.Equal(7, created.Count);
            Assert.True(OrchestratorConfigValidator.Validate(config, out var errors), string.Join("; ", errors));

            var leader = config.Slots.Single(s => s.Role == SlotRole.Leader);
            var mule = config.Slots.Single(s => s.Role == SlotRole.TradeMule);
            Assert.Equal(0x0000FFFFUL, leader.CpuAffinityMask);
            Assert.False(leader.EnableEcoQoS);
            Assert.Equal(5100, leader.McpEvalPort);
            Assert.Equal(17889, leader.MarketBridgePort);
            Assert.Equal(17892, mule.MarketBridgePort);
            Assert.True(mule.EnableEcoQoS);
            Assert.True(File.Exists(leader.GetConfigIniPath()));
            Assert.True(File.Exists(Path.Combine(leader.GetDpb2Dir(), "Settings", "GlobalSettings.override.json")));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public void ProvisioningService_CloneAndSync_SkipsUnchangedAndExcludesPdbAndSettings()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"dpb2-sync-test-{Guid.NewGuid():N}");
        try
        {
            var config = new OrchestratorConfig
            {
                MasterDpb2Dir = Path.Combine(tempRoot, "master"),
                SlotsRootDir = Path.Combine(tempRoot, "slots")
            };
            var service = new ProvisioningService();
            service.ProvisionTeam(config, followerCount: 0, includeTradeMule: false, createJunctions: false);

            var cloned = service.CloneSlot(config, "slot-1", "slot-clone", "Clone", createJunctions: false);
            Assert.NotEqual(config.Slots[0].McpEvalPort, cloned.McpEvalPort);
            Assert.NotEqual(config.Slots[0].MarketBridgePort, cloned.MarketBridgePort);

            string srcPlugins = Path.Combine(tempRoot, "srcPlugins");
            string srcFilters = Path.Combine(tempRoot, "srcFilters");
            Directory.CreateDirectory(Path.Combine(srcPlugins, "BotA", "Settings"));
            Directory.CreateDirectory(srcFilters);
            File.WriteAllText(Path.Combine(srcPlugins, "BotA", "BotA.dll"), "dll-v1");
            File.WriteAllText(Path.Combine(srcPlugins, "BotA", "BotA.pdb"), "pdb-skip");
            File.WriteAllText(Path.Combine(srcPlugins, "BotA", "Settings", "keep.json"), "settings-skip");
            File.WriteAllText(Path.Combine(srcFilters, "loot.filter"), "Show");

            var first = service.SyncArtifactsToSlot(cloned, srcPlugins, srcFilters);
            Assert.Equal(2, first.FilesCopied);
            Assert.Equal(0, first.FilesUnchanged);
            Assert.False(File.Exists(Path.Combine(cloned.GetDpb2Dir(), "Plugins", "BotA", "BotA.pdb")));
            Assert.False(File.Exists(Path.Combine(cloned.GetDpb2Dir(), "Plugins", "BotA", "Settings", "keep.json")));

            var second = service.SyncArtifactsToSlot(cloned, srcPlugins, srcFilters);
            Assert.Equal(0, second.FilesCopied);
            Assert.Equal(2, second.FilesUnchanged);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task HotReloadCoordinator_StripsNoCompileAndPreservesPoe2()
    {
        var backend = new FakeBackend();
        var mcp = new FakeMcp();
        var slot = new SlotConfig
        {
            SlotId = "slot-1",
            Poe2ExePath = @"C:\PoE2\PathOfExile.exe",
            SlotWorkspaceDir = @"C:\Slots\slot-1",
            Dpb2CliArguments = "--autostart --nocompile --bot:ForbiddenRitesBot"
        };

        using var ctx = new SlotRuntimeContext(slot, mcp, backend);
        var poe = await ctx.LaunchPoe2Async();
        await ctx.LaunchDpb2Async();

        bool appliedWhileStopped = false;
        var coordinator = new HotReloadCoordinator();
        var result = await coordinator.HotReloadDpb2Async(
            ctx,
            codeChanged: true,
            applyWhileStoppedAsync: _ =>
            {
                appliedWhileStopped = ctx.Dpb2Pid is null;
                return Task.CompletedTask;
            },
            healthTimeout: TimeSpan.FromSeconds(2),
            pollInterval: TimeSpan.FromMilliseconds(10));

        Assert.True(result.Success);
        Assert.True(result.Poe2UptimePreserved);
        Assert.False(result.RequiresFullRestart);
        Assert.True(appliedWhileStopped);
        Assert.Equal(poe.ProcessId, ctx.Poe2Pid);
        Assert.DoesNotContain("--nocompile", backend.Launches.Last().Arguments, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("--nocompile", slot.Dpb2CliArguments, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ApiTokenManager_ValidatesGeneratedBearerToken()
    {
        string tokenPath = Path.Combine(Path.GetTempPath(), $"dpb2-token-{Guid.NewGuid():N}", "api.token");
        try
        {
            var mgr = new ApiTokenManager(tokenPath);
            string token = File.ReadAllText(tokenPath).Trim();

            Assert.True(mgr.ValidateAuthorizationHeader($"Bearer {token}"));
            Assert.False(mgr.ValidateAuthorizationHeader("Bearer wrong-token"));
            Assert.False(mgr.ValidateAuthorizationHeader(token));
            Assert.False(mgr.ValidateAuthorizationHeader(null));
        }
        finally
        {
            string? dir = Path.GetDirectoryName(tokenPath);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    private sealed class FakeBackend : IIsolationBackend
    {
        private int _nextPid = 2000;
        private readonly HashSet<int> _alive = new();
        public List<IsolationLaunchRequest> Launches { get; } = new();
        public SlotIsolationMode Mode => SlotIsolationMode.LocalDirectJobObject;

        public Task<IsolationHandle> LaunchAsync(IsolationLaunchRequest request, CancellationToken ct = default)
        {
            Launches.Add(request);
            int pid = _nextPid++;
            _alive.Add(pid);
            return Task.FromResult(new IsolationHandle(request.Slot.SlotId, pid, "proc", request.ExePath, request.IsDpb2Process));
        }

        public Task<bool> IsProcessAliveAsync(IsolationHandle? handle, CancellationToken ct = default) =>
            Task.FromResult(handle is not null && _alive.Contains(handle.ProcessId));

        public Task StopAsync(IsolationHandle? handle, int gracefulWaitMs = 5000, CancellationToken ct = default)
        {
            if (handle is not null) _alive.Remove(handle.ProcessId);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeMcp : IMcpEvalClient
    {
        public Task<HealthSnapshot?> GetHealthAsync(CancellationToken ct = default) =>
            Task.FromResult<HealthSnapshot?>(new HealthSnapshot { InGame = true, ProcessHookEnabled = true, BotRunning = false });
        public Task<bool> StartBotAsync(CancellationToken ct = default) => Task.FromResult(true);
        public Task<bool> StopBotAsync(CancellationToken ct = default) => Task.FromResult(true);
        public Task<bool> RecoverFromMenuAsync(CancellationToken ct = default) => Task.FromResult(true);
    }
}
