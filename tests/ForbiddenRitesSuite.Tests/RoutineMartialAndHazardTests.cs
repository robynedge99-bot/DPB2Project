using System;
using System.Collections.Generic;
using System.IO;
using DreamPoeBot.Common;
using DreamPoeBot.Loki.Game.GameData;
using ForbiddenRitesSuite.Routine;
using Xunit;

namespace ForbiddenRitesSuite.Tests
{
    public class RoutineMartialAndHazardTests
    {
        [Fact]
        public void AdaptiveEscapeAndLateralWiggle_AreMutuallyExclusivePerTick()
        {
            // When Adaptive Escape moved in the current tick, Lateral Wiggle MUST be suppressed (no 130ms + 75ms double sleep)
            bool allowAfterAdaptiveEscape = ForbiddenRitesRoutine.ShouldAllowLateralWiggleInTick(
                didAdaptiveEscapeMove: true,
                canReKite: true,
                tookBurstHits: true,
                hostileCount: 5,
                forceAdaptiveEscape: false,
                nowMs: 10_000,
                lastWiggleMs: 1_000);
            Assert.False(allowAfterAdaptiveEscape);

            // When Adaptive Escape did NOT move and burst/multi-hostile + cooldown conditions pass, wiggle is allowed
            bool allowWithoutAdaptiveEscape = ForbiddenRitesRoutine.ShouldAllowLateralWiggleInTick(
                didAdaptiveEscapeMove: false,
                canReKite: true,
                tookBurstHits: true,
                hostileCount: 1,
                forceAdaptiveEscape: false,
                nowMs: 10_000,
                lastWiggleMs: 7_600);
            Assert.True(allowWithoutAdaptiveEscape);

            // Inside 2400ms wiggle cooldown -> suppressed
            bool suppressedByCooldown = ForbiddenRitesRoutine.ShouldAllowLateralWiggleInTick(
                didAdaptiveEscapeMove: false,
                canReKite: true,
                tookBurstHits: false,
                hostileCount: 3,
                forceAdaptiveEscape: false,
                nowMs: 10_000,
                lastWiggleMs: 7_601);
            Assert.False(suppressedByCooldown);

            // ForceAdaptiveEscape suppresses lateral wiggle
            bool suppressedByForceEscape = ForbiddenRitesRoutine.ShouldAllowLateralWiggleInTick(
                didAdaptiveEscapeMove: false,
                canReKite: true,
                tookBurstHits: true,
                hostileCount: 4,
                forceAdaptiveEscape: true,
                nowMs: 10_000,
                lastWiggleMs: 1_000);
            Assert.False(suppressedByForceEscape);
        }

        [Fact]
        public void WeaponSet2ReturnGuard_SkipsWaitWhenNoSwapOccurredOrCooldownActive()
        {
            // Normal Weapon Set 1 cast -> no swap occurred, skip 140ms + 80ms wait
            Assert.False(ForbiddenRitesRoutine.ShouldPerformWeaponSet2Return(true, 1, 1, 5000));

            // Already in Weapon Set 2 without a pending deferred return -> no 1->2 swap occurred, skip 140ms + 80ms wait
            Assert.False(ForbiddenRitesRoutine.ShouldPerformWeaponSet2Return(true, 2, 2, 5000));

            // Actual 1->2 swap, but 1000ms return cooldown still active -> skip wasted 140ms wait (return deferred)
            Assert.False(ForbiddenRitesRoutine.ShouldPerformWeaponSet2Return(true, 1, 2, 999, hasPendingReturn: true));

            // Subsequent universal-set cast (pre=2, post=2) with pending deferred return once >=1000ms cooldown expires -> recovers Set 1
            Assert.True(ForbiddenRitesRoutine.ShouldPerformWeaponSet2Return(true, 2, 2, 1000, hasPendingReturn: true));
            Assert.False(ForbiddenRitesRoutine.ShouldPerformWeaponSet2Return(true, 2, 2, 999, hasPendingReturn: true));

            // Setting disabled -> never wait/swap back even with pending return
            Assert.False(ForbiddenRitesRoutine.ShouldPerformWeaponSet2Return(false, 1, 2, 5000, hasPendingReturn: true));

            // Actual 1->2 swap with cooldown elapsed -> wait & swap back
            Assert.True(ForbiddenRitesRoutine.ShouldPerformWeaponSet2Return(true, 1, 2, 1000));

            // Post-cast delay helper respects health safety floor (<65% skips extra delay) and 140ms cap
            Assert.Equal(0, ForbiddenRitesRoutine.ComputeWeaponSet2PostCastDelayMs(300, 64f));
            Assert.Equal(140, ForbiddenRitesRoutine.ComputeWeaponSet2PostCastDelayMs(300, 90f));
            Assert.Equal(45, ForbiddenRitesRoutine.ComputeWeaponSet2PostCastDelayMs(65, 90f));
        }

        [Fact]
        public void ForbiddenRitesRoutine_NoBlockingCallsOrTickCount64()
        {
            string root = SuiteTestHelpers.ResolveRepoRoot();
            string routineSrc = SuiteTestHelpers.ReadPartialSources(Path.Combine(root, "ForbiddenRitesSuite", "ForbiddenRitesRoutine"), "ForbiddenRitesRoutine");

            Assert.DoesNotContain("Thread.Sleep", routineSrc);
            Assert.DoesNotContain("Task.Run", routineSrc);
            Assert.DoesNotContain("Environment.TickCount64", routineSrc);
        }

