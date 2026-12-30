using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using TopUpGuard.Battery;
using TopUpGuard.Control;
using TopUpGuard.Diagnostics;
using TopUpGuard.Localization;
using TopUpGuard.Policy;
using TopUpGuard.Service;
using TopUpGuard.Tests.Fakes;
using TopUpGuard.UI;
using Xunit;

namespace TopUpGuard.Tests
{
    [Collection("DiagnosticExporterHooks")]
    public sealed class MainFormInteractionTests
    {
        [Fact]
        public void TopUpCanvasRegion_RapidClicksDuringSlowCancel_DoNotRestartTopUp()
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try { RunScenario(); }
                catch (Exception ex) { failure = ex; }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(25)), "STA canvas interaction test timed out");
            if (failure != null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
            }
        }

        [Fact]
        public void MainForm_HasEmbeddedIconAndRapidDoubleToggle_DoesNotLoseSecondClick()
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try { RunToggleTwiceScenario(); }
                catch (Exception ex) { failure = ex; }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(20)), "STA toggle test timed out");
            if (failure != null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
            }
        }

        [Fact]
        public void MainForm_SaveFailureOnToggle_ShowsSaveErrorNotFalseSessionLockMessage()
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try { RunSaveFailureScenario(); }
                catch (Exception ex) { failure = ex; }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(20)), "STA save failure test timed out");
            if (failure != null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
            }
        }

        private static void RunToggleTwiceScenario()
        {
            var dir = Path.Combine(Path.GetTempPath(), "BatteryCareTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, "state.json");
            MainForm form = null;
            try
            {
                var fake = new FakeBridge();
                var c = new BatteryCoordinator(fake, new StateStore(file), new AppLogger(Path.Combine(dir, "logs")));
                PumpUntil(c.InitializeAsync(), TimeSpan.FromSeconds(5));
                form = new MainForm(c);
                Assert.NotNull(form.Icon);
                form.Show();
                for (var i = 0; i < 15; i++) { Application.DoEvents(); Thread.Sleep(15); }

                var center = RegionCenter(form, "toggle-full");
                PostClick(form, center);
                PostClick(form, center);

                var deadline = DateTime.UtcNow.AddSeconds(4);
                while ((c.IsManualBusy || c.StatusNotice.Contains("偏好") == false) && DateTime.UtcNow < deadline)
                {
                    Application.DoEvents();
                    Thread.Sleep(20);
                }
                for (var i = 0; i < 40; i++) { Application.DoEvents(); Thread.Sleep(20); }

                var store = new StateStore(file);
                Assert.True(c.State.DefaultRestoreOnFull, "In-memory toggle flag after 2 queued clicks should be original true");
                Assert.True(store.Load().DefaultRestoreOnFull, "Persisted toggle flag after 2 queued clicks should be original true");
                Assert.Empty(fake.GetWriteCalls());
            }
            finally
            {
                if (form != null) form.Dispose();
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        private static void RunSaveFailureScenario()
        {
            var dir = Path.Combine(Path.GetTempPath(), "BatteryCareTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var collidingStatePath = Path.Combine(dir, "state.json");
            Directory.CreateDirectory(collidingStatePath);
            MainForm form = null;
            try
            {
                var fake = new FakeBridge();
                var c = new BatteryCoordinator(fake, new StateStore(collidingStatePath), new AppLogger(Path.Combine(dir, "logs")));
                PumpUntil(c.InitializeAsync(), TimeSpan.FromSeconds(5));
                form = new MainForm(c);
                form.Show();
                for (var i = 0; i < 15; i++) { Application.DoEvents(); Thread.Sleep(15); }

                PostClick(form, RegionCenter(form, "toggle-full"));
                for (var i = 0; i < 80; i++) { Application.DoEvents(); Thread.Sleep(25); }

                Assert.Contains("保存", c.StatusNotice);
                Assert.DoesNotContain("参数已锁定", c.StatusNotice);
                Assert.NotNull(c.LastError);
            }
            finally
            {
                if (form != null) form.Dispose();
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        private static void RunScenario()
        {
            var dir = Path.Combine(Path.GetTempPath(), "BatteryCareTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, "state.json");
            MainForm form = null;

            var fake = new FakeBridge();
            var logger = new AppLogger(Path.Combine(dir, "logs"));
            var c = new BatteryCoordinator(fake, new StateStore(file), logger);
            PumpUntil(c.InitializeAsync(), TimeSpan.FromSeconds(5));

            try
            {
                form = new MainForm(c);
                Assert.False(string.IsNullOrWhiteSpace(form.Text), "MainForm window title must be set for taskbar/Alt+Tab");
                form.Show();
                for (var i = 0; i < 15; i++) { Application.DoEvents(); Thread.Sleep(15); }

                var ctaCenter = RegionCenter(form, "topup-action");
                PostClick(form, ctaCenter);
                PumpUntilCondition(() => c.State.TemporarySession != null && !fake.WriteInFlight && !c.IsManualBusy, TimeSpan.FromSeconds(5));
                Thread.Sleep(80);
                Application.DoEvents();
                Assert.NotNull(c.State.TemporarySession);

                fake.BlockNextWriteOnce = true;
                PostClick(form, ctaCenter);
                PumpUntilCondition(() => fake.WriteStarted.IsSet, TimeSpan.FromSeconds(3));

                PostClick(form, ctaCenter);
                PostClick(form, ctaCenter);
                for (var i = 0; i < 10; i++) { Application.DoEvents(); Thread.Sleep(10); }

                fake.ReleaseFirstWrite.Set();
                PumpUntilCondition(() => c.State.TemporarySession == null && !fake.WriteInFlight && !c.IsManualBusy, TimeSpan.FromSeconds(5));
                for (var i = 0; i < 30; i++) { Application.DoEvents(); Thread.Sleep(10); }

                Assert.Null(c.State.TemporarySession);
                Assert.Equal(new[] { ChargeMode.Normal, ChargeMode.Conservation }, fake.GetWriteCalls());
            }
            finally
            {
                if (form != null) form.Dispose();
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        [Fact]
        public void LanguageSwitch_UpdatesNoticeAndMenuImmediately()
        {
            RunSta(RunLanguageSwitchScenario, TimeSpan.FromSeconds(25));
        }

        [Fact]
        public void ClickRangePills_CombinesLegalRangeAndRejectsIllegalOrder()
        {
            RunSta(RunRangePillsScenario, TimeSpan.FromSeconds(30));
        }

        [Fact]
        public void ClickDiagExportInReadOnlyMode_CallsOverrideWithoutHardwareWrite()
        {
            RunSta(RunDiagExportScenario, TimeSpan.FromSeconds(25));
        }

        private static void RunSta(Action scenario, TimeSpan timeout)
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try { scenario(); }
                catch (Exception ex) { failure = ex; }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
            Assert.True(thread.Join(timeout), "STA test timed out");
            if (failure != null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
            }
        }

        private static void RunLanguageSwitchScenario()
        {
            var dir = Path.Combine(Path.GetTempPath(), "TopUpGuardTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            TrayApplicationContext tray = null;
            try
            {
                var localizer = new Localizer("zh-CN");
                var fake = new FakeBridge();
                var c = new BatteryCoordinator(fake, new StateStore(Path.Combine(dir, "state.json")), new AppLogger(Path.Combine(dir, "logs")), localizer);
                PumpUntil(c.InitializeAsync(), TimeSpan.FromSeconds(5));

                tray = new TrayApplicationContext(c, showMainWindowOnStartup: false);
                var form = typeof(TrayApplicationContext).GetField("_mainForm", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(tray) as MainForm;
                Assert.NotNull(form);
                form.ShowFromTray();
                for (var i = 0; i < 15; i++) { Application.DoEvents(); Thread.Sleep(15); }

                var initialTitle = form.Text;
                Assert.Contains("TopUpGuard", initialTitle);
                var exitItem = GetMenuItem(tray, "_exitItem");
                var startupItem = GetMenuItem(tray, "_startupItem");
                var respectItem = GetMenuItem(tray, "_respectExternalItem");
                var reportItem = GetMenuItem(tray, "_reportItem");
                var diagItem = GetMenuItem(tray, "_diagItem");
                var adminItem = GetMenuItem(tray, "_adminRestartItem");
                var langMenu = GetMenuItem(tray, "_langMenu");
                Assert.Equal("退出", exitItem.Text);

                PumpUntil(c.UpdateLanguageAsync("en-US"), TimeSpan.FromSeconds(5));
                for (var i = 0; i < 20; i++) { Application.DoEvents(); Thread.Sleep(15); }

                Assert.Equal("en-US", localizer.Language);
                Assert.Equal(localizer.T("AppTitle"), form.Text);
                Assert.Contains("TopUpGuard", form.Text);
                Assert.Contains("Battery Guard", form.Text);
                Assert.NotEqual(initialTitle, form.Text);
                Assert.Equal("Exit", exitItem.Text);
                Assert.Equal("Start with Windows", startupItem.Text);
                Assert.Equal(localizer.T("TrayRespectExternalMenu"), respectItem.Text);
                Assert.Equal(localizer.T("TrayExportReport"), reportItem.Text);
                Assert.Equal(localizer.T("DiagExportMenu"), diagItem.Text);
                Assert.Equal(localizer.T("RestartAsAdminMenu"), adminItem.Text);
                Assert.Equal(localizer.T("LangMenu"), langMenu.Text);
                Assert.Equal(3, langMenu.DropDownItems.Count);
                foreach (ToolStripItem dropItem in langMenu.DropDownItems)
                {
                    var mi = dropItem as ToolStripMenuItem;
                    Assert.NotNull(mi);
                    Assert.Equal(string.Equals(mi.Tag as string, "en-US", StringComparison.Ordinal), mi.Checked);
                }

                var vmField = typeof(MainForm).GetField("_viewModel", BindingFlags.Instance | BindingFlags.NonPublic);
                var vm = vmField.GetValue(form) as DashboardViewModel;
                Assert.NotNull(vm);
                Assert.Equal(localizer.T("StatusLanguageUpdated"), vm.StatusText);

                PumpUntil(c.UpdateLanguageAsync("zh-CN"), TimeSpan.FromSeconds(5));
                for (var i = 0; i < 20; i++) { Application.DoEvents(); Thread.Sleep(15); }
                Assert.Equal(initialTitle, form.Text);
                Assert.Equal("退出", exitItem.Text);
                foreach (ToolStripItem dropItem in langMenu.DropDownItems)
                {
                    var mi = (ToolStripMenuItem)dropItem;
                    Assert.Equal(string.Equals(mi.Tag as string, "zh-CN", StringComparison.Ordinal), mi.Checked);
                }
            }
            finally
            {
                if (tray != null) tray.Dispose();
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        private static void RunRangePillsScenario()
        {
            var dir = Path.Combine(Path.GetTempPath(), "TopUpGuardTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            MainForm form = null;
            try
            {
                var localizer = new Localizer("zh-CN");
                var fake = new FakeProvider
                {
                    ControlStyle = LimitControlStyle.ChargeRange,
                    SupportLevel = SupportLevel.Experimental,
                    IsControlAvailable = true,
                    FullTarget = new ProtectionTarget { Kind = "range", StartPercent = 50, StopPercent = 100 },
                    RecommendedTarget = new ProtectionTarget { Kind = "range", StartPercent = 40, StopPercent = 80 },
                    SupportedPredicate = t => t != null,
                    Snapshot = new ChargeSnapshot
                    {
                        CurrentTarget = new ProtectionTarget { Kind = "range", StartPercent = 40, StopPercent = 80 },
                        Percent = 55,
                        IsAcOnline = true,
                        IsChargingNow = true
                    },
                    Options = new List<LimitOption>
                    {
                        new LimitOption { RegionId = "range-standard", Id = "range-standard", Title = "标准", Target = new ProtectionTarget { Kind = "mode", OptionId = "Standard" } },
                        new LimitOption { RegionId = "stop-60", Id = "stop-60", Title = "60%", Target = new ProtectionTarget { Kind = "range", StopPercent = 60 } },
                        new LimitOption { RegionId = "stop-80", Id = "stop-80", Title = "80%", Target = new ProtectionTarget { Kind = "range", StopPercent = 80 } },
                        new LimitOption { RegionId = "start-40", Id = "start-40", Title = "40%", Target = new ProtectionTarget { Kind = "range", StartPercent = 40 } },
                        new LimitOption { RegionId = "start-50", Id = "start-50", Title = "50%", Target = new ProtectionTarget { Kind = "range", StartPercent = 50 } },
                        new LimitOption { RegionId = "start-60", Id = "start-60", Title = "60%", Target = new ProtectionTarget { Kind = "range", StartPercent = 60 } }
                    }
                };
                var c = new BatteryCoordinator(fake, new StateStore(Path.Combine(dir, "state.json")), new AppLogger(Path.Combine(dir, "logs")), localizer);
                PumpUntil(c.InitializeAsync(), TimeSpan.FromSeconds(5));
                PumpUntil(c.UpdateRespectExternalModeAsync(true), TimeSpan.FromSeconds(5));

                form = new MainForm(c);
                form.Show();
                for (var i = 0; i < 15; i++) { Application.DoEvents(); Thread.Sleep(15); }

                var baseline = fake.AppliedTargets.Count;
                PostClick(form, RegionCenter(form, "start-50"));
                PumpUntilCondition(() => fake.AppliedTargets.Count > baseline, TimeSpan.FromSeconds(5));
                PumpUntilCondition(() => !c.IsManualBusy, TimeSpan.FromSeconds(5));

                Assert.Equal(baseline + 1, fake.AppliedTargets.Count);
                var applied = fake.AppliedTargets.Last();
                Assert.Equal("range", applied.Kind);
                Assert.Equal(50, applied.StartPercent);
                Assert.Equal(80, applied.StopPercent);
                Assert.True(applied.StartPercent.Value < applied.StopPercent.Value);

                fake.Snapshot.CurrentTarget = new ProtectionTarget { Kind = "range", StartPercent = 40, StopPercent = 60 };
                PumpUntil(c.TickAsync(), TimeSpan.FromSeconds(5));
                PumpUntilCondition(() => c.LastSnapshot != null && c.LastSnapshot.CurrentTarget != null && c.LastSnapshot.CurrentTarget.StopPercent == 60, TimeSpan.FromSeconds(3));
                form.RefreshFromCoordinator();
                for (var i = 0; i < 15; i++) { Application.DoEvents(); Thread.Sleep(15); }

                var countBeforeIllegal = fake.AppliedTargets.Count;
                PostClick(form, RegionCenter(form, "start-60"));
                for (var i = 0; i < 30; i++) { Application.DoEvents(); Thread.Sleep(20); }

                Assert.Equal(countBeforeIllegal, fake.AppliedTargets.Count);
                Assert.Equal(localizer.T("ErrorInvalidRangeOrder"), c.StatusNotice);
                Assert.Null(c.LastError);
            }
            finally
            {
                if (form != null) form.Dispose();
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        private static void RunDiagExportScenario()
        {
            DiagnosticExporter.OverrideExportForTest = null;
            DiagnosticExporter.OpenFolderAndSelectFile = null;
            var dir = Path.Combine(Path.GetTempPath(), "TopUpGuardTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            MainForm form = null;
            TrayApplicationContext tray = null;
            try
            {
                var localizer = new Localizer("zh-CN");
                var fake = new FakeProvider
                {
                    IsControlAvailable = false,
                    SupportLevel = SupportLevel.ReadOnly,
                    FullTarget = null,
                    Options = new List<LimitOption>()
                };
                var c = new BatteryCoordinator(fake, new StateStore(Path.Combine(dir, "state.json")), new AppLogger(Path.Combine(dir, "logs")), localizer);
                PumpUntil(c.InitializeAsync(), TimeSpan.FromSeconds(5));
                Assert.Empty(fake.AppliedTargets);

                var called = false;
                var callCount = 0;
                DiagnosticExporter.OverrideExportForTest = () =>
                {
                    called = true;
                    callCount++;
                    return Task.FromResult(@"C:\temp\fake-diag.json");
                };
                DiagnosticExporter.OpenFolderAndSelectFile = p => { };

                form = new MainForm(c);
                form.Show();
                for (var i = 0; i < 15; i++) { Application.DoEvents(); Thread.Sleep(15); }

                PostClick(form, RegionCenter(form, "diag-export"));
                PumpUntilCondition(() => callCount >= 1, TimeSpan.FromSeconds(5));
                for (var i = 0; i < 10; i++) { Application.DoEvents(); Thread.Sleep(10); }
                Assert.True(called);
                Assert.Equal(1, callCount);
                Assert.Empty(fake.AppliedTargets);

                tray = new TrayApplicationContext(c, showMainWindowOnStartup: false);
                var diagItem = GetMenuItem(tray, "_diagItem");
                var beforeTray = callCount;
                diagItem.PerformClick();
                PumpUntilCondition(() => callCount > beforeTray, TimeSpan.FromSeconds(5));
                for (var i = 0; i < 10; i++) { Application.DoEvents(); Thread.Sleep(10); }
                Assert.Equal(beforeTray + 1, callCount);
                Assert.Empty(fake.AppliedTargets);
            }
            finally
            {
                DiagnosticExporter.OverrideExportForTest = null;
                DiagnosticExporter.OpenFolderAndSelectFile = null;
                if (tray != null) tray.Dispose();
                if (form != null) form.Dispose();
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        [Fact]
        public void TrayChargeRangeItems_CombinePartialTargetsAndCheckByDimension()
        {
            RunSta(RunTrayChargeRangeScenario, TimeSpan.FromSeconds(35));
        }

        [Fact]
        public void TrayChargeRangeInvalidCombination_ShowsNoticeWithoutApplying()
        {
            RunSta(RunTrayChargeRangeInvalidScenario, TimeSpan.FromSeconds(30));
        }

        [Fact]
        public void FallbackReadOnlyCard_SwitchesReasonAndHintLanguageImmediately()
        {
            RunSta(RunFallbackLanguageSwitchScenario, TimeSpan.FromSeconds(25));
        }

        private static List<ToolStripMenuItem> GetDynamicTrayItems(TrayApplicationContext tray)
        {
            var field = typeof(TrayApplicationContext).GetField("_dynamicOptionItems", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(field);
            var items = field.GetValue(tray) as List<ToolStripMenuItem>;
            Assert.NotNull(items);
            return items;
        }

        private static ToolStripMenuItem GetTrayOptionItem(TrayApplicationContext tray, List<LimitOption> options, string regionId)
        {
            var idx = options.FindIndex(o => o.RegionId == regionId);
            Assert.True(idx >= 0, "Option not in test list: " + regionId);
            var items = GetDynamicTrayItems(tray);
            Assert.Equal(options.Count, items.Count);
            Assert.True(idx < items.Count);
            return items[idx];
        }

        private static void PumpFor(Func<bool> condition, TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow.Add(timeout);
            while (!condition() && DateTime.UtcNow < deadline)
            {
                Application.DoEvents();
                Thread.Sleep(10);
            }
            for (var i = 0; i < 8; i++) { Application.DoEvents(); Thread.Sleep(5); }
        }

        private static void RunTrayChargeRangeScenario()
        {
            var dir = Path.Combine(Path.GetTempPath(), "TopUpGuardTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            TrayApplicationContext tray = null;
            try
            {
                var localizer = new Localizer("zh-CN");
                var fake = new FakeProvider
                {
                    VendorKey = "dell",
                    ControlStyle = LimitControlStyle.ChargeRange,
                    SupportLevel = SupportLevel.Experimental,
                    IsControlAvailable = true,
                    FullTarget = new ProtectionTarget { Kind = "mode", OptionId = "Standard" },
                    RecommendedTarget = new ProtectionTarget { Kind = "range", StartPercent = 50, StopPercent = 80 },
                    Snapshot = new ChargeSnapshot
                    {
                        CurrentTarget = new ProtectionTarget { Kind = "range", StartPercent = 50, StopPercent = 80 },
                        Percent = 75,
                        IsAcOnline = true,
                        IsChargingNow = true
                    },
                    Options = new List<LimitOption>
                    {
                        new LimitOption { RegionId = "range-standard", Id = "range-standard", Title = "标准", Target = new ProtectionTarget { Kind = "mode", OptionId = "Standard" } },
                        new LimitOption { RegionId = "stop-60", Id = "stop-60", Title = "60%", Target = new ProtectionTarget { Kind = "range", StartPercent = null, StopPercent = 60 } },
                        new LimitOption { RegionId = "stop-80", Id = "stop-80", Title = "80%", Target = new ProtectionTarget { Kind = "range", StartPercent = null, StopPercent = 80 } },
                        new LimitOption { RegionId = "start-40", Id = "start-40", Title = "40%", Target = new ProtectionTarget { Kind = "range", StartPercent = 40, StopPercent = null } },
                        new LimitOption { RegionId = "start-50", Id = "start-50", Title = "50%", Target = new ProtectionTarget { Kind = "range", StartPercent = 50, StopPercent = null } }
                    }
                };
                fake.SupportedPredicate = t => t != null && fake.IsControlAvailable
                    && (!string.Equals(t.Kind, "range", StringComparison.Ordinal) || (t.StartPercent.HasValue && t.StopPercent.HasValue));

                var c = new BatteryCoordinator(fake, new StateStore(Path.Combine(dir, "state.json")), new AppLogger(Path.Combine(dir, "logs")), localizer);
                PumpUntil(c.InitializeAsync(), TimeSpan.FromSeconds(5));

                tray = new TrayApplicationContext(c, showMainWindowOnStartup: false);
                PumpFor(() => false, TimeSpan.FromMilliseconds(300));
                tray.RefreshMenuTexts();

                Assert.True(GetTrayOptionItem(tray, fake.Options, "stop-80").Checked, "stop-80 should be checked for range 50-80");
                Assert.True(GetTrayOptionItem(tray, fake.Options, "start-50").Checked, "start-50 should be checked for range 50-80");
                Assert.False(GetTrayOptionItem(tray, fake.Options, "stop-60").Checked, "stop-60 should not be checked for range 50-80");

                var stop60 = GetTrayOptionItem(tray, fake.Options, "stop-60");
                var baseline = fake.AppliedTargets.Count;
                stop60.PerformClick();
                PumpFor(() => fake.AppliedTargets.Count > baseline || c.LastError != null, TimeSpan.FromSeconds(5));
                PumpFor(() => !c.IsManualBusy, TimeSpan.FromSeconds(5));

                Assert.Null(c.LastError);
                Assert.Equal(baseline + 1, fake.AppliedTargets.Count);
                var last = fake.AppliedTargets.Last();
                Assert.Equal("range", last.Kind);
                Assert.Equal((int?)60, last.StopPercent);
                Assert.True(last.StartPercent.HasValue && last.StartPercent.Value < 60);
                Assert.Equal((int?)50, last.StartPercent);

                tray.RefreshMenuTexts();
                Assert.True(GetTrayOptionItem(tray, fake.Options, "stop-60").Checked, "stop-60 should be checked after applying range 50-60");
                Assert.False(GetTrayOptionItem(tray, fake.Options, "stop-80").Checked, "stop-80 should be unchecked after applying range 50-60");

                var stdItem = GetTrayOptionItem(tray, fake.Options, "range-standard");
                var baselineStd = fake.AppliedTargets.Count;
                stdItem.PerformClick();
                PumpFor(() => fake.AppliedTargets.Count > baselineStd || c.LastError != null, TimeSpan.FromSeconds(5));
                PumpFor(() => !c.IsManualBusy, TimeSpan.FromSeconds(5));

                Assert.Null(c.LastError);
                Assert.Equal(baselineStd + 1, fake.AppliedTargets.Count);
                var lastStd = fake.AppliedTargets.Last();
                Assert.Equal("mode", lastStd.Kind);
                Assert.Equal("Standard", lastStd.OptionId);
            }
            finally
            {
                if (tray != null) tray.Dispose();
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        private static void RunTrayChargeRangeInvalidScenario()
        {
            var dir = Path.Combine(Path.GetTempPath(), "TopUpGuardTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            TrayApplicationContext tray = null;
            try
            {
                var localizer = new Localizer("zh-CN");
                var fake = new FakeProvider
                {
                    VendorKey = "dell",
                    ControlStyle = LimitControlStyle.ChargeRange,
                    SupportLevel = SupportLevel.Experimental,
                    IsControlAvailable = true,
                    FullTarget = new ProtectionTarget { Kind = "mode", OptionId = "Standard" },
                    RecommendedTarget = new ProtectionTarget { Kind = "range", StartPercent = 40, StopPercent = 60 },
                    Snapshot = new ChargeSnapshot
                    {
                        CurrentTarget = new ProtectionTarget { Kind = "range", StartPercent = 40, StopPercent = 60 },
                        Percent = 75,
                        IsAcOnline = true,
                        IsChargingNow = true
                    },
                    Options = new List<LimitOption>
                    {
                        new LimitOption { RegionId = "start-60", Id = "start-60", Title = "60%", Target = new ProtectionTarget { Kind = "range", StartPercent = 60, StopPercent = null } },
                        new LimitOption { RegionId = "stop-60", Id = "stop-60", Title = "60%", Target = new ProtectionTarget { Kind = "range", StartPercent = null, StopPercent = 60 } }
                    }
                };
                fake.SupportedPredicate = t => t != null && fake.IsControlAvailable
                    && (!string.Equals(t.Kind, "range", StringComparison.Ordinal) || (t.StartPercent.HasValue && t.StopPercent.HasValue));

                var c = new BatteryCoordinator(fake, new StateStore(Path.Combine(dir, "state.json")), new AppLogger(Path.Combine(dir, "logs")), localizer);
                PumpUntil(c.InitializeAsync(), TimeSpan.FromSeconds(5));

                tray = new TrayApplicationContext(c, showMainWindowOnStartup: false);
                PumpFor(() => false, TimeSpan.FromMilliseconds(250));
                tray.RefreshMenuTexts();

                var start60 = GetTrayOptionItem(tray, fake.Options, "start-60");
                var countBefore = fake.AppliedTargets.Count;
                start60.PerformClick();
                PumpFor(() => string.Equals(c.StatusNotice, localizer.T("ErrorInvalidRangeOrder"), StringComparison.Ordinal) || c.LastError != null, TimeSpan.FromSeconds(3));

                Assert.Equal(countBefore, fake.AppliedTargets.Count);
                Assert.Equal(localizer.T("ErrorInvalidRangeOrder"), c.StatusNotice);
                Assert.Null(c.LastError);
            }
            finally
            {
                if (tray != null) tray.Dispose();
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        private static void RunFallbackLanguageSwitchScenario()
        {
            var dir = Path.Combine(Path.GetTempPath(), "TopUpGuardTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            MainForm form = null;
            try
            {
                var wmi = new FakeWmiGateway();
                wmi.SetRows("root\\cimv2", "Win32_Battery", new Dictionary<string, object>
                {
                    ["EstimatedChargeRemaining"] = 75u,
                    ["DesignCapacity"] = 48000u
                });
                var shared = new Localizer("zh-CN");
                var provider = AsusAndFallbackProviderTests.CreateWithSharedLocalizer(wmi, shared);
                Assert.False(provider.IsControlAvailable);

                var c = new BatteryCoordinator(provider, new StateStore(Path.Combine(dir, "state.json")), new AppLogger(Path.Combine(dir, "logs")), shared);
                PumpUntil(c.InitializeAsync(), TimeSpan.FromSeconds(5));

                form = new MainForm(c);
                form.Show();
                for (var i = 0; i < 15; i++) { Application.DoEvents(); Thread.Sleep(15); }

                var vmField = typeof(MainForm).GetField("_viewModel", BindingFlags.Instance | BindingFlags.NonPublic);
                var vm0 = vmField.GetValue(form) as DashboardViewModel;
                Assert.NotNull(vm0);
                Assert.False(vm0.IsControlAvailable);
                var zhReason = shared.T("FallbackUnavailableHint");
                var zhHint = shared.T("FallbackCardHint");
                Assert.Equal(zhReason, vm0.UnavailableReason);
                Assert.Equal(zhHint, vm0.ModeHintText);

                PumpUntil(c.UpdateLanguageAsync("en-US"), TimeSpan.FromSeconds(5));
                form.RefreshFromCoordinator();
                for (var i = 0; i < 20; i++) { Application.DoEvents(); Thread.Sleep(15); }

                var vm1 = vmField.GetValue(form) as DashboardViewModel;
                Assert.NotNull(vm1);
                Assert.Equal("en-US", shared.Language);
                Assert.Equal(shared.T("AppTitle"), form.Text);
                Assert.Equal(shared.T("FallbackUnavailableHint"), vm1.UnavailableReason);
                Assert.Equal(shared.T("FallbackCardHint"), vm1.ModeHintText);
                Assert.NotEqual(zhReason, vm1.UnavailableReason);
                Assert.NotEqual(zhHint, vm1.ModeHintText);
                Assert.DoesNotMatch("[\\u4e00-\\u9fff]", vm1.UnavailableReason);
                Assert.DoesNotMatch("[\\u4e00-\\u9fff]", vm1.ModeHintText);
                Assert.False(vm1.CtaEnabled);
                Assert.False(vm1.TopUpSettingsEnabled);
                Assert.Empty(wmi.Calls);
                Assert.Null(c.LastError);
            }
            finally
            {
                if (form != null) form.Dispose();
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        private static ToolStripMenuItem GetMenuItem(object owner, string fieldName)
        {
            var field = owner.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(field);
            var item = field.GetValue(owner) as ToolStripMenuItem;
            Assert.NotNull(item);
            return item;
        }

        private static System.Drawing.PointF RegionCenter(Form form, string id)
        {
            var field = typeof(MainForm).GetField("_regions", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(field);
            var regions = field.GetValue(form) as List<DashboardRegion>;
            Assert.NotNull(regions);
            foreach (var r in regions)
            {
                if (r.Id == id)
                {
                    return new System.Drawing.PointF(r.Bounds.X + r.Bounds.Width / 2f, r.Bounds.Y + r.Bounds.Height / 2f);
                }
            }
            throw new InvalidOperationException("Region not found: " + id);
        }

        private static void PostClick(System.Windows.Forms.Control form, System.Drawing.PointF logicalPoint)
        {
            var scaleX = form.ClientSize.Width / DashboardLayout.LogicalWidth;
            var scaleY = form.ClientSize.Height / DashboardLayout.LogicalHeight;
            var px = (int)Math.Round(logicalPoint.X * scaleX);
            var py = (int)Math.Round(logicalPoint.Y * scaleY);
            var lParam = (IntPtr)((py << 16) | (px & 0xFFFF));
            PostMessage(form.Handle, WM_LBUTTONDOWN, (IntPtr)1, lParam);
            PostMessage(form.Handle, WM_LBUTTONUP, IntPtr.Zero, lParam);
        }

        private const uint WM_LBUTTONDOWN = 0x0201;
        private const uint WM_LBUTTONUP = 0x0202;

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        private static void PumpUntil(Task task, TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow.Add(timeout);
            while (!task.IsCompleted && DateTime.UtcNow < deadline)
            {
                Application.DoEvents();
                Thread.Sleep(10);
            }
            if (!task.IsCompleted) throw new TimeoutException("Task timeout");
            task.GetAwaiter().GetResult();
            for (var i = 0; i < 5; i++) Application.DoEvents();
        }

        private static void PumpUntilCondition(Func<bool> condition, TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow.Add(timeout);
            while (!condition() && DateTime.UtcNow < deadline)
            {
                Application.DoEvents();
                Thread.Sleep(10);
            }
            if (!condition()) throw new TimeoutException("Condition timeout");
        }

        private sealed class FakeBridge : IChargeControlProvider
        {
            private readonly object _sync = new object();
            private readonly List<ProtectionTarget> _targetsWritten = new List<ProtectionTarget>();
            private ChargeMode _currentMode = ChargeMode.Conservation;
            private bool _blockNextWriteOnce;
            private int _writeInFlight;

            public FakeBridge()
            {
                WriteStarted = new ManualResetEventSlim(false);
                ReleaseFirstWrite = new ManualResetEventSlim(false);
            }

            public string VendorKey { get { return "fake-bridge"; } }
            public SupportLevel SupportLevel { get { return SupportLevel.Verified; } }
            public LimitControlStyle ControlStyle { get { return LimitControlStyle.VendorModes; } }
            public bool IsControlAvailable { get { return true; } }

            public ChargeMode CurrentMode
            {
                get { lock (_sync) { return _currentMode; } }
                set { lock (_sync) { _currentMode = value; } }
            }

            public ProtectionTarget CurrentTarget
            {
                get { lock (_sync) { return ToTarget(_currentMode); } }
                set { lock (_sync) { _currentMode = ToMode(value); } }
            }

            public ManualResetEventSlim WriteStarted { get; private set; }
            public ManualResetEventSlim ReleaseFirstWrite { get; private set; }
            public bool WriteInFlight { get { lock (_sync) { return _writeInFlight > 0; } } }

            public bool BlockNextWriteOnce
            {
                set { lock (_sync) { _blockNextWriteOnce = value; } }
            }

            public List<ChargeMode> GetWriteCalls()
            {
                lock (_sync)
                {
                    var modes = new List<ChargeMode>();
                    foreach (var t in _targetsWritten) modes.Add(ToMode(t));
                    return modes;
                }
            }

            public bool TryProbe(out string reasonUnavailable)
            {
                reasonUnavailable = null;
                return true;
            }

            public void EnsureInitialized()
            {
            }

            public IReadOnlyList<LimitOption> GetLimitOptions()
            {
                return new[]
                {
                    new LimitOption { RegionId = "mode-conservation", Id = "Storage", Title = "日常养护", Subtitle = "固件区间", IconKey = "leaf", Target = ToTarget(ChargeMode.Conservation) },
                    new LimitOption { RegionId = "mode-normal", Id = "Normal", Title = "满充模式", Subtitle = "100%", IconKey = "plug", Target = ToTarget(ChargeMode.Normal) },
                    new LimitOption { RegionId = "mode-rapid", Id = "Quick", Title = "智能快充", Subtitle = "极速", IconKey = "bolt", Target = ToTarget(ChargeMode.RapidCharge) }
                };
            }

            public string GetCardHintText() { return string.Empty; }
            public string GetUnavailableReasonText() { return string.Empty; }

            public ProtectionTarget GetRecommendedDefaultTarget()
            {
                return ToTarget(ChargeMode.Conservation);
            }

            public ProtectionTarget GetFullChargeTarget()
            {
                return ToTarget(ChargeMode.Normal);
            }

            public bool IsSupportedTarget(ProtectionTarget target)
            {
                return target != null && target.Kind == "mode"
                    && (string.Equals(target.OptionId, "Storage", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(target.OptionId, "Normal", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(target.OptionId, "Quick", StringComparison.OrdinalIgnoreCase));
            }

            public ChargeSnapshot ReadSnapshot()
            {
                lock (_sync)
                {
                    return new ChargeSnapshot
                    {
                        CurrentTarget = ToTarget(_currentMode),
                        ActiveOptionId = _currentMode.ToString(),
                        BlockWritesForUnknownState = _currentMode == ChargeMode.Unknown,
                        IsAcOnline = true,
                        IsChargingNow = false,
                        Percent = 80
                    };
                }
            }

            public ApplyResult ApplyTarget(ProtectionTarget target, TimeSpan verifyTimeout)
            {
                bool shouldBlock;
                var mode = ToMode(target);
                lock (_sync)
                {
                    _writeInFlight++;
                    _targetsWritten.Add(target != null ? target.Clone() : null);
                    shouldBlock = _blockNextWriteOnce;
                    if (_blockNextWriteOnce)
                    {
                        _blockNextWriteOnce = false;
                        WriteStarted.Reset();
                        ReleaseFirstWrite.Reset();
                    }
                }

                try
                {
                    if (shouldBlock)
                    {
                        WriteStarted.Set();
                        ReleaseFirstWrite.Wait(TimeSpan.FromSeconds(5));
                    }
                    Thread.Sleep(20);
                    lock (_sync)
                    {
                        _currentMode = mode;
                    }
                    return new ApplyResult { Status = ApplyStatus.Applied };
                }
                finally
                {
                    lock (_sync)
                    {
                        _writeInFlight--;
                    }
                }
            }

            private static ProtectionTarget ToTarget(ChargeMode mode)
            {
                switch (mode)
                {
                    case ChargeMode.Conservation: return new ProtectionTarget { Kind = "mode", OptionId = "Storage" };
                    case ChargeMode.Normal: return new ProtectionTarget { Kind = "mode", OptionId = "Normal" };
                    case ChargeMode.RapidCharge: return new ProtectionTarget { Kind = "mode", OptionId = "Quick" };
                    default: return null;
                }
            }

            private static ChargeMode ToMode(ProtectionTarget target)
            {
                if (target == null) return ChargeMode.Unknown;
                if (string.Equals(target.OptionId, "Storage", StringComparison.OrdinalIgnoreCase)) return ChargeMode.Conservation;
                if (string.Equals(target.OptionId, "Quick", StringComparison.OrdinalIgnoreCase)) return ChargeMode.RapidCharge;
                if (string.Equals(target.OptionId, "Normal", StringComparison.OrdinalIgnoreCase)) return ChargeMode.Normal;
                return ChargeMode.Unknown;
            }
        }
    }
}
