using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using TopUpGuard.Diagnostics;

namespace TopUpGuard.Service
{
    public static class BatteryReportExporter
    {
        public static AppLogger Logger { get; set; }

        public static string BuildReportFilePath(DateTime timestamp)
        {
            var fileName = string.Format(
                CultureInfo.InvariantCulture,
                "topupguard-battery-report-{0:yyyyMMdd-HHmmss-fff}-{1:D4}.html",
                timestamp,
                Math.Abs(timestamp.Ticks % 10000));
            return Path.Combine(Path.GetTempPath(), fileName);
        }

        public static string Export()
        {
            try
            {
                var path = BuildReportFilePath(DateTime.Now);
                var psi = new ProcessStartInfo("powercfg.exe", "/batteryreport /output \"" + path + "\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };

                using (var process = Process.Start(psi))
                {
                    if (process == null)
                    {
                        throw new InvalidOperationException("Unable to start powercfg.exe.");
                    }

                    var stdoutTask = process.StandardOutput.ReadToEndAsync();
                    var stderrTask = process.StandardError.ReadToEndAsync();

                    if (!process.WaitForExit(20000))
                    {
                        try { process.Kill(); } catch { }
                        throw new TimeoutException("powercfg /batteryreport timed out after 20 seconds.");
                    }

                    Task.WaitAll(stdoutTask, stderrTask);
                    var stdout = stdoutTask.Result;
                    var stderr = stderrTask.Result;

                    if (process.ExitCode != 0 || !File.Exists(path))
                    {
                        throw new InvalidOperationException("powercfg failed (exit " + process.ExitCode + "): " + stdout + " " + stderr);
                    }
                }

                var fullPath = Path.GetFullPath(path);
                Logger?.Info("Battery report exported: " + fullPath);
                return fullPath;
            }
            catch (Exception ex)
            {
                Logger?.Error("Export battery report failed", ex);
                throw;
            }
        }

        public static void ExportAndOpen()
        {
            try
            {
                var path = Export();
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Logger?.Error("Open battery report failed", ex);
                throw;
            }
        }
    }
}
