using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DreamPoeBot.Common;
using DreamPoeBot.Loki.Bot;
using DreamPoeBot.Loki.Common;
using DreamPoeBot.Loki.Coroutine;
using DreamPoeBot.Loki.Elements;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.GameData;
using DreamPoeBot.Loki.Game.Objects;
using log4net;
using Newtonsoft.Json;

namespace ForbiddenRitesSuite.Bot
{
    /// <summary>
    /// Opens AtlasUi / AtlasMapDeviceUi in Hideout or The Ziggurat Refuge, pans to and opens the next
    /// playable AtlasNode, slots an identified Waystone (and Precursor Tablets when applicable),
    /// activates Traverse(), confirms any portal-overwrite dialogs, and enters the spawned Map Portal.
    /// </summary>
    public class MapDeviceTask : ITask
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();
        private static readonly Vector2i ZigguratRefugeMapDevicePos = new Vector2i(649, 692);

        private static bool _activeMapCompleted;
        private static bool _mapOpenedAndUnfinished;
        private static bool _activeMapOutcomeRecorded;
        private static string _activeMapAreaName = string.Empty;
        private static string _activeMapAreaId = string.Empty;
        private static uint _activeMapAreaHash;
        private static DateTime _activeMapStartUtc;
        private static int _activeMapWaystoneTier = 1;
        private static bool _activeMapIsSixMod;
        private static bool _activeMapIsVaalCorrupted;
        private static bool _activeMapHasBoss;
        private static bool _activeMapIsIrradiated;
        private static bool _activeMapIsCorrupted;
        private static int _activeMapLeagueCount;
        private static long _activeMapStartXp;
        private static double _activeMapStartProfitEx;
        private static int _activeMapStartT15Waystones;
        private static List<string> _activeMapModStats = new List<string>();
        public static bool IsMapOpenedAndUnfinished => _mapOpenedAndUnfinished;

        public static bool IsNewPostTraversePortal(int portalId, HashSet<int> preTraversePortalIds) =>
            portalId > 0 && (preTraversePortalIds == null || !preTraversePortalIds.Contains(portalId));

        public static (bool EffectiveIsJuiced, int EffectiveExplicitModsReq) ResolveWaystoneCraftIntent(
            bool liveIsJuicedNode,
            bool pendingCraftWantRare,
            int liveTargetExplicitModsReq,
            int pendingCraftMinExplicitMods)
        {
            return (liveIsJuicedNode || pendingCraftWantRare,
                    Math.Max(liveTargetExplicitModsReq, pendingCraftMinExplicitMods));
        }

        public static void NotifyEnteredMapInstance()
        {
            _activeMapCompleted = false;
            _mapOpenedAndUnfinished = true;
            _portalEntryFailCounts.Clear();
            _unenterablePortalIds.Clear();
            try
            {
                var area = LokiPoe.CurrentWorldArea;
                uint curHash = LokiPoe.LocalData.AreaHash;
                string curName = area?.Name;
                if (!string.IsNullOrWhiteSpace(curName))
                    _activeMapAreaName = curName.Trim();

                if (_activeMapAreaHash != curHash || _activeMapOutcomeRecorded)
                {
                    _activeMapOutcomeRecorded = false;
                    _activeMapAreaHash = curHash;
                    _activeMapAreaId = area?.Id ?? string.Empty;
                    _activeMapStartUtc = DateTime.UtcNow;
                    _activeMapStartXp = LokiPoe.Me?.Experience ?? 0L;
                    _activeMapStartProfitEx = MarketBridgeService.GetFarmingProfitExSnapshot();
                    _activeMapStartT15Waystones = MarketBridgeService.GetT15PlusWaystonesLootedSnapshot();
                    _activeMapModStats = new List<string>();
                    try
                    {
                        var mods = LokiPoe.LocalData.MapMods;
                        if (mods != null)
                        {
                            int inferredLeagues = 0;
                            foreach (var kvp in mods)
                            {
                                string statName = kvp.Key.ToString();
                                _activeMapModStats.Add(statName);
                                if (statName.Contains("PowerfulMapBoss", StringComparison.OrdinalIgnoreCase))
                                    _activeMapHasBoss = true;
                                if (statName.Equals("MapIsCorrupted", StringComparison.OrdinalIgnoreCase) && kvp.Value > 0)
                                    _activeMapIsCorrupted = true;
                                if ((statName.Equals("MapContainsBreach", StringComparison.OrdinalIgnoreCase) ||
                                     statName.Equals("MapContainsRitual", StringComparison.OrdinalIgnoreCase) ||
                                     statName.Equals("MapContainsExpedition", StringComparison.OrdinalIgnoreCase) ||
                                     statName.Equals("MapContainsDelirium", StringComparison.OrdinalIgnoreCase)) && kvp.Value > 0)
                                {
                                    inferredLeagues++;
                                }
                            }
                            if (_activeMapLeagueCount == 0 && inferredLeagues > 0)
                                _activeMapLeagueCount = inferredLeagues;
                        }
                    }
                    catch { }
                }
            }
            catch { }
            TownVendorAndStashTask.ResetEndgameSustainPasses();
        }

        private static void RecordActiveMapOutcome(string outcome)
        {
            if (_activeMapOutcomeRecorded)
                return;
            _activeMapOutcomeRecorded = true;

            try
            {
                double durationSec = _activeMapStartUtc != default
                    ? Math.Max(0.0, (DateTime.UtcNow - _activeMapStartUtc).TotalSeconds)
                    : 0.0;
                long endXp = LokiPoe.Me?.Experience ?? _activeMapStartXp;
                long xpDelta = Math.Max(0L, endXp - _activeMapStartXp);
                double profitExDelta = Math.Max(0.0, MarketBridgeService.GetFarmingProfitExSnapshot() - _activeMapStartProfitEx);
                int t15Dropped = Math.Max(0, MarketBridgeService.GetT15PlusWaystonesLootedSnapshot() - _activeMapStartT15Waystones);
                var dps = DpsTracker.GetSnapshot();

                BotLearnerService.RecordMapOutcome(new MapOutcomeRecord
                {
                    TimestampUtc = DateTime.UtcNow,
                    AreaId = _activeMapAreaId ?? string.Empty,
                    AreaName = _activeMapAreaName ?? string.Empty,
                    AreaHash = _activeMapAreaHash,
                    WaystoneTier = Math.Max(1, _activeMapWaystoneTier),
                    IsSixMod = _activeMapIsSixMod,
                    IsVaalCorrupted = _activeMapIsVaalCorrupted,
                    Outcome = string.IsNullOrWhiteSpace(outcome) ? "Completed" : outcome,
                    DeathsInMap = ResurrectionTask.DeathsInCurrentMap,
                    DurationSeconds = durationSec,
                    XpDelta = xpDelta,
                    FarmingProfitExDelta = Math.Round(profitExDelta, 2),
                    T15PlusWaystonesDropped = t15Dropped,
                    HasBoss = _activeMapHasBoss,
                    IsIrradiated = _activeMapIsIrradiated,
                    IsCorrupted = _activeMapIsCorrupted,
                    LeagueMechanicCount = _activeMapLeagueCount,
                    MapModStats = _activeMapModStats != null ? new List<string>(_activeMapModStats) : new List<string>(),
                    GeneralAverageDps = dps.GeneralAverageDps,
                    BossAverageDps = dps.BossAverageDps
                });
                BotLearnerService.FlushToDisk();
            }
            catch (Exception ex)
            {
                Log.DebugFormat("[MapDeviceTask] RecordActiveMapOutcome note: {0}", ex.Message);
            }
        }

        private static Vector2i _lastEnteredNodeCoord = Vector2i.Zero;
        private static Vector2i _pendingFailedNodeCoord = Vector2i.Zero;
        private static string _pendingFailedNodeReason;

        public static void NotifyActiveMapIncomplete(string reason)
        {
            if (_lastEnteredNodeCoord != Vector2i.Zero)
            {
                _pendingFailedNodeCoord = _lastEnteredNodeCoord;
                _pendingFailedNodeReason = string.IsNullOrWhiteSpace(reason) ? "NativeIncomplete" : reason;
            }
            NotifyActiveMapTerminated(reason);
        }

        public static void NotifyActiveMapCompleted()
        {
            bool wasAlreadyCompleted = _activeMapCompleted;
            if (!wasAlreadyCompleted)
                RecordActiveMapOutcome("Completed");
            _activeMapCompleted = true;
            _mapOpenedAndUnfinished = false;
            _activeMapAreaName = string.Empty;
            if (!wasAlreadyCompleted)
            {
                AtlasProgressionService.OnMapCompleted();
                Log.Info("[MapDeviceTask] Active map marked completed — leftover portals will not be re-entered.");
            }
        }

        public static void NotifyActiveMapTerminated(string reason = null)
        {
            bool wasAlreadyCompleted = _activeMapCompleted;
            if (!wasAlreadyCompleted)
                RecordActiveMapOutcome(string.IsNullOrWhiteSpace(reason) ? "Terminated" : reason);
            _activeMapCompleted = true;
            _mapOpenedAndUnfinished = false;
            _activeMapAreaName = string.Empty;
            Log.WarnFormat("[MapDeviceTask] Active map terminated ({0}) — remaining portals will not be re-entered.",
                reason ?? "Terminated");
        }