        [Fact]
        public void SelectGenericRotationAction_MeleeAndQuarterstaffWithoutLos_ReturnWalkThenStrikeInsteadOfLeapingOrStalling()
        {
            string root = SuiteTestHelpers.ResolveRepoRoot();
            var warriorPlan = GenericBuildRotationPlan.FromJson(
                File.ReadAllText(Path.Combine(root, "BuildProfiles", "Warrior_Sunder_Titan.json")), 80);
            var monkPlan = GenericBuildRotationPlan.FromJson(
                File.ReadAllText(Path.Combine(root, "BuildProfiles", "Monk_TempestFlurry_Invoker.json")), 80);

            var warriorBounds = new[]
            {
                new BoundSkillSnapshot { Slot = 1, Name = "Seismic Cry", CanUse = true, IsOffensive = false },
                new BoundSkillSnapshot { Slot = 2, Name = "Leap Slam", CanUse = true },
                new BoundSkillSnapshot { Slot = 3, Name = "Sunder", CanUse = true },
                new BoundSkillSnapshot { Slot = 4, Name = "Mace Strike", CanUse = true }
            };

            // 1. Buff still fires without target LoS
            var buffFirst = ForbiddenRitesRoutine.SelectGenericRotationAction(warriorPlan, new GenericRotationContext
            {
                TargetDistance = 24f,
                HasLineOfSight = false,
                HostileCount = 3,
                NowMs = 10_000,
                BoundSkills = warriorBounds
            });
            Assert.Equal(GenericRotationActionKind.CastBuffOrGuard, buffFirst.ActionKind);
            Assert.Equal("Seismic Cry", buffFirst.SkillName);

            // 2. With buff active and !HasLineOfSight, Warrior must WalkThenStrike (not Leap Slam into wall)
            var warriorWalkThenStrike = ForbiddenRitesRoutine.SelectGenericRotationAction(warriorPlan, new GenericRotationContext
            {
                TargetDistance = 24f,
                HasLineOfSight = false,
                HostileCount = 3,
                NowMs = 10_000,
                ActivePlayerBuffs = new[] { "seismic_cry" },
                BoundSkills = warriorBounds
            });
            Assert.Equal(GenericRotationActionKind.WalkThenStrike, warriorWalkThenStrike.ActionKind);
            Assert.True(warriorWalkThenStrike.MoveCloser);
            Assert.Equal(3, warriorWalkThenStrike.Slot);
            Assert.Equal("Sunder", warriorWalkThenStrike.SkillName);

            // 3. Quarterstaff within 18f but !HasLineOfSight (around pillar) also uses WalkThenStrike
            var monkWalkThenStrike = ForbiddenRitesRoutine.SelectGenericRotationAction(monkPlan, new GenericRotationContext
            {
                TargetDistance = 14f,
                HasLineOfSight = false,
                HostileCount = 1,
                NowMs = 10_000,
                ActivePlayerBuffs = new[] { "charged_staff" },
                BoundSkills = new[]
                {
                    new BoundSkillSnapshot { Slot = 1, Name = "Shattering Palm", CanUse = true },
                    new BoundSkillSnapshot { Slot = 2, Name = "Tempest Flurry", CanUse = true }
                }
            });
            Assert.Equal(GenericRotationActionKind.WalkThenStrike, monkWalkThenStrike.ActionKind);
            Assert.True(monkWalkThenStrike.MoveCloser);
            Assert.Equal(2, monkWalkThenStrike.Slot);
            Assert.Equal("Tempest Flurry", monkWalkThenStrike.SkillName);
        }

        [Fact]
        public void SelectGenericRotationAction_BowAndCrossbow_IgnoreLowCasterMaxCastRange_RepositionOnNoLos_AndRespectManaCost()
        {
            string root = SuiteTestHelpers.ResolveRepoRoot();
            var rangerPlan = GenericBuildRotationPlan.FromJson(
                File.ReadAllText(Path.Combine(root, "BuildProfiles", "Ranger_LightningArrow_Deadeye.json")), 80);
            var mercPlan = GenericBuildRotationPlan.FromJson(
                File.ReadAllText(Path.Combine(root, "BuildProfiles", "Mercenary_Crossbow_Witchhunter.json")), 80);

            var rangerBounds = new[]
            {
                new BoundSkillSnapshot { Slot = 1, Name = "Lightning Arrow", CanUse = true, ManaCost = 22 },
                new BoundSkillSnapshot { Slot = 2, Name = "Bow Shot", CanUse = true, ManaCost = 0 }
            };

            // Bow with low caster MaxCastRange=24f still attacks at 45f (within Bow PreferredEngageRange=54f)
            var bowAt45f = ForbiddenRitesRoutine.SelectGenericRotationAction(rangerPlan, new GenericRotationContext
            {
                TargetDistance = 45f,
                HasLineOfSight = true,
                MaxCastRange = 24f,
                HostileCount = 4,
                PlayerMana = 100,
                NowMs = 10_000,
                ActivePlayerBuffs = new[] { "wind_dancer" },
                BoundSkills = rangerBounds
            });
            Assert.Equal(GenericRotationActionKind.CastAoE, bowAt45f.ActionKind);
            Assert.Equal("Lightning Arrow", bowAt45f.SkillName);

            // Bow with !HasLineOfSight repositions via MoveIntoRange
            var bowNoLos = ForbiddenRitesRoutine.SelectGenericRotationAction(rangerPlan, new GenericRotationContext
            {
                TargetDistance = 25f,
                HasLineOfSight = false,
                HostileCount = 2,
                PlayerMana = 100,
                NowMs = 10_000,
                ActivePlayerBuffs = new[] { "wind_dancer" },
                BoundSkills = rangerBounds
            });
            Assert.Equal(GenericRotationActionKind.MoveIntoRange, bowNoLos.ActionKind);
            Assert.True(bowNoLos.MoveCloser);

            // Bow low mana (PlayerMana=10 < Lightning Arrow ManaCost=22) falls back to 0-mana Bow Shot
            var bowManaFallback = ForbiddenRitesRoutine.SelectGenericRotationAction(rangerPlan, new GenericRotationContext
            {
                TargetDistance = 30f,
                HasLineOfSight = true,
                HostileCount = 4,
                PlayerMana = 10,
                NowMs = 10_000,
                ActivePlayerBuffs = new[] { "wind_dancer" },
                BoundSkills = rangerBounds
            });
            Assert.Equal(GenericRotationActionKind.CastPrimary, bowManaFallback.ActionKind);
            Assert.Equal("Bow Shot", bowManaFallback.SkillName);

            // Crossbow with low caster MaxCastRange=24f still attacks at 44f (within Crossbow PreferredEngageRange=50f)
            var xbowAt44f = ForbiddenRitesRoutine.SelectGenericRotationAction(mercPlan, new GenericRotationContext
            {
                TargetDistance = 44f,
                HasLineOfSight = true,
                MaxCastRange = 24f,
                HostileCount = 1,
                PlayerMana = 100,
                NowMs = 10_000,
                ActiveCrossbowAmmoSkill = "Galvanic Shards",
                ActivePlayerBuffs = new[] { "sorcery_ward" },
                BoundSkills = new[]
                {
                    new BoundSkillSnapshot { Slot = 1, Name = "Galvanic Shards", CanUse = true, IsCrossbowAmmo = true },
                    new BoundSkillSnapshot { Slot = 2, Name = "Crossbow Shot", CanUse = true }
                }
            });
            Assert.Equal(GenericRotationActionKind.CastPrimary, xbowAt44f.ActionKind);
            Assert.Equal("Crossbow Shot", xbowAt44f.SkillName);
        }

