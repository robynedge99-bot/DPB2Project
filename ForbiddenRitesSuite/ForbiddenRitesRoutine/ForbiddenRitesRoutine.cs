using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms;
using DreamPoeBot.BotFramework;
using DreamPoeBot.Common;
using DreamPoeBot.Loki;
using DreamPoeBot.Loki.Bot;
using DreamPoeBot.Loki.Bot.Pathfinding;
using DreamPoeBot.Loki.Common;
using DreamPoeBot.Loki.Coroutine;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.GameData;
using DreamPoeBot.Loki.Game.Objects;
using DreamPoeBot.Loki.RemoteMemoryObjects;
using log4net;
using Newtonsoft.Json;
using CheckBox = System.Windows.Controls.CheckBox;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Label = System.Windows.Controls.Label;
using Message = DreamPoeBot.Loki.Bot.Message;
using Orientation = System.Windows.Controls.Orientation;
using TextBox = System.Windows.Controls.TextBox;
using UserControl = System.Windows.Controls.UserControl;

namespace ForbiddenRitesSuite.Routine
{
    public sealed class ForbiddenRitesRoutineSettings : JsonSettings
    {
        private static ForbiddenRitesRoutineSettings _instance;
        public static ForbiddenRitesRoutineSettings Instance => _instance ??= new ForbiddenRitesRoutineSettings();

        private ForbiddenRitesRoutineSettings()
            : base(GetSettingsFilePath(Configuration.Instance?.Name ?? "Default", "ForbiddenRitesRoutine.json"))
        {
        }

        private int _combatRange = 62;
        private int _maxCastRange = 54;
        private int _kiteDistance = 12;
        private bool _enableKiting = true;
        private bool _avoidGroundHazards = true;
        private bool _autoSummonUnearth = true;
        private bool _autoDeployDarkEffigy = true;
        private bool _autoCurseRaresAndBosses = true;
        private bool _skipIsolatedWhiteStragglersOnXpPace = true;
        private bool _enableDotAndDashMapClear = true;

        // Totem & Ritual Sustain Logic
        private bool _sustainTotemsInRituals = true;
        private bool _totemsIgnoreMomCiManaFloor = true;
        private bool _autoReturnToWeaponSet1 = true;
        private bool _enableContentLeash = true;
        private int _contentLeashRadius = 45;

        [DefaultValue(true)]
        public bool SkipIsolatedWhiteStragglersOnXpPace
        {
            get => _skipIsolatedWhiteStragglersOnXpPace;
            set { if (_skipIsolatedWhiteStragglersOnXpPace != value) { _skipIsolatedWhiteStragglersOnXpPace = value; NotifyPropertyChanged(() => SkipIsolatedWhiteStragglersOnXpPace); } }
        }

        [DefaultValue(62)]
        public int CombatRange
        {
            get => _combatRange;
            set { if (_combatRange != value) { _combatRange = Math.Clamp(value, 20, 90); NotifyPropertyChanged(() => CombatRange); } }
        }

        [DefaultValue(54)]
        public int MaxCastRange
        {
            get => _maxCastRange;
            set { if (_maxCastRange != value) { _maxCastRange = Math.Clamp(value, 15, 70); NotifyPropertyChanged(() => MaxCastRange); } }
        }

        [DefaultValue(12)]
        public int KiteDistance
        {
            get => _kiteDistance;
            set { if (_kiteDistance != value) { _kiteDistance = Math.Clamp(value, 6, 28); NotifyPropertyChanged(() => KiteDistance); } }
        }

        [DefaultValue(true)]
        public bool EnableKiting
        {
            get => _enableKiting;
            set { if (_enableKiting != value) { _enableKiting = value; NotifyPropertyChanged(() => EnableKiting); } }
        }

        [DefaultValue(true)]
        public bool AvoidGroundHazards
        {
            get => _avoidGroundHazards;
            set { if (_avoidGroundHazards != value) { _avoidGroundHazards = value; NotifyPropertyChanged(() => AvoidGroundHazards); } }
        }

        [DefaultValue(true)]
        public bool AutoSummonUnearth
        {
            get => _autoSummonUnearth;
            set { if (_autoSummonUnearth != value) { _autoSummonUnearth = value; NotifyPropertyChanged(() => AutoSummonUnearth); } }
        }

        [DefaultValue(true)]
        public bool EnableDotAndDashMapClear
        {
            get => _enableDotAndDashMapClear;
            set { if (_enableDotAndDashMapClear != value) { _enableDotAndDashMapClear = value; NotifyPropertyChanged(() => EnableDotAndDashMapClear); } }
        }

        [DefaultValue(true)]
        public bool AutoDeployDarkEffigy
        {
            get => _autoDeployDarkEffigy;
            set { if (_autoDeployDarkEffigy != value) { _autoDeployDarkEffigy = value; NotifyPropertyChanged(() => AutoDeployDarkEffigy); } }
        }

        [DefaultValue(true)]
        public bool AutoCurseRaresAndBosses
        {
            get => _autoCurseRaresAndBosses;
            set { if (_autoCurseRaresAndBosses != value) { _autoCurseRaresAndBosses = value; NotifyPropertyChanged(() => AutoCurseRaresAndBosses); } }
        }

        [DefaultValue(true)]
        public bool SustainTotemsInRituals
        {
            get => _sustainTotemsInRituals;
            set { if (_sustainTotemsInRituals != value) { _sustainTotemsInRituals = value; NotifyPropertyChanged(() => SustainTotemsInRituals); } }
        }

        [DefaultValue(true)]
        public bool TotemsIgnoreMomCiManaFloor
        {
            get => _totemsIgnoreMomCiManaFloor;
            set { if (_totemsIgnoreMomCiManaFloor != value) { _totemsIgnoreMomCiManaFloor = value; NotifyPropertyChanged(() => TotemsIgnoreMomCiManaFloor); } }
        }

        [DefaultValue(true)]
        public bool AutoReturnToWeaponSet1
        {
            get => _autoReturnToWeaponSet1;
            set { if (_autoReturnToWeaponSet1 != value) { _autoReturnToWeaponSet1 = value; NotifyPropertyChanged(() => AutoReturnToWeaponSet1); } }
        }

        [DefaultValue(true)]
        public bool EnableContentLeash
        {
            get => _enableContentLeash;
            set { if (_enableContentLeash != value) { _enableContentLeash = value; NotifyPropertyChanged(() => EnableContentLeash); } }
        }

        [DefaultValue(45)]
        public int ContentLeashRadius
        {
            get => _contentLeashRadius;
            set { if (_contentLeashRadius != value) { _contentLeashRadius = Math.Clamp(value, 20, 100); NotifyPropertyChanged(() => ContentLeashRadius); } }
        }
    }

    public partial class ForbiddenRitesRoutine : IRoutine
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();

        private UserControl _gui;
        private static readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly Dictionary<int, long> _contagionAppliedAtMs = new Dictionary<int, long>();
        private readonly Dictionary<int, long> _essDrainAppliedAtMs = new Dictionary<int, long>();
        private readonly Dictionary<int, long> _cursedAtMs = new Dictionary<int, long>();
        private readonly Dictionary<int, long> _tempChainsCursedAtMs = new Dictionary<int, long>();
        private readonly Dictionary<int, long> _bossFirstSeenAtMs = new Dictionary<int, long>();
        private readonly Dictionary<int, Vector2i> _bossSpawnPos = new Dictionary<int, Vector2i>();
        private readonly Dictionary<int, Vector2i> _bossEntryPos = new Dictionary<int, Vector2i>();
        private long _lastDarkEffigyMs;
        private long _lastProfaneRitualMs;
        private long _lastAnyContagionMs;
        private long _lastEntangleMs;
        private long _lastSigilMs;
        private Vector2i _lastSigilPos = Vector2i.Zero;
        private uint _lastSigilAreaHash;
        private static readonly Stopwatch _sharedConvalescenceSw = new Stopwatch();
        private readonly Stopwatch _soulExtractionBurstSw = new Stopwatch();
        private readonly Stopwatch _soulrendCastSw = new Stopwatch();

        public static void NotifyConvalescenceActivated() => _sharedConvalescenceSw.Restart();

