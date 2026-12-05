using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Dpb2Supervisor.Core.Lifecycle;

namespace Dpb2Supervisor.App.Services;

public sealed class WindowsProcessRunner : IProcessRunner
{
    public bool IsRunning(string processName)
    {
        var procs = Process.GetProcessesByName(processName);
        foreach (var p in procs)
        {
            p.Dispose();
        }
        return procs.Length > 0;
    }

    public void Start(string exePath, string workingDirectory, string arguments)
    {
        if (!File.Exists(exePath))
        {
            throw new FileNotFoundException($"Executable not found: {exePath}", exePath);
        }

        string procName = Path.GetFileNameWithoutExtension(exePath);
        if (IsRunning(procName))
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
        Process.Start(psi);
    }

    public async Task StopOrKillAsync(string processName, int gracefulWaitMs = 5000, CancellationToken ct = default)
    {
        var procs = Process.GetProcessesByName(processName);
        foreach (var proc in procs)
        {
            try
            {
                if (proc.HasExited)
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