        [Fact]
        public void HazardSectionsAAndB_FallBackToWiggleWhenKiteHitsArenaWall_AndPreserveUrgent16fDodge()
        {
            var myPos = new Vector2i(100, 100);
            var hazardPos = new Vector2i(110, 100);
            var lateralSafeSpot = new Vector2i(100, 120);

            ForbiddenRitesRoutine.HazardSpotFinder wallBlockedKite = (Vector2i p, Vector2i t, int d, out Vector2i spot) =>
            {
                spot = Vector2i.Zero;
                return false;
            };

            ForbiddenRitesRoutine.HazardSpotFinder lateralWiggle = (Vector2i p, Vector2i t, int d, out Vector2i spot) =>
            {
                spot = lateralSafeSpot;
                return true;
            };

            // Section A (1): Urgent ThreatSense explosion (<= 16f) blocked by wall -> falls back to wiggle with urgentExplosion=true (Keys.Space)
            bool secAUrgent = ForbiddenRitesRoutine.TryEvaluateSectionAHazardEscape(
                myPos,
                hazardPos,
                distance: 14f,
                metadata: "Metadata/Effects/VolatilePlants/VolatileCore",
                name: "Volatile Core",
                isMonster: false,
                explosionCheckRadius: 22f,
                urgentExplosionRadius: 16f,
                groundDotRadius: 14f,
                wallBlockedKite,
                lateralWiggle,
                out Vector2i secASpot,
                out bool secAUrgentFlag);
            Assert.True(secAUrgent);
            Assert.Equal(lateralSafeSpot, secASpot);
            Assert.True(secAUrgentFlag);

            // Section A (2): Non-urgent ThreatSense explosion (> 16f, <= 22f) blocked by wall -> wiggle with urgentExplosion=false
            bool secANonUrgent = ForbiddenRitesRoutine.TryEvaluateSectionAHazardEscape(
                myPos,
                new Vector2i(119, 100),
                distance: 19f,
                metadata: "Metadata/Effects/BearerOnDeath",
                name: "Bearer",
                isMonster: false,
                explosionCheckRadius: 22f,
                urgentExplosionRadius: 16f,
                groundDotRadius: 14f,
                wallBlockedKite,
                lateralWiggle,
                out Vector2i secANonUrgentSpot,
                out bool secANonUrgentFlag);
            Assert.True(secANonUrgent);
            Assert.Equal(lateralSafeSpot, secANonUrgentSpot);
            Assert.False(secANonUrgentFlag);

            // Section A (3): Standalone ground DoT effect blocked by wall -> wiggle with urgentExplosion=false
            bool secAGroundDot = ForbiddenRitesRoutine.TryEvaluateSectionAHazardEscape(
                myPos,
                hazardPos,
                distance: 10f,
                metadata: "Metadata/Effects/ground_fire",
                name: string.Empty,
                isMonster: false,
                explosionCheckRadius: 22f,
                urgentExplosionRadius: 16f,
                groundDotRadius: 14f,
                wallBlockedKite,
                lateralWiggle,
                out Vector2i secADotSpot,
                out bool secADotUrgentFlag);
            Assert.True(secAGroundDot);
            Assert.Equal(lateralSafeSpot, secADotSpot);
            Assert.False(secADotUrgentFlag);

            // Section B: ActorComponent deployed ground effect blocked by wall -> falls back to wiggle and preserves urgent <=16f dodge
            bool secBDeployed = ForbiddenRitesRoutine.TryEvaluateSectionBDeployedEffectEscape(
                myPos,
                effectCenter: new Vector2i(112, 100), // distance 12f <= 16f & <= (15 + 7)
                radius: 15f,
                isActive: true,
                wallBlockedKite,
                lateralWiggle,
                out Vector2i secBSpot,
                out bool secBUrgentFlag);
            Assert.True(secBDeployed);
            Assert.Equal(lateralSafeSpot, secBSpot);
            Assert.True(secBUrgentFlag);

            // Section B: Tighter 12f secondary wiggle fallback when primary wiggle radius also hits corner geometry
            var tightCornerSpot = new Vector2i(100, 112);
            ForbiddenRitesRoutine.HazardSpotFinder tightCornerOnlyWiggle = (Vector2i p, Vector2i t, int d, out Vector2i spot) =>
            {
                if (d <= 12)
                {
                    spot = tightCornerSpot;
                    return true;
                }
                spot = Vector2i.Zero;
                return false;
            };
            bool secBTight = ForbiddenRitesRoutine.TryEvaluateSectionBDeployedEffectEscape(
                myPos,
                effectCenter: new Vector2i(115, 100),
                radius: 15f,
                isActive: true,
                wallBlockedKite,
                tightCornerOnlyWiggle,
                out Vector2i secBTightSpot,
                out bool secBTightUrgent);
            Assert.True(secBTight);
            Assert.Equal(tightCornerSpot, secBTightSpot);
            Assert.True(secBTightUrgent);

            // Section B: Outside safeRadius (radius + 7f = 22f) returns false
            bool secBOutside = ForbiddenRitesRoutine.TryEvaluateSectionBDeployedEffectEscape(
                myPos,
                effectCenter: new Vector2i(130, 100), // distance 30f > 22f
                radius: 15f,
                isActive: true,
                wallBlockedKite,
                lateralWiggle,
                out _,
                out _);
            Assert.False(secBOutside);
        }

