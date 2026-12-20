using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DreamPoeBot.Common;
using DreamPoeBot.Loki.Game.GameData;
using ForbiddenRitesSuite.Bot;
using ForbiddenRitesSuite.Mover;
using ForbiddenRitesSuite.Routine;
using Xunit;
using BotViewportNormalizer = ForbiddenRitesBot.ViewportClickNormalizer;
using MoverViewportNormalizer = ForbiddenRitesSuite.Mover.ViewportClickNormalizer;

namespace ForbiddenRitesSuite.Tests
{
    public class NavigationAndRoutineTests
    {
        [Theory]
        [InlineData(1920, 1080, false, 0, 1920)]
        [InlineData(2560, 1440, false, 0, 2560)]
        [InlineData(1600, 1200, false, 0, 1600)]
        [InlineData(3440, 1440, true, 440, 2560)]
        [InlineData(5120, 1440, true, 1280, 2560)]
        public void ViewportClickNormalizer_HandlesStandardPassthroughAndUltrawideCentering(
            int width, int height, bool expectedLetterbox, int expectedLeft, int expectedViewportWidth)
        {
            var moverBounds = MoverViewportNormalizer.ComputeCenteredViewport(width, height);
            var botBounds = BotViewportNormalizer.ComputeCenteredViewport(width, height);

            Assert.Equal(expectedLetterbox, moverBounds.IsUltrawideLetterboxed);
            Assert.Equal(expectedLeft, moverBounds.ViewportLeft);
            Assert.Equal(expectedViewportWidth, moverBounds.ViewportWidth);

            Assert.Equal(moverBounds.IsUltrawideLetterboxed, botBounds.IsUltrawideLetterboxed);
            Assert.Equal(moverBounds.ViewportLeft, botBounds.ViewportLeft);
            Assert.Equal(moverBounds.ViewportWidth, botBounds.ViewportWidth);
        }

        [Fact]
        public void ViewportClickNormalizer_ClampsAndTranslatesUltrawideCoordinatesConsistently()
        {
            // 3440x1440 -> centered 2560x1440 viewport [440..2999]
            var (clampedLeftX, clampedLeftY) = MoverViewportNormalizer.ClampToActiveViewport(100, 720, 3440, 1440);
            var (clampedRightX, _) = BotViewportNormalizer.ClampToActiveViewport(3400, 720, 3440, 1440);
            Assert.Equal(440, clampedLeftX);
            Assert.Equal(720, clampedLeftY);
            Assert.Equal(2999, clampedRightX);

            var (winX, winY) = MoverViewportNormalizer.TranslateViewportToWindow(1280, 500, 3440, 1440);
            var (botWinX, botWinY) = BotViewportNormalizer.TranslateViewportToWindow(1280, 500, 3440, 1440);
            Assert.Equal((1720, 500), (winX, winY));
            Assert.Equal((winX, winY), (botWinX, botWinY));

            // 1920x1080 passthrough preserves raw coordinate
            Assert.Equal((100, 720), MoverViewportNormalizer.ClampToActiveViewport(100, 720, 1920, 1080));
            Assert.Equal((100, 720), BotViewportNormalizer.ClampToActiveViewport(100, 720, 1920, 1080));

            // Client-origin screen translation
            var (sx, sy) = BotViewportNormalizer.NormalizeClientScreenCoordinate(200, 400, 100, 50, 3440, 1440);
            Assert.Equal(540, sx);
            Assert.Equal(400, sy);
        }

