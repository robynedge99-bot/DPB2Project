using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Dpb2Supervisor.Core.Lifecycle;

namespace Dpb2Supervisor.App.Services;

public sealed class WindowsProcessRunner : IProcessRunner
{
    private readonly object _ownedLock = new();
    private readonly HashSet<int> _ownedPids = new();

    public static bool IsExcludedParentProcessName(string? parentProcessName)
    {
        if (string.IsNullOrWhiteSpace(parentProcessName))
        {
            return false;
        }

        string name = Path.GetFileNameWithoutExtension(parentProcessName.Trim());
        return string.Equals(name, "MultiABF", StringComparison.OrdinalIgnoreCase);
    }

    public static bool ShouldIgnoreProcessForPathMatch(
        string? actualExePath,
        string? expectedExePath,
        string? parentProcessName,
        bool isOwnedPid)
    {
        if (isOwnedPid)
        {
            return false;
        }

        if (IsExcludedParentProcessName(parentProcessName))
        {
            return true;
        }

        return !MatchesNormalizedPath(actualExePath, expectedExePath);
    }

    public bool IsRunning(string processName) => IsRunning(processName, expectedExePath: null);

    public bool IsRunning(string processName, string? expectedExePath)
    {
        var procs = Process.GetProcessesByName(processName);
        bool found = false;
        foreach (var p in procs)
        {
            try
            {
                if (!found && MatchesExpectedExePath(p, expectedExePath))
                {
                    found = true;
                }
            }
            finally
            {
                p.Dispose();
            }
        }
        return found;
    }

    public static bool MatchesNormalizedPath(string? actualExePath, string? expectedExePath)
    {
        if (string.IsNullOrWhiteSpace(expectedExePath))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(actualExePath))
        {
            return false;
        }

        try
        {
            string actualFull = Path.GetFullPath(actualExePath);
            string expectedFull = Path.GetFullPath(expectedExePath);
            return string.Equals(actualFull, expectedFull, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return string.Equals(actualExePath, expectedExePath, StringComparison.OrdinalIgnoreCase);
        }
    }

    private bool IsOwnedPid(int pid)
    {
        lock (_ownedLock)
        {
            return _ownedPids.Contains(pid);
        }
    }

    private bool MatchesExpectedExePath(Process proc, string? expectedExePath)
    {
        if (string.IsNullOrWhiteSpace(expectedExePath))
        {
            return true;
        }

        bool isOwned = IsOwnedPid(proc.Id);
        if (isOwned)
        {
            return true;
        }

        string? parentName = TryGetParentProcessName(proc.Id);
        string? actualPath = null;
        try
        {
            actualPath = proc.MainModule?.FileName;
        }
        catch
        {
            // Access denied / exited / separate elevated or MultiABF user session.
            return false;
        }

        return !ShouldIgnoreProcessForPathMatch(actualPath, expectedExePath, parentName, isOwnedPid: false);
    }

    private static string? TryGetParentProcessName(int processId)
    {
        try
        {
            int parentPid = TryGetParentProcessId(processId);
            if (parentPid <= 0)
            {
                return null;
            }

            using var parent = Process.GetProcessById(parentPid);
            return parent.ProcessName;
        }
        catch
        {
            return null;
        }
    }

    private static int TryGetParentProcessId(int processId)
    {
        IntPtr snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if (snapshot == IntPtr.Zero || snapshot == INVALID_HANDLE_VALUE)
        {
            return -1;
        }

        try
        {
            var entry = new PROCESSENTRY32 { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32>() };
            if (!Process32First(snapshot, ref entry))
            {
                return -1;
            }

            do
            {
                if (entry.th32ProcessID == (uint)processId)
                {
                    return unchecked((int)entry.th32ParentProcessID);
                }
            }
            while (Process32Next(snapshot, ref entry));
        }
        finally
        {
            CloseHandle(snapshot);
        }

        return -1;
    }

    private const uint TH32CS_SNAPPROCESS = 0x00000002;
    private static readonly IntPtr INVALID_HANDLE_VALUE = new(-1);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct PROCESSENTRY32
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern bool Process32First(IntPtr hSnapshot, ref PROCESSENTRY32 lppe);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern bool Process32Next(IntPtr hSnapshot, ref PROCESSENTRY32 lppe);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    public void Start(string exePath, string workingDirectory, string arguments)
    {
        if (!File.Exists(exePath))
        {
            throw new FileNotFoundException($"Executable not found: {exePath}", exePath);
        }

        string procName = Path.GetFileNameWithoutExtension(exePath);
        if (IsRunning(procName, exePath))
        {
            return;
        }

        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            WorkingDirectory = string.IsNullOrWhiteSpace(workingDirectory)
                ? Path.GetDirectoryName(exePath) ?? string.Empty
                : workingDirectory,
            Arguments = arguments,
            UseShellExecute = true
        };
        var started = Process.Start(psi);
        if (started != null)
        {
            try
            {
                lock (_ownedLock)
                {
                    _ownedPids.Add(started.Id);
                }
            }
            finally
            {
                started.Dispose();
            }
        }
    }

    public Task StopOrKillAsync(string processName, int gracefulWaitMs = 5000, CancellationToken ct = default) =>
        StopOrKillAsync(processName, expectedExePath: null, gracefulWaitMs, ct);

    public async Task StopOrKillAsync(string processName, string? expectedExePath, int gracefulWaitMs = 5000, CancellationToken ct = default)
    {
        var procs = Process.GetProcessesByName(processName);
        foreach (var proc in procs)
        {
            try
            {
                if (proc.HasExited || !MatchesExpectedExePath(proc, expectedExePath))
                {
                    continue;
                }

                proc.CloseMainWindow();
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(gracefulWaitMs);
                try
                {
                    await proc.WaitForExitAsync(cts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    if (!proc.HasExited)
                    {
                        proc.Kill(entireProcessTree: true);
                    }
                }
                finally
                {
                    lock (_ownedLock)
                    {
                        _ownedPids.Remove(proc.Id);
                    }
                }
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                throw new InvalidOperationException($"Access denied stopping '{processName}' (PID {proc.Id}). Run Dpb2Supervisor as Administrator.", ex);
            }
            catch
            {
                // Process may have exited between checks.
            }
            finally
            {
                proc.Dispose();
            }
        }
    }
}