        [Fact]
        public void ShouldCastPostPackUnearth_AllowsRecentCombat_SuppressesSingleCorpseSprintBraking()
        {
            // Recent combat (<= 8s): single corpse raises when boneMinions < 2
            Assert.True(ForbiddenRitesRoutine.ShouldCastPostPackUnearth(
                boneMinions: 0, corpseClusterCount: 1, msSinceLastUnearth: 3500, msSinceLastHostile: 4000, distFromLastPostUnearth: 20f));
            // Recent combat: >= 2 corpses raises when boneMinions < 6
            Assert.True(ForbiddenRitesRoutine.ShouldCastPostPackUnearth(
                boneMinions: 3, corpseClusterCount: 2, msSinceLastUnearth: 3500, msSinceLastHostile: 2000, distFromLastPostUnearth: 20f));
            // Recent combat: single corpse skipped when already have >= 2 bone minions
            Assert.False(ForbiddenRitesRoutine.ShouldCastPostPackUnearth(
                boneMinions: 2, corpseClusterCount: 1, msSinceLastUnearth: 3500, msSinceLastHostile: 2000, distFromLastPostUnearth: 20f));

            // Cleared-zone transit (> 8s since hostile): 1 corpse MUST NOT interrupt Spacebar Sprint
            Assert.False(ForbiddenRitesRoutine.ShouldCastPostPackUnearth(
                boneMinions: 0, corpseClusterCount: 1, msSinceLastUnearth: 12000, msSinceLastHostile: 15000, distFromLastPostUnearth: 50f));
            // Cleared-zone transit: 3+ corpses with 0 bone minions and >= 10s cooldown MAY raise
            Assert.True(ForbiddenRitesRoutine.ShouldCastPostPackUnearth(
                boneMinions: 0, corpseClusterCount: 3, msSinceLastUnearth: 10000, msSinceLastHostile: 15000, distFromLastPostUnearth: 50f));
            // Cleared-zone transit: already have bone minions -> do not brake
            Assert.False(ForbiddenRitesRoutine.ShouldCastPostPackUnearth(
                boneMinions: 1, corpseClusterCount: 4, msSinceLastUnearth: 12000, msSinceLastHostile: 15000, distFromLastPostUnearth: 50f));
        }

        [Fact]
        public void IsIgnoredDaemonNameOrMetadata_FiltersDntUnusedDebugProps()
        {
            Assert.True(ForbiddenRitesRoutine.IsIgnoredDaemonNameOrMetadata("[DNT-UNUSED] Frost Wall", ""));
            Assert.True(ForbiddenRitesRoutine.IsIgnoredDaemonNameOrMetadata("Daemon", "Metadata/Monsters/Anything"));
            Assert.False(ForbiddenRitesRoutine.IsIgnoredDaemonNameOrMetadata("Gemling Alchemist", "Metadata/Monsters/Gemling/Alchemist"));
        }

        [Fact]
        public void FlaskAndDefenseTask_ComputeConvalescenceCooldownMs_ThrottlesOnNoEsGain()
        {
            Assert.Equal(1500, ForbiddenRitesSuite.Bot.FlaskAndDefenseTask.ComputeConvalescenceCooldownMs(true, false, false));
            Assert.Equal(3000, ForbiddenRitesSuite.Bot.FlaskAndDefenseTask.ComputeConvalescenceCooldownMs(false, true, false));
            Assert.Equal(5000, ForbiddenRitesSuite.Bot.FlaskAndDefenseTask.ComputeConvalescenceCooldownMs(false, false, false));
            // Any previous attempt that produced no ES gain throttles back to 6000ms even during emergency/degen
            Assert.Equal(6000, ForbiddenRitesSuite.Bot.FlaskAndDefenseTask.ComputeConvalescenceCooldownMs(true, true, true));
            // Rising/stable ES from passive regen also throttles to 6000ms
            Assert.Equal(6000, ForbiddenRitesSuite.Bot.FlaskAndDefenseTask.ComputeConvalescenceCooldownMs(true, false, false, esIsRisingOrStable: true, criticalEsDrop: false));
            // Critical ES drop bypasses rising/stable throttle back to 1500ms
            Assert.Equal(1500, ForbiddenRitesSuite.Bot.FlaskAndDefenseTask.ComputeConvalescenceCooldownMs(true, false, false, esIsRisingOrStable: true, criticalEsDrop: true));
            // No-ES-gain takes precedence over criticalEsDrop (6000ms)
            Assert.Equal(6000, ForbiddenRitesSuite.Bot.FlaskAndDefenseTask.ComputeConvalescenceCooldownMs(true, false, true, esIsRisingOrStable: false, criticalEsDrop: true));
        }

        [Fact]
        public void GetBossTacticalProfile_Lumerius_UsesContinuousLateralOrbit()
        {
            var profile = ForbiddenRitesRoutine.GetBossTacticalProfile(
                "Lumerius, the Saviour",
                "Metadata/Monsters/Domerius/LumeriusBoss");
            Assert.Equal(36, profile.PreferredOrbitRadius);
            Assert.True(profile.LateralDodgeOnly);
            Assert.False(profile.DisableCloseBackKite);
            Assert.True(profile.ContinuousOrbit);
        }

        [Fact]
        public void ShouldCastProfaneRitualOnCorpse_UnblocksPackCorpseCastsAndRespectsGuards()
        {
            Assert.True(ForbiddenRitesRoutine.ShouldCastProfaneRitualOnCorpse(
                slotProfaneRitual: 11,
                hostileCount: 1,
                corpseCount: 1,
                manaPercent: 30f,
                isDeliriumFogSprintActive: false,
                elapsedSinceLastCastMs: 5000));

            Assert.False(ForbiddenRitesRoutine.ShouldCastProfaneRitualOnCorpse(-1, 1, 1, 50f, false, 6000));
            Assert.False(ForbiddenRitesRoutine.ShouldCastProfaneRitualOnCorpse(11, 0, 1, 50f, false, 6000));
            Assert.False(ForbiddenRitesRoutine.ShouldCastProfaneRitualOnCorpse(11, 1, 0, 50f, false, 6000));
            Assert.False(ForbiddenRitesRoutine.ShouldCastProfaneRitualOnCorpse(11, 1, 1, 29.9f, false, 6000));
            Assert.False(ForbiddenRitesRoutine.ShouldCastProfaneRitualOnCorpse(11, 1, 1, 50f, true, 6000));
            Assert.False(ForbiddenRitesRoutine.ShouldCastProfaneRitualOnCorpse(11, 1, 1, 50f, false, 4999));
        }

