using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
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
    /// Automates PoE2 Fate of the Vaal / Atziri's Temple encounters:
    /// interacts with Vaal Temple Console inside IncursionHub (Vaal Ruins),
    /// places high-value room cards & medallions toward Architect/Atziri without closed-loop destabilization,
    /// and launches/enters the Temple when ready.
    /// </summary>
    public class VaalTempleTask : ITask
    {
        private static readonly ILog Log = DreamPoeBot.Loki.Common.Logger.GetLoggerInstanceForType();
        private static readonly Stopwatch _cooldownSw = new Stopwatch();
        private static uint _visitedHubHash;
        private static uint _lastIncursionHubHash;
        private static Vector2i _hubEntryOrigin = Vector2i.Zero;
        private static bool _sawIncursionTempleThisSession;
        private static int _hubAttempts;
        private static int _runTempleAttempts;
        private static int _templePortalAttempts;
        private static readonly HashSet<uint> _enteredTempleForHubHash = new HashSet<uint>();
        private static readonly Stopwatch _exitLogSw = new Stopwatch();

        public static bool IsInIncursionArea(DreamPoeBot.Loki.Game.GameData.DatWorldAreaWrapper area)
        {
            if (area == null || area.IsTown || area.IsHideoutArea)
                return false;
            string id = area.Id ?? string.Empty;
            string name = area.Name ?? string.Empty;
            return string.Equals(id, "IncursionHub", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(id, "IncursionHubEndgame", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(id, "IncursionTemple", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(name, "Vaal Ruins", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(name, "Atziri's Temple", StringComparison.OrdinalIgnoreCase);
        }

        public string Name => "VaalTempleTask";
        public string Description => "Builds Vaal Temple layouts via VaalTempleConsoleUi and runs Atziri's Temple when ready.";
        public string Author => "ForbiddenRitesSuite";
        public string Version => "1.0.0";

        public void Start()
        {
            _cooldownSw.Reset();
            _visitedHubHash = 0;
            _lastIncursionHubHash = 0;
            _hubEntryOrigin = Vector2i.Zero;
            _sawIncursionTempleThisSession = false;
            _hubAttempts = 0;
            _runTempleAttempts = 0;
            _templePortalAttempts = 0;
            _exitLogSw.Reset();
        }

        public void Stop() { }
        public void Tick() { }

        public async Task<bool> Run()
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return false;

            var area = LokiPoe.CurrentWorldArea;
            if (area == null || area.IsTown)
                return false;

            bool isIncursionTemple = string.Equals(area.Id, "IncursionTemple", StringComparison.OrdinalIgnoreCase) ||
                                     string.Equals(area.Name, "Atziri's Temple", StringComparison.OrdinalIgnoreCase);
            if (isIncursionTemple)
            {
                _sawIncursionTempleThisSession = true;
                if (_lastIncursionHubHash != 0 && _enteredTempleForHubHash.Add(_lastIncursionHubHash))
                {
                    MapSessionStateStore.RecordVaalHubVisited(_lastIncursionHubHash);
                }
                return false;
            }

            bool isIncursionHub = string.Equals(area.Id, "IncursionHub", StringComparison.OrdinalIgnoreCase) ||
                                  string.Equals(area.Id, "IncursionHubEndgame", StringComparison.OrdinalIgnoreCase) ||
                                  string.Equals(area.Name, "Vaal Ruins", StringComparison.OrdinalIgnoreCase);

            if (!isIncursionHub)
                return false;

            uint hash = LokiPoe.LocalData.AreaHash;
            if (_visitedHubHash != hash)
            {
                _visitedHubHash = hash;
                _lastIncursionHubHash = hash;
                _hubAttempts = 0;
                _runTempleAttempts = 0;
                _templePortalAttempts = 0;
                if (_sawIncursionTempleThisSession)
                {
                    _enteredTempleForHubHash.Add(hash);
                    MapSessionStateStore.RecordVaalHubVisited(hash);
                    _sawIncursionTempleThisSession = false;
                }
                else if (!_enteredTempleForHubHash.Contains(hash) &&
                         !(MapSessionStateStore.TryGet(hash, out var persistedHub) && persistedHub.VisitedVaalHub))
                {
                    _hubEntryOrigin = LokiPoe.MyPosition;
                }
            }
            else if (_sawIncursionTempleThisSession)
            {
                _enteredTempleForHubHash.Add(hash);
                MapSessionStateStore.RecordVaalHubVisited(hash);
                _sawIncursionTempleThisSession = false;
            }

            bool alreadyEnteredTempleForHub = _enteredTempleForHubHash.Contains(hash) ||
                                              (MapSessionStateStore.TryGet(hash, out var hubState) && hubState.VisitedVaalHub);

            // 1. Always check for an active Temple run portal FIRST (even if _hubAttempts >= 3),
            //    unless we already entered Atziri's Temple from this hub instance.
            // Note: 'Atziri's Temple' (Metadata/.../Incursion/Objects/HubTransition) is a plain NetworkObject, not an AreaTransition.
            var templeRunPortal = !alreadyEnteredTempleForHub ? FindTempleRunPortal() : null;
            if (templeRunPortal != null && _templePortalAttempts < 5)
            {
                if (templeRunPortal.Distance > 25f)
                {
                    Vector2i portalWalk = ExilePather.IsWalkable(templeRunPortal.Position)
                        ? templeRunPortal.Position
                        : ExilePather.FastWalkablePositionFor(templeRunPortal.Position, 25, true);
                    if (portalWalk == Vector2i.Zero)
                        portalWalk = templeRunPortal.Position;
                    PlayerMoverManager.Current?.MoveTowards(portalWalk);
                    await Coroutine.Sleep(100);
                    return true;
                }
                _templePortalAttempts++;
                Log.InfoFormat("[VaalTempleTask] Entering active Vaal Temple portal '{0}' (Id={1}, Type={2}, attempt {3}/5)...",
                    templeRunPortal.Name, templeRunPortal.Id, templeRunPortal.GetType().Name, _templePortalAttempts);
                await Coroutines.FinishCurrentAction(true);
                await Coroutines.InteractWith(templeRunPortal, false);
                for (int w = 0; w < 8; w++)
                {
                    await Coroutine.Sleep(250);
                    if (!LokiPoe.IsInGame || LokiPoe.StateManager.IsAreaLoadingStateActive || LokiPoe.LocalData.AreaHash != hash)
                    {
                        _enteredTempleForHubHash.Add(hash);
                        MapSessionStateStore.RecordVaalHubVisited(hash);
                        break;
                    }
                }
                return true;
            }

            bool shouldExitHub = (_hubAttempts >= 3 ||
                                  alreadyEnteredTempleForHub ||
                                  _templePortalAttempts >= 5) &&
                                 !LokiPoe.InGameState.VaalTempleConsoleUi.IsOpened;
            if (shouldExitHub)
            {
                // Finished configuring/checking console; exit IncursionHub via return portal if present
                var returnPortal = FindReturnPortal();
                if (returnPortal != null)
                {
                    if (returnPortal.Distance > 25f)
                    {
                        Vector2i retWalk = ExilePather.IsWalkable(returnPortal.Position)
                            ? returnPortal.Position
                            : ExilePather.FastWalkablePositionFor(returnPortal.Position, 25, true);
                        if (retWalk == Vector2i.Zero)
                            retWalk = returnPortal.Position;
                        PlayerMoverManager.Current?.MoveTowards(retWalk);
                        await Coroutine.Sleep(100);
                        return true;
                    }
                    Log.InfoFormat("[VaalTempleTask] Leaving Vaal Ruins via '{0}'...", returnPortal.Name);
                    await Coroutines.FinishCurrentAction(true);
                    await Coroutines.InteractWith(returnPortal, false);
                    await Coroutine.Sleep(500);
                    return true;
                }
                // Return portal in Vaal Ruins may be out of ObjectManager bubble from Temple Console (~{561, 264});
                // walk back toward _hubEntryOrigin if captured, else west toward {302, 264}.
                Vector2i myPos = LokiPoe.MyPosition;
                Vector2i rawExitTarget = (_hubEntryOrigin != Vector2i.Zero && _hubEntryOrigin.Distance(myPos) > 25f)
                    ? _hubEntryOrigin
                    : new Vector2i(Math.Max(50, Math.Min(302, myPos.X - 200)), 264);
                Vector2i exitSearchDest = ExilePather.IsWalkable(rawExitTarget)
                    ? rawExitTarget
                    : ExilePather.FastWalkablePositionFor(rawExitTarget, 40, true);
                if (exitSearchDest != Vector2i.Zero && exitSearchDest.Distance(myPos) > 15f && PlayerMoverManager.Current != null)
                {
                    if (!_exitLogSw.IsRunning || _exitLogSw.ElapsedMilliseconds >= 3000)
                    {
                        _exitLogSw.Restart();
                        Log.InfoFormat("[VaalTempleTask] Seeking out-of-bubble Vaal Ruins return portal toward {0} (dist={1:F0})...",
                            exitSearchDest, exitSearchDest.Distance(myPos));
                    }
                    PlayerMoverManager.Current.MoveTowards(exitSearchDest);
                    await Coroutine.Sleep(150);
                    return true;
                }
                return false;
            }

            // 2. Open VaalTempleConsoleUi if not yet opened
            if (!LokiPoe.InGameState.VaalTempleConsoleUi.IsOpened)
            {
                if (_cooldownSw.IsRunning && _cooldownSw.ElapsedMilliseconds < 1500)
                    return false;

                var console = LokiPoe.ObjectManager.Objects
                    .FirstOrDefault(o => o != null && o.IsValid && o.IsTargetable &&
                                         ((o.Name ?? string.Empty).Contains("Temple Console", StringComparison.OrdinalIgnoreCase) ||
                                          (o.Metadata ?? string.Empty).Contains("TempleConsole", StringComparison.OrdinalIgnoreCase) ||
                                          (o.Metadata ?? string.Empty).Contains("IncursionConsole", StringComparison.OrdinalIgnoreCase) ||
                                          (o.Metadata ?? string.Empty).Contains("HubInteractible", StringComparison.OrdinalIgnoreCase)));
                if (console == null)
                {
                    var summonObj = LokiPoe.ObjectManager.Objects
                        .FirstOrDefault(o => o != null && o.IsValid && o.IsTargetable &&
                                             ((o.Metadata ?? string.Empty).Contains("SummonAllyHub", StringComparison.OrdinalIgnoreCase) ||
                                              (o.Name ?? string.Empty).Contains("Summon Doryani", StringComparison.OrdinalIgnoreCase)));
                    if (summonObj != null)
                    {
                        if (summonObj.Distance > 25f && PlayerMoverManager.Current != null)
                        {
                            PlayerMoverManager.Current.MoveTowards(summonObj.Position);
                            await Coroutine.Sleep(120);
                            return true;
                        }

                        Log.InfoFormat("[VaalTempleTask] Clicking '{0}' (Id={1}) to unlock Vaal Ruins Temple Console...", summonObj.Name, summonObj.Id);
                        bool ok = await Coroutines.InteractWith(summonObj);
                        if (ok)
                        {
                            _cooldownSw.Restart();
                            await Coroutine.Sleep(800);
                            return true;
                        }
                    }

                    Vector2i myPos = LokiPoe.MyPosition;
                    Vector2i hubCenter = new Vector2i(561, 264);
                    if (myPos.Distance(hubCenter) > 45f && PlayerMoverManager.Current != null)
                    {
                        Vector2i walkCenter = ExilePather.FastWalkablePositionFor(hubCenter, 30, true);
                        if (walkCenter != Vector2i.Zero)
                        {
                            PlayerMoverManager.Current.MoveTowards(walkCenter);
                            await Coroutine.Sleep(150);
                            return true;
                        }
                    }

                    if (!_cooldownSw.IsRunning)
                        _cooldownSw.Restart();
                    if (_cooldownSw.ElapsedMilliseconds >= 12000)
                    {
                        Log.Warn("[VaalTempleTask] Neither Atziri's Temple portal nor Temple Console found in Vaal Ruins; exiting via return portal.");
                        _hubAttempts = 3;
                        return true;
                    }
                    await Coroutine.Sleep(250);
                    return true;
                }

                if (console.Distance > 25f)
                {
                    PlayerMoverManager.Current?.MoveTowards(console.Position);
                    await Coroutine.Sleep(100);
                    return true;
                }

                _cooldownSw.Restart();
                _hubAttempts++;
                Log.InfoFormat("[VaalTempleTask] Opening Temple Console '{0}' (attempt {1}/3)...", console.Name, _hubAttempts);
                await Coroutines.InteractWith(console, false);
                await Coroutine.Sleep(450);
                if (!LokiPoe.InGameState.VaalTempleConsoleUi.IsOpened)
                {
                    try { LokiPoe.InGameState.VaalTempleConsoleUi.Open(); } catch { }
                    await Coroutine.Sleep(350);
                }
                return true;
            }

            // 3. Configure Temple Cards & Medallions inside VaalTempleConsoleUi
            await ConfigureAndMaybeRunTempleAsync();
            return true;
        }

        private static async Task ConfigureAndMaybeRunTempleAsync()
        {
            Log.InfoFormat("[VaalTempleTask] Temple Console open (Crystals={0}/{1}, Cards={2}, Medallions={3}, Button='{4}', Enabled={5}).",
                LokiPoe.InGameState.VaalTempleConsoleUi.CrystalCount,
                LokiPoe.InGameState.VaalTempleConsoleUi.CrystalCapacity,
                LokiPoe.InGameState.VaalTempleConsoleUi.TempleCards?.Count ?? 0,
                LokiPoe.InGameState.VaalTempleConsoleUi.Medallions?.Count ?? 0,
                LokiPoe.InGameState.VaalTempleConsoleUi.RunTempleButtonText ?? string.Empty,
                LokiPoe.InGameState.VaalTempleConsoleUi.IsRunTempleButtonEnabled);

            // Place up to 12 room cards in priority order
            for (int step = 0; step < 12; step++)
            {
                if (!LokiPoe.IsInGame || !LokiPoe.InGameState.VaalTempleConsoleUi.IsOpened)
                    return;

                var cards = LokiPoe.InGameState.VaalTempleConsoleUi.TempleCards;
                if (cards == null || cards.Count == 0)
                    break;

                var orderedCards = cards
                    .Where(c => c != null)
                    .OrderByDescending(ScoreRoomCard)
                    .ToList();

                bool placedAny = false;
                foreach (var card in orderedCards)
                {
                    var selRes = card.SelectEx();
                    await Coroutine.Sleep(180);

                    var map = LokiPoe.InGameState.VaalTempleConsoleUi.TempleMap;
                    if (map == null)
                        break;

                    var bestSlot = FindBestPlacementSlot(map, card);
                    if (bestSlot != null)
                    {
                        Log.InfoFormat("[VaalTempleTask] Placing room card '{0}' ({1}) at {2} (upgrade={3})...",
                            card.RoomTitle, card.RoomType, bestSlot.Coordinate, bestSlot.CanBeUgradeBySelectedRoom);
                        bestSlot.SelectEx();
                        await Coroutine.Sleep(240);
                        placedAny = true;
                        break;
                    }
                }

                if (!placedAny)
                    break;
            }

            // Apply any Lock/Upgrade Medallions to highest-value eligible room
            var medallions = LokiPoe.InGameState.VaalTempleConsoleUi.Medallions;
            if (medallions != null && medallions.Count > 0)
            {
                foreach (var med in medallions.Where(m => m != null).Take(4))
                {
                    med.SelectEx();
                    await Coroutine.Sleep(160);
                    var map = LokiPoe.InGameState.VaalTempleConsoleUi.TempleMap;
                    var bestTarget = FindBestMedallionTarget(map);
                    if (bestTarget != null)
                    {
                        Log.InfoFormat("[VaalTempleTask] Applying Medallion '{0}' to room '{1}' at {2}...",
                            med.Name, bestTarget.RoomTitle, bestTarget.Coordinate);
                        bestTarget.SelectEx();
                        await Coroutine.Sleep(220);
                    }
                }
            }

            // Check whether we should run the temple now or bank rooms and resume the map
            string btnText = LokiPoe.InGameState.VaalTempleConsoleUi.RunTempleButtonText ?? string.Empty;
            var currentMap = LokiPoe.InGameState.VaalTempleConsoleUi.TempleMap;
            int occupiedRooms = 0;
            bool hasBossOrAccessRoom = false;
            if (currentMap != null)
            {
                int rows = currentMap.GetLength(0);
                int cols = currentMap.GetLength(1);
                for (int r = 0; r < rows; r++)
                {
                    for (int c = 0; c < cols; c++)
                    {
                        var rm = currentMap[r, c];
                        if (rm == null) continue;
                        string rt = rm.RoomType ?? string.Empty;
                        string rTitle = rm.RoomTitle ?? string.Empty;
                        if (string.IsNullOrWhiteSpace(rt) || rt.Contains("Empty", StringComparison.OrdinalIgnoreCase))
                            continue;
                        occupiedRooms++;
                        if (rt.Contains("Architect", StringComparison.OrdinalIgnoreCase) ||
                            rTitle.Contains("Architect", StringComparison.OrdinalIgnoreCase) ||
                            rt.Contains("Atziri", StringComparison.OrdinalIgnoreCase) ||
                            rTitle.Contains("Atziri", StringComparison.OrdinalIgnoreCase) ||
                            rt.Contains("Royal", StringComparison.OrdinalIgnoreCase) ||
                            rTitle.Contains("Royal", StringComparison.OrdinalIgnoreCase))
                        {
                            hasBossOrAccessRoom = true;
                        }
                    }
                }
            }

            int crystals = LokiPoe.InGameState.VaalTempleConsoleUi.CrystalCount;
            bool shouldRunTempleNow = occupiedRooms >= 10 || hasBossOrAccessRoom || crystals >= 54;

            if (shouldRunTempleNow &&
                LokiPoe.InGameState.VaalTempleConsoleUi.IsRunTempleButtonEnabled &&
                !btnText.Contains("place", StringComparison.OrdinalIgnoreCase) &&
                !btnText.Contains("crystal", StringComparison.OrdinalIgnoreCase))
            {
                bool isClosingOldTemple = btnText.Contains("close", StringComparison.OrdinalIgnoreCase);
                int remainingCards = LokiPoe.InGameState.VaalTempleConsoleUi.TempleCards?.Count ?? 0;
                if (isClosingOldTemple && remainingCards == 0 && crystals < 6)
                {
                    Log.InfoFormat("[VaalTempleTask] Keeping existing Vaal Temple ('{0}', Cards=0, Crystals={1}); closing console.", btnText, crystals);
                    LokiPoe.InGameState.VaalTempleConsoleUi.Close();
                    await Coroutine.Sleep(250);
                    _hubAttempts = 3;
                    return;
                }
                if (!isClosingOldTemple)
                    _runTempleAttempts++;

                if (isClosingOldTemple || _runTempleAttempts <= 3)
                {
                    Log.InfoFormat("[VaalTempleTask] {0} Vaal Temple ('{1}', rooms={2}, bossOrAccess={3}, crystals={4}, attempt {5}/3)...",
                        isClosingOldTemple ? "Closing old" : "Launching",
                        btnText, occupiedRooms, hasBossOrAccessRoom, crystals, _runTempleAttempts);
                    var runRes = LokiPoe.InGameState.VaalTempleConsoleUi.RunTempleEx();
                    Log.InfoFormat("[VaalTempleTask] RunTempleEx() -> {0}", runRes);
                    await Coroutine.Sleep(450);

                    if (LokiPoe.InGameState.GlobalWarningDialog.IsOpened)
                    {
                        Log.Info("[VaalTempleTask] Confirming GlobalWarningDialog for Run Temple...");
                        LokiPoe.InGameState.GlobalWarningDialog.ConfirmDialog(true);
                        await Coroutine.Sleep(400);
                    }
                    if (LokiPoe.InGameState.GlobalWarningDialog.IsAtlasResetWarningOpen)
                    {
                        Log.Info("[VaalTempleTask] Confirming AtlasResetWarning for Run Temple...");
                        LokiPoe.InGameState.GlobalWarningDialog.ConfirmDialog();
                        await Coroutine.Sleep(400);
                    }

                    if (!isClosingOldTemple)
                    {
                        if (LokiPoe.InGameState.VaalTempleConsoleUi.IsOpened)
                        {
                            LokiPoe.InGameState.VaalTempleConsoleUi.Close();
                            await Coroutine.Sleep(250);
                        }
                        for (int w = 0; w < 20; w++)
                        {
                            if (FindTempleRunPortal() != null)
                                break;
                            await Coroutine.Sleep(250);
                        }
                    }
                    return;
                }
                Log.WarnFormat("[VaalTempleTask] RunTempleEx() did not launch Vaal Temple after {0} attempts; closing console and resuming map.", _runTempleAttempts - 1);
                LokiPoe.InGameState.VaalTempleConsoleUi.Close();
                await Coroutine.Sleep(250);
                _hubAttempts = 3;
                return;
            }

            if (!shouldRunTempleNow)
            {
                Log.InfoFormat("[VaalTempleTask] Banking temple layout (rooms={0}/10, bossOrAccess={1}, crystals={2}); closing console and resuming map.",
                    occupiedRooms, hasBossOrAccessRoom, crystals);
            }
            else
            {
                Log.InfoFormat("[VaalTempleTask] Temple not ready to run yet ('{0}', Crystals={1}/{2}); closing console.",
                    btnText, crystals, LokiPoe.InGameState.VaalTempleConsoleUi.CrystalCapacity);
            }
            LokiPoe.InGameState.VaalTempleConsoleUi.Close();
            await Coroutine.Sleep(250);
            _hubAttempts = 3;
        }

        private static int ScoreRoomCard(LokiPoe.InGameState.VaalTempleConsoleUi.TempleCard card)
        {
            string s = ((card.RoomTitle ?? "") + " " + (card.RoomType ?? "") + " " + (card.RoomInfo ?? "")).ToLowerInvariant();
            if (s.Contains("spymaster")) return 120;
            if (s.Contains("chamber of souls") || s.Contains("souls")) return 110;
            if (s.Contains("architect") || s.Contains("atziri") || s.Contains("royal") || s.Contains("vault")) return 105;
            if (s.Contains("dynamo") || s.Contains("thaumaturge") || s.Contains("commander")) return 95;
            if (s.Contains("garrison") || s.Contains("alchemy") || s.Contains("smithy") || s.Contains("armoury")) return 85;
            if (s.Contains("guardhouse")) return 75;
            if (s.Contains("path")) return 60;
            return 50;
        }

        private static LokiPoe.InGameState.VaalTempleConsoleUi.MapTempleRoom FindBestPlacementSlot(
            LokiPoe.InGameState.VaalTempleConsoleUi.MapTempleRoom[,] map,
            LokiPoe.InGameState.VaalTempleConsoleUi.TempleCard card)
        {
            int rows = map.GetLength(0);
            int cols = map.GetLength(1);

            // Locate Architect / Atziri target coordinate (default top-right corner)
            int targetR = rows - 1, targetC = cols - 1;
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    var rm = map[r, c];
                    if (rm == null) continue;
                    string t = ((rm.RoomTitle ?? "") + " " + (rm.RoomType ?? "")).ToLowerInvariant();
                    if (t.Contains("atziri") || t.Contains("architect") || t.Contains("royal"))
                    {
                        targetR = r;
                        targetC = c;
                        break;
                    }
                }
            }

            LokiPoe.InGameState.VaalTempleConsoleUi.MapTempleRoom best = null;
            int bestScore = int.MinValue;
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    var rm = map[r, c];
                    if (rm == null || !rm.CanPlaceSelectedCard)
                        continue;

                    int distToBoss = Math.Abs(r - targetR) + Math.Abs(c - targetC);
                    int adjCount = CountAdjacentOccupied(map, r, c, rows, cols);
                    int score = -distToBoss * 10;
                    if (rm.CanBeUgradeBySelectedRoom) score += 80;
                    if (adjCount <= 2) score += 20; // Avoid 4-tile closed-loop destabilization
                    if (adjCount >= 3) score -= 35;

                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = rm;
                    }
                }
            }
            return best;
        }

        private static int CountAdjacentOccupied(LokiPoe.InGameState.VaalTempleConsoleUi.MapTempleRoom[,] map, int r, int c, int rows, int cols)
        {
            int count = 0;
            int[] dr = { -1, 1, 0, 0 };
            int[] dc = { 0, 0, -1, 1 };
            for (int k = 0; k < 4; k++)
            {
                int nr = r + dr[k], nc = c + dc[k];
                if (nr >= 0 && nr < rows && nc >= 0 && nc < cols)
                {
                    var adj = map[nr, nc];
                    if (adj != null && !string.IsNullOrWhiteSpace(adj.RoomType) && !adj.RoomType.Contains("Empty", StringComparison.OrdinalIgnoreCase))
                        count++;
                }
            }
            return count;
        }

        private static LokiPoe.InGameState.VaalTempleConsoleUi.MapTempleRoom FindBestMedallionTarget(
            LokiPoe.InGameState.VaalTempleConsoleUi.MapTempleRoom[,] map)
        {
            if (map == null) return null;
            int rows = map.GetLength(0);
            int cols = map.GetLength(1);
            LokiPoe.InGameState.VaalTempleConsoleUi.MapTempleRoom best = null;
            int bestScore = int.MinValue;
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    var rm = map[r, c];
                    if (rm == null || !rm.CanApplySelectedMedallion) continue;
                    string t = ((rm.RoomTitle ?? "") + " " + (rm.RoomType ?? "")).ToLowerInvariant();
                    int score = t.Contains("spymaster") ? 100 : (t.Contains("souls") || t.Contains("dynamo") ? 80 : 40);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = rm;
                    }
                }
            }
            return best;
        }

        private static readonly System.Collections.Generic.HashSet<uint> _visitedVaalHubParentMapHashes =
            new System.Collections.Generic.HashSet<uint>();

        public static bool HasVisitedVaalHubForMap(uint mapAreaHash) =>
            mapAreaHash != 0 &&
            (_visitedVaalHubParentMapHashes.Contains(mapAreaHash) ||
             (MapSessionStateStore.TryGet(mapAreaHash, out var st) && st.VisitedVaalHub));

        public static void MarkVaalHubVisitedForMap(uint mapAreaHash)
        {
            if (mapAreaHash != 0)
            {
                _visitedVaalHubParentMapHashes.Add(mapAreaHash);
                MapSessionStateStore.RecordVaalHubVisited(mapAreaHash);
            }
        }

        private static bool IsTempleRunPortalObject(NetworkObject p)
        {
            if (p == null || !p.IsValid || !p.IsTargetable)
                return false;
            if (p is Monster || p is Effect || p is Npc || p is WorldItem || p is Player || p is Chest)
                return false;
            string name = p.Name ?? string.Empty;
            string meta = p.Metadata ?? string.Empty;
            if (name.Contains("Console", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("TempleConsole", StringComparison.OrdinalIgnoreCase))
                return false;
            return name.Contains("Atziri's Temple", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("IncursionTemple", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("VaalTemple", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("HubTransition", StringComparison.OrdinalIgnoreCase) ||
                   ((p is AreaTransition || p is Portal) && name.Contains("Temple", StringComparison.OrdinalIgnoreCase));
        }

        private static NetworkObject FindTempleRunPortal()
        {
            return LokiPoe.ObjectManager.Objects.FirstOrDefault(IsTempleRunPortalObject);
        }

        private static NetworkObject FindReturnPortal()
        {
            NetworkObject transition = LokiPoe.ObjectManager.Objects
                .OfType<AreaTransition>()
                .FirstOrDefault(p => p != null && p.IsValid && p.IsTargetable && !IsTempleRunPortalObject(p));
            if (transition != null)
                return transition;

            return LokiPoe.ObjectManager.GetObjectsByType<Portal>()
                .FirstOrDefault(p => p != null && p.IsValid && p.IsTargetable && !IsTempleRunPortalObject(p));
        }

        public Task<LogicResult> Logic(Logic logic) => Task.FromResult(LogicResult.Unprovided);
        public MessageResult Message(Message message) => MessageResult.Unprocessed;
    }
}
