using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms;
using DreamPoeBot.BotFramework;
using DreamPoeBot.Common;
using DreamPoeBot.Loki;
using DreamPoeBot.Loki.Bot;
using DreamPoeBot.Loki.Bot.Pathfinding;
using DreamPoeBot.Loki.Common;
using DreamPoeBot.Loki.Coroutine;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.GameData;
using DreamPoeBot.Loki.Game.Objects;
using DreamPoeBot.Loki.RemoteMemoryObjects;
using log4net;
using Newtonsoft.Json;
using CheckBox = System.Windows.Controls.CheckBox;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Label = System.Windows.Controls.Label;
using Message = DreamPoeBot.Loki.Bot.Message;
using Orientation = System.Windows.Controls.Orientation;
using TextBox = System.Windows.Controls.TextBox;
using UserControl = System.Windows.Controls.UserControl;

namespace ForbiddenRitesSuite.Routine
{
    public partial class ForbiddenRitesRoutine
    {
        private static int GetPlayerCurseLimit()
        {
            try
            {
                var me = LokiPoe.Me;
                if (me == null)
                    return 1;
                if (me.GetStat(StatTypeGGG.CannotCastCurses) > 0 ||
                    me.GetStat(StatTypeGGG.YouCannotInflictCurses) > 0)
                    return 0;

                int extra = Math.Max(0, Math.Max(
                    me.GetStat(StatTypeGGG.NumberOfAdditionalCursesAllowed),
                    me.GetStat(StatTypeGGG.VirtualNumberOfAdditionalCursesAllowed)));
                // Do not call me.TotalCursesAllowed (queries slow ServerData passive API: 2.5-5s per combat tick in DPB2 0.4.5.107).
                return 1 + extra;
            }
            catch (InvalidDataException)
            {
                return 1;
            }
            catch
            {
                return 1;
            }
        }

        private static readonly Stopwatch _momCiCacheSw = Stopwatch.StartNew();
        private static bool _cachedMomCiActive;

        private static bool IsMomAndCiActive()
        {
            if (_momCiCacheSw.IsRunning && _momCiCacheSw.ElapsedMilliseconds < 15000)
                return _cachedMomCiActive;

            try
            {
                var me = LokiPoe.Me;
                if (me == null || me.MaxMana <= 0)
                {
                    _cachedMomCiActive = false;
                    _momCiCacheSw.Restart();
                    return false;
                }

                // Use fast in-memory player stats instead of LokiPoe.InstanceInfo.HasPassive(),
                // which takes 3.3-7.1s per call in DPB2 0.4.6.1.
                bool hasCi = me.MaxHealth == 1 ||
                             me.GetStat(StatTypeGGG.KeystoneChaosInoculation) > 0;
                if (!hasCi)
                {
                    _cachedMomCiActive = false;
                    _momCiCacheSw.Restart();
                    return false;
                }

                bool hasMoM = me.GetStat(StatTypeGGG.DamageRemovedFromManaBeforeLifePct) > 0 ||
                              me.GetStat(StatTypeGGG.BaseDamageRemovedFromManaBeforeLifePct) > 0 ||
                              me.GetStat(StatTypeGGG.VirtualKeystoneMindOverMatter) > 0 ||
                              me.GetStat(StatTypeGGG.KeystoneManaShield) > 0;
                _cachedMomCiActive = hasMoM;
                _momCiCacheSw.Restart();
                return hasMoM;
            }
            catch (InvalidDataException)
            {
                return _cachedMomCiActive;
            }
            catch
            {
                return _cachedMomCiActive;
            }
        }

