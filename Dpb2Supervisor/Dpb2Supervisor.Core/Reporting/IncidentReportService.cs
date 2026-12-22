using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dpb2Supervisor.Core.Models;

namespace Dpb2Supervisor.Core.Reporting;

public sealed record ReportPaths(string MarkdownPath, string JsonPath);

/// <summary>
/// Persists structured Markdown + JSON incident reports for Antigravity inspection.
/// </summary>
public sealed class IncidentReportService
{
    public const int MaxExportedLogLines = 80;
    public const int MaxExportedLogBytes = 64 * 1024;
    public const int MaxIncidentsRetained = 250;
    public const int MaxRetentionDays = 7;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static readonly Regex[] RedactionRules =
    {
        new(@"(?i)(POESESSID|authkey|api[_-]?key|password|token|secret)\s*[:=]\s*([^\s""'&,;]+)", RegexOptions.Compiled),
        new(@"(?i)(Bearer\s+)([A-Za-z0-9._\-+/=]+)", RegexOptions.Compiled),
        new(@"(?i)(socks5://)([^:@/\s]+):([^@/\s]+)(@)", RegexOptions.Compiled),
        new(@"(?i)[a-z]:\\Users\\[^\\/\s""']+", RegexOptions.Compiled)
    };

    private readonly string _reportsDirectory;

    public IncidentReportService(string reportsDirectory)
    {
        _reportsDirectory = reportsDirectory ?? throw new ArgumentNullException(nameof(reportsDirectory));
    }

    public static string RedactText(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        string result = text;
        result = RedactionRules[0].Replace(result, "$1=[REDACTED]");
        result = RedactionRules[1].Replace(result, "$1[REDACTED]");
        result = RedactionRules[2].Replace(result, "$1[REDACTED]:[REDACTED]$4");
        result = RedactionRules[3].Replace(result, @"%USERPROFILE%");
        return result;
    }

    public static IReadOnlyList<string> SanitizeLogLines(IReadOnlyList<string>? lines)
    {
        if (lines is null || lines.Count == 0)
            return Array.Empty<string>();

        int startIdx = Math.Max(0, lines.Count - MaxExportedLogLines);
        bool truncated = startIdx > 0;
        var selected = new List<string>(Math.Min(lines.Count, MaxExportedLogLines + 1));
        int bytes = 0;

        for (int i = lines.Count - 1; i >= startIdx; i--)
        {
            string redacted = RedactText(lines[i]);
            int lineBytes = Encoding.UTF8.GetByteCount(redacted) + 2;
            if (selected.Count > 0 && bytes + lineBytes > MaxExportedLogBytes)
            {
                truncated = true;
                break;
            }
            bytes += lineBytes;
            selected.Add(redacted);
        }

        selected.Reverse();
        if (truncated)
            selected.Insert(0, $"[truncated: showing last {selected.Count} lines within {MaxExportedLogBytes / 1024} KiB cap]");
        return selected;
    }

    public ReportPaths WriteReport(SupervisorIncident incident)
    {
        Directory.CreateDirectory(_reportsDirectory);
        string stamp = incident.TimestampUtc.ToString("yyyyMMdd_HHmmss");
        string baseName = $"incident_{stamp}_{incident.Kind}_{incident.Id}";
        string mdPath = Path.Combine(_reportsDirectory, baseName + ".md");
        string jsonPath = Path.Combine(_reportsDirectory, baseName + ".json");

        var sanitized = new SupervisorIncident
        {
            Id = incident.Id,
            TimestampUtc = incident.TimestampUtc,
            Kind = incident.Kind,
            Severity = incident.Severity,
            Category = incident.Category,
            Summary = RedactText(incident.Summary),
            ActionTaken = incident.ActionTaken,
            Snapshot = incident.Snapshot,
            RecentLogLines = new List<string>(SanitizeLogLines(incident.RecentLogLines))
        };

        File.WriteAllText(mdPath, FormatAntigravityPrompt(sanitized));
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(sanitized, JsonOptions));
        PruneOldReports();

        return new ReportPaths(mdPath, jsonPath);
    }

    public int PruneOldReports(int maxIncidents = MaxIncidentsRetained, int maxAgeDays = MaxRetentionDays)
    {
        try
        {
            if (!Directory.Exists(_reportsDirectory))
                return 0;

            var groups = new Dictionary<string, (DateTime LastWriteUtc, List<FileInfo> Files)>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in Directory.EnumerateFiles(_reportsDirectory, "incident_*.*"))
            {
                var info = new FileInfo(path);
                if (!info.Extension.Equals(".md", StringComparison.OrdinalIgnoreCase) &&
                    !info.Extension.Equals(".json", StringComparison.OrdinalIgnoreCase))
                    continue;

                string stem = Path.GetFileNameWithoutExtension(info.Name);
                if (!groups.TryGetValue(stem, out var entry))
                {
                    groups[stem] = (info.LastWriteTimeUtc, new List<FileInfo> { info });
                }
                else
                {
                    if (info.LastWriteTimeUtc > entry.LastWriteUtc)
                        entry.LastWriteUtc = info.LastWriteTimeUtc;
                    entry.Files.Add(info);
                    groups[stem] = entry;
                }
            }

            var cutoff = DateTime.UtcNow.AddDays(-Math.Max(1, maxAgeDays));
            var ordered = new List<KeyValuePair<string, (DateTime LastWriteUtc, List<FileInfo> Files)>>(groups);
            ordered.Sort((a, b) => b.Value.LastWriteUtc.CompareTo(a.Value.LastWriteUtc));

            int deleted = 0;
            for (int i = 0; i < ordered.Count; i++)
            {
                bool overCount = i >= Math.Max(1, maxIncidents);
                bool tooOld = ordered[i].Value.LastWriteUtc < cutoff;
                if (!overCount && !tooOld)
                    continue;

                foreach (var file in ordered[i].Value.Files)
                {
                    try { file.Delete(); deleted++; } catch { }
                }
            }
            return deleted;
        }
        catch
        {
            return 0;
        }
    }

    public string FormatAntigravityPrompt(SupervisorIncident incident)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# DPB2 Supervisor Incident: {incident.Kind} ({incident.Severity})");
        sb.AppendLine();
        sb.AppendLine($"- **Incident ID:** `{incident.Id}`");
        sb.AppendLine($"- **Timestamp (UTC):** `{incident.TimestampUtc:yyyy-MM-dd HH:mm:ss}`");
        sb.AppendLine($"- **Summary:** {RedactText(incident.Summary)}");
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

        var safeLines = SanitizeLogLines(incident.RecentLogLines);
        if (safeLines.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Recent Log Lines");
            sb.AppendLine("```text");
            foreach (var line in safeLines)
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
