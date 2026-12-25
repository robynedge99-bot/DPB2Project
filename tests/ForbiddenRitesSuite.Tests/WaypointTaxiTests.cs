using System;
using System.Collections.Generic;
using System.Linq;
using DreamPoeBot.Loki.Game;
using ForbiddenRitesSuite.Bot;
using Xunit;

namespace ForbiddenRitesSuite.Tests
{
    public sealed class WaypointTaxiTests
    {
        [Theory]
        [InlineData("next wp", PartyChatCommandKind.NextWaypoint, "")]
        [InlineData("WP NEXT", PartyChatCommandKind.NextWaypoint, "")]
        [InlineData("  skip wp  ", PartyChatCommandKind.SkipWaypoint, "")]
        [InlineData("wp skip", PartyChatCommandKind.SkipWaypoint, "")]
        [InlineData("prev wp", PartyChatCommandKind.PrevWaypoint, "")]
        [InlineData("wp prev", PartyChatCommandKind.PrevWaypoint, "")]
        [InlineData("wp cancel", PartyChatCommandKind.Cancel, "")]
        [InlineData("wp follow", PartyChatCommandKind.Cancel, "")]
        [InlineData("come", PartyChatCommandKind.Cancel, "")]
        [InlineData("wp status", PartyChatCommandKind.Status, "")]
        [InlineData("wp cemetery", PartyChatCommandKind.GoToWaypoint, "cemetery")]
        [InlineData("wp G1_7", PartyChatCommandKind.GoToWaypoint, "G1_7")]
        [InlineData("%wp ogham", PartyChatCommandKind.GoToWaypoint, "ogham")]
        [InlineData("%ExcelSquire: wp status", PartyChatCommandKind.Status, "")]
        [InlineData("%ExcelSquire: next wp", PartyChatCommandKind.NextWaypoint, "")]
        [InlineData("%ExcelSquire: wp cemetery", PartyChatCommandKind.GoToWaypoint, "cemetery")]
        [InlineData("@From ExcelSquire: next wp", PartyChatCommandKind.NextWaypoint, "")]
        public void TryParseCommand_RecognizesValidCommands(
            string raw,
            PartyChatCommandKind expectedKind,
            string expectedArg)
        {
            bool ok = PartyChatCommandListener.TryParseCommand(raw, out var kind, out var arg);
            Assert.True(ok);
            Assert.Equal(expectedKind, kind);
            Assert.Equal(expectedArg, arg);
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("@To ExcelSquire: next wp")]
        [InlineData("wp ")]
        [InlineData("hello there")]
        [InlineData("where is the wp?")]
        public void TryParseCommand_RejectsInvalidOrNonCommandMessages(string raw)
        {
            bool ok = PartyChatCommandListener.TryParseCommand(raw, out var kind, out _);
            Assert.False(ok);
            Assert.Equal(PartyChatCommandKind.None, kind);
        }

        [Theory]
        [InlineData(LokiPoe.InGameState.ChatPanel.MessageType.Party, "ExcelSquire", "ExcelWitchMe", "ExcelSquire", "next wp", true)]
        [InlineData(LokiPoe.InGameState.ChatPanel.MessageType.Whisper, "excelsquire", "ExcelWitchMe", "ExcelSquire", "wp cemetery", true)]
        [InlineData(LokiPoe.InGameState.ChatPanel.MessageType.Party, "RandomGuy", "ExcelWitchMe", "ExcelSquire", "next wp", false)]
        [InlineData(LokiPoe.InGameState.ChatPanel.MessageType.Party, "ExcelWitchMe", "ExcelWitchMe", "ExcelWitchMe", "next wp", false)]
        [InlineData(LokiPoe.InGameState.ChatPanel.MessageType.Local, "ExcelSquire", "ExcelWitchMe", "ExcelSquire", "next wp", false)]
        [InlineData(LokiPoe.InGameState.ChatPanel.MessageType.Global, "ExcelSquire", "ExcelWitchMe", "ExcelSquire", "next wp", false)]
        [InlineData(LokiPoe.InGameState.ChatPanel.MessageType.Guild, "ExcelSquire", "ExcelWitchMe", "ExcelSquire", "next wp", false)]
        [InlineData(LokiPoe.InGameState.ChatPanel.MessageType.Party, "ExcelSquire", "ExcelWitchMe", "", "next wp", false)]
        public void TryAcceptMessage_EnforcesLeaderSenderAndChannelFilters(
            LokiPoe.InGameState.ChatPanel.MessageType channel,
            string sender,
            string myName,
            string configuredLeader,
            string body,
            bool expectedAccepted)
        {
            bool accepted = PartyChatCommandListener.TryAcceptMessage(
                channel, sender, body, myName, configuredLeader, out var cmd);

            Assert.Equal(expectedAccepted, accepted);
            if (expectedAccepted)
            {
                Assert.NotNull(cmd);
                Assert.Equal(channel, cmd.Channel);
            }
            else
            {
                Assert.Null(cmd);
            }
        }

