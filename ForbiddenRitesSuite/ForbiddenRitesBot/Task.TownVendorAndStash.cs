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
using ForbiddenRitesBot;

namespace ForbiddenRitesSuite.Bot
{
    public sealed partial class TownVendorAndStashTask : ITask
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();
        private int _vendorDialogOpenAttempts;
        private static readonly Regex TownVendorExclusionRegex = new Regex(
            @"\b(Bench|Salvage|Salvaging|Stash|Waypoint|Reforging|Forgemaster|Disenchant|Disenchanting|Well|Altar|Portal|Journal|Map|Makoru|Kanu|Hooded|Varric)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private static readonly Regex TownVendorNameRegex = new Regex(
            @"\b(Renly|Una|Finn|Shambrin|Zarka|Risu|Oswald|Servi|Alva|Rog|Tujen|Dannig|Ange|Hilda|Delwyn|Doryani|Cedrus|Elwynian|Zolin|Zelina|Trader|Faustus|Vendor|Blacksmith|Jeweller|Armourer|Weaponsmith|Shop)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        public static bool IsTownVendorNpcName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            if (Poe2CraftingAndTownLogistics.IsForgemasterOrReforgingBench(name))
                return false;
            if (TownVendorExclusionRegex.IsMatch(name))
                return false;
            return TownVendorNameRegex.IsMatch(name);
        }
        private readonly Stopwatch _runSw = Stopwatch.StartNew();
        private readonly Stopwatch _portalSw = Stopwatch.StartNew();
        private static uint _suppressedFieldPortalAreaHash;
        private static uint _preSubAreaDumpRequestedHash;
        private static uint _preSubAreaDumpCompletedHash;
        public const int PreSubAreaDumpMinUsedCells = 30;
        public const int PreSubAreaDumpMinDumpableCells = 12;
        public static bool IsTownChoresDoneThisVisit { get; private set; }
        private bool _identifiedAtHoodedOneThisVisit;
        private int _hoodedIdAttemptsThisVisit;
        public static bool HasUnidentifiedBackpackItems()
        {
            try
            {
                var items = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items
                    ?? LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items;
                return items != null && items.Any(i => i != null && i.IsValid && !i.IsIdentified);
            }
            catch { return false; }
        }
        private bool _stashedThisVisit;
        private bool _pulledUncutGemsThisVisit;
        private bool _replenishedEndgameSuppliesThisVisit;
        private bool _auditedSimulacrumThisVisit;
        private bool _instilledWaystonesThisVisit;
        private bool _reforgedEndgameThisVisit;
        private bool _didReforgeAnyThisVisit;
        private bool _postReforgeStashCleanupDoneThisVisit;
        private bool _boughtDoryaniWaystonesThisVisit;
        private bool _needEmergencyDoryaniWaystones;
        private int _reforgeBenchOpenAttempts;
        private static bool _protectReforgeIngredientsInStash;
        private int _uncutGemPullCountThisVisit;
        private bool _didStartupSkillSyncPortal;
        private bool _vendoredThisVisit;
        private int _fastMoveItemCounter;
        private int _nextScanPauseAt = Random.Shared.Next(5, 9);

        private async Task HumanFastMoveDelayAsync()
        {
            await Humanizer.SleepRangeAsync(70, 170);
            _fastMoveItemCounter++;
            if (_fastMoveItemCounter >= _nextScanPauseAt)
            {
                _fastMoveItemCounter = 0;
                _nextScanPauseAt = Random.Shared.Next(5, 9);
                await Humanizer.SleepRangeAsync(250, 450);
            }
        }
        private static bool _lastVendorWasUna;
        private static bool _needsVendorVisit;
        public static bool NeedsVendorVisit => _needsVendorVisit;
        private bool _switchedToDumpTabThisVisit;
        private bool _cleanedDumpThisVisit;
        private int _cleanupPassesThisVisit;
        private bool _ranZeroRngCraftThisVisit;
        private bool _stashedDeliriumItemThisVisit;
        private static bool _normalQuadTabsCheckedForTabletsSinceDeposit;
        private static readonly Stopwatch _fallbackSupplyScanCooldownSw = new Stopwatch();
        private static readonly Stopwatch _simulacrumAuditCooldownSw = new Stopwatch();
        private static readonly Stopwatch _dumpCleanupCooldownSw = new Stopwatch();
        private static readonly HashSet<string> _dumpCleanupVendorSignatures = new HashSet<string>(StringComparer.Ordinal);
        private static string GetDumpCleanupSig(Item i) => $"{i.Rarity}|{i.Class}|{i.Name}|{i.ItemLevel}";
        public static bool SkipNextReturnPortal { get; set; }
        private bool _loggedSkipReturnPortal;

        private static bool _pendingEndgameSustainRequest;
        private static string _pendingEndgameSustainReason;
        private static uint _sustainPassAreaHash;
        private static int _sustainPassesInArea;
        public const int MaxExtraSustainPassesPerArea = 2;

        public static bool HasExhaustedSustainPassesForCurrentArea()
        {
            uint h = 0;
            try { if (LokiPoe.IsInGame) h = LokiPoe.LocalData.AreaHash; } catch { }
            return h != 0 && _sustainPassAreaHash == h && _sustainPassesInArea >= MaxExtraSustainPassesPerArea && !_pendingEndgameSustainRequest;
        }

        public static void ResetEndgameSustainPasses()
        {
            _pendingEndgameSustainRequest = false;
            _pendingEndgameSustainReason = null;
            _sustainPassAreaHash = 0;
            _sustainPassesInArea = 0;
            _normalQuadTabsCheckedForTabletsSinceDeposit = false;
        }

        private static readonly Dictionary<string, DateTime> _bossKeyWithdrawCooldownUntilUtc =
            new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

        public static bool RequestEndgameSustainPass(string reason, uint areaHashOverride = 0)
        {
            uint curHash = areaHashOverride;
            if (curHash == 0)
            {
                try { if (LokiPoe.IsInGame) curHash = LokiPoe.LocalData.AreaHash; } catch { }
            }

            if (curHash != 0 && _sustainPassAreaHash != curHash)
            {
                _sustainPassAreaHash = curHash;
                _sustainPassesInArea = 0;
                _pendingEndgameSustainRequest = false;
            }

            if (_pendingEndgameSustainRequest)
                return true;

            if (_sustainPassesInArea >= MaxExtraSustainPassesPerArea)
            {
                Log.DebugFormat("[TownVendorAndStashTask] Suppressing RequestEndgameSustainPass('{0}') — already ran {1}/{2} sustain passes in AreaHash={3}.",
                    reason ?? "Unknown", _sustainPassesInArea, MaxExtraSustainPassesPerArea, curHash);
                return false;
            }

            _sustainPassesInArea++;
            _pendingEndgameSustainRequest = true;
            _pendingEndgameSustainReason = reason ?? "EndgameSustain";
            IsTownChoresDoneThisVisit = false;
            Log.InfoFormat("[TownVendorAndStashTask] Queued Endgame sustain pass #{0}/{1} (reason='{2}', AreaHash={3}).",
                _sustainPassesInArea, MaxExtraSustainPassesPerArea, _pendingEndgameSustainReason, curHash);
            return true;
        }

        public static bool ShouldDumpBackpackBeforeSubArea(
            uint areaHash,
            out int usedCells,
            out int dumpableCells,
            out int dumpableCount)
        {
            usedCells = 0;
            dumpableCells = 0;
            dumpableCount = 0;

            if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead)
                return false;

            if (areaHash == 0 ||
                _preSubAreaDumpCompletedHash == areaHash ||
                _suppressedFieldPortalAreaHash == areaHash)
            {
                return false;
            }

            var area = LokiPoe.CurrentWorldArea;
            if (area?.IsMap != true || AtlasProgressionService.IsEndgameLeagueSubArea(area))
                return false;

            if (!LokiPoe.InGameState.CanOpenTownPortal || LokiPoe.Me.HealthPercent < 85f)
                return false;

            bool ritualActive = false;
            try { ritualActive = LokiPoe.InstanceInfo.Ritual.IsRitualActive; } catch { }
            bool inTimedEncounter =
                AtlasProgressionService.IsTimedDeliriumMirrorSprintActive() ||
                LootAndInteractTask.HasActiveBreachEncounter(areaHash, LokiPoe.MyPosition, out _) ||
                ExpeditionRuneshapeTask.HasActiveRuneshapeEncounter(areaHash, LokiPoe.MyPosition) ||
                ritualActive;
            if (inTimedEncounter)
                return false;

