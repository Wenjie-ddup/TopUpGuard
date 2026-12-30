using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TopUpGuard.Battery
{
    public static class VantagePathResolver
    {
        public static string ResolveLatestAddinDir(string rootDir = null)
        {
            var root = rootDir ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "Lenovo", "Vantage", "Addins", "IdeaNotebookAddin");

            if (!Directory.Exists(root))
            {
                throw new DirectoryNotFoundException("Lenovo IdeaNotebookAddin directory not found: " + root);
            }

            var complete = Directory.GetDirectories(root)
                .Where(HasRequiredDlls)
                .Select(CreateCandidate)
                .ToList();

            if (complete.Count == 0)
            {
                throw new DirectoryNotFoundException("No complete IdeaNotebookAddin version folder under: " + root);
            }

            var versioned = complete.Where(c => c.Version != null).ToList();
            Candidate best;
            if (versioned.Count > 0)
            {
                best = versioned
                    .OrderByDescending(c => c.Version)
                    .ThenByDescending(c => c.LastWriteTimeUtc)
                    .First();
            }
            else
            {
                best = complete.OrderByDescending(c => c.LastWriteTimeUtc).First();
            }

            return Path.GetFullPath(best.Path);
        }

        private static bool HasRequiredDlls(string directory)
        {
            return File.Exists(Path.Combine(directory, "BatteryManagementContract.dll"))
                && File.Exists(Path.Combine(directory, "IdeaBatteryAgent.dll"));
        }

        private static Candidate CreateCandidate(string path)
        {
            Version version;
            Version.TryParse(Path.GetFileName(path), out version);
            return new Candidate
            {
                Path = path,
                Version = version,
                LastWriteTimeUtc = Directory.GetLastWriteTimeUtc(path)
            };
        }

        private sealed class Candidate
        {
            public string Path { get; set; }
            public Version Version { get; set; }
            public DateTime LastWriteTimeUtc { get; set; }
        }
    }
}
