using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using DreamPoeBot.Common;
using DreamPoeBot.Loki.Bot;
using DreamPoeBot.Loki.Bot.Pathfinding;
using DreamPoeBot.Loki.Common;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.Objects;
using log4net;

namespace ForbiddenRitesSuite.Bot
{
    public readonly struct LoopWatchdogZoneVisit
    {
        public string AreaId { get; }
        public string AreaName { get; }
        public uint AreaHash { get; }
        public double TimeSec { get; }

        public LoopWatchdogZoneVisit(string areaId, string areaName, uint areaHash, double timeSec)
        {
            AreaId = areaId ?? string.Empty;
            AreaName = areaName ?? string.Empty;
            AreaHash = areaHash;
            TimeSec = timeSec;
        }
    }

    public readonly struct LoopWatchdogActionSample
    {
        public string Key { get; }
        public string Detail { get; }
        public uint AreaHash { get; }
        public double TimeSec { get; }

        public LoopWatchdogActionSample(string key, string detail, uint areaHash, double timeSec)
        {
            Key = key ?? string.Empty;
            Detail = detail ?? string.Empty;
            AreaHash = areaHash;
            TimeSec = timeSec;
        }
    }

    public readonly struct LoopWatchdogEvalResult
    {
        public bool ShouldTrip { get; }
        public string TripType { get; }
        public string Detail { get; }

        public LoopWatchdogEvalResult(bool shouldTrip, string tripType, string detail)
        {
            ShouldTrip = shouldTrip;
            TripType = tripType ?? string.Empty;
            Detail = detail ?? string.Empty;
        }
    }

    public sealed class LoopWatchdogStateSnapshot
    {
        public bool IsTripped { get; set; }
        public string LastTripType { get; set; }
        public string LastTripReason { get; set; }
        public int AreaHistoryCount { get; set; }
        public int ActionHistoryCount { get; set; }
        public int ConsecutiveExploreTimeouts { get; set; }
        public Vector2i FirstTimeoutPos { get; set; }
        public Vector2i AnchorPos { get; set; }
        public uint AnchorAreaHash { get; set; }
        public int CheckpointRespawnAttemptsInZone { get; set; }
    }

    /// <summary>
    /// Real-time anti-ban loop circuit breaker for ForbiddenRitesBot.
    /// Detects zone ping-pong, repeated UI/waypoint/NPC action spam, exploration stuck loops,
    /// and non-combat stationary stalls, immediately stopping BotManager before server-side
    /// anti-cheat flags repetitive packet patterns.
    /// </summary>
    public static class LoopWatchdog
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();
        private static readonly Stopwatch UptimeSw = Stopwatch.StartNew();

        private static readonly List<LoopWatchdogZoneVisit> AreaHistory = new List<LoopWatchdogZoneVisit>();
        private static readonly List<LoopWatchdogActionSample> ActionHistory = new List<LoopWatchdogActionSample>();

        private static Vector2i _anchorPos = Vector2i.Zero;
        private static uint _anchorAreaHash;
        private static uint _checkpointRespawnAreaHash;
        private static int _checkpointRespawnAttemptsInZone;
        private static readonly Stopwatch _lastCheckpointRespawnSw = new Stopwatch();
        private static readonly Stopwatch _lastStationaryScanSw = new Stopwatch();
        /// <summary>
        /// Determines whether a queued Escape -> RespawnAtCheckpoint(250) failed to relocate the player
        /// (e.g., returned None without moving, or left the character inside an unwalkable tile) and
        /// must escalate immediately to Town Portal / LogoutToCharacterSelection.
        /// </summary>
        public static bool ShouldEscalateStallAfterCheckpointRespawn(
            Vector2i prePos,
            Vector2i postPos,
            uint preAreaHash,
            uint postAreaHash,
            bool postIsWalkable,
            bool inEndgameMap)
        {
            if (inEndgameMap)
                return false;
            if (preAreaHash != postAreaHash)
                return false;
            if (!postIsWalkable)
                return true;
            return prePos.Distance(postPos) < 12f;
        }

        private static volatile bool _pendingCheckpointRespawn;
        private static readonly Stopwatch StationarySw = new Stopwatch();
        private static int _consecutiveExploreTimeouts;
        private static Vector2i _firstTimeoutPos = Vector2i.Zero;
        private static bool _tripped;

        public static bool IsTripped => _tripped;
        public static string LastTripType { get; private set; }
        public static string LastTripReason { get; private set; }
        public static bool SuppressBotManagerStopForTesting { get; set; }