        private static bool IsTotemSkill(Skill s)
        {
            if (s == null) return false;
            try
            {
                if (s.IsTotem ||
                    s.GetStat(StatTypeGGG.SkillSummonsTotems) > 0 ||
                    s.GetStat(StatTypeGGG.IsTotemObject) > 0)
                    return true;

                string name = s.Name ?? string.Empty;
                string internalName = s.InternalName ?? string.Empty;
                return name.Contains("Dark Effigy", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Totem", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Ballista", StringComparison.OrdinalIgnoreCase) ||
                       internalName.Contains("DarkEffigy", StringComparison.OrdinalIgnoreCase) ||
                       internalName.Contains("GenericDeployTotem", StringComparison.OrdinalIgnoreCase) ||
                       internalName.Contains("Totem", StringComparison.OrdinalIgnoreCase) ||
                       internalName.Contains("Ballista", StringComparison.OrdinalIgnoreCase);
            }
            catch (InvalidDataException)
            {
                return false;
            }
            catch
            {
                return false;
            }
        }

        private static bool PassesMomCiManaFloor(int slot)
        {
            try
            {
                if (!IsMomAndCiActive())
                    return true;
                if (LokiPoe.Me == null)
                    return false;
                if (LokiPoe.Me.ManaPercent >= 50f)
                    return true;
                if (ForbiddenRitesRoutineSettings.Instance.TotemsIgnoreMomCiManaFloor)
                {
                    Skill s = LokiPoe.InGameState.SkillBarHud.Slot(slot);
                    if (IsTotemSkill(s))
                        return true;
                }
                return false;
            }
            catch (InvalidDataException)
            {
                return true;
            }
        }

        private long _profHazScanMs;
        private long _profKiteMs;
        private long _profGapMs;
        private long _profSkillMs;


        private static int GetDarkEffigyTotemCap(int slotDarkEffigy)
        {
            int cap = 1;
            try
            {
                if (!LokiPoe.IsInGame || LokiPoe.Me == null)
                    return cap;

                Skill effigySkill = slotDarkEffigy >= 1 && slotDarkEffigy <= 13
                    ? LokiPoe.InGameState.SkillBarHud.Slot(slotDarkEffigy)
                    : null;

                if (Enum.TryParse<StatTypeGGG>("NumberOfTotemsAllowed", true, out var totemsAllowedStat))
                {
                    int skillCap = effigySkill?.GetStat(totemsAllowedStat) ?? 0;
                    int playerCap = LokiPoe.Me.GetStat(totemsAllowedStat);
                    cap = Math.Max(cap, Math.Max(skillCap, playerCap));
                }

                if (Enum.TryParse<StatTypeGGG>("BaseNumberOfTotemsAllowed", true, out var baseTotemsStat))
                {
                    int baseVal = Math.Max(effigySkill?.GetStat(baseTotemsStat) ?? 0, LokiPoe.Me.GetStat(baseTotemsStat));
                    int addVal = 0;
                    if (Enum.TryParse<StatTypeGGG>("NumberOfAdditionalTotemsAllowed", true, out var addTotemsStat))
                        addVal = Math.Max(effigySkill?.GetStat(addTotemsStat) ?? 0, LokiPoe.Me.GetStat(addTotemsStat));
                    if (baseVal > 0)
                        cap = Math.Max(cap, baseVal + Math.Max(0, addVal));
                }
            }
            catch { }
            return cap;
        }

        private static int FindUsableSkillSlot(params string[] skillNames)
        {
            if (skillNames == null || skillNames.Length == 0)
                return -1;

            try
            {
                if (!LokiPoe.IsInGame || LokiPoe.CurrentWorldArea == null ||
                    LokiPoe.CurrentWorldArea.IsTown || LokiPoe.CurrentWorldArea.IsHideoutArea)
                    return -1;
            }
            catch (InvalidDataException)
            {
                return -1;
            }

            return _frameSnapshot.FindUsableSlot(skillNames);
        }

