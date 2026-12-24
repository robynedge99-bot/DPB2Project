using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using DreamPoeBot.Common;
using DreamPoeBot.Loki;
using DreamPoeBot.Loki.Common;
using DreamPoeBot.Loki.Elements;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.GameData;
using log4net;

namespace ForbiddenRitesSuite.Bot
{
    public enum AtlasProgressionPhase
    {
        FortressRush,
        T11Gearing,
        T15Push,
        FullFarm
    }

    public enum DeliriumMapState
    {
        None,
        Active,
        BossRush,
        Completed,
        TimedOut
    }

    /// <summary>
    /// Tracks Hybrid Progression phase (FortressRush -> T11Gearing -> T15Push -> FullFarm),
    /// post-death temporary Waystone tier step-down (-1 tier for 2 completed maps),
    /// and scores UsableAtlasNodes by Atlas Passives/Corrupted Nexus > Precursor Tower > Boss > Irradiated/Corrupted > League Mechanics.
    /// </summary>
    public static class AtlasProgressionService
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();

        private static bool _deliriumReflectionInitialized;
        private static FieldInfo _gcInstanceField;
        private static PropertyInfo _gcGameProp;
        private static PropertyInfo _gameIngameStateProp;
        private static PropertyInfo _igsIngameUiProp;
        private static PropertyInfo _igUiDeliriumEndButtonProp;
        private static PropertyInfo _igUiQuestStatesProp;

