using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DreamPoeBot.Loki.Game.GameData;
using ForbiddenRitesMarketApp.Models;
using ForbiddenRitesMarketApp.Services;
using ForbiddenRitesSuite.Bot;
using Newtonsoft.Json.Linq;
using Xunit;
using MarketBankroll = ForbiddenRitesMarketApp.Models.StashBankrollSnapshot;
using MarketCharSnapshot = ForbiddenRitesMarketApp.Models.LiveCharacterSnapshot;
using MarketEquippedSlot = ForbiddenRitesMarketApp.Models.EquippedSlotSnapshot;

namespace ForbiddenRitesSuite.Tests
{
    public class EconomyClosedLoopTests
    {
        private sealed class DelegateHttpHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, int, Task<HttpResponseMessage>> _handler;
            private int _callCount;

            public DelegateHttpHandler(Func<HttpRequestMessage, int, Task<HttpResponseMessage>> handler)
            {
                _handler = handler;
            }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                int idx = Interlocked.Increment(ref _callCount);
                return _handler(request, idx);
            }
        }

        [Fact]
        public void Poe2BuildProfileEngine_ResolvesSlotTradeCategoriesAcrossAllArchetypes()
        {
            Assert.Equal("weapon.wand", Poe2BuildProfileEngine.MapItemClassToTrade2Category("Wand"));
            Assert.Equal("weapon.staff", Poe2BuildProfileEngine.MapItemClassToTrade2Category("Staff"));
            Assert.Equal("weapon.warstaff", Poe2BuildProfileEngine.MapItemClassToTrade2Category("Quarterstaff"));
            Assert.Equal("weapon.warstaff", Poe2BuildProfileEngine.MapItemClassToTrade2Category("Warstaff"));
            Assert.Equal("weapon.bow", Poe2BuildProfileEngine.MapItemClassToTrade2Category("Bow"));
            Assert.Equal("weapon.crossbow", Poe2BuildProfileEngine.MapItemClassToTrade2Category("Crossbow"));
            Assert.Equal("weapon.onesword", Poe2BuildProfileEngine.MapItemClassToTrade2Category("One Hand Sword"));
            Assert.Equal("weapon.twomace", Poe2BuildProfileEngine.MapItemClassToTrade2Category("Two Hand Mace"));
            Assert.Equal("weapon.spear", Poe2BuildProfileEngine.MapItemClassToTrade2Category("Spear"));

            // 1. Ranger Bow + Quiver
            var rangerProfile = new BuildProfileDocument { ProfileName = "Ranger", Class = "Ranger", CombatStyle = "Bow" };
            var rangerStage = new BuildProfileStage
            {
                StageName = "Endgame",
                PreferredWeaponClasses = new List<string> { "Bow", "Quiver" },
                PreferredArmourDefense = "Evasion"
            };
            Assert.Equal("weapon.bow", Poe2BuildProfileEngine.ResolveSlotTradeCategory("PrimaryMainHand", null, rangerProfile, rangerStage));
            Assert.Equal("armour.quiver", Poe2BuildProfileEngine.ResolveSlotTradeCategory("PrimaryOffHand", null, rangerProfile, rangerStage));

            // 2. Monk Quarterstaff (2H, empty offhand)
            var monkProfile = new BuildProfileDocument { ProfileName = "Monk", Class = "Monk", CombatStyle = "Quarterstaff" };
            var monkStage = new BuildProfileStage
            {
                StageName = "Endgame",
                PreferredWeaponClasses = new List<string> { "Quarterstaff" },
                PreferredArmourDefense = "Evasion/EnergyShield"
            };
            Assert.Equal("weapon.warstaff", Poe2BuildProfileEngine.ResolveSlotTradeCategory("PrimaryMainHand", null, monkProfile, monkStage));
            Assert.Equal(string.Empty, Poe2BuildProfileEngine.ResolveSlotTradeCategory("PrimaryOffHand", null, monkProfile, monkStage));

            // 3. Mercenary Crossbow (2H, empty offhand)
            var mercProfile = new BuildProfileDocument { ProfileName = "Merc", Class = "Mercenary", CombatStyle = "Crossbow" };
            var mercStage = new BuildProfileStage
            {
                StageName = "Endgame",
                PreferredWeaponClasses = new List<string> { "Crossbow" }
            };
            Assert.Equal("weapon.crossbow", Poe2BuildProfileEngine.ResolveSlotTradeCategory("PrimaryMainHand", null, mercProfile, mercStage));
            Assert.Equal(string.Empty, Poe2BuildProfileEngine.ResolveSlotTradeCategory("PrimaryOffHand", null, mercProfile, mercStage));

            // 4. Warrior TwoHandMace + Shield
            var warriorProfile = new BuildProfileDocument { ProfileName = "Warrior", Class = "Warrior", CombatStyle = "Melee" };
            var warriorStage = new BuildProfileStage
            {
                StageName = "Endgame",
                PreferredWeaponClasses = new List<string> { "Two Hand Mace", "Mace", "Shield" }
            };
            Assert.Equal("weapon.twomace", Poe2BuildProfileEngine.ResolveSlotTradeCategory("PrimaryMainHand", null, warriorProfile, warriorStage));
            Assert.Equal("armour.shield", Poe2BuildProfileEngine.ResolveSlotTradeCategory("PrimaryOffHand", null, warriorProfile, warriorStage));

            // 5. Witch Wand + Focus
            var witchProfile = new BuildProfileDocument { ProfileName = "Witch", Class = "Witch" };
            var witchStage = new BuildProfileStage
            {
                StageName = "Endgame",
                PreferredWeaponClasses = new List<string> { "Wand", "Focus", "Sceptre" },
                SlotMinGates = new Dictionary<string, Dictionary<string, double>>
                {
                    ["Focus"] = new Dictionary<string, double> { ["EnergyShield"] = 250 }
                }
            };
            Assert.Equal("weapon.wand", Poe2BuildProfileEngine.ResolveSlotTradeCategory("PrimaryMainHand", null, witchProfile, witchStage));
            Assert.Equal("armour.focus", Poe2BuildProfileEngine.ResolveSlotTradeCategory("PrimaryOffHand", null, witchProfile, witchStage));
            Assert.Equal("armour.boots", Poe2BuildProfileEngine.ResolveSlotTradeCategory("Boots", null, witchProfile, witchStage));
            Assert.Equal("accessory.amulet", Poe2BuildProfileEngine.ResolveSlotTradeCategory("Neck", null, witchProfile, witchStage));
        }

        [Fact]
        public void Trade2Client_BuildQuery_SupportsMartialWeaponsAttackFiltersAndLeanFallback()
        {
            var bowChar = new MarketCharSnapshot
            {
                Level = 82,
                Dexterity = 220,
                CombatZoneResPenalty = 60,
                TotalFireRes = 135,
                TotalColdRes = 135,
                TotalLightningRes = 135,
                ActiveStatWeights = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
                {
                    ["ProjectileSkillGemLevel"] = 60.0,
                    ["AllAttack"] = 55.0,
                    ["PhysicalDamage"] = 3.8,
                    ["AttackSpeed"] = 4.0,
                    ["CriticalStrikeChance"] = 3.0,
                    ["CriticalStrikeMultiplier"] = 2.6,
                    ["Evasion"] = 2.5,
                    ["Life"] = 2.8
                },
                ActiveSlotMinGates = new Dictionary<string, Dictionary<string, double>>(StringComparer.OrdinalIgnoreCase)
                {
                    ["BodyArmour"] = new Dictionary<string, double> { ["Evasion"] = 900 }
                }
            };

            // Weighted bow query uses physical damage, attack speed, projectile skills, crit (no spell mods)
            var bowSlot = new MarketEquippedSlot { SlotName = "PrimaryMainHand", TradeCategory = "weapon.bow", MaxUsableDex = 200 };
            var bowWeighted = Trade2Client.BuildQuery(bowSlot, 82, 50, bowChar, useWeighted: true);
            string bowWeightedJson = bowWeighted.ToString();
            Assert.Contains("weapon.bow", bowWeightedJson);
            Assert.Contains("explicit.stat_1509134228", bowWeightedJson); // Physical Damage
            Assert.Contains("explicit.stat_210067635", bowWeightedJson);  // Attack Speed
            Assert.Contains("explicit.stat_1202301673", bowWeightedJson); // +Projectile Skills
            Assert.DoesNotContain("explicit.stat_4226189338", bowWeightedJson); // No +Chaos Spell

            // Lean fallback for Quarterstaff / Crossbow emits 2-filter 'and' attack stats
            var qstaffSlot = new MarketEquippedSlot { SlotName = "PrimaryMainHand", TradeCategory = "weapon.warstaff", MaxUsableDex = 150, MaxUsableInt = 150 };
            var qstaffLean = Trade2Client.BuildQuery(qstaffSlot, 80, 30, bowChar, useWeighted: false);
            var leanFilters = (JArray)qstaffLean["query"]!["stats"]![0]!["filters"]!;
            Assert.Equal("and", qstaffLean["query"]!["stats"]![0]!["type"]!.Value<string>());
            Assert.Equal(2, leanFilters.Count);
            Assert.Equal("explicit.stat_1509134228", leanFilters[0]["id"]!.Value<string>());
            Assert.Equal("explicit.stat_210067635", leanFilters[1]["id"]!.Value<string>());

            // Attack-archetype Ring & Amulet omit caster spell mods and accessory.* omits str/dex/int req_filters
            var ringSlot = new MarketEquippedSlot { SlotName = "LeftRing", TradeCategory = "accessory.ring", MaxUsableStr = 100, MaxUsableDex = 150 };
            var ringWeighted = Trade2Client.BuildQuery(ringSlot, 82, 40, bowChar, useWeighted: true);
            Assert.Null(ringWeighted["query"]!["filters"]!["req_filters"]!["filters"]!["dex"]);
            Assert.DoesNotContain("explicit.stat_124131830", ringWeighted.ToString());
            Assert.Contains("explicit.stat_210067635", ringWeighted.ToString());

            // BodyArmour for Evasion build uses ev equipment filter from SlotMinGates and does not force ES
            var chestSlot = new MarketEquippedSlot { SlotName = "Chest", TradeCategory = "armour.chest", MaxUsableDex = 180 };
            var chestQuery = Trade2Client.BuildQuery(chestSlot, 82, 40, bowChar, useWeighted: true);
            var chestEq = chestQuery["query"]!["filters"]!["equipment_filters"]!["filters"]!;
            Assert.Equal(900, chestEq["ev"]!["min"]!.Value<int>());
            Assert.Null(chestEq["es"]);
        }

        [Fact]
        public void ScoringAlignment_EquippedVsCandidate_RePoeNormalizesAndDecomposesResists()
        {
            var stage = new BuildProfileStage
            {
                StageName = "Endgame_CI_Decay_Lich",
                PreferredWeaponClasses = new List<string> { "Wand", "Focus" },
                PreferredArmourDefense = "EnergyShield",
                StatWeights = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
                {
                    ["AllSpell"] = 65.0,
                    ["ChaosSpell"] = 70.0,
                    ["GemLevel"] = 65.0,
                    ["SpellDamage"] = 2.8,
                    ["CastSpeed"] = 2.8,
                    ["EnergyShield"] = 4.2,
                    ["Life"] = 0.0,
                    ["ManaRegeneration"] = 2.8,
                    ["FireResist"] = 3.2,
                    ["ColdResist"] = 3.2,
                    ["LightningResist"] = 3.2,
                    ["AllResist"] = 8.5,
                    ["Intelligence"] = 1.5
                }
            };

            // 1. Parity between EquippedScore (Poe2BuildProfileEngine.ScoreRawStats) and CandidateScore (UpgradeEvaluator.ScoreTrade2ItemMetrics)
            var rawStats = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["LocalBaseEnergyShield"] = 120,
                ["ResistAllElementsPct"] = 15,
                ["FireDamageResistancePct"] = 30,
                ["BaseIntelligence"] = 40
            };

            double equippedScore = Poe2BuildProfileEngine.ScoreRawStats(
                Rarity.Rare,
                itemLevel: 82,
                requiredLevel: 68,
                itemClass: "Body Armour",
                itemName: "Soul Mantle",
                armour: 0,
                evasion: 0,
                energyShield: 500,
                rawStats: rawStats,
                stage: stage);

            var listing = new Trade2ListingItem
            {
                Rarity = "Rare",
                ItemLevel = 82,
                ReqLevel = 68,
                BaseEnergyShield = 500,
                AllMods = new List<string>
                {
                    "+120 to maximum Energy Shield",
                    "+15% to all Elemental Resistances",
                    "+30% to Fire Resistance",
                    "+40 to Intelligence"
                }
            };

            var candidateMetrics = UpgradeEvaluator.ScoreTrade2ItemMetrics(
                listing,
                "armour.chest",
                stage.StatWeights,
                preferredArmourDefenseOverride: "EnergyShield");

            Assert.Equal(equippedScore, candidateMetrics.Score, precision: 2);
            Assert.Equal(45, candidateMetrics.FireRes); // 15 decomposed all-res + 30 fire res
            Assert.Equal(15, candidateMetrics.ColdRes);
            Assert.Equal(15, candidateMetrics.LightRes);

            // 2. RePoE !Rate preservation vs per-minute / 60 normalization
            double rateScore = Poe2BuildProfileEngine.ScoreRawStats(
                Rarity.Rare, 80, 60, "Wand", "W", 0, 0, 0,
                new Dictionary<string, int> { ["ManaRegenerationRatePct"] = 60 },
                stage);
            double baselineNoStats = Poe2BuildProfileEngine.ScoreRawStats(
                Rarity.Rare, 80, 60, "Wand", "W", 0, 0, 0,
                new Dictionary<string, int>(),
                stage);
            // !Rate keeps full 60 * 2.8 = 168.0 (not divided by 60!)
            Assert.Equal(168.0, rateScore - baselineNoStats, precision: 2);

            // LifeRegenerationPerMinute IS normalized by / 60.0
            var regenStage = new BuildProfileStage
            {
                PreferredArmourDefense = "Armour",
                StatWeights = new Dictionary<string, double> { ["LifeRegeneration"] = 3.0 }
            };
            double regenScore = Poe2BuildProfileEngine.ScoreRawStats(
                Rarity.Rare, 80, 60, "Body Armour", "Plate", 500, 0, 0,
                new Dictionary<string, int> { ["BaseLifeRegenerationPerMinute"] = 120 },
                regenStage);
            double regenBase = Poe2BuildProfileEngine.ScoreRawStats(
                Rarity.Rare, 80, 60, "Body Armour", "Plate", 500, 0, 0,
                new Dictionary<string, int>(),
                regenStage);
            Assert.Equal(6.0, regenScore - regenBase, precision: 2); // (120 / 60) * 3.0 = 6.0

            // 3. Giant's Blood 3x martial scaling including Quarterstaff, while Caster & Armour remain 1x
            var qstaffReq = Poe2BuildProfileEngine.GetEffectiveEquipRequirements(50, 70, 70, "Quarterstaff", giantsBloodAllocated: true);
            Assert.Equal((150, 210, 210), qstaffReq);

            var maceReq = Poe2BuildProfileEngine.GetEffectiveEquipRequirements(120, 0, 0, "Two Hand Mace", giantsBloodAllocated: true);
            Assert.Equal((360, 0, 0), maceReq);

            var wandReq = Poe2BuildProfileEngine.GetEffectiveEquipRequirements(0, 0, 110, "Wand", giantsBloodAllocated: true);
            Assert.Equal((0, 0, 110), wandReq);

            // 4. SpiritData is a value-type struct (default non-null) and SlotMinGates works for martial weapons
            DreamPoeBot.Loki.Game.Objects.SpiritData spiritStruct = default;
            Assert.True(typeof(DreamPoeBot.Loki.Game.Objects.SpiritData).IsValueType);
            Assert.Equal(0, spiritStruct.Total);

            var evaluator = new UpgradeEvaluator();
            var bowChar = new MarketCharSnapshot
            {
                Level = 82,
                CombatZoneResPenalty = 60,
                TotalFireRes = 135,
                TotalColdRes = 135,
                TotalLightningRes = 135,
                ActiveStatWeights = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
                {
                    ["PhysicalDamage"] = 3.8,
                    ["AttackSpeed"] = 4.0,
                    ["AllAttack"] = 60.0,
                    ["Evasion"] = 2.5,
                    ["Life"] = 2.5
                },
                ActiveSlotMinGates = new Dictionary<string, Dictionary<string, double>>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Bow"] = new Dictionary<string, double> { ["AllAttack"] = 3, ["AttackSpeed"] = 12 }
                },
                Bankroll = new MarketBankroll { Gold = 200_000, ExaltedOrbs = 100 }
            };
            var bowSlot = new MarketEquippedSlot { SlotName = "PrimaryMainHand", TradeCategory = "weapon.bow", EquippedScore = 100, MaxUsableDex = 200 };
            var weakBow = new Trade2ListingItem
            {
                Id = "bow-weak", Name = "Weak Bow", TypeLine = "Gemini Bow", Rarity = "Rare",
                ItemLevel = 80, ReqLevel = 65, ReqDex = 120, PriceAmount = 10, PriceCurrency = "exalted", GoldFee = 1000,
                AllMods = new List<string> { "+2 to Level of all Projectile Skills", "10% increased Attack Speed" }
            };
            var strongBow = new Trade2ListingItem
            {
                Id = "bow-strong", Name = "Strong Bow", TypeLine = "Gemini Bow", Rarity = "Rare",
                ItemLevel = 82, ReqLevel = 65, ReqDex = 120, PriceAmount = 20, PriceCurrency = "exalted", GoldFee = 1500,
                AllMods = new List<string> { "+4 to Level of all Projectile Skills", "18% increased Attack Speed", "140% increased Physical Damage" }
            };
            var rankedBows = evaluator.EvaluateAndRank(bowChar, bowSlot, new[] { weakBow, strongBow }, new EconomyRateService());
            Assert.False(rankedBows.First(r => r.Listing.Id == "bow-weak").PassesConstraints);
            Assert.True(rankedBows.First(r => r.Listing.Id == "bow-strong").PassesConstraints);
        }

        [Fact]
        public async Task PobReduxMcpClient_EmitsCompleteRawItemText_AndRetriesOnceOnSessionExpiry()
        {
            // 1. Parse Trade2 weapon entry and verify BuildRawItemText output
            var tradeEntry = JObject.Parse(@"{
                ""id"": ""bow-raw-1"",
                ""listing"": { ""price"": { ""amount"": 15, ""currency"": ""exalted"" }, ""fee"": 1200, ""hideout_token"": ""tok-1"" },
                ""item"": {
                    ""name"": ""Tempest Fletcher"",
                    ""typeLine"": ""Gemini Bow"",
                    ""baseType"": ""Gemini Bow"",
                    ""rarity"": ""Rare"",
                    ""ilvl"": 82,
                    ""corrupted"": true,
                    ""sockets"": [ { ""group"": 0, ""attr"": ""S"" }, { ""group"": 0, ""attr"": ""S"" } ],
                    ""requirements"": [ { ""name"": ""Level"", ""values"": [[""72"", 0]] }, { ""name"": ""Dex"", ""values"": [[""185"", 0]] } ],
                    ""properties"": [
                        { ""name"": ""Quality"", ""values"": [[""+20%"", 1]] },
                        { ""name"": ""Physical Damage"", ""values"": [[""100-200"", 1]] },
                        { ""name"": ""Elemental Damage"", ""values"": [[""20-40"", 4], [""10-30"", 5]] },
                        { ""name"": ""Critical Hit Chance"", ""values"": [[""7.50%"", 1]] },
                        { ""name"": ""Attacks per Second"", ""values"": [[""1.50"", 1]] }
                    ],
                    ""explicitMods"": [
                        ""120% increased Physical Damage"",
                        ""+3 to Level of all Projectile Skills""
                    ]
                }
            }");

            var parsed = Trade2Client.ParseListingEntry(tradeEntry);
            Assert.NotNull(parsed);

            string rawText = PobReduxMcpClient.BuildRawItemText(parsed);
            Assert.Contains("Rarity: RARE", rawText);
            Assert.Contains("Quality: +20%", rawText);
            Assert.Contains("Physical Damage: 100-200", rawText);
            Assert.Contains("Elemental Damage: 20-40, 10-30", rawText);
            Assert.Contains("Physical DPS: 225", rawText);
            Assert.Contains("Elemental DPS: 75", rawText);
            Assert.Contains("Critical Hit Chance: 7.50%", rawText);
            Assert.Contains("Attacks per Second: 1.50", rawText);
            Assert.Contains("Sockets: S S", rawText);
            Assert.Contains("Item Level: 82", rawText);
            Assert.Contains("Corrupted", rawText);

            // 2. Session expiry reconnect retry (HTTP 404 on cand 1, JSON-RPC session error on cand 2)
            int initCount = 0;
            int cand1EquipAttempts = 0;
            int cand2EquipAttempts = 0;

            static HttpResponseMessage JsonRpcOk(string innerJson, string sessionHeader = null)
            {
                var wrapper = new JObject
                {
                    ["jsonrpc"] = "2.0",
                    ["id"] = 1,
                    ["result"] = new JObject
                    {
                        ["content"] = new JArray { new JObject { ["type"] = "text", ["text"] = innerJson } }
                    }
                };
                var resp = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(wrapper.ToString(), Encoding.UTF8, "application/json")
                };
                if (!string.IsNullOrEmpty(sessionHeader))
                    resp.Headers.Add("mcp-session-id", sessionHeader);
                return resp;
            }

            var handler = new DelegateHttpHandler(async (req, _) =>
            {
                string reqBody = await req.Content.ReadAsStringAsync();
                var reqJson = JObject.Parse(reqBody);
                string method = reqJson["method"]?.Value<string>() ?? string.Empty;
                string sentSession = req.Headers.TryGetValues("mcp-session-id", out var vals) ? vals.FirstOrDefault() : null;

                if (method == "initialize")
                {
                    int n = Interlocked.Increment(ref initCount);
                    return JsonRpcOk("{}", $"sess-{n}");
                }
                if (method == "notifications/initialized")
                {
                    return new HttpResponseMessage(HttpStatusCode.Accepted);
                }

                string tool = reqJson["params"]?["name"]?.Value<string>() ?? string.Empty;
                if (tool == "checkpoint" || tool == "rollback")
                    return JsonRpcOk("{\"ok\":true}");
                if (tool == "build_summary")
                    return JsonRpcOk("{\"minionDPS\":0}");

                if (tool == "equip_item_raw")
                {
                    string itemText = reqJson["params"]?["arguments"]?["item_text"]?.Value<string>() ?? string.Empty;
                    if (itemText.Contains("CandOne"))
                    {
                        int attempt = Interlocked.Increment(ref cand1EquipAttempts);
                        if (attempt == 1 && sentSession == "sess-1")
                        {
                            return new HttpResponseMessage(HttpStatusCode.NotFound)
                            {
                                Content = new StringContent("Session expired")
                            };
                        }
                        Assert.Equal("sess-2", sentSession);
                        return JsonRpcOk("{\"ok\":true,\"delta\":{\"CombinedDPS\":450}}");
                    }
                    if (itemText.Contains("CandTwo"))
                    {
                        int attempt = Interlocked.Increment(ref cand2EquipAttempts);
                        if (attempt == 1 && sentSession == "sess-2")
                        {
                            var rpcErr = new JObject
                            {
                                ["jsonrpc"] = "2.0",
                                ["id"] = 99,
                                ["error"] = new JObject { ["code"] = -32000, ["message"] = "Invalid or expired MCP session" }
                            };
                            return new HttpResponseMessage(HttpStatusCode.OK)
                            {
                                Content = new StringContent(rpcErr.ToString(), Encoding.UTF8, "application/json")
                            };
                        }
                        Assert.Equal("sess-3", sentSession);
                        return JsonRpcOk("{\"ok\":true,\"delta\":{\"CombinedDPS\":700}}");
                    }
                }

                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            });

            var mcp = new PobReduxMcpClient(handler, () => "test-token", "http://127.0.0.1:7315/mcp");
            var candidates = new List<CandidateUpgradeResult>
            {
                new CandidateUpgradeResult
                {
                    SlotName = "PrimaryMainHand",
                    PassesConstraints = true,
                    Listing = new Trade2ListingItem { Name = "CandOne", TypeLine = "Gemini Bow", Rarity = "Rare", ItemLevel = 80 }
                },
                new CandidateUpgradeResult
                {
                    SlotName = "PrimaryMainHand",
                    PassesConstraints = true,
                    Listing = new Trade2ListingItem { Name = "CandTwo", TypeLine = "Gemini Bow", Rarity = "Rare", ItemLevel = 82 }
                }
            };

            int simulated = await mcp.SimulateTopCandidatesAsync(candidates, maxToSimulate: 5);
            Assert.Equal(2, simulated);
            Assert.Equal(3, initCount);
            Assert.Equal(2, cand1EquipAttempts);
            Assert.Equal(2, cand2EquipAttempts);
            Assert.Contains("+450 DPS", candidates[0].PobSummary);
            Assert.Contains("+700 DPS", candidates[1].PobSummary);
            Assert.Equal("sess-3", mcp.CurrentSessionId);
        }

        [Fact]
        public void Gate2Regressions_ResCappedSymmetricDelta_EmptyCategoryOmission_DefenseForwarding_AndMeleeAmuletHold()
        {
            // (a) Res-capped UpgradeEvaluator.EvaluateAndRank symmetrically adjusts EquippedScore so a strictly superior +30 ES chest passes
            var stage = new BuildProfileStage
            {
                StageName = "Endgame_CI",
                PreferredArmourDefense = "EnergyShield",
                StatWeights = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
                {
                    ["EnergyShield"] = 4.2,
                    ["FireResist"] = 3.2,
                    ["ColdResist"] = 3.2,
                    ["LightningResist"] = 3.2,
                    ["Intelligence"] = 1.5,
                    ["Life"] = 0.0
                }
            };

            double equippedChestScore = Poe2BuildProfileEngine.ScoreRawStats(
                Rarity.Rare, 82, 68, "Body Armour", "Equipped Robe",
                armour: 0, evasion: 0, energyShield: 500,
                rawStats: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
                {
                    ["LocalBaseEnergyShield"] = 100,
                    ["FireDamageResistancePct"] = 35,
                    ["ColdDamageResistancePct"] = 35,
                    ["LightningDamageResistancePct"] = 35
                },
                stage: stage);

            var resCappedChar = new MarketCharSnapshot
            {
                Level = 82,
                CombatZoneResPenalty = 60,
                TotalFireRes = 150,
                TotalColdRes = 150,
                TotalLightningRes = 150,
                PreferredArmourDefense = "EnergyShield",
                ActiveStatWeights = new Dictionary<string, double>(stage.StatWeights, StringComparer.OrdinalIgnoreCase),
                Bankroll = new MarketBankroll { Gold = 200_000, ExaltedOrbs = 100 }
            };

            var chestSlot = new MarketEquippedSlot
            {
                SlotName = "Chest",
                TradeCategory = "armour.chest",
                EquippedScore = Math.Round(equippedChestScore, 1),
                GrantedFireRes = 35,
                GrantedColdRes = 35,
                GrantedLightningRes = 35,
                MaxUsableInt = 200
            };

            var strictlyBetterChest = new Trade2ListingItem
            {
                Id = "chest-plus-30es",
                Name = "Superior Robe",
                TypeLine = "Vile Robe",
                Rarity = "Rare",
                ItemLevel = 82,
                ReqLevel = 68,
                ReqInt = 100,
                BaseEnergyShield = 500,
                PriceAmount = 15,
                PriceCurrency = "exalted",
                GoldFee = 1500,
                HideoutToken = "tok-chest",
                AllMods = new List<string>
                {
                    "+130 to maximum Energy Shield",
                    "+35% to Fire Resistance",
                    "+35% to Cold Resistance",
                    "+35% to Lightning Resistance"
                }
            };

            var evaluator = new UpgradeEvaluator();
            var ranked = evaluator.EvaluateAndRank(resCappedChar, chestSlot, new[] { strictlyBetterChest }, new EconomyRateService());
            Assert.Single(ranked);
            Assert.True(ranked[0].ScoreDelta > 100.0, $"Expected positive ScoreDelta (~126), got {ranked[0].ScoreDelta}");
            Assert.True(ranked[0].PassesConstraints, $"Expected PassesConstraints=true, got: {ranked[0].ConstraintSummary}");

            // (b) 2H Quarterstaff PrimaryOffHand resolves to empty TradeCategory and Trade2Client.BuildQuery omits category filter
            var monkProfile = new BuildProfileDocument { ProfileName = "Monk", Class = "Monk", CombatStyle = "Quarterstaff" };
            var monkStage = new BuildProfileStage
            {
                StageName = "Endgame",
                PreferredWeaponClasses = new List<string> { "Quarterstaff" },
                PreferredArmourDefense = "Evasion/EnergyShield"
            };
            string offHandCat = Poe2BuildProfileEngine.ResolveSlotTradeCategory("PrimaryOffHand", null, monkProfile, monkStage);
            Assert.Equal(string.Empty, offHandCat);

            var emptySlotQuery = Trade2Client.BuildQuery(new MarketEquippedSlot { SlotName = "PrimaryOffHand", TradeCategory = offHandCat }, 80, 20);
            Assert.Null(emptySlotQuery["query"]!["filters"]!["type_filters"]!["filters"]!["category"]);

            // (c) PreferredArmourDefense forwarding on LiveCharacterSnapshot overrides default EnergyShield defense scaling
            var evasionChar = new MarketCharSnapshot
            {
                Level = 80,
                PreferredArmourDefense = "Evasion",
                ActiveStatWeights = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Life"] = 2.5,
                    ["FireResist"] = 3.0,
                    ["ColdResist"] = 3.0,
                    ["LightningResist"] = 3.0,
                    ["Dexterity"] = 1.5
                },
                Bankroll = new MarketBankroll { Gold = 200_000, ExaltedOrbs = 100 }
            };
            var evSlot = new MarketEquippedSlot { SlotName = "Chest", TradeCategory = "armour.chest", EquippedScore = 100, MaxUsableDex = 200 };
            var evChest = new Trade2ListingItem
            {
                Id = "ev-chest", Name = "Evasion Chest", TypeLine = "Sleek Coat", Rarity = "Rare",
                ItemLevel = 80, ReqLevel = 65, ReqDex = 100, BaseEvasion = 600, BaseEnergyShield = 0,
                PriceAmount = 10, PriceCurrency = "exalted", GoldFee = 1000
            };
            var evResult = evaluator.EvaluateAndRank(evasionChar, evSlot, new[] { evChest }, new EconomyRateService())[0];
            // Evasion defense formula: 600 * 0.45 = 270 (vs 600 * 0.10 = 60 if default EnergyShield formula were used)
            // Base = 24 + 120 + 65 = 209; 209 + 270 = 479.0
            Assert.Equal(479.0, evResult.CandidateScore, precision: 1);

            // (d) Melee attack amulet omits explicit.stat_1202301673 (+Projectile Skills) and prioritizes MeleeSkillGemLevel
            var meleeChar = new MarketCharSnapshot
            {
                Level = 82,
                Strength = 300,
                ActiveStatWeights = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
                {
                    ["MeleeSkillGemLevel"] = 65.0,
                    ["AllAttack"] = 60.0,
                    ["PhysicalDamage"] = 4.0,
                    ["AttackSpeed"] = 3.0,
                    ["Life"] = 3.5,
                    ["Strength"] = 2.0
                },
                EquippedSlots = new List<MarketEquippedSlot>
                {
                    new MarketEquippedSlot { SlotName = "PrimaryMainHand", TradeCategory = "weapon.twomace" }
                }
            };
            var amuletQuery = Trade2Client.BuildQuery(
                new MarketEquippedSlot { SlotName = "Neck", TradeCategory = "accessory.amulet" },
                82, 50, meleeChar, useWeighted: true);
            string amuletJson = amuletQuery.ToString();
            Assert.DoesNotContain("explicit.stat_1202301673", amuletJson);
            Assert.Contains("explicit.stat_3482369889", amuletJson);
        }
    }
}
