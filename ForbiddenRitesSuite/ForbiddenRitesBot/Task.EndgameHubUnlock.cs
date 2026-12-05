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
            if (area == null || area.IsMap)
                return false;

            // 1. If we are currently inside one of the 5 Endgame League Hubs, greet NPC & return to Hideout.
            if (IsTargetEndgameHubArea(area.Name))
            {
                return await HandleInsideEndgameHubAsync(area.Name);
            }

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
                _attemptedHubs.Add(targetHub);
                var res = LokiPoe.InGameState.AtlasUi.TakeWaypoint(targetHub, false);
                Log.InfoFormat("[EndgameHubUnlockTask] AtlasUi.TakeWaypoint({0}) for quest '{1}' -> {2}.",
                    targetHub, questName, res);
                await Coroutine.Sleep(900);
                if (res != LokiPoe.InGameState.TakeWaypointResult.None)
                {
                    await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.AtlasUi.IsOpened, 250, 2, "EndgameHubUnlockTask.AtlasClose");
                    return false;
                }
                return true;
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
                    _attemptedHubs.Add(targetHub);
                    var res = LokiPoe.InGameState.WorldUi.GoToWellOfSoul();
                    Log.InfoFormat("[EndgameHubUnlockTask] WorldUi.GoToWellOfSoul() for quest '{0}' -> {1}.", questName, res);
                    await Coroutine.Sleep(900);
                    if (res != LokiPoe.InGameState.TakeWaypointResult.None && LokiPoe.InGameState.WorldUi.IsOpened)
                    {
                        await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.WorldUi.IsOpened, 250, 2, "EndgameHubUnlockTask.WorldClose");
                        return false;
                    }
                    return true;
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
                _attemptedHubs.Add(targetHub);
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
            if (!LokiPoe.InGameState.AtlasUi.IsOpened)
                _attemptedHubs.Add(targetHub);
            return true;
        }

        private async Task<bool> HandleInsideEndgameHubAsync(string areaName)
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
                LokiPoe.InGameState.TheGenesisTreeUi.IsOpened)
            {
                return false; // Let NpcDialogTask / LootAndInteractTask handle open NPC/UI interactions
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
                if (questNpc.Distance > 18f)
                {
                    Vector2i dest = ExilePather.IsWalkable(questNpc.Position)
                        ? questNpc.Position
                        : ExilePather.FastWalkablePositionFor(questNpc.Position, 16, true);
                    if (dest == Vector2i.Zero) dest = questNpc.Position;
                    PlayerMoverManager.Current?.MoveTowards(dest);
                    await Coroutine.Sleep(120);
                    return true;
                }

                if (!_npcInteractSw.IsRunning || _npcInteractSw.ElapsedMilliseconds >= 1500)
                {
                    _npcInteractSw.Restart();
                    _interactedHubNpc = true;
                    Log.InfoFormat("[EndgameHubUnlockTask] Talking to hub NPC '{0}' in '{1}'...", questNpc.Name, areaName);
                    await Coroutines.InteractWith(questNpc, false);
                    await Coroutine.Sleep(450);
                    return true;
                }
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
                return true;
            }

            _hideoutReturnAttempts++;
            return false;
        }

        private static bool IsKnownHubQuestNpc(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name.Contains("Ailith", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Madox", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Aoife", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Makoru", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Lurking Creature", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Doryani", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsTargetEndgameHubArea(string areaName)
        {
            if (string.IsNullOrEmpty(areaName)) return false;
            return areaName.Contains("Well of Souls", StringComparison.OrdinalIgnoreCase) ||
                   areaName.Contains("Monastery of the Keepers", StringComparison.OrdinalIgnoreCase) ||
                   areaName.Contains("Withered Willow", StringComparison.OrdinalIgnoreCase) ||
                   areaName.Contains("Caer Tarth", StringComparison.OrdinalIgnoreCase) ||
                   areaName.Contains("Ruins of Kingsmarch", StringComparison.OrdinalIgnoreCase);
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

                var checks = new (string QuestId, string TextMatch, LokiPoe.InGameState.WorldUi.EndGameRightWaypointType Hub)[]
                {
                    ("EndgameLeagueBreach", "Monastery of the Keepers", LokiPoe.InGameState.WorldUi.EndGameRightWaypointType.MonasteryOfKeepers),
                    ("EndgameLeagueDelirium", "Withered Willow", LokiPoe.InGameState.WorldUi.EndGameRightWaypointType.TheWitheredWillow),
                    ("EndgameLeagueRitual", "Caer Tarth", LokiPoe.InGameState.WorldUi.EndGameRightWaypointType.CaerTarth),
                    ("EndgameLeagueExpedition", "Ruins of Kingsmarch", LokiPoe.InGameState.WorldUi.EndGameRightWaypointType.RuinsofKingsmarch),
                    ("EndgameLeagueAbyss", "Well of Souls", LokiPoe.InGameState.WorldUi.EndGameRightWaypointType.WellOfSoul),
                };

                foreach (var c in checks)
                {
                    if (_attemptedHubs.Contains(c.Hub))
                        continue;

                    if (!qs.TryGetValue(c.QuestId, out var entry) || entry.Value == null)
                        continue;

                    string stText = entry.Value.QuestStateText ?? string.Empty;
                    if (stText.Contains(c.TextMatch, StringComparison.OrdinalIgnoreCase) &&
                        !stText.Contains("Quest Complete", StringComparison.OrdinalIgnoreCase))
                    {
                        hubType = c.Hub;
                        questName = entry.Key?.Name ?? c.QuestId;
                        return true;
                    }
                }
            }
            catch { }

            return false;
        }
    }
}
