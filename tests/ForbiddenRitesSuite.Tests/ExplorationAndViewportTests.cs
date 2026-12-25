using System;
using System.Collections.Generic;
using System.IO;
using DreamPoeBot.Common;
using ForbiddenRitesBot;
using ForbiddenRitesSuite.Bot;
using Xunit;
using BotHumanizer = ForbiddenRitesBot.Humanizer;
using BotViewportNormalizer = ForbiddenRitesBot.ViewportClickNormalizer;
using MoverPlugin = ForbiddenRitesSuite.Mover.ForbiddenRitesMover;

namespace ForbiddenRitesSuite.Tests
{
    public class ExplorationAndViewportTests
    {
        [Theory]
        [InlineData(0, false)]
        [InlineData(1, false)]
        [InlineData(2, false)]
        [InlineData(3, true)]
        [InlineData(4, true)]
        [InlineData(5, true)]
        [InlineData(7, true)]
        [InlineData(10, true)]
        [InlineData(15, true)]
        public void Layer0ExplorationGrid_EnforcesNibbleWalkabilityThreshold_ZeroToFifteen(byte nibble, bool expectedWalkable)
        {
            // Test both even-X (low nibble) and odd-X (high nibble) packing in a 2x1 cell slice (bytesPerRow = 1).
            byte packedEven = (byte)(nibble & 0x0F);
            byte packedOdd = (byte)((nibble & 0x0F) << 4);

            var evenGrid = Layer0ExplorationGrid.FromRawLayer0(new[] { packedEven }, 1, 1, 1, tileGridCells: 2);
            var oddGrid = Layer0ExplorationGrid.FromRawLayer0(new[] { packedOdd }, 1, 1, 1, tileGridCells: 2);

            Assert.NotNull(evenGrid);
            Assert.NotNull(oddGrid);

            Assert.Equal(expectedWalkable, evenGrid.IsWalkable(0, 0));
            Assert.False(evenGrid.IsWalkable(1, 0));

            Assert.False(oddGrid.IsWalkable(0, 0));
            Assert.Equal(expectedWalkable, oddGrid.IsWalkable(1, 0));
        }

        [Fact]
        public void ZoneExplorer_TryPickPathableBfsCell_SkipsAndBlacklistsUnpathableCells()
        {
            // 1x80 walkable corridor so minDistanceFromStart=25 finds cell (25,0), (26,0), ...
            var grid = Layer0ExplorationGrid.FromWalkablePredicate(80, 1, (x, y) => true);
            Assert.NotNull(grid);

            var blacklist = new List<Vector2i>();
            var probed = new List<Vector2i>();

            // Cells with X < 55 fail ExilePather (e.g. pd >= 1e30 / PathExistsBetween == false); X >= 55 is pathable.
            bool found = ZoneExplorerTask.TryPickPathableBfsCell(
                grid,
                new Vector2i(0, 0),
                blacklist,
                cell => cell,
                walkable =>
                {
                    probed.Add(walkable);
                    return walkable.X >= 55;
                },
                out Vector2i chosen,
                minDistanceFromStart: 25,
                maxAttempts: 12,
                blockRadius: 24);

            Assert.True(found);
            Assert.True(chosen.X >= 55);
            Assert.NotEmpty(blacklist);
            Assert.Contains(new Vector2i(25, 0), blacklist);
            Assert.Contains(new Vector2i(25, 0), probed);

            // Second call with persistent blacklist skips previously failed cells immediately.
            probed.Clear();
            bool foundAgain = ZoneExplorerTask.TryPickPathableBfsCell(
                grid,
                new Vector2i(0, 0),
                blacklist,
                cell => cell,
                walkable =>
                {
                    probed.Add(walkable);
                    return walkable.X >= 55;
                },
                out Vector2i chosenAgain,
                minDistanceFromStart: 25,
                maxAttempts: 12,
                blockRadius: 24);

            Assert.True(foundAgain);
            Assert.Equal(chosen, chosenAgain);
            Assert.DoesNotContain(new Vector2i(25, 0), probed);

            // If all remaining cells fail ExilePather, returns false without infinite looping.
            bool exhausted = ZoneExplorerTask.TryPickPathableBfsCell(
                grid,
                new Vector2i(0, 0),
                blacklist,
                cell => cell,
                _ => false,
                out _,
                minDistanceFromStart: 25,
                maxAttempts: 4,
                blockRadius: 24);

            Assert.False(exhausted);
        }

        [Fact]
        public void ZoneExplorer_CheckpointNoWarpCooldown_HonorsHard10s_ShiftAndMoveBypasses_And25sExpiry()
        {
            ZoneExplorerTask.ClearCheckpointNoWarpCooldownsForTests();
            try
            {
                const uint areaHash = 0x6B451CADu;
                const uint otherHash = 0x99249F4u;
                var cpPos = new Vector2i(1404, 1241);
                var playerAtCp = new Vector2i(1391, 1239);
                var westTarget = new Vector2i(976, 1100);
                var shiftedTarget = new Vector2i(2000, 2000);
                var movedPlayer = new Vector2i(1150, 1239);

                ZoneExplorerTask.RecordCheckpointNoWarpCooldown(areaHash, 55, cpPos, westTarget, playerAtCp, nowMsOverride: 2000L);

                // < 10s hard suppression regardless of shift/move
                Assert.True(ZoneExplorerTask.ShouldSuppressCheckpointReopen(areaHash, 55, cpPos, westTarget, playerAtCp, nowMsOverride: 2460L));
                Assert.True(ZoneExplorerTask.ShouldSuppressCheckpointReopen(areaHash, 55, cpPos, shiftedTarget, movedPlayer, nowMsOverride: 10000L));

                // 10s..25s suppresses same target+pos, but allows when target shifts >= 240f or player moves >= 180f
                Assert.True(ZoneExplorerTask.ShouldSuppressCheckpointReopen(areaHash, 55, cpPos, westTarget, playerAtCp, nowMsOverride: 14000L));
                Assert.False(ZoneExplorerTask.ShouldSuppressCheckpointReopen(areaHash, 55, cpPos, shiftedTarget, playerAtCp, nowMsOverride: 14000L));
                Assert.False(ZoneExplorerTask.ShouldSuppressCheckpointReopen(areaHash, 55, cpPos, westTarget, movedPlayer, nowMsOverride: 14000L));

                // Cross-area isolation
                Assert.False(ZoneExplorerTask.ShouldSuppressCheckpointReopen(otherHash, 55, cpPos, westTarget, playerAtCp, nowMsOverride: 3000L));

                // Re-recording for shiftedTarget replaces prior record and enforces fresh 10s suppression
                ZoneExplorerTask.RecordCheckpointNoWarpCooldown(areaHash, 0, new Vector2i(1430, 1241), shiftedTarget, playerAtCp, nowMsOverride: 14000L);
                Assert.True(ZoneExplorerTask.ShouldSuppressCheckpointReopen(areaHash, 55, cpPos, shiftedTarget, playerAtCp, nowMsOverride: 14460L));

                // 25s expiry (14000 + 25000 = 39000 -> expired at 40000 even for identical target & player pos)
                Assert.False(ZoneExplorerTask.ShouldSuppressCheckpointReopen(areaHash, 55, cpPos, shiftedTarget, playerAtCp, nowMsOverride: 40000L));
            }
            finally
            {
                ZoneExplorerTask.ClearCheckpointNoWarpCooldownsForTests();
            }
        }

        [Fact]
        public void Mover_DestinationStallTracker_PerturbsAtTwoStalls_BlacklistsAtThree_AndExpires()
        {
            MoverPlugin.ClearDestinationStallsForTests();
            try
            {
                const uint areaHash = 0xBD78010Au;
                const uint otherArea = 0x11223344u;
                var myPos = new Vector2i(266, 782);
                var stuckDest = new Vector2i(614, 650);
                var clusteredDest = new Vector2i(625, 658); // within 35f cluster
                var unrelatedDest = new Vector2i(900, 900);

                // Stall 1: neither perturbed nor blacklisted
                int c1 = MoverPlugin.RecordDestinationStall(areaHash, myPos, stuckDest, nowMsOverride: 1000L);
                Assert.Equal(1, c1);
                Assert.False(MoverPlugin.IsDestinationStallBlacklisted(areaHash, stuckDest, nowMsOverride: 1500L));
                Assert.False(MoverPlugin.TryComputePerturbedDestination(myPos, stuckDest, c1, _ => true, out _));

                // Stall 2: triggers lateral perturbation, not yet blacklisted
                int c2 = MoverPlugin.RecordDestinationStall(areaHash, new Vector2i(268, 777), clusteredDest, nowMsOverride: 3000L);
                Assert.Equal(2, c2);
                Assert.False(MoverPlugin.IsDestinationStallBlacklisted(areaHash, stuckDest, nowMsOverride: 3500L));
                Assert.True(MoverPlugin.TryComputePerturbedDestination(myPos, stuckDest, c2, _ => true, out Vector2i perturbed));
                Assert.NotEqual(Vector2i.Zero, perturbed);
                Assert.NotEqual(stuckDest, perturbed);

                // Stall 3: blacklists destination cluster, isolates other destinations & areas
                int c3 = MoverPlugin.RecordDestinationStall(areaHash, new Vector2i(266, 779), stuckDest, nowMsOverride: 6000L);
                Assert.Equal(3, c3);
                Assert.True(MoverPlugin.IsDestinationStallBlacklisted(areaHash, stuckDest, nowMsOverride: 7000L));
                Assert.True(MoverPlugin.IsDestinationStallBlacklisted(areaHash, clusteredDest, nowMsOverride: 7000L));
                Assert.False(MoverPlugin.IsDestinationStallBlacklisted(areaHash, unrelatedDest, nowMsOverride: 7000L));
                Assert.False(MoverPlugin.IsDestinationStallBlacklisted(otherArea, stuckDest, nowMsOverride: 7000L));

                // Expires after 25s window
                Assert.False(MoverPlugin.IsDestinationStallBlacklisted(areaHash, stuckDest, nowMsOverride: 31000L));

                // Cross-task feedback payload parsing
                Assert.True(ZoneExplorerTask.TryParseGlobalOrDestinationStallPayload(
                    $"{areaHash}|266,779|614,650|3",
                    areaHash,
                    out Vector2i parsedPos,
                    out Vector2i parsedDest,
                    out int parsedCount));
                Assert.Equal(new Vector2i(266, 779), parsedPos);
                Assert.Equal(new Vector2i(614, 650), parsedDest);
                Assert.Equal(3, parsedCount);
                Assert.False(ZoneExplorerTask.TryParseGlobalOrDestinationStallPayload(
                    $"{areaHash}|266,779|614,650|3",
                    otherArea,
                    out _,
                    out _,
                    out _));
            }
            finally
            {
                MoverPlugin.ClearDestinationStallsForTests();
            }
        }

