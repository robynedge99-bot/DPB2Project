using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;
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
using Message = DreamPoeBot.Loki.Bot.Message;

namespace ForbiddenRitesSuite.SquirechairRoutine
{
    /// <summary>
    /// Dedicated IRoutine for Ruetoo's PoE2 1.0 Squirechair Autobomber (Duelist).
    /// Completely separate from ForbiddenRitesRoutine (Witch ED/Contagion).
    /// Stages: Leveling 1-40 (Bloodied Blade / Charged Slash) -> 41-55 (Eviscerate) ->
    /// 56+ (Summon Squire + Holyflame Link + Banners + Engage/Freezing Mark boss burst).
    /// </summary>
    public sealed class SquirechairRoutine : IRoutine
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();
        private readonly Stopwatch _engageCd = new Stopwatch();
        private readonly Stopwatch _freezingMarkCd = new Stopwatch();
        private readonly Stopwatch _bannerCd = new Stopwatch();
        private readonly Stopwatch _linkCd = new Stopwatch();
        private readonly Stopwatch _squireCd = new Stopwatch();
        private readonly Stopwatch _tornadoCd = new Stopwatch();
        private readonly Stopwatch _frostBombCd = new Stopwatch();
        private readonly Stopwatch _dodgeCd = new Stopwatch();
        private readonly Stopwatch _moveLogCd = new Stopwatch();
        private readonly Stopwatch _skillLogCd = new Stopwatch();
        private UserControl _gui;

        private static readonly string[] IgnoredDaemonSubstrings =
        {
            "LeagueAffliction/DoodadDaemons/",
            "Monsters/InvisibleFire/",
            "LeagueRitual/",
            "OfferingSpike",
            "CaptainRothBossCannon",
            "Azmerian",
            "SpiritOfTheOwl",
            "OwlSpirit",
            "AbyssFish",
            "Abyss_Fish",
            "NecromancerOrb",
            "/attachments"
        };

        public string Name => "SquirechairRoutine";
        public string Description => "Dedicated Duelist Squirechair Autobomber routine (1-40 Blade/Slash -> 41-55 Eviscerate -> 56+ Summon Squire + Banners + Engage/Freezing Mark).";
        public string Author => "Antigravity";
        public string Version => "1.0.0";
        public JsonSettings Settings => null;
        public UserControl Control => _gui ??= BuildGui();

        private UserControl BuildGui()
        {
            var tb = new TextBlock
            {
                Text = "SquirechairRoutine (v1.0.0) — Dedicated PoE2 1.0 Duelist Squirechair Autobomber.\n" +
                       "• Lv 1-40: Engage (rare/unique) → Freezing Mark → Charged Slash (AoE) → Bloodied Blade\n" +
                       "• Lv 41-55: Engage → Eviscerate → Freezing Mark\n" +
                       "• Lv 56+: Summon Squire + Holyflame Link + War Banner + Engage/Freezing Mark (boss burst) + Tornado / Frost Bomb\n" +
                       "Completely separate from ForbiddenRitesRoutine (Witch).",
                Margin = new System.Windows.Thickness(12),
                TextWrapping = System.Windows.TextWrapping.Wrap
            };
            return new UserControl { Content = tb };
        }

        public void Initialize()
        {
            Log.Info("[SquirechairRoutine] Initialized.");
        }

        public void Deinitialize()
        {
            _gui = null;
        }

        public void Start()
        {
            _engageCd.Reset();
            _freezingMarkCd.Reset();
            _bannerCd.Reset();
            _linkCd.Reset();
            _squireCd.Reset();
            _tornadoCd.Reset();
            _frostBombCd.Reset();
            _dodgeCd.Reset();
            _moveLogCd.Reset();
            _skillLogCd.Reset();
            Log.Info("[SquirechairRoutine] Started.");
        }

        public void Tick() { }

        public void Stop()
        {
            Log.Info("[SquirechairRoutine] Stopped.");
        }

        public MessageResult Message(Message message) => MessageResult.Unprocessed;

