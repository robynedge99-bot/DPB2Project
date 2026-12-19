using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Dpb2Supervisor.Core.Models;

namespace Dpb2Supervisor.Core.State;

public enum RecoveryAction
{
    None,
    WaitStartup,
    SoftRestartBot,
    RestartDpb2,
    RestartAll,
    RecoverFromMenu,
    PauseAndEscalate
}

public sealed record SupervisorDecision(
    RecoveryAction Action,
    IncidentKind IncidentKind,
    string Reason);

/// <summary>
/// Pure, deterministic evaluator for DPB2 + PoE2 health snapshots.
/// </summary>
public sealed class SupervisorEvaluator
{
    private static readonly HashSet<string> WatchedOscillationUis = new(StringComparer.OrdinalIgnoreCase)
    {
        "InventoryUi",
        "StashUi",
        "WorldUi",
        "RewardUi",
        "SkillGemcuttingUi",
        "NPCBuyWindowUi",
        "NpcDialogUi",
        "CheckPointUi",
        "SkillGemPanelUi",
        "AtlasUi",
        "AtlasMapDeviceUi",
        "AtlasSkillsUi",
        "AtlasWarningDialog",
        "DisenchantUi"
    };

    private static readonly HashSet<string> ActiveTownWorkUis = new(StringComparer.OrdinalIgnoreCase)
    {
        "StashUi",
        "MerchantUI",
        "CurrencyExchangeUi",
        "ReforgingBenchUi",
        "InstillingUi",
        "NPCBuyWindowUi",
        "SkillGemcuttingUi",
        "SupportGemcuttingUi",
        "TheGenesisTreeUi",
        "NpcDialogUi",
        "RewardUi",
        "WorldUi",
        "AtlasUi",
        "AtlasMapDeviceUi",
        "AtlasSkillsUi",
        "DisenchantUi",
        "BattlefieldUi",
        "MissionsUi",
        "ItemContainerUi"
    };

    private static readonly HashSet<string> TacticalConquerorsUis = new(StringComparer.OrdinalIgnoreCase)
    {
        "BattlefieldUi",
        "MissionsUi",
        "ItemContainerUi"
    };

    public static bool IsAnyTacticalConquerorsUiOpen(IEnumerable<string>? openUis)
    {
        if (openUis == null) return false;
        foreach (var ui in openUis)
        {
            if (TacticalConquerorsUis.Contains(ui))
                return true;
        }
        return false;
    }

    private const double MicroJitterRadius = 8.0;
    private const double CombatPocketRadius = 35.0;

    private TimeSpan _stuckThreshold;
    private TimeSpan _townIdleStallThreshold;
    private TimeSpan _combatStallThreshold;
    private TimeSpan _mapDeviceStallThreshold;
    private TimeSpan _cursorStuckThreshold;
    private readonly TimeSpan _uiOscillationWindow;
    private readonly int _uiOscillationEdgeThreshold;
    private readonly TimeSpan _pingPongWindow;
    private readonly TimeSpan _mcpFreezeThreshold;

    private string _lastPosition = string.Empty;
    private bool _hasAnchor;
    private double _anchorX;
    private double _anchorY;
    private DateTime? _positionStuckSince;
    private bool _hasTownIdleAnchor;
    private double _townIdleAnchorX;
    private double _townIdleAnchorY;
    private DateTime? _townIdleSince;
    private bool _hasCombatAnchor;
    private double _combatAnchorX;
    private double _combatAnchorY;
    private DateTime? _combatStallSince;
    private DateTime? _mapDeviceOpenSince;
    private DateTime? _cursorStuckSince;
    private DateTime? _mcpUnresponsiveSince;
    private uint _lastAreaHash;
    private bool _botHasEverStarted;

    private readonly HashSet<string> _lastOpenWatchedUis = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Queue<DateTime>> _uiTransitions = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(double X, double Y, DateTime TimeUtc)> _pathHistory = new();