        [Fact]
        public void BuildTaxiWaypointList_ExcludesLegacyInterludesAndDeduplicatesConsecutiveParents()
        {
            var prev = Poe2CampaignSpeedrunRouter.EnableLegacyInterludeRoutes;
            try
            {
                Poe2CampaignSpeedrunRouter.EnableLegacyInterludeRoutes = false;
                var list = WaypointTaxiTask.BuildTaxiWaypointList();

                Assert.NotEmpty(list);
                Assert.DoesNotContain(list, w =>
                    w.AreaId.StartsWith("P1_", StringComparison.OrdinalIgnoreCase) ||
                    w.AreaId.StartsWith("P2_", StringComparison.OrdinalIgnoreCase) ||
                    w.AreaId.StartsWith("P3_", StringComparison.OrdinalIgnoreCase));

                for (int i = 1; i < list.Count; i++)
                {
                    Assert.False(
                        string.Equals(list[i - 1].AreaId, list[i].AreaId, StringComparison.OrdinalIgnoreCase),
                        $"Consecutive duplicate waypoint '{list[i].AreaId}' at index {i}.");
                }

                // G1_town should carry its canonical name, not "The Riverbank"
                var clearfellTown = list.FirstOrDefault(w => string.Equals(w.AreaId, "G1_town", StringComparison.OrdinalIgnoreCase));
                Assert.NotNull(clearfellTown);
                Assert.Equal("Clearfell Encampment", clearfellTown.AreaName);
            }
            finally
            {
                Poe2CampaignSpeedrunRouter.EnableLegacyInterludeRoutes = prev;
            }
        }

        [Fact]
        public void ResolveTargetWaypoint_HandlesExactStripThePartialParentFallbackAndExcludesBackwardsMatch()
        {
            var cemetery = WaypointTaxiTask.ResolveTargetWaypoint("cemetery");
            Assert.NotNull(cemetery);
            Assert.Equal("G1_7", cemetery.AreaId);
            Assert.Contains("Cemetery", cemetery.AreaName, StringComparison.OrdinalIgnoreCase);

            var grelwoodNoThe = WaypointTaxiTask.ResolveTargetWaypoint("Grelwood");
            Assert.NotNull(grelwoodNoThe);
            Assert.Equal("G1_4", grelwoodNoThe.AreaId);

            var ogham = WaypointTaxiTask.ResolveTargetWaypoint("ogham");
            Assert.NotNull(ogham);
            Assert.StartsWith("G1_", ogham.AreaId, StringComparison.OrdinalIgnoreCase);

            // Non-WP zone "The Red Vale" (G1_5) should fall back to ParentWaypointAreaId "G1_4" (The Grelwood)
            var redVale = WaypointTaxiTask.ResolveTargetWaypoint("The Red Vale");
            Assert.NotNull(redVale);
            Assert.Equal("G1_4", redVale.AreaId);
            Assert.True(redVale.UsedParentFallback);

            // Exact AreaId match
            var byId = WaypointTaxiTask.ResolveTargetWaypoint("G1_7");
            Assert.NotNull(byId);
            Assert.Equal("G1_7", byId.AreaId);

            // Act 5+ hook zone partial match ("oriath")
            var oriath = WaypointTaxiTask.ResolveTargetWaypoint("oriath");
            Assert.NotNull(oriath);
            Assert.Contains("Oriath", oriath.AreaName, StringComparison.OrdinalIgnoreCase);

            // Backwards match must NOT succeed (old FindNodeByAreaNameOrId did trimmed.Contains(n.AreaName))
            var bogus = WaypointTaxiTask.ResolveTargetWaypoint("totally fake Clearfell junk xyz 123");
            Assert.Null(bogus);
        }

        [Fact]
        public void ResolveTargetWaypoint_ExcludesLegacyInterludeZones()
        {
            var p1 = WaypointTaxiTask.ResolveTargetWaypoint("P1_Town");
            var p2 = WaypointTaxiTask.ResolveTargetWaypoint("P2_Town");
            var p3 = WaypointTaxiTask.ResolveTargetWaypoint("P3_Town");
            Assert.Null(p1);
            Assert.Null(p2);
            Assert.Null(p3);
        }

        [Fact]
        public void ResolveRelativeWaypoint_MovesForwardBackwardAndHandlesBounds()
        {
            var list = new List<WaypointTaxiWaypoint>
            {
                new WaypointTaxiWaypoint { AreaId = "G1_town", AreaName = "Clearfell Encampment" },
                new WaypointTaxiWaypoint { AreaId = "G1_2", AreaName = "Clearfell" },
                new WaypointTaxiWaypoint { AreaId = "G1_4", AreaName = "The Grelwood" }
            };

            Assert.Equal("G1_town", WaypointTaxiTask.ResolveRelativeWaypoint(list, "", +1)?.AreaId);
            Assert.Equal("G1_2", WaypointTaxiTask.ResolveRelativeWaypoint(list, "G1_town", +1)?.AreaId);
            Assert.Equal("G1_4", WaypointTaxiTask.ResolveRelativeWaypoint(list, "G1_2", +1)?.AreaId);
            Assert.Null(WaypointTaxiTask.ResolveRelativeWaypoint(list, "G1_4", +1));
            Assert.Equal("G1_2", WaypointTaxiTask.ResolveRelativeWaypoint(list, "G1_4", -1)?.AreaId);
            Assert.Null(WaypointTaxiTask.ResolveRelativeWaypoint(list, "G1_town", -1));
        }

