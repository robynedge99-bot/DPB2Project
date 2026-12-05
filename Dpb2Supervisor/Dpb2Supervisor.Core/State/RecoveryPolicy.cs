using System;
using System.Collections.Generic;

namespace Dpb2Supervisor.Core.State;

/// <summary>
/// Manages exponential restart backoff and sliding-window loop-breaker thresholds.
/// </summary>
public sealed class RecoveryPolicy
{
    private readonly int[] _backoffSeconds;
    private readonly TimeSpan _window;
    private readonly int _maxCrashes;
    private readonly int _maxDeaths;
    private readonly Queue<DateTime> _crashTimestamps = new();
    private readonly Queue<DateTime> _deathTimestamps = new();

    public bool IsLoopBreakerTripped { get; private set; }
    public string? TripReason { get; private set; }
    public int RecentCrashCount => _crashTimestamps.Count;
    public int RecentDeathCount => _deathTimestamps.Count;

    public RecoveryPolicy(int[] backoffSeconds, int windowMinutes, int maxCrashes, int maxDeaths)
    {
        _backoffSeconds = backoffSeconds.Length > 0 ? backoffSeconds : new[] { 10, 30, 60, 300 };
        _window = TimeSpan.FromMinutes(Math.Max(1, windowMinutes));
        _maxCrashes = Math.Max(1, maxCrashes);
        _maxDeaths = Math.Max(1, maxDeaths);
    }

    public TimeSpan GetBackoffDelay(int consecutiveFailures)
    {
        if (consecutiveFailures <= 0)
        {
            return TimeSpan.Zero;
        }

        int index = Math.Min(consecutiveFailures - 1, _backoffSeconds.Length - 1);
        return TimeSpan.FromSeconds(_backoffSeconds[index]);
    }

    public bool RecordCrash(DateTime utcNow)
    {
        Prune(_crashTimestamps, utcNow);
        _crashTimestamps.Enqueue(utcNow);
        if (_crashTimestamps.Count > _maxCrashes)
        {
            IsLoopBreakerTripped = true;
            TripReason = $"Crash loop detected: {_crashTimestamps.Count} crashes in {_window.TotalMinutes:F0}m.";
        }

        return IsLoopBreakerTripped;
    }

    public bool RecordDeath(DateTime utcNow)
    {
        Prune(_deathTimestamps, utcNow);
        _deathTimestamps.Enqueue(utcNow);
        if (_deathTimestamps.Count > _maxDeaths)
        {
            IsLoopBreakerTripped = true;
            TripReason = $"Death loop detected: {_deathTimestamps.Count} deaths in {_window.TotalMinutes:F0}m.";
        }

        return IsLoopBreakerTripped;
    }

    public void Reset()
    {
        _crashTimestamps.Clear();
        _deathTimestamps.Clear();
        IsLoopBreakerTripped = false;
        TripReason = null;
    }

    private void Prune(Queue<DateTime> queue, DateTime utcNow)
    {
        while (queue.Count > 0 && utcNow - queue.Peek() > _window)
        {
            queue.Dequeue();
        }
    }
}
