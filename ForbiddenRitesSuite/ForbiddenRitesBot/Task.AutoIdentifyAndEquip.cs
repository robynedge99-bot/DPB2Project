using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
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
    public sealed class AutoIdentifyAndEquipTask : ITask
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();
        private readonly Stopwatch _runSw = Stopwatch.StartNew();
        private static readonly HashSet<int> _failedEquipItemIds = new HashSet<int>();
        internal static bool HasFailedEquipAttempt(int localId) => _failedEquipItemIds.Contains(localId);
        private static readonly HashSet<string> _failedCharmNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<int> _failedCharmSlotIndices = new HashSet<int>();
        private static readonly HashSet<string> _failedFieldFlaskKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> _failedFlaskEquipKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public static string BuildFlaskEquipKey(string fullName, int requiredLevel, Rarity rarity) =>
            $"{fullName ?? string.Empty}|{requiredLevel}|{(int)rarity}";

        public static (int Col, int Row, bool UseCoords) ResolveFlaskPlaceCoordinates(
            bool isCharm,
            bool isLife,
            int charmTargetSlotIndex,
            bool hasDedicatedCharmControl,
            int charmBeltColumnX)
        {
            if (isCharm)
            {
                if (charmTargetSlotIndex >= 3 && !hasDedicatedCharmControl)
                    return (charmBeltColumnX, 0, true);
                return (0, 0, false);
            }
            // Both InventoryControl_FlasksLife and InventoryControl_FlasksMana hold separate 1-column InventorySlotUiElement instances.
            // Column 1 clicks +52px to the right of the Mana flask slot in empty space.
            return (0, 0, true);
        }
        public const int MaxCharmSlots = 6;
        public const int BeltCharmStartCol = 2;

        private static readonly PropertyInfo[] _charmControlProps = ResolveCharmControlProperties();

        private static PropertyInfo[] ResolveCharmControlProperties()
        {
            var uiType = typeof(LokiPoe.InGameState.InventoryUi);
            return new[]
            {
                uiType.GetProperty("InventoryControl_Charm1", BindingFlags.Public | BindingFlags.Static),
                uiType.GetProperty("InventoryControl_Charm2", BindingFlags.Public | BindingFlags.Static),
                uiType.GetProperty("InventoryControl_Charm3", BindingFlags.Public | BindingFlags.Static),
                uiType.GetProperty("InventoryControl_Charm4", BindingFlags.Public | BindingFlags.Static),
                uiType.GetProperty("InventoryControl_Charm5", BindingFlags.Public | BindingFlags.Static),
                uiType.GetProperty("InventoryControl_Charm6", BindingFlags.Public | BindingFlags.Static)
            };
        }

        public sealed class CharmSlotPlan
        {
            public int TargetSlotIndex { get; init; }
            public int BeltColumnX { get; init; }
            public bool IsEmptySlot { get; init; }
            public int ReplacedItemLocalId { get; init; }
            public bool ShouldEquip { get; init; }
            public string Reason { get; init; } = string.Empty;
        }

        public static InventoryControlWrapper[] GetCharmSlotControls()
        {
            var ctrls = new InventoryControlWrapper[MaxCharmSlots];
            try { ctrls[0] = LokiPoe.InGameState.InventoryUi.InventoryControl_Charm1; } catch { }
            try { ctrls[1] = LokiPoe.InGameState.InventoryUi.InventoryControl_Charm2; } catch { }
            try { ctrls[2] = LokiPoe.InGameState.InventoryUi.InventoryControl_Charm3; } catch { }
            for (int i = 3; i < MaxCharmSlots; i++)
            {
                try
                {
                    if (_charmControlProps[i] != null)
                        ctrls[i] = _charmControlProps[i].GetValue(null) as InventoryControlWrapper;
                }
                catch { }
            }
            return ctrls;
        }

        public static InventoryControlWrapper[] GetAllBeltSlotControls()
        {
            var charmCtrls = GetCharmSlotControls();
            var belt = new InventoryControlWrapper[BeltCharmStartCol + MaxCharmSlots];
            try { belt[0] = LokiPoe.InGameState.InventoryUi.InventoryControl_FlasksLife; } catch { }
            try { belt[1] = LokiPoe.InGameState.InventoryUi.InventoryControl_FlasksMana; } catch { }
            for (int i = 0; i < MaxCharmSlots; i++)
                belt[BeltCharmStartCol + i] = charmCtrls[i];
            return belt;
        }

        public static int ResolveBeltSlotIndex(int locationTopLeftX, int maxBeltCols = BeltCharmStartCol + MaxCharmSlots)
        {
            return locationTopLeftX >= 0 && locationTopLeftX < maxBeltCols ? locationTopLeftX : -1;
        }

        public static int ComputeUnlockedCharmSlotCapacity(
            int beltCols,
            int explicitBeltBonusCharmSlots,
            int playerBonusCharmSlots,
            bool hasCharmControl4to6,
            int highestOccupiedCharmSlotIndex = -1,
            int maxCharmSlots = MaxCharmSlots,
            int authoritativeTotalCharmSlots = 0)
        {
            int capLimit = Math.Max(1, maxCharmSlots);
            int statCapacity = authoritativeTotalCharmSlots > 0
                ? authoritativeTotalCharmSlots
                : 1 + Math.Max(0, explicitBeltBonusCharmSlots) + Math.Max(0, playerBonusCharmSlots);
            int occupiedCapacity = highestOccupiedCharmSlotIndex >= 0 ? highestOccupiedCharmSlotIndex + 1 : 0;
            int legacyBeltCap = (authoritativeTotalCharmSlots <= 0 && !hasCharmControl4to6 && beltCols >= 3 && beltCols <= 5) ? (beltCols - 2) : 0;
            int capacity = Math.Max(Math.Max(statCapacity, occupiedCapacity), legacyBeltCap);
            return Math.Clamp(capacity, 1, capLimit);
        }

        public static int GetUnlockedCharmSlotCapacity()
        {
            int beltCols = 0;
            int beltBonus = 0;
            int playerBonus = 0;
            int authoritativeTotal = 0;
            bool hasCharm4to6 = false;
            int highestOccupied = -1;

            try
            {
                for (int i = 3; i < MaxCharmSlots; i++)
                {
                    if (_charmControlProps[i] != null)
                    {
                        hasCharm4to6 = true;
                        break;
                    }
                }
            }
            catch { }

            try
            {
                var flasksInv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Flasks)
                    ?? LokiPoe.InGameState.InventoryUi.InventoryControl_FlasksLife?.Inventory;
                if (flasksInv != null)
                    beltCols = flasksInv.Cols;
            }
            catch { }

            try
            {
                var beltItem = LokiPoe.InGameState.InventoryUi.InventoryControl_Belt?.Inventory?.Items?.FirstOrDefault();
                if (beltItem != null && beltItem.IsValid)
                    beltBonus += Poe2LootTriageEngine.GetStatSumMatching(beltItem, "CharmSlot");

                var mainHand = LokiPoe.InGameState.InventoryUi.InventoryControl_PrimaryMainHand?.Inventory?.Items?.FirstOrDefault();
                if (mainHand != null && mainHand.IsValid)
                    beltBonus += Poe2LootTriageEngine.GetStatSumMatching(mainHand, "CharmSlot");

                var offHand = LokiPoe.InGameState.InventoryUi.InventoryControl_PrimaryOffHand?.Inventory?.Items?.FirstOrDefault();
                if (offHand != null && offHand.IsValid)
                    beltBonus += Poe2LootTriageEngine.GetStatSumMatching(offHand, "CharmSlot");
            }
            catch { }

            try
            {
                if (LokiPoe.Me?.Stats != null)
                {
                    foreach (var kv in LokiPoe.Me.Stats)
                    {
                        if (kv.Value <= 0) continue;
                        string k = kv.Key.ToString();
                        if (!k.Contains("CharmSlot", StringComparison.OrdinalIgnoreCase)) continue;
                        // LocalCharmSlots on Me.Stats is already rolled into NumCharmSlots/VirtualNumCharmSlots
                        if (k.StartsWith("Local", StringComparison.OrdinalIgnoreCase)) continue;
                        if (string.Equals(k, "NumCharmSlots", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(k, "VirtualNumCharmSlots", StringComparison.OrdinalIgnoreCase))
                        {
                            authoritativeTotal = Math.Max(authoritativeTotal, kv.Value);
                            continue;
                        }
                        if (k.Contains("Additional", StringComparison.OrdinalIgnoreCase) ||
                            k.Contains("Extra", StringComparison.OrdinalIgnoreCase) ||
                            k.Contains("Bonus", StringComparison.OrdinalIgnoreCase))
                        {
                            playerBonus += kv.Value;
                        }
                        else if (kv.Value <= MaxCharmSlots)
                        {
                            playerBonus = Math.Max(playerBonus, kv.Value - 1);
                        }
                    }
                }
            }
            catch { }

            try
            {
                var eq = GetEquippedCharmsBySlotIndex();
                if (eq.Count > 0)
                    highestOccupied = eq.Keys.Max();
            }
            catch { }

            return ComputeUnlockedCharmSlotCapacity(beltCols, beltBonus, playerBonus, hasCharm4to6, highestOccupied, MaxCharmSlots, authoritativeTotal);
        }

        public static Dictionary<int, (int LocalId, string Name, int RequiredLevel, Rarity Rarity)> GetEquippedCharmsBySlotIndex()
        {
            var map = new Dictionary<int, (int LocalId, string Name, int RequiredLevel, Rarity Rarity)>();
            try
            {
                var sharedItems = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Flasks)?.Items
                    ?? LokiPoe.InGameState.InventoryUi.InventoryControl_FlasksLife?.Inventory?.Items;
                if (sharedItems != null)
                {
                    foreach (var itm in sharedItems)
                    {
                        if (itm == null || !itm.IsValid || !Poe2LootTriageEngine.IsCharmItem(itm))
                            continue;
                        int slotIdx = itm.LocationTopLeft.X - BeltCharmStartCol;
                        if (slotIdx >= 0 && slotIdx < MaxCharmSlots && !map.ContainsKey(slotIdx))
                        {
                            map[slotIdx] = (itm.LocalId, itm.FullName ?? itm.Name ?? string.Empty, itm.RequiredLevel, itm.Rarity);
                        }
                    }
                }

                var charmCtrls = GetCharmSlotControls();
                for (int i = 0; i < charmCtrls.Length; i++)
                {
                    if (map.ContainsKey(i) || charmCtrls[i]?.Inventory?.Items == null)
                        continue;
                    var direct = charmCtrls[i].Inventory.Items.FirstOrDefault(x => x != null && x.IsValid && Poe2LootTriageEngine.IsCharmItem(x));
                    if (direct != null)
                    {
                        map[i] = (direct.LocalId, direct.FullName ?? direct.Name ?? string.Empty, direct.RequiredLevel, direct.Rarity);
                    }
                }
            }
            catch { }
            return map;
        }

        private static bool IsColdImmunityCharmName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return false;
            return name.Contains("Sapphire Charm", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Thawing Charm", StringComparison.OrdinalIgnoreCase);
        }

        public static CharmSlotPlan SelectCharmTargetSlot(
            string candidateName,
            int candidateRequiredLevel,
            Rarity candidateRarity,
            bool candidateFitsRequirements,
            IReadOnlyDictionary<int, (int LocalId, string Name, int RequiredLevel, Rarity Rarity)> equippedBySlotIndex,
            int unlockedSlotCapacity,
            ISet<string> failedCharmNames = null,
            ISet<int> failedCharmSlotIndices = null)
        {
            if (!candidateFitsRequirements)
                return new CharmSlotPlan { ShouldEquip = false, Reason = "Candidate does not meet requirements." };

            string candName = candidateName ?? string.Empty;
            if (failedCharmNames != null && !string.IsNullOrEmpty(candName) && failedCharmNames.Contains(candName))
                return new CharmSlotPlan { ShouldEquip = false, Reason = "Charm name previously failed equip." };

            int capacity = Math.Clamp(unlockedSlotCapacity, 1, MaxCharmSlots);

            for (int slotIdx = 0; slotIdx < capacity; slotIdx++)
            {
                if (failedCharmSlotIndices != null && failedCharmSlotIndices.Contains(slotIdx))
                    continue;

                if (equippedBySlotIndex == null || !equippedBySlotIndex.ContainsKey(slotIdx))
                {
                    return new CharmSlotPlan
                    {
                        TargetSlotIndex = slotIdx,
                        BeltColumnX = BeltCharmStartCol + slotIdx,
                        IsEmptySlot = true,
                        ShouldEquip = true,
                        Reason = $"Empty unlocked charm slot {slotIdx + 1}/{capacity}."
                    };
                }
            }

            bool candIsCold = IsColdImmunityCharmName(candName);
            int bestSlotIdx = -1;
            int bestOldLocalId = -1;
            int bestColdRank = int.MaxValue;
            int bestReqLvl = int.MaxValue;
            int bestRarity = int.MaxValue;

            for (int slotIdx = 0; slotIdx < capacity; slotIdx++)
            {
                if (failedCharmSlotIndices != null && failedCharmSlotIndices.Contains(slotIdx))
                    continue;
                if (equippedBySlotIndex == null || !equippedBySlotIndex.TryGetValue(slotIdx, out var eq))
                    continue;

                bool eqIsCold = IsColdImmunityCharmName(eq.Name);
                bool isColdUpgrade = candIsCold && !eqIsCold;
                bool isTierUpgrade = candidateRequiredLevel > eq.RequiredLevel ||
                                     (candidateRequiredLevel == eq.RequiredLevel && candidateRarity > eq.Rarity);

                if (eqIsCold && !candIsCold && candidateRequiredLevel <= eq.RequiredLevel)
                    continue;

                if (!isColdUpgrade && !isTierUpgrade)
                    continue;

                int coldRank = eqIsCold ? 1 : 0;
                if (bestSlotIdx < 0 ||
                    coldRank < bestColdRank ||
                    (coldRank == bestColdRank && eq.RequiredLevel < bestReqLvl) ||
                    (coldRank == bestColdRank && eq.RequiredLevel == bestReqLvl && (int)eq.Rarity < bestRarity))
                {
                    bestSlotIdx = slotIdx;
                    bestOldLocalId = eq.LocalId;
                    bestColdRank = coldRank;
                    bestReqLvl = eq.RequiredLevel;
                    bestRarity = (int)eq.Rarity;
                }
            }

            if (bestSlotIdx >= 0)
            {
                return new CharmSlotPlan
                {
                    TargetSlotIndex = bestSlotIdx,
                    BeltColumnX = BeltCharmStartCol + bestSlotIdx,
                    IsEmptySlot = false,
                    ReplacedItemLocalId = bestOldLocalId,
                    ShouldEquip = true,
                    Reason = $"Upgrades charm slot {bestSlotIdx + 1}/{capacity}."
                };
            }

            return new CharmSlotPlan { ShouldEquip = false, Reason = "All unlocked charm slots hold equal or better charms." };
        }
        private readonly HashSet<int> _failedIdentifyItemIds = new HashSet<int>();
        private readonly HashSet<int> _failedFieldDropItemIds = new HashSet<int>();
        private readonly HashSet<string> _craftedBeltItemKeys = new HashSet<string>(StringComparer.Ordinal);
        private readonly Stopwatch _fieldInventoryCooldownSw = Stopwatch.StartNew();
        private readonly Stopwatch _fieldBatchThrottleSw = Stopwatch.StartNew();
        private uint _lastAreaHash;

        public string Name => "AutoIdentifyAndEquipTask";
        public string Description => "Selectively identifies Witch gear with Scrolls of Wisdom and auto-equips upgrades into empty or inferior slots.";
        public string Author => "Antigravity";
        public string Version => "1.0.0";

        public void Start()
        {
            _failedEquipItemIds.Clear();
            _failedFieldFlaskKeys.Clear();
            _failedFlaskEquipKeys.Clear();
            _failedIdentifyItemIds.Clear();
            _failedFieldDropItemIds.Clear();
            _craftedBeltItemKeys.Clear();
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
                Log.DebugFormat("[AutoIdentifyAndEquipTask] Suppressing shutdown/auth exception: {0}", ex.Message);
                return false;
            }
        }

        private async Task<bool> RunInternalAsync()
        {
            if (!BotManager.IsRunning || !LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return false;

            // Yield to NpcDialogTask if RewardUi is open
            if (LokiPoe.InGameState.RewardUi.IsOpened)
                return false;

            uint currentHash = LokiPoe.LocalData.AreaHash;

            // Never run while NPC Dialog, Quest Reward, Gem Cutting / Skill Gem Panel, Stash, Vendor, Reforge, World Map, Atlas, or League modal UIs are active
            if (LokiPoe.InGameState.NpcDialogUi.IsOpened ||
                LokiPoe.InGameState.RewardUi.IsOpened ||
                LokiPoe.InGameState.SkillGemPanelUi.IsOpened ||
                LokiPoe.InGameState.StashUi.IsOpened ||
                LokiPoe.InGameState.NPCBuyWindowUi.IsOpened ||
                LokiPoe.InGameState.DisenchantUi.IsOpened ||
                LokiPoe.InGameState.ReforgingBenchUi.IsOpened ||
                LokiPoe.InGameState.AtlasSkillsUi.IsOpened ||
                LokiPoe.InGameState.WorldUi.IsOpened ||
                LokiPoe.InGameState.AtlasUi.IsOpened ||
                LokiPoe.InGameState.RuneshapeConbinationsUi.IsOpened ||
                LokiPoe.InGameState.CheckPointUi.IsOpened ||
                LokiPoe.InGameState.RitualFavorsUi.IsOpened ||
                LokiPoe.InGameState.ShowRitualRewardUi.IsOpened ||
                LokiPoe.InGameState.VaalTempleConsoleUi.IsOpened ||
                LokiPoe.InGameState.CurrencyExchangeUi.IsOpened ||
                LokiPoe.InGameState.MerchantUI.IsOpened)
            {
                return false;
            }

            currentHash = LokiPoe.LocalData.AreaHash;
            if (currentHash != _lastAreaHash)
            {
                _lastAreaHash = currentHash;
                // Keep _failedEquipItemIds across area transitions so failed swaps aren't retried every zone;
                // prune only LocalIds that are no longer present in [Main].
                var bpLocalIds = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items
                    ?.Where(i => i != null)
                    .Select(i => i.LocalId)
                    .ToHashSet();
                if (bpLocalIds != null && bpLocalIds.Count > 0)
                    _failedEquipItemIds.RemoveWhere(id => !bpLocalIds.Contains(id));
                _failedFieldFlaskKeys.Clear();
                _failedIdentifyItemIds.Clear();
                _failedFieldDropItemIds.Clear();
                _failedCharmSlotIndices.Clear();
                _craftedBeltItemKeys.Clear();
            }

            // Only run when safe (in town/hideout OR out of combat with no nearby hostiles + 20s field cooldown,
            // bypassed immediately when backpack is >=80% full so batched field-ID & trash drop prevent extra town portals)
            bool isTown = LokiPoe.CurrentWorldArea?.IsTown == true || LokiPoe.CurrentWorldArea?.IsHideoutArea == true;
            int nearbyHostiles = 0;
            bool batchFieldTriage = false;
            if (!isTown)
            {
                nearbyHostiles = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                    .Count(m => m != null && m.IsValid && !m.IsDead && m.IsHostile &&
                                (m.Distance <= 55f || (m.Rarity >= Rarity.Unique && m.Distance <= 120f)) &&
                                !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m));
                if (nearbyHostiles > 0)
                    return false;

                var preCheckItems = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items;
                bool backpackNearlyFull = Poe2LootTriageEngine.IsBackpackNearlyFull(preCheckItems, 0.80);
                if (backpackNearlyFull && _fieldBatchThrottleSw.ElapsedMilliseconds >= 2500)
                {
                    int pLvl = 1;
                    long pGold = 0;
                    try { pLvl = LokiPoe.Me?.Level ?? 1; } catch { }
                    try { pGold = LokiPoe.InstanceInfo.PlayerGolds; } catch { }

                    bool hasScroll = preCheckItems.Any(i => i != null && i.Name != null && i.Name.Contains("Scroll of Wisdom", StringComparison.OrdinalIgnoreCase));
                    bool hasBatchIdWork = hasScroll && preCheckItems.Any(i =>
                        i != null && !i.IsIdentified && !i.IsCorrupted && !i.IsMirrored &&
                        IsWitchIdentifyCandidate(i) && !_failedIdentifyItemIds.Contains(i.LocalId));
                    bool hasBatchDropWork = preCheckItems.Any(i =>
                        i != null && i.IsValid && !_failedFieldDropItemIds.Contains(i.LocalId) &&
                        Poe2LootTriageEngine.IsFieldDropTrashCandidate(i, pLvl, pGold, ForbiddenRitesSettings.Instance));

                    batchFieldTriage = hasBatchIdWork || hasBatchDropWork;
                }

                if (!batchFieldTriage && _fieldInventoryCooldownSw.ElapsedMilliseconds < 20000)
                    return false;
            }

            if (!batchFieldTriage && _runSw.ElapsedMilliseconds < 1800)
                return false;

            _runSw.Restart();

            var mainControl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
            if (mainControl == null || mainControl.Inventory == null)
                return false;

            var items = mainControl.Inventory.Items;
            if (items == null || items.Count == 0)
            {
                if (LokiPoe.InGameState.InventoryUi.IsOpened)
                {
                    if (LokiPoe.InGameState.CursorItemOverlay.Item != null)
                        await ClearCursorItem(mainControl);

                    if (LokiPoe.InGameState.CursorItemOverlay.Item == null)
                    {
                        LokiPoe.Input.SimulateKeyEvent(LokiPoe.Input.Binding.open_inventory_panel, true, false, false);
                        await Humanizer.SleepRangeAsync(117, 188);
                    }
                }
                return false;
            }

            // Check if cursor is stuck holding an item; safely place it back into inventory
            if (LokiPoe.InGameState.CursorItemOverlay.Item != null)
            {
                await ClearCursorItem(mainControl);
            }

            // 0. Auto-use permanent quest reward consumables (Gembloom/Gemrot/Gemcrust Skull, Book of Specialisation, Venom Draught, Act 4 Tattoos/Lessons, Organs, Interlude/Act4 books)
            bool isHideoutOrTown = isTown || LokiPoe.CurrentWorldArea?.IsHideoutArea == true;
            var questConsumable = items.FirstOrDefault(i =>
                i != null && i.IsValid && !_failedEquipItemIds.Contains(i.LocalId) &&
                IsPermanentQuestConsumable(i) &&
                (isHideoutOrTown || !(i.Metadata ?? string.Empty).Contains("QuestItems/Gallows/Endgame/Breachstone", StringComparison.OrdinalIgnoreCase)));
            if (questConsumable != null)
            {
                if (!LokiPoe.InGameState.InventoryUi.IsOpened)
                {
                    if (!isTown)
                        _fieldInventoryCooldownSw.Restart();
                    LokiPoe.Input.SimulateKeyEvent(LokiPoe.Input.Binding.open_inventory_panel, true, false, false);
                    await Humanizer.SleepRangeAsync(172, 275);
                    mainControl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
                    if (mainControl == null || !LokiPoe.InGameState.InventoryUi.IsOpened)
                        return false;
                }

                Log.InfoFormat("[AutoIdentifyAndEquipTask] Consuming permanent quest reward '{0}'...", questConsumable.FullName ?? questConsumable.Name);
                mainControl.UseItem(questConsumable.LocalId);
                await Humanizer.SleepRangeAsync(234, 375);
                _failedEquipItemIds.Add(questConsumable.LocalId);
                if (LokiPoe.InGameState.InventoryUi.IsOpened && LokiPoe.InGameState.CursorItemOverlay.Item == null)
                {
                    LokiPoe.Input.SimulateKeyEvent(LokiPoe.Input.Binding.open_inventory_panel, true, false, false);
                    await Humanizer.SleepRangeAsync(117, 188);
                }
                return true;
            }

            // 1. Identify step: selectively identify Witch items (and Rare Jewels) if Wisdom Scroll exists.
            // When batchFieldTriage is active (backpack >=80% full & NearbyHostiles == 0), atomically ID all eligible
            // candidates in one pass and fall through to equip upgrades + drop trash without extra town portals.
            var unidCandidates = items.Where(i =>
                i != null &&
                !i.IsIdentified &&
                !i.IsCorrupted &&
                !i.IsMirrored &&
                IsWitchIdentifyCandidate(i) &&
                !_failedIdentifyItemIds.Contains(i.LocalId)).ToList();

            if (unidCandidates.Count > 0 && (isTown || batchFieldTriage))
            {
                bool inEndgameHubForId = LokiPoe.CurrentWorldArea?.IsHideoutArea == true ||
                    string.Equals(LokiPoe.CurrentWorldArea?.Id, "G_Endgame_Town", StringComparison.OrdinalIgnoreCase);
                bool hoodedOneInTown = ((LokiPoe.CurrentWorldArea?.IsTown ?? false) || inEndgameHubForId) &&
                    LokiPoe.ObjectManager.Objects.Any(o =>
                        o != null && o.IsValid && o.IsTargetable &&
                        ((o.Name ?? string.Empty).Contains("Hooded One", StringComparison.OrdinalIgnoreCase) ||
                         (o.Metadata ?? string.Empty).Contains("Hooded", StringComparison.OrdinalIgnoreCase) ||
                         (inEndgameHubForId && o is Npc && (o.Name ?? string.Empty).Contains("Doryani", StringComparison.OrdinalIgnoreCase))));

                var scroll = hoodedOneInTown ? null : items.FirstOrDefault(i =>
                    i != null &&
                    i.Name != null &&
                    i.Name.Contains("Scroll of Wisdom", StringComparison.OrdinalIgnoreCase));

                if (scroll != null)
                {
                    if (!LokiPoe.InGameState.InventoryUi.IsOpened)
                    {
                        if (!isTown)
                            _fieldInventoryCooldownSw.Restart();
                        LokiPoe.Input.SimulateKeyEvent(LokiPoe.Input.Binding.open_inventory_panel, true, false, false);
                        await Humanizer.SleepRangeAsync(172, 275);
                        mainControl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
                        if (mainControl == null || !LokiPoe.InGameState.InventoryUi.IsOpened)
                            return false;
                    }

                    int maxToId = batchFieldTriage ? unidCandidates.Count : 1;
                    int identifiedCount = 0;
                    for (int idx = 0; idx < maxToId; idx++)
                    {
                        if (!BotManager.IsRunning || !LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead)
                            break;
                        if (!isTown && HasNearbyHostiles())
                            break;

                        var currentScroll = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items?
                            .FirstOrDefault(i => i != null && i.Name != null && i.Name.Contains("Scroll of Wisdom", StringComparison.OrdinalIgnoreCase));
                        if (currentScroll == null)
                            break;

                        var targetItem = unidCandidates[idx];
                        Log.InfoFormat("[AutoIdentifyAndEquipTask] Identifying '{0}' with Scroll of Wisdom (batch={1}).",
                            targetItem.Name, batchFieldTriage);
                        _failedIdentifyItemIds.Add(targetItem.LocalId);
                        mainControl.UseItem(currentScroll.LocalId);
                        await Coroutine.Sleep(batchFieldTriage ? 80 : 120);
                        mainControl.ApplyCursorTo(targetItem.LocalId);
                        await Coroutine.Sleep(batchFieldTriage ? 160 : 300);
                        identifiedCount++;

                        if (LokiPoe.InGameState.CursorItemOverlay.Item != null)
                            await ClearCursorItem(mainControl);
                    }

                    if (!batchFieldTriage)
                    {
                        if (!isTown)
                        {
                            _fieldInventoryCooldownSw.Restart();
                            if (LokiPoe.InGameState.InventoryUi.IsOpened && LokiPoe.InGameState.CursorItemOverlay.Item == null)
                            {
                                LokiPoe.Input.SimulateKeyEvent(LokiPoe.Input.Binding.open_inventory_panel, true, false, false);
                                await Humanizer.SleepRangeAsync(117, 188);
                            }
                        }
                        return identifiedCount > 0;
                    }

                    // Refresh items list after batched ID so Step 2 (Equip) & Step 2b (Field Drop) see newly identified mods
                    items = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items ?? items;
                }
            }

            // 1b. Flask & Charm step: equip higher-tier or Magic-over-Normal Life/Mana flasks and Charms (up to 6 Charm slots)
            if (ForbiddenRitesSettings.Instance.LockEquippedGear)
            {
                return false;
            }

            var flaskCandidate = items.FirstOrDefault(i =>
                i != null &&
                i.IsValid &&
                i.IsIdentified &&
                !_failedEquipItemIds.Contains(i.LocalId) &&
                !_failedFlaskEquipKeys.Contains(BuildFlaskEquipKey(i.FullName ?? i.Name, i.RequiredLevel, i.Rarity)) &&
                i.Rarity != Rarity.Unique &&
                ((i.Class ?? string.Empty).Contains("Flask", StringComparison.OrdinalIgnoreCase) ||
                 (i.Class ?? string.Empty).Contains("Charm", StringComparison.OrdinalIgnoreCase)));

            if (flaskCandidate != null)
            {
                string fCls = flaskCandidate.Class ?? string.Empty;
                string fName = flaskCandidate.FullName ?? flaskCandidate.Name ?? string.Empty;
                bool isCharm = fCls.Contains("UtilityFlask", StringComparison.OrdinalIgnoreCase) ||
                               fCls.Contains("Charm", StringComparison.OrdinalIgnoreCase) ||
                               fName.Contains("Charm", StringComparison.OrdinalIgnoreCase);
                bool isLife = !isCharm && fCls.Contains("LifeFlask", StringComparison.OrdinalIgnoreCase);

                bool fits = false;
                try { fits = flaskCandidate.FitsEquipRequirements; } catch { }

                InventoryControlWrapper flaskCtrl = null;
                Item eqFlask = null;
                bool isUpgrade = false;
                CharmSlotPlan charmPlan = null;

                if (isCharm)
                {
                    var charmCtrls = GetCharmSlotControls();
                    var eqCharms = GetEquippedCharmsBySlotIndex();
                    int unlockedCap = GetUnlockedCharmSlotCapacity();
                    charmPlan = SelectCharmTargetSlot(
                        fName,
                        flaskCandidate.RequiredLevel,
                        flaskCandidate.Rarity,
                        fits,
                        eqCharms,
                        unlockedCap,
                        _failedCharmNames,
                        _failedCharmSlotIndices);

                    if (charmPlan.ShouldEquip)
                    {
                        flaskCtrl = charmCtrls[charmPlan.TargetSlotIndex];
                        if (flaskCtrl == null && charmPlan.TargetSlotIndex >= 3)
                        {
                            var lifeCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_FlasksLife;
                            if (lifeCtrl?.Inventory != null && lifeCtrl.Inventory.Cols > charmPlan.BeltColumnX)
                                flaskCtrl = lifeCtrl;
                        }
                        isUpgrade = flaskCtrl != null;
                        if (charmPlan.ReplacedItemLocalId > 0)
                        {
                            eqFlask = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Flasks)?.Items?
                                .FirstOrDefault(x => x != null && x.LocalId == charmPlan.ReplacedItemLocalId);
                        }
                    }
                }
                else
                {
                    flaskCtrl = isLife
                        ? LokiPoe.InGameState.InventoryUi.InventoryControl_FlasksLife
                        : LokiPoe.InGameState.InventoryUi.InventoryControl_FlasksMana;
                    eqFlask = GetEquippedFlask(flaskCandidate);
                    isUpgrade = fits &&
                        (eqFlask == null ||
                         flaskCandidate.RequiredLevel > eqFlask.RequiredLevel ||
                         (flaskCandidate.RequiredLevel == eqFlask.RequiredLevel && flaskCandidate.Rarity > eqFlask.Rarity));
                }

                if (isUpgrade && flaskCtrl != null)
                {
                    if (!LokiPoe.InGameState.InventoryUi.IsOpened)
                    {
                        if (!isTown)
                            _fieldInventoryCooldownSw.Restart();
                        LokiPoe.Input.SimulateKeyEvent(LokiPoe.Input.Binding.open_inventory_panel, true, false, false);
                        await Humanizer.SleepRangeAsync(172, 275);
                        mainControl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
                        if (mainControl == null || !LokiPoe.InGameState.InventoryUi.IsOpened)
                            return false;

                        if (isCharm && charmPlan != null)
                        {
                            var refreshedCharmCtrls = GetCharmSlotControls();
                            flaskCtrl = refreshedCharmCtrls[charmPlan.TargetSlotIndex];
                            if (flaskCtrl == null && charmPlan.TargetSlotIndex >= 3)
                            {
                                var lifeCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_FlasksLife;
                                if (lifeCtrl?.Inventory != null && lifeCtrl.Inventory.Cols > charmPlan.BeltColumnX)
                                    flaskCtrl = lifeCtrl;
                            }
                        }
                        else
                        {
                            flaskCtrl = isLife
                                ? LokiPoe.InGameState.InventoryUi.InventoryControl_FlasksLife
                                : LokiPoe.InGameState.InventoryUi.InventoryControl_FlasksMana;
                        }
                        if (flaskCtrl == null)
                            return false;
                    }

                    Log.InfoFormat("[AutoIdentifyAndEquipTask] Equipping upgrade {0} '{1}' (ReqLvl={2}, {3}{4})...",
                        isCharm ? "charm" : "flask",
                        fName,
                        flaskCandidate.RequiredLevel,
                        flaskCandidate.Rarity,
                        charmPlan != null ? $", CharmSlot={charmPlan.TargetSlotIndex + 1}" : string.Empty);
                    int oldFlaskId = charmPlan != null ? charmPlan.ReplacedItemLocalId : (eqFlask?.LocalId ?? -1);
                    int candidateLocalId = flaskCandidate.LocalId;
                    int candidateReqLvl = flaskCandidate.RequiredLevel;
                    Rarity candidateRarity = flaskCandidate.Rarity;
                    string candidateEquipKey = BuildFlaskEquipKey(fName, candidateReqLvl, candidateRarity);
                    mainControl.Pickup(candidateLocalId);
                    await Humanizer.SleepRangeAsync(117, 188);
                    PlaceCursorIntoResult placeRes = PlaceCursorIntoResult.None;
                    try
                    {
                        bool hasDedicatedCharmCtrl = charmPlan != null &&
                            charmPlan.TargetSlotIndex >= 0 &&
                            charmPlan.TargetSlotIndex < _charmControlProps.Length &&
                            _charmControlProps[charmPlan.TargetSlotIndex] != null;
                        var placeCoords = ResolveFlaskPlaceCoordinates(
                            isCharm,
                            isLife,
                            charmPlan?.TargetSlotIndex ?? -1,
                            hasDedicatedCharmCtrl,
                            charmPlan?.BeltColumnX ?? 0);
                        placeRes = placeCoords.UseCoords
                            ? flaskCtrl.PlaceCursorInto(placeCoords.Col, placeCoords.Row, true, true)
                            : flaskCtrl.PlaceCursorInto(true, true);
                        if (!isCharm && placeRes != PlaceCursorIntoResult.None)
                        {
                            placeRes = flaskCtrl.PlaceCursorInto(true, true);
                        }

                        if (placeRes != PlaceCursorIntoResult.None)
                        {
                            Log.WarnFormat("[AutoIdentifyAndEquipTask] PlaceCursorInto returned {0} for '{1}' (isCharm={2}, isLife={3}).",
                                placeRes, fName, isCharm, isLife);
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.WarnFormat("[AutoIdentifyAndEquipTask] PlaceCursorInto failed for '{0}' (CharmSlot={1}): {2}",
                            fName, charmPlan != null ? charmPlan.TargetSlotIndex + 1 : 0, ex.Message);
                        if (isCharm && charmPlan != null)
                            _failedCharmSlotIndices.Add(charmPlan.TargetSlotIndex);
                    }
                    await Humanizer.SleepRangeAsync(156, 250);
                    var cursorAfter = LokiPoe.InGameState.CursorItemOverlay.Item;
                    bool failedPlace;
                    if (!isCharm)
                    {
                        var eqAfter = GetEquippedFlaskByType(isLife, !isLife);
                        failedPlace = cursorAfter != null && (oldFlaskId > 0 ? eqAfter?.LocalId == oldFlaskId : eqAfter == null);
                    }
                    else
                    {
                        failedPlace = cursorAfter != null &&
                            (cursorAfter.LocalId == candidateLocalId ||
                             (oldFlaskId <= 0 && string.Equals(cursorAfter.FullName ?? cursorAfter.Name, fName, StringComparison.OrdinalIgnoreCase)));
                    }
                    if (cursorAfter != null)
                    {
                        if (failedPlace && isCharm && !isTown && LokiPoe.CurrentWorldArea != null && !LokiPoe.CurrentWorldArea.IsHideoutArea)
                        {
                            int logReqLvl = cursorAfter.RequiredLevel > 0 ? cursorAfter.RequiredLevel : candidateReqLvl;
                            Rarity logRarity = cursorAfter.Rarity != Rarity.Normal || candidateRarity == Rarity.Normal
                                ? cursorAfter.Rarity
                                : candidateRarity;
                            Log.InfoFormat("[AutoIdentifyAndEquipTask] Dropping un-equippable {0} '{1}' (ReqLvl={2}, {3}) in field.",
                                "charm", fName, logReqLvl, logRarity);
                            if (await TryDropCursorItemToGroundAsync(mainControl, candidateLocalId))
                            {
                                LootAndInteractTask.MarkFieldDroppedItem(fName, LokiPoe.MyPosition);
                            }
                        }
                        else if (failedPlace && !isCharm && !fits && !isTown && LokiPoe.CurrentWorldArea != null && !LokiPoe.CurrentWorldArea.IsHideoutArea)
                        {
                            int logReqLvl = cursorAfter.RequiredLevel > 0 ? cursorAfter.RequiredLevel : candidateReqLvl;
                            Rarity logRarity = cursorAfter.Rarity != Rarity.Normal || candidateRarity == Rarity.Normal
                                ? cursorAfter.Rarity
                                : candidateRarity;
                            Log.InfoFormat("[AutoIdentifyAndEquipTask] Dropping un-equippable flask '{0}' (ReqLvl={1}, {2}) in field.",
                                fName, logReqLvl, logRarity);
                            if (await TryDropCursorItemToGroundAsync(mainControl, candidateLocalId))
                            {
                                LootAndInteractTask.MarkFieldDroppedItem(fName, LokiPoe.MyPosition);
                            }
                        }
                        else
                        {
                            int placedId = await ClearCursorItemWithPlacedIdAsync(mainControl);
                            if (placedId > 0)
                                _failedEquipItemIds.Add(placedId);
                            if (failedPlace && !isCharm)
                            {
                                _failedFlaskEquipKeys.Add(candidateEquipKey);
                                Log.WarnFormat("[AutoIdentifyAndEquipTask] Failed to equip valid upgrade flask '{0}' (result={1}); blacklisting key '{2}' to prevent retry loop.",
                                    fName, placeRes, candidateEquipKey);
                            }
                        }
                    }
                    if (failedPlace && isCharm)
                    {
                        if (charmPlan != null && charmPlan.IsEmptySlot)
                            _failedCharmSlotIndices.Add(charmPlan.TargetSlotIndex);
                        else
                            _failedCharmNames.Add(fName);
                    }
                    if (oldFlaskId > 0)
                        _failedEquipItemIds.Add(oldFlaskId);
                    _failedEquipItemIds.Add(candidateLocalId);
                    if (LokiPoe.InGameState.InventoryUi.IsOpened && LokiPoe.InGameState.CursorItemOverlay.Item == null)
                    {
                        LokiPoe.Input.SimulateKeyEvent(LokiPoe.Input.Binding.open_inventory_panel, true, false, false);
                        await Humanizer.SleepRangeAsync(117, 188);
                    }
                    if (!isTown)
                        _fieldInventoryCooldownSw.Restart();
                    return true;
                }
                else if (LokiPoe.CurrentWorldArea != null && !LokiPoe.CurrentWorldArea.IsTown && !LokiPoe.CurrentWorldArea.IsHideoutArea)
                {
                    string flaskKey = $"{fName}|{flaskCandidate.RequiredLevel}|{(int)flaskCandidate.Rarity}";
                    if (_failedFieldFlaskKeys.Contains(flaskKey))
                    {
                        _failedEquipItemIds.Add(flaskCandidate.LocalId);
                    }
                    else
                    {
                        if (!LokiPoe.InGameState.InventoryUi.IsOpened)
                        {
                            _fieldInventoryCooldownSw.Restart();
                            LokiPoe.Input.SimulateKeyEvent(LokiPoe.Input.Binding.open_inventory_panel, true, false, false);
                            await Humanizer.SleepRangeAsync(172, 275);
                            mainControl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
                            if (mainControl == null || !LokiPoe.InGameState.InventoryUi.IsOpened)
                                return false;
                        }

                        int prePickupId = flaskCandidate.LocalId;
                        Log.InfoFormat("[AutoIdentifyAndEquipTask] Dropping unneeded flask '{0}' (ReqLvl={1}, {2}) in field.",
                            fName, flaskCandidate.RequiredLevel, flaskCandidate.Rarity);
                        bool dropped = await TryDropBackpackItemToGroundAsync(mainControl, prePickupId);
                        if (dropped)
                        {
                            LootAndInteractTask.MarkFieldDroppedItem(fName, LokiPoe.MyPosition);
                        }
                        else
                        {
                            _failedFieldFlaskKeys.Add(flaskKey);
                            Log.WarnFormat("[AutoIdentifyAndEquipTask] Field drop failed for '{0}' (oldId={1}); blacklisting key '{2}' for this area.",
                                fName, prePickupId, flaskKey);
                        }

                        _failedEquipItemIds.Add(prePickupId);
                        if (LokiPoe.InGameState.InventoryUi.IsOpened && LokiPoe.InGameState.CursorItemOverlay.Item == null)
                        {
                            LokiPoe.Input.SimulateKeyEvent(LokiPoe.Input.Binding.open_inventory_panel, true, false, false);
                            await Humanizer.SleepRangeAsync(117, 188);
                        }
                        if (!isTown)
                            _fieldInventoryCooldownSw.Restart();
                        return true;
                    }
                }
                else
                {
                    _failedEquipItemIds.Add(flaskCandidate.LocalId);
                }
            }

            // 1c. Town Flask & Charm Crafting: auto-Transmute Normal equipped Flasks/Charms and auto-Augment 1-affix Magic equipped Flasks/Charms!
            // Note: PoE2's up to 8 belt slots (0=FlasksLife, 1=FlasksMana, 2..7=Charm1..Charm6) share a single Inventory
            // whose items identify their SingleSlotUiElement control via LocationTopLeft.X, and currency application on a
            // SingleSlotUiElement requires the 0-localId overload targetSlotCtrl.ApplyCursorTo(true).
            if (isTown)
            {
                var flaskTransmute = items.FirstOrDefault(i => i != null && i.IsValid &&
                    string.Equals(i.Name, "Orb of Transmutation", StringComparison.OrdinalIgnoreCase) && i.StackCount >= 1);
                var flaskAugment = items.FirstOrDefault(i => i != null && i.IsValid &&
                    string.Equals(i.Name, "Orb of Augmentation", StringComparison.OrdinalIgnoreCase) && i.StackCount >= 1);

                if (flaskTransmute != null || flaskAugment != null)
                {
                    var equippedBeltSlots = GetAllBeltSlotControls();

                    var sharedBeltItems = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Flasks)?.Items
                        ?? equippedBeltSlots[0]?.Inventory?.Items;
                    if (sharedBeltItems != null && sharedBeltItems.Count > 0)
                    {
                        foreach (var eqBeltItem in sharedBeltItems)
                        {
                            if (eqBeltItem == null || !eqBeltItem.IsValid || eqBeltItem.IsCorrupted || !eqBeltItem.IsIdentified)
                                continue;

                            int col = ResolveBeltSlotIndex(eqBeltItem.LocationTopLeft.X, equippedBeltSlots.Length);
                            if (col < 0)
                                continue;

                            var targetSlotCtrl = equippedBeltSlots[col];
                            if (targetSlotCtrl == null)
                                continue;

                            int affixCount = eqBeltItem.Affixes?.Count() ?? 2;
                            bool needTransmute = eqBeltItem.Rarity == Rarity.Normal && flaskTransmute != null;
                            bool needAugment = eqBeltItem.Rarity == Rarity.Magic && affixCount < 2 && flaskAugment != null;
                            if (!needTransmute && !needAugment)
                                continue;

                            string attemptKey = $"{col}:{eqBeltItem.LocalId}:{(int)eqBeltItem.Rarity}:{affixCount}";
                            if (_craftedBeltItemKeys.Contains(attemptKey))
                                continue;

                            if (!LokiPoe.InGameState.InventoryUi.IsOpened)
                            {
                                LokiPoe.Input.SimulateKeyEvent(LokiPoe.Input.Binding.open_inventory_panel, true, false, false);
                                await Humanizer.SleepRangeAsync(156, 250);
                                mainControl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
                                if (mainControl == null || !LokiPoe.InGameState.InventoryUi.IsOpened)
                                    return false;
                            }

                            _craftedBeltItemKeys.Add(attemptKey);
                            var orb = needTransmute ? flaskTransmute : flaskAugment;
                            Log.InfoFormat("[AutoIdentifyAndEquipTask] Upgrading equipped {0} '{1}' (beltSlot={2}) with {3}...",
                                eqBeltItem.Rarity, eqBeltItem.FullName ?? eqBeltItem.Name, col, orb.Name);
                            mainControl.UseItem(orb.LocalId);
                            await Humanizer.SleepRangeAsync(109, 175);
                            targetSlotCtrl.ApplyCursorTo(true);
                            await Humanizer.SleepRangeAsync(187, 300);
                            if (LokiPoe.InGameState.CursorItemOverlay.IsOpened)
                            {
                                LokiPoe.Input.SimulateKeyEvent(System.Windows.Forms.Keys.Escape, true, false, false);
                                await Humanizer.SleepRangeAsync(78, 125);
                            }
                            if (LokiPoe.InGameState.CursorItemOverlay.Item != null)
                                await ClearCursorItem(mainControl);
                            if (LokiPoe.InGameState.InventoryUi.IsOpened && LokiPoe.InGameState.CursorItemOverlay.Item == null)
                            {
                                LokiPoe.Input.SimulateKeyEvent(LokiPoe.Input.Binding.open_inventory_panel, true, false, false);
                                await Humanizer.SleepRangeAsync(117, 188);
                            }
                            return true;
                        }
                    }
                }
            }

            // 2. Equip step: evaluate identified gear and equip into empty slots or upgrades
            if (ForbiddenRitesSettings.Instance.LockEquippedGear)
            {
                return false;
            }

            bool acted = false;
            foreach (var item in items)
            {
                if (item == null ||
                    !item.IsIdentified ||
                    _failedEquipItemIds.Contains(item.LocalId) ||
                    IsIgnoredNonGear(item) ||
                    !IsWitchEquipItem(item))
                {
                    continue;
                }

                bool fits = false;
                try { fits = item.FitsEquipRequirements; } catch { }
                if (!fits) continue;

                // PoE2 1.0.0 Guardrail: NEVER equip Atziri's Disdain before Lich Eternal Life is allocated
                if (Poe2LootTriageEngine.IsAtzirisDisdainItem(item.Name, item.FullName) &&
                    !AutoAllocatePassivesTask.IsEternalLifeAllocated())
                {
                    continue;
                }

                var targetControl = GetTargetEquipmentControl(item, out string slotName);
                if (targetControl == null || targetControl.Inventory == null)
                    continue;

                if (string.Equals(slotName, "PrimaryOffHand", StringComparison.OrdinalIgnoreCase))
                {
                    var mainHandItem = LokiPoe.InGameState.InventoryUi.InventoryControl_PrimaryMainHand?.Inventory?.Items?.FirstOrDefault();
                    if (mainHandItem != null && mainHandItem.IsValid &&
                        Poe2LootTriageEngine.IsOffHandBlockedByTwoHandedMainHand(mainHandItem.Class, item.Class))
                    {
                        continue;
                    }
                }

                var equippedItems = targetControl.Inventory.Items;
                bool isSlotEmpty = equippedItems == null || equippedItems.Count == 0;
                Item equipped = !isSlotEmpty ? equippedItems.FirstOrDefault() : null;

                var constraintCheck = Poe2LootTriageEngine.EvaluateUpgradeWithConstraints(item, equipped, slotName);
                if (!constraintCheck.IsValidUpgrade ||
                    !constraintCheck.PassedAttributeFloor ||
                    !constraintCheck.PassedSpiritConstraint ||
                    !constraintCheck.PassedResistanceCapFloor)
                {
                    continue;
                }

                if (!LokiPoe.InGameState.InventoryUi.IsOpened)
                {
                    if (!isTown)
                        _fieldInventoryCooldownSw.Restart();
                    LokiPoe.Input.SimulateKeyEvent(LokiPoe.Input.Binding.open_inventory_panel, true, false, false);
                    await Humanizer.SleepRangeAsync(172, 275);
                    mainControl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
                    if (mainControl == null || !LokiPoe.InGameState.InventoryUi.IsOpened)
                        return false;
                }

                if (isSlotEmpty)
                {
                    Log.InfoFormat("[AutoIdentifyAndEquipTask] Equipping '{0}' (Score={1:F1}) into empty {2} slot.",
                        item.Name, constraintCheck.CandidateScore, slotName);

                    // Primary attempt: right-click UseItem
                    mainControl.UseItem(item.LocalId);
                    await Humanizer.SleepRangeAsync(195, 312);

                    // Fallback attempt if right-click did not equip into target slot
                    if (targetControl.Inventory == null || targetControl.Inventory.Items.Count == 0)
                    {
                        Log.InfoFormat("[AutoIdentifyAndEquipTask] Right-click did not place '{0}' in {1}; attempting Pickup -> PlaceCursorInto.", item.Name, slotName);
                        mainControl.Pickup(item.LocalId);
                        await Humanizer.SleepRangeAsync(156, 250);
                        targetControl.PlaceCursorInto(false, false);
                        await Humanizer.SleepRangeAsync(195, 312);

                        var cursorItem = LokiPoe.InGameState.CursorItemOverlay.Item;
                        if (cursorItem != null)
                        {
                            // Defensive recovery: if placing into a supposedly empty slot displaced a DIFFERENT item (e.g. a 2H MainHand),
                            // immediately try to place the displaced item back into PrimaryMainHand rather than dumping it in the bag.
                            if (cursorItem.LocalId != item.LocalId)
                            {
                                var mainHandCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_PrimaryMainHand;
                                if (mainHandCtrl != null && (mainHandCtrl.Inventory?.Items?.Count ?? 0) == 0)
                                {
                                    Log.WarnFormat("[AutoIdentifyAndEquipTask] Empty-slot equip unexpectedly displaced '{0}' (LocalId={1}); restoring to PrimaryMainHand.", cursorItem.Name, cursorItem.LocalId);
                                    mainHandCtrl.PlaceCursorInto(false, false);
                                    await Humanizer.SleepRangeAsync(195, 312);
                                }
                            }
                            if (LokiPoe.InGameState.CursorItemOverlay.Item != null)
                            {
                                int placedEmptyFailId = await ClearCursorItemWithPlacedIdAsync(mainControl);
                                if (placedEmptyFailId > 0)
                                    _failedEquipItemIds.Add(placedEmptyFailId);
                            }
                        }
                    }

                    // Verify equip outcome
                    if (targetControl.Inventory == null || targetControl.Inventory.Items.Count == 0)
                    {
                        Log.WarnFormat("[AutoIdentifyAndEquipTask] Failed to equip '{0}' into empty {1} slot; blacklisting LocalId={2}.", item.Name, slotName, item.LocalId);
                        _failedEquipItemIds.Add(item.LocalId);
                    }
                }
                else if (equipped != null)
                {
                    var beforeSnap = CaptureCharacterStatSnapshot();
                    Log.InfoFormat("[AutoIdentifyAndEquipTask] Swapping upgrade '{0}' (Score={1:F1}) into {2} slot (replacing '{3}', Score={4:F1}).",
                        item.Name, constraintCheck.CandidateScore, slotName, equipped.Name, constraintCheck.EquippedScore);

                    int oldEquippedId = equipped.LocalId;

                    mainControl.Pickup(item.LocalId);
                    await Humanizer.SleepRangeAsync(156, 250);
                    targetControl.PlaceCursorInto(true, true); // allowOverlap = true is mandatory for swapping occupied slots!
                    await Humanizer.SleepRangeAsync(195, 312);

                    int returnedFromSwapId = -1;
                    if (LokiPoe.InGameState.CursorItemOverlay.Item != null)
                    {
                        returnedFromSwapId = await ClearCursorItemWithPlacedIdAsync(mainControl);
                        if (returnedFromSwapId == -1 && LokiPoe.InGameState.CursorItemOverlay.Item != null)
                        {
                            // Main inventory had no contiguous slot for the displaced item (e.g. 2x3 Body Armour);
                            // immediately swap it back onto the gear slot so the original item returns to its own freed slot!
                            Log.WarnFormat("[AutoIdentifyAndEquipTask] No contiguous Main slot for displaced '{0}'; swapping back onto {1} to avoid stranding cursor.",
                                equipped.Name, slotName);
                            targetControl.PlaceCursorInto(true, true);
                            await Humanizer.SleepRangeAsync(195, 312);
                            if (LokiPoe.InGameState.CursorItemOverlay.Item != null)
                                await ClearCursorItemWithPlacedIdAsync(mainControl);
                            _failedEquipItemIds.Add(item.LocalId);
                        }
                    }

                    // Verify swap outcome to prevent infinite equip loops!
                    bool swapSucceeded = targetControl.Inventory != null &&
                        targetControl.Inventory.Items.Any(i => i.LocalId == item.LocalId);

                    if (!swapSucceeded)
                    {
                        Log.WarnFormat("[AutoIdentifyAndEquipTask] Swap failed for '{0}' into {1}; blacklisting candidate LocalId={2} to prevent equip loop.",
                            item.Name, slotName, item.LocalId);
                        _failedEquipItemIds.Add(item.LocalId);
                        if (returnedFromSwapId > 0)
                            _failedEquipItemIds.Add(returnedFromSwapId);
                    }
                    else
                    {
                        await Humanizer.SleepRangeAsync(117, 188);
                        var afterSnap = CaptureCharacterStatSnapshot();
                        var lostSkills = beforeSnap.UsableSkills.Where(s => !afterSnap.UsableSkills.Contains(s)).ToList();
                        bool spiritBroken = afterSnap.SpiritTotal < afterSnap.SpiritReserved;
                        bool severeEhpDrop = beforeSnap.MaxEhp > 0 && afterSnap.MaxEhp < beforeSnap.MaxEhp * 0.80 &&
                                             (constraintCheck.CandidateScore - constraintCheck.EquippedScore) < 15.0;

                        Log.InfoFormat("[AutoIdentifyAndEquipTask] Post-swap stats for '{0}': EHP {1}->{2}, Spirit {3}/{4}->{5}/{6}, UsableSkills {7}->{8}.",
                            item.Name, beforeSnap.MaxEhp, afterSnap.MaxEhp,
                            beforeSnap.SpiritReserved, beforeSnap.SpiritTotal,
                            afterSnap.SpiritReserved, afterSnap.SpiritTotal,
                            beforeSnap.UsableSkills.Count, afterSnap.UsableSkills.Count);

                        if (lostSkills.Count > 0 || spiritBroken || severeEhpDrop)
                        {
                            Log.WarnFormat("[AutoIdentifyAndEquipTask] Rolling back '{0}': LostSkills=[{1}], SpiritBroken={2}, SevereEhpDrop={3}.",
                                item.Name, string.Join(", ", lostSkills), spiritBroken, severeEhpDrop);
                            mainControl.Pickup(returnedFromSwapId > 0 ? returnedFromSwapId : oldEquippedId);
                            await Humanizer.SleepRangeAsync(156, 250);
                            targetControl.PlaceCursorInto(true, true);
                            await Humanizer.SleepRangeAsync(195, 312);
                            if (LokiPoe.InGameState.CursorItemOverlay.Item != null)
                            {
                                int rolledBackPlacedId = await ClearCursorItemWithPlacedIdAsync(mainControl);
                                if (rolledBackPlacedId > 0)
                                    _failedEquipItemIds.Add(rolledBackPlacedId);
                            }
                            _failedEquipItemIds.Add(item.LocalId);
                        }
                        else
                        {
                            _failedEquipItemIds.Add(oldEquippedId); // Blacklist old unequipped item so it is NEVER evaluated as an upgrade again
                            if (returnedFromSwapId > 0)
                                _failedEquipItemIds.Add(returnedFromSwapId);
                        }
                    }
                }

                // Always ensure cursor is clear before closing InventoryUi
                if (LokiPoe.InGameState.CursorItemOverlay.Item != null)
                    await ClearCursorItem(mainControl);

                if (LokiPoe.InGameState.InventoryUi.IsOpened && LokiPoe.InGameState.CursorItemOverlay.Item == null)
                {
                    LokiPoe.Input.SimulateKeyEvent(LokiPoe.Input.Binding.open_inventory_panel, true, false, false);
                    await Humanizer.SleepRangeAsync(117, 188);
                }

                acted = true;
                break;
            }

            // 2a-bis. Drop stale prior-act optional quest items (Act 1 Knight's Sword, Act 3 Red Mushroom / Glorious Idol) once in Act 4+ / Endgame
            if (!acted && !isTown && !HasNearbyHostiles() &&
                (LokiPoe.CurrentWorldArea?.Act >= 4 || LokiPoe.CurrentWorldArea?.IsMap == true || AtlasProgressionService.IsEndgameUnlocked()))
            {
                mainControl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
                var questBpItems = mainControl?.Inventory?.Items;
                if (questBpItems != null)
                {
                    var staleQuestItems = questBpItems
                        .Where(i => i != null && i.IsValid && !_failedFieldDropItemIds.Contains(i.LocalId) &&
                                    ((i.Metadata ?? string.Empty).Contains("KnightsSwordQuest", StringComparison.OrdinalIgnoreCase) ||
                                     (i.Metadata ?? string.Empty).Contains("MushroomRed", StringComparison.OrdinalIgnoreCase) ||
                                     (i.Metadata ?? string.Empty).Contains("GoldIdol3", StringComparison.OrdinalIgnoreCase)))
                        .ToList();
                    if (staleQuestItems.Count > 0)
                    {
                        if (!LokiPoe.InGameState.InventoryUi.IsOpened)
                        {
                            LokiPoe.Input.SimulateKeyEvent(LokiPoe.Input.Binding.open_inventory_panel, true, false, false);
                            await Humanizer.SleepRangeAsync(172, 275);
                            mainControl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
                        }
                        if (mainControl != null && LokiPoe.InGameState.InventoryUi.IsOpened)
                        {
                            foreach (var sq in staleQuestItems)
                            {
                                if (!BotManager.IsRunning || !LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || HasNearbyHostiles())
                                    break;
                                int sqId = sq.LocalId;
                                string sqName = sq.FullName ?? sq.Name ?? "QuestItem";
                                if (await TryDropBackpackItemToGroundAsync(mainControl, sqId))
                                {
                                    Log.InfoFormat("[AutoIdentifyAndEquipTask] Field-dropped stale prior-act quest item '{0}'.", sqName);
                                    acted = true;
                                }
                                else
                                {
                                    _failedFieldDropItemIds.Add(sqId);
                                }
                            }
                            if (LokiPoe.InGameState.InventoryUi.IsOpened && LokiPoe.InGameState.CursorItemOverlay.Item == null)
                            {
                                LokiPoe.Input.SimulateKeyEvent(LokiPoe.Input.Binding.open_inventory_panel, true, false, false);
                                await Humanizer.SleepRangeAsync(117, 188);
                            }
                        }
                    }
                }
            }

            // 2b. Batched Field-Drop of trash when backpack >= 80% full & safe (NearbyHostiles == 0)
            // Frees space without extra town portals while preserving 6x unID Gold on off-attribute trash when Gold < reserve.
            if (!acted && !isTown && !HasNearbyHostiles())
            {
                mainControl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
                var currentBpItems = mainControl?.Inventory?.Items;
                if (currentBpItems != null && Poe2LootTriageEngine.IsBackpackNearlyFull(currentBpItems, 0.80))
                {
                    _fieldBatchThrottleSw.Restart();
                    int pLvl = 1;
                    long pGold = 0;
                    try { pLvl = LokiPoe.Me?.Level ?? 1; } catch { }
                    try { pGold = LokiPoe.InstanceInfo.PlayerGolds; } catch { }

                    var trashToDrop = currentBpItems
                        .Where(i => i != null && i.IsValid &&
                                    !_failedFieldDropItemIds.Contains(i.LocalId) &&
                                    Poe2LootTriageEngine.IsFieldDropTrashCandidate(i, pLvl, pGold, ForbiddenRitesSettings.Instance))
                        .OrderByDescending(i => i.IsIdentified ? 1 : 0) // Drop identified trash first, keeping 6x unID Gold if possible
                        .ThenByDescending(i => Math.Max(1, i.Size.X) * Math.Max(1, i.Size.Y))
                        .ToList();

                    if (trashToDrop.Count > 0)
                    {
                        if (!LokiPoe.InGameState.InventoryUi.IsOpened)
                        {
                            _fieldInventoryCooldownSw.Restart();
                            LokiPoe.Input.SimulateKeyEvent(LokiPoe.Input.Binding.open_inventory_panel, true, false, false);
                            await Humanizer.SleepRangeAsync(172, 275);
                            mainControl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
                        }

                        if (mainControl != null && LokiPoe.InGameState.InventoryUi.IsOpened)
                        {
                            int droppedCount = 0;
                            foreach (var trash in trashToDrop)
                            {
                                if (!BotManager.IsRunning || !LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead)
                                    break;
                                if (HasNearbyHostiles())
                                    break;
                                if (droppedCount >= 6 && !Poe2LootTriageEngine.IsBackpackNearlyFull(mainControl.Inventory?.Items, 0.65))
                                    break;

                                int trashId = trash.LocalId;
                                string trashName = trash.FullName ?? trash.Name ?? "Unknown";
                                bool dropped = await TryDropBackpackItemToGroundAsync(mainControl, trashId);
                                if (dropped)
                                {
                                    droppedCount++;
                                    LootAndInteractTask.MarkFieldDroppedTrash(trashName, LokiPoe.Me.Position);
                                    Log.InfoFormat("[AutoIdentifyAndEquipTask] Field-dropped trash '{0}' (LocalId={1}) to free backpack space.",
                                        trashName, trashId);
                                }
                                else
                                {
                                    _failedFieldDropItemIds.Add(trashId);
                                    break;
                                }
                            }
                            acted = droppedCount > 0;
                        }
                    }
                }
            }

            // 3. Auto-Disenchant trash gear when DisenchantUi is open in Town/Hideout
            if (!acted && LokiPoe.InGameState.DisenchantUi.IsOpened && ForbiddenRitesSettings.Instance.AutoDisenchantTrashWhenWindowOpen)
            {
                var trashItem = items.FirstOrDefault(i =>
                    i != null &&
                    Poe2LootTriageEngine.ClassifyBackpackItem(i, ForbiddenRitesSettings.Instance) == ItemTriageDisposition.DisenchantOrVendorTrash);

                if (trashItem != null)
                {
                    Log.InfoFormat("[AutoIdentifyAndEquipTask] Moving trash item '{0}' into DisenchantUi.", trashItem.FullName ?? trashItem.Name);
                    mainControl.FastMove(trashItem.LocalId);
                    await Humanizer.SleepRangeAsync(172, 275);
                    return true;
                }

                var tradeCtrl = LokiPoe.InGameState.DisenchantUi.TradeControl;
                var offerItems = tradeCtrl?.InventoryControl_YourOffer?.Inventory?.Items;
                if (tradeCtrl != null && offerItems != null && offerItems.Count > 0 && tradeCtrl.IsAcceptButtonEnabled)
                {
                    Log.InfoFormat("[AutoIdentifyAndEquipTask] Accepting DisenchantUi for {0} trash item(s).", offerItems.Count);
                    tradeCtrl.Accept(true);
                    await Humanizer.SleepRangeAsync(234, 375);
                    return true;
                }
                return false;
            }

            // If no equip/identify action was performed and inventory is open (with no bench/stash/dialog/atlas open), close it cleanly if cursor is clear
            if (!acted && LokiPoe.InGameState.InventoryUi.IsOpened &&
                !LokiPoe.InGameState.StashUi.IsOpened &&
                !LokiPoe.InGameState.DisenchantUi.IsOpened &&
                !LokiPoe.InGameState.NPCBuyWindowUi.IsOpened &&
                !LokiPoe.InGameState.NpcDialogUi.IsOpened &&
                !LokiPoe.InGameState.RewardUi.IsOpened &&
                !LokiPoe.InGameState.SkillGemPanelUi.IsOpened &&
                !LokiPoe.InGameState.AtlasUi.IsOpened)
            {
                if (LokiPoe.InGameState.CursorItemOverlay.Item != null)
                    await ClearCursorItem(mainControl);

                if (LokiPoe.InGameState.InventoryUi.IsOpened && LokiPoe.InGameState.CursorItemOverlay.Item == null)
                {
                    LokiPoe.Input.SimulateKeyEvent(LokiPoe.Input.Binding.open_inventory_panel, true, false, false);
                    await Humanizer.SleepRangeAsync(117, 188);
                }
            }

            if (acted && !isTown)
                _fieldInventoryCooldownSw.Restart();

            return acted;
        }

        private static bool HasNearbyHostiles()
        {
            try
            {
                return LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                    .Any(m => m != null && m.IsValid && !m.IsDead && m.IsHostile && m.Distance <= 45f && !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m));
            }
            catch
            {
                return true;
            }
        }

        private async Task<bool> TryDropBackpackItemToGroundAsync(InventoryControlWrapper mainControl, int itemLocalId)
        {
            if (mainControl == null)
                return false;

            mainControl.Pickup(itemLocalId);
            await Humanizer.SleepRangeAsync(109, 175);
            return await TryDropCursorItemToGroundAsync(mainControl, itemLocalId);
        }

        private async Task<bool> TryDropCursorItemToGroundAsync(InventoryControlWrapper mainControl, int itemLocalId)
        {
            if (LokiPoe.InGameState.CursorItemOverlay.Item != null)
            {
                Vector2i dropPos = new Vector2i(480, 340);
                try
                {
                    float wx = LokiPoe.MyPosition.X * 10.869565f - 120f;
                    float wy = LokiPoe.MyPosition.Y * 10.869565f;
                    float wz = LokiPoe.ClientFunctions.GetHeightAt(LokiPoe.MyPosition.X, LokiPoe.MyPosition.Y);
                    LokiPoe.ClientFunctions.WorldToScreen(wx, wy, wz, out int dx, out int dy);
                    if (dx > 0 && dy > 0)
                        dropPos = new Vector2i(Math.Clamp(dx, 260, 700), Math.Clamp(dy, 220, 520));
                }
                catch { }
                await Humanizer.HumanClickLmbAsync(dropPos.X, dropPos.Y);
                await Humanizer.SleepRangeAsync(130, 210);
            }

            if (LokiPoe.InGameState.CursorItemOverlay.Item == null)
            {
                Poe2LootTriageEngine.RegisterDroppedTrashId(itemLocalId);
                return true;
            }

            int placedId = await ClearCursorItemWithPlacedIdAsync(mainControl);
            if (placedId > 0)
            {
                _failedEquipItemIds.Add(placedId);
                _failedFieldDropItemIds.Add(placedId);
            }
            return false;
        }

        private sealed class CharacterStatSnapshot
        {
            public int MaxEhp { get; set; }
            public int SpiritTotal { get; set; }
            public int SpiritReserved { get; set; }
            public HashSet<string> UsableSkills { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        private static CharacterStatSnapshot CaptureCharacterStatSnapshot()
        {
            var snap = new CharacterStatSnapshot();
            try
            {
                if (LokiPoe.Me != null)
                {
                    snap.MaxEhp = LokiPoe.Me.MaxHealth + LokiPoe.Me.EnergyShieldMax;
                    snap.SpiritTotal = LokiPoe.Me.Spirit.Total;
                    snap.SpiritReserved = LokiPoe.Me.Spirit.Reserved;
                }

                var skills = LokiPoe.InGameState.SkillBarHud.Skills;
                if (skills != null)
                {
                    foreach (var sk in skills)
                    {
                        if (sk != null && sk.Slot > 0 && !string.IsNullOrEmpty(sk.Name) && sk.CanUse())
                        {
                            snap.UsableSkills.Add(sk.Name);
                        }
                    }
                }
            }
            catch { }
            return snap;
        }

        private static async Task<bool> ClearCursorItem(InventoryControlWrapper mainControl)
        {
            return (await ClearCursorItemWithPlacedIdAsync(mainControl)) >= 0;
        }

        private static async Task<int> ClearCursorItemWithPlacedIdAsync(InventoryControlWrapper mainControl)
        {
            if (LokiPoe.InGameState.CursorItemOverlay.Item == null || mainControl?.Inventory == null)
                return -1;

            var item = LokiPoe.InGameState.CursorItemOverlay.Item;
            var size = item.Size;
            if (size.X <= 0 || size.Y <= 0) size = new Vector2i(1, 1);

            int targetCol = -1;
            int targetRow = -1;

            try
            {
                if (mainControl.Inventory.CanFitItem(size, out int fcol, out int frow))
                {
                    targetCol = fcol;
                    targetRow = frow;
                }
                else if (mainControl.Inventory.NextAvailableInventoryPosition(size.X, size.Y, out Vector2i pos))
                {
                    targetCol = pos.X;
                    targetRow = pos.Y;
                }
                else
                {
                    int cols = mainControl.Inventory.Cols;
                    int rows = mainControl.Inventory.Rows;
                    for (int c = 0; c <= cols - size.X; c++)
                    {
                        for (int r = 0; r <= rows - size.Y; r++)
                        {
                            if (mainControl.Inventory.CanFitItemAt(c, r, size.X, size.Y, false, out _))
                            {
                                targetCol = c;
                                targetRow = r;
                                break;
                            }
                        }
                        if (targetCol != -1) break;
                    }
                }

                if (targetCol != -1 && targetRow != -1)
                {
                    bool openedInv = false;
                    if (!LokiPoe.InGameState.InventoryUi.IsOpened)
                    {
                        LokiPoe.Input.SimulateKeyEvent(LokiPoe.Input.Binding.open_inventory_panel, true, false, false);
                        await Humanizer.SleepRangeAsync(195, 312);
                        openedInv = true;
                        mainControl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
                    }
                    Log.InfoFormat("[AutoIdentifyAndEquipTask] Safely placing cursor item '{0}' back into main inventory at ({1},{2}).", item.Name, targetCol, targetRow);
                    mainControl?.PlaceCursorInto(targetCol, targetRow, false, true);
                    await Humanizer.SleepRangeAsync(156, 250);
                    int placedLocalId = 0;
                    try
                    {
                        var placedItem = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items?
                            .FirstOrDefault(it => it != null && it.IsValid &&
                                                  it.LocationTopLeft.X == targetCol && it.LocationTopLeft.Y == targetRow);
                        if (placedItem != null)
                            placedLocalId = placedItem.LocalId;
                    }
                    catch { }
                    if (openedInv)
                        await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.InventoryUi.IsOpened, 150, 1, "AutoIdentifyAndEquipTask.ClearCursor");
                    return placedLocalId;
                }
                else
                {
                    Log.WarnFormat("[AutoIdentifyAndEquipTask] Main inventory has no free slot to place cursor item '{0}'!", item.Name);
                }
            }
            catch (Exception ex)
            {
                Log.WarnFormat("[AutoIdentifyAndEquipTask] Exception in ClearCursorItem: {0}", ex.Message);
            }

            return -1;
        }

        internal static bool IsStalePriorActQuestItem(Item item)
        {
            if (item == null) return false;
            bool inAct4OrBeyond = (LokiPoe.CurrentWorldArea?.Act ?? 0) >= 4 ||
                                  LokiPoe.CurrentWorldArea?.IsMap == true ||
                                  AtlasProgressionService.IsEndgameUnlocked();
            if (!inAct4OrBeyond) return false;
            string meta = item.Metadata ?? string.Empty;
            return meta.Contains("KnightsSwordQuest", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("MushroomRed", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("GoldIdol3", StringComparison.OrdinalIgnoreCase);
        }

        private static Item GetEquippedFlaskByType(bool isLife, bool isMana)
        {
            if (!isLife && !isMana) return null;

            var flasksInv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Flasks);
            return flasksInv?.Items?.FirstOrDefault(f => f != null && f.IsValid &&
                ((isLife && ((f.Class ?? string.Empty).Contains("LifeFlask", StringComparison.OrdinalIgnoreCase) ||
                             (f.Name ?? string.Empty).Contains("Life Flask", StringComparison.OrdinalIgnoreCase))) ||
                 (isMana && ((f.Class ?? string.Empty).Contains("ManaFlask", StringComparison.OrdinalIgnoreCase) ||
                             (f.Name ?? string.Empty).Contains("Mana Flask", StringComparison.OrdinalIgnoreCase)))));
        }

        internal static Item GetEquippedFlask(Item candidateFlask)
        {
            if (candidateFlask == null) return null;
            string cls = candidateFlask.Class ?? string.Empty;
            bool isLife = cls.Contains("LifeFlask", StringComparison.OrdinalIgnoreCase) ||
                          (candidateFlask.Name ?? string.Empty).Contains("Life Flask", StringComparison.OrdinalIgnoreCase);
            bool isMana = cls.Contains("ManaFlask", StringComparison.OrdinalIgnoreCase) ||
                          (candidateFlask.Name ?? string.Empty).Contains("Mana Flask", StringComparison.OrdinalIgnoreCase);
            return GetEquippedFlaskByType(isLife, isMana);
        }

        internal static bool IsPermanentQuestConsumable(Item item)
        {
            if (item == null) return false;
            string qn = string.Empty;
            string qm = string.Empty;
            try { qn = item.FullName ?? string.Empty; } catch { }
            if (string.IsNullOrEmpty(qn))
            {
                try { qn = item.Name ?? string.Empty; } catch { }
            }
            try { qm = item.Metadata ?? string.Empty; } catch { }

            return qn.Contains("Gembloom Skull", StringComparison.OrdinalIgnoreCase) ||
                   qn.Contains("Gemrot Skull", StringComparison.OrdinalIgnoreCase) ||
                   qn.Contains("Gemcrust Skull", StringComparison.OrdinalIgnoreCase) ||
                   qn.Contains("Book of Specialisation", StringComparison.OrdinalIgnoreCase) ||
                   qn.Contains("Book of Skill", StringComparison.OrdinalIgnoreCase) ||
                   qn.Contains("Venom Draught", StringComparison.OrdinalIgnoreCase) ||
                   qn.Contains("Candlemass", StringComparison.OrdinalIgnoreCase) ||
                   qn.Contains("Winter Wolf", StringComparison.OrdinalIgnoreCase) ||
                   qn.Contains("Flame Core", StringComparison.OrdinalIgnoreCase) ||
                   qn.Contains("Kaom's Lesson", StringComparison.OrdinalIgnoreCase) ||
                   qn.Contains("Rakiata's Lesson", StringComparison.OrdinalIgnoreCase) ||
                   qn.Contains("Mist-shrouded Tome", StringComparison.OrdinalIgnoreCase) ||
                   qn.Contains("Warden's Ledger", StringComparison.OrdinalIgnoreCase) ||
                   qn.Contains("Molten One's Gift", StringComparison.OrdinalIgnoreCase) ||
                   (qn.Contains("Tattoo", StringComparison.OrdinalIgnoreCase) && !qn.Contains("Blank", StringComparison.OrdinalIgnoreCase)) ||
                   qm.Contains("SnakeLadyPotionConsumable", StringComparison.OrdinalIgnoreCase) ||
                   qm.Contains("Act4/Tattoo", StringComparison.OrdinalIgnoreCase) ||
                   qm.Contains("BlindBeastSkillBook", StringComparison.OrdinalIgnoreCase) ||
                   qm.Contains("FrozenPrisonerSkillBook", StringComparison.OrdinalIgnoreCase) ||
                   qm.Contains("TitansHeart", StringComparison.OrdinalIgnoreCase) ||
                   qm.Contains("QuestItems/Gallows/Endgame/Breachstone", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsIgnoredNonGear(Item item)
        {
            if (item == null || !item.IsValid) return true;
            if (IsPermanentQuestConsumable(item))
                return true;
            string name = item.FullName ?? item.Name ?? string.Empty;
            string cls = item.Class ?? string.Empty;
            string meta = item.Metadata ?? string.Empty;

            // Strictly ignore Unidentified-Premium Unique Jewels & Items (Voices, Megalomaniac, From Nothing, etc.)
            // so AutoIdentifyAndEquipTask NEVER uses a Scroll of Wisdom on them!
            if (Poe2LootTriageEngine.IsStashUnidUnique(item) ||
                Poe2LootTriageEngine.IsHighValueSpecialDrop(name, cls, meta))
            {
                return true;
            }

            // Strictly ignore Uncut Skill Gems, Spirit Gems, Support Gems, and all gem items
            if (name.Contains("Uncut", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Gem", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("Gems", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Skill Gem", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // Strictly ignore non-gear items
            if (cls.Contains("Currency", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Quest", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("Quest", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Scroll", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Socketable", StringComparison.OrdinalIgnoreCase) ||
                Poe2LootTriageEngine.IsSocketableOrRuneItem(name, cls, meta) ||
                cls.Contains("Map", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Flask", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Charm", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Jewel", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Relic", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Waystone", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Tablet", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Ultimatum", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Barya", StringComparison.OrdinalIgnoreCase) ||
                item.Components?.UltimatumKeyComponent != null)
            {
                return true;
            }

            return false;
        }

        internal static bool IsWitchIdentifyCandidate(Item item)
        {
            if (item == null || !item.IsValid)
                return false;

            if (item.IsIdentified || item.IsCorrupted || item.IsMirrored)
                return false;

            // Allow identifying Magic flasks of same or higher base tier than equipped, and Magic Charms
            string itemCls = item.Class ?? string.Empty;
            if (itemCls.Contains("Charm", StringComparison.OrdinalIgnoreCase) ||
                itemCls.Contains("UtilityFlask", StringComparison.OrdinalIgnoreCase) ||
                (item.Name ?? string.Empty).Contains("Charm", StringComparison.OrdinalIgnoreCase))
            {
                if (item.Rarity != Rarity.Magic)
                    return false;
                int pLvl = LokiPoe.Me?.Level ?? 1;
                return item.RequiredLevel <= pLvl;
            }
            if (itemCls.Contains("Flask", StringComparison.OrdinalIgnoreCase))
            {
                if (item.Rarity != Rarity.Magic)
                    return false;
                var eqFlask = GetEquippedFlask(item);
                int eqReq = eqFlask?.RequiredLevel ?? 0;
                int pLvl = LokiPoe.Me?.Level ?? 1;
                return item.RequiredLevel <= pLvl && item.RequiredLevel >= eqReq;
            }

            // Allow identifying Rare (non-Unique) Jewels in field/town; Unique Jewels are protected by IsStashUnidUnique
            if (itemCls.Contains("Jewel", StringComparison.OrdinalIgnoreCase))
            {
                return item.Rarity == Rarity.Rare && !Poe2LootTriageEngine.IsStashUnidUnique(item);
            }

            if (IsIgnoredNonGear(item))
                return false;

            // Never identify StashUnid Uniques (Unidentified Jewels, Voices, Megalomaniac, From Nothing, etc.)
            if (Poe2LootTriageEngine.IsStashUnidUnique(item))
                return false;

            var pComp = LokiPoe.Me?.Components?.PlayerComponent;
            int playerStr = pComp?.Strength ?? 0;
            int playerDex = pComp?.Dexterity ?? 0;
            int playerInt = pComp?.Intelligence ?? 0;
            int playerLevel = LokiPoe.Me?.Level ?? 1;

            // Base item requirements verification
            if (item.RequiredLevel > playerLevel)
                return false;
            if (item.RequiredStr > playerStr || item.RequiredDex > playerDex || item.RequiredInt > playerInt)
                return false;

            string cls = item.Class ?? string.Empty;

            // Reject off-class martial weapons
            if (Poe2LootTriageEngine.IsOffClassMartialWeapon(item))
                return false;

            // Pre-check against what is already equipped so we don't waste Scrolls of Wisdom or time
            // identifying items that have almost no chance of beating the currently equipped gear.
            var targetControl = GetTargetEquipmentControl(item, out string idSlotName);
            if (string.Equals(idSlotName, "PrimaryOffHand", StringComparison.OrdinalIgnoreCase))
            {
                var mainHandItem = LokiPoe.InGameState.InventoryUi.InventoryControl_PrimaryMainHand?.Inventory?.Items?.FirstOrDefault();
                if (mainHandItem != null && mainHandItem.IsValid &&
                    Poe2LootTriageEngine.IsOffHandBlockedByTwoHandedMainHand(mainHandItem.Class, cls))
                {
                    return false;
                }
            }
            var equipped = targetControl?.Inventory?.Items?.FirstOrDefault();
            if (equipped != null && equipped.IsValid && item.Rarity == Rarity.Magic)
            {
                if (equipped.Rarity == Rarity.Rare || equipped.Rarity == Rarity.Unique)
                    return false;

                if (equipped.Rarity == Rarity.Magic &&
                    item.ItemLevel <= equipped.ItemLevel &&
                    item.RequiredLevel <= equipped.RequiredLevel)
                {
                    return false;
                }
            }

            // Profile-aware weapons: match PreferredWeaponClasses for non-Witch profiles, or Wand/Sceptre/Focus for Witch
            if (Poe2LootTriageEngine.HasActiveNonWitchProfile(out _, out var activeWeaponStage))
            {
                if (Poe2LootTriageEngine.MatchesPreferredWeaponClass(cls, activeWeaponStage))
                    return true;
            }
            else if (cls.Contains("Wand", StringComparison.OrdinalIgnoreCase) ||
                     cls.Contains("Sceptre", StringComparison.OrdinalIgnoreCase) ||
                     cls.Contains("Focus", StringComparison.OrdinalIgnoreCase) ||
                     (item.Name != null && item.Name.Contains("Focus", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            // Armour: must match active profile attribute/defense archetype;
            // leave off-archetype armour unidentified for 6x gold!
            if (cls.Contains("Body Armour", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Boots", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Helmet", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Gloves", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Shield", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Targe", StringComparison.OrdinalIgnoreCase))
            {
                if (!Poe2LootTriageEngine.IsUnidentifiedArmourAttributeCompatible(item))
                {
                    return false;
                }
                return true;
            }

            // Jewellery: Amulet, Ring, Belt
            if (cls.Contains("Belt", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Amulet", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Ring", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return false;
        }

        public static bool IsWitchEquipItem(Item item)
        {
            if (item == null || !item.IsValid || IsIgnoredNonGear(item))
                return false;

            if (Poe2LootTriageEngine.IsOffClassMartialWeapon(item))
                return false;

            string cls = item.Class ?? string.Empty;
            string name = item.Name ?? string.Empty;

            if (cls.Contains("Body Armour", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Boots", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Helmet", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Gloves", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Shield", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Targe", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Belt", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Amulet", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Ring", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (Poe2LootTriageEngine.HasActiveNonWitchProfile(out _, out var activeStage))
            {
                return Poe2LootTriageEngine.MatchesPreferredWeaponClass(cls, activeStage);
            }

            if (cls.Contains("Wand", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Sceptre", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Focus", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Focus", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (cls.Contains("Staff", StringComparison.OrdinalIgnoreCase))
            {
                var witchStage = Poe2BuildProfileEngine.GetActiveStage(ForbiddenRitesSettings.Instance);
                if (witchStage?.PreferredWeaponClasses != null &&
                    witchStage.PreferredWeaponClasses.Any(wc => string.Equals(wc?.Trim(), "Staff", StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }
            }

            return false;
        }

        public static InventoryControlWrapper GetTargetEquipmentControl(Item item, out string slotName)
        {
            slotName = "Unknown";
            if (item == null) return null;

            string cls = item.Class ?? string.Empty;
            if (cls.Contains("Body Armour", StringComparison.OrdinalIgnoreCase))
            {
                slotName = "Chest";
                return LokiPoe.InGameState.InventoryUi.InventoryControl_Chest;
            }
            if (cls.Contains("Boots", StringComparison.OrdinalIgnoreCase))
            {
                slotName = "Boots";
                return LokiPoe.InGameState.InventoryUi.InventoryControl_Boots;
            }
            if (cls.Contains("Helmet", StringComparison.OrdinalIgnoreCase))
            {
                slotName = "Head";
                return LokiPoe.InGameState.InventoryUi.InventoryControl_Head;
            }
            if (cls.Contains("Gloves", StringComparison.OrdinalIgnoreCase))
            {
                slotName = "Gloves";
                return LokiPoe.InGameState.InventoryUi.InventoryControl_Gloves;
            }
            if (cls.Contains("Belt", StringComparison.OrdinalIgnoreCase))
            {
                slotName = "Belt";
                return LokiPoe.InGameState.InventoryUi.InventoryControl_Belt;
            }
            if (cls.Contains("Amulet", StringComparison.OrdinalIgnoreCase))
            {
                slotName = "Neck";
                return LokiPoe.InGameState.InventoryUi.InventoryControl_Neck;
            }
            if (cls.Contains("Ring", StringComparison.OrdinalIgnoreCase))
            {
                var leftCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_LeftRing;
                var rightCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_RightRing;

                bool leftEmpty = (leftCtrl?.Inventory?.Items?.Count ?? 0) == 0;
                bool rightEmpty = (rightCtrl?.Inventory?.Items?.Count ?? 0) == 0;

                if (leftEmpty)
                {
                    slotName = "LeftRing";
                    return leftCtrl;
                }
                if (rightEmpty)
                {
                    slotName = "RightRing";
                    return rightCtrl;
                }

                // Both occupied: target the ring with lower score so the weaker equipped ring is replaced first!
                Item leftRing = leftCtrl?.Inventory?.Items?.FirstOrDefault();
                Item rightRing = rightCtrl?.Inventory?.Items?.FirstOrDefault();

                double leftScore = leftRing != null ? Poe2LootTriageEngine.ComputeWitchWeightedScore(leftRing) : double.MaxValue;
                double rightScore = rightRing != null ? Poe2LootTriageEngine.ComputeWitchWeightedScore(rightRing) : double.MaxValue;

                if (leftScore <= rightScore)
                {
                    slotName = "LeftRing";
                    return leftCtrl;
                }
                else
                {
                    slotName = "RightRing";
                    return rightCtrl;
                }
            }
            if (cls.Contains("Wand", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Bow", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Quarterstaff", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Staff", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Mace", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Sword", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Axe", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Spear", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Flail", StringComparison.OrdinalIgnoreCase))
            {
                slotName = "PrimaryMainHand";
                return LokiPoe.InGameState.InventoryUi.InventoryControl_PrimaryMainHand;
            }
            if (cls.Contains("Sceptre", StringComparison.OrdinalIgnoreCase))
            {
                // In PoE2 Witch builds, Sceptre is strictly an OffHand stat/spirit/minion stick alongside a MainHand Wand!
                // It must NEVER replace the MainHand Wand (preventing dual-sceptre weapon setups).
                slotName = "PrimaryOffHand";
                return LokiPoe.InGameState.InventoryUi.InventoryControl_PrimaryOffHand;
            }
            if (cls.Contains("Focus", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Shield", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Targe", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Quiver", StringComparison.OrdinalIgnoreCase))
            {
                slotName = "PrimaryOffHand";
                return LokiPoe.InGameState.InventoryUi.InventoryControl_PrimaryOffHand;
            }

            return null;
        }
    }

    // =========================================================================
    // TASK: TownVendorAndStashTask — Stash Currency & Vendor Unwanted Gear in Town
    // =========================================================================
}
