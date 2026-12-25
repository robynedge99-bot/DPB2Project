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

namespace ForbiddenRitesSuite.Bot
{
    public sealed class NpcDialogTask : ITask
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();
        private static readonly Dictionary<string, int> _yellowTopicClicks = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, int> _subTopicClicks = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> _loreSkippedTopicsInArea = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, List<long>> _noPendingGoodbyeTimestamps = new Dictionary<string, List<long>>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, long> _lastNoPendingGoodbyeLogMs = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        private static readonly Stopwatch _goodbyeLoopSw = Stopwatch.StartNew();
        private static string _lastClickedNonYellowTopicKey = string.Empty;
        private bool _wasDialogOpen;
        private uint _lastAreaHash;

        public const long NoPendingGoodbyeWindowMs = 20_000L;
        public const int NoPendingGoodbyeCircuitBreakerThreshold = 2;

        public static void ClearNoPendingGoodbyeHistoryForTests()
        {
            _noPendingGoodbyeTimestamps.Clear();
            _lastNoPendingGoodbyeLogMs.Clear();
        }

        private static string NormalizeDialogNpcKey(string npcTitle)
        {
            if (string.IsNullOrWhiteSpace(npcTitle))
                return "npc";
            int commaIdx = npcTitle.IndexOf(',');
            string trimmed = commaIdx > 0 ? npcTitle.Substring(0, commaIdx) : npcTitle;
            return trimmed.Trim();
        }

        /// <summary>
        /// Tracks repeated "No pending quests or topics" Goodbye closes per NPC within a sliding window.
        /// Trips the circuit breaker when the same NPC closes with no pending topics >= threshold times.
        /// </summary>
        public static bool RecordNoPendingGoodbye(
            string npcTitle,
            out int countInWindow,
            out bool shouldLog,
            long? nowMsOverride = null,
            long windowMs = NoPendingGoodbyeWindowMs,
            int threshold = NoPendingGoodbyeCircuitBreakerThreshold)
        {
            string key = NormalizeDialogNpcKey(npcTitle);
            long nowMs = nowMsOverride ?? _goodbyeLoopSw.ElapsedMilliseconds;
            if (!_noPendingGoodbyeTimestamps.TryGetValue(key, out var list))
            {
                list = new List<long>();
                _noPendingGoodbyeTimestamps[key] = list;
            }
            list.RemoveAll(t => (nowMs - t) > windowMs);
            list.Add(nowMs);
            countInWindow = list.Count;

            shouldLog = true;
            if (_lastNoPendingGoodbyeLogMs.TryGetValue(key, out long lastLogMs) && (nowMs - lastLogMs) < 3_000L && countInWindow > threshold)
                shouldLog = false;
            else
                _lastNoPendingGoodbyeLogMs[key] = nowMs;

            return countInWindow >= threshold;
        }

        internal static bool HasPendingQuestOrRewardDialog()
        {
            if (!ForbiddenRitesSettings.Instance.AutoAdvanceNpcDialogs)
                return false;
            if (LokiPoe.CurrentWorldArea != null &&
                !LokiPoe.CurrentWorldArea.IsTown &&
                !LokiPoe.CurrentWorldArea.IsHideoutArea &&
                LokiPoe.InGameState.NPCBuyWindowUi.IsOpened)
            {
                return false;
            }
            if (LokiPoe.InGameState.RewardUi.IsOpened)
                return true;
            if (!LokiPoe.InGameState.NpcDialogUi.IsOpened)
                return false;

            if (LokiPoe.InGameState.NpcDialogUi.AcceptQuestWrapper != null ||
                LokiPoe.InGameState.NpcDialogUi.GetAcceptQuest != null ||
                LokiPoe.InGameState.NpcDialogUi.DialogDepth == 2 ||
                LokiPoe.InGameState.NpcDialogUi.ContinueWrapper != null ||
                LokiPoe.InGameState.NpcDialogUi.GetContinue != null)
            {
                return true;
            }

            if (LokiPoe.InGameState.NpcDialogUi.DialogDepth == 1)
            {
                string npcTitle = LokiPoe.InGameState.NpcDialogUi.Title ?? "NPC";
                if (npcTitle.Contains("Madox", StringComparison.OrdinalIgnoreCase) &&
                    !LootAndInteractTask.HasClaimedElderMadoxInCurrentArea())
                {
                    return true;
                }
                var choices = GetSelectableQuestChoices(npcTitle);
                if (TownVendorAndStashTask.IsPendingVendorDialogForTitle(npcTitle) &&
                    !choices.Any(c => c.IsYellow))
                {
                    return false;
                }
                return choices.Count > 0;
            }

            return false;
        }