        [Fact]
        public void ResolveRelativeWaypoint_ResolvesNonWaypointCursorViaParentInsteadOfResettingToStart()
        {
            var list = WaypointTaxiTask.BuildTaxiWaypointList();
            var redValeParent = WaypointTaxiTask.ResolveTargetWaypoint("G1_5");
            Assert.NotNull(redValeParent);
            Assert.Equal("G1_4", redValeParent.AreaId);

            var expectedNext = WaypointTaxiTask.ResolveRelativeWaypoint(list, "G1_4", +1);
            var actualNext = WaypointTaxiTask.ResolveRelativeWaypoint(list, "G1_5", +1);
            Assert.NotNull(expectedNext);
            Assert.NotNull(actualNext);
            Assert.Equal(expectedNext.AreaId, actualNext.AreaId);
            Assert.NotEqual("G1_town", actualNext.AreaId);
        }

        [Theory]
        [InlineData("G3_14", "G3_town", 0, false)]
        [InlineData("G3_14", "G3_town", 1499, false)]
        [InlineData("G3_14", "G3_town", 1500, true)]
        [InlineData("G3_16", "G1_2", 0, false)]
        [InlineData("G3_17", "G3_12", 0, false)]
        [InlineData("G3_14", "G3_14", 0, true)]
        [InlineData("G3_16", "G3_14", 0, true)]
        [InlineData("G3_17", "G3_16", 0, true)]
        [InlineData("G1_7", "G1_town", 0, true)]
        public void CheckPastAct3Guard_BlocksWhenNotInPastAct3(string targetAreaId, string currentAreaId, int currentPosX, bool expectedAllowed)
        {
            bool allowed = WaypointTaxiTask.CheckPastAct3Guard(targetAreaId, currentAreaId, out string err, currentPosX);
            Assert.Equal(expectedAllowed, allowed);
            if (!expectedAllowed)
                Assert.Contains("Past Act 3", err, StringComparison.OrdinalIgnoreCase);
            else
                Assert.Equal(string.Empty, err);
        }

        [Fact]
        public void CanStartTaxiToWaypoint_AbortsCleanlyWhenWaypointMissing()
        {
            var unlocked = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "G1_town", "G1_2" };

            Assert.True(WaypointTaxiTask.CanStartTaxiToWaypoint("G1_2", "G1_town", unlocked, out var okErr));
            Assert.Equal(string.Empty, okErr);

