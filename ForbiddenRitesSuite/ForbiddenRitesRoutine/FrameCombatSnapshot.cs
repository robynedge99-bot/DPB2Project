using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using DreamPoeBot.Common;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.Objects;
using DreamPoeBot.Loki.RemoteMemoryObjects;

namespace ForbiddenRitesSuite.Routine
{
    public readonly struct SkillSlotSnapshot
    {
        public readonly int Slot;
        public readonly bool CanUse;
        public readonly string Name;
        public readonly string InternalName;
        public readonly int WeaponSet;

        public SkillSlotSnapshot(int slot, bool canUse, string name, string internalName, int weaponSet)
        {
            Slot = slot;
            CanUse = canUse;
            Name = name ?? string.Empty;
            InternalName = internalName ?? string.Empty;
            WeaponSet = weaponSet;
        }
    }

    public readonly struct ClosedBlockageBounds
    {
        public readonly int MinX;
        public readonly int MinY;
        public readonly int MaxX;
        public readonly int MaxY;

        public ClosedBlockageBounds(int minX, int minY, int maxX, int maxY)
        {
            MinX = minX;
            MinY = minY;
            MaxX = maxX;
            MaxY = maxY;
        }
    }

    public readonly struct GroundHazardPoint
    {
        public readonly Vector2i Position;
        public readonly float Radius;

        public GroundHazardPoint(Vector2i position, float radius)
        {
            Position = position;
            Radius = radius;
        }
    }

    /// <summary>
    /// Per-tick cached snapshot of SkillBarHud slots, closed TriggerableBlockage AABBs,
    /// and active ground hazard positions. Eliminates redundant O(candidates * objects)
    /// remote IPC scans during combat target scoring and kiting.
    /// </summary>
    public sealed class FrameCombatSnapshot
    {
        private const long SlotCacheTtlMs = 25;
        private const long GeometryCacheTtlMs = 60;
        private const long SkillsFallbackCacheTtlMs = 500;

        private static readonly Stopwatch Clock = Stopwatch.StartNew();

        private uint _areaHash;
        private long _slotsCapturedMs = -1000;
        private long _hazardsCapturedMs = -1000;
        private long _blockagesCapturedMs = -1000;
        private long _skillsFallbackCapturedMs = -1000;

        public readonly SkillSlotSnapshot[] Slots = new SkillSlotSnapshot[14]; // 1..13
        public readonly List<GroundHazardPoint> GroundHazards = new List<GroundHazardPoint>(32);
        public readonly List<ClosedBlockageBounds> ClosedBlockages = new List<ClosedBlockageBounds>(16);
        public readonly List<SkillSlotSnapshot> SkillsFallback = new List<SkillSlotSnapshot>(24);

        public void Invalidate()
        {
            _areaHash = 0;
            _slotsCapturedMs = -1000;
            _hazardsCapturedMs = -1000;
            _blockagesCapturedMs = -1000;
            _skillsFallbackCapturedMs = -1000;
            GroundHazards.Clear();
            ClosedBlockages.Clear();
            SkillsFallback.Clear();
            Array.Clear(Slots, 0, Slots.Length);
        }

        public void BeginTick(uint areaHash)
        {
            if (areaHash != _areaHash)
            {
                Invalidate();
                _areaHash = areaHash;
            }
        }

        public void EnsureSlotsFresh()
        {
            long now = Clock.ElapsedMilliseconds;
            if (now - _slotsCapturedMs < SlotCacheTtlMs)
                return;
            _slotsCapturedMs = now;

            for (int slot = 1; slot <= 13; slot++)
            {
                try
                {
                    Skill s = LokiPoe.InGameState.SkillBarHud.Slot(slot);
                    if (s == null || !s.CanUse())
                    {
                        Slots[slot] = default;
                        continue;
                    }
                    int ws = 1;
                    try { ws = s.WeaponSet; } catch { }
                    Slots[slot] = new SkillSlotSnapshot(slot, true, s.Name, s.InternalName, ws);
                }
                catch (InvalidDataException)
                {
                    Slots[slot] = default;
                }
                catch
                {
                    Slots[slot] = default;
                }
            }
        }

        public int FindUsableSlot(params string[] skillNames)
        {
            if (skillNames == null || skillNames.Length == 0)
                return -1;

            EnsureSlotsFresh();

            foreach (string wanted in skillNames)
            {
                if (string.IsNullOrEmpty(wanted))
                    continue;
                for (int slot = 1; slot <= 13; slot++)
                {
                    ref readonly var snap = ref Slots[slot];
                    if (!snap.CanUse)
                        continue;
                    if (snap.Name.Contains(wanted, StringComparison.OrdinalIgnoreCase) ||
                        snap.InternalName.Contains(wanted, StringComparison.OrdinalIgnoreCase))
                        return slot;
                }
            }

            // Fallback: refresh SkillBarHud.Skills at most once per 500ms instead of 15x per tick
            long now = Clock.ElapsedMilliseconds;
            if (now - _skillsFallbackCapturedMs >= SkillsFallbackCacheTtlMs)
            {
                _skillsFallbackCapturedMs = now;
                SkillsFallback.Clear();
                try
                {
                    var skills = LokiPoe.InGameState.SkillBarHud.Skills;
                    if (skills != null)
                    {
                        foreach (var sk in skills)
                        {
                            try
                            {
                                if (sk == null || !sk.CanUse())
                                    continue;
                                int candidateSlot = (sk.Slot > 0 && sk.Slot <= 13)
                                    ? sk.Slot
                                    : 0;
                                if (candidateSlot == 0 && sk.Slots != null)
                                {
                                    foreach (int sl in sk.Slots)
                                    {
                                        if (sl > 0 && sl <= 13) { candidateSlot = sl; break; }
                                    }
                                }
                                if (candidateSlot > 0 && candidateSlot <= 13)
                                {
                                    SkillsFallback.Add(new SkillSlotSnapshot(candidateSlot, true, sk.Name, sk.InternalName, 1));
                                }
                            }
                            catch (InvalidDataException) { }
                        }
                    }
                }
                catch (InvalidDataException) { }
            }

            foreach (string wanted in skillNames)
            {
                if (string.IsNullOrEmpty(wanted))
                    continue;
                for (int i = 0; i < SkillsFallback.Count; i++)
                {
                    var sk = SkillsFallback[i];
                    if (!sk.CanUse)
                        continue;
                    if (sk.Name.Contains(wanted, StringComparison.OrdinalIgnoreCase) ||
                        sk.InternalName.Contains(wanted, StringComparison.OrdinalIgnoreCase))
                    {
                        ref readonly var barSnap = ref Slots[sk.Slot];
                        if (barSnap.CanUse &&
                            (barSnap.Name.Contains(wanted, StringComparison.OrdinalIgnoreCase) ||
                             barSnap.InternalName.Contains(wanted, StringComparison.OrdinalIgnoreCase)))
                        {
                            return sk.Slot;
                        }
                    }
                }
            }

            return -1;
        }

