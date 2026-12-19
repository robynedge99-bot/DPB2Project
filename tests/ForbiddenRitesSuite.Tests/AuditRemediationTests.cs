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
        }
    }
}