            Assert.False(WaypointTaxiTask.CanStartTaxiToWaypoint("G1_7", "G1_town", unlocked, out var missingErr));
            Assert.Contains("not unlocked", missingErr, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void ClearingLocalArea_YieldsToCombatOnlyWhileHostileWithinTimeout()
        {
            Assert.True(WaypointTaxiTask.ShouldYieldToCombatInClearing(hasAliveHostileInRange: true, elapsedSeconds: 2.0, maxClearSeconds: 8.0));
            Assert.False(WaypointTaxiTask.ShouldYieldToCombatInClearing(hasAliveHostileInRange: true, elapsedSeconds: 8.0, maxClearSeconds: 8.0));
            Assert.False(WaypointTaxiTask.ShouldYieldToCombatInClearing(hasAliveHostileInRange: false, elapsedSeconds: 1.0, maxClearSeconds: 8.0));
        }

        [Fact]
        public void WaypointTaxiState_IsTaxiActiveTracksNonIdleState()
        {
            try
            {
                WaypointTaxiTask.ResetRuntimeState();
                Assert.False(WaypointTaxiTask.IsTaxiActive);

                WaypointTaxiTask.SetStateForTests(WaypointTaxiState.WarpingToWaypoint, "G1_7", "Cemetery of the Eternals");
                Assert.True(WaypointTaxiTask.IsTaxiActive);

                WaypointTaxiTask.SetStateForTests(WaypointTaxiState.ClearingLocalArea, "G1_7", "Cemetery of the Eternals");
                Assert.True(WaypointTaxiTask.IsTaxiActive);

                WaypointTaxiTask.ResetRuntimeState();
                Assert.False(WaypointTaxiTask.IsTaxiActive);
            }
            finally
            {
                WaypointTaxiTask.ResetRuntimeState();
            }
        }

        [Fact]
        public void ForbiddenRitesSettings_WaypointTaxiDefaultsAndClamping()
        {
            var s = ForbiddenRitesSettings.Instance;
            bool origEnable = s.EnableWaypointTaxi;
            int origTimeout = s.WaypointTaxiWaitTimeoutSeconds;
            bool origReply = s.WaypointTaxiReplyInPartyChat;
            try
            {
                s.WaypointTaxiWaitTimeoutSeconds = 5;
                Assert.Equal(15, s.WaypointTaxiWaitTimeoutSeconds);

                s.WaypointTaxiWaitTimeoutSeconds = 999;
                Assert.Equal(300, s.WaypointTaxiWaitTimeoutSeconds);

                s.WaypointTaxiWaitTimeoutSeconds = 90;
                Assert.Equal(90, s.WaypointTaxiWaitTimeoutSeconds);
            }
            finally
            {
                s.EnableWaypointTaxi = origEnable;
                s.WaypointTaxiWaitTimeoutSeconds = origTimeout;
                s.WaypointTaxiReplyInPartyChat = origReply;
            }
        }

        [Theory]
        [InlineData(120f, true, 10.0, 10.0, false, false)]   // close enough, never grab stairs
        [InlineData(150f, true, 10.0, 10.0, false, false)]   // boundary <= 150
        [InlineData(180f, true, 0.0, 0.0, false, true)]      // direct move failed beyond 150
        [InlineData(180f, false, 5.0, 0.0, false, false)]    // not far enough for proactive stall (<300)
        [InlineData(1086f, false, 2.4, 0.0, false, false)]   // proactive stall not yet >= 2.5s
        [InlineData(1086f, false, 2.5, 0.0, false, true)]    // Ogham Manor multi-floor proactive trigger
        [InlineData(1086f, true, 5.0, 4.9, true, false)]     // inside 5s cooldown after prior transition
        [InlineData(1086f, true, 5.0, 5.0, true, true)]      // cooldown elapsed
        public void ShouldAttemptSubFloorTransition_EnforcesDistanceStallAndCooldown(
            float distToLeader,
            bool directMoveFailed,
            double noProgressSeconds,
            double sinceLastTransitionSeconds,
            bool hasRanBefore,
            bool expected)
        {
            bool actual = PartyFollowTask.ShouldAttemptSubFloorTransition(
                distToLeader, directMoveFailed, noProgressSeconds, sinceLastTransitionSeconds, hasRanBefore);
            Assert.Equal(expected, actual);
        }

        [Theory]
        [InlineData("Stairs", true)]
        [InlineData("Stairs Down", true)]
        [InlineData("Upper Floor", true)]
        [InlineData("Lower Level", true)]
        [InlineData("Crypt Entrance", true)]
        [InlineData("Balcony", true)]
        [InlineData("Arena", true)]
        [InlineData("Ogham Courtyard", false)]
        [InlineData("Clearfell Encampment", false)]
        [InlineData("", false)]
        public void IsPreferredSubFloorTransitionName_PrioritizesMultiFloorTransitions(string name, bool expected)
        {
            Assert.Equal(expected, PartyFollowTask.IsPreferredSubFloorTransitionName(name));
        }

        [Fact]
        public void IsRecentlyUsedTransition_PreventsImmediatePingPongOnSameStairs()
        {
            var stairsA = new DreamPoeBot.Common.Vector2i(1679, 2989);
            var stairsANear = new DreamPoeBot.Common.Vector2i(1690, 2995);
            var stairsB = new DreamPoeBot.Common.Vector2i(1800, 3100);

            Assert.True(PartyFollowTask.IsRecentlyUsedTransition(stairsANear, stairsA, 4.0));
            Assert.False(PartyFollowTask.IsRecentlyUsedTransition(stairsANear, stairsA, 12.0));
            Assert.False(PartyFollowTask.IsRecentlyUsedTransition(stairsB, stairsA, 2.0));
            Assert.False(PartyFollowTask.IsRecentlyUsedTransition(stairsA, DreamPoeBot.Common.Vector2i.Zero, 1.0));
        }

        [Theory]
        [InlineData(true, false, false, false, false, true)]
        [InlineData(false, true, false, false, false, true)]
        [InlineData(false, false, true, true, false, true)]
        [InlineData(false, false, true, false, true, true)]
        [InlineData(false, false, true, false, false, false)]
        [InlineData(false, false, false, true, true, false)]
        [InlineData(false, false, false, false, false, false)]
        public void ShouldSuppressStationaryStall_CoversSafeHubsAndPartyWaiting(
            bool isEndgameLeagueSubArea,
            bool isEndgameExemptSpecialArea,
            bool isPartyFollowMode,
            bool isWaitingForLeaderOrInvite,
            bool isTaxiActive,
            bool expected)
        {
            Assert.Equal(
                expected,
                LoopWatchdog.ShouldSuppressStationaryStall(
                    isEndgameLeagueSubArea,
                    isEndgameExemptSpecialArea,
                    isPartyFollowMode,
                    isWaitingForLeaderOrInvite,
                    isTaxiActive));
        }

        [Theory]
        [InlineData(false, false, false, true)]
        [InlineData(false, false, true, false)]
        [InlineData(true, false, false, false)]
        [InlineData(false, true, false, false)]
        public void ShouldOpenPortalToTownBeforeWarp_OnlyTriggersInFieldWithoutWaypoint(
            bool isInTown,
            bool isInHideout,
            bool hasNearbyWaypoint,
            bool expected)
        {
            Assert.Equal(
                expected,
                WaypointTaxiTask.ShouldOpenPortalToTownBeforeWarp(isInTown, isInHideout, hasNearbyWaypoint));
        }

        [Fact]
        public void MarketBridgeTeamIpc_EnqueueDequeueAndValidation_WorksCleanly()
        {
            MarketBridgeService.ClearTeamIpcStateForTesting();
            try
            {
                Assert.False(MarketBridgeService.EnqueueTeamCommand(new TeamCommand { Kind = TeamCommandKind.Unknown }, out string badKind));
                Assert.Contains("unknown", badKind, StringComparison.OrdinalIgnoreCase);

                Assert.False(MarketBridgeService.EnqueueTeamCommand(new TeamCommand { Kind = TeamCommandKind.TaxiToWaypoint }, out string missingArea));
                Assert.Contains("areaId", missingArea, StringComparison.OrdinalIgnoreCase);

                var cmd = new TeamCommand
                {
                    RequestId = "req-1",
                    Kind = TeamCommandKind.TaxiToWaypoint,
                    AreaId = "G2_3",
                    LeaderName = "ExcelSquire"
                };
                Assert.True(MarketBridgeService.EnqueueTeamCommand(cmd, out _));
                Assert.True(MarketBridgeService.TryDequeueTeamCommand(out var dequeued));
                Assert.Equal("req-1", dequeued.RequestId);
                Assert.Equal("G2_3", dequeued.AreaId);
                Assert.False(MarketBridgeService.TryDequeueTeamCommand(out _));

                var mapped = WaypointTaxiTask.MapTeamCommandToPartyCommand(dequeued);
                Assert.NotNull(mapped);
                Assert.Equal(PartyChatCommandKind.GoToWaypoint, mapped.Kind);
                Assert.Equal("G2_3", mapped.Argument);
                Assert.Equal("ExcelSquire", mapped.SenderName);
            }
            finally
            {
                MarketBridgeService.ClearTeamIpcStateForTesting();
            }
        }

        [Fact]
        public void MarketBridgeTeamIpc_AuthTokenValidation_AndHeartbeatRoundTrip()
        {
            Assert.True(MarketBridgeService.ValidateTeamAuthToken(null, ""));
            Assert.True(MarketBridgeService.ValidateTeamAuthToken("secret", "secret"));
            Assert.False(MarketBridgeService.ValidateTeamAuthToken("wrong", "secret"));
            Assert.False(MarketBridgeService.ValidateTeamAuthToken("", "secret"));

            MarketBridgeService.ClearTeamIpcStateForTesting();
            try
            {
                MarketBridgeService.UpdatePeerHeartbeat(new TeamPeerState
                {
                    Role = "Leader",
                    CharacterName = "ExcelSquire",
                    AreaId = "G2_5_1",
                    BotRunning = true
                });
                var hb = MarketBridgeService.GetLastPeerHeartbeat();
                Assert.NotNull(hb);
                Assert.True(hb.PeerOnline);
                Assert.Equal("ExcelSquire", hb.CharacterName);
                Assert.Equal("G2_5_1", hb.AreaId);
            }
            finally
            {
                MarketBridgeService.ClearTeamIpcStateForTesting();
            }
        }

        [Fact]
        public void TeamTaxiClient_ShouldRequestTaxiForTarget_ValidatesLoopbackAndLockedWaypoint()
        {
            var target = new Poe2CampaignSpeedrunRouter.SpeedrunNode
            {
                AreaId = "G2_3",
                AreaName = "The Halani Gates",
                ParentWaypointAreaId = "G2_town"
            };
            var unlocked = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "G2_town", "G2_5_1" };

            Assert.True(TeamTaxiClientTask.IsLoopbackBridgeUrl("http://127.0.0.1:17889"));
            Assert.False(TeamTaxiClientTask.IsLoopbackBridgeUrl("http://example.com:17889"));
            Assert.Equal("http://127.0.0.1:17889/api/team/state",
                TeamTaxiClientTask.BuildTeamEndpointUrl("http://127.0.0.1:17889/", "api/team/state"));

            Assert.True(TeamTaxiClientTask.ShouldRequestTaxiForTarget(
                true, true, "http://127.0.0.1:17889", false, "G2_town", target, unlocked, out string wp));
            Assert.Equal("G2_3", wp);

            Assert.False(TeamTaxiClientTask.ShouldRequestTaxiForTarget(
                false, true, "http://127.0.0.1:17889", false, "G2_town", target, unlocked, out _));
            Assert.False(TeamTaxiClientTask.ShouldRequestTaxiForTarget(
                true, true, "http://127.0.0.1:17889", false, "G2_3", target, unlocked, out _));
            Assert.False(TeamTaxiClientTask.ShouldRequestTaxiForTarget(
                true, true, "http://127.0.0.1:17889", true, "G2_town", target, unlocked, out _));

            unlocked.Add("G2_3");
            Assert.False(TeamTaxiClientTask.ShouldRequestTaxiForTarget(
                true, true, "http://127.0.0.1:17889", false, "G2_town", target, unlocked, out _));
        }