        public async Task<LogicResult> Logic(Logic logic)
        {
            if (logic == null || logic.Id != "hook_combat")
                return LogicResult.Unprovided;

            if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return LogicResult.Unprovided;

            if (LokiPoe.CurrentWorldArea == null || LokiPoe.CurrentWorldArea.IsTown || LokiPoe.CurrentWorldArea.IsHideoutArea)
                return LogicResult.Unprovided;

            int level = Math.Max(1, LokiPoe.Me.Level);
            var hostiles = GetValidHostiles(65f);
            if (hostiles.Count == 0)
                return LogicResult.Unprovided;

            var target = hostiles
                .OrderByDescending(m => m.Rarity == Rarity.Unique ? 3 : m.Rarity == Rarity.Rare ? 2 : m.Rarity == Rarity.Magic ? 1 : 0)
                .ThenBy(m => m.Distance)
                .FirstOrDefault();

            if (target == null)
                return LogicResult.Unprovided;

            bool isRareOrUnique = target.Rarity == Rarity.Rare || target.Rarity == Rarity.Unique;
            float dist = target.Distance;
            int closeHostiles = hostiles.Count(m => m.Distance <= 25f);

            // 1. Level 56+ Squire upkeep (Summon Squire + Holyflame Link)
            if (level >= 56)
            {
                if ((!_squireCd.IsRunning || _squireCd.ElapsedMilliseconds >= 8000) &&
                    !HasFriendlySquire() &&
                    TryUseSkillByName(new[] { "Summon Squire" }, LokiPoe.Me.Position))
                {
                    _squireCd.Restart();
                    await Coroutine.Sleep(150);
                    return LogicResult.Provided;
                }

                if ((!_linkCd.IsRunning || _linkCd.ElapsedMilliseconds >= 10000) &&
                    !PlayerHasAura("holyflame_link"))
                {
                    var squire = FindFriendlySquire();
                    if (squire != null && squire.Distance <= 45f &&
                        TryUseSkillByName(new[] { "Holyflame Link" }, squire.Position))
                    {
                        _linkCd.Restart();
                        await Coroutine.Sleep(120);
                        return LogicResult.Provided;
                    }
                }

                if ((!_bannerCd.IsRunning || _bannerCd.ElapsedMilliseconds >= 12000) &&
                    closeHostiles >= 1 &&
                    TryUseSkillByName(new[] { "War Banner" }, LokiPoe.Me.Position))
                {
                    _bannerCd.Restart();
                    await Coroutine.Sleep(120);
                    return LogicResult.Provided;
                }
            }

            // 2. Boss / Rare opener: Engage (parried 105% MORE dmg) -> Freezing Mark
            if (isRareOrUnique && dist <= 28f &&
                (!_engageCd.IsRunning || _engageCd.ElapsedMilliseconds >= 4000) &&
                TryUseSkillByName(new[] { "Engage" }, target.Position))
            {
                _engageCd.Restart();
                await Coroutine.Sleep(250); // respect PoE2 weapon-swap timing
                return LogicResult.Provided;
            }

            if (isRareOrUnique && dist <= 45f &&
                (!_freezingMarkCd.IsRunning || _freezingMarkCd.ElapsedMilliseconds >= 6000) &&
                TryUseSkillByName(new[] { "Freezing Mark" }, target.Position))
            {
                _freezingMarkCd.Restart();
                await Coroutine.Sleep(200);
                return LogicResult.Provided;
            }

            // 2b. Low-HP disengage against melee bursts (e.g. Flesh Larva / Devourer)
            if (LokiPoe.Me.HealthPercent < 40f && dist < 20f &&
                (!_dodgeCd.IsRunning || _dodgeCd.ElapsedMilliseconds >= 2500) &&
                PlayerMoverManager.Current != null)
            {
                _dodgeCd.Restart();
                var myPos = LokiPoe.Me.Position;
                int dx = myPos.X - target.Position.X;
                int dy = myPos.Y - target.Position.Y;
                float len = (float)Math.Sqrt(dx * dx + dy * dy);
                if (len > 0.1f)
                {
                    var retreat = new Vector2i(
                        myPos.X + (int)(dx / len * 26f),
                        myPos.Y + (int)(dy / len * 26f));
                    PlayerMoverManager.Current.MoveTowards(retreat);
                    Log.InfoFormat("[SquirechairRoutine] Low HP ({0:F0}%) — disengaging from '{1}' ({2:F1}f).",
                        LokiPoe.Me.HealthPercent, target.Name, dist);
                    await Coroutine.Sleep(150);
                    return LogicResult.Provided;
                }
            }

            // 3. Stage-specific combat rotation
            if (level >= 56)
            {
                if (closeHostiles >= 2 && dist <= 40f &&
                    (!_tornadoCd.IsRunning || _tornadoCd.ElapsedMilliseconds >= 4500) &&
                    TryUseSkillByName(new[] { "Tornado" }, target.Position))
                {
                    _tornadoCd.Restart();
                    await Coroutine.Sleep(120);
                    return LogicResult.Provided;
                }

                if (isRareOrUnique && dist <= 35f &&
                    (!_frostBombCd.IsRunning || _frostBombCd.ElapsedMilliseconds >= 4000) &&
                    TryUseSkillByName(new[] { "Frost Bomb" }, target.Position))
                {
                    _frostBombCd.Restart();
                    await Coroutine.Sleep(120);
                    return LogicResult.Provided;
                }

                // Zero-button Squirechair: walk toward pack so Squire clears
                if (dist > 28f && PlayerMoverManager.Current != null)
                {
                    PlayerMoverManager.Current.MoveTowards(target.Position);
                    await Coroutine.Sleep(80);
                    return LogicResult.Provided;
                }
                return LogicResult.Provided;
            }

            // Melee leveling stages (1-40 and 41-55):
            // Large Unique bosses (e.g. The Devourer) have unwalkable centers, so engage from 34f (26f for normal/magic).
            float maxMeleeDist = target.Rarity == Rarity.Unique ? 34f : 26f;
            if (dist > maxMeleeDist && PlayerMoverManager.Current != null)
            {
                PlayerMoverManager.Current.MoveTowards(target.Position);
                if (!_moveLogCd.IsRunning || _moveLogCd.ElapsedMilliseconds >= 4000)
                {
                    _moveLogCd.Restart();
                    Log.DebugFormat("[SquirechairRoutine] Closing to '{0}' (dist={1:F1}, max={2:F0}, Lv={3}).", target.Name, dist, maxMeleeDist, level);
                }
                await Coroutine.Sleep(60);
                return LogicResult.Provided;
            }

            if (level >= 41)
            {
                // Ruetoo 41-55 combo (live PoE2 1.0 mechanics):
                // • Engage (424ms Set1 dual Greentusk, 0ms CD, 38 mana): applies Parried (+105% MORE dmg)
                //   + Cold/Potent Exposure + generates Frenzy Charges on hit (without removing Parried!).
                // • Eviscerate (356ms Set1 / 498ms Set2, 0ms CD, 82 mana): RequiresCharges & ConsumesFrenzyChargesOnUse.
                // • Freezing Mark (500ms cast, 500ms CD, 47 mana): buffs extra Cold damage when Marked target freezes.
                int frenzy = 0;
                try { frenzy = LokiPoe.Me.FrenzyCharges; } catch { }

                bool wantEngageFirst = frenzy < 2 && (frenzy == 0 || isRareOrUnique || !_engageCd.IsRunning || _engageCd.ElapsedMilliseconds >= 1800);
                if (wantEngageFirst && TryUseSkillByName(new[] { "Engage" }, target.Position))
                {
                    _engageCd.Restart();
                    await Coroutine.Sleep(250);
                    return LogicResult.Provided;
                }

                if (frenzy > 0 && TryUseSkillByName(new[] { "Eviscerate" }, target.Position))
                {
                    await Coroutine.Sleep(180);
                    return LogicResult.Provided;
                }

                if (TryUseSkillByName(new[] { "Engage" }, target.Position))
                {
                    _engageCd.Restart();
                    await Coroutine.Sleep(180);
                    return LogicResult.Provided;
                }

                if (TryUseFallbackMeleeSkill(target.Position))
                {
                    await Coroutine.Sleep(90);
                    return LogicResult.Provided;
                }
            }
            else
            {
                if (closeHostiles >= 2 &&
                    (TryUseSkillByName(new[] { "Charged Slash" }, target.Position) ||
                     TryUseSkillByName(new[] { "Fangs of Agnar", "ArcticDivide" }, target.Position)))
                {
                    await Coroutine.Sleep(100);
                    return LogicResult.Provided;
                }

                if (TryUseSkillByName(new[] { "Bloodied Blade" }, target.Position) ||
                    TryUseSkillByName(new[] { "Fangs of Agnar", "ArcticDivide" }, target.Position) ||
                    TryUseSkillByName(new[] { "Charged Slash" }, target.Position) ||
                    TryUseSkillByName(new[] { "Engage" }, target.Position) ||
                    TryUseFallbackMeleeSkill(target.Position))
                {
                    await Coroutine.Sleep(90);
                    return LogicResult.Provided;
                }
            }

            return LogicResult.Unprovided;
        }

