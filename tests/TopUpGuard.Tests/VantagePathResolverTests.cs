using System;
using System.IO;
using TopUpGuard.Battery;
using Xunit;

namespace TopUpGuard.Tests
{
    public sealed class VantagePathResolverTests
    {
        [Fact]
        public void Resolve_PicksHighestSemanticVersionAmongCompleteDirs()
        {
            var root = CreateTempDir();
            try
            {
                MakeAddinDir(root, "1.0.9.9", includeContract: true);
                MakeAddinDir(root, "1.0.13.79", includeContract: true);
                MakeAddinDir(root, "9.9.9.9", includeContract: false);

                var first = VantagePathResolver.ResolveLatestAddinDir(root);
                Assert.Equal(Path.GetFullPath(Path.Combine(root, "1.0.13.79")), Path.GetFullPath(first));

                MakeAddinDir(root, "2.0.0.1", includeContract: true);
                var second = VantagePathResolver.ResolveLatestAddinDir(root);
                Assert.Equal(Path.GetFullPath(Path.Combine(root, "2.0.0.1")), Path.GetFullPath(second));
            }
            finally
            {
                DeleteQuietly(root);
            }
        }

        [Fact]
        public void Resolve_FallsBackToNewestWriteTime_WhenNoVersionFolders()
        {
            var root = CreateTempDir();
            try
            {
                var older = MakeAddinDir(root, "latest", includeContract: true);
                var newer = MakeAddinDir(root, "addin", includeContract: true);
                Directory.SetLastWriteTimeUtc(older, new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc));
                Directory.SetLastWriteTimeUtc(newer, new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc));

                var resolved = VantagePathResolver.ResolveLatestAddinDir(root);
                Assert.Equal(Path.GetFullPath(newer), Path.GetFullPath(resolved));
            }
            finally
            {
                DeleteQuietly(root);
            }
        }

        [Fact]
        public void Resolve_ThrowsDirectoryNotFound_WhenNothingComplete()
        {
            var root = CreateTempDir();
            try
            {
                Assert.Throws<DirectoryNotFoundException>(() => VantagePathResolver.ResolveLatestAddinDir(root));
            }
            finally
            {
                DeleteQuietly(root);
            }
        }

        private static string CreateTempDir()
        {
            var path = Path.Combine(Path.GetTempPath(), "BatteryCareTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }

        private static string MakeAddinDir(string root, string name, bool includeContract)
        {
            var dir = Path.Combine(root, name);
            Directory.CreateDirectory(dir);
            if (includeContract)
            {
                File.WriteAllBytes(Path.Combine(dir, "BatteryManagementContract.dll"), new byte[1]);
            }
            File.WriteAllBytes(Path.Combine(dir, "IdeaBatteryAgent.dll"), new byte[1]);
            return dir;
        }

        private static void DeleteQuietly(string path)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, true);
                }
            }
            catch
            {
            }
        }
    }
}
