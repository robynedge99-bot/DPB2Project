namespace Dpb2Supervisor.Core.Models;

/// <summary>
/// Validates multi-slot <see cref="OrchestratorConfig"/> invariants including unique non-reserved ports and slot IDs.
/// </summary>
public static class OrchestratorConfigValidator
{
    public static bool Validate(OrchestratorConfig? config, out IReadOnlyList<string> errors)
    {
        var err = new List<string>();
        if (config is null)
        {
            err.Add("OrchestratorConfig must not be null.");
            errors = err;
            return false;
        }

        if (config.SupervisorPort is < 1024 or > 65535)
            err.Add($"SupervisorPort ({config.SupervisorPort}) must be between 1024 and 65535.");

        if (config.PobReduxMcpPort is < 1024 or > 65535)
            err.Add($"PobReduxMcpPort ({config.PobReduxMcpPort}) must be between 1024 and 65535.");

        if (config.MarketAppProxyPort is < 1024 or > 65535)
            err.Add($"MarketAppProxyPort ({config.MarketAppProxyPort}) must be between 1024 and 65535.");

        if (config.PollIntervalSeconds <= 0)
            err.Add($"PollIntervalSeconds ({config.PollIntervalSeconds}) must be greater than 0.");

        if (config.StuckThresholdSeconds < 10)
            err.Add($"StuckThresholdSeconds ({config.StuckThresholdSeconds}) must be >= 10.");

        if (config.CombatStallSeconds < config.StuckThresholdSeconds)
            err.Add($"CombatStallSeconds ({config.CombatStallSeconds}) must be >= StuckThresholdSeconds ({config.StuckThresholdSeconds}).");

        if (config.TownIdleStallSeconds <= 0)
            err.Add($"TownIdleStallSeconds ({config.TownIdleStallSeconds}) must be greater than 0.");

        if (config.MapDeviceStallSeconds <= 0)
            err.Add($"MapDeviceStallSeconds ({config.MapDeviceStallSeconds}) must be greater than 0.");

        if (config.CursorStuckThresholdSeconds <= 0)
            err.Add($"CursorStuckThresholdSeconds ({config.CursorStuckThresholdSeconds}) must be greater than 0.");

        if (config.LoopBreakerWindowMinutes <= 0)
            err.Add($"LoopBreakerWindowMinutes ({config.LoopBreakerWindowMinutes}) must be greater than 0.");

        if (config.MaxCrashesInWindow <= 0)
            err.Add($"MaxCrashesInWindow ({config.MaxCrashesInWindow}) must be greater than 0.");

        if (config.MaxDeathsInWindow <= 0)
            err.Add($"MaxDeathsInWindow ({config.MaxDeathsInWindow}) must be greater than 0.");

        if (config.MaxConcurrentLaunches < 1)
            err.Add($"MaxConcurrentLaunches ({config.MaxConcurrentLaunches}) must be >= 1.");

        if (config.LaunchStaggerSeconds < 0 || config.LaunchStaggerSeconds > 300)
            err.Add($"LaunchStaggerSeconds ({config.LaunchStaggerSeconds}) must be between 0 and 300.");

        if (config.BackoffSeconds is null || config.BackoffSeconds.Length == 0 || config.BackoffSeconds.Any(v => v <= 0))
            err.Add("BackoffSeconds must contain at least one positive value.");

        var reservedPorts = new HashSet<int>
        {
            config.SupervisorPort,
            config.PobReduxMcpPort,
            config.MarketAppProxyPort
        };

        var seenSlotIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var usedPorts = new Dictionary<int, string>();

        if (config.Slots is null || config.Slots.Count == 0)
        {
            err.Add("OrchestratorConfig.Slots must contain at least one slot.");
        }
        else
        {
            foreach (var slot in config.Slots)
            {
                if (slot is null)
                {
                    err.Add("Slots must not contain null entries.");
                    continue;
                }

                if (string.IsNullOrWhiteSpace(slot.SlotId))
                {
                    err.Add("Every slot must have a non-empty SlotId.");
                }
                else if (!seenSlotIds.Add(slot.SlotId.Trim()))
                {
                    err.Add($"Duplicate SlotId '{slot.SlotId}'.");
                }

                if (string.IsNullOrWhiteSpace(slot.Poe2ProcessName))
                    err.Add($"Slot '{slot.SlotId}': Poe2ProcessName must not be empty.");

                if (string.IsNullOrWhiteSpace(slot.Dpb2ExeName))
                    err.Add($"Slot '{slot.SlotId}': Dpb2ExeName must not be empty.");

                if (slot.Poe2ToDpb2AttachDelaySeconds < 0 || slot.Poe2ToDpb2AttachDelaySeconds > 120)
                    err.Add($"Slot '{slot.SlotId}': Poe2ToDpb2AttachDelaySeconds ({slot.Poe2ToDpb2AttachDelaySeconds}) must be between 0 and 120.");

                if (slot.JobMemoryLimitMiB < 0)
                    err.Add($"Slot '{slot.SlotId}': JobMemoryLimitMiB ({slot.JobMemoryLimitMiB}) must be >= 0.");

                ValidateSlotPort(slot.SlotId, "McpEvalPort", slot.McpEvalPort, allowZero: false, reservedPorts, usedPorts, err);
                ValidateSlotPort(slot.SlotId, "MarketBridgePort", slot.MarketBridgePort, allowZero: true, reservedPorts, usedPorts, err);
            }
        }

        errors = err;
        return err.Count == 0;
    }

    private static void ValidateSlotPort(
        string slotId,
        string fieldName,
        int port,
        bool allowZero,
        HashSet<int> reservedPorts,
        Dictionary<int, string> usedPorts,
        List<string> err)
    {
        if (allowZero && port == 0)
        {
            return;
        }

        if (port is < 1024 or > 65535)
        {
            err.Add($"Slot '{slotId}': {fieldName} ({port}) must be between 1024 and 65535.");
            return;
        }

        if (reservedPorts.Contains(port))
        {
            err.Add($"Slot '{slotId}': {fieldName} ({port}) collides with a reserved companion port.");
            return;
        }

        string ownerLabel = $"{slotId}.{fieldName}";
        if (usedPorts.TryGetValue(port, out var existingOwner))
        {
            err.Add($"Port {port} is assigned to both '{existingOwner}' and '{ownerLabel}'.");
        }
        else
        {
            usedPorts[port] = ownerLabel;
        }
    }
}
