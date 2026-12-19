using System;
using System.Collections.Generic;

namespace Dpb2Supervisor.Core.State;

/// <summary>
/// Manages exponential restart backoff and sliding-window loop-breaker thresholds.
/// </summary>
public sealed class RecoveryPolicy
{
    private readonly object _lock = new();
    private int[] _backoffSeconds;
    private TimeSpan _window;
    private int _maxCrashes;
    private int _maxDeaths;
    private readonly Queue<DateTime> _crashTimestamps = new();
    private readonly Queue<DateTime> _deathTimestamps = new();

    public bool IsLoopBreakerTripped
    {
        get { lock (_lock) { return _isLoopBreakerTripped; } }
    }
    private bool _isLoopBreakerTripped;

    public string? TripReason
    {
        get { lock (_lock) { return _tripReason; } }
    }
    private string? _tripReason;

    public int RecentCrashCount
    {
        get
        {
            lock (_lock)
            {
                Prune(_crashTimestamps, DateTime.UtcNow);
                return _crashTimestamps.Count;
            }
        }
    }

    public int RecentDeathCount
    {
        get
        {
            lock (_lock)
            {
                Prune(_deathTimestamps, DateTime.UtcNow);
                return _deathTimestamps.Count;
            }
        }
    }

    public RecoveryPolicy(int[] backoffSeconds, int windowMinutes, int maxCrashes, int maxDeaths)
    {
        _backoffSeconds = backoffSeconds.Length > 0 ? backoffSeconds : new[] { 10, 30, 60, 300 };
        _window = TimeSpan.FromMinutes(Math.Max(1, windowMinutes));
        _maxCrashes = Math.Max(1, maxCrashes);
        _maxDeaths = Math.Max(1, maxDeaths);
    }

    public void Reconfigure(int[] backoffSeconds, int windowMinutes, int maxCrashes, int maxDeaths)
    {
        lock (_lock)
        {
            _backoffSeconds = backoffSeconds is { Length: > 0 } ? backoffSeconds.ToArray() : new[] { 10, 30, 60, 300 };
            _window = TimeSpan.FromMinutes(Math.Max(1, windowMinutes));
            _maxCrashes = Math.Max(1, maxCrashes);
            _maxDeaths = Math.Max(1, maxDeaths);
        }
    }

    public TimeSpan GetBackoffDelay(int consecutiveFailures)
    {
        if (consecutiveFailures <= 0)
        {
            return TimeSpan.Zero;
        }

        lock (_lock)
        {
            int index = Math.Min(consecutiveFailures - 1, _backoffSeconds.Length - 1);
            return TimeSpan.FromSeconds(_backoffSeconds[index]);
        }
    }

    public bool RecordCrash(DateTime utcNow)
    {
        lock (_lock)
        {
            Prune(_crashTimestamps, utcNow);
            _crashTimestamps.Enqueue(utcNow);
            if (_crashTimestamps.Count > _maxCrashes)
            {
                _isLoopBreakerTripped = true;
                _tripReason = $"Crash loop detected: {_crashTimestamps.Count} crashes in {_window.TotalMinutes:F0}m.";
            }

            return _isLoopBreakerTripped;
        }
    }

    public bool RecordDeath(DateTime utcNow)
    {
        lock (_lock)
        {
            Prune(_deathTimestamps, utcNow);
            _deathTimestamps.Enqueue(utcNow);
            if (_deathTimestamps.Count > _maxDeaths)
            {
                _isLoopBreakerTripped = true;
                _tripReason = $"Death loop detected: {_deathTimestamps.Count} deaths in {_window.TotalMinutes:F0}m.";
            }

            return _isLoopBreakerTripped;
        }
    }

    public void Reset()
    {
        lock (_lock)
        {
            _crashTimestamps.Clear();
            _deathTimestamps.Clear();
            _isLoopBreakerTripped = false;
            _tripReason = null;
        }
    }

    private void Prune(Queue<DateTime> queue, DateTime utcNow)
    {
        while (queue.Count > 0 && utcNow - queue.Peek() > _window)
        {
            queue.Dequeue();
        }
    }
}
