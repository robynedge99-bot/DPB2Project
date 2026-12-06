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
    public sealed class ExpeditionRuneshapeTask : ITask
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();
        private readonly Stopwatch _throttleSw = Stopwatch.StartNew();
        private static readonly Dictionary<int, int> _remnantAttempts = new Dictionary<int, int>();
        private static readonly Dictionary<int, int> _remnantCombineAttempts = new Dictionary<int, int>();
        private static readonly Dictionary<int, int> _remnantLastStage = new Dictionary<int, int>();
        private static readonly HashSet<int> _completedOrBlacklistedRemnantIds = new HashSet<int>();
        private static readonly HashSet<int> _remnantShatterClickedIds = new HashSet<int>();
        private static readonly HashSet<int> _rerolledRemnantIds = new HashSet<int>();
        private static int _remnantCloseNoUiId;
        private static readonly Stopwatch _remnantCloseNoUiSw = new Stopwatch();
        private static readonly Dictionary<int, int> _classicEncounterFailCounts = new Dictionary<int, int>();
        private static readonly HashSet<int> _completedOrFailedClassicEncounters = new HashSet<int>();
        private static readonly HashSet<int> _failedZeroPlacedClassicEncounters = new HashSet<int>();
        private static readonly Dictionary<int, Vector2i> _armedClassicEncounters = new Dictionary<int, Vector2i>();
        private static readonly List<Vector2i> _failedZeroPlacedClassicPositions = new List<Vector2i>();
        private static readonly List<Vector2i> _detonatedClassicEncounterCenters = new List<Vector2i>();
        private static readonly List<Vector2i> _blacklistedRemnantPositions = new List<Vector2i>();
        private static readonly List<Vector2i> _classicForbiddenPositions = new List<Vector2i>();
        private static Vector2i _lastDetonatorPos = Vector2i.Zero;
        private static uint _lastDetonatorHash;
        private static readonly Stopwatch _classicDetonationWaveSw = new Stopwatch();
        private static readonly Stopwatch _classicPlacementThrottleSw = Stopwatch.StartNew();
        private static readonly Stopwatch _classicLockLogSw = new Stopwatch();
        private static readonly Stopwatch _classicApproachWaitSw = new Stopwatch();
        private static Vector2i _classicApproachWaitTarget = Vector2i.Zero;
        private static int _classicDetonatorInteractTries;
        private static int _orphanRuneshapeUiAttempts;
        private static uint _lastAreaHash;
        private int _attempts;

        public const float RuneshapeExpeditionGateRadius = 250f;
        public const float ClassicWaveHostileClearRadius = 150f;
        public const long ClassicWaveMinSettleMs = 8000;
        public const long ClassicWaveMaxTimeoutMs = 35000;
        public const long ClassicWaveEmergingHostileWindowMs = 14000;

        public readonly struct ClassicEncounterGateInfo
        {
            public ClassicEncounterGateInfo(
                int index,
                Vector2i detonatorPos,
                Vector2i chainStartPos,
                bool canPlaceExplosives,
                int placedExplosivesCount,
                bool isMarkedCompletedOrFailed,
                bool isFailedZeroPlaced)
            {
                Index = index;
                DetonatorPos = detonatorPos;
                ChainStartPos = chainStartPos;
                CanPlaceExplosives = canPlaceExplosives;
                PlacedExplosivesCount = placedExplosivesCount;
                IsMarkedCompletedOrFailed = isMarkedCompletedOrFailed;
                IsFailedZeroPlaced = isFailedZeroPlaced;
            }

            public int Index { get; }
            public Vector2i DetonatorPos { get; }
            public Vector2i ChainStartPos { get; }
            public bool CanPlaceExplosives { get; }
            public int PlacedExplosivesCount { get; }
            public bool IsMarkedCompletedOrFailed { get; }
            public bool IsFailedZeroPlaced { get; }
        }

        public readonly struct DetonatorObjectGateInfo
        {
            public DetonatorObjectGateInfo(Vector2i position, bool isTargetableAndUnactivated)
            {
                Position = position;
                IsTargetableAndUnactivated = isTargetableAndUnactivated;
            }

            public Vector2i Position { get; }
            public bool IsTargetableAndUnactivated { get; }
        }

        /// <summary>
        /// Priority 1: Build-Bricking Expedition Immunity & Downside Blacklist (bnc-anonymous/AutoExpedition MustAvoidMods.cs).
        /// Witch Chaos DoT + Physical Bone spells + Despair curse cannot kill monsters with Chaos Immunity, Curse Immunity, or 4s Life Regen.
        /// </summary>
        public static readonly string[] MustAvoidExpeditionMods =
        {
            "ExpeditionRelicDownsideImmuneChaosDamage",
            "ExpeditionRelicDownsideImmunePhysicalDamage",
            "ExpeditionRelicDownsideImmuneToCurses",
            "ExpeditionRelicDownsideGrantNoFlaskCharges",
            "ExpeditionRelicDownsideRegenerateLifeEveryFourSeconds",
            "Immune to Chaos Damage",
            "Immune to Physical Damage",
            "Immune to Curses",
            "Monsters are Immune to Chaos",
            "Monsters are Immune to Physical",
            "Monsters are Immune to Curses",
            "Monsters Grant No Flask Charges",
            "Regenerate 30% of Life every 4 seconds"
        };

        public static bool IsMustAvoidExpeditionMod(string modOrInfoText)
        {
            if (string.IsNullOrWhiteSpace(modOrInfoText))
                return false;

            foreach (var bad in MustAvoidExpeditionMods)
            {
                if (modOrInfoText.Contains(bad, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        public static bool HasMustAvoidExpeditionDownside(ExpeditionRemnant remnant, out string matchedDownside)
        {
            matchedDownside = string.Empty;
            if (remnant == null) return false;

            try
            {
                var infos = remnant.Infos;
                if (infos != null)
                {
                    foreach (var info in infos)
                    {
                        if (string.IsNullOrWhiteSpace(info)) continue;
                        if (IsMustAvoidExpeditionMod(info))
                        {
                            matchedDownside = info.Trim();
                            return true;
                        }
                    }
                }
            }
            catch { }

            try
            {
                string nameAndMeta = $"{remnant.Name} {remnant.Metadata}";
                if (IsMustAvoidExpeditionMod(nameAndMeta))
                {
                    matchedDownside = nameAndMeta.Trim();
                    return true;
                }
            }
            catch { }

            return false;
        }

        private static int ScoreClassicExpeditionRelic(ExpeditionRemnant rem, string fallbackText)
        {
            string combined = fallbackText ?? string.Empty;
            try
            {
                if (rem?.Infos != null)
                    combined += " " + string.Join(" ", rem.Infos.Where(s => !string.IsNullOrWhiteSpace(s)));
            }
            catch { }

            if (combined.Contains("Logbook", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Quantity of Items", StringComparison.OrdinalIgnoreCase))
                return 360;
            if (combined.Contains("Currency", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Runic Monster", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Additional", StringComparison.OrdinalIgnoreCase))
                return 310;
            if (combined.Contains("Rarity of Items", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Artifact", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Pack Size", StringComparison.OrdinalIgnoreCase))
                return 260;
            return 160;
        }

        private static void CollectClassicExpeditionMarkers(
            out List<(Vector2i Pos, int Weight, string Kind)> targets,
            out List<Vector2i> forbiddenRelicPositions)
        {
            targets = new List<(Vector2i Pos, int Weight, string Kind)>();
            forbiddenRelicPositions = new List<Vector2i>(_classicForbiddenPositions);

            var seenPositions = new HashSet<(int X, int Y)>();
            IEnumerable<NetworkObject> allObjs = Enumerable.Empty<NetworkObject>();
            try
            {
                var live = LokiPoe.ObjectManager.Objects ?? Enumerable.Empty<NetworkObject>();
                var sleeping = LokiPoe.ObjectManager.SleepingObjects ?? Enumerable.Empty<NetworkObject>();
                allObjs = live.Concat(sleeping);
            }
            catch { }

            foreach (var obj in allObjs)
            {
                if (obj == null || !obj.IsValid || obj is Monster || obj is Effect || obj is Player || obj is WorldItem)
                    continue;

                Vector2i pos = obj.Position;
                if (pos == Vector2i.Zero)
                    continue;

                string meta = obj.Metadata ?? string.Empty;
                string name = obj.Name ?? string.Empty;

                if (meta.Contains("Detonator", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Detonator", StringComparison.OrdinalIgnoreCase))
                    continue;

                bool isExpeditionObj =
                    obj is ExpeditionRemnant ||
                    meta.Contains("ExpeditionRelic", StringComparison.OrdinalIgnoreCase) ||
                    meta.Contains("ExpeditionMapChest", StringComparison.OrdinalIgnoreCase) ||
                    meta.Contains("ExpeditionMarker", StringComparison.OrdinalIgnoreCase) ||
                    meta.Contains("elitemarker", StringComparison.OrdinalIgnoreCase) ||
                    meta.Contains("monstermarker", StringComparison.OrdinalIgnoreCase) ||
                    meta.Contains("chestmarker", StringComparison.OrdinalIgnoreCase) ||
                    meta.Contains("ExpeditionSubareaEntrance", StringComparison.OrdinalIgnoreCase) ||
                    meta.Contains("Expedition2BlackKnightEntrance", StringComparison.OrdinalIgnoreCase) ||
                    meta.Contains("Expedition2", StringComparison.OrdinalIgnoreCase) ||
                    meta.Contains("RuneEncounter", StringComparison.OrdinalIgnoreCase);

                if (!isExpeditionObj)
                    continue;

                // Skip already detonated / exploded / completed markers
                bool alreadyDetonated = false;
                try
                {
                    var sm = obj.Components?.StateMachineComponent;
                    if (sm?.StageStates != null)
                    {
                        foreach (var st in sm.StageStates)
                        {
                            if (st == null) continue;
                            if ((st.Name.Equals("expedition_detonated", StringComparison.OrdinalIgnoreCase) ||
                                 st.Name.Equals("exploded", StringComparison.OrdinalIgnoreCase) ||
                                 st.Name.Equals("opened", StringComparison.OrdinalIgnoreCase) ||
                                 st.Name.Equals("completed", StringComparison.OrdinalIgnoreCase)) &&
                                st.Value >= 1)
                            {
                                alreadyDetonated = true;
                                break;
                            }
                        }
                    }
                }
                catch { }
                if (alreadyDetonated)
                    continue;

                if (obj is ExpeditionRemnant rem && HasMustAvoidExpeditionDownside(rem, out _))
                {
                    forbiddenRelicPositions.Add(pos);
                    continue;
                }

                bool isRelic = meta.Contains("ExpeditionRelic", StringComparison.OrdinalIgnoreCase);
                if (isRelic && IsMustAvoidExpeditionMod($"{name} {meta}"))
                {
                    forbiddenRelicPositions.Add(pos);
                    continue;
                }

                if (!seenPositions.Add((pos.X, pos.Y)))
                    continue;

                if (isRelic)
                    targets.Add((pos, ScoreClassicExpeditionRelic(obj as ExpeditionRemnant, $"{name} {meta}"), "Relic"));
                else if (obj is ExpeditionRemnant ||
                         meta.Contains("Expedition2", StringComparison.OrdinalIgnoreCase) ||
                         meta.Contains("RuneEncounter", StringComparison.OrdinalIgnoreCase) ||
                         meta.Contains("ExpeditionSubareaEntrance", StringComparison.OrdinalIgnoreCase) ||
                         meta.Contains("Expedition2BlackKnightEntrance", StringComparison.OrdinalIgnoreCase))
                    targets.Add((pos, 200, "RuneshapeOrBoss"));
                else if (meta.Contains("ExpeditionMapChest", StringComparison.OrdinalIgnoreCase) ||
                         meta.Contains("chestmarker", StringComparison.OrdinalIgnoreCase))
                    targets.Add((pos, 150, "Chest"));
                else
                    targets.Add((pos, 165, "MonsterMarker"));
            }
        }

        /// <summary>
        /// Priority 1: Multi-Charge Explosive Chain Planner using DPB2's native LokiPoe.InstanceInfo.Expedition.TryCreatePlanner.
        /// Scores candidate walkable positions around Remnants early in the chain (since modifiers cascade forward)
        /// and dense Runic Monster / Chest / Runeshape targets later in the chain, while avoiding build-bricking immunities.
        /// </summary>
        public static bool TryPlanNextExplosiveCharge(
            out Vector2i bestPlacementPos,
            out int bestScore,
            LokiPoe.InstanceInfo.Expedition.Encounter encOverride = null)
        {
            bestPlacementPos = Vector2i.Zero;
            bestScore = 0;

            try
            {
                if (!LokiPoe.InstanceInfo.Expedition.TryGetSnapshot(out var snapshot) || snapshot == null)
                    return false;

                var currentEnc = encOverride ?? snapshot.CurrentEncounter;
                if (currentEnc == null)
                    return false;
                if (!currentEnc.CanPlaceExplosives || currentEnc.ExplosivesRemaining <= 0)
                    return false;

                if (snapshot.AreaHash != LokiPoe.LocalData.AreaHash)
                    return false;

                LokiPoe.InstanceInfo.Expedition.TryCreatePlanner(out var planner);
                if (planner != null &&
                    (planner.Snapshot.AreaHash != LokiPoe.LocalData.AreaHash ||
                     planner.Snapshot.CurrentEncounter == null ||
                     planner.Snapshot.CurrentEncounter.Index != currentEnc.Index))
                {
                    planner = null;
                }

                var grid = planner?.Snapshot?.Grid ?? snapshot.Grid;
                int maxChainDist = snapshot.MaxPlacementDistance > 0 ? snapshot.MaxPlacementDistance : 90;

                CollectClassicExpeditionMarkers(out var allTargets, out var forbiddenRelics);
                var placed = currentEnc.PlacedExplosives ?? (IReadOnlyList<Vector2i>)Array.Empty<Vector2i>();
                int placedCount = placed.Count;
                int maxExplosives = Math.Max(1, currentEnc.MaxExplosives);
                bool earlyChain = placedCount < Math.Max(2, maxExplosives / 2);

                var uncoveredTargets = allTargets
                    .Where(t => !placed.Any(p => p.Distance(t.Pos) <= 30f))
                    .ToList();

                var candidatePoints = new List<Vector2i>();
                foreach (var t in uncoveredTargets)
                {
                    candidatePoints.Add(t.Pos);
                    candidatePoints.Add(new Vector2i(t.Pos.X + 12, t.Pos.Y));
                    candidatePoints.Add(new Vector2i(t.Pos.X - 12, t.Pos.Y));
                    candidatePoints.Add(new Vector2i(t.Pos.X, t.Pos.Y + 12));
                    candidatePoints.Add(new Vector2i(t.Pos.X, t.Pos.Y - 12));
                }

                // Always include ring sampling around ChainStartPosition so distant (> MaxPlacementDistance) markers
                // still get valid stepping-stone explosive placements instead of aborting with 0 placed!
                if (currentEnc.ChainStartPosition != Vector2i.Zero)
                {
                    int maxStep = Math.Clamp(maxChainDist - 8, 35, 85);
                    int[] radii = { Math.Min(55, maxStep), Math.Min(75, maxStep), 38 };
                    foreach (int rad in radii)
                    {
                        for (int deg = 0; deg < 360; deg += 45)
                        {
                            double radAngle = deg * Math.PI / 180.0;
                            candidatePoints.Add(new Vector2i(
                                currentEnc.ChainStartPosition.X + (int)(Math.Cos(radAngle) * rad),
                                currentEnc.ChainStartPosition.Y + (int)(Math.Sin(radAngle) * rad)));
                        }
                    }
                }

                foreach (var rawCand in candidatePoints)
                {
                    if (placed.Any(p => p.Distance(rawCand) <= 24f))
                        continue;

                    if (forbiddenRelics.Any(bad => bad.Distance(rawCand) <= 34f))
                        continue;

                    Vector2i evalPos = rawCand;
                    float evalPathLen = rawCand.Distance(currentEnc.ChainStartPosition);

                    if (planner != null)
                    {
                        var eval = planner.EvaluatePosition(rawCand);
                        if (!eval.CanPlace)
                            continue;
                        evalPos = eval.Position;
                        evalPathLen = eval.PathLength;
                    }
                    else
                    {
                        // Fallback when TryCreatePlanner returns false (e.g., TryGetForbiddenAreas unavailable in 0.4.5.106):
                        // validate against Expedition.Grid connectivity, MaxPlacementDistance, and walkable position!
                        if (rawCand.Distance(currentEnc.ChainStartPosition) > maxChainDist - 4)
                            continue;
                        if (grid != null)
                        {
                            if (!grid.TryGetCell(rawCand, out var cell) ||
                                grid.GetConnections(cell.X, cell.Y) == LokiPoe.InstanceInfo.Expedition.Connections.None)
                            {
                                continue;
                            }
                        }
                        Vector2i walkCand = ExilePather.IsWalkable(rawCand)
                            ? rawCand
                            : ExilePather.FastWalkablePositionFor(rawCand, 16, true);
                        if (walkCand == Vector2i.Zero)
                            continue;
                        evalPos = walkCand;
                        if (evalPos.Distance(currentEnc.ChainStartPosition) > maxChainDist - 2)
                            continue;
                    }

                    if (forbiddenRelics.Any(bad => bad.Distance(evalPos) <= 34f))
                        continue;

                    int score = 10;
                    foreach (var t in uncoveredTargets)
                    {
                        if (t.Pos.Distance(evalPos) > 32f)
                            continue;

                        int adjustedWeight = t.Kind == "Relic"
                            ? (earlyChain ? (int)(t.Weight * 1.45) : (int)(t.Weight * 0.55))
                            : (earlyChain ? (int)(t.Weight * 0.7) : (int)(t.Weight * 1.25));
                        score += adjustedWeight;
                    }

                    score -= (int)Math.Min(evalPathLen * 0.35f, 40f);
                    if (uncoveredTargets.Count > 0)
                    {
                        float minUncoveredDist = uncoveredTargets.Min(t => t.Pos.Distance(evalPos));
                        score += (int)Math.Max(0, 25f - minUncoveredDist * 0.1f);
                    }

                    // Hypothetical 2-hop chain look-ahead (EvaluatePosition(chainStart, candidate, plannedExplosives))
                    // so greedy early placements don't dead-end the remaining explosive chain.
                    if (planner != null && currentEnc.ExplosivesRemaining > 1)
                    {
                        var nextTargets = uncoveredTargets
                            .Where(t => t.Pos.Distance(evalPos) > 32f && t.Pos.Distance(evalPos) <= maxChainDist + 10)
                            .OrderByDescending(t => t.Weight)
                            .Take(3)
                            .ToList();

                        if (nextTargets.Count > 0)
                        {
                            var hypotheticalPlanned = new[] { evalPos };
                            bool hasValidNextHop = false;
                            foreach (var nt in nextTargets)
                            {
                                var nextEval = planner.EvaluatePosition(evalPos, nt.Pos, hypotheticalPlanned);
                                if (nextEval.CanPlace)
                                {
                                    hasValidNextHop = true;
                                    break;
                                }
                            }
                            score += hasValidNextHop ? 35 : -30;
                        }
                    }

                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestPlacementPos = evalPos;
                    }
                }

                return bestScore > 0 && bestPlacementPos != Vector2i.Zero;
            }
            catch
            {
                return false;
            }
        }

        public string Name => "ExpeditionRuneshapeTask";
        public string Description => "Handles Expedition Remnants, Build-Bricking Immunity Guards, Liquid Verisium Rerolling, and Runeshape Tome.";
        public string Author => "Antigravity";
        public string Version => "2.0.0";

        private static Vector2i _lastActivatedRemnantPos = Vector2i.Zero;
        private static uint _lastActivatedRemnantHash;
        private static readonly Stopwatch _activeEncounterSw = new Stopwatch();
        private static readonly Stopwatch _activePoiInteractSw = new Stopwatch();
        public static bool IsActivelyInteractingWithPoi =>
            _activePoiInteractSw.IsRunning && _activePoiInteractSw.ElapsedMilliseconds < 2500;

        private static void MarkPoiInteraction()
        {
            _activePoiInteractSw.Restart();
            ForbiddenRitesSuite.Routine.ForbiddenRitesRoutine.NotifyExternalPoiInteraction();
        }

        private static int GetRemnantActivatedStage(ExpeditionRemnant r)
        {
            if (r == null || !r.IsValid)
                return -1;
            try
            {
                var sm = r.Components?.StateMachineComponent;
                var st = sm?.StageStates?.FirstOrDefault(s =>
                    s != null && s.Name.Equals("activated", StringComparison.OrdinalIgnoreCase));
                if (st != null)
                    return st.Value;
            }
            catch { }
            return 0;
        }

        private static bool HasLiveHostilesNearRemnant(Vector2i pos, float radius = 65f)
        {
            try
            {
                return LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                    .Any(m => m != null && m.IsValid && m.IsAliveHostile && m.IsTargetable &&
                              !m.IsHidden && !m.CannotDie && !m.IsImprisoned &&
                              m.Position.Distance(pos) <= radius &&
                              !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m) &&
                              !ForbiddenRitesRoutine.IsDamageImmune(m));
            }
            catch
            {
                return false;
            }
        }

        private static bool HasEmergingHostilesNear(Vector2i pos, float radius = ClassicWaveHostileClearRadius)
        {
            try
            {
                return LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                    .Any(m => m != null && m.IsValid && m.IsAliveHostile && !m.CannotDie && !m.IsImprisoned &&
                              (m.IsHidden || !m.IsTargetable) &&
                              m.Position.Distance(pos) <= radius &&
                              !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m));
            }
            catch
            {
                return false;
            }
        }

        private static bool IsExpeditionDetonatorObject(NetworkObject o)
        {
            if (o == null || !o.IsValid || o is Monster || o is Effect || o is Chest || o is WorldItem || o is Player)
                return false;
            string meta = o.Metadata ?? string.Empty;
            string name = o.Name ?? string.Empty;
            return meta.Contains("ExpeditionDetonator", StringComparison.OrdinalIgnoreCase) ||
                   (meta.Contains("Expedition", StringComparison.OrdinalIgnoreCase) &&
                    meta.Contains("Detonator", StringComparison.OrdinalIgnoreCase)) ||
                   (name.Contains("Detonator", StringComparison.OrdinalIgnoreCase) &&
                    (meta.Contains("Expedition", StringComparison.OrdinalIgnoreCase) ||
                     name.Contains("Expedition", StringComparison.OrdinalIgnoreCase)));
        }

        private static bool IsRuneshapeWorldObject(NetworkObject o)
        {
            if (o == null || !o.IsValid || o is Monster || o is Effect || o is Player || o is WorldItem)
                return false;
            if (o is ExpeditionRemnant)
                return true;
            string meta = o.Metadata ?? string.Empty;
            string name = o.Name ?? string.Empty;
            if (meta.Contains("Detonator", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Detonator", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("FarrowEncounterMarker", StringComparison.OrdinalIgnoreCase) ||
                meta.Contains("Expedition2EncounterQuest", StringComparison.OrdinalIgnoreCase))
                return false;
            return meta.Contains("Expedition2", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("Expedition2", StringComparison.OrdinalIgnoreCase) ||
                   meta.Contains("RuneEncounter", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("RuneEncounter", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsRemnantCompletedOrBlacklisted(int remnantId)
        {
            return _completedOrBlacklistedRemnantIds.Contains(remnantId) ||
                   LootAndInteractTask.IsIdBlacklistedOrUnreachable(remnantId);
        }

        public static bool IsRemnantCompletedOrBlacklisted(int remnantId, Vector2i remnantPos)
        {
            if (IsRemnantCompletedOrBlacklisted(remnantId))
                return true;
            if (remnantPos != Vector2i.Zero)
            {
                if (_blacklistedRemnantPositions.Any(p => p.Distance(remnantPos) <= 25f))
                    return true;
                if (_failedZeroPlacedClassicPositions.Any(fp => fp != Vector2i.Zero && fp.Distance(remnantPos) <= RuneshapeExpeditionGateRadius))
                    return true;
            }
            return false;
        }

        private static void MarkClassicEncounterFailedZeroPlaced(int encounterIndex, Vector2i encounterPos)
        {
            if (encounterIndex >= 0)
            {
                _completedOrFailedClassicEncounters.Add(encounterIndex);
                _failedZeroPlacedClassicEncounters.Add(encounterIndex);
            }
            if (encounterPos != Vector2i.Zero && _failedZeroPlacedClassicPositions.All(p => p.Distance(encounterPos) > 15f))
                _failedZeroPlacedClassicPositions.Add(encounterPos);
            MapSessionStateStore.RecordClassicExpeditionResult(_lastAreaHash, encounterPos, detonated: false);

            try
            {
                var objects = LokiPoe.ObjectManager.Objects ?? Enumerable.Empty<NetworkObject>();
                var sleeping = LokiPoe.ObjectManager.SleepingObjects ?? Enumerable.Empty<NetworkObject>();
                foreach (var obj in objects.Concat(sleeping))
                {
                    if (!IsRuneshapeWorldObject(obj))
                        continue;
                    if (encounterPos != Vector2i.Zero && obj.Position.Distance(encounterPos) > RuneshapeExpeditionGateRadius)
                        continue;
                    _completedOrBlacklistedRemnantIds.Add(obj.Id);
                    if (obj.Position != Vector2i.Zero && _blacklistedRemnantPositions.All(p => p.Distance(obj.Position) > 15f))
                        _blacklistedRemnantPositions.Add(obj.Position);
                    LootAndInteractTask.MarkObjectBlacklisted(obj.Id, obj.Position);
                    MapSessionStateStore.RecordCompletedRemnant(_lastAreaHash, obj.Id, obj.Position);
                    Log.WarnFormat("[ExpeditionRuneshapeTask] Phase 1 failed on Classic Expedition #{0} @ {1} — locking/blacklisting nearby Runeshape '{2}' (Id={3}) @ {4} (dist={5:F0}f).",
                        encounterIndex, encounterPos, obj.Name, obj.Id, obj.Position,
                        encounterPos != Vector2i.Zero ? obj.Position.Distance(encounterPos) : 0f);
                }
            }
            catch { }
        }

        public static bool IsClassicPostDetonationWaveActive(uint areaHash, Vector2i refPos, out Vector2i waveCenter)
        {
            waveCenter = Vector2i.Zero;
            if (!_classicDetonationWaveSw.IsRunning || _lastDetonatorHash != areaHash || _lastDetonatorPos == Vector2i.Zero)
                return false;

            long dElapsed = _classicDetonationWaveSw.ElapsedMilliseconds;
            if (dElapsed >= ClassicWaveMaxTimeoutMs)
            {
                _classicDetonationWaveSw.Stop();
                return false;
            }

            if (dElapsed < ClassicWaveMinSettleMs ||
                HasLiveHostilesNearRemnant(_lastDetonatorPos, ClassicWaveHostileClearRadius) ||
                (dElapsed < ClassicWaveEmergingHostileWindowMs && HasEmergingHostilesNear(_lastDetonatorPos, ClassicWaveHostileClearRadius)))
            {
                if (refPos == Vector2i.Zero || refPos.Distance(_lastDetonatorPos) <= RuneshapeExpeditionGateRadius)
                {
                    waveCenter = _lastDetonatorPos;
                    return true;
                }
                return false;
            }

            _classicDetonationWaveSw.Stop();
            return false;
        }

        private static bool IsWithinGate(Vector2i posA, Vector2i posB, Vector2i target, float gateRadius)
        {
            if (target == Vector2i.Zero)
                return false;
            if (posA != Vector2i.Zero && posA.Distance(target) <= gateRadius)
                return true;
            if (posB != Vector2i.Zero && posB.Distance(target) <= gateRadius)
                return true;
            return false;
        }

        public static bool EvaluateRuneshapeExpeditionGate(
            Vector2i remnantPos,
            Vector2i playerPos,
            IReadOnlyList<ClassicEncounterGateInfo> encounters,
            IReadOnlyList<DetonatorObjectGateInfo> detonators,
            IReadOnlyList<Vector2i> failedZeroPlacedPositions,
            bool waveActive,
            Vector2i waveCenter,
            out Vector2i detonatorTarget,
            float gateRadius = RuneshapeExpeditionGateRadius)
        {
            detonatorTarget = Vector2i.Zero;

            // 1. Failure safety: any failed (0-placed / un-detonated) Classic Expedition keeps <= 250f Runeshapes locked
            if (remnantPos != Vector2i.Zero)
            {
                if (failedZeroPlacedPositions != null)
                {
                    foreach (var fp in failedZeroPlacedPositions)
                    {
                        if (fp != Vector2i.Zero && fp.Distance(remnantPos) <= gateRadius)
                            return true;
                    }
                }
                if (encounters != null)
                {
                    foreach (var enc in encounters)
                    {
                        if (enc.IsFailedZeroPlaced &&
                            IsWithinGate(enc.DetonatorPos, enc.ChainStartPos, remnantPos, gateRadius))
                        {
                            return true;
                        }
                    }
                }
            }

            // 2. Active post-detonation wave (8s min settle + 150f hostile clear, 35s max timeout)
            if (waveActive && waveCenter != Vector2i.Zero &&
                ((remnantPos != Vector2i.Zero && waveCenter.Distance(remnantPos) <= gateRadius) ||
                 (playerPos != Vector2i.Zero && waveCenter.Distance(playerPos) <= gateRadius)))
            {
                return true;
            }

            // 3. Un-detonated Classic Expedition encounters from snapshot
            Vector2i bestTarget = Vector2i.Zero;
            float bestDist = float.MaxValue;
            Vector2i rankRef = remnantPos != Vector2i.Zero ? remnantPos : playerPos;

            if (encounters != null)
            {
                foreach (var enc in encounters)
                {
                    if (enc.IsMarkedCompletedOrFailed || enc.IsFailedZeroPlaced)
                        continue;
                    if (!enc.CanPlaceExplosives && enc.PlacedExplosivesCount <= 0)
                        continue;
                    if (!IsWithinGate(enc.DetonatorPos, enc.ChainStartPos, remnantPos, gateRadius) &&
                        !IsWithinGate(enc.DetonatorPos, enc.ChainStartPos, playerPos, gateRadius))
                    {
                        continue;
                    }

                    Vector2i target = enc.DetonatorPos != Vector2i.Zero ? enc.DetonatorPos : enc.ChainStartPos;
                    if (target == Vector2i.Zero)
                        continue;
                    float d = rankRef != Vector2i.Zero ? target.Distance(rankRef) : 0f;
                    if (d < bestDist)
                    {
                        bestDist = d;
                        bestTarget = target;
                    }
                }
            }

            if (bestTarget != Vector2i.Zero)
            {
                detonatorTarget = bestTarget;
                return true;
            }

            // 4. Unactivated / targetable ExpeditionDetonator world objects (live or sleeping)
            if (detonators != null)
            {
                foreach (var det in detonators)
                {
                    if (!det.IsTargetableAndUnactivated || det.Position == Vector2i.Zero)
                        continue;
                    if (failedZeroPlacedPositions != null &&
                        failedZeroPlacedPositions.Any(fp => fp != Vector2i.Zero && fp.Distance(det.Position) <= 35f))
                        continue;
                    if (encounters != null &&
                        encounters.Any(e => (e.IsMarkedCompletedOrFailed || e.IsFailedZeroPlaced) &&
                                            IsWithinGate(e.DetonatorPos, e.ChainStartPos, det.Position, 35f)))
                        continue;
                    if ((remnantPos != Vector2i.Zero && det.Position.Distance(remnantPos) <= gateRadius) ||
                        (playerPos != Vector2i.Zero && det.Position.Distance(playerPos) <= gateRadius))
                    {
                        float d = rankRef != Vector2i.Zero ? det.Position.Distance(rankRef) : 0f;
                        if (d < bestDist)
                        {
                            bestDist = d;
                            bestTarget = det.Position;
                        }
                    }
                }
            }

            if (bestTarget != Vector2i.Zero)
            {
                detonatorTarget = bestTarget;
                return true;
            }

            return false;
        }

        public static bool ShouldDetonatePhase1(
            bool canPlaceExplosives,
            int explosivesRemaining,
            int placedCount,
            bool placementWaitTimedOut,
            bool triedAndNoCandidates,
            int failCount)
        {
            if (placedCount <= 0)
                return false;
            bool hasRemainingExplosives = canPlaceExplosives && explosivesRemaining > 0;
            return !hasRemainingExplosives || placementWaitTimedOut || triedAndNoCandidates || failCount >= 6;
        }

        public static List<ClassicEncounterGateInfo> DetectNewlyDetonatedEncounters(
            IReadOnlyList<ClassicEncounterGateInfo> encounters,
            IReadOnlyDictionary<int, Vector2i> armedEncounters,
            ISet<int> completedOrFailedEncounters)
        {
            var detonated = new List<ClassicEncounterGateInfo>();
            if (encounters == null || armedEncounters == null)
                return detonated;

            foreach (var enc in encounters)
            {
                if (completedOrFailedEncounters != null && completedOrFailedEncounters.Contains(enc.Index))
                    continue;
                if (!armedEncounters.ContainsKey(enc.Index))
                    continue;
                if (!enc.CanPlaceExplosives && enc.PlacedExplosivesCount == 0)
                    detonated.Add(enc);
            }
            return detonated;
        }

        private static void SyncClassicDetonations(uint currentHash, IReadOnlyList<ClassicEncounterGateInfo> encounters)
        {
            if (encounters == null)
                return;

            foreach (var enc in encounters)
            {
                if (enc.PlacedExplosivesCount > 0 && !_completedOrFailedClassicEncounters.Contains(enc.Index))
                {
                    Vector2i center = enc.DetonatorPos != Vector2i.Zero ? enc.DetonatorPos : enc.ChainStartPos;
                    if (center != Vector2i.Zero)
                        _armedClassicEncounters[enc.Index] = center;
                }
            }

            var newlyDetonated = DetectNewlyDetonatedEncounters(encounters, _armedClassicEncounters, _completedOrFailedClassicEncounters);
            foreach (var detEnc in newlyDetonated)
            {
                Vector2i center = detEnc.DetonatorPos != Vector2i.Zero
                    ? detEnc.DetonatorPos
                    : (_armedClassicEncounters.TryGetValue(detEnc.Index, out var armedPos) && armedPos != Vector2i.Zero ? armedPos : detEnc.ChainStartPos);
                _completedOrFailedClassicEncounters.Add(detEnc.Index);
                _armedClassicEncounters.Remove(detEnc.Index);
                if (center != Vector2i.Zero && _detonatedClassicEncounterCenters.All(p => p.Distance(center) > 15f))
                    _detonatedClassicEncounterCenters.Add(center);
                _classicDetonatorInteractTries = 0;
                if (center != Vector2i.Zero)
                {
                    _lastDetonatorPos = center;
                    _lastDetonatorHash = currentHash;
                    _classicDetonationWaveSw.Restart();
                    _lastActivatedRemnantPos = center;
                    _lastActivatedRemnantHash = currentHash;
                    _activeEncounterSw.Restart();
                }
                Log.InfoFormat("[ExpeditionRuneshapeTask] Detected Classic Expedition #{0} detonation transition near {1} — starting 8s settle & 150f wave clear gate!",
                    detEnc.Index, center);
            }
        }

        /// <summary>
        /// Shared Expedition -> Runeshape proximity gate enforced across ExpeditionRuneshapeTask,
        /// LootAndInteractTask, and ZoneExplorerTask. Locks any Runeshape within 250f of an un-detonated,
        /// active-wave, or failed-zero-placed Classic Expedition (or when the player is within 250f of one).
        /// Standalone Runeshapes (> 250f away) remain unaffected.
        /// </summary>
        public static bool IsRuneshapeBlockedByExpedition(Vector2i remnantPos, out Vector2i detonatorTarget)
        {
            detonatorTarget = Vector2i.Zero;
            try
            {
                if (!LokiPoe.IsInGame || LokiPoe.Me == null)
                    return false;

                uint currentHash = LokiPoe.LocalData.AreaHash;
                SyncAreaHash(currentHash);
                Vector2i myPos = LokiPoe.MyPosition;

                var encounters = new List<ClassicEncounterGateInfo>();
                try
                {
                    if (LokiPoe.InstanceInfo.Expedition.TryGetSnapshot(out var snap) &&
                        snap != null &&
                        snap.AreaHash == currentHash &&
                        snap.Encounters != null)
                    {
                        foreach (var e in snap.Encounters)
                        {
                            if (e == null) continue;
                            encounters.Add(new ClassicEncounterGateInfo(
                                e.Index,
                                e.DetonatorPosition,
                                e.ChainStartPosition,
                                e.CanPlaceExplosives,
                                e.PlacedExplosives?.Count ?? 0,
                                _completedOrFailedClassicEncounters.Contains(e.Index),
                                _failedZeroPlacedClassicEncounters.Contains(e.Index)));
                        }
                    }
                }
                catch { }

                SyncClassicDetonations(currentHash, encounters);
                for (int i = 0; i < encounters.Count; i++)
                {
                    var e = encounters[i];
                    bool completed = _completedOrFailedClassicEncounters.Contains(e.Index);
                    bool failedZero = _failedZeroPlacedClassicEncounters.Contains(e.Index);
                    if (completed != e.IsMarkedCompletedOrFailed || failedZero != e.IsFailedZeroPlaced)
                    {
                        encounters[i] = new ClassicEncounterGateInfo(
                            e.Index, e.DetonatorPos, e.ChainStartPos, e.CanPlaceExplosives, e.PlacedExplosivesCount, completed, failedZero);
                    }
                }

                var detonators = new List<DetonatorObjectGateInfo>();
                var seenIds = new HashSet<int>();
                try
                {
                    var live = LokiPoe.ObjectManager.Objects ?? Enumerable.Empty<NetworkObject>();
                    foreach (var o in live)
                    {
                        if (!IsExpeditionDetonatorObject(o))
                            continue;
                        seenIds.Add(o.Id);
                        bool unactivated = o.IsTargetable &&
                                           !LootAndInteractTask.IsStateMachineActivated(o) &&
                                           !_detonatedClassicEncounterCenters.Any(c => c.Distance(o.Position) <= 35f);
                        detonators.Add(new DetonatorObjectGateInfo(o.Position, unactivated));
                    }

                    var sleeping = LokiPoe.ObjectManager.SleepingObjects ?? Enumerable.Empty<NetworkObject>();
                    foreach (var o in sleeping)
                    {
                        if (!IsExpeditionDetonatorObject(o) || seenIds.Contains(o.Id))
                            continue;
                        bool unactivated = !LootAndInteractTask.IsStateMachineActivated(o) &&
                                           !_detonatedClassicEncounterCenters.Any(c => c.Distance(o.Position) <= 35f);
                        detonators.Add(new DetonatorObjectGateInfo(o.Position, unactivated));
                    }
                }
                catch { }

                Vector2i waveRef = remnantPos != Vector2i.Zero ? remnantPos : myPos;
                bool waveActive = IsClassicPostDetonationWaveActive(currentHash, waveRef, out Vector2i waveCenter) ||
                                  IsClassicPostDetonationWaveActive(currentHash, myPos, out waveCenter);

                return EvaluateRuneshapeExpeditionGate(
                    remnantPos,
                    myPos,
                    encounters,
                    detonators,
                    _failedZeroPlacedClassicPositions,
                    waveActive,
                    waveCenter,
                    out detonatorTarget);
            }
            catch
            {
                detonatorTarget = Vector2i.Zero;
                return false;
            }
        }

        public static bool IsClassicExpeditionCompletedNear(Vector2i detonatorPos)
        {
            try
            {
                uint currentHash = LokiPoe.LocalData.AreaHash;
                if (IsClassicPostDetonationWaveActive(currentHash, detonatorPos, out _))
                    return false;
                if (_detonatedClassicEncounterCenters.Any(c => c.Distance(detonatorPos) <= 35f) ||
                    _failedZeroPlacedClassicPositions.Any(p => p.Distance(detonatorPos) <= 35f))
                    return true;
                if (!LokiPoe.InstanceInfo.Expedition.TryGetSnapshot(out var snap) ||
                    snap == null ||
                    snap.AreaHash != currentHash ||
                    snap.Encounters == null)
                    return false;
                var enc = snap.Encounters.FirstOrDefault(e => e != null && e.DetonatorPosition.Distance(detonatorPos) <= 35f);
                if (enc == null)
                    return false;
                if (_completedOrFailedClassicEncounters.Contains(enc.Index))
                    return true;
                return !enc.CanPlaceExplosives && (enc.PlacedExplosives == null || enc.PlacedExplosives.Count == 0);
            }
            catch
            {
                return false;
            }
        }

        public static Vector2i GetActiveRuneshapeCenter()
        {
            if (_classicDetonationWaveSw.IsRunning &&
                _lastDetonatorHash == LokiPoe.LocalData.AreaHash &&
                _lastDetonatorPos != Vector2i.Zero)
            {
                return _lastDetonatorPos;
            }
            return _lastActivatedRemnantPos;
        }

        public static bool HasActiveRuneshapeEncounter(uint areaHash, Vector2i myPos)
        {
            if (IsClassicPostDetonationWaveActive(areaHash, myPos, out Vector2i waveCenter) &&
                (myPos == Vector2i.Zero || myPos.Distance(waveCenter) <= 180f))
            {
                return true;
            }

            if (!_activeEncounterSw.IsRunning || _lastActivatedRemnantHash != areaHash || _lastActivatedRemnantPos == Vector2i.Zero)
                return false;
            long elapsed = _activeEncounterSw.ElapsedMilliseconds;
            if (elapsed >= 45000 || myPos.Distance(_lastActivatedRemnantPos) > 95f)
            {
                _activeEncounterSw.Stop();
                return false;
            }

            if (elapsed < 3500)
                return true;

            // P0.4: Bound submerged/hidden-only wait to <= 6s so burrowed runic monsters never deadlock
            if (elapsed < 6000)
            {
                bool submergedNearRune = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                    .Any(m => m != null && m.IsValid && m.IsAliveHostile && m.IsHidden &&
                              m.Position.Distance(_lastActivatedRemnantPos) <= 85f &&
                              !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m));
                if (submergedNearRune)
                    return true;
            }

            bool hostilesNearRune = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                .Any(m => m != null && m.IsValid && m.IsAliveHostile && m.IsTargetable && !m.IsHidden && !m.CannotDie && !m.IsImprisoned &&
                          m.Position.Distance(_lastActivatedRemnantPos) <= 85f &&
                          !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m) && !ForbiddenRitesRoutine.IsDamageImmune(m));
            if (hostilesNearRune)
            {
                if (elapsed > 15000)
                    _activeEncounterSw.Restart();
                return true;
            }

            bool pendingReward = LokiPoe.ObjectManager.Objects.Any(o =>
            {
                if (o == null || !o.IsValid || o.Position.Distance(_lastActivatedRemnantPos) > 85f)
                    return false;
                if (!IsRuneshapeWorldObject(o) || IsRemnantCompletedOrBlacklisted(o.Id, o.Position))
                    return false;
                if (o is ExpeditionRemnant rem)
                {
                    bool uiVis = false;
                    try { uiVis = rem.Ui != null && rem.Ui.IsVisible; } catch { }
                    int remStage = GetRemnantActivatedStage(rem);
                    return uiVis || (remStage >= 1 && remStage <= 6);
                }
                var sm = o.Components?.StateMachineComponent;
                var actSt = sm?.StageStates?.FirstOrDefault(s => s != null && s.Name.Equals("activated", StringComparison.OrdinalIgnoreCase));
                return actSt != null && actSt.Value >= 1 && actSt.Value <= 6;
            });

            if (pendingReward)
                return true;

            _activeEncounterSw.Stop();
            return false;
        }

        private static void SyncAreaHash(uint hash)
        {
            if (hash != _lastAreaHash)
            {
                ClearAreaTracking(hash);
            }
        }

        private static void ClearAreaTracking(uint hash)
        {
            _lastAreaHash = hash;
            _remnantAttempts.Clear();
            _remnantCombineAttempts.Clear();
            _remnantLastStage.Clear();
            _completedOrBlacklistedRemnantIds.Clear();
            _remnantShatterClickedIds.Clear();
            _rerolledRemnantIds.Clear();
            _remnantCloseNoUiId = 0;
            _remnantCloseNoUiSw.Reset();
            _classicEncounterFailCounts.Clear();
            _completedOrFailedClassicEncounters.Clear();
            _failedZeroPlacedClassicEncounters.Clear();
            _armedClassicEncounters.Clear();
            _failedZeroPlacedClassicPositions.Clear();
            _detonatedClassicEncounterCenters.Clear();
            _blacklistedRemnantPositions.Clear();
            _classicForbiddenPositions.Clear();
            _lastDetonatorPos = Vector2i.Zero;
            _lastDetonatorHash = 0;
            _classicDetonationWaveSw.Reset();
            _classicApproachWaitSw.Reset();
            _classicApproachWaitTarget = Vector2i.Zero;
            _classicDetonatorInteractTries = 0;
            _orphanRuneshapeUiAttempts = 0;

            if (hash != 0 && MapSessionStateStore.TryGet(hash, out var persisted))
            {
                int restoredRem = 0;
                if (persisted.CompletedRemnantIds != null)
                {
                    foreach (int rid in persisted.CompletedRemnantIds)
                    {
                        if (rid != 0 && _completedOrBlacklistedRemnantIds.Add(rid))
                            restoredRem++;
                    }
                }
                if (persisted.CompletedRemnantPositions != null)
                {
                    foreach (var pt in persisted.CompletedRemnantPositions)
                    {
                        if (pt != null && pt.Length >= 2)
                            _blacklistedRemnantPositions.Add(new Vector2i(pt[0], pt[1]));
                    }
                }
                if (persisted.DetonatedClassicCenters != null)
                {
                    foreach (var pt in persisted.DetonatedClassicCenters)
                    {
                        if (pt != null && pt.Length >= 2)
                            _detonatedClassicEncounterCenters.Add(new Vector2i(pt[0], pt[1]));
                    }
                }
                if (persisted.FailedClassicCenters != null)
                {
                    foreach (var pt in persisted.FailedClassicCenters)
                    {
                        if (pt != null && pt.Length >= 2)
                            _failedZeroPlacedClassicPositions.Add(new Vector2i(pt[0], pt[1]));
                    }
                }
                if (restoredRem > 0 || _blacklistedRemnantPositions.Count > 0 ||
                    _detonatedClassicEncounterCenters.Count > 0 || _failedZeroPlacedClassicPositions.Count > 0)
                {
                    Log.InfoFormat("[ExpeditionRuneshapeTask] Restored {0} Runeshape ID(s), {1} pos(s), {2} detonated & {3} failed Classic center(s) for AreaHash=0x{4:X}.",
                        restoredRem, _blacklistedRemnantPositions.Count,
                        _detonatedClassicEncounterCenters.Count, _failedZeroPlacedClassicPositions.Count, hash);
                }
            }
        }

        public void Start()
        {
            ClearAreaTracking(0);
            _attempts = 0;
            _throttleSw.Restart();
            _classicPlacementThrottleSw.Restart();
            try
            {
                if (LokiPoe.IsInGame)
                    SyncAreaHash(LokiPoe.LocalData.AreaHash);
            }
            catch { }
        }

        public void Tick()
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null) return;
            uint hash = LokiPoe.LocalData.AreaHash;
            if (hash != _lastAreaHash)
            {
                ClearAreaTracking(hash);
                _attempts = 0;
            }
        }

        public void Stop() { }
        public MessageResult Message(Message message) => MessageResult.Unprocessed;
        public async Task<LogicResult> Logic(Logic logic) => LogicResult.Unprovided;

        public async Task<bool> Run()
        {
            if (!BotManager.IsRunning || !LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return false;

            // Defer Expedition placement/detonation while timed Delirium Mirror fog or Travel-Node BossRush is active.
            if (AtlasProgressionService.IsBossRushSprintActive())
                return false;

            try
            {
                return await RunInternalAsync();
            }
            catch (Exception ex) when (!BotManager.IsRunning || !LokiPoe.IsInGame || !LokiPoe.ProcessHookManager.IsEnabled ||
                                       (ex.Message != null && ex.Message.Contains("SoftMagic", StringComparison.OrdinalIgnoreCase)))
            {
                Log.DebugFormat("[ExpeditionRuneshapeTask] Suppressing shutdown/auth exception: {0}", ex.Message);
                return false;
            }
        }

        private static async Task<bool> TryToggleExplosivePlacementAsync(bool desiredActive)
        {
            if (LokiPoe.InGameState.ExplosivePlacementUi.IsPlacementActive == desiredActive)
                return true;

            LokiPoe.ProcessHookManager.ClearAllKeyStates();
            await Coroutines.FinishCurrentAction(true);

            // 1. Primary native TogglePlacement()
            try
            {
                LokiPoe.InGameState.ExplosivePlacementUi.TogglePlacement();
                await Coroutine.Sleep(220);
                if (LokiPoe.InGameState.ExplosivePlacementUi.IsPlacementActive == desiredActive)
                    return true;
            }
            catch { }

            // 2. DPB2 0.4.5.107 ToggleExplosivePlacementElement.ToggleButton 2D UI click
            try
            {
                var panel = DreamPoeBot.Loki.Controllers.GameController.Instance?.Game?.IngameState?.IngameUi?.ExplosivePlacementPannel;
                var btn = panel?.ToggleButton;
                if (panel != null && panel.IsValid && panel.IsVisible && btn != null && btn.IsValid && btn.IsVisible)
                {
                    Vector2i btnPos = btn.CenterClickLocation();
                    if (btnPos.X > 10 && btnPos.Y > 10)
                    {
                        MouseManager.SetMousePosition(btnPos, false);
                        await Coroutine.Sleep(60);
                        MouseManager.ClickLMB(btnPos.X, btnPos.Y);
                        await Coroutine.Sleep(220);
                        if (LokiPoe.InGameState.ExplosivePlacementUi.IsPlacementActive == desiredActive)
                            return true;
                    }
                }
            }
            catch { }

            // 3. Keys.V hotkey fallback
            try
            {
                LokiPoe.Input.SimulateKeyEvent(Keys.V, true, false, false);
                await Coroutine.Sleep(240);
            }
            catch { }

            return LokiPoe.InGameState.ExplosivePlacementUi.IsPlacementActive == desiredActive;
        }

        private async Task<bool> HandleClassicExpeditionPhase1Async(
            LokiPoe.InstanceInfo.Expedition.Snapshot expSnap,
            LokiPoe.InstanceInfo.Expedition.Encounter enc,
            bool placementUiEnabled,
            uint currentHash,
            Vector2i myPos)
        {
            if (LokiPoe.InGameState.RuneshapeConbinationsUi.IsOpened)
            {
                Log.Info("[ExpeditionRuneshapeTask] Closing RuneshapeConbinationsUi while Classic Expedition explosive placement/detonation (Phase 1) is pending.");
                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.RuneshapeConbinationsUi.IsOpened, 250, 1, "ExpeditionRuneshapeTask.Phase1CloseRuneshape");
                return true;
            }

            if (LokiPoe.InGameState.CheckPointUi.IsOpened ||
                LokiPoe.InGameState.TutorialUi.IsOpened ||
                LokiPoe.InGameState.InstanceManagerUi.IsOpened)
            {
                await Coroutines.CloseBlockingWindows();
                await Coroutine.Sleep(150);
                return true;
            }

            Vector2i encCenter = enc.DetonatorPosition != Vector2i.Zero ? enc.DetonatorPosition : enc.ChainStartPosition;

            NetworkObject FindDetonator()
            {
                try
                {
                    Vector2i searchRef = enc.DetonatorPosition != Vector2i.Zero ? enc.DetonatorPosition : encCenter;
                    var det = LokiPoe.ObjectManager.Objects
                        .Where(o => o != null && o.IsValid && !(o is Monster) && !(o is Effect) && !(o is Chest) && !(o is WorldItem) &&
                                    o.Position.Distance(searchRef) <= 35f &&
                                    (((o.Metadata ?? string.Empty).Contains("Detonator", StringComparison.OrdinalIgnoreCase)) ||
                                     ((o.Name ?? string.Empty).Contains("Detonator", StringComparison.OrdinalIgnoreCase))))
                        .OrderBy(o => o.Position.Distance(searchRef))
                        .FirstOrDefault();
                    if (det != null)
                        return det;

                    return LokiPoe.ObjectManager.Objects
                        .Where(o => o != null && o.IsValid && o.IsTargetable && !(o is Monster) && !(o is Effect) && !(o is Chest) && !(o is WorldItem) && !(o is Player) &&
                                    o.Position.Distance(searchRef) <= 15f)
                        .OrderBy(o => o.Position.Distance(searchRef))
                        .FirstOrDefault();
                }
                catch
                {
                    return null;
                }
            }

            var detonator = FindDetonator();
            bool hasRemainingExplosives = enc.CanPlaceExplosives && enc.ExplosivesRemaining > 0;
            bool canPlaceMore = hasRemainingExplosives && placementUiEnabled;
            int placedCount = enc.PlacedExplosives?.Count ?? 0;

            // If detonator is already inactive/activated AND CanPlaceExplosives == false AND PlacedExplosives.Count == 0, Phase 1 detonation already occurred!
            bool detAlreadyActivated = detonator != null && (!detonator.IsValid || !detonator.IsTargetable || LootAndInteractTask.IsStateMachineActivated(detonator));
            if (detAlreadyActivated && !enc.CanPlaceExplosives && placedCount == 0)
            {
                _completedOrFailedClassicEncounters.Add(enc.Index);
                if (encCenter != Vector2i.Zero && _detonatedClassicEncounterCenters.All(p => p.Distance(encCenter) > 15f))
                    _detonatedClassicEncounterCenters.Add(encCenter);
                if (LokiPoe.InGameState.ExplosivePlacementUi.IsPlacementActive)
                {
                    await TryToggleExplosivePlacementAsync(false);
                }
                _lastDetonatorPos = encCenter;
                _lastDetonatorHash = currentHash;
                _classicDetonationWaveSw.Restart();
                return false;
            }

            // Clear close combat hostiles first (exit placement mode so routine/cursor isn't blocked)
            if (HasLiveHostilesNearRemnant(myPos, 35f))
            {
                if (LokiPoe.InGameState.ExplosivePlacementUi.IsPlacementActive)
                {
                    await TryToggleExplosivePlacementAsync(false);
                }
                return false;
            }

            _classicEncounterFailCounts.TryGetValue(enc.Index, out int failCount);

            // Navigate toward the Detonator first whenever ExplosivePlacementUi.IsEnabled is not active yet
            // (including mid-chain if UI drops out of range) or before placing explosive #1 when > 85f away.
            Vector2i approachTarget = detonator != null ? detonator.Position : encCenter;
            bool placementWaitTimedOut = false;
            bool needApproachForUi = hasRemainingExplosives && !placementUiEnabled && approachTarget != Vector2i.Zero;
            bool needApproachForStream = placedCount == 0 && placementUiEnabled && approachTarget != Vector2i.Zero && myPos.Distance(approachTarget) > 85f;
            if (needApproachForUi || needApproachForStream)
            {
                float stopDist = placementUiEnabled ? 85f : 25f;
                if (myPos.Distance(approachTarget) > stopDist)
                {
                    _classicApproachWaitSw.Reset();
                    _classicApproachWaitTarget = Vector2i.Zero;
                    Vector2i detWalk = ExilePather.IsWalkable(approachTarget)
                        ? approachTarget
                        : ExilePather.FastWalkablePositionFor(approachTarget, 25, true);
                    if (detWalk == Vector2i.Zero) detWalk = approachTarget;
                    bool moved = PlayerMoverManager.Current != null && PlayerMoverManager.Current.MoveTowards(detWalk);
                    if (!moved)
                    {
                        _classicEncounterFailCounts[enc.Index] = failCount + 1;
                        if (failCount + 1 >= 6)
                        {
                            if (placedCount == 0)
                            {
                                MarkClassicEncounterFailedZeroPlaced(enc.Index, encCenter);
                                return false;
                            }
                            placementWaitTimedOut = true;
                        }
                    }
                    if (!placementWaitTimedOut)
                    {
                        await Coroutine.Sleep(50);
                        return true;
                    }
                }

                if (!placementUiEnabled && !placementWaitTimedOut)
                {
                    if (!_classicApproachWaitSw.IsRunning || _classicApproachWaitTarget.Distance(approachTarget) > 20f)
                    {
                        _classicApproachWaitTarget = approachTarget;
                        _classicApproachWaitSw.Restart();
                    }
                    if (_classicApproachWaitSw.ElapsedMilliseconds < 5000)
                    {
                        await Coroutine.Sleep(150);
                        return true;
                    }
                    if (placedCount == 0)
                    {
                        Log.WarnFormat("[ExpeditionRuneshapeTask] Arrived at Expedition Detonator {0} but ExplosivePlacementUi.IsEnabled stayed false for >5s; locking nearby Runeshape.",
                            approachTarget);
                        MarkClassicEncounterFailedZeroPlaced(enc.Index, encCenter);
                        return false;
                    }
                    Log.WarnFormat("[ExpeditionRuneshapeTask] ExplosivePlacementUi.IsEnabled stayed false for >5s with {0} charges already placed; proceeding to detonation.",
                        placedCount);
                    placementWaitTimedOut = true;
                }
            }

            // Phase 1A: Place explosives cleanly along optimal chain
            bool triedAndNoCandidates = false;
            if (canPlaceMore && failCount < 6)
            {
                if (TryPlanNextExplosiveCharge(out Vector2i bestPos, out int bestScore, enc))
                {
                    if (myPos.Distance(bestPos) > 48f)
                    {
                        if (LokiPoe.InGameState.ExplosivePlacementUi.IsPlacementActive)
                        {
                            await TryToggleExplosivePlacementAsync(false);
                        }
                        Vector2i moveWalk = ExilePather.IsWalkable(bestPos) ? bestPos : ExilePather.FastWalkablePositionFor(bestPos, 25, true);
                        if (moveWalk == Vector2i.Zero) moveWalk = bestPos;
                        PlayerMoverManager.Current?.MoveTowards(moveWalk);
                        await Coroutine.Sleep(50);
                        return true;
                    }

                    if (_classicPlacementThrottleSw.ElapsedMilliseconds < 250)
                        return true;

                    MarkPoiInteraction();
                    bool toggleRes = true;
                    if (!LokiPoe.InGameState.ExplosivePlacementUi.IsPlacementActive)
                    {
                        Log.Info("[ExpeditionRuneshapeTask] Toggling Classic Expedition Explosive Placement [V] ON...");
                        toggleRes = await TryToggleExplosivePlacementAsync(true);
                    }

                    bool placementActive = LokiPoe.InGameState.ExplosivePlacementUi.IsPlacementActive;
                    bool indicatorEnabled = false;
                    Vector2i indicatorPos = Vector2i.Zero;
                    if (placementActive)
                    {
                        LokiPoe.InstanceInfo.Expedition.TryCreatePlanner(out var planner);
                        if (planner != null &&
                            (planner.Snapshot.AreaHash != currentHash ||
                             planner.Snapshot.CurrentEncounter == null ||
                             planner.Snapshot.CurrentEncounter.Index != enc.Index))
                        {
                            planner = null;
                        }

                        LokiPoe.Input.MoveMouseToWorldPos("Expedition", bestPos);
                        await Coroutine.Sleep(110);
                        var indicator = LokiPoe.ObjectManager.GetExpeditionPlacementIndicator();
                        indicatorEnabled = indicator != null && indicator.IsMarkerEnabled;
                        indicatorPos = indicator?.Position ?? Vector2i.Zero;

                        if (!indicatorEnabled)
                        {
                            // Fast radial nudge when bestPos hits a tiny obstacle or edge of MaxPlacementDistance
                            var toStart = new Vector2(enc.ChainStartPosition.X - bestPos.X, enc.ChainStartPosition.Y - bestPos.Y);
                            float len = (float)Math.Sqrt(toStart.X * toStart.X + toStart.Y * toStart.Y);
                            Vector2i inward = len > 1f
                                ? new Vector2i(bestPos.X + (int)(toStart.X / len * 12f), bestPos.Y + (int)(toStart.Y / len * 12f))
                                : bestPos;
                            var nudges = new[]
                            {
                                inward,
                                new Vector2i(bestPos.X + 12, bestPos.Y),
                                new Vector2i(bestPos.X - 12, bestPos.Y),
                                new Vector2i(bestPos.X, bestPos.Y + 12),
                                new Vector2i(bestPos.X, bestPos.Y - 12),
                                new Vector2i(bestPos.X + 16, bestPos.Y + 16),
                                new Vector2i(bestPos.X - 16, bestPos.Y - 16),
                                new Vector2i(bestPos.X + 16, bestPos.Y - 16),
                                new Vector2i(bestPos.X - 16, bestPos.Y + 16)
                            };
                            foreach (var nudgePos in nudges)
                            {
                                LokiPoe.Input.MoveMouseToWorldPos("Expedition", nudgePos);
                                await Coroutine.Sleep(65);
                                indicator = LokiPoe.ObjectManager.GetExpeditionPlacementIndicator();
                                if (indicator != null && indicator.IsMarkerEnabled)
                                {
                                    indicatorEnabled = true;
                                    indicatorPos = indicator.Position;
                                    break;
                                }
                            }
                        }
                        int maxChainDist = expSnap.MaxPlacementDistance > 0 ? expSnap.MaxPlacementDistance : 90;
                        bool indicatorValid = indicatorEnabled &&
                            (planner != null
                                ? planner.EvaluatePosition(indicatorPos).CanPlace
                                : (indicatorPos != Vector2i.Zero &&
                                   indicatorPos.Distance(enc.ChainStartPosition) <= maxChainDist + 5 &&
                                   !_classicForbiddenPositions.Any(f => f.Distance(indicatorPos) <= 34f)));
                        if (indicatorValid)
                        {
                            Log.InfoFormat("[ExpeditionRuneshapeTask] Placing Expedition explosive #{0}/{1} at {2} (Score={3}, Remaining={4})...",
                                placedCount + 1, enc.MaxExplosives, indicatorPos, bestScore, enc.ExplosivesRemaining);
                            LokiPoe.Input.ClickLMB();
                            _classicPlacementThrottleSw.Restart();

                            bool countIncremented = false;
                            for (int w = 0; w < 12; w++)
                            {
                                await Coroutine.Sleep(200);
                                if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead)
                                    return true;
                                if (LokiPoe.InstanceInfo.Expedition.TryGetSnapshot(out var afterSnap) &&
                                    afterSnap?.Encounters != null)
                                {
                                    var afterEnc = afterSnap.Encounters.FirstOrDefault(e => e != null && e.Index == enc.Index)
                                                   ?? afterSnap.CurrentEncounter;
                                    if (afterEnc != null && (afterEnc.PlacedExplosives?.Count ?? 0) > placedCount)
                                    {
                                        countIncremented = true;
                                        break;
                                    }
                                }
                            }

                            if (countIncremented)
                            {
                                _classicEncounterFailCounts[enc.Index] = 0;
                                if (encCenter != Vector2i.Zero)
                                    _armedClassicEncounters[enc.Index] = encCenter;
                                try
                                {
                                    string modsText = LokiPoe.InGameState.ExplosivePlacementUi.ReadModifiers();
                                    if (!string.IsNullOrWhiteSpace(modsText) && IsMustAvoidExpeditionMod(modsText) &&
                                        LokiPoe.InGameState.ExplosivePlacementUi.IsUndoAvaiable)
                                    {
                                        Log.WarnFormat("[ExpeditionRuneshapeTask] Undoing explosive at {0} due to build-bricking modifier: '{1}'.",
                                            indicatorPos, modsText);
                                        LokiPoe.InGameState.ExplosivePlacementUi.Undo();
                                        _classicForbiddenPositions.Add(indicatorPos);
                                        await Coroutine.Sleep(250);
                                    }
                                }
                                catch { }
                                return true;
                            }
                        }
                    }

                    _classicEncounterFailCounts[enc.Index] = failCount + 1;
                    _classicPlacementThrottleSw.Restart();
                    Log.WarnFormat("[ExpeditionRuneshapeTask] Explosive placement attempt {0}/6 did not increment PlacedExplosives at {1} (Toggle={2}, Active={3}, Enabled={4}, IndEnabled={5}, IndPos={6}).",
                        failCount + 1, bestPos, toggleRes, placementActive, placementUiEnabled, indicatorEnabled, indicatorPos);
                    return true;
                }
                else
                {
                    triedAndNoCandidates = true;
                }
            }

            // Phase 1B: Detonate placed explosives via ExpeditionDetonator
            if (ShouldDetonatePhase1(enc.CanPlaceExplosives, enc.ExplosivesRemaining, placedCount, placementWaitTimedOut, triedAndNoCandidates, failCount))
            {
                if (encCenter != Vector2i.Zero)
                    _armedClassicEncounters[enc.Index] = encCenter;

                if (LokiPoe.InGameState.ExplosivePlacementUi.IsPlacementActive)
                {
                    await TryToggleExplosivePlacementAsync(false);
                }

                if (detonator == null)
                {
                    if (encCenter != Vector2i.Zero && myPos.Distance(encCenter) > 18f)
                    {
                        Vector2i detWalk = ExilePather.IsWalkable(encCenter)
                            ? encCenter
                            : ExilePather.FastWalkablePositionFor(encCenter, 25, true);
                        if (detWalk == Vector2i.Zero) detWalk = encCenter;
                        PlayerMoverManager.Current?.MoveTowards(detWalk);
                        await Coroutine.Sleep(50);
                        return true;
                    }
                    if (placedCount > 0)
                    {
                        Log.InfoFormat("[ExpeditionRuneshapeTask] ExpeditionDetonator already gone at {0} with {1} placed charges — treating encounter as detonated.",
                            encCenter, placedCount);
                        _completedOrFailedClassicEncounters.Add(enc.Index);
                        _armedClassicEncounters.Remove(enc.Index);
                        if (encCenter != Vector2i.Zero && _detonatedClassicEncounterCenters.All(p => p.Distance(encCenter) > 15f))
                            _detonatedClassicEncounterCenters.Add(encCenter);
                        MapSessionStateStore.RecordClassicExpeditionResult(currentHash, encCenter, detonated: true);
                        _classicDetonatorInteractTries = 0;
                        _lastDetonatorPos = encCenter;
                        _lastDetonatorHash = currentHash;
                        _classicDetonationWaveSw.Restart();
                        _lastActivatedRemnantPos = encCenter;
                        _lastActivatedRemnantHash = currentHash;
                        _activeEncounterSw.Restart();
                        return false;
                    }
                    Log.WarnFormat("[ExpeditionRuneshapeTask] ExpeditionDetonator missing at {0} with {1} placed explosives; locking nearby Runeshape.",
                        encCenter, placedCount);
                    MarkClassicEncounterFailedZeroPlaced(enc.Index, encCenter);
                    return false;
                }

                float detInteractDist = _classicDetonatorInteractTries >= 1 ? 12f : 16f;
                if (detonator.Distance > detInteractDist)
                {
                    MarkPoiInteraction();
                    PlayerMoverManager.Current?.MoveTowards(detonator.Position);
                    await Coroutine.Sleep(50);
                    return true;
                }

                MarkPoiInteraction();
                _classicDetonatorInteractTries++;
                Log.InfoFormat("[ExpeditionRuneshapeTask] Detonating Expedition ({0} charges placed) via '{1}' (attempt {2}/4)...",
                    placedCount, detonator.Name, _classicDetonatorInteractTries);
                LokiPoe.ProcessHookManager.ClearAllKeyStates();
                await Coroutines.FinishCurrentAction(true);
                await Coroutine.Sleep(80);
                await Coroutines.InteractWith(detonator, false);

                bool detonatedNow = false;
                bool lastDetActivated = false;
                for (int w = 0; w < 10; w++)
                {
                    await Coroutine.Sleep(200);
                    if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead)
                        return true;

                    bool detActivated = !detonator.IsValid || !detonator.IsTargetable || LootAndInteractTask.IsStateMachineActivated(detonator);
                    lastDetActivated = detActivated;
                    bool snapCleared = false;
                    if (LokiPoe.InstanceInfo.Expedition.TryGetSnapshot(out var postDetSnap) && postDetSnap?.Encounters != null)
                    {
                        var postEnc = postDetSnap.Encounters.FirstOrDefault(e => e != null && e.Index == enc.Index);
                        snapCleared = postEnc == null
                            ? detActivated
                            : (!postEnc.CanPlaceExplosives &&
                               (postEnc.PlacedExplosives == null || postEnc.PlacedExplosives.Count == 0));
                    }

                    bool expeditionSpawnsActive = HasLiveHostilesNearRemnant(encCenter, 95f) ||
                        LokiPoe.ObjectManager.GetObjectsByType<Chest>()
                            .Any(c => c != null && c.IsValid && !c.IsOpened && c.Position.Distance(encCenter) <= 95f &&
                                      (c.Metadata ?? string.Empty).Contains("Expedition", StringComparison.OrdinalIgnoreCase));

                    if (detActivated && (snapCleared || expeditionSpawnsActive))
                    {
                        detonatedNow = true;
                        break;
                    }
                }

                if (!detonatedNow && lastDetActivated)
                {
                    // Additional settle verification when PlacedExplosives snapshot lags behind detonator activation
                    for (int s = 0; s < 4; s++)
                    {
                        await Coroutine.Sleep(200);
                        if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead)
                            return true;

                        var freshDet = FindDetonator();
                        bool freshDetGoneOrActive = freshDet == null || !freshDet.IsValid || !freshDet.IsTargetable || LootAndInteractTask.IsStateMachineActivated(freshDet);
                        bool spawnsOrSnapCleared = HasLiveHostilesNearRemnant(encCenter, 95f);
                        if (!spawnsOrSnapCleared && LokiPoe.InstanceInfo.Expedition.TryGetSnapshot(out var settleSnap) && settleSnap?.Encounters != null)
                        {
                            var settleEnc = settleSnap.Encounters.FirstOrDefault(e => e != null && e.Index == enc.Index);
                            spawnsOrSnapCleared = settleEnc == null ||
                                                  (!settleEnc.CanPlaceExplosives &&
                                                   (settleEnc.PlacedExplosives == null || settleEnc.PlacedExplosives.Count == 0));
                        }
                        if (freshDetGoneOrActive && (spawnsOrSnapCleared || placedCount > 0))
                        {
                            detonatedNow = true;
                            break;
                        }
                    }
                }

                if (detonatedNow)
                {
                    _completedOrFailedClassicEncounters.Add(enc.Index);
                    _armedClassicEncounters.Remove(enc.Index);
                    if (encCenter != Vector2i.Zero && _detonatedClassicEncounterCenters.All(p => p.Distance(encCenter) > 15f))
                        _detonatedClassicEncounterCenters.Add(encCenter);
                    MapSessionStateStore.RecordClassicExpeditionResult(currentHash, encCenter, detonated: true);
                    _classicDetonatorInteractTries = 0;
                    _lastDetonatorPos = encCenter;
                    _lastDetonatorHash = currentHash;
                    _classicDetonationWaveSw.Restart();
                    _lastActivatedRemnantPos = encCenter;
                    _lastActivatedRemnantHash = currentHash;
                    _activeEncounterSw.Restart();
                    Log.InfoFormat("[ExpeditionRuneshapeTask] Expedition detonated near {0} — starting 8s fuse/blast settle & 150f wave clear gate!",
                        encCenter);
                    return false;
                }

                if (_classicDetonatorInteractTries >= 4)
                {
                    if (lastDetActivated && placedCount > 0)
                    {
                        Log.InfoFormat("[ExpeditionRuneshapeTask] ExpeditionDetonator activated with {0} placed charges near {1} despite snapshot lag — confirming detonation.",
                            placedCount, encCenter);
                        _completedOrFailedClassicEncounters.Add(enc.Index);
                        _armedClassicEncounters.Remove(enc.Index);
                        if (encCenter != Vector2i.Zero && _detonatedClassicEncounterCenters.All(p => p.Distance(encCenter) > 15f))
                            _detonatedClassicEncounterCenters.Add(encCenter);
                        MapSessionStateStore.RecordClassicExpeditionResult(currentHash, encCenter, detonated: true);
                        _classicDetonatorInteractTries = 0;
                        _lastDetonatorPos = encCenter;
                        _lastDetonatorHash = currentHash;
                        _classicDetonationWaveSw.Restart();
                        _lastActivatedRemnantPos = encCenter;
                        _lastActivatedRemnantHash = currentHash;
                        _activeEncounterSw.Restart();
                        return false;
                    }

                    Log.WarnFormat("[ExpeditionRuneshapeTask] ExpeditionDetonator did not activate after 4 tries near {0}; locking nearby Runeshape to prevent premature Phase 2.",
                        encCenter);
                    _classicDetonatorInteractTries = 0;
                    _armedClassicEncounters.Remove(enc.Index);
                    MarkClassicEncounterFailedZeroPlaced(enc.Index, encCenter);
                    return false;
                }
                return true;
            }

            // Failed placement with 0 placed explosives -> lock encounter AND nearby <= 250f Runeshapes so Phase 2 never unlocks on an un-detonated site!
            if (failCount >= 6 || triedAndNoCandidates)
            {
                if (LokiPoe.InGameState.ExplosivePlacementUi.IsPlacementActive)
                {
                    await TryToggleExplosivePlacementAsync(false);
                }
                Log.WarnFormat("[ExpeditionRuneshapeTask] Classic Expedition encounter #{0} failed explosive placement (placed=0, fails={1}, noCandidates={2}); locking nearby Runeshapes.",
                    enc.Index, failCount, triedAndNoCandidates);
                MarkClassicEncounterFailedZeroPlaced(enc.Index, encCenter);
            }
            return false;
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
            SyncAreaHash(currentHash);

            // If NpcDialogUi or RewardUi is open, let NpcDialogTask handle it first
            if (LokiPoe.InGameState.NpcDialogUi.IsOpened || LokiPoe.InGameState.RewardUi.IsOpened)
                return false;

            // Strict 2-Phase Expedition -> Runeshape Sequencing:
            // Phase 1 (Explosive Placement, Detonation & Wave Clear) MUST run before Phase 2 (RuneshapeConbinationsUi / ShatterorCollect),
            // because PoE2 Runes of Aldur remnants inside an Expedition site cannot complete until the explosive chain detonates and waves clear!
            Vector2i myPos = LokiPoe.MyPosition;

            // Yield Expedition/Runeshapes during active timed Delirium Mirror or Travel-Node BossRush so we push straight to the Map Boss
            if (AtlasProgressionService.IsBossRushSprintActive())
            {
                if (LokiPoe.InGameState.RuneshapeConbinationsUi.IsOpened)
                {
                    await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.RuneshapeConbinationsUi.IsOpened, 250, 1, "ExpeditionRuneshapeTask.DeliriumBossRushClose");
                    return true;
                }
                return false;
            }

            // Yield to an untouched Delirium Mirror right near spawn (<= 120f) so LootAndInteractTask walks through it BEFORE Expedition starts
            bool placementUiActiveNow = false;
            try { placementUiActiveNow = LokiPoe.InGameState.ExplosivePlacementUi.IsPlacementActive; } catch { }
            if (!placementUiActiveNow)
            {
                bool hasUntouchedNearbyMirror = false;
                try
                {
                    hasUntouchedNearbyMirror = LokiPoe.ObjectManager.Objects.Any(o =>
                        o != null && o.IsValid && o.Distance <= 120f &&
                        LootAndInteractTask.IsDeliriumMirrorInitiator(o) &&
                        !LootAndInteractTask.IsDeliriumMirrorInteracted(o) &&
                        !LootAndInteractTask.IsPoiCompletedOrBlacklisted(o.Id, o.Position));
                }
                catch { }
                if (hasUntouchedNearbyMirror)
                    return false;
            }

            if (IsClassicPostDetonationWaveActive(currentHash, myPos, out _))
            {
                if (LokiPoe.InGameState.RuneshapeConbinationsUi.IsOpened)
                {
                    await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.RuneshapeConbinationsUi.IsOpened, 250, 1, "ExpeditionRuneshapeTask.WaveClearClose");
                    return true;
                }
                return false;
            }

            bool placementUiEnabled = false;
            try { placementUiEnabled = LokiPoe.InGameState.ExplosivePlacementUi.IsEnabled; } catch { }
            LokiPoe.InstanceInfo.Expedition.Snapshot expSnap = null;
            LokiPoe.InstanceInfo.Expedition.Encounter phase1Enc = null;
            var nearbyRuneshapePositions = new List<Vector2i>();
            try
            {
                foreach (var o in LokiPoe.ObjectManager.Objects)
                {
                    if (!IsRuneshapeWorldObject(o) || o.Distance > 160f || IsRemnantCompletedOrBlacklisted(o.Id, o.Position))
                        continue;
                    nearbyRuneshapePositions.Add(o.Position);
                }
            }
            catch { }

            try
            {
                if (LokiPoe.InstanceInfo.Expedition.TryGetSnapshot(out expSnap) &&
                    expSnap != null &&
                    expSnap.AreaHash == currentHash)
                {
                    if (expSnap.Encounters != null)
                    {
                        var gateInfos = expSnap.Encounters
                            .Where(e => e != null)
                            .Select(e => new ClassicEncounterGateInfo(
                                e.Index,
                                e.DetonatorPosition,
                                e.ChainStartPosition,
                                e.CanPlaceExplosives,
                                e.PlacedExplosives?.Count ?? 0,
                                _completedOrFailedClassicEncounters.Contains(e.Index),
                                _failedZeroPlacedClassicEncounters.Contains(e.Index)))
                            .ToList();
                        SyncClassicDetonations(currentHash, gateInfos);
                        if (IsClassicPostDetonationWaveActive(currentHash, myPos, out _))
                        {
                            if (LokiPoe.InGameState.RuneshapeConbinationsUi.IsOpened)
                            {
                                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.RuneshapeConbinationsUi.IsOpened, 250, 1, "ExpeditionRuneshapeTask.WaveClearSyncClose");
                                return true;
                            }
                            return false;
                        }
                    }

                    bool IsQualifyingPhase1(LokiPoe.InstanceInfo.Expedition.Encounter e)
                    {
                        if (e == null ||
                            _completedOrFailedClassicEncounters.Contains(e.Index) ||
                            _failedZeroPlacedClassicEncounters.Contains(e.Index))
                            return false;
                        if (!e.CanPlaceExplosives && (e.PlacedExplosives == null || e.PlacedExplosives.Count == 0))
                            return false;
                        if (placementUiEnabled)
                            return true;
                        if (IsWithinGate(e.DetonatorPosition, e.ChainStartPosition, myPos, RuneshapeExpeditionGateRadius))
                            return true;
                        return nearbyRuneshapePositions.Any(rp =>
                            IsWithinGate(e.DetonatorPosition, e.ChainStartPosition, rp, RuneshapeExpeditionGateRadius));
                    }

                    if (IsQualifyingPhase1(expSnap.CurrentEncounter))
                    {
                        phase1Enc = expSnap.CurrentEncounter;
                    }
                    else if (expSnap.Encounters != null)
                    {
                        phase1Enc = expSnap.Encounters
                            .Where(IsQualifyingPhase1)
                            .OrderBy(e => (e.DetonatorPosition != Vector2i.Zero ? e.DetonatorPosition : e.ChainStartPosition).Distance(myPos))
                            .FirstOrDefault();
                    }
                }
            }
            catch { }

            if (phase1Enc != null)
            {
                return await HandleClassicExpeditionPhase1Async(expSnap, phase1Enc, placementUiEnabled, currentHash, myPos);
            }

            // Shared proximity gate: even if ExplosivePlacementUi hasn't enabled yet or CurrentEncounter isn't populated,
            // lock any Runeshape within 250f of an un-detonated/active/failed Classic Expedition and steer to its Detonator!
            bool hasRuneshapeUi = LokiPoe.InGameState.RuneshapeConbinationsUi.IsOpened;
            Vector2i detTarget = Vector2i.Zero;
            bool blockedByGate = IsRuneshapeBlockedByExpedition(myPos, out detTarget);
            if (!blockedByGate || detTarget == Vector2i.Zero)
            {
                foreach (var rp in nearbyRuneshapePositions.OrderBy(p => p.Distance(myPos)))
                {
                    if (IsRuneshapeBlockedByExpedition(rp, out Vector2i rpDetTarget))
                    {
                        blockedByGate = true;
                        if (rpDetTarget != Vector2i.Zero)
                        {
                            detTarget = rpDetTarget;
                            break;
                        }
                    }
                }
            }

            if (blockedByGate)
            {
                if (hasRuneshapeUi)
                {
                    Log.Info("[ExpeditionRuneshapeTask] Closing RuneshapeConbinationsUi — Runeshape is locked by nearby Classic Expedition.");
                    await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.RuneshapeConbinationsUi.IsOpened, 250, 1, "ExpeditionRuneshapeTask.GateCloseRuneshape");
                    return true;
                }

                if (detTarget != Vector2i.Zero)
                {
                    if (HasLiveHostilesNearRemnant(myPos, 35f))
                        return false;

                    if (myPos.Distance(detTarget) > 22f)
                    {
                        _classicApproachWaitSw.Reset();
                        _classicApproachWaitTarget = Vector2i.Zero;
                        Vector2i detWalk = ExilePather.IsWalkable(detTarget)
                            ? detTarget
                            : ExilePather.FastWalkablePositionFor(detTarget, 25, true);
                        if (detWalk == Vector2i.Zero) detWalk = detTarget;
                        if (!_classicLockLogSw.IsRunning || _classicLockLogSw.ElapsedMilliseconds >= 4000)
                        {
                            _classicLockLogSw.Restart();
                            Log.InfoFormat("[ExpeditionRuneshapeTask] Runeshape locked by nearby Classic Expedition — navigating to Detonator @ {0} (dist={1:F0}f) first.",
                                detTarget, myPos.Distance(detTarget));
                        }
                        bool moved = PlayerMoverManager.Current != null && PlayerMoverManager.Current.MoveTowards(detWalk);
                        if (!moved)
                        {
                            _classicEncounterFailCounts.TryGetValue(-1, out int approachFails);
                            _classicEncounterFailCounts[-1] = approachFails + 1;
                            if (approachFails + 1 >= 6)
                            {
                                _classicEncounterFailCounts[-1] = 0;
                                MarkClassicEncounterFailedZeroPlaced(-1, detTarget);
                            }
                            return false;
                        }
                        _classicEncounterFailCounts[-1] = 0;
                        await Coroutine.Sleep(50);
                        return true;
                    }

                    if (!_classicApproachWaitSw.IsRunning || _classicApproachWaitTarget.Distance(detTarget) > 20f)
                    {
                        _classicApproachWaitTarget = detTarget;
                        _classicApproachWaitSw.Restart();
                    }
                    if (_classicApproachWaitSw.ElapsedMilliseconds < 5000)
                    {
                        await Coroutine.Sleep(150);
                        return true;
                    }
                    Log.WarnFormat("[ExpeditionRuneshapeTask] Reached Detonator @ {0} with no active Phase 1 encounter/UI after 5s; locking nearby Runeshape.",
                        detTarget);
                    MarkClassicEncounterFailedZeroPlaced(-1, detTarget);
                    return false;
                }

                return false;
            }

            // Phase 2: Only process Runeshape / Runes of Aldur if Runeshape UI is opened or an unblacklisted ExpeditionRemnant is nearby!
            bool hasNearbyRemnant = LokiPoe.ObjectManager.Objects.Any(o =>
                o is ExpeditionRemnant rem && rem.IsValid &&
                rem.Distance <= (GetRemnantActivatedStage(rem) >= 1 ? 180f : 130f) &&
                !IsRemnantCompletedOrBlacklisted(rem.Id, rem.Position) &&
                !IsRuneshapeBlockedByExpedition(rem.Position, out _));
            if (!hasRuneshapeUi && !hasNearbyRemnant)
                return false;

            if (LokiPoe.InGameState.CheckPointUi.IsOpened ||
                LokiPoe.InGameState.TutorialUi.IsOpened ||
                LokiPoe.InGameState.InstanceManagerUi.IsOpened)
            {
                Log.Info("[ExpeditionRuneshapeTask] Closing blocking UI via CloseBlockingWindows.");
                await Coroutines.CloseBlockingWindows();
                await Coroutine.Sleep(150);
                return true;
            }

            // 1. If RuneshapeConbinationsUi is currently open, select an enabled recipe
            if (LokiPoe.InGameState.RuneshapeConbinationsUi.IsOpened)
            {
                if (_throttleSw.ElapsedMilliseconds < 300)
                    return true;

                // Look for nearby unblacklisted remnant FIRST so we can bound combine cycles
                var nearbyRemnant = LokiPoe.ObjectManager.Objects
                    .OfType<ExpeditionRemnant>()
                    .Where(r => r != null && r.IsValid && r.Distance <= 35f &&
                                !IsRemnantCompletedOrBlacklisted(r.Id, r.Position) &&
                                !IsRuneshapeBlockedByExpedition(r.Position, out _))
                    .OrderBy(r => r.Distance)
                    .FirstOrDefault();

                if (nearbyRemnant == null)
                {
                    _orphanRuneshapeUiAttempts++;
                    if (_orphanRuneshapeUiAttempts >= 2)
                    {
                        Log.Warn("[ExpeditionRuneshapeTask] RuneshapeConbinationsUi open with no eligible remnant <= 35f; closing UI cleanly.");
                        await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.RuneshapeConbinationsUi.IsOpened, 250, 1, "ExpeditionRuneshapeTask.OrphanClose");
                        _orphanRuneshapeUiAttempts = 0;
                    }
                    _throttleSw.Restart();
                    return true;
                }

                _orphanRuneshapeUiAttempts = 0;
                MarkPoiInteraction();
                int combineTries = _remnantCombineAttempts.TryGetValue(nearbyRemnant.Id, out int prevCombine) ? prevCombine + 1 : 1;
                _remnantCombineAttempts[nearbyRemnant.Id] = combineTries;
                if (combineTries > 5)
                {
                    Log.WarnFormat("[ExpeditionRuneshapeTask] Remnant '{0}' (Id={1}) exceeded 5 Runeshape combine cycles; closing UI and blacklisting to prevent loop.",
                        nearbyRemnant.Name, nearbyRemnant.Id);
                    await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.RuneshapeConbinationsUi.IsOpened, 250, 1, "ExpeditionRuneshapeTask.CombineCap");
                    _completedOrBlacklistedRemnantIds.Add(nearbyRemnant.Id);
                    LootAndInteractTask.MarkObjectBlacklisted(nearbyRemnant.Id, nearbyRemnant.Position);
                    MapSessionStateStore.RecordCompletedRemnant(currentHash, nearbyRemnant.Id, nearbyRemnant.Position);
                    _throttleSw.Restart();
                    return true;
                }

                var recipes = LokiPoe.InGameState.RuneshapeConbinationsUi.Recipes;
                var enabledRecipe = recipes?
                    .Where(r => r != null && r.IsEnabled)
                    .OrderByDescending(ScoreRuneshapeRecipe)
                    .FirstOrDefault();
                if (enabledRecipe != null)
                {
                    int recipeScore = ScoreRuneshapeRecipe(enabledRecipe);
                    Log.InfoFormat("[ExpeditionRuneshapeTask] Selecting highest-scored enabled Runeshape recipe '{0}' (Reward: {1}, Count: {2}, GemLvl: {3}, Score: {4}, CombineTry={5}/5).",
                        enabledRecipe.Reward,
                        enabledRecipe.RewardInfo?.GenericItem ?? "Standard",
                        enabledRecipe.RewardInfo?.Count ?? 1,
                        enabledRecipe.RewardInfo?.GemLevel ?? 0,
                        recipeScore,
                        combineTries);
                    enabledRecipe.Click();
                    _throttleSw.Restart();
                    await Coroutine.Sleep(350);
                }

                // If still open after clicking, safely close panel via UiEscapeGuard
                if (LokiPoe.InGameState.RuneshapeConbinationsUi.IsOpened)
                {
                    Log.Info("[ExpeditionRuneshapeTask] Closing RuneshapeConbinationsUi via Escape.");
                    await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.RuneshapeConbinationsUi.IsOpened, 250, 1, "ExpeditionRuneshapeTask");
                    _throttleSw.Restart();
                }

                // Priority 1: Check for build-bricking downside or low-tier recipe eligible for Liquid Verisium reroll!
                if (HasMustAvoidExpeditionDownside(nearbyRemnant, out string brickMod))
                {
                    if (nearbyRemnant.CanReroll && !_rerolledRemnantIds.Contains(nearbyRemnant.Id))
                    {
                        _rerolledRemnantIds.Add(nearbyRemnant.Id);
                        Log.WarnFormat("[ExpeditionRuneshapeTask] Remnant Id={0} has build-bricking downside '{1}' — calling Reroll() with Liquid Verisium!",
                            nearbyRemnant.Id, brickMod);
                        nearbyRemnant.Reroll();
                        await Coroutine.Sleep(400);
                        return true;
                    }

                    Log.WarnFormat("[ExpeditionRuneshapeTask] Blacklisting Remnant Id={0} due to un-rerollable build-bricking downside '{1}'.",
                        nearbyRemnant.Id, brickMod);
                    _completedOrBlacklistedRemnantIds.Add(nearbyRemnant.Id);
                    LootAndInteractTask.MarkObjectBlacklisted(nearbyRemnant.Id, nearbyRemnant.Position);
                    MapSessionStateStore.RecordCompletedRemnant(currentHash, nearbyRemnant.Id, nearbyRemnant.Position);
                    return true;
                }

                int bestScore = enabledRecipe != null ? ScoreRuneshapeRecipe(enabledRecipe) : 0;
                if (bestScore < 200 && nearbyRemnant.CanReroll && !_rerolledRemnantIds.Contains(nearbyRemnant.Id))
                {
                    _rerolledRemnantIds.Add(nearbyRemnant.Id);
                    Log.InfoFormat("[ExpeditionRuneshapeTask] Low-tier Runeshape reward (Score={0} < 200) on Remnant Id={1} and CanReroll=true; calling Reroll() for higher tier!",
                        bestScore, nearbyRemnant.Id);
                    nearbyRemnant.Reroll();
                    await Coroutine.Sleep(400);
                    return true;
                }

                Log.InfoFormat("[ExpeditionRuneshapeTask] Triggering CombineRunes on Remnant '{0}' (Id={1}, combineTry={2}/5).",
                    nearbyRemnant.Name, nearbyRemnant.Id, combineTries);
                _lastActivatedRemnantPos = nearbyRemnant.Position;
                _lastActivatedRemnantHash = currentHash;
                _activeEncounterSw.Restart();
                try { nearbyRemnant.CombineRunes(); } catch { }

                for (int w = 0; w < 5; w++)
                {
                    await Coroutine.Sleep(160);
                    if (nearbyRemnant.IsValid && nearbyRemnant.Ui != null && nearbyRemnant.Ui.IsVisible)
                        break;
                }

                if (nearbyRemnant.IsValid)
                {
                    int postCombineStage = GetRemnantActivatedStage(nearbyRemnant);
                    bool postCombineUiVis = nearbyRemnant.Ui != null && nearbyRemnant.Ui.IsVisible;
                    Log.InfoFormat("[ExpeditionRuneshapeTask] Post-CombineRunes state for Id={0}: stage={1}, uiVisible={2}, dist={3:F1}.",
                        nearbyRemnant.Id, postCombineStage, postCombineUiVis, nearbyRemnant.Distance);
                }

                // Single-click the Hammer (Child[2]) if visible after rune socket animation; ONLY call ShatterorCollect() as fallback when actionBtn is unavailable!
                if (nearbyRemnant.IsValid && nearbyRemnant.Ui != null && nearbyRemnant.Ui.IsVisible)
                {
                    if (nearbyRemnant.Distance > 16f)
                    {
                        MarkPoiInteraction();
                        PlayerMoverManager.Current?.MoveTowards(nearbyRemnant.Position);
                        await Coroutine.Sleep(50);
                        return true;
                    }

                    await Coroutines.FinishCurrentAction(true);
                    if (nearbyRemnant.IsValid && nearbyRemnant.Ui != null && nearbyRemnant.Ui.IsVisible)
                    {
                        var actionBtn = nearbyRemnant.Ui.GetChildAtIndex(2);
                        if (actionBtn != null && actionBtn.IsVisible)
                        {
                            MarkPoiInteraction();
                            var clickPos = actionBtn.CenterClickLocation();
                            Log.InfoFormat("[ExpeditionRuneshapeTask] Clicking post-combine Hammer button (Child[2]) at {0} to start Runic wave!", clickPos);
                            MouseManager.SetMousePosition(clickPos, false);
                            await Coroutine.Sleep(80);
                            MouseManager.ClickLMB(clickPos.X, clickPos.Y);
                            await Coroutine.Sleep(150);
                        }
                        else
                        {
                            try { nearbyRemnant.ShatterorCollect(); } catch { }
                        }
                        _activeEncounterSw.Restart();
                        await Coroutine.Sleep(250);
                    }
                }

                return true;
            }

            // 2. Look for nearby ExpeditionRemnant in world (excluding completed/blacklisted or Expedition-blocked remnants to prevent click-loop!)
            var remnant = LokiPoe.ObjectManager.Objects
                .OfType<ExpeditionRemnant>()
                .Where(r => r != null && r.IsValid &&
                            r.Distance <= (GetRemnantActivatedStage(r) >= 1 ? 180f : 130f) &&
                            !IsRemnantCompletedOrBlacklisted(r.Id, r.Position) &&
                            !IsRuneshapeBlockedByExpedition(r.Position, out _))
                .OrderBy(r => r.Distance)
                .FirstOrDefault();

            if (remnant != null)
            {
                int stage = GetRemnantActivatedStage(remnant);
                int prevStage = _remnantLastStage.TryGetValue(remnant.Id, out int ps) ? ps : -1;
                _remnantLastStage[remnant.Id] = stage;
                if (prevStage >= 0 && stage > prevStage)
                {
                    // Stage advanced -> reset interaction attempt budget!
                    _remnantAttempts[remnant.Id] = 0;
                    _remnantCloseNoUiId = 0;
                    _remnantCloseNoUiSw.Reset();
                }

                // Priority 1: Guard against build-bricking Expedition downsides before combining (stage == 0)
                if (stage == 0 && HasMustAvoidExpeditionDownside(remnant, out string brickDownside))
                {
                    if (remnant.CanReroll && !_rerolledRemnantIds.Contains(remnant.Id))
                    {
                        _rerolledRemnantIds.Add(remnant.Id);
                        Log.WarnFormat("[ExpeditionRuneshapeTask] Remnant '{0}' (Id={1}) has build-bricking downside '{2}' — rerolling via Liquid Verisium!",
                            remnant.Name, remnant.Id, brickDownside);
                        remnant.Reroll();
                        await Coroutine.Sleep(400);
                        return true;
                    }

                    Log.WarnFormat("[ExpeditionRuneshapeTask] Skipping & blacklisting Remnant '{0}' (Id={1}) due to build-bricking downside '{2}'.",
                        remnant.Name, remnant.Id, brickDownside);
                    _completedOrBlacklistedRemnantIds.Add(remnant.Id);
                    LootAndInteractTask.MarkObjectBlacklisted(remnant.Id, remnant.Position);
                    MapSessionStateStore.RecordCompletedRemnant(currentHash, remnant.Id, remnant.Position);
                    return false;
                }

                var ui = remnant.Ui;
                bool uiVisible = ui != null && ui.IsVisible;
                if (uiVisible)
                {
                    _remnantCloseNoUiId = 0;
                    _remnantCloseNoUiSw.Reset();
                }

                // When stage >= 1 (runes already combined):
                // - During the active Runic monster wave, Ui.IsVisible is false -> yield to CombatTask WITHOUT blacklisting!
                // - Once hostiles are cleared and !uiVisible, walk back to <= 16f so rem.Ui renders and handle stage >= 6 / stage 1-5 fallbacks cleanly!
                if (stage >= 1)
                {
                    if (!uiVisible)
                    {
                        float hostileYieldRadius = stage >= 6 ? 95f : 45f;
                        if (HasLiveHostilesNearRemnant(remnant.Position, hostileYieldRadius) ||
                            (_activeEncounterSw.IsRunning && _activeEncounterSw.ElapsedMilliseconds < 6500))
                        {
                            _remnantCloseNoUiId = 0;
                            _remnantCloseNoUiSw.Reset();
                            return false; // Let CombatTask clear the Runic wave, then come back to Shatter/Collect!
                        }

                        if (stage <= 6 && remnant.Distance > 16f)
                        {
                            MarkPoiInteraction();
                            PlayerMoverManager.Current?.MoveTowards(remnant.Position);
                            await Coroutine.Sleep(40);
                            return true;
                        }

                        if (stage >= 7)
                        {
                            Log.InfoFormat("[ExpeditionRuneshapeTask] Verisium Remnant '{0}' (Id={1}, stage={2}) shattered & collected!",
                                remnant.Name, remnant.Id, stage);
                            _completedOrBlacklistedRemnantIds.Add(remnant.Id);
                            LootAndInteractTask.MarkObjectBlacklisted(remnant.Id, remnant.Position);
                            MapSessionStateStore.RecordCompletedRemnant(currentHash, remnant.Id, remnant.Position);
                            return false;
                        }

                        if (_remnantCloseNoUiId != remnant.Id || !_remnantCloseNoUiSw.IsRunning)
                        {
                            _remnantCloseNoUiId = remnant.Id;
                            _remnantCloseNoUiSw.Restart();
                        }

                        long closeNoUiMs = _remnantCloseNoUiSw.ElapsedMilliseconds;
                        if (stage == 6 && !_remnantShatterClickedIds.Contains(remnant.Id) && closeNoUiMs >= 1200)
                        {
                            MarkPoiInteraction();
                            _remnantShatterClickedIds.Add(remnant.Id);
                            Log.InfoFormat("[ExpeditionRuneshapeTask] Stage=6 with !uiVisible at dist={0:F1}; calling native ShatterorCollect() on Remnant Id={1}.",
                                remnant.Distance, remnant.Id);
                            try { remnant.ShatterorCollect(); } catch { }
                            await Coroutine.Sleep(350);
                            return true;
                        }

                        if ((stage >= 6 || _remnantShatterClickedIds.Contains(remnant.Id)) && closeNoUiMs >= 2600)
                        {
                            Log.InfoFormat("[ExpeditionRuneshapeTask] Verisium Remnant '{0}' (Id={1}, stage={2}) shattered & collected!",
                                remnant.Name, remnant.Id, stage);
                            _completedOrBlacklistedRemnantIds.Add(remnant.Id);
                            LootAndInteractTask.MarkObjectBlacklisted(remnant.Id, remnant.Position);
                            MapSessionStateStore.RecordCompletedRemnant(currentHash, remnant.Id, remnant.Position);
                            return false;
                        }

                        if (stage >= 1 && stage < 6 && closeNoUiMs >= 3500)
                        {
                            bool noUiHasRecipe = false;
                            try { noUiHasRecipe = remnant.EncounterData?.SelectedRecipe != null; } catch { }
                            if (stage >= 5 && !noUiHasRecipe)
                            {
                                Log.InfoFormat("[ExpeditionRuneshapeTask] Remnant '{0}' (Id={1}) is already stage={2} with !uiVisible and no recipe; marking completed.",
                                    remnant.Name, remnant.Id, stage);
                                _completedOrBlacklistedRemnantIds.Add(remnant.Id);
                                LootAndInteractTask.MarkObjectBlacklisted(remnant.Id, remnant.Position);
                                MapSessionStateStore.RecordCompletedRemnant(currentHash, remnant.Id, remnant.Position);
                                return false;
                            }

                            int noUiTries = _remnantAttempts.TryGetValue(remnant.Id, out int curNoUi) ? curNoUi + 1 : 1;
                            _remnantAttempts[remnant.Id] = noUiTries;
                            if (noUiTries > 6)
                            {
                                Log.WarnFormat("[ExpeditionRuneshapeTask] Remnant '{0}' (Id={1}, stage={2}) had !uiVisible after {3} fallback attempts; blacklisting.",
                                    remnant.Name, remnant.Id, stage, noUiTries);
                                _completedOrBlacklistedRemnantIds.Add(remnant.Id);
                                LootAndInteractTask.MarkObjectBlacklisted(remnant.Id, remnant.Position);
                                MapSessionStateStore.RecordCompletedRemnant(currentHash, remnant.Id, remnant.Position);
                                return false;
                            }

                            Log.InfoFormat("[ExpeditionRuneshapeTask] No-UI fallback try {0}/6 on Remnant Id={1}: stage={2}, hasSelectedRecipe={3}, dist={4:F1}.",
                                noUiTries, remnant.Id, stage, noUiHasRecipe, remnant.Distance);
                            MarkPoiInteraction();
                            if (noUiTries % 2 == 1)
                            {
                                try { remnant.ShatterorCollect(); } catch { }
                            }
                            else
                            {
                                try { remnant.CombineRunes(); } catch { }
                            }
                            _remnantCloseNoUiSw.Restart();
                            await Coroutine.Sleep(300);
                            return true;
                        }

                        await Coroutine.Sleep(120);
                        return true;
                    }
                }
                else
                {
                    // Stage 0: If the floating Runeshape UI is not visible yet, the tome is NOT active (speak to Farrow / encounter marker first)!
                    if (!uiVisible)
                        return false;
                }

                // Clear immediate melee hostiles before clicking UI buttons on the remnant
                if (HasLiveHostilesNearRemnant(remnant.Position, 28f))
                    return false;

                if (remnant.Distance > 14f)
                {
                    MarkPoiInteraction();
                    PlayerMoverManager.Current?.MoveTowards(remnant.Position);
                    await Coroutine.Sleep(40);
                    return true;
                }

                if (_throttleSw.ElapsedMilliseconds < 500)
                    return true;

                MarkPoiInteraction();
                int remTries = _remnantAttempts.TryGetValue(remnant.Id, out int curTries) ? curTries + 1 : 1;
                _remnantAttempts[remnant.Id] = remTries;
                _attempts++;

                if (remTries > 6)
                {
                    Log.WarnFormat("[ExpeditionRuneshapeTask] Remnant '{0}' (Id={1}, stage={2}) exceeded 6 interaction attempts; blacklisting to prevent click loop.",
                        remnant.Name, remnant.Id, stage);
                    _completedOrBlacklistedRemnantIds.Add(remnant.Id);
                    LootAndInteractTask.MarkObjectBlacklisted(remnant.Id, remnant.Position);
                    MapSessionStateStore.RecordCompletedRemnant(currentHash, remnant.Id, remnant.Position);
                    return false;
                }

                bool hasSelectedRecipe = false;
                try { hasSelectedRecipe = remnant.EncounterData?.SelectedRecipe != null; } catch { }

                await Coroutines.FinishCurrentAction(true);
                if (!remnant.IsValid)
                    return true;
                ui = remnant.Ui;

                if (stage == 0 || (stage <= 2 && !hasSelectedRecipe))
                {
                    if (remTries <= 2)
                    {
                        // Open recipe list (Child[0] / OpenRecipeList()) so RuneshapeConbinationsUi picks the best recipe and calls CombineRunes()!
                        Log.InfoFormat("[ExpeditionRuneshapeTask] Opening Runeshape recipe list on '{0}' (Id={1}, stage={2}, hasRecipe={3}, attempt={4}/6)...",
                            remnant.Name, remnant.Id, stage, hasSelectedRecipe, remTries);
                        try { remnant.OpenRecipeList(); } catch { }
                        await Coroutine.Sleep(250);

                        if (!LokiPoe.InGameState.RuneshapeConbinationsUi.IsOpened && ui != null && ui.IsVisible)
                        {
                            var recipeBtn = ui.GetChildAtIndex(0);
                            if (recipeBtn != null && recipeBtn.IsVisible && recipeBtn.Width > 5)
                            {
                                var rPos = recipeBtn.CenterClickLocation();
                                MouseManager.SetMousePosition(rPos, false);
                                await Coroutine.Sleep(80);
                                MouseManager.ClickLMB(rPos.X, rPos.Y);
                                await Coroutine.Sleep(280);
                            }
                        }
                    }
                    else if (remTries <= 4)
                    {
                        Log.InfoFormat("[ExpeditionRuneshapeTask] Calling native CombineRunes() on '{0}' (Id={1}, stage={2}, hasRecipe={3}, attempt={4}/6)...",
                            remnant.Name, remnant.Id, stage, hasSelectedRecipe, remTries);
                        try { remnant.CombineRunes(); } catch { }
                        await Coroutine.Sleep(250);
                    }
                    else
                    {
                        Log.InfoFormat("[ExpeditionRuneshapeTask] Calling native ShatterorCollect() fallback on '{0}' (Id={1}, stage={2}, hasRecipe={3}, attempt={4}/6)...",
                            remnant.Name, remnant.Id, stage, hasSelectedRecipe, remTries);
                        try { remnant.ShatterorCollect(); } catch { }
                        await Coroutine.Sleep(250);
                    }

                    _throttleSw.Restart();
                    return true;
                }
                else
                {
                    // Stage >= 1 (with selected recipe) or Stage >= 3: trigger wave OR shatter & collect Verisium Remnants!
                    // Never call CombineRunes() while stage < 6 && hasSelectedRecipe (it re-opens RuneshapeConbinationsUi).
                    _lastActivatedRemnantPos = remnant.Position;
                    _lastActivatedRemnantHash = currentHash;
                    _activeEncounterSw.Restart();

                    if (remTries == 3 || remTries == 4 || (remTries == 6 && stage < 6))
                    {
                        Log.InfoFormat("[ExpeditionRuneshapeTask] Calling native ShatterorCollect() on '{0}' (Id={1}, stage={2}, hasRecipe={3}, attempt={4}/6)...",
                            remnant.Name, remnant.Id, stage, hasSelectedRecipe, remTries);
                        if (stage >= 6)
                            _remnantShatterClickedIds.Add(remnant.Id);
                        try { remnant.ShatterorCollect(); } catch { }
                    }
                    else if (remTries == 5)
                    {
                        if (ui != null && ui.IsVisible && ui.Children != null)
                        {
                            string childSummary = string.Join(", ", ui.Children.Select((c, idx) =>
                                $"[{idx}]:vis={c?.IsVisible} {c?.Width}x{c?.Height} '{c?.Text}'"));
                            Log.InfoFormat("[ExpeditionRuneshapeTask] Remnant Id={0} stage={1} UI children before InteractWith fallback: {2}",
                                remnant.Id, stage, childSummary);
                        }
                        Log.InfoFormat("[ExpeditionRuneshapeTask] Trying Coroutines.InteractWith fallback on '{0}' (Id={1}, stage={2}, hasRecipe={3}, attempt=5/6)...",
                            remnant.Name, remnant.Id, stage, hasSelectedRecipe);
                        try { await Coroutines.InteractWith(remnant, false); } catch { }
                    }
                    else if (remTries == 6 && stage >= 6)
                    {
                        Log.InfoFormat("[ExpeditionRuneshapeTask] Calling native CombineRunes() post-wave shatter on '{0}' (Id={1}, stage={2}, hasRecipe={3}, attempt=6/6)...",
                            remnant.Name, remnant.Id, stage, hasSelectedRecipe);
                        _remnantShatterClickedIds.Add(remnant.Id);
                        try { remnant.CombineRunes(); } catch { }
                    }
                    else
                    {
                        var actionBtn = ui?.GetChildAtIndex(2);
                        if (actionBtn == null || !actionBtn.IsVisible)
                        {
                            var children = ui?.Children;
                            if (children != null)
                            {
                                for (int i = children.Count - 1; i >= 0; i--)
                                {
                                    if (children[i] != null && children[i].IsVisible && children[i].Width > 5)
                                    {
                                        actionBtn = children[i];
                                        break;
                                    }
                                }
                            }
                        }

                        if (actionBtn != null && actionBtn.IsVisible)
                        {
                            var clickPos = actionBtn.CenterClickLocation();
                            Log.InfoFormat("[ExpeditionRuneshapeTask] Clicking Hammer / ShatterorCollect button (Child[2]) at {0} on '{1}' (stage={2}, hasRecipe={3}, attempt={4}/6)...",
                                clickPos, remnant.Name, stage, hasSelectedRecipe, remTries);
                            if (stage >= 6)
                                _remnantShatterClickedIds.Add(remnant.Id);
                            MouseManager.SetMousePosition(clickPos, false);
                            await Coroutine.Sleep(80);
                            MouseManager.ClickLMB(clickPos.X, clickPos.Y);
                            await Coroutine.Sleep(250);
                        }
                        else
                        {
                            if (stage >= 6)
                                _remnantShatterClickedIds.Add(remnant.Id);
                            try { remnant.ShatterorCollect(); } catch { }
                        }
                    }

                    _throttleSw.Restart();
                    await Coroutine.Sleep(350);
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Scores an enabled Runeshape recipe using POE2Radar expedition2_recipes.json / RuneMonolithCatalog
        /// reward hierarchy so the bot prioritizes high-value currency and Uncut Spirit/Skill/Support Gems.
        /// </summary>
        public static int ScoreRuneshapeRecipe(LokiPoe.InGameState.RuneshapeConbinationsUi.RuneshapeRecipe recipe)
        {
            if (recipe == null || !recipe.IsEnabled)
                return -1;

            string rewardText = string.Empty;
            string genericItem = string.Empty;
            int count = 1;
            int gemLevel = 0;

            try { rewardText = recipe.Reward ?? string.Empty; } catch { }
            try
            {
                var info = recipe.RewardInfo;
                if (info != null)
                {
                    genericItem = info.GenericItem ?? string.Empty;
                    count = Math.Max(1, info.Count);
                    gemLevel = Math.Max(0, info.GemLevel);
                }
            }
            catch { }

            return ScoreRuneshapeRewardText(rewardText, genericItem, count, gemLevel);
        }

        public static int ScoreRuneshapeRewardText(string rewardText, string genericItem, int count = 1, int gemLevel = 0)
        {
            string combined = $"{rewardText} {genericItem}".Trim();
            if (string.IsNullOrWhiteSpace(combined))
                return 10;

            int score = 50;

            // Tier S: Jackpot Currency, Multi-Socket Jeweller's Orbs, & ExiledBot2 v0.11.0b Top Runeshape Boons / Sagas
            if (combined.Contains("Mirror", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Divine", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Hinekora", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Perfect Jeweller", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Greater Jeweller", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Olroth's Boon", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Vorana's Boon", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Uhtred's Boon", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Medved's Boon", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Aldur's Legacy", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Aldur's Saga", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Perfect Chaos Orb", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Perfect Exalted Orb", StringComparison.OrdinalIgnoreCase))
            {
                score = 1000;
            }
            // Tier A: High Trade & Crafting Currency + Named Runeshape Relics/Alloys (runeshape_rewards.txt)
            else if (combined.Contains("Exalted", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Chaos", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Gemcutter", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Vaal Orb", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Annulment", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Fracturing", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Omen", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Perfect Orb of Augmentation", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Astrid's Creativity", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Serle's Triumph", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Uhtred's Saga", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Masterwork Rune", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Celestial Alloy", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Cadigan's Epiphany", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Charging Rune", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Vision Rune", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Kolr's Hunt", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Sovereign Alloy", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Runic Alloy", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Adaptive Alloy", StringComparison.OrdinalIgnoreCase))
            {
                score = 650;
            }
            // Tier B: Uncut Spirit Gems + Runesmithing Fluxes, Alloys & Chase Runes
            else if (combined.Contains("Spirit Gem", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Uncut Spirit", StringComparison.OrdinalIgnoreCase))
            {
                score = 560 + (gemLevel * 10);
            }
            else if (combined.Contains("Flux", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Alloy", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Perfect Orb of Transmutation", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Rune of Foundations", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Warding Rune", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Greatwolf's Rune", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Thane Leld's Rune", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Saqawal's Rune", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Hedgewitch", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Farrul's Rune", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Fenumus' Rune", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Ancient Rune", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Uhtred's Sidereus", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Medved's Tending", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Medved's Saga", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Betrayal of Aldur", StringComparison.OrdinalIgnoreCase))
            {
                score = 520;
            }
            // Tier C: Uncut Skill & Support Gems
            else if (combined.Contains("Uncut Skill", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Uncut Support", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Skill Gem", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Support Gem", StringComparison.OrdinalIgnoreCase))
            {
                score = 460 + (gemLevel * 8);
            }
            // Tier D: Useful Campaign & Salvage Currency
            else if (combined.Contains("Regal", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Alchemy", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Artificer", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Lesser Jeweller", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Chance", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Arcanist", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Glassblower", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Armourer", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Blacksmith", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Currency", StringComparison.OrdinalIgnoreCase))
            {
                score = 360;
            }
            // Tier E: Runes, Soul Cores, Waystones, Trial Keys, Unique items
            else if (combined.Contains("Unique", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Soul Core", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Rune", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Waystone", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Tablet", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Relic", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Barya", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Ultimatum", StringComparison.OrdinalIgnoreCase))
            {
                score = 270;
            }
            // Tier F: Basic Orbs & Rare Gear
            else if (combined.Contains("Augmentation", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Transmutation", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Rare", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Wand", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Sceptre", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Focus", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Jewellery", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Amulet", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Ring", StringComparison.OrdinalIgnoreCase))
            {
                score = 175;
            }
            // Tier G: Gold / Scrolls / Shards
            else if (combined.Contains("Gold", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Shard", StringComparison.OrdinalIgnoreCase) ||
                     combined.Contains("Scroll", StringComparison.OrdinalIgnoreCase))
            {
                score = 80;
            }

            score += Math.Min(Math.Max(0, count - 1) * 5, 45);
            return score;
        }
    }

    // =========================================================================
    // TASK 5: LootAndInteractTask â€” Campaign Loot, Checkpoints, Waypoints, Shrines
    // =========================================================================
}
