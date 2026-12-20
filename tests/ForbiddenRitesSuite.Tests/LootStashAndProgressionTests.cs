using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using DreamPoeBot.Common;
using DreamPoeBot.Loki.Game.GameData;
using ForbiddenRitesSuite.Bot;
using Newtonsoft.Json;
using Xunit;

namespace ForbiddenRitesSuite.Tests
{
    [Collection("WaystoneManagerState")]
    public class LootStashAndProgressionTests
    {
        [Fact]
        public void Poe2LootTriageEngine_NormalizationResistsAtziriAndSpecialDropsWorkWithoutLiveMemory()
        {
            // RePoE normalization: per_minute (/60) vs !Rate preservation vs hundredths (/100)
            double regenPerSec = Poe2LootTriageEngine.NormalizeStatValue("LocalLifeRegenerationPerMinute", 600);
            Assert.Equal(10.0, regenPerSec, 3);

            double regenRatePreserved = Poe2LootTriageEngine.NormalizeStatValue("LifeRegenerationRatePct", 25);
            Assert.Equal(25.0, regenRatePreserved, 3);

            double critPct = Poe2LootTriageEngine.NormalizeStatValue("CriticalStrikeChance", 550);
            Assert.Equal(5.5, critPct, 3);

            // Area-level resistance penalties
            Assert.Equal(0, Poe2LootTriageEngine.GetCombatZoneResistancePenalty(10));
            Assert.Equal(10, Poe2LootTriageEngine.GetCombatZoneResistancePenalty(16));
            Assert.Equal(20, Poe2LootTriageEngine.GetCombatZoneResistancePenalty(33));
            Assert.Equal(30, Poe2LootTriageEngine.GetCombatZoneResistancePenalty(45));
            Assert.Equal(40, Poe2LootTriageEngine.GetCombatZoneResistancePenalty(54));
            Assert.Equal(50, Poe2LootTriageEngine.GetCombatZoneResistancePenalty(60));
            Assert.Equal(60, Poe2LootTriageEngine.GetCombatZoneResistancePenalty(65));

            // Atziri's Disdain Eternal Life gate
            Assert.False(Poe2LootTriageEngine.IsAtzirisDisdainEquipAllowed("Gold Circlet", "Atziri's Disdain", eternalLifeAllocated: false));
            Assert.True(Poe2LootTriageEngine.IsAtzirisDisdainEquipAllowed("Gold Circlet", "Atziri's Disdain", eternalLifeAllocated: true));
            Assert.True(Poe2LootTriageEngine.IsAtzirisDisdainEquipAllowed("Silk Hood", "Rare Hood", eternalLifeAllocated: false));

            // High value drops, exotic bases, and unid-premium uniques
            Assert.True(Poe2LootTriageEngine.IsHighValueSpecialDrop("Audience with the King", "MapFragment", string.Empty));
            Assert.True(Poe2LootTriageEngine.IsHighValueSpecialDrop("Simulacrum", "MapFragment", string.Empty));
            Assert.False(Poe2LootTriageEngine.IsHighValueSpecialDrop("Iron Ring", "Ring", string.Empty));

            Assert.True(Poe2LootTriageEngine.IsExoticOrChanceBaseName("Heavy Belt", Rarity.Normal));
            Assert.True(Poe2LootTriageEngine.IsExoticOrChanceBaseName("Runemastered Wand", Rarity.Rare));
            Assert.True(Poe2LootTriageEngine.IsStashUnidUniqueByNameOrClass("Sapphire", "Prism of Belief", "Jewel", Rarity.Unique));

            // Campaign vs Endgame gold reserve
            var settings = ForbiddenRitesSettings.Instance;
            Assert.True(Poe2LootTriageEngine.GetEffectiveGoldReserve(25, settings) <= 2_000);
            Assert.Equal(settings.MinGoldReserveFloor, Poe2LootTriageEngine.GetEffectiveGoldReserve(75, settings));

            // Graceful fallback even when external evidence JSONs are not present next to test binary
            Assert.Null(Poe2LootTriageEngine.ResolveUniqueByRenderArt(null));
        }

