using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.GameData;
using DreamPoeBot.Loki.Game.Objects;

namespace ForbiddenRitesSuite.Bot
{
    /// <summary>
    /// Evaluates, filters, and manages Waystones (T1-T16) according to the Hybrid Progression plan:
    /// - Tier-scaled auto-progression (T1 -> T2 -> T3+)
    /// - Strict identification feasibility guard (unidentified non-corrupted Waystones cannot be slotted without a Wisdom Scroll)
    /// - Lethal modifier blacklist
    /// - Stock caps (max 3 per low tier)
    /// </summary>
    public static class WaystoneManager
    {
        public const int LowTierStockCap = 3;
        public const int T11GearingBreakpoint = 11;

        private static readonly object BlacklistLock = new object();
        private static readonly HashSet<StatTypeGGG> RuntimeBlacklistedMapStats = new HashSet<StatTypeGGG>();
        private static bool _hydratedFromLearner;

        private static void EnsureHydratedFromLearnerLocked()
        {
            if (_hydratedFromLearner)
                return;
            _hydratedFromLearner = true;
            try
            {
                foreach (string name in BotLearnerService.GetPersistedBlacklistedMapStats())
                {
                    if (!string.IsNullOrWhiteSpace(name) &&
                        Enum.TryParse<StatTypeGGG>(name.Trim(), ignoreCase: true, out var st))
                    {
                        RuntimeBlacklistedMapStats.Add(st);
                    }
                }
            }
            catch { }
        }

        private static readonly string[] LethalModSubstrings =
        {
            "cannot regenerate",
            "no regeneration",
            "reflect",
            "temporal chains",
            "less recovery",
            "reduced recovery",
            "cannot recharge",
            "no energy shield",
            "slower start of energy shield",
            "no_life_or_mana_regeneration",
            "maximum player resistances",
            "-max",
            "immune to chaos",
            "immune to curses",
            "hexproof",
            "deal no damage",
            "mana siphon",
            "marked for death",
            "grasping vine",
            "less movement and skill speed",
            "eat the souls"
        };

        private static readonly string[] FatalDeathStatCandidates =
        {
            "AdditionalMaximumAll",
            "MaximumPlayerResistances",
            "MapPlayersResistAllPct",
            "Penetrat",
            "ReduceEnemy",
            "CannotRegenerate",
            "NoRegeneration",
            "NoLifeOrManaRegeneration",
            "LessRecovery",
            "RecoveryRate",
            "RecoverySpeedPosPctFinal",
            "NoEnergyShield",
            "ArmourEvasionEnergyShieldAreZero",
            "BloodMagicKeystone",
            "TemporalChains",
            "ElementalWeakness",
            "Vulnerability",
            "Despair",
            "Reflect",
            "MonstersCriticalStrike",
            "MonsterCritical",
            "AlwaysCrit",
            "ToGainAsLightning",
            "ToGainAsCold",
            "ToGainAsFire",
            "ToGainAsChaos",
            "ExtraChaos",
            "ExtraLightning",
            "ExtraCold",
            "ExtraFire",
            "PoisonedWhileMoving",
            "CorruptBlood",
            "BurningGround",
            "IgnitedGround",
            "ChilledGround",
            "ShockedGround",
            "GroundFire",
            "ManaSiphoning",
            "DealNoDamage",
            "MarkedForDeath",
            "GraspingVine",
            "SoulEater",
            "CooldownSpeedPosPctFinal",
            "CooldownRecovery",
            "ActionSpeed",
            "AdditionalPlayerMaximumResistances",
            "PenetrateElementalResistances"
        };

        public static IReadOnlyCollection<StatTypeGGG> GetRuntimeBlacklistedStats()
        {
            lock (BlacklistLock)
            {
                EnsureHydratedFromLearnerLocked();
                return RuntimeBlacklistedMapStats.ToList();
            }
        }

        public static void ClearRuntimeBlacklistedStats()
        {
            lock (BlacklistLock)
            {
                _hydratedFromLearner = true;
                RuntimeBlacklistedMapStats.Clear();
            }
        }

