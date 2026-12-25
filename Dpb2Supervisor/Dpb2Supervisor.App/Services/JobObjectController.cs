using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Dpb2Supervisor.Core.Isolation;
using Microsoft.Extensions.Logging;

namespace Dpb2Supervisor.App.Services;

/// <summary>
/// Windows Job Object + CPU affinity + EcoQoS controller implementing <see cref="IJobObjectController"/>.
/// Uses <c>JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE</c> so orphaned child processes terminate cleanly if the orchestrator exits.
/// </summary>
public sealed class JobObjectController : IJobObjectController
{
    private readonly ConcurrentDictionary<string, IntPtr> _slotJobs = new(StringComparer.OrdinalIgnoreCase);
    private readonly ILogger<JobObjectController>? _logger;
    private bool _disposed;

    public JobObjectController(ILogger<JobObjectController>? logger = null)
    {
        _logger = logger;
    }

    public void EnsureSlotJob(string slotId, long memoryLimitMiB = 0, ulong cpuAffinityMask = 0)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (string.IsNullOrWhiteSpace(slotId))
            throw new ArgumentException("SlotId must not be empty.", nameof(slotId));

        _slotJobs.GetOrAdd(slotId, _ => CreateConfiguredJob(slotId, memoryLimitMiB, cpuAffinityMask));
    }

    private IntPtr CreateConfiguredJob(string slotId, long memoryLimitMiB, ulong cpuAffinityMask)
    {
        IntPtr job = CreateJobObjectW(IntPtr.Zero, null);
        if (job == IntPtr.Zero)
        {
            int err = Marshal.GetLastWin32Error();
            _logger?.LogWarning("CreateJobObjectW failed for slot {SlotId} (Win32 {Error}).", slotId, err);
            return IntPtr.Zero;
        }

        uint limitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
        if (memoryLimitMiB > 0)
        {
            limitFlags |= JOB_OBJECT_LIMIT_JOB_MEMORY;
        }

        if (cpuAffinityMask != 0)
        {
            limitFlags |= JOB_OBJECT_LIMIT_AFFINITY;
        }

        var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            BasicLimitInformation = new JOBOBJECT_BASIC_LIMIT_INFORMATION
            {
                LimitFlags = limitFlags,
                Affinity = new UIntPtr(cpuAffinityMask)
            },
            JobMemoryLimit = memoryLimitMiB > 0
                ? new UIntPtr((ulong)memoryLimitMiB * 1024UL * 1024UL)
                : UIntPtr.Zero
        };

        int size = Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>();
        IntPtr ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(info, ptr, false);
            if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, ptr, (uint)size))
            {
                int err = Marshal.GetLastWin32Error();
                _logger?.LogWarning("SetInformationJobObject failed for slot {SlotId} (Win32 {Error}).", slotId, err);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }

        return job;
    }

    public bool AssignProcess(string slotId, int processId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_slotJobs.TryGetValue(slotId, out IntPtr job) || job == IntPtr.Zero)
        {
            return false;
        }

        IntPtr hProc = OpenProcess(PROCESS_SET_QUOTA | PROCESS_TERMINATE, bInheritHandle: false, processId);
        if (hProc == IntPtr.Zero)
        {
            int err = Marshal.GetLastWin32Error();
            _logger?.LogWarning("OpenProcess failed for PID {Pid} in slot {SlotId} (Win32 {Error}).", processId, slotId, err);
            return false;
        }

        try
        {
            bool ok = AssignProcessToJobObject(job, hProc);
            if (!ok)
            {
                int err = Marshal.GetLastWin32Error();
                _logger?.LogWarning("AssignProcessToJobObject failed for PID {Pid} in slot {SlotId} (Win32 {Error}).", processId, slotId, err);
            }
            return ok;
        }
        finally
        {
            CloseHandle(hProc);
        }
    }

    public bool SetCpuAffinity(int processId, ulong affinityMask)
    {
        if (affinityMask == 0)
            return true;

        try
        {
            using var proc = Process.GetProcessById(processId);
            proc.ProcessorAffinity = new IntPtr(unchecked((long)affinityMask));
            return true;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Failed to set CPU affinity 0x{Mask:X} on PID {Pid}.", affinityMask, processId);
            return false;
        }
    }

    public bool SetEcoQoS(int processId, bool enabled)
    {
        IntPtr hProc = OpenProcess(PROCESS_SET_INFORMATION, bInheritHandle: false, processId);
        if (hProc == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            var state = new PROCESS_POWER_THROTTLING_STATE
            {
                Version = PROCESS_POWER_THROTTLING_CURRENT_VERSION,
                ControlMask = PROCESS_POWER_THROTTLING_EXECUTION_SPEED,
                StateMask = enabled ? PROCESS_POWER_THROTTLING_EXECUTION_SPEED : 0
            };

            return SetProcessInformation(
                hProc,
                ProcessPowerThrottling,
                ref state,
                (uint)Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>());
        }
        finally
        {
            CloseHandle(hProc);
        }
    }

    public bool TerminateSlotJob(string slotId, uint exitCode = 1)
    {
        if (!_slotJobs.TryGetValue(slotId, out IntPtr job) || job == IntPtr.Zero)
        {
            return false;
        }

        return TerminateJobObject(job, exitCode);
    }

    public void ReleaseSlotJob(string slotId)
    {
        if (_slotJobs.TryRemove(slotId, out IntPtr job) && job != IntPtr.Zero)
        {
            CloseHandle(job);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        foreach (string key in _slotJobs.Keys)
        {
            ReleaseSlotJob(key);
        }
    }

    private const int JobObjectExtendedLimitInformation = 9;
    private const uint JOB_OBJECT_LIMIT_AFFINITY = 0x00000010;
    private const uint JOB_OBJECT_LIMIT_JOB_MEMORY = 0x00000200;
    private const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x00002000;

    private const uint PROCESS_TERMINATE = 0x0001;
    private const uint PROCESS_SET_QUOTA = 0x0100;
    private const uint PROCESS_SET_INFORMATION = 0x0200;

    private const int ProcessPowerThrottling = 4;
    private const uint PROCESS_POWER_THROTTLING_CURRENT_VERSION = 1;
    private const uint PROCESS_POWER_THROTTLING_EXECUTION_SPEED = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IO_COUNTERS
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
        public IO_COUNTERS IoInfo;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryUsed;
        public UIntPtr PeakJobMemoryUsed;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_POWER_THROTTLING_STATE
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateJobObjectW(IntPtr lpJobAttributes, string? lpName);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(IntPtr hJob, int jobObjectInfoClass, IntPtr lpJobObjectInfo, uint cbJobObjectInfoLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateJobObject(IntPtr hJob, uint uExitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessInformation(IntPtr hProcess, int processInformationClass, ref PROCESS_POWER_THROTTLING_STATE processInformation, uint processInformationSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);
}
