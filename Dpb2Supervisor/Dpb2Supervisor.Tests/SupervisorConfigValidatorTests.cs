using System;
using System.Collections.Generic;
using Dpb2Supervisor.Core.Models;
using Dpb2Supervisor.Core.State;
using Xunit;

namespace Dpb2Supervisor.Tests;

public class SupervisorConfigValidatorTests
{
    private static SupervisorConfig CreateValidConfig() => new();

    [Fact]
    public void Validate_DefaultConfig_ReturnsTrueWithNoErrors()
    {
        var cfg = CreateValidConfig();

        bool ok = SupervisorConfigValidator.Validate(cfg, out IReadOnlyList<string> errors);

        Assert.True(ok);
        Assert.Empty(errors);
    }

    [Fact]
    public void Validate_NullConfig_ReturnsFalseWithError()
    {
        bool ok = SupervisorConfigValidator.Validate(null, out IReadOnlyList<string> errors);

        Assert.False(ok);
        Assert.Contains(errors, e => e.Contains("null", System.StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(80)]
    [InlineData(1023)]
    [InlineData(65536)]
    [InlineData(70000)]
    public void Validate_InvalidSupervisorPort_Fails(int port)
    {
        var cfg = CreateValidConfig();
        cfg.SupervisorPort = port;

        bool ok = SupervisorConfigValidator.Validate(cfg, out var errors);

        Assert.False(ok);
        Assert.Contains(errors, e => e.Contains("SupervisorPort"));
    }

    [Theory]
    [InlineData(1024)]
    [InlineData(5150)]
    [InlineData(65535)]
    public void Validate_BoundaryValidPorts_Pass(int port)
    {
        var cfg = CreateValidConfig();
        cfg.SupervisorPort = port;

        bool ok = SupervisorConfigValidator.Validate(cfg, out var errors);

        Assert.True(ok);
        Assert.Empty(errors);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Validate_InvalidPollIntervalSeconds_Fails(int pollSeconds)
    {
        var cfg = CreateValidConfig();
        cfg.PollIntervalSeconds = pollSeconds;

        bool ok = SupervisorConfigValidator.Validate(cfg, out var errors);

        Assert.False(ok);
        Assert.Contains(errors, e => e.Contains("PollIntervalSeconds"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(9)]
    [InlineData(-1)]
    public void Validate_StuckThresholdBelow10_Fails(int stuckSeconds)
    {
        var cfg = CreateValidConfig();
        cfg.StuckThresholdSeconds = stuckSeconds;

        bool ok = SupervisorConfigValidator.Validate(cfg, out var errors);

        Assert.False(ok);
        Assert.Contains(errors, e => e.Contains("StuckThresholdSeconds"));
    }

    [Fact]
    public void Validate_CombatStallLessThanStuckThreshold_Fails()
    {
        var cfg = CreateValidConfig();
        cfg.StuckThresholdSeconds = 45;
        cfg.CombatStallSeconds = 40;

        bool ok = SupervisorConfigValidator.Validate(cfg, out var errors);

        Assert.False(ok);
        Assert.Contains(errors, e => e.Contains("CombatStallSeconds"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    public void Validate_NonPositiveStallAndLoopBreakerThresholds_Fail(int badVal)
    {
        var cfg = CreateValidConfig();
        cfg.TownIdleStallSeconds = badVal;
        cfg.MapDeviceStallSeconds = badVal;
        cfg.CursorStuckThresholdSeconds = badVal;
        cfg.LoopBreakerWindowMinutes = badVal;
        cfg.MaxCrashesInWindow = badVal;
        cfg.MaxDeathsInWindow = badVal;

        bool ok = SupervisorConfigValidator.Validate(cfg, out var errors);

        Assert.False(ok);
        Assert.Contains(errors, e => e.Contains("TownIdleStallSeconds"));
        Assert.Contains(errors, e => e.Contains("MapDeviceStallSeconds"));
        Assert.Contains(errors, e => e.Contains("CursorStuckThresholdSeconds"));
        Assert.Contains(errors, e => e.Contains("LoopBreakerWindowMinutes"));
        Assert.Contains(errors, e => e.Contains("MaxCrashesInWindow"));
        Assert.Contains(errors, e => e.Contains("MaxDeathsInWindow"));
    }

    [Fact]
    public void Validate_EmptyOrNonPositiveBackoffSeconds_Fails()
    {
        var emptyCfg = CreateValidConfig();
        emptyCfg.BackoffSeconds = System.Array.Empty<int>();
        Assert.False(SupervisorConfigValidator.Validate(emptyCfg, out var emptyErrors));
        Assert.Contains(emptyErrors, e => e.Contains("BackoffSeconds"));

        var zeroCfg = CreateValidConfig();
        zeroCfg.BackoffSeconds = new[] { 10, 0, 30 };
        Assert.False(SupervisorConfigValidator.Validate(zeroCfg, out var zeroErrors));
        Assert.Contains(zeroErrors, e => e.Contains("BackoffSeconds"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-a-uri")]
    [InlineData("ftp://localhost:5100")]
    [InlineData("/relative/path")]
    public void Validate_InvalidMcpEvalBaseUrl_Fails(string url)
    {
        var cfg = CreateValidConfig();
        cfg.McpEvalBaseUrl = url;

        bool ok = SupervisorConfigValidator.Validate(cfg, out var errors);

        Assert.False(ok);
        Assert.Contains(errors, e => e.Contains("McpEvalBaseUrl"));
    }

    [Theory]
    [InlineData("http://localhost:5100")]
    [InlineData("https://127.0.0.1:5100")]
    public void Validate_ValidMcpEvalBaseUrl_Passes(string url)
    {
        var cfg = CreateValidConfig();
        cfg.McpEvalBaseUrl = url;

        bool ok = SupervisorConfigValidator.Validate(cfg, out var errors);

        Assert.True(ok);
        Assert.Empty(errors);
    }

    [Fact]
    public void Validate_EmptyProcessOrExeNames_Fail()
    {
        var cfg = CreateValidConfig();
        cfg.Poe2ProcessName = " ";
        cfg.Dpb2ExeName = "";

        bool ok = SupervisorConfigValidator.Validate(cfg, out var errors);

        Assert.False(ok);
        Assert.Contains(errors, e => e.Contains("Poe2ProcessName"));
        Assert.Contains(errors, e => e.Contains("Dpb2ExeName"));
    }

    [Fact]
    public void Validate_PlaySchedule_NullOrInvalidTimeZoneOrJitter_Fails()
    {
        var nullSched = CreateValidConfig();
        nullSched.PlaySchedule = null!;
        Assert.False(SupervisorConfigValidator.Validate(nullSched, out var nullErr));
        Assert.Contains(nullErr, e => e.Contains("PlaySchedule"));

        var badTz = CreateValidConfig();
        badTz.PlaySchedule.TimeZoneId = "Invalid/Mars_Timezone_XYZ";
        Assert.False(SupervisorConfigValidator.Validate(badTz, out var tzErr));
        Assert.Contains(tzErr, e => e.Contains("TimeZoneId"));

        var negJitter = CreateValidConfig();
        negJitter.PlaySchedule.MinJitterMinutes = -1;
        Assert.False(SupervisorConfigValidator.Validate(negJitter, out var negErr));
        Assert.Contains(negErr, e => e.Contains("MinJitterMinutes"));

        var invertedJitter = CreateValidConfig();
        invertedJitter.PlaySchedule.MinJitterMinutes = 40;
        invertedJitter.PlaySchedule.MaxJitterMinutes = 20;
        Assert.False(SupervisorConfigValidator.Validate(invertedJitter, out var invErr));
        Assert.Contains(invErr, e => e.Contains("MaxJitterMinutes"));
    }

    [Theory]
    [InlineData("UTC")]
    [InlineData("Local")]
    [InlineData("GMT Standard Time")]
    public void Validate_PlaySchedule_RecognizedTimeZones_Pass(string tz)
    {
        var cfg = CreateValidConfig();
        cfg.PlaySchedule.TimeZoneId = tz;

        bool ok = SupervisorConfigValidator.Validate(cfg, out var errors);

        Assert.True(ok);
        Assert.Empty(errors);
    }

    [Fact]
    public void PlayScheduler_LocalTimeZone_ResolvesAndComputesScheduleCleanly()
    {
        var schedCfg = new PlayScheduleConfig
        {
            Enabled = true,
            Mode = ScheduleOverrideMode.Auto,
            TimeZoneId = "Local",
            MinJitterMinutes = 10,
            MaxJitterMinutes = 20
        };
        var scheduler = new PlayScheduler(schedCfg, () => new DateTimeOffset(2026, 12, 12, 14, 0, 0, TimeSpan.Zero), new Random(42));

        var status = scheduler.GetStatus();

        Assert.True(status.Enabled);
        Assert.Equal(TimeZoneInfo.Local.Id, status.UkTimeZoneId);
        Assert.NotEmpty(status.TodayWindows);
    }
}
