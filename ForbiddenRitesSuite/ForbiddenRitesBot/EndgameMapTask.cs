using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using DreamPoeBot.Common;
using DreamPoeBot.Loki.Bot;
using DreamPoeBot.Loki.Bot.Pathfinding;
using DreamPoeBot.Loki.Common;
using DreamPoeBot.Loki.Coroutine;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.GameData;
using DreamPoeBot.Loki.Game.Objects;
using log4net;

namespace ForbiddenRitesSuite.Bot
{
    /// <summary>
    /// Handles in-map endgame execution:
    /// - Reloads ExilePather on AreaHash change
    /// - Engages targetable Unique map bosses (yielding to <= 35f loot/POIs, with 20s stall timeout)
    /// - Ensures >= 90% monster clear, unactivated Precursor Beacon guard, Delirium finish + 2s settle, and clean portal exit
    /// </summary>
    public class EndgameMapTask : ITask
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();
        private uint _lastAreaHash;
        private string _lastAreaName = string.Empty;
        private uint _lastScorecardMapHash;
        private string _lastScorecardMapName = string.Empty;
        private uint _deliriumFinishedAreaHash;
        private int _deliriumFinishAttemptCount;
        private uint _deliriumFinishAttemptHash;
        private readonly Stopwatch _deliriumFinishCooldownSw = new Stopwatch();
        public const int MaxDeliriumFinishAttempts = 3;
        public const long DeliriumFinishRetryCooldownMs = 1500;
        private bool _sawBossInMap;
        private bool _sawActualMapBossInMap;
        private bool _bossKilledLogged;
        private bool _sawPositiveMonstersRemaining;
        private int _maxMonstersRemainingSeen;
        private int _trackedBossId;
        private float _bestBossDist = float.MaxValue;
        private Vector2i _lastBossPos = Vector2i.Zero;
        private readonly HashSet<int> _bossApproachTimedOutIds = new HashSet<int>();
        private readonly HashSet<int> _relayApproachTimedOutIds = new HashSet<int>();
        private readonly Stopwatch _relayApproachSw = new Stopwatch();
        private int _trackedRelayId;
        private float _bestRelayDist = float.MaxValue;
        private readonly Stopwatch _bossApproachSw = new Stopwatch();
        private readonly Stopwatch _bossKillSettleSw = new Stopwatch();
        private bool _sawBossDropsMaterialized;
        private bool _bossDropsSettled;
        private readonly Stopwatch _portalCooldownSw = new Stopwatch();
        private readonly Stopwatch _portalClearHostilesSw = new Stopwatch();
        private readonly Stopwatch _mapContentHoldLogSw = new Stopwatch();
        private readonly Stopwatch _mapContentHoldDurationSw = new Stopwatch();
        private readonly Stopwatch _frontierExhaustedHoldSw = new Stopwatch();
        private readonly Stopwatch _silentExitHoldSw = new Stopwatch();
        private readonly Stopwatch _silentExitHoldLogSw = new Stopwatch();
        private uint _mapContentHoldTimeoutLoggedHash;
        private uint _frontierExhaustedReleaseLoggedHash;
        private uint _silentExitTimeoutLoggedHash;
        private int _portalCastFailCount;
        private static uint _postBossAreaHash;

        public static void MarkPostBossAreaForTests(uint areaHash) => _postBossAreaHash = areaHash;
        public static bool IsPostBossInArea(uint areaHash) => areaHash != 0 && _postBossAreaHash == areaHash;

        public string Name => "EndgameMapTask";
        public string Description => "Executes endgame map >=90% clearing, boss tracking, Precursor Beacon guard, Delirium finish, and clean portal exit.";
        public string Author => "ForbiddenRites";
        public string Version => "2.1.0";

        public void Start()
        {
            _lastAreaHash = 0;
            _lastAreaName = string.Empty;
            _lastScorecardMapHash = 0;
            _lastScorecardMapName = string.Empty;
            _deliriumFinishedAreaHash = 0;
            _deliriumFinishAttemptCount = 0;
            _deliriumFinishAttemptHash = 0;
            _deliriumFinishCooldownSw.Reset();
            _portalCastFailCount = 0;
            _sawBossInMap = false;
            _sawActualMapBossInMap = false;
            _bossKilledLogged = false;
            _sawPositiveMonstersRemaining = false;
            _maxMonstersRemainingSeen = 0;
            _trackedBossId = 0;
            _bestBossDist = float.MaxValue;
            _lastBossPos = Vector2i.Zero;
            _bossApproachTimedOutIds.Clear();
            _relayApproachTimedOutIds.Clear();
            _relayApproachSw.Reset();
            _trackedRelayId = 0;
            _bestRelayDist = float.MaxValue;
            _bossApproachSw.Reset();
            _bossKillSettleSw.Reset();
            _sawBossDropsMaterialized = false;
            _bossDropsSettled = false;
            _portalCooldownSw.Reset();
            _portalClearHostilesSw.Reset();
            _mapContentHoldDurationSw.Reset();
            _mapContentHoldLogSw.Reset();
            _mapContentHoldTimeoutLoggedHash = 0;
            _frontierExhaustedHoldSw.Reset();
            _silentExitHoldSw.Reset();
            _silentExitHoldLogSw.Reset();
            _frontierExhaustedReleaseLoggedHash = 0;
            _silentExitTimeoutLoggedHash = 0;
            SetBossBeelineActive(false);
        }
        public void Stop()
        {
            SetDeliriumFogSprintActive(false);
            SetBossBeelineActive(false);
        }
        public void Tick() { }

        public MessageResult Message(Message message) => MessageResult.Unprocessed;
        public Task<LogicResult> Logic(Logic logic) => Task.FromResult(LogicResult.Unprovided);

