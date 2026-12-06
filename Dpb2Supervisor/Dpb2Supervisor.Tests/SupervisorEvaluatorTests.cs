using System;
using System.Collections.Generic;
using Dpb2Supervisor.Core.Models;
using Dpb2Supervisor.Core.State;
using Xunit;

namespace Dpb2Supervisor.Tests;

public class SupervisorEvaluatorTests
{
    [Fact]
    public void Evaluate_TriggersFullRestartWhenPoeNotRunning()
    {
        var eval = new SupervisorEvaluator(stuckThresholdSeconds: 25, cursorStuckSeconds: 8);
        var decision = eval.Evaluate(null, poeRunning: false, dpbRunning: false, DateTime.UtcNow);
        Assert.Equal(RecoveryAction.RestartAll, decision.Action);
    }

    [Fact]
    public void Evaluate_TriggersPositionStuckAfterThresholdOutsideDialog()
    {
        var eval = new SupervisorEvaluator(stuckThresholdSeconds: 25, cursorStuckSeconds: 8);
        var t0 = new DateTime(2026, 11, 14, 9, 0, 0, DateTimeKind.Utc);

        var snap1 = new HealthSnapshot
        {
            InGame = true,
            ProcessHookEnabled = true,
            BotRunning = true,
            Position = "100,200",
            OpenUIs = new List<string>()
        };

        Assert.Equal(RecoveryAction.None, eval.Evaluate(snap1, true, true, t0).Action);
        Assert.Equal(RecoveryAction.None, eval.Evaluate(snap1, true, true, t0.AddSeconds(20)).Action);

        var decision = eval.Evaluate(snap1, true, true, t0.AddSeconds(26));
        Assert.Equal(RecoveryAction.SoftRestartBot, decision.Action);
        Assert.Equal(IncidentKind.PositionStuck, decision.IncidentKind);
    }

    [Fact]
    public void Evaluate_DoesNotTriggerStuckWhenNpcDialogIsOpen()
    {
        var eval = new SupervisorEvaluator(stuckThresholdSeconds: 25, cursorStuckSeconds: 8);
        var t0 = new DateTime(2026, 11, 14, 9, 0, 0, DateTimeKind.Utc);

        var snap = new HealthSnapshot
        {
            InGame = true,
            ProcessHookEnabled = true,
            BotRunning = true,
            Position = "100,200",
            OpenUIs = new List<string> { "NpcDialogUi" }
        };

        Assert.Equal(RecoveryAction.None, eval.Evaluate(snap, true, true, t0).Action);
        Assert.Equal(RecoveryAction.None, eval.Evaluate(snap, true, true, t0.AddSeconds(40)).Action);
    }

    [Fact]
    public void Evaluate_TriggersCursorStuckAfterEightSeconds()
    {
        var eval = new SupervisorEvaluator(stuckThresholdSeconds: 25, cursorStuckSeconds: 8);
        var t0 = new DateTime(2026, 11, 14, 9, 0, 0, DateTimeKind.Utc);

        var snap = new HealthSnapshot
        {
            InGame = true,
            ProcessHookEnabled = true,
            BotRunning = true,
            Position = "100,200",
            CursorItem = "Exalted Orb (Currency)"
        };

        Assert.Equal(RecoveryAction.None, eval.Evaluate(snap, true, true, t0).Action);
        var decision = eval.Evaluate(snap, true, true, t0.AddSeconds(9));
        Assert.Equal(RecoveryAction.SoftRestartBot, decision.Action);
        Assert.Equal(IncidentKind.CursorItemStuck, decision.IncidentKind);
    }

    [Fact]
    public void Evaluate_DetectsCharacterSelectScreenForMenuRecovery()
    {
        var eval = new SupervisorEvaluator(stuckThresholdSeconds: 25, cursorStuckSeconds: 8);
        var snap = new HealthSnapshot
        {
            InGame = false,
            ProcessHookEnabled = true,
            IsSelectCharacterStateActive = true,
            BotRunning = false
        };

        var decision = eval.Evaluate(snap, true, true, DateTime.UtcNow);
        Assert.Equal(RecoveryAction.RecoverFromMenu, decision.Action);
    }

