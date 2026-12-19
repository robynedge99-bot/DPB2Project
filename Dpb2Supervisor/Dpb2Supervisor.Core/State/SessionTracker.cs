using System;
using System.Collections.Generic;
using Dpb2Supervisor.Core.Models;

namespace Dpb2Supervisor.Core.State;

/// <summary>
/// Tracks live XP/h, Profit/h (farming + market), Gold/h, zone pace, and session deaths.
/// </summary>
public sealed class SessionTracker
{
    private readonly object _lock = new();
    private DateTime _sessionStartUtc;
    private bool _hasBaseline;

    private long _lastExperience;
    private long _xpGained;
    private int _currentLevel;
    private double _experiencePercent;
    private long _experienceLeftThisLevel;

    private uint _lastGold;
    private uint _currentGold;
    private long _goldGained;

    private uint _lastAreaHash;
    private DateTime _zoneStartUtc;
    private int _zonesVisited;
    private double _completedZoneSeconds;
    private int _completedZoneCount;

    private bool _wasDead;
    private int _sessionDeaths;

    private bool _hasBotBaseline;
    private double _farmingBaselineEx;
    private double _farmingCarryOverEx;
    private double _lastBotFarmingProfitEx;
    private double _marketBaselineEx;
    private int _lootBaseline;
    private int _lootCarryOver;
    private int _lastBotLootCount;
    private int _currencyBaseline;
    private int _currencyCarryOver;
    private int _lastBotCurrencyCount;
    private int _uniqueBaseline;
    private int _uniqueCarryOver;
    private int _lastBotUniqueCount;
    private int _tradeBaseline;

    private BotSessionStatsDto? _latestBotStats;

