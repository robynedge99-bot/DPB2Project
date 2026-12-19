using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using Dpb2Supervisor.Core.Models;
using ForbiddenRitesMarketApp.Services;
using ForbiddenRitesSuite.Bot;
using McpEval;
using Xunit;

namespace ForbiddenRitesSuite.Tests
{
    public class ChallengerBoundaryProbesTests
    {
        private static string CreateTempFixtureDir(string prefix)
        {
            string dir = Path.Combine(Path.GetTempPath(), $"{prefix}-{Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static (int ExitCode, string Stdout, string Stderr) RunPowerShellFile(string scriptPath, string args)
        {
            var psi = new ProcessStartInfo
            {
                FileName = "powershell",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{scriptPath}\" {args}",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var proc = Process.Start(psi)!;
            string stdout = proc.StandardOutput.ReadToEnd();
            string stderr = proc.StandardError.ReadToEnd();
            Assert.True(proc.WaitForExit(15000), "PowerShell process timed out.");
            return (proc.ExitCode, stdout, stderr);
        }

        [Fact]
        public void TestR1Boundary_SingleLineCSharpFile_DoesNotCrashWithTrimStartOnChar()
        {
            string root = SuiteTestHelpers.ResolveRepoRoot();
            string fixture = CreateTempFixtureDir("r1-singleline");
            try
            {
                Directory.CreateDirectory(Path.Combine(fixture, "scripts"));
                Directory.CreateDirectory(Path.Combine(fixture, "DPB2_Live"));
                Directory.CreateDirectory(Path.Combine(fixture, "ForbiddenRitesSuite", "Bot"));

                File.Copy(Path.Combine(root, "scripts", "Test-R1Boundary.ps1"), Path.Combine(fixture, "scripts", "Test-R1Boundary.ps1"));
                foreach (string dll in new[] { "DreamPoeBot.dll", "SoftMagic.dll", "RecastManaged.dll", "log4net.dll", "Newtonsoft.Json.dll" })
                    File.Copy(Path.Combine(root, "DPB2_Live", dll), Path.Combine(fixture, "DPB2_Live", dll));

                File.WriteAllText(
                    Path.Combine(fixture, "ForbiddenRitesSuite", "Bot", "Valid.csproj"),
                    "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><Reference Include=\"DreamPoeBot\"><Private>false</Private></Reference></ItemGroup></Project>");

                // Single-line .cs file without trailing newline causes PS 5.1 Get-Content to return scalar [string]
                File.WriteAllText(
                    Path.Combine(fixture, "ForbiddenRitesSuite", "Bot", "OneLine.cs"),
                    "namespace Demo { public class OneLine { } }");

                var (exitCode, stdout, stderr) = RunPowerShellFile(
                    Path.Combine(fixture, "scripts", "Test-R1Boundary.ps1"),
                    $"-DpbDirectory \"{Path.Combine(fixture, "DPB2_Live")}\" -JsonOutput");

                Assert.DoesNotContain("TrimStart", stderr, StringComparison.OrdinalIgnoreCase);
                Assert.Equal(0, exitCode);
                Assert.Contains("\"Passed\":  true", stdout);
            }
            finally
            {
                try { Directory.Delete(fixture, true); } catch { }
            }
        }

        [Fact]
        public void TestR1Boundary_DetectsInlineBlockCommentBypass_ExtractedPluginHostDll_AndSlnxViolation()
        {
            string root = SuiteTestHelpers.ResolveRepoRoot();
            string fixture = CreateTempFixtureDir("r1-gaps");
            try
            {
                Directory.CreateDirectory(Path.Combine(fixture, "scripts"));
                Directory.CreateDirectory(Path.Combine(fixture, "extracted", "DPB2_0.4.5.104", "Plugins", "FakePlugin"));
                Directory.CreateDirectory(Path.Combine(fixture, "ForbiddenRitesSuite", "Bot"));
                Directory.CreateDirectory(Path.Combine(fixture, "Dpb2Supervisor"));

                File.Copy(Path.Combine(root, "scripts", "Test-R1Boundary.ps1"), Path.Combine(fixture, "scripts", "Test-R1Boundary.ps1"));
                foreach (string dll in new[] { "DreamPoeBot.dll", "SoftMagic.dll", "RecastManaged.dll", "log4net.dll", "Newtonsoft.Json.dll" })
                    File.Copy(Path.Combine(root, "extracted", "DPB2_0.4.5.104", dll), Path.Combine(fixture, "extracted", "DPB2_0.4.5.104", dll));

                File.WriteAllText(
                    Path.Combine(fixture, "ForbiddenRitesSuite", "Bot", "Valid.csproj"),
                    "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><Reference Include=\"DreamPoeBot\"><Private>false</Private></Reference></ItemGroup></Project>");

                string taskRunToken = "Task." + "Run(() => {});";
                string legacyVer = "0.4.5." + "94";

                // 1. Code following /* ... */ on same line
                File.WriteAllText(
                    Path.Combine(fixture, "ForbiddenRitesSuite", "Bot", "Sneaky.cs"),
                    $"namespace Demo {{\n  public class S {{\n    void M() {{\n      /* inline */ {taskRunToken}\n    }}\n  }}\n}}\n");

                // 2. Copied host DLL in extracted\DPB2_0.4.5.104\Plugins\FakePlugin
                File.WriteAllText(
                    Path.Combine(fixture, "extracted", "DPB2_0.4.5.104", "Plugins", "FakePlugin", "DreamPoeBot.dll"),
                    "stub");

                // 3. Excluded version inside .slnx
                File.WriteAllText(
                    Path.Combine(fixture, "Dpb2Supervisor", "Test.slnx"),
                    $"<Solution>\n  <Folder Name=\"{legacyVer}\" />\n</Solution>\n");

                var (exitCode, stdout, _) = RunPowerShellFile(
                    Path.Combine(fixture, "scripts", "Test-R1Boundary.ps1"),
                    $"-DpbDirectory \"{Path.Combine(fixture, "extracted", "DPB2_0.4.5.104")}\" -JsonOutput");

                Assert.Equal(1, exitCode);
                Assert.Contains("Sneaky.cs", stdout);
                Assert.Contains("FakePlugin", stdout);
                Assert.Contains("Test.slnx", stdout);
            }
            finally
            {
                try { Directory.Delete(fixture, true); } catch { }
            }
        }

        [Fact]
        public async Task McpHttpServer_RapidConcurrentAndInflightStop_ReleasesPortWithin2Seconds()
        {
            int port = SuiteTestHelpers.GetFreeTcpPort();
            using var server = new McpHttpServer(port);

            // Stop before Start is a no-op
            server.Stop();
            Assert.False(server.IsRunning);

            // Double Start is idempotent
            server.Start();
            server.Start();
            Assert.True(server.IsRunning);

            // Stop while an active slow POST request is mid-body
            using (var tcp = new TcpClient("127.0.0.1", port))
            {
                NetworkStream ns = tcp.GetStream();
                byte[] partial = Encoding.ASCII.GetBytes($"POST /mcp HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nContent-Length: 1024\r\n\r\n{{\"jsonrpc\":");
                await ns.WriteAsync(partial, 0, partial.Length);
                await ns.FlushAsync();
                await Task.Delay(75);

                var sw = Stopwatch.StartNew();
                server.Stop();
                sw.Stop();
                Assert.False(server.IsRunning);
                Assert.True(sw.ElapsedMilliseconds <= 2000, $"McpHttpServer.Stop took {sw.ElapsedMilliseconds}ms");
            }

            // Restart same instance + verify health
            server.Start();
            Assert.True(server.IsRunning);
            using (var http = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(2) })
            {
                using HttpResponseMessage resp = await http.GetAsync($"http://127.0.0.1:{port}/health");
                resp.EnsureSuccessStatusCode();
            }
            server.Stop();

            // Ephemeral port released to a brand-new instance even before Dispose()
            using var server2 = new McpHttpServer(port);
            server2.Start();
            Assert.True(server2.IsRunning);
            server2.Stop();

            // Concurrent Start/Stop stress
            var tasks = new List<Task>();
            for (int i = 0; i < 8; i++)
            {
                int idx = i;
                tasks.Add(Task.Run(() =>
                {
                    if (idx % 2 == 0) server.Start();
                    else server.Stop();
                }));
            }
            await Task.WhenAll(tasks);
            server.Stop();
            Assert.False(server.IsRunning);
        }

        [Fact]
        public async Task LocalTradeProxyServer_RapidConcurrentAndInflightStop_ReleasesPortWithin2Seconds()
        {
            int port = SuiteTestHelpers.GetFreeTcpPort();
            var trade2 = new Trade2Client();
            using var proxy = new LocalTradeProxyServer(trade2, port);

            proxy.Stop();
            Assert.False(proxy.IsRunning);

            proxy.Start();
            proxy.Start();
            Assert.True(proxy.IsRunning);

            using (var tcp = new TcpClient("127.0.0.1", port))
            {
                NetworkStream ns = tcp.GetStream();
                byte[] partial = Encoding.ASCII.GetBytes($"POST /api/trade2/price-check HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nContent-Length: 1024\r\n\r\n{{");
                await ns.WriteAsync(partial, 0, partial.Length);
                await ns.FlushAsync();
                await Task.Delay(75);

                var sw = Stopwatch.StartNew();
                proxy.Stop();
                sw.Stop();
                Assert.False(proxy.IsRunning);
                Assert.True(sw.ElapsedMilliseconds <= 2000, $"LocalTradeProxyServer.Stop took {sw.ElapsedMilliseconds}ms");
            }

            proxy.Start();
            Assert.True(proxy.IsRunning);
            using (var http = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(2) })
            {
                using HttpResponseMessage resp = await http.GetAsync($"http://127.0.0.1:{port}/api/session/status");
                resp.EnsureSuccessStatusCode();
            }
            proxy.Stop();

            using var proxy2 = new LocalTradeProxyServer(trade2, port);
            proxy2.Start();
            Assert.True(proxy2.IsRunning);
            proxy2.Stop();
        }

        [Fact]
        public async Task MarketBridgeService_RapidConcurrentAndInflightStop_ReleasesPortWithin2Seconds()
        {
            int port = SuiteTestHelpers.GetFreeTcpPort();
            MarketBridgeService.Stop();
            try
            {
                Assert.False(MarketBridgeService.IsRunning);

                MarketBridgeService.Start(port);
                MarketBridgeService.Start(port);
                Assert.True(MarketBridgeService.IsRunning);

                using (var tcp = new TcpClient("127.0.0.1", port))
                {
                    NetworkStream ns = tcp.GetStream();
                    byte[] partial = Encoding.ASCII.GetBytes($"POST /api/queue-buy HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nContent-Length: 1024\r\n\r\n{{");
                    await ns.WriteAsync(partial, 0, partial.Length);
                    await ns.FlushAsync();
                    await Task.Delay(75);

                    var sw = Stopwatch.StartNew();
                    MarketBridgeService.Stop();
                    sw.Stop();
                    Assert.False(MarketBridgeService.IsRunning);
                    Assert.True(sw.ElapsedMilliseconds <= 2000, $"MarketBridgeService.Stop took {sw.ElapsedMilliseconds}ms");
                }

                MarketBridgeService.Start(port);
                Assert.True(MarketBridgeService.IsRunning);
                using (var http = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(2) })
                {
                    using HttpResponseMessage resp = await http.GetAsync($"http://127.0.0.1:{port}/api/health");
                    resp.EnsureSuccessStatusCode();
                }
                MarketBridgeService.Stop();
                Assert.False(MarketBridgeService.IsRunning);
            }
            finally
            {
                MarketBridgeService.Stop();
            }
        }