    [Fact]
    public void Evaluate_TriggersUiOscillationOnRepeatedOpenCloseCycles()
    {
        var eval = new SupervisorEvaluator(
            stuckThresholdSeconds: 25,
            cursorStuckSeconds: 8,
            uiOscillationWindowSeconds: 25,
            uiOscillationEdgeThreshold: 6);
        var t0 = new DateTime(2026, 11, 21, 15, 0, 0, DateTimeKind.Utc);

        SupervisorDecision? last = null;
        for (int i = 0; i < 6; i++)
        {
            var uis = (i % 2 == 0) ? new List<string> { "InventoryUi" } : new List<string>();
            var snap = new HealthSnapshot
            {
                InGame = true,
                ProcessHookEnabled = true,
                BotRunning = true,
                AreaName = "Clearfell",
                AreaHash = 101,
                Position = $"{100 + i * 2},200",
                OpenUIs = uis
            };
            last = eval.Evaluate(snap, true, true, t0.AddSeconds(i * 2));
            if (i < 5)
            {
                Assert.Equal(RecoveryAction.None, last.Action);
            }
        }

        Assert.NotNull(last);
        Assert.Equal(RecoveryAction.SoftRestartBot, last!.Action);
        Assert.Equal(IncidentKind.UiOscillation, last.IncidentKind);
    }

    [Fact]
    public void Evaluate_DoesNotResetPositionStuckOnMicroJitter()
    {
        var eval = new SupervisorEvaluator(stuckThresholdSeconds: 25, cursorStuckSeconds: 8);
        var t0 = new DateTime(2026, 11, 21, 15, 0, 0, DateTimeKind.Utc);

        var coords = new[] { "100,200", "102,201", "99,198", "103,200", "101,202" };
        for (int i = 0; i < coords.Length; i++)
        {
            var snap = new HealthSnapshot
            {
                InGame = true,
                ProcessHookEnabled = true,
                BotRunning = true,
                AreaName = "The Black Chambers",
                AreaHash = 202,
                Position = coords[i]
            };
            var d = eval.Evaluate(snap, true, true, t0.AddSeconds(i * 5));
            Assert.Equal(RecoveryAction.None, d.Action);
        }

        var finalSnap = new HealthSnapshot
        {
            InGame = true,
            ProcessHookEnabled = true,
            BotRunning = true,
            AreaName = "The Black Chambers",
            AreaHash = 202,
            Position = "101,199"
        };
        var stuck = eval.Evaluate(finalSnap, true, true, t0.AddSeconds(26));
        Assert.Equal(RecoveryAction.SoftRestartBot, stuck.Action);
        Assert.Equal(IncidentKind.PositionStuck, stuck.IncidentKind);
    }

    [Fact]
    public void Evaluate_TriggersPingPongPathingOnZeroNetProgressOscillation()
    {
        var eval = new SupervisorEvaluator(stuckThresholdSeconds: 25, cursorStuckSeconds: 8);
        var t0 = new DateTime(2026, 11, 21, 15, 0, 0, DateTimeKind.Utc);

        var positions = new[]
        {
            "900,1600", "960,1600", "905,1605", "965,1602",
            "902,1601", "958,1604", "904,1602", "962,1600"
        };

        SupervisorDecision? last = null;
        for (int i = 0; i < positions.Length; i++)
        {
            var snap = new HealthSnapshot
            {
                InGame = true,
                ProcessHookEnabled = true,
                BotRunning = true,
                AreaName = "The Black Chambers",
                AreaHash = 303,
                Position = positions[i]
            };
            last = eval.Evaluate(snap, true, true, t0.AddSeconds(i * 2));
            if (i < positions.Length - 1)
            {
                Assert.Equal(RecoveryAction.None, last.Action);
            }
        }

        Assert.NotNull(last);
        Assert.Equal(RecoveryAction.SoftRestartBot, last!.Action);
        Assert.Equal(IncidentKind.PingPongPathing, last.IncidentKind);
    }

