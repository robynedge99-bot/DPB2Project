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
    public sealed class AutoIdentifyAndEquipTask : ITask
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();
        private readonly Stopwatch _runSw = Stopwatch.StartNew();
        private static readonly HashSet<int> _failedEquipItemIds = new HashSet<int>();
        internal static bool HasFailedEquipAttempt(int localId) => _failedEquipItemIds.Contains(localId);
        private static readonly HashSet<string> _failedCharmNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> _failedFieldFlaskKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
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
                var bpLocalIds = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items
                    ?.Where(i => i != null)
                    .Select(i => i.LocalId)
                    .ToHashSet();
                if (bpLocalIds != null)
                    _failedEquipItemIds.RemoveWhere(id => !bpLocalIds.Contains(id));
                _failedFieldFlaskKeys.Clear();
                _failedIdentifyItemIds.Clear();
                _failedFieldDropItemIds.Clear();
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
                    .Count(m => m != null && m.IsValid && !m.IsDead && m.IsHostile && m.Distance <= 45f && !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m));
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

            if (unidCandidates.Count > 0)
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

            // 1b. Flask & Charm step: equip higher-tier or Magic-over-Normal Life/Mana flasks and Charms (UtilityFlask -> InventoryControl_Charm1)
            var flaskCandidate = items.FirstOrDefault(i =>
                i != null &&
                i.IsValid &&
                i.IsIdentified &&
                !_failedEquipItemIds.Contains(i.LocalId) &&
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

                var flaskCtrl = isCharm
                    ? LokiPoe.InGameState.InventoryUi.InventoryControl_Charm1
                    : (isLife
                        ? LokiPoe.InGameState.InventoryUi.InventoryControl_FlasksLife
                        : LokiPoe.InGameState.InventoryUi.InventoryControl_FlasksMana);

                var eqFlask = isCharm
                    ? flaskCtrl?.Inventory?.Items?.FirstOrDefault(x => x != null && x.IsValid &&
                        ((x.Class ?? string.Empty).Contains("UtilityFlask", StringComparison.OrdinalIgnoreCase) ||
                         (x.Class ?? string.Empty).Contains("Charm", StringComparison.OrdinalIgnoreCase) ||
                         (x.FullName ?? x.Name ?? string.Empty).Contains("Charm", StringComparison.OrdinalIgnoreCase)))
                    : GetEquippedFlask(flaskCandidate);

                bool fits = false;
                try { fits = flaskCandidate.FitsEquipRequirements; } catch { }

                bool isColdCharmUpgrade = isCharm && eqFlask != null &&
                    (fName.Contains("Sapphire Charm", StringComparison.OrdinalIgnoreCase) ||
                     fName.Contains("Thawing Charm", StringComparison.OrdinalIgnoreCase)) &&
                    !(eqFlask.FullName ?? eqFlask.Name ?? string.Empty).Contains("Sapphire Charm", StringComparison.OrdinalIgnoreCase) &&
                    !(eqFlask.FullName ?? eqFlask.Name ?? string.Empty).Contains("Thawing Charm", StringComparison.OrdinalIgnoreCase);

                bool isUpgrade = fits &&
                    !(isCharm && _failedCharmNames.Contains(fName)) &&
                    (eqFlask == null ||
                    isColdCharmUpgrade ||
                    flaskCandidate.RequiredLevel > eqFlask.RequiredLevel ||
                    (flaskCandidate.RequiredLevel == eqFlask.RequiredLevel && flaskCandidate.Rarity > eqFlask.Rarity));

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
                    }

                    Log.InfoFormat("[AutoIdentifyAndEquipTask] Equipping upgrade {0} '{1}' (ReqLvl={2}, {3})...",
                        isCharm ? "charm" : "flask", fName, flaskCandidate.RequiredLevel, flaskCandidate.Rarity);
                    int oldFlaskId = eqFlask?.LocalId ?? -1;
                    mainControl.Pickup(flaskCandidate.LocalId);
                    await Humanizer.SleepRangeAsync(117, 188);
                    flaskCtrl.PlaceCursorInto(true, true);
                    await Humanizer.SleepRangeAsync(156, 250);
                    var cursorAfter = LokiPoe.InGameState.CursorItemOverlay.Item;
                    bool failedPlace = cursorAfter != null && string.Equals(cursorAfter.FullName ?? cursorAfter.Name, fName, StringComparison.OrdinalIgnoreCase);
                    if (cursorAfter != null)
                    {
                        int placedId = await ClearCursorItemWithPlacedIdAsync(mainControl);
                        if (placedId > 0)
                            _failedEquipItemIds.Add(placedId);
                    }
                    if (failedPlace && isCharm)
                        _failedCharmNames.Add(fName);
                    if (oldFlaskId > 0)
                        _failedEquipItemIds.Add(oldFlaskId);
                    _failedEquipItemIds.Add(flaskCandidate.LocalId);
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
            // Note: PoE2's 5 belt slots (0=FlasksLife, 1=FlasksMana, 2=Charm1, 3=Charm2, 4=Charm3) share a single 5x1 Inventory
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
                    var equippedBeltSlots = new InventoryControlWrapper[]
                    {
                        LokiPoe.InGameState.InventoryUi.InventoryControl_FlasksLife,
                        LokiPoe.InGameState.InventoryUi.InventoryControl_FlasksMana,
                        LokiPoe.InGameState.InventoryUi.InventoryControl_Charm1,
                        LokiPoe.InGameState.InventoryUi.InventoryControl_Charm2,
                        LokiPoe.InGameState.InventoryUi.InventoryControl_Charm3
                    };

                    var sharedBeltItems = equippedBeltSlots[0]?.Inventory?.Items;
                    if (sharedBeltItems != null && sharedBeltItems.Count > 0)
                    {
                        foreach (var eqBeltItem in sharedBeltItems)
                        {
                            if (eqBeltItem == null || !eqBeltItem.IsValid || eqBeltItem.IsCorrupted || !eqBeltItem.IsIdentified)
                                continue;

                            int col = eqBeltItem.LocationTopLeft.X;
                            if (col < 0 || col >= equippedBeltSlots.Length)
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
                                return true;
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

                var targetControl = GetTargetEquipmentControl(item, out string slotName);
                if (targetControl == null || targetControl.Inventory == null)
                    continue;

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
                        targetControl.PlaceCursorInto(true, true);
                        await Humanizer.SleepRangeAsync(195, 312);

                        if (LokiPoe.InGameState.CursorItemOverlay.Item != null)
                        {
                            int placedEmptyFailId = await ClearCursorItemWithPlacedIdAsync(mainControl);
                            if (placedEmptyFailId > 0)
                                _failedEquipItemIds.Add(placedEmptyFailId);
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

        internal static Item GetEquippedFlask(Item candidateFlask)
        {
            if (candidateFlask == null) return null;
            string cls = candidateFlask.Class ?? string.Empty;
            bool isLife = cls.Contains("LifeFlask", StringComparison.OrdinalIgnoreCase) ||
                          (candidateFlask.Name ?? string.Empty).Contains("Life Flask", StringComparison.OrdinalIgnoreCase);
            bool isMana = cls.Contains("ManaFlask", StringComparison.OrdinalIgnoreCase) ||
                          (candidateFlask.Name ?? string.Empty).Contains("Mana Flask", StringComparison.OrdinalIgnoreCase);
            if (!isLife && !isMana) return null;

            var flasksInv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Flasks);
            return flasksInv?.Items?.FirstOrDefault(f => f != null && f.IsValid &&
                ((isLife && ((f.Class ?? string.Empty).Contains("LifeFlask", StringComparison.OrdinalIgnoreCase) ||
                             (f.Name ?? string.Empty).Contains("Life Flask", StringComparison.OrdinalIgnoreCase))) ||
                 (isMana && ((f.Class ?? string.Empty).Contains("ManaFlask", StringComparison.OrdinalIgnoreCase) ||
                             (f.Name ?? string.Empty).Contains("Mana Flask", StringComparison.OrdinalIgnoreCase)))));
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

            // Allow identifying Magic flasks of same or higher base tier than equipped
            string itemCls = item.Class ?? string.Empty;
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
            var targetControl = GetTargetEquipmentControl(item, out _);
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

            // Witch weapons: Wand, Sceptre, Focus
            if (cls.Contains("Wand", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Sceptre", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Focus", StringComparison.OrdinalIgnoreCase) ||
                (item.Name != null && item.Name.Contains("Focus", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            // Armour: must be Intelligence archetype or hybrid Int.
            // Leave pure Strength, pure Dexterity, and hybrid Str/Dex armour unidentified for 6x gold!
            if (cls.Contains("Body Armour", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Boots", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Helmet", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Gloves", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Shield", StringComparison.OrdinalIgnoreCase))
            {
                if ((item.RequiredStr > 0 && item.RequiredInt == 0) ||
                    (item.RequiredDex > 0 && item.RequiredInt == 0))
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

            if (cls.Contains("Wand", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Sceptre", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Focus", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Focus", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Body Armour", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Boots", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Helmet", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Gloves", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Shield", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Belt", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Amulet", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Ring", StringComparison.OrdinalIgnoreCase))
            {
                return true;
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
            if (cls.Contains("Wand", StringComparison.OrdinalIgnoreCase))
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
            if (cls.Contains("Focus", StringComparison.OrdinalIgnoreCase) || cls.Contains("Shield", StringComparison.OrdinalIgnoreCase))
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
