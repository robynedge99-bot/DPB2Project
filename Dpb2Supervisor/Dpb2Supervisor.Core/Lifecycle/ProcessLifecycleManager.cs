using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Dpb2Supervisor.Core.Models;

namespace Dpb2Supervisor.Core.Lifecycle;

/// <summary>
/// Orchestrates graceful start, stop, DPB2-only restart, and full PoE2 + DPB2 restarts.
/// </summary>
public sealed class ProcessLifecycleManager
{
    private readonly SupervisorConfig _config;
    private readonly IProcessRunner _processes;
    private readonly IMcpEvalClient _mcp;

    public ProcessLifecycleManager(
        SupervisorConfig config,
        IProcessRunner processes,
        IMcpEvalClient mcp)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _processes = processes ?? throw new ArgumentNullException(nameof(processes));
        _mcp = mcp ?? throw new ArgumentNullException(nameof(mcp));
    }

    private string GetDpb2ExePath() =>
        string.IsNullOrWhiteSpace(_config.Dpb2Dir) || string.IsNullOrWhiteSpace(_config.Dpb2ExeName)
            ? string.Empty
            : Path.Combine(_config.Dpb2Dir, _config.Dpb2ExeName);

    public bool IsPoeRunning() => _processes.IsRunning(_config.Poe2ProcessName, _config.Poe2ExePath);

    public bool IsDpbRunning() =>
        _processes.IsRunning(Path.GetFileNameWithoutExtension(_config.Dpb2ExeName), GetDpb2ExePath());

    public bool IsPobReduxRunning() => _processes.IsRunning("pob-redux");

    public bool IsMarketAppRunning()
    {
        string procName = !string.IsNullOrWhiteSpace(_config.MarketAppExePath)
            ? Path.GetFileNameWithoutExtension(_config.MarketAppExePath)
            : "ForbiddenRitesMarketApp";
        return _processes.IsRunning(procName, _config.MarketAppExePath);
    }

    public bool IsConflictingExternalCrafterRunning() =>
        _processes.IsRunning("EconCrafter");

    private void EnsureNoConflictingExternalCrafter()
    {
        if (IsConflictingExternalCrafterRunning())
        {
            throw new InvalidOperationException(
                "Refusing to launch DreamPoeBot.exe while EconCrafter.exe is running (Win32 SendInput / SoftMagic input-hook collision hazard). Close EconCrafter.exe first.");
        }
    }

    public Task<bool> StartBotAsync(CancellationToken ct = default) =>
        _mcp.StartBotAsync(ct);

    public Task<bool> StopBotAsync(CancellationToken ct = default) =>
        _mcp.StopBotAsync(ct);

    private static readonly TimeSpan DefaultSoftStopTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan DefaultSoftStopPollInterval = TimeSpan.FromMilliseconds(150);

    public Task SoftRestartBotAsync(CancellationToken ct = default) =>
        SoftRestartBotAsync(DefaultSoftStopTimeout, DefaultSoftStopPollInterval, ct);

    public async Task SoftRestartBotAsync(
        TimeSpan stopTimeout,
        TimeSpan pollInterval,
        CancellationToken ct = default)
    {
        await _mcp.StopBotAsync(ct).ConfigureAwait(false);

        var timeout = stopTimeout < TimeSpan.Zero ? TimeSpan.Zero : stopTimeout;
        var interval = pollInterval <= TimeSpan.Zero ? TimeSpan.FromMilliseconds(50) : pollInterval;
        var sw = Stopwatch.StartNew();

        while (true)
        {
            ct.ThrowIfCancellationRequested();

            HealthSnapshot? health = null;
            try
            {
                health = await _mcp.GetHealthAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                health = null;
            }

            if (health is { BotRunning: false })
            {
                break;
            }

            var remaining = timeout - sw.Elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                break;
            }

            var delay = remaining < interval ? remaining : interval;
            await Task.Delay(delay, ct).ConfigureAwait(false);
        }

        await _mcp.StartBotAsync(ct).ConfigureAwait(false);
    }

    public async Task RestartDpb2Async(CancellationToken ct = default)
    {
        EnsureNoConflictingExternalCrafter();
        string dpbProcName = Path.GetFileNameWithoutExtension(_config.Dpb2ExeName);
        string dpbExePath = GetDpb2ExePath();
        if (_processes.IsRunning(dpbProcName, dpbExePath))
        {
            await _mcp.StopBotAsync(ct).ConfigureAwait(false);
            await _processes.StopOrKillAsync(dpbProcName, dpbExePath, 5000, ct).ConfigureAwait(false);
            await Task.Delay(1000, ct).ConfigureAwait(false);
        }

        await WaitForDreamUpdateMaintenanceLockClearAsync(ct).ConfigureAwait(false);
        _processes.Start(dpbExePath, _config.Dpb2Dir, _config.Dpb2CliArguments);

        EnsureMarketAppRunning();
    }

    private async Task WaitForDreamUpdateMaintenanceLockClearAsync(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_config.Dpb2Dir))
        {
            return;
        }

        string lockPath = Path.Combine(_config.Dpb2Dir, ".dreamupdate", "maintenance.lock");
        for (int i = 0; i < 12 && File.Exists(lockPath); i++)
        {
            await Task.Delay(250, ct).ConfigureAwait(false);
        }
    }

    public async Task RestartAllAsync(CancellationToken ct = default)
    {
        EnsureNoConflictingExternalCrafter();
        string dpbProcName = Path.GetFileNameWithoutExtension(_config.Dpb2ExeName);
        string dpbExePath = GetDpb2ExePath();
        if (_processes.IsRunning(dpbProcName, dpbExePath))
        {
            await _mcp.StopBotAsync(ct).ConfigureAwait(false);
            await _processes.StopOrKillAsync(dpbProcName, dpbExePath, 5000, ct).ConfigureAwait(false);
        }

        if (_processes.IsRunning(_config.Poe2ProcessName, _config.Poe2ExePath))
        {
            await _processes.StopOrKillAsync(_config.Poe2ProcessName, _config.Poe2ExePath, 5000, ct).ConfigureAwait(false);
            await Task.Delay(2000, ct).ConfigureAwait(false);
        }

        string poeDir = Path.GetDirectoryName(_config.Poe2ExePath) ?? string.Empty;
        _processes.Start(_config.Poe2ExePath, poeDir, string.Empty);

        // Give PathOfExile.exe time to initialize its window before DPB2 attaches.
        int attachDelaySec = Math.Clamp(_config.Poe2ToDpb2AttachDelaySeconds, 0, 120);
        if (attachDelaySec > 0)
        {
            await Task.Delay(TimeSpan.FromSeconds(attachDelaySec), ct).ConfigureAwait(false);
        }

        await WaitForDreamUpdateMaintenanceLockClearAsync(ct).ConfigureAwait(false);
        _processes.Start(dpbExePath, _config.Dpb2Dir, _config.Dpb2CliArguments);

        EnsureMarketAppRunning();
    }

    public void EnsureMarketAppRunning()
    {
        if (!_config.AutoLaunchMarketApp)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(_config.MarketAppExePath) || !File.Exists(_config.MarketAppExePath))
        {
            return;
        }

        string procName = Path.GetFileNameWithoutExtension(_config.MarketAppExePath);
        if (_processes.IsRunning(procName, _config.MarketAppExePath))
        {
            return;
        }

        string workDir = Path.GetDirectoryName(_config.MarketAppExePath) ?? string.Empty;
        _processes.Start(_config.MarketAppExePath, workDir, string.Empty);
    }

    public async Task StopAllAsync(CancellationToken ct = default)
    {
        string dpbProcName = Path.GetFileNameWithoutExtension(_config.Dpb2ExeName);
        string dpbExePath = GetDpb2ExePath();
        if (_processes.IsRunning(dpbProcName, dpbExePath))
        {
            await _mcp.StopBotAsync(ct).ConfigureAwait(false);
            await _processes.StopOrKillAsync(dpbProcName, dpbExePath, 5000, ct).ConfigureAwait(false);
        }

        if (_processes.IsRunning(_config.Poe2ProcessName, _config.Poe2ExePath))
        {
            await _processes.StopOrKillAsync(_config.Poe2ProcessName, _config.Poe2ExePath, 5000, ct).ConfigureAwait(false);
        }
    }
}
