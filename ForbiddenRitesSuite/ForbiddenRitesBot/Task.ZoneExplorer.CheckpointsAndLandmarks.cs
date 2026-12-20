using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using DreamPoeBot.BotFramework;
using DreamPoeBot.Common;
using DreamPoeBot.Loki.Bot;
using DreamPoeBot.Loki.Bot.Pathfinding;
using DreamPoeBot.Loki.Common;
using DreamPoeBot.Loki.Coroutine;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.GameData;
using DreamPoeBot.Loki.Game.Objects;
using DreamPoeBot.Loki.RemoteMemoryObjects;
using log4net;
using CheckBox = System.Windows.Controls.CheckBox;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Label = System.Windows.Controls.Label;
using Message = DreamPoeBot.Loki.Bot.Message;
using Orientation = System.Windows.Controls.Orientation;
using TextBox = System.Windows.Controls.TextBox;
using UserControl = System.Windows.Controls.UserControl;
using Keys = System.Windows.Forms.Keys;
using ConverseResult = DreamPoeBot.Loki.Game.LokiPoe.InGameState.ConverseResult;
using Element = DreamPoeBot.Loki.Element;
using ForbiddenRitesSuite.Routine;

namespace ForbiddenRitesSuite.Bot
{
    public sealed partial class ZoneExplorerTask
    {
        public sealed class CheckpointNoWarpRecord
        {
            public uint AreaHash { get; set; }
            public int CheckpointId { get; set; }
            public Vector2i CheckpointPos { get; set; }
            public Vector2i TargetPos { get; set; }
            public Vector2i PlayerPosAtClose { get; set; }
            public long TimestampMs { get; set; }
        }

        private sealed class CheckpointDestWarpRecord
        {
            public uint AreaHash;
            public Vector2i DestCheckpointPos;
            public Vector2i TargetPos;
            public long TimestampMs;
        }
        private static readonly List<CheckpointDestWarpRecord> _destCheckpointWarpCooldowns = new List<CheckpointDestWarpRecord>();

        public static void ClearCheckpointDestWarpCooldownsForTests()
        {
            _destCheckpointWarpCooldowns.Clear();
        }

        public static void RecordCheckpointDestWarpCooldown(
            uint areaHash,
            Vector2i destCheckpointPos,
            Vector2i targetPos,
            long? nowMsOverride = null)
        {
            long nowMs = nowMsOverride ?? _checkpointSessionSw.ElapsedMilliseconds;
            _destCheckpointWarpCooldowns.RemoveAll(r => (nowMs - r.TimestampMs) >= 60000L || (nowMs - r.TimestampMs) < 0L);
            _destCheckpointWarpCooldowns.RemoveAll(r =>
                r.AreaHash == areaHash &&
                destCheckpointPos != Vector2i.Zero &&
                r.DestCheckpointPos != Vector2i.Zero &&
                r.DestCheckpointPos.Distance(destCheckpointPos) <= 45f);
            _destCheckpointWarpCooldowns.Add(new CheckpointDestWarpRecord
            {
                AreaHash = areaHash,
                DestCheckpointPos = destCheckpointPos,
                TargetPos = targetPos,
                TimestampMs = nowMs
            });
        }

        public static bool ShouldSuppressDestinationCheckpointWarp(
            uint areaHash,
            Vector2i destCheckpointPos,
            Vector2i targetPos,
            long? nowMsOverride = null)
        {
            long nowMs = nowMsOverride ?? _checkpointSessionSw.ElapsedMilliseconds;
            for (int i = _destCheckpointWarpCooldowns.Count - 1; i >= 0; i--)
            {
                var rec = _destCheckpointWarpCooldowns[i];
                long elapsed = nowMs - rec.TimestampMs;
                if (elapsed >= 60000L || elapsed < 0L)
                {
                    _destCheckpointWarpCooldowns.RemoveAt(i);
                    continue;
                }
                if (rec.AreaHash != areaHash)
                    continue;
                if (destCheckpointPos == Vector2i.Zero || rec.DestCheckpointPos == Vector2i.Zero ||
                    rec.DestCheckpointPos.Distance(destCheckpointPos) > 45f)
                    continue;
                bool targetShifted = targetPos != Vector2i.Zero && rec.TargetPos != Vector2i.Zero &&
                                     targetPos.Distance(rec.TargetPos) >= 240f;
                if (!targetShifted)
                    return true;
            }
            return false;
        }

        public static void ClearCheckpointNoWarpCooldownsForTests()
        {
            _noWarpCheckpointCooldowns.Clear();
        }

        public static void RecordCheckpointNoWarpCooldown(
            uint areaHash,
            int checkpointId,
            Vector2i checkpointPos,
            Vector2i targetPos,
            Vector2i playerPosAtClose,
            long? nowMsOverride = null)
        {
            long nowMs = nowMsOverride ?? _checkpointSessionSw.ElapsedMilliseconds;
            _noWarpCheckpointCooldowns.RemoveAll(r => (nowMs - r.TimestampMs) >= 25000L || (nowMs - r.TimestampMs) < 0L);
            _noWarpCheckpointCooldowns.RemoveAll(r =>
                r.AreaHash == areaHash &&
                ((checkpointId != 0 && r.CheckpointId == checkpointId) ||
                 (checkpointPos != Vector2i.Zero && r.CheckpointPos != Vector2i.Zero && r.CheckpointPos.Distance(checkpointPos) <= 35f)));
            _noWarpCheckpointCooldowns.Add(new CheckpointNoWarpRecord
            {
                AreaHash = areaHash,
                CheckpointId = checkpointId,
                CheckpointPos = checkpointPos,
                TargetPos = targetPos,
                PlayerPosAtClose = playerPosAtClose,
                TimestampMs = nowMs
            });
        }

