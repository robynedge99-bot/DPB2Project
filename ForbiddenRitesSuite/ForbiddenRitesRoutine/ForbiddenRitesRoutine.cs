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

    public enum CombatStyle
    {
        Auto = 0,
        Caster = 1,
        Minion = 2,
        Melee = 3,
        Bow = 4,
        Crossbow = 5,
        Quarterstaff = 6
    }

    public sealed class SkillPriorityEntry
    {
        public string SkillName { get; set; } = string.Empty;
        public List<string> Aliases { get; set; } = new List<string>();
        public string Role { get; set; } = "Primary"; // Primary, SingleTarget, AoE, Buff, Guard, Banner, Mobility, Reload, Utility
        public int CooldownMs { get; set; }
        public float MinDistance { get; set; }
        public float MaxDistance { get; set; }
        public bool RareOrUniqueOnly { get; set; }
        public bool DensePackOnly { get; set; }
        public int MinHostiles { get; set; }
        public bool RequiresWeaponSwap { get; set; }
        public bool IsCrossbowAmmo { get; set; }
        public string RequiredBuffAbsent { get; set; } = string.Empty;
        public float MinManaPercent { get; set; }
        public int Priority { get; set; } = 100;
    }

    public sealed class RoutineStageDto
    {
        public string StageName { get; set; } = string.Empty;
        public int MinLevel { get; set; } = 1;
        public int MaxLevel { get; set; } = 100;
        public List<string> PreferredWeaponClasses { get; set; } = new List<string>();
        public string CombatStyle { get; set; } = string.Empty;
        public List<SkillPriorityEntry> SkillPriority { get; set; } = new List<SkillPriorityEntry>();
    }

    public sealed class RoutineBuildProfileDto
    {
        public string ProfileName { get; set; } = string.Empty;
        public string Class { get; set; } = string.Empty;
        public string Ascendancy { get; set; } = string.Empty;
        public string CombatStyle { get; set; } = string.Empty;
        public List<SkillPriorityEntry> SkillPriority { get; set; } = new List<SkillPriorityEntry>();
        public List<RoutineStageDto> Stages { get; set; } = new List<RoutineStageDto>();
    }

    public sealed class GenericBuildRotationPlan
    {
        public string ProfileName { get; set; } = string.Empty;
        public CombatStyle CombatStyle { get; set; } = CombatStyle.Auto;
        public float PreferredEngageRange { get; set; }
        public float MeleeGapCloseRange { get; set; } = 16f;
        public int CrossbowAmmoSwapGuardMs { get; set; } = 300;
        public int WeaponSwapGuardMs { get; set; } = 250;
        public List<string> PreferredWeaponClasses { get; set; } = new List<string>();
        public List<SkillPriorityEntry> SkillPriority { get; set; } = new List<SkillPriorityEntry>();

        public static CombatStyle InferCombatStyle(string explicitStyle, string className, IEnumerable<string> preferredWeapons)
        {
            if (!string.IsNullOrWhiteSpace(explicitStyle) &&
                Enum.TryParse<CombatStyle>(explicitStyle.Trim(), true, out var parsed) &&
                parsed != CombatStyle.Auto)
            {
                return parsed;
            }

            if (preferredWeapons != null)
            {
                foreach (string rawWeapon in preferredWeapons)
                {
                    if (string.IsNullOrWhiteSpace(rawWeapon))
                        continue;
                    if (rawWeapon.Contains("Crossbow", StringComparison.OrdinalIgnoreCase))
                        return CombatStyle.Crossbow;
                    if (rawWeapon.Contains("Bow", StringComparison.OrdinalIgnoreCase) ||
                        rawWeapon.Contains("Quiver", StringComparison.OrdinalIgnoreCase))
                        return CombatStyle.Bow;
                    if (rawWeapon.Contains("Quarterstaff", StringComparison.OrdinalIgnoreCase))
                        return CombatStyle.Quarterstaff;
                    if (rawWeapon.Contains("Mace", StringComparison.OrdinalIgnoreCase) ||
                        rawWeapon.Contains("Sword", StringComparison.OrdinalIgnoreCase) ||
                        rawWeapon.Contains("Axe", StringComparison.OrdinalIgnoreCase) ||
                        rawWeapon.Contains("Spear", StringComparison.OrdinalIgnoreCase) ||
                        rawWeapon.Contains("Flail", StringComparison.OrdinalIgnoreCase) ||
                        rawWeapon.Contains("Claw", StringComparison.OrdinalIgnoreCase) ||
                        rawWeapon.Contains("Dagger", StringComparison.OrdinalIgnoreCase))
                        return CombatStyle.Melee;
                    if (rawWeapon.Contains("Wand", StringComparison.OrdinalIgnoreCase) ||
                        rawWeapon.Contains("Staff", StringComparison.OrdinalIgnoreCase) ||
                        rawWeapon.Contains("Focus", StringComparison.OrdinalIgnoreCase))
                        return CombatStyle.Caster;
                }
            }

            if (!string.IsNullOrWhiteSpace(className))
            {
                if (className.Contains("Mercenary", StringComparison.OrdinalIgnoreCase))
                    return CombatStyle.Crossbow;
                if (className.Contains("Ranger", StringComparison.OrdinalIgnoreCase) ||
                    className.Contains("Huntress", StringComparison.OrdinalIgnoreCase))
                    return CombatStyle.Bow;
                if (className.Contains("Monk", StringComparison.OrdinalIgnoreCase))
                    return CombatStyle.Quarterstaff;
                if (className.Contains("Warrior", StringComparison.OrdinalIgnoreCase))
                    return CombatStyle.Melee;
                if (className.Contains("Witch", StringComparison.OrdinalIgnoreCase) ||
                    className.Contains("Sorceress", StringComparison.OrdinalIgnoreCase))
                    return CombatStyle.Caster;
            }

            return CombatStyle.Auto;
        }

        public static GenericBuildRotationPlan FromDto(RoutineBuildProfileDto dto, int playerLevel = 1)
        {
            if (dto == null)
                return null;

            RoutineStageDto activeStage = null;
            if (dto.Stages != null && dto.Stages.Count > 0)
            {
                var exactMatches = dto.Stages
                    .Where(st => st != null && playerLevel >= st.MinLevel && (st.MaxLevel <= 0 || playerLevel <= st.MaxLevel))
                    .OrderByDescending(st => st.MinLevel)
                    .ThenBy(st => st.MaxLevel <= 0 ? int.MaxValue : st.MaxLevel)
                    .ToList();

                if (exactMatches.Count > 0)
                {
                    activeStage = exactMatches[0];
                }
                else
                {
                    activeStage = dto.Stages
                        .Where(st => st != null && playerLevel >= st.MinLevel)
                        .OrderByDescending(st => st.MinLevel)
                        .FirstOrDefault()
                        ?? dto.Stages.Where(st => st != null).OrderBy(st => st.MinLevel).FirstOrDefault();
                }
            }

            string explicitStyle = !string.IsNullOrWhiteSpace(activeStage?.CombatStyle)
                ? activeStage.CombatStyle
                : dto.CombatStyle;

            var weapons = activeStage?.PreferredWeaponClasses != null && activeStage.PreferredWeaponClasses.Count > 0
                ? activeStage.PreferredWeaponClasses
                : new List<string>();

            CombatStyle style = InferCombatStyle(explicitStyle, dto.Class, weapons);
            var priorityList = (activeStage?.SkillPriority != null && activeStage.SkillPriority.Count > 0)
                ? activeStage.SkillPriority
                : (dto.SkillPriority ?? new List<SkillPriorityEntry>());

            float engageRange = style switch
            {
                CombatStyle.Melee => 16f,
                CombatStyle.Quarterstaff => 18f,
                CombatStyle.Crossbow => 50f,
                CombatStyle.Bow => 54f,
                _ => 54f
            };

            return new GenericBuildRotationPlan
            {
                ProfileName = dto.ProfileName ?? string.Empty,
                CombatStyle = style,
                PreferredEngageRange = engageRange,
                MeleeGapCloseRange = 16f,
                CrossbowAmmoSwapGuardMs = 300,
                WeaponSwapGuardMs = 250,
                PreferredWeaponClasses = new List<string>(weapons),
                SkillPriority = priorityList.Where(p => p != null && !string.IsNullOrWhiteSpace(p.SkillName)).ToList()
            };
        }

        public static GenericBuildRotationPlan FromJson(string json, int playerLevel = 1)
        {
            if (string.IsNullOrWhiteSpace(json))
                return null;
            try
            {
                var dto = JsonConvert.DeserializeObject<RoutineBuildProfileDto>(json);
                return FromDto(dto, playerLevel);
            }
            catch
            {
                return null;
            }
        }
    }

    public sealed class BoundSkillSnapshot
    {
        public int Slot { get; set; }
        public string Name { get; set; } = string.Empty;
        public string InternalName { get; set; } = string.Empty;
        public bool CanUse { get; set; } = true;
        public bool IsOffensive { get; set; } = true;
        public bool IsCrossbowAmmo { get; set; }
        public bool RequiresWeaponSwap { get; set; }
        public int ManaCost { get; set; }
    }

    public sealed class GenericRotationContext
    {
        public CombatStyle CombatStyle { get; set; } = CombatStyle.Auto;
        public float TargetDistance { get; set; }
        public bool TargetIsRareOrUnique { get; set; }
        public bool TargetIsInCullRange { get; set; }
        public int HostileCount { get; set; } = 1;
        public int CloseHostileCount { get; set; }
        public float PlayerHpPercent { get; set; } = 100f;
        public float PlayerEsPercent { get; set; } = 100f;
        public float PlayerManaPercent { get; set; } = 100f;
        public float MaxCastRange { get; set; } = 54f;
        public float MeleeGapCloseRange { get; set; } = 16f;
        public long NowMs { get; set; }
        public long LastCrossbowAmmoSwapMs { get; set; } = -10000;
        public long LastWeaponSwapMs { get; set; } = -10000;
        public int PlayerMana { get; set; } = int.MaxValue;
        public bool HasLineOfSight { get; set; } = true;
        public IReadOnlyDictionary<string, long> LastSkillCastMs { get; set; }
        public IReadOnlyCollection<string> ActivePlayerBuffs { get; set; }
        public string ActiveCrossbowAmmoSkill { get; set; } = string.Empty;
        public IReadOnlyList<BoundSkillSnapshot> BoundSkills { get; set; } = Array.Empty<BoundSkillSnapshot>();
    }

    public enum GenericRotationActionKind
    {
        None = 0,
        MoveIntoRange = 1,
        CastBuffOrGuard = 2,
        SwapCrossbowAmmo = 3,
        CastSingleTarget = 4,
        CastAoE = 5,
        CastPrimary = 6,
        FallbackOffensive = 7,
        WalkThenStrike = 8
    }

    public sealed class GenericRotationDecision
    {
        public GenericRotationActionKind ActionKind { get; set; }
        public int Slot { get; set; } = -1;
        public string SkillName { get; set; } = string.Empty;
        public bool MoveCloser { get; set; }
        public float DesiredRange { get; set; }
        public bool RequiresWeaponSwapDelay { get; set; }
        public bool RequiresCrossbowReloadDelay { get; set; }
        public string MatchedEntrySkillName { get; set; } = string.Empty;
        public string Reason { get; set; } = string.Empty;
    }

    public readonly struct BossTacticalProfile
    {
        public int PreferredOrbitRadius { get; }
        public bool LateralDodgeOnly { get; }
        public bool DisableCloseBackKite { get; }
        public bool ContinuousOrbit { get; }

        public BossTacticalProfile(int preferredOrbitRadius, bool lateralDodgeOnly, bool disableCloseBackKite, bool continuousOrbit = false)
        {
            PreferredOrbitRadius = preferredOrbitRadius;
            LateralDodgeOnly = lateralDodgeOnly;
            DisableCloseBackKite = disableCloseBackKite;
            ContinuousOrbit = continuousOrbit;
        }
    }

    public class ForbiddenRitesRoutine : IRoutine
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

        public static void SetActiveRotationPlanForTesting(GenericBuildRotationPlan plan)
        {
            lock (_rotationPlanSync)
            {
                _testingRotationPlanOverride = plan;
                _cachedAppDomainPlanJson = string.Empty;
                _cachedAppDomainPlan = null;
                _cachedAppDomainPlanLevel = -1;
                _cachedDiskProfileName = string.Empty;
                _cachedDiskProfileLevel = -1;
                _cachedDiskProfilePlan = null;
                _lastDiskProfileMissUtc = DateTime.MinValue;
            }
        }

        public static GenericBuildRotationPlan GetActiveGenericRotationPlan(int playerLevel = 1)
        {
            lock (_rotationPlanSync)
            {
                if (_testingRotationPlanOverride != null)
                    return _testingRotationPlanOverride;

                try
                {
                    object raw = AppDomain.CurrentDomain.GetData("ForbiddenRites_BuildRotationPlan");
                    if (raw is GenericBuildRotationPlan directPlan)
                        return directPlan;

                    if (raw is string json && !string.IsNullOrWhiteSpace(json))
                    {
                        if (string.Equals(json, _cachedAppDomainPlanJson, StringComparison.Ordinal) &&
                            _cachedAppDomainPlan != null &&
                            _cachedAppDomainPlanLevel == playerLevel)
                        {
                            return _cachedAppDomainPlan;
                        }

                        var parsed = GenericBuildRotationPlan.FromJson(json, playerLevel);
                        if (parsed != null)
                        {
                            _cachedAppDomainPlanJson = json;
                            _cachedAppDomainPlan = parsed;
                            _cachedAppDomainPlanLevel = playerLevel;
                            return parsed;
                        }
                    }

                    string activeName = AppDomain.CurrentDomain.GetData("ForbiddenRites_ActiveBuildProfileName") as string;
                    if (!string.IsNullOrWhiteSpace(activeName))
                    {
                        if (string.Equals(activeName, _cachedDiskProfileName, StringComparison.OrdinalIgnoreCase) &&
                            _cachedDiskProfileLevel == playerLevel)
                        {
                            if (_cachedDiskProfilePlan != null)
                                return _cachedDiskProfilePlan;
                            if ((DateTime.UtcNow - _lastDiskProfileMissUtc).TotalSeconds < 10.0)
                                return null;
                        }

                        _cachedDiskProfileName = activeName;
                        _cachedDiskProfileLevel = playerLevel;
                        _cachedDiskProfilePlan = null;

                        string fileName = activeName.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                            ? activeName
                            : activeName + ".json";
                        string baseDir = AppDomain.CurrentDomain.BaseDirectory ?? string.Empty;
                        string[] candidatePaths =
                        {
                            Path.Combine(baseDir, "Plugins", "ForbiddenRitesBot", "BuildProfiles", fileName),
                            Path.Combine(baseDir, "BuildProfiles", fileName),
                            Path.Combine(Directory.GetCurrentDirectory(), "BuildProfiles", fileName),
                            Path.Combine(Directory.GetCurrentDirectory(), "Plugins", "ForbiddenRitesBot", "BuildProfiles", fileName)
                        };
                        foreach (string p in candidatePaths)
                        {
                            if (!string.IsNullOrWhiteSpace(p) && File.Exists(p))
                            {
                                string fileJson = File.ReadAllText(p);
                                var parsed = GenericBuildRotationPlan.FromJson(fileJson, playerLevel);
                                if (parsed != null)
                                {
                                    _cachedDiskProfilePlan = parsed;
                                    return parsed;
                                }
                            }
                        }

                        _lastDiskProfileMissUtc = DateTime.UtcNow;
                    }
                }
                catch { }

                return null;
            }
        }

        private static bool MatchesPriorityEntry(BoundSkillSnapshot skill, SkillPriorityEntry entry)
        {
            if (skill == null || entry == null || !skill.CanUse)
                return false;

            string sName = skill.Name ?? string.Empty;
            string sInternal = skill.InternalName ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(entry.SkillName) &&
                (sName.Contains(entry.SkillName, StringComparison.OrdinalIgnoreCase) ||
                 sInternal.Contains(entry.SkillName, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            if (entry.Aliases != null)
            {
                foreach (string alias in entry.Aliases)
                {
                    if (string.IsNullOrWhiteSpace(alias))
                        continue;
                    if (sName.Contains(alias, StringComparison.OrdinalIgnoreCase) ||
                        sInternal.Contains(alias, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool HasActiveBuffSubstring(IReadOnlyCollection<string> buffs, string token)
        {
            if (buffs == null || string.IsNullOrWhiteSpace(token))
                return false;
            foreach (string b in buffs)
            {
                if (!string.IsNullOrWhiteSpace(b) && b.Contains(token, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static bool IsRoleBuffOrGuard(string role)
        {
            if (string.IsNullOrWhiteSpace(role))
                return false;
            return role.Equals("Buff", StringComparison.OrdinalIgnoreCase) ||
                   role.Equals("Guard", StringComparison.OrdinalIgnoreCase) ||
                   role.Equals("Banner", StringComparison.OrdinalIgnoreCase) ||
                   role.Equals("Utility", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsRoleMobilityOrGapClose(string role)
        {
            if (string.IsNullOrWhiteSpace(role))
                return false;
            return role.Equals("Mobility", StringComparison.OrdinalIgnoreCase) ||
                   role.Equals("GapClose", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsRoleCrossbowReload(SkillPriorityEntry entry, BoundSkillSnapshot skill)
        {
            if (entry != null)
            {
                if (entry.IsCrossbowAmmo ||
                    string.Equals(entry.Role, "Reload", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(entry.Role, "AmmoSwap", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return skill != null && skill.IsCrossbowAmmo;
        }

        private static bool IsEntryOnCooldown(SkillPriorityEntry entry, BoundSkillSnapshot skill, GenericRotationContext ctx)
        {
            if (entry == null || entry.CooldownMs <= 0 || ctx?.LastSkillCastMs == null)
                return false;

            bool IsRecent(string key) =>
                !string.IsNullOrWhiteSpace(key) &&
                ctx.LastSkillCastMs.TryGetValue(key, out long lastMs) &&
                ctx.NowMs - lastMs < entry.CooldownMs;

            if (IsRecent(entry.SkillName))
                return true;

            if (skill != null && (IsRecent(skill.Name) || IsRecent(skill.InternalName)))
                return true;

            if (entry.Aliases != null)
            {
                foreach (string alias in entry.Aliases)
                {
                    if (IsRecent(alias))
                        return true;
                }
            }

            return false;
        }

        private static bool PassesNonGuardEntryConditions(
            SkillPriorityEntry entry,
            BoundSkillSnapshot skill,
            GenericRotationContext ctx,
            int weaponSwapGuardMs)
        {
            if (entry == null || skill == null || !skill.CanUse)
                return false;

            if (entry.RareOrUniqueOnly && !ctx.TargetIsRareOrUnique)
                return false;

            if (entry.DensePackOnly && ctx.HostileCount < 3)
                return false;

            if (entry.MinHostiles > 0 && ctx.HostileCount < entry.MinHostiles)
                return false;

            if (entry.MinManaPercent > 0f && ctx.PlayerManaPercent < entry.MinManaPercent)
                return false;

            if (skill.ManaCost > 0 && ctx.PlayerMana < skill.ManaCost)
                return false;

            if (!string.IsNullOrWhiteSpace(entry.RequiredBuffAbsent) &&
                HasActiveBuffSubstring(ctx.ActivePlayerBuffs, entry.RequiredBuffAbsent))
                return false;

            if (entry.MinDistance > 0f && ctx.TargetDistance < entry.MinDistance)
                return false;

            if (entry.MaxDistance > 0f && ctx.TargetDistance > entry.MaxDistance)
                return false;

            if (IsEntryOnCooldown(entry, skill, ctx))
                return false;

            bool needsWeaponSwap = entry.RequiresWeaponSwap || skill.RequiresWeaponSwap;
            if (needsWeaponSwap && ctx.NowMs - ctx.LastWeaponSwapMs < weaponSwapGuardMs)
                return false;

            return true;
        }

        private static bool PassesEntryConditions(
            SkillPriorityEntry entry,
            BoundSkillSnapshot skill,
            GenericRotationContext ctx,
            int crossbowGuardMs,
            int weaponSwapGuardMs)
        {
            if (!PassesNonGuardEntryConditions(entry, skill, ctx, weaponSwapGuardMs))
                return false;

            bool isAmmo = IsRoleCrossbowReload(entry, skill);
            if (isAmmo && ctx.NowMs - ctx.LastCrossbowAmmoSwapMs < crossbowGuardMs)
                return false;

            return true;
        }

        private static GenericRotationDecision FindBestReadyOffensiveSkillForWalkThenStrike(
            IReadOnlyList<SkillPriorityEntry> orderedEntries,
            IReadOnlyList<BoundSkillSnapshot> boundSkills,
            GenericRotationContext ctx,
            float effectiveEngageRange,
            int crossbowGuardMs,
            int weaponSwapGuardMs)
        {
            if (boundSkills == null || boundSkills.Count == 0)
                return null;

            bool preferAoE = !ctx.TargetIsRareOrUnique && ctx.HostileCount >= 3;
            bool preferSingleTarget = ctx.TargetIsRareOrUnique || ctx.HostileCount <= 2;

            var offensiveEntries = orderedEntries
                .Where(e => !IsRoleBuffOrGuard(e.Role) &&
                            !IsRoleCrossbowReload(e, null) &&
                            !IsRoleMobilityOrGapClose(e.Role))
                .ToList();

            bool PassesWalkThenStrikeConditions(SkillPriorityEntry entry, BoundSkillSnapshot skill)
            {
                if (entry == null || skill == null || !skill.CanUse)
                    return false;
                if (entry.RareOrUniqueOnly && !ctx.TargetIsRareOrUnique)
                    return false;
                if (entry.DensePackOnly && ctx.HostileCount < 3)
                    return false;
                if (entry.MinHostiles > 0 && ctx.HostileCount < entry.MinHostiles)
                    return false;
                if (entry.MinManaPercent > 0f && ctx.PlayerManaPercent < entry.MinManaPercent)
                    return false;
                if (skill.ManaCost > 0 && ctx.PlayerMana < skill.ManaCost)
                    return false;
                if (!string.IsNullOrWhiteSpace(entry.RequiredBuffAbsent) &&
                    HasActiveBuffSubstring(ctx.ActivePlayerBuffs, entry.RequiredBuffAbsent))
                    return false;
                if (IsEntryOnCooldown(entry, skill, ctx))
                    return false;
                bool needsWeaponSwap = entry.RequiresWeaponSwap || skill.RequiresWeaponSwap;
                if (needsWeaponSwap && ctx.NowMs - ctx.LastWeaponSwapMs < weaponSwapGuardMs)
                    return false;
                if (IsRoleCrossbowReload(entry, skill) && ctx.NowMs - ctx.LastCrossbowAmmoSwapMs < crossbowGuardMs)
                    return false;
                return true;
            }

            for (int pass = 0; pass < 2; pass++)
            {
                foreach (var entry in offensiveEntries)
                {
                    if (pass == 0)
                    {
                        string role = entry.Role ?? "Primary";
                        bool isAoERole = role.Equals("AoE", StringComparison.OrdinalIgnoreCase);
                        bool isSingleRole = role.Equals("SingleTarget", StringComparison.OrdinalIgnoreCase);
                        if (preferAoE && isSingleRole)
                            continue;
                        if (preferSingleTarget && isAoERole && entry.DensePackOnly)
                            continue;
                    }

                    var match = boundSkills.FirstOrDefault(s => MatchesPriorityEntry(s, entry));
                    if (match == null || !PassesWalkThenStrikeConditions(entry, match))
                        continue;

                    return new GenericRotationDecision
                    {
                        ActionKind = GenericRotationActionKind.WalkThenStrike,
                        Slot = match.Slot,
                        SkillName = match.Name,
                        MatchedEntrySkillName = entry.SkillName,
                        MoveCloser = true,
                        DesiredRange = effectiveEngageRange,
                        RequiresWeaponSwapDelay = entry.RequiresWeaponSwap || match.RequiresWeaponSwap,
                        RequiresCrossbowReloadDelay = match.IsCrossbowAmmo
                    };
                }
            }

            var fallbackSkill = boundSkills
                .Where(s => s != null && s.CanUse && s.IsOffensive &&
                            (s.ManaCost <= 0 || ctx.PlayerMana >= s.ManaCost) &&
                            (!s.RequiresWeaponSwap || ctx.NowMs - ctx.LastWeaponSwapMs >= weaponSwapGuardMs) &&
                            (!s.IsCrossbowAmmo || ctx.NowMs - ctx.LastCrossbowAmmoSwapMs >= crossbowGuardMs) &&
                            !orderedEntries.Any(e => MatchesPriorityEntry(s, e) &&
                                                     (IsRoleBuffOrGuard(e.Role) ||
                                                      IsRoleMobilityOrGapClose(e.Role) ||
                                                      IsEntryOnCooldown(e, s, ctx))))
                .OrderBy(s => (s.Name.Equals("Attack", StringComparison.OrdinalIgnoreCase) ||
                               s.Name.Equals("Default Attack", StringComparison.OrdinalIgnoreCase) ||
                               s.Name.Equals("Punch", StringComparison.OrdinalIgnoreCase)) ? 1 : 0)
                .ThenBy(s => s.Slot)
                .FirstOrDefault();

            if (fallbackSkill == null)
                return null;

            return new GenericRotationDecision
            {
                ActionKind = GenericRotationActionKind.WalkThenStrike,
                Slot = fallbackSkill.Slot,
                SkillName = fallbackSkill.Name,
                MoveCloser = true,
                DesiredRange = effectiveEngageRange,
                RequiresWeaponSwapDelay = fallbackSkill.RequiresWeaponSwap,
                RequiresCrossbowReloadDelay = fallbackSkill.IsCrossbowAmmo
            };
        }

        public static GenericRotationDecision SelectGenericRotationAction(
            GenericBuildRotationPlan plan,
            GenericRotationContext ctx)
        {
            if (ctx == null)
            {
                return new GenericRotationDecision
                {
                    ActionKind = GenericRotationActionKind.None,
                    Reason = "Null context"
                };
            }

            CombatStyle style = (plan != null && plan.CombatStyle != CombatStyle.Auto)
                ? plan.CombatStyle
                : ctx.CombatStyle;

            float meleeGapClose = plan != null && plan.MeleeGapCloseRange > 0f
                ? plan.MeleeGapCloseRange
                : (ctx.MeleeGapCloseRange > 0f ? ctx.MeleeGapCloseRange : 16f);

            bool isRangedMartialStyle = style == CombatStyle.Bow || style == CombatStyle.Crossbow;
            float rangedMax = plan != null && plan.PreferredEngageRange > 0f
                ? (isRangedMartialStyle
                    ? plan.PreferredEngageRange
                    : Math.Min(Math.Max(16f, ctx.MaxCastRange), plan.PreferredEngageRange))
                : Math.Max(16f, ctx.MaxCastRange);

            bool isMeleeStyle = style == CombatStyle.Melee || style == CombatStyle.Quarterstaff;
            float meleeEngageRange = (plan != null && plan.PreferredEngageRange > 0f)
                ? plan.PreferredEngageRange
                : (style == CombatStyle.Quarterstaff ? Math.Max(meleeGapClose, 18f) : meleeGapClose);
            float effectiveEngageRange = isMeleeStyle ? meleeEngageRange : rangedMax;
            int crossbowGuardMs = plan != null && plan.CrossbowAmmoSwapGuardMs > 0 ? plan.CrossbowAmmoSwapGuardMs : 300;
            int weaponSwapGuardMs = plan != null && plan.WeaponSwapGuardMs > 0 ? plan.WeaponSwapGuardMs : 250;

            var boundSkills = ctx.BoundSkills ?? Array.Empty<BoundSkillSnapshot>();
            var orderedEntries = (plan?.SkillPriority ?? Enumerable.Empty<SkillPriorityEntry>())
                .Select((entry, idx) => (Entry: entry, Index: idx))
                .OrderBy(x => x.Entry.Priority)
                .ThenBy(x => x.Index)
                .Select(x => x.Entry)
                .ToList();

            // 1. Defensive Guard / Banner / Buff triggers (can fire even while closing gap or without target LoS)
            foreach (var entry in orderedEntries)
            {
                if (!IsRoleBuffOrGuard(entry.Role))
                    continue;

                var match = boundSkills.FirstOrDefault(s => MatchesPriorityEntry(s, entry));
                if (match == null)
                    continue;

                if (!PassesEntryConditions(entry, match, ctx, crossbowGuardMs, weaponSwapGuardMs))
                    continue;

                return new GenericRotationDecision
                {
                    ActionKind = GenericRotationActionKind.CastBuffOrGuard,
                    Slot = match.Slot,
                    SkillName = match.Name,
                    MatchedEntrySkillName = entry.SkillName,
                    DesiredRange = effectiveEngageRange,
                    RequiresWeaponSwapDelay = entry.RequiresWeaponSwap || match.RequiresWeaponSwap,
                    Reason = $"Buff/Guard/Banner '{entry.SkillName}'"
                };
            }

            // 2. Melee / Quarterstaff LoS & Gap-Close:
            //    - When !HasLineOfSight, walk around obstacle and immediately strike (WalkThenStrike) rather than leaping into walls or stalling behind caster LoS gates.
            //    - When HasLineOfSight && TargetDistance > effectiveEngageRange, fire Mobility gap-closer (Leap Slam / Shattering Palm) or MoveIntoRange.
            if (isMeleeStyle && !ctx.HasLineOfSight)
            {
                var strikeDecision = FindBestReadyOffensiveSkillForWalkThenStrike(
                    orderedEntries,
                    boundSkills,
                    ctx,
                    effectiveEngageRange,
                    crossbowGuardMs,
                    weaponSwapGuardMs);

                if (strikeDecision != null)
                {
                    strikeDecision.Reason = $"Melee WalkThenStrike (no LoS, dist={ctx.TargetDistance:F1})";
                    return strikeDecision;
                }

                return new GenericRotationDecision
                {
                    ActionKind = GenericRotationActionKind.WalkThenStrike,
                    MoveCloser = true,
                    DesiredRange = effectiveEngageRange,
                    Reason = $"Melee WalkThenStrike (no LoS, dist={ctx.TargetDistance:F1})"
                };
            }

            if (isMeleeStyle && ctx.TargetDistance > effectiveEngageRange)
            {
                foreach (var entry in orderedEntries)
                {
                    if (!IsRoleMobilityOrGapClose(entry.Role))
                        continue;

                    var match = boundSkills.FirstOrDefault(s => MatchesPriorityEntry(s, entry));
                    if (match == null)
                        continue;

                    if (!PassesEntryConditions(entry, match, ctx, crossbowGuardMs, weaponSwapGuardMs))
                        continue;

                    return new GenericRotationDecision
                    {
                        ActionKind = GenericRotationActionKind.CastPrimary,
                        Slot = match.Slot,
                        SkillName = match.Name,
                        MatchedEntrySkillName = entry.SkillName,
                        DesiredRange = effectiveEngageRange,
                        RequiresWeaponSwapDelay = entry.RequiresWeaponSwap || match.RequiresWeaponSwap,
                        Reason = $"Mobility gap-close '{entry.SkillName}'"
                    };
                }

                return new GenericRotationDecision
                {
                    ActionKind = GenericRotationActionKind.MoveIntoRange,
                    MoveCloser = true,
                    DesiredRange = effectiveEngageRange,
                    Reason = $"Melee gap-close required (dist={ctx.TargetDistance:F1} > {effectiveEngageRange:F1})"
                };
            }

            if (!isMeleeStyle && (!ctx.HasLineOfSight || ctx.TargetDistance > effectiveEngageRange))
            {
                return new GenericRotationDecision
                {
                    ActionKind = GenericRotationActionKind.MoveIntoRange,
                    MoveCloser = true,
                    DesiredRange = effectiveEngageRange,
                    Reason = !ctx.HasLineOfSight
                        ? $"Ranged reposition into LoS (dist={ctx.TargetDistance:F1})"
                        : $"Ranged target out of range (dist={ctx.TargetDistance:F1} > {effectiveEngageRange:F1})"
                };
            }

            // 3. Crossbow reload / ammo-swap (only consider the highest-priority passing ammo entry; never swap down to lower-priority ammo)
            if (style == CombatStyle.Crossbow || orderedEntries.Any(e => IsRoleCrossbowReload(e, null)))
            {
                SkillPriorityEntry bestAmmoEntry = null;
                BoundSkillSnapshot bestAmmoMatch = null;
                foreach (var entry in orderedEntries)
                {
                    if (!IsRoleCrossbowReload(entry, null))
                        continue;

                    var match = boundSkills.FirstOrDefault(s => MatchesPriorityEntry(s, entry));
                    if (match == null)
                        continue;

                    if (!PassesNonGuardEntryConditions(entry, match, ctx, weaponSwapGuardMs))
                        continue;

                    bestAmmoEntry = entry;
                    bestAmmoMatch = match;
                    break;
                }

                if (bestAmmoEntry != null && bestAmmoMatch != null)
                {
                    bool alreadyActive = !string.IsNullOrWhiteSpace(ctx.ActiveCrossbowAmmoSkill) &&
                        string.Equals(ctx.ActiveCrossbowAmmoSkill, bestAmmoMatch.Name, StringComparison.OrdinalIgnoreCase);

                    if (!alreadyActive && ctx.NowMs - ctx.LastCrossbowAmmoSwapMs >= crossbowGuardMs)
                    {
                        return new GenericRotationDecision
                        {
                            ActionKind = GenericRotationActionKind.SwapCrossbowAmmo,
                            Slot = bestAmmoMatch.Slot,
                            SkillName = bestAmmoMatch.Name,
                            MatchedEntrySkillName = bestAmmoEntry.SkillName,
                            DesiredRange = effectiveEngageRange,
                            RequiresCrossbowReloadDelay = true,
                            RequiresWeaponSwapDelay = bestAmmoEntry.RequiresWeaponSwap || bestAmmoMatch.RequiresWeaponSwap,
                            Reason = $"Crossbow ammo/reload '{bestAmmoEntry.SkillName}'"
                        };
                    }
                }
            }

            // 4. Offensive Skill Selection: SingleTarget (Rare/Unique/low count) vs AoE (dense packs) vs Primary
            bool preferAoE = !ctx.TargetIsRareOrUnique && ctx.HostileCount >= 3;
            bool preferSingleTarget = ctx.TargetIsRareOrUnique || ctx.HostileCount <= 2;

            var offensiveEntries = orderedEntries
                .Where(e => !IsRoleBuffOrGuard(e.Role) &&
                            !IsRoleCrossbowReload(e, null) &&
                            !IsRoleMobilityOrGapClose(e.Role))
                .ToList();

            // First pass: role-matched high-priority skills
            foreach (var entry in offensiveEntries)
            {
                string role = entry.Role ?? "Primary";
                bool isAoERole = role.Equals("AoE", StringComparison.OrdinalIgnoreCase);
                bool isSingleRole = role.Equals("SingleTarget", StringComparison.OrdinalIgnoreCase);

                if (preferAoE && isSingleRole)
                    continue;
                if (preferSingleTarget && isAoERole && entry.DensePackOnly)
                    continue;

                var match = boundSkills.FirstOrDefault(s => MatchesPriorityEntry(s, entry));
                if (match == null)
                    continue;

                if (!PassesEntryConditions(entry, match, ctx, crossbowGuardMs, weaponSwapGuardMs))
                    continue;

                var kind = isSingleRole
                    ? GenericRotationActionKind.CastSingleTarget
                    : (isAoERole ? GenericRotationActionKind.CastAoE : GenericRotationActionKind.CastPrimary);

                return new GenericRotationDecision
                {
                    ActionKind = kind,
                    Slot = match.Slot,
                    SkillName = match.Name,
                    MatchedEntrySkillName = entry.SkillName,
                    DesiredRange = effectiveEngageRange,
                    RequiresWeaponSwapDelay = entry.RequiresWeaponSwap || match.RequiresWeaponSwap,
                    RequiresCrossbowReloadDelay = match.IsCrossbowAmmo,
                    Reason = $"Priority {role} '{entry.SkillName}'"
                };
            }

            // Second pass: any remaining usable SkillPriority offensive entry regardless of AoE/SingleTarget preference
            foreach (var entry in offensiveEntries)
            {
                var match = boundSkills.FirstOrDefault(s => MatchesPriorityEntry(s, entry));
                if (match == null)
                    continue;

                if (!PassesEntryConditions(entry, match, ctx, crossbowGuardMs, weaponSwapGuardMs))
                    continue;

                string role = entry.Role ?? "Primary";
                var kind = role.Equals("SingleTarget", StringComparison.OrdinalIgnoreCase)
                    ? GenericRotationActionKind.CastSingleTarget
                    : (role.Equals("AoE", StringComparison.OrdinalIgnoreCase)
                        ? GenericRotationActionKind.CastAoE
                        : GenericRotationActionKind.CastPrimary);

                return new GenericRotationDecision
                {
                    ActionKind = kind,
                    Slot = match.Slot,
                    SkillName = match.Name,
                    MatchedEntrySkillName = entry.SkillName,
                    DesiredRange = effectiveEngageRange,
                    RequiresWeaponSwapDelay = entry.RequiresWeaponSwap || match.RequiresWeaponSwap,
                    RequiresCrossbowReloadDelay = match.IsCrossbowAmmo,
                    Reason = $"Secondary {role} '{entry.SkillName}'"
                };
            }

            // 5. Fallback to bound offensive skill slots (exclude any skill blocked by SkillPriority cooldown or mana)
            var fallbackSkill = boundSkills
                .Where(s => s != null && s.CanUse && s.IsOffensive &&
                            (s.ManaCost <= 0 || ctx.PlayerMana >= s.ManaCost) &&
                            (!s.RequiresWeaponSwap || ctx.NowMs - ctx.LastWeaponSwapMs >= weaponSwapGuardMs) &&
                            (!s.IsCrossbowAmmo || ctx.NowMs - ctx.LastCrossbowAmmoSwapMs >= crossbowGuardMs) &&
                            !orderedEntries.Any(e => MatchesPriorityEntry(s, e) &&
                                                     (IsRoleBuffOrGuard(e.Role) ||
                                                      IsRoleMobilityOrGapClose(e.Role) ||
                                                      IsEntryOnCooldown(e, s, ctx))))
                .OrderBy(s => (s.Name.Equals("Attack", StringComparison.OrdinalIgnoreCase) ||
                               s.Name.Equals("Default Attack", StringComparison.OrdinalIgnoreCase) ||
                               s.Name.Equals("Punch", StringComparison.OrdinalIgnoreCase)) ? 1 : 0)
                .ThenBy(s => s.Slot)
                .FirstOrDefault();

            if (fallbackSkill != null)
            {
                return new GenericRotationDecision
                {
                    ActionKind = GenericRotationActionKind.FallbackOffensive,
                    Slot = fallbackSkill.Slot,
                    SkillName = fallbackSkill.Name,
                    DesiredRange = effectiveEngageRange,
                    RequiresWeaponSwapDelay = fallbackSkill.RequiresWeaponSwap,
                    RequiresCrossbowReloadDelay = fallbackSkill.IsCrossbowAmmo,
                    Reason = $"Fallback bound offensive slot {fallbackSkill.Slot} ({fallbackSkill.Name})"
                };
            }

            return new GenericRotationDecision
            {
                ActionKind = GenericRotationActionKind.None,
                DesiredRange = effectiveEngageRange,
                Reason = "No usable offensive skill found"
            };
        }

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
            _genericSkillLastCastMs.Clear();
            _lastCrossbowAmmoSwapMs = -10000;
            _lastWeaponSwapMs = -10000;
            _lastHostileSeenMs = -60000;
            _activeCrossbowAmmoSkill = string.Empty;
        }

        private int _lastPowerSiphonCullTargetId = -1;
        private long _lastPowerSiphonCullMs;

        public void Tick()
        {
            long nowMs = _clock.ElapsedMilliseconds;
            if (nowMs % 10000 < 50 && _contagionAppliedAtMs.Count > 100)
            {
                _contagionAppliedAtMs.Clear();
                _essDrainAppliedAtMs.Clear();
                _cursedAtMs.Clear();
                _tempChainsCursedAtMs.Clear();
                _bossFirstSeenAtMs.Clear();
                _bossSpawnPos.Clear();
                _bossEntryPos.Clear();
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
        private uint _lastAreaHash;
        private int _trackedTargetId = -1;
        private float _trackedTargetHp = -1f;
        private long _trackedTargetStartMs = 0;
        private float _trackedTargetInitialHp = -1f;
        private long _trackedTargetFirstSeenMs = 0;
        private long _trackedMoveStallStartMs = 0;
        private float _trackedMoveBestDist = float.MaxValue;

        private readonly struct BlockageSnapshot
        {
            public int Id { get; }
            public Vector2i Position { get; }
            public float MinX { get; }
            public float MinY { get; }
            public float MaxX { get; }
            public float MaxY { get; }
            public string Metadata { get; }

            public BlockageSnapshot(int id, Vector2i position, float minX, float minY, float maxX, float maxY, string metadata)
            {
                Id = id;
                Position = position;
                MinX = minX;
                MinY = minY;
                MaxX = maxX;
                MaxY = maxY;
                Metadata = metadata;
            }
        }

        private static readonly string[] BlockedDoorTokens =
        {
            "KeyDoor",
            "BossArenaSpikeGate",
            "BossForceFieldDoor",
            "ForceField",
            "MemorialGate",
            "Memorial Gate",
            "MachinariumArenaPillar",
            "StageBlocking",
            "CryptSecretDoor",
            "LockedDoor",
            "VaultDoor",
            "Sealed",
            "AltarDoor",
            "BossDoor"
        };

        private static bool IsInputSafe()
        {
            return LokiPoe.IsInGame && LokiPoe.Me != null && !LokiPoe.Me.IsDead && LokiPoe.ProcessHookManager.IsEnabled && !LokiPoe.InGameState.SkillsUi.IsOpened;
        }

        private static bool HasPathToMonster(Vector2i myPos, Monster m, Vector2i targetPos, IReadOnlyList<BlockageSnapshot> blockingDoors)
        {
            if (IsKnownPitBoss(m))
                return true;
            if (ExilePather.PathExistsBetween(myPos, targetPos))
                return true;
            if (m != null && m.Rarity == Rarity.Unique)
            {
                Vector2i nearBoss = ExilePather.FastWalkablePositionFor(targetPos, 20, true);
                if (nearBoss != Vector2i.Zero &&
                    !SegmentIntersectsAnyBlockage(myPos, nearBoss, blockingDoors) &&
                    ExilePather.PathExistsBetween(myPos, nearBoss))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsKnownPitBoss(Monster m)
        {
            if (m == null) return false;
            string name = m.Name ?? string.Empty;
            string meta = m.Metadata ?? string.Empty;
            return meta.Contains("TitanBoss", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("TorGul", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Tor Gul", StringComparison.OrdinalIgnoreCase);
        }

        private static bool ContainsAnyToken(string value, string[] tokens)
        {
            if (string.IsNullOrEmpty(value) || tokens == null)
                return false;
            for (int i = 0; i < tokens.Length; i++)
            {
                if (value.Contains(tokens[i], StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static bool IsLockedOrArenaBlockageStatic(TriggerableBlockage d)
        {
            if (d == null) return false;
            string meta = d.Metadata ?? string.Empty;
            if (meta.Contains("HeightHelper", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("MegalithBossBlocking", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("StoneCircle/Objects/RuneRock", StringComparison.OrdinalIgnoreCase))
                return false;
            if (!d.IsTargetable)
                return true;
            string name = d.Name ?? string.Empty;
            return ContainsAnyToken(meta, BlockedDoorTokens) || ContainsAnyToken(name, BlockedDoorTokens);
        }

        private bool IsLockedOrArenaBlockage(TriggerableBlockage d)
        {
            if (d == null) return false;
            return _moverBlockedDoorIds.Contains(d.Id) || IsLockedOrArenaBlockageStatic(d);
        }

        private static bool TryGetBlockageAabb(TriggerableBlockage d, out float minX, out float minY, out float maxX, out float maxY)
        {
            minX = minY = maxX = maxY = 0f;
            if (d == null) return false;

            Vector2i pos = d.Position;
            Vector2i bMin = d.BoundsMin;
            Vector2i bMax = d.BoundsMax;
            if ((bMin != Vector2i.Zero || bMax != Vector2i.Zero) &&
                Math.Abs(bMax.X - bMin.X) > 0 &&
                Math.Abs(bMax.Y - bMin.Y) > 0)
            {
                float rawMinX = Math.Min(bMin.X, bMax.X);
                float rawMaxX = Math.Max(bMin.X, bMax.X);
                float rawMinY = Math.Min(bMin.Y, bMax.Y);
                float rawMaxY = Math.Max(bMin.Y, bMax.Y);
                float centerX = (rawMinX + rawMaxX) * 0.5f;
                float centerY = (rawMinY + rawMaxY) * 0.5f;
                if (Math.Abs(centerX - pos.X) <= 250f &&
                    Math.Abs(centerY - pos.Y) <= 250f &&
                    (rawMaxX - rawMinX) <= 250f &&
                    (rawMaxY - rawMinY) <= 250f)
                {
                    minX = rawMinX - 4f;
                    maxX = rawMaxX + 4f;
                    minY = rawMinY - 4f;
                    maxY = rawMaxY + 4f;
                    return true;
                }
            }

            float half = Math.Clamp(d.CharacterSize > 0 ? d.CharacterSize : 10f, 8f, 20f);
            minX = pos.X - half;
            maxX = pos.X + half;
            minY = pos.Y - half;
            maxY = pos.Y + half;
            return true;
        }

        private static bool SegmentIntersectsAabb(Vector2i a, Vector2i b, float minX, float minY, float maxX, float maxY)
        {
            float dx = b.X - a.X;
            float dy = b.Y - a.Y;
            float t0 = 0f;
            float t1 = 1f;

            float[] p = { -dx, dx, -dy, dy };
            float[] q = { a.X - minX, maxX - a.X, a.Y - minY, maxY - a.Y };

            for (int i = 0; i < 4; i++)
            {
                if (Math.Abs(p[i]) < 1e-6f)
                {
                    if (q[i] < 0f)
                        return false;
                }
                else
                {
                    float t = q[i] / p[i];
                    if (p[i] < 0f)
                    {
                        if (t > t1) return false;
                        if (t > t0) t0 = t;
                    }
                    else
                    {
                        if (t < t0) return false;
                        if (t < t1) t1 = t;
                    }
                }
            }

            return t0 <= t1;
        }

        private static bool SegmentIntersectsBlockage(Vector2i myPos, Vector2i targetPos, in BlockageSnapshot door)
        {
            if (myPos.X >= door.MinX && myPos.X <= door.MaxX &&
                myPos.Y >= door.MinY && myPos.Y <= door.MaxY)
            {
                float width = door.MaxX - door.MinX;
                float height = door.MaxY - door.MinY;
                if (Math.Abs(width - height) >= 8f)
                {
                    if (width > height)
                        return (long)(targetPos.Y - door.Position.Y) * (myPos.Y - door.Position.Y) < 0;
                    return (long)(targetPos.X - door.Position.X) * (myPos.X - door.Position.X) < 0;
                }

                long dot = (long)(targetPos.X - door.Position.X) * (myPos.X - door.Position.X) +
                           (long)(targetPos.Y - door.Position.Y) * (myPos.Y - door.Position.Y);
                return dot < 0 && myPos.Distance(targetPos) > myPos.Distance(door.Position);
            }

            return SegmentIntersectsAabb(myPos, targetPos, door.MinX, door.MinY, door.MaxX, door.MaxY);
        }

        private static bool SegmentIntersectsAnyBlockage(Vector2i myPos, Vector2i targetPos, IReadOnlyList<BlockageSnapshot> doors)
        {
            if (doors == null || doors.Count == 0)
                return false;
            for (int i = 0; i < doors.Count; i++)
            {
                if (SegmentIntersectsBlockage(myPos, targetPos, doors[i]))
                    return true;
            }
            return false;
        }

        private List<BlockageSnapshot> GetBlockingDoors(float maxDistance = 95f)
            => GetBlockingDoors(maxDistance, out _);

        private List<BlockageSnapshot> GetBlockingDoors(float maxDistance, out bool hasAnyClosedDoorNearby)
        {
            var result = new List<BlockageSnapshot>();
            hasAnyClosedDoorNearby = false;
            try
            {
                var blockages = LokiPoe.ObjectManager.GetObjectsByType<TriggerableBlockage>();
                if (blockages == null)
                    return result;

                foreach (var d in blockages)
                {
                    try
                    {
                        if (d == null || !d.IsValid || d.IsOpened || d.Distance > maxDistance)
                            continue;

                        if ((d.Metadata ?? string.Empty).Contains("MegalithBossBlocking", StringComparison.OrdinalIgnoreCase))
                            continue;

                        hasAnyClosedDoorNearby = true;
                        if (!IsLockedOrArenaBlockage(d))
                            continue;

                        if (TryGetBlockageAabb(d, out float minX, out float minY, out float maxX, out float maxY))
                        {
                            result.Add(new BlockageSnapshot(d.Id, d.Position, minX, minY, maxX, maxY, d.Metadata ?? string.Empty));
                        }
                    }
                    catch (InvalidDataException) { }
                }
            }
            catch (InvalidDataException) { }
            return result;
        }

        private static bool SafeCanObjectSee(NetworkObject a, NetworkObject b, bool shouldUseRangedMap)
        {
            if (a == null || b == null) return false;
            try
            {
                return ExilePather.CanObjectSee(a, b, out _, true, shouldUseRangedMap);
            }
            catch (InvalidDataException)
            {
                return false;
            }
        }

        private static int GetPlayerCurseLimit()
        {
            try
            {
                var me = LokiPoe.Me;
                if (me == null)
                    return 1;
                if (me.GetStat(StatTypeGGG.CannotCastCurses) > 0 ||
                    me.GetStat(StatTypeGGG.YouCannotInflictCurses) > 0)
                    return 0;

                int extra = Math.Max(0, Math.Max(
                    me.GetStat(StatTypeGGG.NumberOfAdditionalCursesAllowed),
                    me.GetStat(StatTypeGGG.VirtualNumberOfAdditionalCursesAllowed)));
                // Do not call me.TotalCursesAllowed (queries slow ServerData passive API: 2.5-5s per combat tick in DPB2 0.4.5.107).
                return 1 + extra;
            }
            catch (InvalidDataException)
            {
                return 1;
            }
            catch
            {
                return 1;
            }
        }

        private static readonly Stopwatch _momCiCacheSw = Stopwatch.StartNew();
        private static bool _cachedMomCiActive;

        private static bool IsMomAndCiActive()
        {
            if (_momCiCacheSw.IsRunning && _momCiCacheSw.ElapsedMilliseconds < 15000)
                return _cachedMomCiActive;

            try
            {
                var me = LokiPoe.Me;
                if (me == null || me.MaxMana <= 0)
                {
                    _cachedMomCiActive = false;
                    _momCiCacheSw.Restart();
                    return false;
                }

                // Use fast in-memory player stats instead of LokiPoe.InstanceInfo.HasPassive(),
                // which takes 3.3-7.1s per call in DPB2 0.4.6.1.
                bool hasCi = me.MaxHealth == 1 ||
                             me.GetStat(StatTypeGGG.KeystoneChaosInoculation) > 0;
                if (!hasCi)
                {
                    _cachedMomCiActive = false;
                    _momCiCacheSw.Restart();
                    return false;
                }

                bool hasMoM = me.GetStat(StatTypeGGG.DamageRemovedFromManaBeforeLifePct) > 0 ||
                              me.GetStat(StatTypeGGG.BaseDamageRemovedFromManaBeforeLifePct) > 0 ||
                              me.GetStat(StatTypeGGG.VirtualKeystoneMindOverMatter) > 0 ||
                              me.GetStat(StatTypeGGG.KeystoneManaShield) > 0;
                _cachedMomCiActive = hasMoM;
                _momCiCacheSw.Restart();
                return hasMoM;
            }
            catch (InvalidDataException)
            {
                return _cachedMomCiActive;
            }
            catch
            {
                return _cachedMomCiActive;
            }
        }

        private static bool IsTotemSkill(Skill s)
        {
            if (s == null) return false;
            try
            {
                if (s.IsTotem ||
                    s.GetStat(StatTypeGGG.SkillSummonsTotems) > 0 ||
                    s.GetStat(StatTypeGGG.IsTotemObject) > 0)
                    return true;

                string name = s.Name ?? string.Empty;
                string internalName = s.InternalName ?? string.Empty;
                return name.Contains("Dark Effigy", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Totem", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Ballista", StringComparison.OrdinalIgnoreCase) ||
                       internalName.Contains("DarkEffigy", StringComparison.OrdinalIgnoreCase) ||
                       internalName.Contains("GenericDeployTotem", StringComparison.OrdinalIgnoreCase) ||
                       internalName.Contains("Totem", StringComparison.OrdinalIgnoreCase) ||
                       internalName.Contains("Ballista", StringComparison.OrdinalIgnoreCase);
            }
            catch (InvalidDataException)
            {
                return false;
            }
            catch
            {
                return false;
            }
        }

        private static bool PassesMomCiManaFloor(int slot)
        {
            try
            {
                if (!IsMomAndCiActive())
                    return true;
                if (LokiPoe.Me == null)
                    return false;
                if (LokiPoe.Me.ManaPercent >= 50f)
                    return true;
                if (ForbiddenRitesRoutineSettings.Instance.TotemsIgnoreMomCiManaFloor)
                {
                    Skill s = LokiPoe.InGameState.SkillBarHud.Slot(slot);
                    if (IsTotemSkill(s))
                        return true;
                }
                return false;
            }
            catch (InvalidDataException)
            {
                return true;
            }
        }

        private long _profHazScanMs;
        private long _profKiteMs;
        private long _profGapMs;
        private long _profSkillMs;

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
                    _trackedTargetId = -1;
                    _trackedMoveStallStartMs = 0;
                    _trackedMoveBestDist = float.MaxValue;
                }
            }
            catch (InvalidDataException) { }

            await TryEnsureWeaponSet1Async();
            if (!IsInputSafe())
                return LogicResult.Unprovided;

            // Jamanra Phase 2 post-defeat execution: when MatriarchMurderMarker + targetable Sekhema Asala are present,
            // yield combat immediately so LootAndInteractTask can click Asala to execute Jamanra and drop loot.
            try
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
                bool shouldDodgeHazard = urgentExplosion ||
                    (hasActiveBeamOrGroundDegen && LokiPoe.Me.EnergyShieldMax > 0 && LokiPoe.Me.EnergyShieldPercent <= decayConfig.EnergyShieldEscapePercent) ||
                    (LokiPoe.Me.EnergyShieldMax > 0 && LokiPoe.Me.EnergyShieldPercent <= decayConfig.BlinkTriggerEsPercent) ||
                    (LokiPoe.Me.HealthPercent <= 55f && !hasHealthyEsBuffer);
                // Keep non-urgent lingering ground-effect evasion at >=3500ms and urgent explosions >=1200ms so casts aren't starved.
                long hazardCooldownMs = urgentExplosion ? 1200 : 3500;
                if (safeSpot != Vector2i.Zero && nowMs - _lastHazardEscapeMs >= hazardCooldownMs)
                {
                    _lastHazardEscapeMs = nowMs;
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
                            if (!(m.Distance <= settings.CombatRange || (m.Rarity == Rarity.Unique && m.Distance <= 95f)))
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
                // walls poke inward from the arena perimeter. Never stand still at the edge taking 300-dmg spear thrusts.
                if (string.Equals(LokiPoe.CurrentWorldArea?.Id, "G3_14", StringComparison.OrdinalIgnoreCase) &&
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
            int monstersRemForSkip = 999;
            if (isEndgameMap)
            {
                try { monstersRemForSkip = LokiPoe.InstanceInfo.MonstersRemaining; } catch { }
            }
            float normalStragglerMinDist = (isEndgameMap && monstersRemForSkip > 15 && LokiPoe.Me.HealthPercent >= 80f) ? 10f : 20f;
            if ((isEndgameMap || (settings.SkipIsolatedWhiteStragglersOnXpPace && IsOnOrAboveSafeXpCurve(out _, out _, out _))) &&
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

            if (settings.EnableKiting && (!isMeleeMartialBuild || forceAdaptiveEscape))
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
                else if ((primaryTarget.Rarity == Rarity.Unique ? primaryTarget : hostiles.Where(m => m.Rarity == Rarity.Unique && m.Distance <= 45f).OrderBy(m => m.Distance).FirstOrDefault()) is Monster activeBoss && activeBoss.Distance <= 45f)
                {
                    BossTacticalProfile profile = GetBossTacticalProfile(activeBoss.Name, activeBoss.Metadata, isEndgameMap);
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
                    bool isSlamTelegraph = !string.IsNullOrEmpty(bossSkill) &&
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
                         bossSkill.IndexOf("Cone", StringComparison.OrdinalIgnoreCase) >= 0);

                    if (isSlamTelegraph && nowMs - _lastKiteMs >= 1000)
                    {
                        Vector2i threatAnchor = bossAct.Destination != Vector2i.Zero ? bossAct.Destination : activeBoss.Position;
                        if (myPos.Distance(threatAnchor) <= 32f || activeBoss.Distance <= 42f)
                        {
                            Vector2i telegraphDodge = Vector2i.Zero;
                            bool foundSafe = false;
                            if (activeBoss.Name != null && activeBoss.Name.Contains("Yama", StringComparison.OrdinalIgnoreCase))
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
                                             telegraphDodge.Distance(activeBoss.Position) >= Math.Max(22f, activeBoss.Distance - 2f)) ||
                                            TryGetKitePosition(myPos, activeBoss.Position, 32, out telegraphDodge, null, sigilAnchorBoss);
                            }
                            if (foundSafe)
                            {
                                _lastKiteMs = nowMs;
                                _lastProactiveKiteMs = nowMs;
                                _lastBossOrbitMs = nowMs;
                                Log.InfoFormat("[ForbiddenRitesRoutine] Boss Telegraph Dodge ({0}) from '{1}' (dist={2:F1}, dest={3}) -> {4}",
                                    bossSkill, activeBoss.Name, activeBoss.Distance, threatAnchor, telegraphDodge);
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
                    float dangerDistance = (profile.PreferredOrbitRadius >= 20 ? 13f : 9f) + dangerJitter;
                    if (!bossHasProximal && !profile.DisableCloseBackKite && activeBoss.Distance <= dangerDistance &&
                        nowMs - _lastKiteMs >= 1600 && (_castsSinceLastKite > 0 || activeBoss.Distance <= 9f))
                    {
                        Vector2i dodgeSpot;
                        bool hasDodge = profile.LateralDodgeOnly
                            ? TryGetWigglePosition(myPos, activeBoss.Position, 24, out dodgeSpot, sigilAnchorBoss)
                            : TryGetKitePosition(myPos, activeBoss.Position, 28, out dodgeSpot, null, sigilAnchorBoss);

                        if (hasDodge)
                        {
                            _lastKiteMs = nowMs;
                            _lastProactiveKiteMs = nowMs;
                            _lastBossOrbitMs = nowMs;
                            Log.InfoFormat("[ForbiddenRitesRoutine] Emergency Boss Dodge Roll from '{0}' (dist={1:F1}, lateralOnly={2}) -> {3}",
                                activeBoss.Name, activeBoss.Distance, profile.LateralDodgeOnly, dodgeSpot);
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
                        float minKiteBoundary = Math.Max(18f, profile.PreferredOrbitRadius - 4f);
                        if (profile.PreferredOrbitRadius >= 20 && activeBoss.Distance < minKiteBoundary && nowMs - _lastProactiveKiteMs >= 700)
                        {
                            Vector2i backupSpot = Vector2i.Zero;
                            bool hasBackup = TryGetKitePosition(myPos, activeBoss.Position, profile.PreferredOrbitRadius, out backupSpot, null, sigilAnchorBoss) &&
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
                                    activeBoss.Name, activeBoss.Distance, minKiteBoundary, backupSpot);
                                if (PlayerMoverManager.Current != null && PlayerMoverManager.Current.MoveTowards(backupSpot))
                                {
                                    await Coroutine.Sleep(45);
                                    return LogicResult.Provided;
                                }
                            }
                        }

                        // Otherwise, execute smooth tangential orbiting at the boss's preferred tactical radius when focusing the boss
                        // For ranged profiles, do not orbit when already in the safe [minKiteBoundary..52f] casting band (avoid kite/orbit ping-pong).
                        bool alreadySafeRanged = profile.PreferredOrbitRadius >= 20 &&
                            activeBoss.Distance >= minKiteBoundary &&
                            activeBoss.Distance <= 52f;
                        long orbitCooldownMs = profile.ContinuousOrbit ? 750 : 850;
                        if (primaryTarget.Id == activeBoss.Id &&
                            !alreadySafeRanged &&
                            activeBoss.Distance >= minKiteBoundary - 2f &&
                            nowMs - Math.Max(_lastKiteMs, Math.Max(_lastBossOrbitMs, _lastProactiveKiteMs)) >= orbitCooldownMs &&
                            TryGetBossCirclingPosition(myPos, activeBoss.Position, profile.PreferredOrbitRadius, out Vector2i orbitSpot) &&
                            (!sigilAnchorBoss.HasValue || orbitSpot.Distance(sigilAnchorBoss.Value) <= 25f) &&
                            IsSafeFromBackCliffs(activeBoss, orbitSpot))
                        {
                            _lastBossOrbitMs = nowMs;
                            Log.DebugFormat("[ForbiddenRitesRoutine] Orbiting Unique Boss '{0}' (dist={1:F1}, radius={2}) -> {3}",
                                activeBoss.Name, activeBoss.Distance, profile.PreferredOrbitRadius, orbitSpot);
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
                        bool shouldEscapePack = (esDefensiveTrigger || effectiveHpPct <= 50f)
                            ? (closestHostile.Distance <= kiteDistThreshold || (forceAdaptiveEscape && closestHostile.Distance <= adaptiveRange))
                            : ((closestHostile.Rarity >= Rarity.Rare && closestHostile.Distance <= 14f) ||
                               (closestHostile.Distance <= 12f && closeHostileCount >= 2) ||
                               (allowNonEmergencyEscape && closestHostile.Distance <= 9f));
                        bool criticalHpImminent = isChaosInoculation ? esPct <= decayConfig.BlinkTriggerEsPercent : (!esShieldsLowLife && hpPct <= 35f);
                        bool canReKite = _castsSinceLastKite > 0 || ((criticalHpImminent || esBlinkOrDodgeTrigger) && closestHostile.Distance <= 12f && _consecutiveEscapes < 2);
                        bool hasActiveSigil = IsSigilOfPowerActiveNear(myPos, nowMs, out Vector2i activeSigilPos);
                        Vector2i? sigilAnchor = hasActiveSigil ? activeSigilPos : (Vector2i?)null;
                        bool didAdaptiveEscapeMove = false;
                        if (canReKite &&
                            shouldEscapePack &&
                            nowMs - _lastKiteMs >= 1500 &&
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
                            bool isTrueEmergency = _consecutiveEscapes < 2 &&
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
                                // Brief stutter-step retreat, then clear move keys and fall through to cast rotation (mutually exclusive with Lateral Wiggle in this tick).
                                await Coroutine.Sleep(130);
                                if (!IsInputSafe())
                                    return LogicResult.Unprovided;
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

                        // 3c. Lateral Wiggle Mode: dodge projectile volleys when taking >=3 hits in 2000ms or fighting >=2 enemies.
                        // Mutually exclusive with Adaptive Escape in the same tick so we never stack 130ms + 75ms movement sleeps.
                        // When standing inside an active Sigil of Power, stay inside the Sigil radius unless taking burst hits.
                        if (ShouldAllowLateralWiggleInTick(
                                didAdaptiveEscapeMove,
                                canReKite,
                                tookBurstHits,
                                hostiles.Count,
                                forceAdaptiveEscape,
                                nowMs,
                                _lastWiggleMs) &&
                            TryGetWigglePosition(myPos, primaryTarget.Position, 16, out Vector2i wiggleSpot, sigilAnchor) &&
                            (!hasActiveSigil || tookBurstHits || wiggleSpot.Distance(activeSigilPos) <= 24f))
                        {
                            _lastWiggleMs = nowMs;
                            _castsSinceLastKite = 0;
                            if (PlayerMoverManager.Current != null && PlayerMoverManager.Current.MoveTowards(wiggleSpot))
                            {
                                // Stutter-step laterally then fall through to cast rotation instead of starving DPS
                                await Coroutine.Sleep(75);
                                if (!IsInputSafe())
                                    return LogicResult.Unprovided;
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
                isOffNavmeshBoss = isTitanBoss || isTorGulBoss;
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

                if (!hasLos || primaryTarget.Distance > effectiveCastRange)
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
                slotSoulExtraction != -1 || slotProfaneRitual != -1 || slotBoneBlast != -1 ||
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
            // 8. Essence Drain + Contagion DoT Combo FIRST (before Despair / Dark Effigy / Unearth)
            // On solo targets or Unique Bosses, apply Essence Drain (8a) first for immediate single-target/totem DPS;
            // on multi-mob non-boss packs, apply Pack-Center Contagion (8c) -> Combo Essence Drain (8b) first!
            bool preferEdFirst = hostiles.Count == 1 || isUniqueBossNearby;
            bool bossHasEdAura = HasMonsterAura(primaryTarget, "essence_drain", "Essence Drain");
            if (preferEdFirst && slotEssenceDrain != -1 && primaryTarget.Rarity >= Rarity.Rare && primaryTarget.Distance <= effectiveCastRange &&
                !bossHasEdAura &&
                (!_essDrainAppliedAtMs.TryGetValue(primaryTarget.Id, out long bossEdMs) || nowMs - bossEdMs >= 2200))
            {
                bool edCastOk = isOffNavmeshBoss
                    ? await CastSkillOn(slotEssenceDrain, primaryTarget, true)
                    : await CastSkillAt(slotEssenceDrain, primaryTarget.Position, true);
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
                bool comboEdOk = isOffNavmeshBoss && comboTarget.Id == primaryTarget.Id
                    ? await CastSkillOn(slotEssenceDrain, comboTarget, true)
                    : await CastSkillAt(slotEssenceDrain, comboTarget.Position, true);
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
            bool skipSoloBossContagion = hostiles.Count == 1 && primaryTarget.Rarity == Rarity.Unique && bossHasEdAura;
            long contagionRecastCooldown = hasRareOrBoss ? 6000 : 2800;
            bool allowContagionCast = !skipSoloBossContagion &&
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
                    bool contOk = isOffNavmeshBoss && contagionCandidate.Id == primaryTarget.Id
                        ? await CastSkillOn(slotContagion, contagionCandidate, true)
                        : await CastSkillAt(slotContagion, contagionCandidate.Position, true);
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
            if (!preferEdFirst && slotEssenceDrain != -1 && primaryTarget.Rarity >= Rarity.Rare && primaryTarget.Distance <= effectiveCastRange &&
                !bossHasEdAura &&
                (!_essDrainAppliedAtMs.TryGetValue(primaryTarget.Id, out long packRareEdMs) || nowMs - packRareEdMs >= 2200))
            {
                if (await CastSkillAt(slotEssenceDrain, primaryTarget.Position, true))
                {
                    RecordOffensiveCast();
                    _essDrainAppliedAtMs[primaryTarget.Id] = nowMs;
                    Log.InfoFormat("[ForbiddenRitesRoutine] Rare Essence Drain DoT refresh -> '{0}'.", primaryTarget.Name);
                    return LogicResult.Provided;
                }
            }

            // 8e. Ensure primaryTarget gets initial Essence Drain if not yet dotted (unless already in 0-mana Cull range)
            bool inFreeCullRange = slotPowerSiphon != -1 && IsInCullRange(primaryTarget) &&
                                   (primaryTarget.Rarity >= Rarity.Magic || hostiles.Count == 1);
            long normEdCooldownMs = primaryTarget.Rarity >= Rarity.Rare ? 2200 : 3500;
            if (slotEssenceDrain != -1 &&
                !inFreeCullRange &&
                primaryTarget.Distance <= effectiveCastRange &&
                !bossHasEdAura &&
                (!_essDrainAppliedAtMs.TryGetValue(primaryTarget.Id, out long normEdMs) || nowMs - normEdMs >= normEdCooldownMs))
            {
                bool normEdOk = isOffNavmeshBoss
                    ? await CastSkillOn(slotEssenceDrain, primaryTarget, true)
                    : await CastSkillAt(slotEssenceDrain, primaryTarget.Position, true);
                if (normEdOk)
                {
                    RecordOffensiveCast();
                    _essDrainAppliedAtMs[primaryTarget.Id] = nowMs;
                    Log.InfoFormat("[ForbiddenRitesRoutine] Applied Essence Drain -> '{0}' ({1}).", primaryTarget.Name, primaryTarget.Rarity);
                    return LogicResult.Provided;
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
                    if (hasCluster && corpseClusterCount >= 1)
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
            bool isLargePackCurse = packNearTarget >= 5 &&
                                    packHasMagicOrHigher &&
                                    LokiPoe.Me.ManaPercent >= 65f &&
                                    !IsDeliriumFogSprintActive &&
                                    nowMs - _lastPackCurseMs >= 4000;
            bool shouldCurseTarget = primaryTarget.Rarity >= Rarity.Rare ||
                                     isLargePackCurse ||
                                     (!IsDeliriumFogSprintActive &&
                                      primaryTarget.Rarity >= Rarity.Magic && (isChaosResistant || isRegenOrEs));
            // When CurseLimit > 1 (e.g., Whispers of Doom), Blasphemy Temporal Chains must NEVER block Despair even though Temporal Chains is not on SkillBarHud.
            bool alreadyPrimaryCursed = (curseLimit > 1)
                ? HasMonsterAura(primaryTarget, "despair", "curse_chaos_weakness", "Despair", "enfeeble", "Enfeeble")
                : HasMonsterAura(primaryTarget, "despair", "curse_chaos_weakness", "enfeeble", "temporal_chains", "curse_temporal_chains", "Despair", "Enfeeble", "Temporal Chains", "TemporalChains");
            if (curseLimit >= 1 && settings.AutoCurseRaresAndBosses && slotDespair != -1 && shouldCurseTarget && !alreadyPrimaryCursed &&
                !(isHybridOrCi && esPct <= 10f && closestHostile != null && closestHostile.Distance <= 18f))
            {
                if (!_cursedAtMs.TryGetValue(primaryTarget.Id, out long cursedMs) || nowMs - cursedMs >= 7500)
                {
                    if (await CastSkillAt(slotDespair, primaryTarget.Position, true))
                    {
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
                primaryTarget.Distance <= effectiveCastRange &&
                !HasMonsterAura(primaryTarget, "temporal_chains", "curse_temporal_chains", "Temporal Chains", "TemporalChains"))
            {
                if (!_tempChainsCursedAtMs.TryGetValue(primaryTarget.Id, out long tcMs) || nowMs - tcMs >= 7500)
                {
                    if (await CastSkillAt(slotTemporalChains, primaryTarget.Position, true))
                    {
                        _tempChainsCursedAtMs[primaryTarget.Id] = nowMs;
                        Log.InfoFormat("[ForbiddenRitesRoutine] Cast Temporal Chains -> '{0}' ({1}).", primaryTarget.Name, primaryTarget.Rarity);
                        return LogicResult.Provided;
                    }
                }
            }

            // 10. Deploy Dark Effigy Totem AFTER >= 1 DoT is active: only on Rare/Unique/Ritual or dense non-beeline pack (>= 4 & Mana >= 55%)!
            bool isRitualActive = settings.SustainTotemsInRituals && LokiPoe.InstanceInfo.Ritual.IsRitualActive;
            bool isBossBeelineActive = IsBossBeelineOrSprintActive(hostiles, primaryTarget);
            bool hasEngageableRareOrBoss = primaryTarget.Rarity >= Rarity.Rare ||
                hostiles.Any(m => m != null && (m.Rarity == Rarity.Rare || (m.Rarity == Rarity.Unique && m.Distance <= 55f)));
            bool anyDotActive = (slotEssenceDrain == -1 && slotContagion == -1) ||
                hostiles.Any(m =>
                    HasMonsterAura(m, "essence_drain", "Essence Drain", "contagion", "Contagion") ||
                    (_essDrainAppliedAtMs.TryGetValue(m.Id, out long edAt) && nowMs - edAt < 4000) ||
                    (_contagionAppliedAtMs.TryGetValue(m.Id, out long ctAt) && nowMs - ctAt < 4000));
            int activeEffigyCount = 0;
            try
            {
                activeEffigyCount = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                    .Count(m => m != null && m.IsValid && !m.IsDead && m.Reaction == Reaction.Friendly &&
                                m.Distance <= 55f &&
                                ((m.Name ?? string.Empty).Contains("Effigy", StringComparison.OrdinalIgnoreCase) ||
                                 (m.Metadata ?? string.Empty).Contains("DarkEffigy", StringComparison.OrdinalIgnoreCase) ||
                                 (m.Metadata ?? string.Empty).Contains("Totem", StringComparison.OrdinalIgnoreCase)));
            }
            catch { }
            int totemCap = GetDarkEffigyTotemCap(slotDarkEffigy);
            int desiredEffigies = (totemCap >= 2 && (hasEngageableRareOrBoss || isRitualActive)) ? Math.Min(totemCap, 2) : 1;
            long effigyCooldown = activeEffigyCount >= desiredEffigies
                ? 9000
                : (activeEffigyCount > 0 ? 2200 : (isRitualActive ? 2500 : 4500));
            bool allowEffigyForPack = ShouldDeployDarkEffigyForPack(
                settings.AutoDeployDarkEffigy,
                hasEngageableRareOrBoss,
                isRitualActive,
                IsDeliriumFogSprintActive,
                isBossBeelineActive,
                decayConfig.BossBeelineSuppressNormalEffigy,
                hostiles.Count,
                LokiPoe.Me.ManaPercent);
            bool denseClosePack = closeHostileCount >= 4 && closestHostile != null && closestHostile.Distance <= 12f;
            if (slotDarkEffigy != -1 && allowEffigyForPack && anyDotActive && !isBossInSpawnDrWindow && !denseClosePack &&
                (hasEngageableRareOrBoss || isRitualActive || LokiPoe.Me.ManaPercent >= 55f) &&
                nowMs - _lastDarkEffigyMs >= effigyCooldown)
            {
                Vector2i totemPos = GetMidpoint(myPos, primaryTarget.Position);
                if (await CastSkillAt(slotDarkEffigy, totemPos, true))
                {
                    _lastDarkEffigyMs = nowMs;
                    Log.InfoFormat("[ForbiddenRitesRoutine] Deployed Dark Effigy totem near '{0}' (RitualSustain={1}).", primaryTarget.Name, isRitualActive);
                    return LogicResult.Provided;
                }
            }

            // 10b. Profane Ritual: inflicts strong Decay DoT & generates Power Charges (prefer usable corpse near target, or Rare/Unique)
            if (slotProfaneRitual != -1 &&
                (hasRareOrBoss || isDensePack) &&
                LokiPoe.Me.ManaPercent >= 30f &&
                nowMs - _lastProfaneRitualMs >= 4000)
            {
                Vector2i ritualPos = Vector2i.Zero;
                if (TryGetBestUnearthCorpseCluster(primaryTarget.Position, 28f, out Vector2i corpsePos, out _))
                {
                    ritualPos = corpsePos;
                }
                else if (primaryTarget.Rarity >= Rarity.Rare &&
                         !HasMonsterAura(primaryTarget, decayConfig.DecayAuraSubstrings.ToArray()) &&
                         primaryTarget.Distance <= effectiveCastRange)
                {
                    ritualPos = primaryTarget.Position;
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
            if (slotSoulExtraction != -1 && primaryTarget.Distance <= effectiveCastRange)
            {
                bool targetHasDecay = HasMonsterAura(primaryTarget, decayConfig.DecayAuraSubstrings.ToArray());
                bool targetHasEd = bossHasEdAura ||
                    (_essDrainAppliedAtMs.TryGetValue(primaryTarget.Id, out long edRecentMs) && nowMs - edRecentMs < 4000);
                long seElapsedMs = _soulExtractionBurstSw.IsRunning ? _soulExtractionBurstSw.ElapsedMilliseconds : 3500L;
                if (ShouldCastSoulExtraction(primaryTarget.Rarity, targetHasDecay, targetHasEd, seElapsedMs, 3500))
                {
                    bool seOk = isOffNavmeshBoss
                        ? await CastSkillOn(slotSoulExtraction, primaryTarget, true)
                        : await CastSkillAt(slotSoulExtraction, primaryTarget.Position, true);
                    if (seOk)
                    {
                        RecordOffensiveCast();
                        _soulExtractionBurstSw.Restart();
                        Log.InfoFormat("[ForbiddenRitesRoutine] Cast Soul Extraction (Decay burst) -> '{0}' ({1}).",
                            primaryTarget.Name, primaryTarget.Rarity);
                        return LogicResult.Provided;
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
                    bool shouldCastUnearth = (hasCluster && corpseClusterCount >= 1) ||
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
                bool fillerOk = isOffNavmeshBoss
                    ? await CastSkillOn(fillerSlot, primaryTarget, true)
                    : await CastSkillAt(fillerSlot, primaryTarget.Position, true);
                if (fillerOk)
                {
                    RecordOffensiveCast();
                    if (fillerSlot == slotSpark)
                        _lastSparkMs = nowMs;
                    else if (fillerSlot == slotEssenceDrain)
                        _essDrainAppliedAtMs[primaryTarget.Id] = nowMs;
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

        /// <summary>
        /// PoE2 Speedrun Safe XP Band: SafeMargin = 3 + (PlayerLevel / 16).
        /// Returns true when PlayerLevel >= AreaLevel - SafeMargin (100% XP efficiency or overleveled).
        /// </summary>
        public static bool IsOnOrAboveSafeXpCurve(out int playerLevel, out int areaLevel, out int safeMargin)
        {
            playerLevel = LokiPoe.Me?.Level ?? 1;
            areaLevel = LokiPoe.CurrentWorldArea?.MonsterLevel ?? playerLevel;
            safeMargin = 3 + (playerLevel / 16);
            return playerLevel >= areaLevel - safeMargin;
        }

        public static bool IsInCullRange(Monster m)
        {
            if (m == null) return false;
            float hp = m.HealthPercent;
            switch (m.Rarity)
            {
                case Rarity.Unique:
                    return hp <= 5.0f;
                case Rarity.Rare:
                    return hp <= 10.0f;
                case Rarity.Magic:
                    return hp <= 20.0f;
                case Rarity.Normal:
                default:
                    return hp <= 35.0f;
            }
        }

        public static double GetPriorityTargetBonus(string name, string metadata)
        {
            string n = name ?? string.Empty;
            string m = metadata ?? string.Empty;

            // ExiledBot2 v0.10.1: Prioritize River Hags before they summon lethal Drowning Orbs
            if (n.Contains("River Hag", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("RiverHag", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("WaterHag", StringComparison.OrdinalIgnoreCase))
            {
                return 45.0;
            }

            // ExiledBot2 v0.9.4f+ kill_raise_undead_first: Prioritize Necromancers & Undead Raisers over their summoned fodder
            if (n.Contains("Necromancer", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Necromancer", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("RaiseUndead", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Summoner", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("UndeadShaman", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Reviver", StringComparison.OrdinalIgnoreCase))
            {
                return 35.0;
            }

            // 1. Xyclucian, the Chimera / Uxmal Stone Pillars (Machinarium / Trial of Chaos):
            if (n.Contains("Stone Pillar", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Chimera Pillar", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("ChimeraPillar", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("MonumentPillar", StringComparison.OrdinalIgnoreCase))
            {
                return 80.0;
            }

            // 2. Hard DPS-Check Bosses (Lythara, the Wayward Spear & Mektul, the Forgemaster):
            if (n.Contains("Lythara", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Mektul", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("WaywardSpear", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Forgemaster", StringComparison.OrdinalIgnoreCase))
            {
                return 65.0;
            }

            // 3. Karui Totems (Diamora, Song of Death & Chief Zelmar Cage Totems):
            if (n.Contains("Karui Totem", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Cage Totem", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("KaruiTotem", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("CageTotem", StringComparison.OrdinalIgnoreCase))
            {
                return 60.0;
            }

            // 4. Executioner Minion waves (clear crossbow fire-trailers & melee blockers to feed Contagion/Unearth):
            if (m.Contains("ExecutionerMinion", StringComparison.OrdinalIgnoreCase))
            {
                return m.Contains("Crossbow", StringComparison.OrdinalIgnoreCase) ? 45.0 : 35.0;
            }

            // 5. Duo Boss Priority Targets (Iktab, the Deathlord before Ekbab; Isolde of the White Shroud before Heldra):
            if (n.Contains("Iktab", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Isolde", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Deathlord", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("WhiteShroud", StringComparison.OrdinalIgnoreCase))
            {
                return 40.0;
            }

            // 7. Devourer / Mud Burrow Flesh Larvae (kill before the Devourer consumes them to heal/enrage):
            if (n.Contains("Flesh Larva", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Larva", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("FleshLarva", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("DevourerLarva", StringComparison.OrdinalIgnoreCase))
            {
                return 25.0;
            }

            return 0.0;
        }

        public static BossTacticalProfile GetBossTacticalProfile(string name, string metadata, bool isMapArea = false)
        {
            string n = name ?? string.Empty;
            string m = metadata ?? string.Empty;

            if (n.Contains("Saphira", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Saphira", StringComparison.OrdinalIgnoreCase))
            {
                // Epitaph map boss: keep mid-range outside melee swipes (~32f) and sidestep ghostly/cold projectiles laterally.
                return new BossTacticalProfile(32, true, false, true);
            }

            // Lachlann of Endless Lament (Cemetery Boss):
            // Deadly melee sweep (<18f) and frontal tombstone slam creating chilled ground / cold degen pools.
            // Witch spellcasters must orbit at 30f with active lateral strafe and dodge rolls away (DisableCloseBackKite = false).
            if (n.Contains("Lachlann", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("BitterGuy", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Lachlann", StringComparison.OrdinalIgnoreCase))
            {
                return new BossTacticalProfile(30, false, false);
            }

            if (n.Contains("Geonor", StringComparison.OrdinalIgnoreCase))
            {
                return new BossTacticalProfile(30, false, false);
            }

            if (n.Contains("Zalmarath", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("TitanBoss", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("ColossusBoss", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("VaalColossus", StringComparison.OrdinalIgnoreCase))
            {
                // Act 2 Titan Grotto pit boss: keep ranged casting distance (~35f) on the safe platform and dodge beams/slams laterally.
                return new BossTacticalProfile(35, true, false);
            }

            if (n.Contains("Tor Gul", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("TorGul", StringComparison.OrdinalIgnoreCase))
            {
                // Act 2 Spires of Deshar pit/edge boss: keep ranged casting distance (~32f) and dodge/orbit laterally out of fire pools.
                return new BossTacticalProfile(32, true, false, true);
            }

            if (n.Contains("Siora", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("EzomyteReaperBoss", StringComparison.OrdinalIgnoreCase))
            {
                // Act 6 Interlude 1 Stones of Serle boss: Physical/Lightning/Chaos scythe flurry, Galvanic Reap lightning lines,
                // and Arena Darkness shroud (where one RuneRock Megalith glows as a safe light zone).
                // Keep 36f ranged orbit + lateral-only dodge to avoid melee flurry and radial lightning lines.
                return new BossTacticalProfile(36, true, false, true);
            }

            if (n.Contains("Azmadi", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Azmadi", StringComparison.OrdinalIgnoreCase))
            {
                // Act 6 Interlude 2 Qimah Reservoir boss: lethal Pure Physical Sword Rush, Boomerang Blade, Blade Waves & P2 Zarokh Mirages/Glyphs.
                // Continuous lateral orbit at 40f + lateral-only dodge (never roll backward into dash/boomerang trajectories).
                return new BossTacticalProfile(40, true, false, true);
            }

            if (n.Contains("Yama", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("YamaBoss", StringComparison.OrdinalIgnoreCase))
            {
                // Act 4 Halls of the Dead boss: Evasive Physical+Chaos ape with Soulrend DoT, Chaos Bolts, Slam AoEs, and Clone Premonition.
                // Hold safe 34f..52f casting band (ContinuousOrbit=false) so we only move on close-kite (<32f), telegraphs, ground hazards, or Apparition safe-zones.
                return new BossTacticalProfile(34, false, false, false);
            }

            if (n.Contains("Jamanra", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Jamanra", StringComparison.OrdinalIgnoreCase))
            {
                // Act 2 Dreadnought / Deshar Boss: lateral orbit (26f) around frontal thunder spears, lightning beams & P2 sword slams.
                return new BossTacticalProfile(26, true, false, true);
            }

            if (n.Contains("Queen of Filth", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Bloated Miller", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("QueenOfFilth", StringComparison.OrdinalIgnoreCase))
            {
                return new BossTacticalProfile(13, false, true);
            }

            if (n.Contains("Rathbreaker", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Rathbreaker", StringComparison.OrdinalIgnoreCase))
            {
                // Act 2 intro boss: linear Charge + Shockwave slam + cliff spearmen behind spawn.
                // Dodge laterally only (sidestep Charge) and keep orbit on the safe entry side away from back cliffs.
                return new BossTacticalProfile(22, true, false);
            }

            if (n.Contains("Rudja", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Rudja", StringComparison.OrdinalIgnoreCase))
            {
                // Act 2 Mawdun Mine boss: enclosed arena with Spinning Flamethrower + Oil Puddles + Grenade Arsenal (weak to Cold, Fire resistant).
                // Keep a compact 26u ContinuousOrbit so the bot keeps circling laterally out of grenades/oil/flamethrower.
                return new BossTacticalProfile(26, true, false, true);
            }

            if (n.Contains("Sigbert", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Godwin", StringComparison.OrdinalIgnoreCase))
            {
                // Interlude 1 Holten Church dual bosses: Cold/Fire ground AoEs (Frost Runes, Lava Waves) + partner consumption heal.
                // Circle church perimeter at 30f with lateral dodge and ContinuousOrbit.
                return new BossTacticalProfile(30, true, false, true);
            }

            if (n.Contains("Oswin", StringComparison.OrdinalIgnoreCase))
            {
                // Interlude 1 Wolvenhold boss (+2 Weapon-Set Skill Points): Cold/Physical slams, Ice Pillars, Ethereal Bell & Profane Flame stacks.
                // Stay at 36f ranged orbit with lateral dodge and ContinuousOrbit so Profane Flame stacks never build up.
                return new BossTacticalProfile(36, true, false, true);
            }

            if (n.Contains("Wulfric", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Elswyth", StringComparison.OrdinalIgnoreCase))
            {
                // Interlude 1 Holten Estate dual bosses: Physical melee sword combos + Fire/Chaos cones, runes & teleports.
                // Maintain 36f ContinuousOrbit + lateral dodge to kite Wulfric out of Elswyth's ground hazards.
                return new BossTacticalProfile(36, true, false, true);
            }

            if (n.Contains("Silverfist", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Silverfist", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("QuadrillaBoss", StringComparison.OrdinalIgnoreCase))
            {
                // Mighty Silverfist (Act 3 Jungle Ruins): lethal 940+ Phys pillar slam inside 20f; hold ranged 34f lateral orbit.
                return new BossTacticalProfile(34, true, false, true);
            }

            if (n.Contains("Abominable Yeti", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Rattlecage", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Crowbell", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Rattlecage", StringComparison.OrdinalIgnoreCase))
            {
                return new BossTacticalProfile(15, true, true);
            }

            if (n.Contains("Azarian", StringComparison.OrdinalIgnoreCase))
            {
                return new BossTacticalProfile(32, false, false);
            }

            if (n.Contains("Beira", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("The Executioner", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Ignagduk", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Ketzuli", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Draven", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Praetor", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Arbiter of Ash", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("GuillotineExecutioner", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("ArbiterOfAsh", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("PraetorBoss", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("BogWitch", StringComparison.OrdinalIgnoreCase))
            {
                return new BossTacticalProfile(32, false, false);
            }

            if (n.Contains("Zarokh", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Xesht", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Arbiter", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Trialmaster", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Kosis", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Omniphobia", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Aberration", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Atziri", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Xipocado", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Vessel of Kulemak", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Igrulog", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Tasgul", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Vandroth", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Medved", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Vorana", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Uhtred", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Styrn", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Pale Angel", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Skittermind", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Eater of Flesh", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Immured Fury", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Bodach", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Tangmazu", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Phyx", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Phya", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Vruun", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Queen in the Mists", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Raven Trickster", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("RavenTrickster", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Shackled Horror", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("ShackledHorror", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Sevira", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Sevira", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Conqueror", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Conqueror", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("CastleBoss", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("StrongholdBoss", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Commander", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Commander", StringComparison.OrdinalIgnoreCase))
            {
                // Endgame Atlas / Pinnacle / Expedition / Abyss / Temple / 1.0 Conquerors bosses:
                // Keep 34f ranged ContinuousOrbit + lateral-only dodge to stay clear of linear beams, slams & ground AoEs.
                return new BossTacticalProfile(34, true, false, true);
            }

            if (isMapArea)
                return new BossTacticalProfile(34, true, false, false);

            return new BossTacticalProfile(24, false, false);
        }

        public static bool TryGetRitualCurseDirective(IEnumerable<string> auraNames, out bool mustStandStill, out bool mustKeepMoving)
        {
            mustStandStill = false;
            mustKeepMoving = false;
            if (auraNames == null)
                return false;

            foreach (string raw in auraNames)
            {
                if (string.IsNullOrEmpty(raw))
                    continue;

                if (raw.Contains("ritual_meditation", StringComparison.OrdinalIgnoreCase) ||
                    raw.Contains("red_ritual", StringComparison.OrdinalIgnoreCase) ||
                    raw.Contains("ritual_stillness", StringComparison.OrdinalIgnoreCase) ||
                    raw.Contains("meditation_curse", StringComparison.OrdinalIgnoreCase))
                {
                    mustStandStill = true;
                    return true;
                }

                if (raw.Contains("ritual_dance", StringComparison.OrdinalIgnoreCase) ||
                    raw.Contains("purple_ritual", StringComparison.OrdinalIgnoreCase) ||
                    raw.Contains("ritual_movement", StringComparison.OrdinalIgnoreCase) ||
                    raw.Contains("dance_curse", StringComparison.OrdinalIgnoreCase))
                {
                    mustKeepMoving = true;
                    return true;
                }
            }

            return false;
        }

        public static bool TryGetSioraShiningMegalithSpot(Vector2i myPos, out Vector2i safeSpot)
        {
            safeSpot = Vector2i.Zero;
            try
            {
                if (!string.Equals(LokiPoe.CurrentWorldArea?.Id, "P1_2", StringComparison.OrdinalIgnoreCase))
                    return false;

                var siora = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                    .FirstOrDefault(m => m != null && m.IsValid && !m.IsDead &&
                                         (m.Name ?? string.Empty).Contains("Siora", StringComparison.OrdinalIgnoreCase));
                if (siora == null)
                    return false;

                bool inDarknessPhase = siora.IsHidden || HasMonsterAura(siora, "hidden_monster");
                NetworkObject shiningRock = null;
                bool sawActiveTwo = false;

                foreach (var o in LokiPoe.ObjectManager.Objects)
                {
                    if (o == null || !o.IsValid) continue;
                    string meta = o.Metadata ?? string.Empty;
                    if (!meta.Contains("RuneRock_", StringComparison.OrdinalIgnoreCase) ||
                        meta.EndsWith("_Source", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var sm = o.Components.StateMachineComponent;
                    if (sm == null) continue;
                    bool isActive1 = false;
                    bool isLightStrike = false;
                    foreach (var st in sm.StageStates)
                    {
                        if (st.Name == "active" && st.Value == 1) isActive1 = true;
                        else if (st.Name == "active" && st.Value == 2) sawActiveTwo = true;
                        else if (st.Name == "lightstrike" && st.Value > 0) isLightStrike = true;
                    }
                    if (isLightStrike || isActive1)
                        shiningRock = o;
                }

                if (shiningRock != null && (inDarknessPhase || sawActiveTwo))
                {
                    Vector2i walk = ExilePather.IsWalkable(shiningRock.Position)
                        ? shiningRock.Position
                        : ExilePather.FastWalkablePositionFor(shiningRock.Position, 35, true);
                    if (walk != Vector2i.Zero)
                    {
                        safeSpot = walk;
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        public static bool TryGetAsalaSandstormShieldAnchor(Vector2i myPos, out Vector2i shieldAnchor)
        {
            shieldAnchor = Vector2i.Zero;
            try
            {
                NetworkObject asala = LokiPoe.ObjectManager.GetObjectsByType<Npc>()
                    .FirstOrDefault(n => n != null && n.IsValid && n.Distance <= 80f &&
                                         ((n.Name != null && n.Name.Contains("Asala", StringComparison.OrdinalIgnoreCase)) ||
                                          (n.Metadata != null && n.Metadata.Contains("Asala", StringComparison.OrdinalIgnoreCase))));
                if (asala == null)
                {
                    asala = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                        .FirstOrDefault(m => m != null && m.IsValid && !m.IsDead && m.Reaction == Reaction.Friendly && m.Distance <= 80f &&
                                             ((m.Name != null && m.Name.Contains("Asala", StringComparison.OrdinalIgnoreCase)) ||
                                              (m.Metadata != null && m.Metadata.Contains("Asala", StringComparison.OrdinalIgnoreCase))));
                }
                if (asala == null)
                    return false;

                bool stormOrShieldActive = false;

                // 1. Player sandstorm debuff / aura
                var myAuras = LokiPoe.Me?.Auras;
                if (myAuras != null)
                {
                    foreach (var au in myAuras)
                    {
                        if (au == null) continue;
                        string s = (au.InternalName ?? string.Empty) + " " + (au.Name ?? string.Empty);
                        if (s.Contains("sandstorm", StringComparison.OrdinalIgnoreCase) ||
                            s.Contains("sand_storm", StringComparison.OrdinalIgnoreCase))
                        {
                            stormOrShieldActive = true;
                            break;
                        }
                    }
                }

                // 2. Asala sandstorm-specific barrier aura (avoid generic "shield" false positives)
                if (!stormOrShieldActive && asala is Actor asalaActor && asalaActor.Auras != null)
                {
                    foreach (var au in asalaActor.Auras)
                    {
                        if (au == null) continue;
                        string s = (au.InternalName ?? string.Empty) + " " + (au.Name ?? string.Empty);
                        if (s.Contains("sandstorm", StringComparison.OrdinalIgnoreCase) ||
                            s.Contains("sand_storm", StringComparison.OrdinalIgnoreCase) ||
                            s.Contains("asala_barrier", StringComparison.OrdinalIgnoreCase) ||
                            s.Contains("asala_shield", StringComparison.OrdinalIgnoreCase))
                        {
                            stormOrShieldActive = true;
                            break;
                        }
                    }
                }

                // 3. Nearby sandstorm object/effect near Asala
                if (!stormOrShieldActive)
                {
                    stormOrShieldActive = LokiPoe.ObjectManager.Objects.Any(o =>
                        o != null && o.IsValid && o.Id != asala.Id && o.Position.Distance(asala.Position) <= 25f &&
                        o.Metadata != null &&
                        (o.Metadata.Contains("sandstorm", StringComparison.OrdinalIgnoreCase) ||
                         o.Metadata.Contains("sand_storm", StringComparison.OrdinalIgnoreCase)));
                }

                // 4. Engaged Jamanra (already damaged) untargetable/invulnerable during storm phase
                if (!stormOrShieldActive)
                {
                    stormOrShieldActive = LokiPoe.ObjectManager.GetObjectsByType<Monster>().Any(m =>
                        m != null && m.IsValid && !m.IsDead && m.Rarity == Rarity.Unique && m.Distance <= 120f &&
                        m.Health > 0 && m.Health < m.MaxHealth &&
                        ((m.Name != null && m.Name.Contains("Jamanra", StringComparison.OrdinalIgnoreCase)) ||
                         (m.Metadata != null && (m.Metadata.Contains("Jamanra", StringComparison.OrdinalIgnoreCase) ||
                                                 m.Metadata.Contains("PerennialKing", StringComparison.OrdinalIgnoreCase)))) &&
                        (!m.IsTargetable || IsDamageImmune(m)));
                }

                if (!stormOrShieldActive)
                    return false;

                Vector2i walkable = ExilePather.FastWalkablePositionFor(asala.Position, 8, true);
                shieldAnchor = walkable != Vector2i.Zero ? walkable : asala.Position;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool TryGetActiveRitualCurseDirective(out bool mustStandStill, out bool mustKeepMoving)
        {
            mustStandStill = false;
            mustKeepMoving = false;
            try
            {
                var auras = LokiPoe.Me?.Auras;
                if (auras == null)
                    return false;

                var names = auras
                    .Where(a => a != null)
                    .SelectMany(a => new[] { a.InternalName, a.Name });
                return TryGetRitualCurseDirective(names, out mustStandStill, out mustKeepMoving);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// ParogDev/WhatsAnAzmeriWisp (WispClassifier.cs &amp; empower-stats.json):
        /// Evaluates Spirit-Possessed ("SpiritPossessed*", "SpiritOfThe*Possessed", buff "tormented_spirit_power")
        /// and Spirit-Touched ("SpiritTouched*", "SpiritOfThe*Touched", stat "TouchedByPrimalSpirit") monsters
        /// so empowered Rares/Uniques and touched packs along an Azmeri Wisp's trail receive high priority.
        /// </summary>
        public static double GetAzmeriSpiritBonusFromModsAndBuffs(IEnumerable<string> mods, IEnumerable<string> buffs)
        {
            double bonus = 0.0;
            bool isPossessed = false;
            bool isTouched = false;
            int powerStacks = 0;

            if (mods != null)
            {
                foreach (string rawMod in mods)
                {
                    if (string.IsNullOrEmpty(rawMod))
                        continue;

                    if (rawMod.StartsWith("SpiritPossessed", StringComparison.OrdinalIgnoreCase) ||
                        (rawMod.StartsWith("SpiritOfThe", StringComparison.OrdinalIgnoreCase) && rawMod.EndsWith("Possessed", StringComparison.OrdinalIgnoreCase)))
                    {
                        isPossessed = true;
                        // Primal / Vivid / Wild tier bonus
                        if (rawMod.Contains("Primal", StringComparison.OrdinalIgnoreCase) ||
                            rawMod.Contains("Vivid", StringComparison.OrdinalIgnoreCase) ||
                            rawMod.Contains("Wild", StringComparison.OrdinalIgnoreCase))
                        {
                            bonus += 15.0;
                        }
                    }
                    else if (rawMod.StartsWith("SpiritTouched", StringComparison.OrdinalIgnoreCase) ||
                             (rawMod.StartsWith("SpiritOfThe", StringComparison.OrdinalIgnoreCase) && rawMod.EndsWith("Touched", StringComparison.OrdinalIgnoreCase)))
                    {
                        isTouched = true;
                    }
                }
            }

            if (buffs != null)
            {
                foreach (string rawBuff in buffs)
                {
                    if (string.IsNullOrEmpty(rawBuff))
                        continue;

                    if (rawBuff.Contains("tormented_spirit_power", StringComparison.OrdinalIgnoreCase))
                    {
                        isPossessed = true;
                        powerStacks++;
                    }
                    else if (rawBuff.Contains("spirit_touched", StringComparison.OrdinalIgnoreCase) ||
                             rawBuff.Contains("azmeri_touched", StringComparison.OrdinalIgnoreCase))
                    {
                        isTouched = true;
                    }
                }
            }

            if (isPossessed)
                bonus += 45.0 + Math.Min(powerStacks * 10.0, 50.0);
            else if (isTouched)
                bonus += 25.0;

            return bonus;
        }

        private static bool HasMonsterAura(Monster m, params string[] tokens)
        {
            if (m == null || tokens == null || tokens.Length == 0) return false;
            try
            {
                var auras = m.Auras;
                if (auras == null) return false;
                foreach (var au in auras)
                {
                    if (au == null) continue;
                    string internalName = au.InternalName ?? string.Empty;
                    string name = au.Name ?? string.Empty;
                    foreach (var t in tokens)
                    {
                        if (string.IsNullOrEmpty(t)) continue;
                        if (internalName.Contains(t, StringComparison.OrdinalIgnoreCase) ||
                            name.Contains(t, StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        private static bool HasMonsterAffix(Monster m, params string[] tokens)
        {
            if (m == null || tokens == null || tokens.Length == 0) return false;
            try
            {
                var affixes = m.Components?.ObjectMagicPropertiesComponent?.Affixes;
                if (affixes == null) return false;
                foreach (var af in affixes)
                {
                    if (af == null) continue;
                    string internalName = af.InternalName ?? string.Empty;
                    string displayName = af.DisplayName ?? string.Empty;
                    foreach (var t in tokens)
                    {
                        if (string.IsNullOrEmpty(t)) continue;
                        if (internalName.Contains(t, StringComparison.OrdinalIgnoreCase) ||
                            displayName.Contains(t, StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        private static uint _wispTetherAreaHash;
        private static int _latchedWispId;
        private static Vector2i _lastLatchedWispPos = Vector2i.Zero;
        private static string _lastLatchedWispName = string.Empty;
        private static bool _lastLatchedWispActivated;
        private static bool _lastHasLiveMobsNearWisp;
        private static long _wispDespawnedLatchUntilMs;
        private static readonly Stopwatch _wispTetherScanSw = Stopwatch.StartNew();
        private static long _lastWispScanMs = -500L;

        /// <summary>
        /// Exact 3-way Azmeri Wisp classification across ALL PoE2 animals &amp; tiers (Wild, Vivid, Primal, Sacred):
        /// Escorts free-roaming Wisps ("TormentedSpiritofthe*", "TormentedSpirits/TormentedSpirit*", "SacredWisp"),
        /// while strictly rejecting riding possession daemons ("PossesedDaemon"/"PossessedDaemon") AND summoned
        /// spirit-animal projections ("TormentedSpirits/Spiritofthe*" without "TormentedSpirit").
        /// </summary>
        public static bool IsRoamingAzmeriWispMetadata(string metadata, string name = "")
        {
            string meta = metadata ?? string.Empty;
            string n = name ?? string.Empty;

            if (meta.Contains("PossesedDaemon", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("PossessedDaemon", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (meta.Contains("TormentedSpiritofthe", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("TormentedSpirits/TormentedSpirit", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("SacredWisp", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // Reject summoned spirit-animal projections ("TormentedSpirits/Spiritofthe<Animal>" with no "TormentedSpirit")
            if (meta.Contains("Spiritofthe", StringComparison.OrdinalIgnoreCase))
                return false;

            return n.Contains("Azmeri Spirit", StringComparison.OrdinalIgnoreCase) ||
                   n.Contains("Sacred Wisp", StringComparison.OrdinalIgnoreCase) ||
                   (n.StartsWith("Spirit of the ", StringComparison.OrdinalIgnoreCase) &&
                    meta.Contains("TormentedSpirit", StringComparison.OrdinalIgnoreCase));
        }

        public static bool IsActivatedAzmeriWisp(NetworkObject wispObj)
        {
            if (wispObj == null)
                return false;
            try
            {
                if (wispObj is Actor ac && ac.Auras != null)
                {
                    foreach (var au in ac.Auras)
                    {
                        if (au != null &&
                            string.Equals(au.InternalName, "spirit_boost_tracker_buff", StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        public static bool IsMonsterSpiritPossessed(Monster m)
        {
            if (m == null)
                return false;
            return HasMonsterAffix(m, "SpiritPossessed", "Possessed") ||
                   HasMonsterAura(m, "tormented_spirit_power", "spirit_possessed");
        }

        public static bool IsMonsterSpiritTouched(Monster m)
        {
            if (m == null)
                return false;
            try
            {
                if (HasMonsterAffix(m, "SpiritTouched", "Touched") ||
                    HasMonsterAura(m, "spirit_touched", "azmeri_touched", "tormented", "azmeri"))
                {
                    return true;
                }
                if (m.Stats != null)
                {
                    foreach (var kv in m.Stats)
                    {
                        if (kv.Value > 0 &&
                            kv.Key.ToString().Contains("TouchedByPrimalSpirit", StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        /// <summary>
        /// Real-time sticky Azmeri Wisp tether (120f initial detection -> 220f latched tracking while valid).
        /// Refreshed on demand (100ms cache) so CombatTask, ForbiddenRitesRoutine, EndgameMapTask, LootAndInteractTask,
        /// and ZoneExplorerTask all share live tether coordinates even during multi-second combat loops.
        /// </summary>
        public static bool RefreshAndGetActiveAzmeriWispTether(
            out Vector2i wispPos,
            out string wispName,
            out bool isActivated,
            out bool hasLiveMobsNearWisp)
        {
            wispPos = Vector2i.Zero;
            wispName = string.Empty;
            isActivated = false;
            hasLiveMobsNearWisp = false;

            try
            {
                if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.CurrentWorldArea == null ||
                    LokiPoe.CurrentWorldArea.IsTown || LokiPoe.CurrentWorldArea.IsHideoutArea)
                {
                    _latchedWispId = 0;
                    _lastLatchedWispPos = Vector2i.Zero;
                    return false;
                }

                uint curHash = LokiPoe.LocalData.AreaHash;
                if (curHash != _wispTetherAreaHash)
                {
                    _wispTetherAreaHash = curHash;
                    _latchedWispId = 0;
                    _lastLatchedWispPos = Vector2i.Zero;
                    _lastLatchedWispName = string.Empty;
                    _lastLatchedWispActivated = false;
                    _lastHasLiveMobsNearWisp = false;
                    _wispDespawnedLatchUntilMs = 0;
                    _lastWispScanMs = -500L;
                }

                long nowMs = _wispTetherScanSw.ElapsedMilliseconds;
                if (nowMs - _lastWispScanMs < 100 && _lastLatchedWispPos != Vector2i.Zero)
                {
                    wispPos = _lastLatchedWispPos;
                    wispName = _lastLatchedWispName;
                    isActivated = _lastLatchedWispActivated;
                    hasLiveMobsNearWisp = _lastHasLiveMobsNearWisp;
                    return true;
                }
                _lastWispScanMs = nowMs;

                Vector2i myPos = LokiPoe.MyPosition;
                NetworkObject activeWisp = null;

                if (_latchedWispId != 0)
                {
                    var byId = LokiPoe.ObjectManager.GetObjectById(_latchedWispId);
                    if (byId != null && byId.IsValid && byId.Distance <= 220f &&
                        IsRoamingAzmeriWispMetadata(byId.Metadata, byId.Name))
                    {
                        activeWisp = byId;
                    }
                }

                if (activeWisp == null)
                {
                    float bestDist = float.MaxValue;
                    foreach (var o in LokiPoe.ObjectManager.Objects)
                    {
                        try
                        {
                            if (o == null || !o.IsValid)
                                continue;
                            float d = o.Distance;
                            if (d > 120f || d >= bestDist)
                                continue;
                            if (!IsRoamingAzmeriWispMetadata(o.Metadata, o.Name))
                                continue;
                            bestDist = d;
                            activeWisp = o;
                        }
                        catch { }
                    }
                }

                if (activeWisp != null)
                {
                    bool activatedNow = IsActivatedAzmeriWisp(activeWisp);
                    if (activeWisp.Distance <= 75f || activatedNow || _latchedWispId == activeWisp.Id)
                    {
                        _latchedWispId = activeWisp.Id;
                        _wispDespawnedLatchUntilMs = nowMs + 4000L;
                    }

                    _lastLatchedWispPos = activeWisp.Position;
                    _lastLatchedWispName = !string.IsNullOrWhiteSpace(activeWisp.Name)
                        ? activeWisp.Name
                        : Path.GetFileNameWithoutExtension(activeWisp.Metadata ?? "AzmeriWisp");
                    _lastLatchedWispActivated = activatedNow;
                }
                else if (_latchedWispId != 0 && _lastLatchedWispPos != Vector2i.Zero)
                {
                    bool possessedHostNearby = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                        .Any(m => m != null && m.IsValid && !m.IsDead && m.IsHostile && m.Distance <= 95f && IsMonsterSpiritPossessed(m));
                    if (possessedHostNearby || myPos.Distance(_lastLatchedWispPos) <= 15f || nowMs >= _wispDespawnedLatchUntilMs)
                    {
                        _latchedWispId = 0;
                        _lastLatchedWispPos = Vector2i.Zero;
                        _lastLatchedWispName = string.Empty;
                        _lastLatchedWispActivated = false;
                        _lastHasLiveMobsNearWisp = false;
                        return false;
                    }
                }
                else
                {
                    _lastLatchedWispPos = Vector2i.Zero;
                    return false;
                }

                bool liveMobsNear = false;
                foreach (var m in LokiPoe.ObjectManager.GetObjectsByType<Monster>())
                {
                    try
                    {
                        if (m != null && m.IsValid && m.IsAliveHostile && m.IsTargetable &&
                            !m.IsHidden && !m.IsImprisoned &&
                            !IsIgnoredDaemonEntity(m) && !IsDamageImmune(m) &&
                            m.Position.Distance(_lastLatchedWispPos) <= 40f)
                        {
                            liveMobsNear = true;
                            break;
                        }
                    }
                    catch { }
                }

                _lastHasLiveMobsNearWisp = liveMobsNear;
                wispPos = _lastLatchedWispPos;
                wispName = _lastLatchedWispName;
                isActivated = _lastLatchedWispActivated;
                hasLiveMobsNearWisp = liveMobsNear;
                return wispPos != Vector2i.Zero;
            }
            catch
            {
                return false;
            }
        }

        public static double GetAzmeriSpiritEmpowermentBonus(Monster m)
        {
            if (m == null) return 0.0;
            try
            {
                var modStrings = new List<string>();
                var affixes = m.Components?.ObjectMagicPropertiesComponent?.Affixes;
                if (affixes != null)
                {
                    foreach (var af in affixes)
                    {
                        if (af == null) continue;
                        if (!string.IsNullOrEmpty(af.InternalName)) modStrings.Add(af.InternalName);
                        if (!string.IsNullOrEmpty(af.DisplayName)) modStrings.Add(af.DisplayName);
                    }
                }

                var buffStrings = new List<string>();
                var auras = m.Auras;
                if (auras != null)
                {
                    foreach (var au in auras)
                    {
                        if (au == null) continue;
                        if (!string.IsNullOrEmpty(au.InternalName)) buffStrings.Add(au.InternalName);
                        if (!string.IsNullOrEmpty(au.Name)) buffStrings.Add(au.Name);
                    }
                }

                double bonus = GetAzmeriSpiritBonusFromModsAndBuffs(modStrings, buffStrings);
                if (bonus <= 0.0 && IsMonsterSpiritTouched(m))
                    bonus += 35.0;

                // Trail-empowerment priority: while an Azmeri Wisp is actively roaming, boost monsters within <= 40f of the Wisp
                // (and extra boost on SpiritTouched packs) so killing touched packs multiplies final Possession stacks & Talisman rewards!
                if (RefreshAndGetActiveAzmeriWispTether(out Vector2i activeWispPos, out _, out _, out _))
                {
                    if (m.Position.Distance(activeWispPos) <= 40f)
                        bonus += 45.0;
                    if (IsMonsterSpiritTouched(m))
                        bonus += 25.0;
                }

                return bonus;
            }
            catch
            {
                return 0.0;
            }
        }

        private static double ScoreTarget(Monster m)
        {
            double score = 100.0 - m.Distance;
            if (m.Rarity == Rarity.Unique) score += 45.0;
            else if (m.Rarity == Rarity.Rare) score += 30.0;
            else if (m.Rarity == Rarity.Magic) score += 12.0;

            score += GetPriorityTargetBonus(m.Name, m.Metadata);
            score += GetAzmeriSpiritEmpowermentBonus(m);

            if (m.Rarity >= Rarity.Magic && m.Distance <= ForbiddenRitesRoutineSettings.Instance.MaxCastRange)
            {
                if (HasMonsterAffix(m, "Mana Siphoner", "mana_siphon") || HasMonsterAura(m, "mana_siphon"))
                    score += 35.0;
                if (HasMonsterAffix(m, "Hasted", "Swift", "of Fervor", "Temporal Bubble", "temporal_bubble", "Revives Minions", "revives_minions"))
                    score += 20.0;
            }
            if (m.Rarity >= Rarity.Magic && m.Distance > 20f &&
                (HasMonsterAffix(m, "proximal", "proximity") || HasMonsterAura(m, "proximal", "proximity")))
            {
                score -= 15.0;
            }

            // PoE2 Rarity-Scaled Culling Strike Thresholds: Normal=35%, Magic=20%, Rare=10%, Unique=5%
            if (IsInCullRange(m))
                score += 55.0;
            else if (m.HealthPercent < 50f)
                score += 15.0;

            return score;
        }

        private static int GetDarkEffigyTotemCap(int slotDarkEffigy)
        {
            int cap = 1;
            try
            {
                if (!LokiPoe.IsInGame || LokiPoe.Me == null)
                    return cap;

                Skill effigySkill = slotDarkEffigy >= 1 && slotDarkEffigy <= 13
                    ? LokiPoe.InGameState.SkillBarHud.Slot(slotDarkEffigy)
                    : null;

                if (Enum.TryParse<StatTypeGGG>("NumberOfTotemsAllowed", true, out var totemsAllowedStat))
                {
                    int skillCap = effigySkill?.GetStat(totemsAllowedStat) ?? 0;
                    int playerCap = LokiPoe.Me.GetStat(totemsAllowedStat);
                    cap = Math.Max(cap, Math.Max(skillCap, playerCap));
                }

                if (Enum.TryParse<StatTypeGGG>("BaseNumberOfTotemsAllowed", true, out var baseTotemsStat))
                {
                    int baseVal = Math.Max(effigySkill?.GetStat(baseTotemsStat) ?? 0, LokiPoe.Me.GetStat(baseTotemsStat));
                    int addVal = 0;
                    if (Enum.TryParse<StatTypeGGG>("NumberOfAdditionalTotemsAllowed", true, out var addTotemsStat))
                        addVal = Math.Max(effigySkill?.GetStat(addTotemsStat) ?? 0, LokiPoe.Me.GetStat(addTotemsStat));
                    if (baseVal > 0)
                        cap = Math.Max(cap, baseVal + Math.Max(0, addVal));
                }
            }
            catch { }
            return cap;
        }

        private static int FindUsableSkillSlot(params string[] skillNames)
        {
            if (skillNames == null || skillNames.Length == 0)
                return -1;

            try
            {
                if (!LokiPoe.IsInGame || LokiPoe.CurrentWorldArea == null || LokiPoe.InGameState.SkillBarHud.Skills == null ||
                    LokiPoe.CurrentWorldArea.IsTown || LokiPoe.CurrentWorldArea.IsHideoutArea)
                    return -1;
            }
            catch (InvalidDataException)
            {
                return -1;
            }

            // 1. Primary check: outer loop over wanted aliases so priority order (e.g. Despair before Enfeeble, Chaos Bolt before Attack) is preserved!
            foreach (string wanted in skillNames)
            {
                if (string.IsNullOrEmpty(wanted))
                    continue;

                for (int slot = 1; slot <= 13; slot++)
                {
                    try
                    {
                        Skill s = LokiPoe.InGameState.SkillBarHud.Slot(slot);
                        if (s == null || !s.CanUse())
                            continue;

                        string name = s.Name ?? string.Empty;
                        string internalName = s.InternalName ?? string.Empty;
                        if (name.Contains(wanted, StringComparison.OrdinalIgnoreCase) ||
                            internalName.Contains(wanted, StringComparison.OrdinalIgnoreCase))
                            return slot;
                    }
                    catch (InvalidDataException) { }
                }
            }

            // 2. Fallback: inspect SkillBarHud.Skills ONLY if confirmed on SkillBarHud.Slot(slot)
            List<Skill> activeSkills = null;
            try
            {
                activeSkills = LokiPoe.InGameState.SkillBarHud.Skills?.ToList();
            }
            catch (InvalidDataException) { }

            if (activeSkills != null)
            {
                foreach (string wanted in skillNames)
                {
                    if (string.IsNullOrEmpty(wanted))
                        continue;

                    foreach (var sk in activeSkills)
                    {
                        try
                        {
                            if (sk == null || !sk.CanUse())
                                continue;

                            string name = sk.Name ?? string.Empty;
                            string internalName = sk.InternalName ?? string.Empty;
                            if (name.Contains(wanted, StringComparison.OrdinalIgnoreCase) ||
                                internalName.Contains(wanted, StringComparison.OrdinalIgnoreCase))
                            {
                                int candidateSlot = (sk.Slot > 0 && sk.Slot <= 13)
                                    ? sk.Slot
                                    : (sk.Slots != null ? sk.Slots.FirstOrDefault(sl => sl > 0 && sl <= 13) : 0);
                                if (candidateSlot > 0 && candidateSlot <= 13)
                                {
                                    Skill barSlot = LokiPoe.InGameState.SkillBarHud.Slot(candidateSlot);
                                    if (barSlot != null && barSlot.CanUse())
                                    {
                                        string bName = barSlot.Name ?? string.Empty;
                                        string bInternal = barSlot.InternalName ?? string.Empty;
                                        if (bName.Contains(wanted, StringComparison.OrdinalIgnoreCase) ||
                                            bInternal.Contains(wanted, StringComparison.OrdinalIgnoreCase))
                                        {
                                            return candidateSlot;
                                        }
                                    }
                                }
                            }
                        }
                        catch (InvalidDataException) { }
                    }
                }
            }

            return -1;
        }

        public static bool ShouldAllowLateralWiggleInTick(
            bool didAdaptiveEscapeMove,
            bool canReKite,
            bool tookBurstHits,
            int hostileCount,
            bool forceAdaptiveEscape,
            long nowMs,
            long lastWiggleMs,
            long wiggleCooldownMs = 2400)
        {
            if (didAdaptiveEscapeMove)
                return false;
            if (!canReKite || forceAdaptiveEscape)
                return false;
            if (!tookBurstHits && hostileCount < 2)
                return false;
            return nowMs - lastWiggleMs >= wiggleCooldownMs;
        }

        public static bool ShouldPerformWeaponSet2Return(
            bool autoReturnToWeaponSet1,
            int preCastWeaponSet,
            int postCastWeaponSet,
            long elapsedSinceLastReturnMs,
            long cooldownMs = 1000,
            bool hasPendingReturn = false)
        {
            if (!autoReturnToWeaponSet1 || postCastWeaponSet != 2)
                return false;
            // Only wait/return when this cast swapped 1 -> 2 OR a previous 1 -> 2 swap had its return deferred by cooldown.
            if (preCastWeaponSet == 2 && !hasPendingReturn)
                return false;
            return elapsedSinceLastReturnMs >= cooldownMs;
        }

        public static int ComputeWeaponSet2PostCastDelayMs(double castTimeMs, float healthPercent)
        {
            if (healthPercent < 65f)
                return 0;
            int set2SwapWaitMs = (castTimeMs > 0 && castTimeMs < 5000)
                ? Math.Max(55, (int)Math.Ceiling(castTimeMs) + 35)
                : 285;
            return set2SwapWaitMs > 55 ? Math.Min(set2SwapWaitMs - 55, 140) : 0;
        }

        private static bool CanUseSkillSlotWithManaCheck(int slot)
        {
            if (slot < 1 || slot > 13 || !IsInputSafe())
                return false;
            try
            {
                Skill sk = LokiPoe.InGameState.SkillBarHud.Slot(slot);
                if (sk == null || !sk.CanUse())
                    return false;
                if (sk.Cost > 0 &&
                    sk.CostType.ToString().Equals("Mana", StringComparison.OrdinalIgnoreCase) &&
                    LokiPoe.Me.Mana < sk.Cost)
                {
                    return false;
                }
                return true;
            }
            catch (InvalidDataException)
            {
                return false;
            }
            catch
            {
                return false;
            }
        }

        private async Task<LogicResult> ExecuteGenericBuildRotationAsync(
            GenericBuildRotationPlan plan,
            Monster primaryTarget,
            IReadOnlyList<Monster> hostiles,
            Vector2i myPos,
            long nowMs,
            ForbiddenRitesRoutineSettings settings,
            bool isOffNavmeshBoss,
            bool allowMoveCloser = true,
            bool hasLineOfSight = true)
        {
            if (primaryTarget == null || !IsInputSafe())
                return LogicResult.Unprovided;

            var boundSnapshots = new List<BoundSkillSnapshot>();
            var moveSkill = LokiPoe.InGameState.SkillBarHud.LastBoundMoveSkill;
            int moveSlot = (moveSkill?.Slots != null && moveSkill.Slots.Any()) ? moveSkill.Slots.Last() : -1;

            for (int slot = 1; slot <= 13; slot++)
            {
                if (slot == moveSlot)
                    continue;
                try
                {
                    Skill sk = LokiPoe.InGameState.SkillBarHud.Slot(slot);
                    if (sk == null || !sk.CanUse())
                        continue;

                    string name = sk.Name ?? string.Empty;
                    string internalName = sk.InternalName ?? string.Empty;
                    if (name.Contains("Move", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("Portal", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("Dodge", StringComparison.OrdinalIgnoreCase) ||
                        internalName.Contains("DodgeRoll", StringComparison.OrdinalIgnoreCase) ||
                        internalName.Contains("Interaction", StringComparison.OrdinalIgnoreCase) ||
                        internalName.Contains("DoNothing", StringComparison.OrdinalIgnoreCase))
                        continue;

                    bool nonOffensive = sk.IsAurifiedCurse || sk.IsConsideredAura || sk.IsManaReserving ||
                                        name.Contains("Convalescence", StringComparison.OrdinalIgnoreCase) ||
                                        name.Contains("Blink", StringComparison.OrdinalIgnoreCase);

                    bool isAmmo = name.Contains("Rounds", StringComparison.OrdinalIgnoreCase) ||
                                  name.Contains("Bolts", StringComparison.OrdinalIgnoreCase) ||
                                  name.Contains("Shards", StringComparison.OrdinalIgnoreCase) ||
                                  name.Contains("Reload", StringComparison.OrdinalIgnoreCase) ||
                                  internalName.Contains("CrossbowReload", StringComparison.OrdinalIgnoreCase);

                    int manaCost = 0;
                    try
                    {
                        if (sk.Cost > 0 && sk.CostType.ToString().Equals("Mana", StringComparison.OrdinalIgnoreCase))
                            manaCost = sk.Cost;
                    }
                    catch { }

                    boundSnapshots.Add(new BoundSkillSnapshot
                    {
                        Slot = slot,
                        Name = name,
                        InternalName = internalName,
                        CanUse = true,
                        IsOffensive = !nonOffensive && slot <= 8,
                        IsCrossbowAmmo = isAmmo,
                        RequiresWeaponSwap = sk.WeaponSet == 2,
                        ManaCost = manaCost
                    });
                }
                catch (InvalidDataException) { }
            }

            var activeBuffs = new List<string>();
            try
            {
                var auras = LokiPoe.Me?.Auras;
                if (auras != null)
                {
                    foreach (var au in auras)
                    {
                        if (au == null) continue;
                        if (!string.IsNullOrWhiteSpace(au.InternalName)) activeBuffs.Add(au.InternalName);
                        if (!string.IsNullOrWhiteSpace(au.Name)) activeBuffs.Add(au.Name);
                    }
                }
            }
            catch { }

            float esPct = LokiPoe.Me.EnergyShieldMax > 0 ? LokiPoe.Me.EnergyShieldPercent : 100f;
            var ctx = new GenericRotationContext
            {
                CombatStyle = plan?.CombatStyle ?? CombatStyle.Auto,
                TargetDistance = primaryTarget.Distance,
                TargetIsRareOrUnique = primaryTarget.Rarity >= Rarity.Rare,
                TargetIsInCullRange = IsInCullRange(primaryTarget),
                HostileCount = hostiles?.Count ?? 1,
                CloseHostileCount = hostiles?.Count(m => m != null && m.Distance <= 16f) ?? 0,
                PlayerHpPercent = LokiPoe.Me.HealthPercent,
                PlayerEsPercent = esPct,
                PlayerManaPercent = LokiPoe.Me.ManaPercent,
                PlayerMana = LokiPoe.Me.Mana,
                HasLineOfSight = hasLineOfSight,
                MaxCastRange = settings.MaxCastRange,
                MeleeGapCloseRange = plan?.MeleeGapCloseRange > 0f ? plan.MeleeGapCloseRange : 16f,
                NowMs = nowMs,
                LastCrossbowAmmoSwapMs = _lastCrossbowAmmoSwapMs,
                LastWeaponSwapMs = _lastWeaponSwapMs,
                LastSkillCastMs = _genericSkillLastCastMs,
                ActivePlayerBuffs = activeBuffs,
                ActiveCrossbowAmmoSkill = _activeCrossbowAmmoSkill,
                BoundSkills = boundSnapshots
            };

            var decision = SelectGenericRotationAction(plan, ctx);
            if (decision.ActionKind == GenericRotationActionKind.None)
                return LogicResult.Unprovided;

            if (decision.MoveCloser || decision.ActionKind == GenericRotationActionKind.WalkThenStrike)
            {
                if (!allowMoveCloser)
                    return LogicResult.Unprovided;
                Vector2i moveGoal = ExilePather.FastWalkablePositionFor(primaryTarget.Position, 12, true);
                if (moveGoal == Vector2i.Zero)
                    moveGoal = primaryTarget.Position;
                if (PlayerMoverManager.Current != null && PlayerMoverManager.Current.MoveTowards(moveGoal))
                {
                    await Coroutine.Sleep(45);
                    if (decision.ActionKind == GenericRotationActionKind.WalkThenStrike &&
                        decision.Slot >= 1 &&
                        decision.Slot <= 13 &&
                        IsInputSafe())
                    {
                        try
                        {
                            if (primaryTarget.IsValid && !primaryTarget.IsDead &&
                                primaryTarget.Distance <= Math.Max(decision.DesiredRange, 16f) &&
                                CanUseSkillSlotWithManaCheck(decision.Slot) &&
                                SafeCanObjectSee(LokiPoe.Me, primaryTarget, false))
                            {
                                bool struck = isOffNavmeshBoss
                                    ? await CastSkillOn(decision.Slot, primaryTarget, true)
                                    : await CastSkillAt(decision.Slot, primaryTarget.Position, true);
                                if (struck)
                                {
                                    RecordOffensiveCast();
                                    if (!string.IsNullOrWhiteSpace(decision.SkillName))
                                        _genericSkillLastCastMs[decision.SkillName] = nowMs;
                                    if (!string.IsNullOrWhiteSpace(decision.MatchedEntrySkillName))
                                        _genericSkillLastCastMs[decision.MatchedEntrySkillName] = nowMs;
                                }
                            }
                        }
                        catch (InvalidDataException) { }
                    }
                    return LogicResult.Provided;
                }
                return LogicResult.Unprovided;
            }

            if (decision.Slot < 1 || decision.Slot > 13)
                return LogicResult.Unprovided;

            if (!CanUseSkillSlotWithManaCheck(decision.Slot))
                return LogicResult.Unprovided;

            bool executed;
            if (decision.ActionKind == GenericRotationActionKind.CastBuffOrGuard ||
                decision.ActionKind == GenericRotationActionKind.SwapCrossbowAmmo)
            {
                LokiPoe.ProcessHookManager.ClearAllKeyStates();
                var res = LokiPoe.InGameState.SkillBarHud.Use(decision.Slot, true);
                executed = res == LokiPoe.InGameState.UseResult.None;
                if (executed)
                {
                    await Coroutine.Sleep(55);
                    if (!IsInputSafe())
                        return LogicResult.Unprovided;
                    if (decision.RequiresCrossbowReloadDelay)
                    {
                        _lastCrossbowAmmoSwapMs = nowMs;
                        _activeCrossbowAmmoSkill = decision.SkillName;
                        int reloadDelay = Math.Max(250, plan?.CrossbowAmmoSwapGuardMs ?? 300);
                        await Coroutine.Sleep(reloadDelay);
                        if (!IsInputSafe())
                            return LogicResult.Unprovided;
                    }
                }
            }
            else
            {
                executed = isOffNavmeshBoss
                    ? await CastSkillOn(decision.Slot, primaryTarget, true)
                    : await CastSkillAt(decision.Slot, primaryTarget.Position, true);
                if (!executed && IsInputSafe())
                {
                    int fallbackBasicSlot = FindUsableSkillSlot("Mace Strike", "Quarterstaff Strike", "Bow Shot", "Crossbow Shot", "Default Attack", "Attack", "Punch");
                    if (fallbackBasicSlot != -1 &&
                        fallbackBasicSlot != decision.Slot &&
                        CanUseSkillSlotWithManaCheck(fallbackBasicSlot))
                    {
                        executed = isOffNavmeshBoss
                            ? await CastSkillOn(fallbackBasicSlot, primaryTarget, true)
                            : await CastSkillAt(fallbackBasicSlot, primaryTarget.Position, true);
                    }
                    else if (allowMoveCloser &&
                             (ctx.CombatStyle == CombatStyle.Melee || ctx.CombatStyle == CombatStyle.Quarterstaff))
                    {
                        Vector2i stepGoal = ExilePather.FastWalkablePositionFor(primaryTarget.Position, 12, true);
                        if (stepGoal == Vector2i.Zero)
                            stepGoal = primaryTarget.Position;
                        if (PlayerMoverManager.Current != null && PlayerMoverManager.Current.MoveTowards(stepGoal))
                        {
                            await Coroutine.Sleep(45);
                            return LogicResult.Provided;
                        }
                    }
                }
                if (executed)
                    RecordOffensiveCast();
            }

            if (!executed)
                return LogicResult.Unprovided;

            if (!string.IsNullOrWhiteSpace(decision.SkillName))
                _genericSkillLastCastMs[decision.SkillName] = nowMs;
            if (!string.IsNullOrWhiteSpace(decision.MatchedEntrySkillName))
                _genericSkillLastCastMs[decision.MatchedEntrySkillName] = nowMs;

            if (decision.RequiresWeaponSwapDelay)
            {
                _lastWeaponSwapMs = nowMs;
                int swapDelay = Math.Max(250, plan?.WeaponSwapGuardMs ?? 250);
                await Coroutine.Sleep(swapDelay);
                if (!IsInputSafe())
                    return LogicResult.Unprovided;
            }

            return LogicResult.Provided;
        }

        private static int FindAnyOffensiveSlot()
        {
            try
            {
                if (!LokiPoe.IsInGame || LokiPoe.CurrentWorldArea == null || LokiPoe.InGameState.SkillBarHud.Skills == null ||
                    LokiPoe.CurrentWorldArea.IsTown || LokiPoe.CurrentWorldArea.IsHideoutArea)
                    return -1;
            }
            catch (InvalidDataException)
            {
                return -1;
            }

            var moveSkill = LokiPoe.InGameState.SkillBarHud.LastBoundMoveSkill;
            int moveSlot = (moveSkill?.Slots != null && moveSkill.Slots.Any()) ? moveSkill.Slots.Last() : -1;

            static bool IsNonOffensive(Skill sk, string name, string internalName)
            {
                try
                {
                    if (sk != null && (sk.IsAurifiedCurse || sk.IsConsideredAura || sk.IsManaReserving))
                        return true;
                }
                catch (InvalidDataException) { }

                return name.Contains("Move", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Convalescence", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Portal", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Blink", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Dodge", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Roll", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Interaction", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("DoNothing", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("walking", StringComparison.OrdinalIgnoreCase) ||
                       internalName.Contains("DodgeRoll", StringComparison.OrdinalIgnoreCase) ||
                       internalName.Contains("Interaction", StringComparison.OrdinalIgnoreCase) ||
                       internalName.Contains("DoNothing", StringComparison.OrdinalIgnoreCase);
            }

            // 1. Primary check: inspect slots 1..8
            for (int slot = 1; slot <= 8; slot++)
            {
                if (slot == moveSlot)
                    continue;

                try
                {
                    Skill s = LokiPoe.InGameState.SkillBarHud.Slot(slot);
                    if (s == null || !s.CanUse())
                        continue;

                    string name = s.Name ?? string.Empty;
                    string internalName = s.InternalName ?? string.Empty;
                    if (IsNonOffensive(s, name, internalName))
                        continue;

                    return slot;
                }
                catch (InvalidDataException) { }
            }

            // 2. Fallback: inspect SkillBarHud.Skills
            List<Skill> activeSkills = null;
            try
            {
                activeSkills = LokiPoe.InGameState.SkillBarHud.Skills?.ToList();
            }
            catch (InvalidDataException) { }

            if (activeSkills != null)
            {
                foreach (var sk in activeSkills)
                {
                    try
                    {
                        if (sk == null || !sk.CanUse())
                            continue;
                        string name = sk.Name ?? string.Empty;
                        string internalName = sk.InternalName ?? string.Empty;
                        if (IsNonOffensive(sk, name, internalName))
                            continue;

                        if (sk.Slot > 0 && sk.Slot <= 8 && sk.Slot != moveSlot)
                            return sk.Slot;
                        if (sk.Slots != null && sk.Slots.Any())
                        {
                            int assigned = sk.Slots.FirstOrDefault(sl => sl > 0 && sl <= 8 && sl != moveSlot);
                            if (assigned > 0) return assigned;
                        }
                    }
                    catch (InvalidDataException) { }
                }
            }

            return -1;
        }

        private static bool HasPlayerAura(params string[] tokens)
        {
            if (tokens == null || tokens.Length == 0) return false;
            try
            {
                var auras = LokiPoe.Me?.Auras;
                if (auras == null) return false;
                foreach (var au in auras)
                {
                    if (au == null) continue;
                    string internalName = au.InternalName ?? string.Empty;
                    string name = au.Name ?? string.Empty;
                    for (int i = 0; i < tokens.Length; i++)
                    {
                        string t = tokens[i];
                        if (string.IsNullOrEmpty(t)) continue;
                        if (internalName.Contains(t, StringComparison.OrdinalIgnoreCase) ||
                            name.Contains(t, StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        private static async Task<bool> TryEnsureWeaponSet1Async()
        {
            if (!ForbiddenRitesRoutineSettings.Instance.AutoReturnToWeaponSet1 || !IsInputSafe())
                return false;
            try
            {
                int currentSet = LokiPoe.InstanceInfo.WeaponSet;
                if (currentSet != 2)
                {
                    _pendingWeaponSet2Return = false;
                    return false;
                }

                long nowWeaponMs = _weaponReturnSw.ElapsedMilliseconds;
                if (nowWeaponMs - _lastWeaponReturnMs >= 1000)
                {
                    _lastWeaponReturnMs = nowWeaponMs;
                    _pendingWeaponSet2Return = false;
                    Log.Debug("[ForbiddenRitesRoutine] Weapon Set 2 active without Set 2 cast; returning to Weapon Set 1 (Key X)...");
                    LokiPoe.ProcessHookManager.ClearAllKeyStates();
                    LokiPoe.Input.SimulateKeyEvent(Keys.X, true, false, false);
                    await Coroutine.Sleep(75);
                    return true;
                }
            }
            catch { }
            return false;
        }

        private static async Task TryHandlePostCastWeaponSet2ReturnAsync(double castTimeMs, int preCastWeaponSet)
        {
            if (!ForbiddenRitesRoutineSettings.Instance.AutoReturnToWeaponSet1)
            {
                _pendingWeaponSet2Return = false;
                return;
            }

            try
            {
                if (!IsInputSafe())
                    return;

                int postCastWeaponSet = LokiPoe.InstanceInfo.WeaponSet;
                if (postCastWeaponSet != 2)
                {
                    _pendingWeaponSet2Return = false;
                    return;
                }

                if (preCastWeaponSet == 1)
                    _pendingWeaponSet2Return = true;

                long nowWeaponMs = _weaponReturnSw.ElapsedMilliseconds;
                if (!ShouldPerformWeaponSet2Return(
                        ForbiddenRitesRoutineSettings.Instance.AutoReturnToWeaponSet1,
                        preCastWeaponSet,
                        postCastWeaponSet,
                        nowWeaponMs - _lastWeaponReturnMs,
                        1000,
                        _pendingWeaponSet2Return))
                {
                    return;
                }

                int postCastDelayMs = ComputeWeaponSet2PostCastDelayMs(castTimeMs, LokiPoe.Me.HealthPercent);
                if (postCastDelayMs > 0)
                    await Coroutine.Sleep(postCastDelayMs);

                nowWeaponMs = _weaponReturnSw.ElapsedMilliseconds;
                if (IsInputSafe() && LokiPoe.InstanceInfo.WeaponSet == 2 && nowWeaponMs - _lastWeaponReturnMs >= 1000)
                {
                    _lastWeaponReturnMs = nowWeaponMs;
                    _pendingWeaponSet2Return = false;
                    Log.DebugFormat("[ForbiddenRitesRoutine] Active weapon set swapped 1->2 after skill cast (wait={0}ms). Returning to Weapon Set 1 (Key X)...", postCastDelayMs);
                    LokiPoe.Input.SimulateKeyEvent(Keys.X, true, false, false);
                    await Coroutine.Sleep(80);
                }
            }
            catch { }
        }

        private static async Task<bool> CastSkillAt(int slot, Vector2i targetPosition, bool inPlace)
        {
            if (!IsInputSafe())
                return false;
            if (!PassesMomCiManaFloor(slot))
                return false;
            if (!CanUseSkillSlotWithManaCheck(slot))
                return false;

            double castTimeMs = 0;
            int preCastWeaponSet = 1;
            try
            {
                Skill castSkill = LokiPoe.InGameState.SkillBarHud.Slot(slot);
                if (castSkill != null)
                    castTimeMs = castSkill.CastTime.TotalMilliseconds;
                preCastWeaponSet = LokiPoe.InstanceInfo.WeaponSet;
            }
            catch { }

            LokiPoe.ProcessHookManager.ClearAllKeyStates();
            var useResult = LokiPoe.InGameState.SkillBarHud.UseAt(slot, inPlace, targetPosition);
            if (useResult != LokiPoe.InGameState.UseResult.None)
            {
                if (useResult == LokiPoe.InGameState.UseResult.SkillNotOnBar)
                    AppDomain.CurrentDomain.SetData("ForbiddenRites_ForceRebindSkillBar", true);
                Log.DebugFormat("[ForbiddenRitesRoutine] SkillBarHud.UseAt(slot={0}) returned {1}.", slot, useResult);
                return false;
            }

            await Coroutine.Sleep(25);
            await TryHandlePostCastWeaponSet2ReturnAsync(castTimeMs, preCastWeaponSet);
            return true;
        }

        private static async Task<bool> CastSkillOn(int slot, NetworkObject target, bool inPlace)
        {
            if (target == null || !target.IsValid)
                return false;
            if (!IsInputSafe())
                return false;
            if (!PassesMomCiManaFloor(slot))
                return false;
            if (!CanUseSkillSlotWithManaCheck(slot))
                return false;

            double castTimeMs = 0;
            int preCastWeaponSet = 1;
            try
            {
                Skill castSkill = LokiPoe.InGameState.SkillBarHud.Slot(slot);
                if (castSkill != null)
                    castTimeMs = castSkill.CastTime.TotalMilliseconds;
                preCastWeaponSet = LokiPoe.InstanceInfo.WeaponSet;
            }
            catch { }

            LokiPoe.ProcessHookManager.ClearAllKeyStates();
            var useResult = LokiPoe.InGameState.SkillBarHud.UseOn(slot, inPlace, target);
            if (useResult != LokiPoe.InGameState.UseResult.None)
            {
                if (useResult == LokiPoe.InGameState.UseResult.SkillNotOnBar)
                    AppDomain.CurrentDomain.SetData("ForbiddenRites_ForceRebindSkillBar", true);
                Log.DebugFormat("[ForbiddenRitesRoutine] SkillBarHud.UseOn(slot={0}, target={1}) returned {2}.", slot, target.Name, useResult);
                return false;
            }

            await Coroutine.Sleep(25);
            await TryHandlePostCastWeaponSet2ReturnAsync(castTimeMs, preCastWeaponSet);
            return true;
        }

        private static async Task<bool> ChannelBonestormAsync(int slot, NetworkObject target, int channelMs)
        {
            if (target == null || !target.IsValid)
                return false;
            if (!IsInputSafe())
                return false;
            if (!PassesMomCiManaFloor(slot))
                return false;

            Vector2i aimPos = target.Position;
            LokiPoe.ProcessHookManager.ClearAllKeyStates();
            var beginResult = LokiPoe.InGameState.SkillBarHud.BeginUseAt(slot, true, aimPos);
            if (beginResult != LokiPoe.InGameState.UseResult.None)
            {
                Log.DebugFormat("[ForbiddenRitesRoutine] SkillBarHud.BeginUseAt(Bonestorm slot={0}) returned {1}.", slot, beginResult);
                return false;
            }

            try
            {
                var sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < channelMs)
                {
                    await Coroutine.Sleep(120);
                    if (!IsInputSafe() || LokiPoe.Me.HealthPercent <= 45f)
                        break;
                    try
                    {
                        if (!target.IsValid || (target is Monster m && m.IsDead))
                            break;
                        aimPos = target.Position;
                        MouseManager.SetMousePos("ForbiddenRitesRoutine.BonestormAim", aimPos, true);
                    }
                    catch { break; }
                }
            }
            finally
            {
                LokiPoe.ProcessHookManager.ClearAllKeyStates();
            }

            await Coroutine.Sleep(90);
            return true;
        }

        private static Vector2i GetMidpoint(Vector2i a, Vector2i b)
        {
            Vector2i mid = new Vector2i((a.X + b.X) / 2, (a.Y + b.Y) / 2);
            Vector2i walkable = ExilePather.FastWalkablePositionFor(mid, 12, true);
            return walkable != Vector2i.Zero ? walkable : b;
        }

        private static bool IsSafeFromClosedBlockages(Vector2i myPos, Vector2i candidate)
        {
            try
            {
                bool isOghamVillage = string.Equals(LokiPoe.CurrentWorldArea?.Id, "G1_13_2", StringComparison.OrdinalIgnoreCase);
                var doors = LokiPoe.ObjectManager.GetObjectsByType<TriggerableBlockage>();
                if (doors == null)
                    return true;

                foreach (var door in doors)
                {
                    try
                    {
                        if (door == null || !door.IsValid || door.IsOpened)
                            continue;
                        if (isOghamVillage &&
                            door.Metadata != null &&
                            door.Metadata.Contains("StageBlocking", StringComparison.OrdinalIgnoreCase) &&
                            myPos.Distance(door.Position) >= 28f &&
                            candidate.Distance(door.Position) < 28f)
                            return false;
                        if (myPos.Distance(door.Position) > 95f)
                            continue;
                        if (candidate.Distance(door.Position) < 14f)
                            return false;

                        if (TryGetBlockageAabb(door, out float minX, out float minY, out float maxX, out float maxY) &&
                            SegmentIntersectsBlockage(myPos, candidate,
                                new BlockageSnapshot(door.Id, door.Position, minX, minY, maxX, maxY, door.Metadata ?? string.Empty)))
                        {
                            return false;
                        }
                    }
                    catch (InvalidDataException) { }
                }
            }
            catch { }
            return true;
        }

        private static bool TryGetKitePosition(Vector2i myPos, Vector2i threatPos, int distance, out Vector2i kiteSpot, IReadOnlyList<Monster> hostiles = null, Vector2i? sigilAnchor = null, float sigilMaxRadius = 35f)
        {
            kiteSpot = Vector2i.Zero;
            Vector2i away = myPos - threatPos;
            double baseLen = Math.Sqrt(away.X * away.X + away.Y * away.Y);
            double angleJitter = ((LokiPoe.Random.Next(8, 16) * (LokiPoe.Random.Next(0, 2) == 0 ? 1 : -1)) * Math.PI) / 180.0;
            double baseAngle = (baseLen < 0.1 ? 0.0 : Math.Atan2(away.Y, away.X)) + angleJitter;

            double[] angleOffsets = { 0.0, Math.PI / 4.0, -Math.PI / 4.0, Math.PI / 2.0, -Math.PI / 2.0, (3.0 * Math.PI) / 4.0, -(3.0 * Math.PI) / 4.0 };
            var candidates = new List<(Vector2i Point, double OffsetPenalty)>();
            foreach (double offset in angleOffsets)
            {
                double ang = baseAngle + offset;
                candidates.Add((new Vector2i(
                    myPos.X + (int)Math.Round(Math.Cos(ang) * distance),
                    myPos.Y + (int)Math.Round(Math.Sin(ang) * distance)), Math.Abs(offset) * 1.5));
            }

            // When inside an active Sigil of Power, also sample points around the Sigil circle perimeter
            // so we kite AROUND the inside of the circle instead of running straight out the back!
            if (sigilAnchor.HasValue)
            {
                foreach (int r in new[] { 18, 30 })
                {
                    for (int deg = 0; deg < 360; deg += 30)
                    {
                        double rad = deg * (Math.PI / 180.0);
                        candidates.Add((new Vector2i(
                            sigilAnchor.Value.X + (int)Math.Round(Math.Cos(rad) * r),
                            sigilAnchor.Value.Y + (int)Math.Round(Math.Sin(rad) * r)), 0.5));
                    }
                }
            }

            bool scoreAllHostiles = (hostiles != null && hostiles.Count > 1) || sigilAnchor.HasValue;
            double bestScore = double.NegativeInfinity;
            Vector2i bestSpot = Vector2i.Zero;

            foreach (var (candidate, offsetPenalty) in candidates)
            {
                Vector2i walkable = ExilePather.FastWalkablePositionFor(candidate, 14, true);
                bool insideSigil = sigilAnchor.HasValue && walkable.Distance(sigilAnchor.Value) <= sigilMaxRadius;
                bool keepsSafeThreatDist = walkable.Distance(threatPos) > myPos.Distance(threatPos) - 2f ||
                                           (insideSigil && walkable.Distance(threatPos) >= Math.Min(18f, myPos.Distance(threatPos) + 4f));
                if (walkable != Vector2i.Zero &&
                    walkable.Distance(myPos) >= 10f &&
                    keepsSafeThreatDist &&
                    ExilePather.Raycast(myPos, walkable, out _) &&
                    IsSafeFromClosedBlockages(myPos, walkable) &&
                    IsSafeFromViperSpearWall(walkable) &&
                    !IsPositionInGroundHazard(walkable))
                {
                    if (!scoreAllHostiles)
                    {
                        kiteSpot = walkable;
                        return true;
                    }

                    double score = (walkable.Distance(threatPos) - myPos.Distance(threatPos)) - offsetPenalty;
                    if (hostiles != null && hostiles.Count > 1)
                    {
                        for (int i = 0; i < hostiles.Count; i++)
                        {
                            Monster h = hostiles[i];
                            if (h == null || !h.IsValid)
                                continue;
                            float dCand = walkable.Distance(h.Position);
                            float dCur = myPos.Distance(h.Position);
                            if (dCand < 22f)
                                score -= (22f - dCand) * 8.0;
                            if (dCand < dCur - 1f)
                                score -= (dCur - dCand) * 3.0;
                            else if (dCand > dCur)
                                score += Math.Min(dCand - dCur, 15f) * 0.5;
                        }
                    }

                    if (sigilAnchor.HasValue)
                    {
                        float dSigil = walkable.Distance(sigilAnchor.Value);
                        if (dSigil <= sigilMaxRadius)
                            score += 120.0;
                        else
                            score -= (dSigil - sigilMaxRadius) * 10.0;
                    }

                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestSpot = walkable;
                    }
                }
            }

            if (bestSpot != Vector2i.Zero)
            {
                kiteSpot = bestSpot;
                return true;
            }
            return false;
        }

        private bool RecordPlayerHitWindow(long nowMs, int windowMs, int hitThreshold)
        {
            try
            {
                int currentPool = LokiPoe.Me.Health + LokiPoe.Me.EnergyShield;
                if (_lastEffectivePool > 0 && currentPool < _lastEffectivePool)
                {
                    _recentHitTimestampsMs.Enqueue(nowMs);
                }
                _lastEffectivePool = currentPool;

                while (_recentHitTimestampsMs.Count > 0 && nowMs - _recentHitTimestampsMs.Peek() > windowMs)
                {
                    _recentHitTimestampsMs.Dequeue();
                }

                return _recentHitTimestampsMs.Count >= hitThreshold;
            }
            catch
            {
                return false;
            }
        }

        private static bool TryGetWigglePosition(Vector2i myPos, Vector2i targetPos, int stepRadius, out Vector2i wiggleSpot, Vector2i? sigilAnchor = null, float sigilMaxRadius = 24f)
        {
            wiggleSpot = Vector2i.Zero;
            Vector2i toTarget = targetPos - myPos;
            double len = Math.Sqrt(toTarget.X * toTarget.X + toTarget.Y * toTarget.Y);
            if (len < 0.1)
                return false;

            int firstSign = LokiPoe.Random.Next(0, 2) == 0 ? 1 : -1;
            double jitterRad = (LokiPoe.Random.Next(-25, 26) * Math.PI) / 180.0;
            Vector2i fallback = Vector2i.Zero;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                int sign = attempt == 0 ? firstSign : -firstSign;
                double angle = Math.Atan2(toTarget.Y, toTarget.X) + (sign * Math.PI / 2.0) + jitterRad;

                Vector2i candidate = new Vector2i(
                    myPos.X + (int)Math.Round(Math.Cos(angle) * stepRadius),
                    myPos.Y + (int)Math.Round(Math.Sin(angle) * stepRadius));

                Vector2i walkable = ExilePather.FastWalkablePositionFor(candidate, 12, true);
                if (walkable != Vector2i.Zero &&
                    ExilePather.Raycast(myPos, walkable, out _) &&
                    IsSafeFromClosedBlockages(myPos, walkable))
                {
                    if (!sigilAnchor.HasValue || walkable.Distance(sigilAnchor.Value) <= sigilMaxRadius)
                    {
                        wiggleSpot = walkable;
                        return true;
                    }
                    if (fallback == Vector2i.Zero)
                        fallback = walkable;
                }
            }
            if (fallback != Vector2i.Zero)
            {
                wiggleSpot = fallback;
                return true;
            }
            return false;
        }

        private bool IsSafeFromBackCliffs(Monster boss, Vector2i candidate)
        {
            if (boss == null || boss.Name == null)
                return true;
            if (boss.Name.Contains("Azarian", StringComparison.OrdinalIgnoreCase) &&
                _bossSpawnPos.TryGetValue(boss.Id, out var azarianCenter))
            {
                // Keep Azarian kites inside the center of the arena so we never back into the 4 corner oil lamps
                return candidate.Distance(azarianCenter) <= 36f;
            }
            if (!boss.Name.Contains("Rathbreaker", StringComparison.OrdinalIgnoreCase))
                return true;
            if (!_bossSpawnPos.TryGetValue(boss.Id, out var spawnPos) ||
                !_bossEntryPos.TryGetValue(boss.Id, out var entryPos))
                return true;

            long safeDx = entryPos.X - spawnPos.X;
            long safeDy = entryPos.Y - spawnPos.Y;
            if (safeDx * safeDx + safeDy * safeDy < 25)
                return true;

            long candDx = candidate.X - spawnPos.X;
            long candDy = candidate.Y - spawnPos.Y;
            return (candDx * safeDx + candDy * safeDy) >= 0;
        }

        public static bool IsSafeFromViperSpearWall(Vector2i candidate)
        {
            if (!string.Equals(LokiPoe.CurrentWorldArea?.Id, "G3_14", StringComparison.OrdinalIgnoreCase))
                return true;

            try
            {
                foreach (var m in LokiPoe.ObjectManager.GetObjectsByType<Monster>())
                {
                    if (m == null || !m.IsValid)
                        continue;
                    string meta = m.Metadata;
                    if (meta != null && meta.Contains("ViperNapuatzi", StringComparison.OrdinalIgnoreCase) && m.IsDead)
                        return true;
                }
                foreach (var m in LokiPoe.ObjectManager.GetObjectsByType<Monster>())
                {
                    if (m == null || !m.IsValid || m.IsDead)
                        continue;
                    string meta = m.Metadata;
                    if (meta != null &&
                        meta.Contains("ViperLegionnaireShieldNapuatzi", StringComparison.OrdinalIgnoreCase) &&
                        candidate.Distance(m.Position) < 28f)
                    {
                        return false;
                    }
                }
            }
            catch { }

            return true;
        }

        private bool TryGetBossCirclingPosition(Vector2i myPos, Vector2i bossPos, int orbitRadius, out Vector2i orbitSpot)
        {
            orbitSpot = Vector2i.Zero;
            Vector2i center = ExilePather.FastWalkablePositionFor(bossPos, 18, true);
            if (center == Vector2i.Zero)
                center = bossPos;

            // Synchronize orbit angle to current relative position so the bot never attempts to leap across the boss arena
            double currentRad = Math.Atan2(myPos.Y - center.Y, myPos.X - center.X);
            int currentAngle = (int)Math.Round(currentRad * 180.0 / Math.PI);
            currentAngle = (currentAngle % 360 + 360) % 360;
            int angleDiff = Math.Abs((_bossOrbitAngleDeg - currentAngle + 180) % 360 - 180);
            if (angleDiff > 70)
            {
                _bossOrbitAngleDeg = currentAngle;
            }

            // For ranged boss profiles (radius >= 20), do NOT compress orbit radius below 1.0x so the bot never creeps into melee range!
            double[] scales = orbitRadius >= 20 ? new[] { 1.25, 1.1, 1.0 } : new[] { 1.0, 0.75, 0.55 };
            for (int dirTry = 0; dirTry < 2; dirTry++)
            {
                int angleJitterDeg = LokiPoe.Random.Next(8, 16) * (LokiPoe.Random.Next(0, 2) == 0 ? 1 : -1);
                int nextAngle = (_bossOrbitAngleDeg + (_bossOrbitDirection * 45) + angleJitterDeg + 360) % 360;
                double rad = (nextAngle * Math.PI) / 180.0;

                foreach (double scale in scales)
                {
                    int r = (int)Math.Round(orbitRadius * scale);
                    Vector2i candidate = new Vector2i(
                        center.X + (int)Math.Round(Math.Cos(rad) * r),
                        center.Y + (int)Math.Round(Math.Sin(rad) * r));

                    Vector2i walkable = ExilePather.FastWalkablePositionFor(candidate, 12, true);
                    if (walkable != Vector2i.Zero &&
                        walkable.Distance(myPos) >= 8 &&
                        ExilePather.PathExistsBetween(myPos, walkable) &&
                        IsSafeFromClosedBlockages(myPos, walkable) &&
                        IsSafeFromViperSpearWall(walkable))
                    {
                        _bossOrbitAngleDeg = nextAngle;
                        orbitSpot = walkable;
                        return true;
                    }
                }

                // Reverse orbit direction if arena wall blocks current tangential arc
                _bossOrbitDirection = -_bossOrbitDirection;
            }

            return false;
        }

        // exCore2/MinimapIcons/config/ignored_entities.txt + POE2Radar JunkFilter.cs + ExiledBot2 v0.9.4f-v0.11.0b — Invincible / invisible daemon & non-combat blacklist
        private static readonly string[] IgnoredDaemonSubstrings =
        {
            "LeagueAffliction/DoodadDaemons/",
            "Monsters/InvisibleFire/",
            "Monsters/InvisibleCurse/",
            "Monsters/InvisibleAura/",
            "Monsters/Invisible/",
            "Monsters/Daemon",
            "LeagueRitual/FireMeteorDaemon",
            "LeagueRitual/GenericSpeedDaemon",
            "LeagueRitual/ColdRotatingBeamDaemon",
            "LeagueRitual/GenericEnergyShieldDaemon",
            "LeagueRitual/GenericMassiveDaemon",
            "LeagueRitual/ChaosGreenVinesDaemon",
            "LeagueRitual/ChaosSoulrendPortalDaemon",
            "LeagueRitual/VaalAtziriDaemon",
            "LeagueRitual/LightningPylonDaemon",
            "FrogGod/SilverOrb",
            "FrogGod/SilverPool",
            "AvariusCasticusStatue",
            "MaligaroDesecrate",
            "ViperLegionnaireShieldNapuatzi",
            "OfferingSpike",
            "MachinariumArenaPillar",
            // ExiledBot2 v0.9.4f - v0.11.0b discovered invincible / non-attackable entities
            "CaptainRothBossCannon",
            "Azmerian",
            "SpiritOfTheOwl",
            "Spirit Of The Owl",
            "OwlSpirit",
            "AbyssFish",
            "Abyss_Fish",
            "SkeletonSoldierRangedMapBossClone",
            "BloodlinesGhostTotem",
            "Monsters/Parasites",
            "NecromancerOrb",
            "PossesedDaemon",
            "PossessedDaemon",
            "TormentedSpirits/Spiritofthe",
            // POE2Radar JunkFilter.cs 22 non-combat / daemon / decoy patterns
            "/attachments",
            "microtransactions",
            "/timelines/",
            "stashskins",
            "hairstyles",
            "/outfits/",
            "/fx/",
            "/mat/",
            "/ao/",
            "/epk/",
            "/graph/",
            "/audio/",
            "/environment/",
            "monstermods",
            "essencemoddaemons",
            "tormentedspirits",
            "/daemon/",
            "/pet/",
            "/clone/",
            "playersummoned",
            "bossroomminimapicon",
            "/runemarked"
        };

        /// <summary>
        /// POE2Radar Poe2Live.IsIndestructible + DPB2 Monster.IsActive stat checks:
        /// Detects invulnerable boss phases, untargetable burrowed/phased actors, and cannot_be_damaged stats
        /// (136 = base_cannot_be_damaged, 871 = untargetable/inactive stat, 18186/18189 = cannot_be_damaged).
        /// </summary>
        public static bool IsDamageImmune(Monster m)
        {
            if (m == null) return true;
            try
            {
                if (m.CannotDie || m.IsHidden || m.IsImprisoned ||
                    HasMonsterAura(m, "hidden_monster") ||
                    HasMonsterAura(m, "phasing_no_visual") ||
                    HasMonsterAura(m, "abyss_lightless_well_immune") ||
                    (string.Equals(LokiPoe.CurrentWorldArea?.Id, "P1_2", StringComparison.OrdinalIgnoreCase) &&
                     (m.Name ?? string.Empty).Contains("Shackled Wraith", StringComparison.OrdinalIgnoreCase)))
                    return true;

                if (m.GetStat(StatTypeGGG.CannotBeDamaged) > 0 ||
                    m.GetStat(StatTypeGGG.BaseCannotBeDamaged) > 0 ||
                    m.GetStat((StatTypeGGG)136) > 0 ||
                    m.GetStat((StatTypeGGG)871) > 0 ||
                    m.GetStat((StatTypeGGG)18186) > 0 ||
                    m.GetStat((StatTypeGGG)18189) > 0)
                {
                    return true;
                }
            }
            catch
            {
                // Ignore transient memory read exceptions during phase transitions
            }
            return false;
        }

        // devklex/ThreatSense/data/effect_rules.json & MinimapIcons/config/mod_alerts.txt — Lethal ground explosions, volatiles & boss slam telegraphs
        public static readonly string[] ThreatSenseExplosionSubstrings =
        {
            "VolatilePlants",
            "VolatileCore",
            "Volatile Core",
            "TreeVolatile",
            "volatile_explode",
            "flameblood_volatile",
            "volatile_root",
            "VolatileRocks",
            "exploding_orb",
            "Fireball",
            "FlameOrb",
            "FireOrb",
            "FireSphere",
            "Meteor",
            "LivingCrystals",
            "ExplodingCrystals",
            "crystal_beam",
            "druid_crystalrain",
            "FlameBeacon",
            "FrostBearer",
            "StormBearer",
            "MDPerennialKingObsidianStorm",
            "ObsidianStorm",
            "PerennialKingOrbitTornado",
            "OrbitTornado",
            "PerennialKingObsidianSwordFencePost",
            "ServerBeamEffect",
            "BearerOnDeath",
            "BeaconOnDeath",
            "ExplodesOnDeath",
            "VolatileOnDeath",
            "AnomalyOnDeath",
            "DrowningOrb",
            "WaterOrb",
            "WaterSphere",
            "Whirlpool",
            "ManaSiphon",
            "CorpseDetonation",
            // Chilled ground & Lachlann ice slam telegraphs
            "chilled_ground",
            "cold_degen",
            "ice_ground",
            "ice_patch",
            "frost_ground",
            "ice_slam",
            "LachlannSlam",
            // Boss-specific telegraph & one-shot slam markers from evidence/excore2/threatsense-effect-rules.json
            "EAASharkBossBurrowedFinSinkTelegraph",
            "EGScorpionBossLeapTelegraph",
            "SOSpiritOfTheOxWarning",
            "SOIceOwlBossIceSpikeMarker",
            "SOTangmazuStormCallMarker",
            "GSDoomBossSummoningSlamMarker",
            "GAVaalColossusBossMarkerSlam",
            "GTMarakethSentinelMaceBossIceMarkers",
            "SONecroMeteorMarker",
            "SONecroLightningMarker",
            "flame_lane_warning",
            "tarollo_detonate_slave_telegraph",
            "aod_divine_blob_chargeup",
            "DetonateDeadTelegraph",
            "mastodon_ground_stomp",
            "GreatSnakeSkeletonBoss/groundDust",
            "DeepDweller/ao/floppy_ground",
            "VerisiumGroundSlam",
            "FungalBurstDaemon",
            "twilightsorceror_fire_beam",
            "twilightsorceror_fire_beam_damage"
        };

        public static bool IsIgnoredDaemonNameOrMetadata(string name, string metadata)
        {
            if (!string.IsNullOrEmpty(name))
            {
                if (name.Equals("Daemon", StringComparison.OrdinalIgnoreCase))
                    return true;
                if (name.Contains("[DNT", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            string meta = metadata ?? string.Empty;
            if (string.IsNullOrEmpty(meta)) return false;
            if (meta.Contains("MonsterMod", StringComparison.OrdinalIgnoreCase))
                return true;

            for (int i = 0; i < IgnoredDaemonSubstrings.Length; i++)
            {
                if (meta.Contains(IgnoredDaemonSubstrings[i], StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        public static bool IsIgnoredDaemonEntity(NetworkObject obj)
        {
            if (obj == null) return true;
            return IsIgnoredDaemonNameOrMetadata(obj.Name, obj.Metadata);
        }

        private static int CountFriendlyBoneMinions()
        {
            int count = 0;
            try
            {
                var monsters = LokiPoe.ObjectManager.GetObjectsByType<Monster>();
                if (monsters == null) return 0;
                foreach (var m in monsters)
                {
                    try
                    {
                        if (m != null && m.IsValid && !m.IsAliveHostile && m.Reaction == Reaction.Friendly &&
                            !m.IsDead && m.Distance <= 55f &&
                            ((m.Metadata != null && (m.Metadata.Contains("Bone", StringComparison.OrdinalIgnoreCase) ||
                                                     m.Metadata.Contains("Construct", StringComparison.OrdinalIgnoreCase))) ||
                             (m.Name != null && (m.Name.Contains("Bone", StringComparison.OrdinalIgnoreCase) ||
                                                 m.Name.Contains("Construct", StringComparison.OrdinalIgnoreCase)))))
                        {
                            count++;
                        }
                    }
                    catch (InvalidDataException) { }
                }
            }
            catch (InvalidDataException) { }
            return count;
        }

        private static bool TryGetBestUnearthCorpseCluster(Vector2i myPos, float maxRange, out Vector2i bestPos, out int bestClusterCount)
        {
            bestPos = Vector2i.Zero;
            bestClusterCount = 0;
            var usable = new List<(Vector2i Pos, float Dist)>();
            try
            {
                var monsters = LokiPoe.ObjectManager.GetObjectsByType<Monster>();
                if (monsters == null) return false;
                foreach (var m in monsters)
                {
                    try
                    {
                        if (m != null && m.IsValid && !m.IsAliveHostile && m.IsDead &&
                            (m.CorpseUsable || (m.Reaction != Reaction.Friendly && !IsIgnoredDaemonEntity(m))) &&
                            m.Distance <= maxRange)
                            usable.Add((m.Position, m.Distance));
                    }
                    catch (InvalidDataException) { }
                }
            }
            catch (InvalidDataException) { }

            if (usable.Count == 0)
                return false;

            double bestScore = double.MinValue;
            for (int i = 0; i < usable.Count; i++)
            {
                int neighbors = 0;
                for (int j = 0; j < usable.Count; j++)
                {
                    if (usable[i].Pos.Distance(usable[j].Pos) <= 18f)
                        neighbors++;
                }
                double score = neighbors * 100.0 - usable[i].Dist;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestPos = usable[i].Pos;
                    bestClusterCount = neighbors;
                }
            }

            return bestClusterCount > 0;
        }

        private static bool ShouldCastOffering(out Vector2i targetPos)
        {
            targetPos = Vector2i.Zero;
            if (LokiPoe.Me == null) return false;

            // 1. Check if player already has Spirit Offering "infusion" or Pain Offering buff
            if (LokiPoe.Me.HasAura("infusion") || LokiPoe.Me.HasAura("pain_offering_buff") || LokiPoe.Me.HasAura("bone_offering"))
                return false;

            // 2. Check SquirrelRat/MinionHelper-PoE2 condition: active OfferingSpike already present
            bool activeSpike = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                .Any(m => m != null && m.IsValid && m.Distance <= 45f &&
                          m.Metadata != null && m.Metadata.Contains("OfferingSpike", StringComparison.OrdinalIgnoreCase));
            if (activeSpike)
                return false;

            // 3. Find a friendly Skeleton minion within 35 units to sacrifice/impale
            var skeleton = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                .Where(m => m != null && m.IsValid && m.Reaction == Reaction.Friendly && m.Distance <= 35f &&
                            ((m.Metadata != null && m.Metadata.Contains("Skeleton", StringComparison.OrdinalIgnoreCase)) ||
                             (m.Name != null && m.Name.Contains("Skelet", StringComparison.OrdinalIgnoreCase))))
                .OrderBy(m => m.Distance)
                .FirstOrDefault();

            if (skeleton != null)
            {
                targetPos = skeleton.Position;
                return true;
            }
            return false;
        }

        private static readonly string[] StandaloneGroundEffectSubstrings =
        {
            "burning_ground", "ground_fire", "desecrated_ground", "ground_desecrat",
            "caustic_ground", "caustic_cloud", "shocked_ground", "ground_lightning",
            "blood_ground", "plague_ground", "chilled_ground", "poison_ground",
            "FungalBurstSpawner", "VisibleServerGroundEffect"
        };

        private static readonly string[] GroundDegenAuraSubstrings =
        {
            "ground_fire_burn", "burning_ground", "ignited", "ignite",
            "ground_desecration", "ground_lightning_shock",
            "caustic_cloud", "atlas_orion_meteor_ground", "searing_bond_in_beam",
            "chaos_bond_in_beam", "tangle_drowning", "drowning",
            "ground_fungal_artillery", "twilightsorceror_fire_beam_damage",
            "twilightsorceror_fire_beam", "seawitch_lightning_beam",
            "tornado"
        };

        public static bool HasBeamOrGroundDegenAura(IEnumerable<string> auraNames, LichDecayRoutineConfig config = null)
        {
            if (auraNames == null)
                return false;
            config ??= LichDecayRoutineConfig.Current;

            foreach (string raw in auraNames)
            {
                if (string.IsNullOrWhiteSpace(raw))
                    continue;
                if (config != null && config.IsBeamHazardAura(raw))
                    return true;
                for (int i = 0; i < GroundDegenAuraSubstrings.Length; i++)
                {
                    if (raw.Contains(GroundDegenAuraSubstrings[i], StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            return false;
        }

        private static bool HasActiveBeamOrGroundDegenAura(LichDecayRoutineConfig config = null)
        {
            try
            {
                var auras = LokiPoe.Me?.Auras;
                if (auras == null)
                    return false;
                return HasBeamOrGroundDegenAura(
                    auras.Where(a => a != null).SelectMany(a => new[] { a.InternalName, a.Name }),
                    config);
            }
            catch
            {
                return false;
            }
        }

        public static bool ShouldSuppressGroundHazardEscape(
            bool urgentExplosion,
            bool isCiHazard,
            float healthPercent,
            int energyShieldMax,
            float energyShieldPercent,
            int castsSinceLastKite,
            bool isExternalPoiInteractionActive,
            bool hasActiveBeamOrGroundDegen)
        {
            if (urgentExplosion || hasActiveBeamOrGroundDegen)
                return false;

            if (energyShieldMax > 0 && energyShieldPercent < 80f)
                return false;

            bool healthy = isCiHazard
                ? energyShieldPercent >= 65f
                : (healthPercent >= 75f && (energyShieldMax <= 0 || energyShieldPercent >= 40f));
            bool hasHealthyEsBuffer = energyShieldMax >= 300 && energyShieldPercent > 50f;
            bool fullPoolsForNonUrgent =
                (energyShieldMax <= 0 || energyShieldPercent >= 95f) &&
                healthPercent >= 90f;

            return healthy || fullPoolsForNonUrgent || castsSinceLastKite == 0 || (hasHealthyEsBuffer && isExternalPoiInteractionActive);
        }

        public static void EvaluateEsDefenseTrigger(
            int energyShieldMax,
            float energyShieldPercent,
            int closeHostilesWithin12f,
            LichDecayRoutineConfig config,
            out bool shouldDefensiveEscape,
            out bool shouldBlinkOrDodge)
        {
            config ??= LichDecayRoutineConfig.Current;
            if (energyShieldMax <= 20)
            {
                shouldDefensiveEscape = false;
                shouldBlinkOrDodge = false;
                return;
            }

            shouldDefensiveEscape = energyShieldPercent <= config.EnergyShieldEscapePercent;
            shouldBlinkOrDodge = energyShieldPercent <= config.BlinkTriggerEsPercent ||
                                 (shouldDefensiveEscape && closeHostilesWithin12f >= 4);
        }

        public static bool IsBossBeelineFlagActive()
        {
            try
            {
                if (AppDomain.CurrentDomain.GetData("ForbiddenRites_BossBeelineActive") is bool b && b)
                    return true;
            }
            catch { }
            return IsDeliriumFogSprintActive;
        }

        private static bool IsBossBeelineOrSprintActive(IEnumerable<Monster> hostiles, Monster primaryTarget)
        {
            if (IsBossBeelineFlagActive())
                return true;

            // Distant Unique boss target heuristic: if we are currently fighting Normal/Magic packs while a distant Unique boss (> 35f) is tracked
            if (primaryTarget != null && primaryTarget.Rarity < Rarity.Rare)
            {
                if (hostiles != null && hostiles.Any(m =>
                    m != null && m.IsValid && !m.IsDead && m.Rarity == Rarity.Unique && m.Distance > 35f &&
                    !(m.Metadata ?? string.Empty).Contains("Exile", StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }

                try
                {
                    var raw = LokiPoe.ObjectManager.GetObjectsByType<Monster>();
                    if (raw != null && raw.Any(m =>
                        m != null && m.IsValid && m.IsAliveHostile && m.Rarity == Rarity.Unique &&
                        m.Distance > 35f && m.Distance <= 140f &&
                        !IsIgnoredDaemonEntity(m) &&
                        !(m.Metadata ?? string.Empty).Contains("Exile", StringComparison.OrdinalIgnoreCase)))
                    {
                        return true;
                    }
                }
                catch { }
            }

            return false;
        }

        public static bool ShouldDeployDarkEffigyForPack(
            bool autoDeployEnabled,
            bool hasRareOrBoss,
            bool isRitualActive,
            bool isDeliriumFogSprintActive,
            bool isBossBeelineActive,
            bool bossBeelineSuppressNormalEffigy,
            int hostileCount,
            float manaPercent)
        {
            if (!autoDeployEnabled)
                return false;
            if (hasRareOrBoss || isRitualActive)
                return true;
            if (isDeliriumFogSprintActive)
                return false;
            if (isBossBeelineActive && bossBeelineSuppressNormalEffigy)
                return false;
            return hostileCount >= 4 && manaPercent >= 55f;
        }

        public static bool ShouldCastSoulExtraction(
            Rarity targetRarity,
            bool hasDecayActive,
            bool hasEssenceDrainActive,
            long elapsedSinceLastCastMs,
            long minCooldownMs = 3500)
        {
            return targetRarity >= Rarity.Rare &&
                   hasDecayActive &&
                   hasEssenceDrainActive &&
                   elapsedSinceLastCastMs >= minCooldownMs;
        }

        public static bool HasProximalIntangibility(Monster m)
        {
            if (m == null)
                return false;
            return HasMonsterAura(m, "proximal_intangibility_visuals", "proximal_intangibility", "proximal", "proximity") ||
                   HasMonsterAffix(m, "proximal_intangibility", "proximal", "proximity");
        }

        public static Vector2i ComputeProximalIntangibilityPosition(
            Vector2i myPos,
            Vector2i targetPos,
            float minDist,
            float maxDist,
            int orbitDirection = 1)
        {
            float dx = myPos.X - targetPos.X;
            float dy = myPos.Y - targetPos.Y;
            float curDist = (float)Math.Sqrt(dx * dx + dy * dy);
            float desiredRadius = (minDist + maxDist) * 0.5f;

            if (curDist < 0.1f)
                return new Vector2i(targetPos.X + (int)Math.Round(desiredRadius), targetPos.Y);

            double curAngle = Math.Atan2(dy, dx);
            double angleStep = curDist > maxDist ? 0.0 : (orbitDirection >= 0 ? 1 : -1) * (Math.PI / 4.0);
            double nextAngle = curAngle + angleStep;

            return new Vector2i(
                targetPos.X + (int)Math.Round(Math.Cos(nextAngle) * desiredRadius),
                targetPos.Y + (int)Math.Round(Math.Sin(nextAngle) * desiredRadius));
        }

        private bool TryGetProximalIntangibilityMoveSpot(
            Vector2i myPos,
            Vector2i targetPos,
            float minDist,
            float maxDist,
            out Vector2i moveSpot)
        {
            moveSpot = Vector2i.Zero;
            for (int tryDir = 0; tryDir < 2; tryDir++)
            {
                int dir = tryDir == 0 ? _bossOrbitDirection : -_bossOrbitDirection;
                Vector2i candidate = ComputeProximalIntangibilityPosition(myPos, targetPos, minDist, maxDist, dir);
                Vector2i walkable = ExilePather.FastWalkablePositionFor(candidate, 8, true);
                if (walkable != Vector2i.Zero)
                {
                    float dTarget = walkable.Distance(targetPos);
                    if (dTarget >= minDist - 1.0f &&
                        dTarget <= maxDist + 1.0f &&
                        ExilePather.PathExistsBetween(myPos, walkable) &&
                        IsSafeFromClosedBlockages(myPos, walkable) &&
                        !IsPositionInGroundHazard(walkable))
                    {
                        _bossOrbitDirection = dir;
                        moveSpot = walkable;
                        return true;
                    }
                }
            }

            if (myPos.Distance(targetPos) > maxDist)
            {
                Vector2i inward = ComputeProximalIntangibilityPosition(myPos, targetPos, minDist, maxDist, 1);
                Vector2i walkableInward = ExilePather.FastWalkablePositionFor(inward, 10, true);
                if (walkableInward != Vector2i.Zero &&
                    walkableInward.Distance(targetPos) <= maxDist + 1.0f &&
                    ExilePather.PathExistsBetween(myPos, walkableInward))
                {
                    moveSpot = walkableInward;
                    return true;
                }
            }

            return false;
        }

        private static async Task<bool> TryBlinkOrDodgeAsync(Vector2i destination)
        {
            if (!IsInputSafe() || destination == Vector2i.Zero)
                return false;

            int slotBlink = FindUsableSkillSlot("Blink");
            if (slotBlink != -1 && await CastSkillAt(slotBlink, destination, true))
            {
                await Coroutine.Sleep(160);
                return true;
            }

            LokiPoe.ProcessHookManager.ClearAllKeyStates();
            MouseManager.SetMousePos("ForbiddenRitesRoutine.EsDodge", destination, false);
            LokiPoe.Input.SimulateKeyEvent(Keys.Space, true, false, true);
            await Coroutine.Sleep(200);
            if (!IsInputSafe())
                return false;
            PlayerMoverManager.Current?.MoveTowards(destination);
            await Coroutine.Sleep(60);
            return true;
        }

        public bool TryFindYamaSafeShadow(Vector2i myPos, long nowMs, bool forceDiagLog, out Vector2i safePos)
        {
            safePos = Vector2i.Zero;
            try
            {
                var objects = LokiPoe.ObjectManager.Objects;
                if (objects == null)
                    return false;

                var shadowCandidates = new List<NetworkObject>();
                var effectObjects = new List<NetworkObject>();

                foreach (NetworkObject obj in objects)
                {
                    if (obj == null || !obj.IsValid || obj == LokiPoe.Me || obj.Distance > 125f)
                        continue;

                    string meta = obj.Metadata ?? string.Empty;
                    string name = obj.Name ?? string.Empty;
                    if (string.IsNullOrEmpty(meta) && string.IsNullOrEmpty(name))
                        continue;

                    // Skip projectiles, Yama's pillar clones, path/proxy helper markers, player-summoned minions, static arena props, and the main YamaBoss entity itself.
                    if (obj is Projectile ||
                        meta.Contains("YamaBossClone", StringComparison.OrdinalIgnoreCase) ||
                        meta.Contains("YamaPlayerProxy", StringComparison.OrdinalIgnoreCase) ||
                        meta.Contains("ClonePath", StringComparison.OrdinalIgnoreCase) ||
                        meta.Contains("PlayerSummoned", StringComparison.OrdinalIgnoreCase) ||
                        meta.Contains("ArenaSpiritBarrier", StringComparison.OrdinalIgnoreCase) ||
                        meta.Contains("ArenaMiddleAnimated", StringComparison.OrdinalIgnoreCase) ||
                        meta.Contains("Cutscene/Navali", StringComparison.OrdinalIgnoreCase) ||
                        meta.Equals("Metadata/Monsters/YamaBoss/YamaBoss", StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (obj is Monster m && (m.IsDead || !m.IsHostile && m.Rarity == Rarity.Normal && meta.Contains("Skeleton", StringComparison.OrdinalIgnoreCase)))
                        continue;

                    // Direct explicit safe-zone / blue-shadow marker check
                    bool hasYamaOrShadowTag =
                        meta.Contains("Yama", StringComparison.OrdinalIgnoreCase) ||
                        meta.Contains("Shadow", StringComparison.OrdinalIgnoreCase) ||
                        meta.Contains("Clone", StringComparison.OrdinalIgnoreCase) ||
                        meta.Contains("Mirage", StringComparison.OrdinalIgnoreCase) ||
                        meta.Contains("Apparition", StringComparison.OrdinalIgnoreCase) ||
                        meta.Contains("Disdain", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("Shadow", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("Apparition", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("Disdain", StringComparison.OrdinalIgnoreCase);

                    if (hasYamaOrShadowTag &&
                        (meta.Contains("Safe", StringComparison.OrdinalIgnoreCase) ||
                         meta.Contains("Blue", StringComparison.OrdinalIgnoreCase) ||
                         meta.Contains("Correct", StringComparison.OrdinalIgnoreCase) ||
                         meta.Contains("Survive", StringComparison.OrdinalIgnoreCase) ||
                         meta.Contains("Beacon", StringComparison.OrdinalIgnoreCase)))
                    {
                        safePos = obj.Position;
                        _lastYamaSafePos = safePos;
                        _lastYamaSafeSetMs = nowMs;
                        if (nowMs - _lastYamaDiagMs >= 2000)
                        {
                            _lastYamaDiagMs = nowMs;
                            Log.InfoFormat("[ForbiddenRitesRoutine] [YamaPhase] Following explicit safe/blue shadow '{0}' ({1}) at {2}", name, meta, safePos);
                        }
                        return true;
                    }

                    if (obj is Effect)
                    {
                        effectObjects.Add(obj);
                    }
                    else if (hasYamaOrShadowTag)
                    {
                        shadowCandidates.Add(obj);
                    }
                }

                if (shadowCandidates.Count == 1)
                {
                    var sole = shadowCandidates[0];
                    string sm = sole.Metadata ?? string.Empty;
                    string sn = sole.Name ?? string.Empty;
                    if (sm.Contains("Apparition", StringComparison.OrdinalIgnoreCase) ||
                        sm.Contains("Disdain", StringComparison.OrdinalIgnoreCase) ||
                        sm.Contains("Shadow", StringComparison.OrdinalIgnoreCase) ||
                        sm.Contains("Clone", StringComparison.OrdinalIgnoreCase) ||
                        sn.Contains("Apparition", StringComparison.OrdinalIgnoreCase) ||
                        sn.Contains("Disdain", StringComparison.OrdinalIgnoreCase))
                    {
                        safePos = sole.Position;
                        _lastYamaSafePos = safePos;
                        _lastYamaSafeSetMs = nowMs;
                        if (nowMs - _lastYamaDiagMs >= 2000)
                        {
                            _lastYamaDiagMs = nowMs;
                            Log.InfoFormat("[ForbiddenRitesRoutine] [YamaPhase] Standing solely next to last surviving Apparition '{0}' ({1}) at {2}", sn, sm, safePos);
                        }
                        return true;
                    }
                }

                if (shadowCandidates.Count >= 2)
                {
                    // Score each shadow candidate by how uniquely it stands out (unique metadata, unique aura, or unique crackling nearby Effect).
                    var metaCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    foreach (var c in shadowCandidates)
                    {
                        string cm = c.Metadata ?? string.Empty;
                        metaCounts[cm] = metaCounts.TryGetValue(cm, out int cnt) ? cnt + 1 : 1;
                    }

                    // Count how many shadows each nearby effect metadata appears near, to spot the unique crackling/blue effect.
                    var effectMetaShadowHits = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    foreach (var c in shadowCandidates)
                    {
                        var seenForShadow = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var ef in effectObjects)
                        {
                            if (ef.Position.Distance(c.Position) <= 12f)
                            {
                                string em = ef.Metadata ?? string.Empty;
                                if (!string.IsNullOrEmpty(em) && seenForShadow.Add(em))
                                    effectMetaShadowHits[em] = effectMetaShadowHits.TryGetValue(em, out int cnt) ? cnt + 1 : 1;
                            }
                        }
                    }

                    bool hasSharedMetadataGroup = metaCounts.Values.Any(v => v >= 2);
                    NetworkObject bestShadow = null;
                    int bestScore = 0;
                    foreach (var c in shadowCandidates)
                    {
                        int score = 0;
                        string cm = c.Metadata ?? string.Empty;
                        if (hasSharedMetadataGroup && metaCounts.TryGetValue(cm, out int mc) && mc == 1)
                            score += 100;

                        if (c is Monster cmMon && cmMon.Auras != null)
                        {
                            foreach (var a in cmMon.Auras)
                            {
                                string an = (a?.InternalName ?? string.Empty) + " " + (a?.Name ?? string.Empty);
                                if (an.Contains("blue", StringComparison.OrdinalIgnoreCase) ||
                                    an.Contains("safe", StringComparison.OrdinalIgnoreCase) ||
                                    an.Contains("crackle", StringComparison.OrdinalIgnoreCase) ||
                                    an.Contains("lightning", StringComparison.OrdinalIgnoreCase) ||
                                    an.Contains("yama", StringComparison.OrdinalIgnoreCase))
                                {
                                    score += 80;
                                }
                            }
                        }

                        foreach (var ef in effectObjects)
                        {
                            float efDist = ef.Position.Distance(c.Position);
                            if (efDist <= 3f)
                                score += 200;
                            if (efDist <= 12f)
                            {
                                string em = ef.Metadata ?? string.Empty;
                                if (effectMetaShadowHits.TryGetValue(em, out int hits) && hits == 1)
                                    score += 90;
                                if (em.Contains("blue", StringComparison.OrdinalIgnoreCase) ||
                                    em.Contains("safe", StringComparison.OrdinalIgnoreCase) ||
                                    em.Contains("crackle", StringComparison.OrdinalIgnoreCase) ||
                                    em.Contains("spark", StringComparison.OrdinalIgnoreCase))
                                    score += 60;
                            }
                        }

                        if (score > bestScore)
                        {
                            bestScore = score;
                            bestShadow = c;
                        }
                    }

                    if (nowMs - _lastYamaDiagMs >= 2000)
                    {
                        _lastYamaDiagMs = nowMs;
                        string shadowList = string.Join(" | ", shadowCandidates.Take(8).Select(s => $"{s.GetType().Name}:{s.Metadata}@{s.Position}"));
                        string effectList = string.Join(" | ", effectObjects.Take(8).Select(e => $"{e.Metadata}@{e.Position}"));
                        Log.InfoFormat("[ForbiddenRitesRoutine] [YamaPhaseDiag] shadows={0} effects={1} bestScore={2} best='{3}' pos={4} | S=[{5}] | E=[{6}]",
                            shadowCandidates.Count, effectObjects.Count, bestScore, bestShadow?.Metadata ?? "none", bestShadow?.Position ?? Vector2i.Zero, shadowList, effectList);
                    }

                    if (bestShadow != null && bestScore > 0)
                    {
                        safePos = bestShadow.Position;
                        _lastYamaSafePos = safePos;
                        _lastYamaSafeSetMs = nowMs;
                        return true;
                    }
                }
                else
                {
                    if (_lastYamaSafePos != Vector2i.Zero && (nowMs - _lastYamaSafeSetMs) <= 4500)
                    {
                        var activeYama = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                            ?.FirstOrDefault(m => m != null && m.IsValid && !m.IsDead &&
                                                  m.Metadata != null && m.Metadata.Equals("Metadata/Monsters/YamaBoss/YamaBoss", StringComparison.OrdinalIgnoreCase));
                        bool yamaTargetable = activeYama != null && activeYama.IsTargetable &&
                                              activeYama.GetStat(StatTypeGGG.CannotBeDamaged) == 0 &&
                                              activeYama.GetStat(StatTypeGGG.BaseCannotBeDamaged) == 0;
                        if (!yamaTargetable)
                        {
                            safePos = _lastYamaSafePos;
                            return true;
                        }
                        _lastYamaSafePos = Vector2i.Zero;
                    }
                    if (forceDiagLog && nowMs - _lastYamaDiagMs >= 2000)
                    {
                        _lastYamaDiagMs = nowMs;
                        string sampleEffects = string.Join(", ", effectObjects.Take(6).Select(e => $"{e.Metadata}@{e.Position}"));
                        Log.InfoFormat("[ForbiddenRitesRoutine] [YamaPhaseDiag] phasingBoss active: shadows={0} effects={1} [{2}]",
                            shadowCandidates.Count, effectObjects.Count, sampleEffects);
                    }
                }
            }
            catch { }
            return false;
        }

        public static bool IsPositionInGroundHazard(Vector2i pos)
        {
            if (pos == Vector2i.Zero)
                return false;
            try
            {
                var objects = LokiPoe.ObjectManager.Objects;
                if (objects == null)
                    return false;
                foreach (NetworkObject obj in objects)
                {
                    if (obj == null || !obj.IsValid || obj == LokiPoe.Me || obj is Monster)
                        continue;
                    string meta = obj.Metadata ?? string.Empty;
                    if (string.IsNullOrEmpty(meta))
                        continue;
                    float dist = pos.Distance(obj.Position);
                    float groundEffectRadius = 16f + (float)(LokiPoe.Random.NextDouble() * 5.0 - 2.5);
                    if (dist <= groundEffectRadius)
                    {
                        for (int i = 0; i < StandaloneGroundEffectSubstrings.Length; i++)
                        {
                            if (meta.Contains(StandaloneGroundEffectSubstrings[i], StringComparison.OrdinalIgnoreCase))
                                return true;
                        }
                    }
                    float explosionRadius = 18f + (float)(LokiPoe.Random.NextDouble() * 5.0 - 2.5);
                    if (dist <= explosionRadius)
                    {
                        for (int i = 0; i < ThreatSenseExplosionSubstrings.Length; i++)
                        {
                            if (meta.Contains(ThreatSenseExplosionSubstrings[i], StringComparison.OrdinalIgnoreCase))
                                return true;
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        public delegate bool HazardSpotFinder(Vector2i myPos, Vector2i threatPos, int distance, out Vector2i spot);

        public static bool TryResolveHazardEscapeWithWallFallback(
            Vector2i myPos,
            Vector2i hazardPos,
            int kiteDistance,
            int wiggleDistance,
            bool isUrgentHazard,
            HazardSpotFinder tryKite,
            HazardSpotFinder tryWiggle,
            out Vector2i safeSpot,
            out bool urgentExplosion)
        {
            safeSpot = Vector2i.Zero;
            urgentExplosion = false;

            if (tryKite != null && tryKite(myPos, hazardPos, kiteDistance, out safeSpot) && safeSpot != Vector2i.Zero)
            {
                urgentExplosion = isUrgentHazard;
                return true;
            }

            if (tryWiggle != null)
            {
                if (tryWiggle(myPos, hazardPos, wiggleDistance, out safeSpot) && safeSpot != Vector2i.Zero)
                {
                    urgentExplosion = isUrgentHazard;
                    return true;
                }

                int tighterWiggle = Math.Min(12, wiggleDistance);
                if (tighterWiggle < wiggleDistance &&
                    tryWiggle(myPos, hazardPos, tighterWiggle, out safeSpot) &&
                    safeSpot != Vector2i.Zero)
                {
                    urgentExplosion = isUrgentHazard;
                    return true;
                }
            }

            return false;
        }

        public static bool TryEvaluateSectionAHazardEscape(
            Vector2i myPos,
            Vector2i hazardPos,
            float distance,
            string metadata,
            string name,
            bool isMonster,
            float explosionCheckRadius,
            float urgentExplosionRadius,
            float groundDotRadius,
            HazardSpotFinder tryKite,
            HazardSpotFinder tryWiggle,
            out Vector2i safeSpot,
            out bool urgentExplosion)
        {
            safeSpot = Vector2i.Zero;
            urgentExplosion = false;

            string meta = metadata ?? string.Empty;
            string objName = name ?? string.Empty;
            if (string.IsNullOrEmpty(meta) && string.IsNullOrEmpty(objName))
                return false;

            if (distance <= explosionCheckRadius)
            {
                for (int i = 0; i < ThreatSenseExplosionSubstrings.Length; i++)
                {
                    string token = ThreatSenseExplosionSubstrings[i];
                    if (meta.Contains(token, StringComparison.OrdinalIgnoreCase) ||
                        objName.Contains(token, StringComparison.OrdinalIgnoreCase))
                    {
                        bool isUrgentHazard = distance <= urgentExplosionRadius;
                        if (TryResolveHazardEscapeWithWallFallback(
                                myPos,
                                hazardPos,
                                24,
                                20,
                                isUrgentHazard,
                                tryKite,
                                tryWiggle,
                                out safeSpot,
                                out urgentExplosion))
                        {
                            return true;
                        }
                        break;
                    }
                }
            }

            if (!isMonster && distance <= groundDotRadius)
            {
                for (int i = 0; i < StandaloneGroundEffectSubstrings.Length; i++)
                {
                    if (meta.Contains(StandaloneGroundEffectSubstrings[i], StringComparison.OrdinalIgnoreCase))
                    {
                        if (TryResolveHazardEscapeWithWallFallback(
                                myPos,
                                hazardPos,
                                20,
                                18,
                                false,
                                tryKite,
                                tryWiggle,
                                out safeSpot,
                                out _))
                        {
                            return true;
                        }
                        break;
                    }
                }
            }

            return false;
        }

        public static bool TryEvaluateSectionBDeployedEffectEscape(
            Vector2i myPos,
            Vector2i effectCenter,
            float radius,
            bool isActive,
            HazardSpotFinder tryKite,
            HazardSpotFinder tryWiggle,
            out Vector2i safeSpot,
            out bool urgentExplosion)
        {
            safeSpot = Vector2i.Zero;
            urgentExplosion = false;

            if (!isActive || radius <= 0f || radius > 80f)
                return false;

            float safeRadius = radius + 7f;
            float distToCenter = myPos.Distance(effectCenter);
            if (distToCenter > safeRadius)
                return false;

            bool isUrgentDeployed = distToCenter <= Math.Max(16f, radius * 0.65f);
            int kiteDist = (int)Math.Ceiling(safeRadius + 8f);
            int wiggleDist = Math.Clamp((int)Math.Ceiling(safeRadius + 4f), 12, 24);
            return TryResolveHazardEscapeWithWallFallback(
                myPos,
                effectCenter,
                kiteDist,
                wiggleDist,
                isUrgentDeployed,
                tryKite,
                tryWiggle,
                out safeSpot,
                out urgentExplosion);
        }

        public static bool TryFindGroundHazardEscape(Vector2i myPos, out Vector2i safeSpot, out bool urgentExplosion)
        {
            safeSpot = Vector2i.Zero;
            urgentExplosion = false;
            var objects = LokiPoe.ObjectManager.Objects;
            if (objects == null)
                return false;

            // Instant escape if standing inside a lethal River Hag Drowning Orb (tangle_drowning / drowning aura)
            try
            {
                bool hasDrowningDebuff = LokiPoe.Me?.Auras != null && LokiPoe.Me.Auras.Any(a =>
                    a != null &&
                    ((a.InternalName != null && a.InternalName.Contains("drown", StringComparison.OrdinalIgnoreCase)) ||
                     (a.Name != null && a.Name.Contains("drown", StringComparison.OrdinalIgnoreCase))));
                if (hasDrowningDebuff)
                {
                    var threatSource = objects
                        .Where(o => o != null && o.IsValid && o != LokiPoe.Me && o.Distance <= 35f &&
                                    ((o.Metadata != null && (o.Metadata.Contains("Drown", StringComparison.OrdinalIgnoreCase) ||
                                                             o.Metadata.Contains("Water", StringComparison.OrdinalIgnoreCase) ||
                                                             o.Metadata.Contains("Hag", StringComparison.OrdinalIgnoreCase))) ||
                                     (o is Monster m && m.IsAliveHostile)))
                        .OrderBy(o => o.Distance)
                        .FirstOrDefault();
                    Vector2i awayFrom = threatSource != null ? threatSource.Position : myPos + new Vector2i(10, 0);
                    if (TryResolveHazardEscapeWithWallFallback(
                            myPos,
                            awayFrom,
                            32,
                            20,
                            true,
                            (Vector2i p, Vector2i t, int d, out Vector2i s) => TryGetKitePosition(p, t, d, out s),
                            (Vector2i p, Vector2i t, int d, out Vector2i s) => TryGetWigglePosition(p, t, d, out s),
                            out safeSpot,
                            out urgentExplosion))
                    {
                        return true;
                    }
                }
            }
            catch { }

            Vector2i nearestHostilePos = Vector2i.Zero;
            float nearestHostileDist = float.MaxValue;
            Vector2i nearestElitePos = Vector2i.Zero;
            float nearestEliteDist = float.MaxValue;
            Vector2i closeGenericEffectPos = Vector2i.Zero;
            float closeGenericEffectDist = float.MaxValue;

            foreach (NetworkObject obj in objects)
            {
                if (obj == null || !obj.IsValid || obj == LokiPoe.Me)
                    continue;
                if (obj is Player)
                    continue;
                if (obj is Monster friendlyMon && (friendlyMon.IsFriendly || friendlyMon.Reaction == Reaction.Friendly))
                    continue;
                bool isUniqueObj = obj is Monster uMon && uMon.Rarity == Rarity.Unique;
                if (obj.Distance > (isUniqueObj ? 95f : 45f))
                    continue;

                // Never treat living hostile monsters (especially Unique bosses!) as ThreatSense entity-path hazards (Section A),
                // but DO still inspect their ActorComponent.TryGetDeployedEffects (Section B) for boss slam/AoE ground telegraphs!
                bool skipEntityPathCheck = false;
                if (obj is Monster mon)
                {
                    if (mon.IsAliveHostile && mon.Distance < nearestHostileDist)
                    {
                        nearestHostileDist = mon.Distance;
                        nearestHostilePos = mon.Position;
                    }
                    if (mon.IsAliveHostile && mon.Rarity >= Rarity.Rare && mon.Distance <= 95f)
                    {
                        if (mon.Distance < nearestEliteDist)
                        {
                            nearestEliteDist = mon.Distance;
                            nearestElitePos = mon.Position;
                        }
                    }

                    if (mon.Rarity == Rarity.Unique)
                    {
                        skipEntityPathCheck = true;
                    }
                    else if (!mon.IsAliveHostile)
                    {
                        // Never treat dead monster corpses (e.g. Drowned Crawler) as ThreatSense hazards
                        continue;
                    }
                    else if ((mon.Metadata == null || (!mon.Metadata.Contains("Volatile", StringComparison.OrdinalIgnoreCase) &&
                                                       !mon.Metadata.Contains("Crystal", StringComparison.OrdinalIgnoreCase) &&
                                                       !mon.Metadata.Contains("Bearer", StringComparison.OrdinalIgnoreCase) &&
                                                       !mon.Metadata.Contains("FungalBurstDaemon", StringComparison.OrdinalIgnoreCase) &&
                                                       !mon.Metadata.Contains("ObsidianStorm", StringComparison.OrdinalIgnoreCase) &&
                                                       !mon.Metadata.Contains("OrbitTornado", StringComparison.OrdinalIgnoreCase))) &&
                             (mon.Name == null || !mon.Name.Contains("Volatile", StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }
                }

                // A. Check ThreatSense ground explosion / volatile entity paths & standalone ground DoT effects
                string meta = obj.Metadata ?? string.Empty;
                string objName = obj.Name ?? string.Empty;
                if (obj is Effect && obj.Distance <= 10f && obj.Distance < closeGenericEffectDist)
                {
                    closeGenericEffectDist = obj.Distance;
                    closeGenericEffectPos = obj.Position;
                }
                if (!skipEntityPathCheck && (!string.IsNullOrEmpty(meta) || !string.IsNullOrEmpty(objName)))
                {
                    float explosionCheckDist = 22f + (float)(LokiPoe.Random.NextDouble() * 5.0 - 2.5);
                    float urgentExplosionDist = 16f + (float)(LokiPoe.Random.NextDouble() * 5.0 - 2.5);
                    float groundDotDist = 14f + (float)(LokiPoe.Random.NextDouble() * 5.0 - 2.5);
                    if (TryEvaluateSectionAHazardEscape(
                            myPos,
                            obj.Position,
                            obj.Distance,
                            meta,
                            objName,
                            obj is Monster,
                            explosionCheckDist,
                            urgentExplosionDist,
                            groundDotDist,
                            (Vector2i p, Vector2i t, int d, out Vector2i s) => TryGetKitePosition(p, t, d, out s),
                            (Vector2i p, Vector2i t, int d, out Vector2i s) => TryGetWigglePosition(p, t, d, out s),
                            out safeSpot,
                            out urgentExplosion))
                    {
                        return true;
                    }
                }

                // B. Check ActorComponent deployed ground effects
                try
                {
                    var actor = obj.Components?.ActorComponent;
                    if (actor == null || !actor.TryGetDeployedEffects(out var effects) || effects == null)
                        continue;

                    foreach (var fx in effects)
                    {
                        if (fx == null)
                            continue;
                        var geom = fx.Geometry;
                        if (geom == null)
                            continue;
                        float radius = geom.Radius ?? geom.BaseRadius ?? 0f;
                        if (TryEvaluateSectionBDeployedEffectEscape(
                                myPos,
                                fx.Destination,
                                radius,
                                geom.IsActive,
                                (Vector2i p, Vector2i t, int d, out Vector2i s) => TryGetKitePosition(p, t, d, out s),
                                (Vector2i p, Vector2i t, int d, out Vector2i s) => TryGetWigglePosition(p, t, d, out s),
                                out safeSpot,
                                out urgentExplosion))
                        {
                            return true;
                        }
                    }
                }
                catch
                {
                    // Guard against transient native pointer invalidation on deployed ground effects
                }
            }

            // C. Active ground-degen aura fallback: if we are currently taking ground DoT damage, step off the patch
            var auras = LokiPoe.Me?.Auras;
            if (auras != null)
            {
                foreach (var aura in auras)
                {
                    if (aura == null)
                        continue;
                    string intName = aura.InternalName ?? string.Empty;
                    bool isGroundOrBeamHazard = LichDecayRoutineConfig.Current.IsBeamHazardAura(intName);
                    if (!isGroundOrBeamHazard)
                    {
                        for (int i = 0; i < GroundDegenAuraSubstrings.Length; i++)
                        {
                            if (intName.Contains(GroundDegenAuraSubstrings[i], StringComparison.OrdinalIgnoreCase))
                            {
                                isGroundOrBeamHazard = true;
                                break;
                            }
                        }
                    }

                    if (isGroundOrBeamHazard)
                    {
                        Vector2i threatAnchor = nearestHostilePos != Vector2i.Zero ? nearestHostilePos : myPos;
                        if (TryGetKitePosition(myPos, threatAnchor, 20, out safeSpot) ||
                            TryGetWigglePosition(myPos, threatAnchor, 20, out safeSpot))
                            return true;
                    }
                }
            }

            // D. Boss / Rare unnamed ground-telegraph Effect guard (e.g. falling pillars, slams using generic Metadata/Effects/Effect <= 10f):
            // Never trigger urgent dodge rolls solely from generic Effects (e.g. Sigil of Power, Asala's Sandstorm shield, Contagion)
            // just because a Unique boss is in range, and never pull the player out of Asala's Sandstorm shield.
            if (nearestElitePos != Vector2i.Zero && closeGenericEffectPos != Vector2i.Zero &&
                !TryGetAsalaSandstormShieldAnchor(myPos, out _))
            {
                bool lowPoolsForGenericEffect = LokiPoe.Me.HealthPercent < 65f ||
                    (LokiPoe.Me.EnergyShieldMax > 0 && LokiPoe.Me.EnergyShieldPercent < 30f);
                if (lowPoolsForGenericEffect && closeGenericEffectDist <= 5f)
                {
                    Vector2i anchor = closeGenericEffectPos == myPos ? nearestElitePos : closeGenericEffectPos;
                    if (TryGetKitePosition(myPos, anchor, 22, out safeSpot) ||
                        TryGetWigglePosition(myPos, anchor, 20, out safeSpot))
                    {
                        urgentExplosion = true;
                        return true;
                    }
                }
            }

            return false;
        }

        public override string ToString() => $"{Name}: {Description}";

        private static UserControl BuildGui()
        {
            var settings = ForbiddenRitesRoutineSettings.Instance;
            var root = new StackPanel { Margin = new Thickness(12) };

            root.Children.Add(new TextBlock
            {
                Text = "ForbiddenRitesRoutine — Witch Chaos DoT + Totem + Minion Combat",
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 0, 6)
            });

            root.Children.Add(new TextBlock
            {
                Text = "Auto-detects bound slots (1-13) for: Contagion, Essence Drain, Dark Effigy, Despair/Enfeeble, Unearth, Sigil of Power, Bone Offering, and Chaos Bolt / Wand skills.",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8)
            });

            AddCheck(root, "Kite away when melee monsters close inside KiteDistance", settings.EnableKiting, v => settings.EnableKiting = v);
            AddCheck(root, "Evade ground hazards (ActorComponent.TryGetDeployedEffects)", settings.AvoidGroundHazards, v => settings.AvoidGroundHazards = v);
            AddCheck(root, "Auto-deploy Dark Effigy Totem on Rare/Unique & dense packs", settings.AutoDeployDarkEffigy, v => settings.AutoDeployDarkEffigy = v);
            AddCheck(root, "Auto-cast Despair / Enfeeble on Rare & Unique monsters", settings.AutoCurseRaresAndBosses, v => settings.AutoCurseRaresAndBosses = v);
            AddCheck(root, "Auto-raise Unearth Bone Constructs from usable corpses", settings.AutoSummonUnearth, v => settings.AutoSummonUnearth = v);
            AddCheck(root, "Speedrun XP Pacing: Skip 1-2 distant Normal stragglers when on/above safe XP curve", settings.SkipIsolatedWhiteStragglersOnXpPace, v => settings.SkipIsolatedWhiteStragglersOnXpPace = v);

            // --- Ritual & Totem Sustain Controls ---
            AddCheck(root, "Sustain Dark Effigy Totems during active Ritual circles", settings.SustainTotemsInRituals, v => settings.SustainTotemsInRituals = v);
            AddCheck(root, "Totems ignore MoM + CI 50% mana floor", settings.TotemsIgnoreMomCiManaFloor, v => settings.TotemsIgnoreMomCiManaFloor = v);

            // --- Weapon Set & Content Leash Controls ---
            AddCheck(root, "Return to Weapon Set 1 after casting Set 2 skills", settings.AutoReturnToWeaponSet1, v => settings.AutoReturnToWeaponSet1 = v);
            AddCheck(root, "Enable Content Leash (prevent wandering from POIs)", settings.EnableContentLeash, v => settings.EnableContentLeash = v);
            AddIntRow(root, "Content Leash Radius (20-100):", settings.ContentLeashRadius, v => settings.ContentLeashRadius = v);

            AddIntRow(root, "Combat Engagement Range (20-90):", settings.CombatRange, v => settings.CombatRange = v);
            AddIntRow(root, "Max Spell Cast Range (15-70):", settings.MaxCastRange, v => settings.MaxCastRange = v);
            AddIntRow(root, "Melee Kite Distance (6-28):", settings.KiteDistance, v => settings.KiteDistance = v);

            return new UserControl { Content = root, HorizontalAlignment = HorizontalAlignment.Stretch };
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
            row.Children.Add(new Label { Content = labelText, Width = 240 });
            var tb = new TextBox { Text = initial.ToString(), Width = 70 };
            tb.TextChanged += (_, _) =>
            {
                if (int.TryParse(tb.Text, out int v))
                    onChange(v);
            };
            row.Children.Add(tb);
            parent.Children.Add(row);
        }
    }
}
