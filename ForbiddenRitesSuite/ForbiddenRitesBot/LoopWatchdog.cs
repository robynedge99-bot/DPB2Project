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

        private struct AreaVisit
        {
            public string AreaId;
            public string AreaName;
            public uint AreaHash;
            public double TimeSec;
        }

        private struct ActionEvent
        {
            public string Key;
            public string Detail;
            public uint AreaHash;
            public double TimeSec;
        }

        private static readonly List<AreaVisit> AreaHistory = new List<AreaVisit>();
        private static readonly List<ActionEvent> ActionHistory = new List<ActionEvent>();

        private static Vector2i _anchorPos = Vector2i.Zero;
        private static uint _anchorAreaHash;
        private static uint _checkpointRespawnAreaHash;
        private static int _checkpointRespawnAttemptsInZone;
        private static readonly Stopwatch _lastCheckpointRespawnSw = new Stopwatch();
        private static readonly Stopwatch StationarySw = new Stopwatch();
        private static int _consecutiveExploreTimeouts;
        private static Vector2i _firstTimeoutPos = Vector2i.Zero;
        private static bool _tripped;

        public static bool IsTripped => _tripped;
        public static string LastTripReason { get; private set; }

        /// <summary>
        /// Resets all loop-detection counters at bot start.
        /// </summary>
        public static void ResetStationaryTimer()
        {
            _anchorPos = Vector2i.Zero;
            StationarySw.Restart();
        }

        public static void Reset()
        {
            AreaHistory.Clear();
            ActionHistory.Clear();
            _anchorPos = Vector2i.Zero;
            _anchorAreaHash = 0;
            StationarySw.Reset();
            _consecutiveExploreTimeouts = 0;
            _firstTimeoutPos = Vector2i.Zero;
            _tripped = false;
            LastTripReason = null;
        }

        /// <summary>
        /// Records an area hash transition and trips if the bot ping-pongs between the same two zones.
        /// </summary>
        public static void RecordAreaChange(string areaId, string areaName, uint areaHash)
        {
            if (_tripped || areaHash == 0)
                return;

            double now = UptimeSw.Elapsed.TotalSeconds;
            AreaHistory.Add(new AreaVisit
            {
                AreaId = areaId ?? string.Empty,
                AreaName = areaName ?? string.Empty,
                AreaHash = areaHash,
                TimeSec = now
            });

            // Reset stationary & timeout tracking on valid area transition
            _anchorPos = Vector2i.Zero;
            _anchorAreaHash = areaHash;
            StationarySw.Restart();
            _consecutiveExploreTimeouts = 0;
            _firstTimeoutPos = Vector2i.Zero;

            AreaHistory.RemoveAll(v => now - v.TimeSec > 45.0);

            if (AreaHistory.Count >= 4)
            {
                int distinctHashes = AreaHistory.Select(v => v.AreaHash).Distinct().Count();
                if (distinctHashes <= 2)
                {
                    string chain = string.Join(" -> ", AreaHistory.Select(v => $"{v.AreaName}({v.AreaId}:0x{v.AreaHash:X})"));
                    Trip("ZONE_PINGPONG", $"{AreaHistory.Count} transitions in 45s across {distinctHashes} area hash(es): {chain}");
                }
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
            uint curHash = LokiPoe.IsInGame ? LokiPoe.LocalData.AreaHash : 0;

            ActionHistory.Add(new ActionEvent
            {
                Key = actionKey,
                Detail = detail ?? string.Empty,
                AreaHash = curHash,
                TimeSec = now
            });

            ActionHistory.RemoveAll(a => now - a.TimeSec > 30.0);

            var recentSame = ActionHistory
                .Where(a => string.Equals(a.Key, actionKey, StringComparison.OrdinalIgnoreCase) &&
                            a.AreaHash == curHash &&
                            now - a.TimeSec <= windowSeconds)
                .ToList();

            if (recentSame.Count >= maxRepeats)
            {
                Trip("ACTION_SPAM", $"Action '{actionKey}' repeated {recentSame.Count}x in {windowSeconds:F0}s (last='{detail}').");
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

            if (_consecutiveExploreTimeouts == 0 || _firstTimeoutPos == Vector2i.Zero || pos.Distance(_firstTimeoutPos) > 135f)
            {
                _firstTimeoutPos = pos;
                _consecutiveExploreTimeouts = 1;
                return;
            }

            _consecutiveExploreTimeouts++;

            if (_consecutiveExploreTimeouts >= 6 && pos.Distance(_firstTimeoutPos) <= 135f)
            {
                Trip("EXPLORE_STUCK", $"{_consecutiveExploreTimeouts} consecutive waypoint timeouts within 135f of {_firstTimeoutPos}.");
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
            // use PoE2's native Pause -> "Respawn at Checkpoint" (EscapeState.RespawnAtCheckpoint) before 42s Trip().
            if (StationarySw.Elapsed.TotalSeconds >= 28.0)
            {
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

                bool canTryCheckpointRespawn =
                    LokiPoe.CurrentWorldArea != null &&
                    !LokiPoe.CurrentWorldArea.IsTown &&
                    !LokiPoe.CurrentWorldArea.IsHideoutArea &&
                    !LokiPoe.CurrentWorldArea.IsMap &&
                    !AtlasProgressionService.IsEndgameLeagueSubArea(LokiPoe.CurrentWorldArea) &&
                    !LokiPoe.Me.IsDead &&
                    LokiPoe.ProcessHookManager.IsEnabled &&
                    _checkpointRespawnAttemptsInZone < 2 &&
                    (!_lastCheckpointRespawnSw.IsRunning || _lastCheckpointRespawnSw.Elapsed.TotalSeconds >= 45.0);

                if (canTryCheckpointRespawn)
                {
                    _checkpointRespawnAttemptsInZone++;
                    _lastCheckpointRespawnSw.Restart();
                    try
                    {
                        LokiPoe.ProcessHookManager.ClearAllKeyStates();
                        UiEscapeGuard.SuppressDismissForSeconds(3.0);
                        var res = LokiPoe.EscapeState.RespawnAtCheckpoint(250);
                        Log.WarnFormat("[LoopWatchdog] Field stall ({0:F1}s at {1}); triggered Escape -> RespawnAtCheckpoint(250) -> {2} (attempt {3}/2).",
                            StationarySw.Elapsed.TotalSeconds, pos, res, _checkpointRespawnAttemptsInZone);
                        StationarySw.Restart();
                        return;
                    }
                    catch (Exception ex)
                    {
                        Log.Warn("[LoopWatchdog] RespawnAtCheckpoint failed: " + ex.Message);
                    }
                }

                // Decision 6: Allow internal 30s explorer/mover recovery and 40s SupervisorEvaluator PositionStuck before LoopWatchdog kills BotManager.
                if (StationarySw.Elapsed.TotalSeconds >= 42.0)
                {
                    Trip("STATIONARY_STALL", $"Stationary within 12f of {_anchorPos} for {StationarySw.Elapsed.TotalSeconds:F1}s with no reachable hostiles.");
                }
            }
        }

        private static void Trip(string type, string detail)
        {
            if (_tripped)
                return;

            _tripped = true;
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
