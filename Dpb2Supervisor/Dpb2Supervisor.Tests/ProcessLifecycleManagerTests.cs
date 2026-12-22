using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Dpb2Supervisor.App.Services;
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

    [Fact]
    public void SupervisorConfigValidator_Checks_AttachDelay_And_MaxDailyPlayHours()
    {
        var cfg = new SupervisorConfig { Poe2ToDpb2AttachDelaySeconds = 25 };
        Assert.True(SupervisorConfigValidator.Validate(cfg, out var okErrors));
        Assert.Empty(okErrors);

        cfg.Poe2ToDpb2AttachDelaySeconds = 121;
        cfg.PlaySchedule.MaxDailyPlayHours = 25;
        Assert.False(SupervisorConfigValidator.Validate(cfg, out var badErrors));
        Assert.Contains(badErrors, e => e.Contains("Poe2ToDpb2AttachDelaySeconds"));
        Assert.Contains(badErrors, e => e.Contains("MaxDailyPlayHours"));
    }

    [Fact]
    public void MatchesNormalizedPath_Ignores_Foreign_Or_Inaccessible_MultiAbf_Instances()
    {
        Assert.False(WindowsProcessRunner.MatchesNormalizedPath(null, @"C:\Games\DPB2_Live\DreamPoeBot.exe"));
        Assert.False(WindowsProcessRunner.MatchesNormalizedPath("", @"C:\Games\DPB2_Live\DreamPoeBot.exe"));
        Assert.False(WindowsProcessRunner.MatchesNormalizedPath(@"C:\Tools\TradeMule\DreamPoeBot.exe", @"C:\Games\DPB2_Live\DreamPoeBot.exe"));
        Assert.True(WindowsProcessRunner.MatchesNormalizedPath(@"c:\games\dpb2_live\DreamPoeBot.exe", @"C:\Games\DPB2_Live\DreamPoeBot.exe"));
        Assert.True(WindowsProcessRunner.MatchesNormalizedPath(null, null));
    }

    [Fact]
    public void ShouldIgnoreProcessForPathMatch_Excludes_MultiAbf_Parent_Even_On_Same_ExePath()
    {
        const string sharedPoeExe = @"C:\Games\Path of Exile 2\PathOfExile.exe";
        Assert.True(WindowsProcessRunner.IsExcludedParentProcessName("MultiABF"));
        Assert.True(WindowsProcessRunner.IsExcludedParentProcessName("MultiABF.exe"));
        Assert.False(WindowsProcessRunner.IsExcludedParentProcessName("explorer"));

        // Same exe path, launched by MultiABF -> IGNORE (never treat as main PoE2 or kill it!)
        Assert.True(WindowsProcessRunner.ShouldIgnoreProcessForPathMatch(sharedPoeExe, sharedPoeExe, "MultiABF", isOwnedPid: false));
        Assert.True(WindowsProcessRunner.ShouldIgnoreProcessForPathMatch(sharedPoeExe, sharedPoeExe, "MultiABF.exe", isOwnedPid: false));

        // Same exe path, launched by explorer or Supervisor -> MATCH
        Assert.False(WindowsProcessRunner.ShouldIgnoreProcessForPathMatch(sharedPoeExe, sharedPoeExe, "explorer", isOwnedPid: false));
        Assert.False(WindowsProcessRunner.ShouldIgnoreProcessForPathMatch(null, sharedPoeExe, null, isOwnedPid: true));
    }
}
