using System;
using System.Collections.Generic;
using ForbiddenRitesSuite.Bot;
using Xunit;

namespace ForbiddenRitesSuite.Tests
{
    public class NpcLoopAndRouterGuardTests
    {
        [Fact]
        public void NpcDialogTask_RecordNoPendingGoodbye_TripsCircuitBreakerAndRateLimitsLogs()
        {
            NpcDialogTask.ClearNoPendingGoodbyeHistoryForTests();

            bool tripped1 = NpcDialogTask.RecordNoPendingGoodbye("Renly, Blacksmith", out int count1, out bool log1, nowMsOverride: 1000);
            Assert.False(tripped1);
            Assert.Equal(1, count1);
            Assert.True(log1);

            bool tripped2 = NpcDialogTask.RecordNoPendingGoodbye("Renly", out int count2, out bool log2, nowMsOverride: 2500);
            Assert.True(tripped2);
            Assert.Equal(2, count2);
            Assert.True(log2);

            bool tripped3 = NpcDialogTask.RecordNoPendingGoodbye("Renly", out int count3, out bool log3, nowMsOverride: 3000);
            Assert.True(tripped3);
            Assert.Equal(3, count3);
            Assert.False(log3);

            // After 3s, log is allowed again while still tripped
            bool tripped4 = NpcDialogTask.RecordNoPendingGoodbye("Renly", out int count4, out bool log4, nowMsOverride: 6000);
            Assert.True(tripped4);
            Assert.Equal(4, count4);
            Assert.True(log4);

            // After sliding window expires (20s), count resets
            bool tripped5 = NpcDialogTask.RecordNoPendingGoodbye("Renly", out int count5, out bool log5, nowMsOverride: 30_000);
            Assert.False(tripped5);
            Assert.Equal(1, count5);
            Assert.True(log5);
        }

        [Fact]
        public void TownQuestTask_CircuitBreakerCooldown_BlocksEvenWithFloatingIconAndChangedQuest()
        {
            TownQuestTask.ClearNpcNoPendingCooldownsForTests();

            TownQuestTask.NotifyNpcHadNoPendingTopics("Una", "QuestA", nowMsOverride: 1000);
            // Regular cooldown clears when floating icon is present and quest signature changes
            Assert.False(TownQuestTask.IsNpcOnNoPendingTopicsCooldown("Una", hasFloatingIcon: true, "QuestB", nowMsOverride: 2000));

            // Hard circuit-breaker cooldown blocks regardless of floating icon or quest signature change
            TownQuestTask.NotifyNpcCircuitBreakerCooldown("Una, The Chronicler", nowMsOverride: 2000, durationMs: 60_000);
            Assert.True(TownQuestTask.IsNpcOnNoPendingTopicsCooldown("Una", hasFloatingIcon: true, "QuestB", nowMsOverride: 10_000));
            Assert.True(TownQuestTask.IsNpcOnNoPendingTopicsCooldown("Una", hasFloatingIcon: false, "QuestA", nowMsOverride: 61_999));

            // Unrelated NPC is not blocked
            Assert.False(TownQuestTask.IsNpcOnNoPendingTopicsCooldown("Finn", hasFloatingIcon: true, "QuestB", nowMsOverride: 10_000));

            // Expires cleanly after 60s
            Assert.False(TownQuestTask.IsNpcOnNoPendingTopicsCooldown("Una", hasFloatingIcon: true, "QuestB", nowMsOverride: 62_000));
        }