        private static List<Monster> GetValidHostiles(float maxRange)
        {
            var result = new List<Monster>();
            try
            {
                var mobs = LokiPoe.ObjectManager.GetObjectsByType<Monster>();
                if (mobs == null) return result;
                foreach (var m in mobs)
                {
                    if (m == null || !m.IsValid || !m.IsAliveHostile || !m.IsTargetable || m.IsHidden || m.IsImprisoned || m.CannotDie || m.Distance > maxRange)
                        continue;
                    string meta = m.Metadata ?? string.Empty;
                    string name = m.Name ?? string.Empty;
                    bool ignored = IgnoredDaemonSubstrings.Any(sub =>
                        meta.Contains(sub, StringComparison.OrdinalIgnoreCase) ||
                        name.Contains(sub, StringComparison.OrdinalIgnoreCase));
                    if (!ignored)
                        result.Add(m);
                }
            }
            catch { }
            return result;
        }

        private static bool PlayerHasAura(string namePart)
        {
            try
            {
                var auras = LokiPoe.Me.Auras;
                if (auras == null) return false;
                return auras.Any(a => a != null &&
                    ((a.Name ?? string.Empty).Contains(namePart, StringComparison.OrdinalIgnoreCase) ||
                     (a.InternalName ?? string.Empty).Contains(namePart, StringComparison.OrdinalIgnoreCase)));
            }
            catch { return false; }
        }