        [Fact]
        public void ZoneExplorerTask_FrontierMomentumPruneHysteresisAndCheckpointCooldownWorkDeterministically()
        {
            var origin = new Vector2i(0, 0);
            var goal = new Vector2i(900, 0);
            var candidates = new List<Vector2i>
            {
                new Vector2i(-250, 0),
                new Vector2i(100, 0),
                new Vector2i(180, 0),
                new Vector2i(500, 0),
                new Vector2i(880, 0)
            };

            var ordered = ZoneExplorerTask.OrderFrontierTourWithMomentum(
                origin,
                zoneEntryOrigin: new Vector2i(-100, 0),
                goalLandmarkVec: goal,
                initialDirVec: new Vector2i(1, 0),
                rawCandidates: candidates,
                isFarmZone: false);

            Assert.Equal(candidates.Count, ordered.Count);
            // Forward waypoints toward goal precede backward (-250, 0)
            Assert.True(ordered.IndexOf(new Vector2i(100, 0)) < ordered.IndexOf(new Vector2i(-250, 0)));

            // Collinear micro-waypoint (100,0) between (0,0) and (180,0) gets pruned while protected landmark stays
            var tour = new List<Vector2i>
            {
                new Vector2i(90, 0),
                new Vector2i(170, 0),
                new Vector2i(400, 0)
            };
            var pruned = ZoneExplorerTask.PruneMicroWaypoints(origin, tour);
            Assert.DoesNotContain(new Vector2i(90, 0), pruned);
            Assert.Contains(new Vector2i(400, 0), pruned);

            var protectedSet = new HashSet<Vector2i> { new Vector2i(90, 0) };
            var keptProtected = ZoneExplorerTask.PruneMicroWaypoints(origin, tour, protectedSet);
            Assert.Contains(new Vector2i(90, 0), keptProtected);

            // Hysteresis retains incumbent within branchSwitchThreshold (420f)
            var waypoints = new List<Vector2i> { new Vector2i(300, 0), new Vector2i(80, 0) };
            int retained = ZoneExplorerTask.SelectNextWaypointIndexWithHysteresis(
                new Vector2i(0, 0), waypoints, currentIndex: 0, activeSweepDir: new Vector2i(1, 0), branchSwitchThreshold: 420f);
            Assert.Equal(0, retained);

            int reselected = ZoneExplorerTask.SelectNextWaypointIndexWithHysteresis(
                new Vector2i(0, 0), waypoints, currentIndex: 0, activeSweepDir: new Vector2i(1, 0), branchSwitchThreshold: 420f, forceReselect: true);
            Assert.Equal(1, reselected);

            // Checkpoint no-warp cooldown suppression
            ZoneExplorerTask.ClearCheckpointNoWarpCooldownsForTests();
            ZoneExplorerTask.RecordCheckpointNoWarpCooldown(0xBEEFu, 42, new Vector2i(100, 100), new Vector2i(500, 500), new Vector2i(95, 95), nowMsOverride: 1000);
            Assert.True(ZoneExplorerTask.ShouldSuppressCheckpointReopen(0xBEEFu, 42, new Vector2i(100, 100), new Vector2i(500, 500), new Vector2i(95, 95), nowMsOverride: 5000));
            ZoneExplorerTask.ClearCheckpointNoWarpCooldownsForTests();
        }

        [Theory]
        [InlineData("Melee", "", null, CombatStyle.Melee)]
        [InlineData("Bow", "", null, CombatStyle.Bow)]
        [InlineData("Crossbow", "", null, CombatStyle.Crossbow)]
        [InlineData("Quarterstaff", "", null, CombatStyle.Quarterstaff)]
        [InlineData("", "Ranger", new[] { "Bow", "Quiver" }, CombatStyle.Bow)]
        [InlineData("", "Mercenary", new[] { "Crossbow" }, CombatStyle.Crossbow)]
        [InlineData("", "Monk", new[] { "Quarterstaff" }, CombatStyle.Quarterstaff)]
        [InlineData("", "Warrior", new[] { "Two Hand Mace" }, CombatStyle.Melee)]
        [InlineData("", "Witch", new[] { "Wand", "Focus" }, CombatStyle.Caster)]
        public void GenericBuildRotationPlan_InfersCombatStyleAcrossAllArchetypes(
            string explicitStyle, string className, string[] weapons, CombatStyle expected)
        {
            Assert.Equal(expected, GenericBuildRotationPlan.InferCombatStyle(explicitStyle, className, weapons));
        }

