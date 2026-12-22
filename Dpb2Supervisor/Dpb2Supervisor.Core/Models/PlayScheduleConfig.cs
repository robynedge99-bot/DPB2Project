namespace Dpb2Supervisor.Core.Models;

public enum ScheduleOverrideMode
{
    Auto,
    ForcePlay,
    ForceSleep
}

public enum PlayScheduleState
{
    Playing,
    Break,
    Sleeping
}

/// <summary>
/// Configuration for the UK-timezone (Europe/London) randomized Play/Sleep Scheduler.
/// </summary>
public sealed class PlayScheduleConfig
{
    public bool Enabled { get; set; } = true;
    public ScheduleOverrideMode Mode { get; set; } = ScheduleOverrideMode.Auto;
    public string TimeZoneId { get; set; } = "GMT Standard Time";

    /// <summary>Minimum random jitter in minutes applied to each boundary.</summary>
    public int MinJitterMinutes { get; set; } = 20;

    /// <summary>Maximum random jitter in minutes applied to each boundary.</summary>
    public int MaxJitterMinutes { get; set; } = 45;

    /// <summary>
    /// Maximum total daily active Playing hours (0 disables the cap).
    /// Values > 12h increase ban risk telemetry; defaults to 12.0h.
    /// </summary>
    public double MaxDailyPlayHours { get; set; } = 12.0;
}
