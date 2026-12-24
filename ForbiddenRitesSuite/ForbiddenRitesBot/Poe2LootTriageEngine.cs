using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using DreamPoeBot.Common;
using DreamPoeBot.Loki.Common;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.GameData;
using DreamPoeBot.Loki.Game.Objects;
using log4net;
using Newtonsoft.Json;

namespace ForbiddenRitesSuite.Bot
{
    public enum ItemTriageDisposition
    {
        KeepCurrencyOrQuest,
        UnidentifiedCandidate,
        EquipUpgrade,
        CraftableCandidate,
        KeepValuableGearOrUnique,
        SalvageForSocketsOrQuality,
        DisenchantOrVendorTrash
    }

    public sealed class UniqueCatalogEntry
    {
        public int UniqueItemId { get; set; }
        public int ItemId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string BaseType { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public string RenderArtKey { get; set; } = string.Empty;
        public double CurrentPriceEx { get; set; }
        public bool IsChanceable { get; set; }
    }

    public sealed class UpgradeCheckResult
    {
        public bool IsValidUpgrade { get; set; }
        public double CandidateScore { get; set; }
        public double EquippedScore { get; set; }
        public double ScoreDelta => CandidateScore - EquippedScore;
        public bool PassedAttributeFloor { get; set; }
        public bool PassedSpiritConstraint { get; set; }
        public bool PassedResistanceCapFloor { get; set; }
        public string Summary { get; set; } = string.Empty;
    }

    /// <summary>
    /// Central PoE2 Loot Triage, PHILter2-style Unidentified Unique RenderArt Filter,
    /// and Constrained Character Upgrade Solver (Attribute, Spirit, and 75% Resistance Cap guards).
    /// </summary>
    public static class Poe2LootTriageEngine
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();
        private static readonly Stopwatch ScanThrottleSw = Stopwatch.StartNew();
        private static readonly HashSet<int> SeenWorldUniqueIds = new HashSet<int>();
        private static readonly HashSet<int> DroppedTrashLocalIds = new HashSet<int>();
        private static uint _lastScanAreaHash;

        private static bool _catalogLoaded;
        private static readonly Dictionary<string, UniqueCatalogEntry> RenderArtLookup =
            new Dictionary<string, UniqueCatalogEntry>(StringComparer.OrdinalIgnoreCase);

        private static bool _statScalesLoaded;
        private static readonly Dictionary<string, double> StatScaleLookup =
            new Dictionary<string, double>(StringComparer.Ordinal);

        public static void RegisterDroppedTrashId(int localId)
        {
            DroppedTrashLocalIds.Add(localId);
        }

        public static bool IsDroppedTrashId(int localId) => DroppedTrashLocalIds.Contains(localId);

        /// <summary>
        /// Campaign characters (Level &lt; 60) use a lightweight Gold reserve (capped at 2,000g) so they
        /// aggressively collect 6x unID Gold, while Maps/Endgame characters use MinGoldReserveFloor (default 30,000g).
        /// </summary>
        public static int GetEffectiveGoldReserve(int playerLevel, ForbiddenRitesSettings settings)
        {
            int configuredFloor = settings?.MinGoldReserveFloor ?? 30_000;
            return playerLevel < 60 ? Math.Min(configuredFloor, 2_000) : configuredFloor;
        }

        /// <summary>
        /// Computes dynamic market-relative keep thresholds:
        /// - Campaign (Level &lt; 65 &amp; not in Maps): keep self-upgrades + 6x unID Gold fodder at baseline floors.
        /// - Maps / Endgame: scale Exalt floor and Rare weighted-sum floor with LiveCurrencyRates (Divine/Exalt)
        ///   so low-value junk never slows down maps/hr.
        /// </summary>
        public static void GetDynamicMinKeepThreshold(
            int playerLevel,
            bool isEndgameOrMap,
            double divineExaltRate,
            ForbiddenRitesSettings settings,
            out double minExaltFloor,
            out double minWeightedScore)
        {
            int baseMinEx = Math.Max(1, settings?.MinUniqueExaltValue ?? 5);
            int baseMinScore = Math.Max(20, settings?.MinKeepRareScore ?? 135);

            if (!isEndgameOrMap && playerLevel < 65)
            {
                minExaltFloor = baseMinEx;
                minWeightedScore = baseMinScore;
                return;
            }

            double safeDivRate = divineExaltRate > 1.0 ? divineExaltRate : 380.0;
            bool highEndMaps = playerLevel >= 80;
            minExaltFloor = highEndMaps
                ? Math.Clamp(Math.Round(safeDivRate * 0.05, 1), Math.Max(baseMinEx, 10.0), 30.0)
                : Math.Clamp(Math.Round(safeDivRate * 0.015, 1), Math.Max(baseMinEx, 3.0), 15.0);
            double inflationBonus = Math.Clamp((safeDivRate - 200.0) * 0.25, 0.0, 120.0);
            minWeightedScore = Math.Max(baseMinScore, (highEndMaps ? 380.0 : 340.0) + Math.Round(inflationBonus));
        }

        public static void GetLiveDynamicMinKeepThreshold(
            ForbiddenRitesSettings settings,
            out double minExaltFloor,
            out double minWeightedScore,
            out int effectiveGoldReserve)
        {
            int playerLevel = 1;
            bool isEndgameOrMap = false;
            try { if (LokiPoe.Me != null) playerLevel = LokiPoe.Me.Level; } catch { }
            try
            {
                isEndgameOrMap = (LokiPoe.CurrentWorldArea?.IsMap ?? false) ||
                                 AtlasProgressionService.IsEndgameLeagueSubArea(LokiPoe.CurrentWorldArea) ||
                                 AtlasProgressionService.IsEndgameUnlocked();
            }
            catch { }

            double divRate = 380.0;
            try { divRate = Poe2AutoCraftingEngine.GetCurrencyExaltRate("Divine Orb", 380.0); } catch { }

            effectiveGoldReserve = GetEffectiveGoldReserve(playerLevel, settings);
            GetDynamicMinKeepThreshold(playerLevel, isEndgameOrMap, divRate, settings, out minExaltFloor, out minWeightedScore);
        }

        public static int ComputeBackpackUsedCells(IEnumerable<Item> items)
        {
            if (items == null) return 0;
            int used = 0;
            foreach (var i in items)
            {
                if (i == null || !i.IsValid) continue;
                int sx = Math.Max(1, i.Size.X);
                int sy = Math.Max(1, i.Size.Y);
                used += sx * sy;
            }
            return used;
        }

        public static double ComputeBackpackFillRatio(IEnumerable<Item> items, int totalCells = 60)
        {
            if (totalCells <= 0) return 0.0;
            return (double)ComputeBackpackUsedCells(items) / totalCells;
        }

        public static bool IsBackpackNearlyFull(IEnumerable<Item> items, double thresholdRatio = 0.80, int totalCells = 60)
        {
            return ComputeBackpackFillRatio(items, totalCells) >= thresholdRatio;
        }

        /// <summary>
        /// True when an unidentified Magic/Rare item is off-attribute/unusable trash and Gold is below reserve,
        /// meaning we must preserve it unidentified to capture PoE2's 6x unID Gold multiplier at the vendor.
        /// </summary>
        public static bool ShouldPreserveUnidForSixXGold(Item item, int playerLevel, long playerGold, ForbiddenRitesSettings settings)
        {
            if (item == null || !item.IsValid || item.IsIdentified)
                return false;
            if (item.Rarity < Rarity.Magic || item.Rarity >= Rarity.Unique)
                return false;
            if (playerGold >= GetEffectiveGoldReserve(playerLevel, settings))
                return false;

            return ClassifyBackpackItem(item, settings) == ItemTriageDisposition.DisenchantOrVendorTrash;
        }

        /// <summary>
        /// Fast (&lt;1ms) deterministic check for whether a backpack item can be safely dropped in the field
        /// to free space when the backpack is &gt;=80% full, without losing upgrades, valuables, or 6x unID Gold when Gold &lt; reserve.
        /// </summary>
        public static bool IsFieldDropTrashCandidate(
            Item item,
            int playerLevel,
            long playerGold,
            ForbiddenRitesSettings settings,
            bool allowUnidDropWhenGoldAboveReserve = true)
        {
            if (item == null || !item.IsValid)
                return false;
            if (item.Rarity == Rarity.Unique)
                return false;

            string cls = string.Empty;
            string baseType = string.Empty;
            try { cls = item.Class ?? string.Empty; } catch { }
            try { baseType = item.BaseItemType?.Name ?? item.FullName ?? item.Name ?? string.Empty; } catch { }

            if (string.IsNullOrEmpty(cls) && string.IsNullOrEmpty(baseType))
                return false;

            // Never drop non-gear currencies, quest items, gems, jewels, flasks/charms (handled separately), waystones, tablets, or relics
            if (AutoIdentifyAndEquipTask.IsIgnoredNonGear(item))
                return false;

            var disp = ClassifyBackpackItem(item, settings);
            if (disp == ItemTriageDisposition.KeepCurrencyOrQuest ||
                disp == ItemTriageDisposition.KeepValuableGearOrUnique ||
                disp == ItemTriageDisposition.CraftableCandidate ||
                disp == ItemTriageDisposition.EquipUpgrade)
            {
                return false;
            }

            if (!item.IsIdentified)
            {
                if (ShouldPreserveUnidForSixXGold(item, playerLevel, playerGold, settings))
                    return false;
                if (!allowUnidDropWhenGoldAboveReserve)
                    return false;
                return disp == ItemTriageDisposition.DisenchantOrVendorTrash;
            }

            // Never drop a pending self-upgrade
            try
            {
                if (!AutoIdentifyAndEquipTask.HasFailedEquipAttempt(item.LocalId) &&
                    AutoIdentifyAndEquipTask.IsWitchEquipItem(item) &&
                    item.FitsEquipRequirements)
                {
                    var targetCtrl = AutoIdentifyAndEquipTask.GetTargetEquipmentControl(item, out string slotName);
                    var equipped = targetCtrl?.Inventory?.Items?.FirstOrDefault();
                    var check = EvaluateUpgradeWithConstraints(item, equipped, slotName);
                    if (check.IsValidUpgrade &&
                        check.PassedAttributeFloor &&
                        check.PassedSpiritConstraint &&
                        check.PassedResistanceCapFloor)
                    {
                        return false;
                    }
                }
            }
            catch { }

            if (disp == ItemTriageDisposition.DisenchantOrVendorTrash)
                return true;

            if (disp == ItemTriageDisposition.SalvageForSocketsOrQuality &&
                playerLevel >= 65 &&
                playerGold >= GetEffectiveGoldReserve(playerLevel, settings))
            {
                return true;
            }

            return false;
        }

        private static void EnsureCatalogLoaded()
        {
            if (_catalogLoaded)
                return;

            _catalogLoaded = true;

            // 1. Seed built-in high-priority shared-base Uniques so PHILter2 filtering always works
            SeedBuiltInUniques();

            // 2. Load full 454-Unique catalog from the richest/newest available poe2-unique-renderart-catalog.json
            try
            {
                string[] candidatePaths =
                {
                    Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Plugins", "ForbiddenRitesBot", "poe2-unique-renderart-catalog.json"),
                    Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "evidence", "poe2-unique-renderart-catalog.json"),
                    WorkspacePathResolver.CombineWorkspace("evidence", "poe2-unique-renderart-catalog.json")
                };

                string bestPath = null;
                List<UniqueCatalogEntry> bestEntries = null;
                DateTime bestWriteUtc = DateTime.MinValue;

                foreach (string path in candidatePaths)
                {
                    if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                        continue;

                    try
                    {
                        string json = File.ReadAllText(path);
                        var entries = JsonConvert.DeserializeObject<List<UniqueCatalogEntry>>(json);
                        if (entries == null || entries.Count == 0)
                            continue;

                        DateTime writeUtc = File.GetLastWriteTimeUtc(path);
                        if (bestEntries == null ||
                            entries.Count > bestEntries.Count ||
                            (entries.Count == bestEntries.Count && writeUtc > bestWriteUtc))
                        {
                            bestPath = path;
                            bestEntries = entries;
                            bestWriteUtc = writeUtc;
                        }
                    }
                    catch { }
                }

                if (bestEntries != null && bestEntries.Count > 0)
                {
                    foreach (var entry in bestEntries)
                    {
                        if (entry != null && !string.IsNullOrWhiteSpace(entry.RenderArtKey))
                        {
                            RenderArtLookup[NormalizeArtKey(entry.RenderArtKey)] = entry;
                        }
                    }
                    Log.InfoFormat("[Poe2LootTriageEngine] Loaded {0} Unique RenderArt entries from '{1}'.",
                        RenderArtLookup.Count, bestPath);
                }
            }
            catch (Exception ex)
            {
                Log.WarnFormat("[Poe2LootTriageEngine] Could not load external unique catalog (using built-in entries): {0}", ex.Message);
            }
        }

        private static void SeedBuiltInUniques()
        {
            void Add(string name, string baseType, string artKey, double priceEx)
            {
                RenderArtLookup[NormalizeArtKey(artKey)] = new UniqueCatalogEntry
                {
                    Name = name,
                    BaseType = baseType,
                    RenderArtKey = artKey,
                    CurrentPriceEx = priceEx
                };
            }

            // Shared-Base Belts
            Add("Headhunter", "Heavy Belt", "2DItems/Belts/Uniques/Headhunter", 774.0);
            Add("Waistgate", "Heavy Belt", "2DItems/Belts/Uniques/Waistgate", 2.0);
            Add("Zerphi's Genesis", "Heavy Belt", "2DItems/Belts/Uniques/ZerphisGenesis", 2.0);
            Add("The Gnashing Sash", "Wide Belt", "2DItems/Belts/Uniques/GnashingSash", 846343.9);
            Add("Birthright Buckle", "Wide Belt", "2DItems/Belts/Uniques/BirthrightBuckle", 1.0);
            Add("Byrnabas", "Wide Belt", "2DItems/Belts/Uniques/Byrnabas", 1.0);
            Add("Shavronne's Satchel", "Fine Belt", "2DItems/Belts/Uniques/ShavronnesSatchel", 23.1);
            Add("Darkness Enthroned", "Fine Belt", "2DItems/Belts/Uniques/DarknessEnthroned", 1.0);
            Add("Ingenuity", "Utility Belt", "2DItems/Belts/Uniques/Widowmaker", 20.0);
            Add("Ryslatha's Coil", "Ornate Belt", "2DItems/Belts/Uniques/RyslathasCoil", 18.5);

            // Shared-Base Amulets
            Add("Strugglescream", "Stellar Amulet", "2DItems/Amulets/Uniques/DeliriumAmulet", 10526.0);
            Add("Astramentis", "Stellar Amulet", "2DItems/Amulets/Uniques/Astramentis", 2167.1);
            Add("Fixation of Yix", "Stellar Amulet", "2DItems/Amulets/Uniques/FixationOfYix", 3.0);
            Add("Hinekora's Sight", "Stellar Amulet", "2DItems/Amulets/Uniques/HinekorasSight", 1.0);
            Add("Choir of the Storm", "Jade Amulet", "2DItems/Amulets/Uniques/ChoirOfTheStorm", 309.6);
            Add("Defiance of Destiny", "Jade Amulet", "2DItems/Amulets/Uniques/DefianceOfDestiny", 154.8);
            Add("Surefooted Sigil", "Jade Amulet", "2DItems/Amulets/Uniques/SurefootedSigil", 2.0);
            Add("Yoke of Suffering", "Bloodstone Amulet", "2DItems/Amulets/Uniques/YokeOfSuffering", 141.4);
            Add("The Anvil", "Bloodstone Amulet", "2DItems/Amulets/Uniques/TheAnvil", 1.0);

            // Shared-Base Rings
            Add("Original Sin", "Amethyst Ring", "2DItems/Rings/Uniques/OriginalSin", 1083.6);
            Add("Ming's Heart", "Amethyst Ring", "2DItems/Rings/Uniques/MingsHeart", 1.0);
            Add("Blackflame", "Amethyst Ring", "2DItems/Rings/Uniques/Blackflame", 1.0);
            Add("Sekhema's Resolve", "Ring", "2DItems/Rings/Uniques/EmberheartSeal", 20123.1);
            Add("Kalandra's Touch", "Ring", "2DItems/Rings/MirrorRing", 92.6);
            Add("Seed of Cataclysm", "Lazuli Ring", "2DItems/Rings/Uniques/SeedOfCataclysm", 154.8);
            Add("Doedre's Damning", "Lazuli Ring", "2DItems/Rings/Uniques/DoedresDamning", 9.3);
            Add("Glowswarm", "Lazuli Ring", "2DItems/Rings/Uniques/Glowswarm", 1.0);
            Add("Dream Fragments", "Sapphire Ring", "2DItems/Rings/Uniques/DreamFragments", 134.3);
            Add("Polcirkeln", "Sapphire Ring", "2DItems/Rings/Uniques/Polcirkeln", 9.0);
            Add("Whisper of the Brotherhood", "Sapphire Ring", "2DItems/Rings/Uniques/WhisperOfTheBrotherhood", 1.0);
            Add("Snakepit", "Pearl Ring", "2DItems/Rings/Uniques/Snakepit", 115.8);
            Add("Evergrasping Ring", "Pearl Ring", "2DItems/Rings/Uniques/EvergraspingRing", 5.0);
            Add("Heartbound Loop", "Pearl Ring", "2DItems/Rings/Uniques/HeartboundLoop", 1.0);
        }

