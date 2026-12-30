using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using TopUpGuard.Battery;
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

        private sealed class FakeBridge : IBatteryModeController
        {
            private readonly object _sync = new object();
            private readonly List<ChargeMode> _writes = new List<ChargeMode>();
            private bool _blockNextWriteOnce;
            private int _writeInFlight;

            public FakeBridge()
            {
                WriteStarted = new ManualResetEventSlim(false);
                ReleaseFirstWrite = new ManualResetEventSlim(false);
            }

            public ChargeMode CurrentMode { get; set; } = ChargeMode.Conservation;
            public ManualResetEventSlim WriteStarted { get; private set; }
            public ManualResetEventSlim ReleaseFirstWrite { get; private set; }
            public bool WriteInFlight { get { lock (_sync) { return _writeInFlight > 0; } } }

            public bool BlockNextWriteOnce
            {
                set { lock (_sync) { _blockNextWriteOnce = value; } }
            }

            public List<ChargeMode> GetWriteCalls()
            {
                lock (_sync) { return new List<ChargeMode>(_writes); }
            }

            public BatterySnapshot ReadSnapshot()
            {
                lock (_sync)
                {
                    return new BatterySnapshot
                    {
                        Mode = CurrentMode,
                        IsAcOnline = true,
                        Percent = 80,
                        SupportedModes = new List<ChargeMode> { ChargeMode.Normal, ChargeMode.Conservation, ChargeMode.RapidCharge }
                    };
                }
            }

            public void SetModeVerified(ChargeMode mode, TimeSpan verifyTimeout)
            {
                bool shouldBlock;
                lock (_sync)
                {
                    _writeInFlight++;
                    _writes.Add(mode);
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
                        CurrentMode = mode;
                    }
                }
                finally
                {
                    lock (_sync)
                    {
                        _writeInFlight--;
                    }
                }
            }
        }
    }
}