        [Fact]
        public void Poe2LootTriageEngine_CatalogLookupGracefullyFallsBackWhenExternalEvidenceMissing()
        {
            // Verify built-in seeded catalog entries exist even if external file lookup isn't beside AppDomain.BaseDirectory
            var seedMethod = typeof(Poe2LootTriageEngine).GetMethod("SeedBuiltInUniques", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(seedMethod);
            seedMethod.Invoke(null, null);

            var lookupField = typeof(Poe2LootTriageEngine).GetField("RenderArtLookup", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(lookupField);
            var lookup = lookupField.GetValue(null) as System.Collections.IDictionary;
            Assert.NotNull(lookup);
            Assert.True(lookup.Count > 0);
        }

        [Theory]
        [InlineData("Witch_ED_Contagion_Lich_1_0.json", "Witch", "EnergyShield")]
        [InlineData("Witch_ED_Contagion_Lich.json", "Witch", "EnergyShield")]
        [InlineData("Witch_Minion_Varashta.json", "Sorceress", "EnergyShield")]
        [InlineData("Sorceress_Spark_CoC_Stormweaver.json", "Sorceress", "EnergyShield")]
        [InlineData("Ranger_LightningArrow_Deadeye.json", "Ranger", "Evasion")]
        [InlineData("Monk_TempestFlurry_Invoker.json", "Monk", "Evasion/EnergyShield")]
        [InlineData("Warrior_Sunder_Titan.json", "Warrior", "Armour")]
        [InlineData("Mercenary_Crossbow_Witchhunter.json", "Mercenary", "Armour/Evasion")]
        public void Poe2BuildProfileEngine_AllBuildProfilesLoadAndValidate(
            string fileName, string expectedClass, string expectedDefense)
        {
            string root = SuiteTestHelpers.ResolveRepoRoot();
            string path = Path.Combine(root, "BuildProfiles", fileName);
            Assert.True(File.Exists(path), $"Missing profile: {path}");

            var doc = JsonConvert.DeserializeObject<BuildProfileDocument>(File.ReadAllText(path));
            Assert.NotNull(doc);
            Assert.Equal(expectedClass, doc.Class);
            Assert.NotEmpty(doc.Stages);
            Assert.Equal(expectedDefense, doc.Stages[0].PreferredArmourDefense);

            Poe2BuildProfileEngine.SetActiveProfileForTesting(doc);
            try
            {
                var active = Poe2BuildProfileEngine.GetActiveProfile(ForbiddenRitesSettings.Instance);
                Assert.Same(doc, active);
                string planJson = Poe2BuildProfileEngine.BuildRotationPlanJson(doc);
                Assert.Contains(doc.ProfileName, planJson);
            }
            finally
            {
                Poe2BuildProfileEngine.SetActiveProfileForTesting(null);
            }
        }

        [Fact]
        public void Poe2BuildProfileEngine_HybridDefenseScoringAndMartialSlotMinGatesEnforced()
        {
            double evEsScore = Poe2BuildProfileEngine.ScoreArmourDefense("Evasion/EnergyShield", armour: 0, evasion: 400, energyShield: 200);
            double arEvScore = Poe2BuildProfileEngine.ScoreArmourDefense("Armour/Evasion", armour: 400, evasion: 400, energyShield: 0);
            double arEsScore = Poe2BuildProfileEngine.ScoreArmourDefense("Armour/EnergyShield", armour: 400, evasion: 0, energyShield: 200);

            Assert.Equal(210.0, evEsScore, 2);
            Assert.Equal(280.0, arEvScore, 2);
            Assert.Equal(210.0, arEsScore, 2);

            var stage = new BuildProfileStage
            {
                StageName = "Endgame_Deadeye_Atlas",
                SlotMinGates = new Dictionary<string, Dictionary<string, double>>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Bow"] = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) { ["AllAttack"] = 3, ["AttackSpeed"] = 12 },
                    ["Quiver"] = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) { ["AllAttack"] = 1 },
                    ["Quarterstaff"] = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) { ["AllAttack"] = 3 }
                }
            };

            Assert.False(Poe2BuildProfileEngine.MeetsStageSlotMinGates(
                "PrimaryMainHand", "Bow",
                new Dictionary<string, double> { ["AllAttack"] = 1, ["AttackSpeed"] = 14 },
                stage, out string bowFail));
            Assert.Contains("AllAttack", bowFail);

            Assert.True(Poe2BuildProfileEngine.MeetsStageSlotMinGates(
                "PrimaryMainHand", "Bow",
                new Dictionary<string, double> { ["AllAttack"] = 3, ["AttackSpeed"] = 14 },
                stage, out _));

            Assert.True(Poe2BuildProfileEngine.MeetsStageSlotMinGates(
                "PrimaryOffHand", "Quiver",
                new Dictionary<string, double> { ["AllAttack"] = 1 },
                stage, out _));

            Assert.False(Poe2BuildProfileEngine.MeetsStageSlotMinGates(
                "PrimaryMainHand", "Quarterstaff",
                new Dictionary<string, double> { ["AllAttack"] = 2 },
                stage, out _));
        }

