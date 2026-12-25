using Dpb2Supervisor.Core.Models;

namespace Dpb2Supervisor.Core.Isolation;

/// <summary>
/// Parameters required to launch a slot-owned process inside an isolation backend.
/// </summary>
public sealed record IsolationLaunchRequest(
    SlotConfig Slot,
    string ExePath,
    string WorkingDirectory,
    string Arguments,
    bool IsDpb2Process);

/// <summary>
/// Handle representing a process launched and tracked by an <see cref="IIsolationBackend"/>.
/// </summary>
public sealed class IsolationHandle : IDisposable
{
    private Action? _onDispose;

    public string SlotId { get; }
    public int ProcessId { get; }
    public string ProcessName { get; }
    public string ExePath { get; }
    public bool IsDpb2Process { get; }
    public DateTimeOffset StartedAtUtc { get; }

    public IsolationHandle(
        string slotId,
        int processId,
        string processName,
        string exePath,
        bool isDpb2Process,
        Action? onDispose = null)
    {
        SlotId = slotId;
        ProcessId = processId;
        ProcessName = processName;
        ExePath = exePath;
        IsDpb2Process = isDpb2Process;
        StartedAtUtc = DateTimeOffset.UtcNow;
        _onDispose = onDispose;
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref _onDispose, null)?.Invoke();
    }
}

/// <summary>
/// Abstraction over client isolation strategies (Direct NTFS + Job Objects, ExternalDirectAdapter, etc.).
/// </summary>
public interface IIsolationBackend
{
    SlotIsolationMode Mode { get; }
    Task<IsolationHandle> LaunchAsync(IsolationLaunchRequest request, CancellationToken ct = default);
    Task<bool> IsProcessAliveAsync(IsolationHandle? handle, CancellationToken ct = default);
    Task StopAsync(IsolationHandle? handle, int gracefulWaitMs = 5000, CancellationToken ct = default);
}
