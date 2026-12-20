using System;
using System.Collections.Generic;
using System.IO;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.GameData;
using ForbiddenRitesSuite.Bot;
using Xunit;

namespace ForbiddenRitesSuite.Tests
{
    [Collection("WaystoneManagerState")]
    public class EndgameSafeguardsTests
    {
        // =====================================================================
        // 1. TrialOfChaosTask Campaign / Act / Map-Safe Gating
        // =====================================================================

        [Fact]
        public void TrialOfChaos_BlocksCampaignActs1To2AndActs4To6_EvenWithQualifyingUltimatum()
        {
            // Act 1 & Act 2 towns/fields must never be hijacked
            Assert.False(TrialOfChaosTask.ShouldActivelySeekTempleOfChaos(
                isInGame: true, hasMe: true, enableTrialOfChaos: true, autoRunEndgameUltimatums: true,
                hasQualifyingUltimatum: true, inChaosArea: false, isMap: false,
                currentAct: 1, currentAreaId: "G1_town", isTownOrHideout: true,
                isEndgameUnlocked: false, hasOpenUnfinishedMapPortal: false,
                hasAct4PlusWaypoint: false, hasChaosOrChimeralWaypoint: true, hasActiveNonChaosCampaignQuest: false));

            Assert.False(TrialOfChaosTask.ShouldActivelySeekTempleOfChaos(
                isInGame: true, hasMe: true, enableTrialOfChaos: true, autoRunEndgameUltimatums: true,
                hasQualifyingUltimatum: true, inChaosArea: false, isMap: false,
                currentAct: 2, currentAreaId: "G2_town", isTownOrHideout: true,
                isEndgameUnlocked: false, hasOpenUnfinishedMapPortal: false,
                hasAct4PlusWaypoint: false, hasChaosOrChimeralWaypoint: true, hasActiveNonChaosCampaignQuest: false));

            // Acts 4-6 campaign must never be hijacked (matching Task.SekhemasTrial curAct >= 4 guard)
            foreach (int act in new[] { 4, 5, 6 })
            {
                Assert.False(TrialOfChaosTask.ShouldActivelySeekTempleOfChaos(
                    isInGame: true, hasMe: true, enableTrialOfChaos: true, autoRunEndgameUltimatums: true,
                    hasQualifyingUltimatum: true, inChaosArea: false, isMap: false,
                    currentAct: act, currentAreaId: $"G{act}_town", isTownOrHideout: true,
                    isEndgameUnlocked: false, hasOpenUnfinishedMapPortal: false,
                    hasAct4PlusWaypoint: true, hasChaosOrChimeralWaypoint: true, hasActiveNonChaosCampaignQuest: false));
            }
        }

