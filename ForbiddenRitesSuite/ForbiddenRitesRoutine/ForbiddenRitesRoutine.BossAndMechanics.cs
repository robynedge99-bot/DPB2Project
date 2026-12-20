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
    public readonly struct BossTacticalProfile
    {
        public int PreferredOrbitRadius { get; }
        public bool LateralDodgeOnly { get; }
        public bool DisableCloseBackKite { get; }
        public bool ContinuousOrbit { get; }

        public BossTacticalProfile(int preferredOrbitRadius, bool lateralDodgeOnly, bool disableCloseBackKite, bool continuousOrbit = false)
        {
            PreferredOrbitRadius = preferredOrbitRadius;
            LateralDodgeOnly = lateralDodgeOnly;
            DisableCloseBackKite = disableCloseBackKite;
            ContinuousOrbit = continuousOrbit;
        }
    }

    public partial class ForbiddenRitesRoutine
    {
        /// <summary>
        /// PoE2 Speedrun Safe XP Band: SafeMargin = 3 + (PlayerLevel / 16).
        /// Returns true when PlayerLevel >= AreaLevel - SafeMargin (100% XP efficiency or overleveled).
        /// </summary>
        public static bool IsOnOrAboveSafeXpCurve(out int playerLevel, out int areaLevel, out int safeMargin)
        {
            playerLevel = LokiPoe.Me?.Level ?? 1;
            areaLevel = LokiPoe.CurrentWorldArea?.MonsterLevel ?? playerLevel;
            safeMargin = 3 + (playerLevel / 16);
            return playerLevel >= areaLevel - safeMargin;
        }

        public static bool IsInCullRange(Monster m)
        {
            if (m == null) return false;
            float hp = m.HealthPercent;
            switch (m.Rarity)
            {
                case Rarity.Unique:
                    return hp <= 5.0f;
                case Rarity.Rare:
                    return hp <= 10.0f;
                case Rarity.Magic:
                    return hp <= 20.0f;
                case Rarity.Normal:
                default:
                    return hp <= 35.0f;
            }
        }

        public static double GetPriorityTargetBonus(string name, string metadata)
        {
            string n = name ?? string.Empty;
            string m = metadata ?? string.Empty;

            // ExiledBot2 v0.10.1: Prioritize River Hags before they summon lethal Drowning Orbs
            if (n.Contains("River Hag", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("RiverHag", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("WaterHag", StringComparison.OrdinalIgnoreCase))
            {
                return 45.0;
            }

            // ExiledBot2 v0.9.4f+ kill_raise_undead_first: Prioritize Necromancers & Undead Raisers over their summoned fodder
            if (n.Contains("Necromancer", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Necromancer", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("RaiseUndead", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Summoner", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("UndeadShaman", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Reviver", StringComparison.OrdinalIgnoreCase))
            {
                return 35.0;
            }

            // 1. Xyclucian, the Chimera / Uxmal Stone Pillars (Machinarium / Trial of Chaos):
            if (n.Contains("Stone Pillar", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Chimera Pillar", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("ChimeraPillar", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("MonumentPillar", StringComparison.OrdinalIgnoreCase))
            {
                return 80.0;
            }

            // 2. Hard DPS-Check Bosses (Lythara, the Wayward Spear & Mektul, the Forgemaster):
            if (n.Contains("Lythara", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Mektul", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("WaywardSpear", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Forgemaster", StringComparison.OrdinalIgnoreCase))
            {
                return 65.0;
            }

            // 3. Karui Totems (Diamora, Song of Death & Chief Zelmar Cage Totems):
            if (n.Contains("Karui Totem", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Cage Totem", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("KaruiTotem", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("CageTotem", StringComparison.OrdinalIgnoreCase))
            {
                return 60.0;
            }

            // 4. Executioner Minion waves (clear crossbow fire-trailers & melee blockers to feed Contagion/Unearth):
            if (m.Contains("ExecutionerMinion", StringComparison.OrdinalIgnoreCase))
            {
                return m.Contains("Crossbow", StringComparison.OrdinalIgnoreCase) ? 45.0 : 35.0;
            }

            // 5. Duo Boss Priority Targets (Iktab, the Deathlord before Ekbab; Isolde of the White Shroud before Heldra):
            if (n.Contains("Iktab", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Isolde", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Deathlord", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("WhiteShroud", StringComparison.OrdinalIgnoreCase))
            {
                return 40.0;
            }

            // 7. Devourer / Mud Burrow Flesh Larvae (kill before the Devourer consumes them to heal/enrage):
            if (n.Contains("Flesh Larva", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Larva", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("FleshLarva", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("DevourerLarva", StringComparison.OrdinalIgnoreCase))
            {
                return 25.0;
            }

            return 0.0;
        }

        public static BossTacticalProfile GetBossTacticalProfile(string name, string metadata, bool isMapArea = false)
        {
            string n = name ?? string.Empty;
            string m = metadata ?? string.Empty;

            if (n.Contains("Saphira", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Saphira", StringComparison.OrdinalIgnoreCase))
            {
                // Epitaph map boss: keep mid-range outside melee swipes (~32f) and sidestep ghostly/cold projectiles laterally.
                return new BossTacticalProfile(32, true, false, true);
            }

            // Lachlann of Endless Lament (Cemetery Boss):
            // Deadly melee sweep (<18f) and frontal tombstone slam creating chilled ground / cold degen pools.
            // Witch spellcasters must orbit at 30f with active lateral strafe and dodge rolls away (DisableCloseBackKite = false).
            if (n.Contains("Lachlann", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("BitterGuy", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Lachlann", StringComparison.OrdinalIgnoreCase))
            {
                return new BossTacticalProfile(30, false, false);
            }

            if (n.Contains("Geonor", StringComparison.OrdinalIgnoreCase))
            {
                return new BossTacticalProfile(30, false, false);
            }

            if (n.Contains("Zalmarath", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("TitanBoss", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("ColossusBoss", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("VaalColossus", StringComparison.OrdinalIgnoreCase))
            {
                // Act 2 Titan Grotto pit boss: keep ranged casting distance (~35f) on the safe platform and dodge beams/slams laterally.
                return new BossTacticalProfile(35, true, false);
            }

            if (n.Contains("Tor Gul", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("TorGul", StringComparison.OrdinalIgnoreCase))
            {
                // Act 2 Spires of Deshar pit/edge boss: keep ranged casting distance (~32f) and dodge/orbit laterally out of fire pools.
                return new BossTacticalProfile(32, true, false, true);
            }

            if (n.Contains("Siora", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("EzomyteReaperBoss", StringComparison.OrdinalIgnoreCase))
            {
                // Act 6 Interlude 1 Stones of Serle boss: Physical/Lightning/Chaos scythe flurry, Galvanic Reap lightning lines,
                // and Arena Darkness shroud (where one RuneRock Megalith glows as a safe light zone).
                // Keep 36f ranged orbit + lateral-only dodge to avoid melee flurry and radial lightning lines.
                return new BossTacticalProfile(36, true, false, true);
            }

            if (n.Contains("Azmadi", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Azmadi", StringComparison.OrdinalIgnoreCase))
            {
                // Act 6 Interlude 2 Qimah Reservoir boss: lethal Pure Physical Sword Rush, Boomerang Blade, Blade Waves & P2 Zarokh Mirages/Glyphs.
                // Continuous lateral orbit at 40f + lateral-only dodge (never roll backward into dash/boomerang trajectories).
                return new BossTacticalProfile(40, true, false, true);
            }

            if (n.Contains("Yama", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("YamaBoss", StringComparison.OrdinalIgnoreCase))
            {
                // Act 4 Halls of the Dead boss: Evasive Physical+Chaos ape with Soulrend DoT, Chaos Bolts, Slam AoEs, and Clone Premonition.
                // Hold safe 34f..52f casting band (ContinuousOrbit=false) so we only move on close-kite (<32f), telegraphs, ground hazards, or Apparition safe-zones.
                return new BossTacticalProfile(34, false, false, false);
            }

            if (n.Contains("Lumerius", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("LumeriusBoss", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Domerius", StringComparison.OrdinalIgnoreCase))
            {
                // Act 5 final boss (Square of the Saviour): P1 heavy Physical hammer slams, leaps & artillery circles;
                // P2 airborne dash chains, narrow linear blast strips & sweeping fire/lightning beams.
                // Continuous 36f lateral orbit + perpendicular lateral-only dodge (never roll backward down linear blast strips).
                return new BossTacticalProfile(36, true, false, true);
            }

            if (n.Contains("Jamanra", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Jamanra", StringComparison.OrdinalIgnoreCase))
            {
                // Act 2 Dreadnought / Deshar Boss: lateral orbit (26f) around frontal thunder spears, lightning beams & P2 sword slams.
                return new BossTacticalProfile(26, true, false, true);
            }

            if (n.Contains("Queen of Filth", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Bloated Miller", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("QueenOfFilth", StringComparison.OrdinalIgnoreCase))
            {
                return new BossTacticalProfile(13, false, true);
            }

            if (n.Contains("Rathbreaker", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Rathbreaker", StringComparison.OrdinalIgnoreCase))
            {
                // Act 2 intro boss: linear Charge + Shockwave slam + cliff spearmen behind spawn.
                // Dodge laterally only (sidestep Charge) and keep orbit on the safe entry side away from back cliffs.
                return new BossTacticalProfile(22, true, false);
            }

            if (n.Contains("Rudja", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Rudja", StringComparison.OrdinalIgnoreCase))
            {
                // Act 2 Mawdun Mine boss: enclosed arena with Spinning Flamethrower + Oil Puddles + Grenade Arsenal (weak to Cold, Fire resistant).
                // Keep a compact 26u ContinuousOrbit so the bot keeps circling laterally out of grenades/oil/flamethrower.
                return new BossTacticalProfile(26, true, false, true);
            }

            if (n.Contains("Sigbert", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Godwin", StringComparison.OrdinalIgnoreCase))
            {
                // Interlude 1 Holten Church dual bosses: Cold/Fire ground AoEs (Frost Runes, Lava Waves) + partner consumption heal.
                // Circle church perimeter at 30f with lateral dodge and ContinuousOrbit.
                return new BossTacticalProfile(30, true, false, true);
            }

            if (n.Contains("Oswin", StringComparison.OrdinalIgnoreCase))
            {
                // Interlude 1 Wolvenhold boss (+2 Weapon-Set Skill Points): Cold/Physical slams, Ice Pillars, Ethereal Bell & Profane Flame stacks.
                // Stay at 36f ranged orbit with lateral dodge and ContinuousOrbit so Profane Flame stacks never build up.
                return new BossTacticalProfile(36, true, false, true);
            }

            if (n.Contains("Wulfric", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Elswyth", StringComparison.OrdinalIgnoreCase))
            {
                // Interlude 1 Holten Estate dual bosses: Physical melee sword combos + Fire/Chaos cones, runes & teleports.
                // Maintain 36f ContinuousOrbit + lateral dodge to kite Wulfric out of Elswyth's ground hazards.
                return new BossTacticalProfile(36, true, false, true);
            }

            if (n.Contains("Silverfist", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Silverfist", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("QuadrillaBoss", StringComparison.OrdinalIgnoreCase))
            {
                // Mighty Silverfist (Act 3 Jungle Ruins): lethal 940+ Phys pillar slam inside 20f; hold ranged 34f lateral orbit.
                return new BossTacticalProfile(34, true, false, true);
            }

            if (n.Contains("Tavakai, the Ngakuramakoi", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("TavakaiDreamBoss", StringComparison.OrdinalIgnoreCase))
            {
                // Act 6 Tavakai's Dream boss: rapid 6-hit Phys melee bursts (4.4k in 1.8s); keep 34f lateral ContinuousOrbit.
                return new BossTacticalProfile(34, true, false, true);
            }

            if (n.Contains("Oriana", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Oriana", StringComparison.OrdinalIgnoreCase))
            {
                // Act 6 Oriana, the Fractured: portal dashes, Window Shard Storm & unblockable World Splitter; keep 34f lateral ContinuousOrbit.
                return new BossTacticalProfile(34, true, false, true);
            }

            if (n.Equals("The Beast", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("TheBeast", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("NightmareBeast", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Act6FinalBoss", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("BeastBoss", StringComparison.OrdinalIgnoreCase))
            {
                // Act 6 final boss (The Beast, 3 forms): Orbit Pulse, Walling Slam, elemental beams & submerge strikes; keep 34f lateral ContinuousOrbit.
                return new BossTacticalProfile(34, true, false, true);
            }

            if (n.Contains("Abominable Yeti", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Rattlecage", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Crowbell", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Rattlecage", StringComparison.OrdinalIgnoreCase))
            {
                return new BossTacticalProfile(15, true, true);
            }

            if (n.Contains("Azarian", StringComparison.OrdinalIgnoreCase))
            {
                return new BossTacticalProfile(32, false, false);
            }

            if (n.Contains("Beira", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("The Executioner", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Ignagduk", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Ketzuli", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Draven", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Praetor", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Arbiter of Ash", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("GuillotineExecutioner", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("ArbiterOfAsh", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("PraetorBoss", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("BogWitch", StringComparison.OrdinalIgnoreCase))
            {
                return new BossTacticalProfile(32, false, false);
            }

            if (n.Contains("Zarokh", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Xesht", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Arbiter", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Trialmaster", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Kosis", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Omniphobia", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Aberration", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Atziri", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Xipocado", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Vessel of Kulemak", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Igrulog", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Tasgul", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Vandroth", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Medved", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Vorana", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Uhtred", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Styrn", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Pale Angel", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Skittermind", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Eater of Flesh", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Immured Fury", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Bodach", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Tangmazu", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Phyx", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Phya", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Vruun", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Queen in the Mists", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Raven Trickster", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("RavenTrickster", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Shackled Horror", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("ShackledHorror", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Sevira", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Sevira", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Conqueror", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Conqueror", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("CastleBoss", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("StrongholdBoss", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("Commander", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("Commander", StringComparison.OrdinalIgnoreCase))
            {
                // Endgame Atlas / Pinnacle / Expedition / Abyss / Temple / 1.0 Conquerors bosses:
                // Keep 34f ranged ContinuousOrbit + lateral-only dodge to stay clear of linear beams, slams & ground AoEs.
                return new BossTacticalProfile(34, true, false, true);
            }

            if (isMapArea)
                return new BossTacticalProfile(34, true, false, false);

            return new BossTacticalProfile(24, false, false);
        }

        public static bool TryGetRitualCurseDirective(IEnumerable<string> auraNames, out bool mustStandStill, out bool mustKeepMoving)
        {
            mustStandStill = false;
            mustKeepMoving = false;
            if (auraNames == null)
                return false;

            foreach (string raw in auraNames)
            {
                if (string.IsNullOrEmpty(raw))
                    continue;

                if (raw.Contains("ritual_meditation", StringComparison.OrdinalIgnoreCase) ||
                    raw.Contains("red_ritual", StringComparison.OrdinalIgnoreCase) ||
                    raw.Contains("ritual_stillness", StringComparison.OrdinalIgnoreCase) ||
                    raw.Contains("meditation_curse", StringComparison.OrdinalIgnoreCase))
                {
                    mustStandStill = true;
                    return true;
                }

                if (raw.Contains("ritual_dance", StringComparison.OrdinalIgnoreCase) ||
                    raw.Contains("purple_ritual", StringComparison.OrdinalIgnoreCase) ||
                    raw.Contains("ritual_movement", StringComparison.OrdinalIgnoreCase) ||
                    raw.Contains("dance_curse", StringComparison.OrdinalIgnoreCase))
                {
                    mustKeepMoving = true;
                    return true;
                }
            }

            return false;
        }

        public static bool TryGetSioraShiningMegalithSpot(Vector2i myPos, out Vector2i safeSpot)
        {
            safeSpot = Vector2i.Zero;
            try
            {
                if (!string.Equals(LokiPoe.CurrentWorldArea?.Id, "P1_2", StringComparison.OrdinalIgnoreCase))
                    return false;

                var siora = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                    .FirstOrDefault(m => m != null && m.IsValid && !m.IsDead &&
                                         (m.Name ?? string.Empty).Contains("Siora", StringComparison.OrdinalIgnoreCase));
                if (siora == null)
                    return false;

                bool inDarknessPhase = siora.IsHidden || HasMonsterAura(siora, "hidden_monster");
                NetworkObject shiningRock = null;
                bool sawActiveTwo = false;

                foreach (var o in LokiPoe.ObjectManager.Objects)
                {
                    if (o == null || !o.IsValid) continue;
                    string meta = o.Metadata ?? string.Empty;
                    if (!meta.Contains("RuneRock_", StringComparison.OrdinalIgnoreCase) ||
                        meta.EndsWith("_Source", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var sm = o.Components.StateMachineComponent;
                    if (sm == null) continue;
                    bool isActive1 = false;
                    bool isLightStrike = false;
                    foreach (var st in sm.StageStates)
                    {
                        if (st.Name == "active" && st.Value == 1) isActive1 = true;
                        else if (st.Name == "active" && st.Value == 2) sawActiveTwo = true;
                        else if (st.Name == "lightstrike" && st.Value > 0) isLightStrike = true;
                    }
                    if (isLightStrike || isActive1)
                        shiningRock = o;
                }

                if (shiningRock != null && (inDarknessPhase || sawActiveTwo))
                {
                    Vector2i walk = ExilePather.IsWalkable(shiningRock.Position)
                        ? shiningRock.Position
                        : ExilePather.FastWalkablePositionFor(shiningRock.Position, 35, true);
                    if (walk != Vector2i.Zero)
                    {
                        safeSpot = walk;
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        public static bool IsAsalaSandstormAreaId(string areaId)
        {
            if (string.IsNullOrWhiteSpace(areaId))
                return false;
            return areaId.StartsWith("G2_", StringComparison.OrdinalIgnoreCase) ||
                   areaId.StartsWith("C_G2_", StringComparison.OrdinalIgnoreCase);
        }

        public static bool ShouldEscapeNormalPack(
            float hpPct,
            float esPct,
            bool isHybridOrCi,
            bool esDefensiveTrigger,
            float effectiveHpPct,
            float closestDist,
            Rarity closestRarity,
            int closeHostileCount,
            float kiteDistThreshold,
            bool forceAdaptiveEscape,
            float adaptiveRange,
            bool allowNonEmergencyEscape)
        {
            if (esDefensiveTrigger || effectiveHpPct <= 50f)
                return closestDist <= kiteDistThreshold || (forceAdaptiveEscape && closestDist <= adaptiveRange);

            if (closestRarity >= Rarity.Rare && closestDist <= 14f)
                return true;
            if (closeHostileCount >= 4 && closestDist <= 12f)
                return true;
            if (closeHostileCount >= 2 && closestDist <= 12f && (isHybridOrCi ? esPct < 70f : hpPct < 80f))
                return true;
            return allowNonEmergencyEscape && closestDist <= 9f;
        }

        public static bool ShouldCastDespairOnPack(
            int curseLimit,
            Rarity primaryRarity,
            int packNearTarget,
            bool packHasMagicOrHigher,
            float manaPercent,
            bool isDeliriumFogSprint,
            long msSinceLastPackCurse,
            bool isChaosResistant,
            bool isRegenOrEs)
        {
            if (primaryRarity >= Rarity.Rare)
                return true;
            if (isDeliriumFogSprint)
                return false;
            if (curseLimit >= 2 && packNearTarget >= 3 && manaPercent >= 40f && msSinceLastPackCurse >= 3500)
                return true;
            if (packNearTarget >= 5 && packHasMagicOrHigher && manaPercent >= 65f && msSinceLastPackCurse >= 4000)
                return true;
            return primaryRarity >= Rarity.Magic && (isChaosResistant || isRegenOrEs);
        }

        public static bool TryGetAsalaSandstormShieldAnchor(Vector2i myPos, out Vector2i shieldAnchor)
        {
            shieldAnchor = Vector2i.Zero;
            if (!IsAsalaSandstormAreaId(LokiPoe.CurrentWorldArea?.Id))
                return false;
            try
            {
                NetworkObject asala = LokiPoe.ObjectManager.GetObjectsByType<Npc>()
                    .FirstOrDefault(n => n != null && n.IsValid && n.Distance <= 80f &&
                                         ((n.Name != null && n.Name.Contains("Asala", StringComparison.OrdinalIgnoreCase)) ||
                                          (n.Metadata != null && n.Metadata.Contains("Asala", StringComparison.OrdinalIgnoreCase))));
                if (asala == null)
                {
                    asala = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                        .FirstOrDefault(m => m != null && m.IsValid && !m.IsDead && m.Reaction == Reaction.Friendly && m.Distance <= 80f &&
                                             ((m.Name != null && m.Name.Contains("Asala", StringComparison.OrdinalIgnoreCase)) ||
                                              (m.Metadata != null && m.Metadata.Contains("Asala", StringComparison.OrdinalIgnoreCase))));
                }
                if (asala == null)
                    return false;

                bool stormOrShieldActive = false;

                // 1. Player sandstorm debuff / aura
                var myAuras = LokiPoe.Me?.Auras;
                if (myAuras != null)
                {
                    foreach (var au in myAuras)
                    {
                        if (au == null) continue;
                        string s = (au.InternalName ?? string.Empty) + " " + (au.Name ?? string.Empty);
                        if (s.Contains("sandstorm", StringComparison.OrdinalIgnoreCase) ||
                            s.Contains("sand_storm", StringComparison.OrdinalIgnoreCase))
                        {
                            stormOrShieldActive = true;
                            break;
                        }
                    }
                }

                // 2. Asala sandstorm-specific barrier aura (avoid generic "shield" false positives)
                if (!stormOrShieldActive && asala is Actor asalaActor && asalaActor.Auras != null)
                {
                    foreach (var au in asalaActor.Auras)
                    {
                        if (au == null) continue;
                        string s = (au.InternalName ?? string.Empty) + " " + (au.Name ?? string.Empty);
                        if (s.Contains("sandstorm", StringComparison.OrdinalIgnoreCase) ||
                            s.Contains("sand_storm", StringComparison.OrdinalIgnoreCase) ||
                            s.Contains("asala_barrier", StringComparison.OrdinalIgnoreCase) ||
                            s.Contains("asala_shield", StringComparison.OrdinalIgnoreCase))
                        {
                            stormOrShieldActive = true;
                            break;
                        }
                    }
                }

                // 3. Nearby sandstorm object/effect near Asala
                if (!stormOrShieldActive)
                {
                    stormOrShieldActive = LokiPoe.ObjectManager.Objects.Any(o =>
                        o != null && o.IsValid && o.Id != asala.Id && o.Position.Distance(asala.Position) <= 25f &&
                        o.Metadata != null &&
                        (o.Metadata.Contains("sandstorm", StringComparison.OrdinalIgnoreCase) ||
                         o.Metadata.Contains("sand_storm", StringComparison.OrdinalIgnoreCase)));
                }

                // 4. Engaged Jamanra (already damaged) untargetable/invulnerable during storm phase
                if (!stormOrShieldActive)
                {
                    stormOrShieldActive = LokiPoe.ObjectManager.GetObjectsByType<Monster>().Any(m =>
                        m != null && m.IsValid && !m.IsDead && m.Rarity == Rarity.Unique && m.Distance <= 120f &&
                        m.Health > 0 && m.Health < m.MaxHealth &&
                        ((m.Name != null && m.Name.Contains("Jamanra", StringComparison.OrdinalIgnoreCase)) ||
                         (m.Metadata != null && (m.Metadata.Contains("Jamanra", StringComparison.OrdinalIgnoreCase) ||
                                                 m.Metadata.Contains("PerennialKing", StringComparison.OrdinalIgnoreCase)))) &&
                        (!m.IsTargetable || IsDamageImmune(m)));
                }

                if (!stormOrShieldActive)
                    return false;

                Vector2i walkable = ExilePather.FastWalkablePositionFor(asala.Position, 8, true);
                shieldAnchor = walkable != Vector2i.Zero ? walkable : asala.Position;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool TryGetActiveRitualCurseDirective(out bool mustStandStill, out bool mustKeepMoving)
        {
            mustStandStill = false;
            mustKeepMoving = false;
            try
            {
                var auras = LokiPoe.Me?.Auras;
                if (auras == null)
                    return false;

                var names = auras
                    .Where(a => a != null)
                    .SelectMany(a => new[] { a.InternalName, a.Name });
                return TryGetRitualCurseDirective(names, out mustStandStill, out mustKeepMoving);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// ParogDev/WhatsAnAzmeriWisp (WispClassifier.cs &amp; empower-stats.json):
        /// Evaluates Spirit-Possessed ("SpiritPossessed*", "SpiritOfThe*Possessed", buff "tormented_spirit_power")
        /// and Spirit-Touched ("SpiritTouched*", "SpiritOfThe*Touched", stat "TouchedByPrimalSpirit") monsters
        /// so empowered Rares/Uniques and touched packs along an Azmeri Wisp's trail receive high priority.
        /// </summary>
        public static double GetAzmeriSpiritBonusFromModsAndBuffs(IEnumerable<string> mods, IEnumerable<string> buffs)
        {
            double bonus = 0.0;
            bool isPossessed = false;
            bool isTouched = false;
            int powerStacks = 0;

            if (mods != null)
            {
                foreach (string rawMod in mods)
                {
                    if (string.IsNullOrEmpty(rawMod))
                        continue;

                    if (rawMod.StartsWith("SpiritPossessed", StringComparison.OrdinalIgnoreCase) ||
                        (rawMod.StartsWith("SpiritOfThe", StringComparison.OrdinalIgnoreCase) && rawMod.EndsWith("Possessed", StringComparison.OrdinalIgnoreCase)))
                    {
                        isPossessed = true;
                        // Primal / Vivid / Wild tier bonus
                        if (rawMod.Contains("Primal", StringComparison.OrdinalIgnoreCase) ||
                            rawMod.Contains("Vivid", StringComparison.OrdinalIgnoreCase) ||
                            rawMod.Contains("Wild", StringComparison.OrdinalIgnoreCase))
                        {
                            bonus += 15.0;
                        }
                    }
                    else if (rawMod.StartsWith("SpiritTouched", StringComparison.OrdinalIgnoreCase) ||
                             (rawMod.StartsWith("SpiritOfThe", StringComparison.OrdinalIgnoreCase) && rawMod.EndsWith("Touched", StringComparison.OrdinalIgnoreCase)))
                    {
                        isTouched = true;
                    }
                }
            }

            if (buffs != null)
            {
                foreach (string rawBuff in buffs)
                {
                    if (string.IsNullOrEmpty(rawBuff))
                        continue;

                    if (rawBuff.Contains("tormented_spirit_power", StringComparison.OrdinalIgnoreCase))
                    {
                        isPossessed = true;
                        powerStacks++;
                    }
                    else if (rawBuff.Contains("spirit_touched", StringComparison.OrdinalIgnoreCase) ||
                             rawBuff.Contains("azmeri_touched", StringComparison.OrdinalIgnoreCase))
                    {
                        isTouched = true;
                    }
                }
            }

            if (isPossessed)
                bonus += 45.0 + Math.Min(powerStacks * 10.0, 50.0);
            else if (isTouched)
                bonus += 25.0;

            return bonus;
        }

        private static int CountMonsterAuraStacks(Monster m, params string[] tokens)
        {
            if (m == null || tokens == null || tokens.Length == 0) return 0;
            int total = 0;
            try
            {
                var auras = m.Auras;
                if (auras == null) return 0;
                foreach (var au in auras)
                {
                    if (au == null) continue;
                    string internalName = au.InternalName ?? string.Empty;
                    string name = au.Name ?? string.Empty;
                    foreach (var t in tokens)
                    {
                        if (string.IsNullOrEmpty(t)) continue;
                        if (internalName.Contains(t, StringComparison.OrdinalIgnoreCase) ||
                            name.Contains(t, StringComparison.OrdinalIgnoreCase))
                        {
                            total += Math.Max(1, au.Charges);
                            break;
                        }
                    }
                }
            }
            catch { }
            return total;
        }

        private static bool HasMonsterAura(Monster m, params string[] tokens)
        {
            if (m == null || tokens == null || tokens.Length == 0) return false;
            try
            {
                var auras = m.Auras;
                if (auras == null) return false;
                foreach (var au in auras)
                {
                    if (au == null) continue;
                    string internalName = au.InternalName ?? string.Empty;
                    string name = au.Name ?? string.Empty;
                    foreach (var t in tokens)
                    {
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

        private static bool HasMonsterAffix(Monster m, params string[] tokens)
        {
            if (m == null || tokens == null || tokens.Length == 0) return false;
            try
            {
                var affixes = m.Components?.ObjectMagicPropertiesComponent?.Affixes;
                if (affixes == null) return false;
                foreach (var af in affixes)
                {
                    if (af == null) continue;
                    string internalName = af.InternalName ?? string.Empty;
                    string displayName = af.DisplayName ?? string.Empty;
                    foreach (var t in tokens)
                    {
                        if (string.IsNullOrEmpty(t)) continue;
                        if (internalName.Contains(t, StringComparison.OrdinalIgnoreCase) ||
                            displayName.Contains(t, StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        private static uint _wispTetherAreaHash;
        private static int _latchedWispId;
        private static Vector2i _lastLatchedWispPos = Vector2i.Zero;
        private static string _lastLatchedWispName = string.Empty;
        private static bool _lastLatchedWispActivated;
        private static bool _lastHasLiveMobsNearWisp;
        private static long _wispDespawnedLatchUntilMs;
        private static readonly Stopwatch _wispTetherScanSw = Stopwatch.StartNew();
        private static long _lastWispScanMs = -500L;

        /// <summary>
        /// Exact 3-way Azmeri Wisp classification across ALL PoE2 animals &amp; tiers (Wild, Vivid, Primal, Sacred):
        /// Escorts free-roaming Wisps ("TormentedSpiritofthe*", "TormentedSpirits/TormentedSpirit*", "SacredWisp"),
        /// while strictly rejecting riding possession daemons ("PossesedDaemon"/"PossessedDaemon") AND summoned
        /// spirit-animal projections ("TormentedSpirits/Spiritofthe*" without "TormentedSpirit").
        /// </summary>
        public static bool IsRoamingAzmeriWispMetadata(string metadata, string name = "")
        {
            string meta = metadata ?? string.Empty;
            string n = name ?? string.Empty;

            if (meta.Contains("PossesedDaemon", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("PossessedDaemon", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (meta.Contains("TormentedSpiritofthe", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("TormentedSpirits/TormentedSpirit", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("SacredWisp", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // Reject summoned spirit-animal projections ("TormentedSpirits/Spiritofthe<Animal>" with no "TormentedSpirit")
            if (meta.Contains("Spiritofthe", StringComparison.OrdinalIgnoreCase))
                return false;

            return n.Contains("Azmeri Spirit", StringComparison.OrdinalIgnoreCase) ||
                   n.Contains("Sacred Wisp", StringComparison.OrdinalIgnoreCase) ||
                   (n.StartsWith("Spirit of the ", StringComparison.OrdinalIgnoreCase) &&
                    meta.Contains("TormentedSpirit", StringComparison.OrdinalIgnoreCase));
        }

        public static bool IsActivatedAzmeriWisp(NetworkObject wispObj)
        {
            if (wispObj == null)
                return false;
            try
            {
                if (wispObj is Actor ac && ac.Auras != null)
                {
                    foreach (var au in ac.Auras)
                    {
                        if (au != null &&
                            string.Equals(au.InternalName, "spirit_boost_tracker_buff", StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        public static bool IsMonsterSpiritPossessed(Monster m)
        {
            if (m == null)
                return false;
            return HasMonsterAffix(m, "SpiritPossessed", "Possessed") ||
                   HasMonsterAura(m, "tormented_spirit_power", "spirit_possessed");
        }

        public static bool IsMonsterSpiritTouched(Monster m)
        {
            if (m == null)
                return false;
            try
            {
                if (HasMonsterAffix(m, "SpiritTouched", "Touched") ||
                    HasMonsterAura(m, "spirit_touched", "azmeri_touched", "tormented", "azmeri"))
                {
                    return true;
                }
                if (m.Rarity >= Rarity.Rare && m.Stats != null)
                {
                    foreach (var kv in m.Stats)
                    {
                        if (kv.Value > 0 &&
                            kv.Key.ToString().Contains("TouchedByPrimalSpirit", StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        /// <summary>
        /// Real-time sticky Azmeri Wisp tether (120f initial detection -> 220f latched tracking while valid).
        /// Refreshed on demand (100ms cache) so CombatTask, ForbiddenRitesRoutine, EndgameMapTask, LootAndInteractTask,
        /// and ZoneExplorerTask all share live tether coordinates even during multi-second combat loops.
        /// </summary>
        public static bool RefreshAndGetActiveAzmeriWispTether(
            out Vector2i wispPos,
            out string wispName,
            out bool isActivated,
            out bool hasLiveMobsNearWisp)
        {
            wispPos = Vector2i.Zero;
            wispName = string.Empty;
            isActivated = false;
            hasLiveMobsNearWisp = false;

            try
            {
                if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.CurrentWorldArea == null ||
                    LokiPoe.CurrentWorldArea.IsTown || LokiPoe.CurrentWorldArea.IsHideoutArea)
                {
                    _latchedWispId = 0;
                    _lastLatchedWispPos = Vector2i.Zero;
                    return false;
                }

                uint curHash = LokiPoe.LocalData.AreaHash;
                if (curHash != _wispTetherAreaHash)
                {
                    _wispTetherAreaHash = curHash;
                    _latchedWispId = 0;
                    _lastLatchedWispPos = Vector2i.Zero;
                    _lastLatchedWispName = string.Empty;
                    _lastLatchedWispActivated = false;
                    _lastHasLiveMobsNearWisp = false;
                    _wispDespawnedLatchUntilMs = 0;
                    _lastWispScanMs = -500L;
                }

                long nowMs = _wispTetherScanSw.ElapsedMilliseconds;
                if (nowMs - _lastWispScanMs < 100)
                {
                    if (_lastLatchedWispPos != Vector2i.Zero)
                    {
                        wispPos = _lastLatchedWispPos;
                        wispName = _lastLatchedWispName;
                        isActivated = _lastLatchedWispActivated;
                        hasLiveMobsNearWisp = _lastHasLiveMobsNearWisp;
                        return true;
                    }
                    return false;
                }
                _lastWispScanMs = nowMs;

                Vector2i myPos = LokiPoe.MyPosition;
                NetworkObject activeWisp = null;

                if (_latchedWispId != 0)
                {
                    var byId = LokiPoe.ObjectManager.GetObjectById(_latchedWispId);
                    if (byId != null && byId.IsValid && byId.Distance <= 220f &&
                        IsRoamingAzmeriWispMetadata(byId.Metadata, byId.Name))
                    {
                        activeWisp = byId;
                    }
                }

                if (activeWisp == null)
                {
                    float bestDist = float.MaxValue;
                    foreach (var o in LokiPoe.ObjectManager.Objects)
                    {
                        try
                        {
                            if (o == null || !o.IsValid)
                                continue;
                            float d = o.Distance;
                            if (d > 120f || d >= bestDist)
                                continue;
                            if (!IsRoamingAzmeriWispMetadata(o.Metadata, o.Name))
                                continue;
                            bestDist = d;
                            activeWisp = o;
                        }
                        catch { }
                    }
                }

                if (activeWisp != null)
                {
                    bool activatedNow = IsActivatedAzmeriWisp(activeWisp);
                    if (activeWisp.Distance <= 75f || activatedNow || _latchedWispId == activeWisp.Id)
                    {
                        _latchedWispId = activeWisp.Id;
                        _wispDespawnedLatchUntilMs = nowMs + 4000L;
                    }

                    _lastLatchedWispPos = activeWisp.Position;
                    _lastLatchedWispName = !string.IsNullOrWhiteSpace(activeWisp.Name)
                        ? activeWisp.Name
                        : Path.GetFileNameWithoutExtension(activeWisp.Metadata ?? "AzmeriWisp");
                    _lastLatchedWispActivated = activatedNow;
                }
                else if (_latchedWispId != 0 && _lastLatchedWispPos != Vector2i.Zero)
                {
                    bool possessedHostNearby = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                        .Any(m => m != null && m.IsValid && !m.IsDead && m.IsHostile && m.Distance <= 95f && IsMonsterSpiritPossessed(m));
                    if (possessedHostNearby || myPos.Distance(_lastLatchedWispPos) <= 15f || nowMs >= _wispDespawnedLatchUntilMs)
                    {
                        _latchedWispId = 0;
                        _lastLatchedWispPos = Vector2i.Zero;
                        _lastLatchedWispName = string.Empty;
                        _lastLatchedWispActivated = false;
                        _lastHasLiveMobsNearWisp = false;
                        return false;
                    }
                }
                else
                {
                    _lastLatchedWispPos = Vector2i.Zero;
                    return false;
                }

                bool liveMobsNear = false;
                foreach (var m in LokiPoe.ObjectManager.GetObjectsByType<Monster>())
                {
                    try
                    {
                        if (m != null && m.IsValid && m.IsAliveHostile && m.IsTargetable &&
                            !m.IsHidden && !m.IsImprisoned &&
                            !IsIgnoredDaemonEntity(m) && !IsDamageImmune(m) &&
                            m.Position.Distance(_lastLatchedWispPos) <= 40f)
                        {
                            liveMobsNear = true;
                            break;
                        }
                    }
                    catch { }
                }

                _lastHasLiveMobsNearWisp = liveMobsNear;
                wispPos = _lastLatchedWispPos;
                wispName = _lastLatchedWispName;
                isActivated = _lastLatchedWispActivated;
                hasLiveMobsNearWisp = liveMobsNear;
                return wispPos != Vector2i.Zero;
            }
            catch
            {
                return false;
            }
        }

        public static double GetAzmeriSpiritEmpowermentBonus(Monster m)
        {
            if (m == null) return 0.0;
            try
            {
                var modStrings = new List<string>();
                var affixes = m.Components?.ObjectMagicPropertiesComponent?.Affixes;
                if (affixes != null)
                {
                    foreach (var af in affixes)
                    {
                        if (af == null) continue;
                        if (!string.IsNullOrEmpty(af.InternalName)) modStrings.Add(af.InternalName);
                        if (!string.IsNullOrEmpty(af.DisplayName)) modStrings.Add(af.DisplayName);
                    }
                }

                var buffStrings = new List<string>();
                var auras = m.Auras;
                if (auras != null)
                {
                    foreach (var au in auras)
                    {
                        if (au == null) continue;
                        if (!string.IsNullOrEmpty(au.InternalName)) buffStrings.Add(au.InternalName);
                        if (!string.IsNullOrEmpty(au.Name)) buffStrings.Add(au.Name);
                    }
                }

                double bonus = GetAzmeriSpiritBonusFromModsAndBuffs(modStrings, buffStrings);
                if (bonus <= 0.0 && IsMonsterSpiritTouched(m))
                    bonus += 35.0;

                // Trail-empowerment priority: while an Azmeri Wisp is actively roaming, boost monsters within <= 40f of the Wisp
                // (and extra boost on SpiritTouched packs) so killing touched packs multiplies final Possession stacks & Talisman rewards!
                if (RefreshAndGetActiveAzmeriWispTether(out Vector2i activeWispPos, out _, out _, out _))
                {
                    if (m.Position.Distance(activeWispPos) <= 40f)
                        bonus += 45.0;
                    if (IsMonsterSpiritTouched(m))
                        bonus += 25.0;
                }

                return bonus;
            }
            catch
            {
                return 0.0;
            }
        }

        private static double ScoreTarget(Monster m)
        {
            double score = 100.0 - m.Distance;
            if (m.Rarity == Rarity.Unique) score += 45.0;
            else if (m.Rarity == Rarity.Rare) score += 30.0;
            else if (m.Rarity == Rarity.Magic) score += 12.0;

            score += GetPriorityTargetBonus(m.Name, m.Metadata);
            score += GetAzmeriSpiritEmpowermentBonus(m);

            if (m.Rarity >= Rarity.Magic && m.Distance <= ForbiddenRitesRoutineSettings.Instance.MaxCastRange)
            {
                if (HasMonsterAffix(m, "Mana Siphoner", "mana_siphon") || HasMonsterAura(m, "mana_siphon"))
                    score += 35.0;
                if (HasMonsterAffix(m, "Hasted", "Swift", "of Fervor", "Temporal Bubble", "temporal_bubble", "Revives Minions", "revives_minions"))
                    score += 20.0;
            }
            if (m.Rarity >= Rarity.Magic && m.Distance > 20f &&
                (HasMonsterAffix(m, "proximal", "proximity") || HasMonsterAura(m, "proximal", "proximity")))
            {
                score -= 15.0;
            }

            // PoE2 Rarity-Scaled Culling Strike Thresholds: Normal=35%, Magic=20%, Rare=10%, Unique=5%
            if (IsInCullRange(m))
                score += 55.0;
            else if (m.HealthPercent < 50f)
                score += 15.0;

            return score;
        }


        public bool TryFindYamaSafeShadow(Vector2i myPos, long nowMs, bool forceDiagLog, out Vector2i safePos)
        {
            safePos = Vector2i.Zero;
            try
            {
                var objects = LokiPoe.ObjectManager.Objects;
                if (objects == null)
                    return false;

                var shadowCandidates = new List<NetworkObject>();
                var effectObjects = new List<NetworkObject>();

                foreach (NetworkObject obj in objects)
                {
                    if (obj == null || !obj.IsValid || obj == LokiPoe.Me || obj.Distance > 125f)
                        continue;

                    string meta = obj.Metadata ?? string.Empty;
                    string name = obj.Name ?? string.Empty;
                    if (string.IsNullOrEmpty(meta) && string.IsNullOrEmpty(name))
                        continue;

                    // Skip projectiles, Yama's pillar clones, path/proxy helper markers, player-summoned minions, static arena props, and the main YamaBoss entity itself.
                    if (obj is Projectile ||
                        meta.Contains("YamaBossClone", StringComparison.OrdinalIgnoreCase) ||
                        meta.Contains("YamaPlayerProxy", StringComparison.OrdinalIgnoreCase) ||
                        meta.Contains("ClonePath", StringComparison.OrdinalIgnoreCase) ||
                        meta.Contains("PlayerSummoned", StringComparison.OrdinalIgnoreCase) ||
                        meta.Contains("ArenaSpiritBarrier", StringComparison.OrdinalIgnoreCase) ||
                        meta.Contains("ArenaMiddleAnimated", StringComparison.OrdinalIgnoreCase) ||
                        meta.Contains("Cutscene/Navali", StringComparison.OrdinalIgnoreCase) ||
                        meta.Equals("Metadata/Monsters/YamaBoss/YamaBoss", StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (obj is Monster m && (m.IsDead || !m.IsHostile && m.Rarity == Rarity.Normal && meta.Contains("Skeleton", StringComparison.OrdinalIgnoreCase)))
                        continue;

                    // Direct explicit safe-zone / blue-shadow marker check
                    bool hasYamaOrShadowTag =
                        meta.Contains("Yama", StringComparison.OrdinalIgnoreCase) ||
                        meta.Contains("Shadow", StringComparison.OrdinalIgnoreCase) ||
                        meta.Contains("Clone", StringComparison.OrdinalIgnoreCase) ||
                        meta.Contains("Mirage", StringComparison.OrdinalIgnoreCase) ||
                        meta.Contains("Apparition", StringComparison.OrdinalIgnoreCase) ||
                        meta.Contains("Disdain", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("Shadow", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("Apparition", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("Disdain", StringComparison.OrdinalIgnoreCase);

                    if (hasYamaOrShadowTag &&
                        (meta.Contains("Safe", StringComparison.OrdinalIgnoreCase) ||
                         meta.Contains("Blue", StringComparison.OrdinalIgnoreCase) ||
                         meta.Contains("Correct", StringComparison.OrdinalIgnoreCase) ||
                         meta.Contains("Survive", StringComparison.OrdinalIgnoreCase) ||
                         meta.Contains("Beacon", StringComparison.OrdinalIgnoreCase)))
                    {
                        safePos = obj.Position;
                        _lastYamaSafePos = safePos;
                        _lastYamaSafeSetMs = nowMs;
                        if (nowMs - _lastYamaDiagMs >= 2000)
                        {
                            _lastYamaDiagMs = nowMs;
                            Log.InfoFormat("[ForbiddenRitesRoutine] [YamaPhase] Following explicit safe/blue shadow '{0}' ({1}) at {2}", name, meta, safePos);
                        }
                        return true;
                    }

                    if (obj is Effect)
                    {
                        effectObjects.Add(obj);
                    }
                    else if (hasYamaOrShadowTag)
                    {
                        shadowCandidates.Add(obj);
                    }
                }

                if (shadowCandidates.Count == 1)
                {
                    var sole = shadowCandidates[0];
                    string sm = sole.Metadata ?? string.Empty;
                    string sn = sole.Name ?? string.Empty;
                    if (sm.Contains("Apparition", StringComparison.OrdinalIgnoreCase) ||
                        sm.Contains("Disdain", StringComparison.OrdinalIgnoreCase) ||
                        sm.Contains("Shadow", StringComparison.OrdinalIgnoreCase) ||
                        sm.Contains("Clone", StringComparison.OrdinalIgnoreCase) ||
                        sn.Contains("Apparition", StringComparison.OrdinalIgnoreCase) ||
                        sn.Contains("Disdain", StringComparison.OrdinalIgnoreCase))
                    {
                        safePos = sole.Position;
                        _lastYamaSafePos = safePos;
                        _lastYamaSafeSetMs = nowMs;
                        if (nowMs - _lastYamaDiagMs >= 2000)
                        {
                            _lastYamaDiagMs = nowMs;
                            Log.InfoFormat("[ForbiddenRitesRoutine] [YamaPhase] Standing solely next to last surviving Apparition '{0}' ({1}) at {2}", sn, sm, safePos);
                        }
                        return true;
                    }
                }

                if (shadowCandidates.Count >= 2)
                {
                    // Score each shadow candidate by how uniquely it stands out (unique metadata, unique aura, or unique crackling nearby Effect).
                    var metaCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    foreach (var c in shadowCandidates)
                    {
                        string cm = c.Metadata ?? string.Empty;
                        metaCounts[cm] = metaCounts.TryGetValue(cm, out int cnt) ? cnt + 1 : 1;
                    }

                    // Count how many shadows each nearby effect metadata appears near, to spot the unique crackling/blue effect.
                    var effectMetaShadowHits = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    foreach (var c in shadowCandidates)
                    {
                        var seenForShadow = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var ef in effectObjects)
                        {
                            if (ef.Position.Distance(c.Position) <= 12f)
                            {
                                string em = ef.Metadata ?? string.Empty;
                                if (!string.IsNullOrEmpty(em) && seenForShadow.Add(em))
                                    effectMetaShadowHits[em] = effectMetaShadowHits.TryGetValue(em, out int cnt) ? cnt + 1 : 1;
                            }
                        }
                    }

                    bool hasSharedMetadataGroup = metaCounts.Values.Any(v => v >= 2);
                    NetworkObject bestShadow = null;
                    int bestScore = 0;
                    foreach (var c in shadowCandidates)
                    {
                        int score = 0;
                        string cm = c.Metadata ?? string.Empty;
                        if (hasSharedMetadataGroup && metaCounts.TryGetValue(cm, out int mc) && mc == 1)
                            score += 100;

                        if (c is Monster cmMon && cmMon.Auras != null)
                        {
                            foreach (var a in cmMon.Auras)
                            {
                                string an = (a?.InternalName ?? string.Empty) + " " + (a?.Name ?? string.Empty);
                                if (an.Contains("blue", StringComparison.OrdinalIgnoreCase) ||
                                    an.Contains("safe", StringComparison.OrdinalIgnoreCase) ||
                                    an.Contains("crackle", StringComparison.OrdinalIgnoreCase) ||
                                    an.Contains("lightning", StringComparison.OrdinalIgnoreCase) ||
                                    an.Contains("yama", StringComparison.OrdinalIgnoreCase))
                                {
                                    score += 80;
                                }
                            }
                        }

                        foreach (var ef in effectObjects)
                        {
                            float efDist = ef.Position.Distance(c.Position);
                            if (efDist <= 3f)
                                score += 200;
                            if (efDist <= 12f)
                            {
                                string em = ef.Metadata ?? string.Empty;
                                if (effectMetaShadowHits.TryGetValue(em, out int hits) && hits == 1)
                                    score += 90;
                                if (em.Contains("blue", StringComparison.OrdinalIgnoreCase) ||
                                    em.Contains("safe", StringComparison.OrdinalIgnoreCase) ||
                                    em.Contains("crackle", StringComparison.OrdinalIgnoreCase) ||
                                    em.Contains("spark", StringComparison.OrdinalIgnoreCase))
                                    score += 60;
                            }
                        }

                        if (score > bestScore)
                        {
                            bestScore = score;
                            bestShadow = c;
                        }
                    }

                    if (nowMs - _lastYamaDiagMs >= 2000)
                    {
                        _lastYamaDiagMs = nowMs;
                        string shadowList = string.Join(" | ", shadowCandidates.Take(8).Select(s => $"{s.GetType().Name}:{s.Metadata}@{s.Position}"));
                        string effectList = string.Join(" | ", effectObjects.Take(8).Select(e => $"{e.Metadata}@{e.Position}"));
                        Log.InfoFormat("[ForbiddenRitesRoutine] [YamaPhaseDiag] shadows={0} effects={1} bestScore={2} best='{3}' pos={4} | S=[{5}] | E=[{6}]",
                            shadowCandidates.Count, effectObjects.Count, bestScore, bestShadow?.Metadata ?? "none", bestShadow?.Position ?? Vector2i.Zero, shadowList, effectList);
                    }

                    if (bestShadow != null && bestScore > 0)
                    {
                        safePos = bestShadow.Position;
                        _lastYamaSafePos = safePos;
                        _lastYamaSafeSetMs = nowMs;
                        return true;
                    }
                }
                else
                {
                    if (_lastYamaSafePos != Vector2i.Zero && (nowMs - _lastYamaSafeSetMs) <= 4500)
                    {
                        var activeYama = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                            ?.FirstOrDefault(m => m != null && m.IsValid && !m.IsDead &&
                                                  m.Metadata != null && m.Metadata.Equals("Metadata/Monsters/YamaBoss/YamaBoss", StringComparison.OrdinalIgnoreCase));
                        bool yamaTargetable = activeYama != null && activeYama.IsTargetable &&
                                              activeYama.GetStat(StatTypeGGG.CannotBeDamaged) == 0 &&
                                              activeYama.GetStat(StatTypeGGG.BaseCannotBeDamaged) == 0;
                        if (!yamaTargetable)
                        {
                            safePos = _lastYamaSafePos;
                            return true;
                        }
                        _lastYamaSafePos = Vector2i.Zero;
                    }
                    if (forceDiagLog && nowMs - _lastYamaDiagMs >= 2000)
                    {
                        _lastYamaDiagMs = nowMs;
                        string sampleEffects = string.Join(", ", effectObjects.Take(6).Select(e => $"{e.Metadata}@{e.Position}"));
                        Log.InfoFormat("[ForbiddenRitesRoutine] [YamaPhaseDiag] phasingBoss active: shadows={0} effects={1} [{2}]",
                            shadowCandidates.Count, effectObjects.Count, sampleEffects);
                    }
                }
            }
            catch { }
            return false;
        }

    }
}