        [Fact]
        public void WaystoneManagerAndThresholds_RespectGuardToggleAndDangerThresholds()
        {
            Assert.Equal(WaystoneDangerLevel.Dangerous, WaystoneDangerThresholds.EvaluateModText("Players cannot regenerate Life, Mana or Energy Shield"));
            Assert.Equal(WaystoneDangerLevel.Dangerous, WaystoneDangerThresholds.EvaluateModText("-12% to maximum Player Resistances"));
            Assert.Equal(WaystoneDangerLevel.Warning, WaystoneDangerThresholds.EvaluateModText("-8% to maximum Player Resistances"));
            Assert.Equal(WaystoneDangerLevel.Safe, WaystoneDangerThresholds.EvaluateModText("Monsters deal 20% extra Physical Damage"));

            Assert.True(WaystoneManager.HasLethalModifier(null));
            Assert.True(WaystoneManager.IsInherentLethalStat(StatTypeGGG.AdditionalMaximumAllResistancesPct, -12));
            Assert.False(WaystoneManager.IsInherentLethalStat(StatTypeGGG.AdditionalMaximumAllResistancesPct, +2));

            WaystoneManager.ClearRuntimeBlacklistedStats();
            try
            {
                var fatalMods = new Dictionary<StatTypeGGG, int>
                {
                    { StatTypeGGG.MapMonstersPctAllDamageToGainAsLightning, 35 }
                };

                // When EnableLethalWaystoneModGuard = false, RecordFatalMapDeathMods records 0
                int disabledCount = WaystoneManager.RecordFatalMapDeathMods(fatalMods, enableLethalGuard: false);
                Assert.Equal(0, disabledCount);

                // When EnableLethalWaystoneModGuard = true, dangerous death mod is blacklisted
                int enabledCount = WaystoneManager.RecordFatalMapDeathMods(fatalMods, enableLethalGuard: true);
                Assert.Equal(1, enabledCount);
                Assert.Contains(StatTypeGGG.MapMonstersPctAllDamageToGainAsLightning, WaystoneManager.GetRuntimeBlacklistedStats());
            }
            finally
            {
                WaystoneManager.ClearRuntimeBlacklistedStats();
            }
        }

        [Fact]
        public void AtlasTabletCampaignSekhemasChaosAndExpeditionProgressionRulesHold()
        {
            // TabletManager
            Assert.Contains("Overseer", TabletManager.AllTabletTypes);
            Assert.Contains("Breach", TabletManager.AllTabletTypes);
            Assert.False(TabletManager.IsTablet(null));
            Assert.Empty(TabletManager.SelectTabletsForRun(null, AtlasProgressionPhase.FortressRush, 4));

            // AtlasProgressionService scoring & death step-down
            double nexusScore = AtlasProgressionService.ScoreAtlasNodeAttributes(
                extraAtlasPassiveGranted: 2, isCorruptedNexus: true, isTower: false,
                hasBoss: true, hasVisibleOverIcon: true, isIrradiated: false, isCorrupted: true,
                leagueMechanicCount: 1, isHideout: false, distanceToAnchor: 10.0);
            double plainScore = AtlasProgressionService.ScoreAtlasNodeAttributes(
                extraAtlasPassiveGranted: 0, isCorruptedNexus: false, isTower: false,
                hasBoss: false, hasVisibleOverIcon: false, isIrradiated: false, isCorrupted: false,
                leagueMechanicCount: 0, isHideout: false, distanceToAnchor: 10.0);
            Assert.True(nexusScore > plainScore);
            Assert.True(AtlasProgressionService.IsJadoAnomalyNode("Jade Isles"));
            Assert.Equal(3, AtlasProgressionService.LeaguePinnacleAtlasPoints);

            AtlasProgressionService.ResetDeathTierStepDown();
            AtlasProgressionService.ApplyDeathTierStepDown("Test", 10);
            var (minT, maxT) = AtlasProgressionService.GetTargetTierRange();
            Assert.True(maxT <= 9);
            AtlasProgressionService.ResetDeathTierStepDown();

            // Poe2CampaignSpeedrunRouter PoE2 1.0.0 hooks & interlude suppression
            Assert.False(Poe2CampaignSpeedrunRouter.EnableLegacyInterludeRoutes);
            Assert.True(Poe2CampaignSpeedrunRouter.IsLegacyInterludeAreaId("P1_Town"));
            string hooksPath = Path.Combine(SuiteTestHelpers.ResolveRepoRoot(), "ForbiddenRitesSuite", "ForbiddenRitesBot", "poe2_1_0_campaign_hooks.json");
            var hooks = Poe2CampaignSpeedrunRouter.LoadCampaign1_0Hooks(hooksPath);
            Assert.Equal("1.0.0", hooks.SchemaVersion);
            Assert.NotEmpty(hooks.TransitionKeywordsAfterG4);
            Assert.Contains("Act 5", hooks.TransitionKeywordsAfterG4);
            var parsedHooks = Poe2CampaignSpeedrunRouter.ParseCampaign1_0HooksJson("{\"SchemaVersion\":\"1.0.0\",\"Acts5And6Nodes\":[{\"Act\":5,\"AreaId\":\"G5_1\",\"DisplayName\":\"Act 5 Hub\"}]}");
            Assert.Single(parsedHooks.Acts5And6Nodes);

            // SekhemasRoomScorer PoE2 1.0.0 Ward causes Honour loss
            Assert.True(SekhemasRoomScorer.WardDamageCausesHonourLoss);
            Assert.False(SekhemasRoomScorer.IsWardHonourSafe);
            Assert.True(SekhemasRoomScorer.IsWardMitigationRiskyForHonour("Gain Ward on Hit"));
            Assert.False(SekhemasRoomScorer.IsWardMitigationRiskyForHonour("Reward Room"));
            Assert.True(SekhemasRoomScorer.ScoreRoom(null, ForbiddenRitesSettings.Instance, false) < 0);

            // ChaosModifierScorer
            var settings = ForbiddenRitesSettings.Instance;
            Assert.True(ChaosModifierScorer.ScoreModifier(null, settings) < 0);
            var evalEmpty = ChaosModifierScorer.EvaluateOptions(Array.Empty<DatUltimatumModifiersWrapper>(), null, settings);
            Assert.Null(evalEmpty.BestOption);
            Assert.False(evalEmpty.ShouldCashOut);

            // ExpeditionRuneshapeTask 250f proximity gate & immunity blacklist
            Assert.True(ExpeditionRuneshapeTask.IsMustAvoidExpeditionMod("Monsters are Immune to Chaos Damage"));
            Assert.False(ExpeditionRuneshapeTask.IsMustAvoidExpeditionMod("Monsters drop 40% increased Logbooks"));

            var detPos = new Vector2i(1000, 1000);
            var nearRem = new Vector2i(1180, 1000); // 180f <= 250f
            var farRem = new Vector2i(1350, 1000);  // 350f > 250f
            var encs = new[]
            {
                new ExpeditionRuneshapeTask.ClassicEncounterGateInfo(0, detPos, detPos, true, 0, false, false)
            };
            bool nearBlocked = ExpeditionRuneshapeTask.EvaluateRuneshapeExpeditionGate(
                nearRem, new Vector2i(1240, 1000), encs, Array.Empty<ExpeditionRuneshapeTask.DetonatorObjectGateInfo>(),
                Array.Empty<Vector2i>(), false, Vector2i.Zero, out var targetDet);
            bool farBlocked = ExpeditionRuneshapeTask.EvaluateRuneshapeExpeditionGate(
                farRem, new Vector2i(1400, 1000), encs, Array.Empty<ExpeditionRuneshapeTask.DetonatorObjectGateInfo>(),
                Array.Empty<Vector2i>(), false, Vector2i.Zero, out _);

            Assert.True(nearBlocked);
            Assert.Equal(detPos, targetDet);
            Assert.False(farBlocked);
        }

