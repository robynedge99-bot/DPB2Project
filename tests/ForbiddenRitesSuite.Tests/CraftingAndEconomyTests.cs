using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading.Tasks;
using DreamPoeBot.Loki.Game;
using ForbiddenRitesMarketApp.Models;
using ForbiddenRitesMarketApp.Services;
using ForbiddenRitesSuite.Bot;
using Newtonsoft.Json.Linq;
using Xunit;
using BotBankroll = ForbiddenRitesSuite.Bot.StashBankrollSnapshot;
using MarketBankroll = ForbiddenRitesMarketApp.Models.StashBankrollSnapshot;
using MarketCharSnapshot = ForbiddenRitesMarketApp.Models.LiveCharacterSnapshot;
using MarketEquippedSlot = ForbiddenRitesMarketApp.Models.EquippedSlotSnapshot;

namespace ForbiddenRitesSuite.Tests
{
    public class CraftingAndEconomyTests
    {
        [Fact]
        public void Poe2AutoCraftingEngine_OrbTiersDesecrationSpiritFluxAndCraftPlanRulesHold()
        {
            // Tiered orb L_min cutoffs + Jewel L_min=0
            Assert.Equal(0, Poe2AutoCraftingEngine.GetOrbTierMinModLevel(OrbFamily.Exalted, OrbQualityTier.Normal));
            Assert.Equal(35, Poe2AutoCraftingEngine.GetOrbTierMinModLevel(OrbFamily.Exalted, OrbQualityTier.Greater));
            Assert.Equal(50, Poe2AutoCraftingEngine.GetOrbTierMinModLevel(OrbFamily.Exalted, OrbQualityTier.Perfect));
            Assert.Equal(44, Poe2AutoCraftingEngine.GetOrbTierMinModLevel(OrbFamily.Transmutation, OrbQualityTier.Greater));
            Assert.Equal(70, Poe2AutoCraftingEngine.GetOrbTierMinModLevel(OrbFamily.Augmentation, OrbQualityTier.Perfect));
            Assert.Equal(0, Poe2AutoCraftingEngine.GetOrbTierMinModLevel(OrbFamily.Exalted, OrbQualityTier.Perfect, isJewel: true));

            Assert.Equal(OrbQualityTier.Normal, Poe2AutoCraftingEngine.SelectSafeOrbTier(55, OrbFamily.Exalted, isJewel: true));
            Assert.Equal(OrbQualityTier.Perfect, Poe2AutoCraftingEngine.SelectSafeOrbTier(55, OrbFamily.Exalted, CraftCurrencyTier.Tier2EvAndBankrollGated));
            Assert.Equal(OrbQualityTier.Greater, Poe2AutoCraftingEngine.SelectSafeOrbTier(55, OrbFamily.Exalted, CraftCurrencyTier.Tier1Autonomous));

            // Desecration & Spirit class exclusions
            Assert.False(Poe2AutoCraftingEngine.CanDesecrateSide("Body Armour", isPrefix: true));
            Assert.True(Poe2AutoCraftingEngine.CanDesecrateSide("Body Armour", isPrefix: false));
            Assert.False(Poe2AutoCraftingEngine.CanDesecrateSide("Sceptre", isPrefix: false, requireExclusiveAbyssalMod: true));
            Assert.False(Poe2AutoCraftingEngine.CanRollSpiritOnItemClass("Focus"));
            Assert.True(Poe2AutoCraftingEngine.CanRollSpiritOnItemClass("Sceptre"));
            Assert.True(Poe2AutoCraftingEngine.CanRollSpiritOnItemClass("Amulet"));

            // 0-RNG Elemental Flux swap-rescue solver
            var fluxPlan = Poe2AutoCraftingEngine.TryPlanFluxResistanceRescue(
                otherEquippedRes: (Fire: 135, Cold: 90, Lightning: 125),
                replacedItemRes: (Fire: 20, Cold: 45, Lightning: 10),
                candidateItemRes: (Fire: 45, Cold: 0, Lightning: 10),
                combatZonePenalty: 60,
                candidateRawScore: 220.0,
                equippedRawScore: 150.0);

            Assert.True(fluxPlan.IsViableRescue);
            Assert.Equal(ResistElementKind.Fire, fluxPlan.SurplusElement);
            Assert.Equal(ResistElementKind.Cold, fluxPlan.DeficitElement);
            Assert.Equal("Chilling Flux", fluxPlan.RequiredFluxCurrencyName);
            Assert.True(fluxPlan.PostSwapColdNet >= 75);
            Assert.True(fluxPlan.PostSwapFireNet >= 60);

            // Craft plan JSON import
            string craftJson = "{\"schema\":\"crafter-trade.craft-plan\",\"planName\":\"ES Helmet\",\"corpus\":\"IntHelmet\",\"minItemLevel\":82,\"desiredMods\":[\"EnergyShield\"]}";
            var parsedPlan = Poe2AutoCraftingEngine.ParseCraftPlanJson(craftJson);
            Assert.NotNull(parsedPlan);
            Assert.Equal("ES Helmet", parsedPlan.PlanName);
            Assert.Equal(82, parsedPlan.MinItemLevel);
        }

