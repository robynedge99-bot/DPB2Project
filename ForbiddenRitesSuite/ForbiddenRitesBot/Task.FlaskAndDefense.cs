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
using ForbiddenRitesBot;

namespace ForbiddenRitesSuite.Bot
{
    public sealed class FlaskAndDefenseTask : ITask
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private long _lastLifeFlaskMs;
        private long _lastManaFlaskMs;
        private long _lastConvalescenceMs;
        private long _lastConvalescenceAttemptEsPct = -1;
        private bool _lastConvalescenceNoEsGain;
        private long _lastHazardEscapeMs;

        public static long ComputeConvalescenceCooldownMs(
            bool emergencyConv,
            bool degenEsConv,
            bool lastAttemptProducedNoEsGain,
            bool esIsRisingOrStable = false,
            bool criticalEsDrop = false)
        {
            if (lastAttemptProducedNoEsGain)
                return 6000;
            if (criticalEsDrop)
                return 1500;
            if (esIsRisingOrStable)
                return 6000;
            return emergencyConv ? 1500 : (degenEsConv ? 3000 : 5000);
        }
        private long _lastOmenCheckMs;
        private bool _wasEsPositive;
        private bool _esZeroTriggeredLifeFlask;

        public string Name => "FlaskAndDefenseTask";
        public string Description => "Triggers Life Flask, Mana Flask, and Convalescence ES recharge.";
        public string Author => "Antigravity";
        public string Version => "1.0.0";

        public void Start() { }
        public void Tick() { }
        public void Stop() { }
        public MessageResult Message(Message message) => MessageResult.Unprocessed;
        public async Task<LogicResult> Logic(Logic logic) => LogicResult.Unprovided;

        // exCore2/ReAgent/CustomAilments.json + Game8 Boss Encyclopedia â€” Complete PoE2 bleeding, corruption, burning, poison, shock & boss DoT buff IDs
        public static readonly string[] LethalAilmentAndDegenBuffIds =
        {
            "bleeding",
            "corrupted_blood",
            "corrupted_blood_rain",
            "physical_damage_and_bleed",
            "puncture",
            "puncture_moving",
            "demon_righteous_fire_aura",
            "fire_damage_and_ignite",
            "ground_fire_burn",
            "ignited",
            "searing_bond_in_beam",
            "caustic_cloud",
            "chaos_bond_in_beam",
            "ground_desecration",
            "ground_fungal_artillery",
            "poison",
            "viper_strike_orb",
            "seawitch_lightning_beam",
            "atlas_orion_meteor_ground",
            "shocked",
            "ground_lightning_shock",
            "tainted_viscera",
            "marked_for_consumption",
            "gamma_ray",
            "voltaxic_sulphite",
            "drought",
            "executioners_presence",
            "enervation_recovery_lock",
            "verdant_spores",
            "ground_spores",
            "mana_siphoning",
            "twilightsorceror_fire_beam_damage",
            "beam_damage"
        };

        private static async Task EnsureOmenOfAmeliorationActivatedAsync()
        {
            if (LokiPoe.InGameState.StashUi.IsOpened ||
                LokiPoe.InGameState.WorldUi.IsOpened)
            {
                return;
            }

            var mainInv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main);
            var omen = mainInv?.Items?.FirstOrDefault(i =>
                i != null && i.IsValid &&
                ((i.Name ?? string.Empty).Contains("Omen of Amelioration", StringComparison.OrdinalIgnoreCase) ||
                 (i.FullName ?? string.Empty).Contains("Omen of Amelioration", StringComparison.OrdinalIgnoreCase)));
            if (omen == null)
                return;

            bool isActivated;
            try { isActivated = omen.IsActivated; }
            catch { return; }

            if (isActivated)
                return;

            bool openedInv = false;
            if (!LokiPoe.InGameState.InventoryUi.IsOpened)
            {
                LokiPoe.Input.SimulateKeyEvent(LokiPoe.Input.Binding.open_inventory_panel, true, false, false);
                await Coroutine.Sleep(160);
                openedInv = true;
            }

