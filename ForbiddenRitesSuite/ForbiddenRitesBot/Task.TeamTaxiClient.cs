using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using DreamPoeBot.Loki.Bot;
using DreamPoeBot.Loki.Common;
using DreamPoeBot.Loki.Coroutine;
using DreamPoeBot.Loki.Game;
using log4net;
using Newtonsoft.Json;

namespace ForbiddenRitesSuite.Bot
{
    public enum TeamTaxiClientState
    {
        Idle = 0,
        WaitingForPeerPortal,
        SwirlingToPeer,
        TaggingWaypoint
    }

    /// <summary>
    /// Phase 2 autonomous Leader -> Follower silent Waypoint Taxi client task.
    /// NEVER awaits external HttpClient Tasks inside DPB2's Coroutine scheduler.
    /// All HTTP calls are queued into MarketBridgeService's background pump timer.
    /// </summary>
    public sealed class TeamTaxiClientTask : ITask
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();

        private static readonly Stopwatch _heartbeatSw = new Stopwatch();
        private static readonly Stopwatch _pollSw = new Stopwatch();
        private static readonly Stopwatch _stateSw = new Stopwatch();
        private static readonly Stopwatch _autoInviteSw = new Stopwatch();
        private static readonly Dictionary<string, (Stopwatch Sw, double DurationSec)> _areaBackoffs =
            new Dictionary<string, (Stopwatch, double)>(StringComparer.OrdinalIgnoreCase);

        private const double HeartbeatIntervalSeconds = 3.0;
        private const double PollIntervalSeconds = 1.0;
        private const double AutoInviteCooldownSeconds = 15.0;
        private const double PeerWaitTimeoutSeconds = 60.0;
        private const double AreaBackoffSeconds = 30.0;
        private const double AreaRejectedBackoffSeconds = 300.0;
        private const double SwirlTimeoutSeconds = 15.0;
        private const double TagTimeoutSeconds = 10.0;

        public static TeamTaxiClientState State { get; private set; } = TeamTaxiClientState.Idle;
        public static bool IsClientActive => State != TeamTaxiClientState.Idle;
        public static string PendingRequestId { get; private set; } = string.Empty;
        public static string PendingTargetAreaId { get; private set; } = string.Empty;
        public static string PendingPeerCharacterName { get; private set; } = string.Empty;

        public string Name => "TeamTaxiClientTask";
        public string Description => "Autonomously requests silent loopback IPC waypoint taxis from a PartyFollowLeader peer when the next campaign waypoint is locked.";
        public string Author => "Antigravity";
        public string Version => "1.1.0";

        public void Start() => ResetRuntimeState();

        public void Stop() => ResetRuntimeState();

        public void Tick() { }

        public MessageResult Message(Message message) => MessageResult.Unprocessed;

        public Task<LogicResult> Logic(Logic logic) => Task.FromResult(LogicResult.Unprovided);

        public static void ResetRuntimeState()
        {
            State = TeamTaxiClientState.Idle;
            PendingRequestId = string.Empty;
            PendingTargetAreaId = string.Empty;
            PendingPeerCharacterName = string.Empty;
            _stateSw.Reset();
            _pollSw.Reset();
        }

        public static bool IsLoopbackBridgeUrl(string bridgeUrl)
        {
            if (string.IsNullOrWhiteSpace(bridgeUrl))
                return false;

            if (!Uri.TryCreate(bridgeUrl.Trim(), UriKind.Absolute, out var uri))
                return false;

            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
                return false;

            return uri.IsLoopback;
        }

        public static string BuildTeamEndpointUrl(string peerBridgeUrl, string relativePath)
        {
            if (!IsLoopbackBridgeUrl(peerBridgeUrl))
                return string.Empty;

            string baseUrl = peerBridgeUrl.Trim().TrimEnd('/');
            string path = (relativePath ?? string.Empty).Trim();
            if (!path.StartsWith("/", StringComparison.Ordinal))
                path = "/" + path;

            return baseUrl + path;
        }