        [Fact]
        public void Poe2MarketAndMerchantEngine_DecayLadderJackpotHoldFloorAndStatelessUrlWork()
        {
            // Normal non-jackpot item decays through stages
            var stage0 = Poe2MarketAndMerchantEngine.ApplyDecayLadderAndJackpotHold(
                initialTargetEx: 100.0, exaltsPerDivine: 380.0, chaosToExalt: 33.5,
                minutesUnsold: 0, isFlipItem: false, flipBoughtPriceEx: 0, flipMinProfitEx: 0,
                enableDecayLadder: true, repriceIntervalMinutes: 30);
            Assert.True(stage0.ShouldList);
            Assert.Equal(0, stage0.DecayStage);
            Assert.Equal(100, stage0.Quantity);

            var stage2 = Poe2MarketAndMerchantEngine.ApplyDecayLadderAndJackpotHold(
                initialTargetEx: 100.0, exaltsPerDivine: 380.0, chaosToExalt: 33.5,
                minutesUnsold: 65, isFlipItem: false, flipBoughtPriceEx: 0, flipMinProfitEx: 0,
                enableDecayLadder: true, repriceIntervalMinutes: 30);
            Assert.Equal(2, stage2.DecayStage);
            Assert.Equal(30, stage2.Quantity);

            // Outlier Jackpot Hold (>= 1.5 Div never drops below 1 Divine)
            var jackpot = Poe2MarketAndMerchantEngine.ApplyDecayLadderAndJackpotHold(
                initialTargetEx: 760.0, exaltsPerDivine: 380.0, chaosToExalt: 33.5,
                minutesUnsold: 300, isFlipItem: false, flipBoughtPriceEx: 0, flipMinProfitEx: 0,
                enableDecayLadder: true, repriceIntervalMinutes: 30);
            Assert.True(jackpot.IsJackpotHold);
            Assert.Equal(LokiPoe.InGameState.PriceCurrencyEnum.DivineOrb, jackpot.Currency);
            Assert.True(jackpot.Quantity >= 1);

            // Anti-price-fixer 2nd/3rd floor selection & Atziri hideout gate
            double floor = Poe2MarketAndMerchantEngine.SelectConservativeFloorPriceEx(1.0, 20.0, 24.0);
            Assert.True(floor >= 20.0);
            Assert.True(Poe2MarketAndMerchantEngine.IsAtzirisDisdainBlockedByEternalLife("Atziri's Disdain", isFlipOrder: false, eternalLifeAllocated: false));
            Assert.False(Poe2MarketAndMerchantEngine.IsAtzirisDisdainBlockedByEternalLife("Atziri's Disdain", isFlipOrder: true, eternalLifeAllocated: false));

            string url = Poe2MarketAndMerchantEngine.EncodeStatelessTrade2Url(string.Empty, "{\"query\":{}}");
            Assert.Contains("/poe2/Conquerors%20of%20Wraeclast/", url);
        }

