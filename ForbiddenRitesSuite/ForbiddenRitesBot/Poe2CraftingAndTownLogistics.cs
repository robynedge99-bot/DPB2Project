using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using DreamPoeBot.Common;
using DreamPoeBot.Loki.Bot;
using DreamPoeBot.Loki.Bot.Pathfinding;
using DreamPoeBot.Loki.Common;
using DreamPoeBot.Loki.Components;
using DreamPoeBot.Loki.Coroutine;
using DreamPoeBot.Loki.Elements;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.GameData;
using DreamPoeBot.Loki.Game.NativeWrappers;
using DreamPoeBot.Loki.Game.Objects;
using log4net;

namespace ForbiddenRitesSuite.Bot
{
    /// <summary>
    /// Path of Exile 2 Comprehensive Crafting, Reforging, Town Logistics & SDK Subsystem.
    /// Implements:
    /// 1. Feature 23: Deterministic Reforging Bench Recipe Pipeline (3-to-1 Tablets, 32 Runes, 38 Essences, 9 Emotions, 14 Waystones, Aldur's Legacy).
    /// 2. Feature 24: Multi-Act Town Navigation, Dynamic Vendor Resolution, and Transition Safety (IsTargetable, holdCtrl: false).
    /// 3. Feature 25: Stash Dump Quad -> Normal Fallback and Scroll of Wisdom Auto-Restock.
    /// 4. Feature 26: DPB2 0.4.5.104+ SDK Feature Integrations (UltimatumKeyComponent, RelicTab, Atlas 4th Tablet Slot).
    /// </summary>
    public static class Poe2CraftingAndTownLogistics
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();

        // =========================================================================
        // SECTION 1: REFORGING / FORGEMASTER'S BENCH RECIPE PIPELINE (FEATURE 23)
        // =========================================================================

        public static bool IsForgemasterOrReforgingBench(string name, string metadata = null)
        {
            return (!string.IsNullOrWhiteSpace(name) &&
                    (name.Contains("Forgemaster", StringComparison.OrdinalIgnoreCase) ||
                     name.Contains("Reforging", StringComparison.OrdinalIgnoreCase))) ||
                   (!string.IsNullOrWhiteSpace(metadata) &&
                    (metadata.Contains("Forgemaster", StringComparison.OrdinalIgnoreCase) ||
                     metadata.Contains("Reforging", StringComparison.OrdinalIgnoreCase)));
        }

        public static bool IsForgemasterOrReforgingBenchUiOpened()
        {
            try
            {
                return LokiPoe.IsInGame && LokiPoe.InGameState.ReforgingBenchUi.IsOpened;
            }
            catch
            {
                return false;
            }
        }

        public enum ReforgingCategory
        {
            PrecursorTablet,
            RuneUpgrade,
            EssenceUpgrade,
            LiquidEmotionUpgrade,
            WaystoneUpgrade,
            DeterministicCombination,
            AldursLegacy
        }

        public sealed class ReforgingRecipe
        {
            public string Name { get; set; }
            public ReforgingCategory Category { get; set; }
            public string ResultName { get; set; }
            public int RequiredIngredientCount { get; set; } = 3;
            public Func<IReadOnlyList<Item>, List<Item>> MatchIngredients { get; set; }
        }

        private static readonly List<ReforgingRecipe> RegisteredRecipes = new List<ReforgingRecipe>();

        // 16 Rune Families (Desert, Glacial, Storm, Iron, Body, Mind, Rebirth, Inspiration, Stone, Vision, Robust, Adept, Resolve, Tempered, Ward, Charging)
        private static readonly string[] RuneFamilies = new[]
        {
            "Desert", "Glacial", "Storm", "Iron", "Body", "Mind", "Rebirth", "Inspiration",
            "Stone", "Vision", "Robust", "Adept", "Resolve", "Tempered", "Ward", "Charging"
        };

        // 19 Essence Families
        private static readonly string[] EssenceFamilies = new[]
        {
            "the Body", "the Mind", "Enhancement", "Abrasion", "Flames", "Ice", "Electricity",
            "Ruin", "Battle", "Sorcery", "Haste", "the Infinite", "Seeking", "Insulation",
            "Thawing", "Grounding", "Alacrity", "Opulence", "Command"
        };

        // 9 Sequential Liquid Emotions
        private static readonly string[] EmotionProgression = new[]
        {
            "Diluted Liquid Ire",
            "Diluted Liquid Guilt",
            "Diluted Liquid Greed",
            "Liquid Paranoia",
            "Liquid Envy",
            "Liquid Disgust",
            "Liquid Despair",
            "Concentrated Liquid Fear",
            "Concentrated Liquid Suffering",
            "Concentrated Liquid Isolation"
        };

        // 63 Aldur's Legacy Target Uniques (canonical subset of popular and leveling uniques)
        private static readonly string[] AldursLegacyTargets = new[]
        {
            "Tabula Rasa", "Goldrim", "Wanderlust", "Lifesprig", "Lochtonial Caress", "Sadima's Touch",
            "Blackheart", "Karui Ward", "Meginord's Girdle", "Prismweave", "Perandus Blazon",
            "Foxshade", "Bramblejack", "Carnage Heart", "Astramentis", "The Anvil", "Eye of Chayula",
            "Seven-League Step", "Briskwrap", "Ashrend", "Thousand Ribbons", "Solaris Lorica",
            "Springleaf", "Crest of Perandus", "Kalisa's Grace", "Doedre's Tenure", "Maligaro's Virtuosity",
            "Slitherpinch", "Aurseize", "Facebreaker", "Fleshrender", "Wonderturk", "Atziri's Foible",
            "Berek's Pass", "Berek's Grip", "Berek's Respite", "Call of the Brotherhood", "Pyre",
            "Ming's Heart", "Dream Fragments", "Kaom's Sign", "Death Rush", "Sibyl's Lament",
            "Le Heup of All", "Timeclasp", "Andvarius", "Ventor's Gamble", "The Pariah",
            "Wurm's Molt", "Belt of the Deceiver", "Sunblast", "String of Servitude", "Coward's Chains",
            "Soul Tether", "Bated Breath", "Doryani's Invitation", "Headhunter", "Mageblood",
            "Asenath's Mark", "Deidbell", "The Peregrine", "Rat's Nest", "Starkonja's Head"
        };

        static Poe2CraftingAndTownLogistics()
        {
            InitializeRecipeRegistry();
        }