        [Fact]
        public void ViewportClickNormalizer_NormalizesWorldToScreen_AndAlignsClientOriginWithoutDoubleTranslation()
        {
            // 16:9 and 4:3 passthrough
            Assert.Equal((300, 540), BotViewportNormalizer.NormalizeWorldToScreenCoordinate(300, 540, 1920, 1080, coordinateIsViewportRelative: false));
            Assert.Equal((300, 540), BotViewportNormalizer.NormalizeWorldToScreenCoordinate(300, 540, 1920, 1080, coordinateIsViewportRelative: true));
            Assert.Equal((200, 600), BotViewportNormalizer.NormalizeWorldToScreenCoordinate(200, 600, 1600, 1200, coordinateIsViewportRelative: true));

            // 21:9 ultrawide (3440x1440 -> centered 2560x1440 viewport [440..2999])
            Assert.Equal((440, 720), BotViewportNormalizer.NormalizeWorldToScreenCoordinate(150, 720, 3440, 1440, coordinateIsViewportRelative: false));
            Assert.Equal((2999, 1439), BotViewportNormalizer.NormalizeWorldToScreenCoordinate(3400, 1500, 3440, 1440, coordinateIsViewportRelative: false));
            Assert.Equal((1720, 720), BotViewportNormalizer.NormalizeWorldToScreenCoordinate(1280, 720, 3440, 1440, coordinateIsViewportRelative: true));

            // 32:9 super-ultrawide (5120x1440 -> centered 2560x1440 viewport [1280..3839])
            Assert.Equal((1280, 500), BotViewportNormalizer.NormalizeWorldToScreenCoordinate(500, 500, 5120, 1440, coordinateIsViewportRelative: false));
            Assert.Equal((2560, 500), BotViewportNormalizer.NormalizeWorldToScreenCoordinate(1280, 500, 5120, 1440, coordinateIsViewportRelative: true));

            // HumanClickLmbAsync origin alignment:
            // Windowed client at (originX=120, originY=60), size 3440x1440:
            // - Left-docked 2D UI panel click at (200, 400) (X < 440 letterbox margin) MUST be preserved (not shifted to 440)
            // - Screen cursor (1000, 500) converts to client-relative start (880, 440)
            var leftDocked2dUi = BotHumanizer.NormalizeClientClickWithCursorOrigin(
                targetClientX: 200,
                targetClientY: 400,
                cursorScreenX: 1000,
                cursorScreenY: 500,
                clientOriginScreenX: 120,
                clientOriginScreenY: 60,
                clientWidth: 3440,
                clientHeight: 1440);
            Assert.Equal((200, 400), leftDocked2dUi.TargetClient);
            Assert.Equal((880, 440), leftDocked2dUi.StartClient);

            // Out-of-window client coordinates clamp strictly to full window bounds [0..3439] x [0..1439]
            var clampedToWindow = BotHumanizer.NormalizeClientClickWithCursorOrigin(
                targetClientX: -50,
                targetClientY: 1600,
                cursorScreenX: 120 + 500,
                cursorScreenY: 60 + 500,
                clientOriginScreenX: 120,
                clientOriginScreenY: 60,
                clientWidth: 3440,
                clientHeight: 1440);
            Assert.Equal((0, 1439), clampedToWindow.TargetClient);
            Assert.Equal((500, 500), clampedToWindow.StartClient);

            // 2D Element.CenterClickLocation() already in full window coordinates (1720, 800) on 3440x1440 is preserved (no double-translation)
            var preserved2dUi = BotHumanizer.NormalizeClientClickWithCursorOrigin(
                targetClientX: 1720,
                targetClientY: 800,
                cursorScreenX: 120 + 500,
                cursorScreenY: 60 + 500,
                clientOriginScreenX: 120,
                clientOriginScreenY: 60,
                clientWidth: 3440,
                clientHeight: 1440);
            Assert.Equal((1720, 800), preserved2dUi.TargetClient);
            Assert.Equal((500, 500), preserved2dUi.StartClient);
        }

        [Fact]
        public void ZoneExplorer_PartitionAndRestoreSubzoneBreadcrumbs_RoundTripsMainAndSubroom()
        {
            // Main map points: X < 2000; Subroom points: X >= 2000
            Func<Vector2i, Vector2i, bool> sameSubzone = (a, b) => (a.X >= 2000) == (b.X >= 2000);

            var main1 = new Vector2i(1400, 1000);
            var main2 = new Vector2i(1600, 1200);
            var sub1 = new Vector2i(2100, 2600);
            var sub2 = new Vector2i(2150, 2650);

            var active = new List<Vector2i> { main1, main2 };
            var archived = new List<Vector2i>();

            // Jump from main map into Stairs subroom -> main breadcrumbs archived, active empty
            var (archIn, restIn) = ZoneExplorerTask.PartitionAndRestoreSubzoneBreadcrumbs(
                active, archived, new Vector2i(2139, 2706), sameSubzone);
            Assert.Equal(2, archIn);
            Assert.Equal(0, restIn);
            Assert.Empty(active);
            Assert.Contains(main1, archived);
            Assert.Contains(main2, archived);

            // Explore subroom
            active.Add(sub1);
            active.Add(sub2);

            // Return from subroom back to main map -> subroom archived, main breadcrumbs restored
            var (archOut, restOut) = ZoneExplorerTask.PartitionAndRestoreSubzoneBreadcrumbs(
                active, archived, new Vector2i(1500, 1100), sameSubzone);
            Assert.Equal(2, archOut);
            Assert.Equal(2, restOut);
            Assert.Contains(main1, active);
            Assert.Contains(main2, active);
            Assert.DoesNotContain(sub1, active);
            Assert.Contains(sub1, archived);
            Assert.Contains(sub2, archived);
        }

        [Fact]
        public void ForbiddenRitesMover_HotPathResetSkipsResetKeysState_ShutdownCallsReleaseAllKeysOnShutdown()
        {
            string root = SuiteTestHelpers.ResolveRepoRoot();
            string moverSrc = File.ReadAllText(Path.Combine(root, "ForbiddenRitesSuite", "ForbiddenRitesMover", "ForbiddenRitesMover.cs"));

            int hotIdx = moverSrc.IndexOf("private static void ResetMoveAndSprintState()", StringComparison.Ordinal);
            int shutIdx = moverSrc.IndexOf("private static void ReleaseAllKeysOnShutdown()", StringComparison.Ordinal);
            Assert.True(hotIdx >= 0 && shutIdx > hotIdx);

            string hotBody = moverSrc.Substring(hotIdx, shutIdx - hotIdx);
            Assert.DoesNotContain("ResetKeysState", hotBody);
            Assert.DoesNotContain("ReleaseAllKeys", hotBody);

            string shutBody = moverSrc.Substring(shutIdx, Math.Min(450, moverSrc.Length - shutIdx));
            Assert.Contains("LokiPoe.Input.ResetKeysState()", shutBody);
            Assert.Contains("ReleaseAllKeys", shutBody);
            Assert.Contains("ReleaseAllKeysOnShutdown();", moverSrc);
        }

        [Fact]
        public void AutoIdentifyAndEquip_FlaskEquipKey_AndRefreshesManaCtrlAfterOpen()
        {
            string k1 = AutoIdentifyAndEquipTask.BuildFlaskEquipKey("Aged Transcendent Mana Flask of the Apprentice", 50, DreamPoeBot.Loki.Game.GameData.Rarity.Magic);
            string k2 = AutoIdentifyAndEquipTask.BuildFlaskEquipKey("Aged Transcendent Mana Flask of the Apprentice", 50, DreamPoeBot.Loki.Game.GameData.Rarity.Magic);
            string k3 = AutoIdentifyAndEquipTask.BuildFlaskEquipKey("Transcendent Mana Flask", 50, DreamPoeBot.Loki.Game.GameData.Rarity.Normal);
            Assert.Equal(k1, k2);
            Assert.NotEqual(k1, k3);

            string root = SuiteTestHelpers.ResolveRepoRoot();
            string src = File.ReadAllText(Path.Combine(root, "ForbiddenRitesSuite", "ForbiddenRitesBot", "Task.AutoIdentifyAndEquip.cs"));

            // Ensure _failedFlaskEquipKeys is only cleared in Start(), not on AreaHash change
            int areaIdx = src.IndexOf("if (currentHash != _lastAreaHash)", StringComparison.Ordinal);
            Assert.True(areaIdx >= 0);
            string areaBlock = src.Substring(areaIdx, 800);
            Assert.DoesNotContain("_failedFlaskEquipKeys.Clear()", areaBlock);
            Assert.Contains("GetPlayerInventoryBySlot(InventorySlot.Main)", areaBlock);

            // Ensure InventoryControl_FlasksMana is refreshed inside the !InventoryUi.IsOpened block
            int openIdx = src.IndexOf("if (!LokiPoe.InGameState.InventoryUi.IsOpened)", src.IndexOf("// 1b. Flask & Charm step", StringComparison.Ordinal), StringComparison.Ordinal);
            Assert.True(openIdx >= 0);
            int openEnd = src.IndexOf("Equipping upgrade", openIdx, StringComparison.Ordinal);
            Assert.True(openEnd > openIdx);
            string openBlock = src.Substring(openIdx, openEnd - openIdx);
            Assert.Contains("InventoryControl_FlasksMana", openBlock);
            Assert.Contains("InventoryControl_FlasksLife", openBlock);
        }

