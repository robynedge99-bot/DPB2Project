using System;
using System.Collections.Generic;
using System.Linq;
using Dpb2Supervisor.Core.Models;

namespace Dpb2Supervisor.Core.State;

public sealed record PlayWindowDto(
    string Kind,
    DateTimeOffset StartUk,
    DateTimeOffset EndUk);

public sealed record PlayScheduleStatus(
    bool Enabled,
    ScheduleOverrideMode Mode,
    PlayScheduleState State,
    DateTimeOffset UkNow,
    string UkTimeZoneId,
    bool IsExtendedDay,
    DateTimeOffset? NextTransitionUk,
    PlayScheduleState? NextState,
    IReadOnlyList<PlayWindowDto> TodayWindows);

/// <summary>
/// UK-timezone (Europe/London / GMT Standard Time) randomized Play/Break/Sleep scheduler.
/// </summary>
public sealed class PlayScheduler
{
    private PlayScheduleConfig _config;
    private readonly Func<DateTimeOffset> _utcNowProvider;
    private readonly Random _random;
    private TimeZoneInfo _ukTimeZone;
    private readonly object _lock = new();
    private readonly Dictionary<DateOnly, List<(PlayScheduleState State, DateTimeOffset Start, DateTimeOffset End)>> _dailyCache = new();