        [Fact]
        public void WhisperTradeListenerAndMapPortalSafetyGuard_ParseAndGuardDeterministically()
        {
            Assert.True(WhisperTradeListener.TryParseTradeWhisper(
                "BuyerOne",
                "@From BuyerOne: Hi, I would like to buy your Headhunter listed for 5 divine in Conquerors of Wraeclast (stash tab \"Sales\"; position: left 3, top 4)",
                out var req));
            Assert.NotNull(req);
            Assert.Equal("BuyerOne", req.BuyerName);
            Assert.Equal("Headhunter", req.ItemName);
            Assert.Equal(5.0, req.ListedAmount);
            Assert.Equal("Sales", req.StashTabName);
            Assert.Equal(3, req.Left);
            Assert.Equal(4, req.Top);

            // Outgoing @To echoes are never treated as incoming buyer whispers
            Assert.False(WhisperTradeListener.TryParseTradeWhisper("Self", "@To BuyerOne: ty", out _));

            // Pinnacle / No-Revive Portal Safety
            Assert.True(MapPortalSafetyGuard.IsPinnacleNoReviveEncounter(
                areaId: "MapUberBossArbiter", areaName: "The Burning Monolith",
                disablePlayerPortals: true, mapDisablePortalUse: false, mapPinnaclesHave1Portal: true,
                mapContainsPosPortals: 1, deathsInCurrentMap: 0));
            Assert.False(MapPortalSafetyGuard.IsPinnacleNoReviveEncounter(
                areaId: "MapDryPeninsula", areaName: "Dry Peninsula",
                disablePlayerPortals: false, mapDisablePortalUse: false, mapPinnaclesHave1Portal: false,
                mapContainsPosPortals: 6, deathsInCurrentMap: 0));
        }

        [Fact]
        public async Task MarketAppServices_RateLimiterRatesGoldFeesUpgradesAndFlipsWorkDeterministically()
        {
            // 1. Trade2RateLimiter parses policy headers & enforces 429 block
            var limiter = new Trade2RateLimiter();
            using var resp = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            resp.Headers.TryAddWithoutValidation("Retry-After", "2");
            resp.Headers.TryAddWithoutValidation("X-Rate-Limit-Policy", "trade-search-request-limit");
            resp.Headers.TryAddWithoutValidation("X-Rate-Limit-Ip", "5:10:60");
            resp.Headers.TryAddWithoutValidation("X-Rate-Limit-Ip-State", "5:10:0");
            limiter.RecordResponse("trade-search-request-limit", resp.Headers, 429);

            Assert.True(limiter.IsRateLimited);
            Assert.True(limiter.GetBlockedRemainingSeconds() > 0);
            bool acquired = await limiter.TryAcquireTurnAsync("trade-search-request-limit", TimeSpan.FromMilliseconds(50));
            Assert.False(acquired);

            // 2. EconomyRateService offline parse + conversion
            var rates = new EconomyRateService();
            var leagueObj = JObject.Parse("{\"c\":[\"exalted\",\"divine\",\"chaos\"],\"r\":[[0,1,0,0,380,1,380,1,380,1],[0,2,0,0,30,1,30,1,30,1]]}");
            var parsedRates = EconomyRateService.ParseAurecueilExaltRates(leagueObj);
            Assert.Equal(1.0, parsedRates["exalted"]);
            Assert.True(parsedRates["divine"] > 100.0);
            Assert.Equal(380.0, rates.ToExaltedOrbs(1.0, "divine"));

            // 3. CurrencyExchangeGoldFeeService (687 fees)
            Assert.True(CurrencyExchangeGoldFeeService.TryGetPerUnitGoldFee("Divine Orb", out int divFee));
            Assert.True(divFee > 0);
            Assert.True(CurrencyExchangeGoldFeeService.TryGetPerUnitGoldFee("ex", out int exFee));
            Assert.True(exFee > 0);

            // 4. UpgradeEvaluator constraint checks
            var evaluator = new UpgradeEvaluator();
            var charSnap = new MarketCharSnapshot
            {
                Level = 80,
                EternalLifeAllocated = false,
                CombatZoneResPenalty = 60,
                TotalFireRes = 135,
                TotalColdRes = 135,
                TotalLightningRes = 135,
                EffectiveGoldReserveFloor = 30_000,
                ActiveStatWeights = new Dictionary<string, double> { ["EnergyShield"] = 2.0, ["MovementSpeed"] = 4.0 },
                Bankroll = new MarketBankroll { Gold = 500_000, ExaltedOrbs = 200, DivineOrbs = 2 }
            };
            var helmSlot = new MarketEquippedSlot { SlotName = "Head", TradeCategory = "armour.helmet", EquippedScore = 50, MaxUsableInt = 200 };
            var atziri = new Trade2ListingItem
            {
                Id = "atz-1", Name = "Atziri's Disdain", TypeLine = "Gold Circlet", Rarity = "Unique",
                ReqLevel = 60, ReqInt = 60, PriceAmount = 10, PriceCurrency = "exalted", GoldFee = 2000, HideoutToken = "tok"
            };
            var opts = new UpgradeEvaluationOptions { MaxExaltBudget = 100, MaxDivineBudget = 1 };

            Assert.False(evaluator.EvaluateAndRank(charSnap, helmSlot, new[] { atziri }, rates, opts)[0].PassesConstraints);
            charSnap.EternalLifeAllocated = true;
            Assert.True(evaluator.EvaluateAndRank(charSnap, helmSlot, new[] { atziri }, rates, opts)[0].PassesConstraints);

            // 5. FlipScannerService guardrail evaluation
            var scanner = new FlipScannerService();
            var cfg = new FlipGuardrailConfig { MinMarginPct = 25.0, MinProfitEx = 5.0, MaxBankrollPct = 50.0, GoldReserveFloor = 30_000, MaxGoldPerExalt = 5000 };
            var flipGood = scanner.EvaluateListing(
                new Trade2ListingItem { Id = "f1", Name = "Ingenuity", TypeLine = "Utility Belt", PriceAmount = 40, PriceCurrency = "exalted", GoldFee = 3000, HideoutToken = "tok-f1" },
                new FlipTarget { Name = "Ingenuity", Category = "Unique", BaselineMedianEx = 100 },
                rates, charSnap, cfg, secondFloorEx: 95, thirdFloorEx: 100);
            Assert.True(flipGood.PassesGuardrails);
            Assert.True(flipGood.EstimatedNetProfitEx > 40);
        }

