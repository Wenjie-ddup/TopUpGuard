using System;
using System.IO;
using TopUpGuard.Diagnostics;
using Xunit;

namespace TopUpGuard.Tests
{
    public sealed class AppLoggerTests
    {
        [Fact]
        public void Info_AppendsInfoLineToDailyFileWithTopUpGuardPrefix()
        {
            var dir = CreateTempDir();
            try
            {
                var logger = new AppLogger(dir);
                logger.Info("hello-test");

                var files = Directory.GetFiles(dir, "topupguard-*.log");
                Assert.Single(files);
                Assert.Equal("topupguard-" + DateTime.Now.ToString("yyyyMMdd") + ".log", Path.GetFileName(files[0]));
                Assert.EndsWith(".log", files[0]);
                var content = File.ReadAllText(files[0]);
                Assert.Contains("INFO", content);
                Assert.Contains("hello-test", content);
                Assert.Equal(Path.GetFullPath(dir), Path.GetFullPath(logger.DirectoryPath));
            }
            finally
            {
                DeleteQuietly(dir);
            }
        }

        [Fact]
        public void DefaultDirectoryPath_IsLocalAppDataTopUpGuardLogs_WithoutTouchingDisk()
        {
            var expected = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "TopUpGuard",
                "logs");
            Assert.Equal(expected, AppLogger.DefaultDirectoryPath);
            Assert.DoesNotContain("BatteryCare", AppLogger.DefaultDirectoryPath);
        }

        [Fact]
        public void Ctor_DeletesLogsOlderThan14Days_KeepsRecent()
        {
            var dir = CreateTempDir();
            try
            {
                var oldFile = Path.Combine(dir, "topupguard-20000101.log");
                File.WriteAllText(oldFile, "old");
                File.SetLastWriteTimeUtc(oldFile, DateTime.UtcNow.AddDays(-20));

                var recentFile = Path.Combine(dir, "topupguard-20990101.log");
                File.WriteAllText(recentFile, "recent");
                File.SetLastWriteTimeUtc(recentFile, DateTime.UtcNow.AddDays(-2));

                new AppLogger(dir);

                Assert.False(File.Exists(oldFile));
                Assert.True(File.Exists(recentFile));
            }
            finally
            {
                DeleteQuietly(dir);
            }
        }

        private static string CreateTempDir()
        {
            var path = Path.Combine(Path.GetTempPath(), "TopUpGuardTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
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