        private static void InitializeRecipeRegistry()
        {
            RegisteredRecipes.Clear();

            // 1. 3-to-1 Precursor Tablets
            RegisteredRecipes.Add(new ReforgingRecipe
            {
                Name = "3-to-1 Precursor Tablets",
                Category = ReforgingCategory.PrecursorTablet,
                ResultName = "Reforged Precursor Tablet",
                RequiredIngredientCount = 3,
                MatchIngredients = items =>
                {
                    var tabletGroup = items
                        .Where(i => TabletManager.IsTablet(i) && i.IsIdentified && !i.IsCorrupted)
                        .Where(i => !ForbiddenRitesSettings.Instance.PrioritizeDeliriumDecanterUnlock ||
                                    !string.Equals(TabletManager.GetTabletTypeKey(i), "Delirium", StringComparison.OrdinalIgnoreCase))
                        .Where(i =>
                        {
                            Poe2LootTriageEngine.EvaluatePrecursorTabletScore(i, out _, out _, out bool reforge);
                            return reforge;
                        })
                        .GroupBy(i => i.Name ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                        .FirstOrDefault(g => g.Count() >= 3);

                    return tabletGroup?.Take(3).ToList();
                }
            });

            // 2. 32 Rune Tier Upgrades (16 families x 2 tiers: Lesser -> Normal -> Greater)
            foreach (var fam in RuneFamilies)
            {
                string family = fam;
                string lesserRune = $"Lesser {family} Rune";
                string normalRune = $"{family} Rune";
                string greaterRune = $"Greater {family} Rune";

                // Step 1: 3x Lesser -> 1x Normal
                RegisteredRecipes.Add(new ReforgingRecipe
                {
                    Name = $"3x {lesserRune} -> {normalRune}",
                    Category = ReforgingCategory.RuneUpgrade,
                    ResultName = normalRune,
                    RequiredIngredientCount = 3,
                    MatchIngredients = items => MatchEvGatedThreeToOne(items, lesserRune, normalRune, 3)
                });

                // Step 2: 3x Normal -> 1x Greater
                RegisteredRecipes.Add(new ReforgingRecipe
                {
                    Name = $"3x {normalRune} -> {greaterRune}",
                    Category = ReforgingCategory.RuneUpgrade,
                    ResultName = greaterRune,
                    RequiredIngredientCount = 3,
                    MatchIngredients = items => MatchEvGatedThreeToOne(items, normalRune, greaterRune, 3)
                });
            }

            // 3. 38 Essence Tier Upgrades (19 families x 2 tiers: Lesser -> Normal -> Greater)
            foreach (var fam in EssenceFamilies)
            {
                string family = fam;
                string lesserEssence = $"Lesser Essence of {family}";
                string normalEssence = $"Essence of {family}";
                string greaterEssence = $"Greater Essence of {family}";

                // Step 1: 3x Lesser -> 1x Normal
                RegisteredRecipes.Add(new ReforgingRecipe
                {
                    Name = $"3x {lesserEssence} -> {normalEssence}",
                    Category = ReforgingCategory.EssenceUpgrade,
                    ResultName = normalEssence,
                    RequiredIngredientCount = 3,
                    MatchIngredients = items => MatchEvGatedThreeToOne(items, lesserEssence, normalEssence, 3)
                });

                // Step 2: 3x Normal -> 1x Greater
                RegisteredRecipes.Add(new ReforgingRecipe
                {
                    Name = $"3x {normalEssence} -> {greaterEssence}",
                    Category = ReforgingCategory.EssenceUpgrade,
                    ResultName = greaterEssence,
                    RequiredIngredientCount = 3,
                    MatchIngredients = items => MatchEvGatedThreeToOne(items, normalEssence, greaterEssence, 3)
                });
            }

            // 4. 9 Liquid Emotion Upgrades (sequential chain)
            for (int i = 0; i < EmotionProgression.Length - 1; i++)
            {
                string source = EmotionProgression[i];
                string target = EmotionProgression[i + 1];

                RegisteredRecipes.Add(new ReforgingRecipe
                {
                    Name = $"3x {source} -> {target}",
                    Category = ReforgingCategory.LiquidEmotionUpgrade,
                    ResultName = target,
                    RequiredIngredientCount = 3,
                    MatchIngredients = items => MatchEvGatedThreeToOne(items, source, target, 3)
                });
            }

            // 5. 14 Waystone Upgrades (Tier 14 -> Tier 15 down to Tier 1 -> Tier 2; PoE2 ReforgingBench does not 3-to-1 T15s)
            for (int tier = 14; tier >= 1; tier--)
            {
                int currentTier = tier;
                string sourceName = $"Waystone (Tier {currentTier})";
                string targetName = currentTier == 15 ? "Waystone (Tier 15)" : $"Waystone (Tier {currentTier + 1})";

                RegisteredRecipes.Add(new ReforgingRecipe
                {
                    Name = $"3x {sourceName} -> {targetName}",
                    Category = ReforgingCategory.WaystoneUpgrade,
                    ResultName = targetName,
                    RequiredIngredientCount = 3,
                    MatchIngredients = items => MatchSafeWaystoneReforgeTrio(items, currentTier)
                });
            }

            // 6. Special Deterministic Combinations
            // Amulet Trios -> Pearlescent Amulet
            RegisteredRecipes.Add(new ReforgingRecipe
            {
                Name = "Jade + Amber + Lapis -> Pearlescent Amulet",
                Category = ReforgingCategory.DeterministicCombination,
                ResultName = "Pearlescent Amulet",
                RequiredIngredientCount = 3,
                MatchIngredients = items =>
                {
                    var jade = items.FirstOrDefault(i => i != null && i.IsValid && (i.Name ?? string.Empty).Contains("Jade Amulet", StringComparison.OrdinalIgnoreCase));
                    var amber = items.FirstOrDefault(i => i != null && i.IsValid && (i.Name ?? string.Empty).Contains("Amber Amulet", StringComparison.OrdinalIgnoreCase));
                    var lapis = items.FirstOrDefault(i => i != null && i.IsValid && (i.Name ?? string.Empty).Contains("Lapis Amulet", StringComparison.OrdinalIgnoreCase));
                    if (jade != null && amber != null && lapis != null)
                        return new List<Item> { jade, amber, lapis };
                    return null;
                }
            });

            // Basic Jewels -> Diamond
            RegisteredRecipes.Add(new ReforgingRecipe
            {
                Name = "Ruby + Emerald + Sapphire -> Diamond",
                Category = ReforgingCategory.DeterministicCombination,
                ResultName = "Diamond",
                RequiredIngredientCount = 3,
                MatchIngredients = items =>
                {
                    var ruby = items.FirstOrDefault(i => i != null && i.IsValid && (i.Name ?? string.Empty).Equals("Ruby", StringComparison.OrdinalIgnoreCase));
                    var emerald = items.FirstOrDefault(i => i != null && i.IsValid && (i.Name ?? string.Empty).Equals("Emerald", StringComparison.OrdinalIgnoreCase));
                    var sapphire = items.FirstOrDefault(i => i != null && i.IsValid && (i.Name ?? string.Empty).Equals("Sapphire", StringComparison.OrdinalIgnoreCase));
                    if (ruby != null && emerald != null && sapphire != null)
                        return new List<Item> { ruby, emerald, sapphire };
                    return null;
                }
            });

            // Time-Lost Jewels -> Time-Lost Diamond
            RegisteredRecipes.Add(new ReforgingRecipe
            {
                Name = "Time-Lost Ruby + Emerald + Sapphire -> Time-Lost Diamond",
                Category = ReforgingCategory.DeterministicCombination,
                ResultName = "Time-Lost Diamond",
                RequiredIngredientCount = 3,
                MatchIngredients = items =>
                {
                    var ruby = items.FirstOrDefault(i => i != null && i.IsValid && (i.Name ?? string.Empty).Contains("Time-Lost Ruby", StringComparison.OrdinalIgnoreCase));
                    var emerald = items.FirstOrDefault(i => i != null && i.IsValid && (i.Name ?? string.Empty).Contains("Time-Lost Emerald", StringComparison.OrdinalIgnoreCase));
                    var sapphire = items.FirstOrDefault(i => i != null && i.IsValid && (i.Name ?? string.Empty).Contains("Time-Lost Sapphire", StringComparison.OrdinalIgnoreCase));
                    if (ruby != null && emerald != null && sapphire != null)
                        return new List<Item> { ruby, emerald, sapphire };
                    return null;
                }
            });

            // The Taming: Berek's Grip + Berek's Pass + Berek's Respite
            RegisteredRecipes.Add(new ReforgingRecipe
            {
                Name = "Berek's Grip + Pass + Respite -> The Taming",
                Category = ReforgingCategory.DeterministicCombination,
                ResultName = "The Taming",
                RequiredIngredientCount = 3,
                MatchIngredients = items =>
                {
                    var grip = items.FirstOrDefault(i => i != null && i.IsValid && (i.Name ?? string.Empty).Contains("Berek's Grip", StringComparison.OrdinalIgnoreCase));
                    var pass = items.FirstOrDefault(i => i != null && i.IsValid && (i.Name ?? string.Empty).Contains("Berek's Pass", StringComparison.OrdinalIgnoreCase));
                    var respite = items.FirstOrDefault(i => i != null && i.IsValid && (i.Name ?? string.Empty).Contains("Berek's Respite", StringComparison.OrdinalIgnoreCase));
                    if (grip != null && pass != null && respite != null)
                        return new List<Item> { grip, pass, respite };
                    return null;
                }
            });

            // Origin Spark + Origin Cradle -> Origin Core
            RegisteredRecipes.Add(new ReforgingRecipe
            {
                Name = "Origin Spark + Origin Cradle -> Origin Core",
                Category = ReforgingCategory.DeterministicCombination,
                ResultName = "Origin Core",
                RequiredIngredientCount = 2,
                MatchIngredients = items =>
                {
                    var spark = items.FirstOrDefault(i => i != null && i.IsValid && (i.Name ?? string.Empty).Contains("Origin Spark", StringComparison.OrdinalIgnoreCase));
                    var cradle = items.FirstOrDefault(i => i != null && i.IsValid && (i.Name ?? string.Empty).Contains("Origin Cradle", StringComparison.OrdinalIgnoreCase));
                    if (spark != null && cradle != null)
                        return new List<Item> { spark, cradle };
                    return null;
                }
            });

            // 7. Aldur's Legacy Recipes (63 combinations)
            foreach (var target in AldursLegacyTargets)
            {
                string targetUnique = target;
                RegisteredRecipes.Add(new ReforgingRecipe
                {
                    Name = $"Aldur's Legacy + {targetUnique} -> Legacy of {targetUnique}",
                    Category = ReforgingCategory.AldursLegacy,
                    ResultName = $"Legacy of {targetUnique}",
                    RequiredIngredientCount = 2,
                    MatchIngredients = items =>
                    {
                        var aldur = items.FirstOrDefault(i => i != null && i.IsValid && (i.Name ?? string.Empty).Contains("Aldur's Legacy", StringComparison.OrdinalIgnoreCase));
                        var uniq = items.FirstOrDefault(i => i != null && i.IsValid && i.Rarity == Rarity.Unique && (i.Name ?? string.Empty).Contains(targetUnique, StringComparison.OrdinalIgnoreCase));
                        if (aldur != null && uniq != null)
                            return new List<Item> { aldur, uniq };
                        return null;
                    }
                });
            }

            Log.InfoFormat("[Poe2CraftingAndTownLogistics] Initialized ReforgingBench recipe engine: {0} recipes registered.",
                RegisteredRecipes.Count);
        }

        public static List<Item> MatchSafeWaystoneReforgeTrio(IReadOnlyList<Item> items, int currentTier)
        {
            if (items == null || currentTier < 1 || currentTier > 15)
                return null;

            var matches = items
                .Where(it => WaystoneManager.IsWaystone(it) && !it.IsCorrupted && WaystoneManager.GetWaystoneTier(it) == currentTier)
                .OrderByDescending(it => WaystoneManager.HasLethalModifier(it) ? 1 : 0)
                .ThenBy(it => (int)it.Rarity)
                .ToList();

            if (matches.Count < 3)
                return null;

            int brickedCount = matches.Count(WaystoneManager.HasLethalModifier);
            if (brickedCount >= 3)
                return matches.Where(WaystoneManager.HasLethalModifier).Take(3).ToList();
            if (currentTier == 15)
                return null;

            bool canId = WaystoneManager.HasWisdomScroll(items);
            if (!canId)
            {
                try
                {
                    if (LokiPoe.IsInGame && string.Equals(LokiPoe.CurrentWorldArea?.Id, "G_Endgame_Town", StringComparison.OrdinalIgnoreCase))
                        canId = true;
                }
                catch { }
            }

            var (_, targetMaxTier) = AtlasProgressionService.GetTargetTierRange();
            int runnableAtTarget = items.Count(w =>
                WaystoneManager.CanIdentifyOrUseInMapDevice(w, canId) &&
                !WaystoneManager.HasLethalModifier(w) &&
                WaystoneManager.GetWaystoneTier(w) == targetMaxTier);
            int runnableTotal = items.Count(w =>
                WaystoneManager.CanIdentifyOrUseInMapDevice(w, canId) &&
                !WaystoneManager.HasLethalModifier(w));

            if ((runnableAtTarget == 0 && currentTier == targetMaxTier - 1) ||
                runnableTotal == 0 ||
                (matches.Count >= 6 && currentTier < targetMaxTier))
            {
                return matches.Take(3).ToList();
            }

            return null;
        }

        private static List<Item> MatchEvGatedThreeToOne(IReadOnlyList<Item> items, string sourceName, string targetName, int countRequired)
        {
            var matches = MatchExactNameOrStack(items, sourceName, countRequired);
            if (matches == null)
                return null;

            int totalQuantity = matches.Sum(it => Math.Max(1, it.StackCount));
            if (!Poe2AutoCraftingEngine.IsThreeToOneUpgradeEvPositive(sourceName, targetName, totalQuantity))
                return null;

            return matches;
        }

        private static List<Item> MatchExactNameOrStack(IReadOnlyList<Item> items, string exactName, int countRequired)
        {
            var matches = items.Where(it => it != null && it.IsValid &&
                (it.Name ?? string.Empty).Equals(exactName, StringComparison.OrdinalIgnoreCase)).ToList();

            int totalQuantity = matches.Sum(it => Math.Max(1, it.StackCount));
            if (totalQuantity >= countRequired)
                return matches;

            return null;
        }

        public static bool IsReforgingCategoryActiveInCurrentLeague(ReforgingCategory category, string leagueName)
        {
            if (category == ReforgingCategory.AldursLegacy)
            {
                if (string.IsNullOrWhiteSpace(leagueName) ||
                    leagueName.Contains("Conquerors", StringComparison.OrdinalIgnoreCase) ||
                    leagueName.Contains("Wraeclast", StringComparison.OrdinalIgnoreCase) ||
                    leagueName.Contains("1.0", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// Executes the deterministic ReforgingBench recipe engine when ReforgingBenchUi is open.
        /// Iterates through registered recipes, loads slots via (ReforgeSlotType)slotIdx,
        /// validates via CanReforge(), executes Reforge(), and clears results.
        /// </summary>
        public static async Task<bool> ExecuteReforgingBenchPipelineAsync()
        {
            if (!IsForgemasterOrReforgingBenchUiOpened())
                return false;

            var inv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main);
            var mainCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
            if (inv?.Items == null || mainCtrl == null)
                return false;

            var inventoryItems = inv.Items.Where(i => i != null && i.IsValid).ToList();
            string activeLeague = ForbiddenRitesSettings.Instance?.ActiveTrade2League ?? "Conquerors of Wraeclast";

            foreach (var recipe in RegisteredRecipes)
            {
                if (!IsReforgingCategoryActiveInCurrentLeague(recipe.Category, activeLeague))
                    continue;

                var ingredients = recipe.MatchIngredients(inventoryItems);
                if (ingredients == null)
                    continue;

                int availableQuantity = ingredients.Sum(it => Math.Max(1, it.StackCount));
                if (availableQuantity < recipe.RequiredIngredientCount)
                    continue;

                Log.InfoFormat("[Poe2CraftingAndTownLogistics] Executing Forgemaster/Reforging recipe: '{0}' ({1} -> {2})...",
                    recipe.Name, recipe.Category, recipe.ResultName);

                // Clear any leftover items in slots first
                await ClearReforgingBenchSlotsAsync();

                // Place ingredients into CraftSlot1, CraftSlot2, CraftSlot3...
                bool placedAll = true;
                int ingredientIdx = 0;

                for (int slotIdx = 0; slotIdx < recipe.RequiredIngredientCount; slotIdx++)
                {
                    var slotEnum = (LokiPoe.InGameState.ReforgingBenchUi.ReforgeSlotType)slotIdx;

                    // If no item currently on cursor, pick up next available ingredient from inventory
                    if (!LokiPoe.InGameState.CursorItemOverlay.IsOpened && LokiPoe.InGameState.CursorItemOverlay.Item == null)
                    {
                        if (ingredientIdx >= ingredients.Count)
                        {
                            // If recipe can already reforge (e.g. single stack in slot 0 satisfies it)
                            bool canEarlyReforge = false;
                            try { canEarlyReforge = LokiPoe.InGameState.ReforgingBenchUi.CanReforge(); } catch { }
                            if (canEarlyReforge)
                                break;

                            Log.WarnFormat("[Poe2CraftingAndTownLogistics] Not enough ingredient instances to fill slot {0}", slotEnum);
                            placedAll = false;
                            break;
                        }

                        var item = ingredients[ingredientIdx++];
                        if (item == null || !item.IsValid)
                        {
                            placedAll = false;
                            break;
                        }

                        mainCtrl.Pickup(item.LocalId, true);
                        await Coroutine.Sleep(200);
                    }

                    LokiPoe.InGameState.PlaceCursorInSlotResult placeRes = LokiPoe.InGameState.PlaceCursorInSlotResult.None;
                    bool hasSlotItem = false;
                    try
                    {
                        placeRes = LokiPoe.InGameState.ReforgingBenchUi.PlaceCursorInSlot(slotEnum);
                        await Coroutine.Sleep(220);
                        hasSlotItem = LokiPoe.InGameState.ReforgingBenchUi.GetItemInSlot(slotEnum) != null;
                    }
                    catch (Exception ex)
                    {
                        Log.WarnFormat("[Poe2CraftingAndTownLogistics] ReforgingBenchUi slot {0} exception: {1}", slotEnum, ex.Message);
                        placedAll = false;
                        break;
                    }

                    if (placeRes != LokiPoe.InGameState.PlaceCursorInSlotResult.None && !hasSlotItem)
                    {
                        Log.WarnFormat("[Poe2CraftingAndTownLogistics] Failed to place ingredient into slot {0}: {1}",
                            slotEnum, placeRes);
                        placedAll = false;
                        break;
                    }

                    // Check if recipe is satisfied early
                    bool canReforgeNow = false;
                    try { canReforgeNow = LokiPoe.InGameState.ReforgingBenchUi.CanReforge(); } catch { }
                    if (canReforgeNow)
                        break;
                }

                // If cursor still holds any leftover items from a split stack or failed placement, return to inventory
                if (LokiPoe.InGameState.CursorItemOverlay.IsOpened || LokiPoe.InGameState.CursorItemOverlay.Item != null)
                {
                    mainCtrl.PlaceCursorInto();
                    await Coroutine.Sleep(200);
                }

                if (!placedAll)
                {
                    await ClearReforgingBenchSlotsAsync();
                    continue;
                }

                // Check CanReforge() method contract
                bool readyToReforge = false;
                try { readyToReforge = LokiPoe.InGameState.ReforgingBenchUi.CanReforge(); }
                catch (Exception ex)
                {
                    Log.WarnFormat("[Poe2CraftingAndTownLogistics] ReforgingBenchUi.CanReforge() exception: {0}", ex.Message);
                }

                if (readyToReforge)
                {
                    try
                    {
                        var reforgeRes = LokiPoe.InGameState.ReforgingBenchUi.Reforge();
                        Log.InfoFormat("[Poe2CraftingAndTownLogistics] ReforgingBenchUi.Reforge() -> {0}", reforgeRes);
                    }
                    catch (Exception ex)
                    {
                        Log.WarnFormat("[Poe2CraftingAndTownLogistics] ReforgingBenchUi.Reforge() exception: {0}", ex.Message);
                        await ClearReforgingBenchSlotsAsync();
                        return false;
                    }
                    await Coroutine.Sleep(450);

                    // Collect results
                    await ClearReforgingBenchSlotsAsync();
                    return true;
                }
                else
                {
                    Log.WarnFormat("[Poe2CraftingAndTownLogistics] CanReforge() returned false for recipe '{0}'. Clearing slots.",
                        recipe.Name);
                    await ClearReforgingBenchSlotsAsync();
                }
            }

            return false;
        }

        private static async Task ClearReforgingBenchSlotsAsync()
        {
            var mainCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;

            // Clear stuck cursor item first if present
            if ((LokiPoe.InGameState.CursorItemOverlay.IsOpened || LokiPoe.InGameState.CursorItemOverlay.Item != null) && mainCtrl != null)
            {
                Log.Info("[Poe2CraftingAndTownLogistics] Restoring stuck cursor item to main inventory...");
                mainCtrl.PlaceCursorInto();
                await Coroutine.Sleep(200);
            }

            for (int slotIdx = 0; slotIdx < 4; slotIdx++)
            {
                try
                {
                    var slotEnum = (LokiPoe.InGameState.ReforgingBenchUi.ReforgeSlotType)slotIdx;
                    if (LokiPoe.InGameState.ReforgingBenchUi.GetItemInSlot(slotEnum) != null)
                    {
                        LokiPoe.InGameState.ReforgingBenchUi.FastMoveFromSlot(slotEnum);
                        await Coroutine.Sleep(200);
                    }
                }
                catch { break; }
            }

            // Verify cursor is clear after clearing slots
            if ((LokiPoe.InGameState.CursorItemOverlay.IsOpened || LokiPoe.InGameState.CursorItemOverlay.Item != null) && mainCtrl != null)
            {
                mainCtrl.PlaceCursorInto();
                await Coroutine.Sleep(200);
            }
        }

        // =========================================================================
        // SECTION 2: MULTI-ACT TOWN LOGISTICS & TRANSITION HANDLING (FEATURE 24)
        // =========================================================================

        /// <summary>
        /// General town vendor sequence: Resolves dynamic vendor across Acts 1-4 and Hideouts,
        /// navigates within interaction range, opens trade dialogue, sells unwanted gear, and exits.
        /// </summary>
        public static async Task<bool> ExecuteTownVendorSequenceAsync(Func<Item, bool> shouldVendorPredicate)
        {
            // Mandatory opsec guard: never run town vendor sales in another player's hideout!
            if (LokiPoe.InGameState.IsLeaveHideoutButtonShowing)
            {
                Log.Info("[Poe2CraftingAndTownLogistics] In visiting hideout; bypassing town vendor logic.");
                return false;
            }

            // If NPCBuyWindowUi is already open, sell items
            if (LokiPoe.InGameState.NPCBuyWindowUi.IsOpened)
            {
                var inv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main);
                var mainCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
                if (inv?.Items == null || mainCtrl == null) return false;

                var toVendor = inv.Items.Where(i => i != null && i.IsValid && shouldVendorPredicate != null && shouldVendorPredicate(i)).ToList();
                if (toVendor.Count > 0)
                {
                    foreach (var it in toVendor)
                    {
                        Log.InfoFormat("[Poe2CraftingAndTownLogistics] FastMoving vendor candidate '{0}' ({1})...", it.Name, it.Rarity);
                        mainCtrl.FastMove(it.LocalId);
                        await Coroutine.Sleep(150);
                    }
                }

                Log.Info("[Poe2CraftingAndTownLogistics] Vendoring complete. Closing NPCBuyWindowUi.");
                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.NPCBuyWindowUi.IsOpened, 300, 1, "CraftingLogistics.VendorDone");
                return true;
            }

            // If NpcDialogUi is open, select trade conversation topic
            if (LokiPoe.InGameState.NpcDialogUi.IsOpened)
            {
                var converseRes = LokiPoe.InGameState.NpcDialogUi.BuyorSellItems();
                if (converseRes == LokiPoe.InGameState.ConverseResult.None)
                {
                    await Coroutine.Sleep(500);
                    return true;
                }

                var topics = LokiPoe.InGameState.NpcDialogUi.DialogEntries;
                var tradeTopic = topics?.FirstOrDefault(t =>
                    !string.IsNullOrEmpty(t.Text) && (
                    t.Text.Contains("Sell", StringComparison.OrdinalIgnoreCase) ||
                    t.Text.Contains("Disenchant", StringComparison.OrdinalIgnoreCase) ||
                    t.Text.Contains("Purchase", StringComparison.OrdinalIgnoreCase) ||
                    t.Text.Contains("Trade", StringComparison.OrdinalIgnoreCase)));

                if (tradeTopic != null)
                {
                    Log.InfoFormat("[Poe2CraftingAndTownLogistics] Selecting NPC trade topic '{0}'...", tradeTopic.Text);
                    LokiPoe.InGameState.NpcDialogUi.Converse(tradeTopic.Text, true);
                    await Coroutine.Sleep(500);
                    return true;
                }
            }

            // Locate vendor dynamically across acts
            var vendor = Poe2CampaignSpeedrunRouter.FindTownVendor();
            Vector2i targetPos = vendor != null ? vendor.Position : Poe2CampaignSpeedrunRouter.GetTownVendorDefaultPosition();

            if (LokiPoe.MyPosition.Distance(targetPos) > 16)
            {
                PlayerMoverManager.Current?.MoveTowards(targetPos);
                await Coroutine.Sleep(50);
                return true;
            }

            if (vendor != null)
            {
                Log.InfoFormat("[Poe2CraftingAndTownLogistics] Interacting with vendor '{0}' at {1}...", vendor.Name, vendor.Position);
                await Coroutines.InteractWith(vendor, false);
                await Coroutine.Sleep(500);
                return true;
            }

            return false;
        }

        /// <summary>
        /// Safe transition wrapper: ensures transition is targetable, approaches within range,
        /// and interacts with holdCtrl: false to prevent InstanceManagerUi popups.
        /// </summary>
        public static async Task<bool> TransitionToNextCampaignZoneAsync(NetworkObject transition)
        {
            return await Poe2CampaignSpeedrunRouter.InteractWithTransitionAsync(transition);
        }

        // =========================================================================
        // SECTION 3: STASH DUMP NORMAL FALLBACK & WISDOM RESTOCK (FEATURE 25)
        // =========================================================================

        /// <summary>
        /// Quad Dump Fallback: Deposits non-affinity items into a designated Quad "DUMP" tab.
        /// If no Quad "DUMP" tab is present, falls back safely to any Quad tab, or a designated Normal tab
        /// (InventoryTabType.Normal), so non-affinity items are not deposited into specialized tabs or whatever tab happens to be open.
        /// </summary>
        public static async Task<bool> ExecuteStashDumpWithFallbackAsync(IEnumerable<Item> itemsToDeposit = null)
        {
            if (!LokiPoe.InGameState.StashUi.IsOpened)
                return false;

            var inv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main);
            var mainCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
            if (inv?.Items == null || mainCtrl == null) return false;

            var stashTabs = LokiPoe.InstanceInfo.StashTabs;
            if (stashTabs == null || stashTabs.Count == 0) return false;

            // 1. Search for Quad "DUMP" tab
            var targetTab = stashTabs.FirstOrDefault(t => t.TabType == InventoryTabType.Quad &&
                                                          (t.DisplayName ?? string.Empty).IndexOf("DUMP", StringComparison.OrdinalIgnoreCase) >= 0);

            // 2. Fall back to any Quad tab
            if (targetTab == null)
            {
                targetTab = stashTabs.FirstOrDefault(t => t.TabType == InventoryTabType.Quad);
            }

            // 3. Fall back to a designated Normal tab (preferring name with DUMP, else first Normal tab)
            if (targetTab == null)
            {
                targetTab = stashTabs.FirstOrDefault(t => t.TabType == InventoryTabType.Normal &&
                                                          (t.DisplayName ?? string.Empty).IndexOf("DUMP", StringComparison.OrdinalIgnoreCase) >= 0) ??
                            stashTabs.FirstOrDefault(t => t.TabType == InventoryTabType.Normal);
            }

            if (targetTab != null)
            {
                var curTabInfo = LokiPoe.InGameState.StashUi.StashTabInfo;
                if (curTabInfo == null || curTabInfo.DisplayIndex != targetTab.DisplayIndex)
                {
                    Log.InfoFormat("[Poe2CraftingAndTownLogistics] Switching to Dump tab '{0}' (Index: {1}, Type: {2})...",
                        targetTab.DisplayName, targetTab.DisplayIndex, targetTab.TabType);

                    var switchRes = LokiPoe.InGameState.StashUi.TabControl.SwitchToTabMouse(targetTab.DisplayIndex);
                    await Coroutine.Sleep(300);

                    if (switchRes != SwitchToTabResult.None)
                    {
                        Log.WarnFormat("[Poe2CraftingAndTownLogistics] SwitchToTabMouse({0}) returned {1}",
                            targetTab.DisplayIndex, switchRes);
                    }
                }
            }
            else
            {
                Log.Warn("[Poe2CraftingAndTownLogistics] No Quad or Normal tab found for dump fallback! Aborting dump.");
                return false;
            }

            // Deposit items
            var toDeposit = itemsToDeposit != null
                ? itemsToDeposit.ToList()
                : inv.Items.Where(i => i != null && i.IsValid).ToList();

            foreach (var it in toDeposit)
            {
                if (it == null || !it.IsValid) continue;
                mainCtrl.FastMove(it.LocalId);
                await Coroutine.Sleep(120);
            }

            return true;
        }

        /// <summary>
        /// Automatically restocks Scrolls of Wisdom from the Stash Currency tab (or stash general storage)
        /// when player inventory count falls to or below minCountFloor.
        /// </summary>
        public static async Task<bool> RestockWisdomScrollsFromStashAsync(int minCountFloor = 5, int targetStackSize = 40)
        {
            if (!LokiPoe.InGameState.StashUi.IsOpened)
                return false;

            var inv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main);
            var mainCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
            if (inv?.Items == null || mainCtrl == null) return false;

            int currentWisdomCount = inv.Items
                .Where(i => i != null && i.IsValid && (i.Name ?? string.Empty).Equals("Scroll of Wisdom", StringComparison.OrdinalIgnoreCase))
                .Sum(i => i.StackCount);

            if (currentWisdomCount > minCountFloor)
                return false; // Sufficient scrolls

            Log.InfoFormat("[Poe2CraftingAndTownLogistics] Inventory Wisdom Scrolls low ({0} <= {1}). Restocking from Stash...",
                currentWisdomCount, minCountFloor);

            // 1. Ensure Currency tab is active before reading CurrencyTab.ScrollOfWisdom
            if (LokiPoe.InGameState.StashUi.StashTabInfo?.TabType != InventoryTabType.Currency)
            {
                var stashTabs = LokiPoe.InstanceInfo.StashTabs;
                var currTab = stashTabs?.FirstOrDefault(t => t != null && t.TabType == InventoryTabType.Currency);
                if (currTab != null)
                {
                    LokiPoe.InGameState.StashUi.TabControl?.SwitchToTabMouse(currTab.DisplayIndex);
                    await Coroutine.Sleep(350);
                }
            }

            if (LokiPoe.InGameState.StashUi.StashTabInfo?.TabType == InventoryTabType.Currency)
            {
                var currencyTabScrollControl = LokiPoe.InGameState.StashUi.CurrencyTab.ScrollOfWisdom;
                if (currencyTabScrollControl != null && currencyTabScrollControl.HasCustomTabOverride)
                {
                    var customItem = currencyTabScrollControl.CustomTabItem;
                    if (customItem != null && customItem.StackCount > 0)
                    {
                        Log.InfoFormat("[Poe2CraftingAndTownLogistics] Withdrawing 1 stack of Wisdom Scrolls from StashUi.CurrencyTab (available: {0})...",
                            customItem.StackCount);

                        currencyTabScrollControl.FastMove();
                        await Coroutine.Sleep(300);
                        return true;
                    }
                }
            }

            // 3. Fallback: Search any stash tab for Scroll of Wisdom
            var allStashItems = LokiPoe.InGameState.StashUi.AllItems;
            var stashScroll = allStashItems?.FirstOrDefault(i => i != null && i.IsValid &&
                (i.Name ?? string.Empty).Equals("Scroll of Wisdom", StringComparison.OrdinalIgnoreCase));

            if (stashScroll != null)
            {
                var stashControl = LokiPoe.InGameState.StashUi.InventoryControl;
                if (stashControl != null)
                {
                    stashControl.FastMove(stashScroll.LocalId);
                    await Coroutine.Sleep(300);
                    return true;
                }
            }

            Log.Warn("[Poe2CraftingAndTownLogistics] No Scroll of Wisdom found in Stash to restock!");
            return false;
        }

