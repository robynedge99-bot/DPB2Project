using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using DreamPoeBot.BotFramework;
using DreamPoeBot.Common;
using DreamPoeBot.Loki.Bot;
using DreamPoeBot.Loki.Bot.Pathfinding;
using DreamPoeBot.Loki.Common;
using DreamPoeBot.Loki.Coroutine;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.GameData;
using DreamPoeBot.Loki.Game.Objects;
using DreamPoeBot.Loki.RemoteMemoryObjects;
using log4net;
using CheckBox = System.Windows.Controls.CheckBox;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Label = System.Windows.Controls.Label;
using Message = DreamPoeBot.Loki.Bot.Message;
using Orientation = System.Windows.Controls.Orientation;
using TextBox = System.Windows.Controls.TextBox;
using UserControl = System.Windows.Controls.UserControl;
using Keys = System.Windows.Forms.Keys;
using ConverseResult = DreamPoeBot.Loki.Game.LokiPoe.InGameState.ConverseResult;
using Element = DreamPoeBot.Loki.Element;
using ForbiddenRitesSuite.Routine;

namespace ForbiddenRitesSuite.Bot
{
    public sealed class LootAndInteractTask : ITask
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();
        private static readonly HashSet<int> _permanentlyActivatedCheckpoints = new HashSet<int>();
        private static readonly Dictionary<int, int> _attemptCounts = new Dictionary<int, int>();
        private static readonly Dictionary<int, int> _moveAttemptCounts = new Dictionary<int, int>();
        private static readonly Dictionary<int, long> _tempUnreachableUntilMs = new Dictionary<int, long>();
        private static readonly Stopwatch _reachabilityEpochSw = Stopwatch.StartNew();
        private int _approachTargetId;
        private float _approachBestDist = float.MaxValue;
        private readonly Stopwatch _approachProgressSw = new Stopwatch();
        private readonly Stopwatch _approachTickGapSw = new Stopwatch();
        private uint _approachAreaHash;
        private static readonly HashSet<int> _blacklistedIds = new HashSet<int>();
        private static readonly Dictionary<int, (long WindowStartMs, int Count)> _interactSuccessWindow = new Dictionary<int, (long WindowStartMs, int Count)>();
        internal const int InteractionLoopThreshold = 3;
        internal const long InteractionLoopWindowMs = 5000;
        internal const long InteractionLoopCooldownMs = 10000;
        private static readonly List<Vector2i> _persistedCompletedPoiPositions = new List<Vector2i>();
        private static readonly Dictionary<int, int> _strongboxUpgradeAttempts = new Dictionary<int, int>();
        private static readonly HashSet<int> _activatedFracturingMirrorIds = new HashSet<int>();
        private static readonly List<(string Name, Vector2i Pos)> _fieldDroppedItems = new List<(string Name, Vector2i Pos)>();

        public static void MarkFieldDroppedItem(string itemName, Vector2i pos)
        {
            if (string.IsNullOrWhiteSpace(itemName) || pos == Vector2i.Zero)
                return;
            _fieldDroppedItems.Add((itemName, pos));
        }
        private static readonly HashSet<int> _vaalAttemptedMonolithIds = new HashSet<int>();
        private static readonly Dictionary<int, Stopwatch> _activeStrongboxSw = new Dictionary<int, Stopwatch>();
        private static readonly Dictionary<int, Stopwatch> _npcThrottle = new Dictionary<int, Stopwatch>();
        private static uint _lastAreaHash;
        private static readonly Dictionary<int, (Vector2i Pos, string Label)> _pendingBacktrackPois = new Dictionary<int, (Vector2i Pos, string Label)>();
        private static readonly HashSet<int> _backtrackCompletedIds = new HashSet<int>();
        private static int _activeBacktrackPoiId;
        private static readonly Stopwatch _backtrackLogSw = Stopwatch.StartNew();
        private static bool _inspectedRitualFavorsThisArea;
        private static int _ritualShopOpenAttempts;
        private static readonly Stopwatch _ritualShopRetrySw = new Stopwatch();
        private static readonly HashSet<int> _seenRitualAltarIdsThisArea = new HashSet<int>();
        private static bool _sawActiveRitualThisArea;
        private static Vector2i _lastCrackedEssencePos = Vector2i.Zero;
        private static uint _lastCrackedEssenceHash;
        private static readonly Stopwatch _activeEssenceSw = new Stopwatch();
        private static long _lastEssenceHostileSeenMs;
        private static Vector2i _lastActivatedStrongboxPos = Vector2i.Zero;
        private static uint _lastActivatedStrongboxHash;
        private static readonly Stopwatch _activeStrongboxEncounterSw = new Stopwatch();
        private static long _lastStrongboxHostileSeenMs;
        private static long _strongboxUnlockedAtMs;
        private static Vector2i _lastActivatedBreachPos = Vector2i.Zero;
        private static uint _lastActivatedBreachHash;
        private static readonly Stopwatch _activeBreachSw = new Stopwatch();
        private static readonly Stopwatch _breachStabilizedSw = new Stopwatch();
        private static readonly Stopwatch _breachSkillActivateSw = new Stopwatch();
        private static bool _breachUniqueSeenAfterStabilize;
        private static Vector2i _lastActivatedAbyssPos = Vector2i.Zero;
        private static uint _lastActivatedAbyssHash;
        private static readonly Stopwatch _activeAbyssSw = new Stopwatch();
        private static int _stickyMechanicPoiId;

        private sealed class PendingLootTelemetry
        {
            public int Id;
            public Vector2i Pos;
            public string Name;
            public string Rarity;
            public string ItemClass;
            public double EstimatedEx;
            public int Stack;
            public long SeenMs;
        }

        private static readonly Stopwatch _lootSessionSw = Stopwatch.StartNew();
        private static readonly Dictionary<int, PendingLootTelemetry> _pendingLootTelemetry =
            new Dictionary<int, PendingLootTelemetry>();
        private static readonly HashSet<int> _exhaustedRelayIds = new HashSet<int>();

        internal static bool HasUninspectedRitualFavorsReady(uint currentHash)
        {
            if (_inspectedRitualFavorsThisArea)
                return false;
            try
            {
                if (GetTotalRitualsInCurrentZone(currentHash) <= 0)
                    return false;
                return !LokiPoe.InstanceInfo.Ritual.IsRitualActive &&
                       !ZoneExplorerTask.IsActiveRitualArena(LokiPoe.MyPosition) &&
                       (LokiPoe.InstanceInfo.Ritual.RitualsRemaining == 0 || ZoneExplorerTask.IsFrontierExhaustedForCurrentArea) &&
                       LokiPoe.InstanceInfo.Ritual.Tributes >= 150 &&
                       LokiPoe.InstanceInfo.Ritual.Tributes < 1000000 &&
                       LokiPoe.InGameState.ShowRitualRewardUi.IsOpened;
            }
            catch { return false; }
        }

        private static void SyncAreaHash(uint hash)
        {
            if (hash != _lastAreaHash)
            {
                _lastAreaHash = hash;
                _stickyMechanicPoiId = 0;
                _pendingLootTelemetry.Clear();
                _activeBacktrackPoiId = 0;
                _permanentlyActivatedCheckpoints.Clear();
                _pendingBacktrackPois.Clear();
                _backtrackCompletedIds.Clear();
                _attemptCounts.Clear();
                _moveAttemptCounts.Clear();
                _tempUnreachableUntilMs.Clear();
                _interactSuccessWindow.Clear();
                _blacklistedIds.Clear();
                _persistedCompletedPoiPositions.Clear();
                _strongboxUpgradeAttempts.Clear();
                _activatedFracturingMirrorIds.Clear();
                _fieldDroppedItems.Clear();
                _vaalAttemptedMonolithIds.Clear();
                _activeStrongboxSw.Clear();
                _npcThrottle.Clear();
                _seenRitualAltarIdsThisArea.Clear();
                _sawActiveRitualThisArea = false;
                _inspectedRitualFavorsThisArea = false;
                _ritualShopOpenAttempts = 0;
                _ritualShopRetrySw.Reset();
                _lastActivatedBreachPos = Vector2i.Zero;
                _lastActivatedBreachHash = 0;
                _activeBreachSw.Reset();
                _breachStabilizedSw.Reset();
                _breachUniqueSeenAfterStabilize = false;
                _lastActivatedAbyssPos = Vector2i.Zero;
                _lastActivatedAbyssHash = 0;
                _activeAbyssSw.Reset();
                _exhaustedRelayIds.Clear();

                if (hash != 0 && MapSessionStateStore.TryGet(hash, out var persisted))
                {
                    int restoredIds = 0;
                    if (persisted.CompletedPoiIds != null)
                    {
                        foreach (int id in persisted.CompletedPoiIds)
                        {
                            if (id != 0 && _blacklistedIds.Add(id))
                                restoredIds++;
                        }
                    }
                    if (persisted.CompletedPoiPositions != null)
                    {
                        foreach (var pt in persisted.CompletedPoiPositions)
                        {
                            if (pt != null && pt.Length >= 2)
                                _persistedCompletedPoiPositions.Add(new Vector2i(pt[0], pt[1]));
                        }
                    }
                    if (restoredIds > 0 || _persistedCompletedPoiPositions.Count > 0)
                    {
                        Log.InfoFormat("[MechanicTracker] Restored {0} completed/blacklisted POI ID(s) and {1} position(s) for AreaHash=0x{2:X}.",
                            restoredIds, _persistedCompletedPoiPositions.Count, hash);
                    }
                }
            }
        }

        internal static bool IsIdBlacklistedOrUnreachable(int id)
        {
            return _blacklistedIds.Contains(id) || IsTemporarilyUnreachable(id);
        }

        public static bool IsPoiCompletedOrBlacklisted(int objectId, Vector2i pos)
        {
            if (objectId != 0 && (_blacklistedIds.Contains(objectId) || IsTemporarilyUnreachable(objectId)))
                return true;
            if (pos != Vector2i.Zero && _persistedCompletedPoiPositions.Any(p => p.Distance(pos) <= 18f))
                return true;
            if (_lastAreaHash != 0 && _discoveredMechanicsByArea.TryGetValue(_lastAreaHash, out var areaPois))
            {
                if (objectId != 0 && areaPois.TryGetValue(objectId, out var byId) && byId.Completed)
                    return true;
                if (pos != Vector2i.Zero && areaPois.Values.Any(p => p.Completed && p.Position.Distance(pos) <= 18f))
                    return true;
            }
            return false;
        }

        private static readonly List<(uint AreaHash, string FullName, Vector2i Pos)> _fieldDroppedTrash =
            new List<(uint AreaHash, string FullName, Vector2i Pos)>();

        public static bool IsAbyssIconTimedOut(Vector2i pos)
        {
            if (pos == Vector2i.Zero) return false;
            return _timedOutAbyssIconPositions.Any(tp => tp.Distance(pos) <= 45f);
        }

        public static void MarkFieldDroppedTrash(string fullName, Vector2i pos)
        {
            if (string.IsNullOrWhiteSpace(fullName) || pos == Vector2i.Zero)
                return;
            uint hash = 0;
            try { hash = LokiPoe.LocalData.AreaHash; } catch { }
            lock (_fieldDroppedTrash)
            {
                _fieldDroppedTrash.RemoveAll(e => e.AreaHash != hash);
                _fieldDroppedTrash.Add((hash, fullName, pos));
            }
            var toRemove = _pendingBacktrackPois
                .Where(kvp => kvp.Value.Pos.Distance(pos) <= 50f &&
                              kvp.Value.Label != null &&
                              kvp.Value.Label.IndexOf(fullName, StringComparison.OrdinalIgnoreCase) >= 0)
                .Select(kvp => kvp.Key)
                .ToList();
            foreach (int k in toRemove)
            {
                _pendingBacktrackPois.Remove(k);
                _blacklistedIds.Add(k);
                if (_activeBacktrackPoiId == k) _activeBacktrackPoiId = 0;
            }
        }

        private static bool IsFieldDroppedTrash(string fullName, Vector2i pos)
        {
            if (string.IsNullOrWhiteSpace(fullName) || pos == Vector2i.Zero)
                return false;
            uint hash = 0;
            try { hash = LokiPoe.LocalData.AreaHash; } catch { }
            lock (_fieldDroppedTrash)
            {
                for (int i = 0; i < _fieldDroppedTrash.Count; i++)
                {
                    var e = _fieldDroppedTrash[i];
                    if (e.AreaHash == hash &&
                        string.Equals(e.FullName, fullName, StringComparison.OrdinalIgnoreCase) &&
                        e.Pos.Distance(pos) <= 50f)
                        return true;
                }
            }
            return false;
        }

        internal static void MarkObjectBlacklisted(int id, Vector2i pos = default)
        {
            _blacklistedIds.Add(id);
            _pendingBacktrackPois.Remove(id);
            if (pos == Vector2i.Zero && id != 0)
            {
                try { pos = LokiPoe.ObjectManager.GetObjectById(id)?.Position ?? Vector2i.Zero; } catch { }
            }
            if (pos != Vector2i.Zero && _persistedCompletedPoiPositions.All(p => p.Distance(pos) > 12f))
                _persistedCompletedPoiPositions.Add(pos);
            if (_lastAreaHash != 0)
            {
                MapSessionStateStore.RecordCompletedPoi(_lastAreaHash, id, pos);
                if (id != 0)
                    AtlasProgressionService.RecordPoiFailed(_lastAreaHash, id);
            }
        }

        private static bool IsRitualAltarEntity(NetworkObject o)
        {
            if (o == null || !o.IsValid || o is Monster)
                return false;
            string meta = o.Metadata ?? string.Empty;
            if (meta.Contains("Daemon", StringComparison.OrdinalIgnoreCase))
                return false;
            string name = o.Name ?? string.Empty;
            return meta.Contains("RitualRuneInteractable", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("RitualRuneObject", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("CanopyRitualAltar", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("Ritual Altar", StringComparison.OrdinalIgnoreCase);
        }

        public static int GetTotalRitualsInCurrentZone(uint areaHash)
        {
            SyncAreaHash(areaHash);
            try
            {
                if (LokiPoe.InstanceInfo.Ritual.IsRitualActive)
                    _sawActiveRitualThisArea = true;
            }
            catch { }

            try
            {
                var objs = LokiPoe.ObjectManager.Objects;
                if (objs != null)
                {
                    foreach (var o in objs)
                    {
                        if (IsRitualAltarEntity(o))
                            _seenRitualAltarIdsThisArea.Add(o.Id);
                    }
                }
            }
            catch { }

            try
            {
                var sleeping = LokiPoe.ObjectManager.SleepingObjects;
                if (sleeping != null)
                {
                    foreach (var o in sleeping)
                    {
                        if (IsRitualAltarEntity(o))
                            _seenRitualAltarIdsThisArea.Add(o.Id);
                    }
                }
            }
            catch { }

            return Math.Max(_seenRitualAltarIdsThisArea.Count, _sawActiveRitualThisArea ? 1 : 0);
        }

        public static Vector2i GetActiveEssenceCenter() => _lastCrackedEssencePos;

        public const long StrongboxEncounterTimeoutMs = 75000;
        public const float StrongboxEncounterLeashDist = 220f;
        public const float StrongboxHostileClearRadius = 125f;

        public static Vector2i GetActiveStrongboxCenter() => _lastActivatedStrongboxPos;

        public static bool HasActiveStrongboxEncounter(uint areaHash, Vector2i myPos)
        {
            if (!_activeStrongboxEncounterSw.IsRunning || _lastActivatedStrongboxHash != areaHash || _lastActivatedStrongboxPos == Vector2i.Zero)
                return false;
            long elapsed = _activeStrongboxEncounterSw.ElapsedMilliseconds;
            if (elapsed >= StrongboxEncounterTimeoutMs || myPos.Distance(_lastActivatedStrongboxPos) > StrongboxEncounterLeashDist)
            {
                _activeStrongboxEncounterSw.Stop();
                return false;
            }
            // Initial wave-spawn grace period right after clicking Strongbox
            if (elapsed < 4500)
                return true;

            bool boxStillLocked = LokiPoe.ObjectManager.GetObjectsByType<Chest>()
                .Any(ch => ch != null && ch.IsValid && ch.IsStrongBox && !ch.IsOpened && ch.IsLocked &&
                           ch.Position.Distance(_lastActivatedStrongboxPos) <= 20f);

            bool hostilesNearBox = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                .Any(m => m != null && m.IsValid && m.IsAliveHostile && m.IsTargetable &&
                          (!m.IsHidden || m.Position.Distance(_lastActivatedStrongboxPos) <= 95f) &&
                          !m.CannotDie && !m.IsImprisoned &&
                          m.Position.Distance(_lastActivatedStrongboxPos) <= StrongboxHostileClearRadius &&
                          !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m) && !ForbiddenRitesRoutine.IsDamageImmune(m));
            if (hostilesNearBox)
            {
                _lastStrongboxHostileSeenMs = elapsed;
                return true;
            }
            if (boxStillLocked)
                return true;

            if (_strongboxUnlockedAtMs == 0)
                _strongboxUnlockedAtMs = elapsed;

            // Hold 3.5s after Strongbox unlocks and last wave mob dies so loot pops and labels materialize
            long lastEventMs = Math.Max(_strongboxUnlockedAtMs, _lastStrongboxHostileSeenMs);
            if (elapsed - lastEventMs < 3500)
                return true;

            _activeStrongboxEncounterSw.Stop();
            return false;
        }

        public static bool HasActiveEssenceEncounter(uint areaHash, Vector2i myPos)
        {
            if (!_activeEssenceSw.IsRunning || _lastCrackedEssenceHash != areaHash || _lastCrackedEssencePos == Vector2i.Zero)
                return false;
            long elapsed = _activeEssenceSw.ElapsedMilliseconds;
            if (elapsed >= 30000 || myPos.Distance(_lastCrackedEssencePos) > 85f)
            {
                _activeEssenceSw.Stop();
                return false;
            }
            if (elapsed < 4000)
                return true;

            bool hostilesNearEssence = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                .Any(m => m != null && m.IsValid && m.IsAliveHostile && m.IsTargetable && !m.IsHidden && !m.CannotDie && !m.IsImprisoned &&
                          m.Position.Distance(_lastCrackedEssencePos) <= 75f &&
                          !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m) && !ForbiddenRitesRoutine.IsDamageImmune(m));
            if (hostilesNearEssence)
            {
                _lastEssenceHostileSeenMs = elapsed;
                return true;
            }

            if (elapsed < 6000)
            {
                bool submergedNearEssence = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                    .Any(m => m != null && m.IsValid && m.IsAliveHostile && m.IsHidden &&
                              m.Position.Distance(_lastCrackedEssencePos) <= 75f &&
                              !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m));
                if (submergedNearEssence)
                    return true;
            }

            // Hold for 2.0s after the last Essence monster dies so LootAndInteractTask picks up the dropped Essence
            if (_lastEssenceHostileSeenMs > 0 && elapsed - _lastEssenceHostileSeenMs < 2000)
                return true;

            _activeEssenceSw.Stop();
            return false;
        }

        public static void NotifyBreachActivated(uint areaHash, Vector2i pos)
        {
            if (areaHash == 0 || pos == Vector2i.Zero)
                return;
            _lastActivatedBreachHash = areaHash;
            _lastActivatedBreachPos = pos;
            _activeBreachSw.Restart();
            _breachStabilizedSw.Reset();
            _breachUniqueSeenAfterStabilize = false;
            Log.InfoFormat("[BreachTracker] Activated Breach/Brequel @ {0} — holding anchor until waves clear.", pos);
        }

        public static bool HasActiveBreachEncounter(uint areaHash, Vector2i myPos, out Vector2i breachCenter)
        {
            breachCenter = Vector2i.Zero;
            if (areaHash == 0)
                return false;

            bool breachBarOpen = false;
            bool breachCompleteVisible = false;
            try
            {
                breachBarOpen = LokiPoe.InGameState.EncounterDisplayUi.BreachEncounterUi.IsOpened;
                breachCompleteVisible = LokiPoe.InGameState.EncounterDisplayUi.BreachEncounterUi.BreachComleteTextVisible;
            }
            catch { }

            if (breachCompleteVisible && !breachBarOpen)
            {
                // When a Breach stabilizes, a Unique Breach boss often spawns back at the Breach origin (_lastActivatedBreachPos).
                // Walk back to _lastActivatedBreachPos and hold briefly until any spawned Unique Breach monster is killed!
                if (_lastActivatedBreachHash == areaHash && _lastActivatedBreachPos != Vector2i.Zero)
                {
                    if (!_breachStabilizedSw.IsRunning)
                    {
                        _breachStabilizedSw.Restart();
                        _breachUniqueSeenAfterStabilize = false;
                        Log.InfoFormat("[BreachTracker] Breach stabilized — returning to origin {0} to check/kill Unique Breach spawn.", _lastActivatedBreachPos);
                    }

                    var uniqueBreachMob = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                        .FirstOrDefault(m =>
                        {
                            if (m == null || !m.IsValid || !m.IsAliveHostile || m.IsHidden ||
                                !m.IsTargetable || m.CannotDie || m.IsImprisoned)
                                return false;
                            if (m.Rarity < Rarity.Unique)
                                return false;
                            if (m.Position.Distance(_lastActivatedBreachPos) > 165f)
                                return false;
                            if (ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m) || ForbiddenRitesRoutine.IsDamageImmune(m))
                                return false;
                            string meta = m.Metadata ?? string.Empty;
                            return meta.Contains("Breach", StringComparison.OrdinalIgnoreCase) ||
                                   meta.Contains("Brequel", StringComparison.OrdinalIgnoreCase) ||
                                   meta.Contains("Hive", StringComparison.OrdinalIgnoreCase);
                        });

                    if (uniqueBreachMob != null)
                    {
                        _breachUniqueSeenAfterStabilize = true;
                        if (_breachStabilizedSw.ElapsedMilliseconds < 45000)
                        {
                            breachCenter = uniqueBreachMob.Position;
                            return true;
                        }
                    }
                    else
                    {
                        long stabMs = _breachStabilizedSw.ElapsedMilliseconds;
                        bool stillReturningToOrigin = myPos.Distance(_lastActivatedBreachPos) > 45f && stabMs < 12000;
                        bool waitingForSpawnSettle = !_breachUniqueSeenAfterStabilize && stabMs < 6000;
                        if (stillReturningToOrigin || waitingForSpawnSettle)
                        {
                            breachCenter = _lastActivatedBreachPos;
                            return true;
                        }
                    }
                }

                _activeBreachSw.Stop();
                _breachStabilizedSw.Reset();
                return false;
            }

            bool timerActive = breachBarOpen;
            if (!timerActive)
            {
                try { timerActive = LokiPoe.InGameState.VisibleTimersUi.IsOpened; } catch { }
            }

