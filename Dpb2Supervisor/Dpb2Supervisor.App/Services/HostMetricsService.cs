using System;
using System.Runtime.InteropServices;
using Dpb2Supervisor.Core.Resources;

namespace Dpb2Supervisor.App.Services;

/// <summary>
/// Captures live Windows host memory and commit charge telemetry via <c>GlobalMemoryStatusEx</c>.
/// </summary>
public sealed class HostMetricsService
{
    public HostResourceSnapshot Capture()
    {
        var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (GlobalMemoryStatusEx(ref status))
        {
            long totalPhysMiB = (long)(status.ullTotalPhys / (1024UL * 1024UL));
            long availPhysMiB = (long)(status.ullAvailPhys / (1024UL * 1024UL));
            long commitLimitMiB = (long)(status.ullTotalPageFile / (1024UL * 1024UL));
            long commitAvailMiB = (long)(status.ullAvailPageFile / (1024UL * 1024UL));
            long commitUsedMiB = Math.Max(0, commitLimitMiB - commitAvailMiB);

            return new HostResourceSnapshot(
                TotalPhysicalRamMiB: totalPhysMiB,
                FreePhysicalRamMiB: availPhysMiB,
                CommitTotalMiB: commitUsedMiB,
                CommitLimitMiB: commitLimitMiB,
                DedicatedVramUsedGiB: 0,
                DedicatedVramTotalGiB: 0,
                CapturedAtUtc: DateTimeOffset.UtcNow);
        }

        return new HostResourceSnapshot(0, 0, 0, 0, 0, 0, DateTimeOffset.UtcNow);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);
}