        [Fact]
        public void Poe2LootTriageEngine_NonWitchMartialProfileHelpers_AndWaystoneReducedMaxRes()
        {
            string root = SuiteTestHelpers.ResolveRepoRoot();
            try
            {
                // 1. Witch profile -> HasActiveNonWitchProfile is false
                var witchDoc = JsonConvert.DeserializeObject<BuildProfileDocument>(
                    File.ReadAllText(Path.Combine(root, "BuildProfiles", "Witch_ED_Contagion_Lich_1_0.json")));
                Poe2BuildProfileEngine.SetActiveProfileForTesting(witchDoc);
                Assert.False(Poe2LootTriageEngine.HasActiveNonWitchProfile(out _, out _));

                // 2. Non-Witch martial profiles -> HasActiveNonWitchProfile is true + MatchesPreferredWeaponClass honors exact weapons
                var expectedWeapons = new (string File, string[] Accepted, string[] Rejected, string Defense)[]
                {
                    ("Ranger_LightningArrow_Deadeye.json", new[] { "Bow", "Quiver" }, new[] { "Crossbow", "Wand", "Quarterstaff" }, "Evasion"),
                    ("Monk_TempestFlurry_Invoker.json", new[] { "Quarterstaff" }, new[] { "Staff", "Wand", "Bow", "Crossbow" }, "Evasion/EnergyShield"),
                    ("Warrior_Sunder_Titan.json", new[] { "Two Hand Mace", "Mace", "Shield" }, new[] { "Bow", "Wand", "Crossbow" }, "Armour"),
                    ("Mercenary_Crossbow_Witchhunter.json", new[] { "Crossbow" }, new[] { "Bow", "Wand", "Quarterstaff", "Mace" }, "Armour/Evasion")
                };

                foreach (var (file, accepted, rejected, defense) in expectedWeapons)
                {
                    var doc = JsonConvert.DeserializeObject<BuildProfileDocument>(
                        File.ReadAllText(Path.Combine(root, "BuildProfiles", file)));
                    Poe2BuildProfileEngine.SetActiveProfileForTesting(doc);

                    Assert.True(Poe2LootTriageEngine.HasActiveNonWitchProfile(out var activeProf, out var stage), file);
                    Assert.Equal(doc.ProfileName, activeProf.ProfileName);
                    Assert.Equal(defense, stage.PreferredArmourDefense);

                    foreach (string okWeapon in accepted)
                        Assert.True(Poe2LootTriageEngine.MatchesPreferredWeaponClass(okWeapon, stage), $"{file}: {okWeapon}");
                    foreach (string badWeapon in rejected)
                        Assert.False(Poe2LootTriageEngine.MatchesPreferredWeaponClass(badWeapon, stage), $"{file}: {badWeapon}");

                    // Null item safety
                    Assert.False(Poe2LootTriageEngine.IsArmourDefenseCompatibleWithProfile(null, stage, 50));
                }

                // 2b. Symmetric weapon-class disambiguation (Crossbow<->Bow, Quarterstaff<->Staff, Two Hand<->One Hand)
                var staffOnlyStage = new BuildProfileStage { PreferredWeaponClasses = new List<string> { "Staff" } };
                var quarterstaffOnlyStage = new BuildProfileStage { PreferredWeaponClasses = new List<string> { "Quarterstaff" } };
                Assert.False(Poe2LootTriageEngine.MatchesPreferredWeaponClass("Staff", quarterstaffOnlyStage));
                Assert.False(Poe2LootTriageEngine.MatchesPreferredWeaponClass("Quarterstaff", staffOnlyStage));

                var bowOnlyStage = new BuildProfileStage { PreferredWeaponClasses = new List<string> { "Bow" } };
                var crossbowOnlyStage = new BuildProfileStage { PreferredWeaponClasses = new List<string> { "Crossbow" } };
                Assert.False(Poe2LootTriageEngine.MatchesPreferredWeaponClass("Bow", crossbowOnlyStage));
                Assert.False(Poe2LootTriageEngine.MatchesPreferredWeaponClass("Crossbow", bowOnlyStage));

                var twoHandMaceStage = new BuildProfileStage { PreferredWeaponClasses = new List<string> { "Two Hand Mace" } };
                var genericMaceStage = new BuildProfileStage { PreferredWeaponClasses = new List<string> { "Mace" } };
                Assert.False(Poe2LootTriageEngine.MatchesPreferredWeaponClass("One Hand Mace", twoHandMaceStage));
                Assert.True(Poe2LootTriageEngine.MatchesPreferredWeaponClass("One Hand Mace", genericMaceStage));
                Assert.True(Poe2LootTriageEngine.MatchesPreferredWeaponClass("Two Hand Mace", genericMaceStage));

                // 3. WaystoneManager ReducedMaximumPlayerResistances consistency
                var maxResStats = Enum.GetValues<StatTypeGGG>()
                    .Where(s => s.ToString().Contains("MaximumPlayerResistances", StringComparison.OrdinalIgnoreCase) ||
                                s.ToString().Contains("AdditionalMaximumAllResistances", StringComparison.OrdinalIgnoreCase))
                    .ToList();
                Assert.NotEmpty(maxResStats);

                WaystoneManager.ClearRuntimeBlacklistedStats();
                foreach (var st in maxResStats)
                {
                    bool isReducedName = st.ToString().Contains("Reduced", StringComparison.OrdinalIgnoreCase);
                    Assert.True(WaystoneManager.IsInherentLethalStat(st, isReducedName ? 10 : -10), st.ToString());
                    if (!isReducedName)
                    {
                        Assert.False(WaystoneManager.IsInherentLethalStat(st, +5), st.ToString());
                        Assert.Equal(0, WaystoneManager.RecordFatalMapDeathMods(new Dictionary<StatTypeGGG, int> { { st, +5 } }, enableLethalGuard: true));
                    }
                    Assert.Equal(1, WaystoneManager.RecordFatalMapDeathMods(new Dictionary<StatTypeGGG, int> { { st, isReducedName ? 10 : -10 } }, enableLethalGuard: true));
                    WaystoneManager.ClearRuntimeBlacklistedStats();
                }
            }
            finally
            {
                Poe2BuildProfileEngine.SetActiveProfileForTesting(null);
                WaystoneManager.ClearRuntimeBlacklistedStats();
            }
        }

