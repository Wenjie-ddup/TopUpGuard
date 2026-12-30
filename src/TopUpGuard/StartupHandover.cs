using System;
using System.Diagnostics;
using System.Globalization;

namespace TopUpGuard
{
    public sealed class LaunchOptions
    {
        public bool Probe { get; set; }
        public bool SelfTestSwitch { get; set; }
        public bool ShowOnStartup { get; set; }
        public int? HandoverFromPid { get; set; }
        public string ConfigPath { get; set; }
    }

    public static class StartupHandover
    {
        public static LaunchOptions ParseArgs(string[] args)
        {
            var result = new LaunchOptions();
            if (args == null || args.Length == 0) return result;

            for (var i = 0; i < args.Length; i++)
            {
                var arg = args[i];
                if (string.IsNullOrEmpty(arg))
                {
                    throw new ArgumentException("Empty command-line argument.", nameof(args));
                }

                if (string.Equals(arg, "--probe", StringComparison.OrdinalIgnoreCase))
                {
                    result.Probe = true;
                }
                else if (string.Equals(arg, "--self-test-switch", StringComparison.OrdinalIgnoreCase))
                {
                    result.SelfTestSwitch = true;
                }
                else if (string.Equals(arg, "--show", StringComparison.OrdinalIgnoreCase))
                {
                    result.ShowOnStartup = true;
                }
                else if (string.Equals(arg, "--handover-from", StringComparison.OrdinalIgnoreCase))
                {
                    i++;
                    int pid;
                    if (i >= args.Length || !int.TryParse(args[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out pid) || pid <= 0)
                    {
                        throw new ArgumentException("Invalid value for --handover-from.", nameof(args));
                    }
                    result.HandoverFromPid = pid;
                }
                else if (string.Equals(arg, "--config", StringComparison.OrdinalIgnoreCase))
                {
                    i++;
                    if (i >= args.Length || string.IsNullOrWhiteSpace(args[i]))
                    {
                        throw new ArgumentException("Missing value for --config.", nameof(args));
                    }
                    result.ConfigPath = args[i];
                }
                else
                {
                    throw new ArgumentException("Unknown command-line argument: " + arg, nameof(args));
                }
            }

            return result;
        }

        public static bool TryOldSideHandover(Action startElevatedProcess, Action exitOldProcess)
        {
            if (startElevatedProcess == null) throw new ArgumentNullException(nameof(startElevatedProcess));
            if (exitOldProcess == null) throw new ArgumentNullException(nameof(exitOldProcess));

            try
            {
                startElevatedProcess();
            }
            catch (Exception)
            {
                return false;
            }

            exitOldProcess();
            return true;
        }

        public static bool WaitAndAcquireMutex(int oldPid, Func<int, bool> isProcessRunning, Action<int> sleepMilliseconds, Func<bool> tryAcquireMutex, int maxWaitAttempts = 100, int sleepStepMs = 100)
        {
            if (isProcessRunning == null) throw new ArgumentNullException(nameof(isProcessRunning));
            if (sleepMilliseconds == null) throw new ArgumentNullException(nameof(sleepMilliseconds));
            if (tryAcquireMutex == null) throw new ArgumentNullException(nameof(tryAcquireMutex));

            if (oldPid <= 0)
            {
                return tryAcquireMutex();
            }

            for (var attempt = 0; attempt < maxWaitAttempts; attempt++)
            {
                if (!isProcessRunning(oldPid))
                {
                    if (tryAcquireMutex()) return true;
                }
                sleepMilliseconds(sleepStepMs);
            }
            return false;
        }

        public static void StartElevatedProcess(string exePath, int currentPid, string configPath)
        {
            if (string.IsNullOrWhiteSpace(exePath)) throw new ArgumentException("Executable path is required.", nameof(exePath));

            var args = "--handover-from " + currentPid.ToString(CultureInfo.InvariantCulture);
            if (!string.IsNullOrWhiteSpace(configPath))
            {
                args += " --config \"" + configPath + "\"";
            }

            var psi = new ProcessStartInfo(exePath, args)
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory
            };

            var proc = Process.Start(psi);
            if (proc == null)
            {
                throw new InvalidOperationException("Elevated process failed to start.");
            }
            proc.Dispose();
        }
    }
}