        public static bool ShouldAllowLateralWiggleInTick(
            bool didAdaptiveEscapeMove,
            bool canReKite,
            bool tookBurstHits,
            int hostileCount,
            bool forceAdaptiveEscape,
            long nowMs,
            long lastWiggleMs,
            long wiggleCooldownMs = 2400)
        {
            if (didAdaptiveEscapeMove)
                return false;
            if (!canReKite || forceAdaptiveEscape)
                return false;
            if (!tookBurstHits && hostileCount < 2)
                return false;
            return nowMs - lastWiggleMs >= wiggleCooldownMs;
        }

        public static bool ShouldPerformWeaponSet2Return(
            bool autoReturnToWeaponSet1,
            int preCastWeaponSet,
            int postCastWeaponSet,
            long elapsedSinceLastReturnMs,
            long cooldownMs = 1000,
            bool hasPendingReturn = false)
        {
            if (!autoReturnToWeaponSet1 || postCastWeaponSet != 2)
                return false;
            // Only wait/return when this cast swapped 1 -> 2 OR a previous 1 -> 2 swap had its return deferred by cooldown.
            if (preCastWeaponSet == 2 && !hasPendingReturn)
                return false;
            return elapsedSinceLastReturnMs >= cooldownMs;
        }

        public static int ComputeWeaponSet2PostCastDelayMs(double castTimeMs, float healthPercent)
        {
            if (healthPercent < 65f)
                return 0;
            int set2SwapWaitMs = (castTimeMs > 0 && castTimeMs < 5000)
                ? Math.Max(55, (int)Math.Ceiling(castTimeMs) + 35)
                : 285;
            return set2SwapWaitMs > 55 ? Math.Min(set2SwapWaitMs - 55, 140) : 0;
        }

        private static bool CanUseSkillSlotWithManaCheck(int slot)
        {
            if (slot < 1 || slot > 13 || !IsInputSafe())
                return false;
            try
            {
                Skill sk = LokiPoe.InGameState.SkillBarHud.Slot(slot);
                if (sk == null || !sk.CanUse())
                    return false;
                if (sk.Cost > 0 &&
                    sk.CostType.ToString().Equals("Mana", StringComparison.OrdinalIgnoreCase) &&
                    LokiPoe.Me.Mana < sk.Cost)
                {
                    return false;
                }
                return true;
            }
            catch (InvalidDataException)
            {
                return false;
            }
            catch
            {
                return false;
            }
        }