        [Fact]
        public void LootAndInteract_RecognizesAct5UndercroftAndCradleQuestEntities()
        {
            Assert.True(LootAndInteractTask.IsAct5QuestApproachMarker(
                "Metadata/Terrain/Gallows/Act5/5_12/Objects/PrisonMinimapIcon",
                "Metadata/Terrain/Gallows/Act5/5_12/Objects/PrisonMinimapIcon"));
            Assert.False(LootAndInteractTask.IsAct5QuestApproachMarker("Checkpoint", "Metadata/MiscellaneousObjects/Checkpoint"));

            Assert.True(LootAndInteractTask.IsAct5InZoneQuestNpcNameOrMeta("Deranged Man", "Metadata/NPC/Four_Act5/PrisonerUndergroundPassage"));
            Assert.True(LootAndInteractTask.IsAct5InZoneQuestNpcNameOrMeta("Rafe, the Pleasant", ""));
            Assert.True(LootAndInteractTask.IsAct5InZoneQuestNpcNameOrMeta("Cedrus", "Metadata/NPC/Four_Act5/CedrusCradleOfTheNine"));
            Assert.False(LootAndInteractTask.IsAct5InZoneQuestNpcNameOrMeta("Origin of Twilight", "Metadata/NPC/Four_Act5/CradleChurchPlaque"));

            string root = SuiteTestHelpers.ResolveRepoRoot();
            string src = File.ReadAllText(Path.Combine(root, "ForbiddenRitesSuite", "ForbiddenRitesBot", "Task.LootAndInteract.cs"));
            Assert.Contains("Summon Cedrus", src);
        }

        [Fact]
        public void ZoneExplorer_ComputeGlobalWatchdogLandmarkCooldownMs_PreventsQuestBossDeadlock()
        {
            Assert.Equal(60_000L, ZoneExplorerTask.ComputeGlobalWatchdogLandmarkCooldownMs(isQuestBonus: true, isForwardExit: false));
            Assert.Equal(20_000L, ZoneExplorerTask.ComputeGlobalWatchdogLandmarkCooldownMs(isQuestBonus: false, isForwardExit: true));
            Assert.Equal(120_000L, ZoneExplorerTask.ComputeGlobalWatchdogLandmarkCooldownMs(isQuestBonus: false, isForwardExit: false));
        }

        [Fact]
        public void AutoIdentifyAndEquip_ResolveFlaskPlaceCoordinates_UsesCol0ForLifeAndMana()
        {
            // Life & Mana flasks use separate 1-column InventorySlotUiElement instances -> always (0, 0, true)
            Assert.Equal((0, 0, true), AutoIdentifyAndEquipTask.ResolveFlaskPlaceCoordinates(
                isCharm: false, isLife: true, charmTargetSlotIndex: -1, hasDedicatedCharmControl: false, charmBeltColumnX: 0));
            Assert.Equal((0, 0, true), AutoIdentifyAndEquipTask.ResolveFlaskPlaceCoordinates(
                isCharm: false, isLife: false, charmTargetSlotIndex: -1, hasDedicatedCharmControl: false, charmBeltColumnX: 0));

            // Charms 1-3 (or dedicated charm controls) use parameterless PlaceCursorInto(true, true)
            Assert.Equal((0, 0, false), AutoIdentifyAndEquipTask.ResolveFlaskPlaceCoordinates(
                isCharm: true, isLife: false, charmTargetSlotIndex: 0, hasDedicatedCharmControl: true, charmBeltColumnX: 2));
            Assert.Equal((0, 0, false), AutoIdentifyAndEquipTask.ResolveFlaskPlaceCoordinates(
                isCharm: true, isLife: false, charmTargetSlotIndex: 3, hasDedicatedCharmControl: true, charmBeltColumnX: 5));

            // Overflow charm >= 3 without dedicated control uses belt column coordinates
            Assert.Equal((5, 0, true), AutoIdentifyAndEquipTask.ResolveFlaskPlaceCoordinates(
                isCharm: true, isLife: false, charmTargetSlotIndex: 3, hasDedicatedCharmControl: false, charmBeltColumnX: 5));
        }

        [Fact]
        public void ZoneExplorer_IsExplorableClosedDoor_FiltersLockedAndBossBlockages()
        {
            Assert.True(ZoneExplorerTask.IsExplorableClosedDoor(
                name: "Door", metadata: "Metadata/Terrain/Gallows/Act5/Objects/Door", isDoor: true, isOpened: false, isTargetable: true));
            Assert.True(ZoneExplorerTask.IsExplorableClosedDoor(
                name: "Iron Gate", metadata: "Metadata/Terrain/Crypt/Gate", isDoor: false, isOpened: false, isTargetable: true));
            Assert.False(ZoneExplorerTask.IsExplorableClosedDoor(
                name: "Door", metadata: "Metadata/Terrain/Crypt/Door", isDoor: true, isOpened: true, isTargetable: true));
            Assert.False(ZoneExplorerTask.IsExplorableClosedDoor(
                name: "Door", metadata: "Metadata/Terrain/Crypt/Door", isDoor: true, isOpened: false, isTargetable: false));
            Assert.False(ZoneExplorerTask.IsExplorableClosedDoor(
                name: "Boss Gate", metadata: "Metadata/Terrain/Arena/BossArenaDoor", isDoor: true, isOpened: false, isTargetable: true));
            Assert.False(ZoneExplorerTask.IsExplorableClosedDoor(
                name: "Forcewall", metadata: "Metadata/MiscellaneousObjects/ForceField", isDoor: true, isOpened: false, isTargetable: true));
            Assert.False(ZoneExplorerTask.IsExplorableClosedDoor(
                name: "Locked Door", metadata: "Metadata/Terrain/Crypt/VaultDoor", isDoor: true, isOpened: false, isTargetable: true));
        }

        [Fact]
        public void SpeedrunRouter_IsAct5Or6AreaId_UsesShortWaypointCooldown()
        {
            Assert.True(Poe2CampaignSpeedrunRouter.IsAct5Or6AreaId("G5_12"));
            Assert.True(Poe2CampaignSpeedrunRouter.IsAct5Or6AreaId("G6_1"));
            Assert.False(Poe2CampaignSpeedrunRouter.IsAct5Or6AreaId("G4_town"));
            Assert.Equal(60, Poe2CampaignSpeedrunRouter.ComputeWaypointAreaNotFoundCooldownSeconds("G5_12"));
            Assert.Equal(60, Poe2CampaignSpeedrunRouter.ComputeWaypointAreaNotFoundCooldownSeconds("G6_town"));
            Assert.Equal(1800, Poe2CampaignSpeedrunRouter.ComputeWaypointAreaNotFoundCooldownSeconds("G3_7"));
        }

        [Fact]
        public void RadarAndLoot_ExcludeTwilightOrderPatrolAbyssNodes()
        {
            Assert.True(Poe2RadarLandmarkScanner.IsExcludedSleepingPoiMetadata("Metadata/Terrain/Gallows/Act5/5_15/Objects/TwilightOrderPatrolAbyssNode"));
            Assert.True(Poe2RadarLandmarkScanner.IsExcludedSleepingPoiMetadata("Metadata/Terrain/Gallows/Act5/5_15/Objects/TwilightOrderPatrolAbyssNodeEdge"));
            Assert.True(Poe2RadarLandmarkScanner.IsExcludedSleepingPoiMetadata("Metadata/Terrain/Gallows/Act5/5_16/Objects/LumeriusBossWallRuneLoc"));
            Assert.False(Poe2RadarLandmarkScanner.IsExcludedSleepingPoiMetadata("Metadata/MiscellaneousObjects/Abyss/AbyssNodeLarge"));

            Assert.False(LootAndInteractTask.IsRealAbyssNodeMetadata("Metadata/Terrain/Gallows/Act5/5_15/Objects/TwilightOrderPatrolAbyssNode"));
            Assert.False(LootAndInteractTask.IsRealAbyssNodeMetadata("Metadata/Terrain/Gallows/Act5/5_15/Objects/TwilightOrderPatrolAbyssNodeEdge"));
            Assert.True(LootAndInteractTask.IsRealAbyssNodeMetadata("Metadata/MiscellaneousObjects/Abyss/AbyssNodeLarge"));
        }

        [Fact]
        public void ZoneExplorer_DestinationCheckpointWarpCooldown_PreventsPingPong()
        {
            ZoneExplorerTask.ClearCheckpointDestWarpCooldownsForTests();
            uint hash = 532842897u;
            var cp5 = new Vector2i(1529, 1023);
            var cpOther = new Vector2i(2100, 1800);
            var targetA = new Vector2i(1553, 1054);
            var targetShifted = new Vector2i(1553, 1450);

            ZoneExplorerTask.RecordCheckpointDestWarpCooldown(hash, cp5, targetA, nowMsOverride: 1000);

            // Same checkpoint (<= 45f) and same target within 60s -> suppressed
            Assert.True(ZoneExplorerTask.ShouldSuppressDestinationCheckpointWarp(hash, new Vector2i(1535, 1030), targetA, nowMsOverride: 30_000));
            // Different checkpoint (> 45f) -> allowed
            Assert.False(ZoneExplorerTask.ShouldSuppressDestinationCheckpointWarp(hash, cpOther, targetA, nowMsOverride: 30_000));
            // Target shifted >= 240f -> allowed
            Assert.False(ZoneExplorerTask.ShouldSuppressDestinationCheckpointWarp(hash, cp5, targetShifted, nowMsOverride: 30_000));
            // After 60s -> allowed
            Assert.False(ZoneExplorerTask.ShouldSuppressDestinationCheckpointWarp(hash, cp5, targetA, nowMsOverride: 62_000));
        }

        [Fact]
        public void TownVendorAndStash_GemTabCooldownHighlightGuard_AndJewellerFastMove()
        {
            TownVendorAndStashTask.ClearFailedGemTabWithdrawCooldownsForTests();
            Assert.False(TownVendorAndStashTask.IsGemTabWithdrawOnCooldown("Ravenous Swarm", nowMsOverride: 1000));
            TownVendorAndStashTask.RecordFailedGemTabWithdraw("Ravenous Swarm", nowMsOverride: 1000, cooldownMs: 300_000L);
            Assert.True(TownVendorAndStashTask.IsGemTabWithdrawOnCooldown("Ravenous Swarm", nowMsOverride: 150_000));
            Assert.False(TownVendorAndStashTask.IsGemTabWithdrawOnCooldown("Ravenous Swarm", nowMsOverride: 302_000));

            // Highlight filter guard: >= 4 visible slots with 0 dimmed and targetUncutLevel == 0 -> ineffective
            Assert.False(TownVendorAndStashTask.IsGemHighlightFilterEffective(totalVisibleSlots: 10, unDimmedSlots: 10, targetUncutLevel: 0));
            Assert.False(TownVendorAndStashTask.IsGemHighlightFilterEffective(totalVisibleSlots: 10, unDimmedSlots: 0, targetUncutLevel: 0));
            Assert.True(TownVendorAndStashTask.IsGemHighlightFilterEffective(totalVisibleSlots: 10, unDimmedSlots: 1, targetUncutLevel: 0));
            Assert.True(TownVendorAndStashTask.IsGemHighlightFilterEffective(totalVisibleSlots: 4, unDimmedSlots: 4, targetUncutLevel: 13));

            string root = SuiteTestHelpers.ResolveRepoRoot();
            string src = SuiteTestHelpers.ReadPartialSources(Path.Combine(root, "ForbiddenRitesSuite", "ForbiddenRitesBot"), "Task.TownVendorAndStash");
            Assert.Contains("oc.Ctrl.HasCustomTabOverride ? oc.Ctrl.FastMove() : oc.Ctrl.FastMove(orbItem.LocalId)", src);
        }