    public PlayScheduler(
        PlayScheduleConfig config,
        Func<DateTimeOffset>? utcNowProvider = null,
        Random? random = null)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _utcNowProvider = utcNowProvider ?? (() => DateTimeOffset.UtcNow);
        _random = random ?? Random.Shared;
        _ukTimeZone = ResolveTimeZone(config.TimeZoneId);
    }

    public void Reconfigure(PlayScheduleConfig config)
    {
        if (config == null) return;
        lock (_lock)
        {
            _config = config;
            _ukTimeZone = ResolveTimeZone(config.TimeZoneId);
            _dailyCache.Clear();
        }
    }

    public PlayScheduleStatus GetStatus()
    {
        lock (_lock)
        {
            var ukNow = TimeZoneInfo.ConvertTime(_utcNowProvider(), _ukTimeZone);
            var today = DateOnly.FromDateTime(ukNow.DateTime);
            var yesterday = today.AddDays(-1);

            var todaySchedule = GetOrBuildDaySchedule(today);
            var yesterdaySchedule = GetOrBuildDaySchedule(yesterday);

            bool isExtended = IsExtendedDay(today);

            // Determine natural (Auto) state & next transition
            var allRelevant = yesterdaySchedule
                .Where(w => w.End > ukNow.AddHours(-1))
                .Concat(todaySchedule)
                .OrderBy(w => w.Start)
                .ToList();

            PlayScheduleState autoState = PlayScheduleState.Sleeping;
            DateTimeOffset? nextTransition = null;
            PlayScheduleState? nextState = null;

            var active = allRelevant.FirstOrDefault(w => ukNow >= w.Start && ukNow < w.End);
            if (active != default)
            {
                autoState = active.State;
                nextTransition = active.End;
                var following = allRelevant.FirstOrDefault(w => w.Start >= active.End);
                nextState = following != default && following.Start == active.End
                    ? following.State
                    : PlayScheduleState.Sleeping;
            }
            else
            {
                autoState = PlayScheduleState.Sleeping;
                var upcoming = allRelevant.FirstOrDefault(w => w.Start > ukNow);
                if (upcoming != default)
                {
                    nextTransition = upcoming.Start;
                    nextState = upcoming.State;
                }
                else
                {
                    var tomorrow = today.AddDays(1);
                    var tomorrowSchedule = GetOrBuildDaySchedule(tomorrow);
                    if (tomorrowSchedule.Count > 0)
                    {
                        nextTransition = tomorrowSchedule[0].Start;
                        nextState = tomorrowSchedule[0].State;
                    }
                }
            }

            PlayScheduleState effectiveState;
            if (!_config.Enabled || _config.Mode == ScheduleOverrideMode.ForcePlay)
            {
                effectiveState = PlayScheduleState.Playing;
            }
            else if (_config.Mode == ScheduleOverrideMode.ForceSleep)
            {
                effectiveState = PlayScheduleState.Sleeping;
            }
            else
            {
                effectiveState = autoState;
            }

            var windows = todaySchedule
                .Select(w => new PlayWindowDto(w.State.ToString(), w.Start, w.End))
                .ToList();

            return new PlayScheduleStatus(
                _config.Enabled,
                _config.Mode,
                effectiveState,
                ukNow,
                _ukTimeZone.Id,
                isExtended,
                nextTransition,
                nextState,
                windows);
        }
    }

    public void SetOverride(ScheduleOverrideMode mode)
    {
        lock (_lock)
        {
            _config.Mode = mode;
        }
    }

    public void RerollToday()
    {
        lock (_lock)
        {
            var ukNow = TimeZoneInfo.ConvertTime(_utcNowProvider(), _ukTimeZone);
            var today = DateOnly.FromDateTime(ukNow.DateTime);
            _dailyCache.Remove(today);
            GetOrBuildDaySchedule(today);
        }
    }

    private List<(PlayScheduleState State, DateTimeOffset Start, DateTimeOffset End)> GetOrBuildDaySchedule(DateOnly date)
    {
        if (_dailyCache.TryGetValue(date, out var cached))
            return cached;

        // Prune old days to keep cache bounded
        var cutoff = date.AddDays(-3);
        foreach (var oldKey in _dailyCache.Keys.Where(k => k < cutoff).ToList())
        {
            _dailyCache.Remove(oldKey);
        }

        bool extended = IsExtendedDay(date);

        DateTimeOffset wake = JitteredUkTime(date, extended ? 8 : 8, extended ? 0 : 30);
        DateTimeOffset break1Start = JitteredUkTime(date, extended ? 13 : 12, extended ? 0 : 45);
        int break1DurMin = _random.Next(extended ? 30 : 35, extended ? 51 : 56);
        DateTimeOffset break1End = break1Start.AddMinutes(break1DurMin).AddSeconds(_random.Next(1, 60));

        DateTimeOffset break2Start = JitteredUkTime(date, extended ? 18 : 18, extended ? 30 : 15);
        int break2DurMin = _random.Next(extended ? 35 : 40, extended ? 56 : 66);
        DateTimeOffset break2End = break2Start.AddMinutes(break2DurMin).AddSeconds(_random.Next(1, 60));

        DateTimeOffset sleep = extended
            ? JitteredUkTime(date.AddDays(1), 1, 15)
            : JitteredUkTime(date, 23, 0);

        // Ensure monotonic ordering
        if (break1Start <= wake.AddMinutes(30)) break1Start = wake.AddMinutes(_random.Next(120, 180));
        if (break1End <= break1Start) break1End = break1Start.AddMinutes(35);
        if (break2Start <= break1End.AddMinutes(30)) break2Start = break1End.AddMinutes(_random.Next(120, 180));
        if (break2End <= break2Start) break2End = break2Start.AddMinutes(40);
        if (sleep <= break2End.AddMinutes(30)) sleep = break2End.AddMinutes(_random.Next(120, 180));

        // Enforce optional daily active Playing cap by expanding break windows evenly,
        // preserving wake time, sleep time (including extended post-midnight end), and non-:00 seconds.
        if (_config.MaxDailyPlayHours > 0)
        {
            var maxPlay = TimeSpan.FromHours(Math.Min(24.0, _config.MaxDailyPlayHours));
            var totalPlay = (break1Start - wake) + (break2Start - break1End) + (sleep - break2End);
            if (totalPlay > maxPlay)
            {
                var excess = totalPlay - maxPlay;
                var extraPerBreak = TimeSpan.FromTicks(excess.Ticks / 2);
                var halfPlayShift = TimeSpan.FromTicks(extraPerBreak.Ticks / 2);

                var newBreak1Start = break1Start - halfPlayShift;
                var newBreak1End = newBreak1Start + (break1End - break1Start) + extraPerBreak;
                var newBreak2Start = break2Start - halfPlayShift;
                var newBreak2End = newBreak2Start + (break2End - break2Start) + (excess - extraPerBreak);

                // Keep seconds non-:00 after integer division
                if (newBreak1Start.Second == 0) newBreak1Start = newBreak1Start.AddSeconds(17);
                if (newBreak1End.Second == 0) newBreak1End = newBreak1End.AddSeconds(23);
                if (newBreak2Start.Second == 0) newBreak2Start = newBreak2Start.AddSeconds(19);
                if (newBreak2End.Second == 0) newBreak2End = newBreak2End.AddSeconds(29);

                // Guard against degenerate overlap when cap is very small
                if (newBreak1Start > wake && newBreak1End > newBreak1Start &&
                    newBreak2Start > newBreak1End && newBreak2End > newBreak2Start && sleep > newBreak2End)
                {
                    break1Start = newBreak1Start;
                    break1End = newBreak1End;
                    break2Start = newBreak2Start;
                    break2End = newBreak2End;
                }
            }
        }

        var schedule = new List<(PlayScheduleState State, DateTimeOffset Start, DateTimeOffset End)>
        {
            (PlayScheduleState.Playing, wake, break1Start),
            (PlayScheduleState.Break, break1Start, break1End),
            (PlayScheduleState.Playing, break1End, break2Start),
            (PlayScheduleState.Break, break2Start, break2End),
            (PlayScheduleState.Playing, break2End, sleep)
        };

        _dailyCache[date] = schedule;
        return schedule;
    }

    private DateTimeOffset JitteredUkTime(DateOnly date, int hour, int minute)
    {
        int minJ = Math.Max(0, _config.MinJitterMinutes);
        int maxJ = Math.Max(minJ, _config.MaxJitterMinutes);
        int magnitude = _random.Next(minJ, maxJ + 1);
        int sign = _random.Next(0, 2) == 0 ? -1 : 1;
        int sec = _random.Next(1, 60); // Never :00 exact

        var baseLocal = date.ToDateTime(new TimeOnly(hour, minute, 0));
        var jitteredLocal = baseLocal.AddMinutes(sign * magnitude).AddSeconds(sec);

        // Handle DST invalid/ambiguous times safely
        if (_ukTimeZone.IsInvalidTime(jitteredLocal))
            jitteredLocal = jitteredLocal.AddHours(1);

        var offset = _ukTimeZone.GetUtcOffset(jitteredLocal);
        return new DateTimeOffset(jitteredLocal, offset);
    }

    private static bool IsExtendedDay(DateOnly date)
    {
        return date.DayOfWeek is DayOfWeek.Friday or DayOfWeek.Saturday or DayOfWeek.Sunday;
    }

    private static TimeZoneInfo ResolveTimeZone(string configuredId)
    {
        if (string.Equals(configuredId?.Trim(), "Local", StringComparison.OrdinalIgnoreCase))
            return TimeZoneInfo.Local;
        if (string.Equals(configuredId?.Trim(), "UTC", StringComparison.OrdinalIgnoreCase))
            return TimeZoneInfo.Utc;

        foreach (var id in new[] { configuredId, "GMT Standard Time", "Europe/London" })
        {
            if (string.IsNullOrWhiteSpace(id)) continue;
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (TimeZoneNotFoundException)
            {
            }
            catch (InvalidTimeZoneException)
            {
            }
        }
        return TimeZoneInfo.Utc;
    }
}