        [Fact]
        public void ForbiddenRitesSettings_ValidateJson_HandlesAdversarialInputsAndBigIntegerOverflow()
        {
            Assert.False(ForbiddenRitesSettings.ValidateJson(null, out _));
            Assert.False(ForbiddenRitesSettings.ValidateJson(string.Empty, out _));
            Assert.False(ForbiddenRitesSettings.ValidateJson("   ", out _));
            Assert.False(ForbiddenRitesSettings.ValidateJson("{malformed", out _));
            Assert.False(ForbiddenRitesSettings.ValidateJson("[1,2,3]", out _));
            Assert.False(ForbiddenRitesSettings.ValidateJson("null", out _));
            Assert.False(ForbiddenRitesSettings.ValidateJson("{\"LifeFlaskPercent\": 50.5}", out _));
            Assert.False(ForbiddenRitesSettings.ValidateJson("{\"ChaosCashOutMinExaltValue\": NaN}", out _));
            Assert.False(ForbiddenRitesSettings.ValidateJson("{\"ChaosCashOutMinExaltValue\": -0.1}", out _));
            Assert.False(ForbiddenRitesSettings.ValidateJson("{\"MinGoldReserveFloor\": -1}", out _));
            Assert.False(ForbiddenRitesSettings.ValidateJson("{\"ActiveTrade2League\": \"   \"}", out _));
            Assert.False(ForbiddenRitesSettings.ValidateJson("{\"EnableDedicatedFarm\": true}", out _));

            // Exact min/max boundary values pass
            Assert.True(ForbiddenRitesSettings.ValidateJson(
                "{\"LifeFlaskPercent\":15,\"ManaFlaskPercent\":10,\"EnergyShieldSkillPercent\":15,\"CombatRange\":20,\"LootRange\":15,\"RepriceIntervalMinutes\":5,\"RepriceMarkdownPercent\":1,\"MaxWaystoneStockPerTier\":1,\"MaxTabletStockPerType\":1,\"MinExaltReserveForTier2Crafting\":5,\"TradeSellerMinValueEx\":1,\"TradeSellerBuyerTimeoutSeconds\":10}",
                out var minErrs));
            Assert.Empty(minErrs);

            Assert.True(ForbiddenRitesSettings.ValidateJson(
                "{\"LifeFlaskPercent\":95,\"ManaFlaskPercent\":90,\"EnergyShieldSkillPercent\":90,\"CombatRange\":95,\"LootRange\":85,\"RepriceIntervalMinutes\":1440,\"RepriceMarkdownPercent\":90,\"MaxWaystoneStockPerTier\":100,\"MaxTabletStockPerType\":500,\"MinExaltReserveForTier2Crafting\":10000,\"TradeSellerMinValueEx\":100000,\"TradeSellerBuyerTimeoutSeconds\":300}",
                out var maxErrs));
            Assert.Empty(maxErrs);

            // BigInteger JSON integer (> Int64.MaxValue) must return validation error instead of throwing InvalidCastException
            bool bigIntValid = ForbiddenRitesSettings.ValidateJson("{\"LifeFlaskPercent\": 99999999999999999999999}", out var bigIntErrs);
            Assert.False(bigIntValid);
            Assert.NotEmpty(bigIntErrs);
        }