    public SessionTracker(DateTime? nowUtc = null)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        _sessionStartUtc = now;
        _zoneStartUtc = now;
    }

    public void Update(HealthSnapshot? snapshot, BotSessionStatsDto? botStats = null, DateTime? nowUtc = null)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        lock (_lock)
        {
            if (botStats != null)
            {
                if (!_hasBotBaseline)
                {
                    _hasBotBaseline = true;
                    _farmingBaselineEx = 0; // farmingProfitEx is already per-bot-session
                    _farmingCarryOverEx = 0;
                    _marketBaselineEx = botStats.MarketRealizedProfitEx;
                    _lootBaseline = 0;
                    _lootCarryOver = 0;
                    _currencyBaseline = 0;
                    _currencyCarryOver = 0;
                    _uniqueBaseline = 0;
                    _uniqueCarryOver = 0;
                    _tradeBaseline = botStats.MarketTradeCount;
                }
                else
                {
                    // Bot restarted and reset its internal counters — carry forward prior run totals
                    bool botRestarted = botStats.FarmingProfitEx < _lastBotFarmingProfitEx ||
                                        botStats.LootedCount < _lastBotLootCount ||
                                        botStats.CurrencyLootedCount < _lastBotCurrencyCount ||
                                        botStats.UniqueLootedCount < _lastBotUniqueCount;
                    if (botRestarted)
                    {
                        _farmingCarryOverEx += Math.Max(0, _lastBotFarmingProfitEx - _farmingBaselineEx);
                        _farmingBaselineEx = 0;
                        _lootCarryOver += Math.Max(0, _lastBotLootCount - _lootBaseline);
                        _lootBaseline = 0;
                        _currencyCarryOver += Math.Max(0, _lastBotCurrencyCount - _currencyBaseline);
                        _currencyBaseline = 0;
                        _uniqueCarryOver += Math.Max(0, _lastBotUniqueCount - _uniqueBaseline);
                        _uniqueBaseline = 0;
                    }
                }
                _lastBotFarmingProfitEx = botStats.FarmingProfitEx;
                _lastBotLootCount = botStats.LootedCount;
                _lastBotCurrencyCount = botStats.CurrencyLootedCount;
                _lastBotUniqueCount = botStats.UniqueLootedCount;
                _latestBotStats = botStats;
            }

            if (snapshot == null || !snapshot.InGame)
                return;

            bool isMinimalFallback = snapshot.Gold == 0 &&
                                     snapshot.Experience == 0 &&
                                     string.Equals(snapshot.Position, "None", StringComparison.OrdinalIgnoreCase);

            if (!_hasBaseline)
            {
                if (isMinimalFallback)
                    return;

                _hasBaseline = true;
                _lastExperience = snapshot.Experience;
                _currentLevel = snapshot.Level;
                _experiencePercent = snapshot.ExperiencePercent;
                _experienceLeftThisLevel = snapshot.ExperienceLeftThisLevel;
                _lastGold = snapshot.Gold;
                _currentGold = snapshot.Gold;
                _lastAreaHash = snapshot.AreaHash;
                _zoneStartUtc = now;
                _wasDead = snapshot.IsDead;
                return;
            }

            if (!isMinimalFallback)
            {
                if (snapshot.Experience > _lastExperience && _lastExperience > 0)
                {
                    _xpGained += snapshot.Experience - _lastExperience;
                }
                _lastExperience = snapshot.Experience;
                _currentLevel = snapshot.Level;
                _experiencePercent = snapshot.ExperiencePercent;
                _experienceLeftThisLevel = snapshot.ExperienceLeftThisLevel;

                if (snapshot.Gold > _lastGold)
                {
                    _goldGained += snapshot.Gold - _lastGold;
                }
                _lastGold = snapshot.Gold;
                _currentGold = snapshot.Gold;

                if (!_wasDead && snapshot.IsDead)
                {
                    _sessionDeaths++;
                }
                _wasDead = snapshot.IsDead;
            }

            if (snapshot.AreaHash != 0 && snapshot.AreaHash != _lastAreaHash)
            {
                if (_lastAreaHash != 0)
                {
                    _completedZoneSeconds += Math.Max(0, (now - _zoneStartUtc).TotalSeconds);
                    _completedZoneCount++;
                }
                _zonesVisited++;
                _lastAreaHash = snapshot.AreaHash;
                _zoneStartUtc = now;
            }
        }
    }

    public SessionMetricsSnapshot GetSnapshot(DateTime? nowUtc = null)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        lock (_lock)
        {
            double elapsedSeconds = Math.Max(1.0, (now - _sessionStartUtc).TotalSeconds);
            double hours = elapsedSeconds / 3600.0;

            double xpPerHour = _xpGained / hours;
            double? etaSeconds = (xpPerHour > 0 && _experienceLeftThisLevel > 0)
                ? (_experienceLeftThisLevel / xpPerHour) * 3600.0
                : null;

            double farmingEx = _farmingCarryOverEx + (_latestBotStats != null
                ? Math.Max(0, _latestBotStats.FarmingProfitEx - _farmingBaselineEx)
                : 0);
            double marketEx = _latestBotStats != null
                ? Math.Max(0, _latestBotStats.MarketRealizedProfitEx - _marketBaselineEx)
                : 0;
            double combinedEx = farmingEx + marketEx;

            int looted = _lootCarryOver + (_latestBotStats != null ? Math.Max(0, _latestBotStats.LootedCount - _lootBaseline) : 0);
            int currencyLooted = _currencyCarryOver + (_latestBotStats != null ? Math.Max(0, _latestBotStats.CurrencyLootedCount - _currencyBaseline) : 0);
            int uniqueLooted = _uniqueCarryOver + (_latestBotStats != null ? Math.Max(0, _latestBotStats.UniqueLootedCount - _uniqueBaseline) : 0);
            int trades = _latestBotStats != null ? Math.Max(0, _latestBotStats.MarketTradeCount - _tradeBaseline) : 0;

            return new SessionMetricsSnapshot
            {
                SessionStartUtc = _sessionStartUtc,
                ElapsedSeconds = Math.Round(elapsedSeconds, 1),
                Level = _currentLevel,
                ExperiencePercent = Math.Round(_experiencePercent, 2),
                ExperienceLeftThisLevel = _experienceLeftThisLevel,
                XpGained = _xpGained,
                XpPerHour = Math.Round(xpPerHour, 0),
                EstimatedSecondsToNextLevel = etaSeconds.HasValue ? Math.Round(etaSeconds.Value, 0) : null,
                CurrentGold = _currentGold,
                GoldGained = _goldGained,
                GoldPerHour = Math.Round(_goldGained / hours, 0),
                FarmingProfitEx = Math.Round(farmingEx, 2),
                FarmingProfitPerHour = Math.Round(farmingEx / hours, 2),
                MarketProfitEx = Math.Round(marketEx, 2),
                MarketProfitPerHour = Math.Round(marketEx / hours, 2),
                CombinedProfitEx = Math.Round(combinedEx, 2),
                CombinedProfitPerHour = Math.Round(combinedEx / hours, 2),
                ZonesVisited = _zonesVisited,
                ZonesPerHour = Math.Round(_zonesVisited / hours, 1),
                AverageZoneSeconds = _completedZoneCount > 0
                    ? Math.Round(_completedZoneSeconds / _completedZoneCount, 1)
                    : null,
                SessionDeaths = _sessionDeaths,
                LootedCount = looted,
                CurrencyLootedCount = currencyLooted,
                UniqueLootedCount = uniqueLooted,
                MarketTradeCount = trades,
                RecentDrops = _latestBotStats?.RecentDrops != null
                    ? new List<LootDropInfo>(_latestBotStats.RecentDrops)
                    : new List<LootDropInfo>(),
                TotalDamageDealt = _latestBotStats?.TotalDamageDealt ?? 0,
                GeneralCombatSeconds = _latestBotStats?.GeneralCombatSeconds ?? 0,
                GeneralAverageDps = _latestBotStats?.GeneralAverageDps ?? 0,
                BossDamageDealt = _latestBotStats?.BossDamageDealt ?? 0,
                BossCombatSeconds = _latestBotStats?.BossCombatSeconds ?? 0,
                BossAverageDps = _latestBotStats?.BossAverageDps ?? 0
            };
        }
    }

    public void Reset(DateTime? nowUtc = null)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        lock (_lock)
        {
            _sessionStartUtc = now;
            _xpGained = 0;
            _goldGained = 0;
            _lastAreaHash = 0;
            _zonesVisited = 0;
            _completedZoneSeconds = 0;
            _completedZoneCount = 0;
            _zoneStartUtc = now;
            _sessionDeaths = 0;
            _farmingCarryOverEx = 0;
            _lootCarryOver = 0;
            _currencyCarryOver = 0;
            _uniqueCarryOver = 0;

            if (_latestBotStats != null)
            {
                _hasBotBaseline = true;
                _farmingBaselineEx = _latestBotStats.FarmingProfitEx;
                _lastBotFarmingProfitEx = _latestBotStats.FarmingProfitEx;
                _marketBaselineEx = _latestBotStats.MarketRealizedProfitEx;
                _lootBaseline = _latestBotStats.LootedCount;
                _lastBotLootCount = _latestBotStats.LootedCount;
                _currencyBaseline = _latestBotStats.CurrencyLootedCount;
                _lastBotCurrencyCount = _latestBotStats.CurrencyLootedCount;
                _uniqueBaseline = _latestBotStats.UniqueLootedCount;
                _lastBotUniqueCount = _latestBotStats.UniqueLootedCount;
                _tradeBaseline = _latestBotStats.MarketTradeCount;
            }
        }
    }
}
