using System;
using System.IO;
using System.Text;
using Dpb2Supervisor.Core.Logging;
using Dpb2Supervisor.Core.Models;
using Dpb2Supervisor.Core.State;
using Xunit;

namespace Dpb2Supervisor.Tests;

public class AuditRemediationTests
{
    [Fact]
    public void LogClassifier_IgnoresExceptionalItemAndNoException_FlagsRealException()
    {
        Assert.Equal(LogSeverityKind.None, LogClassifier.Classify("2026-12-19 10:00:00 [1] INFO Bot - Looted Exceptional Wand"));
        Assert.Equal(LogSeverityKind.None, LogClassifier.Classify("2026-12-19 10:00:00 [1] INFO Bot - No exception occurred during startup"));
        Assert.Equal(LogSeverityKind.UnhandledException, LogClassifier.Classify("System.NullReferenceException: Object reference not set to an instance of an object."));
    }

    [Fact]
    public void SessionTracker_IgnoresMinimalFallbackSnapshot_AndCarriesOverAfterBotRestart()
    {
        var t0 = new DateTime(2026, 12, 19, 10, 0, 0, DateTimeKind.Utc);
        var tracker = new SessionTracker(t0);

        tracker.Update(new HealthSnapshot
        {
            InGame = true,
            Level = 70,
            Experience = 1_000_000,
            Gold = 50_000,
            Position = "100,200",
            AreaHash = 1001,
            IsDead = false
        }, new BotSessionStatsDto
        {
            FarmingProfitEx = 20.0,
            LootedCount = 12,
            CurrencyLootedCount = 8,
            UniqueLootedCount = 1
        }, t0);

        // Minimal fallback snapshot must not wipe _lastGold or create phantom gold spike
        tracker.Update(new HealthSnapshot
        {
            InGame = true,
            Gold = 0,
            Experience = 0,
            Position = "None",
            AreaHash = 1001,
            IsDead = true
        }, null, t0.AddSeconds(10));

        tracker.Update(new HealthSnapshot
        {
            InGame = true,
            Level = 70,
            Experience = 1_000_000,
            Gold = 50_500,
            Position = "110,200",
            AreaHash = 1001,
            IsDead = false
        }, new BotSessionStatsDto
        {
            // Simulated bot restart resetting internal counters
            FarmingProfitEx = 5.0,
            LootedCount = 3,
            CurrencyLootedCount = 2,
            UniqueLootedCount = 1
        }, t0.AddSeconds(20));

        var snap = tracker.GetSnapshot(t0.AddSeconds(20));
        Assert.Equal(500, snap.GoldGained);
        Assert.Equal(0, snap.SessionDeaths);
        Assert.Equal(25.0, snap.FarmingProfitEx);
        Assert.Equal(15, snap.LootedCount);
        Assert.Equal(10, snap.CurrencyLootedCount);
        Assert.Equal(2, snap.UniqueLootedCount);
    }

    [Fact]
    public void RecoveryPolicy_PrunesExpiredCountsInGetters_AndReconfiguresThresholds()
    {
        var policy = new RecoveryPolicy(new[] { 10, 30 }, windowMinutes: 10, maxCrashes: 3, maxDeaths: 3);
        var oldTime = DateTime.UtcNow.AddMinutes(-20);

        policy.RecordCrash(oldTime);
        policy.RecordDeath(oldTime);

        Assert.Equal(0, policy.RecentCrashCount);
        Assert.Equal(0, policy.RecentDeathCount);

        policy.Reconfigure(new[] { 5, 15, 45 }, windowMinutes: 10, maxCrashes: 1, maxDeaths: 1);
        Assert.Equal(TimeSpan.FromSeconds(5), policy.GetBackoffDelay(1));
        Assert.Equal(TimeSpan.FromSeconds(45), policy.GetBackoffDelay(3));
        Assert.False(policy.RecordCrash(DateTime.UtcNow));
        Assert.True(policy.RecordCrash(DateTime.UtcNow));
    }

    [Fact]
    public void SupervisorEvaluator_ResetBotStartedPreventsMcpFreeze_AndIsDeadClearsStuckTimer()
    {
        var eval = new SupervisorEvaluator(stuckThresholdSeconds: 20, cursorStuckSeconds: 8, mcpFreezeSeconds: 10);
        var t0 = new DateTime(2026, 12, 19, 10, 0, 0, DateTimeKind.Utc);

        var alive = new HealthSnapshot
        {
            InGame = true,
            ProcessHookEnabled = true,
            BotRunning = true,
            Position = "100,200",
            AreaHash = 500
        };
        Assert.Equal(RecoveryAction.None, eval.Evaluate(alive, poeRunning: true, dpbRunning: true, t0).Action);

        // Death clears stuck anchor/timer
        var dead = new HealthSnapshot
        {
            InGame = true,
            ProcessHookEnabled = true,
            BotRunning = true,
            Position = "100,200",
            AreaHash = 500,
            IsDead = true
        };
        Assert.Equal(IncidentKind.PlayerDead, eval.Evaluate(dead, poeRunning: true, dpbRunning: true, t0.AddSeconds(15)).IncidentKind);
        // After reviving at the same position, stuck timer starts fresh
        Assert.Equal(RecoveryAction.None, eval.Evaluate(alive, poeRunning: true, dpbRunning: true, t0.AddSeconds(25)).Action);

        // ResetTimers() preserves _botHasEverStarted
        eval.ResetTimers();
        eval.Evaluate(null, poeRunning: true, dpbRunning: true, t0.AddSeconds(30));
        Assert.Equal(RecoveryAction.RestartDpb2, eval.Evaluate(null, poeRunning: true, dpbRunning: true, t0.AddSeconds(42)).Action);

        // ResetTimers(resetBotStarted: true) resets _botHasEverStarted so startup waits
        eval.ResetTimers(resetBotStarted: true);
        Assert.Equal(RecoveryAction.WaitStartup, eval.Evaluate(null, poeRunning: true, dpbRunning: true, t0.AddSeconds(50)).Action);
        Assert.Equal(RecoveryAction.WaitStartup, eval.Evaluate(null, poeRunning: true, dpbRunning: true, t0.AddSeconds(70)).Action);
    }

    [Fact]
    public void LogFileTailer_RespectsSearchPattern_AndBuffersPartialLines()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "dpb2_audit_tailer_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var unrelated = Path.Combine(tempDir, "notes.txt");
            File.WriteAllText(unrelated, "ignore me\n");

            var botLog = Path.Combine(tempDir, "DreamPoeBot 2026.txt");
            File.WriteAllText(botLog, "initial\n");
            File.SetLastWriteTimeUtc(botLog, DateTime.UtcNow.AddSeconds(-10));
            File.SetLastWriteTimeUtc(unrelated, DateTime.UtcNow);

            var tailer = new LogFileTailer(tempDir, startAtEndOfExisting: true, searchPattern: "DreamPoeBot *.txt");
            Assert.Empty(tailer.ReadNewLines());

            // Append partial line without newline — should not emit torn content
            File.AppendAllText(botLog, "partial line", Encoding.UTF8);
            Assert.Empty(tailer.ReadNewLines());

            // Complete the line with newline — full line emitted cleanly
            File.AppendAllText(botLog, " completed\r\n", Encoding.UTF8);
            var lines = tailer.ReadNewLines();
            Assert.Single(lines);
            Assert.Equal("partial line completed", lines[0]);
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }
}
