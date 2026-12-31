using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Threading;
using System.Windows.Forms;
using TopUpGuard.Battery;
using TopUpGuard.Control;
using TopUpGuard.Diagnostics;
using TopUpGuard.Localization;
using TopUpGuard.Policy;
using TopUpGuard.Providers.Fallback;
using TopUpGuard.Service;
using TopUpGuard.UI;
using Microsoft.Win32;

namespace TopUpGuard
{
    internal static class Program
    {
        private const string MirrorKeyPath = @"Software\Lenovo\VantageService\AddinData\IdeaNotebookAddin";
        private const string SingleInstanceMutexName = @"Local\TopUpGuard.SingleInstance";

        [STAThread]
        private static int Main(string[] args)
        {
            LaunchOptions opt;
            try
            {
                opt = StartupHandover.ParseArgs(args);
            }
            catch (ArgumentException)
            {
                AttachParentConsole();
                Console.WriteLine("Usage: TopUpGuard.exe [--show | --probe | --self-test-switch]");
                return 2;
            }

            if (opt.Probe)
            {
                AttachParentConsole();
                return RunProbe();
            }

            if (opt.SelfTestSwitch)
            {
                AttachParentConsole();
                return RunSelfTestSwitch();
            }

            return RunTrayApp(opt);
        }

