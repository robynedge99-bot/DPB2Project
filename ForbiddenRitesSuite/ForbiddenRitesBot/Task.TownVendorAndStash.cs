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
    public sealed class TownVendorAndStashTask : ITask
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

        private static bool SafeIsUiOpen(Func<bool> reader)
        {
            try { return reader != null && reader(); }
            catch { return false; }
        }

        public static BlockingTownUiState CaptureBlockingTownUiState()
        {
            if (!LokiPoe.IsInGame)
                return default;

            var otherNames = new List<string>();
            void CheckOther(string label, Func<bool> reader)
            {
                if (SafeIsUiOpen(reader))
                    otherNames.Add(label);
            }

            CheckOther("InstillingUi", () => LokiPoe.InGameState.InstillingUi.IsOpened);
            CheckOther("RelicAltarUi", () => LokiPoe.InGameState.RelicAltarUi.IsOpened);
            CheckOther("RelicLockerUi", () => LokiPoe.InGameState.RelicLockerUi.IsOpened);
            CheckOther("RuneshapeConbinationsUi", () => LokiPoe.InGameState.RuneshapeConbinationsUi.IsOpened);
            CheckOther("TempleOfferingUi", () => LokiPoe.InGameState.TempleOfferingUi.IsOpened);
            CheckOther("TheGenesisTreeUi", () => LokiPoe.InGameState.TheGenesisTreeUi.IsOpened);
            CheckOther("VaalTempleConsoleUi", () => LokiPoe.InGameState.VaalTempleConsoleUi.IsOpened);
            CheckOther("TrialOfSeckhemasMapUi", () => LokiPoe.InGameState.TrialOfSeckhemasMapUi.IsOpened);
            CheckOther("AscendancyUi", () => LokiPoe.InGameState.AscendancyUi.IsOpened);
            CheckOther("TradeUi", () => LokiPoe.InGameState.TradeUi.IsOpened);
            CheckOther("PremiumStashSettingsUi", () => LokiPoe.InGameState.PremiumStashSettingsUi.IsOpened);
            CheckOther("SplitStackUi", () => LokiPoe.InGameState.SplitStackUi.IsOpened);
            // Note: Do NOT check ShopUi.IsOpened here — in PoE2 it reports true when NPCBuyWindowUi opens, causing CloseBlockingTownUisAsync to close the vendor shop.
            // Note: Do NOT check HideoutEditorUi.IsOpened here — in Hideouts / The Ziggurat Refuge it reports true even when no modal is open, causing Escape -> Pause Menu loops.
            // Note: Do NOT check HideoutUnlockedUi.IsOpened here — in PoE2 0.4.6.1 it can report true transiently with no modal open, causing Escape -> Pause Menu -> CloseBlockingWindows loops.
            CheckOther("HideoutSelectionUi", () => LokiPoe.InGameState.HideoutSelectionUi.IsOpened);
            CheckOther("DisplayNoteUi", () => LokiPoe.InGameState.DisplayNoteUi.IsOpened);
            CheckOther("TutorialUi", () => LokiPoe.InGameState.TutorialUi.IsOpened);
            CheckOther("SkillSelector", () => LokiPoe.InGameState.SkillBarHud.IsSkillSelectorOpen);

            return new BlockingTownUiState
            {
                SkillGemPanelOpen = SafeIsUiOpen(() => LokiPoe.InGameState.SkillGemPanelUi.IsOpened),
                WorldOpen = SafeIsUiOpen(() => LokiPoe.InGameState.WorldUi.IsOpened),
                InstanceManagerOpen = SafeIsUiOpen(() => LokiPoe.InGameState.InstanceManagerUi.IsOpened),
                CheckPointOpen = SafeIsUiOpen(() => LokiPoe.InGameState.CheckPointUi.IsOpened),
                AtlasOpen = SafeIsUiOpen(() => LokiPoe.InGameState.AtlasUi.IsOpened),
                AtlasMapDeviceOpen = SafeIsUiOpen(() => LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.IsOpened),
                AtlasSkillsOpen = SafeIsUiOpen(() => LokiPoe.InGameState.AtlasSkillsUi.IsOpened),
                SkillGemcuttingOpen = SafeIsUiOpen(() => LokiPoe.InGameState.Gemcutting.SkillGemcuttingUi.IsOpened),
                SupportGemcuttingOpen = SafeIsUiOpen(() => LokiPoe.InGameState.Gemcutting.SupportGemcuttingUi.IsOpened),
                SpiritGemcuttingOpen = SafeIsUiOpen(() => LokiPoe.InGameState.Gemcutting.SpiritGemcuttingUi.IsOpened),
                SkillsOpen = SafeIsUiOpen(() => LokiPoe.InGameState.SkillsUi.IsOpened),
                NpcDialogOpen = SafeIsUiOpen(() => LokiPoe.InGameState.NpcDialogUi.IsOpened),
                RewardOpen = SafeIsUiOpen(() => LokiPoe.InGameState.RewardUi.IsOpened),
                StashOpen = SafeIsUiOpen(() => LokiPoe.InGameState.StashUi.IsOpened),
                GuildStashOpen = SafeIsUiOpen(() => LokiPoe.InGameState.GuildStashUi.IsOpened),
                InventoryOpen = SafeIsUiOpen(() => LokiPoe.InGameState.InventoryUi.IsOpened),
                NpcBuyWindowOpen = SafeIsUiOpen(() => LokiPoe.InGameState.NPCBuyWindowUi.IsOpened),
                DisenchantOpen = SafeIsUiOpen(() => LokiPoe.InGameState.DisenchantUi.IsOpened),
                ReforgingBenchOpen = SafeIsUiOpen(() => LokiPoe.InGameState.ReforgingBenchUi.IsOpened),
                MerchantOpen = SafeIsUiOpen(() => LokiPoe.InGameState.MerchantUI.IsOpened),
                CurrencyExchangeOpen = SafeIsUiOpen(() => LokiPoe.InGameState.CurrencyExchangeUi.IsOpened),
                OtherBlockingOpen = otherNames.Count > 0,
                OtherBlockingLabel = otherNames.Count > 0 ? string.Join(", ", otherNames) : string.Empty
            };
        }

        public static List<string> GetBlockingUiNamesForContext(
            BlockingTownUiState ui,
            TownInteractionContext context,
            bool allowWorldUiYield = false,
            bool allowVendorOrHoodedNpcDialog = false,
            bool allowMarketUis = false,
            bool allowStashInGeneral = true,
            bool allowVendorInGeneral = true,
            bool allowReforgeInGeneral = true)
        {
            var blocking = new List<string>();

            if (ui.SkillGemPanelOpen) blocking.Add("SkillGemPanelUi");
            if (ui.InstanceManagerOpen) blocking.Add("InstanceManagerUi");
            if (ui.CheckPointOpen) blocking.Add("CheckPointUi");
            if (ui.SkillGemcuttingOpen) blocking.Add("SkillGemcuttingUi");
            if (ui.SupportGemcuttingOpen) blocking.Add("SupportGemcuttingUi");
            if (ui.SpiritGemcuttingOpen) blocking.Add("SpiritGemcuttingUi");
            if (ui.SkillsOpen) blocking.Add("SkillsUi");
            if (ui.GuildStashOpen) blocking.Add("GuildStashUi");

            if (ui.WorldOpen && !(context == TownInteractionContext.GeneralChores && allowWorldUiYield && !ui.InstanceManagerOpen && !ui.SkillGemPanelOpen))
                blocking.Add("WorldUi");

            if (context == TownInteractionContext.GeneralChores)
            {
                if (ui.AtlasMapDeviceOpen && !ui.AtlasOpen)
                    blocking.Add("AtlasMapDeviceUi");
            }
            else
            {
                if (ui.AtlasOpen) blocking.Add("AtlasUi");
                if (ui.AtlasMapDeviceOpen) blocking.Add("AtlasMapDeviceUi");
                if (ui.AtlasSkillsOpen) blocking.Add("AtlasSkillsUi");
                if (ui.RewardOpen) blocking.Add("RewardUi");
            }

            if (ui.NpcDialogOpen)
            {
                bool npcAllowed = (context == TownInteractionContext.GeneralChores ||
                                   context == TownInteractionContext.HoodedIdentify ||
                                   context == TownInteractionContext.TownVendor) &&
                                  allowVendorOrHoodedNpcDialog;
                if (!npcAllowed)
                    blocking.Add("NpcDialogUi");
            }

            bool stashAllowed = context == TownInteractionContext.Stash ||
                                (context == TownInteractionContext.GeneralChores && allowStashInGeneral);
            if (ui.StashOpen && !stashAllowed)
                blocking.Add("StashUi");

            bool vendorAllowed = context == TownInteractionContext.TownVendor ||
                                 (context == TownInteractionContext.GeneralChores && allowVendorInGeneral);
            if (!vendorAllowed)
            {
                if (ui.NpcBuyWindowOpen) blocking.Add("NPCBuyWindowUi");
                if (ui.DisenchantOpen) blocking.Add("DisenchantUi");
            }

            bool reforgeAllowed = context == TownInteractionContext.ReforgingBench ||
                                  (context == TownInteractionContext.GeneralChores && allowReforgeInGeneral);
            if (ui.ReforgingBenchOpen && !reforgeAllowed)
                blocking.Add("ReforgingBenchUi");

            if (!allowMarketUis)
            {
                if (ui.MerchantOpen) blocking.Add("MerchantUI");
                if (ui.CurrencyExchangeOpen) blocking.Add("CurrencyExchangeUi");
            }

            if (ui.InventoryOpen)
            {
                bool inventoryAllowed =
                    (context == TownInteractionContext.Stash && ui.StashOpen) ||
                    (context == TownInteractionContext.TownVendor && (ui.NpcBuyWindowOpen || ui.DisenchantOpen)) ||
                    (context == TownInteractionContext.ReforgingBench && ui.ReforgingBenchOpen) ||
                    (context == TownInteractionContext.GeneralChores &&
                     (ui.StashOpen || ui.NpcBuyWindowOpen || ui.DisenchantOpen || ui.ReforgingBenchOpen ||
                      (allowMarketUis && (ui.MerchantOpen || ui.CurrencyExchangeOpen))));
                if (!inventoryAllowed)
                    blocking.Add("InventoryUi");
            }

            if (ui.OtherBlockingOpen)
                blocking.Add(string.IsNullOrWhiteSpace(ui.OtherBlockingLabel) ? "OtherBlockingUi" : ui.OtherBlockingLabel);

            return blocking;
        }

        private static bool HasOpenAllowedContainerUi(TownInteractionContext context, BlockingTownUiState ui, bool allowMarketUis)
        {
            return (context == TownInteractionContext.Stash && ui.StashOpen) ||
                   (context == TownInteractionContext.TownVendor && (ui.NpcBuyWindowOpen || ui.DisenchantOpen)) ||
                   (context == TownInteractionContext.ReforgingBench && ui.ReforgingBenchOpen) ||
                   (context == TownInteractionContext.GeneralChores &&
                    (ui.StashOpen || ui.NpcBuyWindowOpen || ui.DisenchantOpen || ui.ReforgingBenchOpen ||
                     (allowMarketUis && (ui.MerchantOpen || ui.CurrencyExchangeOpen))));
        }

        private static async Task<bool> CloseBlockingTownUisAsync(
            TownInteractionContext context,
            string reason,
            bool allowWorldUiYield = false,
            bool allowVendorOrHoodedNpcDialog = false,
            bool allowMarketUis = false,
            bool allowStashInGeneral = true,
            bool allowVendorInGeneral = true,
            bool allowReforgeInGeneral = true,
            bool forceCloseAllFallback = false)
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return false;

            if (LokiPoe.StateManager.IsEscapeStateActive)
            {
                await UiEscapeGuard.DismissEscapeMenuAsync(250, reason);
                return true;
            }

            var ui = CaptureBlockingTownUiState();
            var blocking = GetBlockingUiNamesForContext(
                ui, context, allowWorldUiYield, allowVendorOrHoodedNpcDialog, allowMarketUis,
                allowStashInGeneral, allowVendorInGeneral, allowReforgeInGeneral);

            if (blocking.Count == 0 && !forceCloseAllFallback)
                return false;

            if (blocking.Count > 0)
            {
                Log.InfoFormat("[TownVendorAndStashTask] Closing blocking UI(s) [{0}] ({1}).",
                    string.Join(", ", blocking), reason);
                await UiEscapeGuard.SafeCloseUiAsync(
                    () => GetBlockingUiNamesForContext(
                        CaptureBlockingTownUiState(),
                        context,
                        allowWorldUiYield,
                        allowVendorOrHoodedNpcDialog,
                        allowMarketUis,
                        allowStashInGeneral,
                        allowVendorInGeneral,
                        allowReforgeInGeneral).Count > 0,
                    250,
                    2,
                    reason);
            }

            ui = CaptureBlockingTownUiState();
            blocking = GetBlockingUiNamesForContext(
                ui, context, allowWorldUiYield, allowVendorOrHoodedNpcDialog, allowMarketUis,
                allowStashInGeneral, allowVendorInGeneral, allowReforgeInGeneral);

            if ((blocking.Count > 0 || forceCloseAllFallback) &&
                !HasOpenAllowedContainerUi(context, ui, allowMarketUis) &&
                !LokiPoe.StateManager.IsEscapeStateActive)
            {
                Log.InfoFormat("[TownVendorAndStashTask] Running CloseBlockingWindows fallback ({0}).", reason);
                await Coroutines.CloseBlockingWindows();
                await Coroutine.Sleep(180);
                if (LokiPoe.StateManager.IsEscapeStateActive)
                    await UiEscapeGuard.DismissEscapeMenuAsync(200, reason + ".PostFallback");
            }

            if (LokiPoe.IsInGame && LokiPoe.Me != null && !LokiPoe.Me.IsDead &&
                LokiPoe.ProcessHookManager.IsEnabled &&
                !LokiPoe.StateManager.IsEscapeStateActive &&
                LokiPoe.InGameState.SkillGemPanelUi.IsOpened)
            {
                Log.InfoFormat("[TownVendorAndStashTask] SkillGemPanelUi still open after Escape/CloseBlockingWindows ({0}); toggling Keys.G.", reason);
                LokiPoe.Input.SimulateKeyEvent(Keys.G, true, false, false);
                await Coroutine.Sleep(250);
            }

            return true;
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

            // 0b. ANGE MERCHANT UI ("Instant Buyout" Selling & Earnings Collection):
            // When in our own Hideout or Act 4 Kingsmarch (Ange is present), list sellable Uniques/Rares in MerchantUI
            // and collect any completed sales currency from MerchantUI.Earnings before stashing!
            if (ForbiddenRitesSettings.Instance.EnableMarketAndMerchantAutomation && !_stashedThisVisit)
            {
                if (await Poe2AutoCraftingEngine.TryBoostSellableBackpackItemsBeforeAngeAsync(ForbiddenRitesSettings.Instance))
                    return true;
                if (await Poe2MarketAndMerchantEngine.ProcessAngeMerchantUiAsync(ForbiddenRitesSettings.Instance))
                    return true;
            }

            // 0c. FAUSTUS CURRENCY EXCHANGE ARBITRAGE (Maker-side limit orders):
            // Execute any queued CurrencyArbitrageOrders when safely in personal Hideout/Town.
            if (ForbiddenRitesSettings.Instance.EnableMarketAndMerchantAutomation &&
                !LokiPoe.InGameState.IsLeaveHideoutButtonShowing)
            {
                if (await Poe2MarketAndMerchantEngine.HandleFaustusArbitrageAsync(ForbiddenRitesSettings.Instance))
                    return true;
            }

            // 0d. READ-ONLY LIVE MARKET RATIOS SCAN:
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

            bool inEndgameHubActive = LokiPoe.CurrentWorldArea?.IsHideoutArea == true ||
                string.Equals(LokiPoe.CurrentWorldArea?.Id, "G_Endgame_Town", StringComparison.OrdinalIgnoreCase);

            // 0c. FREE TOWN IDENTIFICATION: Use The Hooded One (or Doryani in Endgame Refuge) if we have unidentified Witch gear, Waystones, or Tablets
            if (!_identifiedAtHoodedOneThisVisit)
            {
                var mainItems = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items
                    ?? LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items;
                bool hasUnidWitchCandidate = mainItems != null && mainItems.Any(i =>
                    i != null && i.IsValid && !i.IsIdentified && !i.IsCorrupted && !i.IsMirrored &&
                    (AutoIdentifyAndEquipTask.IsWitchIdentifyCandidate(i) ||
                     WaystoneManager.IsWaystone(i) ||
                     TabletManager.IsTablet(i)));
                if (!hasUnidWitchCandidate)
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

                        // SINGLE-STOP DORYANI FLOW: If we are standing at Doryani with sellable unwanted items,
                        // transition directly into his Buy/Sell shop from the already-open dialog without closing!
                        bool isDoryaniVendor = inEndgameHubActive &&
                            (LokiPoe.InGameState.NpcDialogUi.Title ?? hooded.Name ?? string.Empty).Contains("Doryani", StringComparison.OrdinalIgnoreCase);
                        var postIdItems = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items
                            ?? LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items;
                        bool hasSellableAfterId = postIdItems != null &&
                            postIdItems.Any(i => i != null && !_failedVendorItemIds.Contains(i.LocalId) && ShouldVendorItem(i));

                        if (isDoryaniVendor && !_vendoredThisVisit && hasSellableAfterId && LokiPoe.InGameState.NpcDialogUi.IsOpened)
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

            // 1. VENDORING PHASE (Identify -> Sell -> Stash): Sell unwanted gear immediately (single Doryani stop before walking to Stash!)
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
                var preferredCraftTab = craftItems.Count > 0
                    ? Poe2AutoCraftingEngine.ResolveCraftOrDumpStashTab(LokiPoe.InstanceInfo.StashTabs)
                    : null;

                List<Item> batchSourceItems;
                bool stashingCraftBatch = false;
                if (craftItems.Count > 0 && preferredCraftTab != null && !string.IsNullOrEmpty(preferredCraftTab.DisplayName))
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

                    // Run Dump Cleanup on first Hideout visit of session (!_dumpCleanupCooldownSw.IsRunning), when Gold < 150k, every 45+ minutes, OR when DUMP/Quad tab is >= 73% full
                    bool dumpTabNearFull = !_dumpCleanupCooldownSw.IsRunning;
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
                        (_dumpCleanupCooldownSw.IsRunning && _dumpCleanupCooldownSw.Elapsed.TotalMinutes >= 45.0);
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

        private static bool ShouldScanStashForUncutGems()
        {
            int playerLevel = LokiPoe.Me?.Level ?? 1;
            if (_stashGemScanCooldownSw.IsRunning &&
                _stashGemScanCooldownSw.Elapsed.TotalMinutes < 5.0 &&
                _lastStashGemScanLevel == playerLevel)
            {
                return false;
            }

            var audit = EngraveUncutGemTask.ComputeGuideGemDiff();
            return audit.HasAnyActionableGap ||
                   EngraveUncutGemTask.HasCoreSkillNeedingSocketOrb(3) ||
                   EngraveUncutGemTask.HasCoreSkillNeedingSocketOrb(4) ||
                   EngraveUncutGemTask.HasCoreSkillNeedingSocketOrb(5);
        }

        private static async Task<int> TryWithdrawNeededUncutGemsFromStashAsync()
        {
            if (!LokiPoe.InGameState.StashUi.IsOpened)
                return 0;

            int playerLevel = LokiPoe.Me?.Level ?? 1;
            if (_stashGemScanCooldownSw.IsRunning &&
                _stashGemScanCooldownSw.Elapsed.TotalMinutes < 5.0 &&
                _lastStashGemScanLevel == playerLevel)
            {
                return 0;
            }

            int withdrawnCount = 0;
            var bpItems = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items
                       ?? LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items
                       ?? Enumerable.Empty<Item>();

            // Withdraw Lesser/Greater/Perfect Jeweller's Orbs from Currency stash tab if any core skill needs 3/4/5 sockets
            bool needLesserJ = EngraveUncutGemTask.HasCoreSkillNeedingSocketOrb(3) &&
                               !bpItems.Any(i => i != null && string.Equals(i.Name, "Lesser Jeweller's Orb", StringComparison.OrdinalIgnoreCase));
            bool needGreaterJ = EngraveUncutGemTask.HasCoreSkillNeedingSocketOrb(4) &&
                                !bpItems.Any(i => i != null && string.Equals(i.Name, "Greater Jeweller's Orb", StringComparison.OrdinalIgnoreCase));
            bool needPerfectJ = EngraveUncutGemTask.HasCoreSkillNeedingSocketOrb(5) &&
                                !bpItems.Any(i => i != null && string.Equals(i.Name, "Perfect Jeweller's Orb", StringComparison.OrdinalIgnoreCase));
            if (needLesserJ || needGreaterJ || needPerfectJ)
            {
                var curTab = LokiPoe.InstanceInfo.StashTabs?.FirstOrDefault(t => t != null && t.TabType == InventoryTabType.Currency);
                if (curTab != null)
                {
                    if (!string.Equals(LokiPoe.InGameState.StashUi.StashTabInfo?.DisplayName, curTab.DisplayName, StringComparison.OrdinalIgnoreCase))
                    {
                        LokiPoe.InGameState.StashUi.TabControl?.SwitchToTabMouse(curTab.DisplayName);
                        await Coroutine.Sleep(300);
                    }
                    var orbCtrls = new (bool Needed, string Name, InventoryControlWrapper Ctrl)[]
                    {
                        (needLesserJ, "Lesser Jeweller's Orb", LokiPoe.InGameState.StashUi.CurrencyTab.LesserJewellersOrb),
                        (needGreaterJ, "Greater Jeweller's Orb", LokiPoe.InGameState.StashUi.CurrencyTab.GreaterJewellersOrb),
                        (needPerfectJ, "Perfect Jeweller's Orb", LokiPoe.InGameState.StashUi.CurrencyTab.PerfectJewellersOrb)
                    };
                    foreach (var oc in orbCtrls)
                    {
                        if (!oc.Needed) continue;
                        var orbItem = oc.Ctrl?.CustomTabItem;
                        if (oc.Ctrl != null && orbItem != null && orbItem.IsValid)
                        {
                            Log.InfoFormat("[TownVendorAndStashTask] Withdrawing '{0}' (Stack={1}) from Currency tab '{2}' for core skill socket upgrade.",
                                oc.Name, orbItem.StackCount, curTab.DisplayName);
                            oc.Ctrl.FastMove(orbItem.LocalId);
                            await Coroutine.Sleep(240);
                            withdrawnCount++;
                        }
                    }
                }
            }

            var audit = EngraveUncutGemTask.ComputeGuideGemDiff();
            if (!audit.HasAnyActionableGap)
            {
                if (withdrawnCount == 0)
                {
                    _stashGemScanCooldownSw.Restart();
                    _lastStashGemScanLevel = playerLevel;
                }
                else
                {
                    _stashGemScanCooldownSw.Reset();
                }
                return withdrawnCount;
            }

            bool needActive = audit.NeedsSkillGem;
            bool needSpirit = audit.NeedsSpiritGem;
            bool needSupport = audit.NeedsSupportGem;

            bool hasUncutSkillInBp = bpItems.Any(i => i != null && (i.Name ?? "").Contains("Uncut", StringComparison.OrdinalIgnoreCase) &&
                                                      !(i.Name ?? "").Contains("Spirit", StringComparison.OrdinalIgnoreCase) &&
                                                      !(i.Name ?? "").Contains("Support", StringComparison.OrdinalIgnoreCase));
            bool hasUncutSpiritInBp = bpItems.Any(i => i != null && (i.Name ?? "").Contains("Uncut Spirit", StringComparison.OrdinalIgnoreCase));
            bool hasUncutSupportInBp = bpItems.Any(i => i != null && (i.Name ?? "").Contains("Uncut Support", StringComparison.OrdinalIgnoreCase));

            Log.InfoFormat("[TownVendorAndStashTask] GemAudit: missingSkills=[{0}] upgrades=[{1}] supportGaps={2} (empty={3}, subopt={4}).",
                string.Join(", ", audit.MissingGuideSkills.Select(m => m.SkillName)),
                string.Join(", ", audit.HigherLevelActiveUpgrades),
                audit.HostSupportGaps.Count,
                audit.EmptyHostSocketCount,
                audit.SuboptimalHostSupportCount);

            var tabs = LokiPoe.InstanceInfo.StashTabs
                .Where(t => t != null && !string.IsNullOrEmpty(t.DisplayName) &&
                            (t.TabType == InventoryTabType.Quad || t.TabType == InventoryTabType.Normal ||
                             t.TabType.ToString().Contains("Gem", StringComparison.OrdinalIgnoreCase) ||
                             t.DisplayName.Contains("Gem", StringComparison.OrdinalIgnoreCase) ||
                             t.DisplayName.Contains("Skill", StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(t => t.TabType.ToString().Contains("Gem", StringComparison.OrdinalIgnoreCase) ||
                                        t.DisplayName.Contains("Gem", StringComparison.OrdinalIgnoreCase) ||
                                        t.DisplayName.Contains("Skill", StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(t => string.Equals(t.DisplayName, LokiPoe.InGameState.StashUi.StashTabInfo?.DisplayName, StringComparison.OrdinalIgnoreCase))
                .ToList();

            var ownedOrSocketedGems = new HashSet<string>(EngraveUncutGemTask.GetSocketedGemNames(), StringComparer.OrdinalIgnoreCase);
            foreach (var bpGem in bpItems.Where(i => i != null && i.IsValid &&
                         ((i.Class ?? "").Contains("Gem", StringComparison.OrdinalIgnoreCase))))
            {
                string gn = bpGem.FullName ?? bpGem.Name ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(gn))
                    ownedOrSocketedGems.Add(gn);
            }

            _lastStashGemScanLevel = playerLevel;

            foreach (var tab in tabs)
            {
                if (!needActive && !needSpirit && !needSupport)
                    break;

                if (!string.Equals(LokiPoe.InGameState.StashUi.StashTabInfo?.DisplayName, tab.DisplayName, StringComparison.OrdinalIgnoreCase))
                {
                    LokiPoe.InGameState.StashUi.TabControl?.SwitchToTabMouse(tab.DisplayName);
                    await Coroutine.Sleep(300);
                }

                var stashCtrl = LokiPoe.InGameState.StashUi.InventoryControl;
                var stashItems = stashCtrl?.Inventory?.Items?.Where(i => i != null && i.IsValid).ToList();
                if ((stashItems == null || stashItems.Count == 0) &&
                    string.Equals(LokiPoe.InGameState.StashUi.StashTabInfo?.DisplayName, tab.DisplayName, StringComparison.OrdinalIgnoreCase))
                {
                    stashItems = LokiPoe.InGameState.StashUi.AllItems?.Where(i => i != null && i.IsValid).ToList();
                }

                if (tab.DisplayName.Contains("Gem", StringComparison.OrdinalIgnoreCase) ||
                    tab.DisplayName.Contains("Skill", StringComparison.OrdinalIgnoreCase))
                {
                    var gemSummary = stashItems != null
                        ? stashItems.Select(i => $"{i.FullName ?? i.Name}(Lv{i.RequiredLevel})").Take(40)
                        : Enumerable.Empty<string>();
                    Log.InfoFormat("[TownVendorAndStashTask] Stash tab '{0}' (Active='{1}', Items={2}): {3}",
                        tab.DisplayName,
                        LokiPoe.InGameState.StashUi.StashTabInfo?.DisplayName ?? "null",
                        stashItems?.Count ?? 0,
                        string.Join(", ", gemSummary));
                }

                if (stashItems == null || stashItems.Count == 0)
                    continue;

                // Withdraw needed already-cut build Skill/Spirit gems (missing OR higher-level upgrade) BEFORE uncut gems
                if (needActive || needSpirit)
                {
                    var cutSkillOrSpirit = stashItems
                        .Where(i => !(i.Name ?? "").Contains("Uncut", StringComparison.OrdinalIgnoreCase) &&
                                    ((i.Class ?? "").Contains("Skill Gem", StringComparison.OrdinalIgnoreCase) ||
                                     (i.Class ?? "").Contains("Spirit", StringComparison.OrdinalIgnoreCase)) &&
                                    !(i.Class ?? "").Contains("Support", StringComparison.OrdinalIgnoreCase) &&
                                    i.RequiredLevel <= playerLevel &&
                                    i.FitsEquipRequirements)
                        .Where(i =>
                        {
                            string gn = i.FullName ?? i.Name ?? string.Empty;
                            bool isMissingGuide = audit.MissingGuideSkills.Any(m => EngraveUncutGemTask.MatchesSkillOrConfiguredAlias(gn, m.SkillName)) &&
                                                  !ownedOrSocketedGems.Any(o => EngraveUncutGemTask.MatchesSkillOrConfiguredAlias(o, gn));
                            bool isHigherLevel = audit.HigherLevelActiveUpgrades.Any(u => EngraveUncutGemTask.MatchesSkillOrConfiguredAlias(gn, u)) ||
                                                 (EngraveUncutGemTask.CoreLichActiveSkills.Any(s => EngraveUncutGemTask.MatchesSkillOrConfiguredAlias(gn, s)) &&
                                                  audit.ObsoleteEquippedHosts.Count == 0 &&
                                                  !ownedOrSocketedGems.Any(o => EngraveUncutGemTask.MatchesSkillOrConfiguredAlias(o, gn)));
                            return isMissingGuide || isHigherLevel;
                        })
                        .OrderByDescending(i => EngraveUncutGemTask.GetGemBuildPriority(i.FullName ?? i.Name))
                        .ThenByDescending(i => i.RequiredLevel)
                        .FirstOrDefault();
                    if (cutSkillOrSpirit != null && (stashCtrl != null || tab.TabType == InventoryTabType.Gem))
                    {
                        string gn = cutSkillOrSpirit.FullName ?? cutSkillOrSpirit.Name ?? string.Empty;
                        Log.InfoFormat("[TownVendorAndStashTask] Withdrawing cut build gem '{0}' (ReqLvl={1}) from stash tab '{2}'.",
                            gn, cutSkillOrSpirit.RequiredLevel, tab.DisplayName);
                        if (await TryFastMoveFromStashOrGemTabAsync(stashCtrl, tab.TabType, cutSkillOrSpirit, tab.DisplayName))
                        {
                            ownedOrSocketedGems.Add(gn);
                            withdrawnCount++;
                        }
                    }
                }

                // Withdraw needed already-cut Support gems (empty socket OR strictly higher-ranked swap for a guide host)
                if (needSupport)
                {
                    var cutSupport = stashItems
                        .Where(i => !(i.Name ?? "").Contains("Uncut", StringComparison.OrdinalIgnoreCase) &&
                                    (i.Class ?? "").Contains("Support", StringComparison.OrdinalIgnoreCase) &&
                                    i.RequiredLevel <= playerLevel &&
                                    i.FitsEquipRequirements)
                        .Where(i =>
                        {
                            string gn = i.FullName ?? i.Name ?? string.Empty;
                            if (!EngraveUncutGemTask.PreferredSupportSkills.Any(s => EngraveUncutGemTask.MatchesSkillOrConfiguredAlias(gn, s)))
                                return false;
                            if (EngraveUncutGemTask.HasCompatibleOpenHostSocketForSupport(gn))
                                return !ownedOrSocketedGems.Any(o => EngraveUncutGemTask.MatchesSkillOrConfiguredAlias(o, gn));
                            return audit.HostSupportGaps.Any(g =>
                                g.SuboptimalSocketIndex >= 0 &&
                                EngraveUncutGemTask.GetSupportRankForHost(g.HostName, gn) < g.SuboptimalRank);
                        })
                        .OrderBy(i =>
                        {
                            string gn = i.FullName ?? i.Name ?? string.Empty;
                            int idx = Array.FindIndex(EngraveUncutGemTask.PreferredSupportSkills, s => EngraveUncutGemTask.MatchesSkillOrConfiguredAlias(gn, s));
                            return idx >= 0 ? idx : int.MaxValue;
                        })
                        .FirstOrDefault();
                    if (cutSupport != null && (stashCtrl != null || tab.TabType == InventoryTabType.Gem))
                    {
                        string gn = cutSupport.FullName ?? cutSupport.Name ?? string.Empty;
                        Log.InfoFormat("[TownVendorAndStashTask] Withdrawing cut support gem '{0}' (ReqLvl={1}) from stash tab '{2}'.",
                            gn, cutSupport.RequiredLevel, tab.DisplayName);
                        if (await TryFastMoveFromStashOrGemTabAsync(stashCtrl, tab.TabType, cutSupport, tab.DisplayName))
                        {
                            ownedOrSocketedGems.Add(gn);
                            withdrawnCount++;
                        }
                    }
                }

                if (needActive && !hasUncutSkillInBp)
                {
                    var uncutSkill = stashItems
                        .Where(i => ((i.Class ?? "").Contains("Uncut", StringComparison.OrdinalIgnoreCase) || (i.Name ?? "").Contains("Uncut", StringComparison.OrdinalIgnoreCase)) &&
                                    !(i.Name ?? "").Contains("Spirit", StringComparison.OrdinalIgnoreCase) &&
                                    !(i.Name ?? "").Contains("Support", StringComparison.OrdinalIgnoreCase) &&
                                    i.RequiredLevel <= playerLevel)
                        .OrderByDescending(i => i.RequiredLevel)
                        .FirstOrDefault();
                    if (uncutSkill != null && (stashCtrl != null || tab.TabType == InventoryTabType.Gem))
                    {
                        Log.InfoFormat("[TownVendorAndStashTask] Withdrawing '{0}' (ReqLvl={1}) from stash tab '{2}' for missing unlocked core skill.",
                            uncutSkill.FullName ?? uncutSkill.Name, uncutSkill.RequiredLevel, tab.DisplayName);
                        if (await TryFastMoveFromStashOrGemTabAsync(stashCtrl, tab.TabType, uncutSkill, tab.DisplayName))
                        {
                            needActive = false;
                            withdrawnCount++;
                        }
                    }
                }

                if (needSpirit && !hasUncutSpiritInBp)
                {
                    var uncutSpirit = stashItems
                        .Where(i => (i.Name ?? "").Contains("Uncut Spirit", StringComparison.OrdinalIgnoreCase) &&
                                    i.RequiredLevel <= playerLevel)
                        .OrderByDescending(i => i.RequiredLevel)
                        .FirstOrDefault();
                    if (uncutSpirit != null && (stashCtrl != null || tab.TabType == InventoryTabType.Gem))
                    {
                        Log.InfoFormat("[TownVendorAndStashTask] Withdrawing '{0}' (ReqLvl={1}) from stash tab '{2}' for missing unlocked spirit skill.",
                            uncutSpirit.FullName ?? uncutSpirit.Name, uncutSpirit.RequiredLevel, tab.DisplayName);
                        if (await TryFastMoveFromStashOrGemTabAsync(stashCtrl, tab.TabType, uncutSpirit, tab.DisplayName))
                        {
                            needSpirit = false;
                            withdrawnCount++;
                        }
                    }
                }

                if (needSupport && !hasUncutSupportInBp)
                {
                    var uncutSupport = stashItems
                        .Where(i => (i.Name ?? "").Contains("Uncut Support", StringComparison.OrdinalIgnoreCase) &&
                                    i.RequiredLevel <= playerLevel)
                        .OrderByDescending(i => i.RequiredLevel)
                        .FirstOrDefault();
                    if (uncutSupport != null && (stashCtrl != null || tab.TabType == InventoryTabType.Gem))
                    {
                        Log.InfoFormat("[TownVendorAndStashTask] Withdrawing '{0}' (ReqLvl={1}) from stash tab '{2}' for open support socket.",
                            uncutSupport.FullName ?? uncutSupport.Name, uncutSupport.RequiredLevel, tab.DisplayName);
                        if (await TryFastMoveFromStashOrGemTabAsync(stashCtrl, tab.TabType, uncutSupport, tab.DisplayName))
                        {
                            needSupport = false;
                            withdrawnCount++;
                        }
                    }
                }
            }
            if (withdrawnCount == 0)
            {
                _stashGemScanCooldownSw.Restart();
            }
            else
            {
                _stashGemScanCooldownSw.Reset();
            }
            return withdrawnCount;
        }

        private static readonly Regex GemTabLevelHeaderRegex = new Regex(
            @"^Level\s+(\d+)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        public sealed class GemTabUiNode
        {
            public bool IsVisible { get; init; }
            public bool IsItemTransparent { get; init; }
            public string Text { get; init; }
            public float Width { get; set; }
            public float Height { get; set; }
            public Vector2i ClickLocation { get; init; }
            public Func<Vector2i> GetClickLocation { get; init; }
            public IReadOnlyList<GemTabUiNode> Children { get; init; }
            public Element NativeElement { get; init; }

            public Vector2i ResolveClickLocation()
            {
                if (GetClickLocation != null)
                    return GetClickLocation();
                return ClickLocation;
            }
        }

        private static string FindGemTabRowLevelText(GemTabUiNode node, int maxDepth = 3)
        {
            if (node == null || !node.IsVisible || maxDepth < 0)
                return null;

            if (!string.IsNullOrWhiteSpace(node.Text))
            {
                string trimmed = node.Text.Trim();
                if (GemTabLevelHeaderRegex.IsMatch(trimmed))
                    return trimmed;
            }

            if (maxDepth == 0 || node.Children == null)
                return null;

            for (int i = 0; i < node.Children.Count; i++)
            {
                string found = FindGemTabRowLevelText(node.Children[i], maxDepth - 1);
                if (!string.IsNullOrEmpty(found))
                    return found;
            }
            return null;
        }

        private static bool TryParseGemTabRow(
            GemTabUiNode row,
            out int rowLevel,
            out GemTabUiNode itemsContainer)
        {
            rowLevel = 0;
            itemsContainer = null;

            if (row == null || !row.IsVisible || row.Children == null || row.Children.Count < 2)
                return false;

            int headerIndex = -1;
            string headerText = null;
            for (int i = 0; i < row.Children.Count; i++)
            {
                string candidateText = FindGemTabRowLevelText(row.Children[i], 3);
                if (!string.IsNullOrEmpty(candidateText))
                {
                    headerIndex = i;
                    headerText = candidateText;
                    break;
                }
            }

            if (headerIndex < 0 || string.IsNullOrEmpty(headerText))
                return false;

            var match = GemTabLevelHeaderRegex.Match(headerText);
            if (!match.Success || !int.TryParse(match.Groups[1].Value, out rowLevel))
                return false;

            // Prefer row.Children[1] when header is Children[0] (canonical layout), otherwise first visible sibling container with children.
            if (headerIndex == 0 && row.Children.Count > 1 &&
                row.Children[1] != null && row.Children[1].IsVisible && row.Children[1].Children != null)
            {
                itemsContainer = row.Children[1];
                return true;
            }

            for (int i = 0; i < row.Children.Count; i++)
            {
                if (i == headerIndex)
                    continue;
                var sibling = row.Children[i];
                if (sibling != null && sibling.IsVisible && sibling.Children != null && sibling.Children.Count > 0)
                {
                    itemsContainer = sibling;
                    return true;
                }
            }

            return false;
        }

        private static bool IsGemTabGridContainer(GemTabUiNode candidate)
        {
            if (candidate == null || !candidate.IsVisible || candidate.Children == null || candidate.Children.Count == 0)
                return false;

            for (int i = 0; i < candidate.Children.Count; i++)
            {
                if (TryParseGemTabRow(candidate.Children[i], out _, out _))
                    return true;
            }
            return false;
        }

        private static (GemTabUiNode Slot, Vector2i Pos) FindClickableSlotInItemsContainer(GemTabUiNode itemsCont, int maxWrapDepth = 2)
        {
            if (itemsCont == null || !itemsCont.IsVisible || itemsCont.Children == null || maxWrapDepth < 0)
                return (null, default);

            // If itemsCont wraps a single visible sub-container holding child slots, recurse into it first
            // so we never click a panel wrapper center (e.g. 626,392) instead of the actual gem icon slot.
            if (maxWrapDepth > 0 && itemsCont.Children.Count == 1 &&
                itemsCont.Children[0] != null && itemsCont.Children[0].IsVisible &&
                itemsCont.Children[0].Children != null && itemsCont.Children[0].Children.Count > 0)
            {
                var nested = FindClickableSlotInItemsContainer(itemsCont.Children[0], maxWrapDepth - 1);
                if (nested.Slot != null)
                    return nested;
            }

            for (int i = 0; i < itemsCont.Children.Count; i++)
            {
                var slot = itemsCont.Children[i];
                if (slot == null || !slot.IsVisible || slot.IsItemTransparent)
                    continue;

                // Oversized row/panel wrappers (>140px) are never single gem icon slots (~50px); recurse into children.
                if (slot.Width > 140f || slot.Height > 140f)
                {
                    if (maxWrapDepth > 0 && slot.Children != null && slot.Children.Count > 0)
                    {
                        var nested = FindClickableSlotInItemsContainer(slot, maxWrapDepth - 1);
                        if (nested.Slot != null)
                            return nested;
                    }
                    continue;
                }

                var pos = slot.ResolveClickLocation();
                if (pos.X > 0 && pos.Y > 0)
                    return (slot, pos);
            }

            return (null, default);
        }

        private static (GemTabUiNode Slot, Vector2i Pos) FindMatchingSlotInGrid(GemTabUiNode grid, int targetUncutLevel)
        {
            if (grid == null || !grid.IsVisible || grid.Children == null)
                return (null, default);

            for (int i = 0; i < grid.Children.Count; i++)
            {
                if (!TryParseGemTabRow(grid.Children[i], out int rowLevel, out var itemsCont))
                    continue;

                if (targetUncutLevel > 0 && rowLevel != targetUncutLevel)
                    continue;

                var hit = FindClickableSlotInItemsContainer(itemsCont);
                if (hit.Slot != null)
                    return hit;
            }

            return (null, default);
        }

        public static GemTabUiNode ResolveGemTabTargetSlot(
            IEnumerable<GemTabUiNode> candidateRoots,
            int targetUncutLevel,
            out Vector2i targetPos,
            out bool foundAnyGrid)
        {
            targetPos = default;
            foundAnyGrid = false;

            if (candidateRoots == null)
                return null;

            foreach (var root in candidateRoots)
            {
                if (root == null || !root.IsVisible)
                    continue;

                // 1. Fast-path legacy [1][0][1] check (only accepted when structurally verified as a Gem level-row grid)
                var legacyGrid = root.Children?.Count > 1 &&
                                 root.Children[1]?.Children?.Count > 0 &&
                                 root.Children[1].Children[0]?.Children?.Count > 1
                    ? root.Children[1].Children[0].Children[1]
                    : null;

                if (IsGemTabGridContainer(legacyGrid))
                {
                    foundAnyGrid = true;
                    var hit = FindMatchingSlotInGrid(legacyGrid, targetUncutLevel);
                    if (hit.Slot != null)
                    {
                        targetPos = hit.Pos;
                        return hit.Slot;
                    }
                }

                // 2. Resilient BFS structural search across visible descendants (handles DPB2 0.4.6.14+ child-index shifts & wrapper roots)
                var queue = new Queue<GemTabUiNode>();
                var visited = new HashSet<GemTabUiNode>(ReferenceEqualityComparer.Instance);
                queue.Enqueue(root);
                visited.Add(root);

                int steps = 0;
                const int maxBfsNodes = 1200;
                while (queue.Count > 0 && steps < maxBfsNodes)
                {
                    steps++;
                    var node = queue.Dequeue();
                    if (node == null || !node.IsVisible)
                        continue;

                    if (node != legacyGrid && IsGemTabGridContainer(node))
                    {
                        foundAnyGrid = true;
                        var hit = FindMatchingSlotInGrid(node, targetUncutLevel);
                        if (hit.Slot != null)
                        {
                            targetPos = hit.Pos;
                            return hit.Slot;
                        }
                    }

                    if (node.Children == null)
                        continue;

                    for (int i = 0; i < node.Children.Count; i++)
                    {
                        var child = node.Children[i];
                        if (child != null && child.IsVisible && visited.Add(child))
                            queue.Enqueue(child);
                    }
                }
            }

            return null;
        }

        private static Vector2i SafeElementCenterClick(Element el)
        {
            if (el == null)
                return default;
            try { return el.CenterClickLocation(); }
            catch { return default; }
        }

        private static GemTabUiNode BuildGemTabUiNode(Element root)
        {
            if (root == null)
                return null;

            bool rootVisible;
            try { rootVisible = root.IsVisible; }
            catch { return null; }
            if (!rootVisible)
                return null;

            var visited = new HashSet<long>();
            int totalNodes = 0;
            const int maxNodes = 1500;
            const int maxDepth = 12;

            GemTabUiNode Convert(Element el, int depth)
            {
                if (el == null || depth > maxDepth || totalNodes >= maxNodes)
                    return null;

                long addr = 0;
                bool visible;
                try
                {
                    addr = el.Address;
                    visible = el.IsVisible;
                }
                catch { return null; }

                if (!visible)
                    return null;
                if (addr != 0 && !visited.Add(addr))
                    return null;

                totalNodes++;

                string text = null;
                bool transparent = false;
                float width = 0f;
                float height = 0f;
                try { text = el.Text; } catch { }
                try { transparent = el.IsItemTransparent; } catch { }
                try { width = el.Width; height = el.Height; } catch { }

                List<GemTabUiNode> convertedChildren = null;
                try
                {
                    var children = el.Children;
                    if (children != null && children.Count > 0 && depth < maxDepth)
                    {
                        convertedChildren = new List<GemTabUiNode>(children.Count);
                        for (int i = 0; i < children.Count; i++)
                        {
                            var childNode = Convert(children[i], depth + 1);
                            if (childNode != null)
                                convertedChildren.Add(childNode);
                        }
                    }
                }
                catch { }

                return new GemTabUiNode
                {
                    IsVisible = true,
                    IsItemTransparent = transparent,
                    Text = text,
                    Width = width,
                    Height = height,
                    GetClickLocation = () => SafeElementCenterClick(el),
                    Children = convertedChildren,
                    NativeElement = el
                };
            }

            return Convert(root, 0);
        }

        private static List<Element> CollectGemTabCandidateRootElements()
        {
            var innerRoots = new List<Element>();
            var panelRoots = new List<Element>();
            var seenAddresses = new HashSet<long>();

            void AddCandidate(Element el, bool preferInner)
            {
                if (el == null)
                    return;
                try
                {
                    if (!el.IsVisible)
                        return;
                    long addr = el.Address;
                    if (addr != 0 && !seenAddresses.Add(addr))
                        return;

                    if (preferInner && !(el is DreamPoeBot.Loki.Elements.StashElement))
                        innerRoots.Add(el);
                    else
                        panelRoots.Add(el);
                }
                catch { }
            }

            // 1. Collect ALL 0-parameter Element-returning static methods on StashUi (handles 0.4.6.14 where StashElement method precedes active-tab method)
            try
            {
                var methods = typeof(LokiPoe.InGameState.StashUi)
                    .GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                    .Where(m => m.ReturnType == typeof(Element) && m.GetParameters().Length == 0);

                foreach (var m in methods)
                {
                    try
                    {
                        var el = m.Invoke(null, null) as Element;
                        AddCandidate(el, preferInner: true);
                    }
                    catch { }
                }
            }
            catch { }

            // 2. Public SDK fallback: IngameUi.StashPannel -> StashInventoryPanel / GetStashInventoryPanel / MainControl
            try
            {
                var stashPanel = DreamPoeBot.Loki.Controllers.GameController.Instance?.Game?.IngameState?.IngameUi?.StashPannel;
                if (stashPanel != null)
                {
                    Element invPanel = null;
                    try { invPanel = stashPanel.StashInventoryPanel ?? stashPanel.GetStashInventoryPanel; } catch { }
                    if (invPanel != null)
                    {
                        try
                        {
                            if (invPanel.Children != null)
                            {
                                foreach (var c in invPanel.Children)
                                    AddCandidate(c, preferInner: true);
                            }
                        }
                        catch { }
                        AddCandidate(invPanel, preferInner: true);
                    }

                    try { AddCandidate(stashPanel.MainControl, preferInner: false); } catch { }
                    AddCandidate(stashPanel, preferInner: false);
                }
            }
            catch { }

            innerRoots.AddRange(panelRoots);
            return innerRoots;
        }

        private static async Task<bool> TryFastMoveFromStashOrGemTabAsync(
            InventoryControlWrapper stashCtrl,
            InventoryTabType tabType,
            Item item,
            string tabDisplayName)
        {
            if (item == null || !item.IsValid)
                return false;

            if (stashCtrl != null)
            {
                stashCtrl.FastMove(item.LocalId);
                await Coroutine.Sleep(220);
                return true;
            }

            if (tabType != InventoryTabType.Gem)
                return false;

            if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead ||
                !LokiPoe.ProcessHookManager.IsEnabled || !LokiPoe.InGameState.StashUi.IsOpened)
                return false;

            string rawName = item.FullName ?? item.Name ?? string.Empty;
            if (string.IsNullOrWhiteSpace(rawName))
                return false;

            int targetUncutLevel = 0;
            var lvlMatch = Regex.Match(rawName, @"\(Level\s+(\d+)\)\s*$", RegexOptions.IgnoreCase);
            if (lvlMatch.Success && int.TryParse(lvlMatch.Groups[1].Value, out int parsedLvl))
                targetUncutLevel = parsedLvl;

            string keyword = Regex.Replace(rawName, @"\s*\(Level\s+\d+\)\s*$", string.Empty, RegexOptions.IgnoreCase).Trim();
            if (string.IsNullOrWhiteSpace(keyword))
                keyword = rawName;

            try
            {
                LokiPoe.InGameState.StashUi.SetHighlightKeyword(keyword);
                await Coroutine.Sleep(160);

                GemTabUiNode targetSlot = null;
                Vector2i targetPos = default;
                bool foundAnyGrid = false;

                for (int attempt = 0; attempt < 2; attempt++)
                {
                    var rootElements = CollectGemTabCandidateRootElements();
                    var rootNodes = new List<GemTabUiNode>(rootElements.Count);
                    foreach (var rootEl in rootElements)
                    {
                        var node = BuildGemTabUiNode(rootEl);
                        if (node != null)
                            rootNodes.Add(node);
                    }

                    targetSlot = ResolveGemTabTargetSlot(rootNodes, targetUncutLevel, out targetPos, out foundAnyGrid);
                    if (targetSlot != null || attempt == 1)
                        break;

                    await Coroutine.Sleep(90);
                }

                if (!foundAnyGrid)
                {
                    Log.WarnFormat("[TownVendorAndStashTask] Gem tab UI grid unavailable while withdrawing '{0}' from '{1}'.", rawName, tabDisplayName);
                    return false;
                }

                if (targetSlot == null)
                {
                    Log.WarnFormat("[TownVendorAndStashTask] Could not locate un-dimmed Gem tab slot for '{0}' (keyword='{1}', level={2}).",
                        rawName, keyword, targetUncutLevel);
                    return false;
                }

                int targetLocalId = item.LocalId;
                try
                {
                    LokiPoe.ProcessHookManager.SetKeyState(Keys.ControlKey, -32768);
                    await Coroutine.Sleep(40);
                    await Humanizer.HumanClickLmbAsync(targetPos.X, targetPos.Y, 2);
                    await Coroutine.Sleep(60);
                }
                finally
                {
                    LokiPoe.ProcessHookManager.SetKeyState(Keys.ControlKey, 0);
                    LokiPoe.ProcessHookManager.ClearAllKeyStates();
                }

                await Coroutine.Sleep(220);
                bool stillInStash = LokiPoe.InGameState.StashUi.AllItems?.Any(i => i != null && i.IsValid && i.LocalId == targetLocalId) == true;
                if (stillInStash)
                {
                    Log.WarnFormat("[TownVendorAndStashTask] Ctrl+Click on Gem tab slot ({0},{1}) did not move '{2}' out of stash.",
                        targetPos.X, targetPos.Y, rawName);
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                Log.WarnFormat("[TownVendorAndStashTask] Gem tab Ctrl+Click withdrawal error for '{0}': {1}", rawName, ex.Message);
                return false;
            }
            finally
            {
                try { LokiPoe.InGameState.StashUi.SetHighlightKeyword(string.Empty); } catch { }
            }
        }

        public static List<Item> GetProtectedReforgeIngredients(IEnumerable<Item> bpItems)
        {
            var result = new List<Item>();
            if (bpItems == null)
                return result;

            var valid = bpItems.Where(i => i != null && i.IsValid).ToList();
            if (valid.Count == 0)
                return result;

            bool hasWisdom = WaystoneManager.HasWisdomScroll(valid);
            if (!hasWisdom)
            {
                try
                {
                    if (LokiPoe.IsInGame && string.Equals(LokiPoe.CurrentWorldArea?.Id, "G_Endgame_Town", StringComparison.OrdinalIgnoreCase))
                        hasWisdom = true;
                }
                catch { }
            }

            var (_, targetMaxTier) = AtlasProgressionService.GetTargetTierRange();
            int runnableAtTarget = valid.Count(w =>
                WaystoneManager.CanIdentifyOrUseInMapDevice(w, hasWisdom) &&
                !WaystoneManager.HasLethalModifier(w) &&
                WaystoneManager.GetWaystoneTier(w) == targetMaxTier);
            int runnableTotal = valid.Count(w =>
                WaystoneManager.CanIdentifyOrUseInMapDevice(w, hasWisdom) &&
                !WaystoneManager.HasLethalModifier(w));

            foreach (var grp in valid
                .Where(w => WaystoneManager.IsWaystone(w) && !w.IsCorrupted)
                .GroupBy(WaystoneManager.GetWaystoneTier)
                .Where(g => g.Key >= 1 && g.Key <= 15 && g.Count() >= 3 &&
                            (!ForbiddenRitesSettings.Instance.DrainTier1WaystonesFirst || g.Key != 1))
                .OrderByDescending(g => g.Key))
            {
                int tier = grp.Key;
                var ordered = grp
                    .OrderByDescending(w => WaystoneManager.HasLethalModifier(w) ? 1 : 0)
                    .ThenBy(w => (int)w.Rarity)
                    .ToList();
                int brickedCount = ordered.Count(WaystoneManager.HasLethalModifier);

                if (brickedCount >= 3)
                {
                    result.AddRange(ordered.Where(WaystoneManager.HasLethalModifier).Take(3));
                    break;
                }
                if (tier == 15)
                    continue;
                if ((runnableAtTarget == 0 && tier == targetMaxTier - 1) ||
                    runnableTotal == 0 ||
                    (ordered.Count >= 6 && tier < targetMaxTier))
                {
                    result.AddRange(ordered.Take(3));
                    break;
                }
            }

            var junkTabletGroup = valid
                .Where(t => TabletManager.IsTablet(t) && t.IsIdentified && !t.IsCorrupted)
                .Where(t =>
                {
                    Poe2LootTriageEngine.EvaluatePrecursorTabletScore(t, out _, out _, out bool reforge);
                    return reforge;
                })
                .GroupBy(t => t.Name ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault(g => g.Count() >= 3);

            if (junkTabletGroup != null)
                result.AddRange(junkTabletGroup.Take(3));

            return result;
        }

        private static bool IsSameInventoryItem(Item a, Item b)
        {
            if (object.ReferenceEquals(a, b))
                return true;
            if (a == null || b == null)
                return false;
            if (a.Address != 0 && a.Address == b.Address)
                return true;
            try
            {
                if (LokiPoe.IsInGame)
                {
                    int idA = a.LocalId;
                    int idB = b.LocalId;
                    return idA != 0 && idA == idB;
                }
            }
            catch { }
            return false;
        }

        public static bool ShouldRunEndgameBenchReforge(IEnumerable<Item> bpItems, out string reason)
        {
            reason = string.Empty;
            if (bpItems == null)
                return false;

            var valid = bpItems.Where(i => i != null && i.IsValid).ToList();
            if (valid.Count == 0)
                return false;

            bool hasWisdom = WaystoneManager.HasWisdomScroll(valid);
            var (_, targetMaxTier) = AtlasProgressionService.GetTargetTierRange();

            var nonCorruptedWaystones = valid
                .Where(w => WaystoneManager.IsWaystone(w) && !w.IsCorrupted)
                .ToList();

            int runnableAtTarget = valid.Count(w =>
                WaystoneManager.CanIdentifyOrUseInMapDevice(w, hasWisdom) &&
                !WaystoneManager.HasLethalModifier(w) &&
                WaystoneManager.GetWaystoneTier(w) == targetMaxTier);

            int runnableTotal = valid.Count(w =>
                WaystoneManager.CanIdentifyOrUseInMapDevice(w, hasWisdom) &&
                !WaystoneManager.HasLethalModifier(w));

            foreach (var grp in nonCorruptedWaystones
                .GroupBy(WaystoneManager.GetWaystoneTier)
                .Where(g => g.Key >= 1 && g.Key <= 14 && g.Count() >= 3)
                .OrderByDescending(g => g.Key))
            {
                int tier = grp.Key;
                int brickedCount = grp.Count(WaystoneManager.HasLethalModifier);

                if (brickedCount >= 3)
                {
                    reason = $"3x bricked T{tier} Waystones -> T{tier + 1}";
                    return true;
                }
                if ((runnableAtTarget == 0 && tier == targetMaxTier - 1) || runnableTotal == 0)
                {
                    reason = $"0 runnable at T{targetMaxTier} with {grp.Count()}x T{tier} -> T{tier + 1}";
                    return true;
                }
                if (grp.Count() >= 6 && tier < targetMaxTier)
                {
                    reason = $"{grp.Count()}x surplus T{tier} -> T{tier + 1}";
                    return true;
                }
            }

            var junkTabletGroup = valid
                .Where(t => TabletManager.IsTablet(t) && t.IsIdentified && !t.IsCorrupted)
                .Where(t =>
                {
                    Poe2LootTriageEngine.EvaluatePrecursorTabletScore(t, out _, out _, out bool reforge);
                    return reforge;
                })
                .GroupBy(t => t.Name ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault(g => g.Count() >= 3);

            if (junkTabletGroup != null)
            {
                reason = $"3x low-score '{junkTabletGroup.Key}' Tablets";
                return true;
            }

            return false;
        }

        private static async Task<int> TryBuyBackupWaystonesFromVendorAsync(
            int maxToBuy = 3,
            int minGoldReserve = 5_000,
            int minTierToBuy = 1,
            bool bypassRunnableCap = false)
        {
            if (!LokiPoe.InGameState.NPCBuyWindowUi.IsOpened || LokiPoe.InGameState.IsLeaveHideoutButtonShowing)
                return 0;

            var bpItems = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items
                ?? LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items
                ?? Enumerable.Empty<Item>();
            var bpList = bpItems.Where(i => i != null && i.IsValid).ToList();
            bool hasWisdom = WaystoneManager.HasWisdomScroll(bpList);
            int runnableCount = bpList.Count(w =>
                WaystoneManager.CanIdentifyOrUseInMapDevice(w, allowUnidentified: true) &&
                !WaystoneManager.HasLethalModifier(w));

            if (!bypassRunnableCap && runnableCount >= 1)
                return 0;

            int playerGold = 0;
            try { playerGold = (int)Math.Min((uint)int.MaxValue, LokiPoe.InstanceInfo.PlayerGolds); } catch { }
            if (playerGold <= minGoldReserve)
            {
                Log.WarnFormat("[TownVendorAndStashTask] Skipping Doryani Waystone purchase — Gold ({0}) <= reserve ({1}).",
                    playerGold, minGoldReserve);
                return 0;
            }

            var (_, targetMaxTier) = AtlasProgressionService.GetTargetTierRange();
            int bought = 0;

            try
            {
                var tabCtrl = LokiPoe.InGameState.NPCBuyWindowUi.TabControl;
                int lastTab = Math.Max(0, tabCtrl?.LastTabIndex ?? 0);

                for (int tabIdx = 0; tabIdx <= lastTab && bought < maxToBuy; tabIdx++)
                {
                    if (!LokiPoe.InGameState.NPCBuyWindowUi.IsOpened)
                        break;

                    if (tabCtrl != null && tabCtrl.CurrentTabIndex != tabIdx)
                    {
                        tabCtrl.SwitchToTabMouse(tabIdx);
                        await Coroutine.Sleep(250);
                    }

                    var vendorCtrl = LokiPoe.InGameState.NPCBuyWindowUi.InventoryControl;
                    var stock = vendorCtrl?.Inventory?.Items?
                        .Where(v => WaystoneManager.IsWaystone(v) && !v.IsCorrupted && !WaystoneManager.HasLethalModifier(v) &&
                                    WaystoneManager.GetWaystoneTier(v) >= minTierToBuy)
                        .OrderByDescending(v => WaystoneManager.GetWaystoneTier(v) <= targetMaxTier ? 1 : 0)
                        .ThenByDescending(WaystoneManager.GetWaystoneTier)
                        .ThenByDescending(v => (int)v.Rarity)
                        .ToList();

                    if (vendorCtrl == null || stock == null || stock.Count == 0)
                        continue;

                    foreach (var candidate in stock)
                    {
                        if (bought >= maxToBuy || !LokiPoe.InGameState.NPCBuyWindowUi.IsOpened)
                            break;

                        int wsLocalId = candidate.LocalId;
                        string wsName = candidate.FullName ?? candidate.Name ?? "Waystone";
                        int wsTier = WaystoneManager.GetWaystoneTier(candidate);

                        vendorCtrl.ViewItemsInInventory(
                            (inv, it) => it != null && it.LocalId == wsLocalId,
                            () => LokiPoe.InGameState.NPCBuyWindowUi.IsOpened);
                        await Coroutine.Sleep(160);

                        bool canAfford = true;
                        int goldCost = 0;
                        bool requiresNonGold = false;
                        try
                        {
                            vendorCtrl.GetItemCost(wsLocalId, out var costList, out canAfford);
                            if (costList != null)
                            {
                                foreach (var kvp in costList)
                                {
                                    if (string.Equals(kvp.Key, "Gold", StringComparison.OrdinalIgnoreCase))
                                        goldCost += kvp.Value;
                                    else if (kvp.Value > 0)
                                        requiresNonGold = true;
                                }
                            }
                        }
                        catch { }

                        try { playerGold = (int)Math.Min((uint)int.MaxValue, LokiPoe.InstanceInfo.PlayerGolds); } catch { }
                        if (!canAfford || requiresNonGold || playerGold - goldCost < minGoldReserve)
                            continue;

                        var mainInv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main);
                        if (mainInv != null && !mainInv.CanFitItem(candidate.Size))
                            break;

                        Log.InfoFormat("[TownVendorAndStashTask] Purchasing backup Waystone '{0}' (T{1}, cost={2} Gold, GoldAfter={3}) from vendor...",
                            wsName, wsTier, goldCost, playerGold - goldCost);
                        var fm = vendorCtrl.FastMove(wsLocalId);
                        await Coroutine.Sleep(260);
                        if (fm == FastMoveResult.None)
                            bought++;
                    }
                }
            }
            catch (Exception ex)
            {
                Log.DebugFormat("[TownVendorAndStashTask] Doryani Waystone purchase note: {0}", ex.Message);
            }

            return bought;
        }

        private static bool ShouldReplenishEndgameSuppliesFromStash(IEnumerable<Item> bpItems)
        {
            bool inEndgameHub = LokiPoe.CurrentWorldArea?.IsHideoutArea == true ||
                                string.Equals(LokiPoe.CurrentWorldArea?.Id, "G_Endgame_Town", StringComparison.OrdinalIgnoreCase);
            if (!inEndgameHub)
                return false;

            var list = (bpItems ?? Enumerable.Empty<Item>()).Where(i => i != null && i.IsValid).ToList();
            bool hasWisdom = WaystoneManager.HasWisdomScroll(list);
            int runnableWaystones = list.Count(w =>
                WaystoneManager.CanIdentifyOrUseInMapDevice(w, hasWisdom) &&
                !WaystoneManager.HasLethalModifier(w));
            int distinctTablets = list
                .Where(t => TabletManager.IsTablet(t) && t.IsIdentified)
                .Select(TabletManager.GetTabletTypeKey)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count();

            return !hasWisdom || runnableWaystones < 2 || distinctTablets < TabletManager.MaxBackpackDistinctTablets;
        }

        private async Task TryReplenishEndgameSuppliesFromStashAsync()
        {
            if (!LokiPoe.InGameState.StashUi.IsOpened)
                return;

            bool inEndgameHub = LokiPoe.CurrentWorldArea?.IsHideoutArea == true ||
                                string.Equals(LokiPoe.CurrentWorldArea?.Id, "G_Endgame_Town", StringComparison.OrdinalIgnoreCase);
            if (!inEndgameHub)
                return;

            List<Item> ReadBackpack()
            {
                var raw = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items
                    ?? LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items
                    ?? Enumerable.Empty<Item>();
                return raw.Where(i => i != null && i.IsValid).ToList();
            }

            var bpList = ReadBackpack();
            bool hasWisdom = WaystoneManager.HasWisdomScroll(bpList);
            if (!hasWisdom)
            {
                var currTab = LokiPoe.InstanceInfo.StashTabs?
                    .FirstOrDefault(t => t != null && t.TabType == InventoryTabType.Currency && !string.IsNullOrEmpty(t.DisplayName));
                if (currTab != null)
                {
                    if (!string.Equals(LokiPoe.InGameState.StashUi.StashTabInfo?.DisplayName, currTab.DisplayName, StringComparison.OrdinalIgnoreCase))
                    {
                        LokiPoe.InGameState.StashUi.TabControl?.SwitchToTabMouse(currTab.DisplayName);
                        await Coroutine.Sleep(300);
                    }
                    try
                    {
                        var wisdomCtrl = LokiPoe.InGameState.StashUi.CurrencyTab.GetByName("Scroll of Wisdom");
                        if (wisdomCtrl != null && wisdomCtrl.HasCustomTabOverride && wisdomCtrl.CustomTabItem != null && wisdomCtrl.CustomTabItem.StackCount > 0)
                        {
                            Log.Info("[TownVendorAndStashTask] Withdrawing Scroll of Wisdom stack from Currency Stash Tab for Waystone/item identification...");
                            wisdomCtrl.FastMove();
                            await Coroutine.Sleep(250);
                            hasWisdom = true;
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.DebugFormat("[TownVendorAndStashTask] CurrencyTab Scroll of Wisdom withdraw note: {0}", ex.Message);
                    }
                }

                // Ensure in-map crafting pouch (1 stack each of Strongbox/Essence/Waystone orbs) is stocked from CurrencyTab
                if (AtlasProgressionService.IsEndgameUnlocked() &&
                    LokiPoe.InGameState.StashUi.IsOpened &&
                    currTab != null)
                {
                    var pouchSpecs = new (string Name, int MinStashReserve)[]
                    {
                        ("Orb of Transmutation", 5),
                        ("Orb of Augmentation", 5),
                        ("Orb of Alchemy", 5),
                        ("Regal Orb", 5),
                        ("Exalted Orb", 10),
                        ("Vaal Orb", 5),
                    };
                    var liveBp = ReadBackpack();
                    foreach (var spec in pouchSpecs)
                    {
                        bool hasInBp = liveBp.Any(i => i != null && i.IsValid &&
                            string.Equals(i.Name, spec.Name, StringComparison.OrdinalIgnoreCase) && i.StackCount > 0);
                        if (hasInBp)
                            continue;
                        try
                        {
                            if (currTab != null && !string.Equals(LokiPoe.InGameState.StashUi.TabControl?.CurrentTabName, currTab.DisplayName, StringComparison.OrdinalIgnoreCase))
                            {
                                LokiPoe.InGameState.StashUi.TabControl?.SwitchToTabMouse(currTab.DisplayName);
                                await Coroutine.Sleep(300);
                            }
                            var cCtrl = LokiPoe.InGameState.StashUi.CurrencyTab.GetByName(spec.Name);
                            if (cCtrl != null && cCtrl.HasCustomTabOverride && cCtrl.CustomTabItem != null &&
                                cCtrl.CustomTabItem.StackCount > spec.MinStashReserve)
                            {
                                Log.InfoFormat("[TownVendorAndStashTask] Withdrawing '{0}' stack from CurrencyTab for in-map Strongbox/Essence/Waystone juicing (Stash={1})...",
                                    spec.Name, cCtrl.CustomTabItem.StackCount);
                                cCtrl.FastMove();
                                await Coroutine.Sleep(250);
                            }
                        }
                        catch { }
                    }
                }
            }

            bpList = ReadBackpack();
            hasWisdom = WaystoneManager.HasWisdomScroll(bpList);
            bool canIdInTown = hasWisdom || string.Equals(LokiPoe.CurrentWorldArea?.Id, "G_Endgame_Town", StringComparison.OrdinalIgnoreCase);
            var (minTargetTier, maxTargetTier) = AtlasProgressionService.GetTargetTierRange();

            int CountRunnableWaystones(List<Item> items) => items.Count(w =>
                WaystoneManager.CanIdentifyOrUseInMapDevice(w, canIdInTown) &&
                !WaystoneManager.HasLethalModifier(w));

            HashSet<string> GetBackpackTabletTypes(List<Item> items) => items
                .Where(t => TabletManager.IsTablet(t) && (t.IsIdentified || canIdInTown))
                .Select(TabletManager.GetTabletTypeKey)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            int runnableWaystones = CountRunnableWaystones(bpList);
            bool drainT1 = ForbiddenRitesSettings.Instance.DrainTier1WaystonesFirst;
            bool runHighestAfter = ForbiddenRitesSettings.Instance.RunHighestStashWaystonesAfterDrain;
            int runnableT1 = bpList.Count(w =>
                WaystoneManager.CanIdentifyOrUseInMapDevice(w, canIdInTown) &&
                !WaystoneManager.HasLethalModifier(w) &&
                WaystoneManager.GetWaystoneTier(w) == 1);
            var heldTabletTypes = GetBackpackTabletTypes(bpList);

            // 1. Dedicated StashUi.MapsTab withdrawal (target tier range first, plus 3x lower-tier for 3-to-1 reforge when dry)
            var mapTab = LokiPoe.InstanceInfo.StashTabs?
                .FirstOrDefault(t => t != null && t.TabType == InventoryTabType.Map && !string.IsNullOrEmpty(t.DisplayName));
            if (mapTab != null && (drainT1 ? runnableT1 < 2 : (runHighestAfter || runnableWaystones < 2)))
            {
                try
                {
                if (LokiPoe.InGameState.StashUi.StashTabInfo?.DisplayIndex != mapTab.DisplayIndex)
                {
                    LokiPoe.InGameState.StashUi.TabControl?.SwitchToTabMouse(mapTab.DisplayIndex);
                    await Coroutine.Sleep(320);
                }

                for (int w = 0; w < 8 && !LokiPoe.InGameState.StashUi.MapsTab.IsTierListLoaded; w++)
                    await Coroutine.Sleep(150);

                if (LokiPoe.InGameState.StashUi.MapsTab.IsTierListLoaded)
                {
                    if (drainT1)
                    {
                        int stashT1Count = 0;
                        try { stashT1Count = LokiPoe.InGameState.StashUi.MapsTab.GetMapsCountPerTier(1); } catch { }
                        if (stashT1Count == 0 && runnableT1 == 0)
                        {
                            ForbiddenRitesSettings.Instance.DrainTier1WaystonesFirst = false;
                            ForbiddenRitesSettings.Instance.Save();
                            drainT1 = false;
                            Log.Info("[TownVendorAndStashTask] All Tier 1 Waystones exhausted (0 in backpack, 0 in MapsTab)! Switching to highest-tier Waystones in stash.");
                        }
                    }

                    var tierOrder = new List<int>();
                    if (drainT1)
                    {
                        tierOrder.Add(1);
                    }
                    else if (runHighestAfter)
                    {
                        int highestCap = (AtlasProgressionService.DeathTierStepDownMapsRemaining > 0 && AtlasProgressionService.TemporaryMaxTierCap.HasValue)
                            ? Math.Clamp(AtlasProgressionService.TemporaryMaxTierCap.Value, 1, 16)
                            : 16;
                        int highestStashTier = 0;
                        for (int t = highestCap; t >= 1; t--)
                        {
                            int c = 0;
                            try { c = LokiPoe.InGameState.StashUi.MapsTab.GetMapsCountPerTier(t); } catch { }
                            if (c > 0) { highestStashTier = t; break; }
                        }
                        int bestBpTier = bpList
                            .Where(w => WaystoneManager.CanIdentifyOrUseInMapDevice(w, canIdInTown) &&
                                        !WaystoneManager.HasLethalModifier(w) &&
                                        WaystoneManager.GetWaystoneTier(w) <= highestCap)
                            .Select(WaystoneManager.GetWaystoneTier)
                            .DefaultIfEmpty(0)
                            .Max();
                        if (runnableWaystones < 2 || bestBpTier < highestStashTier)
                        {
                            for (int t = highestCap; t >= 1; t--)
                                tierOrder.Add(t);
                            if (highestCap < 16 && highestStashTier == 0 && runnableWaystones == 0)
                            {
                                for (int t = 16; t > highestCap; t--)
                                    tierOrder.Add(t);
                            }
                        }
                    }
                    else
                    {
                        for (int t = maxTargetTier; t >= minTargetTier; t--)
                            if (t >= 1 && t <= 16) tierOrder.Add(t);
                        for (int t = 16; t >= 1; t--)
                            if (!tierOrder.Contains(t)) tierOrder.Add(t);
                    }

                    foreach (int tier in tierOrder)
                    {
                        int curNeeded = drainT1 ? (2 - runnableT1) : (runHighestAfter && runnableWaystones >= 2 ? 1 : (2 - runnableWaystones));
                        if (curNeeded <= 0 || !LokiPoe.InGameState.StashUi.IsOpened)
                            break;

                        int countInTier = 0;
                        try { countInTier = LokiPoe.InGameState.StashUi.MapsTab.GetMapsCountPerTier(tier); } catch { }
                        if (countInTier <= 0)
                            continue;

                        var selRes = LokiPoe.InGameState.StashUi.MapsTab.SelectTier(tier);
                        if (selRes != LokiPoe.InGameState.StashUi.MapsTab.SelectTierResult.None &&
                            LokiPoe.InGameState.StashUi.MapsTab.SelectedTier != tier)
                        {
                            await Coroutine.Sleep(180);
                            LokiPoe.InGameState.StashUi.MapsTab.SelectTier(tier);
                        }

                        MapStashPage readyPage = null;
                        for (int p = 0; p < 8; p++)
                        {
                            try
                            {
                                var pg = LokiPoe.InGameState.StashUi.MapsTab.ReadCurrentPage();
                                if (pg != null && pg.State == MapStashPageState.Ready && pg.Tier == tier)
                                {
                                    readyPage = pg;
                                    break;
                                }
                            }
                            catch { }
                            await Coroutine.Sleep(150);
                        }

                        if (readyPage == null && LokiPoe.InGameState.StashUi.MapsTab.SelectedTier != tier)
                            continue;

                        var pageCtrl = readyPage?.InventoryControl ?? LokiPoe.InGameState.StashUi.MapsTab.InventoryControl;
                        var pageItems = (readyPage?.Items ?? pageCtrl?.Inventory?.Items)?
                            .Where(i => i != null && i.IsValid && WaystoneManager.IsWaystone(i) && WaystoneManager.GetWaystoneTier(i) == tier)
                            .ToList();

                        if (pageCtrl == null || pageItems == null || pageItems.Count == 0)
                            continue;

                        var runnableInTier = pageItems
                            .Where(w => WaystoneManager.CanIdentifyOrUseInMapDevice(w, canIdInTown) && !WaystoneManager.HasLethalModifier(w))
                            .OrderByDescending(w => WaystoneManager.CanUseDirectlyInMapDevice(w) ? 1 : 0)
                            .ThenByDescending(w => (int)w.Rarity)
                            .Take(curNeeded)
                            .ToList();

                        foreach (var ws in runnableInTier)
                        {
                            Log.InfoFormat("[TownVendorAndStashTask] Withdrawing Waystone '{0}' (T{1}) from StashUi.MapsTab...",
                                ws.FullName ?? ws.Name, tier);
                            pageCtrl.FastMove(ws.LocalId);
                            await Coroutine.Sleep(220);
                            runnableWaystones++;
                            if (tier == 1) runnableT1++;
                            if (!ws.IsIdentified && !hasWisdom)
                                _identifiedAtHoodedOneThisVisit = false;
                _hoodedIdAttemptsThisVisit = 0;
                        }
                        if (runHighestAfter && runnableInTier.Count > 0 && !drainT1)
                            break;
                    }

                    // If 0 runnable Waystones exist at maxTargetTier (or 0 total), top up backpack to 3x non-corrupted from maxTargetTier - 1 (or any <=14 tier when dry) for 3-to-1 Reforge!
                    bpList = ReadBackpack();
                    runnableWaystones = CountRunnableWaystones(bpList);
                    bool hasAtTarget = bpList.Any(w => WaystoneManager.CanIdentifyOrUseInMapDevice(w, canIdInTown) &&
                                                       !WaystoneManager.HasLethalModifier(w) &&
                                                       WaystoneManager.GetWaystoneTier(w) == maxTargetTier);
                    if (!drainT1)
                    {
                        var candidateReforgeTiers = new List<int>();
                        if ((!hasAtTarget && maxTargetTier >= 2) || runnableWaystones == 0)
                        {
                            if (maxTargetTier >= 2 && !candidateReforgeTiers.Contains(Math.Min(14, maxTargetTier - 1)))
                                candidateReforgeTiers.Add(Math.Min(14, maxTargetTier - 1));
                            if (runnableWaystones == 0)
                            {
                                for (int rt = 14; rt >= 1; rt--)
                                    if (!candidateReforgeTiers.Contains(rt)) candidateReforgeTiers.Add(rt);
                            }
                        }

                        foreach (int reforgeSourceTier in candidateReforgeTiers)
                        {
                            bool requireBrickedOnly = reforgeSourceTier == 15;
                            int heldAtTier = bpList.Count(w =>
                                WaystoneManager.IsWaystone(w) && !w.IsCorrupted &&
                                WaystoneManager.GetWaystoneTier(w) == reforgeSourceTier &&
                                (!requireBrickedOnly || WaystoneManager.HasLethalModifier(w)));
                            int needFromStash = 3 - heldAtTier;
                            if (needFromStash <= 0)
                                break;

                            int srcCount = 0;
                            try { srcCount = LokiPoe.InGameState.StashUi.MapsTab.GetMapsCountPerTier(reforgeSourceTier); } catch { }
                            if (heldAtTier + srcCount < 3 || srcCount < needFromStash)
                                continue;

                            var selRes = LokiPoe.InGameState.StashUi.MapsTab.SelectTier(reforgeSourceTier);
                            if (selRes != LokiPoe.InGameState.StashUi.MapsTab.SelectTierResult.None &&
                                LokiPoe.InGameState.StashUi.MapsTab.SelectedTier != reforgeSourceTier)
                            {
                                await Coroutine.Sleep(180);
                                LokiPoe.InGameState.StashUi.MapsTab.SelectTier(reforgeSourceTier);
                            }

                            MapStashPage reforgePage = null;
                            for (int p = 0; p < 8; p++)
                            {
                                try
                                {
                                    var pg = LokiPoe.InGameState.StashUi.MapsTab.ReadCurrentPage();
                                    if (pg != null && pg.State == MapStashPageState.Ready && pg.Tier == reforgeSourceTier)
                                    {
                                        reforgePage = pg;
                                        break;
                                    }
                                }
                                catch { }
                                await Coroutine.Sleep(150);
                            }

                            if (reforgePage == null && LokiPoe.InGameState.StashUi.MapsTab.SelectedTier != reforgeSourceTier)
                                continue;

                            var pageCtrl = reforgePage?.InventoryControl ?? LokiPoe.InGameState.StashUi.MapsTab.InventoryControl;
                            var pullForReforge = (reforgePage?.Items ?? pageCtrl?.Inventory?.Items)?
                                .Where(w => WaystoneManager.IsWaystone(w) && !w.IsCorrupted &&
                                            WaystoneManager.GetWaystoneTier(w) == reforgeSourceTier &&
                                            (!requireBrickedOnly || WaystoneManager.HasLethalModifier(w)))
                                .OrderByDescending(w => WaystoneManager.HasLethalModifier(w) ? 1 : 0)
                                .ThenBy(w => (int)w.Rarity)
                                .Take(needFromStash)
                                .ToList();

                            if (pageCtrl != null && pullForReforge != null && pullForReforge.Count == needFromStash)
                            {
                                int resultTier = reforgeSourceTier == 15 ? 15 : reforgeSourceTier + 1;
                                Log.InfoFormat("[TownVendorAndStashTask] Withdrawing {0}x T{1} Waystone(s) (held={2}) from MapsTab for 3-to-1 reforge to T{3}...",
                                    needFromStash, reforgeSourceTier, heldAtTier, resultTier);
                                foreach (var w in pullForReforge)
                                {
                                    pageCtrl.FastMove(w.LocalId);
                                    await Coroutine.Sleep(200);
                                    if (!w.IsIdentified && !hasWisdom)
                                        _identifiedAtHoodedOneThisVisit = false;
                _hoodedIdAttemptsThisVisit = 0;
                                }
                                break;
                            }
                        }
                    }
                }
                }
                catch (Exception ex)
                {
                    Log.DebugFormat("[TownVendorAndStashTask] StashUi.MapsTab inspection skipped (falling back to Quad/Normal/Premium tabs): {0}", ex.Message);
                }
            }

            // 2. Dedicated StashUi.FragmentTab.Tablets withdrawal (up to 4 distinct-type Precursor Tablets)
            bpList = ReadBackpack();
            heldTabletTypes = GetBackpackTabletTypes(bpList);
            var fragTab = LokiPoe.InstanceInfo.StashTabs?
                .FirstOrDefault(t => t != null && t.TabType == InventoryTabType.Fragment && !string.IsNullOrEmpty(t.DisplayName));
            if (fragTab != null && heldTabletTypes.Count < TabletManager.MaxBackpackDistinctTablets)
            {
                try
                {
                if (LokiPoe.InGameState.StashUi.StashTabInfo?.DisplayIndex != fragTab.DisplayIndex)
                {
                    LokiPoe.InGameState.StashUi.TabControl?.SwitchToTabMouse(fragTab.DisplayIndex);
                    for (int sw = 0; sw < 6; sw++)
                    {
                        await Coroutine.Sleep(100);
                        if (LokiPoe.InGameState.StashUi.StashTabInfo?.DisplayIndex == fragTab.DisplayIndex)
                            break;
                    }
                    await Coroutine.Sleep(150);
                }

                // Ensure FragmentTab is on the Tablets sub-panel before querying subcategory counters
                FragmentStashPage initialFragPage = null;
                for (int ir = 0; ir < 4; ir++)
                {
                    try
                    {
                        initialFragPage = LokiPoe.InGameState.StashUi.FragmentTab.ReadCurrentPage();
                        if (initialFragPage != null && initialFragPage.State == FragmentStashPageState.Ready)
                            break;
                    }
                    catch { }
                    await Coroutine.Sleep(100);
                }

                if (initialFragPage == null ||
                    initialFragPage.Category != LokiPoe.InGameState.StashUi.FragmentTab.FragmentTabCategory.Tablets)
                {
                    try
                    {
                        LokiPoe.InGameState.StashUi.FragmentTab.Tablets.SelectSubCategory(
                            LokiPoe.InGameState.StashUi.FragmentTab.Tablets.TabletEnum.TabletsPrecursor);
                        await Coroutine.Sleep(200);
                    }
                    catch { }
                }

                var orderedCategories = ForbiddenRitesSettings.Instance.PrioritizeDeliriumDecanterUnlock
                    ? new[]
                    {
                        LokiPoe.InGameState.StashUi.FragmentTab.Tablets.TabletEnum.TabletsDelirium,
                        LokiPoe.InGameState.StashUi.FragmentTab.Tablets.TabletEnum.TabletsBoss,
                        LokiPoe.InGameState.StashUi.FragmentTab.Tablets.TabletEnum.TabletsPrecursor,
                        LokiPoe.InGameState.StashUi.FragmentTab.Tablets.TabletEnum.TabletsBreach,
                        LokiPoe.InGameState.StashUi.FragmentTab.Tablets.TabletEnum.TabletsRitual,
                        LokiPoe.InGameState.StashUi.FragmentTab.Tablets.TabletEnum.TabletsExpedition,
                        LokiPoe.InGameState.StashUi.FragmentTab.Tablets.TabletEnum.TabletsAbyss,
                        LokiPoe.InGameState.StashUi.FragmentTab.Tablets.TabletEnum.TabletsIncursion,
                        LokiPoe.InGameState.StashUi.FragmentTab.Tablets.TabletEnum.TabletsUnique
                    }
                    : new[]
                    {
                        LokiPoe.InGameState.StashUi.FragmentTab.Tablets.TabletEnum.TabletsBoss,
                        LokiPoe.InGameState.StashUi.FragmentTab.Tablets.TabletEnum.TabletsPrecursor,
                        LokiPoe.InGameState.StashUi.FragmentTab.Tablets.TabletEnum.TabletsBreach,
                        LokiPoe.InGameState.StashUi.FragmentTab.Tablets.TabletEnum.TabletsRitual,
                        LokiPoe.InGameState.StashUi.FragmentTab.Tablets.TabletEnum.TabletsExpedition,
                        LokiPoe.InGameState.StashUi.FragmentTab.Tablets.TabletEnum.TabletsDelirium,
                        LokiPoe.InGameState.StashUi.FragmentTab.Tablets.TabletEnum.TabletsAbyss,
                        LokiPoe.InGameState.StashUi.FragmentTab.Tablets.TabletEnum.TabletsIncursion,
                        LokiPoe.InGameState.StashUi.FragmentTab.Tablets.TabletEnum.TabletsUnique
                    };

                foreach (var cat in orderedCategories)
                {
                    if (heldTabletTypes.Count >= TabletManager.MaxBackpackDistinctTablets || !LokiPoe.InGameState.StashUi.IsOpened)
                        break;

                    int subCount = 0;
                    try { subCount = LokiPoe.InGameState.StashUi.FragmentTab.Tablets.GetCountPerSubCategory(cat); } catch { }
                    if (subCount <= 0)
                        continue;

                    bool selectedCat = false;
                    try
                    {
                        selectedCat = LokiPoe.InGameState.StashUi.FragmentTab.Tablets.SelectSubCategory(cat);
                        if (!selectedCat && LokiPoe.InGameState.StashUi.FragmentTab.Tablets.SelectedSubCategory() != cat)
                        {
                            await Coroutine.Sleep(150);
                            selectedCat = LokiPoe.InGameState.StashUi.FragmentTab.Tablets.SelectSubCategory(cat);
                        }
                    }
                    catch { continue; }

                    if (!selectedCat && LokiPoe.InGameState.StashUi.FragmentTab.Tablets.SelectedSubCategory() != cat)
                        continue;

                    FragmentStashPage fragReadyPage = null;
                    for (int fp = 0; fp < 8; fp++)
                    {
                        await Coroutine.Sleep(120);
                        try
                        {
                            var fpg = LokiPoe.InGameState.StashUi.FragmentTab.ReadCurrentPage();
                            if (fpg != null &&
                                fpg.State == FragmentStashPageState.Ready &&
                                (string.IsNullOrEmpty(fpg.SubCategory) ||
                                 string.Equals(fpg.SubCategory, cat.ToString(), StringComparison.OrdinalIgnoreCase)))
                            {
                                fragReadyPage = fpg;
                                break;
                            }
                        }
                        catch { }
                    }

                    int pageCount = Math.Max(1, Math.Min(6, fragReadyPage?.PageCount ?? 1));
                    for (int pageIdx = 0; pageIdx < pageCount; pageIdx++)
                    {
                        if (heldTabletTypes.Count >= TabletManager.MaxBackpackDistinctTablets || !LokiPoe.InGameState.StashUi.IsOpened)
                            break;

                        FragmentStashPage pageView = pageIdx == (fragReadyPage?.PageIndex ?? 0) ? fragReadyPage : null;
                        if (pageIdx > 0)
                        {
                            try
                            {
                                LokiPoe.InGameState.StashUi.FragmentTab.Tablets.TabControl?.SwitchToTabMouse(pageIdx);
                                for (int pw = 0; pw < 6; pw++)
                                {
                                    await Coroutine.Sleep(120);
                                    var fpg = LokiPoe.InGameState.StashUi.FragmentTab.ReadCurrentPage();
                                    if (fpg != null &&
                                        fpg.State == FragmentStashPageState.Ready &&
                                        fpg.PageIndex == pageIdx &&
                                        (string.IsNullOrEmpty(fpg.SubCategory) ||
                                         string.Equals(fpg.SubCategory, cat.ToString(), StringComparison.OrdinalIgnoreCase)))
                                    {
                                        pageView = fpg;
                                        break;
                                    }
                                }
                            }
                            catch { }
                        }

                        var tabCtrl = pageView?.InventoryControl ?? LokiPoe.InGameState.StashUi.FragmentTab.Tablets.InventoryControl;
                        var candidates = (pageView?.Items ?? tabCtrl?.Inventory?.Items)
                            ?.Where(t => TabletManager.IsTablet(t) && (t.IsIdentified || canIdInTown))
                            .Where(t => !heldTabletTypes.Contains(TabletManager.GetTabletTypeKey(t)))
                            .OrderByDescending(t => t.IsIdentified ? 1 : 0)
                            .ThenBy(TabletManager.GetRemainingUses)
                            .ThenByDescending(t => (int)t.Rarity)
                            .ToList();

                        if (tabCtrl == null || candidates == null || candidates.Count == 0)
                            continue;

                        foreach (var bestTab in candidates)
                        {
                            if (heldTabletTypes.Count >= TabletManager.MaxBackpackDistinctTablets || !LokiPoe.InGameState.StashUi.IsOpened)
                                break;

                            string tKey = TabletManager.GetTabletTypeKey(bestTab);
                            if (!heldTabletTypes.Add(tKey))
                                continue;

                            Log.InfoFormat("[TownVendorAndStashTask] Withdrawing Precursor Tablet '{0}' ({1}, page {2}/{3}) from StashUi.FragmentTab.Tablets...",
                                bestTab.FullName ?? bestTab.Name, cat, pageIdx + 1, pageCount);
                            tabCtrl.FastMove(bestTab.LocalId);
                            await Coroutine.Sleep(220);
                            if (!bestTab.IsIdentified && !hasWisdom)
                                _identifiedAtHoodedOneThisVisit = false;
                _hoodedIdAttemptsThisVisit = 0;
                        }
                    }
                }
                }
                catch (Exception ex)
                {
                    Log.DebugFormat("[TownVendorAndStashTask] StashUi.FragmentTab inspection skipped (falling back to Quad/Normal/Premium tabs): {0}", ex.Message);
                }
            }

            // 2b. Boss/Pinnacle Key 1st-completion withdrawal (independent of tablet count)
            try
            {
                if (LokiPoe.InGameState.StashUi.IsOpened && fragTab != null)
                {
                    bpList = ReadBackpack();
                    bool farmDupes = ForbiddenRitesSettings.Instance.FarmDuplicateBossKeys;
                    var bossKeyChecks = new (string KeyName, bool QuestActive)[]
                    {
                        ("An Audience with the King",
                            AtlasProgressionService.HasActiveEndgameQuest("RitualLeagueBoss") ||
                            AtlasProgressionService.HasActiveEndgameQuest("EndgameLeagueRitual")),
                        ("Breachstone",
                            AtlasProgressionService.HasActiveEndgameQuest("EndgameLeagueBreach")),
                        ("Simulacrum",
                            AtlasProgressionService.HasActiveEndgameQuest("EndgameLeagueDelirium"))
                    };

                    bool anyBossKeyNeeded = bossKeyChecks.Any(c =>
                    {
                        if (_bossKeyWithdrawCooldownUntilUtc.TryGetValue(c.KeyName, out var untilUtc) && DateTime.UtcNow < untilUtc)
                            return false;
                        bool alreadyHeld = bpList.Any(i => i != null && i.IsValid &&
                            string.Equals(i.Name, c.KeyName, StringComparison.OrdinalIgnoreCase));
                        return ShouldWithdrawBossKey(c.KeyName, c.QuestActive, farmDupes, alreadyHeld);
                    });

                    if (anyBossKeyNeeded)
                    {
                        if (LokiPoe.InGameState.StashUi.StashTabInfo?.DisplayIndex != fragTab.DisplayIndex)
                        {
                            LokiPoe.InGameState.StashUi.TabControl?.SwitchToTabMouse(fragTab.DisplayIndex);
                            await Coroutine.Sleep(260);
                        }

                        foreach (var (keyName, questActive) in bossKeyChecks)
                        {
                            if (_bossKeyWithdrawCooldownUntilUtc.TryGetValue(keyName, out var untilUtc) && DateTime.UtcNow < untilUtc)
                                continue;
                            bool alreadyHeld = bpList.Any(i => i != null && i.IsValid &&
                                string.Equals(i.Name, keyName, StringComparison.OrdinalIgnoreCase));
                            if (!ShouldWithdrawBossKey(keyName, questActive, farmDupes, alreadyHeld))
                                continue;

                            var keyCtrl = LokiPoe.InGameState.StashUi.FragmentTab.GetByName(keyName);
                            var keyItem = keyCtrl?.Inventory?.Items?.FirstOrDefault(i => i != null && i.IsValid);
                            if (keyItem != null && keyItem.StackCount > 0)
                            {
                                Log.InfoFormat("[TownVendorAndStashTask] Withdrawing Boss Key '{0}' from FragmentTab (QuestActive={1}, FarmDupes={2})...",
                                    keyName, questActive, farmDupes);
                                keyCtrl.FastMove(keyItem.LocalId);
                                await Coroutine.Sleep(260);
                                var postBp = ReadBackpack();
                                if (!postBp.Any(i => i != null && i.IsValid && string.Equals(i.Name, keyName, StringComparison.OrdinalIgnoreCase)))
                                {
                                    keyCtrl.FastMove();
                                    await Coroutine.Sleep(260);
                                    postBp = ReadBackpack();
                                    if (!postBp.Any(i => i != null && i.IsValid && string.Equals(i.Name, keyName, StringComparison.OrdinalIgnoreCase)))
                                    {
                                        _bossKeyWithdrawCooldownUntilUtc[keyName] = DateTime.UtcNow.AddMinutes(10);
                                    }
                                }
                            }
                            else
                            {
                                _bossKeyWithdrawCooldownUntilUtc[keyName] = DateTime.UtcNow.AddMinutes(10);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.DebugFormat("[TownVendorAndStashTask] Boss key withdrawal note: {0}", ex.Message);
            }

            // 3. Fallback scan of Normal/Quad/Premium tabs when still missing supplies (bypassing 10m lockout if 0 tablets held & unchecked since deposit)
            bpList = ReadBackpack();
            hasWisdom = WaystoneManager.HasWisdomScroll(bpList);
            runnableWaystones = CountRunnableWaystones(bpList);
            heldTabletTypes = GetBackpackTabletTypes(bpList);

            bool needFallbackScan = runnableWaystones < 2 || !hasWisdom || heldTabletTypes.Count < TabletManager.MaxBackpackDistinctTablets;
            bool needTabletFallbackCheck = heldTabletTypes.Count == 0 && !_normalQuadTabsCheckedForTabletsSinceDeposit;
            bool fallbackCooldownReady = !_fallbackSupplyScanCooldownSw.IsRunning ||
                                         _fallbackSupplyScanCooldownSw.Elapsed.TotalMinutes >= 10.0;
            if (needFallbackScan && (runnableWaystones == 0 || needTabletFallbackCheck || fallbackCooldownReady))
            {
                _fallbackSupplyScanCooldownSw.Restart();
                _normalQuadTabsCheckedForTabletsSinceDeposit = true;
                var normalOrQuadTabs = LokiPoe.InstanceInfo.StashTabs?
                    .Where(t => t != null && !string.IsNullOrEmpty(t.DisplayName) &&
                                (t.TabType == InventoryTabType.Quad ||
                                 t.TabType == InventoryTabType.Normal ||
                                 t.TabType == InventoryTabType.Premium))
                    .OrderByDescending(t => string.Equals(t.DisplayName.Trim(), "CRAFT", StringComparison.OrdinalIgnoreCase) ||
                                            string.Equals(t.DisplayName.Trim(), "DUMP", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                    .ThenByDescending(t => string.Equals(t.DisplayName.Trim(), "CRAFT", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                    .ToList();

                if (normalOrQuadTabs != null)
                {
                    foreach (var tab in normalOrQuadTabs)
                    {
                        if (runnableWaystones >= 2 && hasWisdom && heldTabletTypes.Count >= TabletManager.MaxBackpackDistinctTablets)
                            break;

                if (!string.Equals(LokiPoe.InGameState.StashUi.StashTabInfo?.DisplayName, tab.DisplayName, StringComparison.OrdinalIgnoreCase))
                {
                    LokiPoe.InGameState.StashUi.TabControl?.SwitchToTabMouse(tab.DisplayName);
                    await Coroutine.Sleep(280);
                }

                List<Item> tabItems = null;
                try
                {
                    tabItems = LokiPoe.InGameState.StashUi.InventoryControl?.Inventory?.Items?
                        .Where(i => i != null && i.IsValid)
                        .ToList();
                }
                catch { }

                if (tabItems == null || tabItems.Count == 0)
                    continue;

                if (!hasWisdom)
                {
                    var scroll = tabItems.FirstOrDefault(i => string.Equals(i.Name, "Scroll of Wisdom", StringComparison.OrdinalIgnoreCase));
                    if (scroll != null)
                    {
                        Log.InfoFormat("[TownVendorAndStashTask] Withdrawing Scroll of Wisdom from stash tab '{0}'...", tab.DisplayName);
                        LokiPoe.InGameState.StashUi.InventoryControl?.FastMove(scroll.LocalId);
                        await Coroutine.Sleep(220);
                        hasWisdom = true;
                    }
                }

                if (runnableWaystones < 2)
                {
                    var pullWs = tabItems
                        .Where(w => WaystoneManager.CanIdentifyOrUseInMapDevice(w, canIdInTown) &&
                                    !WaystoneManager.HasLethalModifier(w))
                        .OrderByDescending(w =>
                        {
                            int t = WaystoneManager.GetWaystoneTier(w);
                            return (t >= minTargetTier && t <= maxTargetTier) ? 1 : 0;
                        })
                        .ThenByDescending(WaystoneManager.GetWaystoneTier)
                        .ThenByDescending(w => WaystoneManager.CanUseDirectlyInMapDevice(w) ? 1 : 0)
                        .ThenByDescending(w => (int)w.Rarity)
                        .Take(2 - runnableWaystones)
                        .ToList();

                    foreach (var ws in pullWs)
                    {
                        Log.InfoFormat("[TownVendorAndStashTask] Withdrawing Waystone '{0}' (T{1}) from stash tab '{2}' for Endgame mapping...",
                            ws.FullName ?? ws.Name, WaystoneManager.GetWaystoneTier(ws), tab.DisplayName);
                        LokiPoe.InGameState.StashUi.InventoryControl?.FastMove(ws.LocalId);
                        await Coroutine.Sleep(220);
                        runnableWaystones++;
                        if (!ws.IsIdentified && !hasWisdom)
                            _identifiedAtHoodedOneThisVisit = false;
                _hoodedIdAttemptsThisVisit = 0;
                    }

                    // If still 0 runnable Waystones (or missing target-tier Waystone while >=2), top up backpack to 3x non-corrupted same-tier (<=14) Waystones for 3-to-1 reforge
                    bpList = ReadBackpack();
                    bool hasAtTargetInTabLoop = bpList.Any(w =>
                        WaystoneManager.CanIdentifyOrUseInMapDevice(w, canIdInTown) &&
                        !WaystoneManager.HasLethalModifier(w) &&
                        WaystoneManager.GetWaystoneTier(w) == maxTargetTier);
                    if (runnableWaystones == 0 || (!hasAtTargetInTabLoop && maxTargetTier >= 2))
                    {
                        int desiredReforgeTier = maxTargetTier >= 2 ? Math.Min(14, maxTargetTier - 1) : 1;
                        var candidateGroups = tabItems
                            .Where(w => WaystoneManager.IsWaystone(w) && !w.IsCorrupted)
                            .GroupBy(WaystoneManager.GetWaystoneTier)
                            .Where(g => g.Key >= 1 && g.Key <= 14 && (runnableWaystones == 0 || g.Key == desiredReforgeTier))
                            .OrderByDescending(g => g.Key == desiredReforgeTier ? 1 : 0)
                            .ThenByDescending(g => g.Key);

                        foreach (var grp in candidateGroups)
                        {
                            int heldAtGrpTier = bpList.Count(w =>
                                WaystoneManager.IsWaystone(w) && !w.IsCorrupted && WaystoneManager.GetWaystoneTier(w) == grp.Key);
                            int need = 3 - heldAtGrpTier;
                            if (need <= 0)
                                break;
                            if (heldAtGrpTier + grp.Count() < 3)
                                continue;

                            var reforgePull = grp
                                .OrderByDescending(w => WaystoneManager.HasLethalModifier(w) ? 1 : 0)
                                .ThenBy(w => (int)w.Rarity)
                                .Take(need)
                                .ToList();

                            Log.InfoFormat("[TownVendorAndStashTask] Withdrawing {0}x T{1} Waystone(s) (held={2}) from '{3}' for 3-to-1 Reforge...",
                                reforgePull.Count, grp.Key, heldAtGrpTier, tab.DisplayName);
                            foreach (var rw in reforgePull)
                            {
                                LokiPoe.InGameState.StashUi.InventoryControl?.FastMove(rw.LocalId);
                                await Coroutine.Sleep(200);
                                if (!rw.IsIdentified && !hasWisdom)
                                    _identifiedAtHoodedOneThisVisit = false;
                _hoodedIdAttemptsThisVisit = 0;
                            }
                            break;
                        }
                    }
                }

                if (heldTabletTypes.Count < TabletManager.MaxBackpackDistinctTablets)
                {
                    bool prioritizeDelirium = ForbiddenRitesSettings.Instance.PrioritizeDeliriumDecanterUnlock;
                    var tabPulls = tabItems
                        .Where(t => TabletManager.IsTablet(t) && (t.IsIdentified || canIdInTown))
                        .OrderByDescending(t => prioritizeDelirium &&
                                                string.Equals(TabletManager.GetTabletTypeKey(t), "Delirium", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                        .ThenByDescending(t => t.IsIdentified ? 1 : 0)
                        .ThenBy(TabletManager.GetRemainingUses)
                        .ThenByDescending(t => (int)t.Rarity)
                        .ToList();

                    foreach (var tb in tabPulls)
                    {
                        if (heldTabletTypes.Count >= TabletManager.MaxBackpackDistinctTablets)
                            break;
                        string key = TabletManager.GetTabletTypeKey(tb);
                        if (!heldTabletTypes.Add(key))
                            continue;

                        Log.InfoFormat("[TownVendorAndStashTask] Withdrawing Precursor Tablet '{0}' from stash tab '{1}'...",
                            tb.FullName ?? tb.Name, tab.DisplayName);
                        LokiPoe.InGameState.StashUi.InventoryControl?.FastMove(tb.LocalId);
                        await Coroutine.Sleep(220);
                        if (!tb.IsIdentified && !hasWisdom)
                            _identifiedAtHoodedOneThisVisit = false;
                _hoodedIdAttemptsThisVisit = 0;
                    }
                }
            }
                }
            }

            await CraftBackpackWaystonesAndTabletsAtStashAsync();
        }

        private static async Task CraftBackpackWaystonesAndTabletsAtStashAsync()
        {
            if (!LokiPoe.IsInGame || !LokiPoe.InGameState.StashUi.IsOpened || !LokiPoe.InGameState.InventoryUi.IsOpened)
                return;

            var mainCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
            var rawBp = mainCtrl?.Inventory?.Items?.Where(i => i != null && i.IsValid).ToList();
            if (rawBp == null || rawBp.Count == 0)
                return;

            var wsTargets = rawBp
                .Where(w => WaystoneManager.IsWaystone(w) &&
                            w.IsIdentified &&
                            !w.IsCorrupted &&
                            !WaystoneManager.HasLethalModifier(w))
                .Where(w =>
                {
                    int tier = WaystoneManager.GetWaystoneTier(w);
                    int mods = w.Affixes?.Count() ?? 0;
                    if (w.Rarity == Rarity.Normal) return true;
                    if (w.Rarity == Rarity.Magic) return mods < 2 || tier >= 4;
                    if (w.Rarity == Rarity.Rare) return tier >= 6 && mods < 5;
                    return false;
                })
                .Select(w => w.LocationTopLeft)
                .ToList();

            var tabTargets = rawBp
                .Where(t => TabletManager.IsTablet(t) &&
                            t.IsIdentified &&
                            !t.IsCorrupted &&
                            (t.Rarity == Rarity.Normal || (t.Rarity == Rarity.Magic && (t.Affixes?.Count() ?? 0) < 2)))
                .Select(t => t.LocationTopLeft)
                .ToList();

            if (wsTargets.Count == 0 && tabTargets.Count == 0)
                return;

            var currTab = LokiPoe.InstanceInfo.StashTabs?
                .FirstOrDefault(t => t != null && t.TabType == InventoryTabType.Currency);
            if (currTab == null)
                return;

            if (LokiPoe.InGameState.StashUi.StashTabInfo?.DisplayIndex != currTab.DisplayIndex)
            {
                LokiPoe.InGameState.StashUi.TabControl?.SwitchToTabMouse(currTab.DisplayIndex);
                await Coroutine.Sleep(320);
            }

            if (LokiPoe.InGameState.StashUi.StashTabInfo?.TabType != InventoryTabType.Currency)
                return;

            async Task ClearCursorAsync()
            {
                if (LokiPoe.InGameState.CursorItemOverlay.IsOpened)
                {
                    LokiPoe.Input.SimulateKeyEvent(System.Windows.Forms.Keys.Escape, true, false, false);
                    await Coroutine.Sleep(100);
                }
                if (LokiPoe.InGameState.CursorItemOverlay.Item != null)
                {
                    mainCtrl.PlaceCursorInto();
                    await Coroutine.Sleep(150);
                }
            }

            int GetCurrencyCount(string currencyName)
            {
                try
                {
                    var ctrl = LokiPoe.InGameState.StashUi.CurrencyTab.GetByName(currencyName);
                    if (ctrl != null && ctrl.HasCustomTabOverride && ctrl.CustomTabItem != null)
                        return ctrl.CustomTabItem.StackCount;
                }
                catch { }
                return 0;
            }

            async Task<bool> TryApplyCurrencyFromTabAsync(string currencyName, int minReserve, int targetLocalId)
            {
                if (!LokiPoe.InGameState.StashUi.IsOpened ||
                    LokiPoe.InGameState.StashUi.StashTabInfo?.TabType != InventoryTabType.Currency)
                    return false;
                var currencyCtrl = LokiPoe.InGameState.StashUi.CurrencyTab.GetByName(currencyName);
                if (currencyCtrl == null || !currencyCtrl.HasCustomTabOverride ||
                    currencyCtrl.CustomTabItem == null || currencyCtrl.CustomTabItem.StackCount <= minReserve)
                    return false;

                await ClearCursorAsync();
                currencyCtrl.UseItem();
                await Coroutine.Sleep(150);
                mainCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main ?? mainCtrl;
                mainCtrl?.ApplyCursorTo(targetLocalId);
                await Coroutine.Sleep(240);
                await ClearCursorAsync();
                return true;
            }

            Item FindByPos(Vector2i pos) => mainCtrl?.Inventory?.FindItemByPos(pos);

            // Roll Waystones from CurrencyTab
            foreach (var pos in wsTargets)
            {
                var ws = FindByPos(pos);
                if (ws == null || !WaystoneManager.IsWaystone(ws) || !ws.IsIdentified || ws.IsCorrupted || WaystoneManager.HasLethalModifier(ws))
                    continue;

                int tier = WaystoneManager.GetWaystoneTier(ws);
                if (ws.Rarity == Rarity.Normal)
                {
                    bool rolledAlch = tier >= 4 && await TryApplyCurrencyFromTabAsync("Orb of Alchemy", 5, ws.LocalId);
                    if (rolledAlch)
                    {
                        Log.InfoFormat("[TownVendorAndStashTask] Upgraded T{0} Waystone at {1} with Stash CurrencyTab Orb of Alchemy.", tier, pos);
                    }
                    else if (await TryApplyCurrencyFromTabAsync("Orb of Transmutation", 5, ws.LocalId))
                    {
                        Log.InfoFormat("[TownVendorAndStashTask] Upgraded T{0} Waystone at {1} with Stash CurrencyTab Orb of Transmutation.", tier, pos);
                    }
                    ws = FindByPos(pos);
                    if (ws == null || ws.IsCorrupted || WaystoneManager.HasLethalModifier(ws))
                        goto HandlePostRollWs;
                }

                if (ws.Rarity == Rarity.Magic)
                {
                    if ((ws.Affixes?.Count() ?? 0) < 2)
                    {
                        if (await TryApplyCurrencyFromTabAsync("Orb of Augmentation", 5, ws.LocalId))
                            Log.InfoFormat("[TownVendorAndStashTask] Augmented T{0} Magic Waystone at {1} from Stash CurrencyTab.", tier, pos);
                        ws = FindByPos(pos);
                        if (ws == null || ws.IsCorrupted || WaystoneManager.HasLethalModifier(ws))
                            goto HandlePostRollWs;
                    }

                    if (tier >= 4 && ws.Rarity == Rarity.Magic && !WaystoneManager.HasLethalModifier(ws))
                    {
                        if (await TryApplyCurrencyFromTabAsync("Regal Orb", 5, ws.LocalId))
                            Log.InfoFormat("[TownVendorAndStashTask] Regaled T{0} Waystone at {1} to Rare from Stash CurrencyTab.", tier, pos);
                        ws = FindByPos(pos);
                    }
                }

                if (ws != null && ws.Rarity == Rarity.Rare && tier >= 6 && !ws.IsCorrupted && !WaystoneManager.HasLethalModifier(ws))
                {
                    int maxSlams = tier >= 14 ? 3 : 2;
                    int slams = 0;
                    while (slams < maxSlams && (ws.Affixes?.Count() ?? 0) < 6 && GetCurrencyCount("Exalted Orb") > 60)
                    {
                        if (!await TryApplyCurrencyFromTabAsync("Exalted Orb", 60, ws.LocalId))
                            break;
                        slams++;
                        Log.InfoFormat("[TownVendorAndStashTask] Exalted T{0} Rare Waystone at {1} (slam #{2}) from Stash CurrencyTab.", tier, pos, slams);
                        ws = FindByPos(pos);
                        if (ws == null || ws.IsCorrupted || WaystoneManager.HasLethalModifier(ws))
                            break;
                    }
                }

            HandlePostRollWs:
                ws = FindByPos(pos);
                if (ws != null && WaystoneManager.HasLethalModifier(ws))
                {
                    Log.WarnFormat("[TownVendorAndStashTask] Rolled Waystone '{0}' (T{1}) hit a lethal modifier; stashing away to prevent running it.",
                        ws.FullName ?? ws.Name, tier);
                    mainCtrl.FastMove(ws.LocalId);
                    await Coroutine.Sleep(220);
                }
            }

            // Roll Precursor Tablets to 2-mod Magic from CurrencyTab
            foreach (var pos in tabTargets)
            {
                var tb = FindByPos(pos);
                if (tb == null || !TabletManager.IsTablet(tb) || !tb.IsIdentified || tb.IsCorrupted)
                    continue;

                if (tb.Rarity == Rarity.Normal)
                {
                    if (await TryApplyCurrencyFromTabAsync("Orb of Transmutation", 5, tb.LocalId))
                        Log.InfoFormat("[TownVendorAndStashTask] Upgraded Precursor Tablet '{0}' with Stash CurrencyTab Orb of Transmutation.", tb.FullName ?? tb.Name);
                    tb = FindByPos(pos);
                }

                if (tb != null && tb.Rarity == Rarity.Magic && (tb.Affixes?.Count() ?? 0) < 2)
                {
                    if (await TryApplyCurrencyFromTabAsync("Orb of Augmentation", 5, tb.LocalId))
                        Log.InfoFormat("[TownVendorAndStashTask] Augmented Precursor Tablet '{0}' from Stash CurrencyTab.", tb.FullName ?? tb.Name);
                }
            }

            // Withdraw Liquid Emotions (Envy when low on T15s, else Guilt/Greed/Paranoia) + Vaal Orbs for T14+ 6-mod Waystones;
            // if no Liquid Emotions are available, Vaal-corrupt directly from CurrencyTab.
            var finalBpAfterRoll = mainCtrl.Inventory?.Items?
                .Where(i => i != null && i.IsValid)
                .ToList() ?? new List<Item>();
            var t14PlusNeedInstil = finalBpAfterRoll
                .Where(w => WaystoneManager.IsWaystone(w) && w.IsIdentified && !w.IsCorrupted &&
                            !WaystoneManager.HasLethalModifier(w) &&
                            WaystoneManager.GetWaystoneTier(w) >= 14 &&
                            (w.Affixes?.Count() ?? 0) >= 6 &&
                            !WaystoneManager.IsInstilled(w))
                .ToList();

            if (t14PlusNeedInstil.Count > 0)
            {
                int t15Count = finalBpAfterRoll.Count(w =>
                    WaystoneManager.IsWaystone(w) &&
                    WaystoneManager.GetWaystoneTier(w) >= 15 &&
                    !WaystoneManager.HasLethalModifier(w));

                bool hasEmotionInBp = finalBpAfterRoll.Any(i => IsWaystoneInstilEmotionName(i.FullName ?? i.Name));
                if (!hasEmotionInBp)
                    hasEmotionInBp = await TryWithdrawLiquidEmotionForWaystonesAsync(t15Count);

                if (hasEmotionInBp)
                {
                    // Ensure >=4 Vaal Orbs in backpack so MapDeviceTask Vaal-corrupts after InstillingUi runs
                    int bpVaals = finalBpAfterRoll
                        .Where(i => string.Equals(i.Name, "Vaal Orb", StringComparison.OrdinalIgnoreCase))
                        .Sum(i => Math.Max(1, i.StackCount));
                    if (bpVaals < 4 && GetCurrencyCount("Vaal Orb") > 10)
                    {
                        if (LokiPoe.InGameState.StashUi.StashTabInfo?.TabType != InventoryTabType.Currency)
                        {
                            LokiPoe.InGameState.StashUi.TabControl?.SwitchToTabMouse(currTab.DisplayIndex);
                            await Coroutine.Sleep(260);
                        }
                        var vaalCtrl = LokiPoe.InGameState.StashUi.CurrencyTab.GetByName("Vaal Orb");
                        var vaalItem = vaalCtrl?.CustomTabItem;
                        if (vaalCtrl != null && vaalItem != null)
                        {
                            int pull = Math.Min(4 - bpVaals, vaalItem.StackCount);
                            for (int p = 0; p < pull; p++)
                            {
                                vaalCtrl.FastMove();
                                await Coroutine.Sleep(160);
                            }
                            Log.InfoFormat("[TownVendorAndStashTask] Withdrew {0}x Vaal Orb for post-instil T14+ Waystone corruption.", pull);
                        }
                    }
                }
                else if (GetCurrencyCount("Vaal Orb") > 10)
                {
                    int runnableT14PlusCount = finalBpAfterRoll.Count(w =>
                        WaystoneManager.CanIdentifyOrUseInMapDevice(w, true) &&
                        !WaystoneManager.HasLethalModifier(w) &&
                        WaystoneManager.GetWaystoneTier(w) >= 14);
                    foreach (var ws in t14PlusNeedInstil)
                    {
                        int tier = WaystoneManager.GetWaystoneTier(ws);
                        bool canVaalThis = (tier == 14 && runnableT14PlusCount >= 2) || (tier >= 15 && t15Count >= 4);
                        if (canVaalThis && await TryApplyCurrencyFromTabAsync("Vaal Orb", 10, ws.LocalId))
                            Log.InfoFormat("[TownVendorAndStashTask] Vaal-corrupted 6-mod T{0} Rare Waystone '{1}' from Stash CurrencyTab.",
                                tier, ws.FullName ?? ws.Name);
                    }
                }
            }
        }

        private static bool IsWaystoneInstilEmotionName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return false;
            return name.Contains("Liquid Envy", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Liquid Guilt", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Liquid Greed", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Liquid Paranoia", StringComparison.OrdinalIgnoreCase);
        }

        private static async Task<bool> TryWithdrawLiquidEmotionForWaystonesAsync(int t15Count)
        {
            try
            {
                var delTab = LokiPoe.InstanceInfo.StashTabs?
                    .FirstOrDefault(t => t != null && t.TabType == InventoryTabType.Delirium && !string.IsNullOrEmpty(t.DisplayName));
                if (delTab == null || !LokiPoe.InGameState.StashUi.IsOpened)
                    return false;

                if (LokiPoe.InGameState.StashUi.StashTabInfo?.DisplayIndex != delTab.DisplayIndex)
                {
                    LokiPoe.InGameState.StashUi.TabControl?.SwitchToTabMouse(delTab.DisplayIndex);
                    await Coroutine.Sleep(280);
                }

                string[] priority = t15Count < 4
                    ? new[] { "Liquid Envy", "Diluted Liquid Guilt", "Diluted Liquid Greed", "Liquid Paranoia" }
                    : new[] { "Diluted Liquid Guilt", "Diluted Liquid Greed", "Liquid Paranoia", "Liquid Envy" };

                foreach (string emoName in priority)
                {
                    InventoryControlWrapper emoCtrl = null;
                    try { emoCtrl = LokiPoe.InGameState.StashUi.DeliriumTab.GetByName(emoName); } catch { }
                    var emoItem = emoCtrl?.CustomTabItem;
                    if (emoCtrl == null || emoItem == null || emoItem.StackCount < 1)
                        continue;

                    int toWithdraw = Math.Min(3, emoItem.StackCount);
                    for (int i = 0; i < toWithdraw; i++)
                    {
                        emoCtrl.FastMove();
                        await Coroutine.Sleep(160);
                    }
                    Log.InfoFormat("[TownVendorAndStashTask] Withdrew {0}x '{1}' from DeliriumTab for T14+ Waystone instilling (T15Count={2}).",
                        toWithdraw, emoName, t15Count);
                    return true;
                }
            }
            catch (Exception ex)
            {
                Log.DebugFormat("[TownVendorAndStashTask] DeliriumTab emotion withdraw skipped: {0}", ex.Message);
            }
            return false;
        }

        private static async Task<bool> TryInstilWaystonesInHideoutAsync()
        {
            var invItems = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items
                ?? LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items;
            if (invItems == null)
                return false;

            var ws = invItems
                .Where(w => WaystoneManager.IsWaystone(w) && w.IsIdentified && !w.IsCorrupted &&
                            !WaystoneManager.HasLethalModifier(w) &&
                            WaystoneManager.GetWaystoneTier(w) >= 14 &&
                            (w.Affixes?.Count() ?? 0) >= 6 &&
                            !WaystoneManager.IsInstilled(w))
                .OrderByDescending(WaystoneManager.GetWaystoneTier)
                .FirstOrDefault();
            if (ws == null)
                return false;

            var emo = invItems.FirstOrDefault(i => i != null && i.IsValid && IsWaystoneInstilEmotionName(i.FullName ?? i.Name));
            if (emo == null)
                return false;

            if (!LokiPoe.InGameState.InventoryUi.IsOpened)
            {
                LokiPoe.Input.SimulateKeyEvent(LokiPoe.Input.Binding.open_inventory_panel, true, false, false);
                await Coroutine.Sleep(240);
            }

            var mainCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
            if (mainCtrl == null || !LokiPoe.InGameState.InventoryUi.IsOpened)
                return false;

            if (!LokiPoe.InGameState.InstillingUi.IsOpened)
            {
                var useRes = mainCtrl.UseItem(emo.LocalId);
                Log.InfoFormat("[TownVendorAndStashTask] Opening InstillingUi with '{0}' (LocalId={1}) -> {2}.",
                    emo.FullName ?? emo.Name, emo.LocalId, useRes);
                for (int w = 0; w < 8 && !LokiPoe.InGameState.InstillingUi.IsOpened; w++)
                    await Coroutine.Sleep(100);
            }

            if (!LokiPoe.InGameState.InstillingUi.IsOpened)
            {
                Log.InfoFormat("[TownVendorAndStashTask] InstillingUi did not open; attempting direct ApplyCursorTo('{0}' -> '{1}')...",
                    emo.FullName ?? emo.Name, ws.FullName ?? ws.Name);
                bool appliedAny = false;
                for (int layer = 0; layer < 3; layer++)
                {
                    var curEmo = mainCtrl.Inventory?.Items?
                        .FirstOrDefault(i => i != null && i.IsValid && IsWaystoneInstilEmotionName(i.FullName ?? i.Name));
                    var curWs = mainCtrl.Inventory?.Items?
                        .FirstOrDefault(i => i != null && i.IsValid && i.LocalId == ws.LocalId);
                    if (curEmo == null || curWs == null || curWs.IsCorrupted)
                        break;

                    if (layer > 0)
                    {
                        var u = mainCtrl.UseItem(curEmo.LocalId);
                        await Coroutine.Sleep(180);
                        if (u != UseItemResult.None)
                            break;
                    }

                    var applyRes = mainCtrl.ApplyCursorTo(curWs.LocalId);
                    await Coroutine.Sleep(240);
                    Log.InfoFormat("[TownVendorAndStashTask] ApplyCursorTo('{0}' -> '{1}', layer {2}/3) -> {3}.",
                        curEmo.FullName ?? curEmo.Name, curWs.FullName ?? curWs.Name, layer + 1, applyRes);
                    if (applyRes != ApplyCursorResult.None)
                        break;
                    appliedAny = true;
                }

                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.InventoryUi.IsOpened, 200, 1, "TownVendorAndStashTask.InstilDirectClose");
                return appliedAny;
            }

            bool instilled = false;
            try
            {
                if (LokiPoe.InGameState.InstillingUi.InventoryControl_Main?.Inventory?.Items?.Any() != true)
                {
                    mainCtrl.FastMove(ws.LocalId);
                    await Coroutine.Sleep(240);
                }

                for (int slot = 0; slot < 3; slot++)
                {
                    var nextEmo = mainCtrl.Inventory?.Items?
                        .FirstOrDefault(i => i != null && i.IsValid && IsWaystoneInstilEmotionName(i.FullName ?? i.Name));
                    if (nextEmo == null)
                        break;
                    mainCtrl.FastMove(nextEmo.LocalId);
                    await Coroutine.Sleep(180);
                }

                string modErr = LokiPoe.InGameState.InstillingUi.ModError ?? string.Empty;
                string modTitle = LokiPoe.InGameState.InstillingUi.ModTitle ?? string.Empty;
                if (string.IsNullOrEmpty(modErr))
                {
                    var res = LokiPoe.InGameState.InstillingUi.Instil();
                    Log.InfoFormat("[TownVendorAndStashTask] Instilled T{0} Waystone '{1}' with '{2}' -> {3}.",
                        WaystoneManager.GetWaystoneTier(ws), ws.FullName ?? ws.Name, emo.FullName ?? emo.Name, res);
                    await Coroutine.Sleep(320);
                    instilled = res == LokiPoe.InGameState.InstilResult.None;
                }
                else
                {
                    Log.WarnFormat("[TownVendorAndStashTask] InstillingUi ModError for Waystone: '{0}' (Title='{1}').", modErr, modTitle);
                }

                var slottedWs = LokiPoe.InGameState.InstillingUi.InventoryControl_Main?.Inventory?.Items?.FirstOrDefault();
                if (slottedWs != null)
                {
                    LokiPoe.InGameState.InstillingUi.InventoryControl_Main.FastMove(slottedWs.LocalId);
                    await Coroutine.Sleep(200);
                }
                for (int s = 1; s <= 4; s++)
                {
                    try { LokiPoe.InGameState.InstillingUi.FastRemoveDistilledEmotion(s); } catch { }
                }
            }
            finally
            {
                await UiEscapeGuard.SafeCloseUiAsync(
                    () => LokiPoe.InGameState.InstillingUi.IsOpened || LokiPoe.InGameState.InventoryUi.IsOpened,
                    250, 2, "TownVendorAndStashTask.InstilClose");
            }

            return instilled;
        }

        public static bool ShouldWithdrawBossKey(
            string keyName,
            bool hasActiveQuestForKey,
            bool farmDuplicateBossKeys,
            bool alreadyInBackpack)
        {
            if (string.IsNullOrWhiteSpace(keyName) || alreadyInBackpack)
                return false;
            return hasActiveQuestForKey || farmDuplicateBossKeys;
        }

        private static async Task AuditSimulacrumProgressInStashAsync()
        {
            if (!LokiPoe.IsInGame || !LokiPoe.InGameState.StashUi.IsOpened)
                return;

            int totalSplinters = 0;
            int totalSimulacrums = 0;
            var countedLocalIds = new HashSet<int>();
            bool foundInSpecializedTab = false;

            void CountSimulacrumItem(Item it)
            {
                if (it == null || !it.IsValid)
                    return;
                if (it.LocalId != 0 && !countedLocalIds.Add(it.LocalId))
                    return;

                string itemName = (it.FullName ?? it.Name ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(itemName))
                    return;

                int stack = Math.Max(1, it.StackCount);
                if (itemName.Contains("Simulacrum Splinter", StringComparison.OrdinalIgnoreCase))
                    totalSplinters += stack;
                else if (string.Equals(itemName, "Simulacrum", StringComparison.OrdinalIgnoreCase))
                    totalSimulacrums += stack;
            }

            void CountWrapper(InventoryControlWrapper ctrl)
            {
                if (ctrl == null)
                    return;
                try
                {
                    if (ctrl.HasCustomTabOverride)
                    {
                        var ci = ctrl.CustomTabItem;
                        if (ci != null && ci.IsValid)
                            CountSimulacrumItem(ci);
                    }
                }
                catch { }
                try
                {
                    var items = ctrl.Inventory?.Items;
                    if (items != null)
                    {
                        foreach (var it in items)
                            CountSimulacrumItem(it);
                    }
                }
                catch { }
            }

            try
            {
                var bpItems = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items
                           ?? LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items;
                if (bpItems != null)
                {
                    foreach (var it in bpItems)
                        CountSimulacrumItem(it);
                }
            }
            catch { }

            try
            {
                var delTab = LokiPoe.InstanceInfo.StashTabs?
                    .FirstOrDefault(t => t != null && t.TabType == InventoryTabType.Delirium && !string.IsNullOrEmpty(t.DisplayName));
                if (delTab != null)
                {
                    if (LokiPoe.InGameState.StashUi.StashTabInfo?.DisplayIndex != delTab.DisplayIndex)
                    {
                        LokiPoe.InGameState.StashUi.TabControl?.SwitchToTabMouse(delTab.DisplayIndex);
                        await Coroutine.Sleep(260);
                    }

                    int beforeIds = countedLocalIds.Count;
                    try { CountWrapper(LokiPoe.InGameState.StashUi.DeliriumTab.GetByName("Simulacrum Splinter")); } catch { }
                    try { CountWrapper(LokiPoe.InGameState.StashUi.DeliriumTab.GetByName("Simulacrum")); } catch { }
                    try
                    {
                        var allCtrls = LokiPoe.InGameState.StashUi.DeliriumTab.All;
                        if (allCtrls != null)
                        {
                            foreach (var ctrl in allCtrls)
                                CountWrapper(ctrl);
                        }
                    }
                    catch { }

                    if (countedLocalIds.Count > beforeIds)
                        foundInSpecializedTab = true;
                }
            }
            catch { }

            if (!foundInSpecializedTab && LokiPoe.InGameState.StashUi.IsOpened)
            {
                try
                {
                    var fragTab = LokiPoe.InstanceInfo.StashTabs?
                        .FirstOrDefault(t => t != null && t.TabType == InventoryTabType.Fragment && !string.IsNullOrEmpty(t.DisplayName));
                    if (fragTab != null)
                    {
                        if (LokiPoe.InGameState.StashUi.StashTabInfo?.DisplayIndex != fragTab.DisplayIndex)
                        {
                            LokiPoe.InGameState.StashUi.TabControl?.SwitchToTabMouse(fragTab.DisplayIndex);
                            await Coroutine.Sleep(260);
                        }

                        int beforeIds = countedLocalIds.Count;
                        try { CountWrapper(LokiPoe.InGameState.StashUi.FragmentTab.GetByName("Simulacrum Splinter")); } catch { }
                        try { CountWrapper(LokiPoe.InGameState.StashUi.FragmentTab.GetByName("Simulacrum")); } catch { }
                        try
                        {
                            var fragItems = LokiPoe.InGameState.StashUi.InventoryControl?.Inventory?.Items;
                            if (fragItems != null)
                            {
                                foreach (var it in fragItems)
                                    CountSimulacrumItem(it);
                            }
                        }
                        catch { }

                        if (countedLocalIds.Count > beforeIds)
                            foundInSpecializedTab = true;
                    }
                }
                catch { }
            }

            if (!foundInSpecializedTab && LokiPoe.InGameState.StashUi.IsOpened)
            {
                try
                {
                    var allStash = LokiPoe.InGameState.StashUi.AllItems;
                    if (allStash != null)
                    {
                        foreach (var it in allStash)
                            CountSimulacrumItem(it);
                    }
                }
                catch { }
            }

            AtlasProgressionService.UpdateSimulacrumProgress(totalSplinters, totalSimulacrums, "Stash+Backpack");
        }

        public static bool ShouldStashItem(Item item)
        {
            if (item == null || !item.IsValid) return false;
            string cls = item.Class ?? string.Empty;
            string name = item.FullName ?? item.Name ?? string.Empty;
            string meta = item.Metadata ?? string.Empty;

            // Keep 1 stack of Wisdom Scrolls and Strongbox/Waystone-crafting orbs in inventory; stash any extra stacks
            string[] reservedStackNames =
            {
                "Scroll of Wisdom",
                "Orb of Transmutation",
                "Orb of Augmentation",
                "Regal Orb",
                "Orb of Alchemy",
                "Exalted Orb",
                "Vaal Orb"
            };
            foreach (var reservedName in reservedStackNames)
            {
                if (name.Contains(reservedName, StringComparison.OrdinalIgnoreCase))
                {
                    var invItems = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items
                                ?? LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items;
                    var keepStack = invItems?
                        .Where(i => i != null && i.IsValid && (i.FullName ?? i.Name ?? string.Empty).Contains(reservedName, StringComparison.OrdinalIgnoreCase))
                        .OrderByDescending(i => i.StackCount)
                        .ThenBy(i => i.LocalId)
                        .FirstOrDefault();
                    return keepStack != null && keepStack.LocalId != item.LocalId;
                }
            }

            // Never stash active Quest items or permanent quest reward consumables
            if (cls.Contains("Quest", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("Quest", StringComparison.OrdinalIgnoreCase) ||
                AutoIdentifyAndEquipTask.IsPermanentQuestConsumable(item))
            {
                return false;
            }

            // Stash Uncut Gems that cannot create a missing preferred skill or upgrade an existing one right now
            if (cls.Contains("Uncut", StringComparison.OrdinalIgnoreCase) || name.Contains("Uncut", StringComparison.OrdinalIgnoreCase))
                return EngraveUncutGemTask.IsUncutGemUnusable(item.LocalId);

            // Cut Skill/Support/Spirit Gems: stash non-build gems (e.g., Ignite I), already-socketed gems, duplicates, or failed-to-socket gems
            bool isCutGem = (cls.Contains("Gem", StringComparison.OrdinalIgnoreCase) ||
                             meta.Contains("/Gems/", StringComparison.OrdinalIgnoreCase)) &&
                            !cls.Contains("Uncut", StringComparison.OrdinalIgnoreCase);
            if (isCutGem)
            {
                bool isPreferredBuildGem =
                    EngraveUncutGemTask.CoreLichActiveSkills.Any(s => name.Contains(s, StringComparison.OrdinalIgnoreCase)) ||
                    EngraveUncutGemTask.PreferredSpiritSkills.Any(s => name.Contains(s, StringComparison.OrdinalIgnoreCase)) ||
                    EngraveUncutGemTask.PreferredSupportSkills.Any(s => name.Contains(s, StringComparison.OrdinalIgnoreCase));

                if (!isPreferredBuildGem)
                    return true;

                if (EngraveUncutGemTask.IsCutGemFailedToSocket(name))
                    return true;

                var socketed = EngraveUncutGemTask.GetSocketedGemNames();
                bool hasCoreChaosNow = socketed.Any(n => n.Contains("Contagion", StringComparison.OrdinalIgnoreCase)) &&
                                       socketed.Any(n => n.Contains("Essence Drain", StringComparison.OrdinalIgnoreCase));
                if (hasCoreChaosNow && (name.Contains("Spark", StringComparison.OrdinalIgnoreCase) ||
                                        name.Contains("Fireball", StringComparison.OrdinalIgnoreCase) ||
                                        name.Contains("Bone Blast", StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }

                if (cls.Contains("Active Skill Gem", StringComparison.OrdinalIgnoreCase) &&
                    EngraveUncutGemTask.IsGemAlreadySocketed(name))
                {
                    return true;
                }

                var invItems = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items
                            ?? LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items;
                var firstMatch = invItems?.FirstOrDefault(i => i != null &&
                    string.Equals(i.FullName ?? i.Name, name, StringComparison.OrdinalIgnoreCase));
                if (firstMatch != null && firstMatch.LocalId != item.LocalId)
                    return true;

                return false;
            }

            // Always stash Uniques (if not equipped as an upgrade) — let Tablets/Waystones use their own backpack cap rules below
            if (item.Rarity == Rarity.Unique &&
                !TabletManager.IsTablet(item) &&
                !WaystoneManager.IsWaystone(item))
                return true;

            // Stash Unidentified-Premium Unique Jewels & Items (Voices, Megalomaniac, From Nothing, etc.) UNIDENTIFIED!
            if (Poe2LootTriageEngine.IsStashUnidUnique(item) ||
                Poe2LootTriageEngine.IsExoticOrChanceBase(item) ||
                Poe2LootTriageEngine.IsHighValueSpecialDrop(name, cls, meta))
            {
                return true;
            }

            // Priority 3A: RitualRollRanges Unique Roll-Percentile Scorer â€” always stash near-perfect (85%+) Identified Uniques!
            if (item.Rarity == Rarity.Unique && item.IsIdentified)
            {
                double rollPct = Poe2LootTriageEngine.CalculateUniqueRollQualityPercent(item, out bool isNearPerfect, out _);
                if (isNearPerfect || rollPct >= 85.0)
                    return true;
            }

            // Stash other stackable currencies (Transmutation, Augmentation, Regal, Exalted, Gold, etc.)
            if (cls.Contains("Currency", StringComparison.OrdinalIgnoreCase) && !name.Contains("Wisdom", StringComparison.OrdinalIgnoreCase))
                return true;

            // In Endgame, always keep up to 2 best runnable Waystones and up to 4 identified distinct-type Precursor Tablets in backpack, stashing all others!
            bool endgameUnlocked = SafeIsHideoutOrEndgameUnlocked();
            if (endgameUnlocked)
            {
                var bpList = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items
                    ?? LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items;
                if (bpList != null)
                {
                    if (_protectReforgeIngredientsInStash &&
                        (WaystoneManager.IsWaystone(item) || TabletManager.IsTablet(item)))
                    {
                        var protectedReforge = GetProtectedReforgeIngredients(bpList);
                        if (protectedReforge.Any(p => IsSameInventoryItem(p, item)))
                            return false;
                    }

                    if (WaystoneManager.IsWaystone(item) &&
                        !WaystoneManager.HasLethalModifier(item))
                    {
                        var (minTier, maxTier) = AtlasProgressionService.GetTargetTierRange();
                        var keepWaystones = bpList
                            .Where(w => WaystoneManager.CanIdentifyOrUseInMapDevice(w, allowUnidentified: true) &&
                                        !WaystoneManager.HasLethalModifier(w))
                            .OrderByDescending(w => WaystoneManager.CanUseDirectlyInMapDevice(w) ? 1 : 0)
                            .ThenByDescending(w =>
                            {
                                int t = WaystoneManager.GetWaystoneTier(w);
                                return (t >= minTier && t <= maxTier) ? 1 : 0;
                            })
                            .ThenByDescending(WaystoneManager.GetWaystoneTier)
                            .ThenByDescending(w => (int)w.Rarity)
                            .ThenBy(w => w.LocalId)
                            .Take(2)
                            .ToList();
                        if (keepWaystones.Any(k => IsSameInventoryItem(k, item)))
                            return false;
                    }
                    else if (TabletManager.IsTablet(item) && item.IsIdentified)
                    {
                        var keepTablets = TabletManager.SelectTabletsForRun(
                            bpList,
                            AtlasProgressionService.CurrentPhase,
                            TabletManager.MaxBackpackDistinctTablets,
                            activeLeagueQuest: ForbiddenRitesSettings.Instance.PrioritizeDeliriumDecanterUnlock ? "Delirium" : null);
                        if (keepTablets.Any(k => IsSameInventoryItem(k, item)))
                            return false;
                    }
                }
            }

            // Stash socketables, runes, gems, waystones, tablets, jewels, relics.
            // Never leave excess Waystones or Tablets un-stashed in [Main] when Map/Fragment/Quad/Normal/Premium tabs exist!
            bool hasStashTabForMapsOrTablets = false;
            try
            {
                if (LokiPoe.IsInGame)
                {
                    hasStashTabForMapsOrTablets = LokiPoe.InstanceInfo.StashTabs?.Any(t =>
                        t != null && (t.TabType == InventoryTabType.Map ||
                                      t.TabType == InventoryTabType.Fragment ||
                                      t.TabType == InventoryTabType.Quad ||
                                      t.TabType == InventoryTabType.Normal ||
                                      t.TabType == InventoryTabType.Premium)) == true;
                }
            }
            catch { }

            if (!WaystoneManager.IsWaystone(item) &&
                !(TabletManager.IsTablet(item) && hasStashTabForMapsOrTablets) &&
                IsOverStockCap(item))
            {
                return false;
            }

            if (cls.Contains("Socketable", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Talisman", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Talisman", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("Talisman", StringComparison.OrdinalIgnoreCase) ||
                (cls.Contains("Charm", StringComparison.OrdinalIgnoreCase) &&
                 (item.Rarity == Rarity.Unique || name.Contains("Golden Charm", StringComparison.OrdinalIgnoreCase) || name.Contains("Rite of Passage", StringComparison.OrdinalIgnoreCase))) ||
                WaystoneManager.IsWaystone(item) ||
                TabletManager.IsTablet(item) ||
                cls.Contains("Relic", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Jewel", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Rune", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Logbook", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Ultimatum", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Barya", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // Stash valuable Uniques and high-score identified Rares (KeepValuableGearOrUnique)
            // USER RULE: During leveling, if an item is not an immediate upgrade, DO NOT stash regular magic/rare gear â€” vendor it for Gold!
            // Only stash actual Uniques, Exotics, Keys, or high-score Endgame rare keepers (leaving immediate self-upgrades in backpack for AutoIdentifyAndEquipTask).
            if (IsPendingWitchGearUpgrade(item))
                return false;

            if (Poe2AutoCraftingEngine.IsHighIlvlChaseCraftingBase(item, ForbiddenRitesSettings.Instance))
                return true;

            if (item.Rarity == Rarity.Unique || (endgameUnlocked && item.IsIdentified && (item.Rarity == Rarity.Rare || item.Rarity == Rarity.Magic)))
            {
                var disp = Poe2LootTriageEngine.ClassifyBackpackItem(item, ForbiddenRitesSettings.Instance);
                if (disp == ItemTriageDisposition.KeepValuableGearOrUnique || disp == ItemTriageDisposition.CraftableCandidate)
                    return true;
            }

            // Also stash 0-RNG Flux-rescuable Rares at Lv 20+ before Endgame if AutoCrafting preserved them from Doryani/Town Vendor
            if (item.Rarity == Rarity.Rare && item.IsIdentified &&
                Poe2LootTriageEngine.ClassifyBackpackItem(item, ForbiddenRitesSettings.Instance) == ItemTriageDisposition.CraftableCandidate)
            {
                return true;
            }

            return false;
        }

        private static bool SafeIsHideoutOrEndgameUnlocked()
        {
            try
            {
                if (AtlasProgressionService.IsEndgameUnlocked())
                    return true;
                return LokiPoe.IsInGame && LokiPoe.CurrentWorldArea?.IsHideoutArea == true;
            }
            catch
            {
                return false;
            }
        }

        private static bool IsPendingWitchGearUpgrade(Item item)
        {
            if (item == null || !item.IsValid || !item.IsIdentified)
                return false;
            try
            {
                if (AutoIdentifyAndEquipTask.HasFailedEquipAttempt(item.LocalId) ||
                    !AutoIdentifyAndEquipTask.IsWitchEquipItem(item) ||
                    !item.FitsEquipRequirements)
                {
                    return false;
                }

                var targetControl = AutoIdentifyAndEquipTask.GetTargetEquipmentControl(item, out string slotName);
                if (targetControl?.Inventory == null)
                    return false;

                var equippedItems = targetControl.Inventory.Items;
                Item equipped = (equippedItems != null && equippedItems.Count > 0) ? equippedItems.FirstOrDefault() : null;
                var check = Poe2LootTriageEngine.EvaluateUpgradeWithConstraints(item, equipped, slotName);
                return check.IsValidUpgrade &&
                       check.PassedAttributeFloor &&
                       check.PassedSpiritConstraint &&
                       check.PassedResistanceCapFloor;
            }
            catch
            {
                return false;
            }
        }

        // LocalIds of waystones/tablets judged over the stock cap while StashUi was open (stash counts are
        // only readable then). Checked again in ShouldVendorItem after the stash is closed.
        private static readonly HashSet<int> OverStockCapItemIds = new HashSet<int>();
        private static readonly string[] TabletTypeKeywords =
            { "Irradiated", "Breach", "Delirium", "Expedition", "Ritual", "Overseer", "Abyss", "Temple" };

        /// <summary>
        /// True when a waystone (tiers 1-10 only; high tiers are never capped) or a tablet of one of the
        /// 8 types exceeds its configured stock cap. Counts include the item itself, hence the strict '>'.
        /// </summary>
        public static bool IsOverStockCap(Item item)
        {
            if (item == null || !item.IsValid || !ForbiddenRitesSettings.Instance.AutoVendorOverlimitWaystonesAndTablets)
                return false;
            if (ForbiddenRitesSettings.Instance.DrainTier1WaystonesFirst &&
                WaystoneManager.IsWaystone(item) &&
                WaystoneManager.GetWaystoneTier(item) == 1)
            {
                return false;
            }
            try
            {
                if (OverStockCapItemIds.Contains(item.LocalId))
                    return true;
            }
            catch { }
            try
            {
                if (!LokiPoe.IsInGame || !LokiPoe.InGameState.StashUi.IsOpened)
                    return false;
            }
            catch
            {
                return false;
            }

            string name = item.FullName ?? item.Name ?? string.Empty;
            string cls = item.Class ?? string.Empty;
            bool over = false;

            if (WaystoneManager.IsWaystone(item))
            {
                // Waystones are never vendored (they are stashed into MapsTab or 3-to-1 reforged).
                over = false;
            }
            else if (TabletManager.IsTablet(item))
            {
                string type = TabletTypeKeywords.FirstOrDefault(k => name.Contains(k, StringComparison.OrdinalIgnoreCase));
                if (type != null)
                    over = Poe2LootTriageEngine.CountTabletsInStashAndBackpack(type) > ForbiddenRitesSettings.Instance.MaxTabletStockPerType;
            }

            if (over)
                OverStockCapItemIds.Add(item.LocalId);
            return over;
        }

        /// <summary>
        /// Scans all top-level Quad, Premium, and Normal stash tabs (e.g. DUMP, CRAFT, general tabs)
        /// while StashUi is open and withdraws up to 10 obsolete items per Hideout visit so the
        /// vendor pass immediately sells them to Doryani for Gold.
        /// Never touches specialized tabs (Currency, Map, Fragment, Unique, Gem, Essence, Breach, etc.).
        /// </summary>
        private static async Task<(int Pulled, bool MoreRemaining)> TryWithdrawDumpCleanupBatchAsync()
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null || !LokiPoe.InGameState.StashUi.IsOpened)
                return (0, false);

            var cleanableTabs = Poe2AutoCraftingEngine.GetTopLevelStashTabs(LokiPoe.InstanceInfo.StashTabs)
                .Where(t => t != null && !string.IsNullOrEmpty(t.DisplayName) &&
                            (t.TabType == InventoryTabType.Quad ||
                             t.TabType == InventoryTabType.Premium ||
                             t.TabType == InventoryTabType.Normal))
                .OrderByDescending(t => string.Equals(t.DisplayName, "DUMP", StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(t => t.TabType == InventoryTabType.Quad)
                .ThenBy(t => t.DisplayIndex)
                .ToList();

            if (cleanableTabs.Count == 0)
                return (0, false);

            var mainInv = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory;
            int playerLevel = LokiPoe.Me.Level;
            int withdrawn = 0;
            bool moreRemaining = false;

            foreach (var tab in cleanableTabs)
            {
                if (!LokiPoe.InGameState.StashUi.IsOpened)
                    break;
                if (withdrawn >= 30)
                {
                    moreRemaining = true;
                    break;
                }

                if (LokiPoe.InGameState.StashUi.StashTabInfo?.DisplayIndex != tab.DisplayIndex)
                {
                    LokiPoe.InGameState.StashUi.TabControl?.SwitchToTabMouse(tab.DisplayIndex);
                    await Coroutine.Sleep(300);
                }

                List<Item> tabItems = null;
                try { tabItems = LokiPoe.InGameState.StashUi.InventoryControl?.Inventory?.Items; } catch { }
                if (tabItems == null || tabItems.Count == 0)
                    continue;

                var junkCandidates = tabItems
                    .Where(i => i != null && i.IsValid &&
                                Poe2LootTriageEngine.ShouldCleanDumpStashItem(i, playerLevel) &&
                                !IsPendingWitchGearUpgrade(i))
                    .OrderBy(i => i.ItemLevel)
                    .ToList();

                if (junkCandidates.Count == 0)
                    continue;

                var stashCtrl = LokiPoe.InGameState.StashUi.InventoryControl;
                if (stashCtrl == null)
                    continue;

                foreach (var junk in junkCandidates)
                {
                    if (!LokiPoe.InGameState.StashUi.IsOpened)
                        break;
                    if (withdrawn >= 30 || (mainInv != null && !mainInv.CanFitItem(junk.Size, out _, out _)))
                    {
                        moreRemaining = true;
                        return (withdrawn, true);
                    }

                    string cleanupSig = GetDumpCleanupSig(junk);
                    Log.InfoFormat("[TownVendorAndStashTask] Stash Cleanup ({0}): withdrawing '{1}' (iLvl {2}, {3}) for vendor Gold...",
                        tab.DisplayName, junk.FullName ?? junk.Name, junk.ItemLevel, junk.Class);
                    var moveRes = stashCtrl.FastMove(junk.LocalId);
                    await Coroutine.Sleep(220);
                    if (moveRes == FastMoveResult.None)
                    {
                        _dumpCleanupVendorSignatures.Add(cleanupSig);
                        withdrawn++;
                    }
                }
            }

            return (withdrawn, moreRemaining);
        }

        public static bool ShouldVendorItem(Item item)
        {
            if (item == null || !item.IsValid) return false;
            if (item.Rarity == Rarity.Unique)
                return false;
            if (_dumpCleanupVendorSignatures.Contains(GetDumpCleanupSig(item)))
                return true;
            string preCls = item.Class ?? string.Empty;
            string preName = item.FullName ?? item.Name ?? string.Empty;
            if (preCls.Equals("Map", StringComparison.OrdinalIgnoreCase) ||
                preName.Contains("Waystone", StringComparison.OrdinalIgnoreCase))
                return false;
            if (IsOverStockCap(item))
                return true;

            string cls = item.Class ?? string.Empty;
            string name = item.FullName ?? item.Name ?? string.Empty;
            string meta = item.Metadata ?? string.Empty;

            // Allow leftover Normal/Magic Flasks to be vendored if they reach town
            if (cls.Contains("Flask", StringComparison.OrdinalIgnoreCase))
                return true;

            if (AutoIdentifyAndEquipTask.IsIgnoredNonGear(item))
                return false;

            // Never sell StashUnid Uniques, Exotic/Chance crafting bases, or Special Keys/Wombgifts!
            if (Poe2LootTriageEngine.IsStashUnidUnique(item) ||
                Poe2LootTriageEngine.IsExoticOrChanceBase(item) ||
                Poe2LootTriageEngine.IsHighValueSpecialDrop(name, cls, meta))
            {
                return false;
            }

            // Priority 3A: Never vendor near-perfect (85%+) Identified Uniques!
            if (item.Rarity == Rarity.Unique && item.IsIdentified)
            {
                double rollPct = Poe2LootTriageEngine.CalculateUniqueRollQualityPercent(item, out bool isNearPerfect, out _);
                if (isNearPerfect || rollPct >= 85.0)
                    return false;
            }

            // Never sell Wisdom Scrolls, currencies, quest items, gems, runes/soul cores, or endgame items
            if (cls.Contains("Currency", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Quest", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Gem", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Socketable", StringComparison.OrdinalIgnoreCase) ||
                ((cls.Contains("Talisman", StringComparison.OrdinalIgnoreCase) ||
                  name.Contains("Talisman", StringComparison.OrdinalIgnoreCase) ||
                  meta.Contains("Talisman", StringComparison.OrdinalIgnoreCase)) && item.Rarity == Rarity.Unique) ||
                (cls.Contains("Charm", StringComparison.OrdinalIgnoreCase) &&
                 (item.Rarity == Rarity.Unique || name.Contains("Golden Charm", StringComparison.OrdinalIgnoreCase) || name.Contains("Rite of Passage", StringComparison.OrdinalIgnoreCase))) ||
                cls.Contains("SoulCore", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Map", StringComparison.OrdinalIgnoreCase) ||
                TabletManager.IsTablet(item) ||
                (cls.Contains("Relic", StringComparison.OrdinalIgnoreCase) && (item.ItemLevel >= 60 || (LokiPoe.Me?.Level ?? 1) < 65)) ||
                (cls.Contains("Jewel", StringComparison.OrdinalIgnoreCase) && (item.Rarity >= Rarity.Rare || item.ItemLevel >= 60 || (LokiPoe.Me?.Level ?? 1) < 65)) ||
                name.Contains("Rune", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Waystone", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Logbook", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Ultimatum", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Barya", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            // Protect newly identified self-upgrades (for AutoIdentifyAndEquipTask), compact iLvl 80+ Chase Bases, Virtual-Finish CraftableCandidates, and high-score Endgame rare keepers!
            if (IsPendingWitchGearUpgrade(item))
                return false;

            if (Poe2AutoCraftingEngine.IsHighIlvlChaseCraftingBase(item, ForbiddenRitesSettings.Instance))
                return false;

            if (item.IsIdentified && (item.Rarity == Rarity.Rare || item.Rarity == Rarity.Magic))
            {
                var disp = Poe2LootTriageEngine.ClassifyBackpackItem(item, ForbiddenRitesSettings.Instance);
                if (disp == ItemTriageDisposition.CraftableCandidate)
                    return false;
                if (item.Rarity == Rarity.Rare &&
                    SafeIsHideoutOrEndgameUnlocked() &&
                    disp == ItemTriageDisposition.KeepValuableGearOrUnique)
                {
                    return false;
                }
            }

            // USER RULE: If it's wearable gear (Magic, Rare, or Normal) that wasn't equipped as an upgrade, SELL IT!
            return true;
        }

        /// <summary>
        /// Priority 2: Automates 3-to-1 Precursor Tablet / Waystone reforging via LokiPoe.InGameState.ReforgingBenchUi
        /// when three low-score tablets or waystones of the same base/tier are in inventory.
        /// </summary>
        public static async Task<bool> TryProcessReforgingBenchThreeToOneAsync()
        {
            if (!Poe2CraftingAndTownLogistics.IsForgemasterOrReforgingBenchUiOpened())
                return false;

            var inv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main);
            var mainCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
            if (inv?.Items == null || mainCtrl == null)
                return false;

            // Find 3 low-score Precursor Tablets of the same base name eligible for 3-to-1 reforging
            var tabletGroup = inv.Items
                .Where(i => TabletManager.IsTablet(i) && i.IsIdentified && !i.IsCorrupted)
                .Where(i => !ForbiddenRitesSettings.Instance.PrioritizeDeliriumDecanterUnlock ||
                            !string.Equals(TabletManager.GetTabletTypeKey(i), "Delirium", StringComparison.OrdinalIgnoreCase))
                .Where(i =>
                {
                    Poe2LootTriageEngine.EvaluatePrecursorTabletScore(i, out _, out _, out bool reforge);
                    return reforge;
                })
                .GroupBy(i => i.Name ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault(g => g.Count() >= 3);

            if (tabletGroup == null)
                return false;

            var trio = tabletGroup.Take(3).ToList();
            Log.InfoFormat("[TownVendorAndStashTask] Reforging 3x low-score '{0}' tablets in Forgemaster/ReforgingBenchUi...", tabletGroup.Key);

            try
            {
                for (int slotIdx = 0; slotIdx < 3; slotIdx++)
                {
                    var slotEnum = (LokiPoe.InGameState.ReforgingBenchUi.ReforgeSlotType)slotIdx;
                    if (LokiPoe.InGameState.ReforgingBenchUi.GetItemInSlot(slotEnum) == null)
                    {
                        mainCtrl.Pickup(trio[slotIdx].LocalId, true);
                        await Coroutine.Sleep(200);
                        LokiPoe.InGameState.ReforgingBenchUi.PlaceCursorInSlot(slotEnum);
                        await Coroutine.Sleep(220);
                    }
                }

                if (LokiPoe.InGameState.ReforgingBenchUi.CanReforge())
                {
                    var res = LokiPoe.InGameState.ReforgingBenchUi.Reforge();
                    Log.InfoFormat("[TownVendorAndStashTask] ReforgingBenchUi.Reforge() -> {0}.", res);
                    await Coroutine.Sleep(450);

                    // Retrieve reforged result item from output/slots
                    for (int slotIdx = 0; slotIdx < 5; slotIdx++)
                    {
                        var slotEnum = (LokiPoe.InGameState.ReforgingBenchUi.ReforgeSlotType)slotIdx;
                        if (LokiPoe.InGameState.ReforgingBenchUi.GetItemInSlot(slotEnum) != null)
                        {
                            LokiPoe.InGameState.ReforgingBenchUi.FastMoveFromSlot(slotEnum);
                            await Coroutine.Sleep(200);
                        }
                    }
                    return true;
                }
            }
            catch (Exception ex)
            {
                Log.WarnFormat("[TownVendorAndStashTask] Forgemaster/ReforgingBenchUi exception: {0}", ex.Message);
            }

            return false;
        }

        /// <summary>
        /// Returns true for personal keeper or public whisper-trade tabs that must never receive fallback dump loot.
        /// </summary>
        private static bool IsProtectedFromDump(string displayName)
        {
            if (string.IsNullOrWhiteSpace(displayName))
                return false;

            string trimmed = displayName.Trim();
            return string.Equals(trimmed, "MyChar", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(trimmed, "VAULT", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("TRADE", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("~price", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("~b/o", StringComparison.OrdinalIgnoreCase);
        }
    }

    // =========================================================================
    // TASK: TownQuestTask â€” Act 1 Clearfell Encampment Quest & Gate Navigation
    // =========================================================================
}