    [Fact]
    public void Evaluate_DoesNotTriggerPingPongPathingOnWideAreaFrontierSweep()
    {
        var eval = new SupervisorEvaluator(stuckThresholdSeconds: 25, cursorStuckSeconds: 8);
        var t0 = new DateTime(2026, 12, 5, 11, 36, 0, DateTimeKind.Utc);

        // Wide 286x241f sweep returning within 25f of origin after exploring a large map branch
        var positions = new[]
        {
            "780,400", "920,420", "1066,520", "1050,641",
            "920,620", "820,540", "790,450", "785,415"
        };

        for (int i = 0; i < positions.Length; i++)
        {
            var snap = new HealthSnapshot
            {
                InGame = true,
                ProcessHookEnabled = true,
                BotRunning = true,
                AreaName = "Razed Fields",
                AreaHash = 404,
                Position = positions[i]
            };
            var decision = eval.Evaluate(snap, true, true, t0.AddSeconds(i * 2));
            Assert.Equal(RecoveryAction.None, decision.Action);
        }
    }

    [Fact]
    public void Evaluate_TriggersMcpUnresponsiveAfterFreezeThreshold()
    {
        var eval = new SupervisorEvaluator(stuckThresholdSeconds: 25, cursorStuckSeconds: 8, mcpFreezeSeconds: 30);
        var t0 = new DateTime(2026, 11, 21, 15, 0, 0, DateTimeKind.Utc);

        var runningSnap = new HealthSnapshot { InGame = true, ProcessHookEnabled = true, BotRunning = true, Position = "10,10" };
        Assert.Equal(RecoveryAction.None, eval.Evaluate(runningSnap, true, true, t0).Action);

        Assert.Equal(RecoveryAction.WaitStartup, eval.Evaluate(null, true, true, t0.AddSeconds(5)).Action);
        Assert.Equal(RecoveryAction.WaitStartup, eval.Evaluate(null, true, true, t0.AddSeconds(25)).Action);

        var freeze = eval.Evaluate(null, true, true, t0.AddSeconds(36));
        Assert.Equal(RecoveryAction.RestartDpb2, freeze.Action);
        Assert.Equal(IncidentKind.McpUnresponsive, freeze.IncidentKind);
    }

    [Fact]
    public void Evaluate_DefaultStuckThresholdIsFortySeconds()
    {
        var eval = new SupervisorEvaluator();
        var t0 = new DateTime(2026, 11, 21, 16, 0, 0, DateTimeKind.Utc);
        var snap = new HealthSnapshot
        {
            InGame = true,
            ProcessHookEnabled = true,
            BotRunning = true,
            AreaName = "Clearfell",
            AreaHash = 401,
            Position = "200,300"
        };

        Assert.Equal(RecoveryAction.None, eval.Evaluate(snap, true, true, t0).Action);
        Assert.Equal(RecoveryAction.None, eval.Evaluate(snap, true, true, t0.AddSeconds(35)).Action);

        var stuck = eval.Evaluate(snap, true, true, t0.AddSeconds(41));
        Assert.Equal(RecoveryAction.SoftRestartBot, stuck.Action);
        Assert.Equal(IncidentKind.PositionStuck, stuck.IncidentKind);
    }

