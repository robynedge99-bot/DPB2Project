using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using Dpb2Supervisor.Core.Models;
using Dpb2Supervisor.Core.State;
using DreamPoeBot.Common;
using ForbiddenRitesSuite.Bot;
using ForbiddenRitesSuite.Routine;
using McpEval;
using Newtonsoft.Json.Linq;
using Xunit;

namespace ForbiddenRitesSuite.Tests
{
    public class SafeguardsAndFaultInjectionTests
    {
        [Fact]
        public void ForbiddenRitesSettings_ValidateAndValidateJsonCatchOutOfRangeAndInvalidConfigs()
        {
            var settings = ForbiddenRitesSettings.Instance;
            string origLeague = settings.ActiveTrade2League;
            string origProfile = settings.ActiveBuildProfileName;
            bool origDedicated = settings.EnableDedicatedFarm;
            string origFarmId = settings.DedicatedFarmAreaId;

            try
            {
                // Valid defaults pass both Validate and ValidateJson
                Assert.True(settings.Validate(out var validErrors));
                Assert.Empty(validErrors);

                string validJson = "{\"LifeFlaskPercent\":70,\"ManaFlaskPercent\":35,\"EnergyShieldSkillPercent\":55,\"CombatRange\":62,\"LootRange\":45,\"MaxWaystoneStockPerTier\":3,\"MaxTabletStockPerType\":40,\"RepriceIntervalMinutes\":30,\"RepriceMarkdownPercent\":20,\"ActiveTrade2League\":\"Conquerors of Wraeclast\",\"ActiveBuildProfileName\":\"Witch_ED_Contagion_Lich_1_0\",\"AtlasStrategyProfile\":\"AutoFromFlags\"}";
                Assert.True(ForbiddenRitesSettings.ValidateJson(validJson, out var validJsonErrors));
                Assert.Empty(validJsonErrors);

                // Un-clamped string & cross-field errors caught by Validate
                settings.ActiveTrade2League = "   ";
                settings.EnableDedicatedFarm = true;
                settings.DedicatedFarmAreaId = "G2_9_2";
                Assert.False(settings.Validate(out var strErrors));
                Assert.Contains(strErrors, e => e.Contains("ActiveTrade2League"));

                // Raw out-of-range numeric & bad type errors caught BEFORE setter clamping by ValidateJson
                string badJson = "{\"LifeFlaskPercent\":999,\"ManaFlaskPercent\":2,\"EnergyShieldSkillPercent\":5,\"CombatRange\":5,\"LootRange\":200,\"MaxWaystoneStockPerTier\":0,\"MaxTabletStockPerType\":9999,\"RepriceIntervalMinutes\":1,\"RepriceMarkdownPercent\":95,\"ActiveTrade2League\":\"\",\"EnableDedicatedFarm\":true,\"DedicatedFarmAreaId\":\"\",\"AtlasStrategyProfile\":\"BogusStrategy\"}";
                Assert.False(ForbiddenRitesSettings.ValidateJson(badJson, out var badJsonErrors));
                Assert.Contains(badJsonErrors, e => e.Contains("LifeFlaskPercent"));
                Assert.Contains(badJsonErrors, e => e.Contains("ManaFlaskPercent"));
                Assert.Contains(badJsonErrors, e => e.Contains("EnergyShieldSkillPercent"));
                Assert.Contains(badJsonErrors, e => e.Contains("CombatRange"));
                Assert.Contains(badJsonErrors, e => e.Contains("LootRange"));
                Assert.Contains(badJsonErrors, e => e.Contains("MaxWaystoneStockPerTier"));
                Assert.Contains(badJsonErrors, e => e.Contains("MaxTabletStockPerType"));
                Assert.Contains(badJsonErrors, e => e.Contains("RepriceIntervalMinutes"));
                Assert.Contains(badJsonErrors, e => e.Contains("RepriceMarkdownPercent"));
                Assert.Contains(badJsonErrors, e => e.Contains("ActiveTrade2League"));
                Assert.Contains(badJsonErrors, e => e.Contains("DedicatedFarmAreaId"));
                Assert.Contains(badJsonErrors, e => e.Contains("AtlasStrategyProfile"));
            }
            finally
            {
                settings.ActiveTrade2League = origLeague;
                settings.ActiveBuildProfileName = origProfile;
                settings.EnableDedicatedFarm = origDedicated;
                settings.DedicatedFarmAreaId = origFarmId;
            }
        }

