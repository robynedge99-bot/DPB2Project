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
        public static long ComputeGlobalWatchdogLandmarkCooldownMs(bool isQuestBonus, bool isForwardExit)
        {
            // Never permanently skip QuestOrBossBonus, but apply a temporary 60s cooldown on a global stuck watchdog
            // so unreachable boss arenas (e.g. Cradle of the Nine BossArenaMiddle) never deadlock exploration forever.
            if (isQuestBonus)
                return 60000L;
            return isForwardExit ? 20000L : 120000L;
        }

        public static bool ShouldAllowBehindTargetFastExit(
            int fieldStepIndex,
            int targetWpStepIndex,
            bool targetWpIsTown,
            bool isCompletedDeadEnd = false)
        {
            if (isCompletedDeadEnd)
                return true;
            if (!targetWpIsTown && fieldStepIndex > 0 && targetWpStepIndex > 0 && targetWpStepIndex <= fieldStepIndex)
                return false;
            return true;
        }

        public static bool IsOpaqueNonTargetableBarrierMetadata(string metadata)
        {
            if (string.IsNullOrEmpty(metadata))
                return false;
            return metadata.Contains("DarknessBlocker", StringComparison.OrdinalIgnoreCase) ||
                   metadata.Contains("DreamBarrierBlocking", StringComparison.OrdinalIgnoreCase);
        }

        public static bool DoesPathCrossClosedBarrier(
            IReadOnlyList<Vector2i> path,
            IReadOnlyList<Vector2i> barriers,
            float clearanceRadius = 24f)
        {
            if (path == null || path.Count == 0 || barriers == null || barriers.Count == 0)
                return false;

            for (int i = 0; i < path.Count; i++)
            {
                var node = path[i];
                for (int b = 0; b < barriers.Count; b++)
                {
                    if (node.Distance(barriers[b]) <= clearanceRadius)
                        return true;
                }
                if (i + 1 < path.Count)
                {
                    var mid = new Vector2i((node.X + path[i + 1].X) / 2, (node.Y + path[i + 1].Y) / 2);
                    for (int b = 0; b < barriers.Count; b++)
                    {
                        if (mid.Distance(barriers[b]) <= clearanceRadius)
                            return true;
                    }
                }
            }
            return false;
        }

        public static bool IsEligibleLocalSubIslandReturn(
            bool isTargetable,
            string transitionName,
            bool isLocalTransitionType,
            string destinationId,
            string currentAreaId,
            string currentAreaName,
            bool isVisitedTransition,
            bool nearSecretRoomIcon)
        {
            string name = transitionName ?? string.Empty;
            bool isDoor = name.Contains("Door", StringComparison.OrdinalIgnoreCase);
            bool isStairs = name.Contains("Stairs", StringComparison.OrdinalIgnoreCase);
            bool isArena = string.Equals(name.Trim(), "Arena", StringComparison.OrdinalIgnoreCase);

            // Walk-through/multi-stage boss arenas (e.g., G1_11 The Crowbell 'Arena' exit) can report
            // IsTargetable == false while still exposing a walkable local return path once the gates open.
            bool allowUntargetableArenaExit = isArena && isLocalTransitionType &&
                                              string.Equals(currentAreaId, "G1_11", StringComparison.OrdinalIgnoreCase);
            if (!isTargetable && !allowUntargetableArenaExit)
                return false;

            bool isLocalDestination =
                string.IsNullOrEmpty(destinationId) ||
                string.Equals(destinationId, "NULL", StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrEmpty(currentAreaId) && string.Equals(destinationId, currentAreaId, StringComparison.OrdinalIgnoreCase));

            if (!isLocalDestination)
                return false;

            bool matchesCurZone =
                !string.IsNullOrWhiteSpace(currentAreaName) &&
                string.Equals(name.Trim(), currentAreaName.Trim(), StringComparison.OrdinalIgnoreCase);

            bool typeOrNameAllowed = isLocalTransitionType || isStairs || (nearSecretRoomIcon && isDoor);
            if (!typeOrNameAllowed)
                return false;

            return isVisitedTransition ||
                   matchesCurZone ||
                   isStairs ||
                   allowUntargetableArenaExit ||
                   (isLocalTransitionType && isDoor) ||
                   (nearSecretRoomIcon && isDoor);
        }

        public static bool IsInZoneTransitionOnCooldown(long elapsedMs, long cooldownMs = 30000L)
            => elapsedMs >= 0 && elapsedMs < cooldownMs;

        public static bool CanTakeForwardLandmarkTransition(
            bool isVisited,
            bool isOnCooldown,
            int localTraversalCount,
            int attempts,
            int maxAttempts = 4,
            int maxLocalTraversals = 2)
            => !isVisited && !isOnCooldown && localTraversalCount < maxLocalTraversals && attempts < maxAttempts;

        private bool IsTransitionOnInZoneCooldown(int transitionId, long cooldownMs = 30000L)
        {
            return _inZoneTransitionCooldowns.TryGetValue(transitionId, out var sw) &&
                   sw != null && sw.IsRunning &&
                   IsInZoneTransitionOnCooldown(sw.ElapsedMilliseconds, cooldownMs);
        }

        private void StampInZoneTransitionCooldown(int transitionId)
        {
            if (transitionId == 0) return;
            _inZoneTransitionCooldowns[transitionId] = Stopwatch.StartNew();
        }

        public static bool IsExplorableClosedDoor(
            string name,
            string metadata,
            bool isDoor,
            bool isOpened,
            bool isTargetable)
        {
            if (isOpened || !isTargetable)
                return false;
            string n = name ?? string.Empty;
            string m = metadata ?? string.Empty;
            string[] excluded = { "Forcewall", "ForceField", "Statue", "Boss", "Arena", "Vault", "Locked", "SpikeGate", "Pillar", "Bridge" };
            for (int i = 0; i < excluded.Length; i++)
            {
                if (n.Contains(excluded[i], StringComparison.OrdinalIgnoreCase) ||
                    m.Contains(excluded[i], StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            return isDoor ||
                   n.Contains("Door", StringComparison.OrdinalIgnoreCase) ||
                   m.Contains("Door", StringComparison.OrdinalIgnoreCase) ||
                   n.Contains("Gate", StringComparison.OrdinalIgnoreCase) ||
                   m.Contains("Gate", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsUnlockableArenaGateBlockage(
            string name,
            string metadata,
            bool isOpened,
            bool isTargetable,
            bool hasAdjacentLockedTransition)
        {
            if (isOpened || !isTargetable)
                return false;
            string n = name ?? string.Empty;
            string m = metadata ?? string.Empty;
            if (n.Contains("Forcewall", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Forcewall", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("ForceField", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("ForceField", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("SpikeGate", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("SpikeGate", StringComparison.OrdinalIgnoreCase))
                return false;
            return hasAdjacentLockedTransition ||
                   n.Contains("Loose Membrane", StringComparison.OrdinalIgnoreCase) ||
                   m.Contains("BeastArenaDoor", StringComparison.OrdinalIgnoreCase);
        }

        private readonly List<Vector2i> _visitedPositions = new List<Vector2i>();
        private readonly List<Vector2i> _archivedSubzoneVisitedPositions = new List<Vector2i>();
        private readonly HashSet<Vector2i> _subIslandSweptPoints = new HashSet<Vector2i>();
        private Vector2i _activeSubIslandSweepTarget = Vector2i.Zero;

        public static Vector2i? PickSubIslandExitSweepPoint(
            Vector2i myPos,
            IReadOnlyCollection<Vector2i> visitedBreadcrumbs,
            HashSet<Vector2i> sweptPoints,
            float minDist = 110f)
        {
            if (visitedBreadcrumbs == null || visitedBreadcrumbs.Count == 0)
                return null;

            Vector2i best = Vector2i.Zero;
            float bestDist = -1f;
            foreach (var p in visitedBreadcrumbs)
            {
                if (p == Vector2i.Zero)
                    continue;
                float d = p.Distance(myPos);
                if (d < minDist)
                    continue;
                bool nearSwept = false;
                if (sweptPoints != null)
                {
                    foreach (var s in sweptPoints)
                    {
                        if (p.Distance(s) <= 80f)
                        {
                            nearSwept = true;
                            break;
                        }
                    }
                }
                if (nearSwept)
                    continue;
                if (d > bestDist)
                {
                    bestDist = d;
                    best = p;
                }
            }
            return best != Vector2i.Zero ? best : (Vector2i?)null;
        }

        public static Vector2i? PickSubIslandEntranceSweepPoint(
            Vector2i myPos,
            IReadOnlyCollection<Vector2i> entranceIconPositions,
            Vector2i zoneEntryOrigin,
            HashSet<Vector2i> sweptPoints,
            float minOriginSeparation = 140f,
            IReadOnlyCollection<Vector2i> waypointIconPositions = null,
            float minWaypointSeparation = 300f)
        {
            if (entranceIconPositions == null || entranceIconPositions.Count == 0)
                return null;

            Vector2i best = Vector2i.Zero;
            float bestDist = float.MaxValue;
            foreach (var p in entranceIconPositions)
            {
                if (p == Vector2i.Zero)
                    continue;
                if (zoneEntryOrigin != Vector2i.Zero && p.Distance(zoneEntryOrigin) <= minOriginSeparation)
                    continue;
                bool nearWaypoint = false;
                if (waypointIconPositions != null)
                {
                    foreach (var wp in waypointIconPositions)
                    {
                        if (wp != Vector2i.Zero && p.Distance(wp) <= minWaypointSeparation)
                        {
                            nearWaypoint = true;
                            break;
                        }
                    }
                }
                if (nearWaypoint)
                    continue;
                float d = p.Distance(myPos);
                if (d <= 40f)
                    continue;
                bool nearSwept = false;
                if (sweptPoints != null)
                {
                    foreach (var s in sweptPoints)
                    {
                        if (p.Distance(s) <= 80f)
                        {
                            nearSwept = true;
                            break;
                        }
                    }
                }
                if (nearSwept)
                    continue;
                if (d < bestDist)
                {
                    bestDist = d;
                    best = p;
                }
            }
            return best != Vector2i.Zero ? best : (Vector2i?)null;
        }

        public static (int ArchivedCount, int RestoredCount) PartitionAndRestoreSubzoneBreadcrumbs(
            List<Vector2i> activeVisited,
            List<Vector2i> archivedVisited,
            Vector2i jumpCheckOrigin,
            Func<Vector2i, Vector2i, bool> pathExistsBetween)
        {
            if (activeVisited == null || archivedVisited == null || pathExistsBetween == null)
                return (0, 0);

            int archivedCount = 0;
            for (int i = activeVisited.Count - 1; i >= 0; i--)
            {
                Vector2i p = activeVisited[i];
                if (!pathExistsBetween(jumpCheckOrigin, p))
                {
                    activeVisited.RemoveAt(i);
                    if (!archivedVisited.Any(a => a.Distance(p) <= 6f))
                    {
                        archivedVisited.Add(p);
                        archivedCount++;
                    }
                }
            }

            int restoredCount = 0;
            for (int i = archivedVisited.Count - 1; i >= 0; i--)
            {
                Vector2i p = archivedVisited[i];
                if (pathExistsBetween(jumpCheckOrigin, p))
                {
                    archivedVisited.RemoveAt(i);
                    if (!activeVisited.Any(a => a.Distance(p) <= 6f))
                    {
                        activeVisited.Add(p);
                        restoredCount++;
                    }
                }
            }

            return (archivedCount, restoredCount);
        }
        private readonly List<Vector2i> _unreachablePositions = new List<Vector2i>();
        private readonly HashSet<int> _visitedTransitions = new HashSet<int>();
        private readonly Dictionary<int, int> _doorAutoAttempts = new Dictionary<int, int>();
        private readonly HashSet<int> _blacklistedDoorAutoIds = new HashSet<int>();
        private int _activeDoorAutoId;
        private readonly Stopwatch _activeDoorAutoSw = new Stopwatch();
        private Vector2i _lastForwardTransitionPos;
        private int _lastForwardTransitionId;
        private uint _lastForwardTransitionAreaHash;
        private readonly Stopwatch _sealedBossBarrierSw = new Stopwatch();
        private readonly Stopwatch _sealedBossRespawnCooldownSw = new Stopwatch();
        private readonly Stopwatch _lastBossArenaIconSteerSw = new Stopwatch();
        private readonly Stopwatch _bossArenaIconSteerTotalSw = new Stopwatch();
        private uint _bossArenaIconSteerHash;
        private bool _bossArenaIconSteerSuppressed;
        private uint _sealedBossRespawnAreaHash;
        private int _sealedBossRespawnAttempts;
        private readonly Dictionary<int, int> _transitionAttempts = new Dictionary<int, int>();
        private readonly List<Vector2i> _inZoneArrivalOrigins = new List<Vector2i>();
        private readonly Dictionary<int, Stopwatch> _inZoneTransitionCooldowns = new Dictionary<int, Stopwatch>();
        private readonly Dictionary<int, int> _localTransitionTraversals = new Dictionary<int, int>();
        private int _subIslandSweepMoveFailTicks;
        private readonly Stopwatch _lockedTransitionDwellSw = new Stopwatch();
        private int _lockedTransitionDwellId;
        private readonly Dictionary<Vector2i, long> _blacklistedForwardLandmarks = new Dictionary<Vector2i, long>();
        private readonly Dictionary<Vector2i, int> _forwardLandmarkUnreachableTicks = new Dictionary<Vector2i, int>();
        private readonly Dictionary<Vector2i, int> _forwardLandmarkMoveFailTicks = new Dictionary<Vector2i, int>();
        private Vector2i _activeForwardLandmarkPos = Vector2i.Zero;
        private float _forwardLandmarkBestDist = float.MaxValue;
        private readonly Stopwatch _forwardLandmarkSw = new Stopwatch();
        private readonly Stopwatch _bossHuntLogSw = new Stopwatch();
        private readonly Stopwatch _bossCooldownClock = Stopwatch.StartNew();
        private readonly Stopwatch _localIslandDiagSw = new Stopwatch();
        private readonly Dictionary<int, long> _inactiveBossCooldownUntilMs = new Dictionary<int, long>();
        private readonly Stopwatch _forwardLandmarkTickGapSw = new Stopwatch();


        private static uint _lastUniqueBossAreaHash;

        public static long ComputeBossDropSettleMs(string areaId)
        {
            // Oriana's Dream (G6_5): Book of Specialisation can take 20-30s to drop after defeating Oriana, the Fractured.
            return string.Equals(areaId, "G6_5", StringComparison.OrdinalIgnoreCase) ? 20000L : 3500L;
        }

        private static bool HasNearbyUnlootedBossOrQuestDrop(Vector2i myPos)
        {
            try
            {
                uint curHash = LokiPoe.LocalData.AreaHash;
                if (curHash != _lastUniqueBossAreaHash)
                {
                    _lastUniqueBossAreaHash = curHash;
                    _lastAliveUniqueBossSw.Reset();
                }

                bool hasAliveUnique = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                    .Any(m => m != null && m.IsValid && !m.IsDead && m.HealthPercent > 0f &&
                              m.Rarity == Rarity.Unique && m.Distance <= 160f);
                if (hasAliveUnique)
                {
                    _lastAliveUniqueBossSw.Restart();
                    return true;
                }

                if (_lastAliveUniqueBossSw.IsRunning &&
                    _lastAliveUniqueBossSw.ElapsedMilliseconds < ComputeBossDropSettleMs(LokiPoe.CurrentWorldArea?.Id))
                    return true;

                foreach (var wi in LokiPoe.ObjectManager.GetObjectsByType<WorldItem>())
                {
                    if (wi == null || !wi.IsValid || wi.Item == null || wi.Distance > 160f)
                        continue;
                    var item = wi.Item;
                    string cls = item.Class ?? string.Empty;
                    string meta = item.Metadata ?? string.Empty;
                    string name = item.FullName ?? item.Name ?? string.Empty;
                    bool isQuestOrBook = cls.Contains("Quest", StringComparison.OrdinalIgnoreCase) ||
                        meta.Contains("Quest", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("Ledger", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("Book", StringComparison.OrdinalIgnoreCase);
                    if (isQuestOrBook ||
                        (wi.Distance <= 95f &&
                         (name.Contains("Uncut", StringComparison.OrdinalIgnoreCase) ||
                          item.Rarity == Rarity.Unique ||
                          (cls.Contains("Currency", StringComparison.OrdinalIgnoreCase) &&
                           (name.Contains("Exalted", StringComparison.OrdinalIgnoreCase) ||
                            name.Contains("Chaos", StringComparison.OrdinalIgnoreCase) ||
                            name.Contains("Divine", StringComparison.OrdinalIgnoreCase) ||
                            name.Contains("Alchemy", StringComparison.OrdinalIgnoreCase) ||
                            name.Contains("Regal", StringComparison.OrdinalIgnoreCase))))))
                    {
                        if (ExilePather.PathExistsBetween(myPos, wi.Position))
                            return true;
                    }
                }
            }
            catch { }
            return false;
        }

        /// <summary>
        /// Decision 5: Hybrid Instant Dead-End / Wrong-Zone Fast-Exit:
        /// Uses a reachable local Waypoint (<= 120f) immediately when available (saving a Town load screen),
        /// otherwise casts & enters an immediate Town Portal instead of walking back across the dungeon on foot.
        /// </summary>
        private async Task<bool> TryHybridFastExitZoneAsync(string targetWpAreaId, string reason)
        {
            if (TrialOfChaosTask.IsActivelySeekingTempleOfChaos() || SekhemasTrialTask.IsActivelySeekingSekhemas())
                return false;

            Vector2i myPos = LokiPoe.MyPosition;
            if (HasNearbyUnlootedBossOrQuestDrop(myPos))
                return false;

            bool hostileClose = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                .Any(m => m != null && m.IsValid && !m.IsDead && m.IsHostile && m.IsTargetable && !m.IsHidden &&
                          m.Distance < 30f && !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m) && !ForbiddenRitesRoutine.IsDamageImmune(m));
            if (hostileClose)
                return false;

            uint currentHash = LokiPoe.LocalData.AreaHash;
            if (!string.IsNullOrEmpty(targetWpAreaId) &&
                !ShouldSkipLocalWaypointFastExit(
                    targetWpAreaId,
                    currentHash,
                    _failedFastExitWpTarget,
                    _failedFastExitWpHash,
                    _failedFastExitWpUntilUtc,
                    DateTime.UtcNow) &&
                !Poe2CampaignSpeedrunRouter.IsWaypointUnreached(targetWpAreaId) &&
                LokiPoe.InstanceInfo.AvailableWaypoints?.ContainsKey(targetWpAreaId) == true)
            {
                var localWp = LokiPoe.ObjectManager.Waypoint ??
                    LokiPoe.ObjectManager.GetObjectsByType<NetworkObject>()
                        .FirstOrDefault(o => o != null && o.IsValid && o.IsTargetable && o.Distance <= 120f &&
                            ((o.Metadata ?? string.Empty).Contains("Waypoint", StringComparison.OrdinalIgnoreCase) ||
                             (o.Name ?? string.Empty).Equals("Waypoint", StringComparison.OrdinalIgnoreCase)));
                if (localWp != null && localWp.IsValid && localWp.IsTargetable && localWp.Distance <= 120f)
                {
                    Vector2i wpWalk = ExilePather.IsWalkable(localWp.Position)
                        ? localWp.Position
                        : ExilePather.FastWalkablePositionFor(localWp.Position, 20, true);
                    if (wpWalk != Vector2i.Zero && ExilePather.PathExistsBetween(myPos, wpWalk))
                    {
                        Log.InfoFormat("[ZoneExplorerTask] Hybrid fast-exit ({0}): using local Waypoint ({1:F0}f) -> '{2}'.",
                            reason, localWp.Distance, targetWpAreaId);
                        _pendingFastExitTargetWpId = targetWpAreaId;
                        _pendingFastExitAreaHash = currentHash;
                        _pendingFastExitSw.Restart();
                        var st = await Poe2CampaignSpeedrunRouter.FastTravelViaTownWaypointWithStatusAsync(targetWpAreaId);
                        if (st == Poe2CampaignSpeedrunRouter.WaypointTravelStatus.Succeeded)
                        {
                            ClearPendingFastExitTarget();
                        }
                        else if (st == Poe2CampaignSpeedrunRouter.WaypointTravelStatus.UnavailableOrFailed)
                        {
                            RecordFailedLocalWaypointFastExit(targetWpAreaId, currentHash);
                            ClearPendingFastExitTarget();
                        }
                        if (st != Poe2CampaignSpeedrunRouter.WaypointTravelStatus.UnavailableOrFailed)
                            return true;
                    }
                }
            }

            if (LokiPoe.InGameState.CanOpenTownPortal &&
                (!_wrongZonePortalSw.IsRunning || _wrongZonePortalSw.ElapsedMilliseconds >= 10000))
            {
                _wrongZonePortalSw.Restart();
                TownVendorAndStashTask.SkipNextReturnPortal = true;
                Log.InfoFormat("[ZoneExplorerTask] Hybrid fast-exit ({0}): casting instant Town Portal -> '{1}'.",
                    reason, string.IsNullOrEmpty(targetWpAreaId) ? "Town" : targetWpAreaId);
                await OpenAndEnterTownPortalAsync(Log);
                return true;
            }

            return false;
        }


        private async Task<bool> TryTakeAreaTransitionAsync(AreaTransition transition, string description)
        {
            if (transition == null || !transition.IsValid)
                return false;

            if (TrialOfChaosTask.IsActivelySeekingTempleOfChaos() &&
                string.Equals(LokiPoe.CurrentWorldArea?.Id, "G3_5", StringComparison.OrdinalIgnoreCase) &&
                !(transition.Name ?? string.Empty).Contains("Temple of Chaos", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (description != null &&
                description.StartsWith("ForwardExit", StringComparison.OrdinalIgnoreCase))
            {
                _localTransitionTraversals.TryGetValue(transition.Id, out int fwdTravCount);
                _transitionAttempts.TryGetValue(transition.Id, out int fwdAttempts);
                if (!CanTakeForwardLandmarkTransition(
                        _visitedTransitions.Contains(transition.Id),
                        IsTransitionOnInZoneCooldown(transition.Id),
                        fwdTravCount,
                        fwdAttempts))
                {
                    return false;
                }
            }

            float interactRange = transition.Name != null && transition.Name.Contains("Stairs", StringComparison.OrdinalIgnoreCase) ? 12f : 26f;
            if (transition.Distance > interactRange)
            {
                Vector2i moveDest = ExilePather.IsWalkable(transition.Position)
                    ? transition.Position
                    : ExilePather.FastWalkablePositionFor(transition.Position, 12, true);
                if (moveDest == Vector2i.Zero) moveDest = transition.Position;
                if (PlayerMoverManager.Current != null && PlayerMoverManager.Current.MoveTowards(moveDest))
                {
                    await Coroutine.Sleep(40);
                    return true;
                }
                if (LokiPoe.StateManager.IsEscapeStateActive)
                {
                    await UiEscapeGuard.DismissEscapeMenuAsync(250, "ZoneExplorerTask.TransitionEscape");
                    return true;
                }
                // Even if MoveTowards returned false on a 1-tick unstuck recovery, don't abandon a close forward transition to random grid exploration.
                if (transition.Distance <= 250f)
                {
                    await Coroutine.Sleep(60);
                    return true;
                }
                return false;
            }

            _transitionAttempts.TryGetValue(transition.Id, out int attempts);
            attempts++;
            _transitionAttempts[transition.Id] = attempts;

            Vector2i beforePos = LokiPoe.MyPosition;
            uint beforeHash = LokiPoe.LocalData.AreaHash;
            Log.InfoFormat("[ZoneExplorerTask] Taking {0} (attempt {1}/4, targetable={2})...", description, attempts, transition.IsTargetable);
            bool ok;
            if (!transition.IsTargetable)
            {
                Vector2i walkDest = ExilePather.IsWalkable(transition.Position)
                    ? transition.Position
                    : ExilePather.FastWalkablePositionFor(transition.Position, 20, true);
                if (walkDest == Vector2i.Zero)
                    walkDest = transition.Position;
                ok = PlayerMoverManager.Current != null && PlayerMoverManager.Current.MoveTowards(walkDest);
                await Coroutine.Sleep(450);
            }
            else
            {
                ok = await Coroutines.InteractWith(transition, false);
            }

            // P0.5: Poll up to 2000ms so fade-to-black intra-zone boat/gangplank transitions ('Isle of Kin', 'Ngakanu') complete before checking
            bool inZoneTeleport = false;
            bool transitioned = false;
            for (int waitStep = 0; waitStep < 20; waitStep++)
            {
                await Coroutine.Sleep(100);
                if (!LokiPoe.IsInGame)
                {
                    transitioned = true;
                    break;
                }
                if (LokiPoe.LocalData.AreaHash != beforeHash)
                {
                    transitioned = true;
                    break;
                }
                if (LokiPoe.MyPosition.Distance(beforePos) > 100f)
                {
                    inZoneTeleport = true;
                    transitioned = true;
                    break;
                }
            }

            bool isArenaTransition = transition.Name != null && transition.Name.Contains("Arena", StringComparison.OrdinalIgnoreCase);
            if (isArenaTransition && transitioned)
            {
                _transitionAttempts.Remove(transition.Id);
            }
            if (inZoneTeleport)
            {
                Vector2i arrivalPos = LokiPoe.MyPosition;
                _inZoneArrivalOrigins.Add(arrivalPos);
                _localTransitionTraversals.TryGetValue(transition.Id, out int localTravCount);
                _localTransitionTraversals[transition.Id] = localTravCount + 1;
                StampInZoneTransitionCooldown(transition.Id);
                foreach (var returnTrans in LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                    .Where(t => t != null && t.IsValid && t.Position.Distance(arrivalPos) <= 65f))
                {
                    _visitedTransitions.Add(returnTrans.Id);
                    StampInZoneTransitionCooldown(returnTrans.Id);
                }
                Log.InfoFormat("[ZoneExplorerTask] In-zone transition '{0}' arrived at {1} (traversal #{2}); blacklisted return transitions within 65f.",
                    transition.Name, arrivalPos, localTravCount + 1);
            }
            if ((!isArenaTransition && (transitioned || attempts >= 4)) ||
                (isArenaTransition && !transitioned && attempts >= 4))
            {
                _visitedTransitions.Add(transition.Id);
                if (!transitioned)
                {
                    Log.WarnFormat("[ZoneExplorerTask] Transition '{0}' did not move player after {1} attempts; blacklisting.", transition.Name, attempts);
                }
            }
            else if (!ok)
            {
                Log.DebugFormat("[ZoneExplorerTask] InteractWith('{0}') returned false; will retry.", transition.Name);
            }
            return true;
        }

        /// <summary>
        /// Scores forward AreaTransitions according to the Act 1-4 + Interludes (5.3 -> 5.1 -> 5.2) Speedrun Route Guide.
        /// Higher priority value is taken first when multiple forward exits exist in the same hub/zone.
        /// </summary>
        public static int GetCampaignTransitionPriority(AreaTransition t, DatWorldAreaWrapper currentArea)
        {
            if (t == null) return 0;
            return GetCampaignLandmarkPriority($"{t.Name} {t.Metadata}", currentArea);
        }

        public static int GetCampaignLandmarkPriority(string labelOrName, DatWorldAreaWrapper currentArea)
        {
            if (string.IsNullOrWhiteSpace(labelOrName)) return 0;
            string s = labelOrName;
            string curId = currentArea?.Id?.ToLowerInvariant() ?? string.Empty;
            string curName = currentArea?.Name?.ToLowerInvariant() ?? string.Empty;

            // Act 3: Jiquani's Sanctum (g3_6_2) -> Zicoatl stays invulnerable (CannotBeDamaged=1) until BOTH Generators are powered!
            if (curId.Contains("g3_6_2") || curName.Contains("sanctum"))
            {
                bool hasUnpoweredGenerator = false;
                try
                {
                    hasUnpoweredGenerator = LokiPoe.ObjectManager.Objects.Any(o =>
                        o != null && o.IsValid && o.IsTargetable &&
                        ((o.Metadata != null && o.Metadata.Contains("MachinariumGeneratorButton", StringComparison.OrdinalIgnoreCase)) ||
                         (o.Name != null && o.Name.Contains("Generator", StringComparison.OrdinalIgnoreCase))) &&
                        !(o.Components?.StateMachineComponent?.StageStates?.Any(st =>
                            st != null && st.IsActive && st.Name != null &&
                            st.Name.IndexOf("activate", StringComparison.OrdinalIgnoreCase) >= 0) ?? false));
                }
                catch { }

                if (hasUnpoweredGenerator)
                {
                    if (s.Contains("Generator", StringComparison.OrdinalIgnoreCase)) return 140;
                    if (s.Contains("Boss", StringComparison.OrdinalIgnoreCase) ||
                        s.Contains("Zicoatl", StringComparison.OrdinalIgnoreCase) ||
                        s.Contains("Corruption", StringComparison.OrdinalIgnoreCase))
                    {
                        return -15;
                    }
                }
            }

            // Universal all-acts priority: boost the active Poe2CampaignSpeedrunRouter target & PrimaryLandmark,
            // and deprioritize any landmark/area already behind the speedrun target.
            var speedTarget = Poe2CampaignSpeedrunRouter.GetCurrentSpeedrunTarget();
            if (speedTarget != null)
            {
                if ((!string.IsNullOrEmpty(speedTarget.AreaName) && s.Contains(speedTarget.AreaName, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrEmpty(speedTarget.PrimaryLandmark) && s.Contains(speedTarget.PrimaryLandmark, StringComparison.OrdinalIgnoreCase)))
                {
                    return 120;
                }
                if (Poe2CampaignSpeedrunRouter.IsAreaBehindSpeedrunTarget(s))
                    return -20;
            }

            // Act 2: Deshar (g2_8) -> prioritize Path of Mourning forward exit over non-exit lore/corpse landmarks
            if (curId.Contains("g2_8") || curName.Equals("deshar", StringComparison.OrdinalIgnoreCase))
            {
                if (s.Contains("Path of Mourning", StringComparison.OrdinalIgnoreCase)) return 100;
                if (s.Contains("Forgotten Corpses", StringComparison.OrdinalIgnoreCase)) return -10;
            }

            // Act 2: Buried Shrines (g2_4_3) -> rush straight to The Water Goddess / The Vestibule / The Heart of Keth (Azarian boss arena)
            if (curId.Contains("g2_4_3") || curName.Contains("buried shrines"))
            {
                if (s.Contains("Water Goddess", StringComparison.OrdinalIgnoreCase)) return 100;
                if (s.Contains("Vestibule", StringComparison.OrdinalIgnoreCase)) return 95;
                if (s.Contains("Heart of Keth", StringComparison.OrdinalIgnoreCase)) return 90;
                if (s.Contains("Buried Shrines", StringComparison.OrdinalIgnoreCase)) return 80;
                if (s.Contains("Elemental Offering", StringComparison.OrdinalIgnoreCase)) return 10;
            }

            // Act 1: The Grelwood (g1_4) -> Red Vale first (if no Runed Spikes), but if Runed Spikes are in inventory, prioritize Grim Tangle!
            if (curId.Contains("g1_4") || curName.Contains("grelwood"))
            {
                bool hasSpikes = false;
                try
                {
                    var inv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main);
                    hasSpikes = inv?.Items?.Any(i => i != null && i.Name.Contains("Runed Spikes", StringComparison.OrdinalIgnoreCase)) ?? false;
                }
                catch { }

                if (hasSpikes)
                {
                    // Spikes acquired! Head forward to Grim Tangle
                    if (s.Contains("Grim Tangle", StringComparison.OrdinalIgnoreCase)) return 100;
                    if (s.Contains("Red Vale", StringComparison.OrdinalIgnoreCase)) return 10;
                }
                else
                {
                    if (s.Contains("Red Vale", StringComparison.OrdinalIgnoreCase)) return 100;
                    if (s.Contains("Grim Tangle", StringComparison.OrdinalIgnoreCase)) return 20;
                }
            }

            // Act 1: Cemetery of the Eternals (g1_7) -> Dynamic progression: Mausoleum (G1_8) -> Tomb (G1_9) -> Memorial Gate / Lachlann (G1_7)
            if (curId.Contains("g1_7") || curName.Contains("cemetery"))
            {
                Poe2CampaignSpeedrunRouter.GetCemeteryProgressionStage(
                    out bool needMausoleum, out bool needTomb, out _);
                if (needMausoleum)
                {
                    if (s.Contains("Mausoleum", StringComparison.OrdinalIgnoreCase) || s.Contains("Praetor", StringComparison.OrdinalIgnoreCase))
                        return 125;
                    return 5;
                }
                if (needTomb)
                {
                    if (s.Contains("Tomb", StringComparison.OrdinalIgnoreCase) || s.Contains("Consort", StringComparison.OrdinalIgnoreCase))
                        return 125;
                    return 5;
                }
                if (s.Contains("Hunting Grounds", StringComparison.OrdinalIgnoreCase) ||
                    s.Contains("Arena", StringComparison.OrdinalIgnoreCase) ||
                    s.Contains("Memorial", StringComparison.OrdinalIgnoreCase) ||
                    s.Contains("Lachlann", StringComparison.OrdinalIgnoreCase)) return 125;

                return 5;
            }

            // Act 1: Mausoleum of the Praetor (g1_8) / Tomb of the Consort (g1_9) -> Return to Cemetery of the Eternals
            if (curId.Contains("g1_8") || curName.Contains("mausoleum") || curId.Contains("g1_9") || curName.Contains("tomb"))
            {
                if (s.Contains("Cemetery", StringComparison.OrdinalIgnoreCase)) return 100;
                if (s.Contains("Forgotten Riches", StringComparison.OrdinalIgnoreCase)) return 80;
            }

            // Act 1: The Hunting Grounds (g1_11) -> Freythorn (+30 Spirit King in the Mists) before Ogham Farmlands
            if (curId.Contains("g1_11") || curName.Contains("hunting grounds"))
            {
                if (s.Contains("Freythorn", StringComparison.OrdinalIgnoreCase) || s.Contains("Canopy", StringComparison.OrdinalIgnoreCase)) return 100;
                if (s.Contains("Farmlands", StringComparison.OrdinalIgnoreCase)) return 50;
            }

            // Act 2: Traitor's Passage -> The Halani Gates (skip Balbala side room during speedrun)
            if (curName.Contains("traitor"))
            {
                if (s.Contains("Halani", StringComparison.OrdinalIgnoreCase)) return 100;
                if (s.Contains("Balbala", StringComparison.OrdinalIgnoreCase)) return -50;
            }

            // Act 2: Valley of the Titans -> Titan Grotto (Zalmarath)
            if (curName.Contains("titans"))
            {
                if (s.Contains("Titan Grotto", StringComparison.OrdinalIgnoreCase)) return 100;
            }

            // Act 2: Deshar -> The Spires of Deshar (Sisters of Garukhan +10% Lightning Res)
            if (curName.Contains("deshar") && !curName.Contains("spires"))
            {
                if (s.Contains("Spires of Deshar", StringComparison.OrdinalIgnoreCase)) return 100;
            }

            // Act 3: Jungle Ruins (G3_3) -> Infested Barrens vs Venom Crypts
            if (curId.Contains("g3_3") || curName.Contains("jungle ruins"))
            {
                bool hasVenomDraughtQuest = Poe2CampaignSpeedrunRouter.GetActiveQuestTrackerTexts().Any(q =>
                    q.Contains("Take a Venom Draught", StringComparison.OrdinalIgnoreCase));
                if (!hasVenomDraughtQuest && s.Contains("Venom Crypts", StringComparison.OrdinalIgnoreCase)) return 100;
                if (s.Contains("Infested Barrens", StringComparison.OrdinalIgnoreCase)) return hasVenomDraughtQuest ? 100 : 85;
            }

            // Act 3: Complete campaign progression priorities
            if (curName.Contains("infested barrens"))
            {
                if (s.Contains("Chimeral Wetlands", StringComparison.OrdinalIgnoreCase)) return 100;
                if (s.Contains("Azak Bog", StringComparison.OrdinalIgnoreCase)) return 85;
                if (s.Contains("Matlan Waterways", StringComparison.OrdinalIgnoreCase)) return 80;
                if (s.Contains("Larva Hollow", StringComparison.OrdinalIgnoreCase)) return -10;
            }
            if (curName.Contains("chimeral wetlands"))
            {
                if (s.Contains("Deadly Nest", StringComparison.OrdinalIgnoreCase) || s.Contains("Xyclucian", StringComparison.OrdinalIgnoreCase)) return 100;
                if (s.Contains("Machinarium", StringComparison.OrdinalIgnoreCase)) return 95;
                if (s.Contains("Temple of Chaos", StringComparison.OrdinalIgnoreCase)) return -10;
            }
            if (curName.Contains("machinarium"))
            {
                if (s.Contains("Sanctum", StringComparison.OrdinalIgnoreCase)) return 100;
            }
            if (curName.Contains("sanctum"))
            {
                if (s.Contains("Zicoatl", StringComparison.OrdinalIgnoreCase) || s.Contains("Arena", StringComparison.OrdinalIgnoreCase)) return 100;
            }
            // Act 3: The Drowned City -> The Molten Vault (Mektul Reforging Bench) & Utzaal -> Aggorat -> Black Chambers
            if (curName.Contains("drowned city"))
            {
                if (s.Contains("Utzaal", StringComparison.OrdinalIgnoreCase)) return 95;
                if (s.Contains("Apex of Filth", StringComparison.OrdinalIgnoreCase)) return 90;
                if (s.Contains("Molten Vault", StringComparison.OrdinalIgnoreCase)) return 85;
            }
            if (curName.Contains("utzaal"))
            {
                if (s.Contains("Aggorat", StringComparison.OrdinalIgnoreCase)) return 100;
            }
            if (curName.Contains("aggorat"))
            {
                if (s.Contains("Black Chambers", StringComparison.OrdinalIgnoreCase)) return 100;
            }
            if (curName.Contains("black chambers"))
            {
                if (s.Contains("Doryani", StringComparison.OrdinalIgnoreCase) || s.Contains("Arena", StringComparison.OrdinalIgnoreCase)) return 100;
            }

            // Act 4: Kedge Bay -> Journey's End (Freed Matiki + Captain Hartlin)
            if (curName.Contains("kedge bay"))
            {
                if (s.Contains("Journey's End", StringComparison.OrdinalIgnoreCase)) return 100;
            }

            // Interlude 1 (5.1): Scorched Farmlands (P1_1) -> Stones of Serle before Blackwood
            if (curId.Contains("p1_1") || curName.Contains("scorched farmlands"))
            {
                if (s.Contains("Stones of serle", StringComparison.OrdinalIgnoreCase)) return 100;
                if (s.Contains("Forest 1 of 2", StringComparison.OrdinalIgnoreCase) || s.Contains("Blackwood", StringComparison.OrdinalIgnoreCase)) return 85;
            }

            // Interlude 1 (5.1): Holten -> Wolvenhold (Oswin +2 Passives) before Holten Estate,
            // unless InterludePart1 is already at StateId==5 (Explore Holten -> Holten Estate).
            if (curName.Equals("holten", StringComparison.OrdinalIgnoreCase))
            {
                bool preferEstate = false;
                try
                {
                    var qStates = LokiPoe.InGameState.GetCurrentQuestStates();
                    if (qStates != null && qStates.TryGetValue("InterludePart1", out var p1State) && p1State.Value != null)
                    {
                        int id = p1State.Value.Id;
                        string txt = p1State.Value.QuestStateText ?? string.Empty;
                        if (id == 5 || txt.Contains("Holten Estate", StringComparison.OrdinalIgnoreCase))
                            preferEstate = true;
                    }
                }
                catch { }

                if (preferEstate)
                {
                    if (s.Contains("Holten Estate", StringComparison.OrdinalIgnoreCase)) return 100;
                    if (s.Contains("Wolvenhold", StringComparison.OrdinalIgnoreCase) || s.Contains("Woven", StringComparison.OrdinalIgnoreCase)) return 10;
                }
                else
                {
                    if (s.Contains("Wolvenhold", StringComparison.OrdinalIgnoreCase) || s.Contains("Woven", StringComparison.OrdinalIgnoreCase)) return 100;
                    if (s.Contains("Holten Estate", StringComparison.OrdinalIgnoreCase)) return 60;
                }
            }

            // Interlude 2 (5.2): The Khari Crossing -> Qimah (Seven Pillars permanent stat choice)
            if (curName.Contains("khari crossing"))
            {
                if (s.Contains("Qimah", StringComparison.OrdinalIgnoreCase)) return 95;
                if (s.Contains("Pools of Khatal", StringComparison.OrdinalIgnoreCase)) return 85;
                if (s.Contains("Galai Gates", StringComparison.OrdinalIgnoreCase)) return 80;
            }

            // Interlude 3 (5.3): Glacial Tarn -> Howling Caves (Abominable Yeti +2 Passives) before Kriar Peaks
            if (curName.Contains("glacial tarn"))
            {
                if (s.Contains("Howling Caves", StringComparison.OrdinalIgnoreCase)) return 100;
                if (s.Contains("Kriar Peaks", StringComparison.OrdinalIgnoreCase) || s.Contains("Stagzing", StringComparison.OrdinalIgnoreCase)) return 60;
            }

            return 10;
        }

        /// <summary>
        /// Returns true if the transition sits within 65f of a recorded arrival origin, excluding intra-zone
        /// boat disembark gangplanks (same name as the current area, e.g. "Kedge Bay" on the arrival ship).
        /// </summary>
        private bool IsArrivalOriginTransition(AreaTransition t)
        {
            if (t == null) return false;
            string curName = LokiPoe.CurrentWorldArea?.Name;
            if (!string.IsNullOrEmpty(curName) &&
                string.Equals(t.Name, curName, StringComparison.OrdinalIgnoreCase))
                return false;
            string meta = t.Metadata ?? string.Empty;
            if (meta.Contains("Gangplank", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("Disembark", StringComparison.OrdinalIgnoreCase))
                return false;
            return _inZoneArrivalOrigins.Any(o => t.Position.Distance(o) <= 65f);
        }

        private static bool IsForwardTransition(AreaTransition t, DatWorldAreaWrapper currentArea, string forwardLabel = null)
        {
            if (t == null || !t.IsValid)
                return false;
            if (IsBackwardTransition(t, currentArea) || IsOptionalSideAreaTransition(t))
                return false;
            if (!string.IsNullOrEmpty(forwardLabel) &&
                !string.IsNullOrEmpty(t.Name) &&
                t.Name.Contains(forwardLabel, StringComparison.OrdinalIgnoreCase))
                return true;
            return t.TransitionType != TransitionTypes.Local || GetCampaignTransitionPriority(t, currentArea) > 0;
        }

        private static bool IsBackwardTransition(AreaTransition t, DatWorldAreaWrapper currentArea)
        {
            if (t == null) return false;
            string name = t.Name ?? string.Empty;
            string meta = t.Metadata ?? string.Empty;

            string curAreaId = currentArea?.Id ?? string.Empty;
            // In Act 3 Sandswept Marsh (G3_1), Ziggurat Encampment IS the forward campaign exit!
            // In Temple of Kopec (G3_12), Ziggurat Encampment is the BACKWARD entrance door (forward is Stairs Up -> Ketzuli).
            bool isForwardZigguratEntry = name.Contains("Ziggurat", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(curAreaId, "G3_1", StringComparison.OrdinalIgnoreCase);
            if (isForwardZigguratEntry)
                return false;

            // In Temple of Kopec (G3_12), only Stairs within 55f of a discovered "Stairs Up" landmark are forward;
            // all other "Stairs" transitions lead DOWN to an earlier floor and must be treated as backward.
            if (string.Equals(curAreaId, "G3_12", StringComparison.OrdinalIgnoreCase) &&
                name.Contains("Stairs", StringComparison.OrdinalIgnoreCase) &&
                _activeInstance != null)
            {
                var stairsUpLandmarks = _activeInstance._zoneLandmarks
                    .Where(l => l != null && (l.Label ?? string.Empty).Contains("Stairs Up", StringComparison.OrdinalIgnoreCase))
                    .ToList();
                if (stairsUpLandmarks.Count > 0 &&
                    !stairsUpLandmarks.Any(l => l.WalkablePosition.Distance(t.Position) <= 55f))
                {
                    return true;
                }
            }

            // Towns / Encampments / Hubs are otherwise backward
            if (name.Contains("Encampment", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Town", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Ziggurat", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Caravan", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Kingsmarch", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Refuge", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Bazaar", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Glade", StringComparison.OrdinalIgnoreCase) ||
                (name.Contains("Hideaway", StringComparison.OrdinalIgnoreCase) && !string.Equals(curAreaId, "G5_1", StringComparison.OrdinalIgnoreCase)) ||
                name.Contains("All That Remains", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // Never walk backward into an area behind the active campaign speedrun target (e.g. G5_6 -> G5_5 when targeting G5_7)
            if (!string.IsNullOrEmpty(name) && Poe2CampaignSpeedrunRouter.IsAreaBehindSpeedrunTarget(name))
            {
                return true;
            }

            // Speedrun router guard: never enter an earlier/completed Act 1 zone when our active quest target is ahead
            if (Poe2CampaignSpeedrunRouter.IsAreaBehindSpeedrunTarget(name))
                return true;

            // Act 4 Whakapanu Island (G4_3_1): never re-enter Singing Caverns (G4_3_2) when speedrun target is G4_3_1
            // or Humming Pearl is already looted.
            if (string.Equals(curAreaId, "G4_3_1", StringComparison.OrdinalIgnoreCase) &&
                (name.Contains("Singing Caverns", StringComparison.OrdinalIgnoreCase) || meta.Contains("g4_3_2", StringComparison.OrdinalIgnoreCase)))
            {
                var st = Poe2CampaignSpeedrunRouter.GetCurrentSpeedrunTarget();
                bool hasPearl = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items?
                    .Any(i => i != null && i.IsValid && (i.Name ?? string.Empty).Contains("Humming Pearl", StringComparison.OrdinalIgnoreCase)) ?? false;
                if (hasPearl || (st != null && string.Equals(st.AreaId, "G4_3_1", StringComparison.OrdinalIgnoreCase)))
                    return true;
            }

            string currentId = currentArea?.Id?.ToLowerInvariant() ?? string.Empty;
            string currentName = currentArea?.Name?.ToLowerInvariant() ?? string.Empty;

            // Same-named area transitions (e.g. Act 4 Shrike Island boat/dock arrival transition) are never forward exits.
            if (!string.IsNullOrWhiteSpace(currentName) &&
                string.Equals(name.Trim(), currentName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // Act 1 backward transitions
            if ((currentId.Contains("g1_4") || currentName.Contains("grelwood")) &&
                (name.Contains("clearfell", StringComparison.OrdinalIgnoreCase) || meta.Contains("g1_2", StringComparison.OrdinalIgnoreCase)))
                return true;

            // Note: In The Red Vale (g1_5), the only progression exit IS back to The Grelwood (g1_4)!
            // Therefore, The Grelwood is a forward progression exit from Red Vale, never backward.

            if ((currentId.Contains("g1_7") || currentName.Contains("cemetery")))
            {
                if (name.Contains("grim tangle", StringComparison.OrdinalIgnoreCase) || meta.Contains("g1_6", StringComparison.OrdinalIgnoreCase))
                    return true;

                Poe2CampaignSpeedrunRouter.GetCemeteryProgressionStage(
                    out bool needMausoleum, out bool needTomb, out _);

                if (!needMausoleum &&
                    (name.Contains("Mausoleum", StringComparison.OrdinalIgnoreCase) || name.Contains("Praetor", StringComparison.OrdinalIgnoreCase) || meta.Contains("g1_8", StringComparison.OrdinalIgnoreCase)))
                    return true;

                if ((needMausoleum || !needTomb) &&
                    (name.Contains("Tomb", StringComparison.OrdinalIgnoreCase) || name.Contains("Consort", StringComparison.OrdinalIgnoreCase) || meta.Contains("g1_9", StringComparison.OrdinalIgnoreCase)))
                    return true;
            }

            // Act 3: In Jungle Ruins (G3_3), treat The Venom Crypts (G3_4) as completed/backward once Corpse-snake Venom
            // is looted ("Take a Venom Draught") so we head forward to Infested Barrens / Chimeral Wetlands instead of looping.
            if ((currentId.Contains("g3_3") || currentName.Contains("jungle ruins")) &&
                (name.Contains("Venom Crypts", StringComparison.OrdinalIgnoreCase) || meta.Contains("g3_4", StringComparison.OrdinalIgnoreCase)))
            {
                if (Poe2CampaignSpeedrunRouter.GetActiveQuestTrackerTexts().Any(q =>
                    q.Contains("Take a Venom Draught", StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }
            }

            // In Mausoleum of the Praetor (G1_8) and Tomb of the Consort (G1_9), the progression exit IS back to Cemetery of the Eternals (G1_7)
            // to unlock the Memorial Gate. Do NOT classify Cemetery of the Eternals as backward from G1_8/G1_9!
            if ((currentId.Contains("g1_11") || currentName.Contains("hunting grounds")) &&
                (name.Contains("cemetery", StringComparison.OrdinalIgnoreCase) || meta.Contains("g1_7", StringComparison.OrdinalIgnoreCase)))
                return true;

            if ((currentId.Contains("g1_12") || currentName.Contains("freythorn")) &&
                name.Contains("hunting grounds", StringComparison.OrdinalIgnoreCase))
                return true;

            if ((currentId.Contains("g1_13_1") || currentName.Contains("farmlands")) &&
                name.Contains("hunting grounds", StringComparison.OrdinalIgnoreCase))
                return true;

            if ((currentId.Contains("g1_13_2") || currentName.Contains("ogham village")) &&
                name.Contains("farmlands", StringComparison.OrdinalIgnoreCase))
                return true;

            if ((currentId.Contains("g1_14") || currentName.Contains("manor ramparts")) &&
                name.Contains("ogham village", StringComparison.OrdinalIgnoreCase))
                return true;

            if ((currentId.Contains("g1_15") || currentName.Contains("ogham manor")) &&
                name.Contains("ramparts", StringComparison.OrdinalIgnoreCase))
                return true;

            // Act 2 backward transitions
            if (currentName.Contains("mawdun mine") && name.Contains("mawdun quarry", StringComparison.OrdinalIgnoreCase))
                return true;
            if (currentName.Contains("halani gates") && name.Contains("traitor", StringComparison.OrdinalIgnoreCase))
                return true;
            if (currentName.Contains("the lost city") && name.Equals("Keth", StringComparison.OrdinalIgnoreCase))
                return true;
            if (currentName.Contains("buried shrines") && name.Contains("the lost city", StringComparison.OrdinalIgnoreCase))
                return true;
            if (currentName.Contains("the bone pits") && name.Contains("mastodon badlands", StringComparison.OrdinalIgnoreCase))
                return true;
            if (currentName.Contains("titan grotto") && name.Contains("valley of the titans", StringComparison.OrdinalIgnoreCase))
                return true;
            if (currentName.Contains("path of mourning") && name.Equals("Deshar", StringComparison.OrdinalIgnoreCase))
                return true;
            if (currentName.Contains("spires of deshar") &&
                (name.Equals("Deshar", StringComparison.OrdinalIgnoreCase) || name.Contains("path of mourning", StringComparison.OrdinalIgnoreCase)))
                return true;

            // Act 3 backward transitions
            if (currentName.Contains("jungle ruins") && name.Contains("sandswept marsh", StringComparison.OrdinalIgnoreCase))
                return true;
            if (currentName.Contains("infested barrens") && name.Contains("jungle ruins", StringComparison.OrdinalIgnoreCase))
                return true;
            if (currentName.Contains("chimeral wetlands") && name.Contains("infested barrens", StringComparison.OrdinalIgnoreCase))
                return true;
            if (currentName.Contains("machinarium") && name.Contains("chimeral wetlands", StringComparison.OrdinalIgnoreCase))
                return true;
            if (currentName.Contains("matlan waterways") &&
                (name.Contains("infested barrens", StringComparison.OrdinalIgnoreCase) ||
                 name.Contains("chimeral wetlands", StringComparison.OrdinalIgnoreCase) ||
                 (name.Contains("azak bog", StringComparison.OrdinalIgnoreCase) &&
                  !string.Equals(Poe2CampaignSpeedrunRouter.GetCurrentSpeedrunTarget()?.AreaId, "G3_7", StringComparison.OrdinalIgnoreCase))))
                return true;
            if (currentName.Contains("azak bog") &&
                (name.Contains("infested barrens", StringComparison.OrdinalIgnoreCase) ||
                 name.Contains("matlan waterways", StringComparison.OrdinalIgnoreCase)))
                return true;
            if (currentName.Contains("jiquani's sanctum") && name.Contains("machinarium", StringComparison.OrdinalIgnoreCase))
                return true;
            if (currentName.Contains("drowned city") &&
                (name.Contains("matlan waterways", StringComparison.OrdinalIgnoreCase) ||
                 name.Contains("infested barrens", StringComparison.OrdinalIgnoreCase) ||
                 (name.Contains("molten vault", StringComparison.OrdinalIgnoreCase) &&
                  !string.Equals(Poe2CampaignSpeedrunRouter.GetCurrentSpeedrunTarget()?.AreaId, "G3_9", StringComparison.OrdinalIgnoreCase))))
                return true;
            if (currentName.Contains("drowned city") && name.Contains("apex of filth", StringComparison.OrdinalIgnoreCase))
            {
                bool hasIdol = LokiPoe.InstanceInfo.GetPlayerInventoryItemsBySlot(InventorySlot.Main)
                    .Any(i => i != null && i.IsValid && !string.IsNullOrEmpty(i.Name) && i.Name.Contains("Temple Door Idol", StringComparison.OrdinalIgnoreCase));
                bool g311Done = LokiPoe.InstanceInfo.AvailableWaypoints?.Values.Any(w => w != null && w.Id != null && w.Id.Equals("G3_11", StringComparison.OrdinalIgnoreCase)) == true;
                if (hasIdol || g311Done)
                    return true;
            }
            if (currentName.Contains("apex of filth") && name.Contains("drowned city", StringComparison.OrdinalIgnoreCase))
                return true;
            if (currentName.Contains("temple of kopec") && name.Contains("drowned city", StringComparison.OrdinalIgnoreCase))
                return true;
            if (currentName.Contains("utzaal") && name.Contains("temple of kopec", StringComparison.OrdinalIgnoreCase))
                return true;
            if (currentName.Contains("aggorat") && name.Contains("utzaal", StringComparison.OrdinalIgnoreCase))
                return true;
            if (currentName.Contains("black chambers") && name.Contains("aggorat", StringComparison.OrdinalIgnoreCase))
                return true;

            // Act 4 & Interlude backward transitions
            if (currentName.Contains("journey's end") && name.Contains("kedge bay", StringComparison.OrdinalIgnoreCase))
                return true;
            // G4_4_1 (Eye of Hinekora) -> G4_4_2 (Halls of the Dead) is FORWARD; returning from Halls of the Dead -> Eye of Hinekora is BACKWARD
            if (currentName.Contains("halls of the dead") && name.Contains("eye of hinekora", StringComparison.OrdinalIgnoreCase))
                return true;
            if (currentName.Contains("trial of the ancestors") && name.Contains("halls of the dead", StringComparison.OrdinalIgnoreCase))
                return true;
            if (currentName.Contains("excavation") && name.Contains("arastas", StringComparison.OrdinalIgnoreCase))
                return true;
            if (currentName.Contains("ngakanu") && name.Contains("arastas", StringComparison.OrdinalIgnoreCase))
                return true;
            if (currentName.Contains("heart of the tribe") && name.Contains("ngakanu", StringComparison.OrdinalIgnoreCase))
                return true;
            if (currentName.Contains("solitary confinement") && name.Contains("abandoned prison", StringComparison.OrdinalIgnoreCase))
                return true;
            if (currentName.Contains("howling caves") && name.Contains("glacial tarn", StringComparison.OrdinalIgnoreCase))
                return true;
            if (currentName.Contains("kriar peaks") && name.Contains("glacial tarn", StringComparison.OrdinalIgnoreCase))
                return true;
            if (currentName.Contains("etched ravine") && name.Contains("kriar peaks", StringComparison.OrdinalIgnoreCase))
                return true;
            if (currentName.Contains("cuachic vault") && name.Contains("etched ravine", StringComparison.OrdinalIgnoreCase))
                return true;
            if (currentName.Contains("the blackwood") && name.Contains("scorched farmlands", StringComparison.OrdinalIgnoreCase))
                return true;
            if ((currentId == "p1_1" || currentName.Contains("scorched farmlands")) &&
                name.Contains("stones of serle", StringComparison.OrdinalIgnoreCase) &&
                IsP12StonesOfSerleComplete())
                return true;
            if ((currentId == "p1_2" || currentName.Contains("stones of serle")) &&
                name.Contains("scorched farmlands", StringComparison.OrdinalIgnoreCase))
            {
                bool sioraAliveOrP12Target =
                    string.Equals(Poe2CampaignSpeedrunRouter.GetCurrentSpeedrunTarget()?.AreaId, "P1_2", StringComparison.OrdinalIgnoreCase) ||
                    LokiPoe.ObjectManager.GetObjectsByType<Monster>().Any(m =>
                        m != null && m.IsValid && !m.IsDead &&
                        (m.Name ?? string.Empty).Contains("Siora", StringComparison.OrdinalIgnoreCase));
                if (sioraAliveOrP12Target)
                    return true;
            }
            if (currentName.Contains("aggorat") && name.Contains("black chambers", StringComparison.OrdinalIgnoreCase))
            {
                bool hasHeart = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items?
                    .Any(i => i != null && i.IsValid && (i.Name ?? "").Contains("Sacrificial Heart", StringComparison.OrdinalIgnoreCase)) == true;
                if (hasHeart)
                    return true;
            }
            if (currentName.Contains("holten") && !currentName.Contains("estate") && name.Contains("blackwood", StringComparison.OrdinalIgnoreCase))
                return true;
            if (currentName.Contains("holten") && !currentName.Contains("estate") &&
                (name.Contains("wolvenhold", StringComparison.OrdinalIgnoreCase) || name.Contains("woven", StringComparison.OrdinalIgnoreCase)))
            {
                try
                {
                    var qStates = LokiPoe.InGameState.GetCurrentQuestStates();
                    if (qStates != null && qStates.TryGetValue("InterludePart1", out var p1State) && p1State.Value != null)
                    {
                        int id = p1State.Value.Id;
                        string txt = p1State.Value.QuestStateText ?? string.Empty;
                        if (id == 5 || txt.Contains("Holten Estate", StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                }
                catch { }
            }
            if (currentName.Contains("wolvenhold") && name.Equals("Holten", StringComparison.OrdinalIgnoreCase))
                return true;
            if (currentName.Contains("holten estate") && (name.Contains("wolvenhold", StringComparison.OrdinalIgnoreCase) || name.Equals("Holten", StringComparison.OrdinalIgnoreCase)))
                return true;
            if (currentName.Contains("qimah") && !currentName.Contains("reservoir") && name.Contains("galai gates", StringComparison.OrdinalIgnoreCase))
                return true;
            if (currentName.Contains("qimah reservoir") && name.Equals("Qimah", StringComparison.OrdinalIgnoreCase))
                return true;

            return false;
        }

        private static bool IsP12StonesOfSerleComplete()
        {
            try
            {
                var qStates = LokiPoe.InGameState.GetCurrentQuestStates();
                if (qStates != null && qStates.TryGetValue("InterludePart1", out var p1State) && p1State.Value != null)
                {
                    int id = p1State.Value.Id;
                    string txt = p1State.Value.QuestStateText ?? string.Empty;
                    if (id == 0 || id == 9 || id == 18 ||
                        txt.Contains("Return to the Darkness", StringComparison.OrdinalIgnoreCase) ||
                        txt.Contains("clear the way to the Blackwood", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private static bool IsOptionalSideAreaTransition(AreaTransition t)
        {
            if (t == null) return false;
            string name = t.Name ?? string.Empty;
            string meta = t.Metadata ?? string.Empty;

            bool inEndgameMapOrSubArea = false;
            try
            {
                var curArea = LokiPoe.CurrentWorldArea;
                inEndgameMapOrSubArea = curArea != null &&
                    (curArea.IsMap || AtlasProgressionService.IsEndgameLeagueSubArea(curArea));
            }
            catch { }

            if (!inEndgameMapOrSubArea &&
                (name.Contains("Abyssal Depths", StringComparison.OrdinalIgnoreCase) ||
                 meta.Contains("AbyssSubAreaTransition", StringComparison.OrdinalIgnoreCase) ||
                 meta.Contains("ExpeditionSubArea", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            return name.Contains("Mud Burrow", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("FallenTreeSlash", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("FallenTreeWoods", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Lightless Passage", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("Abyss_Intro", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Trial of the Sekhemas", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("The Temple of Chaos", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Larva Hollow", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("The Molten Vault", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Looted Vault", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Mystic Refuge", StringComparison.OrdinalIgnoreCase);
        }

    }
}