            bool hasNearbyHostiles = LokiPoe.ObjectManager.Objects.Any(o =>
                o is Monster m &&
                m.IsValid &&
                !m.IsDead &&
                m.IsHostile &&
                m.IsTargetable &&
                m.Distance < 70f &&
                !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m));
            if (hasNearbyHostiles)
                return false;

            var fieldItems = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items
                          ?? LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items;
            if (fieldItems == null)
                return false;

            usedCells = fieldItems
                .Where(i => i != null && i.IsValid)
                .Sum(i => Math.Max(1, i.Size.X) * Math.Max(1, i.Size.Y));

            var dumpable = fieldItems
                .Where(i => i != null && i.IsValid && (ShouldVendorItem(i) || ShouldStashItem(i)))
                .ToList();

            dumpableCount = dumpable.Count;
            dumpableCells = dumpable.Sum(i => Math.Max(1, i.Size.X) * Math.Max(1, i.Size.Y));

            return usedCells >= PreSubAreaDumpMinUsedCells &&
                   dumpableCells >= PreSubAreaDumpMinDumpableCells &&
                   dumpableCount >= 1;
        }

        public static void RequestPreSubAreaTownDump(uint areaHash, int usedCells, int dumpableCells, int dumpableCount)
        {
            if (areaHash == 0 || _preSubAreaDumpCompletedHash == areaHash)
                return;

            _preSubAreaDumpRequestedHash = areaHash;
            Log.InfoFormat(
                "[TownVendorAndStashTask] Backpack nearly full before Abyssal Depths ({0}/60 cells used, {1} dumpable cells across {2} items) — requesting Town Portal beside entrance to empty first!",
                usedCells, dumpableCells, dumpableCount);
        }
        private readonly HashSet<int> _failedStashItemIds = new HashSet<int>();
        private readonly HashSet<int> _failedVendorItemIds = new HashSet<int>();
        private readonly HashSet<int> _failedVendorNpcIds = new HashSet<int>();
        private int _lastInteractedVendorNpcId;
        private static readonly Stopwatch _pendingVendorDialogSw = new Stopwatch();
        public const long PendingVendorDialogTimeoutMs = 15000;
        public static int PendingVendorDialogNpcId { get; private set; }
        public static string PendingVendorDialogNpcName { get; private set; } = string.Empty;

        public static void SetPendingVendorDialog(int npcId, string npcName = null)
        {
            PendingVendorDialogNpcId = npcId;
            PendingVendorDialogNpcName = npcName ?? string.Empty;
            if (npcId != 0)
                _pendingVendorDialogSw.Restart();
            else
                _pendingVendorDialogSw.Reset();
        }

        public static void ClearPendingVendorDialog()
        {
            PendingVendorDialogNpcId = 0;
            PendingVendorDialogNpcName = string.Empty;
            _pendingVendorDialogSw.Reset();
        }

        public static bool HasActivePendingVendorDialog(long timeoutMs = PendingVendorDialogTimeoutMs)
        {
            if (PendingVendorDialogNpcId == 0)
                return false;
            if (!_pendingVendorDialogSw.IsRunning || _pendingVendorDialogSw.ElapsedMilliseconds > timeoutMs)
            {
                ClearPendingVendorDialog();
                return false;
            }
            return true;
        }

        public static bool IsPendingVendorDialogForTitle(string npcTitle, long timeoutMs = PendingVendorDialogTimeoutMs)
        {
            if (!HasActivePendingVendorDialog(timeoutMs))
                return false;
            if (string.IsNullOrWhiteSpace(PendingVendorDialogNpcName) || string.IsNullOrWhiteSpace(npcTitle))
                return true;
            return npcTitle.Contains(PendingVendorDialogNpcName, StringComparison.OrdinalIgnoreCase) ||
                   PendingVendorDialogNpcName.Contains(npcTitle, StringComparison.OrdinalIgnoreCase);
        }

        public static bool ShouldSuppressNpcGoodbyeForVendorHandoff(
            string npcTitle,
            bool hasIdentifyTopic,
            bool? needsVendorOverride = null,
            bool? hasUnidentifiedOverride = null,
            long pendingTimeoutMs = PendingVendorDialogTimeoutMs)
        {
            if (IsPendingVendorDialogForTitle(npcTitle, pendingTimeoutMs))
                return true;

            bool needsVendor = needsVendorOverride ?? NeedsVendorVisit;
            bool hasUnid = hasUnidentifiedOverride ?? (hasIdentifyTopic && HasUnidentifiedBackpackItems());
            if (IsTownVendorNpcName(npcTitle) && (needsVendor || (hasIdentifyTopic && hasUnid)))
                return true;

            return false;
        }
        private int _stashOpenFailAttempts;
        private readonly Stopwatch _vendorHubWalkSw = new Stopwatch();
        private int _fallbackStashTabIdx;
        private readonly HashSet<int> _triedFallbackStashTabIndices = new HashSet<int>();
        private static bool _auditedStashAffinities;
        private uint _lastAreaHash;

        public enum TownInteractionContext
        {
            GeneralChores,
            HoodedIdentify,
            TownVendor,
            Stash,
            ReforgingBench,
            ReturnPortal
        }

        public readonly struct BlockingTownUiState
        {
            public bool SkillGemPanelOpen { get; init; }
            public bool WorldOpen { get; init; }
            public bool InstanceManagerOpen { get; init; }
            public bool CheckPointOpen { get; init; }
            public bool AtlasOpen { get; init; }
            public bool AtlasMapDeviceOpen { get; init; }
            public bool AtlasSkillsOpen { get; init; }
            public bool SkillGemcuttingOpen { get; init; }
            public bool SupportGemcuttingOpen { get; init; }
            public bool SpiritGemcuttingOpen { get; init; }
            public bool SkillsOpen { get; init; }
            public bool NpcDialogOpen { get; init; }
            public bool RewardOpen { get; init; }
            public bool StashOpen { get; init; }
            public bool GuildStashOpen { get; init; }
            public bool InventoryOpen { get; init; }
            public bool NpcBuyWindowOpen { get; init; }
            public bool DisenchantOpen { get; init; }
            public bool ReforgingBenchOpen { get; init; }
            public bool MerchantOpen { get; init; }
            public bool CurrencyExchangeOpen { get; init; }
            public bool OtherBlockingOpen { get; init; }
            public string OtherBlockingLabel { get; init; }
        }


        public string Name => "TownVendorAndStashTask";
        public string Description => "Deposits currency/materials into the personal Stash and sells unwanted gear to Renly/vendors in town.";
        public string Author => "Antigravity";
        public string Version => "1.0.0";

        public void Start()
        {
            _identifiedAtHoodedOneThisVisit = false;
            _stashedThisVisit = false;
            _pulledUncutGemsThisVisit = false;
            _replenishedEndgameSuppliesThisVisit = false;
            _auditedSimulacrumThisVisit = false;
            _instilledWaystonesThisVisit = false;
            _reforgedEndgameThisVisit = false;
            _didReforgeAnyThisVisit = false;
            _postReforgeStashCleanupDoneThisVisit = false;
            _boughtDoryaniWaystonesThisVisit = false;
            _needEmergencyDoryaniWaystones = false;
            _reforgeBenchOpenAttempts = 0;
            _protectReforgeIngredientsInStash = false;
            _uncutGemPullCountThisVisit = 0;
            _didStartupSkillSyncPortal = false;
            _vendoredThisVisit = false;
            _switchedToDumpTabThisVisit = false;
            _stashedDeliriumItemThisVisit = false;
            _loggedSkipReturnPortal = false;
            SkipNextReturnPortal = false;
            _preSubAreaDumpRequestedHash = 0;
            _preSubAreaDumpCompletedHash = 0;
            _failedStashItemIds.Clear();
            _failedVendorItemIds.Clear();
            _failedVendorNpcIds.Clear();
            _lastInteractedVendorNpcId = 0;
            ClearPendingVendorDialog();
            _stashOpenFailAttempts = 0;
            _vendorHubWalkSw.Reset();
            _fallbackStashTabIdx = 0;
            _triedFallbackStashTabIndices.Clear();
            _auditedStashAffinities = false;
            IsTownChoresDoneThisVisit = false;
        }

        public void Tick() { }
        public void Stop() { }
        public MessageResult Message(Message message) => MessageResult.Unprocessed;
        public async Task<LogicResult> Logic(Logic logic) => LogicResult.Unprovided;

        public async Task<bool> Run()
        {
            if (!BotManager.IsRunning || !LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return false;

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
                return false;

            if (TradeSellerTask.HasActiveTrade)
                return false;

            // Yield to NpcDialogTask if RewardUi is open, if AtlasUi / AtlasSkillsUi is open, or if NpcDialogUi has any pending quest/reward/buff dialog
            if (LokiPoe.InGameState.RewardUi.IsOpened ||
                LokiPoe.InGameState.AtlasUi.IsOpened ||
                LokiPoe.InGameState.AtlasSkillsUi.IsOpened ||
                NpcDialogTask.HasPendingQuestOrRewardDialog())
                return false;
            if (LokiPoe.InGameState.NpcDialogUi.IsOpened)
            {
                string npcDlgTitle = LokiPoe.InGameState.NpcDialogUi.Title ?? string.Empty;
                bool isVendorOrHoodedDialog =
                    IsTownVendorNpcName(npcDlgTitle) ||
                    (IsPendingVendorDialogForTitle(npcDlgTitle) && !_vendoredThisVisit) ||
                    (!_identifiedAtHoodedOneThisVisit && npcDlgTitle.Contains("Hooded", StringComparison.OrdinalIgnoreCase));
                if (LokiPoe.InGameState.NpcDialogUi.DialogDepth != 1 || !isVendorOrHoodedDialog)
                    return false;
            }

            uint currentHash = LokiPoe.LocalData.AreaHash;

            if (!ForbiddenRitesSettings.Instance.AutoStashAndVendorInTown)
                return false;

            bool isTown = LokiPoe.CurrentWorldArea?.IsTown == true || LokiPoe.CurrentWorldArea?.IsHideoutArea == true;
            bool allTownChoresComplete = _identifiedAtHoodedOneThisVisit && _stashedThisVisit && _reforgedEndgameThisVisit && _vendoredThisVisit;
            if (isTown)
            {
                bool allowWorldUiYield = false;
                if (LokiPoe.InGameState.WorldUi.IsOpened && !LokiPoe.InGameState.InstanceManagerUi.IsOpened)
                {
                    if (allTownChoresComplete)
                    {
                        allowWorldUiYield = true;
                    }
                    else
                    {
                        var townInvItems = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items;
                        bool hasPendingInventoryChores = townInvItems != null && townInvItems.Any(i => i != null &&
                            (!_failedVendorItemIds.Contains(i.LocalId) && ShouldVendorItem(i) ||
                             !_failedStashItemIds.Contains(i.LocalId) && ShouldStashItem(i)));
                        allowWorldUiYield = !hasPendingInventoryChores;
                    }
                }

                bool allowVendorOrHoodedDialog = !_identifiedAtHoodedOneThisVisit || !_vendoredThisVisit;
                bool allowMarketUis = ForbiddenRitesSettings.Instance.EnableMarketAndMerchantAutomation;
                var townUiState = CaptureBlockingTownUiState();
                var blockingTownUis = GetBlockingUiNamesForContext(
                    townUiState,
                    TownInteractionContext.GeneralChores,
                    allowWorldUiYield: allowWorldUiYield,
                    allowVendorOrHoodedNpcDialog: allowVendorOrHoodedDialog,
                    allowMarketUis: allowMarketUis,
                    allowStashInGeneral: !_stashedThisVisit,
                    allowVendorInGeneral: !_vendoredThisVisit,
                    allowReforgeInGeneral: !_reforgedEndgameThisVisit);

                if (blockingTownUis.Count > 0)
                {
                    await CloseBlockingTownUisAsync(
                        TownInteractionContext.GeneralChores,
                        "TownVendorAndStashTask.BlockingTownUi",
                        allowWorldUiYield: allowWorldUiYield,
                        allowVendorOrHoodedNpcDialog: allowVendorOrHoodedDialog,
                        allowMarketUis: allowMarketUis,
                        allowStashInGeneral: !_stashedThisVisit,
                        allowVendorInGeneral: !_vendoredThisVisit,
                        allowReforgeInGeneral: !_reforgedEndgameThisVisit);
                    return true;
                }

                if (!allTownChoresComplete && LokiPoe.InGameState.WorldUi.IsOpened && !LokiPoe.InGameState.InstanceManagerUi.IsOpened && allowWorldUiYield)
                {
                    // Inventory is already clean; yield so TownQuestTask can use its open WorldUi (Makoru Charter Map / Desert Map / Waypoint)!
                    return false;
                }
            }
            if (!isTown)
            {
                if (_lastAreaHash != currentHash)
                {
                    _lastAreaHash = currentHash;
                    _failedStashItemIds.Clear();
                    _failedVendorItemIds.Clear();
                    _failedVendorNpcIds.Clear();
                    ResetEndgameSustainPasses();
                }
                _identifiedAtHoodedOneThisVisit = false;
                _hoodedIdAttemptsThisVisit = 0;
                _stashedThisVisit = false;
                _cleanedDumpThisVisit = false;
                _pulledUncutGemsThisVisit = false;
                _replenishedEndgameSuppliesThisVisit = false;
                _auditedSimulacrumThisVisit = false;
                _reforgedEndgameThisVisit = false;
                _didReforgeAnyThisVisit = false;
                _postReforgeStashCleanupDoneThisVisit = false;
                _boughtDoryaniWaystonesThisVisit = false;
                _reforgeBenchOpenAttempts = 0;
                _protectReforgeIngredientsInStash = false;
                _vendoredThisVisit = false;
                _switchedToDumpTabThisVisit = false;
                _fallbackStashTabIdx = 0;
                _triedFallbackStashTabIndices.Clear();
                _ranZeroRngCraftThisVisit = false;
                _loggedSkipReturnPortal = false;
                SkipNextReturnPortal = false;
                ClearPendingVendorDialog();
                _stashOpenFailAttempts = 0;
                IsTownChoresDoneThisVisit = false;

                // In the field: check if backpack is full of junk / valuable currencies that warrant a town trip
                var fieldItems = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items;
                if (fieldItems != null)
                {
                    int junkCount = fieldItems.Count(i => i != null && ShouldVendorItem(i));
                    int stashCount = fieldItems.Count(i => i != null && ShouldStashItem(i));
                    int usedCells = Poe2LootTriageEngine.ComputeBackpackUsedCells(fieldItems);
                    // Decision 3: Zero mid-zone junk portals â€” only portal mid-zone when inventory reaches >= 50/60 cells
                    bool inventoryTight = usedCells >= 50;
                    bool needsStartupSkillSync = false;
                    if (!_didStartupSkillSyncPortal)
                    {
                        bool hasUncutInInv = fieldItems.Any(i => i != null && i.IsValid &&
                            (i.Name ?? string.Empty).Contains("Uncut", StringComparison.OrdinalIgnoreCase));
                        EngraveUncutGemTask.HasMissingUnlockedCoreSkills(out bool needAct, out bool needSpir);
                        bool hasOffBuildBound = false;
                        try
                        {
                            var skills = LokiPoe.InGameState.SkillBarHud.Skills;
                            if (skills != null)
                            {
                                foreach (var s in skills)
                                {
                                    try
                                    {
                                        if (s != null && s.CanUse() &&
                                            ((s.Name ?? string.Empty).Contains("Entangle", StringComparison.OrdinalIgnoreCase) ||
                                             (s.Name ?? string.Empty).Contains("Flame Wall", StringComparison.OrdinalIgnoreCase) ||
                                             (s.Name ?? string.Empty).Contains("Spark", StringComparison.OrdinalIgnoreCase) ||
                                             (s.Name ?? string.Empty).Contains("Fireball", StringComparison.OrdinalIgnoreCase)))
                                        {
                                            hasOffBuildBound = true;
                                            break;
                                        }
                                    }
                                    catch (InvalidDataException) { continue; }
                                }
                            }
                        }
                        catch (InvalidDataException) { }
                        needsStartupSkillSync = hasOffBuildBound || ((needAct || needSpir) && hasUncutInInv);
                    }

                    // Portal to town when inventory is tight OR once per session if skills/gems need sorting in town, safely out of combat.
                    // Never open a field Town Portal during active timed Delirium Mirror, Breach, Runeshape, or Ritual encounters,
                    // or in G3_1 while G3_town (Ziggurat Encampment) is not yet unlocked (it warps back to start of G3_1).
                    bool ritualActive = false;
                    try { ritualActive = LokiPoe.InstanceInfo.Ritual.IsRitualActive; } catch { }
                    bool inTimedEncounter =
                        AtlasProgressionService.IsTimedDeliriumMirrorSprintActive() ||
                        LootAndInteractTask.HasActiveBreachEncounter(currentHash, LokiPoe.MyPosition, out _) ||
                        ExpeditionRuneshapeTask.HasActiveRuneshapeEncounter(currentHash, LokiPoe.MyPosition) ||
                        ritualActive;
                    bool isEndgameSubArea = AtlasProgressionService.IsEndgameLeagueSubArea(LokiPoe.CurrentWorldArea);
                    bool preSubAreaDumpRequested =
                        _preSubAreaDumpRequestedHash == currentHash &&
                        _preSubAreaDumpCompletedHash != currentHash &&
                        !isEndgameSubArea;
                    bool isPreTownG3_1 = string.Equals(LokiPoe.CurrentWorldArea?.Id, "G3_1", StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(Poe2CampaignSpeedrunRouter.GetCurrentSpeedrunTarget()?.AreaId, "G3_town", StringComparison.OrdinalIgnoreCase);
                    bool isLowPortalMap = false;
                    if (LokiPoe.CurrentWorldArea?.IsMap == true)
                    {
                        try
                        {
                            var mapMods = LokiPoe.LocalData.MapMods;
                            if (mapMods != null &&
                                mapMods.TryGetValue(StatTypeGGG.MapContainsPosPortals, out int portalDelta) &&
                                (6 + portalDelta) <= 3)
                            {
                                isLowPortalMap = true;
                            }
                        }
                        catch { }
                    }
                    if ((inventoryTight || preSubAreaDumpRequested) &&
                        !isLowPortalMap &&
                        !inTimedEncounter &&
                        !isEndgameSubArea &&
                        !isPreTownG3_1 &&
                        _suppressedFieldPortalAreaHash != currentHash &&
                        LokiPoe.InGameState.CanOpenTownPortal &&
                        LokiPoe.Me.HealthPercent >= 85f &&
                        !LokiPoe.ObjectManager.Objects.Any(o => o is Monster m && m.IsValid && !m.IsDead && m.IsHostile && m.IsTargetable && m.Distance < 70f && !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m)))
                    {
                        if (preSubAreaDumpRequested || _portalSw.ElapsedMilliseconds > 60000) // throttle to at most once per 60s
                        {
                            _portalSw.Restart();
                            if (preSubAreaDumpRequested)
                            {
                                _preSubAreaDumpCompletedHash = currentHash;
                                _preSubAreaDumpRequestedHash = 0;
                            }
                            string portalReason = preSubAreaDumpRequested
                                ? "Backpack nearly full before Abyssal Depths"
                                : (needsStartupSkillSync && !inventoryTight ? "Sorting skills/gems in Town" : "Backpack full");
                            Log.InfoFormat("[TownVendorAndStashTask] {0} ({1} junk, {2} stash, {3} total). Creating Town Portal to Town!",
                                portalReason, junkCount, stashCount, fieldItems.Count);
                            LokiPoe.InGameState.OpenPortal();

                            // Wait up to 3 seconds for the portal entity to materialize and become targetable
                            NetworkObject portal = null;
                            for (int i = 0; i < 15; i++)
                            {
                                await Coroutine.Sleep(200);
                                portal = LokiPoe.ObjectManager.Portals.FirstOrDefault(p => p != null && p.IsValid && p.Distance < 45f && p.IsTargetable) ??
                                         LokiPoe.ObjectManager.TownPortal(LokiPoe.Me.Name) ??
                                         LokiPoe.ObjectManager.Objects.FirstOrDefault(o => o != null && o.IsValid && o.IsTargetable && o.Distance < 45f &&
                                             (o.Name.Contains("Portal", StringComparison.OrdinalIgnoreCase) ||
                                              (o.Metadata != null && o.Metadata.Contains("TownPortal", StringComparison.OrdinalIgnoreCase))));
                                if (portal != null)
                                    break;
                            }

                            if (portal != null)
                            {
                                if (needsStartupSkillSync)
                                    _didStartupSkillSyncPortal = true;
                                Log.InfoFormat("[TownVendorAndStashTask] Town portal materialized at dist={0:F1}. Approaching and taking portal...", portal.Distance);

                                for (int step = 0; step < 20 && LokiPoe.IsInGame && LokiPoe.Me != null && !LokiPoe.Me.IsDead && LokiPoe.ProcessHookManager.IsEnabled && portal.IsValid && portal.Distance > 14f; step++)
                                {
                                    if (LokiPoe.StateManager.IsEscapeStateActive)
                                    {
                                        await UiEscapeGuard.DismissEscapeMenuAsync(250, "TownVendorAndStashTask.PortalLoop");
                                        if (LokiPoe.StateManager.IsEscapeStateActive)
                                            break;
                                    }
                                    PlayerMoverManager.Current?.MoveTowards(portal.Position);
                                    await Coroutine.Sleep(80);
                                }

                                var prePortalPos = LokiPoe.Me.Position;
                                for (int click = 0; click < 3; click++)
                                {
                                    if (!LokiPoe.IsInGame || LokiPoe.LocalData.AreaHash != currentHash)
                                    {
                                        Log.Info("[TownVendorAndStashTask] Successfully traveled through Town Portal!");
                                        return true;
                                    }

                                    if (LokiPoe.Me.Position.Distance(prePortalPos) > 80f)
                                    {
                                        Log.Warn("[TownVendorAndStashTask] Town Portal warped within same zone instead of Town (e.g., Act 2 intro); suppressing field portal for this area instance.");
                                        _suppressedFieldPortalAreaHash = currentHash;
                                        break;
                                    }

                                    if (portal == null || !portal.IsValid || !portal.IsTargetable)
                                    {
                                        portal = LokiPoe.ObjectManager.GetObjectsByType<Portal>()
                                            .Where(p => p != null && p.IsValid && p.IsTargetable && p.Distance <= 60f)
                                            .OrderBy(p => p.Distance)
                                            .FirstOrDefault();
                                        if (portal == null)
                                            break;
                                    }

                                    Log.InfoFormat("[TownVendorAndStashTask] Entering Town Portal '{0}' (attempt {1}/3).", portal.Name, click + 1);
                                    try
                                    {
                                        await Coroutines.InteractWith(portal, false);
                                    }
                                    catch (Exception ex) when (ex is System.IO.InvalidDataException || ex is ArgumentOutOfRangeException)
                                    {
                                        // Portal entity despawned or zone terrain grid changed mid-click as zone transition began
                                        await Coroutine.Sleep(500);
                                        if (!LokiPoe.IsInGame || LokiPoe.LocalData.AreaHash != currentHash)
                                        {
                                            Log.Info("[TownVendorAndStashTask] Successfully traveled through Town Portal!");
                                            return true;
                                        }
                                        portal = null;
                                        continue;
                                    }

                                    await Coroutine.Sleep(1200);

                                    if (!LokiPoe.IsInGame || LokiPoe.LocalData.AreaHash != currentHash)
                                    {
                                        Log.Info("[TownVendorAndStashTask] Successfully traveled through Town Portal!");
                                        return true;
                                    }
                                }
                            }
                            else
                            {
                                Log.Warn("[TownVendorAndStashTask] OpenPortal was called, but no targetable Town Portal appeared within 3.0s.");
                            }
                        }
                    }
                }
                return false;
            }

            currentHash = LokiPoe.LocalData.AreaHash;
            if (currentHash != _lastAreaHash)
            {
                _lastAreaHash = currentHash;
                _identifiedAtHoodedOneThisVisit = false;
                _hoodedIdAttemptsThisVisit = 0;
                _stashedThisVisit = false;
                _cleanedDumpThisVisit = false;
                _pulledUncutGemsThisVisit = false;
                _replenishedEndgameSuppliesThisVisit = false;
                _auditedSimulacrumThisVisit = false;
                _reforgedEndgameThisVisit = false;
                _didReforgeAnyThisVisit = false;
                _postReforgeStashCleanupDoneThisVisit = false;
                _boughtDoryaniWaystonesThisVisit = false;
                _reforgeBenchOpenAttempts = 0;
                _protectReforgeIngredientsInStash = false;
                _vendoredThisVisit = false;
                _failedStashItemIds.Clear();
                _failedVendorItemIds.Clear();
                _failedVendorNpcIds.Clear();
                _lastInteractedVendorNpcId = 0;
                ClearPendingVendorDialog();
                _stashOpenFailAttempts = 0;
                _vendorHubWalkSw.Reset();
                if (_sustainPassAreaHash != currentHash)
                {
                    _sustainPassAreaHash = currentHash;
                    _sustainPassesInArea = 0;
                    _pendingEndgameSustainRequest = false;
                }
            }

            if (_pendingEndgameSustainRequest)
            {
                string sustainReason = _pendingEndgameSustainReason ?? "EndgameSustain";
                _pendingEndgameSustainRequest = false;
                _identifiedAtHoodedOneThisVisit = false;
                _hoodedIdAttemptsThisVisit = 0;
                _stashedThisVisit = false;
                _cleanedDumpThisVisit = false;
                _replenishedEndgameSuppliesThisVisit = false;
                _auditedSimulacrumThisVisit = false;
                _reforgedEndgameThisVisit = false;
                _didReforgeAnyThisVisit = false;
                _postReforgeStashCleanupDoneThisVisit = false;
                _boughtDoryaniWaystonesThisVisit = false;
                _reforgeBenchOpenAttempts = 0;
                _protectReforgeIngredientsInStash = false;
                _vendoredThisVisit = false;
                _switchedToDumpTabThisVisit = false;
                _fallbackStashTabIdx = 0;
                _triedFallbackStashTabIndices.Clear();
                _ranZeroRngCraftThisVisit = false;
                IsTownChoresDoneThisVisit = false;
                Log.InfoFormat("[TownVendorAndStashTask] Executing Endgame sustain pass #{0}/{1} (reason='{2}')...",
                    _sustainPassesInArea, MaxExtraSustainPassesPerArea, sustainReason);
            }
            _needsVendorVisit = !_vendoredThisVisit;

            // 0. SELLER HIDEOUT INSTANT BUYOUT PICKUP:
            // If we traveled to another player's Hideout via "Travel to Hideout" (Instant Buyout / securable),
            // verify and purchase the violet-highlighted item in NPCBuyWindowUi.HighlightedItems and call LeaveHideout()!
            if (ForbiddenRitesSettings.Instance.EnableMarketAndMerchantAutomation &&
                LokiPoe.InGameState.IsLeaveHideoutButtonShowing)
            {
                if (await Poe2MarketAndMerchantEngine.HandleSellerHideoutInstantBuyoutAsync(ForbiddenRitesSettings.Instance))
                    return true;
                return false;
            }

            // 0a. MARKET BRIDGE PENDING BUY QUEUE:
            // If the standalone ForbiddenRitesMarketApp queued an Instant Buyout order,
            // dispatch its hideout_token while safely in Town/Hideout between maps!
            if (ForbiddenRitesSettings.Instance.EnableMarketAndMerchantAutomation &&
                !LokiPoe.InGameState.IsLeaveHideoutButtonShowing)
            {
                if (await MarketBridgeService.ProcessNextPendingBuyOrderAsync(ForbiddenRitesSettings.Instance))
                    return true;
            }

            bool inEndgameHubActive = LokiPoe.CurrentWorldArea?.IsHideoutArea == true ||
                string.Equals(LokiPoe.CurrentWorldArea?.Id, "G_Endgame_Town", StringComparison.OrdinalIgnoreCase);

            // 0b. FREE TOWN IDENTIFICATION FIRST (before Ange, Pre-Ange Crafting, and Vendoring!):
            // Use The Hooded One (or Doryani in Endgame Refuge/Hideout) for Witch gear, Gold-gated cross-build Rares, Waystones, and Tablets.
            if (!_identifiedAtHoodedOneThisVisit)
            {
                var mainItems = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items
                    ?? LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items;
                int idPlayerLvl = LokiPoe.Me?.Level ?? 1;
                uint idPlayerGold = LokiPoe.InstanceInfo.PlayerGolds;
                bool hasUnidCandidate = mainItems != null && mainItems.Any(i =>
                    i != null && i.IsValid && !i.IsIdentified && !i.IsCorrupted && !i.IsMirrored &&
                    (AutoIdentifyAndEquipTask.IsWitchIdentifyCandidate(i) ||
                     Poe2LootTriageEngine.IsCrossBuildIdentifyCandidate(i, idPlayerLvl, idPlayerGold) ||
                     WaystoneManager.IsWaystone(i) ||
                     TabletManager.IsTablet(i)));
                if (!hasUnidCandidate)
                {
                    _identifiedAtHoodedOneThisVisit = true;
                }
                else
                {
                    var hooded = LokiPoe.ObjectManager.Objects
                        .FirstOrDefault(o => o != null && o.IsValid && o.IsTargetable &&
                                             ((o.Name ?? string.Empty).Contains("Hooded One", StringComparison.OrdinalIgnoreCase) ||
                                              (o.Metadata ?? string.Empty).Contains("Hooded", StringComparison.OrdinalIgnoreCase) ||
                                              (inEndgameHubActive && o is Npc && (o.Name ?? string.Empty).Contains("Doryani", StringComparison.OrdinalIgnoreCase))));
                    if (hooded == null)
                    {
                        _identifiedAtHoodedOneThisVisit = true;
                    }
                    else if (LokiPoe.InGameState.NpcDialogUi.IsOpened &&
                             ((LokiPoe.InGameState.NpcDialogUi.Title ?? string.Empty).Contains("Hooded", StringComparison.OrdinalIgnoreCase) ||
                              (inEndgameHubActive && (LokiPoe.InGameState.NpcDialogUi.Title ?? string.Empty).Contains("Doryani", StringComparison.OrdinalIgnoreCase))))
                    {
                        var idTopic = LokiPoe.InGameState.NpcDialogUi.DialogEntries?
                            .FirstOrDefault(t => t != null && !string.IsNullOrEmpty(t.Text) &&
                                                 t.Text.Contains("Identify", StringComparison.OrdinalIgnoreCase));
                        if (idTopic != null)
                        {
                            Log.InfoFormat("[TownVendorAndStashTask] Using free town identification at '{0}' ('{1}')...", hooded.Name, idTopic.Text);
                            LokiPoe.InGameState.NpcDialogUi.Converse(idTopic.Text, true);
                            await Coroutine.Sleep(350);
                        }
                        _identifiedAtHoodedOneThisVisit = true;

                        // After free ID, close dialog so Ange & Self-Upgrade Equip evaluate ALL freshly identified items before vendoring!
                        var postIdItems = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items
                            ?? LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items;
                        bool hasSelfUpgradeOrAngeAfterId = postIdItems != null && postIdItems.Any(i =>
                            i != null && i.IsValid && i.IsIdentified &&
                            (IsPendingWitchGearUpgrade(i) ||
                             (ForbiddenRitesSettings.Instance.EnableMarketAndMerchantAutomation &&
                              Poe2MarketAndMerchantEngine.IsMerchantSellableItem(i, ForbiddenRitesSettings.Instance))));
                        bool isDoryaniVendor = inEndgameHubActive &&
                            (LokiPoe.InGameState.NpcDialogUi.Title ?? hooded.Name ?? string.Empty).Contains("Doryani", StringComparison.OrdinalIgnoreCase);
                        bool hasSellableAfterId = postIdItems != null &&
                            postIdItems.Any(i => i != null && !_failedVendorItemIds.Contains(i.LocalId) && ShouldVendorItem(i));

                        if (!hasSelfUpgradeOrAngeAfterId && isDoryaniVendor && !_vendoredThisVisit && hasSellableAfterId && LokiPoe.InGameState.NpcDialogUi.IsOpened)
                        {
                            _lastInteractedVendorNpcId = hooded.Id;
                            SetPendingVendorDialog(hooded.Id, hooded.Name);
                            _vendorDialogOpenAttempts = 0;
                            Log.Info("[TownVendorAndStashTask] Chaining Doryani 'Identify Items' -> Buy/Sell shop in a single stop...");
                        }
                        else
                        {
                            ClearPendingVendorDialog();
                            await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.NpcDialogUi.IsOpened, 200, 1, "TownVendorAndStashTask.HoodedOneId");
                            return true;
                        }
                    }
                    else
                    {
                        if (await CloseBlockingTownUisAsync(TownInteractionContext.HoodedIdentify, "TownVendorAndStashTask.HoodedPreInteract", allowVendorOrHoodedNpcDialog: false))
                        {
                            return true;
                        }
                        if (LokiPoe.MyPosition.Distance(hooded.Position) > 16f)
                        {
                            PlayerMoverManager.Current?.MoveTowards(hooded.Position);
                            await Coroutine.Sleep(50);
                            return true;
                        }
                        if (++_hoodedIdAttemptsThisVisit > 3)
                        {
                            Log.WarnFormat("[TownVendorAndStashTask] Skipping free item identification after {0} attempts to prevent loop.", _hoodedIdAttemptsThisVisit - 1);
                            ClearPendingVendorDialog();
                            _identifiedAtHoodedOneThisVisit = true;
                            return false;
                        }
                        SetPendingVendorDialog(hooded.Id, hooded.Name);
                        Log.InfoFormat("[TownVendorAndStashTask] Interacting with '{0}' for free item identification...", hooded.Name);
                        await Coroutines.InteractWith(hooded, false);
                        await Coroutine.Sleep(500);
                        if (!LokiPoe.InGameState.NpcDialogUi.IsOpened)
                        {
                            ClearPendingVendorDialog();
                            await CloseBlockingTownUisAsync(TownInteractionContext.HoodedIdentify, "TownVendorAndStashTask.HoodedPostInteractFail", allowVendorOrHoodedNpcDialog: false);
                        }
                        return true;
                    }
                }
            }

            // 0c. ANGE MERCHANT UI ("Instant Buyout" Selling, Pre-Ange Value Boost & Periodic Earnings/Repricing):
            // Runs AFTER Doryani free ID so freshly identified cross-build & Witch items are evaluated and boosted before stashing/vendoring!
            if (ForbiddenRitesSettings.Instance.EnableMarketAndMerchantAutomation && !_stashedThisVisit)
            {
                if (await Poe2AutoCraftingEngine.TryBoostSellableBackpackItemsBeforeAngeAsync(ForbiddenRitesSettings.Instance))
                    return true;
                if (await Poe2MarketAndMerchantEngine.ProcessAngeMerchantUiAsync(ForbiddenRitesSettings.Instance))
                    return true;
            }

            // 0d. FAUSTUS CURRENCY EXCHANGE ARBITRAGE (Maker-side limit orders):
            // Execute any queued CurrencyArbitrageOrders when safely in personal Hideout/Town.
            if (ForbiddenRitesSettings.Instance.EnableMarketAndMerchantAutomation &&
                !LokiPoe.InGameState.IsLeaveHideoutButtonShowing)
            {
                if (await Poe2MarketAndMerchantEngine.HandleFaustusArbitrageAsync(ForbiddenRitesSettings.Instance))
                    return true;
            }

            // 0e. READ-ONLY LIVE MARKET RATIOS SCAN:
            // Allow explicit /api/scan-market-ratios requests in personal Hideout/Town even if trade automation is off.
            if (!LokiPoe.InGameState.IsLeaveHideoutButtonShowing)
            {
                if (await Poe2MarketAndMerchantEngine.HandleLiveMarketScanAsync(ForbiddenRitesSettings.Instance))
                    return true;
            }

            if (_identifiedAtHoodedOneThisVisit && _stashedThisVisit && _reforgedEndgameThisVisit && _vendoredThisVisit)
            {
                _protectReforgeIngredientsInStash = false;
                IsTownChoresDoneThisVisit = true;

                // In Endgame Town (The Ziggurat Refuge) or Hideout, MultiplexPortal Map Device portals are owned exclusively by MapDeviceTask
                // (including "<ActiveMap> (Completed)" portals when returning from a mid-map backpack-full stash dump!).
                string preTownAreaId = LokiPoe.CurrentWorldArea?.Id ?? string.Empty;
                bool preInEndgameHub = LokiPoe.CurrentWorldArea?.IsHideoutArea == true ||
                                       string.Equals(preTownAreaId, "G_Endgame_Town", StringComparison.OrdinalIgnoreCase);
                if (preInEndgameHub && MapDeviceTask.IsMapOpenedAndUnfinished && !SkipNextReturnPortal)
                {
                    return false;
                }

                // If we came to town via our own Town Portal, take the return portal back to continue exploring!
                var returnPortal = LokiPoe.ObjectManager.TownPortal(LokiPoe.Me.Name) ??
                                   LokiPoe.ObjectManager.InTownPortals.FirstOrDefault(p => p != null && p.IsValid && p.IsTargetable && p.Distance < 60f);

                if (returnPortal != null &&
                    !(returnPortal.Name != null && returnPortal.Name.Contains("(Completed)", StringComparison.OrdinalIgnoreCase)))
                {
                    // In Endgame Town (The Ziggurat Refuge) or Hideout, MultiplexPortal Map Device portals are owned exclusively by MapDeviceTask.
                    string curTownAreaId = LokiPoe.CurrentWorldArea?.Id ?? string.Empty;
                    bool inEndgameHub = LokiPoe.CurrentWorldArea?.IsHideoutArea == true ||
                                        string.Equals(curTownAreaId, "G_Endgame_Town", StringComparison.OrdinalIgnoreCase);
                    if (inEndgameHub && (returnPortal.Metadata ?? string.Empty).Contains("MultiplexPortal", StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }
                    bool endgameSkipCampaignPortal = AtlasProgressionService.IsEndgameUnlocked() && !inEndgameHub;
                    var speedTarget = Poe2CampaignSpeedrunRouter.GetCurrentSpeedrunTarget();
                    var portalNode = Poe2CampaignSpeedrunRouter.FindNodeByAreaNameOrId(returnPortal.Name);
                    bool farmSkipPortal = FarmFallbackCoordinator.IsFarmModeActive &&
                        (FarmFallbackCoordinator.NeedFreshInstanceReset ||
                         portalNode == null ||
                         !string.Equals(portalNode.AreaId, FarmFallbackCoordinator.FarmTargetAreaId, StringComparison.OrdinalIgnoreCase));
                    string portalAreaId = portalNode?.AreaId
                        ?? (!string.IsNullOrEmpty(returnPortal.Name) && returnPortal.Name.Contains("Temple of Chaos", StringComparison.OrdinalIgnoreCase)
                            ? "G3_10_Airlock"
                            : !string.IsNullOrEmpty(returnPortal.Name) && returnPortal.Name.Contains("Trial of the Sekhemas", StringComparison.OrdinalIgnoreCase)
                                ? "G2_13"
                                : null);
                    bool portalShouldSkipForWp = !string.IsNullOrEmpty(portalAreaId) &&
                        Poe2CampaignSpeedrunRouter.ShouldPortalToTownForWaypointSkip(portalAreaId, out _, out _);
                    bool portalMismatchWithTownTarget = speedTarget != null && speedTarget.IsTown &&
                        (portalNode == null || !string.Equals(portalNode.AreaId, speedTarget.AreaId, StringComparison.OrdinalIgnoreCase)) &&
                        !(string.Equals(speedTarget.AreaId, "G4_town", StringComparison.OrdinalIgnoreCase) &&
                          portalNode != null && portalNode.Act == 4 &&
                          !Poe2CampaignSpeedrunRouter.GetActiveQuestTrackerTexts().Any(q =>
                              q.Contains("Return to Kingsmarch", StringComparison.OrdinalIgnoreCase) ||
                              q.Contains("The Hooded One", StringComparison.OrdinalIgnoreCase) ||
                              q.Contains("Speak to", StringComparison.OrdinalIgnoreCase) ||
                              q.Contains("Talk to", StringComparison.OrdinalIgnoreCase) ||
                              q.Contains("offered you a reward", StringComparison.OrdinalIgnoreCase)));
                    bool hasTownFloatingQuestNpc = LokiPoe.ObjectManager.GetObjectsByType<Npc>()
                        .Any(n => n != null && n.IsValid && n.IsTargetable && n.HasNpcFloatingIcon &&
                                  !string.IsNullOrWhiteSpace(n.Name) &&
                                  (n.Name.Contains("Hooded One", StringComparison.OrdinalIgnoreCase) ||
                                   n.Name.Contains("Rhodri", StringComparison.OrdinalIgnoreCase) ||
                                   n.Name.Contains("Doryani", StringComparison.OrdinalIgnoreCase) ||
                                   n.Name.Contains("Alva", StringComparison.OrdinalIgnoreCase) ||
                                   n.Name.Contains("Kanu", StringComparison.OrdinalIgnoreCase)));
                    bool portalIsBehindTarget = !string.IsNullOrEmpty(returnPortal.Name) &&
                        Poe2CampaignSpeedrunRouter.IsAreaBehindSpeedrunTarget(returnPortal.Name);
                    bool portalIsClearedAbyssalDepths = !string.IsNullOrEmpty(returnPortal.Name) &&
                        returnPortal.Name.Contains("Abyssal Depths", StringComparison.OrdinalIgnoreCase);
                    bool portalIsCompletedZone = !farmSkipPortal &&
                        (portalShouldSkipForWp || portalMismatchWithTownTarget || portalIsBehindTarget || hasTownFloatingQuestNpc || portalIsClearedAbyssalDepths);

                    if ((FarmFallbackCoordinator.IsFarmModeActive || ForbiddenRitesSettings.Instance.EnableDedicatedFarm) &&
                        !string.Equals(returnPortal.Name, "Arastas", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(returnPortal.Name, "The Excavation", StringComparison.OrdinalIgnoreCase))
                    {
                        farmSkipPortal = true;
                    }

                    if (SkipNextReturnPortal || endgameSkipCampaignPortal || farmSkipPortal || portalIsCompletedZone)
                    {
                        if (!_loggedSkipReturnPortal)
                        {
                            _loggedSkipReturnPortal = true;
                            Log.InfoFormat("[TownVendorAndStashTask] Skipping return portal '{0}' — active target is now '{1}'.",
                                returnPortal.Name,
                                endgameSkipCampaignPortal
                                    ? "The Ziggurat Refuge (Endgame)"
                                    : (SkipNextReturnPortal ? "Town Gate Re-entry" : (farmSkipPortal ? FarmFallbackCoordinator.FarmTargetAreaId : (speedTarget?.AreaName ?? "The Ziggurat Refuge"))));
                        }
                        return false;
                    }

                    if (await CloseBlockingTownUisAsync(TownInteractionContext.ReturnPortal, "TownVendorAndStashTask.ReturnPortalPreInteract"))
                    {
                        return true;
                    }

                    if (returnPortal.Distance > 16f)
                    {
                        PlayerMoverManager.Current?.MoveTowards(returnPortal.Position);
                        await Coroutine.Sleep(60);
                        return true;
                    }

                    Log.InfoFormat("[TownVendorAndStashTask] Town chores complete! Taking return portal '{0}' back to field (dist={1:F1}).", returnPortal.Name, returnPortal.Distance);
                    await Coroutines.InteractWith(returnPortal, false);
                    await Coroutine.Sleep(1000);
                    if (LokiPoe.IsInGame && LokiPoe.LocalData.AreaHash == currentHash &&
                        GetBlockingUiNamesForContext(CaptureBlockingTownUiState(), TownInteractionContext.ReturnPortal).Count > 0)
                    {
                        await CloseBlockingTownUisAsync(TownInteractionContext.ReturnPortal, "TownVendorAndStashTask.ReturnPortalPostInteract", forceCloseAllFallback: true);
                    }
                    return true;
                }

                return false;
            }

            // 1. VENDORING PHASE (Identify -> Ange -> Sell -> Stash): Sell unwanted gear immediately (single Doryani stop before walking to Stash!)
            if (LokiPoe.InGameState.CursorItemOverlay.IsOpened)
            {
                Log.Warn("[TownVendorAndStashTask] Clearing stray cursor item before vendor/stash actions...");
                await EngraveUncutGemTask.ClearCursorItemHelper();
                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.InventoryUi.IsOpened, 200, 1, "TownVendorAndStashTask.ClearCursorInv");
                return true;
            }

            _needsVendorVisit = !_vendoredThisVisit;
            if (!_vendoredThisVisit)
            {
                if (LokiPoe.InGameState.StashUi.IsOpened)
                {
                    await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.StashUi.IsOpened, 300, 1, "TownVendorAndStashTask.CloseLingeringStash");
                    return true;
                }

                bool isBuySellOpen = LokiPoe.InGameState.NPCBuyWindowUi.IsOpened;
                bool isDisenchantOpen = LokiPoe.InGameState.DisenchantUi.IsOpened;

                // In Endgame hub, skip opening Doryani's shop if backpack has 0 sellable unwanted items and emergency Waystones aren't needed
                if (!isBuySellOpen && !isDisenchantOpen && inEndgameHubActive && !_needEmergencyDoryaniWaystones)
                {
                    var preVendorItems = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items
                        ?? LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items;
                    bool hasSellableItems = preVendorItems != null &&
                        preVendorItems.Any(i => i != null && !_failedVendorItemIds.Contains(i.LocalId) && ShouldVendorItem(i));
                    if (!hasSellableItems)
                    {
                        if (LokiPoe.InGameState.NpcDialogUi.IsOpened)
                            await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.NpcDialogUi.IsOpened, 200, 1, "TownVendorAndStashTask.SkipEmptyVendorDialog");
                        Log.Debug("[TownVendorAndStashTask] Skipping vendor shop in Endgame hub (0 sellable unwanted items in backpack).");
                        _vendoredThisVisit = true;
                        _needsVendorVisit = false;
                        ClearPendingVendorDialog();
                    }
                }

                if (!_vendoredThisVisit && (isBuySellOpen || isDisenchantOpen))
                {
                    _vendorDialogOpenAttempts = 0;
                    ClearPendingVendorDialog();
                    var mainCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
                    var sellableItems = mainCtrl?.Inventory?.Items
                        .Where(i => i != null && !_failedVendorItemIds.Contains(i.LocalId) && ShouldVendorItem(i))
                        .ToList();

                    if (sellableItems != null && sellableItems.Count > 0)
                    {
                        var itemToSell = sellableItems[0];
                        int targetSellId = itemToSell.LocalId;
                        Log.InfoFormat("[TownVendorAndStashTask] Selling/Disenchanting '{0}' ({1})...", itemToSell.FullName ?? itemToSell.Name, itemToSell.Class);
                        var moveRes = mainCtrl.FastMove(targetSellId);
                        await HumanFastMoveDelayAsync();
                        bool stillPresent = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items
                            ?.Any(i => i != null && i.LocalId == targetSellId) ?? false;
                        if (moveRes != FastMoveResult.None || stillPresent)
                        {
                            _failedVendorItemIds.Add(targetSellId);
                            Log.DebugFormat("[TownVendorAndStashTask] Vendor/Disenchant rejected '{0}' (res={1}); skipping for this visit.", itemToSell.FullName ?? itemToSell.Name, moveRes);
                        }
                        return true;
                    }

                    if (isDisenchantOpen)
                    {
                        var tradeCtrl = LokiPoe.InGameState.DisenchantUi.TradeControl;
                        if (tradeCtrl != null && tradeCtrl.IsAcceptButtonEnabled)
                        {
                            Log.Info("[TownVendorAndStashTask] Accepting Disenchant offer.");
                            tradeCtrl.Accept(true);
                            await Coroutine.Sleep(300);
                        }
                    }

                    // ENDGAME SUSTAIN & T14+ SHOP BUY: Buy emergency backup Waystones when dry, OR buy any T14+ Waystones from Doryani when <3 T15s and Gold > 100k.
                    if (isBuySellOpen && !_boughtDoryaniWaystonesThisVisit && inEndgameHubActive)
                    {
                        _boughtDoryaniWaystonesThisVisit = true;
                        int boughtWs = 0;
                        if (_needEmergencyDoryaniWaystones)
                        {
                            _needEmergencyDoryaniWaystones = false;
                            boughtWs = await TryBuyBackupWaystonesFromVendorAsync(maxToBuy: 3, minGoldReserve: 5_000);
                        }
                        else
                        {
                            var preBuyItems = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items
                                ?? LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items;
                            int bpT15Count = preBuyItems?.Count(w =>
                                WaystoneManager.IsWaystone(w) &&
                                WaystoneManager.GetWaystoneTier(w) >= 15 &&
                                !WaystoneManager.HasLethalModifier(w)) ?? 0;
                            if (bpT15Count < 3)
                            {
                                boughtWs = await TryBuyBackupWaystonesFromVendorAsync(
                                    maxToBuy: 3, minGoldReserve: 100_000, minTierToBuy: 14, bypassRunnableCap: true);
                            }
                        }

                        if (boughtWs > 0)
                        {
                            var postBuyItems = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items
                                ?? LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items;
                            bool hasWisdomNow = WaystoneManager.HasWisdomScroll(postBuyItems);
                            if (!hasWisdomNow && (postBuyItems?.Any(w => WaystoneManager.IsWaystone(w) && !w.IsIdentified && !w.IsCorrupted) ?? false))
                            {
                                _identifiedAtHoodedOneThisVisit = false;
                _hoodedIdAttemptsThisVisit = 0;
                            }
                            if (boughtWs > 2 && !_postReforgeStashCleanupDoneThisVisit)
                            {
                                _postReforgeStashCleanupDoneThisVisit = true;
                                _stashedThisVisit = false;
                _cleanedDumpThisVisit = false;
                                _switchedToDumpTabThisVisit = false;
                            }
                        }
                    }

                    // INSPECT VENDOR WARES (Campaign multi-tab leveling flask & gear upgrade scan)
                    if (isBuySellOpen && !inEndgameHubActive)
                    {
                        try
                        {
                            var tabCtrl = LokiPoe.InGameState.NPCBuyWindowUi.TabControl;
                            int lastTab = Math.Max(0, tabCtrl?.LastTabIndex ?? 0);
                            var tabNames = tabCtrl?.TabNames;
                            bool boughtFlaskUpgrade = false;
                            int boughtGearUpgrades = 0;

                            for (int tabIdx = 0; tabIdx <= lastTab; tabIdx++)
                            {
                                if (!LokiPoe.InGameState.NPCBuyWindowUi.IsOpened)
                                    break;

                                string tabLabel = (tabNames != null && tabIdx < tabNames.Count) ? (tabNames[tabIdx] ?? string.Empty) : string.Empty;
                                if (tabLabel.Contains("Buyback", StringComparison.OrdinalIgnoreCase))
                                    continue;

                                if (tabCtrl != null && tabCtrl.CurrentTabIndex != tabIdx)
                                {
                                    tabCtrl.SwitchToTabMouse(tabIdx);
                                    await Coroutine.Sleep(220);
                                }

                                var vendorCtrl = LokiPoe.InGameState.NPCBuyWindowUi.InventoryControl;
                                var vendorItems = vendorCtrl?.Inventory?.Items;
                                if (vendorItems == null)
                                    continue;

                                foreach (var vItem in vendorItems.ToList())
                                {
                                    if (vItem == null || !vItem.IsValid) continue;
                                    string vName = vItem.FullName ?? vItem.Name ?? string.Empty;
                                    string vCls = vItem.Class ?? string.Empty;

                                    bool isLifeFlask = vCls.Contains("LifeFlask", StringComparison.OrdinalIgnoreCase) ||
                                                       vCls.Contains("Life Flask", StringComparison.OrdinalIgnoreCase);
                                    bool isManaFlask = vCls.Contains("ManaFlask", StringComparison.OrdinalIgnoreCase) ||
                                                       vCls.Contains("Mana Flask", StringComparison.OrdinalIgnoreCase);
                                    if (!boughtFlaskUpgrade && (isLifeFlask || isManaFlask) && vItem.FitsEquipRequirements)
                                    {
                                        var equippedFlasks = LokiPoe.InGameState.QuickFlaskHud.InventoryControl?.Inventory?.Items;
                                        var matchingEquipped = equippedFlasks?
                                            .Where(f => f != null && f.IsValid &&
                                                        ((isLifeFlask && ((f.Class ?? string.Empty).Contains("LifeFlask", StringComparison.OrdinalIgnoreCase) || (f.Class ?? string.Empty).Contains("Life Flask", StringComparison.OrdinalIgnoreCase))) ||
                                                         (isManaFlask && ((f.Class ?? string.Empty).Contains("ManaFlask", StringComparison.OrdinalIgnoreCase) || (f.Class ?? string.Empty).Contains("Mana Flask", StringComparison.OrdinalIgnoreCase)))))
                                            .OrderBy(f => f.RequiredLevel)
                                            .FirstOrDefault();

                                        int equippedReqLvl = matchingEquipped?.RequiredLevel ?? 0;
                                        if (vItem.RequiredLevel >= equippedReqLvl + 4)
                                        {
                                            bool canAfford = true;
                                            try { vendorCtrl.GetItemCost(vItem.LocalId, out _, out canAfford); } catch { canAfford = false; }
                                            if (canAfford)
                                            {
                                                Log.InfoFormat("[TownVendorAndStashTask] Vendor tab '{0}' sells higher-tier Flask UPGRADE: '{1}' (ReqLv={2} vs equipped ReqLv={3})! Purchasing...",
                                                    tabLabel, vName, vItem.RequiredLevel, equippedReqLvl);
                                                vendorCtrl.FastMove(vItem.LocalId);
                                                boughtFlaskUpgrade = true;
                                                await Coroutine.Sleep(300);
                                            }
                                        }
                                    }

                                    if (boughtGearUpgrades >= 2)
                                        continue;

                                    bool isInteresting = vCls.Contains("Sceptre", StringComparison.OrdinalIgnoreCase) ||
                                                         vCls.Contains("Wand", StringComparison.OrdinalIgnoreCase) ||
                                                         vCls.Contains("Staff", StringComparison.OrdinalIgnoreCase) ||
                                                         vCls.Contains("Focus", StringComparison.OrdinalIgnoreCase) ||
                                                         vCls.Contains("Boots", StringComparison.OrdinalIgnoreCase) ||
                                                         vCls.Contains("Body", StringComparison.OrdinalIgnoreCase) ||
                                                         vCls.Contains("Helmet", StringComparison.OrdinalIgnoreCase) ||
                                                         vCls.Contains("Gloves", StringComparison.OrdinalIgnoreCase) ||
                                                         vCls.Contains("Belt", StringComparison.OrdinalIgnoreCase) ||
                                                         vCls.Contains("Ring", StringComparison.OrdinalIgnoreCase) ||
                                                         vCls.Contains("Amulet", StringComparison.OrdinalIgnoreCase);

                                    if (isInteresting && vItem.FitsEquipRequirements)
                                    {
                                        var targetControl = AutoIdentifyAndEquipTask.GetTargetEquipmentControl(vItem, out string slotName);
                                        var equippedItems = targetControl?.Inventory?.Items;
                                        bool isSlotEmpty = equippedItems == null || equippedItems.Count == 0;
                                        Item equipped = !isSlotEmpty ? equippedItems.FirstOrDefault() : null;

                                        var check = Poe2LootTriageEngine.EvaluateUpgradeWithConstraints(vItem, equipped, slotName);
                                        if (check.IsValidUpgrade && check.CandidateScore > check.EquippedScore + 10.0)
                                        {
                                            bool canAfford = true;
                                            try { vendorCtrl.GetItemCost(vItem.LocalId, out _, out canAfford); } catch { canAfford = false; }
                                            if (canAfford)
                                            {
                                                Log.InfoFormat("[TownVendorAndStashTask] Vendor tab '{0}' sells UPGRADE: '{1}' for {2} (Score={3:F1} vs equipped={4:F1})! Purchasing...",
                                                    tabLabel, vName, slotName, check.CandidateScore, check.EquippedScore);
                                                vendorCtrl.FastMove(vItem.LocalId);
                                                boughtGearUpgrades++;
                                                await Coroutine.Sleep(300);
                                            }
                                        }
                                    }
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            Log.DebugFormat("[TownVendorAndStashTask] Vendor stock inspection note: {0}", ex.Message);
                        }
                    }

                    Log.Info("[TownVendorAndStashTask] Vendoring complete. Closing vendor window.");
                    _vendoredThisVisit = true;
                    _needsVendorVisit = false;
                    _needEmergencyDoryaniWaystones = false;
                    ClearPendingVendorDialog();
                    _lastVendorWasUna = !_lastVendorWasUna;
                    await UiEscapeGuard.SafeCloseUiAsync(
                        () => LokiPoe.InGameState.NPCBuyWindowUi.IsOpened ||
                              LokiPoe.InGameState.DisenchantUi.IsOpened ||
                              LokiPoe.InGameState.NpcDialogUi.IsOpened,
                        250, 2, "TownVendorAndStashTask.VendorDone");
                    return true;
                }

                if (!_vendoredThisVisit)
                {
                    if (LokiPoe.InGameState.NpcDialogUi.IsOpened)
                    {
                        _vendorDialogOpenAttempts++;
                        if (_vendorDialogOpenAttempts > 3)
                        {
                            Log.Warn("[TownVendorAndStashTask] Vendor Buy/Sell shop did not open after 3 attempts; closing dialog and switching/skipping vendor.");
                            _vendorDialogOpenAttempts = 0;
                            _lastVendorWasUna = !_lastVendorWasUna;
                            if (_lastInteractedVendorNpcId != 0)
                                _failedVendorNpcIds.Add(_lastInteractedVendorNpcId);
                            else
                            {
                                _vendoredThisVisit = true;
                                _needsVendorVisit = false;
                            }
                            ClearPendingVendorDialog();
                            _lastInteractedVendorNpcId = 0;
                            await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.NpcDialogUi.IsOpened, 300, 1, "TownVendorAndStashTask.VendorDialogTimeout");
                            return true;
                        }

                        var topics = LokiPoe.InGameState.NpcDialogUi.DialogEntries;
                        var sellTopic = topics?.FirstOrDefault(t =>
                            t.Text.Contains("Sell", StringComparison.OrdinalIgnoreCase) ||
                            t.Text.Contains("Disenchant", StringComparison.OrdinalIgnoreCase) ||
                            t.Text.Contains("Purchase", StringComparison.OrdinalIgnoreCase) ||
                            t.Text.Contains("Buy", StringComparison.OrdinalIgnoreCase));

                        if (_vendorDialogOpenAttempts <= 2)
                        {
                            Log.InfoFormat("[TownVendorAndStashTask] NpcDialogUi open at vendor (attempt {0}/3). Opening Buy/Sell shop...", _vendorDialogOpenAttempts);
                            var converseRes = LokiPoe.InGameState.NpcDialogUi.BuyorSellItems();
                            if (converseRes == LokiPoe.InGameState.ConverseResult.None)
                            {
                                await Coroutine.Sleep(500);
                                return true;
                            }
                        }

                        if (sellTopic != null)
                        {
                            Log.InfoFormat("[TownVendorAndStashTask] Selecting NPC trade topic '{0}'...", sellTopic.Text);
                            LokiPoe.InGameState.NpcDialogUi.Converse(sellTopic.Text, true);
                            await Coroutine.Sleep(500);
                            return true;
                        }

                        if (_lastInteractedVendorNpcId != 0)
                            _failedVendorNpcIds.Add(_lastInteractedVendorNpcId);
                        ClearPendingVendorDialog();
                        _lastInteractedVendorNpcId = 0;
                        _vendorDialogOpenAttempts = 0;
                        await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.NpcDialogUi.IsOpened, 300, 1, "TownVendorAndStashTask.NonTradeDialog");
                        return true;
                    }

                    string townId = LokiPoe.CurrentWorldArea?.Id ?? string.Empty;
                    bool inAct1Town = string.Equals(townId, "G1_town", StringComparison.OrdinalIgnoreCase);
                    bool inAct2Town = string.Equals(townId, "G2_town", StringComparison.OrdinalIgnoreCase);
                    NetworkObject vendor = null;

                    if (inAct1Town)
                    {
                        if (!_lastVendorWasUna)
                        {
                            vendor = LokiPoe.ObjectManager.GetObjectsByType<Npc>()
                                .FirstOrDefault(o => o != null && o.IsValid && o.IsTargetable && !_failedVendorNpcIds.Contains(o.Id) &&
                                                     o.Name != null && o.Name.Contains("Una", StringComparison.OrdinalIgnoreCase));
                        }
                        if (vendor == null)
                        {
                            vendor = LokiPoe.ObjectManager.GetObjectsByType<Npc>()
                                .FirstOrDefault(o => o != null && o.IsValid && o.IsTargetable && !_failedVendorNpcIds.Contains(o.Id) &&
                                                     o.Name != null && o.Name.Contains("Renly", StringComparison.OrdinalIgnoreCase));
                        }
                    }
                    else if (inAct2Town)
                    {
                        string[] act2Vendors = _lastVendorWasUna
                            ? new[] { "Zarka", "Shambrin" }
                            : new[] { "Shambrin", "Zarka" };
                        foreach (string vName in act2Vendors)
                        {
                            vendor = LokiPoe.ObjectManager.GetObjectsByType<Npc>()
                                .FirstOrDefault(o => o != null && o.IsValid && o.IsTargetable && !_failedVendorNpcIds.Contains(o.Id) &&
                                                     o.Name != null && o.Name.Contains(vName, StringComparison.OrdinalIgnoreCase));
                            if (vendor != null)
                                break;
                        }
                    }

                    if (vendor == null)
                    {
                        vendor = Poe2CampaignSpeedrunRouter.FindTownVendor(townId, _failedVendorNpcIds);
                    }

                    if (vendor == null)
                    {
                        if (string.Equals(townId, "G3_town", StringComparison.OrdinalIgnoreCase) &&
                            LokiPoe.MyPosition.X > 1500 &&
                            await TryCrossPastZigguratGatewayForChoresAsync())
                        {
                            return true;
                        }

                        var hubPos = Poe2CampaignSpeedrunRouter.GetTownVendorDefaultPosition(townId);
                        if (hubPos != Vector2i.Zero && LokiPoe.MyPosition.Distance(hubPos) > 28f &&
                            (!_vendorHubWalkSw.IsRunning || _vendorHubWalkSw.ElapsedMilliseconds < 5000))
                        {
                            if (!_vendorHubWalkSw.IsRunning)
                                _vendorHubWalkSw.Start();

                            if (_runSw.ElapsedMilliseconds >= 3000)
                            {
                                _runSw.Restart();
                                Log.InfoFormat("[TownVendorAndStashTask] Vendor out of perception range in '{0}'; moving toward town hub {1} (dist={2:F1})...",
                                    townId, hubPos, LokiPoe.MyPosition.Distance(hubPos));
                            }
                            PlayerMoverManager.Current?.MoveTowards(hubPos);
                            await Coroutine.Sleep(50);
                            return true;
                        }

                        Log.WarnFormat("[TownVendorAndStashTask] No targetable vendor found in '{0}'; skipping vendor step.", townId);
                        _vendoredThisVisit = true;
                        _needsVendorVisit = false;
                        _needEmergencyDoryaniWaystones = false;
                        ClearPendingVendorDialog();
                        return false;
                    }

                    if (await CloseBlockingTownUisAsync(TownInteractionContext.TownVendor, "TownVendorAndStashTask.VendorPreInteract", allowVendorOrHoodedNpcDialog: false))
                    {
                        return true;
                    }

                    _vendorHubWalkSw.Reset();
                    Vector2i vendorPos = vendor.Position;
                    float vDist = LokiPoe.MyPosition.Distance(vendorPos);
                    if (vDist > 16f)
                    {
                        if (_runSw.ElapsedMilliseconds >= 3000)
                        {
                            _runSw.Restart();
                            Log.InfoFormat("[TownVendorAndStashTask] Moving to vendor '{0}' at {1} (dist={2:F1})...",
                                vendor?.Name ?? "Renly", vendorPos, vDist);
                        }
                        bool moved = PlayerMoverManager.Current?.MoveTowards(vendorPos) ?? false;
                        if (!moved)
                            await Coroutines.FinishCurrentAction(true);
                        await Coroutine.Sleep(50);
                        return true;
                    }

                    if (_lastInteractedVendorNpcId == vendor.Id)
                    {
                        _vendorDialogOpenAttempts++;
                        if (_vendorDialogOpenAttempts >= 2)
                        {
                            Log.WarnFormat("[TownVendorAndStashTask] Vendor '{0}' (Id={1}) did not open Buy/Sell after {2} attempts; blacklisting for this visit.",
                                vendor.Name, vendor.Id, _vendorDialogOpenAttempts);
                            _failedVendorNpcIds.Add(vendor.Id);
                            _lastInteractedVendorNpcId = 0;
                            ClearPendingVendorDialog();
                            _vendorDialogOpenAttempts = 0;
                            return true;
                        }
                    }
                    else
                    {
                        _vendorDialogOpenAttempts = 0;
                    }
                    _lastInteractedVendorNpcId = vendor.Id;
                    SetPendingVendorDialog(vendor.Id, vendor.Name);
                    Log.InfoFormat("[TownVendorAndStashTask] Interacting with vendor '{0}' to trade & inspect stock...", vendor.Name);
                    await Coroutines.InteractWith(vendor, false);
                    await Coroutine.Sleep(500);
                    if (!LokiPoe.InGameState.NpcDialogUi.IsOpened &&
                        !LokiPoe.InGameState.NPCBuyWindowUi.IsOpened &&
                        !LokiPoe.InGameState.DisenchantUi.IsOpened)
                    {
                        ClearPendingVendorDialog();
                        await CloseBlockingTownUisAsync(TownInteractionContext.TownVendor, "TownVendorAndStashTask.VendorPostInteractFail", allowVendorOrHoodedNpcDialog: false);
                    }
                    return true;
                }
            }

            // 2. STASHING PHASE: Walk ONCE to Stash after Identify + Sell to deposit Currency, Gems, Uniques, & Rare Keepers
            _protectReforgeIngredientsInStash = inEndgameHubActive && !_reforgedEndgameThisVisit;

            if (!_stashedThisVisit)
            {
                if (!LokiPoe.InGameState.StashUi.IsOpened)
                {
                    var preMainItems = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items
                        ?? LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items;
                    bool hasStashableItems = preMainItems != null &&
                        preMainItems.Any(i => i != null && !_failedStashItemIds.Contains(i.LocalId) && ShouldStashItem(i));
                    bool needsGemScan = !_pulledUncutGemsThisVisit &&
                        _uncutGemPullCountThisVisit < 6 &&
                        ShouldScanStashForUncutGems();
                    bool needsEndgameSupply = !_replenishedEndgameSuppliesThisVisit &&
                        ShouldReplenishEndgameSuppliesFromStash(preMainItems);
                    bool needsStashCleanup = inEndgameHubActive && !_cleanedDumpThisVisit;

                    if (!hasStashableItems && !needsGemScan && !needsEndgameSupply && !needsStashCleanup)
                    {
                        Log.Debug("[TownVendorAndStashTask] Skipping Stash visit (no stashable items, gem scan, or endgame supply needed).");
                        _stashedThisVisit = true;
                        return false;
                    }

                    var stashObj = LokiPoe.ObjectManager.Objects
                        .FirstOrDefault(o => o != null && o.IsValid && o.IsTargetable && o.Distance < 300f &&
                                            (o.Name.Contains("Stash", StringComparison.OrdinalIgnoreCase) ||
                                             (o.Metadata != null && o.Metadata.Contains("Stash", StringComparison.OrdinalIgnoreCase))));

                    if (stashObj != null)
                    {
                        if (await CloseBlockingTownUisAsync(TownInteractionContext.Stash, "TownVendorAndStashTask.StashPreInteract"))
                        {
                            return true;
                        }

                        if (stashObj.Distance > 16f)
                        {
                            PlayerMoverManager.Current?.MoveTowards(stashObj.Position);
                            await Coroutine.Sleep(60);
                            return true;
                        }

                        Log.InfoFormat("[TownVendorAndStashTask] Interacting with Stash object '{0}' at {1}...", stashObj.Name, stashObj.Position);
                        await Coroutines.InteractWith(stashObj, false);
                        await Coroutine.Sleep(600);

                        if (!LokiPoe.InGameState.StashUi.IsOpened)
                        {
                            _stashOpenFailAttempts++;
                            var postUi = CaptureBlockingTownUiState();
                            var postBlocking = GetBlockingUiNamesForContext(postUi, TownInteractionContext.Stash);
                            if (postBlocking.Count > 0 || LokiPoe.StateManager.IsEscapeStateActive || _stashOpenFailAttempts >= 2)
                            {
                                Log.WarnFormat("[TownVendorAndStashTask] StashUi did not open after InteractWith (attempt={0}, blocking=[{1}], escape={2}); closing blocking UI(s) cleanly.",
                                    _stashOpenFailAttempts,
                                    postBlocking.Count > 0 ? string.Join(", ", postBlocking) : "None",
                                    LokiPoe.StateManager.IsEscapeStateActive);
                                await CloseBlockingTownUisAsync(
                                    TownInteractionContext.Stash,
                                    "TownVendorAndStashTask.PostStashInteractFail",
                                    forceCloseAllFallback: _stashOpenFailAttempts >= 2);
                            }

                            if (_stashOpenFailAttempts >= 5)
                            {
                                Log.WarnFormat("[TownVendorAndStashTask] StashUi failed to open after {0} attempts; skipping Stash phase this visit to avoid blocking town/map tasks.", _stashOpenFailAttempts);
                                _stashOpenFailAttempts = 0;
                                _stashedThisVisit = true;
                                return false;
                            }
                        }
                        else
                        {
                            _stashOpenFailAttempts = 0;
                        }
                        return true;
                    }
                    else
                    {
                        if (string.Equals(LokiPoe.CurrentWorldArea?.Id, "G3_town", StringComparison.OrdinalIgnoreCase) &&
                            LokiPoe.MyPosition.X > 1500 &&
                            await TryCrossPastZigguratGatewayForChoresAsync())
                        {
                            return true;
                        }
                        _stashedThisVisit = true;
                        return false;
                    }
                }

                // StashUi is open! Audit affinities once, run <3s 0-RNG rescues, and select CRAFT or Quad DUMP tab before FastMove
                _stashOpenFailAttempts = 0;
                AuditStashAffinitiesOnce();
                if (!_ranZeroRngCraftThisVisit)
                {
                    _ranZeroRngCraftThisVisit = true;
                    if (await Poe2AutoCraftingEngine.TryExecuteImmediateZeroRngStashPassAsync(ForbiddenRitesSettings.Instance))
                    {
                        _switchedToDumpTabThisVisit = false;
                        return true;
                    }
                }

                var mainCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
                var stashableItems = mainCtrl?.Inventory?.Items
                    ?.Where(i => i != null && !_failedStashItemIds.Contains(i.LocalId) && ShouldStashItem(i))
                    .ToList();

                bool IsCraftStashCandidate(Item item) =>
                    item != null && item.IsValid &&
                    (Poe2AutoCraftingEngine.IsHighIlvlChaseCraftingBase(item, ForbiddenRitesSettings.Instance) ||
                     Poe2LootTriageEngine.ClassifyBackpackItem(item, ForbiddenRitesSettings.Instance) == ItemTriageDisposition.CraftableCandidate);

                var craftItems = stashableItems?.Where(IsCraftStashCandidate).ToList() ?? new List<Item>();
                var overflowPriceItems = stashableItems?
                    .Where(i => !IsCraftStashCandidate(i) && Poe2MarketAndMerchantEngine.IsOverflowPublicTabItem(i))
                    .ToList() ?? new List<Item>();
                var preferredCraftTab = craftItems.Count > 0
                    ? Poe2AutoCraftingEngine.ResolveCraftOrDumpStashTab(LokiPoe.InstanceInfo.StashTabs)
                    : null;

                List<Item> batchSourceItems;
                bool stashingCraftBatch = false;
                if (overflowPriceItems.Count > 0)
                {
                    var targetOverflow = overflowPriceItems[0];
                    var overflowQuote = Poe2MarketAndMerchantEngine.ComputeMerchantPrice(targetOverflow, ForbiddenRitesSettings.Instance);
                    var overflowTab = Poe2MarketAndMerchantEngine.ResolveBestPublicPriceTab(
                        LokiPoe.InstanceInfo.StashTabs, overflowQuote.ListedPriceEx);
                    if (overflowTab != null && !string.IsNullOrEmpty(overflowTab.DisplayName))
                    {
                        if (LokiPoe.InGameState.StashUi.StashTabInfo?.DisplayIndex != overflowTab.DisplayIndex)
                        {
                            Log.InfoFormat("[TownVendorAndStashTask] Ange overflow: switching to public tab '{0}' (Index={1}) for '{2}' (~{3:F1} Ex).",
                                overflowTab.DisplayName, overflowTab.DisplayIndex, targetOverflow.FullName ?? targetOverflow.Name, overflowQuote.ListedPriceEx);
                            LokiPoe.InGameState.StashUi.TabControl?.SwitchToTabMouse(overflowTab.DisplayIndex);
                            await Coroutine.Sleep(250);
                            return true;
                        }
                        batchSourceItems = new List<Item> { targetOverflow };
                    }
                    else
                    {
                        batchSourceItems = stashableItems;
                    }
                }
                else if (craftItems.Count > 0 && preferredCraftTab != null && !string.IsNullOrEmpty(preferredCraftTab.DisplayName))
                {
                    if (LokiPoe.InGameState.StashUi.StashTabInfo?.DisplayIndex != preferredCraftTab.DisplayIndex)
                    {
                        Log.InfoFormat("[TownVendorAndStashTask] Switching to Craft tab '{0}' (Index={1}) to deposit {2} crafting candidate(s).",
                            preferredCraftTab.DisplayName, preferredCraftTab.DisplayIndex, craftItems.Count);
                        LokiPoe.InGameState.StashUi.TabControl?.SwitchToTabMouse(preferredCraftTab.DisplayIndex);
                        await Coroutine.Sleep(250);
                        return true;
                    }
                    batchSourceItems = craftItems;
                    stashingCraftBatch = true;
                }
                else
                {
                    if (!_switchedToDumpTabThisVisit)
                    {
                        _switchedToDumpTabThisVisit = true;
                        _fallbackStashTabIdx = 0;
                        _triedFallbackStashTabIndices.Clear();

                        var quadDumpTab = Poe2AutoCraftingEngine.GetTopLevelStashTabs(LokiPoe.InstanceInfo.StashTabs)
                            .Where(t => t != null && t.TabType == InventoryTabType.Quad && !IsProtectedFromDump(t.DisplayName))
                            .OrderByDescending(t => string.Equals(t.DisplayName?.Trim(), "DUMP", StringComparison.OrdinalIgnoreCase))
                            .FirstOrDefault();

                        var curTab = LokiPoe.InGameState.StashUi.StashTabInfo;
                        bool alreadyOnBestDump = curTab != null && curTab.TabType == InventoryTabType.Quad &&
                            (quadDumpTab == null || curTab.DisplayIndex == quadDumpTab.DisplayIndex);

                        if (!alreadyOnBestDump && quadDumpTab != null && !string.IsNullOrEmpty(quadDumpTab.DisplayName))
                        {
                            Log.InfoFormat("[TownVendorAndStashTask] Switching to Quad dump tab '{0}' (Index={1}) before stashing.",
                                quadDumpTab.DisplayName, quadDumpTab.DisplayIndex);
                            LokiPoe.InGameState.StashUi.TabControl?.SwitchToTabMouse(quadDumpTab.DisplayIndex);
                            await Coroutine.Sleep(250);
                            return true;
                        }
                    }
                    batchSourceItems = stashableItems;
                }

                // Batch FastMove items into Stash (up to 12 per tick; on Affinity-full FastMove failure, place directly into open Quad/Normal tab)
                if (batchSourceItems != null && batchSourceItems.Count > 0)
                {
                    int batchLimit = Math.Min(12, batchSourceItems.Count);
                    for (int idx = 0; idx < batchLimit; idx++)
                    {
                        var itemToStash = batchSourceItems[idx];
                        if (itemToStash == null || !itemToStash.IsValid)
                            continue;

                        int targetLocalId = itemToStash.LocalId;
                        string itemLabel = itemToStash.FullName ?? itemToStash.Name ?? string.Empty;
                        string itemCls = itemToStash.Class ?? string.Empty;
                        if (itemLabel.Contains("Simulacrum", StringComparison.OrdinalIgnoreCase) ||
                            itemLabel.Contains("Delirium", StringComparison.OrdinalIgnoreCase) ||
                            itemLabel.Contains("Distilled", StringComparison.OrdinalIgnoreCase) ||
                            itemLabel.Contains("Emotion", StringComparison.OrdinalIgnoreCase) ||
                            itemCls.Contains("Delirium", StringComparison.OrdinalIgnoreCase))
                        {
                            _stashedDeliriumItemThisVisit = true;
                        }

                        if (ForbiddenRitesSettings.Instance.LockEquippedGear &&
                            itemToStash.IsIdentified &&
                            IsPendingWitchGearUpgrade(itemToStash))
                        {
                            string reviewTabName = string.IsNullOrWhiteSpace(ForbiddenRitesSettings.Instance.UpgradeReviewStashTab)
                                ? "MyCHar"
                                : ForbiddenRitesSettings.Instance.UpgradeReviewStashTab.Trim();
                            var reviewTab = LokiPoe.InstanceInfo.StashTabs?.FirstOrDefault(t =>
                                t != null && !t.IsGuild &&
                                string.Equals(t.DisplayName?.Trim(), reviewTabName, StringComparison.OrdinalIgnoreCase));
                            if (reviewTab != null)
                            {
                                if (!string.Equals(LokiPoe.InGameState.StashUi.StashTabInfo?.DisplayName?.Trim(), reviewTab.DisplayName?.Trim(), StringComparison.OrdinalIgnoreCase))
                                {
                                    LokiPoe.InGameState.StashUi.TabControl?.SwitchToTabMouse(reviewTab.DisplayIndex);
                                    await Coroutine.Sleep(300);
                                }
                                var reviewCtrl = LokiPoe.InGameState.StashUi.InventoryControl;
                                var liveRevItem = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items
                                    ?.FirstOrDefault(i => i != null && i.IsValid && i.LocalId == targetLocalId);
                                if (liveRevItem != null && reviewCtrl?.Inventory != null &&
                                    reviewCtrl.Inventory.CanFitItem(liveRevItem.Size, out int revCol, out int revRow) &&
                                    LokiPoe.InGameState.CursorItemOverlay.Item == null)
                                {
                                    mainCtrl.Pickup(targetLocalId);
                                    await Coroutine.Sleep(180);
                                    reviewCtrl.PlaceCursorInto(revCol, revRow, false, true);
                                    await HumanFastMoveDelayAsync();
                                    Log.InfoFormat("[TownVendorAndStashTask] Routed candidate upgrade '{0}' to review tab '{1}' (LockEquippedGear=true).",
                                        itemLabel, reviewTab.DisplayName);
                                    continue;
                                }
                            }
                        }

                        Log.InfoFormat("[TownVendorAndStashTask] Stashing '{0}' ({1})...", itemLabel, itemCls);
                        mainCtrl.FastMove(targetLocalId);
                        await HumanFastMoveDelayAsync();

                        bool stillInBackpack = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items
                            ?.Any(i => i != null && i.LocalId == targetLocalId) ?? false;

                        if (stillInBackpack)
                        {
                            // PoE2 FastMove routes affinity-matched items to their Affinity tab even when Quad/DUMP is open.
                            // If the open tab is a grid tab (Quad/Normal/Premium) and has room, place directly via Pickup -> PlaceCursorInto!
                            var curTabInfo = LokiPoe.InGameState.StashUi.StashTabInfo;
                            bool onGridTab = curTabInfo != null &&
                                (curTabInfo.TabType == InventoryTabType.Quad ||
                                 curTabInfo.TabType == InventoryTabType.Normal ||
                                 curTabInfo.TabType == InventoryTabType.Premium);
                            var stashCtrl = LokiPoe.InGameState.StashUi.InventoryControl;
                            var liveBpItem = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items
                                ?.FirstOrDefault(i => i != null && i.IsValid && i.LocalId == targetLocalId);

                            if (onGridTab && liveBpItem != null && stashCtrl?.Inventory != null &&
                                stashCtrl.Inventory.CanFitItem(liveBpItem.Size, out int fitCol, out int fitRow))
                            {
                                if (LokiPoe.InGameState.CursorItemOverlay.Item != null)
                                {
                                    mainCtrl.PlaceCursorInto();
                                    await Coroutine.Sleep(140);
                                }
                                if (LokiPoe.InGameState.CursorItemOverlay.Item == null)
                                {
                                    mainCtrl.Pickup(targetLocalId);
                                    await Coroutine.Sleep(150);
                                    if (LokiPoe.InGameState.CursorItemOverlay.Item != null)
                                    {
                                        stashCtrl.PlaceCursorInto(fitCol, fitRow);
                                        await Coroutine.Sleep(180);
                                        if (LokiPoe.InGameState.CursorItemOverlay.Item != null)
                                        {
                                            mainCtrl.PlaceCursorInto();
                                            await Coroutine.Sleep(150);
                                        }
                                    }
                                }

                                stillInBackpack = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items
                                    ?.Any(i => i != null && i.LocalId == targetLocalId) ?? false;
                                if (!stillInBackpack)
                                {
                                    Log.InfoFormat("[TownVendorAndStashTask] Placed '{0}' directly into '{1}' ({2},{3}) via Affinity-full fallback.",
                                        itemLabel, curTabInfo.DisplayName, fitCol, fitRow);
                                    _normalQuadTabsCheckedForTabletsSinceDeposit = false;
                                    continue;
                                }
                            }

                            if (curTabInfo != null)
                                _triedFallbackStashTabIndices.Add(curTabInfo.DisplayIndex);

                            var fallbackTabs = Poe2AutoCraftingEngine.GetTopLevelStashTabs(LokiPoe.InstanceInfo.StashTabs)
                                .Where(t => t != null && !string.IsNullOrEmpty(t.DisplayName) &&
                                            (t.TabType == InventoryTabType.Quad ||
                                             t.TabType == InventoryTabType.Normal ||
                                             t.TabType == InventoryTabType.Premium) &&
                                            (stashingCraftBatch || (!IsProtectedFromDump(t.DisplayName) &&
                                             t.DisplayName.IndexOf("CRAFT", StringComparison.OrdinalIgnoreCase) < 0)) &&
                                            !_triedFallbackStashTabIndices.Contains(t.DisplayIndex))
                                .OrderByDescending(t => stashingCraftBatch && string.Equals(t.DisplayName.Trim(), "CRAFT", StringComparison.OrdinalIgnoreCase) ? 2 : 0)
                                .ThenByDescending(t => !stashingCraftBatch && string.Equals(t.DisplayName.Trim(), "DUMP", StringComparison.OrdinalIgnoreCase) ? 2 : 0)
                                .ThenByDescending(t => t.TabType == InventoryTabType.Quad ? 1 : 0)
                                .ToList();

                            if (fallbackTabs.Count > 0)
                            {
                                var nextTab = fallbackTabs[0];
                                _fallbackStashTabIdx++;
                                _triedFallbackStashTabIndices.Add(nextTab.DisplayIndex);
                                Log.WarnFormat("[TownVendorAndStashTask] Stash tab '{0}' full/affinity-blocked for '{1}'. Switching to fallback tab '{2}'.",
                                    curTabInfo?.DisplayName ?? "Unknown", itemLabel, nextTab.DisplayName);
                                LokiPoe.InGameState.StashUi.TabControl?.SwitchToTabMouse(nextTab.DisplayIndex);
                                await Coroutine.Sleep(220);
                            }
                            else
                            {
                                Log.WarnFormat("[TownVendorAndStashTask] Could not stash '{0}' (all fallback tabs full); skipping for this visit.",
                                    itemLabel);
                                _failedStashItemIds.Add(targetLocalId);
                            }
                            break;
                        }
                        else
                        {
                            _normalQuadTabsCheckedForTabletsSinceDeposit = false;
                        }
                    }
                    return true;
                }
                else
                {
                    if (!_pulledUncutGemsThisVisit && _uncutGemPullCountThisVisit < 6)
                    {
                        _pulledUncutGemsThisVisit = true;
                        int pulled = await TryWithdrawNeededUncutGemsFromStashAsync();
                        if (pulled > 0)
                        {
                            _uncutGemPullCountThisVisit += pulled;
                            _pulledUncutGemsThisVisit = false;
                            await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.StashUi.IsOpened, 250, 1, "TownVendorAndStashTask.PostGemPullStash");
                            return true;
                        }
                    }

                    if (!_replenishedEndgameSuppliesThisVisit)
                    {
                        _replenishedEndgameSuppliesThisVisit = true;
                        await TryReplenishEndgameSuppliesFromStashAsync();
                    }

                    if (inEndgameHubActive && !_auditedSimulacrumThisVisit && _stashedDeliriumItemThisVisit)
                    {
                        _auditedSimulacrumThisVisit = true;
                        _simulacrumAuditCooldownSw.Restart();
                        await AuditSimulacrumProgressInStashAsync();
                    }

                    if (ForbiddenRitesSettings.Instance.EnableMarketAndMerchantAutomation)
                    {
                        if (!Poe2MarketAndMerchantEngine.CurrentBankroll.StashScanned)
                        {
                            var currTabForAudit = Poe2AutoCraftingEngine.GetTopLevelStashTabs(LokiPoe.InstanceInfo.StashTabs)
                                .FirstOrDefault(t => t != null && t.TabType == InventoryTabType.Currency);
                            if (currTabForAudit != null && LokiPoe.InGameState.StashUi.StashTabInfo?.DisplayIndex != currTabForAudit.DisplayIndex)
                            {
                                LokiPoe.InGameState.StashUi.TabControl?.SwitchToTabMouse(currTabForAudit.DisplayIndex);
                                await Coroutine.Sleep(280);
                            }
                        }
                        Poe2MarketAndMerchantEngine.AuditBankroll(ForbiddenRitesSettings.Instance);
                        Poe2MarketAndMerchantEngine.GenerateAndExportBiSSecurableLinks(ForbiddenRitesSettings.Instance, forceExport: false);
                    }

                    if (ForbiddenRitesSettings.Instance.EnableAutoCrafting)
                    {
                        await Poe2AutoCraftingEngine.TryExecuteBatchedStashCraftingPassAsync(ForbiddenRitesSettings.Instance);
                    }

                    // Run Dump Cleanup only when Gold < 150k, every 120+ minutes, OR when DUMP/Quad tab is >= 73% full (never force a multi-tab scan on every restart).
                    if (!_dumpCleanupCooldownSw.IsRunning)
                        _dumpCleanupCooldownSw.Start();
                    bool dumpTabNearFull = false;
                    if (!dumpTabNearFull)
                    {
                        try
                        {
                            var curInfo = LokiPoe.InGameState.StashUi.StashTabInfo;
                            var curInv = LokiPoe.InGameState.StashUi.InventoryControl?.Inventory;
                            if (curInfo != null && curInv != null &&
                                (curInfo.TabType == InventoryTabType.Quad ||
                                 string.Equals(curInfo.DisplayName, "DUMP", StringComparison.OrdinalIgnoreCase)))
                            {
                                int totalCells = Math.Max(1, curInv.Rows * curInv.Cols);
                                int usedCells = curInv.Items
                                    .Where(i => i != null && i.IsValid)
                                    .Sum(i => Math.Max(1, i.Size.X) * Math.Max(1, i.Size.Y));
                                dumpTabNearFull = usedCells >= (int)(totalCells * 0.73);
                            }
                        }
                        catch { }
                    }

                    bool needGoldOrPeriodicCleanup = dumpTabNearFull ||
                        (LokiPoe.InstanceInfo.PlayerGolds < 150_000) ||
                        (_dumpCleanupCooldownSw.IsRunning && _dumpCleanupCooldownSw.Elapsed.TotalMinutes >= 120.0);
                    if (inEndgameHubActive && !_cleanedDumpThisVisit && needGoldOrPeriodicCleanup)
                    {
                        _cleanupPassesThisVisit++;
                        var (pulled, moreCleanup) = await TryWithdrawDumpCleanupBatchAsync();
                        if (pulled > 0)
                        {
                            bool doneAllTabs = !moreCleanup || _cleanupPassesThisVisit >= 10;
                            _cleanedDumpThisVisit = doneAllTabs;
                            if (doneAllTabs)
                            {
                                _cleanupPassesThisVisit = 0;
                                _dumpCleanupCooldownSw.Restart();
                            }
                            Log.InfoFormat("[TownVendorAndStashTask] Withdrew {0} obsolete stash item(s) to sell to Doryani for Gold (moreRemaining={1}).",
                                pulled, !doneAllTabs);
                            _vendoredThisVisit = false;
                            _needsVendorVisit = true;
                            _stashedThisVisit = doneAllTabs;
                            await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.StashUi.IsOpened, 300, 1, "TownVendorAndStashTask.CleanupToVendor");
                            return true;
                        }
                        _cleanedDumpThisVisit = true;
                        _cleanupPassesThisVisit = 0;
                        _dumpCleanupCooldownSw.Restart();
                    }

                    Log.Info("[TownVendorAndStashTask] Stashing complete. Closing StashUi.");
                    _stashedThisVisit = true;
                    await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.StashUi.IsOpened, 300, 1, "TownVendorAndStashTask.StashingDone");
                    return true;
                }
            }

            // 2b. ENDGAME T14+ WAYSTONE LIQUID EMOTION INSTILLING (before Vaal Orb & Reforging)
            if (!_instilledWaystonesThisVisit)
            {
                if (!inEndgameHubActive)
                {
                    _instilledWaystonesThisVisit = true;
                }
                else
                {
                    if (LokiPoe.InGameState.StashUi.IsOpened)
                    {
                        await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.StashUi.IsOpened, 250, 1, "TownVendorAndStashTask.CloseStashBeforeInstil");
                        return true;
                    }

                    _instilledWaystonesThisVisit = true;
                    if (await TryInstilWaystonesInHideoutAsync())
                        return true;
                }
            }

            // 3. ENDGAME 3-TO-1 WAYSTONE / TABLET REFORGING PHASE (ReforgingBenchUi)
            if (!_reforgedEndgameThisVisit)
            {
                if (!inEndgameHubActive)
                {
                    _reforgedEndgameThisVisit = true;
                }
                else
                {
                    if (LokiPoe.InGameState.StashUi.IsOpened)
                    {
                        await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.StashUi.IsOpened, 250, 1, "TownVendorAndStashTask.CloseStashBeforeReforge");
                        return true;
                    }

                    var bpReforgeItems = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items
                        ?? LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items;
                    bool shouldReforgeNow = ShouldRunEndgameBenchReforge(bpReforgeItems, out string reforgeReason);

                    if (!shouldReforgeNow)
                    {
                        if (Poe2CraftingAndTownLogistics.IsForgemasterOrReforgingBenchUiOpened())
                        {
                            await UiEscapeGuard.SafeCloseUiAsync(
                                () => Poe2CraftingAndTownLogistics.IsForgemasterOrReforgingBenchUiOpened() || LokiPoe.InGameState.InventoryUi.IsOpened,
                                250, 2, "TownVendorAndStashTask.ReforgeDoneClose");
                        }
                        _reforgedEndgameThisVisit = true;
                        _protectReforgeIngredientsInStash = false;
                        if (_didReforgeAnyThisVisit && !_postReforgeStashCleanupDoneThisVisit)
                        {
                            var postItems = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items;
                            if (postItems != null && postItems.Any(i => i != null && i.IsValid && !i.IsIdentified && !i.IsCorrupted &&
                                (WaystoneManager.IsWaystone(i) || TabletManager.IsTablet(i))))
                            {
                                _identifiedAtHoodedOneThisVisit = false;
                _hoodedIdAttemptsThisVisit = 0;
                            }
                            if (postItems != null && postItems.Any(i => i != null && !_failedStashItemIds.Contains(i.LocalId) && ShouldStashItem(i)))
                            {
                                _postReforgeStashCleanupDoneThisVisit = true;
                                _stashedThisVisit = false;
                _cleanedDumpThisVisit = false;
                                _switchedToDumpTabThisVisit = false;
                            }
                        }
                    }
                    else if (Poe2CraftingAndTownLogistics.IsForgemasterOrReforgingBenchUiOpened())
                    {
                        if (!LokiPoe.InGameState.InventoryUi.IsOpened)
                        {
                            LokiPoe.Input.SimulateKeyEvent(LokiPoe.Input.Binding.open_inventory_panel, true, false, false);
                            await Coroutine.Sleep(220);
                        }

                        Log.InfoFormat("[TownVendorAndStashTask] Running 3-to-1 Forgemaster/Reforging Bench pass ({0})...", reforgeReason);
                        bool didReforge = await Poe2CraftingAndTownLogistics.ExecuteReforgingBenchPipelineAsync();
                        if (didReforge)
                        {
                            _didReforgeAnyThisVisit = true;
                        }
                        else
                        {
                            await UiEscapeGuard.SafeCloseUiAsync(
                                () => Poe2CraftingAndTownLogistics.IsForgemasterOrReforgingBenchUiOpened() || LokiPoe.InGameState.InventoryUi.IsOpened,
                                250, 2, "TownVendorAndStashTask.ReforgeFinished");
                            _reforgedEndgameThisVisit = true;
                            _protectReforgeIngredientsInStash = false;

                            var postReforgeItems = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items;
                            if (postReforgeItems != null && postReforgeItems.Any(i => i != null && i.IsValid && !i.IsIdentified && !i.IsCorrupted &&
                                (WaystoneManager.IsWaystone(i) || TabletManager.IsTablet(i))))
                            {
                                _identifiedAtHoodedOneThisVisit = false;
                _hoodedIdAttemptsThisVisit = 0;
                            }
                            if (!_postReforgeStashCleanupDoneThisVisit && postReforgeItems != null &&
                                postReforgeItems.Any(i => i != null && !_failedStashItemIds.Contains(i.LocalId) && ShouldStashItem(i)))
                            {
                                _postReforgeStashCleanupDoneThisVisit = true;
                                _stashedThisVisit = false;
                _cleanedDumpThisVisit = false;
                                _switchedToDumpTabThisVisit = false;
                            }
                        }
                        return true;
                    }
                    else
                    {
                        var benchObj = LokiPoe.ObjectManager.Objects
                            .Where(o => o != null && o.IsValid && o.IsTargetable && o.Distance <= 280f &&
                                        Poe2CraftingAndTownLogistics.IsForgemasterOrReforgingBench(o.Name, o.Metadata))
                            .OrderBy(o => o.Distance)
                            .FirstOrDefault();

                        if (benchObj == null || _reforgeBenchOpenAttempts >= 2)
                        {
                            _reforgedEndgameThisVisit = true;
                            _protectReforgeIngredientsInStash = false;
                            if (!_postReforgeStashCleanupDoneThisVisit && bpReforgeItems != null &&
                                bpReforgeItems.Any(i => i != null && !_failedStashItemIds.Contains(i.LocalId) && ShouldStashItem(i)))
                            {
                                _postReforgeStashCleanupDoneThisVisit = true;
                                _stashedThisVisit = false;
                _cleanedDumpThisVisit = false;
                                _switchedToDumpTabThisVisit = false;
                            }
                        }
                        else
                        {
                            if (await CloseBlockingTownUisAsync(TownInteractionContext.ReforgingBench, "TownVendorAndStashTask.ReforgePreInteract"))
                            {
                                return true;
                            }
                            if (benchObj.Distance > 16f)
                            {
                                PlayerMoverManager.Current?.MoveTowards(benchObj.Position);
                                await Coroutine.Sleep(60);
                                return true;
                            }
                            _reforgeBenchOpenAttempts++;
                            Log.InfoFormat("[TownVendorAndStashTask] Interacting with '{0}' for 3-to-1 reforging ({1}, attempt {2}/2)...",
                                benchObj.Name, reforgeReason, _reforgeBenchOpenAttempts);
                            await Coroutines.InteractWith(benchObj, false);
                            await Coroutine.Sleep(550);
                            if (!Poe2CraftingAndTownLogistics.IsForgemasterOrReforgingBenchUiOpened())
                            {
                                await CloseBlockingTownUisAsync(TownInteractionContext.ReforgingBench, "TownVendorAndStashTask.ReforgePostInteractFail");
                            }
                            return true;
                        }
                    }
                }
            }

            // 4. POST-STASH EMERGENCY WAYSTONE SUSTAIN GUARD:
            // Only revisit Doryani for backup Waystones if Stash + Reforge still left 0 runnable Waystones in backpack!
            if (inEndgameHubActive && _stashedThisVisit && _reforgedEndgameThisVisit && !_boughtDoryaniWaystonesThisVisit)
            {
                var finalBpItems = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items
                    ?? LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items;
                bool hasWisdom = WaystoneManager.HasWisdomScroll(finalBpItems);
                bool hasRunnableWs = finalBpItems != null &&
                    finalBpItems.Any(w => WaystoneManager.CanIdentifyOrUseInMapDevice(w, allowUnidentified: hasWisdom) &&
                                          !WaystoneManager.HasLethalModifier(w));
                if (hasRunnableWs)
                {
                    _boughtDoryaniWaystonesThisVisit = true;
                }
                else
                {
                    Log.Info("[TownVendorAndStashTask] 0 runnable Waystones in backpack after Stash + Reforge; visiting Doryani once for emergency Waystones.");
                    _needEmergencyDoryaniWaystones = true;
                    _vendoredThisVisit = false;
                    _needsVendorVisit = true;
                    return true;
                }
            }

            return false;
        }

        private async Task<bool> TryCrossPastZigguratGatewayForChoresAsync()
        {
            var pastGateway = LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                .FirstOrDefault(t => t != null && t.IsValid && t.IsTargetable &&
                    ((t.Metadata ?? string.Empty).Contains("TimePortalPast", StringComparison.OrdinalIgnoreCase) ||
                     (t.Name ?? string.Empty).Contains("Gateway", StringComparison.OrdinalIgnoreCase)));
            if (pastGateway == null)
                return false;

            if (await CloseBlockingTownUisAsync(TownInteractionContext.ReturnPortal, "TownVendorAndStashTask.PastGatewayPreInteract"))
                return true;

            if (LokiPoe.MyPosition.Distance(pastGateway.Position) > 16f)
            {
                if (_runSw.ElapsedMilliseconds >= 3000)
                {
                    _runSw.Restart();
                    Log.InfoFormat("[TownVendorAndStashTask] Past Ziggurat has no Stash/Vendor; moving to Gateway at {0} (dist={1:F1}) to cross to Present G3_town...",
                        pastGateway.Position, pastGateway.Distance);
                }
                PlayerMoverManager.Current?.MoveTowards(pastGateway.Position);
                await Coroutine.Sleep(50);
                return true;
            }

            Log.Info("[TownVendorAndStashTask] Crossing Past Ziggurat Gateway to Present G3_town for Stash/Vendor...");
            bool ok = await Coroutines.InteractWith(pastGateway, false);
            if ((!ok || !pastGateway.IsHighlightable) && pastGateway.IsValid)
            {
                var rc = pastGateway.Components?.RenderComponent;
                float tx = rc != null && rc.InteractCenterWorld != Vector3.Zero ? rc.InteractCenterWorld.X : pastGateway.Position.X * 10.869565f;
                float ty = rc != null && rc.InteractCenterWorld != Vector3.Zero ? rc.InteractCenterWorld.Y : pastGateway.Position.Y * 10.869565f;
                float tz = rc != null && rc.InteractCenterWorld != Vector3.Zero ? rc.InteractCenterWorld.Z + 40f : LokiPoe.ClientFunctions.GetHeightAt(pastGateway.Position.X, pastGateway.Position.Y) + 50f;
                LokiPoe.ClientFunctions.WorldToScreen(tx, ty, tz, out int sx, out int sy);
                if (sx > 0 && sy > 0)
                {
                    await Humanizer.HumanClickLmbAsync(sx, sy);
                }
            }
            await Coroutine.Sleep(800);
            return true;
        }

        private static void AuditStashAffinitiesOnce()
        {
            if (_auditedStashAffinities) return;
            _auditedStashAffinities = true;

            try
            {
                var ownedTypes = LokiPoe.InstanceInfo.StashTabs
                    .Where(t => t != null)
                    .Select(t => t.TabType)
                    .ToHashSet();

                var expected = new List<(InventoryTabType Tab, LokiPoe.StashTabAffinitiesEnum Affinity, string Label)>
                {
                    (InventoryTabType.Currency, LokiPoe.StashTabAffinitiesEnum.Corrency, "Currency"),
                    (InventoryTabType.Map, LokiPoe.StashTabAffinitiesEnum.Map, "Waystone/Map"),
                    (InventoryTabType.Fragment, LokiPoe.StashTabAffinitiesEnum.Fragment, "Fragment"),
                    (InventoryTabType.SocketableStash, LokiPoe.StashTabAffinitiesEnum.Augment, "Augment"),
                    (InventoryTabType.RitualStash, LokiPoe.StashTabAffinitiesEnum.Ritual, "Ritual"),
                    (InventoryTabType.Delirium, LokiPoe.StashTabAffinitiesEnum.Delirium, "Delirium"),
                    (InventoryTabType.BreachStash, LokiPoe.StashTabAffinitiesEnum.Breach, "Breach"),
                    (InventoryTabType.Essence, LokiPoe.StashTabAffinitiesEnum.Essence, "Essence"),
                    (InventoryTabType.ExpeditionStash, LokiPoe.StashTabAffinitiesEnum.ExpeditionLocker, "Expedition"),
                    (InventoryTabType.Gem, LokiPoe.StashTabAffinitiesEnum.Gem, "Gem"),
                    (InventoryTabType.AbyssStash, LokiPoe.StashTabAffinitiesEnum.Abyss, "Abyss"),
                    (InventoryTabType.Flask, LokiPoe.StashTabAffinitiesEnum.Flask, "Flask"),
                };
                if (Enum.TryParse<LokiPoe.StashTabAffinitiesEnum>("Relics", out var relicsAffinity))
                {
                    expected.Add((InventoryTabType.RelicStash, relicsAffinity, "Relics"));
                }

                var missing = new List<string>();
                foreach (var (tab, affinity, label) in expected)
                {
                    if (ownedTypes.Contains(tab) && !LokiPoe.InstanceInfo.StashTabAffinities.IsAffinityActive(affinity))
                        missing.Add(label);
                }

                if (missing.Count > 0)
                    Log.WarnFormat("[TownVendorAndStashTask] Stash Affinity Audit: missing active affinities for owned tabs: {0}. Enable them in Stash Tab Settings!", string.Join(", ", missing));
                else
                    Log.Info("[TownVendorAndStashTask] Stash Affinity Audit: all owned specialized tabs have active affinities.");
            }
            catch (Exception ex)
            {
                Log.DebugFormat("[TownVendorAndStashTask] Stash Affinity Audit skipped: {0}", ex.Message);
            }
        }

        private static readonly Stopwatch _stashGemScanCooldownSw = new Stopwatch();
        private static int _lastStashGemScanLevel = -1;
    }
}