        [Fact]
        public void LootTriage_TwoHandedMainHand_BlocksIncompatibleOffHandAndProtectsPreferredStaff()
        {
            // Two-handed weapons block off-hand items (except Bow + Quiver)
            Assert.True(Poe2LootTriageEngine.IsTwoHandedWeaponClass("Staff"));
            Assert.True(Poe2LootTriageEngine.IsTwoHandedWeaponClass("Quarterstaff"));
            Assert.True(Poe2LootTriageEngine.IsTwoHandedWeaponClass("Crossbow"));
            Assert.True(Poe2LootTriageEngine.IsTwoHandedWeaponClass("Bow"));
            Assert.True(Poe2LootTriageEngine.IsTwoHandedWeaponClass("Two Hand Mace"));
            Assert.False(Poe2LootTriageEngine.IsTwoHandedWeaponClass("Wand"));
            Assert.False(Poe2LootTriageEngine.IsTwoHandedWeaponClass("Sceptre"));
            Assert.False(Poe2LootTriageEngine.IsTwoHandedWeaponClass("One Hand Mace"));

            // Staff in PrimaryMainHand must block Sceptre / Focus / Shield in PrimaryOffHand
            Assert.True(Poe2LootTriageEngine.IsOffHandBlockedByTwoHandedMainHand("Staff", "Sceptre"));
            Assert.True(Poe2LootTriageEngine.IsOffHandBlockedByTwoHandedMainHand("Staff", "Focus"));
            Assert.True(Poe2LootTriageEngine.IsOffHandBlockedByTwoHandedMainHand("Staff", "Shield"));
            Assert.True(Poe2LootTriageEngine.IsOffHandBlockedByTwoHandedMainHand("Quarterstaff", "Sceptre"));
            Assert.True(Poe2LootTriageEngine.IsOffHandBlockedByTwoHandedMainHand("Crossbow", "Shield"));
            Assert.True(Poe2LootTriageEngine.IsOffHandBlockedByTwoHandedMainHand("Two Hand Mace", "Sceptre"));

            // Bow allows Quiver, blocks Shield; Wand allows Sceptre/Focus
            Assert.False(Poe2LootTriageEngine.IsOffHandBlockedByTwoHandedMainHand("Bow", "Quiver"));
            Assert.True(Poe2LootTriageEngine.IsOffHandBlockedByTwoHandedMainHand("Bow", "Shield"));
            Assert.False(Poe2LootTriageEngine.IsOffHandBlockedByTwoHandedMainHand("Wand", "Sceptre"));
            Assert.False(Poe2LootTriageEngine.IsOffHandBlockedByTwoHandedMainHand("Wand", "Focus"));

            // Active stage allowing both Staff and Wand must NOT force-replace an equipped Staff with a Wand
            var witchStaffStage = new BuildProfileStage
            {
                PreferredWeaponClasses = new List<string> { "Staff", "Wand", "Focus", "Sceptre" }
            };
            Assert.False(Poe2LootTriageEngine.ShouldForcePreferredWeaponReplacement("Wand", "Staff", witchStaffStage));
            Assert.True(Poe2LootTriageEngine.ShouldForcePreferredWeaponReplacement("Staff", "One Hand Mace", witchStaffStage));
            Assert.False(Poe2LootTriageEngine.ShouldForcePreferredWeaponReplacement("Wand", "Staff", null));
        }