        [Fact]
        public void TeamTaxiClient_IsPeerReadyForFastGoTo_RequiresMatchingWaitingPortal()
        {
            var ready = new TeamPeerState
            {
                PeerOnline = true,
                BotRunning = true,
                IsInGame = true,
                CharacterName = "ExcelWitchMe",
                TaxiState = nameof(WaypointTaxiState.WaitingForPassenger),
                TaxiTargetAreaId = "G2_3",
                TaxiRequestId = "req-42",
                PortalOpen = true
            };
            Assert.True(TeamTaxiClientTask.IsPeerReadyForFastGoTo(ready, "G2_3", "req-42"));

            ready.PortalOpen = false;
            Assert.False(TeamTaxiClientTask.IsPeerReadyForFastGoTo(ready, "G2_3", "req-42"));

            ready.PortalOpen = true;
            ready.TaxiTargetAreaId = "G2_6";
            Assert.False(TeamTaxiClientTask.IsPeerReadyForFastGoTo(ready, "G2_3", "req-42"));
        }

        [Theory]
        [InlineData(true, 0.0, true)]
        [InlineData(true, 4.5, true)]
        [InlineData(true, 7.9, true)]
        [InlineData(true, 8.0, false)]
        [InlineData(false, 2.0, false)]
        public void ShouldSuppressFollowAfterTaxiFailure_OnlyHoldsAfterTownFailureWithinCooldown(
            bool failedInTownOrHideout,
            double secondsSinceFailure,
            bool expected)
        {
            Assert.Equal(
                expected,
                WaypointTaxiTask.ShouldSuppressFollowAfterTaxiFailure(failedInTownOrHideout, secondsSinceFailure));
        }

