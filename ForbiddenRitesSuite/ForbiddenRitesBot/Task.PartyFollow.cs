using System;
using System.Diagnostics;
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
    /// <summary>
    /// PoE2-native party follower task for co-op / mule leveling.
    /// Uses PartyHud.IsInSameZone, PartyHud.FastGoToZone, and SocialUi.HandlePendingPartyInviteNew.
    /// </summary>
    public sealed class PartyFollowTask : ITask
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();
        private static readonly Stopwatch _inviteThrottleSw = new Stopwatch();
        private static readonly Stopwatch _zoneSyncThrottleSw = new Stopwatch();
        private static readonly Stopwatch _moveLogThrottleSw = new Stopwatch();
        private static readonly Stopwatch _portalThrottleSw = new Stopwatch();
        private static readonly Stopwatch _missingLeaderSw = new Stopwatch();
        private static readonly Stopwatch _subFloorTransitionSw = new Stopwatch();
        private static readonly Stopwatch _farLeaderStallSw = new Stopwatch();
        private static readonly Stopwatch _sameZoneFastSyncSw = new Stopwatch();
        private static readonly Stopwatch _liftInteractSw = new Stopwatch();
        private static readonly Random _jitterRng = new Random();
        private static DreamPoeBot.Common.Vector2i _lastKnownLeaderPos;
        private static readonly Stopwatch _lastKnownLeaderSeenSw = new Stopwatch();
        private static int _crossZoneFastGoAttemptsInArea;
        private static readonly Stopwatch _combatTownPortalEscapeSw = new Stopwatch();
        private static DreamPoeBot.Common.Vector2i _lastSubFloorTransPos;
        private static readonly Stopwatch _lastSubFloorTransPosSw = new Stopwatch();
        private static float _farLeaderBestDist = float.MaxValue;
        private static uint _lastKnownLeaderAreaHash;
        private static float _lastLeaderHealthPct = 100f;
        private static readonly Stopwatch _dangerSnapLogSw = new Stopwatch();

        /// <summary>
        /// True while the follower is actively waiting for a party invite or cross-zone sync with the leader.
        /// Used to suppress spurious LoopWatchdog field-stall checkpoint respawns.
        /// </summary>
        public static bool IsWaitingForLeaderOrInvite { get; private set; }

        public string Name => "PartyFollowTask";
        public string Description => "Follows the configured party leader across zones and portals in PoE2.";
        public string Author => "Antigravity";
        public string Version => "1.0.0";

        public void Start()
        {
            _inviteThrottleSw.Reset();
            _zoneSyncThrottleSw.Reset();
            _moveLogThrottleSw.Reset();
            _portalThrottleSw.Reset();
            _dangerSnapLogSw.Reset();
            _lastLeaderHealthPct = 100f;
            _lastKnownLeaderAreaHash = 0;
            ResetZoneFollowState();
            IsWaitingForLeaderOrInvite = false;
        }

        public void Stop()
        {
            _inviteThrottleSw.Reset();
            _zoneSyncThrottleSw.Reset();
            _moveLogThrottleSw.Reset();
            _portalThrottleSw.Reset();
            _dangerSnapLogSw.Reset();
            _lastLeaderHealthPct = 100f;
            _lastKnownLeaderAreaHash = 0;
            ResetZoneFollowState();
            IsWaitingForLeaderOrInvite = false;
        }

        private static void ResetZoneFollowState()
        {
            _missingLeaderSw.Reset();
            _subFloorTransitionSw.Reset();
            _farLeaderStallSw.Reset();
            _sameZoneFastSyncSw.Reset();
            _lastSubFloorTransPosSw.Reset();
            _lastKnownLeaderSeenSw.Reset();
            _combatTownPortalEscapeSw.Reset();
            _crossZoneFastGoAttemptsInArea = 0;
            _lastKnownLeaderPos = DreamPoeBot.Common.Vector2i.Zero;
            _lastSubFloorTransPos = DreamPoeBot.Common.Vector2i.Zero;
            _farLeaderBestDist = float.MaxValue;
        }

        public static bool ShouldAttemptSubFloorTransition(
            float distToLeader,
            bool directMoveFailed,
            double noProgressSeconds,
            double sinceLastTransitionSeconds,
            bool hasRanTransitionBefore = false,
            bool hasPreferredArenaOrStairsNearby = false)
        {
            if (hasRanTransitionBefore && sinceLastTransitionSeconds < 5.0)
                return false;
            if (directMoveFailed && hasPreferredArenaOrStairsNearby && distToLeader > 18f)
                return true;
            if (distToLeader <= 150f)
                return false;
            return directMoveFailed || (distToLeader > 300f && noProgressSeconds >= 2.5);
        }

        public static bool IsPreferredSubFloorTransitionName(string transitionName)
        {
            if (string.IsNullOrWhiteSpace(transitionName))
                return false;
            string n = transitionName.Trim().ToLowerInvariant();
            return n.Contains("stair") ||
                   n.Contains("floor") ||
                   n.Contains("level") ||
                   n.Contains("cellar") ||
                   n.Contains("crypt") ||
                   n.Contains("descent") ||
                   n.Contains("upper") ||
                   n.Contains("lower") ||
                   n.Contains("balcony") ||
                   n.Contains("gallery") ||
                   n.Contains("arena");
        }

        public static bool IsRecentlyUsedTransition(
            DreamPoeBot.Common.Vector2i candidatePos,
            DreamPoeBot.Common.Vector2i lastUsedPos,
            double secondsSinceLastUse,
            double cooldownSeconds = 12.0,
            float sameSpotRadius = 25f)
        {
            if (lastUsedPos == DreamPoeBot.Common.Vector2i.Zero || secondsSinceLastUse >= cooldownSeconds)
                return false;
            return candidatePos.Distance(lastUsedPos) <= sameSpotRadius;
        }

        public static bool ShouldUsePortalBeforeFastGoToZone(
            bool isHideout,
            bool isTown,
            int failedFastGoAttemptsInArea)
        {
            if (isHideout)
                return true;
            if (isTown && failedFastGoAttemptsInArea >= 1)
                return true;
            return false;
        }

        public static bool IsAct4BoatDisembarkTransition(
            string currentAreaId,
            string currentAreaName,
            string transitionName,
            string transitionMetadata)
        {
            if (string.IsNullOrWhiteSpace(currentAreaId) ||
                !currentAreaId.StartsWith("G4_", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(currentAreaId, "G4_town", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!string.IsNullOrWhiteSpace(currentAreaName) &&
                !string.IsNullOrWhiteSpace(transitionName) &&
                string.Equals(transitionName.Trim(), currentAreaName.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            string meta = transitionMetadata ?? string.Empty;
            return meta.Contains("ShipRopeLadder", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("Gangplank", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("Disembark", StringComparison.OrdinalIgnoreCase);
        }

        public static bool ShouldTakeCombatZoneLeaderExit(
            bool inHideoutOrTown,
            bool hasLastKnownLeaderPos,
            double leaderSeenAgoSeconds,
            float exitDistToLastLeaderPos,
            float exitDistToSelf,
            int failedFastGoAttemptsInArea)
        {
            if (inHideoutOrTown)
                return false;
            if (hasLastKnownLeaderPos &&
                leaderSeenAgoSeconds <= 25.0 &&
                exitDistToLastLeaderPos <= 42f &&
                exitDistToSelf <= 140f)
            {
                return true;
            }
            if (failedFastGoAttemptsInArea >= 2 && exitDistToSelf <= 95f)
                return true;
            return false;
        }

        public static int ComputeEffectiveFollowDistance(
            int configuredFollowMax,
            int configuredFollowMin,
            float leaderHealthPct,
            float prevLeaderHealthPct,
            bool rareOrUniqueNearLeader,
            bool nearCoopLiftOrPlatform = false,
            bool hasNearbyHostiles = false)
        {
            // Co-op Trial of Chaos (G3_10) / elevator platforms: both party members must stand on
            // the plinth together (~12f radius) once nearby monsters are cleared so the lift can move.
            if (nearCoopLiftOrPlatform && !hasNearbyHostiles)
                return 10;

            int normalMax = Math.Max(configuredFollowMax, configuredFollowMin + 4);
            // If the leader is already dead (HP <= 0%), do NOT shrink the leash —
            // let CombatTask clear the rare/pack cleanly so ResurrectionTask can revive them.
            if (leaderHealthPct <= 0f)
                return normalMax;

            // Keep ranged carry aggressive: only tighten leash on genuine danger
            // (HP < 40%, sharp >= 12% HP drop, or Rare/Unique nearby), and keep a
            // ranged-friendly 50f band instead of hugging the leader at 22f.
            bool leaderLow = leaderHealthPct < 40f;
            bool leaderTakingDamage = prevLeaderHealthPct > 0f && (leaderHealthPct + 12.0f) < prevLeaderHealthPct;
            if (leaderLow || leaderTakingDamage || rareOrUniqueNearLeader)
                return Math.Min(normalMax, 50);
            return normalMax;
        }

        /// <summary>
        /// Resolves the live bodyguard follow leash so the carry stays tight at the leader's shoulder out of combat (<=38f),
        /// snaps right up to the leader (<=24f) when monsters engage the leader around a corner out of our LoS,
        /// and opens an 85f-95f combat arena leash once we have live targets in range/LoS so PartyFollowTask never yanks
        /// the carry out of casts or boss-mechanic dodges.
        /// </summary>
        public static int ResolveBodyguardFollowLeash(
            int baseFollowMax,
            float leaderHealthPct,
            bool nearCoopLiftOrPlatform,
            bool hasHostileNearLeader,
            bool hasEngageableHostileNearSelf)
        {
            if (nearCoopLiftOrPlatform && !hasHostileNearLeader && !hasEngageableHostileNearSelf)
                return 10;

            if (leaderHealthPct <= 0f)
                return Math.Max(baseFollowMax, 95);

            if (hasEngageableHostileNearSelf)
                return Math.Max(baseFollowMax, 85);

            if (hasHostileNearLeader)
                return Math.Min(baseFollowMax, 24);

            return Math.Min(baseFollowMax, 38);
        }

        public void Tick() { }
        public MessageResult Message(Message message) => MessageResult.Unprocessed;
        public Task<LogicResult> Logic(Logic logic) => Task.FromResult(LogicResult.Unprovided);

        public async Task<bool> Run()
        {
            if (!BotManager.IsRunning || !LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return false;

            var settings = ForbiddenRitesSettings.Instance;
            if (settings.BotOperatingMode != BotOperatingMode.PartyFollowLeader)
                return false;

            string leaderName = settings.PartyLeaderCharacterName?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(leaderName))
                return false;

            if (TradeSellerTask.HasActiveTrade)
                return false;

            if (WaypointTaxiTask.IsTaxiActive)
                return false;

            if (WaypointTaxiTask.IsPostFailureFollowCooldownActive)
            {
                IsWaitingForLeaderOrInvite = true;
                return false;
            }

            // Yield while actively finishing town upgrades, quest rewards, vendor, or stash UIs
            if (LokiPoe.InGameState.NpcDialogUi.IsOpened ||
                LokiPoe.InGameState.RewardUi.IsOpened ||
                LokiPoe.InGameState.StashUi.IsOpened ||
                LokiPoe.InGameState.NPCBuyWindowUi.IsOpened ||
                LokiPoe.InGameState.SkillGemPanelUi.IsOpened ||
                LokiPoe.InGameState.InventoryUi.IsOpened)
            {
                return false;
            }

            // 1. Auto-accept party invite from whitelisted leader
            if (settings.FollowAutoAcceptInvite &&
                (!_inviteThrottleSw.IsRunning || _inviteThrottleSw.ElapsedMilliseconds >= 2000))
            {
                try
                {
                    var invites = LokiPoe.InstanceInfo.PendingPartyInvites;
                    if (invites != null && invites.Count > 0)
                    {
                        _inviteThrottleSw.Restart();
                        bool openedSocialByUs = false;
                        if (!LokiPoe.InGameState.SocialUi.IsOpened)
                        {
                            LokiPoe.Input.SimulateKeyEvent(System.Windows.Forms.Keys.J, true, false, false);
                            await Coroutine.Sleep(40);
                            LokiPoe.Input.SimulateKeyEvent(System.Windows.Forms.Keys.J, false, false, false);
                            openedSocialByUs = true;
                            await Coroutine.Sleep(320);
                        }
                        var invRes = LokiPoe.InGameState.SocialUi.HandlePendingPartyInviteNew(leaderName, true);
                        Log.InfoFormat("[PartyFollowTask] Pending party invite check for leader '{0}' returned {1}.", leaderName, invRes);
                        await Coroutine.Sleep(300);
                        if (openedSocialByUs && LokiPoe.InGameState.SocialUi.IsOpened)
                        {
                            await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.SocialUi.IsOpened, 220, 1, "PartyFollowTask.SocialInviteClose");
                        }
                        return true;
                    }
                }
                catch { }
            }

            // 2. Check whether leader is in the same zone
            bool sameZone = false;
            try
            {
                sameZone = LokiPoe.InGameState.PartyHud.IsInSameZone(leaderName);
            }
            catch { }

            uint curAreaHash = 0;
            try { curAreaHash = LokiPoe.LocalData.AreaHash; } catch { }
            if (curAreaHash != _lastKnownLeaderAreaHash)
            {
                _lastKnownLeaderAreaHash = curAreaHash;
                ResetZoneFollowState();
            }

            var leaderObj = FindLeaderObject(leaderName);
            if (sameZone || leaderObj != null)
            {
                bool inTownOrHideout = LokiPoe.CurrentWorldArea != null &&
                                       (LokiPoe.CurrentWorldArea.IsTown || LokiPoe.CurrentWorldArea.IsHideoutArea);
                if (inTownOrHideout)
                {
                    // Stand completely still in town/hideout when already in the leader's instance
                    // (no chasing between Stash/Vendor/NPCs and no lower-priority wandering).
                    IsWaitingForLeaderOrInvite = true;
                    _missingLeaderSw.Reset();
                    await Coroutine.Sleep(300);
                    return true;
                }

                if (leaderObj == null)
                {
                    // Leader is in same zone per PartyHud, but beyond network bubble range.
                    IsWaitingForLeaderOrInvite = true;
                    if (!_missingLeaderSw.IsRunning)
                        _missingLeaderSw.Restart();

                    if (await TryDisembarkAct4ShipAsync(leaderName, null))
                        return true;

                    if (_lastKnownLeaderPos != DreamPoeBot.Common.Vector2i.Zero &&
                        LokiPoe.Me.Position.Distance(_lastKnownLeaderPos) > 18f &&
                        PlayerMoverManager.Current != null)
                    {
                        PlayerMoverManager.Current.MoveTowards(_lastKnownLeaderPos);
                        if (!_moveLogThrottleSw.IsRunning || _moveLogThrottleSw.ElapsedMilliseconds >= 4000)
                        {
                            _moveLogThrottleSw.Restart();
                            Log.InfoFormat("[PartyFollowTask] Leader '{0}' out of bubble — moving to last known pos {1}.",
                                leaderName, _lastKnownLeaderPos);
                        }
                        await Coroutine.Sleep(120);
                        return true;
                    }

                    if (_missingLeaderSw.ElapsedMilliseconds >= 5000 &&
                        (!_zoneSyncThrottleSw.IsRunning || _zoneSyncThrottleSw.ElapsedMilliseconds >= 5000))
                    {
                        _zoneSyncThrottleSw.Restart();
                        try
                        {
                            var res = LokiPoe.InGameState.PartyHud.FastGoToZone(leaderName);
                            Log.InfoFormat("[PartyFollowTask] Leader '{0}' missing in same zone ({1:F1}s) — FastGoToZone returned {2}.",
                                leaderName, _missingLeaderSw.Elapsed.TotalSeconds, res);
                            await Coroutine.Sleep(900);
                            return true;
                        }
                        catch (Exception ex)
                        {
                            Log.WarnFormat("[PartyFollowTask] FastGoToZone('{0}') same-zone recovery warning: {1}", leaderName, ex.Message);
                        }
                    }

                    await Coroutine.Sleep(150);
                    return false;
                }

                _lastKnownLeaderPos = leaderObj.Position;
                _lastKnownLeaderSeenSw.Restart();
                _crossZoneFastGoAttemptsInArea = 0;
                _missingLeaderSw.Reset();

                float leaderHpPct = 100f;
                try { leaderHpPct = leaderObj.HealthPercent; } catch { }
                bool rareOrUniqueNearLeader = false;
                try
                {
                    rareOrUniqueNearLeader = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                        .Any(m => m != null && m.IsValid && m.IsAliveHostile && m.IsTargetable &&
                                  (m.Rarity == DreamPoeBot.Loki.Game.GameData.Rarity.Rare ||
                                   m.Rarity == DreamPoeBot.Loki.Game.GameData.Rarity.Unique) &&
                                  m.Position.Distance(leaderObj.Position) <= 55f);
                }
                catch { }

                float dist = leaderObj.Distance;
                bool hasNearbyHostiles = false;
                bool hasHostileNearLeader = false;
                bool hasEngageableHostileNearSelf = false;
                bool nearCoopLift = false;
                try
                {
                    var myPosForScan = LokiPoe.MyPosition;
                    foreach (var m in LokiPoe.ObjectManager.GetObjectsByType<Monster>())
                    {
                        if (m == null || !m.IsValid || !m.IsAliveHostile || !m.IsTargetable || m.CannotDie)
                            continue;
                        if (ForbiddenRitesSuite.Routine.ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m) ||
                            ForbiddenRitesSuite.Routine.ForbiddenRitesRoutine.IsDamageImmune(m))
                            continue;

                        float dSelf = m.Distance;
                        float dLead = m.Position.Distance(leaderObj.Position);
                        if (dSelf <= 85f || dLead <= 90f)
                            hasNearbyHostiles = true;
                        if (dLead <= 90f)
                            hasHostileNearLeader = true;
                        if (!hasEngageableHostileNearSelf && dSelf <= 68f)
                        {
                            DreamPoeBot.Common.Vector2i hit;
                            if (dSelf <= 26f ||
                                DreamPoeBot.Loki.Bot.Pathfinding.ExilePather.CanObjectSee(myPosForScan, m.Position, out hit, true))
                            {
                                hasEngageableHostileNearSelf = true;
                            }
                        }
                    }

                    string areaId = LokiPoe.CurrentWorldArea?.Id ?? string.Empty;
                    bool isTrialZone = string.Equals(areaId, "G3_10", StringComparison.OrdinalIgnoreCase);
                    // In Trial of Chaos (G3_10), corridors lead directly onto EntranceDescendOnce elevators
                    // that drop immediately when the first player steps on them. Keep tight 10f follow
                    // throughout G3_10 whenever out of combat so both characters board every lift together.
                    nearCoopLift = isTrialZone || LokiPoe.ObjectManager.Objects
                        .Any(o => o != null && o.IsValid &&
                                  o.Position.Distance(leaderObj.Position) <= 32f &&
                                  !string.IsNullOrEmpty(o.Metadata) &&
                                  (o.Metadata.Contains("LiftPlatform", StringComparison.OrdinalIgnoreCase) ||
                                   o.Metadata.Contains("LiftMovementController", StringComparison.OrdinalIgnoreCase) ||
                                   o.Metadata.Contains("LiftButton", StringComparison.OrdinalIgnoreCase)));
                }
                catch { }

                int baseFollowMax = ComputeEffectiveFollowDistance(
                    settings.FollowDistance,
                    settings.FollowMinDistance,
                    leaderHpPct,
                    _lastLeaderHealthPct,
                    rareOrUniqueNearLeader,
                    nearCoopLift,
                    hasNearbyHostiles);
                int followMax = ResolveBodyguardFollowLeash(
                    baseFollowMax,
                    leaderHpPct,
                    nearCoopLift,
                    hasHostileNearLeader,
                    hasEngageableHostileNearSelf);
                bool liftTightSnap = nearCoopLift && !hasNearbyHostiles;
                bool aggroCornerSnap = hasHostileNearLeader && !hasEngageableHostileNearSelf && leaderHpPct > 0f;
                bool dangerSnapActive = !liftTightSnap && (aggroCornerSnap || baseFollowMax < Math.Max(settings.FollowDistance, settings.FollowMinDistance + 4));
                _lastLeaderHealthPct = leaderHpPct > 0f ? leaderHpPct : _lastLeaderHealthPct;

                if (dangerSnapActive && (!_dangerSnapLogSw.IsRunning || _dangerSnapLogSw.ElapsedMilliseconds >= 4000))
                {
                    _dangerSnapLogSw.Restart();
                    Log.InfoFormat("[PartyFollowTask] Bodyguard snap active (leaderHP={0:F0}%, cornerSnap={1}, rareOrUnique={2}, leash={3}f, dist={4:F1}).",
                        leaderHpPct, aggroCornerSnap, rareOrUniqueNearLeader, followMax, dist);
                }

                bool disconnectedFromLeader = false;
                try
                {
                    disconnectedFromLeader = !DreamPoeBot.Loki.Bot.Pathfinding.ExilePather.PathExistsBetween(
                        LokiPoe.MyPosition,
                        leaderObj.Position);
                }
                catch { }

                if (disconnectedFromLeader)
                {
                    if (await TryDisembarkAct4ShipAsync(leaderName, leaderObj))
                        return true;

                    double sinceArenaSec = _subFloorTransitionSw.IsRunning ? _subFloorTransitionSw.Elapsed.TotalSeconds : 0.0;
                    var disconnectedTrans = FindBestSubFloorTransition();
                    bool hasPreferredNearby = disconnectedTrans != null && IsPreferredSubFloorTransitionName(disconnectedTrans.Name);
                    if (disconnectedTrans != null &&
                        ShouldAttemptSubFloorTransition(dist, true, 0.0, sinceArenaSec, _subFloorTransitionSw.IsRunning, hasPreferredNearby))
                    {
                        return await NavigateToSubFloorTransitionAsync(disconnectedTrans, leaderName, dist);
                    }
                }

                if (dist <= followMax && !disconnectedFromLeader)
                {
                    // Keep waiting flag set so LoopWatchdog does not fire false checkpoint respawns
                    // while the follower is parked beside an idle/stopped leader.
                    _farLeaderStallSw.Reset();
                    _farLeaderBestDist = float.MaxValue;
                    IsWaitingForLeaderOrInvite = true;
                    return false; // Close enough — let CombatTask / LootTask run
                }

                // Track whether we are making progress closing distance to a far same-zone leader
                // (detects multi-floor zones like Ogham Manor even when MoveTowards returns true due to unstuck rolls).
                if (dist > 300f)
                {
                    if (!_farLeaderStallSw.IsRunning || dist + 25f < _farLeaderBestDist)
                    {
                        _farLeaderBestDist = dist;
                        _farLeaderStallSw.Restart();
                    }
                }
                else
                {
                    _farLeaderStallSw.Reset();
                    _farLeaderBestDist = float.MaxValue;
                }

                IsWaitingForLeaderOrInvite = false;
                if (PlayerMoverManager.Current != null)
                {
                    var dest = leaderObj.Position;
                    // Apply a small natural formation offset so multiple followers don't stack on one pixel
                    if (settings.FollowMinDistance > 0 && dist > followMax + 4f)
                    {
                        var myPos = LokiPoe.Me.Position;
                        int dx = myPos.X - dest.X;
                        int dy = myPos.Y - dest.Y;
                        float len = (float)Math.Sqrt(dx * dx + dy * dy);
                        if (len > 1f)
                        {
                            float maxStandOff = liftTightSnap ? 4f : (dangerSnapActive ? 10f : 22f);
                            float standOff = liftTightSnap ? 4f : Math.Clamp(settings.FollowMinDistance, 5, (int)maxStandOff);
                            dest = new DreamPoeBot.Common.Vector2i(
                                dest.X + (int)(dx / len * standOff),
                                dest.Y + (int)(dy / len * standOff));
                        }
                    }

                    // Check proactive multi-floor transition recovery when stalled far away (even before MoveTowards returns false)
                    double noProgressSec = _farLeaderStallSw.IsRunning ? _farLeaderStallSw.Elapsed.TotalSeconds : 0.0;
                    double sinceTransSec = _subFloorTransitionSw.IsRunning ? _subFloorTransitionSw.Elapsed.TotalSeconds : 0.0;
                    if (ShouldAttemptSubFloorTransition(dist, false, noProgressSec, sinceTransSec, _subFloorTransitionSw.IsRunning))
                    {
                        var proactiveTrans = FindBestSubFloorTransition();
                        if (proactiveTrans != null)
                        {
                            return await NavigateToSubFloorTransitionAsync(proactiveTrans, leaderName, dist);
                        }
                    }

                    bool moved = PlayerMoverManager.Current.MoveTowards(dest);
                    if (!moved && nearCoopLift)
                    {
                        // Trial of Chaos LiftBlocking TriggerableBlockages flip IsOpened dynamically without changing AreaHash;
                        // force an ExilePather reload so newly opened lift gates become pathable immediately, and if still
                        // separated by a lift gate, call LiftButton / step onto LiftPlatformLarge to reunite with the leader.
                        try { DreamPoeBot.Loki.Bot.Pathfinding.ExilePather.Reload(true); } catch { }
                        moved = PlayerMoverManager.Current.MoveTowards(dest);
                        if (!moved && await TryRecoverViaTrialLiftAsync(leaderName, dist))
                            return true;
                    }
                    if (!moved)
                    {
                        if (await TryDisembarkAct4ShipAsync(leaderName, leaderObj))
                            return true;

                        // Multi-floor same-zone recovery (e.g. Ogham Manor Stairs / Boss Arena gate):
                        // If the leader is separated in the same AreaId and direct pathing fails,
                        // take a nearby AreaTransition (Arena/stairs/door) instead of walking into the gap.
                        var subFloorTrans = FindBestSubFloorTransition();
                        bool hasPreferredTrans = subFloorTrans != null && IsPreferredSubFloorTransitionName(subFloorTrans.Name);
                        if (subFloorTrans != null &&
                            ShouldAttemptSubFloorTransition(dist, true, noProgressSec, sinceTransSec, _subFloorTransitionSw.IsRunning, hasPreferredTrans))
                        {
                            return await NavigateToSubFloorTransitionAsync(subFloorTrans, leaderName, dist);
                        }

                        // Mover returned false (e.g., leader's far tile is blacklisted after stalls in a winding zone).
                        // Step toward an intermediate walkable point closer to the leader.
                        var myPos = LokiPoe.Me.Position;
                        bool stepped = false;
                        foreach (float frac in new[] { 0.35f, 0.2f, 0.55f })
                        {
                            var mid = new DreamPoeBot.Common.Vector2i(
                                myPos.X + (int)((dest.X - myPos.X) * frac),
                                myPos.Y + (int)((dest.Y - myPos.Y) * frac));
                            var midWalk = DreamPoeBot.Loki.Bot.Pathfinding.ExilePather.IsWalkable(mid)
                                ? mid
                                : DreamPoeBot.Loki.Bot.Pathfinding.ExilePather.FastWalkablePositionFor(mid, 40, true);
                            if (midWalk != DreamPoeBot.Common.Vector2i.Zero &&
                                midWalk.Distance(myPos) > 12f &&
                                PlayerMoverManager.Current.MoveTowards(midWalk))
                            {
                                stepped = true;
                                if (!_moveLogThrottleSw.IsRunning || _moveLogThrottleSw.ElapsedMilliseconds >= 4000)
                                {
                                    _moveLogThrottleSw.Restart();
                                    Log.InfoFormat("[PartyFollowTask] Direct path to '{0}' stalled (dist={1:F1}); stepping via intermediate {2}.",
                                        leaderName, dist, midWalk);
                                }
                                break;
                            }
                        }
                        // Only attempt same-zone FastGoToZone rarely (25s cooldown) when far away with no stairs,
                        // because it blocks ~1.4s and returns None when already inside the same instance.
                        if (!stepped && dist > 400f &&
                            (!_sameZoneFastSyncSw.IsRunning || _sameZoneFastSyncSw.ElapsedMilliseconds >= 25000))
                        {
                            _sameZoneFastSyncSw.Restart();
                            try
                            {
                                var syncRes = LokiPoe.InGameState.PartyHud.FastGoToZone(leaderName);
                                Log.InfoFormat("[PartyFollowTask] Same-zone fallback FastGoToZone('{0}') at dist={1:F1} -> {2}.",
                                    leaderName, dist, syncRes);
                                await Coroutine.Sleep(800);
                            }
                            catch (Exception ex)
                            {
                                Log.WarnFormat("[PartyFollowTask] Same-zone FastGoToZone fallback warning: {0}", ex.Message);
                            }
                        }
                        await Coroutine.Sleep(150);
                        return true;
                    }
                    if (!_moveLogThrottleSw.IsRunning || _moveLogThrottleSw.ElapsedMilliseconds >= 4000)
                    {
                        _moveLogThrottleSw.Restart();
                        Log.InfoFormat("[PartyFollowTask] Following leader '{0}' (dist={1:F1}, max={2}).",
                            leaderName, dist, followMax);
                    }
                    await Coroutine.Sleep(100);
                    return true;
                }

                return false;
            }

            // 2b. If not currently in a party at all, skip FastGoToZone spam (wait for invite / town hold)
            int partyCount = 0;
            try { partyCount = LokiPoe.InstanceInfo.PartyMembers?.Count ?? 0; } catch { }
            if (partyCount < 2)
            {
                IsWaitingForLeaderOrInvite = true;
                if (!_zoneSyncThrottleSw.IsRunning || _zoneSyncThrottleSw.ElapsedMilliseconds >= 10000)
                {
                    _zoneSyncThrottleSw.Restart();
                    Log.InfoFormat("[PartyFollowTask] Not currently in a party (PartyMembers={0}); waiting for invite from '{1}' without calling FastGoToZone.", partyCount, leaderName);
                }
                await Coroutine.Sleep(350);
                return true;
            }

            // 3. Leader is in a different zone — mark waiting so LoopWatchdog won't fire false field-stall respawns.
            IsWaitingForLeaderOrInvite = true;

            bool inHideoutOrTown = LokiPoe.CurrentWorldArea != null &&
                                   (LokiPoe.CurrentWorldArea.IsHideoutArea || LokiPoe.CurrentWorldArea.IsTown);

            // 3a. Combat-zone exit follow: when a human/bot leader leaves a combat zone via a Portal or AreaTransition
            // (where FastGoToZone from inside a combat zone may return None without warping), follow through the exact
            // Portal or AreaTransition at _lastKnownLeaderPos (or nearby exit after >=2 failed FastGoToZone attempts).
            if (!inHideoutOrTown)
            {
                bool hasLastPos = _lastKnownLeaderPos != DreamPoeBot.Common.Vector2i.Zero;
                double seenAgoSec = _lastKnownLeaderSeenSw.IsRunning ? _lastKnownLeaderSeenSw.Elapsed.TotalSeconds : double.MaxValue;
                double lastTransAge = _lastSubFloorTransPosSw.IsRunning ? _lastSubFloorTransPosSw.Elapsed.TotalSeconds : double.MaxValue;

                NetworkObject bestExit = null;
                float bestScore = float.MaxValue;
                try
                {
                    foreach (var p in LokiPoe.ObjectManager.GetObjectsByType<Portal>())
                    {
                        if (p == null || !p.IsValid || !p.IsTargetable) continue;
                        float dLeader = hasLastPos ? p.Position.Distance(_lastKnownLeaderPos) : float.MaxValue;
                        float dSelf = p.Distance;
                        if (ShouldTakeCombatZoneLeaderExit(false, hasLastPos, seenAgoSec, dLeader, dSelf, _crossZoneFastGoAttemptsInArea))
                        {
                            float score = hasLastPos ? dLeader : dSelf;
                            if (score < bestScore) { bestScore = score; bestExit = p; }
                        }
                    }
                    foreach (var t in LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>())
                    {
                        if (t == null || !t.IsValid || !t.IsTargetable) continue;
                        if (IsRecentlyUsedTransition(t.Position, _lastSubFloorTransPos, lastTransAge)) continue;
                        float dLeader = hasLastPos ? t.Position.Distance(_lastKnownLeaderPos) : float.MaxValue;
                        float dSelf = t.Distance;
                        if (ShouldTakeCombatZoneLeaderExit(false, hasLastPos, seenAgoSec, dLeader, dSelf, _crossZoneFastGoAttemptsInArea))
                        {
                            float score = (hasLastPos ? dLeader : dSelf) + 2f;
                            if (score < bestScore) { bestScore = score; bestExit = t; }
                        }
                    }
                }
                catch { }

                if (bestExit != null)
                {
                    if (bestExit.Distance > 18f && PlayerMoverManager.Current != null)
                    {
                        PlayerMoverManager.Current.MoveTowards(bestExit.Position);
                        if (!_moveLogThrottleSw.IsRunning || _moveLogThrottleSw.ElapsedMilliseconds >= 3000)
                        {
                            _moveLogThrottleSw.Restart();
                            Log.InfoFormat("[PartyFollowTask] Leader '{0}' left combat zone — moving to exit '{1}' (dist={2:F1}).",
                                leaderName, bestExit.Name, bestExit.Distance);
                        }
                        await Coroutine.Sleep(150);
                        return true;
                    }

                    if (bestExit is AreaTransition)
                    {
                        _lastSubFloorTransPos = bestExit.Position;
                        _lastSubFloorTransPosSw.Restart();
                    }
                    Log.InfoFormat("[PartyFollowTask] Leader '{0}' left combat zone — taking exit '{1}' to follow.",
                        leaderName, bestExit.Name);
                    await Coroutines.InteractWith(bestExit, false);
                    await Coroutine.Sleep(900);
                    return true;
                }

                // 3b. If FastGoToZone failed >= 3 times from this combat zone without changing AreaHash,
                // open our own Town Portal so we reach Town where FastGoToZone works reliably.
                if (_crossZoneFastGoAttemptsInArea >= 3 &&
                    (!_combatTownPortalEscapeSw.IsRunning || _combatTownPortalEscapeSw.Elapsed.TotalSeconds >= 12.0))
                {
                    bool anyCloseHostile = false;
                    try
                    {
                        anyCloseHostile = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                            .Any(m => m != null && m.IsValid && m.IsAliveHostile && m.IsTargetable && m.Distance <= 35f &&
                                      !ForbiddenRitesSuite.Routine.ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m));
                    }
                    catch { }

                    if (!anyCloseHostile)
                    {
                        _combatTownPortalEscapeSw.Restart();
                        try
                        {
                            var portalSkill = LokiPoe.InGameState.SkillBarHud.Skills?
                                .FirstOrDefault(s => s != null && string.Equals(s.InternalId, "BasicTownPortal", StringComparison.OrdinalIgnoreCase));
                            if (portalSkill != null)
                            {
                                LokiPoe.ProcessHookManager.ClearAllKeyStates();
                                var useRes = LokiPoe.InGameState.SkillBarHud.Use(portalSkill.Slot, false, false);
                                Log.InfoFormat("[PartyFollowTask] FastGoToZone stalled {0}x in combat zone — casting BasicTownPortal (slot={1} -> {2}) to sync from Town.",
                                    _crossZoneFastGoAttemptsInArea, portalSkill.Slot, useRes);
                                await Coroutine.Sleep(2700);
                                var spawnedPortal = LokiPoe.ObjectManager.GetObjectsByType<Portal>()
                                    .Where(p => p != null && p.IsValid && p.IsTargetable && p.Distance <= 45f)
                                    .OrderBy(p => p.Distance)
                                    .FirstOrDefault();
                                if (spawnedPortal != null)
                                {
                                    await Coroutines.InteractWith(spawnedPortal, false);
                                    await Coroutine.Sleep(1000);
                                    return true;
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            Log.WarnFormat("[PartyFollowTask] Combat-zone Town Portal fallback warning: {0}", ex.Message);
                        }
                    }
                }
            }

            if (_zoneSyncThrottleSw.IsRunning && _zoneSyncThrottleSw.ElapsedMilliseconds < 3500)
                return false;

            bool isHideout = LokiPoe.CurrentWorldArea != null && LokiPoe.CurrentWorldArea.IsHideoutArea;
            bool isTown = LokiPoe.CurrentWorldArea != null && LokiPoe.CurrentWorldArea.IsTown;
            if (ShouldUsePortalBeforeFastGoToZone(isHideout, isTown, _crossZoneFastGoAttemptsInArea) &&
                (!_portalThrottleSw.IsRunning || _portalThrottleSw.ElapsedMilliseconds >= 4000))
            {
                var portal = LokiPoe.ObjectManager.GetObjectsByType<Portal>()
                    .Where(p => p != null && p.IsValid && p.IsTargetable && p.Distance <= 55f)
                    .OrderBy(p => p.Distance)
                    .FirstOrDefault();

                if (portal != null)
                {
                    _portalThrottleSw.Restart();
                    if (portal.Distance > 16f && PlayerMoverManager.Current != null)
                    {
                        PlayerMoverManager.Current.MoveTowards(portal.Position);
                        await Coroutine.Sleep(150);
                        return true;
                    }
                    // Staggered portal-entry jitter (600-2400 ms) so multiple followers don't click simultaneously
                    await Coroutine.Sleep(_jitterRng.Next(600, 2400));
                    await Coroutines.InteractWith(portal, false);
                    await Coroutine.Sleep(900);
                    return true;
                }
            }

            _zoneSyncThrottleSw.Restart();
            _crossZoneFastGoAttemptsInArea++;
            try
            {
                var res = LokiPoe.InGameState.PartyHud.FastGoToZone(leaderName);
                Log.InfoFormat("[PartyFollowTask] Leader '{0}' in another zone — FastGoToZone returned {1}.", leaderName, res);
                await Coroutine.Sleep(1200);
                return true;
            }
            catch (Exception ex)
            {
                Log.WarnFormat("[PartyFollowTask] FastGoToZone('{0}') warning: {1}", leaderName, ex.Message);
                return false;
            }
        }

        private static async Task<bool> TryDisembarkAct4ShipAsync(string leaderName, Player leaderObj)
        {
            var area = LokiPoe.CurrentWorldArea;
            if (area == null || area.IsTown || area.IsHideoutArea)
                return false;

            string areaId = area.Id ?? string.Empty;
            string areaName = area.Name ?? string.Empty;
            if (!areaId.StartsWith("G4_", StringComparison.OrdinalIgnoreCase))
                return false;

            try
            {
                var myPos = LokiPoe.MyPosition;
                if (leaderObj != null && DreamPoeBot.Loki.Bot.Pathfinding.ExilePather.PathExistsBetween(myPos, leaderObj.Position))
                    return false;

                double lastPosAge = _lastSubFloorTransPosSw.IsRunning ? _lastSubFloorTransPosSw.Elapsed.TotalSeconds : double.MaxValue;
                var disembarkDoor = LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                    .Where(t => t != null && t.IsValid && t.IsTargetable && t.Distance <= 160f &&
                                IsAct4BoatDisembarkTransition(areaId, areaName, t.Name, t.Metadata) &&
                                !IsRecentlyUsedTransition(t.Position, _lastSubFloorTransPos, lastPosAge, cooldownSeconds: 8.0))
                    .OrderBy(t => t.Distance)
                    .FirstOrDefault();

                if (disembarkDoor != null)
                {
                    if (disembarkDoor.Distance > 20f && PlayerMoverManager.Current != null)
                    {
                        var approach = DreamPoeBot.Loki.Bot.Pathfinding.ExilePather.IsWalkable(disembarkDoor.Position)
                            ? disembarkDoor.Position
                            : DreamPoeBot.Loki.Bot.Pathfinding.ExilePather.FastWalkablePositionFor(disembarkDoor.Position, 25, true);
                        if (approach == DreamPoeBot.Common.Vector2i.Zero)
                            approach = disembarkDoor.Position;
                        if (PlayerMoverManager.Current.MoveTowards(approach))
                        {
                            await Coroutine.Sleep(120);
                            return true;
                        }
                    }

                    var beforePos = LokiPoe.MyPosition;
                    uint beforeHash = LokiPoe.LocalData.AreaHash;
                    _lastSubFloorTransPos = disembarkDoor.Position;
                    _lastSubFloorTransPosSw.Restart();
                    Log.InfoFormat("[PartyFollowTask] Disembarking Act 4 arrival ship via '{0}' @ {1} to follow '{2}'.",
                        disembarkDoor.Name, disembarkDoor.Position, leaderName);
                    await Coroutines.FinishCurrentAction();
                    await Coroutines.InteractWith(disembarkDoor, false);
                    for (int step = 0; step < 20; step++)
                    {
                        await Coroutine.Sleep(100);
                        if (!LokiPoe.IsInGame)
                            break;
                        if (LokiPoe.LocalData.AreaHash != beforeHash || LokiPoe.MyPosition.Distance(beforePos) > 45f)
                            break;
                    }
                    try { DreamPoeBot.Loki.Bot.Pathfinding.ExilePather.Reload(true); } catch { }
                    return true;
                }

                var shipAnchor = LokiPoe.ObjectManager.Objects
                    .Where(o => o != null && o.IsValid && o.Distance <= 220f &&
                                !((o.Metadata ?? string.Empty).Contains("PrisonDock", StringComparison.OrdinalIgnoreCase)) &&
                                ((o.Metadata ?? string.Empty).Contains("ShipGangplankDown", StringComparison.OrdinalIgnoreCase) ||
                                 (o.Metadata ?? string.Empty).Contains("SubsceneShip", StringComparison.OrdinalIgnoreCase)))
                    .OrderByDescending(o => (o.Metadata ?? string.Empty).Contains("ShipGangplankDown", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                    .ThenBy(o => o.Distance)
                    .FirstOrDefault();

                if (shipAnchor != null && PlayerMoverManager.Current != null)
                {
                    var gangplankWalk = DreamPoeBot.Loki.Bot.Pathfinding.ExilePather.FastWalkablePositionFor(shipAnchor.Position, 35, true);
                    if (gangplankWalk != DreamPoeBot.Common.Vector2i.Zero &&
                        myPos.Distance(gangplankWalk) > 15f &&
                        DreamPoeBot.Loki.Bot.Pathfinding.ExilePather.PathExistsBetween(myPos, gangplankWalk) &&
                        PlayerMoverManager.Current.MoveTowards(gangplankWalk))
                    {
                        await Coroutine.Sleep(120);
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                Log.WarnFormat("[PartyFollowTask] TryDisembarkAct4ShipAsync warning: {0}", ex.Message);
            }

            return false;
        }

        private static async Task<bool> TryRecoverViaTrialLiftAsync(string leaderName, float distToLeader)
        {
            if (PlayerMoverManager.Current == null)
                return false;

            try
            {
                var myPos = LokiPoe.MyPosition;

                // 1. If a targetable wall/lever LiftButton (excluding platform trigger) is reachable on our side, click it to summon the lift.
                var liftButton = LokiPoe.ObjectManager.Objects
                    .Where(o => o != null && o.IsValid && o.IsTargetable && o.Distance <= 160f &&
                                (o.Metadata ?? string.Empty).Contains("LiftButton", StringComparison.OrdinalIgnoreCase) &&
                                !(o.Metadata ?? string.Empty).Contains("Platform", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(o => o.Distance)
                    .FirstOrDefault();

                if (liftButton != null)
                {
                    var btnWalk = DreamPoeBot.Loki.Bot.Pathfinding.ExilePather.IsWalkable(liftButton.Position)
                        ? liftButton.Position
                        : DreamPoeBot.Loki.Bot.Pathfinding.ExilePather.FastWalkablePositionFor(liftButton.Position, 15, true);
                    if (btnWalk != DreamPoeBot.Common.Vector2i.Zero &&
                        DreamPoeBot.Loki.Bot.Pathfinding.ExilePather.PathExistsBetween(myPos, btnWalk))
                    {
                        if (liftButton.Distance > 24f)
                        {
                            PlayerMoverManager.Current.MoveTowards(btnWalk);
                            await Coroutine.Sleep(120);
                            return true;
                        }
                        if (!_liftInteractSw.IsRunning || _liftInteractSw.ElapsedMilliseconds >= 900)
                        {
                            _liftInteractSw.Restart();
                            Log.InfoFormat("[PartyFollowTask] Separated from '{0}' (dist={1:F1}) by Trial lift — clicking LiftButton @ {2}.",
                                leaderName, distToLeader, liftButton.Position);
                            await Coroutines.FinishCurrentAction();
                            await Coroutines.InteractWith(liftButton, false);
                            await Coroutine.Sleep(450);
                        }
                        return true;
                    }
                }

                // 2. Otherwise step onto any reachable LiftPlatformLarge / LiftButton_Platform center so the elevator carries us across.
                var platform = LokiPoe.ObjectManager.Objects
                    .Where(o => o != null && o.IsValid && o.Distance <= 140f &&
                                ((o.Metadata ?? string.Empty).Contains("LiftPlatform", StringComparison.OrdinalIgnoreCase) ||
                                 (o.Metadata ?? string.Empty).Contains("LiftButton_Platform", StringComparison.OrdinalIgnoreCase)))
                    .OrderBy(o => o.Distance)
                    .FirstOrDefault();

                if (platform != null)
                {
                    var liftWalk = DreamPoeBot.Loki.Bot.Pathfinding.ExilePather.IsWalkable(platform.Position)
                        ? platform.Position
                        : DreamPoeBot.Loki.Bot.Pathfinding.ExilePather.FastWalkablePositionFor(platform.Position, 15, true);
                    if (liftWalk != DreamPoeBot.Common.Vector2i.Zero &&
                        liftWalk.Distance(platform.Position) <= 20f &&
                        DreamPoeBot.Loki.Bot.Pathfinding.ExilePather.PathExistsBetween(myPos, liftWalk))
                    {
                        if (myPos.Distance(liftWalk) > 8f)
                        {
                            PlayerMoverManager.Current.MoveTowards(liftWalk);
                            await Coroutine.Sleep(120);
                        }
                        else
                        {
                            await Coroutine.Sleep(250);
                        }
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                Log.WarnFormat("[PartyFollowTask] TryRecoverViaTrialLiftAsync warning: {0}", ex.Message);
            }

            return false;
        }

        private static AreaTransition FindBestSubFloorTransition()
        {
            try
            {
                double lastPosAge = _lastSubFloorTransPosSw.IsRunning ? _lastSubFloorTransPosSw.Elapsed.TotalSeconds : double.MaxValue;
                var candidates = LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                    .Where(t => t != null && t.IsValid && t.IsTargetable && t.Distance <= 120f)
                    .Where(t => !IsRecentlyUsedTransition(t.Position, _lastSubFloorTransPos, lastPosAge))
                    .OrderByDescending(t => IsPreferredSubFloorTransitionName(t.Name))
                    .ThenBy(t => t.Distance)
                    .ToList();
                return candidates.FirstOrDefault();
            }
            catch
            {
                return null;
            }
        }

        private static async Task<bool> NavigateToSubFloorTransitionAsync(
            AreaTransition subFloorTrans,
            string leaderName,
            float distToLeader)
        {
            if (subFloorTrans.Distance > 20f && PlayerMoverManager.Current != null)
            {
                PlayerMoverManager.Current.MoveTowards(subFloorTrans.Position);
                if (!_moveLogThrottleSw.IsRunning || _moveLogThrottleSw.ElapsedMilliseconds >= 3000)
                {
                    _moveLogThrottleSw.Restart();
                    Log.InfoFormat("[PartyFollowTask] Same-zone path to '{0}' stalled (dist={1:F1}) — moving to nearby transition '{2}' (dist={3:F1}).",
                        leaderName, distToLeader, subFloorTrans.Name, subFloorTrans.Distance);
                }
                await Coroutine.Sleep(150);
                return true;
            }

            _subFloorTransitionSw.Restart();
            _lastSubFloorTransPos = subFloorTrans.Position;
            _lastSubFloorTransPosSw.Restart();
            _farLeaderStallSw.Reset();
            _farLeaderBestDist = float.MaxValue;
            Log.InfoFormat("[PartyFollowTask] Same-zone path to '{0}' stalled (dist={1:F1}) — interacting with transition '{2}' to follow across sub-floor.",
                leaderName, distToLeader, subFloorTrans.Name);
            await Coroutines.InteractWith(subFloorTrans, false);
            await Coroutine.Sleep(900);
            return true;
        }

        private static Player FindLeaderObject(string leaderName)
        {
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
    }
}