        [Fact]
        public void SpeedrunRouter_ShouldRouteToAct1TownForTurnIn_SuppressesWhenNpcIsInFieldZone()
        {
            var speakUna = new List<string> { "The Mysterious Shade: Speak to Una" };
            Assert.False(Poe2CampaignSpeedrunRouter.ShouldRouteToAct1TownForTurnIn(speakUna, name => name == "Una"));
            Assert.True(Poe2CampaignSpeedrunRouter.ShouldRouteToAct1TownForTurnIn(speakUna, _ => false));

            var speakRenly = new List<string> { "Finding the Forge: Speak to Renly" };
            Assert.False(Poe2CampaignSpeedrunRouter.ShouldRouteToAct1TownForTurnIn(speakRenly, name => name == "Renly"));
            Assert.True(Poe2CampaignSpeedrunRouter.ShouldRouteToAct1TownForTurnIn(speakRenly, _ => false));

            var speakHooded = new List<string> { "The Mysterious Shade: Talk to the Hooded One" };
            Assert.False(Poe2CampaignSpeedrunRouter.ShouldRouteToAct1TownForTurnIn(speakHooded, name => name == "Hooded One"));
            Assert.True(Poe2CampaignSpeedrunRouter.ShouldRouteToAct1TownForTurnIn(speakHooded, _ => false));

            var returnTown = new List<string> { "The Mysterious Shade: Return to Clearfell Encampment" };
            Assert.True(Poe2CampaignSpeedrunRouter.ShouldRouteToAct1TownForTurnIn(returnTown, _ => true));

            var optionalReward = new List<string> { "Finding the Forge: Renly has offered you a reward. Speak to Renly" };
            Assert.False(Poe2CampaignSpeedrunRouter.ShouldRouteToAct1TownForTurnIn(optionalReward, _ => false));

            var hideoutAnge = new List<string> { "Hideout: Speak to Ange" };
            Assert.False(Poe2CampaignSpeedrunRouter.ShouldRouteToAct1TownForTurnIn(hideoutAnge, _ => false));
        }

        [Fact]
        public void SpeedrunRouter_TransitionGuard_RateLimitsSuppressedBounceLogs()
        {
            var state = new Poe2CampaignSpeedrunRouter.TownFieldTransitionGuardState();
            var townNode = new Poe2CampaignSpeedrunRouter.SpeedrunNode
            {
                AreaId = "G1_town",
                AreaName = "Clearfell Encampment",
                Act = 1,
                IsTown = true
            };
            var questTexts = new List<string> { "The Mysterious Shade: Speak to Una" };

            // First enter G1_town, then transition to G1_6
            Poe2CampaignSpeedrunRouter.ApplyTownFieldTransitionGuard(state, "G1_town", true, townNode, questTexts, nowMs: 0);
            var stayed1 = Poe2CampaignSpeedrunRouter.ApplyTownFieldTransitionGuard(state, "G1_6", false, townNode, questTexts, nowMs: 1000);
            Assert.Equal("G1_6", stayed1.AreaId);
            Assert.Equal("suppress:G1_6->G1_town", state.LastSuppressedLogKey);
            Assert.Equal(1000, state.LastSuppressedLogTimeMs);

            // Second call 500ms later stays suppressed and does NOT bump LastSuppressedLogTimeMs
            var stayed2 = Poe2CampaignSpeedrunRouter.ApplyTownFieldTransitionGuard(state, "G1_6", false, townNode, questTexts, nowMs: 1500);
            Assert.Equal("G1_6", stayed2.AreaId);
            Assert.Equal(1000, state.LastSuppressedLogTimeMs);

            // Call 3500ms later bumps LastSuppressedLogTimeMs
            var stayed3 = Poe2CampaignSpeedrunRouter.ApplyTownFieldTransitionGuard(state, "G1_6", false, townNode, questTexts, nowMs: 4500);
            Assert.Equal("G1_6", stayed3.AreaId);
            Assert.Equal(4500, state.LastSuppressedLogTimeMs);
        }