        [Fact]
        public async Task LocalTradeProxyServer_EphemeralPortSessionStatusStartAndBoundedStop()
        {
            int port = SuiteTestHelpers.GetFreeTcpPort();
            var trade2 = new Trade2Client();
            var rates = new EconomyRateService();
            using var proxy = new LocalTradeProxyServer(trade2, port, rates);

            proxy.Start();
            Assert.True(proxy.IsRunning);

            using var handler = new HttpClientHandler { UseProxy = false };
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(2) };
            using var resp = await http.GetAsync($"http://127.0.0.1:{port}/api/session/status");
            resp.EnsureSuccessStatusCode();
            string body = await resp.Content.ReadAsStringAsync();
            var json = JObject.Parse(body);
            Assert.True(json["ok"]?.Value<bool>() == true);
            Assert.False(json["authenticated"]?.Value<bool>() ?? true);

            var sw = Stopwatch.StartNew();
            proxy.Stop();
            sw.Stop();

            Assert.False(proxy.IsRunning);
            Assert.True(sw.ElapsedMilliseconds <= 2500, $"LocalTradeProxyServer.Stop() took {sw.ElapsedMilliseconds}ms");
        }

        [Fact]
        public void Poe2AutoCraftingEngine_EvaluateBuiltInMetaArchetypeEx_PricesPoE2_1_0ItemsAccurately()
        {
            // Rending Staff with +3 gems + 91% StaffModAllSpellDamagePosPctFinal -> 35.0 Ex (NOT miscounted as +94 gem levels!)
            double staffEx = Poe2AutoCraftingEngine.EvaluateBuiltInMetaArchetypeEx(
                itemClass: "Staff", baseName: "Rending Staff", gemLevels: 3, staffMoreSpellDmgPct: 91,
                spirit: 0, moveSpeed: 0, totalRes: 0, life: 0, baseEnergyShield: 0,
                castOrAtkSpeed: 0, crit: 0, rarity: 0, affixCount: 4, witchScore: 0, out string staffReason);
            Assert.Equal(35.0, staffEx);
            Assert.Contains("+3 Skills", staffReason);

            // Scholar's Raiment with +49 Spirit + 60% Res -> 18.0 Ex
            double chestEx = Poe2AutoCraftingEngine.EvaluateBuiltInMetaArchetypeEx(
                itemClass: "Body Armour", baseName: "Scholar's Raiment", gemLevels: 0, staffMoreSpellDmgPct: 0,
                spirit: 49, moveSpeed: 0, totalRes: 60, life: 100, baseEnergyShield: 190,
                castOrAtkSpeed: 0, crit: 0, rarity: 0, affixCount: 5, witchScore: 0, out _);
            Assert.Equal(18.0, chestEx);

            // Early-league 25% MS + 65% Res Boots -> 12.0 Ex
            double bootsEx = Poe2AutoCraftingEngine.EvaluateBuiltInMetaArchetypeEx(
                itemClass: "Boots", baseName: "Elaborate Sandals", gemLevels: 0, staffMoreSpellDmgPct: 0,
                spirit: 0, moveSpeed: 25, totalRes: 65, life: 60, baseEnergyShield: 100,
                castOrAtkSpeed: 0, crit: 0, rarity: 0, affixCount: 4, witchScore: 0, out _);
            Assert.Equal(12.0, bootsEx);
        }