    public SupervisorEvaluator(
        int stuckThresholdSeconds = 40,
        int cursorStuckSeconds = 8,
        int uiOscillationWindowSeconds = 25,
        int uiOscillationEdgeThreshold = 10,
        int pingPongWindowSeconds = 20,
        int mcpFreezeSeconds = 35,
        int townIdleStallSeconds = 60,
        int combatStallSeconds = 90,
        int mapDeviceStallSeconds = 25)
    {
        _stuckThreshold = TimeSpan.FromSeconds(stuckThresholdSeconds);
        _townIdleStallThreshold = TimeSpan.FromSeconds(Math.Max(15, townIdleStallSeconds));
        _combatStallThreshold = TimeSpan.FromSeconds(Math.Max(20, combatStallSeconds));
        _mapDeviceStallThreshold = TimeSpan.FromSeconds(Math.Max(10, mapDeviceStallSeconds));
        _cursorStuckThreshold = TimeSpan.FromSeconds(cursorStuckSeconds);
        _uiOscillationWindow = TimeSpan.FromSeconds(Math.Max(5, uiOscillationWindowSeconds));
        _uiOscillationEdgeThreshold = Math.Max(4, uiOscillationEdgeThreshold);
        _pingPongWindow = TimeSpan.FromSeconds(Math.Max(10, pingPongWindowSeconds));
        _mcpFreezeThreshold = TimeSpan.FromSeconds(Math.Max(10, mcpFreezeSeconds));
    }

    public void Reconfigure(
        int stuckThresholdSeconds,
        int cursorStuckSeconds,
        int townIdleStallSeconds,
        int combatStallSeconds,
        int mapDeviceStallSeconds)
    {
        _stuckThreshold = TimeSpan.FromSeconds(Math.Max(5, stuckThresholdSeconds));
        _cursorStuckThreshold = TimeSpan.FromSeconds(Math.Max(2, cursorStuckSeconds));
        _townIdleStallThreshold = TimeSpan.FromSeconds(Math.Max(15, townIdleStallSeconds));
        _combatStallThreshold = TimeSpan.FromSeconds(Math.Max(20, combatStallSeconds));
        _mapDeviceStallThreshold = TimeSpan.FromSeconds(Math.Max(10, mapDeviceStallSeconds));
    }

    public void ResetTimers(bool resetBotStarted = false)
    {
        if (resetBotStarted)
        {
            _botHasEverStarted = false;
        }
        _lastPosition = string.Empty;
        _hasAnchor = false;
        _anchorX = 0;
        _anchorY = 0;
        _positionStuckSince = null;
        _hasTownIdleAnchor = false;
        _townIdleAnchorX = 0;
        _townIdleAnchorY = 0;
        _townIdleSince = null;
        _hasCombatAnchor = false;
        _combatAnchorX = 0;
        _combatAnchorY = 0;
        _combatStallSince = null;
        _mapDeviceOpenSince = null;
        _cursorStuckSince = null;
        _mcpUnresponsiveSince = null;
        _lastOpenWatchedUis.Clear();
        _uiTransitions.Clear();
        _pathHistory.Clear();
    }

