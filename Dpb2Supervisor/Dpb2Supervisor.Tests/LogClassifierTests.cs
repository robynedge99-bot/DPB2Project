using Dpb2Supervisor.Core.Logging;
using Xunit;

namespace Dpb2Supervisor.Tests;

public class LogClassifierTests
{
    [Theory]
    [InlineData("2026-11-14 08:00:00 [Error] InjectionFailed (10) while attaching", LogSeverityKind.InjectionFailed)]
    [InlineData("Fatal error: 0xc00000fd STATUS_STACK_OVERFLOW", LogSeverityKind.StackOverflow)]
    [InlineData("2026-11-21 15:00:00 [Info] [LOOP_BREAKER] Tripped in ZoneExplorerTask", LogSeverityKind.LoopBreaker)]
    [InlineData("System.NullReferenceException: Object reference not set", LogSeverityKind.UnhandledException)]
    [InlineData("2026-11-14 08:00:00 [Error] Failed to interact with altar", LogSeverityKind.ErrorLog)]
    public void Classify_DetectsActionableErrors(string line, LogSeverityKind expected)
    {
        var result = LogClassifier.Classify(line);
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("Buddy.Coroutines.CoroutineStoppedException: Coroutine was stopped")]
    [InlineData("System.Exception: (recovering) transient network hiccup")]
    [InlineData("CoroutineUnhandledException: NormalTermination")]
    [InlineData("BotManager - [Stop] Stopping bot cleanly")]
    [InlineData("2026-11-21 15:08:30,012 [53] DEBUG Logger - [ZoneExplorerTask] Suppressing shutdown/auth exception: RecastManaged requires a current SoftMagic authorization.")]
    [InlineData("2026-12-14 18:10:00,000 [12] ERROR Logger - [ExilePather] Pathfinder creation returned null")]
    [InlineData("2026-12-14 18:10:01,000 [12] ERROR Logger - System.IO.IOException: The process cannot access the file '.dreamupdate\\maintenance.lock' because it is being used by another process.")]
    [InlineData("2026-11-14 08:00:00 [Info] Entered Clearfell")]
    public void Classify_IgnoresBenignAndNormalStopLines(string line)
    {
        var result = LogClassifier.Classify(line);
        Assert.Equal(LogSeverityKind.None, result);
    }

    [Fact]
    public void RetryLoopTracker_FlagsRepeatedAttemptLinesWithinWindow()
    {
        var tracker = new RetryLoopTracker(threshold: 6, windowSeconds: 30, cooldownSeconds: 60);
        var t0 = new System.DateTime(2026, 11, 14, 9, 45, 0, System.DateTimeKind.Utc);

        for (int i = 0; i < 5; i++)
        {
            Assert.False(tracker.RecordLine($"Interacting with Ritual Altar (attempt={i + 1}/8)", t0.AddSeconds(i)));
        }

        Assert.True(tracker.RecordLine("Interacting with Ritual Altar (attempt=6/8)", t0.AddSeconds(5)));
    }

    [Fact]
    public void LogLoopTracker_FlagsRepeatedNormalizedEvadeLines()
    {
        var tracker = new LogLoopTracker(windowSeconds: 15, priorityThreshold: 6, generalThreshold: 10, cooldownSeconds: 60);
        var t0 = new System.DateTime(2026, 11, 21, 15, 0, 0, System.DateTimeKind.Utc);

        for (int i = 0; i < 13; i++)
        {
            var line = $"2026-11-21 15:00:50,100 [53] INFO  Logger - [ForbiddenRitesRoutine] Evading ground hazard (urgent=False) -> {{{915 + i}, {1630 + i}}}";
            Assert.Null(tracker.RecordLine(line, t0.AddSeconds(i * 0.8)));
        }

        var hit = tracker.RecordLine(
            "2026-11-21 15:00:59,100 [53] INFO  Logger - [ForbiddenRitesRoutine] Evading ground hazard (urgent=False) -> {929, 1644}",
            t0.AddSeconds(13 * 0.8));
        Assert.NotNull(hit);
        Assert.Equal(14, hit!.Count);
    }

    [Fact]
    public void LogLoopTracker_IgnoresBenignHeartbeatAndCombatLines()
    {
        var tracker = new LogLoopTracker(windowSeconds: 15, priorityThreshold: 3, generalThreshold: 4, cooldownSeconds: 60);
        var t0 = new System.DateTime(2026, 11, 21, 15, 0, 0, System.DateTimeKind.Utc);

        for (int i = 0; i < 10; i++)
        {
            Assert.Null(tracker.RecordLine("2026-11-21 15:00:51,067 [53] INFO  Logger - [NearbyAlert] I am running. Ready to count enemies.", t0.AddSeconds(i)));
            Assert.Null(tracker.RecordLine("2026-11-21 15:00:50,012 [53] INFO  Logger - [ForbiddenRitesRoutine] Combo Essence Drain -> 'Shielded Transcendent'.", t0.AddSeconds(i)));
            Assert.Null(tracker.RecordLine("2026-11-21 15:08:00,100 [1] INFO  ThirdPartyLoader - [Content] :", t0.AddSeconds(i * 0.2)));
            Assert.Null(tracker.RecordLine($"2026-11-21 14:45:19,821 [53] INFO  Logger - [LootAndInteractTask] Seeking unactivated Waypoint 'Waypoint' at {{862, 812}} (dist={230 - i * 10}.0)...", t0.AddSeconds(i * 0.2)));
        }
    }
}