        [Fact]
        public void ShouldCastSoulrend_FiresOnRaresBossesAndDotActiveTargetsWithGuards()
        {
            Assert.True(ForbiddenRitesRoutine.ShouldCastSoulrend(5, Rarity.Rare, true, 25f, 1200));
            Assert.True(ForbiddenRitesRoutine.ShouldCastSoulrend(5, Rarity.Unique, true, 50f, 1500));
            Assert.False(ForbiddenRitesRoutine.ShouldCastSoulrend(5, Rarity.Rare, false, 25f, 1200));
            Assert.False(ForbiddenRitesRoutine.ShouldCastSoulrend(5, Rarity.Unique, false, 50f, 1500));
            Assert.False(ForbiddenRitesRoutine.ShouldCastSoulrend(5, Rarity.Normal, true, 50f, 1500));
            Assert.False(ForbiddenRitesRoutine.ShouldCastSoulrend(5, Rarity.Magic, true, 50f, 1500));

            Assert.False(ForbiddenRitesRoutine.ShouldCastSoulrend(5, Rarity.Normal, false, 50f, 1500));
            Assert.False(ForbiddenRitesRoutine.ShouldCastSoulrend(-1, Rarity.Unique, true, 50f, 1500));
            Assert.False(ForbiddenRitesRoutine.ShouldCastSoulrend(5, Rarity.Unique, true, 24.9f, 1500));
            Assert.False(ForbiddenRitesRoutine.ShouldCastSoulrend(5, Rarity.Unique, true, 50f, 1199));
        }

        [Fact]
        public void ShouldCastSoulrendOnPack_RequiresDecayAndTargetsMagicOrDenseNormalPacks()
        {
            Assert.True(ForbiddenRitesRoutine.ShouldCastSoulrendOnPack(5, Rarity.Magic, true, 1, 40f, 1800));
            Assert.True(ForbiddenRitesRoutine.ShouldCastSoulrendOnPack(5, Rarity.Normal, true, 3, 30f, 1800));
            Assert.False(ForbiddenRitesRoutine.ShouldCastSoulrendOnPack(5, Rarity.Normal, true, 2, 80f, 2500));
            Assert.False(ForbiddenRitesRoutine.ShouldCastSoulrendOnPack(5, Rarity.Magic, false, 5, 80f, 2500));
            Assert.False(ForbiddenRitesRoutine.ShouldCastSoulrendOnPack(5, Rarity.Normal, false, 6, 80f, 2500));
            Assert.False(ForbiddenRitesRoutine.ShouldCastSoulrendOnPack(5, Rarity.Magic, true, 3, 29.9f, 2500));
            Assert.False(ForbiddenRitesRoutine.ShouldCastSoulrendOnPack(5, Rarity.Magic, true, 3, 60f, 1799));
            Assert.False(ForbiddenRitesRoutine.ShouldCastSoulrendOnPack(-1, Rarity.Magic, true, 3, 60f, 2500));
        }

        [Fact]
        public void ShouldSkipSoloBossContagion_AllowsApplicationForDarkEffigyAndSkipsWhenActiveOrLowMana()
        {
            // Solo Unique boss with ED active, no Contagion yet, healthy mana -> DO NOT skip (allows Dark Effigy + Chaotic Freeze)
            Assert.False(ForbiddenRitesRoutine.ShouldSkipSoloBossContagion(1, Rarity.Unique, true, false, 60f));
            // Already has Contagion active -> skip recast
            Assert.True(ForbiddenRitesRoutine.ShouldSkipSoloBossContagion(1, Rarity.Unique, true, true, 60f));
            // Critically low mana while ED is ticking -> skip
            Assert.True(ForbiddenRitesRoutine.ShouldSkipSoloBossContagion(1, Rarity.Unique, true, false, 24.9f));
            // Multi-target pack or non-Unique -> never skip here
            Assert.False(ForbiddenRitesRoutine.ShouldSkipSoloBossContagion(2, Rarity.Unique, true, true, 10f));
            Assert.False(ForbiddenRitesRoutine.ShouldSkipSoloBossContagion(1, Rarity.Rare, true, true, 10f));
        }

