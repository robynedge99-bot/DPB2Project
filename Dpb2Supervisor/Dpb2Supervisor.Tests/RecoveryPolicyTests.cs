using System;
using Dpb2Supervisor.Core.State;
using Xunit;

namespace Dpb2Supervisor.Tests;

public class RecoveryPolicyTests
{
    [Fact]
    public void GetBackoffDelay_EscalatesAndCapsAtMax()
    {
        var policy = new RecoveryPolicy(new[] { 10, 30, 60, 300 }, windowMinutes: 10, maxCrashes: 3, maxDeaths: 5);

        Assert.Equal(TimeSpan.FromSeconds(10), policy.GetBackoffDelay(1));
        Assert.Equal(TimeSpan.FromSeconds(30), policy.GetBackoffDelay(2));
        Assert.Equal(TimeSpan.FromSeconds(60), policy.GetBackoffDelay(3));
        Assert.Equal(TimeSpan.FromSeconds(300), policy.GetBackoffDelay(4));
        Assert.Equal(TimeSpan.FromSeconds(300), policy.GetBackoffDelay(10));
    }

    [Fact]
    public void RecordCrash_TripsLoopBreakerAfterThresholdWithinWindow()
    {
        var policy = new RecoveryPolicy(new[] { 10, 30, 60, 300 }, windowMinutes: 10, maxCrashes: 3, maxDeaths: 5);
        var t0 = new DateTime(2026, 11, 14, 9, 0, 0, DateTimeKind.Utc);

        Assert.False(policy.RecordCrash(t0));
        Assert.False(policy.RecordCrash(t0.AddMinutes(1)));
        Assert.False(policy.RecordCrash(t0.AddMinutes(2)));
        Assert.True(policy.RecordCrash(t0.AddMinutes(3)));
        Assert.True(policy.IsLoopBreakerTripped);
    }

    [Fact]
    public void RecordDeath_ExpiresOldEventsOutsideWindow()
    {
        var policy = new RecoveryPolicy(new[] { 10, 30, 60, 300 }, windowMinutes: 10, maxCrashes: 3, maxDeaths: 2);
        var t0 = new DateTime(2026, 11, 14, 9, 0, 0, DateTimeKind.Utc);

        Assert.False(policy.RecordDeath(t0));
        Assert.False(policy.RecordDeath(t0.AddMinutes(1)));
        // 12 minutes later, earlier deaths have expired.
        Assert.False(policy.RecordDeath(t0.AddMinutes(12)));
    }
}