        private static readonly System.Reflection.PropertyInfo IsReturnToTownButtonShowingProp =
            typeof(LokiPoe.InGameState).GetProperty("IsReturnToTownButtonShowing", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        private static readonly System.Reflection.MethodInfo ReturnToTownMethod =
            typeof(LokiPoe.InGameState).GetMethod("ReturnToTown", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static, null, Type.EmptyTypes, null);

        public static bool SafeIsReturnToTownButtonShowing()
        {
            if (IsReturnToTownButtonShowingProp == null)
                return false;
            try
            {
                return IsReturnToTownButtonShowingProp.GetValue(null) is bool b && b;
            }
            catch
            {
                return false;
            }
        }

        public static bool SafeReturnToTown()
        {
            if (ReturnToTownMethod == null)
                return false;
            try
            {
                return ReturnToTownMethod.Invoke(null, null) is bool b && b;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsActualMapBoss(Monster m)
        {
            if (m == null) return false;
            try
            {
                if (m.IsMapBoss)
                    return true;
            }
            catch { }

            string meta = m.Metadata ?? string.Empty;
            return !meta.Contains("Exile", StringComparison.OrdinalIgnoreCase) &&
                   !meta.Contains("Delirium", StringComparison.OrdinalIgnoreCase) &&
                   !meta.Contains("Affliction", StringComparison.OrdinalIgnoreCase) &&
                   !meta.Contains("Breach", StringComparison.OrdinalIgnoreCase) &&
                   !meta.Contains("Abyss", StringComparison.OrdinalIgnoreCase) &&
                   !meta.Contains("Essence", StringComparison.OrdinalIgnoreCase);
        }

        public static bool TryReadCurrentBreachEncounter(out int activeBars, out int chargePct, out string waves)
        {
            activeBars = 0;
            chargePct = 0;
            waves = string.Empty;
            try
            {
                if (!LokiPoe.IsInGame)
                    return false;
                var containerProp = typeof(LokiPoe.InGameState.EncounterDisplayUi).GetProperty("ContainerElement", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
                    ?? typeof(LokiPoe.InGameState.EncounterDisplayUi).GetProperty("EncounterDisplayContainerElement", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                if (containerProp?.GetValue(null) is DreamPoeBot.Loki.Elements.EncounterDisplayContainerElement enc && enc.IsVisible)
                {
                    var bars = enc.BreachActiveBars;
                    activeBars = bars?.Count ?? 0;
                    if (bars != null && bars.Count > 0)
                        chargePct = (int)Math.Round((double)bars[0].FillPct);
                    waves = enc.BreachWaves ?? string.Empty;
                    return activeBars > 0 || !string.IsNullOrEmpty(waves) || chargePct > 0;
                }
                return false;
            }
            catch
            {
                return false;
            }
        }

        public static bool ShouldAbortPortalWaitOnDamage(int startHp, int startEs, int curHp, int curEs)
        {
            return (startEs > 0 && curEs < startEs - 150) || (startHp > 0 && curHp < startHp - 50);
        }

        public static bool IsCurrentAreaAbyss()
        {
            try { return LokiPoe.IsInGame && LokiPoe.CurrentWorldArea?.IsAbyssArea == true; }
            catch { return false; }
        }

        public static bool TryReturnViaNativeDestination()
        {
            try
            {
                if (!LokiPoe.IsInGame)
                    return false;
                var dest = LokiPoe.InGameState.ReturnDestination;
                if (dest == ReturnDestination.None)
                    return false;
                var text = dest.ToString();
                if (text.Contains("Ship", StringComparison.OrdinalIgnoreCase))
                    return LokiPoe.InGameState.ReturnToShip();
                if (text.Contains("Surface", StringComparison.OrdinalIgnoreCase))
                    return LokiPoe.InGameState.ReturnToSurface();
            }
            catch { }
            return false;
        }

        public async Task<bool> Run()
        {
            if (!BotManager.IsRunning || !LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
            {
                if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead)
                    SetBossBeelineActive(false);
                return false;
            }

            if (ConquerorsStrongholdTask.HasActiveConquerorsUi())
            {
                SetBossBeelineActive(false);
                await Coroutine.Sleep(100);
                return true;
            }

            var area = LokiPoe.CurrentWorldArea;
            if (area == null)
            {
                SetDeliriumFogSprintActive(false);
                SetBossBeelineActive(false);
                return false;
            }

            // Never treat Endgame League sub-areas (Abyssal Depths, Logbooks, Citadels) or Trial/Incursion/Hub zones
            // (IncursionHub/Vaal Ruins, IncursionTemple, G3_10/G3_10_Airlock Trial of Chaos, G2_13 Sekhemas, Endgame Hubs)
            // as regular Endgame Maps or stray campaign zones — even when area.IsMap == true!
            if (AtlasProgressionService.IsEndgameLeagueSubArea(area) ||
                AtlasProgressionService.IsEndgameExemptSpecialArea(area))
            {
                SetDeliriumFogSprintActive(false);
                uint subHash = LokiPoe.LocalData.AreaHash;
                if (subHash != 0 && subHash != _lastAreaHash)
                {
                    SetBossBeelineActive(false);
                    _lastAreaHash = subHash;
                    ForbiddenRitesBot.EnsureExilePatherLoadedForCurrentArea();
                    AtlasProgressionService.ScanCurrentAreaPreloads(subHash);
                    Log.InfoFormat("[EndgameMapTask] Entered Endgame League/Trial Sub-Area '{0}' (Id={1}, IsMap={2}) — yielding to specialized/sub-area tasks.",
                        area.Name, area.Id, area.IsMap);
                }
                return false;
            }

            if (!area.IsMap)
            {
                SetDeliriumFogSprintActive(false);

                if (area.IsTown || area.IsHideoutArea)
                {
                    SetBossBeelineActive(false);
                    _lastAreaHash = 0;
            _lastAreaName = string.Empty;
            _lastScorecardMapHash = 0;
            _lastScorecardMapName = string.Empty;
                    _portalCastFailCount = 0;
                    _mapContentHoldDurationSw.Reset();
                }

                if (!area.IsTown && !area.IsHideoutArea &&
                    !FarmFallbackCoordinator.IsFarmModeActive &&
                    !(ForbiddenRitesSettings.Instance?.EnableDedicatedFarm ?? false) &&
                    AtlasProgressionService.IsEndgameUnlocked())
                {
                    SetBossBeelineActive(false);
                    var portal = LokiPoe.ObjectManager.GetObjectsByType<Portal>()
                        .Where(p => p != null && p.IsValid && p.IsTargetable && p.Distance <= 45f)
                        .OrderBy(p => p.Distance)
                        .FirstOrDefault();

                    if (portal != null)
                    {
                        if (portal.Distance > 15f && PlayerMoverManager.Current != null)
                        {
                            PlayerMoverManager.Current.MoveTowards(portal.Position);
                            return true;
                        }
                        ForbiddenRitesSuite.Bot.TownVendorAndStashTask.SkipNextReturnPortal = true;
                        Log.InfoFormat("[EndgameMapTask] Exiting non-map campaign zone '{0}' to Endgame Town via Portal.", area.Name);
                        await Coroutines.InteractWith(portal, false);
                        await Coroutine.Sleep(600);
                        return true;
                    }

                    if (!_portalCooldownSw.IsRunning || _portalCooldownSw.ElapsedMilliseconds >= 5000)
                    {
                        _portalCooldownSw.Restart();
                        ForbiddenRitesSuite.Bot.TownVendorAndStashTask.SkipNextReturnPortal = true;
                        Log.InfoFormat("[EndgameMapTask] Non-map zone '{0}' with Endgame unlocked — casting Town Portal.", area.Name);
                        LokiPoe.ProcessHookManager.ClearAllKeyStates();
                        await Coroutines.FinishCurrentAction(true);
                        await Coroutine.Sleep(150);
                        LokiPoe.InGameState.OpenPortal();

                        Portal spawnedNonMapPortal = null;
                        for (int i = 0; i < 16; i++)
                        {
                            await Coroutine.Sleep(200);
                            if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead)
                                return true;
                            spawnedNonMapPortal = LokiPoe.ObjectManager.GetObjectsByType<Portal>()
                                .Where(p => p != null && p.IsValid && p.IsTargetable && p.Distance <= 40f)
                                .OrderBy(p => p.Distance)
                                .FirstOrDefault();
                            if (spawnedNonMapPortal != null)
                                break;
                        }

                        if (spawnedNonMapPortal != null && spawnedNonMapPortal.Distance <= 16f)
                        {
                            Log.InfoFormat("[EndgameMapTask] Exiting non-map campaign zone '{0}' to Endgame Town via newly cast Portal.", area.Name);
                            await Coroutines.InteractWith(spawnedNonMapPortal, false);
                            await Coroutine.Sleep(600);
                        }
                        return true;
                    }
                    // Stand still while portal cast/cooldown is active so ZoneExplorerTask never walks and cancels the 2.5s channel!
                    await Coroutine.Sleep(120);
                    return true;
                }
                return false;
            }

            uint currentHash = LokiPoe.LocalData.AreaHash;
            bool deliriumActive = AtlasProgressionService.IsTimedDeliriumMirrorSprintActive();
            SetDeliriumFogSprintActive(deliriumActive);
            if (currentHash != 0 && currentHash != _lastAreaHash)
            {
                SetBossBeelineActive(false);
                if (_lastScorecardMapHash != 0 && _lastScorecardMapHash != currentHash)
                {
                    AtlasProgressionService.RefreshDeliriumScorecardState(_lastScorecardMapHash);
                    AtlasProgressionService.LogPoiScorecard(_lastScorecardMapHash, _lastScorecardMapName, "AreaChanged");
                }
                _lastAreaHash = currentHash;
                _lastAreaName = area.Name ?? string.Empty;
                _lastScorecardMapHash = currentHash;
                _lastScorecardMapName = _lastAreaName;
                AtlasProgressionService.ScanCurrentAreaPreloads(currentHash);
                _sawBossInMap = false;
                _sawActualMapBossInMap = false;
                _bossKilledLogged = false;
                _sawPositiveMonstersRemaining = false;
                _maxMonstersRemainingSeen = 0;
                _trackedBossId = 0;
                _bestBossDist = float.MaxValue;
                _lastBossPos = Vector2i.Zero;
                _bossApproachTimedOutIds.Clear();
            _relayApproachTimedOutIds.Clear();
            _relayApproachSw.Reset();
            _trackedRelayId = 0;
            _bestRelayDist = float.MaxValue;
                _bossApproachSw.Reset();
                _bossKillSettleSw.Reset();
                _sawBossDropsMaterialized = false;
                _bossDropsSettled = false;
                _portalCooldownSw.Reset();
            _portalClearHostilesSw.Reset();
                _mapContentHoldDurationSw.Reset();
                _deliriumFinishAttemptCount = 0;
                _deliriumFinishAttemptHash = currentHash;
                _deliriumFinishCooldownSw.Reset();
                if (MapSessionStateStore.TryGet(currentHash, out var persistedMap) && persistedMap.DeliriumFinished)
                    _deliriumFinishedAreaHash = currentHash;
                MapDeviceTask.NotifyEnteredMapInstance();
                ForbiddenRitesBot.EnsureExilePatherLoadedForCurrentArea();
                Log.InfoFormat("[EndgameMapTask] Entered Endgame Map '{0}' (Id={1}, Phase={2}, BossRush={3}).",
                    area.Name, area.Id, AtlasProgressionService.CurrentPhase, AtlasProgressionService.IsActiveNodeTravelBossRush);
            }

            AtlasProgressionService.RefreshDeliriumScorecardState(currentHash);

            // Yield to NpcDialogTask / LootAndInteractTask when in-map reward/league UIs are open (Elder Madox, Ritual Favors, Well of Souls)
            if (LokiPoe.InGameState.RewardUi.IsOpened ||
                LokiPoe.InGameState.NpcDialogUi.IsOpened ||
                LokiPoe.InGameState.NPCBuyWindowUi.IsOpened ||
                LokiPoe.InGameState.RitualFavorsUi.IsOpened ||
                LokiPoe.InGameState.TheGenesisTreeUi.IsOpened)
            {
                return false;
            }

            // Track alive targetable Unique map boss (including dormant/submerged bosses with IsHidden=true that wake at <=22f)
            var boss = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                .Where(m => m != null && m.IsValid && !m.IsDead && m.IsHostile && m.Rarity == Rarity.Unique &&
                            m.IsTargetable &&
                            !ForbiddenRitesSuite.Routine.ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m) &&
                            (!m.IsHidden || !ForbiddenRitesSuite.Routine.ForbiddenRitesRoutine.IsDamageImmune(m)))
                .OrderBy(m => m.IsHidden ? 1 : 0)
                .ThenBy(m => m.Distance)
                .FirstOrDefault();

            bool isLongRangeUniqueBossBeeline = boss != null &&
                !(ZoneExplorerTask.TryGetActiveAzmeriWispTether(out Vector2i bossBeelineWispPos, out _, out _) &&
                  boss.Position.Distance(bossBeelineWispPos) > 55f) &&
                boss.Distance > (boss.IsHidden ? 20f : 35f) &&
                !_bossApproachTimedOutIds.Contains(boss.Id);
            bool hasLongRangeBossIcon = HasLongRangeLiveBossMinimapIcon(LokiPoe.MyPosition);
            SetBossBeelineActive(!_bossKilledLogged &&
                (AtlasProgressionService.IsActiveNodeTravelBossRush ||
                 deliriumActive ||
                 isLongRangeUniqueBossBeeline ||
                 hasLongRangeBossIcon));

            if (boss != null)
            {
                if (!boss.IsHidden)
                {
                    _sawBossInMap = true;
                    if (IsActualMapBoss(boss))
                    {
                        _sawActualMapBossInMap = true;
                        _bossKilledLogged = false;
                    }
                    _lastBossPos = boss.Position;
                    _bossKillSettleSw.Restart();
                    _sawBossDropsMaterialized = false;
                    _bossDropsSettled = false;
                }

                // Azmeri Wisp Tether Leash: never abandon an active Wisp trail to beeline to a distant (> 55f) map boss!
                bool holdForWispTether = ZoneExplorerTask.TryGetActiveAzmeriWispTether(out Vector2i activeWispPos, out _, out _) &&
                                         boss.Position.Distance(activeWispPos) > 55f;

                float bossApproachStopDist = boss.IsHidden ? 20f : 35f;
                if (!holdForWispTether && boss.Distance > bossApproachStopDist && !_bossApproachTimedOutIds.Contains(boss.Id))
                {
                    if (_trackedBossId != boss.Id)
                    {
                        _trackedBossId = boss.Id;
                        _bestBossDist = boss.Distance;
                        _bossApproachSw.Restart();
                    }
                    else if (boss.Distance < _bestBossDist - 8f)
                    {
                        _bestBossDist = boss.Distance;
                        _bossApproachSw.Restart();
                    }
                    else if (!_bossApproachSw.IsRunning)
                    {
                        _bossApproachSw.Start();
                    }

                    if (_bossApproachSw.ElapsedMilliseconds >= 20_000)
                    {
                        _bossApproachTimedOutIds.Add(boss.Id);
                        _bossApproachSw.Reset();
                        Log.WarnFormat("[EndgameMapTask] Approaching Unique boss '{0}' stalled for 20s (dist={1:F1}); yielding to Loot/ZoneExplorer.",
                            boss.Name, boss.Distance);
                    }
                    else
                    {
                        bool deliriumBossRush = AtlasProgressionService.IsTimedDeliriumMirrorSprintActive();
                        bool hasNearbyLootOrPoi35 = !deliriumBossRush && (
                            LokiPoe.ObjectManager.GetObjectsByType<WorldItem>()
                                .Any(w => w != null && w.IsValid && w.IsTargetable &&
                                          (w.HasVisibleHighlightLabel || LootAndInteractTask.IsAlwaysLootableEvenWhenLabelHidden(w.Item)) &&
                                          w.Distance <= 35f) ||
                            LokiPoe.ObjectManager.GetObjectsByType<Shrine>()
                                .Any(s => s != null && s.IsValid && s.IsTargetable && !s.IsDeactivated && s.Distance <= 35f) ||
                            LokiPoe.ObjectManager.GetObjectsByType<Chest>()
                                .Any(c => c != null && c.IsValid && c.IsTargetable && !c.IsOpened && !c.IsLocked && !c.OpensOnDamage &&
                                          LootAndInteractTask.IsHighValueOrQuestChest(c) &&
                                          c.Distance <= 35f) ||
                            LokiPoe.ObjectManager.GetObjectsByType<Npc>()
                                .Any(n => n != null && n.IsValid && n.IsTargetable && n.Distance <= 35f &&
                                          ((n.Name ?? string.Empty).Contains("Madox", StringComparison.OrdinalIgnoreCase) || n.HasNpcFloatingIcon)));

                        if (!hasNearbyLootOrPoi35 &&
                            ExilePather.PathDistance(LokiPoe.MyPosition, boss.Position) < 1_000_000f &&
                            PlayerMoverManager.Current != null &&
                            PlayerMoverManager.Current.MoveTowards(boss.Position))
                        {
                            return true;
                        }
                    }
                }
            }
            else if (_sawBossInMap && !_bossKilledLogged)
            {
                bool anyDormantBossAlive = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                    .Any(m => m != null && m.IsValid && !m.IsDead && m.IsHostile && m.Rarity == Rarity.Unique &&
                              !ForbiddenRitesSuite.Routine.ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m) &&
                              (!_sawActualMapBossInMap || IsActualMapBoss(m)));
                bool mapCompletedEarly = false;
                try { mapCompletedEarly = LokiPoe.InstanceInfo.IsMapCompleted; } catch { }
                if (!anyDormantBossAlive || (_sawActualMapBossInMap && mapCompletedEarly))
                {
                    _bossKilledLogged = true;
                    bool mapCompletedNow = false;
                    try { mapCompletedNow = LokiPoe.InstanceInfo.IsMapCompleted; } catch { }
                    bool hasRemainingBossIcon = false;
                    try
                    {
                        hasRemainingBossIcon = LokiPoe.InstanceInfo.MinimapIcons.Any(i =>
                            i != null && i.MinimapIcon != null &&
                            (i.MinimapIcon.Name ?? string.Empty).Contains("Boss", StringComparison.OrdinalIgnoreCase) &&
                            i.NetworkObject is Monster bm && bm.IsValid && !bm.IsDead);
                    }
                    catch { }
                    if (_sawActualMapBossInMap && (mapCompletedNow || !hasRemainingBossIcon) &&
                        CanAttemptDeliriumFinish(currentHash) && AtlasProgressionService.IsRealDeliriumEncounterActive())
                    {
                        Log.InfoFormat("[EndgameMapTask] Map Boss defeated under timed Delirium Mirror in '{0}' — attempting to end Delirium encounter so rewards drop before POI sweep!", area.Name);
                        await TryFinishAndVerifyDeliriumAsync(currentHash);
                    }
                    _bossKillSettleSw.Restart();
                    _sawBossDropsMaterialized = false;
                    _bossDropsSettled = false;
                    _postBossAreaHash = currentHash;
                    Log.InfoFormat("[EndgameMapTask] Unique map boss defeated in '{0}' — holding 4.8s at {1} for delayed boss loot fountain.",
                        area.Name, _lastBossPos);
                }
            }

            // Retry ending Delirium after boss death if attempt 1/3 was still fading out or hit cooldown
            if (_bossKilledLogged && _sawActualMapBossInMap &&
                CanAttemptDeliriumFinish(currentHash) && AtlasProgressionService.IsRealDeliriumEncounterActive())
            {
                await TryFinishAndVerifyDeliriumAsync(currentHash);
            }

            // Active Boss-Death Loot-Settle Guard (before hasUncompletedMapContent / ZoneExplorerTask can sprint away!):
            // Hold position at _lastBossPos while the boss death animation plays; immediately yield to LootAndInteractTask
            // whenever boss drops materialize within <= 55f, and release immediately once materialized drops are looted.
            if (_bossKilledLogged && !_bossDropsSettled && _bossKillSettleSw.IsRunning && _bossKillSettleSw.ElapsedMilliseconds < 4800)
            {
                bool bossDropsMaterialized = LokiPoe.ObjectManager.GetObjectsByType<WorldItem>()
                    .Any(w => w != null && w.IsValid && w.IsTargetable && w.Distance <= 55f &&
                              (w.HasVisibleHighlightLabel || LootAndInteractTask.IsAlwaysLootableEvenWhenLabelHidden(w.Item)) &&
                              LootAndInteractTask.ShouldPickUpItem(w.Item, ForbiddenRitesSettings.Instance));
                if (bossDropsMaterialized)
                {
                    _sawBossDropsMaterialized = true;
                    return false;
                }

                if (_sawBossDropsMaterialized && _bossKillSettleSw.ElapsedMilliseconds >= 2500)
                {
                    _bossDropsSettled = true;
                }
                else
                {
                    if (_lastBossPos != Vector2i.Zero && LokiPoe.MyPosition.Distance(_lastBossPos) > 16f && PlayerMoverManager.Current != null)
                    {
                        PlayerMoverManager.Current.MoveTowards(_lastBossPos);
                        return true;
                    }

                    LokiPoe.ProcessHookManager.ClearAllKeyStates();
                    await Coroutine.Sleep(120);
                    return true;
                }
            }

            // Post-Boss Precursor Relay (AtlasPointDoodad) Guard:
            // Even if the rest of the map isn't 90% cleared yet (e.g. remaining Rituals), claim the boss's
            // Precursor Relay for the Atlas passive point before ZoneExplorerTask sprints away!
            if (_bossKilledLogged && _bossKillSettleSw.IsRunning && _bossKillSettleSw.ElapsedMilliseconds < 45000)
            {
                var unactivatedRelay = LokiPoe.ObjectManager.Objects
                    .Where(o => o != null && o.IsValid && o.IsTargetable &&
                                !_relayApproachTimedOutIds.Contains(o.Id) &&
                                (o.Distance <= 180f || (_lastBossPos != Vector2i.Zero && o.Position.Distance(_lastBossPos) <= 140f)) &&
                                !LootAndInteractTask.IsStateMachineActivated(o) &&
                                ((o.Metadata ?? string.Empty).Contains("AtlasPointDoodad", StringComparison.OrdinalIgnoreCase) ||
                                 (o.Name ?? string.Empty).Contains("Precursor Relay", StringComparison.OrdinalIgnoreCase)))
                    .OrderBy(o => o.Distance)
                    .FirstOrDefault();
                if (unactivatedRelay != null)
                {
                    if (_trackedRelayId != unactivatedRelay.Id)
                    {
                        _trackedRelayId = unactivatedRelay.Id;
                        _bestRelayDist = unactivatedRelay.Distance;
                        _relayApproachSw.Restart();
                    }
                    else if (unactivatedRelay.Distance < _bestRelayDist - 12f)
                    {
                        _bestRelayDist = unactivatedRelay.Distance;
                        _relayApproachSw.Restart();
                    }
                    else if (_relayApproachSw.IsRunning && _relayApproachSw.ElapsedMilliseconds >= 12000)
                    {
                        _relayApproachTimedOutIds.Add(unactivatedRelay.Id);
                        _relayApproachSw.Reset();
                        Log.WarnFormat("[EndgameMapTask] Precursor Relay '{0}' (Id={1}) stalled for >=12s at dist={2:F1}; blacklisting to prevent PingPongPathing.",
                            unactivatedRelay.Name, unactivatedRelay.Id, unactivatedRelay.Distance);
                        return false;
                    }

                    bool hasLootToPickFirst = LokiPoe.ObjectManager.GetObjectsByType<WorldItem>()
                        .Any(w =>
                        {
                            if (w == null || !w.IsValid || !w.IsTargetable || w.Distance > 95f) return false;
                            bool hasLabel = false;
                            try { hasLabel = w.HasVisibleHighlightLabel; } catch { }
                            return hasLabel || LootAndInteractTask.IsAlwaysLootableEvenWhenLabelHidden(w.Item);
                        });
                    if (hasLootToPickFirst)
                        return false;

                    if (unactivatedRelay.Distance > 22f && PlayerMoverManager.Current != null)
                    {
                        PlayerMoverManager.Current.MoveTowards(unactivatedRelay.Position);
                        return true;
                    }
                    // Within 22f: yield to LootAndInteractTask so it clicks the Precursor Relay immediately.
                    return false;
                }
            }

            int monstersRemaining = -1;
            bool nativeIsMapCompleted = false;
            try
            {
                nativeIsMapCompleted = LokiPoe.InstanceInfo.IsMapCompleted;
            }
            catch { }

            if (AtlasProgressionService.TryParseMonstersRemaining(out int parsedMonstersRemaining))
            {
                monstersRemaining = parsedMonstersRemaining;
            }

            if (monstersRemaining > 0 && monstersRemaining < 2000)
            {
                _sawPositiveMonstersRemaining = true;
                if (monstersRemaining > _maxMonstersRemainingSeen)
                    _maxMonstersRemainingSeen = monstersRemaining;
            }

            bool frontierExhausted = ZoneExplorerTask.HasExhaustedCurrentZoneExploration(currentHash);

            bool atlasNodeCompleted = false;
            try { atlasNodeCompleted = LokiPoe.InGameState.AtlasUi.CurrentAtlasNode?.IsCompleted == true; } catch { }

            bool precursorTowerQuestDone = false;
            if (string.Equals(area.Id, "MapUniqueInitialTower", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var qs = LokiPoe.InGameState.GetCurrentQuestStates();
                    if (qs != null && qs.TryGetValue("EndgameQuestInvestigateTower", out var qEntry) &&
                        qEntry.Value != null &&
                        ((qEntry.Value.QuestStateText ?? string.Empty).Contains("Doryani", StringComparison.OrdinalIgnoreCase) ||
                         qEntry.Value.Id == 146 || qEntry.Value.Id == 255) &&
                        !LokiPoe.ObjectManager.GetObjectsByType<Npc>().Any(n =>
                            n != null && n.IsValid && n.IsTargetable && n.HasNpcFloatingIcon && n.Distance <= 95f &&
                            (n.Name ?? string.Empty).Contains("Doryani", StringComparison.OrdinalIgnoreCase)))
                    {
                        precursorTowerQuestDone = true;
                    }
                    else if (frontierExhausted)
                    {
                        var beacon = LokiPoe.ObjectManager.Objects.FirstOrDefault(o =>
                            o != null && o.IsValid &&
                            ((o.Metadata ?? string.Empty).Contains("TowerCompletion", StringComparison.OrdinalIgnoreCase) ||
                             (o.Name ?? string.Empty).Contains("Precursor Beacon", StringComparison.OrdinalIgnoreCase)));
                        if (beacon != null && (!beacon.IsTargetable || LootAndInteractTask.IsStateMachineActivated(beacon)))
                            precursorTowerQuestDone = true;
                    }
                }
                catch { }
            }

            bool isObjectiveComplete = nativeIsMapCompleted ||
                                       (area.Name != null && area.Name.Contains("(Completed)", StringComparison.OrdinalIgnoreCase)) ||
                                       atlasNodeCompleted ||
                                       precursorTowerQuestDone ||
                                       (_sawPositiveMonstersRemaining && monstersRemaining == 0);

            if (frontierExhausted && !isObjectiveComplete)
            {
                bool hasPendingRareOrMechanic = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                    .Any(m => m != null && m.IsValid && !m.IsDead && m.IsHostile && m.Rarity >= Rarity.Rare &&
                              !_bossApproachTimedOutIds.Contains(m.Id) &&
                              (!m.IsHidden || m.Rarity == Rarity.Unique) &&
                              !ForbiddenRitesSuite.Routine.ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m)) ||
                    LokiPoe.ObjectManager.Objects.Any(o =>
                        o != null && o.IsValid && o.IsTargetable &&
                        (((o.Metadata ?? string.Empty).Contains("Expedition2Encounter", StringComparison.OrdinalIgnoreCase) &&
                          !ExpeditionRuneshapeTask.IsRemnantCompletedOrBlacklisted(o.Id, o.Position)) ||
                         ((o.Metadata ?? string.Empty).Contains("ExpeditionDetonator", StringComparison.OrdinalIgnoreCase) &&
                          !ExpeditionRuneshapeTask.IsClassicExpeditionCompletedNear(o.Position)))) ||
                    LootAndInteractTask.HasActiveBreachEncounter(currentHash, LokiPoe.Me.Position, out _) ||
                    LootAndInteractTask.HasActiveAbyssEncounter(currentHash, LokiPoe.Me.Position, out _);
                long frontierHoldCapMs = hasPendingRareOrMechanic ? 45000 : 25000;

                if (!_frontierExhaustedHoldSw.IsRunning)
                    _frontierExhaustedHoldSw.Start();
                if (_frontierExhaustedHoldSw.ElapsedMilliseconds >= frontierHoldCapMs)
                {
                    if (_frontierExhaustedReleaseLoggedHash != currentHash)
                    {
                        _frontierExhaustedReleaseLoggedHash = currentHash;
                        Log.WarnFormat("[EndgameMapTask] Frontier exhausted for {0}s in '{1}' with IsMapCompleted=False (MonstersRemaining={2}) — releasing map exit to prevent STATIONARY_STALL.",
                            frontierHoldCapMs / 1000, area.Name, monstersRemaining);
                    }
                    isObjectiveComplete = true;
                }
            }
            else
            {
                _frontierExhaustedHoldSw.Reset();
            }

            AtlasProgressionService.GetUncompletedMapContentObjectives(out var uncompletedMapContent, out _);
            if (AtlasProgressionService.IsActiveNodeTravelBossRush && nativeIsMapCompleted)
            {
                // Travel-node BossRush: once map/boss is complete, don't hold exit for optional Expedition/Ritual side objectives.
                uncompletedMapContent.RemoveAll(c =>
                    c.Contains("Verisium", StringComparison.OrdinalIgnoreCase) ||
                    c.Contains("Expedition", StringComparison.OrdinalIgnoreCase) ||
                    c.Contains("Ritual", StringComparison.OrdinalIgnoreCase));
            }
            bool hasUncompletedMapContent = uncompletedMapContent.Count > 0 && !frontierExhausted;
            if (isObjectiveComplete && hasUncompletedMapContent)
            {
                bool hasLiveRareOrUniqueInMap = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                    .Any(m => m != null && m.IsValid && !m.IsDead && m.IsHostile && m.Rarity >= Rarity.Rare &&
                              !_bossApproachTimedOutIds.Contains(m.Id) &&
                              (!m.IsHidden || m.Rarity == Rarity.Unique) &&
                              !ForbiddenRitesSuite.Routine.ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m));
                bool hasLiveBossOrRareMinimapIcon = false;
                try
                {
                    hasLiveBossOrRareMinimapIcon = LokiPoe.InstanceInfo.MinimapIcons.Any(i =>
                        i != null && i.MinimapIcon != null &&
                        (((i.MinimapIcon.Name ?? string.Empty).Contains("Boss", StringComparison.OrdinalIgnoreCase)) ||
                         ((i.MinimapIcon.Name ?? string.Empty).Contains("Rare", StringComparison.OrdinalIgnoreCase))) &&
                        (i.NetworkObject == null || !i.NetworkObject.IsValid || !(i.NetworkObject is Monster bm) || !bm.IsDead));
                }
                catch { }
                bool hasUncompletedRuneshapeObj = false;
                try
                {
                    hasUncompletedRuneshapeObj = LokiPoe.ObjectManager.Objects.Any(o =>
                        o != null && o.IsValid && o.IsTargetable &&
                        (o.Metadata ?? string.Empty).Contains("Expedition2Encounter", StringComparison.OrdinalIgnoreCase) &&
                        !ExpeditionRuneshapeTask.IsRemnantCompletedOrBlacklisted(o.Id, o.Position));
                }
                catch { }
                bool onlyPhantomKillOrBossContent = nativeIsMapCompleted &&
                    uncompletedMapContent.All(c =>
                        (c.Contains("Rare Monster", StringComparison.OrdinalIgnoreCase) && !hasLiveRareOrUniqueInMap && !hasLiveBossOrRareMinimapIcon) ||
                        (c.Contains("Slay", StringComparison.OrdinalIgnoreCase) && c.Contains("Boss", StringComparison.OrdinalIgnoreCase) && _bossKilledLogged && !hasLiveRareOrUniqueInMap) ||
                        (c.Contains("Verisium Remnants", StringComparison.OrdinalIgnoreCase) && !hasUncompletedRuneshapeObj));
                long mapContentHoldCapMs = onlyPhantomKillOrBossContent ? 12000L : 90000L;

                if (!_mapContentHoldDurationSw.IsRunning)
                    _mapContentHoldDurationSw.Start();
                if (_mapContentHoldDurationSw.ElapsedMilliseconds >= mapContentHoldCapMs)
                {
                    if (_mapContentHoldTimeoutLoggedHash != _lastAreaHash)
                    {
                        _mapContentHoldTimeoutLoggedHash = _lastAreaHash;
                        Log.WarnFormat("[EndgameMapTask] MapContent hold timed out after {0}s in '{1}' (Uncompleted=[{2}]); releasing map exit.",
                            mapContentHoldCapMs / 1000L, area.Name, string.Join("; ", uncompletedMapContent));
                    }
                    hasUncompletedMapContent = false;
                }
            }
            else
            {
                _mapContentHoldDurationSw.Reset();
            }

            if (isObjectiveComplete && hasUncompletedMapContent)
            {
                if (!_mapContentHoldLogSw.IsRunning || _mapContentHoldLogSw.ElapsedMilliseconds >= 5000)
                {
                    _mapContentHoldLogSw.Restart();
                    Log.InfoFormat("[EndgameMapTask] Holding map exit in '{0}' — MonstersRemaining={1}, UncompletedMapContent=[{2}].",
                        area.Name,
                        monstersRemaining,
                        uncompletedMapContent.Count > 0 ? string.Join("; ", uncompletedMapContent) : "None");
                }
                return false;
            }

            if (isObjectiveComplete)
            {
                SetBossBeelineActive(false);
                // Hold if boss loot settle (< 3.5s), Rare/Unique monster nearby, unlooted visible item nearby, or unactivated Precursor Beacon nearby
                if (_sawBossInMap && !_bossDropsSettled && _bossKillSettleSw.IsRunning && _bossKillSettleSw.ElapsedMilliseconds < 3500)
                    return false;

                bool hasNearbyRareOrBoss = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                    .Any(m => m != null && m.IsValid && !m.IsDead && m.IsHostile && m.Distance <= 85f && m.Rarity >= Rarity.Rare &&
                              !_bossApproachTimedOutIds.Contains(m.Id) &&
                              (!m.IsHidden || m.Rarity == Rarity.Unique) &&
                              !ForbiddenRitesSuite.Routine.ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m));

                bool hasUnactivatedTowerBeacon = LokiPoe.ObjectManager.Objects
                    .Any(o => o != null && o.IsValid && o.IsTargetable &&
                              !_relayApproachTimedOutIds.Contains(o.Id) &&
                              (o.Distance <= 140f || (_lastBossPos != Vector2i.Zero && o.Position.Distance(_lastBossPos) <= 85f)) &&
                              !LootAndInteractTask.IsStateMachineActivated(o) &&
                              ((o.Metadata ?? string.Empty).Contains("TowerCompletion", StringComparison.OrdinalIgnoreCase) ||
                               (o.Metadata ?? string.Empty).Contains("AtlasPointDoodad", StringComparison.OrdinalIgnoreCase) ||
                               (o.Metadata ?? string.Empty).Contains("BossLeaguePrecursorBeacon", StringComparison.OrdinalIgnoreCase) ||
                               (o.Name ?? string.Empty).Contains("Precursor Beacon", StringComparison.OrdinalIgnoreCase) ||
                               (o.Name ?? string.Empty).Contains("Precursor Relay", StringComparison.OrdinalIgnoreCase)));

                bool hasNearbyQuestDoryani = AtlasProgressionService.IsPrecursorTowerOrFortressArea(area.Id, area.Name) &&
                    LokiPoe.ObjectManager.GetObjectsByType<Npc>()
                        .Any(n => n != null && n.IsValid && n.IsTargetable && n.HasNpcFloatingIcon && n.Distance <= 95f &&
                                  (n.Name ?? string.Empty).Contains("Doryani", StringComparison.OrdinalIgnoreCase));

                bool hasNearbyVisibleLoot = LootAndInteractTask.HasNearbyLootableWorldItem(60f);

                bool hasUninspectedRitual = LootAndInteractTask.HasUninspectedRitualFavorsReady(currentHash);

                bool hasNearbyUnfinishedPoi =
                    LokiPoe.ObjectManager.GetObjectsByType<Chest>()
                        .Any(c => c != null && c.IsValid && c.IsTargetable && !c.IsOpened && !c.IsLocked && !c.OpensOnDamage &&
                                  LootAndInteractTask.IsHighValueOrQuestChest(c) &&
                                  c.Distance <= 85f) ||
                    LokiPoe.ObjectManager.GetObjectsByType<Shrine>()
                        .Any(s => s != null && s.IsValid && s.IsTargetable && !s.IsDeactivated && s.Distance <= 65f) ||
                    (!LootAndInteractTask.HasClaimedElderMadoxInCurrentArea() &&
                     LokiPoe.ObjectManager.GetObjectsByType<Npc>()
                        .Any(n => n != null && n.IsValid && n.IsTargetable && n.Distance <= 95f &&
                                  (n.Name ?? string.Empty).Contains("Madox", StringComparison.OrdinalIgnoreCase))) ||
                    (!ZoneExplorerTask.HasCompletedSubAreaForMap(currentHash) &&
                     LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                        .Any(at => at != null && at.IsValid && at.IsTargetable && at.Distance <= 180f &&
                                   (((at.Metadata ?? string.Empty).Contains("AbyssSubAreaTransition", StringComparison.OrdinalIgnoreCase)) ||
                                    ((at.Name ?? string.Empty).Contains("Abyssal Depths", StringComparison.OrdinalIgnoreCase))))) ||
                    LootAndInteractTask.HasActiveAbyssEncounter(currentHash, LokiPoe.MyPosition, out _) ||
                    LootAndInteractTask.HasActiveStrongboxEncounter(currentHash, LokiPoe.MyPosition);

                string exitHoldReason = hasNearbyRareOrBoss ? "NearbyRareOrBoss"
                    : hasUnactivatedTowerBeacon ? "UnactivatedTowerBeacon"
                    : hasNearbyQuestDoryani ? "QuestDoryaniDialog"
                    : hasNearbyVisibleLoot ? "NearbyVisibleLoot"
                    : hasUninspectedRitual ? "UninspectedRitualFavors"
                    : hasNearbyUnfinishedPoi ? "NearbyUnfinishedPoi"
                    : null;

                if (exitHoldReason != null)
                {
                    if (!_silentExitHoldSw.IsRunning)
                        _silentExitHoldSw.Start();

                    long holdTimeoutMs = (string.Equals(exitHoldReason, "UnactivatedTowerBeacon", StringComparison.Ordinal) ||
                                          string.Equals(exitHoldReason, "QuestDoryaniDialog", StringComparison.Ordinal)) ? 15000 : 10000;
                    if (frontierExhausted && _silentExitHoldSw.ElapsedMilliseconds >= holdTimeoutMs)
                    {
                        if (_silentExitTimeoutLoggedHash != currentHash)
                        {
                            _silentExitTimeoutLoggedHash = currentHash;
                            Log.WarnFormat("[EndgameMapTask] Exit hold '{0}' timed out after 10s with frontier exhausted in '{1}' — releasing map exit to prevent STATIONARY_STALL.",
                                exitHoldReason, area.Name);
                        }
                    }
                    else
                    {
                        if (!_silentExitHoldLogSw.IsRunning || _silentExitHoldLogSw.ElapsedMilliseconds >= 5000)
                        {
                            _silentExitHoldLogSw.Restart();
                            Log.InfoFormat("[EndgameMapTask] Holding map exit in '{0}' ({1}, FrontierExhausted={2}, HoldElapsed={3:F1}s).",
                                area.Name, exitHoldReason, frontierExhausted, _silentExitHoldSw.ElapsedMilliseconds / 1000.0);
                        }
                        return false;
                    }
                }
                else
                {
                    _silentExitHoldSw.Reset();
                }

                // End active Delirium encounter once per map so splinters/Distilled Emotions drop before looting & portaling out
                try
                {
                    if (_deliriumFinishedAreaHash != currentHash && AtlasProgressionService.IsRealDeliriumEncounterActive())
                    {
                        if (CanAttemptDeliriumFinish(currentHash))
                        {
                            Log.InfoFormat("[EndgameMapTask] Finishing active Delirium encounter in '{0}' and verifying termination...", area.Name);
                            await TryFinishAndVerifyDeliriumAsync(currentHash);
                            return true;
                        }
                        if (ShouldHoldExitForDeliriumRetry(currentHash, _deliriumFinishedAreaHash,
                            _deliriumFinishAttemptHash == currentHash ? _deliriumFinishAttemptCount : 0))
                        {
                            await Coroutine.Sleep(150);
                            return true;
                        }
                    }
                }
                catch { }

                var portal = LokiPoe.ObjectManager.GetObjectsByType<Portal>()
                    .Where(p => p != null && p.IsValid && p.IsTargetable && p.Distance <= 45f)
                    .OrderBy(p => p.Distance)
                    .FirstOrDefault();

                if (portal != null)
                {
                    if (LootAndInteractTask.HasNearbyLootableWorldItem(90f))
                    {
                        Log.Info("[EndgameMapTask] Deferring portal exit — lootable item(s) detected within 90f.");
                        return false;
                    }
                    if (portal.Distance > 15f && PlayerMoverManager.Current != null)
                    {
                        PlayerMoverManager.Current.MoveTowards(portal.Position);
                        return true;
                    }
                    if (nativeIsMapCompleted)
                        MapDeviceTask.NotifyActiveMapCompleted();
                    else
                        MapDeviceTask.NotifyActiveMapIncomplete($"NativeIncomplete({area.Name})");
                    AtlasProgressionService.RefreshDeliriumScorecardState(currentHash);
                    AtlasProgressionService.LogPoiScorecard(currentHash, area.Name, "MapCompleted");
                    ForbiddenRitesSuite.Bot.TownVendorAndStashTask.SkipNextReturnPortal = true;
                    Log.InfoFormat("[EndgameMapTask] Map '{0}' completed (MonstersRemaining={1}/{2}, NativeComplete={3}) — taking Town Portal to Refuge.",
                        area.Name, monstersRemaining, _maxMonstersRemainingSeen, nativeIsMapCompleted);
                    await Coroutines.FinishCurrentAction(true);
                    if (LootAndInteractTask.HasNearbyLootableWorldItem(95f))
                    {
                        Log.Info("[EndgameMapTask] Aborting Town Portal click — late lootable item(s) spawned within 95f during FinishCurrentAction.");
                        return false;
                    }
                    await Coroutines.InteractWith(portal, false);
                    await Coroutine.Sleep(700);
                    return true;
                }

                var blockingHostile = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                    .Where(m => m != null && m.IsValid && m.IsAliveHostile && m.IsTargetable && !m.IsHidden &&
                                !m.CannotDie && !m.IsImprisoned && m.Distance <= 55f &&
                                !ForbiddenRitesSuite.Routine.ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m) &&
                                !ForbiddenRitesSuite.Routine.ForbiddenRitesRoutine.IsDamageImmune(m))
                    .OrderBy(m => m.Distance)
                    .FirstOrDefault();
                if (blockingHostile != null)
                {
                    if (!_portalClearHostilesSw.IsRunning)
                        _portalClearHostilesSw.Restart();
                    if (_portalClearHostilesSw.ElapsedMilliseconds < 12000)
                    {
                        return false; // Yield to CombatTask + FlaskAndDefenseTask to clear nearby attackers before casting Town Portal!
                    }
                    // Still blocked after 12s: sprint ~120f directly AWAY from the nearest hostile to find a safe portal spot
                    Vector2i myPos = LokiPoe.MyPosition;
                    float dx = myPos.X - blockingHostile.Position.X;
                    float dy = myPos.Y - blockingHostile.Position.Y;
                    float len = (float)Math.Sqrt(dx * dx + dy * dy);
                    if (len < 1f) { dx = 1f; dy = 0f; len = 1f; }
                    Vector2i fleeCand = new Vector2i(myPos.X + (int)(dx / len * 120f), myPos.Y + (int)(dy / len * 120f));
                    Vector2i fleeWalk = ExilePather.IsWalkable(fleeCand) ? fleeCand : ExilePather.FastWalkablePositionFor(fleeCand, 45, true);
                    if (fleeWalk != Vector2i.Zero && fleeWalk.Distance(myPos) >= 25f)
                    {
                        Log.InfoFormat("[EndgameMapTask] Evacuating away from '{0}' ({1:F0}f) {2} -> {3} before casting Town Portal.",
                            blockingHostile.Name, blockingHostile.Distance, myPos, fleeWalk);
                        PlayerMoverManager.Current?.MoveTowards(fleeWalk);
                        await Coroutine.Sleep(350);
                        return true;
                    }
                }
                else
                {
                    _portalClearHostilesSw.Reset();
                }

