using System;
using Dpb2Supervisor.Core.Models;
using Dpb2Supervisor.Core.State;
using Xunit;

namespace Dpb2Supervisor.Tests;

public sealed class PlaySchedulerTests
{
    [Fact]
    public void Weekday_Has_NonExact_Randomized_Windows_And_Breaks()
    {
        // Wednesday 2026-12-02 14:00 UTC
        var now = new DateTimeOffset(2026, 12, 2, 14, 0, 0, TimeSpan.Zero);
        var config = new PlayScheduleConfig { Enabled = true, Mode = ScheduleOverrideMode.Auto };
        var scheduler = new PlayScheduler(config, () => now, new Random(42));

        var status = scheduler.GetStatus();

        Assert.False(status.IsExtendedDay);
        Assert.Equal(5, status.TodayWindows.Count);
        Assert.All(status.TodayWindows, w =>
        {
            Assert.NotEqual(0, w.StartUk.Second);
            Assert.NotEqual(0, w.EndUk.Second);
            Assert.True(w.EndUk > w.StartUk);
        });
    }

    [Fact]
    public void Friday_And_Weekend_Are_Extended_Days()
    {
        // Friday 2026-12-04 12:00 UTC
        var fri = new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);
        var scheduler = new PlayScheduler(new PlayScheduleConfig(), () => fri, new Random(7));
        var status = scheduler.GetStatus();

        Assert.True(status.IsExtendedDay);
        // Last window should end after midnight (next day)
        var last = status.TodayWindows[^1];
        Assert.True(last.EndUk.Date > last.StartUk.Date);
    }

    [Fact]
    public void SetOverride_Forces_Play_Or_Sleep_And_Auto_Restores()
    {
        // 04:00 UTC on Wednesday -> normally Sleeping
        var now = new DateTimeOffset(2026, 12, 2, 4, 0, 0, TimeSpan.Zero);
        var scheduler = new PlayScheduler(new PlayScheduleConfig(), () => now, new Random(11));

        Assert.Equal(PlayScheduleState.Sleeping, scheduler.GetStatus().State);

        scheduler.SetOverride(ScheduleOverrideMode.ForcePlay);
        Assert.Equal(PlayScheduleState.Playing, scheduler.GetStatus().State);

        scheduler.SetOverride(ScheduleOverrideMode.ForceSleep);
        Assert.Equal(PlayScheduleState.Sleeping, scheduler.GetStatus().State);

        scheduler.SetOverride(ScheduleOverrideMode.Auto);
        Assert.Equal(PlayScheduleState.Sleeping, scheduler.GetStatus().State);
    }

    [Fact]
    public void RerollToday_Generates_New_Windows()
    {
        var now = new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
        var scheduler = new PlayScheduler(new PlayScheduleConfig(), () => now, new Random(99));

        var before = scheduler.GetStatus().TodayWindows[0].StartUk;
        scheduler.RerollToday();
        var after = scheduler.GetStatus().TodayWindows[0].StartUk;

        Assert.NotEqual(before, after);
    }

    [Theory]
    [InlineData(2026, 12, 2)] // Wednesday (standard)
    [InlineData(2026, 12, 4)] // Friday (extended)
    public void MaxDailyPlayHours_Caps_Active_Playing_Time_And_Preserves_Extended_End(int year, int month, int day)
    {
        var now = new DateTimeOffset(year, month, day, 12, 0, 0, TimeSpan.Zero);
        var config = new PlayScheduleConfig { Enabled = true, Mode = ScheduleOverrideMode.Auto, MaxDailyPlayHours = 12.0 };
        var scheduler = new PlayScheduler(config, () => now, new Random(123));

        var status = scheduler.GetStatus();
        double totalPlayHours = 0;
        foreach (var w in status.TodayWindows)
        {
            if (w.Kind == nameof(PlayScheduleState.Playing))
                totalPlayHours += (w.EndUk - w.StartUk).TotalHours;
        }

        Assert.True(totalPlayHours <= 12.02, $"Expected <= 12h active play, got {totalPlayHours:F2}h");
        Assert.Equal(5, status.TodayWindows.Count);
        Assert.All(status.TodayWindows, w => Assert.True(w.EndUk > w.StartUk));
        if (status.IsExtendedDay)
        {
            Assert.True(status.TodayWindows[^1].EndUk.Date > status.TodayWindows[^1].StartUk.Date);
        }
    }
}