        [Fact]
        public void BuildProfileEngine_StaffModAllSpellDamagePosPctFinal_ScoresAsMultiplicativeSpellDamage()
        {
            var weights = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
            {
                { "AllSpell", 58.0 },
                { "GemLevel", 58.0 },
                { "SpellDamage", 3.2 },
                { "ChaosDamage", 3.2 }
            };

            double staffMoreScore = Poe2BuildProfileEngine.ScoreSingleNormalizedStat(
                "StaffModAllSpellDamagePosPctFinal", 91.0, weights);
            Assert.Equal(91.0 * 3.2 * 3.0, staffMoreScore, precision: 2);
            Assert.NotEqual(91.0 * 58.0, staffMoreScore);

            // Real +3 All Spell Skill Gems must still score with AllSpell weight
            double gemLevelScore = Poe2BuildProfileEngine.ScoreSingleNormalizedStat(
                "SpellSkillGemLevelPos", 3.0, weights);
            Assert.Equal(3.0 * 58.0, gemLevelScore, precision: 2);
        }

        [Fact]
        public void LootTriage_IsSocketableOrRuneItem_MatchesAllPoE2RunesAndExcludesAugOrbAndGear()
        {
            Assert.True(Poe2LootTriageEngine.IsSocketableOrRuneItem("Greater Storm Rune", "Augment", "Metadata/Items/Runes/StormRuneGreater"));
            Assert.True(Poe2LootTriageEngine.IsSocketableOrRuneItem("Iron Rune", "Socketable", "Metadata/Items/Socketables/IronRune"));
            Assert.True(Poe2LootTriageEngine.IsSocketableOrRuneItem("Rune of Liberation", "StackableCurrency", "Metadata/Items/Currency/RuneOfLiberation"));
            Assert.True(Poe2LootTriageEngine.IsSocketableOrRuneItem("Soul Core of Tacati", "SoulCore", "Metadata/Items/SoulCores/SoulCoreTacati"));

            Assert.False(Poe2LootTriageEngine.IsSocketableOrRuneItem("Orb of Augmentation", "StackableCurrency", "Metadata/Items/Currency/CurrencyAddModToMagic"));
            Assert.False(Poe2LootTriageEngine.IsSocketableOrRuneItem("Runemastered Regalia", "Body Armour", "Metadata/Items/Armours/BodyArmours/Runemastered"));
            Assert.False(Poe2LootTriageEngine.IsSocketableOrRuneItem("Runeforged Mace", "One Hand Mace", "Metadata/Items/Weapons/OneHandWeapons/Maces/Runeforged"));
            Assert.False(Poe2LootTriageEngine.IsSocketableOrRuneItem("Wingbeat Talisman", "Talisman", "Metadata/Items/Weapons/TwoHandWeapons/Talismans/Talisman12"));
        }

