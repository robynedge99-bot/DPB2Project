using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using DreamPoeBot.Loki.Bot;
using ForbiddenRitesSuite.Bot;
using ForbiddenRitesSuite.Mover;
using ForbiddenRitesSuite.Routine;
using McpEval;
using Xunit;
using BotImpl = ForbiddenRitesSuite.Bot.ForbiddenRitesBot;
using LokiMessage = DreamPoeBot.Loki.Bot.Message;
using MoverImpl = ForbiddenRitesSuite.Mover.ForbiddenRitesMover;
using RoutineImpl = ForbiddenRitesSuite.Routine.ForbiddenRitesRoutine;

namespace ForbiddenRitesSuite.Tests
{
    internal static class SuiteTestHelpers
    {
        public static string ReadPartialSources(string dir, string baseNameWithoutExt)
        {
            string exact = Path.Combine(dir, baseNameWithoutExt + ".cs");
            var files = Directory.Exists(dir)
                ? Directory.GetFiles(dir, baseNameWithoutExt + ".*.cs")
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                    .ToList()
                : new System.Collections.Generic.List<string>();
            if (File.Exists(exact)) files.Insert(0, exact);
            return string.Join(Environment.NewLine, files.Select(File.ReadAllText));
        }

        public static string ResolveRepoRoot()
        {
            string[] starts =
            {
                AppContext.BaseDirectory,
                Directory.GetCurrentDirectory()
            };

            foreach (string start in starts)
            {
                if (string.IsNullOrWhiteSpace(start))
                    continue;

                var dir = new DirectoryInfo(start);
                while (dir != null)
                {
                    if (File.Exists(Path.Combine(dir.FullName, "AGENTS.md")) &&
                        Directory.Exists(Path.Combine(dir.FullName, "ForbiddenRitesSuite")))
                    {
                        return dir.FullName;
                    }
                    dir = dir.Parent;
                }
            }

            throw new DirectoryNotFoundException("Could not locate POE2 repository root containing AGENTS.md and ForbiddenRitesSuite.");
        }

        public static int GetFreeTcpPort()
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
    }