        [Fact]
        public void SupervisorConfigValidator_EnforcesExactBoundariesAndTimeZones()
        {
            Assert.False(SupervisorConfigValidator.Validate(null, out _));

            var okMin = new SupervisorConfig
            {
                SupervisorPort = 1024,
                StuckThresholdSeconds = 10,
                CombatStallSeconds = 10
            };
            okMin.PlaySchedule.TimeZoneId = "UTC";
            okMin.PlaySchedule.MinJitterMinutes = 0;
            okMin.PlaySchedule.MaxJitterMinutes = 0;
            Assert.True(SupervisorConfigValidator.Validate(okMin, out var minErr));
            Assert.Empty(minErr);

            var okMax = new SupervisorConfig { SupervisorPort = 65535 };
            okMax.PlaySchedule.TimeZoneId = "Local";
            Assert.True(SupervisorConfigValidator.Validate(okMax, out var maxErr));
            Assert.Empty(maxErr);

            var bad = new SupervisorConfig
            {
                SupervisorPort = 1023,
                StuckThresholdSeconds = 9,
                CombatStallSeconds = 8,
                McpEvalBaseUrl = "ftp://127.0.0.1:5100",
                BackoffSeconds = Array.Empty<int>()
            };
            bad.PlaySchedule.TimeZoneId = "Invalid/Mars_Zone";
            bad.PlaySchedule.MinJitterMinutes = -1;
            bad.PlaySchedule.MaxJitterMinutes = -2;

            Assert.False(SupervisorConfigValidator.Validate(bad, out var errs));
            Assert.Contains(errs, e => e.Contains("SupervisorPort"));
            Assert.Contains(errs, e => e.Contains("StuckThresholdSeconds"));
            Assert.Contains(errs, e => e.Contains("CombatStallSeconds"));
            Assert.Contains(errs, e => e.Contains("McpEvalBaseUrl"));
            Assert.Contains(errs, e => e.Contains("BackoffSeconds"));
            Assert.Contains(errs, e => e.Contains("TimeZoneId"));
            Assert.Contains(errs, e => e.Contains("MinJitterMinutes"));
            Assert.Contains(errs, e => e.Contains("MaxJitterMinutes"));

            var highPort = new SupervisorConfig { SupervisorPort = 65536 };
            Assert.False(SupervisorConfigValidator.Validate(highPort, out var portErrs));
            Assert.Contains(portErrs, e => e.Contains("SupervisorPort"));
        }
    }
}
