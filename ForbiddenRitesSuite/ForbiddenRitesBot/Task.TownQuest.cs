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
    public sealed partial class TownQuestTask : ITask
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();
        private readonly Stopwatch _atTargetSw = new Stopwatch();
        private readonly Stopwatch _farmModeLogSw = new Stopwatch();
        private readonly Stopwatch _townFastTravelLogSw = new Stopwatch();
        private readonly Stopwatch _questNpcProgressSw = Stopwatch.StartNew();
        private int _lastQuestNpcId;
        private float _questNpcBestDist = float.MaxValue;
        private uint _g3TimePortalLockedHash;
        private bool _visitedRenly;
        private bool _visitedUna;
        private int _gateTries = 0;
        private uint _lastAreaHash;
        private string _caravanParkedMarker;
        private readonly Stopwatch _caravanParkedSw = new Stopwatch();
        private readonly HashSet<int> _interactedFloatingNpcIdsThisVisit = new HashSet<int>();
        private uint _floatingNpcVisitHash;
        private readonly Stopwatch _questNpcMoveLogSw = Stopwatch.StartNew();
        private static readonly Dictionary<string, (string QuestSig, long UntilMs)> _npcNoPendingCooldowns =
            new Dictionary<string, (string QuestSig, long UntilMs)>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, long> _npcCircuitBreakerUntilMs =
            new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        private static readonly Stopwatch _npcNoPendingSw = Stopwatch.StartNew();

        public string Name => "TownQuestTask";
        public string Description => "Handles Act 1 Clearfell Encampment starter quest dialogs with Renly and Una and navigates to the Clearfell gate.";
        public string Author => "Antigravity";
        public string Version => "1.1.0";

        public static bool IsKingsmarchShipInteractablePathReachable(bool hasWalkableTile, float pathDistance)
        {
            return hasWalkableTile && !float.IsNaN(pathDistance) && !float.IsInfinity(pathDistance) && pathDistance < 1_000_000f;
        }

        public void Start()
        {
            _visitedRenly = false;
            _visitedUna = false;
            _gateTries = 0;
            _caravanParkedMarker = null;
            _caravanParkedSw.Reset();
            _atTargetSw.Reset();
        }

        public void Tick()
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null) return;
            uint currentHash = LokiPoe.LocalData.AreaHash;
            if (currentHash != _lastAreaHash)
            {
                _lastAreaHash = currentHash;
                _visitedRenly = false;
                _visitedUna = false;
                _gateTries = 0;
                _atTargetSw.Reset();
            }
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
                Log.DebugFormat("[ZoneExplorerTask] Suppressing shutdown/auth exception: {0}", ex.Message);
                return false;
            }
        }

        private async Task<bool> RunInternalAsync()
        {
            if (!BotManager.IsRunning || !LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return false;

            // Yield to NpcDialogTask if RewardUi is open, or if NpcDialogUi is open on a non-vendor quest dialog
            if (LokiPoe.InGameState.RewardUi.IsOpened)
                return false;
            if (LokiPoe.InGameState.NpcDialogUi.IsOpened &&
                (LokiPoe.InGameState.NpcDialogUi.DialogDepth != 1 ||
                 !(LokiPoe.InGameState.NpcDialogUi.Title ?? string.Empty).Contains("Renly", StringComparison.OrdinalIgnoreCase)))
                return false;

            uint currentHash = LokiPoe.LocalData.AreaHash;

            var area = LokiPoe.CurrentWorldArea;
            if (area == null || (!area.IsTown && !area.IsHideoutArea))
                return false;

            bool hasHideoutMapDevice = area.IsHideoutArea &&
                (LokiPoe.ObjectManager.MapDevice != null ||
                 LokiPoe.ObjectManager.Objects.Any(o => o != null && o.IsValid && o.IsTargetable &&
                     (((o.Name ?? string.Empty).Contains("Map Device", StringComparison.OrdinalIgnoreCase)) ||
                      ((o.Metadata ?? string.Empty).Contains("MapDevice", StringComparison.OrdinalIgnoreCase)))));
            bool isEndgameHub = string.Equals(area.Id, "G_Endgame_Town", StringComparison.OrdinalIgnoreCase) ||
                                (area.IsHideoutArea && (!AtlasProgressionService.IsEndgameUnlocked() || hasHideoutMapDevice));

            // Yield immediately to MapDeviceTask when an already-open unfinished map portal is awaiting re-entry
            // so optional town NPC turn-ins (e.g. Dannig) never pull the bot away from the Map Device.
            if (ShouldYieldToMapPortalReentry(
                    isEndgameHub,
                    MapDeviceTask.IsMapOpenedAndUnfinished,
                    MapDeviceTask.HasActiveUncompletedMapPortal(MapDeviceTask.IsMapOpenedAndUnfinished)))
            {
                return false;
            }

            // If Town chores (Stash / Vendor) are in progress, yield unconditionally to TownVendorAndStashTask FIRST (even in Farm Mode)!
            if (ForbiddenRitesSettings.Instance.AutoStashAndVendorInTown && !TownVendorAndStashTask.IsTownChoresDoneThisVisit)
            {
                var mainInv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(DreamPoeBot.Loki.Game.GameData.InventorySlot.Main);
                var items = mainInv?.Items;
                bool sellable = items?.Any(i => i != null && TownVendorAndStashTask.ShouldVendorItem(i)) ?? false;
                bool stashable = items?.Any(i => i != null && TownVendorAndStashTask.ShouldStashItem(i)) ?? false;
                if (sellable || stashable || isEndgameHub)
                    return false;
            }

            // When Endgame is unlocked and the player is in any non-Endgame campaign/interlude town (or a Hideout with no Map Device),
            // NEVER take campaign town exits — navigate directly to the town Waypoint, open WorldUi, switch to Endgame tab, and teleport to The Ziggurat Refuge!
            if (AtlasProgressionService.IsEndgameUnlocked() && !isEndgameHub)
            {
                if (LokiPoe.InGameState.NpcDialogUi.IsOpened || LokiPoe.InGameState.RewardUi.IsOpened)
                    return false;

                if (string.Equals(area.Id, "G3_town", StringComparison.OrdinalIgnoreCase) && LokiPoe.MyPosition.X > 1500)
                {
                    var pastGateway = LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                        .FirstOrDefault(t => t != null && t.IsValid && t.IsTargetable &&
                            (((t.Metadata ?? string.Empty).Contains("TimePortalPast", StringComparison.OrdinalIgnoreCase)) ||
                             ((t.Name ?? string.Empty).Contains("Gateway", StringComparison.OrdinalIgnoreCase))));
                    if (pastGateway != null)
                    {
                        if (LokiPoe.MyPosition.Distance(pastGateway.Position) > 16f)
                        {
                            PlayerMoverManager.Current?.MoveTowards(pastGateway.Position);
                            await Coroutine.Sleep(50);
                            return true;
                        }
                        await Coroutines.InteractWith(pastGateway, false);
                        await Coroutine.Sleep(800);
                        return true;
                    }
                }

                if (!_townFastTravelLogSw.IsRunning || _townFastTravelLogSw.ElapsedMilliseconds >= 4000)
                {
                    _townFastTravelLogSw.Restart();
                    Log.InfoFormat("[TownQuestTask] Endgame unlocked while in '{0}' ({1}) — routing via Waypoint to The Ziggurat Refuge (G_Endgame_Town)...",
                        area.Name, area.Id);
                }

                var egWpStatus = await Poe2CampaignSpeedrunRouter.FastTravelViaTownWaypointWithStatusAsync("G_Endgame_Town");
                return egWpStatus != Poe2CampaignSpeedrunRouter.WaypointTravelStatus.UnavailableOrFailed;
            }

            if (area.IsHideoutArea && !area.IsTown)
                return false;

            if (!isEndgameHub)
            {
                string dedicatedFarmTarget = !string.IsNullOrEmpty(FarmFallbackCoordinator.FarmTargetAreaId)
                    ? FarmFallbackCoordinator.FarmTargetAreaId
                    : ForbiddenRitesSettings.Instance.DedicatedFarmAreaId;
                if (ForbiddenRitesSettings.Instance.EnableDedicatedFarm &&
                    string.Equals(dedicatedFarmTarget, "G2_9_2", StringComparison.OrdinalIgnoreCase) &&
                    (LokiPoe.Me?.Level ?? 0) >= 50)
                {
                    dedicatedFarmTarget = "G4_8b";
                }
                if ((FarmFallbackCoordinator.IsFarmModeActive || ForbiddenRitesSettings.Instance.EnableDedicatedFarm) &&
                    !string.IsNullOrEmpty(dedicatedFarmTarget))
                {
                    bool reset = FarmFallbackCoordinator.NeedFreshInstanceReset || ForbiddenRitesSettings.Instance.EnableDedicatedFarm;
                    if (!_farmModeLogSw.IsRunning || _farmModeLogSw.ElapsedMilliseconds >= 5000)
                    {
                        _farmModeLogSw.Restart();
                        Log.InfoFormat("[TownQuestTask] Farm Mode active: fast-traveling to '{0}' (newInstance={1}, run {2}/{3}).",
                            dedicatedFarmTarget, reset,
                            FarmFallbackCoordinator.CompletedFarmRuns + 1, FarmFallbackCoordinator.TargetFarmRuns);
                    }
                    var farmWpStatus = await Poe2CampaignSpeedrunRouter.FastTravelViaTownWaypointWithStatusAsync(dedicatedFarmTarget, reset);
                    if (farmWpStatus == Poe2CampaignSpeedrunRouter.WaypointTravelStatus.Succeeded)
                    {
                        FarmFallbackCoordinator.NeedFreshInstanceReset = false;
                        return true;
                    }
                    if (farmWpStatus == Poe2CampaignSpeedrunRouter.WaypointTravelStatus.ApproachingOrOpeningUi)
                        return true;

                    if (string.Equals(area.Id, "G3_town", StringComparison.OrdinalIgnoreCase) &&
                        LokiPoe.MyPosition.X < 1500 &&
                        LokiPoe.ObjectManager.Waypoint == null)
                    {
                        var presentGateway = LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                            .FirstOrDefault(t => t != null && t.IsValid && t.IsTargetable &&
                                (((t.Metadata ?? string.Empty).Contains("TimePortal", StringComparison.OrdinalIgnoreCase)) ||
                                 ((t.Name ?? string.Empty).Contains("Gateway", StringComparison.OrdinalIgnoreCase))));
                        if (presentGateway != null)
                        {
                            if (LokiPoe.MyPosition.Distance(presentGateway.Position) > 18f)
                            {
                                PlayerMoverManager.Current?.MoveTowards(presentGateway.Position);
                                await Coroutine.Sleep(50);
                                return true;
                            }
                            await Coroutines.InteractWith(presentGateway, false);
                            await Coroutine.Sleep(800);
                            return true;
                        }
                    }

                    Log.WarnFormat("[TownQuestTask] Farm Mode waypoint travel to '{0}' unavailable/failed.", dedicatedFarmTarget);
                    FarmFallbackCoordinator.ClearFarmMode($"waypoint '{dedicatedFarmTarget}' unavailable from '{area.Id}'");
                    return false;
                }
            }

            // If NpcDialogUi or RewardUi is open, yield so NpcDialogTask handles it
            if (LokiPoe.InGameState.NpcDialogUi.IsOpened || LokiPoe.InGameState.RewardUi.IsOpened)
                return false;

            // In Endgame Hub, never hijack AtlasUi or WorldUi for campaign waypoint fast-travel
            if (isEndgameHub && (LokiPoe.InGameState.AtlasUi.IsOpened || LokiPoe.InGameState.WorldUi.IsOpened))
                return false;

            // If WorldUi is already open (outside G2_town Caravan TRAVEL mode, Makoru's Charter Map in G4_town, and Endgame Hub), go straight to Waypoint fast-travel!
            if (!isEndgameHub &&
                LokiPoe.InGameState.WorldUi.IsOpened &&
                !string.Equals(area.Id, "G2_town", StringComparison.OrdinalIgnoreCase))
            {
                var wpTarget = Poe2CampaignSpeedrunRouter.GetCurrentSpeedrunTarget();
                string wpAreaId = Poe2CampaignSpeedrunRouter.GetBestUnlockedWaypointAreaId(wpTarget);
                var localTownWp = LokiPoe.ObjectManager.Waypoint;
                bool standingNearTownWaypoint = localTownWp != null && localTownWp.IsValid && localTownWp.Distance <= 22f;
                bool blockG4PreOpenTravel = string.Equals(area.Id, "G4_town", StringComparison.OrdinalIgnoreCase) &&
                    (!standingNearTownWaypoint ||
                     !Poe2CampaignSpeedrunRouter.GetAvailableWaypointAreaIds().Contains("G4_town") ||
                     !Poe2CampaignSpeedrunRouter.IsUnlockedWaypointOnTargetBranch(wpTarget, wpAreaId) ||
                     !wpAreaId.StartsWith("G4_", StringComparison.OrdinalIgnoreCase));
                bool blockInterludeBackTravel = Poe2CampaignSpeedrunRouter.EnableLegacyInterludeRoutes
                    ? ((area.Id.StartsWith("P1_", StringComparison.OrdinalIgnoreCase) && (string.IsNullOrEmpty(wpAreaId) || !wpAreaId.StartsWith("P1_", StringComparison.OrdinalIgnoreCase))) ||
                       (area.Id.StartsWith("P2_", StringComparison.OrdinalIgnoreCase) && (string.IsNullOrEmpty(wpAreaId) || !wpAreaId.StartsWith("P2_", StringComparison.OrdinalIgnoreCase))) ||
                       (area.Id.StartsWith("P3_", StringComparison.OrdinalIgnoreCase) && (string.IsNullOrEmpty(wpAreaId) || !wpAreaId.StartsWith("P3_", StringComparison.OrdinalIgnoreCase))))
                    : Poe2CampaignSpeedrunRouter.IsLegacyInterludeAreaId(wpAreaId);
                if (!blockG4PreOpenTravel &&
                    !blockInterludeBackTravel &&
                    !string.IsNullOrEmpty(wpAreaId) &&
                    !wpAreaId.Equals("G1_town", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(wpAreaId, area.Id, StringComparison.OrdinalIgnoreCase))
                {
                    var preOpenStatus = await Poe2CampaignSpeedrunRouter.FastTravelViaTownWaypointWithStatusAsync(wpAreaId);
                    if (preOpenStatus != Poe2CampaignSpeedrunRouter.WaypointTravelStatus.UnavailableOrFailed)
                        return true;

                    await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.WorldUi.IsOpened, 250, 1, "TownQuestTask.PreOpenWorldUi");
                }
            }

            Vector2i myPos = LokiPoe.MyPosition;

            if (_floatingNpcVisitHash != currentHash)
            {
                _floatingNpcVisitHash = currentHash;
                _interactedFloatingNpcIdsThisVisit.Clear();
            }

            // Act 2+ & Interlude Town Quest Handler (G2_town, G3_town, G4_town, P1_Town..P3_Town)
            if (!string.Equals(area.Id, "G1_town", StringComparison.OrdinalIgnoreCase))
            {
                var rawQuestTexts = Poe2CampaignSpeedrunRouter.GetActiveQuestTrackerTexts();
                string currentQuestSig = rawQuestTexts != null && rawQuestTexts.Count > 0
                    ? string.Join("|", rawQuestTexts.OrderBy(t => t, StringComparer.Ordinal))
                    : string.Empty;
                long npcCooldownNowMs = _npcNoPendingSw.ElapsedMilliseconds;
                var act2Target = Poe2CampaignSpeedrunRouter.GetCurrentSpeedrunTarget();
                bool sailingToAct4Island = string.Equals(area.Id, "G4_town", StringComparison.OrdinalIgnoreCase) &&
                    act2Target != null && act2Target.Act == 4 && !act2Target.IsTown;

                bool IsIgnoredTownQuestNpc(Npc npc)
                {
                    if (npc == null) return true;
                    string nName = npc.Name ?? string.Empty;
                    if (_interactedFloatingNpcIdsThisVisit.Contains(npc.Id))
                        return true;
                    if (IsNpcOnNoPendingTopicsCooldown(nName, npc.HasNpcFloatingIcon, currentQuestSig, npcCooldownNowMs))
                        return true;
                    // P0.3: Ignore optional "Hideout: Speak to Ange" floating icons in Kingsmarch & campaign towns
                    if (!area.IsHideoutArea && nName.Contains("Ange", StringComparison.OrdinalIgnoreCase) &&
                        !rawQuestTexts.Any(q => !q.Contains("Hideout", StringComparison.OrdinalIgnoreCase) &&
                                                q.Contains("Ange", StringComparison.OrdinalIgnoreCase)))
                    {
                        return true;
                    }
                    // Always ignore optional Conquerors of Wraeclast league NPC (Varric/Varek) floating icon in campaign towns.
                    // Even when "A Call to Arms" (ConquerorsAct1a) says "Speak to Varric to travel to the Forest Outpost",
                    // NpcDialogTask ignores "Mission Map" and his lore topics, which otherwise causes an infinite dialog loop.
                    if (!area.IsHideoutArea && IsOptionalConquerorsTownNpc(nName, npc.Metadata))
                    {
                        return true;
                    }
                    // When chartering an Act 4 island, do not treat Makoru as a generic turn-in NPC (she is handled by Set Sail below)
                    if (sailingToAct4Island && nName.Contains("Makoru", StringComparison.OrdinalIgnoreCase) &&
                        !rawQuestTexts.Any(q => q.Contains("Return to Makoru", StringComparison.OrdinalIgnoreCase)))
                    {
                        return true;
                    }
                    return false;
                }

                // Never close an already-open WorldUi (e.g. Makoru Charter Map or Caravan Desert Map) to talk to town NPCs!
                if (!LokiPoe.InGameState.WorldUi.IsOpened)
                {
                    var questNpc = LokiPoe.ObjectManager.GetObjectsByType<Npc>()
                        .Where(n => n != null && n.IsValid && n.IsTargetable && n.HasNpcFloatingIcon && !IsIgnoredTownQuestNpc(n))
                        .Where(n =>
                        {
                            Vector2i npcWalk = ExilePather.IsWalkable(n.Position) ? n.Position : ExilePather.FastWalkablePositionFor(n.Position, 35, true);
                            return npcWalk != Vector2i.Zero && ExilePather.PathDistance(myPos, npcWalk) < 1_000_000f;
                        })
                        .OrderBy(n => n.Distance)
                        .FirstOrDefault();

                    // Act 4 Shark Fin (GreatWhiteOneDrop): turn in to Kaimana in Kingsmarch even if her floating icon is not shown
                    if (questNpc == null && string.Equals(area.Id, "G4_town", StringComparison.OrdinalIgnoreCase))
                    {
                        var mainInv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main);
                        bool hasSharkFin = mainInv?.Items != null && mainInv.Items.Any(i =>
                            i != null && i.IsValid &&
                            ((i.Metadata ?? string.Empty).Contains("GreatWhiteOneDrop", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(i.Name, "Shark Fin", StringComparison.OrdinalIgnoreCase)));
                        if (hasSharkFin)
                        {
                            questNpc = LokiPoe.ObjectManager.GetObjectsByType<Npc>()
                                .Where(n => n != null && n.IsValid && n.IsTargetable &&
                                            (n.Name ?? string.Empty).Contains("Kaimana", StringComparison.OrdinalIgnoreCase) &&
                                            !IsIgnoredTownQuestNpc(n))
                                .Where(n =>
                                {
                                    Vector2i npcWalk = ExilePather.IsWalkable(n.Position) ? n.Position : ExilePather.FastWalkablePositionFor(n.Position, 35, true);
                                    return npcWalk != Vector2i.Zero && ExilePather.PathDistance(myPos, npcWalk) < 1_000_000f;
                                })
                                .OrderBy(n => n.Distance)
                                .FirstOrDefault();
                        }
                    }

                    if (questNpc != null)
                    {
                        float distToNpc = myPos.Distance(questNpc.Position);
                        if (questNpc.Id != _lastQuestNpcId)
                        {
                            _lastQuestNpcId = questNpc.Id;
                            _questNpcBestDist = distToNpc;
                            _questNpcProgressSw.Restart();
                        }
                        else if (distToNpc < _questNpcBestDist - 4f)
                        {
                            _questNpcBestDist = distToNpc;
                            _questNpcProgressSw.Restart();
                        }

                        if (distToNpc > 16)
                        {
                            if (_questNpcProgressSw.ElapsedMilliseconds >= 15000)
                            {
                                Log.WarnFormat("[TownQuestTask] No progress reaching quest NPC '{0}' (dist={1:F1}, best={2:F1}) for 15s; blacklisting for this visit.",
                                    questNpc.Name, distToNpc, _questNpcBestDist);
                                _interactedFloatingNpcIdsThisVisit.Add(questNpc.Id);
                                _lastQuestNpcId = 0;
                                return true;
                            }

                            if (_questNpcMoveLogSw.ElapsedMilliseconds >= 2000)
                            {
                                _questNpcMoveLogSw.Restart();
                                Log.InfoFormat("[TownQuestTask] Moving to quest NPC '{0}' at {1} (dist={2:F1})...",
                                    questNpc.Name, questNpc.Position, questNpc.Distance);
                            }
                            Vector2i npcWalkTarget = ExilePather.IsWalkable(questNpc.Position)
                                ? questNpc.Position
                                : ExilePather.FastWalkablePositionFor(questNpc.Position, 35, true);
                            if (npcWalkTarget == Vector2i.Zero) npcWalkTarget = questNpc.Position;
                            PlayerMoverManager.Current?.MoveTowards(npcWalkTarget);
                            await Coroutine.Sleep(50);
                            return true;
                        }

                        if (!LoopWatchdog.RecordAction("TownFloatingNpc:" + (questNpc.Name ?? string.Empty), questNpc.Position.ToString(), maxRepeats: 3, windowSeconds: 15.0))
                        {
                            Log.InfoFormat("[TownQuestTask] Interacting with quest NPC '{0}'...", questNpc.Name);
                            await Coroutines.InteractWith(questNpc, false);
                            await Coroutine.Sleep(400);
                            if (LokiPoe.InGameState.NpcDialogUi.IsOpened || LokiPoe.InGameState.RewardUi.IsOpened)
                            {
                                _interactedFloatingNpcIdsThisVisit.Add(questNpc.Id);
                            }
                            return true;
                        }
                        Log.WarnFormat("[TownQuestTask] Circuit-breaking repeated floating quest NPC '{0}' interaction at {1} (cooldown 60s).",
                            questNpc.Name, questNpc.Position);
                        NotifyNpcCircuitBreakerCooldown(questNpc.Name, npcCooldownNowMs, 60_000L);
                        _interactedFloatingNpcIdsThisVisit.Add(questNpc.Id);
                    }

                    // Fallback for "Speak to Asala" in G2_town when the targetable Asala phase is outside the 150f bubble or lacks HasNpcFloatingIcon
                    if (!isEndgameHub && string.Equals(area.Id, "G2_town", StringComparison.OrdinalIgnoreCase) &&
                        rawQuestTexts.Any(q => q.Contains("Speak to Asala", StringComparison.OrdinalIgnoreCase)))
                    {
                        var targetableAsala = LokiPoe.ObjectManager.GetObjectsByType<Npc>()
                            .Where(n => n != null && n.IsValid && n.IsTargetable &&
                                        (n.Name ?? string.Empty).Contains("Asala", StringComparison.OrdinalIgnoreCase))
                            .OrderBy(n => n.Distance)
                            .FirstOrDefault();

                        if (targetableAsala != null)
                        {
                            if (myPos.Distance(targetableAsala.Position) > 16)
                            {
                                Log.InfoFormat("[TownQuestTask] Moving to Sekhema Asala '{0}' at {1} (dist={2:F1})...",
                                    targetableAsala.Name, targetableAsala.Position, targetableAsala.Distance);
                                PlayerMoverManager.Current?.MoveTowards(targetableAsala.Position);
                                await Coroutine.Sleep(50);
                                return true;
                            }

                            if (!LoopWatchdog.RecordAction("SpeakToAsala", targetableAsala.Position.ToString(), maxRepeats: 5, windowSeconds: 15.0))
                            {
                                Log.InfoFormat("[TownQuestTask] Interacting with Sekhema Asala '{0}'...", targetableAsala.Name);
                                await Coroutines.InteractWith(targetableAsala, false);
                                await Coroutine.Sleep(400);
                                return true;
                            }
                            Log.WarnFormat("[TownQuestTask] Circuit-breaking repeated Sekhema Asala interaction at {0} (cooldown 60s).",
                                targetableAsala.Position);
                            NotifyNpcCircuitBreakerCooldown("Asala", npcCooldownNowMs, 60_000L);
                            _interactedFloatingNpcIdsThisVisit.Add(targetableAsala.Id);
                        }
                        else
                        {
                            var caravanBowPos = new Vector2i(515, 252);
                            if (myPos.Distance(caravanBowPos) > 20)
                            {
                                Log.InfoFormat("[TownQuestTask] Sekhema Asala not targetable yet; moving toward Caravan bow {0} (dist={1:F1})...",
                                    caravanBowPos, myPos.Distance(caravanBowPos));
                                PlayerMoverManager.Current?.MoveTowards(caravanBowPos);
                                await Coroutine.Sleep(50);
                                return true;
                            }
                        }
                    }

                    // Universal town NPC turn-in fallback across all Acts/Interludes when quest text says Return/Speak/Talk to a town NPC
                    // whose HasNpcFloatingIcon is missing or outside the default bubble.
                    {
                        var activeTurnInTexts = rawQuestTexts
                            .Where(q => !q.Contains("offered you a reward", StringComparison.OrdinalIgnoreCase) &&
                                        (!q.Contains("Hideout", StringComparison.OrdinalIgnoreCase) || area.IsHideoutArea) &&
                                        !(sailingToAct4Island &&
                                          (q.Contains("Speak to Makoru", StringComparison.OrdinalIgnoreCase) ||
                                           q.Contains("Speak to Kanu", StringComparison.OrdinalIgnoreCase) ||
                                           q.Contains("Set Sail", StringComparison.OrdinalIgnoreCase))) &&
                                        (q.Contains("Return to", StringComparison.OrdinalIgnoreCase) ||
                                         q.Contains("Speak to", StringComparison.OrdinalIgnoreCase) ||
                                         q.Contains("Talk to", StringComparison.OrdinalIgnoreCase) ||
                                         q.Contains("Give", StringComparison.OrdinalIgnoreCase) ||
                                         q.Contains("Deliver", StringComparison.OrdinalIgnoreCase)))
                            .ToList();
                        string matchedNpcName = null;
                        if (string.Equals(area.Id, "G4_town", StringComparison.OrdinalIgnoreCase))
                        {
                            var mainBp = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(DreamPoeBot.Loki.Game.GameData.InventorySlot.Main)?.Items;
                            if (mainBp != null && mainBp.Any(i => i != null && i.IsValid &&
                                (i.FullName ?? i.Name ?? string.Empty).Contains("Verisium Ingot", StringComparison.OrdinalIgnoreCase)) &&
                                !IsNpcOnNoPendingTopicsCooldown("Dannig", false, currentQuestSig, npcCooldownNowMs))
                            {
                                matchedNpcName = "Dannig";
                            }
                        }
                        if (string.IsNullOrEmpty(matchedNpcName) && activeTurnInTexts.Count > 0)
                        {
                            var knownTownNpcs = new List<string>
                            {
                                "Hooded One", "Una", "Renly", "Finn",
                                "Asala", "Zarka", "Shambrin",
                                "Alva", "Doryani", "Servi", "Oswald",
                                "Makoru", "Kanu", "Ange", "Rog", "Tujen", "Dannig"
                            };
                            var hookVendors = Poe2CampaignSpeedrunRouter.Loaded1_0Hooks?.Acts5And6VendorNames;
                            if (hookVendors != null && hookVendors.Count > 0)
                                knownTownNpcs.AddRange(hookVendors.Where(v => !string.IsNullOrWhiteSpace(v)));

                            matchedNpcName = knownTownNpcs.FirstOrDefault(npcName =>
                                !IsNpcOnNoPendingTopicsCooldown(npcName, false, currentQuestSig, npcCooldownNowMs) &&
                                activeTurnInTexts.Any(q => q.Contains(npcName, StringComparison.OrdinalIgnoreCase)));
                        }
                        if (!string.IsNullOrEmpty(matchedNpcName))
                            {
                                var turnInNpc = LokiPoe.ObjectManager.GetObjectsByType<Npc>()
                                    .Where(n => n != null && n.IsValid && n.IsTargetable &&
                                                !_interactedFloatingNpcIdsThisVisit.Contains(n.Id) &&
                                                !IsNpcOnNoPendingTopicsCooldown(n.Name, n.HasNpcFloatingIcon, currentQuestSig, npcCooldownNowMs) &&
                                                (n.Name ?? string.Empty).Contains(matchedNpcName, StringComparison.OrdinalIgnoreCase))
                                    .Where(n =>
                                    {
                                        Vector2i npcWalk = ExilePather.IsWalkable(n.Position) ? n.Position : ExilePather.FastWalkablePositionFor(n.Position, 35, true);
                                        return npcWalk != Vector2i.Zero && ExilePather.PathDistance(myPos, npcWalk) < 1_000_000f;
                                    })
                                    .OrderByDescending(n => n.HasNpcFloatingIcon)
                                    .ThenBy(n => n.Distance)
                                    .FirstOrDefault();

                                if (turnInNpc != null)
                                {
                                    if (myPos.Distance(turnInNpc.Position) > 16)
                                    {
                                        if (!_townFastTravelLogSw.IsRunning || _townFastTravelLogSw.ElapsedMilliseconds >= 3000)
                                        {
                                            _townFastTravelLogSw.Restart();
                                            Log.InfoFormat("[TownQuestTask] Moving to quest turn-in NPC '{0}' at {1} (dist={2:F1})...",
                                                turnInNpc.Name, turnInNpc.Position, turnInNpc.Distance);
                                        }
                                        PlayerMoverManager.Current?.MoveTowards(turnInNpc.Position);
                                        await Coroutine.Sleep(50);
                                        return true;
                                    }

                                    if (!LoopWatchdog.RecordAction($"TurnInNpc:{matchedNpcName}", turnInNpc.Position.ToString(), maxRepeats: 3, windowSeconds: 15.0))
                                    {
                                        _interactedFloatingNpcIdsThisVisit.Add(turnInNpc.Id);
                                        Log.InfoFormat("[TownQuestTask] Interacting with quest turn-in NPC '{0}'...", turnInNpc.Name);
                                        await Coroutines.InteractWith(turnInNpc, false);
                                        await Coroutine.Sleep(400);
                                        return true;
                                    }
                                    Log.WarnFormat("[TownQuestTask] Circuit-breaking repeated quest turn-in NPC '{0}' interaction at {1} (cooldown 60s).",
                                        turnInNpc.Name, turnInNpc.Position);
                                    NotifyNpcCircuitBreakerCooldown(matchedNpcName, npcCooldownNowMs, 60_000L);
                                    _interactedFloatingNpcIdsThisVisit.Add(turnInNpc.Id);
                                }
                        }

                        if (isEndgameHub)
                        {
                            return false;
                        }

                        if (string.Equals(area.Id, "G3_town", StringComparison.OrdinalIgnoreCase) &&
                            myPos.X < 1500 &&
                            activeTurnInTexts.Any(q => q.Contains("Alva", StringComparison.OrdinalIgnoreCase)) &&
                            !LokiPoe.ObjectManager.GetObjectsByType<Npc>().Any(n => n != null && n.IsValid && n.IsTargetable &&
                                n.Position.X < 1500 &&
                                (n.Name ?? string.Empty).Contains("Alva", StringComparison.OrdinalIgnoreCase)))
                        {
                            var alvaSpot1 = ExilePather.FastWalkablePositionFor(new Vector2i(494, 520), 45, true);
                            var alvaSpot2 = ExilePather.FastWalkablePositionFor(new Vector2i(494, 360), 45, true);
                            Vector2i alvaApproach = (alvaSpot1 != Vector2i.Zero && myPos.Distance(alvaSpot1) > 45f && ExilePather.PathExistsBetween(myPos, alvaSpot1))
                                ? alvaSpot1
                                : alvaSpot2;
                            if (alvaApproach != Vector2i.Zero && myPos.Distance(alvaApproach) > 25f && ExilePather.PathExistsBetween(myPos, alvaApproach))
                            {
                                if (!_townFastTravelLogSw.IsRunning || _townFastTravelLogSw.ElapsedMilliseconds >= 3000)
                                {
                                    _townFastTravelLogSw.Restart();
                                    Log.InfoFormat("[TownQuestTask] Walking toward Ziggurat base {0} to find Alva...", alvaApproach);
                                }
                                PlayerMoverManager.Current?.MoveTowards(alvaApproach);
                                await Coroutine.Sleep(50);
                                return true;
                            }
                        }

                        if (string.Equals(area.Id, "G4_town", StringComparison.OrdinalIgnoreCase) &&
                            rawQuestTexts.Any(q => q.Contains("Talk to Doryani", StringComparison.OrdinalIgnoreCase)) &&
                            !LokiPoe.ObjectManager.GetObjectsByType<Npc>().Any(n => n != null && n.IsValid && n.IsTargetable &&
                                (n.Name ?? string.Empty).Contains("Doryani", StringComparison.OrdinalIgnoreCase)))
                        {
                            var doryaniSpot = ExilePather.FastWalkablePositionFor(new Vector2i(407, 1775), 30, true);
                            if (doryaniSpot != Vector2i.Zero && myPos.Distance(doryaniSpot) > 25f && ExilePather.PathExistsBetween(myPos, doryaniSpot))
                            {
                                Log.InfoFormat("[TownQuestTask] Walking to Kingsmarch west dock {0} to find Doryani...", doryaniSpot);
                                PlayerMoverManager.Current?.MoveTowards(doryaniSpot);
                                await Coroutine.Sleep(50);
                                return true;
                            }
                        }
                    }
                }

                act2Target = Poe2CampaignSpeedrunRouter.GetCurrentSpeedrunTarget();
                bool hasActiveTownTurnInQuest = rawQuestTexts.Any(q =>
                    (!q.Contains("Hideout", StringComparison.OrdinalIgnoreCase) || area.IsHideoutArea) &&
                    !q.Contains("offered you a reward", StringComparison.OrdinalIgnoreCase) &&
                    !q.Contains("Speak to Ange", StringComparison.OrdinalIgnoreCase) &&
                    (q.Contains("Return to", StringComparison.OrdinalIgnoreCase) ||
                     q.Contains("Talk to", StringComparison.OrdinalIgnoreCase) ||
                     q.Contains("Speak to", StringComparison.OrdinalIgnoreCase)));
                bool turnInNpcPresentInTown = !string.Equals(area.Id, "G4_town", StringComparison.OrdinalIgnoreCase) ||
                    LokiPoe.ObjectManager.Objects.Any(o => o != null && o.IsValid && o.IsTargetable && o is Npc npcObj &&
                        !IsIgnoredTownQuestNpc(npcObj) &&
                        (npcObj.HasNpcFloatingIcon ||
                         rawQuestTexts.Any(qt =>
                             !string.IsNullOrWhiteSpace(npcObj.Name) &&
                             !qt.Contains("Hideout", StringComparison.OrdinalIgnoreCase) &&
                             (qt.Contains("Talk to " + npcObj.Name, StringComparison.OrdinalIgnoreCase) ||
                              qt.Contains("Speak to " + npcObj.Name, StringComparison.OrdinalIgnoreCase) ||
                              qt.Contains("Return to " + npcObj.Name, StringComparison.OrdinalIgnoreCase)))));
                bool allowFallbackTownFootExit = act2Target == null || !act2Target.IsTown ||
                    (string.Equals(act2Target.AreaId, area.Id, StringComparison.OrdinalIgnoreCase) && (!hasActiveTownTurnInQuest || !turnInNpcPresentInTown));
                string act2Wp = Poe2CampaignSpeedrunRouter.GetBestUnlockedWaypointAreaId(act2Target);
                bool wpCrossesBackFromCurrentAct =
                    (!Poe2CampaignSpeedrunRouter.EnableLegacyInterludeRoutes && Poe2CampaignSpeedrunRouter.IsLegacyInterludeAreaId(act2Wp)) ||
                    (Poe2CampaignSpeedrunRouter.EnableLegacyInterludeRoutes &&
                     ((area.Id.StartsWith("P1_", StringComparison.OrdinalIgnoreCase) && (string.IsNullOrEmpty(act2Wp) || (!act2Wp.StartsWith("P1_", StringComparison.OrdinalIgnoreCase) && !act2Wp.StartsWith("P2_", StringComparison.OrdinalIgnoreCase) && !act2Wp.StartsWith("P3_", StringComparison.OrdinalIgnoreCase)))) ||
                      (area.Id.StartsWith("P2_", StringComparison.OrdinalIgnoreCase) && (string.IsNullOrEmpty(act2Wp) || (!act2Wp.StartsWith("P1_", StringComparison.OrdinalIgnoreCase) && !act2Wp.StartsWith("P2_", StringComparison.OrdinalIgnoreCase) && !act2Wp.StartsWith("P3_", StringComparison.OrdinalIgnoreCase)))) ||
                      (area.Id.StartsWith("P3_", StringComparison.OrdinalIgnoreCase) && (string.IsNullOrEmpty(act2Wp) || (!act2Wp.StartsWith("P1_", StringComparison.OrdinalIgnoreCase) && !act2Wp.StartsWith("P2_", StringComparison.OrdinalIgnoreCase) && !act2Wp.StartsWith("P3_", StringComparison.OrdinalIgnoreCase)))))) ||
                    (string.Equals(area.Id, "G4_town", StringComparison.OrdinalIgnoreCase) &&
                     (string.IsNullOrEmpty(act2Wp) || (!act2Wp.StartsWith("G4_", StringComparison.OrdinalIgnoreCase) && (act2Target == null || act2Target.Act < 5))));
                bool wpMatchesTargetOrParent = Poe2CampaignSpeedrunRouter.IsUnlockedWaypointOnTargetBranch(act2Target, act2Wp);
                if (!TrialOfChaosTask.IsActivelySeekingTempleOfChaos() &&
                    !SekhemasTrialTask.IsActivelySeekingSekhemas() &&
                    wpMatchesTargetOrParent &&
                    !wpCrossesBackFromCurrentAct &&
                    !string.IsNullOrEmpty(act2Wp) &&
                    !string.Equals(act2Wp, area.Id, StringComparison.OrdinalIgnoreCase) &&
                    !act2Wp.Equals("G1_town", StringComparison.OrdinalIgnoreCase) &&
                    !act2Wp.Equals("G2_1", StringComparison.OrdinalIgnoreCase))
                {
                    if (!_townFastTravelLogSw.IsRunning || _townFastTravelLogSw.ElapsedMilliseconds >= 5000)
                    {
                        _townFastTravelLogSw.Restart();
                        Log.InfoFormat("[TownQuestTask] Fast-traveling from '{0}' to '{1}' ({2})...",
                            area.Id, act2Target?.AreaName ?? act2Wp, act2Wp);
                    }
                    var wpStatus = await Poe2CampaignSpeedrunRouter.FastTravelViaTownWaypointWithStatusAsync(act2Wp);
                    if (wpStatus == Poe2CampaignSpeedrunRouter.WaypointTravelStatus.Succeeded ||
                        wpStatus == Poe2CampaignSpeedrunRouter.WaypointTravelStatus.ApproachingOrOpeningUi)
                    {
                        // NEVER overwrite an active waypoint walk or WorldUi open with a town exit on the same tick!
                        return true;
                    }
                    // UnavailableOrFailed -> fall through cleanly to town exit / Caravan / Ship!
                }

                // Act 2 Ardura Caravan: check for an active Caravan exit or drive via Desert Map
                if (string.Equals(area.Id, "G2_town", StringComparison.OrdinalIgnoreCase))
                {
                    bool hasHornInInventory = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items
                        ?.Any(i => i != null && i.IsValid &&
                                   ((i.Name ?? string.Empty).Contains("Horn of the Vastiri", StringComparison.OrdinalIgnoreCase) ||
                                    (i.Metadata ?? string.Empty).Contains("AncientGateKey", StringComparison.OrdinalIgnoreCase))) == true;
                    bool needHornAtSandstorm = hasHornInInventory || Poe2CampaignSpeedrunRouter.GetActiveQuestTrackerTexts().Any(q =>
                        q.Contains("Sound the Horn", StringComparison.OrdinalIgnoreCase) ||
                        q.Contains("Approach the Sandstorm", StringComparison.OrdinalIgnoreCase) ||
                        q.Contains("Travel to the Halani Gates", StringComparison.OrdinalIgnoreCase));

                    // If we are at the Sandstorm / Caravan bow and there is a targetable Horn object, sound it!
                    if (needHornAtSandstorm)
                    {
                        var hornObj = LokiPoe.ObjectManager.Objects
                            .Where(o => o != null && o.IsValid && o.IsTargetable &&
                                        (((o.Name ?? string.Empty).Contains("Horn", StringComparison.OrdinalIgnoreCase)) ||
                                         ((o.Metadata ?? string.Empty).Contains("Horn", StringComparison.OrdinalIgnoreCase))))
                            .OrderBy(o => o.Distance)
                            .FirstOrDefault();
                        if (hornObj != null)
                        {
                            await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.WorldUi.IsOpened, 250, 1, "TownQuestTask.BeforeHorn");
                            if (myPos.Distance(hornObj.Position) > 18)
                            {
                                Log.InfoFormat("[TownQuestTask] Moving to Caravan Horn '{0}' at {1} (dist={2:F1})...",
                                    hornObj.Name, hornObj.Position, hornObj.Distance);
                                PlayerMoverManager.Current?.MoveTowards(hornObj.Position);
                                await Coroutine.Sleep(50);
                                return true;
                            }
                            Log.InfoFormat("[TownQuestTask] Sounding Caravan Horn '{0}'...", hornObj.Name);
                            await Coroutines.InteractWith(hornObj, false);
                            await Coroutine.Sleep(600);
                            return true;
                        }
                    }

                    var caravanExit = (needHornAtSandstorm)
                        ? null
                        : LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                            .Where(t => t != null && t.IsValid && t.IsTargetable &&
                                        !string.Equals(t.Name, "Vastiri Outskirts", StringComparison.OrdinalIgnoreCase) &&
                                        (!Poe2CampaignSpeedrunRouter.IsAreaBehindSpeedrunTarget(t.Name) ||
                                         (act2Target != null && string.Equals(t.Name, "Valley of the Titans", StringComparison.OrdinalIgnoreCase) &&
                                          (act2Target.AreaId ?? string.Empty).StartsWith("G2_7", StringComparison.OrdinalIgnoreCase))) &&
                                        (!act2Target?.IsTown == true ||
                                         (t.Name ?? string.Empty).Contains("Deshar", StringComparison.OrdinalIgnoreCase) ||
                                         (t.Name ?? string.Empty).Contains("Spires", StringComparison.OrdinalIgnoreCase) ||
                                         (t.Name ?? string.Empty).Contains("Dreadnought", StringComparison.OrdinalIgnoreCase)))
                            .OrderBy(t => t.Distance)
                            .FirstOrDefault();

                    if (caravanExit != null)
                    {
                        await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.WorldUi.IsOpened, 250, 1, "TownQuestTask.BeforeCaravanExit");

                        if (myPos.Distance(caravanExit.Position) > 18)
                        {
                            if (_questNpcMoveLogSw.ElapsedMilliseconds >= 2000)
                            {
                                _questNpcMoveLogSw.Restart();
                                Log.InfoFormat("[TownQuestTask] Moving to Caravan exit '{0}' at {1} (dist={2:F1})...",
                                    caravanExit.Name, caravanExit.Position, caravanExit.Distance);
                            }
                            PlayerMoverManager.Current?.MoveTowards(caravanExit.Position);
                            await Coroutine.Sleep(50);
                            return true;
                        }

                        Log.InfoFormat("[TownQuestTask] Taking Caravan exit '{0}'...", caravanExit.Name);
                        await Coroutines.InteractWith(caravanExit, false);
                        await Coroutine.Sleep(600);
                        return true;
                    }

                    bool shouldDriveCaravan = needHornAtSandstorm || (act2Target != null && !act2Target.IsTown);
                    if (!shouldDriveCaravan)
                    {
                        if (LokiPoe.InGameState.WorldUi.IsOpened)
                        {
                            await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.WorldUi.IsOpened, 250, 1, "TownQuestTask.NoDriveCloseWorldUi");
                            return true;
                        }
                        return false;
                    }

                    if (!LokiPoe.InGameState.WorldUi.IsOpened)
                    {
                        if (_caravanParkedSw.IsRunning && _caravanParkedSw.ElapsedMilliseconds < 15000 && !string.IsNullOrEmpty(_caravanParkedMarker))
                        {
                            var caravanExitHintPos = new Vector2i(563, 297);
                            if (myPos.Distance(caravanExitHintPos) > 22)
                            {
                                if (_questNpcMoveLogSw.ElapsedMilliseconds >= 2000)
                                {
                                    _questNpcMoveLogSw.Restart();
                                    Log.InfoFormat("[TownQuestTask] Caravan parked at '{0}'; moving toward Caravan exit {1} (dist={2:F1})...",
                                        _caravanParkedMarker, caravanExitHintPos, myPos.Distance(caravanExitHintPos));
                                }
                                PlayerMoverManager.Current?.MoveTowards(caravanExitHintPos);
                                await Coroutine.Sleep(50);
                                return true;
                            }
                        }

                        var desertMap = LokiPoe.ObjectManager.GetObjectsByType<Npc>()
                            .Where(n => n != null && n.IsValid && n.IsTargetable &&
                                        (string.Equals(n.Name, "Desert Map", StringComparison.OrdinalIgnoreCase) ||
                                         (n.Metadata ?? string.Empty).Contains("MapTable", StringComparison.OrdinalIgnoreCase)))
                            .OrderBy(n => n.Distance)
                            .FirstOrDefault();

                        if (desertMap != null)
                        {
                            if (myPos.Distance(desertMap.Position) > 16)
                            {
                                if (_questNpcMoveLogSw.ElapsedMilliseconds >= 2000)
                                {
                                    _questNpcMoveLogSw.Restart();
                                    Log.InfoFormat("[TownQuestTask] Moving to Desert Map at {0} (dist={1:F1})...",
                                        desertMap.Position, desertMap.Distance);
                                }
                                PlayerMoverManager.Current?.MoveTowards(desertMap.Position);
                                await Coroutine.Sleep(50);
                                return true;
                            }

                            if (LoopWatchdog.RecordAction("DesertMap", act2Target?.AreaId ?? "G2_town", maxRepeats: 4, windowSeconds: 15.0))
                                return true;

                            Log.Info("[TownQuestTask] Interacting with Desert Map to drive Ardura Caravan...");
                            await Coroutines.InteractWith(desertMap, false);
                            for (int w = 0; w < 10 && !LokiPoe.InGameState.WorldUi.IsOpened; w++)
                                await Coroutine.Sleep(100);
                            return true;
                        }

                        var desertMapHintPos = new Vector2i(567, 253);
                        if (myPos.Distance(desertMapHintPos) > 20)
                        {
                            Log.InfoFormat("[TownQuestTask] Desert Map out of perception range; moving toward Caravan bridge {0} (dist={1:F1})...",
                                desertMapHintPos, myPos.Distance(desertMapHintPos));
                            PlayerMoverManager.Current?.MoveTowards(desertMapHintPos);
                            await Coroutine.Sleep(50);
                            return true;
                        }
                    }
                    else
                    {
                        string targetMarker = null;
                        string tgtId = act2Target?.AreaId ?? "";
                        bool isSandstormGoal = tgtId.Equals("G2_town", StringComparison.OrdinalIgnoreCase) && needHornAtSandstorm;
                        if (isSandstormGoal)
                        {
                            targetMarker = "G2_town_marker_lockedgates";
                        }
                        else if (tgtId.StartsWith("G2_12", StringComparison.OrdinalIgnoreCase))
                            targetMarker = "G2_town_marker_dreadnought";
                        else if (tgtId.StartsWith("G2_8", StringComparison.OrdinalIgnoreCase) ||
                                 tgtId.StartsWith("G2_9", StringComparison.OrdinalIgnoreCase))
                            targetMarker = "G2_town_marker_spires";
                        else if (tgtId.StartsWith("G2_6", StringComparison.OrdinalIgnoreCase) ||
                                 tgtId.StartsWith("G2_7", StringComparison.OrdinalIgnoreCase))
                            targetMarker = "G2_town_marker_titans";
                        else if (tgtId.StartsWith("G2_5", StringComparison.OrdinalIgnoreCase))
                            targetMarker = "G2_town_marker_badlands";
                        else if (tgtId.StartsWith("G2_4", StringComparison.OrdinalIgnoreCase))
                            targetMarker = "G2_town_marker_keth";
                        else if (tgtId.StartsWith("G2_3", StringComparison.OrdinalIgnoreCase))
                            targetMarker = "G2_town_marker_gates";
                        else if (tgtId.StartsWith("G2_10", StringComparison.OrdinalIgnoreCase))
                            targetMarker = "G2_town_marker_quarry";

                        string[] preferredMarkers = new[]
                        {
                            "G2_town_marker_dreadnought",
                            "G2_town_marker_spires",
                            "G2_town_marker_titans",
                            "G2_town_marker_badlands",
                            "G2_town_marker_keth",
                            "G2_town_marker_gates",
                            "G2_town_marker_quarry"
                        };

                        var allCaravanWps = LokiPoe.InGameState.WorldUi.CaravanWaypoints?.ToList();
                        if (allCaravanWps != null)
                        {
                            Log.InfoFormat("[TownQuestTask] CaravanWaypoints ({0}): {1}",
                                allCaravanWps.Count,
                                string.Join(", ", allCaravanWps.Select(w => $"{w.AreaId}(vis={w.IsVisible},valid={w.IsValid})")));

                            // Generalized already-parked check: if targetMarker is valid but hidden (vis=False) while another G2_town_marker_* is visible,
                            // the Caravan is ALREADY parked at targetMarker! Close WorldUi and take the Caravan exit instead of re-driving elsewhere.
                            bool alreadyParkedAtTarget = !string.IsNullOrEmpty(targetMarker) &&
                                allCaravanWps.Any(w => w != null && w.IsValid && !w.IsVisible &&
                                    string.Equals(w.AreaId, targetMarker, StringComparison.OrdinalIgnoreCase)) &&
                                allCaravanWps.Any(w => w != null && w.IsValid && w.IsVisible &&
                                    !string.IsNullOrEmpty(w.AreaId) &&
                                    w.AreaId.StartsWith("G2_town_marker_", StringComparison.OrdinalIgnoreCase) &&
                                    !w.AreaId.Equals("G2_town_marker0", StringComparison.OrdinalIgnoreCase) &&
                                    !w.AreaId.Equals("G2_town_marker_lockedgates", StringComparison.OrdinalIgnoreCase));

                            if (alreadyParkedAtTarget)
                            {
                                _caravanParkedMarker = targetMarker;
                                _caravanParkedSw.Restart();
                                Log.InfoFormat("[TownQuestTask] Caravan is already parked at '{0}'! Closing WorldUi to take Caravan exit.", targetMarker);
                                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.WorldUi.IsOpened, 300, 1, "TownQuestTask.CaravanAlreadyParked");
                                return true;
                            }
                        }

                        var visibleMarkers = allCaravanWps
                            ?.Where(w => w != null && w.IsValid && w.IsVisible &&
                                         !string.IsNullOrEmpty(w.AreaId) &&
                                         w.AreaId.StartsWith("G2_town_marker_", StringComparison.OrdinalIgnoreCase) &&
                                         !w.AreaId.Equals("G2_town_marker0", StringComparison.OrdinalIgnoreCase) &&
                                         (isSandstormGoal || !w.AreaId.Equals("G2_town_marker_lockedgates", StringComparison.OrdinalIgnoreCase)))
                            .ToList();

                        LokiPoe.InGameState.WorldUi.WaypointDataWrapper chosenMarker = null;
                        if (visibleMarkers != null && visibleMarkers.Count > 0)
                        {
                            if (!string.IsNullOrEmpty(targetMarker))
                            {
                                chosenMarker = visibleMarkers.FirstOrDefault(m =>
                                    string.Equals(m.AreaId, targetMarker, StringComparison.OrdinalIgnoreCase));
                            }

                            if (chosenMarker == null && isSandstormGoal)
                            {
                                chosenMarker = visibleMarkers.FirstOrDefault(m =>
                                    string.Equals(m.AreaId, "G2_town_marker_gates", StringComparison.OrdinalIgnoreCase) ||
                                    m.AreaId.Contains("gate", StringComparison.OrdinalIgnoreCase) ||
                                    m.AreaId.Contains("storm", StringComparison.OrdinalIgnoreCase));
                            }

                            // Never fall back to unrelated markers (e.g. G2_town_marker_spires) when a specific targetMarker (e.g. G2_town_marker_dreadnought) was requested
                            if (chosenMarker == null && string.IsNullOrEmpty(targetMarker))
                            {
                                foreach (string pref in preferredMarkers)
                                {
                                    chosenMarker = visibleMarkers.FirstOrDefault(m =>
                                        string.Equals(m.AreaId, pref, StringComparison.OrdinalIgnoreCase));
                                    if (chosenMarker != null) break;
                                }
                                chosenMarker ??= visibleMarkers.FirstOrDefault();
                            }
                        }

                        if (chosenMarker != null)
                        {
                            if (LoopWatchdog.RecordAction("CaravanMarker", chosenMarker.AreaId, maxRepeats: 3, windowSeconds: 20.0))
                            {
                                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.WorldUi.IsOpened, 300, 1, "TownQuestTask.CaravanWatchdog");
                                return true;
                            }

                            Log.InfoFormat("[TownQuestTask] Selecting Caravan destination '{0}' on TRAVEL map (Click={1}, target={2})...",
                                chosenMarker.AreaId, chosenMarker.ClickLocation, tgtId);
                            var res = LokiPoe.InGameState.WorldUi.TakeWaypoint(chosenMarker.AreaId, false, 2, true);
                            Log.InfoFormat("[TownQuestTask] TRAVEL TakeWaypoint({0}) -> {1}", chosenMarker.AreaId, res);
                            if (res.ToString().Equals("None", StringComparison.OrdinalIgnoreCase))
                            {
                                _caravanParkedMarker = chosenMarker.AreaId;
                                _caravanParkedSw.Restart();
                            }
                            else if (LokiPoe.InGameState.WorldUi.IsOpened &&
                                chosenMarker.ClickLocation != Vector2i.Zero)
                            {
                                // P0.1: Use 2D screen cursor positioning (SetMousePosition) + explicit (X, Y) click on Caravan Desert Map pin!
                                MouseManager.SetMousePosition(chosenMarker.ClickLocation, false);
                                await Coroutine.Sleep(80);
                                MouseManager.ClickLMB(chosenMarker.ClickLocation.X, chosenMarker.ClickLocation.Y);
                                _caravanParkedMarker = chosenMarker.AreaId;
                                _caravanParkedSw.Restart();
                            }
                            await Coroutine.Sleep(500);
                            await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.WorldUi.IsOpened, 350, 1, "TownQuestTask.PostCaravanTakeWp");
                            return true;
                        }
                    }
                }

                // Act 3 Ziggurat Encampment (G3_town): support all forward exits (Jungle Ruins, Drowned City, Temple of Kopec, Utzaal/Gateway)
                bool targetWpAlreadyUnlocked = act2Target != null &&
                    !string.IsNullOrEmpty(act2Target.AreaId) &&
                    LokiPoe.InstanceInfo.AvailableWaypoints?.ContainsKey(act2Target.AreaId) == true &&
                    !string.Equals(act2Target.AreaId, "G3_town", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(act2Target.AreaId, "G3_1", StringComparison.OrdinalIgnoreCase);
                bool wantsTimePortalForG3 = act2Target != null &&
                    (string.Equals(act2Target.AreaId, "G3_14", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(act2Target.AreaId, "G3_16", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(act2Target.AreaId, "G3_17", StringComparison.OrdinalIgnoreCase) ||
                     (act2Target.AreaName ?? string.Empty).Contains("Utzaal", StringComparison.OrdinalIgnoreCase) ||
                     (act2Target.Act >= 4 && myPos.X < 1500 && LokiPoe.ObjectManager.Waypoint == null));
                bool allowPresentZigguratGatewayForCrossActWp = act2Target != null && act2Target.Act >= 4 && myPos.X < 1500 && LokiPoe.ObjectManager.Waypoint == null;
                if (string.Equals(area.Id, "G3_town", StringComparison.OrdinalIgnoreCase) &&
                    (allowFallbackTownFootExit || allowPresentZigguratGatewayForCrossActWp) &&
                    (!targetWpAlreadyUnlocked || (myPos.X < 1500 && wantsTimePortalForG3)))
                {
                    bool wantsTimePortal = wantsTimePortalForG3;

                    // If the Time Portal (Gateway) exists in G3_town but is NOT targetable yet, Temple of Kopec (G3_12) must be cleared first!
                    var timePortalObj = LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                        .FirstOrDefault(t => t != null && t.IsValid &&
                            ((t.Name ?? string.Empty).Contains("Gateway", StringComparison.OrdinalIgnoreCase) ||
                             (t.Metadata ?? string.Empty).Contains("TimePortal", StringComparison.OrdinalIgnoreCase)));
                    uint curTownHash = LokiPoe.LocalData.AreaHash;
                    if (timePortalObj != null && timePortalObj.IsTargetable)
                        _g3TimePortalLockedHash = 0;
                    else if (timePortalObj != null && timePortalObj.Distance <= 250f && !timePortalObj.IsTargetable)
                        _g3TimePortalLockedHash = curTownHash;
                    bool timePortalLocked = _g3TimePortalLockedHash == curTownHash &&
                        LokiPoe.InstanceInfo.AvailableWaypoints?.ContainsKey("G3_14") != true;
                    if (wantsTimePortal && timePortalLocked)
                        wantsTimePortal = false;

                    bool inPastZiggurat = myPos.X > 1500;
                    var townExit = LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                        .Where(t => t != null && t.IsValid && t.IsTargetable &&
                                    !string.Equals(t.Name, "Sandswept Marsh", StringComparison.OrdinalIgnoreCase) &&
                                    !(t.Name ?? string.Empty).Contains("Hideout", StringComparison.OrdinalIgnoreCase) &&
                                    (inPastZiggurat
                                        ? ((t.Name ?? string.Empty).Contains("Utzaal", StringComparison.OrdinalIgnoreCase) &&
                                           !(t.Metadata ?? string.Empty).Contains("TimePortalPast", StringComparison.OrdinalIgnoreCase))
                                        : (wantsTimePortal
                                            ? ((t.Name ?? string.Empty).Contains("Gateway", StringComparison.OrdinalIgnoreCase) ||
                                               (t.Name ?? string.Empty).Contains("Time Portal", StringComparison.OrdinalIgnoreCase) ||
                                               (t.Name ?? string.Empty).Contains("Utzaal", StringComparison.OrdinalIgnoreCase))
                                            : !(t.Name ?? string.Empty).Contains("Gateway", StringComparison.OrdinalIgnoreCase))) &&
                                    ((timePortalLocked && wantsTimePortalForG3)
                                        ? (t.Name ?? string.Empty).Contains("Kopec", StringComparison.OrdinalIgnoreCase)
                                        : (inPastZiggurat || !Poe2CampaignSpeedrunRouter.IsAreaBehindSpeedrunTarget(t.Name))))
                        .OrderByDescending(t =>
                            (act2Target != null && !string.IsNullOrEmpty(act2Target.AreaName) &&
                             (t.Name ?? string.Empty).Contains(act2Target.AreaName, StringComparison.OrdinalIgnoreCase)) ||
                            (wantsTimePortal &&
                             ((t.Name ?? string.Empty).Contains("Gateway", StringComparison.OrdinalIgnoreCase) ||
                              (t.Name ?? string.Empty).Contains("Time Portal", StringComparison.OrdinalIgnoreCase))))
                        .ThenByDescending(t => string.Equals(t.Name, "Jungle Ruins", StringComparison.OrdinalIgnoreCase))
                        .ThenBy(t => t.Distance)
                        .FirstOrDefault();

                    if (townExit != null)
                    {
                        await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.WorldUi.IsOpened, 250, 1, "TownQuestTask.G3Exit");

                        if (myPos.Distance(townExit.Position) > 16f)
                        {
                            if (!_townFastTravelLogSw.IsRunning || _townFastTravelLogSw.ElapsedMilliseconds >= 4000)
                            {
                                _townFastTravelLogSw.Restart();
                                Log.InfoFormat("[TownQuestTask] Moving to Ziggurat Encampment exit '{0}' at {1} (dist={2:F1})...",
                                    townExit.Name, townExit.Position, townExit.Distance);
                            }
                            PlayerMoverManager.Current?.MoveTowards(townExit.Position);
                            await Coroutine.Sleep(50);
                            return true;
                        }

                        Log.InfoFormat("[TownQuestTask] Taking Ziggurat Encampment exit '{0}'...", townExit.Name);
                        bool interacted = await Coroutines.InteractWith(townExit, false);
                        if ((!interacted || !townExit.IsHighlightable) && townExit.IsValid)
                        {
                            var rc = townExit.Components?.RenderComponent;
                            float tx, ty, tz;
                            if (rc != null && rc.InteractCenterWorld != Vector3.Zero)
                            {
                                tx = rc.InteractCenterWorld.X;
                                ty = rc.InteractCenterWorld.Y;
                                tz = rc.InteractCenterWorld.Z + 40f;
                            }
                            else
                            {
                                tx = townExit.Position.X * 10.869565f;
                                ty = townExit.Position.Y * 10.869565f;
                                tz = LokiPoe.ClientFunctions.GetHeightAt(townExit.Position.X, townExit.Position.Y) + 50f;
                            }
                            LokiPoe.ClientFunctions.WorldToScreen(tx, ty, tz, out int sx, out int sy);
                            if (sx > 0 && sy > 0)
                            {
                                Log.InfoFormat("[TownQuestTask] Direct-clicking '{0}' at screen ({1}, {2}) (Highlightable={3})...",
                                    townExit.Name, sx, sy, townExit.IsHighlightable);
                                MouseManager.SetMousePosition(new Vector2i(sx, sy), false);
                                await Coroutine.Sleep(90);
                                MouseManager.ClickLMB(sx, sy);
                            }
                        }
                        await Coroutine.Sleep(800);
                        return true;
                    }

                    bool targetIsJungleOrEarly = act2Target == null ||
                        string.Equals(act2Target.AreaId, "G3_3", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(act2Target.AreaId, "G3_2_1", StringComparison.OrdinalIgnoreCase) ||
                        (act2Target.AreaName ?? string.Empty).Contains("Jungle", StringComparison.OrdinalIgnoreCase);
                    var g3ExitHint = inPastZiggurat ? new Vector2i(2363, 350)
                        : targetIsJungleOrEarly ? new Vector2i(507, 996)
                        : (wantsTimePortal ? new Vector2i(424, 862) : new Vector2i(470, 277));
                    if (myPos.Distance(g3ExitHint) > 30f && ExilePather.PathExistsBetween(myPos, g3ExitHint))
                    {
                        if (!_townFastTravelLogSw.IsRunning || _townFastTravelLogSw.ElapsedMilliseconds >= 4000)
                        {
                            _townFastTravelLogSw.Restart();
                            Log.InfoFormat("[TownQuestTask] Ziggurat Encampment exit out of perception range; moving toward {0} (dist={1:F1})...",
                                g3ExitHint, myPos.Distance(g3ExitHint));
                        }
                        PlayerMoverManager.Current?.MoveTowards(g3ExitHint);
                        await Coroutine.Sleep(50);
                        return true;
                    }
                }

                // Act 6 All That Remains (G6_town) -> Corrupted Expanse (G6_1)
                if (string.Equals(area.Id, "G6_town", StringComparison.OrdinalIgnoreCase) &&
                    !targetWpAlreadyUnlocked)
                {
                    var g6Exit = LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                        .Where(t => t != null && t.IsValid && t.IsTargetable &&
                                    ((t.Name ?? string.Empty).Contains("Corrupted Expanse", StringComparison.OrdinalIgnoreCase) ||
                                     string.Equals(t.Destination?.Id, "G6_1", StringComparison.OrdinalIgnoreCase)))
                        .OrderBy(t => t.Distance)
                        .FirstOrDefault();

                    if (g6Exit != null)
                    {
                        await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.WorldUi.IsOpened, 250, 1, "TownQuestTask.G6Exit");
                        if (myPos.Distance(g6Exit.Position) > 16f)
                        {
                            if (!_townFastTravelLogSw.IsRunning || _townFastTravelLogSw.ElapsedMilliseconds >= 4000)
                            {
                                _townFastTravelLogSw.Restart();
                                Log.InfoFormat("[TownQuestTask] Moving to All That Remains exit '{0}' at {1} (dist={2:F1})...",
                                    g6Exit.Name, g6Exit.Position, g6Exit.Distance);
                            }
                            PlayerMoverManager.Current?.MoveTowards(g6Exit.Position);
                            await Coroutine.Sleep(50);
                            return true;
                        }

                        Log.InfoFormat("[TownQuestTask] Taking All That Remains exit '{0}'...", g6Exit.Name);
                        bool interacted = await Coroutines.InteractWith(g6Exit, false);
                        if ((!interacted || !g6Exit.IsHighlightable) && g6Exit.IsValid)
                        {
                            var rc = g6Exit.Components?.RenderComponent;
                            float tx, ty, tz;
                            if (rc != null && rc.InteractCenterWorld != Vector3.Zero)
                            {
                                tx = rc.InteractCenterWorld.X;
                                ty = rc.InteractCenterWorld.Y;
                                tz = rc.InteractCenterWorld.Z + 40f;
                            }
                            else
                            {
                                tx = g6Exit.Position.X * 10.869565f;
                                ty = g6Exit.Position.Y * 10.869565f;
                                tz = LokiPoe.ClientFunctions.GetHeightAt(g6Exit.Position.X, g6Exit.Position.Y) + 50f;
                            }
                            LokiPoe.ClientFunctions.WorldToScreen(tx, ty, tz, out int sx, out int sy);
                            if (sx > 0 && sy > 0)
                            {
                                MouseManager.SetMousePosition(new Vector2i(sx, sy), false);
                                await Coroutine.Sleep(90);
                                MouseManager.ClickLMB(sx, sy);
                            }
                        }
                        await Coroutine.Sleep(800);
                        return true;
                    }

                    Vector2i? g6Hint = GetTownExitWalkHint(area.Id, act2Target?.AreaId);
                    if (g6Hint.HasValue)
                    {
                        Vector2i walkDest = ExilePather.IsWalkable(g6Hint.Value)
                            ? g6Hint.Value
                            : ExilePather.FastWalkablePositionFor(g6Hint.Value, 30, true);
                        if (walkDest != Vector2i.Zero && myPos.Distance(walkDest) > 25f && ExilePather.PathExistsBetween(myPos, walkDest))
                        {
                            if (!_townFastTravelLogSw.IsRunning || _townFastTravelLogSw.ElapsedMilliseconds >= 4000)
                            {
                                _townFastTravelLogSw.Restart();
                                Log.InfoFormat("[TownQuestTask] All That Remains exit out of perception range; moving toward {0} (dist={1:F1})...",
                                    walkDest, myPos.Distance(walkDest));
                            }
                            PlayerMoverManager.Current?.MoveTowards(walkDest);
                            await Coroutine.Sleep(50);
                            return true;
                        }
                    }
                }

                // Act 4 Kingsmarch (G4_town): transition, WorldUi open node, or Ship / Makoru / Kanu
                bool hasG4ShipOrIslandQuest = string.Equals(area.Id, "G4_town", StringComparison.OrdinalIgnoreCase) &&
                    ((act2Target != null && act2Target.Act == 4 && !act2Target.IsTown) ||
                     Poe2CampaignSpeedrunRouter.GetActiveQuestTrackerTexts().Any(q =>
                        !q.Contains("Hideout", StringComparison.OrdinalIgnoreCase) &&
                        (q.Contains("Makoru", StringComparison.OrdinalIgnoreCase) ||
                         q.Contains("Kanu", StringComparison.OrdinalIgnoreCase) ||
                         q.Contains("Set Sail", StringComparison.OrdinalIgnoreCase) ||
                         q.Contains("Torn Map", StringComparison.OrdinalIgnoreCase) ||
                         q.Contains("Kedge Bay", StringComparison.OrdinalIgnoreCase) ||
                         q.Contains("Journey's End", StringComparison.OrdinalIgnoreCase) ||
                         q.Contains("Whakapanu", StringComparison.OrdinalIgnoreCase) ||
                         q.Contains("Singing Caverns", StringComparison.OrdinalIgnoreCase) ||
                         q.Contains("Shrike", StringComparison.OrdinalIgnoreCase) ||
                         q.Contains("Abandoned Prison", StringComparison.OrdinalIgnoreCase) ||
                         q.Contains("Solitary Confinement", StringComparison.OrdinalIgnoreCase) ||
                         q.Contains("The Prisoner", StringComparison.OrdinalIgnoreCase) ||
                         q.Contains("Isle of Kin", StringComparison.OrdinalIgnoreCase) ||
                         q.Contains("Volcanic Warrens", StringComparison.OrdinalIgnoreCase) ||
                         q.Contains("Blind Beast", StringComparison.OrdinalIgnoreCase) ||
                         q.Contains("Krutog", StringComparison.OrdinalIgnoreCase) ||
                         q.Contains("Hinekora", StringComparison.OrdinalIgnoreCase) ||
                         q.Contains("Halls of the Dead", StringComparison.OrdinalIgnoreCase) ||
                         q.Contains("Trial of the Ancestors", StringComparison.OrdinalIgnoreCase) ||
                         q.Contains("Arastas", StringComparison.OrdinalIgnoreCase) ||
                         q.Contains("Excavation", StringComparison.OrdinalIgnoreCase) ||
                         q.Contains("Ngakanu", StringComparison.OrdinalIgnoreCase) ||
                         q.Contains("Heart of the Tribe", StringComparison.OrdinalIgnoreCase) ||
                         q.Contains("Tavakai", StringComparison.OrdinalIgnoreCase))));
                bool g4TargetUnlockedOnWp = act2Target != null && !act2Target.IsTown &&
                    ((Poe2CampaignSpeedrunRouter.GetAvailableWaypointAreaIds().Contains(act2Target.AreaId) &&
                      !Poe2CampaignSpeedrunRouter.IsWaypointUnreached(act2Target.AreaId)) ||
                     (wpMatchesTargetOrParent && !string.IsNullOrEmpty(act2Wp) &&
                      !string.Equals(act2Wp, area.Id, StringComparison.OrdinalIgnoreCase) &&
                      !Poe2CampaignSpeedrunRouter.IsWaypointUnreached(act2Wp)));
                if (string.Equals(area.Id, "G4_town", StringComparison.OrdinalIgnoreCase) &&
                    !g4TargetUnlockedOnWp &&
                    (allowFallbackTownFootExit || hasG4ShipOrIslandQuest))
                {
                    var g4Exit = LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                        .Where(t => t != null && t.IsValid && t.IsTargetable &&
                                    !(t.Name ?? string.Empty).Contains("Ziggurat Encampment", StringComparison.OrdinalIgnoreCase) &&
                                    !(t.Name ?? string.Empty).Contains("Hideout", StringComparison.OrdinalIgnoreCase) &&
                                    !Poe2CampaignSpeedrunRouter.IsAreaBehindSpeedrunTarget(t.Name))
                        .OrderByDescending(t => act2Target != null && !string.IsNullOrEmpty(act2Target.AreaName) &&
                                                (t.Name ?? string.Empty).Contains(act2Target.AreaName, StringComparison.OrdinalIgnoreCase))
                        .ThenBy(t => t.Distance)
                        .FirstOrDefault();

                    if (g4Exit != null)
                    {
                        await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.WorldUi.IsOpened, 250, 1, "TownQuestTask.G4Exit");
                        if (myPos.Distance(g4Exit.Position) > 16f)
                        {
                            PlayerMoverManager.Current?.MoveTowards(g4Exit.Position);
                            await Coroutine.Sleep(50);
                            return true;
                        }
                        Log.InfoFormat("[TownQuestTask] Taking Kingsmarch exit '{0}'...", g4Exit.Name);
                        await Coroutines.InteractWith(g4Exit, false);
                        await Coroutine.Sleep(800);
                        return true;
                    }

                    if (LokiPoe.InGameState.WorldUi.IsOpened)
                    {
                        // On Makoru's "Set Sail" Charter Map, ONLY select canonical coastal landing island AreaIds
                        // (never bonus sub-pins like G4_5_1Armoury and never un-charterable interior dungeons like G4_2_2 / G4_5_2).
                        string targetChainRoot = act2Target != null ? Poe2CampaignSpeedrunRouter.GetAct4IslandChainRoot(act2Target.AreaId) : null;
                        var shipWp = (act2Target != null && !act2Target.IsTown)
                            ? LokiPoe.InGameState.WorldUi.Waypoints
                                ?.Where(w => w != null && w.IsValid && w.IsVisible &&
                                    Poe2CampaignSpeedrunRouter.IsValidAct4CharterLandingAreaId(w.AreaId) &&
                                    (string.Equals(w.AreaId, act2Target.AreaId, StringComparison.OrdinalIgnoreCase) ||
                                     (!string.IsNullOrEmpty(targetChainRoot) &&
                                      string.Equals(Poe2CampaignSpeedrunRouter.GetAct4IslandChainRoot(w.AreaId), targetChainRoot, StringComparison.OrdinalIgnoreCase))))
                                .OrderByDescending(w => string.Equals(w.AreaId, targetChainRoot, StringComparison.OrdinalIgnoreCase))
                                .ThenByDescending(w => string.Equals(w.AreaId, act2Target.AreaId, StringComparison.OrdinalIgnoreCase))
                                .FirstOrDefault()
                            : null;
                        if (shipWp == null)
                        {
                            var g4QuestTexts = Poe2CampaignSpeedrunRouter.GetActiveQuestTrackerTexts();
                            var g4AvailWps = Poe2CampaignSpeedrunRouter.GetAvailableWaypointAreaIds();
                            bool rushIslands = ForbiddenRitesSettings.Instance.RushObjectives;
                            shipWp = LokiPoe.InGameState.WorldUi.Waypoints
                                ?.Where(w =>
                                {
                                    if (w == null || !w.IsValid || !w.IsVisible) return false;
                                    string wid = w.AreaId ?? string.Empty;
                                    if (!Poe2CampaignSpeedrunRouter.IsValidAct4CharterLandingAreaId(wid))
                                        return false;
                                    if (rushIslands && string.Equals(wid, "G4_13", StringComparison.OrdinalIgnoreCase))
                                        return false;
                                    if (Poe2CampaignSpeedrunRouter.IsAct4IslandChainComplete(wid, g4AvailWps, g4QuestTexts))
                                        return false;
                                    return true;
                                })
                                .OrderBy(w =>
                                {
                                    string wid = w.AreaId ?? string.Empty;
                                    string cRoot = Poe2CampaignSpeedrunRouter.GetAct4IslandChainRoot(wid);
                                    var routeNode = Poe2CampaignSpeedrunRouter.Act4Route.FirstOrDefault(n =>
                                        string.Equals(n.AreaId, wid, StringComparison.OrdinalIgnoreCase) ||
                                        (!string.IsNullOrEmpty(cRoot) && string.Equals(n.AreaId, cRoot, StringComparison.OrdinalIgnoreCase)));
                                    return routeNode?.StepIndex ?? 999;
                                })
                                .ThenBy(w => w.AreaId)
                                .FirstOrDefault();
                        }
                        if (shipWp != null && !LoopWatchdog.RecordAction("KingsmarchWorldUiWp", shipWp.AreaId ?? act2Target?.AreaId ?? "G4_town", 5, 25.0))
                        {
                            uint preShipHash = LokiPoe.LocalData.AreaHash;
                            Log.InfoFormat("[TownQuestTask] Taking Kingsmarch WorldUi node '{0}' ({1}, Click={2})...",
                                shipWp.WorldArea?.Name ?? shipWp.AreaId, shipWp.AreaId, shipWp.ClickLocation);
                            var res = LokiPoe.InGameState.WorldUi.TakeWaypoint(shipWp.AreaId, false, 4, true);
                            Log.InfoFormat("[TownQuestTask] Kingsmarch TakeWaypoint({0}) -> {1}", shipWp.AreaId, res);
                            if (LokiPoe.InGameState.WorldUi.IsOpened &&
                                LokiPoe.LocalData.AreaHash == preShipHash &&
                                shipWp.ClickLocation != Vector2i.Zero)
                            {
                                // P0.1: Pass explicit (X, Y) screen coordinates to Charter Map pin click!
                                MouseManager.SetMousePosition(shipWp.ClickLocation, false);
                                await Coroutine.Sleep(90);
                                MouseManager.ClickLMB(shipWp.ClickLocation.X, shipWp.ClickLocation.Y);
                            }
                            await Coroutine.Sleep(1200);
                            if (LokiPoe.InGameState.WorldUi.IsOpened)
                                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.WorldUi.IsOpened, 250, 1, "TownQuestTask.G4PostWorldUi");
                            return true;
                        }
                        if (shipWp == null)
                        {
                            var visIds = LokiPoe.InGameState.WorldUi.Waypoints?
                                .Where(w => w != null && w.IsValid && w.IsVisible)
                                .Select(w => w.AreaId)
                                .ToList() ?? new List<string>();
                            Log.WarnFormat("[TownQuestTask] Kingsmarch WorldUi had no matching destination for '{0}' (visible=[{1}]); closing WorldUi.",
                                act2Target?.AreaId ?? "null", string.Join(", ", visIds));
                            if (act2Target != null && !string.IsNullOrEmpty(act2Target.AreaId))
                            {
                                string cRoot = Poe2CampaignSpeedrunRouter.GetAct4IslandChainRoot(act2Target.AreaId);
                                if (!string.IsNullOrEmpty(cRoot))
                                    Poe2CampaignSpeedrunRouter.MarkAct4IslandChainCompleted(cRoot);
                            }
                            await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.WorldUi.IsOpened, 250, 1, "TownQuestTask.G4NoDestWorldUi");
                            return true;
                        }
                    }

                    var shipInteractable = LokiPoe.ObjectManager.Objects
                        .Where(o => o != null && o.IsValid && o.IsTargetable &&
                                    (((o.Name ?? string.Empty).Contains("Set Sail", StringComparison.OrdinalIgnoreCase)) ||
                                     ((o.Metadata ?? string.Empty).Contains("shiphelm", StringComparison.OrdinalIgnoreCase)) ||
                                     (o is Npc &&
                                      ((o.Name ?? string.Empty).Contains("Makoru", StringComparison.OrdinalIgnoreCase) ||
                                       (o.Name ?? string.Empty).Contains("Kanu", StringComparison.OrdinalIgnoreCase)))))
                        .Where(o =>
                        {
                            Vector2i walkPos = ExilePather.IsWalkable(o.Position)
                                ? o.Position
                                : ExilePather.FastWalkablePositionFor(o.Position, 20, true);
                            return IsKingsmarchShipInteractablePathReachable(
                                walkPos != Vector2i.Zero,
                                walkPos != Vector2i.Zero ? ExilePather.PathDistance(myPos, walkPos) : float.MaxValue);
                        })
                        .OrderByDescending(o => o.IsHighlightable ? 1 : 0)
                        .ThenByDescending(o => (o.Name ?? string.Empty).Contains("Makoru", StringComparison.OrdinalIgnoreCase))
                        .ThenByDescending(o => (o.Name ?? string.Empty).Contains("Kanu", StringComparison.OrdinalIgnoreCase))
                        .ThenBy(o => o.Distance)
                        .FirstOrDefault();

                    if (shipInteractable != null)
                    {
                        await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.WorldUi.IsOpened, 250, 1, "TownQuestTask.G4Ship");
                        if (myPos.Distance(shipInteractable.Position) > 16f)
                        {
                            PlayerMoverManager.Current?.MoveTowards(shipInteractable.Position);
                            await Coroutine.Sleep(50);
                            return true;
                        }
                        if (!LoopWatchdog.RecordAction("KingsmarchShip", act2Target?.AreaId ?? "G4_town", maxRepeats: 6, windowSeconds: 25.0))
                        {
                            Log.InfoFormat("[TownQuestTask] Interacting with Kingsmarch ship/travel NPC '{0}'...", shipInteractable.Name);
                            bool interacted = await Coroutines.InteractWith(shipInteractable, false);
                            if (!interacted && !LokiPoe.InGameState.WorldUi.IsOpened && !LokiPoe.InGameState.NpcDialogUi.IsOpened)
                            {
                                // If Set Sail (ShipHelm) cannot be highlighted, check if Rhodri/Makoru/Kanu is nearby with a quest icon first
                                var dockNpc = LokiPoe.ObjectManager.GetObjectsByType<Npc>()
                                    .Where(n => n != null && n.IsValid && n.IsTargetable && n.Distance <= 35f &&
                                                ((n.Name ?? string.Empty).Contains("Rhodri", StringComparison.OrdinalIgnoreCase) ||
                                                 (n.Name ?? string.Empty).Contains("Makoru", StringComparison.OrdinalIgnoreCase) ||
                                                 (n.Name ?? string.Empty).Contains("Kanu", StringComparison.OrdinalIgnoreCase)))
                                    .OrderByDescending(n => n.HasNpcFloatingIcon ? 1 : 0)
                                    .ThenBy(n => n.Distance)
                                    .FirstOrDefault();
                                if (dockNpc != null && dockNpc.Id != shipInteractable.Id)
                                {
                                    Log.InfoFormat("[TownQuestTask] ShipHelm highlight failed; interacting with nearby dock NPC '{0}' (dist={1:F1})...",
                                        dockNpc.Name, dockNpc.Distance);
                                    interacted = await Coroutines.InteractWith(dockNpc, false);
                                }
                            }
                            if (!interacted && !LokiPoe.InGameState.WorldUi.IsOpened && !LokiPoe.InGameState.NpcDialogUi.IsOpened)
                            {
                                var rc = shipInteractable.Components?.RenderComponent;
                                float tx, ty, tz;
                                if (rc != null && rc.InteractCenterWorld != Vector3.Zero)
                                {
                                    tx = rc.InteractCenterWorld.X;
                                    ty = rc.InteractCenterWorld.Y;
                                    tz = rc.InteractCenterWorld.Z;
                                }
                                else
                                {
                                    tx = shipInteractable.Position.X * 10.869565f;
                                    ty = shipInteractable.Position.Y * 10.869565f;
                                    tz = LokiPoe.ClientFunctions.GetHeightAt(shipInteractable.Position.X, shipInteractable.Position.Y) + 50f;
                                }
                                LokiPoe.ClientFunctions.WorldToScreen(tx, ty, tz, out int sx, out int sy);
                                if (sx > 10 && sy > 10)
                                {
                                    Log.InfoFormat("[TownQuestTask] Direct-clicking '{0}' at screen ({1}, {2})...", shipInteractable.Name, sx, sy);
                                    MouseManager.SetMousePosition(new Vector2i(sx, sy), false);
                                    await Coroutine.Sleep(90);
                                    MouseManager.ClickLMB(sx, sy);
                                }
                            }
                            await Coroutine.Sleep(600);
                            return true;
                        }
                    }
                    else
                    {
                        var dockShipPos = ExilePather.FastWalkablePositionFor(new Vector2i(1034, 1392), 30, true);
                        if (dockShipPos != Vector2i.Zero && myPos.Distance(dockShipPos) > 25f && ExilePather.PathExistsBetween(myPos, dockShipPos))
                        {
                            PlayerMoverManager.Current?.MoveTowards(dockShipPos);
                            await Coroutine.Sleep(50);
                            return true;
                        }
                    }
                }

                // PoE2 1.0.0 Acts 5-6 Towns & post-Kingsmarch (G4_town) config-driven exit handler
                bool inAct5Or6TownHook = !Poe2CampaignSpeedrunRouter.EnableLegacyInterludeRoutes &&
                    (Poe2CampaignSpeedrunRouter.IsConfiguredAct5Or6Town(area.Id) ||
                     (area.Act >= 5 && area.IsTown && !Poe2CampaignSpeedrunRouter.IsLegacyInterludeAreaId(area.Id)) ||
                     (string.Equals(area.Id, "G4_town", StringComparison.OrdinalIgnoreCase) && act2Target != null && act2Target.Act >= 5));
                if (inAct5Or6TownHook && (allowFallbackTownFootExit || string.Equals(act2Wp, area.Id, StringComparison.OrdinalIgnoreCase)))
                {
                    var act56Exit = LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                        .Where(t => t != null && t.IsValid && t.IsTargetable &&
                                    t.TransitionType != TransitionTypes.Local &&
                                    t.Destination != null &&
                                    !string.IsNullOrEmpty(t.Destination.Id) &&
                                    !string.Equals(t.Destination.Id, "NULL", StringComparison.OrdinalIgnoreCase) &&
                                    !string.Equals(t.Destination.Id, area.Id, StringComparison.OrdinalIgnoreCase) &&
                                    !(t.Name ?? string.Empty).Contains("Hideout", StringComparison.OrdinalIgnoreCase) &&
                                    !(t.Name ?? string.Empty).Contains("Gateway", StringComparison.OrdinalIgnoreCase) &&
                                    !(t.Name ?? string.Empty).Contains("Ziggurat Encampment", StringComparison.OrdinalIgnoreCase) &&
                                    !(t.Name ?? string.Empty).Equals("Stairs", StringComparison.OrdinalIgnoreCase) &&
                                    !(t.Name ?? string.Empty).Equals("Ladder", StringComparison.OrdinalIgnoreCase) &&
                                    !(act2Target != null && act2Target.StepIndex >= 502 &&
                                      (t.Name ?? string.Empty).Contains("Oriath Harbour", StringComparison.OrdinalIgnoreCase)) &&
                                    !Poe2CampaignSpeedrunRouter.IsAreaBehindSpeedrunTarget(t.Name))
                        .OrderByDescending(t => act2Target != null && !string.IsNullOrEmpty(act2Target.AreaName) &&
                                                (t.Name ?? string.Empty).Contains(act2Target.AreaName, StringComparison.OrdinalIgnoreCase))
                        .ThenByDescending(t => (t.Name ?? string.Empty).Contains("Slums of Theopolis", StringComparison.OrdinalIgnoreCase))
                        .ThenBy(t => t.Distance)
                        .FirstOrDefault();

                    if (act56Exit != null)
                    {
                        await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.WorldUi.IsOpened, 250, 1, "TownQuestTask.Act56Exit");
                        if (myPos.Distance(act56Exit.Position) > 16f)
                        {
                            PlayerMoverManager.Current?.MoveTowards(act56Exit.Position);
                            await Coroutine.Sleep(50);
                            return true;
                        }
                        Log.InfoFormat("[TownQuestTask] Taking 1.0.0 Acts 5-6 town exit '{0}'...", act56Exit.Name);
                        await Coroutines.InteractWith(act56Exit, false);
                        await Coroutine.Sleep(800);
                        return true;
                    }
                }

                // Interlude Towns (P1_Town The Refuge, P2_Town The Khari Bazaar, P3_Town The Glade):
                // Only active when Poe2CampaignSpeedrunRouter.EnableLegacyInterludeRoutes is explicitly true.
                if (Poe2CampaignSpeedrunRouter.EnableLegacyInterludeRoutes &&
                    (string.Equals(area.Id, "P1_Town", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(area.Id, "P2_Town", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(area.Id, "P3_Town", StringComparison.OrdinalIgnoreCase)))
                {
                    if (allowFallbackTownFootExit || string.Equals(act2Wp, area.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        string primaryExitName =
                            string.Equals(area.Id, "P1_Town", StringComparison.OrdinalIgnoreCase) ? "Scorched Farmlands" :
                            string.Equals(area.Id, "P2_Town", StringComparison.OrdinalIgnoreCase) ? "The Khari Crossing" :
                            "Ashen Forest";

                        var interludeExit = LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                            .Where(t => t != null && t.IsValid && t.IsTargetable &&
                                        !(t.Name ?? string.Empty).Contains("Hideout", StringComparison.OrdinalIgnoreCase) &&
                                        !(t.Name ?? string.Empty).Contains("Gateway", StringComparison.OrdinalIgnoreCase) &&
                                        !(t.Name ?? string.Empty).Contains("Kingsmarch", StringComparison.OrdinalIgnoreCase) &&
                                        !(t.Name ?? string.Empty).Contains("Ziggurat Encampment", StringComparison.OrdinalIgnoreCase) &&
                                        !(t.Name ?? string.Empty).Contains("Sandswept Marsh", StringComparison.OrdinalIgnoreCase))
                            .OrderByDescending(t => act2Target != null && !string.IsNullOrEmpty(act2Target.AreaName) &&
                                                    (t.Name ?? string.Empty).Contains(act2Target.AreaName, StringComparison.OrdinalIgnoreCase))
                            .ThenByDescending(t => (t.Name ?? string.Empty).Contains(primaryExitName, StringComparison.OrdinalIgnoreCase))
                            .ThenBy(t => t.Distance)
                            .FirstOrDefault();

                        if (interludeExit != null)
                        {
                            await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.WorldUi.IsOpened, 250, 1, "TownQuestTask.InterludeExit");
                            if (myPos.Distance(interludeExit.Position) > 16f)
                            {
                                PlayerMoverManager.Current?.MoveTowards(interludeExit.Position);
                                await Coroutine.Sleep(50);
                                return true;
                            }
                            Log.InfoFormat("[TownQuestTask] Taking Interlude town exit '{0}'...", interludeExit.Name);
                            await Coroutines.InteractWith(interludeExit, false);
                            await Coroutine.Sleep(800);
                            return true;
                        }

                        var hubPos = Poe2CampaignSpeedrunRouter.GetTownVendorDefaultPosition(area.Id);
                        if (hubPos != Vector2i.Zero && myPos.Distance(hubPos) > 30f && ExilePather.PathExistsBetween(myPos, hubPos))
                        {
                            PlayerMoverManager.Current?.MoveTowards(hubPos);
                            await Coroutine.Sleep(50);
                            return true;
                        }
                    }
                }

                return false;
            }

            // Inspect active quest tracker text + NPC floating quest icons
            var questTexts = LokiPoe.InGameState.GuiQuestStateUi.QuestStates
                ?.Select(q => $"{q.Title}: {q.Content}")
                .ToList() ?? new List<string>();

            // Act 1 G1_town: in PoE2 1.0.0, 'Finding the Forge' starts from Renly after healing the Hooded One in Clearfell (G1_town)
            bool questWantsRenly = questTexts.Any(t =>
                t.Contains("Blacksmith", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Renly", StringComparison.OrdinalIgnoreCase) ||
                (t.Contains("Finding the Forge", StringComparison.OrdinalIgnoreCase) &&
                 !t.Contains("Ogham Village", StringComparison.OrdinalIgnoreCase) &&
                 !t.Contains("Smithing Tools", StringComparison.OrdinalIgnoreCase)));

            bool clearfellUnlocked = questTexts.Any(t =>
                t.Contains("Travel through Clearfell", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Grelwood", StringComparison.OrdinalIgnoreCase));

            var speedTargetEarly = Poe2CampaignSpeedrunRouter.GetCurrentSpeedrunTarget();
            string earlyWpAreaId = Poe2CampaignSpeedrunRouter.GetBestUnlockedWaypointAreaId(speedTargetEarly);
            bool hasForwardWaypoint = !string.IsNullOrEmpty(earlyWpAreaId) &&
                                      !earlyWpAreaId.Equals("G1_town", StringComparison.OrdinalIgnoreCase);

            var renly = FindActiveTownNpc("Renly");
            var una = FindActiveTownNpc("Una");

            string g1QuestSig = questTexts.Count > 0
                ? string.Join("|", questTexts.OrderBy(t => t, StringComparer.Ordinal))
                : string.Empty;
            long g1NpcCooldownNowMs = _npcNoPendingSw.ElapsedMilliseconds;

            bool renlyOnCooldown = IsNpcOnNoPendingTopicsCooldown("Renly", renly?.HasNpcFloatingIcon ?? false, g1QuestSig, g1NpcCooldownNowMs);
            bool unaOnCooldown = IsNpcOnNoPendingTopicsCooldown("Una", una?.HasNpcFloatingIcon ?? false, g1QuestSig, g1NpcCooldownNowMs);

            bool needRenly = !_visitedRenly && !renlyOnCooldown && (questWantsRenly || (renly != null && renly.HasNpcFloatingIcon) || (!clearfellUnlocked && !hasForwardWaypoint));
            bool needUna = !_visitedUna && !unaOnCooldown && ((una != null && una.HasNpcFloatingIcon) || (!clearfellUnlocked && !hasForwardWaypoint));

            // Step 0: Renly (Blacksmith) â€” only targetable phase entity (Id 22 at {260, 303})
            if (needRenly)
            {
                Vector2i targetPos = renly != null ? renly.Position : RenlyPos;
                if (myPos.Distance(targetPos) > 16)
                {
                    _atTargetSw.Reset();
                    PlayerMoverManager.Current?.MoveTowards(targetPos);
                    await Coroutine.Sleep(50);
                    return true;
                }

                if (LoopWatchdog.RecordAction("G1TownNpc:Renly", targetPos.ToString(), maxRepeats: 3, windowSeconds: 15.0))
                {
                    Log.WarnFormat("[TownQuestTask] Circuit-breaking repeated Renly interaction at {0} (cooldown 60s).", targetPos);
                    NotifyNpcCircuitBreakerCooldown("Renly", g1NpcCooldownNowMs, 60_000L);
                    _visitedRenly = true;
                    _atTargetSw.Reset();
                    return false;
                }

                if (!_atTargetSw.IsRunning)
                    _atTargetSw.Start();

                Log.InfoFormat("[TownQuestTask] At active Renly (pos={0}, HasIcon={1}). Interacting...",
                    targetPos, renly?.HasNpcFloatingIcon ?? false);
                if (renly != null)
                {
                    await Coroutines.InteractWith(renly, false);
                }
                else
                {
                    try { MouseManager.SetMousePos("TownQuestTask.Renly", RenlyPos, false); MouseManager.ClickLMB(0, 0); } catch { }
                }
                await Coroutine.Sleep(400);

                if (LokiPoe.InGameState.NpcDialogUi.IsOpened || _atTargetSw.ElapsedMilliseconds > 6000)
                {
                    Log.InfoFormat("[TownQuestTask] Completed Renly interaction [DialogOpened={0}, AtTargetMs={1}].",
                        LokiPoe.InGameState.NpcDialogUi.IsOpened, _atTargetSw.ElapsedMilliseconds);
                    _visitedRenly = true;
                    _atTargetSw.Reset();
                }
                return true;
            }

            // Step 1: Una (Campfire) â€” only targetable phase entity (Id 10 at {374, 289})
            if (needUna)
            {
                Vector2i targetPos = una != null ? una.Position : UnaPos;
                if (myPos.Distance(targetPos) > 16)
                {
                    _atTargetSw.Reset();
                    PlayerMoverManager.Current?.MoveTowards(targetPos);
                    await Coroutine.Sleep(50);
                    return true;
                }

                if (LoopWatchdog.RecordAction("G1TownNpc:Una", targetPos.ToString(), maxRepeats: 3, windowSeconds: 15.0))
                {
                    Log.WarnFormat("[TownQuestTask] Circuit-breaking repeated Una interaction at {0} (cooldown 60s).", targetPos);
                    NotifyNpcCircuitBreakerCooldown("Una", g1NpcCooldownNowMs, 60_000L);
                    _visitedUna = true;
                    _atTargetSw.Reset();
                    return false;
                }

                if (!_atTargetSw.IsRunning)
                    _atTargetSw.Start();

                Log.InfoFormat("[TownQuestTask] At active Una (pos={0}, HasIcon={1}). Interacting...",
                    targetPos, una?.HasNpcFloatingIcon ?? false);
                if (una != null)
                {
                    await Coroutines.InteractWith(una, false);
                }
                else
                {
                    try { MouseManager.SetMousePos("TownQuestTask.Una", UnaPos, false); MouseManager.ClickLMB(0, 0); } catch { }
                }
                await Coroutine.Sleep(400);

                if (LokiPoe.InGameState.NpcDialogUi.IsOpened || _atTargetSw.ElapsedMilliseconds > 6000)
                {
                    Log.InfoFormat("[TownQuestTask] Completed Una interaction [DialogOpened={0}, AtTargetMs={1}].",
                        LokiPoe.InGameState.NpcDialogUi.IsOpened, _atTargetSw.ElapsedMilliseconds);
                    _visitedUna = true;
                    _atTargetSw.Reset();
                }
                return true;
            }

            // Prevent gate attempts if unengraved gem is present (PoE2 tutorial block)
            if (EngraveUncutGemTask.GetUncutSkillGem() != null)
            {
                Log.Info("[TownQuestTask] Unengraved Uncut Skill Gem detected in inventory. Yielding to EngraveUncutGemTask before gate interaction.");
                return false;
            }

            // Also handle later Act 1 quest NPCs in G1_town (e.g. The Hooded One, Finn, Farrow, Leitis) with floating quest icons
            var g1QuestNpc = LokiPoe.ObjectManager.GetObjectsByType<Npc>()
                .Where(n => n != null && n.IsValid && n.IsTargetable && n.HasNpcFloatingIcon &&
                            !_interactedFloatingNpcIdsThisVisit.Contains(n.Id) &&
                            !IsNpcOnNoPendingTopicsCooldown(n.Name ?? string.Empty, n.HasNpcFloatingIcon, g1QuestSig, g1NpcCooldownNowMs) &&
                            !IsOptionalConquerorsTownNpc(n.Name, n.Metadata) &&
                            !(n.Name ?? string.Empty).Contains("Renly", StringComparison.OrdinalIgnoreCase) &&
                            !(n.Name ?? string.Empty).Contains("Una", StringComparison.OrdinalIgnoreCase))
                .OrderBy(n => n.Distance)
                .FirstOrDefault();
            if (g1QuestNpc != null)
            {
                if (myPos.Distance(g1QuestNpc.Position) > 16)
                {
                    PlayerMoverManager.Current?.MoveTowards(g1QuestNpc.Position);
                    await Coroutine.Sleep(50);
                    return true;
                }
                string g1NpcKey = NormalizeNpcKey(g1QuestNpc.Name ?? string.Empty);
                if (LoopWatchdog.RecordAction($"G1TownNpc:{g1NpcKey}", g1QuestNpc.Position.ToString(), maxRepeats: 3, windowSeconds: 15.0))
                {
                    Log.WarnFormat("[TownQuestTask] Circuit-breaking repeated G1_town quest NPC '{0}' interaction at {1} (cooldown 60s).",
                        g1QuestNpc.Name, g1QuestNpc.Position);
                    NotifyNpcCircuitBreakerCooldown(g1QuestNpc.Name, g1NpcCooldownNowMs, 60_000L);
                    _interactedFloatingNpcIdsThisVisit.Add(g1QuestNpc.Id);
                    return false;
                }
                _interactedFloatingNpcIdsThisVisit.Add(g1QuestNpc.Id);
                Log.InfoFormat("[TownQuestTask] Interacting with G1_town quest NPC '{0}'...", g1QuestNpc.Name);
                await Coroutines.InteractWith(g1QuestNpc, false);
                await Coroutine.Sleep(400);
                return true;
            }

            // Step 2: Query Campaign Speedrun Router for unlocked forward Waypoints!
            var targetNode = Poe2CampaignSpeedrunRouter.GetCurrentSpeedrunTarget();
            string bestWpAreaId = Poe2CampaignSpeedrunRouter.GetBestUnlockedWaypointAreaId(targetNode);

            // If we have an unlocked forward waypoint beyond Clearfell (e.g. G1_4 Grelwood, G1_6 Grim Tangle, G1_7 Cemetery, etc.)
            // Note: do NOT loop TakeWaypoint:G1_2 from G1_town when Clearfell gate is right here in town!
            if (!string.IsNullOrEmpty(bestWpAreaId) &&
                !bestWpAreaId.Equals("G1_town", StringComparison.OrdinalIgnoreCase) &&
                !bestWpAreaId.Equals("G1_2", StringComparison.OrdinalIgnoreCase))
            {
                Log.InfoFormat("[TownQuestTask] Speedrun router selected target '{0}' (WP: {1}). Fast-traveling via Waypoint...",
                    targetNode.AreaName, bestWpAreaId);

                var g1WpStatus = await Poe2CampaignSpeedrunRouter.FastTravelViaTownWaypointWithStatusAsync(bestWpAreaId);
                if (g1WpStatus == Poe2CampaignSpeedrunRouter.WaypointTravelStatus.Succeeded ||
                    g1WpStatus == Poe2CampaignSpeedrunRouter.WaypointTravelStatus.ApproachingOrOpeningUi)
                {
                    if (g1WpStatus == Poe2CampaignSpeedrunRouter.WaypointTravelStatus.Succeeded)
                        Log.InfoFormat("[TownQuestTask] Fast-travel to {0} initiated.", bestWpAreaId);
                    return true;
                }
            }

            // Step 3: Exit to Clearfell gate â€” ONLY if no forward waypoints are unlocked (fresh starter character)
            var gate = LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                .Where(t => t != null && t.IsValid && t.IsTargetable)
                .OrderByDescending(t => t.Name != null && t.Name.Contains("Clearfell", StringComparison.OrdinalIgnoreCase))
                .ThenBy(t => t.Distance)
                .FirstOrDefault();

            Vector2i gateTargetPos = gate != null ? gate.Position : GatePos;
            if (myPos.Distance(gateTargetPos) > 18)
            {
                PlayerMoverManager.Current?.MoveTowards(gateTargetPos);
                await Coroutine.Sleep(50);
                return true;
            }

            _gateTries++;
            Log.InfoFormat("[TownQuestTask] Reached Clearfell gate at {0} (attempt {1}/6). Interacting to exit town...", gateTargetPos, _gateTries);
            if (gate != null)
            {
                await Coroutines.InteractWith(gate, false);
            }
            else
            {
                try { MouseManager.SetMousePos("TownQuestTask.Gate", gateTargetPos, false); MouseManager.ClickLMB(0, 0); } catch { }
            }
            await Coroutine.Sleep(600);

            // If gate interaction failed repeatedly, reset quest flags to re-verify Renly/Una dialogs
            if (_gateTries > 6)
            {
                Log.Warn("[TownQuestTask] Clearfell gate did not transition after 6 attempts. Resetting quest flags to re-verify Renly/Una dialogs.");
                _visitedRenly = false;
                _visitedUna = false;
                _gateTries = 0;
                _atTargetSw.Reset();
            }
            return true;
        }
    }

    // =========================================================================
    // TASK 3: NpcDialogTask â€” Auto-Advance Open NPC Quest Dialogs & Claim Rewards
    // =========================================================================
}