        [Fact]
        public void DotAndDashMapClear_RulesMatchSpecAndLeaveRareUniqueUnchanged()
        {
            // Default ON (verify DefaultValueAttribute without touching JsonSettings disk state)
            var prop = typeof(ForbiddenRitesRoutineSettings).GetProperty(nameof(ForbiddenRitesRoutineSettings.EnableDotAndDashMapClear));
            Assert.NotNull(prop);
            var defAttr = (System.ComponentModel.DefaultValueAttribute)System.Attribute.GetCustomAttribute(prop, typeof(System.ComponentModel.DefaultValueAttribute));
            Assert.NotNull(defAttr);
            Assert.Equal(true, defAttr.Value);

            // Contagion-first even on 1-2 mobs so ED always spreads to incoming stragglers
            Assert.False(ForbiddenRitesRoutine.ShouldSkipContagionForDotAndDash(true, false, 1));
            Assert.False(ForbiddenRitesRoutine.ShouldSkipContagionForDotAndDash(true, false, 2));
            Assert.False(ForbiddenRitesRoutine.ShouldSkipContagionForDotAndDash(true, false, 3));
            // Disabled or Rare/Unique -> never skip Contagion
            Assert.False(ForbiddenRitesRoutine.ShouldSkipContagionForDotAndDash(false, false, 1));
            Assert.False(ForbiddenRitesRoutine.ShouldSkipContagionForDotAndDash(true, true, 1));
            Assert.False(ForbiddenRitesRoutine.ShouldSkipContagionForDotAndDash(true, true, 2));

            // 3+ Normal/Magic packs: suppress extra ED (8e) only when both DoTs are already active in the pack
            Assert.True(ForbiddenRitesRoutine.ShouldSuppressExtraEdForDotAndDash(true, false, 3, true, true));
            Assert.True(ForbiddenRitesRoutine.ShouldSuppressExtraEdForDotAndDash(true, false, 6, true, true));
            Assert.False(ForbiddenRitesRoutine.ShouldSuppressExtraEdForDotAndDash(true, false, 3, true, false));
            Assert.False(ForbiddenRitesRoutine.ShouldSuppressExtraEdForDotAndDash(true, false, 3, false, true));
            Assert.False(ForbiddenRitesRoutine.ShouldSuppressExtraEdForDotAndDash(true, false, 2, true, true));
            // Disabled or Rare/Unique -> never suppress extra ED
            Assert.False(ForbiddenRitesRoutine.ShouldSuppressExtraEdForDotAndDash(false, false, 4, true, true));
            Assert.False(ForbiddenRitesRoutine.ShouldSuppressExtraEdForDotAndDash(true, true, 4, true, true));

            // Profane Ritual (8e2): skip on pure Normal/Magic trash, keep on Rare/Unique or when disabled
            Assert.True(ForbiddenRitesRoutine.ShouldSkipProfaneRitualForDotAndDash(true, false));
            Assert.False(ForbiddenRitesRoutine.ShouldSkipProfaneRitualForDotAndDash(true, true));
            Assert.False(ForbiddenRitesRoutine.ShouldSkipProfaneRitualForDotAndDash(false, false));

            // Small-pack rush: <= 5 Normal/Magic mobs > 14f away in Endgame maps (no Rare/Unique, not Ritual/boss gate, healthy HP/ES)
            Assert.True(ForbiddenRitesRoutine.ShouldRushSmallTrashPack(true, true, false, false, 1, 22f, false));
            Assert.True(ForbiddenRitesRoutine.ShouldRushSmallTrashPack(true, true, false, false, 5, 14.1f, false));
            Assert.False(ForbiddenRitesRoutine.ShouldRushSmallTrashPack(true, true, false, false, 6, 30f, false));
            Assert.False(ForbiddenRitesRoutine.ShouldRushSmallTrashPack(true, true, false, false, 3, 14.0f, false));
            Assert.False(ForbiddenRitesRoutine.ShouldRushSmallTrashPack(true, true, false, true, 2, 30f, false));
            Assert.False(ForbiddenRitesRoutine.ShouldRushSmallTrashPack(true, true, true, false, 3, 30f, false));
            Assert.False(ForbiddenRitesRoutine.ShouldRushSmallTrashPack(true, false, false, false, 3, 30f, false));
            Assert.False(ForbiddenRitesRoutine.ShouldRushSmallTrashPack(true, true, false, false, 3, 30f, true));
            Assert.False(ForbiddenRitesRoutine.ShouldRushSmallTrashPack(false, true, false, false, 3, 30f, false));
        }

        [Fact]
        public void IsAsalaSandstormAreaId_OnlyMatchesAct2Zones()
        {
            Assert.True(ForbiddenRitesRoutine.IsAsalaSandstormAreaId("G2_10"));
            Assert.True(ForbiddenRitesRoutine.IsAsalaSandstormAreaId("C_G2_9"));
            Assert.False(ForbiddenRitesRoutine.IsAsalaSandstormAreaId("G5_16"));
            Assert.False(ForbiddenRitesRoutine.IsAsalaSandstormAreaId("G6_town"));
            Assert.False(ForbiddenRitesRoutine.IsAsalaSandstormAreaId("MapCrypt"));
            Assert.False(ForbiddenRitesRoutine.IsAsalaSandstormAreaId(""));
        }

        [Fact]
        public void ShouldEscapeNormalPack_SkipsTwoMobKiteAtHighVitalsButProtectsWhenLowOrSwarmed()
        {
            // Healthy Hybrid Lich (100% HP, 96% ES) with 2 Normal mobs at 12f -> stand & cast
            Assert.False(ForbiddenRitesRoutine.ShouldEscapeNormalPack(
                hpPct: 100f, esPct: 96f, isHybridOrCi: true, esDefensiveTrigger: false, effectiveHpPct: 98f,
                closestDist: 12f, closestRarity: Rarity.Normal, closeHostileCount: 2,
                kiteDistThreshold: 18f, forceAdaptiveEscape: false, adaptiveRange: 10f, allowNonEmergencyEscape: false));

            // Damaged ES (<70%) with 2 Normal mobs at 12f -> kite
            Assert.True(ForbiddenRitesRoutine.ShouldEscapeNormalPack(
                hpPct: 100f, esPct: 60f, isHybridOrCi: true, esDefensiveTrigger: false, effectiveHpPct: 75f,
                closestDist: 12f, closestRarity: Rarity.Normal, closeHostileCount: 2,
                kiteDistThreshold: 18f, forceAdaptiveEscape: false, adaptiveRange: 10f, allowNonEmergencyEscape: false));

            // 4 close Normal mobs even at 100% ES -> kite
            Assert.True(ForbiddenRitesRoutine.ShouldEscapeNormalPack(
                hpPct: 100f, esPct: 100f, isHybridOrCi: true, esDefensiveTrigger: false, effectiveHpPct: 100f,
                closestDist: 12f, closestRarity: Rarity.Normal, closeHostileCount: 4,
                kiteDistThreshold: 18f, forceAdaptiveEscape: false, adaptiveRange: 10f, allowNonEmergencyEscape: false));

            // Rare at 12f -> kite
            Assert.True(ForbiddenRitesRoutine.ShouldEscapeNormalPack(
                hpPct: 100f, esPct: 100f, isHybridOrCi: true, esDefensiveTrigger: false, effectiveHpPct: 100f,
                closestDist: 12f, closestRarity: Rarity.Rare, closeHostileCount: 1,
                kiteDistThreshold: 18f, forceAdaptiveEscape: false, adaptiveRange: 10f, allowNonEmergencyEscape: false));
        }

        [Fact]
        public void ShouldCastDespairOnPack_UsesLowerThresholdWhenCurseLimitAtLeastTwo()
        {
            Assert.True(ForbiddenRitesRoutine.ShouldCastDespairOnPack(
                curseLimit: 2, primaryRarity: Rarity.Normal, packNearTarget: 3, packHasMagicOrHigher: false,
                manaPercent: 50f, isDeliriumFogSprint: false, msSinceLastPackCurse: 4000, isChaosResistant: false, isRegenOrEs: false));

            Assert.False(ForbiddenRitesRoutine.ShouldCastDespairOnPack(
                curseLimit: 1, primaryRarity: Rarity.Normal, packNearTarget: 3, packHasMagicOrHigher: false,
                manaPercent: 50f, isDeliriumFogSprint: false, msSinceLastPackCurse: 4000, isChaosResistant: false, isRegenOrEs: false));

            Assert.True(ForbiddenRitesRoutine.ShouldCastDespairOnPack(
                curseLimit: 1, primaryRarity: Rarity.Rare, packNearTarget: 1, packHasMagicOrHigher: true,
                manaPercent: 10f, isDeliriumFogSprint: true, msSinceLastPackCurse: 0, isChaosResistant: false, isRegenOrEs: false));
        }

