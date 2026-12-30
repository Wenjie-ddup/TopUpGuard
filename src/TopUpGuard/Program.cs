using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using TopUpGuard.Battery;
using TopUpGuard.Diagnostics;
using TopUpGuard.Policy;
using TopUpGuard.Service;
using TopUpGuard.UI;
using Microsoft.Win32;

namespace TopUpGuard
{
    internal static class Program
    {
        private const string MirrorKeyPath = @"Software\Lenovo\VantageService\AddinData\IdeaNotebookAddin";

        [STAThread]
        private static int Main(string[] args)
        {
            var command = args != null && args.Length > 0 ? args[0] : string.Empty;
            if (string.Equals(command, "--probe", StringComparison.OrdinalIgnoreCase))
            {
                AttachParentConsole();
                return RunProbe();
            }

            if (string.Equals(command, "--self-test-switch", StringComparison.OrdinalIgnoreCase))
            {
                AttachParentConsole();
                return RunSelfTestSwitch();
            }

            var forceShowOnStartup = string.Equals(command, "--show", StringComparison.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(command) && !forceShowOnStartup)
            {
                AttachParentConsole();
                Console.WriteLine("Usage: BatteryCare.exe [--probe | --self-test-switch | --show]");
                return 2;
            }

            return RunTrayApp(forceShowOnStartup);
        }

