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


    public partial class ForbiddenRitesRoutine
    {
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
                                                      IsRoleCrossbowReload(e, s) ||
                                                      !PassesWalkThenStrikeConditions(e, s))))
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

            // 5. Fallback to bound offensive skill slots (exclude any skill blocked by SkillPriority role or entry conditions)
            var fallbackSkill = boundSkills
                .Where(s => s != null && s.CanUse && s.IsOffensive &&
                            (s.ManaCost <= 0 || ctx.PlayerMana >= s.ManaCost) &&
                            (!s.RequiresWeaponSwap || ctx.NowMs - ctx.LastWeaponSwapMs >= weaponSwapGuardMs) &&
                            (!s.IsCrossbowAmmo || ctx.NowMs - ctx.LastCrossbowAmmoSwapMs >= crossbowGuardMs) &&
                            !orderedEntries.Any(e => MatchesPriorityEntry(s, e) &&
                                                     (IsRoleBuffOrGuard(e.Role) ||
                                                      IsRoleMobilityOrGapClose(e.Role) ||
                                                      IsRoleCrossbowReload(e, s) ||
                                                      !PassesEntryConditions(e, s, ctx, crossbowGuardMs, weaponSwapGuardMs))))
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
            string executedSkillName = decision.SkillName;
            string executedMatchedEntry = decision.MatchedEntrySkillName;
            bool executedWeaponSwapDelay = decision.RequiresWeaponSwapDelay;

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
                        if (executed)
                        {
                            // Bug #5 fix: record cooldown/swap bookkeeping against the actual executed fallback skill, not the failed primary decision.
                            var fbSkill = LokiPoe.InGameState.SkillBarHud.Slot(fallbackBasicSlot);
                            executedSkillName = fbSkill?.Name ?? string.Empty;
                            executedMatchedEntry = null;
                            executedWeaponSwapDelay = false;
                        }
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

            if (!string.IsNullOrWhiteSpace(executedSkillName))
                _genericSkillLastCastMs[executedSkillName] = nowMs;
            if (!string.IsNullOrWhiteSpace(executedMatchedEntry))
                _genericSkillLastCastMs[executedMatchedEntry] = nowMs;

            if (executedWeaponSwapDelay)
            {
                _lastWeaponSwapMs = nowMs;
                int swapDelay = Math.Max(250, plan?.WeaponSwapGuardMs ?? 250);
                await Coroutine.Sleep(swapDelay);
                if (!IsInputSafe())
                    return LogicResult.Unprovided;
            }

            return LogicResult.Provided;
        }

    }
}