        private static int FindAnyOffensiveSlot()
        {
            try
            {
                if (!LokiPoe.IsInGame || LokiPoe.CurrentWorldArea == null || LokiPoe.InGameState.SkillBarHud.Skills == null ||
                    LokiPoe.CurrentWorldArea.IsTown || LokiPoe.CurrentWorldArea.IsHideoutArea)
                    return -1;
            }
            catch (InvalidDataException)
            {
                return -1;
            }

            var moveSkill = LokiPoe.InGameState.SkillBarHud.LastBoundMoveSkill;
            int moveSlot = (moveSkill?.Slots != null && moveSkill.Slots.Any()) ? moveSkill.Slots.Last() : -1;

            static bool IsNonOffensive(Skill sk, string name, string internalName)
            {
                try
                {
                    if (sk != null && (sk.IsAurifiedCurse || sk.IsConsideredAura || sk.IsManaReserving))
                        return true;
                }
                catch (InvalidDataException) { }

                return name.Contains("Move", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Convalescence", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Portal", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Blink", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Dodge", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Roll", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Interaction", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("DoNothing", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("walking", StringComparison.OrdinalIgnoreCase) ||
                       internalName.Contains("DodgeRoll", StringComparison.OrdinalIgnoreCase) ||
                       internalName.Contains("Interaction", StringComparison.OrdinalIgnoreCase) ||
                       internalName.Contains("DoNothing", StringComparison.OrdinalIgnoreCase);
            }

            // 1. Primary check: inspect slots 1..8
            for (int slot = 1; slot <= 8; slot++)
            {
                if (slot == moveSlot)
                    continue;

                try
                {
                    Skill s = LokiPoe.InGameState.SkillBarHud.Slot(slot);
                    if (s == null || !s.CanUse())
                        continue;

                    string name = s.Name ?? string.Empty;
                    string internalName = s.InternalName ?? string.Empty;
                    if (IsNonOffensive(s, name, internalName))
                        continue;

                    return slot;
                }
                catch (InvalidDataException) { }
            }

            // 2. Fallback: inspect SkillBarHud.Skills
            List<Skill> activeSkills = null;
            try
            {
                activeSkills = LokiPoe.InGameState.SkillBarHud.Skills?.ToList();
            }
            catch (InvalidDataException) { }

            if (activeSkills != null)
            {
                foreach (var sk in activeSkills)
                {
                    try
                    {
                        if (sk == null || !sk.CanUse())
                            continue;
                        string name = sk.Name ?? string.Empty;
                        string internalName = sk.InternalName ?? string.Empty;
                        if (IsNonOffensive(sk, name, internalName))
                            continue;

                        if (sk.Slot > 0 && sk.Slot <= 8 && sk.Slot != moveSlot)
                            return sk.Slot;
                        if (sk.Slots != null && sk.Slots.Any())
                        {
                            int assigned = sk.Slots.FirstOrDefault(sl => sl > 0 && sl <= 8 && sl != moveSlot);
                            if (assigned > 0) return assigned;
                        }
                    }
                    catch (InvalidDataException) { }
                }
            }

            return -1;
        }

        private static bool HasPlayerAura(params string[] tokens)
        {
            if (tokens == null || tokens.Length == 0) return false;
            try
            {
                var auras = LokiPoe.Me?.Auras;
                if (auras == null) return false;
                foreach (var au in auras)
                {
                    if (au == null) continue;
                    string internalName = au.InternalName ?? string.Empty;
                    string name = au.Name ?? string.Empty;
                    for (int i = 0; i < tokens.Length; i++)
                    {
                        string t = tokens[i];
                        if (string.IsNullOrEmpty(t)) continue;
                        if (internalName.Contains(t, StringComparison.OrdinalIgnoreCase) ||
                            name.Contains(t, StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        private static async Task<bool> TryEnsureWeaponSet1Async()
        {
            if (!ForbiddenRitesRoutineSettings.Instance.AutoReturnToWeaponSet1 || !IsInputSafe())
                return false;
            try
            {
                int currentSet = LokiPoe.InstanceInfo.WeaponSet;
                if (currentSet != 2)
                {
                    _pendingWeaponSet2Return = false;
                    return false;
                }

                long nowWeaponMs = _weaponReturnSw.ElapsedMilliseconds;
                if (nowWeaponMs - _lastWeaponReturnMs >= 1000)
                {
                    _lastWeaponReturnMs = nowWeaponMs;
                    _pendingWeaponSet2Return = false;
                    Log.Debug("[ForbiddenRitesRoutine] Weapon Set 2 active without Set 2 cast; returning to Weapon Set 1 (Key X)...");
                    LokiPoe.ProcessHookManager.ClearAllKeyStates();
                    LokiPoe.Input.SimulateKeyEvent(Keys.X, true, false, false);
                    await Coroutine.Sleep(75);
                    return true;
                }
            }
            catch { }
            return false;
        }

        private static async Task TryHandlePostCastWeaponSet2ReturnAsync(double castTimeMs, int preCastWeaponSet)
        {
            if (!ForbiddenRitesRoutineSettings.Instance.AutoReturnToWeaponSet1)
            {
                _pendingWeaponSet2Return = false;
                return;
            }

            try
            {
                if (!IsInputSafe())
                    return;

                int postCastWeaponSet = LokiPoe.InstanceInfo.WeaponSet;
                if (postCastWeaponSet != 2)
                {
                    _pendingWeaponSet2Return = false;
                    return;
                }

                if (preCastWeaponSet == 1)
                    _pendingWeaponSet2Return = true;

                long nowWeaponMs = _weaponReturnSw.ElapsedMilliseconds;
                if (!ShouldPerformWeaponSet2Return(
                        ForbiddenRitesRoutineSettings.Instance.AutoReturnToWeaponSet1,
                        preCastWeaponSet,
                        postCastWeaponSet,
                        nowWeaponMs - _lastWeaponReturnMs,
                        1000,
                        _pendingWeaponSet2Return))
                {
                    return;
                }

                int postCastDelayMs = ComputeWeaponSet2PostCastDelayMs(castTimeMs, LokiPoe.Me.HealthPercent);
                if (postCastDelayMs > 0)
                    await Coroutine.Sleep(postCastDelayMs);

                nowWeaponMs = _weaponReturnSw.ElapsedMilliseconds;
                if (IsInputSafe() && LokiPoe.InstanceInfo.WeaponSet == 2 && nowWeaponMs - _lastWeaponReturnMs >= 1000)
                {
                    _lastWeaponReturnMs = nowWeaponMs;
                    _pendingWeaponSet2Return = false;
                    Log.DebugFormat("[ForbiddenRitesRoutine] Active weapon set swapped 1->2 after skill cast (wait={0}ms). Returning to Weapon Set 1 (Key X)...", postCastDelayMs);
                    LokiPoe.Input.SimulateKeyEvent(Keys.X, true, false, false);
                    await Coroutine.Sleep(80);
                }
            }
            catch { }
        }

        private static async Task<bool> CastSkillAt(int slot, Vector2i targetPosition, bool inPlace)
        {
            if (!IsInputSafe())
                return false;
            if (!PassesMomCiManaFloor(slot))
                return false;
            if (!CanUseSkillSlotWithManaCheck(slot))
                return false;

            double castTimeMs = 0;
            int preCastWeaponSet = 1;
            try
            {
                Skill castSkill = LokiPoe.InGameState.SkillBarHud.Slot(slot);
                if (castSkill != null)
                    castTimeMs = castSkill.CastTime.TotalMilliseconds;
                preCastWeaponSet = LokiPoe.InstanceInfo.WeaponSet;
            }
            catch { }

            LokiPoe.ProcessHookManager.ClearAllKeyStates();
            var useResult = LokiPoe.InGameState.SkillBarHud.UseAt(slot, inPlace, targetPosition);
            if (useResult != LokiPoe.InGameState.UseResult.None)
            {
                if (useResult == LokiPoe.InGameState.UseResult.SkillNotOnBar)
                    AppDomain.CurrentDomain.SetData("ForbiddenRites_ForceRebindSkillBar", true);
                Log.DebugFormat("[ForbiddenRitesRoutine] SkillBarHud.UseAt(slot={0}) returned {1}.", slot, useResult);
                return false;
            }

            await Coroutine.Sleep(25);
            await TryHandlePostCastWeaponSet2ReturnAsync(castTimeMs, preCastWeaponSet);
            return true;
        }

        private static async Task<bool> CastSkillOn(int slot, NetworkObject target, bool inPlace)
        {
            if (target == null || !target.IsValid)
                return false;
            if (!IsInputSafe())
                return false;
            if (!PassesMomCiManaFloor(slot))
                return false;
            if (!CanUseSkillSlotWithManaCheck(slot))
                return false;

            double castTimeMs = 0;
            int preCastWeaponSet = 1;
            try
            {
                Skill castSkill = LokiPoe.InGameState.SkillBarHud.Slot(slot);
                if (castSkill != null)
                    castTimeMs = castSkill.CastTime.TotalMilliseconds;
                preCastWeaponSet = LokiPoe.InstanceInfo.WeaponSet;
            }
            catch { }

            LokiPoe.ProcessHookManager.ClearAllKeyStates();
            var useResult = LokiPoe.InGameState.SkillBarHud.UseOn(slot, inPlace, target);
            if (useResult != LokiPoe.InGameState.UseResult.None)
            {
                if (useResult == LokiPoe.InGameState.UseResult.SkillNotOnBar)
                    AppDomain.CurrentDomain.SetData("ForbiddenRites_ForceRebindSkillBar", true);
                Log.DebugFormat("[ForbiddenRitesRoutine] SkillBarHud.UseOn(slot={0}, target={1}) returned {2}.", slot, target.Name, useResult);
                return false;
            }

            await Coroutine.Sleep(25);
            await TryHandlePostCastWeaponSet2ReturnAsync(castTimeMs, preCastWeaponSet);
            return true;
        }

        private static async Task<bool> ChannelBonestormAsync(int slot, NetworkObject target, int channelMs)
        {
            if (target == null || !target.IsValid)
                return false;
            if (!IsInputSafe())
                return false;
            if (!PassesMomCiManaFloor(slot))
                return false;

            Vector2i aimPos = target.Position;
            LokiPoe.ProcessHookManager.ClearAllKeyStates();
            var beginResult = LokiPoe.InGameState.SkillBarHud.BeginUseAt(slot, true, aimPos);
            if (beginResult != LokiPoe.InGameState.UseResult.None)
            {
                Log.DebugFormat("[ForbiddenRitesRoutine] SkillBarHud.BeginUseAt(Bonestorm slot={0}) returned {1}.", slot, beginResult);
                return false;
            }

            // Cooperative tick-driven channel: return promptly so FlaskAndDefenseTask runs at 30Hz.
            _activeChannelSlot = slot;
            _activeChannelTargetId = target.Id;
            _activeChannelEndMs = _clock.ElapsedMilliseconds + Math.Clamp(channelMs, 100, 1500);
            _activeChannelName = "Bonestorm";
            _activeChannelIsSoulExtraction = false;
            await Coroutine.Sleep(45);
            return true;
        }

        private static async Task<bool> ChannelSoulExtractionAsync(int slot, NetworkObject target, bool useOnTarget, int channelMs = 650)
        {
            if (target == null || !target.IsValid)
                return false;
            if (!IsInputSafe())
                return false;
            if (!PassesMomCiManaFloor(slot))
                return false;
            if (!CanUseSkillSlotWithManaCheck(slot))
                return false;

            LokiPoe.ProcessHookManager.ClearAllKeyStates();
            var beginResult = useOnTarget
                ? LokiPoe.InGameState.SkillBarHud.BeginUseAt(slot, true, target)
                : LokiPoe.InGameState.SkillBarHud.BeginUseAt(slot, true, target.Position);
            if (beginResult != LokiPoe.InGameState.UseResult.None)
            {
                Log.DebugFormat("[ForbiddenRitesRoutine] SkillBarHud.BeginUseAt(Soul Extraction slot={0}) returned {1}.", slot, beginResult);
                return false;
            }

            // Cooperative tick-driven channel: return promptly so FlaskAndDefenseTask runs at 30Hz.
            _activeChannelSlot = slot;
            _activeChannelTargetId = target.Id;
            _activeChannelEndMs = _clock.ElapsedMilliseconds + Math.Clamp(channelMs, 100, 1500);
            _activeChannelName = "SoulExtraction";
            _activeChannelIsSoulExtraction = true;
            await Coroutine.Sleep(45);
            return true;
        }


        public override string ToString() => $"{Name}: {Description}";

        private static UserControl BuildGui()
        {
            var settings = ForbiddenRitesRoutineSettings.Instance;
            var root = new StackPanel { Margin = new Thickness(12) };

            root.Children.Add(new TextBlock
            {
                Text = "ForbiddenRitesRoutine — Witch Chaos DoT + Totem + Minion Combat",
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 0, 6)
            });

            root.Children.Add(new TextBlock
            {
                Text = "Auto-detects bound slots (1-13) for: Contagion, Essence Drain, Dark Effigy, Despair/Enfeeble, Unearth, Sigil of Power, Bone Offering, and Chaos Bolt / Wand skills.",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8)
            });

            AddCheck(root, "Kite away when melee monsters close inside KiteDistance", settings.EnableKiting, v => settings.EnableKiting = v);
            AddCheck(root, "Evade ground hazards (ActorComponent.TryGetDeployedEffects)", settings.AvoidGroundHazards, v => settings.AvoidGroundHazards = v);
            AddCheck(root, "Auto-deploy Dark Effigy Totem on Rare/Unique & dense packs", settings.AutoDeployDarkEffigy, v => settings.AutoDeployDarkEffigy = v);
            AddCheck(root, "Auto-cast Despair / Enfeeble on Rare & Unique monsters", settings.AutoCurseRaresAndBosses, v => settings.AutoCurseRaresAndBosses = v);
            AddCheck(root, "Auto-raise Unearth Bone Constructs from usable corpses", settings.AutoSummonUnearth, v => settings.AutoSummonUnearth = v);
            AddCheck(root, "Speedrun XP Pacing: Skip 1-2 distant Normal stragglers when on/above safe XP curve", settings.SkipIsolatedWhiteStragglersOnXpPace, v => settings.SkipIsolatedWhiteStragglersOnXpPace = v);
            AddCheck(root, "Dot-and-Dash map clear (<=2 trash: ED only; 3+: 1x Contagion+ED, skip extra ED/Profane Ritual)", settings.EnableDotAndDashMapClear, v => settings.EnableDotAndDashMapClear = v);

            // --- Ritual & Totem Sustain Controls ---
            AddCheck(root, "Sustain Dark Effigy Totems during active Ritual circles", settings.SustainTotemsInRituals, v => settings.SustainTotemsInRituals = v);
            AddCheck(root, "Totems ignore MoM + CI 50% mana floor", settings.TotemsIgnoreMomCiManaFloor, v => settings.TotemsIgnoreMomCiManaFloor = v);

            // --- Weapon Set & Content Leash Controls ---
            AddCheck(root, "Return to Weapon Set 1 after casting Set 2 skills", settings.AutoReturnToWeaponSet1, v => settings.AutoReturnToWeaponSet1 = v);
            AddCheck(root, "Enable Content Leash (prevent wandering from POIs)", settings.EnableContentLeash, v => settings.EnableContentLeash = v);
            AddIntRow(root, "Content Leash Radius (20-100):", settings.ContentLeashRadius, v => settings.ContentLeashRadius = v);

            AddIntRow(root, "Combat Engagement Range (20-90):", settings.CombatRange, v => settings.CombatRange = v);
            AddIntRow(root, "Max Spell Cast Range (15-70):", settings.MaxCastRange, v => settings.MaxCastRange = v);
            AddIntRow(root, "Melee Kite Distance (6-28):", settings.KiteDistance, v => settings.KiteDistance = v);

            return new UserControl { Content = root, HorizontalAlignment = HorizontalAlignment.Stretch };
        }

        private static void AddCheck(StackPanel parent, string text, bool initial, Action<bool> onChange)
        {
            var cb = new CheckBox { Content = text, IsChecked = initial, Margin = new Thickness(0, 3, 0, 3) };
            cb.Checked += (_, _) => onChange(true);
            cb.Unchecked += (_, _) => onChange(false);
            parent.Children.Add(cb);
        }

        private static void AddIntRow(StackPanel parent, string labelText, int initial, Action<int> onChange)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 3) };
            row.Children.Add(new Label { Content = labelText, Width = 240 });
            var tb = new TextBox { Text = initial.ToString(), Width = 70 };
            tb.TextChanged += (_, _) =>
            {
                if (int.TryParse(tb.Text, out int v))
                    onChange(v);
            };
            row.Children.Add(tb);
            parent.Children.Add(row);
        }
    }
}
