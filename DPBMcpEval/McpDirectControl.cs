using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using DreamPoeBot.Loki.Bot;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.GameData;
using DreamPoeBot.Loki.Game.Objects;

namespace McpEval
{
    /// <summary>
    /// Safe, serialized direct in-game action handlers for Antigravity when DPB2's autonomous bot loop is STOPPED.
    /// Every mutating action verifies !BotManager.IsRunning, acquires a process-wide semaphore,
    /// temporarily enables ProcessHookManager, and guarantees ClearAllKeyStates() + Disable() in finally.
    /// </summary>
    internal static class McpDirectControl
    {
        private static readonly SemaphoreSlim ActionLock = new SemaphoreSlim(1, 1);

        private sealed class StashSlotMatch
        {
            public string Source { get; set; }
            public InventoryControlWrapper Control { get; set; }
            public Item Item { get; set; }
            public bool IsSingleSlot { get; set; }
        }

        public static object GetStashInfo()
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null)
                return new { ok = false, inGame = false, error = "Not in game." };

            bool stashOpen = false;
            bool invOpen = false;
            string currentTabName = string.Empty;
            var tabs = new List<object>();
            var items = new List<object>();
            string tabMode = "none";

            try { invOpen = LokiPoe.InGameState.InventoryUi.IsOpened; } catch { }
            try { stashOpen = LokiPoe.InGameState.StashUi.IsOpened; } catch { }

            try
            {
                var stashTabs = LokiPoe.InstanceInfo.StashTabs;
                if (stashTabs != null)
                {
                    foreach (var t in stashTabs)
                    {
                        if (t == null) continue;
                        tabs.Add(new
                        {
                            displayIndex = t.DisplayIndex,
                            displayName = t.DisplayName,
                            tabType = t.TabType.ToString(),
                            isPremium = t.IsPremium
                        });
                    }
                }
            }
            catch { }

            if (stashOpen)
            {
                try
                {
                    currentTabName = LokiPoe.InGameState.StashUi.TabControl?.CurrentTabName ?? string.Empty;
                }
                catch { }

                var curItems = ReadCurrencyTabMatches();
                if (curItems.Count > 0)
                {
                    tabMode = "CurrencyTab";
                    foreach (var m in curItems)
                    {
                        items.Add(new
                        {
                            source = m.Source,
                            localId = m.Item.LocalId,
                            name = m.Item.FullName ?? m.Item.Name,
                            itemClass = m.Item.Class,
                            rarity = m.Item.Rarity.ToString(),
                            stack = m.Item.StackCount
                        });
                    }
                }
                else
                {
                    tabMode = "InventoryControl";
                    try
                    {
                        var inv = LokiPoe.InGameState.StashUi.InventoryControl?.Inventory;
                        if (inv?.Items != null)
                        {
                            foreach (var it in inv.Items.Take(200))
                            {
                                if (it == null || !it.IsValid) continue;
                                items.Add(new
                                {
                                    source = "StashUi.InventoryControl",
                                    localId = it.LocalId,
                                    name = it.FullName ?? it.Name,
                                    itemClass = it.Class,
                                    rarity = it.Rarity.ToString(),
                                    stack = it.StackCount,
                                    x = it.LocationTopLeft.X,
                                    y = it.LocationTopLeft.Y
                                });
                            }
                        }
                    }
                    catch { }
                }
            }