        [Fact]
        public void TrialOfChaos_BlocksAct3FieldZonesAndActiveNonChaosQuests_AllowsChimeralWetlandsAndChaosArea()
        {
            // Holding an Ultimatum in Act 3 field zones outside Chimeral Wetlands (e.g. G3_3, G3_6_1, G3_11, G3_17) must not hijack
            foreach (string zoneId in new[] { "G3_1", "G3_3", "G3_6_1", "G3_6_2", "G3_7", "G3_11", "G3_14", "G3_17" })
            {
                Assert.False(TrialOfChaosTask.ShouldActivelySeekTempleOfChaos(
                    isInGame: true, hasMe: true, enableTrialOfChaos: true, autoRunEndgameUltimatums: false,
                    hasQualifyingUltimatum: true, inChaosArea: false, isMap: false,
                    currentAct: 3, currentAreaId: zoneId, isTownOrHideout: false,
                    isEndgameUnlocked: false, hasOpenUnfinishedMapPortal: false,
                    hasAct4PlusWaypoint: false, hasChaosOrChimeralWaypoint: true, hasActiveNonChaosCampaignQuest: false));
            }

            // G3_town with active non-Chaos quest or without Chaos/Chimeral waypoint must not hijack
            Assert.False(TrialOfChaosTask.ShouldActivelySeekTempleOfChaos(
                isInGame: true, hasMe: true, enableTrialOfChaos: true, autoRunEndgameUltimatums: false,
                hasQualifyingUltimatum: true, inChaosArea: false, isMap: false,
                currentAct: 3, currentAreaId: "G3_town", isTownOrHideout: true,
                isEndgameUnlocked: false, hasOpenUnfinishedMapPortal: false,
                hasAct4PlusWaypoint: false, hasChaosOrChimeralWaypoint: true, hasActiveNonChaosCampaignQuest: true));

            Assert.False(TrialOfChaosTask.ShouldActivelySeekTempleOfChaos(
                isInGame: true, hasMe: true, enableTrialOfChaos: true, autoRunEndgameUltimatums: false,
                hasQualifyingUltimatum: true, inChaosArea: false, isMap: false,
                currentAct: 3, currentAreaId: "G3_town", isTownOrHideout: true,
                isEndgameUnlocked: false, hasOpenUnfinishedMapPortal: false,
                hasAct4PlusWaypoint: false, hasChaosOrChimeralWaypoint: false, hasActiveNonChaosCampaignQuest: false));

            // G3_5 (Chimeral Wetlands) and G3_town (with WP + no overriding quest) allow seeking Temple of Chaos
            Assert.True(TrialOfChaosTask.ShouldActivelySeekTempleOfChaos(
                isInGame: true, hasMe: true, enableTrialOfChaos: true, autoRunEndgameUltimatums: false,
                hasQualifyingUltimatum: true, inChaosArea: false, isMap: false,
                currentAct: 3, currentAreaId: "G3_5", isTownOrHideout: false,
                isEndgameUnlocked: false, hasOpenUnfinishedMapPortal: false,
                hasAct4PlusWaypoint: false, hasChaosOrChimeralWaypoint: true, hasActiveNonChaosCampaignQuest: false));

            Assert.True(TrialOfChaosTask.ShouldActivelySeekTempleOfChaos(
                isInGame: true, hasMe: true, enableTrialOfChaos: true, autoRunEndgameUltimatums: false,
                hasQualifyingUltimatum: true, inChaosArea: false, isMap: false,
                currentAct: 3, currentAreaId: "G3_town", isTownOrHideout: true,
                isEndgameUnlocked: false, hasOpenUnfinishedMapPortal: false,
                hasAct4PlusWaypoint: false, hasChaosOrChimeralWaypoint: true, hasActiveNonChaosCampaignQuest: false));

            // Once already inside Temple of Chaos Airlock/Trial arena, always allowed
            Assert.True(TrialOfChaosTask.ShouldActivelySeekTempleOfChaos(
                isInGame: true, hasMe: true, enableTrialOfChaos: true, autoRunEndgameUltimatums: false,
                hasQualifyingUltimatum: true, inChaosArea: true, isMap: false,
                currentAct: 3, currentAreaId: "G3_10_Airlock", isTownOrHideout: false,
                isEndgameUnlocked: false, hasOpenUnfinishedMapPortal: false,
                hasAct4PlusWaypoint: true, hasChaosOrChimeralWaypoint: true, hasActiveNonChaosCampaignQuest: true));
        }

        [Fact]
        public void TrialOfChaos_BlocksActiveMapsAndUnfinishedPortals_AllowsEndgameHideoutOnlyWhenOptedIn()
        {
            // Active map must NEVER return true (even with AutoRunEndgameUltimatums=true)
            Assert.False(TrialOfChaosTask.ShouldActivelySeekTempleOfChaos(
                isInGame: true, hasMe: true, enableTrialOfChaos: true, autoRunEndgameUltimatums: true,
                hasQualifyingUltimatum: true, inChaosArea: false, isMap: true,
                currentAct: 10, currentAreaId: "MapRustbowl", isTownOrHideout: false,
                isEndgameUnlocked: true, hasOpenUnfinishedMapPortal: false,
                hasAct4PlusWaypoint: true, hasChaosOrChimeralWaypoint: true, hasActiveNonChaosCampaignQuest: false));

            // Endgame Hideout with AutoRunEndgameUltimatums=false must not hijack
            Assert.False(TrialOfChaosTask.ShouldActivelySeekTempleOfChaos(
                isInGame: true, hasMe: true, enableTrialOfChaos: true, autoRunEndgameUltimatums: false,
                hasQualifyingUltimatum: true, inChaosArea: false, isMap: false,
                currentAct: 10, currentAreaId: "HideoutShoreline", isTownOrHideout: true,
                isEndgameUnlocked: true, hasOpenUnfinishedMapPortal: false,
                hasAct4PlusWaypoint: true, hasChaosOrChimeralWaypoint: true, hasActiveNonChaosCampaignQuest: false));

            // Open unfinished map portal in Hideout must not be hijacked
            Assert.False(TrialOfChaosTask.ShouldActivelySeekTempleOfChaos(
                isInGame: true, hasMe: true, enableTrialOfChaos: true, autoRunEndgameUltimatums: true,
                hasQualifyingUltimatum: true, inChaosArea: false, isMap: false,
                currentAct: 10, currentAreaId: "HideoutShoreline", isTownOrHideout: true,
                isEndgameUnlocked: true, hasOpenUnfinishedMapPortal: true,
                hasAct4PlusWaypoint: true, hasChaosOrChimeralWaypoint: true, hasActiveNonChaosCampaignQuest: false));

            // Endgame Hideout with AutoRunEndgameUltimatums=true and no open map portal -> allowed
            Assert.True(TrialOfChaosTask.ShouldActivelySeekTempleOfChaos(
                isInGame: true, hasMe: true, enableTrialOfChaos: true, autoRunEndgameUltimatums: true,
                hasQualifyingUltimatum: true, inChaosArea: false, isMap: false,
                currentAct: 10, currentAreaId: "HideoutShoreline", isTownOrHideout: true,
                isEndgameUnlocked: true, hasOpenUnfinishedMapPortal: false,
                hasAct4PlusWaypoint: true, hasChaosOrChimeralWaypoint: true, hasActiveNonChaosCampaignQuest: false));
        }