        [Fact]
        public void WaypointFailureBackoff_PreventsRepeatedPortalPingPong()
        {
            try
            {
                WaypointTaxiTask.ClearWaypointFailureBackoff();
                Assert.False(WaypointTaxiTask.IsWaypointOnFailureBackoff("G3_2_1"));

                WaypointTaxiTask.RecordWaypointFailureBackoff("G3_2_1");
                Assert.True(WaypointTaxiTask.IsWaypointOnFailureBackoff("G3_2_1"));
                Assert.False(WaypointTaxiTask.IsWaypointOnFailureBackoff("G3_4"));

                WaypointTaxiTask.ClearWaypointFailureBackoff("G3_2_1");
                Assert.False(WaypointTaxiTask.IsWaypointOnFailureBackoff("G3_2_1"));
            }
            finally
            {
                WaypointTaxiTask.ClearWaypointFailureBackoff();
            }
        }

        [Theory]
        [InlineData(35, "", "", false)]
        [InlineData(0, "You have retrieved the large Soul Core. Return to Jungle Ruins and activate the Stone Altar to gain passage to The Matlan Waterways.", "", false)]
        [InlineData(0, "", "", true)]
        public void ShouldReturnToJungleRuinsForStoneAltar_MatchesState35OrStoneAltarText(
            int questStateId,
            string questStateText,
            string questProgressText,
            bool viaTrackerText)
        {
            var tracker = viaTrackerText
                ? new[] { "Legacy of the Vaal: Return to Jungle Ruins and activate the Stone Altar" }
                : Array.Empty<string>();
            Assert.True(Poe2CampaignSpeedrunRouter.ShouldReturnToJungleRuinsForStoneAltar(
                questStateId, questStateText, questProgressText, tracker));
        }

        [Fact]
        public void ShouldReturnToJungleRuinsForStoneAltar_IgnoresOtherAct3States()
        {
            Assert.False(Poe2CampaignSpeedrunRouter.ShouldReturnToJungleRuinsForStoneAltar(
                20, "Search Jiquani's Machinarium for a small Soul Core", "Search Jiquani's Machinarium",
                new[] { "The Trials of Chaos: Travel to the Temple of Chaos" }));
        }

        [Theory]
        [InlineData("Witch", "Witch", true)]
        [InlineData("witch", "Witch", true)]
        [InlineData("Duelist", "Witch", false)]
        [InlineData("Duelist", "", false)]
        [InlineData("Witch", "", true)]
        [InlineData("Duelist", "Duelist", true)]
        public void IsBuildProfileClassCompatible_BlocksMismatchedClassRespec(
            string charClass,
            string profileClass,
            bool expectedAllowed)
        {
            Assert.Equal(expectedAllowed, AutoAllocatePassivesTask.IsBuildProfileClassCompatible(charClass, profileClass));
        }

        [Theory]
        [InlineData(true, true, false, 0, "ExcelSquire", "ExcelWitchMe", true, false, true, true)]
        [InlineData(true, true, false, 1, "ExcelSquire", "ExcelWitchMe", true, false, true, true)]
        [InlineData(true, true, false, 2, "ExcelSquire", "ExcelWitchMe", true, false, true, false)]
        [InlineData(false, true, false, 0, "ExcelSquire", "ExcelWitchMe", true, false, true, false)]
        [InlineData(true, false, false, 0, "ExcelSquire", "ExcelWitchMe", true, false, true, false)]
        [InlineData(true, true, true, 0, "ExcelSquire", "ExcelWitchMe", true, false, true, false)]
        [InlineData(true, true, false, 0, "ExcelSquire", "ExcelWitchMe", false, false, true, false)]
        [InlineData(true, true, false, 0, "ExcelSquire", "ExcelWitchMe", true, true, true, false)]
        [InlineData(true, true, false, 0, "ExcelSquire", "ExcelWitchMe", true, false, false, false)]
        [InlineData(true, true, false, 0, "ExcelSquire", "ExcelSquire", true, false, true, false)]
        public void ShouldAutoInvitePeer_GuardsLeaderModePartyHostilesAndCooldown(
            bool enableTeamIpc,
            bool isLeaderMode,
            bool isInMap,
            int partyCount,
            string selfName,
            string peerName,
            bool peerOnline,
            bool hasNearbyHostiles,
            bool cooldownElapsed,
            bool expected)
        {
            Assert.Equal(expected, TeamTaxiClientTask.ShouldAutoInvitePeer(
                enableTeamIpc, isLeaderMode, isInMap, partyCount, selfName, peerName, peerOnline, hasNearbyHostiles, cooldownElapsed));
        }