        public static bool ShouldRequestTaxiForTarget(
            bool enableTeamIpc,
            bool isLeaderMode,
            string peerBridgeUrl,
            bool isInMap,
            string currentAreaId,
            Poe2CampaignSpeedrunRouter.SpeedrunNode targetNode,
            ICollection<string> availableWaypointIds,
            out string requestWpAreaId,
            bool isInTownOrHideout = true)
        {
            requestWpAreaId = string.Empty;
            if (!enableTeamIpc || !isLeaderMode || isInMap || !isInTownOrHideout)
                return false;

            if (!IsLoopbackBridgeUrl(peerBridgeUrl) || targetNode == null)
                return false;

            string candidateWp = !string.IsNullOrWhiteSpace(targetNode.AreaId)
                ? targetNode.AreaId
                : targetNode.ParentWaypointAreaId;

            if (string.IsNullOrWhiteSpace(candidateWp))
                return false;

            if (!string.IsNullOrWhiteSpace(currentAreaId) &&
                string.Equals(currentAreaId, candidateWp, StringComparison.OrdinalIgnoreCase))
                return false;

            if (availableWaypointIds != null &&
                availableWaypointIds.Any(id => string.Equals(id, candidateWp, StringComparison.OrdinalIgnoreCase)))
                return false;

            requestWpAreaId = candidateWp;
            return true;
        }

        public static bool IsPeerReadyForFastGoTo(
            TeamPeerState peerState,
            string expectedWpAreaId,
            string expectedRequestId)
        {
            if (peerState == null || !peerState.PeerOnline || !peerState.BotRunning || !peerState.IsInGame)
                return false;

            if (!string.Equals(peerState.TaxiState, nameof(WaypointTaxiState.WaitingForPassenger), StringComparison.OrdinalIgnoreCase))
                return false;

            if (!peerState.PortalOpen)
                return false;

            if (string.IsNullOrWhiteSpace(peerState.CharacterName))
                return false;

            if (!string.IsNullOrWhiteSpace(expectedWpAreaId) &&
                !string.Equals(peerState.TaxiTargetAreaId, expectedWpAreaId, StringComparison.OrdinalIgnoreCase))
                return false;

            if (!string.IsNullOrWhiteSpace(expectedRequestId) &&
                !string.IsNullOrWhiteSpace(peerState.TaxiRequestId) &&
                !string.Equals(peerState.TaxiRequestId, expectedRequestId, StringComparison.Ordinal))
                return false;

            return true;
        }

        public async Task<bool> Run()
        {
            if (!BotManager.IsRunning || !LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return false;

            var settings = ForbiddenRitesSettings.Instance;
            if (settings == null || !settings.EnableTeamIpc || !IsLoopbackBridgeUrl(settings.TeamPeerBridgeUrl))
            {
                if (IsClientActive)
                    ResetRuntimeState();
                return false;
            }

            if (settings.BotOperatingMode != BotOperatingMode.SoloCampaignAndMaps)
                return false;

            string currentAreaId = string.Empty;
            string currentAreaName = string.Empty;
            bool isMap = false;
            bool isTownOrHideout = false;
            try
            {
                var area = LokiPoe.CurrentWorldArea;
                currentAreaId = area?.Id ?? string.Empty;
                currentAreaName = area?.Name ?? currentAreaId;
                isMap = area != null && area.IsMap;
                isTownOrHideout = area != null && (area.IsTown || area.IsHideoutArea);
            }
            catch { }

            // Refresh our own local team state AND queue background heartbeat push (non-blocking, zero Coroutine await)
            if (!_heartbeatSw.IsRunning || _heartbeatSw.Elapsed.TotalSeconds >= HeartbeatIntervalSeconds)
            {
                _heartbeatSw.Restart();
                QueueLeaderHeartbeat(settings, currentAreaId, currentAreaName, isTownOrHideout);
                string peerStateUrl = BuildTeamEndpointUrl(settings.TeamPeerBridgeUrl, "/api/team/state");
                if (!string.IsNullOrEmpty(peerStateUrl))
                    MarketBridgeService.QueueOutboundPeerStatePoll(peerStateUrl, settings.TeamAuthToken);
            }

            switch (State)
            {
                case TeamTaxiClientState.Idle:
                    if (await TryAutoInvitePeerAsync(settings, isMap))
                        return true;
                    return TryInitiateTaxiRequest(settings, isMap, currentAreaId, isTownOrHideout);

                case TeamTaxiClientState.WaitingForPeerPortal:
                    if (!isTownOrHideout)
                    {
                        Log.InfoFormat("[TeamTaxiClientTask] Left town/hideout while waiting for taxi '{0}'; resuming normal progression.", PendingTargetAreaId);
                        ResetRuntimeState();
                        return false;
                    }
                    return await RunWaitingForPeerPortalAsync(settings);

                case TeamTaxiClientState.SwirlingToPeer:
                    return await RunSwirlingToPeerAsync(currentAreaId);

                case TeamTaxiClientState.TaggingWaypoint:
                    return await RunTaggingWaypointAsync(currentAreaId);

                default:
                    ResetRuntimeState();
                    return false;
            }
        }

        public static bool ShouldAutoInvitePeer(
            bool enableTeamIpc,
            bool isLeaderMode,
            bool isInMap,
            int partyMemberCount,
            string selfCharName,
            string peerCharName,
            bool peerOnline,
            bool hasNearbyHostiles,
            bool cooldownElapsed)
        {
            if (!enableTeamIpc || !isLeaderMode || isInMap || hasNearbyHostiles || !cooldownElapsed)
                return false;
            if (partyMemberCount >= 2)
                return false;
            if (!peerOnline || string.IsNullOrWhiteSpace(peerCharName))
                return false;
            if (!string.IsNullOrWhiteSpace(selfCharName) &&
                string.Equals(selfCharName.Trim(), peerCharName.Trim(), StringComparison.OrdinalIgnoreCase))
                return false;
            return true;
        }

        private async Task<bool> TryAutoInvitePeerAsync(ForbiddenRitesSettings settings, bool isMap)
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return false;

            int partyCount = 0;
            try { partyCount = LokiPoe.InstanceInfo.PartyMembers?.Count ?? 0; } catch { }

            var peer = MarketBridgeService.GetCachedPolledPeerState();
            string peerName = peer?.CharacterName ?? string.Empty;
            bool peerOnline = peer != null && peer.PeerOnline && peer.IsInGame;
            string selfName = LokiPoe.Me?.Name ?? string.Empty;
            bool cooldownElapsed = !_autoInviteSw.IsRunning || _autoInviteSw.Elapsed.TotalSeconds >= AutoInviteCooldownSeconds;

            bool hasNearbyHostiles = false;
            try
            {
                hasNearbyHostiles = LokiPoe.ObjectManager.GetObjectsByType<DreamPoeBot.Loki.Game.Objects.Monster>()
                    .Any(m => m != null && m.IsValid && m.IsAliveHostile && m.Distance <= 45f && !ForbiddenRitesSuite.Routine.ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m));
            }
            catch { }