        [Fact]
        public void ShouldOpenSingleTargetWithDarkEffigy_PrioritizesEffigyWhenSoulExtractionOrSoulrendAvailable()
        {
            Assert.True(ForbiddenRitesRoutine.ShouldOpenSingleTargetWithDarkEffigy(
                autoDeployEnabled: true, slotDarkEffigy: 7, slotSoulExtraction: 6, slotSoulrend: 5,
                primaryRarity: Rarity.Unique, activeEffigyCount: 0, desiredEffigies: 2,
                isBossInSpawnDrWindow: false, denseClosePack: false, msSinceLastDarkEffigy: 1500, effigyCooldownMs: 1200));

            Assert.True(ForbiddenRitesRoutine.ShouldOpenSingleTargetWithDarkEffigy(
                autoDeployEnabled: true, slotDarkEffigy: 7, slotSoulExtraction: -1, slotSoulrend: 5,
                primaryRarity: Rarity.Rare, activeEffigyCount: 1, desiredEffigies: 2,
                isBossInSpawnDrWindow: false, denseClosePack: false, msSinceLastDarkEffigy: 950, effigyCooldownMs: 900));

            // Blocked for Normal/Magic, cap reached, spawn DR, dense close pack, or cooldown
            Assert.False(ForbiddenRitesRoutine.ShouldOpenSingleTargetWithDarkEffigy(
                true, 7, 6, 5, Rarity.Magic, 0, 2, false, false, 2000, 1200));
            Assert.False(ForbiddenRitesRoutine.ShouldOpenSingleTargetWithDarkEffigy(
                true, 7, 6, 5, Rarity.Unique, 2, 2, false, false, 2000, 900));
            Assert.False(ForbiddenRitesRoutine.ShouldOpenSingleTargetWithDarkEffigy(
                true, 7, 6, 5, Rarity.Unique, 0, 2, true, false, 2000, 1200));
            Assert.False(ForbiddenRitesRoutine.ShouldOpenSingleTargetWithDarkEffigy(
                true, 7, -1, -1, Rarity.Unique, 0, 2, false, false, 2000, 1200));
        }

        [Fact]
        public void ShouldCastSingleTargetSoulExtraction_TriggersWithEdAndDecayOrContagion()
        {
            Assert.True(ForbiddenRitesRoutine.ShouldCastSingleTargetSoulExtraction(Rarity.Unique, true, true, false, 3500));
            Assert.True(ForbiddenRitesRoutine.ShouldCastSingleTargetSoulExtraction(Rarity.Rare, false, true, true, 3500));
            Assert.False(ForbiddenRitesRoutine.ShouldCastSingleTargetSoulExtraction(Rarity.Unique, false, true, false, 3500));
            Assert.False(ForbiddenRitesRoutine.ShouldCastSingleTargetSoulExtraction(Rarity.Unique, true, false, true, 3500));
            Assert.False(ForbiddenRitesRoutine.ShouldCastSingleTargetSoulExtraction(Rarity.Magic, true, true, true, 3500));
            Assert.False(ForbiddenRitesRoutine.ShouldCastSingleTargetSoulExtraction(Rarity.Unique, true, true, true, 3499));
            Assert.False(ForbiddenRitesRoutine.ShouldCastSingleTargetSoulExtraction(Rarity.Unique, true, true, true, 5000, 3500, 12f));
            Assert.True(ForbiddenRitesRoutine.ShouldCastSingleTargetSoulExtraction(Rarity.Unique, true, true, true, 5000, 3500, 28f));
        }

        [Fact]
        public void GetBossTacticalProfile_TavakaiDreamBoss_UsesRangedLateralContinuousOrbit()
        {
            var profile = ForbiddenRitesRoutine.GetBossTacticalProfile(
                "Tavakai, the Ngakuramakoi",
                "Metadata/Monsters/KaruiJadePalaceBoss/TavakaiDreamBoss",
                isMapArea: false);
            Assert.Equal(34, profile.PreferredOrbitRadius);
            Assert.True(profile.LateralDodgeOnly);
            Assert.True(profile.ContinuousOrbit);
        }

        [Fact]
        public void GetBossTacticalProfile_OrianaAndTheBeast_UseRangedLateralContinuousOrbit()
        {
            var oriana = ForbiddenRitesRoutine.GetBossTacticalProfile(
                "Oriana, the Fractured",
                "Metadata/Monsters/Act6/OrianaBoss",
                isMapArea: false);
            Assert.Equal(34, oriana.PreferredOrbitRadius);
            Assert.True(oriana.LateralDodgeOnly);
            Assert.True(oriana.ContinuousOrbit);

            var beast = ForbiddenRitesRoutine.GetBossTacticalProfile(
                "The Beast",
                "Metadata/Monsters/Act6/NightmareBeast",
                isMapArea: false);
            Assert.Equal(34, beast.PreferredOrbitRadius);
            Assert.True(beast.LateralDodgeOnly);
            Assert.True(beast.ContinuousOrbit);

            var beastPhase1 = ForbiddenRitesRoutine.GetBossTacticalProfile(
                "The Beast",
                "Metadata/Monsters/TheBeast/Phase1/TheBeastPhase1",
                isMapArea: false);
            Assert.Equal(34, beastPhase1.PreferredOrbitRadius);
            Assert.True(beastPhase1.LateralDodgeOnly);
            Assert.True(beastPhase1.ContinuousOrbit);

            var beastPhase2MetaOnly = ForbiddenRitesRoutine.GetBossTacticalProfile(
                "",
                "Metadata/Monsters/TheBeast/Phase2/TheBeastPhase2",
                isMapArea: false);
            Assert.Equal(34, beastPhase2MetaOnly.PreferredOrbitRadius);
            Assert.True(beastPhase2MetaOnly.LateralDodgeOnly);
            Assert.True(beastPhase2MetaOnly.ContinuousOrbit);
        }

