using System;
using System.Collections.Generic;
using System.Diagnostics;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.GameData;
using DreamPoeBot.Loki.Game.Objects;

namespace ForbiddenRitesSuite.Bot
{
    public static class DpsTracker
    {
        private sealed class TrackedMonster
        {
            public long LastHpEs;
            public Rarity Rarity;
            public double LastSeenSec;
        }

        private static readonly object SyncLock = new object();
        private static readonly Stopwatch Clock = Stopwatch.StartNew();
        private static readonly Dictionary<int, TrackedMonster> Monsters = new Dictionary<int, TrackedMonster>();

        private static uint _lastAreaHash;
        private static double _lastTickSec;
        private static double _lastGeneralDamageSec = -100;
        private static double _lastBossDamageSec = -100;

        private static long _totalDamageDealt;
        private static double _generalCombatSeconds;
        private static long _bossDamageDealt;
        private static double _bossCombatSeconds;

        private const double CombatTailSeconds = 3.0;
        private const double MaxDeltaSeconds = 0.5;
        private const float TrackRange = 120f;
        private const float BossPresenceRange = 85f;

        public static void Reset()
        {
            lock (SyncLock)
            {
                Monsters.Clear();
                _lastAreaHash = 0;
                _lastTickSec = Clock.Elapsed.TotalSeconds;
                _lastGeneralDamageSec = -100;
                _lastBossDamageSec = -100;
                _totalDamageDealt = 0;
                _generalCombatSeconds = 0;
                _bossDamageDealt = 0;
                _bossCombatSeconds = 0;
            }
        }

        public static void Tick()
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead)
                return;

            try
            {
                if (LokiPoe.CurrentWorldArea == null || LokiPoe.Me.IsInTown)
                    return;
            }
            catch (NullReferenceException)
            {
                // WorldAreaDat may still be initializing immediately after a zone transition.
                return;
            }

            double nowSec = Clock.Elapsed.TotalSeconds;
            uint areaHash = LokiPoe.LocalData.AreaHash;

            lock (SyncLock)
            {
                if (_lastTickSec <= 0)
                    _lastTickSec = nowSec;

                double dt = Math.Min(MaxDeltaSeconds, Math.Max(0, nowSec - _lastTickSec));
                _lastTickSec = nowSec;

                if (areaHash != 0 && areaHash != _lastAreaHash)
                {
                    Monsters.Clear();
                    _lastAreaHash = areaHash;
                }

                var myPos = LokiPoe.Me.Position;
                bool bossNearbyAlive = false;
                bool dealtGeneralDamageThisTick = false;
                bool dealtBossDamageThisTick = false;

                if (LokiPoe.ObjectManager.Objects == null)
                    return;

                foreach (var m in LokiPoe.ObjectManager.GetObjectsByType<Monster>())
                {
                    if (m == null || !m.IsValid || !m.IsHostile)
                        continue;

                    float dist = m.Position.Distance(myPos);
                    if (dist > TrackRange)
                        continue;

                    bool isBoss = m.Rarity == Rarity.Unique;
                    if (isBoss && !m.IsDead && dist <= BossPresenceRange)
                        bossNearbyAlive = true;

                    long currentHpEs = m.IsDead ? 0 : Math.Max(0L, (long)m.Health + m.EnergyShield);

                    if (!Monsters.TryGetValue(m.Id, out var tracked))
                    {
                        if (!m.IsDead && currentHpEs > 0)
                        {
                            Monsters[m.Id] = new TrackedMonster
                            {
                                LastHpEs = currentHpEs,
                                Rarity = m.Rarity,
                                LastSeenSec = nowSec
                            };
                        }
                        continue;
                    }

                    long delta = tracked.LastHpEs - currentHpEs;
                    if (delta > 0)
                    {
                        _totalDamageDealt += delta;
                        dealtGeneralDamageThisTick = true;

                        if (isBoss || tracked.Rarity == Rarity.Unique)
                        {
                            _bossDamageDealt += delta;
                            dealtBossDamageThisTick = true;
                        }
                    }

                    tracked.LastHpEs = currentHpEs;
                    tracked.LastSeenSec = nowSec;
                }

                if (dealtGeneralDamageThisTick)
                    _lastGeneralDamageSec = nowSec;

                if (dealtBossDamageThisTick)
                    _lastBossDamageSec = nowSec;

                if (dt > 0)
                {
                    if (nowSec - _lastGeneralDamageSec <= CombatTailSeconds)
                        _generalCombatSeconds += dt;

                    if (bossNearbyAlive || nowSec - _lastBossDamageSec <= CombatTailSeconds)
                        _bossCombatSeconds += dt;
                }

                // Prune stale monster entries older than 15 seconds
                if (Monsters.Count > 128)
                {
                    var staleIds = new List<int>();
                    foreach (var kvp in Monsters)
                    {
                        if (nowSec - kvp.Value.LastSeenSec > 15.0)
                            staleIds.Add(kvp.Key);
                    }
                    foreach (int id in staleIds)
                        Monsters.Remove(id);
                }
            }
        }

        public static (long TotalDamageDealt, double GeneralCombatSeconds, double GeneralAverageDps,
            long BossDamageDealt, double BossCombatSeconds, double BossAverageDps) GetSnapshot()
        {
            lock (SyncLock)
            {
                double generalDps = _generalCombatSeconds > 0.1 ? _totalDamageDealt / _generalCombatSeconds : 0.0;
                double bossDps = _bossCombatSeconds > 0.1 ? _bossDamageDealt / _bossCombatSeconds : 0.0;
                return (_totalDamageDealt, _generalCombatSeconds, generalDps,
                    _bossDamageDealt, _bossCombatSeconds, bossDps);
            }
        }
    }
}
