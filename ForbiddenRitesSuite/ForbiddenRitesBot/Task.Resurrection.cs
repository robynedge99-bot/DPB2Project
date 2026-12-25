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

        public static bool IsResurrectButtonClickable(
            bool elementVisible,
            bool elementEnabled,
            bool parentEnabled,
            bool isWaitForPartyRezVisible)
        {
            if (!elementVisible || !elementEnabled || !parentEnabled)
                return false;
            return true;
        }

        public static bool IsReviveActionActive(string skillName)
        {
            return string.Equals(skillName, "RevivePlayer", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsActiveBossBlockingRevive(
            bool isAliveHostile,
            bool isTargetable,
            bool isUniqueBoss,
            float distanceToSelf,
            float distanceToAlly,
            float bossArenaRange = 150f,
            bool isHiddenOrImmune = false)
        {
            if (!isAliveHostile || !isTargetable || !isUniqueBoss || isHiddenOrImmune)
                return false;

            return distanceToSelf <= bossArenaRange || distanceToAlly <= bossArenaRange;
        }

        private static Element FindResurrectButton(Element root)
        {
            if (root == null || !root.IsVisible) return null;
            try
            {
                string text = root.Text;
                if (!string.IsNullOrEmpty(text) &&
                    text.Contains("Resurrect", StringComparison.OrdinalIgnoreCase))
                {
                    bool parentEnabled = true;
                    try { if (root.Parent != null) parentEnabled = root.Parent.IsEnable; } catch { }
                    bool selfEnabled = true;
                    try { selfEnabled = root.IsEnable; } catch { }
                    if (!IsResurrectButtonClickable(root.IsVisible, selfEnabled, parentEnabled, isWaitForPartyRezVisible: false))
                        return null;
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

        public static bool IsCheckpointConfirmModalText(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            return text.Contains("respawn at", StringComparison.OrdinalIgnoreCase) &&
                   text.Contains("checkpoint", StringComparison.OrdinalIgnoreCase) &&
                   (text.Contains("Are you sure", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("Area progress will be reset", StringComparison.OrdinalIgnoreCase));
        }

        public static bool IsConfirmButtonText(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            return string.Equals(text.Trim(), "confirm", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsRespawnAtCheckpointMenuText(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            return string.Equals(text.Trim(), "respawn at checkpoint", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsApproachToReviveText(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            return text.Contains("approach to revive", StringComparison.OrdinalIgnoreCase);
        }

        private static bool ContainsVisibleText(Element root, Func<string, bool> predicate, int depth = 0)
        {
            if (root == null || !root.IsVisible || depth > 7) return false;
            try
            {
                string text = root.Text;
                if (predicate(text))
                    return true;
            }
            catch { }

            var children = root.Children;
            if (children != null)
            {
                foreach (var child in children)
                {
                    if (child == null || !child.IsVisible) continue;
                    if (ContainsVisibleText(child, predicate, depth + 1))
                        return true;
                }
            }
            return false;
        }

        private static Element FindVisibleTextElement(Element root, Func<string, bool> predicate, int depth = 0)
        {
            if (root == null || !root.IsVisible || depth > 7) return null;
            try
            {
                string text = root.Text;
                if (predicate(text))
                    return root;
            }
            catch { }

            var children = root.Children;
            if (children != null)
            {
                foreach (var child in children)
                {
                    if (child == null || !child.IsVisible) continue;
                    var match = FindVisibleTextElement(child, predicate, depth + 1);
                    if (match != null) return match;
                }
            }
            return null;
        }

        private static Element FindCheckpointConfirmButton(Element dialogRoot)
        {
            if (dialogRoot == null || !dialogRoot.IsVisible) return null;
            bool hasPrompt = ContainsVisibleText(dialogRoot, IsCheckpointConfirmModalText) ||
                             (ContainsVisibleText(dialogRoot, t => !string.IsNullOrWhiteSpace(t) &&
                                 string.Equals(t.Trim(), "Respawn at Checkpoint", StringComparison.OrdinalIgnoreCase)) &&
                              ContainsVisibleText(dialogRoot, t => !string.IsNullOrWhiteSpace(t) &&
                                 t.Contains("Area progress will be reset", StringComparison.OrdinalIgnoreCase)));
            if (!hasPrompt) return null;
            return FindVisibleTextElement(dialogRoot, IsConfirmButtonText);
        }

        public static bool ShouldSkipUnreachableAllyRevive(
            bool hasLineOfSight,
            bool blockedByClosedBossDoor,
            float distance,
            long moveNoProgressMs,
            bool onUnreachableCooldown)
        {
            if (onUnreachableCooldown)
                return true;
            if (distance <= 22f)
                return false;
            if (blockedByClosedBossDoor && !hasLineOfSight)
                return true;
            if (moveNoProgressMs >= 4000)
                return true;
            return false;
        }

        private static bool _recordedCurrentDeath;
        private static Vector2i _lastDeathPos;
        private static uint _trackedMapInstanceHash;
        private static uint _pinnacleNoReviveHandledHash;
        private static int _deathsInCurrentMap;
        private static Dictionary<StatTypeGGG, int> _pendingDeathMapMods;
        private static readonly Stopwatch _coopReviveAttemptSw = new Stopwatch();
        private static int _coopReviveMissCount;
        private static readonly int[] CoopReviveYOffsets = { 0, 55, 95, -35 };
        private static readonly Stopwatch _coopReviveLogSw = new Stopwatch();
        private static readonly Stopwatch _coopReviveProgressSw = new Stopwatch();
        private static readonly Stopwatch _waitForPartyRezLogSw = new Stopwatch();
        private static readonly Dictionary<string, Stopwatch> _unreachableAllyCooldowns = new Dictionary<string, Stopwatch>(StringComparer.OrdinalIgnoreCase);
        private static uint _coopReviveAreaHash;
        private static string _coopReviveMoveTargetName = string.Empty;
        private static float _coopReviveLastDist = float.MaxValue;
        private const long UnreachableAllyCooldownMs = 15000;
        public static bool IsRevivingAlly { get; private set; }

        /// <summary>
        /// Pure safety gate for team-wide PoE2 co-op ally resurrection.
        /// Any alive teammate (Leader or Follower) yields to CombatTask until nearby threats are cleared
        /// and avoids reviving while critically injured or inside blocking UI panels.
        /// </summary>
        public static float ComputeEffectiveVitalPercentForRevive(int hp, int maxHp, int es, int maxEs)
        {
            float hpPct = maxHp > 0 ? (hp * 100f / maxHp) : 0f;
            if (maxHp > 0 && maxEs >= maxHp * 0.4f && es > 0)
            {
                float esPct = es * 100f / Math.Max(1, maxEs);
                if (esPct >= 25f)
                {
                    float effPct = (hp + es) * 100f / Math.Max(1, maxHp + maxEs);
                    return Math.Max(hpPct, effPct);
                }
            }
            return hpPct;
        }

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
            {
                _coopReviveMoveTargetName = string.Empty;
                _coopReviveLastDist = float.MaxValue;
                _coopReviveProgressSw.Reset();
                return false;
            }

            uint currentAreaHash = 0;
            try { currentAreaHash = LokiPoe.LocalData.AreaHash; } catch { }
            if (_coopReviveAreaHash != currentAreaHash)
            {
                _coopReviveAreaHash = currentAreaHash;
                _unreachableAllyCooldowns.Clear();
                _coopReviveMoveTargetName = string.Empty;
                _coopReviveLastDist = float.MaxValue;
                _coopReviveProgressSw.Reset();
            }

            if (_unreachableAllyCooldowns.TryGetValue(downedAlly.Name ?? string.Empty, out var coolSw))
            {
                if (coolSw.ElapsedMilliseconds < UnreachableAllyCooldownMs)
                    return false;
                _unreachableAllyCooldowns.Remove(downedAlly.Name ?? string.Empty);
            }

            bool activeBossFight = false;
            try
            {
                activeBossFight = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                    .Any(m => m != null && m.IsValid &&
                              IsActiveBossBlockingRevive(
                                  m.IsAliveHostile,
                                  m.IsTargetable,
                                  m.Rarity == Rarity.Unique,
                                  m.Distance,
                                  m.Position.Distance(downedAlly.Position),
                                  150f,
                                  m.IsHidden || m.CannotDie || ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m) || ForbiddenRitesRoutine.IsDamageImmune(m)));
            }
            catch { }

            if (activeBossFight)
            {
                IsRevivingAlly = false;
                if (!_coopReviveLogSw.IsRunning || _coopReviveLogSw.ElapsedMilliseconds >= 5000)
                {
                    _coopReviveLogSw.Restart();
                    Log.InfoFormat("[ResurrectionTask] Deferring revive of '{0}' until active Unique boss fight is over (staying high DPS).", downedAlly.Name);
                }
                return false;
            }

            int closeHostiles = 0;
            try
            {
                closeHostiles = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                    .Count(m => m != null && m.IsValid && m.IsAliveHostile && m.IsTargetable &&
                                !m.IsHidden && !m.CannotDie &&
                                !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m) &&
                                !ForbiddenRitesRoutine.IsDamageImmune(m) &&
                                (m.Distance <= 32f || m.Position.Distance(downedAlly.Position) <= 28f));
            }
            catch { }

            float myVitalPct = ComputeEffectiveVitalPercentForRevive(
                LokiPoe.Me.Health,
                LokiPoe.Me.MaxHealth,
                LokiPoe.Me.EnergyShield,
                LokiPoe.Me.EnergyShieldMax);
            if (!ShouldAttemptCoopAllyRevive(inCombatZone, partyCount >= 2, true, closeHostiles, myVitalPct, uiBlocking))
                return false;

            bool approachPromptVisible = false;
            try
            {
                var ingameUi = DreamPoeBot.Loki.Controllers.GameController.Instance?.Game?.IngameState?.IngameUi;
                if (ingameUi != null)
                {
                    approachPromptVisible = ContainsVisibleText(ingameUi, IsApproachToReviveText, depth: 0);
                }
            }
            catch { }

            float targetReviveRange = approachPromptVisible ? 8f : 22f;
            if (downedAlly.Distance > targetReviveRange)
            {
                var myPos = LokiPoe.MyPosition;
                var allyPos = downedAlly.Position;
                bool hasLos = false;
                try { hasLos = ExilePather.CanObjectSee(myPos, allyPos, out _); } catch { }

                bool blockedByClosedBossDoor = false;
                try
                {
                    float distToAlly = downedAlly.Distance;
                    blockedByClosedBossDoor = LokiPoe.ObjectManager.GetObjectsByType<TriggerableBlockage>()
                        .Any(b => b != null && b.IsValid && !b.IsOpened && !b.IsTargetable &&
                                  !string.IsNullOrEmpty(b.Metadata) &&
                                  (b.Metadata.Contains("BossForceField", StringComparison.OrdinalIgnoreCase) ||
                                   b.Metadata.Contains("ArenaDoor", StringComparison.OrdinalIgnoreCase) ||
                                   b.Metadata.Contains("ForceField", StringComparison.OrdinalIgnoreCase)) &&
                                  b.Position.Distance(myPos) <= distToAlly + 15f &&
                                  b.Position.Distance(allyPos) <= distToAlly + 15f);
                }
                catch { }

                if (!string.Equals(_coopReviveMoveTargetName, downedAlly.Name, StringComparison.OrdinalIgnoreCase))
                {
                    _coopReviveMoveTargetName = downedAlly.Name ?? string.Empty;
                    _coopReviveLastDist = downedAlly.Distance;
                    _coopReviveProgressSw.Restart();
                }
                else if (downedAlly.Distance + 3f < _coopReviveLastDist)
                {
                    _coopReviveLastDist = downedAlly.Distance;
                    _coopReviveProgressSw.Restart();
                }

                long noProgressMs = _coopReviveProgressSw.IsRunning ? _coopReviveProgressSw.ElapsedMilliseconds : 0;
                if (ShouldSkipUnreachableAllyRevive(hasLos, blockedByClosedBossDoor, downedAlly.Distance, noProgressMs, false))
                {
                    _unreachableAllyCooldowns[downedAlly.Name ?? string.Empty] = Stopwatch.StartNew();
                    _coopReviveMoveTargetName = string.Empty;
                    _coopReviveLastDist = float.MaxValue;
                    _coopReviveProgressSw.Reset();
                    IsRevivingAlly = false;
                    Log.WarnFormat(
                        "[ResurrectionTask] Downed teammate '{0}' at {1} is unreachable (dist={2:F1}, los={3}, closedBossDoor={4}, stallMs={5}). Skipping revive for {6}s so other tasks can proceed.",
                        downedAlly.Name, allyPos, downedAlly.Distance, hasLos, blockedByClosedBossDoor, noProgressMs, UnreachableAllyCooldownMs / 1000);
                    return false;
                }

                IsRevivingAlly = true;
                if (PlayerMoverManager.Current != null)
                {
                    PlayerMoverManager.Current.MoveTowards(allyPos);
                    if (!_coopReviveLogSw.IsRunning || _coopReviveLogSw.ElapsedMilliseconds >= 3000)
                    {
                        _coopReviveLogSw.Restart();
                        Log.InfoFormat("[ResurrectionTask] Moving into revive range for downed teammate '{0}' (dist={1:F1}).", downedAlly.Name, downedAlly.Distance);
                    }
                    await Coroutine.Sleep(120);
                    return true;
                }
            }
            else
            {
                _coopReviveMoveTargetName = string.Empty;
                _coopReviveLastDist = float.MaxValue;
                _coopReviveProgressSw.Reset();
                IsRevivingAlly = true;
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
                int yOffset = CoopReviveYOffsets[_coopReviveMissCount % CoopReviveYOffsets.Length];
                clickY = Math.Max(40, Math.Min(680, clickY + yOffset));
                string allyName = downedAlly.Name;
                var allyPos = downedAlly.Position;
                Log.InfoFormat("[ResurrectionTask] Holding LMB at ({0}, {1}) (yOff={2}) to revive downed teammate '{3}' (dist={4:F1}).",
                    clickX, clickY, yOffset, allyName, downedAlly.Distance);

                var holdSw = Stopwatch.StartNew();
                bool lmbPressed = false;
                bool lbuttonKeyHeld = false;
                bool reviveActionSeen = false;
                try
                {
                    MouseManager.SetMousePosition(new Vector2i(clickX, clickY), false);
                    await Coroutine.Sleep(80);
                    // Verified live on PoE2 co-op: PressLMB alone drops the 'RevivePlayer' channel after ~1s;
                    // holding Keys.LButton via ProcessHookManager keeps the channel active until revive completes (~1.3s).
                    LokiPoe.ProcessHookManager.SetKeyState(Keys.LButton, unchecked((short)0x8000));
                    lbuttonKeyHeld = true;
                    MouseManager.PressLMB(clickX, clickY);
                    lmbPressed = true;

                    while (holdSw.ElapsedMilliseconds < 7500)
                    {
                        await Coroutine.Sleep(150);
                        if (!BotManager.IsRunning || !LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                            break;
                        if (ComputeEffectiveVitalPercentForRevive(
                                LokiPoe.Me.Health,
                                LokiPoe.Me.MaxHealth,
                                LokiPoe.Me.EnergyShield,
                                LokiPoe.Me.EnergyShieldMax) < 45f)
                            break;

                        var liveAlly = LokiPoe.ObjectManager.GetObjectsByType<Player>()
                            .FirstOrDefault(p => p != null && p.IsValid && string.Equals(p.Name, allyName, StringComparison.OrdinalIgnoreCase));
                        if (liveAlly == null || !liveAlly.IsDead)
                        {
                            Log.InfoFormat("[ResurrectionTask] Successfully revived teammate '{0}' in {1}ms!", allyName, holdSw.ElapsedMilliseconds);
                            _coopReviveMissCount = 0;
                            IsRevivingAlly = false;
                            return true;
                        }

                        string currentSkill = string.Empty;
                        try { currentSkill = LokiPoe.Me.CurrentAction?.Skill?.Name ?? string.Empty; } catch { }
                        if (IsReviveActionActive(currentSkill))
                        {
                            reviveActionSeen = true;
                        }
                        else if (reviveActionSeen && holdSw.ElapsedMilliseconds > 600)
                        {
                            Log.WarnFormat("[ResurrectionTask] RevivePlayer channel dropped at {0}ms for '{1}'; retrying.", holdSw.ElapsedMilliseconds, allyName);
                            break;
                        }
                        else if (!reviveActionSeen && holdSw.ElapsedMilliseconds >= 1800)
                        {
                            _coopReviveMissCount++;
                            Log.InfoFormat("[ResurrectionTask] RevivePlayer did not start after {0}ms at ({1}, {2}); cycling yOff (miss={3}).",
                                holdSw.ElapsedMilliseconds, clickX, clickY, _coopReviveMissCount);
                            break;
                        }

                        bool danger = false;
                        try
                        {
                            danger = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                                .Any(m => m != null && m.IsValid &&
                                          IsActiveBossBlockingRevive(
                                              m.IsAliveHostile,
                                              m.IsTargetable,
                                              m.Rarity == Rarity.Unique,
                                              m.Distance,
                                              m.Position.Distance(liveAlly.Position),
                                              150f,
                                              m.IsHidden || m.CannotDie || ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m) || ForbiddenRitesRoutine.IsDamageImmune(m)));
                        }
                        catch { }
                        if (danger)
                        {
                            Log.InfoFormat("[ResurrectionTask] Interrupting revive of '{0}' — active Unique boss detected; resuming DPS.", allyName);
                            break;
                        }

                        danger = false;
                        try
                        {
                            danger = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                                .Any(m => m != null && m.IsValid && m.IsAliveHostile && m.IsTargetable &&
                                          !m.IsHidden && !m.CannotDie &&
                                          !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m) &&
                                          !ForbiddenRitesRoutine.IsDamageImmune(m) &&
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
                    if (lbuttonKeyHeld)
                    {
                        try { LokiPoe.ProcessHookManager.SetKeyState(Keys.LButton, 0); } catch { }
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

            // Tier 0: If the 'Respawn at Checkpoint' confirmation modal is open on top of ResurrectPanel/Escape menu, click 'confirm' first.
            try
            {
                var ingameUi = DreamPoeBot.Loki.Controllers.GameController.Instance?.Game?.IngameState?.IngameUi;
                if (ingameUi != null)
                {
                    Element confirmBtn = null;
                    for (int i = (int)ingameUi.ChildCount - 1; i >= 0; i--)
                    {
                        var c = ingameUi.Children[i];
                        if (c != null && c.IsVisible)
                        {
                            confirmBtn = FindCheckpointConfirmButton(c);
                            if (confirmBtn != null) break;
                        }
                    }

                    if (confirmBtn != null)
                    {
                        var pos = confirmBtn.CenterClickLocation();
                        var cr = LokiPoe.ClientWindowInfo.Client;
                        int cw = cr.Right - cr.Left;
                        int ch = cr.Bottom - cr.Top;
                        bool inClientRelativeBounds = pos.X > 20 && pos.X < cw - 20 &&
                                                      pos.Y > 20 && pos.Y < ch - 20;
                        if (inClientRelativeBounds)
                        {
                            Log.WarnFormat("[ResurrectionTask] Found visible 'Respawn at Checkpoint' confirm button at client-relative {0}. Clicking...", pos);
                            MouseManager.SetMousePosition(pos, false);
                            await Coroutine.Sleep(60);
                            MouseManager.ClickLMB(pos.X, pos.Y);
                            await Coroutine.Sleep(1500);
                            return true;
                        }
                        Log.WarnFormat("[ResurrectionTask] Ignoring off-screen confirm button at {0} (client={1},{2}..{3},{4}).",
                            pos, cr.Left, cr.Top, cr.Right, cr.Bottom);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Debug("[ResurrectionTask] Tier 0 confirm modal search exception: " + ex.Message);
            }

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

            // Tier 1b: If the Escape menu is open while dead and ResurrectPanel is closed, click 'respawn at checkpoint'
            // to trigger the confirmation modal (which Tier 0 confirms on the next tick).
            if (LokiPoe.Me.IsDead && !LokiPoe.InGameState.ResurrectPanel.IsOpened)
            {
                try
                {
                    var ingameUi = DreamPoeBot.Loki.Controllers.GameController.Instance?.Game?.IngameState?.IngameUi;
                    if (ingameUi != null)
                    {
                        Element menuBtn = null;
                        for (int i = (int)ingameUi.ChildCount - 1; i >= 0; i--)
                        {
                            var c = ingameUi.Children[i];
                            if (c != null && c.IsVisible)
                            {
                                menuBtn = FindVisibleTextElement(c, IsRespawnAtCheckpointMenuText, depth: 0);
                                if (menuBtn != null) break;
                            }
                        }

                        if (menuBtn != null)
                        {
                            var pos = menuBtn.CenterClickLocation();
                            var cr = LokiPoe.ClientWindowInfo.Client;
                            int cw = cr.Right - cr.Left;
                            int ch = cr.Bottom - cr.Top;
                            bool inClientRelativeBounds = pos.X > 20 && pos.X < cw - 20 &&
                                                          pos.Y > 20 && pos.Y < ch - 20;
                            if (inClientRelativeBounds)
                            {
                                Log.WarnFormat("[ResurrectionTask] Found visible Escape-menu 'respawn at checkpoint' button at client-relative {0}. Clicking...", pos);
                                MouseManager.SetMousePosition(pos, false);
                                await Coroutine.Sleep(60);
                                MouseManager.ClickLMB(pos.X, pos.Y);
                                await Coroutine.Sleep(1000);
                                return true;
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log.Debug("[ResurrectionTask] Tier 1b Escape-menu search exception: " + ex.Message);
                }
            }

            // Tier 1c: If ResurrectPanel is open with 'Wait for Party Members to Revive you' active and no enabled
            // Resurrect button was found (PoE2 disables respawn_button.IsEnable while a teammate can revive you),
            // yield cleanly instead of hammering disabled coordinates or Tier 2/3.
            try
            {
                if (LokiPoe.InGameState.ResurrectPanel.IsOpened &&
                    LokiPoe.InGameState.ResurrectPanel.IsWaitForPartyRezVisible)
                {
                    if (!_waitForPartyRezLogSw.IsRunning || _waitForPartyRezLogSw.ElapsedMilliseconds >= 10000)
                    {
                        _waitForPartyRezLogSw.Restart();
                        Log.Info("[ResurrectionTask] 'respawn_button' is disabled while 'Wait for Party Members to Revive you' is active; waiting for teammate revive.");
                    }
                    await Coroutine.Sleep(500);
                    return true;
                }
            }
            catch { }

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