            return new
            {
                ok = true,
                inGame = true,
                botRunning = SafeIsBotRunning(),
                hookEnabled = SafeIsHookEnabled(),
                stashOpen,
                inventoryOpen = invOpen,
                currentTabName,
                tabMode,
                tabs,
                itemCount = items.Count,
                items
            };
        }

        public static async Task<object> SwitchStashTabAsync(string tabName)
        {
            if (string.IsNullOrWhiteSpace(tabName))
                return new { ok = false, action = "switch_stash_tab", error = "tabName is required." };

            return await RunGuardedActionAsync("switch_stash_tab", async () =>
            {
                if (!LokiPoe.InGameState.StashUi.IsOpened)
                    return new { ok = false, action = "switch_stash_tab", error = "Stash UI is not open." };

                var tc = LokiPoe.InGameState.StashUi.TabControl;
                if (tc == null)
                    return new { ok = false, action = "switch_stash_tab", error = "Stash TabControl unavailable." };

                string before = tc.CurrentTabName ?? string.Empty;
                if (string.Equals(before, tabName, StringComparison.OrdinalIgnoreCase))
                {
                    return new
                    {
                        ok = true,
                        action = "switch_stash_tab",
                        beforeTab = before,
                        afterTab = before,
                        alreadyOnTab = true
                    };
                }

                var result = tc.SwitchToTabMouse(tabName);
                await Task.Delay(300).ConfigureAwait(false);
                string after = tc.CurrentTabName ?? string.Empty;

                return new
                {
                    ok = string.Equals(after, tabName, StringComparison.OrdinalIgnoreCase),
                    action = "switch_stash_tab",
                    result = result.ToString(),
                    beforeTab = before,
                    afterTab = after
                };
            }).ConfigureAwait(false);
        }

        public static async Task<object> StashWithdrawAsync(string itemName, int amount, string tabName)
        {
            if (string.IsNullOrWhiteSpace(itemName))
                return new { ok = false, action = "stash_withdraw", error = "itemName is required." };
            if (amount < 1)
                amount = 1;

            return await RunGuardedActionAsync("stash_withdraw", async () =>
            {
                if (!LokiPoe.InGameState.StashUi.IsOpened)
                    return new { ok = false, action = "stash_withdraw", error = "Stash UI is not open." };
                if (!LokiPoe.InGameState.InventoryUi.IsOpened)
                    return new { ok = false, action = "stash_withdraw", error = "Inventory UI is not open." };

                if (LokiPoe.InGameState.CursorItemOverlay.IsOpened)
                    return new { ok = false, action = "stash_withdraw", error = "Cursor already holds an item; clear cursor first." };

                if (!string.IsNullOrWhiteSpace(tabName))
                {
                    var tc = LokiPoe.InGameState.StashUi.TabControl;
                    if (tc != null && !string.Equals(tc.CurrentTabName, tabName, StringComparison.OrdinalIgnoreCase))
                    {
                        tc.SwitchToTabMouse(tabName);
                        await Task.Delay(350).ConfigureAwait(false);
                    }
                }

                string currentTab = LokiPoe.InGameState.StashUi.TabControl?.CurrentTabName ?? string.Empty;
                var invCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
                if (invCtrl?.Inventory == null)
                    return new { ok = false, action = "stash_withdraw", error = "InventoryControl_Main unavailable." };

                var match = FindBestStashMatch(itemName);
                if (match == null)
                    return new { ok = false, action = "stash_withdraw", currentTab, error = $"No item matching '{itemName}' found in open tab '{currentTab}'." };

                int beforeStash = CountMatchingInStash(match.Item.Name);
                int beforeInv = CountMatchingInInventory(invCtrl, match.Item.Name);
                string resolvedName = match.Item.FullName ?? match.Item.Name;
                int stackCount = Math.Max(1, match.Item.StackCount);
                int take = Math.Min(amount, stackCount);

                string moveMethod;
                string moveResult;
                string placeResult = "not_needed";
                string rollbackResult = "none";

                if (take >= stackCount)
                {
                    moveMethod = "FastMove";
                    moveResult = (match.IsSingleSlot
                        ? match.Control.FastMove(true, true, false)
                        : match.Control.FastMove(match.Item.LocalId, true, true)).ToString();
                    await Task.Delay(250).ConfigureAwait(false);
                }
                else
                {
                    moveMethod = "SplitStack";
                    moveResult = (match.IsSingleSlot
                        ? match.Control.SplitStack(take, true)
                        : match.Control.SplitStack(match.Item.LocalId, take, true)).ToString();

                    if (!await WaitForCursorStateAsync(true, 1000).ConfigureAwait(false))
                    {
                        return new
                        {
                            ok = false,
                            action = "stash_withdraw",
                            currentTab,
                            itemName = resolvedName,
                            requested = amount,
                            moveMethod,
                            moveResult,
                            beforeStash,
                            afterStash = CountMatchingInStash(match.Item.Name),
                            beforeInv,
                            afterInv = CountMatchingInInventory(invCtrl, match.Item.Name),
                            error = "SplitStack did not place item onto cursor."
                        };
                    }

                    // Prefer merging into an existing partial stack in main inventory, otherwise place in first free slot.
                    var cursorItem = LokiPoe.InGameState.CursorItemOverlay.Item;
                    var mergeTarget = cursorItem == null ? null : invCtrl.Inventory.Items
                        .FirstOrDefault(i => i != null && i.IsValid &&
                                             string.Equals(i.Name, cursorItem.Name, StringComparison.OrdinalIgnoreCase) &&
                                             i.MaxStackCount > 1 &&
                                             i.StackCount + cursorItem.StackCount <= i.MaxStackCount);

                    if (mergeTarget != null)
                    {
                        placeResult = "ApplyCursorTo:" + invCtrl.ApplyCursorTo(mergeTarget.LocalId, true).ToString();
                    }
                    else
                    {
                        int sizeX = cursorItem != null ? Math.Max(1, cursorItem.Size.X) : 1;
                        int sizeY = cursorItem != null ? Math.Max(1, cursorItem.Size.Y) : 1;
                        if (invCtrl.Inventory.CanFitItem(sizeX, sizeY, out int fx, out int fy))
                        {
                            placeResult = "PlaceCursorInto:" + invCtrl.PlaceCursorInto(fx, fy, false, true).ToString();
                        }
                        else
                        {
                            placeResult = "no_free_slot";
                        }
                    }

                    await WaitForCursorStateAsync(false, 800).ConfigureAwait(false);

                    // Safe rollback: never leave an item stranded on the cursor.
                    if (LokiPoe.InGameState.CursorItemOverlay.IsOpened)
                    {
                        rollbackResult = match.Control.PlaceCursorInto(false, true).ToString();
                        await WaitForCursorStateAsync(false, 600).ConfigureAwait(false);
                    }
                }

                int afterStash = CountMatchingInStash(match.Item.Name);
                int afterInv = CountMatchingInInventory(invCtrl, match.Item.Name);
                bool cursorClear = !LokiPoe.InGameState.CursorItemOverlay.IsOpened;
                bool ok = cursorClear && afterInv >= beforeInv + take;

                return new
                {
                    ok,
                    action = "stash_withdraw",
                    currentTab,
                    itemName = resolvedName,
                    requested = amount,
                    attempted = take,
                    moveMethod,
                    moveResult,
                    placeResult,
                    rollbackResult,
                    beforeStash,
                    afterStash,
                    beforeInv,
                    afterInv,
                    cursorClear
                };
            }).ConfigureAwait(false);
        }

        public static async Task<object> StashDepositAsync(string itemName, int amount, string tabName)
        {
            if (string.IsNullOrWhiteSpace(itemName))
                return new { ok = false, action = "stash_deposit", error = "itemName is required." };

            return await RunGuardedActionAsync("stash_deposit", async () =>
            {
                if (!LokiPoe.InGameState.StashUi.IsOpened)
                    return new { ok = false, action = "stash_deposit", error = "Stash UI is not open." };
                if (!LokiPoe.InGameState.InventoryUi.IsOpened)
                    return new { ok = false, action = "stash_deposit", error = "Inventory UI is not open." };
                if (LokiPoe.InGameState.CursorItemOverlay.IsOpened)
                    return new { ok = false, action = "stash_deposit", error = "Cursor already holds an item; clear cursor first." };

                if (!string.IsNullOrWhiteSpace(tabName))
                {
                    var tc = LokiPoe.InGameState.StashUi.TabControl;
                    if (tc != null && !string.Equals(tc.CurrentTabName, tabName, StringComparison.OrdinalIgnoreCase))
                    {
                        tc.SwitchToTabMouse(tabName);
                        await Task.Delay(350).ConfigureAwait(false);
                    }
                }

                string currentTab = LokiPoe.InGameState.StashUi.TabControl?.CurrentTabName ?? string.Empty;
                var invCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
                if (invCtrl?.Inventory?.Items == null)
                    return new { ok = false, action = "stash_deposit", error = "InventoryControl_Main unavailable." };

                var matchingInvItems = FindMatchingItems(invCtrl.Inventory.Items, itemName);
                if (matchingInvItems.Count == 0)
                    return new { ok = false, action = "stash_deposit", currentTab, error = $"No item matching '{itemName}' found in main inventory." };

                string canonicalName = matchingInvItems[0].Name;
                int beforeInv = CountMatchingInInventory(invCtrl, canonicalName);
                int beforeStash = CountMatchingInStash(canonicalName);
                int targetAmount = amount <= 0 ? beforeInv : Math.Min(amount, beforeInv);
                int remaining = targetAmount;
                var ops = new List<object>();
                string rollbackResult = "none";

                foreach (var it in matchingInvItems)
                {
                    if (remaining <= 0) break;
                    if (it == null || !it.IsValid) continue;

                    int stack = Math.Max(1, it.StackCount);
                    if (remaining >= stack)
                    {
                        var res = invCtrl.FastMove(it.LocalId, true, true);
                        ops.Add(new { method = "FastMove", localId = it.LocalId, qty = stack, result = res.ToString() });
                        remaining -= stack;
                        await Task.Delay(200).ConfigureAwait(false);
                    }
                    else
                    {
                        var splitRes = invCtrl.SplitStack(it.LocalId, remaining, true);
                        if (!await WaitForCursorStateAsync(true, 1000).ConfigureAwait(false))
                        {
                            ops.Add(new { method = "SplitStack", localId = it.LocalId, qty = remaining, result = splitRes.ToString(), error = "cursor_not_opened" });
                            break;
                        }

                        var stashTarget = FindBestStashMatch(canonicalName);
                        string placeRes;
                        if (stashTarget != null)
                        {
                            placeRes = stashTarget.IsSingleSlot
                                ? stashTarget.Control.PlaceCursorInto(true, true).ToString()
                                : stashTarget.Control.ApplyCursorTo(stashTarget.Item.LocalId, true).ToString();
                        }
                        else if (LokiPoe.InGameState.StashUi.InventoryControl?.Inventory != null &&
                                 LokiPoe.InGameState.StashUi.InventoryControl.Inventory.CanFitItem(
                                     Math.Max(1, it.Size.X), Math.Max(1, it.Size.Y), out int sx, out int sy))
                        {
                            placeRes = LokiPoe.InGameState.StashUi.InventoryControl.PlaceCursorInto(sx, sy, false, true).ToString();
                        }
                        else
                        {
                            placeRes = "no_target_slot";
                        }

                        await WaitForCursorStateAsync(false, 800).ConfigureAwait(false);
                        if (LokiPoe.InGameState.CursorItemOverlay.IsOpened)
                        {
                            rollbackResult = invCtrl.PlaceCursorInto(it.LocationTopLeft.X, it.LocationTopLeft.Y, false, true).ToString();
                            await WaitForCursorStateAsync(false, 600).ConfigureAwait(false);
                        }

                        ops.Add(new { method = "SplitStack", localId = it.LocalId, qty = remaining, split = splitRes.ToString(), place = placeRes });
                        remaining = 0;
                    }
                }

                int afterInv = CountMatchingInInventory(invCtrl, canonicalName);
                int afterStash = CountMatchingInStash(canonicalName);
                bool cursorClear = !LokiPoe.InGameState.CursorItemOverlay.IsOpened;
                bool ok = cursorClear && (beforeInv - afterInv) >= targetAmount;

                return new
                {
                    ok,
                    action = "stash_deposit",
                    currentTab,
                    itemName = canonicalName,
                    requested = amount,
                    attempted = targetAmount,
                    beforeInv,
                    afterInv,
                    beforeStash,
                    afterStash,
                    rollbackResult,
                    cursorClear,
                    operations = ops
                };
            }).ConfigureAwait(false);
        }

        private static async Task<object> RunGuardedActionAsync(string actionName, Func<Task<object>> body)
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null)
                return new { ok = false, action = actionName, error = "Not in game." };
            if (LokiPoe.Me.IsDead)
                return new { ok = false, action = actionName, error = "Character is dead." };
            if (SafeIsBotRunning())
                return new { ok = false, action = actionName, error = "DPB2 bot is currently running. Stop DPB2 before issuing direct control actions." };

            if (!await ActionLock.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false))
                return new { ok = false, action = actionName, error = "Another direct control action is already in progress." };

            bool enabledByUs = false;
            try
            {
                if (!LokiPoe.ProcessHookManager.IsEnabled)
                {
                    LokiPoe.ProcessHookManager.Enable();
                    enabledByUs = true;
                    await Task.Delay(50).ConfigureAwait(false);
                }

                return await body().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                return new { ok = false, action = actionName, error = ex.Message };
            }
            finally
            {
                try { LokiPoe.ProcessHookManager.ClearAllKeyStates(); } catch { }
                if (enabledByUs)
                {
                    try { LokiPoe.ProcessHookManager.Disable(); } catch { }
                }
                ActionLock.Release();
            }
        }

        private static async Task<bool> WaitForCursorStateAsync(bool expectedOpen, int timeoutMs)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                try
                {
                    if (LokiPoe.InGameState.CursorItemOverlay.IsOpened == expectedOpen)
                        return true;
                }
                catch { }
                await Task.Delay(40).ConfigureAwait(false);
            }
            return false;
        }

        private static List<StashSlotMatch> ReadCurrencyTabMatches()
        {
            var results = new List<StashSlotMatch>();
            try
            {
                var curTabType = typeof(LokiPoe.InGameState.StashUi.CurrencyTab);
                var props = curTabType.GetProperties(BindingFlags.Public | BindingFlags.Static);
                foreach (var p in props)
                {
                    if (p.PropertyType != typeof(InventoryControlWrapper)) continue;
                    try
                    {
                        var ctrl = p.GetValue(null) as InventoryControlWrapper;
                        if (ctrl == null) continue;
                        var item = ctrl.CustomTabItem;
                        if (item == null || !item.IsValid) continue;
                        results.Add(new StashSlotMatch
                        {
                            Source = "CurrencyTab." + p.Name,
                            Control = ctrl,
                            Item = item,
                            IsSingleSlot = true
                        });
                    }
                    catch { }
                }
            }
            catch { }
            return results;
        }

        private static StashSlotMatch FindBestStashMatch(string query)
        {
            var cur = ReadCurrencyTabMatches();
            var curMatch = cur.FirstOrDefault(m => IsExactMatch(m.Item, query))
                           ?? cur.FirstOrDefault(m => IsSubstringMatch(m.Item, query));
            if (curMatch != null) return curMatch;

            try
            {
                var invCtrl = LokiPoe.InGameState.StashUi.InventoryControl;
                var items = invCtrl?.Inventory?.Items;
                if (items != null)
                {
                    var matching = FindMatchingItems(items, query);
                    if (matching.Count > 0)
                    {
                        return new StashSlotMatch
                        {
                            Source = "StashUi.InventoryControl",
                            Control = invCtrl,
                            Item = matching[0],
                            IsSingleSlot = false
                        };
                    }
                }
            }
            catch { }

            return null;
        }

        private static List<Item> FindMatchingItems(IEnumerable<Item> items, string query)
        {
            if (items == null) return new List<Item>();
            var valid = items.Where(i => i != null && i.IsValid).ToList();
            var exact = valid.Where(i => IsExactMatch(i, query)).ToList();
            if (exact.Count > 0) return exact;
            return valid.Where(i => IsSubstringMatch(i, query)).ToList();
        }

        private static bool IsExactMatch(Item item, string query)
        {
            if (item == null || string.IsNullOrWhiteSpace(query)) return false;
            return string.Equals(item.Name, query, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(item.FullName, query, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsSubstringMatch(Item item, string query)
        {
            if (item == null || string.IsNullOrWhiteSpace(query)) return false;
            return (!string.IsNullOrEmpty(item.Name) && item.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) ||
                   (!string.IsNullOrEmpty(item.FullName) && item.FullName.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static int CountMatchingInStash(string exactName)
        {
            int total = 0;
            foreach (var m in ReadCurrencyTabMatches())
            {
                if (string.Equals(m.Item.Name, exactName, StringComparison.OrdinalIgnoreCase))
                    total += Math.Max(1, m.Item.StackCount);
            }
            try
            {
                var inv = LokiPoe.InGameState.StashUi.InventoryControl?.Inventory;
                if (inv?.Items != null)
                {
                    foreach (var it in inv.Items)
                    {
                        if (it != null && it.IsValid && string.Equals(it.Name, exactName, StringComparison.OrdinalIgnoreCase))
                            total += Math.Max(1, it.StackCount);
                    }
                }
            }
            catch { }
            return total;
        }

        private static int CountMatchingInInventory(InventoryControlWrapper invCtrl, string exactName)
        {
            try
            {
                if (invCtrl?.Inventory?.Items == null) return 0;
                return invCtrl.Inventory.Items
                    .Where(i => i != null && i.IsValid && string.Equals(i.Name, exactName, StringComparison.OrdinalIgnoreCase))
                    .Sum(i => Math.Max(1, i.StackCount));
            }
            catch
            {
                return 0;
            }
        }

        private static bool SafeIsBotRunning()
        {
            try { return BotManager.IsRunning; } catch { return false; }
        }

        private static bool SafeIsHookEnabled()
        {
            try { return LokiPoe.ProcessHookManager.IsEnabled; } catch { return false; }
        }
    }
}