        [Fact]
        public void EngraveUncutGem_DespairPlan_UsesEfficiencyAndImpendingDoomInsteadOfCursedGround()
        {
            string root = SuiteTestHelpers.ResolveRepoRoot();
            string src = File.ReadAllText(Path.Combine(root, "ForbiddenRitesSuite", "ForbiddenRitesBot", "Task.EngraveUncutGem.cs"));
            int despairIdx = src.IndexOf("SkillName = \"Despair\"", StringComparison.Ordinal);
            Assert.True(despairIdx >= 0);
            int lineEnd = src.IndexOf('\n', despairIdx);
            string despairLine = src.Substring(despairIdx, (lineEnd > despairIdx ? lineEnd : src.Length) - despairIdx);

            Assert.DoesNotContain("Cursed Ground", despairLine);
            Assert.Contains("Efficiency I", despairLine);
            Assert.Contains("Impending Doom", despairLine);

            // Verify synced BuildProfiles\Witch_ED_Contagion_Lich_1_0.json includes explicit BuildGemPlan without Cursed Ground/Unearth
            string profileJson = File.ReadAllText(Path.Combine(root, "BuildProfiles", "Witch_ED_Contagion_Lich_1_0.json"));
            Assert.Contains("\"BuildGemPlan\"", profileJson);
            Assert.DoesNotContain("Cursed Ground", profileJson);
            Assert.DoesNotContain("\"Unearth\"", profileJson);
            Assert.Contains("\"Efficiency I\"", profileJson);
        }

        [Fact]
        public void Poe2AutoCraftingEngine_EvaluateAllClassMetaArchetypeEx_PricesMartialQuiverArmourAndJewellery()
        {
            // High-DPS Bow
            double bowEx = Poe2AutoCraftingEngine.EvaluateAllClassMetaArchetypeEx(
                itemClass: "Bow", baseName: "Dualstring Bow", gemLevels: 4, staffMoreSpellDmgPct: 0,
                spirit: 0, moveSpeed: 0, totalRes: 0, life: 0, baseEnergyShield: 0,
                castOrAtkSpeed: 16, crit: 0, rarity: 0, affixCount: 5, witchScore: 0,
                localPhysPct: 120, localFlatEle: 0, localAtkSpd: 16, localCritChance: 15,
                attackDmg: 0, flatSpellDmg: 0, baseArmour: 0, baseEvasion: 0, out string bowReason);
            Assert.True(bowEx >= 40.0, $"Expected >= 40 Ex for +4 Bow, got {bowEx}");
            Assert.Contains("+4 Martial", bowReason);

            // Meta Quiver (+2 Proj + AS + Crit)
            double quiverEx = Poe2AutoCraftingEngine.EvaluateAllClassMetaArchetypeEx(
                itemClass: "Quiver", baseName: "Feathered Quiver", gemLevels: 2, staffMoreSpellDmgPct: 0,
                spirit: 0, moveSpeed: 0, totalRes: 0, life: 60, baseEnergyShield: 0,
                castOrAtkSpeed: 12, crit: 24, rarity: 0, affixCount: 5, witchScore: 0,
                localPhysPct: 0, localFlatEle: 0, localAtkSpd: 0, localCritChance: 0,
                attackDmg: 30, flatSpellDmg: 0, baseArmour: 0, baseEvasion: 0, out string qReason);
            Assert.Equal(55.0, quiverEx);
            Assert.Contains("Quiver", qReason);

            // Early-map Evasion Chest
            double evChestEx = Poe2AutoCraftingEngine.EvaluateAllClassMetaArchetypeEx(
                itemClass: "Body Armour", baseName: "Falconer's Jacket", gemLevels: 0, staffMoreSpellDmgPct: 0,
                spirit: 0, moveSpeed: 0, totalRes: 55, life: 80, baseEnergyShield: 0,
                castOrAtkSpeed: 0, crit: 0, rarity: 0, affixCount: 4, witchScore: 0,
                localPhysPct: 0, localFlatEle: 0, localAtkSpd: 0, localCritChance: 0,
                attackDmg: 0, flatSpellDmg: 0, baseArmour: 0, baseEvasion: 850, out _);
            Assert.Equal(6.0, evChestEx);

            // Dynamic sale floors: 3 Ex (< Lv80), 10 Ex (>= Lv80)
            Assert.Equal(3.0, Poe2AutoCraftingEngine.GetDynamicMinSaleFloorEx(67));
            Assert.Equal(10.0, Poe2AutoCraftingEngine.GetDynamicMinSaleFloorEx(85));
            Assert.Equal(3.0, Poe2MarketAndMerchantEngine.GetDynamicMerchantMinExFloor(67));
            Assert.Equal(10.0, Poe2MarketAndMerchantEngine.GetDynamicMerchantMinExFloor(85));
        }

