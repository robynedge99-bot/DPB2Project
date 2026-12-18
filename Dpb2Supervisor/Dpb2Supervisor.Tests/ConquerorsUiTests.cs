using System;
using System.Collections.Generic;
using System.Text.Json;
using Dpb2Supervisor.Core.Models;
using Dpb2Supervisor.Core.State;
using Xunit;

namespace Dpb2Supervisor.Tests;

public class ConquerorsUiTests
{
    [Theory]
    [InlineData("BattlefieldUi", true)]
    [InlineData("missionsui", true)]
    [InlineData("ItemContainerUi", true)]
    [InlineData("InventoryUi", false)]
    [InlineData("StashUi", false)]
    public void IsAnyTacticalConquerorsUiOpen_MatchesOnlyConquerorsUis(string uiName, bool expected)
    {
        Assert.Equal(expected, SupervisorEvaluator.IsAnyTacticalConquerorsUiOpen(new[] { uiName }));
    }

    [Fact]
    public void IsAnyTacticalConquerorsUiOpen_HandlesNullAndEmptySafely()
    {
        Assert.False(SupervisorEvaluator.IsAnyTacticalConquerorsUiOpen(null));
        Assert.False(SupervisorEvaluator.IsAnyTacticalConquerorsUiOpen(Array.Empty<string>()));
    }

    [Theory]
    [InlineData("BattlefieldUi")]
    [InlineData("MissionsUi")]
    [InlineData("ItemContainerUi")]
    public void Evaluate_SuppressesTownIdleStall_WhenConquerorsUiIsOpen(string uiName)
    {
        var eval = new SupervisorEvaluator(townIdleStallSeconds: 60);
        var t0 = new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);

        var snap = new HealthSnapshot
        {
            InGame = true,
            ProcessHookEnabled = true,
            BotRunning = true,
            AreaName = "The Ziggurat Refuge (Past)",
            AreaHash = 1001,
            IsTown = true,
            RecentNoTasksRan = true,
            Position = "500,600",
            OpenUIs = new List<string> { uiName }
        };