        // =========================================================================
        // SECTION 4: DPB2 0.4.5.104+ SDK FEATURE INTEGRATIONS (FEATURE 26)
        // =========================================================================

        /// <summary>
        /// Reads metadata directly from item.Components.UltimatumKeyComponent without hovering or opening UI tooltips,
        /// and computes comprehensive value and tier scoring.
        /// </summary>
        public static double ScoreInscribedUltimatum(
            Item item,
            out int areaLevel,
            out int trials,
            out UltimatumTrialHint hint,
            out string tierGrade)
        {
            areaLevel = 0;
            trials = 0;
            hint = UltimatumTrialHint.None;
            tierGrade = "Invalid";

            if (item == null || !item.IsValid)
                return 0.0;

            var keyComp = item.Components?.UltimatumKeyComponent;
            if (keyComp == null)
                return 0.0;

            areaLevel = keyComp.AreaLevel;
            trials = keyComp.NumberOfTrials;
            hint = keyComp.TrialHint;

            // Scoring math:
            // Area level base weight: Endgame (80+) = 100, Mid-Tier (75+) = 75, Entry (68+) = 50, Early = 25
            double levelScore = areaLevel >= 80 ? 100.0 : (areaLevel >= 75 ? 75.0 : (areaLevel >= 68 ? 50.0 : 25.0));

            // Trials multiplier: 10 trials is max reward scaling
            double trialMultiplier = 1.0 + (trials * 0.12);

            // Trial Hint bonus (Deadly / Victorious have high-value reward tables)
            double hintBonus = 0.0;
            switch (hint)
            {
                case UltimatumTrialHint.Deadly:
                    hintBonus = 60.0;
                    break;
                case UltimatumTrialHint.Victorious:
                    hintBonus = 40.0;
                    break;
                case UltimatumTrialHint.Cowardly:
                    hintBonus = 15.0;
                    break;
            }

            double totalScore = (levelScore * trialMultiplier) + hintBonus;

            if (totalScore >= 160.0)
                tierGrade = "T1_Deadly_Endgame";
            else if (totalScore >= 110.0)
                tierGrade = "T2_High_Value";
            else if (totalScore >= 70.0)
                tierGrade = "T3_Standard";
            else
                tierGrade = "T4_Low_Level";

            return totalScore;
        }