        [Fact]
        public void SelfSufficientEconomyPipeline_OrderNullSafetyAndTier3Gate_AreEnforced()
        {
            string root = SuiteTestHelpers.ResolveRepoRoot();
            string botDir = Path.Combine(root, "ForbiddenRitesSuite", "ForbiddenRitesBot");

            // 1. TownVendorAndStash: Free Doryani Identification runs BEFORE Ange MerchantUI
            string tvSrc = File.ReadAllText(Path.Combine(botDir, "Task.TownVendorAndStash.cs"));
            int idIdx = tvSrc.IndexOf("0b. FREE TOWN IDENTIFICATION FIRST", StringComparison.Ordinal);
            int angeIdx = tvSrc.IndexOf("0c. ANGE MERCHANT UI", StringComparison.Ordinal);
            Assert.True(idIdx > 0 && angeIdx > idIdx, $"Expected Free ID ({idIdx}) before Ange ({angeIdx}).");
            Assert.Contains("IsCrossBuildIdentifyCandidate", tvSrc);
            Assert.Contains("ResolveBestPublicPriceTab", tvSrc);

            // 2. Poe2AutoCraftingEngine: null-safe backpack fallback & Artificer sockName guard
            string craftSrc = File.ReadAllText(Path.Combine(botDir, "Poe2AutoCraftingEngine.cs"));
            Assert.Contains("Pre-Ange socket on '{sockName}'", craftSrc);
            Assert.Contains("GetDynamicMinSaleFloorEx", craftSrc);
            Assert.Contains("IsWeakSlotSelfUpgradeCraftCandidate", craftSrc);

            // 3. Poe2MarketAndMerchantEngine: Tier-3 proxy gated to >= 5 Ex & overflow queue wired
            string mktSrc = File.ReadAllText(Path.Combine(botDir, "Poe2MarketAndMerchantEngine.cs"));
            Assert.Contains("preQuote.ListedPriceEx >= 5.0", mktSrc);
            Assert.Contains("_overflowPublicTabKeys.Add(moveKey)", mktSrc);
            Assert.Contains("dueForMaintenance", mktSrc);
        }

        [Fact]
        public void Poe2MarketAndMerchantEngine_FlipMatchAndAngePlacement_GuardsMagicFalseMatchesAndUsesFastMove()
        {
            string root = SuiteTestHelpers.ResolveRepoRoot();
            string mktSrc = File.ReadAllText(Path.Combine(root, "ForbiddenRitesSuite", "ForbiddenRitesBot", "Poe2MarketAndMerchantEngine.cs"));

            // 1. TryGetFlipRelistEntry must reject Normal/Magic, require Status==PendingRelist, and NOT match bare BaseType
            int flipIdx = mktSrc.IndexOf("private static bool TryGetFlipRelistEntry", StringComparison.Ordinal);
            Assert.True(flipIdx > 0);
            string flipBlock = mktSrc.Substring(flipIdx, Math.Min(1400, mktSrc.Length - flipIdx));
            Assert.Contains("item.Rarity == Rarity.Normal || item.Rarity == Rarity.Magic", flipBlock);
            Assert.Contains("\"PendingRelist\"", flipBlock);
            Assert.DoesNotContain("string.Equals(e.BaseType, baseName", flipBlock);

            // 2. ProcessAngeMerchantUiAsync must guard TabNames bounds, try FastMove first, and guard cursor returns
            Assert.Contains("upperTabs?.TabNames != null && upperTabs.TabNames.Count > 1", mktSrc);
            Assert.Contains("settings.MerchantTabIndex < lowerTabs.TabNames.Count", mktSrc);
            Assert.Contains("var fmRes = mainCtrl.FastMove(moveLocalId);", mktSrc);
            Assert.Contains("Returning stray cursor item", mktSrc);
        }
    }
}