        public static bool ShouldSuppressCheckpointReopen(
            uint areaHash,
            int checkpointId,
            Vector2i checkpointPos,
            Vector2i targetPos,
            Vector2i currentPlayerPos,
            long? nowMsOverride = null)
        {
            long nowMs = nowMsOverride ?? _checkpointSessionSw.ElapsedMilliseconds;

            for (int i = _noWarpCheckpointCooldowns.Count - 1; i >= 0; i--)
            {
                var rec = _noWarpCheckpointCooldowns[i];
                long elapsed = nowMs - rec.TimestampMs;
                if (elapsed >= 25000L || elapsed < 0L)
                {
                    _noWarpCheckpointCooldowns.RemoveAt(i);
                    continue;
                }
                if (rec.AreaHash != areaHash)
                    continue;
                bool idMatch = checkpointId != 0 && rec.CheckpointId == checkpointId;
                bool posMatch = checkpointPos != Vector2i.Zero && rec.CheckpointPos != Vector2i.Zero &&
                                rec.CheckpointPos.Distance(checkpointPos) <= 35f;
                if (!idMatch && !posMatch)
                    continue;

                if (elapsed < 10000L)
                    return true;

                bool targetShifted = targetPos != Vector2i.Zero && rec.TargetPos != Vector2i.Zero &&
                                     targetPos.Distance(rec.TargetPos) >= 240f;
                bool playerMovedAway = currentPlayerPos != Vector2i.Zero && rec.PlayerPosAtClose != Vector2i.Zero &&
                                       currentPlayerPos.Distance(rec.PlayerPosAtClose) >= 180f;
                if (!targetShifted && !playerMovedAway)
                    return true;
            }
            return false;
        }

