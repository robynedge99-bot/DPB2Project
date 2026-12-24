using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using DreamPoeBot.Common;
using DreamPoeBot.Loki.Bot;
using DreamPoeBot.Loki.Bot.Pathfinding;
using DreamPoeBot.Loki.Coroutine;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.Objects;
using log4net;

namespace ForbiddenRitesSuite.Bot
{
    /// <summary>
    /// Automatically visits Endgame League Hubs (Monastery of the Keepers, The Withered Willow,
    /// Caer Tarth, Ruins of Kingsmarch, Well of Souls) from Hideout when their corresponding
    /// "Reach / Travel to ..." endgame quests are active, talks to the hub NPC to unlock
    /// Genesis Tree / Decanter / League Atlas trees, and returns to Hideout.
    /// </summary>
    public class EndgameHubUnlockTask : ITask
    {
        private static readonly ILog Log = DreamPoeBot.Loki.Common.Logger.GetLoggerInstanceForType();

        private static readonly HashSet<LokiPoe.InGameState.WorldUi.EndGameRightWaypointType> _attemptedHubs =
            new HashSet<LokiPoe.InGameState.WorldUi.EndGameRightWaypointType>();
        private static readonly Dictionary<LokiPoe.InGameState.WorldUi.EndGameRightWaypointType, int> _noHideoutTooltipAtMapCount =
            new Dictionary<LokiPoe.InGameState.WorldUi.EndGameRightWaypointType, int>();

        private uint _lastHubHash;
        private readonly Stopwatch _hubStaySw = new Stopwatch();
        private readonly Stopwatch _npcInteractSw = new Stopwatch();
        private bool _interactedHubNpc;
        private int _hideoutReturnAttempts;

        public string Name => "EndgameHubUnlockTask";
        public string Description => "Visits unlocked Endgame League Hubs from Hideout to advance Reach/Travel quests and unlock league systems.";
        public string Author => "ForbiddenRitesSuite";
        public string Version => "1.0.0";

        public void Start()
        {
            _attemptedHubs.Clear();
            _lastHubHash = 0;
            _hubStaySw.Reset();
            _npcInteractSw.Reset();
            _interactedHubNpc = false;
            _hideoutReturnAttempts = 0;
        }

        public void Stop() { }
        public void Tick() { }
        public MessageResult Message(DreamPoeBot.Loki.Bot.Message message) => MessageResult.Unprocessed;
        public Task<LogicResult> Logic(Logic logic) => Task.FromResult(LogicResult.Unprovided);

        public async Task<bool> Run()
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return false;

            var area = LokiPoe.CurrentWorldArea;
            if (area == null)
                return false;

            // 1. If we are currently inside one of the Endgame League Hubs (or Origin Tower / Reliquary Vault), greet NPC & return to Hideout.
            // Note: League hubs like 'Monastery of the Keepers' (ChayulaLeague) have IsMap=True, so check IsTargetEndgameHubArea before area.IsMap.
            if (IsTargetEndgameHubArea(area.Name, area.Id))
            {
                return await HandleInsideEndgameHubAsync(area.Name, area.Id);
            }

            if (area.IsMap)
                return false;

            // 2. Only initiate hub visits from Hideout (IsHideoutArea / IsMyHideoutArea) or Town when no modal UI is blocking.
            if (!area.IsHideoutArea && !area.IsMyHideoutArea && !area.IsTown)
                return false;

            if (!AtlasProgressionService.IsEndgameUnlocked())
                return false;

            if (!TryGetNextPendingHub(out var targetHub, out string questName))
                return false;

            if (LokiPoe.InGameState.StashUi.IsOpened ||
                LokiPoe.InGameState.NpcDialogUi.IsOpened ||
                LokiPoe.InGameState.AtlasSkillsUi.IsOpened)
            {
                return false;
            }

