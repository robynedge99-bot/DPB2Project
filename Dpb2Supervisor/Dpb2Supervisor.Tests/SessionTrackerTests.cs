using System;
using Dpb2Supervisor.Core.Models;
using Dpb2Supervisor.Core.State;
using Xunit;

namespace Dpb2Supervisor.Tests;

public class SessionTrackerTests
{
    [Fact]
    public void TracksXpGoldZonesProfitAndResetsCleanly()
    {
        var t0 = new DateTime(2026, 11, 21, 0, 0, 0, DateTimeKind.Utc);
        var tracker = new SessionTracker(t0);

        tracker.Update(new HealthSnapshot
        {
            InGame = true,
            Level = 38,
            Experience = 10_000_000,
            ExperienceLeftThisLevel = 500_000,
            ExperiencePercent = 50.0,
            Gold = 30_000,
            AreaHash = 1001,
            IsDead = false
        }, new BotSessionStatsDto
        {
            FarmingProfitEx = 0,
            MarketRealizedProfitEx = 10.0,
            MarketTradeCount = 2
        }, t0);

        var t1 = t0.AddMinutes(30); // 0.5 hours elapsed
        tracker.Update(new HealthSnapshot
        {
            InGame = true,
            Level = 38,
            Experience = 10_250_000,
            ExperienceLeftThisLevel = 250_000,
            ExperiencePercent = 75.0,
            Gold = 35_000,
            AreaHash = 1002,
            IsDead = true
        }, new BotSessionStatsDto
        {
            FarmingProfitEx = 12.5,
            LootedCount = 15,
            CurrencyLootedCount = 10,
            UniqueLootedCount = 2,
            MarketRealizedProfitEx = 17.5,
            MarketTradeCount = 3
        }, t1);

        var snap = tracker.GetSnapshot(t1);
        Assert.Equal(250_000, snap.XpGained);
        Assert.Equal(500_000, snap.XpPerHour);
        Assert.Equal(1800, snap.EstimatedSecondsToNextLevel);
        Assert.Equal(5_000, snap.GoldGained);
        Assert.Equal(10_000, snap.GoldPerHour);
        Assert.Equal(12.5, snap.FarmingProfitEx);
        Assert.Equal(25.0, snap.FarmingProfitPerHour);
        Assert.Equal(7.5, snap.MarketProfitEx);
        Assert.Equal(15.0, snap.MarketProfitPerHour);
        Assert.Equal(20.0, snap.CombinedProfitEx);
        Assert.Equal(40.0, snap.CombinedProfitPerHour);
        Assert.Equal(1, snap.ZonesVisited);
        Assert.Equal(1, snap.SessionDeaths);
        Assert.Equal(1, snap.MarketTradeCount);

        // Spending gold should not reduce GoldGained
        var t2 = t1.AddMinutes(30);
        tracker.Update(new HealthSnapshot
        {
            InGame = true,
            Level = 38,
            Experience = 10_250_000,
            ExperienceLeftThisLevel = 250_000,
            ExperiencePercent = 75.0,
            Gold = 10_000,
            AreaHash = 1002,
            IsDead = false
        }, null, t2);
        Assert.Equal(5_000, tracker.GetSnapshot(t2).GoldGained);

        // Reset should zero session counters while keeping baselines
        tracker.Reset(t2);
        var afterReset = tracker.GetSnapshot(t2);
        Assert.Equal(0, afterReset.XpGained);
        Assert.Equal(0, afterReset.GoldGained);
        Assert.Equal(0, afterReset.FarmingProfitEx);
        Assert.Equal(0, afterReset.MarketProfitEx);
        Assert.Equal(0, afterReset.ZonesVisited);
        Assert.Equal(0, afterReset.SessionDeaths);
    }
}