        [Theory]
        [InlineData(780, 1951, 8804, 8804, true)]   // Lich Eternal Life: 40% raw HP + 100% ES -> 89.1% effective >= 45%
        [InlineData(200, 1951, 3000, 8804, false)]  // Hybrid low HP (10%) + 34% ES -> 29.7% effective < 45%
        [InlineData(780, 1951, 1000, 8804, false)]  // ES depleted (11.3% < 25%) + 40% HP -> falls back to 40% < 45%
        [InlineData(300, 727, 14, 14, false)]       // Pure Life character (maxEs < 40% maxHp): 41.2% < 45%
        [InlineData(500, 727, 14, 14, true)]        // Pure Life character healthy: 68.7% >= 45%
        public void ComputeEffectiveVitalPercentForRevive_RespectsHybridEsAndEternalLife(
            int hp, int maxHp, int es, int maxEs, bool expectedCanRevive)
        {
            float eff = ResurrectionTask.ComputeEffectiveVitalPercentForRevive(hp, maxHp, es, maxEs);
            Assert.Equal(expectedCanRevive, eff >= 45f);
        }

        [Fact]
        public void LoopWatchdog_SuppressesStallWhileRevivingAllyAndZonePingPongForFollower()
        {
            Assert.True(LoopWatchdog.ShouldSuppressStationaryStall(
                isEndgameLeagueSubArea: false,
                isEndgameExemptSpecialArea: false,
                isPartyFollowMode: true,
                isWaitingForLeaderOrInvite: false,
                isTaxiActive: false,
                isRevivingAlly: true));

            Assert.True(LoopWatchdog.ShouldSuppressZonePingPong(isPartyFollowMode: true, isTaxiActive: false));
            Assert.False(LoopWatchdog.ShouldSuppressZonePingPong(isPartyFollowMode: true, isTaxiActive: true));
            Assert.False(LoopWatchdog.ShouldSuppressZonePingPong(isPartyFollowMode: false, isTaxiActive: false));
        }

        [Theory]
        [InlineData(true, true, 2.0, 15f, 30f, 0, false)]   // Never in town/hideout
        [InlineData(false, true, 4.0, 28f, 65f, 0, true)]   // Combat zone: exit right at leader's last pos (<42f)
        [InlineData(false, true, 40.0, 28f, 65f, 0, false)] // Stale leader pos (>25s) without FastGo failures
        [InlineData(false, false, 99.0, 999f, 70f, 2, true)] // 2+ failed FastGoToZone attempts -> nearby exit <=95f
        [InlineData(false, false, 99.0, 999f, 120f, 2, false)] // Too far (>95f)
        public void ShouldTakeCombatZoneLeaderExit_MatchesLeaderExitAndFallback(
            bool inTownOrHideout,
            bool hasLastPos,
            double seenAgoSec,
            float distLeader,
            float distSelf,
            int failedAttempts,
            bool expected)
        {
            Assert.Equal(expected, PartyFollowTask.ShouldTakeCombatZoneLeaderExit(
                inTownOrHideout, hasLastPos, seenAgoSec, distLeader, distSelf, failedAttempts));
        }

        [Fact]
        public void ComputeEffectiveFollowDistance_SnapsOntoCoopLiftPlatformWhenOutOfCombat()
        {
            // Out of combat near Trial of Chaos lift -> tighten to 10f so both stand on plinth
            Assert.Equal(10, PartyFollowTask.ComputeEffectiveFollowDistance(80, 18, 100f, 100f, false, nearCoopLiftOrPlatform: true, hasNearbyHostiles: false));
            // During active combat near lift -> preserve ranged 80f (or 50f on rare)
            Assert.Equal(80, PartyFollowTask.ComputeEffectiveFollowDistance(80, 18, 100f, 100f, false, nearCoopLiftOrPlatform: true, hasNearbyHostiles: true));
        }