        [Fact]
        public void SpeedrunRouter_Act5FinaleQuestKeywords_PrioritizeSeaGateAndSquareOfTheSaviour()
        {
            var wps = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "G5_town", "G5_12", "G5_15", "G5_16" };

            var beastQuests = new[] { "The Siege of Oriath Reach the Beast.", "The Rat Eater Travel to The Undercroft." };
            var beastTarget = Poe2CampaignSpeedrunRouter.TryResolveAct5Or6HookTarget(
                beastQuests, beastQuests, wps, "G5_town", 5, isHideout: false);
            Assert.NotNull(beastTarget);
            Assert.Equal("G5_16", beastTarget.AreaId);
            Assert.Equal("Square of the Saviour", beastTarget.AreaName);

            var gateQuests = new[] { "The Siege of Oriath Find the Sea Gate", "Travel to The Undercroft" };
            var gateTarget = Poe2CampaignSpeedrunRouter.TryResolveAct5Or6HookTarget(
                gateQuests, gateQuests, wps, "G5_town", 5, isHideout: false);
            Assert.NotNull(gateTarget);
            Assert.Equal("G5_15", gateTarget.AreaId);
            Assert.Equal("Noble Terraces", gateTarget.AreaName);
        }

        [Fact]
        public void ZoneExplorer_IsEligibleLocalSubIslandReturn_AllowsLocalDoorAcrossAllZones()
        {
            // Square of the Saviour (G5_16) side-room Door: Local, dest=NULL, even when not visited and not G3_14
            Assert.True(ZoneExplorerTask.IsEligibleLocalSubIslandReturn(
                isTargetable: true,
                transitionName: "Door",
                isLocalTransitionType: true,
                destinationId: "NULL",
                currentAreaId: "G5_16",
                currentAreaName: "Square of the Saviour",
                isVisitedTransition: false,
                nearSecretRoomIcon: false));

            // Non-local AreaTransition to another zone must NOT be chosen as sub-island return
            Assert.False(ZoneExplorerTask.IsEligibleLocalSubIslandReturn(
                isTargetable: true,
                transitionName: "Door",
                isLocalTransitionType: true,
                destinationId: "G5_17",
                currentAreaId: "G5_16",
                currentAreaName: "Square of the Saviour",
                isVisitedTransition: true,
                nearSecretRoomIcon: false));

            // Untargetable door must be excluded
            Assert.False(ZoneExplorerTask.IsEligibleLocalSubIslandReturn(
                isTargetable: false,
                transitionName: "Door",
                isLocalTransitionType: true,
                destinationId: "NULL",
                currentAreaId: "G5_16",
                currentAreaName: "Square of the Saviour",
                isVisitedTransition: true,
                nearSecretRoomIcon: false));

            // G1_11 (Hunting Grounds) The Crowbell walk-through 'Arena' return transition reports IsTargetable=false
            Assert.True(ZoneExplorerTask.IsEligibleLocalSubIslandReturn(
                isTargetable: false,
                transitionName: "Arena",
                isLocalTransitionType: true,
                destinationId: "NULL",
                currentAreaId: "G1_11",
                currentAreaName: "Hunting Grounds",
                isVisitedTransition: false,
                nearSecretRoomIcon: false));

            // Untargetable 'Arena' outside G1_11 remains excluded
            Assert.False(ZoneExplorerTask.IsEligibleLocalSubIslandReturn(
                isTargetable: false,
                transitionName: "Arena",
                isLocalTransitionType: true,
                destinationId: "NULL",
                currentAreaId: "G5_16",
                currentAreaName: "Square of the Saviour",
                isVisitedTransition: false,
                nearSecretRoomIcon: false));

            // Same-zone stairs remain eligible even without visited flag
            Assert.True(ZoneExplorerTask.IsEligibleLocalSubIslandReturn(
                isTargetable: true,
                transitionName: "Stairs",
                isLocalTransitionType: false,
                destinationId: "",
                currentAreaId: "G5_16",
                currentAreaName: "Square of the Saviour",
                isVisitedTransition: false,
                nearSecretRoomIcon: false));
        }

        [Fact]
        public void LootAndInteract_ShouldSkipScrollOfWisdomLoot_CapsAllActs()
        {
            Assert.False(LootAndInteractTask.ShouldSkipScrollOfWisdomLoot(heldWisdomCount: 19, isEndgameRich: false));
            Assert.True(LootAndInteractTask.ShouldSkipScrollOfWisdomLoot(heldWisdomCount: 20, isEndgameRich: false));
            Assert.False(LootAndInteractTask.ShouldSkipScrollOfWisdomLoot(heldWisdomCount: 14, isEndgameRich: true));
            Assert.True(LootAndInteractTask.ShouldSkipScrollOfWisdomLoot(heldWisdomCount: 15, isEndgameRich: true));
        }

        [Fact]
        public void RadarAndZoneExplorer_G5_16_ExcludesOptionalChestsAndPrioritizesBossArena()
        {
            Assert.True(Poe2RadarLandmarkScanner.IsExcludedSleepingPoiMetadata(
                "Metadata/Terrain/Gallows/Act5/5_16/Objects/ChestMinimapIcon_01"));
            Assert.True(ZoneExplorerTask.IsRequiredQuestOrPermanentBonusLandmark("ArenaMiddle"));
            Assert.True(ZoneExplorerTask.IsRequiredQuestOrPermanentBonusLandmark("Lumerius, the Saviour"));
            Assert.True(ZoneExplorerTask.IsRequiredQuestOrPermanentBonusLandmark("DoryaniBeachhead"));
            Assert.True(ZoneExplorerTask.IsRequiredQuestOrPermanentBonusLandmark("CedrusSquare"));
        }

        [Fact]
        public void TownQuest_GetTownExitWalkHint_ReturnsCorruptedExpanseAnchorForG6Town()
        {
            Assert.Equal(new Vector2i(334, 859), TownQuestTask.GetTownExitWalkHint("G6_town", "G6_1"));
            Assert.Equal(new Vector2i(334, 859), TownQuestTask.GetTownExitWalkHint("G6_town", null));
            Assert.Null(TownQuestTask.GetTownExitWalkHint("G6_town", "G5_16"));
            Assert.Null(TownQuestTask.GetTownExitWalkHint("G4_town", "G4_1"));
        }

        [Fact]
        public void TownQuest_IsOptionalConquerorsTownNpc_MatchesVarricAndVarekRegardlessOfQuestText()
        {
            Assert.True(TownQuestTask.IsOptionalConquerorsTownNpc("Varric", "Metadata/NPC/League/Conquerors/VarekTown"));
            Assert.True(TownQuestTask.IsOptionalConquerorsTownNpc("Varek", null));
            Assert.True(TownQuestTask.IsOptionalConquerorsTownNpc("", "Metadata/NPC/League/Conquerors/VarekTown"));
            Assert.True(TownQuestTask.IsOptionalConquerorsTownNpc("varric, the vanguard", string.Empty));
            Assert.False(TownQuestTask.IsOptionalConquerorsTownNpc("Renly", "Metadata/NPC/Act1/Renly"));
            Assert.False(TownQuestTask.IsOptionalConquerorsTownNpc("Una", "Metadata/NPC/Act1/Una"));
            Assert.False(TownQuestTask.IsOptionalConquerorsTownNpc("The Hooded One", null));
            Assert.False(TownQuestTask.IsOptionalConquerorsTownNpc(null, null));

            string root = SuiteTestHelpers.ResolveRepoRoot();
            string townQuestSrc = File.ReadAllText(Path.Combine(root, "ForbiddenRitesSuite", "ForbiddenRitesBot", "Task.TownQuest.cs"));
            Assert.Contains("if (!area.IsHideoutArea && IsOptionalConquerorsTownNpc(nName, npc.Metadata))", townQuestSrc);
            Assert.Contains("!IsOptionalConquerorsTownNpc(n.Name, n.Metadata)", townQuestSrc);
            Assert.Contains("!_interactedFloatingNpcIdsThisVisit.Contains(n.Id)", townQuestSrc);
        }

