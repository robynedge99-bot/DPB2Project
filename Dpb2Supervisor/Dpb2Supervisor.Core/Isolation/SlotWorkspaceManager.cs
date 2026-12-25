using System.Diagnostics;
using Dpb2Supervisor.Core.Models;

namespace Dpb2Supervisor.Core.Isolation;

/// <summary>
/// Provisions isolated per-slot directory layouts (redirected Documents, Settings, Logs, Plugins)
/// and optionally creates NTFS directory junctions to immutable shared folders inside the master DPB2 directory.
/// </summary>
public sealed class SlotWorkspaceManager
{
    /// <summary>
    /// Directories inside a master DPB2 installation that are safe to share via read-only/junction references.
    /// Mutable per-slot directories (Settings, Logs, Plugins, CompiledAssemblies) remain isolated per slot.
    /// </summary>
    public static readonly string[] SharedMasterSubdirectories =
    {
        "Help",
        "Localization",
        "runtimes"
    };

    /// <summary>
    /// Ensures the isolated directory skeleton exists for the given slot.
    /// When <paramref name="createJunctions"/> is true and <paramref name="masterDpb2Dir"/> exists,
    /// creates NTFS directory junctions for immutable shared subdirectories on Windows.
    /// </summary>
    public SlotWorkspaceResult EnsureWorkspace(
        SlotConfig slot,
        string? masterDpb2Dir = null,
        bool createJunctions = true)
    {
        ArgumentNullException.ThrowIfNull(slot);
        if (string.IsNullOrWhiteSpace(slot.SlotWorkspaceDir))
            throw new ArgumentException("SlotWorkspaceDir must not be empty.", nameof(slot));

        string docsDir = slot.GetRedirectedDocumentsDir();
        string dpbDir = slot.GetDpb2Dir();
        string settingsDir = Path.Combine(dpbDir, "Settings");
        string logsDir = Path.Combine(dpbDir, "Logs");
        string pluginsDir = Path.Combine(dpbDir, "Plugins");
        string compiledDir = Path.Combine(dpbDir, "CompiledAssemblies");

        Directory.CreateDirectory(docsDir);
        Directory.CreateDirectory(dpbDir);
        Directory.CreateDirectory(settingsDir);
        Directory.CreateDirectory(logsDir);
        Directory.CreateDirectory(pluginsDir);
        Directory.CreateDirectory(compiledDir);

        var createdJunctions = new List<string>();

        if (createJunctions &&
            OperatingSystem.IsWindows() &&
            !string.IsNullOrWhiteSpace(masterDpb2Dir) &&
            Directory.Exists(masterDpb2Dir))
        {
            foreach (string sub in SharedMasterSubdirectories)
            {
                string source = Path.Combine(masterDpb2Dir, sub);
                string link = Path.Combine(dpbDir, sub);
                if (!Directory.Exists(source) || Directory.Exists(link) || File.Exists(link))
                {
                    continue;
                }

                if (TryCreateDirectoryJunction(link, source))
                {
                    createdJunctions.Add(sub);
                }
            }
        }

        return new SlotWorkspaceResult(
            slot.SlotId,
            slot.SlotWorkspaceDir,
            docsDir,
            dpbDir,
            settingsDir,
            logsDir,
            pluginsDir,
            createdJunctions);
    }

    private static bool TryCreateDirectoryJunction(string linkPath, string targetPath)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c mklink /J \"{linkPath}\" \"{targetPath}\"",
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var proc = Process.Start(psi);
            if (proc is null)
                return false;

            proc.WaitForExit(5000);
            return proc.ExitCode == 0 && Directory.Exists(linkPath);
        }
        catch
        {
            return false;
        }
    }
}

public sealed record SlotWorkspaceResult(
    string SlotId,
    string SlotWorkspaceDir,
    string RedirectedDocumentsDir,
    string Dpb2Dir,
    string SettingsDir,
    string LogsDir,
    string PluginsDir,
    IReadOnlyList<string> CreatedJunctions);
