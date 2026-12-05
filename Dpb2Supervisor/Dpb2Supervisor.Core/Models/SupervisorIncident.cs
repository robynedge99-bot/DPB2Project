using System;
using System.Collections.Generic;

namespace Dpb2Supervisor.Core.Models;

public enum IncidentKind
{
    None,
    LogException,
    InjectionFailed,
    StackOverflow,
    HookLost,
    BotStopped,
    PositionStuck,
    CursorItemStuck,
    PlayerDead,
    ProcessCrashed,
    McpUnresponsive,
    DisconnectOrMenu,
    LoopBreakerTripped,
    InteractionLoop,
    UiOscillation,
    PingPongPathing,
    LogLoop,
    TownIdleStall,
    CombatStall,
    MapDeviceStall
}

public enum IncidentSeverity
{
    Info,
    Warning,
    Error,
    Critical
}

public enum ReportCategory
{
    AutoHandled,
    Improvement,
    MajorIssue
}

/// <summary>
/// Structured incident record persisted for Antigravity inspection and dashboard display.
/// </summary>
public sealed class SupervisorIncident
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public IncidentKind Kind { get; set; }
    public IncidentSeverity Severity { get; set; }
    public ReportCategory Category { get; set; } = ReportCategory.AutoHandled;
    public string Summary { get; set; } = string.Empty;
    public string ActionTaken { get; set; } = string.Empty;
    public string WhatFound { get; set; } = string.Empty;
    public string WhatSupervisorDid { get; set; } = string.Empty;
    public string WhatNeedsToBeDone { get; set; } = string.Empty;
    public HealthSnapshot? Snapshot { get; set; }
    public List<string> RecentLogLines { get; set; } = new();

    public static ReportCategory ClassifyCategory(IncidentKind kind, IncidentSeverity severity)
    {
        if (severity == IncidentSeverity.Critical ||
            kind is IncidentKind.LogException or IncidentKind.InjectionFailed
                or IncidentKind.StackOverflow or IncidentKind.HookLost
                or IncidentKind.LoopBreakerTripped)
        {
            return ReportCategory.MajorIssue;
        }

        if (kind is IncidentKind.PositionStuck or IncidentKind.CursorItemStuck
            or IncidentKind.BotStopped or IncidentKind.InteractionLoop
            or IncidentKind.UiOscillation or IncidentKind.PingPongPathing
            or IncidentKind.LogLoop or IncidentKind.TownIdleStall
            or IncidentKind.CombatStall or IncidentKind.MapDeviceStall)
        {
            return ReportCategory.Improvement;
        }

        return ReportCategory.AutoHandled;
    }
}
