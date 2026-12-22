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
        private static readonly Random _jitterRng = new Random();
        private static DreamPoeBot.Common.Vector2i _lastKnownLeaderPos;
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
            _missingLeaderSw.Reset();
            _lastKnownLeaderPos = DreamPoeBot.Common.Vector2i.Zero;
            _lastKnownLeaderAreaHash = 0;
            _lastLeaderHealthPct = 100f;
            _dangerSnapLogSw.Reset();
            IsWaitingForLeaderOrInvite = false;
        }

        public void Stop()
        {
            _inviteThrottleSw.Reset();
            _zoneSyncThrottleSw.Reset();
            _moveLogThrottleSw.Reset();
            _portalThrottleSw.Reset();
            _missingLeaderSw.Reset();
            _lastKnownLeaderPos = DreamPoeBot.Common.Vector2i.Zero;
            _lastKnownLeaderAreaHash = 0;
            _lastLeaderHealthPct = 100f;
            _dangerSnapLogSw.Reset();
            IsWaitingForLeaderOrInvite = false;
        }

        public static int ComputeEffectiveFollowDistance(
            int configuredFollowMax,
            int configuredFollowMin,
            float leaderHealthPct,
            float prevLeaderHealthPct,
            bool rareOrUniqueNearLeader)
        {
            int normalMax = Math.Max(configuredFollowMax, configuredFollowMin + 4);
            bool leaderLow = leaderHealthPct > 0f && leaderHealthPct < 75f;
            bool leaderTakingDamage = leaderHealthPct > 0f && prevLeaderHealthPct > 0f && (leaderHealthPct + 1.5f) < prevLeaderHealthPct;
            if (leaderLow || leaderTakingDamage || rareOrUniqueNearLeader)
                return Math.Min(normalMax, 22);
            return normalMax;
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
                            openedSocialByUs = true;
                            await Coroutine.Sleep(350);
                        }
                        var invRes = LokiPoe.InGameState.SocialUi.HandlePendingPartyInviteNew(leaderName, true);
                        Log.InfoFormat("[PartyFollowTask] Pending party invite check for leader '{0}' returned {1}.", leaderName, invRes);
                        await Coroutine.Sleep(300);
                        if (openedSocialByUs && LokiPoe.InGameState.SocialUi.IsOpened)
                        {
                            LokiPoe.Input.SimulateKeyEvent(System.Windows.Forms.Keys.J, true, false, false);
                            await Coroutine.Sleep(200);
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
                _lastKnownLeaderPos = DreamPoeBot.Common.Vector2i.Zero;
                _missingLeaderSw.Reset();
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
                int followMax = ComputeEffectiveFollowDistance(
                    settings.FollowDistance,
                    settings.FollowMinDistance,
                    leaderHpPct,
                    _lastLeaderHealthPct,
                    rareOrUniqueNearLeader);
                bool dangerSnapActive = followMax < Math.Max(settings.FollowDistance, settings.FollowMinDistance + 4);
                _lastLeaderHealthPct = leaderHpPct > 0f ? leaderHpPct : _lastLeaderHealthPct;

                if (dangerSnapActive && (!_dangerSnapLogSw.IsRunning || _dangerSnapLogSw.ElapsedMilliseconds >= 4000))
                {
                    _dangerSnapLogSw.Restart();
                    Log.InfoFormat("[PartyFollowTask] Leader-danger snap active (leaderHP={0:F0}%, rareOrUnique={1}, leash={2}f, dist={3:F1}).",
                        leaderHpPct, rareOrUniqueNearLeader, followMax, dist);
                }

                if (dist <= followMax)
                {
                    // Keep waiting flag set so LoopWatchdog does not fire false checkpoint respawns
                    // while the follower is parked beside an idle/stopped leader.
                    IsWaitingForLeaderOrInvite = true;
                    return false; // Close enough — let CombatTask / LootTask run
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
                            float maxStandOff = dangerSnapActive ? 10f : 22f;
                            float standOff = Math.Clamp(settings.FollowMinDistance, 5, (int)maxStandOff);
                            dest = new DreamPoeBot.Common.Vector2i(
                                dest.X + (int)(dx / len * standOff),
                                dest.Y + (int)(dy / len * standOff));
                        }
                    }

                    bool moved = PlayerMoverManager.Current.MoveTowards(dest);
                    if (!moved)
                    {
                        // Mover returned false (e.g., leader's far tile is blacklisted after stalls in a winding zone).
                        // Step toward an intermediate walkable point closer to the leader, and if still stalled, try FastGoToZone.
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
                        if (!stepped && (!_zoneSyncThrottleSw.IsRunning || _zoneSyncThrottleSw.ElapsedMilliseconds >= 8000))
                        {
                            _zoneSyncThrottleSw.Restart();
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
            if (_zoneSyncThrottleSw.IsRunning && _zoneSyncThrottleSw.ElapsedMilliseconds < 3500)
                return false;

            bool inHideoutOrTown = LokiPoe.CurrentWorldArea != null &&
                                   (LokiPoe.CurrentWorldArea.IsHideoutArea || LokiPoe.CurrentWorldArea.IsTown);
            if (inHideoutOrTown && (!_portalThrottleSw.IsRunning || _portalThrottleSw.ElapsedMilliseconds >= 4000))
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
