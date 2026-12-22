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
    internal static class SkillBarBindHelper
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();
        private static readonly Dictionary<uint, (Stopwatch Sw, int CooldownMs)> _failedBindCooldowns = new Dictionary<uint, (Stopwatch, int)>();
        private static uint _lastAreaHash;

        private static readonly System.Reflection.PropertyInfo CanBeAssignedToSkillBarProp =
            typeof(Skill).GetProperty("CanBeAssignedToSkillBar", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
        private static readonly System.Reflection.PropertyInfo SkillWeaponSetProp =
            typeof(Skill).GetProperty("WeaponSet", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);

        internal static int SafeGetSkillWeaponSet(Skill skill)
        {
            if (skill == null || SkillWeaponSetProp == null)
                return 0;
            try
            {
                object val = SkillWeaponSetProp.GetValue(skill);
                return val != null ? Convert.ToInt32(val) : 0;
            }
            catch
            {
                return 0;
            }
        }

        internal static bool SafeCanBeAssignedToSkillBar(Skill skill)
        {
            if (skill == null)
                return false;
            if (CanBeAssignedToSkillBarProp == null)
                return true; // Fallback on DPB2 0.4.5.104 where property is absent
            try
            {
                return CanBeAssignedToSkillBarProp.GetValue(skill) is bool b ? b : true;
            }
            catch
            {
                return true;
            }
        }

        internal static void RequestRebind()
        {
            _failedBindCooldowns.Clear();
            AppDomain.CurrentDomain.SetData("ForbiddenRites_ForceRebindSkillBar", true);
        }

        private sealed class PrioritySkillSpec
        {
            public string Label { get; set; }
            public string[] Aliases { get; set; }
            public int PreferredSlot { get; set; }
            public bool IsEarlyFallback { get; set; }
        }

        private static readonly PrioritySkillSpec[] PrioritySpecs =
        {
            new PrioritySkillSpec { Label = "Essence Drain", Aliases = new[] { "Essence Drain", "Siphon", "EssenceDrain" }, PreferredSlot = 1 },
            new PrioritySkillSpec { Label = "Contagion", Aliases = new[] { "Contagion" }, PreferredSlot = 2 },
            new PrioritySkillSpec { Label = "Despair", Aliases = new[] { "Despair" }, PreferredSlot = 3 },
            new PrioritySkillSpec { Label = "Soulrend", Aliases = new[] { "Soulrend", "SoulRend" }, PreferredSlot = 5 },
            new PrioritySkillSpec { Label = "Temporal Chains", Aliases = new[] { "Temporal Chains", "TemporalChains" }, PreferredSlot = 10 },
            new PrioritySkillSpec { Label = "Unearth", Aliases = new[] { "Unearth", "BoneCone" }, PreferredSlot = 6 },
            new PrioritySkillSpec { Label = "Dark Effigy", Aliases = new[] { "Dark Effigy", "GenericDeployTotem", "DarkEffigy" }, PreferredSlot = 7 },
            new PrioritySkillSpec { Label = "Sigil of Power", Aliases = new[] { "Sigil of Power", "SigilOfPower", "CircleOfPower" }, PreferredSlot = 4 },
            new PrioritySkillSpec { Label = "Entangle", Aliases = new[] { "Entangle" }, PreferredSlot = 9 },
            new PrioritySkillSpec { Label = "Soul Extraction", Aliases = new[] { "Soul Extraction", "SoulExtraction" }, PreferredSlot = 6 },
            new PrioritySkillSpec { Label = "Profane Ritual", Aliases = new[] { "Profane Ritual", "ProfaneRitual" }, PreferredSlot = 11 },
            new PrioritySkillSpec { Label = "Frost Bomb", Aliases = new[] { "Frost Bomb", "FrostBomb" }, PreferredSlot = 12 },
            new PrioritySkillSpec { Label = "Convalescence", Aliases = new[] { "Convalescence" }, PreferredSlot = 9 },
            new PrioritySkillSpec { Label = "Bone Offering", Aliases = new[] { "Bone Offering", "BoneOffering" }, PreferredSlot = 11 },
            new PrioritySkillSpec { Label = "Power Siphon", Aliases = new[] { "Power Siphon", "PowerSiphon" }, PreferredSlot = 8 },
            // Early Act 1 starter fallback skills (only used if primary slots aren't holding core chaos skills)
            new PrioritySkillSpec { Label = "Bone Blast", Aliases = new[] { "Bone Blast", "BoneBlast" }, PreferredSlot = 1, IsEarlyFallback = true },
            new PrioritySkillSpec { Label = "Chaos Bolt", Aliases = new[] { "Chaos Bolt", "ChaosBolt" }, PreferredSlot = 1, IsEarlyFallback = true },
            new PrioritySkillSpec { Label = "Spark", Aliases = new[] { "Spark" }, PreferredSlot = 1, IsEarlyFallback = true },
            new PrioritySkillSpec { Label = "Fireball", Aliases = new[] { "Fireball" }, PreferredSlot = 1, IsEarlyFallback = true },
            new PrioritySkillSpec { Label = "Bone Cage", Aliases = new[] { "Bone Cage", "BoneCage" }, PreferredSlot = 6, IsEarlyFallback = true },
            new PrioritySkillSpec { Label = "Bonestorm", Aliases = new[] { "Bonestorm" }, PreferredSlot = 6, IsEarlyFallback = true }
        };

        internal static string[] GetEffectiveAliases(string label, string[] baseAliases)
        {
            if (string.Equals(label, "Soul Extraction", StringComparison.OrdinalIgnoreCase))
            {
                var merged = new List<string>(LichDecayRoutineConfig.Current.SoulExtractionAliases);
                if (baseAliases != null)
                    merged.AddRange(baseAliases);
                return merged
                    .Where(a => !string.IsNullOrWhiteSpace(a))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
            }
            return baseAliases ?? Array.Empty<string>();
        }

        internal static bool HasPrioritySpec(string label)
        {
            return !string.IsNullOrWhiteSpace(label) &&
                   PrioritySpecs.Any(p => string.Equals(p.Label, label, StringComparison.OrdinalIgnoreCase));
        }

        private static readonly string[] PassiveOrCommandBlocklist =
        {
            "SummonSkeleton", "Skeletal Warrior", "Skeletal Arsonist", "Skeletal Sniper",
            "Skeletal Cleric", "Skeletal Frost Mage", "Skeletal Storm Mage", "Skeletal Brute",
            "Skeletal Reaver", "Raise Zombie", "GenericMinionCommand", "Direct Minions",
            "Withering Presence", "WitheringPresence", "Grim Feast", "GrimFeast",
            "Blasphemy", "Raging Spirits", "RagingSpirits", "Blink", "Ghost Dance",
            "Wind Dancer", "Arctic Armour", "Herald", "Move", "DodgeRoll", "Interaction", "DoNothing"
        };

        private static readonly string[] BlockedSkillTags =
        {
            "Aura", "Persistent", "HasReservation", "CommandsMinions",
            "CreatesSkeletonMinion", "IsBlasphemy", "Herald", "DodgeReplacement",
            "Meta", "SkillGrantedBySupport"
        };

        public static async Task DismissSkillSelectorIfOpenAsync(string context = null)
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null)
                return;
            if (!LokiPoe.InGameState.SkillBarHud.IsSkillSelectorOpen)
                return;
            await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.SkillBarHud.IsSkillSelectorOpen, 150, 1, context ?? "SkillBarSelector");
        }

        private static bool MatchesAlias(string value, string alias)
        {
            if (string.IsNullOrEmpty(value) || string.IsNullOrEmpty(alias))
                return false;
            return value.Equals(alias, StringComparison.OrdinalIgnoreCase) ||
                   value.Contains(alias, StringComparison.OrdinalIgnoreCase);
        }

        internal static bool MatchesAnyAlias(Skill s, params string[] aliases)
        {
            if (s == null || aliases == null || aliases.Length == 0)
                return false;

            string name = string.Empty;
            string internalName = string.Empty;
            string activeDisp = string.Empty;
            string activeInternal = string.Empty;
            try
            {
                name = s.Name ?? string.Empty;
                internalName = s.InternalName ?? string.Empty;
                var act = s.ActiveSkill;
                if (act != null)
                {
                    activeDisp = act.DisplayName ?? string.Empty;
                    activeInternal = act.InternalName ?? string.Empty;
                }
            }
            catch { }

            foreach (string alias in aliases)
            {
                if (MatchesAlias(name, alias) ||
                    MatchesAlias(internalName, alias) ||
                    MatchesAlias(activeDisp, alias) ||
                    MatchesAlias(activeInternal, alias))
                {
                    return true;
                }
            }
            return false;
        }

        internal static bool IsPassiveOrSpiritOrCommandSkill(Skill s)
        {
            if (s == null) return true;
            // Convalescence reserves Spirit AND provides an active Emergency ES Recharge button on the skill bar
            if (MatchesAnyAlias(s, "Convalescence"))
                return false;

            if (MatchesAnyAlias(s, PassiveOrCommandBlocklist))
                return true;

            static bool SafeFlag(Func<bool> reader) { try { return reader(); } catch { return false; } }

            if (SafeFlag(() => s.IsConsideredAura) ||
                SafeFlag(() => s.IsAurifiedCurse) ||
                SafeFlag(() => s.SupportsMinionCount) ||
                SafeFlag(() => s.SpiritReservation > 0) ||
                SafeFlag(() => s.SpiritReservationPercent > 0) ||
                (!SafeFlag(() => SafeCanBeAssignedToSkillBar(s)) && SafeFlag(() => s.IsManaReserving)))
            {
                return true;
            }

            try
            {
                var tags = s.SkillTags;
                if (tags != null)
                {
                    foreach (string t in tags)
                    {
                        if (string.IsNullOrEmpty(t)) continue;
                        foreach (string blocked in BlockedSkillTags)
                        {
                            if (t.IndexOf(blocked, StringComparison.OrdinalIgnoreCase) >= 0)
                                return true;
                        }
                    }
                }
            }
            catch { }

            return false;
        }

        private static HashSet<int> GetProtectedMoveSlots()
        {
            var protectedSlots = new HashSet<int>();
            try
            {
                var moveSkill = LokiPoe.InGameState.SkillBarHud.LastBoundMoveSkill;
                if (moveSkill != null)
                {
                    if (moveSkill.Slot >= 1 && moveSkill.Slot <= 13)
                        protectedSlots.Add(moveSkill.Slot);
                    if (moveSkill.Slots != null)
                    {
                        foreach (int sl in moveSkill.Slots)
                        {
                            if (sl >= 1 && sl <= 13)
                                protectedSlots.Add(sl);
                        }
                    }
                }

                for (int slot = 1; slot <= 13; slot++)
                {
                    var existing = LokiPoe.InGameState.SkillBarHud.Slot(slot);
                    if (existing == null || existing.Id == 0) continue;
                    string n = existing.Name ?? string.Empty;
                    string inn = existing.InternalName ?? string.Empty;
                    if ((n.Contains("Move", StringComparison.OrdinalIgnoreCase) ||
                         inn.Contains("Move", StringComparison.OrdinalIgnoreCase)) &&
                        !inn.Contains("DodgeRoll", StringComparison.OrdinalIgnoreCase))
                    {
                        protectedSlots.Add(slot);
                    }
                }
            }
            catch { }
            return protectedSlots;
        }

        private static bool IsSkillAlreadyBoundAnywhere(string[] aliases)
        {
            for (int slot = 1; slot <= 13; slot++)
            {
                var atSlot = LokiPoe.InGameState.SkillBarHud.Slot(slot);
                if (atSlot != null && atSlot.Id != 0 && MatchesAnyAlias(atSlot, aliases))
                    return true;
            }

            // Weapon Set 2 skills (e.g. Sigil of Power) may not appear on active Set 1 SkillBarHud.Slot(1..13)
            bool isSet2Skill = aliases != null && aliases.Any(a =>
                a.Contains("Sigil of Power", StringComparison.OrdinalIgnoreCase) ||
                a.Contains("SigilOfPower", StringComparison.OrdinalIgnoreCase) ||
                a.Contains("CircleOfPower", StringComparison.OrdinalIgnoreCase));
            if (!isSet2Skill)
                return false;

            var skills = LokiPoe.InGameState.SkillBarHud.Skills;
            if (skills == null) return false;

            foreach (var s in skills)
            {
                if (s == null || s.Id == 0) continue;
                bool hasSlot = s.IsOnSkillBar ||
                               (s.Slot >= 1 && s.Slot <= 13) ||
                               (s.Slots != null && s.Slots.Any(sl => sl >= 1 && sl <= 13));
                if (hasSlot && MatchesAnyAlias(s, aliases))
                    return true;
            }

            return false;
        }

        private static bool IsSlotHoldingProtectedPrioritySkill(Skill atSlot)
        {
            if (atSlot == null || atSlot.Id == 0) return false;
            foreach (var spec in PrioritySpecs)
            {
                if (!spec.IsEarlyFallback && MatchesAnyAlias(atSlot, GetEffectiveAliases(spec.Label, spec.Aliases)))
                    return true;
            }
            return false;
        }

        private static bool IsSlotReplaceableStarter(Skill atSlot)
        {
            if (atSlot == null || atSlot.Id == 0) return true;
            string n = atSlot.Name ?? string.Empty;
            string inn = atSlot.InternalName ?? string.Empty;
            return n.Contains("Default Attack", StringComparison.OrdinalIgnoreCase) ||
                   n.Equals("Attack", StringComparison.OrdinalIgnoreCase) ||
                   n.Contains("DoNothing", StringComparison.OrdinalIgnoreCase) ||
                   inn.Contains("DoNothing", StringComparison.OrdinalIgnoreCase) ||
                   n.Contains("Spark", StringComparison.OrdinalIgnoreCase) ||
                   n.Contains("Fireball", StringComparison.OrdinalIgnoreCase) ||
                   n.Contains("Bone Blast", StringComparison.OrdinalIgnoreCase);
        }

        private static int SelectTargetSlot(PrioritySkillSpec spec, HashSet<int> protectedMoveSlots)
        {
            if (!protectedMoveSlots.Contains(spec.PreferredSlot))
            {
                var cur = LokiPoe.InGameState.SkillBarHud.Slot(spec.PreferredSlot);
                if (cur == null || cur.Id == 0)
                    return spec.PreferredSlot;
                if (!spec.IsEarlyFallback && !IsSlotHoldingProtectedPrioritySkill(cur))
                    return spec.PreferredSlot;
            }

            int[] scanOrder = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13 };
            foreach (int slot in scanOrder)
            {
                if (protectedMoveSlots.Contains(slot)) continue;
                var cur = LokiPoe.InGameState.SkillBarHud.Slot(slot);
                if (cur == null || cur.Id == 0)
                    return slot;
            }

            if (!spec.IsEarlyFallback)
            {
                foreach (int slot in scanOrder)
                {
                    if (protectedMoveSlots.Contains(slot)) continue;
                    var cur = LokiPoe.InGameState.SkillBarHud.Slot(slot);
                    if (!IsSlotHoldingProtectedPrioritySkill(cur) && IsSlotReplaceableStarter(cur))
                        return slot;
                }
            }

            return -1;
        }

        private static bool IsBindOnCooldown(uint skillId)
        {
            if (_failedBindCooldowns.TryGetValue(skillId, out var entry))
            {
                if (entry.Sw.ElapsedMilliseconds < entry.CooldownMs)
                    return true;
                _failedBindCooldowns.Remove(skillId);
            }
            return false;
        }

        private static void RecordBindFailureCooldown(uint skillId, int cooldownMs)
        {
            if (_failedBindCooldowns.TryGetValue(skillId, out var entry))
            {
                entry.Sw.Restart();
                _failedBindCooldowns[skillId] = (entry.Sw, cooldownMs);
            }
            else
            {
                _failedBindCooldowns[skillId] = (Stopwatch.StartNew(), cooldownMs);
            }
        }

        internal static bool HasAnyUnboundPrioritySkill()
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead)
                return false;

            uint currentHash = LokiPoe.LocalData.AreaHash;
            if (currentHash != _lastAreaHash)
            {
                _lastAreaHash = currentHash;
                _failedBindCooldowns.Clear();
            }

            var skills = LokiPoe.InGameState.SkillBarHud.Skills;
            if (skills == null)
                return false;

            bool hasCoreChaos = IsSkillAlreadyBoundAnywhere(new[] { "Essence Drain", "Siphon", "EssenceDrain" }) &&
                                IsSkillAlreadyBoundAnywhere(new[] { "Contagion" });
            var protectedMoveSlots = GetProtectedMoveSlots();

            foreach (var spec in PrioritySpecs)
            {
                if (spec.IsEarlyFallback && hasCoreChaos)
                    continue;
                string[] aliases = GetEffectiveAliases(spec.Label, spec.Aliases);
                if (IsSkillAlreadyBoundAnywhere(aliases))
                    continue;

                var candidate = skills
                    .Where(s =>
                    {
                        if (s == null || s.Id == 0 || IsBindOnCooldown(s.Id))
                            return false;
                        if (s.Slot > 0 && s.Slot <= 13)
                            return false;
                        if (s.Slots != null && s.Slots.Any(sl => sl >= 1 && sl <= 13))
                            return false;
                        if (IsPassiveOrSpiritOrCommandSkill(s))
                            return false;
                        if (!SafeCanBeAssignedToSkillBar(s) && !(s.IsCastable || s.CanUse(false, true, true)))
                            return false;
                        return MatchesAnyAlias(s, aliases);
                    })
                    .OrderBy(s => SafeCanBeAssignedToSkillBar(s) ? 0 : 1)
                    .ThenBy(s => spec.Label.Equals("Sigil of Power", StringComparison.OrdinalIgnoreCase)
                        ? (SafeGetSkillWeaponSet(s) == 2 ? 0 : 1)
                        : (SafeGetSkillWeaponSet(s) == 1 ? 0 : 1))
                    .FirstOrDefault();

                if (candidate == null)
                    continue;

                int targetSlot = SelectTargetSlot(spec, protectedMoveSlots);
                if (targetSlot >= 1 && targetSlot <= 13)
                    return true;
            }

            return false;
        }

        public static async Task<bool> BindMissingPrioritySkillsAsync(int maxBindsPerCall = 1, string callerName = "AutoBindSkillBarTask")
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return false;

            uint currentHash = LokiPoe.LocalData.AreaHash;
            if (currentHash != _lastAreaHash)
            {
                _lastAreaHash = currentHash;
                _failedBindCooldowns.Clear();
            }

            await DismissSkillSelectorIfOpenAsync(callerName + ".PreCheck");
            if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return false;

            if (LokiPoe.StateManager.IsEscapeStateActive)
                return false;

            var skills = LokiPoe.InGameState.SkillBarHud.Skills;
            if (skills == null)
                return false;

            bool hasCoreChaos = IsSkillAlreadyBoundAnywhere(new[] { "Essence Drain", "Siphon", "EssenceDrain" }) &&
                                IsSkillAlreadyBoundAnywhere(new[] { "Contagion" });
            var protectedMoveSlots = GetProtectedMoveSlots();
            int bindsPerformed = 0;

            foreach (var spec in PrioritySpecs)
            {
                if (bindsPerformed >= maxBindsPerCall)
                    break;

                if (spec.IsEarlyFallback && hasCoreChaos)
                    continue;

                string[] aliases = GetEffectiveAliases(spec.Label, spec.Aliases);
                if (IsSkillAlreadyBoundAnywhere(aliases))
                    continue;

                var candidate = skills
                    .Where(s =>
                    {
                        if (s == null || s.Id == 0 || IsBindOnCooldown(s.Id))
                            return false;
                        if (s.Slot > 0 && s.Slot <= 13)
                            return false;
                        if (s.Slots != null && s.Slots.Any(sl => sl >= 1 && sl <= 13))
                            return false;
                        if (IsPassiveOrSpiritOrCommandSkill(s))
                            return false;
                        if (!SafeCanBeAssignedToSkillBar(s) && !(s.IsCastable || s.CanUse(false, true, true)))
                            return false;
                        return MatchesAnyAlias(s, aliases);
                    })
                    .OrderBy(s => SafeCanBeAssignedToSkillBar(s) ? 0 : 1)
                    .ThenBy(s => spec.Label.Equals("Sigil of Power", StringComparison.OrdinalIgnoreCase)
                        ? (SafeGetSkillWeaponSet(s) == 2 ? 0 : 1)
                        : (SafeGetSkillWeaponSet(s) == 1 ? 0 : 1))
                    .FirstOrDefault();

                if (candidate == null)
                    continue;

                int targetSlot = SelectTargetSlot(spec, protectedMoveSlots);
                if (targetSlot < 1 || targetSlot > 13)
                    continue;

                Log.InfoFormat("[{0}] Assigning unslotted skill '{1}' ({2}) to Slot {3}...",
                    callerName, candidate.Name, candidate.InternalName, targetSlot);
                var res = LokiPoe.InGameState.SkillBarHud.SetSlot(targetSlot, candidate);
                Log.InfoFormat("[{0}] SetSlot({1}) result: {2}", callerName, targetSlot, res);

                await Coroutine.Sleep(150);
                await DismissSkillSelectorIfOpenAsync(callerName + ".PostSetSlot");

                if (res == LokiPoe.InGameState.SetSlotResult.None)
                {
                    bindsPerformed++;
                    if (maxBindsPerCall == 1)
                        return true;
                }
                else
                {
                    int cooldownMs = res == LokiPoe.InGameState.SetSlotResult.UiNotOpen ? 3000 : 25000;
                    RecordBindFailureCooldown(candidate.Id, cooldownMs);
                }

                if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled || LokiPoe.StateManager.IsEscapeStateActive)
                    break;
            }

            return bindsPerformed > 0;
        }
    }

    // =========================================================================
    // TASK: AutoBindSkillBarTask â€” Auto-Assign Usable Gems to Skill Bar Hotkeys
    // =========================================================================
    public sealed class AutoBindSkillBarTask : ITask
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();
        private readonly Stopwatch _runSw = Stopwatch.StartNew();

        public static bool SafeCanBeAssignedToSkillBar(Skill skill) => SkillBarBindHelper.SafeCanBeAssignedToSkillBar(skill);
        public string Name => "AutoBindSkillBarTask";
        public string Description => "Automatically maps usable unslotted skills (e.g. Essence Drain/Siphon, Contagion, Dark Effigy) to open skill bar hotkeys.";
        public string Author => "Antigravity";
        public string Version => "1.1.0";

        public void Start() => _runSw.Restart();
        public void Tick() { }
        public void Stop() { }
        public MessageResult Message(Message message) => MessageResult.Unprocessed;
        public async Task<LogicResult> Logic(Logic logic) => LogicResult.Unprovided;

        public async Task<bool> Run()
        {
            if (!BotManager.IsRunning || !LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return false;

            // Never overwrite non-Witch build skill bars (e.g., Duelist Squirechair_Autobomber_1_0)
            // with hardcoded Witch Essence Drain / Contagion bindings.
            string activeProfile = ForbiddenRitesSettings.Instance?.ActiveBuildProfileName ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(activeProfile) &&
                !activeProfile.Contains("Witch", StringComparison.OrdinalIgnoreCase) &&
                !activeProfile.Contains("ED_Contagion", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            try
            {
                return await RunInternalAsync();
            }
            catch (Exception ex) when (!BotManager.IsRunning || !LokiPoe.IsInGame || !LokiPoe.ProcessHookManager.IsEnabled ||
                                       (ex.Message != null && ex.Message.Contains("SoftMagic", StringComparison.OrdinalIgnoreCase)))
            {
                Log.DebugFormat("[AutoBindSkillBarTask] Suppressing shutdown/auth exception: {0}", ex.Message);
                return false;
            }
        }

        private async Task<bool> RunInternalAsync()
        {
            if (!BotManager.IsRunning || !LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return false;

            // Never overwrite non-Witch build skill bars (e.g., Duelist Squirechair_Autobomber_1_0)
            // with hardcoded Witch Essence Drain / Contagion bindings.
            string activeProfile = ForbiddenRitesSettings.Instance?.ActiveBuildProfileName ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(activeProfile) &&
                !activeProfile.Contains("Witch", StringComparison.OrdinalIgnoreCase) &&
                !activeProfile.Contains("ED_Contagion", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            // Yield to modal UIs so we never call SkillBarHud.SetSlot while shopping, stashing, trading, or managing Atlas/Conquerors
            if (LokiPoe.InGameState.RewardUi.IsOpened ||
                LokiPoe.InGameState.StashUi.IsOpened ||
                LokiPoe.InGameState.TradeUi.IsOpened ||
                LokiPoe.InGameState.MerchantUI.IsOpened ||
                LokiPoe.InGameState.CurrencyExchangeUi.IsOpened ||
                LokiPoe.InGameState.ReforgingBenchUi.IsOpened ||
                LokiPoe.InGameState.AtlasUi.IsOpened ||
                LokiPoe.InGameState.AtlasSkillsUi.IsOpened ||
                LokiPoe.InGameState.SkillGemPanelUi.IsOpened ||
                ConquerorsStrongholdTask.HasActiveConquerorsUi())
                return false;
            if (LokiPoe.InGameState.NpcDialogUi.IsOpened &&
                (LokiPoe.InGameState.NpcDialogUi.DialogDepth != 1 ||
                 !(LokiPoe.InGameState.NpcDialogUi.Title ?? string.Empty).Contains("Renly", StringComparison.OrdinalIgnoreCase)))
                return false;

            bool forceRebind = AppDomain.CurrentDomain.GetData("ForbiddenRites_ForceRebindSkillBar") is bool fb && fb;
            if (forceRebind)
            {
                AppDomain.CurrentDomain.SetData("ForbiddenRites_ForceRebindSkillBar", null);
            }
            else if (_runSw.ElapsedMilliseconds < 2500)
            {
                return false;
            }
            _runSw.Restart();

            if (!LokiPoe.InGameState.SkillBarHud.IsSkillSelectorOpen &&
                !SkillBarBindHelper.HasAnyUnboundPrioritySkill())
            {
                return false;
            }

            return await SkillBarBindHelper.BindMissingPrioritySkillsAsync(maxBindsPerCall: 1, callerName: "AutoBindSkillBarTask");
        }
    }

    // =========================================================================
    // TASK: AutoAllocatePassivesTask â€” Auto-Allocate & Cost-Effective Respec
    // =========================================================================
}
