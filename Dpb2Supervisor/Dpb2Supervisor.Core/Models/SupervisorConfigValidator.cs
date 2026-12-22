namespace Dpb2Supervisor.Core.Models;

public static class SupervisorConfigValidator
{
    public static bool Validate(SupervisorConfig? config, out IReadOnlyList<string> errors)
    {
        var err = new List<string>();
        if (config is null)
        {
            err.Add("SupervisorConfig must not be null.");
            errors = err;
            return false;
        }

        if (config.SupervisorPort < 1024 || config.SupervisorPort > 65535)
            err.Add($"SupervisorPort ({config.SupervisorPort}) must be between 1024 and 65535.");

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

        if (config.BackoffSeconds is null || config.BackoffSeconds.Length == 0)
        {
            err.Add("BackoffSeconds must contain at least one positive value.");
        }
        else if (config.BackoffSeconds.Any(v => v <= 0))
        {
            err.Add("All BackoffSeconds entries must be greater than 0.");
        }

        if (string.IsNullOrWhiteSpace(config.McpEvalBaseUrl) ||
            !Uri.TryCreate(config.McpEvalBaseUrl.Trim(), UriKind.Absolute, out var mcpUri) ||
            (mcpUri.Scheme != Uri.UriSchemeHttp && mcpUri.Scheme != Uri.UriSchemeHttps))
        {
            err.Add($"McpEvalBaseUrl ('{config.McpEvalBaseUrl}') must be a valid absolute HTTP/HTTPS URI.");
        }

        if (string.IsNullOrWhiteSpace(config.Poe2ProcessName))
            err.Add("Poe2ProcessName must not be empty.");

        if (config.Dpb2ExeName is null || string.IsNullOrWhiteSpace(config.Dpb2ExeName))
            err.Add("Dpb2ExeName must not be empty.");

        if (config.Poe2ToDpb2AttachDelaySeconds < 0 || config.Poe2ToDpb2AttachDelaySeconds > 120)
            err.Add($"Poe2ToDpb2AttachDelaySeconds ({config.Poe2ToDpb2AttachDelaySeconds}) must be between 0 and 120.");

        if (config.PlaySchedule is null)
        {
            err.Add("PlaySchedule must not be null.");
        }
        else
        {
            if (string.IsNullOrWhiteSpace(config.PlaySchedule.TimeZoneId))
            {
                err.Add("PlaySchedule.TimeZoneId must not be empty.");
            }
            else
            {
                string tz = config.PlaySchedule.TimeZoneId.Trim();
                bool isSpecialTz = string.Equals(tz, "UTC", StringComparison.OrdinalIgnoreCase) ||
                                   string.Equals(tz, "Local", StringComparison.OrdinalIgnoreCase);
                if (!isSpecialTz && !TimeZoneInfo.TryFindSystemTimeZoneById(tz, out _))
                    err.Add($"PlaySchedule.TimeZoneId ('{tz}') is not a recognized system time zone.");
            }

            if (config.PlaySchedule.MinJitterMinutes < 0)
                err.Add($"PlaySchedule.MinJitterMinutes ({config.PlaySchedule.MinJitterMinutes}) must be >= 0.");

            if (config.PlaySchedule.MaxJitterMinutes < config.PlaySchedule.MinJitterMinutes)
                err.Add($"PlaySchedule.MaxJitterMinutes ({config.PlaySchedule.MaxJitterMinutes}) must be >= MinJitterMinutes ({config.PlaySchedule.MinJitterMinutes}).");

            if (config.PlaySchedule.MaxDailyPlayHours < 0 || config.PlaySchedule.MaxDailyPlayHours > 24 || double.IsNaN(config.PlaySchedule.MaxDailyPlayHours))
                err.Add($"PlaySchedule.MaxDailyPlayHours ({config.PlaySchedule.MaxDailyPlayHours}) must be between 0 and 24.");
        }

        errors = err;
        return err.Count == 0;
    }
}