            if (LokiPoe.InGameState.AtlasUi.IsOpened)
            {
                var res = LokiPoe.InGameState.AtlasUi.TakeWaypoint(targetHub, false);
                Log.InfoFormat("[EndgameHubUnlockTask] AtlasUi.TakeWaypoint({0}) for quest '{1}' -> {2}.",
                    targetHub, questName, res);
                await Coroutine.Sleep(900);
                if (res == LokiPoe.InGameState.TakeWaypointResult.None ||
                    res == LokiPoe.InGameState.TakeWaypointResult.Pending)
                {
                    if (res == LokiPoe.InGameState.TakeWaypointResult.None)
                        _attemptedHubs.Add(targetHub);
                    return true;
                }
                _noHideoutTooltipAtMapCount[targetHub] = AtlasProgressionService.CompletedMapsSessionCount;
                // Keep AtlasUi open so MapDeviceTask can immediately launch a map without bouncing Escape -> Interact.
                return false;
            }

            if (targetHub == LokiPoe.InGameState.WorldUi.EndGameRightWaypointType.WellOfSoul)
            {
                if (!LokiPoe.InGameState.WorldUi.IsOpened)
                {
                    LokiPoe.Input.SimulateKeyEvent(Keys.U, true, false, false);
                    await Coroutine.Sleep(450);
                }
                if (LokiPoe.InGameState.WorldUi.IsOpened)
                {
                    var res = LokiPoe.InGameState.WorldUi.GoToWellOfSoul();
                    Log.InfoFormat("[EndgameHubUnlockTask] WorldUi.GoToWellOfSoul() for quest '{0}' -> {1}.", questName, res);
                    await Coroutine.Sleep(900);
                    if (res == LokiPoe.InGameState.TakeWaypointResult.None ||
                        res == LokiPoe.InGameState.TakeWaypointResult.Pending)
                    {
                        if (res == LokiPoe.InGameState.TakeWaypointResult.None)
                            _attemptedHubs.Add(targetHub);
                        return true;
                    }
                    _noHideoutTooltipAtMapCount[targetHub] = AtlasProgressionService.CompletedMapsSessionCount;
                    if (LokiPoe.InGameState.WorldUi.IsOpened)
                        await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.WorldUi.IsOpened, 250, 2, "EndgameHubUnlockTask.WorldClose");
                    return false;
                }
            }

            var mapDevice = LokiPoe.ObjectManager.Objects
                .Where(o => o != null && o.IsValid && o.IsTargetable &&
                            (((o.Metadata ?? string.Empty).Contains("MapDevice", StringComparison.OrdinalIgnoreCase)) ||
                             ((o.Name ?? string.Empty).Contains("Map Device", StringComparison.OrdinalIgnoreCase))))
                .OrderBy(o => o.Distance)
                .FirstOrDefault();

            if (mapDevice == null)
            {
                return false;
            }

            if (mapDevice.Distance > 20f)
            {
                Vector2i dest = ExilePather.IsWalkable(mapDevice.Position)
                    ? mapDevice.Position
                    : ExilePather.FastWalkablePositionFor(mapDevice.Position, 20, true);
                if (dest == Vector2i.Zero) dest = mapDevice.Position;
                PlayerMoverManager.Current?.MoveTowards(dest);
                await Coroutine.Sleep(120);
                return true;
            }