        Assert.Equal(RecoveryAction.None, eval.Evaluate(snap, poeRunning: true, dpbRunning: true, t0).Action);
        Assert.Equal(RecoveryAction.None, eval.Evaluate(snap, poeRunning: true, dpbRunning: true, t0.AddSeconds(45)).Action);
        var late = eval.Evaluate(snap, poeRunning: true, dpbRunning: true, t0.AddSeconds(120));
        Assert.Equal(RecoveryAction.None, late.Action);
        Assert.NotEqual(IncidentKind.TownIdleStall, late.IncidentKind);
    }

    [Theory]
    [InlineData("BattlefieldUi")]
    [InlineData("MissionsUi")]
    [InlineData("ItemContainerUi")]
    public void Evaluate_SuppressesCombatStall_WhenConquerorsUiIsOpen(string uiName)
    {
        var eval = new SupervisorEvaluator(stuckThresholdSeconds: 40, combatStallSeconds: 90);
        var t0 = new DateTime(2026, 12, 16, 12, 10, 0, DateTimeKind.Utc);

        var snap = new HealthSnapshot
        {
            InGame = true,
            ProcessHookEnabled = true,
            BotRunning = true,
            AreaName = "Stronghold Courtyard",
            AreaHash = 2002,
            IsTown = false,
            NearbyHostiles = 4,
            Position = "910,1600",
            OpenUIs = new List<string> { uiName }
        };

        Assert.Equal(RecoveryAction.None, eval.Evaluate(snap, poeRunning: true, dpbRunning: true, t0).Action);
        Assert.Equal(RecoveryAction.None, eval.Evaluate(snap, poeRunning: true, dpbRunning: true, t0.AddSeconds(60)).Action);
        var late = eval.Evaluate(snap, poeRunning: true, dpbRunning: true, t0.AddSeconds(140));
        Assert.Equal(RecoveryAction.None, late.Action);
        Assert.NotEqual(IncidentKind.CombatStall, late.IncidentKind);
    }

    [Theory]
    [InlineData("BattlefieldUi")]
    [InlineData("MissionsUi")]
    [InlineData("ItemContainerUi")]
    public void Evaluate_SuppressesPositionStuck_WhenConquerorsUiIsOpen(string uiName)
    {
        var eval = new SupervisorEvaluator(stuckThresholdSeconds: 25, cursorStuckSeconds: 8);
        var t0 = new DateTime(2026, 12, 16, 12, 20, 0, DateTimeKind.Utc);

        var snap = new HealthSnapshot
        {
            InGame = true,
            ProcessHookEnabled = true,
            BotRunning = true,
            AreaName = "Ezomyte Castle",
            AreaHash = 3003,
            IsTown = false,
            NearbyHostiles = 0,
            Position = "320,440",
            OpenUIs = new List<string> { uiName }
        };

        Assert.Equal(RecoveryAction.None, eval.Evaluate(snap, poeRunning: true, dpbRunning: true, t0).Action);
        Assert.Equal(RecoveryAction.None, eval.Evaluate(snap, poeRunning: true, dpbRunning: true, t0.AddSeconds(30)).Action);
        var late = eval.Evaluate(snap, poeRunning: true, dpbRunning: true, t0.AddSeconds(65));
        Assert.Equal(RecoveryAction.None, late.Action);
        Assert.NotEqual(IncidentKind.PositionStuck, late.IncidentKind);
    }

    [Theory]
    [InlineData("BattlefieldUi")]
    [InlineData("MissionsUi")]
    [InlineData("ItemContainerUi")]
    public void Evaluate_SuppressesPingPongPathing_WhenConquerorsUiIsOpen(string uiName)
    {
        var eval = new SupervisorEvaluator(stuckThresholdSeconds: 40, pingPongWindowSeconds: 20);
        var t0 = new DateTime(2026, 12, 16, 12, 30, 0, DateTimeKind.Utc);

        var positions = new[]
        {
            "900,1600", "960,1600", "905,1605", "965,1602",
            "902,1601", "958,1604", "904,1602", "962,1600",
            "901,1603", "961,1601"
        };

        for (int i = 0; i < positions.Length; i++)
        {
            var snap = new HealthSnapshot
            {
                InGame = true,
                ProcessHookEnabled = true,
                BotRunning = true,
                AreaName = "Maraketh Stronghold",
                AreaHash = 4004,
                IsTown = false,
                NearbyHostiles = 0,
                Position = positions[i],
                OpenUIs = new List<string> { uiName }
            };

            var decision = eval.Evaluate(snap, poeRunning: true, dpbRunning: true, t0.AddSeconds(i * 2));
            Assert.Equal(RecoveryAction.None, decision.Action);
            Assert.NotEqual(IncidentKind.PingPongPathing, decision.IncidentKind);
        }
    }

    [Fact]
    public void HealthSnapshot_DeserializesCoreAtlasPointsAllocatedAndConquerorsOpenUis()
    {
        string json = """
        {
          "InGame": true,
          "BotRunning": true,
          "OpenUIs": ["BattlefieldUi", "MissionsUi", "ItemContainerUi"],
          "CoreAtlasPointsAllocated": 75
        }
        """;

        var snap = JsonSerializer.Deserialize<HealthSnapshot>(json);
        Assert.NotNull(snap);
        Assert.Equal(75, snap!.CoreAtlasPointsAllocated);
        Assert.Contains("BattlefieldUi", snap.OpenUIs);
        Assert.Contains("MissionsUi", snap.OpenUIs);
        Assert.Contains("ItemContainerUi", snap.OpenUIs);

        var defaultSnap = JsonSerializer.Deserialize<HealthSnapshot>("{}");
        Assert.NotNull(defaultSnap);
        Assert.Equal(0, defaultSnap!.CoreAtlasPointsAllocated);
    }
}
