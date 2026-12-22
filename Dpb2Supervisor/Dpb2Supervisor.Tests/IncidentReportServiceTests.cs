using System;
using System.Collections.Generic;
using System.IO;
using Dpb2Supervisor.Core.Models;
using Dpb2Supervisor.Core.Reporting;
using Xunit;

namespace Dpb2Supervisor.Tests;

public class IncidentReportServiceTests : IDisposable
{
    private readonly string _tempDir;

    public IncidentReportServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "dpb2_report_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void WriteReport_CreatesMarkdownAndJsonFilesAndFormatsPrompt()
    {
        var svc = new IncidentReportService(_tempDir);
        var incident = new SupervisorIncident
        {
            Id = "inc_001",
            TimestampUtc = new DateTime(2026, 11, 14, 9, 5, 0, DateTimeKind.Utc),
            Kind = IncidentKind.LogException,
            Severity = IncidentSeverity.Error,
            Summary = "NullReferenceException in Poe2CampaignSpeedrunRouter",
            ActionTaken = "SoftRestartBot",
            Snapshot = new HealthSnapshot
            {
                AreaName = "Clearfell",
                AreaHash = 12345,
                Position = "412,889",
                BotRunning = false
            },
            RecentLogLines = new List<string> { "[Error] NullReferenceException" }
        };

        var paths = svc.WriteReport(incident);
        Assert.True(File.Exists(paths.MarkdownPath));
        Assert.True(File.Exists(paths.JsonPath));

        string prompt = svc.FormatAntigravityPrompt(incident);
        Assert.Contains("Clearfell", prompt);
        Assert.Contains("NullReferenceException in Poe2CampaignSpeedrunRouter", prompt);
        Assert.Contains("[Error] NullReferenceException", prompt);
    }

    [Theory]
    [InlineData(IncidentKind.DisconnectOrMenu, IncidentSeverity.Error, ReportCategory.AutoHandled)]
    [InlineData(IncidentKind.PositionStuck, IncidentSeverity.Error, ReportCategory.Improvement)]
    [InlineData(IncidentKind.UiOscillation, IncidentSeverity.Error, ReportCategory.Improvement)]
    [InlineData(IncidentKind.PingPongPathing, IncidentSeverity.Error, ReportCategory.Improvement)]
    [InlineData(IncidentKind.LogLoop, IncidentSeverity.Warning, ReportCategory.Improvement)]
    [InlineData(IncidentKind.LogException, IncidentSeverity.Error, ReportCategory.MajorIssue)]
    [InlineData(IncidentKind.LoopBreakerTripped, IncidentSeverity.Critical, ReportCategory.MajorIssue)]
    public void ClassifyCategory_AssignsExpectedTier(IncidentKind kind, IncidentSeverity sev, ReportCategory expected)
    {
        Assert.Equal(expected, SupervisorIncident.ClassifyCategory(kind, sev));
    }

    [Fact]
    public void Diagnose_ExplainsBaseItemTypeNullRefClearly()
    {
        var inc = new SupervisorIncident
        {
            Kind = IncidentKind.LogException,
            Severity = IncidentSeverity.Error,
            Category = ReportCategory.MajorIssue,
            Summary = "Log trigger: System.NullReferenceException: BaseItemType not found",
            ActionTaken = "SoftRestartBot",
            Snapshot = new HealthSnapshot { AreaName = "Freythorn", Position = "100,200" }
        };

        var diag = IncidentDiagnosisHelper.Diagnose(inc);
        Assert.Contains("BaseItemType", diag.WhatFound);
        Assert.Contains("SoftRestartBot", diag.WhatSupervisorDid);
        Assert.Contains("Antigravity", diag.WhatNeedsToBeDone);
    }

    [Fact]
    public void WriteReport_RedactsSecretsPathsAndBoundsLogLines()
    {
        var svc = new IncidentReportService(_tempDir);
        var lines = new List<string>();
        for (int i = 0; i < 100; i++)
            lines.Add($"[Info] line {i}");
        lines.Add(@"POESESSID=abc123def456 socks5://alice:hunter2@1.2.3.4:1080 C:\Users\TestUser\Documents\POE");
        lines.Add("Authorization: Bearer eyJhbGciOiJIUzI1NiJ9.payload.sig");

        var incident = new SupervisorIncident
        {
            Id = "inc_sec",
            TimestampUtc = new DateTime(2026, 12, 20, 21, 0, 0, DateTimeKind.Utc),
            Kind = IncidentKind.LogException,
            Severity = IncidentSeverity.Error,
            Summary = "Failed with token=mySecretToken",
            ActionTaken = "SoftRestartBot",
            RecentLogLines = lines
        };

        var paths = svc.WriteReport(incident);
        string md = File.ReadAllText(paths.MarkdownPath);
        string json = File.ReadAllText(paths.JsonPath);

        Assert.DoesNotContain("abc123def456", md);
        Assert.DoesNotContain("hunter2", md);
        Assert.DoesNotContain("eyJhbGciOiJIUzI1NiJ9", md);
        Assert.DoesNotContain("mySecretToken", md);
        Assert.DoesNotContain(@"C:\Users\TestUser", md);
        Assert.Contains("%USERPROFILE%", md);
        Assert.Contains("[truncated:", md);
        Assert.DoesNotContain("abc123def456", json);
        Assert.DoesNotContain("mySecretToken", json);
    }

    [Fact]
    public void PruneOldReports_EnforcesCountAndAgeRetention()
    {
        var svc = new IncidentReportService(_tempDir);
        for (int i = 0; i < 4; i++)
        {
            var inc = new SupervisorIncident
            {
                Id = $"r{i}",
                TimestampUtc = DateTime.UtcNow.AddMinutes(-i),
                Kind = IncidentKind.LogException,
                Severity = IncidentSeverity.Warning,
                Summary = $"Incident {i}",
                ActionTaken = "SoftRestartBot"
            };
            svc.WriteReport(inc);
        }

        // Backdate the oldest pair beyond retention window
        var oldFiles = Directory.GetFiles(_tempDir, "*_r3.*");
        foreach (var f in oldFiles)
            File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddDays(-10));

        int deleted = svc.PruneOldReports(maxIncidents: 2, maxAgeDays: 7);
        Assert.Equal(4, deleted); // 2 over count + 2 expired (r2 + r3)
        Assert.Equal(4, Directory.GetFiles(_tempDir, "incident_*.*").Length); // 2 pairs kept (r0 + r1)
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, true); } catch { }
    }
}
