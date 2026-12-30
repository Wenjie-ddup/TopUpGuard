using System;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

namespace TopUpGuard.Service
{
    public static class StartupRegistration
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueNameConst = "TopUpGuard";

        public static string ValueName { get { return ValueNameConst; } }

        public static string BuildRunCommand(string exePath)
        {
            if (string.IsNullOrWhiteSpace(exePath))
            {
                throw new ArgumentException("Executable path must not be empty.", nameof(exePath));
            }

            return "\"" + Path.GetFullPath(exePath) + "\"";
        }

        public static bool IsEnabled()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    var value = key == null ? null : key.GetValue(ValueNameConst) as string;
                    return !string.IsNullOrWhiteSpace(value);
                }
            }
            catch
            {
                return false;
            }
        }

        public static void SetEnabled(bool enabled, string exePath = null)
        {
            if (enabled)
            {
                using (var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, true))
                {
                    if (key == null)
                    {
                        throw new InvalidOperationException("Cannot open HKCU Run registry key.");
                    }

                    key.SetValue(ValueNameConst, BuildRunCommand(exePath ?? Application.ExecutablePath), RegistryValueKind.String);
                }
            }
            else
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                {
                    if (key != null)
                    {
                        key.DeleteValue(ValueNameConst, false);
                    }
                }
            }
        }
    }
}