        private static Monster FindFriendlySquire()
        {
            try
            {
                return LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                    .FirstOrDefault(m => m != null && m.IsValid && !m.IsDead && !m.IsHostile &&
                        ((m.Name ?? string.Empty).Contains("Squire", StringComparison.OrdinalIgnoreCase) ||
                         (m.Metadata ?? string.Empty).Contains("Squire", StringComparison.OrdinalIgnoreCase)));
            }
            catch { return null; }
        }

        private static bool HasFriendlySquire() => FindFriendlySquire() != null;

        private bool TryUseSkillByName(string[] names, Vector2i position)
        {
            try
            {
                var skills = LokiPoe.InGameState.SkillBarHud.SkillBarSkills;
                if (skills == null) return false;
                for (int i = 0; i < skills.Count; i++)
                {
                    var sk = skills[i];
                    if (sk == null || sk.IsOnCooldown || !sk.CanUse())
                        continue;
                    string sName = sk.Name ?? string.Empty;
                    string iName = sk.InternalName ?? string.Empty;
                    if (names.Any(n => sName.Contains(n, StringComparison.OrdinalIgnoreCase) ||
                                       iName.Contains(n, StringComparison.OrdinalIgnoreCase)))
                    {
                        var res = LokiPoe.InGameState.SkillBarHud.UseAt(sk.Slot, false, position);
                        if (!_skillLogCd.IsRunning || _skillLogCd.ElapsedMilliseconds >= 2000)
                        {
                            _skillLogCd.Restart();
                            Log.InfoFormat("[SquirechairRoutine] Cast '{0}' (slot={1}, result={2}).", sName, sk.Slot, res);
                        }
                        return res == LokiPoe.InGameState.UseResult.None;
                    }
                }
            }
            catch { }
            return false;
        }

        private bool TryUseFallbackMeleeSkill(Vector2i position)
        {
            try
            {
                var skills = LokiPoe.InGameState.SkillBarHud.SkillBarSkills;
                if (skills == null) return false;
                foreach (var sk in skills)
                {
                    if (sk == null || sk.IsOnCooldown || !sk.CanUse())
                        continue;
                    string sName = sk.Name ?? string.Empty;
                    string iName = sk.InternalName ?? string.Empty;
                    if (sName.Contains("Move", StringComparison.OrdinalIgnoreCase) ||
                        sName.Contains("Portal", StringComparison.OrdinalIgnoreCase) ||
                        sName.Contains("Dodge", StringComparison.OrdinalIgnoreCase) ||
                        sName.Contains("Walk", StringComparison.OrdinalIgnoreCase) ||
                        sName.Contains("Interact", StringComparison.OrdinalIgnoreCase) ||
                        sName.Contains("Raise Shield", StringComparison.OrdinalIgnoreCase) ||
                        iName.Contains("ShieldBlock", StringComparison.OrdinalIgnoreCase) ||
                        sName.Contains("Parry", StringComparison.OrdinalIgnoreCase) ||
                        sName.Contains("Contagion", StringComparison.OrdinalIgnoreCase) ||
                        sName.Contains("Essence Drain", StringComparison.OrdinalIgnoreCase) ||
                        sName.Contains("Despair", StringComparison.OrdinalIgnoreCase) ||
                        sName.Contains("Unearth", StringComparison.OrdinalIgnoreCase) ||
                        sName.Contains("Spark", StringComparison.OrdinalIgnoreCase) ||
                        sName.Contains("Withering", StringComparison.OrdinalIgnoreCase) ||
                        sName.Contains("Chaos Bolt", StringComparison.OrdinalIgnoreCase))
                        continue;
                    var res = LokiPoe.InGameState.SkillBarHud.UseAt(sk.Slot, false, position);
                    if (!_skillLogCd.IsRunning || _skillLogCd.ElapsedMilliseconds >= 2000)
                    {
                        _skillLogCd.Restart();
                        Log.InfoFormat("[SquirechairRoutine] Fallback cast '{0}' (slot={1}, result={2}).", sName, sk.Slot, res);
                    }
                    if (res == LokiPoe.InGameState.UseResult.None)
                        return true;
                }
            }
            catch { }
            return false;
        }
    }
}
