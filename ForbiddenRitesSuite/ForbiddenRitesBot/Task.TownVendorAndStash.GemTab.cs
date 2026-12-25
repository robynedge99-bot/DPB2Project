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
        private static readonly Stopwatch _gemTabFailClock = Stopwatch.StartNew();
        private static readonly Dictionary<string, long> _failedGemTabWithdrawUntilMs = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        public static void ClearFailedGemTabWithdrawCooldownsForTests() => _failedGemTabWithdrawUntilMs.Clear();

        public static void RecordFailedGemTabWithdraw(string gemName, long? nowMsOverride = null, long cooldownMs = 900_000L)
        {
            if (string.IsNullOrWhiteSpace(gemName)) return;
            long nowMs = nowMsOverride ?? _gemTabFailClock.ElapsedMilliseconds;
            _failedGemTabWithdrawUntilMs[gemName.Trim()] = nowMs + cooldownMs;
        }

        public static bool IsGemTabWithdrawOnCooldown(string gemName, long? nowMsOverride = null)
        {
            if (string.IsNullOrWhiteSpace(gemName)) return false;
            long nowMs = nowMsOverride ?? _gemTabFailClock.ElapsedMilliseconds;
            if (_failedGemTabWithdrawUntilMs.TryGetValue(gemName.Trim(), out long untilMs))
            {
                if (nowMs < untilMs)
                    return true;
                _failedGemTabWithdrawUntilMs.Remove(gemName.Trim());
            }
            return false;
        }

        public static bool IsGemHighlightFilterEffective(int totalVisibleSlots, int unDimmedSlots, int targetUncutLevel)
        {
            if (unDimmedSlots <= 0)
                return false;
            // If multiple slots are visible (>= 4) and ZERO were dimmed by SetHighlightKeyword,
            // clicking child 0 (e.g. (63,284)) will click the wrong gem or an empty/header slot.
            if (targetUncutLevel == 0 && totalVisibleSlots >= 4 && unDimmedSlots >= totalVisibleSlots)
                return false;
            return true;
        }

        public const double StashGemScanCooldownMinutes = 20.0;

        private static bool ShouldScanStashForUncutGems()
        {
            int playerLevel = LokiPoe.Me?.Level ?? 1;
            if (_stashGemScanCooldownSw.IsRunning &&
                _stashGemScanCooldownSw.Elapsed.TotalMinutes < StashGemScanCooldownMinutes &&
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
                _stashGemScanCooldownSw.Elapsed.TotalMinutes < StashGemScanCooldownMinutes &&
                _lastStashGemScanLevel == playerLevel)
            {
                return 0;
            }

            int withdrawnCount = 0;
            int gemWithdrawnCount = 0;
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
                            int preStack = orbItem.StackCount;
                            int preBpOrbCount = bpItems.Count(i => i != null && string.Equals(i.Name, oc.Name, StringComparison.OrdinalIgnoreCase));
                            Log.InfoFormat("[TownVendorAndStashTask] Withdrawing '{0}' (Stack={1}) from Currency tab '{2}' for core skill socket upgrade.",
                                oc.Name, preStack, curTab.DisplayName);
                            var fmRes = oc.Ctrl.HasCustomTabOverride ? oc.Ctrl.FastMove() : oc.Ctrl.FastMove(orbItem.LocalId);
                            await Coroutine.Sleep(240);
                            var postBpItems = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items
                                           ?? LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items
                                           ?? Enumerable.Empty<Item>();
                            int postBpOrbCount = postBpItems.Count(i => i != null && string.Equals(i.Name, oc.Name, StringComparison.OrdinalIgnoreCase));
                            var postItem = oc.Ctrl?.CustomTabItem;
                            bool moved = postBpOrbCount > preBpOrbCount || postItem == null || !postItem.IsValid || postItem.StackCount < preStack;
                            if (moved)
                            {
                                withdrawnCount++;
                            }
                            else
                            {
                                Log.WarnFormat("[TownVendorAndStashTask] FastMove ({0}) did not withdraw '{1}' from Currency tab '{2}'; skipping retry this cycle.",
                                    fmRes, oc.Name, curTab.DisplayName);
                            }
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
                .Where(t => t != null && !t.IsGuild && !string.IsNullOrEmpty(t.DisplayName) &&
                            (t.TabType == InventoryTabType.Quad || t.TabType == InventoryTabType.Normal ||
                             t.TabType.ToString().Contains("Gem", StringComparison.OrdinalIgnoreCase) ||
                             t.DisplayName.Contains("Gem", StringComparison.OrdinalIgnoreCase) ||
                             t.DisplayName.Contains("Skill", StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(t => t.TabType.ToString().Contains("Gem", StringComparison.OrdinalIgnoreCase) ||
                                        t.DisplayName.Contains("Gem", StringComparison.OrdinalIgnoreCase) ||
                                        t.DisplayName.Contains("Skill", StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(t => string.Equals(t.DisplayName, LokiPoe.InGameState.StashUi.StashTabInfo?.DisplayName, StringComparison.OrdinalIgnoreCase))
                .ToList();

            // When a dedicated Gem affinity tab exists, restrict gem scanning to it instead of flipping across all 10+ Quad/Normal tabs.
            var dedicatedGemTabs = tabs
                .Where(t => t.TabType == InventoryTabType.Gem ||
                            t.TabType.ToString().Contains("Gem", StringComparison.OrdinalIgnoreCase) ||
                            t.DisplayName.Contains("Gem", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (dedicatedGemTabs.Count > 0)
                tabs = dedicatedGemTabs;

            var ownedOrSocketedGems = new HashSet<string>(EngraveUncutGemTask.GetSocketedGemNames(), StringComparer.OrdinalIgnoreCase);
            foreach (var bpGem in bpItems.Where(i => i != null && i.IsValid &&
                         ((i.Class ?? "").Contains("Gem", StringComparison.OrdinalIgnoreCase))))
            {
                string gn = bpGem.FullName ?? bpGem.Name ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(gn))
                    ownedOrSocketedGems.Add(gn);
            }

            _lastStashGemScanLevel = playerLevel;
            _stashGemScanCooldownSw.Restart();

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
                                                 (Poe2BuildProfileEngine.IsWitchBuildProfile() &&
                                                  EngraveUncutGemTask.CoreLichActiveSkills.Any(s => EngraveUncutGemTask.MatchesSkillOrConfiguredAlias(gn, s)) &&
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
                            gemWithdrawnCount++;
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
                            if (EngraveUncutGemTask.IsCutGemFailedToSocket(gn) ||
                                EngraveUncutGemTask.IsCutGemFailedToSocket(i.Name))
                                return false;
                            var activeSupports = EngraveUncutGemTask.GetActivePreferredSupportSkills();
                            if (!activeSupports.Any(s => EngraveUncutGemTask.MatchesSkillOrConfiguredAlias(gn, s)))
                                return false;
                            if (EngraveUncutGemTask.HasCompatibleOpenHostSocketForSupport(gn))
                                return !ownedOrSocketedGems.Any(o =>
                                    EngraveUncutGemTask.MatchesSkillOrConfiguredAlias(o, gn) ||
                                    (EngraveUncutGemTask.IsSameSupportFamily(o, gn) &&
                                     EngraveUncutGemTask.ParseSupportTier(o) >= EngraveUncutGemTask.ParseSupportTier(gn)));
                            return !ownedOrSocketedGems.Any(o =>
                                       EngraveUncutGemTask.IsSameSupportFamily(o, gn) &&
                                       EngraveUncutGemTask.ParseSupportTier(o) >= EngraveUncutGemTask.ParseSupportTier(gn)) &&
                                   audit.HostSupportGaps.Any(g =>
                                       g.SuboptimalSocketIndex >= 0 &&
                                       EngraveUncutGemTask.GetSupportRankForHost(g.HostName, gn) < g.SuboptimalRank);
                        })
                        .OrderBy(i =>
                        {
                            string gn = i.FullName ?? i.Name ?? string.Empty;
                            var activeSupports = EngraveUncutGemTask.GetActivePreferredSupportSkills();
                            int idx = Array.FindIndex(activeSupports, s => EngraveUncutGemTask.MatchesSkillOrConfiguredAlias(gn, s));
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
                            gemWithdrawnCount++;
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
                            gemWithdrawnCount++;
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
                            gemWithdrawnCount++;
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
                            gemWithdrawnCount++;
                        }
                    }
                }
            }
            if (gemWithdrawnCount == 0)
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
            public bool IsHighlightedByRegex { get; init; }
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

        private static bool IsSlotRegexHighlighted(GemTabUiNode slot)
        {
            if (slot == null) return false;
            if (slot.IsHighlightedByRegex) return true;
            if (slot.Children != null)
            {
                for (int i = 0; i < slot.Children.Count; i++)
                {
                    if (slot.Children[i] != null && slot.Children[i].IsHighlightedByRegex)
                        return true;
                }
            }
            return false;
        }

        private static bool IsSlotTransparentAnywhere(GemTabUiNode slot)
        {
            if (slot == null) return true;
            if (slot.IsItemTransparent) return true;
            if (slot.Children != null && slot.Children.Count == 1 && slot.Children[0] != null)
                return slot.Children[0].IsItemTransparent;
            return false;
        }

        private static (GemTabUiNode Slot, Vector2i Pos) FindClickableSlotInItemsContainer(GemTabUiNode itemsCont, bool requireRegexHighlight = false, int maxWrapDepth = 2)
        {
            if (itemsCont == null || !itemsCont.IsVisible || itemsCont.Children == null || maxWrapDepth < 0)
                return (null, default);

            // If itemsCont wraps a single visible sub-container holding child slots, recurse into it first
            // so we never click a panel wrapper center (e.g. 626,392) instead of the actual gem icon slot.
            if (maxWrapDepth > 0 && itemsCont.Children.Count == 1 &&
                itemsCont.Children[0] != null && itemsCont.Children[0].IsVisible &&
                itemsCont.Children[0].Children != null && itemsCont.Children[0].Children.Count > 0)
            {
                var nested = FindClickableSlotInItemsContainer(itemsCont.Children[0], requireRegexHighlight, maxWrapDepth - 1);
                if (nested.Slot != null)
                    return nested;
            }

            for (int i = 0; i < itemsCont.Children.Count; i++)
            {
                var slot = itemsCont.Children[i];
                if (slot == null || !slot.IsVisible)
                    continue;
                if (requireRegexHighlight)
                {
                    if (!IsSlotRegexHighlighted(slot))
                        continue;
                }
                else if (IsSlotTransparentAnywhere(slot))
                {
                    continue;
                }

                // Oversized row/panel wrappers (>140px) are never single gem icon slots (~50px); recurse into children.
                if (slot.Width > 140f || slot.Height > 140f)
                {
                    if (maxWrapDepth > 0 && slot.Children != null && slot.Children.Count > 0)
                    {
                        var nested = FindClickableSlotInItemsContainer(slot, requireRegexHighlight, maxWrapDepth - 1);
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

            // Pass 1: prefer PoE2 Element.IsHighlightedByRegex (handles Gem tab when IsItemTransparent stays false).
            for (int i = 0; i < grid.Children.Count; i++)
            {
                if (!TryParseGemTabRow(grid.Children[i], out int rowLevel, out var itemsCont))
                    continue;
                if (targetUncutLevel > 0 && rowLevel != targetUncutLevel)
                    continue;
                var regexHit = FindClickableSlotInItemsContainer(itemsCont, requireRegexHighlight: true);
                if (regexHit.Slot != null)
                    return regexHit;
            }

            // Pass 2: fallback to !IsItemTransparent.
            for (int i = 0; i < grid.Children.Count; i++)
            {
                if (!TryParseGemTabRow(grid.Children[i], out int rowLevel, out var itemsCont))
                    continue;

                if (targetUncutLevel > 0 && rowLevel != targetUncutLevel)
                    continue;

                var hit = FindClickableSlotInItemsContainer(itemsCont, requireRegexHighlight: false);
                if (hit.Slot != null)
                    return hit;
            }

            return (null, default);
        }

        private static void CountSlotsInItemsContainer(GemTabUiNode itemsCont, ref int totalSlots, ref int unDimmedSlots, ref int regexSlots, int maxWrapDepth = 2)
        {
            if (itemsCont == null || !itemsCont.IsVisible || itemsCont.Children == null || maxWrapDepth < 0)
                return;

            if (maxWrapDepth > 0 && itemsCont.Children.Count == 1 &&
                itemsCont.Children[0] != null && itemsCont.Children[0].IsVisible &&
                itemsCont.Children[0].Children != null && itemsCont.Children[0].Children.Count > 0)
            {
                CountSlotsInItemsContainer(itemsCont.Children[0], ref totalSlots, ref unDimmedSlots, ref regexSlots, maxWrapDepth - 1);
                return;
            }

            for (int i = 0; i < itemsCont.Children.Count; i++)
            {
                var slot = itemsCont.Children[i];
                if (slot == null || !slot.IsVisible)
                    continue;

                if (slot.Width > 140f || slot.Height > 140f)
                {
                    if (maxWrapDepth > 0 && slot.Children != null && slot.Children.Count > 0)
                        CountSlotsInItemsContainer(slot, ref totalSlots, ref unDimmedSlots, ref regexSlots, maxWrapDepth - 1);
                    continue;
                }

                var pos = slot.ResolveClickLocation();
                if (pos.X > 0 && pos.Y > 0)
                {
                    totalSlots++;
                    if (IsSlotRegexHighlighted(slot))
                        regexSlots++;
                    if (!IsSlotTransparentAnywhere(slot))
                        unDimmedSlots++;
                }
            }
        }

        private static (int TotalSlots, int UnDimmedSlots) CountGemGridSlots(IEnumerable<GemTabUiNode> candidateRoots, int targetUncutLevel)
        {
            int totalSlots = 0;
            int unDimmedSlots = 0;
            int regexSlots = 0;
            if (candidateRoots == null)
                return (0, 0);

            foreach (var root in candidateRoots)
            {
                if (root == null || !root.IsVisible)
                    continue;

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

                    if (IsGemTabGridContainer(node))
                    {
                        for (int i = 0; i < node.Children.Count; i++)
                        {
                            if (!TryParseGemTabRow(node.Children[i], out int rowLevel, out var itemsCont))
                                continue;
                            if (targetUncutLevel > 0 && rowLevel != targetUncutLevel)
                                continue;
                            CountSlotsInItemsContainer(itemsCont, ref totalSlots, ref unDimmedSlots, ref regexSlots);
                        }
                        if (totalSlots > 0)
                            return (totalSlots, regexSlots > 0 ? regexSlots : unDimmedSlots);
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
            return (totalSlots, unDimmedSlots);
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
                bool regexHighlighted = false;
                float width = 0f;
                float height = 0f;
                try { text = el.Text; } catch { }
                try { transparent = el.IsItemTransparent; } catch { }
                try { regexHighlighted = el.IsHighlightedByRegex; } catch { }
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
                    IsHighlightedByRegex = regexHighlighted,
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

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern void mouse_event(uint dwFlags, int dx, int dy, int dwData, UIntPtr dwExtraInfo);

        private const uint MOUSEEVENTF_WHEEL = 0x0800;

        public static string ResolveGemCategoryFilter(string gemName, string itemClass)
        {
            string name = gemName ?? string.Empty;
            string cls = itemClass ?? string.Empty;
            if (name.Contains("Uncut", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Uncut", StringComparison.OrdinalIgnoreCase))
                return "uncut";
            if (cls.Contains("Support", StringComparison.OrdinalIgnoreCase))
                return "support";
            if (cls.Contains("Spirit", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Persistent", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Buff", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Meta", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Blasphemy", StringComparison.OrdinalIgnoreCase))
                return "persistent buff";
            return "skill";
        }

        public static bool IsPointInsideClipViewport(Vector2i pos, float clipTop, float clipBottom)
        {
            if (pos.X <= 0 || pos.Y <= 0)
                return false;
            if (clipBottom <= clipTop + 20f)
                return true;
            return pos.Y >= clipTop + 4f && pos.Y <= clipBottom - 4f;
        }

        private static Element FindVisibleGemTabContainer()
        {
            try
            {
                var stashPanel = DreamPoeBot.Loki.Controllers.GameController.Instance?.Game?.IngameState?.IngameUi?.StashPannel;
                var invPanel = stashPanel?.StashInventoryPanel ?? stashPanel?.GetStashInventoryPanel;
                if (invPanel?.Children == null)
                    return null;

                for (int i = 0; i < invPanel.Children.Count; i++)
                {
                    var tabRoot = invPanel.Children[i];
                    if (tabRoot == null || !tabRoot.IsVisible || tabRoot.Children == null || tabRoot.Children.Count == 0)
                        continue;
                    var gemRoot = tabRoot.Children[0];
                    if (gemRoot?.Children == null || gemRoot.Children.Count < 2)
                        continue;
                    var tabsRow = gemRoot.Children[0];
                    if (tabsRow?.Children == null || tabsRow.Children.Count < 4)
                        continue;

                    bool hasSkill = false;
                    bool hasUncut = false;
                    for (int j = 0; j < tabsRow.Children.Count; j++)
                    {
                        var btn = tabsRow.Children[j];
                        string txt = btn?.Children?.FirstOrDefault()?.Text?.Trim() ?? string.Empty;
                        if (txt.Equals("skill", StringComparison.OrdinalIgnoreCase)) hasSkill = true;
                        if (txt.Equals("uncut", StringComparison.OrdinalIgnoreCase)) hasUncut = true;
                    }
                    if (hasSkill && hasUncut)
                        return gemRoot;
                }
            }
            catch { }
            return null;
        }

        private static async Task<bool> TrySelectGemCategoryFilterAsync(string categoryLabel)
        {
            if (string.IsNullOrWhiteSpace(categoryLabel))
                return false;
            try
            {
                var gemRoot = FindVisibleGemTabContainer();
                var tabsRow = gemRoot?.Children?.Count > 0 ? gemRoot.Children[0] : null;
                if (tabsRow?.Children == null)
                    return false;

                for (int i = 0; i < tabsRow.Children.Count; i++)
                {
                    var btn = tabsRow.Children[i];
                    if (btn == null || !btn.IsVisible)
                        continue;
                    string txt = btn.Children?.FirstOrDefault()?.Text?.Trim() ?? string.Empty;
                    if (!txt.Equals(categoryLabel, StringComparison.OrdinalIgnoreCase))
                        continue;

                    var pos = SafeElementCenterClick(btn);
                    if (pos.X > 0 && pos.Y > 0)
                    {
                        Log.InfoFormat("[TownVendorAndStashTask] Selecting Gem tab filter '{0}' @ ({1},{2}).", categoryLabel, pos.X, pos.Y);
                        await Humanizer.HumanClickLmbAsync(pos.X, pos.Y, 2);
                        await Coroutine.Sleep(240);
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                Log.DebugFormat("[TownVendorAndStashTask] TrySelectGemCategoryFilterAsync({0}) failed: {1}", categoryLabel, ex.Message);
            }
            return false;
        }

        private static bool TryGetGemGridClipRect(out float clipLeft, out float clipTop, out float clipRight, out float clipBottom)
        {
            clipLeft = clipTop = clipRight = clipBottom = 0f;
            try
            {
                var gemRoot = FindVisibleGemTabContainer();
                var gridRoot = gemRoot?.Children?.Count > 1 ? gemRoot.Children[1] : null;
                var clipEl = gridRoot?.Children?.Count > 0 ? gridRoot.Children[0] : gridRoot;
                if (clipEl == null || !clipEl.IsVisible)
                    return false;
                var getRect = typeof(Element).GetMethod("GetClientRect", Type.EmptyTypes);
                object rectObj = getRect?.Invoke(clipEl, null);
                if (rectObj == null)
                    return false;
                var rt = rectObj.GetType();
                float rx = Convert.ToSingle(rt.GetProperty("X")?.GetValue(rectObj));
                float ry = Convert.ToSingle(rt.GetProperty("Y")?.GetValue(rectObj));
                float rw = Convert.ToSingle(rt.GetProperty("Width")?.GetValue(rectObj));
                float rh = Convert.ToSingle(rt.GetProperty("Height")?.GetValue(rectObj));
                if (rw <= 20f || rh <= 20f)
                    return false;
                clipLeft = rx;
                clipTop = ry;
                clipRight = rx + rw;
                clipBottom = ry + rh;
                return true;
            }
            catch
            {
                return false;
            }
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
            if (IsGemTabWithdrawOnCooldown(rawName))
                return false;

            int targetUncutLevel = 0;
            var lvlMatch = Regex.Match(rawName, @"\(Level\s+(\d+)\)\s*$", RegexOptions.IgnoreCase);
            if (lvlMatch.Success && int.TryParse(lvlMatch.Groups[1].Value, out int parsedLvl))
                targetUncutLevel = parsedLvl;

            string keyword = Regex.Replace(rawName, @"\s*\(Level\s+\d+\)\s*$", string.Empty, RegexOptions.IgnoreCase).Trim();
            if (string.IsNullOrWhiteSpace(keyword))
                keyword = rawName;

            string categoryFilter = ResolveGemCategoryFilter(rawName, item.Class);

            try
            {
                await TrySelectGemCategoryFilterAsync(categoryFilter);
                LokiPoe.InGameState.StashUi.SetHighlightKeyword(keyword);
                await Coroutine.Sleep(320);

                // Verify the bottom Highlight Items textbox actually accepted the keyword (0.4.6.15 focus/paste race guard).
                string searchTxt = string.Empty;
                try
                {
                    var sp = DreamPoeBot.Loki.Controllers.GameController.Instance?.Game?.IngameState?.IngameUi?.StashPannel;
                    searchTxt = sp?.SearchElementText ?? string.Empty;
                    if (sp?.SearchElement != null &&
                        !searchTxt.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                    {
                        var spPos = SafeElementCenterClick(sp.SearchElement);
                        if (spPos.X > 0 && spPos.Y > 0)
                        {
                            await Humanizer.HumanClickLmbAsync(spPos.X, spPos.Y, 2);
                            await Coroutine.Sleep(60);
                            LokiPoe.Input.SimulateKeyEvent(Keys.A, true, false, false, Keys.ControlKey);
                            await Coroutine.Sleep(40);
                            LokiPoe.Input.PasteText(keyword);
                            await Coroutine.Sleep(320);
                            searchTxt = sp.SearchElementText ?? string.Empty;
                        }
                    }
                }
                catch { }

                GemTabUiNode targetSlot = null;
                Vector2i targetPos = default;
                bool foundAnyGrid = false;
                int totalSlots = 0;
                int unDimmedSlots = 0;

                bool hasClip = TryGetGemGridClipRect(out float clipLeft, out float clipTop, out float clipRight, out float clipBottom);
                int scrollAttempts = 0;

                for (int attempt = 0; attempt < 12; attempt++)
                {
                    var rootElements = CollectGemTabCandidateRootElements();
                    var rootNodes = new List<GemTabUiNode>(rootElements.Count);
                    foreach (var rootEl in rootElements)
                    {
                        var node = BuildGemTabUiNode(rootEl);
                        if (node != null)
                            rootNodes.Add(node);
                    }

                    (totalSlots, unDimmedSlots) = CountGemGridSlots(rootNodes, targetUncutLevel);
                    targetSlot = ResolveGemTabTargetSlot(rootNodes, targetUncutLevel, out targetPos, out foundAnyGrid);
                    if (targetSlot == null && targetUncutLevel > 0)
                    {
                        // Some PoE2 Uncut gems group under a different header level; retry with exact highlight match only.
                        (totalSlots, unDimmedSlots) = CountGemGridSlots(rootNodes, 0);
                        targetSlot = ResolveGemTabTargetSlot(rootNodes, 0, out targetPos, out foundAnyGrid);
                    }

                    if (targetSlot != null && hasClip && !IsPointInsideClipViewport(targetPos, clipTop, clipBottom) && scrollAttempts < 10)
                    {
                        scrollAttempts++;
                        bool scrollDown = targetPos.Y > clipBottom - 4f;
                        int scrollDir = scrollDown ? -480 : 480;
                        int scX = (int)Math.Round((clipLeft + clipRight) * 0.5f);
                        int scY = (int)Math.Round((clipTop + clipBottom) * 0.5f);
                        MouseManager.SetMousePosition(new Vector2i(scX, scY), false);
                        await Coroutine.Sleep(40);
                        mouse_event(MOUSEEVENTF_WHEEL, 0, 0, scrollDir, UIntPtr.Zero);
                        await Coroutine.Sleep(120);
                        // Also click native Gem tab scrollbar track (gridRoot[0][2]) when wheel events are ignored by PoE2
                        if (scrollAttempts >= 2)
                        {
                            try
                            {
                                var gr = FindVisibleGemTabContainer();
                                var sbEl = gr?.Children?.Count > 1 && gr.Children[1]?.Children?.Count > 0 && gr.Children[1].Children[0]?.Children?.Count > 2
                                    ? gr.Children[1].Children[0].Children[2]
                                    : null;
                                if (sbEl != null && sbEl.IsVisible)
                                {
                                    var getRect = typeof(Element).GetMethod("GetClientRect", Type.EmptyTypes);
                                    object ro = getRect?.Invoke(sbEl, null);
                                    if (ro != null)
                                    {
                                        var rt = ro.GetType();
                                        float sx = Convert.ToSingle(rt.GetProperty("X")?.GetValue(ro));
                                        float sy = Convert.ToSingle(rt.GetProperty("Y")?.GetValue(ro));
                                        float sw = Convert.ToSingle(rt.GetProperty("Width")?.GetValue(ro));
                                        float sh = Convert.ToSingle(rt.GetProperty("Height")?.GetValue(ro));
                                        if (sw > 4f && sh > 40f)
                                        {
                                            int clickX = (int)Math.Round(sx + sw * 0.5f);
                                            int clickY = scrollDown
                                                ? (int)Math.Round(sy + sh - 18f)
                                                : (int)Math.Round(sy + 18f);
                                            MouseManager.SetMousePosition(new Vector2i(clickX, clickY), false);
                                            await Coroutine.Sleep(40);
                                            MouseManager.ClickLMB(clickX, clickY);
                                        }
                                    }
                                }
                            }
                            catch { }
                        }
                        await Coroutine.Sleep(160);
                        continue;
                    }

                    if (targetSlot != null || attempt >= 1)
                        break;

                    await Coroutine.Sleep(120);
                }

                if (!foundAnyGrid)
                {
                    Log.WarnFormat("[TownVendorAndStashTask] Gem tab UI grid unavailable while withdrawing '{0}' from '{1}' (filter='{2}', searchText='{3}').",
                        rawName, tabDisplayName, categoryFilter, searchTxt);
                    RecordFailedGemTabWithdraw(rawName);
                    return false;
                }

                if (!IsGemHighlightFilterEffective(totalSlots, unDimmedSlots, targetUncutLevel))
                {
                    Log.WarnFormat("[TownVendorAndStashTask] Gem tab highlight filter did not dim slots for '{0}' (filter='{1}', keyword='{2}', searchText='{3}', unDimmed={4}/{5}); cooling down 15m.",
                        rawName, categoryFilter, keyword, searchTxt, unDimmedSlots, totalSlots);
                    RecordFailedGemTabWithdraw(rawName);
                    return false;
                }

                if (targetSlot == null)
                {
                    Log.WarnFormat("[TownVendorAndStashTask] Could not locate un-dimmed Gem tab slot for '{0}' (filter='{1}', keyword='{2}', level={3}).",
                        rawName, categoryFilter, keyword, targetUncutLevel);
                    RecordFailedGemTabWithdraw(rawName);
                    return false;
                }

                if (hasClip && !IsPointInsideClipViewport(targetPos, clipTop, clipBottom))
                {
                    Log.WarnFormat("[TownVendorAndStashTask] Gem tab slot ({0},{1}) for '{2}' (filter='{3}') is still outside visible viewport [{4:F0}..{5:F0}]; skipping unsafe click.",
                        targetPos.X, targetPos.Y, rawName, categoryFilter, clipTop, clipBottom);
                    RecordFailedGemTabWithdraw(rawName);
                    return false;
                }

                int targetLocalId = item.LocalId;
                int bpCountBefore = 0;
                try
                {
                    bpCountBefore = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items?.Count ?? 0;
                }
                catch { }
                try
                {
                    MouseManager.SetMousePosition(new Vector2i(targetPos.X, targetPos.Y), false);
                    await Coroutine.Sleep(60);
                    LokiPoe.ProcessHookManager.SetKeyState(Keys.LControlKey, -32768);
                    LokiPoe.ProcessHookManager.SetKeyState(Keys.ControlKey, -32768);
                    await Coroutine.Sleep(80);
                    MouseManager.ClickLMB(targetPos.X, targetPos.Y);
                    await Coroutine.Sleep(120);
                }
                finally
                {
                    LokiPoe.ProcessHookManager.SetKeyState(Keys.LControlKey, 0);
                    LokiPoe.ProcessHookManager.SetKeyState(Keys.ControlKey, 0);
                    LokiPoe.ProcessHookManager.ClearAllKeyStates();
                }

                await Coroutine.Sleep(240);
                int bpCountAfter = 0;
                try
                {
                    bpCountAfter = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items?.Count ?? 0;
                }
                catch { }
                var cursorItem = LokiPoe.InGameState.CursorItemOverlay.Item;
                bool stillInStash = LokiPoe.InGameState.StashUi.AllItems?.Any(i => i != null && i.IsValid && i.LocalId == targetLocalId) == true;
                if (stillInStash && bpCountAfter <= bpCountBefore)
                {
                    Log.WarnFormat("[TownVendorAndStashTask] Ctrl+Click on Gem tab slot ({0},{1}) did not move '{2}' out of stash (filter='{3}', searchText='{4}', bp={5}->{6}, cursor='{7}').",
                        targetPos.X, targetPos.Y, rawName, categoryFilter, searchTxt, bpCountBefore, bpCountAfter, cursorItem?.Name ?? "None");
                    if (cursorItem != null)
                    {
                        MouseManager.ClickLMB(targetPos.X, targetPos.Y);
                        await Coroutine.Sleep(120);
                    }
                    RecordFailedGemTabWithdraw(rawName);
                    return false;
                }

                Log.InfoFormat("[TownVendorAndStashTask] Withdrew '{0}' from Gem tab (filter='{1}', slot=({2},{3}), bp={4}->{5}).",
                    rawName, categoryFilter, targetPos.X, targetPos.Y, bpCountBefore, bpCountAfter);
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

    }
}