        [Fact]
        public void BodyguardAggression_DisablesSpeedrunSkipAndSnapsOrReleasesCombatLeash()
        {
            Assert.True(CombatTask.IsCampaignSpeedrunRushForMode(true, BotOperatingMode.SoloCampaignAndMaps));
            Assert.False(CombatTask.IsCampaignSpeedrunRushForMode(true, BotOperatingMode.PartyFollowLeader));
            Assert.False(CombatTask.IsCampaignSpeedrunRushForMode(false, BotOperatingMode.SoloCampaignAndMaps));

            // Out-of-combat shoulder cruise: caps legacy 80f config down to 38f so carry enters rooms with leader
            Assert.Equal(38, PartyFollowTask.ResolveBodyguardFollowLeash(
                baseFollowMax: 80, leaderHealthPct: 100f, nearCoopLiftOrPlatform: false,
                hasHostileNearLeader: false, hasEngageableHostileNearSelf: false));

            // Co-op lift plinth out of combat: stays 10f
            Assert.Equal(10, PartyFollowTask.ResolveBodyguardFollowLeash(
                baseFollowMax: 80, leaderHealthPct: 100f, nearCoopLiftOrPlatform: true,
                hasHostileNearLeader: false, hasEngageableHostileNearSelf: false));

            // Leader engaged around a corner (hostile near leader, none in our LoS/range yet): snap to 24f!
            Assert.Equal(24, PartyFollowTask.ResolveBodyguardFollowLeash(
                baseFollowMax: 80, leaderHealthPct: 100f, nearCoopLiftOrPlatform: false,
                hasHostileNearLeader: true, hasEngageableHostileNearSelf: false));

            // Carry has live targets in range/LoS: widen to >=85f so PartyFollowTask never interrupts casts/dodges
            Assert.Equal(85, PartyFollowTask.ResolveBodyguardFollowLeash(
                baseFollowMax: 38, leaderHealthPct: 100f, nearCoopLiftOrPlatform: false,
                hasHostileNearLeader: true, hasEngageableHostileNearSelf: true));

            // Leader dead during boss fight: widen to >=95f so CombatTask finishes boss before revive
            Assert.Equal(95, PartyFollowTask.ResolveBodyguardFollowLeash(
                baseFollowMax: 38, leaderHealthPct: 0f, nearCoopLiftOrPlatform: false,
                hasHostileNearLeader: true, hasEngageableHostileNearSelf: false));

            // Hidden/damage-immune pilot entities (e.g. Phase-1 Doryani while inside Doryani's Triumph) never block post-kill co-op revive
            Assert.True(ResurrectionTask.IsActiveBossBlockingRevive(true, true, true, 30f, 30f, 150f, isHiddenOrImmune: false));
            Assert.False(ResurrectionTask.IsActiveBossBlockingRevive(true, true, true, 30f, 30f, 150f, isHiddenOrImmune: true));

            // Hideout uses Map Device portals first; Campaign Towns swirl directly via FastGoToZone first (avoiding stale return portals)
            Assert.True(PartyFollowTask.ShouldUsePortalBeforeFastGoToZone(isHideout: true, isTown: false, failedFastGoAttemptsInArea: 0));
            Assert.False(PartyFollowTask.ShouldUsePortalBeforeFastGoToZone(isHideout: false, isTown: true, failedFastGoAttemptsInArea: 0));
            Assert.True(PartyFollowTask.ShouldUsePortalBeforeFastGoToZone(isHideout: false, isTown: true, failedFastGoAttemptsInArea: 1));
            Assert.False(PartyFollowTask.ShouldUsePortalBeforeFastGoToZone(isHideout: false, isTown: false, failedFastGoAttemptsInArea: 2));

            // Act 4 arrival ship disembark transition matching
            Assert.True(PartyFollowTask.IsAct4BoatDisembarkTransition("G4_2_1", "Kedge Bay", "Kedge Bay", "Metadata/Terrain/Transition"));
            Assert.True(PartyFollowTask.IsAct4BoatDisembarkTransition("G4_7", "Isle of Kin", "Shore", "Metadata/Objects/ShipRopeLadderTransition"));
            Assert.False(PartyFollowTask.IsAct4BoatDisembarkTransition("G4_town", "Kingsmarch", "Kingsmarch", "Metadata/Objects/ShipRopeLadder"));
            Assert.False(PartyFollowTask.IsAct4BoatDisembarkTransition("G3_17", "The Black Chambers", "Ziggurat Encampment", "Metadata/Terrain/Transition"));

            // Kingsmarch duplicate off-navmesh ship-deck Makoru/Kanu filter
            Assert.True(TownQuestTask.IsKingsmarchShipInteractablePathReachable(true, 260f));
            Assert.False(TownQuestTask.IsKingsmarchShipInteractablePathReachable(true, float.MaxValue));
            Assert.False(TownQuestTask.IsKingsmarchShipInteractablePathReachable(false, 260f));

            // Never initiate a Waypoint Taxi from inside a field combat zone (e.g. G4_3_1 -> G4_3_2 Singing Caverns)
            var cavernsTarget = new Poe2CampaignSpeedrunRouter.SpeedrunNode { AreaId = "G4_3_2", AreaName = "Singing Caverns" };
            var g4Wps = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "G4_town", "G4_3_1" };
            Assert.False(TeamTaxiClientTask.ShouldRequestTaxiForTarget(
                true, true, "http://127.0.0.1:17892", false, "G4_3_1", cavernsTarget, g4Wps, out _, isInTownOrHideout: false));
            Assert.True(TeamTaxiClientTask.ShouldRequestTaxiForTarget(
                true, true, "http://127.0.0.1:17892", false, "G4_town", cavernsTarget, g4Wps, out _, isInTownOrHideout: true));

            // Disconnected short-distance Boss Arena transition (e.g. Diamora WaterBlockingDoor + AreaTransition 'Arena' at dist=45f <= 150f)
            Assert.True(PartyFollowTask.ShouldAttemptSubFloorTransition(
                distToLeader: 45f, directMoveFailed: true, noProgressSeconds: 0.0,
                sinceLastTransitionSeconds: 10.0, hasRanTransitionBefore: false, hasPreferredArenaOrStairsNearby: true));
            Assert.False(PartyFollowTask.ShouldAttemptSubFloorTransition(
                distToLeader: 45f, directMoveFailed: true, noProgressSeconds: 0.0,
                sinceLastTransitionSeconds: 10.0, hasRanTransitionBefore: false, hasPreferredArenaOrStairsNearby: false));
        }
    }
}