            if (_activeBreachSw.IsRunning && _lastActivatedBreachHash == areaHash && _lastActivatedBreachPos != Vector2i.Zero)
            {
                long elapsed = _activeBreachSw.ElapsedMilliseconds;
                if (elapsed >= 90000)
                {
                    _activeBreachSw.Stop();
                }
                else
                {
                    bool breachMobNear = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                        .Any(m =>
                        {
                            if (m == null || !m.IsValid || !m.IsAliveHostile || m.IsHidden ||
                                !m.IsTargetable || m.CannotDie || m.IsImprisoned)
                                return false;
                            if (m.Position.Distance(_lastActivatedBreachPos) > 165f)
                                return false;
                            if (ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m) || ForbiddenRitesRoutine.IsDamageImmune(m))
                                return false;
                            string meta = m.Metadata ?? string.Empty;
                            return meta.Contains("Breach", StringComparison.OrdinalIgnoreCase) ||
                                   meta.Contains("Brequel", StringComparison.OrdinalIgnoreCase) ||
                                   meta.Contains("Hive", StringComparison.OrdinalIgnoreCase);
                        });

                    if (elapsed < 12000 || timerActive || breachMobNear)
                    {
                        breachCenter = _lastActivatedBreachPos;
                        return true;
                    }
                    _activeBreachSw.Stop();
                }
            }

            bool fallbackBreachMobNear = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                .Any(m =>
                {
                    if (m == null || !m.IsValid || !m.IsAliveHostile || m.IsHidden ||
                        !m.IsTargetable || m.CannotDie || m.IsImprisoned || m.Distance > 160f)
                        return false;
                    if (ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m) || ForbiddenRitesRoutine.IsDamageImmune(m))
                        return false;
                    string meta = m.Metadata ?? string.Empty;
                    return meta.Contains("Breach", StringComparison.OrdinalIgnoreCase) ||
                           meta.Contains("Brequel", StringComparison.OrdinalIgnoreCase) ||
                           meta.Contains("Hive", StringComparison.OrdinalIgnoreCase);
                });

            if (timerActive || fallbackBreachMobNear)
            {
                var breachAnchorObj = LokiPoe.ObjectManager.Objects
                    .Where(o => o != null && o.IsValid && o.Distance <= 180f &&
                                ((o.IsBreach && IsStateMachineActivated(o)) ||
                                 (IsBrequelInitiator(o) && IsBrequelInteracted(o)) ||
                                 (o is Npc && (o.Name ?? string.Empty).Contains("Ailith", StringComparison.OrdinalIgnoreCase))))
                    .OrderBy(o => o.Distance)
                    .FirstOrDefault();
                if (breachAnchorObj != null && breachAnchorObj.Position != Vector2i.Zero)
                {
                    breachCenter = breachAnchorObj.Position;
                    return true;
                }
                if (breachBarOpen)
                {
                    breachCenter = (_lastActivatedBreachHash == areaHash && _lastActivatedBreachPos != Vector2i.Zero)
                        ? _lastActivatedBreachPos
                        : myPos;
                    return breachCenter != Vector2i.Zero;
                }
            }

            return false;
        }

        public static void NotifyAbyssActivated(uint areaHash, Vector2i pos)
        {
            if (areaHash == 0 || pos == Vector2i.Zero)
                return;
            _lastActivatedAbyssHash = areaHash;
            _lastActivatedAbyssPos = pos;
            _activeAbyssSw.Restart();
            Log.InfoFormat("[AbyssTracker] Activated Abyss crack/node @ {0} — holding anchor until pit/mobs clear.", pos);
        }

        private static Vector2i _activeAbyssIconPos = Vector2i.Zero;
        private static uint _activeAbyssIconHash;
        private static readonly Stopwatch _activeAbyssIconSw = new Stopwatch();
        private static readonly List<Vector2i> _timedOutAbyssIconPositions = new List<Vector2i>();

        public static bool HasActiveAbyssEncounter(uint areaHash, Vector2i myPos, out Vector2i abyssCenter)
        {
            abyssCenter = Vector2i.Zero;
            if (areaHash == 0)
                return false;

            try
            {
                if (_activeAbyssIconHash != areaHash)
                {
                    _activeAbyssIconHash = areaHash;
                    _activeAbyssIconPos = Vector2i.Zero;
                    _activeAbyssIconSw.Reset();
                    _timedOutAbyssIconPositions.Clear();
                }

                var activeAbyssIcon = LokiPoe.InstanceInfo.MinimapIcons
                    .Where(i => i != null && i.MinimapIcon != null && i.LastSeenPosition != Vector2i.Zero &&
                                i.LastSeenPosition.Distance(myPos) <= 160f)
                    .Where(i =>
                    {
                        string iconName = i.MinimapIcon.Name ?? string.Empty;
                        if (!iconName.Contains("AbyssPitActive", StringComparison.OrdinalIgnoreCase) &&
                            !iconName.Contains("AbyssChestActive", StringComparison.OrdinalIgnoreCase))
                            return false;
                        if (i.NetworkObject is Chest ch && (ch.IsOpened || !ch.IsTargetable))
                            return false;
                        if (_timedOutAbyssIconPositions.Any(tp => tp.Distance(i.LastSeenPosition) <= 45f))
                            return false;
                        return true;
                    })
                    .OrderBy(i => i.LastSeenPosition.Distance(myPos))
                    .FirstOrDefault();

                if (activeAbyssIcon != null)
                {
                    if (_activeAbyssIconPos == Vector2i.Zero || _activeAbyssIconPos.Distance(activeAbyssIcon.LastSeenPosition) > 45f)
                    {
                        _activeAbyssIconPos = activeAbyssIcon.LastSeenPosition;
                        _activeAbyssIconSw.Restart();
                    }
                    bool iconHasActiveContent = HasActiveAbyssContentNear(activeAbyssIcon.LastSeenPosition);
                    long iconTimeoutMs = iconHasActiveContent ? 45000 : 8000;
                    if (_activeAbyssIconSw.IsRunning && _activeAbyssIconSw.ElapsedMilliseconds >= iconTimeoutMs)
                    {
                        Log.WarnFormat("[LootAndInteractTask] Abyss MinimapIcon '{0}' @ {1} remained active for >={2}s (activeContent={3}); releasing anchor to prevent loop.",
                            activeAbyssIcon.MinimapIcon.Name, activeAbyssIcon.LastSeenPosition, iconTimeoutMs / 1000, iconHasActiveContent);
                        _timedOutAbyssIconPositions.Add(activeAbyssIcon.LastSeenPosition);
                        _activeAbyssIconPos = Vector2i.Zero;
                        _activeAbyssIconSw.Reset();
                        return false;
                    }
                    abyssCenter = activeAbyssIcon.LastSeenPosition;
                    return true;
                }
                else
                {
                    _activeAbyssIconPos = Vector2i.Zero;
                    _activeAbyssIconSw.Reset();
                }
            }
            catch { }

            if (_activeAbyssSw.IsRunning && _lastActivatedAbyssHash == areaHash && _lastActivatedAbyssPos != Vector2i.Zero)
            {
                long elapsed = _activeAbyssSw.ElapsedMilliseconds;
                if (elapsed >= 45000)
                {
                    _activeAbyssSw.Stop();
                }
                else
                {
                    if (elapsed < 6000 || HasActiveAbyssContentNear(_lastActivatedAbyssPos))
                    {
                        abyssCenter = _lastActivatedAbyssPos;
                        return true;
                    }

                    _activeAbyssSw.Stop();
                }
            }

            return false;
        }

        private static bool HasActiveAbyssContentNear(Vector2i center)
        {
            bool abyssMobNear = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                .Any(m =>
                {
                    if (m == null || !m.IsValid || !m.IsAliveHostile || m.IsHidden ||
                        !m.IsTargetable || m.CannotDie || m.IsImprisoned)
                        return false;
                    float distFromAbyss = m.Position.Distance(center);
                    if (distFromAbyss > 130f)
                        return false;
                    if (ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m) || ForbiddenRitesRoutine.IsDamageImmune(m))
                        return false;
                    // Clear ALL hostiles within 85f of the Abyss infected area (plus Abyss/Lightless out to 130f)
                    if (distFromAbyss <= 85f)
                        return true;
                    string meta = m.Metadata ?? string.Empty;
                    return meta.Contains("Abyss", StringComparison.OrdinalIgnoreCase) ||
                           meta.Contains("Lightless", StringComparison.OrdinalIgnoreCase);
                });

            if (abyssMobNear)
                return true;

            bool unopenedAbyssChest = LokiPoe.ObjectManager.GetObjectsByType<Chest>()
                .Any(c => c != null && c.IsValid && c.IsTargetable && !c.IsOpened && !c.IsLocked &&
                          c.Position.Distance(center) <= 120f &&
                          (((c.Metadata ?? string.Empty).Contains("Abyss", StringComparison.OrdinalIgnoreCase)) ||
                           ((c.Name ?? string.Empty).Contains("Abyssal", StringComparison.OrdinalIgnoreCase))));

            if (unopenedAbyssChest)
                return true;

            return LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                .Any(at => at != null && at.IsValid && at.IsTargetable &&
                           at.Position.Distance(center) <= 120f &&
                           (((at.Metadata ?? string.Empty).Contains("AbyssSubAreaTransition", StringComparison.OrdinalIgnoreCase)) ||
                            ((at.Name ?? string.Empty).Contains("Abyssal Depths", StringComparison.OrdinalIgnoreCase))));
        }

        public string Name => "LootAndInteractTask";
        public string Description => "Loots campaign items, handles Well of Souls Unveiling & Ritual Favors, activates Checkpoints/Waypoints, and opens Shrines/Chests.";
        public string Author => "Antigravity";
        public string Version => "2.0.0";

        public void Start()
        {
            _lastAreaHash = 0;
            _permanentlyActivatedCheckpoints.Clear();
            _attemptCounts.Clear();
            _moveAttemptCounts.Clear();
            _tempUnreachableUntilMs.Clear();
            ResetApproachState();
            _blacklistedIds.Clear();
            _npcThrottle.Clear();
            _seenRitualAltarIdsThisArea.Clear();
            _sawActiveRitualThisArea = false;
            _inspectedRitualFavorsThisArea = false;
            _ritualShopOpenAttempts = 0;
            _ritualShopRetrySw.Reset();
        }

        private enum ApproachStatus
        {
            Moving,
            UnreachableOrStalled,
            BlockedByEscape
        }

        private static bool IsTemporarilyUnreachable(int objectId)
        {
            if (!_tempUnreachableUntilMs.TryGetValue(objectId, out long untilMs))
                return false;
            if (_reachabilityEpochSw.ElapsedMilliseconds < untilMs)
                return true;
            _tempUnreachableUntilMs.Remove(objectId);
            return false;
        }

        public static bool RecordInteractSuccessAndCheckLoop(int objectId)
        {
            if (objectId == 0)
                return false;

            if (!_reachabilityEpochSw.IsRunning)
                _reachabilityEpochSw.Start();

            long nowMs = _reachabilityEpochSw.ElapsedMilliseconds;
            if (!_interactSuccessWindow.TryGetValue(objectId, out var entry) ||
                nowMs - entry.WindowStartMs > InteractionLoopWindowMs)
            {
                _interactSuccessWindow[objectId] = (nowMs, 1);
                return false;
            }

            int nextCount = entry.Count + 1;
            if (nextCount >= InteractionLoopThreshold)
            {
                _interactSuccessWindow.Remove(objectId);
                _tempUnreachableUntilMs[objectId] = nowMs + InteractionLoopCooldownMs;
                return true;
            }

            _interactSuccessWindow[objectId] = (entry.WindowStartMs, nextCount);
            return false;
        }

        private void ResetApproachState()
        {
            _approachTargetId = 0;
            _approachBestDist = float.MaxValue;
            _approachProgressSw.Reset();
            _approachTickGapSw.Reset();
        }

        private async Task<ApproachStatus> TryMoveTowardInteractableAsync(
            int objectId,
            string objectName,
            Vector2i moveDest,
            float currentDistance,
            string tag,
            bool permanentZoneBlacklist,
            int maxMoveFails = 3,
            long stallTimeoutMs = 4000,
            int sleepMs = 40,
            bool forceDirectWhenClose = false,
            string objectMetadata = null)
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return ApproachStatus.UnreachableOrStalled;

            uint curHash = LokiPoe.LocalData.AreaHash;
            if (curHash != _approachAreaHash)
            {
                _approachAreaHash = curHash;
                ResetApproachState();
            }

            if (_approachTargetId != objectId || (_approachTickGapSw.IsRunning && _approachTickGapSw.ElapsedMilliseconds > 1500))
            {
                _approachTargetId = objectId;
                _approachBestDist = currentDistance;
                _approachProgressSw.Restart();
            }
            _approachTickGapSw.Restart();

            if (currentDistance < _approachBestDist - 4f)
            {
                _approachBestDist = currentDistance;
                _approachProgressSw.Restart();
            }

            bool moved = (forceDirectWhenClose && currentDistance <= 260f)
                ? (PlayerMoverManager.Current?.MoveTowards(moveDest, "force_direct") ?? false)
                : (PlayerMoverManager.Current?.MoveTowards(moveDest) ?? false);

            if (LokiPoe.StateManager.IsEscapeStateActive)
            {
                _approachProgressSw.Restart();
                await UiEscapeGuard.DismissEscapeMenuAsync(250, $"LootAndInteractTask.{tag}.Escape");
                return ApproachStatus.BlockedByEscape;
            }

            if (!moved)
            {
                int fails = _moveAttemptCounts.TryGetValue(objectId, out int prev) ? prev + 1 : 1;
                _moveAttemptCounts[objectId] = fails;
                if (fails >= maxMoveFails)
                {
                    if (permanentZoneBlacklist)
                    {
                        MarkObjectBlacklisted(objectId);
                        Log.WarnFormat("[LootAndInteractTask] Blacklisting unreachable {0} '{1}' (Id={2}) at {3} after {4} MoveTowards failures.",
                            tag, objectName, objectId, moveDest, fails);
                    }
                    else
                    {
                        _tempUnreachableUntilMs[objectId] = _reachabilityEpochSw.ElapsedMilliseconds + 45000;
                        if (BlockedDoorTracker.IsDoorOrGateLike(objectName, objectMetadata))
                            BlockedDoorTracker.MarkBlockedWithCooldown(objectId, 45000);
                        Log.WarnFormat("[LootAndInteractTask] Cooling down unreachable {0} '{1}' (Id={2}) at {3} for 45s after {4} MoveTowards failures.",
                            tag, objectName, objectId, moveDest, fails);
                    }
                    _moveAttemptCounts.Remove(objectId);
                    ResetApproachState();
                }
                return ApproachStatus.UnreachableOrStalled;
            }

            _moveAttemptCounts.Remove(objectId);

            if (_approachProgressSw.IsRunning && _approachProgressSw.ElapsedMilliseconds >= stallTimeoutMs)
            {
                if (permanentZoneBlacklist)
                {
                    MarkObjectBlacklisted(objectId);
                    Log.WarnFormat("[LootAndInteractTask] Blacklisting stalled/wall-blocked {0} '{1}' (Id={2}) at {3} after {4}ms without progress (dist={5:F1}).",
                        tag, objectName, objectId, moveDest, _approachProgressSw.ElapsedMilliseconds, currentDistance);
                }
                else
                {
                    _tempUnreachableUntilMs[objectId] = _reachabilityEpochSw.ElapsedMilliseconds + 45000;
                    if (BlockedDoorTracker.IsDoorOrGateLike(objectName, objectMetadata))
                        BlockedDoorTracker.MarkBlockedWithCooldown(objectId, 45000);
                    Log.WarnFormat("[LootAndInteractTask] Cooling down stalled/wall-blocked {0} '{1}' (Id={2}) at {3} for 45s after {4}ms without progress (dist={5:F1}).",
                        tag, objectName, objectId, moveDest, _approachProgressSw.ElapsedMilliseconds, currentDistance);
                }
                ResetApproachState();
                return ApproachStatus.UnreachableOrStalled;
            }

            await Coroutine.Sleep(sleepMs);
            return ApproachStatus.Moving;
        }

        private sealed class DiscoveredMechanicPoi
        {
            public int Id;
            public string Kind;
            public string Name;
            public Vector2i Position;
            public bool Completed;
            public long ReturnElapsedMs;
            public long LastLogMs;
        }

        private static readonly Dictionary<uint, Dictionary<int, DiscoveredMechanicPoi>> _discoveredMechanicsByArea =
            new Dictionary<uint, Dictionary<int, DiscoveredMechanicPoi>>();
        private readonly Stopwatch _mechanicScanSw = Stopwatch.StartNew();
        private readonly Stopwatch _mechanicSessionSw = Stopwatch.StartNew();

        private static bool IsEssenceMonolithObject(NetworkObject o)
        {
            if (o == null) return false;
            if (o is Monster m && m.IsImprisoned) return true;
            string meta = o.Metadata ?? string.Empty;
            return meta.Contains("Monolith", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("QuestEssence", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsDeliriumMirrorInitiator(NetworkObject o)
        {
            if (o == null || !o.IsValid) return false;
            if (o.IsAflictionInitiator) return true;
            string m = o.Metadata ?? string.Empty;
            return m.Contains("DeliriumInitiator", StringComparison.OrdinalIgnoreCase) ||
                   m.Contains("DeliriumGigaMirror", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsBrequelInitiator(NetworkObject o)
        {
            if (o == null || !o.IsValid) return false;
            string m = o.Metadata ?? string.Empty;
            return m.Contains("BrequelInitiator", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsBrequelInteracted(NetworkObject o)
        {
            if (o == null || !o.IsValid) return true;
            try
            {
                var st = o.Components?.StateMachineComponent?.StageStates?.FirstOrDefault(s =>
                    s != null && s.Name.Equals("encounter_state", StringComparison.OrdinalIgnoreCase));
                if (st != null)
                    return st.Value >= 1;
            }
            catch { }
            return false;
        }

        public static bool IsDeliriumMirrorInteracted(NetworkObject o)
        {
            if (o == null || !o.IsValid) return true;
            try
            {
                var sm = o.Components?.StateMachineComponent;
                if (sm?.StageStates != null)
                {
                    foreach (var st in sm.StageStates)
                    {
                        if (st != null && st.Name.Equals("interacted", StringComparison.OrdinalIgnoreCase) && st.Value >= 1)
                            return true;
                    }
                }
            }
            catch { }
            return IsStateMachineActivated(o) || AtlasProgressionService.IsRealDeliriumEncounterActive();
        }

        private static bool TryClassifyMechanic(NetworkObject o, out string kind)
        {
            kind = null;
            if (o == null || !o.IsValid) return false;
            if (o is ExpeditionRemnant)
            {
                kind = "Runeshape";
                return true;
            }
            if (o is WorldItem wi && wi.Item != null &&
                IsHighPriorityGroundDrop(wi.Item) &&
                ShouldPickUpItem(wi.Item, ForbiddenRitesSettings.Instance))
            {
                kind = "GroundLoot";
                return true;
            }
            if (o is Chest ch && !ch.IsOpened && (!ch.IsLocked || IsConquerorsSuppliesChest(ch)) && !ch.OpensOnDamage)
            {
                bool inEndgameArea = LokiPoe.CurrentWorldArea != null &&
                    (LokiPoe.CurrentWorldArea.IsMap || AtlasProgressionService.IsEndgameLeagueSubArea(LokiPoe.CurrentWorldArea));
                bool isSpecialMapChest = inEndgameArea
                    ? (ch.IsStrongBox || ch.IsVaalVessel ||
                       ch.IsAbyssNodeLarge ||
                       ch.Rarity >= Rarity.Rare || IsLeagueOrQuestChestMeta(ch))
                    : IsHighValueOrQuestChest(ch);
                if (isSpecialMapChest)
                {
                    kind = "SpecialChest";
                    return true;
                }
            }
            if (o is not Monster &&
                !(o.Metadata ?? string.Empty).Contains("MiniMonolith", StringComparison.OrdinalIgnoreCase) &&
                IsEssenceMonolithObject(o))
            {
                kind = "EssenceMonolith";
                return true;
            }
            string meta = o.Metadata ?? string.Empty;
            if (o is not Monster && o is not Effect &&
                (meta.Contains("ExpeditionDetonator", StringComparison.OrdinalIgnoreCase) ||
                 (meta.Contains("Expedition", StringComparison.OrdinalIgnoreCase) && meta.Contains("Detonator", StringComparison.OrdinalIgnoreCase))))
            {
                kind = "ExpeditionDetonator";
                return true;
            }
            if (o is not Monster && o is not Effect &&
                !meta.Contains("MonsterMods/", StringComparison.OrdinalIgnoreCase) &&
                !meta.Contains("Metadata/Monsters/", StringComparison.OrdinalIgnoreCase) &&
                !meta.Contains("Metadata/Effects/", StringComparison.OrdinalIgnoreCase) &&
                !meta.Contains("RebirthRuneFlower", StringComparison.OrdinalIgnoreCase) &&
                (meta.Contains("Expedition2", StringComparison.OrdinalIgnoreCase) || meta.Contains("RuneEncounter", StringComparison.OrdinalIgnoreCase))) { kind = "Expedition2"; return true; }
            if (o is not Monster && o is not Effect &&
                meta.Contains("StoneCircle/Objects/RuneRock", StringComparison.OrdinalIgnoreCase) &&
                !meta.Contains("Controller", StringComparison.OrdinalIgnoreCase) &&
                o.IsTargetable && !IsStateMachineActivated(o))
            {
                kind = "StoneCircleRuneRock";
                return true;
            }
            if (o.IsTargetable && meta.Contains("ElderMadox", StringComparison.OrdinalIgnoreCase) && !HasClaimedElderMadoxInCurrentArea()) { kind = "ElderMadox"; return true; }
            if (o.IsTargetable &&
                (meta.Contains("RitualRuneInteractable", StringComparison.OrdinalIgnoreCase) ||
                 meta.Contains("CanopyRitualAltar", StringComparison.OrdinalIgnoreCase) ||
                 meta.Contains("RitualRuneObject", StringComparison.OrdinalIgnoreCase)))
            {
                kind = "RitualAltar";
                return true;
            }
            if (o.IsBreach) { kind = "Breach"; return true; }
            if (IsDeliriumMirrorInitiator(o) && !IsDeliriumMirrorInteracted(o)) { kind = "Delirium"; return true; }
            if (IsBrequelInitiator(o) && !IsBrequelInteracted(o)) { kind = "Brequel"; return true; }
            if (o is AreaTransition abyssDepthsTrans &&
                abyssDepthsTrans.IsTargetable &&
                LokiPoe.CurrentWorldArea?.IsMap == true &&
                !ZoneExplorerTask.HasCompletedSubAreaForMap(LokiPoe.LocalData.AreaHash) &&
                (meta.Contains("AbyssSubAreaTransition", StringComparison.OrdinalIgnoreCase) ||
                 (abyssDepthsTrans.Name ?? string.Empty).Contains("Abyssal Depths", StringComparison.OrdinalIgnoreCase)))
            {
                kind = "AbyssalDepths";
                return true;
            }
            if (o is not Monster && o is not Effect && o is not Npc && o is not Player && o is not WorldItem && o is not Chest &&
                !VaalTempleTask.IsInIncursionArea(LokiPoe.CurrentWorldArea) &&
                (meta.Contains("Incursion", StringComparison.OrdinalIgnoreCase) ||
                 meta.Contains("VaalBeacon", StringComparison.OrdinalIgnoreCase) ||
                 meta.Contains("TempleConsole", StringComparison.OrdinalIgnoreCase)))
            {
                if ((o is AreaTransition || o is Portal) && VaalTempleTask.HasVisitedVaalHubForMap(LokiPoe.LocalData.AreaHash))
                    return false;
                kind = "VaalTemple";
                return true;
            }
            if (o is not Monster && o is not Effect &&
                (IsRealAbyssNodeMetadata(meta) ||
                 meta.Contains("AbyssChest", StringComparison.OrdinalIgnoreCase) ||
                 meta.Contains("AbyssTrove", StringComparison.OrdinalIgnoreCase) ||
                 (o.Name != null &&
                  (o.Name.IndexOf("Abyssal Trove", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   o.Name.IndexOf("Abyssal Arsenal", StringComparison.OrdinalIgnoreCase) >= 0))))
            {
                kind = "Abyss";
                return true;
            }
            return false;
        }

        private static bool IsRuneshapeTargetObject(NetworkObject o)
        {
            if (o == null || o is Monster || o is Effect || o is Player || o is WorldItem)
                return false;
            if (IsLeagueEncounterMarker(o))
                return false;
            if (o is ExpeditionRemnant)
                return true;
            string meta = o.Metadata ?? string.Empty;
            string name = o.Name ?? string.Empty;
            if (meta.Contains("Detonator", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Detonator", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("Crack", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("[DNT]", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("MonsterMods/", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("Metadata/Monsters/", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("Metadata/Effects/", StringComparison.OrdinalIgnoreCase))
                return false;
            return meta.Contains("Expedition2", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Expedition2", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("RuneEncounter", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("RuneEncounter", StringComparison.OrdinalIgnoreCase);
        }

        public static bool ShouldMarkMechanicArrivalCompleted(
            string kind,
            bool hasValidLiveObj,
            bool isDeliriumInteracted,
            bool isTargetable,
            bool isMechanicCompleted)
        {
            if (!hasValidLiveObj)
                return true;
            if (isMechanicCompleted)
                return true;
            if (string.Equals(kind, "Runeshape", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(kind, "Expedition2", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            if (string.Equals(kind, "Delirium", StringComparison.OrdinalIgnoreCase))
                return isDeliriumInteracted;
            return !isTargetable;
        }

        private bool IsMechanicNowCompleted(NetworkObject o, int id)
        {
            if (_blacklistedIds.Contains(id)) return true;
            if (o != null && o.Position != Vector2i.Zero &&
                _persistedCompletedPoiPositions.Any(p => p.Distance(o.Position) <= 18f))
            {
                return true;
            }
            if (o is ExpeditionRemnant rem)
            {
                if (ExpeditionRuneshapeTask.IsRemnantCompletedOrBlacklisted(id, rem.Position))
                    return true;
                if (!rem.IsValid)
                    return true;
                // PoE2 ExpeditionRemnant keeps IsTargetable == false and hides rem.Ui when >30f away;
                // only ExpeditionRuneshapeTask (or invalidation) may mark it completed.
                return false;
            }
            if (IsRuneshapeTargetObject(o))
            {
                if (ExpeditionRuneshapeTask.IsRemnantCompletedOrBlacklisted(id, o.Position))
                    return true;
                if (!o.IsValid)
                    return true;
                if (o.IsTargetable || o.Distance > 22f || ExpeditionRuneshapeTask.HasActiveRuneshapeEncounter(LokiPoe.LocalData.AreaHash, o.Position))
                    return false;
                try
                {
                    var actSt = o.Components?.StateMachineComponent?.StageStates?.FirstOrDefault(
                        s => s != null && s.Name.Equals("activated", StringComparison.OrdinalIgnoreCase));
                    if (actSt != null && actSt.Value >= 0 && actSt.Value <= 6)
                        return false;
                }
                catch { }
                return true;
            }
            if (o is WorldItem wi) return !wi.IsValid;
            if (o is Chest ch) return ch.IsStrongBox ? (ch.IsOpened || (!ch.IsLocked && !ch.IsTargetable)) : (IsConquerorsSuppliesChest(ch) ? ch.IsOpened : (ch.IsOpened || !ch.IsTargetable));
            if (IsDeliriumMirrorInitiator(o)) return IsDeliriumMirrorInteracted(o) || _blacklistedIds.Contains(id);
            if (IsBrequelInitiator(o)) return IsBrequelInteracted(o) || _blacklistedIds.Contains(id);
            if ((o.Metadata ?? string.Empty).Contains("ElderMadox", StringComparison.OrdinalIgnoreCase))
                return !o.IsTargetable || HasClaimedElderMadoxInCurrentArea() || _blacklistedIds.Contains(id);
            if (o is AreaTransition at &&
                (((at.Metadata ?? string.Empty).Contains("AbyssSubAreaTransition", StringComparison.OrdinalIgnoreCase)) ||
                 ((at.Name ?? string.Empty).Contains("Abyssal Depths", StringComparison.OrdinalIgnoreCase))))
            {
                return !at.IsTargetable || ZoneExplorerTask.HasCompletedSubAreaForMap(LokiPoe.LocalData.AreaHash);
            }
            if ((o is AreaTransition || o is Portal) &&
                (((o.Metadata ?? string.Empty).Contains("Incursion", StringComparison.OrdinalIgnoreCase)) ||
                 ((o.Name ?? string.Empty).Contains("Vaal Ruins", StringComparison.OrdinalIgnoreCase))))
            {
                return !o.IsTargetable ||
                       VaalTempleTask.IsInIncursionArea(LokiPoe.CurrentWorldArea) ||
                       VaalTempleTask.HasVisitedVaalHubForMap(LokiPoe.LocalData.AreaHash);
            }
            string meta = o.Metadata ?? string.Empty;
            if (meta.Contains("ExpeditionDetonator", StringComparison.OrdinalIgnoreCase) ||
                (meta.Contains("Expedition", StringComparison.OrdinalIgnoreCase) && meta.Contains("Detonator", StringComparison.OrdinalIgnoreCase)))
            {
                if (ExpeditionRuneshapeTask.IsClassicExpeditionCompletedNear(o.Position))
                    return true;
                return !o.IsTargetable || IsStateMachineActivated(o);
            }
            if (meta.Contains("RitualRuneInteractable", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("CanopyRitualAltar", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("RitualRuneObject", StringComparison.OrdinalIgnoreCase))
            {
                var curState = o.Components?.StateMachineComponent?.StageStates?
                    .FirstOrDefault(st => st != null && st.Name.Equals("current_state", StringComparison.OrdinalIgnoreCase));
                return (curState != null && curState.Value == 3) || _blacklistedIds.Contains(id);
            }
            if (o.IsBreach)
                return IsStateMachineActivated(o);
            if (IsRealAbyssNodeMetadata(meta) ||
                meta.Contains("AbyssCrack", StringComparison.OrdinalIgnoreCase))
            {
                if (IsStateMachineActivated(o)) return true;
                if (o.Distance <= 32f)
                {
                    bool abyssMobAlive = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                        .Any(m => m != null && m.IsValid && !m.IsDead && m.IsHostile &&
                                  m.IsTargetable && !m.IsHidden &&
                                  m.Distance <= 85f &&
                                  !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m) &&
                                  !ForbiddenRitesRoutine.IsDamageImmune(m));
                    bool unopenedAbyssChest = LokiPoe.ObjectManager.GetObjectsByType<Chest>()
                        .Any(c => c != null && c.IsValid && c.IsTargetable && !c.IsOpened && !c.IsLocked &&
                                  c.Distance <= 85f &&
                                  (((c.Metadata ?? string.Empty).Contains("Abyss", StringComparison.OrdinalIgnoreCase)) ||
                                   ((c.Name ?? string.Empty).Contains("Abyssal", StringComparison.OrdinalIgnoreCase))));
                    if (!abyssMobAlive && !unopenedAbyssChest) return true;
                }
                return false;
            }
            if (!o.IsTargetable || IsStateMachineActivated(o)) return true;
            return false;
        }

        public void Tick()
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null)
                return;

            uint hash = LokiPoe.LocalData.AreaHash;
            if (hash != _lastAreaHash)
            {
                SyncAreaHash(hash);
                ResetApproachState();
                _inspectedRitualFavorsThisArea = false;
            }

            if (LokiPoe.CurrentWorldArea == null || LokiPoe.CurrentWorldArea.IsTown || LokiPoe.CurrentWorldArea.IsHideoutArea)
                return;

            if (_mechanicScanSw.ElapsedMilliseconds < 400)
                return;
            _mechanicScanSw.Restart();

            if (!_discoveredMechanicsByArea.TryGetValue(hash, out var areaPois))
            {
                areaPois = new Dictionary<int, DiscoveredMechanicPoi>();
                _discoveredMechanicsByArea[hash] = areaPois;
            }

            var mePos = LokiPoe.Me?.Position ?? Vector2i.Zero;
            var s = ForbiddenRitesSettings.Instance;
            var liveIds = new HashSet<int>();
            foreach (var o in LokiPoe.ObjectManager.Objects)
            {
                if (o == null || !o.IsValid) continue;
                liveIds.Add(o.Id);
                if (ZoneExplorerTask.IsCheckpointObject(o) && ZoneExplorerTask.IsCheckpointActivated(o))
                {
                    ZoneExplorerTask.RecordActivatedCheckpoint(hash, o.Position);
                }
                if (_blacklistedIds.Contains(o.Id) || _backtrackCompletedIds.Contains(o.Id))
                {
                    _pendingBacktrackPois.Remove(o.Id);
                    continue;
                }
                if (o is Chest pch)
                {
                    if (!pch.IsOpened && !pch.OpensOnDamage &&
                        ((!pch.IsLocked && pch.IsTargetable) || IsConquerorsSuppliesChest(pch)) &&
                        IsHighValueOrQuestChest(pch))
                    {
                        _pendingBacktrackPois[pch.Id] = (pch.Position, $"{pch.Rarity} Chest '{pch.Name}'");
                    }
                    else
                    {
                        _pendingBacktrackPois.Remove(pch.Id);
                    }
                }
                else if (o is Shrine psh)
                {
                    if (!psh.IsDeactivated && psh.IsTargetable)
                        _pendingBacktrackPois[psh.Id] = (psh.Position, $"Shrine '{psh.Name}'");
                    else
                        _pendingBacktrackPois.Remove(psh.Id);
                }
                else if (o is WorldItem pwi)
                {
                    string pwiName = pwi.Item?.FullName ?? pwi.Item?.Name ?? string.Empty;
                    bool isGoldPile = string.Equals(pwiName.Trim(), "Gold", StringComparison.OrdinalIgnoreCase) ||
                                      ((pwi.Item?.Metadata ?? string.Empty).Contains("GoldCoin", StringComparison.OrdinalIgnoreCase));
                    bool hasVisibleLabel = false;
                    try { hasVisibleLabel = pwi.IsValid && pwi.HasVisibleHighlightLabel; }
                    catch { hasVisibleLabel = false; }
                    if (!isGoldPile && pwi.Item != null &&
                        (hasVisibleLabel || IsAlwaysLootableEvenWhenLabelHidden(pwi.Item)) &&
                        ShouldPickUpItem(pwi.Item, s))
                        _pendingBacktrackPois[pwi.Id] = (pwi.Position, $"Item '{pwiName}'");
                    else
                        _pendingBacktrackPois.Remove(pwi.Id);
                }
                else if (o.Metadata != null &&
                         o.Metadata.Contains("Monolith", StringComparison.OrdinalIgnoreCase))
                {
                    bool keepMonolith = !(o is Monster) &&
                                        o.IsTargetable &&
                                        !IsStateMachineActivated(o) &&
                                        !(_blacklistedIds.Contains(o.Id) &&
                                  !((o.Metadata ?? string.Empty).Contains("AtlasPointDoodad", StringComparison.OrdinalIgnoreCase) ||
                                    (o.Name ?? string.Empty).Contains("Precursor Relay", StringComparison.OrdinalIgnoreCase))) &&
                                !_exhaustedRelayIds.Contains(o.Id) &&
                                        !o.Metadata.Contains("MiniMonolith", StringComparison.OrdinalIgnoreCase) &&
                                        (o.Distance > 140f || (_pendingBacktrackPois.ContainsKey(o.Id) && o.Distance > 35f));
                    if (keepMonolith)
                    {
                        _pendingBacktrackPois[o.Id] = (o.Position, $"Essence Monolith '{o.Name}'");
                    }
                    else
                    {
                        _pendingBacktrackPois.Remove(o.Id);
                    }
                }
            }
            if (mePos != Vector2i.Zero && _pendingBacktrackPois.Count > 0)
            {
                foreach (var kvp in _pendingBacktrackPois.ToList())
                {
                    if (_blacklistedIds.Contains(kvp.Key) || (!liveIds.Contains(kvp.Key) && mePos.Distance(kvp.Value.Pos) <= 20f))
                        _pendingBacktrackPois.Remove(kvp.Key);
                }
            }

            foreach (var o in LokiPoe.ObjectManager.Objects)
            {
                if (o == null || !o.IsValid) continue;

                if (areaPois.TryGetValue(o.Id, out var existing))
                {
                    if (!existing.Completed && IsMechanicNowCompleted(o, o.Id))
                    {
                        existing.Completed = true;
                        if (existing.Position != Vector2i.Zero && _persistedCompletedPoiPositions.All(p => p.Distance(existing.Position) > 12f))
                            _persistedCompletedPoiPositions.Add(existing.Position);
                        MapSessionStateStore.RecordCompletedPoi(hash, existing.Id, existing.Position);
                        AtlasProgressionService.RecordPoiCompleted(hash, existing.Id);
                        Log.InfoFormat("[MechanicTracker] Completed {0} '{1}' (Id={2}) @ {3}!",
                            existing.Kind, existing.Name, existing.Id, existing.Position);
                        if ((string.Equals(existing.Kind, "Brequel", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(existing.Kind, "Breach", StringComparison.OrdinalIgnoreCase)) &&
                            existing.Position != Vector2i.Zero)
                        {
                            NotifyBreachActivated(hash, existing.Position);
                        }
                        else if (string.Equals(existing.Kind, "Delirium", StringComparison.OrdinalIgnoreCase))
                        {
                            AtlasProgressionService.MarkTimedDeliriumMirrorActivated(hash, existing.Position);
                        }
                        else if (string.Equals(existing.Kind, "Abyss", StringComparison.OrdinalIgnoreCase) &&
                                 existing.Position != Vector2i.Zero)
                        {
                            NotifyAbyssActivated(hash, existing.Position);
                        }
                    }
                    continue;
                }

                if (TryClassifyMechanic(o, out string kind) && !IsMechanicNowCompleted(o, o.Id))
                {
                    if (string.Equals(kind, "Delirium", StringComparison.OrdinalIgnoreCase))
                        AtlasProgressionService.MarkTimedDeliriumMirrorMap(LokiPoe.LocalData.AreaHash);
                    // Spatial clustering (120f) for AbyssCrack/Abyss fissures so 30+ crack segments register/log 1 POI per cluster
                    if (string.Equals(kind, "Abyss", StringComparison.OrdinalIgnoreCase) &&
                        areaPois.Values.Any(p => string.Equals(p.Kind, "Abyss", StringComparison.OrdinalIgnoreCase) &&
                                                 p.Position.Distance(o.Position) <= 120f))
                    {
                        continue;
                    }

                    var poi = new DiscoveredMechanicPoi
                    {
                        Id = o.Id,
                        Kind = kind,
                        Name = (o is WorldItem wItem && wItem.Item != null) ? (wItem.Item.FullName ?? wItem.Item.Name ?? kind) : (o.Name ?? kind),
                        Position = o.Position
                    };
                    areaPois[o.Id] = poi;
                    AtlasProgressionService.RecordPoiDiscovered(hash, poi.Id, poi.Kind);
                    Log.InfoFormat("[MechanicTracker] Discovered {0} '{1}' (Id={2}) @ {3} (dist={4:F0}f).",
                        poi.Kind, poi.Name, poi.Id, poi.Position, o.Distance);
                }
            }
        }

        public void Stop() { }
        public MessageResult Message(Message message) => MessageResult.Unprocessed;
        public async Task<LogicResult> Logic(Logic logic) => LogicResult.Unprovided;

        public async Task<bool> Run()
        {
            if (!BotManager.IsRunning || !LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return false;

            try
            {
                bool handled = await RunInternalAsync();
                if (handled)
                    ZoneExplorerTask.NotifyExternalTaskActive();
                return handled;
            }
            catch (Exception ex) when (!BotManager.IsRunning || !LokiPoe.IsInGame || !LokiPoe.ProcessHookManager.IsEnabled ||
                                       (ex.Message != null && ex.Message.Contains("SoftMagic", StringComparison.OrdinalIgnoreCase)))
            {
                Log.DebugFormat("[LootAndInteractTask] Suppressing shutdown/auth exception: {0}", ex.Message);
                return false;
            }
        }

        private async Task<bool> RunInternalAsync()
        {
            if (!BotManager.IsRunning || !LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return false;

            // Yield to NpcDialogTask if RewardUi is open
            if (LokiPoe.InGameState.RewardUi.IsOpened)
                return false;

            // Jamanra Phase 2 post-defeat execution: interact with Sekhema Asala when MatriarchMurderMarker is active
            try
            {
                bool hasMurderMarker = LokiPoe.ObjectManager.Objects.Any(o =>
                    o != null && o.IsValid && o.Distance <= 120f &&
                    o.Metadata != null && o.Metadata.Contains("MatriarchMurderMarker", StringComparison.OrdinalIgnoreCase));
                if (hasMurderMarker)
                {
                    var asala = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                        .FirstOrDefault(m => m != null && m.IsValid && !m.IsDead && m.IsTargetable &&
                                             m.Reaction == Reaction.Npc && m.Distance <= 120f &&
                                             m.Metadata != null && m.Metadata.Contains("MarakethMatriarchDreadnought", StringComparison.OrdinalIgnoreCase));
                    if (asala != null)
                    {
                        if (asala.Distance > 20f)
                        {
                            Log.InfoFormat("[LootAndInteractTask] Moving to Sekhema Asala to execute Jamanra ({0:F1}f)...", asala.Distance);
                            PlayerMoverManager.Current?.MoveTowards(asala.Position);
                            await Coroutine.Sleep(150);
                            return true;
                        }
                        Log.Info("[LootAndInteractTask] Interacting with Sekhema Asala to execute Jamanra and wait for loot...");
                        if (await Coroutines.InteractWith(asala))
                        {
                            await Coroutine.Sleep(3500);
                            return true;
                        }
                    }
                }
            }
            catch { }

            uint currentHash = LokiPoe.LocalData.AreaHash;
            SyncAreaHash(currentHash);

            if (_pendingLootTelemetry.Count > 0)
            {
                long nowMs = _lootSessionSw.ElapsedMilliseconds;
                Vector2i myPosNow = LokiPoe.MyPosition;
                var resolved = new List<int>();
                foreach (var kv in _pendingLootTelemetry)
                {
                    if (nowMs - kv.Value.SeenMs > 8000)
                    {
                        resolved.Add(kv.Key);
                        continue;
                    }
                    bool exists = LokiPoe.ObjectManager.Objects.Any(o => o != null && o.Id == kv.Key && o.IsValid);
                    if (!exists)
                    {
                        if (myPosNow.Distance(kv.Value.Pos) <= 160f)
                        {
                            MarketBridgeService.RecordLootedItem(
                                kv.Value.Name, kv.Value.Rarity, kv.Value.ItemClass,
                                kv.Value.EstimatedEx, kv.Value.Stack);
                            if (_discoveredMechanicsByArea.TryGetValue(currentHash, out var lootPois) &&
                                lootPois.TryGetValue(kv.Key, out var lootPoi))
                            {
                                lootPoi.Completed = true;
                            }
                        }
                        resolved.Add(kv.Key);
                    }
                }
                foreach (int id in resolved)
                    _pendingLootTelemetry.Remove(id);
            }

            if (LokiPoe.CurrentWorldArea == null || LokiPoe.CurrentWorldArea.IsTown || LokiPoe.CurrentWorldArea.IsHideoutArea)
                return false;

            // 0a. Elder Madox in-map NPCBuyWindowUi handler BEFORE NpcDialogUi early-return (NpcDialogUi can remain open behind NPCBuyWindowUi!):
            if (LokiPoe.InGameState.NPCBuyWindowUi.IsOpened)
            {
                await HandleInMapElderMadoxBuyWindowAsync(currentHash);
                return true;
            }

            if (LokiPoe.InGameState.NpcDialogUi.IsOpened &&
                (LokiPoe.InGameState.NpcDialogUi.DialogDepth != 1 ||
                 !(LokiPoe.InGameState.NpcDialogUi.Title ?? string.Empty).Contains("Renly", StringComparison.OrdinalIgnoreCase)))
                return false;

            // 0. Handle CheckPointUi (fast-travel if a checkpoint saves significant distance, otherwise close) & auto-close blocking UI panels
            if (LokiPoe.InGameState.CheckPointUi.IsOpened)
            {
                await ZoneExplorerTask.TryFastTravelCheckPointUiAsync();
                return true;
            }

            if (LokiPoe.StateManager.IsEscapeStateActive)
            {
                await UiEscapeGuard.DismissEscapeMenuAsync(250, "LootAndInteractTask");
                return true;
            }

            bool skillSelectorOpen = false;
            try { skillSelectorOpen = LokiPoe.InGameState.SkillBarHud.IsSkillSelectorOpen; }
            catch (InvalidDataException) { }
            if (skillSelectorOpen)
            {
                await SkillBarBindHelper.DismissSkillSelectorIfOpenAsync("LootAndInteractTask.SkillSelector");
                return true;
            }

            if (LokiPoe.InGameState.TutorialUi.IsOpened)
            {
                Log.Info("[LootAndInteractTask] Closing TutorialUi via Escape.");
                await Coroutines.CloseBlockingWindows();
                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.TutorialUi.IsOpened, 250, 1, "LootAndInteractTask.TutorialUi");
                return true;
            }

            if (LokiPoe.InGameState.InstanceManagerUi.IsOpened)
            {
                Log.Info("[LootAndInteractTask] Closing InstanceManagerUi via Escape.");
                await Coroutines.CloseBlockingWindows();
                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.InstanceManagerUi.IsOpened, 250, 1, "LootAndInteractTask.InstanceManagerUi");
                return true;
            }

            // Priority 3C: Well of Souls & TheGenesisTreeUi Handler (devklex/WellWise + AbyssWellOfSouls)
            if (LokiPoe.InGameState.TheGenesisTreeUi.IsOpened)
            {
                await HandleWellOfSoulsUnveilingUiAsync();
                return true;
            }

            int totalRitualsInZone = GetTotalRitualsInCurrentZone(currentHash);
            bool inFreythorn = string.Equals(LokiPoe.CurrentWorldArea?.Id, "G1_12", StringComparison.OrdinalIgnoreCase);
            bool allowRitualHere = !CombatTask.IsCampaignSpeedrunRush() || inFreythorn;

            // Priority 3A: Ritual Favors Tribute Shop Handler (bnc-anonymous/RitualRollRanges + RitualFavorsUi)
            if (LokiPoe.InGameState.RitualFavorsUi.IsOpened)
            {
                if (!allowRitualHere || totalRitualsInZone <= 0)
                {
                    _inspectedRitualFavorsThisArea = true;
                    Log.InfoFormat("[LootAndInteractTask] Closing RitualFavorsUi without spending stale Tribute (allowRitualHere={0}, totalRitualsInZone={1}).",
                        allowRitualHere, totalRitualsInZone);
                    await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.RitualFavorsUi.IsOpened, 250, 1, "LootAndInteractTask.StaleRitualFavorsUi");
                    return true;
                }
                await HandleRitualFavorsShopUiAsync();
                return true;
            }

            if (!_inspectedRitualFavorsThisArea && allowRitualHere && totalRitualsInZone > 0 &&
                (!_ritualShopRetrySw.IsRunning || _ritualShopRetrySw.ElapsedMilliseconds >= 400))
            {
                try
                {
                    if (!LokiPoe.InstanceInfo.Ritual.IsRitualActive &&
                        !ZoneExplorerTask.IsActiveRitualArena(LokiPoe.MyPosition) &&
                        (LokiPoe.InstanceInfo.Ritual.RitualsRemaining == 0 || ZoneExplorerTask.IsFrontierExhaustedForCurrentArea) &&
                        LokiPoe.InstanceInfo.Ritual.Tributes >= 150 &&
                        LokiPoe.InstanceInfo.Ritual.Tributes < 1000000 &&
                        LokiPoe.InGameState.ShowRitualRewardUi.IsOpened)
                    {
                        Log.InfoFormat("[LootAndInteractTask] All Rituals complete (TotalRitualsInZone={0}) with {1} Tribute available. Opening RitualFavorsUi (attempt {2}/3)...",
                            totalRitualsInZone, LokiPoe.InstanceInfo.Ritual.Tributes, _ritualShopOpenAttempts + 1);
                        LokiPoe.ProcessHookManager.ClearAllKeyStates();
                        await Coroutines.FinishCurrentAction(true);
                        for (int waitIdx = 0; waitIdx < 5 && LokiPoe.Me != null && LokiPoe.Me.HasCurrentAction; waitIdx++)
                        {
                            LokiPoe.ProcessHookManager.ClearAllKeyStates();
                            await Coroutine.Sleep(140);
                        }
                        await Coroutine.Sleep(100);

                        var openRes = LokiPoe.InGameState.ShowRitualRewardUi.OpenRitualRewardPannel();
                        bool opened = false;
                        if (openRes == LokiPoe.InGameState.OpenRitualRewardPannelResult.None ||
                            LokiPoe.InGameState.RitualFavorsUi.IsOpened)
                        {
                            for (int w = 0; w < 6; w++)
                            {
                                await Coroutine.Sleep(120);
                                if (LokiPoe.InGameState.RitualFavorsUi.IsOpened)
                                {
                                    opened = true;
                                    break;
                                }
                            }
                        }
                        else
                        {
                            await Coroutine.Sleep(120);
                            opened = LokiPoe.InGameState.RitualFavorsUi.IsOpened;
                        }

                        if (!opened && LokiPoe.Input.Binding.generic_league_key != System.Windows.Forms.Keys.None)
                        {
                            Log.InfoFormat("[LootAndInteractTask] ShowRitualRewardUi.OpenRitualRewardPannel() returned {0}; pressing league hotkey '{1}' to open RitualFavorsUi...",
                                openRes, LokiPoe.Input.Binding.generic_league_key);
                            LokiPoe.Input.SimulateKeyEvent(LokiPoe.Input.Binding.generic_league_key, true, false, false);
                            for (int w = 0; w < 7; w++)
                            {
                                await Coroutine.Sleep(110);
                                if (LokiPoe.InGameState.RitualFavorsUi.IsOpened)
                                {
                                    opened = true;
                                    break;
                                }
                            }
                        }

                        if (!opened)
                        {
                            var nearbyAltar = LokiPoe.ObjectManager.Objects
                                .Where(o => o != null && o.IsValid && o.IsTargetable && o.Distance <= 45f)
                                .Where(o =>
                                {
                                    string meta = o.Metadata ?? string.Empty;
                                    string nm = o.Name ?? string.Empty;
                                    return (meta.Contains("Ritual", StringComparison.OrdinalIgnoreCase) &&
                                            (meta.Contains("Altar", StringComparison.OrdinalIgnoreCase) ||
                                             meta.Contains("Rune", StringComparison.OrdinalIgnoreCase) ||
                                             meta.Contains("Reward", StringComparison.OrdinalIgnoreCase))) ||
                                           nm.Contains("Ritual Rewards", StringComparison.OrdinalIgnoreCase) ||
                                           nm.Contains("Ritual Altar", StringComparison.OrdinalIgnoreCase);
                                })
                                .OrderBy(o => o.Distance)
                                .FirstOrDefault();
                            if (nearbyAltar != null)
                            {
                                Log.InfoFormat("[LootAndInteractTask] Interacting directly with Ritual altar '{0}' (dist={1:F1}) to open RitualFavorsUi...",
                                    nearbyAltar.Name ?? nearbyAltar.Metadata, nearbyAltar.Distance);
                                await Coroutines.InteractWith(nearbyAltar, false);
                                for (int w = 0; w < 6; w++)
                                {
                                    await Coroutine.Sleep(120);
                                    if (LokiPoe.InGameState.RitualFavorsUi.IsOpened)
                                    {
                                        opened = true;
                                        break;
                                    }
                                }
                            }
                        }

                        if (opened)
                        {
                            _inspectedRitualFavorsThisArea = true;
                            _ritualShopOpenAttempts = 0;
                            await HandleRitualFavorsShopUiAsync();
                            return true;
                        }

                        _ritualShopOpenAttempts++;
                        _ritualShopRetrySw.Restart();
                        Log.WarnFormat("[LootAndInteractTask] RitualFavorsUi did not open (Result={0}, attempt {1}/3).",
                            openRes, _ritualShopOpenAttempts);
                        if (_ritualShopOpenAttempts >= 3)
                        {
                            _inspectedRitualFavorsThisArea = true;
                            Log.Warn("[LootAndInteractTask] Exhausted 3 attempts opening RitualFavorsUi; latching _inspectedRitualFavorsThisArea for this zone.");
                        }
                        return true;
                    }
                }
                catch { }
            }

            var s = ForbiddenRitesSettings.Instance;

            Vector2i myPosForInteract = LokiPoe.MyPosition;
            var closedBlockages95 = CombatTask.CollectClosedBlockages(myPosForInteract, 95f);

            bool hasNearbyHostile45 = false;
            foreach (var m in LokiPoe.ObjectManager.GetObjectsByType<Monster>())
            {
                try
                {
                    if (m != null && m.IsValid && m.IsAliveHostile && m.IsTargetable && !m.IsHidden && !m.IsImprisoned &&
                        !m.CannotDie && !ForbiddenRitesRoutine.IsDamageImmune(m) &&
                        m.Distance <= 45f && !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m) &&
                        !CombatTask.IsBlockedByClosedBlockage(myPosForInteract, m.Position, closedBlockages95))
                    {
                        hasNearbyHostile45 = true;
                        break;
                    }
                }
                catch (InvalidDataException) { continue; }
            }
            bool isHybridOrCi = LokiPoe.Me.EnergyShieldMax >= LokiPoe.Me.MaxHealth * 0.4f;
            bool lowHpInDanger = hasNearbyHostile45 &&
                (isHybridOrCi
                    ? (LokiPoe.Me.EnergyShieldPercent <= 30f || (LokiPoe.Me.HealthPercent <= 45f && LokiPoe.Me.EnergyShieldPercent <= 50f))
                    : LokiPoe.Me.HealthPercent <= 60f);

            bool wispTetherActive = ZoneExplorerTask.TryGetActiveAzmeriWispTether(out Vector2i activeWispPos, out _, out _);
            bool activeBreachEncounter = HasActiveBreachEncounter(currentHash, myPosForInteract, out _);
            bool activeRitualEncounter = ZoneExplorerTask.TryGetActiveRitualCenter(myPosForInteract, out _);

            // 0.42. Flask/Charm Refill Priority via Unactivated Checkpoint (<= 180f):
            // Unactivated Checkpoints (checkpoint_state == 0) refill 100% of Life/Mana Flasks & Charm charges on activation!
            if (!lowHpInDanger && !wispTetherActive && HasEmptyEquippedFlask())
            {
                var refillCp = LokiPoe.ObjectManager.Objects
                    .Where(o => ZoneExplorerTask.IsCheckpointObject(o) &&
                                o.IsTargetable &&
                                !(_blacklistedIds.Contains(o.Id) &&
                                  !((o.Metadata ?? string.Empty).Contains("AtlasPointDoodad", StringComparison.OrdinalIgnoreCase) ||
                                    (o.Name ?? string.Empty).Contains("Precursor Relay", StringComparison.OrdinalIgnoreCase))) &&
                                !_exhaustedRelayIds.Contains(o.Id) &&
                                !IsTemporarilyUnreachable(o.Id) &&
                                o.Distance <= 180f &&
                                !ZoneExplorerTask.IsCheckpointActivated(o))
                    .Where(o =>
                    {
                        if (CombatTask.IsBlockedByClosedBlockage(myPosForInteract, o.Position, closedBlockages95))
                            return false;
                        Vector2i w = ExilePather.IsWalkable(o.Position) ? o.Position : ExilePather.FastWalkablePositionFor(o.Position, 20, true);
                        return w != Vector2i.Zero && ExilePather.PathExistsBetween(myPosForInteract, w);
                    })
                    .OrderBy(o => o.Distance)
                    .FirstOrDefault();

                if (refillCp != null)
                {
                    if (refillCp.Distance > 18f)
                    {
                        var approach = await TryMoveTowardInteractableAsync(
                            refillCp.Id,
                            refillCp.Name,
                            refillCp.Position,
                            refillCp.Distance,
                            "FlaskRefillCheckpoint",
                            permanentZoneBlacklist: false);
                        return approach != ApproachStatus.UnreachableOrStalled;
                    }

                    _blacklistedIds.Add(refillCp.Id);
                    _permanentlyActivatedCheckpoints.Add(refillCp.Id);
                    ZoneExplorerTask.RecordActivatedCheckpoint(currentHash, refillCp.Position);
                    Log.InfoFormat("[LootAndInteractTask] Activating unactivated Checkpoint '{0}' at {1} to refill 100% Flask/Charm charges!",
                        refillCp.Name, refillCp.Position);
                    await Coroutines.InteractWith(refillCp, false);
                    await Coroutine.Sleep(350);
                    if (LokiPoe.InGameState.CheckPointUi.IsOpened)
                        await ZoneExplorerTask.TryFastTravelCheckPointUiAsync();
                    return true;
                }
            }

            // 0.45. Priority Quest Ground Items (e.g., Small Soul Core, Large Soul Core, Quest keys) before optional loot/chests
            if (s.EnableLooting && !lowHpInDanger)
            {
                WorldItem questGroundItem = null;
                float bestQuestItemDist = float.MaxValue;
                foreach (var wi in LokiPoe.ObjectManager.GetObjectsByType<WorldItem>())
                {
                    try
                    {
                        if (wi == null || !wi.IsValid)
                            continue;
                        int wiId = wi.Id;
                        if (_blacklistedIds.Contains(wiId) || IsTemporarilyUnreachable(wiId))
                            continue;
                        float wiDist = wi.Distance;
                        if (wiDist > 220f || wiDist >= bestQuestItemDist)
                            continue;
                        var item = wi.Item;
                        if (item == null)
                            continue;
                        string itemCls = item.Class ?? string.Empty;
                        string itemMeta = item.Metadata ?? string.Empty;
                        if (!itemCls.Contains("Quest", StringComparison.OrdinalIgnoreCase) &&
                            !itemMeta.Contains("Quest", StringComparison.OrdinalIgnoreCase))
                            continue;
                        if (AutoIdentifyAndEquipTask.IsStalePriorActQuestItem(item))
                            continue;
                        Vector2i wiPos = wi.Position;
                        if (CombatTask.IsBlockedByClosedBlockage(myPosForInteract, wiPos, closedBlockages95))
                            continue;
                        Vector2i walkPos = ExilePather.IsWalkable(wiPos)
                            ? wiPos
                            : ExilePather.FastWalkablePositionFor(wiPos, 25, true);
                        if (walkPos == Vector2i.Zero) walkPos = wiPos;
                        if (!ExilePather.PathExistsBetween(myPosForInteract, walkPos))
                            continue;

                        bestQuestItemDist = wiDist;
                        questGroundItem = wi;
                    }
                    catch (Exception ex) when (ex is InvalidDataException || ex is NullReferenceException) { continue; }
                }

                if (questGroundItem != null)
                {
                    var mainInv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main);
                    if (mainInv != null && questGroundItem.Item != null && !mainInv.CanFitItem(questGroundItem.Item.Size))
                    {
                        _tempUnreachableUntilMs[questGroundItem.Id] = _reachabilityEpochSw.ElapsedMilliseconds + 45000;
                        Log.WarnFormat("[LootAndInteractTask] Inventory full for quest item '{0}'. Cooling down 45s.", questGroundItem.Item.FullName);
                    }
                    else
                    {
                        if (questGroundItem.Distance > 22f)
                        {
                            var approach = await TryMoveTowardInteractableAsync(
                                questGroundItem.Id,
                                questGroundItem.Item?.FullName ?? questGroundItem.Name,
                                questGroundItem.Position,
                                questGroundItem.Distance,
                                "QuestGroundItem",
                                permanentZoneBlacklist: false);
                            return approach != ApproachStatus.UnreachableOrStalled;
                        }

                        int tries = _attemptCounts.TryGetValue(questGroundItem.Id, out int c) ? c + 1 : 1;
                        _attemptCounts[questGroundItem.Id] = tries;
                        if (tries > 4)
                        {
                            _tempUnreachableUntilMs[questGroundItem.Id] = _reachabilityEpochSw.ElapsedMilliseconds + 45000;
                            _attemptCounts.Remove(questGroundItem.Id);
                            return false;
                        }

                        string qItemName = questGroundItem.Item?.FullName ?? questGroundItem.Name;
                        Log.InfoFormat("[LootAndInteractTask] Looting quest ground item '{0}' (dist={1:F1}, try={2}/4)...",
                            qItemName, questGroundItem.Distance, tries);
                        LokiPoe.ProcessHookManager.ClearAllKeyStates();
                        await Coroutines.CloseBlockingWindows();
                        if (tries == 3)
                        {
                            LokiPoe.Input.SimulateKeyEvent(Keys.Z, true, false, false);
                            await Coroutine.Sleep(90);
                            LokiPoe.Input.SimulateKeyEvent(Keys.Z, true, false, false);
                            await Coroutine.Sleep(110);
                        }
                        try
                        {
                            await Coroutines.Loot(questGroundItem, false, 1);
                        }
                        catch (Exception ex)
                        {
                            Log.DebugFormat("[LootAndInteractTask] Handled quest loot jitter for '{0}': {1}", qItemName, ex.Message);
                            _tempUnreachableUntilMs[questGroundItem.Id] = _reachabilityEpochSw.ElapsedMilliseconds + 15000;
                        }
                        await Coroutine.Sleep(80);
                        return true;
                    }
                }
            }

            // 0.5. Priority Campaign Quest Interactables & In-Zone Quest NPCs (BEFORE optional WorldItems, Shrines, and Chests)
            if (!IsUltimatumArea() && !lowHpInDanger)
            {
                NetworkObject priorityQuestObj = null;
                if (!TryFindPriorityQuestInteractable(myPosForInteract, 140f, closedBlockages95, out priorityQuestObj))
                {
                    // Also check distant league/quest encounter markers up to 250f (FarrowEncounterMarker / Expedition2EncounterQuest)
                    float bestMarkerDist = float.MaxValue;
                    foreach (var o in LokiPoe.ObjectManager.Objects)
                    {
                        try
                        {
                            if (o == null || !o.IsValid || !o.IsTargetable)
                                continue;
                            int oid = o.Id;
                            if (_blacklistedIds.Contains(oid) || IsTemporarilyUnreachable(oid))
                                continue;
                            float od = o.Distance;
                            if (od > 250f || od >= bestMarkerDist || !IsLeagueEncounterMarker(o))
                                continue;
                            Vector2i oPos = o.Position;
                            if (CombatTask.IsBlockedByClosedBlockage(myPosForInteract, oPos, closedBlockages95))
                                continue;
                            Vector2i walkPos = ExilePather.IsWalkable(oPos)
                                ? oPos
                                : ExilePather.FastWalkablePositionFor(oPos, 25, true);
                            if (walkPos == Vector2i.Zero) walkPos = oPos;
                            if (!ExilePather.PathExistsBetween(myPosForInteract, walkPos))
                                continue;
                            bestMarkerDist = od;
                            priorityQuestObj = o;
                        }
                        catch (Exception ex) when (ex is InvalidDataException || ex is NullReferenceException) { continue; }
                    }
                }

                if (priorityQuestObj != null)
                {
                    int qId = 0;
                    string qName = string.Empty;
                    string qMeta = string.Empty;
                    float qDist = 0f;
                    Vector2i qPos = Vector2i.Zero;
                    bool qFloatingIcon = false;
                    bool qIsMarker = false;
                    try
                    {
                        qId = priorityQuestObj.Id;
                        qName = priorityQuestObj.Name ?? string.Empty;
                        qMeta = priorityQuestObj.Metadata ?? string.Empty;
                        qDist = priorityQuestObj.Distance;
                        qPos = priorityQuestObj.Position;
                        qFloatingIcon = priorityQuestObj.HasNpcFloatingIcon;
                        qIsMarker = IsLeagueEncounterMarker(priorityQuestObj);
                    }
                    catch (InvalidDataException)
                    {
                        priorityQuestObj = null;
                    }

                    if (priorityQuestObj != null)
                    {
                        if (qDist > 18f)
                        {
                            Vector2i moveDest = ExilePather.IsWalkable(qPos)
                                ? qPos
                                : ExilePather.FastWalkablePositionFor(qPos, 25, true);
                            if (moveDest == Vector2i.Zero) moveDest = qPos;
                            var approach = await TryMoveTowardInteractableAsync(
                                qId,
                                qName,
                                moveDest,
                                qDist,
                                qIsMarker ? "EncounterMarker" : (qFloatingIcon ? "InZoneNpc" : "QuestMechanism"),
                                permanentZoneBlacklist: false,
                                stallTimeoutMs: 4500,
                                objectMetadata: qMeta);
                            return approach != ApproachStatus.UnreachableOrStalled;
                        }

                        if (qIsMarker)
                        {
                            _blacklistedIds.Add(qId);
                            Log.InfoFormat("[LootAndInteractTask] Interacting with priority encounter marker '{0}' (Id={1}).", qName, qId);
                            await Coroutines.InteractWith(priorityQuestObj, false);
                            await Coroutine.Sleep(250);
                            return true;
                        }

                        bool isDialogueNpc = qFloatingIcon || (priorityQuestObj is Npc &&
                            !qMeta.Contains("KeyPedestal", StringComparison.OrdinalIgnoreCase) &&
                            !qMeta.Contains("SummonAlly", StringComparison.OrdinalIgnoreCase) &&
                            !qMeta.Contains("MachinariumGeneratorButton", StringComparison.OrdinalIgnoreCase));

                        if (isDialogueNpc)
                        {
                            if (!_npcThrottle.TryGetValue(qId, out var nsw) || nsw.ElapsedMilliseconds >= 5000)
                            {
                                int tries = _attemptCounts.TryGetValue(qId, out int c) ? c + 1 : 1;
                                _attemptCounts[qId] = tries;
                                _npcThrottle[qId] = Stopwatch.StartNew();

                                if (!qFloatingIcon || tries >= 2)
                                {
                                    _blacklistedIds.Add(qId);
                                    Log.InfoFormat("[LootAndInteractTask] In-zone NPC '{0}' interacted (no remaining quest marker). Blacklisted for this zone visit.", qName);
                                }

                                Log.InfoFormat("[LootAndInteractTask] Interacting with priority in-zone NPC '{0}' ({1}) at dist={2:F1} (HasFloatingIcon={3}, tries={4}).",
                                    qName, qMeta, qDist, qFloatingIcon, tries);
                                await Coroutines.InteractWith(priorityQuestObj, false);
                                await Coroutine.Sleep(350);
                                return true;
                            }
                            else if (qFloatingIcon)
                            {
                                return true;
                            }
                        }
                        else
                        {
                            bool isKeyPedestal = qMeta.Contains("KeyPedestal", StringComparison.OrdinalIgnoreCase) ||
                                                 qName.Contains("Stone Altar", StringComparison.OrdinalIgnoreCase) ||
                                                 qMeta.Contains("MachinariumGeneratorButton", StringComparison.OrdinalIgnoreCase) ||
                                                 qName.Contains("Generator", StringComparison.OrdinalIgnoreCase);

                            bool alreadyDone = IsStateMachineActivated(priorityQuestObj) ||
                                               !priorityQuestObj.IsTargetable ||
                                               (priorityQuestObj is Chest chDone && chDone.IsOpened);
                            if (alreadyDone)
                            {
                                _blacklistedIds.Add(qId);
                                _permanentlyActivatedCheckpoints.Add(qId);
                                return true;
                            }

                            int tries = _attemptCounts.TryGetValue(qId, out int c) ? c + 1 : 1;
                            _attemptCounts[qId] = tries;

                            bool isBossPlatformLever = qMeta.Contains("BossPlatformLever", StringComparison.OrdinalIgnoreCase);
                            bool isTerrainLever = isBossPlatformLever ||
                                qMeta.Contains("Platform", StringComparison.OrdinalIgnoreCase) ||
                                qMeta.Contains("Bridge", StringComparison.OrdinalIgnoreCase) ||
                                qMeta.Contains("Door", StringComparison.OrdinalIgnoreCase) ||
                                qMeta.Contains("Lever", StringComparison.OrdinalIgnoreCase) ||
                                qMeta.Contains("BossElevatorTransition", StringComparison.OrdinalIgnoreCase);

                            Log.InfoFormat("[LootAndInteractTask] Interacting with priority quest mechanism '{0}' ({1}) at dist={2:F1} (attempt {3}/2).",
                                qName, qMeta, qDist, tries);
                            bool interactOk = await Coroutines.InteractWith(priorityQuestObj, false);
                            await Coroutine.Sleep(350);

                            if (isKeyPedestal &&
                                LokiPoe.IsInGame && LokiPoe.Me != null && !LokiPoe.Me.IsDead &&
                                LokiPoe.ProcessHookManager.IsEnabled &&
                                priorityQuestObj.IsValid && priorityQuestObj.IsTargetable &&
                                !IsStateMachineActivated(priorityQuestObj))
                            {
                                int clickX = -1, clickY = -1;
                                var icw = priorityQuestObj.InteractCenterWorld;
                                if (icw.X == 0 && icw.Y == 0 && icw.Z == 0)
                                {
                                    float wx = priorityQuestObj.Position.X * 10.869565f;
                                    float wy = priorityQuestObj.Position.Y * 10.869565f;
                                    float wz = LokiPoe.ClientFunctions.GetHeightAt(priorityQuestObj.Position.X, priorityQuestObj.Position.Y) + 40f;
                                    LokiPoe.ClientFunctions.WorldToScreen(wx, wy, wz, out clickX, out clickY);
                                }
                                else
                                {
                                    LokiPoe.ClientFunctions.WorldToScreen(icw.X, icw.Y, icw.Z, out clickX, out clickY);
                                }

                                if (clickX > 0 && clickY > 0)
                                {
                                    (clickX, clickY) = global::ForbiddenRitesBot.Humanizer.NormalizeWorldToScreenForClient(clickX, clickY, coordinateIsViewportRelative: false);
                                    Log.InfoFormat("[LootAndInteractTask] KeyPedestal fallback click (interactOk={0}) at screen ({1}, {2}) for '{3}'.",
                                        interactOk, clickX, clickY, qName);
                                    MouseManager.SetMousePosition(new Vector2i(clickX, clickY), false);
                                    await Coroutine.Sleep(60);
                                    MouseManager.ClickLMB(clickX, clickY);
                                    await Coroutine.Sleep(350);
                                }
                            }

                            bool activatedAfter = false;
                            int pollTries = isTerrainLever ? 10 : (isKeyPedestal ? 6 : 1);
                            for (int p = 0; p < pollTries; p++)
                            {
                                if (!LokiPoe.IsInGame || LokiPoe.Me == null)
                                    break;
                                try
                                {
                                    activatedAfter = isBossPlatformLever
                                        ? IsStateMachineActivated(priorityQuestObj)
                                        : (!priorityQuestObj.IsValid ||
                                           !priorityQuestObj.IsTargetable ||
                                           IsStateMachineActivated(priorityQuestObj) ||
                                           (priorityQuestObj is Chest chAfter && chAfter.IsOpened));
                                }
                                catch (InvalidDataException)
                                {
                                    activatedAfter = !isBossPlatformLever;
                                }
                                if (activatedAfter)
                                    break;
                                if (p + 1 < pollTries)
                                    await Coroutine.Sleep(250);
                            }

                            if (activatedAfter)
                            {
                                _blacklistedIds.Add(qId);
                                _permanentlyActivatedCheckpoints.Add(qId);
                                _attemptCounts.Remove(qId);
                                BlockedDoorTracker.MarkUnblocked(qId);
                                if (isTerrainLever || isKeyPedestal)
                                {
                                    await Coroutine.Sleep(isBossPlatformLever ? 4500 : (isKeyPedestal ? 800 : 2500));
                                    if (BotManager.IsRunning && LokiPoe.IsInGame && LokiPoe.Me != null &&
                                        !LokiPoe.StateManager.IsAreaLoadingStateActive && LokiPoe.LocalData.AreaHash != 0)
                                    {
                                        ExilePather.Reload(true);
                                        Log.InfoFormat("[LootAndInteractTask] Reloaded ExilePather after activating terrain mechanism '{0}' ({1}).", qName, qMeta);
                                    }
                                }
                            }
                            else if (tries >= 2)
                            {
                                _tempUnreachableUntilMs[qId] = _reachabilityEpochSw.ElapsedMilliseconds + 45000;
                                if (BlockedDoorTracker.IsDoorOrGateLike(qName, qMeta))
                                    BlockedDoorTracker.MarkBlockedWithCooldown(qId, 45000);
                                _attemptCounts.Remove(qId);
                                Log.InfoFormat("[LootAndInteractTask] Quest mechanism '{0}' (Id={1}, KeyPedestal={2}) did not activate after 2 clicks; cooling down 45s instead of permanent blacklist.",
                                    qName, qId, isKeyPedestal);
                            }

                            if (LokiPoe.InGameState.CheckPointUi.IsOpened)
                            {
                                await ZoneExplorerTask.TryFastTravelCheckPointUiAsync();
                                return true;
                            }

                            if (LokiPoe.StateManager.IsEscapeStateActive)
                                await UiEscapeGuard.DismissEscapeMenuAsync(200, "LootAndInteractTask.QuestMechEscape");
                            else
                                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.TutorialUi.IsOpened || LokiPoe.InGameState.InstanceManagerUi.IsOpened, 200, 1, "LootAndInteractTask.QuestMechBlockingUi");

                            return true;
                        }
                    }
                }
            }

            // 1. Loot high-value ground items within LootRange (skip during active Breach wave, or when <=60% HP / hybrid<=30% ES with active hostiles nearby)
            bool deliriumFogSprint = AtlasProgressionService.IsTimedDeliriumMirrorSprintActive() &&
                                     !EndgameMapTask.IsPostBossInArea(currentHash);
            if (s.EnableLooting && !lowHpInDanger && !activeBreachEncounter && !activeRitualEncounter)
            {
                bool speedrunLoot = CombatTask.IsCampaignSpeedrunRush();
                float maxHighPrioLootRange = speedrunLoot ? 160f : Math.Max(s.LootRange, 220f);
                float dotLootRange = Math.Max(s.LootRange, 58f);
                var worldItem = LokiPoe.ObjectManager.GetObjectsByType<WorldItem>()
                    .Where(wi =>
                    {
                        try
                        {
                            if (wi == null || !wi.IsValid || _blacklistedIds.Contains(wi.Id) || IsTemporarilyUnreachable(wi.Id))
                                return false;
                            string wiDropName = wi.Item?.FullName ?? wi.Item?.Name ?? string.Empty;
                            if (!string.IsNullOrEmpty(wiDropName) && _fieldDroppedItems.Count > 0 &&
                                _fieldDroppedItems.Any(fd => fd.Pos.Distance(wi.Position) <= 35f &&
                                                             string.Equals(fd.Name, wiDropName, StringComparison.OrdinalIgnoreCase)))
                                return false;
                            if (!ShouldPickUpItem(wi.Item, s))
                                return false;
                            float d = wi.Distance;
                            if (deliriumFogSprint)
                            {
                                // During active timed Delirium fog sprint, ONLY stop inline (<=22f) for truly ultra-high-value drops;
                                // everything else is tracked by MechanicTracker and looted after the Boss dies and Delirium ends.
                                if (d > 22f || wi.Item == null)
                                    return false;
                                string fn = wi.Item.FullName ?? wi.Item.Name ?? string.Empty;
                                return wi.Item.Rarity == Rarity.Unique ||
                                       fn.Contains("Mirror of Kalandra", StringComparison.OrdinalIgnoreCase) ||
                                       fn.Contains("Divine Orb", StringComparison.OrdinalIgnoreCase) ||
                                       fn.Contains("Hinekora", StringComparison.OrdinalIgnoreCase) ||
                                       fn.Contains("Orb of Annulment", StringComparison.OrdinalIgnoreCase) ||
                                       fn.Contains("Orb of Chance", StringComparison.OrdinalIgnoreCase) ||
                                       fn.Contains("Fracturing Orb", StringComparison.OrdinalIgnoreCase) ||
                                       fn.Contains("Perfect Jeweller", StringComparison.OrdinalIgnoreCase) ||
                                       fn.Contains("Audience", StringComparison.OrdinalIgnoreCase) ||
                                       fn.Contains("Simulacrum", StringComparison.OrdinalIgnoreCase);
                            }
                            if (speedrunLoot)
                            {
                                // Decision 3: Opportunistic <= 22f for Gold/Scrolls/Transmutes/Rares; <= 160f + PathExistsBetween ONLY for Quest/Uncut/Uniques/>=Alch-Regal-Ex-Chaos
                                if (d <= 22f)
                                {
                                    return wi.HasVisibleHighlightLabel &&
                                           !CombatTask.IsBlockedByClosedBlockage(myPosForInteract, wi.Position, closedBlockages95);
                                }
                                if (d <= 160f && IsLongDetourSpeedrunDrop(wi.Item))
                                {
                                    Vector2i wPos = wi.Position;
                                    if (CombatTask.IsBlockedByClosedBlockage(myPosForInteract, wPos, closedBlockages95))
                                        return false;
                                    Vector2i walkPt = ExilePather.IsWalkable(wPos)
                                        ? wPos
                                        : ExilePather.FastWalkablePositionFor(wPos, 25, true);
                                    if (walkPt == Vector2i.Zero) walkPt = wPos;
                                    return ExilePather.PathExistsBetween(myPosForInteract, walkPt);
                                }
                                return false;
                            }

                            if (wispTetherActive && d > 28f && wi.Position.Distance(activeWispPos) > 38f)
                                return false;

                            if (IsFieldDroppedTrash(wi.Item?.FullName, wi.Position))
                                return false;

                            return (d <= s.LootRange && wi.HasVisibleHighlightLabel) ||
                                   (d <= dotLootRange && wi.HasVisibleHighlightLabel && wi.Item != null &&
                                    (wi.Item.Rarity >= Rarity.Rare ||
                                     (wi.Item.Class ?? string.Empty).Contains("Currency", StringComparison.OrdinalIgnoreCase) ||
                                     (wi.Item.Class ?? string.Empty).Contains("Gem", StringComparison.OrdinalIgnoreCase))) ||
                                   (d <= maxHighPrioLootRange && IsHighPriorityGroundDrop(wi.Item));
                        }
                        catch (Exception ex) when (ex is InvalidDataException || ex is NullReferenceException) { return false; }
                    })
                    .OrderBy(wi => wi.Distance)
                    .FirstOrDefault();

                if (worldItem != null)
                {
                    var mainInv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main);
                    if (mainInv != null && worldItem.Item != null && !mainInv.CanFitItem(worldItem.Item.Size))
                    {
                        _blacklistedIds.Add(worldItem.Id);
                        Log.WarnFormat("[LootAndInteractTask] Inventory full for '{0}'. Blacklisting item.", worldItem.Item.FullName);
                        return false;
                    }

                    if (worldItem.Distance > 22f)
                    {
                        bool nearBreachOrigin = _lastActivatedBreachHash == currentHash &&
                                                _lastActivatedBreachPos != Vector2i.Zero &&
                                                worldItem.Position.Distance(_lastActivatedBreachPos) <= 220f;
                        var approach = await TryMoveTowardInteractableAsync(
                            worldItem.Id,
                            worldItem.Item?.FullName ?? worldItem.Name,
                            worldItem.Position,
                            worldItem.Distance,
                            "WorldItem",
                            permanentZoneBlacklist: !nearBreachOrigin,
                            maxMoveFails: nearBreachOrigin ? 6 : 3,
                            stallTimeoutMs: nearBreachOrigin ? 4000 : 2200,
                            forceDirectWhenClose: nearBreachOrigin);
                        return approach != ApproachStatus.UnreachableOrStalled;
                    }

                    int tries = _attemptCounts.TryGetValue(worldItem.Id, out int c) ? c + 1 : 1;
                    _attemptCounts[worldItem.Id] = tries;
                    if (tries > 4)
                    {
                        _blacklistedIds.Add(worldItem.Id);
                        return false;
                    }

                    string itemName = worldItem.Item?.FullName ?? worldItem.Name;
                    string itemRarity = worldItem.Item?.Rarity.ToString() ?? string.Empty;
                    string itemClass = worldItem.Item?.Class ?? string.Empty;
                    int itemStack = Math.Max(1, worldItem.Item?.StackCount ?? 1);
                    double estimatedEx = EstimateItemExValue(worldItem.Item);
                    Log.InfoFormat("[LootAndInteractTask] Looting '{0}' (dist={1:F1}, try={2}/4)...", itemName, worldItem.Distance, tries);
                    LokiPoe.ProcessHookManager.ClearAllKeyStates();
                    await Coroutines.CloseBlockingWindows();

                    // ExiledBot2 v0.9.5+ Highlight Toggle Unstucker: double-tap Keys.Z on retry 3 to reset displaced 2D ground item labels
                    if (tries == 3)
                    {
                        Log.InfoFormat("[LootAndInteractTask] Toggling ground item highlight labels (Keys.Z x2) to reset label offset for '{0}'.", itemName);
                        LokiPoe.Input.SimulateKeyEvent(Keys.Z, true, false, false);
                        await Coroutine.Sleep(90);
                        LokiPoe.Input.SimulateKeyEvent(Keys.Z, true, false, false);
                        await Coroutine.Sleep(110);
                    }

                    int lootTargetId = worldItem.Id;
                    Vector2i lootTargetPos = worldItem.Position;
                    // Bug #6 fix: tri-state ground observation (true=present, false=confirmed absent, null=unreadable)
                    // so an ObjectManager read exception never falsely credits MarketBridgeService.RecordLootedItem.
                    bool? TryCheckStillOnGround()
                    {
                        try
                        {
                            return LokiPoe.ObjectManager.Objects.Any(o => o != null && o.Id == lootTargetId && o.IsValid);
                        }
                        catch
                        {
                            return null;
                        }
                    }

                    void RecordOrQueuePendingLoot(bool? stillOnGroundState, bool lootActionSucceeded)
                    {
                        if (stillOnGroundState == false && lootActionSucceeded)
                        {
                            _pendingLootTelemetry.Remove(lootTargetId);
                            MarketBridgeService.RecordLootedItem(itemName, itemRarity, itemClass, estimatedEx, itemStack);
                            if (_discoveredMechanicsByArea.TryGetValue(currentHash, out var lootPois) &&
                                lootPois.TryGetValue(lootTargetId, out var lootPoi))
                            {
                                lootPoi.Completed = true;
                            }
                        }
                        else
                        {
                            _pendingLootTelemetry[lootTargetId] = new PendingLootTelemetry
                            {
                                Id = lootTargetId,
                                Pos = lootTargetPos,
                                Name = itemName,
                                Rarity = itemRarity,
                                ItemClass = itemClass,
                                EstimatedEx = estimatedEx,
                                Stack = itemStack,
                                SeenMs = _lootSessionSw.ElapsedMilliseconds
                            };
                        }
                    }

                    try
                    {
                        var lootRes = await Coroutines.Loot(worldItem, false, 1);
                        bool lootOk = lootRes == DreamPoeBot.Loki.Game.LootResult.None;
                        await Coroutine.Sleep(80);
                        RecordOrQueuePendingLoot(TryCheckStillOnGround(), lootOk);
                    }
                    catch (Exception ex)
                    {
                        RecordOrQueuePendingLoot(TryCheckStillOnGround(), lootActionSucceeded: false);
                        Log.DebugFormat("[LootAndInteractTask] Handled loot jitter for '{0}': {1}", itemName, ex.Message);
                        _blacklistedIds.Add(lootTargetId);
                    }
                    return true;
                }
            }

            // 2. Activate nearby Shrines & Chests (requires no active un-imprisoned/non-immune hostile within 20f; no rarity exclusions)
            bool hasNearbyHostile20 = false;
            if (hasNearbyHostile45)
            {
                foreach (var m in LokiPoe.ObjectManager.GetObjectsByType<Monster>())
                {
                    try
                    {
                        if (m != null && m.IsValid && !m.IsDead && m.IsHostile && m.IsTargetable &&
                            !m.IsHidden && !m.IsImprisoned && !m.CannotDie &&
                            !ForbiddenRitesRoutine.IsDamageImmune(m) &&
                            m.Distance <= 20f && !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m))
                        {
                            hasNearbyHostile20 = true;
                            break;
                        }
                    }
                    catch (System.IO.InvalidDataException) { }
                }
            }
            if (s.OpenShrinesAndChests && !hasNearbyHostile20)
            {
                float shrineMaxDist = deliriumFogSprint ? 0f : 85f;

                var shrine = shrineMaxDist <= 0f
                    ? null
                    : LokiPoe.ObjectManager.GetObjectsByType<Shrine>()
                    .Where(sh =>
                    {
                        if (sh == null || !sh.IsValid || _blacklistedIds.Contains(sh.Id) ||
                            !sh.IsTargetable || sh.IsDeactivated || sh.Distance > shrineMaxDist)
                            return false;
                        if (wispTetherActive && sh.Distance > 28f && sh.Position.Distance(activeWispPos) > 38f)
                            return false;
                        if (CombatTask.IsBlockedByClosedBlockage(myPosForInteract, sh.Position, closedBlockages95))
                            return false;
                        Vector2i shWalk = ExilePather.IsWalkable(sh.Position)
                            ? sh.Position
                            : ExilePather.FastWalkablePositionFor(sh.Position, 18, true);
                        return shWalk != Vector2i.Zero && ExilePather.PathExistsBetween(myPosForInteract, shWalk);
                    })
                    .OrderBy(sh => sh.Distance)
                    .FirstOrDefault();

                if (shrine != null)
                {
                    if (shrine.Distance > 18f)
                    {
                        var approach = await TryMoveTowardInteractableAsync(
                            shrine.Id,
                            shrine.Name,
                            shrine.Position,
                            shrine.Distance,
                            "Shrine",
                            permanentZoneBlacklist: true);
                        return approach != ApproachStatus.UnreachableOrStalled;
                    }

                    // Bug #7 fix: interact first and persist shrine completion only after confirming deactivation.
                    int shrineId = shrine.Id;
                    Vector2i shrinePos = shrine.Position;
                    string shrineName = shrine.Name;
                    Log.InfoFormat("[LootAndInteractTask] Activating Shrine '{0}'.", shrineName);
                    bool shrineInteracted = await Coroutines.InteractWith(shrine, false);
                    await Coroutine.Sleep(80);
                    bool shrineDeactivated = false;
                    try { shrineDeactivated = !shrine.IsValid || shrine.IsDeactivated || !shrine.IsTargetable; } catch { }
                    if (shrineInteracted && shrineDeactivated)
                    {
                        MarkObjectBlacklisted(shrineId, shrinePos);
                    }
                    else
                    {
                        _blacklistedIds.Add(shrineId);
                    }
                    return true;
                }

                var chest = (deliriumFogSprint || activeRitualEncounter) ? null : LokiPoe.ObjectManager.GetObjectsByType<Chest>()
                    .Where(ch => ch != null && ch.IsValid && !_blacklistedIds.Contains(ch.Id) &&
                                 ch.IsTargetable && !ch.IsOpened && !ch.IsLocked && !ch.OpensOnDamage &&
                                 (!wispTetherActive || ch.Distance <= 24f || ch.Position.Distance(activeWispPos) <= 32f) &&
                                 (!activeBreachEncounter || ch.Distance <= 25f ||
                                  (ch.Metadata ?? string.Empty).Contains("Breach", StringComparison.OrdinalIgnoreCase) ||
                                  (ch.Name ?? string.Empty).Contains("Clasped", StringComparison.OrdinalIgnoreCase)) &&
                                 IsHighValueOrQuestChest(ch) && ch.Distance <= 130f)
                    .OrderByDescending(ch => ((ch.Name ?? string.Empty).Contains("Clasped", StringComparison.OrdinalIgnoreCase) ||
                                              (ch.Metadata ?? string.Empty).Contains("Breach", StringComparison.OrdinalIgnoreCase)) ? 1 : 0)
                    .ThenBy(ch => ch.Distance)
                    .FirstOrDefault();

                // If a Conqueror Supplies crate is locked/untargetable, approach it so local guards are cleared and it unlocks.
                if (chest == null && !deliriumFogSprint && !activeRitualEncounter)
                {
                    var lockedSupplies = LokiPoe.ObjectManager.GetObjectsByType<Chest>()
                        .Where(ch => ch != null && ch.IsValid && !_blacklistedIds.Contains(ch.Id) &&
                                     !ch.IsOpened && IsConquerorsSuppliesChest(ch) &&
                                     (ch.IsLocked || !ch.IsTargetable) &&
                                     ch.Distance <= 130f)
                        .OrderBy(ch => ch.Distance)
                        .FirstOrDefault();
                    if (lockedSupplies != null)
                    {
                        bool guardAliveNear = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                            .Any(m => m != null && m.IsValid && m.IsAliveHostile && !m.IsHidden &&
                                      m.IsTargetable && !m.CannotDie &&
                                      m.Position.Distance(lockedSupplies.Position) <= 95f &&
                                      !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m) &&
                                      !ForbiddenRitesRoutine.IsDamageImmune(m));
                        if (guardAliveNear || lockedSupplies.Distance > 22f)
                        {
                            if (lockedSupplies.Distance > 22f)
                            {
                                if (_backtrackLogSw.ElapsedMilliseconds >= 2500)
                                {
                                    _backtrackLogSw.Restart();
                                    Log.InfoFormat("[LootAndInteractTask] Approaching locked/guarded Conqueror Supplies '{0}' @ {1} (dist={2:F1}) to clear local guards.",
                                        lockedSupplies.Name, lockedSupplies.Position, lockedSupplies.Distance);
                                }
                                var approach = await TryMoveTowardInteractableAsync(
                                    lockedSupplies.Id,
                                    lockedSupplies.Name,
                                    lockedSupplies.Position,
                                    lockedSupplies.Distance,
                                    "ConquerorSupplies",
                                    permanentZoneBlacklist: false);
                                return approach != ApproachStatus.UnreachableOrStalled;
                            }
                        }
                    }
                }

                if (chest != null)
                {
                    if (chest.Distance > 16f)
                    {
                        var approach = await TryMoveTowardInteractableAsync(
                            chest.Id,
                            chest.Name,
                            chest.Position,
                            chest.Distance,
                            "Chest",
                            permanentZoneBlacklist: true);
                        return approach != ApproachStatus.UnreachableOrStalled;
                    }

                    if (chest.IsStrongBox && await TryUpgradeStrongboxAsync(chest))
                        return true;

                    int tries = _attemptCounts.TryGetValue(chest.Id, out int c) ? c + 1 : 1;
                    _attemptCounts[chest.Id] = tries;
                    if (tries >= (chest.IsStrongBox ? 4 : 2))
                        MarkObjectBlacklisted(chest.Id, chest.Position);

                    Log.InfoFormat("[LootAndInteractTask] Opening Chest '{0}'.", chest.Name);
                    if (chest.IsStrongBox)
                    {
                        _lastActivatedStrongboxHash = currentHash;
                        _lastActivatedStrongboxPos = chest.Position;
                        _activeStrongboxEncounterSw.Restart();
                        _lastStrongboxHostileSeenMs = 0;
                        _strongboxUnlockedAtMs = 0;
                    }
                    await Coroutines.InteractWith(chest, false);
                    await Coroutine.Sleep(chest.IsStrongBox ? 250 : 80);
                    if (chest.IsStrongBox && !_activeStrongboxSw.ContainsKey(chest.Id))
                        _activeStrongboxSw[chest.Id] = Stopwatch.StartNew();
                    return true;
                }

                // Wait for any active locked Strongbox nearby to finish spawning, clear ambush waves & pop its rewards (up to 70s)
                var activeStrongbox = (!deliriumFogSprint && !activeRitualEncounter)
                    ? LokiPoe.ObjectManager.GetObjectsByType<Chest>()
                        .Where(ch => ch != null && ch.IsValid && ch.IsStrongBox &&
                                     ch.IsLocked && !ch.IsOpened && ch.Distance <= 180f)
                        .OrderBy(ch => ch.Distance)
                        .FirstOrDefault()
                    : null;
                if (activeStrongbox != null)
                {
                    if (!_activeStrongboxSw.TryGetValue(activeStrongbox.Id, out var sbSw))
                    {
                        sbSw = Stopwatch.StartNew();
                        _activeStrongboxSw[activeStrongbox.Id] = sbSw;
                    }
                    if (sbSw.ElapsedMilliseconds < 70000)
                    {
                        var sbStraggler = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                            .Where(m => m != null && m.IsValid && m.IsAliveHostile && m.IsTargetable &&
                                        (!m.IsHidden || m.Position.Distance(activeStrongbox.Position) <= 95f) &&
                                        !m.CannotDie && !m.IsImprisoned &&
                                        m.Position.Distance(activeStrongbox.Position) <= StrongboxHostileClearRadius &&
                                        !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m) && !ForbiddenRitesRoutine.IsDamageImmune(m))
                            .OrderBy(m => m.Distance)
                            .FirstOrDefault();
                        if (sbStraggler != null)
                        {
                            if (sbStraggler.Distance > 35f)
                            {
                                var approachMob = await TryMoveTowardInteractableAsync(
                                    sbStraggler.Id,
                                    sbStraggler.Name,
                                    sbStraggler.Position,
                                    sbStraggler.Distance,
                                    "ActiveStrongboxStraggler",
                                    permanentZoneBlacklist: false);
                                return approachMob != ApproachStatus.UnreachableOrStalled;
                            }
                            await Coroutine.Sleep(100);
                            return true;
                        }
                        if (activeStrongbox.Distance > 30f)
                        {
                            var approachSb = await TryMoveTowardInteractableAsync(
                                activeStrongbox.Id,
                                activeStrongbox.Name,
                                activeStrongbox.Position,
                                activeStrongbox.Distance,
                                "ActiveStrongbox",
                                permanentZoneBlacklist: false);
                            return approachSb != ApproachStatus.UnreachableOrStalled;
                        }
                        await Coroutine.Sleep(150);
                        return true;
                    }
                }
            }

            // 2b. Backtrack to any logged Chest/Shrine/WorldItem we were pulled away from during combat (suspended while tethered to an active Azmeri Wisp, Classic Expedition wave, or timed Delirium Mirror sprint!)
            bool classicWaveActive = ExpeditionRuneshapeTask.IsClassicPostDetonationWaveActive(currentHash, myPosForInteract, out _);
            bool activeRuneshapeNearby = LokiPoe.ObjectManager.Objects != null && LokiPoe.ObjectManager.Objects.Any(o =>
                o != null && o.IsValid && o.IsTargetable && o.Distance <= 220f &&
                IsRuneshapeTargetObject(o) &&
                !ExpeditionRuneshapeTask.IsRemnantCompletedOrBlacklisted(o.Id, o.Position));
            if (!hasNearbyHostile45 && !wispTetherActive && !classicWaveActive && !activeRuneshapeNearby && !deliriumFogSprint && _pendingBacktrackPois.Count > 0)
            {
                bool inMapBacktrack = LokiPoe.CurrentWorldArea?.IsMap == true;
                Vector2i fwdSegStart = Vector2i.Zero;
                Vector2i fwdSegEnd = Vector2i.Zero;
                bool hasForwardSeg = !inMapBacktrack && ZoneExplorerTask.TryGetActiveForwardSegment(out fwdSegStart, out fwdSegEnd);
                var eligibleBacktrackPois = _pendingBacktrackPois
                    .Where(kvp =>
                    {
                        if (_blacklistedIds.Contains(kvp.Key) || IsTemporarilyUnreachable(kvp.Key) ||
                            IsFieldDroppedTrash(kvp.Value.Label, kvp.Value.Pos))
                            return false;
                        if (!inMapBacktrack)
                        {
                            bool isPriorityItem = kvp.Value.Label != null &&
                                (kvp.Value.Label.Contains("Quest", StringComparison.OrdinalIgnoreCase) ||
                                 kvp.Value.Label.Contains("Unique", StringComparison.OrdinalIgnoreCase));
                            if (!isPriorityItem)
                            {
                                if (kvp.Value.Pos.Distance(myPosForInteract) > 45f)
                                    return false;
                                if (hasForwardSeg &&
                                    !Layer0ExplorationGrid.IsInForwardCorridor(fwdSegStart, fwdSegEnd, kvp.Value.Pos, 45f))
                                    return false;
                            }
                        }
                        if (inMapBacktrack &&
                            kvp.Key != _activeBacktrackPoiId &&
                            kvp.Value.Pos.Distance(myPosForInteract) > 140f &&
                            kvp.Value.Label != null &&
                            (kvp.Value.Label.Contains("Regal Shard", StringComparison.OrdinalIgnoreCase) ||
                             kvp.Value.Label.Contains("Chance Shard", StringComparison.OrdinalIgnoreCase) ||
                             kvp.Value.Label.Contains("Transmutation Shard", StringComparison.OrdinalIgnoreCase) ||
                             kvp.Value.Label.Contains("Artificer's Shard", StringComparison.OrdinalIgnoreCase) ||
                             kvp.Value.Label.Contains("Orb of Augmentation", StringComparison.OrdinalIgnoreCase) ||
                             kvp.Value.Label.Contains("Orb of Transmutation", StringComparison.OrdinalIgnoreCase) ||
                             kvp.Value.Label.Contains("Scroll of Wisdom", StringComparison.OrdinalIgnoreCase) ||
                             kvp.Value.Label.Contains("Armourer's Scrap", StringComparison.OrdinalIgnoreCase) ||
                             kvp.Value.Label.Contains("Blacksmith's Whetstone", StringComparison.OrdinalIgnoreCase)))
                        {
                            return false;
                        }
                        if (inMapBacktrack &&
                            kvp.Key != _activeBacktrackPoiId &&
                            kvp.Value.Pos.Distance(myPosForInteract) > 160f &&
                            kvp.Value.Label != null &&
                            kvp.Value.Label.Contains("Chest", StringComparison.OrdinalIgnoreCase) &&
                            !kvp.Value.Label.Contains("Strongbox", StringComparison.OrdinalIgnoreCase) &&
                            !kvp.Value.Label.Contains("Vault", StringComparison.OrdinalIgnoreCase) &&
                            !kvp.Value.Label.Contains("Abyss", StringComparison.OrdinalIgnoreCase) &&
                            !kvp.Value.Label.Contains("Excavated", StringComparison.OrdinalIgnoreCase) &&
                            !kvp.Value.Label.Contains("Expedition", StringComparison.OrdinalIgnoreCase) &&
                            !kvp.Value.Label.Contains("Essence", StringComparison.OrdinalIgnoreCase) &&
                            !kvp.Value.Label.Contains("Relic", StringComparison.OrdinalIgnoreCase) &&
                            !kvp.Value.Label.Contains("Unique", StringComparison.OrdinalIgnoreCase))
                        {
                            return false;
                        }
                        return true;
                    })
                    .OrderBy(kvp => kvp.Value.Pos.Distance(myPosForInteract))
                    .ToList();

                var nextPoi = eligibleBacktrackPois.FirstOrDefault();
                if (_activeBacktrackPoiId != 0 && nextPoi.Key != 0 && nextPoi.Key != _activeBacktrackPoiId)
                {
                    var lockedPoi = eligibleBacktrackPois.FirstOrDefault(kvp => kvp.Key == _activeBacktrackPoiId);
                    if (lockedPoi.Key != 0 &&
                        nextPoi.Value.Pos.Distance(myPosForInteract) + 120f >= lockedPoi.Value.Pos.Distance(myPosForInteract))
                    {
                        nextPoi = lockedPoi;
                    }
                }
                if (nextPoi.Key != 0)
                {
                    _activeBacktrackPoiId = nextPoi.Key;
                    Vector2i walkPos = ExilePather.IsWalkable(nextPoi.Value.Pos)
                        ? nextPoi.Value.Pos
                        : ExilePather.FastWalkablePositionFor(nextPoi.Value.Pos, 20, true);
                    var liveBacktrackObj = LokiPoe.ObjectManager.GetObjectById(nextPoi.Key);
                    if (liveBacktrackObj != null &&
                        (liveBacktrackObj is Monster || !liveBacktrackObj.IsValid || !liveBacktrackObj.IsTargetable))
                    {
                        _pendingBacktrackPois.Remove(nextPoi.Key);
                        _activeBacktrackPoiId = 0;
                    }
                    else if (walkPos != Vector2i.Zero && ExilePather.PathDistance(myPosForInteract, walkPos) < 1_000_000f)
                    {
                        if (myPosForInteract.Distance(walkPos) <= 35f)
                        {
                            _backtrackCompletedIds.Add(nextPoi.Key);
                            _pendingBacktrackPois.Remove(nextPoi.Key);
                            _activeBacktrackPoiId = 0;
                        }
                        else
                        {
                            if (myPosForInteract.Distance(walkPos) > 300f &&
                                await ZoneExplorerTask.TryFastTravelViaNearbyCheckpointAsync(walkPos))
                            {
                                return true;
                            }
                            if (_backtrackLogSw.ElapsedMilliseconds >= 4000)
                            {
                                _backtrackLogSw.Restart();
                                Log.InfoFormat("[LootAndInteractTask] Backtracking to logged {0} @ {1} (dist={2:F0}).",
                                    nextPoi.Value.Label, walkPos, myPosForInteract.Distance(walkPos));
                            }
                            var approach = await TryMoveTowardInteractableAsync(
                                nextPoi.Key,
                                nextPoi.Value.Label,
                                walkPos,
                                myPosForInteract.Distance(walkPos),
                                "BacktrackPoi",
                                permanentZoneBlacklist: false,
                                stallTimeoutMs: 6000);
                            if (approach == ApproachStatus.UnreachableOrStalled)
                            {
                                _pendingBacktrackPois.Remove(nextPoi.Key);
                                _activeBacktrackPoiId = 0;
                                return false;
                            }
                            return true;
                        }
                    }
                    else
                    {
                        _pendingBacktrackPois.Remove(nextPoi.Key);
                        _activeBacktrackPoiId = 0;
                    }
                }
                else
                {
                    _activeBacktrackPoiId = 0;
                }
            }

            // 3. Activate nearby Checkpoints, Wells, Tower Beacons, In-Zone Quest/League NPCs (Farrow, Una, etc.) & Quest Mechanisms
            if (s.ActivateCheckpointsAndWaypoints)
            {
                // 3a. Check for in-zone NPCs (e.g., Farrow in Clearfell / Runes of Aldur, Una in the wild) within 140f
                var inZoneNpc = LokiPoe.ObjectManager.Objects
                    .Where(o => o != null && o.IsValid && !_blacklistedIds.Contains(o.Id) &&
                                !IsTemporarilyUnreachable(o.Id) &&
                                o.Distance <= 140f && IsInZoneQuestOrLeagueNpc(o))
                    .OrderByDescending(o => o.HasNpcFloatingIcon)
                    .ThenBy(o => o.Distance)
                    .FirstOrDefault();

                if (inZoneNpc != null)
                {
                    if (inZoneNpc.Distance > 18f)
                    {
                        var approach = await TryMoveTowardInteractableAsync(
                            inZoneNpc.Id,
                            inZoneNpc.Name,
                            inZoneNpc.Position,
                            inZoneNpc.Distance,
                            "InZoneNpc",
                            permanentZoneBlacklist: false,
                            stallTimeoutMs: 4500);
                        return approach != ApproachStatus.UnreachableOrStalled;
                    }

                    // If throttled recently, yield so other tasks (like ExpeditionRuneshapeTask or dialogue) can execute without click-spamming
                    if (!_npcThrottle.TryGetValue(inZoneNpc.Id, out var nsw) || nsw.ElapsedMilliseconds >= 5000)
                    {
                        int tries = _attemptCounts.TryGetValue(inZoneNpc.Id, out int c) ? c + 1 : 1;
                        _attemptCounts[inZoneNpc.Id] = tries;
                        _npcThrottle[inZoneNpc.Id] = Stopwatch.StartNew();

                        string npcMeta = inZoneNpc.Metadata ?? string.Empty;
                        string npcName = inZoneNpc.Name ?? string.Empty;
                        bool isQuestMech = npcMeta.Contains("KeyPedestal", StringComparison.OrdinalIgnoreCase) ||
                                           npcName.Contains("Stone Altar", StringComparison.OrdinalIgnoreCase) ||
                                           npcMeta.Contains("SummonAlly", StringComparison.OrdinalIgnoreCase) ||
                                           npcName.Contains("Summon Alva", StringComparison.OrdinalIgnoreCase) ||
                                           npcMeta.Contains("MachinariumGeneratorButton", StringComparison.OrdinalIgnoreCase) ||
                                           npcName.Equals("Generator", StringComparison.OrdinalIgnoreCase) ||
                                           npcMeta.Contains("TreeOfSouls", StringComparison.OrdinalIgnoreCase) ||
                                           npcName.Contains("Tree of Souls", StringComparison.OrdinalIgnoreCase);

                        // If the NPC has no floating quest icon, 1 interaction is enough! Blacklist to resume exploring immediately.
                        // Never permanently blacklist unactivated KeyPedestal / quest mechanisms on 1st click.
                        if (!isQuestMech && (!inZoneNpc.HasNpcFloatingIcon || tries >= 2))
                        {
                            _blacklistedIds.Add(inZoneNpc.Id);
                            Log.InfoFormat("[LootAndInteractTask] In-zone NPC '{0}' interacted (no remaining quest marker). Blacklisted for this zone visit.", inZoneNpc.Name);
                        }

                        Log.InfoFormat("[LootAndInteractTask] Interacting with in-zone NPC '{0}' ({1}) at dist={2:F1} (HasFloatingIcon={3}, tries={4}).",
                            inZoneNpc.Name, inZoneNpc.Metadata, inZoneNpc.Distance, inZoneNpc.HasNpcFloatingIcon, tries);
                        await Coroutines.InteractWith(inZoneNpc, false);
                        await Coroutine.Sleep(350);

                        if (isQuestMech && LokiPoe.IsInGame && LokiPoe.Me != null)
                        {
                            bool done = !inZoneNpc.IsValid || !inZoneNpc.IsTargetable || IsStateMachineActivated(inZoneNpc);
                            if (done)
                            {
                                _blacklistedIds.Add(inZoneNpc.Id);
                                _permanentlyActivatedCheckpoints.Add(inZoneNpc.Id);
                            }
                            else if (tries >= 2)
                            {
                                _tempUnreachableUntilMs[inZoneNpc.Id] = _reachabilityEpochSw.ElapsedMilliseconds + 45000;
                                _attemptCounts.Remove(inZoneNpc.Id);
                            }
                        }
                        return true;
                    }
                    else if (inZoneNpc.HasNpcFloatingIcon)
                    {
                        // While waiting on throttled quest NPC, yield so we do not run away into the wild
                        return true;
                    }
                }

                // 3b. If FarrowEncounterMarker / Expedition2EncounterQuest is nearby and we haven't approached it yet to spawn/reveal Farrow, walk right up to it!
                var farrowMarker = deliriumFogSprint
                    ? null
                    : LokiPoe.ObjectManager.Objects
                    .Where(o => o != null && o.IsValid && !_blacklistedIds.Contains(o.Id) &&
                                o.Distance <= 250f && IsLeagueEncounterMarker(o))
                    .OrderBy(o => o.Distance)
                    .FirstOrDefault();

                if (farrowMarker != null)
                {
                    if (farrowMarker.Distance > 18f)
                    {
                        Log.InfoFormat("[LootAndInteractTask] Approaching league/quest encounter marker '{0}' at {1} (dist={2:F1}) to reveal NPC...",
                            farrowMarker.Name, farrowMarker.Position, farrowMarker.Distance);
                        var approach = await TryMoveTowardInteractableAsync(
                            farrowMarker.Id,
                            farrowMarker.Name,
                            farrowMarker.Position,
                            farrowMarker.Distance,
                            "EncounterMarker",
                            permanentZoneBlacklist: true);
                        return approach != ApproachStatus.UnreachableOrStalled;
                    }

                    _blacklistedIds.Add(farrowMarker.Id);
                    if (farrowMarker.IsTargetable)
                    {
                        Log.InfoFormat("[LootAndInteractTask] Interacting with encounter marker '{0}'.", farrowMarker.Name);
                        await Coroutines.InteractWith(farrowMarker, false);
                        await Coroutine.Sleep(250);
                    }
                    return true;
                }

                // 3b-bis. Activate Fracturing Mirrors / Shards along the forward Delirium Boss Rush path (spawns Delirium waves / pauses fog / enables Grand Mirrors)
                if (deliriumFogSprint)
                {
                    Vector2i mirrorOrigin = AtlasProgressionService.GetTimedDeliriumMirrorOrigin(currentHash);
                    var fracturingMirror = LokiPoe.ObjectManager.Objects
                        .Where(o => o != null && o.IsValid && !_activatedFracturingMirrorIds.Contains(o.Id) &&
                                    !_blacklistedIds.Contains(o.Id) && !IsTemporarilyUnreachable(o.Id) &&
                                    IsFracturingMirrorOnPath(myPosForInteract, o.Position, mirrorOrigin, o.Distance) &&
                                    IsFracturingMirrorOrShard(o) &&
                                    !IsStateMachineActivated(o))
                        .OrderBy(o => o.Distance)
                        .FirstOrDefault();
                    if (fracturingMirror != null)
                    {
                        if (fracturingMirror.Distance > 12f)
                        {
                            var approachFm = await TryMoveTowardInteractableAsync(
                                fracturingMirror.Id,
                                fracturingMirror.Name ?? "Fracturing Mirror",
                                fracturingMirror.Position,
                                fracturingMirror.Distance,
                                "FracturingMirror",
                                permanentZoneBlacklist: false);
                            return approachFm != ApproachStatus.UnreachableOrStalled;
                        }

                        _activatedFracturingMirrorIds.Add(fracturingMirror.Id);
                        if (fracturingMirror.IsTargetable)
                        {
                            Log.InfoFormat("[LootAndInteractTask] Activating Fracturing Mirror/Shard '{0}' ({1}) along Delirium Boss Rush path...",
                                fracturingMirror.Name, fracturingMirror.Metadata);
                            await Coroutines.InteractWith(fracturingMirror, false);
                            await Coroutine.Sleep(150);
                        }
                        else
                        {
                            Log.InfoFormat("[LootAndInteractTask] Triggered Fracturing Mirror/Shard '{0}' ({1}) by proximity along Delirium Boss Rush path.",
                                fracturingMirror.Name, fracturingMirror.Metadata);
                        }
                        return true;
                    }
                }

                // 3c. Campaign & League Ritual Altars (RitualRuneObject / CanopyRitualAltar) — skipped outside Freythorn (G1_12) during campaign speedruns and deferred during Delirium boss rush
                var ritualAltar = (allowRitualHere && !activeRitualEncounter && !deliriumFogSprint)
                    ? LokiPoe.ObjectManager.Objects
                        .Where(o => o != null && o.IsValid && o.IsTargetable &&
                                    !(o is Monster) &&
                                    !o.Metadata.Contains("Daemon", StringComparison.OrdinalIgnoreCase) &&
                                    !(_blacklistedIds.Contains(o.Id) &&
                                  !((o.Metadata ?? string.Empty).Contains("AtlasPointDoodad", StringComparison.OrdinalIgnoreCase) ||
                                    (o.Name ?? string.Empty).Contains("Precursor Relay", StringComparison.OrdinalIgnoreCase))) &&
                                !_exhaustedRelayIds.Contains(o.Id) &&
                                    !IsTemporarilyUnreachable(o.Id) &&
                                    o.Components.StateMachineComponent != null &&
                                    (o.Metadata.Contains("RitualRuneInteractable", StringComparison.OrdinalIgnoreCase) ||
                                     o.Metadata.Contains("RitualRuneObject", StringComparison.OrdinalIgnoreCase) ||
                                     o.Metadata.Contains("CanopyRitualAltar", StringComparison.OrdinalIgnoreCase) ||
                                     o.Name.Equals("Ritual Altar", StringComparison.OrdinalIgnoreCase)))
                        .OrderBy(o => o.Distance)
                        .FirstOrDefault()
                    : null;

                if (ritualAltar != null)
                {
                    bool isCleansed = false;
                    var sm = ritualAltar.Components.StateMachineComponent;
                    if (sm != null && sm.StageStates != null)
                    {
                        // In PoE2 Rituals:
                        // current_state = 0: uncleansed / preliminary guardians
                        // current_state = 1: guardians cleared, altar ready to INTERACT / activate wave!
                        // current_state = 2: ritual wave actively spawning & fighting!
                        // current_state = 3: wave defeated / encounter completed!
                        var curState = sm.StageStates.FirstOrDefault(st => st.Name.Equals("current_state", StringComparison.OrdinalIgnoreCase));
                        if (curState != null && (curState.Value == 2 || curState.Value == 3))
                            isCleansed = true;
                    }

                    if (isCleansed)
                    {
                        MarkObjectBlacklisted(ritualAltar.Id, ritualAltar.Position);
                    }
                    else if (ritualAltar.Distance <= 140f)
                    {
                        // 1. If guardian monsters are active near the altar (55f matches PoE2 Ritual circle), yield so CombatTask clears/sacrifices them first!
                        bool hasGuardians = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                            .Any(m => m != null && m.IsValid && m.IsAliveHostile && m.Position.Distance(ritualAltar.Position) <= 55f &&
                                      !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m) && !ForbiddenRitesRoutine.IsDamageImmune(m));

                        if (hasGuardians)
                        {
                            return false; // Let CombatTask engage the guardians
                        }

                        // Wait for Energy Shield to recover (>= 55%) before spawning a Ritual wave
                        if (isHybridOrCi && LokiPoe.Me.EnergyShieldPercent < 55f && LokiPoe.Me.EnergyShieldMax > 0)
                        {
                            await Coroutine.Sleep(200);
                            return true;
                        }

                        // 2. Approach the altar close enough for interaction (<= 14f)
                        if (ritualAltar.Distance > 14f)
                        {
                            var approach = await TryMoveTowardInteractableAsync(
                                ritualAltar.Id,
                                ritualAltar.Name,
                                ritualAltar.Position,
                                ritualAltar.Distance,
                                "RitualAltar",
                                permanentZoneBlacklist: false);
                            return approach != ApproachStatus.UnreachableOrStalled;
                        }

                        // 3. In range (<= 14f) and guardians dead: CLICK THE ALTAR to start the Ritual!
                        _attemptCounts.TryGetValue(ritualAltar.Id, out int tries);
                        if (tries >= 8)
                        {
                            MarkObjectBlacklisted(ritualAltar.Id, ritualAltar.Position);
                            return true;
                        }

                        Log.InfoFormat("[LootAndInteractTask] Interacting with Ritual Altar at {0} (dist={1:F1}, attempt={2}/8) to start Ritual encounter!",
                            ritualAltar.Position, ritualAltar.Distance, tries + 1);

                        LokiPoe.ProcessHookManager.ClearAllKeyStates();
                        await Coroutines.FinishCurrentAction(true);
                        await Coroutine.Sleep(60);

                        // High-precision 3D screen click: use SetMousePosition (screen space)
                        try
                        {
                            var rc = ritualAltar.Components.RenderComponent;
                            float targetX, targetY, targetZ;
                            if (rc != null && rc.InteractCenterWorld != Vector3.Zero)
                            {
                                targetX = rc.InteractCenterWorld.X;
                                targetY = rc.InteractCenterWorld.Y;
                                targetZ = rc.InteractCenterWorld.Z + 60f; // Aim at the antler crown above the altar table
                            }
                            else
                            {
                                targetX = ritualAltar.Position.X * 10.869565f;
                                targetY = ritualAltar.Position.Y * 10.869565f;
                                targetZ = LokiPoe.ClientFunctions.GetHeightAt(ritualAltar.Position.X, ritualAltar.Position.Y) + 50f;
                            }

                            LokiPoe.ClientFunctions.WorldToScreen(targetX, targetY, targetZ, out int sx, out int sy);
                            if (sx > 0 && sy > 0)
                            {
                                (sx, sy) = global::ForbiddenRitesBot.Humanizer.NormalizeWorldToScreenForClient(sx, sy, coordinateIsViewportRelative: false);
                                Log.InfoFormat("[LootAndInteractTask] Clicking Ritual Altar at screen ({0}, {1})...", sx, sy);
                                MouseManager.SetMousePosition(new Vector2i(sx, sy), false);
                                await Coroutine.Sleep(50);
                                MouseManager.ClickLMB(sx, sy);
                                await Coroutine.Sleep(150);
                            }
                            else
                            {
                                // Fallback to world position if offscreen projection
                                MouseManager.SetMousePos("RitualAltarWorld", ritualAltar.Position, false);
                                await Coroutine.Sleep(50);
                                var m = MouseManager.GetMousePosition();
                                MouseManager.ClickLMB(m.X, m.Y);
                                await Coroutine.Sleep(150);
                            }
                        }
                        catch (Exception ex)
                        {
                            Log.DebugFormat("[LootAndInteractTask] Ritual direct click jitter: {0}", ex.Message);
                        }

                        bool ritualStarted = false;
                        for (int poll = 0; poll < 6; poll++)
                        {
                            if (LokiPoe.InGameState.RitualFavorsUi.IsOpened)
                            {
                                Log.InfoFormat("[LootAndInteractTask] Clicking Ritual Altar @ {0} opened RitualFavorsUi — marking altar completed for this area.", ritualAltar.Position);
                                MarkObjectBlacklisted(ritualAltar.Id, ritualAltar.Position);
                                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.RitualFavorsUi.IsOpened, 250, 1, "LootAndInteractTask.CompletedRitualAltar");
                                return true;
                            }
                            if (LokiPoe.InstanceInfo.Ritual.IsRitualActive || IsStateMachineActivated(ritualAltar))
                            {
                                ritualStarted = true;
                                break;
                            }
                            await Coroutine.Sleep(50);
                        }
                        if (!ritualStarted)
                        {
                            _attemptCounts[ritualAltar.Id] = tries + 1;
                            if (tries + 1 >= 8)
                                MarkObjectBlacklisted(ritualAltar.Id, ritualAltar.Position);
                        }
                        else if (!LokiPoe.InstanceInfo.Ritual.IsRitualActive)
                        {
                            // Altar was already activated without starting a live Ritual circle — blacklist so we never loop attempt=1/8.
                            _attemptCounts[ritualAltar.Id] = tries + 1;
                            if (tries + 1 >= 2)
                                MarkObjectBlacklisted(ritualAltar.Id, ritualAltar.Position);
                        }
                        else
                        {
                            _attemptCounts.Remove(ritualAltar.Id);
                        }
                        return true;
                    }
                }

                // 3d. Proactively seek and activate unactivated zone Waypoints within perception range (<= 250f)
                string curWpAreaId = LokiPoe.CurrentWorldArea?.Id ?? string.Empty;
                bool isFieldZone = LokiPoe.CurrentWorldArea != null && !LokiPoe.CurrentWorldArea.IsTown && !LokiPoe.CurrentWorldArea.IsHideoutArea;
                bool wpUnlockedHere = !string.IsNullOrEmpty(curWpAreaId) &&
                                      LokiPoe.InstanceInfo.AvailableWaypoints != null &&
                                      LokiPoe.InstanceInfo.AvailableWaypoints.ContainsKey(curWpAreaId);

                if (isFieldZone && !wpUnlockedHere)
                {
                    var zoneWp = LokiPoe.ObjectManager.Objects
                        .Where(o => o != null && o.IsValid && o.IsTargetable &&
                                    !(_blacklistedIds.Contains(o.Id) &&
                                  !((o.Metadata ?? string.Empty).Contains("AtlasPointDoodad", StringComparison.OrdinalIgnoreCase) ||
                                    (o.Name ?? string.Empty).Contains("Precursor Relay", StringComparison.OrdinalIgnoreCase))) &&
                                !_exhaustedRelayIds.Contains(o.Id) &&
                                    !IsTemporarilyUnreachable(o.Id) &&
                                    o.Distance <= 250f &&
                                    (((o.Metadata ?? string.Empty).Contains("Waypoint", StringComparison.OrdinalIgnoreCase)) ||
                                     ((o.Name ?? string.Empty).Contains("Waypoint", StringComparison.OrdinalIgnoreCase))))
                        .OrderBy(o => o.Distance)
                        .FirstOrDefault();

                    if (zoneWp != null)
                    {
                        if (zoneWp.Distance > 17f)
                        {
                            Log.InfoFormat("[LootAndInteractTask] Seeking unactivated Waypoint '{0}' at {1} (dist={2:F1})...",
                                zoneWp.Name, zoneWp.Position, zoneWp.Distance);
                            var approach = await TryMoveTowardInteractableAsync(
                                zoneWp.Id,
                                zoneWp.Name,
                                zoneWp.Position,
                                zoneWp.Distance,
                                "ZoneWp",
                                permanentZoneBlacklist: false);
                            return approach != ApproachStatus.UnreachableOrStalled;
                        }

                        _attemptCounts.TryGetValue(zoneWp.Id, out int wpTries);
                        _attemptCounts[zoneWp.Id] = wpTries + 1;
                        Log.InfoFormat("[LootAndInteractTask] Activating Waypoint '{0}' (attempt {1}/3)...", zoneWp.Name, wpTries + 1);
                        await Coroutines.InteractWith(zoneWp, false);
                        await Coroutine.Sleep(600);

                        bool nowUnlocked = LokiPoe.InstanceInfo.AvailableWaypoints != null &&
                                           LokiPoe.InstanceInfo.AvailableWaypoints.ContainsKey(curWpAreaId);
                        if (nowUnlocked || wpTries + 1 >= 3)
                        {
                            MarkObjectBlacklisted(zoneWp.Id, zoneWp.Position);
                            _permanentlyActivatedCheckpoints.Add(zoneWp.Id);
                        }

                        if (LokiPoe.InGameState.WorldUi.IsOpened)
                        {
                            string curArea = LokiPoe.CurrentWorldArea?.Name ?? "";
                            if (curArea.Contains("Grim Tangle", StringComparison.OrdinalIgnoreCase))
                            {
                                return true;
                            }
                            Log.Info("[LootAndInteractTask] Waypoint activated. Closing WorldUi to resume exploration.");
                            await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.WorldUi.IsOpened, 200, 1, "LootAndInteractTask.ZoneWpWorldUi");
                        }
                        return true;
                    }
                }

                string curAreaWpId = LokiPoe.CurrentWorldArea?.Id ?? string.Empty;
                bool curAreaWpUnlocked = !string.IsNullOrEmpty(curAreaWpId) &&
                    LokiPoe.InstanceInfo.AvailableWaypoints?.ContainsKey(curAreaWpId) == true;

                // Walk-through proximity triggers: PoE2 Mirror of Delirium ('Metadata/Terrain/Gallows/Leagues/Delirium/Objects/DeliriumInitiator',
                // IsAflictionInitiator == false, IsTargetable == false, StateMachine 'interacted=0') and Breach Hand (IsBreach, IsTargetable == false)
                // must be walked straight through (<= 5f) until 'interacted=1' / activated!
                if (!wispTetherActive)
                {
                    if (!deliriumFogSprint)
                    {
                        try
                        {
                            if (!_breachSkillActivateSw.IsRunning || _breachSkillActivateSw.ElapsedMilliseconds >= 1000)
                            {
                                var readySkill = LokiPoe.ObjectManager.GetObjectsByType<BreachSkillObject>()
                                    .Where(s => s != null && s.IsValid && s.Distance <= 120f)
                                    .FirstOrDefault(s =>
                                    {
                                        var sm = s.Components?.StateMachineComponent?.StageStates;
                                        if (sm == null) return false;
                                        var readySt = sm.FirstOrDefault(st => st != null && st.Name.Equals("ready", StringComparison.OrdinalIgnoreCase));
                                        var actSt = sm.FirstOrDefault(st => st != null && st.Name.Equals("activated", StringComparison.OrdinalIgnoreCase));
                                        return (readySt != null && readySt.Value >= 1) && (actSt == null || actSt.Value == 0);
                                    });
                                if (readySkill != null)
                                {
                                    _breachSkillActivateSw.Restart();
                                    string title = string.Empty;
                                    try { title = readySkill.ActionTitle ?? string.Empty; } catch { }
                                    Log.InfoFormat("[BreachTracker] Activating BreachSkillObject '{0}' (Id={1}, dist={2:F0}f)...",
                                        title, readySkill.Id, readySkill.Distance);
                                    readySkill.Activate();
                                    await Coroutine.Sleep(150);
                                    return true;
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            Log.DebugFormat("[BreachTracker] BreachSkillObject scan/activate warning: {0}", ex.Message);
                        }
                    }

                    var walkThroughObj = LokiPoe.ObjectManager.Objects
                        .Where(o => o != null && o.IsValid && !_blacklistedIds.Contains(o.Id) && !IsTemporarilyUnreachable(o.Id) &&
                                    o.Distance <= 165f &&
                                    ((IsDeliriumMirrorInitiator(o) && !IsDeliriumMirrorInteracted(o)) ||
                                     (!deliriumFogSprint && IsBrequelInitiator(o) && !IsBrequelInteracted(o)) ||
                                     (!deliriumFogSprint && o.IsBreach && !o.IsTargetable && !IsStateMachineActivated(o))))
                        .OrderBy(o => IsDeliriumMirrorInitiator(o) ? 0 : 1)
                        .ThenBy(o => o.Distance)
                        .FirstOrDefault();

                    if (walkThroughObj != null)
                    {
                        if (walkThroughObj.Distance > 5f)
                        {
                            Vector2i wtDest = ExilePather.IsWalkable(walkThroughObj.Position)
                                ? walkThroughObj.Position
                                : ExilePather.FastWalkablePositionFor(walkThroughObj.Position, 16, true);
                            if (wtDest == Vector2i.Zero) wtDest = walkThroughObj.Position;
                            var wtApproach = await TryMoveTowardInteractableAsync(
                                walkThroughObj.Id,
                                walkThroughObj.Name ?? "DeliriumOrBreachInitiator",
                                wtDest,
                                walkThroughObj.Distance,
                                "WalkThroughLeaguePoi",
                                permanentZoneBlacklist: false,
                                stallTimeoutMs: 4500);
                            if (wtApproach != ApproachStatus.UnreachableOrStalled)
                                return true;
                        }
                        else
                        {
                            // Step directly across center of DeliriumInitiator / Breach so server triggers 'interacted=1'
                            if (IsDeliriumMirrorInitiator(walkThroughObj))
                            {
                                AtlasProgressionService.MarkTimedDeliriumMirrorActivated(currentHash, walkThroughObj.Position);
                            }
                            else if ((IsBrequelInitiator(walkThroughObj) || walkThroughObj.IsBreach) &&
                                     walkThroughObj.Position != Vector2i.Zero)
                            {
                                NotifyBreachActivated(currentHash, walkThroughObj.Position);
                            }
                            else if (walkThroughObj.Position != Vector2i.Zero &&
                                     (((walkThroughObj.Metadata ?? string.Empty).Contains("AbyssCrack", StringComparison.OrdinalIgnoreCase)) ||
                                      IsRealAbyssNodeMetadata(walkThroughObj.Metadata)))
                            {
                                NotifyAbyssActivated(currentHash, walkThroughObj.Position);
                            }
                            PlayerMoverManager.Current?.MoveTowards(walkThroughObj.Position);
                            Log.InfoFormat("[LootAndInteractTask] Stepping through proximity mechanic '{0}' ({1}) at dist={2:F1}.",
                                walkThroughObj.Name, walkThroughObj.Metadata, walkThroughObj.Distance);
                            await Coroutine.Sleep(300);
                            if (!walkThroughObj.IsValid ||
                                (IsDeliriumMirrorInitiator(walkThroughObj)
                                    ? IsDeliriumMirrorInteracted(walkThroughObj)
                                    : (IsBrequelInitiator(walkThroughObj)
                                        ? IsBrequelInteracted(walkThroughObj)
                                        : IsStateMachineActivated(walkThroughObj))))
                            {
                                _blacklistedIds.Add(walkThroughObj.Id);
                            }
                            else
                            {
                                int wtTries = _attemptCounts.TryGetValue(walkThroughObj.Id, out int wtc) ? wtc + 1 : 1;
                                _attemptCounts[walkThroughObj.Id] = wtTries;
                                if (wtTries >= 5)
                                    _blacklistedIds.Add(walkThroughObj.Id);
                            }
                            return true;
                        }
                    }
                }

                var interactiveObj = LokiPoe.ObjectManager.Objects
                    .Where(o => o != null && o.IsValid && o.IsTargetable &&
                                !(o is Chest ch && ch.IsOpened) &&
                                !(_blacklistedIds.Contains(o.Id) &&
                                  !((o.Metadata ?? string.Empty).Contains("AtlasPointDoodad", StringComparison.OrdinalIgnoreCase) ||
                                    (o.Name ?? string.Empty).Contains("Precursor Relay", StringComparison.OrdinalIgnoreCase))) &&
                                !_exhaustedRelayIds.Contains(o.Id) &&
                                !IsTemporarilyUnreachable(o.Id) &&
                                !BlockedDoorTracker.Contains(o.Id) &&
                                !_permanentlyActivatedCheckpoints.Contains(o.Id) &&
                                !(curAreaWpUnlocked &&
                                  ((o.Metadata ?? string.Empty).Contains("Waypoint", StringComparison.OrdinalIgnoreCase) ||
                                   (o.Name ?? string.Empty).Contains("Waypoint", StringComparison.OrdinalIgnoreCase))) &&
                                !((o.Metadata ?? string.Empty).Contains("ExpeditionDetonator", StringComparison.OrdinalIgnoreCase) ||
                                  ((o.Metadata ?? string.Empty).Contains("Expedition", StringComparison.OrdinalIgnoreCase) &&
                                   (o.Metadata ?? string.Empty).Contains("Detonator", StringComparison.OrdinalIgnoreCase))) &&
                                !(LokiPoe.CurrentWorldArea?.IsMap == true &&
                                  ZoneExplorerTask.IsCheckpointObject(o) &&
                                  ZoneExplorerTask.IsCheckpointActivated(o)) &&
                                !(IsRuneshapeTargetObject(o) &&
                                  (ExpeditionRuneshapeTask.IsRemnantCompletedOrBlacklisted(o.Id, o.Position) ||
                                   ExpeditionRuneshapeTask.IsRuneshapeBlockedByExpedition(o.Position, out _))) &&
                                (o.Distance <= 35f ||
                                 (o.Distance <= 250f &&
                                  ((o.Metadata ?? string.Empty).Contains("AtlasPointDoodad", StringComparison.OrdinalIgnoreCase) ||
                                   (o.Name ?? string.Empty).Contains("Precursor Relay", StringComparison.OrdinalIgnoreCase) ||
                                   (o.Metadata ?? string.Empty).Contains("BossLeaguePrecursorBeacon", StringComparison.OrdinalIgnoreCase) ||
                                   (o.Name ?? string.Empty).Contains("Precursor Beacon", StringComparison.OrdinalIgnoreCase))) ||
                                 (o.Distance <= 135f &&
                                  (IsEssenceMonolithObject(o) ||
                                   o.IsBreach ||
                                   o.IsAflictionInitiator ||
                                   IsHighPriorityCampaignQuestMechanism(o) ||
                                   ((LokiPoe.CurrentWorldArea?.IsMap != true || (o.Distance <= 85f && !ZoneExplorerTask.IsCheckpointActivated(o))) &&
                                    ((o.Metadata ?? string.Empty).Contains("Checkpoint", StringComparison.OrdinalIgnoreCase) ||
                                     (o.Name ?? string.Empty).Equals("Checkpoint", StringComparison.OrdinalIgnoreCase))) ||
                                   (o.Metadata ?? string.Empty).Contains("FlaskRefillWell", StringComparison.OrdinalIgnoreCase) ||
                                   (o.Name ?? string.Empty).Equals("Well", StringComparison.OrdinalIgnoreCase) ||
                                   o is AbyssWellOfSouls ||
                                   (o.Metadata ?? string.Empty).Contains("WellOfSouls", StringComparison.OrdinalIgnoreCase) ||
                                   (o.Name ?? string.Empty).Contains("Well of Souls", StringComparison.OrdinalIgnoreCase) ||
                                   (o.Metadata ?? string.Empty).Contains("QuestChests", StringComparison.OrdinalIgnoreCase) ||
                                   (o.Metadata ?? string.Empty).Contains("Expedition2", StringComparison.OrdinalIgnoreCase) ||
                                   (o.Name ?? string.Empty).Contains("Expedition2", StringComparison.OrdinalIgnoreCase) ||
                                   (o.Metadata ?? string.Empty).Contains("RuneEncounter", StringComparison.OrdinalIgnoreCase) ||
                                   ((o.Metadata ?? string.Empty).Contains("StoneCircle/Objects/RuneRock", StringComparison.OrdinalIgnoreCase) &&
                                    !(o.Metadata ?? string.Empty).Contains("Controller", StringComparison.OrdinalIgnoreCase)) ||
                                   IsRealAbyssNodeMetadata(o.Metadata) ||
                                   IsGenericLever(o.Name, o.Metadata) ||
                                   (o.Metadata ?? string.Empty).Contains("PrisonLever", StringComparison.OrdinalIgnoreCase) ||
                                   (o.Metadata ?? string.Empty).Contains("CryptSecretDoorSwitch", StringComparison.OrdinalIgnoreCase) ||
                                   (o.Name ?? string.Empty).Contains("Karui Beacon", StringComparison.OrdinalIgnoreCase) ||
                                   (o.Metadata ?? string.Empty).Contains("KaruiBeacon", StringComparison.OrdinalIgnoreCase) ||
                                   (o.Name ?? string.Empty).Contains("Temporal Tether", StringComparison.OrdinalIgnoreCase) ||
                                   (o.Metadata ?? string.Empty).Contains("TemporalTether", StringComparison.OrdinalIgnoreCase) ||
                                   (o.Name ?? string.Empty).Contains("Hengestone", StringComparison.OrdinalIgnoreCase) ||
                                   (o.Metadata ?? string.Empty).Contains("Hengestone", StringComparison.OrdinalIgnoreCase) ||
                                   (o.Name ?? string.Empty).Contains("Sacred Bloom", StringComparison.OrdinalIgnoreCase) ||
                                   (o.Metadata ?? string.Empty).Contains("SacredBloom", StringComparison.OrdinalIgnoreCase) ||
                                   (o.Name ?? string.Empty).Contains("Altar", StringComparison.OrdinalIgnoreCase) ||
                                   (o.Name ?? string.Empty).Contains("Bell", StringComparison.OrdinalIgnoreCase) ||
                                   (o.Name ?? string.Empty).Contains("Una's Lute", StringComparison.OrdinalIgnoreCase) ||
                                   (o.Name ?? string.Empty).Contains("Renly's Tools", StringComparison.OrdinalIgnoreCase) ||
                                   (o.Name ?? string.Empty).Contains("Blacksmith's Chest", StringComparison.OrdinalIgnoreCase)))) &&
                                IsPriorityInteractiveWorldObject(o) && !IsStateMachineActivated(o) &&
                                (!deliriumFogSprint || IsWhitelistedInDeliriumFogSprint(o.Name, o.Metadata)))
                    .OrderBy(o => o is Monster ? 1 : 0)
                    .ThenBy(o => o.Distance)
                    .FirstOrDefault();

                if (interactiveObj != null)
                {
                    bool isExpedition = IsRuneshapeTargetObject(interactiveObj);
                    if (isExpedition &&
                        (ExpeditionRuneshapeTask.IsRemnantCompletedOrBlacklisted(interactiveObj.Id, interactiveObj.Position) ||
                         ExpeditionRuneshapeTask.IsRuneshapeBlockedByExpedition(interactiveObj.Position, out _)))
                    {
                        Log.DebugFormat("[LootAndInteractTask] Runeshape '{0}' ({1}) @ {2} is locked by nearby Classic Expedition; yielding.",
                            interactiveObj.Name, interactiveObj.Metadata, interactiveObj.Position);
                        return false;
                    }

                    string objMeta = interactiveObj.Metadata ?? string.Empty;
                    string objName = interactiveObj.Name ?? string.Empty;
                    bool isWellOfSouls = interactiveObj is AbyssWellOfSouls ||
                                         objMeta.Contains("WellOfSouls", StringComparison.OrdinalIgnoreCase) ||
                                         objName.Contains("Well of Souls", StringComparison.OrdinalIgnoreCase);
                    bool isLargeCrystalOrTotem = IsEssenceMonolithObject(interactiveObj) ||
                                                 isWellOfSouls ||
                                                 objMeta.Contains("Expedition2", StringComparison.OrdinalIgnoreCase) ||
                                                 objMeta.Contains("RuneEncounter", StringComparison.OrdinalIgnoreCase);
                    float maxInteractDist = isLargeCrystalOrTotem ? 28f : 18f;

                    if (interactiveObj.Distance > maxInteractDist)
                    {
                        Vector2i moveDest = ExilePather.IsWalkable(interactiveObj.Position)
                            ? interactiveObj.Position
                            : ExilePather.FastWalkablePositionFor(interactiveObj.Position, 25, true);
                        if (moveDest == Vector2i.Zero) moveDest = interactiveObj.Position;
                        bool isBreachPriority = interactiveObj.IsBreach || IsBrequelInitiator(interactiveObj);
                        var approach = await TryMoveTowardInteractableAsync(
                            interactiveObj.Id,
                            interactiveObj.Name,
                            moveDest,
                            interactiveObj.Distance,
                            "PriorityObject",
                            permanentZoneBlacklist: false,
                            maxMoveFails: isBreachPriority ? 6 : 3,
                            stallTimeoutMs: isBreachPriority ? 6500 : 4500,
                            forceDirectWhenClose: isBreachPriority,
                            objectMetadata: objMeta);
                        return approach != ApproachStatus.UnreachableOrStalled;
                    }

                    if (interactiveObj.Name.Contains("Waypoint", StringComparison.OrdinalIgnoreCase))
                    {
                        MarkObjectBlacklisted(interactiveObj.Id, interactiveObj.Position);
                        _permanentlyActivatedCheckpoints.Add(interactiveObj.Id);
                        Log.InfoFormat("[LootAndInteractTask] Activating Waypoint '{0}'.", interactiveObj.Name);
                        await Coroutines.InteractWith(interactiveObj, false);
                        await Coroutine.Sleep(600);

                        if (LokiPoe.InGameState.WorldUi.IsOpened)
                        {
                            string curArea = LokiPoe.CurrentWorldArea?.Name ?? "";
                            if (curArea.Contains("Grim Tangle", StringComparison.OrdinalIgnoreCase))
                            {
                                return true; // Let WorldUi handler execute fast travel
                            }

                            Log.Info("[LootAndInteractTask] Waypoint activated. Closing WorldUi to resume exploration.");
                            await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.WorldUi.IsOpened, 200, 1, "LootAndInteractTask.InteractiveWpWorldUi");
                        }
                        return true;
                    }

                    if (isExpedition &&
                        (ExpeditionRuneshapeTask.IsRemnantCompletedOrBlacklisted(interactiveObj.Id, interactiveObj.Position) ||
                         ExpeditionRuneshapeTask.IsRuneshapeBlockedByExpedition(interactiveObj.Position, out _)))
                    {
                        Log.DebugFormat("[LootAndInteractTask] Skipping Runeshape click on '{0}' ({1}) @ {2} — Classic Expedition Phase 1 must complete first.",
                            interactiveObj.Name, interactiveObj.Metadata, interactiveObj.Position);
                        return false;
                    }
                    bool isImprisonedEssence = IsEssenceMonolithObject(interactiveObj);
                    bool isQuestMechanism = IsHighPriorityCampaignQuestMechanism(interactiveObj);

                    if (!isExpedition && !isImprisonedEssence && !isQuestMechanism && !isWellOfSouls)
                    {
                        // Post-interact verification below handles blacklisting and Checkpoint registration after InteractWith().
                    }
                    else if (isWellOfSouls)
                    {
                        int wTries = _attemptCounts.TryGetValue(interactiveObj.Id, out int wc) ? wc + 1 : 1;
                        _attemptCounts[interactiveObj.Id] = wTries;
                        if (wTries >= 4)
                            MarkObjectBlacklisted(interactiveObj.Id, interactiveObj.Position);
                    }
                    else if (isQuestMechanism)
                    {
                        int qTries = _attemptCounts.TryGetValue(interactiveObj.Id, out int qc) ? qc + 1 : 1;
                        _attemptCounts[interactiveObj.Id] = qTries;
                    }
                    else if (isImprisonedEssence)
                    {
                        bool essenceLowDefense = isHybridOrCi
                            ? (LokiPoe.Me.EnergyShieldPercent < 35f || (LokiPoe.Me.HealthPercent < 45f && LokiPoe.Me.EnergyShieldPercent < 55f))
                            : LokiPoe.Me.HealthPercent < 60f;
                        bool dangerNearby = essenceLowDefense ||
                            LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                                .Any(m => m != null && m.IsValid && m.IsAliveHostile && m.IsTargetable && !m.IsHidden &&
                                          !m.IsImprisoned && !m.CannotDie && !ForbiddenRitesRoutine.IsDamageImmune(m) &&
                                          m.Distance <= 35f && !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m));
                        if (dangerNearby)
                            return false; // Yield to CombatTask before cracking Essence

                        if (interactiveObj is Monolith monolith && !_vaalAttemptedMonolithIds.Contains(monolith.Id))
                        {
                            _vaalAttemptedMonolithIds.Add(monolith.Id);
                            try
                            {
                                var invItems = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items;
                                int vaalCount = invItems?.Where(i => i != null && i.IsValid && string.Equals(i.Name, "Vaal Orb", StringComparison.OrdinalIgnoreCase)).Sum(i => i.StackCount) ?? 0;
                                bool offersVaal = vaalCount > 3 && (monolith.UpgradeOptions?.Any(o => o != null && string.Equals(o.Name, "Vaal Orb", StringComparison.OrdinalIgnoreCase)) ?? false);
                                if (offersVaal)
                                {
                                    bool vaalOk = monolith.Upgrade("Vaal Orb");
                                    Log.InfoFormat("[LootAndInteractTask] Corrupting Essence Monolith '{0}' with 'Vaal Orb' => {1}.",
                                        monolith.Name, vaalOk);
                                    if (vaalOk)
                                    {
                                        await Coroutine.Sleep(250);
                                        return true;
                                    }
                                }
                            }
                            catch { }
                        }

                        int clicks = _attemptCounts.TryGetValue(interactiveObj.Id, out int c) ? c + 1 : 1;
                        _attemptCounts[interactiveObj.Id] = clicks;
                        // PoE2 Essence Monoliths require 3-5 clicks to break the crystal and activate
                        if (clicks >= 8)
                            MarkObjectBlacklisted(interactiveObj.Id, interactiveObj.Position);

                        _lastCrackedEssencePos = interactiveObj.Position;
                        _lastCrackedEssenceHash = currentHash;
                        _lastEssenceHostileSeenMs = 0;
                        _activeEssenceSw.Restart();
                    }
                    else
                    {
                        // For Expedition encounters: only blacklist once the reward chest (stage 6) is clicked!
                        var sm = interactiveObj.Components.StateMachineComponent;
                        var actSt = sm?.StageStates?.FirstOrDefault(s => s != null && s.Name.Equals("activated", StringComparison.OrdinalIgnoreCase));
                        if (actSt != null && actSt.Value == 6)
                        {
                            Log.InfoFormat("[LootAndInteractTask] Claiming Expedition reward chest! Marking totem complete.");
                            MarkObjectBlacklisted(interactiveObj.Id, interactiveObj.Position);
                            _permanentlyActivatedCheckpoints.Add(interactiveObj.Id);
                        }
                    }

                    Log.InfoFormat("[LootAndInteractTask] Interacting with priority world object '{0}' ({1}).",
                        interactiveObj.Name, interactiveObj.Metadata);
                    if (interactiveObj is AbyssWellOfSouls wellObj && wellObj.IsInterfaceVisible)
                    {
                        wellObj.OpenWellOfSouls();
                        await Coroutine.Sleep(350);
                        if (LokiPoe.InGameState.TheGenesisTreeUi.IsOpened)
                            await HandleWellOfSoulsUnveilingUiAsync();
                    }
                    else
                    {
                        uint preInteractHash = LokiPoe.LocalData.AreaHash;
                        bool isVaalHubTransition = (interactiveObj is AreaTransition || interactiveObj is Portal) &&
                                                   TryClassifyMechanic(interactiveObj, out string mechKind) &&
                                                   string.Equals(mechKind, "VaalTemple", StringComparison.OrdinalIgnoreCase);
                        bool isPrecursorRelay = (interactiveObj.Metadata ?? string.Empty).Contains("AtlasPointDoodad", StringComparison.OrdinalIgnoreCase) ||
                                                (interactiveObj.Name ?? string.Empty).Contains("Precursor Relay", StringComparison.OrdinalIgnoreCase);
                        if (isPrecursorRelay)
                            await Coroutines.FinishCurrentAction(true);
                        bool interactOk = await Coroutines.InteractWith(interactiveObj, false);
                        await Coroutine.Sleep(400);
                        if (isPrecursorRelay && interactiveObj.IsValid && !IsStateMachineActivated(interactiveObj))
                        {
                            try
                            {
                                var rc = interactiveObj.Components.RenderComponent;
                                if (rc != null && rc.InteractCenterWorld != Vector3.Zero)
                                {
                                    var baseVec = rc.InteractCenterWorld;
                                    var wpos = interactiveObj.WorldPosition;
                                    var probes = new[]
                                    {
                                        baseVec,
                                        new Vector3(baseVec.X, baseVec.Y, baseVec.Z - 40f),
                                        new Vector3(baseVec.X, baseVec.Y, baseVec.Z - 80f),
                                        new Vector3(baseVec.X, baseVec.Y, baseVec.Z - 120f),
                                        new Vector3(wpos.X, wpos.Y, baseVec.Z),
                                        new Vector3(wpos.X, wpos.Y, baseVec.Z - 40f),
                                    };
                                    int clickX = 0, clickY = 0;
                                    bool hoverMatched = false;
                                    foreach (var pt in probes)
                                    {
                                        LokiPoe.ClientFunctions.WorldToScreen(pt, out int sx, out int sy);
                                        if (sx <= 10 || sy <= 10) continue;
                                        (sx, sy) = global::ForbiddenRitesBot.Humanizer.NormalizeWorldToScreenForClient(sx, sy, coordinateIsViewportRelative: false);
                                        if (clickX == 0) { clickX = sx; clickY = sy; }
                                        MouseManager.SetMousePosition(new Vector2i(sx, sy), false);
                                        await Coroutine.Sleep(85);
                                        if (LokiPoe.InGameState.CurrentTarget?.Id == interactiveObj.Id)
                                        {
                                            clickX = sx;
                                            clickY = sy;
                                            hoverMatched = true;
                                            break;
                                        }
                                    }
                                    if (!hoverMatched && clickX > 10 && clickY > 10)
                                    {
                                        int[] dxOffsets = new[] { -24, 24, -48, 48 };
                                        foreach (int dx in dxOffsets)
                                        {
                                            var (probeX, probeY) = global::ForbiddenRitesBot.Humanizer.NormalizeWorldToScreenForClient(clickX + dx, clickY - 25, coordinateIsViewportRelative: false);
                                            MouseManager.SetMousePosition(new Vector2i(probeX, probeY), false);
                                            await Coroutine.Sleep(85);
                                            if (LokiPoe.InGameState.CurrentTarget?.Id == interactiveObj.Id)
                                            {
                                                clickX = probeX;
                                                clickY = probeY;
                                                hoverMatched = true;
                                                break;
                                            }
                                        }
                                    }
                                    Log.InfoFormat("[LootAndInteractTask] Precursor Relay (Id={0}) probe: HoverMatched={1} at ({2},{3}).",
                                        interactiveObj.Id, hoverMatched, clickX, clickY);
                                    if (clickX > 10 && clickY > 10)
                                    {
                                        MouseManager.SetMousePosition(new Vector2i(clickX, clickY), false);
                                        await Coroutine.Sleep(60);
                                        MouseManager.ClickLMB(clickX, clickY);
                                        await Coroutine.Sleep(350);
                                        if (interactiveObj.IsValid && !IsStateMachineActivated(interactiveObj))
                                        {
                                            MouseManager.ClickLMB(clickX, clickY);
                                            await Coroutine.Sleep(400);
                                        }
                                    }
                                }
                            }
                            catch { }
                        }
                        bool relayConfirmed = !isPrecursorRelay || !interactiveObj.IsValid || !interactiveObj.IsTargetable || IsStateMachineActivated(interactiveObj);
                        if (isPrecursorRelay && !relayConfirmed)
                        {
                            int prevTries = _attemptCounts.TryGetValue(interactiveObj.Id, out int curTries) ? curTries : 0;
                            int nextTries = prevTries + 1;
                            _attemptCounts[interactiveObj.Id] = nextTries;
                            if (nextTries >= 10)
                            {
                                Log.WarnFormat("[LootAndInteractTask] Precursor Relay (Id={0}) failed {1}x in this run; temporarily exhausting.", interactiveObj.Id, nextTries);
                                _exhaustedRelayIds.Add(interactiveObj.Id);
                            }
                            Log.WarnFormat("[LootAndInteractTask] Precursor Relay (Id={0}) still unactivated (attempt {1}); stepping to alternate angle to re-highlight.",
                                interactiveObj.Id, nextTries);
                            Vector2i[] offsets = new[] { new Vector2i(12, 0), new Vector2i(0, 12), new Vector2i(-12, 0), new Vector2i(0, -12) };
                            var stepOff = offsets[(nextTries - 1) % offsets.Length];
                            var stepPos = new Vector2i(interactiveObj.Position.X + stepOff.X, interactiveObj.Position.Y + stepOff.Y);
                            if (ExilePather.IsWalkable(stepPos) && PlayerMoverManager.Current != null)
                            {
                                PlayerMoverManager.Current.MoveTowards(stepPos);
                                await Coroutine.Sleep(250);
                            }
                        }
                        else if (isPrecursorRelay && relayConfirmed)
                        {
                            Log.InfoFormat("[LootAndInteractTask] Confirmed Precursor Relay (Id={0}) activated!", interactiveObj.Id);
                            MarkObjectBlacklisted(interactiveObj.Id, interactiveObj.Position);
                            _attemptCounts.Remove(interactiveObj.Id);
                        }
                        else if (!interactOk && interactiveObj.IsValid && !IsStateMachineActivated(interactiveObj))
                        {
                            int prevTries = _attemptCounts.TryGetValue(interactiveObj.Id, out int curTries) ? curTries : 0;
                            int nextTries = prevTries + 1;
                            _attemptCounts[interactiveObj.Id] = nextTries;
                            if (nextTries >= 10)
                            {
                                Log.WarnFormat("[LootAndInteractTask] Precursor Relay (Id={0}) failed {1}x in this run; temporarily exhausting.", interactiveObj.Id, nextTries);
                                _exhaustedRelayIds.Add(interactiveObj.Id);
                            }
                            if (nextTries >= 3)
                            {
                                Log.WarnFormat("[LootAndInteractTask] Priority world object '{0}' (Id={1}) failed InteractWith {2}x; blacklisting.",
                                    interactiveObj.Name, interactiveObj.Id, nextTries);
                                MarkObjectBlacklisted(interactiveObj.Id, interactiveObj.Position);
                            }
                        }
                        if (isVaalHubTransition && preInteractHash != 0)
                        {
                            for (int w = 0; w < 8; w++)
                            {
                                if (!LokiPoe.IsInGame || LokiPoe.StateManager.IsAreaLoadingStateActive || LokiPoe.LocalData.AreaHash != preInteractHash)
                                    break;
                                await Coroutine.Sleep(250);
                            }
                            if (!LokiPoe.IsInGame || LokiPoe.StateManager.IsAreaLoadingStateActive || LokiPoe.LocalData.AreaHash != preInteractHash)
                            {
                                VaalTempleTask.MarkVaalHubVisitedForMap(preInteractHash);
                                MarkObjectBlacklisted(interactiveObj.Id, interactiveObj.Position);
                            }
                        }
                        if (isWellOfSouls && LokiPoe.InGameState.TheGenesisTreeUi.IsOpened)
                            await HandleWellOfSoulsUnveilingUiAsync();
                    }

                    if (!isExpedition && !isImprisonedEssence && !isQuestMechanism && !isWellOfSouls && LokiPoe.IsInGame && LokiPoe.Me != null)
                    {
                        bool objActivated = false;
                        try
                        {
                            objActivated = !interactiveObj.IsValid ||
                                           !interactiveObj.IsTargetable ||
                                           IsStateMachineActivated(interactiveObj) ||
                                           (ZoneExplorerTask.IsCheckpointObject(interactiveObj) && ZoneExplorerTask.IsCheckpointActivated(interactiveObj)) ||
                                           (interactiveObj is Shrine sh2 && sh2.IsDeactivated) ||
                                           (interactiveObj is Chest ch2 && ch2.IsOpened);
                        }
                        catch (InvalidDataException)
                        {
                            objActivated = true;
                        }

                        if (objActivated)
                        {
                            if (interactiveObj.IsValid && (interactiveObj.IsBreach || IsBrequelInitiator(interactiveObj)))
                                NotifyBreachActivated(currentHash, interactiveObj.Position);
                            MarkObjectBlacklisted(interactiveObj.Id, interactiveObj.Position);
                            _permanentlyActivatedCheckpoints.Add(interactiveObj.Id);
                            _attemptCounts.Remove(interactiveObj.Id);
                            if (ZoneExplorerTask.IsCheckpointObject(interactiveObj))
                                ZoneExplorerTask.RecordActivatedCheckpoint(currentHash, interactiveObj.Position);
                        }
                        else
                        {
                            if (RecordInteractSuccessAndCheckLoop(interactiveObj.Id))
                            {
                                Log.WarnFormat("[LootAndInteractTask] Interaction loop detected for '{0}' (Id={1}, {2}x in {3}ms); cooling down {4}ms.",
                                    interactiveObj.Name, interactiveObj.Id, InteractionLoopThreshold, InteractionLoopWindowMs, InteractionLoopCooldownMs);
                            }
                            int pTries = _attemptCounts.TryGetValue(interactiveObj.Id, out int curCount) ? curCount + 1 : 1;
                            _attemptCounts[interactiveObj.Id] = pTries;
                            if (pTries >= 4)
                            {
                                MarkObjectBlacklisted(interactiveObj.Id, interactiveObj.Position);
                                _permanentlyActivatedCheckpoints.Add(interactiveObj.Id);
                                _attemptCounts.Remove(interactiveObj.Id);
                            }
                        }
                    }

                    if (isQuestMechanism && LokiPoe.IsInGame && LokiPoe.Me != null)
                    {
                        bool qActivated = false;
                        try
                        {
                            qActivated = !interactiveObj.IsValid ||
                                         !interactiveObj.IsTargetable ||
                                         IsStateMachineActivated(interactiveObj) ||
                                         (interactiveObj is Chest qCh && qCh.IsOpened);
                        }
                        catch (InvalidDataException)
                        {
                            qActivated = true;
                        }

                        if (qActivated)
                        {
                            MarkObjectBlacklisted(interactiveObj.Id, interactiveObj.Position);
                            _permanentlyActivatedCheckpoints.Add(interactiveObj.Id);
                            _attemptCounts.Remove(interactiveObj.Id);
                        }
                        else if (_attemptCounts.TryGetValue(interactiveObj.Id, out int qTries) &&
                                 qTries >= (((interactiveObj.Metadata ?? string.Empty).Contains("AtlasPointDoodad", StringComparison.OrdinalIgnoreCase) ||
                                             (interactiveObj.Name ?? string.Empty).Contains("Precursor Relay", StringComparison.OrdinalIgnoreCase)) ? 6 : 2))
                        {
                            bool isRelay = (interactiveObj.Metadata ?? string.Empty).Contains("AtlasPointDoodad", StringComparison.OrdinalIgnoreCase) ||
                                           (interactiveObj.Name ?? string.Empty).Contains("Precursor Relay", StringComparison.OrdinalIgnoreCase);
                            _tempUnreachableUntilMs[interactiveObj.Id] = _reachabilityEpochSw.ElapsedMilliseconds + (isRelay ? 6000 : 15000);
                            _attemptCounts.Remove(interactiveObj.Id);
                        }
                    }

                    if (LokiPoe.InGameState.CheckPointUi.IsOpened)
                    {
                        await ZoneExplorerTask.TryFastTravelCheckPointUiAsync();
                        return true;
                    }

                    // Dismiss only if a blocking UI / Escape menu actually opened (avoid toggling Escape menu open unnecessarily)
                    if (LokiPoe.StateManager.IsEscapeStateActive)
                        await UiEscapeGuard.DismissEscapeMenuAsync(200, "LootAndInteractTask.PostInteractEscape");
                    else
                        await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.TutorialUi.IsOpened || LokiPoe.InGameState.InstanceManagerUi.IsOpened, 200, 1, "LootAndInteractTask.PostInteractBlockingUi");
                    return true;
                }
            }

            // 3.9. Proactive Abyssal Depths Sub-Area Entry (Slot 9 "Complete the Abyssal Depths" & Metadata/MiscellaneousObjects/Abyss/AbyssSubAreaTransition)
            if (!wispTetherActive &&
                LokiPoe.CurrentWorldArea?.IsMap == true &&
                !ZoneExplorerTask.HasCompletedSubAreaForMap(currentHash))
            {
                bool hasHostile35 = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                    .Any(m => m != null && m.IsValid && !m.IsDead && m.IsHostile && m.IsTargetable && !m.IsHidden &&
                              m.Distance <= 35f && !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m) && !ForbiddenRitesRoutine.IsDamageImmune(m));
                if (!hasHostile35)
                {
                    AtlasProgressionService.GetUncompletedMapContentObjectives(out _, out bool slot9DepthsUncompleted);
                    var depthsTransition = LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                        .Where(at => at != null && at.IsValid && at.IsTargetable && !_blacklistedIds.Contains(at.Id) &&
                                     at.Distance <= 180f &&
                                     (((at.Metadata ?? string.Empty).Contains("AbyssSubAreaTransition", StringComparison.OrdinalIgnoreCase)) ||
                                      ((at.Name ?? string.Empty).Contains("Abyssal Depths", StringComparison.OrdinalIgnoreCase))))
                        .OrderBy(at => at.Distance)
                        .FirstOrDefault();

                    if (depthsTransition != null)
                    {
                        if (depthsTransition.Distance > 20f)
                        {
                            var approach = await TryMoveTowardInteractableAsync(
                                depthsTransition.Id,
                                depthsTransition.Name,
                                depthsTransition.Position,
                                depthsTransition.Distance,
                                "AbyssalDepths",
                                permanentZoneBlacklist: false);
                            if (approach != ApproachStatus.UnreachableOrStalled)
                                return true;
                        }
                        else
                        {
                            if (TownVendorAndStashTask.ShouldDumpBackpackBeforeSubArea(currentHash, out int preUsedCells, out int preDumpCells, out int preDumpCount))
                            {
                                TownVendorAndStashTask.RequestPreSubAreaTownDump(currentHash, preUsedCells, preDumpCells, preDumpCount);
                                await Coroutine.Sleep(50);
                                return true;
                            }
                            uint parentMapHash = currentHash;
                            Log.InfoFormat("[LootAndInteractTask] Entering Abyssal Depths '{0}' ({1}) @ {2} (Slot9Uncompleted={3})...",
                                depthsTransition.Name, depthsTransition.Metadata, depthsTransition.Position, slot9DepthsUncompleted);
                            LokiPoe.ProcessHookManager.ClearAllKeyStates();
                            await Coroutines.FinishCurrentAction(true);
                            await Coroutines.InteractWith(depthsTransition, false);
                            for (int w = 0; w < 32; w++)
                            {
                                await Coroutine.Sleep(250);
                                if (!LokiPoe.IsInGame ||
                                    LokiPoe.StateManager.IsAreaLoadingStateActive ||
                                    LokiPoe.LocalData.AreaHash != parentMapHash)
                                {
                                    ZoneExplorerTask.MarkSubAreaCompletedForMap(parentMapHash);
                                    MarkObjectBlacklisted(depthsTransition.Id, depthsTransition.Position);
                                    break;
                                }
                            }
                            return true;
                        }
                    }
                }
            }

            // 4. Return to any previously discovered, uncompleted league/endgame mechanic if combat drew us out of range
            // (Skip backtracking while tethered to an active Azmeri Wisp, waiting on a Classic Expedition post-detonation wave, fighting an active Breach/Brequel, or sprinting timed Delirium Mirror fog!)
            bool skipMechanicBacktrack = wispTetherActive ||
                                         deliriumFogSprint ||
                                         activeBreachEncounter ||
                                         activeRitualEncounter ||
                                         ExpeditionRuneshapeTask.IsClassicPostDetonationWaveActive(currentHash, LokiPoe.MyPosition, out _);
            if (deliriumFogSprint &&
                _discoveredMechanicsByArea.TryGetValue(currentHash, out var deferredPois) &&
                deferredPois.Count > 0)
            {
                foreach (var dp in deferredPois.Values)
                {
                    if (!dp.Completed && !_blacklistedIds.Contains(dp.Id))
                        AtlasProgressionService.RecordPoiDeferred(currentHash, dp.Id);
                }
            }
            if (!skipMechanicBacktrack &&
                _discoveredMechanicsByArea.TryGetValue(currentHash, out var pendingPois) && pendingPois.Count > 0)
            {
                Vector2i myPos = LokiPoe.MyPosition;
                bool isEndgameMap = LokiPoe.CurrentWorldArea?.IsMap ?? false;
                bool frontierExhausted = ZoneExplorerTask.IsFrontierExhaustedForCurrentArea;
                bool prioritizeDelirium = ForbiddenRitesSettings.Instance.PrioritizeDeliriumDecanterUnlock;
                var nextPoi = pendingPois.Values
                    .Where(p =>
                    {
                        if (p.Completed || _blacklistedIds.Contains(p.Id) || IsTemporarilyUnreachable(p.Id))
                            return false;
                        if (string.Equals(p.Kind, "GroundLoot", StringComparison.OrdinalIgnoreCase) &&
                            p.Position.Distance(myPos) <= 160f)
                        {
                            var liveGroundLoot = LokiPoe.ObjectManager.GetObjectById(p.Id);
                            if (liveGroundLoot == null || !liveGroundLoot.IsValid)
                            {
                                p.Completed = true;
                                return false;
                            }
                        }
                        if (p.Position != Vector2i.Zero &&
                            _persistedCompletedPoiPositions.Any(cp => cp.Distance(p.Position) <= 18f))
                        {
                            return false;
                        }
                        if ((string.Equals(p.Kind, "Runeshape", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(p.Kind, "Expedition2", StringComparison.OrdinalIgnoreCase)) &&
                            (ExpeditionRuneshapeTask.IsRemnantCompletedOrBlacklisted(p.Id, p.Position) ||
                             ExpeditionRuneshapeTask.IsRuneshapeBlockedByExpedition(p.Position, out _)))
                        {
                            return false;
                        }
                        bool isLongRangeMapPriority =
                            string.Equals(p.Kind, "Delirium", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(p.Kind, "AbyssalDepths", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(p.Kind, "ElderMadox", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(p.Kind, "ExpeditionDetonator", StringComparison.OrdinalIgnoreCase);
                        bool isMapLeaguePoi = isEndgameMap &&
                            !string.Equals(p.Kind, "GroundLoot", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(p.Kind, "SpecialChest", StringComparison.OrdinalIgnoreCase);
                        float maxDist = ComputeMechanicReturnMaxDist(
                            p.Kind,
                            isEndgameMap,
                            isLongRangeMapPriority,
                            frontierExhausted,
                            isMapLeaguePoi,
                            ForbiddenRitesSettings.Instance?.RushObjectives == true);
                        long maxElapsed = isMapLeaguePoi ? 90000L : 45000L;
                        return p.ReturnElapsedMs < maxElapsed && p.Position.Distance(myPos) <= maxDist;
                    })
                    .OrderByDescending(p => prioritizeDelirium && string.Equals(p.Kind, "Delirium", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                    .ThenByDescending(p => p.Position.Distance(myPos) <= 450f ? 1 : 0)
                    .ThenByDescending(p => p.Id == _stickyMechanicPoiId && p.Position.Distance(myPos) <= 650f ? 1 : 0)
                    .ThenBy(p => p.Position.Distance(myPos))
                    .FirstOrDefault();

                if (nextPoi != null)
                {
                    _stickyMechanicPoiId = nextPoi.Id;
                    float dist = nextPoi.Position.Distance(myPos);
                    var liveObj = LokiPoe.ObjectManager.GetObjectById(nextPoi.Id);
                    bool hasValidLiveObj = liveObj != null && liveObj.IsValid;
                    bool isRuneshapePoi = string.Equals(nextPoi.Kind, "Runeshape", StringComparison.OrdinalIgnoreCase) ||
                                          string.Equals(nextPoi.Kind, "Expedition2", StringComparison.OrdinalIgnoreCase) ||
                                          (hasValidLiveObj && (liveObj is ExpeditionRemnant || IsRuneshapeTargetObject(liveObj)));
                    float arrivalDist = (string.Equals(nextPoi.Kind, "Delirium", StringComparison.OrdinalIgnoreCase) ||
                                         string.Equals(nextPoi.Kind, "Breach", StringComparison.OrdinalIgnoreCase)) ? 5f : 28f;

                    if (hasValidLiveObj && IsMechanicNowCompleted(liveObj, nextPoi.Id))
                    {
                        nextPoi.Completed = true;
                        if (nextPoi.Position != Vector2i.Zero && _persistedCompletedPoiPositions.All(p => p.Distance(nextPoi.Position) > 12f))
                            _persistedCompletedPoiPositions.Add(nextPoi.Position);
                        MapSessionStateStore.RecordCompletedPoi(currentHash, nextPoi.Id, nextPoi.Position);
                        AtlasProgressionService.RecordPoiCompleted(currentHash, nextPoi.Id);
                        Log.InfoFormat("[MechanicTracker] Completed {0} '{1}' (Id={2}) @ {3}!",
                            nextPoi.Kind, nextPoi.Name, nextPoi.Id, nextPoi.Position);
                        if ((string.Equals(nextPoi.Kind, "Brequel", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(nextPoi.Kind, "Breach", StringComparison.OrdinalIgnoreCase)) &&
                            nextPoi.Position != Vector2i.Zero)
                        {
                            NotifyBreachActivated(currentHash, nextPoi.Position);
                        }
                        else if (string.Equals(nextPoi.Kind, "Delirium", StringComparison.OrdinalIgnoreCase))
                        {
                            AtlasProgressionService.MarkTimedDeliriumMirrorActivated(currentHash, nextPoi.Position);
                        }
                    }
                    else if (string.Equals(nextPoi.Kind, "AbyssalDepths", StringComparison.OrdinalIgnoreCase) &&
                             liveObj is AreaTransition depthsAt && depthsAt.IsValid && depthsAt.IsTargetable && dist <= 22f)
                    {
                        if (TownVendorAndStashTask.ShouldDumpBackpackBeforeSubArea(currentHash, out int preUsedCells, out int preDumpCells, out int preDumpCount))
                        {
                            TownVendorAndStashTask.RequestPreSubAreaTownDump(currentHash, preUsedCells, preDumpCells, preDumpCount);
                            await Coroutine.Sleep(50);
                            return true;
                        }
                        uint parentHash = currentHash;
                        Log.InfoFormat("[MechanicTracker] Entering tracked '{0}' ({1}) @ {2}...",
                            depthsAt.Name, depthsAt.Metadata, depthsAt.Position);
                        await Coroutines.FinishCurrentAction(true);
                        await Coroutines.InteractWith(depthsAt, false);
                        for (int w = 0; w < 10; w++)
                        {
                            await Coroutine.Sleep(250);
                            if (!LokiPoe.IsInGame ||
                                LokiPoe.StateManager.IsAreaLoadingStateActive ||
                                LokiPoe.LocalData.AreaHash != parentHash)
                            {
                                ZoneExplorerTask.MarkSubAreaCompletedForMap(parentHash);
                                nextPoi.Completed = true;
                                MapSessionStateStore.RecordCompletedPoi(parentHash, nextPoi.Id, nextPoi.Position);
                                AtlasProgressionService.RecordPoiCompleted(parentHash, nextPoi.Id);
                                break;
                            }
                        }
                        return true;
                    }
                    else if (dist <= arrivalDist &&
                             ShouldMarkMechanicArrivalCompleted(
                                 nextPoi.Kind,
                                 hasValidLiveObj,
                                 hasValidLiveObj && IsDeliriumMirrorInteracted(liveObj),
                                 hasValidLiveObj && liveObj.IsTargetable,
                                 isMechanicCompleted: false))
                    {
                        nextPoi.Completed = true;
                        MapSessionStateStore.RecordCompletedPoi(currentHash, nextPoi.Id, nextPoi.Position);
                        AtlasProgressionService.RecordPoiCompleted(currentHash, nextPoi.Id);
                        Log.InfoFormat("[MechanicTracker] Arrived at {0} '{1}' @ {2} (already cleared/gone).",
                            nextPoi.Kind, nextPoi.Name, nextPoi.Position);
                    }
                    else if (isRuneshapePoi &&
                             (ExpeditionRuneshapeTask.IsRemnantCompletedOrBlacklisted(nextPoi.Id, nextPoi.Position) ||
                              (dist <= 20f && !hasValidLiveObj)))
                    {
                        nextPoi.Completed = true;
                        MapSessionStateStore.RecordCompletedPoi(currentHash, nextPoi.Id, nextPoi.Position);
                        AtlasProgressionService.RecordPoiCompleted(currentHash, nextPoi.Id);
                        Log.InfoFormat("[MechanicTracker] Marked Runeshape '{0}' (Id={1}) @ {2} completed/handled (dist={3:F0}f).",
                            nextPoi.Name, nextPoi.Id, nextPoi.Position, dist);
                    }
                    else if (isRuneshapePoi && hasValidLiveObj && dist <= 38f)
                    {
                        return false;
                    }
                    else
                    {
                        if (dist > 300f && await ZoneExplorerTask.TryFastTravelViaNearbyCheckpointAsync(nextPoi.Position))
                            return true;
                        long nowMs = _mechanicSessionSw.ElapsedMilliseconds;
                        if (nextPoi.LastLogMs == 0 || nowMs - nextPoi.LastLogMs >= 4000)
                        {
                            nextPoi.LastLogMs = nowMs;
                            Log.InfoFormat("[MechanicTracker] Returning to uncompleted {0} '{1}' @ {2} (dist={3:F0}f)...",
                                nextPoi.Kind, nextPoi.Name, nextPoi.Position, dist);
                        }
                        nextPoi.ReturnElapsedMs += 60;
                        Vector2i moveDest = ExilePather.IsWalkable(nextPoi.Position)
                            ? nextPoi.Position
                            : ExilePather.FastWalkablePositionFor(nextPoi.Position, 25, true);
                        if (moveDest == Vector2i.Zero) moveDest = nextPoi.Position;
                        bool isBreachLikePoi =
                            string.Equals(nextPoi.Kind, "Breach", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(nextPoi.Kind, "Brequel", StringComparison.OrdinalIgnoreCase);
                        bool usePermanentBlacklist = !(isBreachLikePoi && dist > 120f);
                        var approach = await TryMoveTowardInteractableAsync(
                            nextPoi.Id,
                            nextPoi.Name,
                            moveDest,
                            dist,
                            "MechanicPoi",
                            permanentZoneBlacklist: usePermanentBlacklist,
                            maxMoveFails: isBreachLikePoi ? 6 : 3,
                            stallTimeoutMs: isBreachLikePoi ? 6500 : 4500,
                            sleepMs: 50,
                            forceDirectWhenClose: isBreachLikePoi);
                        if (approach != ApproachStatus.UnreachableOrStalled)
                            return true;
                        if (_blacklistedIds.Contains(nextPoi.Id))
                        {
                            nextPoi.Completed = true;
                            MapSessionStateStore.RecordCompletedPoi(currentHash, nextPoi.Id, nextPoi.Position);
                            AtlasProgressionService.RecordPoiFailed(currentHash, nextPoi.Id);
                        }
                    }
                }
            }

            return false;
        }

        private static bool IsEnvironmentalLoreObject(string name, string meta)
        {
            if (string.IsNullOrEmpty(name) && string.IsNullOrEmpty(meta)) return false;
            return name.Contains("Notice", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Criminality", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Posting", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Journal", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Letter", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Placard", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Graffiti", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Inscription", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Stone Tablet", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("Posting", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("Lore", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("Letter", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsStrictCampaignQuestChest(Chest ch)
        {
            if (ch == null || ch.OpensOnDamage || ch.IsStrongBox)
                return false;
            string meta = ch.Metadata ?? string.Empty;
            string name = ch.Name ?? string.Empty;
            if (meta.Contains("Strongbox", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Strongbox", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Stacked Rocks", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Chest", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            return meta.Contains("Quest", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("GallowsTutorialChest2", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("Tomb_Landmark", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Quest", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Lute", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Tools", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Blacksmith's Chest", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Haunted", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Spikes", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("War Cache", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Dead Man's Chest", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Embattled Trove", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Weapon Rack", StringComparison.OrdinalIgnoreCase);
        }

        private static async Task<bool> TryUpgradeStrongboxAsync(Chest ch)
        {
            if (ch == null || !ch.IsStrongBox || ch.IsOpened || !ch.IsTargetable || ch.Distance > 35f)
                return false;

            string boxName = ch.Name ?? string.Empty;
            bool fullJuiceStrongbox =
                boxName.Contains("Ornate", StringComparison.OrdinalIgnoreCase) ||
                boxName.Contains("Researcher", StringComparison.OrdinalIgnoreCase) ||
                boxName.Contains("Cartographer", StringComparison.OrdinalIgnoreCase) ||
                boxName.Contains("Arcane", StringComparison.OrdinalIgnoreCase) ||
                boxName.Contains("Arcanist", StringComparison.OrdinalIgnoreCase) ||
                boxName.Contains("Jeweller", StringComparison.OrdinalIgnoreCase) ||
                boxName.Contains("Diviner", StringComparison.OrdinalIgnoreCase);

            // Per PoE2 Strongbox rules: full-juice Ornate/Researcher's/Cartographer's/Arcane/Jeweller's/Diviner's to Rare+Exalt+Vaal;
            // Transmute+Augment all other Normal/Magic Strongboxes (Blacksmith's, Armourer's, Large, Standard).
            if (!fullJuiceStrongbox && ch.Rarity != Rarity.Normal && ch.Rarity != Rarity.Magic)
                return false;

            if (_strongboxUpgradeAttempts.TryGetValue(ch.Id, out int upgTries) && upgTries >= 8)
                return false;

            List<string> options;
            try
            {
                options = ch.UpgradeOptions?
                    .Where(o => o != null && !string.IsNullOrEmpty(o.Name))
                    .Select(o => o.Name)
                    .ToList();
            }
            catch
            {
                return false;
            }

            if (options == null || options.Count == 0)
                return false;

            string orbName = null;
            if (!ch.IsIdentified && options.Any(n => n.Equals("Scroll of Wisdom", StringComparison.OrdinalIgnoreCase)))
            {
                orbName = "Scroll of Wisdom";
            }
            else if (ch.Rarity == Rarity.Normal)
            {
                if (fullJuiceStrongbox && options.Any(n => n.Equals("Orb of Alchemy", StringComparison.OrdinalIgnoreCase)))
                    orbName = "Orb of Alchemy";
                else if (options.Any(n => n.Equals("Orb of Transmutation", StringComparison.OrdinalIgnoreCase)))
                    orbName = "Orb of Transmutation";
            }
            if (ch.Rarity == Rarity.Magic)
            {
                if (options.Any(n => n.Equals("Orb of Augmentation", StringComparison.OrdinalIgnoreCase)))
                {
                    _strongboxUpgradeAttempts[ch.Id] = upgTries + 1;
                    bool augOk = false;
                    try { augOk = ch.UpgradeChest("Orb of Augmentation"); } catch { }
                    Log.InfoFormat("[LootAndInteractTask] Strongbox '{0}' ({1}) upgrade with 'Orb of Augmentation' => {2}.",
                        ch.Name, ch.Rarity, augOk);
                    if (augOk)
                    {
                        await Coroutine.Sleep(250);
                        return true;
                    }
                    if (fullJuiceStrongbox && options.Any(n => n.Equals("Regal Orb", StringComparison.OrdinalIgnoreCase)))
                        orbName = "Regal Orb";
                    else
                        return false;
                }
                else if (fullJuiceStrongbox && options.Any(n => n.Equals("Regal Orb", StringComparison.OrdinalIgnoreCase)))
                {
                    orbName = "Regal Orb";
                }
            }
            else if (ch.Rarity == Rarity.Rare && fullJuiceStrongbox)
            {
                var mainInvItems = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items;
                if (options.Any(n => n.Equals("Exalted Orb", StringComparison.OrdinalIgnoreCase)))
                {
                    int exaltCount = mainInvItems?.Where(i => i != null && i.IsValid && string.Equals(i.Name, "Exalted Orb", StringComparison.OrdinalIgnoreCase)).Sum(i => i.StackCount) ?? 0;
                    if (exaltCount > 2)
                        orbName = "Exalted Orb";
                }
                if (string.IsNullOrEmpty(orbName) &&
                    !ch.IsCorrupted &&
                    options.Any(n => n.Equals("Vaal Orb", StringComparison.OrdinalIgnoreCase)))
                {
                    int vaalCount = mainInvItems?.Where(i => i != null && i.IsValid && string.Equals(i.Name, "Vaal Orb", StringComparison.OrdinalIgnoreCase)).Sum(i => i.StackCount) ?? 0;
                    if (vaalCount > 2)
                        orbName = "Vaal Orb";
                }
            }

            if (string.IsNullOrEmpty(orbName))
                return false;

            _strongboxUpgradeAttempts[ch.Id] = upgTries + 1;
            bool upgraded = false;
            try
            {
                upgraded = ch.UpgradeChest(orbName);
            }
            catch
            {
                return false;
            }

            Log.InfoFormat("[LootAndInteractTask] Strongbox '{0}' ({1}) upgrade with '{2}' => {3}.",
                ch.Name, ch.Rarity, orbName, upgraded);
            if (upgraded)
            {
                await Coroutine.Sleep(250);
                return true;
            }
            return false;
        }

        private static uint _claimedMadoxAreaHash;

        internal static bool HasClaimedElderMadoxInCurrentArea()
        {
            uint h = 0;
            try { if (LokiPoe.IsInGame) h = LokiPoe.LocalData.AreaHash; } catch { }
            return h != 0 && _claimedMadoxAreaHash == h;
        }

        private static async Task HandleInMapElderMadoxBuyWindowAsync(uint currentHash)
        {
            try
            {
                var tabCtrl = LokiPoe.InGameState.NPCBuyWindowUi.TabControl;
                int lastTab = Math.Max(0, tabCtrl?.LastTabIndex ?? 0);

                InventoryControlWrapper bestCtrl = null;
                Item bestItem = null;
                int bestTabIdx = -1;
                double bestScore = double.MinValue;

                for (int tabIdx = 0; tabIdx <= lastTab; tabIdx++)
                {
                    if (!LokiPoe.InGameState.NPCBuyWindowUi.IsOpened)
                        break;

                    if (tabCtrl != null && tabCtrl.CurrentTabIndex != tabIdx)
                    {
                        tabCtrl.SwitchToTabMouse(tabIdx);
                        await Coroutine.Sleep(220);
                    }

                    var buyCtrl = LokiPoe.InGameState.NPCBuyWindowUi.InventoryControl;
                    if (buyCtrl == null)
                        continue;

                    var candidates = new List<Item>();
                    try
                    {
                        if (buyCtrl.Inventory?.Items != null)
                        {
                            candidates.AddRange(buyCtrl.Inventory.Items.Where(i => i != null && i.IsValid));
                        }
                        if (candidates.Count == 0 && buyCtrl.HasCustomTabOverride)
                        {
                            var custom = buyCtrl.CustomTabItem;
                            if (custom != null && custom.IsValid)
                                candidates.Add(custom);
                        }
                    }
                    catch { }

                    if (candidates.Count == 0)
                        continue;

                    buyCtrl.ViewItemsInInventory(
                        (inv, it) => it != null && it.IsValid,
                        () => LokiPoe.InGameState.NPCBuyWindowUi.IsOpened);
                    await Coroutine.Sleep(200);

                    foreach (var it in candidates)
                    {
                        if (it == null || !it.IsValid)
                            continue;

                        bool canAfford = true;
                        int goldCost = 0;
                        bool hasOtherCost = false;
                        try
                        {
                            buyCtrl.GetItemCost(it.LocalId, out var costList, out canAfford);
                            if (costList != null)
                            {
                                foreach (var kv in costList)
                                {
                                    if (string.Equals(kv.Key, "Gold", StringComparison.OrdinalIgnoreCase))
                                        goldCost += kv.Value;
                                    else if (kv.Value > 0)
                                        hasOtherCost = true;
                                }
                            }
                        }
                        catch { }

                        if (!canAfford || goldCost > 0 || hasOtherCost)
                            continue;

                        double score = (it.Rarity == Rarity.Unique ? 5000.0 : 0.0) + NpcDialogTask.ScoreMadoxOrRewardUnique(it);
                        if (score > bestScore)
                        {
                            bestScore = score;
                            bestItem = it;
                            bestCtrl = buyCtrl;
                            bestTabIdx = tabIdx;
                        }
                    }
                }

                if (bestCtrl != null && bestItem != null)
                {
                    string uName = bestItem.FullName ?? bestItem.Name ?? "Unique";
                    int uId = bestItem.LocalId;
                    if (bestTabIdx >= 0 && tabCtrl != null && tabCtrl.CurrentTabIndex != bestTabIdx)
                    {
                        tabCtrl.SwitchToTabMouse(bestTabIdx);
                        await Coroutine.Sleep(220);
                        bestCtrl = LokiPoe.InGameState.NPCBuyWindowUi.InventoryControl ?? bestCtrl;
                    }
                    Log.InfoFormat("[LootAndInteractTask] Claiming Elder Madox highest-value FREE (0 Gold) Unique '{0}' (Tab={1}, LocalId={2}, Score={3:F0})!",
                        uName, bestTabIdx, uId, bestScore);

                    var fmRes = bestCtrl.FastMove(uId);
                    await Coroutine.Sleep(300);

                    bool stillInWindow = bestCtrl.Inventory?.Items?.Any(x => x != null && x.LocalId == uId) ?? false;
                    if (fmRes != FastMoveResult.None || stillInWindow)
                    {
                        bestCtrl.Pickup(uId, true);
                        await Coroutine.Sleep(250);
                        if (LokiPoe.InGameState.CursorItemOverlay.Item != null)
                        {
                            if (!LokiPoe.InGameState.InventoryUi.IsOpened)
                            {
                                LokiPoe.Input.SimulateKeyEvent(LokiPoe.Input.Binding.open_inventory_panel, true, false, false);
                                await Coroutine.Sleep(200);
                            }
                            var mainCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
                            var sz = LokiPoe.InGameState.CursorItemOverlay.Item?.Size ?? new Vector2i(1, 1);
                            if (mainCtrl?.Inventory != null && mainCtrl.Inventory.CanFitItem(sz, out int col, out int row))
                            {
                                mainCtrl.PlaceCursorInto(col, row, false, true);
                                await Coroutine.Sleep(220);
                            }
                        }
                    }
                }
                else
                {
                    Log.Info("[LootAndInteractTask] No 0-Gold free items remaining in Elder Madox window; closing.");
                }
            }
            catch (Exception ex)
            {
                Log.DebugFormat("[LootAndInteractTask] Elder Madox window handling note: {0}", ex.Message);
            }

            if (currentHash != 0)
                _claimedMadoxAreaHash = currentHash;

            await UiEscapeGuard.SafeCloseUiAsync(
                () => LokiPoe.InGameState.NPCBuyWindowUi.IsOpened || LokiPoe.InGameState.NpcDialogUi.IsOpened || LokiPoe.InGameState.InventoryUi.IsOpened,
                250, 3, "LootAndInteractTask.ElderMadoxClose");
        }

        private static bool IsMundaneContainerName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return false;
            return name.Equals("Trunk", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("Boulder", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("Pot", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("Urn", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("Vase", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("Jug", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("Barrel", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("Crate", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("Jar", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("Basket", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("Nest", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("Cocoon", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("Corpse", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("Bone Pile", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("Cairn", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("Stump", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsAct6DreamCocoon(string areaId, string name, string meta)
        {
            string n = name ?? string.Empty;
            if (!n.Contains("Cocoon", StringComparison.OrdinalIgnoreCase))
                return false;
            string a = areaId ?? string.Empty;
            string m = meta ?? string.Empty;
            return string.Equals(a, "G6_2", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(a, "G6_3", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(a, "G6_4", StringComparison.OrdinalIgnoreCase) ||
                   m.Contains("Act6", StringComparison.OrdinalIgnoreCase) ||
                   m.Contains("Dream", StringComparison.OrdinalIgnoreCase) ||
                   m.Contains("Quest", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsConquerorsSuppliesChest(Chest ch)
        {
            if (ch == null)
                return false;
            string meta = ch.Metadata ?? string.Empty;
            string name = ch.Name ?? string.Empty;
            return meta.Contains("Chests/Conquerors", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("SuppliesChest", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("Supplies", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsLeagueOrQuestChestMeta(Chest ch)
        {
            if (ch == null)
                return false;
            string meta = ch.Metadata ?? string.Empty;
            string name = ch.Name ?? string.Empty;
            if (IsAct6DreamCocoon(LokiPoe.CurrentWorldArea?.Id, name, meta))
                return true;
            if (IsMundaneContainerName(name) && ch.Rarity < Rarity.Rare)
                return false;
            return meta.Contains("Strongbox", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("Quest", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("Expedition", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("Essence", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("Breach", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("Delirium", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("Ritual", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("Abyss", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("Vaal", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("Conquerors", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("Supply", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("Supplies", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("Cache", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("Treasury", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Strongbox", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Quest", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Relic", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Vault", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Supply", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Supplies", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Cache", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Treasury", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Vaal", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Vessel", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsHighValueOrQuestChest(Chest ch, bool? isEndgameMapOverride = null)
        {
            if (ch == null || ch.OpensOnDamage)
                return false;

            bool inMap = isEndgameMapOverride ?? (LokiPoe.IsInGame && LokiPoe.CurrentWorldArea != null &&
                (LokiPoe.CurrentWorldArea.IsMap || AtlasProgressionService.IsEndgameLeagueSubArea(LokiPoe.CurrentWorldArea)));
            string name = ch.Name ?? string.Empty;

            if (ch.IsStrongBox || ch.IsVaalVessel ||
                ch.IsAbyssNodeLarge ||
                name.Contains("Abyss", StringComparison.OrdinalIgnoreCase))
                return true;

            if (IsLeagueOrQuestChestMeta(ch))
                return true;

            bool isMundaneContainer = IsMundaneContainerName(name);

            if (inMap)
                return ch.Rarity >= Rarity.Rare;

            if (ch.Rarity >= Rarity.Magic)
                return true;

            if (ch.IsLarge && !isMundaneContainer)
                return true;

            return name.Contains("Lute", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Tools", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Treasure", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Haunted", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Spikes", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Cache", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Sarcophagus", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Gilded", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Ornate", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Arcanist", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Armourer", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Blacksmith", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Cartographer", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Jeweller", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Currency", StringComparison.OrdinalIgnoreCase);
        }

        internal static bool IsUltimatumArea()
        {
            try
            {
                if (LokiPoe.ObjectManager.UltimatumChallengeInteractables.Any())
                    return true;
            }
            catch { }

            var area = LokiPoe.CurrentWorldArea;
            if (area == null)
                return false;

            string id = area.Id ?? string.Empty;
            string name = area.Name ?? string.Empty;
            return (id.Contains("G3_10_", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(id, "G3_10_Airlock", StringComparison.OrdinalIgnoreCase)) ||
                   name.Contains("Trial of Chaos", StringComparison.OrdinalIgnoreCase) ||
                   id.Contains("Ultimatum", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsFracturingMirrorOnPath(Vector2i myPos, Vector2i objPos, Vector2i mirrorOrigin, float objDist)
        {
            if (objDist <= 18f)
                return true;
            if (objDist > 40f || mirrorOrigin == Vector2i.Zero)
                return false;
            return objPos.Distance(mirrorOrigin) >= myPos.Distance(mirrorOrigin) + 6f;
        }

        public static bool IsWhitelistedInDeliriumFogSprint(string name, string metadata)
        {
            string n = name ?? string.Empty;
            string m = metadata ?? string.Empty;
            return m.Contains("Checkpoint", StringComparison.OrdinalIgnoreCase) ||
                   n.Equals("Checkpoint", StringComparison.OrdinalIgnoreCase) ||
                   m.Contains("FlaskRefillWell", StringComparison.OrdinalIgnoreCase) ||
                   m.Contains("Delirium", StringComparison.OrdinalIgnoreCase) ||
                   m.Contains("Affliction", StringComparison.OrdinalIgnoreCase) ||
                   m.Contains("DoorLever", StringComparison.OrdinalIgnoreCase) ||
                   m.Contains("WaterLevelLever", StringComparison.OrdinalIgnoreCase) ||
                   m.Contains("PrisonLever", StringComparison.OrdinalIgnoreCase) ||
                   m.Contains("CryptSecretDoorSwitch", StringComparison.OrdinalIgnoreCase) ||
                   IsGenericLever(n, m);
        }

        private static bool IsGenericLever(string name, string meta)
        {
            string n = name ?? string.Empty;
            string m = meta ?? string.Empty;
            return n.Equals("Lever", StringComparison.OrdinalIgnoreCase) ||
                   n.EndsWith(" Lever", StringComparison.OrdinalIgnoreCase) ||
                   n.StartsWith("Lever ", StringComparison.OrdinalIgnoreCase) ||
                   m.Contains("PrisonLever", StringComparison.OrdinalIgnoreCase) ||
                   m.Contains("TortureLever", StringComparison.OrdinalIgnoreCase) ||
                   m.Contains("DoorLever", StringComparison.OrdinalIgnoreCase) ||
                   m.Contains("CryptSecretDoorSwitch", StringComparison.OrdinalIgnoreCase) ||
                   m.Contains("BossPlatformLever", StringComparison.OrdinalIgnoreCase) ||
                   m.Contains("PrecursorBeaconEast", StringComparison.OrdinalIgnoreCase) ||
                   m.Contains("SanctumGenericLever", StringComparison.OrdinalIgnoreCase) ||
                   m.Contains("Lever", StringComparison.OrdinalIgnoreCase) ||
                   n.Contains("Waterways Lever", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsInZoneQuestOrLeagueNpc(NetworkObject obj)
        {
            if (obj == null || obj is Player || obj is WorldItem || obj is AreaTransition || obj is Chest || obj is Shrine || obj is UltimatumChallengeInteractable)
                return false;
            if (!obj.IsTargetable)
                return false;

            // Never treat our own summoned minions or totems as interactive in-zone quest NPCs!
            if (obj is Monster m && (m.Reaction == Reaction.Friendly || m.IsFriendly))
                return false;

            string meta = obj.Metadata ?? string.Empty;
            if (meta.Contains("PlayerSummoned", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("Minion", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("Totem", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("Ultimatum", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            string name = obj.Name ?? string.Empty;

            if (IsEnvironmentalLoreObject(name, meta))
                return false;

            // P0.3 & Decision 2: Never treat arrival-ship Makoru or Hideout Ange as in-zone quest NPCs
            if (name.Contains("Makoru", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Ange", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (obj.HasNpcFloatingIcon)
                return true;

            if (obj is Npc && name.Contains("Madox", StringComparison.OrdinalIgnoreCase))
                return !HasClaimedElderMadoxInCurrentArea();

            if (obj is Npc && !string.IsNullOrEmpty(name))
            {
                bool matchesTracker = Poe2CampaignSpeedrunRouter.GetActiveQuestTrackerTexts().Any(q =>
                    !q.Contains("Hideout", StringComparison.OrdinalIgnoreCase) &&
                    (q.Contains($"Speak to {name}", StringComparison.OrdinalIgnoreCase) ||
                     q.Contains($"Talk to {name}", StringComparison.OrdinalIgnoreCase) ||
                     q.Contains($"Return to {name}", StringComparison.OrdinalIgnoreCase) ||
                     q.Contains($"Witness {name}", StringComparison.OrdinalIgnoreCase) ||
                     q.Contains($"Find {name}", StringComparison.OrdinalIgnoreCase)));
                bool matchesQuestState = !matchesTracker && (LokiPoe.InGameState.GetCurrentQuestStates()?.Values.Any(kv =>
                    kv.Value != null && kv.Value.Id != 0 && kv.Value.Id != 255 &&
                    !string.IsNullOrEmpty(kv.Value.QuestProgressText) &&
                    !kv.Value.QuestProgressText.Contains("Hideout", StringComparison.OrdinalIgnoreCase) &&
                    (kv.Value.QuestProgressText.Contains($"Speak to {name}", StringComparison.OrdinalIgnoreCase) ||
                     kv.Value.QuestProgressText.Contains($"Talk to {name}", StringComparison.OrdinalIgnoreCase) ||
                     kv.Value.QuestProgressText.Contains($"Return to {name}", StringComparison.OrdinalIgnoreCase) ||
                     kv.Value.QuestProgressText.Contains($"Witness {name}", StringComparison.OrdinalIgnoreCase) ||
                     kv.Value.QuestProgressText.Contains($"Find {name}", StringComparison.OrdinalIgnoreCase))) == true);
                if (matchesTracker || matchesQuestState)
                    return true;
            }

            // Tree of Souls is a clickable world quest object rather than an NPC with a floating icon
            if (name.Contains("Tree of Souls", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("TreeOfSouls", StringComparison.OrdinalIgnoreCase))
            {
                return !IsStateMachineActivated(obj);
            }

            // Act 5 Oriath Harbour (G5_1): "Stranded Man" (CedrusCrossInteract) lowers CedrusForcewall
            if (meta.Contains("CedrusCrossInteract", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Stranded Man", StringComparison.OrdinalIgnoreCase))
            {
                return obj.IsTargetable && !IsStateMachineActivated(obj);
            }

            // Act 5 The Undercroft (G5_12) & Cradle of the Nine (G5_13): Rafe / Deranged Man & Cedrus
            if (IsAct5InZoneQuestNpcNameOrMeta(name, meta))
            {
                return obj.IsTargetable && !IsStateMachineActivated(obj);
            }

            // Act 5 The Grand Arena (G5_6): BossElevatorTransitionUp ("Arena") descends into Thrax's arena
            if (meta.Contains("BossElevatorTransition", StringComparison.OrdinalIgnoreCase))
            {
                return obj.IsTargetable && !IsStateMachineActivated(obj);
            }

            // Act 3 Jiquani's Machinarium / Sanctum: clickable "Summon Alva" pedestal, "Stone Altar" / KeyPedestal, & "Generator" (MachinariumGeneratorButton)
            if (name.Contains("Summon Alva", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("SummonAlly", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Stone Altar", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("KeyPedestal", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Generator", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("MachinariumGeneratorButton", StringComparison.OrdinalIgnoreCase))
            {
                return !IsStateMachineActivated(obj);
            }

            return false;
        }

        public static bool IsAct5QuestApproachMarker(string name, string metadata)
        {
            string meta = metadata ?? string.Empty;
            string n = name ?? string.Empty;
            return meta.Contains("PrisonMinimapIcon", StringComparison.OrdinalIgnoreCase) ||
                   n.Contains("PrisonMinimapIcon", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsAct5InZoneQuestNpcNameOrMeta(string name, string metadata)
        {
            string n = name ?? string.Empty;
            string meta = metadata ?? string.Empty;
            return n.Contains("Deranged Man", StringComparison.OrdinalIgnoreCase) ||
                   n.Contains("Rafe", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("PrisonerUndergroundPassage", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("CedrusCradleOfTheNine", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsLeagueEncounterMarker(NetworkObject obj)
        {
            if (obj == null) return false;
            string name = obj.Name ?? string.Empty;
            string meta = obj.Metadata ?? string.Empty;
            if (IsAct5QuestApproachMarker(name, meta))
                return !IsStateMachineActivated(obj);
            return meta.Contains("FarrowEncounterMarker", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("Expedition2EncounterQuest", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("FarrowEncounterMarker", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsHighPriorityCampaignQuestMechanism(NetworkObject obj)
        {
            if (obj == null || obj is Player || obj is WorldItem || obj is AreaTransition || obj is Shrine || obj is UltimatumChallengeInteractable)
                return false;
            if (!obj.IsTargetable)
                return false;
            if (obj is Chest ch && (ch.IsOpened || ch.IsLocked))
                return false;
            if (obj is Monster m && (m.Reaction == Reaction.Friendly || m.IsFriendly || m.IsAliveHostile || m.IsImprisoned))
                return false;

            string meta = obj.Metadata ?? string.Empty;
            string name = obj.Name ?? string.Empty;

            if (meta.Contains("Ultimatum", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Ultimatum", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("PlayerSummoned", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("Minion", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("Totem", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("Daemon", StringComparison.OrdinalIgnoreCase))
                return false;

            if (IsEnvironmentalLoreObject(name, meta))
                return false;

            if (IsInZoneQuestOrLeagueNpc(obj) || IsLeagueEncounterMarker(obj))
                return true;

            // Explicitly exclude optional / league / arena mechanics from campaign quest priority
            if (obj.IsBreach || obj.IsAflictionInitiator ||
                meta.Contains("Checkpoint", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Checkpoint", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("Waypoint", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Waypoint", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("Ritual", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Ritual", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("Essence", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("Monolith", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("Expedition2", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Expedition2", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("RuneEncounter", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Ballista", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("Ballista", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Hourglass", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("Hourglass", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("FlaskRefillWell", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Well", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("Strongbox", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Strongbox", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (IsStateMachineActivated(obj))
                return false;

            if (IsMemorialGateLockedNow(name, meta))
                return false;

            return IsAct6DreamCocoon(LokiPoe.CurrentWorldArea?.Id, name, meta) ||
                   name.Contains("Stone Altar", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("KeyPedestal", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Summon Alva", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Summon Cedrus", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("SummonAlly", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("Generator", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("MachinariumGeneratorButton", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Corruption Altar", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("VaalCorruptionAltar", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("CorruptionAltar", StringComparison.OrdinalIgnoreCase) ||
                   IsGenericLever(name, meta) ||
                   name.Contains("Ancient Seal", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("RunicSeal", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Canal Mechanism", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Relic Altar", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Runic Seal", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("TreeOfSoulsNailStake", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Psalm of Madness", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("GargoyleGlyph", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Tree of Souls", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("TreeOfSouls", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Una's Lute", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Renly's Tools", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Blacksmith's Chest", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Smithing Tools", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("QuestChests", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Memorial Gate", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("MemorialGate", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("FlowingMetal_StartButton", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Vaal Beacon", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Precursor Beacon", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("TowerCompletion", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("CryptSecretDoorSwitch", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("PrecursorBeacon", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Sisters of Garukhan", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("Garukhan", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Elemental Offering", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Offering of Fire", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Offering of Ice", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Offering of Lightning", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Flameskin", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Sacrificial Altar", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Dead Man's Chest", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Matiki", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Goddess of Justice", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Silent Hall", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Pay Your Respects", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Morning Bell", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Evening Bell", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Ancient Monument", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Elder Madox", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Molten One's Gift", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Orbala's Pillar", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Seven Pillars", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Weapon Rack", StringComparison.OrdinalIgnoreCase);
        }

        internal static bool TryFindPriorityQuestInteractable(
            Vector2i myPos,
            float maxDist,
            IReadOnlyList<CombatTask.ClosedBlockageSnapshot> closedBlockages,
            out NetworkObject bestObj)
        {
            bestObj = null;
            if (!LokiPoe.IsInGame || LokiPoe.Me == null || IsUltimatumArea())
                return false;

            try
            {
                SyncAreaHash(LokiPoe.LocalData.AreaHash);
            }
            catch { }

            int bestFloatingRank = int.MaxValue;
            float bestDist = float.MaxValue;

            foreach (var o in LokiPoe.ObjectManager.Objects)
            {
                try
                {
                    if (o == null || !o.IsValid || !o.IsTargetable)
                        continue;
                    if (o is Chest ch && (ch.IsOpened || ch.IsLocked))
                        continue;

                    int id = o.Id;
                    if (_blacklistedIds.Contains(id) || IsTemporarilyUnreachable(id) ||
                        _permanentlyActivatedCheckpoints.Contains(id) || BlockedDoorTracker.Contains(id))
                        continue;

                    float dist = o.Distance;
                    if (dist > maxDist)
                        continue;

                    bool hasFloatingIcon = o.HasNpcFloatingIcon;
                    if (hasFloatingIcon && _npcThrottle.TryGetValue(id, out var nsw) && nsw.ElapsedMilliseconds < 5000)
                        continue;

                    if (!IsHighPriorityCampaignQuestMechanism(o))
                        continue;

                    Vector2i oPos = o.Position;
                    if (CombatTask.IsBlockedByClosedBlockage(myPos, oPos, closedBlockages))
                        continue;

                    Vector2i walkPos = ExilePather.IsWalkable(oPos)
                        ? oPos
                        : ExilePather.FastWalkablePositionFor(oPos, 25, true);
                    if (walkPos == Vector2i.Zero)
                        walkPos = oPos;
                    if (!ExilePather.PathExistsBetween(myPos, walkPos))
                        continue;

                    int floatingRank = hasFloatingIcon ? 0 : 1;
                    if (floatingRank < bestFloatingRank || (floatingRank == bestFloatingRank && dist < bestDist))
                    {
                        bestFloatingRank = floatingRank;
                        bestDist = dist;
                        bestObj = o;
                    }
                }
                catch (InvalidDataException)
                {
                    continue;
                }
            }

            return bestObj != null;
        }

        // exCore2/WhereTheWispsAt pattern: verify StateMachineComponent does not already report "activated" == 1
        public static bool IsRealAbyssNodeMetadata(string metadata)
        {
            return !string.IsNullOrEmpty(metadata) &&
                   metadata.Contains("AbyssNode", StringComparison.OrdinalIgnoreCase) &&
                   !Poe2RadarLandmarkScanner.IsExcludedSleepingPoiMetadata(metadata);
        }

        internal static bool IsStateMachineActivated(NetworkObject obj)
        {
            try
            {
                var sm = obj?.Components?.StateMachineComponent;
                if (sm == null) return false;
                var states = sm.StageStates;
                if (states != null)
                {
                    string meta = obj?.Metadata ?? string.Empty;
                    string name = obj?.Name ?? string.Empty;

                    // PoE2 Expedition encounters: stage 6 is "Monsters defeated, reward chest ready to claim!"
                    if (meta.Contains("Expedition2", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("Expedition2", StringComparison.OrdinalIgnoreCase) ||
                        meta.Contains("RuneEncounter", StringComparison.OrdinalIgnoreCase))
                    {
                        var actSt = states.FirstOrDefault(s => s != null && s.Name.Equals("activated", StringComparison.OrdinalIgnoreCase));
                        if (actSt != null && actSt.Value == 6)
                        {
                            return false; // Reward chest ready to claim!
                        }
                    }

                    // PoE2 Map Boss Precursor Relay (AtlasPointDoodad): active=0 while boss is alive (locked), active=1 when boss dies (ready to click for Atlas point!), active=2 after claimed.
                    if (meta.Contains("AtlasPointDoodad", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("Precursor Relay", StringComparison.OrdinalIgnoreCase))
                    {
                        var actSt = states.FirstOrDefault(s => s != null &&
                            (s.Name.Equals("active", StringComparison.OrdinalIgnoreCase) ||
                             s.Name.Equals("activated", StringComparison.OrdinalIgnoreCase)));
                        if (actSt != null)
                        {
                            return actSt.Value == 0 || actSt.Value >= 2;
                        }
                    }

                    foreach (var st in states)
                    {
                        if (st != null &&
                            (st.Name.Equals("activated", StringComparison.OrdinalIgnoreCase) ||
                             st.Name.Equals("activate", StringComparison.OrdinalIgnoreCase) ||
                             st.Name.Equals("active", StringComparison.OrdinalIgnoreCase) ||
                             st.Name.Equals("is_activated", StringComparison.OrdinalIgnoreCase) ||
                             st.Name.Equals("checkpoint_state", StringComparison.OrdinalIgnoreCase) ||
                             st.Name.Equals("used", StringComparison.OrdinalIgnoreCase) ||
                             st.Name.Equals("completed", StringComparison.OrdinalIgnoreCase) ||
                             st.Name.Equals("opened", StringComparison.OrdinalIgnoreCase) ||
                             st.Name.Equals("pulled", StringComparison.OrdinalIgnoreCase) ||
                             st.Name.Equals("interacted", StringComparison.OrdinalIgnoreCase) ||
                             st.Name.Equals("interaction_state", StringComparison.OrdinalIgnoreCase) ||
                             st.Name.Equals("encounter_state", StringComparison.OrdinalIgnoreCase) ||
                             st.Name.Equals("current_state", StringComparison.OrdinalIgnoreCase) ||
                             st.Name.Equals("water_level", StringComparison.OrdinalIgnoreCase)) &&
                            st.Value >= 1)
                        {
                            return true;
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        // exCore2/Radar/targets.json, syrairc/ExileCampaigns2, & ExiledBot2 v0.11.0b priority interactive objects (Checkpoints, Wells, Tower Beacons, Levers, Ancient Gateway)
        private static bool IsFracturingMirrorOrShard(NetworkObject o)
        {
            if (o == null || o is Monster || o is WorldItem || o is AreaTransition)
                return false;
            string meta = o.Metadata ?? string.Empty;
            string name = o.Name ?? string.Empty;
            if (meta.Contains("Daemon", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("DeliriumInitiator", StringComparison.OrdinalIgnoreCase))
                return false;
            return meta.Contains("Fracturing", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Fracturing", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("MirrorShard", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Mirror Shard", StringComparison.OrdinalIgnoreCase) ||
                   ((meta.Contains("LeagueAffliction", StringComparison.OrdinalIgnoreCase) ||
                     meta.Contains("Delirium", StringComparison.OrdinalIgnoreCase)) &&
                    (meta.Contains("Shard", StringComparison.OrdinalIgnoreCase) ||
                     meta.Contains("Mirror", StringComparison.OrdinalIgnoreCase) ||
                     meta.Contains("Pool", StringComparison.OrdinalIgnoreCase)));
        }

        public static bool IsPriorityInteractiveWorldObject(NetworkObject obj)
        {
            if (obj == null || obj is Player || obj is WorldItem || obj is AreaTransition)
                return false;

            if (obj is Monster m)
            {
                if (!m.IsValid || !m.IsTargetable || !m.IsImprisoned)
                    return false;
                string mMeta = m.Metadata ?? string.Empty;
                return mMeta.Contains("Essence", StringComparison.OrdinalIgnoreCase) ||
                       m.Auras.Any(a => a != null && (a.InternalName ?? string.Empty).Contains("essence", StringComparison.OrdinalIgnoreCase));
            }

            if (obj.IsBreach || obj.IsAflictionInitiator || obj is AbyssWellOfSouls)
                return true;

            string meta = obj.Metadata ?? string.Empty;
            string name = obj.Name ?? string.Empty;

            if (IsMemorialGateLockedNow(name, meta))
                return false;

            return IsPriorityInteractiveMetadataOrName(name, meta);
        }

        public static bool IsLockedMemorialGateForCemeteryStage(
            string areaId,
            string areaName,
            string objName,
            string objMeta,
            bool readyForMemorialGate)
        {
            if (readyForMemorialGate)
                return false;

            string aid = areaId ?? string.Empty;
            string aname = areaName ?? string.Empty;
            bool inCemetery = aid.Contains("g1_7", StringComparison.OrdinalIgnoreCase) ||
                              aname.Contains("cemetery", StringComparison.OrdinalIgnoreCase);
            if (!inCemetery)
                return false;

            string n = objName ?? string.Empty;
            string m = objMeta ?? string.Empty;
            return n.Contains("Memorial Gate", StringComparison.OrdinalIgnoreCase) ||
                   m.Contains("MemorialGate", StringComparison.OrdinalIgnoreCase) ||
                   m.Contains("GraveyardArenaDoor", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsMemorialGateLockedNow(string objName, string objMeta)
        {
            string n = objName ?? string.Empty;
            string m = objMeta ?? string.Empty;
            if (!n.Contains("Memorial Gate", StringComparison.OrdinalIgnoreCase) &&
                !m.Contains("MemorialGate", StringComparison.OrdinalIgnoreCase) &&
                !m.Contains("GraveyardArenaDoor", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            try
            {
                string areaId = LokiPoe.CurrentWorldArea?.Id ?? string.Empty;
                string areaName = LokiPoe.CurrentWorldArea?.Name ?? string.Empty;
                Poe2CampaignSpeedrunRouter.GetCemeteryProgressionStage(
                    out bool _, out bool _, out bool readyForMemorialGate);
                return IsLockedMemorialGateForCemeteryStage(areaId, areaName, n, m, readyForMemorialGate);
            }
            catch
            {
                return false;
            }
        }

        public static bool IsPriorityInteractiveMetadataOrName(string name, string meta)
        {
            string n = name ?? string.Empty;
            string m = meta ?? string.Empty;

            // Runic Seals in The Grelwood (TreeOfSoulsNailStake1/2/3) - activated with Runed Spikes!
            if (m.Contains("TreeOfSoulsNailStake", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Runic Seal", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // Psalm of Madness (GargoyleGlyph) in Ogham Manor - awakens Candlemass, the Living Rite (+20 Max Life)
            if (m.Contains("GargoyleGlyph", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Psalm of Madness", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // Humming Pearl / Giant Clam in Singing Caverns (G4_3_2)
            if (m.Contains("CoveTreasure", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Pearl", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Pearl", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Clam", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // Well of Passing (TOTA_Bowl) in Eye of Hinekora (G4_4_1)
            if (m.Contains("TOTA_Bowl", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Well of Passing", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // Act 5 Oriath Harbour (G5_1): Stranded Man (CedrusCrossInteract)
            if (m.Contains("CedrusCrossInteract", StringComparison.OrdinalIgnoreCase) ||
                n.Equals("Stranded Man", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // Act 5 The Grand Arena (G5_6): BossElevatorTransition ("Arena")
            if (m.Contains("BossElevatorTransition", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (m.Contains("Checkpoint", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Checkpoint", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("RitualRuneObject", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("CanopyRitualAltar", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Ritual Altar", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Ritual", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Waypoint", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Waypoint", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Expedition2", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Expedition2", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("RuneEncounter", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("RuneEncounter", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Obelisk", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Obelisk", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Rust", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Rust", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Runestone", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Runestone", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Summon", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Summon", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Una", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Una", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("The Hooded One", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("HoodedOne", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Tree of Souls", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("TreeOfSouls", StringComparison.OrdinalIgnoreCase) ||
                n.Equals("Well", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("FlaskRefillWell", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("GallowsTutorialChest2", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Beacon", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("TowerCompletion", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Monolith", StringComparison.OrdinalIgnoreCase) ||
                (m.Contains("StoneCircle/Objects/RuneRock", StringComparison.OrdinalIgnoreCase) &&
                 !m.Contains("Controller", StringComparison.OrdinalIgnoreCase)) ||
                n.Contains("Runed Monolith", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Essence", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Ancient Seal", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("RunicSeal", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Memorial Gate", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("MemorialGate", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Embattled Trove", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Tomb_Landmark", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Waterways Lever", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Canal Mechanism", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Relic Altar", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Corruption Altar", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("VaalCorruptionAltar", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("CorruptionAltar", StringComparison.OrdinalIgnoreCase) ||
                n.Equals("Generator", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("MachinariumGeneratorButton", StringComparison.OrdinalIgnoreCase) ||
                IsGenericLever(n, m) ||
                n.Contains("Una's Lute", StringComparison.OrdinalIgnoreCase) ||
                // Act 1-4 & Interludes Campaign Speedrun Quest / Permanent Stat Objects
                n.Contains("Blacksmith's Chest", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Smithing Tools", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Renly's Tools", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Weapon Rack", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Candlemass", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Sisters of Garukhan", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Garukhan", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Elemental Offering", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Offering of Fire", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Offering of Ice", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Offering of Lightning", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Soul Core", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Stone Altar", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Flameskin", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Sacrificial Altar", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Petrified Pirate", StringComparison.OrdinalIgnoreCase) ||
                // Strafeous/ExileCore2-MedallionTracker — Vaal Temple Incursion Medallions
                n.Contains("Juatalotli", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Quipolatl", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Xopec", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Estazunti", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Zantipi", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Hayoxi", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Uromoti", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Azcapa", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Puhuarte", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Corpse Nest", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Flayed Sailor", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Dead Man's Chest", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Matiki", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Goddess of Justice", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Voltaxic Spire", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Silent Hall", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Pay Your Respects", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Morning Bell", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Evening Bell", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Ancient Monument", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Elder Madox", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Molten One's Gift", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Orbala's Pillar", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Seven Pillars", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Vaal Beacon", StringComparison.OrdinalIgnoreCase) ||
                // ExiledBot2 v0.11.0b interactive levers, boss rewards, and Ancient Gateway mechanisms
                m.Contains("AtlasPointDoodad", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Precursor Relay", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("BossLeaguePrecursorBeacon", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("BossChainAnchor", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("FlowingMetal_StartButton", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("PrisonLever", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("TortureLever", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("DoorLever", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("CryptSecretDoorSwitch", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("LiftLower_Transition", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("BossPlatformLever", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("PrecursorBeacon", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("SummonDoryani", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("DoryaniMapCorruptedBoss", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("MirrorKalandraPrimer", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("SimulacrumEscalationShard", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("SimulacrumEndMirror", StringComparison.OrdinalIgnoreCase) ||
                // Boss Arena Interactive Mechanisms (The Prisoner Mounted Ballistas & Zarokh Time Hourglass)
                n.Contains("Ballista", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Ballista", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("MountedBallista", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("ArenaBallista", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Hourglass", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Hourglass", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Megalith", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Megalith", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("RuneMarker", StringComparison.OrdinalIgnoreCase) ||
                // Missing R2 POIs: WellOfSouls, Anomaly Map Beacons, Sacred Bloom, AbyssNode, generic Altars & Bells
                m.Contains("WellOfSouls", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("AbyssWellOfSouls", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Well of Souls", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Karui Beacon", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("KaruiBeacon", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Temporal Tether", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("TemporalTether", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Hengestone", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Hengestone", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Sacred Bloom", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("SacredBloom", StringComparison.OrdinalIgnoreCase) ||
                IsRealAbyssNodeMetadata(m) ||
                n.Contains("Altar", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Altar", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Bell", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Bell", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            return false;
        }

        /// <summary>
        /// Decision 3: Strict long-detour (<= 160f + PathExistsBetween) whitelist during campaign speedruns:
        /// Quest items, Uncut Gems, Uniques, Trial keys, Socketables/Maps, and >= Alchemy/Regal/Exalt/Chaos currency.
        /// Excludes Gold, Scrolls, Transmutes/Augments, Shards, and ordinary Rares (which stay <= 22f opportunistic).
        /// </summary>
        private static bool IsLongDetourSpeedrunDrop(Item item)
        {
            if (item == null) return false;
            if (AutoIdentifyAndEquipTask.IsStalePriorActQuestItem(item)) return false;
            if (item.Rarity == Rarity.Unique) return true;
            if (item.Rarity == Rarity.Rare && LokiPoe.Me != null && LokiPoe.Me.Level <= 68)
            {
                string rCls = item.Class ?? string.Empty;
                if (Poe2LootTriageEngine.IsWitchEquipCandidate(item) ||
                    rCls.Contains("Ring", StringComparison.OrdinalIgnoreCase) ||
                    rCls.Contains("Amulet", StringComparison.OrdinalIgnoreCase) ||
                    rCls.Contains("Belt", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            string name = item.FullName ?? item.Name ?? string.Empty;
            string cls = item.Class ?? string.Empty;
            string meta = item.Metadata ?? string.Empty;

            if (cls.Contains("Quest", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("Quest", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Uncut", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Uncut", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Soul Core", StringComparison.OrdinalIgnoreCase) ||
                Poe2LootTriageEngine.IsSocketableOrRuneItem(name, cls, meta) ||
                cls.Contains("Map", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Waystone", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Tablet", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Ultimatum", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Djinn Barya", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Omen", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Omen", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (cls.Contains("Currency", StringComparison.OrdinalIgnoreCase))
            {
                if (name.Contains("Shard", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Scroll", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Transmutation", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Augmentation", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
                return name.Contains("Mirror", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Divine", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Exalted", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Chaos", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Alchemy", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Regal", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Vaal", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Chance", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Jeweller", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Gemcutter", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Artificer", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Glassblower", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Annulment", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Fracturing", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Omen", StringComparison.OrdinalIgnoreCase);
            }

            return false;
        }

        private static bool HasEmptyEquippedFlask()
        {
            try
            {
                var flasks = LokiPoe.InGameState.QuickFlaskHud.InventoryControl?.Inventory?.Items
                             ?? LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Flasks)?.Items;
                if (flasks == null)
                    return false;
                foreach (var f in flasks)
                {
                    if (f == null || !f.IsValid)
                        continue;
                    string cls = f.Class ?? string.Empty;
                    if (!cls.Contains("LifeFlask", StringComparison.OrdinalIgnoreCase) &&
                        !cls.Contains("ManaFlask", StringComparison.OrdinalIgnoreCase) &&
                        !cls.Contains("Life Flask", StringComparison.OrdinalIgnoreCase) &&
                        !cls.Contains("Mana Flask", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    if (f.ChargesPerUse > 0 && f.CurrentCharges < f.ChargesPerUse)
                        return true;
                }
            }
            catch { }
            return false;
        }

        public static bool HasNearbyLootableWorldItem(float maxDistance = 60f)
        {
            try
            {
                var s = ForbiddenRitesSettings.Instance;
                foreach (var w in LokiPoe.ObjectManager.GetObjectsByType<WorldItem>())
                {
                    if (w == null || !w.IsValid || !w.IsTargetable || w.Distance > maxDistance)
                        continue;
                    if (_blacklistedIds.Contains(w.Id) || w.Item == null)
                        continue;

                    string wName = w.Item.FullName ?? w.Item.Name ?? string.Empty;
                    bool isGoldPile = string.Equals(wName.Trim(), "Gold", StringComparison.OrdinalIgnoreCase) ||
                                      ((w.Item.Metadata ?? string.Empty).Contains("GoldCoin", StringComparison.OrdinalIgnoreCase));
                    if (isGoldPile)
                        continue;

                    bool hasLabel = false;
                    try { hasLabel = w.HasVisibleHighlightLabel; } catch { hasLabel = false; }
                    if ((hasLabel || IsAlwaysLootableEvenWhenLabelHidden(w.Item)) && ShouldPickUpItem(w.Item, s))
                        return true;
                }
            }
            catch { }
            return false;
        }

        public static bool IsAlwaysLootableEvenWhenLabelHidden(Item item)
        {
            if (item == null || !item.IsValid)
                return false;
            return IsHighPriorityGroundDrop(item);
        }

        private static bool IsHighPriorityGroundDrop(Item item)
        {
            if (item == null) return false;
            string name = item.FullName ?? item.Name ?? string.Empty;
            string cls = item.Class ?? string.Empty;
            string meta = item.Metadata ?? string.Empty;
            // Never register Gold piles or Scroll of Wisdom for long-range MechanicTracker GroundLoot backtracking
            if (string.Equals(name.Trim(), "Gold", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name.Trim(), "Scroll of Wisdom", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("GoldCoin", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            if (AutoIdentifyAndEquipTask.IsStalePriorActQuestItem(item)) return false;
            if (item.Rarity == Rarity.Unique) return true;
            if (item.Rarity == Rarity.Rare && LokiPoe.Me != null && LokiPoe.Me.Level <= 68)
            {
                string rCls = item.Class ?? string.Empty;
                if (Poe2LootTriageEngine.IsWitchEquipCandidate(item) ||
                    rCls.Contains("Ring", StringComparison.OrdinalIgnoreCase) ||
                    rCls.Contains("Amulet", StringComparison.OrdinalIgnoreCase) ||
                    rCls.Contains("Belt", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return cls.Contains("Quest", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("Quest", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Uncut", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Uncut", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Currency", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Socketable", StringComparison.OrdinalIgnoreCase) ||
                   Poe2LootTriageEngine.IsSocketableOrRuneItem(name, cls, meta) ||
                   cls.Contains("Jewel", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Relic", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Charm", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("TowerAugment", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Map", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Waystone", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Tablet", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Ultimatum", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Djinn Barya", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Logbook", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Essence", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("Essence", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Omen", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Omen", StringComparison.OrdinalIgnoreCase);
        }

        internal static double EstimateItemExValue(Item item)
        {
            if (item == null)
                return 0;

            if (item.Rarity == Rarity.Unique)
            {
                var uniqueEntry = Poe2LootTriageEngine.ResolveUniqueByRenderArt(item);
                return uniqueEntry != null ? Math.Max(0, uniqueEntry.CurrentPriceEx) : 0;
            }

            string name = item.FullName ?? item.Name ?? string.Empty;
            string cls = item.Class ?? string.Empty;
            int stack = Math.Max(1, item.StackCount);

            // Live currency rates via Poe2AutoCraftingEngine (backed by LiveCurrencyRates.json with sane fallbacks)
            if (name.Equals("Mirror of Kalandra", StringComparison.OrdinalIgnoreCase)) return Poe2AutoCraftingEngine.GetCurrencyExaltRate("Mirror of Kalandra", 250000.0) * stack;
            if (name.Equals("Divine Orb", StringComparison.OrdinalIgnoreCase)) return Poe2AutoCraftingEngine.GetCurrencyExaltRate("Divine Orb", 380.0) * stack;
            if (name.Equals("Exalted Orb", StringComparison.OrdinalIgnoreCase)) return 1.0 * stack;
            if (name.Equals("Chaos Orb", StringComparison.OrdinalIgnoreCase)) return Poe2AutoCraftingEngine.GetCurrencyExaltRate("Chaos Orb", 33.5) * stack;
            if (name.Equals("Perfect Jeweller's Orb", StringComparison.OrdinalIgnoreCase)) return Poe2AutoCraftingEngine.GetCurrencyExaltRate("Perfect Jeweller's Orb", 60.0) * stack;
            if (name.Equals("Greater Jeweller's Orb", StringComparison.OrdinalIgnoreCase)) return Poe2AutoCraftingEngine.GetCurrencyExaltRate("Greater Jeweller's Orb", 8.0) * stack;
            if (name.Equals("Lesser Jeweller's Orb", StringComparison.OrdinalIgnoreCase)) return Poe2AutoCraftingEngine.GetCurrencyExaltRate("Lesser Jeweller's Orb", 2.0) * stack;
            if (name.Equals("Perfect Exalted Orb", StringComparison.OrdinalIgnoreCase)) return Poe2AutoCraftingEngine.GetCurrencyExaltRate("Perfect Exalted Orb", 8.0) * stack;
            if (name.Equals("Greater Exalted Orb", StringComparison.OrdinalIgnoreCase)) return Poe2AutoCraftingEngine.GetCurrencyExaltRate("Greater Exalted Orb", 3.0) * stack;
            if (name.Equals("Perfect Chaos Orb", StringComparison.OrdinalIgnoreCase)) return Poe2AutoCraftingEngine.GetCurrencyExaltRate("Perfect Chaos Orb", 60.0) * stack;
            if (name.Equals("Greater Chaos Orb", StringComparison.OrdinalIgnoreCase)) return Poe2AutoCraftingEngine.GetCurrencyExaltRate("Greater Chaos Orb", 15.0) * stack;
            if (name.Equals("Orb of Annulment", StringComparison.OrdinalIgnoreCase)) return Poe2AutoCraftingEngine.GetCurrencyExaltRate("Orb of Annulment", 12.0) * stack;
            if (name.Equals("Orb of Chance", StringComparison.OrdinalIgnoreCase)) return Poe2AutoCraftingEngine.GetCurrencyExaltRate("Orb of Chance", 4.0) * stack;
            if (name.Equals("Vaal Orb", StringComparison.OrdinalIgnoreCase)) return Poe2AutoCraftingEngine.GetCurrencyExaltRate("Vaal Orb", 8.0) * stack;
            if (name.Equals("Gemcutter's Prism", StringComparison.OrdinalIgnoreCase)) return Poe2AutoCraftingEngine.GetCurrencyExaltRate("Gemcutter's Prism", 2.0) * stack;
            if (name.Equals("Artificer's Orb", StringComparison.OrdinalIgnoreCase)) return Poe2AutoCraftingEngine.GetCurrencyExaltRate("Artificer's Orb", 0.5) * stack;
            if (name.Equals("Orb of Alchemy", StringComparison.OrdinalIgnoreCase)) return Poe2AutoCraftingEngine.GetCurrencyExaltRate("Orb of Alchemy", 0.5) * stack;
            if (name.Equals("Regal Orb", StringComparison.OrdinalIgnoreCase)) return Poe2AutoCraftingEngine.GetCurrencyExaltRate("Regal Orb", 0.25) * stack;
            if (name.Equals("Glassblower's Bauble", StringComparison.OrdinalIgnoreCase)) return Poe2AutoCraftingEngine.GetCurrencyExaltRate("Glassblower's Bauble", 0.5) * stack;

            // General live-rate lookup for Omens, Essences, Catalysts, Liquid/Distilled Emotions, Runes, Soul Cores, Splinters, Forgemarks, Bloodvials
            if (cls.Contains("Currency", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Omen", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Socketable", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Omen", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Essence", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Catalyst", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Emotion", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Rune", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Soul Core", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Splinter", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Forgemark", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Bloodvial", StringComparison.OrdinalIgnoreCase))
            {
                double liveRate = Poe2AutoCraftingEngine.GetCurrencyExaltRate(name, 0.0);
                if (liveRate > 0)
                    return liveRate * stack;
                if (name.Contains("Omen", StringComparison.OrdinalIgnoreCase)) return 2.0 * stack;
                if (name.Contains("Forgemark", StringComparison.OrdinalIgnoreCase) || name.Contains("Bloodvial", StringComparison.OrdinalIgnoreCase)) return 1.5 * stack;
                if (name.Contains("Splinter", StringComparison.OrdinalIgnoreCase)) return 0.25 * stack;
                return 0.5 * stack;
            }

            if (cls.Contains("Waystone", StringComparison.OrdinalIgnoreCase) || name.Contains("Waystone", StringComparison.OrdinalIgnoreCase))
            {
                int tier = WaystoneManager.GetWaystoneTier(item);
                return (tier >= 15 ? 3.0 : (tier >= 10 ? 1.0 : 0.35)) * stack;
            }
            if (cls.Contains("Tablet", StringComparison.OrdinalIgnoreCase) || name.Contains("Tablet", StringComparison.OrdinalIgnoreCase))
                return 1.5 * stack;
            if (name.Contains("Uncut Spirit Gem", StringComparison.OrdinalIgnoreCase))
                return 2.0 * stack;
            if (name.Contains("Uncut Skill Gem", StringComparison.OrdinalIgnoreCase) || name.Contains("Uncut Support Gem", StringComparison.OrdinalIgnoreCase))
                return (item.ItemLevel >= 75 ? 1.5 : 0.3) * stack;
            if (name.Contains("Exalted", StringComparison.OrdinalIgnoreCase)) return 1.0 * stack;
            if (name.Contains("Divine", StringComparison.OrdinalIgnoreCase)) return 50.0 * stack;

            return 0;
        }

        public static float ComputeMechanicReturnMaxDist(
            string kind,
            bool isEndgameMap,
            bool isLongRangeMapPriority,
            bool frontierExhausted,
            bool isMapLeaguePoi,
            bool rushObjectives)
        {
            if (isEndgameMap)
                return (isLongRangeMapPriority || frontierExhausted) ? 2500f : (isMapLeaguePoi ? 650f : 350f);

            if (string.Equals(kind, "SpecialChest", StringComparison.OrdinalIgnoreCase))
                return rushObjectives ? 120f : 180f;

            return 450f;
        }

        public static bool ShouldSkipScrollOfWisdomLoot(int heldWisdomCount, bool isEndgameRich)
        {
            return heldWisdomCount >= (isEndgameRich ? 15 : 20);
        }

        internal static bool ShouldPickUpItem(Item item, ForbiddenRitesSettings s)
        {
            if (item == null)
                return false;

            string name = item.FullName ?? item.Name ?? string.Empty;
            string cls = item.Class ?? string.Empty;
            string meta = item.Metadata ?? string.Empty;
            bool isEndgameAreaForLoot = LokiPoe.CurrentWorldArea != null &&
                (LokiPoe.CurrentWorldArea.IsMap || AtlasProgressionService.IsEndgameLeagueSubArea(LokiPoe.CurrentWorldArea));
            bool isRushPastLv18 = s != null && s.RushObjectives &&
                LokiPoe.Me != null && LokiPoe.Me.Level > 18 &&
                !isEndgameAreaForLoot;
            bool endgameRichSkipWhiteBlueGear = false;
            try
            {
                endgameRichSkipWhiteBlueGear =
                    (isEndgameAreaForLoot || AtlasProgressionService.IsEndgameUnlocked()) &&
                    LokiPoe.InstanceInfo.PlayerGolds >= 25_000;
            }
            catch { }

            int playerLevel = 1;
            try { if (LokiPoe.Me != null) playerLevel = LokiPoe.Me.Level; } catch { }

            // 0. Never manually click Gold (PoE2 auto-loots on walk-over).
            if (name.Equals("Gold", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("GoldCoin", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            // 0a. Loot Hygiene: cap Scroll of Wisdom stacks in all acts & skip low-tier Uncut Gems once >= Lv 65 in Endgame
            if (name.Equals("Scroll of Wisdom", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var mainInv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main);
                    int heldWisdom = mainInv?.Items?
                        .Where(i => i != null && i.IsValid &&
                                    string.Equals(i.Name, "Scroll of Wisdom", StringComparison.OrdinalIgnoreCase))
                        .Sum(i => Math.Max(1, i.StackCount)) ?? 0;
                    if (ShouldSkipScrollOfWisdomLoot(heldWisdom, endgameRichSkipWhiteBlueGear))
                        return false;
                }
                catch { }
            }

            bool isUncutGem = name.Contains("Uncut", StringComparison.OrdinalIgnoreCase) ||
                              cls.Contains("Uncut", StringComparison.OrdinalIgnoreCase);
            if (isUncutGem && playerLevel >= 65 && endgameRichSkipWhiteBlueGear)
            {
                bool isSupport = cls.Contains("Support", StringComparison.OrdinalIgnoreCase) ||
                                 name.Contains("Support", StringComparison.OrdinalIgnoreCase);
                bool isLineage = name.Contains("Lineage", StringComparison.OrdinalIgnoreCase) ||
                                 item.Rarity == Rarity.Unique;
                int gemTier = item.ItemLevel;
                if (isSupport)
                {
                    if (!isLineage && gemTier > 0 && gemTier < 4)
                        return false;
                }
                else
                {
                    if (gemTier > 0 && gemTier < 18)
                        return false;
                }
            }

            if (AutoIdentifyAndEquipTask.IsStalePriorActQuestItem(item))
                return false;

            // 1. Quest Items, Uncut Gems, Currency, Socketables (Runes / Soul Cores / Talismans), Waystones, Tablets, Relics, Ultimatums, Exotic/Chance Bases, & Special Keys
            if (cls.Contains("Quest", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("Quest", StringComparison.OrdinalIgnoreCase) ||
                isUncutGem ||
                cls.Contains("Gem", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Currency", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Socketable", StringComparison.OrdinalIgnoreCase) ||
                Poe2LootTriageEngine.IsSocketableOrRuneItem(name, cls, meta) ||
                cls.Contains("Jewel", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Relic", StringComparison.OrdinalIgnoreCase) ||
                (cls.Contains("Charm", StringComparison.OrdinalIgnoreCase) &&
                 (item.Rarity == Rarity.Unique || name.Contains("Golden Charm", StringComparison.OrdinalIgnoreCase) || name.Contains("Rite of Passage", StringComparison.OrdinalIgnoreCase))) ||
                cls.Contains("Map", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("TowerAugment", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Waystone", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Tablet", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Ultimatum", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Djinn Barya", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Logbook", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Essence", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("Essence", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Omen", StringComparison.OrdinalIgnoreCase) ||
                cls.Contains("Omen", StringComparison.OrdinalIgnoreCase) ||
                Poe2LootTriageEngine.IsHighValueSpecialDrop(name, cls, meta) ||
                ((!isRushPastLv18 || item.Rarity >= Rarity.Rare) && Poe2LootTriageEngine.IsExoticOrChanceBase(item)))
            {
                return true;
            }

            // 2. Uniques (StashUnid protection + RenderArt + poe2scout Exalted Orb check) & Gear Rares
            if (item.Rarity == Rarity.Unique)
            {
                if (Poe2LootTriageEngine.IsStashUnidUnique(item))
                    return true;

                if (s != null && s.EnablePhilter2UniqueFilter && !s.LootJunkUniquesForChanceShards)
                {
                    var uniqueEntry = Poe2LootTriageEngine.ResolveUniqueByRenderArt(item);
                    if (uniqueEntry != null && uniqueEntry.CurrentPriceEx < s.MinUniqueExaltValue)
                        return false;
                }
                return true;
            }

            // 3. Socketed or Quality items (Salvage Bench -> Artificer's Orb / Armourer's Scrap / Arcanist's Etcher)
            // Decision 3 & Endgame Rich Filter: Past Lv 18 when RushObjectives = true OR in Endgame with >=25k Gold, skip bulky (>2 cells) or off-class martial salvage
            if (item.SocketCount > 0 || item.Quality > 0)
            {
                if ((isRushPastLv18 || endgameRichSkipWhiteBlueGear) && item.Rarity < Rarity.Rare)
                {
                    bool keepForCampaignWeakSlot = !isEndgameAreaForLoot &&
                        Poe2AutoCraftingEngine.IsCampaignWeakSlotCraftCandidate(item, s);
                    int cellArea = Math.Max(1, item.Size.X * item.Size.Y);
                    if (!keepForCampaignWeakSlot &&
                        (cellArea > 2 || Poe2LootTriageEngine.IsOffClassMartialWeapon(item) || (endgameRichSkipWhiteBlueGear && item.SocketCount == 0 && item.Quality < 10)))
                        return false;
                }
                return true;
            }

            // Reject 0-socket, 0-quality off-class martial weapons UNLESS Gold-gated cross-build Rare identification is active
            if (Poe2LootTriageEngine.IsOffClassMartialWeapon(item))
            {
                if (!(item.Rarity == Rarity.Rare &&
                      Poe2LootTriageEngine.IsCrossBuildIdentifyCandidate(item, LokiPoe.Me?.Level ?? 1, LokiPoe.InstanceInfo.PlayerGolds)))
                {
                    return false;
                }
            }

            if (item.Rarity == Rarity.Rare)
            {
                if (isEndgameAreaForLoot && endgameRichSkipWhiteBlueGear)
                {
                    if (cls.Contains("Ring", StringComparison.OrdinalIgnoreCase) ||
                        cls.Contains("Amulet", StringComparison.OrdinalIgnoreCase) ||
                        cls.Contains("Belt", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }

                    int lootPlayerLvl = LokiPoe.Me?.Level ?? 1;
                    uint lootPlayerGold = LokiPoe.InstanceInfo.PlayerGolds;
                    if (Poe2LootTriageEngine.IsCrossBuildIdentifyCandidate(item, lootPlayerLvl, lootPlayerGold))
                        return true;

                    if (!Poe2LootTriageEngine.IsWitchEquipCandidate(item))
                        return false;

                    int rareArea = Math.Max(1, item.Size.X * item.Size.Y);
                    int minLootIlvl = lootPlayerLvl >= 80 ? 78 : Math.Max(62, lootPlayerLvl - 5);
                    return item.ItemLevel == 0 ||
                           item.ItemLevel >= minLootIlvl ||
                           (item.ItemLevel >= 75 && rareArea <= 4);
                }
                return true;
            }

            // 4. Witch Caster & Weak-Slot Bases (Wands, Sceptres, Focuses, Spirit/Caster Amulets & Rings, or weak-slot craft bases)
            if (!endgameRichSkipWhiteBlueGear &&
                ((!isRushPastLv18 &&
                  (cls.Contains("Wand", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Sceptre", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Focus", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Amulet", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Ring", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Belt", StringComparison.OrdinalIgnoreCase))) ||
                 (!isEndgameAreaForLoot && Poe2AutoCraftingEngine.IsCampaignWeakSlotCraftCandidate(item, s))))
            {
                return true;
            }

            // 4a. Charms (PoE2 Class == "UtilityFlask"): never re-loot Normal/inferior charms once a Charm is equipped
            string itemName = item.FullName ?? item.Name ?? string.Empty;
            bool isCharm = cls.Contains("UtilityFlask", StringComparison.OrdinalIgnoreCase) ||
                           cls.Contains("Charm", StringComparison.OrdinalIgnoreCase) ||
                           itemName.Contains("Charm", StringComparison.OrdinalIgnoreCase);
            if (isCharm)
            {
                var flasksInv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Flasks);
                var equippedCharms = flasksInv?.Items?.Where(f => f != null && f.IsValid &&
                    ((f.Class ?? string.Empty).Contains("UtilityFlask", StringComparison.OrdinalIgnoreCase) ||
                     (f.Class ?? string.Empty).Contains("Charm", StringComparison.OrdinalIgnoreCase) ||
                     (f.FullName ?? f.Name ?? string.Empty).Contains("Charm", StringComparison.OrdinalIgnoreCase))).ToList()
                    ?? new List<Item>();
                int unlockedCharmSlots = AutoIdentifyAndEquipTask.GetUnlockedCharmSlotCapacity();
                if (equippedCharms.Count < unlockedCharmSlots)
                    return true;

                bool candIsCold = itemName.Contains("Sapphire Charm", StringComparison.OrdinalIgnoreCase) ||
                                  itemName.Contains("Thawing Charm", StringComparison.OrdinalIgnoreCase);
                bool hasCold = equippedCharms.Any(ec =>
                {
                    string en = ec.FullName ?? ec.Name ?? string.Empty;
                    return en.Contains("Sapphire Charm", StringComparison.OrdinalIgnoreCase) ||
                           en.Contains("Thawing Charm", StringComparison.OrdinalIgnoreCase);
                });
                if (candIsCold && !hasCold)
                    return true;
                if (item.Rarity >= Rarity.Magic)
                {
                    return equippedCharms.Any(ec => item.RequiredLevel > ec.RequiredLevel || item.Rarity > ec.Rarity);
                }
                return false;
            }

            // 4b. Flasks: in Endgame (>=25k Gold), skip Normal/Magic flasks; otherwise only pick up strictly higher tier
            if (cls.Contains("Flask", StringComparison.OrdinalIgnoreCase))
            {
                if (endgameRichSkipWhiteBlueGear && item.Rarity < Rarity.Unique)
                    return false;

                var eqFlask = AutoIdentifyAndEquipTask.GetEquippedFlask(item);
                int eqReq = eqFlask?.RequiredLevel ?? 0;
                if (item.Rarity == Rarity.Normal)
                    return item.RequiredLevel > eqReq;
                if (item.Rarity == Rarity.Magic)
                    return !item.IsIdentified ? item.RequiredLevel >= eqReq : item.RequiredLevel > eqReq;
                return false;
            }

            // 5. Early campaign magic items for Gold / Transmutation shards (capped at <= Lv 18 when RushObjectives = true)
            if (s != null && s.LootAllMagicDuringEarlyActs && item.Rarity == Rarity.Magic &&
                LokiPoe.Me != null && LokiPoe.Me.Level <= (s.RushObjectives ? 18 : 25))
                return true;

            return false;
        }

        /// <summary>
        /// Priority 3C: Automates Well of Souls / Genesis Tree / AbyssCraftingDevice (devklex/WellWise + LokiPoe.ObjectManager.WellOfSouls).
        /// </summary>
        private static async Task HandleWellOfSoulsUnveilingUiAsync()
        {
            try
            {
                if (LokiPoe.InGameState.TheGenesisTreeUi.IsOpened)
                {
                    var wombs = new[]
                    {
                        LokiPoe.InGameState.TheGenesisTreeUi.CurrencyWomb,
                        LokiPoe.InGameState.TheGenesisTreeUi.AmuletWomb,
                        LokiPoe.InGameState.TheGenesisTreeUi.RingWomb,
                        LokiPoe.InGameState.TheGenesisTreeUi.BeltWomb,
                        LokiPoe.InGameState.TheGenesisTreeUi.BreachstoneWomb
                    };

                    foreach (var womb in wombs)
                    {
                        if (womb != null && womb.CanCraft)
                        {
                            Log.InfoFormat("[LootAndInteractTask] Crafting Genesis Tree Womb (ItemLevel={0})...", womb.ItemLevel);
                            womb.Craft();
                            await Coroutine.Sleep(450);
                            return;
                        }
                    }

                    await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.TheGenesisTreeUi.IsOpened, 250, 1, "LootAndInteractTask.GenesisTreeUi");
                    return;
                }

                var well = LokiPoe.ObjectManager.WellOfSouls;
                if (well != null && well.IsValid && well.Distance <= 25f && well.IsInterfaceVisible)
                {
                    well.OpenWellOfSouls();
                    await Coroutine.Sleep(350);
                }
            }
            catch (Exception ex)
            {
                Log.DebugFormat("[LootAndInteractTask] HandleWellOfSoulsUnveilingUiAsync handled: {0}", ex.Message);
            }
        }

        /// <summary>
        /// Priority 3A: Automates Ritual Tribute Shop (LokiPoe.InGameState.RitualFavorsUi + bnc-anonymous/RitualRollRanges).
        /// Inspects offerings, buys high-value items we can afford, or defers top jackpot items when Tribute is low.
        /// </summary>
        private async Task HandleRitualFavorsShopUiAsync()
        {
            _inspectedRitualFavorsThisArea = true;
            try
            {
                if (!LokiPoe.InGameState.RitualFavorsUi.IsOpened)
                    return;

                bool rerolledOnce = false;
                for (int pagePass = 0; pagePass < 2; pagePass++)
                {
                    if (!LokiPoe.InGameState.RitualFavorsUi.IsOpened)
                        break;

                    var ctrl = LokiPoe.InGameState.RitualFavorsUi.InventoryControl;
                    var items = ctrl?.Inventory?.Items?.Where(i => i != null && i.IsValid).ToList();
                    if (pagePass == 1 && (ctrl == null || items == null || items.Count == 0))
                    {
                        // Give rerolled shop inventory a brief window to repopulate from the server
                        for (int waitIdx = 0; waitIdx < 4; waitIdx++)
                        {
                            await Coroutine.Sleep(150);
                            if (!LokiPoe.InGameState.RitualFavorsUi.IsOpened)
                                break;
                            ctrl = LokiPoe.InGameState.RitualFavorsUi.InventoryControl;
                            items = ctrl?.Inventory?.Items?.Where(i => i != null && i.IsValid).ToList();
                            if (ctrl != null && items != null && items.Count > 0)
                                break;
                        }
                    }

                    int availableTribute = LokiPoe.InstanceInfo.Ritual.Tributes;
                    if (ctrl == null || items == null || items.Count == 0 || availableTribute <= 0)
                        break;

                    ctrl.ViewItemsInInventory((inv, itm) => itm != null && itm.IsValid, () => LokiPoe.InGameState.RitualFavorsUi.IsOpened);
                    await Coroutine.Sleep(200);

                    // Reacquire control & valid items after ViewItemsInInventory so pagePass == 1 never uses stale pre-hover references
                    ctrl = LokiPoe.InGameState.RitualFavorsUi.InventoryControl;
                    items = ctrl?.Inventory?.Items?.Where(i => i != null && i.IsValid).ToList();
                    availableTribute = LokiPoe.InstanceInfo.Ritual.Tributes;
                    if (ctrl == null || items == null || items.Count == 0 || availableTribute <= 0)
                        break;

                    // Always hover/view all Ritual offerings first so GetItemTributeCostEx never returns NoTooltip for unhovered slots.
                    ctrl.ViewItemsInInventory((inv, itm) => itm != null && itm.IsValid, () => LokiPoe.InGameState.RitualFavorsUi.IsOpened);
                    await Coroutine.Sleep(250);
                    ctrl = LokiPoe.InGameState.RitualFavorsUi.InventoryControl;
                    items = ctrl?.Inventory?.Items?.Where(i => i != null && i.IsValid).ToList();
                    if (ctrl == null || items == null || items.Count == 0)
                        break;

                    // Score & sort descending so jackpots (Divine/Omen/Audience) are always bought or deferred before mid-tier buys!
                    var scored = new List<(Item Item, int Cost, bool CanAfford, double Score, bool ShouldBuy, bool ShouldDefer)>();
                    for (int viewAttempt = 0; viewAttempt < 2; viewAttempt++)
                    {
                        scored.Clear();
                        foreach (var item in items)
                        {
                            if (item == null || !item.IsValid)
                                continue;
                            var costRes = ctrl.GetItemTributeCostEx(item.LocalId, out int tributeCost, out bool canAfford);
                            if (costRes != GetItemTributeCostResult.None)
                                continue;
                            double score = Poe2LootTriageEngine.ScoreRitualFavorItem(item, tributeCost, availableTribute, out bool shouldBuyNow, out bool shouldDefer);
                            scored.Add((item, tributeCost, canAfford, score, shouldBuyNow, shouldDefer));
                        }

                        if (scored.Count == items.Count || viewAttempt > 0)
                            break;

                        ctrl.ViewItemsInInventory((inv, itm) => itm != null && itm.IsValid, () => LokiPoe.InGameState.RitualFavorsUi.IsOpened);
                        await Coroutine.Sleep(250);
                        ctrl = LokiPoe.InGameState.RitualFavorsUi.InventoryControl;
                        items = ctrl?.Inventory?.Items?.Where(i => i != null && i.IsValid).ToList();
                        if (ctrl == null || items == null || items.Count == 0)
                            break;
                    }

                    if (ctrl == null || items == null || items.Count == 0)
                        break;

                    var processedLocalIds = new HashSet<int>();

                    // Pass 1: High-priority buys (ShouldBuy / Score >= 500) and deferrals (ShouldDefer / Score >= 600)
                    foreach (var entry in scored.OrderByDescending(e => e.Score).ThenBy(e => e.Cost))
                    {
                        if (entry.Item == null || !entry.Item.IsValid)
                            continue;
                        if (entry.Score < 500.0 && !entry.ShouldBuy && !entry.ShouldDefer)
                            continue;
                        var costRes = ctrl.GetItemTributeCostEx(entry.Item.LocalId, out int tributeCost, out bool canAfford);
                        if (costRes != GetItemTributeCostResult.None)
                            continue;
                        availableTribute = LokiPoe.InstanceInfo.Ritual.Tributes;
                        var mainInv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main);
                        bool canFit = mainInv == null || mainInv.CanFitItem(entry.Item.Size);
                        if ((entry.ShouldBuy || entry.Score >= 500.0) && canAfford && availableTribute >= tributeCost && tributeCost > 0)
                        {
                            if (!canFit)
                            {
                                Log.WarnFormat("[LootAndInteractTask] Skipping Ritual buy '{0}' — insufficient inventory space.",
                                    entry.Item.FullName ?? entry.Item.Name);
                                continue;
                            }
                            Log.InfoFormat("[LootAndInteractTask] Buying Ritual Favor '{0}' (Score={1:F0}, Cost={2} Tribute)!",
                                entry.Item.FullName ?? entry.Item.Name, entry.Score, tributeCost);
                            ctrl.FastMove(entry.Item.LocalId, true, true);
                            processedLocalIds.Add(entry.Item.LocalId);
                            await Coroutine.Sleep(350);
                        }
                        else if ((entry.ShouldDefer || entry.Score >= 600.0) && availableTribute >= 150 && !ctrl.IsItemDeferred(entry.Item.LocalId))
                        {
                            Log.InfoFormat("[LootAndInteractTask] Deferring high-value Ritual Favor '{0}' (Score={1:F0}, FullCost={2} Tribute)!",
                                entry.Item.FullName ?? entry.Item.Name, entry.Score, tributeCost);
                            if (!LokiPoe.InGameState.RitualFavorsUi.IsDeferItemActive)
                            {
                                LokiPoe.InGameState.RitualFavorsUi.ActivateDefer();
                                await Coroutine.Sleep(200);
                            }
                            ctrl.FastMove(entry.Item.LocalId, true, true);
                            processedLocalIds.Add(entry.Item.LocalId);
                            await Coroutine.Sleep(250);
                            if (LokiPoe.InGameState.RitualFavorsUi.IsDeferItemActive)
                            {
                                LokiPoe.InGameState.RitualFavorsUi.ConfirmDefer();
                                await Coroutine.Sleep(350);
                            }
                        }
                    }

                    if (LokiPoe.InGameState.RitualFavorsUi.IsDeferItemActive)
                    {
                        LokiPoe.InGameState.RitualFavorsUi.ConfirmDefer();
                        await Coroutine.Sleep(250);
                    }

                    // Only reroll when we have >= 1500 Tribute so we don't spend the last ~1000 Tribute on a blind reroll with zero leftover budget!
                    availableTribute = LokiPoe.InstanceInfo.Ritual.Tributes;
                    if (!rerolledOnce && availableTribute >= 1500)
                    {
                        rerolledOnce = true;
                        var preRerollIds = new HashSet<int>(items.Select(i => i.LocalId));
                        var rerollRes = LokiPoe.InGameState.RitualFavorsUi.RerollFavorItems();
                        Log.InfoFormat("[LootAndInteractTask] Rerolling Ritual Favors (RemainingTribute={0}, Result={1})...", availableTribute, rerollRes);
                        if (rerollRes == LokiPoe.InGameState.FavorRerollResult.None)
                        {
                            await Coroutine.Sleep(350);
                            for (int w = 0; w < 6; w++)
                            {
                                if (!LokiPoe.InGameState.RitualFavorsUi.IsOpened)
                                    break;
                                var nextCtrl = LokiPoe.InGameState.RitualFavorsUi.InventoryControl;
                                var nextItems = nextCtrl?.Inventory?.Items?.Where(i => i != null && i.IsValid).ToList();
                                if (nextItems != null && nextItems.Count > 0 && !nextItems.All(i => preRerollIds.Contains(i.LocalId)))
                                    break;
                                await Coroutine.Sleep(150);
                            }
                            continue;
                        }
                    }

                    // Pass 2: Sweep leftover Tribute on solid mid-tier items (score >= 300: Tablets, Waystones T14+, Distilled, Splinters, Vaal/Regal/Alchemy, Uniques)
                    foreach (var entry in scored.OrderByDescending(e => e.Score).ThenBy(e => e.Cost))
                    {
                        if (entry.Item == null || !entry.Item.IsValid || processedLocalIds.Contains(entry.Item.LocalId))
                            continue;
                        if (entry.Score < 300.0 || entry.Score >= 500.0)
                            continue;
                        var costRes = ctrl.GetItemTributeCostEx(entry.Item.LocalId, out int tributeCost, out bool canAfford);
                        if (costRes != GetItemTributeCostResult.None)
                            continue;
                        availableTribute = LokiPoe.InstanceInfo.Ritual.Tributes;
                        var mainInv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main);
                        bool canFit = mainInv == null || mainInv.CanFitItem(entry.Item.Size);
                        if (canFit && canAfford && availableTribute >= tributeCost && tributeCost > 0)
                        {
                            Log.InfoFormat("[LootAndInteractTask] Sweeping Ritual Favor '{0}' (Score={1:F0}, Cost={2} Tribute)!",
                                entry.Item.FullName ?? entry.Item.Name, entry.Score, tributeCost);
                            ctrl.FastMove(entry.Item.LocalId, true, true);
                            processedLocalIds.Add(entry.Item.LocalId);
                            await Coroutine.Sleep(350);
                        }
                    }
                    break;
                }

                // Close RitualFavorsUi once done inspecting/buying
                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.RitualFavorsUi.IsOpened, 250, 1, "LootAndInteractTask.RitualFavorsUi");
            }
            catch (Exception ex)
            {
                Log.DebugFormat("[LootAndInteractTask] HandleRitualFavorsShopUiAsync handled: {0}", ex.Message);
                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.RitualFavorsUi.IsOpened, 200, 1, "LootAndInteractTask.RitualFavorsUiCatch");
            }
        }
    }

    // =========================================================================
    // TASK 6: ZoneExplorerTask â€” Autonomous Walkable Grid & Transition Explorer
    // =========================================================================
}
