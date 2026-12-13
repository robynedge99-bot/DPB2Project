using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using DreamPoeBot.Common;
using DreamPoeBot.Loki.Bot;
using DreamPoeBot.Loki.Common;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.GameData;
using DreamPoeBot.Loki.Game.Objects;
using ForbiddenRitesSuite.Routine;
using log4net;
using Newtonsoft.Json;

namespace ForbiddenRitesSuite.Bot
{
    /// <summary>
    /// Captures full-zone static terrain/landmark data on area change and live entity/POI/path
    /// snapshots at ~150ms intervals on the bot tick thread for thread-safe HTTP radar serving.
    /// </summary>
    public static class ZoneMapSnapshotService
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();
        private static readonly object SnapshotLock = new object();
        private static readonly Stopwatch LiveSw = Stopwatch.StartNew();
        private static readonly Stopwatch PoiSw = Stopwatch.StartNew();

        private const long LiveIntervalMs = 150;
        private const long PoiRefreshIntervalMs = 1000;
        private const string NotInGameJson = "{\"inGame\":false,\"areaHash\":0}";

        private static string _staticJson = NotInGameJson;
        private static string _liveJson = NotInGameJson;
        private static uint _lastAreaHash;
        private static bool _wasInGame;

        private static readonly Dictionary<int, ExitDto> CachedExitsById = new Dictionary<int, ExitDto>();
        private static List<PoiDto> _cachedPois = new List<PoiDto>();

        private static Type _cachedMoverType;
        private static PropertyInfo _cachedMoverCommandProp;
        private static PropertyInfo _cachedPathProp;

        public static string GetStaticJson()
        {
            lock (SnapshotLock)
                return _staticJson;
        }

        public static string GetLiveJson()
        {
            lock (SnapshotLock)
                return _liveJson;
        }

        public static void ResetNotInGame()
        {
            _lastAreaHash = 0;
            _wasInGame = false;
            CachedExitsById.Clear();
            _cachedPois = new List<PoiDto>();
            lock (SnapshotLock)
            {
                _staticJson = NotInGameJson;
                _liveJson = NotInGameJson;
            }
        }

