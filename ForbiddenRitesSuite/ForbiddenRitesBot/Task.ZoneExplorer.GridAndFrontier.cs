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

        public static bool ShouldBlacklistRepeatedBfsPick(
            uint lastAreaHash,
            uint currentAreaHash,
            Vector2i lastCell,
            Vector2i currentCell,
            int lastBreadcrumbs,
            int currentBreadcrumbs,
            int currentRepeatCount,
            out int nextRepeatCount,
            float sameCellRadius = 20f,
            int maxRepeats = 4)
        {
            if (currentAreaHash == 0 || currentCell == Vector2i.Zero)
            {
                nextRepeatCount = 0;
                return false;
            }
            if (lastAreaHash == currentAreaHash &&
                lastCell != Vector2i.Zero &&
                lastCell.Distance(currentCell) <= sameCellRadius &&
                lastBreadcrumbs == currentBreadcrumbs)
            {
                nextRepeatCount = currentRepeatCount + 1;
                return nextRepeatCount >= maxRepeats;
            }
            nextRepeatCount = 1;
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
        private static int _waterwayObstaclePatherGen = -1;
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
            _waterwayObstaclePatherGen = -1;
        }

        private static void SyncWaterwayObstacles(uint currentHash)
        {
            string areaId = LokiPoe.CurrentWorldArea?.Id ?? string.Empty;
            if (!areaId.Equals("G3_2_2", StringComparison.OrdinalIgnoreCase))
            {
                ClearWaterwayObstacles();
                return;
            }

            int patherGen = ForbiddenRitesBot.PatherReloadGeneration;
            if ((_waterwayObstacleAreaHash != 0 && _waterwayObstacleAreaHash != currentHash) ||
                (_waterwayObstaclePatherGen != -1 && _waterwayObstaclePatherGen != patherGen))
            {
                ClearWaterwayObstacles();
            }

            if (_waterwayObstacleAreaHash == currentHash && _waterwayObstaclePatherGen == patherGen && _waterwaySyncSw.ElapsedMilliseconds < 1500)
                return;
            _waterwaySyncSw.Restart();
            _waterwayObstaclePatherGen = patherGen;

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
            // 1) Un-suppress reachable Local stairs/transitions (capped at <2 traversals to avoid Descend<->Ascend ping-pong);
            // 2) Widen ring step (step=110, 20 rings across spaced breadcrumbs) with PathExistsBetween BEFORE clearing unreachable cache!
            if (candidates.Count == 0 && !isFarmZone && _visitedPositions.Count > 4)
            {
                bool hasReadyLocalTransition = false;
                foreach (var localT in LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                    .Where(t => t != null && t.IsValid && t.IsTargetable &&
                                string.Equals(t.TransitionType.ToString(), "Local", StringComparison.OrdinalIgnoreCase) &&
                                !IsTransitionOnInZoneCooldown(t.Id) &&
                                (!_localTransitionTraversals.TryGetValue(t.Id, out int ltCount) || ltCount < 2)))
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
                            bool shouldBlacklistRepeat = ShouldBlacklistRepeatedBfsPick(
                                _lastBfsPickedAreaHash,
                                areaHash,
                                _lastBfsPickedCell,
                                bfsWalkable,
                                _lastBfsPickedBreadcrumbs,
                                _visitedPositions.Count,
                                _lastBfsPickedRepeatCount,
                                out int nextRepeatCount);
                            _lastBfsPickedAreaHash = areaHash;
                            _lastBfsPickedCell = bfsWalkable;
                            _lastBfsPickedBreadcrumbs = _visitedPositions.Count;
                            _lastBfsPickedRepeatCount = nextRepeatCount;

                            if (shouldBlacklistRepeat)
                            {
                                RecordUnreachablePosition(bfsWalkable);
                                RecordBlacklistedBfsCell(areaHash, bfsWalkable);
                                _lastBfsPickedRepeatCount = 0;
                                _lastBfsPickedCell = Vector2i.Zero;
                                Log.InfoFormat("[ZoneExplorerTask] Blacklisting repeated Layer0 BFS cell @ {0} (repeats>=4, breadcrumbs={1}).", bfsWalkable, _visitedPositions.Count);
                            }
                            else
                            {
                                candidates.Add(bfsWalkable);
                                if (!_lastBfsLogSw.IsRunning || _lastBfsLogSw.ElapsedMilliseconds >= 4000 || nextRepeatCount == 1)
                                {
                                    _lastBfsLogSw.Restart();
                                    Log.InfoFormat("[ZoneExplorerTask] Layer0 BFS frontier found connected unexplored cell @ {0}.", bfsWalkable);
                                }
                            }
                        }

                        for (int bi = initialBlacklistCount; bi < combinedBfsBlacklist.Count; bi++)
                        {
                            var failedCell = combinedBfsBlacklist[bi];
                            RecordUnreachablePosition(failedCell);
                            RecordBlacklistedBfsCell(areaHash, failedCell);
                        }
                    }

                    // Only clear temporary blocks/unreachable cache AFTER wide-ring + Layer0 BFS also found 0 candidates
                    if (candidates.Count == 0)
                    {
                        _blockedExploreDirs.Clear();
                        _stuckPocketZones.Clear();
                        _unreachablePositions.Clear();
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
                                    IsOpaqueNonTargetableBarrierMetadata(o.Metadata))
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
                            DoesPathCrossClosedBarrier(testPath.Path, closedForceFields, 24f))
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
                    LokiPoe.InGameState.AtlasUi.MoveToNode(node, 2500);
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
