using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using DreamPoeBot.BotFramework;
using DreamPoeBot.Common;
using DreamPoeBot.Loki.Bot;
using DreamPoeBot.Loki.Bot.Pathfinding;
using DreamPoeBot.Loki.Common;
using DreamPoeBot.Loki.Components;
using DreamPoeBot.Loki.Coroutine;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.GameData;
using DreamPoeBot.Loki.Game.Objects;
using log4net;

namespace ForbiddenRitesSuite.Bot
{
    /// <summary>
    /// Evaluates Trial of Chaos (Ultimatum) Tribulation modifiers for a Chaos Inoculation (CI) /
    /// Energy Shield Lich profile and decides whether to continue or cash out via TakeReward().
    /// </summary>
    public static class ChaosModifierScorer
    {
        public readonly struct EvaluationResult
        {
            public readonly DatUltimatumModifiersWrapper BestOption;
            public readonly double BestScore;
            public readonly bool ShouldCashOut;
            public readonly string Reason;

            public EvaluationResult(
                DatUltimatumModifiersWrapper bestOption,
                double bestScore,
                bool shouldCashOut,
                string reason)
            {
                BestOption = bestOption;
                BestScore = bestScore;
                ShouldCashOut = shouldCashOut;
                Reason = reason;
            }
        }

