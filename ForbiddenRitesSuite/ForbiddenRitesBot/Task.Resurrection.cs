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
    public sealed class ResurrectionTask : ITask
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();

        public string Name => "ResurrectionTask";
        public string Description => "Respawns at checkpoint when the player dies.";
        public string Author => "Antigravity";
        public string Version => "1.0.0";

        public void Start() { }
        public void Tick() { }
        public void Stop() { }
        public MessageResult Message(Message message) => MessageResult.Unprocessed;
        public async Task<LogicResult> Logic(Logic logic) => LogicResult.Unprovided;

        private static Element FindResurrectButton(Element root)
        {
            if (root == null || !root.IsVisible) return null;
            try
            {
                string text = root.Text;
                if (!string.IsNullOrEmpty(text) &&
                    text.Contains("Resurrect", StringComparison.OrdinalIgnoreCase))
                {
                    return root;
                }
            }
            catch { }

            var children = root.Children;
            if (children != null)
            {
                foreach (var child in children)
                {
                    if (child == null || !child.IsVisible) continue;
                    var match = FindResurrectButton(child);
                    if (match != null) return match;
                }
            }
            return null;
        }

        private static bool _recordedCurrentDeath;
        private static Vector2i _lastDeathPos;
        private static uint _trackedMapInstanceHash;
        private static uint _pinnacleNoReviveHandledHash;
        private static int _deathsInCurrentMap;
        private static Dictionary<StatTypeGGG, int> _pendingDeathMapMods;
        private static readonly Stopwatch _coopReviveAttemptSw = new Stopwatch();
        private static readonly Stopwatch _coopReviveLogSw = new Stopwatch();
        public static bool IsRevivingAlly { get; private set; }

        /// <summary>
        /// Pure safety gate for team-wide PoE2 co-op ally resurrection.
        /// Any alive teammate (Leader or Follower) yields to CombatTask until nearby threats are cleared
        /// and avoids reviving while critically injured or inside blocking UI panels.
        /// </summary>
        public static bool ShouldAttemptCoopAllyRevive(
            bool inCombatZone,
            bool inParty,
            bool hasDownedAlly,
            int closeHostilesCount,
            float myHpPercent,
            bool uiBlocking)
        {
            if (!inCombatZone || !inParty || !hasDownedAlly)
                return false;
            if (uiBlocking)
                return false;
            if (closeHostilesCount > 0)
                return false;
            if (myHpPercent < 45f)
                return false;
            return true;
        }

        private static async Task<bool> TryReviveDownedPartyMemberAsync()
        {
            IsRevivingAlly = false;
            if (!LokiPoe.ProcessHookManager.IsEnabled)
                return false;

            var area = LokiPoe.CurrentWorldArea;
            bool inCombatZone = area != null && !area.IsTown && !area.IsHideoutArea;
            if (!inCombatZone)
                return false;

            int partyCount = 0;
            try { partyCount = LokiPoe.InstanceInfo.PartyMembers?.Count ?? 0; } catch { }
            if (partyCount < 2)
                return false;

            bool uiBlocking =
                LokiPoe.InGameState.NpcDialogUi.IsOpened ||
                LokiPoe.InGameState.StashUi.IsOpened ||
                LokiPoe.InGameState.RewardUi.IsOpened ||
                LokiPoe.InGameState.InventoryUi.IsOpened ||
                LokiPoe.InGameState.SkillGemPanelUi.IsOpened;
            if (uiBlocking)
                return false;

            string myName = LokiPoe.Me?.Name ?? string.Empty;
            Player downedAlly = null;
            try
            {
                downedAlly = LokiPoe.ObjectManager.GetObjectsByType<Player>()
                    .Where(p => p != null && p.IsValid && p.IsDead && p.IsTargetable &&
                                !string.Equals(p.Name, myName, StringComparison.OrdinalIgnoreCase) &&
                                LokiPoe.InGameState.PartyHud.IsInSameZone(p.Name))
                    .OrderBy(p => p.Distance)
                    .FirstOrDefault();
            }
            catch { }

            if (downedAlly == null)
                return false;

            int closeHostiles = 0;
            try
            {
                closeHostiles = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                    .Count(m => m != null && m.IsValid && m.IsAliveHostile && m.IsTargetable &&
                                (m.Distance <= 32f || m.Position.Distance(downedAlly.Position) <= 28f));
            }
            catch { }

            if (!ShouldAttemptCoopAllyRevive(inCombatZone, partyCount >= 2, true, closeHostiles, LokiPoe.Me.HealthPercent, uiBlocking))
                return false;

            IsRevivingAlly = true;
            if (downedAlly.Distance > 22f && PlayerMoverManager.Current != null)
            {
                PlayerMoverManager.Current.MoveTowards(downedAlly.Position);
                if (!_coopReviveLogSw.IsRunning || _coopReviveLogSw.ElapsedMilliseconds >= 3000)
                {
                    _coopReviveLogSw.Restart();
                    Log.InfoFormat("[ResurrectionTask] Moving into revive range for downed teammate '{0}' (dist={1:F1}).", downedAlly.Name, downedAlly.Distance);
                }
                await Coroutine.Sleep(120);
                return true;
            }

            // Verified live PoE2 co-op revive protocol:
            // From within <= 25f, hold LMB directly on the downed ally's InteractCenterWorld (~5.5s channel).
            // Release immediately if revived, interrupted by damage/hostiles, or bot stops.
            if (!_coopReviveAttemptSw.IsRunning || _coopReviveAttemptSw.ElapsedMilliseconds >= 1200)
            {
                _coopReviveAttemptSw.Restart();
                LokiPoe.ProcessHookManager.ClearAllKeyStates();

                var icw = downedAlly.InteractCenterWorld;
                int clickX, clickY;
                if (icw.X == 0 && icw.Y == 0 && icw.Z == 0)
                {
                    float wx = downedAlly.Position.X * 10.869565f;
                    float wy = downedAlly.Position.Y * 10.869565f;
                    float wz = LokiPoe.ClientFunctions.GetHeightAt(downedAlly.Position.X, downedAlly.Position.Y) + 40f;
                    LokiPoe.ClientFunctions.WorldToScreen(wx, wy, wz, out clickX, out clickY);
                }
                else
                {
                    LokiPoe.ClientFunctions.WorldToScreen(icw.X, icw.Y, icw.Z, out clickX, out clickY);
                }

                if (clickX <= 0 || clickY <= 0)
                {
                    Log.WarnFormat("[ResurrectionTask] Could not project downed teammate '{0}' to screen; retrying.", downedAlly.Name);
                    await Coroutine.Sleep(250);
                    return true;
                }

                (clickX, clickY) = global::ForbiddenRitesBot.Humanizer.NormalizeWorldToScreenForClient(clickX, clickY, coordinateIsViewportRelative: false);
                string allyName = downedAlly.Name;
                var allyPos = downedAlly.Position;
                Log.InfoFormat("[ResurrectionTask] Holding LMB at ({0}, {1}) to revive downed teammate '{2}' (dist={3:F1}).",
                    clickX, clickY, allyName, downedAlly.Distance);

                var holdSw = Stopwatch.StartNew();
                bool lmbPressed = false;
                try
                {
                    MouseManager.SetMousePosition(new Vector2i(clickX, clickY), false);
                    await Coroutine.Sleep(80);
                    MouseManager.PressLMB(clickX, clickY);
                    lmbPressed = true;

                    while (holdSw.ElapsedMilliseconds < 7500)
                    {
                        await Coroutine.Sleep(150);
                        if (!BotManager.IsRunning || !LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                            break;
                        if (LokiPoe.Me.HealthPercent < 45f)
                            break;

                        var liveAlly = LokiPoe.ObjectManager.GetObjectsByType<Player>()
                            .FirstOrDefault(p => p != null && p.IsValid && string.Equals(p.Name, allyName, StringComparison.OrdinalIgnoreCase));
                        if (liveAlly == null || !liveAlly.IsDead)
                        {
                            Log.InfoFormat("[ResurrectionTask] Successfully revived teammate '{0}' in {1}ms!", allyName, holdSw.ElapsedMilliseconds);
                            IsRevivingAlly = false;
                            return true;
                        }

                        bool danger = false;
                        try
                        {
                            danger = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                                .Any(m => m != null && m.IsValid && m.IsAliveHostile && m.IsTargetable &&
                                          (m.Distance <= 32f || m.Position.Distance(allyPos) <= 28f));
                        }
                        catch { }
                        if (danger)
                        {
                            Log.InfoFormat("[ResurrectionTask] Interrupting revive of '{0}' to clear nearby hostile.", allyName);
                            break;
                        }
                    }
                }
                finally
                {
                    if (lmbPressed)
                    {
                        try { MouseManager.ReleaseLMB(clickX, clickY); } catch { }
                    }
                }
            }
            return true;
        }

        public static int DeathsInCurrentMap => _deathsInCurrentMap;
        public static DeathSummarySnapshot LastDeathSummary { get; private set; }

        private static T ReadProp<T>(object obj, string name, T fallback = default)
        {
            if (obj == null) return fallback;
            try
            {
                var prop = obj.GetType().GetProperty(name);
                if (prop == null) return fallback;
                object val = prop.GetValue(obj);
                if (val == null) return fallback;
                if (val is T typed) return typed;
                return (T)Convert.ChangeType(val, typeof(T));
            }
            catch { return fallback; }
        }

        private static object ReadObj(object obj, string name)
        {
            if (obj == null) return null;
            try { return obj.GetType().GetProperty(name)?.GetValue(obj); }
            catch { return null; }
        }

        private static DeathSummarySnapshot CaptureAndLogDeathSummary(string contextLabel)
        {
            try
            {
                var dsProp = typeof(LokiPoe.InGameState.ResurrectPanel).GetProperty("DeathSummary");
                var ds = dsProp?.GetValue(null);
                if (ds == null)
                    return null;

                var phys = ReadObj(ds, "Physical");
                var fire = ReadObj(ds, "Fire");
                var cold = ReadObj(ds, "Cold");
                var light = ReadObj(ds, "Lightning");
                var chaos = ReadObj(ds, "Chaos");

                var snap = new DeathSummarySnapshot
                {
                    DurationSeconds = ReadProp<float>(ds, "DurationSeconds"),
                    DamageTaken = ReadProp<long>(ds, "DamageTaken"),
                    HitsTaken = ReadProp<int>(ds, "HitsTaken"),
                    PhysicalTaken = ReadProp<long>(phys, "Taken"),
                    PhysicalDotTaken = ReadProp<long>(ReadObj(phys, "DamageOverTime"), "Taken"),
                    FireTaken = ReadProp<long>(fire, "Taken"),
                    FireDotTaken = ReadProp<long>(ReadObj(fire, "DamageOverTime"), "Taken"),
                    ColdTaken = ReadProp<long>(cold, "Taken"),
                    ColdDotTaken = ReadProp<long>(ReadObj(cold, "DamageOverTime"), "Taken"),
                    LightningTaken = ReadProp<long>(light, "Taken"),
                    LightningDotTaken = ReadProp<long>(ReadObj(light, "DamageOverTime"), "Taken"),
                    ChaosTaken = ReadProp<long>(chaos, "Taken"),
                    ChaosDotTaken = ReadProp<long>(ReadObj(chaos, "DamageOverTime"), "Taken")
                };

                if (ReadObj(ds, "Attackers") is System.Collections.IEnumerable attackers)
                {
                    foreach (var a in attackers)
                    {
                        if (a == null) continue;
                        string name = ReadProp<string>(a, "Name", string.Empty);
                        string meta = ReadProp<string>(a, "Metadata", string.Empty);
                        uint eid = ReadProp<uint>(a, "EntityId");
                        string label = !string.IsNullOrWhiteSpace(name) ? name : (!string.IsNullOrWhiteSpace(meta) ? meta : $"Entity#{eid}");
                        if (!string.IsNullOrWhiteSpace(meta) && !string.Equals(label, meta, StringComparison.OrdinalIgnoreCase))
                            label = $"{label} ({meta})";
                        snap.Attackers.Add(label);
                        if (snap.Attackers.Count >= 6) break;
                    }
                }

                if (ReadObj(ds, "Debuffs") is System.Collections.IEnumerable debuffs)
                {
                    foreach (var d in debuffs)
                    {
                        string dName = ReadProp<string>(d, "Name", string.Empty);
                        if (!string.IsNullOrWhiteSpace(dName))
                        {
                            snap.Debuffs.Add(dName);
                            if (snap.Debuffs.Count >= 8) break;
                        }
                    }
                }

                if (ReadObj(ds, "Buffs") is System.Collections.IEnumerable buffs)
                {
                    foreach (var b in buffs)
                    {
                        string bName = ReadProp<string>(b, "Name", string.Empty);
                        if (!string.IsNullOrWhiteSpace(bName))
                        {
                            snap.Buffs.Add(bName);
                            if (snap.Buffs.Count >= 8) break;
                        }
                    }
                }

                if (ReadObj(ds, "Hits") is System.Collections.IEnumerable hits)
                {
                    foreach (var h in hits)
                    {
                        if (h == null) continue;
                        var attacker = ReadObj(h, "Attacker");
                        var msObj = ReadObj(h, "MillisecondsBeforeLastHit");
                        int? ms = msObj is int iVal ? iVal : (int?)null;
                        snap.TopHits.Add(new DeathSummaryHitSnapshot
                        {
                            AttackerName = ReadProp<string>(attacker, "Name", string.Empty),
                            AttackerMetadata = ReadProp<string>(attacker, "Metadata", string.Empty),
                            MsBeforeLastHit = ms,
                            Taken = ReadProp<long>(h, "Taken"),
                            Physical = ReadProp<uint>(h, "Physical"),
                            Fire = ReadProp<uint>(h, "Fire"),
                            Cold = ReadProp<uint>(h, "Cold"),
                            Lightning = ReadProp<uint>(h, "Lightning"),
                            Chaos = ReadProp<uint>(h, "Chaos")
                        });
                        if (snap.TopHits.Count >= 5) break;
                    }
                }

                LastDeathSummary = snap;

                string topHitsText = string.Join("; ", snap.TopHits.Select(h =>
                {
                    string who = !string.IsNullOrWhiteSpace(h.AttackerName) ? h.AttackerName : (h.AttackerMetadata ?? "Unknown");
                    string ms = h.MsBeforeLastHit.HasValue ? $"-{h.MsBeforeLastHit.Value}ms" : "0ms";
                    return $"{who}={h.Taken}@{ms}(P:{h.Physical}/F:{h.Fire}/C:{h.Cold}/L:{h.Lightning}/Ch:{h.Chaos})";
                }));

                Log.WarnFormat(
                    "[DeathSummary] ({0}) Window={1:F1}s | Taken={2} ({3} hits) | Phys={4}(DoT={5}) Fire={6}(DoT={7}) Cold={8}(DoT={9}) Light={10}(DoT={11}) Chaos={12}(DoT={13}) | Attackers=[{14}] | Debuffs=[{15}] | RecentHits=[{16}]",
                    contextLabel,
                    snap.DurationSeconds,
                    snap.DamageTaken,
                    snap.HitsTaken,
                    snap.PhysicalTaken, snap.PhysicalDotTaken,
                    snap.FireTaken, snap.FireDotTaken,
                    snap.ColdTaken, snap.ColdDotTaken,
                    snap.LightningTaken, snap.LightningDotTaken,
                    snap.ChaosTaken, snap.ChaosDotTaken,
                    string.Join(", ", snap.Attackers),
                    string.Join(", ", snap.Debuffs),
                    topHitsText);

                return snap;
            }
            catch (Exception ex)
            {
                Log.DebugFormat("[DeathSummary] Capture skipped: {0}", ex.Message);
                return null;
            }
        }

        public static void NotifyNewMapOpened()
        {
            _trackedMapInstanceHash = 0;
            _pinnacleNoReviveHandledHash = 0;
            _deathsInCurrentMap = 0;
            _pendingDeathMapMods = null;
        }

        public static bool ShouldAbortResurrectionForPinnacle(bool isPinnacleNoRevive, out string reason)
        {
            if (isPinnacleNoRevive)
            {
                reason = "Doryani's Head of the Snake / Pinnacle no-revive encounter: checkpoint resurrection halted.";
                return true;
            }

            reason = string.Empty;
            return false;
        }

        private static void HandlePinnacleNoReviveFailure()
        {
            uint areaHash = 0;
            string areaName = "Unknown";
            string areaId = "Unknown";
            try
            {
                areaHash = LokiPoe.LocalData.AreaHash;
                areaName = LokiPoe.CurrentWorldArea?.Name ?? "Unknown";
                areaId = LokiPoe.CurrentWorldArea?.Id ?? "Unknown";
            }
            catch { }

            if (_pinnacleNoReviveHandledHash == areaHash && areaHash != 0)
                return;

            _pinnacleNoReviveHandledHash = areaHash;
            Log.WarnFormat(
                "[ResurrectionTask] Pinnacle no-revive encounter detected in '{0}' (Id={1}, Hash=0x{2:X}, Deaths={3}). Halting checkpoint resurrection loop cleanly (no resurrect click spam).",
                areaName, areaId, areaHash, _deathsInCurrentMap);

            try
            {
                AtlasProgressionService.ApplyDeathTierStepDown("PinnacleNoRevive");
                MapDeviceTask.NotifyActiveMapTerminated("PinnacleNoRevive");
            }
            catch (Exception ex)
            {
                Log.DebugFormat("[ResurrectionTask] Pinnacle no-revive cleanup note: {0}", ex.Message);
            }
        }

        public static Dictionary<StatTypeGGG, int> ConsumePendingDeathMapMods()
        {
            var mods = _pendingDeathMapMods;
            _pendingDeathMapMods = null;
            return mods;
        }

        private static void LogAndRecordMapDeathDiagnostics()
        {
            try
            {
                var area = LokiPoe.CurrentWorldArea;
                uint areaHash = LokiPoe.LocalData.AreaHash;
                if (_trackedMapInstanceHash != areaHash)
                {
                    _trackedMapInstanceHash = areaHash;
                    _deathsInCurrentMap = 0;
                }
                _deathsInCurrentMap++;

                var killers = new List<string>();
                try
                {
                    foreach (var m in LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                        .Where(m => m != null && m.IsValid && m.IsHostile && m.Distance <= 85f &&
                                    !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m))
                        .OrderByDescending(m => (int)m.Rarity)
                        .ThenBy(m => m.Distance)
                        .Take(6))
                    {
                        string skill = string.Empty;
                        string auras = string.Empty;
                        try { skill = m.CurrentAction?.Skill?.Name ?? string.Empty; } catch { }
                        try
                        {
                            auras = string.Join(",", (m.Auras ?? Enumerable.Empty<DreamPoeBot.Loki.RemoteMemoryObjects.Aura>())
                                .Where(a => a != null && !string.IsNullOrEmpty(a.InternalName))
                                .Take(4)
                                .Select(a => a.InternalName));
                        }
                        catch { }
                        killers.Add($"{m.Name}({m.Rarity},{m.Distance:F0}f,Act={skill},Auras=[{auras}])");
                    }
                }
                catch { }

                var effects = new List<string>();
                try
                {
                    foreach (var ef in LokiPoe.ObjectManager.GetObjectsByType<Effect>()
                        .Where(e => e != null && e.IsValid && e.Distance <= 45f)
                        .OrderBy(e => e.Distance)
                        .Take(6))
                    {
                        effects.Add($"{ef.Name ?? ef.Metadata}@{ef.Distance:F0}f");
                    }
                }
                catch { }

                var playerDebuffs = new List<string>();
                try
                {
                    foreach (var a in (LokiPoe.Me?.Auras ?? Enumerable.Empty<DreamPoeBot.Loki.RemoteMemoryObjects.Aura>()))
                    {
                        if (a != null && !string.IsNullOrEmpty(a.InternalName))
                            playerDebuffs.Add($"{a.InternalName}({a.Charges})");
                    }
                }
                catch { }

                Dictionary<StatTypeGGG, int> mapModsCopy = null;
                var mapModStrings = new List<string>();
                try
                {
                    var rawMods = LokiPoe.LocalData.MapMods;
                    if (rawMods != null && rawMods.Count > 0)
                    {
                        mapModsCopy = new Dictionary<StatTypeGGG, int>(rawMods);
                        foreach (var kvp in rawMods.Take(16))
                            mapModStrings.Add($"{kvp.Key}={kvp.Value}");
                    }
                }
                catch { }

                _pendingDeathMapMods = mapModsCopy;

                Log.WarnFormat(
                    "[MapDeathDiagnostics] Death #{0} in Map '{1}' (Id={2}, Hash={3}, Pos={4}, MaxHP={5}, MaxES={6}) | NearbyMonsters=[{7}] | NearbyEffects=[{8}] | PlayerAuras=[{9}] | MapMods=[{10}]",
                    _deathsInCurrentMap,
                    area?.Name ?? "Unknown",
                    area?.Id ?? "Unknown",
                    areaHash,
                    LokiPoe.MyPosition,
                    LokiPoe.Me?.MaxHealth ?? 0,
                    LokiPoe.Me?.EnergyShieldMax ?? 0,
                    string.Join("; ", killers),
                    string.Join("; ", effects),
                    string.Join(", ", playerDebuffs),
                    string.Join(", ", mapModStrings));

                var blacklistedStatsAdded = new List<string>();
                if (_deathsInCurrentMap >= 3)
                {
                    var preBlacklist = new HashSet<StatTypeGGG>(WaystoneManager.GetRuntimeBlacklistedStats());
                    int blacklisted = WaystoneManager.RecordFatalMapDeathMods(mapModsCopy);
                    if (blacklisted > 0)
                    {
                        foreach (var st in WaystoneManager.GetRuntimeBlacklistedStats())
                        {
                            if (!preBlacklist.Contains(st))
                                blacklistedStatsAdded.Add(st.ToString());
                        }
                    }
                    _pendingDeathMapMods = null;
                    AtlasProgressionService.ApplyDeathTierStepDown("ThreeDeathsInMap");
                    MapDeviceTask.NotifyActiveMapTerminated("ThreeDeathsInMap");
                    Log.WarnFormat(
                        "[MapDeathDiagnostics] Reached {0} deaths in map '{1}' — terminated active map, stepped down target tier by -1 for next 2 completed maps, and blacklisted {2} fatal map stat(s).",
                        _deathsInCurrentMap, area?.Name ?? "Unknown", blacklisted);
                }

                var deathSummary = CaptureAndLogDeathSummary(area?.Name ?? "Map");

                BotLearnerService.RecordDeathEvent(new DeathEventRecord
                {
                    TimestampUtc = DateTime.UtcNow,
                    AreaId = area?.Id ?? string.Empty,
                    AreaName = area?.Name ?? "Unknown",
                    AreaHash = areaHash,
                    WaystoneTier = Math.Max(1, AtlasProgressionService.LastOpenedWaystoneTier),
                    DeathsInCurrentMap = _deathsInCurrentMap,
                    Position = LokiPoe.MyPosition.ToString(),
                    MaxHealth = LokiPoe.Me?.MaxHealth ?? 0,
                    EnergyShieldMax = LokiPoe.Me?.EnergyShieldMax ?? 0,
                    NearbyMonsters = killers,
                    NearbyEffects = effects,
                    PlayerAuras = playerDebuffs,
                    MapModStats = mapModStrings,
                    BlacklistedStatsAdded = blacklistedStatsAdded,
                    DeathSummary = deathSummary
                });
            }
            catch (Exception ex)
            {
                Log.DebugFormat("[MapDeathDiagnostics] Diagnostics capture note: {0}", ex.Message);
            }
        }

        public async Task<bool> Run()
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null)
                return false;

            bool isDead = LokiPoe.Me.IsDead || LokiPoe.Me.Health <= 0 || LokiPoe.InGameState.ResurrectPanel.IsOpened;
            if (!isDead)
            {
                if (_recordedCurrentDeath)
                {
                    _recordedCurrentDeath = false;
                    _pinnacleNoReviveHandledHash = 0;
                    ZoneExplorerTask.OnPlayerRespawnedAtCheckpoint(_lastDeathPos);
                }
                if (await TryReviveDownedPartyMemberAsync())
                    return true;
                return false;
            }

            if (!_recordedCurrentDeath)
            {
                _recordedCurrentDeath = true;
                _lastDeathPos = LokiPoe.MyPosition;
                if (LokiPoe.CurrentWorldArea?.IsMap == true || MapPortalSafetyGuard.IsPinnacleNoReviveEncounter())
                {
                    LogAndRecordMapDeathDiagnostics();
                }
                else
                {
                    CaptureAndLogDeathSummary(LokiPoe.CurrentWorldArea?.Name ?? "Campaign");
                    FarmFallbackCoordinator.RecordPlayerDeath(LokiPoe.CurrentWorldArea?.Id, LokiPoe.Me.Level);
                }
            }

            if (ShouldAbortResurrectionForPinnacle(MapPortalSafetyGuard.IsPinnacleNoReviveEncounter(), out _))
            {
                LokiPoe.ProcessHookManager.ClearAllKeyStates();
                HandlePinnacleNoReviveFailure();
                await Coroutine.Sleep(250);
                return false;
            }

            if (!ForbiddenRitesSettings.Instance.AutoResurrectAtCheckpoint)
                return false;

            if (!LokiPoe.ProcessHookManager.IsEnabled)
                return false;

            LokiPoe.ProcessHookManager.ClearAllKeyStates();

            // Tier 1: Search IngameUi for active PoE2 death panel (Child 88 or any visible dialog with 'resurrect')
            try
            {
                var ingameUi = DreamPoeBot.Loki.Controllers.GameController.Instance?.Game?.IngameState?.IngameUi;
                if (ingameUi != null)
                {
                    Element rezBtn = null;
                    if (ingameUi.ChildCount > 88)
                    {
                        var p88 = ingameUi.Children[88];
                        if (p88 != null && p88.IsVisible)
                        {
                            rezBtn = FindResurrectButton(p88);
                        }
                    }

                    if (rezBtn == null)
                    {
                        for (int i = 0; i < ingameUi.ChildCount; i++)
                        {
                            var c = ingameUi.Children[i];
                            if (c != null && c.IsVisible)
                            {
                                rezBtn = FindResurrectButton(c);
                                if (rezBtn != null) break;
                            }
                        }
                    }

                    if (rezBtn != null)
                    {
                        var pos = rezBtn.CenterClickLocation();
                        var cr = LokiPoe.ClientWindowInfo.Client;
                        int cw = cr.Right - cr.Left;
                        int ch = cr.Bottom - cr.Top;
                        // DPB2 MouseManager operates in CLIENT-RELATIVE coords (0..cw, 0..ch) even on secondary monitors.
                        // Never add cr.Left/cr.Top (doing so clamps to the right window edge on multi-monitor setups).
                        bool inClientRelativeBounds = pos.X > 20 && pos.X < cw - 20 &&
                                                      pos.Y > 20 && pos.Y < ch - 20;
                        if (inClientRelativeBounds)
                        {
                            Log.WarnFormat("[ResurrectionTask] Found visible Resurrect button element at client-relative {0}. Clicking...", pos);
                            MouseManager.SetMousePosition(pos, false);
                            await Coroutine.Sleep(60);
                            MouseManager.ClickLMB(pos.X, pos.Y);
                            await Coroutine.Sleep(1500);
                            return true;
                        }
                        Log.WarnFormat("[ResurrectionTask] Ignoring off-screen Resurrect element at {0} (client={1},{2}..{3},{4}); falling back to Tier 2/3.",
                            pos, cr.Left, cr.Top, cr.Right, cr.Bottom);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Debug("[ResurrectionTask] Tier 1 element search exception: " + ex.Message);
            }

            // Tier 2: ResurrectPanel.Resurrect API fallback
            try
            {
                var err = LokiPoe.InGameState.ResurrectPanel.Resurrect();
                if (err == LokiPoe.InGameState.ResurrectResult.None)
                {
                    Log.Warn("[ResurrectionTask] ResurrectPanel.Resurrect() returned None (success).");
                    await Coroutine.Sleep(1200);
                    return true;
                }
            }
            catch { }

            // Tier 3: Direct Client Window 50% X, 73.5% Y screen coordinate click with exact cx, cy parameters
            try
            {
                var clientRect = LokiPoe.ClientWindowInfo.Client;
                int width = clientRect.Right - clientRect.Left;
                int height = clientRect.Bottom - clientRect.Top;
                int clickX = (int)(width * 0.58f);
                int clickY = (int)(height * 0.735185f);
                Log.WarnFormat("[ResurrectionTask] Clicking client-relative resurrect coordinate ({0}, {1}) [size={2}x{3}]...", clickX, clickY, width, height);
                MouseManager.SetMousePosition(new Vector2i(clickX, clickY), false);
                await Coroutine.Sleep(60);
                MouseManager.ClickLMB(clickX, clickY);
                await Coroutine.Sleep(1200);
                return true;
            }
            catch { }

            await Coroutine.Sleep(500);
            return true;
        }
    }

    // =========================================================================
    // TASK 2: FlaskAndDefenseTask â€” Life Flask, Mana Flask, & Convalescence
    // =========================================================================
}
