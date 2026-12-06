using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Dpb2Supervisor.Core.Lifecycle;
using Dpb2Supervisor.Core.Models;
using Xunit;

namespace Dpb2Supervisor.Tests;

public class ProcessLifecycleManagerTests
{
    private sealed class FakeProcessRunner : IProcessRunner
    {
        public HashSet<string> Running { get; } = new();
        public List<string> Calls { get; } = new();

        public bool IsRunning(string processName) => Running.Contains(processName);

        public void Start(string exePath, string workingDirectory, string arguments)
        {
            Calls.Add($"Start:{exePath}:{arguments}");
        }

        public Task StopOrKillAsync(string processName, int gracefulWaitMs = 5000, CancellationToken ct = default)
        {
            Calls.Add($"Stop:{processName}");
            Running.Remove(processName);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeMcpClient : IMcpEvalClient
    {
        public List<string> Calls { get; } = new();
        public Task<HealthSnapshot?> GetHealthAsync(CancellationToken ct = default) => Task.FromResult<HealthSnapshot?>(null);

        public Task<bool> StartBotAsync(CancellationToken ct = default)
        {
            Calls.Add("McpStart");
            return Task.FromResult(true);
        }

        public Task<bool> StopBotAsync(CancellationToken ct = default)
        {
            Calls.Add("McpStop");
            return Task.FromResult(true);
        }

        public Task<bool> RecoverFromMenuAsync(CancellationToken ct = default) => Task.FromResult(true);
    }

    [Fact]
    public async Task RestartDpb2Async_StopsBotAndProcessBeforeRelaunching()
    {
        var cfg = new SupervisorConfig
        {
            Dpb2Dir = @"C:\DPB2",
            Dpb2ExeName = "DreamPoeBot.exe",
            Dpb2CliArguments = "--autostart"
        };
        var procs = new FakeProcessRunner();
        procs.Running.Add("DreamPoeBot");
        var mcp = new FakeMcpClient();
        var mgr = new ProcessLifecycleManager(cfg, procs, mcp);

        await mgr.RestartDpb2Async();

        Assert.Contains("McpStop", mcp.Calls);
        Assert.Equal(2, procs.Calls.Count);
        Assert.Equal("Stop:DreamPoeBot", procs.Calls[0]);
        Assert.Equal(@"Start:C:\DPB2\DreamPoeBot.exe:--autostart", procs.Calls[1]);
    }

    [Fact]
    public async Task RestartDpb2Async_RefusesToLaunchWhenEconCrafterIsRunning()
    {
        var cfg = new SupervisorConfig
        {
            Dpb2Dir = @"C:\DPB2",
            Dpb2ExeName = "DreamPoeBot.exe",
            Dpb2CliArguments = "--autostart"
        };
        var procs = new FakeProcessRunner();
        procs.Running.Add("EconCrafter");
        var mcp = new FakeMcpClient();
        var mgr = new ProcessLifecycleManager(cfg, procs, mcp);

        await Assert.ThrowsAsync<System.InvalidOperationException>(() => mgr.RestartDpb2Async());
        Assert.Empty(procs.Calls);
    }

    [Fact]
    public async Task StopAllAsync_StopsBothDpb2AndPoe2WhenRunning()
    {
        var cfg = new SupervisorConfig
        {
            Dpb2Dir = @"C:\DPB2",
            Dpb2ExeName = "DreamPoeBot.exe",
            Poe2ProcessName = "PathOfExile"
        };
        var procs = new FakeProcessRunner();
        procs.Running.Add("DreamPoeBot");
        procs.Running.Add("PathOfExile");
        var mcp = new FakeMcpClient();
        var mgr = new ProcessLifecycleManager(cfg, procs, mcp);

        await mgr.StopAllAsync();

        Assert.Contains("McpStop", mcp.Calls);
        Assert.Equal(2, procs.Calls.Count);
        Assert.Equal("Stop:DreamPoeBot", procs.Calls[0]);
        Assert.Equal("Stop:PathOfExile", procs.Calls[1]);
    }
}
