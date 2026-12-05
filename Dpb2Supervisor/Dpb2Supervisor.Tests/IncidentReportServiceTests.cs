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

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, true); } catch { }
    }
}