            if (!ShouldAutoInvitePeer(
                    settings.EnableTeamIpc,
                    settings.BotOperatingMode == BotOperatingMode.SoloCampaignAndMaps,
                    isMap,
                    partyCount,
                    selfName,
                    peerName,
                    peerOnline,
                    hasNearbyHostiles,
                    cooldownElapsed))
            {
                return false;
            }

            _autoInviteSw.Restart();
            try
            {
                var err = LokiPoe.InGameState.SocialUi.InviteToParty(peerName.Trim());
                Log.InfoFormat("[TeamTaxiClientTask] Auto-invited peer '{0}' to party (PartyMembers={1}, Result={2}).",
                    peerName.Trim(), partyCount, err);
                await Coroutine.Sleep(300);
                return err == LokiPoe.InGameState.InviteToPartyResult.None;
            }
            catch (Exception ex)
            {
                Log.WarnFormat("[TeamTaxiClientTask] Auto-invite for '{0}' failed: {1}", peerName, ex.Message);
                return false;
            }
        }

        private bool TryInitiateTaxiRequest(ForbiddenRitesSettings settings, bool isMap, string currentAreaId, bool isInTownOrHideout)
        {
            if (!isInTownOrHideout)
                return false;

            int partyCount = 0;
            try { partyCount = LokiPoe.InstanceInfo.PartyMembers?.Count ?? 0; } catch { }
            if (partyCount < 2)
                return false;

            var targetNode = Poe2CampaignSpeedrunRouter.GetCurrentSpeedrunTarget();
            var availableWps = Poe2CampaignSpeedrunRouter.GetAvailableWaypointAreaIds();

            if (!ShouldRequestTaxiForTarget(
                    settings.EnableTeamIpc,
                    settings.BotOperatingMode == BotOperatingMode.SoloCampaignAndMaps,
                    settings.TeamPeerBridgeUrl,
                    isMap,
                    currentAreaId,
                    targetNode,
                    availableWps,
                    out string targetWpId,
                    isInTownOrHideout))
            {
                return false;
            }

            if (IsAreaOnBackoff(targetWpId))
                return false;

            string cmdUrl = BuildTeamEndpointUrl(settings.TeamPeerBridgeUrl, "/api/team/command");
            string stateUrl = BuildTeamEndpointUrl(settings.TeamPeerBridgeUrl, "/api/team/state");
            if (string.IsNullOrEmpty(cmdUrl) || string.IsNullOrEmpty(stateUrl))
                return false;

            string leaderName = string.Empty;
            try { leaderName = LokiPoe.Me?.Name ?? string.Empty; } catch { }

            string requestId = Guid.NewGuid().ToString("N");
            var cmd = new TeamCommand
            {
                RequestId = requestId,
                Kind = TeamCommandKind.TaxiToWaypoint,
                AreaId = targetWpId,
                LeaderName = leaderName,
                RawArgument = targetWpId
            };

            MarketBridgeService.ClearCachedPolledPeerState();
            MarketBridgeService.QueueOutboundTeamPost(cmdUrl, JsonConvert.SerializeObject(cmd), settings.TeamAuthToken);
            MarketBridgeService.QueueOutboundPeerStatePoll(stateUrl, settings.TeamAuthToken);

            PendingRequestId = requestId;
            PendingTargetAreaId = targetWpId;
            PendingPeerCharacterName = string.Empty;
            State = TeamTaxiClientState.WaitingForPeerPortal;
            _stateSw.Restart();
            _pollSw.Restart();
            Log.InfoFormat("[TeamTaxiClientTask] Queued silent IPC TaxiToWaypoint request '{0}' (req={1}) -> {2}.",
                targetWpId, requestId, settings.TeamPeerBridgeUrl);
            return true;
        }

        private async Task<bool> RunWaitingForPeerPortalAsync(ForbiddenRitesSettings settings)
        {
            if (_stateSw.Elapsed.TotalSeconds >= PeerWaitTimeoutSeconds)
            {
                Log.WarnFormat("[TeamTaxiClientTask] Timed out waiting for peer portal to '{0}' after {1:F1}s; backing off.",
                    PendingTargetAreaId, _stateSw.Elapsed.TotalSeconds);
                SetAreaBackoff(PendingTargetAreaId);
                ResetRuntimeState();
                return false;
            }

            if (!_pollSw.IsRunning || _pollSw.Elapsed.TotalSeconds >= PollIntervalSeconds)
            {
                _pollSw.Restart();
                string stateUrl = BuildTeamEndpointUrl(settings.TeamPeerBridgeUrl, "/api/team/state");
                MarketBridgeService.QueueOutboundPeerStatePoll(stateUrl, settings.TeamAuthToken);
            }

            var peerState = MarketBridgeService.GetCachedPolledPeerState();
            if (peerState != null)
            {
                if (!peerState.PeerOnline || !peerState.BotRunning)
                {
                    Log.WarnFormat("[TeamTaxiClientTask] Peer unavailable or stopped while waiting for '{0}'; backing off.", PendingTargetAreaId);
                    SetAreaBackoff(PendingTargetAreaId);
                    ResetRuntimeState();
                    return false;
                }

                if (!string.IsNullOrWhiteSpace(peerState.LastError) &&
                    string.Equals(peerState.TaxiState, nameof(WaypointTaxiState.Idle), StringComparison.OrdinalIgnoreCase))
                {
                    Log.WarnFormat("[TeamTaxiClientTask] Peer rejected taxi to '{0}': {1}; backing off for {2:F0}s.",
                        PendingTargetAreaId, peerState.LastError, AreaRejectedBackoffSeconds);
                    SetAreaBackoff(PendingTargetAreaId, AreaRejectedBackoffSeconds);
                    ResetRuntimeState();
                    return false;
                }

                if (IsPeerReadyForFastGoTo(peerState, PendingTargetAreaId, PendingRequestId))
                {
                    PendingPeerCharacterName = peerState.CharacterName;
                    State = TeamTaxiClientState.SwirlingToPeer;
                    _stateSw.Restart();
                    Log.InfoFormat("[TeamTaxiClientTask] Peer '{0}' portal ready at '{1}'; swirling via FastGoToZone.",
                        PendingPeerCharacterName, PendingTargetAreaId);
                    return true;
                }
            }

            await Coroutine.Sleep(200);
            return true;
        }

        private async Task<bool> RunSwirlingToPeerAsync(string currentAreaId)
        {
            if (string.Equals(currentAreaId, PendingTargetAreaId, StringComparison.OrdinalIgnoreCase))
            {
                Log.InfoFormat("[TeamTaxiClientTask] Arrived at '{0}'; tagging waypoint.", PendingTargetAreaId);
                State = TeamTaxiClientState.TaggingWaypoint;
                _stateSw.Restart();
                return true;
            }

            if (_stateSw.Elapsed.TotalSeconds >= SwirlTimeoutSeconds)
            {
                Log.WarnFormat("[TeamTaxiClientTask] Swirling to '{0}' via '{1}' timed out; backing off.",
                    PendingTargetAreaId, PendingPeerCharacterName);
                SetAreaBackoff(PendingTargetAreaId);
                ResetRuntimeState();
                return false;
            }

            try
            {
                LokiPoe.InGameState.PartyHud.FastGoToZone(PendingPeerCharacterName);
            }
            catch (Exception ex)
            {
                Log.WarnFormat("[TeamTaxiClientTask] FastGoToZone('{0}') threw: {1}", PendingPeerCharacterName, ex.Message);
            }

            await Coroutine.Sleep(1200);
            return true;
        }

        private async Task<bool> RunTaggingWaypointAsync(string currentAreaId)
        {
            if (!string.Equals(currentAreaId, PendingTargetAreaId, StringComparison.OrdinalIgnoreCase) ||
                _stateSw.Elapsed.TotalSeconds >= TagTimeoutSeconds)
            {
                ResetRuntimeState();
                return false;
            }

            var wp = LokiPoe.ObjectManager.Waypoint;
            if (wp != null && wp.IsValid && wp.IsTargetable)
            {
                if (wp.Distance > 18f)
                {
                    PlayerMoverManager.Current?.MoveTowards(wp.Position);
                    await Coroutine.Sleep(150);
                    return true;
                }

                await Coroutines.InteractWith(wp, false);
                await Coroutine.Sleep(450);
                if (LokiPoe.InGameState.WorldUi.IsOpened)
                {
                    await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.WorldUi.IsOpened, 250, 2, "TeamTaxiClientTask.CloseWp");
                }
                Log.InfoFormat("[TeamTaxiClientTask] Tagged waypoint in '{0}'; silent taxi complete.", PendingTargetAreaId);
                ResetRuntimeState();
                return true;
            }

            await Coroutine.Sleep(250);
            return true;
        }

        private static bool IsAreaOnBackoff(string areaId)
        {
            return !string.IsNullOrWhiteSpace(areaId) &&
                   _areaBackoffs.TryGetValue(areaId, out var entry) &&
                   entry.Sw.Elapsed.TotalSeconds < entry.DurationSec;
        }

        private static void SetAreaBackoff(string areaId, double durationSeconds = AreaBackoffSeconds)
        {
            if (string.IsNullOrWhiteSpace(areaId))
                return;

            if (!_areaBackoffs.TryGetValue(areaId, out var entry))
            {
                entry = (new Stopwatch(), durationSeconds);
            }
            entry.DurationSec = durationSeconds;
            entry.Sw.Restart();
            _areaBackoffs[areaId] = entry;
        }

        private static void QueueLeaderHeartbeat(
            ForbiddenRitesSettings settings,
            string currentAreaId,
            string currentAreaName,
            bool isTownOrHideout)
        {
            try
            {
                var pos = LokiPoe.MyPosition;
                var hb = new TeamPeerState
                {
                    Role = "Leader",
                    CharacterName = LokiPoe.Me?.Name ?? string.Empty,
                    Level = LokiPoe.Me?.Level ?? 0,
                    AreaId = currentAreaId,
                    AreaName = currentAreaName,
                    AreaHash = LokiPoe.LocalData.AreaHash,
                    IsInGame = true,
                    IsInTownOrHideout = isTownOrHideout,
                    IsDead = LokiPoe.Me?.IsDead ?? false,
                    BotRunning = BotManager.IsRunning,
                    TargetSpeedrunAreaId = Poe2CampaignSpeedrunRouter.GetCurrentSpeedrunTarget()?.AreaId ?? string.Empty,
                    PosX = pos.X,
                    PosY = pos.Y,
                    LeaderHpPct = LokiPoe.Me?.HealthPercent ?? 100.0,
                    PeerOnline = true,
                    UpdatedUtc = DateTime.UtcNow
                };

                MarketBridgeService.UpdateLocalTeamState(hb);
                string url = BuildTeamEndpointUrl(settings.TeamPeerBridgeUrl, "/api/team/heartbeat");
                MarketBridgeService.QueueOutboundTeamPost(url, JsonConvert.SerializeObject(hb), settings.TeamAuthToken);
            }
            catch
            {
                // Graceful no-op
            }
        }
    }
}
