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
    public sealed partial class TownVendorAndStashTask
    {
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

        private static readonly Dictionary<string, List<long>> _blockingUiCloseTimestamps = new Dictionary<string, List<long>>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, long> _lastBlockingUiCloseLogMs = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        private static readonly Stopwatch _blockingUiCloseSw = Stopwatch.StartNew();

        public const long BlockingUiCloseWindowMs = 10_000L;
        public const int BlockingUiCloseCircuitBreakerThreshold = 3;

        public static void ClearBlockingUiCloseHistoryForTests()
        {
            _blockingUiCloseTimestamps.Clear();
            _lastBlockingUiCloseLogMs.Clear();
        }

        /// <summary>
        /// Tracks repeated closes of the same blocking town UI (e.g. StashUi re-clicked during movement)
        /// within a sliding window. Trips the circuit breaker at >= threshold closes to escalate Escape
        /// attempts, apply backoff, and rate-limit repeated log spam.
        /// </summary>
        public static bool RecordBlockingUiClose(
            string blockingUiKey,
            out int countInWindow,
            out bool shouldLog,
            long? nowMsOverride = null,
            long windowMs = BlockingUiCloseWindowMs,
            int threshold = BlockingUiCloseCircuitBreakerThreshold)
        {
            string key = string.IsNullOrWhiteSpace(blockingUiKey) ? "unknown" : blockingUiKey.Trim();
            long nowMs = nowMsOverride ?? _blockingUiCloseSw.ElapsedMilliseconds;
            if (!_blockingUiCloseTimestamps.TryGetValue(key, out var list))
            {
                list = new List<long>();
                _blockingUiCloseTimestamps[key] = list;
            }
            list.RemoveAll(t => (nowMs - t) > windowMs);
            list.Add(nowMs);
            countInWindow = list.Count;

            shouldLog = true;
            if (_lastBlockingUiCloseLogMs.TryGetValue(key, out long lastLogMs) && (nowMs - lastLogMs) < 3_000L && countInWindow > threshold)
                shouldLog = false;
            else
                _lastBlockingUiCloseLogMs[key] = nowMs;

            return countInWindow >= threshold;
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
                string blockingKey = string.Join(",", blocking);
                bool trippedBreaker = RecordBlockingUiClose(blockingKey, out int closeCount, out bool shouldLog);
                if (trippedBreaker)
                {
                    if (shouldLog)
                    {
                        Log.WarnFormat("[TownVendorAndStashTask] Circuit-breaking repeated blocking UI close loop [{0}] ({1}x in 10s, reason={2}); escalating Escape close and backing off.",
                            blockingKey, closeCount, reason);
                    }
                }
                else if (shouldLog)
                {
                    Log.InfoFormat("[TownVendorAndStashTask] Closing blocking UI(s) [{0}] ({1}).",
                        blockingKey, reason);
                }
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
                    trippedBreaker ? 3 : 2,
                    trippedBreaker ? $"{reason}.CircuitBreaker" : reason);
                if (trippedBreaker)
                    await Coroutine.Sleep(350);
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

            // Always stash Ritual Omens (Class='Omen') so high-value crafting omens are never vendored
            if (cls.Contains("Omen", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("Omen of ", StringComparison.OrdinalIgnoreCase))
            {
                return true;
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
                // Never auto-stash core Blasphemy / Temporal Chains aura gems while they are not yet socketed.
                if ((name.Equals("Blasphemy", StringComparison.OrdinalIgnoreCase) ||
                     name.Equals("Temporal Chains", StringComparison.OrdinalIgnoreCase)) &&
                    !EngraveUncutGemTask.IsGemAlreadySocketed(name))
                {
                    return false;
                }

                bool isPreferredBuildGem =
                    EngraveUncutGemTask.GetActivePreferredActiveSkills().Any(s => name.Contains(s, StringComparison.OrdinalIgnoreCase)) ||
                    EngraveUncutGemTask.GetActivePreferredSpiritSkills().Any(s => name.Contains(s, StringComparison.OrdinalIgnoreCase)) ||
                    EngraveUncutGemTask.GetActivePreferredSupportSkills().Any(s => name.Contains(s, StringComparison.OrdinalIgnoreCase));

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
                Poe2LootTriageEngine.IsSocketableOrRuneItem(name, cls, meta) ||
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
                cls.Contains("Omen", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Map", StringComparison.OrdinalIgnoreCase) ||
                TabletManager.IsTablet(item) ||
                (cls.Contains("Relic", StringComparison.OrdinalIgnoreCase) && (item.ItemLevel >= 60 || (LokiPoe.Me?.Level ?? 1) < 65)) ||
                (cls.Contains("Jewel", StringComparison.OrdinalIgnoreCase) && (item.Rarity >= Rarity.Rare || item.ItemLevel >= 60 || (LokiPoe.Me?.Level ?? 1) < 65)) ||
                name.StartsWith("Omen of ", StringComparison.OrdinalIgnoreCase) ||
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