        [Fact]
        public void SpeedrunRouter_ShouldRouteToTownForTurnIn_CoversActs1To4()
        {
            // Act 2: Asala / Zarka
            var speakAsala = new List<string> { "Trail of Corruption: Speak to Asala" };
            Assert.False(Poe2CampaignSpeedrunRouter.ShouldRouteToTownForTurnIn(2, speakAsala, n => n == "Asala"));
            Assert.True(Poe2CampaignSpeedrunRouter.ShouldRouteToTownForTurnIn(2, speakAsala, _ => false));

            var returnCaravan = new List<string> { "Trail of Corruption: Return to the Ardura Caravan" };
            Assert.True(Poe2CampaignSpeedrunRouter.ShouldRouteToTownForTurnIn(2, returnCaravan, _ => true));

            var speakZarka = new List<string> { "A Crown of Stone: Return to Zarka" };
            Assert.False(Poe2CampaignSpeedrunRouter.ShouldRouteToTownForTurnIn(2, speakZarka, n => n == "Zarka"));
            Assert.True(Poe2CampaignSpeedrunRouter.ShouldRouteToTownForTurnIn(2, speakZarka, _ => false));

            // Act 3: Doryani / Servi
            var speakDoryani = new List<string> { "Legacy of the Vaal: Speak to Doryani" };
            Assert.False(Poe2CampaignSpeedrunRouter.ShouldRouteToTownForTurnIn(3, speakDoryani, n => n == "Doryani"));
            Assert.True(Poe2CampaignSpeedrunRouter.ShouldRouteToTownForTurnIn(3, speakDoryani, _ => false));

            var talkServi = new List<string> { "Secrets in the Dark: Talk to Servi" };
            Assert.False(Poe2CampaignSpeedrunRouter.ShouldRouteToTownForTurnIn(3, talkServi, n => n == "Servi"));
            Assert.True(Poe2CampaignSpeedrunRouter.ShouldRouteToTownForTurnIn(3, talkServi, _ => false));

            // Act 4: Makoru / Kanu / Hooded One / Doryani
            var returnMakoru = new List<string> { "The Search: Return to Makoru" };
            Assert.False(Poe2CampaignSpeedrunRouter.ShouldRouteToTownForTurnIn(4, returnMakoru, n => n == "Makoru"));
            Assert.True(Poe2CampaignSpeedrunRouter.ShouldRouteToTownForTurnIn(4, returnMakoru, _ => false));

            var speakKanu = new List<string> { "The Search: Speak to Kanu" };
            Assert.False(Poe2CampaignSpeedrunRouter.ShouldRouteToTownForTurnIn(4, speakKanu, n => n == "Kanu"));
            Assert.True(Poe2CampaignSpeedrunRouter.ShouldRouteToTownForTurnIn(4, speakKanu, _ => false));

            var speakHooded = new List<string> { "The Search: Speak to the Hooded One" };
            Assert.False(Poe2CampaignSpeedrunRouter.ShouldRouteToTownForTurnIn(4, speakHooded, n => n == "Hooded One"));
            Assert.True(Poe2CampaignSpeedrunRouter.ShouldRouteToTownForTurnIn(4, speakHooded, _ => false));

            // Optional reward and Hideout lines remain excluded across acts
            Assert.False(Poe2CampaignSpeedrunRouter.ShouldRouteToTownForTurnIn(2, new List<string> { "Asala has offered you a reward. Speak to Asala" }, _ => false));
            Assert.False(Poe2CampaignSpeedrunRouter.ShouldRouteToTownForTurnIn(4, new List<string> { "Hideout: Speak to Ange" }, _ => false));
        }