        private static List<(LokiPoe.InGameState.NpcDialogUi.NpcDialogEntryWrapper Entry, int Score, bool IsYellow)> GetSelectableQuestChoices(string npcTitle)
        {
            var entries = LokiPoe.InGameState.NpcDialogUi.DialogEntries;
            if (entries == null)
                return new List<(LokiPoe.InGameState.NpcDialogUi.NpcDialogEntryWrapper, int, bool)>();

            return entries
                .Where(e => e != null && e.IsDialogChoice && !string.IsNullOrWhiteSpace(e.Text))
                .Select(e => (Entry: e, Score: ScoreDialogChoice(e), IsYellow: IsQuestDialogColor(e.Color) || e.Text.Contains("!") || e.Text.Contains("?")))
                .Where(x => x.Score > 0)
                .Where(x =>
                {
                    string key = $"{npcTitle}:{x.Entry.Text.Trim()}";
                    if (x.IsYellow)
                    {
                        // Active yellow/!/? topics MUST NOT be blocked by HasConversed; cap at 2 clicks per AreaHash
                        return _yellowTopicClicks.GetValueOrDefault(key, 0) < 2;
                    }
                    // Non-yellow reward/buff/follow-up options: avoid already-grayed HasConversed options or topics that already triggered lore skip in this area
                    return !LokiPoe.InGameState.NpcDialogUi.HasConversed(x.Entry.Text) &&
                           !_loreSkippedTopicsInArea.Contains(key) &&
                           _subTopicClicks.GetValueOrDefault(key, 0) < 2;
                })
                .OrderByDescending(x => x.Score)
                .ToList();
        }

        public string Name => "NpcDialogTask";
        public string Description => "Advances open NpcDialogUi quest conversations, accepts quests, and claims quest rewards from RewardUi.";
        public string Author => "Antigravity";
        public string Version => "1.2.0";

        public void Start()
        {
            _yellowTopicClicks.Clear();
            _subTopicClicks.Clear();
            _loreSkippedTopicsInArea.Clear();
            _lastClickedNonYellowTopicKey = string.Empty;
            _wasDialogOpen = false;
        }