        [Fact]
        public void LichDecayRoutineConfig_AndSupervisorConfigValidator_EnforceSafeBounds()
        {
            string root = SuiteTestHelpers.ResolveRepoRoot();
            var cfg = LichDecayRoutineConfig.LoadFromFile(Path.Combine(root, "ForbiddenRitesSuite", "ForbiddenRitesRoutine", "LichDecayRoutineConfig.json"));

            Assert.Equal(41, cfg.SoulExtractionMinCharLevel);
            Assert.True(cfg.Validate(out var okErr));
            Assert.Empty(okErr);

            // Normalize fallback also aligns to 41 when <= 0
            var zeroCfg = new LichDecayRoutineConfig { SoulExtractionMinCharLevel = 0 };
            zeroCfg.Normalize();
            Assert.Equal(41, zeroCfg.SoulExtractionMinCharLevel);

            var badCfg = new LichDecayRoutineConfig
            {
                SoulExtractionMinCharLevel = 0,
                EnergyShieldEscapePercent = 30f,
                BlinkTriggerEsPercent = 50f,
                ProximalIntangibilityMinDist = 15f,
                ProximalIntangibilityMaxDist = 12f
            };
            Assert.False(badCfg.Validate(out var badErr));
            Assert.Contains(badErr, e => e.Contains("SoulExtractionMinCharLevel"));
            Assert.Contains(badErr, e => e.Contains("BlinkTriggerEsPercent"));
            Assert.Contains(badErr, e => e.Contains("ProximalIntangibilityMaxDist"));

            // SupervisorConfigValidator integration check
            var supCfg = new SupervisorConfig();
            Assert.True(SupervisorConfigValidator.Validate(supCfg, out _));
            supCfg.SupervisorPort = 80;
            supCfg.CombatStallSeconds = 5;
            Assert.False(SupervisorConfigValidator.Validate(supCfg, out var supErrors));
            Assert.Contains(supErrors, e => e.Contains("SupervisorPort"));
            Assert.Contains(supErrors, e => e.Contains("CombatStallSeconds"));
        }

        [Fact]
        public void LoopWatchdog_FaultInjectionDetectsZonePingPongActionSpamExploreStuckStationaryStallAndRecoversOnReset()
        {
            LoopWatchdog.Reset();
            LoopWatchdog.SuppressBotManagerStopForTesting = true;
            try
            {
                // 1. ZONE_PINGPONG across 2 area hashes within 45s
                var visits = new[]
                {
                    new LoopWatchdogZoneVisit("A", "ZoneA", 0x1111u, 10.0),
                    new LoopWatchdogZoneVisit("B", "ZoneB", 0x2222u, 15.0),
                    new LoopWatchdogZoneVisit("A", "ZoneA", 0x1111u, 20.0),
                    new LoopWatchdogZoneVisit("B", "ZoneB", 0x2222u, 25.0)
                };
                var zoneEval = LoopWatchdog.EvaluateZoneHistory(visits, nowSec: 26.0);
                Assert.True(zoneEval.ShouldTrip);
                Assert.Equal("ZONE_PINGPONG", zoneEval.TripType);

                // 2. ACTION_SPAM repeated 5x in 18s
                var actions = new List<LoopWatchdogActionSample>();
                for (int i = 0; i < 5; i++)
                    actions.Add(new LoopWatchdogActionSample("TakeWaypoint", "test", 0x1111u, 50.0 + i));
                var actionEval = LoopWatchdog.EvaluateActionHistory(actions, "TakeWaypoint", "test", 0x1111u, nowSec: 55.0);
                Assert.True(actionEval.ShouldTrip);
                Assert.Equal("ACTION_SPAM", actionEval.TripType);

                // 3. EXPLORE_STUCK after 6 clustered timeouts
                var anchor = Vector2i.Zero;
                int count = 0;
                LoopWatchdogEvalResult exploreEval = default;
                for (int i = 0; i < 6; i++)
                {
                    exploreEval = LoopWatchdog.EvaluateExploreTimeout(anchor, count, new Vector2i(100 + i * 5, 100), out anchor, out count);
                }
                Assert.True(exploreEval.ShouldTrip);
                Assert.Equal("EXPLORE_STUCK", exploreEval.TripType);

                // 4. STATIONARY_STALL fault injection & Reset() recovery
                bool tripped = LoopWatchdog.EvaluateStationaryStallForTesting(45.0, new Vector2i(200, 200), hasReachableHostile: false);
                Assert.True(tripped);
                Assert.True(LoopWatchdog.IsTripped);
                Assert.Equal("STATIONARY_STALL", LoopWatchdog.LastTripType);

                var snap = LoopWatchdog.GetStateSnapshot();
                Assert.True(snap.IsTripped);
                Assert.Equal("STATIONARY_STALL", snap.LastTripType);

                LoopWatchdog.Reset();
                var resetSnap = LoopWatchdog.GetStateSnapshot();
                Assert.False(resetSnap.IsTripped);
                Assert.Null(resetSnap.LastTripType);
                Assert.Equal(0, resetSnap.AreaHistoryCount);
                Assert.Equal(0, resetSnap.ActionHistoryCount);
            }
            finally
            {
                LoopWatchdog.Reset();
                LoopWatchdog.SuppressBotManagerStopForTesting = false;
            }
        }