        private static int RunTrayApp(LaunchOptions opt)
        {
            Mutex mutex = null;
            var ownsMutex = false;
            var logger = new AppLogger();
            try
            {
                if (opt.HandoverFromPid.HasValue)
                {
                    Mutex handoverMutex = null;
                    Func<bool> tryAcquire = () =>
                    {
                        bool createdNew;
                        var candidate = new Mutex(true, SingleInstanceMutexName, out createdNew);
                        if (createdNew)
                        {
                            handoverMutex = candidate;
                            return true;
                        }
                        candidate.Dispose();
                        return false;
                    };

                    var acquired = StartupHandover.WaitAndAcquireMutex(
                        opt.HandoverFromPid.Value,
                        IsPidRunning,
                        Thread.Sleep,
                        tryAcquire,
                        100,
                        100);
                    if (!acquired)
                    {
                        if (handoverMutex != null)
                        {
                            try { handoverMutex.ReleaseMutex(); } catch { }
                            handoverMutex.Dispose();
                        }
                        logger.Info("Handover mutex wait timed out; elevated instance exiting without signaling");
                        return 0;
                    }

                    mutex = handoverMutex;
                    ownsMutex = true;
                }
                else
                {
                    bool createdNew;
                    try
                    {
                        mutex = CreateSingleInstanceMutex(out createdNew);
                        ownsMutex = createdNew;
                    }
                    catch (UnauthorizedAccessException)
                    {
                        mutex = null;
                        ownsMutex = false;
                        createdNew = false;
                    }

                    if (!createdNew)
                    {
                        ownsMutex = false;
                        var signaled = false;
                        for (var attempt = 0; attempt < 20 && !signaled; attempt++)
                        {
                            try
                            {
                                using (var ev = EventWaitHandle.OpenExisting(TrayApplicationContext.ShowSignalEventName, EventWaitHandleRights.Modify))
                                {
                                    signaled = ev.Set();
                                }
                            }
                            catch (WaitHandleCannotBeOpenedException)
                            {
                                Thread.Sleep(150);
                            }
                            catch (UnauthorizedAccessException)
                            {
                                logger.Info("Cannot open show event of running instance due to access rights (cross-integrity signal denied)");
                                return 1;
                            }
                        }

                        logger.Info("Second instance signaled existing tray instance to show panel (signaled=" + signaled.ToString(CultureInfo.InvariantCulture) + ")");
                        return signaled ? 0 : 1;
                    }
                }

                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                BatteryReportExporter.Logger = logger;
                logger.Info("Tray app starting");
                Application.ThreadException += (s, e) => logger.Error("UI thread exception", e.Exception);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => logger.Error("Unhandled exception", e.ExceptionObject as Exception);

                StateStore store;
                bool firstRun;
                if (!string.IsNullOrWhiteSpace(opt.ConfigPath))
                {
                    store = new StateStore(opt.ConfigPath);
                    firstRun = false;
                }
                else
                {
                    var defaultPath = new StateStore().FilePath;
                    var newExistedBefore = File.Exists(defaultPath);
                    var copiedLegacy = StateStore.CopyAndNormalizeLegacyState(defaultPath);
                    store = new StateStore(defaultPath);
                    firstRun = !newExistedBefore && !copiedLegacy;
                }

                var localizer = new Localizer("auto");
                localizer.ApplyPreference(store.Load().LanguagePreference ?? "auto");

                var coordinator = CreateCoordinatorWithFallback(store, logger, localizer);
                var showOnStartup = firstRun || opt.ShowOnStartup;

                using (var context = new TrayApplicationContext(coordinator, showMainWindowOnStartup: showOnStartup))
                {
                    Application.Run(context);
                }

                logger.Info("Tray app exited normally");
                return 0;
            }
            catch (Exception ex)
            {
                logger.Error("Fatal tray startup/runtime error", ex);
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

        internal static MutexSecurity CreateSingleInstanceMutexSecurity()
        {
            var security = new MutexSecurity();
            security.SetSecurityDescriptorSddlForm(KernelObjectSecurity.CrossIntegrityDaclSddl);
            return security;
        }

        private static Mutex CreateSingleInstanceMutex(out bool createdNew)
        {
            try
            {
                var candidate = new Mutex(true, SingleInstanceMutexName, out createdNew, CreateSingleInstanceMutexSecurity());
                if (createdNew)
                {
                    KernelObjectSecurity.TryApplyMediumIntegrityLabel(candidate.SafeWaitHandle);
                }
                return candidate;
            }
            catch (Exception)
            {
                return new Mutex(true, SingleInstanceMutexName, out createdNew);
            }
        }

        private static BatteryCoordinator CreateCoordinatorWithFallback(StateStore store, AppLogger logger, ILocalizer localizer)
        {
            IChargeControlProvider provider = null;
            try
            {
                provider = ProviderRegistry.Select(new SystemManagementWmiGateway(), localizer);
            }
            catch (Exception ex)
            {
                logger.Error("ProviderRegistry.Select failed; using fallback provider", ex);
            }

            if (provider != null)
            {
                try
                {
                    return new BatteryCoordinator(provider, store, logger, localizer);
                }
                catch (Exception ex)
                {
                    logger.Error("Primary provider coordinator init failed; using fallback provider", ex);
                }
            }

            var fallbackProvider = new FallbackChargeProvider(new SystemManagementWmiGateway(), null, localizer);
            return new BatteryCoordinator(fallbackProvider, store, logger, localizer);
        }

        private static bool IsPidRunning(int pid)
        {
            try
            {
                using (var p = Process.GetProcessById(pid))
                {
                    return !p.HasExited;
                }
            }
            catch
            {
                return false;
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
                var localizer = new Localizer("auto");
                var provider = ProviderRegistry.Select(new SystemManagementWmiGateway(), localizer);
                try { provider.EnsureInitialized(); } catch { }

                var snap = provider.ReadSnapshot() ?? new ChargeSnapshot();
                var target = snap.CurrentTarget;

                Console.WriteLine("vendor=" + (provider.VendorKey ?? string.Empty));
                Console.WriteLine("supportLevel=" + provider.SupportLevel.ToString());
                Console.WriteLine("mode=" + ResolveProbeModeName(target));
                Console.WriteLine("supported=" + string.Join(",", ProbeSupportedModes(provider)));
                Console.WriteLine("targetKind=" + (target != null && target.Kind != null ? target.Kind : string.Empty));
                Console.WriteLine("startPercent=" + NullableInt(target != null ? target.StartPercent : null));
                Console.WriteLine("stopPercent=" + NullableInt(target != null ? target.StopPercent : null));
                Console.WriteLine("percent=" + NullableInt(snap.Percent));
                Console.WriteLine("acOnline=" + (snap.IsAcOnline.HasValue ? snap.IsAcOnline.Value.ToString(CultureInfo.InvariantCulture) : string.Empty));
                Console.WriteLine("cycleCount=" + NullableInt(snap.CycleCount));
                Console.WriteLine("temperatureC=" + NullableInt(snap.TemperatureC));
                Console.WriteLine("isControlAvailable=" + provider.IsControlAvailable.ToString(CultureInfo.InvariantCulture));
                Console.WriteLine("addinDir=" + ResolveProbeAddinDir(provider));
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine("ERROR: " + ex.Message);
                return 1;
            }
        }

        private static string ResolveProbeModeName(ProtectionTarget target)
        {
            if (target == null) return "Unknown";
            if (!string.IsNullOrEmpty(target.OptionId))
            {
                if (string.Equals(target.OptionId, "Storage", StringComparison.OrdinalIgnoreCase)) return "Conservation";
                if (string.Equals(target.OptionId, "Normal", StringComparison.OrdinalIgnoreCase)) return "Normal";
                if (string.Equals(target.OptionId, "Quick", StringComparison.OrdinalIgnoreCase)) return "RapidCharge";
                return target.OptionId;
            }
            if (target.StopPercent.HasValue)
            {
                return "stop:" + target.StopPercent.Value.ToString(CultureInfo.InvariantCulture);
            }
            return "Unknown";
        }

        private static IEnumerable<string> ProbeSupportedModes(IChargeControlProvider provider)
        {
            var names = new List<string>();
            try
            {
                var options = provider.GetLimitOptions();
                if (options == null) return names;
                foreach (var opt in options)
                {
                    if (opt == null || opt.Target == null || !string.Equals(opt.Target.Kind, "mode", StringComparison.OrdinalIgnoreCase)) continue;
                    var id = opt.Target.OptionId;
                    if (string.Equals(id, "Storage", StringComparison.OrdinalIgnoreCase)) names.Add("Conservation");
                    else if (string.Equals(id, "Normal", StringComparison.OrdinalIgnoreCase)) names.Add("Normal");
                    else if (string.Equals(id, "Quick", StringComparison.OrdinalIgnoreCase)) names.Add("RapidCharge");
                }
            }
            catch
            {
            }
            return names;
        }

        private static string ResolveProbeAddinDir(IChargeControlProvider provider)
        {
            try
            {
                if (provider != null && string.Equals(provider.VendorKey, "lenovo", StringComparison.OrdinalIgnoreCase))
                {
                    return VantagePathResolver.ResolveLatestAddinDir() ?? string.Empty;
                }
            }
            catch
            {
            }
            return string.Empty;
        }

        private static bool IsLenovoManufacturer()
        {
            try
            {
                var rows = new SystemManagementWmiGateway().Query("root\\cimv2", "Win32_ComputerSystem");
                if (rows == null || rows.Count == 0) return false;
                object raw;
                if (!rows[0].TryGetValue("Manufacturer", out raw) || raw == null) return false;
                var manufacturer = Convert.ToString(raw, CultureInfo.InvariantCulture) ?? string.Empty;
                return manufacturer.IndexOf("lenovo", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch
            {
                return false;
            }
        }

        private static int RunSelfTestSwitch()
        {
            if (!IsLenovoManufacturer())
            {
                Console.WriteLine("SELFTEST_UNSUPPORTED");
                return 2;
            }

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