        public static double ScoreModifier(DatUltimatumModifiersWrapper mod, ForbiddenRitesSettings s)
        {
            if (mod == null)
                return -10000.0;

            string id = mod.Id ?? string.Empty;
            string text = mod.Text ?? string.Empty;
            string desc = mod.Description ?? string.Empty;
            string combined = $"{id} {text} {desc}";
            int tier = mod.Tier;

            double score = 0.0;

            // 1. Hard-avoid / Run-ending modifiers
            if (s.ChaosAvoidStalkingShade &&
                (combined.Contains("Stalking Shade", StringComparison.OrdinalIgnoreCase) ||
                 combined.Contains("StalkingShade", StringComparison.OrdinalIgnoreCase) ||
                 combined.Contains("Ruin", StringComparison.OrdinalIgnoreCase)))
            {
                return -1000.0;
            }

            if (s.ChaosAvoidReducedRecovery &&
                (combined.Contains("Reduced Recovery", StringComparison.OrdinalIgnoreCase) ||
                 combined.Contains("less Recovery", StringComparison.OrdinalIgnoreCase) ||
                 combined.Contains("Recovery Rate", StringComparison.OrdinalIgnoreCase)))
            {
                return -650.0;
            }

            if (s.ChaosAvoidMonsterCrit &&
                (combined.Contains("Critical", StringComparison.OrdinalIgnoreCase) &&
                 (combined.Contains("300%", StringComparison.OrdinalIgnoreCase) ||
                  combined.Contains("Deadly", StringComparison.OrdinalIgnoreCase) ||
                  tier >= 2)))
            {
                return -550.0;
            }

            // 2. Moderate-risk environmental / resistance penalties
            if (combined.Contains("Petrification", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Petrify", StringComparison.OrdinalIgnoreCase))
            {
                score -= 220.0;
            }

            if (combined.Contains("Pyramid", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Corrupted Blood", StringComparison.OrdinalIgnoreCase))
            {
                score -= 160.0;
            }

            if (combined.Contains("Volatile", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Blood Globule", StringComparison.OrdinalIgnoreCase))
            {
                score -= 130.0;
            }

            if (combined.Contains("Maximum", StringComparison.OrdinalIgnoreCase) &&
                combined.Contains("Resistance", StringComparison.OrdinalIgnoreCase))
            {
                score -= 180.0 * Math.Max(1, tier);
            }

            // 3. CI / ES Lich favorable modifiers (Chaos damage & Chaos res penalties are free with CI)
            if (s.ChaosTreatChaosModsAsFree &&
                (combined.Contains("Chaos", StringComparison.OrdinalIgnoreCase) ||
                 combined.Contains("Wither", StringComparison.OrdinalIgnoreCase)))
            {
                score += 120.0;
            }

            // 4. Low-risk / kiteable environmental modifiers
            if (combined.Contains("Storm", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Lightning", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Rune", StringComparison.OrdinalIgnoreCase))
            {
                score += 25.0;
            }

            if (combined.Contains("Escalating", StringComparison.OrdinalIgnoreCase))
            {
                score += 15.0;
            }

            // Higher tier slightly increases risk unless it's a free Chaos mod
            score -= Math.Max(0, tier - 1) * 15.0;
            return score;
        }

        public static EvaluationResult EvaluateOptions(
            IReadOnlyList<DatUltimatumModifiersWrapper> options,
            Item nextReward,
            ForbiddenRitesSettings s)
        {
            if (options == null || options.Count == 0)
                return new EvaluationResult(null, -10000.0, false, "No modifier options available.");

            DatUltimatumModifiersWrapper best = null;
            double bestScore = double.MinValue;

            foreach (var opt in options)
            {
                if (opt == null)
                    continue;
                double sc = ScoreModifier(opt, s);
                if (sc > bestScore)
                {
                    bestScore = sc;
                    best = opt;
                }
            }

            if (best == null)
                return new EvaluationResult(null, -10000.0, false, "All modifier options were null.");

            if (s.ChaosSmartCashOut)
            {
                if (bestScore <= -450.0)
                {
                    return new EvaluationResult(
                        best,
                        bestScore,
                        true,
                        $"All 3 modifiers are lethal/blacklisted (best='{best.Text ?? best.Id}', score={bestScore:F0}).");
                }

                if (nextReward != null && nextReward.IsValid && bestScore < 0.0)
                {
                    string rewardName = nextReward.FullName ?? nextReward.Name ?? string.Empty;
                    bool highValueReward =
                        rewardName.Contains("Divine", StringComparison.OrdinalIgnoreCase) ||
                        rewardName.Contains("Perfect", StringComparison.OrdinalIgnoreCase) ||
                        rewardName.Contains("Soul Core", StringComparison.OrdinalIgnoreCase) ||
                        rewardName.Contains("Fate", StringComparison.OrdinalIgnoreCase);

                    if (highValueReward)
                    {
                        return new EvaluationResult(
                            best,
                            bestScore,
                            true,
                            $"High-value reward '{rewardName}' at risk with negative mod '{best.Text ?? best.Id}' (score={bestScore:F0}).");
                    }
                }
            }

            return new EvaluationResult(
                best,
                bestScore,
                false,
                $"Selected '{best.Text ?? best.Id}' (Tier {best.Tier}, score={bestScore:F0}).");
        }
    }

    /// <summary>
    /// Automates Path of Exile 2 Trial of Chaos (Temple of Chaos / Ultimatum):
    /// - TempleOfferingUi Inscribed Ultimatum insertion and portal opening
    /// - UltimatumChallengeInteractable modifier selection, BeginTrial(), and Smart Cash-Out TakeReward()
    /// - Active room objective handling (Escort tether, Soul Core pedestal delivery, Survive/Slay bounds)
    /// - Post-trial AscendancyUi claiming
    /// </summary>
    public sealed class TrialOfChaosTask : ITask
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();
        private readonly Stopwatch _actionThrottle = Stopwatch.StartNew();
        private readonly Stopwatch _interactThrottle = Stopwatch.StartNew();
        private readonly HashSet<int> _completedPedestalIds = new HashSet<int>();
        private uint _lastAreaHash;
        private DateTime _travelCooldownUntilUtc = DateTime.MinValue;
        private bool _checkedAirlockAltarThisInstance;

        public string Name => "TrialOfChaosTask";
        public string Description => "Automates Trial of Chaos (Temple of Chaos / Ultimatum) offering, modifier selection, room objectives, and rewards.";
        public string Author => "Antigravity";
        public string Version => "1.0.0";

        public void Start()
        {
            _completedPedestalIds.Clear();
            _lastAreaHash = 0;
        }

        public void Tick() { }
        public void Stop() { }
        public MessageResult Message(Message message) => MessageResult.Unprocessed;
        public async Task<LogicResult> Logic(Logic logic) => LogicResult.Unprovided;

        private static readonly string[] PostG35Act3WaypointIds =
        {
            "G3_6_1", "G3_6_2", "G3_2_2", "G3_7", "G3_8", "G3_9", "G3_11", "G3_14", "G3_16", "G3_17"
        };

        private static readonly string[] ExplicitNonChaosCampaignQuestKeywords =
        {
            "Blackjaw", "Machinarium", "Zicoatl", "Sanctum", "Matlan", "Waterways",
            "Azak Bog", "Ignagduk", "Drowned City", "Molten Vault", "Mektul",
            "Apex of Filth", "Queen of Filth", "Kopec", "Ketzuli", "Utzaal",
            "Napuatzi", "Aggorat", "Black Chambers", "Doryani", "Kingsmarch",
            "Oriath", "Silverfist", "Venom Crypts"
        };

        public static bool HasActiveNonChaosCampaignQuest(
            IEnumerable<string> availableWaypointIds,
            IEnumerable<string> questTrackerTexts)
        {
            if (availableWaypointIds != null)
            {
                foreach (string wp in availableWaypointIds)
                {
                    if (string.IsNullOrWhiteSpace(wp))
                        continue;

                    if (wp.StartsWith("G4_", StringComparison.OrdinalIgnoreCase) ||
                        wp.StartsWith("G5_", StringComparison.OrdinalIgnoreCase) ||
                        wp.StartsWith("G6_", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(wp, "G_Endgame_Town", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }

                    foreach (string postWp in PostG35Act3WaypointIds)
                    {
                        if (string.Equals(wp, postWp, StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                }
            }

            if (questTrackerTexts != null)
            {
                foreach (string q in questTrackerTexts)
                {
                    if (string.IsNullOrWhiteSpace(q))
                        continue;
                    if (q.Contains("offered you a reward", StringComparison.OrdinalIgnoreCase) ||
                        q.Contains("Hideout", StringComparison.OrdinalIgnoreCase) ||
                        q.Contains("Chaos", StringComparison.OrdinalIgnoreCase) ||
                        q.Contains("Ultimatum", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    foreach (string kw in ExplicitNonChaosCampaignQuestKeywords)
                    {
                        if (q.Contains(kw, StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                }
            }

            return false;
        }

        public static bool ShouldActivelySeekTempleOfChaos(
            bool isInGame,
            bool hasMe,
            bool enableTrialOfChaos,
            bool autoRunEndgameUltimatums,
            bool hasQualifyingUltimatum,
            bool inChaosArea,
            bool isMap,
            int currentAct,
            string currentAreaId,
            bool isTownOrHideout,
            bool isEndgameUnlocked,
            bool hasOpenUnfinishedMapPortal,
            bool hasAct4PlusWaypoint,
            bool hasChaosOrChimeralWaypoint,
            bool hasActiveNonChaosCampaignQuest)
        {
            if (!isInGame || !hasMe || !enableTrialOfChaos || !hasQualifyingUltimatum)
                return false;

            if (inChaosArea)
                return true;

            if (isMap || hasOpenUnfinishedMapPortal)
                return false;

            if (isEndgameUnlocked)
                return autoRunEndgameUltimatums && isTownOrHideout;

            // Campaign gating (matching Task.SekhemasTrial): never hijack Acts 1-2 or Acts 4-6 campaign portals/quests.
            if (currentAct < 3 || currentAct >= 4 || hasAct4PlusWaypoint)
                return false;

            // In Act 3, only seek Temple of Chaos from Chimeral Wetlands (G3_5) or Ziggurat Encampment (G3_town)
            // when no non-Chaos campaign quest/progression is actively overriding it.
            if (string.Equals(currentAreaId, "G3_5", StringComparison.OrdinalIgnoreCase))
                return !hasActiveNonChaosCampaignQuest;

            if (string.Equals(currentAreaId, "G3_town", StringComparison.OrdinalIgnoreCase))
                return hasChaosOrChimeralWaypoint && !hasActiveNonChaosCampaignQuest;

            return false;
        }

        public static bool IsActivelySeekingTempleOfChaos()
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null)
                return false;

            var s = ForbiddenRitesSettings.Instance;
            if (s == null || !s.EnableTrialOfChaos)
                return false;

            bool hasQualifying = FindQualifyingUltimatumInInventory(s) != null;
            if (!hasQualifying)
                return false;

            var area = LokiPoe.CurrentWorldArea;
            string areaId = area?.Id ?? string.Empty;
            int curAct = area?.Act ?? 0;
            bool isMap = area?.IsMap ?? false;
            bool isTownOrHideout = area != null && (area.IsTown || area.IsHideoutArea || area.IsMyHideoutArea);
            bool inChaosArea = IsInTempleOfChaosAirlock() || IsInUltimatumTrialArena();

            bool isEndgameUnlocked = false;
            try { isEndgameUnlocked = AtlasProgressionService.IsEndgameUnlocked(); } catch { }

            bool hasOpenUnfinishedMapPortal = false;
            try
            {
                hasOpenUnfinishedMapPortal = MapDeviceTask.HasActiveUncompletedMapPortal(MapDeviceTask.IsMapOpenedAndUnfinished);
            }
            catch { }

            ICollection<string> wpKeys = null;
            try { wpKeys = LokiPoe.InstanceInfo.AvailableWaypoints?.Keys; } catch { }

            bool hasAct4PlusWaypoint = wpKeys != null && wpKeys.Any(wp =>
                !string.IsNullOrEmpty(wp) &&
                (wp.StartsWith("G4_", StringComparison.OrdinalIgnoreCase) ||
                 wp.StartsWith("G5_", StringComparison.OrdinalIgnoreCase) ||
                 wp.StartsWith("G6_", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(wp, "G_Endgame_Town", StringComparison.OrdinalIgnoreCase)));

            bool hasChaosOrChimeralWaypoint = wpKeys != null && wpKeys.Any(wp =>
                string.Equals(wp, "G3_10_Airlock", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(wp, "G3_10", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(wp, "G3_5", StringComparison.OrdinalIgnoreCase));

            List<string> questTexts = null;
            try { questTexts = Poe2CampaignSpeedrunRouter.GetActiveQuestTrackerTexts(); } catch { }

            bool hasNonChaosQuest = HasActiveNonChaosCampaignQuest(wpKeys, questTexts);

            return ShouldActivelySeekTempleOfChaos(
                isInGame: true,
                hasMe: true,
                enableTrialOfChaos: s.EnableTrialOfChaos,
                autoRunEndgameUltimatums: s.AutoRunEndgameUltimatums,
                hasQualifyingUltimatum: true,
                inChaosArea: inChaosArea,
                isMap: isMap,
                currentAct: curAct,
                currentAreaId: areaId,
                isTownOrHideout: isTownOrHideout,
                isEndgameUnlocked: isEndgameUnlocked,
                hasOpenUnfinishedMapPortal: hasOpenUnfinishedMapPortal,
                hasAct4PlusWaypoint: hasAct4PlusWaypoint,
                hasChaosOrChimeralWaypoint: hasChaosOrChimeralWaypoint,
                hasActiveNonChaosCampaignQuest: hasNonChaosQuest);
        }

        private static bool IsInTempleOfChaosAirlock()
        {
            var area = LokiPoe.CurrentWorldArea;
            if (area == null)
                return false;

            string id = area.Id ?? string.Empty;
            string name = area.Name ?? string.Empty;
            return string.Equals(id, "G3_10_Airlock", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(id, "G3_10", StringComparison.OrdinalIgnoreCase) ||
                   (name.Contains("Temple of Chaos", StringComparison.OrdinalIgnoreCase) &&
                    !LokiPoe.ObjectManager.UltimatumChallengeInteractables.Any());
        }

        private static bool IsInUltimatumTrialArena()
        {
            if (LokiPoe.ObjectManager.UltimatumChallengeInteractables.Any())
                return true;

            var area = LokiPoe.CurrentWorldArea;
            if (area == null)
                return false;

            string id = area.Id ?? string.Empty;
            string name = area.Name ?? string.Empty;
            return (id.Contains("G3_10_", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(id, "G3_10_Airlock", StringComparison.OrdinalIgnoreCase)) ||
                   name.Contains("Trial of Chaos", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsQualifyingUltimatumItem(Item item, ForbiddenRitesSettings s)
        {
            if (item == null || !item.IsValid)
                return false;

            int playerLevel = LokiPoe.Me?.Level ?? 1;
            var keyComp = item.Components?.UltimatumKeyComponent;
            string name = item.FullName ?? item.Name ?? string.Empty;
            bool isQuestChimeral = keyComp == null &&
                name.Contains("Chimeral", StringComparison.OrdinalIgnoreCase) &&
                name.Contains("Ultimatum", StringComparison.OrdinalIgnoreCase);

            if (keyComp == null && !isQuestChimeral)
                return false;

            bool isCampaignChimeral = isQuestChimeral ||
                name.Contains("Chimeral", StringComparison.OrdinalIgnoreCase) ||
                (keyComp != null && keyComp.NumberOfTrials <= 4);

            if (isCampaignChimeral && !s.AutoRunCampaignChaosAscendancy)
                return false;
            if (!isCampaignChimeral && !s.AutoRunEndgameUltimatums)
                return false;
            if (keyComp != null && keyComp.NumberOfTrials > s.ChaosMaxTrials)
                return false;
            if (!isCampaignChimeral && keyComp != null && keyComp.AreaLevel > playerLevel + 3)
                return false;

            return true;
        }

        private static Item FindQualifyingUltimatumInInventory(ForbiddenRitesSettings s)
        {
            var invCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
            var items = invCtrl?.Inventory?.Items;
            if (items == null)
                return null;

            Item best = null;
            double bestScore = -1.0;

            foreach (var item in items)
            {
                if (!IsQualifyingUltimatumItem(item, s))
                    continue;

                string name = item.FullName ?? item.Name ?? string.Empty;
                bool isQuestChimeral = item.Components?.UltimatumKeyComponent == null;
                double score = isQuestChimeral
                    ? 100.0
                    : Poe2CraftingAndTownLogistics.ScoreInscribedUltimatum(item, out _, out _, out _, out _);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = item;
                }
            }

            return best;
        }

        public async Task<bool> Run()
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return false;

            var s = ForbiddenRitesSettings.Instance;
            if (!s.EnableTrialOfChaos)
                return false;

            uint areaHash = LokiPoe.LocalData.AreaHash;
            if (areaHash != _lastAreaHash)
            {
                _lastAreaHash = areaHash;
                _completedPedestalIds.Clear();
                _checkedAirlockAltarThisInstance = false;
            }

            // 1. Handle AscendancyUi if opened after completing a Trial
            if (LokiPoe.InGameState.AscendancyUi.IsOpened)
            {
                return await HandleAscendancyUiAsync();
            }

            // 2. Handle TempleOfferingUi (or direct IngameUi "Temple Offering" panel) if open in Airlock
            if (LokiPoe.InGameState.TempleOfferingUi.IsOpened || TryFindTempleOfferingPanel(out _, out _, out _, out _))
            {
                return await HandleTempleOfferingUiAsync(s);
            }

            // 3. Airlock entry: insert Inscribed Ultimatum & enter Trial portal
            if (IsInTempleOfChaosAirlock())
            {
                return await HandleAirlockAsync(s);
            }

            // 4. Inside an active Trial of Chaos / Ultimatum arena
            if (IsInUltimatumTrialArena())
            {
                return await HandleTrialArenaAsync(s);
            }

            // Never hijack Acts 1-3, active campaign quests, or active maps when outside Temple of Chaos.
            if (!IsActivelySeekingTempleOfChaos())
                return false;

            // 5. In Jiquani's Machinarium (G3_6_1) with qualifying Ultimatum -> step back into Chimeral Wetlands (G3_5)
            var area = LokiPoe.CurrentWorldArea;
            if (area != null &&
                string.Equals(area.Id, "G3_6_1", StringComparison.OrdinalIgnoreCase) &&
                FindQualifyingUltimatumInInventory(s) != null)
            {
                var wetlandsTransition = LokiPoe.ObjectManager.GetObjectsByType<DreamPoeBot.Loki.Game.Objects.AreaTransition>()
                    .Where(t => t != null && t.IsValid && t.IsTargetable)
                    .FirstOrDefault(t => (t.Name ?? string.Empty).Contains("Chimeral Wetlands", StringComparison.OrdinalIgnoreCase));

                if (wetlandsTransition != null)
                {
                    if (wetlandsTransition.Distance > 25f)
                    {
                        PlayerMoverManager.Current.MoveTowards(wetlandsTransition.Position);
                        await Coroutine.Yield();
                        return true;
                    }
                    if (_interactThrottle.ElapsedMilliseconds >= 750)
                    {
                        _interactThrottle.Restart();
                        await Coroutines.FinishCurrentAction();
                        await Coroutines.InteractWith(wetlandsTransition, false);
                        await Coroutine.Sleep(500);
                    }
                    return true;
                }
            }

            // 6. In Chimeral Wetlands (G3_5) with qualifying Ultimatum -> enter The Temple of Chaos transition if visible
            if (area != null &&
                string.Equals(area.Id, "G3_5", StringComparison.OrdinalIgnoreCase) &&
                FindQualifyingUltimatumInInventory(s) != null)
            {
                var chaosTransition = LokiPoe.ObjectManager.GetObjectsByType<DreamPoeBot.Loki.Game.Objects.AreaTransition>()
                    .Where(t => t != null && t.IsValid && t.IsTargetable)
                    .FirstOrDefault(t => (t.Name ?? string.Empty).Contains("Temple of Chaos", StringComparison.OrdinalIgnoreCase));

                if (chaosTransition != null)
                {
                    if (chaosTransition.Distance > 25f)
                    {
                        PlayerMoverManager.Current.MoveTowards(chaosTransition.Position);
                        await Coroutine.Yield();
                        return true;
                    }
                    if (_interactThrottle.ElapsedMilliseconds >= 750)
                    {
                        _interactThrottle.Restart();
                        await Coroutines.FinishCurrentAction();
                        await Coroutines.InteractWith(chaosTransition, false);
                        await Coroutine.Sleep(500);
                    }
                    return true;
                }
            }

            // 6. In Hideout, Town, or near a Waypoint (not in G3_5) with a qualifying Inscribed Ultimatum -> travel to Temple of Chaos (or G3_5)
            bool isG35 = area != null && string.Equals(area.Id, "G3_5", StringComparison.OrdinalIgnoreCase);
            bool nearWaypoint = !isG35 && LokiPoe.ObjectManager.Objects
                .Any(o => o != null && o.IsValid && o.IsTargetable && o.Distance <= 80f &&
                          (o is Waypoint || (o.Name ?? string.Empty).Contains("Waypoint", StringComparison.OrdinalIgnoreCase)));

            if (area != null && (area.IsTown || area.IsHideoutArea || nearWaypoint || LokiPoe.InGameState.WorldUi.IsOpened) &&
                DateTime.UtcNow >= _travelCooldownUntilUtc &&
                FindQualifyingUltimatumInInventory(s) != null)
            {
                return await HandleTravelToTempleOfChaosAsync();
            }

            return false;
        }

        private async Task<bool> HandleTravelToTempleOfChaosAsync()
        {
            if (LokiPoe.InGameState.WorldUi.IsOpened)
            {
                if (_actionThrottle.ElapsedMilliseconds >= 1000)
                {
                    _actionThrottle.Restart();
                    Log.Info("[TrialOfChaosTask] WorldUi is open — calling TakeWaypoint(\"G3_10\", false, 5, true)...");
                    var res = LokiPoe.InGameState.WorldUi.TakeWaypoint("G3_10", false, 5, true);
                    Log.InfoFormat("[TrialOfChaosTask] TakeWaypoint(G3_10) -> {0}", res);

                    if (!res.ToString().Equals("None", StringComparison.OrdinalIgnoreCase))
                    {
                        Log.Info("[TrialOfChaosTask] Trying SwitchToActMouse(3) + GoToTempleOfChaos()...");
                        LokiPoe.InGameState.WorldUi.SwitchToActMouse(3, 0);
                        await Coroutine.Sleep(350);
                        var chaosRes = LokiPoe.InGameState.WorldUi.GoToTempleOfChaos();
                        Log.InfoFormat("[TrialOfChaosTask] GoToTempleOfChaos() -> {0}", chaosRes);

                        if (!chaosRes.ToString().Equals("None", StringComparison.OrdinalIgnoreCase))
                        {
                            Log.Info("[TrialOfChaosTask] Temple of Chaos waypoint not unlocked yet — warping to Chimeral Wetlands (G3_5) to walk in...");
                            var g35Res = LokiPoe.InGameState.WorldUi.TakeWaypoint("G3_5", false, 5, true);
                            Log.InfoFormat("[TrialOfChaosTask] TakeWaypoint(G3_5) -> {0}", g35Res);
                            if (!g35Res.ToString().Equals("None", StringComparison.OrdinalIgnoreCase))
                            {
                                _travelCooldownUntilUtc = DateTime.UtcNow.AddSeconds(60);
                                Log.WarnFormat("[TrialOfChaosTask] Could not travel to Temple of Chaos or G3_5 ({0}); backing off for 60s.", g35Res);
                                await Coroutines.CloseBlockingWindows();
                            }
                        }
                    }
                    await Coroutine.Sleep(800);
                }
                return true;
            }

            var wp = LokiPoe.ObjectManager.Objects
                .Where(o => o != null && o.IsValid && o.IsTargetable && (o is Waypoint || (o.Name ?? string.Empty).Contains("Waypoint", StringComparison.OrdinalIgnoreCase)))
                .OrderBy(o => o.Distance)
                .FirstOrDefault();

            if (wp == null)
                return false;

            if (wp.Distance > 25f)
            {
                PlayerMoverManager.Current.MoveTowards(wp.Position);
                await Coroutine.Yield();
                return true;
            }

            if (_interactThrottle.ElapsedMilliseconds >= 800)
            {
                _interactThrottle.Restart();
                await Coroutines.FinishCurrentAction();
                await Coroutines.InteractWith(wp, false);
                await Coroutine.Sleep(450);
            }
            return true;
        }

        private async Task<bool> HandleAscendancyUiAsync()
        {
            var classes = LokiPoe.InGameState.AscendancyUi.AvailableClasses;
            if (classes == null || classes.Count == 0)
                return false;

            // Prefer Lich for Witch ED/Contagion build, otherwise first available
            var preferred = classes.FirstOrDefault(c =>
                c.ToString().Contains("Lich", StringComparison.OrdinalIgnoreCase));
            if (preferred == default && classes.Count > 0)
                preferred = classes[0];

            if (_actionThrottle.ElapsedMilliseconds >= 800)
            {
                _actionThrottle.Restart();
                Log.InfoFormat("[TrialOfChaosTask] Ascending to class: {0}", preferred);
                await LokiPoe.InGameState.AscendancyUi.Ascend(preferred);
                await Coroutine.Sleep(500);
            }
            return true;
        }

        private static bool TryFindTempleOfferingPanel(
            out DreamPoeBot.Loki.Element panel,
            out DreamPoeBot.Loki.Element slotEl,
            out bool slotHasItem,
            out DreamPoeBot.Loki.Element openBtn)
        {
            panel = null;
            slotEl = null;
            slotHasItem = false;
            openBtn = null;

            var ingameUi = DreamPoeBot.Loki.Controllers.GameController.Instance?.Game?.IngameState?.IngameUi;
            if (ingameUi == null || ingameUi.Children == null)
                return false;

            for (int i = 0; i < ingameUi.Children.Count; i++)
            {
                var c = ingameUi.Children[i];
                if (c == null || !c.IsVisible || c.Children == null || c.Children.Count < 4)
                    continue;

                string title = null;
                try { title = c.Children[1]?.Children?.FirstOrDefault()?.Text; } catch { }
                if (!string.Equals(title, "Temple Offering", StringComparison.OrdinalIgnoreCase))
                    continue;

                panel = c;
                try
                {
                    slotEl = c.Children[3]?.Children?.ElementAtOrDefault(0);
                    var slotInner = slotEl?.Children?.FirstOrDefault();
                    slotHasItem = slotInner != null && slotInner.IsVisible;
                    openBtn = c.Children[3]?.Children?.ElementAtOrDefault(1)?.Children?.ElementAtOrDefault(0)?.Children?.ElementAtOrDefault(0);
                }
                catch { }
                return true;
            }
            return false;
        }

        private async Task<bool> HandleTempleOfferingUiAsync(ForbiddenRitesSettings s)
        {
            bool hasDirectPanel = TryFindTempleOfferingPanel(out _, out var slotEl, out bool slotHasItem, out var openBtn);
            bool hasOfferingItem = LokiPoe.InGameState.TempleOfferingUi.TempleOfferingItem != null || slotHasItem;

            if (!hasOfferingItem)
            {
                var cursorItem = LokiPoe.InGameState.CursorItemOverlay.Item;
                if (IsQualifyingUltimatumItem(cursorItem, s) && hasDirectPanel && slotEl != null)
                {
                    if (_actionThrottle.ElapsedMilliseconds >= 500)
                    {
                        _actionThrottle.Restart();
                        var clickPos = slotEl.CenterClickLocation();
                        Log.InfoFormat("[TrialOfChaosTask] Cursor already holds '{0}'; placing into offering slot @ {1}.", cursorItem.Name, clickPos);
                        MouseManager.SetMousePosition(clickPos, false);
                        await Coroutine.Sleep(80);
                        MouseManager.ClickLMB(clickPos.X, clickPos.Y);
                        await Coroutine.Sleep(350);
                    }
                    return true;
                }

                var keyItem = FindQualifyingUltimatumInInventory(s);
                if (keyItem == null)
                {
                    _checkedAirlockAltarThisInstance = true;
                    Log.Warn("[TrialOfChaosTask] TempleOfferingUi is open but no qualifying Inscribed Ultimatum found in inventory or slot.");
                    await Coroutines.CloseBlockingWindows();
                    await Coroutine.Sleep(250);
                    return true;
                }

                if (_actionThrottle.ElapsedMilliseconds >= 600)
                {
                    _actionThrottle.Restart();
                    Log.InfoFormat("[TrialOfChaosTask] Slotting Inscribed Ultimatum '{0}' (LocalId={1}) into TempleOfferingUi.", keyItem.FullName ?? keyItem.Name, keyItem.LocalId);
                    var invCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
                    invCtrl?.FastMove(keyItem.LocalId);
                    await Coroutine.Sleep(350);

                    // Fallback if FastMove didn't slot it into the direct IngameUi panel
                    if (hasDirectPanel && slotEl != null)
                    {
                        TryFindTempleOfferingPanel(out _, out slotEl, out bool nowSlotted, out _);
                        if (!nowSlotted)
                        {
                            bool stillInInv = invCtrl?.Inventory?.Items?.Any(i => i != null && i.IsValid && i.LocalId == keyItem.LocalId) ?? false;
                            if (stillInInv)
                            {
                                Log.Info("[TrialOfChaosTask] FastMove did not slot key; using Pickup + 2D click on offering slot.");
                                invCtrl.Pickup(keyItem.LocalId);
                                await Coroutine.Sleep(200);
                                if (LokiPoe.InGameState.CursorItemOverlay.Item != null)
                                {
                                    var clickPos = slotEl.CenterClickLocation();
                                    MouseManager.SetMousePosition(clickPos, false);
                                    await Coroutine.Sleep(80);
                                    MouseManager.ClickLMB(clickPos.X, clickPos.Y);
                                    await Coroutine.Sleep(300);
                                }
                            }
                        }
                    }
                }
                return true;
            }

            if (_actionThrottle.ElapsedMilliseconds >= 800)
            {
                _actionThrottle.Restart();
                if (LokiPoe.InGameState.TempleOfferingUi.IsOpened)
                {
                    var res = LokiPoe.InGameState.TempleOfferingUi.Open();
                    Log.InfoFormat("[TrialOfChaosTask] TempleOfferingUi.Open() -> {0}", res);
                }
                else if (openBtn != null && openBtn.IsVisible)
                {
                    var clickPos = openBtn.CenterClickLocation();
                    Log.InfoFormat("[TrialOfChaosTask] Clicking direct Temple Offering OPEN button @ {0}.", clickPos);
                    MouseManager.SetMousePosition(clickPos, false);
                    await Coroutine.Sleep(80);
                    MouseManager.ClickLMB(clickPos.X, clickPos.Y);
                }
                await Coroutine.Sleep(600);
            }
            return true;
        }

        private async Task<bool> HandleAirlockAsync(ForbiddenRitesSettings s)
        {
            // Look for an already-opened Trial entrance (NetworkObject: UltimatumEntrance "The Trial of Chaos" or AreaTransition)
            var trialPortal = LokiPoe.ObjectManager.Objects
                .Where(t => t != null && t.IsValid && t.IsTargetable)
                .FirstOrDefault(t =>
                {
                    string n = t.Name ?? string.Empty;
                    string m = t.Metadata ?? string.Empty;
                    return m.Contains("UltimatumEntrance", StringComparison.OrdinalIgnoreCase) &&
                           !m.Contains("Pedestal", StringComparison.OrdinalIgnoreCase) ||
                           n.Equals("The Trial of Chaos", StringComparison.OrdinalIgnoreCase) ||
                           (t is DreamPoeBot.Loki.Game.Objects.AreaTransition &&
                            (n.Contains("Trial", StringComparison.OrdinalIgnoreCase) ||
                             n.Contains("Ultimatum", StringComparison.OrdinalIgnoreCase)));
                });

            if (trialPortal != null && (s.AutoRunCampaignChaosAscendancy || s.AutoRunEndgameUltimatums))
            {
                if (trialPortal.Distance > 25f)
                {
                    PlayerMoverManager.Current.MoveTowards(trialPortal.Position);
                    await Coroutine.Yield();
                    return true;
                }

                if (_interactThrottle.ElapsedMilliseconds >= 750)
                {
                    _interactThrottle.Restart();
                    await Coroutines.FinishCurrentAction();
                    await Coroutines.InteractWith(trialPortal, false);
                    await Coroutine.Sleep(500);
                }
                return true;
            }

            var cursorKey = LokiPoe.InGameState.CursorItemOverlay.Item;
            var keyItem = IsQualifyingUltimatumItem(cursorKey, s) ? cursorKey : FindQualifyingUltimatumInInventory(s);
            if (keyItem == null && (_checkedAirlockAltarThisInstance || (!s.AutoRunCampaignChaosAscendancy && !s.AutoRunEndgameUltimatums)))
                return false;

            // Find the Temple Offering Altar in the Airlock
            var altar = LokiPoe.ObjectManager.Objects
                .Where(o => o != null && o.IsValid && o.IsTargetable)
                .FirstOrDefault(o =>
                {
                    string n = o.Name ?? string.Empty;
                    string m = o.Metadata ?? string.Empty;
                    return n.Contains("Offering", StringComparison.OrdinalIgnoreCase) ||
                           n.Contains("Ultimatum", StringComparison.OrdinalIgnoreCase) ||
                           m.Contains("TempleOffering", StringComparison.OrdinalIgnoreCase) ||
                           m.Contains("UltimatumAltar", StringComparison.OrdinalIgnoreCase);
                });

            if (altar == null)
                return false;

            if (altar.Distance > 25f)
            {
                PlayerMoverManager.Current.MoveTowards(altar.Position);
                await Coroutine.Yield();
                return true;
            }

            if (_interactThrottle.ElapsedMilliseconds >= 750)
            {
                _interactThrottle.Restart();
                await Coroutines.FinishCurrentAction();
                await Coroutines.InteractWith(altar, false);
                await Coroutine.Sleep(400);
            }

            return true;
        }

        private async Task<bool> HandleTrialArenaAsync(ForbiddenRitesSettings s)
        {
            var interactable = LokiPoe.ObjectManager.UltimatumChallengeInteractables
                .Where(u => u != null && u.IsValid &&
                            (u.IsTargetable || u.IsInterfaceVisible || u.IsTrialActive || u.IsTrialCompleted))
                .OrderBy(u => u.Distance)
                .FirstOrDefault();

            if (interactable == null)
            {
                // 1. Call elevator via targetable LiftButton if present
                var liftButton = LokiPoe.ObjectManager.Objects
                    .Where(o => o != null && o.IsValid && o.IsTargetable && o.Distance <= 160f &&
                                (o.Metadata ?? string.Empty).Contains("LiftButton", StringComparison.OrdinalIgnoreCase) &&
                                !(o.Metadata ?? string.Empty).Contains("Platform", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(o => o.Distance)
                    .FirstOrDefault();

                if (liftButton != null)
                {
                    Vector2i btnWalk = DreamPoeBot.Loki.Bot.Pathfinding.ExilePather.IsWalkable(liftButton.Position)
                        ? liftButton.Position
                        : DreamPoeBot.Loki.Bot.Pathfinding.ExilePather.FastWalkablePositionFor(liftButton.Position, 15, true);
                    if (btnWalk != Vector2i.Zero &&
                        DreamPoeBot.Loki.Bot.Pathfinding.ExilePather.PathExistsBetween(LokiPoe.MyPosition, btnWalk))
                    {
                        if (liftButton.Distance > 25f)
                        {
                            PlayerMoverManager.Current.MoveTowards(btnWalk);
                            await Coroutine.Yield();
                            return true;
                        }
                        if (_interactThrottle.ElapsedMilliseconds >= 800)
                        {
                            _interactThrottle.Restart();
                            Log.InfoFormat("[TrialOfChaosTask] Clicking LiftButton @ {0}.", liftButton.Position);
                            await Coroutines.FinishCurrentAction();
                            await Coroutines.InteractWith(liftButton, false);
                            await Coroutine.Sleep(450);
                        }
                        return true;
                    }
                }

                // 2. Handle Trial of Chaos descending/ascending lift platforms (LiftPlatformLarge / LiftBlockingLower)
                var lowerGate = LokiPoe.ObjectManager.Objects
                    .OfType<DreamPoeBot.Loki.Game.Objects.TriggerableBlockage>()
                    .FirstOrDefault(b => b != null && b.IsValid && !b.IsOpened &&
                                         (b.Metadata ?? string.Empty).Contains("LiftBlockingLower", StringComparison.OrdinalIgnoreCase) &&
                                         b.Distance <= 260f);
                if (lowerGate != null)
                {
                    bool isAscendingPlinth = LokiPoe.ObjectManager.Objects.Any(o =>
                        o != null && o.IsValid &&
                        (o.Metadata ?? string.Empty).Contains("LiftMovementController_UpDisabledUntilComplete", StringComparison.OrdinalIgnoreCase) &&
                        o.Position.Distance(lowerGate.Position) <= 30f);
                    bool nearbySwitchEnabled = !isAscendingPlinth || LokiPoe.ObjectManager.Objects.Any(o =>
                        o != null && o.IsValid &&
                        (o.Metadata ?? string.Empty).Contains("LiftButton", StringComparison.OrdinalIgnoreCase) &&
                        !(o.Metadata ?? string.Empty).Contains("Platform", StringComparison.OrdinalIgnoreCase) &&
                        o.Position.Distance(lowerGate.Position) <= 60f &&
                        (o.Components?.StateMachineComponent?.StageStates?.Any(st =>
                            string.Equals(st.Name, "enabled", StringComparison.OrdinalIgnoreCase) && st.Value >= 1) ?? false));

                    var upperGate = LokiPoe.ObjectManager.Objects
                        .OfType<DreamPoeBot.Loki.Game.Objects.TriggerableBlockage>()
                        .FirstOrDefault(b => b != null && b.IsValid &&
                                             (b.Metadata ?? string.Empty).Contains("LiftBlockingUpper", StringComparison.OrdinalIgnoreCase) &&
                                             b.Position.Distance(lowerGate.Position) <= 40f);
                    if (nearbySwitchEnabled && (upperGate == null || upperGate.IsOpened))
                    {
                        var platform = LokiPoe.ObjectManager.Objects
                            .FirstOrDefault(o => o != null && o.IsValid &&
                                                 ((o.Metadata ?? string.Empty).Contains("LiftPlatform", StringComparison.OrdinalIgnoreCase) ||
                                                  (o.Metadata ?? string.Empty).Contains("LiftButton_Platform", StringComparison.OrdinalIgnoreCase)) &&
                                                 o.Position.Distance(lowerGate.Position) <= 30f);
                        Vector2i liftCenter = platform?.Position ?? lowerGate.Position;
                        Vector2i liftWalk = DreamPoeBot.Loki.Bot.Pathfinding.ExilePather.IsWalkable(liftCenter)
                            ? liftCenter
                            : DreamPoeBot.Loki.Bot.Pathfinding.ExilePather.FastWalkablePositionFor(liftCenter, 15, true);
                        if (liftWalk != Vector2i.Zero &&
                            liftWalk.Distance(liftCenter) <= 20f &&
                            DreamPoeBot.Loki.Bot.Pathfinding.ExilePather.PathExistsBetween(LokiPoe.MyPosition, liftWalk))
                        {
                            if (LokiPoe.MyPosition.Distance(liftWalk) > 10f)
                            {
                                PlayerMoverManager.Current.MoveTowards(liftWalk);
                                await Coroutine.Yield();
                            }
                            else
                            {
                                // Stand on plinth/platform center while elevator raises or descends
                                await Coroutine.Sleep(250);
                            }
                            return true;
                        }
                    }
                }

                // 3. Treasure / Ascendancy room: Ascendancy Pedestal (ascended=0), Reward Chest, or AscendancyAltar
                var treasureTarget = LokiPoe.ObjectManager.Objects
                    .Where(o => o != null && o.IsValid && o.IsTargetable && o.Distance <= 160f)
                    .FirstOrDefault(o =>
                    {
                        string m = o.Metadata ?? string.Empty;
                        if (m.Contains("UltimatumTreasureRoomPedestal", StringComparison.OrdinalIgnoreCase))
                        {
                            bool alreadyAscended = o.Components?.StateMachineComponent?.StageStates?.Any(st =>
                                string.Equals(st.Name, "ascended", StringComparison.OrdinalIgnoreCase) && st.Value >= 1) ?? false;
                            return !alreadyAscended;
                        }
                        return m.Contains("UltimatumRewardChest", StringComparison.OrdinalIgnoreCase) ||
                               m.Contains("AscendancyAltar", StringComparison.OrdinalIgnoreCase);
                    });
                if (treasureTarget != null)
                {
                    if (treasureTarget.Distance > 25f)
                    {
                        PlayerMoverManager.Current.MoveTowards(treasureTarget.Position);
                        await Coroutine.Yield();
                        return true;
                    }
                    if (_interactThrottle.ElapsedMilliseconds >= 750)
                    {
                        _interactThrottle.Restart();
                        await Coroutines.InteractWith(treasureTarget, false);
                        await Coroutine.Sleep(400);
                    }
                    return true;
                }
                return false;
            }

            // State A: Active Trial encounter running — handle room objectives
            if (interactable.IsTrialActive)
            {
                return await HandleActiveTrialObjectiveAsync(interactable);
            }

            // State B: Trial room completed — move to next pedestal / reward / exit transition
            if (interactable.IsTrialCompleted)
            {
                _completedPedestalIds.Add(interactable.Id);

                var nextPedestal = LokiPoe.ObjectManager.UltimatumChallengeInteractables
                    .Where(u => u != null && u.IsValid && !_completedPedestalIds.Contains(u.Id) && !u.IsTrialCompleted)
                    .OrderBy(u => u.Distance)
                    .FirstOrDefault();

                if (nextPedestal != null)
                {
                    if (nextPedestal.Distance > 25f)
                    {
                        PlayerMoverManager.Current.MoveTowards(nextPedestal.Position);
                        await Coroutine.Yield();
                        return true;
                    }
                    if (_interactThrottle.ElapsedMilliseconds >= 750)
                    {
                        _interactThrottle.Restart();
                        await Coroutines.InteractWith(nextPedestal, false);
                        await Coroutine.Sleep(350);
                    }
                    return true;
                }

                // Look for Ascendancy Altar or Reward Chest or Exit Door/Elevator
                var postTrialTarget = LokiPoe.ObjectManager.Objects
                    .Where(o => o != null && o.IsValid && o.IsTargetable)
                    .FirstOrDefault(o =>
                    {
                        string n = o.Name ?? string.Empty;
                        string m = o.Metadata ?? string.Empty;
                        return n.Contains("Ascendancy", StringComparison.OrdinalIgnoreCase) ||
                               m.Contains("AscendancyAltar", StringComparison.OrdinalIgnoreCase) ||
                               (o is DreamPoeBot.Loki.Game.Objects.Chest && n.Contains("Reward", StringComparison.OrdinalIgnoreCase));
                    });

                if (postTrialTarget != null)
                {
                    if (postTrialTarget.Distance > 25f)
                    {
                        PlayerMoverManager.Current.MoveTowards(postTrialTarget.Position);
                        await Coroutine.Yield();
                        return true;
                    }
                    if (_interactThrottle.ElapsedMilliseconds >= 750)
                    {
                        _interactThrottle.Restart();
                        await Coroutines.InteractWith(postTrialTarget, false);
                        await Coroutine.Sleep(400);
                    }
                    return true;
                }

                return false;
            }

            // State C: Waiting at pedestal to pick modifier & BeginTrial() (or TakeReward())
            if (!interactable.IsInterfaceVisible)
            {
                if (interactable.Distance > 25f)
                {
                    PlayerMoverManager.Current.MoveTowards(interactable.Position);
                    await Coroutine.Yield();
                    return true;
                }

                if (_interactThrottle.ElapsedMilliseconds >= 750)
                {
                    _interactThrottle.Restart();
                    await Coroutines.FinishCurrentAction();
                    await Coroutines.InteractWith(interactable, false);
                    await Coroutine.Sleep(350);
                }
                return true;
            }

            // Modifier picker UI is open
            var eval = ChaosModifierScorer.EvaluateOptions(interactable.Options, interactable.RewardItem, s);
            if (_actionThrottle.ElapsedMilliseconds < 600)
            {
                await Coroutine.Yield();
                return true;
            }
            _actionThrottle.Restart();

            if (eval.ShouldCashOut)
            {
                Log.WarnFormat("[TrialOfChaosTask] Smart Cash-Out triggered: {0}", eval.Reason);
                var takeRes = interactable.TakeReward();
                Log.InfoFormat("[TrialOfChaosTask] TakeReward() -> {0}", takeRes);
                await Coroutine.Sleep(500);
                return true;
            }

            if (eval.BestOption != null)
            {
                if (interactable.SelectedOption == null ||
                    !string.Equals(interactable.SelectedOption.Id, eval.BestOption.Id, StringComparison.Ordinal))
                {
                    Log.InfoFormat("[TrialOfChaosTask] {0}", eval.Reason);
                    var selRes = interactable.SelectOption(eval.BestOption);
                    Log.InfoFormat("[TrialOfChaosTask] SelectOption() -> {0}", selRes);
                    if (selRes.ToString().Contains("NotFound", StringComparison.OrdinalIgnoreCase))
                    {
                        var optionCards = FindUltimatumOptionCards(interactable.Ui);
                        int bestIdx = -1;
                        if (interactable.Options != null)
                        {
                            for (int i = 0; i < interactable.Options.Count; i++)
                            {
                                if (interactable.Options[i] != null &&
                                    string.Equals(interactable.Options[i].Id, eval.BestOption.Id, StringComparison.Ordinal))
                                {
                                    bestIdx = i;
                                    break;
                                }
                            }
                        }
                        if (bestIdx < 0) bestIdx = 0;
                        if (optionCards != null && bestIdx < optionCards.Count)
                        {
                            var cardPos = optionCards[bestIdx].CenterClickLocation();
                            Log.InfoFormat("[TrialOfChaosTask] Clicking Ultimatum option card[{0}] '{1}' @ {2}...",
                                bestIdx, eval.BestOption.Id, cardPos);
                            MouseManager.SetMousePosition(cardPos, false);
                            await Coroutine.Sleep(80);
                            MouseManager.ClickLMB(cardPos.X, cardPos.Y);
                            await Coroutine.Sleep(250);
                        }
                    }
                    await Coroutine.Sleep(250);
                }

                var beginRes = interactable.BeginTrial();
                Log.InfoFormat("[TrialOfChaosTask] BeginTrial() -> {0}", beginRes);
                if (beginRes.ToString().Contains("OptionNotSelected", StringComparison.OrdinalIgnoreCase) ||
                    beginRes.ToString().Contains("NotFound", StringComparison.OrdinalIgnoreCase))
                {
                    var beginBtn = FindVisibleChildWithText(interactable.Ui, "begin");
                    if (beginBtn != null)
                    {
                        var clickPos = beginBtn.CenterClickLocation();
                        Log.InfoFormat("[TrialOfChaosTask] Clicking direct Ultimatum 'begin' button @ {0}...", clickPos);
                        MouseManager.SetMousePosition(clickPos, false);
                        await Coroutine.Sleep(80);
                        MouseManager.ClickLMB(clickPos.X, clickPos.Y);
                        await Coroutine.Sleep(400);
                    }
                }
                await Coroutine.Sleep(400);
            }

            return true;
        }

        private static List<DreamPoeBot.Loki.Element> FindUltimatumOptionCards(DreamPoeBot.Loki.Element root, int depth = 0)
        {
            if (root == null || depth > 8 || !root.IsVisible)
                return null;
            if (root.Children != null && root.Children.Count == 3 &&
                root.Children.All(c => c != null && c.IsVisible && c.Width >= 50f && c.Width <= 120f && c.Height >= 50f && c.Height <= 120f))
            {
                return root.Children.OrderBy(c => c.CenterClickLocation().X).ToList();
            }
            if (root.Children != null)
            {
                foreach (var c in root.Children)
                {
                    var found = FindUltimatumOptionCards(c, depth + 1);
                    if (found != null)
                        return found;
                }
            }
            return null;
        }

        private static DreamPoeBot.Loki.Element FindVisibleChildWithText(DreamPoeBot.Loki.Element root, string needle, int depth = 0)
        {
            if (root == null || depth > 8 || !root.IsVisible)
                return null;
            try
            {
                if (!string.IsNullOrWhiteSpace(root.Text) &&
                    root.Text.Contains(needle, StringComparison.OrdinalIgnoreCase))
                    return root;
            }
            catch { }
            if (root.Children != null)
            {
                foreach (var c in root.Children)
                {
                    var found = FindVisibleChildWithText(c, needle, depth + 1);
                    if (found != null)
                        return found;
                }
            }
            return null;
        }

        private async Task<bool> HandleActiveTrialObjectiveAsync(UltimatumChallengeInteractable interactable)
        {
            // 1. Soul Core delivery: if we are carrying a Soul Core or one is nearby, deliver to unfilled pedestal
            var soulCorePedestal = LokiPoe.ObjectManager.Objects
                .Where(o => o != null && o.IsValid && o.IsTargetable)
                .FirstOrDefault(o =>
                {
                    string n = o.Name ?? string.Empty;
                    string m = o.Metadata ?? string.Empty;
                    return (n.Contains("Soul Core", StringComparison.OrdinalIgnoreCase) &&
                            (n.Contains("Pedestal", StringComparison.OrdinalIgnoreCase) ||
                             n.Contains("Altar", StringComparison.OrdinalIgnoreCase) ||
                             n.Contains("Socket", StringComparison.OrdinalIgnoreCase))) ||
                           m.Contains("UltimatumSoulCorePedestal", StringComparison.OrdinalIgnoreCase);
                });

            bool carryingSoulCore = (LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items ??
                                     LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items)?
                .Any(i => i != null && i.IsValid &&
                          (i.Name ?? string.Empty).Contains("Soul Core", StringComparison.OrdinalIgnoreCase)) ?? false;

            if (!carryingSoulCore && soulCorePedestal != null)
            {
                Vector2i myPos = LokiPoe.MyPosition;
                NetworkObject groundSoulCore = LokiPoe.ObjectManager.GetObjectsByType<DreamPoeBot.Loki.Game.Objects.WorldItem>()
                    .Where(w => w != null && w.IsValid && w.IsTargetable &&
                                (((w.Name ?? string.Empty).Contains("Soul Core", StringComparison.OrdinalIgnoreCase)) ||
                                 ((w.Item?.FullName ?? string.Empty).Contains("Soul Core", StringComparison.OrdinalIgnoreCase)) ||
                                 ((w.Item?.Name ?? string.Empty).Contains("Soul Core", StringComparison.OrdinalIgnoreCase)) ||
                                 ((w.Item?.Metadata ?? string.Empty).Contains("SoulCore", StringComparison.OrdinalIgnoreCase))))
                    .Cast<NetworkObject>()
                    .Concat(LokiPoe.ObjectManager.Objects
                        .Where(o => o != null && o.IsValid && o.IsTargetable &&
                                    !(o is DreamPoeBot.Loki.Game.Objects.Monster) &&
                                    !(o is DreamPoeBot.Loki.Game.Objects.Player) &&
                                    !(o is DreamPoeBot.Loki.Game.Objects.WorldItem) &&
                                    o.Id != soulCorePedestal.Id &&
                                    !(((o.Name ?? string.Empty).Contains("Pedestal", StringComparison.OrdinalIgnoreCase)) ||
                                      ((o.Name ?? string.Empty).Contains("Altar", StringComparison.OrdinalIgnoreCase)) ||
                                      ((o.Name ?? string.Empty).Contains("Socket", StringComparison.OrdinalIgnoreCase)) ||
                                      ((o.Metadata ?? string.Empty).Contains("Pedestal", StringComparison.OrdinalIgnoreCase))) &&
                                    (((o.Name ?? string.Empty).Contains("Soul Core", StringComparison.OrdinalIgnoreCase)) ||
                                     ((o.Metadata ?? string.Empty).Contains("SoulCore", StringComparison.OrdinalIgnoreCase)))))
                    .Where(o =>
                    {
                        Vector2i wp = ExilePather.IsWalkable(o.Position) ? o.Position : ExilePather.FastWalkablePositionFor(o.Position, 20, true);
                        return wp != Vector2i.Zero && ExilePather.PathExistsBetween(myPos, wp);
                    })
                    .OrderBy(o => o.Distance)
                    .FirstOrDefault();

                if (groundSoulCore != null)
                {
                    Vector2i coreWalk = ExilePather.IsWalkable(groundSoulCore.Position)
                        ? groundSoulCore.Position
                        : ExilePather.FastWalkablePositionFor(groundSoulCore.Position, 20, true);
                    if (coreWalk == Vector2i.Zero) coreWalk = groundSoulCore.Position;

                    if (groundSoulCore.Distance > 18f)
                    {
                        PlayerMoverManager.Current?.MoveTowards(coreWalk);
                        await Coroutine.Yield();
                        return true;
                    }

                    if (_interactThrottle.ElapsedMilliseconds >= 650)
                    {
                        _interactThrottle.Restart();
                        Log.InfoFormat("[TrialOfChaosTask] Picking up ground Soul Core '{0}' at {1} (dist={2:F1})...",
                            groundSoulCore.Name, groundSoulCore.Position, groundSoulCore.Distance);
                        await Coroutines.FinishCurrentAction(true);
                        await Coroutines.InteractWith(groundSoulCore, false);
                        await Coroutine.Sleep(300);
                    }

                    if (groundSoulCore is DreamPoeBot.Loki.Game.Objects.WorldItem && groundSoulCore.IsValid && groundSoulCore.Distance <= 85f)
                        return false;

                    return true;
                }
            }

            if (carryingSoulCore && soulCorePedestal != null)
            {
                if (soulCorePedestal.Distance > 22f)
                {
                    PlayerMoverManager.Current.MoveTowards(soulCorePedestal.Position);
                    await Coroutine.Yield();
                    return true;
                }
                if (_interactThrottle.ElapsedMilliseconds >= 650)
                {
                    _interactThrottle.Restart();
                    await Coroutines.InteractWith(soulCorePedestal, false);
                    await Coroutine.Sleep(350);
                }
                return true;
            }

            // 2. Escort room: stay tethered within 22f of moving Vaal Idol / Escort Beacon
            var escortEntity = LokiPoe.ObjectManager.Objects
                .Where(o => o != null && o.IsValid)
                .FirstOrDefault(o =>
                {
                    string n = o.Name ?? string.Empty;
                    string m = o.Metadata ?? string.Empty;
                    return m.Contains("UltimatumEscort", StringComparison.OrdinalIgnoreCase) ||
                           n.Contains("Vaal Idol", StringComparison.OrdinalIgnoreCase);
                });

            if (escortEntity != null)
            {
                if (escortEntity.Distance > 22f)
                {
                    PlayerMoverManager.Current.MoveTowards(escortEntity.Position);
                    await Coroutine.Yield();
                }
                else
                {
                    await Coroutine.Yield();
                }
                return true;
            }

            // 3. Survive / Slay / Boss: keep player inside the active arena near the challenge pedestal
            // Returning true suppresses ZoneExplorerTask from wandering outside the trial arena.
            if (interactable.Distance > 55f)
            {
                PlayerMoverManager.Current.MoveTowards(interactable.Position);
            }
            await Coroutine.Yield();
            return true;
        }
    }
}