        public static LoopWatchdogStateSnapshot GetStateSnapshot()
        {
            return new LoopWatchdogStateSnapshot
            {
                IsTripped = _tripped,
                LastTripType = LastTripType,
                LastTripReason = LastTripReason,
                AreaHistoryCount = AreaHistory.Count,
                ActionHistoryCount = ActionHistory.Count,
                ConsecutiveExploreTimeouts = _consecutiveExploreTimeouts,
                FirstTimeoutPos = _firstTimeoutPos,
                AnchorPos = _anchorPos,
                AnchorAreaHash = _anchorAreaHash,
                CheckpointRespawnAttemptsInZone = _checkpointRespawnAttemptsInZone
            };
        }

        /// <summary>
        /// Resets all loop-detection counters at bot start.
        /// </summary>
        public static void ResetStationaryTimer()
        {
            _anchorPos = Vector2i.Zero;
            StationarySw.Restart();
        }

        public static bool ConsumePendingCheckpointRespawn()
        {
            if (!_pendingCheckpointRespawn)
                return false;
            _pendingCheckpointRespawn = false;
            return true;
        }

        public static void Reset()
        {
            AreaHistory.Clear();
            ActionHistory.Clear();
            _anchorPos = Vector2i.Zero;
            _anchorAreaHash = 0;
            _checkpointRespawnAreaHash = 0;
            _checkpointRespawnAttemptsInZone = 0;
            _pendingCheckpointRespawn = false;
            _lastCheckpointRespawnSw.Reset();
            _lastStationaryScanSw.Reset();
            StationarySw.Reset();
            _consecutiveExploreTimeouts = 0;
            _firstTimeoutPos = Vector2i.Zero;
            _tripped = false;
            LastTripType = null;
            LastTripReason = null;
        }

        public static LoopWatchdogEvalResult EvaluateZoneHistory(
            IReadOnlyList<LoopWatchdogZoneVisit> visits,
            double nowSec,
            double windowSeconds = 45.0,
            int minTransitions = 4,
            int maxDistinctHashes = 2)
        {
            if (visits == null || visits.Count == 0)
                return new LoopWatchdogEvalResult(false, string.Empty, string.Empty);

            var recent = visits
                .Where(v => v.AreaHash != 0 && nowSec - v.TimeSec <= windowSeconds)
                .ToList();

            if (recent.Count >= minTransitions)
            {
                int distinctHashes = recent.Select(v => v.AreaHash).Distinct().Count();
                if (distinctHashes <= maxDistinctHashes)
                {
                    string chain = string.Join(" -> ", recent.Select(v => $"{v.AreaName}({v.AreaId}:0x{v.AreaHash:X})"));
                    return new LoopWatchdogEvalResult(
                        true,
                        "ZONE_PINGPONG",
                        $"{recent.Count} transitions in {windowSeconds:F0}s across {distinctHashes} area hash(es): {chain}");
                }
            }

            return new LoopWatchdogEvalResult(false, string.Empty, string.Empty);
        }

        public static LoopWatchdogEvalResult EvaluateActionHistory(
            IReadOnlyList<LoopWatchdogActionSample> actions,
            string actionKey,
            string detail,
            uint areaHash,
            double nowSec,
            int maxRepeats = 5,
            double windowSeconds = 18.0)
        {
            if (actions == null || actions.Count == 0 || string.IsNullOrEmpty(actionKey))
                return new LoopWatchdogEvalResult(false, string.Empty, string.Empty);

            int count = actions.Count(a =>
                string.Equals(a.Key, actionKey, StringComparison.OrdinalIgnoreCase) &&
                a.AreaHash == areaHash &&
                nowSec - a.TimeSec <= windowSeconds);

            if (count >= maxRepeats)
            {
                return new LoopWatchdogEvalResult(
                    true,
                    "ACTION_SPAM",
                    $"Action '{actionKey}' repeated {count}x in {windowSeconds:F0}s (last='{detail ?? string.Empty}').");
            }

            return new LoopWatchdogEvalResult(false, string.Empty, string.Empty);
        }