                if (!_portalCooldownSw.IsRunning || _portalCooldownSw.ElapsedMilliseconds >= 5000)
                {
                    _portalCooldownSw.Restart();
                    if (nativeIsMapCompleted)
                        MapDeviceTask.NotifyActiveMapCompleted();
                    else
                        MapDeviceTask.NotifyActiveMapIncomplete($"NativeIncomplete({area.Name})");
                    AtlasProgressionService.RefreshDeliriumScorecardState(currentHash);
                    AtlasProgressionService.LogPoiScorecard(currentHash, area.Name, "MapCompleted");
                    ForbiddenRitesSuite.Bot.TownVendorAndStashTask.SkipNextReturnPortal = true;
                    Log.InfoFormat("[EndgameMapTask] Map '{0}' completed (MonstersRemaining={1}/{2}, NativeComplete={3}) — casting Town Portal.",
                        area.Name, monstersRemaining, _maxMonstersRemainingSeen, nativeIsMapCompleted);
                    LokiPoe.ProcessHookManager.ClearAllKeyStates();
                    await Coroutines.FinishCurrentAction(true);
                    await Coroutine.Sleep(150);
                    int portalStartHp = LokiPoe.Me?.Health ?? 0;
                    int portalStartEs = LokiPoe.Me?.EnergyShield ?? 0;
                    LokiPoe.InGameState.OpenPortal();

                    Portal spawnedMapPortal = null;
                    for (int i = 0; i < 16; i++)
                    {
                        await Coroutine.Sleep(200);
                        if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead)
                            return true;
                        int curHp = LokiPoe.Me.Health;
                        int curEs = LokiPoe.Me.EnergyShield;
                        if (ShouldAbortPortalWaitOnDamage(portalStartHp, portalStartEs, curHp, curEs))
                        {
                            Log.InfoFormat("[EndgameMapTask] Aborting Town Portal channel wait — took damage (HP {0}->{1}, ES {2}->{3}); yielding to combat/defense.",
                                portalStartHp, curHp, portalStartEs, curEs);
                            return false;
                        }
                        spawnedMapPortal = LokiPoe.ObjectManager.GetObjectsByType<Portal>()
                            .Where(p => p != null && p.IsValid && p.IsTargetable && p.Distance <= 40f)
                            .OrderBy(p => p.Distance)
                            .FirstOrDefault();
                        if (spawnedMapPortal != null)
                        {
                            _portalClearHostilesSw.Reset();
                            break;
                        }
                    }