        [Fact]
        public void RecoveryPolicy_TripsOnCrashAndDeathLoopsAndResetsCleanly()
        {
            var policy = new RecoveryPolicy(new[] { 10, 30, 60 }, windowMinutes: 10, maxCrashes: 2, maxDeaths: 2);
            var t0 = new DateTime(2026, 12, 12, 12, 0, 0, DateTimeKind.Utc);

            Assert.False(policy.RecordCrash(t0));
            Assert.False(policy.RecordCrash(t0.AddMinutes(1)));
            Assert.True(policy.RecordCrash(t0.AddMinutes(2)));
            Assert.True(policy.IsLoopBreakerTripped);
            Assert.Contains("Crash loop", policy.TripReason);

            policy.Reset();
            Assert.False(policy.IsLoopBreakerTripped);
            Assert.Null(policy.TripReason);
        }

        [Fact]
        public async Task McpHttpServer_EphemeralPortHealthAndBoundedStopResilience()
        {
            int port = SuiteTestHelpers.GetFreeTcpPort();
            using var server = new McpHttpServer(port);

            server.Start();
            Assert.True(server.IsRunning);

            using var handler = new HttpClientHandler { UseProxy = false };
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(2) };
            using var resp = await http.GetAsync($"http://127.0.0.1:{port}/health");
            resp.EnsureSuccessStatusCode();
            string payload = await resp.Content.ReadAsStringAsync();
            var json = JObject.Parse(payload);
            Assert.NotNull(json["TimestampUtc"]);
            Assert.NotNull(json["InGame"]);
            Assert.Equal("Not In Game", json["AreaName"]?.Value<string>());

            var sw = Stopwatch.StartNew();
            server.Stop();
            server.Stop(); // Idempotent second Stop()
            sw.Stop();

            Assert.False(server.IsRunning);
            Assert.True(sw.ElapsedMilliseconds <= 2500, $"McpHttpServer.Stop() took {sw.ElapsedMilliseconds}ms");
        }

        [Fact]
        public async Task MarketBridgeService_EphemeralPortSnapshotAndBoundedStopResilience()
        {
            int port = SuiteTestHelpers.GetFreeTcpPort();
            MarketBridgeService.Stop();
            try
            {
                MarketBridgeService.Start(port);
                Assert.True(MarketBridgeService.IsRunning);
                Assert.Equal(port, MarketBridgeService.ActivePort);

                using var handler = new HttpClientHandler { UseProxy = false };
                using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(2) };
                using var resp = await http.GetAsync($"http://127.0.0.1:{port}/api/snapshot");
                resp.EnsureSuccessStatusCode();
                string jsonStr = await resp.Content.ReadAsStringAsync();
                var snap = JObject.Parse(jsonStr);
                Assert.NotNull(snap["League"]);

                var sw = Stopwatch.StartNew();
                MarketBridgeService.Stop();
                MarketBridgeService.Stop(); // Idempotent second Stop()
                sw.Stop();

                Assert.False(MarketBridgeService.IsRunning);
                Assert.True(sw.ElapsedMilliseconds <= 2500, $"MarketBridgeService.Stop() took {sw.ElapsedMilliseconds}ms");
            }
            finally
            {
                MarketBridgeService.Stop();
            }
        }

        [Fact]
        public void Dpb2SupervisorApp_SmokeCheckWithEmptyBackoffSeconds_ExitsOneWithinFiveSeconds()
        {
            string root = SuiteTestHelpers.ResolveRepoRoot();
            string[] exeCandidates =
            {
                Path.Combine(root, "Dpb2Supervisor", "Dpb2Supervisor.App", "bin", "Release", "net10.0-windows", "Dpb2Supervisor.App.exe"),
                Path.Combine(root, "Dpb2Supervisor", "Dpb2Supervisor.App", "bin", "Debug", "net10.0-windows", "Dpb2Supervisor.App.exe")
            };
            string exePath = Array.Find(exeCandidates, File.Exists);
            Assert.False(string.IsNullOrWhiteSpace(exePath), "Dpb2Supervisor.App.exe must be built before running smoke-check CLI test.");

            string tempCfgPath = Path.Combine(Path.GetTempPath(), $"dpb2-empty-backoff-{Guid.NewGuid():N}.json");
            File.WriteAllText(tempCfgPath, "{\"Supervisor\":{\"SupervisorPort\":59991,\"BackoffSeconds\":[]}}");

            Process proc = null;
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = $"--smoke-check --config \"{tempCfgPath}\"",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                proc = Process.Start(psi);
                Assert.NotNull(proc);

                bool exited = proc.WaitForExit(5000);
                if (!exited)
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    Assert.Fail("Dpb2Supervisor.App.exe --smoke-check with empty BackoffSeconds did not exit within 5000ms.");
                }

                string stderr = proc.StandardError.ReadToEnd();
                Assert.Equal(1, proc.ExitCode);
                Assert.Contains("BackoffSeconds", stderr);
            }
            finally
            {
                proc?.Dispose();
                try { if (File.Exists(tempCfgPath)) File.Delete(tempCfgPath); } catch { }
            }
        }
    }
}
