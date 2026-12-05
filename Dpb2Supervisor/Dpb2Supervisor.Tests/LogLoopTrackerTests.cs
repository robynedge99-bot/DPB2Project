using System;
using Dpb2Supervisor.Core.Logging;
using Xunit;

namespace Dpb2Supervisor.Tests;

public class LogLoopTrackerTests
{
    [Fact]
    public void RecordLine_IgnoresFinishCurrentActionDebugSpam()
    {
        var tracker = new LogLoopTracker(windowSeconds: 15, priorityThreshold: 6, generalThreshold: 10, cooldownSeconds: 60);
        var t0 = new DateTime(2026, 12, 3, 20, 47, 40, DateTimeKind.Utc);

        for (int i = 0; i < 15; i++)
        {
            string line = $"2026-12-03 20:47:41,{100 + i * 50:D3} [11] DEBUG Logger - [FinishCurrentAction][True] Waited {100 + i * 50} ms for the action to finish Interaction.";
            Assert.Null(tracker.RecordLine(line, t0.AddMilliseconds(i * 100)));
        }
    }

    [Fact]
    public void RecordLine_IgnoresBossFightOrbitAndFlaskSpam()
    {
        var tracker = new LogLoopTracker(windowSeconds: 15, priorityThreshold: 6, generalThreshold: 10, cooldownSeconds: 60);
        var t0 = new DateTime(2026, 12, 3, 20, 50, 0, DateTimeKind.Utc);

        string[] benignBossLines =
        {
            "2026-12-03 20:50:00,100 [11] INFO  Logger - [ForbiddenRitesRoutine] Orbiting Unique Boss 'Zalmarath' at dist=35.0",
            "2026-12-03 20:50:00,200 [11] INFO  Logger - [ForbiddenRitesRoutine] Proactive Boss Kiting -> {915, 1620}",
            "2026-12-03 20:50:00,300 [11] INFO  Logger - [ForbiddenRitesRoutine] Triggered Convalescence on ES drop",
            "2026-12-03 20:50:00,400 [11] INFO  Logger - [ForbiddenRitesRoutine] Cursed 'Zalmarath' with Despair",
            "2026-12-03 20:50:00,500 [11] INFO  Logger - [FlaskAndDefenseTask] Used Life Flask (slot=1)",
            "2026-12-03 20:50:00,600 [11] INFO  Logger - [FlaskAndDefenseTask] Used Mana Flask (slot=2)",
            "2026-12-03 20:50:00,700 [11] INFO  Logger - [FlaskAndDefenseTask] Activated Convalescence"
        };

        for (int i = 0; i < 15; i++)
        {
            foreach (string line in benignBossLines)
            {
                Assert.Null(tracker.RecordLine(line, t0.AddMilliseconds(i * 500)));
            }
        }
    }

    [Fact]
    public void RecordLine_FlagsGenuineRepeatedWarningAtPriorityThresholdAndAppliesCooldown()
    {
        var tracker = new LogLoopTracker(windowSeconds: 15, priorityThreshold: 6, generalThreshold: 10, cooldownSeconds: 60);
        var t0 = new DateTime(2026, 12, 3, 20, 55, 0, DateTimeKind.Utc);

        for (int i = 0; i < 5; i++)
        {
            string line = $"2026-12-03 20:55:0{i},000 [11] WARN  Logger - [MapDeviceTask] Failed to open portal attempt={i + 1}";
            Assert.Null(tracker.RecordLine(line, t0.AddSeconds(i)));
        }

        var hit = tracker.RecordLine(
            "2026-12-03 20:55:05,000 [11] WARN  Logger - [MapDeviceTask] Failed to open portal attempt=6",
            t0.AddSeconds(5));
        Assert.NotNull(hit);
        Assert.Equal(6, hit!.Count);

        // Within 60s cooldown, another 6x burst should be suppressed.
        for (int i = 0; i < 6; i++)
        {
            Assert.Null(tracker.RecordLine(
                $"2026-12-03 20:55:{10 + i},000 [11] WARN  Logger - [MapDeviceTask] Failed to open portal attempt={i + 7}",
                t0.AddSeconds(10 + i)));
        }
    }
}