            var mainCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
            var liveOmen = mainCtrl?.Inventory?.Items?.FirstOrDefault(x => x != null && x.IsValid && x.LocalId == omen.LocalId);
            if (liveOmen != null)
            {
                bool liveActivated = false;
                try { liveActivated = liveOmen.IsActivated; }
                catch { }
                if (!liveActivated)
                {
                    var useRes = mainCtrl.UseItem(liveOmen.LocalId);
                    Log.InfoFormat("[FlaskAndDefenseTask] Activated Omen of Amelioration (LocalId={0}) -> {1}", liveOmen.LocalId, useRes);
                    await Coroutine.Sleep(120);
                }
            }

            if (openedInv && LokiPoe.InGameState.InventoryUi.IsOpened && !LokiPoe.InGameState.StashUi.IsOpened)
            {
                LokiPoe.Input.SimulateKeyEvent(LokiPoe.Input.Binding.open_inventory_panel, true, false, false);
                await Coroutine.Sleep(120);
            }
        }

        private static bool HasLethalDegenOrAilment(out string activeAilment)
        {
            activeAilment = null;
            var auras = LokiPoe.Me?.Auras;
            if (auras == null) return false;

            foreach (var aura in auras)
            {
                if (aura == null) continue;
                string intName = aura.InternalName ?? string.Empty;
                if (intName.Contains("immunity", StringComparison.OrdinalIgnoreCase) ||
                    intName.Contains("utility_charm", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (LichDecayRoutineConfig.Current.IsBeamHazardAura(intName))
                {
                    activeAilment = intName;
                    return true;
                }
                for (int i = 0; i < LethalAilmentAndDegenBuffIds.Length; i++)
                {
                    if (intName.Equals(LethalAilmentAndDegenBuffIds[i], StringComparison.OrdinalIgnoreCase) ||
                        intName.Contains(LethalAilmentAndDegenBuffIds[i], StringComparison.OrdinalIgnoreCase))
                    {
                        activeAilment = intName;
                        return true;
                    }
                }
            }
            return false;
        }

        public async Task<bool> Run()
        {
            if (!BotManager.IsRunning || !LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return false;

            try
            {
                return await RunInternalAsync();
            }
            catch (Exception ex) when (!BotManager.IsRunning || !LokiPoe.IsInGame || !LokiPoe.ProcessHookManager.IsEnabled ||
                                       (ex.Message != null && ex.Message.Contains("SoftMagic", StringComparison.OrdinalIgnoreCase)))
            {
                Log.DebugFormat("[FlaskAndDefenseTask] Suppressing shutdown/auth exception: {0}", ex.Message);
                return false;
            }
        }

        private async Task<bool> RunInternalAsync()
        {
            if (!BotManager.IsRunning || !LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return false;

            // Yield to NpcDialogTask if RewardUi is open, or if NpcDialogUi is open on a non-vendor quest dialog
            if (LokiPoe.InGameState.RewardUi.IsOpened)
                return false;
            if (LokiPoe.InGameState.NpcDialogUi.IsOpened &&
                (LokiPoe.InGameState.NpcDialogUi.DialogDepth != 1 ||
                 !(LokiPoe.InGameState.NpcDialogUi.Title ?? string.Empty).Contains("Renly", StringComparison.OrdinalIgnoreCase)))
                return false;

            uint currentHash = LokiPoe.LocalData.AreaHash;
            var currentArea = LokiPoe.CurrentWorldArea;
            if (currentArea == null || currentArea.IsTown || currentArea.IsHideoutArea)
                return false;

            var s = ForbiddenRitesSettings.Instance;
            if (!s.AutoUseFlasksAndConvalescence)
                return false;

            long nowMs = _clock.ElapsedMilliseconds;

            // 1. Life Flask check (Slot 1 in PoE2 QuickFlaskHud) + ReAgent CustomAilments early DoT & Unique Boss trigger
            // Conserve flask charges during long boss fights: only raise threshold to 85% for lethal degens, or 70% for bosses;
            // also avoid double-chugging every 1.8s while HP is still above 45%.
            bool hasDegen = HasLethalDegenOrAilment(out string degenName);
            int closeHostiles = 0;
            bool nearUniqueBoss = false;
            bool anyHostileNear45 = false;
            foreach (var m in LokiPoe.ObjectManager.GetObjectsByType<Monster>())
            {
                if (m == null || !m.IsValid || m.IsDead || !m.IsAliveHostile || ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m))
                    continue;
                float d = m.Distance;
                if (d <= 45f)
                    anyHostileNear45 = true;
                if (d <= 25f)
                    closeHostiles++;
                if (m.Rarity == Rarity.Unique && d <= 65f)
                    nearUniqueBoss = true;
            }
            if (s.AutoActivateOmenOfAmelioration && !anyHostileNear45 && !nearUniqueBoss && nowMs - _lastOmenCheckMs >= 5000)
            {
                _lastOmenCheckMs = nowMs;
                await EnsureOmenOfAmeliorationActivatedAsync();
            }
            bool noEnergyShield = LokiPoe.Me.EnergyShieldMax > 0 && LokiPoe.Me.EnergyShield <= 0;
            bool esJustHitZero = false;
            if (!noEnergyShield && LokiPoe.Me.EnergyShield > 0)
            {
                _wasEsPositive = true;
                _esZeroTriggeredLifeFlask = false;
            }
            else if (noEnergyShield && _wasEsPositive && !_esZeroTriggeredLifeFlask)
            {
                _wasEsPositive = false;
                _esZeroTriggeredLifeFlask = true;
                if (LokiPoe.Me.HealthPercent <= 95f)
                    esJustHitZero = true;
            }

            int effectiveLifeThreshold = hasDegen
                ? Math.Max(s.LifeFlaskPercent, 85)
                : (closeHostiles >= 3
                    ? Math.Max(s.LifeFlaskPercent, 70)
                    : (nearUniqueBoss ? Math.Max(s.LifeFlaskPercent, 58) : s.LifeFlaskPercent));
            if (noEnergyShield)
            {
                int noEsMinThreshold = hasDegen ? 80 : (closeHostiles > 0 || nearUniqueBoss ? 75 : 70);
                effectiveLifeThreshold = Math.Max(effectiveLifeThreshold, noEsMinThreshold);
            }

            long lifeCooldownGate = noEnergyShield
                ? (LokiPoe.Me.HealthPercent <= 35 ? 250 : (LokiPoe.Me.HealthPercent <= 60 ? 600 : 1200))
                : (LokiPoe.Me.HealthPercent <= 35 ? 300 : (LokiPoe.Me.HealthPercent <= 55 ? 1200 : 2500));

            bool hasEternalLife = LokiPoe.Me.GetStat(StatTypeGGG.YourLifeCannotChangeWhileYouHaveEnergyShield) > 0;
            bool lifeLockedByEternalLife = hasEternalLife && LokiPoe.Me.EnergyShield > 0;
            bool lifeFlaskActive = LokiPoe.Me.Auras?.Any(a =>
                a != null && !string.IsNullOrEmpty(a.InternalName) &&
                a.InternalName.Contains("flask_effect_life", StringComparison.OrdinalIgnoreCase)) ?? false;

            float jitteredLifeThreshold = Math.Clamp(Humanizer.JitterFloat(effectiveLifeThreshold, 4f), 1f, 99f);
            bool isChaosInoculation = LokiPoe.Me.MaxHealth <= 1;
            bool needLifeFlaskOnEsZero = esJustHitZero && (LokiPoe.Me.HealthPercent <= 82f || degenName != null);
            if (!isChaosInoculation &&
                !lifeLockedByEternalLife &&
                (!lifeFlaskActive || LokiPoe.Me.HealthPercent <= 45f) &&
                (needLifeFlaskOnEsZero || (LokiPoe.Me.HealthPercent <= jitteredLifeThreshold && nowMs - _lastLifeFlaskMs >= lifeCooldownGate)))
            {
                var flasks = LokiPoe.InGameState.QuickFlaskHud.InventoryControl?.Inventory?.Items;
                var lifeFlask = flasks?.FirstOrDefault(f => f != null && f.CanUse &&
                    (f.Class == ItemClasses.LifeFlask || f.FullName.Contains("Life", StringComparison.OrdinalIgnoreCase)));

                if (lifeFlask != null)
                {
                    int slotToUse = lifeFlask.LocationTopLeft.X + 1;
                    if (!LokiPoe.InGameState.QuickFlaskHud.IsFlaskInCooldown(slotToUse))
                    {
                        if (LokiPoe.InGameState.QuickFlaskHud.UseFlaskInSlot(slotToUse))
                        {
                            _lastLifeFlaskMs = nowMs;
                            Log.InfoFormat("[FlaskAndDefenseTask] Used Life Flask (HP={0:F0}%, Degen={1}).",
                                LokiPoe.Me.HealthPercent, degenName ?? "None");
                            await Humanizer.SleepRangeAsync(25, 55);
                        }
                    }
                }
            }

            // 2. Mana Flask check (Slot 2 in PoE2 QuickFlaskHud)
            // Skip if Mana Flask recovery aura is already active (unless critically low <= 15% Mana),
            // so sustained Rare/Boss fights don't burn all charges every 650ms.
            bool manaFlaskActive = LokiPoe.Me.Auras?.Any(a =>
                a != null && !string.IsNullOrEmpty(a.InternalName) &&
                a.InternalName.Contains("flask_effect_mana", StringComparison.OrdinalIgnoreCase)) ?? false;
            long manaCooldownGate = LokiPoe.Me.ManaPercent <= 15 ? 1500 : 2500;
            float jitteredManaThreshold = Math.Clamp(Humanizer.JitterFloat(s.ManaFlaskPercent, 4f), 1f, 99f);
            if ((!manaFlaskActive || LokiPoe.Me.ManaPercent <= 15f) &&
                LokiPoe.Me.ManaPercent <= jitteredManaThreshold &&
                nowMs - _lastManaFlaskMs >= manaCooldownGate)
            {
                var flasks = LokiPoe.InGameState.QuickFlaskHud.InventoryControl?.Inventory?.Items;
                var manaFlask = flasks?.FirstOrDefault(f => f != null && f.CanUse &&
                    (f.Class == ItemClasses.ManaFlask || f.FullName.Contains("Mana", StringComparison.OrdinalIgnoreCase)));

                if (manaFlask != null)
                {
                    int slotToUse = manaFlask.LocationTopLeft.X + 1;
                    if (!LokiPoe.InGameState.QuickFlaskHud.IsFlaskInCooldown(slotToUse))
                    {
                        if (LokiPoe.InGameState.QuickFlaskHud.UseFlaskInSlot(slotToUse))
                        {
                            _lastManaFlaskMs = nowMs;
                            Log.InfoFormat("[FlaskAndDefenseTask] Used Mana Flask (Mana={0:F0}%).", LokiPoe.Me.ManaPercent);
                            await Humanizer.SleepRangeAsync(25, 50);
                        }
                    }
                }
            }

            // 3. Convalescence check (Energy Shield recharge skill if bound on SkillBarHud)
            // Skip if Convalescence active buff is already running so we never double-burn Second Wind charges.
            bool convalescenceActive = LokiPoe.Me.Auras?.Any(a =>
                a != null && !string.IsNullOrEmpty(a.InternalName) &&
                a.InternalName.Contains("convalescence", StringComparison.OrdinalIgnoreCase) &&
                !a.InternalName.Contains("reservation", StringComparison.OrdinalIgnoreCase)) ?? false;

            // When Eternal Life locks Life while EnergyShield > 0, save Convalescence for active combat/degen/spike
            // so natural ES recharge handles post-pack chip damage without wasting Convalescence's long cooldown.
            bool hasNearbyThreat45 = LokiPoe.ObjectManager.Objects != null &&
                LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                    .Any(m => m != null && m.IsValid && !m.IsDead && m.IsHostile && m.IsTargetable && m.Distance <= 45f);
            var decayConfig = LichDecayRoutineConfig.Current;
            bool degenEsConv = hasDegen && LokiPoe.Me.EnergyShieldPercent <= 70f;
            bool emergencyConv = ShouldTriggerEmergencyConvalescence(
                noEnergyShield,
                LokiPoe.Me.EnergyShieldPercent,
                lifeLockedByEternalLife,
                LokiPoe.Me.HealthPercent,
                decayConfig);
            float configuredEsPct = Math.Max(s.EnergyShieldSkillPercent, decayConfig.EnergyShieldEscapePercent);
            float jitteredEsThreshold = Math.Clamp(Humanizer.JitterFloat(configuredEsPct, 4f), 1f, 99f);
            float currentEsPct = LokiPoe.Me.EnergyShieldPercent;
            if (_lastConvalescenceAttemptEsPct >= 0 && nowMs - _lastConvalescenceMs >= 1400 && nowMs - _lastConvalescenceMs <= 6500)
            {
                if (currentEsPct <= _lastConvalescenceAttemptEsPct + 1f)
                    _lastConvalescenceNoEsGain = true;
                else
                    _lastConvalescenceNoEsGain = false;
            }
            else if (nowMs - _lastConvalescenceMs > 6500)
            {
                _lastConvalescenceNoEsGain = false;
            }
            bool esIsRisingOrStable = _lastConvalescenceAttemptEsPct >= 0 &&
                                      nowMs - _lastConvalescenceMs <= 6500 &&
                                      currentEsPct >= _lastConvalescenceAttemptEsPct - 5f;
            bool criticalEsDrop = emergencyConv &&
                                  currentEsPct <= 15f &&
                                  (_lastConvalescenceAttemptEsPct < 0 || currentEsPct <= _lastConvalescenceAttemptEsPct - 10f);
            long convCooldownMs = ComputeConvalescenceCooldownMs(
                emergencyConv,
                degenEsConv,
                _lastConvalescenceNoEsGain,
                esIsRisingOrStable,
                criticalEsDrop);
            long sharedConvCooldownMs = (emergencyConv || degenEsConv) ? convCooldownMs : Math.Max(convCooldownMs, 5000L);
            if (!convalescenceActive &&
                ForbiddenRitesRoutine.CanActivateConvalescenceCooldown(sharedConvCooldownMs) &&
                LokiPoe.Me.EnergyShieldMax > 20 &&
                (emergencyConv || degenEsConv || (hasNearbyThreat45 && LokiPoe.Me.EnergyShieldPercent <= jitteredEsThreshold)) &&
                nowMs - _lastConvalescenceMs >= convCooldownMs)
            {
                int convSlot = -1;
                try
                {
                    for (int slot = 1; slot <= 13; slot++)
                    {
                        Skill sk = LokiPoe.InGameState.SkillBarHud.Slot(slot);
                        if (sk != null && sk.CanUse() &&
                            (sk.Name?.Contains("Convalescence", StringComparison.OrdinalIgnoreCase) == true))
                        {
                            convSlot = slot;
                            break;
                        }
                    }

                    if (convSlot == -1)
                    {
                        var skills = LokiPoe.InGameState.SkillBarHud.Skills;
                        if (skills != null)
                        {
                            var sk = skills.FirstOrDefault(k => k != null && k.CanUse() &&
                                (k.Name?.Contains("Convalescence", StringComparison.OrdinalIgnoreCase) == true));
                            if (sk != null)
                            {
                                if (sk.Slot > 0 && sk.Slot <= 13)
                                    convSlot = sk.Slot;
                                else if (sk.Slots != null && sk.Slots.Any())
                                    convSlot = sk.Slots.FirstOrDefault(sl => sl > 0 && sl <= 13);
                            }
                        }
                    }
                }
                catch (InvalidDataException)
                {
                    convSlot = -1;
                }

                if (convSlot != -1)
                {
                    bool usedOk = false;
                    try
                    {
                        var useRes = LokiPoe.InGameState.SkillBarHud.Use(convSlot, false);
                        _lastConvalescenceMs = nowMs;
                        if (useRes == LokiPoe.InGameState.UseResult.None)
                        {
                            usedOk = true;
                            _lastConvalescenceAttemptEsPct = (long)Math.Round(LokiPoe.Me.EnergyShieldPercent);
                            ForbiddenRitesRoutine.NotifyConvalescenceActivated();
                            Log.InfoFormat("[FlaskAndDefenseTask] Activated Convalescence (ES={0:F0}%, Threshold={1:F0}%, Degen={2}).",
                                LokiPoe.Me.EnergyShieldPercent, Math.Max(decayConfig.EnergyShieldEscapePercent, ForbiddenRitesSettings.Instance.EnergyShieldSkillPercent), degenName ?? "None");
                        }
                        else
                        {
                            _lastConvalescenceNoEsGain = true;
                            Log.DebugFormat("[FlaskAndDefenseTask] Convalescence Use() returned {0}; throttling retry to 5000ms.", useRes);
                        }
                    }
                    catch (InvalidDataException) { }
                    if (usedOk)
                        await Coroutine.Sleep(60);
                }
            }

            // 3b. Critical-HP emergency Dodge Roll away from any close boss/hostile/VolatileCore threat within 28f when ES is broken (HP <= 30%, ES == 0)
            if (noEnergyShield &&
                LokiPoe.Me.HealthPercent <= 30f &&
                nowMs - _lastHazardEscapeMs >= 3500)
            {
                NetworkObject nearestThreat = null;
                float nearestThreatDist = float.MaxValue;
                foreach (var obj in LokiPoe.ObjectManager.Objects)
                {
                    if (obj == null || !obj.IsValid || obj == LokiPoe.Me)
                        continue;
                    float dist = obj.Distance;
                    if (dist > 28f || dist >= nearestThreatDist)
                        continue;

                    string oName = obj.Name ?? string.Empty;
                    string oMeta = obj.Metadata ?? string.Empty;
                    bool isVolatileCore =
                        oName.Contains("Volatile Core", StringComparison.OrdinalIgnoreCase) ||
                        oName.Contains("VolatileCore", StringComparison.OrdinalIgnoreCase) ||
                        oMeta.Contains("VolatileCore", StringComparison.OrdinalIgnoreCase) ||
                        oMeta.Contains("volatile_explode", StringComparison.OrdinalIgnoreCase) ||
                        oMeta.Contains("flameblood_volatile", StringComparison.OrdinalIgnoreCase);

                    if (isVolatileCore)
                    {
                        nearestThreat = obj;
                        nearestThreatDist = dist;
                        continue;
                    }

                    if (obj is Monster m &&
                        m.IsAliveHostile && m.IsTargetable && !m.CannotDie &&
                        !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m) &&
                        !ForbiddenRitesRoutine.IsDamageImmune(m))
                    {
                        nearestThreat = m;
                        nearestThreatDist = dist;
                    }
                }

                if (nearestThreat != null)
                {
                    Vector2i myPos = LokiPoe.MyPosition;
                    Vector2i tPos = nearestThreat.Position;
                    float dx = myPos.X - tPos.X;
                    float dy = myPos.Y - tPos.Y;
                    float len = (float)Math.Sqrt(dx * dx + dy * dy);
                    if (len < 0.1f) { dx = 1f; dy = 0f; len = 1f; }
                    Vector2i evadeDest = new Vector2i(
                        myPos.X + (int)Math.Round((dx / len) * 35f),
                        myPos.Y + (int)Math.Round((dy / len) * 35f));
                    _lastHazardEscapeMs = nowMs;
                    Log.InfoFormat("[FlaskAndDefenseTask] Critical HP ({0:F0}%, ES=0) — emergency Dodge Roll away from '{1}' ({2:F0}f) -> {3}",
                        LokiPoe.Me.HealthPercent, nearestThreat.Name, nearestThreatDist, evadeDest);
                    LokiPoe.ProcessHookManager.ClearAllKeyStates();
                    MouseManager.SetMousePos("FlaskAndDefenseTask.CriticalHpDodge", evadeDest, false);
                    LokiPoe.Input.SimulateKeyEvent(Keys.Space, true, false, true);
                    await Coroutine.Sleep(240);
                    return true;
                }
            }

            // 4. Urgent explosion dodge anytime, or post-combat ground hazard step-off (never starve CombatTask when hostiles are in range)
            if (ForbiddenRitesSuite.Routine.ForbiddenRitesRoutineSettings.Instance.AvoidGroundHazards &&
                ForbiddenRitesSuite.Routine.ForbiddenRitesRoutine.TryFindGroundHazardEscape(LokiPoe.MyPosition, out Vector2i safeSpot, out bool urgentExplosion))
            {
                if (ForbiddenRitesRoutine.TryGetAsalaSandstormShieldAnchor(LokiPoe.MyPosition, out Vector2i asalaSpot))
                {
                    // Jamanra Phase 2 Sandstorm: never dodge out of Sekhema Asala's wind-shield bubble!
                    if (LokiPoe.MyPosition.Distance(asalaSpot) > 10f)
                    {
                        PlayerMoverManager.Current?.MoveTowards(asalaSpot);
                        await Coroutine.Sleep(80);
                        return true;
                    }
                    if (safeSpot.Distance(asalaSpot) > 10f)
                        return false;
                }

                if (ShouldSuppressNonUrgentHazardInTask(
                        urgentExplosion,
                        hasDegen,
                        LokiPoe.Me.EnergyShieldMax,
                        LokiPoe.Me.EnergyShieldPercent,
                        LokiPoe.Me.HealthPercent,
                        ExpeditionRuneshapeTask.IsActivelyInteractingWithPoi))
                {
                    return false;
                }

                bool hasCombatHostiles = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                    .Any(m => m != null && m.IsValid && m.IsAliveHostile && m.IsTargetable && !m.CannotDie &&
                              !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m) &&
                              !ForbiddenRitesRoutine.IsDamageImmune(m) &&
                              m.Distance <= 55f);
                long sharedHazardCooldownMs = urgentExplosion ? 2400 : 5000;
                if ((urgentExplosion || !hasCombatHostiles) &&
                    ForbiddenRitesRoutine.IsSafeFromViperSpearWall(safeSpot) &&
                    nowMs - _lastHazardEscapeMs >= sharedHazardCooldownMs &&
                    ForbiddenRitesRoutine.MsSinceLastSharedHazardEscape() >= sharedHazardCooldownMs)
                {
                    bool healthyPoolsSkipNonUrgent = !urgentExplosion &&
                        LokiPoe.Me.HealthPercent >= 75f &&
                        (LokiPoe.Me.EnergyShieldMax <= 0 || LokiPoe.Me.EnergyShieldPercent >= 70f) &&
                        !hasDegen;
                    if (healthyPoolsSkipNonUrgent)
                    {
                        // Never cancel Spacebar Sprint / backtrack for non-urgent ground effects while HP/ES are healthy.
                        return false;
                    }
                    bool healthyPoolsInCombat = hasCombatHostiles &&
                        LokiPoe.Me.HealthPercent >= 75f &&
                        (LokiPoe.Me.EnergyShieldMax <= 0 || LokiPoe.Me.EnergyShieldPercent >= 55f) &&
                        !hasDegen;
                    if (healthyPoolsInCombat)
                    {
                        // Never let repeated hazard dodges starve CombatTask when HP/ES are healthy.
                        return false;
                    }
                    _lastHazardEscapeMs = nowMs;
                    ForbiddenRitesRoutine.NotifySharedHazardEscape();
                    bool shouldDodgeUrgent = urgentExplosion &&
                        (LokiPoe.Me.HealthPercent < 75f ||
                         (LokiPoe.Me.EnergyShieldMax > 0 && LokiPoe.Me.EnergyShieldPercent < 55f) ||
                         hasDegen);
                    Log.InfoFormat("[FlaskAndDefenseTask] Stepping off dangerous ground (urgent={0}, dodge={1}) -> {2}", urgentExplosion, shouldDodgeUrgent, safeSpot);
                    if (shouldDodgeUrgent)
                    {
                        LokiPoe.ProcessHookManager.ClearAllKeyStates();
                        MouseManager.SetMousePos("FlaskAndDefenseTask.HazardDodge", safeSpot, false);
                        LokiPoe.Input.SimulateKeyEvent(Keys.Space, true, false, true);
                        await Coroutine.Sleep(260);
                    }
                    PlayerMoverManager.Current?.MoveTowards(safeSpot);
                    await Coroutine.Sleep(80);
                    return true;
                }
            }

            // Return false so combat/looting/movement continue in the same tick!
            return false;
        }

        public static bool ShouldTriggerEmergencyConvalescence(
            bool noEnergyShield,
            float energyShieldPercent,
            bool lifeLockedByEternalLife,
            float healthPercent,
            LichDecayRoutineConfig config = null)
        {
            config ??= LichDecayRoutineConfig.Current;
            return noEnergyShield ||
                   energyShieldPercent <= config.EnergyShieldEscapePercent ||
                   (!lifeLockedByEternalLife && healthPercent <= 75f);
        }

        public static bool ShouldSuppressNonUrgentHazardInTask(
            bool urgentExplosion,
            bool hasActiveDegenOrBeam,
            int energyShieldMax,
            float energyShieldPercent,
            float healthPercent,
            bool isActivelyInteractingWithPoi)
        {
            if (urgentExplosion || hasActiveDegenOrBeam)
                return false;

            if (energyShieldMax > 0 && energyShieldPercent < 80f)
                return false;

            bool hasHealthyHazardBuffer =
                (energyShieldMax >= 300 && energyShieldPercent > 50f) ||
                (energyShieldMax < 300 && healthPercent > 70f);
            bool fullPoolsForNonUrgent =
                (energyShieldMax <= 0 || energyShieldPercent >= 95f) &&
                healthPercent >= 90f;

            return fullPoolsForNonUrgent || (hasHealthyHazardBuffer && isActivelyInteractingWithPoi);
        }
    }

}
