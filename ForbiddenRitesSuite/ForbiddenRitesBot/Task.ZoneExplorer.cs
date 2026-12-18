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
    public sealed class ZoneExplorerTask : ITask
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();
        // Grim Tangle "living roots" loop guard (see roots check below)
        private static bool _visitedRedValeThisSession;
        private static int _grimTangleBounceCount;
        private readonly List<Vector2i> _waypoints = new List<Vector2i>();
        public static long ComputeGlobalWatchdogLandmarkCooldownMs(bool isQuestBonus, bool isForwardExit)
        {
            // Never permanently skip QuestOrBossBonus, but apply a temporary 60s cooldown on a global stuck watchdog
            // so unreachable boss arenas (e.g. Cradle of the Nine BossArenaMiddle) never deadlock exploration forever.
            if (isQuestBonus)
                return 60000L;
            return isForwardExit ? 20000L : 120000L;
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

        private readonly List<Vector2i> _visitedPositions = new List<Vector2i>();
        private readonly List<Vector2i> _archivedSubzoneVisitedPositions = new List<Vector2i>();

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
        private uint _sealedBossRespawnAreaHash;
        private int _sealedBossRespawnAttempts;
        private readonly Dictionary<int, int> _transitionAttempts = new Dictionary<int, int>();
        private readonly List<Vector2i> _inZoneArrivalOrigins = new List<Vector2i>();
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

        private sealed class OscillationTracker
        {
            private const float ClusterRadius = 35f;
            private const float MinPairSeparation = 80f;
            private const float OriginLeashRadius = 150f;
            private const long WindowMs = 15000L;

            public Vector2i DestA { get; private set; } = Vector2i.Zero;
            public Vector2i DestB { get; private set; } = Vector2i.Zero;
            public Vector2i OriginPos { get; private set; } = Vector2i.Zero;
            public int SwitchCount { get; private set; }
            private readonly Stopwatch _sw = new Stopwatch();

            public void Reset()
            {
                DestA = Vector2i.Zero;
                DestB = Vector2i.Zero;
                OriginPos = Vector2i.Zero;
                SwitchCount = 0;
                _sw.Reset();
            }

            public bool CheckAndRecord(Vector2i dest, Vector2i myPos)
            {
                if (DestA != Vector2i.Zero && dest.Distance(DestA) <= ClusterRadius)
                    return false;

                if (_sw.IsRunning && _sw.ElapsedMilliseconds < WindowMs &&
                    myPos.Distance(OriginPos) < OriginLeashRadius &&
                    DestB != Vector2i.Zero &&
                    dest.Distance(DestB) <= ClusterRadius &&
                    DestA.Distance(DestB) >= MinPairSeparation)
                {
                    SwitchCount++;
                    if (SwitchCount >= 3)
                    {
                        SwitchCount = 0;
                        _sw.Restart();
                        return true;
                    }
                }
                else if (!_sw.IsRunning || _sw.ElapsedMilliseconds >= WindowMs || myPos.Distance(OriginPos) >= OriginLeashRadius)
                {
                    OriginPos = myPos;
                    _sw.Restart();
                    SwitchCount = 1;
                }

                DestB = DestA;
                DestA = dest;
                return false;
            }
        }

        private readonly OscillationTracker _landmarkOscTracker = new OscillationTracker();
        private readonly OscillationTracker _waypointOscTracker = new OscillationTracker();
        private Vector2i _exploreAnchorPos = Vector2i.Zero;
        private uint _exploreAnchorHash;
        private readonly Stopwatch _exploreProgressSw = new Stopwatch();
        private readonly List<Poe2RadarLandmarkScanner.DiscoveredLandmark> _zoneLandmarks = new List<Poe2RadarLandmarkScanner.DiscoveredLandmark>();
        private readonly HashSet<Vector2i> _visitedQuestLandmarkPositions = new HashSet<Vector2i>();
        private uint _explorerAreaHash;
        private uint _deliriumBossRushRebuiltHash;
        private bool _explorerAreaIsTown;
        private string _lastQuestTargetAreaId;
        private Vector2i _zoneEntryOrigin;
        private int _currentWaypointIndex;
        private readonly List<Vector2i> _farmInitialTargets = new List<Vector2i>();
        private uint _farmGridAreaHash;
        private int _farmLiveMonstersSeenInZone;
        private bool _farmSawPositiveMonstersRemaining;
        private readonly Stopwatch _farmZoneSw = Stopwatch.StartNew();
        private readonly Dictionary<uint, (List<Vector2i> Visited, List<Vector2i> FarmTargets, long LastUsedTicks)> _zoneMemoryCache = new Dictionary<uint, (List<Vector2i>, List<Vector2i>, long)>();
        private const int MaxZoneMemoryCache = 16;
        private Layer0ExplorationGrid _layer0Grid;
        private uint _layer0AreaHash;
        private readonly List<Vector2i> _blacklistedBfsCells = new List<Vector2i>();
        private uint _blacklistedBfsAreaHash;
        private bool _wasDeadLastTick;
        private bool _justRespawnedInZone;
        private Vector2i _lastTimeoutPos = Vector2i.Zero;
        private Vector2i _backtrackTarget = Vector2i.Zero;
        private int _consecutiveWaypointTimeouts;
        private readonly List<(Vector2i Dir, long ExpireMs)> _blockedExploreDirs = new List<(Vector2i, long)>();
        private readonly List<(Vector2i Pos, long ExpireMs)> _stuckPocketZones = new List<(Vector2i, long)>();
        private readonly Stopwatch _exploreEpochSw = Stopwatch.StartNew();
        private long _localEncounterIdleStartMs;
        private readonly Stopwatch _waypointSw = new Stopwatch();
        private readonly Stopwatch _sleepingScanSw = Stopwatch.StartNew();
        private readonly Stopwatch _wrongZonePortalSw = new Stopwatch();
        private static ZoneExplorerTask _activeInstance;
        private bool _frontierExhaustedForCurrentArea;
        private readonly Stopwatch _frontierZeroHoldSw = new Stopwatch();
        private readonly Stopwatch _gridExhaustedCooldownSw = new Stopwatch();
        private Vector2i _gridExhaustedPos = Vector2i.Zero;
        private Vector2i _activeMinimapPoiPos = Vector2i.Zero;
        private float _activeMinimapPoiBestDist = float.MaxValue;
        private readonly Stopwatch _activeMinimapPoiSw = new Stopwatch();
        private readonly Dictionary<string, int> _minimapPoiDiscoveryOrder = new Dictionary<string, int>();
        private int _minimapPoiDiscoverySeq;

        private int GetOrAssignMinimapPoiOrder(uint areaHash, string iconName, Vector2i pos)
        {
            string key = string.Concat(areaHash, "|", iconName ?? string.Empty, "|", (pos.X / 12), ",", (pos.Y / 12));
            if (!_minimapPoiDiscoveryOrder.TryGetValue(key, out int order))
            {
                order = ++_minimapPoiDiscoverySeq;
                if (_minimapPoiDiscoveryOrder.Count > 256)
                    _minimapPoiDiscoveryOrder.Clear();
                _minimapPoiDiscoveryOrder[key] = order;
            }
            return order;
        }
        private static readonly HashSet<uint> _completedSubAreaParentMapHashes = new HashSet<uint>();
        private static readonly HashSet<uint> _openedFinalAbyssTroveHashes = new HashSet<uint>();
        private static uint _lastParentMapHashForSubArea;

        public static bool HasCompletedSubAreaForMap(uint mapAreaHash) =>
            mapAreaHash != 0 &&
            (_completedSubAreaParentMapHashes.Contains(mapAreaHash) ||
             (MapSessionStateStore.TryGet(mapAreaHash, out var st) && st.CompletedSubArea));

        public static void MarkSubAreaCompletedForMap(uint mapAreaHash)
        {
            if (mapAreaHash != 0)
            {
                _completedSubAreaParentMapHashes.Add(mapAreaHash);
                MapSessionStateStore.RecordSubAreaCompleted(mapAreaHash);
            }
        }

        public static bool IsFrontierExhaustedForCurrentArea => _activeInstance?._frontierExhaustedForCurrentArea ?? false;

        public static void NotifyExternalTaskActive()
        {
            var inst = _activeInstance;
            if (inst == null)
                return;
            inst._exploreProgressSw.Restart();
            inst._waypointSw.Restart();
            inst._forwardLandmarkTickGapSw.Restart();
        }

        public static bool TryGetActiveForwardSegment(out Vector2i segStart, out Vector2i segEnd)
        {
            segStart = Vector2i.Zero;
            segEnd = Vector2i.Zero;
            var inst = _activeInstance;
            if (inst == null || !LokiPoe.IsInGame || LokiPoe.Me == null)
                return false;

            segStart = LokiPoe.MyPosition;
            if (inst._activeForwardLandmarkPos != Vector2i.Zero)
            {
                segEnd = inst._activeForwardLandmarkPos;
                return true;
            }
            if (inst._currentWaypointIndex >= 0 && inst._currentWaypointIndex < inst._waypoints.Count)
            {
                segEnd = inst._waypoints[inst._currentWaypointIndex];
                return segEnd != Vector2i.Zero;
            }
            return false;
        }

        public static bool HasExhaustedCurrentZoneExploration(uint areaHash)
        {
            var inst = _activeInstance;
            return inst != null &&
                   areaHash != 0 &&
                   inst._explorerAreaHash == areaHash &&
                   inst._frontierExhaustedForCurrentArea &&
                   inst._waypoints.Count == 0;
        }

        public static void OnPlayerRespawnedAtCheckpoint(Vector2i deathPos)
        {
            var inst = _activeInstance;
            if (inst == null) return;
            inst._visitedQuestLandmarkPositions.Clear();
            inst._blacklistedForwardLandmarks.Clear();
            inst._unreachablePositions.Clear();
            inst._blacklistedBfsCells.Clear();
            if (deathPos != Vector2i.Zero)
                inst._visitedPositions.RemoveAll(p => p.Distance(deathPos) <= 260f);
            inst._waypoints.Clear();
            inst._currentWaypointIndex = 0;
            if (deathPos != Vector2i.Zero)
                inst._waypoints.Add(deathPos);
            Log.InfoFormat("[ZoneExplorerTask] Respawned at checkpoint; cleared visited quest landmarks/arena breadcrumbs and queued direct return to {0}.", deathPos);
        }

        /// <summary>
        /// Returns a thread-safe copy of visited positions, frontier waypoints, and the active waypoint for radar rendering.
        /// Must be called from the bot tick thread.
        /// </summary>
        public static (List<Vector2i> Visited, List<Vector2i> Frontier, Vector2i? ActiveWaypoint) GetRadarExplorerSnapshot()
        {
            var inst = _activeInstance;
            if (inst == null)
                return (new List<Vector2i>(), new List<Vector2i>(), null);

            var visited = new List<Vector2i>(inst._visitedPositions);
            var frontier = new List<Vector2i>(inst._waypoints);
            Vector2i? active = (inst._currentWaypointIndex >= 0 && inst._currentWaypointIndex < inst._waypoints.Count)
                ? inst._waypoints[inst._currentWaypointIndex]
                : (Vector2i?)null;
            return (visited, frontier, active);
        }
        private static bool _checkPointNativeUnavailableLoggedOnce;
        private Vector2i _lastObservedExplorerPos = Vector2i.Zero;
        private Vector2i _activeSweepDir = Vector2i.Zero;
        private string _lastCemeteryStageKey = string.Empty;
        private static readonly Dictionary<uint, List<Vector2i>> _knownCheckpointsByArea = new Dictionary<uint, List<Vector2i>>();
        private static readonly List<CheckpointNoWarpRecord> _noWarpCheckpointCooldowns = new List<CheckpointNoWarpRecord>();
        private static readonly Stopwatch _checkpointWarpCooldownSw = new Stopwatch();
        private static readonly Stopwatch _checkpointApproachSw = new Stopwatch();
        private static int _checkpointApproachId;
        private static int _checkpointOpenFailCount;
        private static readonly Stopwatch _checkpointSessionSw = Stopwatch.StartNew();
        private readonly Stopwatch _wispEscortLogSw = new Stopwatch();

        public sealed class CheckpointNoWarpRecord
        {
            public uint AreaHash { get; set; }
            public int CheckpointId { get; set; }
            public Vector2i CheckpointPos { get; set; }
            public Vector2i TargetPos { get; set; }
            public Vector2i PlayerPosAtClose { get; set; }
            public long TimestampMs { get; set; }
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

        private static string GetBreadcrumbCachePath()
        {
            string dir = System.IO.Path.GetDirectoryName(typeof(ZoneExplorerTask).Assembly.Location) ?? ".";
            return System.IO.Path.Combine(dir, "VisitedBreadcrumbsCache.json");
        }

        private static long PackSector(int gx, int gy) => ((long)gx << 32) | (uint)gy;

        private static long PackSectorForPos(Vector2i pos)
        {
            int gx = (int)Math.Floor(pos.X / 135.0);
            int gy = (int)Math.Floor(pos.Y / 135.0);
            return PackSector(gx, gy);
        }

        private void StampClearedSector(Vector2i pos)
        {
            if (pos == Vector2i.Zero) return;
            int gx = (int)Math.Floor(pos.X / 135.0);
            int gy = (int)Math.Floor(pos.Y / 135.0);
            _clearedSectors.Add(PackSector(gx, gy));
            _layer0Grid?.MarkExploredRadius(pos.X, pos.Y, 52);
            for (int dx = -1; dx <= 1; dx++)
            {
                for (int dy = -1; dy <= 1; dy++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int cx = (gx + dx) * 135 + 67;
                    int cy = (gy + dy) * 135 + 67;
                    if (pos.Distance(new Vector2i(cx, cy)) <= 112f)
                        _clearedSectors.Add(PackSector(gx + dx, gy + dy));
                }
            }
        }

        private void EnsureLayer0GridInitialized(uint areaHash)
        {
            if (areaHash == 0 || (_layer0AreaHash == areaHash && _layer0Grid != null))
                return;

            try
            {
                int tileCols = LokiPoe.TerrainData.Cols;
                int tileRows = LokiPoe.TerrainData.Rows;
                int bytesPerRow = LokiPoe.TerrainData.BytesPerRow;
                byte[] rawLayer0 = LokiPoe.TerrainData.Layer0;
                var grid = Layer0ExplorationGrid.FromRawLayer0(rawLayer0, tileCols, tileRows, bytesPerRow, Poe2RadarLandmarkScanner.TileGridCells);
                if (grid != null)
                {
                    _layer0Grid = grid;
                    _layer0AreaHash = areaHash;
                    if (MapSessionStateStore.TryGet(areaHash, out var saved) &&
                        saved.Layer0Cols == grid.Cols &&
                        saved.Layer0Rows == grid.Rows &&
                        !string.IsNullOrEmpty(saved.ExploredLayer0MaskB64))
                    {
                        try
                        {
                            byte[] mask = Convert.FromBase64String(saved.ExploredLayer0MaskB64);
                            grid.ImportExploredMask(mask);
                        }
                        catch { }
                    }
                    foreach (var vp in _visitedPositions)
                        grid.MarkExploredRadius(vp.X, vp.Y, 52);
                }
            }
            catch { }
        }

        private void SaveBreadcrumbsToDisk(bool force = false)
        {
            if (_explorerAreaHash == 0)
                return;
            if (_visitedPositions.Count < 4 &&
                _visitedQuestLandmarkPositions.Count == 0 &&
                _visitedTransitions.Count == 0 &&
                _blacklistedForwardLandmarks.Count == 0 &&
                _unreachablePositions.Count == 0)
                return;

            MapSessionStateStore.SaveBreadcrumbs(
                _explorerAreaHash,
                _visitedPositions,
                _visitedQuestLandmarkPositions,
                _unreachablePositions,
                force,
                _visitedTransitions,
                _blacklistedForwardLandmarks.Keys);

            if (_layer0Grid != null && _layer0AreaHash == _explorerAreaHash)
            {
                MapSessionStateStore.SaveLayer0ExploredMask(
                    _explorerAreaHash,
                    _layer0Grid.Cols,
                    _layer0Grid.Rows,
                    _layer0Grid.ExportExploredMask(),
                    force);
            }
        }

        private bool TryLoadBreadcrumbsFromDisk(uint areaHash)
        {
            if (areaHash == 0) return false;
            try
            {
                if (!MapSessionStateStore.TryGet(areaHash, out var entry))
                    return false;

                if (entry.CompletedSubArea)
                    _completedSubAreaParentMapHashes.Add(areaHash);

                if (entry.Visited != null && entry.Visited.Count > 0)
                {
                    foreach (var pt in entry.Visited)
                    {
                        if (pt != null && pt.Length >= 2)
                        {
                            var v = new Vector2i(pt[0], pt[1]);
                            _visitedPositions.Add(v);
                            StampClearedSector(v);
                        }
                    }
                }

                if (entry.Landmarks != null)
                {
                    foreach (var lp in entry.Landmarks)
                    {
                        if (lp != null && lp.Length >= 2)
                            _visitedQuestLandmarkPositions.Add(new Vector2i(lp[0], lp[1]));
                    }
                }

                if (entry.Unreachable != null)
                {
                    foreach (var up in entry.Unreachable)
                    {
                        if (up != null && up.Length >= 2)
                            _unreachablePositions.Add(new Vector2i(up[0], up[1]));
                    }
                }

                if (entry.VisitedTransitionIds != null)
                {
                    foreach (int tid in entry.VisitedTransitionIds)
                    {
                        if (tid != 0)
                            _visitedTransitions.Add(tid);
                    }
                }

                if (entry.BlacklistedForwardLandmarks != null)
                {
                    long expMs = _exploreEpochSw.ElapsedMilliseconds + 180000L;
                    foreach (var bp in entry.BlacklistedForwardLandmarks)
                    {
                        if (bp != null && bp.Length >= 2)
                            _blacklistedForwardLandmarks[new Vector2i(bp[0], bp[1])] = expMs;
                    }
                }

                return _visitedPositions.Count > 0;
            }
            catch { }
            return false;
        }

        private static void SetBossBeelineActive(bool active)
        {
            try
            {
                AppDomain.CurrentDomain.SetData("ForbiddenRites_BossBeelineActive", active);
            }
            catch { }
        }

        public void Start()
        {
            SetBossBeelineActive(false);
            _activeInstance = this;
            _waypoints.Clear();
            _visitedPositions.Clear();
            _archivedSubzoneVisitedPositions.Clear();
            _clearedSectors.Clear();
            _unreachablePositions.Clear();
            _blacklistedBfsCells.Clear();
            _blacklistedBfsAreaHash = 0;
            _visitedTransitions.Clear();
            _doorAutoAttempts.Clear();
            _blacklistedDoorAutoIds.Clear();
            _activeDoorAutoId = 0;
            _activeDoorAutoSw.Reset();
            _transitionAttempts.Clear();
            _inZoneArrivalOrigins.Clear();
            _blacklistedForwardLandmarks.Clear();
            _forwardLandmarkUnreachableTicks.Clear();
            _forwardLandmarkMoveFailTicks.Clear();
            _landmarkOscTracker.Reset();
            _waypointOscTracker.Reset();
            _activeForwardLandmarkPos = Vector2i.Zero;
            _forwardLandmarkBestDist = float.MaxValue;
            _forwardLandmarkSw.Reset();
            _zoneLandmarks.Clear();
            _explorerAreaHash = 0;
            _deliriumBossRushRebuiltHash = 0;
            _lastQuestTargetAreaId = null;
            _lastObservedExplorerPos = Vector2i.Zero;
            _activeSweepDir = Vector2i.Zero;
            _lastCemeteryStageKey = string.Empty;
            _wasDeadLastTick = false;
            _justRespawnedInZone = false;
            _lastTimeoutPos = Vector2i.Zero;
            _backtrackTarget = Vector2i.Zero;
            _consecutiveWaypointTimeouts = 0;
            _checkpointApproachId = 0;
            _checkpointOpenFailCount = 0;
            _blockedExploreDirs.Clear();
            _stuckPocketZones.Clear();
        }

        public void Tick()
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null)
            {
                SetBossBeelineActive(false);
                return;
            }
            if (LokiPoe.CurrentWorldArea == null || LokiPoe.CurrentWorldArea.IsTown || LokiPoe.CurrentWorldArea.IsHideoutArea)
            {
                SetBossBeelineActive(false);
                return;
            }

            if (LokiPoe.Me.IsDead)
            {
                _wasDeadLastTick = true;
                return;
            }

            if (_wasDeadLastTick)
            {
                _wasDeadLastTick = false;
                _justRespawnedInZone = true;
                var bossLandmarks = _zoneLandmarks
                    .Where(l => l.Category == Poe2RadarLandmarkScanner.LandmarkCategory.QuestOrBossBonus)
                    .ToList();
                if (bossLandmarks.Count > 0)
                {
                    _visitedPositions.RemoveAll(p => bossLandmarks.Any(lm => p.Distance(lm.WalkablePosition) <= 80));
                    _waypoints.Clear();
                    _currentWaypointIndex = 0;
                    Log.InfoFormat("[ZoneExplorerTask] Respawned in zone â€” re-queuing {0} Quest/Boss landmark(s) for re-engagement.", bossLandmarks.Count);
                }
            }

            Vector2i myPos = LokiPoe.MyPosition;
            if (_visitedPositions.Count == 0 || _visitedPositions.All(p => p.Distance(myPos) >= 24))
            {
                _visitedPositions.Add(myPos);
                StampClearedSector(myPos);
                SaveBreadcrumbsToDisk(force: false);
            }
        }

        public void Stop()
        {
            SetBossBeelineActive(false);
            SaveBreadcrumbsToDisk(force: true);
        }
        public MessageResult Message(Message message) => MessageResult.Unprocessed;
        public async Task<LogicResult> Logic(Logic logic) => LogicResult.Unprovided;

        private static async Task OpenAndEnterTownPortalAsync(ILog log)
        {
            uint startHash = LokiPoe.IsInGame ? LokiPoe.LocalData.AreaHash : 0;
            var myPortal = LokiPoe.ObjectManager.TownPortal(LokiPoe.Me.Name);
            NetworkObject portal = LokiPoe.ObjectManager.Portals.FirstOrDefault(p => p != null && p.IsValid && p.Distance < 25f && p.IsTargetable && ExilePather.Raycast(LokiPoe.MyPosition, p.Position, out _)) ??
                                   (myPortal != null && myPortal.IsValid && myPortal.Distance < 25f && myPortal.IsTargetable && ExilePather.Raycast(LokiPoe.MyPosition, myPortal.Position, out _) ? myPortal : null) ??
                                   LokiPoe.ObjectManager.Objects.FirstOrDefault(o =>
                                       o != null && o.IsValid && o.IsTargetable && o.Distance < 25f &&
                                       ExilePather.Raycast(LokiPoe.MyPosition, o.Position, out _) &&
                                       ((o.Name ?? string.Empty).Contains("Portal", StringComparison.OrdinalIgnoreCase) ||
                                        (o.Metadata ?? string.Empty).Contains("TownPortal", StringComparison.OrdinalIgnoreCase) ||
                                        (o.Metadata ?? string.Empty).Contains("MultiplexPortal", StringComparison.OrdinalIgnoreCase)));

            if (portal == null)
            {
                LokiPoe.ProcessHookManager.ClearAllKeyStates();
                await Coroutines.FinishCurrentAction(true);
                await Coroutine.Sleep(150);
                LokiPoe.InGameState.OpenPortal();
                for (int wait = 0; wait < 22; wait++)
                {
                    await Coroutine.Sleep(200);
                    portal = LokiPoe.ObjectManager.Portals.FirstOrDefault(p => p != null && p.IsValid && p.Distance < 45f && p.IsTargetable) ??
                             LokiPoe.ObjectManager.TownPortal(LokiPoe.Me.Name) ??
                             LokiPoe.ObjectManager.Objects.FirstOrDefault(o =>
                                 o != null && o.IsValid && o.IsTargetable && o.Distance < 45f &&
                                 ((o.Name ?? string.Empty).Contains("Portal", StringComparison.OrdinalIgnoreCase) ||
                                  (o.Metadata ?? string.Empty).Contains("TownPortal", StringComparison.OrdinalIgnoreCase) ||
                                  (o.Metadata ?? string.Empty).Contains("MultiplexPortal", StringComparison.OrdinalIgnoreCase)));
                    if (portal != null)
                        break;
                }
            }

            if (portal != null)
            {
                LokiPoe.ProcessHookManager.ClearAllKeyStates();
                await Coroutines.FinishCurrentAction(true);

                Vector2i moveDest = ExilePather.IsWalkable(portal.Position)
                    ? portal.Position
                    : ExilePather.FastWalkablePositionFor(portal.Position, 20, true);
                if (moveDest == Vector2i.Zero) moveDest = portal.Position;

                for (int step = 0; step < 20 && portal.IsValid && portal.Distance > 14f; step++)
                {
                    PlayerMoverManager.Current?.MoveTowards(moveDest);
                    await Coroutine.Sleep(100);
                }

                LokiPoe.ProcessHookManager.ClearAllKeyStates();
                await Coroutines.FinishCurrentAction(true);

                for (int click = 0; click < 3 && portal.IsValid && LokiPoe.IsInGame && LokiPoe.LocalData.AreaHash == startHash; click++)
                {
                    log?.InfoFormat("[ZoneExplorerTask] Entering portal '{0}' at {1} (dist={2:F1}, attempt {3}/3)...",
                        portal.Name, portal.Position, portal.Distance, click + 1);
                    bool interacted = await Coroutines.InteractWith(portal, false);
                    log?.InfoFormat("[ZoneExplorerTask] Portal InteractWith => {0} (AreaHash=0x{1:X}).",
                        interacted, LokiPoe.LocalData.AreaHash);
                    await Coroutine.Sleep(800);
                    if (LokiPoe.InGameState.GlobalWarningDialog.IsOpened)
                    {
                        LokiPoe.InGameState.GlobalWarningDialog.ConfirmDialog(true);
                        await Coroutine.Sleep(400);
                    }
                    if (!interacted && click == 1 && LokiPoe.IsInGame && LokiPoe.LocalData.AreaHash == startHash)
                    {
                        log?.Warn("[ZoneExplorerTask] Portal interact failed (blocked/unhighlighted) — re-casting OpenPortal() at current position.");
                        LokiPoe.ProcessHookManager.ClearAllKeyStates();
                        await Coroutines.FinishCurrentAction(true);
                        LokiPoe.InGameState.OpenPortal();
                        await Coroutine.Sleep(2600);
                        break;
                    }
                }
            }
            else
            {
                log?.Warn("[ZoneExplorerTask] Opened portal but could not locate Town Portal entity within 4.4s.");
            }
        }

        private Vector2i GetBestCheckpointDestination(Vector2i myPos)
        {
            // During Delirium Mirror Sprint or when a Unique Map Boss is visible, fast-travel ONLY toward the Boss/BossArena,
            // never backward to a stale grid waypoint (which can teleport out of the fog or away from the boss!).
            bool deliriumSprint = LokiPoe.CurrentWorldArea?.IsMap == true && AtlasProgressionService.IsBossRushSprintActive();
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
        private static uint _lastUniqueBossAreaHash;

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

                if (_lastAliveUniqueBossSw.IsRunning && _lastAliveUniqueBossSw.ElapsedMilliseconds < 3500)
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

            if (!string.IsNullOrEmpty(targetWpAreaId) &&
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
                        var st = await Poe2CampaignSpeedrunRouter.FastTravelViaTownWaypointWithStatusAsync(targetWpAreaId);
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

        private bool IsUnreachablePosition(Vector2i pt, int radius = 48)
        {
            for (int i = 0; i < _unreachablePositions.Count; i++)
            {
                if (_unreachablePositions[i].Distance(pt) <= radius)
                    return true;
            }
            return false;
        }

        private void RecordUnreachablePosition(Vector2i pt)
        {
            if (pt == Vector2i.Zero) return;
            if (!IsUnreachablePosition(pt, 24))
            {
                if (_unreachablePositions.Count >= 96)
                    _unreachablePositions.RemoveAt(0);
                _unreachablePositions.Add(pt);
            }
        }

        private bool IsBfsCellBlacklisted(uint areaHash, int x, int y, int radius = 24)
        {
            if (areaHash == 0 || _blacklistedBfsAreaHash != areaHash || _blacklistedBfsCells.Count == 0)
                return false;
            var pt = new Vector2i(x, y);
            for (int i = 0; i < _blacklistedBfsCells.Count; i++)
            {
                if (_blacklistedBfsCells[i].Distance(pt) <= radius)
                    return true;
            }
            return false;
        }

        private void RecordBlacklistedBfsCell(uint areaHash, Vector2i cell)
        {
            if (areaHash == 0 || cell == Vector2i.Zero)
                return;
            if (_blacklistedBfsAreaHash != areaHash)
            {
                _blacklistedBfsCells.Clear();
                _blacklistedBfsAreaHash = areaHash;
            }
            for (int i = 0; i < _blacklistedBfsCells.Count; i++)
            {
                if (_blacklistedBfsCells[i].Distance(cell) <= 16f)
                    return;
            }
            if (_blacklistedBfsCells.Count >= 128)
                _blacklistedBfsCells.RemoveAt(0);
            _blacklistedBfsCells.Add(cell);
        }

        public static bool TryPickPathableBfsCell(
            Layer0ExplorationGrid grid,
            Vector2i origin,
            ICollection<Vector2i> blacklistedCells,
            Func<Vector2i, Vector2i> snapWalkable,
            Func<Vector2i, bool> isPathable,
            out Vector2i chosenWalkable,
            int minDistanceFromStart = 25,
            int maxAttempts = 12,
            int blockRadius = 24)
        {
            chosenWalkable = Vector2i.Zero;
            if (grid == null || blacklistedCells == null || maxAttempts <= 0)
                return false;

            static bool IsBlocked(ICollection<Vector2i> blocked, int x, int y, int rad)
            {
                var pt = new Vector2i(x, y);
                foreach (var b in blocked)
                {
                    if (b.Distance(pt) <= rad)
                        return true;
                }
                return false;
            }

            for (int attempt = 0; attempt < maxAttempts; attempt++)
            {
                if (!grid.FindNearestUnexploredCellBfs(
                    origin.X,
                    origin.Y,
                    out Vector2i bfsCell,
                    (x, y) => IsBlocked(blacklistedCells, x, y, blockRadius),
                    minDistanceFromStart))
                {
                    return false;
                }

                Vector2i walkable = snapWalkable != null ? snapWalkable(bfsCell) : bfsCell;
                if (walkable != Vector2i.Zero &&
                    !IsBlocked(blacklistedCells, walkable.X, walkable.Y, blockRadius) &&
                    (isPathable == null || isPathable(walkable)))
                {
                    chosenWalkable = walkable;
                    return true;
                }

                if (bfsCell != Vector2i.Zero)
                    blacklistedCells.Add(bfsCell);
                if (walkable != Vector2i.Zero && walkable != bfsCell && (isPathable == null || !isPathable(walkable)))
                    blacklistedCells.Add(walkable);
            }

            return false;
        }

        public static bool TryParseGlobalOrDestinationStallPayload(
            string payload,
            uint currentAreaHash,
            out Vector2i stallPos,
            out Vector2i stallDest,
            out int stallCount)
        {
            stallPos = Vector2i.Zero;
            stallDest = Vector2i.Zero;
            stallCount = 0;
            if (string.IsNullOrWhiteSpace(payload))
                return false;

            var parts = payload.Split('|');
            if (parts.Length < 3 ||
                !uint.TryParse(parts[0], out uint stallHash) ||
                stallHash != currentAreaHash)
            {
                return false;
            }

            var p1 = parts[1].Split(',');
            var p2 = parts[2].Split(',');
            if (p1.Length != 2 || p2.Length != 2 ||
                !int.TryParse(p1[0], out int x1) || !int.TryParse(p1[1], out int y1) ||
                !int.TryParse(p2[0], out int x2) || !int.TryParse(p2[1], out int y2))
            {
                return false;
            }

            stallCount = 1;
            if (parts.Length >= 4 && int.TryParse(parts[3], out int parsedCount) && parsedCount > 0)
                stallCount = parsedCount;

            stallPos = new Vector2i(x1, y1);
            stallDest = new Vector2i(x2, y2);
            return true;
        }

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
                            foreach (var cp in cps.Where(c => c != null && !c.IsCurrent).OrderBy(c => c.Position.Distance(targetPos)))
                            {
                                float savedDist = myPos.Distance(targetPos) - cp.Position.Distance(targetPos);
                                if (savedDist < 200f)
                                    break;

                                var res = LokiPoe.InGameState.CheckPointUi.TakeCheckpoint(cp.Id);
                                if (res == LokiPoe.InGameState.CheckPointUi.TakeCheckpointResult.None)
                                {
                                    Log.InfoFormat("[CheckPointUi] Fast-traveling via Checkpoint {0} -> {1} (saves {2:F0}f toward {3})!",
                                        cp.Id, cp.Position, savedDist, targetPos);
                                    _checkpointWarpCooldownSw.Restart();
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

            if (!knownCps.Any(cp => directDist - cp.Distance(targetPos) >= 240f))
                return false;

            const float maxNearbyCpSearch = 140f;
            long nowMs = _checkpointSessionSw.ElapsedMilliseconds;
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
                   label.Contains("Boss", StringComparison.OrdinalIgnoreCase);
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

        private void SaveToZoneMemoryCache(uint areaHash)
        {
            if (areaHash == 0 || _visitedPositions.Count <= 3)
                return;
            if (_zoneMemoryCache.Count >= MaxZoneMemoryCache && !_zoneMemoryCache.ContainsKey(areaHash))
            {
                uint oldestKey = 0;
                long oldestTicks = long.MaxValue;
                foreach (var kv in _zoneMemoryCache)
                {
                    if (kv.Value.LastUsedTicks < oldestTicks)
                    {
                        oldestTicks = kv.Value.LastUsedTicks;
                        oldestKey = kv.Key;
                    }
                }
                if (oldestKey != 0)
                    _zoneMemoryCache.Remove(oldestKey);
            }
            _zoneMemoryCache[areaHash] = (new List<Vector2i>(_visitedPositions), new List<Vector2i>(_farmInitialTargets), DateTime.UtcNow.Ticks);
        }

        public async Task<bool> Run()
        {
            if (!BotManager.IsRunning || !LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
            {
                if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead)
                    SetBossBeelineActive(false);
                return false;
            }

            try
            {
                return await RunInternalAsync();
            }
            catch (Exception ex) when (!BotManager.IsRunning || !LokiPoe.IsInGame || !LokiPoe.ProcessHookManager.IsEnabled ||
                                       (ex.Message != null && ex.Message.Contains("SoftMagic", StringComparison.OrdinalIgnoreCase)))
            {
                Log.DebugFormat("[ZoneExplorerTask] Suppressing shutdown/auth exception: {0}", ex.Message);
                return false;
            }
        }

        private async Task<bool> RunInternalAsync()
        {
            if (!BotManager.IsRunning || !LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
            {
                if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead)
                    SetBossBeelineActive(false);
                return false;
            }

            // Yield to NpcDialogTask if RewardUi is open, or if NpcDialogUi is open on a non-vendor quest dialog
            if (LokiPoe.InGameState.RewardUi.IsOpened)
                return false;
            if (LokiPoe.InGameState.NpcDialogUi.IsOpened &&
                (LokiPoe.InGameState.NpcDialogUi.DialogDepth != 1 ||
                 !(LokiPoe.InGameState.NpcDialogUi.Title ?? string.Empty).Contains("Renly", StringComparison.OrdinalIgnoreCase)))
                return false;

            uint currentHash = LokiPoe.LocalData.AreaHash;

            if (!ForbiddenRitesSettings.Instance.AutoExploreZone)
                return false;

            if (LokiPoe.CurrentWorldArea == null || LokiPoe.CurrentWorldArea.IsTown || LokiPoe.CurrentWorldArea.IsHideoutArea)
            {
                SetBossBeelineActive(false);
                if (_explorerAreaHash != 0)
                {
                    SaveToZoneMemoryCache(_explorerAreaHash);
                    _explorerAreaHash = 0;
                }
                return false;
            }

            // Never explore or take exits in non-map campaign zones when Endgame is unlocked (EndgameMapTask portals to Refuge),
            // EXCEPT inside Endgame League Sub-Areas (Abyssal Depths, Logbooks, Citadels).
            if (AtlasProgressionService.IsEndgameUnlocked() &&
                !LokiPoe.CurrentWorldArea.IsMap &&
                !AtlasProgressionService.IsEndgameLeagueSubArea(LokiPoe.CurrentWorldArea) &&
                !string.Equals(LokiPoe.CurrentWorldArea.Id, "IncursionTemple", StringComparison.OrdinalIgnoreCase) &&
                !TrialOfChaosTask.IsActivelySeekingTempleOfChaos() &&
                !SekhemasTrialTask.IsActivelySeekingSekhemas() &&
                !string.Equals(LokiPoe.CurrentWorldArea.Id, "G3_10", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(LokiPoe.CurrentWorldArea.Id, "G2_13", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            SyncWaterwayObstacles(currentHash);

            // Farm Fallback Mode: if we are in a non-town zone that is NOT our farm target (e.g. Ogham Manor after 5 deaths),
            // portal to Town so TownQuestTask can fast-travel to FarmTargetAreaId with a fresh instance!
            string dedicatedFarmTarget = !string.IsNullOrEmpty(FarmFallbackCoordinator.FarmTargetAreaId)
                ? FarmFallbackCoordinator.FarmTargetAreaId
                : ForbiddenRitesSettings.Instance.DedicatedFarmAreaId;
            if (ForbiddenRitesSettings.Instance.EnableDedicatedFarm &&
                string.Equals(dedicatedFarmTarget, "G2_9_2", StringComparison.OrdinalIgnoreCase) &&
                (LokiPoe.Me?.Level ?? 0) >= 50)
            {
                dedicatedFarmTarget = "G4_8b";
            }
            if ((FarmFallbackCoordinator.IsFarmModeActive || ForbiddenRitesSettings.Instance.EnableDedicatedFarm) &&
                !string.IsNullOrEmpty(dedicatedFarmTarget) &&
                !string.Equals(LokiPoe.CurrentWorldArea.Id, dedicatedFarmTarget, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(LokiPoe.CurrentWorldArea.Id, "G4_10", StringComparison.OrdinalIgnoreCase) &&
                !(LokiPoe.CurrentWorldArea.Id ?? string.Empty).StartsWith("Conquerors_", StringComparison.OrdinalIgnoreCase) &&
                (!_wrongZonePortalSw.IsRunning || _wrongZonePortalSw.ElapsedMilliseconds >= 15000))
            {
                if (LokiPoe.InGameState.CanOpenTownPortal)
                {
                    bool hostileClose = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                        .Any(m => m != null && m.IsValid && !m.IsDead && m.IsHostile && m.IsTargetable && m.Distance <= 35f && !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m));
                    if (!hostileClose)
                    {
                        _wrongZonePortalSw.Restart();
                        Log.InfoFormat("[ZoneExplorerTask] Farm Mode active: portaling from '{0}' to Town to farm '{1}'.",
                            LokiPoe.CurrentWorldArea.Id, dedicatedFarmTarget);
                        await OpenAndEnterTownPortalAsync(Log);
                        return true;
                    }
                }
                else
                {
                    var wp = LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                        .FirstOrDefault(o => o != null && o.IsValid && o.IsTargetable && o.Distance <= 250f &&
                                             (o.Metadata ?? string.Empty).Contains("Waypoint", StringComparison.OrdinalIgnoreCase));
                    if (wp != null)
                    {
                        _wrongZonePortalSw.Restart();
                        Log.InfoFormat("[ZoneExplorerTask] Farm Mode active in no-portal zone '{0}': fast-traveling via Waypoint to '{1}'.",
                            LokiPoe.CurrentWorldArea.Id, dedicatedFarmTarget);
                        await Poe2CampaignSpeedrunRouter.FastTravelViaTownWaypointWithStatusAsync(dedicatedFarmTarget, newInstance: true);
                        return true;
                    }
                }
            }

            // If we spawned/logged into or completed a dead-end/earlier campaign zone when our quest target
            // already has an unlocked Waypoint, exit immediately via local Waypoint (<= 120f) else instant Town Portal!
            bool inEndgameLeagueSubArea = AtlasProgressionService.IsEndgameLeagueSubArea(LokiPoe.CurrentWorldArea) ||
                                        string.Equals(LokiPoe.CurrentWorldArea?.Id, "IncursionTemple", StringComparison.OrdinalIgnoreCase);
            bool inEndgameMapZone = LokiPoe.CurrentWorldArea?.IsMap == true || inEndgameLeagueSubArea;
            bool inSekhemasHub = !inEndgameMapZone && string.Equals(LokiPoe.CurrentWorldArea.Id, "G2_13", StringComparison.OrdinalIgnoreCase);
            var prePortalTarget = inEndgameMapZone ? null : Poe2CampaignSpeedrunRouter.GetCurrentSpeedrunTarget();
            if (!inEndgameMapZone &&
                !FarmFallbackCoordinator.IsFarmModeActive &&
                !IsEntryZoneBeforeTownUnlock(LokiPoe.CurrentWorldArea.Id, prePortalTarget) &&
                (!_wrongZonePortalSw.IsRunning || _wrongZonePortalSw.ElapsedMilliseconds >= 10000) &&
                (LokiPoe.InGameState.CanOpenTownPortal || inSekhemasHub) &&
                Poe2CampaignSpeedrunRouter.ShouldPortalToTownForWaypointSkip(
                    LokiPoe.CurrentWorldArea.Id, out var speedrunTarget, out var bestWpId))
            {
                bool activeUniqueBossNear = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                    .Any(m => m != null && m.IsValid && !m.IsDead && m.IsHostile && !m.IsHidden && !m.CannotDie &&
                              m.Rarity == Rarity.Unique && m.Distance <= 85f);
                if (!activeUniqueBossNear)
                {
                    if (!LokiPoe.InGameState.CanOpenTownPortal && !string.IsNullOrEmpty(bestWpId))
                    {
                        _wrongZonePortalSw.Restart();
                        Log.InfoFormat("[ZoneExplorerTask] In '{0}' ({1}) with no Town Portal while active target is '{2}' (WP '{3}'). Fast-traveling via Waypoint...",
                            LokiPoe.CurrentWorldArea.Name, LokiPoe.CurrentWorldArea.Id, speedrunTarget.AreaName, bestWpId);
                        await Poe2CampaignSpeedrunRouter.FastTravelViaTownWaypoint(bestWpId);
                        return true;
                    }

                    if (await TryHybridFastExitZoneAsync(bestWpId, $"{LokiPoe.CurrentWorldArea.Id} -> {speedrunTarget.AreaName}"))
                        return true;
                }
            }

            if (!_visitedRedValeThisSession && (LokiPoe.CurrentWorldArea.Name ?? string.Empty).Contains("Red Vale", StringComparison.OrdinalIgnoreCase))
                _visitedRedValeThisSession = true;

            _activeInstance = this;
            Vector2i myPos = LokiPoe.MyPosition;

            if (LokiPoe.InGameState.CheckPointUi.IsOpened)
            {
                await TryFastTravelCheckPointUiAsync();
                return true;
            }

            if (LokiPoe.InGameState.WorldUi.IsOpened)
            {
                // P0.2: Align WorldUi.IsOpened fast-travel conditions with field Waypoint opener (IsAreaBehindSpeedrunTarget OR IsTown OR ShouldPortalToTownForWaypointSkip)
                string curId = LokiPoe.CurrentWorldArea?.Id ?? string.Empty;
                var speedTarget = Poe2CampaignSpeedrunRouter.GetCurrentSpeedrunTarget();
                string skipWpId = null;
                bool skipActive = !string.IsNullOrEmpty(curId) &&
                    Poe2CampaignSpeedrunRouter.ShouldPortalToTownForWaypointSkip(curId, out _, out skipWpId);
                bool wantsTownFromField = speedTarget != null && speedTarget.IsTown &&
                    !string.Equals(speedTarget.AreaId, curId, StringComparison.OrdinalIgnoreCase);

                if (!inEndgameMapZone &&
                    !FarmFallbackCoordinator.IsFarmModeActive &&
                    !IsEntryZoneBeforeTownUnlock(curId, speedTarget) &&
                    !string.IsNullOrEmpty(curId) &&
                    speedTarget != null &&
                    (Poe2CampaignSpeedrunRouter.IsAreaBehindSpeedrunTarget(curId) || wantsTownFromField || skipActive))
                {
                    string targetWpId = !string.IsNullOrEmpty(skipWpId)
                        ? skipWpId
                        : Poe2CampaignSpeedrunRouter.GetBestUnlockedWaypointAreaId(speedTarget);
                    bool alreadyAtBestWpForTarget = !string.IsNullOrEmpty(targetWpId) &&
                        targetWpId.Equals(curId, StringComparison.OrdinalIgnoreCase);
                    if (!alreadyAtBestWpForTarget)
                    {
                        bool needsTownCaravanDrive = string.IsNullOrEmpty(targetWpId) ||
                            !Poe2CampaignSpeedrunRouter.IsUnlockedWaypointOnTargetBranch(speedTarget, targetWpId);
                        bool targetIsUnlockedTown = !string.IsNullOrEmpty(targetWpId) &&
                    targetWpId.EndsWith("_Town", StringComparison.OrdinalIgnoreCase) &&
                    LokiPoe.InstanceInfo.AvailableWaypoints?.ContainsKey(targetWpId) == true;
                if (needsTownCaravanDrive && !targetIsUnlockedTown && (LokiPoe.CurrentWorldArea?.Act ?? 1) >= 2)
                        {
                            string candidateTown = curId.StartsWith("P1", StringComparison.OrdinalIgnoreCase) ? "P1_Town"
                                : curId.StartsWith("P2", StringComparison.OrdinalIgnoreCase) ? "P2_Town"
                                : curId.StartsWith("P3", StringComparison.OrdinalIgnoreCase) ? "P3_Town"
                                : $"G{LokiPoe.CurrentWorldArea.Act}_town";
                            if (LokiPoe.InstanceInfo.AvailableWaypoints?.ContainsKey(candidateTown) == true)
                                targetWpId = candidateTown;
                        }

                        bool targetTownUnlocked = string.IsNullOrEmpty(targetWpId) ||
                            (!targetWpId.EndsWith("_town", StringComparison.OrdinalIgnoreCase) &&
                             !targetWpId.EndsWith("_Town", StringComparison.OrdinalIgnoreCase)) ||
                            (LokiPoe.InstanceInfo.AvailableWaypoints?.ContainsKey(targetWpId) == true);

                        if (targetTownUnlocked &&
                            !string.IsNullOrEmpty(targetWpId) && !targetWpId.Equals(curId, StringComparison.OrdinalIgnoreCase) &&
                            !Poe2CampaignSpeedrunRouter.IsWaypointUnreached(targetWpId))
                        {
                            Log.InfoFormat("[ZoneExplorerTask] WorldUi open in '{0}'; fast-traveling to '{1}'.", curId, targetWpId);
                            var zeWpStatus = await Poe2CampaignSpeedrunRouter.FastTravelViaTownWaypointWithStatusAsync(targetWpId);
                            if (zeWpStatus != Poe2CampaignSpeedrunRouter.WaypointTravelStatus.UnavailableOrFailed)
                                return true;
                        }
                    }
                }

                // Never get stuck in an infinite WorldUi clicking loop (and never press Escape if WorldUi already closed!)
                if (LokiPoe.InGameState.WorldUi.IsOpened)
                {
                    Log.Info("[ZoneExplorerTask] Closing WorldUi via Escape.");
                    await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.WorldUi.IsOpened, 250, 1, "ZoneExplorerTask.WorldUi");
                }
                return true;
            }

            if (LokiPoe.StateManager.IsEscapeStateActive)
            {
                await UiEscapeGuard.DismissEscapeMenuAsync(250, "ZoneExplorerTask");
                return true;
            }

            // P0.4: Require IsTargetable && !IsHidden && !IsDamageImmune when evaluating active combat hostiles around encounters
            bool speedrunExplorerRush = CombatTask.IsCampaignSpeedrunRush();
            bool allowExplorerRitualHere = !speedrunExplorerRush || CombatTask.IsFreythornQuestZone();
            bool hasNearbyHostiles = false;
            Monster activeBoss = null;
            float bestBossDist = float.MaxValue;
            foreach (var m in LokiPoe.ObjectManager.GetObjectsByType<Monster>())
            {
                try
                {
                    if (m == null || !m.IsValid || !m.IsAliveHostile || m.IsHidden || m.CannotDie || m.IsImprisoned)
                        continue;

                    float dist = m.Distance;
                    if (!hasNearbyHostiles && m.IsTargetable && dist <= 55f &&
                        !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m) && !ForbiddenRitesRoutine.IsDamageImmune(m))
                    {
                        hasNearbyHostiles = true;
                    }

                    if (m.Rarity == Rarity.Unique && !m.IsDead && m.Health > 0 && dist <= 90f &&
                        (m.IsAliveHostile || (m.IsHostile && m.Health < m.MaxHealth)) &&
                        dist < bestBossDist)
                    {
                        bestBossDist = dist;
                        activeBoss = m;
                    }
                }
                catch (System.IO.InvalidDataException) { }
            }
            bool closedBossSpikeGate = LokiPoe.ObjectManager.GetObjectsByType<TriggerableBlockage>()
                .Any(b => b != null && b.IsValid && !b.IsOpened && b.Distance <= 90f &&
                          b.Metadata != null &&
                          (b.Metadata.Contains("BossArenaSpikeGate", StringComparison.OrdinalIgnoreCase) ||
                           b.Metadata.Contains("BossForceFieldDoor", StringComparison.OrdinalIgnoreCase) ||
                           b.Metadata.Contains("WaterBlockingDoor", StringComparison.OrdinalIgnoreCase) ||
                           b.Metadata.Contains("ArenaSpiritBarrierBoss", StringComparison.OrdinalIgnoreCase)));
            var sealedBoss = closedBossSpikeGate
                ? LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                    .FirstOrDefault(boss => boss != null && boss.IsValid && !boss.IsDead && boss.Health > 0 &&
                                            boss.Rarity == Rarity.Unique && boss.Distance <= 140f &&
                                            (boss.IsHostile || boss.Health < boss.MaxHealth))
                : null;
            bool activeBossNearby = activeBoss != null || sealedBoss != null;
            bool pinnedAgainstClosedBarrier = closedBossSpikeGate && LokiPoe.ObjectManager.GetObjectsByType<TriggerableBlockage>()
                .Any(b => b != null && b.IsValid && !b.IsOpened && !b.IsTargetable && b.Distance <= 25f &&
                          b.Metadata != null &&
                          (b.Metadata.Contains("ArenaSpiritBarrier", StringComparison.OrdinalIgnoreCase) ||
                           b.Metadata.Contains("BossForceFieldDoor", StringComparison.OrdinalIgnoreCase) ||
                           b.Metadata.Contains("BossArenaSpikeGate", StringComparison.OrdinalIgnoreCase) ||
                           b.Metadata.Contains("WaterBlockingDoor", StringComparison.OrdinalIgnoreCase)));
            if (sealedBoss != null &&
                (pinnedAgainstClosedBarrier || (activeBoss == null && !ExilePather.Raycast(myPos, sealedBoss.Position, out _, true))))
            {
                var arenaEntrance = LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                    .Where(t => t != null && t.IsValid && t.IsTargetable && t.Distance <= 140f &&
                                !_visitedTransitions.Contains(t.Id) &&
                                ((t.Name ?? string.Empty).Equals("Arena", StringComparison.OrdinalIgnoreCase) ||
                                 (t.Metadata ?? string.Empty).Contains("AreaTransition_Animate", StringComparison.OrdinalIgnoreCase)))
                    .OrderBy(t => t.Distance)
                    .FirstOrDefault();
                if (arenaEntrance != null)
                {
                    if (await TryTakeAreaTransitionAsync(arenaEntrance, $"Arena entrance '{arenaEntrance.Name}'"))
                        return true;
                }
            }

            if (sealedBoss != null &&
                (pinnedAgainstClosedBarrier || (activeBoss == null && !ExilePather.Raycast(myPos, sealedBoss.Position, out _, true))) &&
                (!_sealedBossRespawnCooldownSw.IsRunning || _sealedBossRespawnCooldownSw.Elapsed.TotalSeconds >= 25.0))
            {
                uint curHash = LokiPoe.LocalData.AreaHash;
                if (_sealedBossRespawnAreaHash != curHash)
                {
                    _sealedBossRespawnAreaHash = curHash;
                    _sealedBossRespawnAttempts = 0;
                }
                if (!_sealedBossBarrierSw.IsRunning)
                    _sealedBossBarrierSw.Restart();
                else if (_sealedBossBarrierSw.Elapsed.TotalSeconds >= 10.0 && LokiPoe.ProcessHookManager.IsEnabled)
                {
                    _sealedBossBarrierSw.Reset();
                    _sealedBossRespawnCooldownSw.Restart();
                    _sealedBossRespawnAttempts++;
                    LoopWatchdog.ResetStationaryTimer();
                    if (_sealedBossRespawnAttempts == 1)
                    {
                        LokiPoe.ProcessHookManager.ClearAllKeyStates();
                        UiEscapeGuard.SuppressDismissForSeconds(3.0);
                        var res = LokiPoe.EscapeState.RespawnAtCheckpoint(250);
                        Log.WarnFormat("[ZoneExplorerTask] Sealed outside closed boss barrier for '{0}' (Pinned={1}); triggered Escape -> RespawnAtCheckpoint(250) -> {2}.",
                            sealedBoss.Name, pinnedAgainstClosedBarrier, res);
                        await Coroutine.Sleep(1500);
                        return true;
                    }
                    else if (!inEndgameMapZone)
                    {
                        string curAreaId = LokiPoe.CurrentWorldArea?.Id ?? string.Empty;
                        Poe2CampaignSpeedrunRouter.RequestFreshInstance(curAreaId);
                        string exitTown = curAreaId.StartsWith("G4_", StringComparison.OrdinalIgnoreCase) ? "G4_town"
                            : curAreaId.StartsWith("G3_", StringComparison.OrdinalIgnoreCase) ? "G3_town"
                            : curAreaId.StartsWith("G2_", StringComparison.OrdinalIgnoreCase) ? "G2_town"
                            : "G1_town";
                        Log.WarnFormat("[ZoneExplorerTask] Still sealed outside '{0}' after RespawnAtCheckpoint; portaling to {1} to open a fresh instance of '{2}'.",
                            sealedBoss.Name, exitTown, curAreaId);
                        if (await TryHybridFastExitZoneAsync(exitTown, $"Sealed boss barrier reset for {curAreaId}"))
                            return true;

                        LokiPoe.ProcessHookManager.ClearAllKeyStates();
                        UiEscapeGuard.SuppressDismissForSeconds(3.0);
                        Poe2CampaignSpeedrunRouter.ForceTownOnNextCharSelect = true;
                        var logoutRes = LokiPoe.EscapeState.LogoutToCharacterSelection(250);
                        Log.WarnFormat("[ZoneExplorerTask] Portal blocked by barrier/boss proximity; triggered LogoutToCharacterSelection(250) -> {0} for fresh '{1}' instance.",
                            logoutRes, curAreaId);
                        await Coroutine.Sleep(1500);
                        return true;
                    }
                }
            }
            else
            {
                _sealedBossBarrierSw.Reset();
            }

            bool activeRuneshapeEncounter = !speedrunExplorerRush && ExpeditionRuneshapeTask.HasActiveRuneshapeEncounter(LokiPoe.LocalData.AreaHash, myPos);
            bool activeEssenceEncounter = LootAndInteractTask.HasActiveEssenceEncounter(LokiPoe.LocalData.AreaHash, myPos);
            bool activeStrongboxEncounter = !speedrunExplorerRush && LootAndInteractTask.HasActiveStrongboxEncounter(LokiPoe.LocalData.AreaHash, myPos);
            Vector2i activeBreachAnchor = Vector2i.Zero;
            Vector2i activeAbyssAnchor = Vector2i.Zero;
            if (!speedrunExplorerRush)
            {
                LootAndInteractTask.HasActiveBreachEncounter(LokiPoe.LocalData.AreaHash, myPos, out activeBreachAnchor);
                LootAndInteractTask.HasActiveAbyssEncounter(LokiPoe.LocalData.AreaHash, myPos, out activeAbyssAnchor);
            }

            bool localEncounterActive = activeBossNearby || activeRuneshapeEncounter || activeEssenceEncounter || activeStrongboxEncounter || activeBreachAnchor != Vector2i.Zero || activeAbyssAnchor != Vector2i.Zero || LokiPoe.ObjectManager.Objects.Any(o =>
                o != null && o.IsValid &&
                ((!speedrunExplorerRush && o.Distance <= 35f && o is ExpeditionRemnant rem &&
                  !ExpeditionRuneshapeTask.IsRemnantCompletedOrBlacklisted(rem.Id, rem.Position) &&
                  !ExpeditionRuneshapeTask.IsRuneshapeBlockedByExpedition(rem.Position, out _) &&
                  rem.Ui != null && rem.Ui.IsVisible) ||
                 (!speedrunExplorerRush && o.Distance <= 75f && o.IsTargetable &&
                  !((o.Metadata ?? string.Empty).Contains("Detonator", StringComparison.OrdinalIgnoreCase)) &&
                  !((o.Metadata ?? string.Empty).Contains("Expedition2EncounterQuest", StringComparison.OrdinalIgnoreCase)) &&
                  (((o.Metadata ?? string.Empty).Contains("Expedition2", StringComparison.OrdinalIgnoreCase)) ||
                   ((o.Name ?? string.Empty).Contains("Expedition2", StringComparison.OrdinalIgnoreCase)) ||
                   ((o.Metadata ?? string.Empty).Contains("RuneEncounter", StringComparison.OrdinalIgnoreCase))) &&
                  !ExpeditionRuneshapeTask.IsRemnantCompletedOrBlacklisted(o.Id, o.Position) &&
                  !ExpeditionRuneshapeTask.IsRuneshapeBlockedByExpedition(o.Position, out _) &&
                  (o.Components?.StateMachineComponent?.StageStates?.Any(st => st != null && st.Name.Equals("activated", StringComparison.OrdinalIgnoreCase) && st.Value >= 1 && st.Value <= 6) == true)) ||
                 (!speedrunExplorerRush && o.Distance <= 55f && o.HasNpcFloatingIcon && (o.Name?.Contains("Farrow", StringComparison.OrdinalIgnoreCase) == true ||
                                          o.Metadata?.Contains("Farrow", StringComparison.OrdinalIgnoreCase) == true)) ||
                 (!speedrunExplorerRush && o.Distance <= 55f && hasNearbyHostiles && o is Chest ch && ch.IsStrongBox && !ch.IsOpened && ch.IsLocked) ||
                 (allowExplorerRitualHere && o.Distance <= 55f && hasNearbyHostiles && o.Metadata != null && o.Metadata.Contains("RitualRune", StringComparison.OrdinalIgnoreCase))));

            bool activeRitualHold = TryGetActiveRitualCenter(myPos, out Vector2i activeRitualCenter);
            if (activeRitualHold)
                localEncounterActive = true;

            if (!localEncounterActive || hasNearbyHostiles || activeBossNearby)
            {
                _localEncounterIdleStartMs = 0;
            }
            if (localEncounterActive)
            {
                if (activeBoss != null && activeBoss.Distance > 40f && PlayerMoverManager.Current != null)
                {
                    SetBossBeelineActive(true);
                    Vector2i bossWalkPos = ExilePather.FastWalkablePositionFor(activeBoss.Position, 15, true);
                    if (bossWalkPos == Vector2i.Zero) bossWalkPos = ExilePather.FastWalkablePositionFor(activeBoss.Position, 45, true);
                    if (bossWalkPos == Vector2i.Zero) bossWalkPos = activeBoss.Position;
                    PlayerMoverManager.Current.MoveTowards(bossWalkPos);
                    await Coroutine.Sleep(40);
                    return true;
                }
                if (activeBoss != null && activeBoss.Distance <= 40f &&
                    !(inEndgameMapZone && (AtlasProgressionService.IsActiveNodeTravelBossRush || AtlasProgressionService.IsTimedDeliriumMirrorSprintActive())))
                {
                    SetBossBeelineActive(false);
                }
                if ((activeRuneshapeEncounter || activeEssenceEncounter || activeStrongboxEncounter || activeBreachAnchor != Vector2i.Zero || activeAbyssAnchor != Vector2i.Zero || activeRitualHold) && !hasNearbyHostiles)
                {
                    Vector2i anchorCenter = activeRuneshapeEncounter
                        ? ExpeditionRuneshapeTask.GetActiveRuneshapeCenter()
                        : (activeEssenceEncounter
                            ? LootAndInteractTask.GetActiveEssenceCenter()
                            : (activeStrongboxEncounter
                                ? LootAndInteractTask.GetActiveStrongboxCenter()
                                : (activeBreachAnchor != Vector2i.Zero
                                    ? activeBreachAnchor
                                    : (activeAbyssAnchor != Vector2i.Zero ? activeAbyssAnchor : activeRitualCenter))));
                    float stragglerRadius = activeBreachAnchor != Vector2i.Zero
                        ? 140f
                        : (activeAbyssAnchor != Vector2i.Zero
                            ? 110f
                            : (activeRuneshapeEncounter ? ExpeditionRuneshapeTask.ClassicWaveHostileClearRadius : (activeRitualHold ? 110f : 85f)));
                    float holdBand = activeBreachAnchor != Vector2i.Zero && !activeRuneshapeEncounter && !activeEssenceEncounter
                        ? 42f
                        : (activeAbyssAnchor != Vector2i.Zero && !activeRuneshapeEncounter && !activeEssenceEncounter ? 32f : 25f);
                    var straggler = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                        .Where(m => m != null && m.IsValid && m.IsAliveHostile && m.IsTargetable && !m.IsHidden &&
                                    !m.CannotDie && !m.IsImprisoned &&
                                    m.Position.Distance(anchorCenter) <= stragglerRadius &&
                                    !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m) && !ForbiddenRitesRoutine.IsDamageImmune(m))
                        .OrderBy(m => m.Distance)
                        .FirstOrDefault();
                    Vector2i anchorTarget = straggler != null ? straggler.Position : anchorCenter;
                    if (anchorTarget != Vector2i.Zero && myPos.Distance(anchorTarget) > holdBand && PlayerMoverManager.Current != null)
                    {
                        PlayerMoverManager.Current.MoveTowards(anchorTarget);
                        await Coroutine.Sleep(40);
                        return true;
                    }
                }
                if (!hasNearbyHostiles && !activeBossNearby)
                {
                    long nowEncMs = _exploreEpochSw.ElapsedMilliseconds;
                    if (_localEncounterIdleStartMs == 0)
                        _localEncounterIdleStartMs = nowEncMs;
                    long encIdleElapsed = nowEncMs - _localEncounterIdleStartMs;

                    // P0.4: When only submerged/hidden monsters remain near an active encounter, approach to <=10f unburrow range with a bounded 6s timeout
                    var submergedHostile = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                        .Where(m => m != null && m.IsValid && m.IsAliveHostile && m.IsHidden &&
                                    m.Distance <= 85f && !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m))
                        .OrderBy(m => m.Distance)
                        .FirstOrDefault();
                    if (submergedHostile != null && encIdleElapsed < 6000)
                    {
                        if (submergedHostile.Distance > 10f && PlayerMoverManager.Current != null)
                        {
                            Vector2i unburrowPos = ExilePather.IsWalkable(submergedHostile.Position)
                                ? submergedHostile.Position
                                : ExilePather.FastWalkablePositionFor(submergedHostile.Position, 15, true);
                            if (unburrowPos != Vector2i.Zero && PlayerMoverManager.Current.MoveTowards(unburrowPos))
                            {
                                await Coroutine.Sleep(45);
                                return true;
                            }
                        }
                        await Coroutine.Sleep(60);
                        return true;
                    }

                    if (ExpeditionRuneshapeTask.IsClassicPostDetonationWaveActive(LokiPoe.LocalData.AreaHash, myPos, out _) ||
                        activeBreachAnchor != Vector2i.Zero ||
                        activeRitualHold)
                    {
                        await Coroutine.Sleep(50);
                        return true;
                    }

                    if (encIdleElapsed < 3500)
                        return false;
                    // Fall through after bounded timeout so completed/burrowed encounters never deadlock ZoneExplorerTask.
                }
                else
                {
                    return false;
                }
            }

            currentHash = LokiPoe.LocalData.AreaHash;
            myPos = LokiPoe.MyPosition;

            if (_exploreAnchorHash != currentHash || _exploreAnchorPos == Vector2i.Zero || myPos.Distance(_exploreAnchorPos) >= 30f)
            {
                if (_exploreAnchorHash == currentHash && _exploreAnchorPos != Vector2i.Zero && myPos.Distance(_exploreAnchorPos) >= 35f)
                {
                    LoopWatchdog.ClearExploreTimeouts();
                }
                _exploreAnchorHash = currentHash;
                _exploreAnchorPos = myPos;
                _exploreProgressSw.Restart();
            }
            else if (_exploreProgressSw.IsRunning && _exploreProgressSw.ElapsedMilliseconds >= 12000)
            {
                long wdNowMs = _exploreEpochSw.ElapsedMilliseconds;
                _stuckPocketZones.RemoveAll(z => z.ExpireMs <= wdNowMs);
                if (_stuckPocketZones.Count >= 16)
                    _stuckPocketZones.RemoveAt(0);
                _stuckPocketZones.Add((myPos, wdNowMs + 180000));

                if (_activeForwardLandmarkPos != Vector2i.Zero)
                {
                    bool activeIsQuestBonus = _zoneLandmarks.Any(l =>
                        l != null &&
                        l.Category == Poe2RadarLandmarkScanner.LandmarkCategory.QuestOrBossBonus &&
                        l.WalkablePosition == _activeForwardLandmarkPos);
                    long fwdCooldownMs = ComputeGlobalWatchdogLandmarkCooldownMs(activeIsQuestBonus, isForwardExit: false);
                    _blacklistedForwardLandmarks[_activeForwardLandmarkPos] = wdNowMs + fwdCooldownMs;
                    if (activeIsQuestBonus)
                    {
                        Log.WarnFormat("[ZoneExplorerTask] Temporarily cooling down stuck QuestOrBossBonus landmark @ {0} for {1}s so exploration can progress.",
                            _activeForwardLandmarkPos, fwdCooldownMs / 1000);
                    }
                    _activeForwardLandmarkPos = Vector2i.Zero;
                    _forwardLandmarkSw.Reset();
                }

                Vector2i stuckWp = Vector2i.Zero;
                if (_currentWaypointIndex < _waypoints.Count)
                {
                    stuckWp = _waypoints[_currentWaypointIndex];
                    RecordUnreachablePosition(stuckWp);
                    if (stuckWp != Vector2i.Zero)
                    {
                        if (_stuckPocketZones.Count >= 16)
                            _stuckPocketZones.RemoveAt(0);
                        _stuckPocketZones.Add((stuckWp, wdNowMs + 180000));
                    }
                    _waypoints.RemoveAt(_currentWaypointIndex);
                    _currentWaypointIndex = _waypoints.Count > 0
                        ? SelectNextWaypointIndexWithHysteresis(myPos, _waypoints, 0, _activeSweepDir, 420f, forceReselect: true)
                        : 0;
                    _waypointSw.Restart();
                }

                // Blacklist nearby _zoneLandmarks around myPos (and stuckWp for non-ForwardExit landmarks).
                // Never blacklist a distant ForwardExit (e.g. Stairs Up 500f away) or mark QuestOrBossBonus complete on timeout.
                foreach (var lm in _zoneLandmarks)
                {
                    if (lm == null) continue;
                    bool isForwardExit = lm.Category == Poe2RadarLandmarkScanner.LandmarkCategory.ForwardExit;
                    bool isQuestBonus = lm.Category == Poe2RadarLandmarkScanner.LandmarkCategory.QuestOrBossBonus;
                    bool isCheckpointLm = (lm.Label ?? string.Empty).Contains("Checkpoint", StringComparison.OrdinalIgnoreCase);
                    bool nearMe = lm.WalkablePosition.Distance(myPos) <= 120f;
                    bool nearStuckWp = !isForwardExit && stuckWp != Vector2i.Zero && lm.WalkablePosition.Distance(stuckWp) <= 120f;
                    if (!isQuestBonus && (nearMe || (isCheckpointLm && lm.WalkablePosition.Distance(myPos) <= 240f) || nearStuckWp))
                    {
                        _blacklistedForwardLandmarks[lm.WalkablePosition] = wdNowMs + (isForwardExit ? 20000L : 120000L);
                    }
                }

                Log.WarnFormat("[ZoneExplorerTask] Global stuck watchdog near {0} after 12s without >=30f progress; pivoting exploration.", myPos);
                if (_waypoints.Count == 0)
                    BuildZoneExplorationGrid(myPos, currentHash);
                _exploreProgressSw.Restart();
            }

            // Proactive Waypoint/Town fast-travel when in an old zone behind the speedrun target.
            // Never treat pre-town-unlock entry zones (G1_1/G2_1/G3_1) as behind their town hub.
            string fieldAreaId = LokiPoe.CurrentWorldArea?.Id ?? string.Empty;
            var wpSpeedTarget = Poe2CampaignSpeedrunRouter.GetCurrentSpeedrunTarget();
            bool isFallbackG4TownOnIsland = wpSpeedTarget != null &&
                string.Equals(wpSpeedTarget.AreaId, "G4_town", StringComparison.OrdinalIgnoreCase) &&
                fieldAreaId.StartsWith("G4_", StringComparison.OrdinalIgnoreCase) &&
                !Poe2CampaignSpeedrunRouter.GetActiveQuestTrackerTexts().Any(q =>
                    q.Contains("Return to Kingsmarch", StringComparison.OrdinalIgnoreCase) ||
                    q.Contains("offered you a reward", StringComparison.OrdinalIgnoreCase));
            bool isParentEntryZoneForTarget = wpSpeedTarget != null &&
                ((!string.IsNullOrEmpty(wpSpeedTarget.ParentWaypointAreaId) &&
                  string.Equals(wpSpeedTarget.ParentWaypointAreaId, fieldAreaId, StringComparison.OrdinalIgnoreCase)) ||
                 (string.Equals(fieldAreaId, "G2_6", StringComparison.OrdinalIgnoreCase) &&
                  string.Equals(wpSpeedTarget.AreaId, "G2_7", StringComparison.OrdinalIgnoreCase)));

            if (!inEndgameMapZone &&
                !FarmFallbackCoordinator.IsFarmModeActive &&
                !isFallbackG4TownOnIsland &&
                !isParentEntryZoneForTarget &&
                !IsEntryZoneBeforeTownUnlock(fieldAreaId, wpSpeedTarget) &&
                !string.IsNullOrEmpty(fieldAreaId) &&
                wpSpeedTarget != null &&
                (Poe2CampaignSpeedrunRouter.IsAreaBehindSpeedrunTarget(fieldAreaId) ||
                 (wpSpeedTarget.IsTown && !string.Equals(wpSpeedTarget.AreaId, fieldAreaId, StringComparison.OrdinalIgnoreCase))))
            {
                string targetWpId = Poe2CampaignSpeedrunRouter.GetBestUnlockedWaypointAreaId(wpSpeedTarget);
                bool alreadyAtBestWpForTarget = !string.IsNullOrEmpty(targetWpId) &&
                    targetWpId.Equals(fieldAreaId, StringComparison.OrdinalIgnoreCase);
                bool needsTownCaravanDrive = !alreadyAtBestWpForTarget &&
                    (string.IsNullOrEmpty(targetWpId) ||
                     !Poe2CampaignSpeedrunRouter.IsUnlockedWaypointOnTargetBranch(wpSpeedTarget, targetWpId));
                bool targetIsUnlockedTown = !string.IsNullOrEmpty(targetWpId) &&
                    targetWpId.EndsWith("_Town", StringComparison.OrdinalIgnoreCase) &&
                    LokiPoe.InstanceInfo.AvailableWaypoints?.ContainsKey(targetWpId) == true;
                if (needsTownCaravanDrive && !targetIsUnlockedTown && (LokiPoe.CurrentWorldArea?.Act ?? 1) >= 2)
                {
                    string candidateTown = fieldAreaId.StartsWith("P1", StringComparison.OrdinalIgnoreCase) ? "P1_Town"
                        : fieldAreaId.StartsWith("P2", StringComparison.OrdinalIgnoreCase) ? "P2_Town"
                        : fieldAreaId.StartsWith("P3", StringComparison.OrdinalIgnoreCase) ? "P3_Town"
                        : $"G{LokiPoe.CurrentWorldArea.Act}_town";
                    if (LokiPoe.InstanceInfo.AvailableWaypoints?.ContainsKey(candidateTown) == true)
                        targetWpId = candidateTown;
                }

                bool targetTownUnlocked = string.IsNullOrEmpty(targetWpId) ||
                    (!targetWpId.EndsWith("_town", StringComparison.OrdinalIgnoreCase) &&
                     !targetWpId.EndsWith("_Town", StringComparison.OrdinalIgnoreCase)) ||
                    (LokiPoe.InstanceInfo.AvailableWaypoints?.ContainsKey(targetWpId) == true);

                bool sameInterludeTown =
                    (fieldAreaId.StartsWith("P1_", StringComparison.OrdinalIgnoreCase) && string.Equals(targetWpId, "P1_Town", StringComparison.OrdinalIgnoreCase)) ||
                    (fieldAreaId.StartsWith("P2_", StringComparison.OrdinalIgnoreCase) && !string.Equals(fieldAreaId, "P2_6", StringComparison.OrdinalIgnoreCase) && string.Equals(targetWpId, "P2_Town", StringComparison.OrdinalIgnoreCase)) ||
                    (fieldAreaId.StartsWith("P3_", StringComparison.OrdinalIgnoreCase) && string.Equals(targetWpId, "P3_Town", StringComparison.OrdinalIgnoreCase));

                if (!sameInterludeTown && targetTownUnlocked &&
                    !alreadyAtBestWpForTarget && !string.IsNullOrEmpty(targetWpId) && !targetWpId.Equals(fieldAreaId, StringComparison.OrdinalIgnoreCase) &&
                    !Poe2CampaignSpeedrunRouter.IsWaypointUnreached(targetWpId))
                {
                    if (!activeBossNearby && await TryHybridFastExitZoneAsync(targetWpId, $"behind-target {fieldAreaId} -> {targetWpId}"))
                        return true;
                }
            }

            // Proactive Smart Checkpoint fast-travel when a distant destination (>300f) exists and an activated Checkpoint is within 140f
            Vector2i cpDest = GetBestCheckpointDestination(myPos);
            if (cpDest != Vector2i.Zero && await TryFastTravelViaNearbyCheckpointAsync(cpDest))
                return true;

            // Quest progression check: clear temporary door and transition blacklists when quest progresses
            var currentSpeedTarget = Poe2CampaignSpeedrunRouter.GetCurrentSpeedrunTarget();
            string currentTargetId = currentSpeedTarget?.AreaId ?? string.Empty;
            if (!string.IsNullOrEmpty(currentTargetId) && currentTargetId != _lastQuestTargetAreaId)
            {
                if (!string.IsNullOrEmpty(_lastQuestTargetAreaId))
                {
                    Log.InfoFormat("[ZoneExplorerTask] Quest progression detected ({0} -> {1}). Clearing temporary door/transition blacklists.",
                        _lastQuestTargetAreaId, currentTargetId);
                    _visitedTransitions.Clear();
                    _transitionAttempts.Clear();
                }
                _lastQuestTargetAreaId = currentTargetId;
            }

            bool skipDisembarkJumpAfterRespawn = _justRespawnedInZone;
            _justRespawnedInZone = false;

            if (currentHash != _explorerAreaHash)
            {
                SetBossBeelineActive(false);
                if (_explorerAreaHash != 0)
                {
                    SaveToZoneMemoryCache(_explorerAreaHash);
                    SaveBreadcrumbsToDisk(force: true);
                }

                bool cameFromNonTownCombatZone = _explorerAreaHash != 0 && !_explorerAreaIsTown;
                _explorerAreaIsTown = LokiPoe.CurrentWorldArea.IsTown;

                _visitedPositions.Clear();
                _archivedSubzoneVisitedPositions.Clear();
                _clearedSectors.Clear();
                _frontierExhaustedForCurrentArea = false;
                _gridExhaustedCooldownSw.Reset();
                _gridExhaustedPos = Vector2i.Zero;
                _activeSweepDir = Vector2i.Zero;
                _unreachablePositions.Clear();
                _blacklistedBfsCells.Clear();
                _blacklistedBfsAreaHash = currentHash;
                _visitedTransitions.Clear();
                _doorAutoAttempts.Clear();
                _blacklistedDoorAutoIds.Clear();
                _activeDoorAutoId = 0;
                _activeDoorAutoSw.Reset();
                _transitionAttempts.Clear();
                _inZoneArrivalOrigins.Clear();
                _blacklistedForwardLandmarks.Clear();
                _forwardLandmarkUnreachableTicks.Clear();
                _forwardLandmarkMoveFailTicks.Clear();
                _landmarkOscTracker.Reset();
                _waypointOscTracker.Reset();
                _activeForwardLandmarkPos = Vector2i.Zero;
                _forwardLandmarkBestDist = float.MaxValue;
                _forwardLandmarkSw.Reset();
                _zoneLandmarks.Clear();
                _visitedQuestLandmarkPositions.Clear();
                _zoneEntryOrigin = myPos;
                _lastObservedExplorerPos = myPos;
                _lastCemeteryStageKey = string.Empty;
                _deliriumBossRushRebuiltHash = 0;
                if (cameFromNonTownCombatZone)
                {
                    _inZoneArrivalOrigins.Add(myPos);
                }

                bool restoredMemory = _zoneMemoryCache.TryGetValue(currentHash, out var cachedZone);
                if (restoredMemory)
                {
                    _zoneMemoryCache[currentHash] = (cachedZone.Visited, cachedZone.FarmTargets, DateTime.UtcNow.Ticks);
                    _visitedPositions.AddRange(cachedZone.Visited);
                    if (MapSessionStateStore.TryGet(currentHash, out var savedMemEntry))
                    {
                        if (savedMemEntry.Landmarks != null)
                        {
                            foreach (var lp in savedMemEntry.Landmarks)
                                if (lp != null && lp.Length >= 2)
                                    _visitedQuestLandmarkPositions.Add(new Vector2i(lp[0], lp[1]));
                        }
                        if (savedMemEntry.Unreachable != null)
                        {
                            foreach (var up in savedMemEntry.Unreachable)
                                if (up != null && up.Length >= 2)
                                    _unreachablePositions.Add(new Vector2i(up[0], up[1]));
                        }
                        if (savedMemEntry.VisitedTransitionIds != null)
                        {
                            foreach (int tid in savedMemEntry.VisitedTransitionIds)
                                if (tid != 0)
                                    _visitedTransitions.Add(tid);
                        }
                        if (savedMemEntry.BlacklistedForwardLandmarks != null)
                        {
                            long expMs = _exploreEpochSw.ElapsedMilliseconds + 180000L;
                            foreach (var bp in savedMemEntry.BlacklistedForwardLandmarks)
                                if (bp != null && bp.Length >= 2)
                                    _blacklistedForwardLandmarks[new Vector2i(bp[0], bp[1])] = expMs;
                        }
                    }
                    EnsureLayer0GridInitialized(currentHash);
                    foreach (var vp in _visitedPositions)
                        StampClearedSector(vp);
                    Log.InfoFormat("[ZoneExplorerTask] Restored {0} visited breadcrumbs for returning AreaHash=0x{1:X}!", _visitedPositions.Count, currentHash);
                }
                else if (TryLoadBreadcrumbsFromDisk(currentHash))
                {
                    EnsureLayer0GridInitialized(currentHash);
                    Log.InfoFormat("[ZoneExplorerTask] Reloaded {0} disk-persisted breadcrumbs for AreaHash=0x{1:X}!", _visitedPositions.Count, currentHash);
                }
                else
                {
                    EnsureLayer0GridInitialized(currentHash);
                    _visitedPositions.Add(myPos);
                    StampClearedSector(myPos);
                }

                // Scan full-map terrain tiles (POE2Radar CustomLandmarks.json + TdtEntries/TgtEntries Chebyshev BFS clustering)
                var scannedLandmarks = Poe2RadarLandmarkScanner.ScanCurrentZoneLandmarks(myPos);
                bool hasVenomDraughtQuest = Poe2CampaignSpeedrunRouter.GetActiveQuestTrackerTexts().Any(q =>
                    q.Contains("Take a Venom Draught", StringComparison.OrdinalIgnoreCase));
                string curZoneId = LokiPoe.CurrentWorldArea?.Id ?? string.Empty;
                bool skipSingingCavernsLandmark = false;
                if (string.Equals(curZoneId, "G4_3_1", StringComparison.OrdinalIgnoreCase))
                {
                    var st = Poe2CampaignSpeedrunRouter.GetCurrentSpeedrunTarget();
                    bool hasPearl = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items?
                        .Any(i => i != null && i.IsValid && (i.Name ?? string.Empty).Contains("Humming Pearl", StringComparison.OrdinalIgnoreCase)) ?? false;
                    skipSingingCavernsLandmark = hasPearl || (st != null && string.Equals(st.AreaId, "G4_3_1", StringComparison.OrdinalIgnoreCase));
                }
                scannedLandmarks = scannedLandmarks
                    .Where(l =>
                    {
                        if (l == null) return false;
                        string lbl = l.Label ?? string.Empty;
                        if (hasVenomDraughtQuest &&
                            string.Equals(curZoneId, "G3_3", StringComparison.OrdinalIgnoreCase) &&
                            lbl.Contains("Venom Crypts", StringComparison.OrdinalIgnoreCase))
                            return false;
                        if (skipSingingCavernsLandmark &&
                            lbl.Contains("Singing Caverns", StringComparison.OrdinalIgnoreCase))
                            return false;
                        if (l.Category == Poe2RadarLandmarkScanner.LandmarkCategory.ForwardExit &&
                            Poe2CampaignSpeedrunRouter.IsAreaBehindSpeedrunTarget(lbl))
                            return false;
                        return true;
                    })
                    .ToList();
                if (scannedLandmarks.Count > 0)
                {
                    _zoneLandmarks.AddRange(scannedLandmarks);
                    Log.InfoFormat("[ZoneExplorerTask] POE2Radar full-map tile scan discovered {0} landmarks in '{1}' ({2}): {3}",
                        _zoneLandmarks.Count,
                        LokiPoe.CurrentWorldArea.Name,
                        LokiPoe.CurrentWorldArea.Id,
                        string.Join(" | ", _zoneLandmarks.Select(l => $"{l.Label} [{l.Category}] @ {l.WalkablePosition}")));
                }

                BuildZoneExplorationGrid(myPos, currentHash);
                _farmInitialTargets.Clear();
                if (restoredMemory && cachedZone.FarmTargets.Count > 0)
                    _farmInitialTargets.AddRange(cachedZone.FarmTargets);
                else
                    _farmInitialTargets.AddRange(_waypoints);
                _farmGridAreaHash = currentHash;
                _farmLiveMonstersSeenInZone = 0;
                _farmSawPositiveMonstersRemaining = false;
                _farmZoneSw.Restart();

                // Blacklist any backward or optional-side door within 65f of entry origin so the bot never immediately turns around and exits
                // (never blacklist forward progression exits when logging in or respawning near an exit,
                //  and never blacklist Act 4 ShipRopeLadderTransition disembark doors on arrival boats).
                string curEntryAreaId = LokiPoe.CurrentWorldArea?.Id ?? string.Empty;
                string curEntryAreaName = LokiPoe.CurrentWorldArea?.Name ?? string.Empty;
                foreach (var door in LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>())
                {
                    if (door == null || door.Distance > 65f)
                        continue;
                    string doorMeta = door.Metadata ?? string.Empty;
                    bool isAct4BoatDisembark = curEntryAreaId.StartsWith("G4_", StringComparison.OrdinalIgnoreCase) &&
                        (doorMeta.Contains("ShipRopeLadder", StringComparison.OrdinalIgnoreCase) ||
                         (!string.IsNullOrEmpty(curEntryAreaName) && string.Equals(door.Name, curEntryAreaName, StringComparison.OrdinalIgnoreCase)));
                    if (isAct4BoatDisembark)
                        continue;

                    if (IsBackwardTransition(door, LokiPoe.CurrentWorldArea))
                    {
                        _visitedTransitions.Add(door.Id);
                        Log.InfoFormat("[ZoneExplorerTask] Blacklisted backward entry transition door '{0}' ({1}) at spawn origin (dist={2:F1}).",
                            door.Name, door.Metadata, door.Distance);
                    }
                }
            }

            else if (!skipDisembarkJumpAfterRespawn && _lastObservedExplorerPos != Vector2i.Zero && myPos.Distance(_lastObservedExplorerPos) > 250f)
            {
                // P0.5: Intra-zone teleport jump (> 250f, same AreaHash â€” e.g. Act 4 boat/gangplank disembark in Isle of Kin or Ngakanu):
                // Reset _zoneEntryOrigin, prune disconnected pre-teleport boat breadcrumbs, and rescan landmarks relative to disembark!
                Vector2i jumpCheckOrigin = ExilePather.IsWalkable(myPos) ? myPos : ExilePather.FastWalkablePositionFor(myPos, 25, true);
                if (jumpCheckOrigin == Vector2i.Zero) jumpCheckOrigin = myPos;
                bool disconnectedFromPriorOrigin = _zoneEntryOrigin == Vector2i.Zero || !ExilePather.PathExistsBetween(jumpCheckOrigin, _zoneEntryOrigin);
                if (disconnectedFromPriorOrigin)
                {
                    var (prunedBc, restoredBc) = PartitionAndRestoreSubzoneBreadcrumbs(
                        _visitedPositions, _archivedSubzoneVisitedPositions, jumpCheckOrigin, ExilePather.PathExistsBetween);
                    if (_visitedPositions.Count == 0)
                        _visitedPositions.Add(myPos);
                    _unreachablePositions.Clear();
                    _waypoints.Clear();
                    _currentWaypointIndex = 0;
                    _zoneEntryOrigin = myPos;
                    _inZoneArrivalOrigins.Add(myPos);
                    _blacklistedForwardLandmarks.Clear();
                    _activeForwardLandmarkPos = Vector2i.Zero;
                    _forwardLandmarkSw.Reset();

                    foreach (var returnTrans in LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                        .Where(t => t != null && t.IsValid && t.Position.Distance(myPos) <= 65f))
                    {
                        _visitedTransitions.Add(returnTrans.Id);
                    }

                    _zoneLandmarks.Clear();
                    var rescanned = Poe2RadarLandmarkScanner.ScanCurrentZoneLandmarks(myPos)
                        .Where(l => l != null &&
                                    !(l.Category == Poe2RadarLandmarkScanner.LandmarkCategory.ForwardExit &&
                                      Poe2CampaignSpeedrunRouter.IsAreaBehindSpeedrunTarget(l.Label)))
                        .ToList();
                    _zoneLandmarks.AddRange(rescanned);
                    BuildZoneExplorationGrid(myPos, currentHash);
                    Log.InfoFormat("[ZoneExplorerTask] Intra-zone disembark/teleport jump detected ({0} -> {1}, dist={2:F0}); reset origin, archived {3} / restored {4} breadcrumbs, rescanned {5} landmarks.",
                        _lastObservedExplorerPos, myPos, myPos.Distance(_lastObservedExplorerPos), prunedBc, restoredBc, _zoneLandmarks.Count);
                }
            }
            _lastObservedExplorerPos = myPos;

            // Consume cross-task destination stall feedback from ForbiddenRitesMover across all zones
            // so repeatedly failing destinations (e.g. dest={614, 650}) are blacklisted/perturbed immediately.
            try
            {
                string destFeedbackPayload = AppDomain.CurrentDomain.GetData("ForbiddenRites_DestinationStallFeedback") as string;
                string globalStallPayload = AppDomain.CurrentDomain.GetData("ForbiddenRites_LastGlobalStall") as string;
                if (!string.IsNullOrEmpty(destFeedbackPayload) || !string.IsNullOrEmpty(globalStallPayload))
                {
                    AppDomain.CurrentDomain.SetData("ForbiddenRites_DestinationStallFeedback", null);
                    AppDomain.CurrentDomain.SetData("ForbiddenRites_LastGlobalStall", null);
                    string chosenPayload = !string.IsNullOrEmpty(destFeedbackPayload) ? destFeedbackPayload : globalStallPayload;
                    if (TryParseGlobalOrDestinationStallPayload(chosenPayload, currentHash, out Vector2i sp1, out Vector2i sp2, out int stallCount))
                    {
                        bool isG317 = string.Equals(LokiPoe.CurrentWorldArea?.Id, "G3_17", StringComparison.OrdinalIgnoreCase);
                        if (isG317 || stallCount >= 2)
                        {
                            long gNowMs = _exploreEpochSw.ElapsedMilliseconds;
                            _stuckPocketZones.RemoveAll(z => z.ExpireMs <= gNowMs);
                            if (sp1 != Vector2i.Zero)
                            {
                                if (_stuckPocketZones.Count >= 16) _stuckPocketZones.RemoveAt(0);
                                _stuckPocketZones.Add((sp1, gNowMs + 180000));
                            }
                            if (isG317 && sp2 != Vector2i.Zero && sp2.Distance(sp1) > 25f)
                            {
                                if (_stuckPocketZones.Count >= 16) _stuckPocketZones.RemoveAt(0);
                                _stuckPocketZones.Add((sp2, gNowMs + 180000));
                            }

                            int pruneRadius = isG317 ? 90 : 65;
                            int gPruned = _waypoints.RemoveAll(w =>
                                (sp2 != Vector2i.Zero && w.Distance(sp2) <= pruneRadius) ||
                                (isG317 && sp1 != Vector2i.Zero && w.Distance(sp1) <= pruneRadius));
                            if (_waypoints.Count > 0 && gPruned > 0)
                            {
                                _currentWaypointIndex = SelectNextWaypointIndexWithHysteresis(myPos, _waypoints, 0, _activeSweepDir, 420f, forceReselect: true);
                                _waypointSw.Restart();
                            }
                            else if (_currentWaypointIndex >= _waypoints.Count)
                            {
                                _currentWaypointIndex = 0;
                            }

                            if (sp2 != Vector2i.Zero)
                            {
                                if (_activeMinimapPoiPos != Vector2i.Zero && _activeMinimapPoiPos.Distance(sp2) <= 65f)
                                {
                                    RecordUnreachablePosition(_activeMinimapPoiPos);
                                    _activeMinimapPoiPos = Vector2i.Zero;
                                    _activeMinimapPoiBestDist = float.MaxValue;
                                    _activeMinimapPoiSw.Reset();
                                }

                                var matchingLandmark = _zoneLandmarks.FirstOrDefault(l =>
                                    l != null && l.WalkablePosition != Vector2i.Zero && l.WalkablePosition.Distance(sp2) <= 65f &&
                                    (l.Category == Poe2RadarLandmarkScanner.LandmarkCategory.QuestOrBossBonus ||
                                     l.Category == Poe2RadarLandmarkScanner.LandmarkCategory.ForwardExit));
                                if (matchingLandmark == null)
                                {
                                    RecordUnreachablePosition(sp2);
                                }
                                else if (matchingLandmark.Category == Poe2RadarLandmarkScanner.LandmarkCategory.ForwardExit && stallCount >= 3)
                                {
                                    _blacklistedForwardLandmarks[matchingLandmark.WalkablePosition] = gNowMs + 60000L;
                                    _activeForwardLandmarkPos = Vector2i.Zero;
                                    _forwardLandmarkSw.Reset();
                                }
                            }

                            Log.WarnFormat("[ZoneExplorerTask] Destination stall #{0} feedback at {1} -> {2}; pruned {3} waypoints and updated avoidance.",
                                stallCount, sp1, sp2, gPruned);
                        }
                    }
                }
            }
            catch { }

            // P0.6b: Disconnected arrival platform disembark (e.g. P2_1 The Khari Crossing Caravan Stairs -> desert floor).
            string p06bAreaId = LokiPoe.CurrentWorldArea?.Id ?? string.Empty;
            string p06bAreaName = LokiPoe.CurrentWorldArea?.Name ?? string.Empty;
            if (!LokiPoe.CurrentWorldArea.IsTown &&
                _waypoints.Count == 0 &&
                (!_bossHuntLogSw.IsRunning || _bossHuntLogSw.ElapsedMilliseconds >= 4000) &&
                _zoneLandmarks.Any(l => l != null && l.WalkablePosition != Vector2i.Zero &&
                                        !ExilePather.PathExistsBetween(myPos, l.WalkablePosition)))
            {
                var localStairs = LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                    .Where(t => t != null && t.IsValid && t.IsTargetable &&
                                !_visitedTransitions.Contains(t.Id) &&
                                !IsArrivalOriginTransition(t) &&
                                !(t.Metadata ?? string.Empty).Contains("ShipRopeLadder", StringComparison.OrdinalIgnoreCase) &&
                                !(p06bAreaId.StartsWith("G4_", StringComparison.OrdinalIgnoreCase) &&
                                  !string.IsNullOrEmpty(p06bAreaName) &&
                                  string.Equals(t.Name, p06bAreaName, StringComparison.OrdinalIgnoreCase)) &&
                                (t.Destination == null || string.IsNullOrEmpty(t.Destination.Id) || string.Equals(t.Destination.Id, "NULL", StringComparison.OrdinalIgnoreCase)) &&
                                t.Distance <= 80f)
                    .OrderBy(t => t.Distance)
                    .FirstOrDefault();
                if (localStairs != null)
                {
                    if (localStairs.Distance > 22f)
                    {
                        Vector2i stairsApproach = ExilePather.IsWalkable(localStairs.Position)
                            ? localStairs.Position
                            : ExilePather.FastWalkablePositionFor(localStairs.Position, 20, true);
                        if (stairsApproach == Vector2i.Zero)
                            stairsApproach = localStairs.Position;
                        if (PlayerMoverManager.Current != null && PlayerMoverManager.Current.MoveTowards(stairsApproach))
                        {
                            await Coroutine.Sleep(40);
                            return true;
                        }
                    }
                    if (localStairs.Distance <= 22f)
                    {
                        _bossHuntLogSw.Restart();
                        Vector2i beforeStairsPos = LokiPoe.MyPosition;
                        uint beforeStairsHash = LokiPoe.LocalData.AreaHash;
                        Log.InfoFormat("[ZoneExplorerTask] Taking local platform disembark '{0}' @ {1} (dist={2:F0})...",
                            localStairs.Name, localStairs.Position, localStairs.Distance);
                        await Coroutines.InteractWith(localStairs, false);
                        await Coroutine.Sleep(350);
                        if (!LokiPoe.IsInGame || LokiPoe.LocalData.AreaHash != beforeStairsHash || LokiPoe.MyPosition.Distance(beforeStairsPos) > 50f)
                            _visitedTransitions.Add(localStairs.Id);
                        return true;
                    }
                }
            }

            // P0.6: Act 4 Coastal Island Boat-Disembark (Kedge Bay, Whakapanu Island, Isle of Kin, Shrike Island).
            // When standing on a disconnected arrival Ship, disembark via the same-named gangplank AreaTransition before island landmarks run.
            string g4CurAreaId = LokiPoe.CurrentWorldArea?.Id ?? string.Empty;
            string g4CurAreaName = LokiPoe.CurrentWorldArea?.Name ?? string.Empty;
            if (g4CurAreaId.StartsWith("G4_", StringComparison.OrdinalIgnoreCase) &&
                !LokiPoe.CurrentWorldArea.IsTown)
            {
                var disembarkDoor = LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                    .Where(t => t != null && t.IsValid && t.IsTargetable && !_visitedTransitions.Contains(t.Id) &&
                                !string.IsNullOrEmpty(g4CurAreaName) &&
                                string.Equals(t.Name, g4CurAreaName, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(t => t.Distance)
                    .FirstOrDefault();
                if (disembarkDoor != null)
                {
                    if (await TryTakeAreaTransitionAsync(disembarkDoor, $"boat disembark '{disembarkDoor.Name}'"))
                        return true;
                }
                else if (_zoneLandmarks.Any(l => l != null && l.WalkablePosition != Vector2i.Zero &&
                                                 !ExilePather.PathExistsBetween(myPos, l.WalkablePosition)))
                {
                    var shipAnchor = LokiPoe.ObjectManager.Objects
                        .Where(o => o != null && o.IsValid && o.Distance <= 220f &&
                                    !((o.Metadata ?? string.Empty).Contains("PrisonDock", StringComparison.OrdinalIgnoreCase)) &&
                                    ((o.Metadata ?? string.Empty).Contains("ShipGangplankDown", StringComparison.OrdinalIgnoreCase) ||
                                     (o.Metadata ?? string.Empty).Contains("SubsceneShip", StringComparison.OrdinalIgnoreCase)))
                        .OrderByDescending(o => (o.Metadata ?? string.Empty).Contains("ShipGangplankDown", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                        .ThenBy(o => o.Distance)
                        .FirstOrDefault();
                    if (shipAnchor != null)
                    {
                        Vector2i gangplankWalk = ExilePather.FastWalkablePositionFor(shipAnchor.Position, 35, true);
                        if (gangplankWalk != Vector2i.Zero &&
                            myPos.Distance(gangplankWalk) > 15f &&
                            ExilePather.PathExistsBetween(myPos, gangplankWalk) &&
                            PlayerMoverManager.Current != null)
                        {
                            if (!_sleepingScanSw.IsRunning || _sleepingScanSw.ElapsedMilliseconds >= 2000)
                            {
                                Log.InfoFormat("[ZoneExplorerTask] Moving toward Ship gangplank '{0}' at {1} to disembark onto '{2}'...",
                                    shipAnchor.Metadata, gangplankWalk, g4CurAreaName);
                            }
                            PlayerMoverManager.Current.MoveTowards(gangplankWalk);
                            await Coroutine.Sleep(50);
                            return true;
                        }
                        else if (shipAnchor.IsTargetable && shipAnchor.Distance <= 35f)
                        {
                            Log.InfoFormat("[ZoneExplorerTask] Interacting with Ship gangplank '{0}' at {1} (dist={2:F1})...",
                                shipAnchor.Metadata, shipAnchor.Position, shipAnchor.Distance);
                            await Coroutines.InteractWith(shipAnchor);
                            await Coroutine.Sleep(250);
                            return true;
                        }
                    }
                }
            }

            // Periodically check SleepingObjects (every 3.5s) for out-of-bubble static POIs (Strongboxes, Abyss, Expedition, Transitions)
            if (_sleepingScanSw.ElapsedMilliseconds >= 3500)
            {
                _sleepingScanSw.Restart();
                var sleepingPois = Poe2RadarLandmarkScanner.ScanSleepingPois(_zoneEntryOrigin);
                bool skipVenomCryptsPoi = Poe2CampaignSpeedrunRouter.GetActiveQuestTrackerTexts().Any(q =>
                    q.Contains("Take a Venom Draught", StringComparison.OrdinalIgnoreCase));
                string sleepZoneId = LokiPoe.CurrentWorldArea?.Id ?? string.Empty;
                foreach (var poi in sleepingPois)
                {
                    if (ShouldIgnoreSleepingPoi(poi, sleepZoneId, skipVenomCryptsPoi))
                        continue;
                    if ((poi.Category == Poe2RadarLandmarkScanner.LandmarkCategory.ForwardExit ||
                         poi.Category == Poe2RadarLandmarkScanner.LandmarkCategory.QuestOrBossBonus ||
                         poi.Category == Poe2RadarLandmarkScanner.LandmarkCategory.OptionalOrSide) &&
                        !_zoneLandmarks.Any(l => l.WalkablePosition.Distance(poi.WalkablePosition) <= 45f))
                    {
                        _zoneLandmarks.Add(poi);
                    }
                    bool deferSleepingPoiForDelirium = inEndgameMapZone &&
                        AtlasProgressionService.IsBossRushSprintActive() &&
                        poi.Category != Poe2RadarLandmarkScanner.LandmarkCategory.QuestOrBossBonus;
                    if (deferSleepingPoiForDelirium)
                    {
                        int deferKey = poi.WalkablePosition != Vector2i.Zero
                            ? HashCode.Combine(poi.WalkablePosition.X, poi.WalkablePosition.Y, poi.Label ?? string.Empty)
                            : (poi.Label ?? string.Empty).GetHashCode();
                        AtlasProgressionService.RecordPoiDeferred(currentHash, deferKey);
                    }
                    Vector2i activeCorridorObj = _activeForwardLandmarkPos != Vector2i.Zero
                        ? _activeForwardLandmarkPos
                        : (_currentWaypointIndex < _waypoints.Count ? _waypoints[_currentWaypointIndex] : Vector2i.Zero);
                    bool inForwardCorridor = inEndgameMapZone ||
                        poi.Category == Poe2RadarLandmarkScanner.LandmarkCategory.QuestOrBossBonus ||
                        poi.Category == Poe2RadarLandmarkScanner.LandmarkCategory.ForwardExit ||
                        activeCorridorObj == Vector2i.Zero ||
                        Layer0ExplorationGrid.IsInForwardCorridor(myPos, activeCorridorObj, poi.WalkablePosition, 60f);
                    if (!deferSleepingPoiForDelirium &&
                        inForwardCorridor &&
                        myPos.Distance(poi.WalkablePosition) <= 450f &&
                        !IsAlreadyVisited(poi.WalkablePosition, 45) &&
                        _waypoints.All(w => w.Distance(poi.WalkablePosition) > 45))
                    {
                        // Insert high-value sleeping POIs at the front of the waypoint queue
                        int insertIdx = Math.Min(_currentWaypointIndex, _waypoints.Count);
                        _waypoints.Insert(insertIdx, poi.WalkablePosition);
                        Log.InfoFormat("[ZoneExplorerTask] Injected out-of-bubble SleepingObject POI '{0}' @ {1} into exploration queue.",
                            poi.Label, poi.WalkablePosition);
                    }
                }
            }

            // Priority 3B: Azmeri Wisp Escorting & Dynamic Empowerment Herding (All Animals & Tiers)
            if (ForbiddenRitesRoutine.RefreshAndGetActiveAzmeriWispTether(
                    out Vector2i wispEscortPos,
                    out string wispLabel,
                    out bool wispActivated,
                    out bool hasLiveMobsNearWisp))
            {
                float wispDist = myPos.Distance(wispEscortPos);
                // Dormant wisp (no spirit_boost_tracker_buff): walk up to <= 8f to activate it!
                // Activated wisp + live mobs within 40f: hold 24f-28f sweet spot so CombatTask kills SpiritTouched packs before pushing forward!
                // Activated wisp + clear trail: herd smoothly at <= 14f!
                float holdDist = !wispActivated ? 8f : (hasLiveMobsNearWisp ? 26f : 14f);
                if (wispDist > holdDist && PlayerMoverManager.Current != null)
                {
                    if (!_wispEscortLogSw.IsRunning || _wispEscortLogSw.ElapsedMilliseconds >= 4000)
                    {
                        _wispEscortLogSw.Restart();
                        Log.InfoFormat("[ZoneExplorerTask] Escorting free-roaming Azmeri Wisp '{0}' @ {1} (dist={2:F1}, activated={3}, mobsNear={4})!",
                            wispLabel, wispEscortPos, wispDist, wispActivated, hasLiveMobsNearWisp);
                    }
                    PlayerMoverManager.Current.MoveTowards(wispEscortPos);
                    await Coroutine.Sleep(45);
                    return true;
                }
                if (wispActivated && hasLiveMobsNearWisp)
                {
                    // Hold position in sweet spot while SpiritTouched monsters near the Wisp are engaged
                    await Coroutine.Sleep(45);
                    return true;
                }
            }

            // Farm Fallback Mode: when inside the farm zone and >= 80% of the zone grid has been cleared,
            // portal back to Town (for vendor/stash/ID/equip/passives) and mark the run complete!
            bool inActiveFarmZone = FarmFallbackCoordinator.IsFarmModeActive &&
                string.Equals(LokiPoe.CurrentWorldArea.Id, FarmFallbackCoordinator.FarmTargetAreaId, StringComparison.OrdinalIgnoreCase);

            if (inActiveFarmZone &&
                (!_wrongZonePortalSw.IsRunning || _wrongZonePortalSw.ElapsedMilliseconds >= 15000) &&
                LokiPoe.InGameState.CanOpenTownPortal)
            {
                if (_farmLiveMonstersSeenInZone == 0 && LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                    .Any(m => m != null && m.IsValid && !m.IsDead && m.IsHostile && m.IsTargetable && !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m)))
                {
                    _farmLiveMonstersSeenInZone++;
                }

                int monstersRemaining = LokiPoe.InstanceInfo.MonstersRemaining;
                if (monstersRemaining > 0 && monstersRemaining < 255)
                    _farmSawPositiveMonstersRemaining = true;
                if (FarmFallbackCoordinator.EntryLevel <= 0 && LokiPoe.Me.Level > 0)
                    FarmFallbackCoordinator.SyncDedicatedFarmSettings(LokiPoe.Me.Level);
                bool leveledUp = ForbiddenRitesSettings.Instance.EnableDedicatedFarm
                    ? (LokiPoe.Me.Level >= ForbiddenRitesSettings.Instance.DedicatedFarmTargetLevel)
                    : (FarmFallbackCoordinator.EntryLevel > 0 && LokiPoe.Me.Level > FarmFallbackCoordinator.EntryLevel);
                float exploredRatio = (_farmGridAreaHash == currentHash && _farmInitialTargets.Count > 0)
                    ? (float)_farmInitialTargets.Count(pt => IsAlreadyVisited(pt, 55)) / _farmInitialTargets.Count
                    : 0f;
                // Only trust MonstersRemaining == 0 if the server actually reported >0 monsters remaining earlier in this zone
                // (some PoE2 campaign zones leave MonstersRemaining == 0 even while monsters are alive).
                bool zoneClearedByCount = _farmSawPositiveMonstersRemaining && monstersRemaining == 0 &&
                    ((_farmZoneSw.ElapsedMilliseconds >= 20000 && (exploredRatio >= 0.25f || _farmLiveMonstersSeenInZone > 0)) ||
                     _farmZoneSw.ElapsedMilliseconds >= 45000);
                bool emptyClearedZone = _farmZoneSw.ElapsedMilliseconds >= 45000 && _farmLiveMonstersSeenInZone == 0;
                float farmClearRatio = Math.Clamp(ForbiddenRitesSettings.Instance.FarmClearPercent, 50, 95) / 100f;
                bool hasNearbyFarmPoiOrLoot = LokiPoe.ObjectManager.Objects.Any(o =>
                    o != null && o.IsValid && o.Distance <= 105f &&
                    ((o is Chest ch && !ch.IsOpened && !ch.IsLocked && !ch.OpensOnDamage) ||
                     (o is Shrine sh && !sh.IsDeactivated && o.IsTargetable) ||
                     (o is WorldItem wi && wi.IsValid && LootAndInteractTask.ShouldPickUpItem(wi.Item, ForbiddenRitesSettings.Instance)) ||
                     (o.IsTargetable && o.Metadata != null &&
                      (o.Metadata.Contains("Monolith", StringComparison.OrdinalIgnoreCase) ||
                       o.Metadata.Contains("RitualRune", StringComparison.OrdinalIgnoreCase) ||
                       (o.Metadata.Contains("ExpeditionDetonator", StringComparison.OrdinalIgnoreCase) &&
                        !LootAndInteractTask.IsStateMachineActivated(o)) ||
                       (o.Metadata.Contains("Expedition2", StringComparison.OrdinalIgnoreCase) &&
                        !ExpeditionRuneshapeTask.IsRemnantCompletedOrBlacklisted(o.Id, o.Position) &&
                        !ExpeditionRuneshapeTask.IsRuneshapeBlockedByExpedition(o.Position, out _))))));
                if (!hasNearbyFarmPoiOrLoot &&
                    (leveledUp || zoneClearedByCount || emptyClearedZone || (exploredRatio >= farmClearRatio && (_visitedPositions.Count >= 35 || _farmZoneSw.ElapsedMilliseconds >= 110000))))
                {
                    bool hostileClose = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                        .Any(m => m != null && m.IsValid && !m.IsDead && m.IsHostile && m.IsTargetable && m.Distance <= 35f && !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m));
                    if (!hostileClose)
                    {
                        _wrongZonePortalSw.Restart();
                        bool instantClearedReentry = !leveledUp && (emptyClearedZone || (exploredRatio >= farmClearRatio &&
                            _farmZoneSw.ElapsedMilliseconds < 15000));
                        if (instantClearedReentry)
                        {
                            string curFarmId = FarmFallbackCoordinator.FarmTargetAreaId ?? string.Empty;
                            string nextFarmId = curFarmId.StartsWith("G2_", StringComparison.OrdinalIgnoreCase)
                                ? (string.Equals(curFarmId, "G2_9_2", StringComparison.OrdinalIgnoreCase) ? "G2_9_1" : "G2_9_2")
                                : (string.Equals(curFarmId, "G1_14", StringComparison.OrdinalIgnoreCase) ? "G1_13_1" : "G1_14");
                            Log.WarnFormat("[ZoneExplorerTask] Re-entered already-cleared farm instance '{0}' (explored {1:P0}, empty={2}, {3}ms). Switching farm zone to '{4}' without counting run!",
                                LokiPoe.CurrentWorldArea.Id, exploredRatio, emptyClearedZone, _farmZoneSw.ElapsedMilliseconds, nextFarmId);
                            FarmFallbackCoordinator.FarmTargetAreaId = nextFarmId;
                            FarmFallbackCoordinator.NeedFreshInstanceReset = true;
                        }
                        else
                        {
                            if (ForbiddenRitesSettings.Instance.EnableDedicatedFarm &&
                                !leveledUp &&
                                string.Equals(LokiPoe.CurrentWorldArea.Id, "G4_8b", StringComparison.OrdinalIgnoreCase))
                            {
                                var excavationExit = LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                                    .Where(t => t != null && t.IsValid && t.IsTargetable && !_visitedTransitions.Contains(t.Id) &&
                                                !IsBackwardTransition(t, LokiPoe.CurrentWorldArea) && !IsArrivalOriginTransition(t))
                                    .OrderBy(t => (t.Name ?? string.Empty).Contains("Excavation", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                                    .ThenBy(t => t.Distance)
                                    .FirstOrDefault();
                                if (excavationExit != null)
                                {
                                    Log.InfoFormat("[ZoneExplorerTask] Farm zone 'G4_8b' cleared ({0:P0}); taking transition '{1}' to The Excavation (G4_10).",
                                        exploredRatio, excavationExit.Name);
                                    if (await TryTakeAreaTransitionAsync(excavationExit, $"Farm transition '{excavationExit.Name}'"))
                                        return true;
                                }
                            }
                            string reason = leveledUp
                                ? "LEVEL UP reached"
                                : (zoneClearedByCount
                                    ? "MonstersRemaining == 0 (zone cleared)"
                                    : (emptyClearedZone ? "empty/already-cleared instance (0 monsters in 45s)" : "explored >= 85%"));
                            Log.InfoFormat("[ZoneExplorerTask] Farm zone '{0}' {1} (explored {2:P0}, remaining={3}). Portaling to Town (vendor/stash/passives/reset)!",
                                LokiPoe.CurrentWorldArea.Id, reason, exploredRatio, monstersRemaining);
                            FarmFallbackCoordinator.OnFarmRunCompleted(LokiPoe.Me.Level);
                        }
                        await OpenAndEnterTownPortalAsync(Log);
                        return true;
                    }
                }
            }

            // 0e. Endgame Map League Sub-Area Entry (Abyssal Depths / AbyssSubAreaTransition) & Sub-Area Return Exit:
            if (LokiPoe.CurrentWorldArea?.IsMap == true)
                _lastParentMapHashForSubArea = currentHash;

            if (LokiPoe.CurrentWorldArea?.IsMap == true && !HasCompletedSubAreaForMap(currentHash))
            {
                AtlasProgressionService.GetUncompletedMapContentObjectives(out _, out bool depthsObjectiveUncompleted);
                var depthsEntry = LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                    .Where(t => t != null && t.IsValid && t.IsTargetable &&
                                !_visitedTransitions.Contains(t.Id) &&
                                (((t.Metadata ?? string.Empty).Contains("AbyssSubAreaTransition", StringComparison.OrdinalIgnoreCase)) ||
                                 ((t.Name ?? string.Empty).Contains("Abyssal Depths", StringComparison.OrdinalIgnoreCase))))
                    .OrderBy(t => t.Distance)
                    .FirstOrDefault();

                if (depthsEntry != null)
                {
                    bool anyCloseHostile35 = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                        .Any(m => m != null && m.IsValid && m.IsAliveHostile && m.IsTargetable && !m.IsHidden &&
                                  m.Distance <= 35f && !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m) && !ForbiddenRitesRoutine.IsDamageImmune(m));
                    bool anyCloseLoot25 = LokiPoe.ObjectManager.GetObjectsByType<WorldItem>()
                        .Any(w => w != null && w.IsValid && w.IsTargetable && w.HasVisibleHighlightLabel && w.Distance <= 25f);

                    if (!anyCloseHostile35 && !anyCloseLoot25)
                    {
                        Vector2i tw = ExilePather.IsWalkable(depthsEntry.Position)
                            ? depthsEntry.Position
                            : ExilePather.FastWalkablePositionFor(depthsEntry.Position, 25, true);
                        if (tw != Vector2i.Zero && ExilePather.PathDistance(myPos, tw) < 1_000_000f)
                        {
                            if (depthsEntry.Distance <= 25f &&
                                TownVendorAndStashTask.ShouldDumpBackpackBeforeSubArea(currentHash, out int preUsedCells, out int preDumpCells, out int preDumpCount))
                            {
                                TownVendorAndStashTask.RequestPreSubAreaTownDump(currentHash, preUsedCells, preDumpCells, preDumpCount);
                                await Coroutine.Sleep(50);
                                return true;
                            }
                            uint parentHash = currentHash;
                            Log.InfoFormat("[ZoneExplorerTask] Entering Endgame '{0}' ({1}, dist={2:F1}, Slot9Uncompleted={3})...",
                                depthsEntry.Name, depthsEntry.Metadata, depthsEntry.Distance, depthsObjectiveUncompleted);
                            if (await TryTakeAreaTransitionAsync(depthsEntry, $"Endgame League Sub-Area '{depthsEntry.Name}'"))
                            {
                                if (!LokiPoe.IsInGame || LokiPoe.LocalData.AreaHash != parentHash)
                                    MarkSubAreaCompletedForMap(parentHash);
                                return true;
                            }
                        }
                    }
                }
            }
            else if (inEndgameLeagueSubArea && !LokiPoe.InGameState.TheGenesisTreeUi.IsOpened)
            {
                bool hasOpenedFinalTrove = LokiPoe.ObjectManager.GetObjectsByType<Chest>()
                    .Any(c => c != null && c.IsValid && c.IsOpened &&
                              (((c.Metadata ?? string.Empty).Contains("AbyssDepthsFinal", StringComparison.OrdinalIgnoreCase)) ||
                               ((c.Name ?? string.Empty).Contains("Abyssal Trove", StringComparison.OrdinalIgnoreCase))));
                if (hasOpenedFinalTrove)
                    _openedFinalAbyssTroveHashes.Add(currentHash);

                // Hive Fortress Collapse Escape: if inside a Hive Fortress and the collapse timer is active after waves clear,
                // immediately rush to the targetable exit AreaTransition.
                string curSubId = LokiPoe.CurrentWorldArea?.Id ?? string.Empty;
                string curSubName = LokiPoe.CurrentWorldArea?.Name ?? string.Empty;
                bool isHiveFortress = curSubId.Contains("Hive", StringComparison.OrdinalIgnoreCase) ||
                                      curSubName.Contains("Hive Fortress", StringComparison.OrdinalIgnoreCase);
                bool collapseTimerActive = false;
                try { collapseTimerActive = isHiveFortress && LokiPoe.InGameState.VisibleTimersUi.IsOpened; } catch { }
                if (collapseTimerActive)
                {
                    bool hiveHostileClose = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                        .Any(m => m != null && m.IsValid && !m.IsDead && m.IsHostile && m.IsTargetable && !m.IsHidden &&
                                  m.Distance <= 55f && !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m) && !ForbiddenRitesRoutine.IsDamageImmune(m));
                    if (!hiveHostileClose)
                    {
                        var hiveExit = LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                            .Where(t => t != null && t.IsValid && t.IsTargetable && !_visitedTransitions.Contains(t.Id))
                            .OrderBy(t => t.Distance)
                            .FirstOrDefault();
                        if (hiveExit != null)
                        {
                            Log.InfoFormat("[ZoneExplorerTask] Hive Fortress collapse timer active — rushing exit '{0}' @ {1}!",
                                hiveExit.Name, hiveExit.Position);
                            if (await TryTakeAreaTransitionAsync(hiveExit, $"Hive Fortress escape '{hiveExit.Name}'"))
                                return true;
                        }
                    }
                }

                // Never exit an Endgame League Sub-Area (e.g., Abyssal Depths) prematurely before full frontier exhaustion
                // OR after opening the final Abyssal Trove(s) at the end of the Depths!
                bool subAreaExplored = _frontierExhaustedForCurrentArea || _openedFinalAbyssTroveHashes.Contains(currentHash);
                if (subAreaExplored)
                {
                    bool subHostilesNear = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                        .Any(m => m != null && m.IsValid && !m.IsDead && m.IsHostile && m.IsTargetable && !m.IsHidden &&
                                  m.Distance <= 85f && !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m) && !ForbiddenRitesRoutine.IsDamageImmune(m));
                    bool subLootNear = LokiPoe.ObjectManager.GetObjectsByType<WorldItem>()
                        .Any(w => w != null && w.IsValid && w.IsTargetable && w.HasVisibleHighlightLabel && w.Distance <= 65f);
                    bool subChestNear = LokiPoe.ObjectManager.GetObjectsByType<Chest>()
                        .Any(c => c != null && c.IsValid && c.IsTargetable && !c.IsOpened && !c.IsLocked && !c.OpensOnDamage &&
                                  c.Distance <= 85f);
                    bool subTroveChestAnyDist = LokiPoe.ObjectManager.GetObjectsByType<Chest>()
                        .Any(c => c != null && c.IsValid && c.IsTargetable && !c.IsOpened && !c.IsLocked && !c.OpensOnDamage &&
                                  (((c.Metadata ?? string.Empty).Contains("Abyss", StringComparison.OrdinalIgnoreCase)) ||
                                   ((c.Name ?? string.Empty).Contains("Abyssal", StringComparison.OrdinalIgnoreCase))));
                    bool subWellNear = LokiPoe.ObjectManager.Objects
                        .Any(o => o != null && o.IsValid && o.IsTargetable && o.Distance <= 85f &&
                                  !LootAndInteractTask.IsStateMachineActivated(o) &&
                                  (((o.Metadata ?? string.Empty).Contains("WellOfSouls", StringComparison.OrdinalIgnoreCase)) ||
                                   ((o.Name ?? string.Empty).Contains("Well of Souls", StringComparison.OrdinalIgnoreCase))));

                    if (!subHostilesNear && !subLootNear && !subChestNear && !subTroveChestAnyDist && !subWellNear)
                    {
                        string subId = LokiPoe.CurrentWorldArea?.Id ?? string.Empty;
                        string subName = LokiPoe.CurrentWorldArea?.Name ?? string.Empty;
                        if (subId.Contains("Abyss_Depths", StringComparison.OrdinalIgnoreCase) ||
                            subName.Contains("Abyssal Depths", StringComparison.OrdinalIgnoreCase))
                        {
                            if (_lastParentMapHashForSubArea != 0)
                                MarkSubAreaCompletedForMap(_lastParentMapHashForSubArea);
                            Log.Info("[ZoneExplorerTask] Abyssal Depths cleared (troves opened, frontier exhausted) — casting Town Portal back to parent map!");
                            await OpenAndEnterTownPortalAsync(Log);
                            if (!LokiPoe.IsInGame || LokiPoe.LocalData.AreaHash != currentHash)
                                return true;
                        }

                        var returnExit = LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                            .Where(t => t != null && t.IsValid && t.IsTargetable && !_visitedTransitions.Contains(t.Id))
                            .OrderByDescending(t => _zoneEntryOrigin != Vector2i.Zero ? t.Position.Distance(_zoneEntryOrigin) : 0f)
                            .ThenBy(t => t.Distance)
                            .FirstOrDefault();

                        if (returnExit != null)
                        {
                            Log.InfoFormat("[ZoneExplorerTask] Endgame League Sub-Area '{0}' cleared — taking exit '{1}' @ {2} back to parent map.",
                                LokiPoe.CurrentWorldArea?.Name, returnExit.Name, returnExit.Position);
                            if (await TryTakeAreaTransitionAsync(returnExit, $"Sub-Area return exit '{returnExit.Name}'"))
                                return true;
                        }
                        else if (string.Equals(subId, "IncursionTemple", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(subName, "Atziri's Temple", StringComparison.OrdinalIgnoreCase))
                        {
                            NetworkObject portalExit = LokiPoe.ObjectManager.GetObjectsByType<Portal>()
                                .FirstOrDefault(p => p != null && p.IsValid && p.IsTargetable);
                            if (portalExit == null)
                            {
                                portalExit = LokiPoe.ObjectManager.Objects
                                    .FirstOrDefault(p =>
                                    {
                                        if (p == null || !p.IsValid || !p.IsTargetable)
                                            return false;
                                        if (p is Monster || p is Effect || p is Npc || p is WorldItem || p is Player || p is Chest)
                                            return false;
                                        string n = p.Name ?? string.Empty;
                                        string m = p.Metadata ?? string.Empty;
                                        return n.Contains("Vaal Ruins", StringComparison.OrdinalIgnoreCase) ||
                                               m.Contains("HubTransition", StringComparison.OrdinalIgnoreCase) ||
                                               m.Contains("IncursionHub", StringComparison.OrdinalIgnoreCase);
                                    });
                            }
                            if (portalExit != null)
                            {
                                if (portalExit.Distance > 25f)
                                {
                                    Vector2i pDest = ExilePather.IsWalkable(portalExit.Position)
                                        ? portalExit.Position
                                        : ExilePather.FastWalkablePositionFor(portalExit.Position, 25, true);
                                    if (pDest == Vector2i.Zero) pDest = portalExit.Position;
                                    PlayerMoverManager.Current?.MoveTowards(pDest);
                                    await Coroutine.Sleep(100);
                                    return true;
                                }
                                Log.InfoFormat("[ZoneExplorerTask] IncursionTemple cleared — taking return portal '{0}' (Type={1}) @ {2}.",
                                    portalExit.Name, portalExit.GetType().Name, portalExit.Position);
                                await Coroutines.FinishCurrentAction(true);
                                await Coroutines.InteractWith(portalExit, false);
                                for (int w = 0; w < 8; w++)
                                {
                                    await Coroutine.Sleep(250);
                                    if (!LokiPoe.IsInGame || LokiPoe.StateManager.IsAreaLoadingStateActive || LokiPoe.LocalData.AreaHash != currentHash)
                                        break;
                                }
                                return true;
                            }

                            Vector2i exitWalkTarget = Vector2i.Zero;
                            try
                            {
                                var entranceIcon = LokiPoe.InstanceInfo.MinimapIcons?
                                    .FirstOrDefault(i => i != null && i.MinimapIcon != null &&
                                                         i.LastSeenPosition != Vector2i.Zero &&
                                                         string.Equals(i.MinimapIcon.Name, "Entrance", StringComparison.OrdinalIgnoreCase));
                                if (entranceIcon != null)
                                    exitWalkTarget = entranceIcon.LastSeenPosition;
                            }
                            catch { }
                            if (exitWalkTarget == Vector2i.Zero)
                                exitWalkTarget = _zoneEntryOrigin;

                            if (exitWalkTarget != Vector2i.Zero && myPos.Distance(exitWalkTarget) > 35f && PlayerMoverManager.Current != null)
                            {
                                Vector2i originWalk = ExilePather.IsWalkable(exitWalkTarget)
                                    ? exitWalkTarget
                                    : ExilePather.FastWalkablePositionFor(exitWalkTarget, 35, true);
                                if (originWalk != Vector2i.Zero && originWalk.Distance(myPos) > 15f)
                                {
                                    Log.InfoFormat("[ZoneExplorerTask] IncursionTemple cleared — walking back toward Entrance/origin {0} (dist={1:F0}) to find Vaal Ruins exit...",
                                        originWalk, originWalk.Distance(myPos));
                                    PlayerMoverManager.Current.MoveTowards(originWalk);
                                    await Coroutine.Sleep(150);
                                    return true;
                                }
                            }
                        }
                    }
                }
            }

            // 1. If a main forward campaign exit AreaTransition (e.g. 'The Grelwood' in Clearfell) is visible, take it once the zone is explored (or immediately if RushObjectives is enabled)!
            if (ForbiddenRitesSettings.Instance.TakeAreaTransitionsWhenExplored && !inActiveFarmZone)
            {
                bool isEndgameMap = LokiPoe.CurrentWorldArea?.IsMap == true;
                bool rush = ForbiddenRitesSettings.Instance.RushObjectives && !isEndgameMap;

                string curAreaId = LokiPoe.CurrentWorldArea?.Id?.ToLowerInvariant() ?? "";
                string curAreaName = LokiPoe.CurrentWorldArea?.Name?.ToLowerInvariant() ?? "";

                // Decision 5: Dynamic Cemetery of the Eternals (G1_7) progression (strictly gated off in Endgame Maps):
                // Mausoleum of the Praetor (G1_8) -> Tomb of the Consort (G1_9) -> Memorial Gate / Lachlann (G1_7)
                bool isCemetery = !isEndgameMap && (curAreaId.Contains("g1_7") || curAreaName.Contains("cemetery"));
                if (isCemetery)
                {
                    Poe2CampaignSpeedrunRouter.GetCemeteryProgressionStage(
                        out bool needMausoleum, out bool needTomb, out bool readyForMemorialGate);
                    string cemKey = $"{needMausoleum}:{needTomb}:{readyForMemorialGate}";
                    if (!string.Equals(_lastCemeteryStageKey, cemKey, StringComparison.Ordinal))
                    {
                        _lastCemeteryStageKey = cemKey;
                        _visitedTransitions.Clear();
                        _transitionAttempts.Clear();
                        _blacklistedForwardLandmarks.Clear();
                        _zoneLandmarks.Clear();
                        var rescannedCem = Poe2RadarLandmarkScanner.ScanCurrentZoneLandmarks(_zoneEntryOrigin)
                            .Where(l => l != null &&
                                        !(l.Category == Poe2RadarLandmarkScanner.LandmarkCategory.ForwardExit &&
                                          Poe2CampaignSpeedrunRouter.IsAreaBehindSpeedrunTarget(l.Label)))
                            .ToList();
                        _zoneLandmarks.AddRange(rescannedCem);
                    }

                    if (needMausoleum || needTomb)
                    {
                        string subKeyword1 = needMausoleum ? "Mausoleum" : "Tomb";
                        string subKeyword2 = needMausoleum ? "Praetor" : "Consort";
                        string subMeta = needMausoleum ? "g1_8" : "g1_9";

                        var subDoor = LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                            .FirstOrDefault(t => t != null && t.IsValid && t.IsTargetable &&
                                                (t.Name.Contains(subKeyword1, StringComparison.OrdinalIgnoreCase) ||
                                                 t.Name.Contains(subKeyword2, StringComparison.OrdinalIgnoreCase) ||
                                                 t.Metadata.Contains(subMeta, StringComparison.OrdinalIgnoreCase)));
                        if (subDoor != null)
                        {
                            if (await TryTakeAreaTransitionAsync(subDoor, $"Cemetery progression '{subDoor.Name}'"))
                                return true;
                        }

                        var subLm = _zoneLandmarks
                            .Where(l => !IsLandmarkSuppressed(l.WalkablePosition))
                            .FirstOrDefault(l => l.Label.Contains(subKeyword1, StringComparison.OrdinalIgnoreCase) ||
                                                 l.Label.Contains(subKeyword2, StringComparison.OrdinalIgnoreCase));
                        if (subLm != null && myPos.Distance(subLm.WalkablePosition) > 18f && PlayerMoverManager.Current != null)
                        {
                            _activeForwardLandmarkPos = subLm.WalkablePosition;
                            if (PlayerMoverManager.Current.MoveTowards(subLm.WalkablePosition))
                            {
                                await Coroutine.Sleep(40);
                                return true;
                            }
                        }
                    }
                    else if (readyForMemorialGate)
                    {
                        var memorialDoor = LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                            .FirstOrDefault(t => t != null && t.IsValid && t.IsTargetable &&
                                                (t.Name.Contains("Memorial", StringComparison.OrdinalIgnoreCase) ||
                                                 t.Name.Contains("Hunting Grounds", StringComparison.OrdinalIgnoreCase) ||
                                                 t.Name.Contains("Arena", StringComparison.OrdinalIgnoreCase) ||
                                                 t.Metadata.Contains("g1_11", StringComparison.OrdinalIgnoreCase) ||
                                                 t.Metadata.Contains("MemorialGate", StringComparison.OrdinalIgnoreCase)));

                        if (memorialDoor != null)
                        {
                            if (memorialDoor.Distance > 18f)
                            {
                                PlayerMoverManager.Current?.MoveTowards(memorialDoor.Position);
                                await Coroutine.Sleep(40);
                                return true;
                            }
                            Log.InfoFormat("[ZoneExplorerTask] Taking Memorial Gate transition '{0}' to Lachlann / Hunting Grounds!", memorialDoor.Name);
                            await Coroutines.InteractWith(memorialDoor, false);
                            await Coroutine.Sleep(800);
                            return true;
                        }

                        var arenaLm = _zoneLandmarks
                            .Where(l => !IsLandmarkSuppressed(l.WalkablePosition))
                            .FirstOrDefault(l => l.Label.Contains("Arena", StringComparison.OrdinalIgnoreCase) ||
                                                l.Label.Contains("Hunting Grounds", StringComparison.OrdinalIgnoreCase) ||
                                                l.Label.Contains("Memorial", StringComparison.OrdinalIgnoreCase));
                        if (arenaLm != null && myPos.Distance(arenaLm.WalkablePosition) > 18f && PlayerMoverManager.Current != null)
                        {
                            _activeForwardLandmarkPos = arenaLm.WalkablePosition;
                            if (PlayerMoverManager.Current.MoveTowards(arenaLm.WalkablePosition))
                            {
                                await Coroutine.Sleep(40);
                                return true;
                            }
                        }
                    }
                }

                // Decision 5: In The Red Vale (g1_5), ONLY exit once Runed Spikes / Girdles are obtained (or quest advances to Tree of Souls) — never in Endgame Maps!
                bool isRedVale = !isEndgameMap && (curAreaId.Contains("g1_5") || curAreaName.Contains("red vale"));
                if (isRedVale)
                {
                    bool hasSpikesOrGirdles = false;
                    try
                    {
                        var inv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main);
                        hasSpikesOrGirdles = inv?.Items?.Any(i => i != null &&
                            (i.Name.Contains("Runed", StringComparison.OrdinalIgnoreCase) ||
                             i.Name.Contains("Spike", StringComparison.OrdinalIgnoreCase) ||
                             i.Name.Contains("Girdle", StringComparison.OrdinalIgnoreCase))) ?? false;
                    }
                    catch { }

                    bool questReadyForGrelwood = Poe2CampaignSpeedrunRouter.GetActiveQuestTrackerTexts().Any(q =>
                        q.Contains("Tree of Souls", StringComparison.OrdinalIgnoreCase) ||
                        q.Contains("Runic Seal", StringComparison.OrdinalIgnoreCase) ||
                        q.Contains("Pierce", StringComparison.OrdinalIgnoreCase));
                    bool shouldExitRedVale = hasSpikesOrGirdles || questReadyForGrelwood || (_waypoints.Count == 0 && _visitedPositions.Count >= 28);

                    if (shouldExitRedVale && !activeBossNearby)
                    {
                        // Decision 5: Hybrid Instant Fast-Exit (local Waypoint <= 120f else instant Town Portal; never walk back across Red Vale!)
                        if (await TryHybridFastExitZoneAsync("G1_4", "Red Vale completed"))
                            return true;

                        var grelwoodDoor = LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                            .FirstOrDefault(t => t != null && t.IsValid && t.IsTargetable &&
                                                (t.Name.Contains("Grelwood", StringComparison.OrdinalIgnoreCase) ||
                                                 t.Metadata.Contains("g1_4", StringComparison.OrdinalIgnoreCase) ||
                                                 t.Metadata.Contains("redvale_transition", StringComparison.OrdinalIgnoreCase)));
                        if (grelwoodDoor != null)
                        {
                            if (await TryTakeAreaTransitionAsync(grelwoodDoor, "Red Vale -> Grelwood fallback exit"))
                                return true;
                        }
                    }
                }

                // Decision 5: In Mausoleum of the Praetor (g1_8), hybrid fast-exit immediately once Draven / key objective is complete (campaign only)!
                bool isMausoleum = !isEndgameMap && (curAreaId.Equals("g1_8", StringComparison.OrdinalIgnoreCase) || curAreaName.Contains("mausoleum of the praetor"));
                if (isMausoleum && !activeBossNearby)
                {
                    Poe2CampaignSpeedrunRouter.GetCemeteryProgressionStage(out bool needMausoleumHere, out _, out _);
                    if (!needMausoleumHere)
                    {
                        Poe2CampaignSpeedrunRouter.MarkCemeterySubZoneCompleted("G1_8");
                        if (await TryHybridFastExitZoneAsync("G1_7", "Mausoleum of the Praetor completed"))
                            return true;

                        var cemeteryDoor = LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                            .FirstOrDefault(t => t != null && t.IsValid && t.IsTargetable &&
                                                (t.Name.Contains("Cemetery", StringComparison.OrdinalIgnoreCase) ||
                                                 t.Metadata.Contains("g1_7", StringComparison.OrdinalIgnoreCase) ||
                                                 t.Metadata.Contains("Graveyard", StringComparison.OrdinalIgnoreCase)));
                        if (cemeteryDoor != null && await TryTakeAreaTransitionAsync(cemeteryDoor, "Mausoleum -> Cemetery fallback exit"))
                            return true;
                    }
                }

                // Decision 5: In Tomb of the Consort (g1_9), hybrid fast-exit immediately once Asinia / key objective is complete (campaign only)!
                bool isTomb = !isEndgameMap && (curAreaId.Equals("g1_9", StringComparison.OrdinalIgnoreCase) || curAreaName.Contains("tomb of the consort"));
                if (isTomb && !activeBossNearby)
                {
                    Poe2CampaignSpeedrunRouter.GetCemeteryProgressionStage(out _, out bool needTombHere, out _);
                    bool unopenedHauntedChestNearby = LokiPoe.ObjectManager.GetObjectsByType<Chest>()
                        .Any(c => c != null && c.IsValid && c.IsTargetable && !c.IsOpened && !c.IsLocked && c.Distance <= 65f &&
                                  (c.Name ?? string.Empty).Contains("Haunted", StringComparison.OrdinalIgnoreCase));
                    if (!needTombHere && !unopenedHauntedChestNearby)
                    {
                        Poe2CampaignSpeedrunRouter.MarkCemeterySubZoneCompleted("G1_9");
                        if (await TryHybridFastExitZoneAsync("G1_7", "Tomb of the Consort completed"))
                            return true;

                        var cemeteryDoor = LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                            .FirstOrDefault(t => t != null && t.IsValid && t.IsTargetable &&
                                                (t.Name.Contains("Cemetery", StringComparison.OrdinalIgnoreCase) ||
                                                 t.Metadata.Contains("g1_7", StringComparison.OrdinalIgnoreCase) ||
                                                 t.Metadata.Contains("Graveyard", StringComparison.OrdinalIgnoreCase)));
                        if (cemeteryDoor != null && await TryTakeAreaTransitionAsync(cemeteryDoor, "Tomb -> Cemetery fallback exit"))
                            return true;
                    }
                }

                // In Blighted Crypt (g5_8_2), hybrid fast-exit back to The Hallowed Tombs (G5_8_1) once quest moves to Gardens of Cecilia.
                if (curAreaId.Equals("g5_8_2", StringComparison.OrdinalIgnoreCase) && !activeBossNearby &&
                    Poe2CampaignSpeedrunRouter.IsCompletedDeadEndSideZone("G5_8_2", null, null, null))
                {
                    if (await TryHybridFastExitZoneAsync("G5_8_1", "Blighted Crypt completed"))
                        return true;
                }

                bool isGrimTangle = !isEndgameMap && (curAreaId.Contains("g1_6") || curAreaName.Contains("grim tangle"));

                if (isGrimTangle)
                {
                    // In The Grim Tangle, only return to The Grelwood IF we do NOT have Runed Spikes and have NOT completed Red Vale!
                    bool hasSpikesOrDone = false;
                    try
                    {
                        var inv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main);
                        hasSpikesOrDone = inv?.Items?.Any(i => i != null &&
                            (i.Name.Contains("Runed", StringComparison.OrdinalIgnoreCase) ||
                             i.Name.Contains("Spike", StringComparison.OrdinalIgnoreCase))) ?? false;
                    }
                    catch { }

                    // Quest items (Runed Spikes) live in PoE2's separate quest inventory and are consumed on
                    // completion, so the Main-inventory check alone is never true after the quest -> endless
                    // Grim Tangle <-> Grelwood <-> Red Vale ping-pong (seen live 2026-11-10 21:00).
                    // Only bounce back once per session, and never if The Red Vale was already visited this session.
                    if (_visitedRedValeThisSession || _grimTangleBounceCount >= 1)
                        hasSpikesOrDone = true;

                    if (!hasSpikesOrDone)
                    {
                        // Check if living roots forward are impassable ("The roots are impassable for now")
                        // until The Red Vale is completed. Fast travel via Waypoint or return door back to The Grelwood!
                        var wp = LokiPoe.ObjectManager.Objects.FirstOrDefault(o => o != null && o.IsValid && o.Name.Contains("Waypoint", StringComparison.OrdinalIgnoreCase));
                        if (wp != null && wp.Distance <= 60f)
                        {
                            if (wp.Distance > 16f)
                            {
                                PlayerMoverManager.Current?.MoveTowards(wp.Position);
                                await Coroutine.Sleep(40);
                                return true;
                            }

                            Log.InfoFormat("[ZoneExplorerTask] Interacting with Waypoint at {0} to travel to The Grelwood!", wp.Position);
                            _grimTangleBounceCount++;
                            await Coroutines.InteractWith(wp, false);
                            await Coroutine.Sleep(600);
                            return true;
                        }

                        var backToGrelwood = LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                            .FirstOrDefault(t => t != null && t.IsValid && t.IsTargetable &&
                                                (t.Name.Contains("Grelwood", StringComparison.OrdinalIgnoreCase) ||
                                                 t.Metadata.Contains("IntroArea", StringComparison.OrdinalIgnoreCase)));

                        if (backToGrelwood != null && backToGrelwood.Distance <= 60f)
                        {
                            if (backToGrelwood.Distance > 18f)
                            {
                                PlayerMoverManager.Current?.MoveTowards(backToGrelwood.Position);
                                await Coroutine.Sleep(40);
                                return true;
                            }
                            Log.Info("[ZoneExplorerTask] Grim Tangle living roots are impassable. Taking door back to The Grelwood to complete The Red Vale!");
                            _grimTangleBounceCount++;
                            await Coroutines.InteractWith(backToGrelwood, false);
                            await Coroutine.Sleep(800);
                            return true;
                        }
                    }
                }

                // Ensure all required Quest/Boss & Permanent Bonus landmarks (or all side landmarks when !rush) have been visited first
                var activeQuestTextsForGate = Poe2CampaignSpeedrunRouter.GetActiveQuestTrackerTexts();
                string primaryLmForGate = Poe2CampaignSpeedrunRouter.GetCurrentSpeedrunTarget()?.PrimaryLandmark;
                bool allQuestLandmarksVisited = _zoneLandmarks
                    .Where(l => l.Category == Poe2RadarLandmarkScanner.LandmarkCategory.QuestOrBossBonus ||
                                (!rush && l.Category == Poe2RadarLandmarkScanner.LandmarkCategory.OptionalOrSide))
                    .Where(l => !rush || IsRequiredQuestOrPermanentBonusLandmark(l.Label, activeQuestTextsForGate, primaryLmForGate))
                    .All(l => IsQuestOrBossLandmarkVisited(l, 55));

                bool hasKnownForwardExit = !isEndgameMap && _zoneLandmarks.Any(l => l.Category == Poe2RadarLandmarkScanner.LandmarkCategory.ForwardExit);
                bool hasAdjacentForwardTransition = !isEndgameMap && LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                    .Any(t => t != null && t.IsValid && t.IsTargetable && t.Distance <= 95f &&
                              !_visitedTransitions.Contains(t.Id) &&
                              !IsArrivalOriginTransition(t) &&
                              !IsBackwardTransition(t, LokiPoe.CurrentWorldArea));

                bool isLeagueSubArea = AtlasProgressionService.IsEndgameLeagueSubArea(LokiPoe.CurrentWorldArea);
                int mapMonstersRemaining = -1;
                if (isEndgameMap || isLeagueSubArea)
                {
                    AtlasProgressionService.TryParseMonstersRemaining(out mapMonstersRemaining);
                }

                bool subAreaStillHasContent = isLeagueSubArea &&
                    (LokiPoe.ObjectManager.GetObjectsByType<Monster>().Any(m =>
                        m != null && m.IsValid && !m.IsDead && m.IsHostile && m.Distance <= 95f &&
                        !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m) && !ForbiddenRitesRoutine.IsDamageImmune(m)) ||
                     LokiPoe.ObjectManager.GetObjectsByType<Chest>().Any(c =>
                        c != null && c.IsValid && c.IsTargetable && !c.IsOpened && !c.IsLocked && c.Distance <= 95f) ||
                     LokiPoe.ObjectManager.GetObjectsByType<WorldItem>().Any(w =>
                        w != null && w.IsValid && w.IsTargetable && w.HasVisibleHighlightLabel && w.Distance <= 65f) ||
                     (LokiPoe.ObjectManager.WellOfSouls != null && LokiPoe.ObjectManager.WellOfSouls.IsValid &&
                      LokiPoe.ObjectManager.WellOfSouls.IsTargetable && LokiPoe.ObjectManager.WellOfSouls.Distance <= 95f &&
                      !LootAndInteractTask.IsStateMachineActivated(LokiPoe.ObjectManager.WellOfSouls)));

                // In Endgame Maps, delay sub-area / Boss Arena AreaTransition entry until _waypoints.Count <= 10 || MonstersRemaining <= 25.
                // In Endgame League Sub-Areas (Abyssal Depths), require full clear (_waypoints.Count == 0 or <=2 with 0 monsters) and no nearby chests/loot/WellOfSouls before taking exit!
                bool isZoneExplored = isLeagueSubArea
                    ? (!subAreaStillHasContent && (_waypoints.Count == 0 || (mapMonstersRemaining == 0 && _waypoints.Count <= 2)))
                    : (isEndgameMap
                        ? (_waypoints.Count <= 10 || (mapMonstersRemaining >= 0 && mapMonstersRemaining <= 25))
                        : (rush || (allQuestLandmarksVisited && (hasAdjacentForwardTransition || hasKnownForwardExit || _waypoints.Count <= 10))));
                if (isZoneExplored)
                {
                    Vector2i pathStart = ExilePather.IsWalkable(myPos) ? myPos : ExilePather.FastWalkablePositionFor(myPos, 25, true);
                    if (pathStart == Vector2i.Zero) pathStart = myPos;

                    var mainForwardTransition = (isEndgameMap && AtlasProgressionService.IsBossRushSprintActive())
                        ? null
                        : LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                        .Where(t => t != null && t.IsValid && t.IsTargetable &&
                                    !_visitedTransitions.Contains(t.Id) &&
                                    !IsArrivalOriginTransition(t) &&
                                    !IsBackwardTransition(t, LokiPoe.CurrentWorldArea) &&
                                    !(t.Destination != null && !string.IsNullOrEmpty(t.Destination.Id) &&
                                      Poe2CampaignSpeedrunRouter.IsDeadEndSideZone(t.Destination.Id) &&
                                      Poe2CampaignSpeedrunRouter.IsCompletedDeadEndSideZone(t.Destination.Id, null, null, null)) &&
                                    !(rush && t.TransitionType == TransitionTypes.Local &&
                                      (string.Equals(t.Name, "Stairs", StringComparison.OrdinalIgnoreCase) ||
                                       (string.Equals(LokiPoe.CurrentWorldArea?.Id, "G3_14", StringComparison.OrdinalIgnoreCase) &&
                                        (t.Name ?? string.Empty).Contains("Door", StringComparison.OrdinalIgnoreCase))) &&
                                      !string.Equals(LokiPoe.CurrentWorldArea?.Id, "G3_12", StringComparison.OrdinalIgnoreCase) &&
                                      _zoneLandmarks.Any(l => l.Category == Poe2RadarLandmarkScanner.LandmarkCategory.ForwardExit && !Poe2CampaignSpeedrunRouter.IsAreaBehindSpeedrunTarget(l.Label))) &&
                                    (!TrialOfChaosTask.IsActivelySeekingTempleOfChaos() ||
                                     !string.Equals(LokiPoe.CurrentWorldArea?.Id, "G3_5", StringComparison.OrdinalIgnoreCase) ||
                                     (t.Name ?? string.Empty).Contains("Temple of Chaos", StringComparison.OrdinalIgnoreCase) ||
                                     (!_zoneLandmarks.Any(l => (l.Label ?? string.Empty).Contains("Temple of Chaos", StringComparison.OrdinalIgnoreCase)) &&
                                      !LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>().Any(x => x != null && x.IsValid && x.IsTargetable && (x.Name ?? string.Empty).Contains("Temple of Chaos", StringComparison.OrdinalIgnoreCase)))) &&
                                    (!(t.Name ?? string.Empty).Contains("Temple of Chaos", StringComparison.OrdinalIgnoreCase) ||
                                     TrialOfChaosTask.IsActivelySeekingTempleOfChaos()))
                        .Where(t =>
                        {
                            Vector2i tw = ExilePather.IsWalkable(t.Position) ? t.Position : ExilePather.FastWalkablePositionFor(t.Position, 25, true);
                            return tw != Vector2i.Zero && ExilePather.PathDistance(pathStart, tw) < 1_000_000f;
                        })
                        .OrderBy(t => IsOptionalSideAreaTransition(t) ? 1 : 0)
                        .ThenByDescending(t => GetCampaignTransitionPriority(t, LokiPoe.CurrentWorldArea))
                        .ThenBy(t => t.Distance)
                        .FirstOrDefault();

                    uint curTransHash = LokiPoe.LocalData.AreaHash;
                    if (_lastForwardTransitionAreaHash != curTransHash)
                    {
                        _lastForwardTransitionAreaHash = curTransHash;
                        _lastForwardTransitionPos = Vector2i.Zero;
                        _lastForwardTransitionId = 0;
                    }

                    if (mainForwardTransition != null)
                    {
                        _lastForwardTransitionPos = mainForwardTransition.Position;
                        _lastForwardTransitionId = mainForwardTransition.Id;
                        if (await TryTakeAreaTransitionAsync(mainForwardTransition, $"forward campaign AreaTransition '{mainForwardTransition.Name}' (RushObjectives={rush})"))
                            return true;
                    }
                    else if (_lastForwardTransitionPos != Vector2i.Zero &&
                             !_visitedTransitions.Contains(_lastForwardTransitionId) &&
                             myPos.Distance(_lastForwardTransitionPos) > 18f)
                    {
                        Vector2i cachedWalk = ExilePather.IsWalkable(_lastForwardTransitionPos)
                            ? _lastForwardTransitionPos
                            : ExilePather.FastWalkablePositionFor(_lastForwardTransitionPos, 25, true);
                        if (cachedWalk != Vector2i.Zero && ExilePather.PathDistance(pathStart, cachedWalk) < 1_000_000f &&
                            PlayerMoverManager.Current != null && PlayerMoverManager.Current.MoveTowards(cachedWalk))
                        {
                            await Coroutine.Sleep(40);
                            return true;
                        }
                        _lastForwardTransitionPos = Vector2i.Zero;
                    }

                    // If the AreaTransition entity is still outside the 150-unit network bubble, march directly to the
                    // pre-discovered POE2Radar ForwardExit landmark coordinate so the transition wakes up!
                    var nearbyNonForwardTransitions = LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                        .Where(t => t != null && t.IsValid &&
                                    (_visitedTransitions.Contains(t.Id) ||
                                     IsBackwardTransition(t, LokiPoe.CurrentWorldArea) ||
                                     (t.Destination != null && !string.IsNullOrEmpty(t.Destination.Id) &&
                                      Poe2CampaignSpeedrunRouter.IsDeadEndSideZone(t.Destination.Id) &&
                                      Poe2CampaignSpeedrunRouter.IsCompletedDeadEndSideZone(t.Destination.Id, null, null, null))))
                        .ToList();

                    var nearbyLockedTransitions = LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                        .Where(t => t != null && t.IsValid && !t.IsTargetable && t.Distance <= 120f)
                        .ToList();

                    bool hasDarknessBlocker = !isEndgameMap && LokiPoe.ObjectManager.Objects
                        .Any(o => o != null && o.IsValid && !o.IsTargetable &&
                                  (o.Metadata ?? string.Empty).Contains("DarknessBlocker", StringComparison.OrdinalIgnoreCase));

                    bool sioraAliveInP12 = string.Equals(LokiPoe.CurrentWorldArea?.Id, "P1_2", StringComparison.OrdinalIgnoreCase) &&
                        (string.Equals(Poe2CampaignSpeedrunRouter.GetCurrentSpeedrunTarget()?.AreaId, "P1_2", StringComparison.OrdinalIgnoreCase) ||
                         LokiPoe.ObjectManager.GetObjectsByType<Monster>().Any(m => m != null && m.IsValid && !m.IsDead && (m.Name ?? string.Empty).Contains("Siora", StringComparison.OrdinalIgnoreCase)));
                    bool stonesOfSerleAlreadyDone = string.Equals(LokiPoe.CurrentWorldArea?.Id, "P1_1", StringComparison.OrdinalIgnoreCase) &&
                        IsP12StonesOfSerleComplete();
                    bool wolvenholdAlreadyDone = false;
                    if (string.Equals(LokiPoe.CurrentWorldArea?.Id, "P1_4", StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            var qStates = LokiPoe.InGameState.GetCurrentQuestStates();
                            if (qStates != null && qStates.TryGetValue("InterludePart1", out var p1State) && p1State.Value != null)
                            {
                                int id = p1State.Value.Id;
                                string txt = p1State.Value.QuestStateText ?? string.Empty;
                                if (id == 5 || txt.Contains("Holten Estate", StringComparison.OrdinalIgnoreCase))
                                    wolvenholdAlreadyDone = true;
                            }
                        }
                        catch { }
                    }

                    bool sacrificialHeartPending = string.Equals(LokiPoe.CurrentWorldArea?.Id, "G3_16", StringComparison.OrdinalIgnoreCase) &&
                        (LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items?.Any(i => i != null && i.IsValid && (i.Name ?? "").Contains("Sacrificial Heart", StringComparison.OrdinalIgnoreCase)) == true);

                    var activeQuestTexts = Poe2CampaignSpeedrunRouter.GetActiveQuestTrackerTexts();
                    string primaryLm = Poe2CampaignSpeedrunRouter.GetCurrentSpeedrunTarget()?.PrimaryLandmark;

                    var eligibleForwardExits = _zoneLandmarks
                        .Where(l => l.Category == Poe2RadarLandmarkScanner.LandmarkCategory.ForwardExit)
                        .Where(l => !Poe2CampaignSpeedrunRouter.IsAreaBehindSpeedrunTarget(l.Label))
                        .Where(l => !(hasDarknessBlocker && (l.Label ?? string.Empty).Contains("Forest 1 of 2", StringComparison.OrdinalIgnoreCase)))
                        .Where(l => !(sioraAliveInP12 && (l.Label ?? string.Empty).Contains("Farmlands", StringComparison.OrdinalIgnoreCase)))
                        .Where(l => !(stonesOfSerleAlreadyDone && (l.Label ?? string.Empty).Contains("Stones of Serle", StringComparison.OrdinalIgnoreCase)))
                        .Where(l => !(wolvenholdAlreadyDone && ((l.Label ?? string.Empty).Contains("Wolvenhold", StringComparison.OrdinalIgnoreCase) || (l.Label ?? string.Empty).Contains("Woven", StringComparison.OrdinalIgnoreCase))))
                        .Where(l => !(sacrificialHeartPending && (l.Label ?? string.Empty).Contains("Black Chambers", StringComparison.OrdinalIgnoreCase)))
                        .Where(l => myPos.Distance(l.WalkablePosition) > 28f)
                        .Where(l => !IsLandmarkSuppressed(l.WalkablePosition))
                        .Where(l => !nearbyNonForwardTransitions.Any(t => t.Position.Distance(l.WalkablePosition) <= 45f))
                        .Where(l => !nearbyLockedTransitions.Any(t => t.Position.Distance(l.WalkablePosition) <= 60f))
                        .Where(l => !((l.Label ?? string.Empty).Contains("Arena", StringComparison.OrdinalIgnoreCase) &&
                                      LokiPoe.ObjectManager.GetObjectsByType<TriggerableBlockage>()
                                          .Any(b => b != null && b.IsValid && !b.IsOpened &&
                                                    (b.Metadata ?? string.Empty).Contains("BossForceFieldDoor", StringComparison.OrdinalIgnoreCase) &&
                                                    b.Position.Distance(l.WalkablePosition) <= 60f)))
                        .OrderByDescending(l => GetCampaignLandmarkPriority(l.Label, LokiPoe.CurrentWorldArea))
                        .ThenBy(l => myPos.Distance(l.WalkablePosition))
                        .ToList();

                    var eligibleQuestOrBonus = _zoneLandmarks
                        .Where(l => l.Category == Poe2RadarLandmarkScanner.LandmarkCategory.QuestOrBossBonus)
                        .Where(l => !(l.Label ?? string.Empty).Contains("Waypoint", StringComparison.OrdinalIgnoreCase) &&
                                    !(l.Label ?? string.Empty).Contains("Checkpoint", StringComparison.OrdinalIgnoreCase))
                        .Where(l => myPos.Distance(l.WalkablePosition) > 32f)
                        .Where(l => !IsQuestOrBossLandmarkVisited(l, 45))
                        .Where(l => !IsLandmarkSuppressed(l.WalkablePosition))
                        .Where(l => !nearbyLockedTransitions.Any(t => t.Position.Distance(l.WalkablePosition) <= 60f))
                        .Where(l => !((l.Label ?? string.Empty).Contains("Arena", StringComparison.OrdinalIgnoreCase) &&
                                      LokiPoe.ObjectManager.GetObjectsByType<TriggerableBlockage>()
                                          .Any(b => b != null && b.IsValid && !b.IsOpened &&
                                                    (b.Metadata ?? string.Empty).Contains("BossForceFieldDoor", StringComparison.OrdinalIgnoreCase) &&
                                                    b.Position.Distance(l.WalkablePosition) <= 60f)))
                        .OrderByDescending(l => GetCampaignLandmarkPriority(l.Label, LokiPoe.CurrentWorldArea))
                        .ThenBy(l => myPos.Distance(l.WalkablePosition))
                        .ToList();

                    var forwardLandmark = SelectCampaignObjectiveLandmark(
                        eligibleQuestOrBonus,
                        eligibleForwardExits,
                        rush,
                        activeQuestTexts,
                        primaryLm);

                    if (forwardLandmark != null)
                    {
                        _inZoneArrivalOrigins.RemoveAll(o => o.Distance(forwardLandmark.WalkablePosition) <= 75f);
                    }

                    if (forwardLandmark != null && PlayerMoverManager.Current != null)
                    {
                        float lmDist = myPos.Distance(forwardLandmark.WalkablePosition);
                        // If CombatTask/LootTask preempted ZoneExplorerTask for >1.5s, don't count combat/looting time as landmark-stuck time!
                        if (_forwardLandmarkTickGapSw.IsRunning && _forwardLandmarkTickGapSw.ElapsedMilliseconds > 1500)
                        {
                            _forwardLandmarkBestDist = lmDist;
                            _forwardLandmarkSw.Restart();
                        }
                        _forwardLandmarkTickGapSw.Restart();

                        if (_activeForwardLandmarkPos != forwardLandmark.WalkablePosition)
                        {
                            _activeForwardLandmarkPos = forwardLandmark.WalkablePosition;
                            _forwardLandmarkBestDist = lmDist;
                            _forwardLandmarkSw.Restart();
                        }
                        else if (lmDist < _forwardLandmarkBestDist - 12f)
                        {
                            _forwardLandmarkBestDist = lmDist;
                            _forwardLandmarkSw.Restart();
                        }
                        else if (_forwardLandmarkSw.IsRunning &&
                                 _forwardLandmarkSw.ElapsedMilliseconds > (lmDist > 350f ? 90000 : 30000))
                        {
                            bool bossBlockerNearby = LokiPoe.ObjectManager.GetObjectsByType<TriggerableBlockage>()
                                .Any(b => b != null && b.IsValid && !b.IsOpened && !b.IsTargetable &&
                                          b.Distance <= 160f &&
                                          ((b.Metadata ?? string.Empty).Contains("Boss", StringComparison.OrdinalIgnoreCase) ||
                                           (b.Metadata ?? string.Empty).Contains("Forcewall", StringComparison.OrdinalIgnoreCase)));
                            bool activeCombatNearby = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                                .Any(m => m != null && m.IsValid && !m.IsDead && m.IsHostile && m.Distance <= 80f);
                            if (forwardLandmark.Category == Poe2RadarLandmarkScanner.LandmarkCategory.QuestOrBossBonus ||
                                bossBlockerNearby ||
                                activeCombatNearby)
                            {
                                _forwardLandmarkBestDist = lmDist;
                                _forwardLandmarkSw.Restart();
                            }
                            else
                            {
                                long cooldownMs = lmDist <= 45f ? 600000L : 180000L;
                                Log.WarnFormat("[ZoneExplorerTask] Cooling down {0} ForwardExit landmark '{1}' @ {2} for {3}s after 30s without progress (dist={4:F1}).",
                                    lmDist <= 45f ? "reached" : "stuck", forwardLandmark.Label, forwardLandmark.WalkablePosition, cooldownMs / 1000, lmDist);
                                _blacklistedForwardLandmarks[forwardLandmark.WalkablePosition] = _exploreEpochSw.ElapsedMilliseconds + cooldownMs;
                                _activeForwardLandmarkPos = Vector2i.Zero;
                                _forwardLandmarkSw.Reset();
                                forwardLandmark = null;
                            }
                        }

                        if (forwardLandmark != null)
                        {
                            Vector2i moveDest = forwardLandmark.WalkablePosition;
                            if (!ExilePather.IsWalkable(moveDest))
                            {
                                Vector2i snappedMove = ExilePather.FastWalkablePositionFor(moveDest, 110, true);
                                if (snappedMove != Vector2i.Zero)
                                    moveDest = snappedMove;
                            }

                            // 220f intermediate step fallback (guided by Layer0 BFS) when ExilePather.PathExistsBetween returns false on distant objectives
                            if (!ExilePather.PathExistsBetween(pathStart, moveDest))
                            {
                                Vector2i stepDest = Vector2i.Zero;
                                if (_layer0Grid != null &&
                                    _layer0Grid.FindGuidedStepTowardBfs(pathStart.X, pathStart.Y, moveDest.X, moveDest.Y, 220f, out var bfsStep, (x, y) => IsUnreachablePosition(new Vector2i(x, y), 24)))
                                {
                                    var walkStep = ExilePather.IsWalkable(bfsStep) ? bfsStep : ExilePather.FastWalkablePositionFor(bfsStep, 45, true);
                                    if (walkStep != Vector2i.Zero && !IsUnreachablePosition(walkStep, 42) && ExilePather.PathExistsBetween(pathStart, walkStep))
                                        stepDest = walkStep;
                                }

                                if (stepDest == Vector2i.Zero)
                                {
                                    stepDest = _waypoints
                                        .Where(w => w != Vector2i.Zero && myPos.Distance(w) >= 25f &&
                                                    !IsUnreachablePosition(w, 42) &&
                                                    w.Distance(moveDest) + 30f < myPos.Distance(moveDest) &&
                                                    ExilePather.PathExistsBetween(pathStart, w))
                                        .OrderBy(w => w.Distance(moveDest))
                                        .FirstOrDefault();
                                }

                                if (stepDest == Vector2i.Zero)
                                {
                                    float dx = moveDest.X - myPos.X;
                                    float dy = moveDest.Y - myPos.Y;
                                    float len = (float)Math.Sqrt(dx * dx + dy * dy);
                                    if (len > 1f)
                                    {
                                        float stepLen = Math.Min(220f, len);
                                        var rawStep = new Vector2i(
                                            myPos.X + (int)(dx / len * stepLen),
                                            myPos.Y + (int)(dy / len * stepLen));
                                        var walkStep = ExilePather.FastWalkablePositionFor(rawStep, 60, true);
                                        if (walkStep != Vector2i.Zero && !IsUnreachablePosition(walkStep, 42) && ExilePather.PathExistsBetween(pathStart, walkStep))
                                            stepDest = walkStep;
                                    }
                                }

                                if (stepDest != Vector2i.Zero)
                                {
                                    moveDest = stepDest;
                                }
                                else
                                {
                                    forwardLandmark = null;
                                }
                            }

                            if (forwardLandmark != null && _landmarkOscTracker.CheckAndRecord(moveDest, myPos))
                            {
                                if (forwardLandmark.Category == Poe2RadarLandmarkScanner.LandmarkCategory.QuestOrBossBonus)
                                {
                                    // Never blacklist required QuestOrBossBonus objectives for 300s; step orthogonally / via BFS instead.
                                    Vector2i orthoStep = Vector2i.Zero;
                                    if (_layer0Grid != null &&
                                        _layer0Grid.FindGuidedStepTowardBfs(pathStart.X, pathStart.Y, moveDest.X, moveDest.Y, 160f, out var bfsOrtho))
                                    {
                                        var wOrtho = ExilePather.IsWalkable(bfsOrtho) ? bfsOrtho : ExilePather.FastWalkablePositionFor(bfsOrtho, 40, true);
                                        if (wOrtho != Vector2i.Zero && ExilePather.PathExistsBetween(pathStart, wOrtho))
                                            orthoStep = wOrtho;
                                    }
                                    if (orthoStep == Vector2i.Zero)
                                    {
                                        float dx = moveDest.X - myPos.X;
                                        float dy = moveDest.Y - myPos.Y;
                                        float len = (float)Math.Sqrt(dx * dx + dy * dy);
                                        if (len > 1f)
                                        {
                                            var rawOrtho = new Vector2i(myPos.X + (int)(-dy / len * 120f), myPos.Y + (int)(dx / len * 120f));
                                            var wOrtho = ExilePather.FastWalkablePositionFor(rawOrtho, 50, true);
                                            if (wOrtho != Vector2i.Zero && ExilePather.PathExistsBetween(pathStart, wOrtho))
                                                orthoStep = wOrtho;
                                        }
                                    }
                                    _landmarkOscTracker.Reset();
                                    if (orthoStep != Vector2i.Zero)
                                        moveDest = orthoStep;
                                }
                                else
                                {
                                    Log.WarnFormat("[ZoneExplorerTask] ForwardLandmark oscillation detected between {0} and {1} near {2}; blacklisting {1} for 300s.",
                                        _landmarkOscTracker.DestA, moveDest, myPos);
                                    _blacklistedForwardLandmarks[moveDest] = _exploreEpochSw.ElapsedMilliseconds + 300000;
                                    _activeForwardLandmarkPos = Vector2i.Zero;
                                    _forwardLandmarkSw.Reset();
                                    _forwardLandmarkMoveFailTicks.Remove(moveDest);
                                    forwardLandmark = null;
                                }
                            }
                            if (hasDarknessBlocker && LokiPoe.InGameState.CanOpenTownPortal)
                            {
                                var blockers = LokiPoe.ObjectManager.Objects
                                    .Where(o => o != null && o.IsValid && !o.IsTargetable &&
                                                (o.Metadata ?? string.Empty).Contains("DarknessBlocker", StringComparison.OrdinalIgnoreCase))
                                    .Select(o => o.Position)
                                    .ToList();
                                if (blockers.Any(b => b.Distance(myPos) <= 45f))
                                {
                                    var dPath = ExilePather.FindPath(myPos, moveDest, true);
                                    if (dPath.Success && dPath.Path != null &&
                                        dPath.Path.Any(node => blockers.Any(b => node.Distance(b) <= 22f)))
                                    {
                                        TownVendorAndStashTask.SkipNextReturnPortal = true;
                                        Log.InfoFormat("[ZoneExplorerTask] Path to '{0}' @ {1} crosses DarknessBlocker; portaling to Town to re-enter via town gate.",
                                            forwardLandmark.Label, moveDest);
                                        if (await TryHybridFastExitZoneAsync(string.Empty, "DarknessBlocker trap"))
                                            return true;
                                    }
                                }
                            }

                            if (forwardLandmark != null)
                            {
                                if (myPos.Distance(moveDest) <= 95f)
                                {
                                    var liveTrans = LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                                        .Where(t => t != null && t.IsValid && t.IsTargetable &&
                                                    (!_inZoneArrivalOrigins.Any(o => t.Position.Distance(o) <= 65f) ||
                                                     IsForwardTransition(t, LokiPoe.CurrentWorldArea, forwardLandmark.Label)) &&
                                                    (t.Position.Distance(moveDest) <= 90f ||
                                                     (!string.IsNullOrEmpty(forwardLandmark.Label) && t.Name != null &&
                                                      t.Name.Contains(forwardLandmark.Label, StringComparison.OrdinalIgnoreCase))))
                                        .OrderBy(t => t.Distance)
                                        .FirstOrDefault();
                                    if (liveTrans != null)
                                    {
                                        if (liveTrans.Distance <= 30f && await TryTakeAreaTransitionAsync(liveTrans, $"ForwardExit '{forwardLandmark.Label}'"))
                                            return true;
                                        var snappedTrans = ExilePather.FastWalkablePositionFor(liveTrans.Position, 25, true);
                                        if (snappedTrans != Vector2i.Zero)
                                            moveDest = snappedTrans;
                                    }
                                }

                                Vector2i snappedMoveDest = ExilePather.FastWalkablePositionFor(moveDest, 35, true);
                                if (snappedMoveDest != Vector2i.Zero)
                                    moveDest = snappedMoveDest;

                                bool moved = PlayerMoverManager.Current.MoveTowards(moveDest);
                                if (!moved && LokiPoe.StateManager.IsEscapeStateActive)
                                {
                                    await UiEscapeGuard.DismissEscapeMenuAsync(250, "ZoneExplorerTask.ForwardLandmarkEscape");
                                    return true;
                                }

                                if (!moved && myPos.Distance(moveDest) > 120f)
                                {
                                    float dx = moveDest.X - myPos.X;
                                    float dy = moveDest.Y - myPos.Y;
                                    float len = (float)Math.Sqrt(dx * dx + dy * dy);
                                    if (len > 1f)
                                    {
                                        double ux = dx / len;
                                        double uy = dy / len;
                                        long pocketNow = _exploreEpochSw.ElapsedMilliseconds;
                                        double[] radii = { 300.0, 220.0, 140.0 };
                                        double[] anglesDeg = { 0.0, 30.0, -30.0, 60.0, -60.0, 90.0, -90.0 };
                                        foreach (double rad in radii)
                                        {
                                            foreach (double deg in anglesDeg)
                                            {
                                                double r = deg * (Math.PI / 180.0);
                                                double cos = Math.Cos(r);
                                                double sin = Math.Sin(r);
                                                double rx = ux * cos - uy * sin;
                                                double ry = ux * sin + uy * cos;
                                                var stepTarget = new Vector2i(
                                                    myPos.X + (int)(rx * rad),
                                                    myPos.Y + (int)(ry * rad));
                                                var walkableStep = ExilePather.FastWalkablePositionFor(stepTarget, 65, true);
                                                if (walkableStep != Vector2i.Zero &&
                                                    myPos.Distance(walkableStep) >= 35f &&
                                                    ExilePather.PathExistsBetween(pathStart, walkableStep) &&
                                                    !_stuckPocketZones.Any(z => pocketNow < z.ExpireMs && z.Pos.Distance(walkableStep) <= 90f))
                                                {
                                                    if (PlayerMoverManager.Current.MoveTowards(walkableStep))
                                                    {
                                                        moved = true;
                                                        break;
                                                    }
                                                }
                                            }
                                            if (moved) break;
                                        }
                                    }
                                }

                                if (moved)
                                {
                                    _forwardLandmarkMoveFailTicks.Remove(moveDest);
                                    await Coroutine.Sleep(40);
                                    return true;
                                }

                                int mf = _forwardLandmarkMoveFailTicks.TryGetValue(moveDest, out int prevMf) ? prevMf + 1 : 1;
                                _forwardLandmarkMoveFailTicks[moveDest] = mf;
                                if (mf < 3)
                                {
                                    await Coroutine.Sleep(60);
                                    return true;
                                }

                                bool nearSkippedTransition = nearbyNonForwardTransitions.Any(t => t.Position.Distance(moveDest) <= 65f);
                                long cdMs = nearSkippedTransition ? 600000L : 20000L;
                                Log.WarnFormat("[ZoneExplorerTask] ForwardExit landmark '{0}' @ {1} failed MoveTowards 3 ticks; cooling down {2}s.",
                                    forwardLandmark.Label, moveDest, cdMs / 1000);
                                _blacklistedForwardLandmarks[moveDest] = _exploreEpochSw.ElapsedMilliseconds + cdMs;
                                _activeForwardLandmarkPos = Vector2i.Zero;
                                _forwardLandmarkSw.Reset();
                                _forwardLandmarkMoveFailTicks.Remove(moveDest);
                            }
                        }
                    }
                }
            }

            // 1b-P1_2. Stones of Serle (P1_2): activate all outer Runed Megaliths (RuneMarkersInactive) first,
            // then step into the center summoning altar (BossSummoningLocationInactive) before fighting Siora.
            bool p12HasInactiveRuneOrSummon = false;
            if (string.Equals(LokiPoe.CurrentWorldArea?.Id, "P1_2", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var p12Icons = LokiPoe.InstanceInfo.MinimapIcons
                        .Where(m => m != null && m.MinimapIcon != null && !string.IsNullOrEmpty(m.MinimapIcon.Name) &&
                                    m.LastSeenPosition != Vector2i.Zero)
                        .ToList();
                    var outerRunes = p12Icons
                        .Where(m => m.MinimapIcon.Name.Contains("RuneMarkersInactive", StringComparison.OrdinalIgnoreCase))
                        .OrderBy(m => myPos.Distance(m.LastSeenPosition))
                        .ToList();
                    var centerSummon = p12Icons
                        .FirstOrDefault(m => m.MinimapIcon.Name.Contains("BossSummoningLocationInactive", StringComparison.OrdinalIgnoreCase));
                    bool sioraFightStarted = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                        .Any(m => m != null && m.IsValid && !m.IsDead &&
                                  (m.Name ?? string.Empty).Contains("Siora", StringComparison.OrdinalIgnoreCase) &&
                                  (m.IsActive || m.HealthPercent < 99.9f ||
                                   (m.Components.StateMachineComponent?.StageStates.Any(s =>
                                       (s.Name == "active" || s.Name == "first_aggro") && s.Value > 0) ?? false)));
                    p12HasInactiveRuneOrSummon = outerRunes.Count > 0 || (!sioraFightStarted && centerSummon != null);

                    if (sioraFightStarted &&
                        ForbiddenRitesRoutine.TryGetSioraShiningMegalithSpot(myPos, out Vector2i sioraSafeRock) &&
                        myPos.Distance(sioraSafeRock) > 14f &&
                        ExilePather.PathExistsBetween(myPos, sioraSafeRock) &&
                        PlayerMoverManager.Current != null &&
                        PlayerMoverManager.Current.MoveTowards(sioraSafeRock))
                    {
                        if (!_bossHuntLogSw.IsRunning || _bossHuntLogSw.ElapsedMilliseconds >= 5000)
                        {
                            _bossHuntLogSw.Restart();
                            Log.InfoFormat("[ZoneExplorerTask] Siora Darkness Phase: moving into shining Megalith safe zone @ {0} (dist={1:F0})...",
                                sioraSafeRock, myPos.Distance(sioraSafeRock));
                        }
                        await Coroutine.Sleep(40);
                        return true;
                    }

                    var nextP12Target = outerRunes.Count > 0
                        ? outerRunes.FirstOrDefault(m => !IsLandmarkSuppressed(m.LastSeenPosition) &&
                            !_visitedQuestLandmarkPositions.Any(v => v.Distance(m.LastSeenPosition) <= 28f))
                        : (!sioraFightStarted && centerSummon != null && myPos.Distance(centerSummon.LastSeenPosition) > 12f ? centerSummon : null);

                    if (nextP12Target != null && nextP12Target.MinimapIcon.Name.Contains("RuneMarkersInactive", StringComparison.OrdinalIgnoreCase) &&
                        myPos.Distance(nextP12Target.LastSeenPosition) <= 22f)
                    {
                        bool hasTargetableRuneObj = LokiPoe.ObjectManager.Objects.Any(o =>
                            o != null && o.IsValid && o.IsTargetable &&
                            o.Position.Distance(nextP12Target.LastSeenPosition) <= 35f &&
                            ((o.Name ?? string.Empty).Contains("Megalith", StringComparison.OrdinalIgnoreCase) ||
                             (o.Metadata ?? string.Empty).Contains("RuneRock", StringComparison.OrdinalIgnoreCase)));
                        if (!hasTargetableRuneObj)
                        {
                            _visitedQuestLandmarkPositions.Add(nextP12Target.LastSeenPosition);
                            nextP12Target = outerRunes.FirstOrDefault(m => !IsLandmarkSuppressed(m.LastSeenPosition) &&
                                !_visitedQuestLandmarkPositions.Any(v => v.Distance(m.LastSeenPosition) <= 28f));
                        }
                    }

                    if (nextP12Target != null)
                    {
                        Vector2i iconPos = nextP12Target.LastSeenPosition;
                        Vector2i walkPos = ExilePather.IsWalkable(iconPos)
                            ? iconPos
                            : ExilePather.FastWalkablePositionFor(iconPos, 25, true);
                        if (walkPos == Vector2i.Zero)
                            walkPos = ExilePather.FastWalkablePositionFor(iconPos, 110, true);
                        if (walkPos != Vector2i.Zero && ExilePather.PathExistsBetween(myPos, walkPos) &&
                            PlayerMoverManager.Current != null && PlayerMoverManager.Current.MoveTowards(walkPos))
                        {
                            if (!_bossHuntLogSw.IsRunning || _bossHuntLogSw.ElapsedMilliseconds >= 5000)
                            {
                                _bossHuntLogSw.Restart();
                                Log.InfoFormat("[ZoneExplorerTask] Moving to P1_2 objective '{0}' @ {1} (dist={2:F0}, outerRemaining={3})...",
                                    nextP12Target.MinimapIcon.Name, walkPos, myPos.Distance(walkPos), outerRunes.Count);
                            }
                            await Coroutine.Sleep(40);
                            return true;
                        }
                    }
                }
                catch { }
            }

            // 1c. Beeline to any reachable alive Unique boss already loaded in ObjectManager (e.g. The Prisoner behind opened PrisonBossDoor)
            // Skip phased-out Tavakai, the Chieftain once Tavakai, the Fallen / Consumed is active,
            // and skip defeated/0-HP phase entities (e.g. Zolin/Zelina in The Cuachic Vault where IsDead stays false at 0% HP).
            long bossNowMs = _bossCooldownClock.ElapsedMilliseconds;
            var allMonsters = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                .Where(m => m != null && m.IsValid && !m.IsDead && m.HealthPercent > 0f && m.IsHostile && m.IsTargetable && m.Rarity == Rarity.Unique)
                .ToList();
            bool hasLaterTavakaiPhase = allMonsters.Any(m =>
                m.Name.Contains("Tavakai, the Fallen", StringComparison.OrdinalIgnoreCase) ||
                m.Name.Contains("Tavakai, the Consumed", StringComparison.OrdinalIgnoreCase));
            var reachableUniqueBoss = allMonsters
                .Where(m => m.Distance > (m.IsActive ? 55f : 22f) &&
                            !(p12HasInactiveRuneOrSummon && (m.Name ?? string.Empty).Contains("Siora", StringComparison.OrdinalIgnoreCase)) &&
                            !(hasLaterTavakaiPhase && m.Name.Equals("Tavakai, the Chieftain", StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(m => m.Name.Contains("Consumed", StringComparison.OrdinalIgnoreCase) ? 2 :
                                         (m.Name.Contains("Fallen", StringComparison.OrdinalIgnoreCase) ? 1 : 0))
                .ThenBy(m => m.Distance)
                .FirstOrDefault(m =>
                {
                    if (!m.IsActive && _inactiveBossCooldownUntilMs.TryGetValue(m.Id, out long untilMs) && bossNowMs < untilMs)
                        return false;
                    Vector2i bp = ExilePather.IsWalkable(m.Position)
                        ? m.Position
                        : ExilePather.FastWalkablePositionFor(m.Position, 35, true);
                    if (bp == Vector2i.Zero || !ExilePather.PathExistsBetween(myPos, bp))
                        return false;
                    if (_blacklistedForwardLandmarks.Any(kvp => kvp.Value > _exploreEpochSw.ElapsedMilliseconds && kvp.Key.Distance(bp) <= 60f))
                        return false;
                    if (!m.IsActive && myPos.Distance(bp) <= 25f)
                    {
                        _inactiveBossCooldownUntilMs[m.Id] = bossNowMs + 300000;
                        return false;
                    }
                    return myPos.Distance(bp) > 18f;
                });
            if (reachableUniqueBoss != null &&
                !(TryGetActiveAzmeriWispTether(out Vector2i wispGuardPos, out _, out _) &&
                  reachableUniqueBoss.Position.Distance(wispGuardPos) > 55f) &&
                !TrialOfChaosTask.IsActivelySeekingTempleOfChaos() &&
                !SekhemasTrialTask.IsActivelySeekingSekhemas() &&
                !(ForbiddenRitesSettings.Instance.EnableDedicatedFarm &&
                  string.Equals(LokiPoe.CurrentWorldArea?.Id, "G4_10", StringComparison.OrdinalIgnoreCase)))
            {
                bool blockedByPlatformLever = LokiPoe.ObjectManager.Objects.Any(o =>
                    o != null && o.IsValid && o.IsTargetable && o.Distance <= 120f &&
                    (o.Metadata ?? string.Empty).Contains("BossPlatformLever", StringComparison.OrdinalIgnoreCase) &&
                    !LootAndInteractTask.IsStateMachineActivated(o));
                if (blockedByPlatformLever)
                {
                    _inactiveBossCooldownUntilMs[reachableUniqueBoss.Id] = bossNowMs + 5000;
                    return false;
                }
                Vector2i bossWalk = ExilePather.IsWalkable(reachableUniqueBoss.Position)
                    ? reachableUniqueBoss.Position
                    : ExilePather.FastWalkablePositionFor(reachableUniqueBoss.Position, 35, true);
                if (bossWalk != Vector2i.Zero && PlayerMoverManager.Current != null)
                {
                    if (PlayerMoverManager.Current.MoveTowards(bossWalk))
                    {
                        SetBossBeelineActive(true);
                        if (!_bossHuntLogSw.IsRunning || _bossHuntLogSw.ElapsedMilliseconds >= 5000)
                        {
                            _bossHuntLogSw.Restart();
                            Log.InfoFormat("[ZoneExplorerTask] Beelining to reachable Unique boss '{0}' @ {1} (dist={2:F0})...",
                                reachableUniqueBoss.Name, bossWalk, reachableUniqueBoss.Distance);
                        }
                        await Coroutine.Sleep(40);
                        return true;
                    }
                    _inactiveBossCooldownUntilMs[reachableUniqueBoss.Id] = bossNowMs + 8000;
                    RecordUnreachablePosition(bossWalk);
                    await Coroutine.Sleep(40);
                    return true;
                }
            }

            // 1c-ter. IncursionTemple Active-Room Rush: directly target Incursion*Active / Boss MinimapIcons instead of blind grid wandering
            if (string.Equals(LokiPoe.CurrentWorldArea?.Id, "IncursionTemple", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var activeRoomIcon = LokiPoe.InstanceInfo.MinimapIcons?
                        .Where(i =>
                        {
                            if (i == null || i.MinimapIcon == null || i.LastSeenPosition == Vector2i.Zero)
                                return false;
                            string iconName = i.MinimapIcon.Name ?? string.Empty;
                            if (iconName.Contains("Inactive", StringComparison.OrdinalIgnoreCase) ||
                                iconName.Equals("Entrance", StringComparison.OrdinalIgnoreCase) ||
                                iconName.Contains("Checkpoint", StringComparison.OrdinalIgnoreCase) ||
                                iconName.Contains("StoryGlyph", StringComparison.OrdinalIgnoreCase))
                                return false;
                            bool isBoss = iconName.Contains("Boss", StringComparison.OrdinalIgnoreCase) ||
                                          iconName.Contains("Atziri", StringComparison.OrdinalIgnoreCase) ||
                                          iconName.Contains("Architect", StringComparison.OrdinalIgnoreCase);
                            bool isActiveRoom = iconName.StartsWith("Incursion", StringComparison.OrdinalIgnoreCase) &&
                                                iconName.EndsWith("Active", StringComparison.OrdinalIgnoreCase);
                            if (!isBoss && !isActiveRoom)
                                return false;
                            int objId = i.NetworkObject?.Id ?? 0;
                            if (LootAndInteractTask.IsPoiCompletedOrBlacklisted(objId, i.LastSeenPosition))
                                return false;
                            return myPos.Distance(i.LastSeenPosition) > 45f &&
                                   !IsAlreadyVisited(i.LastSeenPosition, 55) &&
                                   !IsUnreachablePosition(i.LastSeenPosition, 42) &&
                                   !_stuckPocketZones.Any(z => z.Pos.Distance(i.LastSeenPosition) <= 90f);
                        })
                        .OrderByDescending(i =>
                        {
                            string n = i.MinimapIcon.Name ?? string.Empty;
                            return (n.Contains("Boss", StringComparison.OrdinalIgnoreCase) ||
                                    n.Contains("Atziri", StringComparison.OrdinalIgnoreCase) ||
                                    n.Contains("Architect", StringComparison.OrdinalIgnoreCase)) ? 1 : 0;
                        })
                        .ThenBy(i => myPos.Distance(i.LastSeenPosition))
                        .FirstOrDefault();

                    if (activeRoomIcon != null && PlayerMoverManager.Current != null)
                    {
                        Vector2i targetPos = activeRoomIcon.LastSeenPosition;
                        Vector2i walkPos = ExilePather.IsWalkable(targetPos)
                            ? targetPos
                            : ExilePather.FastWalkablePositionFor(targetPos, 30, true);
                        if (walkPos != Vector2i.Zero && ExilePather.PathExistsBetween(myPos, walkPos))
                        {
                            if (PlayerMoverManager.Current.MoveTowards(walkPos))
                            {
                                string roomIconName = activeRoomIcon.MinimapIcon.Name ?? string.Empty;
                                if (roomIconName.Contains("Boss", StringComparison.OrdinalIgnoreCase) ||
                                    roomIconName.Contains("Atziri", StringComparison.OrdinalIgnoreCase) ||
                                    roomIconName.Contains("Architect", StringComparison.OrdinalIgnoreCase))
                                {
                                    SetBossBeelineActive(true);
                                }
                                if (!_bossHuntLogSw.IsRunning || _bossHuntLogSw.ElapsedMilliseconds >= 5000)
                                {
                                    _bossHuntLogSw.Restart();
                                    Log.InfoFormat("[ZoneExplorerTask] [IncursionTemple] Rushing active room '{0}' @ {1} (dist={2:F0})...",
                                        activeRoomIcon.MinimapIcon.Name, walkPos, myPos.Distance(walkPos));
                                }
                                await Coroutine.Sleep(40);
                                return true;
                            }
                            RecordUnreachablePosition(walkPos);
                        }
                    }
                }
                catch { }
            }

            bool isAtlasOrDeliriumBossRush = inEndgameMapZone &&
                (AtlasProgressionService.IsActiveNodeTravelBossRush || AtlasProgressionService.IsTimedDeliriumMirrorSprintActive());
            bool deliriumBossRush = inEndgameMapZone && AtlasProgressionService.IsBossRushSprintActive();
            if (isAtlasOrDeliriumBossRush)
                SetBossBeelineActive(true);
            if (deliriumBossRush && _deliriumBossRushRebuiltHash != currentHash)
            {
                _deliriumBossRushRebuiltHash = currentHash;
                _waypoints.Clear();
                _currentWaypointIndex = 0;
                Log.InfoFormat("[ZoneExplorerTask] [DeliriumBossRush] Active timed Delirium Mirror detected — clearing stale waypoints to rush straight toward the Map Boss!");
            }

            // 1c-bis. Delirium Boss Rush: Rush Boss MinimapIcon or Boss/Beacon Landmark FIRST ahead of Rares and Side POIs
            if (deliriumBossRush &&
                !TrialOfChaosTask.IsActivelySeekingTempleOfChaos() &&
                !SekhemasTrialTask.IsActivelySeekingSekhemas() &&
                !TryGetActiveAzmeriWispTether(out _, out _, out _))
            {
                try
                {
                    // Ensure BossLeaguePrecursorBeacon / Boss SleepingObject landmarks are merged immediately during DeliriumBossRush
                    try
                    {
                        var sleepingBossPois = Poe2RadarLandmarkScanner.ScanSleepingPois(_zoneEntryOrigin);
                        string rushZoneId = LokiPoe.CurrentWorldArea?.Id ?? string.Empty;
                        bool skipVenomRush = Poe2CampaignSpeedrunRouter.GetActiveQuestTrackerTexts().Any(q =>
                            q.Contains("Take a Venom Draught", StringComparison.OrdinalIgnoreCase));
                        foreach (var sp in sleepingBossPois)
                        {
                            if (sp == null || ShouldIgnoreSleepingPoi(sp, rushZoneId, skipVenomRush))
                                continue;
                            if (IsDeliriumBossRushLandmark(sp) &&
                                !_zoneLandmarks.Any(l => l != null && l.WalkablePosition.Distance(sp.WalkablePosition) <= 45f))
                            {
                                _zoneLandmarks.Add(sp);
                            }
                        }
                    }
                    catch { }

                    // Collect alive Unique monster positions so false MapBossArena tile clusters can be dismissed immediately on arrival
                    var aliveUniqueBossPositions = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                        .Where(m => m != null && m.IsValid && !m.IsDead && m.HealthPercent > 0f &&
                                    m.IsHostile && m.Rarity == Rarity.Unique &&
                                    !ForbiddenRitesSuite.Routine.ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m))
                        .Select(m => m.Position)
                        .ToList();

                    foreach (var lm in _zoneLandmarks)
                    {
                        if (lm == null || IsQuestOrBossLandmarkVisited(lm, 48))
                            continue;
                        if (IsFalseMapBossArenaArrival(lm, myPos, aliveUniqueBossPositions))
                        {
                            _visitedQuestLandmarkPositions.Add(lm.WalkablePosition);
                            _visitedPositions.Add(lm.WalkablePosition);
                            Log.InfoFormat("[ZoneExplorerTask] [DeliriumBossRush] Arrived within 100f of '{0}' @ {1} (dist={2:F0}) with no Unique monster within 140f — marking visited and pivoting to next boss/beacon/frontier.",
                                lm.Label, lm.WalkablePosition, myPos.Distance(lm.WalkablePosition));
                        }
                    }

                    var bossIcon = LokiPoe.InstanceInfo.MinimapIcons
                        .Where(i =>
                        {
                            if (i == null || i.MinimapIcon == null || i.LastSeenPosition == Vector2i.Zero)
                                return false;
                            if (!IsValidLiveBossMinimapIcon(i.MinimapIcon.Name, i.NetworkObject))
                                return false;
                            int objId = i.NetworkObject?.Id ?? 0;
                            if (LootAndInteractTask.IsPoiCompletedOrBlacklisted(objId, i.LastSeenPosition) ||
                                LootAndInteractTask.IsAbyssIconTimedOut(i.LastSeenPosition))
                                return false;
                            return myPos.Distance(i.LastSeenPosition) > 35f &&
                                   !IsAlreadyVisited(i.LastSeenPosition, 55) &&
                                   !IsLandmarkSuppressed(i.LastSeenPosition) &&
                                   !IsUnreachablePosition(i.LastSeenPosition, 42) &&
                                   !_stuckPocketZones.Any(z => z.Pos.Distance(i.LastSeenPosition) <= 90f);
                        })
                        .OrderBy(i => myPos.Distance(i.LastSeenPosition))
                        .FirstOrDefault(i =>
                        {
                            Vector2i bp = ExilePather.IsWalkable(i.LastSeenPosition)
                                ? i.LastSeenPosition
                                : ExilePather.FastWalkablePositionFor(i.LastSeenPosition, 30, true);
                            return bp != Vector2i.Zero && ExilePather.PathExistsBetween(myPos, bp);
                        });
                    if (bossIcon != null)
                    {
                        Vector2i bossIconWalk = ExilePather.IsWalkable(bossIcon.LastSeenPosition)
                            ? bossIcon.LastSeenPosition
                            : ExilePather.FastWalkablePositionFor(bossIcon.LastSeenPosition, 30, true);
                        if (bossIconWalk != Vector2i.Zero && PlayerMoverManager.Current != null)
                        {
                            if (PlayerMoverManager.Current.MoveTowards(bossIconWalk))
                            {
                                if (!_bossHuntLogSw.IsRunning || _bossHuntLogSw.ElapsedMilliseconds >= 5000)
                                {
                                    _bossHuntLogSw.Restart();
                                    Log.InfoFormat("[ZoneExplorerTask] [DeliriumBossRush] Rushing Map Boss MinimapIcon '{0}' @ {1} (dist={2:F0})...",
                                        bossIcon.MinimapIcon.Name, bossIconWalk, myPos.Distance(bossIconWalk));
                                }
                                await Coroutine.Sleep(40);
                                return true;
                            }
                            RecordUnreachablePosition(bossIconWalk);
                            await Coroutine.Sleep(40);
                            return true;
                        }
                    }

                    var bossLandmark = _zoneLandmarks
                        .Where(l => l != null &&
                                    IsDeliriumBossRushLandmark(l) &&
                                    !IsQuestOrBossLandmarkVisited(l, 48) &&
                                    !IsLandmarkSuppressed(l.WalkablePosition) &&
                                    !IsUnreachablePosition(l.WalkablePosition, 42) &&
                                    myPos.Distance(l.WalkablePosition) > 35f &&
                                    ExilePather.PathExistsBetween(myPos, l.WalkablePosition))
                        .OrderBy(l => IsBossLeaguePrecursorBeaconLandmark(l) ? 0 : 1)
                        .ThenBy(l => myPos.Distance(l.WalkablePosition))
                        .FirstOrDefault();
                    if (bossLandmark != null && PlayerMoverManager.Current != null)
                    {
                        if (PlayerMoverManager.Current.MoveTowards(bossLandmark.WalkablePosition))
                        {
                            if (!_bossHuntLogSw.IsRunning || _bossHuntLogSw.ElapsedMilliseconds >= 5000)
                            {
                                _bossHuntLogSw.Restart();
                                Log.InfoFormat("[ZoneExplorerTask] [DeliriumBossRush] Rushing Boss Landmark '{0}' @ {1} (dist={2:F0})...",
                                    bossLandmark.Label, bossLandmark.WalkablePosition, myPos.Distance(bossLandmark.WalkablePosition));
                            }
                            await Coroutine.Sleep(40);
                            return true;
                        }
                        RecordUnreachablePosition(bossLandmark.WalkablePosition);
                        await Coroutine.Sleep(40);
                        return true;
                    }

                    // Fallback for large/multi-tile maps (e.g. Digsite) where ExilePather.PathExistsBetween returns false at 1000f+ range:
                    // advance toward the discovered Boss/Beacon landmark via the reachable frontier waypoint closest to it, or a 220f directional step.
                    var distantBossLandmark = _zoneLandmarks
                        .Where(l => l != null &&
                                    IsDeliriumBossRushLandmark(l) &&
                                    !IsQuestOrBossLandmarkVisited(l, 48) &&
                                    !IsLandmarkSuppressed(l.WalkablePosition) &&
                                    myPos.Distance(l.WalkablePosition) > 35f)
                        .OrderBy(l => IsBossLeaguePrecursorBeaconLandmark(l) ? 0 : 1)
                        .ThenBy(l => myPos.Distance(l.WalkablePosition))
                        .FirstOrDefault();
                    if (distantBossLandmark != null && PlayerMoverManager.Current != null)
                    {
                        Vector2i targetBossPos = distantBossLandmark.WalkablePosition;
                        Vector2i stepDest = _waypoints
                            .Where(w => w != Vector2i.Zero && myPos.Distance(w) >= 25f &&
                                        !IsUnreachablePosition(w, 42) &&
                                        w.Distance(targetBossPos) + 30f < myPos.Distance(targetBossPos) &&
                                        ExilePather.PathExistsBetween(myPos, w))
                            .OrderBy(w => w.Distance(targetBossPos))
                            .FirstOrDefault();

                        if (stepDest == Vector2i.Zero)
                        {
                            float dx = targetBossPos.X - myPos.X;
                            float dy = targetBossPos.Y - myPos.Y;
                            float len = (float)Math.Sqrt(dx * dx + dy * dy);
                            if (len > 1f)
                            {
                                float stepLen = Math.Min(220f, len);
                                var rawStep = new Vector2i(
                                    myPos.X + (int)(dx / len * stepLen),
                                    myPos.Y + (int)(dy / len * stepLen));
                                var walkStep = ExilePather.FastWalkablePositionFor(rawStep, 60, true);
                                if (walkStep != Vector2i.Zero &&
                                    !IsUnreachablePosition(walkStep, 42) &&
                                    ExilePather.PathExistsBetween(myPos, walkStep))
                                {
                                    stepDest = walkStep;
                                }
                            }
                        }

                        if (stepDest != Vector2i.Zero && PlayerMoverManager.Current.MoveTowards(stepDest))
                        {
                            if (!_bossHuntLogSw.IsRunning || _bossHuntLogSw.ElapsedMilliseconds >= 5000)
                            {
                                _bossHuntLogSw.Restart();
                                Log.InfoFormat("[ZoneExplorerTask] [DeliriumBossRush] Advancing toward Boss Landmark '{0}' @ {1} via {2} (dist={3:F0})...",
                                    distantBossLandmark.Label, targetBossPos, stepDest, myPos.Distance(targetBossPos));
                            }
                            await Coroutine.Sleep(40);
                            return true;
                        }
                    }
                }
                catch { }
            }

            // 1d. Endgame Map Rushing: Beeline to any reachable alive Rare monster in ObjectManager (45f..260f) so Rares are never skipped
            // (Skip Rare detours completely during Delirium Boss Rush so the bot sprints straight to the Map Boss without losing fog time.)
            if (inEndgameMapZone &&
                !deliriumBossRush &&
                !TrialOfChaosTask.IsActivelySeekingTempleOfChaos() &&
                !SekhemasTrialTask.IsActivelySeekingSekhemas() &&
                !TryGetActiveAzmeriWispTether(out _, out _, out _))
            {
                Vector2i mirrorOriginForRare = deliriumBossRush ? AtlasProgressionService.GetTimedDeliriumMirrorOrigin(currentHash) : Vector2i.Zero;
                float maxRareRushDist = deliriumBossRush ? 115f : 260f;
                var reachableRare = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                    .Where(m => m != null && m.IsValid && !m.IsDead && m.HealthPercent > 0f &&
                                m.IsHostile && m.IsTargetable && m.Rarity == Rarity.Rare &&
                                m.Distance > 45f && m.Distance <= maxRareRushDist &&
                                (!deliriumBossRush || mirrorOriginForRare == Vector2i.Zero ||
                                 m.Position.Distance(mirrorOriginForRare) >= myPos.Distance(mirrorOriginForRare) - 25f) &&
                                !ForbiddenRitesSuite.Routine.ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m))
                    .OrderBy(m => m.Distance)
                    .FirstOrDefault(m =>
                    {
                        Vector2i rp = ExilePather.IsWalkable(m.Position)
                            ? m.Position
                            : ExilePather.FastWalkablePositionFor(m.Position, 30, true);
                        return rp != Vector2i.Zero && !IsUnreachablePosition(rp, 36) && ExilePather.PathExistsBetween(myPos, rp);
                    });
                if (reachableRare != null)
                {
                    Vector2i rareWalk = ExilePather.IsWalkable(reachableRare.Position)
                        ? reachableRare.Position
                        : ExilePather.FastWalkablePositionFor(reachableRare.Position, 30, true);
                    if (rareWalk != Vector2i.Zero && PlayerMoverManager.Current != null)
                    {
                        if (PlayerMoverManager.Current.MoveTowards(rareWalk))
                        {
                            if (!isAtlasOrDeliriumBossRush)
                                SetBossBeelineActive(false);
                            if (!_bossHuntLogSw.IsRunning || _bossHuntLogSw.ElapsedMilliseconds >= 5000)
                            {
                                _bossHuntLogSw.Restart();
                                Log.InfoFormat("[ZoneExplorerTask] Rushing Rare '{0}' @ {1} (dist={2:F0})...",
                                    reachableRare.Name, rareWalk, reachableRare.Distance);
                            }
                            await Coroutine.Sleep(40);
                            return true;
                        }
                        RecordUnreachablePosition(rareWalk);
                        await Coroutine.Sleep(40);
                        return true;
                    }
                }

                // 1e. Endgame Map Rushing: Rush nearest unvisited live MinimapIcon POI (Boss, League Mechanics, Abyss, Strongbox, Essence, Shrine)
                try
                {
                    static int GetEndgameMinimapIconPriority(string iconName, bool deliriumBossRushMode)
                    {
                        if (string.IsNullOrEmpty(iconName)) return -1;
                        if (iconName.Contains("Checkpoint", StringComparison.OrdinalIgnoreCase)) return -1;
                        if (deliriumBossRushMode)
                            return iconName.Contains("Boss", StringComparison.OrdinalIgnoreCase) ? 0 : -1;
                        if (iconName.Contains("Delirium", StringComparison.OrdinalIgnoreCase) ||
                            iconName.Contains("Affliction", StringComparison.OrdinalIgnoreCase)) return 0;
                        if (iconName.Contains("Boss", StringComparison.OrdinalIgnoreCase)) return 1;
                        if (iconName.Contains("Breach", StringComparison.OrdinalIgnoreCase)) return 2;
                        if (iconName.Contains("Ritual", StringComparison.OrdinalIgnoreCase)) return 3;
                        if ((iconName.Contains("Expedition", StringComparison.OrdinalIgnoreCase) &&
                             !iconName.Contains("Monster", StringComparison.OrdinalIgnoreCase)) ||
                            iconName.Contains("Monolith", StringComparison.OrdinalIgnoreCase)) return 4;
                        if (iconName.Contains("AbyssPitActive", StringComparison.OrdinalIgnoreCase) ||
                            iconName.Contains("AbyssChestActive", StringComparison.OrdinalIgnoreCase) ||
                            iconName.Contains("AbyssSubAreaTransition", StringComparison.OrdinalIgnoreCase)) return 5;
                        if (iconName.Contains("Essence", StringComparison.OrdinalIgnoreCase)) return 6;
                        if (iconName.Contains("Strongbox", StringComparison.OrdinalIgnoreCase)) return 7;
                        if (iconName.Contains("Shrine", StringComparison.OrdinalIgnoreCase)) return 8;
                        return -1;
                    }

                    var minimapPoi = LokiPoe.InstanceInfo.MinimapIcons
                        .Where(i =>
                        {
                            if (i == null || i.MinimapIcon == null || i.LastSeenPosition == Vector2i.Zero)
                                return false;
                            string iconName = i.MinimapIcon.Name ?? string.Empty;
                            if (GetEndgameMinimapIconPriority(iconName, deliriumBossRush) < 0)
                                return false;
                            if (i.NetworkObject is Chest ch && (ch.IsOpened || !ch.IsTargetable))
                                return false;
                            if (i.NetworkObject is Shrine sh && (sh.IsDeactivated || !sh.IsTargetable))
                                return false;
                            if (i.NetworkObject != null && i.NetworkObject.IsValid && !i.NetworkObject.IsTargetable)
                                return false;

                            int objId = i.NetworkObject?.Id ?? 0;
                            if (LootAndInteractTask.IsPoiCompletedOrBlacklisted(objId, i.LastSeenPosition) ||
                                LootAndInteractTask.IsAbyssIconTimedOut(i.LastSeenPosition))
                                return false;

                            if ((iconName.Contains("Expedition2", StringComparison.OrdinalIgnoreCase) ||
                                 iconName.Contains("Runeshape", StringComparison.OrdinalIgnoreCase) ||
                                 iconName.Contains("Remnant", StringComparison.OrdinalIgnoreCase)) &&
                                (ExpeditionRuneshapeTask.IsRemnantCompletedOrBlacklisted(objId, i.LastSeenPosition) ||
                                 ExpeditionRuneshapeTask.IsRuneshapeBlockedByExpedition(i.LastSeenPosition, out _)))
                            {
                                return false;
                            }

                            return myPos.Distance(i.LastSeenPosition) > 55f &&
                                   !IsLandmarkSuppressed(i.LastSeenPosition) &&
                                   !IsUnreachablePosition(i.LastSeenPosition, 42) &&
                                   !_stuckPocketZones.Any(z => z.Pos.Distance(i.LastSeenPosition) <= 90f);
                        })
                        .OrderByDescending(i => _activeMinimapPoiPos != Vector2i.Zero && _activeMinimapPoiPos.Distance(i.LastSeenPosition) <= 140f ? 1 : 0)
                        .ThenBy(i => GetEndgameMinimapIconPriority(i.MinimapIcon.Name, deliriumBossRush))
                        .ThenByDescending(i => myPos.Distance(i.LastSeenPosition) <= 550f ? 1 : 0)
                        .ThenBy(i => GetOrAssignMinimapPoiOrder(currentHash, i.MinimapIcon.Name, i.LastSeenPosition))
                        .ThenBy(i => myPos.Distance(i.LastSeenPosition))
                        .FirstOrDefault(i =>
                        {
                            Vector2i mp = ExilePather.IsWalkable(i.LastSeenPosition)
                                ? i.LastSeenPosition
                                : ExilePather.FastWalkablePositionFor(i.LastSeenPosition, 30, true);
                            return mp != Vector2i.Zero && ExilePather.PathExistsBetween(myPos, mp);
                        });

                    if (minimapPoi != null)
                    {
                        Vector2i poiWalk = ExilePather.IsWalkable(minimapPoi.LastSeenPosition)
                            ? minimapPoi.LastSeenPosition
                            : ExilePather.FastWalkablePositionFor(minimapPoi.LastSeenPosition, 30, true);
                        if (poiWalk != Vector2i.Zero && PlayerMoverManager.Current != null)
                        {
                            float curPoiDist = myPos.Distance(poiWalk);
                            if (_activeMinimapPoiPos == Vector2i.Zero || _activeMinimapPoiPos.Distance(poiWalk) > 140f)
                            {
                                _activeMinimapPoiPos = poiWalk;
                                _activeMinimapPoiBestDist = curPoiDist;
                                _activeMinimapPoiSw.Restart();
                            }
                            else if (curPoiDist < _activeMinimapPoiBestDist - 25f)
                            {
                                _activeMinimapPoiBestDist = curPoiDist;
                                _activeMinimapPoiSw.Restart();
                            }
                            else if (_activeMinimapPoiSw.IsRunning && _activeMinimapPoiSw.ElapsedMilliseconds >= 12000)
                            {
                                Log.WarnFormat("[ZoneExplorerTask] MinimapIcon POI '{0}' @ {1} stalled for 12s (dist={2:F0}); marking unreachable.",
                                    minimapPoi.MinimapIcon.Name, poiWalk, curPoiDist);
                                RecordUnreachablePosition(poiWalk);
                                RecordUnreachablePosition(minimapPoi.LastSeenPosition);
                                _activeMinimapPoiPos = Vector2i.Zero;
                                _activeMinimapPoiBestDist = float.MaxValue;
                                _activeMinimapPoiSw.Reset();
                                await Coroutine.Sleep(40);
                                return true;
                            }

                            if (PlayerMoverManager.Current.MoveTowards(poiWalk))
                            {
                                bool isBossMinimapPoi = IsValidLiveBossMinimapIcon(minimapPoi.MinimapIcon.Name, minimapPoi.NetworkObject);
                                if (isBossMinimapPoi)
                                    SetBossBeelineActive(true);
                                else if (!isAtlasOrDeliriumBossRush)
                                    SetBossBeelineActive(false);
                                if (!_bossHuntLogSw.IsRunning || _bossHuntLogSw.ElapsedMilliseconds >= 5000)
                                {
                                    _bossHuntLogSw.Restart();
                                    Log.InfoFormat("[ZoneExplorerTask] Rushing MinimapIcon POI '{0}' @ {1} (dist={2:F0})...",
                                        minimapPoi.MinimapIcon.Name, poiWalk, myPos.Distance(poiWalk));
                                }
                                await Coroutine.Sleep(40);
                                return true;
                            }
                            RecordUnreachablePosition(poiWalk);
                            await Coroutine.Sleep(40);
                            return true;
                        }
                    }
                }
                catch { }
            }

            // 2. Prune any remaining waypoints that have already been visited (including waypoints passed during combat/looting)
            if (!isAtlasOrDeliriumBossRush)
                SetBossBeelineActive(false);
            if (_backtrackTarget != Vector2i.Zero && myPos.Distance(_backtrackTarget) <= 36)
                _backtrackTarget = Vector2i.Zero;

            _currentWaypointIndex = PruneAndPreserveWaypointIndex(
                myPos,
                _waypoints,
                _currentWaypointIndex,
                _activeSweepDir,
                w => myPos.Distance(w) <= 36 || (w != _backtrackTarget && IsAlreadyVisited(w, 48)));

            if (_waypoints.Count == 0)
            {
                if (_frontierExhaustedForCurrentArea &&
                    _explorerAreaHash == currentHash &&
                    _gridExhaustedCooldownSw.IsRunning &&
                    _gridExhaustedCooldownSw.ElapsedMilliseconds < 5000 &&
                    myPos.Distance(_gridExhaustedPos) < 60f)
                {
                    return false;
                }

                BuildZoneExplorationGrid(myPos, currentHash);
                _farmInitialTargets.Clear();
                _farmInitialTargets.AddRange(_waypoints);
                _farmGridAreaHash = currentHash;
                _farmLiveMonstersSeenInZone = 0;
                _farmSawPositiveMonstersRemaining = false;
                _farmZoneSw.Restart();
            }

            // Prune any WaterLevelLever waypoints in G3_2_2 that are already pulled (water_level >= 1)
            // or non-targetable within 140f so we never orbit/stall on a completed Canal Mechanism.
            if (string.Equals(LokiPoe.CurrentWorldArea?.Id, "G3_2_2", StringComparison.OrdinalIgnoreCase) && _waypoints.Count > 0)
            {
                var completedLevers = LokiPoe.ObjectManager.Objects
                    .Where(o => o != null && o.IsValid && o.Metadata != null &&
                                o.Metadata.Contains("WaterLevelLever", StringComparison.OrdinalIgnoreCase) &&
                                ((o.Components?.StateMachineComponent?.StageStates?.Any(st =>
                                    st != null && st.Name.Equals("water_level", StringComparison.OrdinalIgnoreCase) && st.Value >= 1) ?? false) ||
                                 (o.Distance <= 140f && !o.IsTargetable)))
                    .ToList();
                if (completedLevers.Count > 0)
                {
                    int removed = _waypoints.RemoveAll(w => completedLevers.Any(lv => lv.Position.Distance(w) <= 65f));
                    if (removed > 0 && _currentWaypointIndex >= _waypoints.Count)
                        _currentWaypointIndex = 0;
                }
            }

            // Advance waypoint if timed out (10s for nearby grid nodes, 25s when pursuing a distant QuestOrBossBonus or >250f cross-map frontier node)
            bool isQuestLandmarkWp = _currentWaypointIndex < _waypoints.Count && _zoneLandmarks.Any(qLm =>
                qLm != null && qLm.Category == Poe2RadarLandmarkScanner.LandmarkCategory.QuestOrBossBonus &&
                qLm.WalkablePosition.Distance(_waypoints[_currentWaypointIndex]) <= 45f);
            bool isDistantFrontierWp = _currentWaypointIndex < _waypoints.Count &&
                myPos.Distance(_waypoints[_currentWaypointIndex]) > 250f;
            long wpTimeoutMs = (isQuestLandmarkWp || isDistantFrontierWp) ? 25000 : 10000;
            if (_currentWaypointIndex < _waypoints.Count && _waypointSw.IsRunning && _waypointSw.ElapsedMilliseconds > wpTimeoutMs)
            {
                Vector2i timedOutWp = _waypoints[_currentWaypointIndex];
                if (!isQuestLandmarkWp || myPos.Distance(timedOutWp) <= 100f || _consecutiveWaypointTimeouts >= 2)
                    RecordUnreachablePosition(timedOutWp);
                _waypoints.RemoveAt(_currentWaypointIndex);

                if (_lastTimeoutPos != Vector2i.Zero && myPos.Distance(_lastTimeoutPos) <= 45f)
                    _consecutiveWaypointTimeouts++;
                else
                    _consecutiveWaypointTimeouts = 1;
                _lastTimeoutPos = myPos;

                if (_consecutiveWaypointTimeouts >= 2)
                {
                    long nowMs = _exploreEpochSw.ElapsedMilliseconds;
                    _stuckPocketZones.RemoveAll(z => z.ExpireMs <= nowMs);
                    if (_stuckPocketZones.Count >= 16)
                        _stuckPocketZones.RemoveAt(0);
                    _stuckPocketZones.Add((myPos, nowMs + 180000));
                    if (timedOutWp != Vector2i.Zero && timedOutWp.Distance(myPos) > 25f)
                        _stuckPocketZones.Add((timedOutWp, nowMs + 180000));
                    Log.WarnFormat("[ZoneExplorerTask] {0} consecutive waypoint timeouts near {1}; dropped stuck waypoint {2}.",
                        _consecutiveWaypointTimeouts, myPos, timedOutWp);
                    for (int li = _zoneLandmarks.Count - 1; li >= 0; li--)
                    {
                        var lm = _zoneLandmarks[li];
                        if (lm.Category == Poe2RadarLandmarkScanner.LandmarkCategory.ForwardExit ||
                            lm.Category == Poe2RadarLandmarkScanner.LandmarkCategory.QuestOrBossBonus)
                            continue;
                        if (lm.WalkablePosition.Distance(myPos) <= 60f ||
                            (timedOutWp != Vector2i.Zero && lm.WalkablePosition.Distance(timedOutWp) <= 60f))
                        {
                            Log.WarnFormat("[ZoneExplorerTask] Auto-blacklisting stuck/unreachable optional landmark '{0}' @ {1}.",
                                lm.Label, lm.WalkablePosition);
                            _zoneLandmarks.RemoveAt(li);
                        }
                    }
                    LoopWatchdog.RecordExploreTimeout(myPos);
                    if (!BotManager.IsRunning) return true;

                    if (_consecutiveWaypointTimeouts >= 3 && _visitedPositions.Count >= 8)
                    {
                        Vector2i backtrackTarget = Vector2i.Zero;
                        for (int b = _visitedPositions.Count - 6; b >= 0; b--)
                        {
                            Vector2i cand = _visitedPositions[b];
                            float d = myPos.Distance(cand);
                            if (d >= 150f && d <= 550f && ExilePather.IsWalkable(cand) && ExilePather.PathExistsBetween(myPos, cand))
                            {
                                backtrackTarget = cand;
                                break;
                            }
                        }
                        if (backtrackTarget != Vector2i.Zero)
                        {
                            _backtrackTarget = backtrackTarget;
                            _waypoints.Clear();
                            _waypoints.Add(backtrackTarget);
                            _currentWaypointIndex = 0;
                            Log.InfoFormat("[ZoneExplorerTask] Backtracking out of stuck pocket {0} -> earlier breadcrumb {1} (dist={2:F1}).",
                                myPos, backtrackTarget, myPos.Distance(backtrackTarget));
                        }
                    }
                }

                _currentWaypointIndex = _waypoints.Count > 0
                    ? SelectNextWaypointIndexWithHysteresis(myPos, _waypoints, 0, _activeSweepDir, 420f, forceReselect: true)
                    : 0;
                _waypointSw.Restart();
            }

            // Ogham Village Executioner Arena engagement guard: never wander back to the closed entrance while inside the sealed arena
            if (string.Equals(LokiPoe.CurrentWorldArea?.Id, "G1_13_2", StringComparison.OrdinalIgnoreCase))
            {
                var stageDoor = LokiPoe.ObjectManager.GetObjectsByType<TriggerableBlockage>()
                    .FirstOrDefault(b => b != null && b.IsValid && !b.IsOpened &&
                                         b.Metadata != null && b.Metadata.Contains("StageBlocking", StringComparison.OrdinalIgnoreCase));
                var bossDoor = LokiPoe.ObjectManager.GetObjectsByType<TriggerableBlockage>()
                    .FirstOrDefault(b => b != null && b.IsValid && !b.IsOpened &&
                                         b.Metadata != null && b.Metadata.Contains("BossForceFieldDoor", StringComparison.OrdinalIgnoreCase));
                if (stageDoor != null && bossDoor != null && myPos.Distance(stageDoor.Position) <= 300f)
                {
                    var execBoss = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                        .FirstOrDefault(m => m != null && m.IsValid && m.Metadata != null &&
                                             m.Metadata.Contains("GuillotineExecutioner", StringComparison.OrdinalIgnoreCase) &&
                                             !m.Metadata.Contains("Objects/", StringComparison.OrdinalIgnoreCase));
                    if (execBoss != null && execBoss.IsAliveHostile)
                    {
                        if (execBoss.Distance > 32f)
                        {
                            PlayerMoverManager.Current?.MoveTowards(execBoss.Position);
                            await Coroutine.Sleep(40);
                            return true;
                        }
                    }
                    else
                    {
                        var arenaTitle = LokiPoe.ObjectManager.Objects
                            .FirstOrDefault(o => o != null && o.IsValid && o.Metadata != null &&
                                                 o.Metadata.Contains("ExecutionerBossArenaTitle", StringComparison.OrdinalIgnoreCase));
                        Vector2i arenaCenter = arenaTitle != null
                            ? arenaTitle.Position
                            : new Vector2i((bossDoor.Position.X + stageDoor.Position.X) / 2, (bossDoor.Position.Y + stageDoor.Position.Y) / 2);
                        if (myPos.Distance(arenaCenter) > 35f)
                        {
                            PlayerMoverManager.Current?.MoveTowards(arenaCenter);
                            await Coroutine.Sleep(40);
                            return true;
                        }
                        await Coroutine.Sleep(150);
                        return true;
                    }
                }
            }
            if (string.Equals(LokiPoe.CurrentWorldArea?.Id, "G4_10", StringComparison.OrdinalIgnoreCase))
            {
                var bossDoor = LokiPoe.ObjectManager.GetObjectsByType<TriggerableBlockage>()
                    .FirstOrDefault(b => b != null && b.IsValid && !b.IsOpened &&
                                         b.Metadata != null && b.Metadata.Contains("BossForceFieldDoor", StringComparison.OrdinalIgnoreCase));
                if (bossDoor != null && myPos.Distance(bossDoor.Position) <= 250f)
                {
                    var benedictus = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                        .FirstOrDefault(m => m != null && m.IsValid && m.Metadata != null &&
                                             m.Metadata.Contains("TwilightOrderOverlord", StringComparison.OrdinalIgnoreCase));
                    if (benedictus != null && benedictus.IsAliveHostile && benedictus.Distance > 32f)
                    {
                        PlayerMoverManager.Current?.MoveTowards(benedictus.Position);
                        await Coroutine.Sleep(40);
                        return true;
                    }
                }
            }

            // Precursor Tower (MapPrecursorTowerDesert) proximity-triggered EntranceDoor:
            // Walk up to the closed TriggerableBlockage so it slides open, then reload ExilePather.
            if (inEndgameMapZone && (LokiPoe.CurrentWorldArea?.Id ?? string.Empty).Contains("PrecursorTower", StringComparison.OrdinalIgnoreCase))
            {
                var closedTowerDoor = LokiPoe.ObjectManager.GetObjectsByType<TriggerableBlockage>()
                    .Where(b => b != null && b.IsValid && !b.IsOpened && !b.IsTargetable &&
                                b.Distance <= 180f &&
                                (b.Metadata ?? string.Empty).Contains("EntranceDoor", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(b => b.Distance)
                    .FirstOrDefault();
                if (closedTowerDoor != null && PlayerMoverManager.Current != null)
                {
                    Vector2i doorApproach = ExilePather.FastWalkablePositionFor(closedTowerDoor.Position, 35, true);
                    if (doorApproach != Vector2i.Zero &&
                        myPos.Distance(doorApproach) > 16f &&
                        ExilePather.PathExistsBetween(myPos, doorApproach))
                    {
                        if (PlayerMoverManager.Current.MoveTowards(doorApproach))
                        {
                            await Coroutine.Sleep(40);
                            return true;
                        }
                    }
                    else if (closedTowerDoor.Distance <= 45f)
                    {
                        await Coroutine.Sleep(150);
                        if (closedTowerDoor.IsOpened &&
                            BotManager.IsRunning && LokiPoe.IsInGame && LokiPoe.Me != null &&
                            !LokiPoe.StateManager.IsAreaLoadingStateActive && LokiPoe.LocalData.AreaHash != 0)
                        {
                            ExilePather.Reload(true);
                            _waypoints.Clear();
                            _currentWaypointIndex = 0;
                        }
                        return true;
                    }
                }
            }

            // Closed DoorAuto / TriggerableBlockage opener (e.g. The Black Chambers G3_17):
            // Prioritize opening reachable closed DoorAuto doors toward an unreachable landmark (or within 160f)
            // BEFORE following/pruning old frontier waypoints.
            if (!activeBossNearby)
            {
                var unreachableDoorTarget = _zoneLandmarks
                    .Where(l => l != null && l.WalkablePosition != Vector2i.Zero &&
                                (l.Category == Poe2RadarLandmarkScanner.LandmarkCategory.QuestOrBossBonus ||
                                 l.Category == Poe2RadarLandmarkScanner.LandmarkCategory.ForwardExit) &&
                                !ExilePather.PathExistsBetween(myPos, l.WalkablePosition))
                    .OrderBy(l => l.Category == Poe2RadarLandmarkScanner.LandmarkCategory.ForwardExit ? 0 : 1)
                    .ThenBy(l => l.WalkablePosition.Distance(myPos))
                    .FirstOrDefault();

                var closedDoorAuto = LokiPoe.ObjectManager.GetObjectsByType<TriggerableBlockage>()
                    .Where(b => b != null && b.IsValid && !b.IsOpened && b.IsTargetable &&
                                !_blacklistedDoorAutoIds.Contains(b.Id) &&
                                (b.Metadata ?? string.Empty).Contains("DoorAuto", StringComparison.OrdinalIgnoreCase) &&
                                (b.Distance <= 45f || unreachableDoorTarget != null || _waypoints.Count == 0))
                    .Select(b => new
                    {
                        Door = b,
                        Approach = ExilePather.IsWalkable(b.Position) ? b.Position : ExilePather.FastWalkablePositionFor(b.Position, 20, true)
                    })
                    .Where(x => x.Approach != Vector2i.Zero && ExilePather.PathExistsBetween(myPos, x.Approach))
                    .OrderBy(x => x.Door.Id == _activeDoorAutoId ? 0 : 1)
                    .ThenBy(x => x.Door.Distance)
                    .FirstOrDefault();

                if (closedDoorAuto != null)
                {
                    var door = closedDoorAuto.Door;
                    if (_activeDoorAutoId != door.Id)
                    {
                        _activeDoorAutoId = door.Id;
                        _activeDoorAutoSw.Restart();
                    }
                    else if (_activeDoorAutoSw.IsRunning && _activeDoorAutoSw.ElapsedMilliseconds >= 15000 && door.Distance > 25f)
                    {
                        _blacklistedDoorAutoIds.Add(door.Id);
                        _activeDoorAutoId = 0;
                        _activeDoorAutoSw.Reset();
                        Log.WarnFormat("[ZoneExplorerTask] Timed out approaching DoorAuto (Id={0}) at {1}; blacklisting.", door.Id, door.Position);
                        return true;
                    }

                    Vector2i moveTarget = ExilePather.PathExistsBetween(myPos, door.Position) ? door.Position : closedDoorAuto.Approach;
                    if (door.Distance > 18f)
                    {
                        if (PlayerMoverManager.Current != null && PlayerMoverManager.Current.MoveTowards(moveTarget))
                        {
                            await Coroutine.Sleep(40);
                            return true;
                        }
                    }

                    if (door.Distance <= 25f)
                    {
                        _doorAutoAttempts.TryGetValue(door.Id, out int attempts);
                        attempts++;
                        _doorAutoAttempts[door.Id] = attempts;
                        Log.InfoFormat("[ZoneExplorerTask] Standing at DoorAuto (Id={0}) at {1} (dist={2:F1}, attempt {3}/4); waiting up to 2s to open...",
                            door.Id, door.Position, door.Distance, attempts);
                        for (int waitedMs = 0; waitedMs < 2000 && !door.IsOpened; waitedMs += 200)
                        {
                            if (waitedMs == 600 && door.IsTargetable)
                                await Coroutines.InteractWith(door, false);
                            await Coroutine.Sleep(200);
                        }
                        if (door.IsOpened)
                        {
                            if (BotManager.IsRunning && LokiPoe.IsInGame && LokiPoe.Me != null &&
                                !LokiPoe.StateManager.IsAreaLoadingStateActive && LokiPoe.LocalData.AreaHash != 0)
                            {
                                ExilePather.Reload(true);
                            }
                            _waypoints.Clear();
                            _currentWaypointIndex = 0;
                            _unreachablePositions.Clear();
                            _blacklistedBfsCells.Clear();
                            _activeDoorAutoId = 0;
                            _activeDoorAutoSw.Reset();
                            Log.InfoFormat("[ZoneExplorerTask] DoorAuto (Id={0}) opened; reloaded ExilePather and cleared waypoints.", door.Id);
                        }
                        else if (attempts >= 4)
                        {
                            _blacklistedDoorAutoIds.Add(door.Id);
                            _activeDoorAutoId = 0;
                            _activeDoorAutoSw.Reset();
                            Log.WarnFormat("[ZoneExplorerTask] DoorAuto (Id={0}) did not open after {1} attempts; blacklisting.", door.Id, attempts);
                        }
                        return true;
                    }
                }
                else
                {
                    _activeDoorAutoId = 0;
                    _activeDoorAutoSw.Reset();
                }
            }

            // Prune any waypoints already covered while fighting/kiting so we never backtrack over cleared ground
            if (_waypoints.Count > 0)
            {
                _currentWaypointIndex = PruneAndPreserveWaypointIndex(
                    myPos,
                    _waypoints,
                    _currentWaypointIndex,
                    _activeSweepDir,
                    w => myPos.Distance(w) <= 42 || (w != _backtrackTarget && IsAlreadyVisited(w, 48)));
            }

            if (_currentWaypointIndex < _waypoints.Count)
            {
                if (!_waypointSw.IsRunning)
                    _waypointSw.Start();

                Vector2i nextNode = _waypoints[_currentWaypointIndex];
                if (myPos.Distance(nextNode) >= 20f)
                {
                    _activeSweepDir = new Vector2i(nextNode.X - myPos.X, nextNode.Y - myPos.Y);
                }
                if (myPos.Distance(nextNode) > 300f && await TryFastTravelViaNearbyCheckpointAsync(nextNode))
                    return true;
                if (_waypointOscTracker.CheckAndRecord(nextNode, myPos))
                {
                    Log.WarnFormat("[ZoneExplorerTask] Oscillation detected between {0} and {1} near {2}; dropping {1} and pivoting.",
                        _waypointOscTracker.DestA, nextNode, myPos);
                    RecordUnreachablePosition(nextNode);
                    _currentWaypointIndex = RemoveAtAndReselectWaypointIndex(myPos, _waypoints, _currentWaypointIndex, _activeSweepDir);
                    _waypointSw.Restart();
                    return true;
                }
                // Pass a contiguous forward continuation waypoint as lookahead so Sprint & steering stay smooth across hops.
                Vector2i continuationWp = Vector2i.Zero;
                if (_waypoints.Count > 1)
                {
                    if (_currentWaypointIndex + 1 < _waypoints.Count)
                        continuationWp = _waypoints[_currentWaypointIndex + 1];
                    else if (_currentWaypointIndex > 0)
                        continuationWp = _waypoints[0];
                }
                bool hasLookaheadWp = continuationWp != Vector2i.Zero && continuationWp != nextNode;
                bool movedWp = PlayerMoverManager.Current != null &&
                    (hasLookaheadWp
                        ? PlayerMoverManager.Current.MoveTowards(nextNode, continuationWp)
                        : PlayerMoverManager.Current.MoveTowards(nextNode));
                if (movedWp)
                {
                    await Coroutine.Sleep(35);
                    return true;
                }
                else
                {
                    if (LokiPoe.StateManager.IsEscapeStateActive)
                    {
                        await UiEscapeGuard.DismissEscapeMenuAsync(250, "ZoneExplorerTask.WpMoveEscape");
                        return true;
                    }
                    if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                        return false;

                    // Decision 4: Record unreachable target in dedicated _unreachablePositions set (never polluting _visitedPositions!)
                    RecordUnreachablePosition(nextNode);
                    _currentWaypointIndex = RemoveAtAndReselectWaypointIndex(myPos, _waypoints, _currentWaypointIndex, _activeSweepDir);
                    _waypointSw.Restart();
                    return true;
                }
            }

            // Decision 5: If an Act 4 terminal island zone is fully explored with no active boss or remaining transitions,
            // only mark completed & fast-exit if the speedrun router no longer targets this zone (prevents G4_town <-> terminal ping-pong).
            string exhaustedAreaId = LokiPoe.CurrentWorldArea?.Id ?? string.Empty;
            var g4ExhaustSpeedTarget = Poe2CampaignSpeedrunRouter.GetCurrentSpeedrunTarget();
            bool g4StillTargetsThisZone = g4ExhaustSpeedTarget != null &&
                string.Equals(g4ExhaustSpeedTarget.AreaId, exhaustedAreaId, StringComparison.OrdinalIgnoreCase);
            if (!activeBossNearby && !inActiveFarmZone && !g4StillTargetsThisZone &&
                (exhaustedAreaId.Equals("G4_3_2", StringComparison.OrdinalIgnoreCase) ||
                 exhaustedAreaId.Equals("G4_7", StringComparison.OrdinalIgnoreCase) ||
                 exhaustedAreaId.Equals("G4_5_2", StringComparison.OrdinalIgnoreCase) ||
                 exhaustedAreaId.Equals("G4_1_2", StringComparison.OrdinalIgnoreCase) ||
                 exhaustedAreaId.Equals("G4_4_3", StringComparison.OrdinalIgnoreCase) ||
                 exhaustedAreaId.Equals("G4_2_2", StringComparison.OrdinalIgnoreCase)) &&
                _visitedPositions.Count >= 18)
            {
                Poe2CampaignSpeedrunRouter.MarkAct4IslandChainCompleted(exhaustedAreaId);
                if (await TryHybridFastExitZoneAsync("G4_town", $"Act 4 terminal zone '{exhaustedAreaId}' exhausted"))
                    return true;
            }

            // 3. Fallback: if all unvisited frontier nodes were exhausted and only optional side transitions remain
            if (ForbiddenRitesSettings.Instance.TakeAreaTransitionsWhenExplored)
            {
                Vector2i pathStart = ExilePather.IsWalkable(myPos) ? myPos : ExilePather.FastWalkablePositionFor(myPos, 25, true);
                if (pathStart == Vector2i.Zero) pathStart = myPos;

                var transition = LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                    .Where(t => t != null && t.IsValid && t.IsTargetable && !_visitedTransitions.Contains(t.Id) && !IsBackwardTransition(t, LokiPoe.CurrentWorldArea))
                    .Where(t => !IsArrivalOriginTransition(t))
                    .Where(t =>
                    {
                        Vector2i tw = ExilePather.IsWalkable(t.Position) ? t.Position : ExilePather.FastWalkablePositionFor(t.Position, 25, true);
                        return tw != Vector2i.Zero && ExilePather.PathDistance(pathStart, tw) < 1_000_000f;
                    })
                    .OrderBy(t => IsOptionalSideAreaTransition(t) ? 1 : 0)
                    .ThenBy(t => t.Distance)
                    .FirstOrDefault();

                if (transition != null)
                {
                    if (await TryTakeAreaTransitionAsync(transition, $"AreaTransition '{transition.Name}'"))
                        return true;
                }
            }

            // 3b. Local sub-island return fallback: if all reachable frontier nodes are exhausted on a disconnected terrace/island,
            // allow taking a TransitionType.Local (Destination == null) return transition (even if same-named or previously blacklisted) to rejoin the main map.
            if (!activeBossNearby && _waypoints.Count == 0)
            {
                Vector2i retStart = ExilePather.IsWalkable(myPos) ? myPos : ExilePather.FastWalkablePositionFor(myPos, 25, true);
                if (retStart == Vector2i.Zero) retStart = myPos;
                string curZoneName = LokiPoe.CurrentWorldArea?.Name ?? string.Empty;
                bool nearSecretRoomIcon = string.Equals(LokiPoe.CurrentWorldArea?.Id, "G3_14", StringComparison.OrdinalIgnoreCase) &&
                    LokiPoe.ObjectManager.GetObjectsByType<NetworkObject>()
                        .Any(o => o != null && o.IsValid && o.Distance <= 150f &&
                                  (o.Metadata ?? string.Empty).Contains("SecretRoomMinimapIcon", StringComparison.OrdinalIgnoreCase));
                var returnLocal = LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                    .Where(t => t != null && t.IsValid && t.IsTargetable &&
                                (t.Destination == null || string.IsNullOrEmpty(t.Destination.Id) || string.Equals(t.Destination.Id, "NULL", StringComparison.OrdinalIgnoreCase) || string.Equals(t.Destination.Id, LokiPoe.CurrentWorldArea?.Id, StringComparison.OrdinalIgnoreCase)) &&
                                (t.TransitionType == TransitionTypes.Local ||
                                 (t.Name ?? string.Empty).Contains("Stairs", StringComparison.OrdinalIgnoreCase) ||
                                 (nearSecretRoomIcon && (t.Name ?? string.Empty).Contains("Door", StringComparison.OrdinalIgnoreCase))) &&
                                (_visitedTransitions.Contains(t.Id) ||
                                 (!string.IsNullOrWhiteSpace(curZoneName) && string.Equals((t.Name ?? string.Empty).Trim(), curZoneName, StringComparison.OrdinalIgnoreCase)) ||
                                 (t.Name ?? string.Empty).Contains("Stairs", StringComparison.OrdinalIgnoreCase) ||
                                 (nearSecretRoomIcon && (t.Name ?? string.Empty).Contains("Door", StringComparison.OrdinalIgnoreCase))))
                    .Where(t =>
                    {
                        Vector2i tw = ExilePather.IsWalkable(t.Position) ? t.Position : ExilePather.FastWalkablePositionFor(t.Position, 25, true);
                        return tw != Vector2i.Zero && ExilePather.PathDistance(retStart, tw) < 1_000_000f;
                    })
                    .OrderBy(t => t.Distance)
                    .FirstOrDefault();
                if (returnLocal != null)
                {
                    Log.InfoFormat("[ZoneExplorerTask] Local sub-island exhausted; taking return transition '{0}' @ {1} to rejoin main map.",
                        returnLocal.Name, returnLocal.Position);
                    _visitedTransitions.Remove(returnLocal.Id);
                    _unreachablePositions.Clear();
                    if (await TryTakeAreaTransitionAsync(returnLocal, $"Local island return '{returnLocal.Name}'"))
                        return true;
                }
                else
                {
                    var nearbyTransitions = LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                        .Where(t => t != null && t.IsValid && t.Distance <= 150f)
                        .Select(t =>
                        {
                            Vector2i tw = ExilePather.IsWalkable(t.Position) ? t.Position : ExilePather.FastWalkablePositionFor(t.Position, 25, true);
                            float pd = tw != Vector2i.Zero ? ExilePather.PathDistance(retStart, tw) : -1f;
                            return $"'{t.Name}'@{t.Position}(d={t.Distance:F0},tgt={t.IsTargetable},type={t.TransitionType},dest={t.Destination?.Id ?? "null"},tw={tw},pd={pd:F0})";
                        })
                        .ToList();
                    if (nearbyTransitions.Count > 0 && (!_localIslandDiagSw.IsRunning || _localIslandDiagSw.ElapsedMilliseconds >= 5000))
                    {
                        _localIslandDiagSw.Restart();
                        Log.WarnFormat("[ZoneExplorerTask] Sub-island exhausted at {0} but no returnLocal matched. Nearby transitions: {1}",
                            myPos, string.Join(" | ", nearbyTransitions));
                    }
                }

                // 3c. Closed DoorAuto / TriggerableBlockage opener (e.g. The Black Chambers G3_17):
                // ExilePather marks closed DoorAuto tiles unwalkable, so ZoneExplorerTask exhausts the room's frontier.
                // Walk up to the nearest reachable closed DoorAuto, open it, reload ExilePather, and continue exploring.
                var closedDoorAuto = LokiPoe.ObjectManager.GetObjectsByType<TriggerableBlockage>()
                    .Where(b => b != null && b.IsValid && !b.IsOpened && b.IsTargetable &&
                                !_blacklistedDoorAutoIds.Contains(b.Id) &&
                                (b.Metadata ?? string.Empty).Contains("DoorAuto", StringComparison.OrdinalIgnoreCase))
                    .Select(b => new
                    {
                        Door = b,
                        Approach = ExilePather.IsWalkable(b.Position) ? b.Position : ExilePather.FastWalkablePositionFor(b.Position, 35, true)
                    })
                    .Where(x => x.Approach != Vector2i.Zero && ExilePather.PathExistsBetween(retStart, x.Approach))
                    .OrderBy(x => x.Door.Distance)
                    .FirstOrDefault();
                if (closedDoorAuto != null)
                {
                    var door = closedDoorAuto.Door;
                    if (door.Distance > 22f && myPos.Distance(closedDoorAuto.Approach) > 12f)
                    {
                        if (PlayerMoverManager.Current != null && PlayerMoverManager.Current.MoveTowards(closedDoorAuto.Approach))
                        {
                            await Coroutine.Sleep(40);
                            return true;
                        }
                    }
                    else
                    {
                        _doorAutoAttempts.TryGetValue(door.Id, out int attempts);
                        attempts++;
                        _doorAutoAttempts[door.Id] = attempts;
                        Log.InfoFormat("[ZoneExplorerTask] Opening closed DoorAuto (Id={0}) at {1} (dist={2:F1}, attempt {3}/4)...",
                            door.Id, door.Position, door.Distance, attempts);
                        await Coroutines.InteractWith(door, false);
                        await Coroutine.Sleep(220);
                        if (door.IsOpened)
                        {
                            if (BotManager.IsRunning && LokiPoe.IsInGame && LokiPoe.Me != null &&
                                !LokiPoe.StateManager.IsAreaLoadingStateActive && LokiPoe.LocalData.AreaHash != 0)
                            {
                                ExilePather.Reload(true);
                            }
                            _waypoints.Clear();
                            _currentWaypointIndex = 0;
                            _unreachablePositions.Clear();
                            _blacklistedBfsCells.Clear();
                            Log.InfoFormat("[ZoneExplorerTask] DoorAuto (Id={0}) opened; reloaded ExilePather and cleared waypoints.", door.Id);
                        }
                        else if (attempts >= 4)
                        {
                            _blacklistedDoorAutoIds.Add(door.Id);
                            Log.WarnFormat("[ZoneExplorerTask] DoorAuto (Id={0}) did not open after {1} attempts; blacklisting.", door.Id, attempts);
                        }
                        return true;
                    }
                }

                // Ultimate dead-end pocket fallback: only Town Portal out if we are truly trapped on a disconnected island
                // (at least one zone landmark has PathExistsBetween == false) and no reachable local return transition exists.
                bool trappedOnDisconnectedPocket = _zoneLandmarks.Any(l =>
                    l != null && l.WalkablePosition != Vector2i.Zero &&
                    !ExilePather.PathExistsBetween(retStart, l.WalkablePosition));
                string curZoneId = LokiPoe.CurrentWorldArea?.Id ?? string.Empty;
                bool inG314SecretRoom = string.Equals(curZoneId, "G3_14", StringComparison.OrdinalIgnoreCase) &&
                    LokiPoe.ObjectManager.GetObjectsByType<NetworkObject>()
                        .Any(o => o != null && o.IsValid && o.Distance <= 150f &&
                                  (o.Metadata ?? string.Empty).Contains("SecretRoomMinimapIcon", StringComparison.OrdinalIgnoreCase));
                bool isExcludedFromPocketFastExit =
                    string.Equals(curZoneId, "P1_6", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(curZoneId, "G3_2_2", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(curZoneId, "G3_6_1", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(curZoneId, "G3_6_2", StringComparison.OrdinalIgnoreCase) ||
                    (string.Equals(curZoneId, "G3_14", StringComparison.OrdinalIgnoreCase) && !inG314SecretRoom) ||
                    string.Equals(curZoneId, "G3_17", StringComparison.OrdinalIgnoreCase) ||
                    LokiPoe.CurrentWorldArea?.IsMap == true;
                bool hasUnexploredConnectedBfs = _layer0Grid != null &&
                    _layer0Grid.FindNearestUnexploredCellBfs(
                        retStart.X,
                        retStart.Y,
                        out _,
                        (x, y) => IsUnreachablePosition(new Vector2i(x, y), 24) || IsBfsCellBlacklisted(_explorerAreaHash, x, y, 24),
                        24);
                bool enoughVisitedForPocketExit = _visitedPositions.Count >= 12 || inG314SecretRoom;
                if (!hasUnexploredConnectedBfs && !isExcludedFromPocketFastExit && trappedOnDisconnectedPocket && enoughVisitedForPocketExit && LokiPoe.InGameState.CanOpenTownPortal &&
                    await TryHybridFastExitZoneAsync(string.Empty, $"exhausted pocket in '{LokiPoe.CurrentWorldArea?.Id}'"))
                {
                    return true;
                }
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
            Log.InfoFormat("[ZoneExplorerTask] Taking {0} (attempt {1}/4)...", description, attempts);
            bool ok = await Coroutines.InteractWith(transition, false);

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
                foreach (var returnTrans in LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                    .Where(t => t != null && t.IsValid && t.Position.Distance(arrivalPos) <= 65f))
                {
                    _visitedTransitions.Add(returnTrans.Id);
                }
                Log.InfoFormat("[ZoneExplorerTask] In-zone transition '{0}' arrived at {1}; blacklisted return transitions within 65f.",
                    transition.Name, arrivalPos);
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

        private bool IsPointBlockedFromOrigin(Vector2i origin, Vector2i pt, List<TriggerableBlockage> closedDoors)
        {
            long nowMs = _exploreEpochSw.ElapsedMilliseconds;
            Vector2i pd = pt - origin;
            foreach (var b in _blockedExploreDirs)
            {
                if (b.ExpireMs > nowMs && ((long)pd.X * b.Dir.X + (long)pd.Y * b.Dir.Y) > 0)
                    return true;
            }

            if (closedDoors != null)
            {
                foreach (var door in closedDoors)
                {
                    Vector2i toDoor = door.Position - origin;
                    Vector2i pastDoor = pt - door.Position;
                    if (((long)pd.X * toDoor.X + (long)pd.Y * toDoor.Y) > 0 &&
                        ((long)pastDoor.X * toDoor.X + (long)pastDoor.Y * toDoor.Y) > 0)
                        return true;
                }
            }

            return false;
        }

        private static readonly Dictionary<string, uint> _waterwayObstaclesByKey = new Dictionary<string, uint>(StringComparer.Ordinal);
        private static uint _waterwayObstacleAreaHash;
        private static readonly Stopwatch _waterwaySyncSw = Stopwatch.StartNew();

        private static void ClearWaterwayObstacles()
        {
            if (_waterwayObstaclesByKey.Count > 0)
            {
                foreach (uint id in _waterwayObstaclesByKey.Values)
                {
                    try { ExilePather.RemoveObstacle(id); } catch { }
                }
                _waterwayObstaclesByKey.Clear();
                try { ExilePather.UpdateObstacles(); } catch { }
            }
            _waterwayObstacleAreaHash = 0;
        }

        private static void SyncWaterwayObstacles(uint currentHash)
        {
            string areaId = LokiPoe.CurrentWorldArea?.Id ?? string.Empty;
            if (!areaId.Equals("G3_2_2", StringComparison.OrdinalIgnoreCase))
            {
                ClearWaterwayObstacles();
                return;
            }

            if (_waterwayObstacleAreaHash != 0 && _waterwayObstacleAreaHash != currentHash)
            {
                ClearWaterwayObstacles();
            }

            if (_waterwayObstacleAreaHash == currentHash && _waterwaySyncSw.ElapsedMilliseconds < 1500)
                return;
            _waterwaySyncSw.Restart();

            // Cache Waterway_Water box obstacles per AreaHash so leaving the ~210f Network Bubble
            // does NOT wipe known flooded canals from ExilePather; only remove when visibly drained (IsOpened).
            var visibleWaters = LokiPoe.ObjectManager.GetObjectsByType<TriggerableBlockage>()
                .Where(b => b != null && b.IsValid &&
                            b.Metadata != null && b.Metadata.Contains("Waterway_Water", StringComparison.OrdinalIgnoreCase) &&
                            b.BoundsMax.X > b.BoundsMin.X && b.BoundsMax.Y > b.BoundsMin.Y)
                .ToList();

            bool changed = false;
            foreach (var w in visibleWaters)
            {
                string key = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "{0},{1}:{2},{3}", w.BoundsMin.X, w.BoundsMin.Y, w.BoundsMax.X, w.BoundsMax.Y);

                if (w.IsOpened)
                {
                    if (_waterwayObstaclesByKey.TryGetValue(key, out uint existingRef))
                    {
                        try { ExilePather.RemoveObstacle(existingRef); } catch { }
                        _waterwayObstaclesByKey.Remove(key);
                        changed = true;
                    }
                }
                else if (!_waterwayObstaclesByKey.ContainsKey(key))
                {
                    try
                    {
                        uint r = ExilePather.AddBoxObstacle(w.BoundsMin, w.BoundsMax, "Waterway_Water");
                        if (r != 0)
                        {
                            _waterwayObstaclesByKey[key] = r;
                            changed = true;
                        }
                    }
                    catch { }
                }
            }

            _waterwayObstacleAreaHash = currentHash;
            if (changed)
            {
                try { ExilePather.UpdateObstacles(); } catch { }
                Log.InfoFormat("[ZoneExplorerTask] Synced {0} cached Waterway_Water box obstacles into ExilePather.", _waterwayObstaclesByKey.Count);
            }
        }

        private void BuildZoneExplorationGrid(Vector2i origin, uint areaHash)
        {
            if (areaHash != _explorerAreaHash)
            {
                _stuckPocketZones.Clear();
                try { ForbiddenRitesBot.EnsureExilePatherLoadedForCurrentArea(); } catch { }
            }
            long pocketNowMs = _exploreEpochSw.ElapsedMilliseconds;
            _stuckPocketZones.RemoveAll(z => z.ExpireMs <= pocketNowMs);
            _explorerAreaHash = areaHash;
            _waypoints.Clear();
            _currentWaypointIndex = 0;
            _waypointSw.Restart();

            bool isMapSweep = LokiPoe.CurrentWorldArea?.IsMap == true;
            int step = isMapSweep ? 135 : 80;
            int visitedRadius = isMapSweep ? 112 : 72;
            int minCandidateSpacing = isMapSweep ? 105 : 72;
            const int maxRings = 16;
            var gridBudgetSw = Stopwatch.StartNew();
            var probedGridCells = new HashSet<(int, int)>();

            var closedDoors = LokiPoe.ObjectManager.GetObjectsByType<TriggerableBlockage>()
                .Where(b => b != null && b.IsValid && !b.IsOpened && origin.Distance(b.Position) <= 60f)
                .ToList();

            var candidates = new List<Vector2i>();
            Vector2i pathOrigin = ExilePather.IsWalkable(origin)
                ? origin
                : ExilePather.FastWalkablePositionFor(origin, 25, true);
            if (pathOrigin == Vector2i.Zero)
                pathOrigin = origin;

            // Build list of search origins: start with current player position, then nearest unexhausted frontier breadcrumbs
            // so contiguous local pockets are cleared before leaping across the map.
            var searchOrigins = new List<Vector2i> { origin };
            if (_visitedPositions.Count > 2)
            {
                foreach (var bc in _visitedPositions.OrderBy(p => p.Distance(origin)))
                {
                    if (searchOrigins.All(o => o.Distance(bc) > 95))
                    {
                        searchOrigins.Add(bc);
                        if (searchOrigins.Count >= 8)
                            break;
                    }
                }
            }

            for (int originIdx = 0; originIdx < searchOrigins.Count; originIdx++)
            {
                var center = searchOrigins[originIdx];
                if (originIdx > 0 && gridBudgetSw.ElapsedMilliseconds >= 220)
                    break;
                for (int r = 1; r <= maxRings; r++)
                {
                    if ((originIdx > 0 && gridBudgetSw.ElapsedMilliseconds >= 220) ||
                        (r >= 8 && gridBudgetSw.ElapsedMilliseconds >= 350))
                        break;
                    for (int dx = -r; dx <= r; dx++)
                    {
                        for (int dy = -r; dy <= r; dy++)
                        {
                            if (Math.Abs(dx) != r && Math.Abs(dy) != r)
                                continue;

                            Vector2i pt = new Vector2i(center.X + dx * step, center.Y + dy * step);
                            if (!probedGridCells.Add((pt.X / 64, pt.Y / 64)))
                                continue;
                            if (IsPointBlockedFromOrigin(origin, pt, closedDoors))
                                continue;
                            if (_stuckPocketZones.Any(z => z.Pos.Distance(pt) <= 90f))
                                continue;
                            if (IsAlreadyVisited(pt, visitedRadius) || IsUnreachablePosition(pt, 48))
                                continue;

                            Vector2i walkable = ExilePather.FastWalkablePositionFor(pt, 16, true);
                            if (walkable != Vector2i.Zero &&
                                !_stuckPocketZones.Any(z => z.Pos.Distance(walkable) <= 90f) &&
                                !IsAlreadyVisited(walkable, visitedRadius) &&
                                !IsUnreachablePosition(walkable, 48) &&
                                candidates.All(c => c.Distance(walkable) > minCandidateSpacing))
                            {
                                // Decision 4: Enforce PathExistsBetween across ALL rings so disconnected sub-areas/cliffs are never queued!
                                if (!ExilePather.PathExistsBetween(pathOrigin, walkable))
                                    continue;

                                candidates.Add(walkable);
                            }
                        }
                    }

                    if (candidates.Count >= 32 && r >= 6)
                        break;
                }

                if (candidates.Count >= 16)
                    break;
            }

            bool isFarmZone = FarmFallbackCoordinator.IsFarmModeActive &&
                              string.Equals(FarmFallbackCoordinator.FarmTargetAreaId, LokiPoe.CurrentWorldArea?.Id, StringComparison.OrdinalIgnoreCase);

            // In Farm Mode, never erase _visitedPositions; pull any remaining unvisited _farmInitialTargets instead!
            if (candidates.Count == 0 && isFarmZone && _farmGridAreaHash == areaHash && _farmInitialTargets.Count > 0)
            {
                foreach (var pt in _farmInitialTargets)
                {
                    if (!IsAlreadyVisited(pt, 48) &&
                        !IsUnreachablePosition(pt, 48) &&
                        ExilePather.PathExistsBetween(pathOrigin, pt) &&
                        candidates.All(c => c.Distance(pt) > 45))
                        candidates.Add(pt);
                }
            }

            // Decision 4: Preserve _visitedPositions on local frontier exhaustion!
            // 1) Clear temporary blocks/unreachable cache and un-suppress reachable Local stairs/transitions first;
            // 2) Widen ring step (step=110, 34 rings across spaced breadcrumbs) with PathExistsBetween BEFORE pruning _visitedPositions!
            if (candidates.Count == 0 && !isFarmZone && _visitedPositions.Count > 4)
            {
                _blockedExploreDirs.Clear();
                _stuckPocketZones.Clear();
                _unreachablePositions.Clear();

                bool hasReadyLocalTransition = false;
                foreach (var localT in LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                    .Where(t => t != null && t.IsValid && t.IsTargetable && string.Equals(t.TransitionType.ToString(), "Local", StringComparison.OrdinalIgnoreCase)))
                {
                    Vector2i tw = ExilePather.IsWalkable(localT.Position) ? localT.Position : ExilePather.FastWalkablePositionFor(localT.Position, 25, true);
                    if (tw != Vector2i.Zero && ExilePather.PathDistance(pathOrigin, tw) < 1_000_000f)
                    {
                        _visitedTransitions.Remove(localT.Id);
                        _inZoneArrivalOrigins.RemoveAll(o => localT.Position.Distance(o) <= 75f);
                        hasReadyLocalTransition = true;
                    }
                }

                if (!hasReadyLocalTransition)
                {
                    const int wideStep = 110;
                    const int maxWideRings = 20;
                    var wideOrigins = new List<Vector2i> { origin };
                    foreach (var bc in _visitedPositions.OrderByDescending(p => p.Distance(_zoneEntryOrigin)))
                    {
                        if (wideOrigins.All(o => o.Distance(bc) > 120))
                        {
                            wideOrigins.Add(bc);
                            if (wideOrigins.Count >= 8)
                                break;
                        }
                    }

                    foreach (var wCenter in wideOrigins)
                    {
                        if (gridBudgetSw.ElapsedMilliseconds >= 500)
                            break;
                        for (int r = 1; r <= maxWideRings; r++)
                        {
                            if (gridBudgetSw.ElapsedMilliseconds >= 500)
                                break;
                            for (int dx = -r; dx <= r; dx++)
                            {
                                for (int dy = -r; dy <= r; dy++)
                                {
                                    if (Math.Abs(dx) != r && Math.Abs(dy) != r)
                                        continue;

                                    Vector2i pt = new Vector2i(wCenter.X + dx * wideStep, wCenter.Y + dy * wideStep);
                                    if (!probedGridCells.Add((pt.X / 64, pt.Y / 64)))
                                        continue;
                                    if (IsAlreadyVisited(pt, 95))
                                        continue;
                                    Vector2i walkable = ExilePather.FastWalkablePositionFor(pt, 16, true);
                                    if (walkable != Vector2i.Zero &&
                                        !IsAlreadyVisited(walkable, 95) &&
                                        candidates.All(c => c.Distance(walkable) > 55) &&
                                        ExilePather.PathExistsBetween(pathOrigin, walkable))
                                    {
                                        candidates.Add(walkable);
                                    }
                                }
                            }
                            if (candidates.Count >= 20)
                                break;
                        }
                        if (candidates.Count >= 20)
                            break;
                    }

                    // Layer0 BFS frontier fallback when wide-ring scan found 0 candidates (zero breadcrumb pruning!)
                    if (candidates.Count == 0 && _layer0Grid != null)
                    {
                        var combinedBfsBlacklist = new List<Vector2i>(_unreachablePositions.Count + _blacklistedBfsCells.Count);
                        combinedBfsBlacklist.AddRange(_unreachablePositions);
                        if (_blacklistedBfsAreaHash == areaHash)
                            combinedBfsBlacklist.AddRange(_blacklistedBfsCells);
                        int initialBlacklistCount = combinedBfsBlacklist.Count;

                        if (TryPickPathableBfsCell(
                            _layer0Grid,
                            pathOrigin,
                            combinedBfsBlacklist,
                            cell => ExilePather.IsWalkable(cell) ? cell : ExilePather.FastWalkablePositionFor(cell, 28, true),
                            walkable =>
                            {
                                if (!ExilePather.PathExistsBetween(pathOrigin, walkable))
                                    return false;
                                float pd = ExilePather.PathDistance(pathOrigin, walkable);
                                return !float.IsNaN(pd) && !float.IsInfinity(pd) && pd < 1_000_000f;
                            },
                            out Vector2i bfsWalkable,
                            minDistanceFromStart: 25,
                            maxAttempts: 12,
                            blockRadius: 24))
                        {
                            candidates.Add(bfsWalkable);
                            Log.InfoFormat("[ZoneExplorerTask] Layer0 BFS frontier found connected unexplored cell @ {0}.", bfsWalkable);
                        }

                        for (int bi = initialBlacklistCount; bi < combinedBfsBlacklist.Count; bi++)
                        {
                            var failedCell = combinedBfsBlacklist[bi];
                            RecordUnreachablePosition(failedCell);
                            RecordBlacklistedBfsCell(areaHash, failedCell);
                        }
                    }
                }
            }

            // Closed-door wing expansion: when local frontier candidates are sparse (< 3), seed walkable approaches to nearby explorable closed doors.
            if (candidates.Count < 3)
            {
                try
                {
                    BlockedDoorTracker.SyncAreaHash(areaHash);
                    var explorableDoors = LokiPoe.ObjectManager.GetObjectsByType<TriggerableBlockage>()
                        .Where(tb => tb != null && tb.IsValid &&
                                     !BlockedDoorTracker.Contains(tb.Id) &&
                                     !_blacklistedDoorAutoIds.Contains(tb.Id) &&
                                     IsExplorableClosedDoor(tb.Name, tb.Metadata, tb.IsDoor, tb.IsOpened, tb.IsTargetable) &&
                                     pathOrigin.Distance(tb.Position) <= 450f &&
                                     !IsAlreadyVisited(tb.Position, 40) &&
                                     _unreachablePositions.All(u => u.Distance(tb.Position) > 30))
                        .OrderBy(tb => pathOrigin.Distance(tb.Position));

                    int seededDoors = 0;
                    foreach (var tb in explorableDoors)
                    {
                        Vector2i approach = ExilePather.FastWalkablePositionFor(tb.Position, 24, true);
                        if (approach == Vector2i.Zero ||
                            candidates.Any(c => c.Distance(approach) <= 35) ||
                            !ExilePather.PathExistsBetween(pathOrigin, approach))
                            continue;

                        candidates.Add(approach);
                        seededDoors++;
                        if (seededDoors >= 4)
                            break;
                    }
                    if (seededDoors > 0)
                        Log.InfoFormat("[ZoneExplorerTask] Seeded {0} closed-door frontier approach(es) to expand unexplored wing(s).", seededDoors);
                }
                catch { }
            }

            // Seed _waypoints with uncleansed Ritual Altars across all zones (R2 full POI)
            {
                try
                {
                    foreach (var rit in LokiPoe.ObjectManager.Objects
                        .Where(o => o != null && o.IsValid &&
                                    (o.Metadata.Contains("RitualRuneInteractable", StringComparison.OrdinalIgnoreCase) ||
                                     o.Metadata.Contains("RitualRuneObject", StringComparison.OrdinalIgnoreCase) ||
                                     o.Metadata.Contains("CanopyRitualAltar", StringComparison.OrdinalIgnoreCase) ||
                                     o.Name.Contains("Ritual", StringComparison.OrdinalIgnoreCase)))
                        .OrderBy(o => origin.Distance(o.Position)))
                    {
                        var sm = rit.Components.StateMachineComponent;
                        var curState = sm?.StageStates?.FirstOrDefault(s => s.Name.Equals("current_state", StringComparison.OrdinalIgnoreCase));
                        if (curState != null && curState.Value >= 2)
                            continue;

                        Vector2i walkable = ExilePather.FastWalkablePositionFor(rit.Position, 28, true);
                        if (walkable != Vector2i.Zero && !IsAlreadyVisited(walkable, 48) && ExilePather.PathExistsBetween(pathOrigin, walkable))
                        {
                            if (_waypoints.All(w => w.Distance(walkable) > 45))
                            {
                                _waypoints.Add(walkable);
                                Log.InfoFormat("[ZoneExplorerTask] Seeded uncleansed Ritual Altar @ {0} into exploration queue.", walkable);
                            }
                        }
                    }
                }
                catch { }
            }

            // In Farm Mode, include Quest/Sleeping/Optional landmarks in `candidates` so we sweep through them naturally without criss-crossing the whole map first.
            bool isEndgameMapZone = LokiPoe.CurrentWorldArea?.IsMap == true;
            if (isEndgameMapZone)
            {
                // Logical 3-Stage Endgame Radar Tour:
                // 1) Delirium Mirror / Elder Madox FIRST (empowers the rest of the map clear)
                // 2) Greedy Nearest-Neighbor sweep across all League POIs (Breach, Shrine, Essence, Strongbox, Ritual, Abyss, Verisium, Wisp, OptionalOrSide)
                // 3) Map Boss Arena / Precursor Beacon LAST so the map finishes cleanly on the Boss!
                bool skipVenomMapPoi = false;
                string mapZoneId = LokiPoe.CurrentWorldArea?.Id ?? string.Empty;
                var allMapPois = new List<(Vector2i Pos, string Tag)>();

                foreach (var questLm in _zoneLandmarks
                    .Where(l => l != null &&
                                (l.Category == Poe2RadarLandmarkScanner.LandmarkCategory.QuestOrBossBonus ||
                                 l.Category == Poe2RadarLandmarkScanner.LandmarkCategory.OptionalOrSide) &&
                                !IsLandmarkSuppressed(l.WalkablePosition) &&
                                !IsQuestOrBossLandmarkVisited(l, 48) &&
                                !IsPointBlockedFromOrigin(origin, l.WalkablePosition, closedDoors)))
                {
                    Vector2i targetPos = GetQuestOrBossLandmarkTarget(questLm);
                    if (targetPos != Vector2i.Zero &&
                        !IsUnreachablePosition(targetPos) &&
                        ExilePather.PathExistsBetween(pathOrigin, targetPos) &&
                        allMapPois.All(p => p.Pos.Distance(targetPos) > 45))
                    {
                        allMapPois.Add((targetPos, $"{questLm.Label} {questLm.TilePath}"));
                    }
                }

                foreach (var sleepPoi in Poe2RadarLandmarkScanner.ScanSleepingPois(_zoneEntryOrigin))
                {
                    if (ShouldIgnoreSleepingPoi(sleepPoi, mapZoneId, skipVenomMapPoi))
                        continue;
                    if (sleepPoi.Category != Poe2RadarLandmarkScanner.LandmarkCategory.QuestOrBossBonus &&
                        sleepPoi.Category != Poe2RadarLandmarkScanner.LandmarkCategory.OptionalOrSide)
                        continue;
                    Vector2i spPos = sleepPoi.WalkablePosition;
                    if (spPos != Vector2i.Zero &&
                        !IsAlreadyVisited(spPos, 48) &&
                        !IsUnreachablePosition(spPos) &&
                        ExilePather.PathExistsBetween(pathOrigin, spPos) &&
                        allMapPois.All(p => p.Pos.Distance(spPos) > 45))
                    {
                        allMapPois.Add((spPos, $"{sleepPoi.Label} {sleepPoi.TilePath}"));
                    }
                }

                static bool IsDeliriumStarterTag(string tag) =>
                    tag.IndexOf("Affliction", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    tag.IndexOf("Delirium", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    tag.IndexOf("Madox", StringComparison.OrdinalIgnoreCase) >= 0;

                static bool IsBossOrBeaconTag(string tag) =>
                    tag.IndexOf("Boss", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    tag.IndexOf("TowerCompletion", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    tag.IndexOf("PrecursorBeacon", StringComparison.OrdinalIgnoreCase) >= 0;

                var deliriumStage = allMapPois.Where(p => IsDeliriumStarterTag(p.Tag)).OrderBy(p => origin.Distance(p.Pos)).ToList();
                var leaguePool = allMapPois.Where(p => !IsDeliriumStarterTag(p.Tag) && !IsBossOrBeaconTag(p.Tag)).ToList();
                var bossStage = allMapPois.Where(p => !IsDeliriumStarterTag(p.Tag) && IsBossOrBeaconTag(p.Tag)).ToList();

                var orderedMapTour = new List<Vector2i>();
                Vector2i tourCursor = origin;
                foreach (var d in deliriumStage)
                {
                    orderedMapTour.Add(d.Pos);
                    tourCursor = d.Pos;
                }
                if (AtlasProgressionService.IsBossRushSprintActive())
                {
                    // During active timed Delirium Mirror fog, push toward the Boss Arena FIRST before sweeping saved League POIs.
                    foreach (var b in bossStage.OrderBy(p => tourCursor.Distance(p.Pos)))
                    {
                        orderedMapTour.Add(b.Pos);
                        tourCursor = b.Pos;
                    }
                }
                while (leaguePool.Count > 0)
                {
                    int nextIdx = 0;
                    float bestD = float.MaxValue;
                    for (int i = 0; i < leaguePool.Count; i++)
                    {
                        float d = tourCursor.Distance(leaguePool[i].Pos);
                        if (d < bestD)
                        {
                            bestD = d;
                            nextIdx = i;
                        }
                    }
                    Vector2i picked = leaguePool[nextIdx].Pos;
                    leaguePool.RemoveAt(nextIdx);
                    orderedMapTour.Add(picked);
                    tourCursor = picked;
                }
                if (!AtlasProgressionService.IsBossRushSprintActive())
                {
                    foreach (var b in bossStage.OrderBy(p => tourCursor.Distance(p.Pos)))
                    {
                        orderedMapTour.Add(b.Pos);
                        tourCursor = b.Pos;
                    }
                }

                foreach (var tourPos in orderedMapTour)
                {
                    if (isFarmZone)
                    {
                        if (candidates.All(c => c.Distance(tourPos) > 45))
                            candidates.Add(tourPos);
                    }
                    else if (_waypoints.All(w => w.Distance(tourPos) > 45))
                    {
                        _waypoints.Add(tourPos);
                    }
                }
            }
            else
            {
                foreach (var questLm in _zoneLandmarks
                    .Where(l => l != null &&
                                (l.Category == Poe2RadarLandmarkScanner.LandmarkCategory.QuestOrBossBonus ||
                                 l.Category == Poe2RadarLandmarkScanner.LandmarkCategory.OptionalOrSide) &&
                                !IsLandmarkSuppressed(l.WalkablePosition) &&
                                !IsQuestOrBossLandmarkVisited(l, 48) &&
                                !IsPointBlockedFromOrigin(origin, l.WalkablePosition, closedDoors))
                    .OrderBy(l => l.Category == Poe2RadarLandmarkScanner.LandmarkCategory.QuestOrBossBonus ? 0 : 1)
                    .ThenBy(l => origin.Distance(l.WalkablePosition)))
                {
                    Vector2i targetPos = GetQuestOrBossLandmarkTarget(questLm);
                    if (targetPos != Vector2i.Zero &&
                        !IsUnreachablePosition(targetPos) &&
                        ExilePather.PathExistsBetween(pathOrigin, targetPos))
                    {
                        if (isFarmZone)
                        {
                            if (candidates.All(c => c.Distance(targetPos) > 45))
                                candidates.Add(targetPos);
                        }
                        else if (_waypoints.All(w => w.Distance(targetPos) > 45))
                        {
                            _waypoints.Add(targetPos);
                        }
                    }
                }

                bool skipVenomGridPoi = Poe2CampaignSpeedrunRouter.GetActiveQuestTrackerTexts().Any(q =>
                    q.Contains("Take a Venom Draught", StringComparison.OrdinalIgnoreCase));
                string gridZoneId = LokiPoe.CurrentWorldArea?.Id ?? string.Empty;
                foreach (var sleepPoi in Poe2RadarLandmarkScanner.ScanSleepingPois(_zoneEntryOrigin))
                {
                    if (ShouldIgnoreSleepingPoi(sleepPoi, gridZoneId, skipVenomGridPoi))
                        continue;
                    if (!IsAlreadyVisited(sleepPoi.WalkablePosition, 48))
                    {
                        if (isFarmZone)
                        {
                            if (candidates.All(c => c.Distance(sleepPoi.WalkablePosition) > 45))
                                candidates.Add(sleepPoi.WalkablePosition);
                        }
                        else if (_waypoints.All(w => w.Distance(sleepPoi.WalkablePosition) > 45) &&
                                 !IsUnreachablePosition(sleepPoi.WalkablePosition) &&
                                 ExilePather.PathExistsBetween(pathOrigin, sleepPoi.WalkablePosition))
                        {
                            _waypoints.Add(sleepPoi.WalkablePosition);
                        }
                    }
                }
            }

            if (!isFarmZone)
            {
                foreach (var exitLm in _zoneLandmarks
                    .Where(l => l.Category == Poe2RadarLandmarkScanner.LandmarkCategory.ForwardExit &&
                                !Poe2CampaignSpeedrunRouter.IsAreaBehindSpeedrunTarget(l.Label) &&
                                !IsLandmarkSuppressed(l.WalkablePosition) &&
                                !IsUnreachablePosition(l.WalkablePosition) &&
                                !IsAlreadyVisited(l.WalkablePosition, 48) &&
                                !IsPointBlockedFromOrigin(origin, l.WalkablePosition, closedDoors))
                    .OrderBy(l => origin.Distance(l.WalkablePosition)))
                {
                    if (_waypoints.All(w => w.Distance(exitLm.WalkablePosition) > 45) &&
                        ExilePather.PathExistsBetween(pathOrigin, exitLm.WalkablePosition))
                        _waypoints.Add(exitLm.WalkablePosition);
                }
            }

            // Decision 4: Order unvisited frontier nodes strongly toward unreached POE2Radar ForwardExit / QuestOrBossBonus landmark vectors
            // (and 0.40x spawn distance when no landmark exists; pure nearest-neighbor in Farm Mode)
            Vector2i goalLandmarkVec = Vector2i.Zero;
            if (!isFarmZone)
            {
                var unreachedExitLm = _zoneLandmarks
                    .Where(l => l != null &&
                                l.Category == Poe2RadarLandmarkScanner.LandmarkCategory.ForwardExit &&
                                !Poe2CampaignSpeedrunRouter.IsAreaBehindSpeedrunTarget(l.Label) &&
                                !IsLandmarkSuppressed(l.WalkablePosition) &&
                                !IsAlreadyVisited(l.WalkablePosition, 48))
                    .OrderByDescending(l => GetCampaignLandmarkPriority(l.Label, LokiPoe.CurrentWorldArea))
                    .ThenBy(l => origin.Distance(l.WalkablePosition))
                    .FirstOrDefault();
                if (unreachedExitLm != null)
                {
                    goalLandmarkVec = unreachedExitLm.WalkablePosition;
                }
                else
                {
                    var unvisitedQuestLm = _zoneLandmarks
                        .Where(l => l != null &&
                                    l.Category == Poe2RadarLandmarkScanner.LandmarkCategory.QuestOrBossBonus &&
                                    !(l.Label ?? string.Empty).Contains("Waypoint", StringComparison.OrdinalIgnoreCase) &&
                                    !(l.Label ?? string.Empty).Contains("Checkpoint", StringComparison.OrdinalIgnoreCase) &&
                                    !IsQuestOrBossLandmarkVisited(l, 48) &&
                                    !IsLandmarkSuppressed(l.WalkablePosition))
                        .OrderByDescending(l => GetCampaignLandmarkPriority(l.Label, LokiPoe.CurrentWorldArea))
                        .ThenBy(l => origin.Distance(l.WalkablePosition))
                        .FirstOrDefault();
                    if (unvisitedQuestLm != null)
                        goalLandmarkVec = GetQuestOrBossLandmarkTarget(unvisitedQuestLm);
                    else if (string.Equals(LokiPoe.CurrentWorldArea?.Id, "G4_8b", StringComparison.OrdinalIgnoreCase))
                    {
                        // In Arastas (G4_8b), The Excavation (G4_10) entrance is just south of Torvian's Boss arena
                        // and is not tagged by POE2Radar; bias frontier toward the Boss landmark if no exit is known.
                        var bossLm = _zoneLandmarks.FirstOrDefault(l => l != null &&
                            l.Category == Poe2RadarLandmarkScanner.LandmarkCategory.QuestOrBossBonus &&
                            (l.Label ?? string.Empty).Contains("Boss", StringComparison.OrdinalIgnoreCase));
                        if (bossLm != null)
                            goalLandmarkVec = bossLm.WalkablePosition;
                    }
                }
            }

            Vector2i cursorStart = (isEndgameMapZone || _waypoints.Count == 0) ? origin : _waypoints[_waypoints.Count - 1];
            Vector2i frontierSeedOrigin = _zoneEntryOrigin;
            bool frontierIsFarmZone = isFarmZone;
            if (isEndgameMapZone && AtlasProgressionService.IsBossRushSprintActive())
            {
                Vector2i mirrorOrigin = AtlasProgressionService.GetTimedDeliriumMirrorOrigin(areaHash);
                if (mirrorOrigin != Vector2i.Zero)
                {
                    frontierSeedOrigin = mirrorOrigin;
                    frontierIsFarmZone = false;
                }

                try
                {
                    var bossGridIcon = LokiPoe.InstanceInfo.MinimapIcons
                        .Where(i => i != null && i.MinimapIcon != null && i.LastSeenPosition != Vector2i.Zero &&
                                    (i.MinimapIcon.Name ?? string.Empty).Contains("Boss", StringComparison.OrdinalIgnoreCase) &&
                                    !IsAlreadyVisited(i.LastSeenPosition, 55) &&
                                    !IsLandmarkSuppressed(i.LastSeenPosition))
                        .OrderBy(i => origin.Distance(i.LastSeenPosition))
                        .FirstOrDefault();
                    if (bossGridIcon != null)
                    {
                        Vector2i walkBoss = ExilePather.IsWalkable(bossGridIcon.LastSeenPosition)
                            ? bossGridIcon.LastSeenPosition
                            : ExilePather.FastWalkablePositionFor(bossGridIcon.LastSeenPosition, 30, true);
                        goalLandmarkVec = walkBoss != Vector2i.Zero ? walkBoss : bossGridIcon.LastSeenPosition;
                    }
                    else
                    {
                        var bossGridLm = _zoneLandmarks
                            .Where(l => l != null &&
                                        l.Category == Poe2RadarLandmarkScanner.LandmarkCategory.QuestOrBossBonus &&
                                        ((l.Label ?? string.Empty).Contains("Boss", StringComparison.OrdinalIgnoreCase) ||
                                         (l.Label ?? string.Empty).Contains("Arena", StringComparison.OrdinalIgnoreCase)) &&
                                        !IsQuestOrBossLandmarkVisited(l, 48) &&
                                        !IsLandmarkSuppressed(l.WalkablePosition))
                            .OrderBy(l => origin.Distance(l.WalkablePosition))
                            .FirstOrDefault();
                        if (bossGridLm != null)
                            goalLandmarkVec = GetQuestOrBossLandmarkTarget(bossGridLm);
                    }
                }
                catch { }
            }
            var protectedLandmarks = new HashSet<Vector2i>(_waypoints);
            var orderedCandidates = OrderFrontierTourWithMomentum(
                cursorStart,
                frontierSeedOrigin,
                goalLandmarkVec,
                _activeSweepDir,
                candidates,
                frontierIsFarmZone);

            var closedForceFields = new List<Vector2i>();
            try
            {
                closedForceFields = LokiPoe.ObjectManager.GetObjectsByType<TriggerableBlockage>()
                    .Where(b => b != null && b.IsValid && !b.IsOpened && !b.IsTargetable &&
                                b.Metadata != null &&
                                (b.Metadata.Contains("ForceField", StringComparison.OrdinalIgnoreCase) ||
                                 b.Metadata.Contains("Forcewall", StringComparison.OrdinalIgnoreCase) ||
                                 b.Metadata.Contains("ArenaSpiritBarrier", StringComparison.OrdinalIgnoreCase)))
                    .Select(b => b.Position)
                    .Concat(LokiPoe.ObjectManager.Objects
                        .Where(o => o != null && o.IsValid && !o.IsTargetable &&
                                    (o.Metadata ?? string.Empty).Contains("DarknessBlocker", StringComparison.OrdinalIgnoreCase))
                        .Select(o => o.Position))
                    .ToList();
            }
            catch { }

            var validOrderedCandidates = new List<Vector2i>(orderedCandidates.Count);
            foreach (var chosen in orderedCandidates)
            {
                bool crossesClosedForceField = false;
                if (closedForceFields.Count > 0)
                {
                    try
                    {
                        var testPath = ExilePather.FindPath(LokiPoe.MyPosition, chosen, true);
                        if (testPath.Success && testPath.Path != null &&
                            testPath.Path.Any(node => closedForceFields.Any(ff => node.Distance(ff) <= 24f)))
                        {
                            crossesClosedForceField = true;
                        }
                    }
                    catch { }
                }
                if (!crossesClosedForceField &&
                    !IsUnreachablePosition(chosen) &&
                    ExilePather.PathExistsBetween(pathOrigin, chosen) &&
                    _waypoints.All(w => w.Distance(chosen) > 60) &&
                    validOrderedCandidates.All(w => w.Distance(chosen) > 60))
                {
                    validOrderedCandidates.Add(chosen);
                }
            }

            var prunedFrontier = PruneMicroWaypoints(
                cursorStart,
                validOrderedCandidates,
                protectedLandmarks,
                minStepDist: 110f,
                maxMergedSpan: 210f,
                minCollinearCos: 0.82f,
                canRaycast: (a, b) =>
                {
                    try { return ExilePather.Raycast(a, b, out _); }
                    catch { return false; }
                });
            _waypoints.AddRange(prunedFrontier);

            if (LokiPoe.CurrentWorldArea.IsMap &&
                LokiPoe.InstanceInfo.IsMapCompleted &&
                _waypoints.Count > 0 && _waypoints.Count <= 2 &&
                _waypoints.All(w => origin.Distance(w) > 550f) &&
                AtlasProgressionService.TryParseMonstersRemaining(out int scrapMonstersRem) &&
                scrapMonstersRem >= 0 && scrapMonstersRem <= 25)
            {
                Log.InfoFormat("[ZoneExplorerTask] Skipping {0} distant frontier scrap(s) (>550f) with IsMapCompleted=True and MonstersRemaining={1}.",
                    _waypoints.Count, scrapMonstersRem);
                _waypoints.Clear();
            }

            if (_waypoints.Count == 0)
            {
                if (!_frontierZeroHoldSw.IsRunning)
                    _frontierZeroHoldSw.Start();
            }
            else
            {
                _frontierZeroHoldSw.Reset();
            }
            _frontierExhaustedForCurrentArea = (_waypoints.Count == 0 && (_visitedPositions.Count >= 4 || _frontierZeroHoldSw.ElapsedMilliseconds >= 18000));
            if (_waypoints.Count == 0)
            {
                _gridExhaustedCooldownSw.Restart();
                _gridExhaustedPos = origin;
            }
            else
            {
                _gridExhaustedCooldownSw.Reset();
                _gridExhaustedPos = Vector2i.Zero;
            }
            Log.InfoFormat("[ZoneExplorerTask] Generated {0} UNVISITED frontier waypoints for AreaHash=0x{1:X} (Landmarks={2}, VisitedBreadcrumbs={3}).",
                _waypoints.Count, areaHash, _zoneLandmarks.Count, _visitedPositions.Count);
        }

        public static List<Vector2i> OrderFrontierTourWithMomentum(
            Vector2i origin,
            Vector2i zoneEntryOrigin,
            Vector2i goalLandmarkVec,
            Vector2i initialDirVec,
            IReadOnlyList<Vector2i> rawCandidates,
            bool isFarmZone)
        {
            var result = new List<Vector2i>();
            if (rawCandidates == null || rawCandidates.Count == 0)
                return result;

            var remaining = new List<Vector2i>(rawCandidates);
            Vector2i cursor = origin;
            double dirX = 0.0, dirY = 0.0;
            bool hasDir = false;

            Vector2i seedDir = initialDirVec;
            if (seedDir == Vector2i.Zero && zoneEntryOrigin != Vector2i.Zero && origin != zoneEntryOrigin)
                seedDir = new Vector2i(origin.X - zoneEntryOrigin.X, origin.Y - zoneEntryOrigin.Y);
            if (seedDir != Vector2i.Zero)
            {
                double sl = Math.Sqrt((double)seedDir.X * seedDir.X + (double)seedDir.Y * seedDir.Y);
                if (sl > 0.5)
                {
                    dirX = seedDir.X / sl;
                    dirY = seedDir.Y / sl;
                    hasDir = true;
                }
            }

            while (remaining.Count > 0)
            {
                int bestIdx = 0;
                double bestScore = double.MaxValue;
                for (int i = 0; i < remaining.Count; i++)
                {
                    Vector2i c = remaining[i];
                    double distFromCursor = cursor.Distance(c);
                    double dirTerm = 0.0;
                    if (hasDir && distFromCursor > 1.0)
                    {
                        double cx = (c.X - cursor.X) / distFromCursor;
                        double cy = (c.Y - cursor.Y) / distFromCursor;
                        double dot = cx * dirX + cy * dirY;
                        if (dot >= 0.35)
                            dirTerm = -(dot * 95.0);
                        else if (dot < 0.0)
                            dirTerm = (-dot) * 260.0;
                    }

                    double jumpPenalty = distFromCursor > 360.0 ? (distFromCursor - 360.0) * 0.65 : 0.0;
                    double score;
                    if (isFarmZone)
                    {
                        score = distFromCursor + dirTerm + jumpPenalty;
                    }
                    else if (goalLandmarkVec != Vector2i.Zero)
                    {
                        double distToGoal = c.Distance(goalLandmarkVec);
                        double distFromSpawn = zoneEntryOrigin != Vector2i.Zero ? zoneEntryOrigin.Distance(c) : 0.0;
                        score = (distFromCursor * 0.70) + (distToGoal * 0.65) - (distFromSpawn * 0.12) + dirTerm + jumpPenalty;
                    }
                    else
                    {
                        double distFromSpawn = zoneEntryOrigin != Vector2i.Zero ? zoneEntryOrigin.Distance(c) : 0.0;
                        score = (distFromCursor * 0.85) - (distFromSpawn * 0.18) + dirTerm + jumpPenalty;
                    }

                    if (score < bestScore)
                    {
                        bestScore = score;
                        bestIdx = i;
                    }
                }

                Vector2i chosen = remaining[bestIdx];
                remaining.RemoveAt(bestIdx);
                result.Add(chosen);

                double stepLen = cursor.Distance(chosen);
                if (stepLen >= 20.0)
                {
                    double nx = (chosen.X - cursor.X) / stepLen;
                    double ny = (chosen.Y - cursor.Y) / stepLen;
                    if (hasDir)
                    {
                        double bx = dirX * 0.45 + nx * 0.55;
                        double by = dirY * 0.45 + ny * 0.55;
                        double bl = Math.Sqrt(bx * bx + by * by);
                        if (bl > 1e-4)
                        {
                            dirX = bx / bl;
                            dirY = by / bl;
                        }
                    }
                    else
                    {
                        dirX = nx;
                        dirY = ny;
                        hasDir = true;
                    }
                }
                cursor = chosen;
            }

            return result;
        }

        public static List<Vector2i> PruneMicroWaypoints(
            Vector2i startPos,
            IReadOnlyList<Vector2i> orderedTour,
            ISet<Vector2i> protectedLandmarks = null,
            float minStepDist = 110f,
            float maxMergedSpan = 210f,
            float minCollinearCos = 0.82f,
            Func<Vector2i, Vector2i, bool> canRaycast = null)
        {
            var result = new List<Vector2i>();
            if (orderedTour == null || orderedTour.Count == 0)
                return result;
            if (orderedTour.Count <= 2)
            {
                result.AddRange(orderedTour);
                return result;
            }

            Vector2i anchor = startPos;
            for (int i = 0; i < orderedTour.Count; i++)
            {
                Vector2i cur = orderedTour[i];
                bool isLast = i == orderedTour.Count - 1;
                bool isProtected = protectedLandmarks != null && protectedLandmarks.Contains(cur);
                if (isLast || isProtected)
                {
                    result.Add(cur);
                    anchor = cur;
                    continue;
                }

                Vector2i next = orderedTour[i + 1];
                float d1 = anchor.Distance(cur);
                float span = anchor.Distance(next);
                if (d1 < minStepDist && span <= maxMergedSpan)
                {
                    float d2 = cur.Distance(next);
                    if (d1 > 1f && d2 > 1f)
                    {
                        double cos = (((double)(cur.X - anchor.X) * (next.X - cur.X)) +
                                      ((double)(cur.Y - anchor.Y) * (next.Y - cur.Y))) / (d1 * d2);
                        if (cos >= minCollinearCos && (canRaycast == null || canRaycast(anchor, next)))
                        {
                            continue;
                        }
                    }
                }

                result.Add(cur);
                anchor = cur;
            }

            return result;
        }

        public static int RemoveAtAndReselectWaypointIndex(
            Vector2i myPos,
            List<Vector2i> waypoints,
            int removeIndex,
            Vector2i activeSweepDir,
            float branchSwitchThreshold = 420f)
        {
            if (waypoints == null || waypoints.Count == 0)
                return 0;

            if (removeIndex >= 0 && removeIndex < waypoints.Count)
                waypoints.RemoveAt(removeIndex);

            if (waypoints.Count == 0)
                return 0;

            return SelectNextWaypointIndexWithHysteresis(
                myPos,
                waypoints,
                0,
                activeSweepDir,
                branchSwitchThreshold: branchSwitchThreshold,
                forceReselect: true);
        }

        public static int PruneAndPreserveWaypointIndex(
            Vector2i myPos,
            List<Vector2i> waypoints,
            int currentIndex,
            Vector2i activeSweepDir,
            Predicate<Vector2i> shouldPrune,
            float branchSwitchThreshold = 420f)
        {
            if (waypoints == null || waypoints.Count == 0)
                return 0;

            Vector2i prevTargetWp = (currentIndex >= 0 && currentIndex < waypoints.Count)
                ? waypoints[currentIndex]
                : Vector2i.Zero;
            waypoints.RemoveAll(shouldPrune);
            if (waypoints.Count == 0)
                return 0;

            int preservedIdx = prevTargetWp != Vector2i.Zero ? waypoints.IndexOf(prevTargetWp) : -1;
            bool prevTargetRemoved = preservedIdx < 0;
            return SelectNextWaypointIndexWithHysteresis(
                myPos,
                waypoints,
                preservedIdx >= 0 ? preservedIdx : 0,
                activeSweepDir,
                branchSwitchThreshold: branchSwitchThreshold,
                forceReselect: prevTargetRemoved);
        }

        public static int SelectNextWaypointIndexWithHysteresis(
            Vector2i myPos,
            IReadOnlyList<Vector2i> waypoints,
            int currentIndex,
            Vector2i activeSweepDir,
            float branchSwitchThreshold = 420f,
            bool forceReselect = false)
        {
            if (waypoints == null || waypoints.Count == 0)
                return 0;

            int clampedIdx = Math.Clamp(currentIndex, 0, waypoints.Count - 1);
            if (waypoints.Count == 1)
                return 0;

            if (!forceReselect && waypoints[clampedIdx].Distance(myPos) <= branchSwitchThreshold)
                return clampedIdx;

            double dirX = 0.0, dirY = 0.0;
            bool hasDir = false;
            if (activeSweepDir != Vector2i.Zero)
            {
                double dl = Math.Sqrt((double)activeSweepDir.X * activeSweepDir.X + (double)activeSweepDir.Y * activeSweepDir.Y);
                if (dl > 0.5)
                {
                    dirX = activeSweepDir.X / dl;
                    dirY = activeSweepDir.Y / dl;
                    hasDir = true;
                }
            }

            int bestIdx = clampedIdx;
            double bestScore = double.MaxValue;
            for (int i = 0; i < waypoints.Count; i++)
            {
                Vector2i wp = waypoints[i];
                double dist = myPos.Distance(wp);
                double dirTerm = 0.0;
                if (hasDir && dist > 1.0)
                {
                    double wx = (wp.X - myPos.X) / dist;
                    double wy = (wp.Y - myPos.Y) / dist;
                    double dot = wx * dirX + wy * dirY;
                    if (dot >= 0.2)
                        dirTerm = -(dot * 90.0);
                    else if (dot < 0.0)
                        dirTerm = (-dot) * 260.0;
                }

                double incumbentBonus = (!forceReselect && i == clampedIdx) ? -45.0 : 0.0;
                double score = dist + dirTerm + incumbentBonus;
                if (score < bestScore)
                {
                    bestScore = score;
                    bestIdx = i;
                }
            }

            return bestIdx;
        }

        /// <summary>
        /// Returns true when the player is inside an active Ritual encounter and outputs the Ritual Altar center.
        /// In PoE2 0.5.5, LokiPoe.InstanceInfo.Ritual.IsRitualActive can read false mid-encounter and
        /// RitualBlocker.IsOpened remains false even after completion, so check RitualRuneInteractable's
        /// StateMachineComponent (current_state == 2 or interaction_enabled == 0) within 120f.
        /// </summary>
        public static bool TryGetActiveRitualCenter(Vector2i myPos, out Vector2i ritualCenter)
        {
            ritualCenter = Vector2i.Zero;
            bool apiActive = false;
            try { apiActive = LokiPoe.InstanceInfo.Ritual.IsRitualActive; } catch { }

            try
            {
                NetworkObject nearestAltar = null;
                float bestDist = float.MaxValue;
                foreach (var obj in LokiPoe.ObjectManager.Objects)
                {
                    if (obj == null || !obj.IsValid)
                        continue;
                    float dist = obj.Position.Distance(myPos);
                    if (dist > 140f)
                        continue;
                    string meta = obj.Metadata ?? string.Empty;
                    if (!meta.Contains("RitualRuneInteractable", StringComparison.OrdinalIgnoreCase) &&
                        !meta.Contains("CanopyRitualAltar", StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (dist < bestDist)
                    {
                        bestDist = dist;
                        nearestAltar = obj;
                    }

                    var sm = obj.Components.StateMachineComponent;
                    if (sm == null) continue;
                    int curState = -1;
                    int interactEnabled = 1;
                    foreach (var s in sm.StageStates)
                    {
                        if (string.Equals(s.Name, "current_state", StringComparison.OrdinalIgnoreCase))
                            curState = s.Value;
                        else if (string.Equals(s.Name, "interaction_enabled", StringComparison.OrdinalIgnoreCase))
                            interactEnabled = s.Value;
                    }
                    if (curState == 2)
                    {
                        ritualCenter = obj.Position;
                        return true;
                    }
                }

                if (apiActive)
                {
                    if (nearestAltar != null)
                        ritualCenter = nearestAltar.Position;
                    return true;
                }
            }
            catch { }

            return apiActive;
        }

        public static bool IsActiveRitualArena(Vector2i myPos)
        {
            return TryGetActiveRitualCenter(myPos, out _);
        }

        /// <summary>
        /// Priority 3B: Detects free-roaming Azmeri Wisps (ParogDev/WhatsAnAzmeriWisp WispClassifier.cs:
        /// Metadata/Monsters/TormentedSpirits/TormentedSpiritofthe*) within 65f so the bot escorts them into Rares/Uniques.
        /// Ignores riding possession daemons ("PossesedDaemon" / "PossessedDaemon").
        /// </summary>
        public static bool TryGetActiveAzmeriWispTether(
            out Vector2i wispPos,
            out string wispName,
            out bool hasLiveMobsNearWisp)
        {
            wispPos = Vector2i.Zero;
            wispName = string.Empty;
            hasLiveMobsNearWisp = false;

            return ForbiddenRitesRoutine.RefreshAndGetActiveAzmeriWispTether(
                out wispPos,
                out wispName,
                out _,
                out hasLiveMobsNearWisp);
        }

        public static bool TryFindRoamingAzmeriWispEscortTarget(out Vector2i wispEscortPos, out string wispLabel)
        {
            return TryGetActiveAzmeriWispTether(out wispEscortPos, out wispLabel, out _);
        }

        public static bool IsRoamingAzmeriWispMetadata(string metadata, string name = "")
        {
            return ForbiddenRitesRoutine.IsRoamingAzmeriWispMetadata(metadata, name);
        }

        /// <summary>
        /// Priority 2: Automates opening the next playable Endgame Atlas node via LokiPoe.InGameState.AtlasUi + AtlasMapDeviceUi
        /// when in Hideout/Endgame Refuge and a Waystone is present in main inventory.
        /// </summary>
        public static async Task<bool> TryOpenEndgameAtlasNodeAsync()
        {
            try
            {
                if (!LokiPoe.InGameState.AtlasUi.IsOpened)
                    return false;

                var inv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main);
                var waystone = inv?.Items?.FirstOrDefault(i =>
                    i != null && i.IsValid &&
                    ((i.Class ?? string.Empty).Contains("Map", StringComparison.OrdinalIgnoreCase) ||
                     (i.Name ?? string.Empty).Contains("Waystone", StringComparison.OrdinalIgnoreCase)));
                if (waystone == null)
                    return false;

                if (!LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.IsOpened)
                {
                    var node = LokiPoe.InGameState.AtlasUi.UsableAtlasNodes?
                        .FirstOrDefault(n => n != null && n.CanBeUsed && !n.IsCompleted);
                    if (node == null)
                        return false;

                    string nodeName = node.Area?.Name ?? "AtlasNode";
                    Log.InfoFormat("[ZoneExplorerTask] Selecting playable Endgame Atlas node '{0}'...", nodeName);
                    LokiPoe.InGameState.AtlasUi.MoveToNode(node, 20);
                    await Coroutine.Sleep(300);
                    LokiPoe.InGameState.AtlasUi.OpenNodeInventory(node);
                    await Coroutine.Sleep(400);
                }

                if (LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.IsOpened)
                {
                    var mainCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
                    var deviceCtrl = LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.Waystone_InventoryControl;
                    if (mainCtrl != null && deviceCtrl != null)
                    {
                        if (deviceCtrl.Inventory?.Items == null || deviceCtrl.Inventory.Items.Count == 0)
                        {
                            mainCtrl.FastMove(waystone.LocalId, true, true);
                            await Coroutine.Sleep(300);
                        }
                        Log.Info("[ZoneExplorerTask] Activating AtlasMapDeviceUi.Traverse()!");
                        LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.Traverse();
                        await Coroutine.Sleep(600);
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                Log.DebugFormat("[ZoneExplorerTask] TryOpenEndgameAtlasNodeAsync handled: {0}", ex.Message);
            }
            return false;
        }
    }

    // =========================================================================
    // POE2Radar Spatial & Tactical Awareness Engine (Landmarks + SleepingObjects)
    // =========================================================================
}
