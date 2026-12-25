using Dpb2Supervisor.Core.Isolation;
using Dpb2Supervisor.Core.Models;

namespace Dpb2Supervisor.Core.Lifecycle;

/// <summary>
/// Runtime state container and lifecycle coordinator for a single managed PoE2/DPB2 slot.
/// </summary>
public sealed class SlotRuntimeContext : IDisposable
{
    private readonly IIsolationBackend _backend;
    private readonly object _handleLock = new();
    private IsolationHandle? _poe2Handle;
    private IsolationHandle? _dpb2Handle;

    public SlotConfig Config { get; }
    public IMcpEvalClient McpClient { get; }
    public HealthSnapshot? LastHealth { get; set; }
    public DateTimeOffset? LastHealthUtc { get; set; }

    public int? Poe2Pid
    {
        get { lock (_handleLock) return _poe2Handle?.ProcessId; }
    }

    public int? Dpb2Pid
    {
        get { lock (_handleLock) return _dpb2Handle?.ProcessId; }
    }

    public SlotRuntimeContext(
        SlotConfig config,
        IMcpEvalClient mcpClient,
        IIsolationBackend backend)
    {
        Config = config ?? throw new ArgumentNullException(nameof(config));
        McpClient = mcpClient ?? throw new ArgumentNullException(nameof(mcpClient));
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
    }

    public async Task<bool> IsPoe2AliveAsync(CancellationToken ct = default)
    {
        IsolationHandle? handle;
        lock (_handleLock) handle = _poe2Handle;
        return await _backend.IsProcessAliveAsync(handle, ct).ConfigureAwait(false);
    }

    public async Task<bool> IsDpb2AliveAsync(CancellationToken ct = default)
    {
        IsolationHandle? handle;
        lock (_handleLock) handle = _dpb2Handle;
        return await _backend.IsProcessAliveAsync(handle, ct).ConfigureAwait(false);
    }

    public async Task<IsolationHandle> LaunchPoe2Async(CancellationToken ct = default)
    {
        string workDir = Path.GetDirectoryName(Config.Poe2ExePath) ?? string.Empty;
        var req = new IsolationLaunchRequest(
            Config,
            Config.Poe2ExePath,
            workDir,
            Config.Poe2LaunchArguments,
            IsDpb2Process: false);

        var handle = await _backend.LaunchAsync(req, ct).ConfigureAwait(false);
        lock (_handleLock)
        {
            _poe2Handle?.Dispose();
            _poe2Handle = handle;
        }
        return handle;
    }

    public async Task<IsolationHandle> LaunchDpb2Async(CancellationToken ct = default)
    {
        string dpbDir = Config.GetDpb2Dir();
        string dpbExe = Config.GetDpb2ExePath();
        string args = Config.Dpb2CliArguments;
        int? poePid = Poe2Pid;
        if (poePid is > 0 && !args.Contains("--pid:", StringComparison.OrdinalIgnoreCase))
        {
            args = string.IsNullOrWhiteSpace(args) ? $"--pid:{poePid}" : $"{args} --pid:{poePid}";
        }

        if (!args.Contains("--global_override:", StringComparison.OrdinalIgnoreCase))
        {
            string overrideFile = $"{Config.SlotId}.json";
            args = string.IsNullOrWhiteSpace(args) ? $"--global_override:{overrideFile}" : $"{args} --global_override:{overrideFile}";
        }

        var req = new IsolationLaunchRequest(
            Config,
            dpbExe,
            dpbDir,
            args,
            IsDpb2Process: true);

        var handle = await _backend.LaunchAsync(req, ct).ConfigureAwait(false);
        lock (_handleLock)
        {
            _dpb2Handle?.Dispose();
            _dpb2Handle = handle;
        }
        return handle;
    }

    public async Task StopDpb2Async(int gracefulWaitMs = 5000, CancellationToken ct = default)
    {
        IsolationHandle? handle;
        lock (_handleLock)
        {
            handle = _dpb2Handle;
            _dpb2Handle = null;
        }

        if (handle is not null)
        {
            try
            {
                await McpClient.StopBotAsync(ct).ConfigureAwait(false);
            }
            catch
            {
                // Best-effort graceful stop before OS termination.
            }

            await _backend.StopAsync(handle, gracefulWaitMs, ct).ConfigureAwait(false);
            handle.Dispose();
        }
    }

    public async Task StopPoe2Async(int gracefulWaitMs = 5000, CancellationToken ct = default)
    {
        IsolationHandle? handle;
        lock (_handleLock)
        {
            handle = _poe2Handle;
            _poe2Handle = null;
        }

        if (handle is not null)
        {
            await _backend.StopAsync(handle, gracefulWaitMs, ct).ConfigureAwait(false);
            handle.Dispose();
        }
    }

    public async Task StopAllAsync(int gracefulWaitMs = 5000, CancellationToken ct = default)
    {
        await StopDpb2Async(gracefulWaitMs, ct).ConfigureAwait(false);
        await StopPoe2Async(gracefulWaitMs, ct).ConfigureAwait(false);
    }

    public void Dispose()
    {
        lock (_handleLock)
        {
            _dpb2Handle?.Dispose();
            _dpb2Handle = null;
            _poe2Handle?.Dispose();
            _poe2Handle = null;
        }
    }
}
