using System;
using ForbiddenRitesSuite.Bot;
using Newtonsoft.Json;
using Xunit;

namespace ForbiddenRitesSuite.Tests
{
    public class AuditRemediationTests
    {
        [Fact]
        public void MarketBuyOrder_PoeSessId_IsExcludedFromJsonSerialization()
        {
            var order = new MarketBuyOrder
            {
                ItemId = "abc123",
                ItemName = "Test Wand",
                HideoutToken = "tok",
                PoeSessId = "SECRET_SESSION_COOKIE"
            };

            string json = JsonConvert.SerializeObject(order);
            Assert.DoesNotContain("SECRET_SESSION_COOKIE", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("PoeSessId", json, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void MarketBridgeService_MaxDivineBudget_ZeroRejectsDivine_MinusOneFallsBackToExaltCap()
        {
            var bankroll = new StashBankrollSnapshot
            {
                ExaltedOrbs = 1000,
                DivineOrbs = 5
            };
            var order = new MarketBuyOrder
            {
                ItemId = "div-item",
                ItemName = "Test Ring",
                HideoutToken = "tok",
                PriceAmount = 1,
                PriceCurrency = "divine",
                NormalizedPriceEx = 380,
                GoldFee = 1000,
                MaxExaltBudget = 500,
                MaxDivineBudget = 0
            };

            bool allowedZero = MarketBridgeService.ValidateBuyOrderSafety(
                order, bankroll, playerGold: 50000, goldReserveFloor: 10000,
                maxExaltCap: 500, maxDivineCap: -1, eternalLifeAllocated: true, out string rejectZero);
            Assert.False(allowedZero);
            Assert.Contains("MaxDiv", rejectZero, StringComparison.OrdinalIgnoreCase);

            order.MaxDivineBudget = -1;
            bool allowedMinusOne = MarketBridgeService.ValidateBuyOrderSafety(
                order, bankroll, playerGold: 50000, goldReserveFloor: 10000,
                maxExaltCap: 500, maxDivineCap: -1, eternalLifeAllocated: true, out string rejectMinusOne);
            Assert.True(allowedMinusOne, rejectMinusOne);
        }

        [Fact]
        public void TradeSeller_VerifyListedPriceMatchesOffer_FailsClosedOnUntaggedOrUnknownCurrency()
        {
            bool untagged = TradeSellerTask.VerifyListedPriceMatchesOffer(
                itemDisplayNote: "",
                stashTabDisplayName: "Dump",
                whisperedCanonicalCurrency: "Exalted Orb",
                whisperedAmount: 50,
                out string untaggedReason);
            Assert.False(untagged);
            Assert.Contains("Untagged", untaggedReason, StringComparison.OrdinalIgnoreCase);

            bool unknownCur = TradeSellerTask.VerifyListedPriceMatchesOffer(
                itemDisplayNote: "~price 5 mysterycoin",
                stashTabDisplayName: "Dump",
                whisperedCanonicalCurrency: "Exalted Orb",
                whisperedAmount: 1,
                out string unknownReason);
            Assert.False(unknownCur);
            Assert.Contains("Unrecognized", unknownReason, StringComparison.OrdinalIgnoreCase);

            bool valid = TradeSellerTask.VerifyListedPriceMatchesOffer(
                itemDisplayNote: "~b/o 50 exalted",
                stashTabDisplayName: "Dump",
                whisperedCanonicalCurrency: "Exalted Orb",
                whisperedAmount: 50,
                out string validReason);
            Assert.True(valid, validReason);

            bool divFirmLowball = TradeSellerTask.VerifyListedPriceMatchesOffer(
                itemDisplayNote: "~price 5 divine",
                stashTabDisplayName: "Dump",
                whisperedCanonicalCurrency: "Exalted Orb",
                whisperedAmount: 5,
                out string lowballReason);
            Assert.False(divFirmLowball, lowballReason);
        }

        [Fact]
        public void AutoIdentifyAndEquip_ComputeUnlockedCharmSlotCapacity_ScalesUpToSixSlots()
        {
            Assert.Equal(1, AutoIdentifyAndEquipTask.ComputeUnlockedCharmSlotCapacity(beltCols: 3, explicitBeltBonusCharmSlots: 0, playerBonusCharmSlots: 0, hasCharmControl4to6: false));
            Assert.Equal(3, AutoIdentifyAndEquipTask.ComputeUnlockedCharmSlotCapacity(beltCols: 3, explicitBeltBonusCharmSlots: 2, playerBonusCharmSlots: 0, hasCharmControl4to6: false));
            Assert.Equal(5, AutoIdentifyAndEquipTask.ComputeUnlockedCharmSlotCapacity(beltCols: 5, explicitBeltBonusCharmSlots: 0, playerBonusCharmSlots: 0, hasCharmControl4to6: true, highestOccupiedCharmSlotIndex: 4));
            Assert.Equal(6, AutoIdentifyAndEquipTask.ComputeUnlockedCharmSlotCapacity(beltCols: 6, explicitBeltBonusCharmSlots: 4, playerBonusCharmSlots: 2, hasCharmControl4to6: true, highestOccupiedCharmSlotIndex: 5));
            // Authoritative NumCharmSlots/VirtualNumCharmSlots prevents double-counting belt LocalCharmSlots=2 + player NumCharmSlots=3 as 5
            Assert.Equal(3, AutoIdentifyAndEquipTask.ComputeUnlockedCharmSlotCapacity(beltCols: 8, explicitBeltBonusCharmSlots: 2, playerBonusCharmSlots: 2, hasCharmControl4to6: false, highestOccupiedCharmSlotIndex: 2, maxCharmSlots: 6, authoritativeTotalCharmSlots: 3));
        }

        [Fact]
        public void AutoAllocatePassives_MapAtlasTreeTooltipToPool_MapsAllSevenTrees()
        {
            Assert.Equal(AutoAllocatePassivesTask.AtlasSubtreePool.Generic, AutoAllocatePassivesTask.MapAtlasTreeTooltipToPool("0/75 <size:+5>{Atlas Skill Points Acquired}"));
            Assert.Equal(AutoAllocatePassivesTask.AtlasSubtreePool.Breach, AutoAllocatePassivesTask.MapAtlasTreeTooltipToPool("0/32 Breach Skill Points Acquired"));
            Assert.Equal(AutoAllocatePassivesTask.AtlasSubtreePool.Expedition, AutoAllocatePassivesTask.MapAtlasTreeTooltipToPool("0/24 Expedition Skill Points Acquired"));
            Assert.Equal(AutoAllocatePassivesTask.AtlasSubtreePool.Delirium, AutoAllocatePassivesTask.MapAtlasTreeTooltipToPool("3/31 Delirium Skill Points Acquired"));
            Assert.Equal(AutoAllocatePassivesTask.AtlasSubtreePool.Ritual, AutoAllocatePassivesTask.MapAtlasTreeTooltipToPool("0/36 Ritual Skill Points Acquired"));
            Assert.Equal(AutoAllocatePassivesTask.AtlasSubtreePool.Abyss, AutoAllocatePassivesTask.MapAtlasTreeTooltipToPool("0/35 Abyss Skill Points Acquired"));
            Assert.Equal(AutoAllocatePassivesTask.AtlasSubtreePool.Temple, AutoAllocatePassivesTask.MapAtlasTreeTooltipToPool("0/36 Temple Skill Points Acquired"));
            Assert.Null(AutoAllocatePassivesTask.MapAtlasTreeTooltipToPool(""));
        }

        [Fact]
        public void AutoAllocatePassives_ResolveAtlasTabButtonIndex_HandlesReorderedAndMissingTooltips()
        {
            var reordered = new[]
            {
                "0/36 Temple Skill Points Acquired",
                "3/35 Abyss Skill Points Acquired",
                "0/75 Atlas Skill Points Acquired"
            };
            Assert.Equal(0, AutoAllocatePassivesTask.ResolveAtlasTabButtonIndex(reordered, AutoAllocatePassivesTask.AtlasSubtreePool.Temple));
            Assert.Equal(1, AutoAllocatePassivesTask.ResolveAtlasTabButtonIndex(reordered, AutoAllocatePassivesTask.AtlasSubtreePool.Abyss));
            Assert.Equal(2, AutoAllocatePassivesTask.ResolveAtlasTabButtonIndex(reordered, AutoAllocatePassivesTask.AtlasSubtreePool.Generic));
            Assert.Equal(-1, AutoAllocatePassivesTask.ResolveAtlasTabButtonIndex(reordered, AutoAllocatePassivesTask.AtlasSubtreePool.Breach));

            var blankSeven = new[] { "", "", "", "", "", "", "" };
            Assert.Equal(5, AutoAllocatePassivesTask.ResolveAtlasTabButtonIndex(blankSeven, AutoAllocatePassivesTask.AtlasSubtreePool.Abyss));
            Assert.Equal(6, AutoAllocatePassivesTask.ResolveAtlasTabButtonIndex(blankSeven, AutoAllocatePassivesTask.AtlasSubtreePool.Temple));
        }

        [Fact]
        public void AutoAllocatePassives_IsMasteryHubNodeId_BlocksUnallocatableHubsAndAllowsRealNotables()
        {
            // Non-allocatable PoE2 mastery hub nodes (0 stats, cannot be hovered in SkillsUi)
            Assert.True(AutoAllocatePassivesTask.IsMasteryHubNodeId("mastery_two_hand_6774"));
            Assert.True(AutoAllocatePassivesTask.IsMasteryHubNodeId("MASTERY_CRITICAL_6414"));
            Assert.True(AutoAllocatePassivesTask.IsMasteryHubNodeId("oracle_totems_mastery1"));
            Assert.True(AutoAllocatePassivesTask.IsMasteryHubNodeId("oracle_solo_commander_mastery_"));

            // Real allocatable passives (including notables with "Mastery" in display name)
            Assert.False(AutoAllocatePassivesTask.IsMasteryHubNodeId(null));
            Assert.False(AutoAllocatePassivesTask.IsMasteryHubNodeId(""));
            Assert.False(AutoAllocatePassivesTask.IsMasteryHubNodeId("two_handed17"));
            Assert.False(AutoAllocatePassivesTask.IsMasteryHubNodeId("two_handed18"));
            Assert.False(AutoAllocatePassivesTask.IsMasteryHubNodeId("slowed_enemies23_")); // Temporal Mastery
            Assert.False(AutoAllocatePassivesTask.IsMasteryHubNodeId("AscendancyDuelist1Style1Choice1Notable2")); // Weapon Mastery: Ruin
        }
    }
}
