namespace Dpb2Supervisor.Core.Isolation;

/// <summary>
/// Manages per-slot Windows Job Objects for process-tree containment, CPU affinity, EcoQoS, and optional memory caps.
/// </summary>
public interface IJobObjectController : IDisposable
{
    void EnsureSlotJob(string slotId, long memoryLimitMiB = 0, ulong cpuAffinityMask = 0);
    bool AssignProcess(string slotId, int processId);
    bool SetCpuAffinity(int processId, ulong affinityMask);
    bool SetEcoQoS(int processId, bool enabled);
    bool TerminateSlotJob(string slotId, uint exitCode = 1);
    void ReleaseSlotJob(string slotId);
}
