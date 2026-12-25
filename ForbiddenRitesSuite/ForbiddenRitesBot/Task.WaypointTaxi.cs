using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DreamPoeBot.Loki.Bot;
using DreamPoeBot.Loki.Common;
using DreamPoeBot.Loki.Coroutine;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.Objects;
using log4net;

namespace ForbiddenRitesSuite.Bot
{
    public enum WaypointTaxiState
    {
        Idle = 0,
        WarpingToWaypoint,
        ClearingLocalArea,
        OpeningPortal,
        WaitingForPassenger
    }

    public sealed class WaypointTaxiWaypoint
    {
        public string AreaId { get; set; } = string.Empty;
        public string AreaName { get; set; } = string.Empty;
        public int Act { get; set; }
        public bool IsTown { get; set; }
        public bool UsedParentFallback { get; set; }
        public string RequestedAreaName { get; set; } = string.Empty;
    }

    /// <summary>
    /// Team-chat driven Campaign Waypoint Taxi task (Phase 1 MVP).
    /// Listens for leader commands in party/whisper chat, warps to the requested campaign
    /// waypoint, clears nearby hostiles (yielding to CombatTask), opens a town portal near
    /// the waypoint, and waits for the leader to arrive before returning to Idle.
    /// </summary>
    public sealed class WaypointTaxiTask : ITask
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();
        private const string CursorAppDomainKey = "ForbiddenRites_WaypointTaxi_LastAreaId";
        private const double ClearAreaTimeoutSeconds = 8.0;
        private const float ClearAreaHostileRange = 50f;
        private const float PortalWaypointMinDist = 8f;
        private const float PortalWaypointMaxDist = 14f;
        private const float PassengerArrivalRange = 45f;
        private const double PassengerArrivalDwellSeconds = 1.5;

        private static readonly Stopwatch _stateSw = new Stopwatch();
        private static readonly Stopwatch _warpRetrySw = new Stopwatch();
        private static readonly Stopwatch _portalRetrySw = new Stopwatch();
        private static readonly Stopwatch _passengerDwellSw = new Stopwatch();
        private static readonly Stopwatch _postFailureFollowCooldownSw = new Stopwatch();
        private static readonly Dictionary<string, Stopwatch> _failedWaypointBackoffs =
            new Dictionary<string, Stopwatch>(StringComparer.OrdinalIgnoreCase);
        private static bool _postFailureFollowCooldownFromTown;
        public const double PostFailureFollowCooldownSeconds = 8.0;
        public const double FailedWaypointBackoffSeconds = 300.0;
        private static readonly Random _replyRng = new Random();

        private static string PickReply(params string[] options)
        {
            if (options == null || options.Length == 0)
                return string.Empty;
            return options[_replyRng.Next(options.Length)];
        }
        private static string _lastTaxiAreaId = string.Empty;
        private static bool _portalOpenedForCurrentTrip;

