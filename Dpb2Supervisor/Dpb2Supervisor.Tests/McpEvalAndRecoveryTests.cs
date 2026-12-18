using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Dpb2Supervisor.App.Services;
using Dpb2Supervisor.Core.Lifecycle;
using Dpb2Supervisor.Core.Models;
using Microsoft.AspNetCore.SignalR;
using Xunit;

namespace Dpb2Supervisor.Tests;

public sealed class McpEvalAndRecoveryTests : IDisposable
{
    private readonly string _tempDir;

    public McpEvalAndRecoveryTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "dpb2_m3_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        Directory.CreateDirectory(Path.Combine(_tempDir, "Logs"));
        Directory.CreateDirectory(Path.Combine(_tempDir, "reports"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, true); } catch { }
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;

        public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler)
        {
            _handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(_handler(request));
    }

    private sealed class FakeProcessRunner : IProcessRunner
    {
        public HashSet<string> Running { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> Calls { get; } = new();
        public TaskCompletionSource<bool>? StopOrKillGate { get; set; }

        public bool IsRunning(string processName) => Running.Contains(processName);

        public void Start(string exePath, string workingDirectory, string arguments)
        {
            Calls.Add($"Start:{Path.GetFileName(exePath)}");
            Running.Add(Path.GetFileNameWithoutExtension(exePath));
        }

        public async Task StopOrKillAsync(string processName, int gracefulWaitMs = 5000, CancellationToken ct = default)
        {
            Calls.Add($"Stop:{processName}");
            if (StopOrKillGate != null)
            {
                await StopOrKillGate.Task.WaitAsync(ct).ConfigureAwait(false);
            }
            Running.Remove(processName);
        }
    }

    private sealed class SequenceMcpClient : IMcpEvalClient
    {
        private readonly Queue<HealthSnapshot?> _healthResponses = new();
        public List<string> CallOrder { get; } = new();
        public int GetHealthCallCount { get; private set; }
        public bool StopResult { get; set; } = true;
        public bool StartResult { get; set; } = true;

        public SequenceMcpClient(params HealthSnapshot?[] responses)
        {
            foreach (var r in responses)
            {
                _healthResponses.Enqueue(r);
            }
        }

        public void Enqueue(params HealthSnapshot?[] responses)
        {
            foreach (var r in responses)
            {
                _healthResponses.Enqueue(r);
            }
        }

        public Task<HealthSnapshot?> GetHealthAsync(CancellationToken ct = default)
        {
            GetHealthCallCount++;
            CallOrder.Add("GetHealth");
            if (_healthResponses.Count > 0)
            {
                return Task.FromResult(_healthResponses.Dequeue());
            }

            return Task.FromResult<HealthSnapshot?>(null);
        }

        public Task<bool> StartBotAsync(CancellationToken ct = default)
        {
            CallOrder.Add("StartBot");
            return Task.FromResult(StartResult);
        }

        public Task<bool> StopBotAsync(CancellationToken ct = default)
        {
            CallOrder.Add("StopBot");
            return Task.FromResult(StopResult);
        }

        public Task<bool> RecoverFromMenuAsync(CancellationToken ct = default)
        {
            CallOrder.Add("RecoverFromMenu");
            return Task.FromResult(true);
        }
    }

    private sealed class NoOpHubContext : IHubContext<TelemetryHub>
    {
        private sealed class NoOpClientProxy : IClientProxy
        {
            public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
                => Task.CompletedTask;
        }

        private sealed class NoOpHubClients : IHubClients
        {
            private static readonly IClientProxy Proxy = new NoOpClientProxy();
            public IClientProxy All => Proxy;
            public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => Proxy;
            public IClientProxy Client(string connectionId) => Proxy;
            public IClientProxy Clients(IReadOnlyList<string> connectionIds) => Proxy;
            public IClientProxy Group(string groupName) => Proxy;
            public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => Proxy;
            public IClientProxy Groups(IReadOnlyList<string> groupNames) => Proxy;
            public IClientProxy User(string userId) => Proxy;
            public IClientProxy Users(IReadOnlyList<string> userIds) => Proxy;
        }

        public IHubClients Clients { get; } = new NoOpHubClients();
        public IGroupManager Groups => throw new NotSupportedException();
    }

    private SupervisorConfig CreateTestConfig() => new()
    {
        Dpb2Dir = _tempDir,
        Dpb2ExeName = "DreamPoeBot.exe",
        Poe2ProcessName = "PathOfExile",
        Poe2ExePath = Path.Combine(_tempDir, "PathOfExile.exe"),
        ReportsDir = Path.Combine(_tempDir, "reports"),
        McpEvalBaseUrl = "http://127.0.0.1:5100",
        PollIntervalSeconds = 2,
        MaxCrashesInWindow = 2,
        BackoffSeconds = new[] { 10, 30 },
        PlaySchedule = new PlayScheduleConfig { Enabled = false }
    };

    [Fact]
    public async Task ExecuteCSharp_ReturnsFalse_WhenHttp200ContainsIsErrorTrue()
    {
        const string envelope = """
        {
          "jsonrpc": "2.0",
          "id": 1,
          "result": {
            "content": [ { "type": "text", "text": "No code provided." } ],
            "isError": true
          }
        }
        """;

        using var http = new HttpClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(envelope, Encoding.UTF8, "application/json")
        }));
        var client = new HttpMcpEvalClient(http, CreateTestConfig());

        bool ok = await client.StartBotAsync();

        Assert.False(ok);
        Assert.NotNull(client.LastError);
        Assert.Contains("No code provided.", client.LastError);
    }

    [Fact]
    public async Task ExecuteCSharp_ReturnsFalse_WhenHttp200ContainsExecutionFailedText()
    {
        const string envelope = """
        {
          "jsonrpc": "2.0",
          "id": 1,
          "result": {
            "content": [ { "type": "text", "text": "Execution failed:\nSystem.NullReferenceException: Object reference not set" } ],
            "isError": false
          }
        }
        """;

        using var http = new HttpClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(envelope, Encoding.UTF8, "application/json")
        }));
        var client = new HttpMcpEvalClient(http, CreateTestConfig());

        bool ok = await client.StopBotAsync();

        Assert.False(ok);
        Assert.NotNull(client.LastError);
        Assert.Contains("Execution failed:", client.LastError);
    }

    [Fact]
    public async Task ExecuteCSharp_ReturnsFalse_WhenHttp200ContainsJsonRpcErrorObject()
    {
        const string envelope = """
        {
          "jsonrpc": "2.0",
          "id": 1,
          "error": {
            "code": -32603,
            "message": "Internal script host error"
          }
        }
        """;

        using var http = new HttpClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(envelope, Encoding.UTF8, "application/json")
        }));
        var client = new HttpMcpEvalClient(http, CreateTestConfig());

        bool ok = await client.RecoverFromMenuAsync();

        Assert.False(ok);
        Assert.NotNull(client.LastError);
        Assert.Contains("Internal script host error", client.LastError);
    }

    [Fact]
    public async Task ExecuteCSharp_ReturnsFalse_WhenHttp200ContainsInvalidJson_AndTrueOnSuccess()
    {
        using var invalidHttp = new HttpClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("not-json", Encoding.UTF8, "text/plain")
        }));
        var failingClient = new HttpMcpEvalClient(invalidHttp, CreateTestConfig());
        Assert.False(await failingClient.StartBotAsync());
        Assert.NotNull(failingClient.LastError);

        const string successEnvelope = """
        {
          "jsonrpc": "2.0",
          "id": 1,
          "result": {
            "content": [ { "type": "text", "text": "Result: True" } ],
            "isError": false
          }
        }
        """;
        using var okHttp = new HttpClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(successEnvelope, Encoding.UTF8, "application/json")
        }));
        var okClient = new HttpMcpEvalClient(okHttp, CreateTestConfig());

        Assert.True(await okClient.StartBotAsync());
        Assert.Null(okClient.LastError);
    }

    [Fact]
    public async Task SoftRestartBotAsync_PollsUntilBotRunningFalse_BeforeCallingStartBot()
    {
        var procs = new FakeProcessRunner();
        var mcp = new SequenceMcpClient(
            new HealthSnapshot { BotRunning = true },
            new HealthSnapshot { BotRunning = true },
            new HealthSnapshot { BotRunning = false });
        var mgr = new ProcessLifecycleManager(CreateTestConfig(), procs, mcp);

        await mgr.SoftRestartBotAsync(
            stopTimeout: TimeSpan.FromSeconds(2),
            pollInterval: TimeSpan.FromMilliseconds(5));

        Assert.Equal(
            new[] { "StopBot", "GetHealth", "GetHealth", "GetHealth", "StartBot" },
            mcp.CallOrder);
    }

    [Fact]
    public async Task SoftRestartBotAsync_FallsBackToStartBot_WhenTimeoutExpiresWhileBotStillRunningOrNull()
    {
        var procs = new FakeProcessRunner();
        var mcp = new SequenceMcpClient(
            null,
            new HealthSnapshot { BotRunning = true },
            new HealthSnapshot { BotRunning = true },
            new HealthSnapshot { BotRunning = true });
        var mgr = new ProcessLifecycleManager(CreateTestConfig(), procs, mcp);

        await mgr.SoftRestartBotAsync(
            stopTimeout: TimeSpan.FromMilliseconds(40),
            pollInterval: TimeSpan.FromMilliseconds(10));

        Assert.Equal("StopBot", mcp.CallOrder[0]);
        Assert.Equal("StartBot", mcp.CallOrder[^1]);
        Assert.True(mcp.GetHealthCallCount >= 2);
    }

    [Fact]
    public async Task SoftRestartBotAsync_RespectsCancellation_WithoutCallingStartBot()
    {
        var procs = new FakeProcessRunner();
        var mcp = new SequenceMcpClient(new HealthSnapshot { BotRunning = true });
        var mgr = new ProcessLifecycleManager(CreateTestConfig(), procs, mcp);
        using var cts = new CancellationTokenSource();
        cts.CancelAfter(15);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            mgr.SoftRestartBotAsync(
                stopTimeout: TimeSpan.FromSeconds(5),
                pollInterval: TimeSpan.FromMilliseconds(100),
                ct: cts.Token));

        Assert.DoesNotContain("StartBot", mcp.CallOrder);
    }

    [Fact]
    public async Task SupervisorHostedService_ToleratesRepeatedNullSnapshots_WithoutTrippingLoopBreaker()
    {
        var cfg = CreateTestConfig();
        var procs = new FakeProcessRunner();
        procs.Running.Add("PathOfExile");
        procs.Running.Add("DreamPoeBot");

        var mcp = new SequenceMcpClient(
            null,
            null,
            new HealthSnapshot
            {
                InGame = true,
                ProcessHookEnabled = true,
                BotRunning = true,
                AreaName = "Clearfell",
                AreaHash = 101,
                Position = "100,200",
                OpenUIs = null!,
                ActiveEndgameQuests = null!
            },
            null,
            null,
            new HealthSnapshot
            {
                InGame = true,
                ProcessHookEnabled = true,
                BotRunning = true,
                AreaName = "Clearfell",
                AreaHash = 101,
                Position = "120,210"
            });

        var lifecycle = new ProcessLifecycleManager(cfg, procs, mcp);
        var svc = new SupervisorHostedService(cfg, lifecycle, mcp, new NoOpHubContext());

        for (int i = 0; i < 6; i++)
        {
            await svc.PollOnceAsync(CancellationToken.None);
        }

        var status = svc.GetStatus();
        Assert.False(status.LoopBreakerTripped);
        Assert.Equal(0, status.RecentCrashCount);
        Assert.Equal(0, status.ConsecutiveFailures);
        Assert.NotNull(status.Snapshot);
        Assert.Equal("Clearfell", status.Snapshot!.AreaName);
        Assert.DoesNotContain("StartBot", mcp.CallOrder);
        Assert.DoesNotContain("Stop:DreamPoeBot", procs.Calls);
    }

    [Fact]
    public async Task SupervisorHostedService_SkipsRecoveryWhileControlTransitionInFlight_PreventingFalseCrashLoop()
    {
        var cfg = CreateTestConfig();
        var procs = new FakeProcessRunner();
        procs.Running.Add("PathOfExile");
        procs.Running.Add("DreamPoeBot");
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        procs.StopOrKillGate = gate;

        var mcp = new SequenceMcpClient(null, null, null, null, null);
        var lifecycle = new ProcessLifecycleManager(cfg, procs, mcp);
        var svc = new SupervisorHostedService(cfg, lifecycle, mcp, new NoOpHubContext());

        // Start a manual restart-dpb2 that blocks inside _controlLock while DPB2 is transitioning.
        var restartTask = svc.ExecuteControlAsync("restart-dpb2", CancellationToken.None);

        // Concurrent polls seeing null snapshots / stopped DPB2 must NOT trip the crash loop breaker.
        for (int i = 0; i < 5; i++)
        {
            await svc.PollOnceAsync(CancellationToken.None);
        }

        var midStatus = svc.GetStatus();
        Assert.False(midStatus.LoopBreakerTripped);
        Assert.Equal(0, midStatus.RecentCrashCount);
        Assert.Equal(0, midStatus.ConsecutiveFailures);

        gate.SetResult(true);
        await restartTask;

        var endStatus = svc.GetStatus();
        Assert.False(endStatus.LoopBreakerTripped);
        Assert.Equal(0, endStatus.RecentCrashCount);
    }
}
