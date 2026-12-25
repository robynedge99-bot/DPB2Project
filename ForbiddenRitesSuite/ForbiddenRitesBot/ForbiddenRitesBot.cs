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
    public class ForbiddenRitesBot : IBot
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();

        static ForbiddenRitesBot()
        {
            AppDomain.CurrentDomain.AssemblyResolve += (sender, args) =>
            {
                var reqName = new System.Reflection.AssemblyName(args.Name).Name;
                if (reqName == "ForbiddenRitesRoutine")
                {
                    var loaded = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == reqName);
                    if (loaded != null) return loaded;

                    try
                    {
                        string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                        string[] candidatePaths = new[]
                        {
                            Path.Combine(baseDir, "Plugins", "ForbiddenRitesRoutine", "ForbiddenRitesRoutine.dll"),
                            Path.Combine(Directory.GetCurrentDirectory(), "Plugins", "ForbiddenRitesRoutine", "ForbiddenRitesRoutine.dll")
                        };
                        foreach (var path in candidatePaths)
                        {
                            if (File.Exists(path))
                                return System.Reflection.Assembly.LoadFrom(path);
                        }
                    }
                    catch { }
                }
                return null;
            };
        }

        private Coroutine _coroutine;
        private readonly TaskManager _taskManager = new TaskManager();
        private UserControl _gui;
        private uint _lastAreaHash;
        [ThreadStatic]
        private static bool _isHandlingMessage;
        private static uint _patherLoadedAreaHash;
        private static int _patherReloadGeneration;
        public static int PatherReloadGeneration => System.Threading.Volatile.Read(ref _patherReloadGeneration);
        private static readonly object _patherReloadLock = new object();

        public static bool EnsureExilePatherLoadedForCurrentArea(bool force = false)
        {
            if (!BotManager.IsRunning || !LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.StateManager.IsAreaLoadingStateActive)
                return false;

            uint currentHash = LokiPoe.LocalData.AreaHash;
            if (currentHash == 0)
                return false;

            lock (_patherReloadLock)
            {
                bool patherReady = false;
                if (!force && _patherLoadedAreaHash == currentHash)
                {
                    try { ExilePather.IsWalkable(LokiPoe.Me.Position); patherReady = true; } catch { patherReady = false; }
                    if (patherReady)
                        return false;
                }

                ExilePather.Reload(true);
                try { ExilePather.IsWalkable(LokiPoe.Me.Position); patherReady = true; } catch { patherReady = false; }
                if (!patherReady)
                {
                    _patherLoadedAreaHash = 0;
                    AppDomain.CurrentDomain.SetData("ForbiddenRites_ExilePatherAreaHash", null);
                    return false;
                }
                _patherLoadedAreaHash = currentHash;
                System.Threading.Interlocked.Increment(ref _patherReloadGeneration);
                AppDomain.CurrentDomain.SetData("ForbiddenRites_ExilePatherAreaHash", currentHash);
                return true;
            }
        }

        public string Name => "ForbiddenRitesBot";
        public string Description => "Path of Exile 2: Forbidden Rites Campaign & Leveling Bot (Supports Co-Pilot Assist Mode & Full Autonomous Zone Clear).";
        public string Author => "Antigravity";
        public string Version => "1.0.0";

        public JsonSettings Settings => ForbiddenRitesSettings.Instance;
        public UserControl Control => _gui ??= BuildGui();

        public void Initialize()
        {
            Log.Info("[ForbiddenRitesBot] Initialized.");
        }

        public void Deinitialize()
        {
            _gui = null;
        }

        private sealed class PerfTaskWrapper : ITask
        {
            private readonly ITask _inner;
            public PerfTaskWrapper(ITask inner) { _inner = inner; }
            public string Name => _inner.Name;
            public string Description => _inner.Description;
            public string Author => _inner.Author;
            public string Version => _inner.Version;
            public void Start() => _inner.Start();
            public void Tick() => _inner.Tick();
            public void Stop() => _inner.Stop();
            public MessageResult Message(Message message) => _inner.Message(message);
            public async Task<LogicResult> Logic(Logic logic) => await _inner.Logic(logic);
            public async Task<bool> Run()
            {
                var sw = Stopwatch.StartNew();
                bool handled = await _inner.Run();
                sw.Stop();
                if (sw.ElapsedMilliseconds >= 1000)
                {
                    Log.WarnFormat("[PerfWatch] Task '{0}' took {1}ms (handled={2}).",
                        _inner.Name, sw.ElapsedMilliseconds, handled);
                }
                return handled;
            }
        }

        public void Start()
        {
            _taskManager.Reset();
            void AddTimed(ITask task) => _taskManager.Add(new PerfTaskWrapper(task));
            AddTimed(new ResurrectionTask());
            AddTimed(new FlaskAndDefenseTask());
            AddTimed(new TradeSellerTask());
            var opMode = ForbiddenRitesSettings.Instance.BotOperatingMode;
            if (opMode == BotOperatingMode.HideoutTradeOnly)
            {
                AddTimed(new TownVendorAndStashTask());
                Log.Info("[ForbiddenRitesBot] OperatingMode=HideoutTradeOnly (mapping/campaign/combat tasks bypassed).");
            }
            else if (opMode == BotOperatingMode.PartyFollowLeader)
            {
                AddTimed(new AutoAllocatePassivesTask());
                AddTimed(new AutoBindSkillBarTask());
                AddTimed(new EngraveUncutGemTask());
                AddTimed(new NpcDialogTask());
                AddTimed(new AutoIdentifyAndEquipTask());
                AddTimed(new WaypointTaxiTask());
                AddTimed(new PartyFollowTask());
                if (ForbiddenRitesSettings.Instance.EnableCombat)
                {
                    AddTimed(new CombatTask());
                    try
                    {
                        var rtnSettings = ForbiddenRitesSuite.Routine.ForbiddenRitesRoutineSettings.Instance;
                        if (rtnSettings != null)
                        {
                            if (rtnSettings.CombatRange < 90) rtnSettings.CombatRange = 90;
                            if (rtnSettings.MaxCastRange < 68) rtnSettings.MaxCastRange = 68;
                            rtnSettings.SkipIsolatedWhiteStragglersOnXpPace = false;
                            rtnSettings.EnableDotAndDashMapClear = false;
                        }
                    }
                    catch { }
                }
                if (ForbiddenRitesSettings.Instance.FollowLootEnabled)
                    AddTimed(new LootAndInteractTask());
                Log.InfoFormat("[ForbiddenRitesBot] OperatingMode=PartyFollowLeader (Leader='{0}', FollowDist={1}, Combat={2}, Loot={3}, Upgrades=True, Quests=True, TownTasks=Off).",
                    ForbiddenRitesSettings.Instance.PartyLeaderCharacterName,
                    ForbiddenRitesSettings.Instance.FollowDistance,
                    ForbiddenRitesSettings.Instance.EnableCombat,
                    ForbiddenRitesSettings.Instance.FollowLootEnabled);
            }
            else
            {
                AddTimed(new AutoAllocatePassivesTask());
                AddTimed(new AutoBindSkillBarTask());
                AddTimed(new EngraveUncutGemTask());
                AddTimed(new NpcDialogTask());
                AddTimed(new AutoIdentifyAndEquipTask());
                AddTimed(new TownVendorAndStashTask());
                AddTimed(new TeamTaxiClientTask());
                AddTimed(new TownQuestTask());
                AddTimed(new VaalTempleTask());
                AddTimed(new EndgameHubUnlockTask());
                AddTimed(new ConquerorsStrongholdTask());
                AddTimed(new CombatTask());
                AddTimed(new MapDeviceTask());
                AddTimed(new EndgameMapTask());
                AddTimed(new TrialOfChaosTask());
                AddTimed(new SekhemasTrialTask());
                AddTimed(new ExpeditionRuneshapeTask());
                AddTimed(new LootAndInteractTask());
                AddTimed(new ZoneExplorerTask());
            }
            _taskManager.Freeze();

            BotManager.MsBetweenTicks = 30;
            LokiPoe.ProcessHookManager.Enable();
            try
            {
                int lv = (LokiPoe.IsInGame && LokiPoe.Me != null) ? LokiPoe.Me.Level : 0;
                FarmFallbackCoordinator.SyncDedicatedFarmSettings(lv);
            }
            catch
            {
                FarmFallbackCoordinator.SyncDedicatedFarmSettings(0);
            }

            _coroutine = null;

            if (LokiPoe.IsInGame && LokiPoe.Me != null)
            {
                try
                {
                    EnsureExilePatherLoadedForCurrentArea(force: true);
                    _lastAreaHash = LokiPoe.LocalData.AreaHash;
                    BlockedDoorTracker.Clear();
                    BlockedDoorTracker.SyncAreaHash(_lastAreaHash);
                }
                catch (System.IO.InvalidDataException idEx)
                {
                    Log.DebugFormat("[MainCoroutine] Transient entity read race (recovering): {0}", idEx.Message);
                }
                catch (Exception ex)
                {
                    Log.WarnFormat("[ForbiddenRitesBot] Initial ExilePather.Reload warning: {0}", ex.Message);
                }
            }
            else
            {
                _lastAreaHash = 0;
                BlockedDoorTracker.Clear();
            }

            _taskManager.Start();
            LoopWatchdog.Reset();
            TownVendorAndStashTask.ClearPendingVendorDialog();
            Poe2CampaignSpeedrunRouter.Reset();
            try { Poe2BuildProfileEngine.GetActiveProfile(ForbiddenRitesSettings.Instance); } catch { }
            if (ForbiddenRitesSettings.Instance.MarketBridgePort > 0)
                MarketBridgeService.Start(ForbiddenRitesSettings.Instance.MarketBridgePort);
            foreach (IPlugin plugin in PluginManager.EnabledPlugins)
                (plugin as IStartStopEvents)?.Start();
            RoutineManager.Current?.Start();
            PlayerMoverManager.Current?.Start();

            Utility.BroadcastMessage(this, "bot_started_event");
            string modeLabel = ForbiddenRitesSettings.Instance.BotOperatingMode == BotOperatingMode.PartyFollowLeader
                ? "PartyFollowLeader"
                : ForbiddenRitesSettings.Instance.BotOperatingMode == BotOperatingMode.HideoutTradeOnly
                    ? "HideoutTradeOnly"
                    : (ForbiddenRitesSettings.Instance.AutoExploreZone ? "Autonomous Zone Explore" : "Co-Pilot Assist");
            Log.InfoFormat("[ForbiddenRitesBot] Started (Mode={0}, Routine={1}, Mover={2}).",
                modeLabel,
                RoutineManager.Current?.Name ?? "None",
                PlayerMoverManager.Current?.Name ?? "None");
        }

        public void Tick()
        {
            if (_coroutine == null)
                _coroutine = new Coroutine(() => MainCoroutine());

            if (LokiPoe.IsInGame && LokiPoe.Me != null)
            {
                DpsTracker.Tick();
                uint currentHash = LokiPoe.LocalData.AreaHash;
                if (currentHash != _lastAreaHash)
                {
                    try
                    {
                        bool patherReady = EnsureExilePatherLoadedForCurrentArea();
                        if (patherReady || _patherLoadedAreaHash == currentHash)
                        {
                            _lastAreaHash = currentHash;
                            BlockedDoorTracker.SyncAreaHash(currentHash);
                            TownVendorAndStashTask.ClearPendingVendorDialog();
                            LoopWatchdog.RecordAreaChange(LokiPoe.CurrentWorldArea?.Id, LokiPoe.CurrentWorldArea?.Name, currentHash);
                            Poe2AutoCraftingEngine.RecordMapEnteredIfNew(currentHash, LokiPoe.CurrentWorldArea?.IsMap == true);
                            Utility.BroadcastMessage(this, "area_changed_event", currentHash);
                        }
                    }
                    catch (System.IO.InvalidDataException idEx)
                {
                    Log.DebugFormat("[MainCoroutine] Transient entity read race (recovering): {0}", idEx.Message);
                }
                catch (Exception ex)
                    {
                        Log.WarnFormat("[ForbiddenRitesBot] Area change ExilePather.Reload warning: {0}", ex.Message);
                    }
                }
            }

            LoopWatchdog.Tick();
            if (!BotManager.IsRunning)
                return;

            _taskManager.Tick();
            Poe2LootTriageEngine.InspectGroundUniquesTick(ForbiddenRitesSettings.Instance);
            MarketBridgeService.RefreshSnapshotTick(ForbiddenRitesSettings.Instance);
            ZoneMapSnapshotService.Tick();
            foreach (IPlugin plugin in PluginManager.EnabledPlugins)
                (plugin as ITickEvents)?.Tick();
            RoutineManager.Current?.Tick();
            PlayerMoverManager.Current?.Tick();

            if (_coroutine.IsFinished)
            {
                Log.DebugFormat("[ForbiddenRitesBot] MainCoroutine finished ({0}). Stopping.", _coroutine.Status);
                BotManager.Stop();
                return;
            }

            try
            {
                _coroutine.Resume();
            }
            catch
            {
                var c = _coroutine;
                _coroutine = null;
                c.Dispose();
                throw;
            }
        }

        public sealed class BotShutdownHooks
        {
            public Action StopMarketBridge { get; set; }
            public Action FlushMapSessionState { get; set; }
            public Action StopTaskManager { get; set; }
            public Action StopPlugins { get; set; }
            public Action StopRoutine { get; set; }
            public Action StopMover { get; set; }
            public Action ClearAllKeyStates { get; set; }
            public Action ReleaseAllKeys { get; set; }
            public Func<bool> IsProcessHookEnabled { get; set; }
            public Action DisableProcessHook { get; set; }
            public Action DisposeCoroutine { get; set; }
            public Action BroadcastStoppedEvent { get; set; }
        }

        private readonly List<string> _lastShutdownSteps = new List<string>();
        public IReadOnlyList<string> LastShutdownSteps => _lastShutdownSteps.AsReadOnly();

        public IReadOnlyList<string> ExecuteShutdownSequence(BotShutdownHooks hooks = null)
        {
            TownVendorAndStashTask.ClearPendingVendorDialog();
            var steps = new List<string>();
            Action<string, Action> runStep = (stepName, action) =>
            {
                steps.Add(stepName);
                try { action?.Invoke(); } catch { }
            };

            if (hooks != null)
            {
                runStep("MarketBridgeService.Stop", hooks.StopMarketBridge);
                runStep("MapSessionStateStore.Flush", hooks.FlushMapSessionState);
                runStep("TaskManager.Stop", hooks.StopTaskManager);
                runStep("Plugins.Stop", hooks.StopPlugins);
                runStep("Routine.Stop", hooks.StopRoutine);
                runStep("Mover.Stop", hooks.StopMover);
                runStep("ProcessHookManager.ClearAllKeyStates", hooks.ClearAllKeyStates);
                runStep("Input.ReleaseAllKeys", hooks.ReleaseAllKeys);
                bool hookEnabled = true;
                try { hookEnabled = hooks.IsProcessHookEnabled?.Invoke() ?? true; } catch { hookEnabled = true; }
                if (hookEnabled)
                    runStep("ProcessHookManager.Disable", hooks.DisableProcessHook);
                runStep("Coroutine.Dispose", hooks.DisposeCoroutine);
                runStep("BroadcastStoppedEvent", hooks.BroadcastStoppedEvent);
            }
            else
            {
                steps.Add("MarketBridgeService.Stop");
                try { MarketBridgeService.Stop(); } catch { }

                steps.Add("MapSessionStateStore.Flush");
                try { MapSessionStateStore.Flush(); } catch { }

                steps.Add("TaskManager.Stop");
                try { _taskManager.Stop(); } catch (Exception ex) { Log.DebugFormat("[ForbiddenRitesBot] Error stopping TaskManager: {0}", ex.Message); }

                steps.Add("Plugins.Stop");
                try
                {
                    foreach (IPlugin plugin in PluginManager.EnabledPlugins)
                        (plugin as IStartStopEvents)?.Stop();
                }
                catch (Exception ex) { Log.DebugFormat("[ForbiddenRitesBot] Error stopping plugins: {0}", ex.Message); }

                steps.Add("Routine.Stop");
                try { RoutineManager.Current?.Stop(); } catch { }

                steps.Add("Mover.Stop");
                try { PlayerMoverManager.Current?.Stop(); } catch { }

                steps.Add("ProcessHookManager.ClearAllKeyStates");
                try { LokiPoe.ProcessHookManager.ClearAllKeyStates(); } catch { }

                steps.Add("Input.ReleaseAllKeys");
                try
                {
                    // Feature 8: LokiPoe.Input.ReleaseAllKeys() / ResetKeysState
                    LokiPoe.Input.ResetKeysState();
                    typeof(LokiPoe.Input).GetMethod("ReleaseAllKeys")?.Invoke(null, null);
                }
                catch { }

                bool shouldDisableHook = true;
                try { shouldDisableHook = LokiPoe.ProcessHookManager.IsEnabled; } catch { shouldDisableHook = true; }
                if (shouldDisableHook)
                {
                    steps.Add("ProcessHookManager.Disable");
                    try { LokiPoe.ProcessHookManager.Disable(); } catch { }
                }

                steps.Add("Coroutine.Dispose");
                if (_coroutine != null)
                {
                    try { _coroutine.Dispose(); } catch { }
                    _coroutine = null;
                }

                steps.Add("BroadcastStoppedEvent");
                try { Utility.BroadcastMessage(this, "bot_stopped_event"); } catch { }
            }

            _lastShutdownSteps.Clear();
            _lastShutdownSteps.AddRange(steps);
            return LastShutdownSteps;
        }

        public void Stop()
        {
            ExecuteShutdownSequence();
            Log.Info("[ForbiddenRitesBot] Stopped cleanly and released all input hooks.");
        }

        private async Task MainCoroutine()
        {
            var diagSw = Stopwatch.StartNew();
            var lastDiagPos = Vector2i.Zero;
            int diagLoops = 0;
            string lastCharName = null;
            while (true)
            {
                if (LokiPoe.IsInLoginScreen || LokiPoe.IsInCharacterSelectionScreen)
                {
                    if (LokiPoe.IsInCharacterSelectionScreen &&
                        Poe2CampaignSpeedrunRouter.ForceTownOnNextCharSelect &&
                        LokiPoe.SelectCharacterState.IsCharacterListLoaded)
                    {
                        string targetChar = !string.IsNullOrEmpty(lastCharName)
                            ? lastCharName
                            : LokiPoe.SelectCharacterState.Characters?.FirstOrDefault()?.Name;
                        if (!string.IsNullOrEmpty(targetChar))
                        {
                            Poe2CampaignSpeedrunRouter.ForceTownOnNextCharSelect = false;
                            var selErr = LokiPoe.SelectCharacterState.SelectCharacter(targetChar, true);
                            Log.InfoFormat("[MainCoroutine] ForceTown character select '{0}' -> {1}.", targetChar, selErr);
                            await Coroutine.Sleep(1500);
                            continue;
                        }
                    }
                    await Coroutine.Sleep(500);
                    continue;
                }

                if (!LokiPoe.IsInGame || LokiPoe.Me == null)
                {
                    await Coroutine.Sleep(150);
                    continue;
                }

                if (!string.IsNullOrEmpty(LokiPoe.Me.Name))
                    lastCharName = LokiPoe.Me.Name;

                if (LokiPoe.StateManager.IsEscapeStateActive)
                {
                    if (!LokiPoe.Me.IsDead && LokiPoe.ProcessHookManager.IsEnabled)
                        await UiEscapeGuard.DismissEscapeMenuAsync(450, "MainCoroutine");
                    else
                        await Coroutine.Sleep(150);
                    continue;
                }

                // SkillsUi (Passive Tree) pauses the game in PoE2; if left orphaned at tick start, close it cleanly
                // (never close it while AutoAllocatePassivesTask is inside Hooded One's Refund Passives mode).
                if (LokiPoe.InGameState.SkillsUi.IsOpened &&
                    !LokiPoe.InGameState.SkillsUi.IsRefundPassivesEnabled &&
                    !LokiPoe.Me.IsDead &&
                    LokiPoe.ProcessHookManager.IsEnabled)
                {
                    await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.SkillsUi.IsOpened, 300, 1, "MainCoroutine.StuckSkillsUi");
                    await Coroutine.Sleep(100);
                    continue;
                }

                try
                {
                    var curPos = LokiPoe.MyPosition;
                    if (curPos != lastDiagPos)
                    {
                        lastDiagPos = curPos;
                        diagSw.Restart();
                        diagLoops = 0;
                    }

                    var tickSw = Stopwatch.StartNew();
                    var runRes = await _taskManager.Run(TaskGroup.Enabled, RunBehavior.UntilHandled);
                    tickSw.Stop();
                    if (tickSw.ElapsedMilliseconds >= 1500)
                    {
                        Log.WarnFormat("[PerfWatch] Slow MainCoroutine tick ({0}ms, runRes={1}, area={2}).",
                            tickSw.ElapsedMilliseconds, runRes, LokiPoe.CurrentWorldArea?.Name ?? "?");
                    }
                    diagLoops++;
                    if (diagSw.ElapsedMilliseconds >= 5000)
                    {
                        Log.WarnFormat("[MainCoroutine] Stationary at {0} for {1}ms (runRes={2}, loops={3}, AutoExplore={4}, Dead={5}, Hook={6}).",
                            curPos, diagSw.ElapsedMilliseconds, runRes, diagLoops,
                            ForbiddenRitesSettings.Instance.AutoExploreZone,
                            LokiPoe.Me.IsDead,
                            LokiPoe.ProcessHookManager.IsEnabled);
                        diagSw.Restart();
                        diagLoops = 0;
                    }

                    if (LoopWatchdog.ConsumePendingCheckpointRespawn() && LokiPoe.ProcessHookManager.IsEnabled)
                    {
                        if (ResurrectionTask.IsRevivingAlly ||
                            TeamTaxiClientTask.IsClientActive ||
                            (ForbiddenRitesSettings.Instance.BotOperatingMode == BotOperatingMode.PartyFollowLeader &&
                             (PartyFollowTask.IsWaitingForLeaderOrInvite || WaypointTaxiTask.IsTaxiActive)))
                        {
                            Log.Debug("[ForbiddenRitesBot] Suppressed LoopWatchdog checkpoint respawn while reviving ally, waiting for leader/invite, or WaypointTaxiTask/TeamTaxiClientTask is active.");
                        }
                        else
                        {
                            var prePos = LokiPoe.Me != null ? LokiPoe.Me.Position : Vector2i.Zero;
                            uint preHash = 0;
                            try { preHash = LokiPoe.LocalData.AreaHash; } catch { }
                            LokiPoe.ProcessHookManager.ClearAllKeyStates();
                            UiEscapeGuard.SuppressDismissForSeconds(3.0);
                            var res = LokiPoe.EscapeState.RespawnAtCheckpoint(250);
                            Log.WarnFormat("[ForbiddenRitesBot] Executed queued Escape -> RespawnAtCheckpoint(250) -> {0} (prePos={1}).", res, prePos);
                            await Coroutine.Sleep(1500);

                            var postPos = LokiPoe.Me != null ? LokiPoe.Me.Position : prePos;
                            uint postHash = preHash;
                            try { postHash = LokiPoe.LocalData.AreaHash; } catch { }
                            bool postWalkable = true;
                            try { postWalkable = ExilePather.IsWalkable(postPos); } catch { }
                            var curArea = LokiPoe.CurrentWorldArea;
                            bool inEndgameMap = curArea != null && !curArea.IsTown && !curArea.IsHideoutArea && curArea.IsMap;
                            if (LoopWatchdog.ShouldEscalateStallAfterCheckpointRespawn(prePos, postPos, preHash, postHash, postWalkable, inEndgameMap))
                            {
                                string curAreaId = curArea?.Id ?? string.Empty;
                                string exitTown = curAreaId.StartsWith("G6_", StringComparison.OrdinalIgnoreCase) ? "G6_town"
                                    : curAreaId.StartsWith("G5_", StringComparison.OrdinalIgnoreCase) ? "G5_town"
                                    : curAreaId.StartsWith("G4_", StringComparison.OrdinalIgnoreCase) ? "G4_town"
                                    : curAreaId.StartsWith("G3_", StringComparison.OrdinalIgnoreCase) ? "G3_town"
                                    : curAreaId.StartsWith("G2_", StringComparison.OrdinalIgnoreCase) ? "G2_town"
                                    : curAreaId.StartsWith("P3_", StringComparison.OrdinalIgnoreCase) ? "P3_Town"
                                    : curAreaId.StartsWith("P2_", StringComparison.OrdinalIgnoreCase) ? "P2_Town"
                                    : curAreaId.StartsWith("P1_", StringComparison.OrdinalIgnoreCase) ? "P1_Town"
                                    : "G1_town";
                                Log.WarnFormat("[ForbiddenRitesBot] RespawnAtCheckpoint(250) was a no-op / still unwalkable (pos={0}->{1}, walkable={2}, area={3}). Trying explicit multi-monitor Game Menu RESPAWN AT CHECKPOINT click...",
                                    prePos, postPos, postWalkable, curAreaId);

                                try
                                {
                                    LokiPoe.ProcessHookManager.ClearAllKeyStates();
                                    UiEscapeGuard.SuppressDismissForSeconds(3.0);
                                    if (LokiPoe.EscapeState.ActivateEscapeState())
                                    {
                                        await Coroutine.Sleep(350);
                                        var cr = LokiPoe.ClientWindowInfo.Client;
                                        int cw = cr.Right - cr.Left;
                                        int ch = cr.Bottom - cr.Top;
                                        // DPB2 MouseManager operates in client-relative coords (0..cw, 0..ch) even on secondary monitors.
                                        int cx = cw / 2;
                                        int cy = (int)(ch * 0.384f);
                                        MouseManager.SetMousePosition(new Vector2i(cx, cy), false);
                                        await Coroutine.Sleep(60);
                                        MouseManager.ClickLMB(cx, cy);
                                        Log.WarnFormat("[ForbiddenRitesBot] Clicked Game Menu RESPAWN AT CHECKPOINT at client-relative ({0}, {1}) [size={2}x{3}].",
                                            cx, cy, cw, ch);
                                        await Coroutine.Sleep(1500);
                                    }
                                }
                                catch (Exception escEx)
                                {
                                    Log.DebugFormat("[ForbiddenRitesBot] Explicit RespawnAtCheckpoint click exception: {0}", escEx.Message);
                                }

                                var afterExplicitPos = LokiPoe.Me != null ? LokiPoe.Me.Position : postPos;
                                uint afterExplicitHash = postHash;
                                try { afterExplicitHash = LokiPoe.LocalData.AreaHash; } catch { }
                                bool afterExplicitWalkable = true;
                                try { afterExplicitWalkable = ExilePather.IsWalkable(afterExplicitPos); } catch { }

                                if (LoopWatchdog.ShouldEscalateStallAfterCheckpointRespawn(prePos, afterExplicitPos, preHash, afterExplicitHash, afterExplicitWalkable, inEndgameMap))
                                {
                                    Log.WarnFormat("[ForbiddenRitesBot] Explicit RespawnAtCheckpoint click still did not free {0}->{1} (walkable={2}); escalating to LogoutToCharacterSelection(250) with ForceTownOnNextCharSelect=True.",
                                        prePos, afterExplicitPos, afterExplicitWalkable);
                                    LokiPoe.ProcessHookManager.ClearAllKeyStates();
                                    UiEscapeGuard.SuppressDismissForSeconds(3.0);
                                    Poe2CampaignSpeedrunRouter.ForceTownOnNextCharSelect = true;
                                    var logoutRes = LokiPoe.EscapeState.LogoutToCharacterSelection(250);
                                    Log.WarnFormat("[ForbiddenRitesBot] Unwalkable stall escape LogoutToCharacterSelection(250) -> {0} (ForceTownOnNextCharSelect=True, exitTown={1}).",
                                        logoutRes, exitTown);
                                    await Coroutine.Sleep(1500);
                                }
                            }
                            continue;
                        }
                    }

                    if (runRes != RunTasksResult.TasksRan)
                        await Coroutine.Sleep(45);
                }
                catch (System.IO.InvalidDataException idEx)
                {
                    Log.DebugFormat("[MainCoroutine] Transient entity read race (recovering): {0}", idEx.Message);
                }
                catch (Exception ex)
                {
                    if (ex.Message != null && ex.Message.Contains("before Reload is called", StringComparison.OrdinalIgnoreCase))
                    {
                        _patherLoadedAreaHash = 0;
                        AppDomain.CurrentDomain.SetData("ForbiddenRites_ExilePatherAreaHash", null);
                        EnsureExilePatherLoadedForCurrentArea(true);
                    }
                    Log.Error("[MainCoroutine] Exception during task execution (recovering):", ex);
                    await Coroutine.Sleep(100);
                }

                await Coroutine.Yield();
            }
        }

        public MessageResult Message(Message message)
        {
            if (_isHandlingMessage)
                return MessageResult.Unprocessed;

            _isHandlingMessage = true;
            try
            {
                if (message.Id == "GetTaskManager")
                {
                    message.AddOutput(this, _taskManager);
                    return MessageResult.Processed;
                }

                if (message.Id == "DumpUiSnapshot")
                {
                    string reason = message.GetInput<string>(0) ?? "Message:DumpUiSnapshot";
                    string dumpPath = LocalUiAndEntityInspector.DumpUiAndEntitySnapshotToJson(reason);
                    message.AddOutput(this, dumpPath);
                    return MessageResult.Processed;
                }

                if (message.Id == "fr_door_blocked")
                {
                    try { BlockedDoorTracker.MarkBlocked(message.GetInput<int>(0)); } catch { }
                    return MessageResult.Processed;
                }

                if (message.Id == "fr_door_unblocked")
                {
                    try { BlockedDoorTracker.MarkUnblocked(message.GetInput<int>(0)); } catch { }
                    return MessageResult.Processed;
                }

                bool processed = false;
                if (_taskManager.SendMessage(TaskGroup.Enabled, message) == MessageResult.Processed)
                    processed = true;

                foreach (IPlugin plugin in PluginManager.EnabledPlugins)
                {
                    try
                    {
                        if (plugin.Message(message) == MessageResult.Processed)
                            processed = true;
                    }
                    catch (System.IO.InvalidDataException idEx)
                {
                    Log.DebugFormat("[MainCoroutine] Transient entity read race (recovering): {0}", idEx.Message);
                }
                catch (Exception ex)
                    {
                        Log.Error("[ForbiddenRitesBot] Plugin message handling error: " + ex.Message);
                    }
                }

                if (RoutineManager.Current?.Message(message) == MessageResult.Processed)
                    processed = true;

                if (PlayerMoverManager.Current?.Message(message) == MessageResult.Processed)
                    processed = true;

                return processed ? MessageResult.Processed : MessageResult.Unprocessed;
            }
            finally
            {
                _isHandlingMessage = false;
            }
        }

        public async Task<LogicResult> Logic(Logic logic)
        {
            return await _taskManager.ProvideLogic(TaskGroup.Enabled, RunBehavior.UntilHandled, logic);
        }

        public override string ToString() => $"{Name}: {Description}";

        private static UserControl BuildGui()
        {
            var s = ForbiddenRitesSettings.Instance;
            var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var root = new StackPanel { Margin = new Thickness(12) };

            root.Children.Add(new TextBlock
            {
                Text = "ForbiddenRitesBot â€” Witch Campaign & Leveling Suite (PoE2 0.4.5.104)",
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 0, 6)
            });

            root.Children.Add(new TextBlock
            {
                Text = "TIP: Leave 'Auto-Explore Zone' UNCHECKED for Co-Pilot Assist Mode (you steer with Mouse/WASD & do quests while the bot handles Flasks, Convalescence, Witch Combat Combos, Checkpoints, and Looting). Check 'Auto-Explore Zone' when you want the bot to walk and clear zones autonomously!",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10)
            });

            AddCheck(root, "Auto-Explore Zone (Autonomous Grid Exploration)", s.AutoExploreZone, v => s.AutoExploreZone = v);
            AddCheck(root, "Rush Objectives (Sprint directly to quest landmarks/exits instead of exploring)", s.RushObjectives, v => s.RushObjectives = v);
            AddCheck(root, "Take Area Transitions automatically after exploring zone", s.TakeAreaTransitionsWhenExplored, v => s.TakeAreaTransitionsWhenExplored = v);
            AddCheck(root, "Auto-Allocate Witch Passives (Chaos & Minion Build)", s.AutoAllocatePassives, v => s.AutoAllocatePassives = v);
            AddCheck(root, "Prioritize Delirium / Simulacrum Atlas Progression", s.PrioritizeDeliriumDecanterUnlock, v => s.PrioritizeDeliriumDecanterUnlock = v);
            AddTextRow(root, "Atlas Strategy (AutoFromFlags / DeliriumSimulacrum / WaystoneSustainAndDensity / AbyssAndCurrency):", s.AtlasStrategyProfile, v => s.AtlasStrategyProfile = v);
            AddCheck(root, "Auto-Stash Currency & Vendor Junk in Town", s.AutoStashAndVendorInTown, v => s.AutoStashAndVendorInTown = v);
            AddCheck(root, "Auto-Resurrect at Checkpoint on Death", s.AutoResurrectAtCheckpoint, v => s.AutoResurrectAtCheckpoint = v);
            AddCheck(root, "Auto-Use Life/Mana Flasks & Convalescence (ES Recharge)", s.AutoUseFlasksAndConvalescence, v => s.AutoUseFlasksAndConvalescence = v);
            AddCheck(root, "Auto-Activate Omen of Amelioration in Maps (XP Loss Protection)", s.AutoActivateOmenOfAmelioration, v => s.AutoActivateOmenOfAmelioration = v);

            AddIntRow(root, "Life Flask Trigger % (15-95):", s.LifeFlaskPercent, v => s.LifeFlaskPercent = v);
            AddIntRow(root, "Mana Flask Trigger % (10-90):", s.ManaFlaskPercent, v => s.ManaFlaskPercent = v);
            AddIntRow(root, "Convalescence ES Trigger % (15-90):", s.EnergyShieldSkillPercent, v => s.EnergyShieldSkillPercent = v);

            AddCheck(root, "Enable Witch Combat Rotation (ForbiddenRitesRoutine)", s.EnableCombat, v => s.EnableCombat = v);
            AddIntRow(root, "Combat Scan Range (20-95):", s.CombatRange, v => s.CombatRange = v);

            AddCheck(root, "Enable Smart Campaign Looting (Gems, Currency, Gold, Rares, Bases)", s.EnableLooting, v => s.EnableLooting = v);
            AddIntRow(root, "Loot Pickup Range (15-85):", s.LootRange, v => s.LootRange = v);
            AddCheck(root, "Loot Magic items below Level 25 for Gold/Transmutes", s.LootAllMagicDuringEarlyActs, v => s.LootAllMagicDuringEarlyActs = v);

            AddCheck(root, "Auto-Activate nearby Checkpoints & Waypoints", s.ActivateCheckpointsAndWaypoints, v => s.ActivateCheckpointsAndWaypoints = v);
            AddCheck(root, "Auto-Open nearby Shrines & Chests", s.OpenShrinesAndChests, v => s.OpenShrinesAndChests = v);
            AddCheck(root, "Auto-Advance open NPC Quest Dialogs (AcceptQuest / Continue)", s.AutoAdvanceNpcDialogs, v => s.AutoAdvanceNpcDialogs = v);

            AddCheck(root, "Enable RenderArt Ground Unique Filter (poe2scout Price)", s.EnablePhilter2UniqueFilter, v => s.EnablePhilter2UniqueFilter = v);
            AddIntRow(root, "Min Unique Value (Exalted Orbs) to Show/Loot:", s.MinUniqueExaltValue, v => s.MinUniqueExaltValue = v);
            AddCheck(root, "Loot low-value Uniques (< Min Ex) for Chance Shards", s.LootJunkUniquesForChanceShards, v => s.LootJunkUniquesForChanceShards = v);
            AddIntRow(root, "Min Weighted Score to Keep Identified Rares:", s.MinKeepRareScore, v => s.MinKeepRareScore = v);
            AddCheck(root, "Auto-Disenchant Trash Gear when Disenchant Window is Open", s.AutoDisenchantTrashWhenWindowOpen, v => s.AutoDisenchantTrashWhenWindowOpen = v);
            AddCheck(root, "Enable Dedicated Farm Mode (Bypass Campaign Router)", s.EnableDedicatedFarm, v => s.EnableDedicatedFarm = v);
            AddIntRow(root, "Dedicated Farm Target Level:", s.DedicatedFarmTargetLevel, v => s.DedicatedFarmTargetLevel = v);
            AddTextRow(root, "Dedicated Farm Area ID (e.g. G4_8b):", s.DedicatedFarmAreaId, v => s.DedicatedFarmAreaId = v);

            // --- Economy, Market & Stock Caps Section ---
            root.Children.Add(new Separator { Margin = new Thickness(0, 10, 0, 10) });
            root.Children.Add(new TextBlock
            {
                Text = "Economy, Market & Stock Caps",
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 0, 6)
            });

            AddCheck(root, "Enable Market & Ange MerchantUI Automation", s.EnableMarketAndMerchantAutomation, v => s.EnableMarketAndMerchantAutomation = v);
            AddCheck(root, "Enable Shop Repricing Ladder (Markdown Unsold Items)", s.EnableShopRepricingLadder, v => s.EnableShopRepricingLadder = v);
            AddIntRow(root, "Reprice Interval Minutes (e.g. 60):", s.RepriceIntervalMinutes, v => s.RepriceIntervalMinutes = v);
            AddIntRow(root, "Reprice Markdown % (e.g. 25%):", s.RepriceMarkdownPercent, v => s.RepriceMarkdownPercent = v);

            AddCheck(root, "Auto-Vendor Overlimit Waystones & Tablets for Gold", s.AutoVendorOverlimitWaystonesAndTablets, v => s.AutoVendorOverlimitWaystonesAndTablets = v);
            AddIntRow(root, "Max Waystone Stock Per Tier (T1-T10 only):", s.MaxWaystoneStockPerTier, v => s.MaxWaystoneStockPerTier = v);
            AddIntRow(root, "Max Tablet Stock Per Type (All 8 Types):", s.MaxTabletStockPerType, v => s.MaxTabletStockPerType = v);

            // --- Autonomous PoE2 Crafting Engine Section ---
            root.Children.Add(new Separator { Margin = new Thickness(0, 10, 0, 10) });
            root.Children.Add(new TextBlock
            {
                Text = "Autonomous PoE2 Crafting Engine (Self-Upgrade Rescue, Profit-Stop & CraftPlans)",
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 0, 6)
            });

            AddCheck(root, "Enable Autonomous Crafting (0-RNG Flux Rescue + Batched Stash Crafting)", s.EnableAutoCrafting, v => s.EnableAutoCrafting = v);
            AddCheck(root, "Enable Tier-2 Omens & Perfect Orbs (EV & Bankroll Gated)", s.EnableTier2OmenAndPerfectOrbCrafting, v => s.EnableTier2OmenAndPerfectOrbCrafting = v);
            AddCheck(root, "Allow Tier-3 High Currency in Explicit CraftPlans/*.json", s.EnableTier3ProfitPlanHighCurrency, v => s.EnableTier3ProfitPlanHighCurrency = v);
            AddIntRow(root, "Crafting Batch Interval (Maps):", s.CraftingBatchMapInterval, v => s.CraftingBatchMapInterval = v);
            AddIntRow(root, "Min CRAFT Tab Candidates to Trigger Batch:", s.CraftingBatchMinCandidates, v => s.CraftingBatchMinCandidates = v);
            AddIntRow(root, "Min Exalt Reserve for Tier-2 Crafting:", s.MinExaltReserveForTier2Crafting, v => s.MinExaltReserveForTier2Crafting = v);
            AddIntRow(root, "Max Bankroll % Per Tier-2 Craft:", s.MaxCraftBankrollFractionPercent, v => s.MaxCraftBankrollFractionPercent = v);
            AddIntRow(root, "Profit-Stop Min Off-Build Value (Exalts):", s.ProfitStopMinExaltValue, v => s.ProfitStopMinExaltValue = v);
            AddTextRow(root, "Target Amulet Instil Notable:", s.TargetAmuletInstilNotable, v => s.TargetAmuletInstilNotable = v);

            scroll.Content = root;
            return new UserControl { Content = scroll, HorizontalAlignment = HorizontalAlignment.Stretch };
        }

        private static void AddCheck(StackPanel parent, string text, bool initial, Action<bool> onChange)
        {
            var cb = new CheckBox { Content = text, IsChecked = initial, Margin = new Thickness(0, 3, 0, 3) };
            cb.Checked += (_, _) => onChange(true);
            cb.Unchecked += (_, _) => onChange(false);
            parent.Children.Add(cb);
        }

        private static void AddIntRow(StackPanel parent, string labelText, int initial, Action<int> onChange)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 3) };
            row.Children.Add(new Label { Content = labelText, Width = 260 });
            var tb = new TextBox { Text = initial.ToString(), Width = 70 };
            tb.TextChanged += (_, _) =>
            {
                if (int.TryParse(tb.Text, out int v))
                    onChange(v);
            };
            row.Children.Add(tb);
            parent.Children.Add(row);
        }

        private static void AddTextRow(StackPanel parent, string labelText, string initial, Action<string> onChange)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 3) };
            row.Children.Add(new Label { Content = labelText, Width = 260 });
            var tb = new TextBox { Text = initial ?? string.Empty, Width = 100 };
            tb.TextChanged += (_, _) => onChange(tb.Text?.Trim() ?? string.Empty);
            row.Children.Add(tb);
            parent.Children.Add(row);
        }
    }

    internal static class UiEscapeGuard
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();
        private static DateTime _suppressDismissUntilUtc = DateTime.MinValue;

        public static void SuppressDismissForSeconds(double seconds)
        {
            var until = DateTime.UtcNow.AddSeconds(seconds);
            if (until > _suppressDismissUntilUtc)
                _suppressDismissUntilUtc = until;
        }

        public static async Task<bool> DismissEscapeMenuAsync(int waitMs = 250, string context = null)
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return false;

            if (!LokiPoe.StateManager.IsEscapeStateActive)
                return true;

            if (DateTime.UtcNow < _suppressDismissUntilUtc)
                return false;

            if (!string.IsNullOrEmpty(context))
                Log.InfoFormat("[{0}] Closing Game Paused / Escape menu via Escape.", context);

            LokiPoe.ProcessHookManager.ClearAllKeyStates();
            LokiPoe.Input.SimulateKeyEvent(Keys.Escape, true, false, false);
            await Coroutine.Sleep(waitMs);

            return LokiPoe.IsInGame && !LokiPoe.StateManager.IsEscapeStateActive;
        }

        public static async Task<bool> SafeCloseUiAsync(
            Func<bool> isOpen,
            int waitMs = 250,
            int maxAttempts = 1,
            string context = null)
        {
            if (isOpen == null)
                return true;

            if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return false;

            if (!isOpen())
                return true;

            if (LokiPoe.StateManager.IsEscapeStateActive)
                return false;

            int attempts = Math.Max(1, maxAttempts);
            for (int i = 0; i < attempts; i++)
            {
                if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                    return false;

                if (!isOpen())
                    return true;

                if (LokiPoe.StateManager.IsEscapeStateActive)
                    return false;

                if (!string.IsNullOrEmpty(context))
                    Log.DebugFormat("[UiEscapeGuard] Closing UI ({0}) via Escape (attempt {1}/{2}).", context, i + 1, attempts);

                LokiPoe.Input.SimulateKeyEvent(Keys.Escape, true, false, false);
                await Coroutine.Sleep(waitMs);

                if (!LokiPoe.IsInGame || LokiPoe.Me == null)
                    return false;

                if (LokiPoe.StateManager.IsEscapeStateActive)
                {
                    Log.WarnFormat("[UiEscapeGuard] Escape opened Pause Menu while closing '{0}'; dismissing Pause Menu.", context ?? "UI");
                    if (!LokiPoe.Me.IsDead && LokiPoe.ProcessHookManager.IsEnabled)
                    {
                        LokiPoe.ProcessHookManager.ClearAllKeyStates();
                        LokiPoe.Input.SimulateKeyEvent(Keys.Escape, true, false, false);
                        await Coroutine.Sleep(200);
                    }
                    return !isOpen() && LokiPoe.IsInGame && !LokiPoe.StateManager.IsEscapeStateActive;
                }

                if (!isOpen())
                    return true;
            }

            return !isOpen();
        }
    }

    // =========================================================================
    // TASK 1: ResurrectionTask â€” Respawn at Checkpoint if Dead
    // =========================================================================
    /// <summary>
    /// Coordinates automatic farm fallback when the bot dies repeatedly in an area/boss:
    /// after 5 deaths in the same area, portals/travels to an earlier unlocked waypoint,
    /// clears it to &gt;= 80%, returns to town for vendor/stash/gear/passives, and resets
    /// the farm zone fresh via WorldUi.TakeWaypoint(..., newInstance: true).
    /// </summary>
    internal static class FarmFallbackCoordinator
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();
        public const int DeathThreshold = 5;
        public const int TargetFarmRuns = 2; // Keep farm fallback brief (2 runs max) before retrying campaign progression

        private static string _lastDeathAreaId;
        private static int _deathsInArea;
        private static readonly string StateFilePath = System.IO.Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, "Plugins", "ForbiddenRitesBot", "farm_state.json");

        static FarmFallbackCoordinator()
        {
            LoadState();
        }

        private sealed class FarmStateDto
        {
            public bool IsFarmModeActive { get; set; }
            public string FarmTargetAreaId { get; set; }
            public string BlockedAreaId { get; set; }
            public bool NeedFreshInstanceReset { get; set; }
            public int CompletedFarmRuns { get; set; }
            public int EntryLevel { get; set; }
        }

        private static void SaveState()
        {
            try
            {
                if (!IsFarmModeActive)
                {
                    if (System.IO.File.Exists(StateFilePath))
                        System.IO.File.Delete(StateFilePath);
                    return;
                }
                var dto = new FarmStateDto
                {
                    IsFarmModeActive = IsFarmModeActive,
                    FarmTargetAreaId = FarmTargetAreaId,
                    BlockedAreaId = BlockedAreaId,
                    NeedFreshInstanceReset = NeedFreshInstanceReset,
                    CompletedFarmRuns = CompletedFarmRuns,
                    EntryLevel = EntryLevel
                };
                System.IO.File.WriteAllText(StateFilePath, Newtonsoft.Json.JsonConvert.SerializeObject(dto));
            }
            catch { }
        }

        private static void LoadState()
        {
            try
            {
                if (!System.IO.File.Exists(StateFilePath))
                    return;
                var dto = Newtonsoft.Json.JsonConvert.DeserializeObject<FarmStateDto>(System.IO.File.ReadAllText(StateFilePath));
                if (dto != null && dto.IsFarmModeActive && !string.IsNullOrEmpty(dto.FarmTargetAreaId))
                {
                    IsFarmModeActive = true;
                    FarmTargetAreaId = dto.FarmTargetAreaId;
                    BlockedAreaId = dto.BlockedAreaId;
                    NeedFreshInstanceReset = dto.NeedFreshInstanceReset;
                    CompletedFarmRuns = dto.CompletedFarmRuns;
                    EntryLevel = dto.EntryLevel;
                    Log.InfoFormat("[FarmFallback] Restored active Farm Mode state from disk -> '{0}' (EntryLv={1}, CompletedRuns={2}).",
                        FarmTargetAreaId, EntryLevel, CompletedFarmRuns);
                }
            }
            catch { }
        }

        public static bool IsFarmModeActive { get; private set; }
        public static string FarmTargetAreaId { get; set; }
        public static string BlockedAreaId { get; private set; }
        public static bool NeedFreshInstanceReset { get; set; }
        public static int CompletedFarmRuns { get; private set; }
        public static int EntryLevel { get; private set; }

        public static void RecordPlayerDeath(string areaId, int playerLevel)
        {
            if (string.IsNullOrEmpty(areaId))
                return;

            // Isolate campaign FarmFallbackCoordinator strictly from Endgame maps, Refuge, and Hideouts
            try
            {
                var curArea = LokiPoe.CurrentWorldArea;
                if (curArea != null &&
                    (curArea.IsMap ||
                     curArea.IsHideoutArea ||
                     string.Equals(curArea.Id, "G_Endgame_Town", StringComparison.OrdinalIgnoreCase)) ||
                    string.Equals(areaId, "G_Endgame_Town", StringComparison.OrdinalIgnoreCase) ||
                    (LokiPoe.IsInGame && LokiPoe.InstanceInfo.AvailableWaypoints?.ContainsKey("G_Endgame_Town") == true))
                {
                    return;
                }
            }
            catch { }

            if (IsFarmModeActive)
            {
                if (string.Equals(areaId, FarmTargetAreaId, StringComparison.OrdinalIgnoreCase))
                {
                    Log.WarnFormat("[FarmFallback] Died in farm zone '{0}' (run {1}/{2}). Continuing farm fallback.",
                        areaId, CompletedFarmRuns + 1, TargetFarmRuns);
                }
                return;
            }

            if (!string.Equals(_lastDeathAreaId, areaId, StringComparison.OrdinalIgnoreCase))
            {
                _lastDeathAreaId = areaId;
                _deathsInArea = 0;
            }

            _deathsInArea++;
            Log.InfoFormat("[FarmFallback] Death {0}/{1} recorded in '{2}' (Lv{3}).",
                _deathsInArea, DeathThreshold, areaId, playerLevel);

            if (_deathsInArea >= DeathThreshold)
            {
                string fallback = Poe2CampaignSpeedrunRouter.GetFarmFallbackWaypointAreaId(areaId);
                if (!string.IsNullOrEmpty(fallback))
                {
                    IsFarmModeActive = true;
                    FarmTargetAreaId = fallback;
                    BlockedAreaId = areaId;
                    NeedFreshInstanceReset = true;
                    CompletedFarmRuns = 0;
                    EntryLevel = playerLevel;
                    _deathsInArea = 0;
                    SaveState();

                    Log.WarnFormat("[FarmFallback] {0} deaths in '{1}' at Lv{2}! Activating Farm Mode -> '{3}' (farming >=80% clears with fresh instance resets until Lv{4}+).",
                        DeathThreshold, areaId, playerLevel, fallback, playerLevel + 1);
                }
                else
                {
                    Log.WarnFormat("[FarmFallback] {0} deaths in '{1}', but no unlocked earlier farm waypoint found.",
                        DeathThreshold, areaId);
                }
            }
        }

        public static void ClearFarmMode(string reason)
        {
            if (!IsFarmModeActive)
                return;
            IsFarmModeActive = false;
            FarmTargetAreaId = null;
            BlockedAreaId = null;
            NeedFreshInstanceReset = false;
            CompletedFarmRuns = 0;
            SaveState();
            Log.WarnFormat("[FarmFallback] Clearing Farm Mode ({0}); resuming campaign progression.", reason);
        }

        public static void SyncDedicatedFarmSettings(int playerLevel)
        {
            var s = ForbiddenRitesSettings.Instance;
            if (!s.EnableDedicatedFarm || string.IsNullOrWhiteSpace(s.DedicatedFarmAreaId))
            {
                if (IsFarmModeActive && string.IsNullOrEmpty(BlockedAreaId))
                {
                    IsFarmModeActive = false;
                    FarmTargetAreaId = null;
                    NeedFreshInstanceReset = false;
                    CompletedFarmRuns = 0;
                    SaveState();
                    Log.Info("[FarmFallback] Dedicated Farm Mode disabled. Returning to campaign progression!");
                }
                return;
            }

            if (playerLevel > 0 && playerLevel >= s.DedicatedFarmTargetLevel)
            {
                s.EnableDedicatedFarm = false;
                if (IsFarmModeActive)
                {
                    IsFarmModeActive = false;
                    FarmTargetAreaId = null;
                    BlockedAreaId = null;
                    NeedFreshInstanceReset = false;
                    CompletedFarmRuns = 0;
                    SaveState();
                }
                Log.InfoFormat("[FarmFallback] Dedicated farm target Lv{0} reached (current Lv{1}). Returning to campaign progression!",
                    s.DedicatedFarmTargetLevel, playerLevel);
                return;
            }

            if (FarmFallbackCoordinator.EntryLevel <= 0 && playerLevel > 0)
            {
                EntryLevel = playerLevel;
                SaveState();
            }

            if (!IsFarmModeActive || !string.Equals(FarmTargetAreaId, s.DedicatedFarmAreaId, StringComparison.OrdinalIgnoreCase))
            {
                IsFarmModeActive = true;
                FarmTargetAreaId = s.DedicatedFarmAreaId;
                BlockedAreaId = null;
                NeedFreshInstanceReset = true;
                CompletedFarmRuns = 0;
                EntryLevel = playerLevel > 0 ? playerLevel : EntryLevel;
                SaveState();
                Log.InfoFormat("[FarmFallback] Dedicated Farm Mode ACTIVE -> '{0}' until Lv{1} (Clear={2}%, POIs enabled).",
                    FarmTargetAreaId, s.DedicatedFarmTargetLevel, s.FarmClearPercent);
            }
        }

        public static void OnFarmRunCompleted(int playerLevel)
        {
            if (!IsFarmModeActive)
                return;

            CompletedFarmRuns++;
            var s = ForbiddenRitesSettings.Instance;
            if (s.EnableDedicatedFarm)
            {
                if (playerLevel > 0 && playerLevel >= s.DedicatedFarmTargetLevel)
                {
                    SyncDedicatedFarmSettings(playerLevel);
                    return;
                }
                // Restore primary DedicatedFarmAreaId (in case we temporarily fell back to an alternate Act 2 zone on TooManyInstances)
                if (!string.IsNullOrWhiteSpace(s.DedicatedFarmAreaId))
                    FarmTargetAreaId = s.DedicatedFarmAreaId;
                NeedFreshInstanceReset = true;
                SaveState();
                Log.InfoFormat("[FarmFallback] Dedicated farm run {0} complete (Lv{1}/{2}). Resetting '{3}' fresh!",
                    CompletedFarmRuns, playerLevel, s.DedicatedFarmTargetLevel, FarmTargetAreaId);
                return;
            }

            if (playerLevel > EntryLevel || CompletedFarmRuns >= TargetFarmRuns)
            {
                Log.InfoFormat("[FarmFallback] Level-up / farm target reached after {0} run(s) (Lv{1} -> Lv{2}). Returning to campaign progression!",
                    CompletedFarmRuns, EntryLevel, playerLevel);
                IsFarmModeActive = false;
                FarmTargetAreaId = null;
                BlockedAreaId = null;
                NeedFreshInstanceReset = false;
                CompletedFarmRuns = 0;
                SaveState();
            }
            else
            {
                NeedFreshInstanceReset = true;
                SaveState();
                Log.InfoFormat("[FarmFallback] Completed farm run {0} in '{1}' (still Lv{2}, target Lv{3}+). Portaling to town to vendor/upgrade and reset instance fresh!",
                    CompletedFarmRuns, FarmTargetAreaId, playerLevel, EntryLevel + 1);
            }
        }
    }

}