        public static bool HasActiveConvalescenceBuff()
        {
            try
            {
                var auras = LokiPoe.Me?.Auras;
                if (auras == null)
                    return false;
                foreach (var a in auras)
                {
                    if (a == null || string.IsNullOrEmpty(a.InternalName))
                        continue;
                    if (a.InternalName.Contains("convalescence", StringComparison.OrdinalIgnoreCase) &&
                        !a.InternalName.Contains("reservation", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        public static bool CanActivateConvalescenceCooldown(long minCooldownMs = 5000)
        {
            return !_sharedConvalescenceSw.IsRunning || _sharedConvalescenceSw.ElapsedMilliseconds >= minCooldownMs;
        }

        private bool IsSigilOfPowerActiveNear(Vector2i pos, long nowMs, out Vector2i sigilPos)
        {
            sigilPos = _lastSigilPos;
            if (sigilPos == Vector2i.Zero || _lastSigilMs <= 0 || nowMs - _lastSigilMs >= 30000)
                return false;
            if (_lastSigilAreaHash != 0 && LokiPoe.LocalData.AreaHash != _lastSigilAreaHash)
                return false;
            return pos.Distance(sigilPos) <= 40f;
        }
        private static readonly Stopwatch _weaponReturnSw = Stopwatch.StartNew();
        private static long _lastWeaponReturnMs = -2000;
        private static bool _pendingWeaponSet2Return;
        private static readonly Stopwatch _viperPhalanxDodgeLogSw = new Stopwatch();
        private long _lastPackCurseMs;
        private long _lastUnearthMs;
        private long _lastHostileSeenMs = -60000;
        private Vector2i _lastPostUnearthPos;

        public static bool ShouldCastPostPackUnearth(
            int boneMinions,
            int corpseClusterCount,
            long msSinceLastUnearth,
            long msSinceLastHostile,
            float distFromLastPostUnearth)
        {
            if (boneMinions >= 6 || corpseClusterCount < 1)
                return false;

            if (msSinceLastHostile <= 8000)
                return msSinceLastUnearth >= 3000 &&
                       (corpseClusterCount >= 2 || boneMinions < 2) &&
                       (distFromLastPostUnearth > 12f || msSinceLastUnearth >= 8000);

            return boneMinions == 0 &&
                   corpseClusterCount >= 3 &&
                   msSinceLastUnearth >= 10000 &&
                   distFromLastPostUnearth > 12f;
        }
        private long _lastSparkMs;
        private long _lastChaosBoltMs;
        private long _lastFrostBombMs;
        private long _lastBoneBlastMs;
        private long _lastBonestormMs;
        private long _lastBoneOfferingMs;
        private long _lastSummonMinionMs;
        private long _lastKiteMs;
        private long _lastProactiveKiteMs;
        private long _lastWiggleMs;
        private long _lastBossOrbitMs;
        private long _lastHazardEscapeMs;
        private long _lastCritKiteMs;
        private long _lastYamaDiagMs;
        public static volatile bool IsDeliriumFogSprintActive;
        private Vector2i _lastYamaSafePos = Vector2i.Zero;
        private long _lastYamaSafeSetMs;
        private int _lastContagionTargetId = -1;
        private int _lastEffectivePool = -1;
        private int _castsSinceLastKite = 1;
        private int _consecutiveEscapes;
        private void RecordOffensiveCast()
        {
            _castsSinceLastKite++;
            _consecutiveEscapes = 0;
        }
        private int _bossOrbitAngleDeg = 0;
        private int _bossOrbitDirection = 1;
        private readonly Queue<long> _recentHitTimestampsMs = new Queue<long>();
        private static readonly Stopwatch _externalPoiInteractSw = new Stopwatch();
        public static void NotifyExternalPoiInteraction() => _externalPoiInteractSw.Restart();
        public static bool IsExternalPoiInteractionActive => _externalPoiInteractSw.IsRunning && _externalPoiInteractSw.ElapsedMilliseconds < 2500;

        // Content Leash & Weapon Set Return Logic
        private Vector2i _contentLeashAnchor = Vector2i.Zero;
        private bool _isContentLeashActive;
        private long _contentLeashSetAtMs;

        // Generic / Martial / Non-Caster Rotation State
        private static readonly object _rotationPlanSync = new object();
        private static GenericBuildRotationPlan _testingRotationPlanOverride;
        private static string _cachedAppDomainPlanJson = string.Empty;
        private static GenericBuildRotationPlan _cachedAppDomainPlan;
        private static int _cachedAppDomainPlanLevel = -1;
        private static string _cachedDiskProfileName = string.Empty;
        private static int _cachedDiskProfileLevel = -1;
        private static GenericBuildRotationPlan _cachedDiskProfilePlan;
        private static DateTime _lastDiskProfileMissUtc = DateTime.MinValue;
        private readonly Dictionary<string, long> _genericSkillLastCastMs = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        private long _lastCrossbowAmmoSwapMs = -10000;
        private long _lastWeaponSwapMs = -10000;
        private string _activeCrossbowAmmoSkill = string.Empty;


        public string Name => "ForbiddenRitesRoutine";
        public string Description => "Phase-aware Witch (Essence Drain + Contagion + Dark Effigy + Unearth + Despair -> Lich) combat routine for PoE2 Forbidden Rites.";
        public string Author => "Antigravity";
        public string Version => "1.0.0";

        public JsonSettings Settings => ForbiddenRitesRoutineSettings.Instance;
        public UserControl Control => _gui ??= BuildGui();

        public void Initialize()
        {
            Log.Info("[ForbiddenRitesRoutine] Initialized.");
        }

        public void Deinitialize()
        {
            _gui = null;
        }

        public void Start()
        {
            _contagionAppliedAtMs.Clear();
            _essDrainAppliedAtMs.Clear();
            _cursedAtMs.Clear();
            _tempChainsCursedAtMs.Clear();
            _bossFirstSeenAtMs.Clear();
            _bossSpawnPos.Clear();
            _bossEntryPos.Clear();
            _lastContagionTargetId = -1;
            _trackedTargetId = -1;
            _trackedMoveStallStartMs = 0;
            _trackedMoveBestDist = float.MaxValue;
            _castsSinceLastKite = 1;
            _consecutiveEscapes = 0;
            _lastCritKiteMs = 0;
            _stalledTargetBlacklist.Clear();
            _moverBlockedDoorIds.Clear();
            _lastAreaHash = 0;
            _lastSigilMs = 0;
            _lastSigilPos = Vector2i.Zero;
            _lastSigilAreaHash = 0;
            _pendingWeaponSet2Return = false;
            _lastProfaneRitualMs = 0;
            _soulExtractionBurstSw.Reset();
            _soulrendCastSw.Reset();
            _genericSkillLastCastMs.Clear();
            _lastCrossbowAmmoSwapMs = -10000;
            _lastWeaponSwapMs = -10000;
            _lastHostileSeenMs = -60000;
            _activeCrossbowAmmoSkill = string.Empty;
            _frameSnapshot.Invalidate();
            _activeChannelSlot = -1;
            _activeChannelTargetId = -1;
            _activeChannelEndMs = 0;
            _activeChannelName = string.Empty;
            _wispTetherAreaHash = 0;
            _latchedWispId = 0;
            _lastLatchedWispPos = Vector2i.Zero;
            _lastWispScanMs = -500L;
            _contentLeashAnchor = Vector2i.Zero;
            _isContentLeashActive = false;
            _recentHitTimestampsMs.Clear();
            _lastEffectivePool = -1;
            IsDeliriumFogSprintActive = false;
        }

        private int _lastPowerSiphonCullTargetId = -1;
        private long _lastPowerSiphonCullMs;

        public void Tick()
        {
            long nowMs = _clock.ElapsedMilliseconds;
            if (nowMs % 10000 < 50 && _contagionAppliedAtMs.Count > 100)
            {
                // Trim stale DoT tracking entries ONLY — never wipe active _bossFirstSeenAtMs mid-boss fight!
                var staleCont = _contagionAppliedAtMs.Where(kv => nowMs - kv.Value > 30000).Select(kv => kv.Key).ToList();
                foreach (int id in staleCont) _contagionAppliedAtMs.Remove(id);
                var staleEd = _essDrainAppliedAtMs.Where(kv => nowMs - kv.Value > 30000).Select(kv => kv.Key).ToList();
                foreach (int id in staleEd) _essDrainAppliedAtMs.Remove(id);
                var staleCurse = _cursedAtMs.Where(kv => nowMs - kv.Value > 30000).Select(kv => kv.Key).ToList();
                foreach (int id in staleCurse) _cursedAtMs.Remove(id);
                var staleTc = _tempChainsCursedAtMs.Where(kv => nowMs - kv.Value > 30000).Select(kv => kv.Key).ToList();
                foreach (int id in staleTc) _tempChainsCursedAtMs.Remove(id);
            }
            if (_stalledTargetBlacklist.Count > 50)
            {
                var expired = _stalledTargetBlacklist.Where(kv => nowMs >= kv.Value).Select(kv => kv.Key).ToList();
                foreach (int id in expired)
                    _stalledTargetBlacklist.Remove(id);
            }
        }

        public void Stop()
        {
            _lastHostileSeenMs = -60000;
            _activeChannelSlot = -1;
            _activeChannelTargetId = -1;
            _activeChannelEndMs = 0;
            _activeChannelName = string.Empty;
            _frameSnapshot.Invalidate();
            _wispTetherAreaHash = 0;
            _latchedWispId = 0;
            _lastLatchedWispPos = Vector2i.Zero;
            _lastWispScanMs = -500L;
            _contentLeashAnchor = Vector2i.Zero;
            _isContentLeashActive = false;
            _recentHitTimestampsMs.Clear();
            _lastEffectivePool = -1;
            IsDeliriumFogSprintActive = false;
        }

        public MessageResult Message(Message message)
        {
            if (message.Id == "GetCombatRange")
            {
                message.AddOutput(this, ForbiddenRitesRoutineSettings.Instance.CombatRange);
                return MessageResult.Processed;
            }
            if (message.Id == "SetContentLeashAnchor")
            {
                var pos = message.GetInput<Vector2i>();
                _contentLeashAnchor = pos;
                _isContentLeashActive = true;
                _contentLeashSetAtMs = _clock.ElapsedMilliseconds;
                return MessageResult.Processed;
            }
            if (message.Id == "ClearContentLeashAnchor")
            {
                _isContentLeashActive = false;
                _contentLeashAnchor = Vector2i.Zero;
                return MessageResult.Processed;
            }
            if (message.Id == "fr_door_blocked")
            {
                try { _moverBlockedDoorIds.Add(message.GetInput<int>(0)); } catch { }
                return MessageResult.Processed;
            }
            if (message.Id == "fr_door_unblocked")
            {
                try { _moverBlockedDoorIds.Remove(message.GetInput<int>(0)); } catch { }
                return MessageResult.Processed;
            }
            return MessageResult.Unprocessed;
        }

        private static readonly Dictionary<int, long> _stalledTargetBlacklist = new Dictionary<int, long>();

        public static bool IsTargetBlacklisted(int monsterId)
        {
            return _stalledTargetBlacklist.TryGetValue(monsterId, out long untilMs) &&
                   _clock.ElapsedMilliseconds < untilMs;
        }
        private readonly HashSet<int> _moverBlockedDoorIds = new HashSet<int>();
        private static readonly FrameCombatSnapshot _frameSnapshot = new FrameCombatSnapshot();
        private static int _activeChannelSlot = -1;
        private static int _activeChannelTargetId = -1;
        private static long _activeChannelEndMs;
        private static string _activeChannelName = string.Empty;
        private static bool _activeChannelIsSoulExtraction;
        private uint _lastAreaHash;
        private int _trackedTargetId = -1;
        private float _trackedTargetHp = -1f;
        private long _trackedTargetStartMs = 0;
        private float _trackedTargetInitialHp = -1f;
        private long _trackedTargetFirstSeenMs = 0;
        private long _trackedMoveStallStartMs = 0;
        private float _trackedMoveBestDist = float.MaxValue;


        public async Task<LogicResult> Logic(Logic logic)
        {
            if (logic == null || logic.Id != "hook_combat")
                return LogicResult.Unprovided;

            if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return LogicResult.Unprovided;

            var profSw = Stopwatch.StartNew();
            _profHazScanMs = -1;
            _profKiteMs = -1;
            _profGapMs = -1;
            _profSkillMs = -1;
            LogicResult res = LogicResult.Unprovided;
            try
            {
                res = await LogicCoreAsync(logic, profSw);
                return res;
            }
            finally
            {
                if (profSw.ElapsedMilliseconds >= 400)
                {
                    Log.WarnFormat("[ForbiddenRitesRoutine] Slow Logic()={0}ms (hazScan={1}ms, kite={2}ms, gap={3}ms, preSkill={4}ms, res={5}).",
                        profSw.ElapsedMilliseconds, _profHazScanMs, _profKiteMs, _profGapMs, _profSkillMs, res);
                }
            }
        }

        private async Task<LogicResult> LogicCoreAsync(Logic logic, Stopwatch profSw)
        {

            var settings = ForbiddenRitesRoutineSettings.Instance;
            Vector2i myPos = LokiPoe.MyPosition;
            long nowMs = _clock.ElapsedMilliseconds;
            int playerLevel = 1;
            try { playerLevel = Math.Max(1, LokiPoe.Me.Level); } catch { }
            var activeGenericPlan = GetActiveGenericRotationPlan(playerLevel);
            bool isMeleeMartialBuild = activeGenericPlan != null &&
                (activeGenericPlan.CombatStyle == CombatStyle.Melee ||
                 activeGenericPlan.CombatStyle == CombatStyle.Quarterstaff);

            try
            {
                uint areaHash = LokiPoe.LocalData.AreaHash;
                if (areaHash != 0 && areaHash != _lastAreaHash)
                {
                    _lastAreaHash = areaHash;
                    _moverBlockedDoorIds.Clear();
                    _stalledTargetBlacklist.Clear();
                    _contagionAppliedAtMs.Clear();
                    _essDrainAppliedAtMs.Clear();
                    _cursedAtMs.Clear();
                    _tempChainsCursedAtMs.Clear();
                    _bossFirstSeenAtMs.Clear();
                    _bossSpawnPos.Clear();
                    _bossEntryPos.Clear();
                    _genericSkillLastCastMs.Clear();
                    _recentHitTimestampsMs.Clear();
                    _lastEffectivePool = -1;
                    _contentLeashAnchor = Vector2i.Zero;
                    _isContentLeashActive = false;
                    _activeChannelSlot = -1;
                    _activeChannelTargetId = -1;
                    _activeChannelEndMs = 0;
                    _trackedTargetId = -1;
                    _trackedMoveStallStartMs = 0;
                    _trackedMoveBestDist = float.MaxValue;
                }
                _frameSnapshot.BeginTick(areaHash);
                _frameSnapshot.EnsureSlotsFresh();
                _frameSnapshot.EnsureClosedBlockagesFresh(_moverBlockedDoorIds);
                _frameSnapshot.EnsureGroundHazardsFresh(StandaloneGroundEffectSubstrings, ThreatSenseExplosionSubstrings);
            }
            catch (InvalidDataException) { }

            // Cooperative non-blocking channel tick: yields after each short step so FlaskAndDefenseTask runs at 30Hz.
            if (_activeChannelSlot > 0)
            {
                bool shouldAbortChannel = !IsInputSafe() ||
                                          nowMs >= _activeChannelEndMs ||
                                          (_activeChannelIsSoulExtraction
                                              ? (LokiPoe.Me.HealthPercent <= 55f || (LokiPoe.Me.EnergyShieldMax >= 300 && LokiPoe.Me.EnergyShieldPercent <= 35f))
                                              : (LokiPoe.Me.HealthPercent <= 45f || (LokiPoe.Me.EnergyShieldMax >= 300 && LokiPoe.Me.EnergyShieldPercent <= 40f)));
                NetworkObject chanTarget = !shouldAbortChannel && _activeChannelTargetId > 0
                    ? LokiPoe.ObjectManager.GetObjectById(_activeChannelTargetId)
                    : null;
                if (shouldAbortChannel || chanTarget == null || !chanTarget.IsValid || (chanTarget is Monster cm && cm.IsDead))
                {
                    LokiPoe.ProcessHookManager.ClearAllKeyStates();
                    _activeChannelSlot = -1;
                    _activeChannelTargetId = -1;
                    _activeChannelEndMs = 0;
                    _activeChannelName = string.Empty;
                }
                else
                {
                    try
                    {
                        MouseManager.SetMousePos($"ForbiddenRitesRoutine.{_activeChannelName}Aim", chanTarget.Position, true);
                    }
                    catch { }
                    await Coroutine.Sleep(45);
                    return LogicResult.Provided;
                }
            }

            await TryEnsureWeaponSet1Async();
            if (!IsInputSafe())
                return LogicResult.Unprovided;

            // Jamanra Phase 2 post-defeat execution: gated strictly to Act 2 areas to avoid full ObjectManager scan in Maps.
            try
            {
                string curAreaId = LokiPoe.CurrentWorldArea?.Id ?? string.Empty;
                if (curAreaId.StartsWith("G2_", StringComparison.OrdinalIgnoreCase))
                {
                    bool hasMurderMarker = LokiPoe.ObjectManager.Objects.Any(o =>
                        o != null && o.IsValid && o.Distance <= 120f &&
                        o.Metadata != null && o.Metadata.Contains("MatriarchMurderMarker", StringComparison.OrdinalIgnoreCase));
                    if (hasMurderMarker &&
                        LokiPoe.ObjectManager.GetObjectsByType<Monster>().Any(m =>
                            m != null && m.IsValid && !m.IsDead && m.IsTargetable &&
                            m.Reaction == Reaction.Npc && m.Distance <= 120f &&
                            m.Metadata != null && m.Metadata.Contains("MarakethMatriarchDreadnought", StringComparison.OrdinalIgnoreCase)))
                    {
                        return LogicResult.Unprovided;
                    }
                }
            }
            catch { }

            // 1. Check deployed ground effects & ThreatSense volatile/explosion hazards
            var decayConfig = LichDecayRoutineConfig.Current;
            if (settings.AvoidGroundHazards && TryFindGroundHazardEscape(myPos, out Vector2i safeSpot, out bool urgentExplosion))
            {
                bool isCiHazard = LokiPoe.Me.MaxHealth <= 50;
                bool hasActiveBeamOrGroundDegen = HasActiveBeamOrGroundDegenAura(decayConfig);
                bool hasHealthyEsBuffer = LokiPoe.Me.EnergyShieldMax >= 300 && LokiPoe.Me.EnergyShieldPercent > 50f;
                if (ShouldSuppressGroundHazardEscape(
                        urgentExplosion,
                        isCiHazard,
                        LokiPoe.Me.HealthPercent,
                        LokiPoe.Me.EnergyShieldMax,
                        LokiPoe.Me.EnergyShieldPercent,
                        _castsSinceLastKite,
                        IsExternalPoiInteractionActive,
                        hasActiveBeamOrGroundDegen))
                {
                    // Avoid pulling the player off POIs or starving offensive casts on non-urgent ground effects when pools are healthy
                    safeSpot = Vector2i.Zero;
                }
                else if (urgentExplosion && !isCiHazard && !hasActiveBeamOrGroundDegen && LokiPoe.Me.HealthPercent >= 65f && _consecutiveEscapes >= 2)
                {
                    // Never allow overlapping ground explosions to chain-abort casts indefinitely when Life is healthy
                    safeSpot = Vector2i.Zero;
                }
                if (safeSpot != Vector2i.Zero &&
                    TryGetAsalaSandstormShieldAnchor(myPos, out Vector2i stormSafeSpot) &&
                    safeSpot.Distance(stormSafeSpot) > 10f)
                {
                    // Jamanra Phase 2 Sandstorm: never dodge outside Sekhema Asala's wind-shield bubble!
                    safeSpot = myPos.Distance(stormSafeSpot) > 10f ? stormSafeSpot : Vector2i.Zero;
                    urgentExplosion = false;
                }
                if (safeSpot != Vector2i.Zero && !IsSafeFromViperSpearWall(safeSpot))
                    safeSpot = Vector2i.Zero;
                bool healthyNonCiPools = !isCiHazard && !hasActiveBeamOrGroundDegen && LokiPoe.Me.HealthPercent >= 75f &&
                    (LokiPoe.Me.EnergyShieldMax <= 0 || LokiPoe.Me.EnergyShieldPercent >= 55f);
                bool shouldDodgeHazard = (urgentExplosion && !healthyNonCiPools) ||
                    (hasActiveBeamOrGroundDegen && LokiPoe.Me.EnergyShieldMax > 0 && LokiPoe.Me.EnergyShieldPercent <= decayConfig.EnergyShieldEscapePercent) ||
                    (LokiPoe.Me.EnergyShieldMax > 0 && LokiPoe.Me.EnergyShieldPercent <= decayConfig.BlinkTriggerEsPercent) ||
                    (LokiPoe.Me.HealthPercent <= 55f && !hasHealthyEsBuffer);
                // Keep non-urgent lingering ground-effect evasion at >=5000ms and urgent explosions >=2400ms (shared with FlaskAndDefenseTask) so casts aren't starved.
                // Never hijack ZoneExplorerTask / cancel Spacebar Sprint for non-urgent ground effects while ES>=70% and HP>=75% with no active beam/degen/CI hazard.
                bool needsNonUrgentStep = shouldDodgeHazard || urgentExplosion || hasActiveBeamOrGroundDegen || isCiHazard ||
                    LokiPoe.Me.HealthPercent < 75f ||
                    (LokiPoe.Me.EnergyShieldMax > 0 && LokiPoe.Me.EnergyShieldPercent < 70f);
                long hazardCooldownMs = urgentExplosion ? 2400 : 5000;
                if (safeSpot != Vector2i.Zero &&
                    needsNonUrgentStep &&
                    nowMs - _lastHazardEscapeMs >= hazardCooldownMs &&
                    MsSinceLastSharedHazardEscape() >= hazardCooldownMs)
                {
                    _lastHazardEscapeMs = nowMs;
                    NotifySharedHazardEscape();
                    _consecutiveEscapes++;
                    if (shouldDodgeHazard)
                        Log.InfoFormat("[ForbiddenRitesRoutine] Evading ground hazard (urgent={0}, hp={1:F0}%) -> {2}", urgentExplosion, LokiPoe.Me.HealthPercent, safeSpot);
                    else
                        Log.DebugFormat("[ForbiddenRitesRoutine] Evading ground hazard (urgent=False) -> {0}", safeSpot);
                    if (shouldDodgeHazard)
                    {
                        LokiPoe.ProcessHookManager.ClearAllKeyStates();
                        MouseManager.SetMousePos("ForbiddenRitesRoutine.HazardDodge", safeSpot, false);
                        LokiPoe.Input.SimulateKeyEvent(Keys.Space, true, false, true);
                        await Coroutine.Sleep(75);
                        if (!IsInputSafe())
                            return LogicResult.Unprovided;
                    }
                    PlayerMoverManager.Current?.MoveTowards(safeSpot);
                    await Coroutine.Sleep(60);
                    return LogicResult.Provided;
                }
            }

            // 2. Gather live targetable hostile monsters within CombatRange (filtering out invincible exCore2/POE2Radar daemon entities & damage-immune monsters)
            // Content Leash: If anchored to a POI (shrine/chest/ritual), only engage mobs within leash radius of the anchor (unless Unique/Rare or attacking us!)
            bool applyContentLeash = settings.EnableContentLeash && _isContentLeashActive && _contentLeashAnchor != Vector2i.Zero && (nowMs - _contentLeashSetAtMs <= 45000);
            var blockingDoors = GetBlockingDoors(95f, out bool hasClosedDoorNearby);
            var hostiles = new List<Monster>();
            try
            {
                var rawMonsters = LokiPoe.ObjectManager.GetObjectsByType<Monster>();
                if (rawMonsters != null)
                {
                    bool hasLaterTavakaiPhase = rawMonsters.Any(x =>
                        x != null && x.IsValid && x.IsAliveHostile && x.IsTargetable &&
                        (x.Name.Contains("Tavakai, the Fallen", StringComparison.OrdinalIgnoreCase) ||
                         x.Name.Contains("Tavakai, the Consumed", StringComparison.OrdinalIgnoreCase)));
                    foreach (var m in rawMonsters)
                    {
                        try
                        {
                            if (m == null || !m.IsValid || !m.IsAliveHostile || !m.IsTargetable || m.CannotDie)
                                continue;
                            if (hasLaterTavakaiPhase && m.Name.Equals("Tavakai, the Chieftain", StringComparison.OrdinalIgnoreCase))
                                continue;
                            bool isTheBeastMeta = (m.Metadata ?? string.Empty).Contains("TheBeast", StringComparison.OrdinalIgnoreCase);
                            if (!(m.Distance <= settings.CombatRange || (m.Rarity == Rarity.Unique && m.Distance <= (isTheBeastMeta ? 140f : 95f))))
                                continue;
                            if (IsIgnoredDaemonEntity(m) || IsDamageImmune(m))
                                continue;
                            if (_stalledTargetBlacklist.TryGetValue(m.Id, out long untilMs) && nowMs < untilMs)
                                continue;

                            Vector2i mPos = m.Position;
                            if (SegmentIntersectsAnyBlockage(myPos, mPos, blockingDoors))
                                continue;
                            if (hasClosedDoorNearby && !HasPathToMonster(myPos, m, mPos, blockingDoors))
                                continue;

                            if (applyContentLeash && m.Rarity < Rarity.Rare && m.Distance > 18f &&
                                mPos.Distance(_contentLeashAnchor) > settings.ContentLeashRadius)
                                continue;

                            hostiles.Add(m);
                        }
                        catch (InvalidDataException) { }
                    }
                }
            }
            catch (InvalidDataException) { }

            hostiles = hostiles.OrderByDescending(m =>
            {
                try { return ScoreTarget(m); }
                catch (InvalidDataException) { return double.MinValue; }
            }).ToList();

            if (hostiles.Count > 0)
            {
                _lastHostileSeenMs = nowMs;
            }

            if (hostiles.Count == 0)
            {
                if (TryGetSioraShiningMegalithSpot(myPos, out Vector2i sioraSafeSpot))
                {
                    if (myPos.Distance(sioraSafeSpot) > 14f &&
                        PlayerMoverManager.Current != null &&
                        PlayerMoverManager.Current.MoveTowards(sioraSafeSpot))
                    {
                        await Coroutine.Sleep(45);
                        return LogicResult.Provided;
                    }
                    await Coroutine.Sleep(45);
                    return LogicResult.Provided;
                }

                if (TryGetAsalaSandstormShieldAnchor(myPos, out Vector2i stormShieldSpot))
                {
                    if (myPos.Distance(stormShieldSpot) > 10f &&
                        PlayerMoverManager.Current != null &&
                        PlayerMoverManager.Current.MoveTowards(stormShieldSpot))
                    {
                        await Coroutine.Sleep(45);
                        return LogicResult.Provided;
                    }
                    await Coroutine.Sleep(45);
                    return LogicResult.Provided;
                }

                // Post-pack Unearth: raise Bone Construct army from dead monsters on the ground before moving on!
                if (settings.AutoSummonUnearth && !IsDeliriumFogSprintActive &&
                    LokiPoe.Me.ManaPercent >= 35f && nowMs - _lastUnearthMs >= 3000)
                {
                    int postUnearthSlot = FindUsableSkillSlot("Unearth", "BoneCone");
                    if (postUnearthSlot != -1)
                    {
                        int boneMinions = CountFriendlyBoneMinions();
                        if (boneMinions < 6 &&
                            TryGetBestUnearthCorpseCluster(myPos, 42f, out Vector2i corpseClusterPos, out int corpseClusterCount) &&
                            ShouldCastPostPackUnearth(
                                boneMinions,
                                corpseClusterCount,
                                nowMs - _lastUnearthMs,
                                nowMs - _lastHostileSeenMs,
                                corpseClusterPos.Distance(_lastPostUnearthPos)))
                        {
                            if (await CastSkillAt(postUnearthSlot, corpseClusterPos, true))
                            {
                                _lastUnearthMs = nowMs;
                                _lastPostUnearthPos = corpseClusterPos;
                                Log.InfoFormat("[ForbiddenRitesRoutine] Post-pack Unearth -> raising Bone Construct(s) (corpses={0}, boneMinions={1}).",
                                    corpseClusterCount, boneMinions);
                                return LogicResult.Provided;
                            }
                        }
                    }
                }

                // Keep evading/circling when an engaged Unique boss temporarily phases untargetable/immune (e.g. Geonor mist/blood-beam phase)
                Monster phasingBoss = null;
                try
                {
                    var rawMonsters = LokiPoe.ObjectManager.GetObjectsByType<Monster>();
                    if (rawMonsters != null)
                    {
                        foreach (var m in rawMonsters)
                        {
                            try
                            {
                                if (m == null || !m.IsValid || m.IsDead || m.Health <= 0 ||
                                    m.Health >= m.MaxHealth || !m.IsHostile || m.Rarity != Rarity.Unique ||
                                    m.Distance > 95f || IsIgnoredDaemonEntity(m))
                                    continue;
                                if (_stalledTargetBlacklist.TryGetValue(m.Id, out long bUntil) && nowMs < bUntil)
                                    continue;
                                Vector2i mPos = m.Position;
                                if (SegmentIntersectsAnyBlockage(myPos, mPos, blockingDoors))
                                    continue;
                                if (!HasPathToMonster(myPos, m, mPos, blockingDoors))
                                    continue;
                                phasingBoss = m;
                                break;
                            }
                            catch (InvalidDataException) { }
                        }
                    }
                }
                catch (InvalidDataException) { }

                if (phasingBoss != null)
                {
                    bool isYamaPhasing = (phasingBoss.Name != null && phasingBoss.Name.Contains("Yama", StringComparison.OrdinalIgnoreCase)) ||
                                         (phasingBoss.Metadata != null && phasingBoss.Metadata.Contains("YamaBoss", StringComparison.OrdinalIgnoreCase));
                    if (isYamaPhasing && TryFindYamaSafeShadow(myPos, nowMs, true, out Vector2i yamaShadowPos))
                    {
                        float shadowDist = myPos.Distance(yamaShadowPos);
                        if (shadowDist > 10f && PlayerMoverManager.Current != null)
                        {
                            if (shadowDist > 26f && nowMs - _lastKiteMs >= 700)
                            {
                                _lastKiteMs = nowMs;
                                LokiPoe.ProcessHookManager.ClearAllKeyStates();
                                MouseManager.SetMousePos("ForbiddenRitesRoutine.YamaShadowDodge", yamaShadowPos, false);
                                LokiPoe.Input.SimulateKeyEvent(Keys.Space, true, false, true);
                                await Coroutine.Sleep(75);
                                if (!IsInputSafe())
                                    return LogicResult.Unprovided;
                            }
                            PlayerMoverManager.Current.MoveTowards(yamaShadowPos);
                        }
                        await Coroutine.Sleep(45);
                        return LogicResult.Provided;
                    }

                    if (nowMs - _lastBossOrbitMs >= 350 &&
                        (TryGetBossCirclingPosition(myPos, phasingBoss.Position, 28, out Vector2i phaseSpot) ||
                         TryGetWigglePosition(myPos, phasingBoss.Position, 20, out phaseSpot)) &&
                        PlayerMoverManager.Current != null &&
                        PlayerMoverManager.Current.MoveTowards(phaseSpot))
                    {
                        _lastBossOrbitMs = nowMs;
                        await Coroutine.Sleep(45);
                        return LogicResult.Provided;
                    }
                    await Coroutine.Sleep(45);
                    return LogicResult.Provided;
                }

                // Yama The White 4-Shadow Safe Zone: even if Yama himself is momentarily absent/far (>95f) or targetable,
                // follow the blue/crackling shadow to stay inside the safe Chaos-explosion circle.
                string curAreaName = LokiPoe.CurrentWorldArea?.Name;
                if (!string.IsNullOrEmpty(curAreaName) &&
                    curAreaName.Contains("Halls of the Dead", StringComparison.OrdinalIgnoreCase) &&
                    TryFindYamaSafeShadow(myPos, nowMs, false, out Vector2i activeShadowPos) &&
                    myPos.Distance(activeShadowPos) > 10f &&
                    PlayerMoverManager.Current != null)
                {
                    if (myPos.Distance(activeShadowPos) > 26f && nowMs - _lastKiteMs >= 700)
                    {
                        _lastKiteMs = nowMs;
                        LokiPoe.ProcessHookManager.ClearAllKeyStates();
                        MouseManager.SetMousePos("ForbiddenRitesRoutine.YamaShadowDodge", activeShadowPos, false);
                        LokiPoe.Input.SimulateKeyEvent(Keys.Space, true, false, true);
                        await Coroutine.Sleep(75);
                        if (!IsInputSafe())
                            return LogicResult.Unprovided;
                    }
                    PlayerMoverManager.Current.MoveTowards(activeShadowPos);
                    await Coroutine.Sleep(45);
                    return LogicResult.Provided;
                }

                // Viper Napuatzi Phalanx phase: when Viper Napuatzi goes airborne/untargetable, ViperLegionnaireShieldNapuatzi
                // walls poke inward from the arena perimeter. Applies in BOTH Act 3 (G3_14) and Endgame Bazaar (MapBazaar).
                if (IsViperNapuatziArenaArea(LokiPoe.CurrentWorldArea?.Id, LokiPoe.CurrentWorldArea?.Name) &&
                    PlayerMoverManager.Current != null)
                {
                    bool viperBossDead = false;
                    Monster closestSpearWall = null;
                    float closestSpearDist = float.MaxValue;
                    Monster viperBossObj = null;
                    int minX = int.MaxValue, maxX = int.MinValue, minY = int.MaxValue, maxY = int.MinValue;
                    int wallCount = 0;
                    try
                    {
                        foreach (var m in LokiPoe.ObjectManager.GetObjectsByType<Monster>())
                        {
                            if (m == null || !m.IsValid || m.Distance > 180f)
                                continue;
                            string meta = m.Metadata ?? string.Empty;
                            if (meta.Contains("ViperNapuatzi", StringComparison.OrdinalIgnoreCase))
                            {
                                if (m.IsDead)
                                {
                                    viperBossDead = true;
                                    continue;
                                }
                                viperBossObj = m;
                            }
                            if (m.IsDead)
                                continue;
                            if (meta.Contains("ViperLegionnaireShieldNapuatzi", StringComparison.OrdinalIgnoreCase))
                            {
                                if (m.Position.X < minX) minX = m.Position.X;
                                if (m.Position.X > maxX) maxX = m.Position.X;
                                if (m.Position.Y < minY) minY = m.Position.Y;
                                if (m.Position.Y > maxY) maxY = m.Position.Y;
                                wallCount++;
                                if (m.Distance < closestSpearDist)
                                {
                                    closestSpearDist = m.Distance;
                                    closestSpearWall = m;
                                }
                            }
                        }
                    }
                    catch (InvalidDataException) { }

                    bool viperFightStarted = !viperBossDead && (viperBossObj == null || !viperBossObj.IsTargetable || viperBossObj.HealthPercent < 99.9f);
                    bool phalanxActive = !viperBossDead &&
                                         wallCount > 0 &&
                                         viperFightStarted &&
                                         (viperBossObj != null || closestSpearDist <= 55f) &&
                                         (viperBossObj == null || !viperBossObj.IsTargetable || closestSpearDist < 28f);
                    if (phalanxActive)
                    {
                        Vector2i arenaCenter = new Vector2i((minX + maxX) / 2, (minY + maxY) / 2);
                        Vector2i safeCenter = ExilePather.FastWalkablePositionFor(arenaCenter, 15, true);
                        if (safeCenter == Vector2i.Zero)
                            safeCenter = arenaCenter;

                        if (closestSpearWall != null && closestSpearDist < 22f &&
                            nowMs - _lastKiteMs >= 900 &&
                            myPos.Distance(safeCenter) > 6f)
                        {
                            _lastKiteMs = nowMs;
                            _lastBossOrbitMs = nowMs;
                            if (!_viperPhalanxDodgeLogSw.IsRunning || _viperPhalanxDodgeLogSw.ElapsedMilliseconds >= 5000)
                            {
                                _viperPhalanxDodgeLogSw.Restart();
                                Log.InfoFormat("[ForbiddenRitesRoutine] Viper Phalanx Dodge Roll toward center {0} (spearDist={1:F1}).",
                                    safeCenter, closestSpearDist);
                            }
                            else
                            {
                                Log.DebugFormat("[ForbiddenRitesRoutine] Viper Phalanx Dodge Roll toward center {0} (spearDist={1:F1}).",
                                    safeCenter, closestSpearDist);
                            }
                            LokiPoe.ProcessHookManager.ClearAllKeyStates();
                            MouseManager.SetMousePos("ForbiddenRitesRoutine.ViperCenterDodge", safeCenter, false);
                            LokiPoe.Input.SimulateKeyEvent(Keys.Space, true, false, true);
                            await Coroutine.Sleep(180);
                            return LogicResult.Provided;
                        }

                        if (nowMs - _lastBossOrbitMs >= 250)
                        {
                            Vector2i evadeTarget = Vector2i.Zero;
                            if (myPos.Distance(safeCenter) > 8f &&
                                ExilePather.PathExistsBetween(myPos, safeCenter))
                            {
                                evadeTarget = safeCenter;
                            }
                            else if (TryGetBossCirclingPosition(myPos, safeCenter, 5, out Vector2i orbitCenter))
                            {
                                evadeTarget = orbitCenter;
                            }
                            else if (myPos.Distance(safeCenter) > 3f &&
                                     ExilePather.PathExistsBetween(myPos, safeCenter))
                            {
                                evadeTarget = safeCenter;
                            }

                            if (evadeTarget != Vector2i.Zero && PlayerMoverManager.Current.MoveTowards(evadeTarget))
                            {
                                _lastBossOrbitMs = nowMs;
                                await Coroutine.Sleep(45);
                                return LogicResult.Provided;
                            }
                            if (myPos.Distance(safeCenter) > 8f)
                            {
                                // Fallback when closing spear wall blocks ExilePather.PathExistsBetween/MoveTowards:
                                // force direct inward roll/move toward arena center so we never stand frozen on the spears.
                                _lastBossOrbitMs = nowMs;
                                LokiPoe.ProcessHookManager.ClearAllKeyStates();
                                MouseManager.SetMousePos("ForbiddenRitesRoutine.ViperCenterUnstuck", safeCenter, false);
                                if (nowMs - _lastKiteMs >= 750)
                                {
                                    _lastKiteMs = nowMs;
                                    LokiPoe.Input.SimulateKeyEvent(Keys.Space, true, false, true);
                                    await Coroutine.Sleep(150);
                                }
                                else
                                {
                                    PlayerMoverManager.Current.MoveTowards(safeCenter);
                                    await Coroutine.Sleep(55);
                                }
                                return LogicResult.Provided;
                            }
                        }
                        else if (viperBossObj == null || !viperBossObj.IsTargetable)
                        {
                            await Coroutine.Sleep(45);
                            return LogicResult.Provided;
                        }
                    }
                }

                // Awaken unstarted/hidden Unique boss encounters (e.g. Count Geonor with "hidden_monster" aura at arena edge)
                Monster hiddenBoss = null;
                try
                {
                    var rawMonsters = LokiPoe.ObjectManager.GetObjectsByType<Monster>();
                    if (rawMonsters != null)
                    {
                        foreach (var m in rawMonsters)
                        {
                            try
                            {
                                if (m == null || !m.IsValid || !m.IsAliveHostile || !m.IsTargetable ||
                                    m.CannotDie || m.Rarity != Rarity.Unique || !m.IsHidden ||
                                    m.Distance <= 20f || m.Distance > 95f ||
                                    m.GetStat(StatTypeGGG.CannotBeDamaged) != 0 ||
                                    m.GetStat(StatTypeGGG.BaseCannotBeDamaged) != 0 ||
                                    IsIgnoredDaemonEntity(m))
                                    continue;
                                if (_stalledTargetBlacklist.TryGetValue(m.Id, out long bUntil) && nowMs < bUntil)
                                    continue;
                                Vector2i mPos = m.Position;
                                if (SegmentIntersectsAnyBlockage(myPos, mPos, blockingDoors))
                                    continue;
                                if (!HasPathToMonster(myPos, m, mPos, blockingDoors))
                                    continue;
                                hiddenBoss = m;
                                break;
                            }
                            catch (InvalidDataException) { }
                        }
                    }
                }
                catch (InvalidDataException) { }

                if (hiddenBoss != null && PlayerMoverManager.Current != null &&
                    PlayerMoverManager.Current.MoveTowards(hiddenBoss.Position))
                {
                    await Coroutine.Sleep(50);
                    return LogicResult.Provided;
                }
                await TryEnsureWeaponSet1Async();
                return LogicResult.Unprovided;
            }

            _profHazScanMs = profSw.ElapsedMilliseconds;
            Monster primaryTarget = hostiles[0];

            // Azmeri Wisp Tether Leash: if combat kiting/chasing pulled us > 52f from an active roaming Wisp,
            // leash back toward the Wisp unless pinned by immediate melee (<= 14f) or fighting an already-SpiritPossessed Rare/Unique!
            if (RefreshAndGetActiveAzmeriWispTether(out Vector2i tetherWispPos, out _, out _, out _) &&
                myPos.Distance(tetherWispPos) > 52f &&
                !hostiles.Any(h => h != null && h.Distance <= 14f) &&
                !(primaryTarget.Rarity >= Rarity.Rare && IsMonsterSpiritPossessed(primaryTarget)) &&
                PlayerMoverManager.Current != null &&
                PlayerMoverManager.Current.MoveTowards(tetherWispPos))
            {
                await Coroutine.Sleep(45);
                return LogicResult.Provided;
            }

            try
            {
                if (primaryTarget.Id != _trackedTargetId)
                {
                    _trackedTargetId = primaryTarget.Id;
                    _trackedTargetHp = primaryTarget.HealthPercent;
                    _trackedTargetStartMs = nowMs;
                    _trackedTargetInitialHp = primaryTarget.HealthPercent;
                    _trackedTargetFirstSeenMs = nowMs;
                    _trackedMoveStallStartMs = 0;
                    _trackedMoveBestDist = float.MaxValue;
                }
                else
                {
                    if (Math.Abs(primaryTarget.HealthPercent - _trackedTargetHp) >= 0.5f)
                    {
                        _trackedTargetHp = primaryTarget.HealthPercent;
                        _trackedTargetStartMs = nowMs;
                    }

                    bool flatStall = nowMs - _trackedTargetStartMs >= 8000;
                    bool cumulativeStall = nowMs - _trackedTargetFirstSeenMs >= 14000 &&
                                           (_trackedTargetInitialHp - primaryTarget.HealthPercent) < 15.0f;
                    bool blockedUnique = primaryTarget.Rarity == Rarity.Unique &&
                        (SegmentIntersectsAnyBlockage(myPos, primaryTarget.Position, blockingDoors) ||
                         (hasClosedDoorNearby && !HasPathToMonster(myPos, primaryTarget, primaryTarget.Position, blockingDoors)));
                    if ((primaryTarget.Rarity < Rarity.Unique && (flatStall || cumulativeStall) && LokiPoe.Me.ManaPercent >= 15f) || blockedUnique)
                    {
                        _stalledTargetBlacklist[primaryTarget.Id] = nowMs + 15000;
                        Log.WarnFormat("[ForbiddenRitesRoutine] Blacklisting stalled/blocked target '{0}' (HP={1:F1}%, initial={2:F1}%, flat={3}, cum={4}, blockedUnique={5}) for 15s.",
                            primaryTarget.Name, primaryTarget.HealthPercent, _trackedTargetInitialHp, flatStall, cumulativeStall, blockedUnique);
                        _trackedTargetId = -1;
                        _trackedMoveStallStartMs = 0;
                        _trackedMoveBestDist = float.MaxValue;
                        hostiles.RemoveAt(0);
                        if (hostiles.Count == 0)
                            return LogicResult.Unprovided;
                        primaryTarget = hostiles[0];
                    }
                }
            }
            catch (InvalidDataException)
            {
                return LogicResult.Unprovided;
            }
            Monster closestHostile = null;
            float closestDist = float.MaxValue;
            foreach (var m in hostiles)
            {
                try
                {
                    if (m != null && m.IsValid && m.Distance < closestDist)
                    {
                        closestDist = m.Distance;
                        closestHostile = m;
                    }
                }
                catch (InvalidDataException) { }
            }
            if (closestHostile == null)
                return LogicResult.Unprovided;

            // 2b. Campaign Speedrun XP Curve & Isolated White-Straggler Skipping:
            // Safe XP Band: SafeMargin = 3 + (PlayerLevel / 16). When on or above the safe XP curve,
            // never stop to chase 1 distant Normal (white) straggler (> 20f away and not in Cull range),
            // or 2 Normal stragglers (> 28f away or without Contagion+ED combo);
            // ALWAYS engage Magic (3.5x XP), Rare, Unique, dense packs (>= 3), 2-mob Normal drive-bys <= 28f with Contagion+ED, or monsters <= 20f!
            bool isEndgameMap = LokiPoe.CurrentWorldArea?.IsMap == true;
            int partyCountForSkip = 0;
            try { partyCountForSkip = LokiPoe.InstanceInfo.PartyMembers?.Count ?? 0; } catch { }
            int monstersRemForSkip = 999;
            if (isEndgameMap)
            {
                try { monstersRemForSkip = LokiPoe.InstanceInfo.MonstersRemaining; } catch { }
            }
            float normalStragglerMinDist = (isEndgameMap && monstersRemForSkip > 15 && LokiPoe.Me.HealthPercent >= 80f) ? 10f : 20f;
            if (partyCountForSkip < 2 &&
                (isEndgameMap || (settings.SkipIsolatedWhiteStragglersOnXpPace && IsOnOrAboveSafeXpCurve(out _, out _, out _))) &&
                hostiles.Count <= 2 &&
                hostiles.All(m => m.Rarity == Rarity.Normal && !IsInCullRange(m) && GetPriorityTargetBonus(m.Name, m.Metadata) <= 0.0) &&
                closestHostile.Distance > normalStragglerMinDist)
            {
                bool canDriveByPair = !isEndgameMap &&
                    hostiles.Count == 2 &&
                    closestHostile.Distance <= 28f &&
                    FindUsableSkillSlot("Contagion") != -1 &&
                    FindUsableSkillSlot("Essence Drain", "EssenceDrain", "Siphon") != -1;
                if (!canDriveByPair)
                    return LogicResult.Unprovided;
            }

            // 2b2. Dot-and-Dash Rush: on <= 5 Normal/Magic mobs in an Endgame map (no Rare/Unique, not blocking path <= 14f),
            // toss 1x Contagion on an uninfected mob as we pass and return Unprovided so ZoneExplorerTask keeps sprinting.
            bool rushHasRareOrBoss = hostiles.Any(m => m != null && m.Rarity >= Rarity.Rare);
            bool rushLowHpOrEs = LokiPoe.Me.HealthPercent <= 60f ||
                                 (LokiPoe.Me.EnergyShieldMax > 0 && LokiPoe.Me.EnergyShieldPercent <= 35f);
            bool rushInRitual = false;
            try { rushInRitual = LokiPoe.InstanceInfo.Ritual.IsRitualActive; } catch { }
            bool rushNearRitualBlocker = false;
            try
            {
                rushNearRitualBlocker = LokiPoe.ObjectManager.Objects.Any(o =>
                    o != null && o.IsValid && o.Distance <= 50f &&
                    (o.Metadata ?? string.Empty).Contains("RitualBlocker", StringComparison.OrdinalIgnoreCase));
            }
            catch { }
            bool rushInAbyss = false;
            try
            {
                rushInAbyss = hostiles.Any(m => m != null && (m.Metadata ?? string.Empty).Contains("Abyss", StringComparison.OrdinalIgnoreCase)) ||
                              LokiPoe.InstanceInfo.MinimapIcons.Any(i => i != null && i.MinimapIcon != null &&
                                  i.LastSeenPosition != Vector2i.Zero &&
                                  i.LastSeenPosition.Distance(LokiPoe.Me.Position) <= 120f &&
                                  ((i.MinimapIcon.Name ?? string.Empty).Contains("AbyssPitActive", StringComparison.OrdinalIgnoreCase) ||
                                   (i.MinimapIcon.Name ?? string.Empty).Contains("AbyssChestActive", StringComparison.OrdinalIgnoreCase)));
            }
            catch { }
            bool isSmallTrashRush = ShouldRushSmallTrashPack(
                settings.EnableDotAndDashMapClear,
                isEndgameMap,
                rushInRitual || rushInAbyss || rushNearRitualBlocker,
                rushHasRareOrBoss,
                hostiles.Count,
                closestHostile.Distance,
                rushLowHpOrEs);
            if (isSmallTrashRush)
            {
                int passContagionSlot = FindUsableSkillSlot("Contagion");
                if (passContagionSlot != -1 && nowMs - _lastAnyContagionMs >= 1500)
                {
                    var passTarget = hostiles
                        .Where(m => m != null && m.Distance <= settings.MaxCastRange &&
                                    !HasMonsterAura(m, "contagion", "Contagion") &&
                                    (!_contagionAppliedAtMs.TryGetValue(m.Id, out long cAt) || nowMs - cAt >= 4500))
                        .OrderBy(m => m.Distance)
                        .FirstOrDefault();
                    if (passTarget != null && await CastSkillAt(passContagionSlot, passTarget.Position, true))
                    {
                        RecordOffensiveCast();
                        _contagionAppliedAtMs[passTarget.Id] = nowMs;
                        _lastAnyContagionMs = nowMs;
                        Log.InfoFormat("[ForbiddenRitesRoutine] Drive-by Contagion (rush {0} trash) -> '{1}' (dist={2:F1}).",
                            hostiles.Count, passTarget.Name, passTarget.Distance);
                        return LogicResult.Provided;
                    }
                }
                return LogicResult.Unprovided;
            }

            // 2c. Timed Delirium Mirror Sprint Drive-By:
            // When sprinting a timed Delirium Mirror in an Endgame map, keep Spacebar Sprinting straight to the Map Boss:
            // only stop to fight Unique bosses or point-blank blockers (<= 12f).
            if (IsDeliriumFogSprintActive && isEndgameMap)
            {
                bool hasImmediateBossOrBlocker = hostiles.Any(m =>
                    (m.Rarity == Rarity.Unique && !(m.Metadata ?? string.Empty).Contains("Exile", StringComparison.OrdinalIgnoreCase)) ||
                    m.Distance <= 12f);
                if (!hasImmediateBossOrBlocker)
                    return LogicResult.Unprovided;
            }

            // 3. ExiledBot2 v0.11.0b Adaptive 3-Mode Positioning (Boss Circling / Escape / Wiggle)
            bool tookBurstHits = RecordPlayerHitWindow(nowMs, 2000, 3);
            int closeHostileCount = hostiles.Count(m => m.Distance <= 28f);
            int closeHostiles12f = hostiles.Count(m => m.Distance <= 12f);
            float hpPct = LokiPoe.Me.HealthPercent;
            float mpPct = LokiPoe.Me.ManaPercent;
            float esPct = LokiPoe.Me.EnergyShieldMax > 0 ? LokiPoe.Me.EnergyShieldPercent : 100f;
            bool isChaosInoculation = LokiPoe.Me.MaxHealth <= 50;
            bool isHybridOrCi = LokiPoe.Me.EnergyShieldMax >= LokiPoe.Me.MaxHealth * 0.4f;
            bool hasSignificantEsPool = isChaosInoculation || isHybridOrCi || LokiPoe.Me.EnergyShieldMax >= 300;
            bool esShieldsLowLife = isHybridOrCi && LokiPoe.Me.EnergyShieldMax >= 500 && esPct > decayConfig.BlinkTriggerEsPercent;
            float effectiveHpPct = isHybridOrCi
                ? (LokiPoe.Me.EnergyShield + LokiPoe.Me.Health) * 100f / Math.Max(1f, LokiPoe.Me.EnergyShieldMax + LokiPoe.Me.MaxHealth)
                : hpPct;
            EvaluateEsDefenseTrigger(
                LokiPoe.Me.EnergyShieldMax,
                esPct,
                closeHostiles12f,
                decayConfig,
                out bool esDefensiveTrigger,
                out bool esBlinkOrDodgeTrigger);
            bool esIsPrimaryPool = isChaosInoculation || LokiPoe.Me.EnergyShieldMax >= LokiPoe.Me.MaxHealth;
            esDefensiveTrigger &= hasSignificantEsPool && (esIsPrimaryPool || hpPct <= 70f);
            esBlinkOrDodgeTrigger &= hasSignificantEsPool && (esIsPrimaryPool || hpPct <= 55f);
            bool isUniqueBossNearby = hostiles.Any(m => m.Rarity == Rarity.Unique);
            bool forceAdaptiveEscape =
                esDefensiveTrigger ||
                (isChaosInoculation ? esPct < decayConfig.EnergyShieldEscapePercent : ((!esShieldsLowLife && hpPct < 55f) || (effectiveHpPct < 35f && (esShieldsLowLife || hpPct < 75f)))) ||
                closeHostileCount >= 6 ||
                (isUniqueBossNearby && effectiveHpPct < 45f);

            bool asalaStormActive = TryGetAsalaSandstormShieldAnchor(myPos, out Vector2i asalaShieldSpot);
            bool sioraLightSafeActive = TryGetSioraShiningMegalithSpot(myPos, out Vector2i sioraMegalithSpot);

            // 2b. Boss Arena Gate Entry Guard: if an open BossArenaSpikeGate / BossForceFieldDoor is between us and a Unique Boss,
            // walk cleanly inside past the gate before orbiting or casting so the gate doesn't lock us outside!
            var uniqueBossForGate = primaryTarget.Rarity == Rarity.Unique
                ? primaryTarget
                : hostiles.FirstOrDefault(m => m.Rarity == Rarity.Unique && m.Distance <= 75f);
            if (uniqueBossForGate != null && PlayerMoverManager.Current != null)
            {
                try
                {
                    if (SegmentIntersectsAnyBlockage(myPos, uniqueBossForGate.Position, blockingDoors))
                    {
                        Log.WarnFormat("[ForbiddenRitesRoutine] Unique boss '{0}' @ {1} is behind a closed/locked blockage; yielding combat.",
                            uniqueBossForGate.Name, uniqueBossForGate.Position);
                        return LogicResult.Unprovided;
                    }

                    TriggerableBlockage openBossGate = null;
                    List<TriggerableBlockage> closedBossGates = null;
                    var blockages = LokiPoe.ObjectManager.GetObjectsByType<TriggerableBlockage>();
                    if (blockages != null)
                    {
                        foreach (var b in blockages)
                        {
                            try
                            {
                                if (b == null || !b.IsValid || b.Metadata == null)
                                    continue;
                                bool isBossGateMeta = b.Metadata.Contains("BossArenaSpikeGate", StringComparison.OrdinalIgnoreCase) ||
                                                      b.Metadata.Contains("BossForceFieldDoor", StringComparison.OrdinalIgnoreCase);
                                if (!isBossGateMeta)
                                    continue;

                                if (b.IsOpened && b.Distance <= 55f && openBossGate == null)
                                    openBossGate = b;
                                else if (!b.IsOpened && b.Distance <= 95f)
                                {
                                    closedBossGates ??= new List<TriggerableBlockage>();
                                    closedBossGates.Add(b);
                                }
                            }
                            catch (InvalidDataException) { }
                        }
                    }

                    if (closedBossGates != null && closedBossGates.Count > 0)
                    {
                        TriggerableBlockage blockingClosedGate = null;
                        for (int i = 0; i < closedBossGates.Count; i++)
                        {
                            var cg = closedBossGates[i];
                            if (TryGetBlockageAabb(cg, out float gMinX, out float gMinY, out float gMaxX, out float gMaxY) &&
                                SegmentIntersectsBlockage(myPos, uniqueBossForGate.Position,
                                    new BlockageSnapshot(cg.Id, cg.Position, gMinX, gMinY, gMaxX, gMaxY, cg.Metadata ?? string.Empty)))
                            {
                                blockingClosedGate = cg;
                                break;
                            }
                        }

                        if (blockingClosedGate != null ||
                            !HasPathToMonster(myPos, uniqueBossForGate, uniqueBossForGate.Position, blockingDoors))
                        {
                            var logGate = blockingClosedGate ?? closedBossGates[0];
                            Log.WarnFormat("[ForbiddenRitesRoutine] Locked outside closed '{0}' @ {1} while boss '{2}' is inside @ {3}; yielding combat.",
                                logGate.Metadata, logGate.Position, uniqueBossForGate.Name, uniqueBossForGate.Position);
                            return LogicResult.Unprovided;
                        }
                    }

                    if (openBossGate != null)
                    {
                        float playerToBoss = myPos.Distance(uniqueBossForGate.Position);
                        float gateToBoss = openBossGate.Position.Distance(uniqueBossForGate.Position);
                        if (playerToBoss + 4f >= gateToBoss)
                        {
                            // Project 20 units PAST the open gate toward the boss so we step cleanly inside the arena
                            // instead of stopping on the outer lip (e.g. {1158, 3627}) before the gate slams shut.
                            Vector2i dir = uniqueBossForGate.Position - openBossGate.Position;
                            float len = (float)Math.Sqrt(dir.X * dir.X + dir.Y * dir.Y);
                            Vector2i insideSpot = len > 1f
                                ? new Vector2i(
                                    openBossGate.Position.X + (int)(dir.X / len * 20f),
                                    openBossGate.Position.Y + (int)(dir.Y / len * 20f))
                                : uniqueBossForGate.Position;
                            Vector2i insideTarget = ExilePather.FastWalkablePositionFor(insideSpot, 8, true);
                            if (insideTarget == Vector2i.Zero) insideTarget = openBossGate.Position;
                            if (PlayerMoverManager.Current.MoveTowards(insideTarget))
                            {
                                await Coroutine.Sleep(50);
                                return LogicResult.Provided;
                            }
                        }
                    }
                }
                catch (InvalidDataException) { }
            }

            if (settings.EnableKiting && (!isMeleeMartialBuild || (forceAdaptiveEscape && !isMeleeMartialBuild)))
            {
                // 3.0 Ritual Curse Override (The King in the Mists / Queen in the Mists Red vs. Purple Curse):
                // Red Ritual Curse ("Meditation") petrifies/stuns if the player moves; Purple Ritual Curse ("Dance") stuns if the player stands still!
                if (TryGetActiveRitualCurseDirective(out bool mustStandStill, out bool mustKeepMoving))
                {
                    if (mustKeepMoving && TryGetBossCirclingPosition(myPos, primaryTarget.Position, 20, out Vector2i danceSpot))
                    {
                        if (PlayerMoverManager.Current != null && PlayerMoverManager.Current.MoveTowards(danceSpot))
                        {
                            await Coroutine.Sleep(45);
                            return LogicResult.Provided;
                        }
                    }
                    // If mustStandStill is active, suppress non-emergency kiting/orbiting so we do not trigger the Red Curse petrify!
                }
                // 3.0b Jamanra Phase 2 Asala Sandstorm Shield Anchor: stay within 10f of Asala and fight adds from inside her shield
                // Leaving Asala's bubble during Sandstorm causes lethal Physical DoT regardless of HP%.
                else if (asalaStormActive)
                {
                    if (myPos.Distance(asalaShieldSpot) > 10f &&
                        PlayerMoverManager.Current != null &&
                        PlayerMoverManager.Current.MoveTowards(asalaShieldSpot))
                    {
                        await Coroutine.Sleep(50);
                        return LogicResult.Provided;
                    }
                    // Already inside <=10f of Asala's shield: suppress boss orbiting/kiting and fall through to cast!
                }
                else if (sioraLightSafeActive)
                {
                    if (myPos.Distance(sioraMegalithSpot) > 14f &&
                        PlayerMoverManager.Current != null &&
                        PlayerMoverManager.Current.MoveTowards(sioraMegalithSpot))
                    {
                        await Coroutine.Sleep(50);
                        return LogicResult.Provided;
                    }
                }
                // 3a. UNIQUE BOSS TANGENTIAL CIRCLING & TACTICAL PROFILE (Monitors nearby Unique Boss even while clearing adds):
                else if ((primaryTarget.Rarity == Rarity.Unique
                    ? primaryTarget
                    : hostiles.Where(m => m.Rarity == Rarity.Unique &&
                        (m.Distance <= 45f || ((m.Metadata ?? string.Empty).Contains("TheBeast", StringComparison.OrdinalIgnoreCase) && m.Distance <= 140f)))
                        .OrderBy(m => m.Distance).FirstOrDefault()) is Monster activeBoss &&
                    (activeBoss.Distance <= 45f || ((activeBoss.Metadata ?? string.Empty).Contains("TheBeast", StringComparison.OrdinalIgnoreCase) && activeBoss.Distance <= 140f)))
                {
                    BossTacticalProfile profile = GetBossTacticalProfile(activeBoss.Name, activeBoss.Metadata, isEndgameMap);
                    Vector2i bossAimPos = ResolveBossAimPosition(myPos, activeBoss, out bool bossHasProxy);
                    float effectiveBossDist = bossHasProxy ? myPos.Distance(bossAimPos) : activeBoss.Distance;
                    Vector2i? sigilAnchorBoss = IsSigilOfPowerActiveNear(myPos, nowMs, out Vector2i activeSigilBossPos) ? activeSigilBossPos : (Vector2i?)null;

                    // Track Unique Boss spawn timestamp & initial position to bait out PoE2's Spawn Damage Reduction window
                    if (!_bossFirstSeenAtMs.TryGetValue(activeBoss.Id, out long firstSeenMs))
                    {
                        firstSeenMs = nowMs;
                        _bossFirstSeenAtMs[activeBoss.Id] = firstSeenMs;
                        _bossSpawnPos[activeBoss.Id] = activeBoss.Position;
                        _bossEntryPos[activeBoss.Id] = myPos;
                    }

                    // Telegraph-driven slam/leap dodge: react immediately to boss wind-up skills (e.g., ChannelledSlam, GeometryAttack, Slam/Leap/Beam/Breath/Lunge)
                    var bossAct = activeBoss.CurrentAction;
                    string bossSkill = bossAct?.Skill?.InternalName ?? string.Empty;
                    string bossSkillName = bossAct?.Skill?.Name ?? string.Empty;
                    bool isBeastTelegraph = IsBeastTelegraphSkill(bossSkill, bossSkillName);
                    bool isSlamTelegraph = isBeastTelegraph || (!string.IsNullOrEmpty(bossSkill) &&
                        (bossSkill.Equals("ChannelledSlam", StringComparison.OrdinalIgnoreCase) ||
                         bossSkill.Equals("GeometryAttack", StringComparison.OrdinalIgnoreCase) ||
                         bossSkill.IndexOf("Slam", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         bossSkill.IndexOf("Leap", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         bossSkill.IndexOf("Lunge", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         bossSkill.IndexOf("Beam", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         bossSkill.IndexOf("Breath", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         bossSkill.IndexOf("Cleave", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         bossSkill.IndexOf("Charge", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         bossSkill.IndexOf("Frost", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         bossSkill.IndexOf("Ice", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         bossSkill.IndexOf("Blast", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         bossSkill.IndexOf("Spray", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         bossSkill.IndexOf("Blight", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         bossSkill.IndexOf("Kick", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         bossSkill.IndexOf("Vault", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         bossSkill.IndexOf("Barrage", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         bossSkill.IndexOf("Soulrend", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         bossSkill.IndexOf("Cone", StringComparison.OrdinalIgnoreCase) >= 0));

                    if (isSlamTelegraph && nowMs - _lastKiteMs >= (isBeastTelegraph ? 850 : 1000))
                    {
                        Vector2i threatAnchor = bossAct?.Destination != null && bossAct.Destination != Vector2i.Zero ? bossAct.Destination : bossAimPos;
                        if (myPos.Distance(threatAnchor) <= 32f || effectiveBossDist <= 55f || isBeastTelegraph)
                        {
                            Vector2i telegraphDodge = Vector2i.Zero;
                            bool foundSafe = false;
                            if (bossHasProxy && isBeastTelegraph)
                            {
                                // The Beast Phase 1 (geometry_spell / change_to_stance1 center red laser):
                                // dodge to the outer West/East wing of the north ridge away from center X!
                                float bestScore = float.MinValue;
                                for (int r = 25; r <= 55; r += 10)
                                {
                                    for (int deg = 0; deg < 360; deg += 30)
                                    {
                                        double rad = deg * (Math.PI / 180.0);
                                        Vector2i cand = new Vector2i(myPos.X + (int)(Math.Cos(rad) * r), myPos.Y + (int)(Math.Sin(rad) * r));
                                        if (cand.Y < activeBoss.Position.Y + 35)
                                            continue;
                                        if (Math.Abs(cand.X - activeBoss.Position.X) < 35)
                                            continue;
                                        if (cand.Distance(bossAimPos) > 65f)
                                            continue;
                                        if (!ExilePather.IsWalkable(cand) || !ExilePather.PathExistsBetween(myPos, cand))
                                            continue;
                                        float score = Math.Abs(cand.X - activeBoss.Position.X) - cand.Distance(myPos) * 0.2f;
                                        if (score > bestScore)
                                        {
                                            bestScore = score;
                                            telegraphDodge = cand;
                                            foundSafe = true;
                                        }
                                    }
                                }
                            }
                            if (!foundSafe && activeBoss.Name != null && activeBoss.Name.Contains("Yama", StringComparison.OrdinalIgnoreCase))
                            {
                                // Yama The White: screen-wide apparition blast can be negated by putting an arena pillar between player and Yama (LoS blocked).
                                for (int deg = 0; deg < 360; deg += 30)
                                {
                                    double rad = deg * (Math.PI / 180.0);
                                    Vector2i cand = new Vector2i(myPos.X + (int)(Math.Cos(rad) * 34), myPos.Y + (int)(Math.Sin(rad) * 34));
                                    if (ExilePather.IsWalkable(cand) &&
                                        ExilePather.PathExistsBetween(myPos, cand) &&
                                        !ExilePather.Raycast(cand, activeBoss.Position, out _, true))
                                    {
                                        telegraphDodge = cand;
                                        foundSafe = true;
                                        break;
                                    }
                                }
                            }
                            if (!foundSafe)
                            {
                                foundSafe = (TryGetWigglePosition(myPos, threatAnchor, 30, out telegraphDodge, sigilAnchorBoss) &&
                                             telegraphDodge.Distance(bossAimPos) >= Math.Max(22f, effectiveBossDist - 2f)) ||
                                            TryGetKitePosition(myPos, bossAimPos, 32, out telegraphDodge, null, sigilAnchorBoss);
                            }
                            if (foundSafe)
                            {
                                _lastKiteMs = nowMs;
                                _lastProactiveKiteMs = nowMs;
                                _lastBossOrbitMs = nowMs;
                                Log.InfoFormat("[ForbiddenRitesRoutine] Boss Telegraph Dodge ({0}) from '{1}' (dist={2:F1}, dest={3}) -> {4}",
                                    string.IsNullOrEmpty(bossSkill) ? bossSkillName : bossSkill, activeBoss.Name, effectiveBossDist, threatAnchor, telegraphDodge);
                                LokiPoe.ProcessHookManager.ClearAllKeyStates();
                                MouseManager.SetMousePos("ForbiddenRitesRoutine.TelegraphDodge", telegraphDodge, false);
                                LokiPoe.Input.SimulateKeyEvent(Keys.Space, true, false, true);
                                await Coroutine.Sleep(200);
                                return LogicResult.Provided;
                            }
                        }
                    }

                    bool bossHasProximal = HasProximalIntangibility(activeBoss);

                    // If boss closes into dangerous melee reach and is not a Close-Hug boss (e.g., Queen of Filth / Zalmarath) or Proximal Intangibility, trigger dodge roll away!
                    float dangerJitter = (float)(LokiPoe.Random.NextDouble() * 2.0 - 1.0);
                    float dangerDistance = bossHasProxy ? 14f : ((profile.PreferredOrbitRadius >= 20 ? 13f : 9f) + dangerJitter);
                    if (!bossHasProximal && !profile.DisableCloseBackKite && effectiveBossDist <= dangerDistance &&
                        nowMs - _lastKiteMs >= 1600 && (_castsSinceLastKite > 0 || effectiveBossDist <= 9f))
                    {
                        Vector2i dodgeSpot;
                        bool hasDodge = (profile.LateralDodgeOnly || bossHasProxy)
                            ? TryGetWigglePosition(myPos, bossAimPos, 24, out dodgeSpot, sigilAnchorBoss)
                            : TryGetKitePosition(myPos, bossAimPos, 28, out dodgeSpot, null, sigilAnchorBoss);

                        if (hasDodge)
                        {
                            _lastKiteMs = nowMs;
                            _lastProactiveKiteMs = nowMs;
                            _lastBossOrbitMs = nowMs;
                            Log.InfoFormat("[ForbiddenRitesRoutine] Emergency Boss Dodge Roll from '{0}' (dist={1:F1}, lateralOnly={2}) -> {3}",
                                activeBoss.Name, effectiveBossDist, profile.LateralDodgeOnly || bossHasProxy, dodgeSpot);
                            LokiPoe.ProcessHookManager.ClearAllKeyStates();
                            MouseManager.SetMousePos("ForbiddenRitesRoutine.BossDodge", dodgeSpot, false);
                            LokiPoe.Input.SimulateKeyEvent(Keys.Space, true, false, true);
                            await Coroutine.Sleep(200);
                            return LogicResult.Provided;
                        }
                    }

                    // Kite/dodge away from close non-boss adds (e.g. Count Geonor's Court Werewolves) even during a boss fight
                    if (closestHostile != null && closestHostile.Id != activeBoss.Id &&
                        closestHostile.Distance <= 12f && nowMs - _lastKiteMs >= 700 &&
                        TryGetKitePosition(myPos, closestHostile.Position, 22, out Vector2i addKiteSpot, null, sigilAnchorBoss) &&
                        (!bossHasProximal || addKiteSpot.Distance(activeBoss.Position) <= decayConfig.ProximalIntangibilityMaxDist))
                    {
                        _lastKiteMs = nowMs;
                        Log.DebugFormat("[ForbiddenRitesRoutine] Boss-Add Escape from '{0}' (dist={1:F1}) -> {2}",
                            closestHostile.Name, closestHostile.Distance, addKiteSpot);
                        if (closestHostile.Distance <= 7f || ((hpPct <= 55f || (LokiPoe.Me.EnergyShieldMax > 0 && esPct <= 30f) || closeHostileCount >= 3) && closestHostile.Distance <= 12f))
                        {
                            _lastProactiveKiteMs = nowMs;
                            _lastBossOrbitMs = nowMs;
                            LokiPoe.ProcessHookManager.ClearAllKeyStates();
                            MouseManager.SetMousePos("ForbiddenRitesRoutine.AddDodge", addKiteSpot, false);
                            LokiPoe.Input.SimulateKeyEvent(Keys.Space, true, false, true);
                            await Coroutine.Sleep(200);
                            return LogicResult.Provided;
                        }

                        if (PlayerMoverManager.Current != null && PlayerMoverManager.Current.MoveTowards(addKiteSpot))
                        {
                            await Coroutine.Sleep(45);
                            return LogicResult.Provided;
                        }
                    }

                    if (bossHasProximal)
                    {
                        // Proximal Intangibility override: never kite outside 14f; clamp within 10f-14f and lateral-circle.
                        if ((activeBoss.Distance > decayConfig.ProximalIntangibilityMaxDist ||
                             activeBoss.Distance < decayConfig.ProximalIntangibilityMinDist ||
                             (nowMs - _lastBossOrbitMs >= 750 && _castsSinceLastKite > 0)) &&
                            nowMs - _lastBossOrbitMs >= 450 &&
                            TryGetProximalIntangibilityMoveSpot(
                                myPos,
                                activeBoss.Position,
                                decayConfig.ProximalIntangibilityMinDist,
                                decayConfig.ProximalIntangibilityMaxDist,
                                out Vector2i proxSpot) &&
                            (!sigilAnchorBoss.HasValue || proxSpot.Distance(sigilAnchorBoss.Value) <= 25f) &&
                            IsSafeFromBackCliffs(activeBoss, proxSpot))
                        {
                            _lastBossOrbitMs = nowMs;
                            if (PlayerMoverManager.Current != null && PlayerMoverManager.Current.MoveTowards(proxSpot))
                            {
                                await Coroutine.Sleep(45);
                                return LogicResult.Provided;
                            }
                        }
                    }
                    else
                    {
                        // For ranged profiles (radius >= 20), if boss gets closer than desired orbit, proactively back away!
                        float minKiteBoundary = bossHasProxy ? 20f : Math.Max(18f, profile.PreferredOrbitRadius - 4f);
                        if (profile.PreferredOrbitRadius >= 20 && effectiveBossDist < minKiteBoundary && nowMs - _lastProactiveKiteMs >= 700)
                        {
                            Vector2i backupSpot = Vector2i.Zero;
                            bool hasBackup = (bossHasProxy
                                ? TryGetWigglePosition(myPos, bossAimPos, 24, out backupSpot, sigilAnchorBoss) && backupSpot.Y >= activeBoss.Position.Y + 30
                                : TryGetKitePosition(myPos, bossAimPos, profile.PreferredOrbitRadius, out backupSpot, null, sigilAnchorBoss)) &&
                                IsSafeFromBackCliffs(activeBoss, backupSpot);
                            if (!hasBackup && activeBoss.Name != null &&
                                activeBoss.Name.Contains("Azarian", StringComparison.OrdinalIgnoreCase) &&
                                _bossSpawnPos.TryGetValue(activeBoss.Id, out var arenaCenter) &&
                                myPos.Distance(arenaCenter) > 12f)
                            {
                                backupSpot = arenaCenter;
                                hasBackup = true;
                            }
                            if (hasBackup)
                            {
                                _lastProactiveKiteMs = nowMs;
                                _lastBossOrbitMs = nowMs;
                                Log.DebugFormat("[ForbiddenRitesRoutine] Proactive Boss Kiting from '{0}' (dist={1:F1}, minRadius={2:F0}) -> {3}",
                                    activeBoss.Name, effectiveBossDist, minKiteBoundary, backupSpot);
                                if (PlayerMoverManager.Current != null && PlayerMoverManager.Current.MoveTowards(backupSpot))
                                {
                                    await Coroutine.Sleep(45);
                                    return LogicResult.Provided;
                                }
                            }
                        }

                        // Otherwise, execute smooth tangential orbiting at the boss's preferred tactical radius when focusing the boss
                        // For non-ContinuousOrbit ranged profiles, avoid orbit ping-pong inside [minKiteBoundary..52f];
                        // ContinuousOrbit bosses (e.g., The Beast) always keep strafing every 750ms!
                        bool alreadySafeRanged = !profile.ContinuousOrbit &&
                            profile.PreferredOrbitRadius >= 20 &&
                            effectiveBossDist >= minKiteBoundary &&
                            effectiveBossDist <= 52f;
                        long orbitCooldownMs = profile.ContinuousOrbit ? 750 : 850;
                        int orbitRadius = bossHasProxy ? 26 : profile.PreferredOrbitRadius;
                        if (primaryTarget.Id == activeBoss.Id &&
                            !alreadySafeRanged &&
                            effectiveBossDist >= minKiteBoundary - 2f &&
                            nowMs - Math.Max(_lastKiteMs, Math.Max(_lastBossOrbitMs, _lastProactiveKiteMs)) >= orbitCooldownMs &&
                            TryGetBossCirclingPosition(myPos, bossAimPos, orbitRadius, out Vector2i orbitSpot) &&
                            (!bossHasProxy || orbitSpot.Y >= activeBoss.Position.Y + 30) &&
                            (!sigilAnchorBoss.HasValue || orbitSpot.Distance(sigilAnchorBoss.Value) <= 25f) &&
                            IsSafeFromBackCliffs(activeBoss, orbitSpot))
                        {
                            _lastBossOrbitMs = nowMs;
                            Log.DebugFormat("[ForbiddenRitesRoutine] Orbiting Unique Boss '{0}' (dist={1:F1}, radius={2}) -> {3}",
                                activeBoss.Name, effectiveBossDist, orbitRadius, orbitSpot);
                            if (PlayerMoverManager.Current != null && PlayerMoverManager.Current.MoveTowards(orbitSpot))
                            {
                                await Coroutine.Sleep(45);
                                return LogicResult.Provided;
                            }
                        }
                    }
                }
                else
                {
                    // 3b. Normal / Magic / Rare Escape Mode: distinguish CI (MaxHealth <= 50) from Hybrid Life+ES (MaxHealth > 500)
                    // so a Hybrid Lich with healthy HP left never spam-rolls away when ES drops low!
                    bool primaryHasProximal = HasProximalIntangibility(primaryTarget) || HasProximalIntangibility(closestHostile);
                    if (primaryHasProximal)
                    {
                        if ((primaryTarget.Distance > decayConfig.ProximalIntangibilityMaxDist ||
                             primaryTarget.Distance < decayConfig.ProximalIntangibilityMinDist ||
                             esBlinkOrDodgeTrigger ||
                             (tookBurstHits && _castsSinceLastKite > 0)) &&
                            nowMs - _lastKiteMs >= 550 &&
                            TryGetProximalIntangibilityMoveSpot(
                                myPos,
                                primaryTarget.Position,
                                decayConfig.ProximalIntangibilityMinDist,
                                decayConfig.ProximalIntangibilityMaxDist,
                                out Vector2i proxPackSpot))
                        {
                            _lastKiteMs = nowMs;
                            _castsSinceLastKite = 0;
                            if (esBlinkOrDodgeTrigger && _consecutiveEscapes < 2)
                            {
                                _consecutiveEscapes++;
                                if (await TryBlinkOrDodgeAsync(proxPackSpot))
                                    return LogicResult.Provided;
                            }
                            if (PlayerMoverManager.Current != null && PlayerMoverManager.Current.MoveTowards(proxPackSpot))
                            {
                                await Coroutine.Sleep(55);
                                return LogicResult.Provided;
                            }
                        }
                    }
                    else
                    {
                        bool hybridHealthySingleTarget = !isChaosInoculation && LokiPoe.Me.MaxHealth > 500 && hpPct >= 75f && closeHostileCount <= 1;
                        bool healthyPools = isHybridOrCi ? (esPct >= decayConfig.EnergyShieldEscapePercent || hybridHealthySingleTarget) : hpPct >= 65f;
                        float adaptiveRange = hybridHealthySingleTarget ? 11f : (esDefensiveTrigger || effectiveHpPct <= 50f ? 20f : 10f);
                        float kiteDistThreshold = hybridHealthySingleTarget ? 11f : settings.KiteDistance;
                        bool allowNonEmergencyEscape = (isChaosInoculation || (isHybridOrCi && esIsPrimaryPool))
                            ? (esPct <= Math.Max(65f, decayConfig.EnergyShieldEscapePercent) || effectiveHpPct <= 70f)
                            : (hpPct <= 70f || effectiveHpPct <= 65f);
                        bool shouldEscapePack = ShouldEscapeNormalPack(
                            hpPct,
                            esPct,
                            isHybridOrCi,
                            esDefensiveTrigger,
                            effectiveHpPct,
                            closestHostile.Distance,
                            closestHostile.Rarity,
                            closeHostileCount,
                            kiteDistThreshold,
                            forceAdaptiveEscape,
                            adaptiveRange,
                            allowNonEmergencyEscape);
                        bool criticalHpImminent = isChaosInoculation ? esPct <= decayConfig.BlinkTriggerEsPercent : (!esShieldsLowLife && hpPct <= 35f);
                        bool canReKite = _castsSinceLastKite >= 2 ||
                            ((criticalHpImminent || esBlinkOrDodgeTrigger) && closestHostile.Distance <= 12f && _consecutiveEscapes < 2);
                        long adaptiveCooldownMs = (hpPct >= 70f && (!isHybridOrCi || esPct >= 40f)) ? 2600 : 1500;
                        bool hasActiveSigil = IsSigilOfPowerActiveNear(myPos, nowMs, out Vector2i activeSigilPos);
                        Vector2i? sigilAnchor = hasActiveSigil ? activeSigilPos : (Vector2i?)null;
                        bool didAdaptiveEscapeMove = false;
                        if (canReKite &&
                            shouldEscapePack &&
                            nowMs - _lastKiteMs >= adaptiveCooldownMs &&
                            TryGetKitePosition(myPos, closestHostile.Position, 26, out Vector2i kiteSpot, hostiles, sigilAnchor))
                        {
                            _lastKiteMs = nowMs;
                            _castsSinceLastKite = 0;
                            Log.DebugFormat("[ForbiddenRitesRoutine] Adaptive Escape from '{0}' (dist={1:F1}, hp={2:F0}%, es={3:F0}%, mp={4:F0}%, close={5}) -> {6}",
                                closestHostile.Name, closestHostile.Distance, hpPct, esPct, mpPct, closeHostileCount, kiteSpot);

                            bool lowEsEmergency = esBlinkOrDodgeTrigger ||
                                (isHybridOrCi && esPct <= decayConfig.BlinkTriggerEsPercent &&
                                 (isChaosInoculation || hpPct <= 60f ||
                                  (esIsPrimaryPool && closeHostileCount >= 3 && closestHostile.Distance <= 12f) ||
                                  (esIsPrimaryPool && esPct <= 5f && closestHostile.Rarity >= Rarity.Rare && closestHostile.Distance <= 16f)));
                            bool healthyForWalkKite = hpPct >= 75f && (!isHybridOrCi || esPct >= 40f);
                            bool isTrueEmergency = !healthyForWalkKite && _consecutiveEscapes < 2 &&
                                (((!hybridHealthySingleTarget && effectiveHpPct <= 28f && (isChaosInoculation || hpPct <= 50f || closeHostileCount >= 3)) ||
                                  (lowEsEmergency && closestHostile.Distance <= 14f) ||
                                  (closestHostile.Distance <= 6f && closeHostileCount >= 4)));
                            if (isTrueEmergency)
                            {
                                _consecutiveEscapes++;
                                if (await TryBlinkOrDodgeAsync(kiteSpot))
                                    return LogicResult.Provided;
                                if (!IsInputSafe())
                                    return LogicResult.Unprovided;
                                PlayerMoverManager.Current?.MoveTowards(kiteSpot);
                                await Coroutine.Sleep(60);
                                return LogicResult.Provided;
                            }

                            if (PlayerMoverManager.Current != null && PlayerMoverManager.Current.MoveTowards(kiteSpot))
                            {
                                didAdaptiveEscapeMove = true;
                                return LogicResult.Provided;
                            }
                        }

                        // 3c. Lateral Wiggle Mode: dodge projectile volleys when taking >=3 hits in 2000ms or fighting >=2 enemies.
                        // Mutually exclusive with Adaptive Escape in the same tick so we never stack 130ms + 75ms movement sleeps.
                        // When standing inside an active Sigil of Power, stay inside the Sigil radius unless taking burst hits.
                        if ((tookBurstHits || primaryTarget.Rarity >= Rarity.Rare) &&
                            ShouldAllowLateralWiggleInTick(
                                didAdaptiveEscapeMove,
                                canReKite,
                                tookBurstHits,
                                hostiles.Count,
                                forceAdaptiveEscape,
                                nowMs,
                                _lastWiggleMs,
                                wiggleCooldownMs: 4000) &&
                            TryGetWigglePosition(myPos, primaryTarget.Position, 16, out Vector2i wiggleSpot, sigilAnchor) &&
                            (!hasActiveSigil || tookBurstHits || wiggleSpot.Distance(activeSigilPos) <= 24f))
                        {
                            _lastWiggleMs = nowMs;
                            _castsSinceLastKite = 0;
                            if (PlayerMoverManager.Current != null && PlayerMoverManager.Current.MoveTowards(wiggleSpot))
                            {
                                return LogicResult.Provided;
                            }
                        }
                    }
                }
            }

            // 3d. Critical-HP/ES Evasive Kite Guard & Convalescence Backup:
            // Respect Proximal Intangibility 10f-14f clamp, and trigger Blink/Dodge Roll at ES <= 40% (or ES <= 55% with >=4 close hostiles <=12f).
            if (esDefensiveTrigger && !HasActiveConvalescenceBuff() && CanActivateConvalescenceCooldown(5000))
            {
                int slotConv = FindUsableSkillSlot("Convalescence");
                if (slotConv != -1)
                {
                    try
                    {
                        LokiPoe.InGameState.SkillBarHud.Use(slotConv, false);
                        NotifyConvalescenceActivated();
                        Log.InfoFormat("[ForbiddenRitesRoutine] Triggered Convalescence (ES={0:F0}% <= {1:F0}%).",
                            esPct, decayConfig.EnergyShieldEscapePercent);
                        await Coroutine.Sleep(60);
                        if (!IsInputSafe())
                            return LogicResult.Unprovided;
                    }
                    catch (InvalidDataException) { }
                }
            }

            bool isExtendedCritBoss = closestHostile != null &&
                ((closestHostile.Metadata != null && closestHostile.Metadata.Contains("TitanBoss", StringComparison.OrdinalIgnoreCase)) ||
                 (closestHostile.Name != null && closestHostile.Name.Contains("Tor Gul", StringComparison.OrdinalIgnoreCase)) ||
                 (closestHostile.Metadata != null && closestHostile.Metadata.Contains("TorGul", StringComparison.OrdinalIgnoreCase)));
            float critKiteRange = isExtendedCritBoss ? 110f : 70f;
            bool lowVitalPool = esBlinkOrDodgeTrigger ||
                (isChaosInoculation
                    ? (esPct <= decayConfig.EnergyShieldEscapePercent)
                    : ((!esShieldsLowLife && hpPct <= 55f) || ((esIsPrimaryPool || hpPct <= 65f) && isHybridOrCi && esPct <= decayConfig.BlinkTriggerEsPercent && closestHostile != null && closestHostile.Distance <= 20f)));
            bool criticalAbortCast = closestHostile != null && closestHostile.Distance <= 18f &&
                (esBlinkOrDodgeTrigger ||
                 (isChaosInoculation
                     ? (esPct <= decayConfig.BlinkTriggerEsPercent)
                     : ((!esShieldsLowLife && hpPct <= 28f) ||
                        (hpPct <= 35f && isHybridOrCi && esPct <= decayConfig.BlinkTriggerEsPercent))));
            long critCooldownMs = criticalAbortCast ? 900 : 1400;
            bool canCritKite = (nowMs - _lastCritKiteMs >= critCooldownMs) &&
                               (_castsSinceLastKite > 0 || (criticalAbortCast && _consecutiveEscapes < 2));
            bool critTargetHasProximal = HasProximalIntangibility(primaryTarget) || HasProximalIntangibility(closestHostile);
            if (!asalaStormActive && !sioraLightSafeActive && lowVitalPool && canCritKite && closestHostile != null && closestHostile.Distance <= critKiteRange)
            {
                Vector2i critSpot = Vector2i.Zero;
                bool foundCritSpot = critTargetHasProximal
                    ? TryGetProximalIntangibilityMoveSpot(
                        myPos,
                        primaryTarget.Position,
                        decayConfig.ProximalIntangibilityMinDist,
                        decayConfig.ProximalIntangibilityMaxDist,
                        out critSpot)
                    : (TryGetKitePosition(myPos, closestHostile.Position, 30, out critSpot, hostiles) ||
                       TryGetWigglePosition(myPos, closestHostile.Position, 22, out critSpot) ||
                       TryGetBossCirclingPosition(myPos, closestHostile.Position, 30, out critSpot) ||
                       TryGetWigglePosition(myPos, closestHostile.Position, 12, out critSpot));
                if (foundCritSpot)
                {
                    if (criticalAbortCast && nowMs - _lastKiteMs >= 1000)
                    {
                        _lastCritKiteMs = nowMs;
                        _lastKiteMs = nowMs;
                        _lastProactiveKiteMs = nowMs;
                        _lastBossOrbitMs = nowMs;
                        _castsSinceLastKite = 0;
                        _consecutiveEscapes++;
                        Log.InfoFormat("[ForbiddenRitesRoutine] Critical-HP/ES Blink/Dodge (hp={0:F0}%, es={1:F0}%, close12f={2}) away from '{3}' ({4:F1}f) -> {5}",
                            hpPct, esPct, closeHostiles12f, closestHostile.Name, closestHostile.Distance, critSpot);
                        if (await TryBlinkOrDodgeAsync(critSpot))
                            return LogicResult.Provided;
                        if (!IsInputSafe())
                            return LogicResult.Unprovided;
                        PlayerMoverManager.Current?.MoveTowards(critSpot);
                        await Coroutine.Sleep(60);
                        return LogicResult.Provided;
                    }

                    if (PlayerMoverManager.Current != null && PlayerMoverManager.Current.MoveTowards(critSpot))
                    {
                        _lastCritKiteMs = nowMs;
                        _castsSinceLastKite = 0;
                        await Coroutine.Sleep(80);
                        if (!IsInputSafe())
                            return LogicResult.Unprovided;
                        if (criticalAbortCast)
                        {
                            _consecutiveEscapes++;
                            return LogicResult.Provided;
                        }
                        LokiPoe.ProcessHookManager.ClearAllKeyStates();
                        try
                        {
                            if (!primaryTarget.IsValid || primaryTarget.IsDead)
                                return LogicResult.Unprovided;
                            myPos = LokiPoe.MyPosition;
                        }
                        catch (InvalidDataException)
                        {
                            return LogicResult.Unprovided;
                        }
                    }
                }
            }

            _profKiteMs = profSw.ElapsedMilliseconds;
            // 4. Move closer or into Line of Sight if primary target is too far or occluded
            // Off-navmesh pit/edge bosses (e.g. Zalmarath, Tor Gul) sit outside the walkable platform so CanObjectSee
            // hits the pit lip even though ranged spells/projectiles hit them freely over the edge.
            Monster uniqueBossTarget = hostiles.FirstOrDefault(m => m.Rarity == Rarity.Unique);
            if (uniqueBossTarget != null &&
                primaryTarget.Rarity < Rarity.Unique &&
                GetPriorityTargetBonus(primaryTarget.Name, primaryTarget.Metadata) < 60.0)
            {
                string uMeta = uniqueBossTarget.Metadata ?? string.Empty;
                float uSwitchRange = (uMeta.Contains("Breach", StringComparison.OrdinalIgnoreCase) ||
                                      uMeta.Contains("Brequel", StringComparison.OrdinalIgnoreCase) ||
                                      uMeta.Contains("Hive", StringComparison.OrdinalIgnoreCase))
                    ? 95f
                    : 65f;
                if (uniqueBossTarget.Distance <= uSwitchRange)
                    primaryTarget = uniqueBossTarget;
            }

            bool isExplicitNonCasterStyle = activeGenericPlan != null &&
                (activeGenericPlan.CombatStyle == CombatStyle.Melee ||
                 activeGenericPlan.CombatStyle == CombatStyle.Bow ||
                 activeGenericPlan.CombatStyle == CombatStyle.Crossbow ||
                 activeGenericPlan.CombatStyle == CombatStyle.Quarterstaff);
            bool isRangedMartialBuild = activeGenericPlan != null &&
                (activeGenericPlan.CombatStyle == CombatStyle.Bow ||
                 activeGenericPlan.CombatStyle == CombatStyle.Crossbow);
            bool useRangedLosMap = !isMeleeMartialBuild;

            bool isTitanBoss = false;
            bool isTorGulBoss = false;
            bool isOffNavmeshBoss = false;
            Vector2i primaryAimPos = ResolveBossAimPosition(myPos, primaryTarget, out bool hasMultiPartProxy);
            float primaryAimDist = hasMultiPartProxy ? myPos.Distance(primaryAimPos) : primaryTarget.Distance;
            bool isTheBeastTarget = primaryTarget.Rarity == Rarity.Unique &&
                ((primaryTarget.Name ?? string.Empty).Equals("The Beast", StringComparison.OrdinalIgnoreCase) ||
                 (primaryTarget.Metadata ?? string.Empty).Contains("TheBeast", StringComparison.OrdinalIgnoreCase));
            float effectiveCastRange = settings.MaxCastRange;
            bool hasLos = false;
            try
            {
                isTitanBoss = primaryTarget.Rarity == Rarity.Unique &&
                    primaryTarget.Metadata != null &&
                    primaryTarget.Metadata.Contains("TitanBoss", StringComparison.OrdinalIgnoreCase);
                isTorGulBoss = primaryTarget.Rarity == Rarity.Unique &&
                    ((primaryTarget.Name != null && primaryTarget.Name.Contains("Tor Gul", StringComparison.OrdinalIgnoreCase)) ||
                     (primaryTarget.Metadata != null && primaryTarget.Metadata.Contains("TorGul", StringComparison.OrdinalIgnoreCase)));
                isOffNavmeshBoss = isTitanBoss || isTorGulBoss || hasMultiPartProxy;
                if (!isOffNavmeshBoss &&
                    primaryTarget.Rarity == Rarity.Unique &&
                    !ExilePather.IsWalkable(primaryTarget.Position) &&
                    !SegmentIntersectsAnyBlockage(myPos, primaryTarget.Position, blockingDoors))
                {
                    Vector2i nearBoss = ExilePather.FastWalkablePositionFor(primaryTarget.Position, 20, true);
                    if (nearBoss != Vector2i.Zero &&
                        ExilePather.PathExistsBetween(myPos, nearBoss) &&
                        SafeCanObjectSee(LokiPoe.Me, primaryTarget, true))
                    {
                        isOffNavmeshBoss = true;
                    }
                }

                bool sigilRangeBoostActive = IsSigilOfPowerActiveNear(myPos, nowMs, out Vector2i activeSigilRangePos);
                float baseCastRange = isMeleeMartialBuild
                    ? (activeGenericPlan.PreferredEngageRange > 0f
                        ? activeGenericPlan.PreferredEngageRange
                        : (activeGenericPlan.CombatStyle == CombatStyle.Quarterstaff ? Math.Max(activeGenericPlan.MeleeGapCloseRange, 18f) : activeGenericPlan.MeleeGapCloseRange))
                    : (isRangedMartialBuild && activeGenericPlan.PreferredEngageRange > 0f
                        ? activeGenericPlan.PreferredEngageRange
                        : (sigilRangeBoostActive
                            ? Math.Max(settings.MaxCastRange, 60f)
                            : (activeGenericPlan != null && activeGenericPlan.PreferredEngageRange > 0f
                                ? Math.Min(settings.MaxCastRange, activeGenericPlan.PreferredEngageRange)
                                : settings.MaxCastRange)));
                effectiveCastRange = isMeleeMartialBuild
                    ? (isOffNavmeshBoss ? Math.Max(baseCastRange, 28f) : baseCastRange)
                    : (isTitanBoss ? 48f : (isOffNavmeshBoss ? Math.Max(baseCastRange, 110f) : (primaryTarget.Rarity == Rarity.Unique ? Math.Max(baseCastRange, 65f) : baseCastRange)));
                hasLos = isOffNavmeshBoss ||
                    (!SegmentIntersectsAnyBlockage(myPos, primaryTarget.Position, blockingDoors) &&
                     SafeCanObjectSee(LokiPoe.Me, primaryTarget, useRangedLosMap));

                if (!hasLos || primaryAimDist > effectiveCastRange)
                {
                    // If primaryTarget is out of range or occluded, prefer another in-range hostile with clear LOS before walking into a pack!
                    Monster losFallback = null;
                    foreach (var m in hostiles)
                    {
                        try
                        {
                            if (m.Id == primaryTarget.Id) continue;
                            float mRange = (!isMeleeMartialBuild && m.Rarity == Rarity.Unique) ? Math.Max(baseCastRange, 65f) : baseCastRange;
                            if (m.Distance <= mRange &&
                                !SegmentIntersectsAnyBlockage(myPos, m.Position, blockingDoors) &&
                                SafeCanObjectSee(LokiPoe.Me, m, useRangedLosMap))
                            {
                                losFallback = m;
                                break;
                            }
                        }
                        catch (InvalidDataException) { }
                    }
                    if (losFallback != null)
                    {
                        primaryTarget = losFallback;
                        primaryAimPos = ResolveBossAimPosition(myPos, primaryTarget, out hasMultiPartProxy);
                        primaryAimDist = hasMultiPartProxy ? myPos.Distance(primaryAimPos) : primaryTarget.Distance;
                        isTheBeastTarget = primaryTarget.Rarity == Rarity.Unique &&
                            ((primaryTarget.Name ?? string.Empty).Equals("The Beast", StringComparison.OrdinalIgnoreCase) ||
                             (primaryTarget.Metadata ?? string.Empty).Contains("TheBeast", StringComparison.OrdinalIgnoreCase));
                        effectiveCastRange = (!isMeleeMartialBuild && losFallback.Rarity == Rarity.Unique) ? Math.Max(baseCastRange, 65f) : baseCastRange;
                        hasLos = true;
                    }
                }
            }
            catch (InvalidDataException)
            {
                return LogicResult.Unprovided;
            }

            if (primaryTarget.Distance > effectiveCastRange || !hasLos)
            {
                // Before walking into range, allow non-caster Buffs/Guards (even when !hasLos) and Mobility gap-closers (when hasLos) to fire
                if (isExplicitNonCasterStyle)
                {
                    var gapCloseResult = await ExecuteGenericBuildRotationAsync(
                        activeGenericPlan,
                        primaryTarget,
                        hostiles,
                        myPos,
                        nowMs,
                        settings,
                        isOffNavmeshBoss,
                        allowMoveCloser: false,
                        hasLineOfSight: hasLos);
                    if (gapCloseResult == LogicResult.Provided)
                        return gapCloseResult;
                }
                // When surrounded (close >= 4) and an enemy is already within effectiveCastRange, cast at closestHostile instead of walking into melee (ranged/caster only)!
                if (!isMeleeMartialBuild &&
                    closeHostileCount >= 4 && closestHostile != null && closestHostile.Distance <= effectiveCastRange &&
                    !SegmentIntersectsAnyBlockage(myPos, closestHostile.Position, blockingDoors) &&
                    SafeCanObjectSee(LokiPoe.Me, closestHostile, useRangedLosMap))
                {
                    primaryTarget = closestHostile;
                    effectiveCastRange = closestHostile.Rarity == Rarity.Unique ? Math.Max(effectiveCastRange, 65f) : effectiveCastRange;
                    hasLos = true;
                }
                else
                {
                    float curTargetDist = primaryTarget.Distance;
                    bool acrossChasm = !hasLos && primaryTarget.Rarity != Rarity.Unique && curTargetDist <= 65f &&
                        ExilePather.PathDistance(myPos, primaryTarget.Position) > Math.Max(140f, curTargetDist * 2.5f);
                    if (acrossChasm)
                    {
                        long chasmBlUntil = nowMs + 90000;
                        _stalledTargetBlacklist[primaryTarget.Id] = chasmBlUntil;
                        foreach (var peer in hostiles)
                        {
                            if (peer != null && peer.IsValid && peer.Rarity != Rarity.Unique &&
                                peer.Position.Distance(primaryTarget.Position) <= 40f)
                            {
                                _stalledTargetBlacklist[peer.Id] = chasmBlUntil;
                            }
                        }
                        Log.WarnFormat("[ForbiddenRitesRoutine] Target '{0}' is across river/chasm (dist={1:F0}, pathDist>={2:F0}); blacklisting cluster for 90s.",
                            primaryTarget.Name, curTargetDist, Math.Max(140f, curTargetDist * 2.5f));
                        _trackedTargetId = -1;
                        _trackedMoveStallStartMs = 0;
                        _trackedMoveBestDist = float.MaxValue;
                        return LogicResult.Unprovided;
                    }
                    if (_trackedMoveStallStartMs == 0 || curTargetDist < _trackedMoveBestDist - 4f)
                    {
                        _trackedMoveBestDist = curTargetDist;
                        _trackedMoveStallStartMs = nowMs;
                    }

                    Vector2i moveGoal = Vector2i.Zero;
                    Vector2i? sigilLosAnchor = IsSigilOfPowerActiveNear(myPos, nowMs, out Vector2i activeSigilLosPos) ? activeSigilLosPos : (Vector2i?)null;
                    if (!isMeleeMartialBuild && curTargetDist <= effectiveCastRange && !hasLos)
                    {
                        if (!TryGetWigglePosition(myPos, primaryTarget.Position, 16, out moveGoal, sigilLosAnchor))
                            moveGoal = ExilePather.FastWalkablePositionFor(primaryTarget.Position, 15, true);
                    }
                    else
                    {
                        moveGoal = isOffNavmeshBoss
                            ? ExilePather.FastWalkablePositionFor(primaryTarget, 25)
                            : ExilePather.FastWalkablePositionFor(primaryTarget.Position, isMeleeMartialBuild ? 12 : 15, true);
                        if (isMeleeMartialBuild && moveGoal == Vector2i.Zero && ExilePather.PathExistsBetween(myPos, primaryTarget.Position))
                            moveGoal = primaryTarget.Position;
                        // If standing inside an active Sigil of Power and stepping to the Sigil edge brings the target into range,
                        // stay inside the Sigil instead of running straight into the pack!
                        if (!isMeleeMartialBuild && sigilLosAnchor.HasValue && moveGoal != Vector2i.Zero)
                        {
                            Vector2i toTarget = primaryTarget.Position - sigilLosAnchor.Value;
                            double len = Math.Sqrt(toTarget.X * toTarget.X + toTarget.Y * toTarget.Y);
                            if (len > 24.0 && len - 22.0 <= effectiveCastRange)
                            {
                                Vector2i sigilEdge = new Vector2i(
                                    sigilLosAnchor.Value.X + (int)Math.Round((toTarget.X / len) * 22.0),
                                    sigilLosAnchor.Value.Y + (int)Math.Round((toTarget.Y / len) * 22.0));
                                Vector2i walkableEdge = ExilePather.FastWalkablePositionFor(sigilEdge, 10, true);
                                if (walkableEdge != Vector2i.Zero &&
                                    walkableEdge.Distance(sigilLosAnchor.Value) <= 25f &&
                                    walkableEdge.Distance(primaryTarget.Position) <= effectiveCastRange &&
                                    ExilePather.PathExistsBetween(myPos, walkableEdge))
                                {
                                    moveGoal = walkableEdge;
                                }
                            }
                        }
                    }

                    bool canAttemptMove = moveGoal != Vector2i.Zero &&
                                          moveGoal.Distance(myPos) >= 6f &&
                                          !(sioraLightSafeActive && moveGoal.Distance(sioraMegalithSpot) > 16f) &&
                                          PlayerMoverManager.Current != null;
                    bool moveSucceeded = canAttemptMove && PlayerMoverManager.Current.MoveTowards(moveGoal);
                    bool moveTimedOut = _trackedMoveStallStartMs > 0 && (nowMs - _trackedMoveStallStartMs) >= 4000;

                    if (moveSucceeded && !moveTimedOut)
                    {
                        await Coroutine.Sleep(40);
                        return LogicResult.Provided;
                    }

                    if (!LokiPoe.StateManager.IsEscapeStateActive)
                    {
                        if ((canAttemptMove && !moveSucceeded) || (moveTimedOut && primaryTarget.Rarity != Rarity.Unique))
                        {
                            long blUntil = nowMs + 45000;
                            _stalledTargetBlacklist[primaryTarget.Id] = blUntil;
                            foreach (var peer in hostiles)
                            {
                                if (peer != null && peer.IsValid && peer.Rarity != Rarity.Unique &&
                                    peer.Position.Distance(primaryTarget.Position) <= 40f)
                                {
                                    _stalledTargetBlacklist[peer.Id] = blUntil;
                                }
                            }
                            Log.WarnFormat("[ForbiddenRitesRoutine] Blacklisting move-stalled cluster near '{0}' (rarity={1}, dist={2:F1}, moveOk={3}, timedOut={4}) for 45s.",
                                primaryTarget.Name, primaryTarget.Rarity, curTargetDist, moveSucceeded, moveTimedOut);
                            _trackedTargetId = -1;
                            _trackedMoveStallStartMs = 0;
                            _trackedMoveBestDist = float.MaxValue;
                        }
                        else if (moveTimedOut)
                        {
                            _trackedMoveStallStartMs = 0;
                            _trackedMoveBestDist = float.MaxValue;
                        }
                    }
                    else
                    {
                        _trackedMoveStallStartMs = 0;
                        _trackedMoveBestDist = float.MaxValue;
                    }

                    if (!hasLos || curTargetDist > effectiveCastRange)
                        return LogicResult.Unprovided;
                }
            }

            _trackedMoveStallStartMs = 0;
            _trackedMoveBestDist = float.MaxValue;

            // 5. Discover currently bound skills on SkillBarHud (Slots 1..13)
            int slotContagion = FindUsableSkillSlot("Contagion");
            int slotEssenceDrain = FindUsableSkillSlot("Essence Drain", "EssenceDrain");
            int slotSoulExtraction = FindUsableSkillSlot(decayConfig.SoulExtractionAliases.ToArray());
            int slotSoulrend = FindUsableSkillSlot("Soulrend", "SoulRend");
            int slotProfaneRitual = FindUsableSkillSlot("Profane Ritual", "ProfaneRitual");
            int slotBoneBlast = FindUsableSkillSlot("Bone Blast", "BoneBlast");
            int slotDarkEffigy = FindUsableSkillSlot("Dark Effigy", "DarkEffigy", "GenericDeployTotem");
            int slotDespair = FindUsableSkillSlot("Despair", "Enfeeble");
            int slotTemporalChains = FindUsableSkillSlot("Temporal Chains", "TemporalChains");
            int curseLimit = GetPlayerCurseLimit();
            if (slotDespair == -1 && curseLimit >= 1)
                slotDespair = slotTemporalChains;
            int slotUnearth = FindUsableSkillSlot("Unearth", "BoneCone");
            int slotSigil = FindUsableSkillSlot("Sigil of Power", "SigilOfPower", "CircleOfPower");
            int slotBoneOffering = FindUsableSkillSlot("Bone Offering", "Pain Offering", "Spirit Offering", "BoneOffering", "PainOffering", "SpiritOffering");
            // Persistent Spirit minions (Skeletal Warriors / Arsonists / Snipers, Raise Zombie) are activated once in the
            // gem panel and revive on their own — never recast them from the skill bar (recasting re-summons/resets them).
            int slotMinion = FindUsableSkillSlot("Summon Skeleton", "SummonSkeleton");
            int slotEntangle = FindUsableSkillSlot("Entangle");
            int slotBonestorm = FindUsableSkillSlot("Bonestorm", "BoneSpear");
            int slotChaosBolt = FindUsableSkillSlot("Chaos Bolt", "ChaosBolt", "GenericProjectileSpell");
            int slotPowerSiphon = FindUsableSkillSlot("Power Siphon", "PowerSiphon");
            int slotFrostBomb = FindUsableSkillSlot("Frost Bomb", "FrostBomb");
            int slotSpark = FindUsableSkillSlot("Spark");

            // 5a. Defensive Convalescence runs primarily in FlaskAndDefenseTask with shared Stopwatch + active-aura guard
            _profGapMs = profSw.ElapsedMilliseconds;
            // (and backup check in 3d) so routine ticks never double-burn Second Wind charges.
            int slotFallback = FindUsableSkillSlot("Chaos Bolt", "GenericProjectileSpell", "Bonestorm", "Hexblast", "Fireball", "Spark", "Ember Fusillade", "Power Siphon", "Attack", "Default Attack", "Punch", "Melee");
            if (slotFallback == -1)
                slotFallback = FindAnyOffensiveSlot();

            // 5a-generic. Generalized Non-Caster / Martial / Bow / Crossbow / Quarterstaff Rotation
            // Zero regression to existing Witch/Sorceress Caster/ED/Contagion/Minion/Spark rotations when caster skills are present.
            bool hasWitchOrSorceressCasterSkills =
                slotContagion != -1 || slotEssenceDrain != -1 || slotDarkEffigy != -1 ||
                slotSoulExtraction != -1 || slotSoulrend != -1 || slotProfaneRitual != -1 || slotBoneBlast != -1 ||
                slotUnearth != -1 || slotSpark != -1 || slotFrostBomb != -1 || slotChaosBolt != -1;
            if (isExplicitNonCasterStyle || (!hasWitchOrSorceressCasterSkills && (activeGenericPlan != null || slotFallback != -1)))
            {
                var genericExecResult = await ExecuteGenericBuildRotationAsync(
                    activeGenericPlan,
                    primaryTarget,
                    hostiles,
                    myPos,
                    nowMs,
                    settings,
                    isOffNavmeshBoss,
                    allowMoveCloser: true,
                    hasLineOfSight: hasLos);
                if (genericExecResult == LogicResult.Provided || isExplicitNonCasterStyle)
                    return genericExecResult;
            }

            bool hasRareOrBoss = hostiles.Any(m => m.Rarity >= Rarity.Rare);
            bool isDensePack = hostiles.Count >= 3;

            // 5b. Spawn-DR Bait Check (Knowledgebase 09 Pillar 2):
            // Newly targetable Unique Bosses have a ~2-4s Spawn Damage Reduction window that decays once they walk out of their spawn origin.
            // Wait up to 1,800ms (or until the boss walks >= 14f or drops below 96% HP) before anchoring stationary Sigil of Power or Dark Effigy!
            bool isBossInSpawnDrWindow = false;
            string ptMetaForDr = primaryTarget.Metadata ?? string.Empty;
            bool isBreachUnique = primaryTarget.Rarity == Rarity.Unique &&
                                  (ptMetaForDr.Contains("Breach", StringComparison.OrdinalIgnoreCase) ||
                                   ptMetaForDr.Contains("Brequel", StringComparison.OrdinalIgnoreCase) ||
                                   ptMetaForDr.Contains("Hive", StringComparison.OrdinalIgnoreCase));
            if (primaryTarget.Rarity == Rarity.Unique &&
                !isBreachUnique &&
                _bossFirstSeenAtMs.TryGetValue(primaryTarget.Id, out long bossSeenMs) &&
                nowMs - bossSeenMs < 1800 &&
                primaryTarget.HealthPercent >= 96f &&
                _bossSpawnPos.TryGetValue(primaryTarget.Id, out Vector2i spawnOrigin) &&
                primaryTarget.Position.Distance(spawnOrigin) < 14f)
            {
                isBossInSpawnDrWindow = true;
            }

            // 6. Cast Sigil of Power (Weapon Set 2 Chiming Staff on Q/slot 4) on Unique bosses or Rare monsters when HP is healthy (>= 70%)
            // so we don't burn a Weapon Set 2 swap on Normal trash packs or while taking heavy burst damage.
            bool outsidePreviousSigil = _lastSigilPos == Vector2i.Zero ||
                                        (_lastSigilAreaHash != 0 && LokiPoe.LocalData.AreaHash != _lastSigilAreaHash) ||
                                        myPos.Distance(_lastSigilPos) > 46f;
            long sigilCooldownMs = outsidePreviousSigil ? 15000 : 28000;
            bool hasSigilBuff = HasPlayerAura("sigil_of_power", "circle_of_power", "Sigil of Power");
            int nearbyRareOrBossCount = hostiles.Count(m => m != null && m.IsValid && !m.IsDead && m.Rarity >= Rarity.Rare && m.Distance <= 85f);
            bool anyMeleeDangerForSigil = !HasProximalIntangibility(primaryTarget) &&
                                          hostiles.Any(m => m != null && m.IsValid && !m.IsDead && m.Distance <= 24f);
            bool lowEsForSigil = LokiPoe.Me.EnergyShieldMax >= 300 && LokiPoe.Me.EnergyShieldPercent < 30f;
            bool shouldCastSigil = LokiPoe.Me.HealthPercent >= 70f &&
                                   !anyMeleeDangerForSigil &&
                                   !lowEsForSigil &&
                                   (primaryTarget.Rarity >= Rarity.Rare || nearbyRareOrBossCount >= 1);
            if (slotSigil != -1 &&
                shouldCastSigil &&
                !isBossInSpawnDrWindow &&
                !hasSigilBuff &&
                nowMs - _lastSigilMs >= sigilCooldownMs)
            {
                if (await CastSkillAt(slotSigil, myPos, true))
                {
                    RecordOffensiveCast();
                    _lastSigilMs = nowMs;
                    _lastSigilPos = myPos;
                    _lastSigilAreaHash = LokiPoe.LocalData.AreaHash;
                    Log.InfoFormat("[ForbiddenRitesRoutine] Cast Sigil of Power (slot={0}) near '{1}' ({2}).",
                        slotSigil, primaryTarget.Name, primaryTarget.Rarity);
                    await TryEnsureWeaponSet1Async();
                    return LogicResult.Provided;
                }
            }

            // 7. Proximal Tangibility / Proximity Shield awareness: clamp range within 10f-14f and lateral-circle
            if (HasProximalIntangibility(primaryTarget) &&
                (primaryTarget.Distance > decayConfig.ProximalIntangibilityMaxDist ||
                 primaryTarget.Distance < decayConfig.ProximalIntangibilityMinDist))
            {
                Vector2i proxMoveSpot = primaryTarget.Position;
                if (TryGetProximalIntangibilityMoveSpot(
                        myPos,
                        primaryTarget.Position,
                        decayConfig.ProximalIntangibilityMinDist,
                        decayConfig.ProximalIntangibilityMaxDist,
                        out Vector2i clampedSpot))
                {
                    proxMoveSpot = clampedSpot;
                }
                if (PlayerMoverManager.Current != null && PlayerMoverManager.Current.MoveTowards(proxMoveSpot))
                {
                    await Coroutine.Sleep(40);
                    return LogicResult.Provided;
                }
            }

            _profSkillMs = profSw.ElapsedMilliseconds;
            // 7b. Single-Target Opener: Dark Effigy FIRST (DeadRabbit 1.0 Soul Extraction / Soulrend rotation:
            // Dark Effigy -> Essence Drain -> Contagion -> Despair -> Soul Extraction / Soulrend)
            bool denseClosePack = closeHostileCount >= 4 && closestHostile != null && closestHostile.Distance <= 12f;
            int activeEffigyCount = slotDarkEffigy != -1 ? CountActiveFriendlyEffigies() : 0;
            int totemCap = slotDarkEffigy != -1 ? GetDarkEffigyTotemCap(slotDarkEffigy) : 0;
            if (slotDarkEffigy != -1 && (slotSoulExtraction != -1 || slotSoulrend != -1) && primaryTarget.Rarity >= Rarity.Rare)
            {
                int singleTargetDesiredEffigies = totemCap >= 2 ? Math.Min(totemCap, 2) : 1;
                long singleTargetEffigyCooldown = activeEffigyCount > 0 ? 4500 : 6000;
                if (ShouldOpenSingleTargetWithDarkEffigy(
                        settings.AutoDeployDarkEffigy,
                        slotDarkEffigy,
                        slotSoulExtraction,
                        slotSoulrend,
                        primaryTarget.Rarity,
                        activeEffigyCount,
                        singleTargetDesiredEffigies,
                        isBossInSpawnDrWindow,
                        denseClosePack,
                        nowMs - _lastDarkEffigyMs,
                        singleTargetEffigyCooldown))
                {
                    Vector2i openerTotemPos = GetMidpoint(myPos, primaryAimPos);
                    if (await CastSkillAt(slotDarkEffigy, openerTotemPos, true))
                    {
                        RecordOffensiveCast();
                        _lastDarkEffigyMs = nowMs;
                        Log.InfoFormat("[ForbiddenRitesRoutine] Single-Target opener: deployed Dark Effigy totem ({0}/{1}) near '{2}' ({3}).",
                            activeEffigyCount + 1, singleTargetDesiredEffigies, primaryTarget.Name, primaryTarget.Rarity);
                        return LogicResult.Provided;
                    }
                }
            }

            // 8. Essence Drain + Contagion DoT Combo
            // On solo/Rare/Unique single-target fights (or when Soul Extraction/Soulrend is slotted), apply Essence Drain (8a) before Contagion;
            // on multi-mob non-boss packs, apply Pack-Center Contagion (8c) -> Combo Essence Drain (8b) first!
            bool preferEdFirst = hostiles.Count == 1 ||
                                 isUniqueBossNearby ||
                                 (primaryTarget.Rarity >= Rarity.Rare && (hostiles.Count <= 2 || slotSoulExtraction != -1 || slotSoulrend != -1));
            bool bossHasEdAura = HasMonsterAura(primaryTarget, "essence_drain", "Essence Drain");
            if (preferEdFirst && slotEssenceDrain != -1 && primaryTarget.Rarity >= Rarity.Rare && primaryAimDist <= effectiveCastRange &&
                !bossHasEdAura &&
                (!_essDrainAppliedAtMs.TryGetValue(primaryTarget.Id, out long bossEdMs) || nowMs - bossEdMs >= 3400))
            {
                bool edCastOk = (isOffNavmeshBoss && !hasMultiPartProxy)
                    ? await CastSkillOn(slotEssenceDrain, primaryTarget, true)
                    : await CastSkillAt(slotEssenceDrain, primaryAimPos, true);
                if (edCastOk)
                {
                    RecordOffensiveCast();
                    _essDrainAppliedAtMs[primaryTarget.Id] = nowMs;
                    if (_lastContagionTargetId == primaryTarget.Id)
                        _lastContagionTargetId = -1;
                    Log.InfoFormat("[ForbiddenRitesRoutine] Boss/Rare Essence Drain DoT refresh -> '{0}'.", primaryTarget.Name);
                    return LogicResult.Provided;
                }
            }

            // 8b. If we just cast Contagion on a valid monster, prioritize hitting that exact monster with Essence Drain so its death spreads both DoTs!
            Monster comboTarget = null;
            if (_lastContagionTargetId != -1)
            {
                comboTarget = hostiles.FirstOrDefault(m => m.Id == _lastContagionTargetId && m.Distance <= effectiveCastRange);
            }

            if (comboTarget != null && slotEssenceDrain != -1 &&
                !HasMonsterAura(comboTarget, "essence_drain", "Essence Drain") &&
                (!_essDrainAppliedAtMs.TryGetValue(comboTarget.Id, out long edMs) || nowMs - edMs >= 2200))
            {
                bool comboEdOk = (isOffNavmeshBoss && !hasMultiPartProxy && comboTarget.Id == primaryTarget.Id)
                    ? await CastSkillOn(slotEssenceDrain, comboTarget, true)
                    : await CastSkillAt(slotEssenceDrain, comboTarget.Id == primaryTarget.Id ? primaryAimPos : comboTarget.Position, true);
                if (comboEdOk)
                {
                    RecordOffensiveCast();
                    _essDrainAppliedAtMs[comboTarget.Id] = nowMs;
                    _lastContagionTargetId = -1;
                    Log.InfoFormat("[ForbiddenRitesRoutine] Combo Essence Drain -> '{0}'.", comboTarget.Name);
                    return LogicResult.Provided;
                }
            }

            // 8c. Otherwise, apply Contagion to the best pack-center monster (most uninfected neighbors within 18f, preferring Normal/low-HP or Unique Boss)
            // Throttle Contagion add-recasts on Rare/Boss fights to >= 6000ms when packAlreadyContagioned, and >= 2800ms on dense trash packs with >= 60% Mana.
            bool packAlreadyContagioned = hostiles.Any(m => m.Distance <= 42f && HasMonsterAura(m, "contagion", "Contagion"));
            bool bossHasContagionAura = HasMonsterAura(primaryTarget, "contagion", "Contagion");
            bool skipSoloBossContagion = ShouldSkipSoloBossContagion(
                hostiles.Count,
                primaryTarget.Rarity,
                bossHasEdAura,
                bossHasContagionAura,
                LokiPoe.Me.ManaPercent);
            bool skipDotAndDashContagion = ShouldSkipContagionForDotAndDash(
                settings.EnableDotAndDashMapClear,
                hasRareOrBoss,
                hostiles.Count);
            long contagionRecastCooldown = hasRareOrBoss ? 6000 : 4500;
            // Prevent back-to-back double Contagion casts (wait >=1500ms for Combo ED to follow up).
            bool allowContagionCast = !skipSoloBossContagion &&
                                      !skipDotAndDashContagion &&
                                      (nowMs - _lastAnyContagionMs >= 1500) &&
                                      (!packAlreadyContagioned ||
                                       (nowMs - _lastAnyContagionMs >= contagionRecastCooldown &&
                                        (hasRareOrBoss || LokiPoe.Me.ManaPercent >= 60f)));
            if (slotContagion != -1 && allowContagionCast)
            {
                Monster contagionCandidate = hostiles
                    .Where(m => m.Distance <= (isOffNavmeshBoss && m.Id == primaryTarget.Id ? effectiveCastRange : (m.Rarity == Rarity.Unique ? effectiveCastRange : settings.MaxCastRange)) &&
                                !HasMonsterAura(m, "contagion", "Contagion") &&
                                (!_contagionAppliedAtMs.TryGetValue(m.Id, out long cMs) || nowMs - cMs >= 4500))
                    .OrderByDescending(m =>
                    {
                        int neighbors = hostiles.Count(o => o.Id != m.Id && o.Position.Distance(m.Position) <= 18f && !HasMonsterAura(o, "contagion", "Contagion"));
                        double bossBonus = (uniqueBossTarget != null && m.Id == uniqueBossTarget.Id) ? 20.0 : 0.0;
                        return bossBonus + (neighbors * 10.0) + (m.Rarity == Rarity.Normal ? 5.0 : 0.0) - (m.HealthPercent * 0.1);
                    })
                    .FirstOrDefault();

                if (contagionCandidate != null)
                {
                    bool contOk = (isOffNavmeshBoss && !hasMultiPartProxy && contagionCandidate.Id == primaryTarget.Id)
                        ? await CastSkillOn(slotContagion, contagionCandidate, true)
                        : await CastSkillAt(slotContagion, contagionCandidate.Id == primaryTarget.Id ? primaryAimPos : contagionCandidate.Position, true);
                    if (contOk)
                    {
                        RecordOffensiveCast();
                        _contagionAppliedAtMs[contagionCandidate.Id] = nowMs;
                        _lastAnyContagionMs = nowMs;
                        _lastContagionTargetId = contagionCandidate.Id;
                        Log.InfoFormat("[ForbiddenRitesRoutine] Applied Contagion -> '{0}'.", contagionCandidate.Name);
                        return LogicResult.Provided;
                    }
                }
            }

            // 8d. Rare/Boss Essence Drain refresh when !preferEdFirst
            if (!preferEdFirst && slotEssenceDrain != -1 && primaryTarget.Rarity >= Rarity.Rare && primaryAimDist <= effectiveCastRange &&
                !bossHasEdAura &&
                (!_essDrainAppliedAtMs.TryGetValue(primaryTarget.Id, out long packRareEdMs) || nowMs - packRareEdMs >= 2200))
            {
                if (await CastSkillAt(slotEssenceDrain, primaryAimPos, true))
                {
                    RecordOffensiveCast();
                    _essDrainAppliedAtMs[primaryTarget.Id] = nowMs;
                    Log.InfoFormat("[ForbiddenRitesRoutine] Rare Essence Drain DoT refresh -> '{0}'.", primaryTarget.Name);
                    return LogicResult.Provided;
                }
            }

            // 8e. Ensure primaryTarget gets initial Essence Drain if not yet dotted (unless already in 0-mana Cull range or Dot-and-Dash pack already has both DoTs)
            bool packHasEdDot = hostiles.Any(m =>
                m.Distance <= 42f &&
                (HasMonsterAura(m, "essence_drain", "Essence Drain") ||
                 (_essDrainAppliedAtMs.TryGetValue(m.Id, out long packEdAt) && nowMs - packEdAt < 3500)));
            bool suppressDotAndDashEd = ShouldSuppressExtraEdForDotAndDash(
                settings.EnableDotAndDashMapClear,
                hasRareOrBoss,
                hostiles.Count,
                packAlreadyContagioned,
                packHasEdDot);
            bool inFreeCullRange = slotPowerSiphon != -1 && IsInCullRange(primaryTarget) &&
                                   (primaryTarget.Rarity >= Rarity.Magic || hostiles.Count == 1);
            long normEdCooldownMs = primaryTarget.Rarity >= Rarity.Rare ? 2200 : 3500;
            if (slotEssenceDrain != -1 &&
                !inFreeCullRange &&
                !suppressDotAndDashEd &&
                primaryAimDist <= effectiveCastRange &&
                !bossHasEdAura &&
                (!_essDrainAppliedAtMs.TryGetValue(primaryTarget.Id, out long normEdMs) || nowMs - normEdMs >= normEdCooldownMs))
            {
                bool normEdOk = (isOffNavmeshBoss && !hasMultiPartProxy)
                    ? await CastSkillOn(slotEssenceDrain, primaryTarget, true)
                    : await CastSkillAt(slotEssenceDrain, primaryAimPos, true);
                if (normEdOk)
                {
                    RecordOffensiveCast();
                    _essDrainAppliedAtMs[primaryTarget.Id] = nowMs;
                    Log.InfoFormat("[ForbiddenRitesRoutine] Applied Essence Drain -> '{0}' ({1}).", primaryTarget.Name, primaryTarget.Rarity);
                    return LogicResult.Provided;
                }
            }

            // 8e2. Profane Ritual (Corpse Priority): cast on nearby pack corpses BEFORE Unearth consumes them
            // In Dot-and-Dash mode, skip Profane Ritual on pure Normal/Magic trash (keep for Rare/Unique/corpse setups).
            if (slotProfaneRitual != -1 &&
                !ShouldSkipProfaneRitualForDotAndDash(settings.EnableDotAndDashMapClear, hasRareOrBoss) &&
                hostiles.Count >= 1 &&
                LokiPoe.Me.ManaPercent >= 30f &&
                !IsDeliriumFogSprintActive &&
                nowMs - _lastProfaneRitualMs >= 5000)
            {
                if (TryGetBestUnearthCorpseCluster(primaryTarget.Position, 32f, out Vector2i ritualCorpsePos, out int ritualCorpseCount) &&
                    ShouldCastProfaneRitualOnCorpse(
                        slotProfaneRitual,
                        hostiles.Count,
                        ritualCorpseCount,
                        LokiPoe.Me.ManaPercent,
                        IsDeliriumFogSprintActive,
                        nowMs - _lastProfaneRitualMs,
                        5000))
                {
                    if (await CastSkillAt(slotProfaneRitual, ritualCorpsePos, true))
                    {
                        RecordOffensiveCast();
                        _lastProfaneRitualMs = nowMs;
                        Log.InfoFormat("[ForbiddenRitesRoutine] Cast Profane Ritual (pack corpse priority) near '{0}' -> {1} (corpses={2}).",
                            primaryTarget.Name, ritualCorpsePos, ritualCorpseCount);
                        return LogicResult.Provided;
                    }
                }
            }

            // 8f. Raise Bone Construct army mid-pack via Unearth as soon as corpses are on the ground (before Despair/Entangle/filler)
            if (settings.AutoSummonUnearth && slotUnearth != -1 &&
                !isUniqueBossNearby && primaryTarget.Rarity != Rarity.Unique &&
                closeHostileCount < 5 &&
                LokiPoe.Me.ManaPercent >= 35f &&
                !IsDeliriumFogSprintActive &&
                nowMs - _lastUnearthMs >= 1500)
            {
                int boneMinions = CountFriendlyBoneMinions();
                if (boneMinions < 6)
                {
                    bool hasCluster = TryGetBestUnearthCorpseCluster(myPos, 42f, out Vector2i corpseClusterPos, out int corpseClusterCount);
                    if (hasCluster && corpseClusterCount >= 3)
                    {
                        if (await CastSkillAt(slotUnearth, corpseClusterPos, true))
                        {
                            RecordOffensiveCast();
                            _lastUnearthMs = nowMs;
                            Log.InfoFormat("[ForbiddenRitesRoutine] Cast Unearth -> corpse cluster (corpses={0}, boneMinions={1}).",
                                corpseClusterCount, boneMinions);
                            return LogicResult.Provided;
                        }
                    }
                }
            }

            bool isChaosResistant = HasMonsterAffix(primaryTarget, "chaos_resist", "Chaos Resistant", "Resist Chaos", "of Exile");
            bool isRegenOrEs = HasMonsterAffix(primaryTarget, "Regenerates Life", "Sanguine", "Shimmering", "Extra Energy Shield");
            bool isHasted = HasMonsterAffix(primaryTarget, "Hasted", "Swift", "of Fervor");

            // 9. Apply Despair / Enfeeble Curse AFTER initial DoTs: skip pure Normal packs; require Rare+ or (pack >= 5 with Magic+ & >= 65% Mana) or ChaosRes/Regen Magic
            int packNearTarget = 0;
            bool packHasMagicOrHigher = false;
            try
            {
                Vector2i ptPos = primaryTarget.Position;
                foreach (var m in hostiles)
                {
                    try
                    {
                        if (m != null && m.IsValid)
                        {
                            if (m.Rarity >= Rarity.Magic)
                                packHasMagicOrHigher = true;
                            if (m.Position.Distance(ptPos) <= 28f)
                                packNearTarget++;
                        }
                    }
                    catch (InvalidDataException) { }
                }
            }
            catch (InvalidDataException) { }
            long msSinceLastPackCurse = nowMs - _lastPackCurseMs;
            bool isLargePackCurse = (curseLimit >= 2
                ? (packNearTarget >= 3 && LokiPoe.Me.ManaPercent >= 40f && msSinceLastPackCurse >= 3500)
                : (packNearTarget >= 5 && packHasMagicOrHigher && LokiPoe.Me.ManaPercent >= 65f && msSinceLastPackCurse >= 4000)) &&
                !IsDeliriumFogSprintActive;
            bool shouldCurseTarget = ShouldCastDespairOnPack(
                curseLimit,
                primaryTarget.Rarity,
                packNearTarget,
                packHasMagicOrHigher,
                LokiPoe.Me.ManaPercent,
                IsDeliriumFogSprintActive,
                msSinceLastPackCurse,
                isChaosResistant,
                isRegenOrEs);
            // When CurseLimit > 1 (e.g., Whispers of Doom), Blasphemy Temporal Chains must NEVER block Despair even though Temporal Chains is not on SkillBarHud.
            bool alreadyPrimaryCursed = (curseLimit > 1)
                ? HasMonsterAura(primaryTarget, "despair", "curse_chaos_weakness", "Despair", "enfeeble", "Enfeeble")
                : HasMonsterAura(primaryTarget, "despair", "curse_chaos_weakness", "enfeeble", "temporal_chains", "curse_temporal_chains", "Despair", "Enfeeble", "Temporal Chains", "TemporalChains");
            if (curseLimit >= 1 && settings.AutoCurseRaresAndBosses && slotDespair != -1 && shouldCurseTarget && !alreadyPrimaryCursed &&
                (primaryTarget.Rarity >= Rarity.Rare || packHasMagicOrHigher || packNearTarget >= 5 || isChaosResistant || isRegenOrEs) &&
                !(isHybridOrCi && esPct <= 10f && closestHostile != null && closestHostile.Distance <= 18f))
            {
                if (!_cursedAtMs.TryGetValue(primaryTarget.Id, out long cursedMs) || nowMs - cursedMs >= 7500)
                {
                    if (await CastSkillAt(slotDespair, primaryAimPos, true))
                    {
                        RecordOffensiveCast();
                        _cursedAtMs[primaryTarget.Id] = nowMs;
                        if (isLargePackCurse)
                            _lastPackCurseMs = nowMs;
                        Log.InfoFormat("[ForbiddenRitesRoutine] Cursed '{0}' ({1}, ChaosRes={2}, RegenES={3}, Pack={4}).",
                            primaryTarget.Name, primaryTarget.Rarity, isChaosResistant, isRegenOrEs, packNearTarget);
                        return LogicResult.Provided;
                    }
                }
            }

            // 9b. Secondary Curse (Temporal Chains) on Rare/Unique bosses if bound separately from Despair and CurseLimit > 1 (e.g., Whispers of Doom)
            if (curseLimit > 1 &&
                settings.AutoCurseRaresAndBosses &&
                slotTemporalChains != -1 &&
                slotTemporalChains != slotDespair &&
                primaryTarget.Rarity >= Rarity.Rare &&
                primaryAimDist <= effectiveCastRange &&
                !HasMonsterAura(primaryTarget, "temporal_chains", "curse_temporal_chains", "Temporal Chains", "TemporalChains"))
            {
                if (!_tempChainsCursedAtMs.TryGetValue(primaryTarget.Id, out long tcMs) || nowMs - tcMs >= 7500)
                {
                    if (await CastSkillAt(slotTemporalChains, primaryAimPos, true))
                    {
                        RecordOffensiveCast();
                        _tempChainsCursedAtMs[primaryTarget.Id] = nowMs;
                        Log.InfoFormat("[ForbiddenRitesRoutine] Cast Temporal Chains -> '{0}' ({1}).", primaryTarget.Name, primaryTarget.Rarity);
                        return LogicResult.Provided;
                    }
                }
            }

            // 10. Deploy Dark Effigy Totem AFTER >= 1 DoT is active: Rare/Unique/Ritual, any Magic mob, or Normal pack (>= 2) at Mana >= 35%!
            bool isRitualActive = settings.SustainTotemsInRituals && LokiPoe.InstanceInfo.Ritual.IsRitualActive;
            bool isBossBeelineActive = IsBossBeelineOrSprintActive(hostiles, primaryTarget);
            bool hasEngageableRareOrBoss = primaryTarget.Rarity >= Rarity.Rare ||
                hostiles.Any(m => m != null && (m.Rarity == Rarity.Rare || (m.Rarity == Rarity.Unique && m.Distance <= 55f)));
            bool hasMagicTarget = primaryTarget.Rarity == Rarity.Magic ||
                hostiles.Any(m => m != null && m.Rarity == Rarity.Magic);
            bool anyDotActive = (slotEssenceDrain == -1 && slotContagion == -1) ||
                hostiles.Any(m =>
                    HasMonsterAura(m, "essence_drain", "Essence Drain", "contagion", "Contagion") ||
                    (_essDrainAppliedAtMs.TryGetValue(m.Id, out long edAt) && nowMs - edAt < 4000) ||
                    (_contagionAppliedAtMs.TryGetValue(m.Id, out long ctAt) && nowMs - ctAt < 4000));
            int desiredEffigies = (totemCap >= 2 && (hasEngageableRareOrBoss || isRitualActive)) ? Math.Min(totemCap, 2) : 1;
            long effigyCooldown = activeEffigyCount >= desiredEffigies
                ? 9000
                : (activeEffigyCount > 0 ? 3500 : (isRitualActive ? 2500 : 4500));
            bool allowEffigyForPack = ShouldDeployDarkEffigyForPack(
                settings.AutoDeployDarkEffigy,
                hasEngageableRareOrBoss,
                isRitualActive,
                IsDeliriumFogSprintActive,
                isBossBeelineActive,
                decayConfig.BossBeelineSuppressNormalEffigy,
                hostiles.Count,
                LokiPoe.Me.ManaPercent,
                hasMagicTarget);
            if (slotDarkEffigy != -1 && allowEffigyForPack && anyDotActive && !isBossInSpawnDrWindow && !denseClosePack &&
                (hasEngageableRareOrBoss || isRitualActive || LokiPoe.Me.ManaPercent >= 35f) &&
                nowMs - _lastDarkEffigyMs >= effigyCooldown)
            {
                Vector2i totemPos = GetMidpoint(myPos, primaryAimPos);
                if (await CastSkillAt(slotDarkEffigy, totemPos, true))
                {
                    RecordOffensiveCast();
                    _lastDarkEffigyMs = nowMs;
                    Log.InfoFormat("[ForbiddenRitesRoutine] Deployed Dark Effigy totem near '{0}' (RitualSustain={1}).", primaryTarget.Name, isRitualActive);
                    return LogicResult.Provided;
                }
            }

            // 10b. Profane Ritual: inflicts strong Decay DoT & generates Power Charges (prefer usable corpse near target, or Rare/Unique)
            if (slotProfaneRitual != -1 &&
                (hasRareOrBoss || isDensePack) &&
                LokiPoe.Me.ManaPercent >= 30f &&
                nowMs - _lastProfaneRitualMs >= 6500)
            {
                Vector2i ritualPos = Vector2i.Zero;
                if (TryGetBestUnearthCorpseCluster(primaryAimPos, 28f, out Vector2i corpsePos, out _))
                {
                    ritualPos = corpsePos;
                }
                else if (primaryTarget.Rarity >= Rarity.Rare &&
                         !HasMonsterAura(primaryTarget, decayConfig.DecayAuraSubstrings.ToArray()) &&
                         primaryAimDist <= effectiveCastRange)
                {
                    ritualPos = primaryAimPos;
                }

                if (ritualPos != Vector2i.Zero && await CastSkillAt(slotProfaneRitual, ritualPos, true))
                {
                    RecordOffensiveCast();
                    _lastProfaneRitualMs = nowMs;
                    Log.InfoFormat("[ForbiddenRitesRoutine] Cast Profane Ritual near '{0}' -> {1}.", primaryTarget.Name, ritualPos);
                    return LogicResult.Provided;
                }
            }

            // 10c. Soul Extraction (Decay-Consume Burst): Rarity >= Rare, Decay active, ED active, Stopwatch >= 3500ms
            // Never plant stationary for 650ms during The Beast's instant-kill laser, elemental rings, or pounces,
            // or when Soulrend (Rending Staff) is equipped and replaces Soul Extraction with safe ranged pierce.
            if (slotSoulExtraction != -1 && slotSoulrend == -1 && !isTheBeastTarget && primaryAimDist <= effectiveCastRange)
            {
                bool targetHasDecay = HasMonsterAura(primaryTarget, decayConfig.DecayAuraSubstrings.ToArray());
                bool targetHasEd = bossHasEdAura ||
                    (_essDrainAppliedAtMs.TryGetValue(primaryTarget.Id, out long edRecentMs) && nowMs - edRecentMs < 4000);
                long seElapsedMs = _soulExtractionBurstSw.IsRunning ? _soulExtractionBurstSw.ElapsedMilliseconds : 2200L;
                if (ShouldCastSingleTargetSoulExtraction(primaryTarget.Rarity, targetHasDecay, targetHasEd, bossHasContagionAura, seElapsedMs, 2200, primaryAimDist))
                {
                    bool seOk = await ChannelSoulExtractionAsync(slotSoulExtraction, primaryTarget, isOffNavmeshBoss && !hasMultiPartProxy, 650);
                    if (seOk)
                    {
                        RecordOffensiveCast();
                        _soulExtractionBurstSw.Restart();
                        Log.InfoFormat("[ForbiddenRitesRoutine] Channeled Soul Extraction (Decay burst, 650ms) -> '{0}' ({1}).",
                            primaryTarget.Name, primaryTarget.Rarity);
                        return LogicResult.Provided;
                    }
                }
            }

            // 10d. Soulrend (Rending Staff Decay-Consume Finisher):
            // - Rare/Unique: requires active Decay + ramp window (>= 1200ms after ED landed, no 5500ms cutoff).
            // - Normal/Magic packs: strictly requires active Decay aura on the target (from Contagion+Decay / Profane Ritual),
            //   fires on Magic mobs or Normal packs >= 3 (piercing line value), >= 30% Mana, 1800ms cooldown.
            if (slotSoulrend != -1 && primaryAimDist <= effectiveCastRange)
            {
                int decayStacksForSr = CountMonsterAuraStacks(primaryTarget, decayConfig.DecayAuraSubstrings.ToArray());
                bool targetHasDecayForSr = decayStacksForSr > 0;
                bool edTracked = _essDrainAppliedAtMs.TryGetValue(primaryTarget.Id, out long edSrMs);
                long edAgeMs = edTracked ? (nowMs - edSrMs) : -1L;
                bool targetHasEdAndRamped = (bossHasEdAura && (!edTracked || edAgeMs >= 900)) ||
                                            (edTracked && edAgeMs >= 900) ||
                                            decayStacksForSr >= 2;
                bool decayReadyForSoulrend = targetHasDecayForSr && targetHasEdAndRamped;
                long srElapsedMs = _soulrendCastSw.IsRunning ? _soulrendCastSw.ElapsedMilliseconds : 900L;
                if (ShouldCastSoulrend(slotSoulrend, primaryTarget.Rarity, decayReadyForSoulrend, LokiPoe.Me.ManaPercent, srElapsedMs, 900))
                {
                    bool srOk = (isOffNavmeshBoss && !hasMultiPartProxy)
                        ? await CastSkillOn(slotSoulrend, primaryTarget, true)
                        : await CastSkillAt(slotSoulrend, primaryAimPos, true);
                    if (srOk)
                    {
                        RecordOffensiveCast();
                        _soulrendCastSw.Restart();
                        Log.InfoFormat("[ForbiddenRitesRoutine] Cast Soulrend (Decay cash-out, stacks={0}, edAge={1}ms) -> '{2}' ({3}).",
                            decayStacksForSr, edAgeMs, primaryTarget.Name, primaryTarget.Rarity);
                        return LogicResult.Provided;
                    }
                }
                else if (primaryTarget.Rarity < Rarity.Rare)
                {
                    Monster packSrTarget = targetHasDecayForSr
                        ? primaryTarget
                        : hostiles
                            .Where(m => m != null && m.Rarity < Rarity.Rare && m.Distance <= effectiveCastRange &&
                                        HasMonsterAura(m, decayConfig.DecayAuraSubstrings.ToArray()))
                            .OrderByDescending(m => m.Rarity)
                            .ThenBy(m => m.Distance)
                            .FirstOrDefault();
                    if (packSrTarget != null &&
                        ShouldCastSoulrendOnPack(slotSoulrend, packSrTarget.Rarity, true, hostiles.Count, LokiPoe.Me.ManaPercent, srElapsedMs, 1800))
                    {
                        if (await CastSkillAt(slotSoulrend, packSrTarget.Position, true))
                        {
                            RecordOffensiveCast();
                            _soulrendCastSw.Restart();
                            Log.InfoFormat("[ForbiddenRitesRoutine] Cast Soulrend (pack Decay cash-out, hostiles={0}) -> '{1}' ({2}).",
                                hostiles.Count, packSrTarget.Name, packSrTarget.Rarity);
                            return LogicResult.Provided;
                        }
                    }
                }
            }

            // 11. Immediate Culling Finisher (Power Siphon): prioritize Rarity >= Magic or solo target (hostiles.Count == 1)
            if (slotPowerSiphon != -1)
            {
                Monster cullTarget = (IsInCullRange(primaryTarget) && (primaryTarget.Rarity >= Rarity.Magic || hostiles.Count == 1))
                    ? primaryTarget
                    : hostiles.FirstOrDefault(m => m.Rarity >= Rarity.Magic && m.Distance <= effectiveCastRange && IsInCullRange(m));
                if (cullTarget != null && (_lastPowerSiphonCullTargetId != cullTarget.Id || nowMs - _lastPowerSiphonCullMs >= 1600))
                {
                    if (await CastSkillAt(slotPowerSiphon, cullTarget.Position, true))
                    {
                        _lastPowerSiphonCullTargetId = cullTarget.Id;
                        _lastPowerSiphonCullMs = nowMs;
                        RecordOffensiveCast();
                        Log.InfoFormat("[ForbiddenRitesRoutine] Culling Strike execution (slot={0}) -> '{1}' (HP={2:F1}%).",
                            slotPowerSiphon, cullTarget.Name, cullTarget.HealthPercent);
                        return LogicResult.Provided;
                    }
                }
            }

            // 12a. Entangle: root/slow Rare/Unique targets, Hasted elites, or approaching/multi-mob packs (>=2 hostiles or <=42f)
            if (slotEntangle != -1 &&
                (hasRareOrBoss || isHasted || hostiles.Count >= 2 || primaryTarget.Distance <= 42f) &&
                nowMs - _lastEntangleMs >= 2200)
            {
                if (await CastSkillAt(slotEntangle, primaryTarget.Position, true))
                {
                    RecordOffensiveCast();
                    _lastEntangleMs = nowMs;
                    Log.InfoFormat("[ForbiddenRitesRoutine] Cast Entangle -> '{0}' ({1}).", primaryTarget.Name, primaryTarget.Rarity);
                    return LogicResult.Provided;
                }
            }

            // 12b. Summon Minion (Skeletal Warrior) if available for meat shields (only count skeletons within 45f)
            if (slotMinion != -1 && nowMs - _lastSummonMinionMs >= 3000)
            {
                int activeSkeletons = 0;
                try
                {
                    var monsters = LokiPoe.ObjectManager.GetObjectsByType<Monster>();
                    if (monsters != null)
                    {
                        foreach (var m in monsters)
                        {
                            try
                            {
                                if (m != null && m.IsValid && m.Reaction == Reaction.Friendly && m.Distance <= 45f &&
                                    ((m.Name != null && (m.Name.Contains("Skeleton", StringComparison.OrdinalIgnoreCase) ||
                                                         m.Name.Contains("Skeletal", StringComparison.OrdinalIgnoreCase))) ||
                                     (m.Metadata != null && m.Metadata.Contains("SummonedSkeleton", StringComparison.OrdinalIgnoreCase))))
                                {
                                    activeSkeletons++;
                                }
                            }
                            catch (InvalidDataException) { }
                        }
                    }
                }
                catch (InvalidDataException) { }

                if (activeSkeletons < 3)
                {
                    if (await CastSkillAt(slotMinion, primaryTarget.Position, true))
                    {
                        _lastSummonMinionMs = nowMs;
                        Log.InfoFormat("[ForbiddenRitesRoutine] Summoned skeleton vanguard near '{0}' (active={1}/3).",
                            primaryTarget.Name, activeSkeletons);
                        return LogicResult.Provided;
                    }
                }
            }

            // 12c. Boss Wither & Frost Bomb Weaving
            // Chaos Bolt (from Withered Wand) applies Withered stacks; Frost Bomb adds burst on Cold-weak bosses (e.g. Zalmarath).
            if (slotFrostBomb != -1 && primaryTarget.Rarity >= Rarity.Rare && nowMs - _lastFrostBombMs >= 3500 && primaryTarget.Distance <= effectiveCastRange)
            {
                if (await CastSkillAt(slotFrostBomb, primaryTarget.Position, true))
                {
                    RecordOffensiveCast();
                    _lastFrostBombMs = nowMs;
                    Log.InfoFormat("[ForbiddenRitesRoutine] Cast Frost Bomb -> '{0}'.", primaryTarget.Name);
                    return LogicResult.Provided;
                }
            }

            if (slotChaosBolt != -1 && primaryTarget.Rarity >= Rarity.Rare && nowMs - _lastChaosBoltMs >= 1800 && primaryTarget.Distance <= effectiveCastRange)
            {
                if (await CastSkillAt(slotChaosBolt, primaryTarget.Position, true))
                {
                    RecordOffensiveCast();
                    _lastChaosBoltMs = nowMs;
                    Log.InfoFormat("[ForbiddenRitesRoutine] Weaved Chaos Bolt (Wither) -> '{0}'.", primaryTarget.Name);
                    return LogicResult.Provided;
                }
            }

            // 12d. High-DPS Spark Weaving (Early Act 1 / Spark builds)
            if (slotSpark != -1 && nowMs - _lastSparkMs >= 700 && primaryTarget.Distance <= effectiveCastRange)
            {
                if (await CastSkillAt(slotSpark, primaryTarget.Position, true))
                {
                    RecordOffensiveCast();
                    _lastSparkMs = nowMs;
                    Log.InfoFormat("[ForbiddenRitesRoutine] Weaved Spark burst -> '{0}'.", primaryTarget.Name);
                    return LogicResult.Provided;
                }
            }

            // 13. Cast Unearth (BoneCone): 1500ms CD, corpseClusterCount >= 1, boneMinions < 6, skip on Unique bosses!
            if (settings.AutoSummonUnearth && slotUnearth != -1 &&
                !isUniqueBossNearby && primaryTarget.Rarity != Rarity.Unique &&
                !denseClosePack &&
                LokiPoe.Me.ManaPercent >= 35f &&
                !IsDeliriumFogSprintActive &&
                nowMs - _lastUnearthMs >= 1500)
            {
                int boneMinions = CountFriendlyBoneMinions();
                if (boneMinions < 6)
                {
                    bool hasCluster = TryGetBestUnearthCorpseCluster(myPos, 40f, out Vector2i corpseClusterPos, out int corpseClusterCount);
                    bool shouldCastUnearth = (hasCluster && corpseClusterCount >= 3) ||
                        (slotEssenceDrain == -1 && slotContagion == -1 && slotSpark == -1 && slotBoneBlast == -1 && slotFallback == -1);
                    if (shouldCastUnearth)
                    {
                        Vector2i unearthTarget = hasCluster ? corpseClusterPos : primaryTarget.Position;
                        if (await CastSkillAt(slotUnearth, unearthTarget, true))
                        {
                            RecordOffensiveCast();
                            _lastUnearthMs = nowMs;
                            Log.InfoFormat("[ForbiddenRitesRoutine] Cast Unearth -> '{0}' (corpses={1}, boneMinions={2}).",
                                primaryTarget.Name, corpseClusterCount, boneMinions);
                            return LogicResult.Provided;
                        }
                    }
                }
            }

            // 14a. Cast Bone Blast (detonates bone spikes and corpses created by Unearth or fallen enemies)
            bool hasNearbyCorpseForBoneBlast = false;
            if (slotBoneBlast != -1 && nowMs - _lastBoneBlastMs >= 800 && nowMs - _lastUnearthMs > 3000)
            {
                try
                {
                    var monsters = LokiPoe.ObjectManager.GetObjectsByType<Monster>();
                    if (monsters != null)
                    {
                        foreach (var m in monsters)
                        {
                            try
                            {
                                if (m != null && m.IsValid && !m.IsAliveHostile && m.CorpseUsable && m.Distance <= 35f)
                                {
                                    hasNearbyCorpseForBoneBlast = true;
                                    break;
                                }
                            }
                            catch (InvalidDataException) { }
                        }
                    }
                }
                catch (InvalidDataException) { }
            }
            if (slotBoneBlast != -1 && nowMs - _lastBoneBlastMs >= 800 &&
                (nowMs - _lastUnearthMs <= 3000 || hasNearbyCorpseForBoneBlast))
            {
                if (await CastSkillAt(slotBoneBlast, primaryTarget.Position, true))
                {
                    RecordOffensiveCast();
                    _lastBoneBlastMs = nowMs;
                    Log.InfoFormat("[ForbiddenRitesRoutine] Cast Bone Blast detonation -> '{0}'!", primaryTarget.Name);
                    return LogicResult.Provided;
                }
            }

            // 14b. Smart Pain / Spirit / Bone Offering (MinionHelper-PoE2 & souloffering logic: requires friendly skeleton and no active OfferingSpike / infusion buff)
            if (slotBoneOffering != -1 && (hasRareOrBoss || isDensePack) && nowMs - _lastBoneOfferingMs >= 6500 &&
                ShouldCastOffering(out Vector2i offeringTargetPos))
            {
                Vector2i castPos = offeringTargetPos != Vector2i.Zero ? offeringTargetPos : primaryTarget.Position;
                if (await CastSkillAt(slotBoneOffering, castPos, true))
                {
                    RecordOffensiveCast();
                    _lastBoneOfferingMs = nowMs;
                    return LogicResult.Provided;
                }
            }

            // 15. Primary Single-Target / Bonestorm Channeling / 0-Mana Filler:
            // When ED DoT is already active on target (or cast < 2200ms ago), channel Bonestorm on Rares/Bosses (Act 2/3 single-target core)
            // or weave 0-mana Chaos Bolt / Power Siphon instead of burning mana re-casting Essence Drain!
            bool edDotAlreadyActive = bossHasEdAura ||
                (_essDrainAppliedAtMs.TryGetValue(primaryTarget.Id, out long recentEdMs) && nowMs - recentEdMs < 2200);
            if (slotBonestorm != -1 &&
                primaryTarget.Rarity >= Rarity.Rare &&
                (edDotAlreadyActive || slotEssenceDrain == -1) &&
                nowMs - _lastBonestormMs >= 1200 &&
                LokiPoe.Me.ManaPercent >= 15f &&
                primaryTarget.Distance <= effectiveCastRange)
            {
                if (await ChannelBonestormAsync(slotBonestorm, primaryTarget, 750))
                {
                    RecordOffensiveCast();
                    _lastBonestormMs = nowMs;
                    Log.InfoFormat("[ForbiddenRitesRoutine] Channeled Bonestorm -> '{0}' ({1}).", primaryTarget.Name, primaryTarget.Rarity);
                    return LogicResult.Provided;
                }
            }

            int freeFillerSlot = slotChaosBolt != -1 ? slotChaosBolt :
                                 slotPowerSiphon != -1 ? slotPowerSiphon :
                                 slotFallback;

            int fillerSlot;
            if (slotSpark != -1)
                fillerSlot = slotSpark;
            else if (slotBoneBlast != -1)
                fillerSlot = slotBoneBlast;
            else if (edDotAlreadyActive && freeFillerSlot != -1)
                fillerSlot = freeFillerSlot;
            else if (slotEssenceDrain != -1 && (!edDotAlreadyActive || freeFillerSlot == -1))
                fillerSlot = slotEssenceDrain;
            else if (freeFillerSlot != -1)
                fillerSlot = freeFillerSlot;
            else
                fillerSlot = slotUnearth != -1 ? slotUnearth : slotContagion;

            if (fillerSlot != -1)
            {
                bool fillerOk = (isOffNavmeshBoss && !hasMultiPartProxy)
                    ? await CastSkillOn(fillerSlot, primaryTarget, true)
                    : await CastSkillAt(fillerSlot, primaryAimPos, true);
                if (fillerOk)
                {
                    RecordOffensiveCast();
                    if (fillerSlot == slotSpark)
                        _lastSparkMs = nowMs;
                    else if (fillerSlot == slotEssenceDrain)
                        _essDrainAppliedAtMs[primaryTarget.Id] = nowMs;
                    else if (fillerSlot == slotSoulrend)
                        _soulrendCastSw.Restart();
                    else if (fillerSlot == slotChaosBolt)
                        _lastChaosBoltMs = nowMs;
                    else if (fillerSlot == slotBoneBlast)
                        _lastBoneBlastMs = nowMs;
                    else if (fillerSlot == slotUnearth)
                        _lastUnearthMs = nowMs;
                    return LogicResult.Provided;
                }
            }

            return LogicResult.Unprovided;
        }

    }
}
