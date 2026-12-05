using System;
using System.Collections.Generic;

namespace Dpb2Supervisor.Core.Models;

public sealed class LootDropInfo
{
    public string Name { get; set; } = string.Empty;
    public string Rarity { get; set; } = string.Empty;
    public string ItemClass { get; set; } = string.Empty;
    public double ValueEx { get; set; }
    public int StackCount { get; set; } = 1;
    public DateTime TimestampUtc { get; set; }
}

public sealed class BotSessionStatsDto
{
    public DateTime SessionStartUtc { get; set; }
    public int LootedCount { get; set; }
    public int CurrencyLootedCount { get; set; }
    public int UniqueLootedCount { get; set; }
    public double FarmingProfitEx { get; set; }
    public double MarketRealizedProfitEx { get; set; }
    public double MarketExpectedProfitEx { get; set; }
    public int MarketTradeCount { get; set; }
    public List<LootDropInfo> RecentDrops { get; set; } = new();
    public long TotalDamageDealt { get; set; }
    public double GeneralCombatSeconds { get; set; }
    public double GeneralAverageDps { get; set; }
    public long BossDamageDealt { get; set; }
    public double BossCombatSeconds { get; set; }
    public double BossAverageDps { get; set; }
}

public sealed class SessionMetricsSnapshot
{
    public DateTime SessionStartUtc { get; set; }
    public double ElapsedSeconds { get; set; }
    public int Level { get; set; }
    public double ExperiencePercent { get; set; }
    public long ExperienceLeftThisLevel { get; set; }
    public long XpGained { get; set; }
    public double XpPerHour { get; set; }
    public double? EstimatedSecondsToNextLevel { get; set; }

    public uint CurrentGold { get; set; }
    public long GoldGained { get; set; }
    public double GoldPerHour { get; set; }

    public double FarmingProfitEx { get; set; }
    public double FarmingProfitPerHour { get; set; }
    public double MarketProfitEx { get; set; }
    public double MarketProfitPerHour { get; set; }
    public double CombinedProfitEx { get; set; }
    public double CombinedProfitPerHour { get; set; }

    public int ZonesVisited { get; set; }
    public double ZonesPerHour { get; set; }
    public double? AverageZoneSeconds { get; set; }
    public int SessionDeaths { get; set; }

    public int LootedCount { get; set; }
    public int CurrencyLootedCount { get; set; }
    public int UniqueLootedCount { get; set; }
    public int MarketTradeCount { get; set; }
    public List<LootDropInfo> RecentDrops { get; set; } = new();
    public long TotalDamageDealt { get; set; }
    public double GeneralCombatSeconds { get; set; }
    public double GeneralAverageDps { get; set; }
    public long BossDamageDealt { get; set; }
    public double BossCombatSeconds { get; set; }
    public double BossAverageDps { get; set; }
}