        private static bool IsSignedStatDangerousAtValue(StatTypeGGG stat, int val)
        {
            if (val == 0)
                return false;

            string sName = stat.ToString();
            if (sName.Contains("MaximumPlayerResistances", StringComparison.OrdinalIgnoreCase))
            {
                return sName.Contains("Reduced", StringComparison.OrdinalIgnoreCase) || val < 0;
            }

            if (sName.Contains("AdditionalMaximum", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(sName, "MapPlayersResistAllPct", StringComparison.OrdinalIgnoreCase) ||
                sName.Contains("RecoverySpeedPosPctFinal", StringComparison.OrdinalIgnoreCase) ||
                (sName.Contains("RecoveryRate", StringComparison.OrdinalIgnoreCase) &&
                 !sName.Contains("Less", StringComparison.OrdinalIgnoreCase) &&
                 !sName.Contains("Reduced", StringComparison.OrdinalIgnoreCase)) ||
                sName.Contains("CooldownSpeedPosPctFinal", StringComparison.OrdinalIgnoreCase) ||
                (sName.Contains("CooldownRecovery", StringComparison.OrdinalIgnoreCase) &&
                 !sName.Contains("Less", StringComparison.OrdinalIgnoreCase) &&
                 !sName.Contains("Reduced", StringComparison.OrdinalIgnoreCase)) ||
                (sName.Contains("ActionSpeed", StringComparison.OrdinalIgnoreCase) &&
                 !sName.Contains("Monster", StringComparison.OrdinalIgnoreCase)))
            {
                return val < 0;
            }

            if (sName.Contains("ActionSpeed", StringComparison.OrdinalIgnoreCase) &&
                sName.Contains("Monster", StringComparison.OrdinalIgnoreCase))
            {
                return val > 0;
            }

            return true;
        }

        private static bool IsLethalWaystoneModGuardEnabled()
        {
            try
            {
                return ForbiddenRitesSettings.Instance?.EnableLethalWaystoneModGuard ?? true;
            }
            catch
            {
                return true;
            }
        }

        public static int RecordFatalMapDeathMods(IDictionary<StatTypeGGG, int> mapMods)
            => RecordFatalMapDeathMods(mapMods, IsLethalWaystoneModGuardEnabled());

        public static int RecordFatalMapDeathMods(IDictionary<StatTypeGGG, int> mapMods, bool enableLethalGuard)
        {
            if (mapMods == null || mapMods.Count == 0 || !enableLethalGuard)
                return 0;

            int recorded = 0;
            var toPersist = new List<string>();

            lock (BlacklistLock)
            {
                EnsureHydratedFromLearnerLocked();
                foreach (var kvp in mapMods)
                {
                    if (kvp.Value == 0)
                        continue;

                    if (!IsSignedStatDangerousAtValue(kvp.Key, kvp.Value))
                        continue;

                    string sName = kvp.Key.ToString();
                    bool isCandidate = IsInherentLethalStat(kvp.Key, kvp.Value);
                    if (!isCandidate)
                    {
                        foreach (string cand in FatalDeathStatCandidates)
                        {
                            if (sName.Contains(cand, StringComparison.OrdinalIgnoreCase))
                            {
                                isCandidate = true;
                                break;
                            }
                        }
                    }

                    if (isCandidate && RuntimeBlacklistedMapStats.Add(kvp.Key))
                    {
                        recorded++;
                        toPersist.Add(sName);
                    }
                }
            }

            foreach (string statName in toPersist)
            {
                try { BotLearnerService.AddPersistedBlacklistedMapStat(statName); } catch { }
            }

            return recorded;
        }

        public static bool IsInherentLethalStat(StatTypeGGG stat, int val)
        {
            if (val == 0)
                return false;

            string sName = stat.ToString();

            // 1. Max-res penalties & global player resist penalties (e.g. AdditionalMaximumAllResistancesPct < 0, MapPlayersResistAllPct < 0)
            if ((sName.Contains("MaximumPlayerResistances", StringComparison.OrdinalIgnoreCase) &&
                 (sName.Contains("Reduced", StringComparison.OrdinalIgnoreCase) || val < 0)) ||
                (sName.Contains("AdditionalMaximum", StringComparison.OrdinalIgnoreCase) &&
                 sName.Contains("Resistance", StringComparison.OrdinalIgnoreCase) && val < 0) ||
                (string.Equals(sName, "MapPlayersResistAllPct", StringComparison.OrdinalIgnoreCase) && val <= -15))
            {
                return true;
            }

            // 2. No regeneration / zero Energy Shield / Blood Magic keystone (bricks Hybrid Life+ES Witch)
            if (sName.Contains("CannotRegenerate", StringComparison.OrdinalIgnoreCase) ||
                sName.Contains("NoRegeneration", StringComparison.OrdinalIgnoreCase) ||
                sName.Contains("NoLifeOrManaRegeneration", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(sName, "MapPlayerNoEnergyShield", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(sName, "MapPlayerArmourEvasionEnergyShieldAreZero", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(sName, "MapPlayerHasBloodMagicKeystone", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // 3. Less life/mana/ES recovery rate (e.g. MapPlayerLifeAndEsRecoverySpeedPosPctFinal < 0)
            if (sName.Contains("LessRecovery", StringComparison.OrdinalIgnoreCase) ||
                (string.Equals(sName, "MapPlayerLifeAndEsRecoverySpeedPosPctFinal", StringComparison.OrdinalIgnoreCase) && val < 0) ||
                (sName.Contains("RecoveryRate", StringComparison.OrdinalIgnoreCase) &&
                 (sName.Contains("Less", StringComparison.OrdinalIgnoreCase) ||
                  sName.Contains("Reduced", StringComparison.OrdinalIgnoreCase) ||
                  val < 0)))
            {
                return true;
            }

            // 4. Temporal Chains curse
            if (sName.Contains("TemporalChains", StringComparison.OrdinalIgnoreCase))
                return true;

            // 5. Damage reflection
            if (sName.Contains("Reflect", StringComparison.OrdinalIgnoreCase) &&
                !sName.Contains("CannotTakeReflectedDamage", StringComparison.OrdinalIgnoreCase) &&
                (sName.Contains("Damage", StringComparison.OrdinalIgnoreCase) ||
                 sName.Contains("Elemental", StringComparison.OrdinalIgnoreCase) ||
                 sName.Contains("Chaos", StringComparison.OrdinalIgnoreCase) ||
                 sName.Contains("Spell", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            // 6. Chaos / Curse immunity (bricks Witch ED/Contagion + Despair)
            if ((sName.Contains("Chaos", StringComparison.OrdinalIgnoreCase) && sName.Contains("Immune", StringComparison.OrdinalIgnoreCase)) ||
                (sName.Contains("Curse", StringComparison.OrdinalIgnoreCase) &&
                 (sName.Contains("Immune", StringComparison.OrdinalIgnoreCase) || sName.Contains("Unaffected", StringComparison.OrdinalIgnoreCase))) ||
                sName.Contains("Hexproof", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // 7. PoE2 0.5.5h lethal/bricking Waystone mechanics (Mana Siphoning, 3/10s No Damage, Marked for Death, Grasping Vines)
            if (sName.Contains("ManaSiphoning", StringComparison.OrdinalIgnoreCase) ||
                sName.Contains("DealNoDamage", StringComparison.OrdinalIgnoreCase) ||
                sName.Contains("MarkedForDeath", StringComparison.OrdinalIgnoreCase) ||
                sName.Contains("GraspingVine", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // 8. High-spike 1-portal killers (+180%+ monster crit chance, >=10% ele penetration)
            if ((string.Equals(sName, "MapMonstersCriticalStrikeChancePosPct", StringComparison.OrdinalIgnoreCase) && val >= 180) ||
                (string.Equals(sName, "MapMonstersPenetrateElementalResistancesPct", StringComparison.OrdinalIgnoreCase) && val >= 10))
            {
                return true;
            }

            return false;
        }

        public static bool IsWaystone(Item item)
        {
            if (item == null || !item.IsValid)
                return false;

            try
            {
                string cls = item.Class ?? string.Empty;
                string name = item.FullName ?? item.Name ?? string.Empty;
                return string.Equals(cls, "Map", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Waystone", StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is NullReferenceException)
            {
                return false;
            }
        }

        public static bool CanUseDirectlyInMapDevice(Item item)
        {
            if (!IsWaystone(item))
                return false;

            // In PoE2, Magic/Rare/Unique Waystones (even if corrupted) MUST be identified before slotting into the Map Device.
            try
            {
                return item.IsIdentified || item.Rarity == Rarity.Normal;
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is NullReferenceException)
            {
                return false;
            }
        }

        public static bool CanIdentifyOrUseInMapDevice(Item item, bool allowUnidentified)
        {
            if (!IsWaystone(item))
                return false;
            if (CanUseDirectlyInMapDevice(item))
                return true;
            if (!allowUnidentified)
                return false;

            try
            {
                return !item.IsCorrupted && !item.IsMirrored;
            }
            catch
            {
                return false;
            }
        }

        public static bool HasWisdomScroll(IEnumerable<Item> items)
        {
            if (items == null) return false;
            foreach (var i in items)
            {
                if (i == null || !i.IsValid) continue;
                try
                {
                    if (string.Equals(i.Name, "Scroll of Wisdom", StringComparison.OrdinalIgnoreCase) && i.StackCount > 0)
                        return true;
                }
                catch { }
            }
            return false;
        }

        public static int GetWaystoneTier(Item item)
        {
            if (item == null || !item.IsValid) return 0;
            try
            {
                int extracted = Poe2LootTriageEngine.ExtractWaystoneTier(item);
                return extracted > 0 ? extracted : 1;
            }
            catch
            {
                return 1;
            }
        }

        public static bool IsInstilled(Item item)
        {
            if (!IsWaystone(item))
                return false;
            try
            {
                if (item.Stats != null && item.Stats.Any(s =>
                    s.Key.ToString().Contains("AfflictionEverywhere", StringComparison.OrdinalIgnoreCase) ||
                    s.Key.ToString().Contains("EndgameAfflictionReward", StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }
                if (item.Affixes != null && item.Affixes.Any(a =>
                    (a?.DisplayName ?? a?.InternalName ?? string.Empty).Contains("Instilled", StringComparison.OrdinalIgnoreCase) ||
                    (a?.DisplayName ?? a?.InternalName ?? string.Empty).Contains("Delirious", StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }
            }
            catch { }
            return false;
        }

        public static bool IsLethalModifierText(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return false;

            if (WaystoneDangerThresholds.EvaluateModText(text) == WaystoneDangerLevel.Dangerous)
                return true;

            foreach (string lethalSub in LethalModSubstrings)
            {
                if (text.Contains(lethalSub, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        public static bool HasLethalModifierSnapshot(
            bool isIdentified,
            bool isCorrupted,
            Rarity rarity,
            IEnumerable<KeyValuePair<StatTypeGGG, int>> stats,
            IEnumerable<(string DisplayName, string InternalName)> affixes,
            bool enableLethalGuard = true)
        {
            // Corrupted unidentified non-Normal Waystones can never be identified or used
            if (!isIdentified && isCorrupted && rarity != Rarity.Normal)
                return true;

            if (!enableLethalGuard)
            {
                if (stats != null)
                {
                    foreach (var kvp in stats)
                    {
                        if (kvp.Value != 0 &&
                            IsSignedStatDangerousAtValue(kvp.Key, kvp.Value) &&
                            BotLearnerService.IsModStatProvenDangerous(kvp.Key.ToString()))
                        {
                            return true;
                        }
                    }
                }
                return false;
            }

            HashSet<StatTypeGGG> blacklisted;
            lock (BlacklistLock)
            {
                EnsureHydratedFromLearnerLocked();
                blacklisted = new HashSet<StatTypeGGG>(RuntimeBlacklistedMapStats);
            }

            if (stats != null)
            {
                foreach (var kvp in stats)
                {
                    if (kvp.Value == 0)
                        continue;

                    if (IsInherentLethalStat(kvp.Key, kvp.Value))
                        return true;

                    if (blacklisted.Contains(kvp.Key) && IsSignedStatDangerousAtValue(kvp.Key, kvp.Value))
                        return true;
                }
            }

            if (affixes != null)
            {
                foreach (var affix in affixes)
                {
                    string text = $"{affix.DisplayName} {affix.InternalName}".Trim();
                    if (IsLethalModifierText(text))
                        return true;
                }
            }

            return false;
        }

        public static bool HasLethalModifier(Item item)
            => HasLethalModifier(item, IsLethalWaystoneModGuardEnabled());

        public static bool HasLethalModifier(Item item, bool enableLethalGuard)
        {
            if (item == null || !item.IsValid) return true;
            try
            {
                if (HasLethalModifierSnapshot(
                    item.IsIdentified,
                    item.IsCorrupted,
                    item.Rarity,
                    item.Stats,
                    null,
                    enableLethalGuard))
                {
                    return true;
                }

                if (enableLethalGuard && item.Affixes != null)
                {
                    foreach (var affix in item.Affixes)
                    {
                        if (affix == null) continue;
                        string text = $"{affix.DisplayName} {affix.InternalName}".Trim();
                        if (IsLethalModifierText(text))
                            return true;
                    }
                }
            }
            catch { }

            return false;
        }

        public static int GetWaystoneAffixCount(Item waystone)
        {
            if (waystone == null || !waystone.IsValid)
                return 0;
            try
            {
                return waystone.Affixes?.Count() ?? 0;
            }
            catch
            {
                return 0;
            }
        }

        public static int GetExplicitModCount(Item waystone)
        {
            if (waystone == null || !waystone.IsValid)
                return 0;
            try
            {
                if (!waystone.IsIdentified || waystone.Rarity == Rarity.Normal)
                    return 0;

                var affixes = waystone.Affixes;
                if (affixes == null)
                    return 0;

                int count = 0;
                foreach (var a in affixes)
                {
                    if (a == null)
                        continue;
                    string text = ((a.DisplayName ?? string.Empty) + " " + (a.InternalName ?? string.Empty)).Trim();
                    if (text.Contains("Instilled", StringComparison.OrdinalIgnoreCase) ||
                        text.Contains("Delirious", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    count++;
                }
                return count;
            }
            catch
            {
                return 0;
            }
        }

        public static bool NeedsExplicitModUpgrade(Item waystone, int minMods)
        {
            if (minMods <= 0 || waystone == null || !waystone.IsValid)
                return false;
            try
            {
                if (waystone.IsCorrupted || waystone.IsMirrored)
                    return false;
                if (!waystone.IsIdentified && waystone.Rarity != Rarity.Normal)
                    return false;
                return GetExplicitModCount(waystone) < minMods;
            }
            catch
            {
                return false;
            }
        }

        private static bool MeetsMinExplicitModsRequirement(Item waystone, int minExplicitMods)
        {
            if (minExplicitMods <= 0)
                return true;
            if (waystone == null || !waystone.IsValid)
                return false;
            try
            {
                if (CanUseDirectlyInMapDevice(waystone))
                    return GetExplicitModCount(waystone) >= minExplicitMods;

                // Unidentified candidate (only reached when allowUnidentified == true and not corrupted):
                // Normal has 0 mods, Magic has <=2 mods; require Rare for >=3 explicit mods.
                if (waystone.Rarity == Rarity.Normal)
                    return false;
                if (minExplicitMods >= 3)
                    return waystone.Rarity == Rarity.Rare;
                return waystone.Rarity >= Rarity.Magic;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Selects the best available Waystone from inventory matching the target tier range.
        /// Only considers unidentified non-corrupted Magic/Rare Waystones when allowUnidentified is true.
        /// When preferHighModWaystone is true (e.g. City or currency-rich biomes), 6-mod / 3-mod Waystones are prioritized.
        /// When minExplicitMods &gt; 0, only Waystones meeting that explicit modifier count (e.g. 4+ for Corrupted Nexus) are eligible.
        /// </summary>
        public static Item SelectBestWaystone(
            IEnumerable<Item> items,
            int minTier,
            int maxTier,
            bool allowUnidentified = false,
            bool preferHighModWaystone = false,
            int minExplicitMods = 0)
        {
            if (items == null) return null;

            return items
                .Where(IsWaystone)
                .Where(w => CanIdentifyOrUseInMapDevice(w, allowUnidentified))
                .Where(w =>
                {
                    int tier = GetWaystoneTier(w);
                    return tier >= minTier && tier <= maxTier && !HasLethalModifier(w) &&
                           MeetsMinExplicitModsRequirement(w, minExplicitMods);
                })
                .OrderByDescending(GetWaystoneTier)
                .ThenByDescending(w =>
                {
                    if (!preferHighModWaystone) return 0;
                    int mods = GetWaystoneAffixCount(w);
                    return mods >= 6 ? 2 : (mods >= 3 ? 1 : 0);
                })
                .ThenByDescending(w => preferHighModWaystone ? GetWaystoneAffixCount(w) : 0)
                .ThenByDescending(w => CanUseDirectlyInMapDevice(w) ? 1 : 0)
                .ThenByDescending(w => (int)w.Rarity)
                .FirstOrDefault();
        }
    }
}
