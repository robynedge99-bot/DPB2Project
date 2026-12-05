using System;
using System.IO;

namespace ForbiddenRitesSuite.Bot
{
    /// <summary>
    /// Resolves optional workspace-relative paths without hardcoding machine-specific user directories.
    /// Checks the <c>DPB2_WORKSPACE</c> environment variable first, then walks parent directories
    /// from <see cref="AppDomain.CurrentDomain"/> and <see cref="Directory.GetCurrentDirectory"/>.
    /// </summary>
    internal static class WorkspacePathResolver
    {
        private static readonly Lazy<string> CachedWorkspaceRoot = new Lazy<string>(DiscoverWorkspaceRoot);

        public static string WorkspaceRoot => CachedWorkspaceRoot.Value;

        public static string CombineWorkspace(params string[] relativeParts)
        {
            string root = WorkspaceRoot;
            if (string.IsNullOrWhiteSpace(root) || relativeParts == null || relativeParts.Length == 0)
                return null;

            string[] all = new string[relativeParts.Length + 1];
            all[0] = root;
            Array.Copy(relativeParts, 0, all, 1, relativeParts.Length);
            return Path.Combine(all);
        }

        private static string DiscoverWorkspaceRoot()
        {
            string envRoot = Environment.GetEnvironmentVariable("DPB2_WORKSPACE");
            if (!string.IsNullOrWhiteSpace(envRoot) && Directory.Exists(envRoot))
                return envRoot;

            string[] seeds =
            {
                AppDomain.CurrentDomain.BaseDirectory,
                Directory.GetCurrentDirectory()
            };

            foreach (string seed in seeds)
            {
                if (string.IsNullOrWhiteSpace(seed) || !Directory.Exists(seed))
                    continue;

                var dir = new DirectoryInfo(seed);
                for (int i = 0; i < 6 && dir != null; i++, dir = dir.Parent)
                {
                    if (Directory.Exists(Path.Combine(dir.FullName, "BuildProfiles")) ||
                        Directory.Exists(Path.Combine(dir.FullName, "ForbiddenRitesSuite")))
                    {
                        return dir.FullName;
                    }
                }
            }

            return null;
        }
    }
}