        public void EnsureClosedBlockagesFresh(HashSet<int> ignoredDoorIds = null)
        {
            long now = Clock.ElapsedMilliseconds;
            if (now - _blockagesCapturedMs < GeometryCacheTtlMs)
                return;
            _blockagesCapturedMs = now;
            ClosedBlockages.Clear();

            try
            {
                foreach (var b in LokiPoe.ObjectManager.GetObjectsByType<TriggerableBlockage>())
                {
                    if (b == null || !b.IsValid || b.IsOpened)
                        continue;
                    if (ignoredDoorIds != null && ignoredDoorIds.Contains(b.Id))
                        continue;
                    if (b.BoundsMax.X <= b.BoundsMin.X || b.BoundsMax.Y <= b.BoundsMin.Y)
                        continue;
                    ClosedBlockages.Add(new ClosedBlockageBounds(b.BoundsMin.X, b.BoundsMin.Y, b.BoundsMax.X, b.BoundsMax.Y));
                }
            }
            catch { }
        }

        public void EnsureGroundHazardsFresh(string[] groundSubstrings, string[] explosionSubstrings)
        {
            long now = Clock.ElapsedMilliseconds;
            if (now - _hazardsCapturedMs < GeometryCacheTtlMs)
                return;
            _hazardsCapturedMs = now;
            GroundHazards.Clear();

            try
            {
                var objects = LokiPoe.ObjectManager.Objects;
                if (objects == null)
                    return;
                var me = LokiPoe.Me;
                foreach (NetworkObject obj in objects)
                {
                    if (obj == null || !obj.IsValid || obj == me || obj is Monster)
                        continue;
                    string meta = obj.Metadata ?? string.Empty;
                    if (string.IsNullOrEmpty(meta))
                        continue;

                    bool matched = false;
                    for (int i = 0; i < groundSubstrings.Length; i++)
                    {
                        if (meta.Contains(groundSubstrings[i], StringComparison.OrdinalIgnoreCase))
                        {
                            GroundHazards.Add(new GroundHazardPoint(obj.Position, 18.5f));
                            matched = true;
                            break;
                        }
                    }
                    if (matched)
                        continue;

                    for (int i = 0; i < explosionSubstrings.Length; i++)
                    {
                        if (meta.Contains(explosionSubstrings[i], StringComparison.OrdinalIgnoreCase))
                        {
                            GroundHazards.Add(new GroundHazardPoint(obj.Position, 20.5f));
                            break;
                        }
                    }
                }
            }
            catch { }
        }

        public bool IsPositionInGroundHazard(Vector2i pos)
        {
            for (int i = 0; i < GroundHazards.Count; i++)
            {
                var hz = GroundHazards[i];
                if (pos.Distance(hz.Position) <= hz.Radius)
                    return true;
            }
            return false;
        }

        public bool IsSegmentClearOfBlockages(Vector2i from, Vector2i to)
        {
            for (int i = 0; i < ClosedBlockages.Count; i++)
            {
                var b = ClosedBlockages[i];
                if (SegmentIntersectsAabb(from.X, from.Y, to.X, to.Y, b.MinX - 2, b.MinY - 2, b.MaxX + 2, b.MaxY + 2))
                    return false;
            }
            return true;
        }

        public static bool SegmentIntersectsAabb(float x1, float y1, float x2, float y2, float minX, float minY, float maxX, float maxY)
        {
            float dx = x2 - x1;
            float dy = y2 - y1;
            float t0 = 0f;
            float t1 = 1f;

            if (!Clip(-dx, x1 - minX, ref t0, ref t1)) return false;
            if (!Clip(dx, maxX - x1, ref t0, ref t1)) return false;
            if (!Clip(-dy, y1 - minY, ref t0, ref t1)) return false;
            if (!Clip(dy, maxY - y1, ref t0, ref t1)) return false;
            return t1 >= t0;
        }

        private static bool Clip(float p, float q, ref float t0, ref float t1)
        {
            if (Math.Abs(p) < 1e-6f)
                return q >= 0f;
            float r = q / p;
            if (p < 0f)
            {
                if (r > t1) return false;
                if (r > t0) t0 = r;
            }
            else
            {
                if (r < t0) return false;
                if (r < t1) t1 = r;
            }
            return true;
        }
    }
}
