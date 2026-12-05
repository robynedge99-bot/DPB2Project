using System;
using System.IO;
using System.Text;
using System.Text.Json;
using Dpb2Supervisor.Core.Models;

namespace Dpb2Supervisor.Core.Reporting;

public sealed record ReportPaths(string MarkdownPath, string JsonPath);

/// <summary>
/// Persists structured Markdown + JSON incident reports for Antigravity inspection.
/// </summary>
public sealed class IncidentReportService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _reportsDirectory;

    public IncidentReportService(string reportsDirectory)
    {
        _reportsDirectory = reportsDirectory ?? throw new ArgumentNullException(nameof(reportsDirectory));
    }

    public ReportPaths WriteReport(SupervisorIncident incident)
    {
        Directory.CreateDirectory(_reportsDirectory);
        string stamp = incident.TimestampUtc.ToString("yyyyMMdd_HHmmss");
        string baseName = $"incident_{stamp}_{incident.Kind}_{incident.Id}";
        string mdPath = Path.Combine(_reportsDirectory, baseName + ".md");
        string jsonPath = Path.Combine(_reportsDirectory, baseName + ".json");

        File.WriteAllText(mdPath, FormatAntigravityPrompt(incident));
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(incident, JsonOptions));

        return new ReportPaths(mdPath, jsonPath);
    }

    public string FormatAntigravityPrompt(SupervisorIncident incident)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# DPB2 Supervisor Incident: {incident.Kind} ({incident.Severity})");
        sb.AppendLine();
        sb.AppendLine($"- **Incident ID:** `{incident.Id}`");
        sb.AppendLine($"- **Timestamp (UTC):** `{incident.TimestampUtc:yyyy-MM-dd HH:mm:ss}`");
        sb.AppendLine($"- **Summary:** {incident.Summary}");
        sb.AppendLine($"- **Action Taken:** `{incident.ActionTaken}`");

        if (incident.Snapshot != null)
        {
            var s = incident.Snapshot;
            sb.AppendLine();
            sb.AppendLine("## Live Telemetry Snapshot");
            sb.AppendLine($"- **Area:** `{s.AreaName}` (Hash: `{s.AreaHash}`)");
            sb.AppendLine($"- **Position:** `{s.Position}` | **IsDead:** `{s.IsDead}`");
            sb.AppendLine($"- **BotRunning:** `{s.BotRunning}` (`{s.ActiveBot}`) | **Hook:** `{s.ProcessHookEnabled}`");
            sb.AppendLine($"- **CursorItem:** `{s.CursorItem}` | **OpenUIs:** `[{string.Join(", ", s.OpenUIs)}]`");
        }

        if (incident.RecentLogLines.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Recent Log Lines");
            sb.AppendLine("```text");
            foreach (var line in incident.RecentLogLines)
            {
                sb.AppendLine(line);
            }
            sb.AppendLine("```");
        }

        sb.AppendLine();
        sb.AppendLine("Please diagnose this incident, update `ForbiddenRitesSuite` or `Dpb2Supervisor` if needed, rebuild, and call `POST http://localhost:5150/api/control/restart-dpb2`.");
        return sb.ToString();
    }
}
