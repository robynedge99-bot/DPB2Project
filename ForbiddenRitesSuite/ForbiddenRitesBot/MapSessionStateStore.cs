using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using DreamPoeBot.Common;
using Newtonsoft.Json;

namespace ForbiddenRitesSuite.Bot
{
    /// <summary>
    /// Persists per-AreaHash mid-map exploration and POI state across bot restarts / hot-reloads:
    /// visited breadcrumbs, landmarks, unreachable coordinates, completed MechanicTracker POIs,
    /// completed/blacklisted Runeshape remnants, Classic Expedition centers, sub-areas, Vaal hub, and Delirium finish state.
    /// </summary>
    public static class MapSessionStateStore
    {
        public sealed class PersistedMapState
        {
            public long UpdatedUtcTicks { get; set; }
            public List<int[]> Visited { get; set; } = new List<int[]>();
            public List<int[]> Landmarks { get; set; } = new List<int[]>();
            public List<int[]> Unreachable { get; set; } = new List<int[]>();
            public HashSet<int> CompletedPoiIds { get; set; } = new HashSet<int>();
            public List<int[]> CompletedPoiPositions { get; set; } = new List<int[]>();
            public HashSet<int> CompletedRemnantIds { get; set; } = new HashSet<int>();
            public List<int[]> CompletedRemnantPositions { get; set; } = new List<int[]>();
            public List<int[]> DetonatedClassicCenters { get; set; } = new List<int[]>();
            public List<int[]> FailedClassicCenters { get; set; } = new List<int[]>();
            public bool CompletedSubArea { get; set; }
            public bool VisitedVaalHub { get; set; }
            public bool DeliriumFinished { get; set; }
            public HashSet<int> VisitedTransitionIds { get; set; } = new HashSet<int>();
            public List<int[]> BlacklistedForwardLandmarks { get; set; } = new List<int[]>();
            public string ExploredLayer0MaskB64 { get; set; }
            public int Layer0Cols { get; set; }
            public int Layer0Rows { get; set; }
        }

        private sealed class LegacyBreadcrumbsEntry
        {
            public long UpdatedUtcTicks { get; set; }
            public List<int[]> Visited { get; set; }
            public List<int[]> Landmarks { get; set; }
        }

        private const int MaxPersistedAreas = 16;
        private static readonly object SyncRoot = new object();
        private static readonly Stopwatch SaveDebounceSw = Stopwatch.StartNew();
        private static Dictionary<uint, PersistedMapState> _cache;
        private static bool _dirty;

        private static string GetCachePath()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            if (string.IsNullOrWhiteSpace(baseDir))
                baseDir = Path.GetDirectoryName(typeof(MapSessionStateStore).Assembly.Location) ?? ".";
            return Path.Combine(baseDir, "MapSessionStateCache.json");
        }

