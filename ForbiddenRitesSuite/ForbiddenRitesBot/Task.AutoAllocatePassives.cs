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
    public sealed class AutoAllocatePassivesTask : ITask
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();
        private readonly Stopwatch _runSw = Stopwatch.StartNew();
        private readonly Stopwatch _skillsUiNoSpendCooldownSw = new Stopwatch();
        private int _consecutiveNoSpendCount;
        private int _lastNoSpendLevel = -1;
        private readonly Stopwatch _respecCheckSw = Stopwatch.StartNew();
        private bool _loggedPathComplete;
        private uint _lastRespecAreaHash;
        private static readonly Stopwatch _respecGlobalCooldownSw = new Stopwatch();
        private static int _lastRespecLevel = -1;
        private static string _persistedRespecCharName;
        private static int _persistedRespecLevel = -1;
        private int _respecAttemptsInArea;

        private readonly Stopwatch _atlasAllocSw = new Stopwatch();
        private uint _exhaustedAtlasAllocAreaHash;
        private int _atlasOpenAttemptsInArea;
        private readonly HashSet<int> _failedAtlasNodeIds = new HashSet<int>();
        private bool _loggedMinimizedAtlasSkip;
        private static Dictionary<int, DatPassiveSkillWrapper> _cachedPassiveWrappersById;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, UIntPtr dwExtraInfo);

        private const uint MOUSEEVENTF_WHEEL = 0x0800;

        public enum AtlasSubtreePool
        {
            Generic,
            Delirium,
            Breach,
            Ritual,
            Expedition,
            Abyss,
            Temple
        }

        public readonly struct AtlasPlanNode
        {
            public string DatId { get; }
            public int GraphId { get; }
            public string DisplayName { get; }
            public int PreferredVariantGraphId { get; }
            public string PreferredVariantDatId { get; }
            public int MinLevelGate { get; }

            public AtlasPlanNode(
                string datId,
                int graphId,
                string displayName,
                int preferredVariantGraphId = 0,
                string preferredVariantDatId = null,
                int minLevelGate = 0)
            {
                DatId = datId ?? string.Empty;
                GraphId = graphId;
                DisplayName = displayName ?? string.Empty;
                PreferredVariantGraphId = preferredVariantGraphId;
                PreferredVariantDatId = preferredVariantDatId;
                MinLevelGate = minLevelGate;
            }
        }

        public sealed class AtlasPassiveCandidateInput
        {
            public int NodeId { get; init; }
            public string DatId { get; init; } = string.Empty;
            public string Name { get; init; } = string.Empty;
            public IReadOnlyList<string> StatTexts { get; init; } = Array.Empty<string>();
            public bool IsAllocated { get; init; }
            public bool CanBeAllocate { get; init; }
            public bool HasVariantsOrMastery { get; init; }
            public bool HasCoord { get; init; }
            public float X { get; init; }
            public float Y { get; init; }
        }

        public sealed class AtlasAllocationPick
        {
            public int NodeId { get; init; }
            public int VariantMasteryId { get; init; }
            public AtlasSubtreePool Pool { get; init; }
            public string Name { get; init; } = string.Empty;
            public string Reason { get; init; } = string.Empty;
        }

        private static readonly HashSet<int> BlockedAtlasKeystoneGraphIds = new HashSet<int>
        {
            29149, // Corrupted Infusion
            25471, // Ecological Shift
            54674  // Unstable Energies
        };

        private static readonly HashSet<int> BlockedLowRoiAtlasNodeGraphIds = new HashSet<int>
        {
            35205, // Delirium: Isn't it tempting? (currency to boss; poor ROI)
            47144, // Delirium: I'm not alone anymore! (Azmeri spirit mirror chase)
            45367  // Breach variant: Bolster Strength (-20% Breach density)
        };

        private static DatPassiveSkillWrapper LookupAtlasPassiveWrapper(
            int id,
            long ptr,
            Dictionary<long, DatPassiveSkillWrapper> livePasByAddr = null,
            Dictionary<int, DatPassiveSkillWrapper> livePasById = null)
        {
            if (ptr != 0 && livePasByAddr != null && livePasByAddr.TryGetValue(ptr, out var byAddr) && byAddr != null)
                return byAddr;
            if (livePasById != null && livePasById.TryGetValue(id, out var byLiveId) && byLiveId != null)
                return byLiveId;

            try
            {
                if (_cachedPassiveWrappersById == null)
                {
                    var records = Dat.PassiveSkillsDat?.Records;
                    if (records != null && records.Length > 0)
                    {
                        var map = new Dictionary<int, DatPassiveSkillWrapper>(records.Length);
                        for (int i = 0; i < records.Length; i++)
                        {
                            var r = records[i];
                            if (r == null) continue;
                            if (r.PassiveSkillGraphId > 0 && !map.ContainsKey(r.PassiveSkillGraphId))
                                map[r.PassiveSkillGraphId] = r;
                            if (r.PassiveId > 0 && !map.ContainsKey(r.PassiveId))
                                map[r.PassiveId] = r;
                            if (r.Index >= 0 && !map.ContainsKey(r.Index))
                                map[r.Index] = r;
                        }
                        _cachedPassiveWrappersById = map;
                    }
                }

                if (_cachedPassiveWrappersById != null && _cachedPassiveWrappersById.TryGetValue(id, out var found) && found != null)
                    return found;
            }
            catch { }

            if (ptr != 0)
            {
                try { return LokiPoe.InGameState.SkillsUi.PassiveDumpEventFunction(ptr); } catch { }
            }
            return null;
        }

        /// <summary>
        /// Deterministic Atlas Passive scorer prioritizing:
        /// Waystone sustain/tier &gt; Pack Size / Rare &amp; Magic Monsters &gt; Precursor Tablet / Shrine / Strongbox / Essence &gt; Item Rarity / Quantity &gt; Travel connectors,
        /// while hard-blocking Keystones and dangerous downside modifiers.
        /// </summary>
        public static double ScoreAtlasPassiveNode(
            string name,
            string idStr,
            IEnumerable<string> statTexts,
            bool isKeystoneOrMastery = false)
        {
            string combined = ((name ?? string.Empty) + " " + (idStr ?? string.Empty)).Trim();
            if (isKeystoneOrMastery ||
                combined.Contains("keystone", StringComparison.OrdinalIgnoreCase))
            {
                return -1000.0;
            }

            var lines = (statTexts ?? Enumerable.Empty<string>())
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .ToList();
            string joinedStats = string.Join(" | ", lines);
            string fullText = (combined + " | " + joinedStats).Trim();

            if (fullText.Contains("cannot ", StringComparison.OrdinalIgnoreCase) ||
                fullText.Contains("never ", StringComparison.OrdinalIgnoreCase) ||
                fullText.Contains("monsters deal", StringComparison.OrdinalIgnoreCase) ||
                fullText.Contains("players take", StringComparison.OrdinalIgnoreCase) ||
                fullText.Contains("less waystones", StringComparison.OrdinalIgnoreCase))
            {
                return -1000.0;
            }

            double score = 30.0; // Base travel/connector node weight so points can path to notables

            // 1. Waystone sustain & tier-up (Top priority)
            if (fullText.Contains("waystone", StringComparison.OrdinalIgnoreCase) ||
                fullText.Contains("map_drop", StringComparison.OrdinalIgnoreCase))
            {
                score = Math.Max(score, 680.0);
                if (fullText.Contains("tier", StringComparison.OrdinalIgnoreCase))
                    score += 140.0;
            }

            // 2. Pack Size / Rare & Magic Monsters
            if (fullText.Contains("pack size", StringComparison.OrdinalIgnoreCase) ||
                fullText.Contains("pack_size", StringComparison.OrdinalIgnoreCase) ||
                fullText.Contains("monster packs", StringComparison.OrdinalIgnoreCase) ||
                fullText.Contains("rare monster", StringComparison.OrdinalIgnoreCase) ||
                fullText.Contains("magic monster", StringComparison.OrdinalIgnoreCase) ||
                fullText.Contains("additional modifier", StringComparison.OrdinalIgnoreCase))
            {
                score = Math.Max(score, 440.0);
            }

            // 3. Precursor Tablet / Shrine / Strongbox / Essence
            if (fullText.Contains("tablet", StringComparison.OrdinalIgnoreCase) ||
                fullText.Contains("precursor", StringComparison.OrdinalIgnoreCase) ||
                fullText.Contains("shrine", StringComparison.OrdinalIgnoreCase) ||
                fullText.Contains("strongbox", StringComparison.OrdinalIgnoreCase) ||
                fullText.Contains("essence", StringComparison.OrdinalIgnoreCase))
            {
                score = Math.Max(score, 280.0);
            }

            // 4. Item Rarity / Quantity
            if (fullText.Contains("rarity", StringComparison.OrdinalIgnoreCase) ||
                fullText.Contains("quantity", StringComparison.OrdinalIgnoreCase))
            {
                score = Math.Max(score, 170.0);
            }

            if ((idStr ?? string.Empty).Contains("notable", StringComparison.OrdinalIgnoreCase))
                score += 65.0;

            return score;
        }

        public static string ResolveEffectiveAtlasStrategy(string configuredProfile, bool prioritizeDelirium)
        {
            string trimmed = configuredProfile?.Trim() ?? string.Empty;
            if (string.Equals(trimmed, "DeliriumSimulacrum", StringComparison.OrdinalIgnoreCase))
                return "DeliriumSimulacrum";
            if (string.Equals(trimmed, "WaystoneSustainAndDensity", StringComparison.OrdinalIgnoreCase))
                return "WaystoneSustainAndDensity";
            if (string.Equals(trimmed, "AbyssAndCurrency", StringComparison.OrdinalIgnoreCase))
                return "AbyssAndCurrency";

            return prioritizeDelirium ? "DeliriumSimulacrum" : "WaystoneSustainAndDensity";
        }

        public static AtlasSubtreePool ClassifyAtlasSubtree(string datId, int graphId)
        {
            string id = datId ?? string.Empty;
            if (id.StartsWith("AtlasDelirium", StringComparison.OrdinalIgnoreCase) ||
                id.StartsWith("AtlasLeagueDelirium", StringComparison.OrdinalIgnoreCase) ||
                id.StartsWith("AtlasNormalMapsWithDelirium", StringComparison.OrdinalIgnoreCase))
                return AtlasSubtreePool.Delirium;
            if (id.StartsWith("AtlasBreach", StringComparison.OrdinalIgnoreCase))
                return AtlasSubtreePool.Breach;
            if (id.StartsWith("AtlasRitual", StringComparison.OrdinalIgnoreCase))
                return AtlasSubtreePool.Ritual;
            if (id.StartsWith("AtlasExpedition", StringComparison.OrdinalIgnoreCase))
                return AtlasSubtreePool.Expedition;
            if (id.StartsWith("AtlasAbyss", StringComparison.OrdinalIgnoreCase))
                return AtlasSubtreePool.Abyss;
            if (id.StartsWith("AtlasIncursion", StringComparison.OrdinalIgnoreCase) ||
                id.StartsWith("AtlasTemple", StringComparison.OrdinalIgnoreCase))
                return AtlasSubtreePool.Temple;
            return AtlasSubtreePool.Generic;
        }

        public static bool IsBlockedAtlasPassive(
            string name,
            string datId,
            int graphId,
            IEnumerable<string> statTexts,
            bool hasUnmappedVariants,
            bool allowAggressiveKeystones = false)
        {
            if (hasUnmappedVariants)
                return true;

            if (!allowAggressiveKeystones && BlockedAtlasKeystoneGraphIds.Contains(graphId))
                return true;

            if (BlockedLowRoiAtlasNodeGraphIds.Contains(graphId))
                return true;

            string combined = ((name ?? string.Empty) + " " + (datId ?? string.Empty)).Trim();
            if (!allowAggressiveKeystones &&
                combined.Contains("keystone", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (combined.Contains("[UNUSED]", StringComparison.OrdinalIgnoreCase))
                return true;

            string joinedStats = string.Join(" | ", (statTexts ?? Enumerable.Empty<string>()).Where(s => !string.IsNullOrWhiteSpace(s)));
            string fullText = (combined + " | " + joinedStats).Trim();
            if (fullText.Contains("cannot ", StringComparison.OrdinalIgnoreCase) ||
                fullText.Contains("never ", StringComparison.OrdinalIgnoreCase) ||
                fullText.Contains("monsters deal", StringComparison.OrdinalIgnoreCase) ||
                fullText.Contains("players take", StringComparison.OrdinalIgnoreCase) ||
                fullText.Contains("less waystones", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return false;
        }

        private static readonly AtlasPlanNode[] GenericSustainAndDensityPlan =
        {
            new("AtlasGenericNotable16", 40809, "Constant Crossroads"),
            new("AtlasGenericNotable11", 50426, "Fortunate Path"),
            new("AtlasGenericNotable12", 14416, "The High Road"),
            new("AtlasGenericNotable1",  43231, "Rising Danger"),
            new("AtlasGenericNotable6",  22536, "Twin Threats"),
            new("AtlasGenericNotable22", 18497, "Teeming Horde"),
            new("AtlasGenericNotable2",  19979, "Expanding Hordes"),
            new("AtlasGenericNotable7",  53588, "Bountiful Bloodlines"),
            new("AtlasGenericNotable21", 10859, "Precursor Influence"),
            new("AtlasGenericNotable23", 20814, "Remnants of Power"),
            new("AtlasGenericNotable25", 36204, "Enigmatic Intensification"),
            new("AtlasGenericNotable15_", 20668, "Grueling Journey", minLevelGate: 82),
            new("AtlasGenericNotable18", 9777,  "Local Knowledge"),
            new("AtlasGenericNotable9",  44651, "Lucky Pillage"),
            new("AtlasGenericNotable5",  20288, "Favoured Disciple"),
            new("AtlasGenericNotable24", 54144, "Resonant Lattice"),
            new("AtlasGenericNotable4",  49674, "High-Value Thefts"),
            new("AtlasGenericNotable8_", 46116, "Likely Ambush"),
            new("AtlasEssenceNotable11", 38492, "Essence Dowsing", preferredVariantGraphId: 38317, preferredVariantDatId: "AtlasEssenceNotable11h"),
            new("AtlasShrinesNotable11", 7116,  "Divined Blessing", preferredVariantGraphId: 48146, preferredVariantDatId: "AtlasShrinesNotable11a"),
            new("AtlasAzmeriSpirit6",    25377, "Azmeri Spirit Chance"),
            new("AtlasGenericSmall78_",  36977, "Azmeri Spirit Chance"),
            new("AtlasGenericSmall79",   63826, "Azmeri Spirit Chance"),
            new("AtlasStrongboxNotable10", 15634, "Craftsman's Creed", preferredVariantGraphId: 34165, preferredVariantDatId: "AtlasStrongboxNotable10c"),
            new("AtlasRogueExilesNotable13", 41868, "Well-equipped Opponents", preferredVariantGraphId: 43092, preferredVariantDatId: "AtlasRogueExilesNotable13c"),
            new("AtlasTabletNotable9", 7839, "Eons of Contamination"),
            new("AtlasMagicMonsterNotable6", 13881, "Evolving Throngs", preferredVariantGraphId: 27772, preferredVariantDatId: "AtlasMagicMonsterNotable6a"),
            new("AtlasTabletNotable10", 42764, "Eons of Domination"),
            new("AtlasWaystoneNotable3", 38181, "Valuable Paths"),
            new("AtlasTabletNotable5", 25802, "Specialised Seeker"),
            new("AtlasContentTypeSelector1", 4434, "The Chosen Path", preferredVariantGraphId: 9938, preferredVariantDatId: "AtlasContentTypeSelector1a"),
            new("AtlasMonsterPackSizeSelector1", 60086, "The Journey Ahead", preferredVariantGraphId: 13084, preferredVariantDatId: "AtlasMonsterPackSizeSelector1b"),
            new("AtlasTabletNotable3", 50652, "Archaeological Interest"),
            new("AtlasTabletNotable6", 28843, "Reverse Transcription"),
            new("AtlasBiomeCityNotable1", 8122, "Industrial Improvements"),
            new("AtlasCleansedNotable5__", 18956, "Hidden Scars"),
            new("AtlasExceptionalHelmets", 42029, "Exceptional Adornments"),
            new("AtlasBiomeForestNotable4_", 52589, "Forest Mastery", preferredVariantGraphId: 18095, preferredVariantDatId: "AtlasBiomeForestNotable4c"),
            new("AtlasBiomeDesertNotable4", 12759, "Desert Mastery", preferredVariantGraphId: 12671, preferredVariantDatId: "AtlasBiomeDesertNotable4c"),
            new("AtlasBiomeWaterNotable4", 12447, "Water Mastery", preferredVariantGraphId: 7711, preferredVariantDatId: "AtlasBiomeWaterNotable4a"),
            new("AtlasBiomeSwampNotable4", 9648, "Swamp Mastery", preferredVariantGraphId: 63186, preferredVariantDatId: "AtlasBiomeSwampNotable4c"),
            new("AtlasBiomeGrassNotable4", 26856, "Grass Mastery", preferredVariantGraphId: 31312, preferredVariantDatId: "AtlasBiomeGrassNotable4c"),
            new("AtlasRareNotable5", 26766, "Nemesis Rising", preferredVariantGraphId: 20295, preferredVariantDatId: "AtlasRareNotable5a"),
            new("AtlasEssenceNotable13", 21939, "Crystalline Patterns", preferredVariantGraphId: 31984, preferredVariantDatId: "AtlasEssenceNotable13c"),
            new("AtlasEssenceNotable12", 14242, "Corrupted Lattices", preferredVariantGraphId: 8892, preferredVariantDatId: "AtlasEssenceNotable12b"),
            new("AtlasMapBossNotable1_", 36463, "Overlord's Domain", preferredVariantGraphId: 26616, preferredVariantDatId: "AtlasMapBossNotable1c_"),
            new("AtlasMapBossNotable5", 6670, "Overlord's Influence", preferredVariantGraphId: 48902, preferredVariantDatId: "AtlasMapBossNotable5b"),
            new("AtlasBiomeCityNotable11", 57779, "History of the Ezomytes", preferredVariantGraphId: 45316, preferredVariantDatId: "AtlasBiomeCityNotable11a"),
            new("AtlasBiomeCityNotable12", 38896, "History of the Vaal", preferredVariantGraphId: 7907, preferredVariantDatId: "AtlasBiomeCityNotable12a"),
            new("AtlasStoneCircleNotable6", 31008, "Blood on the Stones", preferredVariantGraphId: 35083, preferredVariantDatId: "AtlasStoneCircleNotable6a_"),
            new("AtlasShrinesNotable4a", 60211, "Favour the Hero"),
            new("AtlasAzmeriSpiritNotable15", 4728, "Unseen Rivers", preferredVariantGraphId: 30938, preferredVariantDatId: "AtlasAzmeriSpiritNotable15a_"),
            new("AtlasAzmeriSpirit2", 10720, "Azmeri Spirit Chance"),
            new("AtlasAzmeriSpirit7", 51580, "Azmeri Spirit Chance"),
            new("AtlasAzmeriSpiritNotable2", 45556, "Spirit-Touched Spoils"),
            new("AtlasAzmeriSpiritNotable3", 39132, "Light of the Draíocht"),
            new("AtlasAzmeriSpiritNotable6", 35179, "Grip of the Wilds"),
            new("AtlasAzmeriSpiritNotable7", 17345, "Viridi's Sacrifice"),
            new("AtlasAzmeriSpiritNotable10", 63311, "Quickened Flow"),
            new("AtlasAzmeriSpiritNotable12", 58372, "The Chosen Children"),
            new("AtlasAzmeriSpiritNotable13", 31924, "Those Who Hear"),
            new("AtlasAzmeriSpiritNotable14_", 12162, "Hunt the Apex"),
            new("AtlasAzmeriSpiritNotable16__", 46664, "Sacred Sap", preferredVariantGraphId: 52052, preferredVariantDatId: "AtlasAzmeriSpiritNotable16a"),
            new("AtlasAzmeriSpiritNotable17", 20680, "On the Wind", preferredVariantGraphId: 3378, preferredVariantDatId: "AtlasAzmeriSpiritNotable17a"),
            new("AtlasAzmeriSpiritEssenceChance", 19793, "Essence Chance"),
            new("AtlasAzmeriSpiritEssenceNotable", 59097, "Burst of Energy"),
            new("AtlasGenericNotable14", 59414, "Treasure Coves"),
            new("AtlasGenericNotable29", 16457, "Harmonic Corruption"),
            new("AtlasGenericNotable36", 2348, "Hidden Compartments"),
            new("AtlasRogueExiles1_", 59549, "Rogue Exile Chance"),
            new("AtlasGenericSmall103", 11763, "Rogue Exile Chance"),
            new("AtlasRogueExilesNotable9", 38832, "Wealthy Exiles")
        };

        private static readonly AtlasPlanNode[] GenericAbyssAndCurrencyPlan =
        {
            new("AtlasGenericNotable16", 40809, "Constant Crossroads"),
            new("AtlasGenericNotable11", 50426, "Fortunate Path"),
            new("AtlasGenericNotable12", 14416, "The High Road"),
            new("AtlasGenericNotable18", 9777,  "Local Knowledge"),
            new("AtlasGenericNotable9",  44651, "Lucky Pillage"),
            new("AtlasGenericNotable21", 10859, "Precursor Influence"),
            new("AtlasGenericNotable23", 20814, "Remnants of Power"),
            new("AtlasGenericNotable25", 36204, "Enigmatic Intensification"),
            new("AtlasGenericNotable1",  43231, "Rising Danger"),
            new("AtlasGenericNotable6",  22536, "Twin Threats"),
            new("AtlasGenericNotable22", 18497, "Teeming Horde"),
            new("AtlasGenericNotable2",  19979, "Expanding Hordes"),
            new("AtlasGenericNotable7",  53588, "Bountiful Bloodlines"),
            new("AtlasGenericNotable5",  20288, "Favoured Disciple"),
            new("AtlasGenericNotable24", 54144, "Resonant Lattice"),
            new("AtlasGenericNotable15_", 20668, "Grueling Journey", minLevelGate: 82),
            new("AtlasEssenceNotable11", 38492, "Essence Dowsing", preferredVariantGraphId: 38317, preferredVariantDatId: "AtlasEssenceNotable11h"),
            new("AtlasShrinesNotable11", 7116,  "Divined Blessing", preferredVariantGraphId: 48146, preferredVariantDatId: "AtlasShrinesNotable11a"),
            new("AtlasAzmeriSpirit6",    25377, "Azmeri Spirit Chance"),
            new("AtlasGenericSmall78_",  36977, "Azmeri Spirit Chance"),
            new("AtlasGenericSmall79",   63826, "Azmeri Spirit Chance"),
            new("AtlasStrongboxNotable10", 15634, "Craftsman's Creed", preferredVariantGraphId: 34165, preferredVariantDatId: "AtlasStrongboxNotable10c"),
            new("AtlasRogueExilesNotable13", 41868, "Well-equipped Opponents", preferredVariantGraphId: 43092, preferredVariantDatId: "AtlasRogueExilesNotable13c"),
            new("AtlasTabletNotable9", 7839, "Eons of Contamination"),
            new("AtlasMagicMonsterNotable6", 13881, "Evolving Throngs", preferredVariantGraphId: 27772, preferredVariantDatId: "AtlasMagicMonsterNotable6a"),
            new("AtlasTabletNotable10", 42764, "Eons of Domination"),
            new("AtlasWaystoneNotable3", 38181, "Valuable Paths"),
            new("AtlasTabletNotable5", 25802, "Specialised Seeker"),
            new("AtlasContentTypeSelector1", 4434, "The Chosen Path", preferredVariantGraphId: 9938, preferredVariantDatId: "AtlasContentTypeSelector1a"),
            new("AtlasMonsterPackSizeSelector1", 60086, "The Journey Ahead", preferredVariantGraphId: 13084, preferredVariantDatId: "AtlasMonsterPackSizeSelector1b"),
            new("AtlasTabletNotable3", 50652, "Archaeological Interest"),
            new("AtlasTabletNotable6", 28843, "Reverse Transcription"),
            new("AtlasBiomeCityNotable1", 8122, "Industrial Improvements"),
            new("AtlasCleansedNotable5__", 18956, "Hidden Scars"),
            new("AtlasExceptionalHelmets", 42029, "Exceptional Adornments"),
            new("AtlasBiomeForestNotable4_", 52589, "Forest Mastery", preferredVariantGraphId: 18095, preferredVariantDatId: "AtlasBiomeForestNotable4c"),
            new("AtlasBiomeDesertNotable4", 12759, "Desert Mastery", preferredVariantGraphId: 12671, preferredVariantDatId: "AtlasBiomeDesertNotable4c"),
            new("AtlasBiomeWaterNotable4", 12447, "Water Mastery", preferredVariantGraphId: 7711, preferredVariantDatId: "AtlasBiomeWaterNotable4a"),
            new("AtlasBiomeSwampNotable4", 9648, "Swamp Mastery", preferredVariantGraphId: 63186, preferredVariantDatId: "AtlasBiomeSwampNotable4c"),
            new("AtlasBiomeGrassNotable4", 26856, "Grass Mastery", preferredVariantGraphId: 31312, preferredVariantDatId: "AtlasBiomeGrassNotable4c"),
            new("AtlasRareNotable5", 26766, "Nemesis Rising", preferredVariantGraphId: 20295, preferredVariantDatId: "AtlasRareNotable5a"),
            new("AtlasEssenceNotable13", 21939, "Crystalline Patterns", preferredVariantGraphId: 31984, preferredVariantDatId: "AtlasEssenceNotable13c"),
            new("AtlasEssenceNotable12", 14242, "Corrupted Lattices", preferredVariantGraphId: 8892, preferredVariantDatId: "AtlasEssenceNotable12b"),
            new("AtlasMapBossNotable1_", 36463, "Overlord's Domain", preferredVariantGraphId: 26616, preferredVariantDatId: "AtlasMapBossNotable1c_"),
            new("AtlasMapBossNotable5", 6670, "Overlord's Influence", preferredVariantGraphId: 48902, preferredVariantDatId: "AtlasMapBossNotable5b"),
            new("AtlasBiomeCityNotable11", 57779, "History of the Ezomytes", preferredVariantGraphId: 45316, preferredVariantDatId: "AtlasBiomeCityNotable11a"),
            new("AtlasBiomeCityNotable12", 38896, "History of the Vaal", preferredVariantGraphId: 7907, preferredVariantDatId: "AtlasBiomeCityNotable12a"),
            new("AtlasStoneCircleNotable6", 31008, "Blood on the Stones", preferredVariantGraphId: 35083, preferredVariantDatId: "AtlasStoneCircleNotable6a_"),
            new("AtlasShrinesNotable4a", 60211, "Favour the Hero"),
            new("AtlasAzmeriSpiritNotable15", 4728, "Unseen Rivers", preferredVariantGraphId: 30938, preferredVariantDatId: "AtlasAzmeriSpiritNotable15a_"),
            new("AtlasAzmeriSpirit2", 10720, "Azmeri Spirit Chance"),
            new("AtlasAzmeriSpirit7", 51580, "Azmeri Spirit Chance"),
            new("AtlasAzmeriSpiritNotable2", 45556, "Spirit-Touched Spoils"),
            new("AtlasAzmeriSpiritNotable3", 39132, "Light of the Draíocht"),
            new("AtlasAzmeriSpiritNotable6", 35179, "Grip of the Wilds"),
            new("AtlasAzmeriSpiritNotable7", 17345, "Viridi's Sacrifice"),
            new("AtlasAzmeriSpiritNotable10", 63311, "Quickened Flow"),
            new("AtlasAzmeriSpiritNotable12", 58372, "The Chosen Children"),
            new("AtlasAzmeriSpiritNotable13", 31924, "Those Who Hear"),
            new("AtlasAzmeriSpiritNotable14_", 12162, "Hunt the Apex"),
            new("AtlasAzmeriSpiritNotable16__", 46664, "Sacred Sap", preferredVariantGraphId: 52052, preferredVariantDatId: "AtlasAzmeriSpiritNotable16a"),
            new("AtlasAzmeriSpiritNotable17", 20680, "On the Wind", preferredVariantGraphId: 3378, preferredVariantDatId: "AtlasAzmeriSpiritNotable17a"),
            new("AtlasAzmeriSpiritEssenceChance", 19793, "Essence Chance"),
            new("AtlasAzmeriSpiritEssenceNotable", 59097, "Burst of Energy"),
            new("AtlasGenericNotable14", 59414, "Treasure Coves"),
            new("AtlasGenericNotable29", 16457, "Harmonic Corruption"),
            new("AtlasGenericNotable36", 2348, "Hidden Compartments"),
            new("AtlasRogueExiles1_", 59549, "Rogue Exile Chance"),
            new("AtlasGenericSmall103", 11763, "Rogue Exile Chance"),
            new("AtlasRogueExilesNotable9", 38832, "Wealthy Exiles")
        };

        private static readonly AtlasPlanNode[] DeliriumSimulacrumPlan =
        {
            new("AtlasDeliriumSmall5",     56053, "Grand Mirror Chance (Slower Fog Line)"),
            new("AtlasDeliriumNotable3",   55251, "You can't just wake up from this one."),
            new("AtlasDeliriumSmall3",     17779, "Grand Mirror Chance (Simulacrum Line)"),
            new("AtlasDeliriumNotable14",  39508, "There's nowhere to hide..."),
            new("AtlasDeliriumSmall11",    317,   "Grand Mirror Chance (Emotions Line)"),
            new("AtlasDeliriumNotable16",  25235, "I know your childhood fears..."),
            new("AtlasDeliriumSmall16",    10544, "Grand Mirror Chance (Splinters Line)"),
            new("AtlasDeliriumNotable11_", 43672, "Is this about me... or you?"),
            new("AtlasDeliriumSmall8",     52982, "Grand Mirror Chance (Boss Pause Line)"),
            new("AtlasDeliriumNotable5",   2311,  "Come on! Face me!"),
            new("AtlasDeliriumSmall7",     61491, "Grand Mirror Chance (Affliction Rares Line)"),
            new("AtlasDeliriumNotable7_",  55418, "These demons are all your own..."),
            new("AtlasDeliriumSmall4_",    16491, "Grand Mirror Chance (Second Simulacrum Line)"),
            new("AtlasDeliriumNotable13",  11083, "You thought you were free?"),
            new("AtlasDeliriumNotable10",  21420, "Recurring Nightmares", preferredVariantGraphId: 14911, preferredVariantDatId: "AtlasDeliriumNotable10b")
        };

        private static readonly AtlasPlanNode[] BreachPlan =
        {
            new("AtlasBreachNotable6",  57514, "Shape the Chains", preferredVariantGraphId: 62701, preferredVariantDatId: "AtlasBreachNotable6a"),
            new("AtlasBreachNotable13", 24620, "Sole Purpose", preferredVariantGraphId: 36937, preferredVariantDatId: "AtlasBreachNotable13a"),
            new("AtlasBreachNotable5",  63846, "Tear Open the Rift", preferredVariantGraphId: 63198, preferredVariantDatId: "AtlasBreachNotable5a"),
            new("AtlasBreachNotable14", 63809, "Reality Wound"),
            new("AtlasBreachNotable16", 4871,  "Breeding Program", preferredVariantGraphId: 52600, preferredVariantDatId: "AtlasBreachNotable16a"),
            new("AtlasBreachNotable2",  29245, "Growing Wealth"),
            new("AtlasBreachNotable7",  63540, "Swelling Hives"),
            new("AtlasBreachNotable1",  7110,  "Reactive Hiveseeding"),
            new("AtlasBreachNotable8",  48183, "Frantic Invasion")
        };

        private static readonly AtlasPlanNode[] AbyssPlan =
        {
            new("AtlasAbyssNotable4_",  46056, "Sprawling Rupture"),
            new("AtlasAbyssNotable12",  6847,  "From Below"),
            new("AtlasAbyssNotable13",  53609, "Dark Depths"),
            new("AtlasAbyssNotable14__",35469, "Lord of the Pit", preferredVariantGraphId: 4993, preferredVariantDatId: "AtlasAbyssNotable14a"),
            new("AtlasAbyssNotable9",   25524, "Vile Treasures", preferredVariantGraphId: 40536, preferredVariantDatId: "AtlasAbyssNotable9b"),
            new("AtlasAbyssNotable10",  48255, "Ghastly Relics"),
            new("AtlasAbyssNotable17",  59874, "Armaments of Evil"),
            new("AtlasAbyssNotable16",  41515, "Rotting Bones"),
            new("AtlasAbyssNotable6",   26306, "Dark Bloodlines"),
            new("AtlasAbyssNotable2",   64878, "Abyssal Ire")
        };

        private static readonly AtlasPlanNode[] RitualPlan =
        {
            new("AtlasRitualNotable6",   39561, "Traveller's Woe", preferredVariantGraphId: 19267, preferredVariantDatId: "AtlasRitualNotable6c"),
            new("AtlasRitualNotable2",   20223, "Invigorated Sacrifices", preferredVariantGraphId: 44681, preferredVariantDatId: "AtlasRitualNotable2c"),
            new("AtlasRitualNotable4",   62548, "Tempting Offers"),
            new("AtlasRitualNotable16_", 50899, "Magnanimous Offerings"),
            new("AtlasRitualNotable12",  50796, "Royal Tithe"),
            new("AtlasRitualNotable1",   57558, "From the Mists"),
            new("AtlasRitualNotable5_",  41045, "Reborn in Shadow"),
            new("AtlasRitualNotable8",   15208, "Patient Devotion"),
            new("AtlasRitualNotable7",   27588, "Between Two Worlds"),
            new("AtlasRitualNotable9",   9044,  "Altered Faith"),
            new("AtlasRitualNotable14",  62996, "Ongoing Chants"),
            new("AtlasRitualNotable19",  58461, "Hour of the Nameless")
        };

        private static readonly AtlasPlanNode[] ExpeditionPlan =
        {
            new("AtlasExpeditionNotable9_", 12090, "Expanding Territory", preferredVariantGraphId: 6730, preferredVariantDatId: "AtlasExpeditionNotable9a"),
            new("AtlasExpeditionNotable12", 2098,  "Gaining Traction"),
            new("AtlasExpeditionNotable7_", 52933, "Steady Development", preferredVariantGraphId: 8574, preferredVariantDatId: "AtlasExpeditionNotable7a"),
            new("AtlasExpeditionNotable8",  182,   "Strategic Advantage", preferredVariantGraphId: 19064, preferredVariantDatId: "AtlasExpeditionNotable8a"),
            new("AtlasExpeditionNotable1",  379,   "Cultivate the Sea", preferredVariantGraphId: 16342, preferredVariantDatId: "AtlasExpeditionNotable1f"),
            new("AtlasExpeditionNotable6",  51877, "Calculated Investment", preferredVariantGraphId: 21181, preferredVariantDatId: "AtlasExpeditionNotable6c"),
            new("AtlasExpeditionNotable2_", 42673, "Double or Nothing", preferredVariantGraphId: 12321, preferredVariantDatId: "AtlasExpeditionNotable2a"),
            new("AtlasExpeditionNotable10", 11918, "Sown Seeds"),
            new("AtlasExpeditionNotable3_", 11295, "The Quest Continues"),
            new("AtlasExpeditionNotable4",  33248, "Feeling Lucky?"),
            new("AtlasExpeditionNotable11", 41292, "Face the Past")
        };

        private static readonly AtlasPlanNode[] TemplePlan =
        {
            new("AtlasIncursionNotable1",  63159, "Training and Preparation"),
            new("AtlasIncursionNotable2",  50623, "Stolen Authority"),
            new("AtlasIncursionNotable7",  40651, "Protected Treasures"),
            new("AtlasIncursionNotable5_", 9471,  "Transcendent Progress"),
            new("AtlasIncursionNotable6_", 32210, "Secrets of the Ancients"),
            new("AtlasIncursionNotable9",  56804, "Expanded Designs"),
            new("AtlasIncursionNotable16", 13222, "Riches of the Empire"),
            new("AtlasIncursionNotable10", 6151,  "Atziri's Assets", preferredVariantGraphId: 18647, preferredVariantDatId: "AtlasIncursionNotable10c"),
            new("AtlasIncursionNotable13", 18154, "Military Reinforcements"),
            new("AtlasIncursionNotable4",  14731, "Power Relays")
        };

        public static IReadOnlyList<AtlasPlanNode> GetOrderedAtlasPlan(AtlasSubtreePool pool, string effectiveStrategy)
        {
            return pool switch
            {
                AtlasSubtreePool.Delirium => DeliriumSimulacrumPlan,
                AtlasSubtreePool.Breach => BreachPlan,
                AtlasSubtreePool.Abyss => AbyssPlan,
                AtlasSubtreePool.Ritual => RitualPlan,
                AtlasSubtreePool.Expedition => ExpeditionPlan,
                AtlasSubtreePool.Temple => TemplePlan,
                _ => string.Equals(effectiveStrategy, "AbyssAndCurrency", StringComparison.OrdinalIgnoreCase)
                    ? GenericAbyssAndCurrencyPlan
                    : GenericSustainAndDensityPlan
            };
        }

        private static bool MatchesPlanNode(AtlasPassiveCandidateInput candidate, AtlasPlanNode target)
        {
            if (candidate == null)
                return false;
            if (!string.IsNullOrEmpty(target.DatId) &&
                string.Equals(candidate.DatId, target.DatId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            return target.GraphId > 0 && candidate.NodeId == target.GraphId;
        }

        public static AtlasAllocationPick SelectNextAtlasPassiveCandidate(
            AtlasSubtreePool pool,
            IReadOnlyList<AtlasPassiveCandidateInput> allNodes,
            string effectiveStrategy,
            int playerLevel,
            ISet<int> failedNodeIds = null)
        {
            if (allNodes == null || allNodes.Count == 0)
                return null;

            var poolNodes = allNodes
                .Where(n => n != null && ClassifyAtlasSubtree(n.DatId, n.NodeId) == pool)
                .ToList();
            if (poolNodes.Count == 0)
                return null;

            var plan = GetOrderedAtlasPlan(pool, effectiveStrategy);
            var allocatablePool = poolNodes
                .Where(n => !n.IsAllocated &&
                            n.CanBeAllocate &&
                            (failedNodeIds == null || !failedNodeIds.Contains(n.NodeId)))
                .ToList();
            if (allocatablePool.Count == 0)
                return null;

            // Layer 1: Direct ordered plan target that is immediately CanBeAllocate
            foreach (var step in plan)
            {
                if (step.MinLevelGate > 0 && playerLevel > 0 && playerLevel < step.MinLevelGate)
                    continue;

                var match = allocatablePool.FirstOrDefault(n => MatchesPlanNode(n, step));
                if (match == null)
                    continue;

                bool unmappedVariant = match.HasVariantsOrMastery && step.PreferredVariantGraphId <= 0;
                if (IsBlockedAtlasPassive(match.Name, match.DatId, match.NodeId, match.StatTexts, unmappedVariant))
                    continue;

                return new AtlasAllocationPick
                {
                    NodeId = match.NodeId,
                    VariantMasteryId = step.PreferredVariantGraphId,
                    Pool = pool,
                    Name = string.IsNullOrWhiteSpace(match.Name) ? step.DisplayName : match.Name,
                    Reason = "OrderedPlan"
                };
            }

            // Layer 2: Geometric shortest Euclidean path step in AtlasSkillPanel.PasDict toward the next unallocated plan target
            AtlasPassiveCandidateInput nextTarget = null;
            foreach (var step in plan)
            {
                if (step.MinLevelGate > 0 && playerLevel > 0 && playerLevel < step.MinLevelGate)
                    continue;

                var cand = poolNodes.FirstOrDefault(n => MatchesPlanNode(n, step));
                if (cand == null || cand.IsAllocated)
                    continue;

                bool unmappedVariant = cand.HasVariantsOrMastery && step.PreferredVariantGraphId <= 0;
                if (IsBlockedAtlasPassive(cand.Name, cand.DatId, cand.NodeId, cand.StatTexts, unmappedVariant))
                    continue;

                if (cand.HasCoord)
                {
                    nextTarget = cand;
                    break;
                }
            }

            if (nextTarget != null)
            {
                AtlasPassiveCandidateInput bestStep = null;
                double bestDist = double.MaxValue;
                foreach (var n in allocatablePool)
                {
                    if (!n.HasCoord)
                        continue;
                    if (IsBlockedAtlasPassive(n.Name, n.DatId, n.NodeId, n.StatTexts, n.HasVariantsOrMastery))
                        continue;

                    double dx = n.X - nextTarget.X;
                    double dy = n.Y - nextTarget.Y;
                    double dist = (dx * dx) + (dy * dy);
                    if (dist < bestDist)
                    {
                        bestDist = dist;
                        bestStep = n;
                    }
                }

                if (bestStep != null)
                {
                    return new AtlasAllocationPick
                    {
                        NodeId = bestStep.NodeId,
                        VariantMasteryId = 0,
                        Pool = pool,
                        Name = string.IsNullOrWhiteSpace(bestStep.Name) ? $"AtlasNode_{bestStep.NodeId}" : bestStep.Name,
                        Reason = $"GeoStep->{nextTarget.Name}"
                    };
                }
            }

            // Layer 3: Safe fallback to deterministic positive scorer (requires > 30.0 so blind travel nodes are skipped)
            AtlasPassiveCandidateInput bestFallback = null;
            double bestScore = 30.0;
            foreach (var n in allocatablePool)
            {
                if (IsBlockedAtlasPassive(n.Name, n.DatId, n.NodeId, n.StatTexts, n.HasVariantsOrMastery))
                    continue;

                double sc = ScoreAtlasPassiveNode(n.Name, n.DatId, n.StatTexts, n.HasVariantsOrMastery);
                if (sc > bestScore)
                {
                    bestScore = sc;
                    bestFallback = n;
                }
            }

            if (bestFallback != null)
            {
                return new AtlasAllocationPick
                {
                    NodeId = bestFallback.NodeId,
                    VariantMasteryId = 0,
                    Pool = pool,
                    Name = string.IsNullOrWhiteSpace(bestFallback.Name) ? $"AtlasNode_{bestFallback.NodeId}" : bestFallback.Name,
                    Reason = $"FallbackScore({bestScore:F0})"
                };
            }

            return null;
        }

        private static Dictionary<AtlasSubtreePool, int> GetAvailableAtlasPools()
        {
            var pools = new Dictionary<AtlasSubtreePool, int>();
            try
            {
                int generic = LokiPoe.InstanceInfo.GenericAtlasPassivePointsAvailable;
                int delirium = LokiPoe.InstanceInfo.DeliriumAtlasPassivePointsAvailable;
                int breach = LokiPoe.InstanceInfo.BreachAtlasPassivePointsAvailable;
                int ritual = LokiPoe.InstanceInfo.RitualAtlasPassivePointsAvailable;
                int expedition = LokiPoe.InstanceInfo.ExpeditionAtlasPassivePointsAvailable;
                int abyss = LokiPoe.InstanceInfo.AbyssAtlasPassivePointsAvailable;
                int temple = LokiPoe.InstanceInfo.TempleAtlasPassivePointsAvailable;

                if (generic > 0) pools[AtlasSubtreePool.Generic] = generic;
                if (delirium > 0) pools[AtlasSubtreePool.Delirium] = delirium;
                if (breach > 0) pools[AtlasSubtreePool.Breach] = breach;
                if (ritual > 0) pools[AtlasSubtreePool.Ritual] = ritual;
                if (expedition > 0) pools[AtlasSubtreePool.Expedition] = expedition;
                if (abyss > 0) pools[AtlasSubtreePool.Abyss] = abyss;
                if (temple > 0) pools[AtlasSubtreePool.Temple] = temple;
            }
            catch { }
            return pools;
        }

        private static bool IsSafeHubForAtlasAllocation()
        {
            var area = LokiPoe.CurrentWorldArea;
            if (area == null)
                return false;

            if (!(area.IsHideoutArea || string.Equals(area.Id, "G_Endgame_Town", StringComparison.OrdinalIgnoreCase)))
                return false;

            try
            {
                if (LokiPoe.InGameState.NpcDialogUi.IsOpened ||
                    LokiPoe.InGameState.StashUi.IsOpened ||
                    LokiPoe.InGameState.AtlasUi.IsOpened ||
                    LokiPoe.InGameState.NPCBuyWindowUi.IsOpened ||
                    LokiPoe.InGameState.DisenchantUi.IsOpened ||
                    LokiPoe.InGameState.ReforgingBenchUi.IsOpened ||
                    LokiPoe.InGameState.RewardUi.IsOpened ||
                    LokiPoe.InGameState.WorldUi.IsOpened ||
                    LokiPoe.InGameState.SkillsUi.IsOpened)
                {
                    return false;
                }
            }
            catch
            {
                return false;
            }

            return true;
        }

        public static ushort ResolveClassStartNodeId(
            System.Collections.Generic.IReadOnlyDictionary<ushort, DreamPoeBot.Loki.RemoteMemoryObjects.ServerData.PassiveSkillGraphNode> graph,
            string className)
        {
            if (graph == null || graph.Count == 0)
                return 0;

            var idMap = new System.Collections.Generic.Dictionary<ushort, string>(graph.Count);
            foreach (var kvp in graph)
            {
                if (kvp.Value != null)
                    idMap[kvp.Key] = kvp.Value.Id ?? string.Empty;
            }
            return ResolveClassStartNodeIdFromIds(idMap, className);
        }

        public static ushort ResolveClassStartNodeIdFromIds(
            System.Collections.Generic.IReadOnlyDictionary<ushort, string> idByGraphId,
            string className)
        {
            if (idByGraphId == null || idByGraphId.Count == 0)
                return 0;

            string target = (className ?? string.Empty).Trim().ToLowerInvariant();
            string[] candidates = target switch
            {
                "sorceress" => new[] { "sorceress", "witch" },
                "witch" => new[] { "witch", "sorceress" },
                "ranger" => new[] { "ranger", "huntress" },
                "huntress" => new[] { "huntress", "ranger" },
                "duelist" => new[] { "duelist", "mercenary", "warrior" },
                "monk" => new[] { "monk" },
                "mercenary" => new[] { "mercenary" },
                "warrior" => new[] { "warrior" },
                "druid" => new[] { "druid", "witch" },
                _ => new[] { target }
            };

            // Fast exact PoE2 base-tree root graph IDs (id='duelist597', 'witch595', 'ranger596', 'marauder594', 'templar598').
            ushort knownRootId = target switch
            {
                "duelist" or "mercenary" => 50986,
                "witch" or "sorceress" or "druid" => 54447,
                "ranger" or "huntress" => 50459,
                "warrior" or "marauder" => 47175,
                "templar" => 61525,
                _ => 0
            };
            if (knownRootId != 0 && idByGraphId.ContainsKey(knownRootId))
                return knownRootId;

            foreach (var cand in candidates)
            {
                if (string.IsNullOrWhiteSpace(cand)) continue;
                foreach (var kvp in idByGraphId)
                {
                    if (string.Equals(kvp.Value, cand, StringComparison.OrdinalIgnoreCase) ||
                        (!string.IsNullOrEmpty(kvp.Value) &&
                         kvp.Value.StartsWith(cand, StringComparison.OrdinalIgnoreCase) &&
                         kvp.Value.Length > cand.Length &&
                         char.IsDigit(kvp.Value[cand.Length]) &&
                         !kvp.Value.Contains("_", StringComparison.Ordinal)))
                    {
                        return kvp.Key;
                    }
                }
            }

            // Never fall back to the Witch start node (54447) for non-Witch/Sorceress classes,
            // otherwise off-path refund logic can wipe an entire Duelist/Mercenary/Warrior tree.
            bool isWitchSide = target == "witch" || target == "sorceress" || target == "druid" || string.IsNullOrEmpty(target);
            if (isWitchSide && idByGraphId.ContainsKey(54447))
                return 54447;

            return 0;
        }

        public static System.Collections.Generic.IReadOnlyCollection<uint> GetNativeAllocatedAtlasPassiveIds()
        {
            try
            {
                var ids = LokiPoe.InstanceInfo.AtlasPassiveSkillIds;
                if (ids != null)
                    return ids;
            }
            catch { }

            return Array.Empty<uint>();
        }

        private static System.Reflection.MethodInfo _cachedAtlasChooseInternalMi;
        private static bool _atlasChooseInternalSearched;

        private static bool TryChooseLeagueAtlasPassiveFallback(int nodeId, long nodeAddr)
        {
            if (nodeAddr == 0)
                return false;

            try
            {
                if (!_atlasChooseInternalSearched)
                {
                    _atlasChooseInternalSearched = true;
                    _cachedAtlasChooseInternalMi = typeof(LokiPoe.InGameState.AtlasSkillsUi)
                        .GetMethods(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                        .FirstOrDefault(m =>
                        {
                            if (!m.ReturnType.IsEnum)
                                return false;
                            var ps = m.GetParameters();
                            return ps.Length == 2 &&
                                   ps[0].ParameterType == typeof(long) &&
                                   ps[1].ParameterType == typeof(int);
                        });
                }

                if (_cachedAtlasChooseInternalMi == null)
                    return false;

                object res = _cachedAtlasChooseInternalMi.Invoke(null, new object[] { nodeAddr, nodeId });
                return res != null && (Convert.ToInt32(res) == 0 || string.Equals(res.ToString(), "None", StringComparison.OrdinalIgnoreCase));
            }
            catch
            {
                return false;
            }
        }

        public static AtlasSubtreePool? MapAtlasTreeTooltipToPool(string tooltip)
        {
            if (string.IsNullOrWhiteSpace(tooltip))
                return null;
            if (tooltip.Contains("Breach Skill Points", StringComparison.OrdinalIgnoreCase))
                return AtlasSubtreePool.Breach;
            if (tooltip.Contains("Expedition Skill Points", StringComparison.OrdinalIgnoreCase))
                return AtlasSubtreePool.Expedition;
            if (tooltip.Contains("Delirium Skill Points", StringComparison.OrdinalIgnoreCase))
                return AtlasSubtreePool.Delirium;
            if (tooltip.Contains("Ritual Skill Points", StringComparison.OrdinalIgnoreCase))
                return AtlasSubtreePool.Ritual;
            if (tooltip.Contains("Abyss Skill Points", StringComparison.OrdinalIgnoreCase))
                return AtlasSubtreePool.Abyss;
            if (tooltip.Contains("Temple Skill Points", StringComparison.OrdinalIgnoreCase))
                return AtlasSubtreePool.Temple;
            if (tooltip.Contains("Atlas Skill Points", StringComparison.OrdinalIgnoreCase))
                return AtlasSubtreePool.Generic;
            return null;
        }

        private static bool TryGetElementClientCenter(Element el, out int cx, out int cy, bool allowOffscreen = false)
        {
            cx = 0;
            cy = 0;
            if (el == null)
                return false;
            try
            {
                var getRect = typeof(Element).GetMethod("GetClientRect", Type.EmptyTypes);
                object rectObj = getRect?.Invoke(el, null);
                if (rectObj == null)
                    return false;
                var rt = rectObj.GetType();
                float x = Convert.ToSingle(rt.GetProperty("X")?.GetValue(rectObj));
                float y = Convert.ToSingle(rt.GetProperty("Y")?.GetValue(rectObj));
                float w = Convert.ToSingle(rt.GetProperty("Width")?.GetValue(rectObj));
                float h = Convert.ToSingle(rt.GetProperty("Height")?.GetValue(rectObj));
                if (w <= 1f || h <= 1f)
                    return false;
                cx = (int)Math.Round(x + w * 0.5f);
                cy = (int)Math.Round(y + h * 0.5f);
                return allowOffscreen || (cx > 0 && cy > 0);
            }
            catch
            {
                return false;
            }
        }

        public static int ResolveAtlasTabButtonIndex(IReadOnlyList<string> tooltips, AtlasSubtreePool targetPool)
        {
            if (tooltips == null || tooltips.Count == 0)
                return -1;

            for (int i = 0; i < tooltips.Count; i++)
            {
                var mapped = MapAtlasTreeTooltipToPool(tooltips[i]);
                if (mapped.HasValue && mapped.Value == targetPool)
                    return i;
            }

            if (tooltips.Count >= 7)
            {
                int fallbackIdx = targetPool switch
                {
                    AtlasSubtreePool.Generic => 0,
                    AtlasSubtreePool.Breach => 1,
                    AtlasSubtreePool.Expedition => 2,
                    AtlasSubtreePool.Delirium => 3,
                    AtlasSubtreePool.Ritual => 4,
                    AtlasSubtreePool.Abyss => 5,
                    AtlasSubtreePool.Temple => 6,
                    _ => -1
                };
                if (fallbackIdx >= 0 && fallbackIdx < tooltips.Count)
                    return fallbackIdx;
            }

            return -1;
        }

        private static Element FindAtlasSubtreeTabList(Element panel)
        {
            if (panel?.Children == null)
                return null;

            // Search BFS up to depth 3 because AtlasSkillPanel.Children re-indexes between
            // Children[2].Children[0] and Children[8].Children[0] across PoE2 / DPB2 builds.
            var queue = new Queue<(Element El, int Depth)>();
            queue.Enqueue((panel, 0));
            Element fallbackSevenList = null;

            while (queue.Count > 0)
            {
                var (cur, depth) = queue.Dequeue();
                if (cur?.Children == null || cur.Children.Count == 0)
                    continue;

                int matchedTooltips = 0;
                for (int i = 0; i < cur.Children.Count; i++)
                {
                    var child = cur.Children[i];
                    if (child == null) continue;
                    string tip = string.Empty;
                    try { tip = child.Tooltip?.Text ?? string.Empty; } catch { }
                    if (MapAtlasTreeTooltipToPool(tip).HasValue)
                        matchedTooltips++;
                }

                if (matchedTooltips >= 3)
                    return cur;

                if (fallbackSevenList == null && cur.Children.Count == 7 && depth >= 1)
                {
                    bool allHaveSize = true;
                    for (int i = 0; i < 7; i++)
                    {
                        if (!TryGetElementClientCenter(cur.Children[i], out _, out _))
                        {
                            allHaveSize = false;
                            break;
                        }
                    }
                    if (allHaveSize)
                        fallbackSevenList = cur;
                }

                if (depth < 3)
                {
                    for (int i = 0; i < cur.Children.Count; i++)
                    {
                        var child = cur.Children[i];
                        if (child?.Children != null && child.Children.Count > 0)
                            queue.Enqueue((child, depth + 1));
                    }
                }
            }

            return fallbackSevenList;
        }

        private static async Task<bool> TrySelectAtlasSubtreeTabAsync(AtlasSubtreePool targetPool)
        {
            try
            {
                var panel = DreamPoeBot.Loki.Controllers.GameController.Instance?.Game?.IngameState?.IngameUi?.AtlasSkillPanel;
                var tabList = FindAtlasSubtreeTabList(panel);
                if (tabList == null || tabList.Children == null || tabList.Children.Count == 0)
                {
                    Log.WarnFormat("[AutoAllocatePassivesTask] Could not locate AtlasSkillPanel subtree tab list for '{0}' (panelChildren={1}).",
                        targetPool, panel?.Children?.Count ?? -1);
                    return false;
                }

                var tooltips = new List<string>(tabList.Children.Count);
                for (int i = 0; i < tabList.Children.Count; i++)
                {
                    string tip = string.Empty;
                    try { tip = tabList.Children[i]?.Tooltip?.Text ?? string.Empty; } catch { }
                    tooltips.Add(tip);
                }

                int btnIdx = ResolveAtlasTabButtonIndex(tooltips, targetPool);
                if (btnIdx < 0 || btnIdx >= tabList.Children.Count)
                {
                    Log.WarnFormat("[AutoAllocatePassivesTask] Could not resolve tab button index for '{0}' among {1} tab(s).",
                        targetPool, tabList.Children.Count);
                    return false;
                }

                var targetBtn = tabList.Children[btnIdx];
                if (!TryGetElementClientCenter(targetBtn, out int cx, out int cy))
                {
                    Log.WarnFormat("[AutoAllocatePassivesTask] Tab button '{0}' (idx={1}) has invalid client rect.", targetPool, btnIdx);
                    return false;
                }

                Log.InfoFormat("[AutoAllocatePassivesTask] Selecting Atlas subtree tab '{0}' (idx={1}) @ ({2},{3}).", targetPool, btnIdx, cx, cy);
                MouseManager.SetMousePosition(new Vector2i(cx, cy), false);
                await Coroutine.Sleep(60);
                MouseManager.ClickLMB(cx, cy);
                await Coroutine.Sleep(360);
                return true;
            }
            catch (Exception ex)
            {
                Log.WarnFormat("[AutoAllocatePassivesTask] TrySelectAtlasSubtreeTabAsync({0}) failed: {1}", targetPool, ex.Message);
                return false;
            }
        }

        private static async Task<bool> TryClickAtlasNodeElementAsync(int nodeId, long nodeAddr)
        {
            if (nodeAddr == 0)
                return false;
            try
            {
                var el = LokiPoe.GetElement<Element>(nodeAddr);
                if (!TryGetElementClientCenter(el, out int cx, out int cy, allowOffscreen: true))
                {
                    Log.InfoFormat("[AutoAllocatePassivesTask] Node {0} (addr=0x{1:X}) has no valid client rect; cannot click/pan.", nodeId, nodeAddr);
                    return false;
                }

                var cl = LokiPoe.ClientWindowInfo.Client;
                int winW = Math.Max(800, cl.Right - cl.Left);
                int winH = Math.Max(600, cl.Bottom - cl.Top);
                if (cx < 60 || cx > winW - 120 || cy < 80 || cy > winH - 140)
                {
                    // Zoom out AtlasSkillsUi canvas up to 5 notches and re-check client rect before giving up.
                    int midX = winW / 2;
                    int midY = winH / 2;
                    MouseManager.SetMousePosition(new Vector2i(midX, midY), false);
                    for (int z = 0; z < 5; z++)
                    {
                        await Coroutine.Sleep(50);
                        mouse_event(MOUSEEVENTF_WHEEL, 0, 0, unchecked((uint)-240), UIntPtr.Zero);
                        await Coroutine.Sleep(160);
                        el = LokiPoe.GetElement<Element>(nodeAddr);
                        if (TryGetElementClientCenter(el, out cx, out cy, allowOffscreen: true) &&
                            cx >= 60 && cx <= winW - 120 && cy >= 80 && cy <= winH - 140)
                        {
                            Log.InfoFormat("[AutoAllocatePassivesTask] Zoomed out AtlasSkillsUi ({0} step(s)) to bring node {1} into viewport @ ({2},{3}).", z + 1, nodeId, cx, cy);
                            break;
                        }
                    }
                    if (cx < 60 || cx > winW - 120 || cy < 80 || cy > winH - 140)
                    {
                        // Bounded pan-drag toward the node when it lies outside the zoomed-out canvas
                        // (e.g. Abyss/Temple trees centered around Y=1500..2000 or negative X).
                        for (int p = 0; p < 5; p++)
                        {
                            int dx = midX - cx;
                            int dy = midY - cy;
                            int dragX = Math.Clamp(dx, -360, 360);
                            int dragY = Math.Clamp(dy, -300, 300);
                            if (Math.Abs(dragX) < 12 && Math.Abs(dragY) < 12)
                                break;

                            int sx = midX;
                            int sy = midY;
                            int ex = Math.Clamp(sx + dragX, 120, winW - 180);
                            int ey = Math.Clamp(sy + dragY, 120, winH - 160);
                            MouseManager.SetMousePosition(new Vector2i(sx, sy), false);
                            await Coroutine.Sleep(50);
                            MouseManager.PressLMB(sx, sy);
                            try
                            {
                                await Coroutine.Sleep(50);
                                MouseManager.SetMousePosition(new Vector2i(ex, ey), false);
                                await Coroutine.Sleep(110);
                            }
                            finally
                            {
                                MouseManager.ReleaseLMB(ex, ey);
                            }
                            await Coroutine.Sleep(180);

                            el = LokiPoe.GetElement<Element>(nodeAddr);
                            if (TryGetElementClientCenter(el, out cx, out cy, allowOffscreen: true) &&
                                cx >= 60 && cx <= winW - 120 && cy >= 80 && cy <= winH - 140)
                            {
                                Log.InfoFormat("[AutoAllocatePassivesTask] Panned AtlasSkillsUi ({0} drag(s)) to bring node {1} into viewport @ ({2},{3}).", p + 1, nodeId, cx, cy);
                                break;
                            }
                        }
                    }

                    if (cx < 60 || cx > winW - 120 || cy < 80 || cy > winH - 140)
                    {
                        Log.InfoFormat("[AutoAllocatePassivesTask] Node {0} rect center ({1},{2}) still outside safe viewport ({3}x{4}) after zoom-out + pan.", nodeId, cx, cy, winW, winH);
                        return false;
                    }
                }

                bool applyBefore = LokiPoe.InGameState.AtlasSkillsUi.IsApplyEnabled || LokiPoe.InGameState.AtlasSkillsUi.IsApplyVisible;
                MouseManager.SetMousePosition(new Vector2i(cx, cy), false);
                await Coroutine.Sleep(80);
                MouseManager.ClickLMB(cx, cy);
                await Coroutine.Sleep(260);
                bool applyAfter = LokiPoe.InGameState.AtlasSkillsUi.IsApplyEnabled || LokiPoe.InGameState.AtlasSkillsUi.IsApplyVisible;
                if (applyAfter && !applyBefore)
                    return true;
                bool isNowAlloc = LokiPoe.InGameState.AtlasSkillsUi.IsAllocated(nodeId);
                if (!isNowAlloc && !applyAfter)
                    Log.InfoFormat("[AutoAllocatePassivesTask] Direct click on node {0} @ ({1},{2}) did not enable Apply (applyBefore={3}, applyAfter={4}).", nodeId, cx, cy, applyBefore, applyAfter);
                return isNowAlloc || applyAfter;
            }
            catch (Exception ex)
            {
                Log.WarnFormat("[AutoAllocatePassivesTask] TryClickAtlasNodeElementAsync({0}) failed: {1}", nodeId, ex.Message);
                return false;
            }
        }

        private static readonly Dictionary<AtlasSubtreePool, int> _cappedAtlasPoolPoints =
            new Dictionary<AtlasSubtreePool, int>();

        internal static int ComputeCoreAtlasPointsTotal(int initialCoreAllocatedCount, int allocatedGenericThisPass)
        {
            return Math.Max(0, initialCoreAllocatedCount) + Math.Max(0, allocatedGenericThisPass);
        }

        private async Task<bool> TryAllocateAtlasPassivesInHubAsync()
        {
            var area = LokiPoe.CurrentWorldArea;
            if (area == null)
                return false;

            bool inEndgameHub = area.IsHideoutArea ||
                                string.Equals(area.Id, "G_Endgame_Town", StringComparison.OrdinalIgnoreCase);
            if (!inEndgameHub)
                return false;

            var availPools = GetAvailableAtlasPools()
                .Where(kv => !_cappedAtlasPoolPoints.TryGetValue(kv.Key, out int cappedPts) || cappedPts != kv.Value)
                .ToDictionary(kv => kv.Key, kv => kv.Value);
            int totalAvail = availPools.Values.Sum();

            if (totalAvail <= 0)
            {
                if (LokiPoe.InGameState.AtlasSkillsUi.IsOpened)
                {
                    await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.AtlasSkillsUi.IsOpened, 250, 2, "AutoAllocatePassivesTask.AtlasNoPoints");
                    return true;
                }
                return false;
            }

            if (!LokiPoe.InGameState.AtlasSkillsUi.IsOpened && !IsSafeHubForAtlasAllocation())
                return false;

            uint curHash = LokiPoe.LocalData.AreaHash;
            if (_exhaustedAtlasAllocAreaHash == curHash && !LokiPoe.InGameState.AtlasSkillsUi.IsOpened)
                return false;

            try
            {
                var hwnd = LokiPoe.ClientWindowHandle;
                if (hwnd != IntPtr.Zero && IsIconic(hwnd))
                {
                    if (!_loggedMinimizedAtlasSkip)
                    {
                        _loggedMinimizedAtlasSkip = true;
                        Log.Warn("[AutoAllocatePassivesTask] PoE2 window is minimized — deferring Atlas passive allocation until unminimized.");
                    }
                    return false;
                }
                _loggedMinimizedAtlasSkip = false;
            }
            catch { }

            if (!LokiPoe.InGameState.AtlasSkillsUi.IsOpened)
            {
                if (_atlasAllocSw.IsRunning && _atlasAllocSw.ElapsedMilliseconds < 2000)
                    return false;
                _atlasAllocSw.Restart();

                if (LokiPoe.InGameState.SkillsUi.IsOpened || LokiPoe.InGameState.InventoryUi.IsOpened)
                {
                    await UiEscapeGuard.SafeCloseUiAsync(
                        () => LokiPoe.InGameState.SkillsUi.IsOpened || LokiPoe.InGameState.InventoryUi.IsOpened,
                        250, 2, "AutoAllocatePassivesTask.ClosePreAtlasSkills");
                }

                _atlasOpenAttemptsInArea++;
                var modKey = _atlasOpenAttemptsInArea % 2 == 1 ? Keys.ControlKey : Keys.LControlKey;
                string poolSummary = string.Join(", ", availPools.Select(kv => $"{kv.Key}={kv.Value}"));
                Log.InfoFormat("[AutoAllocatePassivesTask] Atlas Passive points available ({0}) — opening AtlasSkillsUi (Ctrl+U, attempt {1})...",
                    poolSummary, _atlasOpenAttemptsInArea);
                LokiPoe.ProcessHookManager.ClearAllKeyStates();
                LokiPoe.Input.SimulateKeyEvent(Keys.U, true, false, false, modKey);

                for (int w = 0; w < 5; w++)
                {
                    await Coroutine.Sleep(180);
                    if (LokiPoe.InGameState.AtlasSkillsUi.IsOpened)
                        break;
                }

                if (!LokiPoe.InGameState.AtlasSkillsUi.IsOpened && _atlasOpenAttemptsInArea >= 2)
                {
                    Log.Warn("[AutoAllocatePassivesTask] AtlasSkillsUi did not open after 2 Ctrl+U attempts; suppressing until next hub visit.");
                    _exhaustedAtlasAllocAreaHash = curHash;
                    _atlasOpenAttemptsInArea = 0;
                    return false;
                }
                return true;
            }

            _atlasOpenAttemptsInArea = 0;
            int playerLevel = LokiPoe.Me?.Level ?? 0;
            string effectiveStrategy = ResolveEffectiveAtlasStrategy(
                ForbiddenRitesSettings.Instance.AtlasStrategyProfile,
                ForbiddenRitesSettings.Instance.PrioritizeDeliriumDecanterUnlock);

            int allocated = 0;
            int allocatedGeneric = 0;
            int initialCoreAllocatedCount = -1;
            int atlasLoopGuard = 0;
            bool anyConfirmed = false;
            var suppressedPoolsThisPass = new HashSet<AtlasSubtreePool>();
            var poolAssignFailures = new Dictionary<AtlasSubtreePool, int>();
            AtlasSubtreePool? lastSelectedTabPool = null;

            while (allocated < 20 && atlasLoopGuard < 40)
            {
                atlasLoopGuard++;
                if (!LokiPoe.InGameState.AtlasSkillsUi.IsOpened)
                    break;

                var livePools = GetAvailableAtlasPools()
                    .Where(kv => !suppressedPoolsThisPass.Contains(kv.Key))
                    .ToList();
                if (livePools.Count == 0)
                    break;

                var activePool = livePools[0].Key;
                if (lastSelectedTabPool != activePool)
                {
                    bool tabSelected = await TrySelectAtlasSubtreeTabAsync(activePool);
                    lastSelectedTabPool = activePool;
                    if (!tabSelected)
                    {
                        Log.WarnFormat("[AutoAllocatePassivesTask] Skipping Atlas subtree pool '{0}' this pass because tab selection failed.", activePool);
                        suppressedPoolsThisPass.Add(activePool);
                        continue;
                    }
                }

                var dict = LokiPoe.InGameState.AtlasSkillsUi.Dictionary_AtlasPassive;
                if (dict == null || dict.Count == 0)
                {
                    await Coroutine.Sleep(250);
                    dict = LokiPoe.InGameState.AtlasSkillsUi.Dictionary_AtlasPassive;
                    if (dict == null || dict.Count == 0)
                        break;
                }

                Dictionary<long, DatPassiveSkillWrapper> livePasByAddr = null;
                Dictionary<int, DatPassiveSkillWrapper> livePasById = null;
                var nodeCoordsById = new Dictionary<int, (float X, float Y)>();
                try
                {
                    var pasDict = DreamPoeBot.Loki.Controllers.GameController.Instance?.Game?.IngameState?.IngameUi?.AtlasSkillPanel?.PasDict;
                    if (pasDict != null && pasDict.Count > 0)
                    {
                        livePasByAddr = new Dictionary<long, DatPassiveSkillWrapper>(pasDict.Count);
                        livePasById = new Dictionary<int, DatPassiveSkillWrapper>(pasDict.Count);
                        var getClientRectMi = typeof(Element).GetMethod("GetClientRect", Type.EmptyTypes);
                        var rectType = getClientRectMi?.ReturnType;
                        var pX = rectType?.GetProperty("X");
                        var pY = rectType?.GetProperty("Y");
                        var pW = rectType?.GetProperty("Width");
                        var pH = rectType?.GetProperty("Height");
                        foreach (var pkv in pasDict)
                        {
                            if (pkv.Key == null) continue;
                            long elAddr = pkv.Value?.Address ?? 0L;
                            if (elAddr != 0 && !livePasByAddr.ContainsKey(elAddr))
                                livePasByAddr[elAddr] = pkv.Key;
                            if (pkv.Key.PassiveSkillGraphId > 0 && !livePasById.ContainsKey(pkv.Key.PassiveSkillGraphId))
                                livePasById[pkv.Key.PassiveSkillGraphId] = pkv.Key;
                            if (pkv.Key.PassiveId > 0 && !livePasById.ContainsKey(pkv.Key.PassiveId))
                                livePasById[pkv.Key.PassiveId] = pkv.Key;
                            if (pkv.Key.Index >= 0 && !livePasById.ContainsKey(pkv.Key.Index))
                                livePasById[pkv.Key.Index] = pkv.Key;

                            if (pkv.Value != null && pkv.Key.PassiveSkillGraphId > 0 &&
                                getClientRectMi != null && pX != null && pY != null && pW != null && pH != null)
                            {
                                object rectObj = getClientRectMi.Invoke(pkv.Value, null);
                                if (rectObj != null)
                                {
                                    float rx = Convert.ToSingle(pX.GetValue(rectObj));
                                    float ry = Convert.ToSingle(pY.GetValue(rectObj));
                                    float rw = Convert.ToSingle(pW.GetValue(rectObj));
                                    float rh = Convert.ToSingle(pH.GetValue(rectObj));
                                    float cx = rx + (rw * 0.5f);
                                    float cy = ry + (rh * 0.5f);
                                    if (Math.Abs(cx) > 0.1f || Math.Abs(cy) > 0.1f)
                                        nodeCoordsById[pkv.Key.PassiveSkillGraphId] = (cx, cy);
                                }
                            }
                        }
                    }
                }
                catch { }

                var allCandidates = new List<AtlasPassiveCandidateInput>(dict.Count);
                foreach (var kvp in dict)
                {
                    int nodeId = kvp.Key;
                    bool isAllocated = false;
                    bool canAlloc = false;
                    try
                    {
                        isAllocated = LokiPoe.InGameState.AtlasSkillsUi.IsAllocated(nodeId);
                        canAlloc = !isAllocated && LokiPoe.InGameState.AtlasSkillsUi.CanBeAllocate(nodeId);
                    }
                    catch { continue; }

                    var wrapper = LookupAtlasPassiveWrapper(nodeId, kvp.Value, livePasByAddr, livePasById);
                    string pName = wrapper?.Name ?? $"AtlasNode_{nodeId}";
                    string pIdStr = wrapper?.Id ?? string.Empty;
                    bool hasVariantsOrMastery = wrapper?.PassiveSkillVariants != null && wrapper.PassiveSkillVariants.Count > 0;
                    var statLines = new List<string>();
                    if (wrapper?.Stats != null)
                    {
                        foreach (var st in wrapper.Stats)
                        {
                            if (st.Key == null) continue;
                            if (!string.IsNullOrEmpty(st.Key.Description)) statLines.Add(st.Key.Description);
                            else if (!string.IsNullOrEmpty(st.Key.Name)) statLines.Add(st.Key.Name);
                            else if (!string.IsNullOrEmpty(st.Key.Id)) statLines.Add(st.Key.Id);
                        }
                    }

                    bool hasCoord = nodeCoordsById.TryGetValue(nodeId, out var xy);
                    allCandidates.Add(new AtlasPassiveCandidateInput
                    {
                        NodeId = nodeId,
                        DatId = pIdStr,
                        Name = pName,
                        StatTexts = statLines,
                        IsAllocated = isAllocated,
                        CanBeAllocate = canAlloc,
                        HasVariantsOrMastery = hasVariantsOrMastery,
                        HasCoord = hasCoord,
                        X = hasCoord ? xy.X : 0f,
                        Y = hasCoord ? xy.Y : 0f
                    });
                }

                int coreAllocatedCount = allCandidates.Count(c =>
                    c.IsAllocated && ClassifyAtlasSubtree(c.DatId, c.NodeId) == AtlasSubtreePool.Generic);
                if (initialCoreAllocatedCount < 0)
                    initialCoreAllocatedCount = coreAllocatedCount;
                AtlasProgressionService.UpdateCoreAtlasPointsAllocated(coreAllocatedCount);

                AtlasAllocationPick nextPick = null;
                nextPick = SelectNextAtlasPassiveCandidate(
                    activePool,
                    allCandidates,
                    effectiveStrategy,
                    playerLevel,
                    _failedAtlasNodeIds);
                if (nextPick == null)
                {
                    bool poolPresentInLoadedDict = allCandidates.Any(c => ClassifyAtlasSubtree(c.DatId, c.NodeId) == activePool);
                    if (!poolPresentInLoadedDict)
                    {
                        Log.WarnFormat("[AutoAllocatePassivesTask] Loaded AtlasSkillsUi dictionary ({0} nodes) contains 0 nodes for pool '{1}' — tab switch did not load '{1}'; skipping this pass without capping.",
                            allCandidates.Count, activePool);
                        suppressedPoolsThisPass.Add(activePool);
                        continue;
                    }
                    Log.InfoFormat("[AutoAllocatePassivesTask] No eligible planned/safe node found for {0} pool ({1} pts avail, strategy={2}); skipping {0} this visit.",
                        activePool, livePools[0].Value, effectiveStrategy);
                    if (!allCandidates.Any(c => ClassifyAtlasSubtree(c.DatId, c.NodeId) == activePool && !c.IsAllocated && c.CanBeAllocate))
                    {
                        _cappedAtlasPoolPoints[activePool] = livePools[0].Value;
                        Log.InfoFormat("[AutoAllocatePassivesTask] {0} pool has 0 allocatable nodes (tree capped/gateway-gated at {1} pts); suppressing Ctrl+U re-open until point count changes.",
                            activePool, livePools[0].Value);
                    }
                    suppressedPoolsThisPass.Add(activePool);
                    continue;
                }

                Log.InfoFormat("[AutoAllocatePassivesTask] [{0}] Allocating Atlas Passive '{1}' (Id={2}, Variant={3}, Reason={4}, Strategy={5})...",
                    nextPick.Pool, nextPick.Name, nextPick.NodeId, nextPick.VariantMasteryId, nextPick.Reason, effectiveStrategy);

                var chErr = nextPick.VariantMasteryId > 0
                    ? LokiPoe.InGameState.AtlasSkillsUi.ChoosePassiveMastery(nextPick.NodeId, nextPick.VariantMasteryId)
                    : LokiPoe.InGameState.AtlasSkillsUi.ChoosePassive(nextPick.NodeId);
                await Coroutine.Sleep(220);

                // DreamPoeBot.dll 0.4.5.104/0.4.6.15 ChoosePassive() can return NoPassivesToUse or FailedToAssign
                // on League sub-trees (Delirium/Breach/Ritual/Expedition/Abyss/Temple) even when CanBeAllocate is true.
                if ((chErr == LokiPoe.InGameState.ChoosePassiveError.NoPassivesToUse ||
                     chErr == LokiPoe.InGameState.ChoosePassiveError.FailedToAssign) &&
                    nextPick.Pool != AtlasSubtreePool.Generic &&
                    nextPick.VariantMasteryId <= 0 &&
                    dict.TryGetValue(nextPick.NodeId, out long fallbackNodeAddr))
                {
                    if (TryChooseLeagueAtlasPassiveFallback(nextPick.NodeId, fallbackNodeAddr))
                    {
                        Log.InfoFormat("[AutoAllocatePassivesTask] League-wheel internal fallback selected '{0}' (Id={1}, Pool={2}).",
                            nextPick.Name, nextPick.NodeId, nextPick.Pool);
                        chErr = LokiPoe.InGameState.ChoosePassiveError.None;
                        await Coroutine.Sleep(220);
                    }
                    else if (await TryClickAtlasNodeElementAsync(nextPick.NodeId, fallbackNodeAddr))
                    {
                        Log.InfoFormat("[AutoAllocatePassivesTask] Direct GetClientRect click fallback selected '{0}' (Id={1}, Pool={2}).",
                            nextPick.Name, nextPick.NodeId, nextPick.Pool);
                        chErr = LokiPoe.InGameState.ChoosePassiveError.None;
                        await Coroutine.Sleep(220);
                    }
                }

                if (chErr == LokiPoe.InGameState.ChoosePassiveError.None)
                {
                    if (LokiPoe.InGameState.AtlasSkillsUi.IsApplyEnabled || LokiPoe.InGameState.AtlasSkillsUi.IsApplyVisible)
                    {
                        var confRes = LokiPoe.InGameState.AtlasSkillsUi.ConfirmOperation();
                        Log.InfoFormat("[AutoAllocatePassivesTask] AtlasSkillsUi.ConfirmOperation() -> {0} for '{1}' (Id={2}).",
                            confRes, nextPick.Name, nextPick.NodeId);
                        await Coroutine.Sleep(260);

                        // 0.4.6.16: On Pending, verify LokiPoe.InstanceInfo.AtlasPassiveSkillIds before acting again.
                        if (string.Equals(confRes.ToString(), "Pending", StringComparison.OrdinalIgnoreCase))
                        {
                            var confirmedIds = LokiPoe.InstanceInfo.AtlasPassiveSkillIds;
                            bool applied = confirmedIds != null && confirmedIds.Contains((ushort)nextPick.NodeId);
                            if (!applied)
                            {
                                await Coroutine.Sleep(350);
                                confirmedIds = LokiPoe.InstanceInfo.AtlasPassiveSkillIds;
                                applied = confirmedIds != null && confirmedIds.Contains((ushort)nextPick.NodeId);
                            }
                            Log.InfoFormat("[AutoAllocatePassivesTask] Atlas Pending verification for Id={0}: applied={1}.",
                                nextPick.NodeId, applied);
                            if (!applied)
                            {
                                _failedAtlasNodeIds.Add(nextPick.NodeId);
                                continue;
                            }
                        }
                    }
                    allocated++;
                    poolAssignFailures.Remove(nextPick.Pool);
                    if (nextPick.Pool == AtlasSubtreePool.Generic)
                        allocatedGeneric++;
                    anyConfirmed = true;
                }
                else if (chErr == LokiPoe.InGameState.ChoosePassiveError.AlreadySelected ||
                         chErr == LokiPoe.InGameState.ChoosePassiveError.AllMasteryAlreadyAssigned)
                {
                    Log.InfoFormat("[AutoAllocatePassivesTask] Atlas ChoosePassive({0}, variant={1}) returned {2}; marking satisfied for this session.",
                        nextPick.NodeId, nextPick.VariantMasteryId, chErr);
                    _failedAtlasNodeIds.Add(nextPick.NodeId);
                    continue;
                }
                else
                {
                    Log.WarnFormat("[AutoAllocatePassivesTask] ChoosePassive({0}, variant={1}) returned {2}; blacklisting node for this session.",
                        nextPick.NodeId, nextPick.VariantMasteryId, chErr);
                    _failedAtlasNodeIds.Add(nextPick.NodeId);
                    poolAssignFailures.TryGetValue(nextPick.Pool, out int failCnt);
                    failCnt++;
                    poolAssignFailures[nextPick.Pool] = failCnt;
                    if (failCnt >= 2)
                    {
                        suppressedPoolsThisPass.Add(nextPick.Pool);
                        Log.WarnFormat("[AutoAllocatePassivesTask] Suppressing Atlas subtree pool '{0}' for this pass after {1} consecutive {2} results.",
                            nextPick.Pool, failCnt, chErr);
                    }
                }
            }

            if (allocated == 0 && suppressedPoolsThisPass.Count > 0)
            {
                _exhaustedAtlasAllocAreaHash = curHash;
            }

            if (initialCoreAllocatedCount >= 0 && allocatedGeneric > 0)
            {
                AtlasProgressionService.UpdateCoreAtlasPointsAllocated(
                    ComputeCoreAtlasPointsTotal(initialCoreAllocatedCount, allocatedGeneric));
            }

            if (!anyConfirmed && (LokiPoe.InGameState.AtlasSkillsUi.IsApplyEnabled || LokiPoe.InGameState.AtlasSkillsUi.IsApplyVisible))
            {
                var confRes = LokiPoe.InGameState.AtlasSkillsUi.ConfirmOperation();
                Log.InfoFormat("[AutoAllocatePassivesTask] Final AtlasSkillsUi.ConfirmOperation() -> {0}.", confRes);
                await Coroutine.Sleep(260);
            }

            if (LokiPoe.InGameState.AtlasSkillsUi.IsOpened)
            {
                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.AtlasSkillsUi.IsOpened, 250, 2, "AutoAllocatePassivesTask.AtlasPostAllocClose");
            }
            _atlasAllocSw.Restart();
            return true;
        }

        private static string GetRespecStateFilePath()
        {
            string settingsFile = ForbiddenRitesSettings.Instance?.FilePath
                ?? JsonSettings.GetSettingsFilePath("Default", "ForbiddenRitesBot.json");
            string settingsDir = Path.GetDirectoryName(settingsFile) ?? AppDomain.CurrentDomain.BaseDirectory;
            return Path.Combine(settingsDir, "ForbiddenRites_RespecState.json");
        }

        private static int GetPersistedRespecLevel(string charName)
        {
            if (string.IsNullOrEmpty(charName))
                return -1;
            if (string.Equals(_persistedRespecCharName, charName, StringComparison.OrdinalIgnoreCase) && _persistedRespecLevel >= 0)
                return _persistedRespecLevel;

            _persistedRespecCharName = charName;
            _persistedRespecLevel = -1;
            try
            {
                string path = GetRespecStateFilePath();
                if (File.Exists(path))
                {
                    var map = JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(path));
                    if (map != null && map.TryGetValue(charName, out int lvl))
                        _persistedRespecLevel = lvl;
                }
            }
            catch { }
            return _persistedRespecLevel;
        }

        private static void SavePersistedRespecLevel(string charName, int level)
        {
            if (string.IsNullOrEmpty(charName) || level < 1)
                return;
            _persistedRespecCharName = charName;
            _persistedRespecLevel = level;
            try
            {
                string path = GetRespecStateFilePath();
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                var map = File.Exists(path)
                    ? (JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(path)) ?? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase))
                    : new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                map[charName] = level;
                File.WriteAllText(path, JsonSerializer.Serialize(map));
            }
            catch { }
        }

        public string Name => "AutoAllocatePassivesTask";
        public string Description => "Allocates passive skill points along the active BuildProfile's ordered target notables and performs cost-effective Hooded One respecs in town.";
        public string Author => "Antigravity";
        public string Version => "2.1.0";

        public void Start()
        {
            _runSw.Restart();
            _respecCheckSw.Restart();
            _loggedPathComplete = false;
            _lastRespecAreaHash = 0;
            _respecAttemptsInArea = 0;
            _exhaustedAtlasAllocAreaHash = 0;
            _atlasOpenAttemptsInArea = 0;
            _failedAtlasNodeIds.Clear();
            _loggedMinimizedAtlasSkip = false;
            _atlasAllocSw.Reset();
        }
        public void Tick() { }
        public void Stop() { }
        public MessageResult Message(Message message) => MessageResult.Unprocessed;
        public async Task<LogicResult> Logic(Logic logic) => LogicResult.Unprovided;

        // Fallback ordered target notables for Witch ED/Contagion Lich when profile omits PassiveTargetNotables
        private static readonly string[] DefaultWitchTargetNotables = new[]
        {
            "Raw Destruction",
            "Raw Power",
            "Practiced Signs",
            "Pure Energy",
            "Dampening Shield",
            "Rapid Recharge",
            "Spiral into Insanity",
            "Spiral into Mania",
            "Lingering Horror",
            "Chronomancy",
            "Lasting Incantations",
            "Melding",
            "Void",
            "Event Horizon",
            "Dark Entries",
            "Wither Away",
            "Spaghettification",
            "Chaos Inoculation"
        };

        private sealed class PassiveTreeGraphJson
        {
            public Dictionary<string, List<ushort>> Edges { get; set; }
            public Dictionary<string, ushort> WitchToBase { get; set; }
            public Dictionary<string, ushort> BaseToWitch { get; set; }
        }

        private static readonly object TreeGraphLock = new object();
        private static bool _treeGraphLoaded;
        private static Dictionary<ushort, List<ushort>> _treeEdges;
        private static Dictionary<ushort, ushort> _witchToBase;
        private static Dictionary<ushort, ushort> _baseToWitch;

        private static void EnsurePassiveTreeGraphLoaded()
        {
            if (_treeGraphLoaded)
                return;
            lock (TreeGraphLock)
            {
                if (_treeGraphLoaded)
                    return;
                _treeGraphLoaded = true;
                try
                {
                    string asmDir = Path.GetDirectoryName(typeof(AutoAllocatePassivesTask).Assembly.Location) ?? string.Empty;
                    string candidate = Path.Combine(asmDir, "PassiveTreeGraph.json");
                    if (!File.Exists(candidate))
                    {
                        string fallback = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Plugins", "ForbiddenRitesBot", "PassiveTreeGraph.json");
                        if (File.Exists(fallback))
                            candidate = fallback;
                    }
                    if (!File.Exists(candidate))
                        return;

                    var parsed = Newtonsoft.Json.JsonConvert.DeserializeObject<PassiveTreeGraphJson>(File.ReadAllText(candidate));
                    if (parsed?.Edges == null)
                        return;

                    _treeEdges = new Dictionary<ushort, List<ushort>>(parsed.Edges.Count);
                    foreach (var kvp in parsed.Edges)
                    {
                        if (ushort.TryParse(kvp.Key, out ushort id) && kvp.Value != null)
                            _treeEdges[id] = kvp.Value;
                    }
                    _witchToBase = new Dictionary<ushort, ushort>();
                    if (parsed.WitchToBase != null)
                    {
                        foreach (var kvp in parsed.WitchToBase)
                        {
                            if (ushort.TryParse(kvp.Key, out ushort wid))
                                _witchToBase[wid] = kvp.Value;
                        }
                    }
                    _baseToWitch = new Dictionary<ushort, ushort>();
                    if (parsed.BaseToWitch != null)
                    {
                        foreach (var kvp in parsed.BaseToWitch)
                        {
                            if (ushort.TryParse(kvp.Key, out ushort bid))
                                _baseToWitch[bid] = kvp.Value;
                        }
                    }
                    Log.InfoFormat("[AutoAllocatePassivesTask] Loaded PassiveTreeGraph.json ({0} nodes, {1} Witch overrides).",
                        _treeEdges.Count, _baseToWitch.Count);
                }
                catch (Exception ex)
                {
                    Log.WarnFormat("[AutoAllocatePassivesTask] Failed to load PassiveTreeGraph.json: {0}", ex.Message);
                }
            }
        }

        private static IEnumerable<DreamPoeBot.Loki.RemoteMemoryObjects.ServerData.PassiveSkillGraphNode> GetLinkedPassiveNodes(
            ushort nodeId,
            System.Collections.Generic.Dictionary<ushort, DreamPoeBot.Loki.RemoteMemoryObjects.ServerData.PassiveSkillGraphNode> graph)
        {
            EnsurePassiveTreeGraphLoaded();
            bool isWitch = LokiPoe.Me != null && LokiPoe.Me.Class == CharacterClass.Witch;
            // PoE2 1.0 exposes live LinkedPassiveNode edges for all classes (including Duelist 50986).
            // Prefer live edges for non-Witch classes so stale pre-1.0 PassiveTreeGraph.json cannot hide real paths.
            if (!isWitch && graph.TryGetValue(nodeId, out var liveNode) && liveNode?.LinkedPassiveNode != null && liveNode.LinkedPassiveNode.Count > 0)
                return liveNode.LinkedPassiveNode;

            if (_treeEdges != null && _treeEdges.Count > 0)
            {
                ushort baseId = nodeId;
                if (isWitch && _witchToBase != null && _witchToBase.TryGetValue(nodeId, out ushort mappedBase))
                    baseId = mappedBase;

                if (_treeEdges.TryGetValue(baseId, out var neighbors))
                {
                    var result = new List<DreamPoeBot.Loki.RemoteMemoryObjects.ServerData.PassiveSkillGraphNode>(neighbors.Count);
                    foreach (ushort nBaseId in neighbors)
                    {
                        ushort resolvedId = nBaseId;
                        if (isWitch && _baseToWitch != null && _baseToWitch.TryGetValue(nBaseId, out ushort witchId) && graph.ContainsKey(witchId))
                            resolvedId = witchId;

                        if (graph.TryGetValue(resolvedId, out var nNode) && nNode != null)
                            result.Add(nNode);
                    }
                    return result;
                }
            }

            if (graph.TryGetValue(nodeId, out var rawNode) && rawNode?.LinkedPassiveNode != null)
                return rawNode.LinkedPassiveNode;

            return Array.Empty<DreamPoeBot.Loki.RemoteMemoryObjects.ServerData.PassiveSkillGraphNode>();
        }

        public static bool IsEternalLifeAllocated(bool hasEternalLifeStat, IEnumerable<string> allocatedPassiveNames)
        {
            if (hasEternalLifeStat)
                return true;

            if (allocatedPassiveNames != null)
            {
                foreach (string pName in allocatedPassiveNames)
                {
                    if (string.IsNullOrWhiteSpace(pName))
                        continue;
                    if (pName.Contains("Eternal Life", StringComparison.OrdinalIgnoreCase) ||
                        pName.Contains("EternalLife", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        public static bool IsEternalLifeAllocated()
        {
            try
            {
                if (!LokiPoe.IsInGame || LokiPoe.Me == null)
                    return false;

                bool hasStat = false;
                try { hasStat = LokiPoe.Me.GetStat(StatTypeGGG.YourLifeCannotChangeWhileYouHaveEnergyShield) > 0; } catch { }
                return hasStat;
            }
            catch
            {
                return false;
            }
        }

        public static bool CanAllocateChaosInoculation(bool eternalLifeAllocated, int energyShieldMax, int minEsForCi = 7500)
        {
            return eternalLifeAllocated && energyShieldMax >= Math.Max(1, minEsForCi);
        }

        public static bool IsExcludedPassiveNode(string name, string descriptionOrStatText, uint graphId = 0)
        {
            BuildProfileDocument activeProfile = null;
            try
            {
                if (ForbiddenRitesSettings.Instance != null)
                    activeProfile = Poe2BuildProfileEngine.GetActiveProfile(ForbiddenRitesSettings.Instance);
            }
            catch { }

            return IsExcludedPassiveNode(name, descriptionOrStatText, graphId, activeProfile);
        }

        private static string NormalizePassiveMatchText(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return string.Empty;
            return Regex.Replace(raw, @"[\s_-]+", " ").Trim();
        }

        public static bool IsExcludedPassiveNode(string name, string descriptionOrStatText, uint graphId, BuildProfileDocument profileOverride)
        {
            string normName = NormalizePassiveMatchText(name);
            if (!string.IsNullOrEmpty(normName) &&
                (normName.Equals("Withering Disintegration", StringComparison.OrdinalIgnoreCase) ||
                 normName.Equals("WitheringDisintegration", StringComparison.OrdinalIgnoreCase) ||
                 normName.Contains("Withering Disintegration", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            string normStat = NormalizePassiveMatchText(descriptionOrStatText);
            if (!string.IsNullOrEmpty(normStat) &&
                (normStat.Contains("deal no Damage over Time", StringComparison.OrdinalIgnoreCase) ||
                 normStat.Contains("deals no Damage over Time", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            if (profileOverride != null)
            {
                if (profileOverride.ExcludedPassives != null && !string.IsNullOrEmpty(normName))
                {
                    foreach (string excl in profileOverride.ExcludedPassives)
                    {
                        string normExcl = NormalizePassiveMatchText(excl);
                        if (!string.IsNullOrEmpty(normExcl) &&
                            normName.Equals(normExcl, StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                }

                if (graphId > 0 && profileOverride.ExcludedPassiveGraphIds != null &&
                    profileOverride.ExcludedPassiveGraphIds.Contains((ushort)graphId))
                {
                    return true;
                }
            }

            return false;
        }

        public static bool ShouldAllowPassiveAllocationAtLevel(
            int level,
            ForbiddenRitesSettings settings,
            BuildProfileDocument profile,
            BuildProfileStage activeStage)
        {
            if (level < 70)
                return true;

            if (settings == null || !settings.AutoLoadBuildProfile || !settings.EnableStageAwareProgression)
                return false;

            if (profile == null || profile.PassiveTargetNotables == null || profile.PassiveTargetNotables.Count == 0)
                return false;

            bool hasEndgameStage = (activeStage != null && activeStage.MaxLevel >= 70) ||
                                   (profile.Stages != null && profile.Stages.Any(s => s != null && s.MaxLevel >= 70));
            return hasEndgameStage;
        }

        private static string GetPassiveNodeStatText(ushort graphId)
        {
            try
            {
                if (!LokiPoe.IsInGame)
                    return string.Empty;

                var wrapper = LookupAtlasPassiveWrapper(graphId, 0);
                if (wrapper == null)
                    return string.Empty;

                var parts = new List<string>();
                if (!string.IsNullOrWhiteSpace(wrapper.Name))
                    parts.Add(wrapper.Name);
                if (!string.IsNullOrWhiteSpace(wrapper.Id))
                    parts.Add(wrapper.Id);
                if (wrapper.Stats != null)
                {
                    foreach (var st in wrapper.Stats)
                    {
                        if (st.Key == null) continue;
                        if (!string.IsNullOrWhiteSpace(st.Key.Description)) parts.Add(st.Key.Description);
                        if (!string.IsNullOrWhiteSpace(st.Key.Name)) parts.Add(st.Key.Name);
                        if (!string.IsNullOrWhiteSpace(st.Key.Id)) parts.Add(st.Key.Id);
                    }
                }
                return string.Join(" | ", parts);
            }
            catch
            {
                return string.Empty;
            }
        }

        /// <summary>
        /// Returns true for non-allocatable PoE2 mastery hub nodes (e.g. "mastery_two_hand_6774",
        /// "oracle_totems_mastery1") that appear as graph edges in PassiveSkillGraph with 0 stats
        /// and cannot be hovered or allocated in SkillsUi.
        /// Real allocatable notables containing "Mastery" in their display name (e.g. "Temporal Mastery",
        /// "Weapon Mastery: Ruin") do not use the mastery_ / _mastery Id convention.
        /// </summary>
        public static bool IsMasteryHubNodeId(string nodeId)
        {
            if (string.IsNullOrWhiteSpace(nodeId))
                return false;

            return nodeId.StartsWith("mastery_", StringComparison.OrdinalIgnoreCase) ||
                   nodeId.IndexOf("_mastery", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsExcludedPassiveGraphNode(DreamPoeBot.Loki.RemoteMemoryObjects.ServerData.PassiveSkillGraphNode node)
        {
            if (node == null)
                return true;

            if (IsMasteryHubNodeId(node.Id))
                return true;

            string statText = GetPassiveNodeStatText(node.PassiveSkillGraphId);
            if (!string.IsNullOrWhiteSpace(node.Id))
                statText = string.IsNullOrEmpty(statText) ? node.Id : $"{node.Id} | {statText}";

            return IsExcludedPassiveNode(node.Name, statText, node.PassiveSkillGraphId);
        }

        private static LokiPoe.InGameState.SkillsUi.AttributeEnum ChooseDynamicAttribute()
        {
            var pc = LokiPoe.Me?.Components?.PlayerComponent;
            if (pc == null)
                return LokiPoe.InGameState.SkillsUi.AttributeEnum.Intelligence;

            // Keep off-attributes high enough for support gems & hybrid bases before dumping into Int
            const int minSupportStr = 35;
            const int minSupportDex = 35;
            if (pc.Intelligence >= 90)
            {
                if (pc.Strength < minSupportStr && pc.Strength <= pc.Dexterity)
                    return LokiPoe.InGameState.SkillsUi.AttributeEnum.Strength;
                if (pc.Dexterity < minSupportDex)
                    return LokiPoe.InGameState.SkillsUi.AttributeEnum.Dexterity;
            }

            return LokiPoe.InGameState.SkillsUi.AttributeEnum.Intelligence;
        }

        private static ushort FindNextNodeTowardTargetNotables(
            System.Collections.Generic.IReadOnlyList<string> targetNotables,
            int minEsForCi,
            out string matchedTargetName,
            System.Collections.Generic.ISet<ushort> skippedAlreadySelected = null)
        {
            matchedTargetName = string.Empty;
            var graph = LokiPoe.InstanceInfo.PassiveSkillGraph;
            if (graph == null || graph.Count == 0)
                return 0;

            var serverIds = new System.Collections.Generic.HashSet<ushort>(SafeGetPassiveSkillIds());
            var allocatedNodes = new System.Collections.Generic.List<DreamPoeBot.Loki.RemoteMemoryObjects.ServerData.PassiveSkillGraphNode>();
            var allocatedIds = new System.Collections.Generic.HashSet<ushort>();
            foreach (var kvp in graph)
            {
                var node = kvp.Value;
                if (node == null) continue;
                ushort id = node.PassiveSkillGraphId;
                if (SafeIsNodeAllocated(id, serverIds) ||
                    (skippedAlreadySelected != null && skippedAlreadySelected.Contains(id)))
                {
                    allocatedNodes.Add(node);
                    allocatedIds.Add(id);
                }
            }

            // If allocatedNodes contains only quest-reward flags (0 tree edges, e.g. 34570 after a full refund),
            // seed BFS from the character's class start node so allocation recovers cleanly.
            EnsurePassiveTreeGraphLoaded();
            bool hasConnectedAllocated = false;
            if (allocatedNodes.Count > 0)
            {
                foreach (var n in allocatedNodes)
                {
                    if (n == null) continue;
                    bool hasLiveLinks = n.LinkedPassiveNode != null && n.LinkedPassiveNode.Count > 0;
                    bool hasJsonLinks = _treeEdges != null && _treeEdges.TryGetValue(n.PassiveSkillGraphId, out var edges) && edges != null && edges.Count > 0;
                    if (hasLiveLinks || hasJsonLinks)
                    {
                        hasConnectedAllocated = true;
                        break;
                    }
                }
            }
            if (!hasConnectedAllocated)
            {
                string className = string.Empty;
                try { className = LokiPoe.Me?.Class.ToString() ?? string.Empty; } catch { }
                ushort startId = ResolveClassStartNodeId(graph, className);
                if (startId != 0 && graph.TryGetValue(startId, out var startNode) && startNode != null)
                {
                    allocatedNodes.Add(startNode);
                    allocatedIds.Add(startId);
                }
            }

            if (allocatedNodes.Count == 0)
                return 0;

            bool allowCi = LokiPoe.Me != null &&
                           CanAllocateChaosInoculation(IsEternalLifeAllocated(), LokiPoe.Me.EnergyShieldMax, minEsForCi);

            foreach (var targetName in targetNotables)
            {
                if (string.IsNullOrWhiteSpace(targetName))
                    continue;
                if (IsExcludedPassiveNode(targetName, string.Empty))
                    continue;

                bool isCiTarget = string.Equals(targetName, "Chaos Inoculation", StringComparison.OrdinalIgnoreCase);
                if (isCiTarget && !allowCi)
                    continue;

                var matchingTargets = graph.Values
                    .Where(n => n != null &&
                                !LokiPoe.InGameState.SkillsUi.IsAscendPassive(n.PassiveSkillGraphId) &&
                                !IsExcludedPassiveGraphNode(n) &&
                                string.Equals(n.Name, targetName, StringComparison.OrdinalIgnoreCase))
                    .ToList();

                if (matchingTargets.Count == 0)
                    continue;

                // If any instance of this notable is already allocated, move to the next milestone
                if (matchingTargets.Any(t => allocatedIds.Contains(t.PassiveSkillGraphId)))
                    continue;

                var targetIdSet = new System.Collections.Generic.HashSet<ushort>(
                    matchingTargets.Select(t => t.PassiveSkillGraphId));

                // BFS from all currently allocated nodes to find shortest path to this notable
                var queue = new System.Collections.Generic.Queue<DreamPoeBot.Loki.RemoteMemoryObjects.ServerData.PassiveSkillGraphNode>();
                var parent = new System.Collections.Generic.Dictionary<ushort, ushort>();
                var visited = new System.Collections.Generic.HashSet<ushort>(allocatedIds);

                foreach (var startNode in allocatedNodes)
                {
                    foreach (var next in GetLinkedPassiveNodes(startNode.PassiveSkillGraphId, graph))
                    {
                        if (next == null) continue;
                        ushort nextId = next.PassiveSkillGraphId;
                        if (visited.Contains(nextId) || LokiPoe.InGameState.SkillsUi.IsAscendPassive(nextId))
                            continue;
                        if (IsExcludedPassiveGraphNode(next))
                            continue;
                        if (!allowCi && string.Equals(next.Name, "Chaos Inoculation", StringComparison.OrdinalIgnoreCase))
                            continue;

                        visited.Add(nextId);
                        parent[nextId] = startNode.PassiveSkillGraphId;
                        queue.Enqueue(next);
                    }
                }

                ushort foundTargetId = 0;
                while (queue.Count > 0)
                {
                    var cur = queue.Dequeue();
                    ushort curId = cur.PassiveSkillGraphId;
                    if (targetIdSet.Contains(curId))
                    {
                        foundTargetId = curId;
                        break;
                    }

                    foreach (var next in GetLinkedPassiveNodes(curId, graph))
                    {
                        if (next == null) continue;
                        ushort nextId = next.PassiveSkillGraphId;
                        if (visited.Contains(nextId) || LokiPoe.InGameState.SkillsUi.IsAscendPassive(nextId))
                            continue;
                        if (IsExcludedPassiveGraphNode(next))
                            continue;
                        if (!allowCi && string.Equals(next.Name, "Chaos Inoculation", StringComparison.OrdinalIgnoreCase))
                            continue;

                        visited.Add(nextId);
                        parent[nextId] = curId;
                        queue.Enqueue(next);
                    }
                }

                if (foundTargetId == 0)
                    continue;

                // Walk backwards from foundTargetId to the first unallocated step adjacent to allocatedIds
                ushort step = foundTargetId;
                while (parent.TryGetValue(step, out ushort prev) && !allocatedIds.Contains(prev))
                {
                    step = prev;
                }

                if ((skippedAlreadySelected == null || !skippedAlreadySelected.Contains(step)) &&
                    LokiPoe.InGameState.SkillsUi.CanBeAllocate(step) &&
                    (!graph.TryGetValue(step, out var stepNode) || !IsExcludedPassiveGraphNode(stepNode)))
                {
                    matchedTargetName = targetName;
                    return step;
                }
            }

            return 0;
        }

        private static readonly Stopwatch _passiveApiBreakerSw = new Stopwatch();

        internal static bool IsPassiveApiCircuitOpen()
        {
            return _passiveApiBreakerSw.IsRunning && _passiveApiBreakerSw.ElapsedMilliseconds < 1800000;
        }

        private static bool SafeIsNodeAllocated(ushort id, System.Collections.Generic.HashSet<ushort> serverIds)
        {
            if (serverIds != null && serverIds.Count > 0)
                return serverIds.Contains(id);
            try
            {
                return LokiPoe.InGameState.SkillsUi.IsAllocated(id);
            }
            catch
            {
                return false;
            }
        }

        internal static void TripPassiveApiCircuitBreaker(string reason)
        {
            bool firstTrip = !_passiveApiBreakerSw.IsRunning || _passiveApiBreakerSw.ElapsedMilliseconds >= 1800000;
            _passiveApiBreakerSw.Restart();
            if (firstTrip)
                Log.WarnFormat("[AutoAllocatePassivesTask] Tripping 30m circuit-breaker on ServerData passive API ({0}).", reason);
        }

        internal static IReadOnlyList<ushort> SafeGetPassiveSkillIds()
        {
            if (IsPassiveApiCircuitOpen())
                return Array.Empty<ushort>();
            var sw = Stopwatch.StartNew();
            try
            {
                var ids = LokiPoe.InstanceInfo.PassiveSkillIds;
                if (sw.ElapsedMilliseconds > 600)
                    TripPassiveApiCircuitBreaker($"PassiveSkillIds took {sw.ElapsedMilliseconds}ms");
                return ids ?? (IReadOnlyList<ushort>)Array.Empty<ushort>();
            }
            catch (Exception ex)
            {
                TripPassiveApiCircuitBreaker($"PassiveSkillIds {ex.GetType().Name.Replace("Exception", "Err")}");
                return Array.Empty<ushort>();
            }
        }

        private static bool TryGetUiSkillPoints(out int skillPoints, out int set1Points, out int set2Points)
        {
            skillPoints = 0;
            set1Points = 0;
            set2Points = 0;
            try
            {
                var tp = DreamPoeBot.Loki.Controllers.GameController.Instance?.Game?.IngameState?.IngameUi?.TreePanel;
                if (tp == null || tp.Children == null || tp.Children.Count <= 5)
                    return false;

                var panel = tp.Children[5];
                if (panel?.Children == null || panel.Children.Count < 3)
                    return false;

                var mainRow = panel.Children[0];
                if (mainRow?.Children != null && mainRow.Children.Count >= 3 &&
                    (mainRow.Children[1]?.Text ?? string.Empty).IndexOf("Skill Points", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    int.TryParse((mainRow.Children[2]?.Text ?? string.Empty).Trim(), out skillPoints);
                }
                else
                {
                    return false;
                }

                var set1Row = panel.Children[1];
                if (set1Row?.Children != null && set1Row.Children.Count >= 3 &&
                    (set1Row.Children[1]?.Text ?? string.Empty).IndexOf("Weapon Set", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    set1Row.Children[2]?.Children != null && set1Row.Children[2].Children.Count >= 1)
                {
                    int.TryParse((set1Row.Children[2].Children[0]?.Text ?? string.Empty).Trim(), out set1Points);
                }

                var set2Row = panel.Children[2];
                if (set2Row?.Children != null && set2Row.Children.Count >= 3 &&
                    (set2Row.Children[1]?.Text ?? string.Empty).IndexOf("Weapon Set", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    set2Row.Children[2]?.Children != null && set2Row.Children[2].Children.Count >= 1)
                {
                    int.TryParse((set2Row.Children[2].Children[0]?.Text ?? string.Empty).Trim(), out set2Points);
                }

                return skillPoints >= 0 && skillPoints <= 200;
            }
            catch
            {
                return false;
            }
        }

        private static async Task<bool> TrySelectWeaponSetModeAsync(int targetMode, int currentMode)
        {
            if (currentMode == targetMode)
                return true;

            int rowToClick = targetMode == 0 ? currentMode : targetMode;
            if (rowToClick != 1 && rowToClick != 2)
                return false;

            try
            {
                var tp = DreamPoeBot.Loki.Controllers.GameController.Instance?.Game?.IngameState?.IngameUi?.TreePanel;
                if (tp == null || tp.Children == null || tp.Children.Count <= 5)
                    return false;

                var panel = tp.Children[5];
                if (panel?.Children == null || panel.Children.Count <= rowToClick)
                    return false;

                var row = panel.Children[rowToClick];
                var toggle = (row?.Children != null && row.Children.Count >= 4) ? row.Children[3] : row;
                if (toggle == null || !toggle.IsVisible)
                    return false;

                var pt = toggle.CenterClickLocation();
                if (pt.X <= 0 || pt.Y <= 0)
                    return false;

                MouseManager.SetMousePosition(pt, false);
                MouseManager.ClickLMB(pt.X, pt.Y);
                Log.InfoFormat("[AutoAllocatePassivesTask] Clicked Weapon Set {0} toggle at ({1}, {2}) -> mode={3}.",
                    rowToClick, pt.X, pt.Y, targetMode);
                await Coroutine.Sleep(240);
                return true;
            }
            catch (Exception ex)
            {
                Log.WarnFormat("[AutoAllocatePassivesTask] TrySelectWeaponSetModeAsync({0}) failed: {1}", targetMode, ex.Message);
                return false;
            }
        }

        private static int SafeGetPassiveSkillPointsAvailable()
        {
            if (!IsPassiveApiCircuitOpen())
            {
                var sw = Stopwatch.StartNew();
                try
                {
                    int pts = LokiPoe.InstanceInfo.PassiveSkillPointsAvailable;
                    if (sw.ElapsedMilliseconds <= 600 && pts >= 0 && pts <= 200)
                        return pts;

                    TripPassiveApiCircuitBreaker($"PassiveSkillPointsAvailable={pts} in {sw.ElapsedMilliseconds}ms");
                }
                catch (Exception ex)
                {
                    TripPassiveApiCircuitBreaker($"PassiveSkillPointsAvailable {ex.GetType().Name.Replace("Exception", "Err")}");
                }
            }

            return TryGetUiSkillPoints(out int uiPts, out _, out _) ? uiPts : 0;
        }

        private static System.Collections.Generic.HashSet<ushort> ComputeOffPathAllocatedNodes(
            System.Collections.Generic.IReadOnlyList<string> targetNotables,
            int minEsForCi,
            System.Collections.Generic.IReadOnlyList<string> set1Notables = null,
            System.Collections.Generic.IReadOnlyList<string> set2Notables = null)
        {
            var offPath = new System.Collections.Generic.HashSet<ushort>();
            var graph = LokiPoe.InstanceInfo.PassiveSkillGraph;
            if (graph == null || graph.Count == 0)
                return offPath;

            var allocatedIds = new System.Collections.Generic.HashSet<ushort>();
            try
            {
                var rawAlloc = SafeGetPassiveSkillIds();
                if (rawAlloc != null)
                {
                    foreach (var rawId in rawAlloc)
                        allocatedIds.Add((ushort)rawId);
                }
            }
            catch (Exception)
            {
                if (LokiPoe.InGameState.SkillsUi.IsOpened)
                {
                    foreach (ushort id in graph.Keys)
                    {
                        if (SafeIsNodeAllocated(id, null))
                            allocatedIds.Add(id);
                    }
                }
            }

            if (allocatedIds.Count == 0)
                return offPath;

            // Resolve class-specific start node from active BuildProfile (falling back to Witch 54447)
            var desiredIds = new System.Collections.Generic.HashSet<ushort>();
            string activeClass = Poe2BuildProfileEngine.GetActiveBuildProfile()?.Class ?? "Witch";
            ushort resolvedStartId = ResolveClassStartNodeId(graph, activeClass);
            if (resolvedStartId != 0)
                desiredIds.Add(resolvedStartId);

            if (desiredIds.Count == 0)
                return offPath;

            bool allowCi = LokiPoe.Me != null &&
                           CanAllocateChaosInoculation(IsEternalLifeAllocated(), LokiPoe.Me.EnergyShieldMax, minEsForCi);
            int totalPointBudget = allocatedIds.Count + Math.Max(0, SafeGetPassiveSkillPointsAvailable());

            // Build the minimal on-path spine from root through targetNotables (+ optional Weapon Set 1/2 notables) up to our total point budget
            var combinedTargets = new System.Collections.Generic.List<string>(targetNotables.Count + (set1Notables?.Count ?? 0) + (set2Notables?.Count ?? 0));
            combinedTargets.AddRange(targetNotables);
            if (set1Notables != null)
                combinedTargets.AddRange(set1Notables);
            if (set2Notables != null)
                combinedTargets.AddRange(set2Notables);

            foreach (var targetName in combinedTargets)
            {
                if (string.IsNullOrWhiteSpace(targetName))
                    continue;
                if (IsExcludedPassiveNode(targetName, string.Empty))
                    continue;
                if (!allowCi && string.Equals(targetName, "Chaos Inoculation", StringComparison.OrdinalIgnoreCase))
                    continue;

                var matchingTargets = graph.Values
                    .Where(n => n != null &&
                                (n.Id == null || !n.Id.Contains("ascendancy", StringComparison.OrdinalIgnoreCase)) &&
                                !IsExcludedPassiveGraphNode(n) &&
                                string.Equals(n.Name, targetName, StringComparison.OrdinalIgnoreCase))
                    .ToList();

                if (matchingTargets.Count == 0)
                    continue;

                if (matchingTargets.Any(t => desiredIds.Contains(t.PassiveSkillGraphId)))
                    continue;

                var targetIdSet = new System.Collections.Generic.HashSet<ushort>(
                    matchingTargets.Select(t => t.PassiveSkillGraphId));

                var queue = new System.Collections.Generic.Queue<DreamPoeBot.Loki.RemoteMemoryObjects.ServerData.PassiveSkillGraphNode>();
                var parent = new System.Collections.Generic.Dictionary<ushort, ushort>();
                var visited = new System.Collections.Generic.HashSet<ushort>(desiredIds);

                foreach (ushort startId in desiredIds)
                {
                    foreach (var next in GetLinkedPassiveNodes(startId, graph))
                    {
                        if (next == null) continue;
                        ushort nextId = next.PassiveSkillGraphId;
                        if (visited.Contains(nextId)) continue;
                        if (next.Id != null && next.Id.Contains("ascendancy", StringComparison.OrdinalIgnoreCase)) continue;
                        if (IsExcludedPassiveGraphNode(next)) continue;
                        if (!allowCi && string.Equals(next.Name, "Chaos Inoculation", StringComparison.OrdinalIgnoreCase)) continue;

                        visited.Add(nextId);
                        parent[nextId] = startId;
                        queue.Enqueue(next);
                    }
                }

                ushort foundTargetId = 0;
                while (queue.Count > 0)
                {
                    var cur = queue.Dequeue();
                    ushort curId = cur.PassiveSkillGraphId;
                    if (targetIdSet.Contains(curId))
                    {
                        foundTargetId = curId;
                        break;
                    }

                    foreach (var next in GetLinkedPassiveNodes(curId, graph))
                    {
                        if (next == null) continue;
                        ushort nextId = next.PassiveSkillGraphId;
                        if (visited.Contains(nextId)) continue;
                        if (next.Id != null && next.Id.Contains("ascendancy", StringComparison.OrdinalIgnoreCase)) continue;
                        if (IsExcludedPassiveGraphNode(next)) continue;
                        if (!allowCi && string.Equals(next.Name, "Chaos Inoculation", StringComparison.OrdinalIgnoreCase)) continue;

                        visited.Add(nextId);
                        parent[nextId] = curId;
                        queue.Enqueue(next);
                    }
                }

                if (foundTargetId == 0)
                    continue;

                // Trace path and add to desiredIds
                var pathNodes = new System.Collections.Generic.List<ushort>();
                ushort step = foundTargetId;
                while (!desiredIds.Contains(step))
                {
                    pathNodes.Add(step);
                    if (!parent.TryGetValue(step, out ushort prev))
                        break;
                    step = prev;
                }

                foreach (ushort pId in pathNodes)
                    desiredIds.Add(pId);

                if (desiredIds.Count >= totalPointBudget + 4)
                    break;
            }

            foreach (ushort allocId in allocatedIds)
            {
                if (!desiredIds.Contains(allocId))
                    offPath.Add(allocId);
            }

            return offPath;
        }

        private static uint _cachedOffPathAreaHash;
        private static int _cachedOffPathAllocCount = -1;
        private static int _cachedOffPathTargetSig;
        private static readonly Stopwatch _cachedOffPathSw = new Stopwatch();
        private static HashSet<ushort> _cachedOffPathResult;

        private static System.Collections.Generic.HashSet<ushort> GetCachedOffPathAllocatedNodes(
            System.Collections.Generic.IReadOnlyList<string> targetNotables,
            int minEsForCi,
            System.Collections.Generic.IReadOnlyList<string> set1Notables = null,
            System.Collections.Generic.IReadOnlyList<string> set2Notables = null)
        {
            uint areaHash = LokiPoe.LocalData.AreaHash;
            int allocCount = SafeGetPassiveSkillIds()?.Count ?? -1;
            int targetSig = (targetNotables?.Count ?? 0) * 10000 + (set1Notables?.Count ?? 0) * 100 + (set2Notables?.Count ?? 0) + minEsForCi;
            if (_cachedOffPathResult != null &&
                _cachedOffPathAreaHash == areaHash &&
                _cachedOffPathAllocCount == allocCount &&
                _cachedOffPathTargetSig == targetSig &&
                _cachedOffPathSw.IsRunning &&
                _cachedOffPathSw.ElapsedMilliseconds < 15000)
            {
                return _cachedOffPathResult;
            }

            var computed = ComputeOffPathAllocatedNodes(targetNotables, minEsForCi, set1Notables, set2Notables);
            _cachedOffPathAreaHash = areaHash;
            _cachedOffPathAllocCount = allocCount;
            _cachedOffPathTargetSig = targetSig;
            _cachedOffPathResult = computed;
            _cachedOffPathSw.Restart();
            return computed;
        }

        private static string _lastClassMismatchLoggedFor = string.Empty;

        /// <summary>
        /// Hard safety guard: prevents a BuildProfile for one PoE2 class (e.g. Witch)
        /// from ever allocating or refunding passive nodes on a mismatched class (e.g. Duelist).
        /// Also blocks the DefaultWitchTargetNotables fallback when no profile is loaded on non-Witch classes.
        /// </summary>
        public static bool IsBuildProfileClassCompatible(string characterClassName, string profileClassName)
        {
            string charCls = (characterClassName ?? string.Empty).Trim();
            string profCls = (profileClassName ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(charCls))
                return true;
            if (string.IsNullOrEmpty(profCls))
                return string.Equals(charCls, "Witch", StringComparison.OrdinalIgnoreCase);
            return string.Equals(charCls, profCls, StringComparison.OrdinalIgnoreCase);
        }

        private async Task<bool> TryRespecOffPathNodesInTown(
            System.Collections.Generic.IReadOnlyList<string> targetNotables,
            int minEsForCi,
            System.Collections.Generic.IReadOnlyList<string> set1Notables = null,
            System.Collections.Generic.IReadOnlyList<string> set2Notables = null)
        {
            var wa = LokiPoe.LocalData.WorldArea;
            if (wa == null || (!wa.IsTown && !wa.IsHideoutArea))
                return false;

            // Yield to TownVendorAndStashTask while town vendor chores are still pending (especially Doryani in Refuge)
            if (ForbiddenRitesSettings.Instance.AutoStashAndVendorInTown && TownVendorAndStashTask.NeedsVendorVisit &&
                !(LokiPoe.InGameState.SkillsUi.IsOpened && LokiPoe.InGameState.SkillsUi.IsRefundPassivesEnabled))
            {
                return false;
            }

            uint areaHash = LokiPoe.LocalData.AreaHash;
            if (_lastRespecAreaHash != areaHash)
            {
                _lastRespecAreaHash = areaHash;
                _respecAttemptsInArea = 0;
            }

            // If we are already inside Hooded One's Refund Passives UI, finish the refund pass
            if (LokiPoe.InGameState.SkillsUi.IsOpened && LokiPoe.InGameState.SkillsUi.IsRefundPassivesEnabled)
            {
                var offPathActive = ComputeOffPathAllocatedNodes(targetNotables, minEsForCi, set1Notables, set2Notables);
                int queued = 0;
                bool progress = true;
                while (progress && queued < 15)
                {
                    progress = false;
                    foreach (ushort id in offPathActive.ToList())
                    {
                        if (LokiPoe.InGameState.SkillsUi.IsAscendPassive(id))
                            continue;
                        if (SafeIsNodeAllocated(id, null) &&
                            LokiPoe.InGameState.SkillsUi.CanBeRemoved(id))
                        {
                            var refErr = LokiPoe.InGameState.SkillsUi.RefundPassive(id);
                            await Coroutine.Sleep(180);
                            if (refErr == LokiPoe.InGameState.RefundPassiveError.None)
                            {
                                queued++;
                                progress = true;
                                break;
                            }
                            else
                            {
                                Log.WarnFormat("[AutoAllocatePassivesTask] RefundPassive({0}) returned {1}; stopping batch.", id, refErr);
                                progress = false;
                                break;
                            }
                        }
                    }
                }

                if (queued > 0)
                {
                    var confErr = LokiPoe.InGameState.SkillsUi.ConfirmOperation();
                    Log.InfoFormat("[AutoAllocatePassivesTask] Refunded {0} off-path node(s) via The Hooded One (ConfirmOperation={1}).", queued, confErr);
                    await Coroutine.Sleep(400);
                }
                else
                {
                    int doneLevel = Math.Max(1, LokiPoe.Me.Level);
                    _lastRespecLevel = doneLevel;
                    _respecGlobalCooldownSw.Restart();
                    SavePersistedRespecLevel(LokiPoe.Me.Name, doneLevel);
                    Log.Info("[AutoAllocatePassivesTask] No nodes could be refunded; suppressing respec checks for 10m (or until level-up).");
                }

                // Close Refund mode so normal allocation can run cleanly
                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.SkillsUi.IsOpened, 300, 1, "AutoAllocatePassivesTask.RefundClose");
                _respecAttemptsInArea++;
                _loggedPathComplete = false;
                return true;
            }

            if (_respecAttemptsInArea >= 2)
                return false;

            int level = Math.Max(1, LokiPoe.Me.Level);
            string charName = LokiPoe.Me?.Name ?? string.Empty;
            int persistedLevel = GetPersistedRespecLevel(charName);
            if (SafeGetPassiveSkillPointsAvailable() <= 0 && persistedLevel >= level)
            {
                return false;
            }

            if (_respecGlobalCooldownSw.IsRunning &&
                _respecGlobalCooldownSw.Elapsed.TotalMinutes < 10.0 &&
                _lastRespecLevel == level)
            {
                return false;
            }

            var offPathIds = GetCachedOffPathAllocatedNodes(targetNotables, minEsForCi, set1Notables, set2Notables);
            if (offPathIds.Count < 3)
            {
                SavePersistedRespecLevel(charName, level);
                return false;
            }

            // Cost-effective Gold reserve check (approx. 35g * level per node, min 200g/node)
            uint estCostPerNode = (uint)Math.Max(200, level * 35);
            uint goldReserve = (uint)(level >= 65 ? 30000 : (level >= 35 ? 3000 : 500));
            if (LokiPoe.InstanceInfo.PlayerGolds < goldReserve + estCostPerNode)
                return false;

            // If NpcDialogUi is already open on The Hooded One, click Refund Passives
            if (LokiPoe.InGameState.NpcDialogUi.IsOpened)
            {
                var refundEntry = LokiPoe.InGameState.NpcDialogUi.DialogEntries?
                    .FirstOrDefault(e => e != null && !string.IsNullOrEmpty(e.Text) &&
                                         e.Text.Contains("Refund", StringComparison.OrdinalIgnoreCase));
                if (refundEntry != null)
                {
                    _respecCheckSw.Restart();
                    _respecAttemptsInArea++;
                    Log.InfoFormat("[AutoAllocatePassivesTask] Selecting '{0}' for cost-effective respec ({1} off-path nodes)...", refundEntry.Text, offPathIds.Count);
                    LokiPoe.InGameState.NpcDialogUi.Converse(refundEntry.Text);
                    for (int w = 0; w < 8; w++)
                    {
                        await Coroutine.Sleep(150);
                        if (LokiPoe.InGameState.SkillsUi.IsOpened && LokiPoe.InGameState.SkillsUi.IsRefundPassivesEnabled)
                            break;
                    }
                    return true;
                }
                return false;
            }

            // Throttle starting a new walk only if we recently failed/aborted
            if (_respecCheckSw.ElapsedMilliseconds < 2500)
                return false;

            bool inEndgameHubForRespec = LokiPoe.CurrentWorldArea?.IsHideoutArea == true ||
                string.Equals(LokiPoe.CurrentWorldArea?.Id, "G_Endgame_Town", StringComparison.OrdinalIgnoreCase);
            var hooded = LokiPoe.ObjectManager.GetObjectsByType<Npc>()
                .FirstOrDefault(n => n != null && n.IsValid && n.IsTargetable &&
                                     (n.Name.Contains("Hooded", StringComparison.OrdinalIgnoreCase) ||
                                      n.Name.Contains("Sin", StringComparison.OrdinalIgnoreCase) ||
                                      (inEndgameHubForRespec && n.Name.Contains("Doryani", StringComparison.OrdinalIgnoreCase))));
            if (hooded == null)
            {
                string curAreaId = LokiPoe.CurrentWorldArea?.Id ?? string.Empty;
                if (curAreaId.Equals("G2_town", StringComparison.OrdinalIgnoreCase))
                {
                    var hoodedHintPos = new Vector2i(277, 264);
                    if (LokiPoe.MyPosition.Distance(hoodedHintPos) > 20f)
                    {
                        Log.InfoFormat("[AutoAllocatePassivesTask] The Hooded One out of perception range; moving toward {0} (dist={1:F1})...",
                            hoodedHintPos, LokiPoe.MyPosition.Distance(hoodedHintPos));
                        PlayerMoverManager.Current?.MoveTowards(hoodedHintPos);
                        await Coroutine.Sleep(50);
                        return true;
                    }
                }
                _respecCheckSw.Restart();
                return false;
            }

            if (LokiPoe.MyPosition.Distance(hooded.Position) > 26f)
            {
                PlayerMoverManager.Current?.MoveTowards(hooded.Position);
                await Coroutine.Sleep(50);
                return true;
            }

            _respecCheckSw.Restart();
            Log.InfoFormat("[AutoAllocatePassivesTask] Interacting with '{0}' to refund {1} off-path passive node(s)...", hooded.Name, offPathIds.Count);
            await Coroutines.InteractWith(hooded, false);
            await Coroutine.Sleep(500);
            return true;
        }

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

            // Never run while Stash, Atlas, Shop, Disenchant, Reforging, Merchant, or Cursor Item UIs are active
            if (LokiPoe.InGameState.RewardUi.IsOpened ||
                LokiPoe.InGameState.StashUi.IsOpened ||
                LokiPoe.InGameState.AtlasUi.IsOpened ||
                LokiPoe.InGameState.NPCBuyWindowUi.IsOpened ||
                LokiPoe.InGameState.DisenchantUi.IsOpened ||
                LokiPoe.InGameState.MerchantUI.IsOpened ||
                LokiPoe.InGameState.CurrencyExchangeUi.IsOpened ||
                LokiPoe.InGameState.ReforgingBenchUi.IsOpened ||
                LokiPoe.InGameState.InstillingUi.IsOpened ||
                LokiPoe.InGameState.CursorItemOverlay.IsOpened ||
                LokiPoe.InGameState.CursorItemOverlay.Item != null)
            {
                return false;
            }

            if (LokiPoe.InGameState.NpcDialogUi.IsOpened &&
                (LokiPoe.InGameState.NpcDialogUi.DialogDepth != 1 ||
                 (!(LokiPoe.InGameState.NpcDialogUi.Title ?? string.Empty).Contains("Renly", StringComparison.OrdinalIgnoreCase) &&
                  !(LokiPoe.InGameState.NpcDialogUi.Title ?? string.Empty).Contains("Hooded", StringComparison.OrdinalIgnoreCase) &&
                  !(LokiPoe.InGameState.NpcDialogUi.Title ?? string.Empty).Contains("Doryani", StringComparison.OrdinalIgnoreCase))))
                return false;

            if (!ForbiddenRitesSettings.Instance.AutoAllocatePassives)
                return false;

            // Never open fullscreen SkillsUi / AtlasSkillsUi inside Endgame Maps / League Sub-Areas (defer passive allocation strictly to Town/Hideout)
            if (LokiPoe.CurrentWorldArea?.IsMap == true || AtlasProgressionService.IsEndgameLeagueSubArea(LokiPoe.CurrentWorldArea))
            {
                if (LokiPoe.InGameState.SkillsUi.IsOpened || LokiPoe.InGameState.AtlasSkillsUi.IsOpened)
                {
                    await UiEscapeGuard.SafeCloseUiAsync(
                        () => LokiPoe.InGameState.SkillsUi.IsOpened || LokiPoe.InGameState.AtlasSkillsUi.IsOpened,
                        250, 2, "AutoAllocatePassivesTask.DeferInMap");
                    return true;
                }
                return false;
            }

            // Auto-allocate Generic Atlas Passive points in G_Endgame_Town / Hideout via Ctrl+U (AtlasSkillsUi)
            if (!LokiPoe.InGameState.NpcDialogUi.IsOpened && await TryAllocateAtlasPassivesInHubAsync())
                return true;

            if (LokiPoe.InGameState.AtlasSkillsUi.IsOpened)
                return false;
            if (IsPassiveApiCircuitOpen() && !LokiPoe.InGameState.SkillsUi.IsOpened)
                return false;

            var profile = Poe2BuildProfileEngine.GetActiveProfile(ForbiddenRitesSettings.Instance);
            var activeStage = Poe2BuildProfileEngine.GetActiveStage(ForbiddenRitesSettings.Instance);
            string meClass = LokiPoe.Me.Class.ToString();
            if (!IsBuildProfileClassCompatible(meClass, profile?.Class))
            {
                if (_lastClassMismatchLoggedFor != meClass + "|" + (profile?.ProfileName ?? ""))
                {
                    _lastClassMismatchLoggedFor = meClass + "|" + (profile?.ProfileName ?? "");
                    Log.WarnFormat("[AutoAllocatePassivesTask] Skipping passive allocation/respec: character class '{0}' does not match active BuildProfile '{1}' (Class='{2}').",
                        meClass, profile?.ProfileName ?? "<none>", profile?.Class ?? "<none>");
                }
                return false;
            }
            if (!ShouldAllowPassiveAllocationAtLevel(LokiPoe.Me.Level, ForbiddenRitesSettings.Instance, profile, activeStage))
                return false;

            var targetNotables = (activeStage?.PassiveTargetNotables != null && activeStage.PassiveTargetNotables.Count > 0)
                ? (System.Collections.Generic.IReadOnlyList<string>)activeStage.PassiveTargetNotables
                : ((profile?.PassiveTargetNotables != null && profile.PassiveTargetNotables.Count > 0)
                    ? (System.Collections.Generic.IReadOnlyList<string>)profile.PassiveTargetNotables
                    : DefaultWitchTargetNotables);

            var set1Notables = (activeStage?.WeaponSet1Notables != null && activeStage.WeaponSet1Notables.Count > 0)
                ? (System.Collections.Generic.IReadOnlyList<string>)activeStage.WeaponSet1Notables
                : (profile?.WeaponSet1Notables ?? (System.Collections.Generic.IReadOnlyList<string>)Array.Empty<string>());

            var set2Notables = (activeStage?.WeaponSet2Notables != null && activeStage.WeaponSet2Notables.Count > 0)
                ? (System.Collections.Generic.IReadOnlyList<string>)activeStage.WeaponSet2Notables
                : (profile?.WeaponSet2Notables ?? (System.Collections.Generic.IReadOnlyList<string>)Array.Empty<string>());

            int minEsForCi = profile?.Stages?.Where(s => s.TargetMinEnergyShieldForCI > 0)
                .Select(s => s.TargetMinEnergyShieldForCI)
                .DefaultIfEmpty(7500)
                .Min() ?? 7500;

            // Cost-effective Hooded One respec in town (only refunds off-path leaf nodes, keeps on-path spine + Weapon Set 1/2 targets)
            if (await TryRespecOffPathNodesInTown(targetNotables, minEsForCi, set1Notables, set2Notables))
                return true;

            // Never interfere while user or another task has Refund Passives mode open
            if (LokiPoe.InGameState.SkillsUi.IsOpened && LokiPoe.InGameState.SkillsUi.IsRefundPassivesEnabled)
                return false;

            int availablePoints = SafeGetPassiveSkillPointsAvailable();
            if (availablePoints <= 0)
            {
                if (LokiPoe.InGameState.SkillsUi.IsOpened)
                {
                    Log.Info("[AutoAllocatePassivesTask] No unassigned points. Closing SkillsUi via Escape.");
                    await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.SkillsUi.IsOpened, 250, 1, "AutoAllocatePassivesTask.NoPointsClose");
                    return true;
                }
                return false;
            }

            // Do not allocate in the middle of combat or if hostiles are nearby
            bool monstersNearby = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                .Any(m => m != null && m.IsValid && m.IsAliveHostile && m.Distance <= 80f && !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m));
            if (monstersNearby)
                return false;

            if (LokiPoe.InGameState.NpcDialogUi.IsOpened ||
                LokiPoe.InGameState.RewardUi.IsOpened ||
                LokiPoe.InGameState.CheckPointUi.IsOpened)
            {
                return false;
            }

            // 1. Ensure SkillsUi is open before querying IsAllocated/CanBeAllocate
            if (!LokiPoe.InGameState.SkillsUi.IsOpened)
            {
                if (_loggedPathComplete)
                    return false;
                int curLvl = 0;
                try { curLvl = LokiPoe.Me.Level; } catch { }
                if (curLvl > 0 && _lastNoSpendLevel > 0 && curLvl != _lastNoSpendLevel)
                {
                    _consecutiveNoSpendCount = 0;
                    _lastNoSpendLevel = curLvl;
                    _skillsUiNoSpendCooldownSw.Reset();
                }
                long noSpendCooldownMs = _consecutiveNoSpendCount >= 3 ? 300000L
                    : _consecutiveNoSpendCount == 2 ? 60000L
                    : 30000L;
                if (_skillsUiNoSpendCooldownSw.IsRunning && _skillsUiNoSpendCooldownSw.ElapsedMilliseconds < noSpendCooldownMs)
                    return false;
                if (_runSw.ElapsedMilliseconds < 1200)
                    return false;
                _runSw.Restart();

                Log.InfoFormat("[AutoAllocatePassivesTask] {0} unassigned passive point(s) available. Opening SkillsUi (P)...", availablePoints);
                LokiPoe.ProcessHookManager.ClearAllKeyStates();
                LokiPoe.Input.SimulateKeyEvent(Keys.P, true, false, false);
                for (int w = 0; w < 10 && !LokiPoe.InGameState.SkillsUi.IsOpened; w++)
                    await Coroutine.Sleep(100);
                if (!LokiPoe.InGameState.SkillsUi.IsOpened)
                    return false;
            }

            // 2. Allocate all reachable nodes along active BuildProfile's ordered target notables (Main -> Weapon Set 1 / Set 2)
            int allocatedThisPass = 0;
            int activeWeaponSetMode = 0; // 0 = Main, 1 = Weapon Set 1, 2 = Weapon Set 2
            ushort lastTargetNode = 0;
            var skippedAlreadySelected = new System.Collections.Generic.HashSet<ushort>();
            int skillsLoopGuard = 0;
            try
            {
            while (SafeGetPassiveSkillPointsAvailable() > 0 && allocatedThisPass < 25 && skillsLoopGuard < 50)
            {
                skillsLoopGuard++;
                if (!LokiPoe.InGameState.SkillsUi.IsOpened || LokiPoe.InGameState.SkillsUi.IsRefundPassivesEnabled)
                    break;

                int desiredMode = 0;
                string targetNotableName = string.Empty;
                ushort targetNode = FindNextNodeTowardTargetNotables(targetNotables, minEsForCi, out targetNotableName, skippedAlreadySelected);
                if (targetNode == 0 && TryGetUiSkillPoints(out int uiSkillPts, out int set1Pts, out int set2Pts) && uiSkillPts > 0)
                {
                    bool trySet1First = set1Pts >= set2Pts;
                    if (trySet1First && set1Pts > 0 && set1Notables.Count > 0)
                    {
                        targetNode = FindNextNodeTowardTargetNotables(set1Notables, minEsForCi, out targetNotableName, skippedAlreadySelected);
                        if (targetNode != 0)
                            desiredMode = 1;
                    }
                    if (targetNode == 0 && set2Pts > 0 && set2Notables.Count > 0)
                    {
                        targetNode = FindNextNodeTowardTargetNotables(set2Notables, minEsForCi, out targetNotableName, skippedAlreadySelected);
                        if (targetNode != 0)
                            desiredMode = 2;
                    }
                    if (targetNode == 0 && !trySet1First && set1Pts > 0 && set1Notables.Count > 0)
                    {
                        targetNode = FindNextNodeTowardTargetNotables(set1Notables, minEsForCi, out targetNotableName, skippedAlreadySelected);
                        if (targetNode != 0)
                            desiredMode = 1;
                    }
                }
                lastTargetNode = targetNode;

                if (targetNode == 0)
                {
                    if (!_loggedPathComplete)
                    {
                        _loggedPathComplete = true;
                        Log.Info("[AutoAllocatePassivesTask] All reachable build-guide notables (Main + Weapon Sets) are allocated (or gated, e.g. CI). Stopping auto-allocation without random fallback.");
                    }
                    break;
                }

                if (desiredMode != activeWeaponSetMode)
                {
                    if (!await TrySelectWeaponSetModeAsync(desiredMode, activeWeaponSetMode))
                    {
                        Log.WarnFormat("[AutoAllocatePassivesTask] Failed switching to passive mode {0}; stopping pass.", desiredMode);
                        break;
                    }
                    activeWeaponSetMode = desiredMode;
                }

                var liveGraph = LokiPoe.InstanceInfo.PassiveSkillGraph;
                if (liveGraph != null && liveGraph.TryGetValue(targetNode, out var targetGraphNode) &&
                    IsExcludedPassiveGraphNode(targetGraphNode))
                {
                    Log.WarnFormat("[AutoAllocatePassivesTask] Blocked excluded passive node {0} ('{1}') before ChoosePassive.",
                        targetNode, targetGraphNode?.Name ?? string.Empty);
                    break;
                }

                _loggedPathComplete = false;
                var attrChoice = ChooseDynamicAttribute();
                Log.InfoFormat("[AutoAllocatePassivesTask] Allocating node {0} toward '{1}' (mode={2}, attr={3})...",
                    targetNode, targetNotableName, activeWeaponSetMode == 0 ? "Main" : $"Set{activeWeaponSetMode}", attrChoice);
                LokiPoe.InGameState.ChoosePassiveError err;
                try
                {
                    err = LokiPoe.InGameState.SkillsUi.ChoosePassive(targetNode, attrChoice);
                }
                catch (Exception ex)
                {
                    Log.WarnFormat("[AutoAllocatePassivesTask] ChoosePassive({0}) failed ({1}); closing SkillsUi and cooling down 60s.",
                        targetNode, ex.Message);
                    TripPassiveApiCircuitBreaker($"ChoosePassive({targetNode}) {ex.GetType().Name}");
                    break;
                }
                await Coroutine.Sleep(180);

                if (err == LokiPoe.InGameState.ChoosePassiveError.None)
                {
                    try
                    {
                        var confirmErr = LokiPoe.InGameState.SkillsUi.ConfirmOperation();
                        Log.InfoFormat("[AutoAllocatePassivesTask] ConfirmOperation result: {0} for node {1}.", confirmErr, targetNode);
                    }
                    catch (Exception ex)
                    {
                        Log.WarnFormat("[AutoAllocatePassivesTask] ConfirmOperation({0}) threw {1}: {2}. Cooling down 60s.",
                            targetNode, ex.GetType().Name, ex.Message);
                        TripPassiveApiCircuitBreaker($"ConfirmOperation({targetNode}) {ex.GetType().Name}");
                        break;
                    }
                    await Coroutine.Sleep(220);
                    allocatedThisPass++;
                }
                else if (err == LokiPoe.InGameState.ChoosePassiveError.AlreadySelected)
                {
                    Log.InfoFormat("[AutoAllocatePassivesTask] ChoosePassive({0}) returned AlreadySelected; adding to local skip set and continuing.", targetNode);
                    skippedAlreadySelected.Add(targetNode);
                    continue;
                }
                else
                {
                    Log.WarnFormat("[AutoAllocatePassivesTask] ChoosePassive returned: {0} for node {1}.", err, targetNode);
                    break;
                }
            }
            }
            catch (Exception ex)
            {
                Log.WarnFormat("[AutoAllocatePassivesTask] Passive allocation aborted ({0}); closing SkillsUi and cooling down 60s.", ex.Message);
                TripPassiveApiCircuitBreaker("SkillsUi passive offset error");
            }

            bool closedExternally = !LokiPoe.InGameState.SkillsUi.IsOpened;
            if (allocatedThisPass == 0 || closedExternally)
            {
                _consecutiveNoSpendCount++;
                try { _lastNoSpendLevel = LokiPoe.Me.Level; } catch { }
                _skillsUiNoSpendCooldownSw.Restart();
                long nextCdSec = _consecutiveNoSpendCount >= 3 ? 300 : _consecutiveNoSpendCount == 2 ? 60 : 30;
                Log.InfoFormat("[AutoAllocatePassivesTask] No passive points allocated (streak={0}); backing off SkillsUi for {1}s.",
                    _consecutiveNoSpendCount, nextCdSec);
            }
            else
            {
                _consecutiveNoSpendCount = 0;
            }

            if (activeWeaponSetMode != 0 && LokiPoe.InGameState.SkillsUi.IsOpened)
                await TrySelectWeaponSetModeAsync(0, activeWeaponSetMode);

            if (LokiPoe.InGameState.SkillsUi.IsOpened)
            {
                Log.Info("[AutoAllocatePassivesTask] Closing SkillsUi via Escape.");
                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.SkillsUi.IsOpened, 250, 1, "AutoAllocatePassivesTask.PostAllocClose");
            }

            _runSw.Restart();
            return true;
        }
    }

    // =========================================================================
    // TASK: EngraveUncutGemTask â€” Auto-Engrave Uncut Skill Gems & Socket into G
    // =========================================================================
}