    [Fact]
    public void Evaluate_TriggersUiOscillationOnWorldUiOpenCloseCycles()
    {
        var eval = new SupervisorEvaluator();
        var t0 = new DateTime(2026, 11, 21, 16, 0, 0, DateTimeKind.Utc);

        SupervisorDecision? last = null;
        for (int i = 0; i < 10; i++)
        {
            var snap = new HealthSnapshot
            {
                InGame = true,
                ProcessHookEnabled = true,
                BotRunning = true,
                AreaName = "Volcanic Warrens",
                AreaHash = 402,
                Position = "400,500",
                OpenUIs = (i % 2 == 0) ? new List<string> { "WorldUi" } : new List<string>()
            };
            last = eval.Evaluate(snap, true, true, t0.AddSeconds(i * 2));
            if (i < 9)
            {
                Assert.Equal(RecoveryAction.None, last.Action);
            }
        }

        Assert.NotNull(last);
        Assert.Equal(RecoveryAction.SoftRestartBot, last!.Action);
        Assert.Equal(IncidentKind.UiOscillation, last.IncidentKind);
    }

    [Fact]
    public void Evaluate_SuppressesPositionStuckAndPingPongDuringCombatUntilNinetySecondCombatStall()
    {
        var eval = new SupervisorEvaluator(stuckThresholdSeconds: 40, combatStallSeconds: 90);
        var t0 = new DateTime(2026, 11, 21, 16, 0, 0, DateTimeKind.Utc);

        var positions = new[]
        {
            "900,1600", "928,1605", "904,1602", "926,1601",
            "902,1604", "925,1600", "905,1603", "927,1602"
        };

        for (int i = 0; i < positions.Length; i++)
        {
            var snap = new HealthSnapshot
            {
                InGame = true,
                ProcessHookEnabled = true,
                BotRunning = true,
                AreaName = "Solitary Confinement",
                AreaHash = 403,
                IsTown = false,
                NearbyHostiles = 1,
                Position = positions[i]
            };
            var d = eval.Evaluate(snap, true, true, t0.AddSeconds(i * 10));
            Assert.Equal(RecoveryAction.None, d.Action);
        }

        var stallSnap = new HealthSnapshot
        {
            InGame = true,
            ProcessHookEnabled = true,
            BotRunning = true,
            AreaName = "Solitary Confinement",
            AreaHash = 403,
            IsTown = false,
            NearbyHostiles = 1,
            Position = "910,1602"
        };
        var stall = eval.Evaluate(stallSnap, true, true, t0.AddSeconds(91));
        Assert.Equal(RecoveryAction.SoftRestartBot, stall.Action);
        Assert.Equal(IncidentKind.CombatStall, stall.IncidentKind);
    }

    [Fact]
    public void Evaluate_TriggersTownIdleStallAfterSixtySecondsOnlyWhenNoTasksRanAndNoTownWorkUi()
    {
        var eval = new SupervisorEvaluator(townIdleStallSeconds: 60);
        var t0 = new DateTime(2026, 11, 21, 16, 0, 0, DateTimeKind.Utc);

        // StashUi open in Town -> never triggers TownIdleStall even after 75s
        var stashSnap = new HealthSnapshot
        {
            InGame = true,
            ProcessHookEnabled = true,
            BotRunning = true,
            AreaName = "Kingsmarch",
            AreaHash = 404,
            IsTown = true,
            RecentNoTasksRan = true,
            Position = "500,600",
            OpenUIs = new List<string> { "StashUi" }
        };
        Assert.Equal(RecoveryAction.None, eval.Evaluate(stashSnap, true, true, t0).Action);
        Assert.Equal(RecoveryAction.None, eval.Evaluate(stashSnap, true, true, t0.AddSeconds(75)).Action);

        // Idle in Town with RecentNoTasksRan & no crafting/stash/merchant UI -> triggers after >60s
        var idleSnap = new HealthSnapshot
        {
            InGame = true,
            ProcessHookEnabled = true,
            BotRunning = true,
            AreaName = "Kingsmarch",
            AreaHash = 404,
            IsTown = true,
            RecentNoTasksRan = true,
            Position = "500,600",
            OpenUIs = new List<string>()
        };
        Assert.Equal(RecoveryAction.None, eval.Evaluate(idleSnap, true, true, t0.AddSeconds(80)).Action);
        Assert.Equal(RecoveryAction.None, eval.Evaluate(idleSnap, true, true, t0.AddSeconds(135)).Action);

        var townStall = eval.Evaluate(idleSnap, true, true, t0.AddSeconds(141));
        Assert.Equal(RecoveryAction.SoftRestartBot, townStall.Action);
        Assert.Equal(IncidentKind.TownIdleStall, townStall.IncidentKind);
    }

