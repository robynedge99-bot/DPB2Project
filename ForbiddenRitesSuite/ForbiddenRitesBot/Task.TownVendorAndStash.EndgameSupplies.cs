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

    }
}