        [Fact]
        public void TrialOfChaos_HasActiveNonChaosCampaignQuest_DistinguishesAct3ProgressFromChaosTracker()
        {
            // Generic Act 3 tracker ("Legacy of the Vaal") or Chaos quest text alone should not falsely block G3_5
            Assert.False(TrialOfChaosTask.HasActiveNonChaosCampaignQuest(
                new[] { "G3_town", "G3_5", "G3_10_Airlock" },
                new[] { "Legacy of the Vaal: Explore Chimeral Wetlands", "Trial of Chaos: Enter the Temple of Chaos" }));

            // Post-G3_5 or Act 4+ waypoints indicate campaign progressed past Chimeral Wetlands
            Assert.True(TrialOfChaosTask.HasActiveNonChaosCampaignQuest(
                new[] { "G3_town", "G3_5", "G3_11" },
                Array.Empty<string>()));

            Assert.True(TrialOfChaosTask.HasActiveNonChaosCampaignQuest(
                new[] { "G3_town", "G3_5", "G4_town" },
                Array.Empty<string>()));

            // Explicit non-Chaos campaign quest text blocks hijacking from G3_town
            Assert.True(TrialOfChaosTask.HasActiveNonChaosCampaignQuest(
                new[] { "G3_town", "G3_5" },
                new[] { "Secrets of the Vaal: Defeat Queen of Filth in Apex of Filth" }));
        }

        // =====================================================================
        // 2. EndgameHubUnlockTask Origin Tower & Reliquary Vault Support
        // =====================================================================

        [Fact]
        public void EndgameHubUnlockTask_RecognizesOriginTowerAndReliquaryVault_AndMapsPendingHubQuests()
        {
            // Area name & ID matching
            Assert.True(EndgameHubUnlockTask.IsTargetEndgameHubArea("The Origin Tower"));
            Assert.True(EndgameHubUnlockTask.IsTargetEndgameHubArea("Origin Tower"));
            Assert.True(EndgameHubUnlockTask.IsTargetEndgameHubArea("The Reliquary Vault"));
            Assert.True(EndgameHubUnlockTask.IsTargetEndgameHubArea("Reliquary Vault"));
            Assert.True(EndgameHubUnlockTask.IsTargetEndgameHubArea(string.Empty, "MapUberBoss_Divinity"));
            Assert.True(EndgameHubUnlockTask.IsTargetEndgameHubArea(string.Empty, "MapVoidReliquary"));
            Assert.False(EndgameHubUnlockTask.IsTargetEndgameHubArea("Rustbowl", "MapRustbowl"));

            // Pending hub quest matching: Origin Tower / Arbiter of Divinity -> TheOriginTower
            Assert.True(EndgameHubUnlockTask.TryMatchPendingHubQuest(
                "EndgameQuestOriginTower",
                "Travel to The Origin Tower and confront the Arbiter of Divinity",
                out var originHub));
            Assert.Equal(LokiPoe.InGameState.WorldUi.EndGameRightWaypointType.TheOriginTower, originHub);

            Assert.True(EndgameHubUnlockTask.TryMatchPendingHubQuest(
                "EndgameQuestInvestigateTower",
                "Reach The Origin Tower",
                out var towerHub));
            Assert.Equal(LokiPoe.InGameState.WorldUi.EndGameRightWaypointType.TheOriginTower, towerHub);

            // Precursor Tower quest text without Origin Tower must NOT falsely route to TheOriginTower
            Assert.False(EndgameHubUnlockTask.TryMatchPendingHubQuest(
                "EndgameQuestInvestigateTower",
                "Speak to Doryani about the Precursor Tower",
                out _));

            // Ritual must still map exclusively to CaerTarth (never Origin Tower)
            Assert.True(EndgameHubUnlockTask.TryMatchPendingHubQuest(
                "EndgameLeagueRitual",
                "Travel to Caer Tarth",
                out var ritualHub));
            Assert.Equal(LokiPoe.InGameState.WorldUi.EndGameRightWaypointType.CaerTarth, ritualHub);

            // Completed quests must not match
            Assert.False(EndgameHubUnlockTask.TryMatchPendingHubQuest(
                "EndgameQuestOriginTower",
                "Quest Complete",
                out _));
        }