        private static string NormalizeArtKey(string rawArt)
        {
            if (string.IsNullOrWhiteSpace(rawArt))
                return string.Empty;

            string s = rawArt.Replace('\\', '/').Trim();
            if (s.StartsWith("Art/", StringComparison.OrdinalIgnoreCase))
                s = s.Substring(4);
            if (s.EndsWith(".dds", StringComparison.OrdinalIgnoreCase) || s.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                s = s.Substring(0, s.Length - 4);
            return s;
        }

        /// <summary>
        /// Resolves an unidentified or identified Unique Item to its exact UniqueCatalogEntry via RenderArt.
        /// </summary>
        public static UniqueCatalogEntry ResolveUniqueByRenderArt(Item item)
        {
            if (item == null || item.Rarity != Rarity.Unique)
                return null;

            EnsureCatalogLoaded();

            string rawArt = string.Empty;
            try
            {
                rawArt = item.RenderArt;
                if (string.IsNullOrWhiteSpace(rawArt))
                    rawArt = item.Components?.RenderItemComponent?.ResourcePath ?? string.Empty;
            }
            catch
            {
                // Ignore transient memory read issues
            }

            if (string.IsNullOrWhiteSpace(rawArt))
                return null;

            string norm = NormalizeArtKey(rawArt);
            if (RenderArtLookup.TryGetValue(norm, out var exactMatch))
                return exactMatch;

            foreach (var kvp in RenderArtLookup)
            {
                if (norm.IndexOf(kvp.Key, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    kvp.Key.IndexOf(norm, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return kvp.Value;
                }
            }

            return null;
        }

        /// <summary>
        /// Runs on Tick() to inspect ground Uniques in real time (PHILter2-style), log their exact identity
        /// and poe2scout Exalted Orb value, and hide labels of unwanted low-value uniques.
        /// </summary>
        public static void InspectGroundUniquesTick(ForbiddenRitesSettings settings)
        {
            if (settings == null || !settings.EnablePhilter2UniqueFilter)
                return;

            if (!LokiPoe.IsInGame || LokiPoe.Me == null)
                return;

            if (ScanThrottleSw.ElapsedMilliseconds < 250)
                return;
            ScanThrottleSw.Restart();

            uint areaHash = LokiPoe.LocalData.AreaHash;
            if (areaHash != _lastScanAreaHash)
            {
                _lastScanAreaHash = areaHash;
                SeenWorldUniqueIds.Clear();
                DroppedTrashLocalIds.Clear();
            }

            try
            {
                foreach (WorldItem wi in LokiPoe.ObjectManager.GetObjectsByType<WorldItem>())
                {
                    if (wi == null || !wi.IsValid || !SeenWorldUniqueIds.Add(wi.Id))
                        continue;

                    Item item = wi.Item;
                    if (item == null || !item.IsValid || item.Rarity != Rarity.Unique)
                        continue;

                    string baseName = item.Name ?? "Unknown Base";
                    string rawArt = string.Empty;
                    try { rawArt = item.RenderArt ?? string.Empty; } catch { }

                    UniqueCatalogEntry match = ResolveUniqueByRenderArt(item);
                    if (match != null)
                    {
                        bool keep = match.CurrentPriceEx >= settings.MinUniqueExaltValue || settings.LootJunkUniquesForChanceShards;
                        if (keep)
                        {
                            Log.InfoFormat("[PHILter2] VALUABLE UNIQUE DROP: '{0}' (Base='{1}', Price={2:F1} Ex, RenderArt='{3}') -> SHOW & LOOT!",
                                match.Name, baseName, match.CurrentPriceEx, match.RenderArtKey);
                        }
                        else
                        {
                            Log.InfoFormat("[PHILter2] Filtered Unwanted Unique: '{0}' (Base='{1}', Price={2:F1} Ex < {3} Ex threshold) -> Hiding label.",
                                match.Name, baseName, match.CurrentPriceEx, settings.MinUniqueExaltValue);
                            try
                            {
                                if (wi.WorldItemLabel != null && wi.WorldItemLabel.IsLabelVisible)
                                    wi.WorldItemLabel.HideLabel();
                            }
                            catch { }
                        }
                    }
                    else
                    {
                        Log.InfoFormat("[PHILter2] Uncataloged Unique Drop: Base='{0}' | RenderArt='{1}' -> Keeping visible.",
                            baseName, rawArt);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.DebugFormat("[Poe2LootTriageEngine] Ground unique scan warning: {0}", ex.Message);
            }
        }

        /// <summary>
        /// 31 Drop-Only Exotic Crafting Bases from c4Luffy/exiled-bot-pickit-generator (v4.57.3 game_data.json / corrections.py).
        /// These bases carry unique implicits (+1/-1 Prefix/Suffix, +1% Max Res, +1 Charm Slot, Socketable Jewellery, +1 Corrupted Gems)
        /// and sell as crafting bases at ANY rarity (including Rarity.Normal white drops).
        /// </summary>
        private static readonly HashSet<string> ExoticCraftingBases = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            // Amulets (11)
            "Absent Amulet",
            "Corona Amulet",
            "Distorted Amulet",
            "Dusk Amulet",
            "Gloam Amulet",
            "Lament Amulet",
            "Pearlescent Amulet",
            "Penumbra Amulet",
            "Portent Amulet",
            "Tenebrous Amulet",
            "Twisted Amulet",
            // Rings (14)
            "Abyssal Signet",
            "Biostatic Ring",
            "Breach Ring",
            "Refined Breach Ring",
            "Dusk Ring",
            "Gloam Ring",
            "Grasping Ring",
            "Kinetic Ring",
            "Mnemonic Ring",
            "Oneiric Ring",
            "Penumbra Ring",
            "Tenebrous Ring",
            "Two-Stone Ring",
            "Vitalic Ring",
            // Belts (4)
            "Forking Belt",
            "Invoking Belt",
            "Sinew Belt",
            "Stalking Belt",
            // Body Armours (2)
            "Grasping Mail",
            "Sacrificial Regalia"
        };

        /// <summary>
        /// 4 Owner-Curated Rarity.Normal Chance Orb Bases from c4Luffy/exiled-bot-pickit-generator (Utility Belt -> Mageblood/Ingenuity,
        /// Heavy Belt -> Headhunter, Gold Ring -> Ventor's Gamble/Andvarius, Stellar Amulet -> Astramentis).
        /// </summary>
        private static readonly HashSet<string> NormalChanceBases = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Utility Belt",
            "Heavy Belt",
            "Gold Ring",
            "Stellar Amulet"
        };

        /// <summary>
        /// Returns true if the base item name is one of the 31 drop-only Exotic Crafting Bases (at any rarity)
        /// or one of the 4 Rarity.Normal Chance Orb Bases.
        /// </summary>
        public static bool IsExoticOrChanceBaseName(string baseName, Rarity rarity)
        {
            if (string.IsNullOrWhiteSpace(baseName))
                return false;

            string trimmed = baseName.Trim();
            if (ExoticCraftingBases.Contains(trimmed))
                return true;

            foreach (string exotic in ExoticCraftingBases)
            {
                if (trimmed.EndsWith(exotic, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            // PoE2 0.5.5 Runemastered bases (Runic Ward / +skill-level implicits) at any rarity,
            // and Runeforged bases at Normal rarity for crafting.
            if (trimmed.StartsWith("Runemastered ", StringComparison.OrdinalIgnoreCase))
                return true;

            if (rarity == Rarity.Normal)
            {
                if (trimmed.StartsWith("Runeforged ", StringComparison.OrdinalIgnoreCase))
                    return true;

                if (NormalChanceBases.Contains(trimmed))
                    return true;
            }

            return false;
        }

        public static bool IsExoticOrChanceBase(Item item)
        {
            if (item == null || !item.IsValid)
                return false;

            return IsExoticOrChanceBaseName(item.Name ?? item.FullName ?? string.Empty, item.Rarity);
        }

        /// <summary>
        /// Protects Unidentified-Premium Unique Jewels & Items (Discord #eb2-general / #eb2-bug-report-forum "Unid Stash Problem" + c4Luffy StashUnid=true).
        /// Identifying an Unidentified Voices, Megalomaniac, From Nothing, Against the Darkness, Heroic Tragedy, Prism of Belief,
        /// Controlled Metamorphosis, or Grand Spectrum destroys up to 5,000+ Divine Orbs of trade value.
        /// </summary>
        public static bool IsStashUnidUniqueByNameOrClass(string name, string fullName, string cls, Rarity rarity)
        {
            if (rarity != Rarity.Unique)
                return false;

            string n = name ?? string.Empty;
            string fn = fullName ?? string.Empty;
            string c = cls ?? string.Empty;

            // Any Unique Jewel (Sapphire, Emerald, Ruby, Diamond, Time-Lost, Timeless) must be kept & stashed UNIDENTIFIED!
            if (c.Contains("Jewel", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Jewel", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Sapphire", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Emerald", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Ruby", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Diamond", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Time-Lost", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Timeless", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // Explicit high-variance Uniques that trade at a massive premium while Unidentified
            if (fn.Contains("Voices", StringComparison.OrdinalIgnoreCase) ||
                fn.Contains("Megalomaniac", StringComparison.OrdinalIgnoreCase) ||
                fn.Contains("From Nothing", StringComparison.OrdinalIgnoreCase) ||
                fn.Contains("Against the Darkness", StringComparison.OrdinalIgnoreCase) ||
                fn.Contains("Heroic Tragedy", StringComparison.OrdinalIgnoreCase) ||
                fn.Contains("Prism of Belief", StringComparison.OrdinalIgnoreCase) ||
                fn.Contains("Controlled Metamorphosis", StringComparison.OrdinalIgnoreCase) ||
                fn.Contains("Grand Spectrum", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return false;
        }

        public static bool IsStashUnidUnique(Item item)
        {
            if (item == null || !item.IsValid)
                return false;

            if (IsStashUnidUniqueByNameOrClass(item.Name, item.FullName, item.Class, item.Rarity))
                return true;

            var match = ResolveUniqueByRenderArt(item);
            if (match != null && IsStashUnidUniqueByNameOrClass(match.BaseType, match.Name, match.Category, Rarity.Unique))
                return true;

            return false;
        }

        /// <summary>
        /// Detects high-value Pinnacle Boss Keys, Reliquary Keys, Crisis/Origin Fragments, Breach Wombgifts, Splinters,
        /// and Emergent Runes from c4Luffy/exiled-bot-pickit-generator (corrections.py) that may not be priced on poe.ninja.
        /// </summary>
        /// <summary>
        /// Unified PoE2 Rune / Soul Core / Talisman / Socketable detector.
        /// Handles PoE2 1.0 items whose Class may be Socketable, SoulCore, Talisman, Rune, or Augment,
        /// while excluding Orb of Augmentation (StackableCurrency) and Runemastered/Runeforged gear bases.
        /// </summary>
        public static bool IsSocketableOrRuneItem(string name, string cls, string meta)
        {
            string n = name ?? string.Empty;
            string c = cls ?? string.Empty;
            string m = meta ?? string.Empty;

            if (n.Contains("Orb of Augmentation", StringComparison.OrdinalIgnoreCase))
                return false;

            if (m.Contains("/Weapons/", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("/Armours/", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("TwoHandWeapons/Talismans", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (c.Contains("Socketable", StringComparison.OrdinalIgnoreCase) ||
                c.Contains("SoulCore", StringComparison.OrdinalIgnoreCase) ||
                c.Equals("Rune", StringComparison.OrdinalIgnoreCase) ||
                c.Equals("Runes", StringComparison.OrdinalIgnoreCase) ||
                c.Equals("Augment", StringComparison.OrdinalIgnoreCase) ||
                c.Equals("Augments", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (m.Contains("/SoulCores/", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("/Runes/", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("/Socketables/", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("CurrencyRune", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (n.Contains("Soul Core", StringComparison.OrdinalIgnoreCase))
                return true;

            if (n.Contains("Rune", StringComparison.OrdinalIgnoreCase) &&
                !n.StartsWith("Runemastered ", StringComparison.OrdinalIgnoreCase) &&
                !n.StartsWith("Runeforged ", StringComparison.OrdinalIgnoreCase) &&
                !c.Contains("Armour", StringComparison.OrdinalIgnoreCase) &&
                !c.Contains("Helmet", StringComparison.OrdinalIgnoreCase) &&
                !c.Contains("Boots", StringComparison.OrdinalIgnoreCase) &&
                !c.Contains("Gloves", StringComparison.OrdinalIgnoreCase) &&
                !c.Contains("Shield", StringComparison.OrdinalIgnoreCase) &&
                !c.Contains("Targe", StringComparison.OrdinalIgnoreCase) &&
                !c.Contains("Focus", StringComparison.OrdinalIgnoreCase) &&
                !c.Contains("Staff", StringComparison.OrdinalIgnoreCase) &&
                !c.Contains("Wand", StringComparison.OrdinalIgnoreCase) &&
                !c.Contains("Sceptre", StringComparison.OrdinalIgnoreCase) &&
                !c.Contains("Bow", StringComparison.OrdinalIgnoreCase) &&
                !c.Contains("Sword", StringComparison.OrdinalIgnoreCase) &&
                !c.Contains("Axe", StringComparison.OrdinalIgnoreCase) &&
                !c.Contains("Mace", StringComparison.OrdinalIgnoreCase) &&
                !c.Contains("Spear", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return false;
        }

        public static bool IsHighValueSpecialDrop(string name, string cls, string meta)
        {
            string n = name ?? string.Empty;
            string c = cls ?? string.Empty;
            string m = meta ?? string.Empty;

            if (c.Contains("PinnacleKey", StringComparison.OrdinalIgnoreCase) ||
                c.Contains("VaultKey", StringComparison.OrdinalIgnoreCase) ||
                c.Contains("MapFragment", StringComparison.OrdinalIgnoreCase) ||
                c.Contains("Breachstone", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("PinnacleKey", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("VaultKey", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("VaalAtlasKey", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("FruitCurrency", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("ConquerorsBloodmoon", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("ConquerorsReforge", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("BloodVial", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Mark of Silas", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Bloodvial", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Forgemark", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return n.Contains("Rite of Passage", StringComparison.OrdinalIgnoreCase) ||
                   n.Contains("Golden Charm", StringComparison.OrdinalIgnoreCase) ||
                   n.Contains("Raven's Reflection", StringComparison.OrdinalIgnoreCase) ||
                   n.Contains("Audience with the King", StringComparison.OrdinalIgnoreCase) ||
                   n.Contains("Kulemak's Invitation", StringComparison.OrdinalIgnoreCase) ||
                   n.Contains("Call of the Shadows", StringComparison.OrdinalIgnoreCase) ||
                   n.Contains("Expedition Logbook", StringComparison.OrdinalIgnoreCase) ||
                   n.Contains("Simulacrum", StringComparison.OrdinalIgnoreCase) ||
                   n.Contains("Crisis Fragment", StringComparison.OrdinalIgnoreCase) ||
                   n.Contains("Origin Core", StringComparison.OrdinalIgnoreCase) ||
                   n.Contains("Origin Spark", StringComparison.OrdinalIgnoreCase) ||
                   n.Contains("Origin Cradle", StringComparison.OrdinalIgnoreCase) ||
                   n.Contains("Reliquary Key", StringComparison.OrdinalIgnoreCase) ||
                   n.Contains("Wombgift", StringComparison.OrdinalIgnoreCase) ||
                   n.Contains("Splinter", StringComparison.OrdinalIgnoreCase) ||
                   n.Contains("Emergent Vigour", StringComparison.OrdinalIgnoreCase) ||
                   n.Contains("Emergent Possibility", StringComparison.OrdinalIgnoreCase) ||
                   n.Contains("Emergent Protection", StringComparison.OrdinalIgnoreCase) ||
                   n.Contains("Emergent Instinct", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Gate 1: Decides whether LootAndInteractTask should pick up a ground WorldItem.
        /// Prevents backpack bloat by rejecting off-class martial bases and low-value uniques.
        /// </summary>
        public static bool ShouldPickUpGroundItem(WorldItem worldItem, ForbiddenRitesSettings settings)
        {
            if (worldItem == null || !worldItem.IsValid)
                return false;

            Item item = worldItem.Item;
            if (item == null || !item.IsValid)
                return false;

            // Never re-loot items we intentionally dropped as trash
            if (DroppedTrashLocalIds.Contains(item.LocalId))
                return false;

            string name = item.FullName ?? item.Name ?? string.Empty;
            string cls = item.Class ?? string.Empty;
            string meta = item.Metadata ?? string.Empty;

            int playerLevel = LokiPoe.Me?.Level ?? 1;
            bool isEndgameArea = (LokiPoe.CurrentWorldArea?.IsMap ?? false) ||
                                 AtlasProgressionService.IsEndgameLeagueSubArea(LokiPoe.CurrentWorldArea);
            bool isRushSpeedrunPast18 = settings != null &&
                settings.RushObjectives &&
                !isEndgameArea &&
                playerLevel > 18;

            // 1. Always loot Quest items, Uncut Gems, Currency, Gold, Socketables (Runes/Soul Cores/Talismans), Waystones, Tablets, Relics, Ultimatums, & Special Keys/Wombgifts
            if (cls.Contains("Quest", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("Quest", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Uncut", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Currency", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Gold", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Socketable", StringComparison.OrdinalIgnoreCase) ||
                IsSocketableOrRuneItem(name, cls, meta) ||
                (cls.Contains("Charm", StringComparison.OrdinalIgnoreCase) &&
                 (item.Rarity == Rarity.Unique || name.Contains("Golden Charm", StringComparison.OrdinalIgnoreCase) || name.Contains("Rite of Passage", StringComparison.OrdinalIgnoreCase))) ||
                cls.Contains("Map", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("TowerAugment", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Waystone", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Tablet", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Ultimatum", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Djinn Barya", StringComparison.OrdinalIgnoreCase) ||
                item.Components?.UltimatumKeyComponent != null ||
                IsHighValueSpecialDrop(name, cls, meta) ||
                (!isRushSpeedrunPast18 && IsExoticOrChanceBase(item)))
            {
                if (settings?.DrainTier1WaystonesFirst == true &&
                    WaystoneManager.IsWaystone(item) &&
                    WaystoneManager.GetWaystoneTier(item) == 1)
                {
                    return false;
                }
                return true;
            }

            GetLiveDynamicMinKeepThreshold(settings, out double minExaltFloor, out double minWeightedScore, out int effectiveGoldReserve);
            long playerGold = 0;
            try { playerGold = LokiPoe.InstanceInfo.PlayerGolds; } catch { }
            bool needsGold = playerGold < effectiveGoldReserve;

            // 2. Uniques: Always loot StashUnid Uniques (Unique Jewels / Voices / Megalomaniac / From Nothing); otherwise check PHILter2 catalog against dynamic Exalt floor
            if (item.Rarity == Rarity.Unique)
            {
                if (IsStashUnidUnique(item))
                    return true;

                if (settings != null && settings.EnablePhilter2UniqueFilter && !settings.LootJunkUniquesForChanceShards)
                {
                    var match = ResolveUniqueByRenderArt(item);
                    if (match != null && match.CurrentPriceEx < minExaltFloor)
                        return false;
                }
                return true;
            }

            bool endgameRichSkipWhiteBlueGear = false;
            try
            {
                endgameRichSkipWhiteBlueGear =
                    (isEndgameArea || AtlasProgressionService.IsEndgameUnlocked()) &&
                    !needsGold &&
                    playerGold >= Math.Max(25_000, effectiveGoldReserve);
            }
            catch { }

            // 2a. Compact iLvl 80+ Chase Crafting Bases & Basic/Time-Lost Jewels (always looted even when Gold >= reserve!)
            if (!isRushSpeedrunPast18 && Poe2AutoCraftingEngine.IsHighIlvlChaseCraftingBase(item, settings))
                return true;

            // 2b. High-iLvl / Exceptional Crafting Bases (white/magic bases worth Essence/Omen/Alch crafting — skipped in Endgame once Gold >= reserve to prevent backpack clutter!)
            if (!isRushSpeedrunPast18 && !endgameRichSkipWhiteBlueGear && IsGoodCraftingBase(item))
                return true;

            // 2c. Campaign weak-slot crafting bases (allow Normal/Magic bases for current weakest slots even during RushObjectives)
            if (!isEndgameArea && !endgameRichSkipWhiteBlueGear &&
                Poe2AutoCraftingEngine.IsCampaignWeakSlotCraftCandidate(item, settings))
            {
                return true;
            }

            // 3. Salvage Bench Fodder: Only 1x1 / 1x2 compact items (<= 2 cells) OR 2+ sockets with >= 10% Quality (skip when above Gold reserve in Endgame)
            int cellArea = Math.Max(1, item.Size.X) * Math.Max(1, item.Size.Y);
            bool skipEndgameSalvage = playerLevel >= 65 && !needsGold && playerGold >= Math.Max(100_000, effectiveGoldReserve);
            if (!skipEndgameSalvage)
            {
                if (isRushSpeedrunPast18 || endgameRichSkipWhiteBlueGear)
                {
                    if (!IsOffClassMartialWeapon(item) && cellArea <= 2 && (item.SocketCount > 0 || item.Quality >= 10))
                        return true;
                }
                else if (!cls.Contains("Flask", StringComparison.OrdinalIgnoreCase) &&
                         !cls.Contains("Charm", StringComparison.OrdinalIgnoreCase) &&
                         ((cellArea <= 2 && (item.SocketCount > 0 || item.Quality >= 10)) ||
                          (cellArea <= 4 && item.SocketCount >= 2 && item.Quality >= 10)))
                {
                    return true;
                }
            }

            // 3b. Life / Mana Flask tier upgrades (Workspace Rule 9: higher-tier Normal or same/higher-tier unidentified Magic flasks)
            if (cls.Contains("LifeFlask", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("ManaFlask", StringComparison.OrdinalIgnoreCase))
            {
                bool fitsFlaskLevel = item.RequiredLevel <= playerLevel;
                if (fitsFlaskLevel)
                {
                    var eqFlask = AutoIdentifyAndEquipTask.GetEquippedFlask(item);
                    if (eqFlask == null)
                        return true;
                    if (item.Rarity == Rarity.Normal && item.RequiredLevel > eqFlask.RequiredLevel)
                        return true;
                    if (item.Rarity == Rarity.Magic && !item.IsIdentified &&
                        (item.RequiredLevel > eqFlask.RequiredLevel ||
                         (item.RequiredLevel == eqFlask.RequiredLevel && eqFlask.Rarity < Rarity.Magic)))
                        return true;
                }
            }

            if (isRushSpeedrunPast18 && item.Rarity <= Rarity.Magic)
            {
                return false;
            }

            // 4. Compact 1x1 / 2x1 Jewellery & Jewels (Rare+ only; skip Magic Flasks/Charms after Level 5)
            if (cls.Contains("Amulet", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Ring", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Belt", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Jewel", StringComparison.OrdinalIgnoreCase))
            {
                return item.Rarity >= Rarity.Rare || (playerLevel <= 5 && item.Rarity >= Rarity.Magic);
            }

            if (IsCharmItem(item))
            {
                return ShouldPickUpCharmUpgrade(item) || (playerLevel <= 5 && item.Rarity >= Rarity.Magic);
            }

            if (cls.Contains("Flask", StringComparison.OrdinalIgnoreCase))
            {
                return playerLevel <= 5 && item.Rarity >= Rarity.Magic;
            }

            // 5. Reject bulky off-class martial weapons unless Campaign/Gold-starved (< reserve) where 6x unID Gold is needed
            if (IsOffClassMartialWeapon(item))
            {
                if (!isEndgameArea && needsGold && item.Rarity >= Rarity.Rare && cellArea <= 4)
                    return true;
                return false;
            }

            // 6. Witch Weapons & Armour: Loot Rares (and Magic only below Level 6)
            if (IsWitchEquipCandidate(item))
            {
                if (item.Rarity >= Rarity.Rare)
                {
                    // In Endgame above Gold reserve, skip bulky (<iLvl 78) Witch Rares that will never beat endgame gear
                    if (playerLevel >= 65 && !needsGold &&
                        cellArea >= 4 && item.ItemLevel < 78)
                    {
                        return false;
                    }
                    return true;
                }

                if (playerLevel <= 5 &&
                    (item.Rarity >= Rarity.Magic ||
                     cls.Contains("Wand", StringComparison.OrdinalIgnoreCase) ||
                     cls.Contains("Sceptre", StringComparison.OrdinalIgnoreCase) ||
                     cls.Contains("Focus", StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }
            }

            return false;
        }

        public static bool IsGoodCraftingBase(Item item)
        {
            if (item == null || !item.IsValid || item.Rarity > Rarity.Magic)
                return false;

            string baseName = item.FullName ?? item.Name ?? string.Empty;
            string cls = item.Class ?? string.Empty;
            int ilvl = item.ItemLevel;

            bool isMetaBase =
                baseName.Contains("Withered Wand", StringComparison.OrdinalIgnoreCase) ||
                baseName.Contains("Attuned Wand", StringComparison.OrdinalIgnoreCase) ||
                baseName.Contains("Siphoning Wand", StringComparison.OrdinalIgnoreCase) ||
                baseName.Contains("Omen Sceptre", StringComparison.OrdinalIgnoreCase) ||
                baseName.Contains("Rattling Sceptre", StringComparison.OrdinalIgnoreCase) ||
                baseName.Contains("Stoic Sceptre", StringComparison.OrdinalIgnoreCase) ||
                baseName.Contains("Stellar Amulet", StringComparison.OrdinalIgnoreCase) ||
                baseName.Contains("Amethyst Ring", StringComparison.OrdinalIgnoreCase) ||
                baseName.Contains("Prismatic Ring", StringComparison.OrdinalIgnoreCase) ||
                baseName.Contains("Breach Ring", StringComparison.OrdinalIgnoreCase) ||
                baseName.Contains("Heavy Belt", StringComparison.OrdinalIgnoreCase) ||
                (IsWitchEquipCandidate(item) && (item.BaseEnergyShield > 0 || cls.Contains("Focus", StringComparison.OrdinalIgnoreCase)));

            if (!isMetaBase)
                return false;

            // Endgame T1/T2 mod-pool crafting bases (iLvl 78+) or exceptional quality/2-socket ES/caster bases (iLvl 65+)
            return ilvl >= 78 || (ilvl >= 65 && (item.Quality >= 15 || item.SocketCount >= 2));
        }

        public static bool HasActiveNonWitchProfile(out BuildProfileDocument profile, out BuildProfileStage stage)
        {
            profile = null;
            stage = null;
            try
            {
                profile = Poe2BuildProfileEngine.GetActiveProfile(ForbiddenRitesSettings.Instance);
                stage = Poe2BuildProfileEngine.GetActiveStage(ForbiddenRitesSettings.Instance);
            }
            catch { }

            if (profile == null)
                return false;

            if (!string.IsNullOrWhiteSpace(profile.Class) &&
                !profile.Class.Contains("Witch", StringComparison.OrdinalIgnoreCase) &&
                !profile.Class.Contains("Sorceress", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            string style = !string.IsNullOrWhiteSpace(stage?.CombatStyle) ? stage.CombatStyle : profile.CombatStyle;
            if (!string.IsNullOrWhiteSpace(style) &&
                (style.Equals("Melee", StringComparison.OrdinalIgnoreCase) ||
                 style.Equals("Bow", StringComparison.OrdinalIgnoreCase) ||
                 style.Equals("Crossbow", StringComparison.OrdinalIgnoreCase) ||
                 style.Equals("Quarterstaff", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            if (stage?.PreferredWeaponClasses != null &&
                stage.PreferredWeaponClasses.Any(IsMartialWeaponClassName))
            {
                return true;
            }

            return false;
        }

        private static bool IsMartialWeaponClassName(string cls)
        {
            if (string.IsNullOrWhiteSpace(cls)) return false;
            return cls.Contains("Bow", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Crossbow", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Mace", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Sword", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Axe", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Spear", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Quarterstaff", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Flail", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Quiver", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsTwoHandedWeaponClass(string itemClass)
        {
            if (string.IsNullOrWhiteSpace(itemClass))
                return false;

            string trimmed = itemClass.Trim();
            string compact = trimmed.Replace(" ", string.Empty);

            if (compact.Contains("OneHand", StringComparison.OrdinalIgnoreCase) ||
                compact.Contains("Wand", StringComparison.OrdinalIgnoreCase) ||
                compact.Contains("Sceptre", StringComparison.OrdinalIgnoreCase) ||
                compact.Contains("Focus", StringComparison.OrdinalIgnoreCase) ||
                compact.Contains("Shield", StringComparison.OrdinalIgnoreCase) ||
                compact.Contains("Targe", StringComparison.OrdinalIgnoreCase) ||
                compact.Contains("Quiver", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return compact.Contains("TwoHand", StringComparison.OrdinalIgnoreCase) ||
                   compact.Contains("Quarterstaff", StringComparison.OrdinalIgnoreCase) ||
                   compact.Contains("Warstaff", StringComparison.OrdinalIgnoreCase) ||
                   compact.Contains("Staff", StringComparison.OrdinalIgnoreCase) ||
                   compact.Contains("Crossbow", StringComparison.OrdinalIgnoreCase) ||
                   compact.Contains("Bow", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsOffHandBlockedByTwoHandedMainHand(string equippedMainHandClass, string candidateClass)
        {
            if (!IsTwoHandedWeaponClass(equippedMainHandClass))
                return false;

            string mainCompact = equippedMainHandClass.Trim().Replace(" ", string.Empty);
            bool isBow = mainCompact.Contains("Bow", StringComparison.OrdinalIgnoreCase) &&
                         !mainCompact.Contains("Crossbow", StringComparison.OrdinalIgnoreCase);

            if (isBow &&
                !string.IsNullOrWhiteSpace(candidateClass) &&
                candidateClass.Contains("Quiver", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return true;
        }

        public static bool ShouldForcePreferredWeaponReplacement(string candidateClass, string equippedClass, BuildProfileStage activeStage)
        {
            if (activeStage?.PreferredWeaponClasses != null && activeStage.PreferredWeaponClasses.Count > 0)
            {
                return MatchesPreferredWeaponClass(candidateClass, activeStage) &&
                       !MatchesPreferredWeaponClass(equippedClass, activeStage);
            }

            if (candidateClass != null && candidateClass.Contains("Wand", StringComparison.OrdinalIgnoreCase))
            {
                return equippedClass != null &&
                       !equippedClass.Contains("Wand", StringComparison.OrdinalIgnoreCase) &&
                       !equippedClass.Contains("Staff", StringComparison.OrdinalIgnoreCase);
            }

            return false;
        }

        public static bool MatchesPreferredWeaponClass(string itemClass, BuildProfileStage stage)
        {
            if (string.IsNullOrWhiteSpace(itemClass) || stage?.PreferredWeaponClasses == null || stage.PreferredWeaponClasses.Count == 0)
                return false;

            string trimmedItem = itemClass.Trim();
            string compactItem = trimmedItem.Replace(" ", string.Empty);
            bool itemIsCrossbow = compactItem.Contains("Crossbow", StringComparison.OrdinalIgnoreCase);
            bool itemIsQuarterstaff = compactItem.Contains("Quarterstaff", StringComparison.OrdinalIgnoreCase);
            bool itemIsTwoHand = compactItem.Contains("TwoHand", StringComparison.OrdinalIgnoreCase);
            bool itemIsOneHand = compactItem.Contains("OneHand", StringComparison.OrdinalIgnoreCase);

            foreach (string wc in stage.PreferredWeaponClasses)
            {
                if (string.IsNullOrWhiteSpace(wc))
                    continue;

                string trimmedWc = wc.Trim();
                string compactWc = trimmedWc.Replace(" ", string.Empty);
                bool wcIsCrossbow = compactWc.Contains("Crossbow", StringComparison.OrdinalIgnoreCase);
                bool wcIsQuarterstaff = compactWc.Contains("Quarterstaff", StringComparison.OrdinalIgnoreCase);
                bool wcIsTwoHand = compactWc.Contains("TwoHand", StringComparison.OrdinalIgnoreCase);
                bool wcIsOneHand = compactWc.Contains("OneHand", StringComparison.OrdinalIgnoreCase);

                if (itemIsCrossbow != wcIsCrossbow)
                    continue;
                if (itemIsQuarterstaff != wcIsQuarterstaff)
                    continue;
                if ((itemIsTwoHand && wcIsOneHand) || (itemIsOneHand && wcIsTwoHand))
                    continue;
                if ((wcIsTwoHand && !itemIsTwoHand) || (wcIsOneHand && !itemIsOneHand))
                    continue;

                if (trimmedItem.Contains(trimmedWc, StringComparison.OrdinalIgnoreCase) ||
                    trimmedWc.Contains(trimmedItem, StringComparison.OrdinalIgnoreCase) ||
                    compactItem.Contains(compactWc, StringComparison.OrdinalIgnoreCase) ||
                    compactWc.Contains(compactItem, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        public static bool IsArmourDefenseCompatibleWithProfile(Item item, BuildProfileStage activeStage, int playerLevel)
        {
            if (item == null) return false;
            if (playerLevel <= 6) return true;

            string cls = item.Class ?? string.Empty;
            if ((cls.Contains("Shield", StringComparison.OrdinalIgnoreCase) ||
                 cls.Contains("Targe", StringComparison.OrdinalIgnoreCase)) &&
                activeStage?.PreferredWeaponClasses != null &&
                activeStage.PreferredWeaponClasses.Any(wc =>
                    wc.Contains("Shield", StringComparison.OrdinalIgnoreCase) ||
                    wc.Contains("Targe", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            string pref = (activeStage?.PreferredArmourDefense ?? "EnergyShield").Trim();
            if (pref.Equals("Evasion", StringComparison.OrdinalIgnoreCase))
                return item.BaseEvasion > 0;
            if (pref.Equals("Armour", StringComparison.OrdinalIgnoreCase))
                return item.ArmorValue > 0;
            if (pref.Equals("Evasion/EnergyShield", StringComparison.OrdinalIgnoreCase) ||
                pref.Equals("EvasionAndEnergyShield", StringComparison.OrdinalIgnoreCase) ||
                pref.Equals("EV/ES", StringComparison.OrdinalIgnoreCase))
                return item.BaseEvasion > 0 || item.BaseEnergyShield > 0;
            if (pref.Equals("Armour/Evasion", StringComparison.OrdinalIgnoreCase) ||
                pref.Equals("ArmourAndEvasion", StringComparison.OrdinalIgnoreCase) ||
                pref.Equals("AR/EV", StringComparison.OrdinalIgnoreCase))
                return item.ArmorValue > 0 || item.BaseEvasion > 0;
            if (pref.Equals("Armour/EnergyShield", StringComparison.OrdinalIgnoreCase) ||
                pref.Equals("ArmourAndEnergyShield", StringComparison.OrdinalIgnoreCase) ||
                pref.Equals("AR/ES", StringComparison.OrdinalIgnoreCase))
                return item.ArmorValue > 0 || item.BaseEnergyShield > 0;

            return item.BaseEnergyShield > 0;
        }

        public static bool IsUnidentifiedArmourAttributeCompatible(Item item)
        {
            if (item == null) return false;
            if (!HasActiveNonWitchProfile(out _, out var stage))
            {
                return !((item.RequiredStr > 0 && item.RequiredInt == 0) ||
                         (item.RequiredDex > 0 && item.RequiredInt == 0));
            }

            if (item.RequiredStr == 0 && item.RequiredDex == 0 && item.RequiredInt == 0)
                return true;

            string pref = (stage?.PreferredArmourDefense ?? "EnergyShield").Trim();
            if (pref.Equals("Evasion", StringComparison.OrdinalIgnoreCase))
                return item.RequiredDex > 0;
            if (pref.Equals("Armour", StringComparison.OrdinalIgnoreCase))
                return item.RequiredStr > 0;
            if (pref.Equals("Evasion/EnergyShield", StringComparison.OrdinalIgnoreCase) ||
                pref.Equals("EvasionAndEnergyShield", StringComparison.OrdinalIgnoreCase) ||
                pref.Equals("EV/ES", StringComparison.OrdinalIgnoreCase))
                return item.RequiredDex > 0 || item.RequiredInt > 0;
            if (pref.Equals("Armour/Evasion", StringComparison.OrdinalIgnoreCase) ||
                pref.Equals("ArmourAndEvasion", StringComparison.OrdinalIgnoreCase) ||
                pref.Equals("AR/EV", StringComparison.OrdinalIgnoreCase))
                return item.RequiredStr > 0 || item.RequiredDex > 0;
            if (pref.Equals("Armour/EnergyShield", StringComparison.OrdinalIgnoreCase) ||
                pref.Equals("ArmourAndEnergyShield", StringComparison.OrdinalIgnoreCase) ||
                pref.Equals("AR/ES", StringComparison.OrdinalIgnoreCase))
                return item.RequiredStr > 0 || item.RequiredInt > 0;

            return item.RequiredInt > 0;
        }

        public static bool IsOffClassMartialWeapon(Item item)
        {
            if (item == null) return false;
            string cls = item.Class ?? string.Empty;
            if (!IsMartialWeaponClassName(cls))
                return false;

            if (HasActiveNonWitchProfile(out _, out var activeStage) &&
                MatchesPreferredWeaponClass(cls, activeStage))
            {
                return false;
            }

            return true;
        }

        public static bool IsWeakSlotCandidateForCampaign(Item item, int playerLevel, out string slotName, out double equippedScore)
        {
            slotName = "Unknown";
            equippedScore = 0.0;
            if (item == null || !item.IsValid || !IsWitchEquipCandidate(item))
                return false;

            try
            {
                var ctrl = AutoIdentifyAndEquipTask.GetTargetEquipmentControl(item, out slotName);
                if (ctrl == null || string.Equals(slotName, "Unknown", StringComparison.OrdinalIgnoreCase))
                    return false;

                var equipped = ctrl.Inventory?.Items?.FirstOrDefault();
                if (equipped == null || !equipped.IsValid)
                    return true;

                equippedScore = ComputeWitchWeightedScore(equipped);
                double weakThreshold = Math.Max(120.0, playerLevel * 5.5);
                return equipped.Rarity < Rarity.Rare ||
                       equipped.RequiredLevel + 14 <= playerLevel ||
                       equippedScore < weakThreshold;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsWitchEquipCandidate(Item item)
        {
            if (item == null || IsOffClassMartialWeapon(item))
                return false;

            string cls = item.Class ?? string.Empty;
            string name = item.Name ?? string.Empty;

            if (cls.Contains("Belt", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Amulet", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Ring", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            bool isNonWitchProfile = HasActiveNonWitchProfile(out _, out var activeStage);
            if (isNonWitchProfile)
            {
                if (MatchesPreferredWeaponClass(cls, activeStage))
                    return true;

                if (cls.Contains("Body Armour", StringComparison.OrdinalIgnoreCase) ||
                    cls.Contains("Boots", StringComparison.OrdinalIgnoreCase) ||
                    cls.Contains("Helmet", StringComparison.OrdinalIgnoreCase) ||
                    cls.Contains("Gloves", StringComparison.OrdinalIgnoreCase) ||
                    cls.Contains("Shield", StringComparison.OrdinalIgnoreCase) ||
                    cls.Contains("Targe", StringComparison.OrdinalIgnoreCase))
                {
                    int lvl = 0;
                    try { lvl = LokiPoe.Me?.Level ?? 0; } catch { }
                    return IsArmourDefenseCompatibleWithProfile(item, activeStage, lvl);
                }

                return false;
            }

            if (cls.Contains("Wand", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Sceptre", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Focus", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Focus", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (cls.Contains("Body Armour", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Boots", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Helmet", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Gloves", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Shield", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Targe", StringComparison.OrdinalIgnoreCase))
            {
                // After Level 6, ignore pure Armour/Evasion bases (e.g. Rogue Armour, Ringmail Gauntlets)
                int lvl = 0;
                try { lvl = LokiPoe.Me?.Level ?? 0; } catch { }
                return lvl <= 6 || item.BaseEnergyShield > 0;
            }

            return false;
        }

        private static void EnsureStatScalesLoaded()
        {
            if (_statScalesLoaded)
                return;

            _statScalesLoaded = true;
            try
            {
                string[] candidatePaths =
                {
                    Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Plugins", "ForbiddenRitesBot", "poe2-stat-scales.json"),
                    Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "evidence", "poe2-stat-scales.json"),
                    WorkspacePathResolver.CombineWorkspace("evidence", "poe2-stat-scales.json")
                };

                foreach (string path in candidatePaths)
                {
                    if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                        continue;

                    string json = File.ReadAllText(path);
                    var scales = JsonConvert.DeserializeObject<Dictionary<string, double>>(json);
                    if (scales != null && scales.Count > 0)
                    {
                        foreach (var kv in scales)
                        {
                            if (!string.IsNullOrEmpty(kv.Key) && kv.Value > 0.0)
                                StatScaleLookup[kv.Key] = kv.Value;
                        }
                        Log.InfoFormat("[Poe2LootTriageEngine] Loaded {0} ExileData stat scales from '{1}'.",
                            StatScaleLookup.Count, path);
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                Log.WarnFormat("[Poe2LootTriageEngine] Could not load poe2-stat-scales.json (using heuristic fallback): {0}", ex.Message);
            }
        }

        private static string NormalizeStatKey(string statName)
        {
            if (string.IsNullOrEmpty(statName))
                return string.Empty;

            var sb = new System.Text.StringBuilder(statName.Length);
            for (int i = 0; i < statName.Length; i++)
            {
                char c = statName[i];
                if (char.IsLetterOrDigit(c))
                    sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }

        /// <summary>
        /// RePoE / ExileData stat_value_handlers normalization:
        /// Checks data-driven poe2-stat-scales.json first, then falls back to heuristic scaling
        /// (per_minute_to_per_second / 60.0, divide_by_one_hundred / 100.0) to prevent 60x-100x score distortions.
        /// </summary>
        public static double NormalizeStatValue(string statName, int rawValue)
        {
            if (rawValue <= 0 || string.IsNullOrEmpty(statName))
                return 0.0;

            EnsureStatScalesLoaded();
            if (StatScaleLookup.Count > 0 && StatScaleLookup.TryGetValue(NormalizeStatKey(statName), out double scale))
                return rawValue * scale;

            // 1. RePoE per_minute_to_per_second: GGG stores regeneration stats internally in units per minute
            if (statName.Contains("PerMinute", StringComparison.OrdinalIgnoreCase) ||
                statName.Contains("PresenceLifeRegeneration", StringComparison.OrdinalIgnoreCase) ||
                statName.Contains("AlliesInPresenceLifeRegeneration", StringComparison.OrdinalIgnoreCase) ||
                (!statName.Contains("Rate", StringComparison.OrdinalIgnoreCase) &&
                 (statName.Contains("LifeRegeneration", StringComparison.OrdinalIgnoreCase) ||
                  statName.Contains("ManaRegeneration", StringComparison.OrdinalIgnoreCase) ||
                  statName.Contains("EnergyShieldRegeneration", StringComparison.OrdinalIgnoreCase) ||
                  statName.Contains("Regen", StringComparison.OrdinalIgnoreCase))))
            {
                return rawValue / 60.0;
            }

            // 2. RePoE divide_by_one_hundred: GGG stores hundredths / basis points / permyriad internally
            if (statName.Contains("Hundredth", StringComparison.OrdinalIgnoreCase) ||
                statName.Contains("BasisPoint", StringComparison.OrdinalIgnoreCase) ||
                statName.Contains("Permyriad", StringComparison.OrdinalIgnoreCase) ||
                statName.Contains("Per10000", StringComparison.OrdinalIgnoreCase) ||
                statName.Contains("DivideByOneHundred", StringComparison.OrdinalIgnoreCase) ||
                statName.Contains("DivideBy100", StringComparison.OrdinalIgnoreCase) ||
                statName.Contains("Hundredths", StringComparison.OrdinalIgnoreCase))
            {
                return rawValue / 100.0;
            }

            // Critical strike chance base stats in PoE are stored in hundredths (e.g. 500 = 5.0%, 800 = 8.0%)
            if ((statName.Contains("CriticalStrikeChance", StringComparison.OrdinalIgnoreCase) ||
                 statName.Contains("BaseCritical", StringComparison.OrdinalIgnoreCase)) && rawValue >= 100)
            {
                return rawValue / 100.0;
            }

            return rawValue;
        }

        /// <summary>
        /// Gate 2 & 3: Computes the Witch Weighted Sum score directly from Item.Stats and local defenses
        /// without hovering tooltips.
        /// </summary>
        public static double ComputeWitchWeightedScore(Item item)
        {
            if (item == null || !item.IsValid)
                return 0.0;

            if (Poe2BuildProfileEngine.TryScoreItem(item, ForbiddenRitesSettings.Instance, out double profileScore))
                return profileScore;

            double score = ((int)item.Rarity * 12.0) + (item.ItemLevel * 1.5) + item.RequiredLevel;

            // Sceptres grant Spirit (base 100) + Minion Skill in PoE2, which is premier for Witch summon/chaos progression
            if (item.Class != null && item.Class.Contains("Sceptre", StringComparison.OrdinalIgnoreCase))
            {
                score += item.Rarity >= Rarity.Magic ? 120.0 : 40.0;
            }

            // Local Defenses (Witch prioritizes Energy Shield heavily)
            try
            {
                score += item.BaseEnergyShield * 0.45;
                score += item.ArmorValue * 0.12;
                score += item.BaseEvasion * 0.10;
            }
            catch { }

            try
            {
                var stats = item.Stats;
                if (stats != null)
                {
                    foreach (var kvp in stats)
                    {
                        string kName = kvp.Key.ToString();
                        int val = kvp.Value;
                        if (val <= 0) continue;

                        double normVal = NormalizeStatValue(kName, val);

                        if (kName.Contains("AllSpell", StringComparison.OrdinalIgnoreCase) ||
                            kName.Contains("ChaosSpell", StringComparison.OrdinalIgnoreCase) ||
                            kName.Contains("MinionSkill", StringComparison.OrdinalIgnoreCase) ||
                            kName.Contains("GemLevel", StringComparison.OrdinalIgnoreCase))
                        {
                            score += normVal * 45.0; // +Level of Spell/Minion skills is massive in PoE2
                        }
                        else if (kName.Contains("AlliesInPresenceDamage", StringComparison.OrdinalIgnoreCase) ||
                                 kName.Contains("PresenceDamage", StringComparison.OrdinalIgnoreCase))
                        {
                            score += normVal * 2.5; // e.g. 27% increased damage -> +67.5 score
                        }
                        else if (kName.Contains("AlliesInPresenceLifeRegeneration", StringComparison.OrdinalIgnoreCase) ||
                                 kName.Contains("PresenceLifeRegeneration", StringComparison.OrdinalIgnoreCase))
                        {
                            score += normVal * 15.0; // engine val normalized via / 60.0 (85 / 60 = 1.41/sec -> +21.2 score)
                        }
                        else if (kName.Contains("Minion", StringComparison.OrdinalIgnoreCase) ||
                                 kName.Contains("Allies", StringComparison.OrdinalIgnoreCase))
                        {
                            score += normVal * 1.5;
                        }
                        else if (kName.Contains("Spirit", StringComparison.OrdinalIgnoreCase))
                        {
                            score += normVal * 4.5;
                        }
                        else if (kName.Contains("MovementVelocity", StringComparison.OrdinalIgnoreCase) ||
                                 kName.Contains("MovementSpeed", StringComparison.OrdinalIgnoreCase) ||
                                 kName.Contains("MoveSpeed", StringComparison.OrdinalIgnoreCase))
                        {
                            score += normVal * 3.5;
                        }
                        else if (kName.Contains("Resistance", StringComparison.OrdinalIgnoreCase) ||
                                 kName.Contains("Resist", StringComparison.OrdinalIgnoreCase))
                        {
                            score += normVal * 2.5;
                        }
                        else if (kName.Contains("EnergyShield", StringComparison.OrdinalIgnoreCase))
                        {
                            score += normVal * 1.8;
                        }
                        else if (kName.Contains("MaximumLife", StringComparison.OrdinalIgnoreCase) ||
                                 kName.Contains("BaseLife", StringComparison.OrdinalIgnoreCase))
                        {
                            score += normVal * 1.4;
                        }
                        else if (kName.Contains("SpellDamage", StringComparison.OrdinalIgnoreCase) ||
                                 kName.Contains("ChaosDamage", StringComparison.OrdinalIgnoreCase) ||
                                 kName.Contains("CastSpeed", StringComparison.OrdinalIgnoreCase) ||
                                 kName.Contains("Critical", StringComparison.OrdinalIgnoreCase))
                        {
                            score += normVal * 1.5;
                        }
                        else if (kName.Contains("Intelligence", StringComparison.OrdinalIgnoreCase))
                        {
                            score += normVal * 1.2;
                        }
                        else if (kName.Contains("Strength", StringComparison.OrdinalIgnoreCase) ||
                                 kName.Contains("Dexterity", StringComparison.OrdinalIgnoreCase) ||
                                 kName.Contains("MaximumMana", StringComparison.OrdinalIgnoreCase))
                        {
                            score += normVal * 0.8;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.DebugFormat("[Poe2LootTriageEngine] Error scoring item '{0}': {1}", item.Name, ex.Message);
            }

            return score;
        }

        /// <summary>
        /// Computes an item's net Spirit contribution, taking into account the inherent base +100 Spirit
        /// granted by PoE2 Sceptres if not already explicitly indexed in item.Stats.
        /// </summary>
        public static int GetItemSpiritContribution(Item item)
        {
            if (item == null || !item.IsValid) return 0;
            int spirit = GetStatSumMatching(item, "Spirit");
            bool isSceptre = (item.Class != null && item.Class.Contains("Sceptre", StringComparison.OrdinalIgnoreCase)) ||
                             (item.Name != null && item.Name.Contains("Sceptre", StringComparison.OrdinalIgnoreCase));
            if (isSceptre && spirit < 100)
            {
                spirit += 100;
            }
            return spirit;
        }

        private static readonly Stopwatch _giantsBloodCacheSw = new Stopwatch();
        private static bool _cachedGiantsBlood;

        /// <summary>
        /// Checks whether the character has allocated the 'Giant's Blood' keystone, which triples attribute requirements on martial weapons.
        /// Guarded by a 60s cache + ServerData passive API circuit-breaker to avoid 5-16s stalls in DPB2 0.4.6.1.
        /// </summary>
        public static bool IsGiantsBloodAllocated()
        {
            if (_giantsBloodCacheSw.IsRunning && _giantsBloodCacheSw.ElapsedMilliseconds < 60000)
                return _cachedGiantsBlood;

            if (AutoAllocatePassivesTask.IsPassiveApiCircuitOpen())
                return _cachedGiantsBlood;

            bool result = false;
            try
            {
                var sw = Stopwatch.StartNew();
                bool has = LokiPoe.InstanceInfo.HasPassive("Giant's Blood");
                if (sw.ElapsedMilliseconds > 500)
                {
                    AutoAllocatePassivesTask.TripPassiveApiCircuitBreaker($"HasPassive took {sw.ElapsedMilliseconds}ms");
                    _cachedGiantsBlood = has;
                    _giantsBloodCacheSw.Restart();
                    return has;
                }

                if (has || LokiPoe.InstanceInfo.HasPassive("GiantsBlood"))
                {
                    _cachedGiantsBlood = true;
                    _giantsBloodCacheSw.Restart();
                    return true;
                }

                sw.Restart();
                var passives = LokiPoe.InstanceInfo.PassiveSkills;
                if (sw.ElapsedMilliseconds > 500)
                    AutoAllocatePassivesTask.TripPassiveApiCircuitBreaker($"PassiveSkills took {sw.ElapsedMilliseconds}ms");

                if (passives != null)
                {
                    foreach (var p in passives)
                    {
                        if (p != null)
                        {
                            string pName = p.Name ?? string.Empty;
                            string pId = p.Id ?? string.Empty;
                            if (pName.IndexOf("Giant's Blood", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                pName.IndexOf("GiantsBlood", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                pId.IndexOf("Giant's Blood", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                pId.IndexOf("GiantsBlood", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                result = true;
                                break;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                AutoAllocatePassivesTask.TripPassiveApiCircuitBreaker($"IsGiantsBloodAllocated {ex.GetType().Name.Replace("Exception", "Err")}");
            }

            _cachedGiantsBlood = result;
            _giantsBloodCacheSw.Restart();
            return result;
        }

        /// <summary>
        /// Checks if an item is a Martial Weapon (Bows, Crossbows, Swords, Axes, Maces, Flails, Spears, Quarterstaves, Daggers, Claws).
        /// Excludes caster weapons (Wands, Sceptres, Staves) and armor/accessories/shields.
        /// </summary>
        public static bool IsMartialWeapon(Item item)
        {
            if (item == null || !item.IsValid) return false;
            string cls = item.Class ?? string.Empty;
            if (string.IsNullOrEmpty(cls)) return false;

            // Quarterstaff is martial, must be evaluated before caster Staff exclusion
            if (cls.Contains("Quarterstaff", StringComparison.OrdinalIgnoreCase))
                return true;

            if (cls.Contains("Wand", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Sceptre", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Staff", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Focus", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Shield", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Targe", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Armour", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Armor", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Helmet", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Boot", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Glove", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Belt", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Ring", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Amulet", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return cls.Contains("Bow", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Crossbow", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Sword", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Axe", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Mace", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Flail", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Spear", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Quarterstaff", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Dagger", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Claw", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Retrieves all currently equipped items across player equipment slots.
        /// </summary>
        public static List<Item> GetEquippedGearItems(Item excludeItem = null)
        {
            var list = new List<Item>();
            try
            {
                var controls = new[]
                {
                    LokiPoe.InGameState.InventoryUi.InventoryControl_Head,
                    LokiPoe.InGameState.InventoryUi.InventoryControl_Chest,
                    LokiPoe.InGameState.InventoryUi.InventoryControl_Gloves,
                    LokiPoe.InGameState.InventoryUi.InventoryControl_Boots,
                    LokiPoe.InGameState.InventoryUi.InventoryControl_Belt,
                    LokiPoe.InGameState.InventoryUi.InventoryControl_Neck,
                    LokiPoe.InGameState.InventoryUi.InventoryControl_LeftRing,
                    LokiPoe.InGameState.InventoryUi.InventoryControl_RightRing,
                    LokiPoe.InGameState.InventoryUi.InventoryControl_PrimaryMainHand,
                    LokiPoe.InGameState.InventoryUi.InventoryControl_PrimaryOffHand
                };

                foreach (var ctrl in controls)
                {
                    var itm = ctrl?.Inventory?.Items?.FirstOrDefault();
                    if (itm != null && itm.IsValid && (excludeItem == null || itm.LocalId != excludeItem.LocalId))
                    {
                        list.Add(itm);
                    }
                }
            }
            catch { }
            return list;
        }

        /// <summary>
        /// Computes elemental resistance contributions (Fire, Cold, Lightning) for a single item.
        /// </summary>
        public static (int Fire, int Cold, int Lightning) GetItemElementalResistances(Item item)
        {
            if (item == null || !item.IsValid) return (0, 0, 0);
            int fire = 0, cold = 0, lightning = 0;
            try
            {
                var stats = item.Stats;
                if (stats != null)
                {
                    foreach (var kvp in stats)
                    {
                        if (kvp.Value <= 0) continue;
                        string k = kvp.Key.ToString();
                        int v = kvp.Value;

                        // All elemental resistances
                        if (k.Contains("AllElementalResistance", StringComparison.OrdinalIgnoreCase) ||
                            k.Contains("AllResistances", StringComparison.OrdinalIgnoreCase) ||
                            k.Contains("BaseElementalResistances", StringComparison.OrdinalIgnoreCase) ||
                            k.Contains("ResistAllElements", StringComparison.OrdinalIgnoreCase))
                        {
                            fire += v;
                            cold += v;
                            lightning += v;
                        }
                        else
                        {
                            bool isFire = k.Contains("FireResistance", StringComparison.OrdinalIgnoreCase) ||
                                          k.Contains("FireDamageResistance", StringComparison.OrdinalIgnoreCase);
                            bool isCold = k.Contains("ColdResistance", StringComparison.OrdinalIgnoreCase) ||
                                          k.Contains("ColdDamageResistance", StringComparison.OrdinalIgnoreCase);
                            bool isLight = k.Contains("LightningResistance", StringComparison.OrdinalIgnoreCase) ||
                                           k.Contains("LightningDamageResistance", StringComparison.OrdinalIgnoreCase);

                            if (k.Contains("FireAndCold", StringComparison.OrdinalIgnoreCase))
                            {
                                fire += v;
                                cold += v;
                            }
                            else if (k.Contains("FireAndLightning", StringComparison.OrdinalIgnoreCase))
                            {
                                fire += v;
                                lightning += v;
                            }
                            else if (k.Contains("ColdAndLightning", StringComparison.OrdinalIgnoreCase))
                            {
                                cold += v;
                                lightning += v;
                            }
                            else
                            {
                                if (isFire) fire += v;
                                if (isCold) cold += v;
                                if (isLight) lightning += v;
                            }
                        }
                    }
                }
            }
            catch { }
            return (fire, cold, lightning);
        }

        /// <summary>
        /// Returns total Fire, Cold, and Lightning resistances across all equipped gear items.
        /// </summary>
        public static (int Fire, int Cold, int Lightning) GetTotalEquippedElementalResistances(Item excludeItem = null)
        {
            int totFire = 0, totCold = 0, totLight = 0;
            var equippedItems = GetEquippedGearItems(excludeItem);
            foreach (var itm in equippedItems)
            {
                var (f, c, l) = GetItemElementalResistances(itm);
                totFire += f;
                totCold += c;
                totLight += l;
            }
            return (totFire, totCold, totLight);
        }

        /// <summary>
        /// Area-Level Elemental Resistance Penalty in PoE2 (/us/Waystones#LevelResistPenalty):
        /// - Level 1–15: 0%
        /// - Level 16–32: -10%
        /// - Level 33–44: -20%
        /// - Level 45–53: -30%
        /// - Level 54–59: -40%
        /// - Level 60–64: -50%
        /// - Level 65+: -60%
        /// </summary>
        public static int GetCombatZoneResistancePenalty(int level)
        {
            if (level >= 65) return 60;
            if (level >= 60) return 50;
            if (level >= 54) return 40;
            if (level >= 45) return 30;
            if (level >= 33) return 20;
            if (level >= 16) return 10;
            return 0;
        }

        public static bool IsCharmItem(Item item)
        {
            if (item == null || !item.IsValid)
                return false;

            string cls = string.Empty;
            string name = string.Empty;
            try { cls = item.Class ?? string.Empty; } catch { }
            try { name = item.FullName ?? item.Name ?? string.Empty; } catch { }

            return cls.Contains("UtilityFlask", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Charm", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Charm", StringComparison.OrdinalIgnoreCase);
        }

        public static bool ShouldPickUpCharmUpgrade(
            string charmName,
            int charmReqLevel,
            Rarity charmRarity,
            int playerLevel,
            IReadOnlyDictionary<int, (int LocalId, string Name, int RequiredLevel, Rarity Rarity)> equippedCharmsBySlot,
            int unlockedCharmCapacity)
        {
            if (charmReqLevel > Math.Max(1, playerLevel))
                return false;

            int cap = Math.Clamp(unlockedCharmCapacity, 1, AutoIdentifyAndEquipTask.MaxCharmSlots);
            if (equippedCharmsBySlot == null || equippedCharmsBySlot.Count < cap)
                return true;

            var plan = AutoIdentifyAndEquipTask.SelectCharmTargetSlot(
                charmName ?? string.Empty,
                charmReqLevel,
                charmRarity,
                candidateFitsRequirements: true,
                equippedCharmsBySlot,
                cap);
            return plan != null && plan.ShouldEquip;
        }

        public static bool ShouldPickUpCharmUpgrade(Item charmItem)
        {
            if (!IsCharmItem(charmItem))
                return false;

            int playerLevel = 1;
            try { if (LokiPoe.Me != null) playerLevel = LokiPoe.Me.Level; } catch { }

            var equippedBySlot = AutoIdentifyAndEquipTask.GetEquippedCharmsBySlotIndex();
            int capacity = AutoIdentifyAndEquipTask.GetUnlockedCharmSlotCapacity();
            string name = string.Empty;
            try { name = charmItem.FullName ?? charmItem.Name ?? string.Empty; } catch { }

            return ShouldPickUpCharmUpgrade(
                name,
                charmItem.RequiredLevel,
                charmItem.Rarity,
                playerLevel,
                equippedBySlot,
                capacity);
        }

        public static bool IsAtzirisDisdainItem(string name, string fullName = null)
        {
            return (!string.IsNullOrWhiteSpace(name) && name.Contains("Atziri's Disdain", StringComparison.OrdinalIgnoreCase)) ||
                   (!string.IsNullOrWhiteSpace(fullName) && fullName.Contains("Atziri's Disdain", StringComparison.OrdinalIgnoreCase));
        }

        public static bool IsAtzirisDisdainEquipAllowed(string itemName, string itemFullName, bool eternalLifeAllocated)
        {
            if (!IsAtzirisDisdainItem(itemName, itemFullName))
                return true;

            return eternalLifeAllocated;
        }

        public static bool IsAtzirisDisdainEquipAllowed(Item item, bool? eternalLifeOverride = null)
        {
            if (item == null || !item.IsValid)
                return false;

            string name = string.Empty;
            string fullName = string.Empty;
            try { name = item.Name ?? string.Empty; } catch { }
            try { fullName = item.FullName ?? string.Empty; } catch { }

            bool isAtziri = IsAtzirisDisdainItem(name, fullName);
            if (!isAtziri && item.Rarity == Rarity.Unique)
            {
                try
                {
                    var artMatch = ResolveUniqueByRenderArt(item);
                    if (artMatch != null && IsAtzirisDisdainItem(artMatch.Name, null))
                        isAtziri = true;
                }
                catch { }
            }

            if (!isAtziri)
                return true;

            bool hasEternalLife = eternalLifeOverride ?? AutoAllocatePassivesTask.IsEternalLifeAllocated();
            return hasEternalLife;
        }

        /// <summary>
        /// Evaluates whether swapping 'equipped -> candidate' is a valid upgrade while enforcing:
        /// (a) Atziri's Disdain Eternal Life gate,
        /// (b) Str/Dex/Int Attribute Floor (with Giant's Blood 3x martial scaling & whole-gear preservation),
        /// (c) PoE2 Spirit Reservation Budget (PostSwapSpirit >= Spirit.Reserved, accounting for Sceptre +100 base Spirit),
        /// (d) 75% Elemental Resistance Cap Floor evaluated against individual elements (Fire, Cold, Lightning) and combat zone area penalty, and
        /// (e) Active BuildProfileStage SlotMinGates (rejecting downgrades below stage gates while allowing upgrades from non-compliant items).
        /// </summary>
        public static UpgradeCheckResult EvaluateUpgradeWithConstraints(Item candidate, Item equipped, string slotName)
        {
            return EvaluateUpgradeWithConstraints(candidate, equipped, slotName, null, null);
        }

        public static UpgradeCheckResult EvaluateUpgradeWithConstraints(
            Item candidate,
            Item equipped,
            string slotName,
            bool? eternalLifeAllocatedOverride,
            BuildProfileStage stageOverride = null)
        {
            var res = new UpgradeCheckResult
            {
                PassedAttributeFloor = true,
                PassedSpiritConstraint = true,
                PassedResistanceCapFloor = true
            };

            if (candidate == null || !candidate.IsValid || !candidate.IsIdentified || !candidate.FitsEquipRequirements)
            {
                res.Summary = "Candidate is unidentified or does not meet equip requirements.";
                return res;
            }

            if (!IsAtzirisDisdainEquipAllowed(candidate, eternalLifeAllocatedOverride))
            {
                res.Summary = $"Blocked equip/swap: 'Atziri's Disdain' in {slotName} requires Lich Ascendancy 'Eternal Life' to prevent 1 HP ES-bypass deaths.";
                return res;
            }

            if (string.Equals(slotName, "PrimaryOffHand", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var mainHand = LokiPoe.InGameState.InventoryUi.InventoryControl_PrimaryMainHand?.Inventory?.Items?.FirstOrDefault();
                    if (mainHand != null && mainHand.IsValid && IsOffHandBlockedByTwoHandedMainHand(mainHand.Class, candidate.Class))
                    {
                        res.Summary = $"Blocked PrimaryOffHand '{candidate.Name}' ({candidate.Class}): PrimaryMainHand holds two-handed '{mainHand.Name}' ({mainHand.Class}).";
                        return res;
                    }
                }
                catch { }
            }

            res.CandidateScore = ComputeWitchWeightedScore(candidate);
            res.EquippedScore = equipped != null && equipped.IsValid ? ComputeWitchWeightedScore(equipped) : 0.0;

            if (equipped == null || !equipped.IsValid)
            {
                res.IsValidUpgrade = true;
                res.Summary = $"Empty {slotName} slot -> Equipping '{candidate.Name}' (Score={res.CandidateScore:F1}).";
                return res;
            }

            // Never unequip an equipped build TargetUnique (e.g. Atziri's Disdain, Snakepit, Headhunter)
            // or any equipped Unique gear for a non-Unique Magic/Rare item.
            if (equipped.Rarity == Rarity.Unique)
            {
                bool isProtectedTarget = Poe2BuildProfileEngine.IsTargetUnique(
                    equipped.Name, ForbiddenRitesSettings.Instance);
                if (isProtectedTarget && !string.Equals(candidate.Name, equipped.Name, StringComparison.OrdinalIgnoreCase))
                {
                    res.Summary = $"Protected build TargetUnique '{equipped.Name}' equipped in {slotName} — refusing swap to '{candidate.Name}'.";
                    return res;
                }
                if (candidate.Rarity != Rarity.Unique)
                {
                    res.Summary = $"Equipped Unique '{equipped.Name}' in {slotName} is protected against non-Unique '{candidate.Name}'.";
                    return res;
                }
            }

            // PrimaryMainHand must match the active profile's primary weapon archetype
            // (PreferredWeaponClasses from active stage when configured, or legacy Wand fallback).
            if (slotName == "PrimaryMainHand")
            {
                BuildProfileStage activeWeaponStage = stageOverride;
                if (activeWeaponStage == null)
                {
                    try { activeWeaponStage = Poe2BuildProfileEngine.GetActiveStage(ForbiddenRitesSettings.Instance); } catch { }
                }

                if (ShouldForcePreferredWeaponReplacement(candidate.Class, equipped.Class, activeWeaponStage))
                {
                    res.IsValidUpgrade = true;
                    res.Summary = $"Equipping profile weapon '{candidate.Name}' into PrimaryMainHand (replacing '{equipped.Name}').";
                    return res;
                }
            }

            // 1. Check PoE2 Spirit Reservation Constraint (PostSwapSpirit >= Spirit.Reserved)
            // Inherent base +100 Spirit granted by PoE2 Sceptres is preserved
            try
            {
                if (LokiPoe.Me != null)
                {
                    int equippedSpirit = GetItemSpiritContribution(equipped);
                    int candidateSpirit = GetItemSpiritContribution(candidate);
                    var meSpirit = LokiPoe.Me.Spirit;
                    int postSwapSpirit = meSpirit.Total - equippedSpirit + candidateSpirit;
                    if (postSwapSpirit < meSpirit.Reserved)
                    {
                        res.PassedSpiritConstraint = false;
                        res.Summary = $"Blocked swap: PostSwapSpirit ({postSwapSpirit}) < Reserved ({meSpirit.Reserved}).";
                        return res;
                    }
                }
            }
            catch { }

            // 2. Check Attribute Requirement Floor (Candidate & Whole-Gear Attribute Preservation with Giant's Blood 3x)
            try
            {
                var pComp = LokiPoe.Me?.Components?.PlayerComponent;
                if (pComp != null)
                {
                    bool isGiantsBlood = IsGiantsBloodAllocated();

                    int strDelta = GetStatSumMatching(candidate, "Strength") - GetStatSumMatching(equipped, "Strength");
                    int dexDelta = GetStatSumMatching(candidate, "Dexterity") - GetStatSumMatching(equipped, "Dexterity");
                    int intDelta = GetStatSumMatching(candidate, "Intelligence") - GetStatSumMatching(equipped, "Intelligence");

                    int postSwapStr = pComp.Strength + strDelta;
                    int postSwapDex = pComp.Dexterity + dexDelta;
                    int postSwapInt = pComp.Intelligence + intDelta;

                    // 2a. Candidate Requirements (Scaled 3x if Giant's Blood on Martial Weapon)
                    int candReqStr = candidate.RequiredStr;
                    int candReqDex = candidate.RequiredDex;
                    int candReqInt = candidate.RequiredInt;
                    if (isGiantsBlood && IsMartialWeapon(candidate))
                    {
                        candReqStr *= 3;
                        candReqDex *= 3;
                        candReqInt *= 3;
                    }

                    if ((strDelta < 0 && candReqStr > 0 && postSwapStr < candReqStr) ||
                        (dexDelta < 0 && candReqDex > 0 && postSwapDex < candReqDex) ||
                        (intDelta < 0 && candReqInt > 0 && postSwapInt < candReqInt) ||
                        (postSwapStr < candReqStr) ||
                        (postSwapDex < candReqDex) ||
                        (postSwapInt < candReqInt))
                    {
                        res.PassedAttributeFloor = false;
                        res.Summary = $"Blocked swap: Post-swap attributes (Str:{postSwapStr}, Dex:{postSwapDex}, Int:{postSwapInt}) fail candidate requirement (Req: {candReqStr}/{candReqDex}/{candReqInt}{(isGiantsBlood && IsMartialWeapon(candidate) ? " [3x Giant's Blood]" : "")}).";
                        return res;
                    }

                    // 2b. Whole-Gear Attribute Preservation: Check all other currently equipped gear items
                    var otherEquipped = GetEquippedGearItems(equipped);
                    foreach (var other in otherEquipped)
                    {
                        int otherReqStr = other.RequiredStr;
                        int otherReqDex = other.RequiredDex;
                        int otherReqInt = other.RequiredInt;
                        if (isGiantsBlood && IsMartialWeapon(other))
                        {
                            otherReqStr *= 3;
                            otherReqDex *= 3;
                            otherReqInt *= 3;
                        }

                        if (postSwapStr < otherReqStr || postSwapDex < otherReqDex || postSwapInt < otherReqInt)
                        {
                            res.PassedAttributeFloor = false;
                            res.Summary = $"Blocked swap: Post-swap attributes (Str:{postSwapStr}, Dex:{postSwapDex}, Int:{postSwapInt}) violate requirements of equipped '{other.Name}' (Req: {otherReqStr}/{otherReqDex}/{otherReqInt}).";
                            return res;
                        }
                    }
                }
            }
            catch { }

            // 3. Combat Zone Resistance Cap Floor & Individual Elemental Evaluations (Fire, Cold, Lightning)
            double resistPenalty = 0.0;
            try
            {
                int charLevel = 1;
                try { charLevel = LokiPoe.Me != null ? LokiPoe.Me.Level : 1; } catch { }

                int combatLevel = charLevel;
                try
                {
                    if (LokiPoe.CurrentWorldArea != null && !LokiPoe.CurrentWorldArea.IsTown)
                    {
                        combatLevel = Math.Max(charLevel, LokiPoe.CurrentWorldArea.MonsterLevel);
                    }
                }
                catch { }

                int zonePenalty = GetCombatZoneResistancePenalty(combatLevel);

                var (eqFire, eqCold, eqLight) = GetItemElementalResistances(equipped);
                var (candFire, candCold, candLight) = GetItemElementalResistances(candidate);

                int fireLoss = eqFire - candFire;
                int coldLoss = eqCold - candCold;
                int lightLoss = eqLight - candLight;

                // Resistance Cap Floor: Use GetItemElementalResistances (which triples ResistAllElements)
                // so +All Elemental Resistance is properly accounted for in aggregateLoss and 75% cap checks.
                int eqRes = eqFire + eqCold + eqLight;
                int candRes = candFire + candCold + candLight;
                int aggregateLoss = eqRes - candRes;

                var (totFire, totCold, totLight) = (0, 0, 0);
                try { (totFire, totCold, totLight) = GetTotalEquippedElementalResistances(equipped); } catch { }

                int preFire = (totFire + eqFire) - zonePenalty;
                int preCold = (totCold + eqCold) - zonePenalty;
                int preLight = (totLight + eqLight) - zonePenalty;

                int postFire = (totFire + candFire) - zonePenalty;
                int postCold = (totCold + candCold) - zonePenalty;
                int postLight = (totLight + candLight) - zonePenalty;

                if (LokiPoe.Me != null && combatLevel >= 20)
                {
                    if (aggregateLoss >= 30)
                    {
                        res.PassedResistanceCapFloor = false;
                        res.Summary = $"Blocked swap: Resistance loss ({aggregateLoss}%) violates elemental resistance cap floor.";
                        return res;
                    }

                    // Individual elemental resistance floor check:
                    // Enforce strict 75% combat-zone cap floor when previously capped (>= 75%),
                    // and block severe (>= 15%) drops below 60% during mid-game progression.
                    if ((fireLoss > 0 && preFire >= 75 && postFire < 75) ||
                        (fireLoss >= 15 && preFire >= 60 && postFire < 60))
                    {
                        res.PassedResistanceCapFloor = false;
                        res.Summary = $"Blocked swap: Fire resistance drops ({fireLoss}% loss to {postFire}% with -{zonePenalty}% penalty) violating 75% cap floor.";
                        return res;
                    }
                    if ((coldLoss > 0 && preCold >= 75 && postCold < 75) ||
                        (coldLoss >= 15 && preCold >= 60 && postCold < 60))
                    {
                        res.PassedResistanceCapFloor = false;
                        res.Summary = $"Blocked swap: Cold resistance drops ({coldLoss}% loss to {postCold}% with -{zonePenalty}% penalty) violating 75% cap floor.";
                        return res;
                    }
                    if ((lightLoss > 0 && preLight >= 75 && postLight < 75) ||
                        (lightLoss >= 15 && preLight >= 60 && postLight < 60))
                    {
                        res.PassedResistanceCapFloor = false;
                        res.Summary = $"Blocked swap: Lightning resistance drops ({lightLoss}% loss to {postLight}% with -{zonePenalty}% penalty) violating 75% cap floor.";
                        return res;
                    }
                }

                if (candRes < eqRes)
                {
                    resistPenalty = aggregateLoss * 2.5; // High piecewise penalty per % resistance lost
                }

                // Additional piecewise penalty for sub-cap combat resistances
                double deficit = 0.0;
                if (postFire < 75) deficit += (75 - postFire);
                if (postCold < 75) deficit += (75 - postCold);
                if (postLight < 75) deficit += (75 - postLight);
                resistPenalty += deficit * 0.5;
            }
            catch { }

            var activeStage = stageOverride ?? Poe2BuildProfileEngine.GetActiveStage(ForbiddenRitesSettings.Instance);
            bool gateAllowed = Poe2BuildProfileEngine.IsSlotMinGateImprovementOrEqual(
                candidate,
                equipped,
                slotName,
                activeStage,
                out bool candPassesGates,
                out bool eqPassesGates,
                out string gateFailReason);

            if (!gateAllowed)
            {
                res.IsValidUpgrade = false;
                res.Summary = $"Blocked swap for {slotName}: '{candidate.Name}' fails stage '{activeStage?.StageName}' SlotMinGates ({gateFailReason}).";
                return res;
            }

            double adjustedCandidateScore = res.CandidateScore - resistPenalty;
            if (!eqPassesGates && candPassesGates)
            {
                res.IsValidUpgrade = true;
                res.Summary = $"Gate-compliant upgrade for {slotName} ({activeStage?.StageName}): '{candidate.Name}' ({adjustedCandidateScore:F1}) replaces gate-failing '{equipped.Name}' ({res.EquippedScore:F1}).";
            }
            else if (adjustedCandidateScore > res.EquippedScore + 3.0)
            {
                res.IsValidUpgrade = true;
                res.Summary = $"Upgrade for {slotName}: '{candidate.Name}' ({adjustedCandidateScore:F1}) > '{equipped.Name}' ({res.EquippedScore:F1}).";
            }
            else
            {
                res.Summary = $"Not an upgrade for {slotName}: '{candidate.Name}' ({adjustedCandidateScore:F1}) <= '{equipped.Name}' ({res.EquippedScore:F1}).";
            }

            return res;
        }

        public static int GetStatSumMatching(Item item, string keyword)
        {
            if (item == null || !item.IsValid)
                return 0;

            int sum = 0;
            try
            {
                var stats = item.Stats;
                if (stats != null)
                {
                    foreach (var kvp in stats)
                    {
                        if (kvp.Value > 0 && kvp.Key.ToString().Contains(keyword, StringComparison.OrdinalIgnoreCase))
                            sum += kvp.Value;
                    }
                }
            }
            catch { }
            return sum;
        }

        /// <summary>
        /// Classifies any item currently in the player's Main Inventory so AutoIdentifyAndEquipTask knows
        /// whether to keep it, salvage it, or disenchant/drop/sell it as trash.
        /// </summary>
        public static ItemTriageDisposition ClassifyBackpackItem(Item item, ForbiddenRitesSettings settings)
        {
            if (item == null || !item.IsValid)
                return ItemTriageDisposition.DisenchantOrVendorTrash;

            string name = item.FullName ?? item.Name ?? string.Empty;
            string cls = item.Class ?? string.Empty;
            string meta = item.Metadata ?? string.Empty;

            // 1. Always preserve Currency, Scrolls, Quest items, Gems, Socketables, Waystones, Tablets, Flasks, Charms, Jewels, & Special Keys/Wombgifts
            if (cls.Contains("Currency", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Quest", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("Quest", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Scroll", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Uncut", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Gem", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Socketable", StringComparison.OrdinalIgnoreCase) ||
                IsSocketableOrRuneItem(name, cls, meta) ||
                cls.Contains("Map", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("TowerAugment", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Waystone", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Tablet", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Ultimatum", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Djinn Barya", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Flask", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Charm", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Jewel", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Relic", StringComparison.OrdinalIgnoreCase) ||
                IsHighValueSpecialDrop(name, cls, meta))
            {
                return ItemTriageDisposition.KeepCurrencyOrQuest;
            }

            // 1b. Always preserve the 31 Exotic Crafting Bases (any rarity) & 4 Normal Chance Bases as KeepValuableGearOrUnique
            if (IsExoticOrChanceBase(item))
            {
                return ItemTriageDisposition.KeepValuableGearOrUnique;
            }

            GetLiveDynamicMinKeepThreshold(settings, out double minExaltFloor, out double minWeightedScore, out _);

            // 2. Uniques: Check StashUnid protection first, then RenderArt price + Witch-build synergy score
            if (item.Rarity == Rarity.Unique)
            {
                if (IsStashUnidUnique(item))
                    return ItemTriageDisposition.KeepValuableGearOrUnique;

                var match = ResolveUniqueByRenderArt(item);
                if (match == null || match.CurrentPriceEx >= minExaltFloor)
                    return ItemTriageDisposition.KeepValuableGearOrUnique;

                if (item.IsIdentified && ComputeWitchWeightedScore(item) >= minWeightedScore)
                    return ItemTriageDisposition.KeepValuableGearOrUnique;

                return ItemTriageDisposition.DisenchantOrVendorTrash;
            }

            // 3. Salvage Bench items (only retain high-iLvl Witch-relevant socket/quality items; sell low-iLvl/off-class for Gold)
            if ((item.SocketCount > 0 || item.Quality >= 10) &&
                (item.ItemLevel >= 65 || (LokiPoe.Me?.Level ?? 1) < 65) &&
                IsWitchEquipCandidate(item))
                return ItemTriageDisposition.SalvageForSocketsOrQuality;

            // 4. Off-class martial weapons with 0 sockets and <10% quality are trash UNLESS Gold-gated cross-build ID allows checking them
            int playerLevel = 1;
            uint playerGold = 0;
            try { if (LokiPoe.IsInGame && LokiPoe.Me != null) playerLevel = LokiPoe.Me.Level; } catch { }
            try { if (LokiPoe.IsInGame) playerGold = LokiPoe.InstanceInfo.PlayerGolds; } catch { }

            if (IsOffClassMartialWeapon(item))
            {
                if (!item.IsIdentified && IsCrossBuildIdentifyCandidate(item, playerLevel, playerGold))
                    return ItemTriageDisposition.UnidentifiedCandidate;
                if (!item.IsIdentified)
                    return ItemTriageDisposition.DisenchantOrVendorTrash;
            }

            // 5. Unidentified Witch gear waiting for a Scroll of Wisdom vs Gold-Gated Cross-Build Rares vs 6x Gold Trash
            if (!item.IsIdentified)
            {
                // Class-relevant Witch gear: keep for identification
                if (IsWitchEquipCandidate(item))
                {
                    var pComp = LokiPoe.Me?.Components?.PlayerComponent;
                    int pStr = pComp?.Strength ?? 0;
                    int pDex = pComp?.Dexterity ?? 0;
                    int pInt = pComp?.Intelligence ?? 0;

                    // If it requires off-attributes the active profile lacks, check Gold-gated cross-build ID before 6x unID Gold!
                    if (!IsUnidentifiedArmourAttributeCompatible(item) ||
                        item.RequiredStr > pStr || item.RequiredDex > pDex || item.RequiredInt > pInt)
                    {
                        if (IsCrossBuildIdentifyCandidate(item, playerLevel, playerGold))
                            return ItemTriageDisposition.UnidentifiedCandidate;
                        return ItemTriageDisposition.DisenchantOrVendorTrash;
                    }

                    return ItemTriageDisposition.UnidentifiedCandidate;
                }

                // Off-archetype unidentified rare: Gold-gated cross-build free ID at Doryani when rich, else preserve 6x gold multiplier!
                if (IsCrossBuildIdentifyCandidate(item, playerLevel, playerGold))
                    return ItemTriageDisposition.UnidentifiedCandidate;

                return ItemTriageDisposition.DisenchantOrVendorTrash;
            }

            // 6. Identified gear: Keep if cross-build meta value >= dynamic floor (3 Ex < Lv80, 10 Ex >= Lv80), high Witch score, or CraftableCandidate
            double metaEx = Poe2AutoCraftingEngine.EvaluateProfitStopMetaValueEx(item, settings, out _);
            double dynamicSaleFloor = Poe2AutoCraftingEngine.GetDynamicMinSaleFloorEx(playerLevel, settings);
            if (metaEx >= dynamicSaleFloor)
                return ItemTriageDisposition.KeepValuableGearOrUnique;

            double score = ComputeWitchWeightedScore(item);
            if (playerLevel >= 65)
            {
                int minKeeperIlvl = playerLevel >= 80 ? 78 : Math.Max(62, playerLevel - 5);
                if (IsWitchEquipCandidate(item) &&
                    item.ItemLevel >= minKeeperIlvl &&
                    score >= minWeightedScore)
                {
                    return ItemTriageDisposition.KeepValuableGearOrUnique;
                }
            }
            else if (score >= minWeightedScore)
            {
                return ItemTriageDisposition.KeepValuableGearOrUnique;
            }

            if (Poe2AutoCraftingEngine.IsWorthKeepingForCraft(item, settings))
                return ItemTriageDisposition.CraftableCandidate;

            return ItemTriageDisposition.DisenchantOrVendorTrash;
        }

        /// <summary>
        /// Gold-gated cross-build Rare identification check:
        /// Returns true ONLY when PlayerGolds >= reserve (75k early maps Lv < 80, 150k high maps Lv >= 80),
        /// allowing high-potential off-class Rares to be identified for FREE at Doryani and evaluated for all classes.
        /// Below the Gold reserve, returns false to preserve PoE2's 6x unidentified Gold vendor multiplier.
        /// </summary>
        public static bool IsCrossBuildIdentifyCandidate(Item item, int playerLevel, uint playerGold)
        {
            if (item == null || !item.IsValid || item.IsIdentified || item.IsCorrupted || item.IsMirrored)
                return false;
            if (item.Rarity != Rarity.Rare)
                return false;

            uint goldReserve = playerLevel < 80 ? 75_000u : 150_000u;
            if (playerGold < goldReserve)
                return false;

            string cls = string.Empty;
            try { cls = item.Class ?? string.Empty; } catch { }
            if (string.IsNullOrEmpty(cls))
                return false;

            bool isJewel = cls.Contains("Jewel", StringComparison.OrdinalIgnoreCase);
            if (!isJewel && item.ItemLevel > 0 && item.ItemLevel < Math.Max(62, playerLevel - 5))
                return false;

            return isJewel ||
                   cls.Contains("Ring", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Amulet", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Belt", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Quiver", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Boots", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Wand", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Staff", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Sceptre", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Focus", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Bow", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Crossbow", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Quarterstaff", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Spear", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Mace", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Body Armour", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Helmet", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Gloves", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Shield", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Targe", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Returns true if an item sitting in the Quad DUMP stash tab is obsolete/junk for the player's current level
        /// and should be withdrawn and sold to Doryani for Gold.
        /// Preserves all currencies, gems, waystones, tablets, uniques, iLvl 75+ bases, and endgame jewels/relics.
        /// </summary>
        public static bool ShouldCleanDumpStashItem(Item item, int playerLevel)
        {
            if (item == null || !item.IsValid)
                return false;
            if (item.Rarity == Rarity.Unique)
                return false;

            string cls = string.Empty;
            try { cls = item.Class ?? string.Empty; } catch { }
            string name = item.FullName ?? item.Name ?? string.Empty;
            string meta = item.Metadata ?? string.Empty;

            if (cls.Contains("Currency", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Quest", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Gem", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Socketable", StringComparison.OrdinalIgnoreCase) ||
                IsSocketableOrRuneItem(name, cls, meta) ||
                cls.Contains("SoulCore", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Map", StringComparison.OrdinalIgnoreCase) ||
                TabletManager.IsTablet(item) ||
                name.Contains("Waystone", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Logbook", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Ultimatum", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Barya", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Breachstone", StringComparison.OrdinalIgnoreCase) ||
                IsHighValueSpecialDrop(name, cls, meta))
            {
                return false;
            }

            // Only preserve high-value meta trade items (>= 20 Ex) or iLvl 80+ chase crafting bases
            double dumpMetaEx = Poe2AutoCraftingEngine.EvaluateProfitStopMetaValueEx(item, null, out _);
            if (dumpMetaEx >= 20.0)
                return false;

            if (item.ItemLevel >= 80 && Poe2AutoCraftingEngine.IsHighIlvlChaseCraftingBase(item))
                return false;

            // Low-iLvl Magic Relics & Magic Jewels
            if (cls.Contains("Relic", StringComparison.OrdinalIgnoreCase))
                return item.Rarity <= Rarity.Magic && item.ItemLevel < 65;

            if (cls.Contains("Jewel", StringComparison.OrdinalIgnoreCase))
            {
                if (item.Rarity <= Rarity.Magic && item.ItemLevel < 75)
                    return true;
                return false;
            }

            // Non-Unique Talismans (Normal/Magic) are never Witch gear
            if (cls.Contains("Talisman", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Talisman", StringComparison.OrdinalIgnoreCase))
            {
                return item.Rarity <= Rarity.Magic || item.ItemLevel < 65;
            }

            // Level-scaled floor: clean obsolete campaign/low-tier gear as character levels up
            int minUsefulIlvl = Math.Max(60, playerLevel - 10);
            if (item.ItemLevel < minUsefulIlvl)
                return true;

            if (IsOffClassMartialWeapon(item))
                return true;

            double score = ComputeWitchWeightedScore(item);
            bool isEndgameDumpPolicy = (LokiPoe.Me?.Level ?? 1) >= 65;
            bool isBulkySixCell = Math.Max(1, item.Size.X) * Math.Max(1, item.Size.Y) >= 6;
            if (!IsWitchEquipCandidate(item) && score < (isEndgameDumpPolicy ? 650 : 155))
                return true;

            double minKeep = isEndgameDumpPolicy ? (isBulkySixCell ? 550 : 350) : 110;
            return score < minKeep;
        }

        /// <summary>
        /// ExiledBot2 v0.11.0b updated Endgame Atlas blacklist (avoiding multi-floor levers and broken transitions,
        /// while allowing Mire, Riverside, Blooming Field, Necropolis, Sandspit, and all Atlas-point Unique/Quest maps).
        /// </summary>
        private static readonly HashSet<string> IgnoredEndgameAtlasNodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Channel",
            "Clearfell",
            "Riverhold",
            "Digsite",
            "Gilded Shrine",
            "Seepage",
            "Slick",
            "Sun Temple",
            "Cliffside",
            "The Molten Vault",
            "Deserted",
            "Merchants' Campsite",
            "Fortress",
            "Grimhaven",
            "Vaal City",
            "Azmeri Ranges",
            "Confluence",
            "Ice Cave",
            "Mineshaft",
            "Penitentiary",
            "Sacred Reservoir",
            "Sinking Spire",
            "Frozen Falls",
            "Bastille",
            "Trial of the Sekhemas",
            "The Temple of Chaos",
            "Sprawling Jungle",
            "Pit",
            "Port",
            "Rupture",
            "Site Of The Chosen",
            "Vaal Ruins",
            "Ruins of Kingsmarch",
            "Sinkhole"
        };

        public static bool IsIgnoredEndgameAtlasNode(string nodeName)
        {
            if (string.IsNullOrWhiteSpace(nodeName))
                return false;
            return IgnoredEndgameAtlasNodes.Contains(nodeName.Trim());
        }

        /// <summary>
        /// Evaluates PoE2 Endgame Waystones using the devklex/MapModHelper, WaystoneCrafter, & ExiledBot2 v0.11.0b Maps/default.ipd criteria
        /// (Waystone Drop Chance, Pack Size, Item Rarity, Monster Rarity, and Witch-bricking affix detection).
        /// </summary>
        public static double EvaluateWaystoneScore(Item item, out bool hasBrickMod)
        {
            hasBrickMod = false;
            if (item == null || !item.IsValid)
                return 0.0;

            double score = item.ItemLevel * 1.5;
            try
            {
                var affixes = item.Affixes;
                if (affixes != null)
                {
                    foreach (var affix in affixes)
                    {
                        if (affix == null) continue;
                        score += 12.0; // Bonus per affix (6-8 mod juiced waystones)
                        string modName = affix.InternalName ?? affix.DisplayName ?? string.Empty;
                        if (modName.Contains("NoRegen", StringComparison.OrdinalIgnoreCase) ||
                            modName.Contains("CannotRegenerate", StringComparison.OrdinalIgnoreCase) ||
                            modName.Contains("ElementalWeakness", StringComparison.OrdinalIgnoreCase) ||
                            modName.Contains("MaximumPlayerResistances", StringComparison.OrdinalIgnoreCase) ||
                            modName.Contains("PenetrateElementalResistances", StringComparison.OrdinalIgnoreCase) ||
                            modName.Contains("LifeAndEsRecovery", StringComparison.OrdinalIgnoreCase) ||
                            modName.Contains("CooldownRecovery", StringComparison.OrdinalIgnoreCase) ||
                            modName.Contains("TemporalChains", StringComparison.OrdinalIgnoreCase) ||
                            modName.Contains("Enfeeble", StringComparison.OrdinalIgnoreCase) ||
                            modName.Contains("ManaSiphoning", StringComparison.OrdinalIgnoreCase) ||
                            modName.Contains("DealNoDamage", StringComparison.OrdinalIgnoreCase) ||
                            modName.Contains("MarkedForDeath", StringComparison.OrdinalIgnoreCase) ||
                            modName.Contains("GraspingVine", StringComparison.OrdinalIgnoreCase))
                        {
                            hasBrickMod = true;
                            score -= 80.0;
                        }
                    }
                }
            }
            catch { }

            try
            {
                var stats = item.Stats;
                if (stats != null)
                {
                    foreach (var kvp in stats)
                    {
                        if (kvp.Value == 0) continue;
                        if (WaystoneManager.IsInherentLethalStat(kvp.Key, kvp.Value))
                        {
                            hasBrickMod = true;
                            score -= 80.0;
                            continue;
                        }
                        string statName = kvp.Key.ToString();
                        if (statName.Contains("NoRegen", StringComparison.OrdinalIgnoreCase) ||
                            statName.Contains("CannotRegenerate", StringComparison.OrdinalIgnoreCase) ||
                            statName.Contains("ElementalWeakness", StringComparison.OrdinalIgnoreCase) ||
                            statName.Contains("MaximumPlayerResistances", StringComparison.OrdinalIgnoreCase) ||
                            statName.Contains("PenetrateElementalResistances", StringComparison.OrdinalIgnoreCase) ||
                            statName.Contains("LifeAndEsRecovery", StringComparison.OrdinalIgnoreCase) ||
                            statName.Contains("CooldownRecovery", StringComparison.OrdinalIgnoreCase) ||
                            statName.Contains("TemporalChains", StringComparison.OrdinalIgnoreCase) ||
                            statName.Contains("ManaSiphoning", StringComparison.OrdinalIgnoreCase) ||
                            statName.Contains("DealNoDamage", StringComparison.OrdinalIgnoreCase) ||
                            statName.Contains("MarkedForDeath", StringComparison.OrdinalIgnoreCase) ||
                            statName.Contains("GraspingVine", StringComparison.OrdinalIgnoreCase))
                        {
                            hasBrickMod = true;
                            score -= 80.0;
                            continue;
                        }
                        if (statName.Contains("ChilledGround", StringComparison.OrdinalIgnoreCase) ||
                            statName.Contains("IgnitedGround", StringComparison.OrdinalIgnoreCase) ||
                            statName.Contains("ShockedGround", StringComparison.OrdinalIgnoreCase) ||
                            statName.Contains("SoulEater", StringComparison.OrdinalIgnoreCase))
                        {
                            score -= 25.0;
                            continue;
                        }
                        if (kvp.Value <= 0) continue;
                        if (statName.Contains("MapItemDropChance", StringComparison.OrdinalIgnoreCase) ||
                            statName.Contains("Waystone", StringComparison.OrdinalIgnoreCase))
                        {
                            score += kvp.Value * 1.8;
                        }
                        else if (statName.Contains("PackSize", StringComparison.OrdinalIgnoreCase))
                        {
                            score += kvp.Value * 2.2;
                        }
                        else if (statName.Contains("ItemDropRarity", StringComparison.OrdinalIgnoreCase) ||
                                 statName.Contains("Rarity", StringComparison.OrdinalIgnoreCase))
                        {
                            score += kvp.Value * 1.2;
                        }
                    }
                }
            }
            catch { }

            return score;
        }

        // =========================================================================
        // 11. bnc-anonymous/RitualRollRanges — Unique Roll-Percentile Quality Scorer
        // =========================================================================

        /// <summary>
        /// Pure math evaluator ported from bnc-anonymous/RitualRollRanges (Rolls.cs):
        /// Computes each ranged stat's roll quality in [0, 1] (inverting "lower is better" drawback mods),
        /// averages across all ranged rolls on the Unique, and floors to an integer percentage (0..100)
        /// so a 99.6% roll is 99% (NearPerfect) and only 100.0% is Perfect.
        /// </summary>
        public static int EvaluateUniqueRollQualityFromRanges(
            IReadOnlyList<(int value, int min, int max, bool lowerIsBetter)> rolls,
            out bool isNearPerfect,
            out bool isPerfect,
            int nearPerfectThreshold = 85)
        {
            isNearPerfect = false;
            isPerfect = false;
            if (rolls == null || rolls.Count == 0)
                return 0;

            float sumQuality = 0f;
            int validCount = 0;

            for (int i = 0; i < rolls.Count; i++)
            {
                var r = rolls[i];
                int low = Math.Min(r.min, r.max);
                int high = Math.Max(r.min, r.max);
                if (high == low)
                    continue; // Non-ranged fixed stat

                float q = Math.Clamp((r.value - low) / (float)(high - low), 0f, 1f);
                if (r.lowerIsBetter)
                    q = 1f - q;

                sumQuality += q;
                validCount++;
            }

            if (validCount == 0)
            {
                if (rolls != null && rolls.Count > 0)
                {
                    // If all stats on the identified unique have fixed ranges (zero variance), it is inherently 100% (perfect)
                    isPerfect = true;
                    isNearPerfect = true;
                    return 100;
                }
                return 0;
            }

            float avg = sumQuality / validCount;
            int pct = (int)Math.Floor(avg * 100f + 0.0001f);
            isPerfect = avg >= 0.9999f;
            isNearPerfect = pct >= nearPerfectThreshold;
            return pct;
        }

        /// <summary>
        /// Reads ranged ModAffix.Values and ModAffix.Stats[i].Min/Max directly from memory (zero hover)
        /// to score identified Uniques in RitualFavorsUi, Nameless Seer, or Inventory.
        /// </summary>
        public static int CalculateUniqueRollQualityPercent(
            Item item,
            out bool isNearPerfect,
            out bool isPerfect,
            int nearPerfectThreshold = 85)
        {
            isNearPerfect = false;
            isPerfect = false;
            if (item == null || !item.IsValid || item.Rarity != Rarity.Unique || !item.IsIdentified)
                return 0;

            var rolls = new List<(int value, int min, int max, bool lowerIsBetter)>();
            try
            {
                var affixes = item.Affixes;
                if (affixes != null)
                {
                    foreach (var affix in affixes)
                    {
                        if (affix == null) continue;
                        var values = affix.Values;
                        var statContainers = affix.Stats;
                        if (values == null || statContainers == null)
                            continue;

                        string modName = (affix.InternalName ?? string.Empty) + " " + (affix.DisplayName ?? string.Empty);
                        bool lowerIsBetter = modName.Contains("Reduced", StringComparison.OrdinalIgnoreCase) ||
                                             modName.Contains("Downside", StringComparison.OrdinalIgnoreCase) ||
                                             modName.Contains("Penalty", StringComparison.OrdinalIgnoreCase);

                        int count = Math.Min(values.Count, statContainers.Length);
                        for (int i = 0; i < count; i++)
                        {
                            var sc = statContainers[i];
                            int low = Math.Min(sc.Min, sc.Max);
                            int high = Math.Max(sc.Min, sc.Max);
                            if (high != low)
                            {
                                rolls.Add((values[i], low, high, lowerIsBetter));
                            }
                        }
                    }
                }
            }
            catch { }

            return EvaluateUniqueRollQualityFromRanges(rolls, out isNearPerfect, out isPerfect, nearPerfectThreshold);
        }

        /// <summary>
        /// Overload providing a clean 2-out-parameter signature for unique roll quality checks.
        /// </summary>
        public static int CalculateUniqueRollQualityPercent(
            Item item,
            out bool isNearPerfect,
            int nearPerfectThreshold = 85)
        {
            return CalculateUniqueRollQualityPercent(item, out isNearPerfect, out _, nearPerfectThreshold);
        }

        /// <summary>
        /// Evaluates whether an identified unique item has an 85%+ near-perfect roll quality.
        /// Cleanly exposed and usable directly in item triage pipelines.
        /// </summary>
        public static bool IsNearPerfectUnique(Item item, int nearPerfectThreshold = 85)
        {
            CalculateUniqueRollQualityPercent(item, out bool isNearPerfect, out _, nearPerfectThreshold);
            return isNearPerfect;
        }

        // =========================================================================
        // 12. bnc-anonymous/AutoExpedition — Precursor Tablet Scoring & 3-to-1 Triage
        // =========================================================================

        public static double EvaluatePrecursorTabletMods(
            IEnumerable<string> modNames,
            IReadOnlyDictionary<string, int> statValues,
            int affixCount,
            out bool shouldKeep,
            out bool shouldRegalOrCraft,
            out bool shouldReforgeThreeToOne)
        {
            double score = 0.0;

            if (modNames != null)
            {
                foreach (string raw in modNames)
                {
                    if (string.IsNullOrEmpty(raw)) continue;

                    if (raw.Contains("AdditionalBreach", StringComparison.OrdinalIgnoreCase) ||
                        raw.Contains("AdditionalExpedition", StringComparison.OrdinalIgnoreCase) ||
                        raw.Contains("AdditionalAltar", StringComparison.OrdinalIgnoreCase) ||
                        raw.Contains("AdditionalMirror", StringComparison.OrdinalIgnoreCase) ||
                        raw.Contains("Splinter", StringComparison.OrdinalIgnoreCase) ||
                        raw.Contains("Logbook", StringComparison.OrdinalIgnoreCase) ||
                        raw.Contains("Omen", StringComparison.OrdinalIgnoreCase))
                    {
                        score += 55.0;
                    }
                    else if (raw.Contains("RareMonster", StringComparison.OrdinalIgnoreCase) ||
                             raw.Contains("Quantity", StringComparison.OrdinalIgnoreCase) ||
                             raw.Contains("PackSize", StringComparison.OrdinalIgnoreCase) ||
                             raw.Contains("RunicMonster", StringComparison.OrdinalIgnoreCase) ||
                             raw.Contains("Tribute", StringComparison.OrdinalIgnoreCase))
                    {
                        score += 35.0;
                    }
                    else if (raw.Contains("Rarity", StringComparison.OrdinalIgnoreCase) ||
                             raw.Contains("MagicMonster", StringComparison.OrdinalIgnoreCase) ||
                             raw.Contains("Chest", StringComparison.OrdinalIgnoreCase) ||
                             raw.Contains("Experience", StringComparison.OrdinalIgnoreCase))
                    {
                        score += 18.0;
                    }
                }
            }

            if (statValues != null)
            {
                foreach (var kv in statValues)
                {
                    if (kv.Value <= 0) continue;
                    string k = kv.Key ?? string.Empty;
                    if (k.Contains("AffectedMaps", StringComparison.OrdinalIgnoreCase) ||
                        k.Contains("MapsInRadius", StringComparison.OrdinalIgnoreCase) ||
                        k.Contains("NumberOfMaps", StringComparison.OrdinalIgnoreCase))
                    {
                        score += kv.Value * 6.0; // e.g., 10 maps = +60
                    }
                    else if (k.Contains("Quantity", StringComparison.OrdinalIgnoreCase) ||
                             k.Contains("RareMonster", StringComparison.OrdinalIgnoreCase) ||
                             k.Contains("PackSize", StringComparison.OrdinalIgnoreCase))
                    {
                        score += kv.Value * 2.5;
                    }
                }
            }

            shouldKeep = score >= 50.0;
            shouldRegalOrCraft = affixCount < 2 && score >= 25.0;
            shouldReforgeThreeToOne = !shouldKeep && !shouldRegalOrCraft && affixCount >= 1 && score < 25.0;
            return score;
        }

        public static double EvaluatePrecursorTabletScore(
            Item item,
            out bool shouldKeep,
            out bool shouldRegalOrCraft,
            out bool shouldReforgeThreeToOne)
        {
            shouldKeep = false;
            shouldRegalOrCraft = false;
            shouldReforgeThreeToOne = false;
            if (item == null || !item.IsValid)
                return 0.0;

            var modNames = new List<string>();
            var statValues = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            int affixCount = 0;

            try
            {
                if (item.Affixes != null)
                {
                    foreach (var af in item.Affixes)
                    {
                        if (af == null) continue;
                        affixCount++;
                        if (!string.IsNullOrEmpty(af.InternalName)) modNames.Add(af.InternalName);
                        if (!string.IsNullOrEmpty(af.DisplayName)) modNames.Add(af.DisplayName);
                    }
                }

                if (item.Stats != null)
                {
                    foreach (var kv in item.Stats)
                    {
                        statValues[kv.Key.ToString()] = kv.Value;
                    }
                }
            }
            catch { }

            return EvaluatePrecursorTabletMods(modNames, statValues, affixCount, out shouldKeep, out shouldRegalOrCraft, out shouldReforgeThreeToOne);
        }

        // =========================================================================
        // 13. devklex/WellWise — Well of Souls Unveiling Option Scorer (Witch/Lich)
        // =========================================================================

        /// <summary>
        /// Scores revealed Well of Souls / UnveilingUi mod options using devklex/WellWise tier &amp; Witch/Lich priority weights.
        /// </summary>
        public static double ScoreWellOfSoulsUnveilOption(string optionText, string itemClass = "")
        {
            if (string.IsNullOrWhiteSpace(optionText))
                return -1.0;

            string text = optionText.Trim();
            double score = 20.0;

            // Extract leading numeric magnitude for tie-breaking higher tiers (T1 > T2 > T3)
            double numericBonus = 0.0;
            int numStart = -1;
            for (int i = 0; i < text.Length; i++)
            {
                if (char.IsDigit(text[i]))
                {
                    numStart = i;
                    break;
                }
            }
            if (numStart >= 0)
            {
                int numEnd = numStart;
                while (numEnd < text.Length && (char.IsDigit(text[numEnd]) || text[numEnd] == '.'))
                    numEnd++;
                if (double.TryParse(text.Substring(numStart, numEnd - numStart), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double parsed))
                {
                    numericBonus = Math.Min(parsed * 0.8, 80.0);
                }
            }

            // Tier S: +Level of all Chaos / Spell / Minion Skills & Spirit
            if (text.Contains("Level of all", StringComparison.OrdinalIgnoreCase) &&
                (text.Contains("Chaos", StringComparison.OrdinalIgnoreCase) ||
                 text.Contains("Spell", StringComparison.OrdinalIgnoreCase) ||
                 text.Contains("Minion", StringComparison.OrdinalIgnoreCase) ||
                 text.Contains("Skill", StringComparison.OrdinalIgnoreCase)))
            {
                score = 900.0;
            }
            else if (text.Contains("to Spirit", StringComparison.OrdinalIgnoreCase) ||
                     text.Contains("increased Spirit", StringComparison.OrdinalIgnoreCase))
            {
                score = 780.0;
            }
            // Tier A: Movement Speed (Boots), Cast Speed, Chaos Damage, Withered / DoT Multiplier
            else if (text.Contains("Movement Speed", StringComparison.OrdinalIgnoreCase))
            {
                score = 720.0;
            }
            else if (text.Contains("Cast Speed", StringComparison.OrdinalIgnoreCase) ||
                     text.Contains("Chaos Damage", StringComparison.OrdinalIgnoreCase) ||
                     text.Contains("Damage over Time", StringComparison.OrdinalIgnoreCase) ||
                     text.Contains("Spell Damage", StringComparison.OrdinalIgnoreCase))
            {
                score = 620.0;
            }
            // Tier B: Maximum Energy Shield, Maximum Life, Chaos Resistance, All Elemental Resistances
            else if (text.Contains("all Elemental Resistances", StringComparison.OrdinalIgnoreCase) ||
                     text.Contains("Chaos Resistance", StringComparison.OrdinalIgnoreCase) ||
                     text.Contains("maximum Energy Shield", StringComparison.OrdinalIgnoreCase) ||
                     text.Contains("maximum Life", StringComparison.OrdinalIgnoreCase))
            {
                score = 480.0;
            }
            // Tier C: Elemental Resistances, Mana Regeneration, Intelligence
            else if (text.Contains("Resistance", StringComparison.OrdinalIgnoreCase) ||
                     text.Contains("Mana Regeneration", StringComparison.OrdinalIgnoreCase) ||
                     text.Contains("to Intelligence", StringComparison.OrdinalIgnoreCase) ||
                     text.Contains("to all Attributes", StringComparison.OrdinalIgnoreCase))
            {
                score = 320.0;
            }

            return score + numericBonus;
        }

        // =========================================================================
        // 14. RitualFavorsUi Tribute Buyer & Deferral Scorer
        // =========================================================================

        public static double ScoreRitualFavorItem(
            Item item,
            int tributeCost,
            int availableTribute,
            out bool shouldBuyNow,
            out bool shouldDefer)
        {
            shouldBuyNow = false;
            shouldDefer = false;
            if (item == null || !item.IsValid)
                return 0.0;

            string name = (item.Name ?? string.Empty).Trim();
            string fullName = (item.FullName ?? string.Empty).Trim();
            string cls = (item.Class ?? string.Empty).Trim();
            string meta = item.Metadata ?? string.Empty;
            string combined = $"{name} {fullName}".Trim();

            double score = 0.0;

            // 1. Jackpot Currency, High-Tier Ritual Omens, Audience with the King & Lineage/Pinnacle Chase Drops
            if (combined.Contains("Mirror of Kalandra", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Divine Orb", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Hinekora", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Perfect Exalted Orb", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Perfect Chaos Orb", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Perfect Jeweller", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Audience with the King", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Omen of Whittling", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Omen of Light", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Omen of Echoes", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Omen of Sinistral Annulment", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Omen of Dextral Annulment", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Omen of Sinistral Erasure", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Omen of Dextral Erasure", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Omen of Sanctification", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Omen of Recombination", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Heart of the Well", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Rakiata's Flow", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Garukhan's Resolve", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Rigwald's Ferocity", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Atalui's Bloodletting", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Atziri's Communion", StringComparison.OrdinalIgnoreCase))
            {
                score = 1000.0;
            }
            else if (combined.Contains("Omen", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Greater Jeweller", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Exalted Orb", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Chaos Orb", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Gemcutter", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Orb of Annulment", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Fracturing Orb", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Sacred Bloom", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Cryptic Key", StringComparison.OrdinalIgnoreCase) ||
                     IsHighValueSpecialDrop(combined, cls, meta))
            {
                score = 650.0;
            }
            else if (item.Rarity == Rarity.Unique)
            {
                int rollPct = CalculateUniqueRollQualityPercent(item, out bool nearPerfect, out bool perfect);
                if (perfect)
                    score = 880.0;
                else if (nearPerfect)
                    score = 620.0 + (rollPct - 85) * 8.0;
                else if (IsStashUnidUnique(item))
                    score = 700.0;
                else
                    score = 320.0; // Uniques still convert to Chance Shards / Disenchant / Trade
            }
            else if (IsExoticOrChanceBase(item))
            {
                score = 520.0;
            }
            else if (cls.Contains("Tablet", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Precursor Tablet", StringComparison.OrdinalIgnoreCase))
            {
                score = 480.0;
            }
            else if (combined.Contains("Distilled", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Splinter", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Catalyst", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Essence", StringComparison.OrdinalIgnoreCase))
            {
                score = 420.0;
            }
            else if ((cls.Contains("Waystone", StringComparison.OrdinalIgnoreCase) || combined.Contains("Waystone", StringComparison.OrdinalIgnoreCase)) &&
                     ExtractWaystoneTier(item) >= 14)
            {
                score = 400.0;
            }
            else if (combined.Contains("Vaal Orb", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Regal Orb", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Orb of Alchemy", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Artificer", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Lesser Jeweller", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Glassblower", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Arcanist", StringComparison.OrdinalIgnoreCase))
            {
                score = 340.0;
            }

            if (score >= 500.0)
            {
                if (availableTribute >= tributeCost && tributeCost > 0)
                    shouldBuyNow = true;
                else if (score >= 600.0)
                    shouldDefer = true;
            }

            return score;
        }

        #region ExPlugins Stock-Cap Limiter Methods

        /// <summary>
        /// Extracts the Waystone Tier (1-16) from item.MapTier, falling back to Name regex or Stats.
        /// </summary>
        public static int ExtractWaystoneTier(Item item)
        {
            if (item == null || !item.IsValid) return 0;

            try
            {
                if (item.MapTier > 0)
                    return item.MapTier;
            }
            catch { }

            string name = string.Empty;
            try { name = item.FullName ?? item.Name ?? string.Empty; } catch { }

            // e.g. "Waystone (Tier 15)" or "Waystone Tier 15"
            var match = System.Text.RegularExpressions.Regex.Match(name, @"Tier\s*(\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (match.Success && int.TryParse(match.Groups[1].Value, out int t) && t > 0)
                return t;

            try
            {
                if (item.Stats != null)
                {
                    foreach (var kv in item.Stats)
                    {
                        if (kv.Key.ToString().Contains("MapTier", StringComparison.OrdinalIgnoreCase) && kv.Value > 0)
                            return kv.Value;
                    }
                }
            }
            catch { }

            return 0;
        }

        /// <summary>
        /// Counts waystones of a specific tier in both the player backpack and open stash (MapsTab or normal/quad tab).
        /// </summary>
        public static int CountWaystonesInStashAndBackpack(int tier)
        {
            int count = 0;
            if (tier <= 0) return 0;
            try
            {
                var bpItems = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items
                    ?? LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items;
                if (bpItems != null)
                {
                    count += bpItems.Count(i => WaystoneManager.IsWaystone(i) && ExtractWaystoneTier(i) == tier);
                }

                if (LokiPoe.InGameState.StashUi.IsOpened)
                {
                    if (LokiPoe.InGameState.StashUi.StashTabInfo?.TabType == InventoryTabType.Map &&
                        LokiPoe.InGameState.StashUi.MapsTab.IsTierListLoaded)
                    {
                        count += Math.Max(0, LokiPoe.InGameState.StashUi.MapsTab.GetMapsCountPerTier(tier));
                    }
                    else
                    {
                        try
                        {
                            var stashItems = LokiPoe.InGameState.StashUi.InventoryControl?.Inventory?.Items;
                            if (stashItems != null)
                            {
                                count += stashItems.Count(i => WaystoneManager.IsWaystone(i) && ExtractWaystoneTier(i) == tier);
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }

            return count;
        }

        private static readonly Dictionary<LokiPoe.InGameState.StashUi.FragmentTab.Tablets.TabletEnum, int> CachedFragmentTabletCounts =
            new Dictionary<LokiPoe.InGameState.StashUi.FragmentTab.Tablets.TabletEnum, int>();

        private static bool TryResolveTabletEnum(string tabletName, out LokiPoe.InGameState.StashUi.FragmentTab.Tablets.TabletEnum tabletEnum)
        {
            tabletEnum = LokiPoe.InGameState.StashUi.FragmentTab.Tablets.TabletEnum.TabletsUnknown;
            if (string.IsNullOrWhiteSpace(tabletName))
                return false;

            if (tabletName.Contains("Precursor", StringComparison.OrdinalIgnoreCase) ||
                tabletName.Contains("Irradiated", StringComparison.OrdinalIgnoreCase))
            {
                tabletEnum = LokiPoe.InGameState.StashUi.FragmentTab.Tablets.TabletEnum.TabletsPrecursor;
                return true;
            }
            if (tabletName.Contains("Breach", StringComparison.OrdinalIgnoreCase))
            {
                tabletEnum = LokiPoe.InGameState.StashUi.FragmentTab.Tablets.TabletEnum.TabletsBreach;
                return true;
            }
            if (tabletName.Contains("Delirium", StringComparison.OrdinalIgnoreCase))
            {
                tabletEnum = LokiPoe.InGameState.StashUi.FragmentTab.Tablets.TabletEnum.TabletsDelirium;
                return true;
            }
            if (tabletName.Contains("Expedition", StringComparison.OrdinalIgnoreCase))
            {
                tabletEnum = LokiPoe.InGameState.StashUi.FragmentTab.Tablets.TabletEnum.TabletsExpedition;
                return true;
            }
            if (tabletName.Contains("Ritual", StringComparison.OrdinalIgnoreCase))
            {
                tabletEnum = LokiPoe.InGameState.StashUi.FragmentTab.Tablets.TabletEnum.TabletsRitual;
                return true;
            }
            if (tabletName.Contains("Overseer", StringComparison.OrdinalIgnoreCase) ||
                tabletName.Contains("Boss", StringComparison.OrdinalIgnoreCase))
            {
                tabletEnum = LokiPoe.InGameState.StashUi.FragmentTab.Tablets.TabletEnum.TabletsBoss;
                return true;
            }
            if (tabletName.Contains("Abyss", StringComparison.OrdinalIgnoreCase))
            {
                tabletEnum = LokiPoe.InGameState.StashUi.FragmentTab.Tablets.TabletEnum.TabletsAbyss;
                return true;
            }
            if (tabletName.Contains("Temple", StringComparison.OrdinalIgnoreCase) ||
                tabletName.Contains("Incursion", StringComparison.OrdinalIgnoreCase))
            {
                tabletEnum = LokiPoe.InGameState.StashUi.FragmentTab.Tablets.TabletEnum.TabletsIncursion;
                return true;
            }
            if (tabletName.Contains("Unique", StringComparison.OrdinalIgnoreCase))
            {
                tabletEnum = LokiPoe.InGameState.StashUi.FragmentTab.Tablets.TabletEnum.TabletsUnique;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Counts tablets of a specific base/mechanic type in the player backpack, open StashUi.InventoryControl,
        /// and StashUi.FragmentTab.Tablets (live when on Fragment tab or via cached FragmentTab counts).
        /// </summary>
        public static int CountTabletsInStashAndBackpack(string tabletName)
        {
            int count = 0;
            if (string.IsNullOrEmpty(tabletName)) return 0;

            try
            {
                var bpItems = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items
                    ?? LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items;
                if (bpItems != null)
                {
                    count += bpItems.Count(i => TabletManager.IsTablet(i) &&
                        (i.FullName ?? i.Name ?? string.Empty).Contains(tabletName, StringComparison.OrdinalIgnoreCase));
                }

                bool hasFragmentTab = TryResolveTabletEnum(tabletName, out var tabletEnum);
                bool countedFragmentSubcategory = false;

                if (LokiPoe.InGameState.StashUi.IsOpened)
                {
                    var tabInfo = LokiPoe.InGameState.StashUi.StashTabInfo;
                    bool isOnFragmentTab = tabInfo != null && tabInfo.TabType == InventoryTabType.Fragment;

                    if (hasFragmentTab && isOnFragmentTab)
                    {
                        try
                        {
                            int fragCount = LokiPoe.InGameState.StashUi.FragmentTab.Tablets.GetCountPerSubCategory(tabletEnum);
                            if (fragCount >= 0)
                            {
                                CachedFragmentTabletCounts[tabletEnum] = fragCount;
                                count += fragCount;
                                countedFragmentSubcategory = true;
                            }
                        }
                        catch { }
                    }

                    if (!isOnFragmentTab)
                    {
                        try
                        {
                            var stashItems = LokiPoe.InGameState.StashUi.InventoryControl?.Inventory?.Items;
                            if (stashItems != null)
                            {
                                count += stashItems.Count(i => TabletManager.IsTablet(i) &&
                                    (i.FullName ?? i.Name ?? string.Empty).Contains(tabletName, StringComparison.OrdinalIgnoreCase));
                            }
                        }
                        catch { }
                    }
                }

                if (hasFragmentTab && !countedFragmentSubcategory &&
                    CachedFragmentTabletCounts.TryGetValue(tabletEnum, out int cachedFragCount) &&
                    cachedFragCount > 0)
                {
                    count += cachedFragCount;
                }
            }
            catch { }

            return count;
        }

        #endregion
    }
}
