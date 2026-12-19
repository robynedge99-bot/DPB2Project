using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DreamPoeBot.Common;
using DreamPoeBot.Loki.Game.GameData;
using ForbiddenRitesSuite.Bot;
using ForbiddenRitesSuite.Mover;
using ForbiddenRitesSuite.Routine;
using Newtonsoft.Json;
using Xunit;
using BotImpl = ForbiddenRitesSuite.Bot.ForbiddenRitesBot;
using BotViewportNormalizer = ForbiddenRitesBot.ViewportClickNormalizer;
using MoverViewportNormalizer = ForbiddenRitesSuite.Mover.ViewportClickNormalizer;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace ForbiddenRitesSuite.Tests
{
    [Collection("WaystoneManagerState")]
    public class ChallengerGameplayProbesTests
    {
        // =====================================================================
        // 1. GenericBuildRotationPlan & SelectGenericRotationAction Probes
        // =====================================================================

        [Fact]
        public void GenericBuildRotationPlan_EmptyListsAndMalformedJson_HandleGracefully()
        {
            Assert.Null(GenericBuildRotationPlan.FromJson(null));
            Assert.Null(GenericBuildRotationPlan.FromJson(string.Empty));
            Assert.Null(GenericBuildRotationPlan.FromJson("   "));
            Assert.Null(GenericBuildRotationPlan.FromJson("{ malformed json"));
            Assert.Null(GenericBuildRotationPlan.FromJson("null"));
            Assert.Null(GenericBuildRotationPlan.FromDto(null));

            var emptyJsonPlan = GenericBuildRotationPlan.FromJson("{}");
            Assert.NotNull(emptyJsonPlan);
            Assert.Equal(CombatStyle.Auto, emptyJsonPlan.CombatStyle);
            Assert.Empty(emptyJsonPlan.SkillPriority);

            var emptySkillsDecision = ForbiddenRitesRoutine.SelectGenericRotationAction(emptyJsonPlan, new GenericRotationContext
            {
                TargetDistance = 10f,
                BoundSkills = Array.Empty<BoundSkillSnapshot>()
            });
            Assert.Equal(GenericRotationActionKind.None, emptySkillsDecision.ActionKind);

            // Empty SkillPriority still falls back to non-default bound offensive skill
            var fallbackDecision = ForbiddenRitesRoutine.SelectGenericRotationAction(emptyJsonPlan, new GenericRotationContext
            {
                CombatStyle = CombatStyle.Melee,
                TargetDistance = 10f,
                BoundSkills = new[]
                {
                    new BoundSkillSnapshot { Slot = 1, Name = "Default Attack", CanUse = true, IsOffensive = true },
                    new BoundSkillSnapshot { Slot = 2, Name = "Sunder", CanUse = true, IsOffensive = true }
                }
            });
            Assert.Equal(GenericRotationActionKind.FallbackOffensive, fallbackDecision.ActionKind);
            Assert.Equal(2, fallbackDecision.Slot);
            Assert.Equal("Sunder", fallbackDecision.SkillName);
        }

        [Fact]
        public void SelectGenericRotationAction_Crossbow300msAndWeaponSwap250msGuardBoundaries()
        {
            var crossPlan = new GenericBuildRotationPlan
            {
                CombatStyle = CombatStyle.Crossbow,
                PreferredEngageRange = 50f,
                CrossbowAmmoSwapGuardMs = 300,
                WeaponSwapGuardMs = 250,
                SkillPriority = new List<SkillPriorityEntry>
                {
                    new SkillPriorityEntry { SkillName = "Shockburst Rounds", Role = "SingleTarget", RareOrUniqueOnly = true, IsCrossbowAmmo = true, Priority = 1 },
                    new SkillPriorityEntry { SkillName = "Sigil of Power", Role = "Primary", RequiresWeaponSwap = true, Priority = 2 },
                    new SkillPriorityEntry { SkillName = "Crossbow Shot", Role = "Primary", Priority = 10 }
                }
            };

            var bounds = new[]
            {
                new BoundSkillSnapshot { Slot = 1, Name = "Shockburst Rounds", CanUse = true, IsCrossbowAmmo = true },
                new BoundSkillSnapshot { Slot = 2, Name = "Sigil of Power", CanUse = true, RequiresWeaponSwap = true },
                new BoundSkillSnapshot { Slot = 3, Name = "Crossbow Shot", CanUse = true }
            };

            // 299ms < 300ms ammo guard AND 249ms < 250ms weapon swap guard -> falls through to Crossbow Shot
            var insideBoth = ForbiddenRitesRoutine.SelectGenericRotationAction(crossPlan, new GenericRotationContext
            {
                TargetDistance = 20f,
                TargetIsRareOrUnique = true,
                NowMs = 10_299,
                LastCrossbowAmmoSwapMs = 10_000,
                LastWeaponSwapMs = 10_050, // 249ms < 250ms
                BoundSkills = bounds
            });
            Assert.Equal("Crossbow Shot", insideBoth.SkillName);

            // Exactly 300ms elapsed -> ammo swap allowed
            var exactAmmoBoundary = ForbiddenRitesRoutine.SelectGenericRotationAction(crossPlan, new GenericRotationContext
            {
                TargetDistance = 20f,
                TargetIsRareOrUnique = true,
                NowMs = 10_300,
                LastCrossbowAmmoSwapMs = 10_000,
                LastWeaponSwapMs = 10_050,
                BoundSkills = bounds
            });
            Assert.Equal(GenericRotationActionKind.SwapCrossbowAmmo, exactAmmoBoundary.ActionKind);
            Assert.Equal("Shockburst Rounds", exactAmmoBoundary.SkillName);

            // Ammo already active, weapon swap at exact 250ms -> weapon swap skill allowed
            var exactWeaponSwapBoundary = ForbiddenRitesRoutine.SelectGenericRotationAction(crossPlan, new GenericRotationContext
            {
                TargetDistance = 20f,
                TargetIsRareOrUnique = true,
                NowMs = 10_300,
                LastCrossbowAmmoSwapMs = 10_000,
                LastWeaponSwapMs = 10_050,
                ActiveCrossbowAmmoSkill = "Shockburst Rounds",
                BoundSkills = bounds
            });
            Assert.Equal(GenericRotationActionKind.CastPrimary, exactWeaponSwapBoundary.ActionKind);
            Assert.Equal("Sigil of Power", exactWeaponSwapBoundary.SkillName);
        }

        [Fact]
        public void SelectGenericRotationAction_MeleeGapCloseAndLowManaFallback()
        {
            string root = SuiteTestHelpers.ResolveRepoRoot();
            var warriorPlan = GenericBuildRotationPlan.FromJson(
                File.ReadAllText(Path.Combine(root, "BuildProfiles", "Warrior_Sunder_Titan.json")), 80);

            var warriorBounds = new[]
            {
                new BoundSkillSnapshot { Slot = 1, Name = "Sunder", CanUse = true }
            };

            // Beyond 16f without mobility skill -> MoveIntoRange
            var beyond16 = ForbiddenRitesRoutine.SelectGenericRotationAction(warriorPlan, new GenericRotationContext
            {
                TargetDistance = 16.5f,
                HostileCount = 3,
                NowMs = 10_000,
                BoundSkills = warriorBounds
            });
            Assert.Equal(GenericRotationActionKind.MoveIntoRange, beyond16.ActionKind);
            Assert.True(beyond16.MoveCloser);

            // Within 16f -> attacks with Sunder
            var within16 = ForbiddenRitesRoutine.SelectGenericRotationAction(warriorPlan, new GenericRotationContext
            {
                TargetDistance = 16.0f,
                HostileCount = 3,
                NowMs = 10_000,
                BoundSkills = warriorBounds
            });
            Assert.Equal(GenericRotationActionKind.CastAoE, within16.ActionKind);
            Assert.Equal("Sunder", within16.SkillName);

            // Bow & Crossbow low mana fallback (primary spender CanUse=false -> free Bow/Crossbow Shot)
            var rangerPlan = GenericBuildRotationPlan.FromJson(
                File.ReadAllText(Path.Combine(root, "BuildProfiles", "Ranger_LightningArrow_Deadeye.json")), 80);
            var bowLowMana = ForbiddenRitesRoutine.SelectGenericRotationAction(rangerPlan, new GenericRotationContext
            {
                TargetDistance = 25f,
                HostileCount = 4,
                PlayerManaPercent = 2f,
                NowMs = 10_000,
                BoundSkills = new[]
                {
                    new BoundSkillSnapshot { Slot = 1, Name = "Lightning Arrow", CanUse = false, ManaCost = 40 },
                    new BoundSkillSnapshot { Slot = 2, Name = "Bow Shot", CanUse = true, ManaCost = 0 }
                }
            });
            Assert.Equal(GenericRotationActionKind.CastPrimary, bowLowMana.ActionKind);
            Assert.Equal("Bow Shot", bowLowMana.SkillName);

            // Caster/Lich profiles remain CombatStyle.Caster (non-regression)
            foreach (string casterProfile in new[]
            {
                "Witch_ED_Contagion_Lich_1_0.json",
                "Witch_ED_Contagion_Lich.json",
                "Witch_Minion_Varashta.json",
                "Sorceress_Spark_CoC_Stormweaver.json"
            })
            {
                var plan = GenericBuildRotationPlan.FromJson(
                    File.ReadAllText(Path.Combine(root, "BuildProfiles", casterProfile)), 80);
                Assert.NotNull(plan);
                Assert.Equal(CombatStyle.Caster, plan.CombatStyle);
            }
        }

        [Fact]
        public void SelectGenericRotationAction_Regression_AliasMatchMustEnforceEntryCooldown()
        {
            // Bug probe: Warrior_Sunder_Titan defines Leap Slam with Aliases=["LeapSlam", "Shield Charge"], CooldownMs=1500.
            // ExecuteGenericBuildRotationAsync stores _genericSkillLastCastMs[decision.SkillName] (i.e. "Shield Charge"),
            // while PassesEntryConditions only looks up entry.SkillName ("Leap Slam"), completely bypassing CooldownMs for aliases!
            string root = SuiteTestHelpers.ResolveRepoRoot();
            var warriorPlan = GenericBuildRotationPlan.FromJson(
                File.ReadAllText(Path.Combine(root, "BuildProfiles", "Warrior_Sunder_Titan.json")), 80);

            var decision = ForbiddenRitesRoutine.SelectGenericRotationAction(warriorPlan, new GenericRotationContext
            {
                TargetDistance = 28f,
                HostileCount = 2,
                NowMs = 10_200,
                LastSkillCastMs = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Shield Charge"] = 10_000 // 200ms elapsed < 1500ms CooldownMs
                },
                BoundSkills = new[]
                {
                    new BoundSkillSnapshot { Slot = 2, Name = "Shield Charge", CanUse = true },
                    new BoundSkillSnapshot { Slot = 4, Name = "Sunder", CanUse = true }
                }
            });

            Assert.Equal(GenericRotationActionKind.MoveIntoRange, decision.ActionKind);
            Assert.NotEqual("Shield Charge", decision.SkillName);
        }

        [Fact]
        public void SelectGenericRotationAction_Regression_AllPrioritySkillsOnCooldownMustNotFireCooldownSkillViaFallback()
        {
            // Bug probe: When every bound offensive skill in SkillPriority is explicitly on CooldownMs,
            // Step 5 (FallbackOffensive) ignores LastSkillCastMs and fires the cooldown-blocked skill anyway.
            var plan = new GenericBuildRotationPlan
            {
                CombatStyle = CombatStyle.Melee,
                MeleeGapCloseRange = 16f,
                SkillPriority = new List<SkillPriorityEntry>
                {
                    new SkillPriorityEntry { SkillName = "Hammer of the Gods", Role = "SingleTarget", CooldownMs = 6000, Priority = 1 }
                }
            };

            var decision = ForbiddenRitesRoutine.SelectGenericRotationAction(plan, new GenericRotationContext
            {
                TargetDistance = 10f,
                TargetIsRareOrUnique = true,
                NowMs = 10_500,
                LastSkillCastMs = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Hammer of the Gods"] = 10_000
                },
                BoundSkills = new[]
                {
                    new BoundSkillSnapshot { Slot = 1, Name = "Hammer of the Gods", CanUse = true, IsOffensive = true }
                }
            });

            Assert.Equal(GenericRotationActionKind.None, decision.ActionKind);
        }

        [Fact]
        public void SelectGenericRotationAction_Regression_QuarterstaffUsesPreferredEngageRange18f()
        {
            // Bug probe: GenericBuildRotationPlan.FromDto sets PreferredEngageRange = 18f for Quarterstaff
            // (matching Tempest Flurry MaxDistance = 18), yet SelectGenericRotationAction overrides engage range
            // to meleeGapClose (16f), forcing MoveIntoRange at distance 17f instead of attacking.
            string root = SuiteTestHelpers.ResolveRepoRoot();
            var monkPlan = GenericBuildRotationPlan.FromJson(
                File.ReadAllText(Path.Combine(root, "BuildProfiles", "Monk_TempestFlurry_Invoker.json")), 80);

            var decision = ForbiddenRitesRoutine.SelectGenericRotationAction(monkPlan, new GenericRotationContext
            {
                TargetDistance = 17f,
                HostileCount = 1,
                NowMs = 10_000,
                ActivePlayerBuffs = new[] { "charged_staff" },
                BoundSkills = new[]
                {
                    new BoundSkillSnapshot { Slot = 1, Name = "Tempest Flurry", CanUse = true }
                }
            });

            Assert.Equal(GenericRotationActionKind.CastPrimary, decision.ActionKind);
            Assert.Equal("Tempest Flurry", decision.SkillName);
        }

        [Fact]
        public void GenericBuildRotationPlan_Regression_UnorderedStagesRespectMaxLevel()
        {
            // Bug probe: GenericBuildRotationPlan.FromDto falls into `else if (playerLevel >= st.MinLevel)`
            // which lets a lower-level stage (MaxLevel=60) overwrite a valid endgame stage (70..100) if unordered.
            var dto = new RoutineBuildProfileDto
            {
                ProfileName = "UnorderedStagesProbe",
                Class = "Warrior",
                Stages = new List<RoutineStageDto>
                {
                    new RoutineStageDto
                    {
                        StageName = "Endgame",
                        MinLevel = 70,
                        MaxLevel = 100,
                        SkillPriority = new List<SkillPriorityEntry> { new SkillPriorityEntry { SkillName = "Hammer of the Gods" } }
                    },
                    new RoutineStageDto
                    {
                        StageName = "Campaign",
                        MinLevel = 1,
                        MaxLevel = 60,
                        SkillPriority = new List<SkillPriorityEntry> { new SkillPriorityEntry { SkillName = "Mace Strike" } }
                    }
                }
            };

            var plan = GenericBuildRotationPlan.FromDto(dto, playerLevel: 85);
            Assert.NotNull(plan);
            Assert.Contains(plan.SkillPriority, s => s.SkillName == "Hammer of the Gods");
            Assert.DoesNotContain(plan.SkillPriority, s => s.SkillName == "Mace Strike");
        }

        // =====================================================================
        // 2. Ultrawide ViewportClickNormalizer Probes (Mover & Humanizer)
        // =====================================================================

        [Theory]
        [InlineData(1920, 1080, false, 0, 1920, 1919, 1079)]
        [InlineData(1600, 1200, false, 0, 1600, 1599, 1199)]
        [InlineData(3440, 1440, true, 440, 2560, 2999, 1439)]
        [InlineData(5120, 1440, true, 1280, 2560, 3839, 1439)]
        [InlineData(0, 0, false, 0, 0, 0, 0)]
        [InlineData(-1920, -1080, false, 0, 0, 0, 0)]
        [InlineData(1920, 0, false, 0, 1920, 1919, 0)]
        [InlineData(0, 1080, false, 0, 0, 0, 1079)]
        public void ViewportClickNormalizer_BoundaryDimensionsAndMoverHumanizerParity(
            int width, int height, bool expectedLetterbox, int expectedLeft, int expectedViewportWidth, int expectedRight, int expectedBottom)
        {
            var mover = MoverViewportNormalizer.ComputeCenteredViewport(width, height);
            var bot = BotViewportNormalizer.ComputeCenteredViewport(width, height);

            Assert.Equal(expectedLetterbox, mover.IsUltrawideLetterboxed);
            Assert.Equal(expectedLeft, mover.ViewportLeft);
            Assert.Equal(expectedViewportWidth, mover.ViewportWidth);
            Assert.Equal(expectedRight, mover.ViewportRight);
            Assert.Equal(expectedBottom, mover.ViewportBottom);

            Assert.Equal(mover.WindowWidth, bot.WindowWidth);
            Assert.Equal(mover.WindowHeight, bot.WindowHeight);
            Assert.Equal(mover.ViewportLeft, bot.ViewportLeft);
            Assert.Equal(mover.ViewportTop, bot.ViewportTop);
            Assert.Equal(mover.ViewportWidth, bot.ViewportWidth);
            Assert.Equal(mover.ViewportHeight, bot.ViewportHeight);
            Assert.Equal(mover.ViewportRight, bot.ViewportRight);
            Assert.Equal(mover.ViewportBottom, bot.ViewportBottom);
            Assert.Equal(mover.IsUltrawideLetterboxed, bot.IsUltrawideLetterboxed);
        }

        [Fact]
        public void ViewportClickNormalizer_NegativeOutOfBoundsAndInvalidWindowParity()
        {
            // Ultrawide 21:9 (3440x1440): clamps negative & oversized coordinates into [440..2999] x [0..1439]
            Assert.Equal((440, 0), MoverViewportNormalizer.ClampToActiveViewport(-500, -100, 3440, 1440));
            Assert.Equal((440, 0), BotViewportNormalizer.ClampToActiveViewport(-500, -100, 3440, 1440));
            Assert.Equal((2999, 1439), MoverViewportNormalizer.ClampToActiveViewport(9999, 9999, 3440, 1440));
            Assert.Equal((2999, 1439), BotViewportNormalizer.ClampToActiveViewport(9999, 9999, 3440, 1440));

            // Ultrawide 32:9 (5120x1440): clamps negative & oversized into [1280..3839] x [0..1439]
            Assert.Equal((1280, 0), MoverViewportNormalizer.ClampToActiveViewport(-1, -1, 5120, 1440));
            Assert.Equal((3839, 1439), BotViewportNormalizer.ClampToActiveViewport(5120, 2000, 5120, 1440));
            Assert.Equal((3839, 1439), MoverViewportNormalizer.TranslateViewportToWindow(4000, 3000, 5120, 1440));
            Assert.Equal((3839, 1439), BotViewportNormalizer.TranslateViewportToWindow(4000, 3000, 5120, 1440));

            // 16:9 and 4:3 passthrough parity
            Assert.Equal((960, 540), MoverViewportNormalizer.ClampToActiveViewport(960, 540, 1920, 1080));
            Assert.Equal((960, 540), BotViewportNormalizer.ClampToActiveViewport(960, 540, 1920, 1080));
            Assert.Equal((800, 600), MoverViewportNormalizer.ClampToActiveViewport(800, 600, 1600, 1200));
            Assert.Equal((800, 600), BotViewportNormalizer.ClampToActiveViewport(800, 600, 1600, 1200));

            // Invalid window (0x0 / negative): never throws, returns original screen coordinate
            Assert.Equal((500, 300), MoverViewportNormalizer.NormalizeClientScreenCoordinate(500, 300, 100, 50, 0, 0));
            Assert.Equal((500, 300), BotViewportNormalizer.NormalizeClientScreenCoordinate(500, 300, 100, 50, 0, 0));
            Assert.Equal((500, 300), MoverViewportNormalizer.NormalizeClientScreenCoordinate(500, 300, 100, 50, -800, 600));
            Assert.Equal((500, 300), BotViewportNormalizer.NormalizeClientScreenCoordinate(500, 300, 100, 50, -800, 600));
        }

        // =====================================================================
        // 3. Poe2BuildProfileEngine & WaystoneManager Probes
        // =====================================================================

        [Theory]
        [InlineData("Witch_ED_Contagion_Lich_1_0", "Campaign_Acts1_6_ED", "Campaign_Acts1_6_ED", "Campaign_Acts1_6_ED", "Endgame_CI_Decay_Lich", "Endgame_CI_Decay_Lich")]
        [InlineData("Witch_ED_Contagion_Lich", "Campaign", "Campaign", "Campaign", "EarlyMaps", "EternalLife_Endgame")]
        [InlineData("Witch_Minion_Varashta", "Campaign", "Campaign", "Campaign", "EarlyMaps", "MidCI_Endgame")]
        [InlineData("Sorceress_Spark_CoC_Stormweaver", "Campaign_Spark", "Campaign_Spark", "Campaign_Spark", "Endgame_CI_CoC_Comet", "Endgame_CI_CoC_Comet")]
        [InlineData("Ranger_LightningArrow_Deadeye", "Campaign_Acts1_6_LightningArrow", "Campaign_Acts1_6_LightningArrow", "Campaign_Acts1_6_LightningArrow", "Transition_EarlyMaps_Deadeye", "Endgame_Deadeye_Atlas")]
        [InlineData("Monk_TempestFlurry_Invoker", "Campaign_Acts1_6_TempestFlurry", "Campaign_Acts1_6_TempestFlurry", "Campaign_Acts1_6_TempestFlurry", "Transition_EarlyMaps_Invoker", "Endgame_Invoker_Atlas")]
        [InlineData("Warrior_Sunder_Titan", "Campaign_Acts1_6_Sunder", "Campaign_Acts1_6_Sunder", "Campaign_Acts1_6_Sunder", "Transition_EarlyMaps_Titan", "Endgame_Titan_Atlas")]
        [InlineData("Mercenary_Crossbow_Witchhunter", "Campaign_Acts1_6_Crossbow", "Campaign_Acts1_6_Crossbow", "Campaign_Acts1_6_Crossbow", "Transition_EarlyMaps_Witchhunter", "Endgame_Witchhunter_Atlas")]
        public void All8BuildProfiles_LoadAndResolveStagesAcrossLevels1_25_50_75_95(
            string profileName,
            string expectedLv1,
            string expectedLv25,
            string expectedLv50,
            string expectedLv75,
            string expectedLv95)
        {
            string root = SuiteTestHelpers.ResolveRepoRoot();
            string json = File.ReadAllText(Path.Combine(root, "BuildProfiles", profileName + ".json"));
            var doc = JsonConvert.DeserializeObject<BuildProfileDocument>(json);
            Assert.NotNull(doc);
            Assert.Equal(profileName, doc.ProfileName);

            int[] levels = { 1, 25, 50, 75, 95 };
            string[] expectedStages = { expectedLv1, expectedLv25, expectedLv50, expectedLv75, expectedLv95 };

            for (int i = 0; i < levels.Length; i++)
            {
                int lv = levels[i];
                var matched = doc.Stages.FirstOrDefault(s => lv >= s.MinLevel && lv <= s.MaxLevel);
                Assert.NotNull(matched);
                Assert.Equal(expectedStages[i], matched.StageName);

                var plan = GenericBuildRotationPlan.FromJson(json, lv);
                Assert.NotNull(plan);
                Assert.Equal(profileName, plan.ProfileName);
            }
        }

        [Fact]
        public void Poe2BuildProfileEngine_MartialSlotMinGatesAndHybridArmourScoring()
        {
            var stage = new BuildProfileStage
            {
                StageName = "MartialGateProbe",
                SlotMinGates = new Dictionary<string, Dictionary<string, double>>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Bow"] = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) { ["AllAttack"] = 3 },
                    ["Crossbow"] = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) { ["AllAttack"] = 2 },
                    ["Quarterstaff"] = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) { ["AttackSpeed"] = 14 },
                    ["Mace"] = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) { ["PhysicalDamage"] = 40 },
                    ["Quiver"] = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) { ["AllAttack"] = 1 },
                    ["OneHandSword"] = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) { ["AttackSpeed"] = 15 },
                    ["Axe"] = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) { ["PhysicalDamage"] = 30 }
                }
            };

            Assert.True(Poe2BuildProfileEngine.MeetsStageSlotMinGates("PrimaryMainHand", "Bow", new Dictionary<string, double> { ["AllAttack"] = 3 }, stage, out _));
            Assert.False(Poe2BuildProfileEngine.MeetsStageSlotMinGates("PrimaryMainHand", "Crossbow", new Dictionary<string, double> { ["AllAttack"] = 1 }, stage, out _));
            Assert.True(Poe2BuildProfileEngine.MeetsStageSlotMinGates("PrimaryMainHand", "Crossbow", new Dictionary<string, double> { ["AllAttack"] = 2 }, stage, out _));
            Assert.False(Poe2BuildProfileEngine.MeetsStageSlotMinGates("PrimaryMainHand", "Quarterstaff", new Dictionary<string, double> { ["AttackSpeed"] = 10 }, stage, out _));
            Assert.True(Poe2BuildProfileEngine.MeetsStageSlotMinGates("PrimaryMainHand", "Two Hand Mace", new Dictionary<string, double> { ["PhysicalDamage"] = 40 }, stage, out _));
            Assert.False(Poe2BuildProfileEngine.MeetsStageSlotMinGates("PrimaryOffHand", "Quiver", new Dictionary<string, double> { ["AllAttack"] = 0 }, stage, out _));
            Assert.True(Poe2BuildProfileEngine.MeetsStageSlotMinGates("PrimaryMainHand", "One Hand Sword", new Dictionary<string, double> { ["AttackSpeed"] = 15 }, stage, out _));
            Assert.False(Poe2BuildProfileEngine.MeetsStageSlotMinGates("PrimaryMainHand", "Two Hand Axe", new Dictionary<string, double> { ["PhysicalDamage"] = 20 }, stage, out _));
            Assert.True(Poe2BuildProfileEngine.MeetsStageSlotMinGates("PrimaryMainHand", "One Hand Axe", new Dictionary<string, double> { ["PhysicalDamage"] = 30 }, stage, out _));

            // Hybrid ScoreArmourDefense aliases & fallback
            Assert.Equal(Poe2BuildProfileEngine.ScoreArmourDefense("Evasion/EnergyShield", 100, 200, 300),
                         Poe2BuildProfileEngine.ScoreArmourDefense("EV/ES", 100, 200, 300), 3);
            Assert.Equal(Poe2BuildProfileEngine.ScoreArmourDefense("Armour/Evasion", 200, 300, 100),
                         Poe2BuildProfileEngine.ScoreArmourDefense("AR/EV", 200, 300, 100), 3);
            Assert.Equal(Poe2BuildProfileEngine.ScoreArmourDefense("Armour/EnergyShield", 200, 100, 300),
                         Poe2BuildProfileEngine.ScoreArmourDefense("AR/ES", 200, 100, 300), 3);
            Assert.Equal(45.0, Poe2BuildProfileEngine.ScoreArmourDefense(null, 0, 0, 100), 3);
        }

        [Fact]
        public void Poe2BuildProfileEngine_Regression_TwoHandSwordMustNotMatchOneHandSwordGate()
        {
            // Bug probe: ResolveMatchingSlotMinGates unconditionally falls back to "OneHandSword" for any class containing "Sword",
            // causing a "Two Hand Sword" to fail/match a "OneHandSword" gate when no "TwoHandSword" or "Sword" gate exists.
            var stage = new BuildProfileStage
            {
                StageName = "SwordGateProbe",
                SlotMinGates = new Dictionary<string, Dictionary<string, double>>(StringComparer.OrdinalIgnoreCase)
                {
                    ["OneHandSword"] = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) { ["AttackSpeed"] = 20 }
                }
            };

            bool passes = Poe2BuildProfileEngine.MeetsStageSlotMinGates(
                "PrimaryMainHand",
                "Two Hand Sword",
                new Dictionary<string, double> { ["AttackSpeed"] = 5 },
                stage,
                out _);

            Assert.True(passes);
        }

        [Fact]
        public void WaystoneManager_SignedStatBoundariesAndLethalGuardToggle()
        {
            // Inherent lethal stat boundary thresholds
            Assert.False(WaystoneManager.IsInherentLethalStat(StatTypeGGG.AdditionalMaximumAllResistancesPct, 0));
            Assert.False(WaystoneManager.IsInherentLethalStat(StatTypeGGG.AdditionalMaximumAllResistancesPct, +5));
            Assert.True(WaystoneManager.IsInherentLethalStat(StatTypeGGG.AdditionalMaximumAllResistancesPct, -1));

            Assert.False(WaystoneManager.IsInherentLethalStat(StatTypeGGG.MapPlayersResistAllPct, -14));
            Assert.True(WaystoneManager.IsInherentLethalStat(StatTypeGGG.MapPlayersResistAllPct, -15));

            Assert.False(WaystoneManager.IsInherentLethalStat(StatTypeGGG.MapMonstersCriticalStrikeChancePosPct, 179));
            Assert.True(WaystoneManager.IsInherentLethalStat(StatTypeGGG.MapMonstersCriticalStrikeChancePosPct, 180));

            Assert.False(WaystoneManager.IsInherentLethalStat(StatTypeGGG.MapMonstersPenetrateElementalResistancesPct, 9));
            Assert.True(WaystoneManager.IsInherentLethalStat(StatTypeGGG.MapMonstersPenetrateElementalResistancesPct, 10));

            Assert.False(WaystoneManager.IsInherentLethalStat(StatTypeGGG.MapPlayerLifeAndEsRecoverySpeedPosPctFinal, +25));
            Assert.True(WaystoneManager.IsInherentLethalStat(StatTypeGGG.MapPlayerLifeAndEsRecoverySpeedPosPctFinal, -1));

            WaystoneManager.ClearRuntimeBlacklistedStats();
            try
            {
                // Positive recovery / positive max-res must NOT be recorded even when guard=true
                var beneficialMods = new Dictionary<StatTypeGGG, int>
                {
                    { StatTypeGGG.AdditionalMaximumAllResistancesPct, +3 },
                    { StatTypeGGG.MapPlayerLifeAndEsRecoverySpeedPosPctFinal, +20 },
                    { StatTypeGGG.MapPlayersResistAllPct, +15 }
                };
                Assert.Equal(0, WaystoneManager.RecordFatalMapDeathMods(beneficialMods, enableLethalGuard: true));
                Assert.Empty(WaystoneManager.GetRuntimeBlacklistedStats());

                // Negative dangerous values ARE recorded when guard=true, skipped when guard=false
                var dangerousMods = new Dictionary<StatTypeGGG, int>
                {
                    { StatTypeGGG.MapPlayerLifeAndEsRecoverySpeedPosPctFinal, -40 },
                    { StatTypeGGG.MapMonstersPenetrateElementalResistancesPct, 12 }
                };
                Assert.Equal(0, WaystoneManager.RecordFatalMapDeathMods(dangerousMods, enableLethalGuard: false));
                Assert.Equal(2, WaystoneManager.RecordFatalMapDeathMods(dangerousMods, enableLethalGuard: true));
                Assert.Contains(StatTypeGGG.MapPlayerLifeAndEsRecoverySpeedPosPctFinal, WaystoneManager.GetRuntimeBlacklistedStats());
                Assert.Contains(StatTypeGGG.MapMonstersPenetrateElementalResistancesPct, WaystoneManager.GetRuntimeBlacklistedStats());
            }
            finally
            {
                WaystoneManager.ClearRuntimeBlacklistedStats();
            }
        }

        // =====================================================================
        // 4. LoopWatchdog & ForbiddenRitesBot.ExecuteShutdownSequence Fault Probes
        // =====================================================================

        [Fact]
        public void LoopWatchdog_ThresholdBoundariesAndCleanSecondRunAfterReset()
        {
            // Pure evaluator boundaries
            // ZONE_PINGPONG: 3 transitions -> false; 4 transitions across 3 hashes -> false; 4 across 2 at exact 45.0s -> true
            var threeVisits = new[]
            {
                new LoopWatchdogZoneVisit("A", "A", 0x1u, 10.0),
                new LoopWatchdogZoneVisit("B", "B", 0x2u, 20.0),
                new LoopWatchdogZoneVisit("A", "A", 0x1u, 30.0)
            };
            Assert.False(LoopWatchdog.EvaluateZoneHistory(threeVisits, nowSec: 35.0).ShouldTrip);

            var threeDistinct = new[]
            {
                new LoopWatchdogZoneVisit("A", "A", 0x1u, 10.0),
                new LoopWatchdogZoneVisit("B", "B", 0x2u, 20.0),
                new LoopWatchdogZoneVisit("C", "C", 0x3u, 30.0),
                new LoopWatchdogZoneVisit("A", "A", 0x1u, 40.0)
            };
            Assert.False(LoopWatchdog.EvaluateZoneHistory(threeDistinct, nowSec: 45.0).ShouldTrip);

            var exactBoundaryVisits = new[]
            {
                new LoopWatchdogZoneVisit("A", "A", 0x1u, 10.0),
                new LoopWatchdogZoneVisit("B", "B", 0x2u, 20.0),
                new LoopWatchdogZoneVisit("A", "A", 0x1u, 30.0),
                new LoopWatchdogZoneVisit("B", "B", 0x2u, 40.0)
            };
            Assert.True(LoopWatchdog.EvaluateZoneHistory(exactBoundaryVisits, nowSec: 55.0).ShouldTrip);      // 55 - 10 == 45.0
            Assert.False(LoopWatchdog.EvaluateZoneHistory(exactBoundaryVisits, nowSec: 55.001).ShouldTrip); // first drops out

            // ACTION_SPAM: 4 -> false, 5 across mixed hashes -> false, 5 same hash at exact 18.0s -> true
            var mixedActions = new List<LoopWatchdogActionSample>
            {
                new LoopWatchdogActionSample("TakeWaypoint", "", 0x1u, 10.0),
                new LoopWatchdogActionSample("TakeWaypoint", "", 0x1u, 12.0),
                new LoopWatchdogActionSample("TakeWaypoint", "", 0x1u, 14.0),
                new LoopWatchdogActionSample("TakeWaypoint", "", 0x1u, 16.0),
                new LoopWatchdogActionSample("TakeWaypoint", "", 0x2u, 18.0)
            };
            Assert.False(LoopWatchdog.EvaluateActionHistory(mixedActions, "TakeWaypoint", "", 0x1u, nowSec: 20.0).ShouldTrip);
            mixedActions.Add(new LoopWatchdogActionSample("takewaypoint", "", 0x1u, 28.0));
            Assert.True(LoopWatchdog.EvaluateActionHistory(mixedActions, "TakeWaypoint", "", 0x1u, nowSec: 28.0).ShouldTrip); // 28 - 10 == 18.0

            // EXPLORE_STUCK: 5 clustered -> false; 6th at 136f breaks cluster; 6th at 135f trips
            var anchor = new Vector2i(100, 100);
            var breakRes = LoopWatchdog.EvaluateExploreTimeout(anchor, 5, new Vector2i(236, 100), out var resetAnchor, out int resetCount);
            Assert.False(breakRes.ShouldTrip);
            Assert.Equal(new Vector2i(236, 100), resetAnchor);
            Assert.Equal(1, resetCount);

            var tripRes = LoopWatchdog.EvaluateExploreTimeout(anchor, 5, new Vector2i(235, 100), out _, out int tripCount);
            Assert.True(tripRes.ShouldTrip);
            Assert.Equal("EXPLORE_STUCK", tripRes.TripType);
            Assert.Equal(6, tripCount);

            // STATIONARY_STALL: 41.9 -> false, 42.0 -> true, hostile without barrier -> false, hostile with barrier -> true
            Assert.False(LoopWatchdog.EvaluateStationaryStall(41.9, Vector2i.Zero, false, false).ShouldTrip);
            Assert.True(LoopWatchdog.EvaluateStationaryStall(42.0, Vector2i.Zero, false, false).ShouldTrip);
            Assert.False(LoopWatchdog.EvaluateStationaryStall(60.0, Vector2i.Zero, true, false).ShouldTrip);
            Assert.True(LoopWatchdog.EvaluateStationaryStall(42.0, Vector2i.Zero, true, true).ShouldTrip);

            // Live stateful Reset() -> clean second run must NOT false-trigger
            LoopWatchdog.Reset();
            LoopWatchdog.SuppressBotManagerStopForTesting = true;
            try
            {
                // Run 1: Trip via RecordAction
                for (int i = 0; i < 5; i++)
                    LoopWatchdog.RecordAction("DesertMap", "probe", maxRepeats: 5, windowSeconds: 18.0);
                Assert.True(LoopWatchdog.IsTripped);
                Assert.Equal("ACTION_SPAM", LoopWatchdog.LastTripType);

                LoopWatchdog.Reset();
                Assert.False(LoopWatchdog.IsTripped);

                // Run 2: Below all thresholds across all detectors
                LoopWatchdog.RecordAreaChange("A", "ZoneA", 0x11u);
                LoopWatchdog.RecordAreaChange("B", "ZoneB", 0x22u);
                LoopWatchdog.RecordAreaChange("A", "ZoneA", 0x11u);

                for (int i = 0; i < 4; i++)
                    Assert.False(LoopWatchdog.RecordAction("DesertMap", "clean", maxRepeats: 5, windowSeconds: 18.0));

                for (int i = 0; i < 5; i++)
                    LoopWatchdog.RecordExploreTimeout(new Vector2i(100 + i, 100));

                Assert.False(LoopWatchdog.IsTripped);
                Assert.Null(LoopWatchdog.LastTripType);
                var snap = LoopWatchdog.GetStateSnapshot();
                Assert.Equal(3, snap.AreaHistoryCount);
                Assert.Equal(4, snap.ActionHistoryCount);
                Assert.Equal(5, snap.ConsecutiveExploreTimeouts);
            }
            finally
            {
                LoopWatchdog.Reset();
                LoopWatchdog.SuppressBotManagerStopForTesting = false;
            }
        }

        [Fact]
        public void ForbiddenRitesBot_ExecuteShutdownSequence_ThrowsInEarlyStepsStillReleasesKeysAndDisablesHook()
        {
            var bot = new BotImpl();
            bool clearedKeys = false;
            bool releasedKeys = false;
            bool disabledHook = false;
            bool disposedCoroutine = false;
            bool broadcastStopped = false;

            var hooks = new BotImpl.BotShutdownHooks
            {
                StopMarketBridge = () => throw new InvalidOperationException("market fault"),
                FlushMapSessionState = () => throw new IOException("disk fault"),
                StopTaskManager = () => throw new InvalidOperationException("task fault"),
                StopPlugins = () => throw new InvalidOperationException("plugin fault"),
                StopRoutine = () => throw new InvalidOperationException("routine fault"),
                StopMover = () => throw new InvalidOperationException("mover fault"),
                ClearAllKeyStates = () =>
                {
                    clearedKeys = true;
                    throw new InvalidOperationException("clear key fault");
                },
                ReleaseAllKeys = () => releasedKeys = true,
                IsProcessHookEnabled = () => true,
                DisableProcessHook = () => disabledHook = true,
                DisposeCoroutine = () => disposedCoroutine = true,
                BroadcastStoppedEvent = () => broadcastStopped = true
            };

            var steps = bot.ExecuteShutdownSequence(hooks);

            Assert.True(clearedKeys);
            Assert.True(releasedKeys);
            Assert.True(disabledHook);
            Assert.True(disposedCoroutine);
            Assert.True(broadcastStopped);
            Assert.Contains("ProcessHookManager.Disable", steps);
        }

        [Fact]
        public void ForbiddenRitesBot_ExecuteShutdownSequence_Regression_DisableHookStillRunsIfIsProcessHookEnabledThrows()
        {
            // Bug probe: In ForbiddenRitesBot.ExecuteShutdownSequence, `bool hookEnabled = false;` stays false
            // if `hooks.IsProcessHookEnabled()` throws an exception, skipping DisableProcessHook on fault!
            var bot = new BotImpl();
            bool releasedKeys = false;
            bool disabledHook = false;

            var hooks = new BotImpl.BotShutdownHooks
            {
                ClearAllKeyStates = () => { },
                ReleaseAllKeys = () => releasedKeys = true,
                IsProcessHookEnabled = () => throw new InvalidOperationException("hook state read fault"),
                DisableProcessHook = () => disabledHook = true
            };

            bot.ExecuteShutdownSequence(hooks);

            Assert.True(releasedKeys);
            Assert.True(disabledHook);
        }
    }
}