    public SupervisorDecision Evaluate(
        HealthSnapshot? snapshot,
        bool poeRunning,
        bool dpbRunning,
        DateTime utcNow)
    {
        if (!poeRunning)
        {
            ResetTimers(resetBotStarted: true);
            return new SupervisorDecision(
                RecoveryAction.RestartAll,
                IncidentKind.ProcessCrashed,
                "PathOfExile.exe is not running.");
        }

        if (!dpbRunning)
        {
            ResetTimers(resetBotStarted: true);
            return new SupervisorDecision(
                RecoveryAction.RestartDpb2,
                IncidentKind.ProcessCrashed,
                "DreamPoeBot.exe is not running.");
        }

        if (snapshot == null)
        {
            if (_botHasEverStarted)
            {
                _mcpUnresponsiveSince ??= utcNow;
                if (utcNow - _mcpUnresponsiveSince.Value > _mcpFreezeThreshold)
                {
                    _mcpUnresponsiveSince = null;
                    return new SupervisorDecision(
                        RecoveryAction.RestartDpb2,
                        IncidentKind.McpUnresponsive,
                        $"DPBMcpEval /health unresponsive for > {_mcpFreezeThreshold.TotalSeconds:F0}s while DreamPoeBot.exe is running.");
                }
            }

            return new SupervisorDecision(
                RecoveryAction.WaitStartup,
                IncidentKind.McpUnresponsive,
                "Waiting for DPBMcpEval /health response.");
        }

        _mcpUnresponsiveSince = null;

        if (snapshot.BotRunning)
        {
            _botHasEverStarted = true;
        }

        if (snapshot.IsAreaLoadingStateActive || snapshot.IsLoadingStateActive)
        {
            _positionStuckSince = utcNow;
            _pathHistory.Clear();
            return new SupervisorDecision(RecoveryAction.None, IncidentKind.None, "Area loading.");
        }

        if (!snapshot.InGame && snapshot.ProcessHookEnabled)
        {
            ResetTimers();
            string screen = snapshot.IsSelectCharacterStateActive ? "Character Selection" : "Login";
            return new SupervisorDecision(
                RecoveryAction.RecoverFromMenu,
                IncidentKind.DisconnectOrMenu,
                $"Game is at {screen} screen; triggering auto-login / character enter.");
        }

        if (snapshot.InGame && !snapshot.ProcessHookEnabled && _botHasEverStarted)
        {
            return new SupervisorDecision(
                RecoveryAction.RestartAll,
                IncidentKind.HookLost,
                "ProcessHookManager.IsEnabled is false while in game.");
        }

        if (snapshot.InGame && !snapshot.BotRunning && _botHasEverStarted)
        {
            return new SupervisorDecision(
                RecoveryAction.SoftRestartBot,
                IncidentKind.BotStopped,
                "BotManager.IsRunning became false unexpectedly while in game.");
        }

        if (snapshot.IsDead)
        {
            _hasAnchor = false;
            _positionStuckSince = null;
            _hasCombatAnchor = false;
            _combatStallSince = null;
            _pathHistory.Clear();
            return new SupervisorDecision(
                RecoveryAction.None,
                IncidentKind.PlayerDead,
                "Player is dead; awaiting respawn or loop-breaker check.");
        }

        if (snapshot.PausedGame)
        {
            _positionStuckSince = utcNow;
            _hasTownIdleAnchor = false;
            _townIdleSince = null;
            _hasCombatAnchor = false;
            _combatStallSince = null;
            _mapDeviceOpenSince = null;
            _cursorStuckSince = null;
            _pathHistory.Clear();
            _uiTransitions.Clear();
            _lastOpenWatchedUis.Clear();
            return new SupervisorDecision(
                RecoveryAction.None,
                IncidentKind.None,
                "Game simulation paused.");
        }

        if (snapshot.AreaHash != 0 && snapshot.AreaHash != _lastAreaHash)
        {
            _lastAreaHash = snapshot.AreaHash;
            _hasAnchor = false;
            _positionStuckSince = utcNow;
            _hasTownIdleAnchor = false;
            _townIdleSince = null;
            _hasCombatAnchor = false;
            _combatStallSince = null;
            _mapDeviceOpenSince = null;
            _pathHistory.Clear();
            _uiTransitions.Clear();
            _lastOpenWatchedUis.Clear();
        }

        // UI open/close oscillation check
        if (snapshot.InGame && snapshot.BotRunning)
        {
            var currentWatched = new HashSet<string>(
                snapshot.OpenUIs.Where(u => WatchedOscillationUis.Contains(u)),
                StringComparer.OrdinalIgnoreCase);

            foreach (var ui in WatchedOscillationUis)
            {
                bool wasOpen = _lastOpenWatchedUis.Contains(ui);
                bool isOpen = currentWatched.Contains(ui);
                if (wasOpen != isOpen)
                {
                    if (!_uiTransitions.TryGetValue(ui, out var queue))
                    {
                        queue = new Queue<DateTime>();
                        _uiTransitions[ui] = queue;
                    }
                    queue.Enqueue(utcNow);
                }
            }

            _lastOpenWatchedUis.Clear();
            foreach (var ui in currentWatched)
            {
                _lastOpenWatchedUis.Add(ui);
            }

            foreach (var kvp in _uiTransitions)
            {
                var q = kvp.Value;
                while (q.Count > 0 && utcNow - q.Peek() > _uiOscillationWindow)
                {
                    q.Dequeue();
                }

                // In Town/Hideout, PoE2 automatically opens/closes InventoryUi alongside Doryani, StashUi, Gemcutting, and MapDevice.
                int effectiveEdgeThreshold = (snapshot.IsTown && string.Equals(kvp.Key, "InventoryUi", StringComparison.OrdinalIgnoreCase))
                    ? Math.Max(_uiOscillationEdgeThreshold + 6, 12)
                    : _uiOscillationEdgeThreshold;
                if (q.Count >= effectiveEdgeThreshold)
                {
                    int flips = q.Count;
                    _uiTransitions.Clear();
                    return new SupervisorDecision(
                        RecoveryAction.SoftRestartBot,
                        IncidentKind.UiOscillation,
                        $"UI '{kvp.Key}' oscillated {flips} open/close transitions in {_uiOscillationWindow.TotalSeconds:F0}s in {snapshot.AreaName}.");
                }
            }
        }

        if (!string.Equals(snapshot.CursorItem, "None", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(snapshot.CursorItem))
        {
            _cursorStuckSince ??= utcNow;
            if (utcNow - _cursorStuckSince.Value > _cursorStuckThreshold)
            {
                _cursorStuckSince = null;
                return new SupervisorDecision(
                    RecoveryAction.SoftRestartBot,
                    IncidentKind.CursorItemStuck,
                    $"Cursor item '{snapshot.CursorItem}' stuck for > {_cursorStuckThreshold.TotalSeconds:F0}s.");
            }
        }
        else
        {
            _cursorStuckSince = null;
        }

        // Map Device Stall Ceiling (25s default): AtlasUi / AtlasMapDeviceUi left open without completing portal activation
        if (snapshot.InGame && snapshot.BotRunning &&
            (snapshot.OpenUIs.Contains("AtlasUi", StringComparer.OrdinalIgnoreCase) ||
             snapshot.OpenUIs.Contains("AtlasMapDeviceUi", StringComparer.OrdinalIgnoreCase)))
        {
            _mapDeviceOpenSince ??= utcNow;
            if (utcNow - _mapDeviceOpenSince.Value > _mapDeviceStallThreshold)
            {
                _mapDeviceOpenSince = null;
                return new SupervisorDecision(
                    RecoveryAction.SoftRestartBot,
                    IncidentKind.MapDeviceStall,
                    $"AtlasUi / AtlasMapDeviceUi remained open in {snapshot.AreaName} for > {_mapDeviceStallThreshold.TotalSeconds:F0}s.");
            }
        }
        else
        {
            _mapDeviceOpenSince = null;
        }

        if (snapshot.InGame && !string.Equals(snapshot.Position, "None", StringComparison.OrdinalIgnoreCase))
        {
            bool inDialog = snapshot.OpenUIs.Contains("NpcDialogUi", StringComparer.OrdinalIgnoreCase) ||
                            snapshot.OpenUIs.Contains("RewardUi", StringComparer.OrdinalIgnoreCase);
            bool inTacticalOrDialogUi = inDialog || IsAnyTacticalConquerorsUiOpen(snapshot.OpenUIs);
            bool inCombat = !snapshot.IsTown && snapshot.NearbyHostiles > 0;
            bool hasCoords = TryParsePosition(snapshot.Position, out double posX, out double posY);

            // 1. Town Idle-Stall Ceiling (60s): only when in Town, BotRunning, RecentNoTasksRan, and no active crafting/stash/merchant/dialog UI open
            bool hasActiveTownWorkUi = snapshot.OpenUIs.Any(u => ActiveTownWorkUis.Contains(u));
            if (snapshot.IsTown && snapshot.BotRunning && snapshot.RecentNoTasksRan && !hasActiveTownWorkUi && hasCoords)
            {
                if (!_hasTownIdleAnchor)
                {
                    _townIdleAnchorX = posX;
                    _townIdleAnchorY = posY;
                    _hasTownIdleAnchor = true;
                    _townIdleSince = utcNow;
                }
                else
                {
                    double townDist = Math.Sqrt(Math.Pow(posX - _townIdleAnchorX, 2) + Math.Pow(posY - _townIdleAnchorY, 2));
                    if (townDist <= MicroJitterRadius)
                    {
                        _townIdleSince ??= utcNow;
                        if (utcNow - _townIdleSince.Value > _townIdleStallThreshold)
                        {
                            _townIdleSince = null;
                            _hasTownIdleAnchor = false;
                            return new SupervisorDecision(
                                RecoveryAction.SoftRestartBot,
                                IncidentKind.TownIdleStall,
                                $"Town idle-stall near {snapshot.Position} in {snapshot.AreaName} for > {_townIdleStallThreshold.TotalSeconds:F0}s (NoTasksRan & no crafting/stash/merchant UI open).");
                        }
                    }
                    else
                    {
                        _townIdleAnchorX = posX;
                        _townIdleAnchorY = posY;
                        _townIdleSince = utcNow;
                    }
                }
            }
            else
            {
                _hasTownIdleAnchor = false;
                _townIdleSince = null;
            }

            // 2. Combat-Stall Ceiling (90s): when fighting in the field within a <= 35f pocket for > 90s
            if (inCombat && snapshot.BotRunning && !inTacticalOrDialogUi && hasCoords)
            {
                if (!_hasCombatAnchor)
                {
                    _combatAnchorX = posX;
                    _combatAnchorY = posY;
                    _hasCombatAnchor = true;
                    _combatStallSince = utcNow;
                }
                else
                {
                    double combatDist = Math.Sqrt(Math.Pow(posX - _combatAnchorX, 2) + Math.Pow(posY - _combatAnchorY, 2));
                    if (combatDist <= CombatPocketRadius)
                    {
                        _combatStallSince ??= utcNow;
                        if (utcNow - _combatStallSince.Value > _combatStallThreshold)
                        {
                            _combatStallSince = null;
                            _hasCombatAnchor = false;
                            return new SupervisorDecision(
                                RecoveryAction.SoftRestartBot,
                                IncidentKind.CombatStall,
                                $"Combat stalled near {snapshot.Position} in {snapshot.AreaName} ({snapshot.NearbyHostiles} hostiles) for > {_combatStallThreshold.TotalSeconds:F0}s.");
                        }
                    }
                    else
                    {
                        _combatAnchorX = posX;
                        _combatAnchorY = posY;
                        _combatStallSince = utcNow;
                    }
                }
            }
            else
            {
                _hasCombatAnchor = false;
                _combatStallSince = null;
            }

            // 3. Field PositionStuck (40s default): strictly gated on non-dialog, non-town, non-combat state
            if (!inTacticalOrDialogUi && !snapshot.IsTown && !inCombat)
            {
                if (hasCoords)
                {
                    if (!_hasAnchor)
                    {
                        _anchorX = posX;
                        _anchorY = posY;
                        _hasAnchor = true;
                        _lastPosition = snapshot.Position;
                        _positionStuckSince = utcNow;
                    }
                    else
                    {
                        double distFromAnchor = Math.Sqrt(Math.Pow(posX - _anchorX, 2) + Math.Pow(posY - _anchorY, 2));
                        if (distFromAnchor <= MicroJitterRadius)
                        {
                            _positionStuckSince ??= utcNow;
                            if (utcNow - _positionStuckSince.Value > _stuckThreshold)
                            {
                                _positionStuckSince = null;
                                _hasAnchor = false;
                                return new SupervisorDecision(
                                    RecoveryAction.SoftRestartBot,
                                    IncidentKind.PositionStuck,
                                    $"Player stuck near {snapshot.Position} (anchor {_anchorX:F0},{_anchorY:F0}, jitter <= {MicroJitterRadius:F0}f) in {snapshot.AreaName} for > {_stuckThreshold.TotalSeconds:F0}s.");
                            }
                        }
                        else
                        {
                            _anchorX = posX;
                            _anchorY = posY;
                            _lastPosition = snapshot.Position;
                            _positionStuckSince = utcNow;
                        }
                    }
                }
                else if (string.Equals(snapshot.Position, _lastPosition, StringComparison.Ordinal))
                {
                    _positionStuckSince ??= utcNow;
                    if (utcNow - _positionStuckSince.Value > _stuckThreshold)
                    {
                        _positionStuckSince = null;
                        return new SupervisorDecision(
                            RecoveryAction.SoftRestartBot,
                            IncidentKind.PositionStuck,
                            $"Player stuck at {snapshot.Position} in {snapshot.AreaName} for > {_stuckThreshold.TotalSeconds:F0}s.");
                    }
                }
                else
                {
                    _lastPosition = snapshot.Position;
                    _positionStuckSince = utcNow;
                }
            }
            else
            {
                _hasAnchor = false;
                _lastPosition = snapshot.Position;
                _positionStuckSince = utcNow;
            }

            // 4. Field Ping-pong / micro-orbit pathing check: strictly gated on non-dialog, non-town, non-combat state
            if (!inTacticalOrDialogUi && !snapshot.IsTown && !inCombat && snapshot.BotRunning && hasCoords)
            {
                _pathHistory.Add((posX, posY, utcNow));
                while (_pathHistory.Count > 0 && utcNow - _pathHistory[0].TimeUtc > _pingPongWindow)
                {
                    _pathHistory.RemoveAt(0);
                }

                if (_pathHistory.Count >= 6 && (utcNow - _pathHistory[0].TimeUtc).TotalSeconds >= 14.0)
                {
                    double totalPath = 0.0;
                    double minX = _pathHistory[0].X, maxX = _pathHistory[0].X;
                    double minY = _pathHistory[0].Y, maxY = _pathHistory[0].Y;

                    for (int i = 1; i < _pathHistory.Count; i++)
                    {
                        var prev = _pathHistory[i - 1];
                        var curr = _pathHistory[i];
                        totalPath += Math.Sqrt(Math.Pow(curr.X - prev.X, 2) + Math.Pow(curr.Y - prev.Y, 2));
                        if (curr.X < minX) minX = curr.X;
                        if (curr.X > maxX) maxX = curr.X;
                        if (curr.Y < minY) minY = curr.Y;
                        if (curr.Y > maxY) maxY = curr.Y;
                    }

                    var first = _pathHistory[0];
                    var last = _pathHistory[^1];
                    double netDisp = Math.Sqrt(Math.Pow(last.X - first.X, 2) + Math.Pow(last.Y - first.Y, 2));
                    double spanX = maxX - minX;
                    double spanY = maxY - minY;

                    if (totalPath >= 120.0 &&
                        spanX <= 160.0 &&
                        spanY <= 160.0 &&
                        (netDisp <= 45.0 || netDisp / totalPath <= 0.22))
                    {
                        _pathHistory.Clear();
                        return new SupervisorDecision(
                            RecoveryAction.SoftRestartBot,
                            IncidentKind.PingPongPathing,
                            $"Ping-pong pathing in {snapshot.AreaName}: traveled {totalPath:F0}f with {netDisp:F0}f net displacement ({spanX:F0}x{spanY:F0}f box).");
                    }
                }
            }
            else
            {
                _pathHistory.Clear();
            }
        }

        return new SupervisorDecision(RecoveryAction.None, IncidentKind.None, "Healthy");
    }

    public static bool TryParsePosition(string? pos, out double x, out double y)
    {
        x = 0;
        y = 0;
        if (string.IsNullOrWhiteSpace(pos))
        {
            return false;
        }

        string cleaned = pos.Trim().Trim('{', '}');
        var parts = cleaned.Split(',');
        if (parts.Length != 2)
        {
            return false;
        }

        return double.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out x) &&
               double.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out y);
    }
}