        private static readonly Regex MonstersRemainRegex = new Regex(
            @"(\d+)\s+monsters?\s+remain",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private static readonly string[] ActionableMapContentKeywords =
        {
            "Rare Monster",
            "ContainsAbyss",
            "Abyss",
            "Abyssal Depths",
            "ContainsBreach",
            "Breach",
            "ContainsExpedition",
            "Expedition",
            "Verisium",
            "ContainsDelirium",
            "Delirium",
            "ContainsRitual",
            "Ritual",
            "Shrine",
            "Strongbox",
            "Essence",
            "RogueExile",
            "Rogue Exile",
            "AzmeriSpirit",
            "Azmeri Spirit"
        };

        public static AtlasProgressionPhase CurrentPhase { get; set; } = AtlasProgressionPhase.FortressRush;
        public static int LastOpenedWaystoneTier { get; set; } = 1;
        public static int TemporaryMaxTierCapValue => TemporaryMaxTierCap ?? 16;
        public static int? TemporaryMaxTierCap { get; private set; }
        public static int DeathTierStepDownMapsRemaining { get; private set; }
        public static bool IsActiveNodeTravelBossRush { get; private set; }
        public static int CompletedMapsSessionCount { get; private set; }
        public static string CurrentAtlasGoalSummary { get; private set; } = "None";

        // PoE2 1.0.0 Atlas Passive Tree & League Pinnacle constants
        public const int CoreAtlasMaxPoints = 75;
        public const int LeaguePinnacleAtlasPoints = 3;
        public const int ExpeditionLeagueAtlasPoints = 6;
        public static int LastKnownCoreAtlasPointsAllocated { get; private set; }
        public static int RemainingCoreAtlasPointsToCap => Math.Max(0, CoreAtlasMaxPoints - LastKnownCoreAtlasPointsAllocated);

        public static void UpdateCoreAtlasPointsAllocated(int allocatedPoints)
        {
            LastKnownCoreAtlasPointsAllocated = Math.Clamp(allocatedPoints, 0, CoreAtlasMaxPoints);
        }

        private static readonly PropertyInfo AtlasNodeIsAccessRequirementMetProp =
            typeof(AtlasPanel2.AtlasNode).GetProperty("IsAccessRequirementMet", BindingFlags.Public | BindingFlags.Instance);
        private static readonly PropertyInfo AtlasNodeMinWaystoneExplicitModsRequiredProp =
            typeof(AtlasPanel2.AtlasNode).GetProperty("MinWaystoneExplicitModsRequired", BindingFlags.Public | BindingFlags.Instance);

        public static bool? TryGetIsAccessRequirementMet(AtlasPanel2.AtlasNode node)
        {
            if (node == null || AtlasNodeIsAccessRequirementMetProp == null)
                return null;
            try
            {
                object val = AtlasNodeIsAccessRequirementMetProp.GetValue(node);
                return val is bool b ? b : (bool?)null;
            }
            catch
            {
                return null;
            }
        }

        public static int GetMinWaystoneExplicitModsRequired(AtlasPanel2.AtlasNode node)
        {
            if (node == null)
                return 0;

            int required = 0;
            if (AtlasNodeMinWaystoneExplicitModsRequiredProp != null)
            {
                try
                {
                    object val = AtlasNodeMinWaystoneExplicitModsRequiredProp.GetValue(node);
                    if (val != null)
                        required = Convert.ToInt32(val);
                }
                catch { }
            }

            try
            {
                if (node.IsCorruptedNexus && required < 4)
                    required = 4;
            }
            catch { }

            return Math.Max(0, required);
        }

        public static bool IsFailableOnFirstDeathMap(string areaName)
        {
            if (string.IsNullOrWhiteSpace(areaName))
                return false;

            return areaName.Contains("Jade Isles", StringComparison.OrdinalIgnoreCase) ||
                   areaName.Contains("Sacred Reservoir", StringComparison.OrdinalIgnoreCase) ||
                   areaName.Contains("Derelict Mansion", StringComparison.OrdinalIgnoreCase) ||
                   areaName.Contains("Sealed Vault", StringComparison.OrdinalIgnoreCase) ||
                   areaName.Contains("Patriarch Halls", StringComparison.OrdinalIgnoreCase) ||
                   areaName.Contains("Matriarch Halls", StringComparison.OrdinalIgnoreCase) ||
                   areaName.Contains("Reliquary Vault", StringComparison.OrdinalIgnoreCase) ||
                   areaName.Contains("Arbiter of Ash", StringComparison.OrdinalIgnoreCase) ||
                   areaName.Contains("Arbiter of Divinity", StringComparison.OrdinalIgnoreCase);
        }

        public static int GetLeaguePinnacleAtlasPointsReward(string leagueName)
        {
            if (!string.IsNullOrWhiteSpace(leagueName) &&
                leagueName.Contains("Expedition", StringComparison.OrdinalIgnoreCase))
            {
                return ExpeditionLeagueAtlasPoints;
            }
            return LeaguePinnacleAtlasPoints;
        }

        private static readonly string[] TrackedEndgameQuestIds =
        {
            "EndgameQuestInvestigateTower",
            "EndgameClassQuestDoryani",
            "EndgameClassQuestJado",
            "EndgameClassQuestHilda",
            "EndgameLeagueExpedition",
            "IncursionQuest2",
            "RitualLeagueBoss",
            "EndgameLeagueBreach",
            "EndgameLeagueAbyss",
            "EndgameLeagueRitual",
            "EndgameLeagueDelirium"
        };

        public static List<string> GetActiveEndgameQuestsSummary()
        {
            var result = new List<string>();
            try
            {
                if (!LokiPoe.IsInGame)
                    return result;

                var qs = LokiPoe.InGameState.GetCurrentQuestStates();
                if (qs == null || qs.Count == 0)
                    return result;

                foreach (string qid in TrackedEndgameQuestIds)
                {
                    if (!qs.TryGetValue(qid, out var entry) || entry.Value == null)
                        continue;

                    string text = (entry.Value.QuestStateText ?? string.Empty).Trim();
                    if (string.IsNullOrWhiteSpace(text))
                        continue;

                    result.Add($"{qid}: {text}");
                }
            }
            catch { }
            return result;
        }

        public static bool HasActiveEndgameQuest(string questId)
        {
            if (string.IsNullOrWhiteSpace(questId))
                return false;
            try
            {
                if (!LokiPoe.IsInGame)
                    return false;
                var qs = LokiPoe.InGameState.GetCurrentQuestStates();
                return qs != null && qs.TryGetValue(questId, out var entry) && entry.Value != null &&
                       !string.IsNullOrWhiteSpace(entry.Value.QuestStateText);
            }
            catch
            {
                return false;
            }
        }

        public static void IncrementCompletedMapsCount()
        {
            CompletedMapsSessionCount++;
        }

        public static bool IsBossRushSprintActive()
        {
            return IsTimedDeliriumMirrorSprintActive() || IsActiveNodeTravelBossRush;
        }

        public static void SetActiveAtlasNodeContext(AtlasPanel2.AtlasNode node, bool hasUsableTablets)
        {
            if (node == null)
            {
                IsActiveNodeTravelBossRush = false;
                return;
            }

            bool isPriorityNode =
                node.IsTower ||
                node.IsUnique ||
                node.IsCorruptedNexus ||
                node.ExtraAtlasPassiveGranted > 0 ||
                hasUsableTablets ||
                IsPrecursorFortressProgressionNode(node) ||
                IsBreachCityNode(node) ||
                IsJadoAnomalyNode(node) ||
                IsGreatBeastHuntNode(node) ||
                (IsHildaCampsiteNode(node) && IsHildaCampsiteQuestReachStep()) ||
                IsPinnacleOrKeyedAtlasArea(node);

            IsActiveNodeTravelBossRush = !isPriorityNode;
        }

        public const int SplintersPerSimulacrum = 300;
        public static int LastKnownSimulacrumSplinters { get; private set; }
        public static int LastKnownSimulacrums { get; private set; }
        public static DateTime LastSimulacrumAuditUtc { get; private set; }
        public static bool HasSimulacrumAccessReady => LastKnownSimulacrums > 0 || LastKnownSimulacrumSplinters >= SplintersPerSimulacrum;

        public static void UpdateSimulacrumProgress(int splinters, int simulacrums, string source = "Stash")
        {
            splinters = Math.Max(0, splinters);
            simulacrums = Math.Max(0, simulacrums);

            bool firstScan = LastSimulacrumAuditUtc == default;
            bool changed = firstScan ||
                           splinters != LastKnownSimulacrumSplinters ||
                           simulacrums != LastKnownSimulacrums;

            LastKnownSimulacrumSplinters = splinters;
            LastKnownSimulacrums = simulacrums;
            LastSimulacrumAuditUtc = DateTime.UtcNow;

            if (changed)
            {
                Log.InfoFormat("[AtlasProgressionService] Simulacrum Progress ({0}): {1}/{2} Simulacrum Splinters, {3} complete Simulacrum(s) (Ready={4}).",
                    source ?? "Stash", splinters, SplintersPerSimulacrum, simulacrums, HasSimulacrumAccessReady);
            }
        }

        private static uint _lastPreloadAreaHash;
        private static readonly HashSet<string> _currentAreaPreloadTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public static IReadOnlyCollection<string> CurrentAreaPreloadTags => _currentAreaPreloadTags;

        private static readonly (string Tag, string[] Patterns)[] PreloadAlertRules =
        {
            ("Citadel/Pinnacle", new[] { "Arbiter", "PinnacleBoss", "Citadel", "Kulemak", "Xesht" }),
            ("RogueExile", new[] { "RogueExile", "Monsters/Exiles/" }),
            ("AzmeriSpirit", new[] { "TormentedSpirit", "Azmeri" }),
            ("AbyssalDepths", new[] { "AbyssalDepths", "Abyss_Depths", "LeagueAbyss" }),
            ("Breach", new[] { "LeagueBreach", "HiveFortress" }),
            ("Ritual", new[] { "LeagueRitual", "RitualRune" }),
            ("Expedition", new[] { "Expedition2", "RunesOfAldur", "RunicCatacombs" }),
            ("Delirium", new[] { "LeagueAffliction", "DeliriumMirror" }),
            ("Essence", new[] { "Monolith", "Essence" }),
            ("Strongbox", new[] { "Strongbox" })
        };

        /// <summary>
        /// Scans LokiPoe.InstanceInfo.AreaLoadedFilesDictionary once per AreaHash to surface
        /// preloaded bosses, Rogue Exiles, and league mechanics immediately on zone entry (PreloadAlert pattern).
        /// </summary>
        public static IReadOnlyCollection<string> ScanCurrentAreaPreloads(uint areaHash)
        {
            if (areaHash == 0 || areaHash == _lastPreloadAreaHash)
                return _currentAreaPreloadTags;

            _lastPreloadAreaHash = areaHash;
            _currentAreaPreloadTags.Clear();

            try
            {
                var loadedFiles = LokiPoe.InstanceInfo.AreaLoadedFilesDictionary;
                if (loadedFiles == null || loadedFiles.Count == 0)
                    return _currentAreaPreloadTags;

                foreach (string filePath in loadedFiles.Keys)
                {
                    if (string.IsNullOrEmpty(filePath))
                        continue;

                    for (int r = 0; r < PreloadAlertRules.Length; r++)
                    {
                        var (tag, patterns) = PreloadAlertRules[r];
                        if (_currentAreaPreloadTags.Contains(tag))
                            continue;

                        for (int p = 0; p < patterns.Length; p++)
                        {
                            if (filePath.Contains(patterns[p], StringComparison.OrdinalIgnoreCase))
                            {
                                _currentAreaPreloadTags.Add(tag);
                                break;
                            }
                        }
                    }
                }

                if (_currentAreaPreloadTags.Count > 0)
                {
                    Log.InfoFormat("[PreloadAlert] AreaHash=0x{0:X} preloaded encounters: {1}",
                        areaHash, string.Join(", ", _currentAreaPreloadTags.OrderBy(t => t)));
                }
            }
            catch (Exception ex)
            {
                Log.DebugFormat("[PreloadAlert] ScanCurrentAreaPreloads warning: {0}", ex.Message);
            }

            return _currentAreaPreloadTags;
        }

        /// <summary>
        /// Returns true when the given WorldArea is an Endgame League sub-area (e.g. Abyssal Depths, Expedition Logbook, Citadel)
        /// where area.IsMap may be false, so tasks never treat it as a stray campaign zone.
        /// </summary>
        public static bool IsEndgameLeagueSubArea(DatWorldAreaWrapper area)
        {
            if (area == null || area.IsTown || area.IsHideoutArea)
                return false;

            string id = area.Id ?? string.Empty;
            string name = area.Name ?? string.Empty;

            // Exclude campaign Act 2 "Abyss_Intro" ("Lightless Passage") unless inside an Endgame sub-area
            if (string.Equals(id, "Abyss_Intro", StringComparison.OrdinalIgnoreCase))
                return false;

            return name.Contains("Abyssal Depths", StringComparison.OrdinalIgnoreCase) ||
                   id.Contains("AbyssSubArea", StringComparison.OrdinalIgnoreCase) ||
                   id.Contains("AbyssDepths", StringComparison.OrdinalIgnoreCase) ||
                   (IsEndgameUnlocked() &&
                    (name.Contains("Abyss", StringComparison.OrdinalIgnoreCase) ||
                     name.Contains("Depths", StringComparison.OrdinalIgnoreCase) ||
                     name.Contains("Logbook", StringComparison.OrdinalIgnoreCase) ||
                     name.Contains("Citadel", StringComparison.OrdinalIgnoreCase) ||
                     id.Contains("Abyss", StringComparison.OrdinalIgnoreCase) ||
                     id.Contains("ExpeditionSubArea", StringComparison.OrdinalIgnoreCase) ||
                     id.Contains("Logbook", StringComparison.OrdinalIgnoreCase) ||
                     id.Contains("Citadel", StringComparison.OrdinalIgnoreCase)));
        }

        /// <summary>
        /// Returns true for non-map Endgame / Trial / Incursion zones where EndgameMapTask must NEVER
        /// force a Town Portal exit (IncursionHub / Vaal Ruins, Vaal Temple, Trial of Chaos, Trial of the Sekhemas).
        /// </summary>
        public static bool IsEndgameExemptSpecialArea(DatWorldAreaWrapper area)
        {
            if (area == null || area.IsTown || area.IsHideoutArea)
                return false;

            string id = area.Id ?? string.Empty;
            string name = area.Name ?? string.Empty;

            return string.Equals(id, "IncursionHub", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(id, "IncursionTemple", StringComparison.OrdinalIgnoreCase) ||
                   id.Contains("Incursion", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Vaal Ruins", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Vaal Temple", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Atziri", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(id, "G3_10_Airlock", StringComparison.OrdinalIgnoreCase) ||
                   id.StartsWith("G3_10", StringComparison.OrdinalIgnoreCase) ||
                   id.Contains("Ultimatum", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Trial of Chaos", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Temple of Chaos", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(id, "G2_13", StringComparison.OrdinalIgnoreCase) ||
                   id.StartsWith("G2_13", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Trial of the Sekhemas", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Well of Souls", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Monastery of the Keepers", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Withered Willow", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Withered Hollow", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Reliquary Vault", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Caer Tarth", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Ruins of Kingsmarch", StringComparison.OrdinalIgnoreCase) ||
                   id.StartsWith("Conquerors_", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(id, "MapUberBoss_Divinity", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Origin Tower", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Stronghold", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Parses exact monster count from LokiPoe.InstanceInfo.RawZoneDescription ("More than 50 monsters remain" -> 51,
        /// "X monsters remain" -> X) because LokiPoe.InstanceInfo.MonstersRemaining returns 0 in DPB2 0.4.5.106.
        /// </summary>
        public static bool TryParseMonstersRemaining(out int monstersRemaining)
        {
            monstersRemaining = -1;
            try
            {
                if (!LokiPoe.IsInGame)
                    return false;

                string raw = LokiPoe.InstanceInfo.RawZoneDescription;
                if (!string.IsNullOrWhiteSpace(raw))
                {
                    if (raw.Contains("More than 50 monsters remain", StringComparison.OrdinalIgnoreCase))
                    {
                        monstersRemaining = 51;
                        return true;
                    }

                    var m = MonstersRemainRegex.Match(raw);
                    if (m.Success && int.TryParse(m.Groups[1].Value, out int parsed) && parsed >= 0 && parsed < 2000)
                    {
                        monstersRemaining = parsed;
                        return true;
                    }
                }

                int native = LokiPoe.InstanceInfo.MonstersRemaining;
                if (native > 0 && native < 2000)
                {
                    monstersRemaining = native;
                    return true;
                }
            }
            catch { }

            return false;
        }

        private static void EnsureIngameUiReflection()
        {
            if (_deliriumReflectionInitialized)
                return;

            _deliriumReflectionInitialized = true;
            try
            {
                var mi = typeof(LokiPoe.InGameState.DeliriumUi).GetMethod("get_IsDeliriumActive", BindingFlags.Public | BindingFlags.Static);
                byte[] il = mi?.GetMethodBody()?.GetILAsByteArray();
                if (mi != null && il != null)
                {
                    for (int i = 0; i < il.Length - 4; i++)
                    {
                        if (il[i] == 0x7E)
                        {
                            var fld = mi.Module.ResolveField(BitConverter.ToInt32(il, i + 1));
                            if (fld != null && fld.Name == "Instance")
                            {
                                _gcInstanceField = fld;
                                break;
                            }
                        }
                    }
                }

                if (_gcInstanceField != null)
                {
                    const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
                    _gcGameProp = _gcInstanceField.FieldType.GetProperty("Game", flags);
                    _gameIngameStateProp = _gcGameProp?.PropertyType.GetProperty("IngameState", flags);
                    _igsIngameUiProp = _gameIngameStateProp?.PropertyType.GetProperty("IngameUi", flags);
                    _igUiDeliriumEndButtonProp = _igsIngameUiProp?.PropertyType.GetProperty("DeliriumEndButton", flags);
                    _igUiQuestStatesProp = _igsIngameUiProp?.PropertyType.GetProperty("UiQuestStates", flags);
                }
            }
            catch
            {
                _igUiDeliriumEndButtonProp = null;
                _igUiQuestStatesProp = null;
            }
        }

        private static object GetLiveIngameUiObject()
        {
            EnsureIngameUiReflection();
            if (_gcInstanceField == null || _igsIngameUiProp == null)
                return null;

            object gc = _gcInstanceField.GetValue(null);
            object game = gc != null ? _gcGameProp?.GetValue(gc) : null;
            object igs = game != null ? _gameIngameStateProp?.GetValue(game) : null;
            return igs != null ? _igsIngameUiProp?.GetValue(igs) : null;
        }

        private static string ExtractElementTooltipOrText(Element el)
        {
            if (el == null || !el.IsValid)
                return string.Empty;

            try
            {
                var tip = el.Tooltip;
                if (tip != null && tip.IsValid)
                {
                    if (!string.IsNullOrWhiteSpace(tip.Text))
                        return tip.Text.Trim();

                    int tc = (int)Math.Min(6, tip.ChildCount);
                    for (int i = 0; i < tc; i++)
                    {
                        var c = tip.Children[i];
                        if (c != null && !string.IsNullOrWhiteSpace(c.Text))
                            return c.Text.Trim();
                    }
                }

                if (!string.IsNullOrWhiteSpace(el.Text))
                    return el.Text.Trim();
            }
            catch { }

            return string.Empty;
        }

        /// <summary>
        /// Inspects PoE2's Endgame Map Objectives / Map Content checkmark HUD (IngameUi.UiQuestStates -> Children[0][1][1])
        /// and returns all visible, uncompleted actionable Map Content objectives (where !(icon.ChildCount > 1 && icon.Children[1].IsVisible)).
        /// Also outputs whether Slot 9 ("Complete the Abyssal Depths") is visible &amp; uncompleted.
        /// </summary>
        public static bool GetUncompletedMapContentObjectives(out List<string> uncompletedObjectives, out bool isAbyssalDepthsUncompleted)
        {
            uncompletedObjectives = new List<string>();
            isAbyssalDepthsUncompleted = false;

            try
            {
                if (!LokiPoe.IsInGame || LokiPoe.CurrentWorldArea?.IsMap != true)
                    return false;

                object igUi = GetLiveIngameUiObject();
                Element questStatesEl = null;
                if (igUi != null && _igUiQuestStatesProp != null)
                {
                    questStatesEl = _igUiQuestStatesProp.GetValue(igUi) as Element;
                }
                if (questStatesEl == null && igUi is Element igRoot && igRoot.IsValid && igRoot.ChildCount > 7)
                {
                    questStatesEl = igRoot.Children[7];
                }

                if (questStatesEl == null || !questStatesEl.IsValid || questStatesEl.ChildCount <= 0)
                    return false;

                var c0 = questStatesEl.Children[0];
                if (c0 == null || !c0.IsValid || c0.ChildCount <= 1)
                    return false;

                var c01 = c0.Children[1];
                if (c01 == null || !c01.IsValid || c01.ChildCount <= 1)
                    return false;

                var iconsContainer = c01.Children[1];
                if (iconsContainer == null || !iconsContainer.IsValid || iconsContainer.ChildCount <= 0)
                    return false;

                int count = (int)Math.Min(32, iconsContainer.ChildCount);
                for (int i = 0; i < count; i++)
                {
                    var icon = iconsContainer.Children[i];
                    if (icon == null || !icon.IsValid || !icon.IsVisible)
                        continue;

                    bool isCompleted = icon.ChildCount > 1 &&
                                       icon.Children[1] != null &&
                                       icon.Children[1].IsValid &&
                                       icon.Children[1].IsVisible;
                    if (isCompleted)
                        continue;

                    string tip = ExtractElementTooltipOrText(icon);
                    bool isSlot9Depths = i == 9 || tip.Contains("Abyssal Depths", StringComparison.OrdinalIgnoreCase);
                    bool isSlot14Azmeri = i == 14 || tip.Contains("Azmeri", StringComparison.OrdinalIgnoreCase);
                    bool isSlot17Verisium = i == 17 || tip.Contains("Verisium", StringComparison.OrdinalIgnoreCase);

                    if (isSlot9Depths)
                        isAbyssalDepthsUncompleted = true;

                    bool isActionable = isSlot9Depths || isSlot14Azmeri || isSlot17Verisium;
                    if (!isActionable && !string.IsNullOrEmpty(tip))
                    {
                        for (int k = 0; k < ActionableMapContentKeywords.Length; k++)
                        {
                            if (tip.Contains(ActionableMapContentKeywords[k], StringComparison.OrdinalIgnoreCase))
                            {
                                isActionable = true;
                                break;
                            }
                        }
                    }

                    if (isActionable)
                    {
                        string label = !string.IsNullOrEmpty(tip)
                            ? tip
                            : (i == 9 ? "Complete the Abyssal Depths"
                                : i == 14 ? "Complete all Azmeri Spirits"
                                : i == 17 ? "Collect the Verisium Remnants"
                                : $"MapContentSlot#{i}");
                        uncompletedObjectives.Add(label);
                    }
                }

                return uncompletedObjectives.Count > 0;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Returns true once Endgame (The Ziggurat Refuge / G_Endgame_Town) is unlocked for the character.
        /// </summary>
        public static bool IsEndgameUnlocked()
        {
            try
            {
                if (!LokiPoe.IsInGame)
                    return false;

                var area = LokiPoe.CurrentWorldArea;
                if (area != null &&
                    (area.IsMap ||
                     string.Equals(area.Id, "G_Endgame_Town", StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }

                return LokiPoe.InstanceInfo.AvailableWaypoints?.ContainsKey("G_Endgame_Town") == true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Guards against DPB2 0.4.5.106 false-positive DeliriumUi.IsDeliriumActive (where the outer 0x0 container
        /// IngameUi.DeliriumEndButton has IsVisible == true permanently even in towns and normal maps while its actual
        /// End Delirium button child [0] is IsVisible == false).
        /// </summary>
        public static bool IsRealDeliriumEncounterActive()
        {
            try
            {
                if (!LokiPoe.IsInGame || LokiPoe.Me == null)
                    return false;

                var area = LokiPoe.CurrentWorldArea;
                if (area == null || !area.IsMap || area.IsTown || area.IsHideoutArea)
                    return false;

                // NOTE: Do NOT trust EncounterDisplayUi.DeliriumEncounterUi.IsOpened alone — in zones with
                // ElderMadoxMapIntro (e.g. Port), DeliriumEncounterUi.IsOpened can be true while ActualRewardLevel == 0
                // and DeliriumUi.IsDeliriumActive == false, which would false-trigger DeliriumBossRush and skip POIs.

                try
                {
                    if (LokiPoe.InstanceInfo.Delirium.ActualRewardLevel > 0)
                        return true;
                }
                catch { }

                if (IsDeliriumEndButtonVisible())
                    return true;

                // EncounterDisplayUi.DeliriumEncounterUi.IsOpened is reliable in real Delirium maps (exclude ElderMadoxMapIntro zones without Delirium).
                uint curHash = 0;
                try { curHash = LokiPoe.LocalData.AreaHash; } catch { }
                if ((_timedDeliriumMirrorMapHashes.Contains(curHash) || _currentAreaPreloadTags.Contains("Delirium")) &&
                    !_permanentlyInstilledMapHashes.Contains(curHash))
                {
                    try
                    {
                        if (LokiPoe.InGameState.EncounterDisplayUi.DeliriumEncounterUi.IsOpened)
                            return true;
                    }
                    catch { }
                }

                // Fallback: player Delirium / Affliction aura active even if UI wrapper lags
                return LokiPoe.Me.Auras?.Any(a =>
                    a != null &&
                    (((a.InternalName ?? string.Empty).Contains("delirium", StringComparison.OrdinalIgnoreCase)) ||
                     ((a.InternalName ?? string.Empty).Contains("affliction", StringComparison.OrdinalIgnoreCase)) ||
                     ((a.Name ?? string.Empty).Contains("Delirium", StringComparison.OrdinalIgnoreCase)))) == true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Returns true when the actual '>>' End Delirium button (IngameUi.DeliriumEndButton.Children[0]) is visible.
        /// </summary>
        public static bool IsDeliriumEndButtonVisible()
        {
            try
            {
                if (!LokiPoe.IsInGame || LokiPoe.Me == null)
                    return false;
                var area = LokiPoe.CurrentWorldArea;
                if (area == null || !area.IsMap || area.IsTown || area.IsHideoutArea)
                    return false;

                object igUi = GetLiveIngameUiObject();
                if (igUi != null && _igUiDeliriumEndButtonProp != null &&
                    _igUiDeliriumEndButtonProp.GetValue(igUi) is Element container &&
                    container.IsValid && container.IsVisible)
                {
                    if (container.ChildCount > 0)
                    {
                        var endBtnChild = container.Children[0];
                        if (endBtnChild != null && endBtnChild.IsValid && endBtnChild.IsVisible)
                            return true;
                    }
                    else
                    {
                        Vector2i pt = container.CenterClickLocation();
                        if (pt.X > 0 && pt.Y > 0)
                            return true;
                    }
                }
            }
            catch { }
            return false;
        }

        /// <summary>
        /// Direct UI click fallback on the '>>' End Delirium button when FinishDelirium() hotkey is unbound ('Not Set').
        /// Supports both ChildCount > 0 (child [0]) and ChildCount == 0 (container CenterClickLocation) layouts.
        /// </summary>
        public static bool TryClickDeliriumEndButton()
        {
            try
            {
                if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                    return false;

                object igUi = GetLiveIngameUiObject();
                if (igUi != null && _igUiDeliriumEndButtonProp != null &&
                    _igUiDeliriumEndButtonProp.GetValue(igUi) is Element container &&
                    container.IsValid && container.IsVisible)
                {
                    Vector2i pt = Vector2i.Zero;
                    if (container.ChildCount > 0)
                    {
                        var endBtnChild = container.Children[0];
                        if (endBtnChild != null && endBtnChild.IsValid && endBtnChild.IsVisible)
                            pt = endBtnChild.CenterClickLocation();
                    }
                    else
                    {
                        pt = container.CenterClickLocation();
                    }

                    if (pt.X > 0 && pt.Y > 0)
                    {
                        DreamPoeBot.BotFramework.MouseManager.SetMousePosition(pt, false);
                        DreamPoeBot.BotFramework.MouseManager.ClickLMB(pt.X, pt.Y);
                        Log.InfoFormat("[AtlasProgressionService] Clicked '>>' DeliriumEndButton directly at {0} (hotkey fallback).", pt);
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        /// <summary>
        /// Attempts to end an active Delirium encounter via:
        /// 1. DeliriumUi.FinishDelirium()
        /// 2. Direct UI click on DeliriumEndButton
        /// 3. Keys.F8 fallback (default/bound End Delirium Encounter hotkey)
        /// Returns true when IsRealDeliriumEncounterActive() becomes false.
        /// </summary>
        public static async System.Threading.Tasks.Task<bool> TryEndDeliriumEncounterAsync()
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead)
                return false;

            if (!IsRealDeliriumEncounterActive())
                return true;

            try
            {
                LokiPoe.InGameState.DeliriumUi.FinishDelirium();
            }
            catch { }
            await DreamPoeBot.Loki.Coroutine.Coroutine.Sleep(350);
            if (!IsRealDeliriumEncounterActive())
                return true;

            if (IsDeliriumEndButtonVisible() && TryClickDeliriumEndButton())
            {
                await DreamPoeBot.Loki.Coroutine.Coroutine.Sleep(350);
                if (!IsRealDeliriumEncounterActive())
                    return true;
            }

            if (LokiPoe.ProcessHookManager.IsEnabled)
            {
                try
                {
                    LokiPoe.Input.SimulateKeyEvent(System.Windows.Forms.Keys.F8, true, false, false);
                    Log.Info("[AtlasProgressionService] Sent Keys.F8 fallback to End Delirium Encounter.");
                }
                catch { }
                await DreamPoeBot.Loki.Coroutine.Coroutine.Sleep(350);
            }

            return !IsRealDeliriumEncounterActive();
        }

        private static readonly HashSet<uint> _timedDeliriumMirrorMapHashes = new HashSet<uint>();
        private static readonly HashSet<uint> _permanentlyInstilledMapHashes = new HashSet<uint>();
        private static uint _timedDeliriumMirrorHash;
        private static Vector2i _timedDeliriumMirrorOrigin = Vector2i.Zero;
        private static readonly System.Diagnostics.Stopwatch _timedDeliriumMirrorActivatedSw = new System.Diagnostics.Stopwatch();

        /// <summary>
        /// Marks the current endgame map hash as permanently instilled via Liquid Emotions (no timed fog).
        /// </summary>
        public static void MarkPermanentlyInstilledMap(uint areaHash)
        {
            if (areaHash != 0)
                _permanentlyInstilledMapHashes.Add(areaHash);
        }

        /// <summary>
        /// Marks the current endgame map hash as having a timed Delirium Mirror (DeliriumInitiator)
        /// so permanent Distilled/Delirious maps are distinguished from timed Mirror fog runs.
        /// </summary>
        public static void MarkTimedDeliriumMirrorMap(uint areaHash)
        {
            if (areaHash != 0)
            {
                _timedDeliriumMirrorMapHashes.Add(areaHash);
                var card = GetOrCreateScorecard(areaHash);
                if (card.DeliriumState == DeliriumMapState.None)
                    card.DeliriumState = DeliriumMapState.Active;
            }
        }

        public static void MarkTimedDeliriumMirrorActivated(uint areaHash, Vector2i mirrorPos)
        {
            if (areaHash == 0)
                return;
            _timedDeliriumMirrorMapHashes.Add(areaHash);
            bool newlyActivated = _timedDeliriumMirrorHash != areaHash || !_timedDeliriumMirrorActivatedSw.IsRunning;
            _timedDeliriumMirrorHash = areaHash;
            if (mirrorPos != Vector2i.Zero)
                _timedDeliriumMirrorOrigin = mirrorPos;
            _timedDeliriumMirrorActivatedSw.Restart();
            SetDeliriumScorecardState(areaHash, DeliriumMapState.BossRush);
            if (newlyActivated)
                Log.InfoFormat("[AtlasProgressionService] Timed Delirium Mirror activated @ {0} — entering Delirium Fog Sprint mode!", mirrorPos);
        }

        private sealed class PoiScorecardEntry
        {
            public DeliriumMapState DeliriumState = DeliriumMapState.None;
            public readonly HashSet<int> DiscoveredIds = new HashSet<int>();
            public readonly HashSet<int> CompletedIds = new HashSet<int>();
            public readonly HashSet<int> DeferredIds = new HashSet<int>();
            public readonly HashSet<int> FailedIds = new HashSet<int>();
            public bool ScorecardLogged;
        }

        private static readonly Dictionary<uint, PoiScorecardEntry> _poiScorecardsByHash = new Dictionary<uint, PoiScorecardEntry>();

        private static uint ResolveAreaHash(uint areaHash)
        {
            if (areaHash != 0)
                return areaHash;
            try
            {
                return LokiPoe.IsInGame ? LokiPoe.LocalData.AreaHash : 0;
            }
            catch
            {
                return 0;
            }
        }

        private static PoiScorecardEntry GetOrCreateScorecard(uint areaHash)
        {
            if (!_poiScorecardsByHash.TryGetValue(areaHash, out var card))
            {
                card = new PoiScorecardEntry();
                _poiScorecardsByHash[areaHash] = card;
            }
            return card;
        }

        public static void ResetPoiScorecard(uint areaHash)
        {
            if (areaHash != 0)
                _poiScorecardsByHash.Remove(areaHash);
        }

        public static void RecordPoiDiscovered(uint areaHash, int poiId, string kind = null)
        {
            areaHash = ResolveAreaHash(areaHash);
            if (areaHash == 0 || poiId == 0)
                return;
            var card = GetOrCreateScorecard(areaHash);
            card.DiscoveredIds.Add(poiId);
            if (string.Equals(kind, "Delirium", StringComparison.OrdinalIgnoreCase) &&
                card.DeliriumState == DeliriumMapState.None)
            {
                card.DeliriumState = DeliriumMapState.Active;
            }
        }

        public static void RecordPoiCompleted(uint areaHash, int poiId)
        {
            areaHash = ResolveAreaHash(areaHash);
            if (areaHash == 0 || poiId == 0)
                return;
            var card = GetOrCreateScorecard(areaHash);
            card.DiscoveredIds.Add(poiId);
            card.CompletedIds.Add(poiId);
            card.DeferredIds.Remove(poiId);
            card.FailedIds.Remove(poiId);
        }

        public static void RecordPoiDeferred(uint areaHash, int poiId)
        {
            areaHash = ResolveAreaHash(areaHash);
            if (areaHash == 0 || poiId == 0)
                return;
            var card = GetOrCreateScorecard(areaHash);
            card.DiscoveredIds.Add(poiId);
            if (!card.CompletedIds.Contains(poiId) && !card.FailedIds.Contains(poiId))
                card.DeferredIds.Add(poiId);
        }

        public static void RecordPoiFailed(uint areaHash, int poiId)
        {
            areaHash = ResolveAreaHash(areaHash);
            if (areaHash == 0 || poiId == 0)
                return;
            var card = GetOrCreateScorecard(areaHash);
            card.DiscoveredIds.Add(poiId);
            if (!card.CompletedIds.Contains(poiId))
            {
                card.FailedIds.Add(poiId);
                card.DeferredIds.Remove(poiId);
            }
        }

        public static void SetDeliriumScorecardState(uint areaHash, DeliriumMapState state)
        {
            areaHash = ResolveAreaHash(areaHash);
            if (areaHash == 0)
                return;
            var card = GetOrCreateScorecard(areaHash);
            if (card.DeliriumState == DeliriumMapState.Completed && state != DeliriumMapState.Completed)
                return;
            card.DeliriumState = state;
        }

        public static void MarkDeliriumCompleted(uint areaHash)
        {
            areaHash = ResolveAreaHash(areaHash);
            if (areaHash == 0)
                return;
            GetOrCreateScorecard(areaHash).DeliriumState = DeliriumMapState.Completed;
        }

        public static void MarkDeliriumTimedOut(uint areaHash)
        {
            areaHash = ResolveAreaHash(areaHash);
            if (areaHash == 0)
                return;
            var card = GetOrCreateScorecard(areaHash);
            if (card.DeliriumState != DeliriumMapState.Completed)
                card.DeliriumState = DeliriumMapState.TimedOut;
        }

        public const long TimedDeliriumMirrorSprintTimeoutMs = 45000;

        public static void RefreshDeliriumScorecardState(uint areaHash)
        {
            areaHash = ResolveAreaHash(areaHash);
            if (areaHash == 0)
                return;
            var card = GetOrCreateScorecard(areaHash);
            if (card.DeliriumState == DeliriumMapState.Completed)
                return;

            if (MapSessionStateStore.TryGet(areaHash, out var persistedMap) && persistedMap.DeliriumFinished)
            {
                card.DeliriumState = DeliriumMapState.Completed;
                return;
            }

            if (IsTimedDeliriumMirrorSprintActive())
            {
                card.DeliriumState = DeliriumMapState.BossRush;
                return;
            }

            if (IsRealDeliriumEncounterActive())
            {
                card.DeliriumState = DeliriumMapState.Active;
                return;
            }

            if (card.DeliriumState == DeliriumMapState.TimedOut)
                return;

            if (card.DeliriumState == DeliriumMapState.BossRush &&
                _timedDeliriumMirrorHash == areaHash &&
                _timedDeliriumMirrorActivatedSw.IsRunning &&
                _timedDeliriumMirrorActivatedSw.ElapsedMilliseconds >= TimedDeliriumMirrorSprintTimeoutMs)
            {
                card.DeliriumState = DeliriumMapState.TimedOut;
            }
        }

        public static DeliriumMapState GetDeliriumState(uint areaHash = 0)
        {
            areaHash = ResolveAreaHash(areaHash);
            if (areaHash == 0 || !_poiScorecardsByHash.TryGetValue(areaHash, out var card))
                return DeliriumMapState.None;
            return card.DeliriumState;
        }

        public static (int Discovered, int Completed, int Deferred, int Failed) GetPoiCounts(uint areaHash = 0)
        {
            areaHash = ResolveAreaHash(areaHash);
            if (areaHash == 0 || !_poiScorecardsByHash.TryGetValue(areaHash, out var card))
                return (0, 0, 0, 0);
            return (card.DiscoveredIds.Count, card.CompletedIds.Count, card.DeferredIds.Count, card.FailedIds.Count);
        }

        public static string GetMapPoiSummary(uint areaHash = 0)
        {
            areaHash = ResolveAreaHash(areaHash);
            if (areaHash == 0 || !_poiScorecardsByHash.TryGetValue(areaHash, out var card))
                return "Delirium=None | Disc=0 Comp=0 Def=0 Fail=0";
            return $"Delirium={card.DeliriumState} | Disc={card.DiscoveredIds.Count} Comp={card.CompletedIds.Count} Def={card.DeferredIds.Count} Fail={card.FailedIds.Count}";
        }

        public static void LogPoiScorecard(uint areaHash, string areaName, string reason)
        {
            areaHash = ResolveAreaHash(areaHash);
            if (areaHash == 0)
                return;
            var card = GetOrCreateScorecard(areaHash);
            if (card.ScorecardLogged)
                return;
            card.ScorecardLogged = true;
            Log.InfoFormat("[PoiScorecard] Map='{0}' (Hash=0x{1:X}, Reason={2}) -> {3}",
                string.IsNullOrWhiteSpace(areaName) ? "Unknown" : areaName,
                areaHash,
                string.IsNullOrWhiteSpace(reason) ? "Exit" : reason,
                GetMapPoiSummary(areaHash));
        }

        public static Vector2i GetTimedDeliriumMirrorOrigin(uint areaHash)
        {
            return areaHash != 0 && _timedDeliriumMirrorHash == areaHash
                ? _timedDeliriumMirrorOrigin
                : Vector2i.Zero;
        }

        /// <summary>
        /// True only while a timed Delirium Mirror fog encounter is actively running in a map that
        /// contains a DeliriumInitiator, signaling tasks to defer side POIs and push toward the Boss.
        /// </summary>
        public static bool IsTimedDeliriumMirrorSprintActive()
        {
            if (!LokiPoe.IsInGame)
                return false;
            uint h = LokiPoe.LocalData.AreaHash;
            if (h == 0 || _permanentlyInstilledMapHashes.Contains(h))
                return false;
            if (MapSessionStateStore.TryGet(h, out var persistedMap) && persistedMap.DeliriumFinished)
                return false;
            if (!_timedDeliriumMirrorMapHashes.Contains(h) && !_currentAreaPreloadTags.Contains("Delirium"))
                return false;
            if (IsRealDeliriumEncounterActive())
                return true;
            // Do NOT trust DeliriumUi.IsDeliriumActive alone here — it false-positives true permanently in DPB2 0.4.5.106+,
            // which would keep DeliriumBossRush active for the entire map after the timed mirror ends and skip all deferred POIs.
            return _timedDeliriumMirrorHash == h &&
                   _timedDeliriumMirrorActivatedSw.IsRunning &&
                   _timedDeliriumMirrorActivatedSw.ElapsedMilliseconds < TimedDeliriumMirrorSprintTimeoutMs;
        }

        public static void ApplyDeathTierStepDown(string reason = null, int failedTier = 0)
        {
            int referenceTier = failedTier > 0 ? failedTier : Math.Max(1, LastOpenedWaystoneTier);
            if (TemporaryMaxTierCap.HasValue && DeathTierStepDownMapsRemaining > 0)
                referenceTier = Math.Min(referenceTier, TemporaryMaxTierCap.Value);

            int steppedDown = Math.Max(1, referenceTier - 1);
            bool backToBackDeath = DeathTierStepDownMapsRemaining > 0;
            TemporaryMaxTierCap = steppedDown;
            DeathTierStepDownMapsRemaining = BotLearnerService.GetDynamicStepDownMapCount(backToBackDeath);

            Log.WarnFormat("[AtlasProgressionService] Stepping down target Waystone max tier cap to T{0} for the next {1} completed map(s) (from T{2}, reason='{3}').",
                steppedDown, DeathTierStepDownMapsRemaining, referenceTier, reason ?? "MapDeath");
        }

        public static void OnMapCompleted()
        {
            CompletedMapsSessionCount++;
            if (DeathTierStepDownMapsRemaining <= 0)
                return;

            DeathTierStepDownMapsRemaining--;
            if (DeathTierStepDownMapsRemaining <= 0)
            {
                DeathTierStepDownMapsRemaining = 0;
                TemporaryMaxTierCap = null;
                Log.Info("[AtlasProgressionService] Completed 2 recovery maps after death — lifted temporary Waystone tier step-down cap.");
            }
            else
            {
                Log.InfoFormat("[AtlasProgressionService] Recovery map completed; {0} more completed map(s) remaining at T{1} cap.",
                    DeathTierStepDownMapsRemaining, TemporaryMaxTierCap ?? 1);
            }
        }

        public static void ResetDeathTierStepDown()
        {
            DeathTierStepDownMapsRemaining = 0;
            TemporaryMaxTierCap = null;
        }

        public static void UpdatePhase(int highestAvailableWaystoneTier, int playerLevel)
        {
            if (highestAvailableWaystoneTier >= 15 && playerLevel >= 82)
                CurrentPhase = AtlasProgressionPhase.FullFarm;
            else if (highestAvailableWaystoneTier >= 12 && playerLevel >= 78)
                CurrentPhase = AtlasProgressionPhase.T15Push;
            else if (highestAvailableWaystoneTier >= 11 && playerLevel >= 78)
                CurrentPhase = AtlasProgressionPhase.T11Gearing;
            else
                CurrentPhase = AtlasProgressionPhase.FortressRush;
        }

        public static (int minTier, int maxTier) GetTargetTierRange()
        {
            var (minTier, maxTier) = CurrentPhase switch
            {
                AtlasProgressionPhase.FortressRush => (1, 10),
                AtlasProgressionPhase.T11Gearing => (11, 11),
                AtlasProgressionPhase.T15Push => (12, 15),
                AtlasProgressionPhase.FullFarm => (15, 16),
                _ => (1, 16)
            };

            if (DeathTierStepDownMapsRemaining > 0 && TemporaryMaxTierCap.HasValue)
            {
                maxTier = Math.Max(1, Math.Min(maxTier, TemporaryMaxTierCap.Value));
                minTier = Math.Min(minTier, maxTier);
            }

            return (minTier, maxTier);
        }

        public static bool IsCityBiome(AtlasPanel2.BiomeEnum biome)
        {
            return biome == AtlasPanel2.BiomeEnum.EzomyteCity ||
                   biome == AtlasPanel2.BiomeEnum.FaridunCity ||
                   biome == AtlasPanel2.BiomeEnum.VaalCity ||
                   biome == AtlasPanel2.BiomeEnum.BreachCity ||
                   biome == AtlasPanel2.BiomeEnum.OriathCity;
        }

        public static bool IsCurrencyRichBiome(AtlasPanel2.BiomeEnum biome)
        {
            return biome == AtlasPanel2.BiomeEnum.Swamp ||
                   biome == AtlasPanel2.BiomeEnum.Water ||
                   biome == AtlasPanel2.BiomeEnum.Grass ||
                   biome == AtlasPanel2.BiomeEnum.EzomyteCity ||
                   biome == AtlasPanel2.BiomeEnum.VaalCity;
        }

        /// <summary>
        /// Deterministic Atlas Biome score bonus based on PoE2 biome drop biases,
        /// 4th-tablet City scaling, dual-biome inheritance, and current progression phase.
        /// </summary>
        public static double GetBiomeScoreBonus(AtlasPanel2.BiomeEnum biome, AtlasProgressionPhase phase)
        {
            bool lateFarm = phase == AtlasProgressionPhase.T15Push || phase == AtlasProgressionPhase.FullFarm;
            bool midGear = phase == AtlasProgressionPhase.T11Gearing;

            switch (biome)
            {
                case AtlasPanel2.BiomeEnum.EzomyteCity:
                case AtlasPanel2.BiomeEnum.VaalCity:
                    // 4th Tablet slot + Tablet Effect scaling + dual-biome inheritance (Grass/Swamp or Forest/Water)
                    return lateFarm ? 2400.0 : (midGear ? 1350.0 : 500.0);

                case AtlasPanel2.BiomeEnum.FaridunCity:
                case AtlasPanel2.BiomeEnum.BreachCity:
                case AtlasPanel2.BiomeEnum.OriathCity:
                    // 4th Tablet slot + Tablet Effect scaling + City Pack Size / Rare / Shrine bonuses
                    return lateFarm ? 2200.0 : (midGear ? 1200.0 : 450.0);

                case AtlasPanel2.BiomeEnum.Grass:
                case AtlasPanel2.BiomeEnum.Swamp:
                    // Basic->Greater->Perfect Currency upgrades (Grass), Exalt<->Chaos & Basic Currency (Swamp)
                    return lateFarm ? 1200.0 : (midGear ? 700.0 : 250.0);

                case AtlasPanel2.BiomeEnum.Water:
                    // Basic Currency + Chests Currency/Jewellery + Shrines
                    return lateFarm ? 1050.0 : (midGear ? 600.0 : 200.0);

                case AtlasPanel2.BiomeEnum.Forest:
                    // Jewels, Lineage Supports, Uncut Gems, Azmeri Spirits
                    return lateFarm ? 650.0 : (midGear ? 450.0 : 200.0);

                case AtlasPanel2.BiomeEnum.Mountain:
                    // Strongboxes (+Shrine buffs), Tablets quantity, Runes, Gold
                    return lateFarm ? 450.0 : 500.0;

                case AtlasPanel2.BiomeEnum.Desert:
                    // Baryas & Ultimatums, XP, Essences, doubled-Effectiveness single Rares
                    return lateFarm ? 300.0 : 350.0;

                case AtlasPanel2.BiomeEnum.Ocean:
                case AtlasPanel2.BiomeEnum.Island:
                    // Can inherit another biome via Atlas passives
                    return 250.0;

                default:
                    return 0.0;
            }
        }

        /// <summary>
        /// Pure deterministic node scorer so unit tests and live selection share identical priority weights:
        /// 1. ExtraAtlasPassiveGranted &gt; 0 / IsCorruptedNexus
        /// 2. Uncompleted Precursor Tower (IsTower)
        /// 3. Map Boss (Content "Boss" / AtlasOverNodeIcon?.IsVisible)
        /// 4. Irradiated / Corrupted (+1 monster level / extra modifiers)
        /// 5. League Mechanics (Breach, Ritual, Expedition, Delirium)
        /// 6. Atlas Biome (City 4-tablet scaling, Currency/Drop biases)
        /// 7. Proximity to anchorCoord (and nearest uncompleted Tower when prioritizeTowerPath is true)
        /// </summary>
        public static double ScoreFogFrontierBonus(int unrevealedConnectedCount, bool fogFrontierMode, double distanceToAnchor)
        {
            if (!fogFrontierMode)
                return 0.0;

            double frontierBonus = Math.Min(3, Math.Max(0, unrevealedConnectedCount)) * 2500.0;
            double outwardBonus = Math.Min(1200.0, Math.Max(0.0, distanceToAnchor) * 6.0);
            return frontierBonus + outwardBonus;
        }

        public static double ScoreAtlasNodeAttributes(
            int extraAtlasPassiveGranted,
            bool isCorruptedNexus,
            bool isTower,
            bool hasBoss,
            bool hasVisibleOverIcon,
            bool isIrradiated,
            bool isCorrupted,
            int leagueMechanicCount,
            bool isHideout,
            double distanceToAnchor,
            double? distanceToNearestTower = null,
            bool prioritizeTowerPath = false,
            bool isSelectedForCruxOfNothingness = false,
            bool canBeSelectedForCruxOfNothingness = false,
            string cruxBonus = null,
            bool hasDelirium = false,
            bool prioritizeDelirium = false,
            AtlasPanel2.BiomeEnum? biome = null,
            AtlasProgressionPhase? phase = null,
            bool fogFrontierMode = false,
            int unrevealedConnectedCount = 0)
        {
            double score = 0.0;

            if (extraAtlasPassiveGranted > 0 || isCorruptedNexus)
                score += 25000.0 + (extraAtlasPassiveGranted * 1000.0);

            if (isTower)
                score += 8000.0;

            if (isSelectedForCruxOfNothingness)
                score += 3200.0;
            else if (canBeSelectedForCruxOfNothingness)
                score += 1800.0;

            if (!string.IsNullOrWhiteSpace(cruxBonus))
            {
                if (cruxBonus.Contains("Divine", StringComparison.OrdinalIgnoreCase) ||
                    cruxBonus.Contains("Perfect", StringComparison.OrdinalIgnoreCase) ||
                    cruxBonus.Contains("Unique", StringComparison.OrdinalIgnoreCase))
                {
                    score += 1500.0;
                }
                else if (cruxBonus.Contains("Exalted", StringComparison.OrdinalIgnoreCase) ||
                         cruxBonus.Contains("Chaos", StringComparison.OrdinalIgnoreCase) ||
                         cruxBonus.Contains("Rarity", StringComparison.OrdinalIgnoreCase))
                {
                    score += 750.0;
                }
            }

            var (bossMult, irradiatedMult, corruptedMult, leagueMult) = BotLearnerService.GetAtlasFarmMultipliers();

            if (hasBoss)
                score += 5000.0 * bossMult;
            else if (hasVisibleOverIcon)
                score += 2400.0;

            if (isIrradiated)
                score += 1800.0 * irradiatedMult;
            if (isCorrupted)
                score += 1200.0 * corruptedMult;

            if (leagueMechanicCount > 0)
                score += Math.Min(4, leagueMechanicCount) * 850.0 * leagueMult;

            if (biome.HasValue)
                score += GetBiomeScoreBonus(biome.Value, phase ?? CurrentPhase);

            if (prioritizeDelirium)
            {
                if (hasBoss && hasDelirium)
                    score += 12000.0;
                else if (hasDelirium)
                    score += 7500.0;
                else if (hasBoss)
                    score += 1500.0;
            }

            if (isHideout)
                score -= 600.0;

            if (prioritizeTowerPath && distanceToNearestTower.HasValue && !isTower)
                score -= Math.Min(1500.0, distanceToNearestTower.Value * 18.0);

            if (fogFrontierMode)
                score += ScoreFogFrontierBonus(unrevealedConnectedCount, true, distanceToAnchor);
            else
                score -= Math.Min(1200.0, distanceToAnchor * 3.0);
            return score;
        }

        private static bool IsRiteExcludedTowerArea(string areaName)
        {
            if (string.IsNullOrWhiteSpace(areaName))
                return false;

            // GameHelper2 v2.9.0 Atlas2 tower classifications excluded from Rite/Crux routes
            return areaName.Contains("Mesa", StringComparison.OrdinalIgnoreCase) ||
                   areaName.Contains("Bluff", StringComparison.OrdinalIgnoreCase) ||
                   areaName.Contains("Alpine Ridge", StringComparison.OrdinalIgnoreCase) ||
                   areaName.Contains("Sinking Spire", StringComparison.OrdinalIgnoreCase);
        }

        private static void AnalyzeLiveAtlasNode(
            AtlasPanel2.AtlasNode n,
            out bool hasBoss,
            out bool hasDelirium,
            out bool hasVisibleOverIcon,
            out int leagueCount)
        {
            hasBoss = false;
            hasDelirium = false;
            hasVisibleOverIcon = false;
            leagueCount = 0;
            if (n == null)
                return;

            try
            {
                var contents = n.Content;
                if (contents != null)
                {
                    foreach (var c in contents)
                    {
                        if (c == null) continue;
                        string text = ((c.Name ?? string.Empty) + " " + (c.Id ?? string.Empty) + " " + (c.Description ?? string.Empty));
                        if (text.Contains("Boss", StringComparison.OrdinalIgnoreCase))
                            hasBoss = true;
                        if (text.Contains("Delirium", StringComparison.OrdinalIgnoreCase))
                            hasDelirium = true;
                        if (text.Contains("Breach", StringComparison.OrdinalIgnoreCase) ||
                            text.Contains("Ritual", StringComparison.OrdinalIgnoreCase) ||
                            text.Contains("Expedition", StringComparison.OrdinalIgnoreCase) ||
                            text.Contains("Delirium", StringComparison.OrdinalIgnoreCase))
                        {
                            leagueCount++;
                        }
                    }
                }
            }
            catch { }

            // DPB2 0.4.6.16: read AtlasNode.NodeStats (Stats/Influence are deprecated) and Content/DeliriumFogPercent.
            try
            {
                var nodeStats = n.NodeStats;
                if (nodeStats != null)
                {
                    foreach (var kvp in nodeStats)
                    {
                        if (kvp.Value <= 0)
                            continue;
                        string statId = kvp.Key.ToString();
                        if (statId.Contains("boss", StringComparison.OrdinalIgnoreCase))
                            hasBoss = true;
                        if (statId.Contains("delirium", StringComparison.OrdinalIgnoreCase))
                            hasDelirium = true;
                        if (statId.Contains("breach", StringComparison.OrdinalIgnoreCase) ||
                            statId.Contains("ritual", StringComparison.OrdinalIgnoreCase) ||
                            statId.Contains("expedition", StringComparison.OrdinalIgnoreCase) ||
                            statId.Contains("delirium", StringComparison.OrdinalIgnoreCase))
                        {
                            leagueCount++;
                        }
                    }
                }
            }
            catch { }

            try
            {
                if (n.DeliriumFogPercent is > 0)
                    hasDelirium = true;
            }
            catch { }

            try
            {
                var contents = n.Content;
                if (contents != null)
                {
                    foreach (var c in contents)
                    {
                        if (c == null || c.IsAncientModifier) continue;
                        string cid = c.Id ?? string.Empty;
                        if (cid.Contains("Boss", StringComparison.OrdinalIgnoreCase))
                            hasBoss = true;
                        if (cid.Contains("Delirium", StringComparison.OrdinalIgnoreCase))
                            hasDelirium = true;
                        if (cid.Contains("Breach", StringComparison.OrdinalIgnoreCase) ||
                            cid.Contains("Ritual", StringComparison.OrdinalIgnoreCase) ||
                            cid.Contains("Expedition", StringComparison.OrdinalIgnoreCase) ||
                            cid.Contains("Delirium", StringComparison.OrdinalIgnoreCase))
                        {
                            leagueCount++;
                        }
                    }
                }
            }
            catch { }

            try
            {
                var icon = n.AtlasOverNodeIcon;
                if (icon != null && icon.IsVisible)
                {
                    hasVisibleOverIcon = true;
                    var tips = icon.FullTooltip;
                    if (tips != null)
                    {
                        foreach (var tip in tips)
                        {
                            if (string.IsNullOrWhiteSpace(tip)) continue;
                            if (tip.Contains("Boss", StringComparison.OrdinalIgnoreCase))
                                hasBoss = true;
                            if (tip.Contains("Delirium", StringComparison.OrdinalIgnoreCase))
                                hasDelirium = true;
                            if (tip.Contains("Breach", StringComparison.OrdinalIgnoreCase) ||
                                tip.Contains("Ritual", StringComparison.OrdinalIgnoreCase) ||
                                tip.Contains("Expedition", StringComparison.OrdinalIgnoreCase) ||
                                tip.Contains("Delirium", StringComparison.OrdinalIgnoreCase))
                            {
                                leagueCount++;
                            }
                        }
                    }
                }
            }
            catch { }
        }

        private static bool HasNodeDeliriumSignal(AtlasPanel2.AtlasNode n)
        {
            AnalyzeLiveAtlasNode(n, out _, out bool hasDelirium, out _, out _);
            return hasDelirium;
        }

        public static bool IsPrecursorTowerOrFortressArea(string areaId, string areaName)
        {
            string aId = areaId ?? string.Empty;
            string aName = areaName ?? string.Empty;
            return aId.Equals("MapUniqueInitialTower", StringComparison.OrdinalIgnoreCase) ||
                   aName.Contains("Precursor Tower", StringComparison.OrdinalIgnoreCase) ||
                   aId.StartsWith("MapUniqueReactor", StringComparison.OrdinalIgnoreCase) ||
                   aId.Equals("MapUberBoss_Divinity", StringComparison.OrdinalIgnoreCase) ||
                   aName.Contains("Ancient Gateway", StringComparison.OrdinalIgnoreCase) ||
                   aName.Contains("Western Gateway", StringComparison.OrdinalIgnoreCase) ||
                   aName.Contains("Eastern Gateway", StringComparison.OrdinalIgnoreCase) ||
                   aName.Contains("Origin Tower", StringComparison.OrdinalIgnoreCase) ||
                   aName.Contains("Precursor Fortress", StringComparison.OrdinalIgnoreCase) ||
                   aName.Contains("Enigma", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsInitialPrecursorTowerNode(AtlasPanel2.AtlasNode n)
        {
            if (n == null) return false;
            string aName = n.Area?.Name ?? string.Empty;
            string aId = n.Area?.Id ?? string.Empty;
            return aId.Equals("MapUniqueInitialTower", StringComparison.OrdinalIgnoreCase) ||
                   aName.Contains("Precursor Tower", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsPrecursorFortressProgressionNode(AtlasPanel2.AtlasNode n)
        {
            if (n == null) return false;
            return IsPrecursorTowerOrFortressArea(n.Area?.Id, n.Area?.Name);
        }

        public static bool IsJadoAnomalyNode(AtlasPanel2.AtlasNode n)
        {
            if (n == null) return false;
            return IsJadoAnomalyNode(n.Area?.Name);
        }

        public static bool IsJadoAnomalyNode(string areaName)
        {
            if (string.IsNullOrWhiteSpace(areaName)) return false;
            return areaName.Contains("Sealed Vault", StringComparison.OrdinalIgnoreCase) ||
                   areaName.Contains("Jade Isles", StringComparison.OrdinalIgnoreCase) ||
                   areaName.Contains("Sacred Reservoir", StringComparison.OrdinalIgnoreCase) ||
                   areaName.Contains("Derelict Mansion", StringComparison.OrdinalIgnoreCase) ||
                   areaName.Contains("Patriarch Halls", StringComparison.OrdinalIgnoreCase) ||
                   areaName.Contains("Matriarch Halls", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsHildaCampsiteQuestReachStep()
        {
            try
            {
                var qs = LokiPoe.InGameState.GetCurrentQuestStates();
                if (qs != null && qs.TryGetValue("EndgameClassQuestHilda", out var entry) && entry.Value != null)
                {
                    string st = entry.Value.QuestStateText ?? string.Empty;
                    return st.Contains("Reach Hilda's Campsite", StringComparison.OrdinalIgnoreCase);
                }
            }
            catch { }
            return false;
        }

        private static bool IsHildaCampsiteNode(AtlasPanel2.AtlasNode n)
        {
            if (n == null) return false;
            string aName = n.Area?.Name ?? string.Empty;
            return aName.Contains("Hilda's Campsite", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsGreatBeastHuntNode(AtlasPanel2.AtlasNode n)
        {
            if (n == null || n.Content == null) return false;
            return n.Content.Any(c => c != null &&
                ((c.Id ?? string.Empty).Contains("Headhunter", StringComparison.OrdinalIgnoreCase) ||
                 (c.Name ?? string.Empty).Contains("Great Beast", StringComparison.OrdinalIgnoreCase)));
        }

        private static bool IsExpeditionCalderaNode(AtlasPanel2.AtlasNode n)
        {
            if (n == null) return false;
            string aName = n.Area?.Name ?? string.Empty;
            string aId = n.Area?.Id ?? string.Empty;
            return aName.Contains("Caldera", StringComparison.OrdinalIgnoreCase) ||
                   aId.Contains("Caldera", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsBreachCityNode(AtlasPanel2.AtlasNode n)
        {
            if (n == null) return false;
            string aName = n.Area?.Name ?? string.Empty;
            string aId = n.Area?.Id ?? string.Empty;
            return aName.Contains("Breach City", StringComparison.OrdinalIgnoreCase) ||
                   aName.Contains("Hive Colony", StringComparison.OrdinalIgnoreCase) ||
                   aName.Contains("Twisted Domain", StringComparison.OrdinalIgnoreCase) ||
                   aId.Contains("BreachCity", StringComparison.OrdinalIgnoreCase) ||
                   aId.Contains("HiveColony", StringComparison.OrdinalIgnoreCase) ||
                   aId.Contains("UberBoss_Breach", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsPinnacleOrKeyedAtlasArea(AtlasPanel2.AtlasNode n)
        {
            if (n == null) return false;
            string aName = n.Area?.Name ?? string.Empty;
            string aId = n.Area?.Id ?? string.Empty;
            // Never exclude quest-step Enigma Chambers (MapUberBoss_IronCitadel_Quest / MapUberBoss_StoneCitadel_Quest)
            // and never conflate "The Withered Willow" Delirium League Hub with Pinnacle boss arenas.
            if (aName.Contains("Enigma Chamber", StringComparison.OrdinalIgnoreCase) ||
                aName.Contains("Withered Willow", StringComparison.OrdinalIgnoreCase) ||
                aName.Contains("Withered Hollow", StringComparison.OrdinalIgnoreCase) ||
                aName.Contains("Caer Tarth", StringComparison.OrdinalIgnoreCase) ||
                aId.EndsWith("_Quest", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            return aName.Contains("Citadel", StringComparison.OrdinalIgnoreCase) ||
                   aId.StartsWith("MapUberBoss", StringComparison.OrdinalIgnoreCase);
        }

        public static Dictionary<Vector2i, int> ComputeAtlasHopDistancesToGoal(
            IReadOnlyList<AtlasPanel2.AtlasNode> fullAtlas,
            Vector2i goalCoord)
        {
            return ComputeAtlasHopDistancesToGoals(fullAtlas, new[] { goalCoord });
        }

        public static Dictionary<Vector2i, int> ComputeAtlasHopDistancesToGoals(
            IReadOnlyList<AtlasPanel2.AtlasNode> fullAtlas,
            IReadOnlyCollection<Vector2i> goalCoords)
        {
            var detailed = ComputeAtlasHopDistancesWithGoalOrigins(fullAtlas, goalCoords);
            var result = new Dictionary<Vector2i, int>(detailed.Count);
            foreach (var kv in detailed)
                result[kv.Key] = kv.Value.Hops;
            return result;
        }

        public static Dictionary<Vector2i, (int Hops, Vector2i OriginGoal)> ComputeAtlasHopDistancesWithGoalOrigins(
            IReadOnlyList<AtlasPanel2.AtlasNode> fullAtlas,
            IReadOnlyCollection<Vector2i> goalCoords)
        {
            var result = new Dictionary<Vector2i, (int Hops, Vector2i OriginGoal)>();
            if (fullAtlas == null || fullAtlas.Count == 0 || goalCoords == null || goalCoords.Count == 0)
                return result;

            var byCoord = new Dictionary<Vector2i, AtlasPanel2.AtlasNode>();
            var adj = new Dictionary<Vector2i, List<Vector2i>>();

            void AddEdge(Vector2i a, Vector2i b)
            {
                if (a == b) return;
                if (!adj.TryGetValue(a, out var listA))
                {
                    listA = new List<Vector2i>(4);
                    adj[a] = listA;
                }
                if (!listA.Contains(b)) listA.Add(b);

                if (!adj.TryGetValue(b, out var listB))
                {
                    listB = new List<Vector2i>(4);
                    adj[b] = listB;
                }
                if (!listB.Contains(a)) listB.Add(a);
            }

            foreach (var node in fullAtlas)
            {
                if (node == null) continue;
                byCoord[node.Coordinate] = node;
                try
                {
                    var coords = node.ConnectedNodesCoordinates;
                    if (coords != null)
                    {
                        foreach (var nc in coords)
                            AddEdge(node.Coordinate, nc);
                    }
                    else if (node.ConnectedNodes != null)
                    {
                        foreach (var cn in node.ConnectedNodes)
                        {
                            if (cn != null)
                                AddEdge(node.Coordinate, cn.Coordinate);
                        }
                    }
                }
                catch { }
            }

            // Stable goal ordering for deterministic tie-breaks when two goals are equidistant.
            var orderedGoals = goalCoords.Distinct().OrderBy(g => g.X).ThenBy(g => g.Y).ToList();

            void RunBfs(bool uncompletedOnly)
            {
                var q = new Queue<Vector2i>();
                foreach (var gc in orderedGoals)
                {
                    if (result.ContainsKey(gc))
                        continue;
                    result[gc] = (0, gc);
                    q.Enqueue(gc);
                }
                while (q.Count > 0)
                {
                    var cur = q.Dequeue();
                    var curEntry = result[cur];
                    int nextDist = curEntry.Hops + 1;
                    if (!adj.TryGetValue(cur, out var neighbors))
                        continue;
                    foreach (var nb in neighbors)
                    {
                        if (result.ContainsKey(nb))
                            continue;
                        if (uncompletedOnly && byCoord.TryGetValue(nb, out var nbNode) && nbNode.IsCompleted)
                            continue;
                        result[nb] = (nextDist, curEntry.OriginGoal);
                        q.Enqueue(nb);
                    }
                }
            }

            // Prefer shortest uncompleted-node hop paths; if fog/completed nodes block, fall back to full graph.
            RunBfs(uncompletedOnly: true);
            if (result.Count <= orderedGoals.Count)
            {
                result.Clear();
                RunBfs(uncompletedOnly: false);
            }
            return result;
        }

        public static double ComputeAtlasGoalHopPenalty(
            int? hops,
            double euclid,
            bool isExtraPassiveOrUnique,
            bool strictPrecursorUnlock)
        {
            bool useFullPenalty = strictPrecursorUnlock || !isExtraPassiveOrUnique;
            if (hops.HasValue)
            {
                return useFullPenalty
                    ? Math.Min(60000.0, hops.Value * 1800.0) + Math.Min(1200.0, euclid * 20.0)
                    : Math.Min(4000.0, hops.Value * 500.0) + Math.Min(400.0, euclid * 8.0);
            }

            return useFullPenalty
                ? 65000.0 + Math.Min(6000.0, euclid * 80.0)
                : 4000.0 + Math.Min(2000.0, euclid * 25.0);
        }

        private static double ScoreLiveAtlasNode(
            AtlasPanel2.AtlasNode n,
            Vector2i anchorCoord,
            Vector2i? nearestTowerCoord,
            bool prioritizeTowerPath,
            Vector2i? nearestDeliriumGoalCoord = null,
            Vector2i? nearestAtlasPointGoalCoord = null,
            IReadOnlyDictionary<Vector2i, int> hopDistancesToGoal = null,
            bool fogFrontierMode = false,
            int unrevealedConnectedCount = 0,
            bool strictPrecursorUnlock = false)
        {
            AnalyzeLiveAtlasNode(n, out bool hasBoss, out bool hasDelirium, out bool hasVisibleOverIcon, out int leagueCount);

            string areaName = string.Empty;
            bool isHideout = false;
            try
            {
                areaName = n.Area?.Name ?? string.Empty;
                isHideout = areaName.Contains("Hideout", StringComparison.OrdinalIgnoreCase);
            }
            catch { }

            bool selectedCrux = false;
            bool canSelectCrux = false;
            string cruxBonus = null;
            if (!n.IsTower && !IsRiteExcludedTowerArea(areaName))
            {
                try
                {
                    selectedCrux = n.IsSelectedForCruxOfNothingness;
                    canSelectCrux = n.CanBeSelectedForCruxOfNothingness;
                    cruxBonus = n.CruxOfNothingnessBonus;
                }
                catch { }
            }

            double distAnchor = n.Coordinate.Distance(anchorCoord);
            double? distTower = nearestTowerCoord.HasValue ? n.Coordinate.Distance(nearestTowerCoord.Value) : null;

            AtlasPanel2.BiomeEnum? nodeBiome = null;
            try
            {
                nodeBiome = n.Biome;
            }
            catch { }

            bool prioritizeDelirium = ForbiddenRitesSettings.Instance.PrioritizeDeliriumDecanterUnlock;
            int effectiveExtraPassive = RemainingCoreAtlasPointsToCap > 0 ? n.ExtraAtlasPassiveGranted : 0;
            double baseScore = ScoreAtlasNodeAttributes(
                effectiveExtraPassive,
                n.IsCorruptedNexus,
                n.IsTower && !n.IsCompleted,
                hasBoss,
                hasVisibleOverIcon,
                n.IsIrradiated,
                n.IsCorrupted,
                leagueCount,
                isHideout,
                distAnchor,
                distTower,
                prioritizeTowerPath,
                selectedCrux,
                canSelectCrux,
                cruxBonus,
                hasDelirium,
                prioritizeDelirium,
                nodeBiome,
                CurrentPhase,
                fogFrontierMode,
                unrevealedConnectedCount);

            if ((IsPrecursorFortressProgressionNode(n) || (prioritizeTowerPath && n.IsTower)) && !n.IsCompleted)
            {
                baseScore += 50000.0;
            }
            else if (!strictPrecursorUnlock)
            {
                if (IsExpeditionCalderaNode(n) && !n.IsCompleted)
                {
                    baseScore += 34000.0;
                }
                else if (IsJadoAnomalyNode(n) && !n.IsCompleted)
                {
                    baseScore += 32000.0;
                }
                else if (IsHildaCampsiteNode(n) && !n.IsCompleted && IsHildaCampsiteQuestReachStep())
                {
                    baseScore += 32000.0;
                }
                else if (IsGreatBeastHuntNode(n) && !n.IsCompleted && !IsPinnacleOrKeyedAtlasArea(n))
                {
                    baseScore += 32000.0;
                }
                else if (IsBreachCityNode(n) && !n.IsCompleted)
                {
                    baseScore += 28000.0;
                }
                else if (n.IsUnique && !n.IsCompleted && !IsPinnacleOrKeyedAtlasArea(n))
                {
                    baseScore += 18000.0;
                }
            }

            if (prioritizeDelirium &&
                areaName.Contains("Madox", StringComparison.OrdinalIgnoreCase))
            {
                baseScore += 25000.0;
            }

            bool isExemptFromGoalHopPenalty =
                IsPrecursorFortressProgressionNode(n) ||
                (prioritizeTowerPath && n.IsTower) ||
                (!strictPrecursorUnlock && (
                    IsExpeditionCalderaNode(n) ||
                    IsJadoAnomalyNode(n) ||
                    IsHildaCampsiteNode(n) ||
                    IsGreatBeastHuntNode(n) ||
                    n.IsCorruptedNexus));
            if (nearestAtlasPointGoalCoord.HasValue && !isExemptFromGoalHopPenalty)
            {
                double euclid = n.Coordinate.Distance(nearestAtlasPointGoalCoord.Value);
                if (hopDistancesToGoal != null && hopDistancesToGoal.Count > 1)
                {
                    int? hops = hopDistancesToGoal.TryGetValue(n.Coordinate, out int hVal) ? hVal : (int?)null;
                    baseScore -= ComputeAtlasGoalHopPenalty(hops, euclid, n.ExtraAtlasPassiveGranted > 0 || n.IsUnique, strictPrecursorUnlock);
                }
                else
                {
                    if (n.ExtraAtlasPassiveGranted <= 0 && !n.IsUnique)
                    {
                        baseScore -= Math.Min(12000.0, euclid * 150.0);
                    }
                    else
                    {
                        // Gentle directional pull even on ExtraPts=1 / Unique nodes so we path toward Gateways/Quests
                        baseScore -= Math.Min(4000.0, euclid * 50.0);
                    }
                }
            }

            if (prioritizeDelirium && nearestDeliriumGoalCoord.HasValue)
            {
                baseScore -= Math.Min(2400.0, n.Coordinate.Distance(nearestDeliriumGoalCoord.Value) * 24.0);
            }

            return baseScore;
        }

        private static int CountUnrevealedConnectedNeighbors(
            AtlasPanel2.AtlasNode n,
            IReadOnlyDictionary<Vector2i, AtlasPanel2.AtlasNode> atlasByCoord)
        {
            if (n == null || atlasByCoord == null)
                return 0;

            int count = 0;
            try
            {
                var coords = n.ConnectedNodesCoordinates;
                if (coords != null)
                {
                    foreach (var nc in coords)
                    {
                        if (!atlasByCoord.TryGetValue(nc, out var neighbor) || neighbor == null || !neighbor.IsUnlocked)
                            count++;
                    }
                    return count;
                }

                if (n.ConnectedNodes != null)
                {
                    foreach (var cn in n.ConnectedNodes)
                    {
                        if (cn == null)
                        {
                            count++;
                        }
                        else if (cn.Address == 0)
                        {
                            // DPB2 0.4.6.20+: ConnectedNodes includes unloaded neighbors with Address == 0
                            // where only Coordinate is valid.
                            if (!atlasByCoord.TryGetValue(cn.Coordinate, out var neighbor) || neighbor == null || !neighbor.IsUnlocked)
                                count++;
                        }
                        else if (!cn.IsUnlocked)
                        {
                            count++;
                        }
                    }
                }
            }
            catch { }
            return count;
        }

        /// <summary>
        /// Prevents a distant Precursor Fortress/Gateway unlock (e.g. Eastern Gateway 24 hops away)
        /// from starving a nearby Quest or Atlas Skill Point node (e.g. Slick 4 hops away).
        /// </summary>
        public static bool ShouldPreferNearbyQuestOrSkillPtOverPrecursor(
            int nearestPrecursorHops,
            int nearestQuestOrSkillPtHops,
            int nearbyThreshold = 8,
            int distantPrecursorThreshold = 12)
        {
            if (nearestQuestOrSkillPtHops < 0 || nearestQuestOrSkillPtHops > nearbyThreshold)
                return false;
            return nearestPrecursorHops < 0 ||
                   nearestPrecursorHops > distantPrecursorThreshold ||
                   nearestQuestOrSkillPtHops + 6 <= nearestPrecursorHops;
        }

        private static int GetMinUsableHopDistance(
            List<AtlasPanel2.AtlasNode> fullAtlasList,
            List<AtlasPanel2.AtlasNode> usableNodes,
            List<AtlasPanel2.AtlasNode> goalNodes)
        {
            if (fullAtlasList == null || usableNodes == null || goalNodes == null ||
                usableNodes.Count == 0 || goalNodes.Count == 0)
            {
                return -1;
            }
            var goalCoords = goalNodes.Select(g => g.Coordinate).Distinct().ToList();
            if (goalCoords.Count == 0)
                return -1;
            var dists = ComputeAtlasHopDistancesToGoals(fullAtlasList, goalCoords);
            int minHops = int.MaxValue;
            foreach (var u in usableNodes)
            {
                if (dists.TryGetValue(u.Coordinate, out int h) && h < minHops)
                    minHops = h;
            }
            return minHops == int.MaxValue ? -1 : minHops;
        }

        /// <summary>
        /// Selects the next unlocked, uncompleted AtlasNode prioritizing:
        /// 1. Tier 1: Atlas Skill Points &amp; Active Quests (Tower Relays / Enigma Chambers, Corrupted Nexus, Sealed Vault / Jado, Hilda, Expedition Caldera, ExtraAtlasPassiveGranted &gt; 0) via multi-goal BFS
        /// 2. Tier 2: League Hubs (Breach City / Hive Colony, Caer Tarth, Withered Willow, Unique maps)
        /// 3. Tier 3: Outward Fog-Frontier + Precursor Tower Sweeping / Normal Biome Farming
        /// </summary>
        public static AtlasPanel2.AtlasNode SelectNextAtlasNode(
            IEnumerable<AtlasPanel2.AtlasNode> nodes,
            ISet<Vector2i> ignoredCoordinates = null,
            bool prioritizeTowerPath = false,
            int maxAvailableWaystoneTier = 16)
        {
            if (nodes == null) return null;

            var allList = nodes.Where(n => n != null).ToList();
            if (allList.Count == 0) return null;

            int effectiveCap = Math.Max(1, maxAvailableWaystoneTier);
            if (DeathTierStepDownMapsRemaining > 0 && TemporaryMaxTierCap.HasValue)
                effectiveCap = Math.Max(1, Math.Min(effectiveCap, TemporaryMaxTierCap.Value));

            var usable = allList
                .Where(n => !n.IsCompleted &&
                            n.CanBeUsed &&
                            TryGetIsAccessRequirementMet(n) != false &&
                            n.MinWaystoneTierRequired <= effectiveCap &&
                            (ignoredCoordinates == null || !ignoredCoordinates.Contains(n.Coordinate)))
                .ToList();

            // If step-down cap left 0 usable nodes because all connected nodes require higher MinWaystoneTierRequired,
            // fall back to maxAvailableWaystoneTier while still strictly requiring n.CanBeUsed.
            if (usable.Count == 0 && effectiveCap < Math.Max(1, maxAvailableWaystoneTier))
            {
                usable = allList
                    .Where(n => !n.IsCompleted &&
                                n.CanBeUsed &&
                                TryGetIsAccessRequirementMet(n) != false &&
                                n.MinWaystoneTierRequired <= Math.Max(1, maxAvailableWaystoneTier) &&
                                (ignoredCoordinates == null || !ignoredCoordinates.Contains(n.Coordinate)))
                    .ToList();
            }

            if (usable.Count == 0)
            {
                CurrentAtlasGoalSummary = "None (No Usable Nodes)";
                return null;
            }

            bool prioritizeDelirium = ForbiddenRitesSettings.Instance.PrioritizeDeliriumDecanterUnlock;

            // Filter out Pinnacle Citadels & Uber Pinnacle Boss arenas (MapUberBoss_*),
            // while keeping all Atlas-point-granting Unique maps and League Hubs (The Withered Willow, Caer Tarth, Hilda's Campsite, etc.)
            bool hildaNeedsVisit = IsHildaCampsiteQuestReachStep();
            var safeUsable = usable
                .Where(n => !IsPinnacleOrKeyedAtlasArea(n) && (!IsHildaCampsiteNode(n) || hildaNeedsVisit))
                .ToList();
            if (safeUsable.Count > 0)
                usable = safeUsable;

            // Defer 1.0.0 failable-on-first-death maps while death tier step-down recovery is active
            if (DeathTierStepDownMapsRemaining > 0)
            {
                var nonFailable = usable.Where(n => !IsFailableOnFirstDeathMap(n.Area?.Name)).ToList();
                if (nonFailable.Count > 0)
                    usable = nonFailable;
            }

            Vector2i anchorCoord = Vector2i.Zero;
            try
            {
                anchorCoord = LokiPoe.InGameState.AtlasUi.CurrenctAtlasNodeCoordinates;
            }
            catch { }

            Vector2i? nearestUncompletedTowerCoord = null;
            Vector2i? nearestDeliriumGoalCoord = null;
            Vector2i? nearestAtlasPointGoalCoord = null;
            var tier1GoalNodes = new List<AtlasPanel2.AtlasNode>();
            var tier2GoalNodes = new List<AtlasPanel2.AtlasNode>();
            bool strictPrecursorUnlock = false;
            List<AtlasPanel2.AtlasNode> fullAtlasList = allList;
            var atlasByCoord = new Dictionary<Vector2i, AtlasPanel2.AtlasNode>();

            try
            {
                var fullAtlas = (LokiPoe.InGameState.AtlasUi.AtlasNodes ?? allList);
                fullAtlasList = fullAtlas.Where(n => n != null).ToList();
                foreach (var fn in fullAtlasList)
                    atlasByCoord[fn.Coordinate] = fn;

                var uncompleted = fullAtlasList.Where(n => !n.IsCompleted).ToList();

                var uncompletedTowers = uncompleted
                    .Where(n => n.IsTower)
                    .OrderBy(n => n.Coordinate.Distance(anchorCoord))
                    .ToList();
                if (uncompletedTowers.Count > 0)
                    nearestUncompletedTowerCoord = uncompletedTowers[0].Coordinate;

                // Prioritize Precursor Tower / Ancient Gateway / Fortress unlock nodes ahead of all other quests
                // when prioritizeTowerPath is active (EndgameQuestInvestigateTower), then separate Active Quest nodes
                // from generic ExtraAtlasPassiveGranted > 0 nodes.
                var tier0PrecursorUnlockNodes = new List<AtlasPanel2.AtlasNode>();
                var tier1QuestNodes = new List<AtlasPanel2.AtlasNode>();
                var tier1SkillPtNodes = new List<AtlasPanel2.AtlasNode>();
                foreach (var n in uncompleted)
                {
                    if (IsPinnacleOrKeyedAtlasArea(n))
                        continue;
                    if (TryGetIsAccessRequirementMet(n) == false)
                        continue;
                    if (DeathTierStepDownMapsRemaining > 0 && IsFailableOnFirstDeathMap(n.Area?.Name))
                        continue;

                    if (prioritizeTowerPath && IsPrecursorFortressProgressionNode(n))
                    {
                        tier0PrecursorUnlockNodes.Add(n);
                        continue;
                    }

                    bool isQuestTarget =
                        IsPrecursorFortressProgressionNode(n) ||
                        n.IsCorruptedNexus ||
                        IsExpeditionCalderaNode(n) ||
                        (effectiveCap >= 6 && IsJadoAnomalyNode(n) && n.MinWaystoneTierRequired <= effectiveCap) ||
                        (hildaNeedsVisit && IsHildaCampsiteNode(n)) ||
                        IsGreatBeastHuntNode(n);

                    if (isQuestTarget)
                    {
                        tier1QuestNodes.Add(n);
                    }
                    else if (n.ExtraAtlasPassiveGranted > 0 && RemainingCoreAtlasPointsToCap > 0)
                    {
                        tier1SkillPtNodes.Add(n);
                    }
                    else if (IsBreachCityNode(n) || (n.IsUnique && (!IsHildaCampsiteNode(n) || hildaNeedsVisit)))
                    {
                        tier2GoalNodes.Add(n);
                    }
                }

                if (prioritizeTowerPath && tier0PrecursorUnlockNodes.Count == 0)
                {
                    foreach (var n in uncompleted)
                    {
                        if (n.IsTower && !IsPinnacleOrKeyedAtlasArea(n) && TryGetIsAccessRequirementMet(n) != false &&
                            (!IsRiteExcludedTowerArea(n.Area?.Name) || LastKnownCoreAtlasPointsAllocated == 0))
                        {
                            tier0PrecursorUnlockNodes.Add(n);
                        }
                    }
                }

                bool preferNearbyQuestOrSkillPt = false;
                if (tier0PrecursorUnlockNodes.Count > 0 && (tier1QuestNodes.Count > 0 || tier1SkillPtNodes.Count > 0))
                {
                    int minPrecursorHops = GetMinUsableHopDistance(fullAtlasList, usable, tier0PrecursorUnlockNodes);
                    var otherTier1 = tier1QuestNodes.Count > 0 ? tier1QuestNodes : tier1SkillPtNodes;
                    int minOtherHops = GetMinUsableHopDistance(fullAtlasList, usable, otherTier1);
                    preferNearbyQuestOrSkillPt = ShouldPreferNearbyQuestOrSkillPtOverPrecursor(minPrecursorHops, minOtherHops);
                }

                strictPrecursorUnlock = prioritizeTowerPath && tier0PrecursorUnlockNodes.Count > 0 && !preferNearbyQuestOrSkillPt;
                if (tier0PrecursorUnlockNodes.Count > 0 && !preferNearbyQuestOrSkillPt)
                    tier1GoalNodes.AddRange(tier0PrecursorUnlockNodes);
                else if (tier1QuestNodes.Count > 0)
                    tier1GoalNodes.AddRange(tier1QuestNodes);
                else if (tier1SkillPtNodes.Count > 0)
                    tier1GoalNodes.AddRange(tier1SkillPtNodes);

                if (prioritizeDelirium)
                {
                    var nexusGoal = uncompleted
                        .Where(n => n.IsCorruptedNexus || n.ExtraAtlasPassiveGranted > 0)
                        .OrderBy(n => n.Coordinate.Distance(anchorCoord))
                        .FirstOrDefault();

                    var madoxGoal = uncompleted
                        .Where(n => (n.Area?.Name ?? string.Empty).Contains("Madox", StringComparison.OrdinalIgnoreCase))
                        .OrderBy(n => n.Coordinate.Distance(anchorCoord))
                        .FirstOrDefault();

                    var delGoal = nexusGoal ?? madoxGoal ?? uncompleted
                        .Where(HasNodeDeliriumSignal)
                        .OrderBy(n => n.Coordinate.Distance(anchorCoord))
                        .FirstOrDefault();

                    if (delGoal != null)
                        nearestDeliriumGoalCoord = delGoal.Coordinate;
                }
            }
            catch { }

            var activeGoalNodes = tier1GoalNodes.Count > 0
                ? tier1GoalNodes
                : (tier2GoalNodes.Count > 0 ? tier2GoalNodes : new List<AtlasPanel2.AtlasNode>());

            if (activeGoalNodes.Count > 0)
            {
                nearestAtlasPointGoalCoord = activeGoalNodes
                    .OrderBy(n => n.Coordinate.Distance(anchorCoord))
                    .First().Coordinate;
            }

            IReadOnlyDictionary<Vector2i, int> hopDistancesToGoal = null;
            IReadOnlyDictionary<Vector2i, (int Hops, Vector2i OriginGoal)> hopOriginsToGoal = null;
            var bfsGoals = activeGoalNodes.Select(g => g.Coordinate).Distinct().ToList();
            if (bfsGoals.Count == 0)
            {
                if (prioritizeTowerPath && nearestUncompletedTowerCoord.HasValue)
                    bfsGoals.Add(nearestUncompletedTowerCoord.Value);
                else if (nearestDeliriumGoalCoord.HasValue)
                    bfsGoals.Add(nearestDeliriumGoalCoord.Value);
                else if (nearestUncompletedTowerCoord.HasValue)
                    bfsGoals.Add(nearestUncompletedTowerCoord.Value);
            }

            if (bfsGoals.Count > 0)
            {
                try
                {
                    var withOrigins = ComputeAtlasHopDistancesWithGoalOrigins(fullAtlasList, bfsGoals);
                    hopOriginsToGoal = withOrigins;
                    var distOnly = new Dictionary<Vector2i, int>(withOrigins.Count);
                    foreach (var kv in withOrigins)
                        distOnly[kv.Key] = kv.Value.Hops;
                    hopDistancesToGoal = distOnly;
                }
                catch { }
            }

            int minUsableHops = int.MaxValue;
            if (strictPrecursorUnlock && hopDistancesToGoal != null && hopDistancesToGoal.Count > 0)
            {
                foreach (var u in usable)
                {
                    if (hopDistancesToGoal.TryGetValue(u.Coordinate, out int uh) && uh < minUsableHops)
                        minUsableHops = uh;
                }
            }

            // 1. Prefer finite-hop BFS-connected nodes when targeting Quest/SkillPt goals so a
            // disconnected Euclidean neighbor (e.g. Sun Temple @ {25,6} with hops=-1) never hijacks
            // routing away from a real connected path (e.g. Lofty Summit 5 hops -> Slick / Sealed Vault).
            if (hopDistancesToGoal != null && hopDistancesToGoal.Count > 0 && activeGoalNodes.Count > 0)
            {
                var connectedUsable = usable
                    .Where(n => hopDistancesToGoal.ContainsKey(n.Coordinate) ||
                                n.IsCorruptedNexus ||
                                n.ExtraAtlasPassiveGranted > 0 ||
                                (prioritizeTowerPath && n.IsTower))
                    .ToList();
                if (connectedUsable.Count > 0)
                    usable = connectedUsable;
            }

            // Respect layout blacklist (!IsBlacklisted), NEVER excluding Precursor Towers, Fortress/Gateway nodes, Corrupted Nexus, Unique/Extra-Passive maps,
            // shortest-hop Precursor unlock bridge nodes, or a direct bridge node within 8 grid units of our Atlas-point / Fortress goal.
            var nonBlacklisted = usable
                .Where(n => n.IsTower || IsPrecursorFortressProgressionNode(n) || IsExpeditionCalderaNode(n) ||
                            n.IsCorruptedNexus || n.ExtraAtlasPassiveGranted > 0 || n.IsUnique ||
                            (strictPrecursorUnlock && minUsableHops < int.MaxValue && hopDistancesToGoal != null && hopDistancesToGoal.TryGetValue(n.Coordinate, out int nh) && nh <= minUsableHops) ||
                            (nearestAtlasPointGoalCoord.HasValue && n.Coordinate.Distance(nearestAtlasPointGoalCoord.Value) <= 8.0) ||
                            !Poe2LootTriageEngine.IsIgnoredEndgameAtlasNode(n.Area?.Name))
                .ToList();
            if (nonBlacklisted.Count > 0)
                usable = nonBlacklisted;

            // If we have active goals and hopDistancesToGoal is available, pick the closest reachable goal for display/tie-breaking
            AtlasPanel2.AtlasNode closestGoalNode = null;
            int closestGoalHops = int.MaxValue;
            if (activeGoalNodes.Count > 0)
            {
                foreach (var g in activeGoalNodes)
                {
                    int distScore = (int)Math.Round((double)g.Coordinate.Distance(anchorCoord));
                    if (distScore < closestGoalHops)
                    {
                        closestGoalHops = distScore;
                        closestGoalNode = g;
                    }
                }
                if (closestGoalNode != null)
                    nearestAtlasPointGoalCoord = closestGoalNode.Coordinate;
            }

            bool fogFrontierMode = activeGoalNodes.Count == 0;

            var chosen = usable
                .OrderByDescending(n => ScoreLiveAtlasNode(
                    n,
                    anchorCoord,
                    nearestUncompletedTowerCoord,
                    prioritizeTowerPath,
                    nearestDeliriumGoalCoord,
                    nearestAtlasPointGoalCoord,
                    hopDistancesToGoal,
                    fogFrontierMode,
                    fogFrontierMode ? CountUnrevealedConnectedNeighbors(n, atlasByCoord) : 0,
                    strictPrecursorUnlock))
                .ThenBy(n => n.Coordinate.Distance(anchorCoord))
                .FirstOrDefault();

            if (chosen != null)
            {
                string chosenName = chosen.Area?.Name ?? "Unknown";
                if (tier1GoalNodes.Count > 0)
                {
                    string goalName = closestGoalNode?.Area?.Name ?? chosenName;
                    int hops = -1;
                    if (hopOriginsToGoal != null && hopOriginsToGoal.TryGetValue(chosen.Coordinate, out var hit))
                    {
                        hops = hit.Hops;
                        if (atlasByCoord.TryGetValue(hit.OriginGoal, out var originNode) &&
                            !string.IsNullOrWhiteSpace(originNode.Area?.Name))
                        {
                            goalName = originNode.Area.Name;
                        }
                    }
                    else if (hopDistancesToGoal != null && hopDistancesToGoal.TryGetValue(chosen.Coordinate, out int h))
                    {
                        hops = h;
                    }
                    CurrentAtlasGoalSummary = hops >= 0
                        ? $"Quest/SkillPt: {goalName} (via {chosenName}, {hops} hop(s))"
                        : $"Quest/SkillPt: {goalName} (via {chosenName})";
                }
                else if (tier2GoalNodes.Count > 0)
                {
                    string goalName = closestGoalNode?.Area?.Name ?? chosenName;
                    if (hopOriginsToGoal != null && hopOriginsToGoal.TryGetValue(chosen.Coordinate, out var hit) &&
                        atlasByCoord.TryGetValue(hit.OriginGoal, out var originNode) &&
                        !string.IsNullOrWhiteSpace(originNode.Area?.Name))
                    {
                        goalName = originNode.Area.Name;
                    }
                    CurrentAtlasGoalSummary = $"LeagueHub/Unique: {goalName} (via {chosenName})";
                }
                else if (chosen.IsTower && !chosen.IsCompleted)
                {
                    CurrentAtlasGoalSummary = $"TowerSweep: {chosenName}";
                }
                else
                {
                    int fogCount = CountUnrevealedConnectedNeighbors(chosen, atlasByCoord);
                    CurrentAtlasGoalSummary = $"FogFrontier: {chosenName} ({fogCount} unrevealed)";
                }
            }

            return chosen;
        }
    }
}
