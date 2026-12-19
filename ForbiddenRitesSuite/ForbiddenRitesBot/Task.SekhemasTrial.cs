using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using DreamPoeBot.BotFramework;
using DreamPoeBot.Common;
using DreamPoeBot.Loki.Bot;
using DreamPoeBot.Loki.Bot.Pathfinding;
using DreamPoeBot.Loki.Common;
using DreamPoeBot.Loki.Components;
using DreamPoeBot.Loki.Coroutine;
using DreamPoeBot.Loki.Elements;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.GameData;
using DreamPoeBot.Loki.Game.Objects;
using log4net;

namespace ForbiddenRitesSuite.Bot
{
    /// <summary>
    /// Scores Trial of the Sekhemas rooms using room type, reward value, and affliction risk.
    /// </summary>
    public static class SekhemasRoomScorer
    {
        // PoE2 1.0.0 Rule: Damage dealt to Ward causes Honour loss; never treat Ward as Honour-safe mitigation.
        public const bool WardDamageCausesHonourLoss = true;
        public static bool IsWardHonourSafe => false;

        public static bool IsWardMitigationRiskyForHonour(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return false;

            // Ignore false substring matches like "Reward", "Forward", "Toward", "Upward", "Downward", "Inward", "Outward", "Afterward"
            bool mentionsWardWord = System.Text.RegularExpressions.Regex.IsMatch(
                text, @"\bWard\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return mentionsWardWord;
        }

        public static double ScoreRoom(TrialOfSeckhemasRoom room, ForbiddenRitesSettings s, bool lowHonour)
        {
            if (room == null)
                return -10000.0;

            string name = room.Name ?? string.Empty;
            string desc = room.Descriptions != null
                ? string.Join(" ", room.Descriptions.Where(d => !string.IsNullOrWhiteSpace(d)))
                : string.Empty;
            string combined = $"{name} {desc}";

            double score = 0.0;

            // 1. Room Type Priority: Boss > Ritual > Chalice > Hourglass > Gauntlet > Escape
            if (combined.Contains("Boss", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Zarokh", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Rattlecage", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Ashar", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Rafiq", StringComparison.OrdinalIgnoreCase))
            {
                score += 200.0;
            }
            else if (combined.Contains("Ritual", StringComparison.OrdinalIgnoreCase))
            {
                score += 120.0;
            }
            else if (combined.Contains("Chalice", StringComparison.OrdinalIgnoreCase))
            {
                score += 100.0;
            }
            else if (combined.Contains("Hourglass", StringComparison.OrdinalIgnoreCase))
            {
                score += 80.0;
            }
            else if (combined.Contains("Gauntlet", StringComparison.OrdinalIgnoreCase))
            {
                score += 50.0;
            }
            else if (combined.Contains("Escape", StringComparison.OrdinalIgnoreCase))
            {
                score += 40.0;
            }

            // 2. Reward Bonuses
            if (combined.Contains("Gold Key", StringComparison.OrdinalIgnoreCase)) score += 45.0;
            if (combined.Contains("Silver Key", StringComparison.OrdinalIgnoreCase)) score += 30.0;
            if (combined.Contains("Bronze Key", StringComparison.OrdinalIgnoreCase)) score += 15.0;
            if (combined.Contains("Boon", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Merchant", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Balbala", StringComparison.OrdinalIgnoreCase))
            {
                score += 35.0;
            }
            if (combined.Contains("Sacred Water", StringComparison.OrdinalIgnoreCase)) score += 25.0;
            if (combined.Contains("Relic", StringComparison.OrdinalIgnoreCase)) score += 30.0;
            if (combined.Contains("Honour", StringComparison.OrdinalIgnoreCase) &&
                (combined.Contains("Restore", StringComparison.OrdinalIgnoreCase) ||
                 combined.Contains("Fountain", StringComparison.OrdinalIgnoreCase)))
            {
                score += lowHonour ? 90.0 : 25.0;
            }

            // 3. Hard-Avoid / Run-Bricking Afflictions
            if (s.SekhemasAvoidNoHonourRecovery &&
                (combined.Contains("cannot recover Honour", StringComparison.OrdinalIgnoreCase) ||
                 combined.Contains("no Honour recovery", StringComparison.OrdinalIgnoreCase) ||
                 combined.Contains("cannot restore Honour", StringComparison.OrdinalIgnoreCase)))
            {
                return -1000.0;
            }

            if (s.SekhemasAvoidReducedMoveSpeed &&
                (combined.Contains("reduced Movement Speed", StringComparison.OrdinalIgnoreCase) ||
                 combined.Contains("less Movement Speed", StringComparison.OrdinalIgnoreCase)))
            {
                return -650.0;
            }

            if (s.SekhemasAvoidExtraMonsterDamage &&
                combined.Contains("Monsters deal", StringComparison.OrdinalIgnoreCase) &&
                (combined.Contains("more Damage", StringComparison.OrdinalIgnoreCase) ||
                 combined.Contains("increased Damage", StringComparison.OrdinalIgnoreCase)))
            {
                return -500.0;
            }

            if (combined.Contains("lose Honour", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Traps deal", StringComparison.OrdinalIgnoreCase))
            {
                score -= 220.0;
            }

            // PoE2 1.0.0: Damage dealt to Ward causes Honour loss. Never treat Ward boons/mods as Honour mitigation;
            // penalize rooms/afflictions that trade Honour/defenses for Ward or amplify Ward damage exposure.
            if (IsWardMitigationRiskyForHonour(combined) &&
                !combined.Contains("Restore", StringComparison.OrdinalIgnoreCase))
            {
                score -= 90.0;
            }

            if (!room.HasDetails)
                score -= 10.0;

            return score;
        }
    }

    /// <summary>
    /// Automates Path of Exile 2 Trial of the Sekhemas (G2_13):
    /// - Relic Altar setup (Djinn Barya + unique Vase relic + Honour relics)
    /// - Floor map room scoring & selection via TrialOfSeckhemasMapUi
    /// - In-room objectives (Fountains, Gauntlet/Escape levers & crystals, trap/beam dodge-rolling)
    /// - Balbala Boon shop purchases, Zarokh Sands of Time orbs, and final reward caches
    /// </summary>
    public class SekhemasTrialTask : ITask
    {
        private static readonly ILog Log = DreamPoeBot.Loki.Common.Logger.GetLoggerInstanceForType();
        private static readonly Stopwatch _dodgeSw = new Stopwatch();
        private static readonly Stopwatch _interactSw = new Stopwatch();
        private static readonly Stopwatch _mapSelectSw = new Stopwatch();

        private static uint _lastBalbalaAreaHash;
        private static bool _balbalaVisitedThisFloor;
        private static uint _lastAltarAreaHash;
        private static uint _lastWardNoticeAreaHash;
        private static bool _relicsLoadedThisRun;
        private static DateTime _travelCooldownUntilUtc = DateTime.MinValue;

        // PoE2 1.0.0 Rule: Damage dealt to Ward now causes Honour loss; never rely on Ward to absorb Honour hits.
        public const bool WardDamageCausesHonourLoss = true;
        public static bool IsWardHonourSafe => false;

        public static bool ShouldEvadeTrapOrHazard(bool hasWardProtection, bool hasActiveHazardWithinRange)
        {
            // Even when Ward is active, damage dealt to Ward drains Honour in PoE2 1.0.0 — always evade hazards.
            return hasActiveHazardWithinRange;
        }

        public static bool IsWardRelicName(string name, string metadata = null)
        {
            return SekhemasRoomScorer.IsWardMitigationRiskyForHonour(name) ||
                   SekhemasRoomScorer.IsWardMitigationRiskyForHonour(metadata);
        }

        private static bool HasActivePlayerWard()
        {
            try
            {
                if (!LokiPoe.IsInGame || LokiPoe.Me == null)
                    return false;

                var stats = LokiPoe.Me.Stats;
                if (stats != null)
                {
                    foreach (var kvp in stats)
                    {
                        if (kvp.Value > 0 && kvp.Key.ToString().Contains("Ward", StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                }

                var auras = LokiPoe.Me.Auras;
                if (auras != null)
                {
                    foreach (var aura in auras)
                    {
                        if (aura == null) continue;
                        if (SekhemasRoomScorer.IsWardMitigationRiskyForHonour(aura.InternalName) ||
                            SekhemasRoomScorer.IsWardMitigationRiskyForHonour(aura.Name))
                            return true;
                    }
                }
            }
            catch { }

            return false;
        }

        public string Name => "SekhemasTrialTask";
        public string Description => "Automates Trial of the Sekhemas (Relic Altar, room selection, traps, Balbala, Zarokh, caches).";
        public string Author => "ForbiddenRitesSuite";
        public string Version => "1.0.0";

        public void Start()
        {
            _dodgeSw.Reset();
            _interactSw.Reset();
            _mapSelectSw.Reset();
            _lastBalbalaAreaHash = 0;
            _balbalaVisitedThisFloor = false;
            _lastAltarAreaHash = 0;
            _relicsLoadedThisRun = false;
            _travelCooldownUntilUtc = DateTime.MinValue;
        }

        /// <summary>
        /// Returns true when the bot either has EnableSekhemasTrial enabled with a qualifying Barya,
        /// or AutoRunCampaignSekhemasAscendancy enabled and holds a Barya that unlocks missing Ascendancy points.
        /// </summary>
        public static bool IsActivelySeekingSekhemas()
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null)
                return false;

            // Seek Sekhemas whenever G2_13 waypoint is available and an Ascendancy Barya is ready (including Act 4+ ilvl 45/60/75!)
            var s = ForbiddenRitesSettings.Instance;
            if (s == null || (!s.EnableSekhemasTrial && !s.AutoRunCampaignSekhemasAscendancy))
                return false;

            return FindQualifyingBaryaInInventory(s) != null;
        }

        private static Item FindQualifyingBaryaInInventory(ForbiddenRitesSettings s)
        {
            var invItems = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items;
            if (invItems == null)
                return null;

            int playerLevel = LokiPoe.Me?.Level ?? 1;
            int totalAscPts = (int)LokiPoe.InstanceInfo.TotalAscendencyPoints;

            foreach (var item in invItems)
            {
                if (item == null || !item.IsValid)
                    continue;

                string name = item.FullName ?? item.Name ?? string.Empty;
                string meta = item.Metadata ?? string.Empty;
                bool isBarya = name.Contains("Barya", StringComparison.OrdinalIgnoreCase) ||
                               meta.Contains("SekhemaKey", StringComparison.OrdinalIgnoreCase);
                if (!isBarya)
                    continue;

                bool isQuestBalbala = name.Contains("Balbala", StringComparison.OrdinalIgnoreCase);
                int itemLv = item.ItemLevel;
                if (!isQuestBalbala && itemLv > playerLevel + 3)
                    continue;

                if (s.EnableSekhemasTrial)
                    return item;

                if (s.AutoRunCampaignSekhemasAscendancy && totalAscPts < 8 && playerLevel >= 22)
                {
                    if (totalAscPts == 0 && (isQuestBalbala || itemLv >= 22))
                        return item;
                    if (totalAscPts < 4 && !isQuestBalbala && itemLv >= 45)
                        return item;
                    if (totalAscPts < 6 && !isQuestBalbala && itemLv >= 60)
                        return item;
                    if (totalAscPts < 8 && !isQuestBalbala && itemLv >= 75)
                        return item;
                }
            }

            return null;
        }

        public void Stop() { }
        public void Tick() { }
        public Task<LogicResult> Logic(Logic logic) => Task.FromResult(LogicResult.Unprovided);
        public MessageResult Message(DreamPoeBot.Loki.Bot.Message message) => MessageResult.Unprocessed;

        public async Task<bool> Run()
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return false;

            var settings = ForbiddenRitesSettings.Instance;
            if (settings == null || (!settings.EnableSekhemasTrial && !settings.AutoRunCampaignSekhemasAscendancy))
                return false;

            // 0. Handle Ascendancy class selection UI if opened at Altar of Ascendancy
            if (LokiPoe.InGameState.AscendancyUi.IsOpened)
            {
                return await HandleAscendancyUiAsync();
            }

            var area = LokiPoe.CurrentWorldArea;
            if (area == null)
                return false;

            string areaId = area.Id ?? string.Empty;
            string areaName = area.Name ?? string.Empty;

            bool isSekhemasHub = string.Equals(areaId, "G2_13", StringComparison.OrdinalIgnoreCase);
            bool isInsideTrial = !isSekhemasHub &&
                                 (areaId.StartsWith("G2_13_", StringComparison.OrdinalIgnoreCase) ||
                                  areaId.Contains("Sekhema", StringComparison.OrdinalIgnoreCase) ||
                                  areaName.Contains("Trial of the Sekhemas", StringComparison.OrdinalIgnoreCase));

            // 0a. Travel from Town / Hideout / Waypoint to G2_13 when Sekhemas is needed
            if (!isSekhemasHub && !isInsideTrial)
            {
                if (!settings.EnableSekhemasTrial && !IsActivelySeekingSekhemas())
                    return false;

                if (DateTime.UtcNow >= _travelCooldownUntilUtc && FindQualifyingBaryaInInventory(settings) != null)
                {
                    bool nearWp = area.IsTown || area.IsHideoutArea || LokiPoe.InGameState.WorldUi.IsOpened ||
                                  LokiPoe.ObjectManager.Objects.Any(o => o != null && o.IsValid && o.IsTargetable && o.Distance <= 80f &&
                                                                         (o is Waypoint || (o.Name ?? string.Empty).Contains("Waypoint", StringComparison.OrdinalIgnoreCase)));
                    if (nearWp)
                        return await TravelToSekhemasHubAsync();
                }

                return false;
            }

            if (area.IsTown)
                return false;

            // 1. Handle Floor Map UI whenever it is open
            if (LokiPoe.InGameState.TrialOfSeckhemasMapUi.IsOpened)
            {
                return await HandleFloorMapUiAsync(settings);
            }

            // 2. Hub (G2_13): Relic Altar setup & Trial Portal entry
            if (isSekhemasHub)
            {
                return await HandleSekhemasHubAsync(settings);
            }

            // 3. Inside Active Trial Floor
            uint hash = LokiPoe.LocalData.AreaHash;
            if (_lastBalbalaAreaHash != hash)
            {
                _lastBalbalaAreaHash = hash;
                _balbalaVisitedThisFloor = false;
            }

            // 3a. Hazard / Trap / Zarokh Sands of Time evasion
            if (await HandleHazardsAndZarokhAsync())
                return true;

            // 3b. Balbala Boon Shop (if PurchaseUi is open or Balbala is nearby in inter-floor room)
            if (settings.SekhemasBuyBoonsFromBalbala && await HandleBalbalaMerchantAsync(settings))
                return true;

            // 3c. Reward Vault Caches & Altar of Ascendancy
            if (await HandleRewardVaultAndAscendancyAsync(settings))
                return true;

            // 3d. In-room Interactive Objectives (Fountains, Levers, Crystals, Trial Map / Stairs)
            if (await HandleRoomObjectivesAsync())
                return true;

            return false;
        }

        private static Task<bool> HandleAscendancyUiAsync()
            => SharedTaskHelpers.HandleAscendancyUiAsync(_interactSw, "SekhemasTrialTask");

        private static async Task<bool> TravelToSekhemasHubAsync()
        {
            if (LokiPoe.InGameState.WorldUi.IsOpened)
            {
                if (!_interactSw.IsRunning || _interactSw.ElapsedMilliseconds >= 800)
                {
                    _interactSw.Restart();
                    Log.Info("[SekhemasTrialTask] WorldUi open — warping to Trial of the Sekhemas (G2_13)...");
                    var res = LokiPoe.InGameState.WorldUi.TakeWaypoint("G2_13", false, 5, true);
                    if (!res.ToString().Equals("None", StringComparison.OrdinalIgnoreCase))
                    {
                        var goRes = LokiPoe.InGameState.WorldUi.GoToSekhemaTrial();
                        if (!goRes.ToString().Equals("None", StringComparison.OrdinalIgnoreCase))
                        {
                            Log.InfoFormat("[SekhemasTrialTask] G2_13 waypoint unavailable ({0}/{1}); cooling down 60s.", res, goRes);
                            _travelCooldownUntilUtc = DateTime.UtcNow.AddSeconds(60);
                        }
                    }
                    await Coroutine.Sleep(600);
                }
                return true;
            }

            var wp = LokiPoe.ObjectManager.Objects
                .Where(o => o != null && o.IsValid && o.IsTargetable &&
                            (o is Waypoint || (o.Name ?? string.Empty).Contains("Waypoint", StringComparison.OrdinalIgnoreCase)))
                .OrderBy(o => o.Distance)
                .FirstOrDefault();
            if (wp == null)
                return false;

            if (wp.Distance > 25f)
            {
                PlayerMoverManager.Current?.MoveTowards(wp.Position);
                await Coroutine.Sleep(100);
                return true;
            }

            if (!_interactSw.IsRunning || _interactSw.ElapsedMilliseconds >= 800)
            {
                _interactSw.Restart();
                await Coroutines.InteractWith(wp, false);
                await Coroutine.Sleep(450);
            }
            return true;
        }

        private static async Task<bool> HandleSekhemasHubAsync(ForbiddenRitesSettings settings)
        {
            uint hash = LokiPoe.LocalData.AreaHash;
            if (_lastAltarAreaHash != hash)
            {
                _lastAltarAreaHash = hash;
                _relicsLoadedThisRun = false;
            }

            // Enter active Trial Portal if already opened
            var trialPortal = LokiPoe.ObjectManager.Objects
                .OfType<DreamPoeBot.Loki.Game.Objects.AreaTransition>()
                .FirstOrDefault(p => p != null && p.IsValid && p.IsTargetable &&
                                     ((p.Name ?? string.Empty).Contains("Trial", StringComparison.OrdinalIgnoreCase) ||
                                      (p.Metadata ?? string.Empty).Contains("Sekhema", StringComparison.OrdinalIgnoreCase)));
            if (trialPortal != null)
            {
                if (trialPortal.Distance > 25f)
                {
                    PlayerMoverManager.Current?.MoveTowards(trialPortal.Position);
                    await Coroutine.Sleep(100);
                    return true;
                }
                Log.InfoFormat("[SekhemasTrialTask] Entering Trial Portal '{0}'...", trialPortal.Name);
                await Coroutines.InteractWith(trialPortal, false);
                await Coroutine.Sleep(600);
                return true;
            }

            // Handle Relic Altar UI
            if (LokiPoe.InGameState.RelicAltarUi.IsOpened)
            {
                if (LokiPoe.InGameState.RelicAltarUi.Key == null)
                {
                    var barya = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items?
                        .FirstOrDefault(i => i != null && i.IsValid &&
                                             ((i.Name ?? string.Empty).Contains("Barya", StringComparison.OrdinalIgnoreCase) ||
                                              (i.Metadata ?? string.Empty).Contains("SekhemaKey", StringComparison.OrdinalIgnoreCase)));
                    if (barya != null)
                    {
                        Log.InfoFormat("[SekhemasTrialTask] Inserting Trial Key '{0}' into Relic Altar.", barya.Name);
                        LokiPoe.InGameState.InventoryUi.InventoryControl_Main.FastMove(barya.LocalId);
                        await Coroutine.Sleep(250);
                        return true;
                    }
                }

                if (!_relicsLoadedThisRun && (settings.SekhemasUseVaseRelic || settings.SekhemasAutoInsertRelics))
                {
                    _relicsLoadedThisRun = true;
                    await TryLoadRelicsFromInventoryAsync(settings);
                }

                if (LokiPoe.InGameState.RelicAltarUi.CanConfirm)
                {
                    Log.Info("[SekhemasTrialTask] Confirming Relic Altar to open Trial.");
                    LokiPoe.InGameState.RelicAltarUi.Confirm();
                    await Coroutine.Sleep(500);
                    return true;
                }

                return false;
            }

            // Locate and interact with Relic Altar in G2_13
            var altar = LokiPoe.ObjectManager.Objects
                .FirstOrDefault(o => o != null && o.IsValid && o.IsTargetable &&
                                     ((o.Name ?? string.Empty).Contains("Relic Altar", StringComparison.OrdinalIgnoreCase) ||
                                      (o.Metadata ?? string.Empty).Contains("RelicAltar", StringComparison.OrdinalIgnoreCase)));
            if (altar != null)
            {
                if (altar.Distance > 25f)
                {
                    PlayerMoverManager.Current?.MoveTowards(altar.Position);
                    await Coroutine.Sleep(100);
                    return true;
                }
                if (!_interactSw.IsRunning || _interactSw.ElapsedMilliseconds >= 800)
                {
                    _interactSw.Restart();
                    Log.Info("[SekhemasTrialTask] Interacting with Relic Altar.");
                    await Coroutines.InteractWith(altar, false);
                    await Coroutine.Sleep(400);
                }
                return true;
            }

            return false;
        }

        private static async Task TryLoadRelicsFromInventoryAsync(ForbiddenRitesSettings settings)
        {
            var invItems = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items;
            if (invItems == null)
                return;

            var relics = invItems
                .Where(i => i != null && i.IsValid &&
                            ((i.Metadata ?? string.Empty).Contains("Relic", StringComparison.OrdinalIgnoreCase) ||
                             (i.Name ?? string.Empty).Contains("Relic", StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(i => settings.SekhemasUseVaseRelic && i.Rarity == Rarity.Unique &&
                                        ((i.Name ?? string.Empty).Contains("Desperate Alliance", StringComparison.OrdinalIgnoreCase) ||
                                         (i.Name ?? string.Empty).Contains("Vase", StringComparison.OrdinalIgnoreCase)))
                .ThenBy(i => IsWardRelicName(i.Name, i.Metadata) ? 1 : 0)
                .ThenByDescending(i => (i.Name ?? string.Empty).Contains("Honour", StringComparison.OrdinalIgnoreCase))
                .ToList();

            foreach (var relic in relics)
            {
                if (!LokiPoe.InGameState.RelicAltarUi.IsOpened)
                    break;
                LokiPoe.InGameState.InventoryUi.InventoryControl_Main.FastMove(relic.LocalId);
                await Coroutine.Sleep(150);
            }
        }

        private static async Task<bool> HandleFloorMapUiAsync(ForbiddenRitesSettings settings)
        {
            if (_mapSelectSw.IsRunning && _mapSelectSw.ElapsedMilliseconds < 750)
                return true;

            if (LokiPoe.InGameState.TrialOfSeckhemasMapUi.CanEnter)
            {
                Log.Info("[SekhemasTrialTask] Entering in-progress Trial room.");
                LokiPoe.InGameState.TrialOfSeckhemasMapUi.Enter();
                _mapSelectSw.Restart();
                await Coroutine.Sleep(400);
                return true;
            }

            int currentFloor = ParseFloorNumber(LokiPoe.InGameState.TrialOfSeckhemasMapUi.Title);
            if (currentFloor > settings.SekhemasMaxFloors && LokiPoe.InGameState.TrialOfSeckhemasMapUi.CanLeave)
            {
                Log.InfoFormat("[SekhemasTrialTask] Reached max floor cap ({0} > {1}); leaving Trial.", currentFloor, settings.SekhemasMaxFloors);
                LokiPoe.InGameState.TrialOfSeckhemasMapUi.Leave();
                _mapSelectSw.Restart();
                await Coroutine.Sleep(400);
                return true;
            }

            var selectable = LokiPoe.InGameState.TrialOfSeckhemasMapUi.Rooms?.Where(r => r != null && r.CanSelect).ToList();
            if (selectable == null || selectable.Count == 0)
                return false;

            bool hasWard = HasActivePlayerWard();
            int honourRestorePct = Math.Clamp(settings.SekhemasRestoreHonourThresholdPct, 10, 95);
            bool lowHonour = hasWard || (LokiPoe.Me?.EnergyShieldMax > 0 && LokiPoe.Me.EnergyShieldPercent <= honourRestorePct) ||
                             (LokiPoe.Me?.MaxHealth > 1 && LokiPoe.Me.HealthPercent <= honourRestorePct);
            var best = selectable
                .OrderByDescending(r => SekhemasRoomScorer.ScoreRoom(r, settings, lowHonour))
                .First();

            double bestScore = SekhemasRoomScorer.ScoreRoom(best, settings, lowHonour);
            Log.InfoFormat("[SekhemasTrialTask] Selecting room ({0},{1}) '{2}' (Score={3:F1}).",
                best.Column, best.Row, best.Name ?? "Unknown", bestScore);

            var res = LokiPoe.InGameState.TrialOfSeckhemasMapUi.SelectRoom(best.Column, best.Row);
            _mapSelectSw.Restart();
            await Coroutine.Sleep(350);

            if (LokiPoe.InGameState.TrialOfSeckhemasMapUi.IsOpened && LokiPoe.InGameState.TrialOfSeckhemasMapUi.CanEnter)
            {
                LokiPoe.InGameState.TrialOfSeckhemasMapUi.Enter();
                await Coroutine.Sleep(350);
            }
            else if (res == LokiPoe.InGameState.TrialOfSeckhemasMapUi.ActionResult.None &&
                     LokiPoe.InGameState.TrialOfSeckhemasMapUi.IsOpened)
            {
                LokiPoe.InGameState.TrialOfSeckhemasMapUi.Close();
                await Coroutine.Sleep(200);
            }

            return true;
        }

        private static int ParseFloorNumber(string title)
        {
            if (string.IsNullOrWhiteSpace(title))
                return 1;
            if (title.Contains("4") || title.Contains("IV", StringComparison.OrdinalIgnoreCase)) return 4;
            if (title.Contains("3") || title.Contains("III", StringComparison.OrdinalIgnoreCase)) return 3;
            if (title.Contains("2") || title.Contains("II", StringComparison.OrdinalIgnoreCase)) return 2;
            return 1;
        }

        private static async Task<bool> HandleHazardsAndZarokhAsync()
        {
            var myPos = LokiPoe.Me.Position;
            bool hasWard = HasActivePlayerWard();
            uint curHash = 0;
            try { curHash = LokiPoe.LocalData.AreaHash; } catch { }
            if (hasWard && curHash != 0 && _lastWardNoticeAreaHash != curHash)
            {
                _lastWardNoticeAreaHash = curHash;
                Log.Info("[SekhemasTrialTask] Active Ward detected — PoE2 1.0.0 Ward damage causes Honour loss; enforcing full hazard evasion.");
            }

            // 1. Zarokh "Collect the Sands of Time" hourglasses
            var hourglass = LokiPoe.ObjectManager.Objects
                .Where(o => o != null && o.IsValid &&
                            ((o.Name ?? string.Empty).Contains("Sands of Time", StringComparison.OrdinalIgnoreCase) ||
                             (o.Metadata ?? string.Empty).Contains("SandOrb", StringComparison.OrdinalIgnoreCase) ||
                             (o.Metadata ?? string.Empty).Contains("HourglassOrb", StringComparison.OrdinalIgnoreCase)))
                .OrderBy(o => o.Distance)
                .FirstOrDefault();
            if (hourglass != null && hourglass.Distance > 8f && hourglass.Distance < 120f)
            {
                PlayerMoverManager.Current?.MoveTowards(hourglass.Position);
                await Coroutine.Sleep(60);
                return true;
            }

            // 2. Sweeping Lasers / Fireball Projectiles / Spike Traps -> directional Dodge Roll
            if (!_dodgeSw.IsRunning || _dodgeSw.ElapsedMilliseconds >= 750)
            {
                var hazard = LokiPoe.ObjectManager.Objects
                    .FirstOrDefault(o => o != null && o.IsValid && o.Distance <= 18f &&
                                         (((o.Metadata ?? string.Empty).Contains("Trap", StringComparison.OrdinalIgnoreCase) &&
                                           ((o.Metadata ?? string.Empty).Contains("Laser", StringComparison.OrdinalIgnoreCase) ||
                                            (o.Metadata ?? string.Empty).Contains("Spike", StringComparison.OrdinalIgnoreCase) ||
                                            (o.Metadata ?? string.Empty).Contains("Fire", StringComparison.OrdinalIgnoreCase))) ||
                                          (o.Metadata ?? string.Empty).Contains("Volatile", StringComparison.OrdinalIgnoreCase)));
                if (ShouldEvadeTrapOrHazard(hasWard, hazard != null))
                {
                    _dodgeSw.Restart();
                    Log.InfoFormat("[SekhemasTrialTask] Dodging hazard '{0}' at dist {1:F1}.", hazard.Name ?? hazard.Metadata, hazard.Distance);
                    Vector2 myWorld = LokiPoe.Me.WorldPosition;
                    Vector2 hazWorld = hazard.WorldPosition;
                    float myZ = LokiPoe.Me.Components?.RenderComponent?.InteractCenterWorld.Z ?? 0f;
                    Vector3 awayWorld = new Vector3(
                        myWorld.X + (myWorld.X - hazWorld.X),
                        myWorld.Y + (myWorld.Y - hazWorld.Y),
                        myZ);
                    LokiPoe.ClientFunctions.WorldToScreen(awayWorld, out int rawSx, out int rawSy);
                    if (rawSx > 0 || rawSy > 0)
                    {
                        var (normX, normY) = global::ForbiddenRitesBot.Humanizer.NormalizeWorldToScreenForClient(rawSx, rawSy, coordinateIsViewportRelative: false);
                        MouseManager.SetMousePos("SekhemasDodge", new Vector2(normX, normY), false);
                        LokiPoe.Input.SimulateKeyEvent(Keys.Space, true, false, false);
                    }
                    await Coroutine.Sleep(120);
                    return true;
                }
            }

            return false;
        }

        private static async Task<bool> HandleBalbalaMerchantAsync(ForbiddenRitesSettings settings)
        {
            if (LokiPoe.InGameState.NPCBuyWindowUi.IsOpened)
            {
                int water = LokiPoe.InGameState.TrialOfSeckhemasMapUi.SacredWater ?? 0;
                var items = LokiPoe.InGameState.NPCBuyWindowUi.InventoryControl?.Inventory?.Items;
                if (items != null && water > 0)
                {
                    var restore = items.FirstOrDefault(i => i != null && i.IsValid &&
                                                            (i.Name ?? string.Empty).Contains("Restore", StringComparison.OrdinalIgnoreCase) &&
                                                            (i.Name ?? string.Empty).Contains("Honour", StringComparison.OrdinalIgnoreCase));
                    if (restore != null)
                    {
                        LokiPoe.InGameState.NPCBuyWindowUi.InventoryControl.FastMove(restore.LocalId);
                        await Coroutine.Sleep(250);
                    }
                    else if (settings.SekhemasBuyBoonsFromBalbala)
                    {
                        var boon = items.FirstOrDefault(i => i != null && i.IsValid &&
                            ((i.Name ?? string.Empty).Contains("Boon", StringComparison.OrdinalIgnoreCase) ||
                             (i.Name ?? string.Empty).Contains("Gain", StringComparison.OrdinalIgnoreCase) ||
                             (i.Name ?? string.Empty).Contains("Major", StringComparison.OrdinalIgnoreCase)));
                        if (boon != null)
                        {
                            Log.InfoFormat("[SekhemasTrialTask] Purchasing Boon '{0}' from Balbala (SacredWater={1}).", boon.Name, water);
                            LokiPoe.InGameState.NPCBuyWindowUi.InventoryControl.FastMove(boon.LocalId);
                            await Coroutine.Sleep(250);
                        }
                    }
                }
                _balbalaVisitedThisFloor = true;
                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.NPCBuyWindowUi.IsOpened, 250, 2, "SekhemasTrialTask.CloseBalbala");
                await Coroutine.Sleep(200);
                return true;
            }

            if (_balbalaVisitedThisFloor)
                return false;

            var balbala = LokiPoe.ObjectManager.Objects
                .OfType<Npc>()
                .FirstOrDefault(n => n != null && n.IsValid && n.IsTargetable &&
                                     (n.Name ?? string.Empty).Contains("Balbala", StringComparison.OrdinalIgnoreCase));
            if (balbala != null && balbala.Distance < 80f)
            {
                if (balbala.Distance > 25f)
                {
                    PlayerMoverManager.Current?.MoveTowards(balbala.Position);
                    await Coroutine.Sleep(100);
                    return true;
                }
                _balbalaVisitedThisFloor = true;
                await Coroutines.InteractWith(balbala, false);
                await Coroutine.Sleep(400);
                return true;
            }

            return false;
        }

        private static async Task<bool> HandleRewardVaultAndAscendancyAsync(ForbiddenRitesSettings settings)
        {
            var ascendancyAltar = LokiPoe.ObjectManager.Objects
                .FirstOrDefault(o => o != null && o.IsValid && o.IsTargetable &&
                                     (o.Name ?? string.Empty).Contains("Altar of Ascendancy", StringComparison.OrdinalIgnoreCase) &&
                                     !IsStateMachineActivated(o));
            if (ascendancyAltar != null && ascendancyAltar.Distance < 100f)
            {
                if (ascendancyAltar.Distance > 25f)
                {
                    PlayerMoverManager.Current?.MoveTowards(ascendancyAltar.Position);
                    await Coroutine.Sleep(100);
                    return true;
                }
                await Coroutines.InteractWith(ascendancyAltar, false);
                await Coroutine.Sleep(500);
                return true;
            }

            if (!settings.SekhemasOpenRewardCaches)
                return false;

            var cache = LokiPoe.ObjectManager.Objects
                .OfType<DreamPoeBot.Loki.Game.Objects.Chest>()
                .Where(c => c != null && c.IsValid && c.IsTargetable && !c.IsOpened &&
                            ((c.Name ?? string.Empty).Contains("Cache", StringComparison.OrdinalIgnoreCase) ||
                             (c.Name ?? string.Empty).Contains("Coffer", StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(c => (c.Name ?? string.Empty).Contains("Gold", StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(c => (c.Name ?? string.Empty).Contains("Silver", StringComparison.OrdinalIgnoreCase))
                .ThenBy(c => c.Distance)
                .FirstOrDefault();

            if (cache != null && cache.Distance < 100f)
            {
                if (cache.Distance > 25f)
                {
                    PlayerMoverManager.Current?.MoveTowards(cache.Position);
                    await Coroutine.Sleep(100);
                    return true;
                }
                await Coroutines.InteractWith(cache, false);
                await Coroutine.Sleep(350);
                return true;
            }

            return false;
        }

        private static async Task<bool> HandleRoomObjectivesAsync()
        {
            var obj = LokiPoe.ObjectManager.Objects
                .Where(o => o != null && o.IsValid && o.IsTargetable && o.Distance < 90f &&
                            !IsStateMachineActivated(o) &&
                            IsSekhemasObjectiveName(o.Name ?? string.Empty))
                .OrderBy(o => o.Distance)
                .FirstOrDefault();

            if (obj == null)
                return false;

            if (obj.Distance > 25f)
            {
                PlayerMoverManager.Current?.MoveTowards(obj.Position);
                await Coroutine.Sleep(100);
                return true;
            }

            if (!_interactSw.IsRunning || _interactSw.ElapsedMilliseconds >= 650)
            {
                _interactSw.Restart();
                await Coroutines.InteractWith(obj, false);
                await Coroutine.Sleep(300);
            }
            return true;
        }

        private static bool IsSekhemasObjectiveName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return false;
            return name.Contains("Fountain", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Lever", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Switch", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Death Crystal", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Trial Map", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsStateMachineActivated(NetworkObject obj)
        {
            var sm = obj?.Components?.StateMachineComponent;
            if (sm?.StageStates == null)
                return false;
            foreach (var st in sm.StageStates)
            {
                if (string.Equals(st.Name, "activated", StringComparison.OrdinalIgnoreCase) && st.Value >= 1)
                    return true;
            }
            return false;
        }
    }
}
