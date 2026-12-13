using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DreamPoeBot.Loki.Common;
using log4net;
using Newtonsoft.Json;

namespace ForbiddenRitesSuite.Bot
{
    public sealed class MapOutcomeRecord
    {
        public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
        public string AreaId { get; set; } = string.Empty;
        public string AreaName { get; set; } = string.Empty;
        public uint AreaHash { get; set; }
        public int WaystoneTier { get; set; }
        public bool IsSixMod { get; set; }
        public bool IsVaalCorrupted { get; set; }
        public string Outcome { get; set; } = "Completed";
        public int DeathsInMap { get; set; }
        public double DurationSeconds { get; set; }
        public long XpDelta { get; set; }
        public double FarmingProfitExDelta { get; set; }
        public int T15PlusWaystonesDropped { get; set; }
        public bool HasBoss { get; set; }
        public bool IsIrradiated { get; set; }
        public bool IsCorrupted { get; set; }
        public int LeagueMechanicCount { get; set; }
        public List<string> MapModStats { get; set; } = new List<string>();
        public double GeneralAverageDps { get; set; }
        public double BossAverageDps { get; set; }
    }

    public sealed class DeathSummaryHitSnapshot
    {
        public string AttackerName { get; set; } = string.Empty;
        public string AttackerMetadata { get; set; } = string.Empty;
        public int? MsBeforeLastHit { get; set; }
        public long Taken { get; set; }
        public uint Physical { get; set; }
        public uint Fire { get; set; }
        public uint Cold { get; set; }
        public uint Lightning { get; set; }
        public uint Chaos { get; set; }
    }

    public sealed class DeathSummarySnapshot
    {
        public float DurationSeconds { get; set; }
        public long DamageTaken { get; set; }
        public int HitsTaken { get; set; }
        public long PhysicalTaken { get; set; }
        public long PhysicalDotTaken { get; set; }
        public long FireTaken { get; set; }
        public long FireDotTaken { get; set; }
        public long ColdTaken { get; set; }
        public long ColdDotTaken { get; set; }
        public long LightningTaken { get; set; }
        public long LightningDotTaken { get; set; }
        public long ChaosTaken { get; set; }
        public long ChaosDotTaken { get; set; }
        public List<string> Attackers { get; set; } = new List<string>();
        public List<string> Debuffs { get; set; } = new List<string>();
        public List<string> Buffs { get; set; } = new List<string>();
        public List<DeathSummaryHitSnapshot> TopHits { get; set; } = new List<DeathSummaryHitSnapshot>();
    }

    public sealed class DeathEventRecord
    {
        public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
        public string AreaId { get; set; } = string.Empty;
        public string AreaName { get; set; } = string.Empty;
        public uint AreaHash { get; set; }
        public int WaystoneTier { get; set; }
        public int DeathsInCurrentMap { get; set; }
        public string Position { get; set; } = string.Empty;
        public int MaxHealth { get; set; }
        public int EnergyShieldMax { get; set; }
        public List<string> NearbyMonsters { get; set; } = new List<string>();
        public List<string> NearbyEffects { get; set; } = new List<string>();
        public List<string> PlayerAuras { get; set; } = new List<string>();
        public List<string> MapModStats { get; set; } = new List<string>();
        public List<string> BlacklistedStatsAdded { get; set; } = new List<string>();
        public DeathSummarySnapshot DeathSummary { get; set; }
    }

    public sealed class ModEwmaEntry
    {
        public int SampleCount { get; set; }
        public double DeathEwma { get; set; }
    }

    public sealed class AtlasAttributeEwma
    {
        public int SampleCount { get; set; }
        public double EwmaValue { get; set; }
    }

    public sealed class WaystoneLearnerState
    {
        public int SixModSampleCount { get; set; }
        public double SixModDeathEwma { get; set; }
        public HashSet<string> BlacklistedMapStats { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, ModEwmaEntry> PerModDeathEwma { get; set; } = new Dictionary<string, ModEwmaEntry>(StringComparer.OrdinalIgnoreCase);
        public AtlasAttributeEwma BaselineEv { get; set; } = new AtlasAttributeEwma();
        public AtlasAttributeEwma BossEv { get; set; } = new AtlasAttributeEwma();
        public AtlasAttributeEwma IrradiatedEv { get; set; } = new AtlasAttributeEwma();
        public AtlasAttributeEwma CorruptedEv { get; set; } = new AtlasAttributeEwma();
        public AtlasAttributeEwma LeagueEv { get; set; } = new AtlasAttributeEwma();
    }