        [Theory]
        [InlineData("Ranger_LightningArrow_Deadeye.json", CombatStyle.Bow, 54f, "Lightning Arrow")]
        [InlineData("Monk_TempestFlurry_Invoker.json", CombatStyle.Quarterstaff, 18f, "Tempest Flurry")]
        [InlineData("Warrior_Sunder_Titan.json", CombatStyle.Melee, 16f, "Sunder")]
        [InlineData("Mercenary_Crossbow_Witchhunter.json", CombatStyle.Crossbow, 50f, "Galvanic Shards")]
        public void GenericBuildRotationPlan_LoadsAndDispatchesNonCasterProfiles(
            string fileName, CombatStyle expectedStyle, float expectedEngageRange, string expectedPrimaryOrAoeSkill)
        {
            string root = SuiteTestHelpers.ResolveRepoRoot();
            string json = File.ReadAllText(Path.Combine(root, "BuildProfiles", fileName));

            var plan = GenericBuildRotationPlan.FromJson(json, playerLevel: 80);

            Assert.NotNull(plan);
            Assert.Equal(expectedStyle, plan.CombatStyle);
            Assert.Equal(expectedEngageRange, plan.PreferredEngageRange);
            Assert.Contains(plan.SkillPriority, s => s.SkillName.Equals(expectedPrimaryOrAoeSkill, StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void SelectGenericRotationAction_CoversMeleeGapCloseBowCrossbowGuardsAndQuarterstaff()
        {
            string root = SuiteTestHelpers.ResolveRepoRoot();

            // 1. Warrior Melee: out of range triggers Mobility gap-close ("Leap Slam"), then MoveIntoRange when on cooldown
            var warriorPlan = GenericBuildRotationPlan.FromJson(
                File.ReadAllText(Path.Combine(root, "BuildProfiles", "Warrior_Sunder_Titan.json")), 80);
            var warriorBounds = new[]
            {
                new BoundSkillSnapshot { Slot = 1, Name = "Seismic Cry", CanUse = true, IsOffensive = false },
                new BoundSkillSnapshot { Slot = 2, Name = "Leap Slam", CanUse = true },
                new BoundSkillSnapshot { Slot = 3, Name = "Hammer of the Gods", CanUse = true },
                new BoundSkillSnapshot { Slot = 4, Name = "Sunder", CanUse = true }
            };

            var buffDecision = ForbiddenRitesRoutine.SelectGenericRotationAction(warriorPlan, new GenericRotationContext
            {
                TargetDistance = 30f,
                HostileCount = 4,
                NowMs = 10_000,
                BoundSkills = warriorBounds
            });
            Assert.Equal(GenericRotationActionKind.CastBuffOrGuard, buffDecision.ActionKind);
            Assert.Equal("Seismic Cry", buffDecision.SkillName);

            var leapDecision = ForbiddenRitesRoutine.SelectGenericRotationAction(warriorPlan, new GenericRotationContext
            {
                TargetDistance = 28f,
                HostileCount = 4,
                NowMs = 10_000,
                ActivePlayerBuffs = new[] { "seismic_cry" },
                BoundSkills = warriorBounds
            });
            Assert.Equal(GenericRotationActionKind.CastPrimary, leapDecision.ActionKind);
            Assert.Equal("Leap Slam", leapDecision.SkillName);

            var moveDecision = ForbiddenRitesRoutine.SelectGenericRotationAction(warriorPlan, new GenericRotationContext
            {
                TargetDistance = 28f,
                HostileCount = 4,
                NowMs = 10_200,
                ActivePlayerBuffs = new[] { "seismic_cry" },
                LastSkillCastMs = new Dictionary<string, long> { ["Leap Slam"] = 10_000 },
                BoundSkills = warriorBounds
            });
            Assert.Equal(GenericRotationActionKind.MoveIntoRange, moveDecision.ActionKind);
            Assert.True(moveDecision.MoveCloser);

            // 2. Ranger Bow: Rare/Unique selects SingleTarget ("Lightning Rod"), pack selects AoE ("Lightning Arrow")
            var rangerPlan = GenericBuildRotationPlan.FromJson(
                File.ReadAllText(Path.Combine(root, "BuildProfiles", "Ranger_LightningArrow_Deadeye.json")), 80);
            var rangerBounds = new[]
            {
                new BoundSkillSnapshot { Slot = 1, Name = "Lightning Rod", CanUse = true },
                new BoundSkillSnapshot { Slot = 2, Name = "Lightning Arrow", CanUse = true }
            };
            var bossBow = ForbiddenRitesRoutine.SelectGenericRotationAction(rangerPlan, new GenericRotationContext
            {
                TargetDistance = 30f,
                TargetIsRareOrUnique = true,
                HostileCount = 1,
                NowMs = 10_000,
                ActivePlayerBuffs = new[] { "wind_dancer", "barrage" },
                BoundSkills = rangerBounds
            });
            Assert.Equal(GenericRotationActionKind.CastSingleTarget, bossBow.ActionKind);
            Assert.Equal("Lightning Rod", bossBow.SkillName);

            var packBow = ForbiddenRitesRoutine.SelectGenericRotationAction(rangerPlan, new GenericRotationContext
            {
                TargetDistance = 30f,
                TargetIsRareOrUnique = false,
                HostileCount = 5,
                NowMs = 10_000,
                ActivePlayerBuffs = new[] { "wind_dancer" },
                BoundSkills = rangerBounds
            });
            Assert.Equal(GenericRotationActionKind.CastAoE, packBow.ActionKind);
            Assert.Equal("Lightning Arrow", packBow.SkillName);

            // 3. Mercenary Crossbow: enforces 300ms ammo-swap guard & 250ms weapon-swap guard
            var mercPlan = GenericBuildRotationPlan.FromJson(
                File.ReadAllText(Path.Combine(root, "BuildProfiles", "Mercenary_Crossbow_Witchhunter.json")), 80);
            var mercBounds = new[]
            {
                new BoundSkillSnapshot { Slot = 1, Name = "Shockburst Rounds", CanUse = true, IsCrossbowAmmo = true },
                new BoundSkillSnapshot { Slot = 2, Name = "Galvanic Shards", CanUse = true, IsCrossbowAmmo = true },
                new BoundSkillSnapshot { Slot = 3, Name = "Crossbow Shot", CanUse = true }
            };
            var ammoBlockedDuring300ms = ForbiddenRitesRoutine.SelectGenericRotationAction(mercPlan, new GenericRotationContext
            {
                TargetDistance = 25f,
                TargetIsRareOrUnique = true,
                NowMs = 10_200,
                LastCrossbowAmmoSwapMs = 10_000, // 200ms < 300ms
                ActivePlayerBuffs = new[] { "sorcery_ward" },
                BoundSkills = mercBounds
            });
            Assert.Equal("Crossbow Shot", ammoBlockedDuring300ms.SkillName);

            var ammoAllowedAfter300ms = ForbiddenRitesRoutine.SelectGenericRotationAction(mercPlan, new GenericRotationContext
            {
                TargetDistance = 25f,
                TargetIsRareOrUnique = true,
                NowMs = 10_350,
                LastCrossbowAmmoSwapMs = 10_000, // 350ms >= 300ms
                ActivePlayerBuffs = new[] { "sorcery_ward" },
                BoundSkills = mercBounds
            });
            Assert.Equal(GenericRotationActionKind.SwapCrossbowAmmo, ammoAllowedAfter300ms.ActionKind);
            Assert.Equal("Shockburst Rounds", ammoAllowedAfter300ms.SkillName);

            // Weapon swap 250ms guard
            var swapPlan = new GenericBuildRotationPlan
            {
                CombatStyle = CombatStyle.Caster,
                SkillPriority = new List<SkillPriorityEntry>
                {
                    new SkillPriorityEntry { SkillName = "Sigil of Power", Role = "Primary", RequiresWeaponSwap = true, Priority = 1 },
                    new SkillPriorityEntry { SkillName = "Essence Drain", Role = "Primary", Priority = 2 }
                }
            };
            var swapGuarded = ForbiddenRitesRoutine.SelectGenericRotationAction(swapPlan, new GenericRotationContext
            {
                TargetDistance = 20f,
                NowMs = 10_150,
                LastWeaponSwapMs = 10_000, // 150ms < 250ms
                BoundSkills = new[]
                {
                    new BoundSkillSnapshot { Slot = 1, Name = "Sigil of Power", RequiresWeaponSwap = true, CanUse = true },
                    new BoundSkillSnapshot { Slot = 2, Name = "Essence Drain", CanUse = true }
                }
            });
            Assert.Equal("Essence Drain", swapGuarded.SkillName);

            // 4. Monk Quarterstaff: Primary Tempest Flurry within 18f
            var monkPlan = GenericBuildRotationPlan.FromJson(
                File.ReadAllText(Path.Combine(root, "BuildProfiles", "Monk_TempestFlurry_Invoker.json")), 80);
            var monkDecision = ForbiddenRitesRoutine.SelectGenericRotationAction(monkPlan, new GenericRotationContext
            {
                TargetDistance = 12f,
                HostileCount = 1,
                NowMs = 10_000,
                ActivePlayerBuffs = new[] { "charged_staff" },
                BoundSkills = new[]
                {
                    new BoundSkillSnapshot { Slot = 1, Name = "Tempest Flurry", CanUse = true }
                }
            });
            Assert.Equal(GenericRotationActionKind.CastPrimary, monkDecision.ActionKind);
            Assert.Equal("Tempest Flurry", monkDecision.SkillName);
        }

        [Fact]
        public void ForbiddenRitesRoutine_ThreatSenseSurvivalEffigyAndTimingDiscipline()
        {
            string root = SuiteTestHelpers.ResolveRepoRoot();
            string routineSrc = SuiteTestHelpers.ReadPartialSources(Path.Combine(root, "ForbiddenRitesSuite", "ForbiddenRitesRoutine"), "ForbiddenRitesRoutine");

            // Stopwatch discipline: no Environment.TickCount64 in cooldown gating
            Assert.DoesNotContain("Environment.TickCount64", routineSrc);

            // ThreatSense explosion list includes core PoE2 killers
            Assert.Contains(ForbiddenRitesRoutine.ThreatSenseExplosionSubstrings, s => s.Contains("Volatile", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(ForbiddenRitesRoutine.ThreatSenseExplosionSubstrings, s => s.Contains("twilightsorceror_fire_beam", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(ForbiddenRitesRoutine.ThreatSenseExplosionSubstrings, s => s.Contains("DrowningOrb", StringComparison.OrdinalIgnoreCase));

            // Beam hazard & ES defense triggers
            var cfg = LichDecayRoutineConfig.LoadFromFile(Path.Combine(root, "ForbiddenRitesSuite", "ForbiddenRitesRoutine", "LichDecayRoutineConfig.json"));
            Assert.True(ForbiddenRitesRoutine.HasBeamOrGroundDegenAura(new[] { "twilightsorceror_fire_beam_damage" }, cfg));

            ForbiddenRitesRoutine.EvaluateEsDefenseTrigger(5000, 55f, 1, cfg, out bool esc55, out bool blk55);
            ForbiddenRitesRoutine.EvaluateEsDefenseTrigger(5000, 40f, 1, cfg, out bool esc40, out bool blk40);
            Assert.True(esc55);
            Assert.False(blk55);
            Assert.True(esc40);
            Assert.True(blk40);

            // Dark Effigy boss-beeline normal pack suppression & Soul Extraction burst gate
            Assert.False(ForbiddenRitesRoutine.ShouldDeployDarkEffigyForPack(true, false, false, false, true, true, 6, 85f));
            Assert.True(ForbiddenRitesRoutine.ShouldDeployDarkEffigyForPack(true, true, false, false, true, true, 1, 85f));
            Assert.True(ForbiddenRitesRoutine.ShouldDeployDarkEffigyForPack(true, false, false, false, false, true, 2, 40f, hasMagicTarget: false));
            Assert.True(ForbiddenRitesRoutine.ShouldDeployDarkEffigyForPack(true, false, false, false, false, true, 1, 40f, hasMagicTarget: true));
            Assert.False(ForbiddenRitesRoutine.ShouldDeployDarkEffigyForPack(true, false, false, false, false, true, 1, 85f, hasMagicTarget: false));
            Assert.True(ForbiddenRitesRoutine.ShouldCastSoulExtraction(Rarity.Rare, true, true, 3500));
            Assert.False(ForbiddenRitesRoutine.ShouldCastSoulExtraction(Rarity.Normal, true, true, 3500));

            // Proximal Intangibility orbit positioning within [10f, 14f]
            var target = new Vector2i(200, 200);
            var spot = ForbiddenRitesRoutine.ComputeProximalIntangibilityPosition(new Vector2i(160, 200), target, 10f, 14f);
            float dist = spot.Distance(target);
            Assert.InRange(dist, 10f, 14f);

            // Azmeri Wisp roaming vs possessed daemon distinction
            Assert.True(ForbiddenRitesRoutine.IsRoamingAzmeriWispMetadata("Metadata/Monsters/TormentedSpirits/TormentedSpiritoftheCursed"));
            Assert.False(ForbiddenRitesRoutine.IsRoamingAzmeriWispMetadata("Metadata/Monsters/TormentedSpirits/PossessedDaemon"));
        }

        [Fact]
        public void SelectGenericRotationAction_CrossbowRareOrUniqueAmmoSwap_DoesNotPingPongToLowerAmmo()
        {
            string root = SuiteTestHelpers.ResolveRepoRoot();
            var mercPlan = GenericBuildRotationPlan.FromJson(
                File.ReadAllText(Path.Combine(root, "BuildProfiles", "Mercenary_Crossbow_Witchhunter.json")), 80);

            var mercBounds = new[]
            {
                new BoundSkillSnapshot { Slot = 1, Name = "Shockburst Rounds", CanUse = true, IsCrossbowAmmo = true },
                new BoundSkillSnapshot { Slot = 2, Name = "Galvanic Shards", CanUse = true, IsCrossbowAmmo = true },
                new BoundSkillSnapshot { Slot = 3, Name = "Crossbow Shot", CanUse = true }
            };

            // Tick 1: ActiveCrossbowAmmoSkill == "" and Rare/Unique target -> swaps to Shockburst Rounds once
            var tick1 = ForbiddenRitesRoutine.SelectGenericRotationAction(mercPlan, new GenericRotationContext
            {
                TargetDistance = 25f,
                TargetIsRareOrUnique = true,
                HostileCount = 1,
                NowMs = 10_000,
                LastCrossbowAmmoSwapMs = 9_000,
                ActiveCrossbowAmmoSkill = string.Empty,
                ActivePlayerBuffs = new[] { "sorcery_ward" },
                BoundSkills = mercBounds
            });
            Assert.Equal(GenericRotationActionKind.SwapCrossbowAmmo, tick1.ActionKind);
            Assert.Equal("Shockburst Rounds", tick1.SkillName);

            // Tick 2: ActiveCrossbowAmmoSkill == "Shockburst Rounds" and Rare/Unique target -> must NOT ping-pong to Galvanic Shards, fires Crossbow Shot
            var tick2 = ForbiddenRitesRoutine.SelectGenericRotationAction(mercPlan, new GenericRotationContext
            {
                TargetDistance = 25f,
                TargetIsRareOrUnique = true,
                HostileCount = 1,
                NowMs = 10_500,
                LastCrossbowAmmoSwapMs = 10_000,
                ActiveCrossbowAmmoSkill = "Shockburst Rounds",
                ActivePlayerBuffs = new[] { "sorcery_ward" },
                BoundSkills = mercBounds
            });
            Assert.NotEqual(GenericRotationActionKind.SwapCrossbowAmmo, tick2.ActionKind);
            Assert.NotEqual("Galvanic Shards", tick2.SkillName);
            Assert.Equal(GenericRotationActionKind.CastPrimary, tick2.ActionKind);
            Assert.Equal("Crossbow Shot", tick2.SkillName);
        }

        [Fact]
        public void ZoneExplorer_CheckpointNoWarpCooldown_Honors10sHard_ShiftAndMoveBypasses_And25sExpiry()
        {
            ZoneExplorerTask.ClearCheckpointNoWarpCooldownsForTests();
            uint areaHash = 0x1234ABCD;
            int cpId = 42;
            var cpPos = new Vector2i(100, 100);
            var origTarget = new Vector2i(500, 500);
            var shiftedTarget = new Vector2i(1500, 1500);
            var playerPos = new Vector2i(105, 105);
            var movedPlayer = new Vector2i(400, 400);

            ZoneExplorerTask.RecordCheckpointNoWarpCooldown(areaHash, cpId, cpPos, origTarget, playerPos, 1000L);

            // Hard suppression for < 10s even if target/player shifts
            Assert.True(ZoneExplorerTask.ShouldSuppressCheckpointReopen(areaHash, cpId, cpPos, origTarget, playerPos, 5000L));
            Assert.True(ZoneExplorerTask.ShouldSuppressCheckpointReopen(areaHash, cpId, cpPos, shiftedTarget, movedPlayer, 10999L));

            // 10s..25s suppresses same target + nearby player, but allows bypass on targetShifted >= 240f or playerMovedAway >= 180f
            Assert.True(ZoneExplorerTask.ShouldSuppressCheckpointReopen(areaHash, cpId, cpPos, origTarget, playerPos, 20000L));
            Assert.False(ZoneExplorerTask.ShouldSuppressCheckpointReopen(areaHash, cpId, cpPos, shiftedTarget, playerPos, 20000L));
            Assert.False(ZoneExplorerTask.ShouldSuppressCheckpointReopen(areaHash, cpId, cpPos, origTarget, movedPlayer, 20000L));

            // Expiry at >= 25s (1000 + 25000 = 26000)
            Assert.True(ZoneExplorerTask.ShouldSuppressCheckpointReopen(areaHash, cpId, cpPos, origTarget, playerPos, 25999L));
            Assert.False(ZoneExplorerTask.ShouldSuppressCheckpointReopen(areaHash, cpId, cpPos, origTarget, playerPos, 26001L));
            Assert.False(ZoneExplorerTask.ShouldSuppressCheckpointReopen(areaHash + 1, cpId, cpPos, origTarget, playerPos, 5000L));
            ZoneExplorerTask.ClearCheckpointNoWarpCooldownsForTests();
        }

        [Fact]
        public void EngraveUncutGemTask_ChaosDotLichPrioritiesAndSupportCompatibility()
        {
            Assert.DoesNotContain("Frost Bomb", EngraveUncutGemTask.CoreLichActiveSkills);
            Assert.DoesNotContain("Frost Bomb", EngraveUncutGemTask.PreferredWitchSkills);
            Assert.DoesNotContain("Frost Bomb", EngraveUncutGemTask.SkillUpgradePriority);
            Assert.DoesNotContain("Soul Extraction", EngraveUncutGemTask.CoreLichActiveSkills);
            Assert.DoesNotContain("Soul Extraction", EngraveUncutGemTask.PreferredWitchSkills);
            Assert.DoesNotContain("Soul Extraction", EngraveUncutGemTask.SkillUpgradePriority);
            Assert.DoesNotContain("Unearth", EngraveUncutGemTask.CoreLichActiveSkills);
            Assert.DoesNotContain("Unearth", EngraveUncutGemTask.PreferredWitchSkills);
            Assert.DoesNotContain("Unearth", EngraveUncutGemTask.SkillUpgradePriority);
            Assert.True(EngraveUncutGemTask.IsWeaponGrantedBuildSkill("Sigil of Power"));
            Assert.True(EngraveUncutGemTask.IsWeaponGrantedBuildSkill("Soulrend"));
            Assert.False(EngraveUncutGemTask.IsWeaponGrantedBuildSkill("Essence Drain"));

            Assert.Equal(10, EngraveUncutGemTask.GetGemBuildPriority("Entangle"));
            Assert.Equal(10, EngraveUncutGemTask.GetGemBuildPriority("Bonestorm"));
            Assert.Equal(89, EngraveUncutGemTask.GetGemBuildPriority("Convalescence"));
            Assert.Equal(84, EngraveUncutGemTask.GetGemBuildPriority("Blasphemy"));
            Assert.Equal(78, EngraveUncutGemTask.GetGemBuildPriority("Temporal Chains"));

            Assert.False(EngraveUncutGemTask.IsSupportCompatibleWithHostName("Burgeon", "Essence Drain"));
            Assert.False(EngraveUncutGemTask.IsSupportCompatibleWithHostName("Burgeon", "Contagion"));
            Assert.True(EngraveUncutGemTask.IsSupportCompatibleWithHostName("Burgeon", "Bonestorm"));

            Assert.False(EngraveUncutGemTask.IsSupportCompatibleWithHostName("Zenith", "Unearth"));
            Assert.False(EngraveUncutGemTask.IsSupportCompatibleWithHostName("Zenith", "Ravenous Swarm"));
            Assert.True(EngraveUncutGemTask.IsSupportCompatibleWithHostName("Zenith", "Essence Drain"));
        }

        [Fact]
        public void Layer0ExplorationGrid_DecodesNibbles_PersistsMask_AndFindsConnectedBfsFrontier()
        {
            // 1x1 tile with TileGridCells=4 -> 4x4 grid, bytesPerRow=2
            // Rule #26: nibbles 0..2 are unwalkable; >= 3 are walkable
            // Row 0: [0x30, 0x04] -> (0,0)=0, (1,0)=3, (2,0)=4, (3,0)=0
            // Row 1: [0x32, 0x05] -> (0,1)=2 (unwalkable), (1,1)=3, (2,1)=5, (3,1)=0
            // Row 2: [0x00, 0x00] -> all unwalkable wall
            // Row 3: [0x12, 0x34] -> (0,3)=2, (1,3)=1, (2,3)=4, (3,3)=3 (disconnected island at y=3)
            byte[] raw = new byte[]
            {
                0x30, 0x04,
                0x32, 0x05,
                0x00, 0x00,
                0x12, 0x34
            };

            var grid = Layer0ExplorationGrid.FromRawLayer0(raw, 1, 1, 2, tileGridCells: 4);
            Assert.NotNull(grid);
            Assert.Equal(4, grid.Cols);
            Assert.Equal(4, grid.Rows);
            Assert.False(grid.IsWalkable(0, 0));
            Assert.True(grid.IsWalkable(1, 0));
            Assert.True(grid.IsWalkable(2, 0));
            Assert.False(grid.IsWalkable(3, 0));
            Assert.False(grid.IsWalkable(0, 1)); // nibble 2 must be unwalkable
            Assert.True(grid.IsWalkable(1, 1));  // nibble 3 is walkable
            Assert.True(grid.IsWalkable(2, 1));  // nibble 5 is walkable
            Assert.False(grid.IsWalkable(1, 2));
            Assert.False(grid.IsWalkable(0, 3)); // nibble 2 must be unwalkable
            Assert.False(grid.IsWalkable(1, 3)); // nibble 1 must be unwalkable
            Assert.True(grid.IsWalkable(2, 3));  // nibble 4 on disconnected island

            grid.MarkExploredRadius(1, 0, 1);
            Assert.True(grid.IsExplored(1, 0));
            Assert.True(grid.IsExplored(2, 0));
            Assert.True(grid.IsExplored(1, 1));
            Assert.False(grid.IsExplored(2, 1));

            // Round-trip explored mask
            byte[] exported = grid.ExportExploredMask();
            var grid2 = Layer0ExplorationGrid.FromRawLayer0(raw, 1, 1, 2, tileGridCells: 4);
            Assert.True(grid2.ImportExploredMask(exported));
            Assert.False(grid2.IsExplored(2, 1));
            Assert.True(grid2.IsExplored(2, 0));

            // BFS from (1,0) must find connected unexplored (2,1), never disconnected island y=3
            Assert.True(grid2.FindNearestUnexploredCellBfs(1, 0, out Vector2i nextCell));
            Assert.True(nextCell.Y <= 1);
            Assert.Equal(new Vector2i(2, 1), nextCell);

            // Once all connected cells in y<=1 are explored, BFS returns false (does not cross wall to y=3)
            grid2.MarkExploredRadius(1, 1, 2);
            Assert.False(grid2.FindNearestUnexploredCellBfs(1, 0, out _));
        }

        [Fact]
        public void Layer0ExplorationGrid_FindGuidedStepTowardBfs_NavigatesAroundWallWith220fStep()
        {
            // 500x500 grid with a vertical wall at x=150 from y=50..400
            var grid = Layer0ExplorationGrid.FromWalkablePredicate(500, 500, (x, y) =>
                !(x >= 145 && x <= 155 && y >= 50 && y <= 400));

            Assert.True(grid.FindGuidedStepTowardBfs(50, 250, 350, 250, 220f, out Vector2i step));
            float stepDist = new Vector2i(50, 250).Distance(step);
            Assert.InRange(stepDist, 100f, 225f);
            // Must route around the wall (north or south), not into x=150 at y=250
            Assert.True(grid.IsWalkable(step.X, step.Y));
            Assert.True(step.Y != 250 || step.X < 145);
        }

        [Fact]
        public void ZoneExplorer_SelectCampaignObjectiveLandmark_PrioritizesRequiredQuestOverForwardExitEvenWhenRushing()
        {
            var questSpirit = new Poe2RadarLandmarkScanner.DiscoveredLandmark
            {
                Label = "King in the Mists (Spirit)",
                TilePath = "Metadata/Quest",
                Category = Poe2RadarLandmarkScanner.LandmarkCategory.QuestOrBossBonus,
                RawGridCenter = new Vector2i(400, 400),
                WalkablePosition = new Vector2i(400, 400),
                TileCount = 10
            };
            var optionalSide = new Poe2RadarLandmarkScanner.DiscoveredLandmark
            {
                Label = "Optional Lore Shrine",
                TilePath = "Metadata/Side",
                Category = Poe2RadarLandmarkScanner.LandmarkCategory.QuestOrBossBonus,
                RawGridCenter = new Vector2i(300, 300),
                WalkablePosition = new Vector2i(300, 300),
                TileCount = 10
            };
            var forwardExit = new Poe2RadarLandmarkScanner.DiscoveredLandmark
            {
                Label = "Hunting Grounds",
                TilePath = "Metadata/Exit",
                Category = Poe2RadarLandmarkScanner.LandmarkCategory.ForwardExit,
                RawGridCenter = new Vector2i(900, 900),
                WalkablePosition = new Vector2i(900, 900),
                TileCount = 10
            };

            // Priority 1: Required Quest/Permanent Bonus beats ForwardExit even when rushObjectives=true
            var picked1 = ZoneExplorerTask.SelectCampaignObjectiveLandmark(
                new[] { optionalSide, questSpirit },
                new[] { forwardExit },
                rushObjectives: true);
            Assert.Equal("King in the Mists (Spirit)", picked1.Label);

            // Priority 2: When only non-required optional side remains and rushObjectives=true, ForwardExit wins
            var picked2 = ZoneExplorerTask.SelectCampaignObjectiveLandmark(
                new[] { optionalSide },
                new[] { forwardExit },
                rushObjectives: true);
            Assert.Equal("Hunting Grounds", picked2.Label);

            // When rushObjectives=false, optional side is visited before ForwardExit
            var picked3 = ZoneExplorerTask.SelectCampaignObjectiveLandmark(
                new[] { optionalSide },
                new[] { forwardExit },
                rushObjectives: false);
            Assert.Equal("Optional Lore Shrine", picked3.Label);
        }

        [Fact]
        public void CampaignCorridorGuards_CombatAndLootRespectForwardSegmentAndDistanceCaps()
        {
            var myPos = new Vector2i(100, 100);
            var fwdEnd = new Vector2i(300, 100);

            // CombatTask corridor: <=45f of player or <=35f of forward segment
            Assert.True(CombatTask.IsInCampaignCorridor(myPos, new Vector2i(140, 120), myPos, fwdEnd, true, Rarity.Normal));
            Assert.True(CombatTask.IsInCampaignCorridor(myPos, new Vector2i(220, 130), myPos, fwdEnd, true, Rarity.Normal));
            Assert.False(CombatTask.IsInCampaignCorridor(myPos, new Vector2i(220, 180), myPos, fwdEnd, true, Rarity.Rare));
            Assert.False(CombatTask.IsInCampaignCorridor(myPos, new Vector2i(20, 100), myPos, fwdEnd, true, Rarity.Magic));

            // Forward corridor POI check (dot >= 0 and lateral <= 60f)
            Assert.True(Layer0ExplorationGrid.IsInForwardCorridor(myPos, fwdEnd, new Vector2i(200, 140), 60f));
            Assert.False(Layer0ExplorationGrid.IsInForwardCorridor(myPos, fwdEnd, new Vector2i(80, 110), 60f));
            Assert.False(Layer0ExplorationGrid.IsInForwardCorridor(myPos, fwdEnd, new Vector2i(200, 190), 60f));
        }

        [Fact]
        public void MapSessionStateStore_Persists16AreasWithLruEvictionAndLayer0Mask()
        {
            uint baseHash = 0x70000000;
            for (uint i = 1; i <= 16; i++)
            {
                var visited = new[] { new Vector2i((int)(i * 10), (int)(i * 10)) };
                MapSessionStateStore.SaveBreadcrumbs(
                    baseHash + i,
                    visited,
                    null,
                    null,
                    force: true,
                    visitedTransitionIds: new[] { (int)(100 + i) },
                    blacklistedForwardLandmarks: new[] { new Vector2i(500, 500) });
            }

            Assert.True(MapSessionStateStore.TryGet(baseHash + 1, out var firstState));
            Assert.Contains(101, firstState.VisitedTransitionIds);
            Assert.Single(firstState.BlacklistedForwardLandmarks);

            MapSessionStateStore.SaveLayer0ExploredMask(baseHash + 1, 8, 8, new byte[] { 0xAA, 0x55 }, force: true);
            Assert.True(MapSessionStateStore.TryGet(baseHash + 1, out var withMask));
            Assert.Equal(8, withMask.Layer0Cols);
            Assert.False(string.IsNullOrEmpty(withMask.ExploredLayer0MaskB64));
        }

        [Fact]
        public void ZoneExplorer_CheckpointNoWarpCooldown_Retains25sSameTargetCooldownAcrossMultipleCheckpoints()
        {
            ZoneExplorerTask.ClearCheckpointNoWarpCooldownsForTests();
            uint areaHash = 0xCAFEu;
            var cpAPos = new Vector2i(100, 100);
            var cpBPos = new Vector2i(400, 400);
            var targetPos = new Vector2i(1000, 1000);

            ZoneExplorerTask.RecordCheckpointNoWarpCooldown(areaHash, 1, cpAPos, targetPos, cpAPos, nowMsOverride: 1000L);
            ZoneExplorerTask.RecordCheckpointNoWarpCooldown(areaHash, 2, cpBPos, targetPos, cpBPos, nowMsOverride: 12000L);

            // Checkpoint A's 25s same-target cooldown must not be purged by Checkpoint B's recording at 12s
            Assert.True(ZoneExplorerTask.ShouldSuppressCheckpointReopen(areaHash, 1, cpAPos, targetPos, cpAPos, nowMsOverride: 15000L));
            Assert.True(ZoneExplorerTask.ShouldSuppressCheckpointReopen(areaHash, 2, cpBPos, targetPos, cpBPos, nowMsOverride: 15000L));

            // Checkpoint A expires at >25s (26001L) while Checkpoint B (recorded at 12s) remains active
            Assert.False(ZoneExplorerTask.ShouldSuppressCheckpointReopen(areaHash, 1, cpAPos, targetPos, cpAPos, nowMsOverride: 26001L));
            Assert.True(ZoneExplorerTask.ShouldSuppressCheckpointReopen(areaHash, 2, cpBPos, targetPos, cpBPos, nowMsOverride: 26001L));
            ZoneExplorerTask.ClearCheckpointNoWarpCooldownsForTests();
        }
    }
}