        /// <summary>
        /// Resolves RelicStashCategory from an item's Name or Metadata.
        /// </summary>
        public static RelicStashCategory ResolveRelicCategory(Item item)
        {
            if (item == null || !item.IsValid)
                return RelicStashCategory.Unknown;

            if (item.Rarity == Rarity.Unique)
                return RelicStashCategory.UniqueRelics;

            string name = item.Name ?? string.Empty;
            string meta = item.Metadata ?? string.Empty;

            if (name.Contains("Urn", StringComparison.OrdinalIgnoreCase) || meta.Contains("Urn", StringComparison.OrdinalIgnoreCase))
                return RelicStashCategory.UrnRelic;
            if (name.Contains("Amphora", StringComparison.OrdinalIgnoreCase) || meta.Contains("Amphora", StringComparison.OrdinalIgnoreCase))
                return RelicStashCategory.AmphoraRelic;
            if (name.Contains("Vase", StringComparison.OrdinalIgnoreCase) || meta.Contains("Vase", StringComparison.OrdinalIgnoreCase))
                return RelicStashCategory.VaseRelic;
            if (name.Contains("Seal", StringComparison.OrdinalIgnoreCase) || meta.Contains("Seal", StringComparison.OrdinalIgnoreCase))
                return RelicStashCategory.SealRelic;
            if (name.Contains("Coffer", StringComparison.OrdinalIgnoreCase) || meta.Contains("Coffer", StringComparison.OrdinalIgnoreCase))
                return RelicStashCategory.CofferRelic;
            if (name.Contains("Tapestry", StringComparison.OrdinalIgnoreCase) || meta.Contains("Tapestry", StringComparison.OrdinalIgnoreCase))
                return RelicStashCategory.TapestryRelic;
            if (name.Contains("Incense", StringComparison.OrdinalIgnoreCase) || meta.Contains("Incense", StringComparison.OrdinalIgnoreCase))
                return RelicStashCategory.IncenseRelic;

            return RelicStashCategory.Locker;
        }