    public class R1BoundaryAndLifecycleTests
    {
        [Fact]
        public void ActiveWorkspaceFiles_ContainZeroExcludedLegacyOrBypassReferences()
        {
            string root = SuiteTestHelpers.ResolveRepoRoot();
            string[] activeDirs =
            {
                "ForbiddenRitesSuite",
                "Dpb2Supervisor",
                "ForbiddenRitesMarketApp",
                "DPBMcpEval",
                "scripts",
                "dpb2-academy-starter"
            };
            string[] extensions = { ".cs", ".csproj", ".props", ".sln", ".ps1", ".py", ".json" };
            string[] forbiddenPatterns =
            {
                "DreamPoeBot_" + "Slayed",
                "0.4.5." + "94",
                "Auth" + "Bypass",
                "License" + "Bypass",
                "Drm" + "Bypass",
                "Bypass" + "Drm"
            };

            var hits = new List<string>();
            foreach (string relDir in activeDirs)
            {
                string fullDir = Path.Combine(root, relDir);
                if (!Directory.Exists(fullDir))
                    continue;

                foreach (string file in Directory.EnumerateFiles(fullDir, "*.*", SearchOption.AllDirectories))
                {
                    if (file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) ||
                        file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) ||
                        file.Contains($"{Path.DirectorySeparatorChar}node_modules{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
                        continue;

                    string ext = Path.GetExtension(file);
                    if (!extensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
                        continue;

                    if (Path.GetFileName(file).Equals("Test-R1Boundary.ps1", StringComparison.OrdinalIgnoreCase))
                        continue;

                    string content = File.ReadAllText(file);
                    foreach (string forbidden in forbiddenPatterns)
                    {
                        if (content.Contains(forbidden, StringComparison.OrdinalIgnoreCase))
                            hits.Add($"{Path.GetRelativePath(root, file)} -> {forbidden}");
                    }
                }
            }

            Assert.Empty(hits);
        }

        [Fact]
        public void ExtensionProjects_ReferenceHostAssembliesWithPrivateFalse_AndZeroCopiedHostDllsInPlugins()
        {
            string root = SuiteTestHelpers.ResolveRepoRoot();
            string[] hostAssemblies = { "DreamPoeBot", "log4net", "Newtonsoft.Json" };
            string[] xmlFiles =
            {
                Path.Combine(root, "ForbiddenRitesSuite", "Directory.Build.props"),
                Path.Combine(root, "DPBMcpEval", "McpEval.csproj")
            };

            bool sawDreamPoeBotRef = false;
            foreach (string xmlPath in xmlFiles)
            {
                var doc = XDocument.Load(xmlPath);
                foreach (var reference in doc.Descendants("Reference"))
                {
                    string include = (reference.Attribute("Include")?.Value ?? string.Empty).Split(',')[0].Trim();
                    if (!hostAssemblies.Contains(include, StringComparer.OrdinalIgnoreCase))
                        continue;

                    string privVal = reference.Element("Private")?.Value?.Trim();
                    Assert.Equal("false", privVal, ignoreCase: true);
                    if (include.Equals("DreamPoeBot", StringComparison.OrdinalIgnoreCase))
                        sawDreamPoeBotRef = true;
                }
            }

            Assert.True(sawDreamPoeBotRef);

            string livePluginsDir = Path.Combine(root, "DPB2_Live", "Plugins");
            if (Directory.Exists(livePluginsDir))
            {
                string[] forbiddenHostDlls = { "DreamPoeBot.dll", "SoftMagic.dll", "RecastManaged.dll", "log4net.dll", "Newtonsoft.Json.dll" };
                var copied = Directory.EnumerateFiles(livePluginsDir, "*.dll", SearchOption.AllDirectories)
                    .Where(p => forbiddenHostDlls.Contains(Path.GetFileName(p), StringComparer.OrdinalIgnoreCase))
                    .Select(p => Path.GetRelativePath(root, p))
                    .ToList();
                Assert.Empty(copied);
            }
        }

        [Fact]
        public void ForbiddenRitesSuite_ContainsZeroBlockingThreadCalls()
        {
            string root = SuiteTestHelpers.ResolveRepoRoot();
            string suiteDir = Path.Combine(root, "ForbiddenRitesSuite");
            string sleepToken = "Thread." + "Sleep(";
            string taskRunToken = "Task." + "Run(";
            var blockingPattern = new Regex(@"\b(?:" + Regex.Escape("Thread." + "Sleep") + @"|" + Regex.Escape("Task." + "Run") + @")\s*\(");

            var violations = new List<string>();
            foreach (string csFile in Directory.EnumerateFiles(suiteDir, "*.cs", SearchOption.AllDirectories))
            {
                if (csFile.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) ||
                    csFile.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
                    continue;

                string[] lines = File.ReadAllLines(csFile);
                for (int i = 0; i < lines.Length; i++)
                {
                    string trimmed = lines[i].TrimStart();
                    if (trimmed.StartsWith("//", StringComparison.Ordinal) ||
                        trimmed.StartsWith("/*", StringComparison.Ordinal) ||
                        trimmed.StartsWith("*", StringComparison.Ordinal))
                        continue;

                    string codeOnly = lines[i].Split(new[] { "//" }, 2, StringSplitOptions.None)[0];
                    if (blockingPattern.IsMatch(codeOnly) ||
                        codeOnly.Contains(sleepToken, StringComparison.Ordinal) ||
                        codeOnly.Contains(taskRunToken, StringComparison.Ordinal))
                    {
                        violations.Add($"{Path.GetRelativePath(root, csFile)}:{i + 1}");
                    }
                }
            }

            Assert.Empty(violations);
        }

        [Theory]
        [InlineData(typeof(BotImpl), typeof(IBot))]
        [InlineData(typeof(RoutineImpl), typeof(IRoutine))]
        [InlineData(typeof(MoverImpl), typeof(IPlayerMover))]
        [InlineData(typeof(McpEvalPlugin), typeof(IPlugin))]
        public void ExtensionEntrypoints_ArePublicConcreteWithParameterlessConstructor(Type implType, Type contractInterface)
        {
            Assert.True(implType.IsPublic);
            Assert.False(implType.IsAbstract);
            Assert.True(contractInterface.IsAssignableFrom(implType));
            Assert.NotNull(implType.GetConstructor(Type.EmptyTypes));
        }

        [Fact]
        public void ForbiddenRitesBot_MessageHasThreadStaticReentrancyGuard()
        {
            FieldInfo guardField = typeof(BotImpl).GetField("_isHandlingMessage", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(guardField);
            Assert.Equal(typeof(bool), guardField.FieldType);
            Assert.NotNull(guardField.GetCustomAttribute<ThreadStaticAttribute>());

            // Simulate re-entrant call while _isHandlingMessage is already true: returns Unprocessed without stack overflow
            var bot = (BotImpl)RuntimeHelpers.GetUninitializedObject(typeof(BotImpl));
            try
            {
                guardField.SetValue(null, true);
                var result = bot.Message(new LokiMessage("GetTaskManager"));
                Assert.Equal(MessageResult.Unprocessed, result);
            }
            finally
            {
                guardField.SetValue(null, false);
            }
        }

        [Fact]
        public void ForbiddenRitesBot_ExecuteShutdownSequence_ReleasesAllKeysAndDisablesHookInExactOrder()
        {
            var bot = new BotImpl();
            var callLog = new List<string>();
            bool hookActive = true;

            var hooks = new BotImpl.BotShutdownHooks
            {
                StopMarketBridge = () => callLog.Add("MarketBridgeService.Stop"),
                FlushMapSessionState = () => callLog.Add("MapSessionStateStore.Flush"),
                StopTaskManager = () => callLog.Add("TaskManager.Stop"),
                StopPlugins = () => callLog.Add("Plugins.Stop"),
                StopRoutine = () => callLog.Add("Routine.Stop"),
                StopMover = () => callLog.Add("Mover.Stop"),
                ClearAllKeyStates = () => callLog.Add("ProcessHookManager.ClearAllKeyStates"),
                ReleaseAllKeys = () => callLog.Add("Input.ReleaseAllKeys"),
                IsProcessHookEnabled = () => hookActive,
                DisableProcessHook = () =>
                {
                    hookActive = false;
                    callLog.Add("ProcessHookManager.Disable");
                },
                DisposeCoroutine = () => callLog.Add("Coroutine.Dispose"),
                BroadcastStoppedEvent = () => callLog.Add("BroadcastStoppedEvent")
            };

            IReadOnlyList<string> steps = bot.ExecuteShutdownSequence(hooks);

            string[] expectedOrder =
            {
                "MarketBridgeService.Stop",
                "MapSessionStateStore.Flush",
                "TaskManager.Stop",
                "Plugins.Stop",
                "Routine.Stop",
                "Mover.Stop",
                "ProcessHookManager.ClearAllKeyStates",
                "Input.ReleaseAllKeys",
                "ProcessHookManager.Disable",
                "Coroutine.Dispose",
                "BroadcastStoppedEvent"
            };

            Assert.Equal(expectedOrder, steps);
            Assert.Equal(expectedOrder, callLog);
            Assert.False(hookActive);

            // Second shutdown when hook is already disabled must skip DisableProcessHook while still releasing keys
            callLog.Clear();
            IReadOnlyList<string> secondSteps = bot.ExecuteShutdownSequence(hooks);
            Assert.DoesNotContain("ProcessHookManager.Disable", secondSteps);
            Assert.Contains("ProcessHookManager.ClearAllKeyStates", secondSteps);
            Assert.Contains("Input.ReleaseAllKeys", secondSteps);
        }
    }
}