        public void Tick()
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null) return;
            uint currentHash = LokiPoe.LocalData.AreaHash;
            if (currentHash != _lastAreaHash)
            {
                _lastAreaHash = currentHash;
                _yellowTopicClicks.Clear();
                _subTopicClicks.Clear();
                _loreSkippedTopicsInArea.Clear();
                _lastClickedNonYellowTopicKey = string.Empty;
                _wasDialogOpen = false;
            }

            bool isOpen = LokiPoe.InGameState.NpcDialogUi.IsOpened;
            if (_wasDialogOpen && !isOpen)
            {
                // Clear sub-dialog choice counts once dialog closes so multi-step turn-ins can re-enter cleanly
                _subTopicClicks.Clear();
            }
            _wasDialogOpen = isOpen;
        }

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
                Log.DebugFormat("[NpcDialogTask] Suppressing shutdown/auth exception: {0}", ex.Message);
                return false;
            }
        }

        private async Task<bool> RunInternalAsync()
        {
            if (!BotManager.IsRunning || !LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return false;

            if (!ForbiddenRitesSettings.Instance.AutoAdvanceNpcDialogs)
                return false;

            // Yield to LootAndInteractTask when an in-map NPC shop/free-pick window (e.g. Elder Madox) is open
            if (LokiPoe.CurrentWorldArea != null &&
                !LokiPoe.CurrentWorldArea.IsTown &&
                !LokiPoe.CurrentWorldArea.IsHideoutArea &&
                LokiPoe.InGameState.NPCBuyWindowUi.IsOpened)
            {
                return false;
            }

            // 0. Handle open RewardUi (e.g. Uncut Skill Gem quest rewards, gear rewards)
            // IMPORTANT: Never call c.CustomTabItem unguarded on RewardUi controls because SingleSlotUiElement is null
            // in PoE2 RewardUi and DreamPoeBot.dll's get_CustomTabItem() throws NullReferenceException!
            if (LokiPoe.InGameState.RewardUi.IsOpened)
            {
                var controls = LokiPoe.InGameState.RewardUi.InventoryControls;
                if (controls != null && controls.Count > 0)
                {
                    var candidates = new List<(InventoryControlWrapper Ctrl, Item Item, double Score)>();

                    foreach (var c in controls)
                    {
                        if (c == null) continue;
                        Item candidateItem = null;
                        try
                        {
                            candidateItem = c.Inventory?.Items?.FirstOrDefault();
                        }
                        catch { }

                        // ONLY call CustomTabItem if HasCustomTabOverride is true to prevent NullReferenceException
                        if (candidateItem == null)
                        {
                            try
                            {
                                if (c.HasCustomTabOverride)
                                {
                                    candidateItem = c.CustomTabItem;
                                }
                            }
                            catch { }
                        }

                        if (candidateItem != null)
                        {
                            double score = ScoreRewardUiItem(candidateItem);
                            candidates.Add((c, candidateItem, score));
                        }
                    }

                    InventoryControlWrapper chosenCtrl = null;
                    Item rewardItem = null;
                    if (candidates.Count > 0)
                    {
                        var best = candidates.OrderByDescending(x => x.Score).First();
                        chosenCtrl = best.Ctrl;
                        rewardItem = best.Item;
                        Log.InfoFormat("[NpcDialogTask] Scored {0} RewardUi option(s); best='{1}' (Score={2:F0}).",
                            candidates.Count, rewardItem.FullName ?? rewardItem.Name ?? "RewardItem", best.Score);
                    }

                    chosenCtrl ??= controls.FirstOrDefault(c => c != null);
                    if (chosenCtrl != null)
                    {
                        if (rewardItem != null)
                        {
                            string rewardName;
                            try { rewardName = rewardItem.FullName ?? rewardItem.Name ?? "RewardItem"; } catch { rewardName = "RewardItem"; }
                            int rewardId = rewardItem.LocalId;
                            Log.InfoFormat("[NpcDialogTask] Claiming quest reward '{0}' (LocalId={1}) from RewardUi.", rewardName, rewardId);
                            try
                            {
                                chosenCtrl.FastMoveReward(rewardId, true);
                            }
                            catch
                            {
                                try { chosenCtrl.FastMove(rewardId); } catch { }
                            }
                            await Coroutine.Sleep(300);

                            // If Ctrl+Click (FastMoveReward) did not close RewardUi in PoE2, Left-Click (Pickup) the reward
                            if (LokiPoe.InGameState.RewardUi.IsOpened)
                            {
                                Log.InfoFormat("[NpcDialogTask] FastMoveReward left RewardUi open; using Pickup(LocalId={0}) to claim '{1}'.", rewardId, rewardName);
                                try { chosenCtrl.Pickup(rewardId, true); } catch { }
                                await Coroutine.Sleep(300);
                            }
                        }
                        else
                        {
                            Log.Info("[NpcDialogTask] Claiming quest reward from RewardUi (no item wrapper needed).");
                            try { chosenCtrl.FastMove(); } catch { }
                            await Coroutine.Sleep(300);
                        }

                        // If claiming put the reward item onto the cursor, place it into Main inventory and close InventoryUi safely
                        if (LokiPoe.InGameState.CursorItemOverlay.IsOpened)
                        {
                            Log.Info("[NpcDialogTask] Reward item is on cursor; placing into Main inventory.");
                            if (!LokiPoe.InGameState.InventoryUi.IsOpened)
                            {
                                LokiPoe.Input.SimulateKeyEvent(LokiPoe.Input.Binding.open_inventory_panel, true, false, false);
                                await Coroutine.Sleep(250);
                            }
                            var mainCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
                            var mainInv = mainCtrl?.Inventory;
                            if (mainCtrl != null && mainInv != null)
                            {
                                var cursorSize = LokiPoe.InGameState.CursorItemOverlay.Item?.Size ?? new Vector2i(1, 1);
                                if (mainInv.CanFitItem(cursorSize, out int freeCol, out int freeRow))
                                {
                                    mainCtrl.PlaceCursorInto(freeCol, freeRow, false, true);
                                    await Coroutine.Sleep(220);
                                }
                                else
                                {
                                    Log.Warn("[NpcDialogTask] Main inventory full — leaving InventoryUi open so cursor item is not stranded/dropped.");
                                    return true;
                                }
                            }
                            if (!LokiPoe.InGameState.CursorItemOverlay.IsOpened)
                                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.InventoryUi.IsOpened, 200, 1, "NpcDialogTask.RewardInv");
                        }

                        return true;
                    }
                }
            }

            if (!LokiPoe.InGameState.NpcDialogUi.IsOpened)
            {
                _subTopicClicks.Clear();
                return false;
            }

            string npcTitle = LokiPoe.InGameState.NpcDialogUi.Title ?? "NPC";

            // 1. If Accept Quest button is visible, click it immediately
            if (LokiPoe.InGameState.NpcDialogUi.GetAcceptQuest != null || LokiPoe.InGameState.NpcDialogUi.AcceptQuestWrapper != null)
            {
                Log.InfoFormat("[NpcDialogTask] Accepting quest in dialog '{0}'.", npcTitle);
                LokiPoe.InGameState.NpcDialogUi.AcceptQuest();
                await Coroutine.Sleep(300);
                return true;
            }

            // 2. If DialogDepth == 2 (storytelling mode with Continue prompt), fast-skip audio lore safely!
            if (LokiPoe.InGameState.NpcDialogUi.DialogDepth == 2 ||
                LokiPoe.InGameState.NpcDialogUi.ContinueWrapper != null ||
                LokiPoe.InGameState.NpcDialogUi.GetContinue != null)
            {
                if (!string.IsNullOrEmpty(_lastClickedNonYellowTopicKey))
                {
                    _loreSkippedTopicsInArea.Add(_lastClickedNonYellowTopicKey);
                    _lastClickedNonYellowTopicKey = string.Empty;
                }
                Log.InfoFormat("[NpcDialogTask] Fast-skipping storytelling lore in dialog '{0}' (DialogDepth={1}).", npcTitle, LokiPoe.InGameState.NpcDialogUi.DialogDepth);
                LokiPoe.Input.SimulateKeyEvent(Keys.Space, true, false, false);
                await Coroutine.Sleep(120);
                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.NpcDialogUi.IsOpened, 150, 1, "NpcDialogTask.SkipLore");
                return true;
            }

            // 3. If DialogDepth == 1 (dialog menu choices displayed), select quest/reward/buff choices across all acts
            if (LokiPoe.InGameState.NpcDialogUi.DialogDepth == 1)
            {
                // Elder Madox in-map free Unique offer: open his item selection window (NPCBuyWindowUi / RewardUi) before Goodbye!
                if (npcTitle.Contains("Madox", StringComparison.OrdinalIgnoreCase) &&
                    !LootAndInteractTask.HasClaimedElderMadoxInCurrentArea())
                {
                    var madoxEntries = LokiPoe.InGameState.NpcDialogUi.DialogEntries?
                        .Where(e => e != null && e.IsDialogChoice && !string.IsNullOrWhiteSpace(e.Text) &&
                                    !e.Text.Contains("Goodbye", StringComparison.OrdinalIgnoreCase))
                        .ToList();

                    var madoxShopChoice = madoxEntries?.FirstOrDefault(e =>
                        e.Text.Contains("Take", StringComparison.OrdinalIgnoreCase) ||
                        e.Text.Contains("Item", StringComparison.OrdinalIgnoreCase) ||
                        e.Text.Contains("Reward", StringComparison.OrdinalIgnoreCase) ||
                        e.Text.Contains("Gift", StringComparison.OrdinalIgnoreCase) ||
                        e.Text.Contains("Purchase", StringComparison.OrdinalIgnoreCase) ||
                        e.Text.Contains("Buy", StringComparison.OrdinalIgnoreCase) ||
                        e.Text.Contains("View", StringComparison.OrdinalIgnoreCase) ||
                        e.Text.Contains("Show", StringComparison.OrdinalIgnoreCase) ||
                        e.Text.Contains("Trade", StringComparison.OrdinalIgnoreCase));

                    var converseRes = LokiPoe.InGameState.NpcDialogUi.BuyorSellItems();
                    if (converseRes == ConverseResult.None)
                    {
                        Log.InfoFormat("[NpcDialogTask] Opening Elder Madox item window via BuyorSellItems() on '{0}'...", npcTitle);
                        await Coroutine.Sleep(350);
                        return true;
                    }

                    if (madoxShopChoice != null)
                    {
                        string mKey = $"{npcTitle}:{madoxShopChoice.Text.Trim()}";
                        if (_subTopicClicks.GetValueOrDefault(mKey, 0) < 2)
                        {
                            _subTopicClicks[mKey] = _subTopicClicks.GetValueOrDefault(mKey, 0) + 1;
                            Log.InfoFormat("[NpcDialogTask] Selecting Elder Madox option '{0}'...", madoxShopChoice.Text);
                            LokiPoe.InGameState.NpcDialogUi.Converse(madoxShopChoice.Text, true);
                            await Coroutine.Sleep(350);
                            return true;
                        }
                    }
                }

                bool hasIdentifyTopic = LokiPoe.InGameState.NpcDialogUi.DialogEntries?.Any(d =>
                    d != null && d.IsDialogChoice && d.Text != null &&
                    d.Text.Contains("Identify", StringComparison.OrdinalIgnoreCase)) == true;
                bool suppressForVendorHandoff = TownVendorAndStashTask.ShouldSuppressNpcGoodbyeForVendorHandoff(npcTitle, hasIdentifyTopic);

                var scoredChoices = GetSelectableQuestChoices(npcTitle);

                var bestChoice = scoredChoices != null && scoredChoices.Count > 0 ? scoredChoices[0] : default;
                if (bestChoice.Entry != null &&
                    (bestChoice.IsYellow || !TownVendorAndStashTask.IsPendingVendorDialogForTitle(npcTitle)))
                {
                    string topicKey = $"{npcTitle}:{bestChoice.Entry.Text.Trim()}";
                    if (bestChoice.IsYellow)
                    {
                        _yellowTopicClicks[topicKey] = _yellowTopicClicks.GetValueOrDefault(topicKey, 0) + 1;
                        _lastClickedNonYellowTopicKey = string.Empty;
                    }
                    else
                    {
                        _subTopicClicks[topicKey] = _subTopicClicks.GetValueOrDefault(topicKey, 0) + 1;
                        _lastClickedNonYellowTopicKey = topicKey;
                    }

                    Log.InfoFormat("[NpcDialogTask] Selecting NPC topic '{0}' on '{1}' (Score={2}, Yellow={3}).",
                        bestChoice.Entry.Text, npcTitle, bestChoice.Score, bestChoice.IsYellow);
                    LokiPoe.InGameState.NpcDialogUi.Converse(bestChoice.Entry.Text, true);
                    await Coroutine.Sleep(250);
                    return true;
                }

                // If all quest choices are completed, yield to vendor or Hooded/Doryani Identify if needed
                if (suppressForVendorHandoff)
                {
                    Log.InfoFormat("[NpcDialogTask] '{0}' quest lore complete (or pending vendor handoff); yielding to TownVendorAndStashTask.", npcTitle);
                    return false;
                }

                bool trippedGoodbyeBreaker = RecordNoPendingGoodbye(npcTitle, out int goodbyeCount, out bool shouldLogGoodbye);
                string questSig = TownQuestTask.GetCurrentQuestTrackerSignature();
                TownQuestTask.NotifyNpcHadNoPendingTopics(npcTitle, questSig);
                if (trippedGoodbyeBreaker)
                {
                    TownQuestTask.NotifyNpcCircuitBreakerCooldown(npcTitle, durationMs: 60_000L);
                    if (shouldLogGoodbye)
                    {
                        Log.WarnFormat("[NpcDialogTask] Circuit-breaking repeated no-pending Goodbye loop on '{0}' ({1}x in 20s); forcing 60s NPC cooldown and escalating Escape close.",
                            npcTitle, goodbyeCount);
                    }
                }
                else if (shouldLogGoodbye)
                {
                    Log.InfoFormat("[NpcDialogTask] No pending quests or topics in '{0}'. Closing dialog via Goodbye.", npcTitle);
                }
                LokiPoe.InGameState.NpcDialogUi.Goodbye();
                await Coroutine.Sleep(trippedGoodbyeBreaker ? 200 : 150);
                await UiEscapeGuard.SafeCloseUiAsync(
                    () => LokiPoe.InGameState.NpcDialogUi.IsOpened,
                    trippedGoodbyeBreaker ? 200 : 150,
                    trippedGoodbyeBreaker ? 3 : 2,
                    trippedGoodbyeBreaker ? "NpcDialogTask.GoodbyeCircuitBreaker" : "NpcDialogTask.GoodbyeFallback");
                if (trippedGoodbyeBreaker && PlayerMoverManager.Current != null && !LokiPoe.InGameState.NpcDialogUi.IsOpened)
                {
                    try
                    {
                        var blockingNpc = LokiPoe.ObjectManager.GetObjectsByType<DreamPoeBot.Loki.Game.Objects.Npc>()
                            .Where(n => n != null && n.IsValid && n.Distance <= 45f &&
                                        !string.IsNullOrEmpty(npcTitle) &&
                                        (n.Name ?? string.Empty).Contains(npcTitle, StringComparison.OrdinalIgnoreCase))
                            .OrderBy(n => n.Distance)
                            .FirstOrDefault();
                        if (blockingNpc != null)
                        {
                            var myPos = LokiPoe.MyPosition;
                            int dx = myPos.X - blockingNpc.Position.X;
                            int dy = myPos.Y - blockingNpc.Position.Y;
                            float len = (float)Math.Sqrt(dx * dx + dy * dy);
                            if (len < 1f) { dx = 1; dy = 0; len = 1f; }
                            // Step laterally (perpendicular to NPC) to clear overlapping hitbox when walking past
                            float nx = -dy / len;
                            float ny = dx / len;
                            var sideA = new DreamPoeBot.Common.Vector2i(myPos.X + (int)(nx * 48f), myPos.Y + (int)(ny * 48f));
                            var sideB = new DreamPoeBot.Common.Vector2i(myPos.X - (int)(nx * 48f), myPos.Y - (int)(ny * 48f));
                            var dest = DreamPoeBot.Loki.Bot.Pathfinding.ExilePather.IsWalkable(sideA) ? sideA
                                : DreamPoeBot.Loki.Bot.Pathfinding.ExilePather.IsWalkable(sideB) ? sideB
                                : DreamPoeBot.Loki.Bot.Pathfinding.ExilePather.FastWalkablePositionFor(sideA, 25, true);
                            if (dest != DreamPoeBot.Common.Vector2i.Zero && dest.Distance(myPos) > 10f)
                            {
                                PlayerMoverManager.Current.MoveTowards(dest);
                                await Coroutine.Sleep(350);
                            }
                        }
                    }
                    catch { }
                }
                return true;
            }

            return false;
        }

        /// <summary>
        /// Scores Unique items in Elder Madox's free-pick window or RewardUi using RenderArt poe2scout Exalt value,
        /// StashUnid protection, jackpot Unique names, roll-percentile quality, and Witch upgrade synergy.
        /// </summary>
        public static double ScoreMadoxOrRewardUnique(Item item)
        {
            if (item == null || !item.IsValid)
                return -10000.0;

            string name = string.Empty;
            string fullName = string.Empty;
            try
            {
                name = item.Name ?? string.Empty;
                fullName = item.FullName ?? string.Empty;
            }
            catch { }

            string combined = $"{fullName} {name}".Trim();
            double score = 1500.0;

            if (Poe2LootTriageEngine.IsStashUnidUnique(item))
                score += 4500.0;

            bool isAtzirisDisdain = Poe2LootTriageEngine.IsAtzirisDisdainItem(name, fullName);
            UniqueCatalogEntry artMatch = null;
            try
            {
                artMatch = Poe2LootTriageEngine.ResolveUniqueByRenderArt(item);
                if (!isAtzirisDisdain && artMatch != null && Poe2LootTriageEngine.IsAtzirisDisdainItem(artMatch.Name, null))
                    isAtzirisDisdain = true;
            }
            catch { }

            if (combined.Contains("Headhunter", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Mageblood", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Astramentis", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Temporalis", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Kalandra's Touch", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Dream Fragments", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Ingenuity", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Against the Darkness", StringComparison.OrdinalIgnoreCase))
            {
                score += 12000.0;
            }
            else if (isAtzirisDisdain)
            {
                if (AutoAllocatePassivesTask.IsEternalLifeAllocated())
                {
                    score += 3500.0;
                }
                else
                {
                    bool isCiWithoutEternalLife = false;
                    try { isCiWithoutEternalLife = LokiPoe.IsInGame && LokiPoe.Me != null && LokiPoe.Me.MaxHealth == 1; } catch { }
                    score += isCiWithoutEternalLife ? -2000.0 : 200.0;
                }
            }
            else if (combined.Contains("Ghostwrithe", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Everlasting Gaze", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Morior Invictus", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Hand of Wisdom", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Widowhail", StringComparison.OrdinalIgnoreCase))
            {
                score += 3500.0;
            }

            if (artMatch != null && artMatch.CurrentPriceEx > 0)
                score += Math.Min(15000.0, artMatch.CurrentPriceEx * 100.0);

            if (item.IsIdentified)
            {
                int rollPct = Poe2LootTriageEngine.CalculateUniqueRollQualityPercent(item, out bool nearPerf, out bool perf);
                score += rollPct * 3.0;
                if (perf) score += 800.0;
                else if (nearPerf) score += 400.0;

                try
                {
                    var targetCtrl = AutoIdentifyAndEquipTask.GetTargetEquipmentControl(item, out string slotName);
                    var eqItem = targetCtrl?.Inventory?.Items?.FirstOrDefault();
                    var upg = Poe2LootTriageEngine.EvaluateUpgradeWithConstraints(item, eqItem, slotName);
                    if (upg.IsValidUpgrade && (eqItem == null || upg.CandidateScore > upg.EquippedScore))
                        score += 750.0;
                }
                catch { }
            }

            return score;
        }

        private static double ScoreRewardUiItem(Item item)
        {
            if (item == null) return -10000.0;
            string name = string.Empty;
            string cls = string.Empty;
            string meta = string.Empty;
            try
            {
                name = item.FullName ?? item.Name ?? string.Empty;
                cls = item.Class ?? string.Empty;
                meta = item.Metadata ?? string.Empty;
            }
            catch { }

            // 1. Permanent passive / skill / spirit / trial quest items
            if (AutoIdentifyAndEquipTask.IsPermanentQuestConsumable(item) ||
                name.Contains("Djinn Barya", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Relic", StringComparison.OrdinalIgnoreCase) ||
                cls.Equals("QuestItem", StringComparison.OrdinalIgnoreCase))
            {
                return 10000.0;
            }

            // 1b. Unique rewards (e.g. Elder Madox / Unique reward choices) — never penalize valuable off-class Uniques!
            try
            {
                if (item.Rarity == Rarity.Unique)
                    return ScoreMadoxOrRewardUnique(item);
            }
            catch { }

            // 2. Uncut Spirit / Skill / Support Gems (higher when build still needs core gems or open sockets)
            bool isUncut = cls.Contains("Uncut", StringComparison.OrdinalIgnoreCase) ||
                           name.Contains("Uncut", StringComparison.OrdinalIgnoreCase);
            if (isUncut)
            {
                EngraveUncutGemTask.HasMissingUnlockedCoreSkills(out bool needActive, out bool needSpirit);
                bool needSupport = EngraveUncutGemTask.HasAnyOpenSupportSocketOnCoreSkills();

                if (name.Contains("Spirit", StringComparison.OrdinalIgnoreCase) || cls.Contains("Spirit", StringComparison.OrdinalIgnoreCase))
                    return needSpirit ? 5000.0 : 1800.0;
                if (name.Contains("Support", StringComparison.OrdinalIgnoreCase) || cls.Contains("Support", StringComparison.OrdinalIgnoreCase))
                    return needSupport ? 4500.0 : 1600.0;
                return needActive ? 4800.0 : 1700.0;
            }

            // 3. Valuable currencies
            if (cls.Contains("Currency", StringComparison.OrdinalIgnoreCase))
            {
                if (name.Contains("Divine", StringComparison.OrdinalIgnoreCase)) return 4000.0;
                if (name.Contains("Exalted", StringComparison.OrdinalIgnoreCase)) return 3600.0;
                if (name.Contains("Chaos", StringComparison.OrdinalIgnoreCase)) return 3200.0;
                if (name.Contains("Regal", StringComparison.OrdinalIgnoreCase)) return 2900.0;
                if (name.Contains("Alchemy", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Jeweller", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Artificer", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Gemcutter", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Vaal", StringComparison.OrdinalIgnoreCase))
                    return 2700.0;
                return 2500.0;
            }

            // 4. Runes & Flasks
            if (name.Contains("Rune", StringComparison.OrdinalIgnoreCase) || meta.Contains("Rune", StringComparison.OrdinalIgnoreCase))
            {
                bool goodRune = name.Contains("Resist", StringComparison.OrdinalIgnoreCase) ||
                                name.Contains("Mana", StringComparison.OrdinalIgnoreCase) ||
                                name.Contains("Shield", StringComparison.OrdinalIgnoreCase) ||
                                name.Contains("Spell", StringComparison.OrdinalIgnoreCase) ||
                                name.Contains("Glacial", StringComparison.OrdinalIgnoreCase) ||
                                name.Contains("Desert", StringComparison.OrdinalIgnoreCase) ||
                                name.Contains("Storm", StringComparison.OrdinalIgnoreCase);
                return goodRune ? 1700.0 : 1400.0;
            }

            if (cls.Contains("LifeFlask", StringComparison.OrdinalIgnoreCase) || cls.Contains("Life Flask", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("ManaFlask", StringComparison.OrdinalIgnoreCase) || cls.Contains("Mana Flask", StringComparison.OrdinalIgnoreCase))
            {
                return 1450.0 + item.RequiredLevel * 10.0;
            }

            // 5. Gear scored with Witch/caster triage & constrained upgrade math
            if (Poe2LootTriageEngine.IsOffClassMartialWeapon(item))
                return -5000.0;

            double gearScore = Poe2LootTriageEngine.IsWitchEquipCandidate(item) ? 500.0 : 0.0;
            try
            {
                gearScore += Poe2LootTriageEngine.ComputeWitchWeightedScore(item);
                var targetCtrl = AutoIdentifyAndEquipTask.GetTargetEquipmentControl(item, out string slotName);
                var eqItem = targetCtrl?.Inventory?.Items?.FirstOrDefault();
                var upg = Poe2LootTriageEngine.EvaluateUpgradeWithConstraints(item, eqItem, slotName);
                if (upg.IsValidUpgrade && (eqItem == null || upg.CandidateScore > upg.EquippedScore))
                    gearScore += 500.0;
            }
            catch { }

            int pLvl = LokiPoe.Me?.Level ?? 1;
            if (item.RequiredLevel > pLvl + 5)
                gearScore -= 200.0;

            return gearScore;
        }

        private static int ScoreDialogChoice(LokiPoe.InGameState.NpcDialogUi.NpcDialogEntryWrapper e)
        {
            if (e == null || string.IsNullOrWhiteSpace(e.Text))
                return -1000;

            string t = e.Text.Trim();

            // Hard blacklist: Interlude 2 Qimah trap ("Alima's Disgrace" inverts all 6 boons negatively!) & shop/exit options
            if (t.Contains("Alima's Disgrace", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Alima\u2019s Disgrace", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Goodbye", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Buy", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Sell", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Disenchant", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Gamble", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Refund", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Currency Exchange", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Salvage", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Reforge", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Manage", StringComparison.OrdinalIgnoreCase) ||
                (!IsQuestDialogColor(e.Color) && t.Equals("Limited Supply", StringComparison.OrdinalIgnoreCase)) ||
                t.Equals("Mission Map", StringComparison.OrdinalIgnoreCase) ||
                (!IsQuestDialogColor(e.Color) && IsPureLoreFlavorTopic(t)))
            {
                return -1000;
            }

            // Act 3 Servi Venom Draughts (G3_town)
            if (t.Contains("Stun Threshold", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Vial of Stone", StringComparison.OrdinalIgnoreCase))
                return 220;
            if (t.Contains("Elemental Ailment", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Ailment Threshold", StringComparison.OrdinalIgnoreCase))
                return 160;
            if (t.Contains("Mana Regeneration", StringComparison.OrdinalIgnoreCase))
                return 140;

            // Act 2 Valley of the Titans Relic Altar / Ancient Vows
            if (t.Contains("Charm Charges", StringComparison.OrdinalIgnoreCase))
                return 200;
            if (t.Contains("Charm Effect", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Charm Duration", StringComparison.OrdinalIgnoreCase))
                return 160;

            // Act 4 Kaimana Tribal Medicine Lessons
            if (t.Contains("Kaom's Lesson", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Global Defences", StringComparison.OrdinalIgnoreCase))
                return 210;
            if (t.Contains("Rakiata's Lesson", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Energy Shield Recharge", StringComparison.OrdinalIgnoreCase))
                return 160;

            // Act 4 Abandoned Prison Goddess of Justice
            if (t.Contains("Life Recovery", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Life Flask", StringComparison.OrdinalIgnoreCase))
                return 200;
            if (t.Contains("Mana Recovery", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Mana Flask", StringComparison.OrdinalIgnoreCase))
                return 150;

            // Conquerors of Wraeclast (Varek/Varric recruits, supplies, battles & strongholds)
            if (t.Contains("Recruit", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Supplies", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Supply", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Stronghold", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Commander", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Skirmish", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Battle", StringComparison.OrdinalIgnoreCase))
                return IsQuestDialogColor(e.Color) ? 190 : 135;

            // Act 4 Halls of the Dead Tattoos (Tawhoa / Tasalio / Ngamahu)
            if (t.Contains("Lightning Resistance", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Cold Resistance", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Fire Resistance", StringComparison.OrdinalIgnoreCase))
                return 200;
            if (t.Contains("Dexterity", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Intelligence", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Strength", StringComparison.OrdinalIgnoreCase))
                return 140;

            // Interlude 2 Qimah Seven Pillars Sekhema Boons (Alima's Disgrace already blacklisted above)
            if (t.Contains("Orbala's Boon", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Movement Speed", StringComparison.OrdinalIgnoreCase))
                return 220;
            if (t.Contains("Tabana's Boon", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Elemental Resistances", StringComparison.OrdinalIgnoreCase))
                return 215;
            if (t.Contains("Ahkeli's Boon", StringComparison.OrdinalIgnoreCase))
                return 190;
            if (t.Contains("Halani's Boon", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Cooldown Recovery", StringComparison.OrdinalIgnoreCase))
                return 160;
            if (t.Contains("Galai's Boon", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Presence", StringComparison.OrdinalIgnoreCase))
                return 150;
            if (t.Contains("Kochai's Boon", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Attributes", StringComparison.OrdinalIgnoreCase))
                return 140;

            // Campaign action options in field/quest dialogs (e.g. Alva's "Investigate Platform" in Temple of Kopec)
            if (t.Contains("Investigate Platform", StringComparison.OrdinalIgnoreCase) ||
                t.StartsWith("Investigate", StringComparison.OrdinalIgnoreCase))
            {
                return 180;
            }

            // Yellow / Quest-marked entries across all acts
            if (IsQuestDialogColor(e.Color) ||
                t.Contains("!", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("?", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Quest", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Reward", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Venom Draught", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Ancient Vows", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Tattoo", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Lesson", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Boon", StringComparison.OrdinalIgnoreCase))
            {
                return 100;
            }

            // White follow-up action verbs (quest turn-ins, sailing, accept/claim)
            if (t.Contains("Accept", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Claim", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Continue", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Take", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Choose", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Confirm", StringComparison.OrdinalIgnoreCase) ||
                t.Equals("Next", StringComparison.OrdinalIgnoreCase) ||
                t.StartsWith("Next ", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Travel", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Sail", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Enter", StringComparison.OrdinalIgnoreCase))
            {
                return 80;
            }

            return 0;
        }

        private static bool IsQuestDialogColor(uint argb)
        {
            uint r = (argb >> 16) & 0xFF;
            uint g = (argb >> 8) & 0xFF;
            uint b = argb & 0xFF;
            return r > 180 && g > 140 && b < 130;
        }

        private static bool IsPureLoreFlavorTopic(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return true;
            string t = text.Trim();

            // Always allow active quest objectives, rewards, or gate keys
            if (t.Contains("!", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("?", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Quest", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Reward", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Accept", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Claim", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Take", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Open", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Clearfell", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Ogham", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Venom", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Draught", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Stun Threshold", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Tattoo", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Lesson", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Boon", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            // Pure world flavor / storytelling lore to completely ignore
            string[] flavorLore =
            {
                "Fatherhood", "Introduction", "The Grelwood", "Home", "Finn",
                "The Miller", "The Devourer", "Agnar", "Secrets in the Dark",
                "Gather the Runes", "Gather more Runes", "The Count", "The Woods",
                "The Mire", "The King", "The Beast", "The Traitor", "The River",
                "The Caravan", "The Bell", "The Hunt", "The Tree", "Our Next Move",
                "The Vanguard", "The Count's Messenger", "The Count\u2019s Messenger", "Mission Map"
            };

            for (int i = 0; i < flavorLore.Length; i++)
            {
                if (t.Equals(flavorLore[i], StringComparison.OrdinalIgnoreCase) ||
                    t.StartsWith(flavorLore[i], StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
    }

}