        [Fact]
        public void TownVendorAndStashTask_RecordBlockingUiClose_TripsCircuitBreakerAndRateLimitsLogs()
        {
            TownVendorAndStashTask.ClearBlockingUiCloseHistoryForTests();

            bool t1 = TownVendorAndStashTask.RecordBlockingUiClose("StashUi", out int c1, out bool l1, nowMsOverride: 1000);
            Assert.False(t1);
            Assert.Equal(1, c1);
            Assert.True(l1);

            bool t2 = TownVendorAndStashTask.RecordBlockingUiClose("StashUi", out int c2, out bool l2, nowMsOverride: 2000);
            Assert.False(t2);
            Assert.Equal(2, c2);
            Assert.True(l2);

            bool t3 = TownVendorAndStashTask.RecordBlockingUiClose("StashUi", out int c3, out bool l3, nowMsOverride: 3000);
            Assert.True(t3);
            Assert.Equal(3, c3);
            Assert.True(l3);

            // Within 3s of trip log, repeated logs are suppressed
            bool t4 = TownVendorAndStashTask.RecordBlockingUiClose("StashUi", out int c4, out bool l4, nowMsOverride: 3600);
            Assert.True(t4);
            Assert.Equal(4, c4);
            Assert.False(l4);

            // After 3s, log resumes while breaker stays tripped
            bool t5 = TownVendorAndStashTask.RecordBlockingUiClose("StashUi", out int c5, out bool l5, nowMsOverride: 6200);
            Assert.True(t5);
            Assert.Equal(5, c5);
            Assert.True(l5);

            // Different UI key is tracked independently
            bool tOther = TownVendorAndStashTask.RecordBlockingUiClose("NpcDialogUi", out int cOther, out bool lOther, nowMsOverride: 6300);
            Assert.False(tOther);
            Assert.Equal(1, cOther);
            Assert.True(lOther);

            // After 10s window expires, counter resets cleanly
            bool tReset = TownVendorAndStashTask.RecordBlockingUiClose("StashUi", out int cReset, out bool lReset, nowMsOverride: 20_000);
            Assert.False(tReset);
            Assert.Equal(1, cReset);
            Assert.True(lReset);
        }

        [Fact]
        public void ShouldSkipValleyOfTheTitansKeywordMatch_PreventsAncientVowsLoopAfterFlameRubyOrWhileFindingRelic()
        {
            // Carrying a Clan Relic always allows routing to G2_6 to place it at the Relic Altar
            Assert.False(Poe2CampaignSpeedrunRouter.ShouldSkipValleyOfTheTitansKeywordMatch(
                "Ancient Vows Find another Relic", hasClanRelicInInventory: true, pryTheFlameRubyComplete: true, mysteriousRelicsNeedsFindOnly: true));

            // PryTheFlameRuby complete with no Clan Relic in inventory never loops back into G2_6
            Assert.True(Poe2CampaignSpeedrunRouter.ShouldSkipValleyOfTheTitansKeywordMatch(
                "Ancient Vows You have placed one Relic into the altar but it looks like it can hold one more. Find it.",
                hasClanRelicInInventory: false, pryTheFlameRubyComplete: true, mysteriousRelicsNeedsFindOnly: true));
            Assert.True(Poe2CampaignSpeedrunRouter.ShouldSkipValleyOfTheTitansKeywordMatch(
                "Search Valley of the Titans for Ancient Seals",
                hasClanRelicInInventory: false, pryTheFlameRubyComplete: true, mysteriousRelicsNeedsFindOnly: false));

            // Before PryTheFlameRuby is done, "Find another Relic" / "Ancient Vows" alone skips G2_6
            Assert.True(Poe2CampaignSpeedrunRouter.ShouldSkipValleyOfTheTitansKeywordMatch(
                "Ancient Vows Find another Relic",
                hasClanRelicInInventory: false, pryTheFlameRubyComplete: false, mysteriousRelicsNeedsFindOnly: true));

            // Explicit G2_6 / Ancient Seals / Titan Grotto text still routes to G2_6 before PryTheFlameRuby completes
            Assert.False(Poe2CampaignSpeedrunRouter.ShouldSkipValleyOfTheTitansKeywordMatch(
                "Ancient Vows Search Valley of the Titans for Ancient Seals",
                hasClanRelicInInventory: false, pryTheFlameRubyComplete: false, mysteriousRelicsNeedsFindOnly: true));
            Assert.False(Poe2CampaignSpeedrunRouter.ShouldSkipValleyOfTheTitansKeywordMatch(
                "A Crown of Stone Enter the Titan Grotto",
                hasClanRelicInInventory: false, pryTheFlameRubyComplete: false, mysteriousRelicsNeedsFindOnly: true));

            // Inside Bone Pits (G2_5_2) after PryTheFlameRuby is done, picking up Sun Clan Relic must NOT abort the boss run early.
            Assert.True(Poe2CampaignSpeedrunRouter.ShouldSkipValleyOfTheTitansKeywordMatch(
                "Ancient Vows Place the Sun Clan Relic",
                hasClanRelicInInventory: true, pryTheFlameRubyComplete: true, mysteriousRelicsNeedsFindOnly: false, currentAreaId: "G2_5_2"));
        }