        [Fact]
        public void AtlasProgression_IsPrecursorTowerOrFortressArea_MatchesInitialTowerAndGateways()
        {
            Assert.True(AtlasProgressionService.IsPrecursorTowerOrFortressArea("MapUniqueInitialTower", "Precursor Tower"));
            Assert.True(AtlasProgressionService.IsPrecursorTowerOrFortressArea("MapUniqueInitialTower", "Unknown"));
            Assert.True(AtlasProgressionService.IsPrecursorTowerOrFortressArea("MapSomeArea", "Precursor Tower"));
            Assert.True(AtlasProgressionService.IsPrecursorTowerOrFortressArea("MapUniqueReactor_01", "Origin Chamber"));
            Assert.True(AtlasProgressionService.IsPrecursorTowerOrFortressArea("MapUberBoss_Divinity", "Origin Tower"));
            Assert.True(AtlasProgressionService.IsPrecursorTowerOrFortressArea("MapGateway", "Ancient Gateway"));
            Assert.True(AtlasProgressionService.IsPrecursorTowerOrFortressArea("MapEnigma", "Western Enigma Chamber"));

            Assert.False(AtlasProgressionService.IsPrecursorTowerOrFortressArea("MapRugosa", "Rugosa"));
            Assert.False(AtlasProgressionService.IsPrecursorTowerOrFortressArea("MapCaldera", "Caldera"));
            Assert.False(AtlasProgressionService.IsPrecursorTowerOrFortressArea("MapBackwash", "Backwash"));
        }

        [Fact]
        public void AtlasProgression_ComputeAtlasGoalHopPenalty_PreservesGradientBeyondNineHopsAndStrictMode()
        {
            double p10 = AtlasProgressionService.ComputeAtlasGoalHopPenalty(10, 0, isExtraPassiveOrUnique: false, strictPrecursorUnlock: false);
            double p25 = AtlasProgressionService.ComputeAtlasGoalHopPenalty(25, 0, isExtraPassiveOrUnique: false, strictPrecursorUnlock: false);
            double pDisc = AtlasProgressionService.ComputeAtlasGoalHopPenalty(null, 0, isExtraPassiveOrUnique: false, strictPrecursorUnlock: false);

            Assert.True(p10 < p25);
            Assert.Equal(27000.0, p25 - p10, precision: 3);
            Assert.True(pDisc > p25);

            double pUniqueNonStrict = AtlasProgressionService.ComputeAtlasGoalHopPenalty(10, 0, isExtraPassiveOrUnique: true, strictPrecursorUnlock: false);
            double pUniqueStrict = AtlasProgressionService.ComputeAtlasGoalHopPenalty(10, 0, isExtraPassiveOrUnique: true, strictPrecursorUnlock: true);

            Assert.True(pUniqueNonStrict <= 4000.0);
            Assert.True(pUniqueStrict >= 18000.0);
        }

        [Theory]
        [InlineData(24, 4, true)]   // Slick (4 hops) beats distant Eastern Gateway (24 hops)
        [InlineData(13, 5, true)]   // Nearby SkillPt beats >12-hop Precursor unlock
        [InlineData(10, 3, true)]   // >=6 hops closer beats medium Precursor unlock
        [InlineData(5, 4, false)]   // Keep nearby Precursor unlock first
        [InlineData(24, 12, false)] // Don't divert for another distant node (>8 hops)
        [InlineData(10, -1, false)] // Unreachable quest/SkillPt never overrides
        public void ShouldPreferNearbyQuestOrSkillPtOverPrecursor_PrefersShortHopGoals(
            int precursorHops, int questOrSkillPtHops, bool expected)
        {
            Assert.Equal(expected, AtlasProgressionService.ShouldPreferNearbyQuestOrSkillPtOverPrecursor(
                precursorHops, questOrSkillPtHops));
        }

        [Fact]
        public void StrongboxEncounter_Constants_SupportKitingAndMultiWaveClears()
        {
            Assert.True(LootAndInteractTask.StrongboxEncounterTimeoutMs >= 60000);
            Assert.True(LootAndInteractTask.StrongboxEncounterLeashDist >= 180f);
            Assert.True(LootAndInteractTask.StrongboxHostileClearRadius >= 110f);
        }

        [Fact]
        public void MapDeviceTask_ResolveWaystoneCraftIntent_PreservesJuicedIntentAfterClosingAtlas()
        {
            var persisted = MapDeviceTask.ResolveWaystoneCraftIntent(
                liveIsJuicedNode: false,
                pendingCraftWantRare: true,
                liveTargetExplicitModsReq: 0,
                pendingCraftMinExplicitMods: 4);

            Assert.True(persisted.EffectiveIsJuiced);
            Assert.Equal(4, persisted.EffectiveExplicitModsReq);

            var liveHigher = MapDeviceTask.ResolveWaystoneCraftIntent(
                liveIsJuicedNode: true,
                pendingCraftWantRare: false,
                liveTargetExplicitModsReq: 6,
                pendingCraftMinExplicitMods: 2);

            Assert.True(liveHigher.EffectiveIsJuiced);
            Assert.Equal(6, liveHigher.EffectiveExplicitModsReq);
        }

