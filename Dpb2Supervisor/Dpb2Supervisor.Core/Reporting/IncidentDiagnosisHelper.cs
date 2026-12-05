using Dpb2Supervisor.Core.Models;

namespace Dpb2Supervisor.Core.Reporting;

public sealed record IncidentDiagnosis(
    string WhatFound,
    string WhatSupervisorDid,
    string WhatNeedsToBeDone);

/// <summary>
/// Produces brief, plain-English diagnosis summaries for dashboard display.
/// </summary>
public static class IncidentDiagnosisHelper
{
    public static IncidentDiagnosis Diagnose(SupervisorIncident incident)
    {
        string area = incident.Snapshot?.AreaName ?? "Unknown";
        string pos = incident.Snapshot?.Position ?? "None";
        string did = string.IsNullOrWhiteSpace(incident.ActionTaken)
            ? "Logged the event."
            : $"Executed '{incident.ActionTaken}'.";

        if (incident.Summary.Contains("BaseItemType", System.StringComparison.OrdinalIgnoreCase))
        {
            return new IncidentDiagnosis(
                $"A world or inventory item had a missing BaseItemType in {area} ({pos}), causing a NullReferenceException.",
                did,
                "Click 'Copy for Antigravity' and ask Antigravity to guard null BaseItemType reads, or Dismiss if it was a one-off zone-load blip.");
        }

        return incident.Kind switch
        {
            IncidentKind.LogException => new IncidentDiagnosis(
                $"An unhandled C# exception occurred in {area} ({pos}): {incident.Summary}",
                did,
                "Click 'Copy for Antigravity' so Antigravity can inspect the stack trace and patch the bug."),
            IncidentKind.InjectionFailed => new IncidentDiagnosis(
                "DreamPoeBot failed to attach to Path of Exile 2 (InjectionFailed / orphaned SoftMagic pipe).",
                did,
                "Wait ~15s for PoE2 + DPB2 to finish restarting. If it repeats, check that the Supervisor is running in your desktop session."),
            IncidentKind.StackOverflow => new IncidentDiagnosis(
                "DPB2 hit a StackOverflow (0xc00000fd), usually from recursive message/event forwarding.",
                did,
                "Click 'Copy for Antigravity' so Antigravity can add a re-entrancy guard to the offending handler."),
            IncidentKind.HookLost => new IncidentDiagnosis(
                $"ProcessHookManager lost its hook while in {area}.",
                did,
                "Supervisor is restarting PoE2 + DPB2 cleanly. No manual action needed unless it repeats."),
            IncidentKind.InteractionLoop => new IncidentDiagnosis(
                $"The bot got stuck retrying an interaction in {area} ({pos}) without succeeding.",
                did,
                "Click 'Copy for Antigravity' so Antigravity can refine the target filter or interaction logic for this object."),
            IncidentKind.UiOscillation => new IncidentDiagnosis(
                $"A game UI repeatedly opened and closed in {area} ({pos}) without completing its action.",
                did,
                "Click 'Copy for Antigravity' so Antigravity can fix the UI state guard or equip/stash loop."),
            IncidentKind.PingPongPathing => new IncidentDiagnosis(
                $"Character oscillated back and forth around {pos} in {area} with minimal net progress.",
                did,
                "Click 'Copy for Antigravity' so Antigravity can fix hazard evasion, mover waypoint pruning, or stuck recovery."),
            IncidentKind.LogLoop => new IncidentDiagnosis(
                $"Tight repeated log/task cycle detected in {area} ({pos}): {incident.Summary}",
                did,
                "Click 'Copy for Antigravity' so Antigravity can break the repeated task or warning loop."),
            IncidentKind.PositionStuck => new IncidentDiagnosis(
                $"Character stopped moving at {pos} in {area} for >40s outside combat/town.",
                did,
                "If this happens repeatedly in the same spot, click 'Copy for Antigravity' to improve pathing/obstacle handling."),
            IncidentKind.TownIdleStall => new IncidentDiagnosis(
                $"Bot idled in Town ({area} @ {pos}) with NoTasksRan and no crafting/stash/merchant UI open for >60s.",
                did,
                "Click 'Copy for Antigravity' so Antigravity can inspect why TownQuestTask or speedrun routing did not depart Town."),
            IncidentKind.CombatStall => new IncidentDiagnosis(
                $"Combat stalled within a 35f pocket around {pos} in {area} for >90s with active hostiles nearby.",
                did,
                "Click 'Copy for Antigravity' so Antigravity can check boss immunity mechanics, line-of-sight, or routine targeting."),
            IncidentKind.MapDeviceStall => new IncidentDiagnosis(
                $"AtlasUi / AtlasMapDeviceUi remained open in {area} ({pos}) for >25s without completing portal activation.",
                did,
                "Click 'Copy for Antigravity' so Antigravity can inspect MapDeviceTask node/waystone/tablet slotting."),
            IncidentKind.CursorItemStuck => new IncidentDiagnosis(
                $"An item remained stuck on the mouse cursor in {area}.",
                did,
                "If this repeats, click 'Copy for Antigravity' so Antigravity can fix the inventory/equip step."),
            IncidentKind.LoopBreakerTripped => new IncidentDiagnosis(
                $"Too many crashes or deaths in 10 minutes: {incident.Summary}",
                "Paused auto-healing to prevent an infinite crash/death loop.",
                "Click 'Copy for Antigravity' to fix the root cause, then click 'Resume Auto-Heal'."),
            _ => new IncidentDiagnosis(
                incident.Summary,
                did,
                incident.Category == ReportCategory.AutoHandled
                    ? "Nothing — handled automatically."
                    : "Review the recent log lines or click 'Copy for Antigravity' if it persists.")
        };
    }
}