        private static readonly TimeSpan FailedNodeCooldown = TimeSpan.FromMinutes(30);
        private static readonly string FailedNodesFilePath = Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, "Plugins", "ForbiddenRitesBot", "FailedAtlasNodes.json");
        private static readonly Dictionary<int, int> _portalEntryFailCounts = new Dictionary<int, int>();
        private static readonly HashSet<int> _unenterablePortalIds = new HashSet<int>();
        private readonly HashSet<Vector2i> _failedNodeCoords = new HashSet<Vector2i>();
        private readonly Dictionary<Vector2i, DateTime> _failedNodeTimestampsUtc = new Dictionary<Vector2i, DateTime>();
        private readonly Dictionary<Vector2i, int> _nodeOpenAttempts = new Dictionary<Vector2i, int>();
        private readonly HashSet<int> _craftedWaystoneIds = new HashSet<int>();
        private readonly HashSet<int> _craftedTabletIds = new HashSet<int>();
        private readonly Stopwatch _noWaystoneLogSw = new Stopwatch();
        private readonly Stopwatch _mapDeviceOperationSw = new Stopwatch();
        private readonly Dictionary<Vector2i, int> _towerRelayAttempts = new Dictionary<Vector2i, int>();
        private readonly Dictionary<Vector2i, int> _contentIconAttempts = new Dictionary<Vector2i, int>();
        private bool _hildaAllocAttemptedThisOpen;
        private readonly Stopwatch _returnMoveLogSw = new Stopwatch();
        private bool _pannedAtlasThisOpen;
        private bool _activeNodeIsTower;
        private int _activeNodeMinTier = 1;
        private int _activeNodeMinExplicitMods;
        private bool _pendingCraftWantRareWaystone;
        private int _pendingCraftMinExplicitMods;
        private AtlasPanel2.BiomeEnum? _activeNodeBiome;
        private Vector2i _activeNodeCoord = Vector2i.Zero;
        private int _slotAttemptsOnActiveNode;
        private int _traverseAttemptsOnActiveNode;
        private uint _lastTownHash;
        private bool _loadedFailedNodes;

        public string Name => "MapDeviceTask";
        public string Description => "Opens Atlas Map Device, slots Waystone/Tablets, traverses, and enters the spawned Map Portal.";
        public string Author => "ForbiddenRites";
        public string Version => "2.1.0";

        public void Start()
        {
            LoadFailedNodeCooldowns();
            _nodeOpenAttempts.Clear();
            _craftedWaystoneIds.Clear();
            _craftedTabletIds.Clear();
            _mapDeviceOperationSw.Reset();
            _pannedAtlasThisOpen = false;
            _activeNodeIsTower = false;
            _activeNodeMinTier = 1;
            _activeNodeMinExplicitMods = 0;
            _pendingCraftWantRareWaystone = false;
            _pendingCraftMinExplicitMods = 0;
            _activeNodeBiome = null;
            _activeNodeCoord = Vector2i.Zero;
            _slotAttemptsOnActiveNode = 0;
            _traverseAttemptsOnActiveNode = 0;
            _lastTownHash = 0;
        }

        private void EnsureFailedNodesLoaded()
        {
            if (!_loadedFailedNodes)
                LoadFailedNodeCooldowns();
        }

        private void LoadFailedNodeCooldowns()
        {
            _loadedFailedNodes = true;
            _failedNodeCoords.Clear();
            _failedNodeTimestampsUtc.Clear();
            try
            {
                if (!File.Exists(FailedNodesFilePath))
                    return;

                var raw = JsonConvert.DeserializeObject<Dictionary<string, DateTime>>(File.ReadAllText(FailedNodesFilePath));
                if (raw == null)
                    return;

                DateTime now = DateTime.UtcNow;
                bool prunedAny = false;
                foreach (var kvp in raw)
                {
                    if (string.IsNullOrWhiteSpace(kvp.Key))
                        continue;
                    var parts = kvp.Key.Split(',');
                    if (parts.Length != 2 ||
                        !int.TryParse(parts[0].Trim(), out int x) ||
                        !int.TryParse(parts[1].Trim(), out int y))
                        continue;

                    DateTime ts = kvp.Value.Kind == DateTimeKind.Utc ? kvp.Value : kvp.Value.ToUniversalTime();
                    if (now - ts < FailedNodeCooldown)
                    {
                        var coord = new Vector2i(x, y);
                        _failedNodeCoords.Add(coord);
                        _failedNodeTimestampsUtc[coord] = ts;
                    }
                    else
                    {
                        prunedAny = true;
                    }
                }

                if (_failedNodeCoords.Count > 0)
                {
                    Log.InfoFormat("[MapDeviceTask] Loaded {0} persisted Atlas failed-node cooldown(s) from '{1}'.",
                        _failedNodeCoords.Count, FailedNodesFilePath);
                }
                if (prunedAny)
                    SaveFailedNodeCooldowns();
            }
            catch (Exception ex)
            {
                Log.DebugFormat("[MapDeviceTask] Could not load FailedAtlasNodes.json: {0}", ex.Message);
            }
        }

        private void PruneExpiredFailedNodes()
        {
            EnsureFailedNodesLoaded();
            DateTime now = DateTime.UtcNow;
            var expired = _failedNodeTimestampsUtc
                .Where(kvp => now - kvp.Value >= FailedNodeCooldown)
                .Select(kvp => kvp.Key)
                .ToList();

            if (expired.Count == 0)
                return;

            foreach (var c in expired)
            {
                _failedNodeTimestampsUtc.Remove(c);
                _failedNodeCoords.Remove(c);
                _nodeOpenAttempts.Remove(c);
            }
            SaveFailedNodeCooldowns();
        }

        private void MarkNodeFailed(Vector2i coord, string reason)
        {
            if (coord == Vector2i.Zero)
                return;

            EnsureFailedNodesLoaded();
            _failedNodeCoords.Add(coord);
            _failedNodeTimestampsUtc[coord] = DateTime.UtcNow;
            SaveFailedNodeCooldowns();
            Log.InfoFormat("[MapDeviceTask] Persisted failed Atlas node {0} for {1:F0}m cooldown ({2}).",
                coord, FailedNodeCooldown.TotalMinutes, reason ?? "Failed");
        }

        private void ConsumePendingFailedNode()
        {
            if (_pendingFailedNodeCoord == Vector2i.Zero)
                return;
            var c = _pendingFailedNodeCoord;
            var r = _pendingFailedNodeReason;
            _pendingFailedNodeCoord = Vector2i.Zero;
            _pendingFailedNodeReason = null;
            MarkNodeFailed(c, r);
        }

        private void SaveFailedNodeCooldowns()
        {
            try
            {
                string dir = Path.GetDirectoryName(FailedNodesFilePath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);

                var dict = new Dictionary<string, DateTime>(StringComparer.Ordinal);
                foreach (var kvp in _failedNodeTimestampsUtc)
                    dict[$"{kvp.Key.X},{kvp.Key.Y}"] = kvp.Value;

                string tmp = FailedNodesFilePath + ".tmp";
                File.WriteAllText(tmp, JsonConvert.SerializeObject(dict, Formatting.Indented));
                File.Move(tmp, FailedNodesFilePath, overwrite: true);
            }
            catch (Exception ex)
            {
                Log.DebugFormat("[MapDeviceTask] Could not save FailedAtlasNodes.json: {0}", ex.Message);
            }
        }

        public void Stop() { }
        public void Tick() { }

        public MessageResult Message(Message message) => MessageResult.Unprocessed;
        public Task<LogicResult> Logic(Logic logic) => Task.FromResult(LogicResult.Unprovided);

        public static bool HasActiveUncompletedMapPortal(bool allowCompletedSuffixForUnfinishedMap = false)
        {
            return FindActiveUncompletedMapPortal(allowCompletedSuffixForUnfinishedMap) != null;
        }

        public static Portal FindActiveUncompletedMapPortal(
            bool allowCompletedSuffixForUnfinishedMap = false,
            string requiredMapName = null,
            HashSet<int> excludedPortalIds = null)
        {
            return LokiPoe.ObjectManager.GetObjectsByType<Portal>()
                .Where(p => p != null && p.IsValid && p.IsTargetable && p.Distance <= 180f &&
                            !_unenterablePortalIds.Contains(p.Id) &&
                            (excludedPortalIds == null || !excludedPortalIds.Contains(p.Id)))
                .Where(p =>
                {
                    string pName = p.Name ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(pName))
                        return false;
                    // Inactive pillar placeholders around the Ziggurat Map Device are named "Map Portal".
                    if (string.Equals(pName.Trim(), "Map Portal", StringComparison.OrdinalIgnoreCase))
                        return false;
                    // Never treat leftover Endgame League Hub portals at the Map Device as unfinished combat maps.
                    if (string.IsNullOrWhiteSpace(requiredMapName) &&
                        (pName.Contains("Monastery of the Keepers", StringComparison.OrdinalIgnoreCase) ||
                         pName.Contains("Well of Souls", StringComparison.OrdinalIgnoreCase) ||
                         pName.Contains("Caer Tarth", StringComparison.OrdinalIgnoreCase) ||
                         pName.Contains("Withered Willow", StringComparison.OrdinalIgnoreCase) ||
                         pName.Contains("Withered Hollow", StringComparison.OrdinalIgnoreCase) ||
                         pName.Contains("Vaal Ruins", StringComparison.OrdinalIgnoreCase) ||
                         pName.Contains("Ruins of Kingsmarch", StringComparison.OrdinalIgnoreCase)))
                    {
                        return false;
                    }
                    if (!string.IsNullOrWhiteSpace(requiredMapName) &&
                        !pName.Contains(requiredMapName, StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }
                    if (pName.Contains("(Completed)", StringComparison.OrdinalIgnoreCase))
                    {
                        // PoE2 renames portals to "<MapName> (Completed)" as soon as the map boss dies,
                        // even when >10 monsters or Abyss/Expedition/Ritual POIs remain and we only left mid-map to stash!
                        if (!allowCompletedSuffixForUnfinishedMap)
                            return false;
                        if (!string.IsNullOrWhiteSpace(_activeMapAreaName) &&
                            !pName.Contains(_activeMapAreaName, StringComparison.OrdinalIgnoreCase))
                        {
                            return false;
                        }
                    }
                    return true;
                })
                .OrderBy(p => p.Distance)
                .FirstOrDefault();
        }

        private static async Task<bool> EnterActiveMapPortalAsync(Portal portal)
        {
            if (portal == null || !portal.IsValid)
                return false;

            if (LokiPoe.InGameState.AtlasUi.IsOpened || LokiPoe.InGameState.InventoryUi.IsOpened)
            {
                await ForbiddenRitesSuite.Bot.UiEscapeGuard.SafeCloseUiAsync(
                    () => LokiPoe.InGameState.AtlasUi.IsOpened || LokiPoe.InGameState.InventoryUi.IsOpened,
                    250, 2, "MapDeviceTask.CloseBeforePortal");
            }

            if (!portal.IsValid)
                return true;

            if (portal.Distance > 15f)
            {
                Log.InfoFormat("[MapDeviceTask] Approaching active Map Portal '{0}' at {1} (dist={2:F1})...",
                    portal.Name, portal.Position, portal.Distance);
                PlayerMoverManager.Current?.MoveTowards(portal.Position);
                await Coroutine.Sleep(120);
                return true;
            }

            uint preHash = LokiPoe.LocalData.AreaHash;
            string pLabel = portal.Name ?? "Map";
            Log.InfoFormat("[MapDeviceTask] Entering Map Portal '{0}' (dist={1:F1})...", pLabel, portal.Distance);

            if (LokiPoe.InGameState.GlobalWarningDialog.IsAtlasResetWarningOpen)
            {
                Log.InfoFormat("[MapDeviceTask] Confirming pre-entry AtlasResetWarning ('{0}').",
                    LokiPoe.InGameState.GlobalWarningDialog.BodyText);
                LokiPoe.InGameState.GlobalWarningDialog.ConfirmDialog();
                await Coroutine.Sleep(250);
            }
            if (LokiPoe.InGameState.GlobalWarningDialog.IsOpened)
            {
                LokiPoe.InGameState.GlobalWarningDialog.ConfirmDialog();
                await Coroutine.Sleep(250);
            }

            await Coroutines.FinishCurrentAction(true);
            try
            {
                await Coroutines.InteractWith(portal, false);
            }
            catch (System.IO.InvalidDataException)
            {
                await Coroutine.Sleep(600);
                return true;
            }

            for (int w = 0; w < 12; w++)
            {
                await Coroutine.Sleep(250);
                if (!LokiPoe.IsInGame || LokiPoe.LocalData.AreaHash != preHash || LokiPoe.CurrentWorldArea?.IsMap == true)
                {
                    _portalEntryFailCounts.Remove(portal.Id);
                    Log.InfoFormat("[MapDeviceTask] Successfully entered map '{0}'!", pLabel);
                    return true;
                }

                if (LokiPoe.InGameState.GlobalWarningDialog.IsOpened)
                {
                    Log.Info("[MapDeviceTask] Confirming GlobalWarningDialog on Map Portal entry.");
                    LokiPoe.InGameState.GlobalWarningDialog.ConfirmDialog();
                }
                if (LokiPoe.InGameState.GlobalWarningDialog.IsAtlasResetWarningOpen)
                {
                    Log.InfoFormat("[MapDeviceTask] Confirming AtlasResetWarning ('{0}') on Map Portal entry.",
                        LokiPoe.InGameState.GlobalWarningDialog.BodyText);
                    LokiPoe.InGameState.GlobalWarningDialog.ConfirmDialog();
                }
            }

            _portalEntryFailCounts.TryGetValue(portal.Id, out int failCount);
            failCount++;
            _portalEntryFailCounts[portal.Id] = failCount;
            Log.WarnFormat("[MapDeviceTask] Map Portal '{0}' entry attempt {1}/3 did not zone in.", pLabel, failCount);
            if (failCount >= 3)
            {
                _unenterablePortalIds.Add(portal.Id);
                NotifyActiveMapTerminated($"Portal '{pLabel}' unenterable after {failCount} tries (0 portals left)");
            }

            return true;
        }

        private static async Task<bool> EnsureInventoryUiOpenAsync()
        {
            if (LokiPoe.InGameState.InventoryUi.IsOpened)
                return true;

            LokiPoe.Input.SimulateKeyEvent(LokiPoe.Input.Binding.open_inventory_panel, true, false, false);
            for (int i = 0; i < 8; i++)
            {
                await Coroutine.Sleep(125);
                if (LokiPoe.InGameState.InventoryUi.IsOpened)
                    return true;
            }
            return LokiPoe.InGameState.InventoryUi.IsOpened;
        }

        private static async Task ClearCursorToMainInventoryAsync()
        {
            if (LokiPoe.InGameState.CursorItemOverlay.Item == null)
                return;

            var mainCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
            if (mainCtrl?.Inventory == null)
                return;

            var item = LokiPoe.InGameState.CursorItemOverlay.Item;
            var sz = item.Size;
            if (sz.X <= 0 || sz.Y <= 0) sz = new Vector2i(1, 1);

            if (mainCtrl.Inventory.CanFitItem(sz, out int col, out int row))
            {
                mainCtrl.PlaceCursorInto(col, row, false, true);
                await Coroutine.Sleep(200);
            }
        }

        private static bool HasActivePrecursorTowerQuest()
        {
            try
            {
                var qs = LokiPoe.InGameState.GetCurrentQuestStates();
                if (qs != null && qs.TryGetValue("EndgameQuestInvestigateTower", out var entry) &&
                    entry.Value != null && entry.Value.Id != 0 && entry.Value.Id != 255)
                {
                    return true;
                }
            }
            catch { }
            return false;
        }

        public async Task<bool> Run()
        {
            if (!BotManager.IsRunning || !LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return false;

            if (TradeSellerTask.HasActiveTrade)
                return false;

            var area = LokiPoe.CurrentWorldArea;
            if (area == null)
                return false;

            bool inEndgameHub = area.IsHideoutArea ||
                                string.Equals(area.Id, "G_Endgame_Town", StringComparison.OrdinalIgnoreCase);
            if (!inEndgameHub)
                return false;

            ConsumePendingFailedNode();

            // Yield if town vendor/stash/reforge/atlas-skills/dialog windows are actively open
            if (LokiPoe.InGameState.StashUi.IsOpened ||
                LokiPoe.InGameState.NPCBuyWindowUi.IsOpened ||
                LokiPoe.InGameState.DisenchantUi.IsOpened ||
                LokiPoe.InGameState.ReforgingBenchUi.IsOpened ||
                LokiPoe.InGameState.AtlasSkillsUi.IsOpened ||
                LokiPoe.InGameState.NpcDialogUi.IsOpened ||
                LokiPoe.InGameState.RewardUi.IsOpened)
            {
                return false;
            }

            uint curHash = LokiPoe.LocalData.AreaHash;
            if (curHash != _lastTownHash)
            {
                _lastTownHash = curHash;
                _slotAttemptsOnActiveNode = 0;
                _traverseAttemptsOnActiveNode = 0;
            }

            // 0. 20s Map Device Stall Watchdog & Warning Dialog Guard while AtlasUi is open
            if (!LokiPoe.InGameState.AtlasUi.IsOpened)
            {
                _mapDeviceOperationSw.Reset();
                _pannedAtlasThisOpen = false;
                _activeNodeMinExplicitMods = 0;
            }
            else
            {
                if (!_mapDeviceOperationSw.IsRunning)
                    _mapDeviceOperationSw.Restart();

                if (LokiPoe.InGameState.GlobalWarningDialog.IsAtlasResetWarningOpen)
                {
                    Log.InfoFormat("[MapDeviceTask] Confirming open AtlasResetWarning ('{0}').",
                        LokiPoe.InGameState.GlobalWarningDialog.BodyText);
                    LokiPoe.InGameState.GlobalWarningDialog.ConfirmDialog();
                    await Coroutine.Sleep(300);
                }
                if (LokiPoe.InGameState.GlobalWarningDialog.IsOpened)
                {
                    Log.Info("[MapDeviceTask] Confirming open GlobalWarningDialog.");
                    LokiPoe.InGameState.GlobalWarningDialog.ConfirmDialog();
                    await Coroutine.Sleep(300);
                }

                if (_mapDeviceOperationSw.ElapsedMilliseconds >= 20_000)
                {
                    Log.WarnFormat("[MapDeviceTask] 20s Map Device stall watchdog triggered ({0}ms, activeNode={1}, mapDeviceOpen={2})! Resetting UI & requesting sustain pass.",
                        _mapDeviceOperationSw.ElapsedMilliseconds,
                        _activeNodeCoord,
                        LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.IsOpened);

                    if (LokiPoe.InGameState.CursorItemOverlay.Item != null)
                    {
                        await EnsureInventoryUiOpenAsync();
                        await ClearCursorToMainInventoryAsync();
                    }

                    await ForbiddenRitesSuite.Bot.UiEscapeGuard.SafeCloseUiAsync(
                        () => LokiPoe.InGameState.AtlasUi.IsOpened || LokiPoe.InGameState.InventoryUi.IsOpened,
                        250, 3, "MapDeviceTask.20sWatchdog");

                    if (_activeNodeCoord != Vector2i.Zero)
                        MarkNodeFailed(_activeNodeCoord, "MapDevice20sTimeout");

                    _activeNodeCoord = Vector2i.Zero;
                    _activeNodeIsTower = false;
                    _activeNodeMinTier = 1;
                    _activeNodeMinExplicitMods = 0;
            _pendingCraftWantRareWaystone = false;
            _pendingCraftMinExplicitMods = 0;
                    _slotAttemptsOnActiveNode = 0;
                    _traverseAttemptsOnActiveNode = 0;
                    _mapDeviceOperationSw.Reset();
                    _pannedAtlasThisOpen = false;
                    TownVendorAndStashTask.RequestEndgameSustainPass("MapDevice20sTimeout");
                    return true;
                }
            }

            // 1. Active, uncompleted Map Portal check + Post-Death / Mid-Map Stash Walk-Back (<= 28f of Map Device!)
            if (!LokiPoe.InGameState.AtlasUi.IsOpened && !_activeMapCompleted)
            {
                if (_mapOpenedAndUnfinished)
                {
                    Vector2i deviceAnchor = LokiPoe.ObjectManager.MapDevice?.Position
                        ?? (string.Equals(area.Id, "G_Endgame_Town", StringComparison.OrdinalIgnoreCase)
                            ? ZigguratRefugeMapDevicePos
                            : Vector2i.Zero);

                    if (deviceAnchor != Vector2i.Zero && LokiPoe.MyPosition.Distance(deviceAnchor) > 28f)
                    {
                        if (!_returnMoveLogSw.IsRunning || _returnMoveLogSw.ElapsedMilliseconds >= 3000)
                        {
                            _returnMoveLogSw.Restart();
                            Log.InfoFormat("[MapDeviceTask] Returning toward Map Device at {0} (dist={1:F0}) after mid-map exit/death to re-enter unfinished map...",
                                deviceAnchor, LokiPoe.MyPosition.Distance(deviceAnchor));
                        }
                        PlayerMoverManager.Current?.MoveTowards(deviceAnchor);
                        await Coroutine.Sleep(120);
                        return true;
                    }

                    var postDeathPortal = FindActiveUncompletedMapPortal(
                        allowCompletedSuffixForUnfinishedMap: true,
                        requiredMapName: _activeMapAreaName);
                    if (postDeathPortal != null)
                    {
                        return await EnterActiveMapPortalAsync(postDeathPortal);
                    }

                    bool hasCompletedMapPortals = LokiPoe.ObjectManager.GetObjectsByType<Portal>()
                        .Any(p => p != null && p.IsValid && p.IsTargetable && p.Distance <= 95f &&
                                  (p.Name ?? string.Empty).Contains("(Completed)", StringComparison.OrdinalIgnoreCase));
                    if (hasCompletedMapPortals)
                    {
                        Log.Info("[MapDeviceTask] Detected '(Completed)' portals around Map Device after mid-map town trip — marking active map completed.");
                        NotifyActiveMapCompleted();
                    }
                    else
                    {
                        // 0 portals remain around the Map Device -> map failed / last portal closed!
                        _mapOpenedAndUnfinished = false;
                        var fatalMods = ResurrectionTask.ConsumePendingDeathMapMods();
                        if (fatalMods != null && fatalMods.Count > 0)
                            WaystoneManager.RecordFatalMapDeathMods(fatalMods);
                        AtlasProgressionService.ApplyDeathTierStepDown("ZeroPortalsRemainingAfterDeath");
                        Log.Warn("[MapDeviceTask] 0 portals remain around Map Device after unfinished map — applied -1 tier step-down and proceeding to open a new map.");
                    }
                }
                else
                {
                    var existingPortal = FindActiveUncompletedMapPortal();
                    if (existingPortal != null)
                    {
                        _mapOpenedAndUnfinished = true;
                    _lastEnteredNodeCoord = _activeNodeCoord;
                        return await EnterActiveMapPortalAsync(existingPortal);
                    }
                }
            }

            // 2. Inspect inventory Waystones & Wisdom Scroll availability
            var invItems = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items
                ?? LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items;
            bool hasWisdomScroll = WaystoneManager.HasWisdomScroll(invItems);

            int highestRunnableTier = invItems?
                .Where(w => WaystoneManager.CanIdentifyOrUseInMapDevice(w, hasWisdomScroll) && !WaystoneManager.HasLethalModifier(w))
                .Select(WaystoneManager.GetWaystoneTier)
                .DefaultIfEmpty(1)
                .Max() ?? 1;

            AtlasProgressionService.UpdatePhase(highestRunnableTier, LokiPoe.Me.Level);
            var (minTier, maxTier) = AtlasProgressionService.GetTargetTierRange();

            bool preferJuicedWaystone = _activeNodeBiome.HasValue &&
                (AtlasProgressionService.IsCityBiome(_activeNodeBiome.Value) ||
                 AtlasProgressionService.IsCurrencyRichBiome(_activeNodeBiome.Value));

            int requiredExplicitMods = _activeNodeMinExplicitMods;
            if (requiredExplicitMods <= 0 && LokiPoe.InGameState.AtlasUi.IsOpened)
            {
                try
                {
                    var peekNodes = LokiPoe.InGameState.AtlasUi.UsableAtlasNodes;
                    if (peekNodes != null)
                    {
                        var peekTarget = AtlasProgressionService.SelectNextAtlasNode(
                            peekNodes, _failedNodeCoords, HasActivePrecursorTowerQuest(), highestRunnableTier);
                        if (peekTarget != null)
                            requiredExplicitMods = AtlasProgressionService.GetMinWaystoneExplicitModsRequired(peekTarget);
                    }
                }
                catch { }
            }

            Item waystone;
            if (ForbiddenRitesSettings.Instance.DrainTier1WaystonesFirst)
            {
                waystone = WaystoneManager.SelectBestWaystone(invItems, 1, 1, allowUnidentified: hasWisdomScroll, preferHighModWaystone: preferJuicedWaystone, minExplicitMods: requiredExplicitMods);
            }
            else if (ForbiddenRitesSettings.Instance.RunHighestStashWaystonesAfterDrain)
            {
                int highestCap = (AtlasProgressionService.DeathTierStepDownMapsRemaining > 0 && AtlasProgressionService.TemporaryMaxTierCap.HasValue)
                    ? Math.Max(1, AtlasProgressionService.TemporaryMaxTierCap.Value)
                    : 16;
                int invRunnableT15Count = invItems?.Count(w =>
                    WaystoneManager.CanIdentifyOrUseInMapDevice(w, hasWisdomScroll) &&
                    !WaystoneManager.HasLethalModifier(w) &&
                    WaystoneManager.GetWaystoneTier(w) >= 15) ?? 0;

                if (AtlasProgressionService.IsActiveNodeTravelBossRush && _activeNodeMinTier <= 10 && invRunnableT15Count < 4)
                {
                    int travelCap = Math.Min(highestCap, 13);
                    waystone = WaystoneManager.SelectBestWaystone(invItems, Math.Max(10, _activeNodeMinTier), travelCap, allowUnidentified: hasWisdomScroll, minExplicitMods: requiredExplicitMods)
                        ?? WaystoneManager.SelectBestWaystone(invItems, Math.Max(1, _activeNodeMinTier), travelCap, allowUnidentified: hasWisdomScroll, minExplicitMods: requiredExplicitMods);
                    if (waystone != null)
                        Log.InfoFormat("[MapDeviceTask] Conserving T15s (stock={0} < 4) on travel node — selected T{1} Waystone '{2}'.",
                            invRunnableT15Count, WaystoneManager.GetWaystoneTier(waystone), waystone.FullName ?? waystone.Name);
                }
                else
                {
                    waystone = null;
                }

                if (waystone == null)
                    waystone = WaystoneManager.SelectBestWaystone(invItems, Math.Max(1, _activeNodeMinTier), highestCap, allowUnidentified: hasWisdomScroll, preferHighModWaystone: preferJuicedWaystone, minExplicitMods: requiredExplicitMods);
                if (waystone == null && highestCap < 16 && TownVendorAndStashTask.HasExhaustedSustainPassesForCurrentArea())
                    waystone = WaystoneManager.SelectBestWaystone(invItems, Math.Max(1, _activeNodeMinTier), 16, allowUnidentified: hasWisdomScroll, preferHighModWaystone: preferJuicedWaystone, minExplicitMods: requiredExplicitMods);
            }
            else
            {
                waystone = WaystoneManager.SelectBestWaystone(invItems, minTier, maxTier, allowUnidentified: hasWisdomScroll, preferHighModWaystone: preferJuicedWaystone, minExplicitMods: requiredExplicitMods);
                if (waystone == null &&
                    (AtlasProgressionService.DeathTierStepDownMapsRemaining <= 0 || TownVendorAndStashTask.HasExhaustedSustainPassesForCurrentArea()))
                {
                    waystone = WaystoneManager.SelectBestWaystone(invItems, 1, 16, allowUnidentified: hasWisdomScroll, preferHighModWaystone: preferJuicedWaystone, minExplicitMods: requiredExplicitMods);
                }
            }

            // If a node requires explicit mods (e.g. 4+ for Corrupted Nexus) and none exist yet, select an uncorrupted candidate
            // ONLY if it has not already been craft-attempted and we actually hold orbs capable of upgrading it.
            if (waystone == null && requiredExplicitMods > 0)
            {
                bool hasAlch = invItems?.Any(i => i != null && i.IsValid && string.Equals(i.Name, "Orb of Alchemy", StringComparison.OrdinalIgnoreCase) && i.StackCount > 0) ?? false;
                bool hasTransmute = invItems?.Any(i => i != null && i.IsValid && string.Equals(i.Name, "Orb of Transmutation", StringComparison.OrdinalIgnoreCase) && i.StackCount > 1) ?? false;
                bool hasRegal = invItems?.Any(i => i != null && i.IsValid && string.Equals(i.Name, "Regal Orb", StringComparison.OrdinalIgnoreCase) && i.StackCount >= 1) ?? false;
                int exaltTotal = invItems?.Where(i => i != null && i.IsValid && string.Equals(i.Name, "Exalted Orb", StringComparison.OrdinalIgnoreCase)).Sum(i => Math.Max(1, i.StackCount)) ?? 0;

                var craftableCandidates = invItems?.Where(w =>
                {
                    if (!WaystoneManager.IsWaystone(w) || w.IsCorrupted || w.IsMirrored)
                        return false;
                    if (!w.IsIdentified)
                        return hasWisdomScroll && w.Rarity == Rarity.Rare;
                    if (_craftedWaystoneIds.Contains(w.LocalId))
                        return false;

                    int curMods = WaystoneManager.GetExplicitModCount(w);
                    if (curMods >= requiredExplicitMods)
                        return true;
                    int missing = requiredExplicitMods - curMods;
                    if (w.Rarity == Rarity.Normal)
                        return (hasAlch || (hasTransmute && (requiredExplicitMods <= 2 || hasRegal))) &&
                               (requiredExplicitMods < 4 || exaltTotal >= 1);
                    if (w.Rarity == Rarity.Magic)
                        return (requiredExplicitMods < 3 || hasRegal) &&
                               (requiredExplicitMods < 4 || exaltTotal >= Math.Max(1, requiredExplicitMods - 3));
                    if (w.Rarity == Rarity.Rare)
                        return exaltTotal >= missing;
                    return false;
                });

                waystone = WaystoneManager.SelectBestWaystone(craftableCandidates, Math.Max(1, _activeNodeMinTier), 16, allowUnidentified: hasWisdomScroll, preferHighModWaystone: true, minExplicitMods: 0);
            }

            bool alreadyHasValidSlottedWaystone =
                LokiPoe.InGameState.AtlasUi.IsOpened &&
                LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.IsOpened &&
                (LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.Waystone_InventoryControl?.Inventory?.Items
                    ?.Any(w => WaystoneManager.CanUseDirectlyInMapDevice(w) &&
                               !WaystoneManager.HasLethalModifier(w) &&
                               WaystoneManager.GetWaystoneTier(w) >= _activeNodeMinTier &&
                               WaystoneManager.GetExplicitModCount(w) >= _activeNodeMinExplicitMods) ?? false);

            if (waystone == null && !alreadyHasValidSlottedWaystone)
            {
                if (LokiPoe.InGameState.CursorItemOverlay.Item != null)
                {
                    await EnsureInventoryUiOpenAsync();
                    await ClearCursorToMainInventoryAsync();
                }
                if (LokiPoe.InGameState.AtlasUi.IsOpened || LokiPoe.InGameState.InventoryUi.IsOpened)
                {
                    await ForbiddenRitesSuite.Bot.UiEscapeGuard.SafeCloseUiAsync(
                        () => LokiPoe.InGameState.AtlasUi.IsOpened || LokiPoe.InGameState.InventoryUi.IsOpened,
                        250, 2, "MapDeviceTask.NoRunnableWaystone");
                }
                _mapDeviceOperationSw.Reset();
                _pannedAtlasThisOpen = false;
                _activeNodeMinExplicitMods = 0;
            _pendingCraftWantRareWaystone = false;
            _pendingCraftMinExplicitMods = 0;

                bool requestedSustain = TownVendorAndStashTask.RequestEndgameSustainPass("NoRunnableWaystone");
                if (!_noWaystoneLogSw.IsRunning || _noWaystoneLogSw.ElapsedMilliseconds >= 5000)
                {
                    _noWaystoneLogSw.Restart();
                    int rawWsCount = invItems?.Count(WaystoneManager.IsWaystone) ?? 0;
                    Log.WarnFormat("[MapDeviceTask] No runnable Waystone in backpack (rawWaystones={0}, hasWisdomScroll={1}, tierRange={2}-{3}, sustainRequested={4}).",
                        rawWsCount, hasWisdomScroll, minTier, maxTier, requestedSustain);
                }
                return false;
            }

            // 2b. If chosen Waystone is unidentified Magic/Rare and we have a Scroll of Wisdom, close AtlasUi FIRST and identify it BEFORE slotting!
            if (waystone != null && !WaystoneManager.CanUseDirectlyInMapDevice(waystone))
            {
                if (LokiPoe.InGameState.AtlasUi.IsOpened)
                {
                    await ForbiddenRitesSuite.Bot.UiEscapeGuard.SafeCloseUiAsync(
                        () => LokiPoe.InGameState.AtlasUi.IsOpened, 250, 2, "MapDeviceTask.CloseAtlasBeforeIdentify");
                    _mapDeviceOperationSw.Reset();
                    _pannedAtlasThisOpen = false;
                    return true;
                }

                if (!await EnsureInventoryUiOpenAsync())
                    return true;

                var mainCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
                var liveScroll = mainCtrl?.Inventory?.Items?.FirstOrDefault(i =>
                    i != null && i.IsValid && string.Equals(i.Name, "Scroll of Wisdom", StringComparison.OrdinalIgnoreCase));
                var liveWs = mainCtrl?.Inventory?.Items?.FirstOrDefault(i => i != null && i.IsValid && i.LocalId == waystone.LocalId);

                if (liveScroll != null && liveWs != null)
                {
                    Log.InfoFormat("[MapDeviceTask] Identifying {0} Waystone '{1}' (LocalId={2}) with Scroll of Wisdom...",
                        liveWs.Rarity, liveWs.FullName ?? liveWs.Name, liveWs.LocalId);
                    mainCtrl.UseItem(liveScroll.LocalId);
                    await Coroutine.Sleep(150);
                    mainCtrl.ApplyCursorTo(liveWs.LocalId);
                    await Coroutine.Sleep(350);
                    await ClearCursorToMainInventoryAsync();
                    return true;
                }
            }

            // 2c. Smart Progressive Waystone Rolling (never under open AtlasUi):
            // - T6+ Waystones OR Juiced Atlas nodes (Boss/Nexus/Irradiated/Corrupted/Multi-Mechanic): upgrade to Rare
            // - T14+ Waystones (or T11+ on Juiced nodes): Exalt-slam Rare Waystones to 6 mods to unlock all 3 Tablet slots (reserve >5 Exalts)
            // - T15 6-mod Rare Waystones on Juiced nodes: Vaal Orb for T16/8-mod corruption (reserve >3 Vaals)
            // - T1-T5 regular nodes: upgrade Normal -> 2-mod Magic (Transmute + Augment) & augment 1-mod Magic Waystones!
            if (waystone != null &&
                waystone.IsIdentified &&
                !waystone.IsCorrupted &&
                !_craftedWaystoneIds.Contains(waystone.LocalId))
            {
                int wsTier = WaystoneManager.GetWaystoneTier(waystone);
                bool isJuicedNode = false;
                int targetExplicitModsReq = _activeNodeMinExplicitMods;
                try
                {
                    var usableNodes = LokiPoe.InGameState.AtlasUi.UsableAtlasNodes;
                    if (usableNodes != null)
                    {
                        var peekNode = AtlasProgressionService.SelectNextAtlasNode(
                            usableNodes, _failedNodeCoords, HasActivePrecursorTowerQuest(), wsTier);
                        if (peekNode != null)
                        {
                            targetExplicitModsReq = Math.Max(targetExplicitModsReq, AtlasProgressionService.GetMinWaystoneExplicitModsRequired(peekNode));
                            if (peekNode.IsCorrupted || peekNode.IsCorruptedNexus ||
                                peekNode.ExtraAtlasPassiveGranted > 0 || peekNode.IsUnique || peekNode.IsIrradiated ||
                                (peekNode.Content != null && peekNode.Content.Any(c =>
                                    !string.IsNullOrEmpty(c?.Id) && !c.IsAncientModifier &&
                                    (c.Id.Contains("Boss", StringComparison.OrdinalIgnoreCase) ||
                                     c.Id.Contains("Nexus", StringComparison.OrdinalIgnoreCase) ||
                                     c.Id.Contains("Delirium", StringComparison.OrdinalIgnoreCase) ||
                                     c.Id.Contains("Breach", StringComparison.OrdinalIgnoreCase) ||
                                     c.Id.Contains("Ritual", StringComparison.OrdinalIgnoreCase) ||
                                     c.Id.Contains("Expedition", StringComparison.OrdinalIgnoreCase) ||
                                     c.Id.Contains("Abyss", StringComparison.OrdinalIgnoreCase)))) ||
                                (peekNode.Content != null && peekNode.Content.Any(c =>
                                    (c?.Name ?? c?.ToString() ?? string.Empty).Contains("Boss", StringComparison.OrdinalIgnoreCase) ||
                                    (c?.Name ?? c?.ToString() ?? string.Empty).Contains("Nexus", StringComparison.OrdinalIgnoreCase))))
                            {
                                isJuicedNode = true;
                            }
                        }
                    }
                }
                catch { }

                (isJuicedNode, targetExplicitModsReq) = ResolveWaystoneCraftIntent(
                    isJuicedNode,
                    _pendingCraftWantRareWaystone,
                    targetExplicitModsReq,
                    _pendingCraftMinExplicitMods);

                int runnableT15Count = invItems?.Count(w =>
                    WaystoneManager.CanIdentifyOrUseInMapDevice(w, hasWisdomScroll) &&
                    !WaystoneManager.HasLethalModifier(w) &&
                    WaystoneManager.GetWaystoneTier(w) >= 15) ?? 0;
                int runnableT14PlusCount = invItems?.Count(w =>
                    WaystoneManager.CanIdentifyOrUseInMapDevice(w, hasWisdomScroll) &&
                    !WaystoneManager.HasLethalModifier(w) &&
                    WaystoneManager.GetWaystoneTier(w) >= 14) ?? 0;
                bool needsExplicitUpgrade = WaystoneManager.NeedsExplicitModUpgrade(waystone, targetExplicitModsReq);
                bool blockSixModOrVaal = BotLearnerService.ShouldBlockSixModOrVaal(runnableT15Count);
                bool wantRareWaystone = wsTier >= 6 || isJuicedNode || (needsExplicitUpgrade && targetExplicitModsReq >= 3);
                bool wantSixModWaystone = (!blockSixModOrVaal && (wsTier >= 14 || (isJuicedNode && wsTier >= 11))) ||
                                          (needsExplicitUpgrade && targetExplicitModsReq >= 4);
                bool wantVaalWaystone = !blockSixModOrVaal && runnableT15Count >= 4 &&
                                        ((wsTier == 14 && runnableT14PlusCount >= 2) ||
                                         (wsTier >= 15 && runnableT15Count >= 4));

                int minRegalStack = needsExplicitUpgrade ? 1 : 3;
                int minExaltStack = needsExplicitUpgrade ? 1 : 5;
                var transmute = invItems?.FirstOrDefault(i => i != null && i.IsValid &&
                    string.Equals(i.Name, "Orb of Transmutation", StringComparison.OrdinalIgnoreCase) && i.StackCount > 1);
                var aug = invItems?.FirstOrDefault(i => i != null && i.IsValid &&
                    string.Equals(i.Name, "Orb of Augmentation", StringComparison.OrdinalIgnoreCase) && i.StackCount > 1);
                var alch = wantRareWaystone ? invItems?.FirstOrDefault(i => i != null && i.IsValid &&
                    string.Equals(i.Name, "Orb of Alchemy", StringComparison.OrdinalIgnoreCase) && i.StackCount > (needsExplicitUpgrade ? 0 : 3)) : null;
                var regal = wantRareWaystone ? invItems?.FirstOrDefault(i => i != null && i.IsValid &&
                    string.Equals(i.Name, "Regal Orb", StringComparison.OrdinalIgnoreCase) && i.StackCount >= minRegalStack) : null;
                var exalt = wantSixModWaystone ? invItems?.FirstOrDefault(i => i != null && i.IsValid &&
                    string.Equals(i.Name, "Exalted Orb", StringComparison.OrdinalIgnoreCase) && i.StackCount >= minExaltStack) : null;
                var vaal = wantVaalWaystone ? invItems?.FirstOrDefault(i => i != null && i.IsValid &&
                    string.Equals(i.Name, "Vaal Orb", StringComparison.OrdinalIgnoreCase) && i.StackCount > 3) : null;

                bool canCraftNormal = waystone.Rarity == Rarity.Normal && (alch != null || transmute != null);
                bool canCraftMagic = waystone.Rarity == Rarity.Magic &&
                                     (((waystone.Affixes?.Count() ?? 2) < 2 && aug != null) || (wantRareWaystone && regal != null));
                int desiredRareMods = Math.Max(needsExplicitUpgrade ? targetExplicitModsReq : 0, (!blockSixModOrVaal && (wsTier >= 14 || (isJuicedNode && wsTier >= 11))) ? 6 : 0);
                bool canCraftRare = waystone.Rarity == Rarity.Rare &&
                                    ((desiredRareMods > 0 && WaystoneManager.GetExplicitModCount(waystone) < desiredRareMods && exalt != null) ||
                                     ((waystone.Affixes?.Count() ?? 0) >= 6 && vaal != null));

                if (canCraftNormal || canCraftMagic || canCraftRare)
                {
                    if (LokiPoe.InGameState.AtlasUi.IsOpened)
                    {
                        _pendingCraftWantRareWaystone = wantRareWaystone;
                        _pendingCraftMinExplicitMods = Math.Max(_pendingCraftMinExplicitMods, targetExplicitModsReq);
                        await ForbiddenRitesSuite.Bot.UiEscapeGuard.SafeCloseUiAsync(
                            () => LokiPoe.InGameState.AtlasUi.IsOpened, 250, 2, "MapDeviceTask.CloseAtlasBeforeCraft");
                        _mapDeviceOperationSw.Reset();
                        _pannedAtlasThisOpen = false;
                        return true;
                    }

                    _pendingCraftWantRareWaystone = false;
                    _pendingCraftMinExplicitMods = 0;
                    _craftedWaystoneIds.Add(waystone.LocalId);
                    if (await EnsureInventoryUiOpenAsync())
                    {
                        var mainCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
                        Vector2i wsTopLeft = waystone.LocationTopLeft;

                        if (waystone.Rarity == Rarity.Normal && alch != null)
                        {
                            Log.InfoFormat("[MapDeviceTask] Upgrading Normal '{0}' (T{1}) to Rare with Orb of Alchemy...", waystone.Name, wsTier);
                            mainCtrl.UseItem(alch.LocalId);
                            await Coroutine.Sleep(140);
                            mainCtrl.ApplyCursorTo(waystone.LocalId);
                            await Coroutine.Sleep(300);
                            await ClearCursorToMainInventoryAsync();
                        }
                        else if (waystone.Rarity == Rarity.Normal && transmute != null)
                        {
                            Log.InfoFormat("[MapDeviceTask] Upgrading Normal '{0}' (T{1}) to Magic with Orb of Transmutation...", waystone.Name, wsTier);
                            mainCtrl.UseItem(transmute.LocalId);
                            await Coroutine.Sleep(140);
                            mainCtrl.ApplyCursorTo(waystone.LocalId);
                            await Coroutine.Sleep(300);
                            await ClearCursorToMainInventoryAsync();
                        }

                        var liveAug = mainCtrl?.Inventory?.Items?.FirstOrDefault(i => i != null && i.IsValid &&
                            string.Equals(i.Name, "Orb of Augmentation", StringComparison.OrdinalIgnoreCase) && i.StackCount > 1);
                        var magicWs = mainCtrl?.Inventory?.Items?.FirstOrDefault(i => i != null && i.IsValid &&
                                i.LocationTopLeft == wsTopLeft && WaystoneManager.IsWaystone(i) && i.Rarity == Rarity.Magic)
                            ?? mainCtrl?.Inventory?.Items?.FirstOrDefault(i => i != null && i.IsValid &&
                                i.LocalId == waystone.LocalId && WaystoneManager.IsWaystone(i) && i.Rarity == Rarity.Magic);

                        if (liveAug != null && magicWs != null && (magicWs.Affixes?.Count() ?? 2) < 2)
                        {
                            Log.InfoFormat("[MapDeviceTask] Augmenting 1-mod Magic Waystone '{0}' with Orb of Augmentation...", magicWs.FullName ?? magicWs.Name);
                            mainCtrl.UseItem(liveAug.LocalId);
                            await Coroutine.Sleep(140);
                            mainCtrl.ApplyCursorTo(magicWs.LocalId);
                            await Coroutine.Sleep(250);
                            await ClearCursorToMainInventoryAsync();
                        }

                        if (wantRareWaystone)
                        {
                            int reqRegalMin = needsExplicitUpgrade ? 1 : 3;
                            var liveRegal = mainCtrl?.Inventory?.Items?.FirstOrDefault(i => i != null && i.IsValid &&
                                string.Equals(i.Name, "Regal Orb", StringComparison.OrdinalIgnoreCase) && i.StackCount >= reqRegalMin);
                            var postAugMagicWs = mainCtrl?.Inventory?.Items?.FirstOrDefault(i => i != null && i.IsValid &&
                                i.LocationTopLeft == wsTopLeft && WaystoneManager.IsWaystone(i) && i.Rarity == Rarity.Magic && !WaystoneManager.HasLethalModifier(i));
                            if (liveRegal != null && postAugMagicWs != null)
                            {
                                Log.InfoFormat("[MapDeviceTask] Upgrading Magic Waystone '{0}' to Rare with Regal Orb (T6+/Juiced/ModGate)...", postAugMagicWs.FullName ?? postAugMagicWs.Name);
                                mainCtrl.UseItem(liveRegal.LocalId);
                                await Coroutine.Sleep(140);
                                mainCtrl.ApplyCursorTo(postAugMagicWs.LocalId);
                                await Coroutine.Sleep(260);
                                await ClearCursorToMainInventoryAsync();
                            }
                        }

                        if (wantSixModWaystone)
                        {
                            int maxSlams = needsExplicitUpgrade ? Math.Max(2, targetExplicitModsReq) : 2;
                            int reqExaltMin = needsExplicitUpgrade ? 1 : 5;
                            for (int exStep = 0; exStep < maxSlams; exStep++)
                            {
                                var liveExalt = mainCtrl?.Inventory?.Items?.FirstOrDefault(i => i != null && i.IsValid &&
                                    string.Equals(i.Name, "Exalted Orb", StringComparison.OrdinalIgnoreCase) && i.StackCount >= reqExaltMin);
                                var rareWs = mainCtrl?.Inventory?.Items?.FirstOrDefault(i => i != null && i.IsValid &&
                                    i.LocationTopLeft == wsTopLeft && WaystoneManager.IsWaystone(i) &&
                                    i.Rarity == Rarity.Rare && !i.IsCorrupted && !WaystoneManager.HasLethalModifier(i));
                                int curExplicit = WaystoneManager.GetExplicitModCount(rareWs);
                                int targetCap = (needsExplicitUpgrade && blockSixModOrVaal) ? targetExplicitModsReq : 6;
                                if (liveExalt == null || rareWs == null || curExplicit >= targetCap)
                                    break;

                                Log.InfoFormat("[MapDeviceTask] Exalting Rare Waystone '{0}' (T{1}, Mods={2}->{3})...",
                                    rareWs.FullName ?? rareWs.Name, wsTier, curExplicit, targetCap);
                                mainCtrl.UseItem(liveExalt.LocalId);
                                await Coroutine.Sleep(130);
                                mainCtrl.ApplyCursorTo(rareWs.LocalId);
                                await Coroutine.Sleep(240);
                                await ClearCursorToMainInventoryAsync();
                            }
                        }

                        if (wantVaalWaystone)
                        {
                            var liveVaal = mainCtrl?.Inventory?.Items?.FirstOrDefault(i => i != null && i.IsValid &&
                                string.Equals(i.Name, "Vaal Orb", StringComparison.OrdinalIgnoreCase) && i.StackCount > 3);
                            var sixModWs = mainCtrl?.Inventory?.Items?.FirstOrDefault(i => i != null && i.IsValid &&
                                i.LocationTopLeft == wsTopLeft && WaystoneManager.IsWaystone(i) &&
                                i.Rarity == Rarity.Rare && !i.IsCorrupted && !WaystoneManager.HasLethalModifier(i) &&
                                (i.Affixes?.Count() ?? 0) >= 6);
                            if (liveVaal != null && sixModWs != null)
                            {
                                Log.InfoFormat("[MapDeviceTask] Corrupting 6-mod T15 Waystone '{0}' with Vaal Orb for Juiced node...", sixModWs.FullName ?? sixModWs.Name);
                                mainCtrl.UseItem(liveVaal.LocalId);
                                await Coroutine.Sleep(130);
                                mainCtrl.ApplyCursorTo(sixModWs.LocalId);
                                await Coroutine.Sleep(260);
                                await ClearCursorToMainInventoryAsync();
                            }
                        }

                        return true;
                    }
                }
            }

            // Guard against repeatedly opening AtlasMapDeviceUi with an under-modded waystone that Step 2c could not craft up
            if (waystone != null &&
                waystone.IsIdentified &&
                requiredExplicitMods > 0 &&
                WaystoneManager.GetExplicitModCount(waystone) < requiredExplicitMods &&
                !alreadyHasValidSlottedWaystone)
            {
                if (LokiPoe.InGameState.AtlasUi.IsOpened || LokiPoe.InGameState.InventoryUi.IsOpened)
                {
                    await ForbiddenRitesSuite.Bot.UiEscapeGuard.SafeCloseUiAsync(
                        () => LokiPoe.InGameState.AtlasUi.IsOpened || LokiPoe.InGameState.InventoryUi.IsOpened,
                        250, 2, "MapDeviceTask.UnderModdedWaystone");
                }
                _mapDeviceOperationSw.Reset();
                _pannedAtlasThisOpen = false;
                _activeNodeMinExplicitMods = 0;
            _pendingCraftWantRareWaystone = false;
            _pendingCraftMinExplicitMods = 0;
                TownVendorAndStashTask.RequestEndgameSustainPass("UnderModdedWaystoneForExplicitGate");
                return false;
            }

            // 2d. Upgrade Normal OR 1-mod Magic Precursor Tablets in backpack to 2-mod Magic when spare Transmute/Augment (>1 stack) is present (never under open AtlasUi!)
            var craftableTablet = invItems?.FirstOrDefault(t =>
                TabletManager.IsTablet(t) &&
                t.IsIdentified &&
                !t.IsCorrupted &&
                !_craftedTabletIds.Contains(t.LocalId) &&
                (t.Rarity == Rarity.Normal || (t.Rarity == Rarity.Magic && (t.Affixes?.Count() ?? 2) < 2)));
            if (craftableTablet != null && !LokiPoe.InGameState.AtlasUi.IsOpened)
            {
                var tabTransmute = craftableTablet.Rarity == Rarity.Normal
                    ? invItems?.FirstOrDefault(i => i != null && i.IsValid &&
                        string.Equals(i.Name, "Orb of Transmutation", StringComparison.OrdinalIgnoreCase) && i.StackCount > 1)
                    : null;
                var tabAugPre = invItems?.FirstOrDefault(i => i != null && i.IsValid &&
                    string.Equals(i.Name, "Orb of Augmentation", StringComparison.OrdinalIgnoreCase) && i.StackCount > 1);
                if ((craftableTablet.Rarity == Rarity.Normal && tabTransmute != null) ||
                    (craftableTablet.Rarity == Rarity.Magic && tabAugPre != null))
                {
                    _craftedTabletIds.Add(craftableTablet.LocalId);
                    if (await EnsureInventoryUiOpenAsync())
                    {
                        var mainCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
                        Vector2i tabPos = craftableTablet.LocationTopLeft;
                        if (craftableTablet.Rarity == Rarity.Normal && tabTransmute != null)
                        {
                            Log.InfoFormat("[MapDeviceTask] Upgrading Normal Tablet '{0}' to Magic with Orb of Transmutation...", craftableTablet.Name);
                            mainCtrl.UseItem(tabTransmute.LocalId);
                            await Coroutine.Sleep(140);
                            mainCtrl.ApplyCursorTo(craftableTablet.LocalId);
                            await Coroutine.Sleep(280);
                            await ClearCursorToMainInventoryAsync();
                        }

                        var tabAug = mainCtrl?.Inventory?.Items?.FirstOrDefault(i => i != null && i.IsValid &&
                            string.Equals(i.Name, "Orb of Augmentation", StringComparison.OrdinalIgnoreCase) && i.StackCount > 1);
                        var upgradedTab = mainCtrl?.Inventory?.Items?.FirstOrDefault(i => i != null && i.IsValid &&
                            i.LocationTopLeft == tabPos && TabletManager.IsTablet(i) && i.Rarity == Rarity.Magic && (i.Affixes?.Count() ?? 2) < 2);
                        if (tabAug != null && upgradedTab != null)
                        {
                            Log.InfoFormat("[MapDeviceTask] Augmenting 1-mod Magic Tablet '{0}' with Orb of Augmentation...", upgradedTab.FullName ?? upgradedTab.Name);
                            mainCtrl.UseItem(tabAug.LocalId);
                            await Coroutine.Sleep(140);
                            mainCtrl.ApplyCursorTo(upgradedTab.LocalId);
                            await Coroutine.Sleep(240);
                            await ClearCursorToMainInventoryAsync();
                        }
                        return true;
                    }
                }
            }

            // 3. Open Map Device (AtlasUi) if not yet open
            if (!LokiPoe.InGameState.AtlasUi.IsOpened)
            {
                _hildaAllocAttemptedThisOpen = false;
                if (LokiPoe.InGameState.InventoryUi.IsOpened || LokiPoe.InGameState.WorldUi.IsOpened)
                {
                    await ForbiddenRitesSuite.Bot.UiEscapeGuard.SafeCloseUiAsync(
                        () => LokiPoe.InGameState.InventoryUi.IsOpened || LokiPoe.InGameState.WorldUi.IsOpened,
                        200, 1, "MapDeviceTask.PreOpenDevice");
                }

                var mapDevice = LokiPoe.ObjectManager.MapDevice ??
                    LokiPoe.ObjectManager.Objects
                        .Where(o => o != null && o.IsValid && o.IsTargetable &&
                            ((o.Name ?? string.Empty).Contains("Map Device", StringComparison.OrdinalIgnoreCase) ||
                             (o.Metadata ?? string.Empty).Contains("MapDevice", StringComparison.OrdinalIgnoreCase)))
                        .OrderBy(o => o.Distance)
                        .FirstOrDefault();

                if (mapDevice == null)
                {
                    if (string.Equals(area.Id, "G_Endgame_Town", StringComparison.OrdinalIgnoreCase) &&
                        LokiPoe.MyPosition.Distance(ZigguratRefugeMapDevicePos) > 28f)
                    {
                        PlayerMoverManager.Current?.MoveTowards(ZigguratRefugeMapDevicePos);
                        await Coroutine.Sleep(150);
                        return true;
                    }
                    return false;
                }

                if (mapDevice.Distance > 20f)
                {
                    if (!_returnMoveLogSw.IsRunning || _returnMoveLogSw.ElapsedMilliseconds >= 3000)
                    {
                        _returnMoveLogSw.Restart();
                        Log.InfoFormat("[MapDeviceTask] Moving toward Map Device at {0} (dist={1:F0})...",
                            mapDevice.Position, mapDevice.Distance);
                    }
                    PlayerMoverManager.Current?.MoveTowards(mapDevice.Position);
                    await Coroutine.Sleep(150);
                    return true;
                }

                Log.InfoFormat("[MapDeviceTask] Interacting with Map Device '{0}' at {1}...",
                    mapDevice.Name, mapDevice.Position);
                LokiPoe.ProcessHookManager.ClearAllKeyStates();
                await Coroutines.FinishCurrentAction(true);
                await Coroutines.InteractWith(mapDevice, false);

                for (int w = 0; w < 16; w++)
                {
                    await Coroutine.Sleep(250);
                    if (LokiPoe.InGameState.GlobalWarningDialog.IsAtlasResetWarningOpen)
                        LokiPoe.InGameState.GlobalWarningDialog.ConfirmDialog();
                    if (LokiPoe.InGameState.AtlasUi.IsOpened)
                        break;
                }

                if (LokiPoe.InGameState.AtlasUi.IsOpened)
                {
                    _mapDeviceOperationSw.Restart();
                    for (int w = 0; w < 12; w++)
                    {
                        if (LokiPoe.InGameState.AtlasUi.IsMapLoaded)
                            break;
                        await Coroutine.Sleep(200);
                    }
                    if (LokiPoe.InGameState.AtlasUi.IsMapLoaded && !_pannedAtlasThisOpen)
                    {
                        _pannedAtlasThisOpen = true;
                        LokiPoe.InGameState.AtlasUi.MoveToNode(new Vector2i(1, 0), 2000);
                        await Coroutine.Sleep(250);
                        LokiPoe.InGameState.AtlasUi.MoveToNode(LokiPoe.InGameState.AtlasUi.CurrenctAtlasNodeCoordinates, 2500);
                        for (int u = 0; u < 6; u++)
                        {
                            await Coroutine.Sleep(150);
                            if ((LokiPoe.InGameState.AtlasUi.UsableAtlasNodes?.Count ?? 0) > 0)
                                break;
                        }
                    }
                }
                return true;
            }

            // Lazy-load pan once per AtlasUi open if AtlasUi was already open before step 3 ran
            if (LokiPoe.InGameState.AtlasUi.IsMapLoaded &&
                !_pannedAtlasThisOpen &&
                !LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.IsOpened)
            {
                _pannedAtlasThisOpen = true;
                LokiPoe.InGameState.AtlasUi.MoveToNode(new Vector2i(1, 0), 2000);
                await Coroutine.Sleep(250);
                LokiPoe.InGameState.AtlasUi.MoveToNode(LokiPoe.InGameState.AtlasUi.CurrenctAtlasNodeCoordinates, 2500);
                for (int u = 0; u < 6; u++)
                {
                    await Coroutine.Sleep(150);
                    if ((LokiPoe.InGameState.AtlasUi.UsableAtlasNodes?.Count ?? 0) > 0)
                        break;
                }
            }

            if (LokiPoe.InGameState.AtlasUi.IsOpened &&
                !LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.IsOpened &&
                !_hildaAllocAttemptedThisOpen)
            {
                _hildaAllocAttemptedThisOpen = true;
                await TryAllocateMasterPointsAsync();
            }

            if (LokiPoe.InGameState.AtlasUi.IsOpened &&
                !LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.IsOpened)
            {
                if (await TryActivateTowerRelaysAsync())
                    return true;
                if (await TryRevealEndgameContentIconAsync())
                    return true;
            }

            // 4. If AtlasMapDeviceUi is already open, clean stale items, slot Waystone (+ optional Tablet), Traverse(), and enter Portal!
            if (LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.IsOpened)
            {
                string mapDeviceTitle = LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.MapName ?? "Unknown";
                var waystoneSlot = LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.Waystone_InventoryControl;
                bool isNoWaystoneNode = mapDeviceTitle.Contains("Hilda's Campsite", StringComparison.OrdinalIgnoreCase) ||
                    (waystoneSlot == null && (mapDeviceTitle.Contains("Breach", StringComparison.OrdinalIgnoreCase) ||
                                              mapDeviceTitle.Contains("Twisted Domain", StringComparison.OrdinalIgnoreCase)));
                if (waystoneSlot == null && !isNoWaystoneNode)
                {
                    _slotAttemptsOnActiveNode++;
                    if (_slotAttemptsOnActiveNode >= 2 && _activeNodeCoord != Vector2i.Zero)
                    {
                        Log.WarnFormat("[MapDeviceTask] Node '{0}' @ {1} has no Waystone slot (Waystone_InventoryControl is null after {2} attempts); skipping to next node.",
                            mapDeviceTitle,
                            _activeNodeCoord,
                            _slotAttemptsOnActiveNode);
                        MarkNodeFailed(_activeNodeCoord, "WaystoneSlotNull");
                        _activeNodeCoord = Vector2i.Zero;
                        _activeNodeIsTower = false;
                        _activeNodeMinTier = 1;
                        _activeNodeMinExplicitMods = 0;
            _pendingCraftWantRareWaystone = false;
            _pendingCraftMinExplicitMods = 0;
                        _slotAttemptsOnActiveNode = 0;
                        _traverseAttemptsOnActiveNode = 0;
                    }
                    else
                    {
                        Log.Warn("[MapDeviceTask] AtlasMapDeviceUi.Waystone_InventoryControl is null; closing AtlasUi to retry.");
                    }
                    await ForbiddenRitesSuite.Bot.UiEscapeGuard.SafeCloseUiAsync(
                        () => LokiPoe.InGameState.AtlasUi.IsOpened, 250, 2, "MapDeviceTask.NullSlot");
                    return true;
                }

                if (waystoneSlot != null)
                {
                var slottedItems = waystoneSlot.Inventory?.Items?.Where(i => i != null && i.IsValid).ToList()
                    ?? new List<Item>();

                // Clear any invalid / unidentified / under-tiered / under-modded item stuck in Waystone_InventoryControl (MP2 ClearDevice pattern)
                var invalidSlotted = slottedItems.FirstOrDefault(i =>
                    !WaystoneManager.CanUseDirectlyInMapDevice(i) ||
                    WaystoneManager.HasLethalModifier(i) ||
                    (_activeNodeMinTier > 1 && WaystoneManager.GetWaystoneTier(i) < _activeNodeMinTier) ||
                    (_activeNodeMinExplicitMods > 0 && WaystoneManager.GetExplicitModCount(i) < _activeNodeMinExplicitMods));
                if (invalidSlotted != null)
                {
                    await EnsureInventoryUiOpenAsync();
                    Log.WarnFormat("[MapDeviceTask] Removing invalid/unidentified item '{0}' from Map Device slot...", invalidSlotted.Name);
                    var clearRes = waystoneSlot.FastMove(invalidSlotted.LocalId);
                    await Coroutine.Sleep(300);
                    if ((waystoneSlot.Inventory?.Items?.Any(i => i != null && i.LocalId == invalidSlotted.LocalId) ?? false))
                    {
                        waystoneSlot.Pickup(invalidSlotted.LocalId);
                        await Coroutine.Sleep(200);
                        await ClearCursorToMainInventoryAsync();
                    }
                    Log.InfoFormat("[MapDeviceTask] ClearDevice result: {0}.", clearRes);
                    return true;
                }

                bool hasValidSlottedWaystone = slottedItems.Any(i =>
                    WaystoneManager.CanUseDirectlyInMapDevice(i) &&
                    !WaystoneManager.HasLethalModifier(i) &&
                    WaystoneManager.GetWaystoneTier(i) >= _activeNodeMinTier &&
                    WaystoneManager.GetExplicitModCount(i) >= _activeNodeMinExplicitMods);
                if (!hasValidSlottedWaystone)
                {
                    if (!await EnsureInventoryUiOpenAsync())
                        return true;

                    var mainCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
                    var liveItems = mainCtrl?.Inventory?.Items;
                    int effectiveMinTier = Math.Max(minTier, _activeNodeMinTier);
                    int liveT15Count = liveItems?.Count(i =>
                        WaystoneManager.CanUseDirectlyInMapDevice(i) &&
                        !WaystoneManager.HasLethalModifier(i) &&
                        WaystoneManager.GetWaystoneTier(i) >= 15) ?? 0;
                    Item conservedTravelWs = (AtlasProgressionService.IsActiveNodeTravelBossRush && _activeNodeMinTier <= 10 && liveT15Count < 4)
                        ? (WaystoneManager.SelectBestWaystone(liveItems, Math.Max(10, _activeNodeMinTier), 13, allowUnidentified: false, minExplicitMods: _activeNodeMinExplicitMods)
                            ?? WaystoneManager.SelectBestWaystone(liveItems, Math.Max(1, _activeNodeMinTier), 13, allowUnidentified: false, minExplicitMods: _activeNodeMinExplicitMods))
                        : null;
                    bool preferLiveJuicedWs = _activeNodeBiome.HasValue &&
                        (AtlasProgressionService.IsCityBiome(_activeNodeBiome.Value) ||
                         AtlasProgressionService.IsCurrencyRichBiome(_activeNodeBiome.Value));
                    var liveWaystone = conservedTravelWs
                        ?? (waystone != null &&
                            WaystoneManager.GetWaystoneTier(waystone) >= _activeNodeMinTier &&
                            WaystoneManager.GetExplicitModCount(waystone) >= _activeNodeMinExplicitMods
                            ? liveItems?.FirstOrDefault(i => i != null && i.IsValid && i.LocalId == waystone.LocalId && WaystoneManager.CanUseDirectlyInMapDevice(i))
                            : null)
                        ?? WaystoneManager.SelectBestWaystone(liveItems, effectiveMinTier, Math.Max(maxTier, effectiveMinTier), allowUnidentified: false, preferHighModWaystone: preferLiveJuicedWs, minExplicitMods: _activeNodeMinExplicitMods)
                        ?? WaystoneManager.SelectBestWaystone(liveItems, _activeNodeMinTier, 16, allowUnidentified: false, preferHighModWaystone: preferLiveJuicedWs, minExplicitMods: _activeNodeMinExplicitMods);

                    if (liveWaystone == null)
                    {
                        Log.Warn("[MapDeviceTask] Could not find an identified runnable Waystone in InventoryControl_Main while Map Device is open — closing UI and requesting sustain pass.");
                        await ClearCursorToMainInventoryAsync();
                        await ForbiddenRitesSuite.Bot.UiEscapeGuard.SafeCloseUiAsync(
                            () => LokiPoe.InGameState.AtlasUi.IsOpened || LokiPoe.InGameState.InventoryUi.IsOpened,
                            250, 2, "MapDeviceTask.NoIdentifiedWaystoneForSlot");
                        _mapDeviceOperationSw.Reset();
                        _pannedAtlasThisOpen = false;
                        _activeNodeMinExplicitMods = 0;
            _pendingCraftWantRareWaystone = false;
            _pendingCraftMinExplicitMods = 0;
                        TownVendorAndStashTask.RequestEndgameSustainPass("NoIdentifiedWaystoneForSlot");
                        return false;
                    }

                    _slotAttemptsOnActiveNode++;
                    Log.InfoFormat("[MapDeviceTask] Slotting Waystone '{0}' (T{1}, {2}, Id={3}, LocalId={4}) into Waystone_InventoryControl (attempt {5}/3)...",
                        liveWaystone.FullName ?? liveWaystone.Name,
                        WaystoneManager.GetWaystoneTier(liveWaystone),
                        liveWaystone.Rarity,
                        liveWaystone.IsIdentified,
                        liveWaystone.LocalId,
                        _slotAttemptsOnActiveNode);

                    // Primary: MP2 FastMoveFromInventory into Waystone_InventoryControl
                    var fmRes = mainCtrl.FastMove(liveWaystone.LocalId);
                    for (int w = 0; w < 6; w++)
                    {
                        await Coroutine.Sleep(150);
                        if ((waystoneSlot.Inventory?.Items?.Count ?? 0) > 0)
                            break;
                    }

                    // Fallback: Pickup + PlaceCursorInto
                    if ((waystoneSlot.Inventory?.Items?.Count ?? 0) == 0)
                    {
                        Log.InfoFormat("[MapDeviceTask] FastMove returned {0} without slotting; trying Pickup + PlaceCursorInto fallback...", fmRes);
                        var liveRetry = mainCtrl.Inventory?.Items?.FirstOrDefault(i => i != null && i.IsValid && i.LocalId == liveWaystone.LocalId);
                        if (liveRetry != null)
                        {
                            var pickRes = mainCtrl.Pickup(liveRetry.LocalId);
                            await Coroutine.Sleep(220);
                            if (LokiPoe.InGameState.CursorItemOverlay.Item != null)
                            {
                                var placeRes = waystoneSlot.PlaceCursorInto();
                                await Coroutine.Sleep(300);
                                Log.InfoFormat("[MapDeviceTask] Pickup({0}) + PlaceCursorInto -> {1}.", pickRes, placeRes);
                                await ClearCursorToMainInventoryAsync();
                            }
                        }
                    }

                    if ((waystoneSlot.Inventory?.Items?.Count ?? 0) == 0)
                    {
                        if (_slotAttemptsOnActiveNode >= 3)
                        {
                            Log.WarnFormat("[MapDeviceTask] Failed to slot Waystone into node {0} after 3 attempts; marking node failed and trying another node.",
                                _activeNodeCoord);
                            if (_activeNodeCoord != Vector2i.Zero)
                                MarkNodeFailed(_activeNodeCoord, "WaystoneSlotFailed");
                            _slotAttemptsOnActiveNode = 0;
                            await ForbiddenRitesSuite.Bot.UiEscapeGuard.SafeCloseUiAsync(
                                () => LokiPoe.InGameState.AtlasUi.IsOpened, 250, 2, "MapDeviceTask.SlotFailedReset");
                        }
                        return true;
                    }
                }

                var activeSlottedWs = waystoneSlot.Inventory?.Items?.FirstOrDefault(i => i != null && i.IsValid && WaystoneManager.IsWaystone(i));
                if (activeSlottedWs != null)
                {
                    int wsTierSlotted = WaystoneManager.GetWaystoneTier(activeSlottedWs);
                    AtlasProgressionService.LastOpenedWaystoneTier = wsTierSlotted;
                    _activeMapWaystoneTier = wsTierSlotted;
                    _activeMapIsSixMod = activeSlottedWs.Rarity == Rarity.Rare && (activeSlottedWs.Affixes?.Count() ?? 0) >= 6;
                    _activeMapIsVaalCorrupted = activeSlottedWs.IsCorrupted;
                    _activeMapAreaHash = 0;
                    _activeMapStartUtc = default;
                    _activeMapOutcomeRecorded = false;
                }

                // 4b. 4-Slot Precursor Tablet slotting directly into AtlasMapDeviceUi.TabletSlot1..4_InventoryControl on non-Tower map nodes
                bool isTowerNode = _activeNodeIsTower || mapDeviceTitle.Contains("Tower", StringComparison.OrdinalIgnoreCase);
                if (!isTowerNode)
                {
                    try
                    {
                        await Poe2CraftingAndTownLogistics.ManageAndSocketAtlasTabletsAsync(
                            null, requireFullSet: false, activeNodeCoord: _activeNodeCoord);
                    }
                    catch (Exception ex)
                    {
                        Log.DebugFormat("[MapDeviceTask] Tablet slotting note: {0}", ex.Message);
                    }
                }
                }
                else
                {
                    Log.InfoFormat("[MapDeviceTask] Node '{0}' @ {1} requires no Waystone; proceeding directly to Traverse().",
                        mapDeviceTitle, _activeNodeCoord);
                }

                // Guarantee CursorItemOverlay is 100% cleared before calling Traverse()!
                if (LokiPoe.InGameState.CursorItemOverlay.IsOpened || LokiPoe.InGameState.CursorItemOverlay.Item != null)
                {
                    await EnsureInventoryUiOpenAsync();
                    await ClearCursorToMainInventoryAsync();
                }

                // Snapshot existing portal IDs before Traverse() so we never click a despawning old portal
                var preTraversePortalIds = new HashSet<int>(
                    LokiPoe.ObjectManager.GetObjectsByType<Portal>()
                        .Where(p => p != null && p.IsValid && p.Distance <= 180f)
                        .Select(p => p.Id));

                // Activate Map Device via Traverse()!
                _traverseAttemptsOnActiveNode++;
                var openedNode = LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.OpenedNode;
                if (openedNode != null && _activeNodeCoord != Vector2i.Zero && openedNode.Coordinate != _activeNodeCoord)
                {
                    Log.WarnFormat("[MapDeviceTask] OpenedNode mismatch ({0} @ {1} != target {2} @ {3}); aborting Traverse.",
                        openedNode.Area?.Name ?? "?", openedNode.Coordinate, mapDeviceTitle, _activeNodeCoord);
                    return false;
                }
                var travRes = LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.Traverse();
                Log.InfoFormat("[MapDeviceTask] AtlasMapDeviceUi.Traverse() on '{0}' ({1}) -> {2} (attempt {3}/3).",
                    mapDeviceTitle, _activeNodeCoord, travRes, _traverseAttemptsOnActiveNode);

                await Coroutine.Sleep(450);

                if (LokiPoe.InGameState.GlobalWarningDialog.IsAtlasResetWarningOpen)
                {
                    Log.InfoFormat("[MapDeviceTask] Confirming AtlasResetWarning: '{0}'.",
                        LokiPoe.InGameState.GlobalWarningDialog.BodyText);
                    LokiPoe.InGameState.GlobalWarningDialog.ConfirmDialog();
                    await Coroutine.Sleep(450);
                }
                if (LokiPoe.InGameState.GlobalWarningDialog.IsOpened)
                {
                    Log.Info("[MapDeviceTask] Confirming GlobalWarningDialog after Traverse.");
                    LokiPoe.InGameState.GlobalWarningDialog.ConfirmDialog();
                    await Coroutine.Sleep(450);
                }

                if (travRes == LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.TraverseResult.None)
                {
                    bool wasActiveMapCompleted = _activeMapCompleted;
                    _slotAttemptsOnActiveNode = 0;
                    _activeNodeMinTier = 1;
                    _activeNodeMinExplicitMods = 0;
            _pendingCraftWantRareWaystone = false;
            _pendingCraftMinExplicitMods = 0;
                    _mapDeviceOperationSw.Reset();
                    _pannedAtlasThisOpen = false;
                    _hildaAllocAttemptedThisOpen = false;

                    await ForbiddenRitesSuite.Bot.UiEscapeGuard.SafeCloseUiAsync(
                        () => LokiPoe.InGameState.AtlasUi.IsOpened || LokiPoe.InGameState.InventoryUi.IsOpened,
                        250, 2, "MapDeviceTask.PostTraverse");

                    // Wait up to 4.5s for the newly activated Map Portals to spawn around the Map Device
                    // DPB2 0.4.6.15+: Traverse() == None confirms input only; require a NEW portal not in preTraversePortalIds.
                    Portal spawnedPortal = null;
                    for (int w = 0; w < 18; w++)
                    {
                        await Coroutine.Sleep(250);
                        if (!LokiPoe.IsInGame || LokiPoe.CurrentWorldArea?.IsMap == true)
                            return true;

                        spawnedPortal = FindActiveUncompletedMapPortal(
                            requiredMapName: mapDeviceTitle,
                            excludedPortalIds: preTraversePortalIds);
                        if (spawnedPortal != null && IsNewPostTraversePortal(spawnedPortal.Id, preTraversePortalIds))
                            break;
                        spawnedPortal = null;
                    }

                    if (spawnedPortal != null)
                    {
                        _traverseAttemptsOnActiveNode = 0;
                        _activeMapCompleted = false;
                        _mapOpenedAndUnfinished = true;
                    _lastEnteredNodeCoord = _activeNodeCoord;
                        _activeMapAreaName = mapDeviceTitle;
                        ResurrectionTask.NotifyNewMapOpened();
                        return await EnterActiveMapPortalAsync(spawnedPortal);
                    }

                    Log.WarnFormat("[MapDeviceTask] Traverse('{0}') returned None but no matching portals spawned in 4.5s; retrieving Waystone and skipping node {1}.",
                        mapDeviceTitle, _activeNodeCoord);
                    _activeMapCompleted = wasActiveMapCompleted;
                    _mapOpenedAndUnfinished = false;
                    _activeMapAreaName = null;
                    _activeNodeMinTier = 1;
                    _activeNodeMinExplicitMods = 0;
            _pendingCraftWantRareWaystone = false;
            _pendingCraftMinExplicitMods = 0;
                    if (wasActiveMapCompleted)
                    {
                        foreach (int pid in preTraversePortalIds)
                            _unenterablePortalIds.Add(pid);
                    }
                    await EnsureInventoryUiOpenAsync();
                    var unspentWs = waystoneSlot.Inventory?.Items?.FirstOrDefault(i => i != null && i.IsValid);
                    if (unspentWs != null)
                    {
                        waystoneSlot.FastMove(unspentWs.LocalId);
                        await Coroutine.Sleep(250);
                    }
                    if (_activeNodeCoord != Vector2i.Zero)
                        MarkNodeFailed(_activeNodeCoord, "TraverseNoPortals");
                    await ForbiddenRitesSuite.Bot.UiEscapeGuard.SafeCloseUiAsync(
                        () => LokiPoe.InGameState.AtlasUi.IsOpened, 250, 2, "MapDeviceTask.NoSpawnedPortals");
                    return true;
                }

                if (_traverseAttemptsOnActiveNode >= 3)
                {
                    Log.WarnFormat("[MapDeviceTask] Traverse failed ({0}) 3 times on node {1}; retrieving Waystone and trying next node.",
                        travRes, _activeNodeCoord);
                    await EnsureInventoryUiOpenAsync();
                    var stuckWs = waystoneSlot.Inventory?.Items?.FirstOrDefault(i => i != null && i.IsValid);
                    if (stuckWs != null)
                    {
                        waystoneSlot.FastMove(stuckWs.LocalId);
                        await Coroutine.Sleep(250);
                    }
                    if (_activeNodeCoord != Vector2i.Zero)
                        MarkNodeFailed(_activeNodeCoord, $"TraverseFailed({travRes})");
                    _activeNodeMinTier = 1;
                    _activeNodeMinExplicitMods = 0;
            _pendingCraftWantRareWaystone = false;
            _pendingCraftMinExplicitMods = 0;
                    _traverseAttemptsOnActiveNode = 0;
                    await ForbiddenRitesSuite.Bot.UiEscapeGuard.SafeCloseUiAsync(
                        () => LokiPoe.InGameState.AtlasUi.IsOpened, 250, 2, "MapDeviceTask.TraverseFailedReset");
                }
                return true;
            }

            // 4b. Consume any quest Expedition Logbook (e.g., Makoru's Logbook) at a matching AtlasIslandsNodes ("Uncharted Waters") node before picking a map node.
            if (await TryConsumeQuestLogbookOnAtlasAsync())
                return true;

            // 5. Select next playable AtlasNode, pan into FOV via MoveToNode(coord, 3500), and call OpenNodeInventory!
            bool prioritizeTower = HasActivePrecursorTowerQuest();
            int maxWsTier = waystone != null ? WaystoneManager.GetWaystoneTier(waystone) : highestRunnableTier;

            List<AtlasPanel2.AtlasNode> CollectCandidateAtlasNodes()
            {
                var list = new List<AtlasPanel2.AtlasNode>();
                var seen = new HashSet<Vector2i>();
                if (LokiPoe.InGameState.AtlasUi.UsableAtlasNodes != null)
                {
                    foreach (var n in LokiPoe.InGameState.AtlasUi.UsableAtlasNodes)
                    {
                        if (n != null && seen.Add(n.Coordinate))
                            list.Add(n);
                    }
                }
                if (LokiPoe.InGameState.AtlasUi.AtlasNodes != null)
                {
                    foreach (var n in LokiPoe.InGameState.AtlasUi.AtlasNodes)
                    {
                        if (n != null && seen.Add(n.Coordinate))
                            list.Add(n);
                    }
                }
                return list;
            }

            PruneExpiredFailedNodes();
            foreach (var kv in _nodeOpenAttempts)
            {
                if (kv.Value >= 3 && !_failedNodeCoords.Contains(kv.Key))
                {
                    Log.InfoFormat("[MapDeviceTask] Rotating away from Atlas node {0} after {1} uncompleted attempt(s).", kv.Key, kv.Value);
                    _failedNodeCoords.Add(kv.Key);
                    _failedNodeTimestampsUtc[kv.Key] = DateTime.UtcNow;
                }
            }
            var combinedNodes = CollectCandidateAtlasNodes();
            var targetNode = AtlasProgressionService.SelectNextAtlasNode(
                combinedNodes, _failedNodeCoords, prioritizeTower, maxWsTier);

            if (targetNode == null)
            {
                Log.WarnFormat("[MapDeviceTask] No playable AtlasNode found (total={0}, usable={1}). Panning to current Atlas coordinates {2}...",
                    combinedNodes.Count,
                    LokiPoe.InGameState.AtlasUi.UsableAtlasNodes?.Count ?? 0,
                    LokiPoe.InGameState.AtlasUi.CurrenctAtlasNodeCoordinates);
                LokiPoe.InGameState.AtlasUi.MoveToNode(new Vector2i(1, 0), 2000);
                await Coroutine.Sleep(300);
                LokiPoe.InGameState.AtlasUi.MoveToNode(LokiPoe.InGameState.AtlasUi.CurrenctAtlasNodeCoordinates, 2500);
                for (int u = 0; u < 6; u++)
                {
                    await Coroutine.Sleep(150);
                    if ((LokiPoe.InGameState.AtlasUi.UsableAtlasNodes?.Count ?? 0) > 0)
                        break;
                }

                combinedNodes = CollectCandidateAtlasNodes();
                targetNode = AtlasProgressionService.SelectNextAtlasNode(
                    combinedNodes, _failedNodeCoords, prioritizeTower, maxWsTier);

                if (targetNode == null && _failedNodeCoords.Count > 0)
                {
                    // Only clear in-session retries if absolutely no non-failed CanBeUsed node exists anywhere on the settled viewport
                    bool hasAnyCanBeUsed = combinedNodes.Any(n => n != null && !n.IsCompleted && n.CanBeUsed);
                    if (hasAnyCanBeUsed)
                    {
                        Log.InfoFormat("[MapDeviceTask] Resetting {0} skipped Atlas node cooldown(s) because all remaining CanBeUsed nodes are on cooldown...", _failedNodeCoords.Count);
                        _failedNodeCoords.Clear();
                        _failedNodeTimestampsUtc.Clear();
                        _nodeOpenAttempts.Clear();
                        SaveFailedNodeCooldowns();
                        targetNode = AtlasProgressionService.SelectNextAtlasNode(
                            combinedNodes, _failedNodeCoords, prioritizeTower, maxWsTier);
                    }
                }

                if (targetNode == null)
                {
                    await ForbiddenRitesSuite.Bot.UiEscapeGuard.SafeCloseUiAsync(
                        () => LokiPoe.InGameState.AtlasUi.IsOpened || LokiPoe.InGameState.InventoryUi.IsOpened,
                        250, 2, "MapDeviceTask.NoPlayableAtlasNode");
                    _mapDeviceOperationSw.Reset();
                    _pannedAtlasThisOpen = false;
                    TownVendorAndStashTask.RequestEndgameSustainPass("NoPlayableAtlasNode");
                    return false;
                }
            }

            Log.InfoFormat("[MapDeviceTask] Atlas Goal: {0} (prioritizeTower={1}, maxWsTier={2}).",
                AtlasProgressionService.CurrentAtlasGoalSummary, prioritizeTower, maxWsTier);

            // Prioritize Rite of the Nameless / Crux of Nothingness 5-map chain when active and target is non-quest/non-tower
            try
            {
                bool riteActive = AtlasProgressionService.HasActiveEndgameQuest("RitualLeagueBoss") ||
                                  AtlasProgressionService.HasActiveEndgameQuest("EndgameLeagueRitual");
                if (LokiPoe.InGameState.AtlasUi.TryGetRiteOfTheNamelessTree(out var riteTree) &&
                    riteTree != null && riteTree.Count > 0 && riteTree.Count < 5)
                {
                    riteActive = true;
                }

                if (riteActive && targetNode != null && !targetNode.IsTower &&
                    !targetNode.IsCorruptedNexus && targetNode.ExtraAtlasPassiveGranted <= 0 &&
                    !targetNode.IsSelectedForCruxOfNothingness)
                {
                    var cruxCand = combinedNodes
                        .Where(n => n != null && !n.IsCompleted && n.CanBeUsed &&
                                    !_failedNodeCoords.Contains(n.Coordinate) &&
                                    AtlasProgressionService.TryGetIsAccessRequirementMet(n) != false &&
                                    n.MinWaystoneTierRequired <= Math.Max(1, maxWsTier) &&
                                    (n.IsSelectedForCruxOfNothingness || n.CanBeSelectedForCruxOfNothingness))
                        .OrderByDescending(n => n.IsSelectedForCruxOfNothingness ? 1 : 0)
                        .ThenBy(n => n.Coordinate.Distance(LokiPoe.InGameState.AtlasUi.CurrenctAtlasNodeCoordinates))
                        .FirstOrDefault();
                    if (cruxCand != null)
                    {
                        Log.InfoFormat("[MapDeviceTask] Prioritizing Crux of Nothingness Rite node '{0}' @ {1}.",
                            cruxCand.Area?.Name ?? "Unknown", cruxCand.Coordinate);
                        targetNode = cruxCand;
                    }
                }
            }
            catch { }

            Vector2i targetCoord = targetNode.Coordinate;
            _activeNodeCoord = targetCoord;
            _activeNodeIsTower = targetNode.IsTower;
            _activeNodeMinTier = Math.Max(1, (int)targetNode.MinWaystoneTierRequired);
            _activeNodeMinExplicitMods = AtlasProgressionService.GetMinWaystoneExplicitModsRequired(targetNode);
            try { _activeNodeBiome = targetNode.Biome; } catch { _activeNodeBiome = null; }
            _nodeOpenAttempts.TryGetValue(targetCoord, out int openTries);
            _nodeOpenAttempts[targetCoord] = openTries + 1;

            Log.InfoFormat("[MapDeviceTask] Panning Atlas to node '{0}' @ {1} (Biome={2}, Tower={3}, MinTier={4}, MinMods={5}, Unlocked={6}, CanBeUsed={7}, attempt={8})...",
                targetNode.Area?.Name ?? "Unknown", targetCoord, _activeNodeBiome?.ToString() ?? "Unknown", targetNode.IsTower, _activeNodeMinTier, _activeNodeMinExplicitMods, targetNode.IsUnlocked, targetNode.CanBeUsed, openTries + 1);

            bool panOk = LokiPoe.InGameState.AtlasUi.MoveToNode(targetCoord, 3500);
            await Coroutine.Sleep(400);

            var refreshedNode = LokiPoe.InGameState.AtlasUi.UsableAtlasNodes?.FirstOrDefault(n => n != null && n.Coordinate == targetCoord)
                ?? LokiPoe.InGameState.AtlasUi.AtlasNodes?.FirstOrDefault(n => n != null && n.Coordinate == targetCoord)
                ?? targetNode;
            _activeNodeMinTier = Math.Max(1, (int)refreshedNode.MinWaystoneTierRequired);
            _activeNodeMinExplicitMods = Math.Max(_activeNodeMinExplicitMods, AtlasProgressionService.GetMinWaystoneExplicitModsRequired(refreshedNode));

            if (!panOk)
            {
                panOk = LokiPoe.InGameState.AtlasUi.MoveToNode(refreshedNode, 2000);
                await Coroutine.Sleep(250);
                refreshedNode = LokiPoe.InGameState.AtlasUi.UsableAtlasNodes?.FirstOrDefault(n => n != null && n.Coordinate == targetCoord)
                    ?? LokiPoe.InGameState.AtlasUi.AtlasNodes?.FirstOrDefault(n => n != null && n.Coordinate == targetCoord)
                    ?? refreshedNode;
            }

            if (!refreshedNode.CanBeUsed)
            {
                await Coroutine.Sleep(250);
                refreshedNode = LokiPoe.InGameState.AtlasUi.UsableAtlasNodes?.FirstOrDefault(n => n != null && n.Coordinate == targetCoord)
                    ?? LokiPoe.InGameState.AtlasUi.AtlasNodes?.FirstOrDefault(n => n != null && n.Coordinate == targetCoord)
                    ?? refreshedNode;
                if (!refreshedNode.CanBeUsed)
                {
                    Log.WarnFormat("[MapDeviceTask] Refreshed node '{0}' @ {1} has CanBeUsed=false (Unlocked={2}); skipping OpenNodeInventory and putting on cooldown.",
                        refreshedNode.Area?.Name ?? "Unknown", targetCoord, refreshedNode.IsUnlocked);
                    MarkNodeFailed(targetCoord, "CanBeUsed=false");
                    _activeNodeCoord = Vector2i.Zero;
                    _activeNodeIsTower = false;
                    _activeNodeMinTier = 1;
                    _activeNodeMinExplicitMods = 0;
            _pendingCraftWantRareWaystone = false;
            _pendingCraftMinExplicitMods = 0;
                    return true;
                }
            }

            var openRes = LokiPoe.InGameState.AtlasUi.OpenNodeInventory(refreshedNode);
            Log.InfoFormat("[MapDeviceTask] OpenNodeInventory('{0}' @ {1}, panOk={2}) -> {3}.",
                refreshedNode.Area?.Name ?? "Unknown", targetCoord, panOk, openRes);

            if (string.Equals(openRes.ToString(), "LegendUnavailable", StringComparison.OrdinalIgnoreCase))
            {
                Log.WarnFormat("[MapDeviceTask] Node '{0}' @ {1} returned LegendUnavailable; marking failed and rotating without retrying.",
                    refreshedNode.Area?.Name ?? "Unknown", targetCoord);
                MarkNodeFailed(targetCoord, "LegendUnavailable");
                _activeNodeCoord = Vector2i.Zero;
                _activeNodeIsTower = false;
                _activeNodeMinTier = 1;
                _activeNodeMinExplicitMods = 0;
            _pendingCraftWantRareWaystone = false;
            _pendingCraftMinExplicitMods = 0;
                return true;
            }

            for (int w = 0; w < 10; w++)
            {
                await Coroutine.Sleep(200);
                if (LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.IsOpened)
                {
                    bool hasUsableTablets =
                        LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.IsTableSlot1Enabled ||
                        LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.IsTableSlot2Enabled ||
                        LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.IsTableSlot3Enabled ||
                        LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.IsTableSlot4Enabled;
                    AtlasProgressionService.SetActiveAtlasNodeContext(refreshedNode, hasUsableTablets);
                    _activeMapIsIrradiated = refreshedNode.IsIrradiated;
                    _activeMapIsCorrupted = refreshedNode.IsCorrupted;
                    _activeMapHasBoss = false;
                    _activeMapLeagueCount = 0;
                    try
                    {
                        var contents = refreshedNode.Content;
                        if (contents != null)
                        {
                            foreach (var c in contents)
                            {
                                string cText = ((c?.Name ?? string.Empty) + " " + (c?.Id ?? string.Empty) + " " + (c?.Description ?? string.Empty));
                                if (cText.Contains("Boss", StringComparison.OrdinalIgnoreCase))
                                    _activeMapHasBoss = true;
                                if (cText.Contains("Breach", StringComparison.OrdinalIgnoreCase) ||
                                    cText.Contains("Ritual", StringComparison.OrdinalIgnoreCase) ||
                                    cText.Contains("Expedition", StringComparison.OrdinalIgnoreCase) ||
                                    cText.Contains("Delirium", StringComparison.OrdinalIgnoreCase))
                                {
                                    _activeMapLeagueCount++;
                                }
                            }
                        }
                    }
                    catch { }
                    return true;
                }
            }

            if (!LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.IsOpened)
            {
                if (openTries + 1 >= 2)
                {
                    Log.WarnFormat("[MapDeviceTask] Node '{0}' @ {1} did not open AtlasMapDeviceUi ({2}); skipping to next node.",
                        refreshedNode.Area?.Name ?? "Unknown", targetCoord, openRes);
                    MarkNodeFailed(targetCoord, $"OpenFailed({openRes})");
                }
                else
                {
                    // MP2 camera-nudge trick when a node edge is partially occluded by HUD
                    LokiPoe.InGameState.AtlasUi.MoveToNode(new Vector2i(1, 0), 3000);
                    await Coroutine.Sleep(400);
                }
            }

            return true;
        }

        public static int ScoreMasterTileTooltip(string masterName, string tooltipText)
        {
            if (string.IsNullOrWhiteSpace(tooltipText))
                return -1;
            if (tooltipText.Contains("Allocated", StringComparison.OrdinalIgnoreCase) &&
                !tooltipText.Contains("Click to", StringComparison.OrdinalIgnoreCase))
                return -1;
            if (tooltipText.Contains("Locked", StringComparison.OrdinalIgnoreCase) ||
                tooltipText.Contains("Requirements not met", StringComparison.OrdinalIgnoreCase) ||
                (tooltipText.Contains("Defeat", StringComparison.OrdinalIgnoreCase) &&
                 tooltipText.Contains("to unlock", StringComparison.OrdinalIgnoreCase)))
                return -1;

            if (string.Equals(masterName, "Hilda", StringComparison.OrdinalIgnoreCase))
            {
                if (tooltipText.Contains("Mighty Prey", StringComparison.OrdinalIgnoreCase)) return 1000;
                if (tooltipText.Contains("Breeding Season", StringComparison.OrdinalIgnoreCase)) return 900;
                if (tooltipText.Contains("Ancient Inscriptions", StringComparison.OrdinalIgnoreCase)) return 800;
                if (tooltipText.Contains("Patient Battue", StringComparison.OrdinalIgnoreCase)) return 700;
                if (tooltipText.Contains("Claimed Territor", StringComparison.OrdinalIgnoreCase)) return 600;
                if (tooltipText.Contains("Dangerous Game", StringComparison.OrdinalIgnoreCase)) return 500;
                return 100;
            }

            bool inStepDown = AtlasProgressionService.DeathTierStepDownMapsRemaining > 0;
            int score = 100;

            if (string.Equals(masterName, "Jado", StringComparison.OrdinalIgnoreCase))
            {
                if (tooltipText.Contains("Secrets of the Azmeri", StringComparison.OrdinalIgnoreCase)) score += 450;
                if (tooltipText.Contains("Stolen Relics", StringComparison.OrdinalIgnoreCase)) score += 350;
            }
            else if (string.Equals(masterName, "Doryani", StringComparison.OrdinalIgnoreCase))
            {
                if (tooltipText.Contains("Stitch the Flesh", StringComparison.OrdinalIgnoreCase))
                    score += inStepDown ? 650 : 400;
                if (tooltipText.Contains("Dam the River", StringComparison.OrdinalIgnoreCase))
                    score += 380;
                if (tooltipText.Contains("Archaic Corruption", StringComparison.OrdinalIgnoreCase))
                    score += 360;
                if (tooltipText.Contains("Head of the Snake", StringComparison.OrdinalIgnoreCase))
                {
                    if (inStepDown)
                        return 10; // Heavily penalize 0-revive node during death step-down recovery
                    score += 40;
                }
            }

            // Shared Doryani & Jado Master tile keyword scoring
            if (tooltipText.Contains("Waystone", StringComparison.OrdinalIgnoreCase)) score += 350;
            if (tooltipText.Contains("Tablet", StringComparison.OrdinalIgnoreCase)) score += 300;
            if (tooltipText.Contains("Currency", StringComparison.OrdinalIgnoreCase)) score += 250;
            if (tooltipText.Contains("Rarity", StringComparison.OrdinalIgnoreCase) ||
                tooltipText.Contains("Quantity", StringComparison.OrdinalIgnoreCase)) score += 200;
            if (tooltipText.Contains("Boss", StringComparison.OrdinalIgnoreCase)) score += 180;
            if (tooltipText.Contains("Pack Size", StringComparison.OrdinalIgnoreCase) ||
                tooltipText.Contains("Rare", StringComparison.OrdinalIgnoreCase)) score += 150;
            return score;
        }

        private static bool TryGetElementClientRect(DreamPoeBot.Loki.Element el, out float x, out float y, out float w, out float h)
        {
            x = y = w = h = 0f;
            if (el == null) return false;
            try
            {
                var mi = typeof(DreamPoeBot.Loki.Element).GetMethod("GetClientRect", Type.EmptyTypes);
                object rectObj = mi?.Invoke(el, null);
                if (rectObj == null) return false;
                var rt = rectObj.GetType();
                x = Convert.ToSingle(rt.GetProperty("X")?.GetValue(rectObj) ?? 0f);
                y = Convert.ToSingle(rt.GetProperty("Y")?.GetValue(rectObj) ?? 0f);
                w = Convert.ToSingle(rt.GetProperty("Width")?.GetValue(rectObj) ?? 0f);
                h = Convert.ToSingle(rt.GetProperty("Height")?.GetValue(rectObj) ?? 0f);
                return w > 0f && h > 0f;
            }
            catch
            {
                return false;
            }
        }

        private static string CollectElementTexts(DreamPoeBot.Loki.Element root, int maxDepth = 4)
        {
            if (root == null) return string.Empty;
            var parts = new List<string>();
            void Walk(DreamPoeBot.Loki.Element el, int depth)
            {
                if (el == null || depth > maxDepth) return;
                try
                {
                    if (!string.IsNullOrWhiteSpace(el.Text))
                        parts.Add(el.Text.Trim());
                }
                catch { }
                try
                {
                    if (el.Children != null)
                    {
                        foreach (var ch in el.Children)
                            Walk(ch, depth + 1);
                    }
                }
                catch { }
            }
            Walk(root, 0);
            return string.Join(" | ", parts);
        }

        private async Task TryAllocateMasterPointsAsync()
        {
            var budgetSw = Stopwatch.StartNew();
            string[] masterNames = { "Hilda", "Doryani", "Jado" };
            try
            {
                var ingameUi = DreamPoeBot.Loki.Controllers.GameController.Instance?.Game?.IngameState?.IngameUi;
                var worldPanel = ingameUi?.WorldPanel2;
                if (worldPanel == null || !worldPanel.IsVisible)
                    return;

                foreach (string masterName in masterNames)
                {
                    if (budgetSw.ElapsedMilliseconds >= 6500)
                        break;

                    DreamPoeBot.Loki.Element masterRoot = null;
                    foreach (var child in worldPanel.Children)
                    {
                        if (child == null || child.ChildCount < 6)
                            continue;
                        string title = string.Empty;
                        try { title = child.Children.ElementAtOrDefault(1)?.Text ?? string.Empty; } catch { }
                        if (title.Contains(masterName, StringComparison.OrdinalIgnoreCase))
                        {
                            masterRoot = child;
                            break;
                        }
                    }
                    if (masterRoot == null)
                        continue;

                    string ptsText = string.Empty;
                    try { ptsText = masterRoot.Children.ElementAtOrDefault(2)?.Text ?? string.Empty; } catch { }
                    var mPts = System.Text.RegularExpressions.Regex.Match(ptsText, @"Points:\s*(?:<[^>]+>)?\{(\d+)\}", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    if (!mPts.Success || !int.TryParse(mPts.Groups[1].Value, out int unspentPts) || unspentPts <= 0)
                        continue;

                    Log.InfoFormat("[MapDeviceTask] {0} has {1} unspent Master point(s) — inspecting tiles...", masterName, unspentPts);

                    var toggleBtn = masterRoot.Children.ElementAtOrDefault(0);
                    string toggleTt = string.Empty;
                    try { toggleTt = toggleBtn?.Tooltip?.Text ?? string.Empty; } catch { }
                    if (toggleBtn != null && toggleBtn.IsVisible &&
                        toggleTt.Contains("Show", StringComparison.OrdinalIgnoreCase) &&
                        TryGetElementClientRect(toggleBtn, out float tx, out float ty, out float tw, out float th))
                    {
                        int tcx = (int)(tx + tw * 0.5f);
                        int tcy = (int)(ty + th * 0.5f);
                        DreamPoeBot.BotFramework.MouseManager.SetMousePosition(new Vector2i(tcx, tcy), false);
                        await Coroutine.Sleep(80);
                        DreamPoeBot.BotFramework.MouseManager.ClickLMB(tcx, tcy);
                        await Coroutine.Sleep(280);
                    }

                    var grid = masterRoot.Children.ElementAtOrDefault(5);
                    if (grid == null || !grid.IsVisible)
                        continue;

                    DreamPoeBot.Loki.Element bestTile = null;
                    int bestScore = int.MinValue;
                    string bestTooltip = string.Empty;
                    int bestCx = 0, bestCy = 0;

                    foreach (var row in grid.Children)
                    {
                        if (budgetSw.ElapsedMilliseconds >= 6500)
                            break;
                        if (row == null || !row.IsVisible)
                            continue;

                        var seenCenters = new HashSet<string>();
                        foreach (var cell in row.Children)
                        {
                            if (budgetSw.ElapsedMilliseconds >= 6500)
                                break;
                            if (cell == null || !cell.IsVisible)
                                continue;
                            if (!TryGetElementClientRect(cell, out float rx, out float ry, out float rw, out float rh) ||
                                rw < 40f || rh < 40f)
                                continue;
                            int cx = (int)(rx + rw * 0.5f);
                            int cy = (int)(ry + rh * 0.5f);
                            string key = $"{cx / 10},{cy / 10}";
                            if (!seenCenters.Add(key))
                                continue;

                            DreamPoeBot.BotFramework.MouseManager.SetMousePosition(new Vector2i(cx, cy), false);
                            await Coroutine.Sleep(90);

                            string tt = string.Empty;
                            try
                            {
                                tt = CollectElementTexts(cell.Tooltip);
                                if (string.IsNullOrWhiteSpace(tt) && ingameUi?.Tooltip != null && ingameUi.Tooltip.IsVisible)
                                    tt = CollectElementTexts(ingameUi.Tooltip);
                            }
                            catch { }
                            if (!string.IsNullOrWhiteSpace(tt))
                                Log.DebugFormat("[MapDeviceTask] {0} tile ({1},{2}) tooltip: {3}", masterName, cx, cy, tt.Replace("\r", "").Replace("\n", " | "));
                            int sc = ScoreMasterTileTooltip(masterName, tt);
                            if (sc > bestScore)
                            {
                                bestScore = sc;
                                bestTile = cell;
                                bestTooltip = tt;
                                bestCx = cx;
                                bestCy = cy;
                            }
                        }
                    }

                    if (bestTile != null && bestScore > 0)
                    {
                        string firstLine = bestTooltip.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "Tile";
                        Log.InfoFormat("[MapDeviceTask] Allocating {0} tile '{1}' (Score={2}) at ({3}, {4})...",
                            masterName, firstLine, bestScore, bestCx, bestCy);
                        DreamPoeBot.BotFramework.MouseManager.SetMousePosition(new Vector2i(bestCx, bestCy), false);
                        await Coroutine.Sleep(80);
                        DreamPoeBot.BotFramework.MouseManager.ClickLMB(bestCx, bestCy);
                        await Coroutine.Sleep(280);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.DebugFormat("[MapDeviceTask] TryAllocateMasterPointsAsync note: {0}", ex.Message);
            }
        }

        private async Task<bool> TryActivateTowerRelaysAsync()
        {
            try
            {
                if (!LokiPoe.InGameState.AtlasUi.IsOpened || LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.IsOpened)
                    return false;

                var towerNodes = LokiPoe.InGameState.AtlasUi.AtlasTowerNodes;
                if (towerNodes == null || towerNodes.Count == 0)
                    return false;

                var atlasNodes = LokiPoe.InGameState.AtlasUi.AtlasNodes;
                var relayNode = towerNodes.FirstOrDefault(n =>
                    n != null && n.IsValid &&
                    (!_towerRelayAttempts.TryGetValue(n.Coordinate, out int tries) || tries < 1) &&
                    n.CanActivate &&
                    (atlasNodes == null || atlasNodes.Any(a => a != null && a.Coordinate == n.Coordinate && a.IsCompleted)));

                if (relayNode == null)
                    return false;

                _towerRelayAttempts.TryGetValue(relayNode.Coordinate, out int prevTries);
                _towerRelayAttempts[relayNode.Coordinate] = prevTries + 1;

                // 0.4.6.16: AffectedNodes returns null on an incomplete sector read (never treat null as 0).
                int? affectedCount = relayNode.AffectedNodes?.Count;
                Log.InfoFormat("[MapDeviceTask] Activating completed Tower Relay @ {0} (AffectedNodes={1})...",
                    relayNode.Coordinate, affectedCount.HasValue ? affectedCount.Value.ToString() : "unknown");

                if (!relayNode.IsInFOV(0.8f))
                {
                    relayNode.MoveTo(3000);
                    await Coroutine.Sleep(350);
                }

                relayNode.Click();
                await Coroutine.Sleep(450);
                return false;
            }
            catch (Exception ex)
            {
                Log.DebugFormat("[MapDeviceTask] TryActivateTowerRelaysAsync note: {0}", ex.Message);
                return false;
            }
        }

        private async Task<bool> TryRevealEndgameContentIconAsync()
        {
            try
            {
                if (!LokiPoe.InGameState.AtlasUi.IsOpened || LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.IsOpened)
                    return false;

                var icons = LokiPoe.InGameState.AtlasUi.AtlasEndgameContentIcons;
                if (icons == null || icons.Count == 0)
                    return false;

                var invItems = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items?
                    .Where(i => i != null && i.IsValid)
                    .ToList();
                if (invItems == null || invItems.Count == 0)
                    return false;

                bool farmDupes = ForbiddenRitesSettings.Instance.FarmDuplicateBossKeys;
                bool ritualQuest = AtlasProgressionService.HasActiveEndgameQuest("RitualLeagueBoss") ||
                                   AtlasProgressionService.HasActiveEndgameQuest("EndgameLeagueRitual");
                bool breachQuest = AtlasProgressionService.HasActiveEndgameQuest("EndgameLeagueBreach");
                bool deliriumQuest = AtlasProgressionService.HasActiveEndgameQuest("EndgameLeagueDelirium");

                foreach (var icon in icons)
                {
                    if (icon == null || !icon.IsValid)
                        continue;
                    if (_contentIconAttempts.TryGetValue(icon.Coordinate, out int tries) && tries >= 2)
                        continue;

                    string tip = icon.FullTooltip != null ? string.Join(" ", icon.FullTooltip) : string.Empty;
                    if (string.IsNullOrWhiteSpace(tip) || !tip.Contains("Reveal ", StringComparison.OrdinalIgnoreCase))
                        continue;

                    string requiredItemName = null;
                    bool questOrFarmAllowed = false;
                    if (tip.Contains("An Audience with the King", StringComparison.OrdinalIgnoreCase))
                    {
                        requiredItemName = "An Audience with the King";
                        questOrFarmAllowed = ritualQuest || farmDupes;
                    }
                    else if (tip.Contains("Breachstone", StringComparison.OrdinalIgnoreCase))
                    {
                        requiredItemName = "Breachstone";
                        questOrFarmAllowed = breachQuest || farmDupes;
                    }
                    else if (tip.Contains("Simulacrum", StringComparison.OrdinalIgnoreCase))
                    {
                        requiredItemName = "Simulacrum";
                        questOrFarmAllowed = deliriumQuest || farmDupes;
                    }

                    if (requiredItemName == null || !questOrFarmAllowed)
                        continue;

                    bool hasKey = invItems.Any(i => string.Equals(i.Name, requiredItemName, StringComparison.OrdinalIgnoreCase));
                    if (!hasKey)
                        continue;

                    _contentIconAttempts[icon.Coordinate] = tries + 1;
                    Log.InfoFormat("[MapDeviceTask] Clicking AtlasEndgameContentIcon @ {0} to reveal '{1}' using '{2}'...",
                        icon.Coordinate, tip, requiredItemName);

                    if (!icon.IsInFOV(0.8f))
                    {
                        icon.MoveTo(3000);
                        await Coroutine.Sleep(300);
                    }

                    icon.Click();
                    await Coroutine.Sleep(500);
                    return true;
                }
            }
            catch (Exception ex)
            {
                Log.DebugFormat("[MapDeviceTask] TryRevealEndgameContentIconAsync note: {0}", ex.Message);
            }
            return false;
        }

        private readonly Dictionary<Vector2i, int> _islandNodeAttempts = new Dictionary<Vector2i, int>();

        private async Task<bool> TryConsumeQuestLogbookOnAtlasAsync()
        {
            try
            {
                if (!LokiPoe.InGameState.AtlasUi.IsOpened)
                    return false;

                var mainInv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main);
                var questLogbook = mainInv?.Items?.FirstOrDefault(i =>
                    i != null && i.IsValid && i.Rarity == Rarity.Quest &&
                    ((!string.IsNullOrEmpty(i.Metadata) && i.Metadata.IndexOf("ExpeditionLogbookQuest", StringComparison.OrdinalIgnoreCase) >= 0) ||
                     (!string.IsNullOrEmpty(i.Name) && i.Name.IndexOf("Logbook", StringComparison.OrdinalIgnoreCase) >= 0)));

                if (questLogbook == null)
                    return false;

                var islandNodes = LokiPoe.InGameState.AtlasUi.AtlasIslandsNodes;
                if (islandNodes == null || islandNodes.Count == 0)
                    return false;

                string bookName = questLogbook.Name ?? string.Empty;
                int bookLocalId = questLogbook.LocalId;
                var match = islandNodes.FirstOrDefault(n =>
                    n != null && n.IsValid &&
                    (!_islandNodeAttempts.TryGetValue(n.Coordinate, out int tries) || tries < 2) &&
                    n.FullTooltip != null &&
                    n.FullTooltip.Any(line => !string.IsNullOrEmpty(line) &&
                        !string.IsNullOrEmpty(bookName) &&
                        line.IndexOf(bookName, StringComparison.OrdinalIgnoreCase) >= 0));

                if (match == null)
                    return false;

                _islandNodeAttempts.TryGetValue(match.Coordinate, out int prevTries);
                _islandNodeAttempts[match.Coordinate] = prevTries + 1;

                Log.InfoFormat("[MapDeviceTask] Found quest logbook '{0}' in inventory; charting AtlasIslandsNode at {1}...",
                    bookName, match.Coordinate);

                if (!match.IsInFOV(0.8f))
                {
                    match.MoveTo(3500);
                    await Coroutine.Sleep(350);
                }

                match.Click();
                await Coroutine.Sleep(600);

                var refreshedInv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main);
                bool stillPresent = refreshedInv?.Items?.Any(i => i != null && i.IsValid && i.LocalId == bookLocalId) ?? false;
                if (!stillPresent)
                {
                    Log.InfoFormat("[MapDeviceTask] Consumed '{0}' at {1}; island map unlocked!", bookName, match.Coordinate);
                    return true;
                }
            }
            catch (Exception ex)
            {
                Log.DebugFormat("[MapDeviceTask] TryConsumeQuestLogbookOnAtlasAsync note: {0}", ex.Message);
            }
            return false;
        }
    }
}