                    if (spawnedMapPortal != null && spawnedMapPortal.Distance <= 16f)
                    {
                        if (LootAndInteractTask.HasNearbyLootableWorldItem(90f))
                        {
                            Log.Info("[EndgameMapTask] Deferring newly cast portal entry — lootable item(s) detected within 90f.");
                            return false;
                        }
                        _portalCastFailCount = 0;
                        Log.InfoFormat("[EndgameMapTask] Map '{0}' completed — entering newly cast Town Portal to Refuge.", area.Name);
                        await Coroutines.InteractWith(spawnedMapPortal, false);
                        await Coroutine.Sleep(700);
                    }
                    else if (spawnedMapPortal == null)
                    {
                        _portalCastFailCount++;
                        Log.WarnFormat("[EndgameMapTask] OpenPortal() produced no nearby portal in '{0}' at {1} (fail #{2}).",
                            area.Name, LokiPoe.MyPosition, _portalCastFailCount);
                        if (_portalCastFailCount >= 2)
                        {
                            var anyMapPortal = LokiPoe.ObjectManager.GetObjectsByType<Portal>()
                                .Where(p => p != null && p.IsValid && p.IsTargetable)
                                .OrderBy(p => p.Distance)
                                .FirstOrDefault();
                            if (anyMapPortal != null)
                            {
                                PlayerMoverManager.Current?.MoveTowards(anyMapPortal.Position);
                                await Coroutine.Sleep(250);
                            }
                            else if (!LootAndInteractTask.HasNearbyLootableWorldItem(90f) && SafeIsReturnToTownButtonShowing())
                            {
                                Log.InfoFormat("[EndgameMapTask] No portal reachable in completed map '{0}'; triggering ReturnToTown() last-resort exit.", area.Name);
                                if (SafeReturnToTown())
                                {
                                    await Coroutine.Sleep(900);
                                    return true;
                                }
                            }
                            else
                            {
                                Vector2i myPos = LokiPoe.MyPosition;
                                Vector2i[] offsets =
                                {
                                    new Vector2i(75, 0), new Vector2i(-75, 0), new Vector2i(0, 75), new Vector2i(0, -75),
                                    new Vector2i(55, 55), new Vector2i(-55, -55), new Vector2i(55, -55), new Vector2i(-55, 55)
                                };
                                int idx = (_portalCastFailCount - 2) % offsets.Length;
                                Vector2i cand = new Vector2i(myPos.X + offsets[idx].X, myPos.Y + offsets[idx].Y);
                                Vector2i walk = ExilePather.IsWalkable(cand) ? cand : ExilePather.FastWalkablePositionFor(cand, 35, true);
                                if (walk != Vector2i.Zero && walk.Distance(myPos) >= 20f)
                                {
                                    Log.InfoFormat("[EndgameMapTask] Relocating from {0} -> {1} before retrying Town Portal.", myPos, walk);
                                    PlayerMoverManager.Current?.MoveTowards(walk);
                                    await Coroutine.Sleep(450);
                                }
                            }
                        }
                    }
                    return true;
                }

                // Hold still while portal cast/cooldown is in progress so ZoneExplorerTask never sprints and cancels the 2.5s channel!
                await Coroutine.Sleep(120);
                return true;
            }

            return false;
        }

        private static void SetBossBeelineActive(bool active)
        {
            try
            {
                AppDomain.CurrentDomain.SetData("ForbiddenRites_BossBeelineActive", active);
            }
            catch { }
        }

        private static bool HasLongRangeLiveBossMinimapIcon(Vector2i myPos)
        {
            try
            {
                var icons = LokiPoe.InstanceInfo.MinimapIcons;
                if (icons == null)
                    return false;
                return icons.Any(i =>
                    i != null && i.MinimapIcon != null && i.LastSeenPosition != Vector2i.Zero &&
                    myPos.Distance(i.LastSeenPosition) > 55f &&
                    ZoneExplorerTask.IsValidLiveBossMinimapIcon(i.MinimapIcon.Name, i.NetworkObject) &&
                    !LootAndInteractTask.IsPoiCompletedOrBlacklisted(i.NetworkObject?.Id ?? 0, i.LastSeenPosition));
            }
            catch
            {
                return false;
            }
        }

        private static void SetDeliriumFogSprintActive(bool active)
        {
            ForbiddenRitesSuite.Routine.ForbiddenRitesRoutine.IsDeliriumFogSprintActive = active;
            try
            {
                PlayerMoverManager.Current?.GetType()
                    .GetField("IsDeliriumFogSprintActive", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
                    ?.SetValue(null, active);
            }
            catch { }
        }

        public static bool ShouldHoldExitForDeliriumRetry(
            uint currentHash, uint finishedAreaHash, int attemptCount, int maxAttempts = MaxDeliriumFinishAttempts)
        {
            return currentHash != 0 && finishedAreaHash != currentHash && attemptCount < maxAttempts;
        }

        public static (bool ShouldLatchAreaHash, bool ShouldMarkCompleted) EvaluateDeliriumFinishOutcome(
            bool deliriumStillActive, int attemptCount, int maxAttempts = MaxDeliriumFinishAttempts)
        {
            if (!deliriumStillActive)
                return (true, true);
            if (attemptCount >= maxAttempts)
                return (true, false);
            return (false, false);
        }

        private bool CanAttemptDeliriumFinish(uint currentHash)
        {
            if (currentHash == 0 || _deliriumFinishedAreaHash == currentHash)
                return false;
            if (_deliriumFinishAttemptHash != currentHash)
            {
                _deliriumFinishAttemptHash = currentHash;
                _deliriumFinishAttemptCount = 0;
                _deliriumFinishCooldownSw.Reset();
            }
            if (_deliriumFinishAttemptCount >= MaxDeliriumFinishAttempts)
                return false;
            return !_deliriumFinishCooldownSw.IsRunning ||
                   _deliriumFinishCooldownSw.ElapsedMilliseconds >= DeliriumFinishRetryCooldownMs;
        }

        private async Task<bool> TryFinishAndVerifyDeliriumAsync(uint currentHash)
        {
            if (_deliriumFinishAttemptHash != currentHash)
            {
                _deliriumFinishAttemptHash = currentHash;
                _deliriumFinishAttemptCount = 0;
            }

            _deliriumFinishAttemptCount++;
            _deliriumFinishCooldownSw.Restart();

            bool ended = false;
            try
            {
                ended = await AtlasProgressionService.TryEndDeliriumEncounterAsync();
            }
            catch { }

            var (shouldLatchAreaHash, shouldMarkCompleted) =
                EvaluateDeliriumFinishOutcome(!ended, _deliriumFinishAttemptCount, MaxDeliriumFinishAttempts);

            if (shouldMarkCompleted)
            {
                _deliriumFinishedAreaHash = currentHash;
                MapSessionStateStore.RecordDeliriumFinished(currentHash);
                AtlasProgressionService.MarkDeliriumCompleted(currentHash);
                Log.InfoFormat("[EndgameMapTask] Delirium encounter verified ended on attempt {0}/{1}; waiting 1300ms for rewards to settle.",
                    _deliriumFinishAttemptCount, MaxDeliriumFinishAttempts);
                await Coroutine.Sleep(1300);
                return true;
            }

            if (shouldLatchAreaHash)
            {
                _deliriumFinishedAreaHash = currentHash;
                MapSessionStateStore.RecordDeliriumFinished(currentHash);
                AtlasProgressionService.MarkDeliriumTimedOut(currentHash);
                Log.WarnFormat("[EndgameMapTask] Delirium encounter remained active after {0}/{1} end attempts — latching area finish guard to prevent exit deadlock.",
                    _deliriumFinishAttemptCount, MaxDeliriumFinishAttempts);
                return false;
            }

            Log.WarnFormat("[EndgameMapTask] Delirium encounter still active after attempt {0}/{1} — will retry after {2}ms cooldown without latching.",
                _deliriumFinishAttemptCount, MaxDeliriumFinishAttempts, DeliriumFinishRetryCooldownMs);
            return false;
        }
    }
}