        [Fact]
        public void IsAct2SpokeMismatch_DistinguishesIndependentCaravanSpokes()
        {
            Assert.True(Poe2CampaignSpeedrunRouter.IsAct2SpokeMismatch("G2_6", "G2_5_2"));
            Assert.True(Poe2CampaignSpeedrunRouter.IsAct2SpokeMismatch("G2_6", "G2_4_1"));
            Assert.True(Poe2CampaignSpeedrunRouter.IsAct2SpokeMismatch("G2_7", "G2_5_1"));
            Assert.False(Poe2CampaignSpeedrunRouter.IsAct2SpokeMismatch("G2_6", "G2_7"));
            Assert.False(Poe2CampaignSpeedrunRouter.IsAct2SpokeMismatch("G2_5_1", "G2_5_2"));
            Assert.False(Poe2CampaignSpeedrunRouter.IsAct2SpokeMismatch("G2_town", "G2_5_2"));
            Assert.False(Poe2CampaignSpeedrunRouter.IsAct2SpokeMismatch("G2_1", "G2_5_2"));
        }

        [Fact]
        public void IsAreaBehindSpeedrunTargetCore_RejectsForwardStepOnWrongAct2Spoke()
        {
            var g251 = new Poe2CampaignSpeedrunRouter.SpeedrunNode { Act = 2, StepIndex = 22, AreaId = "G2_5_1" };
            var g252 = new Poe2CampaignSpeedrunRouter.SpeedrunNode { Act = 2, StepIndex = 23, AreaId = "G2_5_2" };
            var g241 = new Poe2CampaignSpeedrunRouter.SpeedrunNode { Act = 2, StepIndex = 24, AreaId = "G2_4_1" };
            var g242 = new Poe2CampaignSpeedrunRouter.SpeedrunNode { Act = 2, StepIndex = 25, AreaId = "G2_4_2" };
            var g26 = new Poe2CampaignSpeedrunRouter.SpeedrunNode { Act = 2, StepIndex = 27, AreaId = "G2_6" };
            var g27 = new Poe2CampaignSpeedrunRouter.SpeedrunNode { Act = 2, StepIndex = 28, AreaId = "G2_7" };

            // Standing in G2_6 (StepIndex 27) and seeing the door to G2_7 (StepIndex 28) while targeting G2_5_2 (StepIndex 23):
            // Must STILL be classified as behind/wrong-spoke so ZoneExplorerTask never enters G2_7 as a forward exit.
            Assert.True(Poe2CampaignSpeedrunRouter.IsAreaBehindSpeedrunTargetCore(g27, g26, g252));
            Assert.True(Poe2CampaignSpeedrunRouter.IsAreaBehindSpeedrunTargetCore(g26, g26, g252));
            Assert.True(Poe2CampaignSpeedrunRouter.IsAreaBehindSpeedrunTargetCore(g242, g241, g252));

            // Matching spoke forward transitions remain valid (false).
            Assert.False(Poe2CampaignSpeedrunRouter.IsAreaBehindSpeedrunTargetCore(g27, g26, g27));
            // When targeting G2_6 itself (e.g. placing a Clan Relic at the Medallion), do not re-enter G2_7.
            Assert.True(Poe2CampaignSpeedrunRouter.IsAreaBehindSpeedrunTargetCore(g27, g26, g26));
            Assert.False(Poe2CampaignSpeedrunRouter.IsAreaBehindSpeedrunTargetCore(g252, g251, g252));
            // Same-spoke parent entry zone still evaluates behind by StepIndex (ZoneExplorerTask guards it via isParentEntryZoneForTarget).
            Assert.True(Poe2CampaignSpeedrunRouter.IsAreaBehindSpeedrunTargetCore(g251, g251, g252));
        }
    }
}
