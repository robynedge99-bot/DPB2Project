using Dpb2Supervisor.Core.Models;

namespace Dpb2Supervisor.Core.Lifecycle;

/// <summary>
/// Orchestrates zero-restart DPB2 hot-reload for a slot while keeping PathOfExile.exe running.
/// Enforces the <c>JsonSettings</c> flush-on-exit rule (edits occur only while DPB2 is exited)
/// and omits <c>--nocompile</c> whenever code artifacts have changed.
/// </summary>
public sealed class HotReloadCoordinator
{
    public async Task<HotReloadResult> HotReloadDpb2Async(
        SlotRuntimeContext context,
        bool codeChanged = true,
        Func<CancellationToken, Task>? applyWhileStoppedAsync = null,
        TimeSpan? healthTimeout = null,
        TimeSpan? pollInterval = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        bool poeAliveBefore = await context.IsPoe2AliveAsync(ct).ConfigureAwait(false);
        string originalArgs = context.Config.Dpb2CliArguments;

        try
        {
            // 1-2. Stop bot and exit DPB2 cleanly WITHOUT stopping PoE2.
            await context.StopDpb2Async(gracefulWaitMs: 5000, ct).ConfigureAwait(false);

            // 3. Apply JsonSettings/DLL/artifact edits ONLY while DPB2 is fully exited.
            if (applyWhileStoppedAsync is not null)
            {
                await applyWhileStoppedAsync(ct).ConfigureAwait(false);
            }

            // 4. Omit --nocompile when code changed so DPB2 recompiles updated DLL/CS files.
            if (codeChanged)
            {
                context.Config.Dpb2CliArguments = RemoveFlag(originalArgs, "--nocompile");
            }

            // 5. Re-launch DPB2 attached to the existing PoE2 process.
            await context.LaunchDpb2Async(ct).ConfigureAwait(false);

            // 6. Wait for DPBMcpEval /health to report InGame + HookEnabled.
            var timeout = healthTimeout ?? TimeSpan.FromSeconds(25);
            var interval = pollInterval ?? TimeSpan.FromMilliseconds(500);
            var deadline = DateTimeOffset.UtcNow + timeout;

            HealthSnapshot? health = null;
            while (DateTimeOffset.UtcNow < deadline)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    health = await context.McpClient.GetHealthAsync(ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    health = null;
                }

                if (health is { InGame: true, ProcessHookEnabled: true })
                {
                    context.LastHealth = health;
                    context.LastHealthUtc = DateTimeOffset.UtcNow;
                    if (!health.BotRunning)
                    {
                        await context.McpClient.StartBotAsync(ct).ConfigureAwait(false);
                    }

                    return new HotReloadResult(
                        context.Config.SlotId,
                        Success: true,
                        Poe2UptimePreserved: poeAliveBefore,
                        RequiresFullRestart: false,
                        Message: "Zero-restart DPB2 hot-reload completed cleanly.");
                }

                await Task.Delay(interval, ct).ConfigureAwait(false);
            }

            return new HotReloadResult(
                context.Config.SlotId,
                Success: false,
                Poe2UptimePreserved: poeAliveBefore,
                RequiresFullRestart: true,
                Message: "DPB2 relaunched but /health did not reach InGame + ProcessHookEnabled before timeout; escalate to full restart.");
        }
        finally
        {
            context.Config.Dpb2CliArguments = originalArgs;
        }
    }

    public static string RemoveFlag(string arguments, string flag)
    {
        if (string.IsNullOrWhiteSpace(arguments) || string.IsNullOrWhiteSpace(flag))
            return arguments ?? string.Empty;

        var tokens = arguments
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(t => !string.Equals(t, flag, StringComparison.OrdinalIgnoreCase));

        return string.Join(' ', tokens);
    }
}

public sealed record HotReloadResult(
    string SlotId,
    bool Success,
    bool Poe2UptimePreserved,
    bool RequiresFullRestart,
    string Message);
