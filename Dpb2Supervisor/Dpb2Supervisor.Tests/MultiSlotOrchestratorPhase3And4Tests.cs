using Dpb2Supervisor.Core.Lifecycle;
using Dpb2Supervisor.Core.Models;
using Dpb2Supervisor.Core.Resources;
using Dpb2Supervisor.Core.State;

namespace Dpb2Supervisor.Tests;

public sealed class MultiSlotOrchestratorPhase3And4Tests
{
    [Fact]
    public void ResourceGovernor_NeverTrimsLeaderAndRespectsCooldownAndTransitionGuard()
    {
        var governor = new ResourceGovernor(TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(10));
        var now = DateTimeOffset.UtcNow;
        var pressure = new HostResourceSnapshot(32450, 2048, 42000, 49850, 7.6, 8.0, now);

        Assert.True(pressure.IsRamPressure);
        Assert.True(pressure.IsVramWarning);

        var leader = new SlotConfig { SlotId = "slot-1", Role = SlotRole.Leader };
        var follower = new SlotConfig { SlotId = "slot-2", Role = SlotRole.Follower };

        Assert.False(governor.EvaluateTrim(leader, pressure, false, null, null, now).ShouldTrim);
        Assert.False(governor.EvaluateTrim(follower, pressure, true, null, null, now).ShouldTrim);
        Assert.False(governor.EvaluateTrim(follower, pressure, false, now.AddSeconds(-5), null, now).ShouldTrim);
        Assert.False(governor.EvaluateTrim(follower, pressure, false, now.AddSeconds(-30), now.AddSeconds(-10), now).ShouldTrim);
        Assert.True(governor.EvaluateTrim(follower, pressure, false, now.AddSeconds(-30), now.AddSeconds(-20), now).ShouldTrim);
    }

    [Fact]
    public void ResourceGovernor_DefaultAffinityMapsLeaderToPCoresAndFollowersToECores()
    {
        Assert.Equal(0x0000FFFFUL, ResourceGovernor.GetDefaultAffinityMask(SlotRole.Leader));
        Assert.Equal(0x000F0000UL, ResourceGovernor.GetDefaultAffinityMask(SlotRole.Follower, 0));
        Assert.Equal(0xF0000000UL, ResourceGovernor.GetDefaultAffinityMask(SlotRole.TradeMule));
    }

    [Fact]
    public async Task LaunchSemaphore_EnforcesStaggerDelayBetweenLaunches()
    {
        using var sem = new LaunchSemaphore(maxConcurrentLaunches: 1, staggerDelay: TimeSpan.FromMilliseconds(80));

        using (await sem.AcquireAsync())
        {
        }

        var sw = System.Diagnostics.Stopwatch.StartNew();
        using (await sem.AcquireAsync())
        {
            sw.Stop();
        }

        Assert.True(sw.ElapsedMilliseconds >= 55, $"Expected stagger wait >= 55ms, got {sw.ElapsedMilliseconds}ms.");
    }

    [Fact]
    public void TeamCoordinator_HoldsFollowersWhenLeaderUnavailableAndResumesOnRecovery()
    {
        var coordinator = new TeamCoordinator();
        var slots = new[]
        {
            new SlotConfig { SlotId = "slot-1", Role = SlotRole.Leader, Enabled = true },
            new SlotConfig { SlotId = "slot-2", Role = SlotRole.Follower, Enabled = true },
            new SlotConfig { SlotId = "slot-3", Role = SlotRole.Follower, Enabled = true },
            new SlotConfig { SlotId = "trademule", Role = SlotRole.TradeMule, Enabled = true }
        };

        var crashStates = new Dictionary<string, SlotTeamState>
        {
            ["slot-1"] = SlotTeamState.Recovering,
            ["slot-2"] = SlotTeamState.Healthy,
            ["slot-3"] = SlotTeamState.Healthy,
            ["trademule"] = SlotTeamState.Healthy
        };

        var holdDirectives = coordinator.EvaluateTeam(slots, crashStates);
        Assert.Equal(2, holdDirectives.Count);
        Assert.All(holdDirectives, d => Assert.Equal(SlotTeamState.LeaderHold, d.TargetState));
        Assert.DoesNotContain(holdDirectives, d => d.SlotId == "trademule");

        var recoveredStates = new Dictionary<string, SlotTeamState>
        {
            ["slot-1"] = SlotTeamState.Healthy,
            ["slot-2"] = SlotTeamState.LeaderHold,
            ["slot-3"] = SlotTeamState.LeaderHold,
            ["trademule"] = SlotTeamState.Recovering
        };

        var resumeDirectives = coordinator.EvaluateTeam(slots, recoveredStates);
        Assert.Equal(2, resumeDirectives.Count);
        Assert.All(resumeDirectives, d => Assert.Equal(SlotTeamState.Healthy, d.TargetState));
        Assert.DoesNotContain(resumeDirectives, d => d.SlotId == "trademule");
    }
}