        private static readonly HashSet<string> PastAct3AreaIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "G3_14", // Utzaal (Past)
            "G3_16", // Aggorat (Past)
            "G3_17"  // The Black Chambers (Past)
        };

        public static WaypointTaxiState State { get; private set; } = WaypointTaxiState.Idle;
        public static bool IsTaxiActive => State != WaypointTaxiState.Idle;
        public static string CurrentTargetAreaId { get; private set; } = string.Empty;
        public static string CurrentTargetAreaName { get; private set; } = string.Empty;
        public static string ActiveRequestId { get; private set; } = string.Empty;
        public static bool IsTaxiPortalOpen => _portalOpenedForCurrentTrip;
        public static string LastTaxiError { get; private set; } = string.Empty;

        public static bool IsPostFailureFollowCooldownActive =>
            ShouldSuppressFollowAfterTaxiFailure(
                _postFailureFollowCooldownFromTown,
                _postFailureFollowCooldownSw.IsRunning ? _postFailureFollowCooldownSw.Elapsed.TotalSeconds : double.MaxValue);

        public static bool ShouldSuppressFollowAfterTaxiFailure(
            bool failedInTownOrHideout,
            double secondsSinceFailure,
            double cooldownSeconds = PostFailureFollowCooldownSeconds)
        {
            return failedInTownOrHideout && secondsSinceFailure >= 0.0 && secondsSinceFailure < cooldownSeconds;
        }

        private static void RecordWarpFailureCooldown()
        {
            bool inTownOrHideout = false;
            try
            {
                var curArea = LokiPoe.CurrentWorldArea;
                inTownOrHideout = curArea != null && (curArea.IsTown || curArea.IsHideoutArea);
            }
            catch { }

            if (inTownOrHideout)
            {
                _postFailureFollowCooldownFromTown = true;
                _postFailureFollowCooldownSw.Restart();
                Log.InfoFormat("[WaypointTaxiTask] Warp failed from town/hideout; holding PartyFollowTask swirl for {0:F0}s to avoid ZONE_PINGPONG.",
                    PostFailureFollowCooldownSeconds);
            }
        }

        public static void ClearPostFailureFollowCooldown()
        {
            _postFailureFollowCooldownFromTown = false;
            _postFailureFollowCooldownSw.Reset();
        }

        public static bool IsWaypointOnFailureBackoff(string areaId, double backoffSeconds = FailedWaypointBackoffSeconds)
        {
            return !string.IsNullOrWhiteSpace(areaId) &&
                   _failedWaypointBackoffs.TryGetValue(areaId.Trim(), out var sw) &&
                   sw.IsRunning &&
                   sw.Elapsed.TotalSeconds < backoffSeconds;
        }

        public static void RecordWaypointFailureBackoff(string areaId)
        {
            if (string.IsNullOrWhiteSpace(areaId))
                return;
            string key = areaId.Trim();
            if (!_failedWaypointBackoffs.TryGetValue(key, out var sw))
            {
                sw = new Stopwatch();
                _failedWaypointBackoffs[key] = sw;
            }
            sw.Restart();
        }

        public static void ClearWaypointFailureBackoff(string areaId = null)
        {
            if (string.IsNullOrWhiteSpace(areaId))
                _failedWaypointBackoffs.Clear();
            else
                _failedWaypointBackoffs.Remove(areaId.Trim());
        }

        public static bool ShouldOpenPortalToTownBeforeWarp(bool isInTown, bool isInHideout, bool hasNearbyWaypoint)
        {
            return !isInTown && !isInHideout && !hasNearbyWaypoint;
        }

        public static PartyChatCommand MapTeamCommandToPartyCommand(TeamCommand cmd)
        {
            if (cmd == null)
                return null;

            switch (cmd.Kind)
            {
                case TeamCommandKind.TaxiToWaypoint:
                    return new PartyChatCommand
                    {
                        Kind = PartyChatCommandKind.GoToWaypoint,
                        SenderName = cmd.LeaderName ?? string.Empty,
                        Argument = !string.IsNullOrWhiteSpace(cmd.AreaId) ? cmd.AreaId : (cmd.RawArgument ?? string.Empty),
                        RawMessage = $"[IPC] TaxiToWaypoint:{cmd.AreaId}"
                    };
                case TeamCommandKind.NextWaypoint:
                    return new PartyChatCommand { Kind = PartyChatCommandKind.NextWaypoint, SenderName = cmd.LeaderName ?? string.Empty, RawMessage = "[IPC] NextWaypoint" };
                case TeamCommandKind.PrevWaypoint:
                    return new PartyChatCommand { Kind = PartyChatCommandKind.PrevWaypoint, SenderName = cmd.LeaderName ?? string.Empty, RawMessage = "[IPC] PrevWaypoint" };
                case TeamCommandKind.SkipWaypoint:
                    return new PartyChatCommand { Kind = PartyChatCommandKind.SkipWaypoint, SenderName = cmd.LeaderName ?? string.Empty, RawMessage = "[IPC] SkipWaypoint" };
                case TeamCommandKind.CancelTaxi:
                case TeamCommandKind.FollowNow:
                    return new PartyChatCommand { Kind = PartyChatCommandKind.Cancel, SenderName = cmd.LeaderName ?? string.Empty, RawMessage = $"[IPC] {cmd.Kind}" };
                default:
                    return null;
            }
        }
        public static string LastTaxiAreaId
        {
            get => _lastTaxiAreaId;
            set
            {
                _lastTaxiAreaId = value?.Trim() ?? string.Empty;
                PersistCursorAreaId(_lastTaxiAreaId);
            }
        }

        public string Name => "WaypointTaxiTask";
        public string Description => "Provides campaign waypoint taxi service via party chat commands from the configured leader.";
        public string Author => "Antigravity";
        public string Version => "1.0.0";

        public void Start()
        {
            ResetRuntimeState();
            ClearPostFailureFollowCooldown();
            ClearWaypointFailureBackoff();
            _lastTaxiAreaId = LoadPersistedCursorAreaId();
            PartyChatCommandListener.Reset();
            Log.InfoFormat("[WaypointTaxiTask] Started (Enabled={0}, LastTaxiAreaId='{1}').",
                ForbiddenRitesSettings.Instance.EnableWaypointTaxi, _lastTaxiAreaId);
        }

        public void Stop()
        {
            ResetRuntimeState();
            ClearPostFailureFollowCooldown();
        }

        public void Tick() { }
        public MessageResult Message(Message message) => MessageResult.Unprocessed;
        public Task<LogicResult> Logic(Logic logic) => Task.FromResult(LogicResult.Unprovided);

        public static void ResetRuntimeState()
        {
            State = WaypointTaxiState.Idle;
            CurrentTargetAreaId = string.Empty;
            CurrentTargetAreaName = string.Empty;
            ActiveRequestId = string.Empty;
            _portalOpenedForCurrentTrip = false;
            _stateSw.Reset();
            _warpRetrySw.Reset();
            _portalRetrySw.Reset();
            _passengerDwellSw.Reset();
        }

        /// <summary>
        /// Forces a state transition for tests or recovery without requiring live game state.
        /// </summary>
        public static void SetStateForTests(WaypointTaxiState state, string targetAreaId = "", string targetAreaName = "")
        {
            State = state;
            CurrentTargetAreaId = targetAreaId ?? string.Empty;
            CurrentTargetAreaName = targetAreaName ?? string.Empty;
            _portalOpenedForCurrentTrip = false;
            _stateSw.Restart();
        }

        public static bool IsPastAct3AreaId(string areaId)
        {
            return !string.IsNullOrWhiteSpace(areaId) && PastAct3AreaIds.Contains(areaId.Trim());
        }

        public static bool IsInPastAct3(string currentAreaId, int currentPosX = 0)
        {
            if (IsPastAct3AreaId(currentAreaId))
                return true;

            return !string.IsNullOrWhiteSpace(currentAreaId) &&
                   string.Equals(currentAreaId.Trim(), "G3_town", StringComparison.OrdinalIgnoreCase) &&
                   currentPosX >= 1500;
        }

        public static bool CheckPastAct3Guard(string targetAreaId, string currentAreaId, out string errorMessage, int currentPosX = 0)
        {
            if (IsPastAct3AreaId(targetAreaId) && !IsInPastAct3(currentAreaId, currentPosX))
            {
                errorMessage = $"Cannot taxi to Past Act 3 area '{targetAreaId}' while not in Past Act 3 (use Time Portal first).";
                return false;
            }
            errorMessage = string.Empty;
            return true;
        }

        public static bool ShouldYieldToCombatInClearing(
            bool hasAliveHostileInRange,
            double elapsedSeconds,
            double maxClearSeconds = ClearAreaTimeoutSeconds)
        {
            return hasAliveHostileInRange && elapsedSeconds < maxClearSeconds;
        }

        public static bool CanStartTaxiToWaypoint(
            string targetAreaId,
            string currentAreaId,
            ISet<string> availableWaypointAreaIds,
            out string errorMessage,
            int currentPosX = 0)
        {
            if (string.IsNullOrWhiteSpace(targetAreaId))
            {
                errorMessage = "Target waypoint AreaId is empty.";
                return false;
            }

            if (!CheckPastAct3Guard(targetAreaId, currentAreaId, out errorMessage, currentPosX))
                return false;

            if (availableWaypointAreaIds == null || !availableWaypointAreaIds.Contains(targetAreaId.Trim()))
            {
                errorMessage = $"Waypoint '{targetAreaId}' is not unlocked on this character.";
                return false;
            }

            errorMessage = string.Empty;
            return true;
        }

        public static string StripLeadingThe(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return string.Empty;

            string trimmed = name.Trim();
            if (trimmed.StartsWith("The ", StringComparison.OrdinalIgnoreCase))
                return trimmed.Substring(4).Trim();
            return trimmed;
        }

        /// <summary>
        /// Builds the ordered, deduplicated list of campaign waypoints from active route nodes
        /// (excluding legacy P1_/P2_/P3_ Interludes).
        /// </summary>
        public static IReadOnlyList<WaypointTaxiWaypoint> BuildTaxiWaypointList(
            IReadOnlyList<Poe2CampaignSpeedrunRouter.SpeedrunNode> routeNodes = null)
        {
            var source = routeNodes ?? Poe2CampaignSpeedrunRouter.GetActiveCampaignRouteNodes();
            var result = new List<WaypointTaxiWaypoint>();
            var indexByWpId = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (var node in source)
            {
                if (node == null || Poe2CampaignSpeedrunRouter.IsLegacyInterludeNode(node))
                    continue;

                string wpId = !string.IsNullOrWhiteSpace(node.ParentWaypointAreaId)
                    ? node.ParentWaypointAreaId.Trim()
                    : node.AreaId?.Trim();

                if (string.IsNullOrWhiteSpace(wpId))
                    continue;

                if (result.Count > 0 &&
                    string.Equals(result[result.Count - 1].AreaId, wpId, StringComparison.OrdinalIgnoreCase))
                {
                    // Prefer the canonical node whose AreaId equals the waypoint AreaId for display metadata
                    if (string.Equals(node.AreaId?.Trim(), wpId, StringComparison.OrdinalIgnoreCase))
                    {
                        var last = result[result.Count - 1];
                        last.AreaName = string.IsNullOrWhiteSpace(node.AreaName) ? wpId : node.AreaName.Trim();
                        last.Act = node.Act;
                        last.IsTown = node.IsTown;
                    }
                    continue;
                }

                bool isCanonicalNode = string.Equals(node.AreaId?.Trim(), wpId, StringComparison.OrdinalIgnoreCase);
                var wp = new WaypointTaxiWaypoint
                {
                    AreaId = wpId,
                    AreaName = isCanonicalNode && !string.IsNullOrWhiteSpace(node.AreaName)
                        ? node.AreaName.Trim()
                        : wpId,
                    Act = node.Act,
                    IsTown = isCanonicalNode && node.IsTown
                };

                if (indexByWpId.TryGetValue(wpId, out int earlierIdx))
                {
                    // Reuse metadata from an earlier canonical node if available, keeping route order intact
                    var earlier = result[earlierIdx];
                    if (!isCanonicalNode && !string.IsNullOrWhiteSpace(earlier.AreaName))
                    {
                        wp.AreaName = earlier.AreaName;
                        wp.Act = earlier.Act;
                        wp.IsTown = earlier.IsTown;
                    }
                }
                else
                {
                    indexByWpId[wpId] = result.Count;
                }

                result.Add(wp);
            }

            // Second pass: ensure every entry uses canonical AreaName if its own node exists anywhere in source
            var canonicalById = new Dictionary<string, Poe2CampaignSpeedrunRouter.SpeedrunNode>(StringComparer.OrdinalIgnoreCase);
            foreach (var node in source)
            {
                if (node == null || Poe2CampaignSpeedrunRouter.IsLegacyInterludeNode(node) || string.IsNullOrWhiteSpace(node.AreaId))
                    continue;
                string id = node.AreaId.Trim();
                if (!canonicalById.ContainsKey(id))
                    canonicalById[id] = node;
            }

            foreach (var wp in result)
            {
                if (canonicalById.TryGetValue(wp.AreaId, out var cn))
                {
                    if (!string.IsNullOrWhiteSpace(cn.AreaName))
                        wp.AreaName = cn.AreaName.Trim();
                    wp.Act = cn.Act;
                    wp.IsTown = cn.IsTown;
                }
            }

            return result;
        }

        /// <summary>
        /// Resolves a user-supplied area name or AreaId against active campaign route nodes only.
        /// Priority: exact AreaId/AreaName -> strip leading "The " exact -> AreaName.Contains(input).
        /// Falls back to ParentWaypointAreaId when the matched zone does not have its own waypoint.
        /// </summary>
        public static WaypointTaxiWaypoint ResolveTargetWaypoint(
            string input,
            IReadOnlyList<Poe2CampaignSpeedrunRouter.SpeedrunNode> routeNodes = null)
        {
            if (string.IsNullOrWhiteSpace(input))
                return null;

            string trimmed = input.Trim();
            string strippedInput = StripLeadingThe(trimmed);
            var source = (routeNodes ?? Poe2CampaignSpeedrunRouter.GetActiveCampaignRouteNodes())
                .Where(n => n != null && !Poe2CampaignSpeedrunRouter.IsLegacyInterludeNode(n))
                .ToList();

            if (source.Count == 0)
                return null;

            // 1. Exact AreaId match
            var matched = source.FirstOrDefault(n =>
                !string.IsNullOrWhiteSpace(n.AreaId) &&
                string.Equals(n.AreaId.Trim(), trimmed, StringComparison.OrdinalIgnoreCase));

            // 2. Exact AreaName match
            matched ??= source.FirstOrDefault(n =>
                !string.IsNullOrWhiteSpace(n.AreaName) &&
                string.Equals(n.AreaName.Trim(), trimmed, StringComparison.OrdinalIgnoreCase));

            // 3. Exact match after stripping leading "The "
            if (matched == null && !string.IsNullOrWhiteSpace(strippedInput))
            {
                matched = source.FirstOrDefault(n =>
                    !string.IsNullOrWhiteSpace(n.AreaName) &&
                    string.Equals(StripLeadingThe(n.AreaName), strippedInput, StringComparison.OrdinalIgnoreCase));
            }

            // 4. Forward partial match: AreaName.Contains(input) (never input.Contains(AreaName)!)
            if (matched == null && !string.IsNullOrWhiteSpace(strippedInput))
            {
                matched = source
                    .Where(n => !string.IsNullOrWhiteSpace(n.AreaName) &&
                                (n.AreaName.Contains(trimmed, StringComparison.OrdinalIgnoreCase) ||
                                 StripLeadingThe(n.AreaName).Contains(strippedInput, StringComparison.OrdinalIgnoreCase)))
                    .OrderBy(n => n.AreaName.StartsWith(trimmed, StringComparison.OrdinalIgnoreCase) ||
                                  StripLeadingThe(n.AreaName).StartsWith(strippedInput, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                    .ThenBy(n => n.AreaName.Length)
                    .FirstOrDefault();
            }

            if (matched == null)
                return null;

            string wpId = !string.IsNullOrWhiteSpace(matched.ParentWaypointAreaId)
                ? matched.ParentWaypointAreaId.Trim()
                : matched.AreaId?.Trim();

            if (string.IsNullOrWhiteSpace(wpId))
                return null;

            bool usedFallback = !string.Equals(matched.AreaId?.Trim(), wpId, StringComparison.OrdinalIgnoreCase);
            var wpNode = usedFallback
                ? source.FirstOrDefault(n => !string.IsNullOrWhiteSpace(n.AreaId) &&
                                             string.Equals(n.AreaId.Trim(), wpId, StringComparison.OrdinalIgnoreCase))
                : matched;

            return new WaypointTaxiWaypoint
            {
                AreaId = wpId,
                AreaName = !string.IsNullOrWhiteSpace(wpNode?.AreaName) ? wpNode.AreaName.Trim() : wpId,
                Act = wpNode?.Act ?? matched.Act,
                IsTown = wpNode?.IsTown ?? false,
                UsedParentFallback = usedFallback,
                RequestedAreaName = matched.AreaName?.Trim() ?? string.Empty
            };
        }

        public static WaypointTaxiWaypoint ResolveRelativeWaypoint(
            IReadOnlyList<WaypointTaxiWaypoint> waypoints,
            string cursorAreaId,
            int offset,
            IReadOnlyList<Poe2CampaignSpeedrunRouter.SpeedrunNode> routeNodes = null)
        {
            if (waypoints == null || waypoints.Count == 0)
                return null;

            int idx = -1;
            string effectiveCursor = cursorAreaId?.Trim() ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(effectiveCursor))
            {
                for (int i = 0; i < waypoints.Count; i++)
                {
                    if (string.Equals(waypoints[i].AreaId, effectiveCursor, StringComparison.OrdinalIgnoreCase))
                    {
                        idx = i;
                        break;
                    }
                }

                // If cursor is a non-WP zone (e.g. G1_5), resolve to its ParentWaypointAreaId before falling back.
                if (idx < 0)
                {
                    var resolved = ResolveTargetWaypoint(effectiveCursor, routeNodes);
                    if (resolved != null && !string.IsNullOrWhiteSpace(resolved.AreaId))
                    {
                        for (int i = 0; i < waypoints.Count; i++)
                        {
                            if (string.Equals(waypoints[i].AreaId, resolved.AreaId, StringComparison.OrdinalIgnoreCase))
                            {
                                idx = i;
                                break;
                            }
                        }
                    }
                }
            }

            if (idx < 0)
            {
                return offset >= 0 ? waypoints[0] : waypoints[waypoints.Count - 1];
            }

            int targetIdx = idx + offset;
            if (targetIdx < 0 || targetIdx >= waypoints.Count)
                return null;

            return waypoints[targetIdx];
        }

        public async Task<bool> Run()
        {
            if (!BotManager.IsRunning || !LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return false;

            var settings = ForbiddenRitesSettings.Instance;
            try
            {
                var curArea = LokiPoe.CurrentWorldArea;
                MarketBridgeService.UpdateLocalTeamState(new TeamPeerState
                {
                    Role = "Follower",
                    CharacterName = LokiPoe.Me?.Name ?? string.Empty,
                    Level = LokiPoe.Me?.Level ?? 0,
                    AreaId = curArea?.Id ?? string.Empty,
                    AreaName = curArea?.Name ?? string.Empty,
                    AreaHash = LokiPoe.LocalData.AreaHash,
                    IsInGame = true,
                    IsInTownOrHideout = curArea != null && (curArea.IsTown || curArea.IsHideoutArea),
                    IsDead = LokiPoe.Me?.IsDead ?? false,
                    BotRunning = BotManager.IsRunning,
                    PeerOnline = true,
                    UpdatedUtc = DateTime.UtcNow
                });
            }
            catch { }

            if (!settings.EnableWaypointTaxi)
            {
                if (IsTaxiActive)
                    ResetRuntimeState();
                return false;
            }

            // Always poll silent loopback IPC commands even if party chat taxi replies are muted
            while (MarketBridgeService.TryDequeueTeamCommand(out var ipcCmd))
            {
                var mapped = MapTeamCommandToPartyCommand(ipcCmd);
                if (mapped != null)
                {
                    ActiveRequestId = ipcCmd.RequestId ?? string.Empty;
                    LastTaxiError = string.Empty;
                    await HandleCommandAsync(mapped, settings, allowChatReply: false);
                }
            }

            // Always poll party/whisper chat independently of TradeSellerMode
            PartyChatCommandListener.PollCommands();

            while (PartyChatCommandListener.TryDequeue(out var cmd))
            {
                await HandleCommandAsync(cmd, settings, allowChatReply: settings.WaypointTaxiReplyInPartyChat);
            }

            if (!IsTaxiActive)
                return false;

            string currentAreaId = string.Empty;
            string currentAreaName = string.Empty;
            try
            {
                currentAreaId = LokiPoe.CurrentWorldArea?.Id ?? string.Empty;
                currentAreaName = LokiPoe.CurrentWorldArea?.Name ?? currentAreaId;
            }
            catch { }

            switch (State)
            {
                case WaypointTaxiState.WarpingToWaypoint:
                    return await RunWarpingToWaypointAsync(currentAreaId, currentAreaName, settings);

                case WaypointTaxiState.ClearingLocalArea:
                    return RunClearingLocalArea(currentAreaId, settings);

                case WaypointTaxiState.OpeningPortal:
                    return await RunOpeningPortalAsync(currentAreaId, currentAreaName, settings);

                case WaypointTaxiState.WaitingForPassenger:
                    return await RunWaitingForPassengerAsync(currentAreaId, settings);

                default:
                    ResetRuntimeState();
                    return false;
            }
        }

        private async Task HandleCommandAsync(PartyChatCommand cmd, ForbiddenRitesSettings settings, bool allowChatReply)
        {
            if (cmd == null)
                return;

            string currentAreaId = string.Empty;
            try { currentAreaId = LokiPoe.CurrentWorldArea?.Id ?? string.Empty; } catch { }

            switch (cmd.Kind)
            {
                case PartyChatCommandKind.Cancel:
                    Log.InfoFormat("[WaypointTaxiTask] Cancel/follow command '{0}' received from '{1}'. Returning to Idle.", cmd.RawMessage, cmd.SenderName);
                    ClearPostFailureFollowCooldown();
                    ResetRuntimeState();
                    if (allowChatReply)
                        await PartyChatCommandListener.SendPartyReplyAsync(PickReply("kk coming back", "omw back to you", "alright following"));
                    return;

                case PartyChatCommandKind.Status:
                {
                    string areaLabel = string.Empty;
                    try { areaLabel = LokiPoe.CurrentWorldArea?.Name ?? currentAreaId; } catch { areaLabel = currentAreaId; }
                    string statusMsg = IsTaxiActive
                        ? (State == WaypointTaxiState.WaitingForPassenger
                            ? PickReply($"at {CurrentTargetAreaName} waiting for you", $"still at {CurrentTargetAreaName}")
                            : PickReply($"heading to {CurrentTargetAreaName} rn", $"omw to {CurrentTargetAreaName}"))
                        : PickReply($"chilling in {areaLabel}, ready when you are", $"all good in {areaLabel}, lmk where next");
                    if (allowChatReply)
                        await PartyChatCommandListener.SendPartyReplyAsync(statusMsg);
                    return;
                }

                case PartyChatCommandKind.NextWaypoint:
                case PartyChatCommandKind.SkipWaypoint:
                case PartyChatCommandKind.PrevWaypoint:
                {
                    var list = BuildTaxiWaypointList();
                    string cursor = cmd.Kind == PartyChatCommandKind.SkipWaypoint && !string.IsNullOrWhiteSpace(CurrentTargetAreaId)
                        ? CurrentTargetAreaId
                        : (!string.IsNullOrWhiteSpace(LastTaxiAreaId) ? LastTaxiAreaId : currentAreaId);

                    int offset = cmd.Kind == PartyChatCommandKind.PrevWaypoint ? -1 : 1;
                    var target = ResolveRelativeWaypoint(list, cursor, offset);
                    if (target == null)
                    {
                        LastTaxiError = offset > 0 ? "No next waypoint available" : "No previous waypoint available";
                        if (allowChatReply)
                            await PartyChatCommandListener.SendPartyReplyAsync(
                                offset > 0
                                    ? PickReply("no more wps after this one", "thats the last wp i got")
                                    : PickReply("nothing before this wp", "already at the start"));
                        return;
                    }
                    await StartTaxiTripAsync(target, currentAreaId, allowChatReply);
                    return;
                }

                case PartyChatCommandKind.GoToWaypoint:
                {
                    var target = ResolveTargetWaypoint(cmd.Argument);
                    if (target == null)
                    {
                        LastTaxiError = $"Unknown waypoint '{cmd.Argument}'";
                        if (allowChatReply)
                            await PartyChatCommandListener.SendPartyReplyAsync(
                                PickReply($"hmm not sure which zone '{cmd.Argument}' is", $"couldn't find '{cmd.Argument}'"));
                        return;
                    }
                    await StartTaxiTripAsync(target, currentAreaId, allowChatReply);
                    return;
                }
            }
        }

        private async Task StartTaxiTripAsync(WaypointTaxiWaypoint target, string currentAreaId, bool allowChatReply)
        {
            if (IsWaypointOnFailureBackoff(target.AreaId))
            {
                string backoffErr = $"Waypoint '{target.AreaId}' recently failed FastTravel; skipping portal for {FailedWaypointBackoffSeconds:F0}s backoff.";
                Log.InfoFormat("[WaypointTaxiTask] {0}", backoffErr);
                LastTaxiError = backoffErr;
                ResetRuntimeState();
                return;
            }

            var availableWps = Poe2CampaignSpeedrunRouter.GetAvailableWaypointAreaIds();
            int currentPosX = 0;
            try { currentPosX = LokiPoe.MyPosition.X; } catch { }
            if (!CanStartTaxiToWaypoint(target.AreaId, currentAreaId, availableWps, out string err, currentPosX))
            {
                Log.WarnFormat("[WaypointTaxiTask] Rejected taxi request to '{0}' ({1}): {2}", target.AreaName, target.AreaId, err);
                LastTaxiError = err;
                ResetRuntimeState();
                if (allowChatReply)
                {
                    string chatErr = IsPastAct3AreaId(target.AreaId) && !IsInPastAct3(currentAreaId, currentPosX)
                        ? $"need to be in past act 3 first for {target.AreaName}"
                        : $"don't have {target.AreaName} unlocked yet";
                    await PartyChatCommandListener.SendPartyReplyAsync(chatErr);
                }
                return;
            }

            CurrentTargetAreaId = target.AreaId;
            CurrentTargetAreaName = target.AreaName;
            LastTaxiAreaId = target.AreaId;
            LastTaxiError = string.Empty;
            _portalOpenedForCurrentTrip = false;
            _warpRetrySw.Reset();
            _portalRetrySw.Reset();
            _passengerDwellSw.Reset();
            _stateSw.Restart();

            if (string.Equals(currentAreaId, target.AreaId, StringComparison.OrdinalIgnoreCase))
            {
                State = WaypointTaxiState.ClearingLocalArea;
                Log.InfoFormat("[WaypointTaxiTask] Already in target '{0}' ({1}); entering ClearingLocalArea.", target.AreaName, target.AreaId);
            }
            else
            {
                State = WaypointTaxiState.WarpingToWaypoint;
                Log.InfoFormat("[WaypointTaxiTask] Starting taxi warp to '{0}' ({1}).", target.AreaName, target.AreaId);
            }

            if (allowChatReply)
            {
                string msg = target.UsedParentFallback
                    ? $"no wp in {target.RequestedAreaName}, heading to {target.AreaName}"
                    : PickReply($"omw to {target.AreaName}", $"heading to {target.AreaName}", $"grabbing {target.AreaName}");
                await PartyChatCommandListener.SendPartyReplyAsync(msg);
            }
        }

        private async Task<bool> RunWarpingToWaypointAsync(string currentAreaId, string currentAreaName, ForbiddenRitesSettings settings)
        {
            if (string.Equals(currentAreaId, CurrentTargetAreaId, StringComparison.OrdinalIgnoreCase))
            {
                Log.InfoFormat("[WaypointTaxiTask] Arrived at '{0}' ({1}); entering ClearingLocalArea.", currentAreaName, currentAreaId);
                ClearPostFailureFollowCooldown();
                ClearWaypointFailureBackoff(currentAreaId);
                State = WaypointTaxiState.ClearingLocalArea;
                _stateSw.Restart();
                return true;
            }

            if (_stateSw.Elapsed.TotalSeconds >= 45.0)
            {
                Log.WarnFormat("[WaypointTaxiTask] Timed out warping to '{0}' ({1}) after {2:F1}s.",
                    CurrentTargetAreaName, CurrentTargetAreaId, _stateSw.Elapsed.TotalSeconds);
                LastTaxiError = $"Timed out warping to '{CurrentTargetAreaId}'";
                if (settings.WaypointTaxiReplyInPartyChat)
                    await PartyChatCommandListener.SendPartyReplyAsync($"couldn't get to {CurrentTargetAreaName}, timed out");
                RecordWaypointFailureBackoff(CurrentTargetAreaId);
                RecordWarpFailureCooldown();
                ResetRuntimeState();
                return false;
            }

            if (_warpRetrySw.IsRunning && _warpRetrySw.ElapsedMilliseconds < 1500)
            {
                await Coroutine.Sleep(150);
                return true;
            }

            _warpRetrySw.Restart();

            bool isInTown = false;
            bool isInHideout = false;
            bool hasNearbyWp = false;
            try
            {
                var curArea = LokiPoe.CurrentWorldArea;
                isInTown = curArea != null && curArea.IsTown;
                isInHideout = curArea != null && curArea.IsHideoutArea;
                hasNearbyWp = LokiPoe.ObjectManager.Waypoint != null && LokiPoe.ObjectManager.Waypoint.IsValid;
            }
            catch { }

            if (ShouldOpenPortalToTownBeforeWarp(isInTown, isInHideout, hasNearbyWp))
            {
                var townPortal = LokiPoe.ObjectManager.GetObjectsByType<Portal>()
                    .Where(p => p != null && p.IsValid && p.IsTargetable && p.Distance <= 60f &&
                                (string.Equals(p.Name, "Town Portal", StringComparison.OrdinalIgnoreCase) ||
                                 (!string.IsNullOrWhiteSpace(p.Name) &&
                                  !string.Equals(p.Name.Trim(), currentAreaName.Trim(), StringComparison.OrdinalIgnoreCase))))
                    .OrderBy(p => p.Distance)
                    .FirstOrDefault();

                if (townPortal == null)
                {
                    Log.InfoFormat("[WaypointTaxiTask] In field zone '{0}' without a Waypoint; opening town portal before warping to '{1}'.", currentAreaName, CurrentTargetAreaName);
                    LokiPoe.InGameState.OpenPortal();
                    await Coroutine.Sleep(450);
                    await Coroutines.FinishCurrentAction(false);
                    await Coroutine.Sleep(1100);
                    return true;
                }

                Log.InfoFormat("[WaypointTaxiTask] Taking town portal '{0}' from '{1}' to reach town Waypoint.", townPortal.Name, currentAreaName);
                await Coroutines.InteractWith(townPortal, false);
                await Coroutine.Sleep(1500);
                return true;
            }

            var status = await Poe2CampaignSpeedrunRouter.FastTravelViaTownWaypointWithStatusAsync(CurrentTargetAreaId, newInstance: false);
            if (status == Poe2CampaignSpeedrunRouter.WaypointTravelStatus.Succeeded)
            {
                await Coroutine.Sleep(800);
                return true;
            }

            if (status == Poe2CampaignSpeedrunRouter.WaypointTravelStatus.UnavailableOrFailed)
            {
                Log.WarnFormat("[WaypointTaxiTask] FastTravelViaTownWaypointWithStatusAsync('{0}') returned UnavailableOrFailed.", CurrentTargetAreaId);
                LastTaxiError = $"FastTravel to '{CurrentTargetAreaId}' returned UnavailableOrFailed";
                if (settings.WaypointTaxiReplyInPartyChat)
                    await PartyChatCommandListener.SendPartyReplyAsync($"don't have {CurrentTargetAreaName} unlocked");
                RecordWaypointFailureBackoff(CurrentTargetAreaId);
                RecordWarpFailureCooldown();
                ResetRuntimeState();
                return false;
            }

            await Coroutine.Sleep(200);
            return true;
        }

        private bool RunClearingLocalArea(string currentAreaId, ForbiddenRitesSettings settings)
        {
            bool inTownOrHideout = false;
            try
            {
                inTownOrHideout = LokiPoe.CurrentWorldArea != null &&
                                  (LokiPoe.CurrentWorldArea.IsTown || LokiPoe.CurrentWorldArea.IsHideoutArea);
            }
            catch { }

            if (inTownOrHideout)
            {
                State = WaypointTaxiState.OpeningPortal;
                _stateSw.Restart();
                return true;
            }

            bool hasHostile = false;
            try
            {
                hasHostile = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                    .Any(m => m != null && m.IsValid && m.IsAliveHostile && m.IsTargetable && m.Distance <= ClearAreaHostileRange);
            }
            catch { }

            if (ShouldYieldToCombatInClearing(hasHostile, _stateSw.Elapsed.TotalSeconds, ClearAreaTimeoutSeconds))
            {
                // Intentionally return false so CombatTask runs while PartyFollowTask stays suppressed by IsTaxiActive
                return false;
            }

            Log.InfoFormat("[WaypointTaxiTask] Area clear check complete in '{0}' (hostile={1}, elapsed={2:F1}s); entering OpeningPortal.",
                currentAreaId, hasHostile, _stateSw.Elapsed.TotalSeconds);
            State = WaypointTaxiState.OpeningPortal;
            _stateSw.Restart();
            return true;
        }

        private async Task<bool> RunOpeningPortalAsync(string currentAreaId, string currentAreaName, ForbiddenRitesSettings settings)
        {
            if (_portalOpenedForCurrentTrip)
            {
                State = WaypointTaxiState.WaitingForPassenger;
                _stateSw.Restart();
                _passengerDwellSw.Reset();
                return true;
            }

            if (_stateSw.Elapsed.TotalSeconds >= 20.0)
            {
                Log.WarnFormat("[WaypointTaxiTask] Timed out opening portal at '{0}' ({1}).", currentAreaName, currentAreaId);
                if (settings.WaypointTaxiReplyInPartyChat)
                    await PartyChatCommandListener.SendPartyReplyAsync($"couldn't drop a tp in {currentAreaName}, try the swirl");
                State = WaypointTaxiState.WaitingForPassenger;
                _stateSw.Restart();
                return true;
            }

            bool inTownOrHideout = false;
            try
            {
                inTownOrHideout = LokiPoe.CurrentWorldArea != null &&
                                  (LokiPoe.CurrentWorldArea.IsTown || LokiPoe.CurrentWorldArea.IsHideoutArea);
            }
            catch { }

            if (inTownOrHideout)
            {
                _portalOpenedForCurrentTrip = true;
                if (settings.WaypointTaxiReplyInPartyChat)
                    await PartyChatCommandListener.SendPartyReplyAsync(PickReply($"in {currentAreaName}, hop in", $"im at {currentAreaName}"));
                State = WaypointTaxiState.WaitingForPassenger;
                _stateSw.Restart();
                _passengerDwellSw.Reset();
                return true;
            }

            // Move near the waypoint (~8-14f) before opening portal
            NetworkObject wp = null;
            try { wp = LokiPoe.ObjectManager.Waypoint; } catch { }
            if (wp != null && wp.IsValid)
            {
                float dist = wp.Distance;
                if (dist > PortalWaypointMaxDist && PlayerMoverManager.Current != null)
                {
                    PlayerMoverManager.Current.MoveTowards(wp.Position);
                    await Coroutine.Sleep(150);
                    return true;
                }
                if (dist < PortalWaypointMinDist)
                {
                    // Close enough to drop portal without clicking directly on top of WP model
                }
            }

            bool canOpen = false;
            try { canOpen = LokiPoe.InGameState.CanOpenTownPortal; } catch { }

            if (canOpen && (!_portalRetrySw.IsRunning || _portalRetrySw.ElapsedMilliseconds >= 1500))
            {
                _portalRetrySw.Restart();
                LokiPoe.InGameState.OpenPortal();
                _portalOpenedForCurrentTrip = true;
                Log.InfoFormat("[WaypointTaxiTask] Opened portal at '{0}' ({1}).", currentAreaName, currentAreaId);
                await Coroutine.Sleep(600);
                if (settings.WaypointTaxiReplyInPartyChat)
                    await PartyChatCommandListener.SendPartyReplyAsync(PickReply(
                        $"tp up at {currentAreaName}",
                        $"portal's up in {currentAreaName}, grab the wp",
                        $"at {currentAreaName}, tp is up"));
                State = WaypointTaxiState.WaitingForPassenger;
                _stateSw.Restart();
                _passengerDwellSw.Reset();
                return true;
            }

            await Coroutine.Sleep(200);
            return true;
        }

        private async Task<bool> RunWaitingForPassengerAsync(string currentAreaId, ForbiddenRitesSettings settings)
        {
            int timeoutSec = Math.Clamp(settings.WaypointTaxiWaitTimeoutSeconds, 15, 300);
            if (_stateSw.Elapsed.TotalSeconds >= timeoutSec)
            {
                Log.InfoFormat("[WaypointTaxiTask] Wait timeout ({0}s) expired at '{1}'. Returning to Idle.", timeoutSec, currentAreaId);
                if (settings.WaypointTaxiReplyInPartyChat)
                    await PartyChatCommandListener.SendPartyReplyAsync(PickReply(
                        $"didn't see you at {CurrentTargetAreaName}, back to following",
                        $"headed back from {CurrentTargetAreaName}"));
                ResetRuntimeState();
                return false;
            }

            string leaderName = settings.PartyLeaderCharacterName?.Trim() ?? string.Empty;
            var leaderObj = FindLeaderObject(leaderName);
            if (leaderObj != null && leaderObj.Distance <= PassengerArrivalRange)
            {
                if (!_passengerDwellSw.IsRunning)
                    _passengerDwellSw.Restart();

                if (_passengerDwellSw.Elapsed.TotalSeconds >= PassengerArrivalDwellSeconds)
                {
                    Log.InfoFormat("[WaypointTaxiTask] Leader '{0}' arrived at '{1}' (dist={2:F1}). Returning to Idle.",
                        leaderName, currentAreaId, leaderObj.Distance);
                    ResetRuntimeState();
                    return false;
                }
            }
            else
            {
                _passengerDwellSw.Reset();
            }

            await Coroutine.Sleep(250);
            return true;
        }

        private static Player FindLeaderObject(string leaderName)
        {
            if (string.IsNullOrWhiteSpace(leaderName))
                return null;
            try
            {
                return LokiPoe.ObjectManager.GetObjectsByType<Player>()
                    .FirstOrDefault(p => p != null && p.IsValid &&
                                         string.Equals(p.Name?.Trim(), leaderName, StringComparison.OrdinalIgnoreCase));
            }
            catch
            {
                return null;
            }
        }

        private static string GetCursorFilePath()
        {
            try
            {
                string settingsPath = ForbiddenRitesSettings.Instance.FilePath;
                string dir = Path.GetDirectoryName(settingsPath);
                if (!string.IsNullOrWhiteSpace(dir))
                    return Path.Combine(dir, "WaypointTaxiCursor.txt");
            }
            catch { }
            return string.Empty;
        }

        private static void PersistCursorAreaId(string areaId)
        {
            try { AppDomain.CurrentDomain.SetData(CursorAppDomainKey, areaId ?? string.Empty); } catch { }
            try
            {
                string path = GetCursorFilePath();
                if (!string.IsNullOrWhiteSpace(path))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    File.WriteAllText(path, areaId ?? string.Empty);
                }
            }
            catch { }
        }

        private static string LoadPersistedCursorAreaId()
        {
            try
            {
                if (AppDomain.CurrentDomain.GetData(CursorAppDomainKey) is string s && !string.IsNullOrWhiteSpace(s))
                    return s.Trim();
            }
            catch { }
            try
            {
                string path = GetCursorFilePath();
                if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                {
                    string txt = File.ReadAllText(path)?.Trim() ?? string.Empty;
                    if (!string.IsNullOrWhiteSpace(txt))
                        return txt;
                }
            }
            catch { }
            return string.Empty;
        }
    }
}
