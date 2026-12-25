using Dpb2Supervisor.Core.Models;

namespace Dpb2Supervisor.Core.State;

/// <summary>
/// Tier 2 team-level watchdog state for a slot.
/// </summary>
public enum SlotTeamState
{
    Healthy = 0,
    Recovering = 1,
    MenuRecovering = 2,
    Dead = 3,
    LeaderHold = 4,
    LoopBreakerTripped = 5
}

/// <summary>
/// Cross-slot coordination directive emitted by <see cref="TeamCoordinator"/>.
/// </summary>
public sealed record TeamDirective(string SlotId, SlotTeamState TargetState, string Reason);

/// <summary>
/// Tier 2 cross-slot watchdog matching blueprint §7.3:
/// - Leader in Recovering / MenuRecovering / Dead -> Followers enter LeaderHold.
/// - Leader returns Healthy -> Followers resume from LeaderHold.
/// - Follower or TradeMule failure remains strictly isolated to that slot.
/// </summary>
public sealed class TeamCoordinator
{
    public IReadOnlyList<TeamDirective> EvaluateTeam(
        IReadOnlyList<SlotConfig> slots,
        IReadOnlyDictionary<string, SlotTeamState> currentStates)
    {
        ArgumentNullException.ThrowIfNull(slots);
        ArgumentNullException.ThrowIfNull(currentStates);

        var directives = new List<TeamDirective>();
        var leader = slots.FirstOrDefault(s => s.Enabled && s.Role == SlotRole.Leader);
        if (leader is null)
            return directives;

        SlotTeamState leaderState = currentStates.TryGetValue(leader.SlotId, out var ls)
            ? ls
            : SlotTeamState.Healthy;

        bool leaderUnavailable = leaderState is SlotTeamState.Recovering
            or SlotTeamState.MenuRecovering
            or SlotTeamState.Dead
            or SlotTeamState.LoopBreakerTripped;

        foreach (var slot in slots)
        {
            if (!slot.Enabled || slot.Role != SlotRole.Follower)
                continue;

            SlotTeamState slotState = currentStates.TryGetValue(slot.SlotId, out var fs)
                ? fs
                : SlotTeamState.Healthy;

            if (leaderUnavailable && slotState == SlotTeamState.Healthy)
            {
                directives.Add(new TeamDirective(
                    slot.SlotId,
                    SlotTeamState.LeaderHold,
                    $"Leader '{leader.SlotId}' is {leaderState}; holding follower."));
            }
            else if (!leaderUnavailable && slotState == SlotTeamState.LeaderHold)
            {
                directives.Add(new TeamDirective(
                    slot.SlotId,
                    SlotTeamState.Healthy,
                    $"Leader '{leader.SlotId}' recovered; resuming follower."));
            }
        }

        return directives;
    }
}
