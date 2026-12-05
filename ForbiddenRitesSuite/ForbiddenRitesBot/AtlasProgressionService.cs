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
                   name.Contains("Caer Tarth", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Ruins of Kingsmarch", StringComparison.OrdinalIgnoreCase);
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

                try
                {
                    if (LokiPoe.InGameState.EncounterDisplayUi.DeliriumEncounterUi.IsOpened)
                        return true;
                }
                catch { }

                try
                {
                    if (LokiPoe.InstanceInfo.Delirium.ActualRewardLevel > 0)
                        return true;
                }
                catch { }

                if (LokiPoe.InGameState.DeliriumUi.IsDeliriumActive)
                {
                    object igUi = GetLiveIngameUiObject();
                    if (igUi != null && _igUiDeliriumEndButtonProp != null &&
                        _igUiDeliriumEndButtonProp.GetValue(igUi) is Element container)
                    {
                        if (container.IsValid && container.IsVisible && container.ChildCount > 0)
                        {
                            var endBtnChild = container.Children[0];
                            if (endBtnChild != null && endBtnChild.IsValid && endBtnChild.IsVisible)
                                return true;
                        }
                    }
                    else
                    {
                        return true;
                    }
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

        private static readonly HashSet<uint> _timedDeliriumMirrorMapHashes = new HashSet<uint>();
        private static uint _timedDeliriumMirrorHash;
        private static Vector2i _timedDeliriumMirrorOrigin = Vector2i.Zero;
        private static readonly System.Diagnostics.Stopwatch _timedDeliriumMirrorActivatedSw = new System.Diagnostics.Stopwatch();

        /// <summary>
        /// Marks the current endgame map hash as having a timed Delirium Mirror (DeliriumInitiator)
        /// so permanent Distilled/Delirious maps are distinguished from timed Mirror fog runs.
        /// </summary>
        public static void MarkTimedDeliriumMirrorMap(uint areaHash)
        {
            if (areaHash != 0)
                _timedDeliriumMirrorMapHashes.Add(areaHash);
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
            if (newlyActivated)
                Log.InfoFormat("[AtlasProgressionService] Timed Delirium Mirror activated @ {0} — entering Delirium Fog Sprint mode!", mirrorPos);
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
            uint h = LokiPoe.LocalData.AreaHash;
            if (h == 0 || !_timedDeliriumMirrorMapHashes.Contains(h))
                return false;
            if (IsRealDeliriumEncounterActive())
                return true;
            return _timedDeliriumMirrorHash == h &&
                   _timedDeliriumMirrorActivatedSw.IsRunning &&
                   _timedDeliriumMirrorActivatedSw.ElapsedMilliseconds < 25000;
        }

        public static void ApplyDeathTierStepDown(string reason = null, int failedTier = 0)
        {
            int referenceTier = failedTier > 0 ? failedTier : Math.Max(1, LastOpenedWaystoneTier);
            if (TemporaryMaxTierCap.HasValue && DeathTierStepDownMapsRemaining > 0)
                referenceTier = Math.Min(referenceTier, TemporaryMaxTierCap.Value);

            int steppedDown = Math.Max(1, referenceTier - 1);
            TemporaryMaxTierCap = steppedDown;
            DeathTierStepDownMapsRemaining = 2;

            Log.WarnFormat("[AtlasProgressionService] Stepping down target Waystone max tier cap to T{0} for the next {1} completed map(s) (from T{2}, reason='{3}').",
                steppedDown, DeathTierStepDownMapsRemaining, referenceTier, reason ?? "MapDeath");
        }

        public static void OnMapCompleted()
        {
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

        /// <summary>
        /// Pure deterministic node scorer so unit tests and live selection share identical priority weights:
        /// 1. ExtraAtlasPassiveGranted &gt; 0 / IsCorruptedNexus
        /// 2. Uncompleted Precursor Tower (IsTower)
        /// 3. Map Boss (Content "Boss" / AtlasOverNodeIcon?.IsVisible)
        /// 4. Irradiated / Corrupted (+1 monster level / extra modifiers)
        /// 5. League Mechanics (Breach, Ritual, Expedition, Delirium)
        /// 6. Proximity to anchorCoord (and nearest uncompleted Tower when prioritizeTowerPath is true)
        /// </summary>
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
            bool prioritizeDelirium = false)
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

            if (hasBoss)
                score += 5000.0;
            else if (hasVisibleOverIcon)
                score += 2400.0;

            if (isIrradiated)
                score += 1800.0;
            if (isCorrupted)
                score += 1200.0;

            if (leagueMechanicCount > 0)
                score += Math.Min(4, leagueMechanicCount) * 850.0;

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

            // Fog-resilient fallback: read AtlasNode.Stats and Influence even when UI badge children are culled
            try
            {
                var stats = n.Stats;
                if (stats != null)
                {
                    foreach (var kvp in stats)
                    {
                        if (kvp.Value <= 0 || kvp.Key == null)
                            continue;
                        string statId = kvp.Key.Id ?? string.Empty;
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
                var influences = n.Influence;
                if (influences != null)
                {
                    foreach (var inf in influences)
                    {
                        if (inf == null) continue;
                        string infStr = inf.ToString() ?? string.Empty;
                        if (infStr.Contains("Boss", StringComparison.OrdinalIgnoreCase))
                            hasBoss = true;
                        if (infStr.Contains("Delirium", StringComparison.OrdinalIgnoreCase))
                            hasDelirium = true;
                        if (infStr.Contains("Breach", StringComparison.OrdinalIgnoreCase) ||
                            infStr.Contains("Ritual", StringComparison.OrdinalIgnoreCase) ||
                            infStr.Contains("Expedition", StringComparison.OrdinalIgnoreCase) ||
                            infStr.Contains("Delirium", StringComparison.OrdinalIgnoreCase))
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

        private static bool IsPrecursorFortressProgressionNode(AtlasPanel2.AtlasNode n)
        {
            if (n == null) return false;
            string aName = n.Area?.Name ?? string.Empty;
            string aId = n.Area?.Id ?? string.Empty;
            return aId.StartsWith("MapUniqueReactor", StringComparison.OrdinalIgnoreCase) ||
                   aName.Contains("Ancient Gateway", StringComparison.OrdinalIgnoreCase) ||
                   aName.Contains("Western Gateway", StringComparison.OrdinalIgnoreCase) ||
                   aName.Contains("Eastern Gateway", StringComparison.OrdinalIgnoreCase) ||
                   aName.Contains("Origin Tower", StringComparison.OrdinalIgnoreCase) ||
                   aName.Contains("Precursor Fortress", StringComparison.OrdinalIgnoreCase) ||
                   aName.Contains("Enigma", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsJadoAnomalyNode(AtlasPanel2.AtlasNode n)
        {
            if (n == null) return false;
            string aName = n.Area?.Name ?? string.Empty;
            return aName.Contains("Sealed Vault", StringComparison.OrdinalIgnoreCase) ||
                   aName.Contains("Jade Isles", StringComparison.OrdinalIgnoreCase) ||
                   aName.Contains("Sacred Reservoir", StringComparison.OrdinalIgnoreCase) ||
                   aName.Contains("Derelict Mansion", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsHildaCampsiteNode(AtlasPanel2.AtlasNode n)
        {
            if (n == null) return false;
            string aName = n.Area?.Name ?? string.Empty;
            return aName.Contains("Hilda's Campsite", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsPinnacleOrKeyedAtlasArea(AtlasPanel2.AtlasNode n)
        {
            if (n == null) return false;
            string aName = n.Area?.Name ?? string.Empty;
            string aId = n.Area?.Id ?? string.Empty;
            return aName.Contains("Citadel", StringComparison.OrdinalIgnoreCase) ||
                   aId.StartsWith("MapUberBoss", StringComparison.OrdinalIgnoreCase) ||
                   aName.Contains("Withered Willow", StringComparison.OrdinalIgnoreCase);
        }

        private static double ScoreLiveAtlasNode(
            AtlasPanel2.AtlasNode n,
            Vector2i anchorCoord,
            Vector2i? nearestTowerCoord,
            bool prioritizeTowerPath,
            Vector2i? nearestDeliriumGoalCoord = null,
            Vector2i? nearestAtlasPointGoalCoord = null)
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

            bool prioritizeDelirium = ForbiddenRitesSettings.Instance.PrioritizeDeliriumDecanterUnlock;
            double baseScore = ScoreAtlasNodeAttributes(
                n.ExtraAtlasPassiveGranted,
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
                prioritizeDelirium);

            if (IsPrecursorFortressProgressionNode(n) && !n.IsCompleted)
            {
                baseScore += 30000.0;
            }
            else if (IsJadoAnomalyNode(n) && !n.IsCompleted)
            {
                baseScore += 25000.0;
            }
            else if (IsHildaCampsiteNode(n) && !n.IsCompleted)
            {
                baseScore += 22000.0;
            }
            else if (n.IsUnique && !n.IsCompleted && !IsPinnacleOrKeyedAtlasArea(n))
            {
                baseScore += 18000.0;
            }

            if (prioritizeDelirium &&
                areaName.Contains("Madox", StringComparison.OrdinalIgnoreCase))
            {
                baseScore += 25000.0;
            }

            if (nearestAtlasPointGoalCoord.HasValue &&
                !IsPrecursorFortressProgressionNode(n) &&
                !IsJadoAnomalyNode(n) &&
                !IsHildaCampsiteNode(n) &&
                !n.IsCorruptedNexus &&
                n.ExtraAtlasPassiveGranted <= 0 &&
                !n.IsUnique)
            {
                baseScore -= Math.Min(12000.0, n.Coordinate.Distance(nearestAtlasPointGoalCoord.Value) * 150.0);
            }

            if (prioritizeDelirium && nearestDeliriumGoalCoord.HasValue)
            {
                baseScore -= Math.Min(2400.0, n.Coordinate.Distance(nearestDeliriumGoalCoord.Value) * 24.0);
            }

            return baseScore;
        }

        /// <summary>
        /// Selects the next unlocked, uncompleted AtlasNode prioritizing:
        /// 1. ExtraAtlasPassiveGranted &gt; 0 / IsCorruptedNexus (when MinWaystoneTierRequired &lt;= maxAvailableWaystoneTier)
        /// 2. Uncompleted Precursor Towers (never excluded by layout blacklist)
        /// 3. Map Boss nodes (Content "Boss" / AtlasOverNodeIcon?.IsVisible)
        /// 4. Irradiated / Corrupted nodes
        /// 5. League Content (Breach, Ritual, Expedition, Delirium)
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
                                n.MinWaystoneTierRequired <= Math.Max(1, maxAvailableWaystoneTier) &&
                                (ignoredCoordinates == null || !ignoredCoordinates.Contains(n.Coordinate)))
                    .ToList();
            }

            if (usable.Count == 0)
                return null;

            bool prioritizeDelirium = ForbiddenRitesSettings.Instance.PrioritizeDeliriumDecanterUnlock;

            // Filter out Pinnacle Citadels & Uber Pinnacle Boss arenas (MapUberBoss_* e.g. The Withered Willow),
            // while keeping all Atlas-point-granting Unique maps (Caer Tarth, Kingsmarch, Hilda's Campsite, etc.)
            var safeUsable = usable
                .Where(n => !IsPinnacleOrKeyedAtlasArea(n))
                .ToList();
            if (safeUsable.Count > 0)
                usable = safeUsable;

            Vector2i anchorCoord = Vector2i.Zero;
            try
            {
                anchorCoord = LokiPoe.InGameState.AtlasUi.CurrenctAtlasNodeCoordinates;
            }
            catch { }

            Vector2i? nearestUncompletedTowerCoord = null;
            Vector2i? nearestDeliriumGoalCoord = null;
            Vector2i? nearestAtlasPointGoalCoord = null;
            try
            {
                var fullAtlas = (LokiPoe.InGameState.AtlasUi.AtlasNodes ?? allList);
                var uncompleted = fullAtlas.Where(n => n != null && !n.IsCompleted).ToList();

                var uncompletedTowers = uncompleted
                    .Where(n => n.IsTower)
                    .OrderBy(n => n.Coordinate.Distance(anchorCoord))
                    .ToList();
                if (uncompletedTowers.Count > 0)
                    nearestUncompletedTowerCoord = uncompletedTowers[0].Coordinate;

                var ancientGatewayGoal = uncompleted
                    .FirstOrDefault(n => (n.Area?.Id ?? string.Empty).Equals("MapUniqueReactor_02", StringComparison.OrdinalIgnoreCase) ||
                                         (n.Area?.Name ?? string.Empty).Contains("Ancient Gateway", StringComparison.OrdinalIgnoreCase));

                var monolithGoal = ancientGatewayGoal ?? uncompleted
                    .FirstOrDefault(n => (n.Area?.Id ?? string.Empty).Equals("MapUberBoss_Monolith", StringComparison.OrdinalIgnoreCase) ||
                                         (n.Area?.Name ?? string.Empty).Contains("Burning Monolith", StringComparison.OrdinalIgnoreCase));

                var fortressGoal = monolithGoal ?? uncompleted
                    .Where(n => IsPrecursorFortressProgressionNode(n) && !IsPinnacleOrKeyedAtlasArea(n))
                    .OrderBy(n => n.Coordinate.Distance(anchorCoord))
                    .FirstOrDefault();

                var jadoGoal = fortressGoal ?? (effectiveCap >= 6
                    ? uncompleted
                        .Where(n => IsJadoAnomalyNode(n) && n.MinWaystoneTierRequired <= effectiveCap && !IsPinnacleOrKeyedAtlasArea(n))
                        .OrderBy(n => n.Coordinate.Distance(anchorCoord))
                        .FirstOrDefault()
                    : null);

                var atlasPointGoal = jadoGoal ?? uncompleted
                    .Where(n => (n.IsCorruptedNexus || n.ExtraAtlasPassiveGranted > 0 || n.IsUnique || IsHildaCampsiteNode(n)) &&
                                !IsPinnacleOrKeyedAtlasArea(n))
                    .OrderBy(n => (n.IsCorruptedNexus || n.ExtraAtlasPassiveGranted > 0 || IsHildaCampsiteNode(n)) ? 0 : 1)
                    .ThenBy(n => n.Coordinate.Distance(anchorCoord))
                    .FirstOrDefault();
                if (atlasPointGoal != null)
                    nearestAtlasPointGoalCoord = atlasPointGoal.Coordinate;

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

            // Respect layout blacklist (!IsBlacklisted), NEVER excluding Precursor Towers, Fortress/Gateway nodes, Corrupted Nexus, Unique/Extra-Passive maps,
            // or a direct bridge node within 8 grid units of our Atlas-point / Fortress goal (e.g. Channel @ {11,21} next to Ancient Gateway @ {8,24}).
            var nonBlacklisted = usable
                .Where(n => n.IsTower || IsPrecursorFortressProgressionNode(n) || n.IsCorruptedNexus ||
                            n.ExtraAtlasPassiveGranted > 0 || n.IsUnique ||
                            (nearestAtlasPointGoalCoord.HasValue && n.Coordinate.Distance(nearestAtlasPointGoalCoord.Value) <= 8.0) ||
                            !Poe2LootTriageEngine.IsIgnoredEndgameAtlasNode(n.Area?.Name))
                .ToList();
            if (nonBlacklisted.Count > 0)
                usable = nonBlacklisted;

            return usable
                .OrderByDescending(n => ScoreLiveAtlasNode(n, anchorCoord, nearestUncompletedTowerCoord, prioritizeTowerPath, nearestDeliriumGoalCoord, nearestAtlasPointGoalCoord))
                .ThenBy(n => n.Coordinate.Distance(anchorCoord))
                .FirstOrDefault();
        }
    }
}