    [Fact]
    public void LogLoopTracker_IgnoresHostKeyResetBurstOnBotStop()
    {
        var tracker = new Dpb2Supervisor.Core.Logging.LogLoopTracker(windowSeconds: 15, priorityThreshold: 5, generalThreshold: 14);
        var t0 = new DateTime(2026, 11, 21, 17, 12, 49, DateTimeKind.Utc);
        int[] keys = { 81, 87, 69, 82, 84, 32, 49, 50, 17, 16, 18, 27, 73, 77, 85, 80 };
        for (int i = 0; i < keys.Length; i++)
        {
            string line = $"2026-11-21 17:12:49,213 [1] WARN  Logger - Resetting {keys[i]}";
            Assert.Null(tracker.RecordLine(line, t0.AddMilliseconds(i * 10)));
        }
    }

    [Fact]
    public void Evaluate_TriggersMapDeviceStallAfterTwentyFiveSecondsWhenAtlasUiStaysOpen()
    {
        var eval = new SupervisorEvaluator(mapDeviceStallSeconds: 25);
        var t0 = new DateTime(2026, 11, 25, 20, 0, 0, DateTimeKind.Utc);

        var snap = new HealthSnapshot
        {
            InGame = true,
            ProcessHookEnabled = true,
            BotRunning = true,
            IsTown = true,
            AreaName = "The Ziggurat Refuge",
            AreaHash = 9001,
            Position = "649,692",
            OpenUIs = new List<string> { "AtlasUi", "AtlasMapDeviceUi" }
        };

        Assert.Equal(RecoveryAction.None, eval.Evaluate(snap, true, true, t0).Action);
        Assert.Equal(RecoveryAction.None, eval.Evaluate(snap, true, true, t0.AddSeconds(20)).Action);

        var stall = eval.Evaluate(snap, true, true, t0.AddSeconds(26));
        Assert.Equal(RecoveryAction.SoftRestartBot, stall.Action);
        Assert.Equal(IncidentKind.MapDeviceStall, stall.IncidentKind);
        Assert.Equal(ReportCategory.Improvement, SupervisorIncident.ClassifyCategory(IncidentKind.MapDeviceStall, IncidentSeverity.Error));
    }

    [Fact]
    public void Evaluate_ResetsMapDeviceStallWhenAtlasUiClosesBeforeThreshold()
    {
        var eval = new SupervisorEvaluator(mapDeviceStallSeconds: 25);
        var t0 = new DateTime(2026, 11, 25, 20, 0, 0, DateTimeKind.Utc);

        var openSnap = new HealthSnapshot
        {
            InGame = true,
            ProcessHookEnabled = true,
            BotRunning = true,
            IsTown = true,
            AreaName = "The Ziggurat Refuge",
            AreaHash = 9002,
            Position = "649,692",
            OpenUIs = new List<string> { "AtlasUi" }
        };
        var closedSnap = new HealthSnapshot
        {
            InGame = true,
            ProcessHookEnabled = true,
            BotRunning = true,
            IsTown = true,
            AreaName = "The Ziggurat Refuge",
            AreaHash = 9002,
            Position = "649,692",
            OpenUIs = new List<string>()
        };

        Assert.Equal(RecoveryAction.None, eval.Evaluate(openSnap, true, true, t0).Action);
        Assert.Equal(RecoveryAction.None, eval.Evaluate(openSnap, true, true, t0.AddSeconds(18)).Action);
        Assert.Equal(RecoveryAction.None, eval.Evaluate(closedSnap, true, true, t0.AddSeconds(20)).Action);
        Assert.Equal(RecoveryAction.None, eval.Evaluate(openSnap, true, true, t0.AddSeconds(22)).Action);
        Assert.Equal(RecoveryAction.None, eval.Evaluate(openSnap, true, true, t0.AddSeconds(40)).Action);
    }