        public static bool IsCheckpointObject(NetworkObject o)
        {
            if (o == null || !o.IsValid)
                return false;
            string meta = o.Metadata ?? string.Empty;
            string name = o.Name ?? string.Empty;
            return meta.Contains("Checkpoints/Checkpoint", StringComparison.OrdinalIgnoreCase) ||
                   meta.Equals("Metadata/MiscellaneousObjects/Checkpoint", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("Checkpoint", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsCheckpointActivated(NetworkObject o)
        {
            if (o == null || !o.IsValid)
                return false;
            try
            {
                var sm = o.Components?.StateMachineComponent;
                if (sm?.StageStates != null)
                {
                    foreach (var st in sm.StageStates)
                    {
                        if (st != null &&
                            (st.Name.Equals("checkpoint_state", StringComparison.OrdinalIgnoreCase) ||
                             st.Name.Equals("activated", StringComparison.OrdinalIgnoreCase) ||
                             st.Name.Equals("is_activated", StringComparison.OrdinalIgnoreCase)) &&
                            st.Value >= 1)
                        {
                            return true;
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        public static void RecordActivatedCheckpoint(uint areaHash, Vector2i pos)
        {
            if (areaHash == 0 || pos == Vector2i.Zero)
                return;
            if (!_knownCheckpointsByArea.TryGetValue(areaHash, out var list) || list == null)
            {
                list = new List<Vector2i>();
                _knownCheckpointsByArea[areaHash] = list;
            }
            if (list.All(p => p.Distance(pos) > 25f))
                list.Add(pos);
        }

        public string Name => "ZoneExplorerTask";
        public string Description => "Autonomously explores walkable zone grid nodes with POE2Radar full-map tile landmark & SleepingObjects awareness.";
        public string Author => "Antigravity";
        public string Version => "1.2.0";

        private readonly HashSet<long> _clearedSectors = new HashSet<long>();
        private readonly Stopwatch _breadcrumbSaveSw = Stopwatch.StartNew();

        private sealed class PersistedAreaBreadcrumbs
        {
            public long UpdatedUtcTicks { get; set; }
            public List<int[]> Visited { get; set; }
            public List<int[]> Landmarks { get; set; }
        }


        private Vector2i GetBestCheckpointDestination(Vector2i myPos)
        {
            // During Delirium Mirror Sprint or when a Unique Map Boss is visible, fast-travel ONLY toward the Boss/BossArena,
            // never backward to a stale grid waypoint (which can teleport out of the fog or away from the boss!).
            bool deliriumSprint = LokiPoe.CurrentWorldArea?.IsMap == true && AtlasProgressionService.IsTimedDeliriumMirrorSprintActive();
            var liveBoss = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                .Where(m => m != null && m.IsValid && !m.IsDead && m.IsHostile && m.Rarity == Rarity.Unique &&
                            !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m) &&
                            ExilePather.PathDistance(myPos, m.Position) < 1_000_000f)
                .OrderBy(m => m.Distance)
                .FirstOrDefault();
            if (liveBoss != null)
            {
                return liveBoss.Distance > 300f ? liveBoss.Position : Vector2i.Zero;
            }
            if (LokiPoe.CurrentWorldArea?.IsMap == true)
            {
                try
                {
                    var bossIcon = LokiPoe.InstanceInfo.MinimapIcons?
                        .FirstOrDefault(i => i != null && i.MinimapIcon != null && i.LastSeenPosition != Vector2i.Zero &&
                                             IsValidLiveBossMinimapIcon(i.MinimapIcon.Name, i.NetworkObject) &&
                                             !LootAndInteractTask.IsPoiCompletedOrBlacklisted(i.NetworkObject?.Id ?? 0, i.LastSeenPosition) &&
                                             !IsAlreadyVisited(i.LastSeenPosition, 55) &&
                                             !IsUnreachablePosition(i.LastSeenPosition, 42));
                    if (bossIcon != null)
                        return myPos.Distance(bossIcon.LastSeenPosition) > 300f ? bossIcon.LastSeenPosition : Vector2i.Zero;

                    if (!deliriumSprint &&
                        _activeMinimapPoiPos != Vector2i.Zero &&
                        !IsAlreadyVisited(_activeMinimapPoiPos, 55) &&
                        !LootAndInteractTask.IsPoiCompletedOrBlacklisted(0, _activeMinimapPoiPos) &&
                        !IsUnreachablePosition(_activeMinimapPoiPos, 42))
                        return myPos.Distance(_activeMinimapPoiPos) > 300f ? _activeMinimapPoiPos : Vector2i.Zero;
                }
                catch { }
            }
            if (deliriumSprint)
            {
                var bossArena = _zoneLandmarks
                    .Where(l => l.Category == Poe2RadarLandmarkScanner.LandmarkCategory.QuestOrBossBonus &&
                                !IsQuestOrBossLandmarkVisited(l, 55))
                    .OrderBy(l => myPos.Distance(l.WalkablePosition))
                    .FirstOrDefault();
                return (bossArena != null && myPos.Distance(bossArena.WalkablePosition) > 300f)
                    ? bossArena.WalkablePosition
                    : Vector2i.Zero;
            }

            bool rush = ForbiddenRitesSettings.Instance.RushObjectives;
            if (!rush)
            {
                var questLm = _zoneLandmarks
                    .Where(l => l.Category == Poe2RadarLandmarkScanner.LandmarkCategory.QuestOrBossBonus)
                    .Where(l => !IsQuestOrBossLandmarkVisited(l, 55) &&
                                !IsLandmarkSuppressed(l.WalkablePosition) &&
                                !IsUnreachablePosition(l.WalkablePosition, 42))
                    .OrderBy(l => myPos.Distance(l.WalkablePosition))
                    .FirstOrDefault();
                if (questLm != null)
                    return questLm.WalkablePosition;
            }

            var forwardLm = _zoneLandmarks
                .Where(l => l.Category == Poe2RadarLandmarkScanner.LandmarkCategory.ForwardExit)
                .Where(l => !Poe2CampaignSpeedrunRouter.IsAreaBehindSpeedrunTarget(l.Label))
                .Where(l => !_inZoneArrivalOrigins.Any(o => l.WalkablePosition.Distance(o) <= 65f))
                .Where(l => ExilePather.PathExistsBetween(myPos, l.WalkablePosition))
                .OrderByDescending(l => GetCampaignLandmarkPriority(l.Label, LokiPoe.CurrentWorldArea))
                .ThenBy(l => myPos.Distance(l.WalkablePosition))
                .FirstOrDefault();
            if (forwardLm != null)
                return forwardLm.WalkablePosition;

            // If a ForwardExit (e.g. Aggorat behind Viper Napuatzi's arena barrier) is discovered on the radar
            // but currently unreachable via ExilePather, march toward the furthest reachable point along its vector
            // so we engage the blocking boss instead of ping-ponging on the far side of the zone.
            var blockedForwardLm = _zoneLandmarks
                .Where(l => l.Category == Poe2RadarLandmarkScanner.LandmarkCategory.ForwardExit)
                .Where(l => !Poe2CampaignSpeedrunRouter.IsAreaBehindSpeedrunTarget(l.Label))
                .Where(l => !_inZoneArrivalOrigins.Any(o => l.WalkablePosition.Distance(o) <= 65f))
                .OrderByDescending(l => GetCampaignLandmarkPriority(l.Label, LokiPoe.CurrentWorldArea))
                .FirstOrDefault();
            if (blockedForwardLm != null && myPos.Distance(blockedForwardLm.WalkablePosition) > 120f)
            {
                foreach (double t in new[] { 0.85, 0.72, 0.58, 0.45, 0.32, 0.22, 0.14 })
                {
                    var probe = new Vector2i(
                        myPos.X + (int)Math.Round((blockedForwardLm.WalkablePosition.X - myPos.X) * t),
                        myPos.Y + (int)Math.Round((blockedForwardLm.WalkablePosition.Y - myPos.Y) * t));
                    var walkable = ExilePather.FastWalkablePositionFor(probe, 30, true);
                    if (walkable != Vector2i.Zero &&
                        walkable.Distance(myPos) > 25f &&
                        ExilePather.PathExistsBetween(myPos, walkable))
                    {
                        return walkable;
                    }
                }
            }

            if (_waypoints.Count > 0 && _currentWaypointIndex < _waypoints.Count)
            {
                Vector2i activeWp = _waypoints[_currentWaypointIndex];
                if (activeWp != Vector2i.Zero && myPos.Distance(activeWp) > 300f)
                    return activeWp;
            }

            return Vector2i.Zero;
        }

        private static readonly Stopwatch _lastAliveUniqueBossSw = new Stopwatch();

        public static async Task<bool> TryFastTravelCheckPointUiAsync(Vector2i explicitTargetPos = default)
        {
            if (!LokiPoe.InGameState.CheckPointUi.IsOpened)
                return false;

            uint areaHash = LokiPoe.LocalData.AreaHash;
            Vector2i myPos = LokiPoe.MyPosition;
            Vector2i resolvedTargetPos = explicitTargetPos;
            Vector2i currentCpPos = Vector2i.Zero;

            try
            {
                var cps = LokiPoe.InGameState.CheckPointUi.Checkpoints;
                if (cps != null && cps.Count > 0)
                {
                    foreach (var c in cps)
                    {
                        if (c != null && c.Position != Vector2i.Zero)
                        {
                            RecordActivatedCheckpoint(areaHash, c.Position);
                            if (c.IsCurrent)
                                currentCpPos = c.Position;
                        }
                    }

                    if (cps.Count > 1 && (!_checkpointWarpCooldownSw.IsRunning || _checkpointWarpCooldownSw.ElapsedMilliseconds >= 10000))
                    {
                        Vector2i targetPos = explicitTargetPos != Vector2i.Zero
                            ? explicitTargetPos
                            : (_activeInstance != null ? _activeInstance.GetBestCheckpointDestination(myPos) : Vector2i.Zero);
                        resolvedTargetPos = targetPos;

                        if (targetPos != Vector2i.Zero && myPos.Distance(targetPos) > 200f)
                        {
                            long cpNowMs = _checkpointSessionSw.ElapsedMilliseconds;
                            foreach (var cp in cps.Where(c => c != null && !c.IsCurrent).OrderBy(c => c.Position.Distance(targetPos)))
                            {
                                if (ShouldSuppressDestinationCheckpointWarp(areaHash, cp.Position, targetPos, cpNowMs))
                                    continue;
                                float savedDist = myPos.Distance(targetPos) - cp.Position.Distance(targetPos);
                                if (savedDist < 200f)
                                    break;

                                var res = LokiPoe.InGameState.CheckPointUi.TakeCheckpoint(cp.Id);
                                if (res == LokiPoe.InGameState.CheckPointUi.TakeCheckpointResult.None)
                                {
                                    Log.InfoFormat("[CheckPointUi] Fast-traveling via Checkpoint {0} -> {1} (saves {2:F0}f toward {3})!",
                                        cp.Id, cp.Position, savedDist, targetPos);
                                    _checkpointWarpCooldownSw.Restart();
                                    RecordCheckpointDestWarpCooldown(areaHash, cp.Position, targetPos);
                                    await Coroutine.Sleep(700);
                                    return true;
                                }

                                if (res.ToString().Contains("NativeUnavailable", StringComparison.OrdinalIgnoreCase))
                                {
                                    if (!_checkPointNativeUnavailableLoggedOnce)
                                    {
                                        _checkPointNativeUnavailableLoggedOnce = true;
                                        Log.Info("[CheckPointUi] TakeCheckpoint returned NativeUnavailable — using 2D UI Element.CenterClickLocation() fallback.");
                                    }

                                    // 2D UI Click Fallback on Checkpoint UI Element (resolved dynamically by Int64 field signature per Rule 17)
                                    var cpAddrField = typeof(LokiPoe.InGameState.CheckPointUi.Checkpoint)
                                        .GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)
                                        .FirstOrDefault(f => f.FieldType == typeof(long));
                                    long cpAddr = cpAddrField != null ? (long)cpAddrField.GetValue(cp) : 0L;
                                    if (cpAddr != 0)
                                    {
                                        var cpEl = LokiPoe.Memory.GetObject<DreamPoeBot.Loki.Element>(cpAddr);
                                        if (cpEl != null && cpEl.IsValid && cpEl.IsVisible)
                                        {
                                            Vector2i clickLoc = cpEl.CenterClickLocation();
                                            if (clickLoc.X > 20 && clickLoc.Y > 20)
                                            {
                                                Vector2i prePos = LokiPoe.MyPosition;
                                                LokiPoe.ProcessHookManager.ClearAllKeyStates();
                                                MouseManager.SetMousePosition(clickLoc, false);
                                                await Coroutine.Sleep(90);
                                                MouseManager.ClickLMB(clickLoc.X, clickLoc.Y);
                                                for (int w = 0; w < 6; w++)
                                                {
                                                    await Coroutine.Sleep(180);
                                                    if (!LokiPoe.IsInGame || LokiPoe.MyPosition.Distance(prePos) > 40f)
                                                    {
                                                        _checkpointWarpCooldownSw.Restart();
                                                        RecordCheckpointDestWarpCooldown(areaHash, cp.Position, targetPos);
                                                        Log.InfoFormat("[CheckPointUi] 2D UI Checkpoint warp succeeded ({0} -> {1}, saved {2:F0}f toward {3})!",
                                                            prePos, LokiPoe.MyPosition, savedDist, targetPos);
                                                        if (LokiPoe.InGameState.CheckPointUi.IsOpened)
                                                        {
                                                            await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.CheckPointUi.IsOpened, 200, 1, "CheckPointUi.PostWarp");
                                                        }
                                                        return true;
                                                    }
                                                }
                                                break;
                                            }
                                        }
                                    }
                                    continue;
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.DebugFormat("[CheckPointUi] Fast-travel inspection note: {0}", ex.Message);
            }

            // Record a 25s no-warp cooldown on all nearby Checkpoint world objects (and current checkpoint position)
            // so neither ZoneExplorerTask nor LootAndInteractTask immediately reopens the same Checkpoint.
            try
            {
                long nowMs = _checkpointSessionSw.ElapsedMilliseconds;
                bool recordedAnyObj = false;
                foreach (var cpObj in LokiPoe.ObjectManager.Objects.Where(o => IsCheckpointObject(o) && o.Distance <= 45f))
                {
                    RecordCheckpointNoWarpCooldown(areaHash, cpObj.Id, cpObj.Position, resolvedTargetPos, myPos, nowMs);
                    recordedAnyObj = true;
                }
                if (!recordedAnyObj)
                {
                    RecordCheckpointNoWarpCooldown(areaHash, 0, currentCpPos != Vector2i.Zero ? currentCpPos : myPos, resolvedTargetPos, myPos, nowMs);
                }
            }
            catch { }

            if (LokiPoe.InGameState.CheckPointUi.IsOpened)
            {
                Log.Info("[CheckPointUi] Closing CheckPointUi via Escape (no time-saving warp).");
                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.CheckPointUi.IsOpened, 250, 1, "ZoneExplorerTask.CheckPointUi");
            }
            return true;
        }

        /// <summary>
        /// Shared Smart Checkpoint Fast-Travel helper for both LootAndInteractTask (>300f backtracks) and ZoneExplorerTask (>300f frontier/landmark travel):
        /// If an activated Checkpoint is within 140f and another known Checkpoint in _knownCheckpointsByArea[areaHash] saves >= 240f toward targetPos,
        /// approaches the Checkpoint, opens CheckPointUi, and warps via TakeCheckpoint / 2D UI CenterClickLocation fallback.
        /// </summary>
        public static async Task<bool> TryFastTravelViaNearbyCheckpointAsync(Vector2i targetPos)
        {
            if (targetPos == Vector2i.Zero || !LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return false;

            if (_checkpointWarpCooldownSw.IsRunning && _checkpointWarpCooldownSw.ElapsedMilliseconds < 10000)
                return false;

            Vector2i myPos = LokiPoe.MyPosition;
            float directDist = myPos.Distance(targetPos);
            if (directDist <= 300f)
                return false;

            uint areaHash = LokiPoe.LocalData.AreaHash;
            if (!_knownCheckpointsByArea.TryGetValue(areaHash, out var knownCps) || knownCps == null || knownCps.Count < 2)
                return false;

            long nowMs = _checkpointSessionSw.ElapsedMilliseconds;
            if (!knownCps.Any(cp => directDist - cp.Distance(targetPos) >= 240f &&
                                    !ShouldSuppressDestinationCheckpointWarp(areaHash, cp, targetPos, nowMs)))
                return false;

            const float maxNearbyCpSearch = 140f;
            var nearbyCp = LokiPoe.ObjectManager.Objects
                .Where(o => IsCheckpointObject(o) && o.IsTargetable && o.Distance <= maxNearbyCpSearch)
                .Where(o => !ShouldSuppressCheckpointReopen(areaHash, o.Id, o.Position, targetPos, myPos, nowMs))
                .Where(o =>
                {
                    Vector2i w = ExilePather.IsWalkable(o.Position) ? o.Position : ExilePather.FastWalkablePositionFor(o.Position, 20, true);
                    return w != Vector2i.Zero &&
                           ExilePather.PathExistsBetween(myPos, w) &&
                           ExilePather.PathDistance(myPos, w) <= maxNearbyCpSearch + 25f;
                })
                .OrderBy(o => o.Distance)
                .FirstOrDefault();

            if (nearbyCp == null)
                return false;

            if (nearbyCp.Distance > 18f)
            {
                if (_checkpointApproachId != nearbyCp.Id)
                {
                    _checkpointApproachId = nearbyCp.Id;
                    _checkpointApproachSw.Restart();
                }
                else if (_checkpointApproachSw.ElapsedMilliseconds >= 6000)
                {
                    Log.WarnFormat("[CheckPointUi] Approach to Checkpoint {0} ({1:F0}f) timed out (>6.0s); cooling down.",
                        nearbyCp.Id, nearbyCp.Distance);
                    RecordCheckpointNoWarpCooldown(areaHash, nearbyCp.Id, nearbyCp.Position, targetPos, myPos, nowMs);
                    _checkpointApproachId = 0;
                    return false;
                }

                if (PlayerMoverManager.Current != null && PlayerMoverManager.Current.MoveTowards(nearbyCp.Position))
                {
                    await Coroutine.Sleep(50);
                    return true;
                }
                return false;
            }
            _checkpointApproachId = 0;

            RecordActivatedCheckpoint(areaHash, nearbyCp.Position);
            Log.InfoFormat("[CheckPointUi] Opening nearby Checkpoint {0} ({1:F0}f) to fast-travel toward {2} ({3:F0}f away)...",
                nearbyCp.Id, nearbyCp.Distance, targetPos, directDist);
            await Coroutines.FinishCurrentAction(true);
            await Coroutines.InteractWith(nearbyCp, false);
            for (int w = 0; w < 6 && !LokiPoe.InGameState.CheckPointUi.IsOpened; w++)
                await Coroutine.Sleep(120);

            if (LokiPoe.InGameState.CheckPointUi.IsOpened)
            {
                RecordCheckpointNoWarpCooldown(areaHash, nearbyCp.Id, nearbyCp.Position, targetPos, myPos, nowMs);
                await TryFastTravelCheckPointUiAsync(targetPos);
                return true;
            }

            if (++_checkpointOpenFailCount >= 2)
            {
                _checkpointOpenFailCount = 0;
                RecordCheckpointNoWarpCooldown(areaHash, nearbyCp.Id, nearbyCp.Position, targetPos, myPos, nowMs);
            }
            return false;
        }

        public static bool IsRequiredQuestOrPermanentBonusLandmark(
            string label,
            IReadOnlyCollection<string> activeQuestTexts = null,
            string primaryLandmark = null)
        {
            if (string.IsNullOrWhiteSpace(label))
                return false;

            if (label.Contains("Waypoint", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Checkpoint", StringComparison.OrdinalIgnoreCase))
                return false;

            if (!string.IsNullOrWhiteSpace(primaryLandmark) &&
                label.Contains(primaryLandmark, StringComparison.OrdinalIgnoreCase))
                return true;

            if (activeQuestTexts != null)
            {
                foreach (var qt in activeQuestTexts)
                {
                    if (!string.IsNullOrWhiteSpace(qt) &&
                        qt.IndexOf(label, StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
                }
            }

            // Permanent skill/spirit/resist/life/quest bonuses in PoE2 campaign
            return label.Contains("Spirit", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("Skill", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("Resist", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("Candlemass", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("King in the Mists", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("Freythorn", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("Ritual", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("Bog Witch", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("Ignagduk", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("Blackjaw", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("Silverfist", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("Kabala", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("Sisters of Garukhan", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("Venom", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("Una's Lute", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("Generator", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("Canal Mechanism", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("Sacrificial Heart", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("Sun Clan", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("Stones of Serle", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("Golden Tomb", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("Altar", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("Bell", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("Boss", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("ArenaMiddle", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("Lumerius", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("DoryaniBeachhead", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("CedrusSquare", StringComparison.OrdinalIgnoreCase);
        }

        public static Poe2RadarLandmarkScanner.DiscoveredLandmark SelectCampaignObjectiveLandmark(
            IReadOnlyList<Poe2RadarLandmarkScanner.DiscoveredLandmark> questAndBonusCandidates,
            IReadOnlyList<Poe2RadarLandmarkScanner.DiscoveredLandmark> forwardExitCandidates,
            bool rushObjectives,
            IReadOnlyCollection<string> activeQuestTexts = null,
            string primaryLandmark = null)
        {
            // Priority 1: Active Quest / Permanent Bonus Objectives (never skipped by RushObjectives=true)
            if (questAndBonusCandidates != null && questAndBonusCandidates.Count > 0)
            {
                var requiredQuest = questAndBonusCandidates
                    .FirstOrDefault(l => l != null && IsRequiredQuestOrPermanentBonusLandmark(l.Label, activeQuestTexts, primaryLandmark));
                if (requiredQuest != null)
                    return requiredQuest;

                if (!rushObjectives)
                    return questAndBonusCandidates[0];
            }

            // Priority 2: Forward Progression Exit
            if (forwardExitCandidates != null && forwardExitCandidates.Count > 0)
                return forwardExitCandidates[0];

            // Priority 3: Any remaining QuestOrBossBonus when no ForwardExit exists
            if (questAndBonusCandidates != null && questAndBonusCandidates.Count > 0)
                return questAndBonusCandidates[0];

            return null;
        }

        private bool IsQuestOrBossLandmarkVisited(Poe2RadarLandmarkScanner.DiscoveredLandmark lm, int radius = 52)
        {
            if (lm == null)
                return true;

            string label = lm.Label ?? string.Empty;
            if (ForbiddenRitesSettings.Instance.EnableDedicatedFarm &&
                string.Equals(LokiPoe.CurrentWorldArea?.Id, "G4_10", StringComparison.OrdinalIgnoreCase) &&
                label.Contains("Boss", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            if (label.Contains("Una's Lute", StringComparison.OrdinalIgnoreCase))
            {
                var mainInv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main);
                if (mainInv?.Items != null && mainInv.Items.Any(i => i != null &&
                        ((i.Name ?? string.Empty).Contains("Una's Lute", StringComparison.OrdinalIgnoreCase) ||
                         (i.FullName ?? string.Empty).Contains("Una's Lute", StringComparison.OrdinalIgnoreCase))))
                {
                    return true;
                }

                // Only consider visited if the chest is visible & already opened AND no unlooted quest item is on the ground
                var luteChest = LokiPoe.ObjectManager.GetObjectsByType<Chest>()
                    .FirstOrDefault(c => c != null && c.IsValid &&
                        ((c.Name ?? string.Empty).Contains("Una's Lute", StringComparison.OrdinalIgnoreCase) ||
                         (c.Metadata ?? string.Empty).Contains("Una/Lutebox", StringComparison.OrdinalIgnoreCase)));
                if (luteChest != null && luteChest.IsOpened)
                {
                    bool luteOnGround = LokiPoe.ObjectManager.GetObjectsByType<WorldItem>()
                        .Any(w => w != null && w.IsValid && w.IsTargetable && w.Item != null &&
                                  ((w.Item.Name ?? string.Empty).Contains("Una's Lute", StringComparison.OrdinalIgnoreCase) ||
                                   (w.Item.FullName ?? string.Empty).Contains("Una's Lute", StringComparison.OrdinalIgnoreCase)));
                    if (!luteOnGround)
                        return true;
                }

                return false;
            }

            if (label.Contains("Canal Mechanism", StringComparison.OrdinalIgnoreCase))
            {
                var lever = LokiPoe.ObjectManager.Objects
                    .Where(o => o != null && o.IsValid && o.Metadata != null &&
                                (o.Metadata.Contains("WaterLevelLever", StringComparison.OrdinalIgnoreCase) ||
                                 (o.Name ?? string.Empty).Contains("Canal Mechanism", StringComparison.OrdinalIgnoreCase)))
                    .OrderBy(o => o.Position.Distance(lm.WalkablePosition))
                    .FirstOrDefault(o => o.Position.Distance(lm.WalkablePosition) <= 65f);

                if (lever != null && (lever.Components?.StateMachineComponent?.StageStates?.Any(st =>
                        st != null && st.Name.Equals("water_level", StringComparison.OrdinalIgnoreCase) && st.Value >= 1) ?? false))
                    return true;

                if (lever != null && lever.Distance <= 65f && !lever.IsTargetable)
                    return true; // Locked until another lever is pulled; skip for now without permanently blacklisting.

                if (!ExilePather.PathExistsBetween(LokiPoe.Me.Position, lm.WalkablePosition))
                    return true; // Behind undrained water; re-check once another lever drains it.

                return false;
            }

            if (_visitedQuestLandmarkPositions.Contains(lm.WalkablePosition))
                return true;

            if (IsAlreadyVisited(lm.WalkablePosition, radius))
            {
                _visitedQuestLandmarkPositions.Add(lm.WalkablePosition);
                return true;
            }
            return false;
        }

        public static bool IsLiveBossMinimapIconName(string iconName)
        {
            if (string.IsNullOrEmpty(iconName))
                return false;
            if (!iconName.Contains("Boss", StringComparison.OrdinalIgnoreCase))
                return false;
            if (iconName.Contains("Checkpoint", StringComparison.OrdinalIgnoreCase) ||
                iconName.Contains("Arena", StringComparison.OrdinalIgnoreCase) ||
                iconName.Contains("Door", StringComparison.OrdinalIgnoreCase))
                return false;
            return true;
        }

        public static bool IsValidLiveBossMinimapIcon(string iconName, NetworkObject networkObject)
        {
            if (!IsLiveBossMinimapIconName(iconName))
                return false;
            if (networkObject != null)
            {
                if (!(networkObject is Monster bm) || !bm.IsValid || bm.IsDead)
                    return false;
            }
            return true;
        }

        public static bool IsDeliriumBossRushLandmark(Poe2RadarLandmarkScanner.DiscoveredLandmark landmark)
        {
            if (landmark == null || landmark.Category != Poe2RadarLandmarkScanner.LandmarkCategory.QuestOrBossBonus)
                return false;
            string label = landmark.Label ?? string.Empty;
            string tilePath = landmark.TilePath ?? string.Empty;
            return label.Contains("Boss", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("Arena", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("BossLeaguePrecursorBeacon", StringComparison.OrdinalIgnoreCase) ||
                   tilePath.Contains("BossLeaguePrecursorBeacon", StringComparison.OrdinalIgnoreCase) ||
                   tilePath.Contains("Boss", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsBossLeaguePrecursorBeaconLandmark(Poe2RadarLandmarkScanner.DiscoveredLandmark landmark)
        {
            if (landmark == null)
                return false;
            string label = landmark.Label ?? string.Empty;
            string tilePath = landmark.TilePath ?? string.Empty;
            return label.Contains("BossLeaguePrecursorBeacon", StringComparison.OrdinalIgnoreCase) ||
                   tilePath.Contains("BossLeaguePrecursorBeacon", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsFalseMapBossArenaArrival(
            Poe2RadarLandmarkScanner.DiscoveredLandmark landmark,
            Vector2i myPos,
            IEnumerable<Vector2i> aliveUniqueBossPositions)
        {
            if (landmark == null || landmark.WalkablePosition == Vector2i.Zero)
                return false;
            string label = landmark.Label ?? string.Empty;
            string tilePath = landmark.TilePath ?? string.Empty;
            bool isMapBossArena = label.Contains("MapBossArena", StringComparison.OrdinalIgnoreCase) ||
                                  tilePath.Contains("MapBossArena", StringComparison.OrdinalIgnoreCase);
            if (!isMapBossArena)
                return false;
            if (myPos.Distance(landmark.WalkablePosition) > 100f)
                return false;
            if (aliveUniqueBossPositions != null)
            {
                foreach (var bossPos in aliveUniqueBossPositions)
                {
                    if (bossPos != Vector2i.Zero &&
                        (landmark.WalkablePosition.Distance(bossPos) <= 140f || myPos.Distance(bossPos) <= 140f))
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        private static Vector2i GetQuestOrBossLandmarkTarget(Poe2RadarLandmarkScanner.DiscoveredLandmark lm)
        {
            if (lm == null)
                return Vector2i.Zero;

            if ((lm.Label ?? string.Empty).Contains("Una's Lute", StringComparison.OrdinalIgnoreCase))
            {
                var luteChest = LokiPoe.ObjectManager.GetObjectsByType<Chest>()
                    .FirstOrDefault(c => c != null && c.IsValid && c.IsTargetable && !c.IsOpened &&
                        ((c.Name ?? string.Empty).Contains("Una's Lute", StringComparison.OrdinalIgnoreCase) ||
                         (c.Metadata ?? string.Empty).Contains("Una/Lutebox", StringComparison.OrdinalIgnoreCase)));
                if (luteChest != null)
                    return luteChest.Position;
            }

            return lm.WalkablePosition;
        }

        private bool IsAlreadyVisited(Vector2i pt, int radius = 52)
        {
            if (radius >= 100 &&
                LokiPoe.IsInGame &&
                _clearedSectors.Contains(PackSectorForPos(pt)))
            {
                return true;
            }
            if (_layer0Grid != null && radius >= 48 && _layer0Grid.IsExplored(pt.X, pt.Y))
                return true;
            for (int i = 0; i < _visitedPositions.Count; i++)
            {
                if (_visitedPositions[i].Distance(pt) <= radius)
                    return true;
            }
            return false;
        }

        private static bool IsEntryZoneBeforeTownUnlock(string areaId, Poe2CampaignSpeedrunRouter.SpeedrunNode speedTarget)
        {
            if (string.IsNullOrEmpty(areaId))
                return false;
            var avail = LokiPoe.InstanceInfo.AvailableWaypoints;
            if (areaId.Equals("G1_1", StringComparison.OrdinalIgnoreCase))
                return (speedTarget?.AreaId?.Equals("G1_town", StringComparison.OrdinalIgnoreCase) == true) ||
                       avail == null || !avail.ContainsKey("G1_town");
            if (areaId.Equals("G2_1", StringComparison.OrdinalIgnoreCase))
                return (speedTarget?.AreaId?.Equals("G2_town", StringComparison.OrdinalIgnoreCase) == true) ||
                       avail == null || !avail.ContainsKey("G2_town");
            if (areaId.Equals("G3_1", StringComparison.OrdinalIgnoreCase))
                return (speedTarget?.AreaId?.Equals("G3_town", StringComparison.OrdinalIgnoreCase) == true) ||
                       avail == null || !avail.ContainsKey("G3_town");
            return false;
        }

        private bool IsLandmarkSuppressed(Vector2i pos)
        {
            if (pos == Vector2i.Zero) return true;
            long nowMs = _exploreEpochSw.ElapsedMilliseconds;
            foreach (var kvp in _blacklistedForwardLandmarks)
            {
                if (nowMs < kvp.Value && kvp.Key.Distance(pos) <= 45f)
                    return true;
            }
            if (_stuckPocketZones.Any(z => nowMs < z.ExpireMs && z.Pos.Distance(pos) <= 90f))
                return true;
            if (_inZoneArrivalOrigins.Any(o => o.Distance(pos) <= 65f))
                return true;
            return false;
        }

        private bool ShouldIgnoreSleepingPoi(Poe2RadarLandmarkScanner.DiscoveredLandmark poi, string curZoneId, bool skipVenomCryptsPoi)
        {
            if (poi == null)
                return true;
            if (poi.Category == Poe2RadarLandmarkScanner.LandmarkCategory.BackwardOrIgnored)
                return true;
            string lbl = poi.Label ?? string.Empty;
            string tilePath = poi.TilePath ?? string.Empty;
            if (LokiPoe.CurrentWorldArea?.IsMap == true &&
                (lbl.Contains("Checkpoint", StringComparison.OrdinalIgnoreCase) ||
                 tilePath.Contains("Checkpoint", StringComparison.OrdinalIgnoreCase) ||
                 lbl.Contains("Waypoint", StringComparison.OrdinalIgnoreCase) ||
                 tilePath.Contains("Waypoint", StringComparison.OrdinalIgnoreCase)))
                return true;
            if (lbl.Contains("Troubled Camp", StringComparison.OrdinalIgnoreCase) ||
                lbl.Contains("VENDOR", StringComparison.OrdinalIgnoreCase))
                return true;
            if (skipVenomCryptsPoi && lbl.Contains("Venom Crypts", StringComparison.OrdinalIgnoreCase))
                return true;
            if (poi.Category == Poe2RadarLandmarkScanner.LandmarkCategory.ForwardExit &&
                Poe2CampaignSpeedrunRouter.IsAreaBehindSpeedrunTarget(lbl))
                return true;
            if (poi.Category == Poe2RadarLandmarkScanner.LandmarkCategory.OptionalOrSide &&
                (poi.TilePath ?? string.Empty).Contains("AreaTransition", StringComparison.OrdinalIgnoreCase))
            {
                string rawLabel = lbl.StartsWith("SleepingPOI:", StringComparison.OrdinalIgnoreCase)
                    ? lbl.Substring("SleepingPOI:".Length).Trim()
                    : lbl;
                if (Poe2CampaignSpeedrunRouter.IsAreaBehindSpeedrunTarget(rawLabel))
                    return true;
                if (string.Equals(curZoneId, "G3_14", StringComparison.OrdinalIgnoreCase) &&
                    Poe2CampaignSpeedrunRouter.GetCurrentSpeedrunTarget() != null &&
                    (rawLabel.Contains("Door", StringComparison.OrdinalIgnoreCase) ||
                     rawLabel.Contains("Stairs", StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }
            }
            if (IsLandmarkSuppressed(poi.WalkablePosition))
                return true;
            if (_visitedQuestLandmarkPositions.Any(p => p.Distance(poi.WalkablePosition) <= 45f))
                return true;
            bool isSleepingRuneshapePoi =
                !tilePath.Contains("Detonator", StringComparison.OrdinalIgnoreCase) &&
                !lbl.Contains("Detonator", StringComparison.OrdinalIgnoreCase) &&
                !tilePath.Contains("Expedition2EncounterQuest", StringComparison.OrdinalIgnoreCase) &&
                (tilePath.Contains("Expedition2", StringComparison.OrdinalIgnoreCase) ||
                 tilePath.Contains("RuneEncounter", StringComparison.OrdinalIgnoreCase) ||
                 lbl.Contains("Expedition2", StringComparison.OrdinalIgnoreCase) ||
                 lbl.Contains("RuneEncounter", StringComparison.OrdinalIgnoreCase));
            if (isSleepingRuneshapePoi)
            {
                Vector2i checkPos = poi.RawGridCenter != Vector2i.Zero ? poi.RawGridCenter : poi.WalkablePosition;
                if (ExpeditionRuneshapeTask.IsRemnantCompletedOrBlacklisted(0, checkPos) ||
                    ExpeditionRuneshapeTask.IsRuneshapeBlockedByExpedition(checkPos, out _))
                {
                    return true;
                }
            }
            if (LokiPoe.IsInGame && LokiPoe.Me != null && _blockedExploreDirs.Count > 0)
            {
                long nowMs = _exploreEpochSw.ElapsedMilliseconds;
                Vector2i curPos = LokiPoe.MyPosition;
                if (_stuckPocketZones.Any(z => nowMs < z.ExpireMs && z.Pos.Distance(curPos) <= 90f) &&
                    _blockedExploreDirs.Any(b => nowMs < b.ExpireMs &&
                        ((long)(poi.WalkablePosition.X - curPos.X) * b.Dir.X +
                         (long)(poi.WalkablePosition.Y - curPos.Y) * b.Dir.Y) > 0))
                {
                    return true;
                }
            }
            return false;
        }

    }
}
