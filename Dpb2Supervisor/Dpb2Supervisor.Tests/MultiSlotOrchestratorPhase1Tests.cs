using Dpb2Supervisor.Core.Isolation;
using Dpb2Supervisor.Core.Lifecycle;
using Dpb2Supervisor.Core.Models;

namespace Dpb2Supervisor.Tests;

public sealed class MultiSlotOrchestratorPhase1Tests
{
    [Fact]
    public void OrchestratorConfig_FromLegacy_MapsSingleSlotAndPorts()
    {
        var legacy = new SupervisorConfig
        {
            SupervisorPort = 5150,
            McpEvalBaseUrl = "http://localhost:5100",
            MarketBridgeBaseUrl = "http://127.0.0.1:17889",
            Poe2ExePath = @"C:\PoE2\PathOfExile.exe",
            Dpb2Dir = @"C:\DPB2_Live"
        };

        var orch = OrchestratorConfig.FromLegacy(legacy, @"C:\Slots");

        Assert.Equal(5150, orch.SupervisorPort);
        Assert.Equal(@"C:\DPB2_Live", orch.MasterDpb2Dir);
        Assert.Single(orch.Slots);
        var slot = orch.Slots[0];
        Assert.Equal(SlotRole.Leader, slot.Role);
        Assert.Equal(5100, slot.McpEvalPort);
        Assert.Equal(17889, slot.MarketBridgePort);
        Assert.Equal(@"C:\Slots\slot-1\dpb\DreamPoeBot.exe", slot.GetDpb2ExePath());
        Assert.True(OrchestratorConfigValidator.Validate(orch, out var errors), string.Join("; ", errors));
    }

    [Fact]
    public void OrchestratorConfigValidator_RejectsDuplicateAndReservedPorts()
    {
        var config = new OrchestratorConfig
        {
            SupervisorPort = 5150,
            PobReduxMcpPort = 7315,
            MarketAppProxyPort = 17890,
            Slots =
            {
                new SlotConfig { SlotId = "slot-1", McpEvalPort = 5100, MarketBridgePort = 17889 },
                new SlotConfig { SlotId = "slot-2", McpEvalPort = 5100, MarketBridgePort = 17890 }
            }
        };

        bool valid = OrchestratorConfigValidator.Validate(config, out var errors);

        Assert.False(valid);
        Assert.Contains(errors, e => e.Contains("17890") && e.Contains("reserved"));
        Assert.Contains(errors, e => e.Contains("5100"));
    }

    [Fact]
    public void OrchestratorConfigValidator_AllowsMarketBridgePortZeroOnMultipleSlots()
    {
        var config = new OrchestratorConfig
        {
            Slots =
            {
                new SlotConfig { SlotId = "slot-1", McpEvalPort = 5100, MarketBridgePort = 0 },
                new SlotConfig { SlotId = "slot-2", McpEvalPort = 5101, MarketBridgePort = 0 }
            }
        };

        bool valid = OrchestratorConfigValidator.Validate(config, out var errors);

        Assert.True(valid, string.Join("; ", errors));
    }

    [Fact]
    public void PortAllocator_AllocatesNonOverlappingSixPlusOneTeam()
    {
        var allocator = new PortAllocator();
        var used = new List<int>();
        var allocated = new List<(SlotRole Role, int Mcp, int Bridge)>();

        var roles = new[]
        {
            SlotRole.Leader,
            SlotRole.Follower,
            SlotRole.Follower,
            SlotRole.Follower,
            SlotRole.Follower,
            SlotRole.Follower,
            SlotRole.TradeMule
        };

        foreach (var role in roles)
        {
            var (mcp, bridge) = allocator.AllocateForSlot(role, used);
            allocated.Add((role, mcp, bridge));
            used.Add(mcp);
            used.Add(bridge);
        }

        Assert.Equal(allocated.Count * 2, used.Distinct().Count());
        Assert.DoesNotContain(5150, used);
        Assert.DoesNotContain(7315, used);
        Assert.DoesNotContain(17890, used);
        Assert.Equal((5100, 17889), (allocated[0].Mcp, allocated[0].Bridge));
        Assert.Equal((5106, 17892), (allocated[6].Mcp, allocated[6].Bridge));
    }