    public sealed class BanditArmStats
    {
        public int Pulls { get; set; }
        public double TotalReward { get; set; }
        public double EwmaReward { get; set; }
    }

    public sealed class RareCalibrationEntry
    {
        public int SampleCount { get; set; }
        public double EwmaMultiplier { get; set; } = 1.0;
    }

    public sealed class FaustusPairStats
    {
        public int Successes { get; set; }
        public int Failures { get; set; }
        public double EwmaFillMinutes { get; set; } = 5.0;
    }

    public sealed class MarketLearnerState
    {
        public Dictionary<string, Dictionary<int, BanditArmStats>> UndercutBandits { get; set; } =
            new Dictionary<string, Dictionary<int, BanditArmStats>>(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, RareCalibrationEntry> RareCalibration { get; set; } =
            new Dictionary<string, RareCalibrationEntry>(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, FaustusPairStats> FaustusPairs { get; set; } =
            new Dictionary<string, FaustusPairStats>(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class ListedMerchantItemsState
    {
        public Dictionary<string, DateTime> ListedItemTimestampsUtc { get; set; } =
            new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, int> ItemRepriceStage { get; set; } =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Non-blocking, bounded offline/online learner for Waystone risk, Atlas EV multipliers,
    /// Ange MerchantUI undercut bandits, Rare valuation calibration, and Faustus fill-rate scoring.
    /// All hot-path calls are synchronous in-memory updates or ConcurrentQueue enqueues; disk I/O
    /// is isolated to Initialize/LoadFromDisk/FlushToDisk.
    /// </summary>
    public static class BotLearnerService
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();
        private static readonly object SyncLock = new object();

        private const int MaxQueuedJsonlRecords = 512;
        private const int MinWaystoneSamples = 5;
        private const int MinAtlasSamples = 10;
        private const int MinMarketSamples = 5;
        private const double EwmaAlpha = 0.20;
        private const double SixModBlockThreshold = 0.25;
        private static readonly int[] UndercutArms = { 5, 10, 15, 20, 25 };

        private static readonly ConcurrentQueue<MapOutcomeRecord> PendingMapOutcomes = new ConcurrentQueue<MapOutcomeRecord>();
        private static readonly ConcurrentQueue<DeathEventRecord> PendingDeathEvents = new ConcurrentQueue<DeathEventRecord>();

        private static string _learnerDir = Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, "Plugins", "ForbiddenRitesBot", "Learner");

        private static bool _initialized;
        private static bool _waystoneDirty;
        private static bool _marketDirty;
        private static bool _listedItemsDirty;

        private static WaystoneLearnerState _waystoneState = new WaystoneLearnerState();
        private static MarketLearnerState _marketState = new MarketLearnerState();
        private static ListedMerchantItemsState _listedItemsState = new ListedMerchantItemsState();

        private static string MapOutcomesPath => Path.Combine(_learnerDir, "MapOutcomes.jsonl");
        private static string DeathEventsPath => Path.Combine(_learnerDir, "DeathEvents.jsonl");
        private static string WaystoneStatePath => Path.Combine(_learnerDir, "WaystoneLearnerState.json");
        private static string MarketStatePath => Path.Combine(_learnerDir, "MarketLearnerState.json");
        private static string ListedItemsPath => Path.Combine(_learnerDir, "ListedMerchantItems.json");

        public static void Initialize(string pluginDir)
        {
            lock (SyncLock)
            {
                if (!string.IsNullOrWhiteSpace(pluginDir))
                {
                    _learnerDir = Path.Combine(pluginDir, "Learner");
                }
                LoadFromDiskLocked();
                _initialized = true;
            }
        }

        public static void LoadFromDisk()
        {
            lock (SyncLock)
            {
                LoadFromDiskLocked();
                _initialized = true;
            }
        }

        public static void FlushToDisk()
        {
            List<string> mapLines = null;
            List<string> deathLines = null;
            string waystoneJson = null;
            string marketJson = null;
            string listedItemsJson = null;

            if (!PendingMapOutcomes.IsEmpty)
            {
                mapLines = new List<string>();
                while (PendingMapOutcomes.TryDequeue(out var rec))
                {
                    if (rec != null)
                        mapLines.Add(JsonConvert.SerializeObject(rec));
                }
            }

            if (!PendingDeathEvents.IsEmpty)
            {
                deathLines = new List<string>();
                while (PendingDeathEvents.TryDequeue(out var rec))
                {
                    if (rec != null)
                        deathLines.Add(JsonConvert.SerializeObject(rec));
                }
            }

            lock (SyncLock)
            {
                if (_waystoneDirty)
                {
                    waystoneJson = JsonConvert.SerializeObject(_waystoneState, Formatting.Indented);
                    _waystoneDirty = false;
                }
                if (_marketDirty)
                {
                    marketJson = JsonConvert.SerializeObject(_marketState, Formatting.Indented);
                    _marketDirty = false;
                }
                if (_listedItemsDirty)
                {
                    listedItemsJson = JsonConvert.SerializeObject(_listedItemsState, Formatting.Indented);
                    _listedItemsDirty = false;
                }
            }

            try
            {
                if ((mapLines != null && mapLines.Count > 0) ||
                    (deathLines != null && deathLines.Count > 0) ||
                    waystoneJson != null || marketJson != null || listedItemsJson != null)
                {
                    Directory.CreateDirectory(_learnerDir);
                }

                if (mapLines != null && mapLines.Count > 0)
                    File.AppendAllLines(MapOutcomesPath, mapLines);

                if (deathLines != null && deathLines.Count > 0)
                    File.AppendAllLines(DeathEventsPath, deathLines);

                if (waystoneJson != null)
                    WriteAtomicText(WaystoneStatePath, waystoneJson);

                if (marketJson != null)
                    WriteAtomicText(MarketStatePath, marketJson);

                if (listedItemsJson != null)
                    WriteAtomicText(ListedItemsPath, listedItemsJson);
            }
            catch (Exception ex)
            {
                Log.WarnFormat("[BotLearnerService] FlushToDisk failed: {0}", ex.Message);
            }
        }

        public static void RecordMapOutcome(MapOutcomeRecord record)
        {
            if (record == null)
                return;

            EnsureInitialized();

            double deathSignal = record.DeathsInMap > 0 ? 1.0 : 0.0;
            double mapEv = SanitizeFinite(record.FarmingProfitExDelta, 0.0)
                + (2.0 * Math.Max(0, record.T15PlusWaystonesDropped))
                - (5.0 * Math.Max(0, record.DeathsInMap));
            mapEv = Math.Clamp(mapEv, -50.0, 500.0);

            lock (SyncLock)
            {
                if (record.IsSixMod)
                {
                    _waystoneState.SixModSampleCount++;
                    _waystoneState.SixModDeathEwma = UpdateEwma(
                        _waystoneState.SixModDeathEwma,
                        deathSignal,
                        _waystoneState.SixModSampleCount,
                        0.0,
                        1.0);
                }

                if (record.MapModStats != null)
                {
                    foreach (string rawStat in record.MapModStats)
                    {
                        if (string.IsNullOrWhiteSpace(rawStat))
                            continue;
                        string stat = rawStat.Trim();
                        if (!_waystoneState.PerModDeathEwma.TryGetValue(stat, out var entry) || entry == null)
                        {
                            entry = new ModEwmaEntry();
                            _waystoneState.PerModDeathEwma[stat] = entry;
                        }
                        entry.SampleCount++;
                        entry.DeathEwma = UpdateEwma(entry.DeathEwma, deathSignal, entry.SampleCount, 0.0, 1.0);
                    }
                }

                UpdateAtlasEwma(_waystoneState.BaselineEv, mapEv);
                if (record.HasBoss) UpdateAtlasEwma(_waystoneState.BossEv, mapEv);
                if (record.IsIrradiated) UpdateAtlasEwma(_waystoneState.IrradiatedEv, mapEv);
                if (record.IsCorrupted) UpdateAtlasEwma(_waystoneState.CorruptedEv, mapEv);
                if (record.LeagueMechanicCount > 0) UpdateAtlasEwma(_waystoneState.LeagueEv, mapEv);

                _waystoneDirty = true;

                var multsNow = GetAtlasFarmMultipliers();
                Log.InfoFormat(
                    "[BotLearner] Map '{0}' (T{1}, {2}, Ex={3:F2}, T15+={4}, Deaths={5}) -> Atlas={6}/{7} | 6mod={8}/{9} (EWMA={10:F2}) | Blacklist={11} | Mult(B/I/C/L)={12:F2}/{13:F2}/{14:F2}/{15:F2}",
                    record.AreaName, record.WaystoneTier, record.Outcome, record.FarmingProfitExDelta,
                    record.T15PlusWaystonesDropped, record.DeathsInMap,
                    _waystoneState.BaselineEv.SampleCount, MinAtlasSamples,
                    _waystoneState.SixModSampleCount, MinWaystoneSamples, _waystoneState.SixModDeathEwma,
                    _waystoneState.BlacklistedMapStats.Count,
                    multsNow.BossMult, multsNow.IrradiatedMult, multsNow.CorruptedMult, multsNow.LeagueMult);
            }

            EnqueueBounded(PendingMapOutcomes, record);
        }

        public static void RecordDeathEvent(DeathEventRecord record)
        {
            if (record == null)
                return;

            EnsureInitialized();

            lock (SyncLock)
            {
                if (record.BlacklistedStatsAdded != null)
                {
                    foreach (string stat in record.BlacklistedStatsAdded)
                    {
                        if (!string.IsNullOrWhiteSpace(stat))
                            _waystoneState.BlacklistedMapStats.Add(stat.Trim());
                    }
                    if (record.BlacklistedStatsAdded.Count > 0)
                        _waystoneDirty = true;
                }
            }

            EnqueueBounded(PendingDeathEvents, record);
        }

        public static bool ShouldBlockSixModOrVaal(int runnableT15Count)
        {
            EnsureInitialized();
            lock (SyncLock)
            {
                bool sixModUnsafe = _waystoneState.SixModSampleCount >= MinWaystoneSamples &&
                                    SanitizeFinite(_waystoneState.SixModDeathEwma, 0.0) >= SixModBlockThreshold;
                return sixModUnsafe || runnableT15Count < 4;
            }
        }

        public static double GetSixModDeathEwma()
        {
            EnsureInitialized();
            lock (SyncLock)
            {
                return Math.Clamp(SanitizeFinite(_waystoneState.SixModDeathEwma, 0.0), 0.0, 1.0);
            }
        }

        public static int GetSixModSampleCount()
        {
            EnsureInitialized();
            lock (SyncLock)
            {
                return Math.Max(0, _waystoneState.SixModSampleCount);
            }
        }

        public static int GetDynamicStepDownMapCount(bool backToBackDeath)
        {
            EnsureInitialized();
            lock (SyncLock)
            {
                bool sixModHighRisk = _waystoneState.SixModSampleCount >= MinWaystoneSamples &&
                                      SanitizeFinite(_waystoneState.SixModDeathEwma, 0.0) >= SixModBlockThreshold;
                return (backToBackDeath || sixModHighRisk) ? 3 : 2;
            }
        }

        public static IReadOnlyCollection<string> GetPersistedBlacklistedMapStats()
        {
            EnsureInitialized();
            lock (SyncLock)
            {
                return _waystoneState.BlacklistedMapStats.ToList();
            }
        }

        public static bool IsModStatProvenDangerous(string statName, int minSamples = MinWaystoneSamples, double minDeathEwma = 0.30)
        {
            if (string.IsNullOrWhiteSpace(statName))
                return false;

            EnsureInitialized();
            lock (SyncLock)
            {
                if (_waystoneState.PerModDeathEwma.TryGetValue(statName.Trim(), out var entry) && entry != null)
                {
                    return entry.SampleCount >= Math.Max(1, minSamples) &&
                           SanitizeFinite(entry.DeathEwma, 0.0) >= minDeathEwma;
                }
                return false;
            }
        }

        public static bool AddPersistedBlacklistedMapStat(string statName)
        {
            if (string.IsNullOrWhiteSpace(statName))
                return false;

            EnsureInitialized();
            lock (SyncLock)
            {
                bool added = _waystoneState.BlacklistedMapStats.Add(statName.Trim());
                if (added)
                    _waystoneDirty = true;
                return added;
            }
        }

        public static (double BossMult, double IrradiatedMult, double CorruptedMult, double LeagueMult) GetAtlasFarmMultipliers()
        {
            EnsureInitialized();
            lock (SyncLock)
            {
                double baseline = _waystoneState.BaselineEv.SampleCount >= MinAtlasSamples
                    ? SanitizeFinite(_waystoneState.BaselineEv.EwmaValue, 0.0)
                    : 0.0;

                return (
                    ComputeAtlasMultiplier(_waystoneState.BossEv, baseline),
                    ComputeAtlasMultiplier(_waystoneState.IrradiatedEv, baseline),
                    ComputeAtlasMultiplier(_waystoneState.CorruptedEv, baseline),
                    ComputeAtlasMultiplier(_waystoneState.LeagueEv, baseline)
                );
            }
        }

        public static int SelectUndercutPercent(string category)
        {
            EnsureInitialized();
            string key = string.IsNullOrWhiteSpace(category) ? "Rare_Gear" : category.Trim();

            lock (SyncLock)
            {
                if (!_marketState.UndercutBandits.TryGetValue(key, out var arms) || arms == null)
                    return 15;

                int totalPulls = 0;
                foreach (int arm in UndercutArms)
                {
                    if (arms.TryGetValue(arm, out var stats) && stats != null)
                        totalPulls += Math.Max(0, stats.Pulls);
                }

                if (totalPulls < MinMarketSamples)
                    return 15;

                // Ensure every arm is sampled at least once before pure UCB1 exploitation.
                foreach (int arm in UndercutArms)
                {
                    if (!arms.TryGetValue(arm, out var stats) || stats == null || stats.Pulls <= 0)
                        return arm;
                }

                double maxReward = 1.0;
                foreach (int arm in UndercutArms)
                {
                    if (arms.TryGetValue(arm, out var stats) && stats != null)
                    {
                        double r = SanitizeFinite(stats.EwmaReward, 0.0);
                        if (r > maxReward) maxReward = r;
                    }
                }

                int bestArm = 15;
                double bestScore = double.NegativeInfinity;
                double logTotal = Math.Log(Math.Max(2, totalPulls));

                foreach (int arm in UndercutArms)
                {
                    var stats = arms[arm];
                    double normalizedMean = Math.Clamp(SanitizeFinite(stats.EwmaReward, 0.0) / maxReward, 0.0, 1.0);
                    double explore = Math.Sqrt((2.0 * logTotal) / Math.Max(1, stats.Pulls));
                    double ucb = normalizedMean + 0.5 * explore;
                    if (double.IsFinite(ucb) && ucb > bestScore)
                    {
                        bestScore = ucb;
                        bestArm = arm;
                    }
                }

                return Math.Clamp(bestArm, 5, 25);
            }
        }

        public static void RecordMerchantSaleOrExpiry(string category, int undercutPct, double exaltPerHourListed, bool sold)
        {
            EnsureInitialized();
            string key = string.IsNullOrWhiteSpace(category) ? "Rare_Gear" : category.Trim();
            int arm = NearestUndercutArm(undercutPct);
            double reward = sold ? Math.Clamp(SanitizeFinite(exaltPerHourListed, 0.0), 0.0, 1000.0) : 0.0;

            lock (SyncLock)
            {
                if (!_marketState.UndercutBandits.TryGetValue(key, out var arms) || arms == null)
                {
                    arms = new Dictionary<int, BanditArmStats>();
                    _marketState.UndercutBandits[key] = arms;
                }

                if (!arms.TryGetValue(arm, out var stats) || stats == null)
                {
                    stats = new BanditArmStats();
                    arms[arm] = stats;
                }

                stats.Pulls++;
                stats.TotalReward = SanitizeFinite(stats.TotalReward + reward, 0.0);
                stats.EwmaReward = UpdateEwma(stats.EwmaReward, reward, stats.Pulls, 0.0, 1000.0);
                _marketDirty = true;
            }
        }

        public static double GetRareCalibrationMultiplier(string itemClass, string scoreBucket)
        {
            EnsureInitialized();
            string key = BuildRareKey(itemClass, scoreBucket);

            lock (SyncLock)
            {
                if (_marketState.RareCalibration.TryGetValue(key, out var entry) &&
                    entry != null &&
                    entry.SampleCount >= MinMarketSamples)
                {
                    return Math.Clamp(SanitizeFinite(entry.EwmaMultiplier, 1.0), 0.6, 1.8);
                }
                return 1.0;
            }
        }

        public static void RecordRareValuationSample(string itemClass, string scoreBucket, double tier3OrSaleEx, double heuristicEx)
        {
            if (!double.IsFinite(tier3OrSaleEx) || !double.IsFinite(heuristicEx) || heuristicEx <= 0.0 || tier3OrSaleEx <= 0.0)
                return;

            EnsureInitialized();
            string key = BuildRareKey(itemClass, scoreBucket);
            double ratio = Math.Clamp(tier3OrSaleEx / heuristicEx, 0.6, 1.8);

            lock (SyncLock)
            {
                if (!_marketState.RareCalibration.TryGetValue(key, out var entry) || entry == null)
                {
                    entry = new RareCalibrationEntry();
                    _marketState.RareCalibration[key] = entry;
                }

                entry.SampleCount++;
                entry.EwmaMultiplier = entry.SampleCount == 1
                    ? ratio
                    : Math.Clamp((EwmaAlpha * ratio) + ((1.0 - EwmaAlpha) * SanitizeFinite(entry.EwmaMultiplier, 1.0)), 0.6, 1.8);
                _marketDirty = true;
            }
        }

        public static double ScoreFaustusPairThompson(string pairKey)
        {
            if (string.IsNullOrWhiteSpace(pairKey))
                return 0.5;

            EnsureInitialized();
            string key = pairKey.Trim();

            lock (SyncLock)
            {
                double alpha = 1.0;
                double beta = 1.0;
                double fillMinutes = 5.0;

                if (_marketState.FaustusPairs.TryGetValue(key, out var stats) && stats != null)
                {
                    alpha += Math.Max(0, stats.Successes);
                    beta += Math.Max(0, stats.Failures);
                    fillMinutes = Math.Clamp(SanitizeFinite(stats.EwmaFillMinutes, 5.0), 0.2, 120.0);
                }

                double thompson = SampleBeta(alpha, beta);
                double latencyFactor = 1.0 / (1.0 + (fillMinutes / 30.0));
                double score = thompson * latencyFactor;
                return Math.Clamp(SanitizeFinite(score, 0.5), 0.0, 1.0);
            }
        }

        public static void RecordFaustusPairOutcome(string pairKey, bool filled, double fillMinutes)
        {
            if (string.IsNullOrWhiteSpace(pairKey))
                return;

            EnsureInitialized();
            string key = pairKey.Trim();
            double safeMinutes = Math.Clamp(SanitizeFinite(fillMinutes, 5.0), 0.1, 240.0);

            lock (SyncLock)
            {
                if (!_marketState.FaustusPairs.TryGetValue(key, out var stats) || stats == null)
                {
                    stats = new FaustusPairStats();
                    _marketState.FaustusPairs[key] = stats;
                }

                if (filled)
                {
                    stats.Successes++;
                    int totalFilled = stats.Successes;
                    stats.EwmaFillMinutes = totalFilled == 1
                        ? safeMinutes
                        : Math.Clamp((EwmaAlpha * safeMinutes) + ((1.0 - EwmaAlpha) * SanitizeFinite(stats.EwmaFillMinutes, 5.0)), 0.1, 240.0);
                }
                else
                {
                    stats.Failures++;
                }

                _marketDirty = true;
            }
        }

        public static void SaveListedMerchantItems(Dictionary<string, DateTime> timestamps, Dictionary<string, int> stages)
        {
            EnsureInitialized();
            lock (SyncLock)
            {
                _listedItemsState.ListedItemTimestampsUtc = timestamps != null
                    ? new Dictionary<string, DateTime>(timestamps, StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

                _listedItemsState.ItemRepriceStage = stages != null
                    ? new Dictionary<string, int>(stages, StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

                _listedItemsDirty = true;
            }
        }

        public static void LoadListedMerchantItems(out Dictionary<string, DateTime> timestamps, out Dictionary<string, int> stages)
        {
            EnsureInitialized();
            lock (SyncLock)
            {
                timestamps = new Dictionary<string, DateTime>(_listedItemsState.ListedItemTimestampsUtc, StringComparer.OrdinalIgnoreCase);
                stages = new Dictionary<string, int>(_listedItemsState.ItemRepriceStage, StringComparer.OrdinalIgnoreCase);
            }
        }

        public static object GetDiagnosticsSnapshot()
        {
            EnsureInitialized();
            lock (SyncLock)
            {
                var mults = GetAtlasFarmMultipliers();
                return new
                {
                    learnerDir = _learnerDir,
                    pendingMapOutcomes = PendingMapOutcomes.Count,
                    pendingDeathEvents = PendingDeathEvents.Count,
                    thresholds = new
                    {
                        minWaystoneSamples = MinWaystoneSamples,
                        minAtlasSamples = MinAtlasSamples,
                        minMarketSamples = MinMarketSamples,
                        sixModBlockThreshold = SixModBlockThreshold
                    },
                    waystone = new
                    {
                        sixModSampleCount = _waystoneState.SixModSampleCount,
                        sixModDeathEwma = Math.Round(GetSixModDeathEwma(), 4),
                        blacklistedStatsCount = _waystoneState.BlacklistedMapStats.Count,
                        blacklistedMapStats = _waystoneState.BlacklistedMapStats.OrderBy(s => s).ToList(),
                        atlasBaselineSamples = _waystoneState.BaselineEv.SampleCount,
                        atlasSampleCounts = new
                        {
                            boss = _waystoneState.BossEv.SampleCount,
                            irradiated = _waystoneState.IrradiatedEv.SampleCount,
                            corrupted = _waystoneState.CorruptedEv.SampleCount,
                            league = _waystoneState.LeagueEv.SampleCount
                        },
                        atlasMultipliers = new
                        {
                            boss = Math.Round(mults.BossMult, 3),
                            irradiated = Math.Round(mults.IrradiatedMult, 3),
                            corrupted = Math.Round(mults.CorruptedMult, 3),
                            league = Math.Round(mults.LeagueMult, 3)
                        }
                    },
                    market = new
                    {
                        undercutCategories = _marketState.UndercutBandits.Count,
                        rareCalibrationBuckets = _marketState.RareCalibration.Count,
                        faustusPairs = _marketState.FaustusPairs.Count,
                        listedItemsTracked = _listedItemsState.ListedItemTimestampsUtc.Count
                    }
                };
            }
        }

        private static void EnsureInitialized()
        {
            if (_initialized)
                return;
            lock (SyncLock)
            {
                if (_initialized)
                    return;
                LoadFromDiskLocked();
                _initialized = true;
            }
        }

        private static void LoadFromDiskLocked()
        {
            _waystoneState = LoadJsonOrDefault(WaystoneStatePath, () => new WaystoneLearnerState());
            _marketState = LoadJsonOrDefault(MarketStatePath, () => new MarketLearnerState());
            _listedItemsState = LoadJsonOrDefault(ListedItemsPath, () => new ListedMerchantItemsState());

            NormalizeWaystoneState(_waystoneState);
            NormalizeMarketState(_marketState);
            NormalizeListedItemsState(_listedItemsState);
        }

        private static T LoadJsonOrDefault<T>(string path, Func<T> factory) where T : class
        {
            try
            {
                if (File.Exists(path))
                {
                    var loaded = JsonConvert.DeserializeObject<T>(File.ReadAllText(path));
                    if (loaded != null)
                        return loaded;
                }
            }
            catch (Exception ex)
            {
                Log.WarnFormat("[BotLearnerService] Corrupt or unreadable JSON at '{0}', falling back to defaults: {1}", path, ex.Message);
            }
            return factory();
        }

        private static void NormalizeWaystoneState(WaystoneLearnerState s)
        {
            s.SixModSampleCount = Math.Max(0, s.SixModSampleCount);
            s.SixModDeathEwma = Math.Clamp(SanitizeFinite(s.SixModDeathEwma, 0.0), 0.0, 1.0);
            s.BlacklistedMapStats = s.BlacklistedMapStats != null
                ? new HashSet<string>(s.BlacklistedMapStats.Where(x => !string.IsNullOrWhiteSpace(x)), StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            s.PerModDeathEwma = s.PerModDeathEwma != null
                ? new Dictionary<string, ModEwmaEntry>(s.PerModDeathEwma, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, ModEwmaEntry>(StringComparer.OrdinalIgnoreCase);
            s.BaselineEv ??= new AtlasAttributeEwma();
            s.BossEv ??= new AtlasAttributeEwma();
            s.IrradiatedEv ??= new AtlasAttributeEwma();
            s.CorruptedEv ??= new AtlasAttributeEwma();
            s.LeagueEv ??= new AtlasAttributeEwma();

            foreach (var kvp in s.PerModDeathEwma.Values)
            {
                if (kvp == null) continue;
                kvp.SampleCount = Math.Max(0, kvp.SampleCount);
                kvp.DeathEwma = Math.Clamp(SanitizeFinite(kvp.DeathEwma, 0.0), 0.0, 1.0);
            }
        }

        private static void NormalizeMarketState(MarketLearnerState m)
        {
            m.UndercutBandits = m.UndercutBandits != null
                ? new Dictionary<string, Dictionary<int, BanditArmStats>>(m.UndercutBandits, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, Dictionary<int, BanditArmStats>>(StringComparer.OrdinalIgnoreCase);
            m.RareCalibration = m.RareCalibration != null
                ? new Dictionary<string, RareCalibrationEntry>(m.RareCalibration, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, RareCalibrationEntry>(StringComparer.OrdinalIgnoreCase);
            m.FaustusPairs = m.FaustusPairs != null
                ? new Dictionary<string, FaustusPairStats>(m.FaustusPairs, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, FaustusPairStats>(StringComparer.OrdinalIgnoreCase);

            foreach (var entry in m.RareCalibration.Values)
            {
                if (entry == null) continue;
                entry.SampleCount = Math.Max(0, entry.SampleCount);
                entry.EwmaMultiplier = Math.Clamp(SanitizeFinite(entry.EwmaMultiplier, 1.0), 0.6, 1.8);
            }
        }

        private static void NormalizeListedItemsState(ListedMerchantItemsState l)
        {
            l.ListedItemTimestampsUtc = l.ListedItemTimestampsUtc != null
                ? new Dictionary<string, DateTime>(l.ListedItemTimestampsUtc, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
            l.ItemRepriceStage = l.ItemRepriceStage != null
                ? new Dictionary<string, int>(l.ItemRepriceStage, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        }

        private static double ComputeAtlasMultiplier(AtlasAttributeEwma attr, double baselineEv)
        {
            if (attr == null || attr.SampleCount < MinAtlasSamples || _waystoneState.BaselineEv.SampleCount < MinAtlasSamples)
                return 1.0;

            double attrEv = SanitizeFinite(attr.EwmaValue, baselineEv);
            double denom = Math.Max(5.0, Math.Abs(baselineEv));
            double delta = (attrEv - baselineEv) / denom;
            double mult = 1.0 + (0.25 * Math.Clamp(delta, -1.5, 1.5));
            return Math.Clamp(SanitizeFinite(mult, 1.0), 0.65, 1.40);
        }

        private static void UpdateAtlasEwma(AtlasAttributeEwma target, double value)
        {
            if (target == null) return;
            target.SampleCount++;
            target.EwmaValue = UpdateEwma(target.EwmaValue, value, target.SampleCount, -50.0, 500.0);
        }

        private static double UpdateEwma(double current, double sample, int sampleCount, double minVal, double maxVal)
        {
            double cleanSample = Math.Clamp(SanitizeFinite(sample, minVal), minVal, maxVal);
            if (sampleCount <= 1)
                return cleanSample;
            double cleanCurrent = Math.Clamp(SanitizeFinite(current, cleanSample), minVal, maxVal);
            double updated = (EwmaAlpha * cleanSample) + ((1.0 - EwmaAlpha) * cleanCurrent);
            return Math.Clamp(SanitizeFinite(updated, cleanSample), minVal, maxVal);
        }

        private static int NearestUndercutArm(int pct)
        {
            int clamped = Math.Clamp(pct, 5, 25);
            int best = 15;
            int bestDist = int.MaxValue;
            foreach (int arm in UndercutArms)
            {
                int d = Math.Abs(arm - clamped);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = arm;
                }
            }
            return best;
        }

        private static string BuildRareKey(string itemClass, string scoreBucket)
        {
            string cls = string.IsNullOrWhiteSpace(itemClass) ? "Unknown" : itemClass.Trim();
            string bucket = string.IsNullOrWhiteSpace(scoreBucket) ? "Default" : scoreBucket.Trim();
            return $"{cls}|{bucket}";
        }

        private static double SanitizeFinite(double val, double fallback)
        {
            return double.IsFinite(val) ? val : fallback;
        }

        private static void EnqueueBounded<T>(ConcurrentQueue<T> queue, T item)
        {
            queue.Enqueue(item);
            while (queue.Count > MaxQueuedJsonlRecords)
            {
                queue.TryDequeue(out _);
            }
        }

        private static void WriteAtomicText(string targetPath, string content)
        {
            string tmpPath = targetPath + ".tmp";
            File.WriteAllText(tmpPath, content);
            File.Move(tmpPath, targetPath, overwrite: true);
        }

        private static double SampleBeta(double alpha, double beta)
        {
            double x = SampleGamma(Math.Max(0.1, alpha));
            double y = SampleGamma(Math.Max(0.1, beta));
            double sum = x + y;
            if (sum <= 0.0 || !double.IsFinite(sum))
                return alpha / Math.Max(0.2, alpha + beta);
            return Math.Clamp(x / sum, 0.0, 1.0);
        }

        private static double SampleGamma(double shape)
        {
            if (shape < 1.0)
            {
                double u = Math.Max(1e-12, Random.Shared.NextDouble());
                return SampleGamma(shape + 1.0) * Math.Pow(u, 1.0 / shape);
            }

            double d = shape - (1.0 / 3.0);
            double c = 1.0 / Math.Sqrt(9.0 * d);
            for (int iter = 0; iter < 64; iter++)
            {
                double u1 = Math.Max(1e-12, Random.Shared.NextDouble());
                double u2 = Random.Shared.NextDouble();
                double z = Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
                double v = 1.0 + (c * z);
                if (v <= 0.0)
                    continue;
                v = v * v * v;
                double u = Random.Shared.NextDouble();
                if (u < 1.0 - 0.0331 * z * z * z * z)
                    return d * v;
                if (Math.Log(Math.Max(1e-12, u)) < 0.5 * z * z + d * (1.0 - v + Math.Log(v)))
                    return d * v;
            }
            return shape;
        }
    }
}