        [Fact]
        public void ZoneExplorer_ShouldHonorPendingFastExitWorldUi_PreventsRedValeEscapeLoop()
        {
            const uint redValeHash = 0x18ED5DEE;

            Assert.True(ZoneExplorerTask.ShouldHonorPendingFastExitWorldUi(
                "G1_4", redValeHash, 350, redValeHash, "G1_5", inEndgameMapZone: false, isFarmModeActive: false));
            Assert.False(ZoneExplorerTask.ShouldHonorPendingFastExitWorldUi(
                null, redValeHash, 350, redValeHash, "G1_5", inEndgameMapZone: false, isFarmModeActive: false));
            Assert.False(ZoneExplorerTask.ShouldHonorPendingFastExitWorldUi(
                "G1_4", redValeHash, 350, redValeHash + 1, "G1_5", inEndgameMapZone: false, isFarmModeActive: false));
            Assert.False(ZoneExplorerTask.ShouldHonorPendingFastExitWorldUi(
                "G1_4", redValeHash, 15001, redValeHash, "G1_5", inEndgameMapZone: false, isFarmModeActive: false));
            Assert.False(ZoneExplorerTask.ShouldHonorPendingFastExitWorldUi(
                "G1_4", redValeHash, -1, redValeHash, "G1_5", inEndgameMapZone: false, isFarmModeActive: false));
            Assert.False(ZoneExplorerTask.ShouldHonorPendingFastExitWorldUi(
                "G1_5", redValeHash, 350, redValeHash, "G1_5", inEndgameMapZone: false, isFarmModeActive: false));
            Assert.False(ZoneExplorerTask.ShouldHonorPendingFastExitWorldUi(
                "G1_4", redValeHash, 350, redValeHash, "G1_5", inEndgameMapZone: true, isFarmModeActive: false));
            Assert.False(ZoneExplorerTask.ShouldHonorPendingFastExitWorldUi(
                "G1_4", redValeHash, 350, redValeHash, "G1_5", inEndgameMapZone: false, isFarmModeActive: true));
            Assert.False(ZoneExplorerTask.ShouldHonorPendingFastExitWorldUi(
                "G1_4", 0, 350, 0, "G1_5", inEndgameMapZone: false, isFarmModeActive: false));

            var now = new DateTime(2026, 12, 22, 16, 20, 0, DateTimeKind.Utc);
            Assert.True(ZoneExplorerTask.ShouldSkipLocalWaypointFastExit(
                "G1_4", redValeHash, "G1_4", redValeHash, now.AddSeconds(20), now));
            Assert.False(ZoneExplorerTask.ShouldSkipLocalWaypointFastExit(
                "G1_4", redValeHash, "G1_4", redValeHash, now.AddSeconds(-1), now));
            Assert.False(ZoneExplorerTask.ShouldSkipLocalWaypointFastExit(
                "G1_4", redValeHash + 1, "G1_4", redValeHash, now.AddSeconds(20), now));
            Assert.False(ZoneExplorerTask.ShouldSkipLocalWaypointFastExit(
                "G1_2", redValeHash, "G1_4", redValeHash, now.AddSeconds(20), now));
            Assert.False(ZoneExplorerTask.ShouldSkipLocalWaypointFastExit(
                "G1_4", redValeHash, null, redValeHash, now.AddSeconds(20), now));

            string root = SuiteTestHelpers.ResolveRepoRoot();
            string zeSrc = File.ReadAllText(Path.Combine(root, "ForbiddenRitesSuite", "ForbiddenRitesBot", "Task.ZoneExplorer.cs"));
            Assert.Contains("ShouldHonorPendingFastExitWorldUi(", zeSrc);
            Assert.Contains("RecordFailedLocalWaypointFastExit(pendingWp, currentHash);", zeSrc);
            int pendingIdx = zeSrc.IndexOf("ShouldHonorPendingFastExitWorldUi(", zeSrc.IndexOf("WorldUi.IsOpened", StringComparison.Ordinal), StringComparison.Ordinal);
            int closeIdx = zeSrc.IndexOf("Closing WorldUi via Escape.", StringComparison.Ordinal);
            Assert.True(pendingIdx > 0 && pendingIdx < closeIdx);

            string transSrc = File.ReadAllText(Path.Combine(root, "ForbiddenRitesSuite", "ForbiddenRitesBot", "Task.ZoneExplorer.TransitionsAndCampaign.cs"));
            Assert.Contains("_pendingFastExitTargetWpId = targetWpAreaId;", transSrc);
            Assert.Contains("ShouldSkipLocalWaypointFastExit(", transSrc);
            Assert.Contains("RecordFailedLocalWaypointFastExit(targetWpAreaId, currentHash);", transSrc);

            string npcDialogSrc = File.ReadAllText(Path.Combine(root, "ForbiddenRitesSuite", "ForbiddenRitesBot", "Task.NpcDialog.cs"));
            Assert.Contains("t.Equals(\"Mission Map\", StringComparison.OrdinalIgnoreCase) ||", npcDialogSrc);
        }

        [Fact]
        public void SpeedrunRouter_ShouldRetryWaypointOnControlNotVisible_RetriesOnceBeforeFailure()
        {
            const uint areaHash = 0x18ED5DEE;

            Assert.True(Poe2CampaignSpeedrunRouter.ShouldRetryWaypointOnControlNotVisible(
                "WaypointControlNotVisible", worldUiOpen: true, areaHash, areaHash));
            Assert.False(Poe2CampaignSpeedrunRouter.ShouldRetryWaypointOnControlNotVisible(
                "None", worldUiOpen: true, areaHash, areaHash));
            Assert.False(Poe2CampaignSpeedrunRouter.ShouldRetryWaypointOnControlNotVisible(
                "AreaNotFound", worldUiOpen: true, areaHash, areaHash));
            Assert.False(Poe2CampaignSpeedrunRouter.ShouldRetryWaypointOnControlNotVisible(
                "WaypointControlNotVisible", worldUiOpen: false, areaHash, areaHash));
            Assert.False(Poe2CampaignSpeedrunRouter.ShouldRetryWaypointOnControlNotVisible(
                "WaypointControlNotVisible", worldUiOpen: true, areaHash, areaHash + 1));
            Assert.False(Poe2CampaignSpeedrunRouter.ShouldRetryWaypointOnControlNotVisible(
                "WaypointControlNotVisible", worldUiOpen: true, 0, 0));

            string root = SuiteTestHelpers.ResolveRepoRoot();
            string routerSrc = File.ReadAllText(Path.Combine(root, "ForbiddenRitesSuite", "ForbiddenRitesBot", "Poe2CampaignSpeedrunRouter.cs"));
            int retryIdx = routerSrc.IndexOf("if (ShouldRetryWaypointOnControlNotVisible(", StringComparison.Ordinal);
            int areaNotFoundIdx = routerSrc.IndexOf("if (result.ToString().Equals(\"AreaNotFound\"", StringComparison.Ordinal);
            Assert.True(retryIdx > 0 && areaNotFoundIdx > retryIdx);
            Assert.Contains("await Coroutine.Sleep(result.ToString().Equals(\"None\", StringComparison.OrdinalIgnoreCase) ? 1000 : 250);", routerSrc);
        }

        [Fact]
        public void SpeedrunRouter_Act6PrerequisiteDreams_PrioritizedOverLockedOrianasDream()
        {
            var wps = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "G6_town", "G6_1" };

            var tavakaiAndOriana = new[] { "Explore Tavakai's Dream", "Find a way to access Oriana's Dream" };
            var target = Poe2CampaignSpeedrunRouter.TryResolveAct5Or6HookTarget(
                tavakaiAndOriana, tavakaiAndOriana, wps, "G6_town", 6, isHideout: false);
            Assert.NotNull(target);
            Assert.Equal("G6_4", target.AreaId);
            Assert.Equal("Tavakai's Dream", target.AreaName);

            // When already inside Doryani's Dream (G6_3) with locked Oriana's Dream, stay on G6_3
            var lockedOnly = new[] { "Find a way to access Oriana's Dream" };
            var insideDreamTarget = Poe2CampaignSpeedrunRouter.TryResolveAct5Or6HookTarget(
                lockedOnly, lockedOnly, wps, "G6_3", 6, isHideout: false);
            Assert.NotNull(insideDreamTarget);
            Assert.Equal("G6_3", insideDreamTarget.AreaId);