        [Fact]
        public void TheBeastPhase1_MultiPartAim_DaemonFilter_AndTelegraphHelpers()
        {
            var myPos = new Vector2i(10065, 1338);
            var rootPos = new Vector2i(10098, 1258);
            var proxies = new List<Vector2i>
            {
                new Vector2i(10098, 1352),
                new Vector2i(10111, 1354),
                new Vector2i(10084, 1352),
                new Vector2i(10070, 1354),
                new Vector2i(10092, 1362),
                new Vector2i(10065, 1600) // >200f from root -> ignored
            };
            Vector2i aim = ForbiddenRitesRoutine.PickBestMultiPartBossAimPosition(myPos, rootPos, proxies, out bool usedProxy);
            Assert.True(usedProxy);
            Assert.Equal(new Vector2i(10070, 1354), aim);

            Vector2i fallback = ForbiddenRitesRoutine.PickBestMultiPartBossAimPosition(myPos, rootPos, Array.Empty<Vector2i>(), out bool usedFallbackProxy);
            Assert.False(usedFallbackProxy);
            Assert.Equal(rootPos, fallback);

            Assert.True(ForbiddenRitesRoutine.IsIgnoredDaemonNameOrMetadata("N/A", "Metadata/Monsters/TheBeast/Phase1/TheBeastPhase1Tentacle"));
            Assert.True(ForbiddenRitesRoutine.IsIgnoredDaemonNameOrMetadata("N/A", "Metadata/Monsters/TheBeast/Phase1/TheBeastPhase1TentacleMouth"));
            Assert.True(ForbiddenRitesRoutine.IsIgnoredDaemonNameOrMetadata("N/A", "Metadata/Monsters/TheBeast/Phase1/TheBeastPhase1TentacleTripple"));
            Assert.False(ForbiddenRitesRoutine.IsIgnoredDaemonNameOrMetadata("The Beast", "Metadata/Monsters/TheBeast/Phase1/TheBeastPhase1"));

            Assert.True(ForbiddenRitesRoutine.IsBeastTelegraphSkill("geometry_spell", ""));
            Assert.True(ForbiddenRitesRoutine.IsBeastTelegraphSkill("change_to_stance1", ""));
            Assert.False(ForbiddenRitesRoutine.IsBeastTelegraphSkill("Basic Attack", "Basic Attack"));
        }

        [Fact]
        public void SelectGenericRotationAction_FallbackOffensive_RespectsRareOrUniqueOnlyAndPackSize()
        {
            string root = SuiteTestHelpers.ResolveRepoRoot();
            var warriorPlan = GenericBuildRotationPlan.FromJson(
                File.ReadAllText(Path.Combine(root, "BuildProfiles", "Warrior_Sunder_Titan.json")), 80);

            var hammerOnly = new[]
            {
                new BoundSkillSnapshot { Slot = 5, Name = "Hammer of the Gods", CanUse = true, IsOffensive = true }
            };

            var normalSingleCtx = new GenericRotationContext
            {
                TargetDistance = 10f,
                HasLineOfSight = true,
                TargetIsRareOrUnique = false,
                HostileCount = 1,
                PlayerMana = 200,
                PlayerManaPercent = 100f,
                NowMs = 10_000,
                BoundSkills = hammerOnly
            };

            // Issue #4 regression: Hammer of the Gods (RareOrUniqueOnly) must NOT fire via FallbackOffensive on a single normal enemy
            var skipped = ForbiddenRitesRoutine.SelectGenericRotationAction(warriorPlan, normalSingleCtx);
            Assert.Equal(GenericRotationActionKind.None, skipped.ActionKind);

            // Issue #4b regression: Without LoS, WalkThenStrike fallback must also block RareOrUniqueOnly Hammer of the Gods
            var noLosNormalCtx = new GenericRotationContext
            {
                TargetDistance = 10f,
                HasLineOfSight = false,
                TargetIsRareOrUnique = false,
                HostileCount = 1,
                PlayerMana = 200,
                PlayerManaPercent = 100f,
                NowMs = 10_000,
                BoundSkills = hammerOnly
            };
            var skippedNoLos = ForbiddenRitesRoutine.SelectGenericRotationAction(warriorPlan, noLosNormalCtx);
            Assert.NotEqual("Hammer of the Gods", skippedNoLos.SkillName);

            // When an unlisted offensive fallback skill is also bound, it falls back to that skill instead of Hammer
            var hammerAndUnlisted = new[]
            {
                new BoundSkillSnapshot { Slot = 1, Name = "Basic Slash", CanUse = true, IsOffensive = true },
                new BoundSkillSnapshot { Slot = 5, Name = "Hammer of the Gods", CanUse = true, IsOffensive = true }
            };
            var normalWithFallbackCtx = new GenericRotationContext
            {
                TargetDistance = 10f,
                HasLineOfSight = true,
                TargetIsRareOrUnique = false,
                HostileCount = 1,
                PlayerMana = 200,
                PlayerManaPercent = 100f,
                NowMs = 10_000,
                BoundSkills = hammerAndUnlisted
            };
            var basicFallback = ForbiddenRitesRoutine.SelectGenericRotationAction(warriorPlan, normalWithFallbackCtx);
            Assert.Equal(GenericRotationActionKind.FallbackOffensive, basicFallback.ActionKind);
            Assert.Equal("Basic Slash", basicFallback.SkillName);

            // Against a Rare/Unique target, Hammer of the Gods fires normally
            var rareCtx = new GenericRotationContext
            {
                TargetDistance = 10f,
                HasLineOfSight = true,
                TargetIsRareOrUnique = true,
                HostileCount = 1,
                PlayerMana = 200,
                PlayerManaPercent = 100f,
                NowMs = 10_000,
                BoundSkills = hammerOnly
            };
            var rareDecision = ForbiddenRitesRoutine.SelectGenericRotationAction(warriorPlan, rareCtx);
            Assert.Equal("Hammer of the Gods", rareDecision.SkillName);
        }
    }
}