        // =====================================================================
        // 3. WaystoneDangerThresholds.DefaultRules & WaystoneManager Parity
        // =====================================================================

        [Theory]
        [InlineData("Monsters Penetrate 15% Elemental Resistances", WaystoneDangerLevel.Dangerous, true)]
        [InlineData("Monsters Penetrate 10% Elemental Resistances", WaystoneDangerLevel.Dangerous, true)]
        [InlineData("Monsters Penetrate 6% Elemental Resistances", WaystoneDangerLevel.Warning, false)]
        [InlineData("Monsters Penetrate 3% Elemental Resistances", WaystoneDangerLevel.Safe, false)]
        [InlineData("Rare Monsters have Mana Siphon", WaystoneDangerLevel.Dangerous, true)]
        [InlineData("Rare Monsters have Mana Siphoning", WaystoneDangerLevel.Dangerous, true)]
        [InlineData("Players deal no Damage for 3 out of every 10 seconds", WaystoneDangerLevel.Dangerous, true)]
        [InlineData("Players are Marked for Death", WaystoneDangerLevel.Dangerous, true)]
        [InlineData("Monsters inflict Grasping Vines on Hit", WaystoneDangerLevel.Dangerous, true)]
        [InlineData("Monsters have 40% increased Maximum Life", WaystoneDangerLevel.Safe, false)]
        public void WaystoneDangerThresholds_And_WaystoneManager_StayInSyncForPoE2_1_0LethalMods(
            string modText,
            WaystoneDangerLevel expectedLevel,
            bool expectedLethal)
        {
            WaystoneManager.ClearRuntimeBlacklistedStats();
            try
            {
                WaystoneDangerLevel actualLevel = WaystoneDangerThresholds.EvaluateModText(modText);
                Assert.Equal(expectedLevel, actualLevel);

                bool actualTextLethal = WaystoneManager.IsLethalModifierText(modText);
                Assert.Equal(expectedLethal, actualTextLethal);

                bool actualSnapshotLethal = WaystoneManager.HasLethalModifierSnapshot(
                    isIdentified: true,
                    isCorrupted: false,
                    rarity: Rarity.Rare,
                    stats: null,
                    affixes: new[] { (modText, string.Empty) },
                    enableLethalGuard: true);
                Assert.Equal(expectedLethal, actualSnapshotLethal);
            }
            finally
            {
                WaystoneManager.ClearRuntimeBlacklistedStats();
            }
        }

        [Fact]
        public void WaystoneManager_StatAndAffixParity_HoldsForPoE2_1_0Stats()
        {
            WaystoneManager.ClearRuntimeBlacklistedStats();
            try
            {
                // Penetration < 10% is non-lethal; >= 10% is lethal
                Assert.False(WaystoneManager.HasLethalModifierSnapshot(
                    true, false, Rarity.Rare,
                    new Dictionary<StatTypeGGG, int> { [StatTypeGGG.MapMonstersPenetrateElementalResistancesPct] = 8 },
                    null));

                Assert.True(WaystoneManager.HasLethalModifierSnapshot(
                    true, false, Rarity.Rare,
                    new Dictionary<StatTypeGGG, int> { [StatTypeGGG.MapMonstersPenetrateElementalResistancesPct] = 10 },
                    null));

                // Mana Siphoning, Deal No Damage, Grasping Vines stats and PascalCase internal names match
                Assert.True(WaystoneManager.HasLethalModifierSnapshot(
                    true, false, Rarity.Rare,
                    new Dictionary<StatTypeGGG, int> { [StatTypeGGG.MapGroundManaSiphoning] = 1 },
                    null));
                Assert.True(WaystoneManager.HasLethalModifierSnapshot(
                    true, false, Rarity.Rare,
                    new Dictionary<StatTypeGGG, int> { [StatTypeGGG.MapDealNoDamageIfLessThanXPlayersNearby] = 1 },
                    null));
                Assert.True(WaystoneManager.HasLethalModifierSnapshot(
                    true, false, Rarity.Rare,
                    new Dictionary<StatTypeGGG, int> { [StatTypeGGG.MapMonsterAddXGraspingVinesOnHit] = 1 },
                    null));

                // PascalCase InternalName parity via DefaultRules
                foreach (string internalName in new[]
                {
                    "MapRareMonstersManaSiphoning",
                    "MapPlayerDealNoDamage",
                    "MapPlayerMarkedForDeath",
                    "MapMonstersGraspingVine"
                })
                {
                    Assert.Equal(WaystoneDangerLevel.Dangerous, WaystoneDangerThresholds.EvaluateModText(internalName));
                    Assert.True(WaystoneManager.IsLethalModifierText(internalName));
                }
            }
            finally
            {
                WaystoneManager.ClearRuntimeBlacklistedStats();
            }
        }

