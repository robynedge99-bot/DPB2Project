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
    public static class Poe2RadarLandmarkScanner
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();
        public const int TileGridCells = 23;

        public enum LandmarkCategory
        {
            QuestOrBossBonus,
            ForwardExit,
            OptionalOrSide,
            BackwardOrIgnored
        }

        public sealed class DiscoveredLandmark
        {
            public string AreaCode { get; set; } = string.Empty;
            public string Label { get; set; } = string.Empty;
            public string TilePath { get; set; } = string.Empty;
            public LandmarkCategory Category { get; set; }
            public Vector2i RawGridCenter { get; set; }
            public Vector2i WalkablePosition { get; set; }
            public int TileCount { get; set; }
        }

        private static Dictionary<string, Dictionary<string, string>> _landmarksByArea;
        private static readonly object _loadLock = new object();

        // Built-in fallback landmarks for Act 1-2 in case CustomLandmarks.json is not on disk
        private static readonly Dictionary<string, Dictionary<string, string>> BuiltInFallbackLandmarks =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["G1_2"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Metadata/Terrain/Woods/Slash/HagWitchArena_01.tdt"] = "Beira of the Rotten (10% Cold Res)",
                    ["Metadata/Terrain/Woods/Slash/HagWitchArena_02.tdt"] = "Beira of the Rotten (10% Cold Res)",
                    ["Metadata/Terrain/Woods/Slash/HagWitchArena_03.tdt"] = "Beira of the Rotten (10% Cold Res)",
                    ["Metadata/Terrain/Woods/AreaTransitions/Clearfell_OldForest_Transition_01.tdt"] = "The Grelwood",
                    ["Metadata/Terrain/Woods/AreaTransitions/FallenTreeSlash_in.tdt"] = "Mud Burrow",
                    ["Metadata/Terrain/Woods/AreaTransitions/FallenTreeWoods_in.tdt"] = "Mud Burrow"
                },
                ["G1_3"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Metadata/Terrain/Woods/Mudburrow/Path/path_St_Spawner_v02_01.tdt"] = "To Devourer"
                },
                ["G1_4"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Metadata/Terrain/Woods/GrimTangle/areatransitions/GrimtangleTransitionDown_02.tdt"] = "The Corpse Tree (waypoint)",
                    ["Metadata/Terrain/Woods/OldForestWoods/Feature/PlantBoss_01.tdt"] = "The Moving Bramble (Skill Gem Level 2)",
                    ["Metadata/Terrain/Woods/OldForestWoods/Feature/BurnTheWitch_01.tdt"] = "Areagne's Hut (Support Gem Level 1 and Flasks)",
                    ["Metadata/Terrain/Woods/AreaTransitions/OldForestToGrimTangle_02_metatile.tdt"] = "The Grim Tangle",
                    ["Metadata/Terrain/Woods/AreaTransitions/redvale_transition_02_oldforest.tdt"] = "The Red Vale",
                    ["Metadata/Terrain/Woods/AreaTransitions/OldForest_Clearfell_transition_01.tdt"] = "Clearfell"
                },
                ["G1_6"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Metadata/Terrain/Woods/GrimTangle/feature/BossArena_01.tdt"] = "Den of the Druid (Support Gem Level 1)",
                    ["Metadata/Terrain/Woods/GrimTangle/areatransitions/GrimtangleTransitionUp_02.tdt"] = "Cemetery of the Eternals",
                    ["Metadata/Terrain/Woods/GrimTangle/areatransitions/IntroArea.tdt"] = "The Grelwood"
                },
                ["G1_11"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Metadata/Terrain/Woods/AreaTransitions/CanopyRoadTransition_01.tdt"] = "Freythorn",
                    ["Metadata/Terrain/Woods/Features_Cairns/CairnBrecon.tdt"] = "Crowbell Start (+2 Passive)",
                    ["Metadata/Terrain/Woods/Features_Cairns/DolmenDeAzutan_03.tdt"] = "Crowbell Arena (+2 Passive)",
                    ["Metadata/Terrain/Woods/HuntingGrounds/RitualClearing01.tdt"] = "Ritual Site (Level 4 Skill Gem)",
                    ["Metadata/Terrain/Woods/Features_Cairns/GrassHole_01.tdt"] = "Dryadic Ritual (Support gem)",
                    ["Metadata/Terrain/Woods/AreaTransitions/Bramble_Cnr_transition_01.tdt"] = "Ogham Farmlands Or Deadend",
                    ["Metadata/Terrain/Woods/AreaTransitions/CliffRoad_Cnr_transition_01.tdt"] = "Cemetery of the Eternals"
                },
                ["G1_12"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Metadata/Terrain/Woods/Canopy/Features/CanopyArena.tdt"] = "The King in the Mists (30 Spirit + Spirit Gem Level 4)",
                    ["Metadata/Terrain/Woods/Canopy/Features/CanopySpireTransition_01.tdt"] = "Hunting Grounds"
                },
                ["G1_13_1"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Metadata/Terrain/Woods/Village/RoadFields/Feature/YurtUna_01.tdt"] = "Una's Lute (+2 Passive)",
                    ["Metadata/Terrain/Woods/Village/RoadFields/Bosstile_01.tdt"] = "Crop Circle (Skill Gem Level 4)",
                    ["Metadata/Terrain/Woods/Village/RoadFields/Feature/RoadVillage_Areatransition.tdt"] = "Ogham Village"
                },
                ["G1_13_2"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Metadata/Terrain/Woods/Village/Huts/VillageArena_02.tdt"] = "Executioner's Block",
                    ["Metadata/Terrain/Woods/Village/Blacksmith_Large.tdt"] = "Renly's Tools (Salvaging Bench)",
                    ["Metadata/Terrain/Woods/Village/RoadFields/Feature/RoadVillage_Areatransition_village_side.tdt"] = "Ogham Farmlands"
                },
                ["G1_15"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Metadata/Terrain/Woods/Manor/Features/Chapel_boss_01.tdt"] = "Candlemass (+20 Max Life)",
                    ["Metadata/Terrain/Woods/Manor/Interior/Features/ThickWall_StairsDown_Cc_01.tdt"] = "Stairs Down",
                    ["Metadata/Terrain/Woods/Manor/Features/ArenaTop_01.tdt"] = "Throne of the Wolf"
                }
            };

        public static IReadOnlyDictionary<string, Dictionary<string, string>> EnsureLoaded()
        {
            if (_landmarksByArea != null)
                return _landmarksByArea;

            lock (_loadLock)
            {
                if (_landmarksByArea != null)
                    return _landmarksByArea;

                var map = new Dictionary<string, Dictionary<string, string>>(BuiltInFallbackLandmarks, StringComparer.OrdinalIgnoreCase);

                string baseDir = AppDomain.CurrentDomain.BaseDirectory ?? string.Empty;
                string[] candidatePaths =
                {
                    Path.Combine(baseDir, "Plugins", "ForbiddenRitesBot", "CustomLandmarks.json"),
                    Path.Combine(baseDir, "CustomLandmarks.json"),
                    WorkspacePathResolver.CombineWorkspace("evidence", "poe2radar", "CustomLandmarks.json"),
                    WorkspacePathResolver.CombineWorkspace("DPB2_Live", "Plugins", "ForbiddenRitesBot", "CustomLandmarks.json"),
                    WorkspacePathResolver.CombineWorkspace("ForbiddenRitesSuite", "ForbiddenRitesBot", "CustomLandmarks.json")
                };

                foreach (string candidate in candidatePaths)
                {
                    try
                    {
                        if (string.IsNullOrWhiteSpace(candidate) || !File.Exists(candidate))
                            continue;

                        using var doc = JsonDocument.Parse(File.ReadAllText(candidate));
                        foreach (var areaProp in doc.RootElement.EnumerateObject())
                        {
                            string areaCode = areaProp.Name;
                            if (!map.TryGetValue(areaCode, out var tiles))
                            {
                                tiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                                map[areaCode] = tiles;
                            }

                            foreach (var tileProp in areaProp.Value.EnumerateObject())
                            {
                                string cleanPath = NormalizeTilePath(tileProp.Name);
                                if (!string.IsNullOrEmpty(cleanPath))
                                    tiles[cleanPath] = tileProp.Value.GetString() ?? tileProp.Name;
                            }
                        }

                        Log.InfoFormat("[Poe2RadarLandmarkScanner] Loaded CustomLandmarks.json ({0} area buckets) from '{1}'.",
                            map.Count, candidate);
                        break;
                    }
                    catch (Exception ex)
                    {
                        Log.WarnFormat("[Poe2RadarLandmarkScanner] Failed loading '{0}': {1}", candidate, ex.Message);
                    }
                }

                _landmarksByArea = map;
                return _landmarksByArea;
            }
        }

        public static string NormalizeTilePath(string rawPath)
        {
            if (string.IsNullOrWhiteSpace(rawPath))
                return string.Empty;

            int colonIdx = rawPath.IndexOf(':');
            string clean = colonIdx >= 0 ? rawPath.Substring(0, colonIdx) : rawPath;
            return clean.Replace(".tdtx", ".tdt", StringComparison.OrdinalIgnoreCase).Trim();
        }

        public static string TryMatchLandmark(string areaCode, string tilePath)
        {
            if (string.IsNullOrWhiteSpace(tilePath))
                return null;

            string normalized = NormalizeTilePath(tilePath);
            var data = EnsureLoaded();

            if (!string.IsNullOrWhiteSpace(areaCode))
            {
                // P0.5: Expand a/b area-code variants (e.g. G4_11_1a <-> G4_11_1b, G4_8a <-> G4_8b) so Ngakanu & Arastas always match CustomLandmarks.json
                var candidateCodes = new List<string> { areaCode };
                void AddCode(string c)
                {
                    if (!string.IsNullOrWhiteSpace(c) && !candidateCodes.Contains(c, StringComparer.OrdinalIgnoreCase))
                        candidateCodes.Add(c);
                }

                string trimmedCode = areaCode.Trim();
                if (trimmedCode.EndsWith("a", StringComparison.OrdinalIgnoreCase) ||
                    trimmedCode.EndsWith("b", StringComparison.OrdinalIgnoreCase))
                {
                    string stem = trimmedCode.Substring(0, trimmedCode.Length - 1);
                    char altSuffix = char.ToLowerInvariant(trimmedCode[trimmedCode.Length - 1]) == 'a' ? 'b' : 'a';
                    AddCode(stem + altSuffix);
                    AddCode(stem);
                }
                else
                {
                    AddCode(trimmedCode + "a");
                    AddCode(trimmedCode + "b");
                }
                AddCode(trimmedCode + "_1");
                AddCode(trimmedCode + "_2");
                AddCode(trimmedCode + "_1a");
                AddCode(trimmedCode + "_1b");

                foreach (string code in candidateCodes)
                {
                    if (data.TryGetValue(code, out var areaMap))
                    {
                        foreach (var kvp in areaMap)
                        {
                            if (normalized.Contains(kvp.Key, StringComparison.OrdinalIgnoreCase))
                                return kvp.Value;
                        }
                    }
                }
            }

            if (data.TryGetValue("*", out var globalMap))
            {
                foreach (var kvp in globalMap)
                {
                    if (normalized.Contains(kvp.Key, StringComparison.OrdinalIgnoreCase))
                        return kvp.Value;
                }
            }

            return null;
        }

        public static LandmarkCategory ClassifyLandmark(string areaCode, string label)
        {
            if (string.IsNullOrWhiteSpace(label))
                return LandmarkCategory.OptionalOrSide;

            string code = (areaCode ?? string.Empty).Trim();

            if (label.Equals("Act56ForwardExit", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.ForwardExit;

            if (label.Equals("MapBossArena", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.QuestOrBossBonus;

            // 1. Exact area-specific overrides before generic rules
            if (code.Equals("G1_1", StringComparison.OrdinalIgnoreCase) &&
                label.Contains("Clearfell", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.ForwardExit;

            if (code.Equals("G3_1", StringComparison.OrdinalIgnoreCase) &&
                (label.Contains("Ziggurat", StringComparison.OrdinalIgnoreCase) || label.Contains("Encampment", StringComparison.OrdinalIgnoreCase)))
                return LandmarkCategory.ForwardExit;

            if (code.Equals("G3_6_2", StringComparison.OrdinalIgnoreCase) &&
                label.Contains("Corruption Altar", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.OptionalOrSide;

            if (code.Equals("G3_2_2", StringComparison.OrdinalIgnoreCase) &&
                label.Contains("Canal Mechanism", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.QuestOrBossBonus;

            if (code.Equals("G4_2_1", StringComparison.OrdinalIgnoreCase) &&
                label.Contains("Arena - Orb of Alchemy", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.OptionalOrSide;

            if (code.Equals("G1_11", StringComparison.OrdinalIgnoreCase) &&
                label.Contains("Ogham Farmlands Or Deadend", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.OptionalOrSide;

            // 2. Explicit Backward / Ignored exits, vendors, wrong-way stairs, and non-exit props
            if (label.Equals("Entrance", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Saitwaste Entrance", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Troubled Camp", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("vendor", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Soul Ferryman", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Cauldron Keeper", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Medicine lady", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Canal Mechanism", StringComparison.OrdinalIgnoreCase) ||
                label.Equals("Waypoint", StringComparison.OrdinalIgnoreCase) ||
                label.Equals("Transition", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Stair Place", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Kalguur town", StringComparison.OrdinalIgnoreCase) ||
                label.Equals("Boat", StringComparison.OrdinalIgnoreCase) ||
                label.Equals("Crystal", StringComparison.OrdinalIgnoreCase) ||
                label.Equals("Lever", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Unknown 2", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Smallalley", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Lowerledge", StringComparison.OrdinalIgnoreCase) ||
                (code.Equals("G3_14", StringComparison.OrdinalIgnoreCase) && label.Equals("Town", StringComparison.OrdinalIgnoreCase)) ||
                label.Contains("Encampment", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Caravan", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Ziggurat", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Kingsmarch", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Khari Bazaar", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Refuge", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Deadend", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Dead End", StringComparison.OrdinalIgnoreCase))
            {
                return LandmarkCategory.BackwardOrIgnored;
            }

            // Act 1 backward / non-forward transitions
            if (code.Equals("G1_4", StringComparison.OrdinalIgnoreCase) && label.Contains("Clearfell", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G1_6", StringComparison.OrdinalIgnoreCase) && label.Contains("Grelwood", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G1_7", StringComparison.OrdinalIgnoreCase))
            {
                if (label.Contains("Grim Tangle", StringComparison.OrdinalIgnoreCase))
                    return LandmarkCategory.BackwardOrIgnored;

                Poe2CampaignSpeedrunRouter.GetCemeteryProgressionStage(
                    out bool needMausoleum, out bool needTomb, out bool readyForMemorialGate);
                if (label.Contains("Mausoleum", StringComparison.OrdinalIgnoreCase) ||
                    label.Contains("Praetor", StringComparison.OrdinalIgnoreCase))
                {
                    return needMausoleum ? LandmarkCategory.ForwardExit : LandmarkCategory.BackwardOrIgnored;
                }
                if (label.Contains("Tomb", StringComparison.OrdinalIgnoreCase) ||
                    label.Contains("Consort", StringComparison.OrdinalIgnoreCase))
                {
                    return (!needMausoleum && needTomb) ? LandmarkCategory.ForwardExit : LandmarkCategory.BackwardOrIgnored;
                }
                if (label.Contains("Hunting Grounds", StringComparison.OrdinalIgnoreCase) ||
                    label.Contains("Arena", StringComparison.OrdinalIgnoreCase) ||
                    label.Contains("Memorial", StringComparison.OrdinalIgnoreCase))
                {
                    return readyForMemorialGate ? LandmarkCategory.ForwardExit : LandmarkCategory.OptionalOrSide;
                }
            }

            if (label.Contains("Voltaxic", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("No loot", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("No reward", StringComparison.OrdinalIgnoreCase))
            {
                return LandmarkCategory.OptionalOrSide;
            }
            if (code.Equals("G1_11", StringComparison.OrdinalIgnoreCase) &&
                (label.Contains("Grim Tangle", StringComparison.OrdinalIgnoreCase) || label.Contains("Cemetery", StringComparison.OrdinalIgnoreCase)))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G1_12", StringComparison.OrdinalIgnoreCase) && label.Contains("Hunting Grounds", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G1_13_1", StringComparison.OrdinalIgnoreCase) && label.Contains("Hunting Grounds", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G1_13_2", StringComparison.OrdinalIgnoreCase) && label.Contains("Ogham Farmlands", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G1_14", StringComparison.OrdinalIgnoreCase) && label.Contains("Ogham Village", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G1_15", StringComparison.OrdinalIgnoreCase) &&
                (label.Contains("Manor Ramparts", StringComparison.OrdinalIgnoreCase) || label.Contains("Stairs Up", StringComparison.OrdinalIgnoreCase)))
                return LandmarkCategory.BackwardOrIgnored;

            // Act 2 backward transitions
            if (code.Equals("G2_2", StringComparison.OrdinalIgnoreCase) && label.Contains("Vastiri Outskirts", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G2_3", StringComparison.OrdinalIgnoreCase) && label.Contains("Traitor's Passage", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G2_4_1", StringComparison.OrdinalIgnoreCase) && label.Contains("Halani Gates", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G2_4_2", StringComparison.OrdinalIgnoreCase) && label.Equals("Keth", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G2_4_3", StringComparison.OrdinalIgnoreCase) &&
                (label.Contains("Buried Shrines", StringComparison.OrdinalIgnoreCase) || label.Contains("Lost City", StringComparison.OrdinalIgnoreCase)))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G2_5_1", StringComparison.OrdinalIgnoreCase) &&
                (label.Contains("Halani Gates", StringComparison.OrdinalIgnoreCase) || label.Contains("Traitor's Passage", StringComparison.OrdinalIgnoreCase)))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G2_5_2", StringComparison.OrdinalIgnoreCase) && label.Contains("Mastodon", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G2_6", StringComparison.OrdinalIgnoreCase) && label.Contains("Mastodon", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G2_7", StringComparison.OrdinalIgnoreCase) && label.Contains("Valley of the Titans", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G2_8", StringComparison.OrdinalIgnoreCase) &&
                (label.Contains("Valley of the Titans", StringComparison.OrdinalIgnoreCase) || label.Contains("Titan Grotto", StringComparison.OrdinalIgnoreCase)))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G2_9_1", StringComparison.OrdinalIgnoreCase) && label.Equals("Deshar", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G2_9_2", StringComparison.OrdinalIgnoreCase) && label.Contains("Path of Mourning", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G2_10_1", StringComparison.OrdinalIgnoreCase) && label.Contains("Vastiri Outskirts", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G2_10_2", StringComparison.OrdinalIgnoreCase) && label.Contains("Mawdun Quarry", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;

            // Act 3 backward / wrong-way transitions
            if (code.Equals("G3_2_1", StringComparison.OrdinalIgnoreCase) && label.Contains("Jungle Ruins", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G3_3", StringComparison.OrdinalIgnoreCase) && label.Contains("Sandswept Marsh", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G3_4", StringComparison.OrdinalIgnoreCase) && label.Contains("Jungle Ruins", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G3_5", StringComparison.OrdinalIgnoreCase) && label.Contains("Infested Barrens", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G3_6_1", StringComparison.OrdinalIgnoreCase) && label.Contains("Chimeral Wetlands", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G3_6_2", StringComparison.OrdinalIgnoreCase) && label.Contains("Machinarium", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G3_7", StringComparison.OrdinalIgnoreCase) &&
                (label.Contains("Infested Barrens", StringComparison.OrdinalIgnoreCase) || label.Contains("Matlan Waterways", StringComparison.OrdinalIgnoreCase)))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G3_8", StringComparison.OrdinalIgnoreCase) &&
                (label.Contains("Matlan Waterways", StringComparison.OrdinalIgnoreCase) || label.Contains("Azak Bog", StringComparison.OrdinalIgnoreCase)))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G3_8", StringComparison.OrdinalIgnoreCase) && label.Contains("Apex of Filth", StringComparison.OrdinalIgnoreCase))
            {
                bool hasIdol = LokiPoe.InstanceInfo.GetPlayerInventoryItemsBySlot(InventorySlot.Main)
                    .Any(i => i != null && i.IsValid && !string.IsNullOrEmpty(i.Name) && i.Name.Contains("Temple Door Idol", StringComparison.OrdinalIgnoreCase));
                bool g311Done = LokiPoe.InstanceInfo.AvailableWaypoints?.Values.Any(w => w != null && w.Id != null && w.Id.Equals("G3_11", StringComparison.OrdinalIgnoreCase)) == true;
                if (hasIdol || g311Done)
                    return LandmarkCategory.BackwardOrIgnored;
            }
            if (code.Equals("G3_9", StringComparison.OrdinalIgnoreCase) && label.Contains("Drowned City", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G3_11", StringComparison.OrdinalIgnoreCase) && label.Contains("Drowned City", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G3_12", StringComparison.OrdinalIgnoreCase) && label.Contains("Stairs Down", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G3_14", StringComparison.OrdinalIgnoreCase) && label.Contains("Temple of Kopec", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G3_16", StringComparison.OrdinalIgnoreCase) && label.Contains("Utzaal", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G3_17", StringComparison.OrdinalIgnoreCase) && label.Contains("Aggorat", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;

            // Act 4 backward transitions
            if (code.Equals("G4_1_2", StringComparison.OrdinalIgnoreCase) && label.Contains("Isle of Kin", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G4_2_2", StringComparison.OrdinalIgnoreCase) && label.Contains("Kedge Bay", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G4_3_2", StringComparison.OrdinalIgnoreCase) && label.Contains("Whakapanu", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G4_4_2", StringComparison.OrdinalIgnoreCase) && label.Contains("Eye of Hinekora", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G4_4_3", StringComparison.OrdinalIgnoreCase) && label.Contains("Halls of the Dead", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G4_5_2", StringComparison.OrdinalIgnoreCase) && label.Contains("Abandoned Prison", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G4_10", StringComparison.OrdinalIgnoreCase) && label.Contains("Arastas", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if ((code.Equals("G4_11_1b", StringComparison.OrdinalIgnoreCase) || code.Equals("G4_11_1a", StringComparison.OrdinalIgnoreCase)) &&
                (label.Contains("Plunder's Point", StringComparison.OrdinalIgnoreCase) || label.Contains("Arastas", StringComparison.OrdinalIgnoreCase)))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G4_11_2", StringComparison.OrdinalIgnoreCase) && label.Contains("Ngakanu", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("G4_13", StringComparison.OrdinalIgnoreCase) && label.Contains("Spire of Despair", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;

            // Interludes 1-3 backward transitions
            if (code.Equals("P1_3", StringComparison.OrdinalIgnoreCase) && label.Contains("Farmlands", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("P1_4", StringComparison.OrdinalIgnoreCase) && label.Contains("Blackwood", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("P1_5", StringComparison.OrdinalIgnoreCase) && label.Equals("Holten", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("P1_6", StringComparison.OrdinalIgnoreCase) &&
                (label.Equals("Holten", StringComparison.OrdinalIgnoreCase) || label.Contains("Wolvenhold", StringComparison.OrdinalIgnoreCase)))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("P2_2", StringComparison.OrdinalIgnoreCase) && label.Contains("Khari Crossing", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("P2_3", StringComparison.OrdinalIgnoreCase) && label.Contains("Pools of Khatal", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("P2_4", StringComparison.OrdinalIgnoreCase) && label.Contains("Galai Gates", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("P2_5", StringComparison.OrdinalIgnoreCase) &&
                (label.Contains("Khari Crossing", StringComparison.OrdinalIgnoreCase) || label.Contains("Pools of Khatal", StringComparison.OrdinalIgnoreCase)))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("P2_6", StringComparison.OrdinalIgnoreCase) && label.Contains("Galai Gates", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("P2_7", StringComparison.OrdinalIgnoreCase) && label.Equals("Qimah", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("P3_1", StringComparison.OrdinalIgnoreCase) && label.Contains("Glade", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("P3_2", StringComparison.OrdinalIgnoreCase) && label.Contains("Ashen Forest", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("P3_3", StringComparison.OrdinalIgnoreCase) && label.Contains("Kriar Village", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("P3_4", StringComparison.OrdinalIgnoreCase) && label.Contains("Glacial Tarn", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("P3_5", StringComparison.OrdinalIgnoreCase) && label.Contains("Glacial Tarn", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("P3_6", StringComparison.OrdinalIgnoreCase) && label.Contains("Kriar Peaks", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;
            if (code.Equals("P3_7", StringComparison.OrdinalIgnoreCase) && label.Contains("Etched Ravine", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.BackwardOrIgnored;

            // 3. Explicit Optional / Side zones
            if (code.Equals("G1_2", StringComparison.OrdinalIgnoreCase) && label.Contains("Mud Burrow", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.OptionalOrSide;
            if (code.Equals("G1_12", StringComparison.OrdinalIgnoreCase) && label.Contains("Freythorn", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.OptionalOrSide;
            if (code.Equals("G3_2_1", StringComparison.OrdinalIgnoreCase) && label.Contains("Larva Hollow", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.OptionalOrSide;
            if (code.Equals("G3_5", StringComparison.OrdinalIgnoreCase) && label.Contains("Temple of Chaos", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.OptionalOrSide;
            if (code.Equals("G3_8", StringComparison.OrdinalIgnoreCase) && label.Contains("Molten Vault", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.OptionalOrSide;
            if (code.Equals("G4_1_1", StringComparison.OrdinalIgnoreCase) && label.Contains("Abandoned Prison", StringComparison.OrdinalIgnoreCase))
                return LandmarkCategory.OptionalOrSide;

            // 4. Explicit (areaCode, label) ForwardExit allowlist across Act 1-4 & Interludes 1-3
            // Evaluated BEFORE generic QuestOrBossBonus substrings (e.g., "Shrine", "Arena", "Keth")
            bool isAllowedForwardExit =
                // Act 1
                (code.Equals("G1_1", StringComparison.OrdinalIgnoreCase) && label.Contains("Clearfell", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G1_2", StringComparison.OrdinalIgnoreCase) && label.Contains("Grelwood", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G1_4", StringComparison.OrdinalIgnoreCase) && (label.Contains("Grim Tangle", StringComparison.OrdinalIgnoreCase) || label.Contains("Red Vale", StringComparison.OrdinalIgnoreCase))) ||
                (code.Equals("G1_5", StringComparison.OrdinalIgnoreCase) && label.Contains("Grelwood", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G1_6", StringComparison.OrdinalIgnoreCase) && label.Contains("Cemetery", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G1_7", StringComparison.OrdinalIgnoreCase) && label.Contains("Hunting Grounds", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G1_8", StringComparison.OrdinalIgnoreCase) && label.Contains("Cemetery", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G1_9", StringComparison.OrdinalIgnoreCase) && label.Contains("Cemetery", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G1_11", StringComparison.OrdinalIgnoreCase) && label.Contains("Ogham Farmlands", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G1_12", StringComparison.OrdinalIgnoreCase) && label.Contains("Ogham Village", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G1_13_1", StringComparison.OrdinalIgnoreCase) && label.Contains("Ogham Village", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G1_13_2", StringComparison.OrdinalIgnoreCase) && label.Contains("Manor Ramparts", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G1_14", StringComparison.OrdinalIgnoreCase) && (label.Contains("Oghams Manor", StringComparison.OrdinalIgnoreCase) || label.Contains("Ogham Manor", StringComparison.OrdinalIgnoreCase))) ||
                (code.Equals("G1_15", StringComparison.OrdinalIgnoreCase) && label.Contains("Stairs Down", StringComparison.OrdinalIgnoreCase)) ||

                // Act 2
                (code.Equals("G2_1", StringComparison.OrdinalIgnoreCase) && (label.Contains("Mawdun", StringComparison.OrdinalIgnoreCase) || label.Contains("Quarry", StringComparison.OrdinalIgnoreCase))) ||
                (code.Equals("G2_2", StringComparison.OrdinalIgnoreCase) && label.Contains("Halani Gates", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G2_4_1", StringComparison.OrdinalIgnoreCase) && label.Contains("Lost City", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G2_4_2", StringComparison.OrdinalIgnoreCase) && label.Contains("Buried Shrines", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G2_5_1", StringComparison.OrdinalIgnoreCase) && label.Contains("Bone Pits", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G2_5_2", StringComparison.OrdinalIgnoreCase) && label.Contains("Keth", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G2_6", StringComparison.OrdinalIgnoreCase) && label.Contains("Titan Grotto", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G2_8", StringComparison.OrdinalIgnoreCase) && label.Contains("Path of Mourning", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G2_9_1", StringComparison.OrdinalIgnoreCase) && label.Contains("Spires of Deshar", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G2_10_1", StringComparison.OrdinalIgnoreCase) && label.Contains("Mawdun Mine", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G2_12_1", StringComparison.OrdinalIgnoreCase) && label.Contains("Dreadnought Vanguard", StringComparison.OrdinalIgnoreCase)) ||

                // Act 3
                (code.Equals("G3_2_1", StringComparison.OrdinalIgnoreCase) && (
                    label.Contains("Matlan Waterways", StringComparison.OrdinalIgnoreCase) ||
                    (label.Contains("Azak Bog", StringComparison.OrdinalIgnoreCase) && !string.Equals(Poe2CampaignSpeedrunRouter.GetCurrentSpeedrunTarget()?.AreaId, "G3_2_2", StringComparison.OrdinalIgnoreCase)) ||
                    (label.Contains("Chimeral Wetlands", StringComparison.OrdinalIgnoreCase) &&
                     !string.Equals(Poe2CampaignSpeedrunRouter.GetCurrentSpeedrunTarget()?.AreaId, "G3_2_2", StringComparison.OrdinalIgnoreCase) &&
                     !string.Equals(Poe2CampaignSpeedrunRouter.GetCurrentSpeedrunTarget()?.AreaId, "G3_4", StringComparison.OrdinalIgnoreCase)))) ||
                (code.Equals("G3_2_2", StringComparison.OrdinalIgnoreCase) && (
                    label.Contains("Drowned City", StringComparison.OrdinalIgnoreCase) ||
                    (label.Contains("Azak Bog", StringComparison.OrdinalIgnoreCase) &&
                     string.Equals(Poe2CampaignSpeedrunRouter.GetCurrentSpeedrunTarget()?.AreaId, "G3_7", StringComparison.OrdinalIgnoreCase)))) ||
                (code.Equals("G3_3", StringComparison.OrdinalIgnoreCase) && (label.Contains("Infested Barrens", StringComparison.OrdinalIgnoreCase) || label.Contains("Venom Crypts", StringComparison.OrdinalIgnoreCase))) ||
                (code.Equals("G3_5", StringComparison.OrdinalIgnoreCase) && (label.Contains("Jiquani's Machinarium", StringComparison.OrdinalIgnoreCase) || label.Contains("Machinarium", StringComparison.OrdinalIgnoreCase))) ||
                (code.Equals("G3_6_1", StringComparison.OrdinalIgnoreCase) && (label.Contains("Jiquani's Sanctum", StringComparison.OrdinalIgnoreCase) || label.Contains("Sanctum", StringComparison.OrdinalIgnoreCase))) ||
                (code.Equals("G3_8", StringComparison.OrdinalIgnoreCase) && (label.Contains("Apex of Filth", StringComparison.OrdinalIgnoreCase) || label.Contains("Temple of Kopec", StringComparison.OrdinalIgnoreCase) || label.Contains("Large Gateway", StringComparison.OrdinalIgnoreCase))) ||
                (code.Equals("G3_12", StringComparison.OrdinalIgnoreCase) && label.Contains("Stairs Up", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G3_14", StringComparison.OrdinalIgnoreCase) && label.Contains("Aggorat", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G3_16", StringComparison.OrdinalIgnoreCase) && label.Contains("Black Chambers", StringComparison.OrdinalIgnoreCase)) ||

                // Act 4
                (code.Equals("G4_1_1", StringComparison.OrdinalIgnoreCase) && label.Contains("Volcanic Warrens", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G4_2_1", StringComparison.OrdinalIgnoreCase) && label.Contains("Journey's end", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G4_3_1", StringComparison.OrdinalIgnoreCase) && label.Contains("Singing Caverns", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G4_4_1", StringComparison.OrdinalIgnoreCase) && (label.Contains("Hall of the dead", StringComparison.OrdinalIgnoreCase) || label.Contains("Halls of the Dead", StringComparison.OrdinalIgnoreCase))) ||
                (code.Equals("G4_4_2", StringComparison.OrdinalIgnoreCase) && label.Contains("Trial of the Ancestors", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G4_5_1", StringComparison.OrdinalIgnoreCase) && (label.Contains("Dungeon entrance down", StringComparison.OrdinalIgnoreCase) || label.Contains("Solitary Confinement", StringComparison.OrdinalIgnoreCase))) ||
                ((code.Equals("G4_8a", StringComparison.OrdinalIgnoreCase) || code.Equals("G4_8b", StringComparison.OrdinalIgnoreCase)) && label.Contains("Excavation", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G4_11_1a", StringComparison.OrdinalIgnoreCase) && (label.Contains("Ngakanu", StringComparison.OrdinalIgnoreCase) || label.Contains("Heart of the Tribe", StringComparison.OrdinalIgnoreCase))) ||
                (code.Equals("G4_11_1b", StringComparison.OrdinalIgnoreCase) && label.Contains("Heart of the Tribe", StringComparison.OrdinalIgnoreCase)) ||

                // Interlude 1-3
                (code.Equals("P1_1", StringComparison.OrdinalIgnoreCase) && (label.Contains("Stones of Serle", StringComparison.OrdinalIgnoreCase) || label.Contains("Forest 1 of 2", StringComparison.OrdinalIgnoreCase))) ||
                (code.Equals("P1_2", StringComparison.OrdinalIgnoreCase) && label.Contains("Farmlands", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("P1_3", StringComparison.OrdinalIgnoreCase) && label.Contains("Holten", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("P1_4", StringComparison.OrdinalIgnoreCase) && (label.Contains("Wolvenhold", StringComparison.OrdinalIgnoreCase) || label.Contains("Holten Estate", StringComparison.OrdinalIgnoreCase))) ||
                (code.Equals("P2_1", StringComparison.OrdinalIgnoreCase) && (label.Contains("Pools of Khatal", StringComparison.OrdinalIgnoreCase) || (label.Contains("Galai Gates", StringComparison.OrdinalIgnoreCase) && !string.Equals(Poe2CampaignSpeedrunRouter.GetCurrentSpeedrunTarget()?.AreaId, "P2_2", StringComparison.OrdinalIgnoreCase) && !string.Equals(Poe2CampaignSpeedrunRouter.GetCurrentSpeedrunTarget()?.AreaId, "P2_3", StringComparison.OrdinalIgnoreCase)))) ||
                (code.Equals("P2_2", StringComparison.OrdinalIgnoreCase) && (label.Equals("Exit", StringComparison.OrdinalIgnoreCase) || label.Contains("Sel Khari", StringComparison.OrdinalIgnoreCase))) ||
                (code.Equals("P2_5", StringComparison.OrdinalIgnoreCase) && (label.Contains("Gates end", StringComparison.OrdinalIgnoreCase) || label.Contains("Qimah", StringComparison.OrdinalIgnoreCase))) ||
                (code.Equals("P2_6", StringComparison.OrdinalIgnoreCase) && label.Contains("Qimah Reservoir", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("P3_1", StringComparison.OrdinalIgnoreCase) && label.Contains("Kriar Village", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("P3_2", StringComparison.OrdinalIgnoreCase) && label.Contains("Glacial Tarn", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("P3_3", StringComparison.OrdinalIgnoreCase) && (label.Contains("Howling Caves", StringComparison.OrdinalIgnoreCase) || (label.Contains("Kriar Peaks", StringComparison.OrdinalIgnoreCase) && !string.Equals(Poe2CampaignSpeedrunRouter.GetCurrentSpeedrunTarget()?.AreaId, "P3_4", StringComparison.OrdinalIgnoreCase)))) ||
                (code.Equals("P3_5", StringComparison.OrdinalIgnoreCase) && label.Contains("Ravine", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("P3_6", StringComparison.OrdinalIgnoreCase) && label.Contains("Cuachic Vault", StringComparison.OrdinalIgnoreCase)) ||
                // Act 5-6 forward transitions (from PoE2 1.0 campaign.csv)
                (code.Equals("G5_7", StringComparison.OrdinalIgnoreCase) && label.Contains("Hallowed Sanctum", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G5_8_1", StringComparison.OrdinalIgnoreCase) && label.Contains("Imperial Gardens", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G5_9", StringComparison.OrdinalIgnoreCase) && label.Contains("Estates", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G5_10", StringComparison.OrdinalIgnoreCase) && label.Contains("High Templar", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G5_11", StringComparison.OrdinalIgnoreCase) && label.Contains("Dining Hall", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G5_12", StringComparison.OrdinalIgnoreCase) && label.Contains("Cradle of the Nine", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G5_13", StringComparison.OrdinalIgnoreCase) && label.Contains("Grand Procession", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G5_14", StringComparison.OrdinalIgnoreCase) && label.Contains("Terraces", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G5_15", StringComparison.OrdinalIgnoreCase) && label.Contains("Oriath Square", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G6_1", StringComparison.OrdinalIgnoreCase) && (label.Contains("Trail of Worship", StringComparison.OrdinalIgnoreCase) || label.Contains("Red Realm", StringComparison.OrdinalIgnoreCase) || label.Contains("Jade Palace", StringComparison.OrdinalIgnoreCase) || label.Contains("Cathedral Heart", StringComparison.OrdinalIgnoreCase))) ||
                (code.Equals("G6_2", StringComparison.OrdinalIgnoreCase) && label.Contains("Dream Cocoon", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G6_3", StringComparison.OrdinalIgnoreCase) && label.Contains("Dream Cocoon", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G6_4", StringComparison.OrdinalIgnoreCase) && label.Contains("Dream Cocoon", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G6_5", StringComparison.OrdinalIgnoreCase) && label.Contains("Domain of Chaos", StringComparison.OrdinalIgnoreCase)) ||
                (code.Equals("G6_6_1", StringComparison.OrdinalIgnoreCase) && label.Contains("Nexus of Corruption", StringComparison.OrdinalIgnoreCase));

            if (isAllowedForwardExit)
                return LandmarkCategory.ForwardExit;

            // 5. Permanent character buffs, Skill/Support/Spirit Gem bosses, Altars, and Quest objectives
            if (label.Contains("Passive", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Spirit", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Res)", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Max Life", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Skill Gem", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Support Gem", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Support gem", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Boss", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Arena", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Altar", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Shrine", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Generator", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Ancient Seal", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Medallion", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Relic Altar", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Waterways Lever", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Deadly Nest", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Blackrib Pit", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Dais of Reckoning", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Munitions Bunker", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Infested Tower", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("The Faridun Throne", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Water Goddess", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Heart of Keth", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Vestibule", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Raiders Cliffs", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Mektul", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Goblin Arena", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Pay respects", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("3 Test Areas", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Quest -", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Flask buff", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Torbik", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Boss stairs", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Beacon", StringComparison.OrdinalIgnoreCase) ||
                (code.Equals("P2_1", StringComparison.OrdinalIgnoreCase) && label.Equals("Seal", StringComparison.OrdinalIgnoreCase)) ||
                (code.StartsWith("Map", StringComparison.OrdinalIgnoreCase) && label.Contains("Stairs", StringComparison.OrdinalIgnoreCase)) ||
                label.Contains("Beira", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Devourer", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Corpse Tree", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Areagne", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Moving Bramble", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Den of the Druid", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Crowbell", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("King in the Mists", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Una's Lute", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Renly's Tools", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Executioner", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Candlemass", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Throne of the Wolf", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Asinia", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("MausoleumBoss", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Ignagduk", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Forgotten Corpses", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Kabala", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Keth", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Sisters of Garukhan", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Djinn", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Xyclucian", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Silverfist", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Blackjaw", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Zicoatl", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Queen of Filth", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Viper Napuatzi", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Sacrificial Heart", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Dagger", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Soul Core", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Gourd", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Trial of", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Well of Passing", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Tawhoa", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Tasalio", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Blind Beast", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Yama", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Scourge", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Krutog", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Benedictus", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Vornas", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Siora", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Qimah Pillar", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Pillars", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Seven Waters", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Lythara", StringComparison.OrdinalIgnoreCase))
            {
                return LandmarkCategory.QuestOrBossBonus;
            }

            // 6. Never catch-all to ForwardExit â€” unknown/unlisted landmarks default to OptionalOrSide
            return LandmarkCategory.OptionalOrSide;
        }

        /// <summary>
        /// POE2Radar Poe2Live.ClusterTiles: Groups tile coordinates into connected clusters using Chebyshev distance <= gap.
        /// </summary>
        public static List<List<(int x, int y)>> ClusterTiles(List<(int x, int y)> cells, int gap = 2)
        {
            var clusters = new List<List<(int x, int y)>>();
            if (cells == null || cells.Count == 0)
                return clusters;

            var visited = new bool[cells.Count];
            for (int i = 0; i < cells.Count; i++)
            {
                if (visited[i]) continue;
                visited[i] = true;
                var cluster = new List<(int x, int y)> { cells[i] };
                var queue = new Queue<int>();
                queue.Enqueue(i);

                while (queue.Count > 0)
                {
                    var cur = cells[queue.Dequeue()];
                    for (int j = 0; j < cells.Count; j++)
                    {
                        if (visited[j]) continue;
                        if (Math.Abs(cells[j].x - cur.x) <= gap && Math.Abs(cells[j].y - cur.y) <= gap)
                        {
                            visited[j] = true;
                            cluster.Add(cells[j]);
                            queue.Enqueue(j);
                        }
                    }
                }
                clusters.Add(cluster);
            }
            return clusters;
        }

        /// <summary>
        /// Scans LokiPoe.TerrainData.TdtEntries and TgtEntries for full-map pre-exploration landmarks.
        /// </summary>
        public static List<DiscoveredLandmark> ScanCurrentZoneLandmarks(Vector2i entryOrigin)
        {
            var results = new List<DiscoveredLandmark>();
            if (!LokiPoe.IsInGame || LokiPoe.CurrentWorldArea == null)
                return results;

            string areaCode = LokiPoe.CurrentWorldArea.Id ?? string.Empty;
            var matchedCellsByLabel = new Dictionary<string, (string samplePath, List<(int x, int y)> cells)>(StringComparer.OrdinalIgnoreCase);

            void ScanEntryGrid(LokiPoe.TerrainDataEntry[,] grid)
            {
                if (grid == null) return;
                int cols = grid.GetLength(0);
                int rows = grid.GetLength(1);
                for (int tx = 0; tx < cols; tx++)
                {
                    for (int ty = 0; ty < rows; ty++)
                    {
                        var entry = grid[tx, ty];
                        if (entry == null) continue;

                        string path1 = entry.TgtName;
                        string path2 = entry.TgtDetail;

                        string label = TryMatchLandmark(areaCode, path1) ?? TryMatchLandmark(areaCode, path2);
                        if (label == null && LokiPoe.CurrentWorldArea.IsMap)
                        {
                            label = TryMatchEndgameMapTile(path1) ?? TryMatchEndgameMapTile(path2);
                        }
                        if (label == null && (areaCode.StartsWith("G5_", StringComparison.OrdinalIgnoreCase) ||
                                              areaCode.StartsWith("G6_", StringComparison.OrdinalIgnoreCase)))
                        {
                            label = TryMatchAct5Or6Tile(path1) ?? TryMatchAct5Or6Tile(path2);
                        }
                        string matchedPath = label != null ? (path1 ?? path2 ?? string.Empty) : null;

                        if (label != null)
                        {
                            if (!matchedCellsByLabel.TryGetValue(label, out var bucket))
                            {
                                bucket = (matchedPath, new List<(int x, int y)>());
                                matchedCellsByLabel[label] = bucket;
                            }
                            bucket.cells.Add((tx, ty));
                        }
                    }
                }
            }

            try { ScanEntryGrid(LokiPoe.TerrainData.TdtEntries); } catch { }
            try { ScanEntryGrid(LokiPoe.TerrainData.TgtEntries); } catch { }

            foreach (var kvp in matchedCellsByLabel)
            {
                string label = kvp.Key;
                string samplePath = kvp.Value.samplePath;
                var cells = kvp.Value.cells;
                var category = ClassifyLandmark(areaCode, label);
                if (category == LandmarkCategory.BackwardOrIgnored)
                    continue;

                var clusters = ClusterTiles(cells, gap: 2);
                foreach (var cluster in clusters)
                {
                    int avgGridX = (int)Math.Round(cluster.Average(c => c.x) * TileGridCells);
                    int avgGridY = (int)Math.Round(cluster.Average(c => c.y) * TileGridCells);
                    Vector2i rawCenter = new Vector2i(avgGridX, avgGridY);

                    // Ignore any landmark right at the spawn entrance (<= 65 units) unless it's a quest boss
                    if (category != LandmarkCategory.QuestOrBossBonus &&
                        entryOrigin != Vector2i.Zero &&
                        rawCenter.Distance(entryOrigin) <= 65)
                    {
                        continue;
                    }

                    Vector2i walkable = rawCenter;
                    try
                    {
                        Vector2i snapped = ExilePather.FastWalkablePositionFor(rawCenter, 36, true);
                        if (snapped == Vector2i.Zero)
                            snapped = ExilePather.FastWalkablePositionFor(rawCenter, 110, true);
                        if (snapped == Vector2i.Zero)
                            snapped = ExilePather.FastWalkablePositionFor(rawCenter, 180, true);
                        if (snapped != Vector2i.Zero)
                            walkable = snapped;
                    }
                    catch { }

                    if (results.All(r => r.WalkablePosition.Distance(walkable) > 35 || !r.Label.Equals(label, StringComparison.OrdinalIgnoreCase)))
                    {
                        results.Add(new DiscoveredLandmark
                        {
                            AreaCode = areaCode,
                            Label = label,
                            TilePath = samplePath,
                            Category = category,
                            RawGridCenter = rawCenter,
                            WalkablePosition = walkable,
                            TileCount = cluster.Count
                        });
                    }
                }
            }

            return results;
        }

        public static string TryMatchEndgameMapTile(string rawPath)
        {
            if (string.IsNullOrWhiteSpace(rawPath))
                return null;

            string norm = NormalizeTilePath(rawPath);
            if (norm.Contains("Bossroom", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("BossArena", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("Boss_Arena", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("BossEncounter", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("MapBoss", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("_Boss.tdt", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("boss_room_", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("_boss_01.tdt", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("_boss_02.tdt", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("/boss_01.tdt", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("bosspool_", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("bosshut_", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("bosspillar", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("bosstile_", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("bossgatemarker", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("plantboss_", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("uniqueboss", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("seepagearenacenter", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("tower_boss_elevator", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("dune_platform_feature_01", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("ambush_centerholelarge_01", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("ArenaFloor", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("ArenaMiddle", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("G5_16_BossActive", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("ArenaTop", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("Arena_", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("arena01", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("arena02", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("arena03", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("twilightarena", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("ravinearena", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("mirearena", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("sumparena", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("Citadel", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("Pinnacle", StringComparison.OrdinalIgnoreCase))
            {
                return "MapBossArena";
            }

            return null;
        }

        private static string TryMatchAct5Or6Tile(string rawPath)
        {
            if (string.IsNullOrWhiteSpace(rawPath) || rawPath.EndsWith(".tgt", StringComparison.OrdinalIgnoreCase))
                return null;

            string norm = NormalizeTilePath(rawPath);
            if ((norm.Contains("_Exit_Transition", StringComparison.OrdinalIgnoreCase) ||
                 norm.Contains("ExitTransition", StringComparison.OrdinalIgnoreCase) ||
                 norm.Contains("AreaTransition", StringComparison.OrdinalIgnoreCase) ||
                 norm.Equals("area_transition", StringComparison.OrdinalIgnoreCase)) &&
                !norm.Contains("Hideaway", StringComparison.OrdinalIgnoreCase) &&
                !norm.Contains("Entrance", StringComparison.OrdinalIgnoreCase) &&
                !norm.Contains("Intro", StringComparison.OrdinalIgnoreCase) &&
                !norm.Contains("Town", StringComparison.OrdinalIgnoreCase) &&
                !norm.Contains("Backward", StringComparison.OrdinalIgnoreCase))
            {
                return "Act56ForwardExit";
            }

            if (norm.Contains("Bossroom", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("BossArena", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("Boss_Arena", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("BossEncounter", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("MiniBoss", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("ArenaFloor", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("ArenaMiddle", StringComparison.OrdinalIgnoreCase) ||
                norm.Contains("G5_16_BossActive", StringComparison.OrdinalIgnoreCase))
            {
                return "MapBossArena";
            }

            return null;
        }

        // POE2Radar SleepingTrackFilter.cs + full Endgame Map & Campaign static sleeping POIs
        public static bool IsExcludedSleepingPoiMetadata(string metadata)
        {
            if (string.IsNullOrWhiteSpace(metadata))
                return true;
            return metadata.Contains("MiniMonolith", StringComparison.OrdinalIgnoreCase) ||
                   metadata.Contains("BurningMonolith", StringComparison.OrdinalIgnoreCase) ||
                   metadata.Contains("PossesedDaemon", StringComparison.OrdinalIgnoreCase) ||
                   metadata.Contains("PossessedDaemon", StringComparison.OrdinalIgnoreCase) ||
                   metadata.Contains("BossArenaBlocker", StringComparison.OrdinalIgnoreCase) ||
                   metadata.Contains("TwilightOrderPatrol", StringComparison.OrdinalIgnoreCase) ||
                   metadata.Contains("PatrolAbyssNode", StringComparison.OrdinalIgnoreCase) ||
                   metadata.Contains("LumeriusBossWallRune", StringComparison.OrdinalIgnoreCase) ||
                   metadata.Contains("ChestMinimapIcon", StringComparison.OrdinalIgnoreCase);
        }

        private static readonly string[] SleepingPoiMetadataPatterns =
        {
            "Metadata/Terrain/Gallows/Leagues/Delirium/Objects/DeliriumInitiator",
            "DeliriumInitiator",
            "Metadata/MiscellaneousObjects/BossLeaguePrecursorBeacon",
            "VaalStatueBossWallLasers",
            "BossWall",
            "BossArena",
            "BossDoor",
            "TowerCompletion",
            "AfflictionInitiator",
            "League/Affliction/",
            "Metadata/MiscellaneousObjects/Breach",
            "BreachStarter",
            "Metadata/Shrines/",
            "Metadata/MiscellaneousObjects/Monolith",
            "Monolith",
            "Metadata/Terrain/Leagues/Ritual/RitualRuneObject",
            "Metadata/Terrain/Gallows/Act1/1_12/Objects/CanopyRitualAltar",
            "RitualRuneObject",
            "Metadata/Terrain/Gallows/Act1/1_5/Objects/QuestChestBase",
            "QuestChestBase",
            "Obelisk",
            "Metadata/MiscellaneousObjects/Abyss/AbyssCrack",
            "Metadata/MiscellaneousObjects/Abyss/AbyssFinalNodeBase",
            "TormentedSpiritofthe",
            "Metadata/Chests/StrongBoxes/",
            "Metadata/MiscellaneousObjects/Expedition2/Expedition2Encounter",
            "Metadata/MiscellaneousObjects/Expedition/Expedition2Encounter",
            "Metadata/MiscellaneousObjects/AreaTransition",
            "Metadata/Terrain/Tools/AudioTools/",
            "Metadata/MiscellaneousObjects/Waypoint",
            "Metadata/MiscellaneousObjects/Checkpoint",
            "WaterLevelLever",
            "DoorLever",
            "PrisonLever",
            "CryptSecretDoorSwitch",
            "FlaskRefillWell",
            "WellOfSouls",
            "AbyssWellOfSouls",
            "AbyssNode",
            "ExpeditionDetonator",
            "KaruiBeacon",
            "Karui Beacon",
            "TemporalTether",
            "Temporal Tether",
            "Hengestone",
            "SacredBloom",
            "Sacred Bloom",
            "Altar",
            "Bell"
        };

        /// <summary>
        /// Scans LokiPoe.ObjectManager.SleepingObjects for out-of-bubble static POIs that have not yet been completed.
        /// </summary>
        public static List<DiscoveredLandmark> ScanSleepingPois(Vector2i entryOrigin)
        {
            var results = new List<DiscoveredLandmark>();
            if (!LokiPoe.IsInGame || LokiPoe.CurrentWorldArea == null)
                return results;

            string areaCode = LokiPoe.CurrentWorldArea.Id ?? string.Empty;
            var candidates = new List<NetworkObject>();
            try
            {
                var sleeping = LokiPoe.ObjectManager.SleepingObjects;
                if (sleeping != null && sleeping.Count > 0)
                    candidates.AddRange(sleeping);
            }
            catch { }

            if (LokiPoe.CurrentWorldArea.IsMap)
            {
                try
                {
                    foreach (var o in LokiPoe.ObjectManager.Objects)
                    {
                        if (o == null || !o.IsValid || o is Monster || o is Effect)
                            continue;
                        string om = o.Metadata ?? string.Empty;
                        if ((o.IsAflictionInitiator ||
                             o.IsBreach ||
                             om.Contains("DeliriumInitiator", StringComparison.OrdinalIgnoreCase) ||
                             (om.Contains("ElderMadox", StringComparison.OrdinalIgnoreCase) && o.IsTargetable) ||
                             om.Contains("BossLeaguePrecursorBeacon", StringComparison.OrdinalIgnoreCase) ||
                             om.Contains("TowerCompletion", StringComparison.OrdinalIgnoreCase)) &&
                            !candidates.Any(c => c.Id == o.Id))
                        {
                            candidates.Add(o);
                        }
                    }
                }
                catch { }
            }

            if (areaCode.Equals("G3_2_2", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    foreach (var o in LokiPoe.ObjectManager.Objects)
                    {
                        if (o != null && o.IsValid && o.Metadata != null &&
                            o.Metadata.Contains("WaterLevelLever", StringComparison.OrdinalIgnoreCase) &&
                            !candidates.Any(c => c.Id == o.Id))
                        {
                            candidates.Add(o);
                        }
                    }
                }
                catch { }
            }

            if (candidates.Count == 0)
                return results;

            foreach (var obj in candidates)
            {
                if (obj == null || !obj.IsValid)
                    continue;

                string meta = obj.Metadata ?? string.Empty;
                if (string.IsNullOrEmpty(meta))
                    continue;
                if (obj is Monster || obj is Effect)
                    continue;
                if (IsExcludedSleepingPoiMetadata(meta))
                    continue;

                bool matches = false;
                for (int i = 0; i < SleepingPoiMetadataPatterns.Length; i++)
                {
                    string pat = SleepingPoiMetadataPatterns[i];
                    if (meta.Contains(pat, StringComparison.OrdinalIgnoreCase) ||
                        (!string.IsNullOrEmpty(obj.Name) && obj.Name.Contains(pat, StringComparison.OrdinalIgnoreCase)))
                    {
                        matches = true;
                        break;
                    }
                }
                if (!matches)
                    continue;

                // Skip doors right at spawn origin
                Vector2i pos = obj.Position;
                if (entryOrigin != Vector2i.Zero && pos.Distance(entryOrigin) <= 65)
                    continue;

                // Skip POIs already completed/activated in StateMachineComponent
                if (IsSleepingPoiCompleted(obj))
                    continue;

                Vector2i walkable = pos;
                try
                {
                    Vector2i snapped = ExilePather.FastWalkablePositionFor(pos, 28, true);
                    if (snapped == Vector2i.Zero)
                        snapped = ExilePather.FastWalkablePositionFor(pos, 110, true);
                    if (snapped != Vector2i.Zero)
                        walkable = snapped;
                }
                catch { }

                if (meta.Contains("WaterLevelLever", StringComparison.OrdinalIgnoreCase))
                {
                    if (LokiPoe.Me != null && !ExilePather.PathExistsBetween(LokiPoe.Me.Position, walkable))
                        continue;
                    if (LokiPoe.Me != null && obj.Distance <= 140f && !obj.IsTargetable)
                        continue;
                }

                bool isForwardSleepingExit =
                    meta.Contains("AreaTransition", StringComparison.OrdinalIgnoreCase) ||
                    (meta.Contains("AudioTools", StringComparison.OrdinalIgnoreCase) &&
                     meta.Contains("Exit", StringComparison.OrdinalIgnoreCase));
                if (meta.Contains("AudioTools", StringComparison.OrdinalIgnoreCase) && !isForwardSleepingExit)
                    continue;

                // P0.6: Exclude Waypoint and Checkpoint from QuestOrBossBonus sleeping POIs!
                bool isWaypointOrCheckpointPoi =
                    meta.Contains("Waypoint", StringComparison.OrdinalIgnoreCase) ||
                    meta.Contains("Checkpoint", StringComparison.OrdinalIgnoreCase);

                string label = !string.IsNullOrWhiteSpace(obj.Name) ? obj.Name : Path.GetFileNameWithoutExtension(meta);
                LandmarkCategory sleepingCat;
                if (isForwardSleepingExit)
                {
                    sleepingCat = ClassifyLandmark(areaCode, label);
                    if (sleepingCat == LandmarkCategory.BackwardOrIgnored)
                        continue;
                }
                else if (isWaypointOrCheckpointPoi)
                {
                    sleepingCat = LandmarkCategory.OptionalOrSide;
                }
                else
                {
                    sleepingCat = LandmarkCategory.QuestOrBossBonus;
                }

                if (results.All(r => r.WalkablePosition.Distance(walkable) > 35))
                {
                    results.Add(new DiscoveredLandmark
                    {
                        AreaCode = areaCode,
                        Label = $"SleepingPOI:{label}",
                        TilePath = meta,
                        Category = sleepingCat,
                        RawGridCenter = pos,
                        WalkablePosition = walkable,
                        TileCount = 1
                    });
                }
            }

            return results;
        }

        private static bool IsSleepingPoiCompleted(NetworkObject obj)
        {
            try
            {
                var sm = obj?.Components?.StateMachineComponent;
                if (sm?.StageStates != null)
                {
                    foreach (var st in sm.StageStates)
                    {
                        if (st != null &&
                            (st.Name.Equals("activated", StringComparison.OrdinalIgnoreCase) ||
                             st.Name.Equals("is_activated", StringComparison.OrdinalIgnoreCase) ||
                             st.Name.Equals("interacted", StringComparison.OrdinalIgnoreCase) ||
                             st.Name.Equals("used", StringComparison.OrdinalIgnoreCase) ||
                             st.Name.Equals("completed", StringComparison.OrdinalIgnoreCase) ||
                             st.Name.Equals("opened", StringComparison.OrdinalIgnoreCase) ||
                             st.Name.Equals("water_level", StringComparison.OrdinalIgnoreCase) ||
                             (st.Name.Equals("current_state", StringComparison.OrdinalIgnoreCase) && st.Value >= 1)) &&
                            st.Value >= 1)
                        {
                            return true;
                        }
                    }
                }
            }
            catch { }
            return false;
        }
    }

    // =========================================================================
    // PRIORITY 5: LocalUiAndEntityInspector â€” Free Local Replacement for SSJ4-dev/dpb-uiexplorer
    // =========================================================================
}