        public static LoopWatchdogEvalResult EvaluateExploreTimeout(
            Vector2i currentAnchorPos,
            int currentConsecutiveTimeouts,
            Vector2i newPos,
            out Vector2i nextAnchorPos,
            out int nextConsecutiveTimeouts,
            float clusterRadius = 135f,
            int tripThreshold = 6)
        {
            if (currentConsecutiveTimeouts == 0 || currentAnchorPos == Vector2i.Zero || newPos.Distance(currentAnchorPos) > clusterRadius)
            {
                nextAnchorPos = newPos;
                nextConsecutiveTimeouts = 1;
                return new LoopWatchdogEvalResult(false, string.Empty, string.Empty);
            }

            nextAnchorPos = currentAnchorPos;
            nextConsecutiveTimeouts = currentConsecutiveTimeouts + 1;
            if (nextConsecutiveTimeouts >= tripThreshold)
            {
                return new LoopWatchdogEvalResult(
                    true,
                    "EXPLORE_STUCK",
                    $"{nextConsecutiveTimeouts} consecutive waypoint timeouts within {clusterRadius:F0}f of {currentAnchorPos}.");
            }

            return new LoopWatchdogEvalResult(false, string.Empty, string.Empty);
        }

        public static bool ShouldSuppressStationaryStall(
            bool isEndgameLeagueSubArea,
            bool isEndgameExemptSpecialArea,
            bool isPartyFollowMode,
            bool isWaitingForLeaderOrInvite,
            bool isTaxiActive,
            bool isRevivingAlly = false)
        {
            if (isEndgameLeagueSubArea || isEndgameExemptSpecialArea || isRevivingAlly)
                return true;

            if (isPartyFollowMode && (isWaitingForLeaderOrInvite || isTaxiActive))
                return true;

            return false;
        }

        public static bool ShouldSuppressZonePingPong(bool isPartyFollowMode, bool isTaxiActive)
        {
            return isPartyFollowMode && !isTaxiActive;
        }

        public static LoopWatchdogEvalResult EvaluateStationaryStall(
            double stationarySeconds,
            Vector2i anchorPos,
            bool hasReachableHostile,
            bool pinnedAtBarrier,
            double stallThresholdSeconds = 42.0)
        {
            if ((!hasReachableHostile || pinnedAtBarrier) && stationarySeconds >= stallThresholdSeconds)
            {
                return new LoopWatchdogEvalResult(
                    true,
                    "STATIONARY_STALL",
                    $"Stationary within 12f of {anchorPos} for {stationarySeconds:F1}s with no reachable hostiles.");
            }

            return new LoopWatchdogEvalResult(false, string.Empty, string.Empty);
        }

        public static bool EvaluateStationaryStallForTesting(
            double stationarySeconds,
            Vector2i anchorPos,
            bool hasReachableHostile = false,
            bool pinnedAtBarrier = false)
        {
            if (_tripped)
                return true;

            _anchorPos = anchorPos;
            var eval = EvaluateStationaryStall(stationarySeconds, anchorPos, hasReachableHostile, pinnedAtBarrier);
            if (eval.ShouldTrip)
            {
                Trip(eval.TripType, eval.Detail);
                return true;
            }
            return false;
        }

        /// <summary>
        /// Records an area hash transition and trips if the bot ping-pongs between the same two zones.
        /// </summary>
        public static void RecordAreaChange(string areaId, string areaName, uint areaHash)
        {
            if (_tripped || areaHash == 0)
                return;

            double now = UptimeSw.Elapsed.TotalSeconds;
            AreaHistory.Add(new LoopWatchdogZoneVisit(areaId, areaName, areaHash, now));

            // Reset stationary & timeout tracking on valid area transition
            _anchorPos = Vector2i.Zero;
            _anchorAreaHash = areaHash;
            StationarySw.Restart();
            _consecutiveExploreTimeouts = 0;
            _firstTimeoutPos = Vector2i.Zero;

            AreaHistory.RemoveAll(v => now - v.TimeSec > 45.0);

            bool isPartyFollow = ForbiddenRitesSettings.Instance != null &&
                                 ForbiddenRitesSettings.Instance.BotOperatingMode == BotOperatingMode.PartyFollowLeader;
            if (ShouldSuppressZonePingPong(isPartyFollow, WaypointTaxiTask.IsTaxiActive))
                return;

            var eval = EvaluateZoneHistory(AreaHistory, now);
            if (eval.ShouldTrip)
            {
                Trip(eval.TripType, eval.Detail);
            }
        }

