using System.Threading;
using System.Threading.Tasks;

namespace Dpb2Supervisor.Core.Lifecycle;

/// <summary>
/// Abstraction over OS process inspection, launching, and termination.
/// </summary>
public interface IProcessRunner
{
    bool IsRunning(string processName);
    void Start(string exePath, string workingDirectory, string arguments);
    Task StopOrKillAsync(string processName, int gracefulWaitMs = 5000, CancellationToken ct = default);
}