        [Fact]
        public void MapDeviceTask_IsNewPostTraversePortal_Enforces04615NewPortalOnlyContract()
        {
            var preExisting = new HashSet<int> { 101, 202 };
            Assert.False(MapDeviceTask.IsNewPostTraversePortal(0, preExisting));
            Assert.False(MapDeviceTask.IsNewPostTraversePortal(101, preExisting));
            Assert.False(MapDeviceTask.IsNewPostTraversePortal(202, preExisting));
            Assert.True(MapDeviceTask.IsNewPostTraversePortal(303, preExisting));
            Assert.True(MapDeviceTask.IsNewPostTraversePortal(101, null));

            string root = SuiteTestHelpers.ResolveRepoRoot();
            string src = File.ReadAllText(Path.Combine(root, "ForbiddenRitesSuite", "ForbiddenRitesBot", "MapDeviceTask.cs"));
            Assert.DoesNotContain("?? FindActiveUncompletedMapPortal(requiredMapName: mapDeviceTitle)", src);
            Assert.Contains("IsNewPostTraversePortal(spawnedPortal.Id, preTraversePortalIds)", src);
        }

        [Theory]
        [InlineData("metadata/terrain/maps/alpineridge/tiles/features/boss_room_01.tdt", true)]
        [InlineData("metadata/terrain/maps/backwash/tiles/backwashbosspool_01.tdt", true)]
        [InlineData("metadata/terrain/maps/bazaar/tiles/bazaar_boss_01.tdt", true)]
        [InlineData("metadata/terrain/maps/cenotes/tiles/cenotesarena01.tdt", true)]
        [InlineData("metadata/terrain/maps/precursortower/tiles/tower_boss_elevator_01.tdt", true)]
        [InlineData("metadata/terrain/maps/savanna/tiles/dune_platform_feature_01.tdt", true)]
        [InlineData("metadata/terrain/maps/marrow/tiles/ambush_centerholelarge_01.tdt", true)]
        [InlineData("metadata/terrain/maps/wetlands/tiles/wetlands_boss_01.tdt", true)]
        [InlineData("metadata/terrain/maps/precipice/tiles/twilightarena.tdt", true)]
        [InlineData("metadata/terrain/maps/seepage/tiles/seepagearenacenter.tdt", true)]
        [InlineData("metadata/terrain/maps/alpineridge/tiles/normal_corridor_01.tdt", false)]
        public void TryMatchEndgameMapTile_MatchesExpandedBossArenaSignatures(string tilePath, bool expectedMatch)
        {
            string actual = Poe2RadarLandmarkScanner.TryMatchEndgameMapTile(tilePath);
            if (expectedMatch)
                Assert.Equal("MapBossArena", actual);
            else
                Assert.Null(actual);
        }

        [Fact]
        public void LootAndInteract_RecordInteractSuccessAndCheckLoop_BlocksOnThirdAttempt()
        {
            const int testEntityId = 99887766;
            Assert.False(LootAndInteractTask.RecordInteractSuccessAndCheckLoop(0));
            Assert.False(LootAndInteractTask.RecordInteractSuccessAndCheckLoop(testEntityId));
            Assert.False(LootAndInteractTask.RecordInteractSuccessAndCheckLoop(testEntityId));
            Assert.True(LootAndInteractTask.RecordInteractSuccessAndCheckLoop(testEntityId));
        }
    }
}