        [Fact]
        public void EndgameMapTask_ShouldAbortPortalWaitOnDamage_DetectsEsAndHpDrops()
        {
            Assert.False(EndgameMapTask.ShouldAbortPortalWaitOnDamage(1692, 4550, 1692, 4550));
            Assert.False(EndgameMapTask.ShouldAbortPortalWaitOnDamage(1692, 4550, 1660, 4450));
            Assert.True(EndgameMapTask.ShouldAbortPortalWaitOnDamage(1692, 4550, 1692, 4399));
            Assert.True(EndgameMapTask.ShouldAbortPortalWaitOnDamage(1692, 4550, 1641, 4550));
        }

        [Fact]
        public void Routine_IsIgnoredDaemonNameOrMetadata_IgnoresVaalFlameSentry()
        {
            Assert.True(ForbiddenRitesSuite.Routine.ForbiddenRitesRoutine.IsIgnoredDaemonNameOrMetadata(
                "Flame Sentry",
                "Metadata/Monsters/VaalConstructs/Ball/VaalBowlingBallSpawned"));
            Assert.False(ForbiddenRitesSuite.Routine.ForbiddenRitesRoutine.IsIgnoredDaemonNameOrMetadata(
                "Bramble Rhoa",
                "Metadata/Monsters/Rhoa/RhoaMap"));
        }

        [Fact]
        public void EndgameMapTask_IsPostBossInArea_TracksBossDefeatForLootRelease()
        {
            EndgameMapTask.MarkPostBossAreaForTests(0);
            Assert.False(EndgameMapTask.IsPostBossInArea(0x48677EDB));
            EndgameMapTask.MarkPostBossAreaForTests(0x48677EDB);
            Assert.True(EndgameMapTask.IsPostBossInArea(0x48677EDB));
            Assert.False(EndgameMapTask.IsPostBossInArea(0x11111111));
            EndgameMapTask.MarkPostBossAreaForTests(0);
        }

        [Fact]
        public void Lich10Profile_AndFallback_EnforceDeadrabbitGuideInvariants()
        {
            string repoRoot = SuiteTestHelpers.ResolveRepoRoot();
            string profilePath = Path.Combine(repoRoot, "BuildProfiles", "Witch_ED_Contagion_Lich_1_0.json");
            var profile = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(profilePath));

            var stages = (Newtonsoft.Json.Linq.JArray)profile["Stages"];
            Assert.True(stages.Count >= 3);
            foreach (var stage in stages)
            {
                var weights = (Newtonsoft.Json.Linq.JObject)stage["StatWeights"];
                Assert.True((double)weights["WitheredMagnitude"] > 0.0);
            }

            var gems = (Newtonsoft.Json.Linq.JArray)profile["BuildGemPlan"];
            var ed = gems.Single(g => (string)g["SkillName"] == "Essence Drain");
            var contagion = gems.Single(g => (string)g["SkillName"] == "Contagion");
            var despair = gems.Single(g => (string)g["SkillName"] == "Despair");
            var effigy = gems.Single(g => (string)g["SkillName"] == "Dark Effigy");

            var edSupports = ed["TargetSupports"].Values<string>().ToList();
            var contagionSupports = contagion["TargetSupports"].Values<string>().ToList();
            var effigySupports = effigy["TargetSupports"].Values<string>().ToList();

            Assert.DoesNotContain("Execute III", edSupports);
            Assert.Contains("Efficiency II", contagionSupports);
            Assert.Contains("Decay", contagionSupports);
            Assert.Equal(2, (int)despair["WeaponSet"]);
            Assert.Contains("Execute III", effigySupports);
            Assert.Contains("Vorana's Siege", effigySupports);
            Assert.DoesNotContain(effigySupports, s => s != null && s.StartsWith("Overabundance", StringComparison.OrdinalIgnoreCase));

            string engineSrc = File.ReadAllText(Path.Combine(repoRoot, "ForbiddenRitesSuite", "ForbiddenRitesBot", "Poe2BuildProfileEngine.cs"));
            Assert.Contains("WitheredMagnitude", engineSrc);
            string engraveSrc = File.ReadAllText(Path.Combine(repoRoot, "ForbiddenRitesSuite", "ForbiddenRitesBot", "Task.EngraveUncutGem.cs"));
            Assert.Contains("Vorana's Siege", engraveSrc);
            Assert.Contains("Doedre's Undoing", engraveSrc);
            Assert.Contains("Uhtred's Constellation", engraveSrc);
        }
    }
}
