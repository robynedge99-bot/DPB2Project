using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DreamPoeBot.Loki.Game.Objects;

namespace ForbiddenRitesSuite.Bot
{
    /// <summary>
    /// Manages Precursor Tablets across all 8 types (Irradiated, Breach, Delirium, Expedition,
    /// Ritual, Overseer, Abyss, Temple) with progression-aware slotting and 40-per-type stock caps.
    /// </summary>
    public static class TabletManager
    {
        public const int MaxPerTabletType = 40;
        public const int MaxBackpackDistinctTablets = 4;

        public static readonly string[] AllTabletTypes =
        {
            "Irradiated", "Breach", "Delirium", "Expedition",
            "Ritual", "Overseer", "Abyss", "Temple"
        };

        public static bool IsTablet(Item item)
        {
            if (item == null || !item.IsValid)
                return false;

            try
            {
                string cls = item.Class ?? string.Empty;
                string name = item.FullName ?? item.Name ?? string.Empty;
                return cls.Contains("TowerAugment", StringComparison.OrdinalIgnoreCase) ||
                       cls.Contains("Tablet", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Tablet", StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is NullReferenceException)
            {
                return false;
            }
        }

        public static string GetTabletTypeKey(Item item)
        {
            if (!IsTablet(item))
                return string.Empty;

            try
            {
                string combined = ((item.FullName ?? string.Empty) + " " + (item.Name ?? string.Empty)).Trim();
                for (int i = 0; i < AllTabletTypes.Length; i++)
                {
                    if (combined.Contains(AllTabletTypes[i], StringComparison.OrdinalIgnoreCase))
                        return AllTabletTypes[i];
                }
                if (combined.Contains("Incursion", StringComparison.OrdinalIgnoreCase))
                    return "Temple";
                if (combined.Contains("Precursor", StringComparison.OrdinalIgnoreCase))
                    return "Irradiated";

                return string.IsNullOrWhiteSpace(item.Name) ? "Precursor" : item.Name.Trim();
            }
            catch
            {
                return "Precursor";
            }
        }

        public static int GetRemainingUses(Item item)
        {
            if (!IsTablet(item))
                return 99;

            int runsRemaining = 10;
            try
            {
                if (item.CurrentCharges > 0)
                    return item.CurrentCharges;
            }
            catch { }

            try
            {
                if (item.Stats != null)
                {
                    foreach (var kv in item.Stats)
                    {
                        string k = kv.Key.ToString();
                        if ((k.Contains("Remaining", StringComparison.OrdinalIgnoreCase) ||
                             k.Contains("Uses", StringComparison.OrdinalIgnoreCase) ||
                             k.Contains("Runs", StringComparison.OrdinalIgnoreCase) ||
                             k.Contains("Durability", StringComparison.OrdinalIgnoreCase)) &&
                            kv.Value > 0)
                        {
                            return kv.Value;
                        }
                    }
                }

                if (item.Affixes != null)
                {
                    foreach (var af in item.Affixes)
                    {
                        if (af == null) continue;
                        string afText = (af.DisplayName ?? string.Empty) + " " + (af.InternalName ?? string.Empty);
                        if ((afText.Contains("Remaining", StringComparison.OrdinalIgnoreCase) ||
                             afText.Contains("Uses", StringComparison.OrdinalIgnoreCase)) &&
                            af.Values != null && af.Values.Count > 0 && af.Values[0] > 0)
                        {
                            return af.Values[0];
                        }
                    }
                }
            }
            catch { }

            return runsRemaining;
        }

        /// <summary>
        /// Scores a Precursor Tablet by its PoE2 1.0 affix/stat quality (Boss, Rarity, Quantity, Pack Size,
        /// Tablets, Omens, Desecrated Currency, Abyssal Depths, Logbooks/Duplicate Runic, Splinters, Azmeri/Exile).
        /// In PoE2 1.0, Boss Fragments no longer scale with Tablet "increased Waystones found", so raw Waystone
        /// drop modifiers are weighted lower than farm/boss/rarity/quantity modifiers outside early FortressRush.
        /// </summary>
        public static double ScoreTablet(Item item)
            => ScoreTablet(item, AtlasProgressionService.CurrentPhase);

        public static double ScoreTablet(Item item, AtlasProgressionPhase phase)
        {
            if (!IsTablet(item))
                return 0.0;

            double score = (int)item.Rarity * 10.0;
            try
            {
                if (item.Affixes != null)
                {
                    foreach (var af in item.Affixes)
                    {
                        if (af == null) continue;
                        string text = (af.DisplayName ?? string.Empty) + " " + (af.InternalName ?? string.Empty);
                        int val = af.Values != null && af.Values.Count > 0 ? af.Values[0] : 1;

                        if (text.Contains("Omen", StringComparison.OrdinalIgnoreCase)) score += 35.0;
                        else if (text.Contains("Boss", StringComparison.OrdinalIgnoreCase) || text.Contains("Overseer", StringComparison.OrdinalIgnoreCase)) score += 32.0 + val * 0.6;
                        else if (text.Contains("Desecrated", StringComparison.OrdinalIgnoreCase) || text.Contains("AbyssalDepths", StringComparison.OrdinalIgnoreCase) || text.Contains("Abyssal Depths", StringComparison.OrdinalIgnoreCase)) score += 30.0;
                        else if (text.Contains("Duplicate", StringComparison.OrdinalIgnoreCase) || text.Contains("Logbook", StringComparison.OrdinalIgnoreCase)) score += 30.0;
                        else if (text.Contains("Tablet", StringComparison.OrdinalIgnoreCase) || text.Contains("Precursor", StringComparison.OrdinalIgnoreCase)) score += 28.0 + val * 0.5;
                        else if (text.Contains("Rarity", StringComparison.OrdinalIgnoreCase)) score += 26.0 + val * 0.8;
                        else if (text.Contains("PackSize", StringComparison.OrdinalIgnoreCase) || text.Contains("Pack Size", StringComparison.OrdinalIgnoreCase)) score += 25.0 + val * 1.5;
                        else if (text.Contains("RareMonster", StringComparison.OrdinalIgnoreCase) || text.Contains("Rare Monster", StringComparison.OrdinalIgnoreCase)) score += 22.0 + val * 0.5;
                        else if (text.Contains("Effectiveness", StringComparison.OrdinalIgnoreCase) || text.Contains("Quantity", StringComparison.OrdinalIgnoreCase)) score += 22.0 + val * 0.5;
                        else if (text.Contains("Splinter", StringComparison.OrdinalIgnoreCase) || text.Contains("Azmeri", StringComparison.OrdinalIgnoreCase) || text.Contains("Rogue", StringComparison.OrdinalIgnoreCase)) score += 18.0;
                        else if (text.Contains("Experience", StringComparison.OrdinalIgnoreCase) || text.Contains("Magic", StringComparison.OrdinalIgnoreCase)) score += 12.0;
                        else if (text.Contains("Waystone", StringComparison.OrdinalIgnoreCase) || text.Contains("MapDrop", StringComparison.OrdinalIgnoreCase))
                            score += phase == AtlasProgressionPhase.FortressRush ? 16.0 : 6.0;
                        else score += 5.0;
                    }
                }
            }
            catch { }
            return score;
        }

        /// <summary>
        /// Selects up to <paramref name="unlockedSlots"/> (up to 4) distinct-type identified Precursor Tablets,
        /// prioritizing fewest remaining map runs first and highest progression/affix score.
        /// </summary>
        public static List<Item> SelectTabletsForRun(
            IEnumerable<Item> availableTablets,
            AtlasProgressionPhase phase,
            int unlockedSlots,
            string activeLeagueQuest = null)
        {
            var result = new List<Item>();
            if (availableTablets == null || unlockedSlots <= 0) return result;

            var candidates = availableTablets
                .Where(t => IsTablet(t) && t.IsIdentified)
                .OrderByDescending(t => !string.IsNullOrEmpty(activeLeagueQuest) &&
                                        (t.FullName ?? t.Name ?? string.Empty).Contains(activeLeagueQuest, StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                .ThenByDescending(t => phase == AtlasProgressionPhase.FortressRush &&
                                       (t.FullName ?? t.Name ?? string.Empty).Contains("Overseer", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                .ThenBy(GetRemainingUses)
                .ThenByDescending(t => (int)t.Rarity)
                .ThenByDescending(t => ScoreTablet(t, phase))
                .ToList();

            var usedTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in candidates)
            {
                if (result.Count >= unlockedSlots)
                    break;
                string key = GetTabletTypeKey(t);
                if (usedTypes.Add(key))
                    result.Add(t);
            }

            return result;
        }
    }
}