        private static IEnumerable<string> GetLegacyBreadcrumbPaths()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string asmDir = Path.GetDirectoryName(typeof(MapSessionStateStore).Assembly.Location);
            if (!string.IsNullOrWhiteSpace(baseDir))
                yield return Path.Combine(baseDir, "VisitedBreadcrumbsCache.json");
            if (!string.IsNullOrWhiteSpace(asmDir) &&
                !string.Equals(asmDir, baseDir, StringComparison.OrdinalIgnoreCase))
            {
                yield return Path.Combine(asmDir, "VisitedBreadcrumbsCache.json");
            }
        }

        private static void EnsureLoadedLocked()
        {
            if (_cache != null)
                return;

            _cache = new Dictionary<uint, PersistedMapState>();
            try
            {
                string path = GetCachePath();
                if (File.Exists(path))
                {
                    var loaded = JsonConvert.DeserializeObject<Dictionary<uint, PersistedMapState>>(File.ReadAllText(path));
                    if (loaded != null)
                    {
                        foreach (var kv in loaded)
                        {
                            if (kv.Key != 0 && kv.Value != null)
                            {
                                NormalizeStateLocked(kv.Value);
                                _cache[kv.Key] = kv.Value;
                            }
                        }
                    }
                }
            }
            catch { }

            // One-time fallback import from legacy VisitedBreadcrumbsCache.json for any missing AreaHash
            foreach (string legacyPath in GetLegacyBreadcrumbPaths())
            {
                try
                {
                    if (!File.Exists(legacyPath))
                        continue;
                    var legacy = JsonConvert.DeserializeObject<Dictionary<uint, LegacyBreadcrumbsEntry>>(File.ReadAllText(legacyPath));
                    if (legacy == null)
                        continue;

                    foreach (var kv in legacy)
                    {
                        if (kv.Key == 0 || kv.Value == null || _cache.ContainsKey(kv.Key))
                            continue;
                        var imported = new PersistedMapState
                        {
                            UpdatedUtcTicks = kv.Value.UpdatedUtcTicks > 0 ? kv.Value.UpdatedUtcTicks : DateTime.UtcNow.Ticks,
                            Visited = kv.Value.Visited ?? new List<int[]>(),
                            Landmarks = kv.Value.Landmarks ?? new List<int[]>()
                        };
                        NormalizeStateLocked(imported);
                        _cache[kv.Key] = imported;
                        _dirty = true;
                    }
                }
                catch { }
            }
        }

        private static void NormalizeStateLocked(PersistedMapState state)
        {
            state.Visited ??= new List<int[]>();
            state.Landmarks ??= new List<int[]>();
            state.Unreachable ??= new List<int[]>();
            state.CompletedPoiIds ??= new HashSet<int>();
            state.CompletedPoiPositions ??= new List<int[]>();
            state.CompletedRemnantIds ??= new HashSet<int>();
            state.CompletedRemnantPositions ??= new List<int[]>();
            state.DetonatedClassicCenters ??= new List<int[]>();
            state.FailedClassicCenters ??= new List<int[]>();
            state.VisitedTransitionIds ??= new HashSet<int>();
            state.BlacklistedForwardLandmarks ??= new List<int[]>();
        }

        public static PersistedMapState GetOrCreate(uint areaHash)
        {
            lock (SyncRoot)
            {
                EnsureLoadedLocked();
                if (areaHash == 0)
                    return new PersistedMapState();

                if (!_cache.TryGetValue(areaHash, out var state) || state == null)
                {
                    state = new PersistedMapState { UpdatedUtcTicks = DateTime.UtcNow.Ticks };
                    _cache[areaHash] = state;
                }
                else
                {
                    NormalizeStateLocked(state);
                    state.UpdatedUtcTicks = DateTime.UtcNow.Ticks;
                }
                return state;
            }
        }

        public static bool TryGet(uint areaHash, out PersistedMapState state)
        {
            state = null;
            if (areaHash == 0)
                return false;

            lock (SyncRoot)
            {
                EnsureLoadedLocked();
                if (_cache.TryGetValue(areaHash, out var found) && found != null)
                {
                    NormalizeStateLocked(found);
                    found.UpdatedUtcTicks = DateTime.UtcNow.Ticks;
                    state = found;
                    return true;
                }
                return false;
            }
        }

        private static void AddUniquePosLocked(List<int[]> target, Vector2i pos, float minSpacing = 12f)
        {
            if (pos == Vector2i.Zero || target == null)
                return;
            float minSq = minSpacing * minSpacing;
            for (int i = 0; i < target.Count; i++)
            {
                var p = target[i];
                if (p == null || p.Length < 2)
                    continue;
                long dx = (long)p[0] - pos.X;
                long dy = (long)p[1] - pos.Y;
                if (dx * dx + dy * dy <= minSq)
                    return;
            }
            target.Add(new[] { pos.X, pos.Y });
        }

        private static List<int[]> DeduplicatePositions(IEnumerable<Vector2i> positions, float minSpacing = 12f)
        {
            var list = new List<int[]>();
            if (positions == null)
                return list;
            foreach (var pos in positions)
                AddUniquePosLocked(list, pos, minSpacing);
            return list;
        }

        private static void WriteToDiskLocked(bool force)
        {
            if (!_dirty && !force)
                return;
            if (!force && SaveDebounceSw.ElapsedMilliseconds < 5000)
                return;

            SaveDebounceSw.Restart();
            try
            {
                if (_cache.Count > MaxPersistedAreas)
                {
                    _cache = _cache
                        .OrderByDescending(kv => kv.Value?.UpdatedUtcTicks ?? 0)
                        .Take(MaxPersistedAreas)
                        .ToDictionary(kv => kv.Key, kv => kv.Value);
                }

                string path = GetCachePath();
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);

                string tmpPath = path + ".tmp";
                string json = JsonConvert.SerializeObject(_cache);
                File.WriteAllText(tmpPath, json);
                if (File.Exists(path))
                    File.Replace(tmpPath, path, null, true);
                else
                    File.Move(tmpPath, path);

                _dirty = false;
            }
            catch { }
        }

        public static void SaveBreadcrumbs(
            uint areaHash,
            IEnumerable<Vector2i> visited,
            IEnumerable<Vector2i> landmarks,
            IEnumerable<Vector2i> unreachable,
            bool force = false,
            IEnumerable<int> visitedTransitionIds = null,
            IEnumerable<Vector2i> blacklistedForwardLandmarks = null)
        {
            if (areaHash == 0)
                return;

            lock (SyncRoot)
            {
                var state = GetOrCreate(areaHash);
                var visitedList = DeduplicatePositions(visited, 18f);
                if (visitedList.Count > 0)
                    state.Visited = visitedList;

                if (landmarks != null)
                    state.Landmarks = DeduplicatePositions(landmarks, 12f);

                if (unreachable != null)
                    state.Unreachable = DeduplicatePositions(unreachable, 12f);

                if (visitedTransitionIds != null)
                {
                    foreach (int tid in visitedTransitionIds)
                    {
                        if (tid != 0)
                            state.VisitedTransitionIds.Add(tid);
                    }
                }

                if (blacklistedForwardLandmarks != null)
                    state.BlacklistedForwardLandmarks = DeduplicatePositions(blacklistedForwardLandmarks, 12f);

                state.UpdatedUtcTicks = DateTime.UtcNow.Ticks;
                _dirty = true;
                WriteToDiskLocked(force);
            }
        }

        public static void SaveLayer0ExploredMask(uint areaHash, int cols, int rows, byte[] mask, bool force = false)
        {
            if (areaHash == 0 || cols <= 0 || rows <= 0 || mask == null || mask.Length == 0)
                return;

            lock (SyncRoot)
            {
                var state = GetOrCreate(areaHash);
                state.Layer0Cols = cols;
                state.Layer0Rows = rows;
                state.ExploredLayer0MaskB64 = Convert.ToBase64String(mask);
                state.UpdatedUtcTicks = DateTime.UtcNow.Ticks;
                _dirty = true;
                WriteToDiskLocked(force);
            }
        }

        public static void RecordCompletedPoi(uint areaHash, int objectId, Vector2i pos)
        {
            if (areaHash == 0)
                return;

            lock (SyncRoot)
            {
                var state = GetOrCreate(areaHash);
                if (objectId != 0)
                    state.CompletedPoiIds.Add(objectId);
                AddUniquePosLocked(state.CompletedPoiPositions, pos, 12f);
                state.UpdatedUtcTicks = DateTime.UtcNow.Ticks;
                _dirty = true;
                WriteToDiskLocked(force: true);
            }
        }

        public static void RecordCompletedRemnant(uint areaHash, int objectId, Vector2i pos)
        {
            if (areaHash == 0)
                return;

            lock (SyncRoot)
            {
                var state = GetOrCreate(areaHash);
                if (objectId != 0)
                {
                    state.CompletedRemnantIds.Add(objectId);
                    state.CompletedPoiIds.Add(objectId);
                }
                AddUniquePosLocked(state.CompletedRemnantPositions, pos, 12f);
                AddUniquePosLocked(state.CompletedPoiPositions, pos, 12f);
                state.UpdatedUtcTicks = DateTime.UtcNow.Ticks;
                _dirty = true;
                WriteToDiskLocked(force: true);
            }
        }

        public static void RecordClassicExpeditionResult(uint areaHash, Vector2i center, bool detonated)
        {
            if (areaHash == 0 || center == Vector2i.Zero)
                return;

            lock (SyncRoot)
            {
                var state = GetOrCreate(areaHash);
                if (detonated)
                    AddUniquePosLocked(state.DetonatedClassicCenters, center, 15f);
                else
                    AddUniquePosLocked(state.FailedClassicCenters, center, 15f);
                state.UpdatedUtcTicks = DateTime.UtcNow.Ticks;
                _dirty = true;
                WriteToDiskLocked(force: true);
            }
        }

        public static void RecordSubAreaCompleted(uint areaHash)
        {
            if (areaHash == 0)
                return;

            lock (SyncRoot)
            {
                var state = GetOrCreate(areaHash);
                state.CompletedSubArea = true;
                state.UpdatedUtcTicks = DateTime.UtcNow.Ticks;
                _dirty = true;
                WriteToDiskLocked(force: true);
            }
        }

        public static void RecordVaalHubVisited(uint areaHash)
        {
            if (areaHash == 0)
                return;

            lock (SyncRoot)
            {
                var state = GetOrCreate(areaHash);
                state.VisitedVaalHub = true;
                state.UpdatedUtcTicks = DateTime.UtcNow.Ticks;
                _dirty = true;
                WriteToDiskLocked(force: true);
            }
        }

        public static void RecordDeliriumFinished(uint areaHash)
        {
            if (areaHash == 0)
                return;

            lock (SyncRoot)
            {
                var state = GetOrCreate(areaHash);
                state.DeliriumFinished = true;
                state.UpdatedUtcTicks = DateTime.UtcNow.Ticks;
                _dirty = true;
                WriteToDiskLocked(force: true);
            }
        }

        public static void Flush()
        {
            lock (SyncRoot)
            {
                EnsureLoadedLocked();
                if (_cache.Count > 0)
                    WriteToDiskLocked(force: true);
            }
        }
    }
}
