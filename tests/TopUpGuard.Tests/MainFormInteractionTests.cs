using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using TopUpGuard.Battery;
using TopUpGuard.Control;
using TopUpGuard.Diagnostics;
using TopUpGuard.Policy;
using TopUpGuard.Service;
using TopUpGuard.UI;
using Xunit;

namespace TopUpGuard.Tests
{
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

                var center = RegionCenter("toggle-full");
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

                PostClick(form, RegionCenter("toggle-full"));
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

                var ctaCenter = RegionCenter("topup-action");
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

        private static System.Drawing.PointF RegionCenter(string id)
        {
            foreach (var r in DashboardLayout.GetRegions(true))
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
                    new LimitOption { RegionId = "mode-conservation", Id = "Storage", Title = "日常养护", Target = ToTarget(ChargeMode.Conservation) },
                    new LimitOption { RegionId = "mode-normal", Id = "Normal", Title = "满充模式", Target = ToTarget(ChargeMode.Normal) },
                    new LimitOption { RegionId = "mode-rapid", Id = "Quick", Title = "智能快充", Target = ToTarget(ChargeMode.RapidCharge) }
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
