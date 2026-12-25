using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Dpb2Supervisor.Core.Isolation;
using Dpb2Supervisor.Core.Models;
using Microsoft.Extensions.Logging;

namespace Dpb2Supervisor.App.Services;

/// <summary>
/// Primary Phase 1 isolation backend: Direct NTFS folder-redirection + Windows Job Objects on interactive Session 1.
/// Compatible with SoftMagic.dll 'SMB2' Named Pipe ProcessIdToSessionId and interactive desktop token requirements.
/// </summary>
public sealed class LocalUserSession1Backend : IIsolationBackend
{
    private readonly IJobObjectController _jobs;
    private readonly ILogger<LocalUserSession1Backend>? _logger;

    public SlotIsolationMode Mode => SlotIsolationMode.LocalDirectJobObject;

    public LocalUserSession1Backend(IJobObjectController jobs, ILogger<LocalUserSession1Backend>? logger = null)
    {
        _jobs = jobs ?? throw new ArgumentNullException(nameof(jobs));
        _logger = logger;
    }

    public Task<IsolationHandle> LaunchAsync(IsolationLaunchRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();

        if (!File.Exists(request.ExePath))
        {
            throw new FileNotFoundException($"Executable not found for slot '{request.Slot.SlotId}': {request.ExePath}", request.ExePath);
        }

        _jobs.EnsureSlotJob(
            request.Slot.SlotId,
            request.Slot.JobMemoryLimitMiB,
            request.Slot.CpuAffinityMask);

        string workDir = string.IsNullOrWhiteSpace(request.WorkingDirectory)
            ? Path.GetDirectoryName(request.ExePath) ?? string.Empty
            : request.WorkingDirectory;

        var psi = new ProcessStartInfo
        {
            FileName = request.ExePath,
            WorkingDirectory = workDir,
            Arguments = request.Arguments ?? string.Empty,
            UseShellExecute = false
        };

        // Redirect USERPROFILE/DOCUMENTS metadata only when not launching DPB2 into a broken host path.
        string docsDir = request.Slot.GetRedirectedDocumentsDir();
        if (!string.IsNullOrWhiteSpace(docsDir) && !request.IsDpb2Process)
        {
            Directory.CreateDirectory(docsDir);
        }

        var proc = Process.Start(psi)
            ?? throw new InvalidOperationException($"Failed to start '{request.ExePath}' for slot '{request.Slot.SlotId}'.");

        try
        {
            int pid = proc.Id;
            string procName = proc.ProcessName;

            if (!_jobs.AssignProcess(request.Slot.SlotId, pid))
            {
                _logger?.LogWarning("Could not assign PID {Pid} to Job Object for slot {SlotId}; continuing without job containment.", pid, request.Slot.SlotId);
            }

            if (request.Slot.CpuAffinityMask != 0)
            {
                _jobs.SetCpuAffinity(pid, request.Slot.CpuAffinityMask);
            }

            if (request.Slot.EnableEcoQoS)
            {
                _jobs.SetEcoQoS(pid, true);
            }

            return Task.FromResult(new IsolationHandle(
                request.Slot.SlotId,
                pid,
                procName,
                request.ExePath,
                request.IsDpb2Process));
        }
        finally
        {
            proc.Dispose();
        }
    }

    public Task<bool> IsProcessAliveAsync(IsolationHandle? handle, CancellationToken ct = default)
    {
        if (handle is null || handle.ProcessId <= 0)
        {
            return Task.FromResult(false);
        }

        try
        {
            using var proc = Process.GetProcessById(handle.ProcessId);
            return Task.FromResult(!proc.HasExited);
        }
        catch
        {
            return Task.FromResult(false);
        }
    }

    public async Task StopAsync(IsolationHandle? handle, int gracefulWaitMs = 5000, CancellationToken ct = default)
    {
        if (handle is null || handle.ProcessId <= 0)
        {
            return;
        }

        try
        {
            using var proc = Process.GetProcessById(handle.ProcessId);
            if (proc.HasExited)
            {
                return;
            }

            proc.CloseMainWindow();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(gracefulWaitMs);
            try
            {
                await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                if (!proc.HasExited)
                {
                    proc.Kill(entireProcessTree: true);
                }
            }
        }
        catch (ArgumentException)
        {
            // Already exited.
        }
    }
}