        /// <summary>
        /// Records a discrete high-level action (e.g., DesertMap, TakeWaypoint, TownPortal, CaravanExit)
        /// and trips if the same action repeats excessively in a short window without changing zone.
        /// </summary>
        public static bool RecordAction(string actionKey, string detail = "", int maxRepeats = 5, double windowSeconds = 18.0)
        {
            if (_tripped || string.IsNullOrEmpty(actionKey))
                return false;

            double now = UptimeSw.Elapsed.TotalSeconds;
            uint curHash = 0;
            try { curHash = LokiPoe.IsInGame ? LokiPoe.LocalData.AreaHash : 0; } catch { curHash = 0; }

            ActionHistory.Add(new LoopWatchdogActionSample(actionKey, detail, curHash, now));
            ActionHistory.RemoveAll(a => now - a.TimeSec > 30.0);

            var eval = EvaluateActionHistory(ActionHistory, actionKey, detail, curHash, now, maxRepeats, windowSeconds);
            if (eval.ShouldTrip)
            {
                Trip(eval.TripType, eval.Detail);
                return true;
            }

            return false;
        }

        /// <summary>
        /// Records a ZoneExplorerTask waypoint timeout. Trips if consecutive timeouts stall progress.
        /// </summary>
        public static void RecordExploreTimeout(Vector2i pos)
        {
            if (_tripped)
                return;

            var eval = EvaluateExploreTimeout(
                _firstTimeoutPos,
                _consecutiveExploreTimeouts,
                pos,
                out _firstTimeoutPos,
                out _consecutiveExploreTimeouts);

            if (eval.ShouldTrip)
            {
                Trip(eval.TripType, eval.Detail);
            }
        }

        /// <summary>
        /// Clears consecutive exploration timeout counter when meaningful movement/progress occurs.
        /// </summary>
        public static void ClearExploreTimeouts()
        {
            _consecutiveExploreTimeouts = 0;
            _firstTimeoutPos = Vector2i.Zero;
        }