        /// <summary>
        /// Must be called exclusively from the bot tick thread.
        /// </summary>
        public static void Tick()
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null)
            {
                if (_wasInGame || _lastAreaHash != 0)
                    ResetNotInGame();
                return;
            }

            _wasInGame = true;
            uint currentHash;
            try
            {
                currentHash = LokiPoe.LocalData.AreaHash;
            }
            catch
            {
                return;
            }

            if (currentHash == 0)
                return;

            bool areaChanged = currentHash != _lastAreaHash;
            if (areaChanged)
            {
                _lastAreaHash = currentHash;
                CachedExitsById.Clear();
                _cachedPois = new List<PoiDto>();
                PoiSw.Restart();
                CaptureStaticSnapshot(currentHash);
            }

            if (areaChanged || LiveSw.ElapsedMilliseconds >= LiveIntervalMs)
            {
                LiveSw.Restart();
                CaptureLiveSnapshot(currentHash, forcePoiScan: areaChanged);
            }
        }

        private static void CaptureStaticSnapshot(uint areaHash)
        {
            try
            {
                var area = LokiPoe.CurrentWorldArea;
                Vector2i playerPos = LokiPoe.Me.Position;

                int tileCols = 0;
                int tileRows = 0;
                int gridCols = 0;
                int gridRows = 0;
                int bytesPerRow = 0;
                string layer0B64 = string.Empty;

                try
                {
                    tileCols = LokiPoe.TerrainData.Cols;
                    tileRows = LokiPoe.TerrainData.Rows;
                    bytesPerRow = LokiPoe.TerrainData.BytesPerRow;
                    byte[] rawLayer0 = LokiPoe.TerrainData.Layer0;
                    if (rawLayer0 != null && tileCols > 0 && tileRows > 0 && bytesPerRow > 0)
                    {
                        gridCols = tileCols * Poe2RadarLandmarkScanner.TileGridCells;
                        gridRows = tileRows * Poe2RadarLandmarkScanner.TileGridCells;
                        int maxColsByStride = bytesPerRow * 2;
                        if (gridCols > maxColsByStride)
                            gridCols = maxColsByStride;
                        layer0B64 = EncodeLayer0NibbleRleBase64(rawLayer0, gridCols, gridRows, bytesPerRow);
                    }
                }
                catch (InvalidDataException) { }
                catch (Exception ex)
                {
                    Log.DebugFormat("[ZoneMapSnapshotService] TerrainData read warning: {0}", ex.Message);
                }

                var landmarks = new List<LandmarkDto>();
                try
                {
                    var scanned = Poe2RadarLandmarkScanner.ScanCurrentZoneLandmarks(playerPos);
                    if (scanned != null)
                    {
                        foreach (var lm in scanned)
                        {
                            landmarks.Add(new LandmarkDto
                            {
                                label = lm.Label ?? string.Empty,
                                tilePath = lm.TilePath ?? string.Empty,
                                category = lm.Category.ToString(),
                                x = lm.WalkablePosition.X,
                                y = lm.WalkablePosition.Y,
                                rawX = lm.RawGridCenter.X,
                                rawY = lm.RawGridCenter.Y,
                                tileCount = lm.TileCount
                            });
                        }
                    }
                }
                catch (InvalidDataException) { }
                catch (Exception ex)
                {
                    Log.DebugFormat("[ZoneMapSnapshotService] Landmark scan warning: {0}", ex.Message);
                }

                var dto = new StaticMapSnapshotDto
                {
                    inGame = true,
                    areaHash = areaHash,
                    areaId = area?.Id ?? string.Empty,
                    areaName = area?.Name ?? string.Empty,
                    areaLevel = area?.MonsterLevel ?? 0,
                    cols = gridCols,
                    rows = gridRows,
                    bytesPerRow = bytesPerRow,
                    layer0Encoding = "rle_u8_base64",
                    layer0 = layer0B64,
                    landmarks = landmarks
                };

                string json = JsonConvert.SerializeObject(dto);
                lock (SnapshotLock)
                    _staticJson = json;
            }
            catch (Exception ex)
            {
                Log.DebugFormat("[ZoneMapSnapshotService] CaptureStaticSnapshot warning: {0}", ex.Message);
            }
        }

        private static void CaptureLiveSnapshot(uint areaHash, bool forcePoiScan)
        {
            try
            {
                var me = LokiPoe.Me;
                if (me == null)
                    return;

                Vector2i playerPos = me.Position;
                var area = LokiPoe.CurrentWorldArea;

                if (forcePoiScan || PoiSw.ElapsedMilliseconds >= PoiRefreshIntervalMs)
                {
                    PoiSw.Restart();
                    RefreshSleepingPois(playerPos);
                }

                UpdateCachedExits();

                var dto = new LiveMapSnapshotDto
                {
                    inGame = true,
                    utcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    areaHash = areaHash,
                    areaName = area?.Name ?? string.Empty,
                    player = new PlayerDto
                    {
                        name = me.Name ?? string.Empty,
                        x = playerPos.X,
                        y = playerPos.Y,
                        hpPct = Math.Round(me.HealthPercent, 1),
                        level = me.Level
                    },
                    activePath = ReadActiveMoverPath(),
                    explorer = ReadExplorerSnapshot(),
                    exits = CachedExitsById.Values.ToList(),
                    pois = _cachedPois,
                    monsters = ReadMonsters(),
                    worldItems = ReadWorldItems(),
                    chests = ReadChests(),
                    minimapIcons = ReadMinimapIcons(),
                    questObjectives = ReadQuestObjectives()
                };

                string json = JsonConvert.SerializeObject(dto);
                lock (SnapshotLock)
                    _liveJson = json;
            }
            catch (InvalidDataException) { }
            catch (Exception ex)
            {
                Log.DebugFormat("[ZoneMapSnapshotService] CaptureLiveSnapshot warning: {0}", ex.Message);
            }
        }

        private static string EncodeLayer0NibbleRleBase64(byte[] layer0, int gridCols, int gridRows, int bytesPerRow)
        {
            // Layer0 is 4-bit nibble-packed: even x -> low nibble (b & 0x0F), odd x -> high nibble ((b >> 4) & 0x0F)
            using var ms = new MemoryStream(Math.Max(2048, (gridCols * gridRows) / 32));
            int len = layer0.Length;
            byte currentVal = 0;
            int runCount = 0;

            for (int y = 0; y < gridRows; y++)
            {
                int rowOffset = y * bytesPerRow;
                for (int x = 0; x < gridCols; x++)
                {
                    int idx = rowOffset + (x >> 1);
                    byte val = 0;
                    if (idx < len)
                    {
                        byte packed = layer0[idx];
                        val = (byte)((x & 1) == 0 ? (packed & 0x0F) : ((packed >> 4) & 0x0F));
                    }

                    if (runCount == 0)
                    {
                        currentVal = val;
                        runCount = 1;
                    }
                    else if (val == currentVal && runCount < 255)
                    {
                        runCount++;
                    }
                    else
                    {
                        ms.WriteByte((byte)runCount);
                        ms.WriteByte(currentVal);
                        currentVal = val;
                        runCount = 1;
                    }
                }
            }

            if (runCount > 0)
            {
                ms.WriteByte((byte)runCount);
                ms.WriteByte(currentVal);
            }

            return Convert.ToBase64String(ms.GetBuffer(), 0, (int)ms.Length);
        }

        private static void RefreshSleepingPois(Vector2i playerPos)
        {
            try
            {
                var scanned = Poe2RadarLandmarkScanner.ScanSleepingPois(playerPos);
                if (scanned == null)
                    return;

                var list = new List<PoiDto>(scanned.Count);
                foreach (var p in scanned)
                {
                    list.Add(new PoiDto
                    {
                        label = p.Label ?? string.Empty,
                        tilePath = p.TilePath ?? string.Empty,
                        category = p.Category.ToString(),
                        x = p.WalkablePosition.X,
                        y = p.WalkablePosition.Y
                    });
                }
                _cachedPois = list;
            }
            catch (InvalidDataException) { }
            catch { }
        }

        private static void UpdateCachedExits()
        {
            try
            {
                var transitions = LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>();
                if (transitions == null)
                    return;

                foreach (var t in transitions)
                {
                    if (t == null || !t.IsValid)
                        continue;

                    Vector2i pos = t.Position;
                    if (pos == Vector2i.Zero)
                        continue;

                    string destName = string.Empty;
                    try { destName = t.Destination?.Name ?? t.Destination?.Id ?? string.Empty; } catch { }

                    CachedExitsById[t.Id] = new ExitDto
                    {
                        id = t.Id,
                        name = t.Name ?? string.Empty,
                        metadata = t.Metadata ?? string.Empty,
                        destinationArea = destName,
                        x = pos.X,
                        y = pos.Y
                    };
                }
            }
            catch (InvalidDataException) { }
            catch { }
        }

        private static List<PointDto> ReadActiveMoverPath()
        {
            var result = new List<PointDto>();
            try
            {
                var mover = PlayerMoverManager.Current;
                if (mover == null)
                    return result;

                var moverType = mover.GetType();
                if (_cachedMoverType != moverType)
                {
                    _cachedMoverType = moverType;
                    _cachedMoverCommandProp = moverType.GetProperty("CurrentCommand", BindingFlags.Public | BindingFlags.Instance);
                    _cachedPathProp = null;
                }

                if (_cachedMoverCommandProp == null)
                    return result;

                object cmdObj = _cachedMoverCommandProp.GetValue(mover);
                if (cmdObj == null)
                    return result;

                if (_cachedPathProp == null)
                    _cachedPathProp = cmdObj.GetType().GetProperty("Path", BindingFlags.Public | BindingFlags.Instance);

                if (_cachedPathProp?.GetValue(cmdObj) is IEnumerable<Vector2i> path)
                {
                    foreach (var pt in path)
                        result.Add(new PointDto { x = pt.X, y = pt.Y });
                }
            }
            catch { }
            return result;
        }

        private static ExplorerDto ReadExplorerSnapshot()
        {
            var dto = new ExplorerDto();
            try
            {
                var (visited, frontier, active) = ZoneExplorerTask.GetRadarExplorerSnapshot();
                foreach (var p in visited)
                    dto.visited.Add(new PointDto { x = p.X, y = p.Y });
                foreach (var p in frontier)
                    dto.frontier.Add(new PointDto { x = p.X, y = p.Y });
                if (active.HasValue && active.Value != Vector2i.Zero)
                    dto.activeWaypoint = new PointDto { x = active.Value.X, y = active.Value.Y };
            }
            catch { }
            return dto;
        }

        private static List<MonsterDto> ReadMonsters()
        {
            var list = new List<MonsterDto>();
            try
            {
                var monsters = LokiPoe.ObjectManager.GetObjectsByType<Monster>();
                if (monsters == null)
                    return list;

                foreach (var m in monsters)
                {
                    try
                    {
                        if (m == null || !m.IsValid || m.IsDead || !m.IsHostile)
                            continue;
                        if (m.IsHidden && m.Rarity != Rarity.Unique)
                            continue;
                        if (ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m))
                            continue;

                        Vector2i pos = m.Position;
                        list.Add(new MonsterDto
                        {
                            id = m.Id,
                            name = m.Name ?? string.Empty,
                            x = pos.X,
                            y = pos.Y,
                            rarity = m.Rarity.ToString(),
                            hpPct = Math.Round(m.HealthPercent, 1),
                            isAlive = !m.IsDead && m.Health > 0
                        });
                    }
                    catch (InvalidDataException) { }
                }
            }
            catch (InvalidDataException) { }
            catch { }
            return list;
        }

        private static List<WorldItemDto> ReadWorldItems()
        {
            var list = new List<WorldItemDto>();
            try
            {
                var items = LokiPoe.ObjectManager.GetObjectsByType<WorldItem>();
                if (items == null)
                    return list;

                foreach (var wi in items)
                {
                    try
                    {
                        if (wi == null || !wi.IsValid)
                            continue;
                        var item = wi.Item;
                        if (item == null)
                            continue;

                        string cls = item.Class ?? string.Empty;
                        string meta = item.Metadata ?? string.Empty;
                        bool isQuest = cls.Contains("Quest", StringComparison.OrdinalIgnoreCase) ||
                                       meta.Contains("Quest", StringComparison.OrdinalIgnoreCase);
                        bool isUnique = item.Rarity == Rarity.Unique;
                        bool isCurrency = cls.Contains("Currency", StringComparison.OrdinalIgnoreCase);

                        if (!isQuest && !isUnique && !isCurrency)
                            continue;

                        Vector2i pos = wi.Position;
                        list.Add(new WorldItemDto
                        {
                            id = wi.Id,
                            name = item.FullName ?? item.Name ?? wi.Name ?? string.Empty,
                            itemClass = cls,
                            metadata = meta,
                            rarity = item.Rarity.ToString(),
                            isQuest = isQuest,
                            isCurrency = isCurrency,
                            isUnique = isUnique,
                            x = pos.X,
                            y = pos.Y
                        });
                    }
                    catch (InvalidDataException) { }
                }
            }
            catch (InvalidDataException) { }
            catch { }
            return list;
        }

        private static List<ChestDto> ReadChests()
        {
            var list = new List<ChestDto>();
            try
            {
                var chests = LokiPoe.ObjectManager.GetObjectsByType<Chest>();
                if (chests == null)
                    return list;

                foreach (var ch in chests)
                {
                    try
                    {
                        if (ch == null || !ch.IsValid || ch.IsOpened)
                            continue;

                        Vector2i pos = ch.Position;
                        list.Add(new ChestDto
                        {
                            id = ch.Id,
                            name = ch.Name ?? string.Empty,
                            metadata = ch.Metadata ?? string.Empty,
                            isOpened = ch.IsOpened,
                            isStrongbox = ch.IsStrongBox,
                            x = pos.X,
                            y = pos.Y
                        });
                    }
                    catch (InvalidDataException) { }
                }
            }
            catch (InvalidDataException) { }
            catch { }
            return list;
        }

        private static List<MinimapIconDto> ReadMinimapIcons()
        {
            var list = new List<MinimapIconDto>();
            try
            {
                var icons = LokiPoe.InstanceInfo.MinimapIcons;
                if (icons == null)
                    return list;

                foreach (var icon in icons)
                {
                    try
                    {
                        if (icon == null || icon.MinimapIcon == null)
                            continue;
                        Vector2i pos = icon.LastSeenPosition;
                        if (pos == Vector2i.Zero)
                            continue;

                        list.Add(new MinimapIconDto
                        {
                            name = icon.MinimapIcon.Name ?? string.Empty,
                            x = pos.X,
                            y = pos.Y
                        });
                    }
                    catch (InvalidDataException) { }
                }
            }
            catch (InvalidDataException) { }
            catch { }
            return list;
        }

        private static List<QuestObjectiveDto> ReadQuestObjectives()
        {
            var list = new List<QuestObjectiveDto>();
            try
            {
                var states = LokiPoe.InGameState.GuiQuestStateUi.QuestStates;
                if (states == null)
                    return list;

                foreach (var q in states)
                {
                    if (string.IsNullOrEmpty(q.Title) && string.IsNullOrEmpty(q.Content))
                        continue;

                    list.Add(new QuestObjectiveDto
                    {
                        title = q.Title ?? string.Empty,
                        content = q.Content ?? string.Empty
                    });
                }
            }
            catch { }
            return list;
        }

        private sealed class StaticMapSnapshotDto
        {
            public bool inGame { get; set; }
            public uint areaHash { get; set; }
            public string areaId { get; set; }
            public string areaName { get; set; }
            public int areaLevel { get; set; }
            public int cols { get; set; }
            public int rows { get; set; }
            public int bytesPerRow { get; set; }
            public string layer0Encoding { get; set; }
            public string layer0 { get; set; }
            public List<LandmarkDto> landmarks { get; set; } = new List<LandmarkDto>();
        }

        private sealed class LandmarkDto
        {
            public string label { get; set; }
            public string tilePath { get; set; }
            public string category { get; set; }
            public int x { get; set; }
            public int y { get; set; }
            public int rawX { get; set; }
            public int rawY { get; set; }
            public int tileCount { get; set; }
        }

        private sealed class LiveMapSnapshotDto
        {
            public bool inGame { get; set; }
            public long utcMs { get; set; }
            public uint areaHash { get; set; }
            public string areaName { get; set; }
            public PlayerDto player { get; set; }
            public List<PointDto> activePath { get; set; } = new List<PointDto>();
            public ExplorerDto explorer { get; set; } = new ExplorerDto();
            public List<ExitDto> exits { get; set; } = new List<ExitDto>();
            public List<PoiDto> pois { get; set; } = new List<PoiDto>();
            public List<MonsterDto> monsters { get; set; } = new List<MonsterDto>();
            public List<WorldItemDto> worldItems { get; set; } = new List<WorldItemDto>();
            public List<ChestDto> chests { get; set; } = new List<ChestDto>();
            public List<MinimapIconDto> minimapIcons { get; set; } = new List<MinimapIconDto>();
            public List<QuestObjectiveDto> questObjectives { get; set; } = new List<QuestObjectiveDto>();
        }

        private sealed class PlayerDto
        {
            public string name { get; set; }
            public int x { get; set; }
            public int y { get; set; }
            public double hpPct { get; set; }
            public int level { get; set; }
        }

        private sealed class PointDto
        {
            public int x { get; set; }
            public int y { get; set; }
        }

        private sealed class ExplorerDto
        {
            public List<PointDto> visited { get; set; } = new List<PointDto>();
            public List<PointDto> frontier { get; set; } = new List<PointDto>();
            public PointDto activeWaypoint { get; set; }
        }

        private sealed class ExitDto
        {
            public int id { get; set; }
            public string name { get; set; }
            public string metadata { get; set; }
            public string destinationArea { get; set; }
            public int x { get; set; }
            public int y { get; set; }
        }

        private sealed class PoiDto
        {
            public string label { get; set; }
            public string tilePath { get; set; }
            public string category { get; set; }
            public int x { get; set; }
            public int y { get; set; }
        }

        private sealed class MonsterDto
        {
            public int id { get; set; }
            public string name { get; set; }
            public int x { get; set; }
            public int y { get; set; }
            public string rarity { get; set; }
            public double hpPct { get; set; }
            public bool isAlive { get; set; }
        }

        private sealed class WorldItemDto
        {
            public int id { get; set; }
            public string name { get; set; }
            public string itemClass { get; set; }
            public string metadata { get; set; }
            public string rarity { get; set; }
            public bool isQuest { get; set; }
            public bool isCurrency { get; set; }
            public bool isUnique { get; set; }
            public int x { get; set; }
            public int y { get; set; }
        }

        private sealed class ChestDto
        {
            public int id { get; set; }
            public string name { get; set; }
            public string metadata { get; set; }
            public bool isOpened { get; set; }
            public bool isStrongbox { get; set; }
            public int x { get; set; }
            public int y { get; set; }
        }

        private sealed class MinimapIconDto
        {
            public string name { get; set; }
            public int x { get; set; }
            public int y { get; set; }
        }

        private sealed class QuestObjectiveDto
        {
            public string title { get; set; }
            public string content { get; set; }
        }
    }
}
