using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using DreamPoeBot.BotFramework;
using DreamPoeBot.Common;
using DreamPoeBot.Loki.Bot;
using DreamPoeBot.Loki.Bot.Pathfinding;
using DreamPoeBot.Loki.Common;
using DreamPoeBot.Loki.Coroutine;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.GameData;
using DreamPoeBot.Loki.Game.Objects;
using log4net;

namespace ForbiddenRitesSuite.Bot
{
    /// <summary>
    /// Path of Exile 2 Campaign Speedrun Router.
    /// Synthesizes quest progression, available waypoints, and the verified Act 1-4 speedrun route
    /// to determine which zone to travel to and which objectives/landmarks to execute next.
    /// </summary>
    public static class Poe2CampaignSpeedrunRouter
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();

        /// <summary>
        /// PoE2 1.0.0 removed Campaign Interludes (P1_*, P2_*, P3_*). Keep false by default so
        /// Wolvenhold / Qimah / Interlude routes are never actively selected while preserving AllActsRoute (91 nodes).
        /// </summary>
        public static bool EnableLegacyInterludeRoutes { get; set; } = false;

        public sealed class Campaign1_0Hooks
        {
            public string SchemaVersion { get; set; } = "1.0.0";
            public bool VerifiedOnDec11 { get; set; }
            public string Notes { get; set; } = string.Empty;
            public List<SpeedrunNode> Acts5And6Nodes { get; set; } = new List<SpeedrunNode>();
            public List<string> Acts5And6TownAreaIds { get; set; } = new List<string>();
            public Dictionary<string, string> Acts5And6QuestOverrides { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public List<string> Acts5And6VendorNames { get; set; } = new List<string>();
            public List<string> TransitionKeywordsAfterG4 { get; set; } = new List<string>();
        }

        private static readonly object _hooksLock = new object();
        private static Campaign1_0Hooks _loaded1_0Hooks;

        public static Campaign1_0Hooks Loaded1_0Hooks
        {
            get
            {
                if (_loaded1_0Hooks != null)
                    return _loaded1_0Hooks;
                lock (_hooksLock)
                {
                    _loaded1_0Hooks ??= LoadCampaign1_0Hooks();
                    return _loaded1_0Hooks;
                }
            }
        }

        public static Campaign1_0Hooks ParseCampaign1_0HooksJson(string json)
        {
            var empty = new Campaign1_0Hooks();
            if (string.IsNullOrWhiteSpace(json))
                return empty;

            try
            {
                var parsed = JsonSerializer.Deserialize<Campaign1_0Hooks>(json, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });
                if (parsed == null)
                    return empty;

                parsed.Acts5And6Nodes ??= new List<SpeedrunNode>();
                parsed.Acts5And6TownAreaIds ??= new List<string>();
                parsed.Acts5And6QuestOverrides = parsed.Acts5And6QuestOverrides != null
                    ? new Dictionary<string, string>(parsed.Acts5And6QuestOverrides, StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                parsed.Acts5And6VendorNames ??= new List<string>();
                parsed.TransitionKeywordsAfterG4 ??= new List<string>();
                return parsed;
            }
            catch (Exception ex)
            {
                Log.WarnFormat("[Poe2CampaignSpeedrunRouter] Failed parsing poe2_1_0_campaign_hooks.json: {0}", ex.Message);
                return empty;
            }
        }

        public static Campaign1_0Hooks LoadCampaign1_0Hooks(string overridePath = null)
        {
            try
            {
                var candidates = new List<string>();
                if (!string.IsNullOrWhiteSpace(overridePath))
                    candidates.Add(overridePath);

                string asmDir = Path.GetDirectoryName(typeof(Poe2CampaignSpeedrunRouter).Assembly.Location);
                if (!string.IsNullOrWhiteSpace(asmDir))
                    candidates.Add(Path.Combine(asmDir, "poe2_1_0_campaign_hooks.json"));

                candidates.Add(Path.Combine(AppContext.BaseDirectory, "poe2_1_0_campaign_hooks.json"));
                candidates.Add(Path.Combine(Directory.GetCurrentDirectory(), "ForbiddenRitesSuite", "ForbiddenRitesBot", "poe2_1_0_campaign_hooks.json"));

                var dir = new DirectoryInfo(AppContext.BaseDirectory);
                for (int i = 0; i < 6 && dir != null; i++, dir = dir.Parent)
                {
                    candidates.Add(Path.Combine(dir.FullName, "ForbiddenRitesSuite", "ForbiddenRitesBot", "poe2_1_0_campaign_hooks.json"));
                }

                string foundPath = candidates.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p));
                if (string.IsNullOrWhiteSpace(foundPath))
                    return new Campaign1_0Hooks();