        /// <summary>
        /// Per-tick stationary stall check (non-combat).
        /// </summary>
        public static void Tick()
        {
            if (_tripped || !LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || BotManager.IsStopping)
                return;

            if (!ForbiddenRitesSettings.Instance.AutoExploreZone)
                return;

            var area = LokiPoe.CurrentWorldArea;
            if (area == null || area.IsTown || area.IsHideoutArea)
            {
                StationarySw.Restart();
                return;
            }

            try
            {
                if (LokiPoe.InGameState.NpcDialogUi.IsOpened || LokiPoe.InGameState.RewardUi.IsOpened)
                {
                    StationarySw.Restart();
                    return;
                }
            }
            catch { }

            uint curHash = LokiPoe.LocalData.AreaHash;
            Vector2i pos = LokiPoe.MyPosition;

            if (_anchorAreaHash != curHash || _anchorPos == Vector2i.Zero || pos.Distance(_anchorPos) > 12f)
            {
                _anchorAreaHash = curHash;
                _anchorPos = pos;
                StationarySw.Restart();
                return;
            }

            // Tier 1.5 recovery: after 28s stationary in a non-town field zone (with no LoS-reachable hostiles),
            // schedule Escape -> "Respawn at Checkpoint" on MainCoroutine (never synchronously inside Tick()).
            // Throttle stationary diagnostic ObjectManager scans to 1 Hz instead of 33 Hz.
            if (StationarySw.Elapsed.TotalSeconds >= 28.0 &&
                (!_lastStationaryScanSw.IsRunning || _lastStationaryScanSw.ElapsedMilliseconds >= 1000))
            {
                _lastStationaryScanSw.Restart();
                bool hostileReachable = false;
                try
                {
                    foreach (var m in LokiPoe.ObjectManager.GetObjectsByType<Monster>())
                    {
                        try
                        {
                            if (m != null && m.IsValid && !m.IsDead && m.IsHostile &&
                                m.IsTargetable && !m.IsHidden && !m.CannotDie && !m.IsImprisoned &&
                                m.Distance <= 95f &&
                                !ForbiddenRitesSuite.Routine.ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m) &&
                                !ForbiddenRitesSuite.Routine.ForbiddenRitesRoutine.IsDamageImmune(m) &&
                                ExilePather.Raycast(pos, m.Position, out _, true))
                            {
                                hostileReachable = true;
                                break;
                            }
                        }
                        catch (System.IO.InvalidDataException) { continue; }
                    }
                }
                catch { }

                bool pinnedAtBarrier = false;
                try
                {
                    pinnedAtBarrier = LokiPoe.ObjectManager.GetObjectsByType<TriggerableBlockage>()
                        .Any(b => b != null && b.IsValid && !b.IsOpened && !b.IsTargetable && b.Distance <= 25f &&
                                  b.Metadata != null &&
                                  (b.Metadata.Contains("ArenaSpiritBarrier", StringComparison.OrdinalIgnoreCase) ||
                                   b.Metadata.Contains("ForceField", StringComparison.OrdinalIgnoreCase) ||
                                   b.Metadata.Contains("BossArenaSpikeGate", StringComparison.OrdinalIgnoreCase) ||
                                   b.Metadata.Contains("WaterBlockingDoor", StringComparison.OrdinalIgnoreCase)));
                }
                catch { }

                if (hostileReachable && !pinnedAtBarrier)
                {
                    StationarySw.Restart();
                    return;
                }

                if (_checkpointRespawnAreaHash != curHash)
                {
                    _checkpointRespawnAreaHash = curHash;
                    _checkpointRespawnAttemptsInZone = 0;
                }

                var currentArea = LokiPoe.CurrentWorldArea;
                bool isEndgameLeagueSubArea = AtlasProgressionService.IsEndgameLeagueSubArea(currentArea);
                bool isEndgameExemptSpecialArea = AtlasProgressionService.IsEndgameExemptSpecialArea(currentArea);
                bool isPartyFollowMode = ForbiddenRitesSettings.Instance != null &&
                                         ForbiddenRitesSettings.Instance.BotOperatingMode == BotOperatingMode.PartyFollowLeader;
                if (ShouldSuppressStationaryStall(
                        isEndgameLeagueSubArea,
                        isEndgameExemptSpecialArea,
                        isPartyFollowMode,
                        PartyFollowTask.IsWaitingForLeaderOrInvite,
                        WaypointTaxiTask.IsTaxiActive,
                        ResurrectionTask.IsRevivingAlly))
                {
                    StationarySw.Restart();
                    return;
                }

                bool canTryCheckpointRespawn =
                    currentArea != null &&
                    !currentArea.IsTown &&
                    !currentArea.IsHideoutArea &&
                    !currentArea.IsMap &&
                    !isEndgameLeagueSubArea &&
                    !LokiPoe.Me.IsDead &&
                    LokiPoe.ProcessHookManager.IsEnabled &&
                    _checkpointRespawnAttemptsInZone < 2 &&
                    (!_lastCheckpointRespawnSw.IsRunning || _lastCheckpointRespawnSw.Elapsed.TotalSeconds >= 45.0);

                if (canTryCheckpointRespawn)
                {
                    _checkpointRespawnAttemptsInZone++;
                    _lastCheckpointRespawnSw.Restart();
                    _pendingCheckpointRespawn = true;
                    Log.WarnFormat("[LoopWatchdog] Field stall ({0:F1}s at {1}); queuing Escape -> RespawnAtCheckpoint(250) on MainCoroutine (attempt {2}/2).",
                        StationarySw.Elapsed.TotalSeconds, pos, _checkpointRespawnAttemptsInZone);
                    StationarySw.Restart();
                    return;
                }

                // Decision 6: Allow internal 30s explorer/mover recovery and 40s SupervisorEvaluator PositionStuck before LoopWatchdog kills BotManager.
                var stallEval = EvaluateStationaryStall(StationarySw.Elapsed.TotalSeconds, _anchorPos, hostileReachable, pinnedAtBarrier, 42.0);
                if (stallEval.ShouldTrip)
                {
                    Trip(stallEval.TripType, stallEval.Detail);
                }
            }
        }

        private static void Trip(string type, string detail)
        {
            if (_tripped)
                return;

            _tripped = true;
            LastTripType = type;
            LastTripReason = $"{type}: {detail}";

            string areaName = "Unknown";
            string areaId = "Unknown";
            string pos = "None";
            string target = "None";
            try
            {
                if (LokiPoe.IsInGame)
                {
                    var wa = LokiPoe.CurrentWorldArea;
                    if (wa != null)
                    {
                        areaName = wa.Name ?? "Unknown";
                        areaId = wa.Id ?? "Unknown";
                    }
                    if (LokiPoe.Me != null)
                        pos = $"{LokiPoe.Me.Position.X},{LokiPoe.Me.Position.Y}";
                    target = Poe2CampaignSpeedrunRouter.GetCurrentSpeedrunTarget()?.AreaId ?? "None";
                }
            }
            catch { }

            Log.ErrorFormat("[LOOP_BREAKER] TRIPPED | Type={0} | Area={1}({2}) | Pos={3} | Target={4} | Detail={5}",
                type, areaName, areaId, pos, target, detail);

            if (!SuppressBotManagerStopForTesting)
            {
                try
                {
                    BotManager.Stop();
                }
                catch (Exception ex)
                {
                    Log.Warn("[LOOP_BREAKER] BotManager.Stop() exception: " + ex.Message);
                }
            }
        }
    }
}