    [Fact]
    public void Evaluate_TriggersUiOscillationOnAtlasUiOpenCloseCycles()
    {
        var eval = new SupervisorEvaluator();
        var t0 = new DateTime(2026, 11, 25, 20, 0, 0, DateTimeKind.Utc);

        SupervisorDecision? last = null;
        for (int i = 0; i < 10; i++)
        {
            var snap = new HealthSnapshot
            {
                InGame = true,
                ProcessHookEnabled = true,
                BotRunning = true,
                IsTown = true,
                AreaName = "The Ziggurat Refuge",
                AreaHash = 9003,
                Position = "649,692",
                OpenUIs = (i % 2 == 0) ? new List<string> { "AtlasUi" } : new List<string>()
            };
            last = eval.Evaluate(snap, true, true, t0.AddSeconds(i * 2));
            if (i < 9)
            {
                Assert.Equal(RecoveryAction.None, last.Action);
            }
        }

        Assert.NotNull(last);
        Assert.Equal(RecoveryAction.SoftRestartBot, last!.Action);
        Assert.Equal(IncidentKind.UiOscillation, last.IncidentKind);
    }

    [Fact]
    public void Evaluate_SuppressesStallsAndUiOscillationWhenGamePaused()
    {
        var eval = new SupervisorEvaluator(stuckThresholdSeconds: 20, cursorStuckSeconds: 5);
        var t0 = new DateTime(2026, 12, 3, 21, 0, 0, DateTimeKind.Utc);

        for (int i = 0; i < 12; i++)
        {
            var pausedSnap = new HealthSnapshot
            {
                InGame = true,
                ProcessHookEnabled = true,
                BotRunning = true,
                PausedGame = true,
                AreaName = "Savannah",
                AreaHash = 9100,
                Position = "300,300",
                CursorItem = "Exalted Orb (Currency)",
                OpenUIs = (i % 2 == 0) ? new List<string> { "InventoryUi" } : new List<string>()
            };
            var d = eval.Evaluate(pausedSnap, true, true, t0.AddSeconds(i * 5));
            Assert.Equal(RecoveryAction.None, d.Action);
        }

        // Unpausing starts stall clocks fresh without triggering on the first unpaused tick.
        var resumedSnap = new HealthSnapshot
        {
            InGame = true,
            ProcessHookEnabled = true,
            BotRunning = true,
            PausedGame = false,
            AreaName = "Savannah",
            AreaHash = 9100,
            Position = "300,300"
        };
        Assert.Equal(RecoveryAction.None, eval.Evaluate(resumedSnap, true, true, t0.AddSeconds(62)).Action);
    }

    [Fact]
    public void HealthSnapshot_DeserializesPoiAndDeliriumTelemetry()
    {
        const string json = """
        {
          "InGame": true,
          "AreaName": "Caldera",
          "AreaHash": 123456,
          "MonstersRemaining": 42,
          "DeliriumActive": true,
          "DeliriumBossRushActive": true,
          "MapPoiSummary": "Delirium=BossRush | Disc=3 Comp=1 Def=1 Fail=0"
        }
        """;

        var snap = System.Text.Json.JsonSerializer.Deserialize<HealthSnapshot>(json);
        Assert.NotNull(snap);
        Assert.Equal(42, snap!.MonstersRemaining);
        Assert.True(snap.DeliriumActive);
        Assert.True(snap.DeliriumBossRushActive);
        Assert.Equal("Delirium=BossRush | Disc=3 Comp=1 Def=1 Fail=0", snap.MapPoiSummary);
    }
}