                string json = File.ReadAllText(foundPath);
                return ParseCampaign1_0HooksJson(json);
            }
            catch (Exception ex)
            {
                Log.WarnFormat("[Poe2CampaignSpeedrunRouter] Failed loading poe2_1_0_campaign_hooks.json: {0}", ex.Message);
                return new Campaign1_0Hooks();
            }
        }

        public static Campaign1_0Hooks ReloadCampaign1_0Hooks(string overridePath = null)
        {
            lock (_hooksLock)
            {
                _loaded1_0Hooks = LoadCampaign1_0Hooks(overridePath);
                return _loaded1_0Hooks;
            }
        }

        public static void SetCampaign1_0HooksForTests(Campaign1_0Hooks hooks)
        {
            lock (_hooksLock)
            {
                _loaded1_0Hooks = hooks ?? new Campaign1_0Hooks();
            }
        }

        public static bool IsLegacyInterludeAreaId(string areaId)
        {
            if (string.IsNullOrWhiteSpace(areaId))
                return false;
            string trimmed = areaId.Trim();
            return trimmed.StartsWith("P1_", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("P2_", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("P3_", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsLegacyInterludeNode(SpeedrunNode node)
        {
            return node != null && IsLegacyInterludeAreaId(node.AreaId);
        }

        public static bool IsAct5Or6AreaId(string areaId)
        {
            if (string.IsNullOrWhiteSpace(areaId))
                return false;
            string trimmed = areaId.Trim();
            return trimmed.StartsWith("G5_", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("G6_", StringComparison.OrdinalIgnoreCase) ||
                   IsConfiguredAct5Or6Town(trimmed);
        }

        public static int ComputeWaypointAreaNotFoundCooldownSeconds(string destinationAreaId)
            => IsAct5Or6AreaId(destinationAreaId) ? 60 : 1800;

        public static bool IsConfiguredAct5Or6Town(string areaId)
        {
            if (string.IsNullOrWhiteSpace(areaId))
                return false;

            var hooks = Loaded1_0Hooks;
            if (hooks.Acts5And6TownAreaIds != null &&
                hooks.Acts5And6TownAreaIds.Any(id => !string.IsNullOrWhiteSpace(id) &&
                    string.Equals(id.Trim(), areaId.Trim(), StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            return hooks.Acts5And6Nodes != null &&
                   hooks.Acts5And6Nodes.Any(n => n != null && n.IsTown &&
                       !string.IsNullOrWhiteSpace(n.AreaId) &&
                       string.Equals(n.AreaId.Trim(), areaId.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        public static IReadOnlyList<SpeedrunNode> GetActiveCampaignRouteNodes()
        {
            var hooks = Loaded1_0Hooks;
            var result = new List<SpeedrunNode>(AllActsRoute.Count + (hooks.Acts5And6Nodes?.Count ?? 0));
            foreach (var node in AllActsRoute)
            {
                if (!EnableLegacyInterludeRoutes && IsLegacyInterludeNode(node))
                    continue;
                result.Add(node);
            }

            if (hooks.Acts5And6Nodes != null)
            {
                foreach (var node in hooks.Acts5And6Nodes)
                {
                    if (node == null || (string.IsNullOrWhiteSpace(node.AreaId) && string.IsNullOrWhiteSpace(node.AreaName)))
                        continue;
                    result.Add(node);
                }
            }

            return result;
        }

        private static bool HasUnlockedAct5Or6Waypoint(HashSet<string> availableWps)
        {
            if (availableWps == null || availableWps.Count == 0)
                return false;

            var hooks = Loaded1_0Hooks;
            if (hooks.Acts5And6TownAreaIds != null &&
                hooks.Acts5And6TownAreaIds.Any(id => !string.IsNullOrWhiteSpace(id) && availableWps.Contains(id.Trim())))
            {
                return true;
            }

            if (hooks.Acts5And6Nodes != null &&
                hooks.Acts5And6Nodes.Any(n => n != null && !string.IsNullOrWhiteSpace(n.AreaId) && availableWps.Contains(n.AreaId.Trim())))
            {
                return true;
            }

            return availableWps.Any(w =>
                !string.IsNullOrWhiteSpace(w) &&
                (w.StartsWith("G5_", StringComparison.OrdinalIgnoreCase) ||
                 w.StartsWith("G6_", StringComparison.OrdinalIgnoreCase)));
        }
        private static readonly Stopwatch WpInteractSw = new Stopwatch();
        private static readonly Dictionary<string, Vector2i> VerifiedTownWaypointCentroids = new Dictionary<string, Vector2i>(StringComparer.OrdinalIgnoreCase)
        {
            { "G1_town", new Vector2i(282, 252) },
            { "G2_town", new Vector2i(345, 172) },
            { "G3_town", new Vector2i(705, 692) }
        };
        private static readonly Dictionary<string, Vector2i> _discoveredTownWaypoints = new Dictionary<string, Vector2i>(StringComparer.OrdinalIgnoreCase);
        private static uint _wpSearchAreaHash;
        private static readonly Stopwatch _wpSearchTotalSw = new Stopwatch();
        private static int _wpSearchProbeIndex;
        private static List<Vector2i> _wpSearchProbes = new List<Vector2i>();
        private static uint _wpSearchExhaustedHash;
        private static readonly Stopwatch _wpSearchExhaustedSw = new Stopwatch();
        private static int _wpMoveFailCount;

        public enum WaypointTravelStatus
        {
            Succeeded,
            ApproachingOrOpeningUi,
            UnavailableOrFailed
        }

        private static SpeedrunNode CreateFallbackTownNode(string townId)
        {
            if (string.Equals(townId, "P1_Town", StringComparison.OrdinalIgnoreCase))
            {
                return new SpeedrunNode
                {
                    StepIndex = 901,
                    Act = 6,
                    AreaId = "P1_Town",
                    AreaName = "The Refuge",
                    ParentWaypointAreaId = "P1_Town",
                    QuestKeywords = Array.Empty<string>(),
                    PrimaryLandmark = "Scorched Farmlands",
                    Description = "Interlude 1 town hub fallback.",
                    IsTown = true
                };
            }
            if (string.Equals(townId, "P2_Town", StringComparison.OrdinalIgnoreCase))
            {
                return new SpeedrunNode
                {
                    StepIndex = 911,
                    Act = 6,
                    AreaId = "P2_Town",
                    AreaName = "The Khari Bazaar",
                    ParentWaypointAreaId = "P2_Town",
                    QuestKeywords = Array.Empty<string>(),
                    PrimaryLandmark = "The Khari Crossing",
                    Description = "Interlude 2 town hub fallback.",
                    IsTown = true
                };
            }
            if (string.Equals(townId, "P3_Town", StringComparison.OrdinalIgnoreCase))
            {
                return new SpeedrunNode
                {
                    StepIndex = 921,
                    Act = 6,
                    AreaId = "P3_Town",
                    AreaName = "The Glade",
                    ParentWaypointAreaId = "P3_Town",
                    QuestKeywords = Array.Empty<string>(),
                    PrimaryLandmark = "Ashen Forest",
                    Description = "Interlude 3 town hub fallback.",
                    IsTown = true
                };
            }
            if (string.Equals(townId, "G4_town", StringComparison.OrdinalIgnoreCase))
            {
                return new SpeedrunNode
                {
                    StepIndex = 401,
                    Act = 4,
                    AreaId = "G4_town",
                    AreaName = "Kingsmarch",
                    ParentWaypointAreaId = "G4_town",
                    QuestKeywords = Array.Empty<string>(),
                    PrimaryLandmark = "Isle of Kin",
                    Description = "Act 4 town hub fallback.",
                    IsTown = true
                };
            }
            if (string.Equals(townId, "G3_town", StringComparison.OrdinalIgnoreCase))
            {
                return new SpeedrunNode
                {
                    StepIndex = 301,
                    Act = 3,
                    AreaId = "G3_town",
                    AreaName = "Ziggurat Encampment",
                    ParentWaypointAreaId = "G3_town",
                    QuestKeywords = Array.Empty<string>(),
                    PrimaryLandmark = "Jungle Ruins",
                    Description = "Act 3 town hub fallback.",
                    IsTown = true
                };
            }
            if (string.Equals(townId, "G2_town", StringComparison.OrdinalIgnoreCase))
            {
                return new SpeedrunNode
                {
                    StepIndex = 201,
                    Act = 2,
                    AreaId = "G2_town",
                    AreaName = "The Ardura Caravan",
                    ParentWaypointAreaId = "G2_town",
                    QuestKeywords = Array.Empty<string>(),
                    PrimaryLandmark = "Mawdun Quarry",
                    Description = "Act 2 town hub fallback.",
                    IsTown = true
                };
            }
            return Act1Route[1];
        }

        public sealed class SpeedrunNode
        {
            public int StepIndex { get; set; }
            public int Act { get; set; }
            public string AreaId { get; set; }
            public string AreaName { get; set; }
            public string ParentWaypointAreaId { get; set; }
            public string[] QuestKeywords { get; set; }
            public string PrimaryLandmark { get; set; }
            public string Description { get; set; }
            public bool IsTown { get; set; }
        }

        /// <summary>
        /// Verified Act 1 Speedrun Progression Graph.
        /// Source: Domistae 0.5.5, Maxroll PoE2 Campaign, whatsaroute-route.json.
        /// </summary>
        public static readonly List<SpeedrunNode> Act1Route = new List<SpeedrunNode>
        {
            new SpeedrunNode
            {
                StepIndex = 1,
                Act = 1,
                AreaId = "G1_1",
                AreaName = "The Riverbank",
                ParentWaypointAreaId = "G1_town",
                QuestKeywords = new[] { "Miller", "Riverbank" },
                PrimaryLandmark = "Clearfell Encampment",
                Description = "Kill Bloated Miller and enter Clearfell Encampment.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 2,
                Act = 1,
                AreaId = "G1_town",
                AreaName = "Clearfell Encampment",
                ParentWaypointAreaId = "G1_town",
                QuestKeywords = new[] { "Renly", "Clearfell Encampment", "Blacksmith", "Finding the Forge" },
                PrimaryLandmark = "Clearfell Gate",
                Description = "Talk to Renly (including Finding the Forge after healing the Hooded One) & Una, equip starter gem, exit via Clearfell Gate.",
                IsTown = true
            },
            new SpeedrunNode
            {
                StepIndex = 3,
                Act = 1,
                AreaId = "G1_2",
                AreaName = "Clearfell",
                ParentWaypointAreaId = "G1_2",
                QuestKeywords = new[] { "Beira", "Rotten Pack", "Cold Resistance" },
                PrimaryLandmark = "The Grelwood",
                Description = "Kill Beira (+10% Cold Res) and cross bridge to The Grelwood.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 4,
                Act = 1,
                AreaId = "G1_4",
                AreaName = "The Grelwood",
                ParentWaypointAreaId = "G1_4",
                QuestKeywords = new[] { "Tree of Souls", "Grelwood", "Moving Bramble", "Rust" },
                PrimaryLandmark = "The Red Vale",
                Description = "Tag Tree of Souls (Finding the Forge starts from Renly in G1_town after healing the Hooded One), kill Moving Bramble (Skill Gem Lv 2), enter The Red Vale.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 5,
                Act = 1,
                AreaId = "G1_5",
                AreaName = "The Red Vale",
                ParentWaypointAreaId = "G1_4",
                QuestKeywords = new[] { "Rust King", "Obelisk", "Runed Spikes" },
                PrimaryLandmark = "The Rust King",
                Description = "Activate 3 Obelisks of Rust, kill Rust King, loot weapon rack, return to Town for Spikes.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 6,
                Act = 1,
                AreaId = "G1_6",
                AreaName = "The Grim Tangle",
                ParentWaypointAreaId = "G1_6",
                QuestKeywords = new[] { "Grim Tangle", "Living Roots" },
                PrimaryLandmark = "Cemetery of the Eternals",
                Description = "Follow casket trail straight to Cemetery of the Eternals.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 7,
                Act = 1,
                AreaId = "G1_7",
                AreaName = "Cemetery of the Eternals",
                ParentWaypointAreaId = "G1_7",
                QuestKeywords = new[] { "Lachlann", "Memorial Gate", "Mausoleum", "Tomb", "Graveyard", "Cemetery of the Eternals" },
                PrimaryLandmark = "Mausoleum of the Praetor",
                Description = "Speedrun Order: Run Mausoleum (Draven) -> Tomb (Asinia) -> Open Memorial Gate -> Kill Lachlann.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 8,
                Act = 1,
                AreaId = "G1_8",
                AreaName = "Mausoleum of the Praetor",
                ParentWaypointAreaId = "G1_7",
                QuestKeywords = new[] { "Draven", "Praetor" },
                PrimaryLandmark = "Draven, the Eternal Praetor",
                Description = "Defeat Draven for the first Memorial Gate key.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 9,
                Act = 1,
                AreaId = "G1_9",
                AreaName = "Tomb of the Consort",
                ParentWaypointAreaId = "G1_7",
                QuestKeywords = new[] { "Asinia", "Consort" },
                PrimaryLandmark = "Asinia, the Consort",
                Description = "Defeat Asinia for the second Memorial Gate key + Haunted Treasure.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 10,
                Act = 1,
                AreaId = "G1_11",
                AreaName = "The Hunting Grounds",
                ParentWaypointAreaId = "G1_11",
                QuestKeywords = new[] { "Crowbell", "Hunting Grounds", "Ritual" },
                PrimaryLandmark = "The Crowbell",
                Description = "Follow blood trails to kill The Crowbell (+2 Weapon Set Passive Skill Points), follow locusts to Freythorn.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 11,
                Act = 1,
                AreaId = "G1_12",
                AreaName = "Freythorn",
                ParentWaypointAreaId = "G1_11",
                QuestKeywords = new[] { "King in the Mists", "Freythorn", "Gembloom" },
                PrimaryLandmark = "The King in the Mists",
                Description = "Follow smoke tendrils to cleanse 3 Ritual Altars -> Kill King in the Mists (+30 Spirit + Spirit Gem Lv 4).",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 12,
                Act = 1,
                AreaId = "G1_13_1",
                AreaName = "Ogham Farmlands",
                ParentWaypointAreaId = "G1_13_1",
                QuestKeywords = new[] { "Una's Lute", "Lute", "Farmlands" },
                PrimaryLandmark = "Una's Lute",
                Description = "Loot Una's Lute (+2 Passive Points) and enter Ogham Village.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 13,
                Act = 1,
                AreaId = "G1_13_2",
                AreaName = "Ogham Village",
                ParentWaypointAreaId = "G1_13_2",
                QuestKeywords = new[] { "Executioner", "Smithing Tools", "Renly's Tools", "Ogham Village", "Leitis" },
                PrimaryLandmark = "The Executioner",
                Description = "Follow cobblestone road to Renly's Workshop (Finding the Forge / Smithing Tools) -> Kill Executioner -> Free Leitis.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 14,
                Act = 1,
                AreaId = "G1_14",
                AreaName = "Manor Ramparts",
                ParentWaypointAreaId = "G1_14",
                QuestKeywords = new[] { "Ramparts", "Gallows" },
                PrimaryLandmark = "Ogham Manor",
                Description = "Traverse The Manor Ramparts to Ogham Manor.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 15,
                Act = 1,
                AreaId = "G1_15",
                AreaName = "Ogham Manor",
                ParentWaypointAreaId = "G1_15",
                QuestKeywords = new[] { "Candlemass", "Geonor", "Iron Count", "Manor" },
                PrimaryLandmark = "Count Geonor",
                Description = "Kill Candlemass (+20 Life) -> descend via zig-zag rule to Floor 3 -> Kill Count Geonor -> Act 2!",
                IsTown = false
            }
        };

        /// <summary>
        /// Verified Act 2 Speedrun Progression Graph.
        /// Source: Vastiri Desert, Ardura Caravan, Sekhemas Trial.
        /// </summary>
        public static readonly List<SpeedrunNode> Act2Route = new List<SpeedrunNode>
        {
            new SpeedrunNode
            {
                StepIndex = 16,
                Act = 2,
                AreaId = "G2_1",
                AreaName = "Vastiri Outskirts",
                ParentWaypointAreaId = "G2_town",
                QuestKeywords = new[] { "Rathbreaker", "Outskirts", "Zarka" },
                PrimaryLandmark = "Rathbreaker",
                Description = "Kill Rathbreaker -> board The Ardura Caravan.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 17,
                Act = 2,
                AreaId = "G2_town",
                AreaName = "The Ardura Caravan",
                ParentWaypointAreaId = "G2_town",
                QuestKeywords = new[] { "Zarka", "Asala", "Caravan", "Desert Map" },
                PrimaryLandmark = "Desert Map",
                Description = "Talk to Zarka & Sekhema Asala, use Desert Map to advance.",
                IsTown = true
            },
            new SpeedrunNode
            {
                StepIndex = 18,
                Act = 2,
                AreaId = "G2_10_1",
                AreaName = "Mawdun Quarry",
                ParentWaypointAreaId = "G2_10_1",
                QuestKeywords = new[] { "Mawdun", "Quarry", "Faridun" },
                PrimaryLandmark = "Faridun War Cache",
                Description = "Loot Faridun War Cache near bridge -> enter Mawdun Mine.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 19,
                Act = 2,
                AreaId = "G2_10_2",
                AreaName = "Mawdun Mine",
                ParentWaypointAreaId = "G2_10_1",
                QuestKeywords = new[] { "Rudja", "Dread Engineer", "Risu" },
                PrimaryLandmark = "Rudja, the Dread Engineer",
                Description = "Follow railroad tracks -> kill Rudja -> free Risu.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 20,
                Act = 2,
                AreaId = "G2_2",
                AreaName = "Traitor's Passage",
                ParentWaypointAreaId = "G2_2",
                QuestKeywords = new[] { "Traitor", "Halani" },
                PrimaryLandmark = "The Halani Gates",
                Description = "Take bare branch straight to The Halani Gates (skip Balbala).",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 21,
                Act = 2,
                AreaId = "G2_3",
                AreaName = "The Halani Gates",
                ParentWaypointAreaId = "G2_3",
                QuestKeywords = new[] { "Jamanra", "Risen King", "Halani Gates" },
                PrimaryLandmark = "Jamanra, the Risen King",
                Description = "Escort Sekhema Asala through 3 gates -> defeat Jamanra (flees at 40% HP).",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 22,
                Act = 2,
                AreaId = "G2_5_1",
                AreaName = "Mastodon Badlands",
                ParentWaypointAreaId = "G2_5_1",
                QuestKeywords = new[] { "Mastodon", "Badlands" },
                PrimaryLandmark = "The Bone Pits",
                Description = "Traverse Mastodon Badlands -> enter The Bone Pits.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 23,
                Act = 2,
                AreaId = "G2_5_2",
                AreaName = "The Bone Pits",
                ParentWaypointAreaId = "G2_5_2",
                QuestKeywords = new[] { "Theft of Ivory", "Sun Clan", "Iktab", "Ekbab", "Tusks" },
                PrimaryLandmark = "Iktab and Ekbab",
                Description = "Loot Sun Clan Relic -> kill Iktab & Ekbab for Mastodon Tusks.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 24,
                Act = 2,
                AreaId = "G2_4_1",
                AreaName = "Keth",
                ParentWaypointAreaId = "G2_4_1",
                QuestKeywords = new[] { "Kabala", "Constrictor", "Kabala Clan" },
                PrimaryLandmark = "Kabala, Constrictor Queen",
                Description = "Loot Kabala Clan Relic -> kill Kabala (+2 Weapon Set Skill Points).",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 25,
                Act = 2,
                AreaId = "G2_4_2",
                AreaName = "The Lost City",
                ParentWaypointAreaId = "G2_4_2",
                QuestKeywords = new[] { "Lost City", "Shrines" },
                PrimaryLandmark = "Buried Shrines",
                Description = "Traverse The Lost City into Buried Shrines.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 26,
                Act = 2,
                AreaId = "G2_4_3",
                AreaName = "Buried Shrines",
                ParentWaypointAreaId = "G2_4_3",
                QuestKeywords = new[] { "Buried Shrines", "Azarian", "Forsaken Son", "Water Goddess" },
                PrimaryLandmark = "Azarian, the Forsaken Son",
                Description = "Kill Azarian -> ignite Water Goddess for Essence of Water.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 27,
                Act = 2,
                AreaId = "G2_6",
                AreaName = "Valley of the Titans",
                ParentWaypointAreaId = "G2_6",
                QuestKeywords = new[] { "Titans", "Relic Altar", "Insert the Relics", "Ancient Vows", "Ancient Seals" },
                PrimaryLandmark = "Relic Altar",
                Description = "Insert Clan Relics at Altar (+1 Charm Slot) -> click 3 Seals -> enter Titan Grotto.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 28,
                Act = 2,
                AreaId = "G2_7",
                AreaName = "The Titan Grotto",
                ParentWaypointAreaId = "G2_7",
                QuestKeywords = new[] { "Titan Grotto", "Crown of Stone", "Zalmarath", "Colossus", "Flame Ruby" },
                PrimaryLandmark = "Zalmarath, the Colossus",
                Description = "Defeat Zalmarath under right armpit -> loot The Flame Ruby.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 29,
                Act = 2,
                AreaId = "G2_8",
                AreaName = "Deshar",
                ParentWaypointAreaId = "G2_8",
                QuestKeywords = new[] { "Deshar", "Dekhara", "Final Letter", "Hunin", "Mugin" },
                PrimaryLandmark = "Watchful Twins",
                Description = "Loot Final Letter -> kill Hunin & Mugin for Djinn Barya.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 30,
                Act = 2,
                AreaId = "G2_9_1",
                AreaName = "Path of Mourning",
                ParentWaypointAreaId = "G2_8",
                QuestKeywords = new[] { "Mourning" },
                PrimaryLandmark = "The Spires of Deshar",
                Description = "Traverse Path of Mourning into The Spires of Deshar.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 31,
                Act = 2,
                AreaId = "G2_9_2",
                AreaName = "The Spires of Deshar",
                ParentWaypointAreaId = "G2_9_2",
                QuestKeywords = new[] { "Spires", "Tor Gul", "Defiler", "Garukhan" },
                PrimaryLandmark = "Tor Gul, the Defiler",
                Description = "Click Garukhan Shrine (+10% Light Res) -> kill Tor Gul.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 32,
                Act = 2,
                AreaId = "G2_13",
                AreaName = "Trial of the Sekhemas",
                ParentWaypointAreaId = "G2_13",
                QuestKeywords = Array.Empty<string>(),
                PrimaryLandmark = "Altar of Ascendancy",
                Description = "Insert Djinn Barya -> complete Trial for 1st Ascendancy (2 Points).",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 33,
                Act = 2,
                AreaId = "G2_12",
                AreaName = "The Dreadnought",
                ParentWaypointAreaId = "G2_12",
                QuestKeywords = new[] { "Jamanra", "Abomination", "Dreadnought" },
                PrimaryLandmark = "Jamanra, the Abomination",
                Description = "Pin Jamanra to wall -> defeat Jamanra -> Act 3!",
                IsTown = false
            }
        };

        /// <summary>
        /// Verified Act 3 Speedrun Progression Graph.
        /// Source: Utzaal, Aggorat, Reforging Bench, Fate of the Vaal.
        /// </summary>
        public static readonly List<SpeedrunNode> Act3Route = new List<SpeedrunNode>
        {
            new SpeedrunNode
            {
                StepIndex = 34,
                Act = 3,
                AreaId = "G3_1",
                AreaName = "Sandswept Marsh",
                ParentWaypointAreaId = "G3_town",
                QuestKeywords = new[] { "Marsh", "Campfire", "Rootdredge" },
                PrimaryLandmark = "Ziggurat Encampment",
                Description = "Loot Orok Campfire Basket -> enter Ziggurat Encampment.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 35,
                Act = 3,
                AreaId = "G3_town",
                AreaName = "Ziggurat Encampment",
                ParentWaypointAreaId = "G3_town",
                QuestKeywords = new[] { "Servi", "Alva", "Oswald", "treasure hunters", "Ziggurat" },
                PrimaryLandmark = "Northern Gate",
                Description = "Talk to Servi & Alva, upgrade flasks, exit north to Jungle Ruins.",
                IsTown = true
            },
            new SpeedrunNode
            {
                StepIndex = 36,
                Act = 3,
                AreaId = "G3_3",
                AreaName = "Jungle Ruins",
                ParentWaypointAreaId = "G3_3",
                QuestKeywords = new[] { "Silverfist", "Ruins", "Crypts" },
                PrimaryLandmark = "Mighty Silverfist",
                Description = "Kill Mighty Silverfist (+2 Weapon Set Passive Points) -> tag Venom Crypts WP.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 37,
                Act = 3,
                AreaId = "G3_4",
                AreaName = "The Venom Crypts",
                ParentWaypointAreaId = "G3_4",
                QuestKeywords = new[] { "Venom", "Crypts", "Corpse-snake" },
                PrimaryLandmark = "Corpse-snake Venom",
                Description = "Loot Corpse-snake Venom -> return to Servi in town for Stun Threshold.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 38,
                Act = 3,
                AreaId = "G3_2_1",
                AreaName = "Infested Barrens",
                ParentWaypointAreaId = "G3_2_1",
                QuestKeywords = new[] { "Barrens", "Carroway" },
                PrimaryLandmark = "Chimeral Wetlands",
                Description = "Traverse Infested Barrens to Chimeral Wetlands.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 39,
                Act = 3,
                AreaId = "G3_5",
                AreaName = "Chimeral Wetlands",
                ParentWaypointAreaId = "G3_5",
                QuestKeywords = new[] { "Xyclucian", "Chimera", "Ultimatum" },
                PrimaryLandmark = "Xyclucian, the Chimera",
                Description = "Break pillars to stun Xyclucian -> loot Chimeral Inscribed Ultimatum.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 40,
                Act = 3,
                AreaId = "G3_6_1",
                AreaName = "Jiquani's Machinarium",
                ParentWaypointAreaId = "G3_6_1",
                QuestKeywords = new[] { "Machinarium", "Blackjaw", "Flame Core" },
                PrimaryLandmark = "Blackjaw, the Remnant",
                Description = "Loot Small Soul Cores -> kill Blackjaw for Flame Core (+10% Fire Res).",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 41,
                Act = 3,
                AreaId = "G3_6_2",
                AreaName = "Jiquani's Sanctum",
                ParentWaypointAreaId = "G3_6_2",
                QuestKeywords = new[] { "Zicoatl", "Warden", "Large Soul Core" },
                PrimaryLandmark = "Zicoatl, Warden of the Core",
                Description = "Place 2 Medium Soul Cores -> kill Zicoatl -> loot Large Soul Core.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 42,
                Act = 3,
                AreaId = "G3_2_2",
                AreaName = "The Matlan Waterways",
                ParentWaypointAreaId = "G3_2_2",
                QuestKeywords = new[] { "Waterways", "Matlan", "Canal" },
                PrimaryLandmark = "The Azak Bog",
                Description = "Insert Large Soul Core -> walk pressure pads -> enter The Azak Bog.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 43,
                Act = 3,
                AreaId = "G3_7",
                AreaName = "The Azak Bog",
                ParentWaypointAreaId = "G3_7",
                QuestKeywords = new[] { "Ignagduk", "Bog Witch", "Flameskin" },
                PrimaryLandmark = "Ignagduk, the Bog Witch",
                Description = "Activate Flameskin effigies -> kill Ignagduk (+30 Spirit + Spirit Gem).",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 44,
                Act = 3,
                AreaId = "G3_8",
                AreaName = "The Drowned City",
                ParentWaypointAreaId = "G3_8",
                QuestKeywords = new[] { "Drowned City", "Sunken City", "lowered the water", "southwestern stairs", "find Alva", "base of the Ziggurat" },
                PrimaryLandmark = "Apex of Filth",
                Description = "Traverse The Drowned City -> enter Apex of Filth (or Molten Vault for Reforging).",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 45,
                Act = 3,
                AreaId = "G3_9",
                AreaName = "The Molten Vault",
                ParentWaypointAreaId = "G3_9",
                QuestKeywords = new[] { "Mektul", "Forgemaster", "Reforging" },
                PrimaryLandmark = "Mektul, the Forgemaster",
                Description = "Kill Mektul -> deliver Hammer of Kamasa to Oswald to unlock Forgemaster's Bench (Reforging Bench).",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 46,
                Act = 3,
                AreaId = "G3_11",
                AreaName = "Apex of Filth",
                ParentWaypointAreaId = "G3_11",
                QuestKeywords = new[] { "Queen of Filth", "Filth", "Temple Door Idol" },
                PrimaryLandmark = "Queen of Filth",
                Description = "Defeat Queen of Filth -> loot Temple Door Idol -> talk to Alva.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 47,
                Act = 3,
                AreaId = "G3_12",
                AreaName = "Temple of Kopec",
                ParentWaypointAreaId = "G3_town",
                QuestKeywords = new[] { "Kopec", "Ketzuli", "Sun Priest" },
                PrimaryLandmark = "Ketzuli, High Priest of the Sun",
                Description = "Climb Temple of Kopec -> kill Ketzuli -> enter Time Portal to Utzaal.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 48,
                Act = 3,
                AreaId = "G3_14",
                AreaName = "Utzaal",
                ParentWaypointAreaId = "G3_14",
                QuestKeywords = new[] { "Time Portal", "Utzaal", "Napuatzi", "Sacrificial Heart" },
                PrimaryLandmark = "Viper Napuatzi",
                Description = "Follow road -> kill Viper Napuatzi -> loot Sacrificial Heart.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 49,
                Act = 3,
                AreaId = "G3_16",
                AreaName = "Aggorat",
                ParentWaypointAreaId = "G3_16",
                QuestKeywords = new[] { "Aggorat", "Sacrificial Altar", "Dagger" },
                PrimaryLandmark = "Sacrificial Altar",
                Description = "Stab Sacrificial Heart at Altar (+2 Weapon Set Skill Points) -> enter The Black Chambers.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 50,
                Act = 3,
                AreaId = "G3_17",
                AreaName = "The Black Chambers",
                ParentWaypointAreaId = "G3_17",
                QuestKeywords = new[] { "Black Chambers", "Doryani", "Thaumaturge", "Triumph" },
                PrimaryLandmark = "Doryani, Royal Thaumaturge",
                Description = "Defeat Doryani / Doryani's Triumph -> Act 4!",
                IsTown = false
            }
        };

        /// <summary>
        /// Verified Act 4 Speedrun Progression Graph (19 nodes).
        /// Source: world_areas.min.json + exilecampaigns2-route.json (Kingsmarch + Karui Archipelago).
        /// </summary>
        public static readonly List<SpeedrunNode> Act4Route = new List<SpeedrunNode>
        {
            new SpeedrunNode
            {
                StepIndex = 51,
                Act = 4,
                AreaId = "G4_town",
                AreaName = "Kingsmarch",
                ParentWaypointAreaId = "G4_town",
                QuestKeywords = new[] { "Kingsmarch", "Kanu", "Makoru", "Set Sail" },
                PrimaryLandmark = "Town Hub",
                Description = "Karui Archipelago town hub; sail to island objectives.",
                IsTown = true
            },
            new SpeedrunNode
            {
                StepIndex = 52,
                Act = 4,
                AreaId = "G4_3_1",
                AreaName = "Whakapanu Island",
                ParentWaypointAreaId = "G4_3_1",
                QuestKeywords = new[] { "Whakapanu" },
                PrimaryLandmark = "Singing Caverns",
                Description = "Explore Whakapanu Island -> enter Singing Caverns.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 53,
                Act = 4,
                AreaId = "G4_3_2",
                AreaName = "Singing Caverns",
                ParentWaypointAreaId = "G4_3_2",
                QuestKeywords = new[] { "Singing Caverns", "Diamora", "Humming Pearl" },
                PrimaryLandmark = "Boss - Siren",
                Description = "Defeat Diamora -> loot Humming Pearl -> return to Kingsmarch.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 54,
                Act = 4,
                AreaId = "G4_7",
                AreaName = "Shrike Island",
                ParentWaypointAreaId = "G4_7",
                QuestKeywords = new[] { "Shrike", "Scourge of the Skies" },
                PrimaryLandmark = "Arena",
                Description = "Defeat Scourge of the Skies and collect Torn Map piece.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 55,
                Act = 4,
                AreaId = "G4_5_1",
                AreaName = "Abandoned Prison",
                ParentWaypointAreaId = "G4_5_1",
                QuestKeywords = new[] { "Abandoned Prison", "Chapel Key", "Goddess of Justice" },
                PrimaryLandmark = "Dungeon entrance down",
                Description = "Collect Chapel Key -> Goddess of Justice (+Flask buff) -> Solitary Confinement.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 56,
                Act = 4,
                AreaId = "G4_5_2",
                AreaName = "Solitary Confinement",
                ParentWaypointAreaId = "G4_5_2",
                QuestKeywords = new[] { "Solitary Confinement", "The Prisoner" },
                PrimaryLandmark = "Boss",
                Description = "Defeat The Prisoner -> return to Kingsmarch.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 57,
                Act = 4,
                AreaId = "G4_1_1",
                AreaName = "Isle of Kin",
                ParentWaypointAreaId = "G4_1_1",
                QuestKeywords = new[] { "Isle of Kin", "Blind Beast", "Goblin" },
                PrimaryLandmark = "Volcanic Warrens",
                Description = "Defeat Blind Beast (+2 Passives) -> enter Volcanic Warrens.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 58,
                Act = 4,
                AreaId = "G4_1_2",
                AreaName = "Volcanic Warrens",
                ParentWaypointAreaId = "G4_1_2",
                QuestKeywords = new[] { "Volcanic Warrens", "Krutog" },
                PrimaryLandmark = "Goblin Arena1",
                Description = "Defeat Krutog, Lord of Kin -> return to Kingsmarch.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 59,
                Act = 4,
                AreaId = "G4_4_1",
                AreaName = "Eye of Hinekora",
                ParentWaypointAreaId = "G4_4_1",
                QuestKeywords = new[] { "Eye of Hinekora", "Silent Hall", "Hinekora" },
                PrimaryLandmark = "Hall of the dead",
                Description = "Complete Hinekora tests (+5% Max Mana) -> enter Halls of the Dead.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 60,
                Act = 4,
                AreaId = "G4_4_2",
                AreaName = "Halls of the Dead",
                ParentWaypointAreaId = "G4_4_2",
                QuestKeywords = new[] { "Halls of the Dead", "Yama", "Tattoo" },
                PrimaryLandmark = "Boss - Yama",
                Description = "Complete 3 Tattoo Trials -> defeat Yama the White -> Trial of the Ancestors.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 61,
                Act = 4,
                AreaId = "G4_4_3",
                AreaName = "Trial of the Ancestors",
                ParentWaypointAreaId = "G4_4_3",
                QuestKeywords = new[] { "Trial of the Ancestors", "Navali" },
                PrimaryLandmark = "Navali",
                Description = "Speak to Navali -> return to Kingsmarch.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 62,
                Act = 4,
                AreaId = "G4_2_1",
                AreaName = "Kedge Bay",
                ParentWaypointAreaId = "G4_2_1",
                QuestKeywords = new[] { "Kedge Bay" },
                PrimaryLandmark = "Journey's end",
                Description = "Collect Torn Map piece -> enter Journey's End.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 63,
                Act = 4,
                AreaId = "G4_2_2",
                AreaName = "Journey's End",
                ParentWaypointAreaId = "G4_2_2",
                QuestKeywords = new[] { "Journey's End", "Hartlin", "Verisium Spikes" },
                PrimaryLandmark = "Boss - Captain Hartlin",
                Description = "Defeat Captain Hartlin & free Freya -> return to Kingsmarch.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 64,
                Act = 4,
                AreaId = "G4_13",
                AreaName = "Plunder's Point",
                ParentWaypointAreaId = "G4_13",
                QuestKeywords = new[] { "Plunder's Point", "Deserted Post" },
                PrimaryLandmark = "Dannig",
                Description = "Optional Karui Archipelago Expedition island.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 65,
                Act = 4,
                AreaId = "G4_8a",
                AreaName = "Arastas",
                ParentWaypointAreaId = "G4_8a",
                QuestKeywords = new[] { "Lorandis" },
                PrimaryLandmark = "Missionary Lorandis",
                Description = "Arastas arrival phase.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 66,
                Act = 4,
                AreaId = "G4_8b",
                AreaName = "Arastas",
                ParentWaypointAreaId = "G4_8b",
                QuestKeywords = new[] { "Arastas", "Torvian", "Morning Bell", "Evening Bell" },
                PrimaryLandmark = "Boss",
                Description = "Ring bells -> defeat Torvian -> enter The Excavation.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 67,
                Act = 4,
                AreaId = "G4_10",
                AreaName = "The Excavation",
                ParentWaypointAreaId = "G4_10",
                QuestKeywords = new[] { "Excavation", "Benedictus" },
                PrimaryLandmark = "Boss",
                Description = "Defeat Benedictus -> talk to The Hooded One.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 68,
                Act = 4,
                AreaId = "G4_11_1b",
                AreaName = "Ngakanu",
                ParentWaypointAreaId = "G4_11_1b",
                QuestKeywords = new[] { "Ngakanu", "Blood Fever" },
                PrimaryLandmark = "Heart of the Tribe",
                Description = "Traverse Ngakanu -> enter Heart of the Tribe.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 69,
                Act = 4,
                AreaId = "G4_11_2",
                AreaName = "Heart of the Tribe",
                ParentWaypointAreaId = "G4_11_2",
                QuestKeywords = new[] { "Heart of the Tribe", "Tavakai" },
                PrimaryLandmark = "Boss",
                Description = "Defeat Tavakai -> Act 4 complete (Interludes)!",
                IsTown = false
            }
        };

        /// <summary>
        /// Verified Interlude 1 (Act 6, Part 1: The Curse of Holten) Speedrun Graph.
        /// </summary>
        public static readonly List<SpeedrunNode> Interlude1Route = new List<SpeedrunNode>
        {
            new SpeedrunNode
            {
                StepIndex = 70,
                Act = 6,
                AreaId = "P1_Town",
                AreaName = "The Refuge",
                ParentWaypointAreaId = "P1_Town",
                QuestKeywords = new[] { "The Refuge", "Renly", "Finn" },
                PrimaryLandmark = "Scorched Farmlands",
                Description = "Interlude 1 town hub -> exit to Scorched Farmlands.",
                IsTown = true
            },
            new SpeedrunNode
            {
                StepIndex = 71,
                Act = 6,
                AreaId = "P1_1",
                AreaName = "Scorched Farmlands",
                ParentWaypointAreaId = "P1_Town",
                QuestKeywords = new[] { "Scorched Farmlands" },
                PrimaryLandmark = "Stones of Serle",
                Description = "Traverse Scorched Farmlands -> Stones of Serle / The Blackwood.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 72,
                Act = 6,
                AreaId = "P1_2",
                AreaName = "Stones of Serle",
                ParentWaypointAreaId = "P1_2",
                QuestKeywords = new[] { "Stones of Serle", "Siora", "Monolith" },
                PrimaryLandmark = "Boss",
                Description = "Activate 6 Monoliths -> defeat boss -> talk to Una.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 73,
                Act = 6,
                AreaId = "P1_3",
                AreaName = "The Blackwood",
                ParentWaypointAreaId = "P1_3",
                QuestKeywords = new[] { "The Blackwood", "Blackwood" },
                PrimaryLandmark = "Holten",
                Description = "Traverse The Blackwood -> enter Holten.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 74,
                Act = 6,
                AreaId = "P1_4",
                AreaName = "Holten",
                ParentWaypointAreaId = "P1_4",
                QuestKeywords = new[] { "Holten", "Ferryman" },
                PrimaryLandmark = "Wolvenhold",
                Description = "Enter Wolvenhold -> enter Holten Estate.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 75,
                Act = 6,
                AreaId = "P1_5",
                AreaName = "Wolvenhold",
                ParentWaypointAreaId = "P1_5",
                QuestKeywords = new[] { "Wolvenhold", "Oswin" },
                PrimaryLandmark = "Boss",
                Description = "Defeat Oswin (+2 Passives).",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 76,
                Act = 6,
                AreaId = "P1_6",
                AreaName = "Holten Estate",
                ParentWaypointAreaId = "P1_6",
                QuestKeywords = new[] { "Holten Estate", "Elswyth", "Wulfric" },
                PrimaryLandmark = "Boss stairs",
                Description = "Defeat Lady Elswyth & Thane Wulfric -> Interlude 2!",
                IsTown = false
            }
        };

        /// <summary>
        /// Verified Interlude 2 (Act 6, Part 2: The Stolen Barya) Speedrun Graph.
        /// Note: P2_1 has has_waypoint=false, so ParentWaypointAreaId = P2_Town.
        /// </summary>
        public static readonly List<SpeedrunNode> Interlude2Route = new List<SpeedrunNode>
        {
            new SpeedrunNode
            {
                StepIndex = 77,
                Act = 6,
                AreaId = "P2_Town",
                AreaName = "The Khari Bazaar",
                ParentWaypointAreaId = "P2_Town",
                QuestKeywords = new[] { "Khari Bazaar", "Bazaar", "Risu" },
                PrimaryLandmark = "The Khari Crossing",
                Description = "Interlude 2 town hub -> exit to The Khari Crossing.",
                IsTown = true
            },
            new SpeedrunNode
            {
                StepIndex = 78,
                Act = 6,
                AreaId = "P2_1",
                AreaName = "The Khari Crossing",
                ParentWaypointAreaId = "P2_Town",
                QuestKeywords = new[] { "Khari Crossing", "Skullmaw" },
                PrimaryLandmark = "The Galai Gates",
                Description = "Clear Skullmaw Stairway (+5% Max Life) -> Pools of Khatal / The Galai Gates.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 79,
                Act = 6,
                AreaId = "P2_2",
                AreaName = "Pools of Khatal",
                ParentWaypointAreaId = "P2_Town",
                QuestKeywords = new[] { "Pools of Khatal", "Khatal" },
                PrimaryLandmark = "Sel Khari Sanctuary",
                Description = "Traverse Pools of Khatal -> Sel Khari Sanctuary.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 80,
                Act = 6,
                AreaId = "P2_3",
                AreaName = "Sel Khari Sanctuary",
                ParentWaypointAreaId = "P2_3",
                QuestKeywords = new[] { "Sel Khari", "Sanctuary" },
                PrimaryLandmark = "Boss",
                Description = "Complete Sel Khari Sanctuary for Sekhema Asala.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 81,
                Act = 6,
                AreaId = "P2_5",
                AreaName = "The Galai Gates",
                ParentWaypointAreaId = "P2_5",
                QuestKeywords = new[] { "Galai Gates" },
                PrimaryLandmark = "Gates end",
                Description = "Traverse The Galai Gates -> enter Qimah.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 82,
                Act = 6,
                AreaId = "P2_6",
                AreaName = "Qimah",
                ParentWaypointAreaId = "P2_6",
                QuestKeywords = new[] { "Qimah", "Seven Pillars", "Jado" },
                PrimaryLandmark = "Pillars - Buff choice",
                Description = "Activate Seven Pillars boon -> enter Qimah Reservoir.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 83,
                Act = 6,
                AreaId = "P2_7",
                AreaName = "Qimah Reservoir",
                ParentWaypointAreaId = "P2_7",
                QuestKeywords = new[] { "Qimah Reservoir", "Azmadi" },
                PrimaryLandmark = "Boss",
                Description = "Defeat Azmadi -> loot Grand Barya -> Interlude 3!",
                IsTown = false
            }
        };

        /// <summary>
        /// Verified Interlude 3 (Act 6, Part 3: Doryani's Contingency) Speedrun Graph.
        /// Note: P3_1 has has_waypoint=false, so ParentWaypointAreaId = P3_Town.
        /// </summary>
        public static readonly List<SpeedrunNode> Interlude3Route = new List<SpeedrunNode>
        {
            new SpeedrunNode
            {
                StepIndex = 84,
                Act = 6,
                AreaId = "P3_Town",
                AreaName = "The Glade",
                ParentWaypointAreaId = "P3_Town",
                QuestKeywords = new[] { "The Glade", "Delwyn", "Hilda" },
                PrimaryLandmark = "Ashen Forest",
                Description = "Interlude 3 town hub -> exit to Ashen Forest.",
                IsTown = true
            },
            new SpeedrunNode
            {
                StepIndex = 85,
                Act = 6,
                AreaId = "P3_1",
                AreaName = "Ashen Forest",
                ParentWaypointAreaId = "P3_Town",
                QuestKeywords = new[] { "Ashen Forest" },
                PrimaryLandmark = "Kriar Village",
                Description = "Traverse Ashen Forest -> enter Kriar Village.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 86,
                Act = 6,
                AreaId = "P3_2",
                AreaName = "Kriar Village",
                ParentWaypointAreaId = "P3_2",
                QuestKeywords = new[] { "Kriar Village", "Lythara" },
                PrimaryLandmark = "Boss",
                Description = "Defeat Lythara (+40 Spirit) -> enter Glacial Tarn.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 87,
                Act = 6,
                AreaId = "P3_3",
                AreaName = "Glacial Tarn",
                ParentWaypointAreaId = "P3_3",
                QuestKeywords = new[] { "Glacial Tarn" },
                PrimaryLandmark = "Howling Caves",
                Description = "Traverse Glacial Tarn -> Howling Caves / Kriar Peaks.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 88,
                Act = 6,
                AreaId = "P3_4",
                AreaName = "Howling Caves",
                ParentWaypointAreaId = "P3_3",
                QuestKeywords = new[] { "Howling Caves", "Abominable Yeti" },
                PrimaryLandmark = "Boss",
                Description = "Defeat Abominable Yeti (+2 Passives).",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 89,
                Act = 6,
                AreaId = "P3_5",
                AreaName = "Kriar Peaks",
                ParentWaypointAreaId = "P3_5",
                QuestKeywords = new[] { "Kriar Peaks" },
                PrimaryLandmark = "Etched Ravine",
                Description = "Traverse Kriar Peaks -> enter Etched Ravine.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 90,
                Act = 6,
                AreaId = "P3_6",
                AreaName = "Etched Ravine",
                ParentWaypointAreaId = "P3_6",
                QuestKeywords = new[] { "Etched Ravine" },
                PrimaryLandmark = "The Cuachic Vault",
                Description = "Traverse Etched Ravine -> enter The Cuachic Vault.",
                IsTown = false
            },
            new SpeedrunNode
            {
                StepIndex = 91,
                Act = 6,
                AreaId = "P3_7",
                AreaName = "The Cuachic Vault",
                ParentWaypointAreaId = "P3_7",
                QuestKeywords = new[] { "Cuachic Vault", "Zelina", "Zolin" },
                PrimaryLandmark = "Boss",
                Description = "Defeat Zelina & Zolin -> Endgame!",
                IsTown = false
            }
        };

        /// <summary>
        /// Unified full-campaign speedrun progression graph across Acts 1 through 4 and Interludes 1 through 3.
        /// </summary>
        public static readonly List<SpeedrunNode> AllActsRoute = Act1Route
            .Concat(Act2Route)
            .Concat(Act3Route)
            .Concat(Act4Route)
            .Concat(Interlude1Route)
            .Concat(Interlude2Route)
            .Concat(Interlude3Route)
            .ToList();

        private static SpeedrunNode _lastMatchedQuestTarget;
        private static string _lockedAct4IslandRoot;
        private static readonly HashSet<string> _completedAct4IslandRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static bool _completedMausoleumThisSession;
        private static bool _completedTombThisSession;
        private static readonly Dictionary<string, (uint AreaHash, Stopwatch Sw)> _bossCorpseSeenTimers =
            new Dictionary<string, (uint, Stopwatch)>(StringComparer.OrdinalIgnoreCase);

        public const long TownReturnDwellHysteresisMs = 30000;
        public const long FieldArrivalTownSuppressionMs = 45000;
        public const long TownFieldBounceWindowMs = 120000;

        public sealed class TownFieldTransitionGuardState
        {
            public string CurrentAreaId { get; set; } = string.Empty;
            public string LastTargetAreaId { get; set; } = string.Empty;
            public string LastAreaQuestSig { get; set; } = string.Empty;
            public string LastTransitionFromAreaId { get; set; } = string.Empty;
            public string LastTransitionToAreaId { get; set; } = string.Empty;
            public string LastTransitionQuestSig { get; set; } = string.Empty;
            public bool LastTransitionWasRouterDirectedToTown { get; set; }
            public long LastTransitionTimeMs { get; set; }
            public string OscillatingPairKey { get; set; } = string.Empty;
            public int OscillatingBounceCount { get; set; }
            public long OscillatingWindowStartMs { get; set; }
            public string LastPairFieldQuestSig { get; set; } = string.Empty;
            public string LastPairTownQuestSig { get; set; } = string.Empty;
            public string LastNonEmptyQuestSig { get; set; } = string.Empty;
            public string LastSuppressedLogKey { get; set; } = string.Empty;
            public long LastSuppressedLogTimeMs { get; set; } = -10_000L;

            public void Reset()
            {
                CurrentAreaId = string.Empty;
                LastTargetAreaId = string.Empty;
                LastAreaQuestSig = string.Empty;
                LastTransitionFromAreaId = string.Empty;
                LastTransitionToAreaId = string.Empty;
                LastTransitionQuestSig = string.Empty;
                LastTransitionWasRouterDirectedToTown = false;
                LastTransitionTimeMs = 0;
                OscillatingPairKey = string.Empty;
                OscillatingBounceCount = 0;
                OscillatingWindowStartMs = 0;
                LastPairFieldQuestSig = string.Empty;
                LastPairTownQuestSig = string.Empty;
                LastNonEmptyQuestSig = string.Empty;
                LastSuppressedLogKey = string.Empty;
                LastSuppressedLogTimeMs = -10_000L;
            }
        }

        private static readonly TownFieldTransitionGuardState _transitionGuardState = new TownFieldTransitionGuardState();
        private static readonly Stopwatch _transitionGuardSw = Stopwatch.StartNew();

        private static string BuildQuestStateSignature(IReadOnlyList<string> questTexts)
        {
            if (questTexts == null || questTexts.Count == 0)
                return string.Empty;

            return string.Join("|", questTexts
                .Where(q => !string.IsNullOrWhiteSpace(q))
                .Select(q => q.Trim())
                .Distinct(StringComparer.Ordinal)
                .OrderBy(q => q, StringComparer.Ordinal));
        }

        private static string MakeOrderedAreaPairKey(string areaA, string areaB)
        {
            string a = NormalizeRouterAreaAlias(areaA ?? string.Empty).Trim();
            string b = NormalizeRouterAreaAlias(areaB ?? string.Empty).Trim();
            return string.Compare(a, b, StringComparison.OrdinalIgnoreCase) <= 0
                ? $"{a}|{b}"
                : $"{b}|{a}";
        }

        private static SpeedrunNode ResolveStayInCurrentAreaNode(
            string curAreaId,
            bool currentAreaIsTown,
            SpeedrunNode referenceNode,
            Func<string, SpeedrunNode> fallbackNodeResolver)
        {
            var resolved = (fallbackNodeResolver ?? FindNodeByAreaNameOrId)?.Invoke(curAreaId);
            if (resolved != null && string.Equals(NormalizeRouterAreaAlias(resolved.AreaId), curAreaId, StringComparison.OrdinalIgnoreCase))
                return resolved;

            int act = referenceNode?.Act ?? (curAreaId.StartsWith("G6_", StringComparison.OrdinalIgnoreCase) ? 6 : curAreaId.StartsWith("G5_", StringComparison.OrdinalIgnoreCase) ? 5 : 1);
            return new SpeedrunNode
            {
                StepIndex = referenceNode?.StepIndex ?? (act >= 5 ? act * 100 : 1),
                Act = act,
                AreaId = curAreaId,
                AreaName = curAreaId,
                ParentWaypointAreaId = curAreaId,
                QuestKeywords = Array.Empty<string>(),
                PrimaryLandmark = string.Empty,
                Description = $"Transition hysteresis stay node for {curAreaId}.",
                IsTown = currentAreaIsTown
            };
        }

        /// <summary>
        /// Prevents Town <-> Field target oscillation (e.g. G5_7 <-> G5_town) across consecutive ticks and area transitions
        /// while allowing genuine new quest progression and non-router-directed Town Portal visits (vendor/stash/death) to resume immediately.
        /// </summary>
        public static SpeedrunNode ApplyTownFieldTransitionGuard(
            TownFieldTransitionGuardState state,
            string currentAreaId,
            bool currentAreaIsTown,
            SpeedrunNode candidateTarget,
            IReadOnlyList<string> questTexts,
            long nowMs,
            Func<string, SpeedrunNode> fallbackNodeResolver = null)
        {
            if (state == null)
                return candidateTarget;

            string curId = NormalizeRouterAreaAlias(currentAreaId ?? string.Empty).Trim();
            string rawSig = BuildQuestStateSignature(questTexts);
            if (!string.IsNullOrEmpty(rawSig))
                state.LastNonEmptyQuestSig = rawSig;
            string effectiveSig = !string.IsNullOrEmpty(rawSig) ? rawSig : state.LastNonEmptyQuestSig;

            if (!string.IsNullOrEmpty(curId))
            {
                if (!string.IsNullOrEmpty(state.CurrentAreaId) &&
                    !string.Equals(state.CurrentAreaId, curId, StringComparison.OrdinalIgnoreCase))
                {
                    string prevArea = state.CurrentAreaId;
                    string prevQuestSig = state.LastAreaQuestSig;
                    bool routerDirectedToTown = currentAreaIsTown &&
                        string.Equals(state.LastTargetAreaId, curId, StringComparison.OrdinalIgnoreCase);

                    string pairKey = MakeOrderedAreaPairKey(prevArea, curId);
                    bool samePairLatchedOrWithinWindow =
                        string.Equals(state.OscillatingPairKey, pairKey, StringComparison.OrdinalIgnoreCase) &&
                        (state.OscillatingBounceCount >= 2 || (nowMs - state.OscillatingWindowStartMs) <= TownFieldBounceWindowMs);

                    bool isBrandNewPairQuest = !string.IsNullOrEmpty(effectiveSig) &&
                        !string.Equals(effectiveSig, state.LastTransitionQuestSig, StringComparison.Ordinal) &&
                        !string.Equals(effectiveSig, state.LastPairFieldQuestSig, StringComparison.Ordinal) &&
                        !string.Equals(effectiveSig, state.LastPairTownQuestSig, StringComparison.Ordinal);

                    bool isImmediateTownBounceOnArrival = !currentAreaIsTown &&
                        candidateTarget != null &&
                        candidateTarget.IsTown &&
                        string.Equals(NormalizeRouterAreaAlias(candidateTarget.AreaId ?? string.Empty).Trim(), prevArea, StringComparison.OrdinalIgnoreCase);

                    if (samePairLatchedOrWithinWindow && (!isBrandNewPairQuest || isImmediateTownBounceOnArrival))
                    {
                        state.OscillatingBounceCount++;
                    }
                    else
                    {
                        state.OscillatingPairKey = pairKey;
                        state.OscillatingBounceCount = 1;
                        state.OscillatingWindowStartMs = nowMs;
                        state.LastPairFieldQuestSig = string.Empty;
                        state.LastPairTownQuestSig = string.Empty;
                    }

                    if (currentAreaIsTown)
                    {
                        if (!string.IsNullOrEmpty(prevQuestSig))
                            state.LastPairFieldQuestSig = prevQuestSig;
                        if (!string.IsNullOrEmpty(effectiveSig))
                            state.LastPairTownQuestSig = effectiveSig;
                    }
                    else
                    {
                        if (!string.IsNullOrEmpty(prevQuestSig))
                            state.LastPairTownQuestSig = prevQuestSig;
                        if (!string.IsNullOrEmpty(effectiveSig))
                            state.LastPairFieldQuestSig = effectiveSig;
                    }

                    state.LastTransitionFromAreaId = prevArea;
                    state.LastTransitionToAreaId = curId;
                    state.LastTransitionQuestSig = effectiveSig;
                    state.LastTransitionWasRouterDirectedToTown = routerDirectedToTown;
                    state.LastTransitionTimeMs = nowMs;
                }

                state.CurrentAreaId = curId;
            }

            if (candidateTarget == null || string.IsNullOrEmpty(curId))
            {
                state.LastAreaQuestSig = effectiveSig;
                if (candidateTarget != null && !string.IsNullOrEmpty(candidateTarget.AreaId))
                    state.LastTargetAreaId = NormalizeRouterAreaAlias(candidateTarget.AreaId).Trim();
                return candidateTarget;
            }

            string candId = NormalizeRouterAreaAlias(candidateTarget.AreaId ?? string.Empty).Trim();
            bool candidateIsDifferentZone = !string.IsNullOrEmpty(candId) &&
                !string.Equals(candId, curId, StringComparison.OrdinalIgnoreCase);

            SpeedrunNode result = candidateTarget;
            if (candidateIsDifferentZone)
            {
                bool isImmediateReverseToPrevious =
                    string.Equals(state.LastTransitionToAreaId, curId, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(state.LastTransitionFromAreaId, candId, StringComparison.OrdinalIgnoreCase);

                bool sameAsTransitionQuest = string.Equals(effectiveSig, state.LastTransitionQuestSig, StringComparison.Ordinal);
                bool sameAsPairQuest = !string.IsNullOrEmpty(effectiveSig) &&
                    (string.Equals(effectiveSig, state.LastPairFieldQuestSig, StringComparison.Ordinal) ||
                     string.Equals(effectiveSig, state.LastPairTownQuestSig, StringComparison.Ordinal));
                bool questUnchanged = string.IsNullOrEmpty(effectiveSig) || sameAsTransitionQuest || sameAsPairQuest;

                long sinceTransitionMs = Math.Max(0, nowMs - state.LastTransitionTimeMs);
                string candPairKey = MakeOrderedAreaPairKey(curId, candId);
                bool confirmedPairRoundTrip =
                    string.Equals(state.OscillatingPairKey, candPairKey, StringComparison.OrdinalIgnoreCase) &&
                    state.OscillatingBounceCount >= 2;

                if (!currentAreaIsTown && candidateTarget.IsTown)
                {
                    if (questUnchanged &&
                        ((isImmediateReverseToPrevious && sinceTransitionMs < FieldArrivalTownSuppressionMs) ||
                         confirmedPairRoundTrip))
                    {
                        string logKey = $"suppress:{curId}->{candId}";
                        if (!string.Equals(state.LastSuppressedLogKey, logKey, StringComparison.OrdinalIgnoreCase) ||
                            (nowMs - state.LastSuppressedLogTimeMs) >= 3_000L)
                        {
                            state.LastSuppressedLogKey = logKey;
                            state.LastSuppressedLogTimeMs = nowMs;
                            Log.WarnFormat("[Poe2CampaignSpeedrunRouter] Suppressing field->town bounce {0} -> {1} (reverse={2}, roundTrip={3}, bounces={4}, elapsedMs={5}).",
                                curId, candId, isImmediateReverseToPrevious, confirmedPairRoundTrip, state.OscillatingBounceCount, sinceTransitionMs);
                        }
                        result = ResolveStayInCurrentAreaNode(curId, false, candidateTarget, fallbackNodeResolver);
                        _lastMatchedQuestTarget = result;
                    }
                }
                else if (currentAreaIsTown && !candidateTarget.IsTown)
                {
                    if (questUnchanged &&
                        isImmediateReverseToPrevious &&
                        state.LastTransitionWasRouterDirectedToTown &&
                        sinceTransitionMs < TownReturnDwellHysteresisMs)
                    {
                        string logKey = $"dwell:{curId}->{candId}";
                        if (!string.Equals(state.LastSuppressedLogKey, logKey, StringComparison.OrdinalIgnoreCase) ||
                            (nowMs - state.LastSuppressedLogTimeMs) >= 3_000L)
                        {
                            state.LastSuppressedLogKey = logKey;
                            state.LastSuppressedLogTimeMs = nowMs;
                            Log.InfoFormat("[Poe2CampaignSpeedrunRouter] Holding town dwell in {0} before returning to {1} (elapsedMs={2}/{3}).",
                                curId, candId, sinceTransitionMs, TownReturnDwellHysteresisMs);
                        }
                        result = ResolveStayInCurrentAreaNode(curId, true, candidateTarget, fallbackNodeResolver);
                        _lastMatchedQuestTarget = result;
                    }
                }
            }

            state.LastAreaQuestSig = effectiveSig;
            state.LastTargetAreaId = NormalizeRouterAreaAlias(result?.AreaId ?? string.Empty).Trim();
            return result;
        }

        /// <summary>
        /// Resets cached quest target and waypoint interaction timers (called on Bot Start).
        /// </summary>
        public static void Reset()
        {
            _lastMatchedQuestTarget = null;
            _lockedAct4IslandRoot = null;
            _completedAct4IslandRoots.Clear();
            _completedMausoleumThisSession = false;
            _completedTombThisSession = false;
            _bossCorpseSeenTimers.Clear();
            _transitionGuardState.Reset();
            _transitionGuardSw.Restart();
            WpInteractSw.Reset();
        }

        private static bool HasBossCorpseSettled(string key, int settleMs = 2500)
        {
            if (string.IsNullOrEmpty(key))
                return false;
            uint curHash = 0;
            try
            {
                if (LokiPoe.IsInGame)
                    curHash = LokiPoe.LocalData.AreaHash;
            }
            catch { }
            if (!_bossCorpseSeenTimers.TryGetValue(key, out var entry) || entry.AreaHash != curHash)
            {
                _bossCorpseSeenTimers[key] = (curHash, Stopwatch.StartNew());
                return false;
            }
            return entry.Sw.ElapsedMilliseconds >= settleMs;
        }

        /// <summary>
        /// Returns true ONLY for canonical coastal landing island AreaIds on Makoru's "Set Sail" Charter Map
        /// (rejecting bonus sub-pins such as G4_5_1Armoury and interior dungeons such as G4_2_2 / G4_5_2).
        /// </summary>
        public static bool IsValidAct4CharterLandingAreaId(string areaId)
        {
            if (string.IsNullOrWhiteSpace(areaId))
                return false;
            string id = areaId.Trim();
            return id.Equals("G4_3_1", StringComparison.OrdinalIgnoreCase) ||
                   id.Equals("G4_7", StringComparison.OrdinalIgnoreCase) ||
                   id.Equals("G4_5_1", StringComparison.OrdinalIgnoreCase) ||
                   id.Equals("G4_1_1", StringComparison.OrdinalIgnoreCase) ||
                   id.Equals("G4_4_1", StringComparison.OrdinalIgnoreCase) ||
                   id.Equals("G4_2_1", StringComparison.OrdinalIgnoreCase) ||
                   id.Equals("G4_13", StringComparison.OrdinalIgnoreCase) ||
                   id.Equals("G4_8a", StringComparison.OrdinalIgnoreCase) ||
                   id.Equals("G4_8b", StringComparison.OrdinalIgnoreCase) ||
                   id.Equals("G4_11_1a", StringComparison.OrdinalIgnoreCase) ||
                   id.Equals("G4_11_1b", StringComparison.OrdinalIgnoreCase);
        }

        private static int GetInterludeIndex(string areaId)
        {
            if (string.IsNullOrEmpty(areaId)) return 0;
            if (areaId.StartsWith("P1_", StringComparison.OrdinalIgnoreCase)) return 1;
            if (areaId.StartsWith("P2_", StringComparison.OrdinalIgnoreCase)) return 2;
            if (areaId.StartsWith("P3_", StringComparison.OrdinalIgnoreCase)) return 3;
            return 0;
        }

        private static string GetAct4IslandRootAreaId(string areaId)
        {
            if (string.IsNullOrEmpty(areaId)) return null;
            if (areaId.Equals("G4_3_2", StringComparison.OrdinalIgnoreCase)) return "G4_3_1";
            if (areaId.Equals("G4_5_2", StringComparison.OrdinalIgnoreCase)) return "G4_5_1";
            if (areaId.Equals("G4_1_2", StringComparison.OrdinalIgnoreCase)) return "G4_1_1";
            if (areaId.Equals("G4_4_2", StringComparison.OrdinalIgnoreCase) || areaId.Equals("G4_4_3", StringComparison.OrdinalIgnoreCase)) return "G4_4_1";
            if (areaId.Equals("G4_2_2", StringComparison.OrdinalIgnoreCase)) return "G4_2_1";
            if (areaId.Equals("G4_10", StringComparison.OrdinalIgnoreCase)) return "G4_8b";
            if (areaId.Equals("G4_11_2", StringComparison.OrdinalIgnoreCase)) return "G4_11_1b";
            return null;
        }

        /// <summary>
        /// Returns the canonical Act 4 island chain root AreaId for both root landing zones and child sub-zones.
        /// </summary>
        public static string GetAct4IslandChainRoot(string areaId)
        {
            if (string.IsNullOrWhiteSpace(areaId)) return null;
            string norm = NormalizeRouterAreaAlias(areaId.Trim());
            if (norm.Equals("G4_3_1", StringComparison.OrdinalIgnoreCase) || norm.Equals("G4_3_2", StringComparison.OrdinalIgnoreCase))
                return "G4_3_1";
            if (norm.Equals("G4_7", StringComparison.OrdinalIgnoreCase))
                return "G4_7";
            if (norm.Equals("G4_5_1", StringComparison.OrdinalIgnoreCase) || norm.Equals("G4_5_2", StringComparison.OrdinalIgnoreCase))
                return "G4_5_1";
            if (norm.Equals("G4_1_1", StringComparison.OrdinalIgnoreCase) || norm.Equals("G4_1_2", StringComparison.OrdinalIgnoreCase))
                return "G4_1_1";
            if (norm.Equals("G4_4_1", StringComparison.OrdinalIgnoreCase) || norm.Equals("G4_4_2", StringComparison.OrdinalIgnoreCase) || norm.Equals("G4_4_3", StringComparison.OrdinalIgnoreCase))
                return "G4_4_1";
            if (norm.Equals("G4_2_1", StringComparison.OrdinalIgnoreCase) || norm.Equals("G4_2_2", StringComparison.OrdinalIgnoreCase))
                return "G4_2_1";
            if (norm.Equals("G4_13", StringComparison.OrdinalIgnoreCase))
                return "G4_13";
            if (norm.Equals("G4_8a", StringComparison.OrdinalIgnoreCase) || norm.Equals("G4_8b", StringComparison.OrdinalIgnoreCase) || norm.Equals("G4_10", StringComparison.OrdinalIgnoreCase))
                return "G4_8b";
            if (norm.Equals("G4_11_1a", StringComparison.OrdinalIgnoreCase) || norm.Equals("G4_11_1b", StringComparison.OrdinalIgnoreCase) || norm.Equals("G4_11_2", StringComparison.OrdinalIgnoreCase))
                return "G4_11_1b";
            return null;
        }

        private static string GetAct4IslandTerminalAreaId(string chainRoot)
        {
            if (string.IsNullOrEmpty(chainRoot)) return null;
            if (chainRoot.Equals("G4_3_1", StringComparison.OrdinalIgnoreCase)) return "G4_3_2";
            if (chainRoot.Equals("G4_7", StringComparison.OrdinalIgnoreCase)) return "G4_7";
            if (chainRoot.Equals("G4_5_1", StringComparison.OrdinalIgnoreCase)) return "G4_5_2";
            if (chainRoot.Equals("G4_1_1", StringComparison.OrdinalIgnoreCase)) return "G4_1_2";
            if (chainRoot.Equals("G4_4_1", StringComparison.OrdinalIgnoreCase)) return "G4_4_3";
            if (chainRoot.Equals("G4_2_1", StringComparison.OrdinalIgnoreCase)) return "G4_2_2";
            if (chainRoot.Equals("G4_13", StringComparison.OrdinalIgnoreCase)) return "G4_13";
            if (chainRoot.Equals("G4_8b", StringComparison.OrdinalIgnoreCase)) return "G4_10";
            if (chainRoot.Equals("G4_11_1b", StringComparison.OrdinalIgnoreCase)) return "G4_11_2";
            return null;
        }

        public static void MarkAct4IslandChainCompleted(string areaOrRootId)
        {
            string root = GetAct4IslandChainRoot(areaOrRootId);
            if (string.IsNullOrEmpty(root)) return;
            _completedAct4IslandRoots.Add(root);
            if (string.Equals(_lockedAct4IslandRoot, root, StringComparison.OrdinalIgnoreCase))
                _lockedAct4IslandRoot = null;
        }

        public static bool IsAct4IslandChainComplete(
            string areaOrRootId,
            HashSet<string> availableWps = null,
            IReadOnlyList<string> allQuestTexts = null,
            IReadOnlyList<string> fieldQuestTexts = null,
            string curAreaId = null)
        {
            string root = GetAct4IslandChainRoot(areaOrRootId);
            if (string.IsNullOrEmpty(root)) return false;

            availableWps ??= GetAvailableWaypointAreaIds();
            allQuestTexts ??= GetActiveQuestTrackerTexts();
            fieldQuestTexts ??= allQuestTexts
                .Where(q => !q.Contains("offered you a reward", StringComparison.OrdinalIgnoreCase) &&
                            !q.Contains(": Return to ", StringComparison.OrdinalIgnoreCase) &&
                            !q.Contains("Hideout", StringComparison.OrdinalIgnoreCase))
                .ToList();
            curAreaId = NormalizeRouterAreaAlias(curAreaId ?? LokiPoe.CurrentWorldArea?.Id ?? string.Empty);

            var chainNodes = Act4Route
                .Where(n => !n.IsTown && string.Equals(GetAct4IslandChainRoot(n.AreaId), root, StringComparison.OrdinalIgnoreCase))
                .OrderBy(n => n.StepIndex)
                .ToList();
            if (chainNodes.Count == 0) return false;

            string combinedField = string.Join(" ", fieldQuestTexts);
            bool hasExplicitChainFieldQuest = chainNodes.Any(n =>
                n.QuestKeywords != null &&
                n.QuestKeywords.Any(kw => combinedField.Contains(kw, StringComparison.OrdinalIgnoreCase)));

            // Live terminal-boss / summon completion checks inside the terminal sub-zone
            string terminalAreaId = GetAct4IslandTerminalAreaId(root);
            if (!string.IsNullOrEmpty(terminalAreaId) &&
                string.Equals(curAreaId, terminalAreaId, StringComparison.OrdinalIgnoreCase))
            {
                bool terminalDoneInZone = false;
                if (root.Equals("G4_5_1", StringComparison.OrdinalIgnoreCase) &&
                    LokiPoe.ObjectManager.Objects.Any(o => o != null && o.IsValid && !o.IsTargetable &&
                        (o.Metadata ?? string.Empty).Contains("HoodedMentorSolitaryConfinementSummon", StringComparison.OrdinalIgnoreCase)))
                {
                    terminalDoneInZone = true;
                }
                else
                {
                    var terminalNode = chainNodes.Last();
                    bool bossCorpsePresent = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                        .Any(m => m != null && m.IsValid && m.IsDead && m.Rarity == Rarity.Unique &&
                                  ((terminalNode.QuestKeywords != null &&
                                    terminalNode.QuestKeywords.Any(kw => (m.Name ?? string.Empty).Contains(kw, StringComparison.OrdinalIgnoreCase))) ||
                                   (!string.IsNullOrEmpty(terminalNode.PrimaryLandmark) &&
                                    (m.Name ?? string.Empty).Contains(terminalNode.PrimaryLandmark, StringComparison.OrdinalIgnoreCase))));
                    bool explicitReturn = allQuestTexts.Any(q =>
                        !q.Contains("Hideout", StringComparison.OrdinalIgnoreCase) &&
                        (q.Contains("Return to Kingsmarch", StringComparison.OrdinalIgnoreCase) ||
                         q.Contains("Return to Kanu", StringComparison.OrdinalIgnoreCase) ||
                         q.Contains("Return to Makoru", StringComparison.OrdinalIgnoreCase)));
                    bool bossCorpseSettled = bossCorpsePresent && HasBossCorpseSettled("Act4:" + terminalAreaId, 2500);
                    if ((bossCorpseSettled || explicitReturn) && !hasExplicitChainFieldQuest)
                        terminalDoneInZone = true;
                }

                if (terminalDoneInZone)
                {
                    MarkAct4IslandChainCompleted(root);
                    return true;
                }
            }

            if (_completedAct4IslandRoots.Contains(root) && !hasExplicitChainFieldQuest)
                return true;

            // Once Arastas/Ngakanu finale is unlocked, Torn Map search islands without explicit active quest keywords are complete
            bool finaleUnlocked =
                availableWps.Contains("G4_8a") || availableWps.Contains("G4_8b") ||
                availableWps.Contains("G4_10") || availableWps.Contains("G4_11_1a") || availableWps.Contains("G4_11_1b") ||
                availableWps.Contains("G4_11_2") ||
                combinedField.Contains("Arastas", StringComparison.OrdinalIgnoreCase) ||
                combinedField.Contains("Lorandis", StringComparison.OrdinalIgnoreCase) ||
                combinedField.Contains("Torvian", StringComparison.OrdinalIgnoreCase) ||
                combinedField.Contains("Excavation", StringComparison.OrdinalIgnoreCase) ||
                combinedField.Contains("Ngakanu", StringComparison.OrdinalIgnoreCase) ||
                combinedField.Contains("Heart of the Tribe", StringComparison.OrdinalIgnoreCase) ||
                combinedField.Contains("Tavakai", StringComparison.OrdinalIgnoreCase);

            if (finaleUnlocked &&
                (root.Equals("G4_3_1", StringComparison.OrdinalIgnoreCase) ||
                 root.Equals("G4_7", StringComparison.OrdinalIgnoreCase) ||
                 root.Equals("G4_1_1", StringComparison.OrdinalIgnoreCase) ||
                 root.Equals("G4_4_1", StringComparison.OrdinalIgnoreCase) ||
                 root.Equals("G4_2_1", StringComparison.OrdinalIgnoreCase)) &&
                !hasExplicitChainFieldQuest)
            {
                return true;
            }

            // Prior-session completion: terminal sub-zone WP is already unlocked and no quest in the tracker references this island chain
            // (never auto-complete while standing inside the terminal zone itself or for G4_8b/G4_10 whose entrance WP unlocks before Benedictus)
            if (!string.IsNullOrEmpty(terminalAreaId) &&
                !string.Equals(curAreaId, terminalAreaId, StringComparison.OrdinalIgnoreCase) &&
                !root.Equals("G4_8b", StringComparison.OrdinalIgnoreCase) &&
                availableWps.Contains(terminalAreaId) &&
                fieldQuestTexts.Count > 0 &&
                !hasExplicitChainFieldQuest)
            {
                MarkAct4IslandChainCompleted(root);
                return true;
            }

            // Once Ngakanu (G4_11_1a/b) or Heart of the Tribe (G4_11_2) is unlocked, Arastas/The Excavation (G4_8b) is guaranteed complete.
            if (root.Equals("G4_8b", StringComparison.OrdinalIgnoreCase) &&
                !hasExplicitChainFieldQuest &&
                (availableWps.Contains("G4_11_1a") || availableWps.Contains("G4_11_1b") || availableWps.Contains("G4_11_2")))
            {
                MarkAct4IslandChainCompleted(root);
                return true;
            }

            return false;
        }

        public static void MarkCemeterySubZoneCompleted(string areaId)
        {
            if (string.Equals(areaId, "G1_8", StringComparison.OrdinalIgnoreCase))
                _completedMausoleumThisSession = true;
            else if (string.Equals(areaId, "G1_9", StringComparison.OrdinalIgnoreCase))
                _completedTombThisSession = true;
        }

        /// <summary>
        /// Dynamically determines the active Act 1 Cemetery of the Eternals (G1_7) progression stage:
        /// Mausoleum of the Praetor (G1_8) -> Tomb of the Consort (G1_9) -> Memorial Gate / Lachlann (G1_7).
        /// </summary>
        public static void GetCemeteryProgressionStage(out bool needMausoleum, out bool needTomb, out bool readyForMemorialGate)
        {
            var availableWps = GetAvailableWaypointAreaIds();
            if (availableWps.Any(w =>
                    w.Equals("G1_11", StringComparison.OrdinalIgnoreCase) ||
                    w.Equals("G1_12", StringComparison.OrdinalIgnoreCase) ||
                    w.Equals("G1_13_1", StringComparison.OrdinalIgnoreCase) ||
                    w.Equals("G1_13_2", StringComparison.OrdinalIgnoreCase) ||
                    w.Equals("G1_14", StringComparison.OrdinalIgnoreCase) ||
                    w.Equals("G1_15", StringComparison.OrdinalIgnoreCase) ||
                    w.StartsWith("G2_", StringComparison.OrdinalIgnoreCase) ||
                    w.StartsWith("G3_", StringComparison.OrdinalIgnoreCase) ||
                    w.StartsWith("G4_", StringComparison.OrdinalIgnoreCase) ||
                    (EnableLegacyInterludeRoutes && w.StartsWith("P", StringComparison.OrdinalIgnoreCase))) ||
                HasUnlockedAct5Or6Waypoint(availableWps))
            {
                _completedMausoleumThisSession = true;
                _completedTombThisSession = true;
                needMausoleum = false;
                needTomb = false;
                readyForMemorialGate = true;
                return;
            }

            string curAreaId = LokiPoe.CurrentWorldArea?.Id ?? string.Empty;
            if (curAreaId.Equals("G1_8", StringComparison.OrdinalIgnoreCase))
            {
                bool dravenDead = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                    .Any(m => m != null && m.IsValid && m.IsDead && m.Rarity == Rarity.Unique &&
                              ((m.Name ?? string.Empty).Contains("Draven", StringComparison.OrdinalIgnoreCase) ||
                               (m.Name ?? string.Empty).Contains("Praetor", StringComparison.OrdinalIgnoreCase)));
                if (dravenDead && HasBossCorpseSettled("G1_8:Draven", 2500))
                    _completedMausoleumThisSession = true;
            }
            else if (curAreaId.Equals("G1_9", StringComparison.OrdinalIgnoreCase))
            {
                bool asiniaDead = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                    .Any(m => m != null && m.IsValid && m.IsDead && m.Rarity == Rarity.Unique &&
                              ((m.Name ?? string.Empty).Contains("Asinia", StringComparison.OrdinalIgnoreCase) ||
                               (m.Name ?? string.Empty).Contains("Consort", StringComparison.OrdinalIgnoreCase)));
                if (asiniaDead && HasBossCorpseSettled("G1_9:Asinia", 2500))
                    _completedTombThisSession = true;
            }
            else if (curAreaId.Equals("G1_7", StringComparison.OrdinalIgnoreCase))
            {
                bool huntingGroundsOpen = LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                    .Any(t => t != null && t.IsValid && t.IsTargetable &&
                              (t.Name ?? string.Empty).Contains("Hunting Grounds", StringComparison.OrdinalIgnoreCase)) ||
                    LokiPoe.ObjectManager.GetObjectsByType<TriggerableBlockage>()
                        .Any(b => b != null && b.IsValid && b.IsOpened &&
                                  ((b.Name ?? string.Empty).Contains("Memorial", StringComparison.OrdinalIgnoreCase) ||
                                   (b.Metadata ?? string.Empty).Contains("MemorialGate", StringComparison.OrdinalIgnoreCase)));
                if (huntingGroundsOpen)
                {
                    _completedMausoleumThisSession = true;
                    _completedTombThisSession = true;
                    needMausoleum = false;
                    needTomb = false;
                    readyForMemorialGate = true;
                    return;
                }
            }

            var questTexts = GetActiveQuestTrackerTexts();
            try
            {
                var qStates = LokiPoe.InGameState.GetCurrentQuestStates();
                if (qStates != null)
                {
                    foreach (var kv in qStates)
                    {
                        string qpt = kv.Value.Value?.QuestProgressText;
                        if (!string.IsNullOrWhiteSpace(qpt))
                            questTexts.Add(qpt);
                    }
                }
            }
            catch { }

            bool hasPraetorKeyItem = false;
            bool hasConsortKeyItem = false;
            try
            {
                var invItems = LokiPoe.InstanceInfo.GetPlayerInventoryItemsBySlot(InventorySlot.Main);
                if (invItems != null)
                {
                    foreach (var item in invItems)
                    {
                        if (item == null || !item.IsValid) continue;
                        string iname = item.FullName ?? item.Name ?? string.Empty;
                        string imeta = item.Metadata ?? string.Empty;
                        if (iname.Contains("Draven", StringComparison.OrdinalIgnoreCase) ||
                            iname.Contains("Praetor", StringComparison.OrdinalIgnoreCase) ||
                            imeta.Contains("Praetor", StringComparison.OrdinalIgnoreCase))
                            hasPraetorKeyItem = true;
                        if (iname.Contains("Asinia", StringComparison.OrdinalIgnoreCase) ||
                            iname.Contains("Consort", StringComparison.OrdinalIgnoreCase) ||
                            imeta.Contains("Consort", StringComparison.OrdinalIgnoreCase))
                            hasConsortKeyItem = true;
                    }
                }
            }
            catch { }

            if (hasPraetorKeyItem)
                _completedMausoleumThisSession = true;
            if (hasConsortKeyItem)
                _completedTombThisSession = true;

            string combined = string.Join(" ", questTexts);
            bool mentionsMausoleum = combined.Contains("Mausoleum", StringComparison.OrdinalIgnoreCase) ||
                                     combined.Contains("Draven", StringComparison.OrdinalIgnoreCase) ||
                                     combined.Contains("Praetor", StringComparison.OrdinalIgnoreCase);
            bool mentionsTomb = combined.Contains("Tomb", StringComparison.OrdinalIgnoreCase) ||
                                combined.Contains("Asinia", StringComparison.OrdinalIgnoreCase) ||
                                combined.Contains("Consort", StringComparison.OrdinalIgnoreCase);
            bool mentionsGateOrLachlann = combined.Contains("Memorial Gate", StringComparison.OrdinalIgnoreCase) ||
                                          combined.Contains("Lachlann", StringComparison.OrdinalIgnoreCase) ||
                                          combined.Contains("Hunting Grounds", StringComparison.OrdinalIgnoreCase);

            if (mentionsGateOrLachlann && !mentionsMausoleum && !mentionsTomb)
            {
                _completedMausoleumThisSession = true;
                _completedTombThisSession = true;
                needMausoleum = false;
                needTomb = false;
                readyForMemorialGate = true;
                return;
            }

            if (mentionsTomb && !mentionsMausoleum)
                _completedMausoleumThisSession = true;
            else if (mentionsMausoleum && !mentionsTomb && _completedTombThisSession)
                needTomb = false;

            needMausoleum = !_completedMausoleumThisSession && !(mentionsTomb && !mentionsMausoleum);
            needTomb = !_completedTombThisSession && !(mentionsMausoleum && !mentionsTomb && hasPraetorKeyItem);
            readyForMemorialGate = !needMausoleum && !needTomb;
        }

        private static string NormalizeRouterAreaAlias(string areaId)
        {
            if (string.IsNullOrWhiteSpace(areaId)) return areaId;
            if (areaId.Equals("G2_12_1", StringComparison.OrdinalIgnoreCase) || areaId.Equals("G2_12_2", StringComparison.OrdinalIgnoreCase))
                return "G2_12";
            if (areaId.Equals("G4_11_1a", StringComparison.OrdinalIgnoreCase))
                return "G4_11_1b";
            return areaId;
        }

        /// <summary>
        /// Reads active quest text from the minimap tracker + unlocked waypoints to determine current speedrun target node.
        /// Evaluates across all campaign acts (Act 1-4 + Interludes) in reverse order (highest progress first),
        /// scoped to prevent backward cross-act/interlude side-quest bleed.
        /// </summary>
        /// <summary>
        /// Determines whether a campaign turn-in phrase for the given act requires routing back to that act's town.
        /// Never routes back to town when the named NPC is already present in the current field zone
        /// (e.g., Una in The Grim Tangle G1_6, Asala/Zarka in Act 2, Alva/Doryani/Servi in Act 3, or Makoru/Kanu/Hooded One/Doryani in Act 4).
        /// </summary>
        public static bool ShouldRouteToTownForTurnIn(
            int act,
            IReadOnlyCollection<string> questTexts,
            Func<string, bool> hasFieldNpc)
        {
            if (questTexts == null || questTexts.Count == 0)
                return false;
            hasFieldNpc ??= _ => false;

            bool Matches(params string[] phrases) => questTexts.Any(q =>
                q != null &&
                !q.Contains("offered you a reward", StringComparison.OrdinalIgnoreCase) &&
                !q.Contains("Hideout", StringComparison.OrdinalIgnoreCase) &&
                !q.Contains("Speak to Ange", StringComparison.OrdinalIgnoreCase) &&
                phrases.Any(p => q.Contains(p, StringComparison.OrdinalIgnoreCase)));

            switch (act)
            {
                case 1:
                    if (Matches("Return to Clearfell Encampment"))
                        return true;
                    if (Matches("Speak to the Hooded One", "Talk to the Hooded One", "Return to the Hooded One") && !hasFieldNpc("Hooded One"))
                        return true;
                    if (Matches("Speak to Una", "Return to Una") && !hasFieldNpc("Una"))
                        return true;
                    if (Matches("Speak to Renly", "Return to Renly") && !hasFieldNpc("Renly"))
                        return true;
                    return false;

                case 2:
                    if (Matches("Return to the Ardura Caravan"))
                        return true;
                    if (Matches("Speak to Asala", "Talk to Asala", "Return to Asala") && !hasFieldNpc("Asala"))
                        return true;
                    if (Matches("Speak to Zarka", "Talk to Zarka", "Return to Zarka") && !hasFieldNpc("Zarka"))
                        return true;
                    return false;

                case 3:
                    if (Matches("Return to the Ziggurat Encampment", "Return to the Encampment"))
                        return true;
                    if (Matches("Speak to Doryani", "Talk to Doryani", "Return to Doryani") && !hasFieldNpc("Doryani"))
                        return true;
                    if (Matches("Talk to Servi", "Speak to Servi", "Return to Servi") && !hasFieldNpc("Servi"))
                        return true;
                    return false;

                case 4:
                    if (Matches("Return to Kingsmarch"))
                        return true;
                    if (Matches("Return to Makoru", "Speak to Makoru", "Talk to Makoru") && !hasFieldNpc("Makoru"))
                        return true;
                    if (Matches("Return to Kanu", "Speak to Kanu", "Talk to Kanu") && !hasFieldNpc("Kanu"))
                        return true;
                    if (Matches("Speak to the Hooded One", "Talk to the Hooded One", "Return to the Hooded One") && !hasFieldNpc("Hooded One"))
                        return true;
                    if (Matches("Speak to Doryani", "Talk to Doryani", "Return to Doryani") && !hasFieldNpc("Doryani"))
                        return true;
                    return false;

                default:
                    return false;
            }
        }

        /// <summary>
        /// Backwards-compatible wrapper for Act 1 town turn-in routing.
        /// </summary>
        public static bool ShouldRouteToAct1TownForTurnIn(
            IReadOnlyCollection<string> questTexts,
            Func<string, bool> hasFieldNpc)
        {
            return ShouldRouteToTownForTurnIn(1, questTexts, hasFieldNpc);
        }

        public static SpeedrunNode GetCurrentSpeedrunTarget()
        {
            if (ForbiddenRitesSettings.Instance.EnableDedicatedFarm &&
                LokiPoe.Me != null &&
                LokiPoe.Me.Level < ForbiddenRitesSettings.Instance.DedicatedFarmTargetLevel)
            {
                return null;
            }
            var availableWps = GetAvailableWaypointAreaIds();
            var questTexts = GetActiveQuestTrackerTexts();
            var curWorldArea = LokiPoe.CurrentWorldArea;
            string curAreaId = NormalizeRouterAreaAlias(curWorldArea?.Id ?? string.Empty);
            if (curWorldArea?.IsMap == true ||
                curAreaId.Equals("G_Endgame_Town", StringComparison.OrdinalIgnoreCase) ||
                availableWps.Contains("G_Endgame_Town"))
                return null;

            int curAct = curWorldArea?.Act ?? 0;
            bool isHideout = curWorldArea?.IsHideoutArea ?? false;
            bool isTown = (curWorldArea?.IsTown == true) ||
                          curAreaId.EndsWith("_town", StringComparison.OrdinalIgnoreCase) ||
                          IsConfiguredAct5Or6Town(curAreaId);

            var rawTarget = ResolveRawSpeedrunTarget(availableWps, questTexts, curAreaId, curAct, isHideout);
            var guardedTarget = ApplyTownFieldTransitionGuard(
                _transitionGuardState,
                curAreaId,
                isTown,
                rawTarget,
                questTexts,
                _transitionGuardSw.ElapsedMilliseconds,
                FindNodeByAreaNameOrId);
            if (guardedTarget != null &&
                (rawTarget == null || !string.Equals(guardedTarget.AreaId, rawTarget.AreaId, StringComparison.OrdinalIgnoreCase)))
            {
                _lastMatchedQuestTarget = guardedTarget;
            }
            return guardedTarget;
        }

        private static SpeedrunNode ResolveRawSpeedrunTarget(
            HashSet<string> availableWps,
            List<string> questTexts,
            string curAreaId,
            int curAct,
            bool isHideout)
        {
            int curInterlude = (EnableLegacyInterludeRoutes && curAct == 6) ? GetInterludeIndex(curAreaId) : 0;

            // Invalidate cached quest target whenever the player advances into a later Act or different Interlude,
            // or if cached target is a legacy Interlude node while EnableLegacyInterludeRoutes is disabled.
            if (_lastMatchedQuestTarget != null && !EnableLegacyInterludeRoutes && IsLegacyInterludeNode(_lastMatchedQuestTarget))
                _lastMatchedQuestTarget = null;
            if (_lastMatchedQuestTarget != null && curAct >= 1 && curAct <= 6 && !isHideout)
            {
                bool staleAct = _lastMatchedQuestTarget.Act < curAct;
                bool staleInterlude = EnableLegacyInterludeRoutes && curAct == 6 && curInterlude > 0 &&
                    _lastMatchedQuestTarget.Act == 6 &&
                    GetInterludeIndex(_lastMatchedQuestTarget.AreaId) != curInterlude;
                if (staleAct || staleInterlude)
                    _lastMatchedQuestTarget = null;
            }

            // 0. Universal main-quest town-turn-in check across all Acts & Interludes BEFORE field keyword matching.
            // Never hijack on optional side-quest reward turn-ins ("offered you a reward"), Hideout/Ange quests,
            // or when the target NPC is already in the current field zone.
            var fieldQuestTexts = questTexts
                .Where(q => !q.Contains("offered you a reward", StringComparison.OrdinalIgnoreCase) &&
                            !q.Contains(": Return to ", StringComparison.OrdinalIgnoreCase) &&
                            !q.Contains("Hideout", StringComparison.OrdinalIgnoreCase))
                .ToList();

            string activeIncompleteAct4Root = null;
            if (curAct == 4 && !isHideout && !string.IsNullOrEmpty(curAreaId) &&
                !curAreaId.Equals("G4_town", StringComparison.OrdinalIgnoreCase))
            {
                string curRoot = GetAct4IslandChainRoot(curAreaId);
                if (!string.IsNullOrEmpty(curRoot) &&
                    !IsAct4IslandChainComplete(curRoot, availableWps, questTexts, fieldQuestTexts, curAreaId))
                {
                    _lockedAct4IslandRoot = curRoot;
                    activeIncompleteAct4Root = curRoot;
                }
            }
            else if (!string.IsNullOrEmpty(_lockedAct4IslandRoot))
            {
                if (curAct != 4 || IsAct4IslandChainComplete(_lockedAct4IslandRoot, availableWps, questTexts, fieldQuestTexts, curAreaId))
                    _lockedAct4IslandRoot = null;
                else
                    activeIncompleteAct4Root = _lockedAct4IslandRoot;
            }

            string targetTownAreaId = null;
            if (!isHideout)
            {
                bool hasAct5Or6Wp = HasUnlockedAct5Or6Waypoint(availableWps);
                bool hasLaterInterludeWp = EnableLegacyInterludeRoutes && availableWps.Any(w => w.StartsWith("P", StringComparison.OrdinalIgnoreCase));
                bool inAct1Scope = curAct <= 1 && !hasAct5Or6Wp && !hasLaterInterludeWp && !availableWps.Any(w => w.StartsWith("G2_", StringComparison.OrdinalIgnoreCase) || w.StartsWith("G3_", StringComparison.OrdinalIgnoreCase) || w.StartsWith("G4_", StringComparison.OrdinalIgnoreCase));
                bool inAct2Scope = curAct == 2 && !(EnableLegacyInterludeRoutes && curAreaId.StartsWith("P2_", StringComparison.OrdinalIgnoreCase)) && !hasAct5Or6Wp && !hasLaterInterludeWp && !availableWps.Any(w => w.StartsWith("G3_", StringComparison.OrdinalIgnoreCase) || w.StartsWith("G4_", StringComparison.OrdinalIgnoreCase));
                bool inAct3Scope = curAct == 3 && !hasAct5Or6Wp && !hasLaterInterludeWp && !availableWps.Any(w => w.StartsWith("G4_", StringComparison.OrdinalIgnoreCase));
                bool inAct4Scope = curAct == 4 && !hasAct5Or6Wp && !hasLaterInterludeWp;

                bool HasTurnInPhrase(params string[] phrases) => questTexts.Any(q =>
                    !q.Contains("offered you a reward", StringComparison.OrdinalIgnoreCase) &&
                    !q.Contains("Hideout", StringComparison.OrdinalIgnoreCase) &&
                    !q.Contains("Speak to Ange", StringComparison.OrdinalIgnoreCase) &&
                    phrases.Any(p => q.Contains(p, StringComparison.OrdinalIgnoreCase)));

                bool HasFieldNpc(string npcSubstr) =>
                    !curAreaId.EndsWith("_town", StringComparison.OrdinalIgnoreCase) &&
                    !curAreaId.EndsWith("_Town", StringComparison.OrdinalIgnoreCase) &&
                    LokiPoe.ObjectManager.GetObjectsByType<DreamPoeBot.Loki.Game.Objects.Npc>()
                        .Any(n => n != null && n.IsValid && n.IsTargetable &&
                                  (n.Name ?? string.Empty).Contains(npcSubstr, StringComparison.OrdinalIgnoreCase));

                if (inAct1Scope && ShouldRouteToTownForTurnIn(1, questTexts, HasFieldNpc))
                    targetTownAreaId = "G1_town";
                else if (inAct2Scope && ShouldRouteToTownForTurnIn(2, questTexts, HasFieldNpc))
                    targetTownAreaId = "G2_town";
                else if (inAct3Scope &&
                         ((!availableWps.Contains("G3_12") &&
                           !curAreaId.Equals("G3_12", StringComparison.OrdinalIgnoreCase) &&
                           !curAreaId.Equals("G3_6_2", StringComparison.OrdinalIgnoreCase) &&
                           (HasTurnInPhrase("Return to Alva") || HasTurnInPhrase("find Alva") || HasTurnInPhrase("Talk to Alva")) &&
                           !HasFieldNpc("Alva")) ||
                          ShouldRouteToTownForTurnIn(3, questTexts, HasFieldNpc)))
                    targetTownAreaId = "G3_town";

                // Act 3 "Enter the Time Portal" / "Enter Utzaal in the past": route straight to Utzaal (G3_14)
                // even if the UI QuestTracker omits it or a side quest mentions "Drowned City".
                if (inAct3Scope && !availableWps.Contains("G3_14"))
                {
                    KeyValuePair<DatQuestWrapper, DatQuestStateWrapper> vaalKv = default;
                    LokiPoe.InGameState.GetCurrentQuestStates()?.TryGetValue("SearchForTheVaalRepository", out vaalKv);
                    string vaalProg = vaalKv.Value?.QuestProgressText ?? string.Empty;
                    bool isSunkenCityReveal =
                        vaalProg.Contains("Sunken City", StringComparison.OrdinalIgnoreCase) ||
                        vaalProg.Contains("southwestern stairs", StringComparison.OrdinalIgnoreCase) ||
                        vaalProg.Contains("lowered the water", StringComparison.OrdinalIgnoreCase);
                    bool timePortalReady = questTexts.Any(q => q.Contains("Time Portal", StringComparison.OrdinalIgnoreCase)) ||
                        (vaalKv.Value != null && vaalKv.Value.Id != 0 && vaalKv.Value.Id != 255 && !isSunkenCityReveal &&
                         (vaalProg.Contains("Time Portal", StringComparison.OrdinalIgnoreCase) ||
                          vaalProg.Contains("Utzaal", StringComparison.OrdinalIgnoreCase)));
                    if (timePortalReady)
                    {
                        var utzaalNode = AllActsRoute.FirstOrDefault(n => !n.IsTown && n.AreaId.Equals("G3_14", StringComparison.OrdinalIgnoreCase));
                        if (utzaalNode != null)
                        {
                            if (_lastMatchedQuestTarget == null || _lastMatchedQuestTarget.AreaId != utzaalNode.AreaId)
                            {
                                Log.InfoFormat("[Poe2CampaignSpeedrunRouter] Act 3 Time Portal active -> Target: {0} ({1}) [Act {2}]",
                                    utzaalNode.AreaName, utzaalNode.AreaId, utzaalNode.Act);
                            }
                            _lastMatchedQuestTarget = utzaalNode;
                            return utzaalNode;
                        }
                    }

                    // Act 3 "Return to Jungle Ruins and activate the Stone Altar" (SearchForTheVaalRepository=35)
                    // is filtered out of fieldQuestTexts by ": Return to ", so match it explicitly here before
                    // falling back to furthest-unlocked G3_6_2 (Jiquani's Sanctum).
                    if (!availableWps.Contains("G3_2_2") &&
                        ShouldReturnToJungleRuinsForStoneAltar(vaalKv.Value?.Id ?? 0, vaalKv.Value?.QuestStateText, vaalProg, questTexts))
                    {
                        var jungleNode = AllActsRoute.FirstOrDefault(n => !n.IsTown && n.AreaId.Equals("G3_3", StringComparison.OrdinalIgnoreCase));
                        if (jungleNode != null)
                        {
                            if (_lastMatchedQuestTarget == null || _lastMatchedQuestTarget.AreaId != jungleNode.AreaId)
                            {
                                Log.InfoFormat("[Poe2CampaignSpeedrunRouter] Act 3 Stone Altar active (Large Soul Core retrieved) -> Target: {0} ({1}) [Act {2}]",
                                    jungleNode.AreaName, jungleNode.AreaId, jungleNode.Act);
                            }
                            _lastMatchedQuestTarget = jungleNode;
                            return jungleNode;
                        }
                    }
                }
                else if (inAct4Scope &&
                         string.IsNullOrEmpty(activeIncompleteAct4Root) &&
                         ShouldRouteToTownForTurnIn(4, questTexts, HasFieldNpc))
                    targetTownAreaId = "G4_town";
                else if (EnableLegacyInterludeRoutes && curAct == 6 && HasTurnInPhrase("Return to ", "Speak to ", "Talk to "))
                {
                    string interludeTown = curInterlude == 1 ? "P1_Town" : curInterlude == 2 ? "P2_Town" : curInterlude == 3 ? "P3_Town" : null;
                    if (!string.IsNullOrEmpty(interludeTown) &&
                        HasTurnInPhrase("Hooded One", "Renly", "Una", "Asala", "Alva", "Doryani", "Clearfell", "Caravan", "Ziggurat"))
                    {
                        targetTownAreaId = interludeTown;
                    }
                }
            }

            if (!string.IsNullOrEmpty(targetTownAreaId))
            {
                var townNode = GetActiveCampaignRouteNodes().FirstOrDefault(n => n.IsTown && n.AreaId.Equals(targetTownAreaId, StringComparison.OrdinalIgnoreCase));
                if (townNode != null)
                {
                    if (_lastMatchedQuestTarget == null || _lastMatchedQuestTarget.AreaId != townNode.AreaId)
                    {
                        Log.InfoFormat("[Poe2CampaignSpeedrunRouter] Main quest requires Town NPC turn-in -> Target: {0} ({1}) [Act {2}]",
                            townNode.AreaName, townNode.AreaId, townNode.Act);
                    }
                    _lastMatchedQuestTarget = townNode;
                    return townNode;
                }
            }

            // Dynamic Act 1 Cemetery progression: Mausoleum (G1_8) -> Tomb (G1_9) -> Memorial Gate / Lachlann (G1_7)
            if (!isHideout && curAct <= 1 &&
                (curAreaId.Equals("G1_7", StringComparison.OrdinalIgnoreCase) ||
                 curAreaId.Equals("G1_8", StringComparison.OrdinalIgnoreCase) ||
                 curAreaId.Equals("G1_9", StringComparison.OrdinalIgnoreCase) ||
                 (availableWps.Contains("G1_7") &&
                  !availableWps.Contains("G1_11") &&
                  !availableWps.Contains("G1_12") &&
                  !availableWps.Contains("G1_13_1") &&
                  !availableWps.Contains("G1_13_2") &&
                  !availableWps.Contains("G1_14") &&
                  !availableWps.Contains("G1_15"))))
            {
                GetCemeteryProgressionStage(out bool needMausoleum, out bool needTomb, out _);
                string desiredCemeteryAreaId = needMausoleum ? "G1_8" : needTomb ? "G1_9" : "G1_7";
                var cemeteryTarget = Act1Route.FirstOrDefault(n => n.AreaId.Equals(desiredCemeteryAreaId, StringComparison.OrdinalIgnoreCase));
                if (cemeteryTarget != null)
                {
                    if (_lastMatchedQuestTarget == null || _lastMatchedQuestTarget.AreaId != cemeteryTarget.AreaId)
                    {
                        Log.InfoFormat("[Poe2CampaignSpeedrunRouter] Dynamic Cemetery stage (needMausoleum={0}, needTomb={1}) -> Target: {2} ({3})",
                            needMausoleum, needTomb, cemeteryTarget.AreaName, cemeteryTarget.AreaId);
                    }
                    _lastMatchedQuestTarget = cemeteryTarget;
                    return cemeteryTarget;
                }
            }

            // Act 4 Island Lock & Speedrun-Order Chartering
            if (!isHideout && curAct == 4 && (!EnableLegacyInterludeRoutes || !availableWps.Any(w => w.StartsWith("P", StringComparison.OrdinalIgnoreCase))))
            {
                string combinedAct4Field = string.Join(" ", fieldQuestTexts);

                // 1) If locked onto an incomplete island chain, stay locked until its chain completes
                if (!string.IsNullOrEmpty(activeIncompleteAct4Root))
                {
                    var lockedNodes = Act4Route
                        .Where(n => !n.IsTown && string.Equals(GetAct4IslandChainRoot(n.AreaId), activeIncompleteAct4Root, StringComparison.OrdinalIgnoreCase))
                        .OrderBy(n => n.StepIndex)
                        .ToList();
                    var curNodeInChain = lockedNodes.FirstOrDefault(n => n.AreaId.Equals(curAreaId, StringComparison.OrdinalIgnoreCase));
                    var kwNodeInChain = lockedNodes
                        .OrderByDescending(n => n.StepIndex)
                        .FirstOrDefault(n => n.QuestKeywords != null &&
                                             n.QuestKeywords.Any(kw => combinedAct4Field.Contains(kw, StringComparison.OrdinalIgnoreCase)));
                    var wpNodeInChain = lockedNodes
                        .OrderByDescending(n => n.StepIndex)
                        .FirstOrDefault(n => availableWps.Contains(n.AreaId));

                    SpeedrunNode chosenLocked = curNodeInChain ?? kwNodeInChain ?? wpNodeInChain ?? lockedNodes.FirstOrDefault();
                    if (curNodeInChain != null && kwNodeInChain != null && kwNodeInChain.StepIndex > curNodeInChain.StepIndex)
                    {
                        chosenLocked = kwNodeInChain;
                    }
                    else if (curNodeInChain != null &&
                             string.Equals(curAreaId, GetAct4IslandTerminalAreaId(activeIncompleteAct4Root), StringComparison.OrdinalIgnoreCase) &&
                             kwNodeInChain != null &&
                             !string.Equals(kwNodeInChain.AreaId, curAreaId, StringComparison.OrdinalIgnoreCase))
                    {
                        // Terminal sub-zone (e.g. G4_3_2 Singing Caverns) has no remaining terminal quest keywords
                        // while parent island still has an active field quest (e.g. Explore Whakapanu Island in G4_3_1).
                        bool terminalBossDead = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                            .Any(m => m != null && m.IsValid && m.IsDead && m.Rarity == Rarity.Unique &&
                                      ((curNodeInChain.QuestKeywords != null &&
                                        curNodeInChain.QuestKeywords.Any(kw => (m.Name ?? string.Empty).Contains(kw, StringComparison.OrdinalIgnoreCase))) ||
                                       (!string.IsNullOrEmpty(curNodeInChain.PrimaryLandmark) &&
                                        (m.Name ?? string.Empty).Contains(curNodeInChain.PrimaryLandmark, StringComparison.OrdinalIgnoreCase))));
                        if (terminalBossDead && HasBossCorpseSettled("Act4:" + curAreaId, 2500))
                            chosenLocked = kwNodeInChain;
                    }

                    if (chosenLocked != null)
                    {
                        if (_lastMatchedQuestTarget == null || _lastMatchedQuestTarget.AreaId != chosenLocked.AreaId)
                        {
                            Log.InfoFormat("[Poe2CampaignSpeedrunRouter] Locked onto active Act 4 island chain '{0}' -> Target: {1} ({2})",
                                activeIncompleteAct4Root, chosenLocked.AreaName, chosenLocked.AreaId);
                        }
                        _lastMatchedQuestTarget = chosenLocked;
                        return chosenLocked;
                    }
                }

                // 2) In Kingsmarch (or after completing an island): check finale chains first, then charter remaining islands in speedrun StepIndex order
                string[] finaleRoots = { "G4_11_1b", "G4_8b" };
                foreach (string fRoot in finaleRoots)
                {
                    var fNodes = Act4Route
                        .Where(n => !n.IsTown && string.Equals(GetAct4IslandChainRoot(n.AreaId), fRoot, StringComparison.OrdinalIgnoreCase))
                        .OrderByDescending(n => n.StepIndex)
                        .ToList();
                    bool fActive = fNodes.Any(n =>
                        availableWps.Contains(n.AreaId) ||
                        (n.AreaId.Equals("G4_11_1b", StringComparison.OrdinalIgnoreCase) && availableWps.Contains("G4_11_1a")) ||
                        (n.QuestKeywords != null && n.QuestKeywords.Any(kw => combinedAct4Field.Contains(kw, StringComparison.OrdinalIgnoreCase))));
                    if (fActive && !IsAct4IslandChainComplete(fRoot, availableWps, questTexts, fieldQuestTexts, curAreaId))
                    {
                        var fTarget = fNodes.FirstOrDefault(n =>
                                          n.QuestKeywords != null &&
                                          n.QuestKeywords.Any(kw => combinedAct4Field.Contains(kw, StringComparison.OrdinalIgnoreCase)))
                                      ?? fNodes.FirstOrDefault(n => availableWps.Contains(n.AreaId) ||
                                                                    (n.AreaId.Equals("G4_11_1b", StringComparison.OrdinalIgnoreCase) && availableWps.Contains("G4_11_1a")))
                                      ?? fNodes.Last();
                        if (_lastMatchedQuestTarget == null || _lastMatchedQuestTarget.AreaId != fTarget.AreaId)
                        {
                            Log.InfoFormat("[Poe2CampaignSpeedrunRouter] Act 4 finale chain active -> Target: {0} ({1})",
                                fTarget.AreaName, fTarget.AreaId);
                        }
                        _lastMatchedQuestTarget = fTarget;
                        return fTarget;
                    }
                }

                bool hasAnyAct4IslandDirective =
                    combinedAct4Field.Contains("Torn Map", StringComparison.OrdinalIgnoreCase) ||
                    combinedAct4Field.Contains("Set Sail", StringComparison.OrdinalIgnoreCase) ||
                    combinedAct4Field.Contains("Search", StringComparison.OrdinalIgnoreCase) ||
                    combinedAct4Field.Contains("Whakapanu", StringComparison.OrdinalIgnoreCase) ||
                    combinedAct4Field.Contains("Singing Caverns", StringComparison.OrdinalIgnoreCase) ||
                    combinedAct4Field.Contains("Shrike", StringComparison.OrdinalIgnoreCase) ||
                    combinedAct4Field.Contains("Abandoned Prison", StringComparison.OrdinalIgnoreCase) ||
                    combinedAct4Field.Contains("Solitary Confinement", StringComparison.OrdinalIgnoreCase) ||
                    combinedAct4Field.Contains("The Prisoner", StringComparison.OrdinalIgnoreCase) ||
                    combinedAct4Field.Contains("Isle of Kin", StringComparison.OrdinalIgnoreCase) ||
                    combinedAct4Field.Contains("Volcanic Warrens", StringComparison.OrdinalIgnoreCase) ||
                    combinedAct4Field.Contains("Eye of Hinekora", StringComparison.OrdinalIgnoreCase) ||
                    combinedAct4Field.Contains("Halls of the Dead", StringComparison.OrdinalIgnoreCase) ||
                    combinedAct4Field.Contains("Trial of the Ancestors", StringComparison.OrdinalIgnoreCase) ||
                    combinedAct4Field.Contains("Kedge Bay", StringComparison.OrdinalIgnoreCase) ||
                    combinedAct4Field.Contains("Journey's End", StringComparison.OrdinalIgnoreCase) ||
                    questTexts.Any(q => q.Contains("Makoru", StringComparison.OrdinalIgnoreCase) ||
                                        q.Contains("Kanu", StringComparison.OrdinalIgnoreCase));

                if (hasAnyAct4IslandDirective)
                {
                    string[] speedrunIslandOrder = { "G4_3_1", "G4_7", "G4_5_1", "G4_1_1", "G4_4_1", "G4_2_1" };
                    foreach (string rootId in speedrunIslandOrder)
                    {
                        if (IsAct4IslandChainComplete(rootId, availableWps, questTexts, fieldQuestTexts, curAreaId))
                            continue;

                        var cNodes = Act4Route
                            .Where(n => !n.IsTown && string.Equals(GetAct4IslandChainRoot(n.AreaId), rootId, StringComparison.OrdinalIgnoreCase))
                            .OrderBy(n => n.StepIndex)
                            .ToList();
                        var subTarget = cNodes
                                .OrderByDescending(n => n.StepIndex)
                                .FirstOrDefault(n => (n.QuestKeywords != null &&
                                                      n.QuestKeywords.Any(kw => combinedAct4Field.Contains(kw, StringComparison.OrdinalIgnoreCase))) ||
                                                     availableWps.Contains(n.AreaId))
                            ?? cNodes.FirstOrDefault();
                        if (subTarget != null)
                        {
                            if (_lastMatchedQuestTarget == null || _lastMatchedQuestTarget.AreaId != subTarget.AreaId)
                            {
                                Log.InfoFormat("[Poe2CampaignSpeedrunRouter] Chartering next incomplete Act 4 island in speedrun order -> Target: {0} ({1})",
                                    subTarget.AreaName, subTarget.AreaId);
                            }
                            _lastMatchedQuestTarget = subTarget;
                            return subTarget;
                        }
                    }
                }
            }

            // 1. Check for specific quest keywords in active quest tracker
            if (fieldQuestTexts.Count > 0)
            {
                string combinedText = string.Join(" ", fieldQuestTexts);

                // If the quest explicitly instructs using the Desert Map to approach the Sandstorm / Halani Gates with the Horn,
                // stay in G2_town so TownQuestTask drives the Caravan. Do NOT match OpenTheDesertGates' intro text ("dispel Jamanra, the Risen King's sandstorm")
                // or "Use the Desert Map to travel to <FieldZone>" which must route to the target field zone (e.g. G2_6 Valley of the Titans).
                if (curAct <= 2 &&
                    !availableWps.Contains("G2_8") &&
                    !string.Equals(curAreaId, "G2_8", StringComparison.OrdinalIgnoreCase) &&
                    (combinedText.Contains("Sound the Horn", StringComparison.OrdinalIgnoreCase) ||
                     combinedText.Contains("Approach the Sandstorm", StringComparison.OrdinalIgnoreCase) ||
                     combinedText.Contains("Travel to the Halani Gates", StringComparison.OrdinalIgnoreCase) ||
                     combinedText.Contains("Use the Desert Map to travel to the Halani Gates", StringComparison.OrdinalIgnoreCase)))
                {
                    var caravanNode = AllActsRoute.FirstOrDefault(n => n.IsTown && n.AreaId == "G2_town");
                    if (caravanNode != null)
                    {
                        if (_lastMatchedQuestTarget == null || _lastMatchedQuestTarget.AreaId != caravanNode.AreaId)
                        {
                            Log.InfoFormat("[Poe2CampaignSpeedrunRouter] Active quest requires Caravan Desert Map -> Target: {0} ({1}) [Act {2}]",
                                caravanNode.AreaName, caravanNode.AreaId, caravanNode.Act);
                        }
                        _lastMatchedQuestTarget = caravanNode;
                        return caravanNode;
                    }
                }

                // PoE2 hides Act 4 quests while standing in an Act 1-3 zone (e.g. Temple of Chaos / Ziggurat / Utzaal).
                // If any Act 4 waypoint is unlocked, always route back to Kingsmarch (G4_town) instead of matching leftover Act 1-3 side quests,
                // unless we are explicitly inside Aggorat (G3_16) with Sacrificial Heart or Molten Vault with RaidTheTreasureVault incomplete.
                bool inTargetAct3BonusZone = false;
                try
                {
                    string curId = LokiPoe.CurrentWorldArea?.Id ?? string.Empty;
                    string curName = LokiPoe.CurrentWorldArea?.Name ?? string.Empty;
                    if (curId.Equals("G3_16", StringComparison.OrdinalIgnoreCase) &&
                        (LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items?.Any(i => i != null && i.IsValid && (i.Name ?? "").Contains("Sacrificial Heart", StringComparison.OrdinalIgnoreCase)) == true))
                    {
                        inTargetAct3BonusZone = true;
                    }
                    else if (curName.Contains("Molten Vault", StringComparison.OrdinalIgnoreCase))
                    {
                        var qs = LokiPoe.InGameState.GetCurrentQuestStates();
                        if (qs != null && qs.TryGetValue("RaidTheTreasureVault", out var rtv) && rtv.Value != null && rtv.Value.Id != 0 && rtv.Value.Id != 255)
                        {
                            var g39 = Act3Route.FirstOrDefault(n => n.AreaId.Equals("G3_9", StringComparison.OrdinalIgnoreCase));
                            if (g39 != null)
                            {
                                _lastMatchedQuestTarget = g39;
                                return g39;
                            }
                            inTargetAct3BonusZone = true;
                        }
                    }
                }
                catch { }

                if (!isHideout && !inTargetAct3BonusZone && curAct >= 1 && curAct < 4 &&
                    availableWps.Any(w => w.StartsWith("G4_", StringComparison.OrdinalIgnoreCase)))
                {
                    var g4Town = Act4Route.FirstOrDefault(n => n.AreaId.Equals("G4_town", StringComparison.OrdinalIgnoreCase));
                    if (g4Town != null)
                    {
                        if (_lastMatchedQuestTarget == null || _lastMatchedQuestTarget.AreaId != g4Town.AreaId)
                        {
                            Log.InfoFormat("[Poe2CampaignSpeedrunRouter] Act 4 unlocked (curAct={0}); returning to Kingsmarch (G4_town) to resume Act 4 progression.", curAct);
                        }
                        _lastMatchedQuestTarget = g4Town;
                        return g4Town;
                    }
                }

                // Check config-driven PoE2 1.0.0 Acts 5-6 hooks (quest overrides & configured Acts5And6Nodes)
                if (!EnableLegacyInterludeRoutes)
                {
                    var hookTarget = TryResolveAct5Or6HookTarget(questTexts, fieldQuestTexts, availableWps, curAreaId, curAct, isHideout);
                    if (hookTarget != null)
                    {
                        if (_lastMatchedQuestTarget == null || _lastMatchedQuestTarget.AreaId != hookTarget.AreaId)
                        {
                            Log.InfoFormat("[Poe2CampaignSpeedrunRouter] Matched 1.0.0 Acts 5-6 hook -> Target: {0} ({1}) [Act {2}]",
                                hookTarget.AreaName, hookTarget.AreaId, hookTarget.Act);
                        }
                        _lastMatchedQuestTarget = hookTarget;
                        return hookTarget;
                    }
                }

                // Check active nodes in reverse order (highest progress first, excluding P1_*/P2_*/P3_* unless EnableLegacyInterludeRoutes=true)
                var activeRouteNodes = GetActiveCampaignRouteNodes();
                for (int i = activeRouteNodes.Count - 1; i >= 0; i--)
                {
                    var node = activeRouteNodes[i];

                    if (string.Equals(node.AreaId, "G4_13", StringComparison.OrdinalIgnoreCase) &&
                        ForbiddenRitesSettings.Instance.RushObjectives)
                        continue;

                    if (curAct >= 1 && curAct <= 6 && !isHideout)
                    {
                        if (node.Act < curAct)
                            continue;
                        if (node.Act > curAct &&
                            !availableWps.Any(w =>
                                (EnableLegacyInterludeRoutes && node.Act == 6 && IsLegacyInterludeNode(node) && w.StartsWith($"P{GetInterludeIndex(node.AreaId)}_", StringComparison.OrdinalIgnoreCase)) ||
                                (node.Act >= 5 && !IsLegacyInterludeNode(node) && (w.Equals(node.AreaId, StringComparison.OrdinalIgnoreCase) || w.StartsWith($"G{node.Act}_", StringComparison.OrdinalIgnoreCase))) ||
                                (node.Act < 5 && w.StartsWith($"G{node.Act}_", StringComparison.OrdinalIgnoreCase))))
                            continue;
                        if (EnableLegacyInterludeRoutes && curAct == 6 && curInterlude > 0 && node.Act == 6 && IsLegacyInterludeNode(node))
                        {
                            int nodeInterlude = GetInterludeIndex(node.AreaId);
                            if (nodeInterlude < curInterlude)
                                continue;
                            if (nodeInterlude > curInterlude &&
                                !availableWps.Any(w => w.StartsWith($"P{nodeInterlude}_", StringComparison.OrdinalIgnoreCase)))
                                continue;
                        }
                    }
                    else if (isHideout && node.Act > 1 &&
                             !availableWps.Any(w =>
                                 (EnableLegacyInterludeRoutes && node.Act == 6 && IsLegacyInterludeNode(node) && w.StartsWith($"P{GetInterludeIndex(node.AreaId)}_", StringComparison.OrdinalIgnoreCase)) ||
                                 (node.Act >= 5 && !IsLegacyInterludeNode(node) && (w.Equals(node.AreaId, StringComparison.OrdinalIgnoreCase) || w.StartsWith($"G{node.Act}_", StringComparison.OrdinalIgnoreCase))) ||
                                 (node.Act < 5 && w.StartsWith($"G{node.Act}_", StringComparison.OrdinalIgnoreCase))))
                    {
                        continue;
                    }

                    // Do not match a town hub from its entry zone before that town waypoint is unlocked
                    if (node.IsTown && !availableWps.Contains(node.AreaId) &&
                        ((curAreaId.Equals("G1_1", StringComparison.OrdinalIgnoreCase) && node.AreaId.Equals("G1_town", StringComparison.OrdinalIgnoreCase)) ||
                         (curAreaId.Equals("G2_1", StringComparison.OrdinalIgnoreCase) && node.AreaId.Equals("G2_town", StringComparison.OrdinalIgnoreCase)) ||
                         (curAreaId.Equals("G3_1", StringComparison.OrdinalIgnoreCase) && node.AreaId.Equals("G3_town", StringComparison.OrdinalIgnoreCase))))
                    {
                        continue;
                    }

                    // Never stay in / return to Valley of the Titans (G2_6) solely because optional Ancient Vows (MysteriousRelics)
                    // says "Find another Relic" / "Ancient Vows" when no Clan Relic is in inventory (or PryTheFlameRuby is complete).
                    if (string.Equals(node.AreaId, "G2_6", StringComparison.OrdinalIgnoreCase))
                    {
                        bool hasClanRelic = false;
                        try
                        {
                            hasClanRelic = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items?.Any(
                                it => it != null && it.IsValid &&
                                      !string.IsNullOrEmpty(it.Name) &&
                                      it.Name.Contains("Clan Relic", StringComparison.OrdinalIgnoreCase)) == true;
                        }
                        catch { }

                        bool pryFlameRubyComplete = false;
                        bool mysteriousRelicsNeedsFindOnly = false;
                        try
                        {
                            var qStatesG26 = LokiPoe.InGameState.GetCurrentQuestStates();
                            if (qStatesG26 != null)
                            {
                                if (qStatesG26.TryGetValue("PryTheFlameRuby", out var pfrState) &&
                                    pfrState.Value != null && pfrState.Value.Id == 0)
                                {
                                    pryFlameRubyComplete = true;
                                }
                                if (qStatesG26.TryGetValue("MysteriousRelics", out var mrState) &&
                                    mrState.Value != null && mrState.Value.Id != 0 && mrState.Value.Id != 255)
                                {
                                    string mrText = (mrState.Value.QuestStateText ?? string.Empty) + " " +
                                                    (mrState.Value.QuestProgressText ?? string.Empty);
                                    mysteriousRelicsNeedsFindOnly =
                                        mrText.Contains("Find", StringComparison.OrdinalIgnoreCase) &&
                                        !mrText.Contains("Insert", StringComparison.OrdinalIgnoreCase) &&
                                        !mrText.Contains("Place the", StringComparison.OrdinalIgnoreCase);
                                }
                            }
                        }
                        catch { }

                        if (ShouldSkipValleyOfTheTitansKeywordMatch(
                                combinedText, hasClanRelic, pryFlameRubyComplete, mysteriousRelicsNeedsFindOnly, curAreaId))
                        {
                            continue;
                        }
                    }
                    // Never jump ahead to The Dreadnought (G2_12) while Spires of Deshar (G2_9_2) / Tor Gul
                    // or The Halani Gates (G2_3) / Risen King is still active and G2_12 is not unlocked.
                    if (string.Equals(node.AreaId, "G2_12", StringComparison.OrdinalIgnoreCase) &&
                        !availableWps.Contains("G2_12") &&
                        (string.Equals(curAreaId, "G2_9_2", StringComparison.OrdinalIgnoreCase) ||
                         combinedText.Contains("Spires", StringComparison.OrdinalIgnoreCase) ||
                         combinedText.Contains("Tor Gul", StringComparison.OrdinalIgnoreCase) ||
                         combinedText.Contains("Garukhan", StringComparison.OrdinalIgnoreCase) ||
                         combinedText.Contains("Halani", StringComparison.OrdinalIgnoreCase) ||
                         combinedText.Contains("Risen King", StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }
                    // Never jump ahead to The Matlan Waterways (G3_2_2) while the quest instructs Jungle Ruins / Venom / Chimera / Machinarium / Sanctum
                    // and G3_2_2 is not yet unlocked.
                    if (string.Equals(node.AreaId, "G3_2_2", StringComparison.OrdinalIgnoreCase) &&
                        !availableWps.Contains("G3_2_2") &&
                        (combinedText.Contains("Jungle Ruins", StringComparison.OrdinalIgnoreCase) ||
                         combinedText.Contains("Venom", StringComparison.OrdinalIgnoreCase) ||
                         combinedText.Contains("Machinarium", StringComparison.OrdinalIgnoreCase) ||
                         combinedText.Contains("Sanctum", StringComparison.OrdinalIgnoreCase) ||
                         combinedText.Contains("Chimera", StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }
                    // Never stay in / return to The Venom Crypts (G3_4) once Corpse-snake Venom is looted and quest says "Take a Venom Draught"
                    if (string.Equals(node.AreaId, "G3_4", StringComparison.OrdinalIgnoreCase) &&
                        combinedText.Contains("Take a Venom Draught", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    // Never jump ahead to Utzaal (G3_14) or Aggorat (G3_16) while Temple of Kopec (G3_12) & Utzaal are not yet unlocked,
                    // UNLESS the active quest explicitly says "Time Portal" (Kopec is complete and the Time Portal is ready!).
                    if ((string.Equals(node.AreaId, "G3_14", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(node.AreaId, "G3_16", StringComparison.OrdinalIgnoreCase)) &&
                        !availableWps.Contains("G3_14") &&
                        !availableWps.Contains("G3_16") &&
                        !availableWps.Contains("G3_12") &&
                        !(string.Equals(node.AreaId, "G3_14", StringComparison.OrdinalIgnoreCase) &&
                          combinedText.Contains("Time Portal", StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }
                    if (node.IsTown)
                    {
                        continue;
                    }
                    if (node.QuestKeywords != null && node.QuestKeywords.Any(kw => combinedText.Contains(kw, StringComparison.OrdinalIgnoreCase)))
                    {
                        if (EnableLegacyInterludeRoutes && curAct == 6 && curInterlude == 2 &&
                            (string.Equals(node.AreaId, "P2_1", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(node.AreaId, "P2_6", StringComparison.OrdinalIgnoreCase)))
                        {
                            try
                            {
                                var wpsCheck = LokiPoe.InstanceInfo.AvailableWaypoints;
                                bool hasP22OrP23 = wpsCheck != null &&
                                    (wpsCheck.ContainsKey("P2_2") || wpsCheck.ContainsKey("P2_3"));
                                var qStatesCheck = LokiPoe.InGameState.GetCurrentQuestStates();
                                bool p2BlockedState = qStatesCheck != null &&
                                    qStatesCheck.TryGetValue("InterludePart2", out var p2StateCheck) &&
                                    (p2StateCheck.Value?.Id == 10 || p2StateCheck.Value?.Id == 26);
                                if (!hasP22OrP23 || p2BlockedState)
                                {
                                    var p22Override = AllActsRoute.FirstOrDefault(n => string.Equals(n.AreaId, "P2_2", StringComparison.OrdinalIgnoreCase));
                                    if (p22Override != null)
                                        node = p22Override;
                                }
                            }
                            catch { }
                        }

                        if (_lastMatchedQuestTarget == null || _lastMatchedQuestTarget.AreaId != node.AreaId)
                        {
                            Log.InfoFormat("[Poe2CampaignSpeedrunRouter] Matched active quest text keyword -> Target: {0} ({1}) [Act {2}]",
                                node.AreaName, node.AreaId, node.Act);
                        }
                        _lastMatchedQuestTarget = node;
                        return node;
                    }
                }
            }

            // If an active quest explicitly instructs returning to the Ardura Caravan in Act 2
            // and no higher field zone matched, route to G2_town (never hijack on optional "offered you a reward" quests!).
            bool returnToCaravan = curAct <= 2 &&
                !curAreaId.StartsWith("P2_", StringComparison.OrdinalIgnoreCase) &&
                questTexts.Any(q => !q.Contains("offered you a reward", StringComparison.OrdinalIgnoreCase) &&
                                    q.Contains("Return to the Ardura Caravan", StringComparison.OrdinalIgnoreCase));
            if (returnToCaravan)
            {
                var townNode = AllActsRoute.FirstOrDefault(n => n.IsTown && string.Equals(n.AreaId, "G2_town", StringComparison.OrdinalIgnoreCase))
                    ?? CreateFallbackTownNode("G2_town");
                if (townNode != null)
                {
                    if (_lastMatchedQuestTarget == null || _lastMatchedQuestTarget.AreaId != townNode.AreaId)
                    {
                        Log.InfoFormat("[Poe2CampaignSpeedrunRouter] Active quest requires Caravan return -> Target: {0} ({1}) [Act {2}]",
                            townNode.AreaName, townNode.AreaId, townNode.Act);
                    }
                    _lastMatchedQuestTarget = townNode;
                    return townNode;
                }
            }

            // Only clear cached target if GuiQuestStateUi actually returned quests (not transiently empty during UI/zone transitions)
            if (questTexts.Count > 0 && fieldQuestTexts.Count == 0 && !LokiPoe.InGameState.WorldUi.IsOpened)
                _lastMatchedQuestTarget = null;

            if (_lastMatchedQuestTarget != null)
                return _lastMatchedQuestTarget;

            // 2. Fall back to the furthest unlocked waypoint in the speedrun route (scoped to current Act; Interludes gated by EnableLegacyInterludeRoutes)
            bool interlude3Complete = false;
            bool howlingCavesIncomplete = false;
            bool interlude1Incomplete = false;
            bool interlude2Incomplete = false;
            if (EnableLegacyInterludeRoutes)
            {
                try
                {
                    var qStates = LokiPoe.InGameState.GetCurrentQuestStates();
                    if (qStates != null)
                    {
                        if (qStates.TryGetValue("InterludePart3", out var p3State) && p3State.Value?.Id == 0)
                            interlude3Complete = true;
                        if (qStates.TryGetValue("InterludePart3YetiQuadrilla", out var yetiState) &&
                            yetiState.Value != null && yetiState.Value.Id != 0 && yetiState.Value.Id != 255)
                            howlingCavesIncomplete = true;
                        if (qStates.TryGetValue("InterludePart1", out var p1State) &&
                            p1State.Value != null && p1State.Value.Id != 0 && p1State.Value.Id != 255)
                        {
                            interlude1Incomplete = true;
                            string p1Text = p1State.Value.QuestStateText ?? string.Empty;
                            bool p1ReadyForBlackwood = p1State.Value.Id == 9 || p1State.Value.Id == 18 ||
                                p1Text.Contains("Return to the Darkness", StringComparison.OrdinalIgnoreCase) ||
                                p1Text.Contains("clear the way to the Blackwood", StringComparison.OrdinalIgnoreCase);
                            if (p1ReadyForBlackwood && curAct == 6 && curInterlude == 1)
                            {
                                var wpsP1 = LokiPoe.InstanceInfo.AvailableWaypoints;
                                string p1TargetId = (wpsP1 != null && wpsP1.ContainsKey("P1_3")) ? "P1_3" : "P1_1";
                                var p1Node = AllActsRoute.FirstOrDefault(n => string.Equals(n.AreaId, p1TargetId, StringComparison.OrdinalIgnoreCase));
                                if (p1Node != null)
                                {
                                    _lastMatchedQuestTarget = p1Node;
                                    return p1Node;
                                }
                            }
                        }
                        if (qStates.TryGetValue("InterludePart2", out var p2State) &&
                            p2State.Value != null && p2State.Value.Id != 0 && p2State.Value.Id != 255)
                        {
                            interlude2Incomplete = true;
                            var wpsP2 = LokiPoe.InstanceInfo.AvailableWaypoints;
                            bool hasP22OrP23Wp = wpsP2 != null && (wpsP2.ContainsKey("P2_2") || wpsP2.ContainsKey("P2_3"));
                            if ((p2State.Value.Id == 10 || p2State.Value.Id == 26 || !hasP22OrP23Wp) && curAct == 6 && curInterlude == 2)
                            {
                                var p22 = AllActsRoute.FirstOrDefault(n => string.Equals(n.AreaId, "P2_2", StringComparison.OrdinalIgnoreCase));
                                if (p22 != null)
                                    return p22;
                            }
                        }
                    }
                }
                catch { }

                if (howlingCavesIncomplete && string.Equals(curAreaId, "P3_4", StringComparison.OrdinalIgnoreCase))
                {
                    var p34 = AllActsRoute.FirstOrDefault(n => string.Equals(n.AreaId, "P3_4", StringComparison.OrdinalIgnoreCase));
                    if (p34 != null)
                        return p34;
                }

                // If all of Interlude 3 (main quest + Howling Caves) is complete, route to incomplete Interlude 1 or Interlude 2.
                if (curAct == 6 && curInterlude == 3 && interlude3Complete && !howlingCavesIncomplete)
                {
                    if (interlude1Incomplete)
                    {
                        var p1Node = AllActsRoute.FirstOrDefault(n => string.Equals(n.AreaId, "P1_1", StringComparison.OrdinalIgnoreCase));
                        if (p1Node != null)
                            return p1Node;
                    }
                    if (interlude2Incomplete)
                    {
                        var p2Node = AllActsRoute.FirstOrDefault(n => string.Equals(n.AreaId, "P2_2", StringComparison.OrdinalIgnoreCase));
                        if (p2Node != null)
                            return p2Node;
                    }
                }
            }

            var fallbackRouteNodes = GetActiveCampaignRouteNodes();
            for (int i = fallbackRouteNodes.Count - 1; i >= 0; i--)
            {
                var node = fallbackRouteNodes[i];
                if (curAct >= 1 && curAct <= 6 && !isHideout)
                {
                    if (node.Act < curAct)
                        continue;
                    if (EnableLegacyInterludeRoutes && curAct == 6 && curInterlude > 0 && node.Act == 6 &&
                        GetInterludeIndex(node.AreaId) != curInterlude)
                        continue;
                }
                if (EnableLegacyInterludeRoutes && interlude3Complete && string.Equals(node.AreaId, "P3_7", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (curAreaId.Equals("G_Endgame_Town", StringComparison.OrdinalIgnoreCase) || availableWps.Contains("G_Endgame_Town"))
                    return null;

                if (!string.IsNullOrEmpty(node.AreaId) &&
                    !string.Equals(node.AreaId, "G2_13", StringComparison.OrdinalIgnoreCase) &&
                    availableWps.Contains(node.AreaId))
                {
                    if (_lastMatchedQuestTarget == null || _lastMatchedQuestTarget.AreaId != node.AreaId)
                    {
                        Log.InfoFormat("[Poe2CampaignSpeedrunRouter] Using furthest unlocked waypoint route node -> Target: {0} (WP: {1}) [Act {2}]",
                            node.AreaName, node.AreaId, node.Act);
                    }
                    _lastMatchedQuestTarget = node;
                    return node;
                }
            }

            if (curAreaId.Equals("G_Endgame_Town", StringComparison.OrdinalIgnoreCase) || availableWps.Contains("G_Endgame_Town"))
            {
                return null;
            }

            // Default to current act town hub, or Kingsmarch / Clearfell
            if (curAreaId.StartsWith("G2", StringComparison.OrdinalIgnoreCase))
                return AllActsRoute.FirstOrDefault(n => n.AreaId.Equals("G2_town", StringComparison.OrdinalIgnoreCase)) ?? CreateFallbackTownNode("G2_town");
            if (curAreaId.StartsWith("G3", StringComparison.OrdinalIgnoreCase))
                return AllActsRoute.FirstOrDefault(n => n.AreaId.Equals("G3_town", StringComparison.OrdinalIgnoreCase)) ?? CreateFallbackTownNode("G3_town");
            if (curAreaId.StartsWith("G4", StringComparison.OrdinalIgnoreCase))
                return AllActsRoute.FirstOrDefault(n => n.AreaId.Equals("G4_town", StringComparison.OrdinalIgnoreCase)) ?? CreateFallbackTownNode("G4_town");
            if (EnableLegacyInterludeRoutes)
            {
                if (curAreaId.StartsWith("P1", StringComparison.OrdinalIgnoreCase))
                    return AllActsRoute.FirstOrDefault(n => n.AreaId.Equals("P1_Town", StringComparison.OrdinalIgnoreCase)) ?? CreateFallbackTownNode("P1_Town");
                if (curAreaId.StartsWith("P2", StringComparison.OrdinalIgnoreCase))
                    return AllActsRoute.FirstOrDefault(n => n.AreaId.Equals("P2_Town", StringComparison.OrdinalIgnoreCase)) ?? CreateFallbackTownNode("P2_Town");
                if (curAreaId.StartsWith("P3", StringComparison.OrdinalIgnoreCase))
                    return AllActsRoute.FirstOrDefault(n => n.AreaId.Equals("P3_Town", StringComparison.OrdinalIgnoreCase)) ?? CreateFallbackTownNode("P3_Town");
            }
            else if (curAct >= 5 || IsConfiguredAct5Or6Town(curAreaId))
            {
                var hooks = Loaded1_0Hooks;
                var act5Or6Town = hooks.Acts5And6Nodes?.FirstOrDefault(n => n != null && n.IsTown && n.Act == curAct)
                    ?? hooks.Acts5And6Nodes?.FirstOrDefault(n => n != null && n.IsTown);
                if (act5Or6Town != null)
                    return act5Or6Town;

                if (IsConfiguredAct5Or6Town(curAreaId))
                {
                    return new SpeedrunNode
                    {
                        StepIndex = curAct == 5 ? 501 : 601,
                        Act = curAct,
                        AreaId = curAreaId,
                        AreaName = LokiPoe.CurrentWorldArea?.Name ?? curAreaId,
                        ParentWaypointAreaId = curAreaId,
                        QuestKeywords = Array.Empty<string>(),
                        PrimaryLandmark = string.Empty,
                        Description = "PoE2 1.0.0 configured Act 5-6 town hub.",
                        IsTown = true
                    };
                }

                // If in an unmapped Act 5-6 field zone (before Day-1 JSON population), stay on a transient node for current zone
                // rather than warping back to G1_town or removed P1/P2/P3 Interludes.
                if (!string.IsNullOrEmpty(curAreaId) && LokiPoe.CurrentWorldArea?.IsTown != true && !isHideout)
                {
                    return new SpeedrunNode
                    {
                        StepIndex = curAct == 5 ? 502 : 602,
                        Act = curAct,
                        AreaId = curAreaId,
                        AreaName = LokiPoe.CurrentWorldArea?.Name ?? curAreaId,
                        ParentWaypointAreaId = availableWps.Contains(curAreaId) ? curAreaId : "G4_town",
                        QuestKeywords = Array.Empty<string>(),
                        PrimaryLandmark = string.Empty,
                        Description = "PoE2 1.0.0 unmapped Act 5-6 field zone fallback.",
                        IsTown = false
                    };
                }

                return AllActsRoute.FirstOrDefault(n => n.AreaId.Equals("G4_town", StringComparison.OrdinalIgnoreCase)) ?? CreateFallbackTownNode("G4_town");
            }

            return Act1Route[1]; // G1_town
        }

        public static SpeedrunNode TryResolveAct5Or6HookTarget(
            IReadOnlyList<string> allQuestTexts,
            IReadOnlyList<string> fieldQuestTexts,
            HashSet<string> availableWps,
            string curAreaId,
            int curAct,
            bool isHideout)
        {
            if (EnableLegacyInterludeRoutes)
                return null;

            var hooks = Loaded1_0Hooks;
            if (hooks == null)
                return null;

            availableWps ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // Never let Acts 5-6 side/Conqueror quest overrides hijack Act 1-3 routing before any G5_/G6_ waypoint is unlocked
            // (keep Act 4 allowed so TransitionKeywordsAfterG4 transitions cleanly from G4 -> G5).
            if (curAct >= 1 && curAct < 4 && !isHideout && !HasUnlockedAct5Or6Waypoint(availableWps))
                return null;
            var questList = (fieldQuestTexts != null && fieldQuestTexts.Count > 0) ? fieldQuestTexts : (allQuestTexts ?? Array.Empty<string>());
            string combined = string.Join(" ", questList);

            // 1. Explicit quest override map from poe2_1_0_campaign_hooks.json
            if (hooks.Acts5And6QuestOverrides != null && hooks.Acts5And6QuestOverrides.Count > 0 && !string.IsNullOrWhiteSpace(combined))
            {
                foreach (var kvp in hooks.Acts5And6QuestOverrides)
                {
                    if (string.IsNullOrWhiteSpace(kvp.Key) || string.IsNullOrWhiteSpace(kvp.Value))
                        continue;
                    if (!combined.Contains(kvp.Key, StringComparison.OrdinalIgnoreCase))
                        continue;

                    string mappedAreaId = kvp.Value.Trim();
                    if (IsLegacyInterludeAreaId(mappedAreaId))
                        continue;

                    var matchedNode = hooks.Acts5And6Nodes?.FirstOrDefault(n =>
                        n != null && string.Equals(n.AreaId, mappedAreaId, StringComparison.OrdinalIgnoreCase));
                    if (matchedNode != null)
                        return matchedNode;

                    return new SpeedrunNode
                    {
                        StepIndex = 550,
                        Act = curAct >= 5 ? curAct : 5,
                        AreaId = mappedAreaId,
                        AreaName = mappedAreaId,
                        ParentWaypointAreaId = availableWps.Contains(mappedAreaId) ? mappedAreaId : "G4_town",
                        QuestKeywords = new[] { kvp.Key },
                        PrimaryLandmark = string.Empty,
                        Description = $"Config override '{kvp.Key}' -> {mappedAreaId}",
                        IsTown = IsConfiguredAct5Or6Town(mappedAreaId)
                    };
                }
            }

            // 2. Configured Acts5And6Nodes keyword match (check field quests first, then allQuestTexts fallback)
            if (hooks.Acts5And6Nodes != null && hooks.Acts5And6Nodes.Count > 0)
            {
                string allCombined = allQuestTexts != null ? string.Join(" ", allQuestTexts) : string.Empty;
                foreach (string searchCorpus in new[] { combined, allCombined })
                {
                    if (string.IsNullOrWhiteSpace(searchCorpus))
                        continue;

                    // If already inside an active Act 6 prerequisite Dream (G6_2/G6_3/G6_4) whose quest keywords still match,
                    // stay pinned to the current Dream instead of jumping target to a sibling Dream or locked G6_5!
                    if (string.Equals(curAreaId, "G6_2", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(curAreaId, "G6_3", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(curAreaId, "G6_4", StringComparison.OrdinalIgnoreCase))
                    {
                        var curDream = hooks.Acts5And6Nodes.FirstOrDefault(p =>
                            p != null &&
                            string.Equals(p.AreaId, curAreaId, StringComparison.OrdinalIgnoreCase) &&
                            p.QuestKeywords != null &&
                            p.QuestKeywords.Any(kw => !string.IsNullOrWhiteSpace(kw) && searchCorpus.Contains(kw, StringComparison.OrdinalIgnoreCase)));
                        if (curDream != null)
                            return curDream;
                    }

                    for (int i = hooks.Acts5And6Nodes.Count - 1; i >= 0; i--)
                    {
                        var node = hooks.Acts5And6Nodes[i];
                        if (node == null || node.IsTown || IsLegacyInterludeNode(node))
                            continue;
                        if (curAct >= 1 && curAct <= 6 && !isHideout && node.Act < curAct)
                            continue;
                        if (node.QuestKeywords != null && node.QuestKeywords.Any(kw =>
                            !string.IsNullOrWhiteSpace(kw) && searchCorpus.Contains(kw, StringComparison.OrdinalIgnoreCase)))
                        {
                            // Act 6 prerequisite Dreams (G6_2 Asala, G6_3 Doryani, G6_4 Tavakai) must finish before locked G6_5 Oriana's Dream!
                            if (string.Equals(node.AreaId, "G6_5", StringComparison.OrdinalIgnoreCase))
                            {
                                var prereqMatches = hooks.Acts5And6Nodes
                                    .Where(p => p != null &&
                                        (string.Equals(p.AreaId, "G6_2", StringComparison.OrdinalIgnoreCase) ||
                                         string.Equals(p.AreaId, "G6_3", StringComparison.OrdinalIgnoreCase) ||
                                         string.Equals(p.AreaId, "G6_4", StringComparison.OrdinalIgnoreCase)) &&
                                        p.QuestKeywords != null &&
                                        p.QuestKeywords.Any(kw => !string.IsNullOrWhiteSpace(kw) && searchCorpus.Contains(kw, StringComparison.OrdinalIgnoreCase)))
                                    .ToList();
                                if (prereqMatches.Count > 0)
                                {
                                    var activeDream = prereqMatches.FirstOrDefault(p =>
                                        string.Equals(p.AreaId, curAreaId, StringComparison.OrdinalIgnoreCase));
                                    return activeDream ?? prereqMatches[0];
                                }
                                if (searchCorpus.Contains("Find a way to access Oriana's Dream", StringComparison.OrdinalIgnoreCase) &&
                                    (string.Equals(curAreaId, "G6_2", StringComparison.OrdinalIgnoreCase) ||
                                     string.Equals(curAreaId, "G6_3", StringComparison.OrdinalIgnoreCase) ||
                                     string.Equals(curAreaId, "G6_4", StringComparison.OrdinalIgnoreCase)))
                                {
                                    var curDreamNode = hooks.Acts5And6Nodes.FirstOrDefault(p =>
                                        p != null && string.Equals(p.AreaId, curAreaId, StringComparison.OrdinalIgnoreCase));
                                    if (curDreamNode != null)
                                        return curDreamNode;
                                }
                            }
                            if (string.Equals(node.AreaId, "G6_6_1", StringComparison.OrdinalIgnoreCase) &&
                                (string.Equals(curAreaId, "G6_6_2", StringComparison.OrdinalIgnoreCase) ||
                                 (availableWps != null && availableWps.Contains("G6_6_2"))))
                            {
                                var nexusNode = hooks.Acts5And6Nodes.FirstOrDefault(p =>
                                    p != null && string.Equals(p.AreaId, "G6_6_2", StringComparison.OrdinalIgnoreCase));
                                if (nexusNode != null)
                                    return nexusNode;
                            }
                            return node;
                        }
                    }
                }
            }

            // 3. Post-Kingsmarch (G4_town) transition keyword fallback when still in Act 4 (never bounce Act 5+ zones or Act 5+ waypoint sessions back to G5_town)
            bool inAct5Or6Area = IsAct5Or6AreaId(curAreaId) || curAct >= 5;
            bool hasAct5Or6FieldWp = availableWps.Any(w =>
                !string.IsNullOrWhiteSpace(w) &&
                !IsConfiguredAct5Or6Town(w) &&
                !w.EndsWith("_town", StringComparison.OrdinalIgnoreCase) &&
                IsAct5Or6AreaId(w));
            bool inKingsmarchPreAct5 = !inAct5Or6Area && !hasAct5Or6FieldWp &&
                (string.Equals(curAreaId, "G4_town", StringComparison.OrdinalIgnoreCase) || (curAct >= 1 && curAct < 5));
            if (!isHideout && inKingsmarchPreAct5 && hooks.TransitionKeywordsAfterG4 != null && hooks.TransitionKeywordsAfterG4.Count > 0)
            {
                bool hasAct4QuestStillActive = Act4Route.Any(n => !n.IsTown && n.QuestKeywords != null &&
                    n.QuestKeywords.Any(kw => combined.Contains(kw, StringComparison.OrdinalIgnoreCase)));
                if (!hasAct4QuestStillActive &&
                    hooks.TransitionKeywordsAfterG4.Any(kw => !string.IsNullOrWhiteSpace(kw) && combined.Contains(kw, StringComparison.OrdinalIgnoreCase)))
                {
                    var firstConfigNode = hooks.Acts5And6Nodes?.FirstOrDefault(n => n != null && !IsLegacyInterludeNode(n));
                    if (firstConfigNode != null)
                        return firstConfigNode;
                }
            }

            return null;
        }

        /// <summary>
        /// Returns true when Valley of the Titans (G2_6) should be skipped during campaign quest-keyword matching
        /// so the optional Ancient Vows (MysteriousRelics) "find a relic" state never hijacks Act 2 routing
        /// away from Mastodon Badlands/Bone Pits (G2_5_1/G2_5_2) or Keth (G2_4_1) once PryTheFlameRuby is done
        /// or when no Clan Relic is in inventory to insert at the Relic Altar.
        /// </summary>
        public static bool ShouldSkipValleyOfTheTitansKeywordMatch(
            string combinedText,
            bool hasClanRelicInInventory,
            bool pryTheFlameRubyComplete,
            bool mysteriousRelicsNeedsFindOnly,
            string currentAreaId = null)
        {
            // Never abort an active Bone Pits (G2_5_2) boss run the instant Sun Clan Relic drops
            // once PryTheFlameRuby is already complete — finish the zone first.
            if (pryTheFlameRubyComplete &&
                string.Equals(currentAreaId, "G2_5_2", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (hasClanRelicInInventory)
                return false;

            if (pryTheFlameRubyComplete)
                return true;

            if (mysteriousRelicsNeedsFindOnly &&
                !string.IsNullOrEmpty(combinedText) &&
                !combinedText.Contains("Valley of the Titans", StringComparison.OrdinalIgnoreCase) &&
                !combinedText.Contains("Ancient Seals", StringComparison.OrdinalIgnoreCase) &&
                !combinedText.Contains("Titan Grotto", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return false;
        }

        /// <summary>
        /// Returns true when two Act 2 zone IDs belong to different independent Caravan spokes
        /// (e.g., G2_6 Valley of the Titans vs. G2_5_2 The Bone Pits).
        /// </summary>
        public static bool IsAct2SpokeMismatch(string areaIdA, string areaIdB)
        {
            string spokeA = GetAct2SpokeRootAreaId(areaIdA);
            string spokeB = GetAct2SpokeRootAreaId(areaIdB);
            return !string.IsNullOrEmpty(spokeA) &&
                   !string.IsNullOrEmpty(spokeB) &&
                   !string.Equals(spokeA, spokeB, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Maps Act 2 zone IDs to their independent Caravan spoke root off The Ardura Caravan (G2_town).
        /// </summary>
        private static string GetAct2SpokeRootAreaId(string areaId)
        {
            if (string.IsNullOrEmpty(areaId)) return null;
            if (areaId.Equals("G2_10_1", StringComparison.OrdinalIgnoreCase) ||
                areaId.Equals("G2_10_2", StringComparison.OrdinalIgnoreCase))
                return "G2_10_1";
            if (areaId.Equals("G2_2", StringComparison.OrdinalIgnoreCase) ||
                areaId.Equals("G2_3", StringComparison.OrdinalIgnoreCase))
                return "G2_2";
            if (areaId.Equals("G2_5_1", StringComparison.OrdinalIgnoreCase) ||
                areaId.Equals("G2_5_2", StringComparison.OrdinalIgnoreCase))
                return "G2_5_1";
            if (areaId.Equals("G2_4_1", StringComparison.OrdinalIgnoreCase) ||
                areaId.Equals("G2_4_2", StringComparison.OrdinalIgnoreCase) ||
                areaId.Equals("G2_4_3", StringComparison.OrdinalIgnoreCase))
                return "G2_4_1";
            if (areaId.Equals("G2_6", StringComparison.OrdinalIgnoreCase) ||
                areaId.Equals("G2_7", StringComparison.OrdinalIgnoreCase))
                return "G2_6";
            if (areaId.Equals("G2_8", StringComparison.OrdinalIgnoreCase) ||
                areaId.Equals("G2_9_1", StringComparison.OrdinalIgnoreCase) ||
                areaId.Equals("G2_9_2", StringComparison.OrdinalIgnoreCase))
                return "G2_8";
            if (areaId.Equals("G2_12", StringComparison.OrdinalIgnoreCase))
                return "G2_12";
            if (areaId.Equals("G2_13", StringComparison.OrdinalIgnoreCase))
                return "G2_13";
            return null;
        }

        /// <summary>
        /// Gets the best unlocked waypoint areaId to travel toward the target speedrun node.
        /// Evaluates across all campaign acts, keeping Act 2 spokes, Act 3/Interlude 2 branches, and Act 4 islands properly rooted.
        /// </summary>
        public static string GetBestUnlockedWaypointAreaId(SpeedrunNode targetNode)
        {
            if (targetNode == null) return null;
            if (!EnableLegacyInterludeRoutes && IsLegacyInterludeNode(targetNode))
                return null;

            var availableWps = GetAvailableWaypointAreaIds();

            // Direct waypoint match (skip waypoints recently rejected with AreaNotFound so parent/island fallback can run)
            if (!string.IsNullOrEmpty(targetNode.ParentWaypointAreaId) &&
                (EnableLegacyInterludeRoutes || !IsLegacyInterludeAreaId(targetNode.ParentWaypointAreaId)) &&
                availableWps.Contains(targetNode.ParentWaypointAreaId) &&
                !IsWaypointUnreached(targetNode.ParentWaypointAreaId))
            {
                return targetNode.ParentWaypointAreaId;
            }
            if (string.Equals(targetNode.ParentWaypointAreaId, "G4_11_1b", StringComparison.OrdinalIgnoreCase) &&
                availableWps.Contains("G4_11_1a") && !IsWaypointUnreached("G4_11_1a"))
                return "G4_11_1a";

            // Act 2 Caravan spokes are disjoint branches from The Ardura Caravan (G2_town)
            if (targetNode.Act == 2 &&
                !targetNode.AreaId.Equals("G2_1", StringComparison.OrdinalIgnoreCase) &&
                !targetNode.AreaId.Equals("G2_town", StringComparison.OrdinalIgnoreCase))
            {
                string spokeRoot = GetAct2SpokeRootAreaId(targetNode.AreaId);
                if (!string.IsNullOrEmpty(spokeRoot))
                {
                    var sameSpokePrior = AllActsRoute
                        .Where(n => n.Act == 2 &&
                                    n.StepIndex <= targetNode.StepIndex &&
                                    string.Equals(GetAct2SpokeRootAreaId(n.AreaId), spokeRoot, StringComparison.OrdinalIgnoreCase) &&
                                    (string.Equals(n.AreaId, targetNode.AreaId, StringComparison.OrdinalIgnoreCase) ||
                                     !IsDeadEndSideZone(n.AreaId)) &&
                                    availableWps.Contains(n.ParentWaypointAreaId))
                        .OrderByDescending(n => n.StepIndex)
                        .FirstOrDefault();
                    if (sameSpokePrior != null)
                        return sameSpokePrior.ParentWaypointAreaId;
                }
                return availableWps.Contains("G2_town") ? "G2_town" : null;
            }

            // Act 3 zones directly rooted at Ziggurat Encampment (G3_town): The Drowned City (G3_8), Temple of Kopec (G3_12), Utzaal (G3_14)
            if (targetNode.Act == 3 &&
                (targetNode.AreaId.Equals("G3_8", StringComparison.OrdinalIgnoreCase) ||
                 targetNode.AreaId.Equals("G3_12", StringComparison.OrdinalIgnoreCase) ||
                 targetNode.AreaId.Equals("G3_14", StringComparison.OrdinalIgnoreCase)))
            {
                return availableWps.Contains("G3_town") ? "G3_town" : null;
            }

            // Act 4 islands are disjoint branches from Kingsmarch (G4_town): check direct parent sub-zone (e.g. G4_4_2 for G4_4_3), then island root, then G4_town
            if (targetNode.Act == 4)
            {
                if (targetNode.AreaId.Equals("G4_4_3", StringComparison.OrdinalIgnoreCase) && availableWps.Contains("G4_4_2"))
                    return "G4_4_2";
                string rootIsland = GetAct4IslandRootAreaId(targetNode.AreaId);
                if (!string.IsNullOrEmpty(rootIsland) && availableWps.Contains(rootIsland))
                    return rootIsland;
                return availableWps.Contains("G4_town") ? "G4_town" : null;
            }

            // Interludes (legacy Act 6, only when EnableLegacyInterludeRoutes=true)
            if (EnableLegacyInterludeRoutes && targetNode.Act == 6 && IsLegacyInterludeNode(targetNode))
            {
                int targetInterlude = GetInterludeIndex(targetNode.AreaId);
                int targetIdx6 = targetNode.StepIndex;
                bool targetInP2KhatalBranch =
                    targetNode.AreaId.Equals("P2_2", StringComparison.OrdinalIgnoreCase) ||
                    targetNode.AreaId.Equals("P2_3", StringComparison.OrdinalIgnoreCase);
                var sameInterludePrior = AllActsRoute
                    .Where(n => n.Act == 6 &&
                                GetInterludeIndex(n.AreaId) == targetInterlude &&
                                n.StepIndex <= targetIdx6 &&
                                (targetInP2KhatalBranch ||
                                 (!string.Equals(n.AreaId, "P2_2", StringComparison.OrdinalIgnoreCase) &&
                                  !string.Equals(n.AreaId, "P2_3", StringComparison.OrdinalIgnoreCase))) &&
                                (string.Equals(n.AreaId, targetNode.AreaId, StringComparison.OrdinalIgnoreCase) ||
                                 !IsDeadEndSideZone(n.AreaId)) &&
                                availableWps.Contains(n.ParentWaypointAreaId))
                    .OrderByDescending(n => n.StepIndex)
                    .FirstOrDefault();
                if (sameInterludePrior != null)
                    return sameInterludePrior.ParentWaypointAreaId;

                string interludeTown = targetInterlude == 1 ? "P1_Town" : targetInterlude == 2 ? "P2_Town" : targetInterlude == 3 ? "P3_Town" : null;
                if (!string.IsNullOrEmpty(interludeTown) && availableWps.Contains(interludeTown))
                    return interludeTown;
                return null;
            }

            // PoE2 1.0.0 Acts 5-6 config-driven nodes (non-Interlude)
            if (targetNode.Act >= 5 && !IsLegacyInterludeNode(targetNode))
            {
                var hooks = Loaded1_0Hooks;
                var priorAct5Or6 = hooks.Acts5And6Nodes?
                    .Where(n => n != null && !IsLegacyInterludeNode(n) &&
                                n.Act <= targetNode.Act &&
                                (n.Act < targetNode.Act || n.StepIndex <= targetNode.StepIndex) &&
                                (string.Equals(n.AreaId, targetNode.AreaId, StringComparison.OrdinalIgnoreCase) ||
                                 (!IsDeadEndSideZone(n.AreaId) &&
                                  !(targetNode.Act == 5 && targetNode.StepIndex >= 502 && string.Equals(n.AreaId, "G5_1", StringComparison.OrdinalIgnoreCase)))) &&
                                !string.IsNullOrEmpty(n.ParentWaypointAreaId) &&
                                availableWps.Contains(n.ParentWaypointAreaId) &&
                                !IsWaypointUnreached(n.ParentWaypointAreaId))
                    .OrderByDescending(n => n.Act)
                    .ThenByDescending(n => n.StepIndex)
                    .FirstOrDefault();
                if (priorAct5Or6 != null)
                    return priorAct5Or6.ParentWaypointAreaId;

                string configuredTownWp = hooks.Acts5And6TownAreaIds?
                    .FirstOrDefault(id => !string.IsNullOrWhiteSpace(id) && availableWps.Contains(id.Trim()) && !IsWaypointUnreached(id.Trim()));
                if (!string.IsNullOrEmpty(configuredTownWp))
                    return configuredTownWp;

                return availableWps.Contains("G4_town") ? "G4_town" : null;
            }

            // Find the highest unlocked waypoint index before this target (never use optional G2_13 Sekhemas,
            // Act 3 Jiquani branch when targeting outside Jiquani, or dead-end side zones as progression fallbacks)
            int targetIdx = targetNode.StepIndex;
            bool targetInJiquaniBranch =
                targetNode.AreaId.Equals("G3_5", StringComparison.OrdinalIgnoreCase) ||
                targetNode.AreaId.Equals("G3_6_1", StringComparison.OrdinalIgnoreCase) ||
                targetNode.AreaId.Equals("G3_6_2", StringComparison.OrdinalIgnoreCase);
            var bestPrior = GetActiveCampaignRouteNodes()
                .Where(n => n.StepIndex <= targetIdx &&
                            !string.Equals(n.AreaId, "G2_13", StringComparison.OrdinalIgnoreCase) &&
                            (targetInJiquaniBranch ||
                             (!string.Equals(n.AreaId, "G3_5", StringComparison.OrdinalIgnoreCase) &&
                              !string.Equals(n.AreaId, "G3_6_1", StringComparison.OrdinalIgnoreCase) &&
                              !string.Equals(n.AreaId, "G3_6_2", StringComparison.OrdinalIgnoreCase))) &&
                            (string.Equals(n.AreaId, targetNode.AreaId, StringComparison.OrdinalIgnoreCase) ||
                             !IsDeadEndSideZone(n.AreaId)) &&
                            !string.IsNullOrEmpty(n.ParentWaypointAreaId) &&
                            availableWps.Contains(n.ParentWaypointAreaId))
                .OrderByDescending(n => n.StepIndex)
                .FirstOrDefault();

            return bestPrior?.ParentWaypointAreaId;
        }

        /// <summary>
        /// Returns true when Act 3 SearchForTheVaalRepository instructs returning to Jungle Ruins (G3_3)
        /// with the large Soul Core to activate the Stone Altar (draining water to The Matlan Waterways).
        /// </summary>
        public static bool ShouldReturnToJungleRuinsForStoneAltar(
            int questStateId,
            string questStateText,
            string questProgressText,
            IReadOnlyCollection<string> trackerTexts)
        {
            if (questStateId == 35)
                return true;

            bool MatchesStoneAltar(string text) =>
                !string.IsNullOrWhiteSpace(text) &&
                ((text.Contains("Jungle Ruins", StringComparison.OrdinalIgnoreCase) &&
                  text.Contains("Stone Altar", StringComparison.OrdinalIgnoreCase)) ||
                 text.Contains("retrieved the large Soul Core", StringComparison.OrdinalIgnoreCase));

            if (MatchesStoneAltar(questStateText) || MatchesStoneAltar(questProgressText))
                return true;

            return trackerTexts != null && trackerTexts.Any(MatchesStoneAltar);
        }

        public static bool IsDeadEndSideZone(string areaId)
        {
            if (string.IsNullOrEmpty(areaId))
                return false;
            return
                // Act 1
                string.Equals(areaId, "G1_3", StringComparison.OrdinalIgnoreCase) ||        // Mud Burrow -> Clearfell
                string.Equals(areaId, "G1_5", StringComparison.OrdinalIgnoreCase) ||        // The Red Vale -> G1_4
                string.Equals(areaId, "G1_8", StringComparison.OrdinalIgnoreCase) ||        // Mausoleum -> G1_7
                string.Equals(areaId, "G1_9", StringComparison.OrdinalIgnoreCase) ||        // Tomb of the Consort -> G1_7
                string.Equals(areaId, "G1_12", StringComparison.OrdinalIgnoreCase) ||       // Freythorn -> G1_11
                // Act 2
                string.Equals(areaId, "G2_10_2", StringComparison.OrdinalIgnoreCase) ||     // Mawdun Mine -> Caravan
                string.Equals(areaId, "G2_3", StringComparison.OrdinalIgnoreCase) ||        // The Halani Gates -> Caravan
                string.Equals(areaId, "G2_5_2", StringComparison.OrdinalIgnoreCase) ||      // The Bone Pits -> Caravan
                string.Equals(areaId, "G2_7", StringComparison.OrdinalIgnoreCase) ||        // The Titan Grotto -> Caravan
                string.Equals(areaId, "G2_4_3", StringComparison.OrdinalIgnoreCase) ||      // Buried Shrines -> Caravan
                string.Equals(areaId, "G2_9_2", StringComparison.OrdinalIgnoreCase) ||      // Spires of Deshar -> Caravan
                string.Equals(areaId, "G2_13", StringComparison.OrdinalIgnoreCase) ||       // Trial of the Sekhemas -> Caravan/Deshar
                // Act 3
                string.Equals(areaId, "G3_2_2", StringComparison.OrdinalIgnoreCase) ||      // The Matlan Waterways -> Town (once drained, State=32)
                string.Equals(areaId, "G3_4", StringComparison.OrdinalIgnoreCase) ||        // Venom Crypts -> Town
                string.Equals(areaId, "G3_6_2", StringComparison.OrdinalIgnoreCase) ||      // Jiquani's Sanctum -> Town
                string.Equals(areaId, "G3_7", StringComparison.OrdinalIgnoreCase) ||        // The Azak Bog -> Town
                string.Equals(areaId, "G3_9", StringComparison.OrdinalIgnoreCase) ||        // The Molten Vault -> Town
                string.Equals(areaId, "G3_10_Airlock", StringComparison.OrdinalIgnoreCase) || // Temple of Chaos -> Town
                string.Equals(areaId, "G3_11", StringComparison.OrdinalIgnoreCase) ||       // Apex of Filth -> Town
                string.Equals(areaId, "G3_12", StringComparison.OrdinalIgnoreCase) ||       // Temple of Kopec -> Town
                string.Equals(areaId, "G3_17", StringComparison.OrdinalIgnoreCase) ||       // The Black Chambers -> Town
                // Act 4
                string.Equals(areaId, "G4_3_2", StringComparison.OrdinalIgnoreCase) ||      // Singing Caverns -> Kingsmarch
                string.Equals(areaId, "G4_7", StringComparison.OrdinalIgnoreCase) ||        // Shrike Island -> Kingsmarch
                string.Equals(areaId, "G4_5_2", StringComparison.OrdinalIgnoreCase) ||      // Solitary Confinement -> Kingsmarch
                string.Equals(areaId, "G4_1_2", StringComparison.OrdinalIgnoreCase) ||      // Volcanic Warrens -> Kingsmarch
                // Act 5
                string.Equals(areaId, "G5_6", StringComparison.OrdinalIgnoreCase) ||      // The Grand Arena -> The Hideaway / Plaza of Patrons
                string.Equals(areaId, "G5_8_2", StringComparison.OrdinalIgnoreCase) ||    // Blighted Crypt -> The Hallowed Tombs (dead-end off G5_8_1)
                // Act 6 (parallel dead-end Dream spokes branching off G6_1 Corrupted Expanse)
                string.Equals(areaId, "G6_2", StringComparison.OrdinalIgnoreCase) ||      // Asala's Dream -> Corrupted Expanse (G6_1)
                string.Equals(areaId, "G6_3", StringComparison.OrdinalIgnoreCase) ||      // Doryani's Dream -> Corrupted Expanse (G6_1)
                string.Equals(areaId, "G6_4", StringComparison.OrdinalIgnoreCase) ||      // Tavakai's Dream -> Corrupted Expanse (G6_1)
                string.Equals(areaId, "G4_4_3", StringComparison.OrdinalIgnoreCase) ||      // Trial of the Ancestors -> Kingsmarch
                string.Equals(areaId, "G4_2_2", StringComparison.OrdinalIgnoreCase) ||      // Journey's End -> Kingsmarch
                string.Equals(areaId, "G4_13", StringComparison.OrdinalIgnoreCase) ||       // Plunder's Point -> Kingsmarch
                string.Equals(areaId, "G4_10", StringComparison.OrdinalIgnoreCase) ||       // The Excavation -> Kingsmarch
                string.Equals(areaId, "G4_11_2", StringComparison.OrdinalIgnoreCase) ||     // Heart of the Tribe -> Kingsmarch
                // Interludes 1-3
                string.Equals(areaId, "P1_2", StringComparison.OrdinalIgnoreCase) ||        // Stones of Serle
                string.Equals(areaId, "P1_5", StringComparison.OrdinalIgnoreCase) ||        // Wolvenhold
                string.Equals(areaId, "P1_6", StringComparison.OrdinalIgnoreCase) ||        // Holten Estate
                string.Equals(areaId, "P2_3", StringComparison.OrdinalIgnoreCase) ||        // Sel Khari Sanctuary
                string.Equals(areaId, "P2_7", StringComparison.OrdinalIgnoreCase) ||        // Qimah Reservoir
                string.Equals(areaId, "P3_4", StringComparison.OrdinalIgnoreCase) ||        // Howling Caves
                string.Equals(areaId, "P3_7", StringComparison.OrdinalIgnoreCase);          // The Cuachic Vault
        }

        /// <summary>
        /// Selects a safe unlocked non-town campaign waypoint 1-2 steps behind currentAreaId
        /// for XP/gold/gear farming when the bot is dying repeatedly in a zone or boss fight.
        /// </summary>
        public static string GetFarmFallbackWaypointAreaId(string currentAreaId)
        {
            var availableWps = GetAvailableWaypointAreaIds();
            if (availableWps == null || availableWps.Count == 0)
                return null;

            var activeNodes = GetActiveCampaignRouteNodes();
            var currentNode = !string.IsNullOrEmpty(currentAreaId)
                ? activeNodes.FirstOrDefault(n => string.Equals(n.AreaId, currentAreaId, StringComparison.OrdinalIgnoreCase))
                : null;
            int maxStep = currentNode?.StepIndex ?? int.MaxValue;
            int minAct = currentNode?.Act ?? (LokiPoe.CurrentWorldArea?.Act ?? 1);

            var sameActNode = activeNodes
                .Where(n => !n.IsTown &&
                            n.Act == minAct &&
                            n.StepIndex < maxStep &&
                            !string.Equals(n.AreaId, "G1_1", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(n.AreaId, "G2_13", StringComparison.OrdinalIgnoreCase) &&
                            !string.IsNullOrEmpty(n.AreaId) &&
                            availableWps.Contains(n.AreaId))
                .OrderByDescending(n => n.StepIndex)
                .FirstOrDefault();
            if (sameActNode != null)
                return sameActNode.AreaId;

            var anyPriorNode = activeNodes
                .Where(n => !n.IsTown &&
                            n.StepIndex < maxStep &&
                            !string.Equals(n.AreaId, "G1_1", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(n.AreaId, "G2_13", StringComparison.OrdinalIgnoreCase) &&
                            !string.IsNullOrEmpty(n.AreaId) &&
                            availableWps.Contains(n.AreaId))
                .OrderByDescending(n => n.StepIndex)
                .FirstOrDefault();
            if (anyPriorNode != null)
                return anyPriorNode.AreaId;

            return !string.IsNullOrEmpty(currentAreaId) && availableWps.Contains(currentAreaId)
                ? currentAreaId
                : null;
        }

        /// <summary>
        /// Returns true when the bot is currently in an earlier/completed campaign zone (not Town)
        /// and a later unlocked Waypoint exists for the active speedrun target, so portaling to Town
        /// and fast-traveling via the Town Waypoint skips walking through the wrong zone.
        /// Handles dead-end zones across Acts 1, 2, 3, and 4.
        /// </summary>
        public static bool ShouldPortalToTownForWaypointSkip(
            string currentAreaId,
            out SpeedrunNode targetNode,
            out string bestWpAreaId)
        {
            targetNode = null;
            bestWpAreaId = null;
            if (LokiPoe.CurrentWorldArea?.IsMap == true)
                return false;

            targetNode = GetCurrentSpeedrunTarget();

            if (string.IsNullOrEmpty(currentAreaId) || targetNode == null)
                return false;

            string normalizedCurrentAreaId = NormalizeRouterAreaAlias(currentAreaId);
            bool isDeadEndSideZone = IsDeadEndSideZone(normalizedCurrentAreaId);
            var activeRouteNodes = GetActiveCampaignRouteNodes();
            var currentNode = activeRouteNodes.FirstOrDefault(n =>
                string.Equals(n.AreaId, normalizedCurrentAreaId, StringComparison.OrdinalIgnoreCase));
            if ((currentNode == null && !isDeadEndSideZone) || (currentNode != null && currentNode.IsTown))
                return false;

            if (string.Equals(normalizedCurrentAreaId, targetNode.AreaId, StringComparison.OrdinalIgnoreCase))
                return false;

            if (string.Equals(targetNode.AreaId, "G4_town", StringComparison.OrdinalIgnoreCase) &&
                normalizedCurrentAreaId.StartsWith("G4_", StringComparison.OrdinalIgnoreCase))
            {
                bool g4BossZoneDone =
                    IsAct4IslandChainComplete(normalizedCurrentAreaId, null, null, null, normalizedCurrentAreaId) ||
                    (normalizedCurrentAreaId.Equals("G4_5_2", StringComparison.OrdinalIgnoreCase) &&
                     LokiPoe.ObjectManager.Objects.Any(o => o != null && o.IsValid && !o.IsTargetable &&
                         (o.Metadata ?? string.Empty).Contains("HoodedMentorSolitaryConfinementSummon", StringComparison.OrdinalIgnoreCase)));
                bool needsKingsmarchReturn = g4BossZoneDone || GetActiveQuestTrackerTexts().Any(q =>
                    !q.Contains("Hideout", StringComparison.OrdinalIgnoreCase) &&
                    (q.Contains("Return to Kingsmarch", StringComparison.OrdinalIgnoreCase) ||
                     q.Contains("Return to Kanu", StringComparison.OrdinalIgnoreCase) ||
                     q.Contains("Return to Makoru", StringComparison.OrdinalIgnoreCase) ||
                     q.Contains("offered you a reward", StringComparison.OrdinalIgnoreCase) ||
                     (normalizedCurrentAreaId.Equals("G4_11_1a", StringComparison.OrdinalIgnoreCase) &&
                      q.Contains("Speak to Makoru", StringComparison.OrdinalIgnoreCase))));
                if (!needsKingsmarchReturn)
                    return false;

                if (GetAvailableWaypointAreaIds().Contains("G4_town"))
                {
                    bestWpAreaId = "G4_town";
                    return true;
                }
            }

            // Dead-end side zones across all acts (no forward exit to the next zone): fast-travel via local Waypoint or Town Portal
            bool isDifferentAct4IslandChain = currentNode != null && currentNode.Act == 4 && targetNode.Act == 4 && !targetNode.IsTown &&
                !string.Equals(GetAct4IslandChainRoot(currentNode.AreaId), GetAct4IslandChainRoot(targetNode.AreaId), StringComparison.OrdinalIgnoreCase);

            // Allow higher-StepIndex completed dead-end zones (e.g. G1_5 -> G1_4, G1_9 -> G1_7, P1_2 -> P1_1) and cross-island jumps!
            if (currentNode != null &&
                currentNode.StepIndex >= targetNode.StepIndex &&
                !targetNode.IsTown &&
                !isDeadEndSideZone &&
                !isDifferentAct4IslandChain)
            {
                return false;
            }

            if (targetNode.IsTown && isDeadEndSideZone)
            {
                bestWpAreaId = targetNode.AreaId;
                return true;
            }

            if (isDifferentAct4IslandChain)
            {
                string targetIslandWp = GetBestUnlockedWaypointAreaId(targetNode);
                if (!string.IsNullOrEmpty(targetIslandWp))
                {
                    bestWpAreaId = targetIslandWp;
                    return true;
                }
                if (GetAvailableWaypointAreaIds().Contains("G4_town"))
                {
                    bestWpAreaId = "G4_town";
                    return true;
                }
            }

            bestWpAreaId = GetBestUnlockedWaypointAreaId(targetNode);
            if (string.IsNullOrEmpty(bestWpAreaId) ||
                string.Equals(bestWpAreaId, normalizedCurrentAreaId, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(bestWpAreaId, currentAreaId, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            string wpId = bestWpAreaId;
            var wpNode = activeRouteNodes.FirstOrDefault(n =>
                string.Equals(n.AreaId, wpId, StringComparison.OrdinalIgnoreCase));
            if (wpNode == null)
                return false;

            int curAct = currentNode?.Act ?? (LokiPoe.CurrentWorldArea?.Act ?? wpNode.Act);
            if (isDeadEndSideZone && wpNode.Act == curAct)
            {
                return IsCompletedDeadEndSideZone(normalizedCurrentAreaId, targetNode, GetAvailableWaypointAreaIds(), GetActiveQuestTrackerTexts());
            }

            if (currentNode != null && currentNode.Act == 6 && wpNode.Act == 6 &&
                GetInterludeIndex(currentNode.AreaId) != GetInterludeIndex(wpNode.AreaId) &&
                (!isDeadEndSideZone || IsCompletedDeadEndSideZone(normalizedCurrentAreaId, targetNode, GetAvailableWaypointAreaIds(), GetActiveQuestTrackerTexts())))
                return true;

            if (currentNode != null && wpNode.StepIndex > currentNode.StepIndex)
                return true;

            return isDeadEndSideZone &&
                   IsCompletedDeadEndSideZone(normalizedCurrentAreaId, targetNode, GetAvailableWaypointAreaIds(), GetActiveQuestTrackerTexts());
        }

        /// <summary>
        /// Returns true when wpAreaId is an unlocked field/target waypoint on targetNode's progression branch
        /// (including unlocked ancestor waypoints such as G4_5_1 for G4_5_2 or G2_4_1 for G2_4_3),
        /// rather than requiring a Caravan Desert Map drive or Makoru ship charter in Town.
        /// </summary>
        public static bool IsUnlockedWaypointOnTargetBranch(SpeedrunNode targetNode, string wpAreaId)
        {
            if (targetNode == null || string.IsNullOrWhiteSpace(wpAreaId))
                return false;

            if (string.Equals(wpAreaId, targetNode.AreaId, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrEmpty(targetNode.ParentWaypointAreaId) &&
                 string.Equals(wpAreaId, targetNode.ParentWaypointAreaId, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            if (targetNode.IsTown)
                return false;

            if (wpAreaId.EndsWith("_town", StringComparison.OrdinalIgnoreCase))
                return false;

            // Never treat a dead-end side zone (e.g. G5_6 The Grand Arena) as a stepping-stone waypoint toward a different target zone.
            if (IsDeadEndSideZone(wpAreaId) && !string.Equals(wpAreaId, targetNode.AreaId, StringComparison.OrdinalIgnoreCase))
                return false;

            if (targetNode.Act == 4)
            {
                string targetRoot = GetAct4IslandChainRoot(targetNode.AreaId);
                string wpRoot = GetAct4IslandChainRoot(wpAreaId);
                return !string.IsNullOrEmpty(targetRoot) &&
                       string.Equals(targetRoot, wpRoot, StringComparison.OrdinalIgnoreCase);
            }

            if (targetNode.Act == 2)
            {
                string targetSpoke = GetAct2SpokeRootAreaId(targetNode.AreaId);
                string wpSpoke = GetAct2SpokeRootAreaId(wpAreaId);
                return !string.IsNullOrEmpty(targetSpoke) &&
                       string.Equals(targetSpoke, wpSpoke, StringComparison.OrdinalIgnoreCase);
            }

            if (targetNode.Act == 6)
            {
                if (IsLegacyInterludeNode(targetNode))
                {
                    int targetInterlude = GetInterludeIndex(targetNode.AreaId);
                    return targetInterlude > 0 && targetInterlude == GetInterludeIndex(wpAreaId);
                }

                var hooks = Loaded1_0Hooks;
                bool wpInAct6Nodes = hooks?.Acts5And6Nodes != null &&
                    hooks.Acts5And6Nodes.Any(n => n != null && !n.IsTown && n.Act == 6 &&
                        !IsLegacyInterludeNode(n) &&
                        n.StepIndex <= targetNode.StepIndex &&
                        (string.Equals(n.AreaId, wpAreaId, StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(n.ParentWaypointAreaId, wpAreaId, StringComparison.OrdinalIgnoreCase)));
                return wpInAct6Nodes || wpAreaId.StartsWith("G6_", StringComparison.OrdinalIgnoreCase);
            }

            if (targetNode.Act == 5)
            {
                // G5_1 (Oriath Harbour) is the intro dock zone before G5_town (The Hideaway);
                // once targeting Slums of Theopolis (StepIndex >= 502) or later, never warp back to G5_1.
                if (string.Equals(wpAreaId, "G5_1", StringComparison.OrdinalIgnoreCase) &&
                    targetNode.StepIndex >= 502)
                {
                    return false;
                }

                var hooks = Loaded1_0Hooks;
                bool wpInAct5Nodes = hooks?.Acts5And6Nodes != null &&
                    hooks.Acts5And6Nodes.Any(n => n != null && !n.IsTown && n.Act == 5 &&
                        !IsLegacyInterludeNode(n) &&
                        n.StepIndex <= targetNode.StepIndex &&
                        (string.Equals(n.AreaId, wpAreaId, StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(n.ParentWaypointAreaId, wpAreaId, StringComparison.OrdinalIgnoreCase)));
                return wpInAct5Nodes || wpAreaId.StartsWith("G5_", StringComparison.OrdinalIgnoreCase);
            }

            var wpNode = GetActiveCampaignRouteNodes().FirstOrDefault(n => string.Equals(n.AreaId, wpAreaId, StringComparison.OrdinalIgnoreCase));
            return wpNode != null && !wpNode.IsTown && wpNode.Act == targetNode.Act && wpNode.StepIndex <= targetNode.StepIndex;
        }

        public static bool IsCompletedDeadEndSideZone(
            string normalizedAreaId,
            SpeedrunNode targetNode,
            HashSet<string> availableWps,
            IReadOnlyList<string> allQuestTexts)
        {
            if (string.IsNullOrEmpty(normalizedAreaId))
                return false;

            availableWps ??= GetAvailableWaypointAreaIds();
            allQuestTexts ??= GetActiveQuestTrackerTexts();
            string combined = string.Join(" ", allQuestTexts);

            if (normalizedAreaId.Equals("G1_3", StringComparison.OrdinalIgnoreCase))
            {
                return targetNode != null &&
                       !string.Equals(targetNode.AreaId, "G1_3", StringComparison.OrdinalIgnoreCase) &&
                       !combined.Contains("Mud Burrow", StringComparison.OrdinalIgnoreCase);
            }

            if (normalizedAreaId.Equals("G1_5", StringComparison.OrdinalIgnoreCase))
            {
                bool hasSpikes = false;
                try
                {
                    var inv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main);
                    hasSpikes = inv?.Items?.Any(i => i != null &&
                        ((i.Name ?? string.Empty).Contains("Runed", StringComparison.OrdinalIgnoreCase) ||
                         (i.Name ?? string.Empty).Contains("Spike", StringComparison.OrdinalIgnoreCase) ||
                         (i.Name ?? string.Empty).Contains("Girdle", StringComparison.OrdinalIgnoreCase))) ?? false;
                }
                catch { }
                return hasSpikes ||
                       availableWps.Contains("G1_6") ||
                       availableWps.Contains("G1_7") ||
                       combined.Contains("Tree of Souls", StringComparison.OrdinalIgnoreCase) ||
                       combined.Contains("Runic Seal", StringComparison.OrdinalIgnoreCase) ||
                       combined.Contains("Pierce", StringComparison.OrdinalIgnoreCase);
            }

            if (normalizedAreaId.Equals("G1_8", StringComparison.OrdinalIgnoreCase))
            {
                GetCemeteryProgressionStage(out bool needMausoleum, out _, out _);
                return !needMausoleum;
            }

            if (normalizedAreaId.Equals("G1_9", StringComparison.OrdinalIgnoreCase))
            {
                GetCemeteryProgressionStage(out _, out bool needTomb, out _);
                return !needTomb;
            }

            if (normalizedAreaId.Equals("G1_12", StringComparison.OrdinalIgnoreCase))
            {
                bool hasSkull = false;
                try
                {
                    var inv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main);
                    hasSkull = inv?.Items?.Any(i => i != null &&
                        (i.Name ?? string.Empty).Contains("Gembloom", StringComparison.OrdinalIgnoreCase)) ?? false;
                }
                catch { }
                if (hasSkull ||
                    combined.Contains("Return to Finn", StringComparison.OrdinalIgnoreCase) ||
                    availableWps.Any(w => w.StartsWith("G2_", StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }
                bool kingDead = false;
                try
                {
                    kingDead = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                        .Any(m => m != null && m.IsValid && m.IsDead && m.Rarity == Rarity.Unique &&
                                  (m.Name ?? string.Empty).Contains("King in the Mists", StringComparison.OrdinalIgnoreCase));
                }
                catch { }
                return kingDead && HasBossCorpseSettled("G1_12:KingInTheMists", 2500);
            }

            if (normalizedAreaId.Equals("G3_4", StringComparison.OrdinalIgnoreCase))
            {
                bool hasVenom = false;
                try
                {
                    var inv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main);
                    hasVenom = inv?.Items?.Any(i => i != null &&
                        (i.Name ?? string.Empty).Contains("Venom", StringComparison.OrdinalIgnoreCase)) ?? false;
                }
                catch { }
                return hasVenom ||
                       combined.Contains("Take a Venom Draught", StringComparison.OrdinalIgnoreCase) ||
                       availableWps.Any(w => w.StartsWith("G4_", StringComparison.OrdinalIgnoreCase));
            }

            if (normalizedAreaId.StartsWith("G4_", StringComparison.OrdinalIgnoreCase))
            {
                if (IsAct4IslandChainComplete(normalizedAreaId, availableWps, allQuestTexts, null, normalizedAreaId))
                    return true;
                return targetNode != null &&
                       !string.Equals(targetNode.AreaId, normalizedAreaId, StringComparison.OrdinalIgnoreCase) &&
                       string.Equals(GetAct4IslandChainRoot(targetNode.AreaId), GetAct4IslandChainRoot(normalizedAreaId), StringComparison.OrdinalIgnoreCase);
            }

            if (normalizedAreaId.Equals("G5_6", StringComparison.OrdinalIgnoreCase))
            {
                bool hasVeronica = false;
                try
                {
                    var inv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main);
                    hasVeronica = inv?.Items?.Any(i => i != null &&
                        (i.Name ?? string.Empty).Contains("Veronica", StringComparison.OrdinalIgnoreCase)) ?? false;
                }
                catch { }
                return hasVeronica ||
                       (!combined.Contains("Locate Thrax", StringComparison.OrdinalIgnoreCase) &&
                        !combined.Contains("The Grand Arena", StringComparison.OrdinalIgnoreCase) &&
                        !combined.Contains("Grand Arena", StringComparison.OrdinalIgnoreCase));
            }

            if (normalizedAreaId.Equals("G5_8_2", StringComparison.OrdinalIgnoreCase))
            {
                return !combined.Contains("Blighted Crypt", StringComparison.OrdinalIgnoreCase) &&
                       (combined.Contains("Gardens of Cecilia", StringComparison.OrdinalIgnoreCase) ||
                        availableWps.Any(w => w.Equals("G5_9", StringComparison.OrdinalIgnoreCase)) ||
                        (targetNode != null && !targetNode.AreaId.Equals("G5_8_2", StringComparison.OrdinalIgnoreCase)));
            }

            if (normalizedAreaId.Equals("G6_2", StringComparison.OrdinalIgnoreCase) ||
                normalizedAreaId.Equals("G6_3", StringComparison.OrdinalIgnoreCase) ||
                normalizedAreaId.Equals("G6_4", StringComparison.OrdinalIgnoreCase))
            {
                string questId = normalizedAreaId.Equals("G6_2", StringComparison.OrdinalIgnoreCase) ? "A6Asala"
                    : normalizedAreaId.Equals("G6_3", StringComparison.OrdinalIgnoreCase) ? "A6Doryani"
                    : "A6Tavakai";
                string npcToken = normalizedAreaId.Equals("G6_2", StringComparison.OrdinalIgnoreCase) ? "Asala"
                    : normalizedAreaId.Equals("G6_3", StringComparison.OrdinalIgnoreCase) ? "Doryani"
                    : "Tavakai";
                string questTitleToken = normalizedAreaId.Equals("G6_2", StringComparison.OrdinalIgnoreCase) ? "Saving the Sekhema"
                    : normalizedAreaId.Equals("G6_3", StringComparison.OrdinalIgnoreCase) ? "Saving the Thaumaturge"
                    : "Saving the Chieftain";

                try
                {
                    var qs = LokiPoe.InGameState.GetCurrentQuestStates();
                    if (qs != null && qs.TryGetValue(questId, out var dreamQuest) &&
                        dreamQuest.Value != null)
                    {
                        return dreamQuest.Value.Id == 0;
                    }
                }
                catch { }

                if (allQuestTexts != null && allQuestTexts.Count > 0 &&
                    !combined.Contains(npcToken, StringComparison.OrdinalIgnoreCase) &&
                    !combined.Contains(questTitleToken, StringComparison.OrdinalIgnoreCase) &&
                    (combined.Contains("Dream", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Domain of the Beast", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Nexus of Nightmare", StringComparison.OrdinalIgnoreCase) ||
                     (targetNode != null && !string.Equals(targetNode.AreaId, normalizedAreaId, StringComparison.OrdinalIgnoreCase))))
                {
                    return true;
                }

                return false;
            }

            if (normalizedAreaId.Equals("G2_13", StringComparison.OrdinalIgnoreCase) ||
                normalizedAreaId.Equals("G3_10_Airlock", StringComparison.OrdinalIgnoreCase) ||
                normalizedAreaId.Equals("P3_7", StringComparison.OrdinalIgnoreCase) ||
                (normalizedAreaId.Equals("P3_6", StringComparison.OrdinalIgnoreCase) &&
                 targetNode != null && targetNode.AreaId.Equals("P3_4", StringComparison.OrdinalIgnoreCase)) ||
                (normalizedAreaId.StartsWith("P3_", StringComparison.OrdinalIgnoreCase) &&
                 targetNode != null && !targetNode.AreaId.StartsWith("P3_", StringComparison.OrdinalIgnoreCase)))
            {
                return targetNode != null && !string.Equals(targetNode.AreaId, normalizedAreaId, StringComparison.OrdinalIgnoreCase);
            }

            // Generic boss/quest dead-end side zones (e.g. P1_2, P1_5, P2_3, P3_4, G3_7, G3_9, G3_11, G2_10_2, G2_5_2, G2_7, G2_4_3, G2_9_2):
            // Check quest completion for G3_7 (KillTheBogWitch State==0) so re-entering a cleared Azak Bog still fast-exits cleanly,
            // or treat as completed when a Unique boss corpse has settled in the zone.
            if (string.Equals(normalizedAreaId, "G3_2_2", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var qs = LokiPoe.InGameState.GetCurrentQuestStates();
                    if (qs != null && qs.TryGetValue("SearchForTheVaalRepository", out var vaalQ) &&
                        vaalQ.Value != null && (vaalQ.Value.Id == 32 || vaalQ.Value.Id == 0))
                    {
                        return true;
                    }
                }
                catch { }
                return false;
            }
            if (string.Equals(normalizedAreaId, "G3_7", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var qs = LokiPoe.InGameState.GetCurrentQuestStates();
                    if (qs != null && qs.TryGetValue("KillTheBogWitch", out var bogQuest) &&
                        bogQuest.Value != null && bogQuest.Value.Id == 0)
                    {
                        return true;
                    }
                }
                catch { }
            }
            try
            {
                bool uniqueBossDead = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                    .Any(m => m != null && m.IsValid && m.IsDead && m.Rarity == Rarity.Unique);
                if (uniqueBossDead && HasBossCorpseSettled("DeadEnd:" + normalizedAreaId, 2500))
                    return true;
            }
            catch { }

            return false;
        }

        private static string StripLeadingThe(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return string.Empty;
            string t = s.Trim();
            return t.StartsWith("The ", StringComparison.OrdinalIgnoreCase) ? t.Substring(4).Trim() : t;
        }

        /// <summary>
        /// Resolves a SpeedrunNode by exact AreaId/AreaName first, then longest AreaName substring match
        /// (with "The " normalization so "Dreadnought" / "Azak Bog" / "Apex of Filth" resolve accurately).
        /// </summary>
        public static SpeedrunNode FindNodeByAreaNameOrId(string areaNameOrId)
        {
            if (string.IsNullOrWhiteSpace(areaNameOrId))
                return null;

            string trimmed = NormalizeRouterAreaAlias(areaNameOrId.Trim());
            string strippedInput = StripLeadingThe(trimmed);
            var hooksNodes = Loaded1_0Hooks?.Acts5And6Nodes;
            var pool = (hooksNodes != null && hooksNodes.Count > 0)
                ? hooksNodes.Concat(AllActsRoute)
                : AllActsRoute;

            return pool.FirstOrDefault(n =>
                       n != null &&
                       ((!string.IsNullOrEmpty(n.AreaId) && trimmed.Equals(n.AreaId, StringComparison.OrdinalIgnoreCase)) ||
                        (!string.IsNullOrEmpty(n.AreaName) &&
                         (trimmed.Equals(n.AreaName, StringComparison.OrdinalIgnoreCase) ||
                          strippedInput.Equals(StripLeadingThe(n.AreaName), StringComparison.OrdinalIgnoreCase)))))
                   ?? pool
                       .Where(n => n != null && !string.IsNullOrEmpty(n.AreaName) &&
                                   (trimmed.Contains(n.AreaName, StringComparison.OrdinalIgnoreCase) ||
                                    strippedInput.Contains(StripLeadingThe(n.AreaName), StringComparison.OrdinalIgnoreCase)))
                       .OrderByDescending(n => n.AreaName.Length)
                       .FirstOrDefault();
        }

        /// <summary>
        /// Returns true if the given destination area name belongs to an earlier/completed route node
        /// behind the current active quest target across Acts 1 through 4 + Interludes.
        /// </summary>
        public static bool IsAreaBehindSpeedrunTarget(string destinationAreaName)
        {
            if (string.IsNullOrWhiteSpace(destinationAreaName))
                return false;

            var speedTarget = GetCurrentSpeedrunTarget();
            if (speedTarget == null)
                return false;

            var destNode = FindNodeByAreaNameOrId(destinationAreaName);
            if (destNode == null || destNode.IsTown)
                return false;

            // Never classify a forward step from our current zone toward the speedrun target as "behind".
            string curId = NormalizeRouterAreaAlias(LokiPoe.CurrentWorldArea?.Id ?? string.Empty);
            var currentNode = GetActiveCampaignRouteNodes().FirstOrDefault(n =>
                !string.IsNullOrEmpty(n.AreaId) &&
                n.AreaId.Equals(curId, StringComparison.OrdinalIgnoreCase));

            return IsAreaBehindSpeedrunTargetCore(destNode, currentNode, speedTarget);
        }

        /// <summary>
        /// Pure core evaluation for <see cref="IsAreaBehindSpeedrunTarget(string)"/>.
        /// Evaluates Act 2 Caravan spoke mismatches BEFORE the forward-step StepIndex guard so
        /// deeper zones on a wrong spoke (e.g., G2_6 -> G2_7 while targeting G2_5_2) are still
        /// classified as behind/wrong-spoke and never entered as forward exits.
        /// </summary>
        public static bool IsAreaBehindSpeedrunTargetCore(
            SpeedrunNode destNode,
            SpeedrunNode currentNode,
            SpeedrunNode speedTarget)
        {
            if (destNode == null || speedTarget == null || destNode.IsTown)
                return false;

            if (destNode.Act == 2 && speedTarget.Act == 2 &&
                IsAct2SpokeMismatch(destNode.AreaId, speedTarget.AreaId))
            {
                return true;
            }

            // When targeting Valley of the Titans (G2_6) itself (e.g., to insert a Clan Relic at the Medallion),
            // do not treat The Titan Grotto (G2_7) as a valid forward exit.
            if (string.Equals(destNode.AreaId, "G2_7", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(speedTarget.AreaId, "G2_6", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (currentNode != null && !currentNode.IsTown && destNode.StepIndex > currentNode.StepIndex)
                return false;

            if (IsLegacyInterludeNode(destNode) && IsLegacyInterludeNode(speedTarget) &&
                destNode.Act == 6 && speedTarget.Act == 6 &&
                GetInterludeIndex(destNode.AreaId) != GetInterludeIndex(speedTarget.AreaId))
            {
                return true;
            }

            if (string.Equals(destNode.AreaId, "P2_6", StringComparison.OrdinalIgnoreCase) &&
                (string.Equals(speedTarget.AreaId, "P2_1", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(speedTarget.AreaId, "P2_2", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(speedTarget.AreaId, "P2_3", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            return destNode.StepIndex < speedTarget.StepIndex;
        }

        /// <summary>
        /// Dynamically resolves the best town vendor across all acts (Act 1, Act 2, Act 3, Act 4, Interludes, and Hideouts).
        /// Filters strictly by Npc + IsTargetable == true and excludes lore props (e.g. Oswald's Death Journal) and travel NPCs.
        /// </summary>
        public static NetworkObject FindTownVendor(string areaId = null)
            => FindTownVendor(areaId, null);

        public static NetworkObject FindTownVendor(string areaId, ICollection<int> excludeNpcIds)
        {
            string curAreaId = areaId ?? LokiPoe.CurrentWorldArea?.Id ?? string.Empty;
            var allObjects = LokiPoe.ObjectManager.Objects;
            if (allObjects == null) return null;

            // Mandatory guard: filter strictly by Npc, valid, targetable, non-empty Name, and exclude non-vendor props
            var targetableNpcs = allObjects
                .OfType<Npc>()
                .Where(o => o != null && o.IsValid && o.IsTargetable &&
                            !string.IsNullOrEmpty(o.Name) &&
                            (excludeNpcIds == null || !excludeNpcIds.Contains(o.Id)) &&
                            !o.Name.Contains("Journal", StringComparison.OrdinalIgnoreCase) &&
                            !o.Name.Contains("Map", StringComparison.OrdinalIgnoreCase) &&
                            !o.Name.Contains("Bench", StringComparison.OrdinalIgnoreCase) &&
                            !o.Name.Contains("Salvage", StringComparison.OrdinalIgnoreCase) &&
                            !o.Name.Contains("Stash", StringComparison.OrdinalIgnoreCase) &&
                            !o.Name.Contains("Waypoint", StringComparison.OrdinalIgnoreCase) &&
                            !Poe2CraftingAndTownLogistics.IsForgemasterOrReforgingBench(o.Name, o.Metadata) &&
                            !o.Name.Contains("Disenchant", StringComparison.OrdinalIgnoreCase) &&
                            !o.Name.Contains("Well ", StringComparison.OrdinalIgnoreCase) &&
                            !o.Name.Equals("Well", StringComparison.OrdinalIgnoreCase) &&
                            !o.Name.Contains("Altar", StringComparison.OrdinalIgnoreCase) &&
                            !o.Name.Contains("Portal", StringComparison.OrdinalIgnoreCase) &&
                            !o.Name.Contains("Rogue", StringComparison.OrdinalIgnoreCase) &&
                            !o.Name.Contains("Varric", StringComparison.OrdinalIgnoreCase) &&
                            !o.Name.Contains("Hooded One", StringComparison.OrdinalIgnoreCase) &&
                            (LokiPoe.Me == null || ExilePather.PathExistsBetween(LokiPoe.Me.Position, o.Position)))
                .OrderBy(o => o.Distance)
                .ToList();

            if (targetableNpcs.Count == 0) return null;

            Npc FindByPreferredNames(params string[] names)
            {
                foreach (string name in names)
                {
                    var match = targetableNpcs.FirstOrDefault(o =>
                        o.Name.Contains(name, StringComparison.OrdinalIgnoreCase));
                    if (match != null)
                        return match;
                }
                return null;
            }

            // 1. Act-specific named vendor resolution
            if (curAreaId.Equals("G1_town", StringComparison.OrdinalIgnoreCase) ||
                (EnableLegacyInterludeRoutes && curAreaId.Equals("P1_Town", StringComparison.OrdinalIgnoreCase)))
            {
                var v = FindByPreferredNames("Renly", "Una", "Finn");
                if (v != null) return v;
            }
            else if (curAreaId.Equals("G2_town", StringComparison.OrdinalIgnoreCase) ||
                     (EnableLegacyInterludeRoutes && curAreaId.Equals("P2_Town", StringComparison.OrdinalIgnoreCase)))
            {
                var v = FindByPreferredNames("Zarka", "Shambrin", "Risu");
                if (v != null) return v;
            }
            else if (curAreaId.Equals("G3_town", StringComparison.OrdinalIgnoreCase))
            {
                var v = FindByPreferredNames("Servi", "Oswald", "Alva");
                if (v != null) return v;
            }
            else if (curAreaId.Equals("G4_town", StringComparison.OrdinalIgnoreCase))
            {
                var v = FindByPreferredNames("Rog", "Tujen", "Ange", "Alva", "Finn", "Dannig", "Doryani", "Renly");
                if (v != null) return v;
            }
            else if (EnableLegacyInterludeRoutes && curAreaId.Equals("P3_Town", StringComparison.OrdinalIgnoreCase))
            {
                var v = FindByPreferredNames("Hilda", "Doryani", "Delwyn");
                if (v != null) return v;
            }
            else if (!EnableLegacyInterludeRoutes &&
                     (IsConfiguredAct5Or6Town(curAreaId) || (LokiPoe.CurrentWorldArea?.Act ?? 0) >= 5) &&
                     Loaded1_0Hooks.Acts5And6VendorNames != null &&
                     Loaded1_0Hooks.Acts5And6VendorNames.Count > 0)
            {
                var v = FindByPreferredNames(Loaded1_0Hooks.Acts5And6VendorNames.ToArray());
                if (v != null) return v;
            }
            else if (curAreaId.Equals("G_Endgame_Town", StringComparison.OrdinalIgnoreCase))
            {
                // In The Ziggurat Refuge, Doryani is the primary vendor (sells Waystones & offers free Identify Items)
                var v = FindByPreferredNames("Doryani", "Alva", "Oswald", "Servi", "Renly", "Zarka", "Una", "Hilda");
                if (v != null) return v;
            }
            else if ((LokiPoe.CurrentWorldArea != null && LokiPoe.CurrentWorldArea.IsHideoutArea) ||
                     LokiPoe.InGameState.IsLeaveHideoutButtonShowing)
            {
                var v = FindByPreferredNames("Doryani", "Trader", "Alva", "Rog", "Tujen", "Dannig", "Renly", "Oswald", "Zarka", "Una", "Hilda", "Ange", "Faustus");
                if (v != null) return v;
            }

            // 2. Generic metadata / name vendor search across all acts and hideouts
            var genericVendor = targetableNpcs.FirstOrDefault(o =>
            {
                string name = o.Name ?? string.Empty;
                string meta = o.Metadata ?? string.Empty;
                return name.Contains("Vendor", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Blacksmith", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Jeweller", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Armourer", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Weaponsmith", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Shop", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Trader", StringComparison.OrdinalIgnoreCase) ||
                       meta.Contains("Vendor", StringComparison.OrdinalIgnoreCase) ||
                       meta.Contains("Blacksmith", StringComparison.OrdinalIgnoreCase) ||
                       meta.Contains("Shop", StringComparison.OrdinalIgnoreCase);
            });

            if (genericVendor != null)
                return genericVendor;

            // 3. Fallback: Any targetable vendor-safe NPC (never Makoru/Kanu/Hooded/story-only NPCs)
            return targetableNpcs.FirstOrDefault(o =>
                !o.Name.Contains("Makoru", StringComparison.OrdinalIgnoreCase) &&
                !o.Name.Contains("Kanu", StringComparison.OrdinalIgnoreCase) &&
                !o.Name.Contains("Hooded", StringComparison.OrdinalIgnoreCase) &&
                !o.Name.Contains("Sin", StringComparison.OrdinalIgnoreCase) &&
                !o.Name.Contains("Matiki", StringComparison.OrdinalIgnoreCase) &&
                !o.Name.Contains("Lorandis", StringComparison.OrdinalIgnoreCase) &&
                !o.Name.Contains("Rhodri", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Returns the default navigation coordinate for a town hub when no vendor is within perception range.
        /// Replaces broken/hardcoded coordinates with verified act-aware centroids and live hub anchors.
        /// </summary>
        public static Vector2i GetTownVendorDefaultPosition(string areaId = null)
        {
            string curAreaId = areaId ?? (LokiPoe.IsInGame ? (LokiPoe.CurrentWorldArea?.Id ?? string.Empty) : string.Empty);
            if (curAreaId.Equals("G1_town", StringComparison.OrdinalIgnoreCase))
                return new Vector2i(401, 369); // Renly in Clearfell Encampment
            if (curAreaId.Equals("G2_town", StringComparison.OrdinalIgnoreCase))
                return new Vector2i(375, 250); // Between Shambrin {355,265} and Zarka {389,237}
            if (curAreaId.Equals("G3_town", StringComparison.OrdinalIgnoreCase))
                return (!LokiPoe.IsInGame || LokiPoe.MyPosition.Y < 850) ? new Vector2i(452, 746) : new Vector2i(509, 949); // Ziggurat Encampment verified Hooded/Oswald coords

            if (!LokiPoe.IsInGame)
                return new Vector2i(250, 250);

            // G4_town, Interludes (P1_Town..P3_Town), Endgame Town, Hideout: anchor on live hub objects
            var stash = LokiPoe.ObjectManager.Stash;
            if (stash != null && stash.IsValid)
                return stash.Position;

            var hubObj = LokiPoe.ObjectManager.Objects
                ?.Where(o => o != null && o.IsValid && o.IsTargetable &&
                             !string.IsNullOrEmpty(o.Name) &&
                             (o.Name.Contains("Stash", StringComparison.OrdinalIgnoreCase) ||
                              o.Name.Contains("Well", StringComparison.OrdinalIgnoreCase) ||
                              o.Name.Contains("Salvage", StringComparison.OrdinalIgnoreCase) ||
                              Poe2CraftingAndTownLogistics.IsForgemasterOrReforgingBench(o.Name, o.Metadata) ||
                              o.Name.Contains("Waypoint", StringComparison.OrdinalIgnoreCase) ||
                              o.Name.Contains("Hooded", StringComparison.OrdinalIgnoreCase)))
                .OrderBy(o => o.Distance)
                .FirstOrDefault();
            if (hubObj != null)
                return hubObj.Position;

            return LokiPoe.MyPosition;
        }

        /// <summary>
        /// Safe campaign transition interaction:
        /// Filters transitions by IsTargetable == true, navigates into range, and interacts with holdCtrl: false
        /// so that InstanceManagerUi never opens.
        /// </summary>
        public static async Task<bool> InteractWithTransitionAsync(NetworkObject transition)
        {
            if (transition == null || !transition.IsValid || !transition.IsTargetable)
            {
                Log.Warn("[Poe2CampaignSpeedrunRouter] Transition object is null, invalid, or untargetable.");
                return false;
            }

            Vector2i myPos = LokiPoe.MyPosition;
            if (myPos.Distance(transition.Position) > 16)
            {
                PlayerMoverManager.Current?.MoveTowards(transition.Position);
                await Coroutine.Sleep(50);
                return false; // Still approaching
            }

            Log.InfoFormat("[Poe2CampaignSpeedrunRouter] In range of transition '{0}' at {1}. Interacting with holdCtrl: false...",
                transition.Name, transition.Position);

            // Mandatory Rule: holdCtrl = false prevents InstanceManagerUi from opening
            await Coroutines.InteractWith(transition, false);
            await Coroutine.Sleep(350);
            return true;
        }

        /// <summary>
        /// Reads all unlocked waypoint AreaIds directly from LokiPoe.InstanceInfo.AvailableWaypoints.
        /// </summary>
        public static HashSet<string> GetAvailableWaypointAreaIds()
        {
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var wps = LokiPoe.InstanceInfo.AvailableWaypoints;
                if (wps != null)
                {
                    foreach (var kvp in wps)
                    {
                        if (!string.IsNullOrEmpty(kvp.Key))
                            result.Add(kvp.Key);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn("[Poe2CampaignSpeedrunRouter] Exception reading AvailableWaypoints: " + ex.Message);
            }
            return result;
        }

        private static List<string> _cachedNonEmptyQuestTexts = new List<string>();

        /// <summary>
        /// Reads the active quest titles and descriptions from GuiQuestStateUi.
        /// Preserves the last non-empty quest list while overlay UIs (e.g. WorldUi) temporarily hide the HUD tracker.
        /// </summary>
        public static List<string> GetActiveQuestTrackerTexts()
        {
            var list = new List<string>();
            try
            {
                var states = LokiPoe.InGameState.GuiQuestStateUi.QuestStates;
                if (states != null)
                {
                    foreach (var q in states)
                    {
                        if (!string.IsNullOrEmpty(q.Title) || !string.IsNullOrEmpty(q.Content))
                        {
                            list.Add($"{q.Title}: {q.Content}");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn("[Poe2CampaignSpeedrunRouter] Exception reading GuiQuestStateUi: " + ex.Message);
            }
            if (list.Count > 0)
            {
                _cachedNonEmptyQuestTexts = new List<string>(list);
                return list;
            }
            if (LokiPoe.IsInGame && LokiPoe.InGameState.WorldUi.IsOpened && _cachedNonEmptyQuestTexts.Count > 0)
            {
                return new List<string>(_cachedNonEmptyQuestTexts);
            }
            return list;
        }

        private static readonly Dictionary<string, DateTime> _unreachedWaypoints = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

        public static bool IsWaypointUnreached(string areaId)
        {
            if (string.IsNullOrWhiteSpace(areaId)) return false;
            var cur = LokiPoe.CurrentWorldArea;
            if (cur != null && cur.Id.Equals(areaId, StringComparison.OrdinalIgnoreCase))
            {
                _unreachedWaypoints.Remove(areaId);
                return false;
            }
            if (_unreachedWaypoints.TryGetValue(areaId, out var until))
            {
                if (DateTime.UtcNow < until)
                    return true;
                _unreachedWaypoints.Remove(areaId);
            }
            return false;
        }

        private static async Task<WaypointTravelStatus> TryApproachTownWaypointWhenOutOfRangeAsync(string curAreaId, uint currentHash)
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return WaypointTravelStatus.UnavailableOrFailed;

            if (LokiPoe.StateManager.IsEscapeStateActive)
            {
                await UiEscapeGuard.DismissEscapeMenuAsync(250, "SpeedrunRouter.WpSearchEscape");
                return WaypointTravelStatus.ApproachingOrOpeningUi;
            }

            Vector2i myPos = LokiPoe.MyPosition;

            // 1. Check live MinimapIcons, then verified or session-discovered town waypoint coordinate
            Vector2i knownPos = Vector2i.Zero;
            if (curAreaId.Equals("G3_town", StringComparison.OrdinalIgnoreCase) && myPos.X > 1500)
                knownPos = new Vector2i(2357, 938);
            else if (_discoveredTownWaypoints.TryGetValue(curAreaId, out var discPos))
                knownPos = discPos;
            else
            {
                try
                {
                    var wpIcon = LokiPoe.InstanceInfo.MinimapIcons?
                        .FirstOrDefault(ic => ic?.MinimapIcon?.Name != null &&
                                              ic.MinimapIcon.Name.Contains("Waypoint", StringComparison.OrdinalIgnoreCase) &&
                                              ic.LastSeenPosition != Vector2i.Zero);
                    if (wpIcon != null)
                        knownPos = wpIcon.LastSeenPosition;
                }
                catch { }
                if (knownPos == Vector2i.Zero && VerifiedTownWaypointCentroids.TryGetValue(curAreaId, out var verPos))
                    knownPos = verPos;
            }

            if (curAreaId.Equals("G3_town", StringComparison.OrdinalIgnoreCase) &&
                myPos.X < 1500 &&
                LokiPoe.ObjectManager.Waypoint == null &&
                (LokiPoe.InstanceInfo.AvailableWaypoints?.ContainsKey("G3_14") == true) &&
                myPos.Distance(new Vector2i(469, 836)) <= 90f)
            {
                // Present G3_town after opening the Time Portal has no Waypoint at {469, 836};
                // fail fast so TownQuestTask crosses the Gateway into Past G3_town ({2357, 938}).
                _wpSearchExhaustedHash = currentHash;
                _wpSearchExhaustedSw.Restart();
                return WaypointTravelStatus.UnavailableOrFailed;
            }

            if (knownPos != Vector2i.Zero && myPos.Distance(knownPos) > 28f)
            {
                Vector2i walkDest = ExilePather.IsWalkable(knownPos)
                    ? knownPos
                    : ExilePather.FastWalkablePositionFor(knownPos, 30, true);
                if (walkDest != Vector2i.Zero && ExilePather.PathExistsBetween(myPos, walkDest))
                {
                    if (PlayerMoverManager.Current?.MoveTowards(walkDest) ?? false)
                    {
                        _wpMoveFailCount = 0;
                        await Coroutine.Sleep(50);
                        return WaypointTravelStatus.ApproachingOrOpeningUi;
                    }
                    if (LokiPoe.StateManager.IsEscapeStateActive)
                    {
                        await UiEscapeGuard.DismissEscapeMenuAsync(250, "SpeedrunRouter.WpKnownMoveEscape");
                        return WaypointTravelStatus.ApproachingOrOpeningUi;
                    }
                }
            }

            // 2. Bounded hub-anchor + 4-direction walkable probe sweep (20s cap per town visit)
            if (_wpSearchExhaustedHash == currentHash && _wpSearchExhaustedSw.IsRunning)
            {
                if (_wpSearchExhaustedSw.ElapsedMilliseconds < 30000)
                    return WaypointTravelStatus.UnavailableOrFailed;
                _wpSearchExhaustedHash = 0;
                _wpSearchAreaHash = 0;
            }

            if (_wpSearchAreaHash != currentHash)
            {
                _wpSearchAreaHash = currentHash;
                _wpSearchTotalSw.Restart();
                _wpSearchProbeIndex = 0;
                _wpSearchProbes = new List<Vector2i>();

                Vector2i anchor = Vector2i.Zero;
                if (curAreaId.Equals("G3_town", StringComparison.OrdinalIgnoreCase))
                {
                    anchor = new Vector2i(469, 836);
                }
                else
                {
                    var stash = LokiPoe.ObjectManager.Stash;
                if (stash != null && stash.IsValid)
                {
                    anchor = stash.Position;
                }
                else
                {
                    var hubObj = LokiPoe.ObjectManager.Objects
                        ?.Where(o => o != null && o.IsValid && o.IsTargetable && !string.IsNullOrEmpty(o.Name) &&
                                     (o.Name.Contains("Well", StringComparison.OrdinalIgnoreCase) ||
                                      o.Name.Contains("Salvage", StringComparison.OrdinalIgnoreCase) ||
                                      Poe2CraftingAndTownLogistics.IsForgemasterOrReforgingBench(o.Name, o.Metadata) ||
                                      o.Name.Contains("Hooded", StringComparison.OrdinalIgnoreCase)))
                        .OrderBy(o => o.Distance)
                        .FirstOrDefault();
                    if (hubObj != null)
                        anchor = hubObj.Position;
                    else
                        anchor = myPos;
                }
                }

                void TryAddProbe(Vector2i candidate)
                {
                    Vector2i walkable = ExilePather.IsWalkable(candidate)
                        ? candidate
                        : ExilePather.FastWalkablePositionFor(candidate, 35, true);
                    if (walkable != Vector2i.Zero && ExilePather.PathExistsBetween(myPos, walkable) &&
                        !_wpSearchProbes.Any(p => p.Distance(walkable) < 40f))
                    {
                        _wpSearchProbes.Add(walkable);
                    }
                }

                TryAddProbe(anchor);
                TryAddProbe(new Vector2i(anchor.X + 150, anchor.Y));
                TryAddProbe(new Vector2i(anchor.X - 150, anchor.Y));
                TryAddProbe(new Vector2i(anchor.X, anchor.Y + 150));
                TryAddProbe(new Vector2i(anchor.X, anchor.Y - 150));
            }

            long wpSearchLimitMs = curAreaId.Equals("G3_town", StringComparison.OrdinalIgnoreCase) ? 20000 : 12000;
            if (_wpSearchTotalSw.ElapsedMilliseconds >= wpSearchLimitMs || _wpSearchProbeIndex >= _wpSearchProbes.Count)
            {
                Log.WarnFormat("[Poe2CampaignSpeedrunRouter] Town Waypoint search exhausted in '{0}' ({1}ms, probes={2}/{3}); falling back to town exit.",
                    curAreaId, _wpSearchTotalSw.ElapsedMilliseconds, _wpSearchProbeIndex, _wpSearchProbes.Count);
                _wpSearchExhaustedHash = currentHash;
                _wpSearchExhaustedSw.Restart();
                return WaypointTravelStatus.UnavailableOrFailed;
            }

            Vector2i probe = _wpSearchProbes[_wpSearchProbeIndex];
            if (myPos.Distance(probe) <= 35f)
            {
                _wpSearchProbeIndex++;
                if (_wpSearchProbeIndex >= _wpSearchProbes.Count)
                {
                    _wpSearchExhaustedHash = currentHash;
                    _wpSearchExhaustedSw.Restart();
                    return WaypointTravelStatus.UnavailableOrFailed;
                }
                probe = _wpSearchProbes[_wpSearchProbeIndex];
            }

            if (PlayerMoverManager.Current?.MoveTowards(probe) ?? false)
            {
                _wpMoveFailCount = 0;
                await Coroutine.Sleep(50);
                return WaypointTravelStatus.ApproachingOrOpeningUi;
            }
            if (LokiPoe.StateManager.IsEscapeStateActive)
            {
                await UiEscapeGuard.DismissEscapeMenuAsync(250, "SpeedrunRouter.WpProbeEscape");
                return WaypointTravelStatus.ApproachingOrOpeningUi;
            }

            _wpMoveFailCount++;
            if (_wpMoveFailCount >= 2)
            {
                _wpMoveFailCount = 0;
                _wpSearchProbeIndex++;
            }
            return _wpSearchProbeIndex < _wpSearchProbes.Count
                ? WaypointTravelStatus.ApproachingOrOpeningUi
                : WaypointTravelStatus.UnavailableOrFailed;
        }

        /// <summary>
        /// Interacts with the local Waypoint and fast-travels to target destinationAreaId.
        /// Returns false both while walking/opening UI and on failure (use FastTravelViaTownWaypointWithStatusAsync for status distinction).
        /// </summary>
        public static async Task<bool> FastTravelViaTownWaypoint(string destinationAreaId, bool newInstance = false)
        {
            return await FastTravelViaTownWaypointWithStatusAsync(destinationAreaId, newInstance) == WaypointTravelStatus.Succeeded;
        }

        /// <summary>
        /// Interacts with the local Waypoint and fast-travels to target destinationAreaId while distinguishing
        /// active walking/UI opening (ApproachingOrOpeningUi) from true unavailability/failure (UnavailableOrFailed).
        /// </summary>
        private static readonly HashSet<string> _requestedFreshInstanceAreas = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public static volatile bool ForceTownOnNextCharSelect;
        private static uint _lastEndgameWpAttemptHash;
        private static DateTime _endgameTownWpCooldownUntilUtc = DateTime.MinValue;
        private static int _endgameTownWpConsecutiveFails;

        public static void RequestFreshInstance(string areaId)
        {
            if (!string.IsNullOrWhiteSpace(areaId))
                _requestedFreshInstanceAreas.Add(areaId.Trim());
        }

        private static Vector2i Clamp2DElementClick(Vector2i rawLoc)
        {
            try
            {
                var client = LokiPoe.ClientWindowInfo.Client;
                int cw = client.Right - client.Left;
                int ch = client.Bottom - client.Top;
                if (cw > 0 && ch > 0)
                {
                    return new Vector2i(
                        Math.Clamp(rawLoc.X, 0, cw - 1),
                        Math.Clamp(rawLoc.Y, 0, ch - 1));
                }
            }
            catch { }
            return rawLoc;
        }

        private static (DreamPoeBot.Loki.Element WorldPanel2, DreamPoeBot.Loki.Element IngameUi) ResolveWorldPanelElements()
        {
            try
            {
                var igUi = DreamPoeBot.Loki.Controllers.GameController.Instance?.Game?.IngameState?.IngameUi;
                return (igUi?.WorldPanel2, igUi);
            }
            catch
            {
                return (null, null);
            }
        }

        private static DreamPoeBot.Loki.Element FindVisibleDescendantContainingText(DreamPoeBot.Loki.Element root, string needle, int maxDepth = 6)
        {
            if (root == null || !root.IsValid || string.IsNullOrEmpty(needle))
                return null;

            var queue = new Queue<(DreamPoeBot.Loki.Element El, int Depth)>();
            queue.Enqueue((root, 0));
            int visited = 0;
            while (queue.Count > 0 && visited < 400)
            {
                var (el, depth) = queue.Dequeue();
                visited++;
                if (el == null || !el.IsValid || !el.IsVisible)
                    continue;

                try
                {
                    string txt = el.Text ?? string.Empty;
                    string tip = el.Tooltip?.Text ?? string.Empty;
                    if ((txt.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
                         tip.Contains(needle, StringComparison.OrdinalIgnoreCase)) &&
                        el.Width > 8 && el.Height > 8)
                    {
                        var clickLoc = el.CenterClickLocation();
                        if (clickLoc.X > 0 && clickLoc.Y > 0)
                            return el;
                    }

                    if (depth < maxDepth && el.ChildCount > 0)
                    {
                        int count = (int)Math.Min(48, el.ChildCount);
                        for (int i = 0; i < count; i++)
                        {
                            var child = el.Children[i];
                            if (child != null && child.IsValid && child.IsVisible)
                                queue.Enqueue((child, depth + 1));
                        }
                    }
                }
                catch { }
            }
            return null;
        }

        public static bool ShouldRetryWaypointOnControlNotVisible(
            string takeWaypointResult,
            bool worldUiOpen,
            uint preAreaHash,
            uint currentAreaHash)
        {
            if (!worldUiOpen || preAreaHash == 0 || preAreaHash != currentAreaHash)
                return false;
            return string.Equals(takeWaypointResult, "WaypointControlNotVisible", StringComparison.OrdinalIgnoreCase);
        }

        public static async Task<WaypointTravelStatus> FastTravelViaTownWaypointWithStatusAsync(string destinationAreaId, bool newInstance = false)
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return WaypointTravelStatus.UnavailableOrFailed;

            if (string.IsNullOrEmpty(destinationAreaId))
                return WaypointTravelStatus.UnavailableOrFailed;

            if (!newInstance && _requestedFreshInstanceAreas.Contains(destinationAreaId))
                newInstance = true;

            if (IsWaypointUnreached(destinationAreaId))
                return WaypointTravelStatus.UnavailableOrFailed;

            uint preHash = LokiPoe.LocalData.AreaHash;
            if (preHash != _lastEndgameWpAttemptHash)
            {
                _lastEndgameWpAttemptHash = preHash;
                _endgameTownWpCooldownUntilUtc = DateTime.MinValue;
                _endgameTownWpConsecutiveFails = 0;
            }

            if (string.Equals(destinationAreaId, "G_Endgame_Town", StringComparison.OrdinalIgnoreCase) &&
                DateTime.UtcNow < _endgameTownWpCooldownUntilUtc)
            {
                return WaypointTravelStatus.UnavailableOrFailed;
            }

            var currentArea = LokiPoe.CurrentWorldArea;
            if (currentArea != null && currentArea.Id.Equals(destinationAreaId, StringComparison.OrdinalIgnoreCase))
            {
                _requestedFreshInstanceAreas.Remove(destinationAreaId);
                Log.InfoFormat("[Poe2CampaignSpeedrunRouter] Already in destination zone: {0}", destinationAreaId);
                return WaypointTravelStatus.Succeeded;
            }

            string curAreaId = currentArea?.Id ?? string.Empty;
            uint currentHash = LokiPoe.LocalData.AreaHash;

            bool isInPastAct3 =
                (curAreaId.Equals("G3_town", StringComparison.OrdinalIgnoreCase) && LokiPoe.MyPosition.X >= 1500) ||
                curAreaId.Equals("G3_14", StringComparison.OrdinalIgnoreCase) ||
                curAreaId.Equals("G3_16", StringComparison.OrdinalIgnoreCase) ||
                curAreaId.Equals("G3_17", StringComparison.OrdinalIgnoreCase);
            if (!isInPastAct3 &&
                (destinationAreaId.Equals("G3_14", StringComparison.OrdinalIgnoreCase) ||
                 destinationAreaId.Equals("G3_16", StringComparison.OrdinalIgnoreCase) ||
                 destinationAreaId.Equals("G3_17", StringComparison.OrdinalIgnoreCase)))
            {
                return WaypointTravelStatus.UnavailableOrFailed;
            }

            var wp = LokiPoe.ObjectManager.Waypoint;
            if (wp == null || !wp.IsValid)
            {
                // Fallback: search by name or metadata
                wp = LokiPoe.ObjectManager.GetObjectsByType<NetworkObject>()
                    .FirstOrDefault(o => o != null && o.IsValid &&
                        ((o.Metadata != null && o.Metadata.Contains("Waypoint")) ||
                         (o.Name != null && o.Name.Contains("Waypoint", StringComparison.OrdinalIgnoreCase))));
            }

            if (wp == null)
            {
                if (currentArea != null && currentArea.IsTown)
                {
                    return await TryApproachTownWaypointWhenOutOfRangeAsync(curAreaId, currentHash);
                }
                Log.Warn("[Poe2CampaignSpeedrunRouter] Town Waypoint network object not found in range!");
                return WaypointTravelStatus.UnavailableOrFailed;
            }

            if (currentArea != null && currentArea.IsTown && !string.IsNullOrEmpty(curAreaId))
            {
                _discoveredTownWaypoints[curAreaId] = wp.Position;
            }

            Vector2i myPos = LokiPoe.MyPosition;
            if (myPos.Distance(wp.Position) > 16 &&
                (!LokiPoe.InGameState.WorldUi.IsOpened || myPos.Distance(wp.Position) > 45))
            {
                if (LokiPoe.InGameState.WorldUi.IsOpened)
                {
                    await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.WorldUi.IsOpened, 250, 1, "SpeedrunRouter.WpMoveWorldUi");
                    if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                        return WaypointTravelStatus.UnavailableOrFailed;
                }
                WpInteractSw.Reset();
                if (LokiPoe.StateManager.IsEscapeStateActive)
                {
                    await UiEscapeGuard.DismissEscapeMenuAsync(250, "SpeedrunRouter.WpMoveEscape");
                    return WaypointTravelStatus.ApproachingOrOpeningUi;
                }

                bool moved = PlayerMoverManager.Current?.MoveTowards(wp.Position) ?? false;
                if (!moved)
                {
                    if (LokiPoe.StateManager.IsEscapeStateActive)
                    {
                        await UiEscapeGuard.DismissEscapeMenuAsync(250, "SpeedrunRouter.WpMovePostEscape");
                        return WaypointTravelStatus.ApproachingOrOpeningUi;
                    }
                    _wpMoveFailCount++;
                    if (_wpMoveFailCount >= 3)
                    {
                        _wpMoveFailCount = 0;
                        Log.WarnFormat("[Poe2CampaignSpeedrunRouter] MoveTowards Waypoint at {0} failed 3 times; falling back.", wp.Position);
                        return WaypointTravelStatus.UnavailableOrFailed;
                    }
                }
                else
                {
                    _wpMoveFailCount = 0;
                }
                await Coroutine.Sleep(50);
                return WaypointTravelStatus.ApproachingOrOpeningUi;
            }

            _wpMoveFailCount = 0;

            // Close any obscuring side/modal panels (InventoryUi / SkillGemPanelUi cover the right-hand Endgame Waypoints!)
            if (LokiPoe.InGameState.InventoryUi.IsOpened ||
                LokiPoe.InGameState.SkillGemPanelUi.IsOpened ||
                LokiPoe.InGameState.StashUi.IsOpened ||
                LokiPoe.InGameState.NpcDialogUi.IsOpened)
            {
                await UiEscapeGuard.SafeCloseUiAsync(
                    () => LokiPoe.InGameState.InventoryUi.IsOpened ||
                          LokiPoe.InGameState.SkillGemPanelUi.IsOpened ||
                          LokiPoe.InGameState.StashUi.IsOpened ||
                          LokiPoe.InGameState.NpcDialogUi.IsOpened,
                    250, 2, "SpeedrunRouter.ClearObscuringUis");
                return WaypointTravelStatus.ApproachingOrOpeningUi;
            }

            // In range: open WorldUi if not opened (note: when Endgame tab is active, AtlasUi.IsOpened may also be true alongside WorldUi)
            bool isEndgameRefugeTarget = string.Equals(destinationAreaId, "G_Endgame_Town", StringComparison.OrdinalIgnoreCase);
            if (!LokiPoe.InGameState.WorldUi.IsOpened && !(isEndgameRefugeTarget && LokiPoe.InGameState.AtlasUi.IsOpened))
            {
                if (!WpInteractSw.IsRunning)
                    WpInteractSw.Start();

                Log.InfoFormat("[Poe2CampaignSpeedrunRouter] In range of Waypoint at {0}. Interacting...", wp.Position);
                await Coroutines.InteractWith(wp, false);
                await Coroutine.Sleep(350);

                if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                    return WaypointTravelStatus.UnavailableOrFailed;

                if (!LokiPoe.InGameState.WorldUi.IsOpened && !(isEndgameRefugeTarget && LokiPoe.InGameState.AtlasUi.IsOpened))
                {
                    if (LokiPoe.StateManager.IsEscapeStateActive)
                    {
                        await UiEscapeGuard.DismissEscapeMenuAsync(250, "SpeedrunRouter.WpOpenEscape");
                        return WaypointTravelStatus.ApproachingOrOpeningUi;
                    }
                    LokiPoe.Input.SimulateKeyEvent(System.Windows.Forms.Keys.U, true, false, false);
                    await Coroutine.Sleep(350);
                }

                if (WpInteractSw.ElapsedMilliseconds > 6000)
                {
                    Log.Warn("[Poe2CampaignSpeedrunRouter] Timed out waiting for WorldUi to open from Waypoint.");
                    WpInteractSw.Reset();
                    return WaypointTravelStatus.UnavailableOrFailed;
                }
                return WaypointTravelStatus.ApproachingOrOpeningUi;
            }

            // WorldUi is opened: take waypoint!
            WpInteractSw.Reset();
            if (ForbiddenRitesSuite.Bot.LoopWatchdog.RecordAction("TakeWaypoint:" + destinationAreaId, destinationAreaId, maxRepeats: 4, windowSeconds: 15.0))
            {
                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.WorldUi.IsOpened || LokiPoe.InGameState.AtlasUi.IsOpened, 250, 1, "SpeedrunRouter.WatchdogWorldUi");
                return WaypointTravelStatus.UnavailableOrFailed;
            }

            if (isEndgameRefugeTarget)
            {
                Log.InfoFormat("[Poe2CampaignSpeedrunRouter] WorldUi open in '{0}' — switching to Endgame tab (act=7) and teleporting to The Ziggurat Refuge (G_Endgame_Town)...",
                    curAreaId);

                // DPB2 0.4.6.19+: On the 7-tab World Map, SwitchToActMouse(6) selects Act 6 and SwitchToActMouse(7) selects Endgame.
                var swRes = LokiPoe.InGameState.WorldUi.SwitchToActMouse(7, 5000);
                Log.InfoFormat("[Poe2CampaignSpeedrunRouter] WorldUi.SwitchToActMouse(7) -> {0}", swRes);
                for (int w = 0; w < 6 && !LokiPoe.InGameState.AtlasUi.IsOpened; w++)
                    await Coroutine.Sleep(120);

                // Direct DPB2 0.4.6.15 WorldPanel2 ("Endgame" tab / "Ziggurat Refuge" button) lookup
                DreamPoeBot.Loki.Element wp2Element = null;
                DreamPoeBot.Loki.Element igUiElement = null;
                try
                {
                    var resolvedWp = ResolveWorldPanelElements();
                    wp2Element = resolvedWp.WorldPanel2;
                    igUiElement = resolvedWp.IngameUi;
                    if (wp2Element != null)
                    {
                        var zigguratBtnBefore = FindVisibleDescendantContainingText(wp2Element, "Ziggurat Refuge", 7);
                        if (zigguratBtnBefore == null)
                        {
                            var endgameTab = FindVisibleDescendantContainingText(wp2Element, "Endgame", 6);
                            if (endgameTab != null)
                            {
                                var clickLoc = Clamp2DElementClick(endgameTab.CenterClickLocation());
                                Log.InfoFormat("[Poe2CampaignSpeedrunRouter] Clicking WorldPanel2 'Endgame' tab directly at {0}...", clickLoc);
                                if (LokiPoe.IsInGame && LokiPoe.Me != null && !LokiPoe.Me.IsDead && LokiPoe.ProcessHookManager.IsEnabled)
                                {
                                    await global::ForbiddenRitesBot.Humanizer.HumanClickLmbAsync(clickLoc.X, clickLoc.Y, 2);
                                    await Coroutine.Sleep(350);
                                }
                            }
                        }
                    }
                }
                catch (Exception tabEx)
                {
                    Log.WarnFormat("[Poe2CampaignSpeedrunRouter] Direct Endgame tab click helper error: {0}", tabEx.Message);
                }

                if (LokiPoe.InGameState.AtlasUi.IsOpened)
                {
                    var atlasWpRes = LokiPoe.InGameState.AtlasUi.TakeWaypoint(
                        LokiPoe.InGameState.WorldUi.EndGameRightWaypointType.TheZigguratRefuge);
                    Log.InfoFormat("[Poe2CampaignSpeedrunRouter] AtlasUi.TakeWaypoint(TheZigguratRefuge) -> {0}", atlasWpRes);
                    for (int w = 0; w < 10; w++)
                    {
                        await Coroutine.Sleep(200);
                        if (!LokiPoe.IsInGame || LokiPoe.LocalData.AreaHash != currentHash ||
                            string.Equals(LokiPoe.CurrentWorldArea?.Id, "G_Endgame_Town", StringComparison.OrdinalIgnoreCase))
                        {
                            _endgameTownWpConsecutiveFails = 0;
                            _endgameTownWpCooldownUntilUtc = DateTime.MinValue;
                            return WaypointTravelStatus.Succeeded;
                        }
                    }
                }

                // Direct 2D UI click fallback on any visible "Ziggurat Refuge" / "The Ziggurat Refuge" element inside WorldPanel2 / IngameUi
                try
                {
                    var zigBtn = FindVisibleDescendantContainingText(wp2Element ?? igUiElement, "Ziggurat Refuge", 8);
                    if (zigBtn != null)
                    {
                        var zigLoc = Clamp2DElementClick(zigBtn.CenterClickLocation());
                        Log.InfoFormat("[Poe2CampaignSpeedrunRouter] Clicking 2D UI 'Ziggurat Refuge' element directly at {0}...", zigLoc);
                        if (LokiPoe.IsInGame && LokiPoe.Me != null && !LokiPoe.Me.IsDead && LokiPoe.ProcessHookManager.IsEnabled)
                        {
                            await global::ForbiddenRitesBot.Humanizer.HumanClickLmbAsync(zigLoc.X, zigLoc.Y, 2);
                        }
                        for (int w = 0; w < 10; w++)
                        {
                            await Coroutine.Sleep(200);
                            if (!LokiPoe.IsInGame || LokiPoe.LocalData.AreaHash != currentHash ||
                                string.Equals(LokiPoe.CurrentWorldArea?.Id, "G_Endgame_Town", StringComparison.OrdinalIgnoreCase))
                            {
                                _endgameTownWpConsecutiveFails = 0;
                                _endgameTownWpCooldownUntilUtc = DateTime.MinValue;
                                return WaypointTravelStatus.Succeeded;
                            }
                        }
                    }
                }
                catch { }

                var fallbackRes = LokiPoe.InGameState.WorldUi.TakeWaypoint("G_Endgame_Town", false, 5, true);
                Log.InfoFormat("[Poe2CampaignSpeedrunRouter] Fallback WorldUi.TakeWaypoint('G_Endgame_Town') -> {0}", fallbackRes);
                for (int w = 0; w < 8; w++)
                {
                    await Coroutine.Sleep(200);
                    if (!LokiPoe.IsInGame || LokiPoe.LocalData.AreaHash != currentHash ||
                        string.Equals(LokiPoe.CurrentWorldArea?.Id, "G_Endgame_Town", StringComparison.OrdinalIgnoreCase))
                    {
                        _endgameTownWpConsecutiveFails = 0;
                        _endgameTownWpCooldownUntilUtc = DateTime.MinValue;
                        return WaypointTravelStatus.Succeeded;
                    }
                }

                // Cleanly close WorldUi/AtlasUi and apply backoff cooldown so TownQuestTask never spams TakeWaypoint 4x in 15s (ACTION_SPAM)!
                _endgameTownWpConsecutiveFails++;
                int cooldownSec = _endgameTownWpConsecutiveFails >= 2 ? 45 : 6;
                _endgameTownWpCooldownUntilUtc = DateTime.UtcNow.AddSeconds(cooldownSec);
                Log.WarnFormat("[Poe2CampaignSpeedrunRouter] Failed to teleport from '{0}' to G_Endgame_Town (fail #{1}); closing WorldUi/AtlasUi and cooling down {2}s.",
                    curAreaId, _endgameTownWpConsecutiveFails, cooldownSec);
                await UiEscapeGuard.SafeCloseUiAsync(
                    () => LokiPoe.InGameState.WorldUi.IsOpened || LokiPoe.InGameState.AtlasUi.IsOpened || LokiPoe.InGameState.InstanceManagerUi.IsOpened,
                    250, 2, "SpeedrunRouter.EndgameWpFailClose");
                return WaypointTravelStatus.UnavailableOrFailed;
            }

            Log.InfoFormat("[Poe2CampaignSpeedrunRouter] WorldUi opened! Taking waypoint to {0} (newInstance={1})...", destinationAreaId, newInstance);
            bool isAct5Or6Dest = IsAct5Or6AreaId(destinationAreaId);
            if (isAct5Or6Dest)
            {
                try
                {
                    var act56Node = FindNodeByAreaNameOrId(destinationAreaId);
                    string act56Norm = NormalizeRouterAreaAlias(destinationAreaId);
                    var act56Pin = LokiPoe.InGameState.WorldUi.Waypoints
                        ?.FirstOrDefault(w => w != null && w.IsValid && w.IsVisible &&
                                              w.ClickLocation != Vector2i.Zero &&
                                              w.ClickLocation.X > 0 && w.ClickLocation.Y > 0 &&
                                              (string.Equals(w.AreaId, destinationAreaId, StringComparison.OrdinalIgnoreCase) ||
                                               string.Equals(NormalizeRouterAreaAlias(w.AreaId ?? string.Empty), act56Norm, StringComparison.OrdinalIgnoreCase) ||
                                               (act56Node != null && !string.IsNullOrEmpty(act56Node.AreaName) &&
                                                (w.WorldArea?.Name ?? string.Empty).Contains(act56Node.AreaName, StringComparison.OrdinalIgnoreCase))));
                    if (act56Pin != null)
                    {
                        var pinLoc = Clamp2DElementClick(act56Pin.ClickLocation);
                        Log.InfoFormat("[Poe2CampaignSpeedrunRouter] Act 5/6 direct WorldUi pin click for '{0}' at ({1}, {2})...", destinationAreaId, pinLoc.X, pinLoc.Y);
                        if (LokiPoe.IsInGame && LokiPoe.Me != null && !LokiPoe.Me.IsDead && LokiPoe.ProcessHookManager.IsEnabled)
                            await global::ForbiddenRitesBot.Humanizer.HumanClickLmbAsync(pinLoc.X, pinLoc.Y, 2);

                        for (int w = 0; w < 10; w++)
                        {
                            await Coroutine.Sleep(200);
                            if (!LokiPoe.IsInGame || LokiPoe.LocalData.AreaHash != currentHash ||
                                (LokiPoe.CurrentWorldArea != null && LokiPoe.CurrentWorldArea.Id.Equals(destinationAreaId, StringComparison.OrdinalIgnoreCase)))
                            {
                                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.InstanceManagerUi.IsOpened, 200, 1, "SpeedrunRouter.Act56PinInstUi");
                                return WaypointTravelStatus.Succeeded;
                            }
                        }
                    }
                    else if (!string.IsNullOrWhiteSpace(act56Node?.AreaName))
                    {
                        var (wp2Act56, igUiAct56) = ResolveWorldPanelElements();
                        var destEl = FindVisibleDescendantContainingText(wp2Act56 ?? igUiAct56, act56Node.AreaName, 8);
                        if (destEl != null)
                        {
                            var elLoc = Clamp2DElementClick(destEl.CenterClickLocation());
                            Log.InfoFormat("[Poe2CampaignSpeedrunRouter] Act 5/6 direct 2D WorldPanel2 click for '{0}' at {1}...", act56Node.AreaName, elLoc);
                            if (LokiPoe.IsInGame && LokiPoe.Me != null && !LokiPoe.Me.IsDead && LokiPoe.ProcessHookManager.IsEnabled)
                                await global::ForbiddenRitesBot.Humanizer.HumanClickLmbAsync(elLoc.X, elLoc.Y, 2);

                            for (int w = 0; w < 10; w++)
                            {
                                await Coroutine.Sleep(200);
                                if (!LokiPoe.IsInGame || LokiPoe.LocalData.AreaHash != currentHash ||
                                    (LokiPoe.CurrentWorldArea != null && LokiPoe.CurrentWorldArea.Id.Equals(destinationAreaId, StringComparison.OrdinalIgnoreCase)))
                                {
                                    await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.InstanceManagerUi.IsOpened, 200, 1, "SpeedrunRouter.Act56ElInstUi");
                                    return WaypointTravelStatus.Succeeded;
                                }
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log.WarnFormat("[Poe2CampaignSpeedrunRouter] Act 5/6 direct 2D waypoint click error for '{0}': {1}", destinationAreaId, ex.Message);
                }
            }

            var result = LokiPoe.InGameState.WorldUi.TakeWaypoint(destinationAreaId, newInstance, 5, true);
            Log.InfoFormat("[Poe2CampaignSpeedrunRouter] TakeWaypoint({0}) result: {1}", destinationAreaId, result);

            if (ShouldRetryWaypointOnControlNotVisible(
                    result.ToString(),
                    LokiPoe.InGameState.WorldUi.IsOpened,
                    currentHash,
                    LokiPoe.LocalData.AreaHash))
            {
                await Coroutine.Sleep(350);
                if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                    return WaypointTravelStatus.UnavailableOrFailed;
                if (ShouldRetryWaypointOnControlNotVisible(
                        result.ToString(),
                        LokiPoe.InGameState.WorldUi.IsOpened,
                        currentHash,
                        LokiPoe.LocalData.AreaHash))
                {
                    Log.InfoFormat("[Poe2CampaignSpeedrunRouter] TakeWaypoint({0}) returned WaypointControlNotVisible; retrying once after UI settle...", destinationAreaId);
                    result = LokiPoe.InGameState.WorldUi.TakeWaypoint(destinationAreaId, newInstance, 5, true);
                    Log.InfoFormat("[Poe2CampaignSpeedrunRouter] Retry TakeWaypoint({0}) result: {1}", destinationAreaId, result);
                }
            }

            if (result.ToString().Equals("AreaNotFound", StringComparison.OrdinalIgnoreCase) ||
                (isAct5Or6Dest && !result.ToString().Equals("None", StringComparison.OrdinalIgnoreCase)))
            {
                int wpCooldownSec = ComputeWaypointAreaNotFoundCooldownSeconds(destinationAreaId);
                _unreachedWaypoints[destinationAreaId] = DateTime.UtcNow.AddSeconds(wpCooldownSec);
                Log.WarnFormat("[Poe2CampaignSpeedrunRouter] Waypoint '{0}' unavailable ({1}); suppressing waypoint attempts for {2}s so bot explores/walks from parent zone.",
                    destinationAreaId, result, wpCooldownSec);
                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.WorldUi.IsOpened, 250, 1, "SpeedrunRouter.AreaNotFoundWorldUi");
                return WaypointTravelStatus.UnavailableOrFailed;
            }

            if (!newInstance && result.ToString().Equals("None", StringComparison.OrdinalIgnoreCase))
            {
                await Coroutine.Sleep(1100);
                if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                    return WaypointTravelStatus.UnavailableOrFailed;

                var afterArea = LokiPoe.CurrentWorldArea;
                if (afterArea != null && currentArea != null &&
                    afterArea.Id.Equals(currentArea.Id, StringComparison.OrdinalIgnoreCase) &&
                    LokiPoe.InGameState.WorldUi.IsOpened)
                {
                    Log.WarnFormat("[Poe2CampaignSpeedrunRouter] TakeWaypoint({0}, newInstance=False) returned None but stayed in '{1}'; retrying with newInstance=True...",
                        destinationAreaId, afterArea.Id);
                    result = LokiPoe.InGameState.WorldUi.TakeWaypoint(destinationAreaId, true, 5, true);
                    Log.InfoFormat("[Poe2CampaignSpeedrunRouter] Retry TakeWaypoint({0}, true) result: {1}", destinationAreaId, result);
                    newInstance = true;
                }
            }

            if (newInstance && (result.ToString().Equals("TooManyInstances", StringComparison.OrdinalIgnoreCase) ||
                                result.ToString().Equals("InstanceManagerDidNotOpen", StringComparison.OrdinalIgnoreCase)))
            {
                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.InstanceManagerUi.IsOpened, 250, 1, "SpeedrunRouter.TooManyInstancesPre");
                if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                    return WaypointTravelStatus.UnavailableOrFailed;

                Log.WarnFormat("[Poe2CampaignSpeedrunRouter] {0} on newInstance=True for '{1}'; waiting 3s and retrying newInstance=True once...",
                    result, destinationAreaId);
                await Coroutine.Sleep(3000);
                if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                    return WaypointTravelStatus.UnavailableOrFailed;

                result = LokiPoe.InGameState.WorldUi.TakeWaypoint(destinationAreaId, true, 5, true);
                Log.InfoFormat("[Poe2CampaignSpeedrunRouter] Retry TakeWaypoint({0}, true) result: {1}", destinationAreaId, result);

                if (!result.ToString().Equals("None", StringComparison.OrdinalIgnoreCase))
                {
                    await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.InstanceManagerUi.IsOpened, 250, 1, "SpeedrunRouter.RetryFailInstUi");
                    if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                        return WaypointTravelStatus.UnavailableOrFailed;

                    if (FarmFallbackCoordinator.IsFarmModeActive &&
                        string.Equals(destinationAreaId, FarmFallbackCoordinator.FarmTargetAreaId, StringComparison.OrdinalIgnoreCase))
                    {
                        string[] altCandidates =
                            string.Equals(destinationAreaId, "G2_9_2", StringComparison.OrdinalIgnoreCase)
                                ? new[] { "G2_9_1", "G2_10_1", "G2_8" }
                                : string.Equals(destinationAreaId, "G2_9_1", StringComparison.OrdinalIgnoreCase)
                                    ? new[] { "G2_9_2", "G2_10_1", "G2_8" }
                                    : destinationAreaId.StartsWith("G2_", StringComparison.OrdinalIgnoreCase)
                                        ? new[] { "G2_9_2", "G2_9_1", "G2_10_1" }
                                        : string.Equals(destinationAreaId, "G1_14", StringComparison.OrdinalIgnoreCase)
                                            ? new[] { "G1_13_1", "G1_11", "G1_12" }
                                            : new[] { "G1_14", "G1_11" };
                        foreach (string altFarmId in altCandidates)
                        {
                            if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                                return WaypointTravelStatus.UnavailableOrFailed;

                            Log.WarnFormat("[Poe2CampaignSpeedrunRouter] {0} persisted on newInstance=True for '{1}'; trying alternate farm zone '{2}' with fresh instance!",
                                result, destinationAreaId, altFarmId);
                            result = LokiPoe.InGameState.WorldUi.TakeWaypoint(altFarmId, true, 5, true);
                            Log.InfoFormat("[Poe2CampaignSpeedrunRouter] Alternate TakeWaypoint({0}, true) result: {1}", altFarmId, result);
                            if (result.ToString().Equals("None", StringComparison.OrdinalIgnoreCase))
                            {
                                FarmFallbackCoordinator.FarmTargetAreaId = altFarmId;
                                break;
                            }
                            await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.InstanceManagerUi.IsOpened, 250, 1, "SpeedrunRouter.AltFarmInstUi");
                        }
                    }

                    if (!result.ToString().Equals("None", StringComparison.OrdinalIgnoreCase))
                    {
                        await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.InstanceManagerUi.IsOpened, 250, 1, "SpeedrunRouter.FallbackExistingInstUi");
                        if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                            return WaypointTravelStatus.UnavailableOrFailed;

                        Log.WarnFormat("[Poe2CampaignSpeedrunRouter] {0} persisted on newInstance=True for '{1}'; falling back to existing instance (newInstance=False)...",
                            result, destinationAreaId);
                        result = LokiPoe.InGameState.WorldUi.TakeWaypoint(destinationAreaId, false, 5, true);
                        Log.InfoFormat("[Poe2CampaignSpeedrunRouter] Fallback TakeWaypoint({0}, false) result: {1}", destinationAreaId, result);
                    }
                }
            }

            await Coroutine.Sleep(result.ToString().Equals("None", StringComparison.OrdinalIgnoreCase) ? 1000 : 250);
            if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return result.ToString().Equals("None", StringComparison.OrdinalIgnoreCase)
                    ? WaypointTravelStatus.Succeeded
                    : WaypointTravelStatus.UnavailableOrFailed;

            // P0.1: If WorldUi is still open in the same zone (or TakeWaypoint failed), click the matching pin's explicit (X, Y) screen coordinates
            var postArea = LokiPoe.CurrentWorldArea;
            if (LokiPoe.InGameState.WorldUi.IsOpened &&
                LokiPoe.LocalData.AreaHash == currentHash &&
                (postArea == null || !postArea.Id.Equals(destinationAreaId, StringComparison.OrdinalIgnoreCase)))
            {
                var targetRouteNode = FindNodeByAreaNameOrId(destinationAreaId);
                string normDest = NormalizeRouterAreaAlias(destinationAreaId);
                var fallbackPin = LokiPoe.InGameState.WorldUi.Waypoints
                    ?.FirstOrDefault(w => w != null && w.IsValid && w.IsVisible &&
                                          w.ClickLocation != Vector2i.Zero &&
                                          w.ClickLocation.X > 0 && w.ClickLocation.Y > 0 &&
                                          (string.Equals(w.AreaId, destinationAreaId, StringComparison.OrdinalIgnoreCase) ||
                                           string.Equals(NormalizeRouterAreaAlias(w.AreaId ?? string.Empty), normDest, StringComparison.OrdinalIgnoreCase) ||
                                           (targetRouteNode != null && !string.IsNullOrEmpty(targetRouteNode.AreaName) &&
                                            (w.WorldArea?.Name ?? string.Empty).Contains(targetRouteNode.AreaName, StringComparison.OrdinalIgnoreCase))));
                if (fallbackPin != null)
                {
                    var pinLoc = Clamp2DElementClick(fallbackPin.ClickLocation);
                    Log.InfoFormat("[Poe2CampaignSpeedrunRouter] Clicking fallback WorldUi pin '{0}' at ({1}, {2})...",
                        fallbackPin.AreaId, pinLoc.X, pinLoc.Y);
                    if (LokiPoe.IsInGame && LokiPoe.Me != null && !LokiPoe.Me.IsDead && LokiPoe.ProcessHookManager.IsEnabled)
                    {
                        await global::ForbiddenRitesBot.Humanizer.HumanClickLmbAsync(pinLoc.X, pinLoc.Y, 2);
                        await Coroutine.Sleep(1000);
                    }
                    if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                        return WaypointTravelStatus.Succeeded;
                    if (LokiPoe.LocalData.AreaHash != currentHash ||
                        (LokiPoe.CurrentWorldArea != null && LokiPoe.CurrentWorldArea.Id.Equals(destinationAreaId, StringComparison.OrdinalIgnoreCase)))
                    {
                        await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.InstanceManagerUi.IsOpened, 200, 1, "SpeedrunRouter.PostPinClickInstUi");
                        return WaypointTravelStatus.Succeeded;
                    }
                }
            }

            await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.InstanceManagerUi.IsOpened, 200, 1, "SpeedrunRouter.PostTakeWpInstUi");
            bool areaAdvanced = LokiPoe.LocalData.AreaHash != currentHash ||
                                (LokiPoe.CurrentWorldArea != null && LokiPoe.CurrentWorldArea.Id.Equals(destinationAreaId, StringComparison.OrdinalIgnoreCase));
            return (areaAdvanced || (result.ToString().Equals("None", StringComparison.OrdinalIgnoreCase) && !LokiPoe.InGameState.WorldUi.IsOpened))
                ? WaypointTravelStatus.Succeeded
                : WaypointTravelStatus.UnavailableOrFailed;
        }
    }
}