        private static int RunTrayApp(bool forceShowOnStartup)
        {
            Mutex mutex = null;
            var ownsMutex = false;
            var logger = new AppLogger();
            try
            {
                bool createdNew;
                mutex = new Mutex(true, @"Local\BatteryCare.SingleInstance", out createdNew);
                ownsMutex = createdNew;
                if (!createdNew)
                {
                    ownsMutex = false;
                    var signaled = false;
                    for (var attempt = 0; attempt < 20 && !signaled; attempt++)
                    {
                        try
                        {
                            using (var ev = EventWaitHandle.OpenExisting(TrayApplicationContext.ShowSignalEventName))
                            {
                                signaled = ev.Set();
                            }
                        }
                        catch (WaitHandleCannotBeOpenedException)
                        {
                            Thread.Sleep(150);
                        }
                    }

                    logger.Info("Second instance signaled existing tray instance to show panel (signaled=" + signaled.ToString(CultureInfo.InvariantCulture) + ")");
                    return signaled ? 0 : 1;
                }

                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                BatteryReportExporter.Logger = logger;
                logger.Info("Tray app starting");
                Application.ThreadException += (s, e) => logger.Error("UI thread exception", e.Exception);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => logger.Error("Unhandled exception", e.ExceptionObject as Exception);

                var localizer = new TopUpGuard.Localization.Localizer("auto");
                TopUpGuard.Control.IChargeControlProvider provider;
                try
                {
                    provider = TopUpGuard.Control.ProviderRegistry.Select(
                        new TopUpGuard.Control.SystemManagementWmiGateway(),
                        localizer);
                }
                catch (Exception ex)
                {
                    logger.Error("ProviderRegistry.Select failed; using fallback provider", ex);
                    provider = new TopUpGuard.Providers.Fallback.FallbackChargeProvider();
                }

                var store = new StateStore();
                var coordinator = new BatteryCoordinator(provider, store, logger, localizer);
                var firstRun = !File.Exists(store.FilePath);

                using (var context = new TrayApplicationContext(coordinator, showMainWindowOnStartup: (firstRun || forceShowOnStartup)))
                {
                    Application.Run(context);
                }

                logger.Info("Tray app exited normally");
                return 0;
            }
            catch (Exception ex)
            {
                logger.Error("Fatal tray startup/runtime error", ex);
                MessageBox.Show("电池养护发生错误已退出：\n" + ex.Message, "电池养护", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
            finally
            {
                if (mutex != null)
                {
                    if (ownsMutex)
                    {
                        try { mutex.ReleaseMutex(); } catch { }
                    }
                    mutex.Dispose();
                }
            }
        }

        private static void AttachParentConsole()
        {
            try
            {
                if (Console.IsOutputRedirected)
                {
                    return;
                }

                if (AttachConsole(uint.MaxValue))
                {
                    Console.SetOut(new System.IO.StreamWriter(Console.OpenStandardOutput(), new System.Text.UTF8Encoding(false)) { AutoFlush = true });
                }
            }
            catch
            {
            }
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern bool AttachConsole(uint dwProcessId);

        private static int RunProbe()
        {
            try
            {
                var controller = new VantageBatteryController();
                var snapshot = controller.ReadSnapshot();
                Console.WriteLine("addinDir=" + controller.AddinDirectory);
                Console.WriteLine("mode=" + snapshot.Mode);
                Console.WriteLine("supported=" + string.Join(",", snapshot.SupportedModes.Select(m => m.ToString())));
                Console.WriteLine("percent=" + NullableInt(snapshot.Percent));
                Console.WriteLine("acOnline=" + snapshot.IsAcOnline.ToString(CultureInfo.InvariantCulture));
                Console.WriteLine("cycleCount=" + NullableInt(snapshot.CycleCount));
                Console.WriteLine("temperatureC=" + NullableInt(snapshot.TemperatureC));
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine("ERROR: " + ex.Message);
                return 1;
            }
        }

        private static int RunSelfTestSwitch()
        {
            var logger = new AppLogger();
            ChargeMode originalMode;
            string originalReg;
            VantageBatteryController controller;

            try
            {
                controller = new VantageBatteryController();
                originalMode = controller.ReadSnapshot().Mode;
                originalReg = ReadMirror();
            }
            catch (Exception ex)
            {
                Console.WriteLine("SELFTEST_SETUP_ERROR: " + ex.Message);
                return 1;
            }

            if (originalMode == ChargeMode.Unknown)
            {
                Console.WriteLine("SELFTEST_SETUP_ERROR: initial mode is Unknown");
                return 1;
            }

            var target = originalMode == ChargeMode.Conservation ? ChargeMode.Normal : ChargeMode.Conservation;
            var switchOk = false;
            var restoreOk = false;
            string restoreFailure = null;

            try
            {
                controller.SetModeVerified(target, TimeSpan.FromSeconds(3));
                var after = controller.ReadSnapshot().Mode;
                if (after != target)
                {
                    throw new BatteryControlException("Read-back after set mismatch: expected " + target + ", got " + after);
                }

                Console.WriteLine("SWITCH_OK mode=" + after + " regMirror=" + (ReadMirror() ?? "<null>"));
                logger.Info("Self-test switch to " + target + " succeeded");
                switchOk = true;
            }
            catch (Exception ex)
            {
                Console.WriteLine("SWITCH_ERROR: " + ex.Message);
                logger.Error("Self-test switch failed", ex);
            }
            finally
            {
                try
                {
                    controller.SetModeVerified(originalMode, TimeSpan.FromSeconds(3));
                    var restoredMode = controller.ReadSnapshot().Mode;
                    if (restoredMode != originalMode)
                    {
                        throw new BatteryControlException("Restore mode mismatch: expected " + originalMode + ", got " + restoredMode);
                    }

                    var currentReg = ReadMirror();
                    var regRestoredManually = false;
                    if (!string.Equals(currentReg, originalReg, StringComparison.Ordinal))
                    {
                        using (var key = Registry.CurrentUser.OpenSubKey(MirrorKeyPath, true))
                        {
                            if (key != null)
                            {
                                if (originalReg != null)
                                {
                                    key.SetValue("BatteryChargeMode", originalReg, RegistryValueKind.String);
                                    regRestoredManually = true;
                                }
                                else
                                {
                                    key.DeleteValue("BatteryChargeMode", false);
                                    regRestoredManually = true;
                                }
                            }
                        }

                        currentReg = ReadMirror();
                        if (!string.Equals(currentReg, originalReg, StringComparison.Ordinal))
                        {
                            throw new BatteryControlException("Registry mirror restore mismatch: expected " + (originalReg ?? "<null>") + ", got " + (currentReg ?? "<null>"));
                        }
                    }

                    Console.WriteLine("RESTORE_OK mode=" + restoredMode + " regMirror=" + (currentReg ?? "<null>") + " regRestoredManually=" + regRestoredManually.ToString(CultureInfo.InvariantCulture));
                    logger.Info("Self-test restore to " + originalMode + " succeeded");
                    restoreOk = true;
                }
                catch (Exception ex)
                {
                    restoreFailure = ex.Message;
                    Console.WriteLine("RESTORE_ERROR: " + ex.Message);
                    logger.Error("Self-test restore failed", ex);
                }
            }

            if (!switchOk || !restoreOk)
            {
                Console.WriteLine("SELFTEST_FAILED restoreFailure=" + (restoreFailure ?? "<none>"));
                return 1;
            }

            return 0;
        }

        private static string ReadMirror()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(MirrorKeyPath, false))
            {
                return key == null ? null : key.GetValue("BatteryChargeMode") as string;
            }
        }

        private static string NullableInt(int? value)
        {
            return value.HasValue ? value.Value.ToString(CultureInfo.InvariantCulture) : string.Empty;
        }
    }
}
