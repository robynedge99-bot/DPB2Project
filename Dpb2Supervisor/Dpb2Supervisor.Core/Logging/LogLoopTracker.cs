using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Dpb2Supervisor.Core.Logging;

public sealed record LogLoopMatch(
    string Signature,
    int Count,
    double WindowSeconds,
    string SampleLine);

/// <summary>
/// Detects tight repeated warning, task, or action log cycles after normalizing coordinates, IDs, and numbers.
/// </summary>
public sealed class LogLoopTracker
{
    private static readonly Regex PrefixRegex = new(
        @"^\d{4}-\d{2}-\d{2}\s+\d{2}:\d{2}:\d{2}(?:,\d+)?\s+\[\d+\]\s+(?:INFO|DEBUG|WARN|ERROR)\s+\S+\s+-\s+",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex CoordsRegex = new(
        @"\{-?\d+(?:\.\d+)?,\s*-?\d+(?:\.\d+)?\}",
        RegexOptions.Compiled);

    private static readonly Regex KeyValueIdRegex = new(
        @"\b(Id|AreaHash|dist|hp|close|attempt)=[0-9A-Fa-fx\.]+",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex NumberRegex = new(
        @"\b-?\d+(?:\.\d+)?\b",
        RegexOptions.Compiled);

    private readonly double _windowSeconds;
    private readonly TimeSpan _cooldown;
    private readonly int _priorityThreshold;
    private readonly int _generalThreshold;
    private readonly Dictionary<string, Queue<DateTime>> _hitsBySig = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTime> _cooldowns = new(StringComparer.Ordinal);
    private int _recordCalls;

    public LogLoopTracker(
        double windowSeconds = 15.0,
        int priorityThreshold = 6,
        int generalThreshold = 10,
        int cooldownSeconds = 60)
    {
        _windowSeconds = Math.Max(3.0, windowSeconds);
        _priorityThreshold = Math.Max(2, priorityThreshold);
        _generalThreshold = Math.Max(_priorityThreshold, generalThreshold);
        _cooldown = TimeSpan.FromSeconds(Math.Max(5, cooldownSeconds));
    }

    public static string NormalizeSignature(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return string.Empty;
        }

        string s = PrefixRegex.Replace(line.Trim(), string.Empty);
        s = CoordsRegex.Replace(s, "{#,#}");
        s = KeyValueIdRegex.Replace(s, "$1=#");
        s = NumberRegex.Replace(s, "#");
        return s.Trim();
    }

    private static bool IsBenignHeartbeatOrCombat(string line)
    {
        return line.Contains("[NearbyAlert]", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("[Academy] Player position", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("[MoverTelemetry]", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("Started Spacebar Sprint", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("Stopped Spacebar Sprint", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("Applied Contagion", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("Combo Essence Drain", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("Boss/Rare Essence Drain", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("Cast Unearth", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("Cast Frost Bomb", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("Cast Entangle", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("Cast Bone Blast", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("Deployed Dark Effigy", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("Culling Strike", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("Orbiting Unique Boss", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("Proactive Boss Kiting", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("Triggered Convalescence", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("[ForbiddenRitesRoutine] Cursed ", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("[FlaskAndDefenseTask] Used Life Flask", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("[FlaskAndDefenseTask] Used Mana Flask", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("[FlaskAndDefenseTask] Activated Convalescence", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("[FinishCurrentAction]", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("Discovered GroundLoot", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("[MechanicTracker] Discovered ", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("[MechanicTracker] Completed ", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("[MechanicTracker] Arrived at ", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("Escorting free-roaming Azmeri Wisp", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("frontier waypoints for AreaHash", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("ThirdPartyLoader -", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("Logger - Resetting ", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("[InjectKeyEvent", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("Seeking unactivated Waypoint", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("Yielding combat to LootAndInteractTask", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("[LootAndInteractTask] Moving to ", StringComparison.OrdinalIgnoreCase) ||
               (line.Contains("[LootAndInteractTask] Looting ", StringComparison.OrdinalIgnoreCase) &&
                line.Contains("try=1/", StringComparison.OrdinalIgnoreCase)) ||
               line.Contains("CoroutineStoppedException", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("(recovering)", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("BotManager - [Stop]", StringComparison.OrdinalIgnoreCase) ||
               (line.Contains("Suppressing", StringComparison.OrdinalIgnoreCase) &&
                line.Contains("exception", StringComparison.OrdinalIgnoreCase)) ||
               (line.Contains("CoroutineUnhandledException", StringComparison.OrdinalIgnoreCase) &&
                line.Contains("NormalTermination", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsEvadeLoopLine(string line)
    {
        return line.Contains("Evading ground hazard", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("Stepping off dangerous ground", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPriorityLoopLine(string line)
    {
        return line.Contains(" WARN ", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("Stuck detected", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("remained on cursor", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("did not open after UseItem", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("ConfirmOperation result: None", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("Selecting Caravan destination", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("Interacting with Desert Map", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("cleared directional blocks", StringComparison.OrdinalIgnoreCase);
    }

    public LogLoopMatch? RecordLine(string line, DateTime utcNow)
    {
        if (string.IsNullOrWhiteSpace(line) || IsBenignHeartbeatOrCombat(line))
        {
            return null;
        }

        string sig = NormalizeSignature(line);
        if (string.IsNullOrWhiteSpace(sig))
        {
            return null;
        }

        var window = TimeSpan.FromSeconds(_windowSeconds);
        if ((++_recordCalls % 100 == 0) || _hitsBySig.Count > 256)
        {
            PruneExpired(utcNow, window);
        }

        if (!_hitsBySig.TryGetValue(sig, out var queue))
        {
            queue = new Queue<DateTime>();
            _hitsBySig[sig] = queue;
        }

        while (queue.Count > 0 && utcNow - queue.Peek() > window)
        {
            queue.Dequeue();
        }

        queue.Enqueue(utcNow);

        int threshold = IsPriorityLoopLine(line)
            ? _priorityThreshold
            : (IsEvadeLoopLine(line) ? Math.Max(_generalThreshold + 4, 14) : _generalThreshold);
        if (queue.Count >= threshold)
        {
            if (_cooldowns.TryGetValue(sig, out var until) && utcNow < until)
            {
                return null;
            }

            int count = queue.Count;
            queue.Clear();
            _cooldowns[sig] = utcNow.Add(_cooldown);
            return new LogLoopMatch(sig, count, _windowSeconds, line);
        }

        return null;
    }

    private void PruneExpired(DateTime utcNow, TimeSpan window)
    {
        List<string>? deadHits = null;
        foreach (var kvp in _hitsBySig)
        {
            var q = kvp.Value;
            while (q.Count > 0 && utcNow - q.Peek() > window)
                q.Dequeue();
            if (q.Count == 0)
                (deadHits ??= new List<string>()).Add(kvp.Key);
        }
        if (deadHits != null)
        {
            foreach (var k in deadHits)
                _hitsBySig.Remove(k);
        }

        List<string>? deadCooldowns = null;
        foreach (var kvp in _cooldowns)
        {
            if (utcNow >= kvp.Value)
                (deadCooldowns ??= new List<string>()).Add(kvp.Key);
        }
        if (deadCooldowns != null)
        {
            foreach (var k in deadCooldowns)
                _cooldowns.Remove(k);
        }
    }
}