    [Fact]
    public async Task SlotRuntimeContext_AppendsPoePidAndStopsDpb2Independently()
    {
        var backend = new FakeIsolationBackend();
        var mcp = new FakeMcpEvalClient();
        var slot = new SlotConfig
        {
            SlotId = "slot-1",
            Poe2ExePath = @"C:\PoE2\PathOfExile.exe",
            SlotWorkspaceDir = @"C:\Slots\slot-1",
            Dpb2CliArguments = "--autostart"
        };

        using var ctx = new SlotRuntimeContext(slot, mcp, backend);
        var poe = await ctx.LaunchPoe2Async();
        var dpb = await ctx.LaunchDpb2Async();

        Assert.Equal(poe.ProcessId, ctx.Poe2Pid);
        Assert.Equal(dpb.ProcessId, ctx.Dpb2Pid);
        Assert.Contains($"--pid:{poe.ProcessId}", backend.Launches[1].Arguments);

        await ctx.StopDpb2Async();

        Assert.True(mcp.StopCalled);
        Assert.Null(ctx.Dpb2Pid);
        Assert.Equal(poe.ProcessId, ctx.Poe2Pid);
        Assert.True(await ctx.IsPoe2AliveAsync());
        Assert.False(await ctx.IsDpb2AliveAsync());
    }

    [Fact]
    public void SlotWorkspaceManager_CreatesIsolatedSkeletonAndJunctions()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"dpb2-orch-test-{Guid.NewGuid():N}");
        try
        {
            string masterDir = Path.Combine(tempRoot, "master");
            string slotDir = Path.Combine(tempRoot, "slots", "slot-1");
            Directory.CreateDirectory(Path.Combine(masterDir, "Help"));
            File.WriteAllText(Path.Combine(masterDir, "Help", "readme.txt"), "ok");

            var slot = new SlotConfig { SlotId = "slot-1", SlotWorkspaceDir = slotDir };
            var manager = new SlotWorkspaceManager();
            var result = manager.EnsureWorkspace(slot, masterDir, createJunctions: true);

            Assert.True(Directory.Exists(result.RedirectedDocumentsDir));
            Assert.True(Directory.Exists(result.SettingsDir));
            Assert.True(Directory.Exists(result.LogsDir));
            Assert.True(Directory.Exists(result.PluginsDir));
            Assert.Contains("Help", result.CreatedJunctions);
            Assert.True(File.Exists(Path.Combine(result.Dpb2Dir, "Help", "readme.txt")));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                try { Directory.Delete(tempRoot, recursive: true); } catch { }
            }
        }
    }

    private sealed class FakeIsolationBackend : IIsolationBackend
    {
        private int _nextPid = 1000;
        private readonly HashSet<int> _alive = new();
        public List<IsolationLaunchRequest> Launches { get; } = new();
        public SlotIsolationMode Mode => SlotIsolationMode.LocalDirectJobObject;

        public Task<IsolationHandle> LaunchAsync(IsolationLaunchRequest request, CancellationToken ct = default)
        {
            Launches.Add(request);
            int pid = _nextPid++;
            _alive.Add(pid);
            return Task.FromResult(new IsolationHandle(
                request.Slot.SlotId,
                pid,
                Path.GetFileNameWithoutExtension(request.ExePath),
                request.ExePath,
                request.IsDpb2Process));
        }

        public Task<bool> IsProcessAliveAsync(IsolationHandle? handle, CancellationToken ct = default) =>
            Task.FromResult(handle is not null && _alive.Contains(handle.ProcessId));

        public Task StopAsync(IsolationHandle? handle, int gracefulWaitMs = 5000, CancellationToken ct = default)
        {
            if (handle is not null)
                _alive.Remove(handle.ProcessId);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeMcpEvalClient : IMcpEvalClient
    {
        public bool StopCalled { get; private set; }
        public Task<HealthSnapshot?> GetHealthAsync(CancellationToken ct = default) => Task.FromResult<HealthSnapshot?>(null);
        public Task<bool> StartBotAsync(CancellationToken ct = default) => Task.FromResult(true);
        public Task<bool> StopBotAsync(CancellationToken ct = default)
        {
            StopCalled = true;
            return Task.FromResult(true);
        }
        public Task<bool> RecoverFromMenuAsync(CancellationToken ct = default) => Task.FromResult(true);
    }
}