            // When Oriana's Dream is directly targeted with no prerequisite Dream active -> G6_5
            var orianaOnly = new[] { "Enter Oriana's Dream" };
            var orianaTarget = Poe2CampaignSpeedrunRouter.TryResolveAct5Or6HookTarget(
                orianaOnly, orianaOnly, wps, "G6_town", 6, isHideout: false);
            Assert.NotNull(orianaTarget);
            Assert.Equal("G6_5", orianaTarget.AreaId);
        }

        [Fact]
        public void ZoneExplorer_ShouldAllowBehindTargetFastExit_BlocksBackwardFieldTeleport()
        {
            Assert.False(ZoneExplorerTask.ShouldAllowBehindTargetFastExit(fieldStepIndex: 604, targetWpStepIndex: 601, targetWpIsTown: false));
            Assert.False(ZoneExplorerTask.ShouldAllowBehindTargetFastExit(fieldStepIndex: 603, targetWpStepIndex: 601, targetWpIsTown: false));
            Assert.False(ZoneExplorerTask.ShouldAllowBehindTargetFastExit(fieldStepIndex: 604, targetWpStepIndex: 604, targetWpIsTown: false));
            Assert.True(ZoneExplorerTask.ShouldAllowBehindTargetFastExit(fieldStepIndex: 601, targetWpStepIndex: 604, targetWpIsTown: false));
            Assert.True(ZoneExplorerTask.ShouldAllowBehindTargetFastExit(fieldStepIndex: 604, targetWpStepIndex: 600, targetWpIsTown: true));
        }

        [Fact]
        public void SpeedrunRouter_Act6ActiveDream_StaysPinnedToCurrentDreamWhenMidZoneQuestChanges()
        {
            var wps = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "G6_town", "G6_1" };
            var quests = new[] { "Find a way to free Asala", "Explore Doryani's Dream", "Explore Tavakai's Dream", "Find a way to access Oriana's Dream" };

            var target = Poe2CampaignSpeedrunRouter.TryResolveAct5Or6HookTarget(
                quests, quests, wps, "G6_2", 6, isHideout: false);
            Assert.NotNull(target);
            Assert.Equal("G6_2", target.AreaId);
            Assert.Equal("Asala's Dream", target.AreaName);
        }

        [Fact]
        public void ZoneExplorer_PickSubIslandExitSweepPoint_PicksFarthestUnsweptBreadcrumb()
        {
            var me = new Vector2i(669, 605);
            var crumbs = new List<Vector2i>
            {
                new Vector2i(650, 620),   // too close (<110f)
                new Vector2i(505, 662),   // ~174f
                new Vector2i(400, 750)    // ~306f (farthest)
            };
            var swept = new HashSet<Vector2i>();

            Assert.Equal(new Vector2i(400, 750), ZoneExplorerTask.PickSubIslandExitSweepPoint(me, crumbs, swept, 110f));
            swept.Add(new Vector2i(400, 750));
            Assert.Equal(new Vector2i(505, 662), ZoneExplorerTask.PickSubIslandExitSweepPoint(me, crumbs, swept, 110f));
            swept.Add(new Vector2i(505, 662));
            Assert.Null(ZoneExplorerTask.PickSubIslandExitSweepPoint(me, crumbs, swept, 110f));
        }

        [Fact]
        public void LootAndInteract_ComputeMechanicReturnMaxDist_CapsCampaignSpecialChestBacktracking()
        {
            Assert.Equal(120f, LootAndInteractTask.ComputeMechanicReturnMaxDist("SpecialChest", false, false, false, false, rushObjectives: true));
            Assert.Equal(180f, LootAndInteractTask.ComputeMechanicReturnMaxDist("SpecialChest", false, false, false, false, rushObjectives: false));
            Assert.Equal(450f, LootAndInteractTask.ComputeMechanicReturnMaxDist("EssenceMonolith", false, false, false, false, rushObjectives: true));
            Assert.Equal(650f, LootAndInteractTask.ComputeMechanicReturnMaxDist("Breach", true, false, false, true, rushObjectives: true));
            Assert.Equal(2500f, LootAndInteractTask.ComputeMechanicReturnMaxDist("Breach", true, true, false, true, rushObjectives: true));
        }

        [Fact]
        public void SpeedrunRouter_Act6DreamSpokes_AreDeadEndSideZonesAndNotSteppingStones()
        {
            Assert.True(Poe2CampaignSpeedrunRouter.IsDeadEndSideZone("G6_2"));
            Assert.True(Poe2CampaignSpeedrunRouter.IsDeadEndSideZone("G6_3"));
            Assert.True(Poe2CampaignSpeedrunRouter.IsDeadEndSideZone("G6_4"));
            Assert.False(Poe2CampaignSpeedrunRouter.IsDeadEndSideZone("G6_1"));
            Assert.False(Poe2CampaignSpeedrunRouter.IsDeadEndSideZone("G6_5"));

            var doryaniTarget = Poe2CampaignSpeedrunRouter.FindNodeByAreaNameOrId("G6_3");
            Assert.NotNull(doryaniTarget);
            Assert.False(Poe2CampaignSpeedrunRouter.IsUnlockedWaypointOnTargetBranch(doryaniTarget, "G6_2"));
            Assert.True(Poe2CampaignSpeedrunRouter.IsUnlockedWaypointOnTargetBranch(doryaniTarget, "G6_1"));
        }

        [Fact]
        public void SpeedrunRouter_Act6DreamSpokes_IsCompletedDeadEndSideZone()
        {
            var wps = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "G6_town", "G6_1", "G6_2" };
            var doryaniTarget = Poe2CampaignSpeedrunRouter.FindNodeByAreaNameOrId("G6_3");
            var questsAfterAsala = new[]
            {
                "Saving the Thaumaturge: Travel to Doryani's Dream",
                "Saving the Chieftain: Travel to Tavakai's Dream",
                "The Edge of Oblivion: Find a way to access Oriana's Dream"
            };

            Assert.True(Poe2CampaignSpeedrunRouter.IsCompletedDeadEndSideZone("G6_2", doryaniTarget, wps, questsAfterAsala));
            Assert.True(Poe2CampaignSpeedrunRouter.IsCompletedDeadEndSideZone("G6_2", null, wps, questsAfterAsala));
            Assert.False(Poe2CampaignSpeedrunRouter.IsCompletedDeadEndSideZone("G6_3", doryaniTarget, wps, questsAfterAsala));

            var questsMidDoryani = new[]
            {
                "Find a way to free Doryani",
                "Explore Tavakai's Dream"
            };
            Assert.False(Poe2CampaignSpeedrunRouter.IsCompletedDeadEndSideZone("G6_3", doryaniTarget, wps, questsMidDoryani));

            // Post-boss stages ("Open the Cocoon" / "Speak to Doryani") must NOT mark Dream complete or switch target
            var questsDoryaniCocoon = new[]
            {
                "Saving the Thaumaturge: Open the Cocoon",
                "Saving the Chieftain: Travel to Tavakai's Dream",
                "The Edge of Oblivion: Find a way to access Oriana's Dream"
            };
            Assert.False(Poe2CampaignSpeedrunRouter.IsCompletedDeadEndSideZone("G6_3", doryaniTarget, wps, questsDoryaniCocoon));
            var pinnedDoryani = Poe2CampaignSpeedrunRouter.TryResolveAct5Or6HookTarget(
                questsDoryaniCocoon, questsDoryaniCocoon, wps, "G6_3", 6, isHideout: false);
            Assert.NotNull(pinnedDoryani);
            Assert.Equal("G6_3", pinnedDoryani.AreaId);

            var questsDoryaniSpeak = new[]
            {
                "Saving the Thaumaturge: Speak to Doryani",
                "Saving the Chieftain: Travel to Tavakai's Dream",
                "The Edge of Oblivion: Find a way to access Oriana's Dream"
            };
            Assert.False(Poe2CampaignSpeedrunRouter.IsCompletedDeadEndSideZone("G6_3", doryaniTarget, wps, questsDoryaniSpeak));

            var questsTavakaiCocoon = new[]
            {
                "Saving the Chieftain: Open the Cocoon",
                "The Edge of Oblivion: Find a way to access Oriana's Dream"
            };
            var pinnedTavakai = Poe2CampaignSpeedrunRouter.TryResolveAct5Or6HookTarget(
                questsTavakaiCocoon, questsTavakaiCocoon, wps, "G6_4", 6, isHideout: false);
            Assert.NotNull(pinnedTavakai);
            Assert.Equal("G6_4", pinnedTavakai.AreaId);
        }

        [Fact]
        public void ZoneExplorer_ShouldAllowBehindTargetFastExit_AllowsCompletedDeadEnd()
        {
            Assert.True(ZoneExplorerTask.ShouldAllowBehindTargetFastExit(602, 601, targetWpIsTown: false, isCompletedDeadEnd: true));
            Assert.False(ZoneExplorerTask.ShouldAllowBehindTargetFastExit(602, 601, targetWpIsTown: false, isCompletedDeadEnd: false));
        }

        [Fact]
        public void ZoneExplorer_DreamBarrierBlocking_FiltersOpaqueBarriersAndMidpoints()
        {
            Assert.True(ZoneExplorerTask.IsOpaqueNonTargetableBarrierMetadata("Metadata/Effects/Environment/Act6_FOUR/G6_2/TrailOfWorship/DreamBarrierBlocking"));
            Assert.True(ZoneExplorerTask.IsOpaqueNonTargetableBarrierMetadata("Metadata/Terrain/Gallows/DarknessBlocker"));
            Assert.False(ZoneExplorerTask.IsOpaqueNonTargetableBarrierMetadata("Metadata/MiscellaneousObjects/DoodadNoBlocking"));
            Assert.False(ZoneExplorerTask.IsOpaqueNonTargetableBarrierMetadata("Metadata/Effects/Environment/Act6_FOUR/G6_2/TrailOfWorship/DreamBarrierClipProxyLocation"));

            var barriers = new List<Vector2i>
            {
                new Vector2i(3734, 1298),
                new Vector2i(3734, 1310),
                new Vector2i(3734, 1322)
            };

            // Westward path crosses barrier between nodes (tests midpoint check too)
            var westPath = new List<Vector2i> { new Vector2i(3760, 1310), new Vector2i(3700, 1310) };
            Assert.True(ZoneExplorerTask.DoesPathCrossClosedBarrier(westPath, barriers, 24f));

            // Eastward path stays well clear of the barrier
            var eastPath = new List<Vector2i> { new Vector2i(3796, 1370), new Vector2i(3900, 1340), new Vector2i(4036, 1282) };
            Assert.False(ZoneExplorerTask.DoesPathCrossClosedBarrier(eastPath, barriers, 24f));
        }

        [Fact]
        public void ZoneExplorer_PickSubIslandEntranceSweepPoint_PrefersNearestNonOriginEntrance()
        {
            var myPos = new Vector2i(4724, 1344);
            var entryOrigin = new Vector2i(3476, 1282);
            var entrances = new List<Vector2i>
            {
                new Vector2i(3455, 1273), // zone entry icon near origin (must skip)
                new Vector2i(4460, 864),  // nearer island transition (~547f)
                new Vector2i(5800, 860)   // farther icon (~1180f)
            };
            var swept = new HashSet<Vector2i>();

            Assert.Equal(new Vector2i(4460, 864), ZoneExplorerTask.PickSubIslandEntranceSweepPoint(myPos, entrances, entryOrigin, swept));
            swept.Add(new Vector2i(4460, 864));
            Assert.Equal(new Vector2i(5800, 860), ZoneExplorerTask.PickSubIslandEntranceSweepPoint(myPos, entrances, entryOrigin, swept));
            swept.Add(new Vector2i(5800, 860));
            Assert.Null(ZoneExplorerTask.PickSubIslandEntranceSweepPoint(myPos, entrances, entryOrigin, swept));

            // Entrance adjacent to zone Waypoint (e.g. Oriana's Dream {740, 298} near Waypoint {724, 509}) must be skipped even if zoneEntryOrigin is stale
            var wpEntrances = new List<Vector2i> { new Vector2i(740, 298) };
            var wps = new List<Vector2i> { new Vector2i(724, 509) };
            Assert.Null(ZoneExplorerTask.PickSubIslandEntranceSweepPoint(
                new Vector2i(1002, 1073), wpEntrances, new Vector2i(1002, 1073), new HashSet<Vector2i>(), 140f, wps, 300f));
        }

        [Fact]
        public void Act6FinaleGuardrails_BookDropSettle_DreamCocoon_AndBeastHooks()
        {
            Assert.Equal(20000L, ZoneExplorerTask.ComputeBossDropSettleMs("G6_5"));
            Assert.Equal(3500L, ZoneExplorerTask.ComputeBossDropSettleMs("G6_4"));

            Assert.True(LootAndInteractTask.IsAct6DreamCocoon("G6_4", "Cocoon", "Metadata/Chests/Cocoon"));
            Assert.True(LootAndInteractTask.IsAct6DreamCocoon("G6_2", "Dream Cocoon", "Metadata/Chests/SomeCocoon"));
            Assert.False(LootAndInteractTask.IsAct6DreamCocoon("G1_3", "Cocoon", "Metadata/Chests/SpiderCocoon"));

            var wps = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "G6_town", "G6_1", "G6_5" };
            var domainQuests = new[] { "The Edge of Oblivion: Locate the Beast" };
            var domainTarget = Poe2CampaignSpeedrunRouter.TryResolveAct5Or6HookTarget(domainQuests, domainQuests, wps, "G6_5", 6, isHideout: false);
            Assert.NotNull(domainTarget);
            Assert.Equal("G6_6_1", domainTarget.AreaId);

            // Once inside Nexus of Nightmare (G6_6_2) or once G6_6_2 WP is unlocked, "Locate the Beast" must stay on G6_6_2
            var insideNexusTarget = Poe2CampaignSpeedrunRouter.TryResolveAct5Or6HookTarget(domainQuests, domainQuests, wps, "G6_6_2", 6, isHideout: false);
            Assert.NotNull(insideNexusTarget);
            Assert.Equal("G6_6_2", insideNexusTarget.AreaId);

            var wpsWithNexus = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "G6_town", "G6_1", "G6_5", "G6_6_2" };
            var wpNexusTarget = Poe2CampaignSpeedrunRouter.TryResolveAct5Or6HookTarget(domainQuests, domainQuests, wpsWithNexus, "G6_town", 6, isHideout: false);
            Assert.NotNull(wpNexusTarget);
            Assert.Equal("G6_6_2", wpNexusTarget.AreaId);

            var nexusQuests = new[] { "The Edge of Oblivion: Defeat the Beast" };
            var nexusTarget = Poe2CampaignSpeedrunRouter.TryResolveAct5Or6HookTarget(nexusQuests, nexusQuests, wps, "G6_6_1", 6, isHideout: false);
            Assert.NotNull(nexusTarget);
            Assert.Equal("G6_6_2", nexusTarget.AreaId);

            var postBeastQuests = new[] { "The Edge of Oblivion: Witness the Hooded One" };
            var postBeastTarget = Poe2CampaignSpeedrunRouter.TryResolveAct5Or6HookTarget(postBeastQuests, postBeastQuests, wps, "G6_6_2", 6, isHideout: false);
            Assert.NotNull(postBeastTarget);
            Assert.Equal("G6_6_2", postBeastTarget.AreaId);
        }

        [Theory]
        [InlineData(-1, false)]
        [InlineData(0, true)]
        [InlineData(15000, true)]
        [InlineData(29999, true)]
        [InlineData(30000, false)]
        [InlineData(45000, false)]
        public void IsInZoneTransitionOnCooldown_Respects30sWindow(long elapsedMs, bool expectedOnCooldown)
        {
            Assert.Equal(expectedOnCooldown, ZoneExplorerTask.IsInZoneTransitionOnCooldown(elapsedMs));
        }

        [Theory]
        [InlineData(false, false, 0, 0, true)]
        [InlineData(true, false, 0, 0, false)]
        [InlineData(false, true, 0, 0, false)]
        [InlineData(false, false, 2, 0, false)]
        [InlineData(false, false, 0, 4, false)]
        [InlineData(true, true, 265, 439, false)]
        public void CanTakeForwardLandmarkTransition_BlocksVisitedCooldownAndLoopingStairs(
            bool isVisited, bool isOnCooldown, int localTraversalCount, int attempts, bool expected)
        {
            Assert.Equal(expected, ZoneExplorerTask.CanTakeForwardLandmarkTransition(
                isVisited, isOnCooldown, localTraversalCount, attempts));
        }

        [Fact]
        public void IsUnlockableArenaGateBlockage_MatchesLooseMembraneAndAdjacentLockedTransition_ExcludesForcewalls()
        {
            Assert.True(ZoneExplorerTask.IsUnlockableArenaGateBlockage(
                "Loose Membrane",
                "Metadata/Terrain/Gallows/Act6/6_6_2/Objects/BeastArenaDoor",
                isOpened: false,
                isTargetable: true,
                hasAdjacentLockedTransition: false));
            Assert.True(ZoneExplorerTask.IsUnlockableArenaGateBlockage(
                "Flesh Door",
                "Metadata/Terrain/Act6/SomeDoor",
                isOpened: false,
                isTargetable: true,
                hasAdjacentLockedTransition: true));
            Assert.False(ZoneExplorerTask.IsUnlockableArenaGateBlockage(
                "Flesh Door",
                "Metadata/Terrain/Act6/SomeDoor",
                isOpened: false,
                isTargetable: true,
                hasAdjacentLockedTransition: false));
            Assert.False(ZoneExplorerTask.IsUnlockableArenaGateBlockage(
                "Boss Wall",
                "Metadata/Terrain/BossForceFieldDoor",
                isOpened: false,
                isTargetable: true,
                hasAdjacentLockedTransition: true));
            Assert.False(ZoneExplorerTask.IsUnlockableArenaGateBlockage(
                "SpikeGate",
                "Metadata/Terrain/ArenaSpikeGate",
                isOpened: false,
                isTargetable: true,
                hasAdjacentLockedTransition: true));
            Assert.False(ZoneExplorerTask.IsUnlockableArenaGateBlockage(
                "Loose Membrane",
                "Metadata/Terrain/Gallows/Act6/6_6_2/Objects/BeastArenaDoor",
                isOpened: true,
                isTargetable: true,
                hasAdjacentLockedTransition: true));
            Assert.False(ZoneExplorerTask.IsUnlockableArenaGateBlockage(
                "Loose Membrane",
                "Metadata/Terrain/Gallows/Act6/6_6_2/Objects/BeastArenaDoor",
                isOpened: false,
                isTargetable: false,
                hasAdjacentLockedTransition: true));
        }

        [Fact]
        public void ResurrectionTask_ShouldAttemptCoopAllyRevive_GuardsSafetyAndCombat()
        {
            Assert.True(ResurrectionTask.ShouldAttemptCoopAllyRevive(
                inCombatZone: true, inParty: true, hasDownedAlly: true, closeHostilesCount: 0, myHpPercent: 85f, uiBlocking: false));
            Assert.False(ResurrectionTask.ShouldAttemptCoopAllyRevive(
                inCombatZone: false, inParty: true, hasDownedAlly: true, closeHostilesCount: 0, myHpPercent: 100f, uiBlocking: false));
            Assert.False(ResurrectionTask.ShouldAttemptCoopAllyRevive(
                inCombatZone: true, inParty: false, hasDownedAlly: true, closeHostilesCount: 0, myHpPercent: 100f, uiBlocking: false));
            Assert.False(ResurrectionTask.ShouldAttemptCoopAllyRevive(
                inCombatZone: true, inParty: true, hasDownedAlly: false, closeHostilesCount: 0, myHpPercent: 100f, uiBlocking: false));
            Assert.False(ResurrectionTask.ShouldAttemptCoopAllyRevive(
                inCombatZone: true, inParty: true, hasDownedAlly: true, closeHostilesCount: 1, myHpPercent: 100f, uiBlocking: false));
            Assert.False(ResurrectionTask.ShouldAttemptCoopAllyRevive(
                inCombatZone: true, inParty: true, hasDownedAlly: true, closeHostilesCount: 0, myHpPercent: 40f, uiBlocking: false));
            Assert.False(ResurrectionTask.ShouldAttemptCoopAllyRevive(
                inCombatZone: true, inParty: true, hasDownedAlly: true, closeHostilesCount: 0, myHpPercent: 100f, uiBlocking: true));
        }

        [Fact]
        public void ResurrectionTask_ConfirmModalMatchersAndUnreachableAllyGuard()
        {
            Assert.True(ResurrectionTask.IsCheckpointConfirmModalText("Are you sure you want to respawn at last Checkpoint?\nArea progress will be reset."));
            Assert.False(ResurrectionTask.IsCheckpointConfirmModalText("respawn at checkpoint"));
            Assert.False(ResurrectionTask.IsCheckpointConfirmModalText("Wait for Party Members to Revive you"));

            Assert.True(ResurrectionTask.IsConfirmButtonText("confirm"));
            Assert.True(ResurrectionTask.IsConfirmButtonText("  Confirm "));
            Assert.False(ResurrectionTask.IsConfirmButtonText("back"));
            Assert.False(ResurrectionTask.IsConfirmButtonText("confirm exit"));

            Assert.True(ResurrectionTask.IsRespawnAtCheckpointMenuText("respawn at checkpoint"));
            Assert.True(ResurrectionTask.IsRespawnAtCheckpointMenuText(" Respawn at Checkpoint "));
            Assert.False(ResurrectionTask.IsRespawnAtCheckpointMenuText("Checkpoint"));
            Assert.False(ResurrectionTask.IsRespawnAtCheckpointMenuText("resurrect at checkpoint"));

            Assert.True(ResurrectionTask.IsApproachToReviveText("approach to revive"));
            Assert.True(ResurrectionTask.IsApproachToReviveText("Approach to Revive"));
            Assert.False(ResurrectionTask.IsApproachToReviveText("Wait for Party Members to Revive you"));

            // On cooldown always skips
            Assert.True(ResurrectionTask.ShouldSkipUnreachableAllyRevive(
                hasLineOfSight: true, blockedByClosedBossDoor: false, distance: 15f, moveNoProgressMs: 0, onUnreachableCooldown: true));
            // Within revive range never skips (unless on cooldown)
            Assert.False(ResurrectionTask.ShouldSkipUnreachableAllyRevive(
                hasLineOfSight: false, blockedByClosedBossDoor: true, distance: 20f, moveNoProgressMs: 9000, onUnreachableCooldown: false));
            // Closed boss force-field door with no LOS skips immediately
            Assert.True(ResurrectionTask.ShouldSkipUnreachableAllyRevive(
                hasLineOfSight: false, blockedByClosedBossDoor: true, distance: 73f, moveNoProgressMs: 0, onUnreachableCooldown: false));
            // Open/LOS path keeps trying until stall threshold
            Assert.False(ResurrectionTask.ShouldSkipUnreachableAllyRevive(
                hasLineOfSight: true, blockedByClosedBossDoor: false, distance: 73f, moveNoProgressMs: 3999, onUnreachableCooldown: false));
            // Move stall >= 4s skips
            Assert.True(ResurrectionTask.ShouldSkipUnreachableAllyRevive(
                hasLineOfSight: true, blockedByClosedBossDoor: false, distance: 68f, moveNoProgressMs: 4000, onUnreachableCooldown: false));
        }

        [Fact]
        public void MemorialGateAndBlockedDoorCooldown_PreventsLockedGateLoopAndCoolsClosedDoors()
        {
            Assert.True(LootAndInteractTask.IsLockedMemorialGateForCemeteryStage(
                "G1_7",
                "Cemetery of the Eternals",
                "Memorial Gate",
                "Metadata/Terrain/Gallows/Act1/1_7/Objects/GraveyardArenaDoor",
                readyForMemorialGate: false));
            Assert.True(LootAndInteractTask.IsLockedMemorialGateForCemeteryStage(
                "g1_7",
                "Cemetery of the Eternals",
                "",
                "Metadata/Terrain/Gallows/Act1/1_7/Objects/MemorialGate",
                readyForMemorialGate: false));
            Assert.False(LootAndInteractTask.IsLockedMemorialGateForCemeteryStage(
                "G1_7",
                "Cemetery of the Eternals",
                "Memorial Gate",
                "Metadata/Terrain/Gallows/Act1/1_7/Objects/GraveyardArenaDoor",
                readyForMemorialGate: true));
            Assert.False(LootAndInteractTask.IsLockedMemorialGateForCemeteryStage(
                "G1_8",
                "Mausoleum of the Praetor",
                "Memorial Gate",
                "Metadata/Terrain/Gallows/Act1/1_7/Objects/GraveyardArenaDoor",
                readyForMemorialGate: false));
            Assert.False(LootAndInteractTask.IsLockedMemorialGateForCemeteryStage(
                "G1_7",
                "Cemetery of the Eternals",
                "Lever",
                "Metadata/Terrain/Gallows/Act1/1_7/Objects/GenericLever",
                readyForMemorialGate: false));

            Assert.True(BlockedDoorTracker.IsDoorOrGateLike("Memorial Gate", "Metadata/Terrain/Gallows/Act1/1_7/Objects/GraveyardArenaDoor"));
            Assert.True(BlockedDoorTracker.IsDoorOrGateLike("Wooden Door", "Metadata/Terrain/DoorAuto"));
            Assert.False(BlockedDoorTracker.IsDoorOrGateLike("Urn", "Metadata/Chests/FlameUrn01"));

            BlockedDoorTracker.Clear();
            BlockedDoorTracker.SyncAreaHash(1144146455u);
            BlockedDoorTracker.MarkBlockedWithCooldown(464, 45000);
            Assert.True(BlockedDoorTracker.Contains(464));
            BlockedDoorTracker.MarkUnblocked(464);
            Assert.False(BlockedDoorTracker.Contains(464));
            BlockedDoorTracker.MarkBlockedWithCooldown(465, 45000);
            Assert.True(BlockedDoorTracker.Contains(465));
            BlockedDoorTracker.SyncAreaHash(999999u);
            Assert.False(BlockedDoorTracker.Contains(465));
            BlockedDoorTracker.MarkBlockedWithCooldown(466, 20);
            Assert.True(BlockedDoorTracker.Contains(466));
            System.Threading.Thread.Sleep(45);
            Assert.False(BlockedDoorTracker.Contains(466));
            BlockedDoorTracker.Clear();

            string root = SuiteTestHelpers.ResolveRepoRoot();
            string lootSrc = File.ReadAllText(Path.Combine(root, "ForbiddenRitesSuite", "ForbiddenRitesBot", "Task.LootAndInteract.cs"));
            Assert.Contains("!BlockedDoorTracker.Contains(o.Id) &&", lootSrc);
            Assert.Contains("objectMetadata: objMeta);", lootSrc);
        }

        [Fact]
        public void ForbiddenRitesMover_TryChooseUnwalkableOriginEscapeTarget_EscapesAlongWalkableDirection()
        {
            var myPos = new DreamPoeBot.Common.Vector2i(1163, 1029);
            var nearestWalkable = new DreamPoeBot.Common.Vector2i(1163, 1032);
            Assert.True(ForbiddenRitesSuite.Mover.ForbiddenRitesMover.TryChooseUnwalkableOriginEscapeTarget(
                myPos, nearestWalkable, 18, out var escapeTarget));
            Assert.Equal(1163, escapeTarget.X);
            Assert.Equal(1047, escapeTarget.Y);

            Assert.False(ForbiddenRitesSuite.Mover.ForbiddenRitesMover.TryChooseUnwalkableOriginEscapeTarget(
                myPos, DreamPoeBot.Common.Vector2i.Zero, 18, out _));
            Assert.False(ForbiddenRitesSuite.Mover.ForbiddenRitesMover.TryChooseUnwalkableOriginEscapeTarget(
                myPos, myPos, 18, out _));
        }

        [Fact]
        public void LoopWatchdog_ShouldEscalateStallAfterCheckpointRespawn_DetectsNoOpAndUnwalkableCorner()
        {
            var stuck = new Vector2i(1162, 1029);
            // Exact live wedge: RespawnAtCheckpoint returned None without moving, still unwalkable -> MUST escalate!
            Assert.True(LoopWatchdog.ShouldEscalateStallAfterCheckpointRespawn(
                stuck, stuck, preAreaHash: 1144146455, postAreaHash: 1144146455, postIsWalkable: false, inEndgameMap: false));
            // Moved slightly (<12f) onto walkable tile -> still treat as failed checkpoint respawn
            Assert.True(LoopWatchdog.ShouldEscalateStallAfterCheckpointRespawn(
                stuck, new Vector2i(1164, 1032), preAreaHash: 1144146455, postAreaHash: 1144146455, postIsWalkable: true, inEndgameMap: false));
            // Moved far (>=12f) but still unwalkable -> escalate
            Assert.True(LoopWatchdog.ShouldEscalateStallAfterCheckpointRespawn(
                stuck, new Vector2i(1180, 1050), preAreaHash: 1144146455, postAreaHash: 1144146455, postIsWalkable: false, inEndgameMap: false));
            // Relocated cleanly onto walkable tile >= 12f away -> success, do not escalate
            Assert.False(LoopWatchdog.ShouldEscalateStallAfterCheckpointRespawn(
                stuck, new Vector2i(1162, 1060), preAreaHash: 1144146455, postAreaHash: 1144146455, postIsWalkable: true, inEndgameMap: false));
            // Area changed (checkpoint reloaded into another instance/zone) -> do not escalate
            Assert.False(LoopWatchdog.ShouldEscalateStallAfterCheckpointRespawn(
                stuck, stuck, preAreaHash: 1144146455, postAreaHash: 999999, postIsWalkable: false, inEndgameMap: false));
            // Endgame map zero-revive guard -> do not auto-logout/portal out of map
            Assert.False(LoopWatchdog.ShouldEscalateStallAfterCheckpointRespawn(
                stuck, stuck, preAreaHash: 1144146455, postAreaHash: 1144146455, postIsWalkable: false, inEndgameMap: true));
        }

        [Fact]
        public void PartyFollow_ComputeEffectiveFollowDistance_TightensOnLeaderDanger()
        {
            // Healthy leader, no rare/unique nearby -> use configured wide XP leash (75)
            Assert.Equal(75, PartyFollowTask.ComputeEffectiveFollowDistance(75, 20, 100f, 100f, false));
            // Minor chip damage (HP 74%, or 6% drop) does NOT interrupt ranged carry CombatTask
            Assert.Equal(75, PartyFollowTask.ComputeEffectiveFollowDistance(75, 20, 74f, 74f, false));
            Assert.Equal(75, PartyFollowTask.ComputeEffectiveFollowDistance(75, 20, 92f, 98f, false));
            // Genuine low HP (<40%) -> tighten to ranged-friendly 50f band
            Assert.Equal(50, PartyFollowTask.ComputeEffectiveFollowDistance(75, 20, 39f, 39f, false));
            // Sharp HP drop (>12%) -> tighten to 50f
            Assert.Equal(50, PartyFollowTask.ComputeEffectiveFollowDistance(75, 20, 80f, 95f, false));
            // Rare/Unique monster near healthy leader -> tighten to 50f
            Assert.Equal(50, PartyFollowTask.ComputeEffectiveFollowDistance(75, 20, 100f, 100f, true));
            // Dead leader (HP <= 0%) -> keep full leash so CombatTask clears before reviving
            Assert.Equal(75, PartyFollowTask.ComputeEffectiveFollowDistance(75, 20, 0f, 50f, true));
        }

        [Fact]
        public void ResurrectionTask_DisabledButtonAndReviveChannelGuards()
        {
            // Live PoE2 co-op regression: UI[94][6] ('respawn_button') has IsEnable=false while child text element has IsEnable=true.
            Assert.False(ResurrectionTask.IsResurrectButtonClickable(
                elementVisible: true, elementEnabled: true, parentEnabled: false, isWaitForPartyRezVisible: true));
            Assert.False(ResurrectionTask.IsResurrectButtonClickable(
                elementVisible: true, elementEnabled: false, parentEnabled: true, isWaitForPartyRezVisible: false));
            Assert.False(ResurrectionTask.IsResurrectButtonClickable(
                elementVisible: false, elementEnabled: true, parentEnabled: true, isWaitForPartyRezVisible: false));
            Assert.True(ResurrectionTask.IsResurrectButtonClickable(
                elementVisible: true, elementEnabled: true, parentEnabled: true, isWaitForPartyRezVisible: false));

            // Live PoE2 co-op revive channel action name check.
            Assert.True(ResurrectionTask.IsReviveActionActive("RevivePlayer"));
            Assert.True(ResurrectionTask.IsReviveActionActive("reviveplayer"));
            Assert.False(ResurrectionTask.IsReviveActionActive(""));
            Assert.False(ResurrectionTask.IsReviveActionActive(null));
            Assert.False(ResurrectionTask.IsReviveActionActive("DefaultAttack"));

            string root = SuiteTestHelpers.ResolveRepoRoot();
            string src = File.ReadAllText(Path.Combine(root, "ForbiddenRitesSuite", "ForbiddenRitesBot", "Task.Resurrection.cs"));
            Assert.Contains("SetKeyState(Keys.LButton, unchecked((short)0x8000))", src);
            Assert.Contains("SetKeyState(Keys.LButton, 0)", src);
            Assert.Contains("IsWaitForPartyRezVisible", src);
        }

        [Theory]
        [InlineData(true, true, true, 120f, 180f, true)]
        [InlineData(true, true, true, 200f, 90f, true)]
        [InlineData(true, true, true, 200f, 200f, false)]
        [InlineData(true, true, false, 20f, 20f, false)]
        [InlineData(false, true, true, 10f, 10f, false)]
        [InlineData(true, false, true, 10f, 10f, false)]
        public void ResurrectionTask_ActiveBossBlockingRevive_DefersUntilBossDies(
            bool isAliveHostile,
            bool isTargetable,
            bool isUniqueBoss,
            float distSelf,
            float distAlly,
            bool expected)
        {
            Assert.Equal(
                expected,
                ResurrectionTask.IsActiveBossBlockingRevive(isAliveHostile, isTargetable, isUniqueBoss, distSelf, distAlly));
        }
    }
}
