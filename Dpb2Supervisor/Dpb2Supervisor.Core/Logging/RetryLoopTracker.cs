using System;
using System.Collections.Generic;

namespace Dpb2Supervisor.Core.Logging;

/// <summary>
/// Detects repeated interaction retry loops (e.g. attempt=1/8..4/8) in INFO logs.
/// </summary>
public sealed class RetryLoopTracker
{
    private readonly int _threshold;
    private readonly TimeSpan _window;
    private readonly TimeSpan _cooldown;
    private readonly Queue<DateTime> _hits = new();
    private DateTime _cooldownUntil = DateTime.MinValue;

    public RetryLoopTracker(int threshold = 6, int windowSeconds = 30, int cooldownSeconds = 60)
    {
        _threshold = threshold;
        _window = TimeSpan.FromSeconds(windowSeconds);
        _cooldown = TimeSpan.FromSeconds(cooldownSeconds);
    }

    public bool RecordLine(string line, DateTime utcNow)
    {
        if (string.IsNullOrWhiteSpace(line) ||
            !line.Contains("attempt=", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        while (_hits.Count > 0 && utcNow - _hits.Peek() > _window)
        {
            _hits.Dequeue();
        }

        _hits.Enqueue(utcNow);

        if (_hits.Count >= _threshold && utcNow >= _cooldownUntil)
        {
            _hits.Clear();
            _cooldownUntil = utcNow.Add(_cooldown);
            return true;
        }

        return false;
    }
}
