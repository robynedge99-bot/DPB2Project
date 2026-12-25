using Dpb2Supervisor.Core.Models;

namespace Dpb2Supervisor.Core.Resources;

/// <summary>
/// Snapshot of host memory, commit charge, and VRAM pressure for resource governance decisions.
/// </summary>
public sealed record HostResourceSnapshot(
    long TotalPhysicalRamMiB,
    long FreePhysicalRamMiB,
    long CommitTotalMiB,
    long CommitLimitMiB,
    double DedicatedVramUsedGiB,
    double DedicatedVramTotalGiB,
    DateTimeOffset CapturedAtUtc)
{
    public double CommitPercent =>
        CommitLimitMiB > 0 ? Math.Clamp((double)CommitTotalMiB / CommitLimitMiB * 100.0, 0.0, 100.0) : 0.0;

    public bool IsRamPressure => FreePhysicalRamMiB < 4096 || CommitPercent >= 80.0;
    public bool IsVramWarning => DedicatedVramTotalGiB > 0 && DedicatedVramUsedGiB >= 7.40;
}

/// <summary>
/// Policy decision returned by <see cref="ResourceGovernor"/> for a slot.
/// </summary>
public sealed record TrimDecision(bool ShouldTrim, string Reason);

/// <summary>
/// Cooldown-guarded working-set trim and resource pressure governor matching blueprint §6.3.
/// Never trims the active Leader slot or any slot inside an active/recent area transition.
/// </summary>
public sealed class ResourceGovernor
{
    public static readonly TimeSpan DefaultTrimCooldown = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan DefaultAreaTransitionGuard = TimeSpan.FromSeconds(10);

    public TimeSpan TrimCooldown { get; }
    public TimeSpan AreaTransitionGuard { get; }

    public ResourceGovernor(TimeSpan? trimCooldown = null, TimeSpan? areaTransitionGuard = null)
    {
        TrimCooldown = trimCooldown ?? DefaultTrimCooldown;
        AreaTransitionGuard = areaTransitionGuard ?? DefaultAreaTransitionGuard;
    }

    public TrimDecision EvaluateTrim(
        SlotConfig slot,
        HostResourceSnapshot host,
        bool isAreaLoading,
        DateTimeOffset? lastAreaTransitionUtc,
        DateTimeOffset? lastTrimUtc,
        DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(slot);
        ArgumentNullException.ThrowIfNull(host);

        if (slot.Role == SlotRole.Leader)
            return new TrimDecision(false, "Leader slot is excluded from working-set trimming.");

        if (!host.IsRamPressure)
            return new TrimDecision(false, "Host RAM and Commit are within healthy limits.");

        if (isAreaLoading)
            return new TrimDecision(false, "Slot is currently loading an area.");

        if (lastAreaTransitionUtc.HasValue && (nowUtc - lastAreaTransitionUtc.Value) < AreaTransitionGuard)
            return new TrimDecision(false, "Within post-transition guard window.");

        if (lastTrimUtc.HasValue && (nowUtc - lastTrimUtc.Value) < TrimCooldown)
            return new TrimDecision(false, "Trim cooldown has not elapsed.");

        return new TrimDecision(true, $"Host pressure (FreeRAM={host.FreePhysicalRamMiB} MiB, Commit={host.CommitPercent:F1}%).");
    }

    public static ulong GetDefaultAffinityMask(SlotRole role, int followerIndex = 0)
    {
        // i9-13900K (8P+16E): P-cores = bits 0..15, E-cores = bits 16..31.
        return role switch
        {
            SlotRole.Leader => 0x0000FFFFUL,
            SlotRole.TradeMule => 0xF0000000UL,
            _ => followerIndex switch
            {
                0 => 0x000F0000UL,
                1 => 0x00F00000UL,
                2 => 0x0F000000UL,
                3 => 0xF0000000UL,
                _ => 0xFFFF0000UL
            }
        };
    }
}
