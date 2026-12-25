using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using Dpb2Supervisor.Core.Models;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Dpb2Supervisor.App.Services;

/// <summary>
/// Automatically logs in and selects the configured <see cref="SlotConfig.CharacterName"/>
/// whenever a managed DPB2 slot is alive but not yet in-game (e.g., after launch or disconnect).
/// </summary>
public sealed class OrchestratorAutoLoginService : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan PerSlotCooldown = TimeSpan.FromSeconds(20);

    private readonly OrchestratorService _orchestrator;
    private readonly SlotCredentialStore _credentials;
    private readonly ILogger<OrchestratorAutoLoginService>? _logger;
    private readonly ConcurrentDictionary<string, DateTimeOffset> _lastAttemptUtc = new(StringComparer.OrdinalIgnoreCase);

    public OrchestratorAutoLoginService(
        OrchestratorService orchestrator,
        SlotCredentialStore credentials,
        ILogger<OrchestratorAutoLoginService>? logger = null)
    {
        _orchestrator = orchestrator ?? throw new ArgumentNullException(nameof(orchestrator));
        _credentials = credentials ?? throw new ArgumentNullException(nameof(credentials));
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await TickAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "OrchestratorAutoLoginService tick failed.");
            }

            try
            {
                await Task.Delay(PollInterval, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    internal async Task TickAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var slot in _orchestrator.ListSlots())
        {
            if (!slot.Enabled)
                continue;

            bool hasAccount = !string.IsNullOrWhiteSpace(slot.AccountLabel) && _credentials.HasPassword(slot.SlotId);
            bool hasChar = !string.IsNullOrWhiteSpace(slot.CharacterName);
            if (!hasAccount && !hasChar)
                continue;

            var ctx = _orchestrator.GetOrCreateContext(slot.SlotId);
            if (!await ctx.IsDpb2AliveAsync(ct).ConfigureAwait(false))
                continue;

            var health = await ctx.McpClient.GetHealthAsync(ct).ConfigureAwait(false);
            if (health is null || health.InGame || health.IsAreaLoadingStateActive || health.IsLoadingStateActive)
                continue;

            if (_lastAttemptUtc.TryGetValue(slot.SlotId, out var last) && (now - last) < PerSlotCooldown)
                continue;

            _lastAttemptUtc[slot.SlotId] = now;
            string? password = _credentials.TryLoadPassword(slot.SlotId);
            bool ok = await ctx.McpClient.RecoverFromMenuAsync(
                slot.AccountLabel,
                password,
                slot.CharacterName,
                ct).ConfigureAwait(false);

            _logger?.LogInformation(
                "Auto-login attempt for slot {SlotId} (char={CharName}, usedCreds={UsedCreds}) => {Ok}",
                slot.SlotId,
                slot.CharacterName,
                !string.IsNullOrEmpty(password),
                ok);
        }
    }
}
