using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace TopUpGuard.Diagnostics
{
    public sealed class AppLogger
    {
        private readonly object _sync = new object();
        private DateTime _lastCleanupDate;

        public AppLogger(string directory = null)
        {
            DirectoryPath = directory ?? DefaultDirectoryPath;
            RunRetentionCleanup();
            _lastCleanupDate = DateTime.Today;
        }

        private void RunRetentionCleanup()
        {
            try
            {
                Directory.CreateDirectory(DirectoryPath);
                var cutoff = DateTime.UtcNow.AddDays(-14);
                foreach (var file in Directory.GetFiles(DirectoryPath, "topupguard-*.log"))
                {
                    try
                    {
                        if (File.GetLastWriteTimeUtc(file) < cutoff)
                        {
                            File.Delete(file);
                        }
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }
        }

        public static string DefaultDirectoryPath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "TopUpGuard",
                    "logs");
            }
        }

        public string DirectoryPath { get; private set; }

        public void Info(string message)
        {
            Write("INFO", message, null);
        }

        public void Error(string message, Exception ex = null)
        {
            Write("ERROR", message, ex);
        }

        private void Write(string level, string message, Exception ex)
        {
            try
            {
                var stamp = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
                var suffix = ex != null ? " | " + ex.GetType().Name + ": " + ex.Message : string.Empty;
                var line = "[" + stamp + "] " + level + " " + message + suffix + Environment.NewLine;
                lock (_sync)
                {
                    var today = DateTime.Today;
                    if (_lastCleanupDate != today)
                    {
                        _lastCleanupDate = today;
                        RunRetentionCleanup();
                    }

                    Directory.CreateDirectory(DirectoryPath);
                    var file = Path.Combine(DirectoryPath, "topupguard-" + DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".log");
                    File.AppendAllText(file, line, new UTF8Encoding(false));
                }
            }
            catch
            {
            }
        }
    }
}