            Log.InfoFormat("[EndgameHubUnlockTask] Opening Map Device to travel to hub '{0}' for quest '{1}'...", targetHub, questName);
            await Coroutines.InteractWith(mapDevice, false);
            await Coroutine.Sleep(450);
            return LokiPoe.InGameState.AtlasUi.IsOpened;
        }

        private async Task<bool> HandleInsideEndgameHubAsync(string areaName, string areaId)
        {
            uint curHash = LokiPoe.LocalData.AreaHash;
            if (curHash != _lastHubHash)
            {
                _lastHubHash = curHash;
                _hubStaySw.Restart();
                _npcInteractSw.Reset();
                _interactedHubNpc = false;
                _hideoutReturnAttempts = 0;
                ForbiddenRitesBot.EnsureExilePatherLoadedForCurrentArea();
                Log.InfoFormat("[EndgameHubUnlockTask] Arrived in Endgame Hub '{0}' — checking for quest NPCs.", areaName);
            }

            if (LokiPoe.InGameState.NpcDialogUi.IsOpened ||
                LokiPoe.InGameState.RewardUi.IsOpened ||
                LokiPoe.InGameState.TheGenesisTreeUi.IsOpened ||
                LokiPoe.InGameState.VaalTempleConsoleUi.IsOpened)
            {
                return false; // Let NpcDialogTask / VaalTempleTask / LootAndInteractTask handle open interactions
            }

            bool isOriginTower = string.Equals(areaId, "MapUberBoss_Divinity", StringComparison.OrdinalIgnoreCase) ||
                                 (!string.IsNullOrEmpty(areaName) && areaName.Contains("Origin Tower", StringComparison.OrdinalIgnoreCase));
            bool isReliquaryVault = string.Equals(areaId, "MapVoidReliquary", StringComparison.OrdinalIgnoreCase) ||
                                    (!string.IsNullOrEmpty(areaName) && areaName.Contains("Reliquary Vault", StringComparison.OrdinalIgnoreCase));

            if (isOriginTower &&
                LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                    .Any(m => m != null && m.IsValid && !m.IsDead && m.IsHostile && m.IsTargetable))
            {
                return false; // Yield to CombatTask while Arbiter of Divinity or hostiles are alive
            }

            if (isReliquaryVault &&
                LokiPoe.ObjectManager.GetObjectsByType<Chest>()
                    .Any(c => c != null && c.IsValid && !c.IsOpened && c.IsTargetable))
            {
                return false; // Yield to LootAndInteractTask to open the Reliquary chest
            }

            if (LootAndInteractTask.HasNearbyLootableWorldItem(90f))
            {
                return false; // Yield to LootAndInteractTask before returning to Hideout
            }

            var questNpc = LokiPoe.ObjectManager.GetObjectsByType<Npc>()
                .Where(n => n != null && n.IsValid && n.IsTargetable && n.Distance <= 180f &&
                            (n.HasNpcFloatingIcon ||
                             (!_interactedHubNpc && IsKnownHubQuestNpc(n.Name))))
                .OrderBy(n => n.HasNpcFloatingIcon ? 0 : 1)
                .ThenBy(n => n.Distance)
                .FirstOrDefault();

            if (questNpc != null && _hubStaySw.ElapsedMilliseconds < 12000)
            {
                Vector2i dest = ExilePather.IsWalkable(questNpc.Position)
                    ? questNpc.Position
                    : ExilePather.FastWalkablePositionFor(questNpc.Position, 16, true);
                if (dest == Vector2i.Zero || !ExilePather.PathExistsBetween(LokiPoe.Me.Position, dest))
                {
                    Log.InfoFormat("[EndgameHubUnlockTask] Hub NPC '{0}' in '{1}' is behind a closed door/unreachable; proceeding to Hideout.", questNpc.Name, areaName);
                    _interactedHubNpc = true;
                }
                else if (questNpc.Distance > 18f)
                {
                    if (_npcInteractSw.IsRunning && _npcInteractSw.ElapsedMilliseconds >= 4000)
                    {
                        Log.InfoFormat("[EndgameHubUnlockTask] Could not reach hub NPC '{0}' in '{1}' within 4s; proceeding to Hideout.", questNpc.Name, areaName);
                        _interactedHubNpc = true;
                    }
                    else
                    {
                        if (!_npcInteractSw.IsRunning) _npcInteractSw.Restart();
                        PlayerMoverManager.Current?.MoveTowards(dest);
                        await Coroutine.Sleep(120);
                        return true;
                    }
                }
                else if (!_npcInteractSw.IsRunning || _npcInteractSw.ElapsedMilliseconds >= 1500)
                {
                    _npcInteractSw.Restart();
                    _interactedHubNpc = true;
                    Log.InfoFormat("[EndgameHubUnlockTask] Talking to hub NPC '{0}' in '{1}'...", questNpc.Name, areaName);
                    await Coroutines.InteractWith(questNpc, false);
                    await Coroutine.Sleep(450);
                    return true;
                }
                if (!_interactedHubNpc)
                    return false;
            }

            if (_hubStaySw.ElapsedMilliseconds < 2500)
            {
                await Coroutine.Sleep(250);
                return true;
            }

            if (_hideoutReturnAttempts >= 3)
                return false;

            if (!LokiPoe.InGameState.WorldUi.IsOpened)
            {
                LokiPoe.Input.SimulateKeyEvent(Keys.U, true, false, false);
                await Coroutine.Sleep(450);
            }

            if (LokiPoe.InGameState.WorldUi.IsOpened)
            {
                _hideoutReturnAttempts++;
                var goHideout = LokiPoe.InGameState.WorldUi.GoToHideout(false);
                Log.InfoFormat("[EndgameHubUnlockTask] Hub '{0}' complete; returning to Hideout -> {1}.", areaName, goHideout);
                await Coroutine.Sleep(900);
                if (goHideout == LokiPoe.InGameState.TakeWaypointResult.None ||
                    goHideout == LokiPoe.InGameState.TakeWaypointResult.Pending)
                    return true;

                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.WorldUi.IsOpened, 250, 2, "EndgameHubUnlockTask.HideoutFallbackClose");
                Log.InfoFormat("[EndgameHubUnlockTask] WorldUi.GoToHideout returned {0}; sending '/hideout' chat fallback.", goHideout);
                LokiPoe.InGameState.ChatPanel.Chat("/hideout", true, true);
                await Coroutine.Sleep(1200);
                return true;
            }

            // WorldUi failed to open (e.g., rebound U key or hub restriction) — try '/hideout' chat fallback directly.
            _hideoutReturnAttempts++;
            Log.InfoFormat("[EndgameHubUnlockTask] WorldUi did not open in '{0}'; sending '/hideout' chat fallback (attempt {1}/3).", areaName, _hideoutReturnAttempts);
            LokiPoe.InGameState.ChatPanel.Chat("/hideout", true, true);
            await Coroutine.Sleep(1200);
            return true;
        }

        private static bool IsKnownHubQuestNpc(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name.Contains("Ailith", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Madox", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Aoife", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Makoru", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Alva", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Lurking Creature", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Doryani", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsTargetEndgameHubArea(string areaName)
            => IsTargetEndgameHubArea(areaName, null);

        public static bool IsTargetEndgameHubArea(string areaName, string areaId)
        {
            if (!string.IsNullOrEmpty(areaId) &&
                (string.Equals(areaId, "MapUberBoss_Divinity", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(areaId, "MapVoidReliquary", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            if (string.IsNullOrEmpty(areaName)) return false;
            return areaName.Contains("Well of Souls", StringComparison.OrdinalIgnoreCase) ||
                   areaName.Contains("Monastery of the Keepers", StringComparison.OrdinalIgnoreCase) ||
                   areaName.Contains("Withered Willow", StringComparison.OrdinalIgnoreCase) ||
                   areaName.Contains("Withered Hollow", StringComparison.OrdinalIgnoreCase) ||
                   areaName.Contains("Caer Tarth", StringComparison.OrdinalIgnoreCase) ||
                   areaName.Contains("Ruins of Kingsmarch", StringComparison.OrdinalIgnoreCase) ||
                   areaName.Contains("Vaal Ruins", StringComparison.OrdinalIgnoreCase) ||
                   areaName.Contains("Origin Tower", StringComparison.OrdinalIgnoreCase) ||
                   areaName.Contains("Reliquary Vault", StringComparison.OrdinalIgnoreCase);
        }

        private static readonly (string[] QuestIds, string[] TextMatches, LokiPoe.InGameState.WorldUi.EndGameRightWaypointType Hub)[] HubQuestChecks =
        {
            (new[] { "EndgameLeagueBreach" }, new[] { "Monastery of the Keepers" }, LokiPoe.InGameState.WorldUi.EndGameRightWaypointType.MonasteryOfKeepers),
            (new[] { "EndgameLeagueDelirium" }, new[] { "Withered Willow", "Withered Hollow" }, LokiPoe.InGameState.WorldUi.EndGameRightWaypointType.TheWitheredWillow),
            (new[] { "EndgameLeagueRitual" }, new[] { "Caer Tarth" }, LokiPoe.InGameState.WorldUi.EndGameRightWaypointType.CaerTarth),
            (new[] { "EndgameLeagueExpedition" }, new[] { "Ruins of Kingsmarch" }, LokiPoe.InGameState.WorldUi.EndGameRightWaypointType.RuinsofKingsmarch),
            (new[] { "EndgameLeagueAbyss" }, new[] { "Well of Souls" }, LokiPoe.InGameState.WorldUi.EndGameRightWaypointType.WellOfSoul),
            (new[] { "IncursionQuest2", "EndgameLeagueTemple", "EndgameLeagueIncursion" }, new[] { "Vaal Ruins", "Vaal Temple", "Incursion" }, LokiPoe.InGameState.WorldUi.EndGameRightWaypointType.VaalRuins),
            (new[] { "EndgameQuestInvestigateTower", "EndgameQuestOriginTower", "EndgameClassQuestDoryani", "EndgameLeagueDivinity" }, new[] { "Origin Tower", "Arbiter of Divinity" }, LokiPoe.InGameState.WorldUi.EndGameRightWaypointType.TheOriginTower),
        };

        public static bool TryMatchPendingHubQuest(
            string questId,
            string questStateText,
            out LokiPoe.InGameState.WorldUi.EndGameRightWaypointType hubType)
        {
            hubType = default;
            if (string.IsNullOrWhiteSpace(questId) ||
                string.IsNullOrWhiteSpace(questStateText) ||
                questStateText.Contains("Quest Complete", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            foreach (var c in HubQuestChecks)
            {
                if (!c.QuestIds.Any(id => string.Equals(id, questId, StringComparison.OrdinalIgnoreCase)))
                    continue;

                if (c.TextMatches.Any(tm => questStateText.Contains(tm, StringComparison.OrdinalIgnoreCase)))
                {
                    hubType = c.Hub;
                    return true;
                }
            }

            return false;
        }

        private static bool TryGetNextPendingHub(
            out LokiPoe.InGameState.WorldUi.EndGameRightWaypointType hubType,
            out string questName)
        {
            hubType = default;
            questName = string.Empty;

            try
            {
                var qs = LokiPoe.InGameState.GetCurrentQuestStates();
                if (qs == null || qs.Count == 0)
                    return false;

                foreach (var c in HubQuestChecks)
                {
                    if (_attemptedHubs.Contains(c.Hub))
                        continue;
                    if (_noHideoutTooltipAtMapCount.TryGetValue(c.Hub, out int cachedAtMap) &&
                        (AtlasProgressionService.CompletedMapsSessionCount - cachedAtMap) < 5)
                    {
                        continue;
                    }

                    foreach (string qid in c.QuestIds)
                    {
                        if (!qs.TryGetValue(qid, out var entry) || entry.Value == null)
                            continue;

                        string stText = entry.Value.QuestStateText ?? string.Empty;
                        if (TryMatchPendingHubQuest(qid, stText, out hubType))
                        {
                            questName = entry.Key?.Name ?? qid;
                            return true;
                        }
                    }
                }
            }
            catch { }

            return false;
        }
    }
}
