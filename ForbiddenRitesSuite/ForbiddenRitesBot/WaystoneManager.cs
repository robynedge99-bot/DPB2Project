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
            "mana siphoning",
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
                return RuntimeBlacklistedMapStats.ToList();
            }
        }

        public static void ClearRuntimeBlacklistedStats()
        {
            lock (BlacklistLock)
            {
                RuntimeBlacklistedMapStats.Clear();
            }
        }

        private static bool IsSignedStatDangerousAtValue(StatTypeGGG stat, int val)
        {
            if (val == 0)
                return false;

            string sName = stat.ToString();
            if (sName.Contains("AdditionalMaximum", StringComparison.OrdinalIgnoreCase) ||
                sName.Contains("MaximumPlayerResistances", StringComparison.OrdinalIgnoreCase) ||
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

        public static int RecordFatalMapDeathMods(IDictionary<StatTypeGGG, int> mapMods)
        {
            if (mapMods == null || mapMods.Count == 0)
                return 0;

            int added = 0;
            lock (BlacklistLock)
            {
                foreach (var kvp in mapMods)
                {
                    if (kvp.Value == 0 || !IsSignedStatDangerousAtValue(kvp.Key, kvp.Value))
                        continue;

                    string sName = kvp.Key.ToString();
                    bool isDangerousMod = IsInherentLethalStat(kvp.Key, kvp.Value);
                    if (!isDangerousMod)
                    {
                        for (int i = 0; i < FatalDeathStatCandidates.Length; i++)
                        {
                            if (sName.Contains(FatalDeathStatCandidates[i], StringComparison.OrdinalIgnoreCase))
                            {
                                isDangerousMod = true;
                                break;
                            }
                        }
                    }

                    if (isDangerousMod && RuntimeBlacklistedMapStats.Add(kvp.Key))
                        added++;
                }
            }
            return added;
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

        public static bool HasLethalModifier(Item item)
        {
            if (item == null || !item.IsValid) return true;
            try
            {
                if (!item.IsIdentified)
                {
                    // Corrupted unidentified non-Normal Waystones can never be identified or used
                    if (item.IsCorrupted && item.Rarity != Rarity.Normal)
                        return true;
                    return false;
                }

                var stats = item.Stats;
                if (stats != null && stats.Count > 0)
                {
                    foreach (var kvp in stats)
                    {
                        if (kvp.Value == 0)
                            continue;

                        lock (BlacklistLock)
                        {
                            if (RuntimeBlacklistedMapStats.Contains(kvp.Key) && IsSignedStatDangerousAtValue(kvp.Key, kvp.Value))
                                return true;
                        }

                        if (IsInherentLethalStat(kvp.Key, kvp.Value))
                            return true;
                    }
                }

                var affixes = item.Affixes;
                if (affixes != null)
                {
                    foreach (var affix in affixes)
                    {
                        if (affix == null) continue;
                        string disp = affix.DisplayName ?? string.Empty;
                        string intern = affix.InternalName ?? string.Empty;
                        for (int i = 0; i < LethalModSubstrings.Length; i++)
                        {
                            string bad = LethalModSubstrings[i];
                            if (disp.Contains(bad, StringComparison.OrdinalIgnoreCase) ||
                                intern.Contains(bad, StringComparison.OrdinalIgnoreCase))
                            {
                                return true;
                            }
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        /// <summary>
        /// Selects the best available Waystone from inventory matching the target tier range.
        /// Only considers unidentified non-corrupted Magic/Rare Waystones when allowUnidentified is true.
        /// </summary>
        public static Item SelectBestWaystone(IEnumerable<Item> items, int minTier, int maxTier, bool allowUnidentified = false)
        {
            if (items == null) return null;

            return items
                .Where(IsWaystone)
                .Where(w => CanIdentifyOrUseInMapDevice(w, allowUnidentified))
                .Where(w =>
                {
                    int tier = GetWaystoneTier(w);
                    return tier >= minTier && tier <= maxTier && !HasLethalModifier(w);
                })
                .OrderByDescending(GetWaystoneTier)
                .ThenByDescending(w => CanUseDirectlyInMapDevice(w) ? 1 : 0)
                .ThenByDescending(w => (int)w.Rarity)
                .FirstOrDefault();
        }
    }
}