        /// <summary>
        /// Safely stashes a Relic item into Personal StashUi.RelicTab or GuildStashUi.RelicTab.
        /// Always reacquires RelicTab.InventoryControl after changing tab, category, or page,
        /// and treats RelicStashCategoryInfo.ItemCount == null as unavailable, never as 0.
        /// </summary>
        public static async Task<bool> StashRelicItemAsync(Item relicItem, bool isGuildStash = false)
        {
            if (relicItem == null || !relicItem.IsValid)
                return false;

            if (!LokiPoe.InGameState.StashUi.IsOpened && !LokiPoe.InGameState.GuildStashUi.IsOpened)
                return false;

            var category = ResolveRelicCategory(relicItem);
            if (category == RelicStashCategory.Unknown)
                category = RelicStashCategory.Locker;

            Log.InfoFormat("[Poe2CraftingAndTownLogistics] Stashing Relic '{0}' into category {1} (Guild: {2})...",
                relicItem.Name, category, isGuildStash);

            if (!isGuildStash)
            {
                // Switch to Relic tab first
                var stashTabs = LokiPoe.InstanceInfo.StashTabs;
                var relicTab = stashTabs?.FirstOrDefault(t => t.TabType == InventoryTabType.RelicStash);
                if (relicTab == null)
                {
                    Log.Warn("[Poe2CraftingAndTownLogistics] No Relic tab (InventoryTabType.RelicStash) found in personal stash!");
                    return false;
                }

                var curTabInfo = LokiPoe.InGameState.StashUi.StashTabInfo;
                if (curTabInfo == null || curTabInfo.DisplayIndex != relicTab.DisplayIndex)
                {
                    Log.InfoFormat("[Poe2CraftingAndTownLogistics] Switching to personal Relic tab '{0}' (DisplayIndex: {1})...",
                        relicTab.DisplayName, relicTab.DisplayIndex);

                    var switchRes = LokiPoe.InGameState.StashUi.TabControl.SwitchToTabMouse(relicTab.DisplayIndex);
                    await Coroutine.Sleep(300);

                    if (switchRes != SwitchToTabResult.None)
                    {
                        Log.WarnFormat("[Poe2CraftingAndTownLogistics] SwitchToTabMouse({0}) returned {1}",
                            relicTab.DisplayIndex, switchRes);
                    }
                }

                // Personal RelicTab
                var categories = LokiPoe.InGameState.StashUi.RelicTab.Categories;
                var catInfo = categories?.FirstOrDefault(c => c.Category == category);

                // SDK Contract: treat ItemCount == null as unavailable, never as 0!
                if (catInfo == null || catInfo.ItemCount == null)
                {
                    Log.WarnFormat("[Poe2CraftingAndTownLogistics] Category {0} is unavailable in personal RelicTab (ItemCount is null).", category);
                    return false;
                }

                if (LokiPoe.InGameState.StashUi.RelicTab.SelectedCategory != category)
                {
                    LokiPoe.InGameState.StashUi.RelicTab.SelectCategory(category);
                    await Coroutine.Sleep(250);
                }

                // Mandatory Contract: Always reacquire RelicTab.InventoryControl after category/tab change!
                var relicInvCtrl = LokiPoe.InGameState.StashUi.RelicTab.InventoryControl;
                if (relicInvCtrl == null)
                {
                    Log.Warn("[Poe2CraftingAndTownLogistics] Reacquired RelicTab.InventoryControl is null!");
                    return false;
                }

                // Check pagination if current page has no room
                int curPage = LokiPoe.InGameState.StashUi.RelicTab.SelectedPage;
                int pageCount = LokiPoe.InGameState.StashUi.RelicTab.PageCount;
                if (relicInvCtrl.Inventory?.Items?.Count >= 24 && curPage < pageCount - 1)
                {
                    Log.InfoFormat("[Poe2CraftingAndTownLogistics] Page {0} full; advancing to page {1}...", curPage, curPage + 1);
                    LokiPoe.InGameState.StashUi.RelicTab.SelectPage(curPage + 1);
                    await Coroutine.Sleep(250);

                    // Reacquire again after page change
                    relicInvCtrl = LokiPoe.InGameState.StashUi.RelicTab.InventoryControl;
                }

                // Deposit item
                var mainCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
                if (mainCtrl != null && relicInvCtrl != null)
                {
                    mainCtrl.FastMove(relicItem.LocalId);
                    await Coroutine.Sleep(150);
                    return true;
                }
            }
            else
            {
                // Switch to Guild Relic tab first if present
                var guildTabs = LokiPoe.InstanceInfo.GuildStashTabs;
                var relicTab = guildTabs?.FirstOrDefault(t => t.TabType == InventoryTabType.RelicStash);
                if (relicTab != null)
                {
                    var curTabInfo = LokiPoe.InGameState.GuildStashUi.StashTabInfo;
                    if (curTabInfo == null || curTabInfo.DisplayIndex != relicTab.DisplayIndex)
                    {
                        Log.InfoFormat("[Poe2CraftingAndTownLogistics] Switching to guild Relic tab '{0}' (DisplayIndex: {1})...",
                            relicTab.DisplayName, relicTab.DisplayIndex);

                        var switchRes = LokiPoe.InGameState.GuildStashUi.TabControl.SwitchToTabMouse(relicTab.DisplayIndex);
                        await Coroutine.Sleep(300);

                        if (switchRes != SwitchToTabResult.None)
                        {
                            Log.WarnFormat("[Poe2CraftingAndTownLogistics] Guild SwitchToTabMouse({0}) returned {1}",
                                relicTab.DisplayIndex, switchRes);
                        }
                    }
                }

                // Guild RelicTab
                var categories = LokiPoe.InGameState.GuildStashUi.RelicTab.Categories;
                var catInfo = categories?.FirstOrDefault(c => c.Category == category);

                if (catInfo == null || catInfo.ItemCount == null)
                {
                    Log.WarnFormat("[Poe2CraftingAndTownLogistics] Category {0} is unavailable in guild RelicTab (ItemCount is null).", category);
                    return false;
                }

                if (LokiPoe.InGameState.GuildStashUi.RelicTab.SelectedCategory != category)
                {
                    LokiPoe.InGameState.GuildStashUi.RelicTab.SelectCategory(category);
                    await Coroutine.Sleep(250);
                }

                var relicInvCtrl = LokiPoe.InGameState.GuildStashUi.RelicTab.InventoryControl;
                if (relicInvCtrl == null) return false;

                // Handle pagination for guild relic tab as well
                int curPage = LokiPoe.InGameState.GuildStashUi.RelicTab.SelectedPage;
                int pageCount = LokiPoe.InGameState.GuildStashUi.RelicTab.PageCount;
                if (relicInvCtrl.Inventory?.Items?.Count >= 24 && curPage < pageCount - 1)
                {
                    Log.InfoFormat("[Poe2CraftingAndTownLogistics] Guild Relic page {0} full; advancing to page {1}...", curPage, curPage + 1);
                    LokiPoe.InGameState.GuildStashUi.RelicTab.SelectPage(curPage + 1);
                    await Coroutine.Sleep(250);

                    relicInvCtrl = LokiPoe.InGameState.GuildStashUi.RelicTab.InventoryControl;
                }

                var mainCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
                if (mainCtrl != null && relicInvCtrl != null)
                {
                    mainCtrl.FastMove(relicItem.LocalId);
                    await Coroutine.Sleep(150);
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Sockets Precursor Tablets into AtlasMapDeviceUi.
        /// Detects City-biome towers unlocking the 4th tablet slot, populates and manages
        private static Vector2i _lastTabletAttemptNodeCoord = Vector2i.Zero;
        private static readonly HashSet<int> _rejectedTabletIdsOnNode = new HashSet<int>();

        private static async Task RestoreCursorItemToMainInventoryAsync(InventoryControlWrapper mainCtrl)
        {
            if (!LokiPoe.InGameState.CursorItemOverlay.IsOpened && LokiPoe.InGameState.CursorItemOverlay.Item == null)
                return;

            if (!LokiPoe.InGameState.InventoryUi.IsOpened)
            {
                LokiPoe.Input.SimulateKeyEvent(LokiPoe.Input.Binding.open_inventory_panel, true, false, false);
                for (int w = 0; w < 6; w++)
                {
                    await Coroutine.Sleep(100);
                    if (LokiPoe.InGameState.InventoryUi.IsOpened)
                        break;
                }
            }

            mainCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main ?? mainCtrl;
            if (mainCtrl?.Inventory == null)
                return;

            for (int attempt = 0; attempt < 3; attempt++)
            {
                var cursorItem = LokiPoe.InGameState.CursorItemOverlay.Item;
                if (!LokiPoe.InGameState.CursorItemOverlay.IsOpened && cursorItem == null)
                    return;

                var sz = cursorItem?.Size ?? new Vector2i(1, 1);
                if (sz.X <= 0 || sz.Y <= 0)
                    sz = new Vector2i(1, 1);

                if (mainCtrl.Inventory.CanFitItem(sz, out int col, out int row))
                {
                    mainCtrl.PlaceCursorInto(col, row, false, true);
                    await Coroutine.Sleep(200);
                }
                else
                {
                    break;
                }
            }
        }

        private static double GetBiomeTabletSynergyBonus(AtlasPanel2.BiomeEnum? biome, string typeKey)
        {
            if (!biome.HasValue || string.IsNullOrWhiteSpace(typeKey))
                return 0.0;

            if (AtlasProgressionService.IsCityBiome(biome.Value))
            {
                // City biomes gain +% Tablet Explicit Modifier Effect and 4th slot scaling
                return typeKey.Equals("Overseer", StringComparison.OrdinalIgnoreCase) ||
                       typeKey.Equals("Breach", StringComparison.OrdinalIgnoreCase) ||
                       typeKey.Equals("Delirium", StringComparison.OrdinalIgnoreCase) ||
                       typeKey.Equals("Ritual", StringComparison.OrdinalIgnoreCase) ||
                       typeKey.Equals("Expedition", StringComparison.OrdinalIgnoreCase) ||
                       typeKey.Equals("Abyss", StringComparison.OrdinalIgnoreCase) ||
                       typeKey.Equals("Irradiated", StringComparison.OrdinalIgnoreCase)
                    ? 150.0
                    : 50.0;
            }

            switch (biome.Value)
            {
                case AtlasPanel2.BiomeEnum.Swamp:
                case AtlasPanel2.BiomeEnum.Desert:
                    // Swamp scales Boss/Unique Rarity & Effectiveness; Desert scales single Rare Effectiveness
                    if (typeKey.Equals("Overseer", StringComparison.OrdinalIgnoreCase) ||
                        typeKey.Equals("Irradiated", StringComparison.OrdinalIgnoreCase))
                        return 200.0;
                    break;

                case AtlasPanel2.BiomeEnum.Grass:
                case AtlasPanel2.BiomeEnum.Forest:
                    // High pack size, Azmeri Spirits, and Summoning Circles pair well with pack-density mechanics
                    if (typeKey.Equals("Breach", StringComparison.OrdinalIgnoreCase) ||
                        typeKey.Equals("Ritual", StringComparison.OrdinalIgnoreCase) ||
                        typeKey.Equals("Delirium", StringComparison.OrdinalIgnoreCase))
                        return 150.0;
                    break;

                case AtlasPanel2.BiomeEnum.Water:
                case AtlasPanel2.BiomeEnum.Mountain:
                    if (typeKey.Equals("Expedition", StringComparison.OrdinalIgnoreCase) ||
                        typeKey.Equals("Irradiated", StringComparison.OrdinalIgnoreCase) ||
                        typeKey.Equals("Overseer", StringComparison.OrdinalIgnoreCase))
                        return 150.0;
                    break;
            }

            return 0.0;
        }

        /// <summary>
        /// Priority 4: 4-Slot Precursor Tablet &amp; City-Biome Tower Manager.
        /// Detects City-biome / unlocked slots in AtlasMapDeviceUi, filters out tablets whose mechanic
        /// is already natively present on the selected AtlasNode, sockets via FastMove (with safe grid
        /// cursor restoration fallback), and guarantees CursorItemOverlay is 100% cleared before return.
        /// </summary>
        public static async Task<bool> ManageAndSocketAtlasTabletsAsync(
            List<Item> inventoryTablets = null,
            bool requireFullSet = false,
            Vector2i? activeNodeCoord = null)
        {
            if (!LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.IsOpened)
                return false;

            Vector2i nodeKey = activeNodeCoord ?? LokiPoe.InGameState.AtlasUi.CurrenctAtlasNodeCoordinates;
            if (nodeKey != _lastTabletAttemptNodeCoord)
            {
                _lastTabletAttemptNodeCoord = nodeKey;
                _rejectedTabletIdsOnNode.Clear();
            }

            // Detect City-biome tower: unlocks 4th tablet slot!
            string biome = LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.Biome ?? string.Empty;
            string mapName = LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.MapName ?? string.Empty;
            bool isCityBiome = biome.IndexOf("City", StringComparison.OrdinalIgnoreCase) >= 0 ||
                               mapName.IndexOf("City", StringComparison.OrdinalIgnoreCase) >= 0 ||
                               LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.IsTableSlot4Enabled;

            Log.InfoFormat("[Poe2CraftingAndTownLogistics] AtlasMapDeviceUi opened: Map='{0}', Biome='{1}', CityBiome={2}",
                mapName, biome, isCityBiome);

            // Populate all enabled tablet slots
            var activeSlotControls = new List<Tuple<int, InventoryControlWrapper>>();

            if (LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.IsTableSlot1Enabled && LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.TabletSlot1_InventoryControl != null)
                activeSlotControls.Add(Tuple.Create(1, LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.TabletSlot1_InventoryControl));
            if (LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.IsTableSlot2Enabled && LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.TabletSlot2_InventoryControl != null)
                activeSlotControls.Add(Tuple.Create(2, LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.TabletSlot2_InventoryControl));
            if (LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.IsTableSlot3Enabled && LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.TabletSlot3_InventoryControl != null)
                activeSlotControls.Add(Tuple.Create(3, LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.TabletSlot3_InventoryControl));
            if (LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.IsTableSlot4Enabled && LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.TabletSlot4_InventoryControl != null)
                activeSlotControls.Add(Tuple.Create(4, LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.TabletSlot4_InventoryControl));

            // Determine how many tablet slots the currently slotted Waystone actually unlocks in PoE2 reworked Endgame:
            // Normal/0-mod Waystone unlocks at most 1 slot (if map bonus met), Magic/Rare scales with mod count, capped by activeSlotControls.
            int slottedWsModCount = 0;
            try
            {
                var slottedWs = LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.Waystone_InventoryControl?.Inventory?.Items
                    ?.FirstOrDefault(w => w != null && w.IsValid && WaystoneManager.IsWaystone(w));
                if (slottedWs != null)
                    slottedWsModCount = slottedWs.Affixes?.Count() ?? 0;
            }
            catch { }

            int maxUnlockedByWaystone = isCityBiome ? 4 : (slottedWsModCount >= 6 ? 3 : (slottedWsModCount >= 3 ? 2 : 1));
            if (activeSlotControls.Count == 0)
            {
                Log.DebugFormat(
                    "[Poe2CraftingAndTownLogistics] No enabled tablet slots on AtlasMapDeviceUi (Map='{0}', SlottedWaystoneMods={1}, Slot1..4={2}/{3}/{4}/{5}).",
                    mapName,
                    slottedWsModCount,
                    LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.IsTableSlot1Enabled,
                    LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.IsTableSlot2Enabled,
                    LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.IsTableSlot3Enabled,
                    LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.IsTableSlot4Enabled);
                return false;
            }

            var emptySlots = activeSlotControls
                .Take(Math.Max(1, maxUnlockedByWaystone))
                .Where(s => s.Item2.Inventory?.Items == null || s.Item2.Inventory.Items.Count == 0)
                .ToList();

            if (emptySlots.Count == 0)
            {
                Log.InfoFormat("[Poe2CraftingAndTownLogistics] All {0} usable tablet slot(s) in AtlasMapDeviceUi are already populated (SlottedWaystoneMods={1}).",
                    Math.Min(activeSlotControls.Count, Math.Max(1, maxUnlockedByWaystone)), slottedWsModCount);
                return true;
            }

            // Inspect native mechanics already present on the selected AtlasNode (PoE2 forbids duplicate mechanic tablets!)
            var nativeNodeMechanics = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            AtlasPanel2.BiomeEnum? targetNodeBiome = null;
            void CollectNativeMechanicsText(string raw)
            {
                if (string.IsNullOrWhiteSpace(raw))
                    return;

                foreach (string tKey in TabletManager.AllTabletTypes)
                {
                    if (raw.Contains(tKey, StringComparison.OrdinalIgnoreCase))
                        nativeNodeMechanics.Add(tKey);
                }
                if (raw.Contains("Boss", StringComparison.OrdinalIgnoreCase))
                    nativeNodeMechanics.Add("Overseer");
                if (raw.Contains("Incursion", StringComparison.OrdinalIgnoreCase))
                    nativeNodeMechanics.Add("Temple");
            }
            try
            {
                if (activeNodeCoord.HasValue)
                {
                    var targetNode = LokiPoe.InGameState.AtlasUi.UsableAtlasNodes?.FirstOrDefault(n => n != null && n.Coordinate == activeNodeCoord.Value)
                        ?? LokiPoe.InGameState.AtlasUi.AtlasNodes?.FirstOrDefault(n => n != null && n.Coordinate == activeNodeCoord.Value);
                    if (targetNode != null)
                    {
                        try { targetNodeBiome = targetNode.Biome; } catch { }
                        if (targetNode.IsIrradiated)
                            nativeNodeMechanics.Add("Irradiated");
                        try
                        {
                            if (targetNode.Content != null)
                            {
                                foreach (var c in targetNode.Content)
                                {
                                    if (c == null) continue;
                                    CollectNativeMechanicsText((c.Name ?? string.Empty) + " " + (c.Id ?? string.Empty) + " " + (c.Description ?? string.Empty) + " " + c);
                                }
                            }
                        }
                        catch { }
                        try
                        {
                            if (targetNode.NodeStats != null)
                            {
                                foreach (var kvp in targetNode.NodeStats)
                                {
                                    if (kvp.Value <= 0) continue;
                                    CollectNativeMechanicsText(kvp.Key.ToString());
                                }
                            }
                        }
                        catch { }
                        try
                        {
                            if (targetNode.DeliriumFogPercent is > 0)
                                CollectNativeMechanicsText("Delirium");
                        }
                        catch { }
                        try
                        {
                            var icon = targetNode.AtlasOverNodeIcon;
                            if (icon != null && icon.IsVisible && icon.FullTooltip != null)
                            {
                                foreach (var tip in icon.FullTooltip)
                                    CollectNativeMechanicsText(tip);
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }

            // Gather candidate tablets from player inventory (Item.Class == "TowerAugmentation" via TabletManager.IsTablet)
            if (!LokiPoe.InGameState.InventoryUi.IsOpened)
            {
                LokiPoe.Input.SimulateKeyEvent(LokiPoe.Input.Binding.open_inventory_panel, true, false, false);
                for (int w = 0; w < 6; w++)
                {
                    await Coroutine.Sleep(120);
                    if (LokiPoe.InGameState.InventoryUi.IsOpened)
                        break;
                }
            }

            var inv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main);
            var mainCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
            var rawItems = mainCtrl?.Inventory?.Items ?? inv?.Items;
            if (rawItems == null || mainCtrl == null) return false;

            await RestoreCursorItemToMainInventoryAsync(mainCtrl);

            var candidates = (inventoryTablets ?? rawItems)
                .Where(i => TabletManager.IsTablet(i) &&
                            i.IsIdentified &&
                            !_rejectedTabletIdsOnNode.Contains(i.LocalId))
                .ToList();

            if (candidates.Count == 0)
            {
                Log.Info("[Poe2CraftingAndTownLogistics] No eligible Precursor Tablets in inventory to socket on this node.");
                return false;
            }

            // Track already-slotted tablet types in active slots + native node mechanics so we never conflict or duplicate
            var alreadySlottedTypes = new HashSet<string>(nativeNodeMechanics, StringComparer.OrdinalIgnoreCase);
            foreach (var slot in activeSlotControls)
            {
                var existing = slot.Item2.Inventory?.Items?.FirstOrDefault(TabletManager.IsTablet);
                if (existing != null)
                    alreadySlottedTypes.Add(TabletManager.GetTabletTypeKey(existing));
            }

            var baseCounts = candidates
                .GroupBy(c => c.Name ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

            // Score candidate tablets via Poe2LootTriageEngine and TabletManager.GetRemainingUses
            var allScored = candidates.Select(c =>
            {
                string typeKey = TabletManager.GetTabletTypeKey(c);
                double score = Poe2LootTriageEngine.EvaluatePrecursorTabletScore(c, out _, out _, out bool shouldReforgeThreeToOne);
                score += GetBiomeTabletSynergyBonus(targetNodeBiome, typeKey);
                int runsRemaining = TabletManager.GetRemainingUses(c);
                bool isDeliriumTablet = string.Equals(typeKey, "Delirium", StringComparison.OrdinalIgnoreCase);
                if (ForbiddenRitesSettings.Instance.PrioritizeDeliriumDecanterUnlock && isDeliriumTablet)
                {
                    score += 5000.0;
                    shouldReforgeThreeToOne = false;
                }
                bool holdForThreeToOne = shouldReforgeThreeToOne && !c.IsCorrupted &&
                                         baseCounts.TryGetValue(c.Name ?? string.Empty, out int cnt) && cnt >= 3;

                return new
                {
                    Item = c,
                    TypeKey = typeKey,
                    Score = Math.Max(1.0, score),
                    RunsRemaining = runsRemaining,
                    ShouldReforge = holdForThreeToOne
                };
            }).ToList();

            var scoredCandidates = allScored
                .Where(x => !x.ShouldReforge && !alreadySlottedTypes.Contains(x.TypeKey))
                .OrderByDescending(x => x.Score)
                .ToList();

            if (scoredCandidates.Count == 0)
            {
                if (nativeNodeMechanics.Count > 0)
                {
                    Log.InfoFormat("[Poe2CraftingAndTownLogistics] Skipping inventory tablets because node '{0}' already has native mechanic(s): [{1}].",
                        mapName, string.Join(", ", nativeNodeMechanics));
                }
                else
                {
                    Log.Info("[Poe2CraftingAndTownLogistics] No non-conflicting precursor tablets available for socketing.");
                }
                return false;
            }

            bool isJuicedTargetNode = isCityBiome ||
                (targetNodeBiome.HasValue && AtlasProgressionService.IsCurrencyRichBiome(targetNodeBiome.Value));
            try
            {
                if (!isJuicedTargetNode && activeNodeCoord.HasValue)
                {
                    var jNode = LokiPoe.InGameState.AtlasUi.UsableAtlasNodes?.FirstOrDefault(n => n != null && n.Coordinate == activeNodeCoord.Value)
                        ?? LokiPoe.InGameState.AtlasUi.AtlasNodes?.FirstOrDefault(n => n != null && n.Coordinate == activeNodeCoord.Value);
                    if (jNode != null)
                    {
                        isJuicedTargetNode = jNode.IsCorruptedNexus ||
                                             jNode.ExtraAtlasPassiveGranted > 0 ||
                                             jNode.IsUnique ||
                                             jNode.IsIrradiated ||
                                             jNode.IsCorrupted ||
                                             (jNode.Content != null && jNode.Content.Any(c =>
                                                 !string.IsNullOrEmpty(c?.Id) && !c.IsAncientModifier &&
                                                 (c.Id.Contains("Boss", StringComparison.OrdinalIgnoreCase) ||
                                                  c.Id.Contains("Nexus", StringComparison.OrdinalIgnoreCase) ||
                                                  c.Id.Contains("Delirium", StringComparison.OrdinalIgnoreCase) ||
                                                  c.Id.Contains("Breach", StringComparison.OrdinalIgnoreCase) ||
                                                  c.Id.Contains("Ritual", StringComparison.OrdinalIgnoreCase) ||
                                                  c.Id.Contains("Expedition", StringComparison.OrdinalIgnoreCase) ||
                                                  c.Id.Contains("Abyss", StringComparison.OrdinalIgnoreCase)))) ||
                                             (jNode.Content != null && jNode.Content.Any(c =>
                                                 (c?.Name ?? c?.ToString() ?? string.Empty).Contains("Boss", StringComparison.OrdinalIgnoreCase) ||
                                                 (c?.Name ?? c?.ToString() ?? string.Empty).Contains("Nexus", StringComparison.OrdinalIgnoreCase)));
                    }
                }
            }
            catch { }

            double topScore = scoredCandidates.First().Score;
            double toleranceThreshold = topScore * 0.85; // 15% tolerance

            // Rule 18: Treat tablets within 15% of top weight as equal, prioritize fewest remaining map runs & distinct types.
            // Save highest-scoring Tablets for Juiced nodes (Boss/Nexus/Irradiated/Corrupted/Multi-Mechanic) and burn lower-score Tablets on plain travel nodes.
            var orderedPool = (isJuicedTargetNode
                ? scoredCandidates
                    .OrderByDescending(x => !alreadySlottedTypes.Contains(x.TypeKey) ? 1 : 0)
                    .ThenByDescending(x => x.Score >= toleranceThreshold ? 1 : 0)
                    .ThenBy(x => x.RunsRemaining)
                    .ThenByDescending(x => x.Score)
                : scoredCandidates
                    .OrderByDescending(x => !alreadySlottedTypes.Contains(x.TypeKey) ? 1 : 0)
                    .ThenBy(x => x.RunsRemaining)
                    .ThenBy(x => x.Score))
                .ToList();

            var prioritizedTablets = new List<Item>();
            var chosenTypes = new HashSet<string>(alreadySlottedTypes, StringComparer.OrdinalIgnoreCase);
            foreach (var entry in orderedPool)
            {
                if (chosenTypes.Add(entry.TypeKey))
                    prioritizedTablets.Add(entry.Item);
            }

            if (prioritizedTablets.Count < emptySlots.Count && requireFullSet)
            {
                Log.Warn("[Poe2CraftingAndTownLogistics] requireFullSet is true; aborting partial tablet socketing.");
                return false;
            }

            int CountTotalSlottedTablets()
            {
                int total = 0;
                foreach (var s in activeSlotControls)
                    total += s.Item2.Inventory?.Items?.Count ?? 0;
                return total;
            }

            // Socket tablets via MP2 FastMove (Ctrl+Click) from InventoryControl_Main so rejected/locked slots never strand a tablet on the cursor!
            int socketedCount = 0;
            int consecutiveRejections = 0;
            for (int i = 0; i < prioritizedTablets.Count && socketedCount < emptySlots.Count; i++)
            {
                var slotInfo = emptySlots[socketedCount];
                var tablet = prioritizedTablets[i];
                int tabletLocalId = tablet.LocalId;
                Vector2i tabletPos = tablet.LocationTopLeft;
                string tabletName = tablet.FullName ?? tablet.Name ?? "Tablet";
                int beforeTotal = CountTotalSlottedTablets();

                Log.InfoFormat("[Poe2CraftingAndTownLogistics] Socketing Precursor Tablet '{0}' ({1}) into Atlas TabletSlot{2} via FastMove...",
                    tabletName, tablet.Rarity, slotInfo.Item1);

                var fmRes = mainCtrl.FastMove(tabletLocalId);
                await Coroutine.Sleep(300);

                bool movedOutOfMain = (mainCtrl.Inventory?.FindItemByPos(tabletPos) == null) &&
                                      !LokiPoe.InGameState.CursorItemOverlay.IsOpened &&
                                      LokiPoe.InGameState.CursorItemOverlay.Item == null;
                int afterTotal = CountTotalSlottedTablets();
                if (movedOutOfMain || afterTotal > beforeTotal)
                {
                    socketedCount++;
                    consecutiveRejections = 0;
                    continue;
                }

                Log.InfoFormat("[Poe2CraftingAndTownLogistics] AtlasMapDeviceUi rejected '{0}' on node '{1}' (FastMove={2}); leaving safely in backpack and skipping on this node.",
                    tabletName, mapName, fmRes);
                _rejectedTabletIdsOnNode.Add(tabletLocalId);
                await RestoreCursorItemToMainInventoryAsync(mainCtrl);
                consecutiveRejections++;
                if (consecutiveRejections >= 2)
                    break;
            }

            await RestoreCursorItemToMainInventoryAsync(mainCtrl);
            Log.InfoFormat("[Poe2CraftingAndTownLogistics] Successfully socketed {0} tablet(s) into AtlasMapDeviceUi.", socketedCount);
            return socketedCount > 0;
        }
    }
}
