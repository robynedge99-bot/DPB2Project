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
        private readonly struct BlockageSnapshot
        {
            public int Id { get; }
            public Vector2i Position { get; }
            public float MinX { get; }
            public float MinY { get; }
            public float MaxX { get; }
            public float MaxY { get; }
            public string Metadata { get; }

            public BlockageSnapshot(int id, Vector2i position, float minX, float minY, float maxX, float maxY, string metadata)
            {
                Id = id;
                Position = position;
                MinX = minX;
                MinY = minY;
                MaxX = maxX;
                MaxY = maxY;
                Metadata = metadata;
            }
        }

        private static readonly string[] BlockedDoorTokens =
        {
            "KeyDoor",
            "BossArenaSpikeGate",
            "BossForceFieldDoor",
            "ForceField",
            "MemorialGate",
            "Memorial Gate",
            "MachinariumArenaPillar",
            "StageBlocking",
            "CryptSecretDoor",
            "LockedDoor",
            "VaultDoor",
            "Sealed",
            "AltarDoor",
            "BossDoor"
        };

        private static bool IsInputSafe()
        {
            return LokiPoe.IsInGame && LokiPoe.Me != null && !LokiPoe.Me.IsDead && LokiPoe.ProcessHookManager.IsEnabled && !LokiPoe.InGameState.SkillsUi.IsOpened;
        }

        private static bool HasPathToMonster(Vector2i myPos, Monster m, Vector2i targetPos, IReadOnlyList<BlockageSnapshot> blockingDoors)
        {
            if (IsKnownPitBoss(m))
                return true;
            if (ExilePather.PathExistsBetween(myPos, targetPos))
                return true;
            if (m != null && m.Rarity == Rarity.Unique)
            {
                Vector2i nearBoss = ExilePather.FastWalkablePositionFor(targetPos, 20, true);
                if (nearBoss != Vector2i.Zero &&
                    !SegmentIntersectsAnyBlockage(myPos, nearBoss, blockingDoors) &&
                    ExilePather.PathExistsBetween(myPos, nearBoss))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsKnownPitBoss(Monster m)
        {
            if (m == null) return false;
            string name = m.Name ?? string.Empty;
            string meta = m.Metadata ?? string.Empty;
            return meta.Contains("TitanBoss", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("TorGul", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Tor Gul", StringComparison.OrdinalIgnoreCase);
        }

        private static bool ContainsAnyToken(string value, string[] tokens)
        {
            if (string.IsNullOrEmpty(value) || tokens == null)
                return false;
            for (int i = 0; i < tokens.Length; i++)
            {
                if (value.Contains(tokens[i], StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static bool IsLockedOrArenaBlockageStatic(TriggerableBlockage d)
        {
            if (d == null) return false;
            string meta = d.Metadata ?? string.Empty;
            if (meta.Contains("HeightHelper", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("MegalithBossBlocking", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("StoneCircle/Objects/RuneRock", StringComparison.OrdinalIgnoreCase))
                return false;
            if (!d.IsTargetable)
                return true;
            string name = d.Name ?? string.Empty;
            return ContainsAnyToken(meta, BlockedDoorTokens) || ContainsAnyToken(name, BlockedDoorTokens);
        }

        private bool IsLockedOrArenaBlockage(TriggerableBlockage d)
        {
            if (d == null) return false;
            return _moverBlockedDoorIds.Contains(d.Id) || IsLockedOrArenaBlockageStatic(d);
        }

        private static bool TryGetBlockageAabb(TriggerableBlockage d, out float minX, out float minY, out float maxX, out float maxY)
        {
            minX = minY = maxX = maxY = 0f;
            if (d == null) return false;

            Vector2i pos = d.Position;
            Vector2i bMin = d.BoundsMin;
            Vector2i bMax = d.BoundsMax;
            if ((bMin != Vector2i.Zero || bMax != Vector2i.Zero) &&
                Math.Abs(bMax.X - bMin.X) > 0 &&
                Math.Abs(bMax.Y - bMin.Y) > 0)
            {
                float rawMinX = Math.Min(bMin.X, bMax.X);
                float rawMaxX = Math.Max(bMin.X, bMax.X);
                float rawMinY = Math.Min(bMin.Y, bMax.Y);
                float rawMaxY = Math.Max(bMin.Y, bMax.Y);
                float centerX = (rawMinX + rawMaxX) * 0.5f;
                float centerY = (rawMinY + rawMaxY) * 0.5f;
                if (Math.Abs(centerX - pos.X) <= 250f &&
                    Math.Abs(centerY - pos.Y) <= 250f &&
                    (rawMaxX - rawMinX) <= 250f &&
                    (rawMaxY - rawMinY) <= 250f)
                {
                    minX = rawMinX - 4f;
                    maxX = rawMaxX + 4f;
                    minY = rawMinY - 4f;
                    maxY = rawMaxY + 4f;
                    return true;
                }
            }

            float half = Math.Clamp(d.CharacterSize > 0 ? d.CharacterSize : 10f, 8f, 20f);
            minX = pos.X - half;
            maxX = pos.X + half;
            minY = pos.Y - half;
            maxY = pos.Y + half;
            return true;
        }

        private static bool SegmentIntersectsAabb(Vector2i a, Vector2i b, float minX, float minY, float maxX, float maxY)
        {
            float dx = b.X - a.X;
            float dy = b.Y - a.Y;
            float t0 = 0f;
            float t1 = 1f;

            float[] p = { -dx, dx, -dy, dy };
            float[] q = { a.X - minX, maxX - a.X, a.Y - minY, maxY - a.Y };

            for (int i = 0; i < 4; i++)
            {
                if (Math.Abs(p[i]) < 1e-6f)
                {
                    if (q[i] < 0f)
                        return false;
                }
                else
                {
                    float t = q[i] / p[i];
                    if (p[i] < 0f)
                    {
                        if (t > t1) return false;
                        if (t > t0) t0 = t;
                    }
                    else
                    {
                        if (t < t0) return false;
                        if (t < t1) t1 = t;
                    }
                }
            }

            return t0 <= t1;
        }

        private static bool SegmentIntersectsBlockage(Vector2i myPos, Vector2i targetPos, in BlockageSnapshot door)
        {
            if (myPos.X >= door.MinX && myPos.X <= door.MaxX &&
                myPos.Y >= door.MinY && myPos.Y <= door.MaxY)
            {
                float width = door.MaxX - door.MinX;
                float height = door.MaxY - door.MinY;
                if (Math.Abs(width - height) >= 8f)
                {
                    if (width > height)
                        return (long)(targetPos.Y - door.Position.Y) * (myPos.Y - door.Position.Y) < 0;
                    return (long)(targetPos.X - door.Position.X) * (myPos.X - door.Position.X) < 0;
                }

                long dot = (long)(targetPos.X - door.Position.X) * (myPos.X - door.Position.X) +
                           (long)(targetPos.Y - door.Position.Y) * (myPos.Y - door.Position.Y);
                return dot < 0 && myPos.Distance(targetPos) > myPos.Distance(door.Position);
            }

            return SegmentIntersectsAabb(myPos, targetPos, door.MinX, door.MinY, door.MaxX, door.MaxY);
        }

        private static bool SegmentIntersectsAnyBlockage(Vector2i myPos, Vector2i targetPos, IReadOnlyList<BlockageSnapshot> doors)
        {
            if (doors == null || doors.Count == 0)
                return false;
            for (int i = 0; i < doors.Count; i++)
            {
                if (SegmentIntersectsBlockage(myPos, targetPos, doors[i]))
                    return true;
            }
            return false;
        }

        private List<BlockageSnapshot> GetBlockingDoors(float maxDistance = 95f)
            => GetBlockingDoors(maxDistance, out _);

        private List<BlockageSnapshot> GetBlockingDoors(float maxDistance, out bool hasAnyClosedDoorNearby)
        {
            var result = new List<BlockageSnapshot>();
            hasAnyClosedDoorNearby = false;
            try
            {
                var blockages = LokiPoe.ObjectManager.GetObjectsByType<TriggerableBlockage>();
                if (blockages == null)
                    return result;

                foreach (var d in blockages)
                {
                    try
                    {
                        if (d == null || !d.IsValid || d.IsOpened || d.Distance > maxDistance)
                            continue;

                        if ((d.Metadata ?? string.Empty).Contains("MegalithBossBlocking", StringComparison.OrdinalIgnoreCase) ||
                            (d.Metadata ?? string.Empty).Contains("EmergeBlocking", StringComparison.OrdinalIgnoreCase))
                            continue;

                        hasAnyClosedDoorNearby = true;
                        if (!IsLockedOrArenaBlockage(d))
                            continue;

                        if (TryGetBlockageAabb(d, out float minX, out float minY, out float maxX, out float maxY))
                        {
                            result.Add(new BlockageSnapshot(d.Id, d.Position, minX, minY, maxX, maxY, d.Metadata ?? string.Empty));
                        }
                    }
                    catch (InvalidDataException) { }
                }
            }
            catch (InvalidDataException) { }
            return result;
        }

        private static bool SafeCanObjectSee(NetworkObject a, NetworkObject b, bool shouldUseRangedMap)
        {
            if (a == null || b == null) return false;
            try
            {
                return ExilePather.CanObjectSee(a, b, out _, true, shouldUseRangedMap);
            }
            catch (InvalidDataException)
            {
                return false;
            }
        }


        private static Vector2i GetMidpoint(Vector2i a, Vector2i b)
        {
            Vector2i mid = new Vector2i((a.X + b.X) / 2, (a.Y + b.Y) / 2);
            Vector2i walkable = ExilePather.FastWalkablePositionFor(mid, 12, true);
            return walkable != Vector2i.Zero ? walkable : b;
        }

        private static bool IsSafeFromClosedBlockages(Vector2i myPos, Vector2i candidate)
        {
            try
            {
                bool isOghamVillage = string.Equals(LokiPoe.CurrentWorldArea?.Id, "G1_13_2", StringComparison.OrdinalIgnoreCase);
                var doors = LokiPoe.ObjectManager.GetObjectsByType<TriggerableBlockage>();
                if (doors == null)
                    return true;

                foreach (var door in doors)
                {
                    try
                    {
                        if (door == null || !door.IsValid || door.IsOpened)
                            continue;
                        if (isOghamVillage &&
                            door.Metadata != null &&
                            door.Metadata.Contains("StageBlocking", StringComparison.OrdinalIgnoreCase) &&
                            myPos.Distance(door.Position) >= 28f &&
                            candidate.Distance(door.Position) < 28f)
                            return false;
                        if (myPos.Distance(door.Position) > 95f)
                            continue;
                        if (candidate.Distance(door.Position) < 14f)
                            return false;

                        if (TryGetBlockageAabb(door, out float minX, out float minY, out float maxX, out float maxY) &&
                            SegmentIntersectsBlockage(myPos, candidate,
                                new BlockageSnapshot(door.Id, door.Position, minX, minY, maxX, maxY, door.Metadata ?? string.Empty)))
                        {
                            return false;
                        }
                    }
                    catch (InvalidDataException) { }
                }
            }
            catch { }
            return true;
        }

        private static bool TryGetKitePosition(Vector2i myPos, Vector2i threatPos, int distance, out Vector2i kiteSpot, IReadOnlyList<Monster> hostiles = null, Vector2i? sigilAnchor = null, float sigilMaxRadius = 35f)
        {
            kiteSpot = Vector2i.Zero;
            Vector2i away = myPos - threatPos;
            double baseLen = Math.Sqrt(away.X * away.X + away.Y * away.Y);
            double angleJitter = ((LokiPoe.Random.Next(8, 16) * (LokiPoe.Random.Next(0, 2) == 0 ? 1 : -1)) * Math.PI) / 180.0;
            double baseAngle = (baseLen < 0.1 ? 0.0 : Math.Atan2(away.Y, away.X)) + angleJitter;

            double[] angleOffsets = { 0.0, Math.PI / 4.0, -Math.PI / 4.0, Math.PI / 2.0, -Math.PI / 2.0, (3.0 * Math.PI) / 4.0, -(3.0 * Math.PI) / 4.0 };
            var candidates = new List<(Vector2i Point, double OffsetPenalty)>();
            foreach (double offset in angleOffsets)
            {
                double ang = baseAngle + offset;
                candidates.Add((new Vector2i(
                    myPos.X + (int)Math.Round(Math.Cos(ang) * distance),
                    myPos.Y + (int)Math.Round(Math.Sin(ang) * distance)), Math.Abs(offset) * 1.5));
            }

            // When inside an active Sigil of Power, also sample points around the Sigil circle perimeter
            // so we kite AROUND the inside of the circle instead of running straight out the back!
            if (sigilAnchor.HasValue)
            {
                foreach (int r in new[] { 18, 30 })
                {
                    for (int deg = 0; deg < 360; deg += 30)
                    {
                        double rad = deg * (Math.PI / 180.0);
                        candidates.Add((new Vector2i(
                            sigilAnchor.Value.X + (int)Math.Round(Math.Cos(rad) * r),
                            sigilAnchor.Value.Y + (int)Math.Round(Math.Sin(rad) * r)), 0.5));
                    }
                }
            }

            bool scoreAllHostiles = (hostiles != null && hostiles.Count > 1) || sigilAnchor.HasValue;
            // Snapshot hostile positions once instead of re-reading h.Position 2x per hostile per candidate.
            List<Vector2i> hostilePositions = null;
            if (hostiles != null && hostiles.Count > 1)
            {
                hostilePositions = new List<Vector2i>(hostiles.Count);
                for (int i = 0; i < hostiles.Count; i++)
                {
                    Monster h = hostiles[i];
                    if (h != null && h.IsValid)
                        hostilePositions.Add(h.Position);
                }
            }
            _frameSnapshot.EnsureClosedBlockagesFresh();
            _frameSnapshot.EnsureGroundHazardsFresh(StandaloneGroundEffectSubstrings, ThreatSenseExplosionSubstrings);
            double bestScore = double.NegativeInfinity;
            Vector2i bestSpot = Vector2i.Zero;
            float myThreatDist = myPos.Distance(threatPos);

            foreach (var (candidate, offsetPenalty) in candidates)
            {
                Vector2i walkable = ExilePather.FastWalkablePositionFor(candidate, 14, true);
                bool insideSigil = sigilAnchor.HasValue && walkable.Distance(sigilAnchor.Value) <= sigilMaxRadius;
                bool keepsSafeThreatDist = walkable.Distance(threatPos) > myThreatDist - 2f ||
                                           (insideSigil && walkable.Distance(threatPos) >= Math.Min(18f, myThreatDist + 4f));
                if (walkable != Vector2i.Zero &&
                    walkable.Distance(myPos) >= 10f &&
                    keepsSafeThreatDist &&
                    ExilePather.Raycast(myPos, walkable, out _) &&
                    _frameSnapshot.IsSegmentClearOfBlockages(myPos, walkable) &&
                    IsSafeFromViperSpearWall(walkable) &&
                    !_frameSnapshot.IsPositionInGroundHazard(walkable))
                {
                    if (!scoreAllHostiles)
                    {
                        kiteSpot = walkable;
                        return true;
                    }

                    double score = (walkable.Distance(threatPos) - myThreatDist) - offsetPenalty;
                    if (hostilePositions != null)
                    {
                        for (int i = 0; i < hostilePositions.Count; i++)
                        {
                            Vector2i hp = hostilePositions[i];
                            float dCand = walkable.Distance(hp);
                            float dCur = myPos.Distance(hp);
                            if (dCand < 22f)
                                score -= (22f - dCand) * 8.0;
                            if (dCand < dCur - 1f)
                                score -= (dCur - dCand) * 3.0;
                            else if (dCand > dCur)
                                score += Math.Min(dCand - dCur, 15f) * 0.5;
                        }
                    }

                    if (sigilAnchor.HasValue)
                    {
                        float dSigil = walkable.Distance(sigilAnchor.Value);
                        if (dSigil <= sigilMaxRadius)
                            score += 120.0;
                        else
                            score -= (dSigil - sigilMaxRadius) * 10.0;
                    }

                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestSpot = walkable;
                    }
                }
            }

            if (bestSpot != Vector2i.Zero)
            {
                kiteSpot = bestSpot;
                return true;
            }
            return false;
        }

        private bool RecordPlayerHitWindow(long nowMs, int windowMs, int hitThreshold)
        {
            try
            {
                int currentPool = LokiPoe.Me.Health + LokiPoe.Me.EnergyShield;
                if (_lastEffectivePool > 0 && currentPool < _lastEffectivePool)
                {
                    _recentHitTimestampsMs.Enqueue(nowMs);
                }
                _lastEffectivePool = currentPool;

                while (_recentHitTimestampsMs.Count > 0 && nowMs - _recentHitTimestampsMs.Peek() > windowMs)
                {
                    _recentHitTimestampsMs.Dequeue();
                }

                return _recentHitTimestampsMs.Count >= hitThreshold;
            }
            catch
            {
                return false;
            }
        }

        private static bool TryGetWigglePosition(Vector2i myPos, Vector2i targetPos, int stepRadius, out Vector2i wiggleSpot, Vector2i? sigilAnchor = null, float sigilMaxRadius = 24f)
        {
            wiggleSpot = Vector2i.Zero;
            Vector2i toTarget = targetPos - myPos;
            double len = Math.Sqrt(toTarget.X * toTarget.X + toTarget.Y * toTarget.Y);
            if (len < 0.1)
                return false;

            int firstSign = LokiPoe.Random.Next(0, 2) == 0 ? 1 : -1;
            double jitterRad = (LokiPoe.Random.Next(-25, 26) * Math.PI) / 180.0;
            Vector2i fallback = Vector2i.Zero;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                int sign = attempt == 0 ? firstSign : -firstSign;
                double angle = Math.Atan2(toTarget.Y, toTarget.X) + (sign * Math.PI / 2.0) + jitterRad;

                Vector2i candidate = new Vector2i(
                    myPos.X + (int)Math.Round(Math.Cos(angle) * stepRadius),
                    myPos.Y + (int)Math.Round(Math.Sin(angle) * stepRadius));

                Vector2i walkable = ExilePather.FastWalkablePositionFor(candidate, 12, true);
                if (walkable != Vector2i.Zero &&
                    ExilePather.Raycast(myPos, walkable, out _) &&
                    IsSafeFromClosedBlockages(myPos, walkable))
                {
                    if (!sigilAnchor.HasValue || walkable.Distance(sigilAnchor.Value) <= sigilMaxRadius)
                    {
                        wiggleSpot = walkable;
                        return true;
                    }
                    if (fallback == Vector2i.Zero)
                        fallback = walkable;
                }
            }
            if (fallback != Vector2i.Zero)
            {
                wiggleSpot = fallback;
                return true;
            }
            return false;
        }

        private bool IsSafeFromBackCliffs(Monster boss, Vector2i candidate)
        {
            if (boss == null || boss.Name == null)
                return true;
            if (boss.Name.Contains("Azarian", StringComparison.OrdinalIgnoreCase) &&
                _bossSpawnPos.TryGetValue(boss.Id, out var azarianCenter))
            {
                // Keep Azarian kites inside the center of the arena so we never back into the 4 corner oil lamps
                return candidate.Distance(azarianCenter) <= 36f;
            }
            if (!boss.Name.Contains("Rathbreaker", StringComparison.OrdinalIgnoreCase))
                return true;
            if (!_bossSpawnPos.TryGetValue(boss.Id, out var spawnPos) ||
                !_bossEntryPos.TryGetValue(boss.Id, out var entryPos))
                return true;

            long safeDx = entryPos.X - spawnPos.X;
            long safeDy = entryPos.Y - spawnPos.Y;
            if (safeDx * safeDx + safeDy * safeDy < 25)
                return true;

            long candDx = candidate.X - spawnPos.X;
            long candDy = candidate.Y - spawnPos.Y;
            return (candDx * safeDx + candDy * safeDy) >= 0;
        }

        public static bool IsViperNapuatziArenaArea(string areaId, string areaName)
        {
            string id = areaId ?? string.Empty;
            string name = areaName ?? string.Empty;
            return string.Equals(id, "G3_14", StringComparison.OrdinalIgnoreCase) ||
                   id.Contains("Bazaar", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Bazaar", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Utzaal", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsSafeFromViperSpearWall(Vector2i candidate)
        {
            if (!IsViperNapuatziArenaArea(LokiPoe.CurrentWorldArea?.Id, LokiPoe.CurrentWorldArea?.Name))
                return true;

            try
            {
                foreach (var m in LokiPoe.ObjectManager.GetObjectsByType<Monster>())
                {
                    if (m == null || !m.IsValid)
                        continue;
                    string meta = m.Metadata;
                    if (meta != null && meta.Contains("ViperNapuatzi", StringComparison.OrdinalIgnoreCase) && m.IsDead)
                        return true;
                }
                foreach (var m in LokiPoe.ObjectManager.GetObjectsByType<Monster>())
                {
                    if (m == null || !m.IsValid || m.IsDead)
                        continue;
                    string meta = m.Metadata;
                    if (meta != null &&
                        (meta.Contains("ViperLegionnaireShieldNapuatzi", StringComparison.OrdinalIgnoreCase) ||
                         (meta.Contains("ViperLegionnaire", StringComparison.OrdinalIgnoreCase) &&
                          (m.Rarity == Rarity.Normal && !m.IsTargetable))) &&
                        candidate.Distance(m.Position) < 28f)
                    {
                        return false;
                    }
                }
            }
            catch { }

            return true;
        }

        private bool TryGetBossCirclingPosition(Vector2i myPos, Vector2i bossPos, int orbitRadius, out Vector2i orbitSpot)
        {
            orbitSpot = Vector2i.Zero;
            Vector2i center = ExilePather.FastWalkablePositionFor(bossPos, 18, true);
            if (center == Vector2i.Zero)
                center = bossPos;

            // Synchronize orbit angle to current relative position so the bot never attempts to leap across the boss arena
            double currentRad = Math.Atan2(myPos.Y - center.Y, myPos.X - center.X);
            int currentAngle = (int)Math.Round(currentRad * 180.0 / Math.PI);
            currentAngle = (currentAngle % 360 + 360) % 360;
            int angleDiff = Math.Abs((_bossOrbitAngleDeg - currentAngle + 180) % 360 - 180);
            if (angleDiff > 70)
            {
                _bossOrbitAngleDeg = currentAngle;
            }

            // For ranged boss profiles (radius >= 20), do NOT compress orbit radius below 1.0x so the bot never creeps into melee range!
            double[] scales = orbitRadius >= 20 ? new[] { 1.25, 1.1, 1.0 } : new[] { 1.0, 0.75, 0.55 };
            for (int dirTry = 0; dirTry < 2; dirTry++)
            {
                int angleJitterDeg = LokiPoe.Random.Next(8, 16) * (LokiPoe.Random.Next(0, 2) == 0 ? 1 : -1);
                int nextAngle = (_bossOrbitAngleDeg + (_bossOrbitDirection * 45) + angleJitterDeg + 360) % 360;
                double rad = (nextAngle * Math.PI) / 180.0;

                foreach (double scale in scales)
                {
                    int r = (int)Math.Round(orbitRadius * scale);
                    Vector2i candidate = new Vector2i(
                        center.X + (int)Math.Round(Math.Cos(rad) * r),
                        center.Y + (int)Math.Round(Math.Sin(rad) * r));

                    Vector2i walkable = ExilePather.FastWalkablePositionFor(candidate, 12, true);
                    if (walkable != Vector2i.Zero &&
                        walkable.Distance(myPos) >= 8 &&
                        ExilePather.PathExistsBetween(myPos, walkable) &&
                        IsSafeFromClosedBlockages(myPos, walkable) &&
                        IsSafeFromViperSpearWall(walkable))
                    {
                        _bossOrbitAngleDeg = nextAngle;
                        orbitSpot = walkable;
                        return true;
                    }
                }

                // Reverse orbit direction if arena wall blocks current tangential arc
                _bossOrbitDirection = -_bossOrbitDirection;
            }

            return false;
        }

        public static Vector2i PickBestMultiPartBossAimPosition(
            Vector2i myPos,
            Vector2i bossRootPos,
            IReadOnlyList<Vector2i> sameMetadataProxyPositions,
            out bool usedProxy)
        {
            usedProxy = false;
            if (sameMetadataProxyPositions == null || sameMetadataProxyPositions.Count == 0)
                return bossRootPos;

            Vector2i best = Vector2i.Zero;
            float bestDist = float.MaxValue;
            for (int i = 0; i < sameMetadataProxyPositions.Count; i++)
            {
                Vector2i p = sameMetadataProxyPositions[i];
                if (p == Vector2i.Zero || p.Distance(bossRootPos) > 200f)
                    continue;
                float d = myPos.Distance(p);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = p;
                }
            }
            if (best != Vector2i.Zero)
            {
                usedProxy = true;
                return best;
            }
            return bossRootPos;
        }

        public static bool IsBeastTelegraphSkill(string internalName, string displayName)
        {
            string a = internalName ?? string.Empty;
            string b = displayName ?? string.Empty;
            return a.IndexOf("geometry_spell", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   b.IndexOf("geometry_spell", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   a.IndexOf("change_to_stance", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   b.IndexOf("change_to_stance", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static Vector2i ResolveBossAimPosition(Vector2i myPos, Monster target, out bool hasMultiPartProxy)
        {
            hasMultiPartProxy = false;
            if (target == null || !target.IsValid)
                return Vector2i.Zero;
            Vector2i rootPos = target.Position;
            if (target.Rarity != Rarity.Unique || string.IsNullOrEmpty(target.Metadata))
                return rootPos;
            var proxies = new List<Vector2i>();
            try
            {
                string meta = target.Metadata;
                foreach (var o in LokiPoe.ObjectManager.Objects)
                {
                    if (o == null || !o.IsValid || o.Id == target.Id || o is Monster)
                        continue;
                    if (string.Equals(o.Metadata, meta, StringComparison.OrdinalIgnoreCase))
                        proxies.Add(o.Position);
                }
            }
            catch { }
            return PickBestMultiPartBossAimPosition(myPos, rootPos, proxies, out hasMultiPartProxy);
        }

        // exCore2/MinimapIcons/config/ignored_entities.txt + POE2Radar JunkFilter.cs + ExiledBot2 v0.9.4f-v0.11.0b — Invincible / invisible daemon & non-combat blacklist
        private static readonly string[] IgnoredDaemonSubstrings =
        {
            "TheBeastPhase1Tentacle",
            "VaalConstructs/Ball/VaalBowlingBall",
            "LeagueAffliction/DoodadDaemons/",
            "Monsters/InvisibleFire/",
            "Monsters/InvisibleCurse/",
            "Monsters/InvisibleAura/",
            "Monsters/Invisible/",
            "Monsters/Daemon",
            "LeagueRitual/FireMeteorDaemon",
            "LeagueRitual/GenericSpeedDaemon",
            "LeagueRitual/ColdRotatingBeamDaemon",
            "LeagueRitual/GenericEnergyShieldDaemon",
            "LeagueRitual/GenericMassiveDaemon",
            "LeagueRitual/ChaosGreenVinesDaemon",
            "LeagueRitual/ChaosSoulrendPortalDaemon",
            "LeagueRitual/VaalAtziriDaemon",
            "LeagueRitual/LightningPylonDaemon",
            "FrogGod/SilverOrb",
            "FrogGod/SilverPool",
            "AvariusCasticusStatue",
            "MaligaroDesecrate",
            "ViperLegionnaireShieldNapuatzi",
            "OfferingSpike",
            "MachinariumArenaPillar",
            // ExiledBot2 v0.9.4f - v0.11.0b discovered invincible / non-attackable entities
            "CaptainRothBossCannon",
            "Azmerian",
            "SpiritOfTheOwl",
            "Spirit Of The Owl",
            "OwlSpirit",
            "AbyssFish",
            "Abyss_Fish",
            "SkeletonSoldierRangedMapBossClone",
            "BloodlinesGhostTotem",
            "Monsters/Parasites",
            "NecromancerOrb",
            "PossesedDaemon",
            "PossessedDaemon",
            "TormentedSpirits/Spiritofthe",
            // POE2Radar JunkFilter.cs 22 non-combat / daemon / decoy patterns
            "/attachments",
            "microtransactions",
            "/timelines/",
            "stashskins",
            "hairstyles",
            "/outfits/",
            "/fx/",
            "/mat/",
            "/ao/",
            "/epk/",
            "/graph/",
            "/audio/",
            "/environment/",
            "monstermods",
            "essencemoddaemons",
            "tormentedspirits",
            "/daemon/",
            "/pet/",
            "/clone/",
            "playersummoned",
            "bossroomminimapicon",
            "/runemarked"
        };

        /// <summary>
        /// POE2Radar Poe2Live.IsIndestructible + DPB2 Monster.IsActive stat checks:
        /// Detects invulnerable boss phases, untargetable burrowed/phased actors, and cannot_be_damaged stats
        /// (136 = base_cannot_be_damaged, 871 = untargetable/inactive stat, 18186/18189 = cannot_be_damaged).
        /// </summary>
        public static bool IsDamageImmune(Monster m)
        {
            if (m == null) return true;
            try
            {
                if (m.CannotDie || m.IsHidden || m.IsImprisoned ||
                    HasMonsterAura(m, "hidden_monster") ||
                    HasMonsterAura(m, "phasing_no_visual") ||
                    HasMonsterAura(m, "abyss_lightless_well_immune") ||
                    (string.Equals(LokiPoe.CurrentWorldArea?.Id, "P1_2", StringComparison.OrdinalIgnoreCase) &&
                     (m.Name ?? string.Empty).Contains("Shackled Wraith", StringComparison.OrdinalIgnoreCase)))
                    return true;

                if (m.GetStat(StatTypeGGG.CannotBeDamaged) > 0 ||
                    m.GetStat(StatTypeGGG.BaseCannotBeDamaged) > 0 ||
                    m.GetStat((StatTypeGGG)136) > 0 ||
                    m.GetStat((StatTypeGGG)871) > 0 ||
                    m.GetStat((StatTypeGGG)18186) > 0 ||
                    m.GetStat((StatTypeGGG)18189) > 0)
                {
                    return true;
                }
            }
            catch
            {
                // Ignore transient memory read exceptions during phase transitions
            }
            return false;
        }

        // devklex/ThreatSense/data/effect_rules.json & MinimapIcons/config/mod_alerts.txt — Lethal ground explosions, volatiles & boss slam telegraphs
        public static readonly string[] ThreatSenseExplosionSubstrings =
        {
            "VolatilePlants",
            "VolatileCore",
            "Volatile Core",
            "TreeVolatile",
            "volatile_explode",
            "flameblood_volatile",
            "volatile_root",
            "VolatileRocks",
            "exploding_orb",
            "Fireball",
            "FlameOrb",
            "FireOrb",
            "FireSphere",
            "Meteor",
            "LivingCrystals",
            "ExplodingCrystals",
            "crystal_beam",
            "druid_crystalrain",
            "FlameBeacon",
            "FrostBearer",
            "StormBearer",
            "MDPerennialKingObsidianStorm",
            "ObsidianStorm",
            "PerennialKingOrbitTornado",
            "OrbitTornado",
            "PerennialKingObsidianSwordFencePost",
            "ServerBeamEffect",
            "BearerOnDeath",
            "BeaconOnDeath",
            "ExplodesOnDeath",
            "VolatileOnDeath",
            "AnomalyOnDeath",
            "DrowningOrb",
            "WaterOrb",
            "WaterSphere",
            "Whirlpool",
            "ManaSiphon",
            "CorpseDetonation",
            // Chilled ground & Lachlann ice slam telegraphs
            "chilled_ground",
            "cold_degen",
            "ice_ground",
            "ice_patch",
            "frost_ground",
            "ice_slam",
            "LachlannSlam",
            // Boss-specific telegraph & one-shot slam markers from evidence/excore2/threatsense-effect-rules.json
            "EAASharkBossBurrowedFinSinkTelegraph",
            "EGScorpionBossLeapTelegraph",
            "SOSpiritOfTheOxWarning",
            "SOIceOwlBossIceSpikeMarker",
            "SOTangmazuStormCallMarker",
            "GSDoomBossSummoningSlamMarker",
            "GAVaalColossusBossMarkerSlam",
            "GTMarakethSentinelMaceBossIceMarkers",
            "SONecroMeteorMarker",
            "SONecroLightningMarker",
            "flame_lane_warning",
            "tarollo_detonate_slave_telegraph",
            "aod_divine_blob_chargeup",
            "DetonateDeadTelegraph",
            "mastodon_ground_stomp",
            "GreatSnakeSkeletonBoss/groundDust",
            "DeepDweller/ao/floppy_ground",
            "VerisiumGroundSlam",
            "FungalBurstDaemon",
            "twilightsorceror_fire_beam",
            "twilightsorceror_fire_beam_damage",
            "TheBeastPhase1Tentacle",
            "TentacleSlamLocation",
            "BeastAreaDenial"
        };

        public static bool IsIgnoredDaemonNameOrMetadata(string name, string metadata)
        {
            if (!string.IsNullOrEmpty(name))
            {
                if (name.Equals("Daemon", StringComparison.OrdinalIgnoreCase))
                    return true;
                if (name.Contains("[DNT", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            string meta = metadata ?? string.Empty;
            if (string.IsNullOrEmpty(meta)) return false;
            if (meta.Contains("MonsterMod", StringComparison.OrdinalIgnoreCase))
                return true;

            for (int i = 0; i < IgnoredDaemonSubstrings.Length; i++)
            {
                if (meta.Contains(IgnoredDaemonSubstrings[i], StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        public static bool IsIgnoredDaemonEntity(NetworkObject obj)
        {
            if (obj == null) return true;
            return IsIgnoredDaemonNameOrMetadata(obj.Name, obj.Metadata);
        }

        private static int CountFriendlyBoneMinions()
        {
            int count = 0;
            try
            {
                var monsters = LokiPoe.ObjectManager.GetObjectsByType<Monster>();
                if (monsters == null) return 0;
                foreach (var m in monsters)
                {
                    try
                    {
                        if (m != null && m.IsValid && !m.IsAliveHostile && m.Reaction == Reaction.Friendly &&
                            !m.IsDead && m.Distance <= 55f &&
                            ((m.Metadata != null && (m.Metadata.Contains("Bone", StringComparison.OrdinalIgnoreCase) ||
                                                     m.Metadata.Contains("Construct", StringComparison.OrdinalIgnoreCase))) ||
                             (m.Name != null && (m.Name.Contains("Bone", StringComparison.OrdinalIgnoreCase) ||
                                                 m.Name.Contains("Construct", StringComparison.OrdinalIgnoreCase)))))
                        {
                            count++;
                        }
                    }
                    catch (InvalidDataException) { }
                }
            }
            catch (InvalidDataException) { }
            return count;
        }

        private static bool TryGetBestUnearthCorpseCluster(Vector2i myPos, float maxRange, out Vector2i bestPos, out int bestClusterCount)
        {
            bestPos = Vector2i.Zero;
            bestClusterCount = 0;
            var usable = new List<(Vector2i Pos, float Dist)>();
            try
            {
                var monsters = LokiPoe.ObjectManager.GetObjectsByType<Monster>();
                if (monsters == null) return false;
                foreach (var m in monsters)
                {
                    try
                    {
                        if (m != null && m.IsValid && !m.IsAliveHostile && m.IsDead &&
                            (m.CorpseUsable || (m.Reaction != Reaction.Friendly && !IsIgnoredDaemonEntity(m))) &&
                            m.Distance <= maxRange)
                            usable.Add((m.Position, m.Distance));
                    }
                    catch (InvalidDataException) { }
                }
            }
            catch (InvalidDataException) { }

            if (usable.Count == 0)
                return false;

            double bestScore = double.MinValue;
            for (int i = 0; i < usable.Count; i++)
            {
                int neighbors = 0;
                for (int j = 0; j < usable.Count; j++)
                {
                    if (usable[i].Pos.Distance(usable[j].Pos) <= 18f)
                        neighbors++;
                }
                double score = neighbors * 100.0 - usable[i].Dist;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestPos = usable[i].Pos;
                    bestClusterCount = neighbors;
                }
            }

            return bestClusterCount > 0;
        }

        private static bool ShouldCastOffering(out Vector2i targetPos)
        {
            targetPos = Vector2i.Zero;
            if (LokiPoe.Me == null) return false;

            // 1. Check if player already has Spirit Offering "infusion" or Pain Offering buff
            if (LokiPoe.Me.HasAura("infusion") || LokiPoe.Me.HasAura("pain_offering_buff") || LokiPoe.Me.HasAura("bone_offering"))
                return false;

            // 2. Check SquirrelRat/MinionHelper-PoE2 condition: active OfferingSpike already present
            bool activeSpike = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                .Any(m => m != null && m.IsValid && m.Distance <= 45f &&
                          m.Metadata != null && m.Metadata.Contains("OfferingSpike", StringComparison.OrdinalIgnoreCase));
            if (activeSpike)
                return false;

            // 3. Find a friendly Skeleton minion within 35 units to sacrifice/impale
            var skeleton = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                .Where(m => m != null && m.IsValid && m.Reaction == Reaction.Friendly && m.Distance <= 35f &&
                            ((m.Metadata != null && m.Metadata.Contains("Skeleton", StringComparison.OrdinalIgnoreCase)) ||
                             (m.Name != null && m.Name.Contains("Skelet", StringComparison.OrdinalIgnoreCase))))
                .OrderBy(m => m.Distance)
                .FirstOrDefault();

            if (skeleton != null)
            {
                targetPos = skeleton.Position;
                return true;
            }
            return false;
        }

        private static readonly string[] StandaloneGroundEffectSubstrings =
        {
            "burning_ground", "ground_fire", "desecrated_ground", "ground_desecrat",
            "caustic_ground", "caustic_cloud", "shocked_ground", "ground_lightning",
            "blood_ground", "plague_ground", "chilled_ground", "poison_ground",
            "FungalBurstSpawner", "VisibleServerGroundEffect"
        };

        private static readonly string[] GroundDegenAuraSubstrings =
        {
            "ground_fire_burn", "burning_ground", "ignited", "ignite",
            "ground_desecration", "ground_lightning_shock",
            "caustic_cloud", "atlas_orion_meteor_ground", "searing_bond_in_beam",
            "chaos_bond_in_beam", "tangle_drowning", "drowning",
            "ground_fungal_artillery", "twilightsorceror_fire_beam_damage",
            "twilightsorceror_fire_beam", "seawitch_lightning_beam",
            "tornado"
        };

        public static bool HasBeamOrGroundDegenAura(IEnumerable<string> auraNames, LichDecayRoutineConfig config = null)
        {
            if (auraNames == null)
                return false;
            config ??= LichDecayRoutineConfig.Current;

            foreach (string raw in auraNames)
            {
                if (string.IsNullOrWhiteSpace(raw))
                    continue;
                if (config != null && config.IsBeamHazardAura(raw))
                    return true;
                for (int i = 0; i < GroundDegenAuraSubstrings.Length; i++)
                {
                    if (raw.Contains(GroundDegenAuraSubstrings[i], StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            return false;
        }

        private static bool HasActiveBeamOrGroundDegenAura(LichDecayRoutineConfig config = null)
        {
            try
            {
                var auras = LokiPoe.Me?.Auras;
                if (auras == null)
                    return false;
                return HasBeamOrGroundDegenAura(
                    auras.Where(a => a != null).SelectMany(a => new[] { a.InternalName, a.Name }),
                    config);
            }
            catch
            {
                return false;
            }
        }

        private static readonly Stopwatch _sharedHazardEscapeSw = new Stopwatch();
        public static void NotifySharedHazardEscape() => _sharedHazardEscapeSw.Restart();
        public static long MsSinceLastSharedHazardEscape() => _sharedHazardEscapeSw.IsRunning ? _sharedHazardEscapeSw.ElapsedMilliseconds : long.MaxValue;

        public static bool ShouldSuppressGroundHazardEscape(
            bool urgentExplosion,
            bool isCiHazard,
            float healthPercent,
            int energyShieldMax,
            float energyShieldPercent,
            int castsSinceLastKite,
            bool isExternalPoiInteractionActive,
            bool hasActiveBeamOrGroundDegen)
        {
            if (urgentExplosion || hasActiveBeamOrGroundDegen)
                return false;

            if (energyShieldMax > 0 && energyShieldPercent < 80f)
                return false;

            bool healthy = isCiHazard
                ? energyShieldPercent >= 65f
                : (healthPercent >= 75f && (energyShieldMax <= 0 || energyShieldPercent >= 40f));
            bool hasHealthyEsBuffer = energyShieldMax >= 300 && energyShieldPercent > 50f;
            bool fullPoolsForNonUrgent =
                (energyShieldMax <= 0 || energyShieldPercent >= 95f) &&
                healthPercent >= 90f;

            return healthy || fullPoolsForNonUrgent || castsSinceLastKite == 0 || (hasHealthyEsBuffer && isExternalPoiInteractionActive);
        }

        public static void EvaluateEsDefenseTrigger(
            int energyShieldMax,
            float energyShieldPercent,
            int closeHostilesWithin12f,
            LichDecayRoutineConfig config,
            out bool shouldDefensiveEscape,
            out bool shouldBlinkOrDodge)
        {
            config ??= LichDecayRoutineConfig.Current;
            if (energyShieldMax <= 20)
            {
                shouldDefensiveEscape = false;
                shouldBlinkOrDodge = false;
                return;
            }

            shouldDefensiveEscape = energyShieldPercent <= config.EnergyShieldEscapePercent;
            shouldBlinkOrDodge = energyShieldPercent <= config.BlinkTriggerEsPercent ||
                                 (shouldDefensiveEscape && closeHostilesWithin12f >= 4);
        }

        public static bool IsBossBeelineFlagActive()
        {
            try
            {
                if (AppDomain.CurrentDomain.GetData("ForbiddenRites_BossBeelineActive") is bool b && b)
                    return true;
            }
            catch { }
            return IsDeliriumFogSprintActive;
        }

        private static bool IsBossBeelineOrSprintActive(IEnumerable<Monster> hostiles, Monster primaryTarget)
        {
            if (IsBossBeelineFlagActive())
                return true;

            // Distant Unique boss target heuristic: if we are currently fighting Normal/Magic packs while a distant Unique boss (> 35f) is tracked
            if (primaryTarget != null && primaryTarget.Rarity < Rarity.Rare)
            {
                if (hostiles != null && hostiles.Any(m =>
                    m != null && m.IsValid && !m.IsDead && m.Rarity == Rarity.Unique && m.Distance > 35f &&
                    !(m.Metadata ?? string.Empty).Contains("Exile", StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }

                try
                {
                    var raw = LokiPoe.ObjectManager.GetObjectsByType<Monster>();
                    if (raw != null && raw.Any(m =>
                        m != null && m.IsValid && m.IsAliveHostile && m.Rarity == Rarity.Unique &&
                        m.Distance > 35f && m.Distance <= 140f &&
                        !IsIgnoredDaemonEntity(m) &&
                        !(m.Metadata ?? string.Empty).Contains("Exile", StringComparison.OrdinalIgnoreCase)))
                    {
                        return true;
                    }
                }
                catch { }
            }

            return false;
        }

        private static int CountActiveFriendlyEffigies()
        {
            try
            {
                return LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                    .Count(m => m != null && m.IsValid && !m.IsDead && m.Reaction == Reaction.Friendly &&
                                m.Distance <= 55f &&
                                ((m.Name ?? string.Empty).Contains("Effigy", StringComparison.OrdinalIgnoreCase) ||
                                 (m.Metadata ?? string.Empty).Contains("DarkEffigy", StringComparison.OrdinalIgnoreCase) ||
                                 (m.Metadata ?? string.Empty).Contains("Totem", StringComparison.OrdinalIgnoreCase)));
            }
            catch
            {
                return 0;
            }
        }

        public static bool ShouldOpenSingleTargetWithDarkEffigy(
            bool autoDeployEnabled,
            int slotDarkEffigy,
            int slotSoulExtraction,
            int slotSoulrend,
            Rarity primaryRarity,
            int activeEffigyCount,
            int desiredEffigies,
            bool isBossInSpawnDrWindow,
            bool denseClosePack,
            long msSinceLastDarkEffigy,
            long effigyCooldownMs)
        {
            if (!autoDeployEnabled || slotDarkEffigy == -1)
                return false;
            if (slotSoulExtraction == -1 && slotSoulrend == -1)
                return false;
            if (primaryRarity < Rarity.Rare)
                return false;
            if (activeEffigyCount >= desiredEffigies)
                return false;
            if (isBossInSpawnDrWindow || denseClosePack)
                return false;
            return msSinceLastDarkEffigy >= effigyCooldownMs;
        }

        public static bool ShouldCastSingleTargetSoulExtraction(
            Rarity primaryRarity,
            bool targetHasDecay,
            bool targetHasEd,
            bool targetHasContagion,
            long msSinceLastSoulExtraction,
            long cooldownMs = 3500,
            float targetDistance = 999f)
        {
            if (primaryRarity < Rarity.Rare)
                return false;
            if (primaryRarity == Rarity.Unique && targetDistance <= 18f)
                return false;
            if (!targetHasEd)
                return false;
            if (!targetHasDecay && !targetHasContagion)
                return false;
            return msSinceLastSoulExtraction >= cooldownMs;
        }

        public static bool ShouldDeployDarkEffigyForPack(
            bool autoDeployEnabled,
            bool hasRareOrBoss,
            bool isRitualActive,
            bool isDeliriumFogSprintActive,
            bool isBossBeelineActive,
            bool bossBeelineSuppressNormalEffigy,
            int hostileCount,
            float manaPercent,
            bool hasMagicTarget = false)
        {
            if (!autoDeployEnabled)
                return false;
            if (hasRareOrBoss || isRitualActive)
                return true;
            if (isDeliriumFogSprintActive)
                return false;
            if (isBossBeelineActive && bossBeelineSuppressNormalEffigy)
                return false;
            return (hostileCount >= 2 || hasMagicTarget) && manaPercent >= 35f;
        }

        public static bool ShouldCastSoulExtraction(
            Rarity targetRarity,
            bool hasDecayActive,
            bool hasEssenceDrainActive,
            long elapsedSinceLastCastMs,
            long minCooldownMs = 3500)
        {
            return targetRarity >= Rarity.Rare &&
                   hasDecayActive &&
                   hasEssenceDrainActive &&
                   elapsedSinceLastCastMs >= minCooldownMs;
        }

        public static bool ShouldCastProfaneRitualOnCorpse(
            int slotProfaneRitual,
            int hostileCount,
            int corpseCount,
            float manaPercent,
            bool isDeliriumFogSprintActive,
            long elapsedSinceLastCastMs,
            long minCooldownMs = 5000)
        {
            return slotProfaneRitual != -1 &&
                   hostileCount >= 1 &&
                   corpseCount >= 1 &&
                   manaPercent >= 30f &&
                   !isDeliriumFogSprintActive &&
                   elapsedSinceLastCastMs >= minCooldownMs;
        }

        public static bool ShouldCastSoulrend(
            int slotSoulrend,
            Rarity targetRarity,
            bool hasPrimaryDotActive,
            float manaPercent,
            long elapsedSinceLastCastMs,
            long minCooldownMs = 1200)
        {
            return slotSoulrend != -1 &&
                   manaPercent >= 25f &&
                   elapsedSinceLastCastMs >= minCooldownMs &&
                   targetRarity >= Rarity.Rare &&
                   hasPrimaryDotActive;
        }

        public static bool ShouldCastSoulrendOnPack(
            int slotSoulrend,
            Rarity targetRarity,
            bool targetHasDecay,
            int hostileCount,
            float manaPercent,
            long elapsedSinceLastCastMs,
            long minCooldownMs = 1800)
        {
            if (slotSoulrend == -1 || !targetHasDecay || manaPercent < 30f || elapsedSinceLastCastMs < minCooldownMs)
                return false;
            if (targetRarity == Rarity.Magic)
                return true;
            return targetRarity == Rarity.Normal && hostileCount >= 3;
        }

        public static bool ShouldSkipSoloBossContagion(
            int hostileCount,
            Rarity targetRarity,
            bool bossHasEdAura,
            bool bossHasContagionAura,
            float manaPercent)
        {
            if (hostileCount != 1 || targetRarity != Rarity.Unique)
                return false;
            // Keep Contagion up on solo Unique bosses so Dark Effigy fires extra projectiles and Chaotic Freeze builds up;
            // only skip if Contagion is already active on the boss or Mana is critically low while ED is already ticking.
            return bossHasContagionAura || (bossHasEdAura && manaPercent < 25f);
        }

        public static bool ShouldSkipContagionForDotAndDash(bool enabled, bool hasRareOrBoss, int hostileCount)
        {
            // Keep Contagion-first even on small packs so ED always spreads to newly pulled mobs;
            // Dot-and-Dash saves casts by suppressing extra ED (8e) and Profane Ritual (8e2) on pure trash.
            return false;
        }

        public static bool ShouldSuppressExtraEdForDotAndDash(
            bool enabled,
            bool hasRareOrBoss,
            int hostileCount,
            bool packHasContagion,
            bool packHasEssenceDrain)
        {
            return enabled && !hasRareOrBoss && hostileCount >= 3 && packHasContagion && packHasEssenceDrain;
        }

        public static bool ShouldSkipProfaneRitualForDotAndDash(bool enabled, bool hasRareOrBoss)
        {
            return enabled && !hasRareOrBoss;
        }

        public static bool ShouldRushSmallTrashPack(
            bool enabled,
            bool isEndgameMap,
            bool isActiveRitualOrSealedGate,
            bool hasRareOrBoss,
            int hostileCount,
            float closestDist,
            bool lowHpOrEs)
        {
            if (!enabled || !isEndgameMap || isActiveRitualOrSealedGate || hasRareOrBoss || lowHpOrEs)
                return false;
            return hostileCount > 0 && hostileCount <= 5 && closestDist > 14f;
        }

        public static bool HasProximalIntangibility(Monster m)
        {
            if (m == null)
                return false;
            return HasMonsterAura(m, "proximal_intangibility_visuals", "proximal_intangibility", "proximal", "proximity") ||
                   HasMonsterAffix(m, "proximal_intangibility", "proximal", "proximity");
        }

        public static Vector2i ComputeProximalIntangibilityPosition(
            Vector2i myPos,
            Vector2i targetPos,
            float minDist,
            float maxDist,
            int orbitDirection = 1)
        {
            float dx = myPos.X - targetPos.X;
            float dy = myPos.Y - targetPos.Y;
            float curDist = (float)Math.Sqrt(dx * dx + dy * dy);
            float desiredRadius = (minDist + maxDist) * 0.5f;

            if (curDist < 0.1f)
                return new Vector2i(targetPos.X + (int)Math.Round(desiredRadius), targetPos.Y);

            double curAngle = Math.Atan2(dy, dx);
            double angleStep = curDist > maxDist ? 0.0 : (orbitDirection >= 0 ? 1 : -1) * (Math.PI / 4.0);
            double nextAngle = curAngle + angleStep;

            return new Vector2i(
                targetPos.X + (int)Math.Round(Math.Cos(nextAngle) * desiredRadius),
                targetPos.Y + (int)Math.Round(Math.Sin(nextAngle) * desiredRadius));
        }

        private bool TryGetProximalIntangibilityMoveSpot(
            Vector2i myPos,
            Vector2i targetPos,
            float minDist,
            float maxDist,
            out Vector2i moveSpot)
        {
            moveSpot = Vector2i.Zero;
            for (int tryDir = 0; tryDir < 2; tryDir++)
            {
                int dir = tryDir == 0 ? _bossOrbitDirection : -_bossOrbitDirection;
                Vector2i candidate = ComputeProximalIntangibilityPosition(myPos, targetPos, minDist, maxDist, dir);
                Vector2i walkable = ExilePather.FastWalkablePositionFor(candidate, 8, true);
                if (walkable != Vector2i.Zero)
                {
                    float dTarget = walkable.Distance(targetPos);
                    if (dTarget >= minDist - 1.0f &&
                        dTarget <= maxDist + 1.0f &&
                        ExilePather.PathExistsBetween(myPos, walkable) &&
                        IsSafeFromClosedBlockages(myPos, walkable) &&
                        !IsPositionInGroundHazard(walkable))
                    {
                        _bossOrbitDirection = dir;
                        moveSpot = walkable;
                        return true;
                    }
                }
            }

            if (myPos.Distance(targetPos) > maxDist)
            {
                Vector2i inward = ComputeProximalIntangibilityPosition(myPos, targetPos, minDist, maxDist, 1);
                Vector2i walkableInward = ExilePather.FastWalkablePositionFor(inward, 10, true);
                if (walkableInward != Vector2i.Zero &&
                    walkableInward.Distance(targetPos) <= maxDist + 1.0f &&
                    ExilePather.PathExistsBetween(myPos, walkableInward))
                {
                    moveSpot = walkableInward;
                    return true;
                }
            }

            return false;
        }

        private static async Task<bool> TryBlinkOrDodgeAsync(Vector2i destination)
        {
            if (!IsInputSafe() || destination == Vector2i.Zero)
                return false;

            int slotBlink = FindUsableSkillSlot("Blink");
            if (slotBlink != -1 && await CastSkillAt(slotBlink, destination, true))
            {
                await Coroutine.Sleep(160);
                return true;
            }

            LokiPoe.ProcessHookManager.ClearAllKeyStates();
            MouseManager.SetMousePos("ForbiddenRitesRoutine.EsDodge", destination, false);
            LokiPoe.Input.SimulateKeyEvent(Keys.Space, true, false, true);
            await Coroutine.Sleep(200);
            if (!IsInputSafe())
                return false;
            PlayerMoverManager.Current?.MoveTowards(destination);
            await Coroutine.Sleep(60);
            return true;
        }


        public static bool IsPositionInGroundHazard(Vector2i pos)
        {
            if (pos == Vector2i.Zero)
                return false;
            _frameSnapshot.EnsureGroundHazardsFresh(StandaloneGroundEffectSubstrings, ThreatSenseExplosionSubstrings);
            return _frameSnapshot.IsPositionInGroundHazard(pos);
        }

        public delegate bool HazardSpotFinder(Vector2i myPos, Vector2i threatPos, int distance, out Vector2i spot);

        public static bool TryResolveHazardEscapeWithWallFallback(
            Vector2i myPos,
            Vector2i hazardPos,
            int kiteDistance,
            int wiggleDistance,
            bool isUrgentHazard,
            HazardSpotFinder tryKite,
            HazardSpotFinder tryWiggle,
            out Vector2i safeSpot,
            out bool urgentExplosion)
        {
            safeSpot = Vector2i.Zero;
            urgentExplosion = false;

            if (tryKite != null && tryKite(myPos, hazardPos, kiteDistance, out safeSpot) && safeSpot != Vector2i.Zero)
            {
                urgentExplosion = isUrgentHazard;
                return true;
            }

            if (tryWiggle != null)
            {
                if (tryWiggle(myPos, hazardPos, wiggleDistance, out safeSpot) && safeSpot != Vector2i.Zero)
                {
                    urgentExplosion = isUrgentHazard;
                    return true;
                }

                int tighterWiggle = Math.Min(12, wiggleDistance);
                if (tighterWiggle < wiggleDistance &&
                    tryWiggle(myPos, hazardPos, tighterWiggle, out safeSpot) &&
                    safeSpot != Vector2i.Zero)
                {
                    urgentExplosion = isUrgentHazard;
                    return true;
                }
            }

            return false;
        }

        public static bool TryEvaluateSectionAHazardEscape(
            Vector2i myPos,
            Vector2i hazardPos,
            float distance,
            string metadata,
            string name,
            bool isMonster,
            float explosionCheckRadius,
            float urgentExplosionRadius,
            float groundDotRadius,
            HazardSpotFinder tryKite,
            HazardSpotFinder tryWiggle,
            out Vector2i safeSpot,
            out bool urgentExplosion)
        {
            safeSpot = Vector2i.Zero;
            urgentExplosion = false;

            string meta = metadata ?? string.Empty;
            string objName = name ?? string.Empty;
            if (string.IsNullOrEmpty(meta) && string.IsNullOrEmpty(objName))
                return false;

            if (distance <= explosionCheckRadius)
            {
                for (int i = 0; i < ThreatSenseExplosionSubstrings.Length; i++)
                {
                    string token = ThreatSenseExplosionSubstrings[i];
                    if (meta.Contains(token, StringComparison.OrdinalIgnoreCase) ||
                        objName.Contains(token, StringComparison.OrdinalIgnoreCase))
                    {
                        bool isUrgentHazard = distance <= urgentExplosionRadius;
                        if (TryResolveHazardEscapeWithWallFallback(
                                myPos,
                                hazardPos,
                                24,
                                20,
                                isUrgentHazard,
                                tryKite,
                                tryWiggle,
                                out safeSpot,
                                out urgentExplosion))
                        {
                            return true;
                        }
                        break;
                    }
                }
            }

            if (!isMonster && distance <= groundDotRadius)
            {
                for (int i = 0; i < StandaloneGroundEffectSubstrings.Length; i++)
                {
                    if (meta.Contains(StandaloneGroundEffectSubstrings[i], StringComparison.OrdinalIgnoreCase))
                    {
                        if (TryResolveHazardEscapeWithWallFallback(
                                myPos,
                                hazardPos,
                                20,
                                18,
                                false,
                                tryKite,
                                tryWiggle,
                                out safeSpot,
                                out _))
                        {
                            return true;
                        }
                        break;
                    }
                }
            }

            return false;
        }

        public static bool TryEvaluateSectionBDeployedEffectEscape(
            Vector2i myPos,
            Vector2i effectCenter,
            float radius,
            bool isActive,
            HazardSpotFinder tryKite,
            HazardSpotFinder tryWiggle,
            out Vector2i safeSpot,
            out bool urgentExplosion)
        {
            safeSpot = Vector2i.Zero;
            urgentExplosion = false;

            if (!isActive || radius <= 0f || radius > 80f)
                return false;

            float safeRadius = radius + 7f;
            float distToCenter = myPos.Distance(effectCenter);
            if (distToCenter > safeRadius)
                return false;

            bool isUrgentDeployed = distToCenter <= Math.Max(16f, radius * 0.65f);
            int kiteDist = (int)Math.Ceiling(safeRadius + 8f);
            int wiggleDist = Math.Clamp((int)Math.Ceiling(safeRadius + 4f), 12, 24);
            return TryResolveHazardEscapeWithWallFallback(
                myPos,
                effectCenter,
                kiteDist,
                wiggleDist,
                isUrgentDeployed,
                tryKite,
                tryWiggle,
                out safeSpot,
                out urgentExplosion);
        }

        public static bool TryFindGroundHazardEscape(Vector2i myPos, out Vector2i safeSpot, out bool urgentExplosion)
        {
            safeSpot = Vector2i.Zero;
            urgentExplosion = false;
            var objects = LokiPoe.ObjectManager.Objects;
            if (objects == null)
                return false;

            // Instant escape if standing inside a lethal River Hag Drowning Orb (tangle_drowning / drowning aura)
            try
            {
                bool hasDrowningDebuff = LokiPoe.Me?.Auras != null && LokiPoe.Me.Auras.Any(a =>
                    a != null &&
                    ((a.InternalName != null && a.InternalName.Contains("drown", StringComparison.OrdinalIgnoreCase)) ||
                     (a.Name != null && a.Name.Contains("drown", StringComparison.OrdinalIgnoreCase))));
                if (hasDrowningDebuff)
                {
                    var threatSource = objects
                        .Where(o => o != null && o.IsValid && o != LokiPoe.Me && o.Distance <= 35f &&
                                    ((o.Metadata != null && (o.Metadata.Contains("Drown", StringComparison.OrdinalIgnoreCase) ||
                                                             o.Metadata.Contains("Water", StringComparison.OrdinalIgnoreCase) ||
                                                             o.Metadata.Contains("Hag", StringComparison.OrdinalIgnoreCase))) ||
                                     (o is Monster m && m.IsAliveHostile)))
                        .OrderBy(o => o.Distance)
                        .FirstOrDefault();
                    Vector2i awayFrom = threatSource != null ? threatSource.Position : myPos + new Vector2i(10, 0);
                    if (TryResolveHazardEscapeWithWallFallback(
                            myPos,
                            awayFrom,
                            32,
                            20,
                            true,
                            (Vector2i p, Vector2i t, int d, out Vector2i s) => TryGetKitePosition(p, t, d, out s),
                            (Vector2i p, Vector2i t, int d, out Vector2i s) => TryGetWigglePosition(p, t, d, out s),
                            out safeSpot,
                            out urgentExplosion))
                    {
                        return true;
                    }
                }
            }
            catch { }

            Vector2i nearestHostilePos = Vector2i.Zero;
            float nearestHostileDist = float.MaxValue;
            Vector2i nearestElitePos = Vector2i.Zero;
            float nearestEliteDist = float.MaxValue;
            Vector2i closeGenericEffectPos = Vector2i.Zero;
            float closeGenericEffectDist = float.MaxValue;

            foreach (NetworkObject obj in objects)
            {
                if (obj == null || !obj.IsValid || obj == LokiPoe.Me)
                    continue;
                if (obj is Player)
                    continue;
                if (obj is Monster friendlyMon && (friendlyMon.IsFriendly || friendlyMon.Reaction == Reaction.Friendly))
                    continue;
                bool isUniqueObj = obj is Monster uMon && uMon.Rarity == Rarity.Unique;
                if (obj.Distance > (isUniqueObj ? 95f : 45f))
                    continue;

                // Never treat living hostile monsters (especially Unique bosses!) as ThreatSense entity-path hazards (Section A),
                // but DO still inspect their ActorComponent.TryGetDeployedEffects (Section B) for boss slam/AoE ground telegraphs!
                bool skipEntityPathCheck = false;
                if (obj is Monster mon)
                {
                    if (mon.IsAliveHostile && mon.Distance < nearestHostileDist)
                    {
                        nearestHostileDist = mon.Distance;
                        nearestHostilePos = mon.Position;
                    }
                    if (mon.IsAliveHostile && mon.Rarity >= Rarity.Rare && mon.Distance <= 95f)
                    {
                        if (mon.Distance < nearestEliteDist)
                        {
                            nearestEliteDist = mon.Distance;
                            nearestElitePos = mon.Position;
                        }
                    }

                    if (mon.Rarity == Rarity.Unique)
                    {
                        skipEntityPathCheck = true;
                    }
                    else if (!mon.IsAliveHostile)
                    {
                        // Never treat dead monster corpses (e.g. Drowned Crawler) as ThreatSense hazards
                        continue;
                    }
                    else if ((mon.Metadata == null || (!mon.Metadata.Contains("Volatile", StringComparison.OrdinalIgnoreCase) &&
                                                       !mon.Metadata.Contains("Crystal", StringComparison.OrdinalIgnoreCase) &&
                                                       !mon.Metadata.Contains("Bearer", StringComparison.OrdinalIgnoreCase) &&
                                                       !mon.Metadata.Contains("FungalBurstDaemon", StringComparison.OrdinalIgnoreCase) &&
                                                       !mon.Metadata.Contains("ObsidianStorm", StringComparison.OrdinalIgnoreCase) &&
                                                       !mon.Metadata.Contains("OrbitTornado", StringComparison.OrdinalIgnoreCase))) &&
                             (mon.Name == null || !mon.Name.Contains("Volatile", StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }
                }

                // A. Check ThreatSense ground explosion / volatile entity paths & standalone ground DoT effects
                string meta = obj.Metadata ?? string.Empty;
                string objName = obj.Name ?? string.Empty;
                if (obj is Effect && obj.Distance <= 10f && obj.Distance < closeGenericEffectDist)
                {
                    closeGenericEffectDist = obj.Distance;
                    closeGenericEffectPos = obj.Position;
                }
                if (!skipEntityPathCheck && (!string.IsNullOrEmpty(meta) || !string.IsNullOrEmpty(objName)))
                {
                    float explosionCheckDist = 22f + (float)(LokiPoe.Random.NextDouble() * 5.0 - 2.5);
                    float urgentExplosionDist = 16f + (float)(LokiPoe.Random.NextDouble() * 5.0 - 2.5);
                    float groundDotDist = 14f + (float)(LokiPoe.Random.NextDouble() * 5.0 - 2.5);
                    if (TryEvaluateSectionAHazardEscape(
                            myPos,
                            obj.Position,
                            obj.Distance,
                            meta,
                            objName,
                            obj is Monster,
                            explosionCheckDist,
                            urgentExplosionDist,
                            groundDotDist,
                            (Vector2i p, Vector2i t, int d, out Vector2i s) => TryGetKitePosition(p, t, d, out s),
                            (Vector2i p, Vector2i t, int d, out Vector2i s) => TryGetWigglePosition(p, t, d, out s),
                            out safeSpot,
                            out urgentExplosion))
                    {
                        return true;
                    }
                }

                // B. Check ActorComponent deployed ground effects
                try
                {
                    var actor = obj.Components?.ActorComponent;
                    if (actor == null || !actor.TryGetDeployedEffects(out var effects) || effects == null)
                        continue;

                    foreach (var fx in effects)
                    {
                        if (fx == null)
                            continue;
                        var geom = fx.Geometry;
                        if (geom == null)
                            continue;
                        float radius = geom.Radius ?? geom.BaseRadius ?? 0f;
                        if (TryEvaluateSectionBDeployedEffectEscape(
                                myPos,
                                fx.Destination,
                                radius,
                                geom.IsActive,
                                (Vector2i p, Vector2i t, int d, out Vector2i s) => TryGetKitePosition(p, t, d, out s),
                                (Vector2i p, Vector2i t, int d, out Vector2i s) => TryGetWigglePosition(p, t, d, out s),
                                out safeSpot,
                                out urgentExplosion))
                        {
                            return true;
                        }
                    }
                }
                catch
                {
                    // Guard against transient native pointer invalidation on deployed ground effects
                }
            }

            // C. Active ground-degen aura fallback: if we are currently taking ground DoT damage, step off the patch
            var auras = LokiPoe.Me?.Auras;
            if (auras != null)
            {
                foreach (var aura in auras)
                {
                    if (aura == null)
                        continue;
                    string intName = aura.InternalName ?? string.Empty;
                    bool isGroundOrBeamHazard = LichDecayRoutineConfig.Current.IsBeamHazardAura(intName);
                    if (!isGroundOrBeamHazard)
                    {
                        for (int i = 0; i < GroundDegenAuraSubstrings.Length; i++)
                        {
                            if (intName.Contains(GroundDegenAuraSubstrings[i], StringComparison.OrdinalIgnoreCase))
                            {
                                isGroundOrBeamHazard = true;
                                break;
                            }
                        }
                    }

                    if (isGroundOrBeamHazard)
                    {
                        Vector2i threatAnchor = nearestHostilePos != Vector2i.Zero ? nearestHostilePos : myPos;
                        if (TryGetKitePosition(myPos, threatAnchor, 20, out safeSpot) ||
                            TryGetWigglePosition(myPos, threatAnchor, 20, out safeSpot))
                            return true;
                    }
                }
            }

            // D. Boss / Rare unnamed ground-telegraph Effect guard (e.g. falling pillars, slams using generic Metadata/Effects/Effect <= 10f):
            // Never trigger urgent dodge rolls solely from generic Effects (e.g. Sigil of Power, Asala's Sandstorm shield, Contagion)
            // just because a Unique boss is in range, and never pull the player out of Asala's Sandstorm shield.
            if (nearestElitePos != Vector2i.Zero && closeGenericEffectPos != Vector2i.Zero &&
                !TryGetAsalaSandstormShieldAnchor(myPos, out _))
            {
                bool lowPoolsForGenericEffect = LokiPoe.Me.HealthPercent < 65f ||
                    (LokiPoe.Me.EnergyShieldMax > 0 && LokiPoe.Me.EnergyShieldPercent < 30f);
                if (lowPoolsForGenericEffect && closeGenericEffectDist <= 5f)
                {
                    Vector2i anchor = closeGenericEffectPos == myPos ? nearestElitePos : closeGenericEffectPos;
                    if (TryGetKitePosition(myPos, anchor, 22, out safeSpot) ||
                        TryGetWigglePosition(myPos, anchor, 20, out safeSpot))
                    {
                        urgentExplosion = true;
                        return true;
                    }
                }
            }

            return false;
        }

    }
}
