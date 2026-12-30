using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using TopUpGuard.Diagnostics;
using TopUpGuard.Localization;
using TopUpGuard.Control;
using TopUpGuard.Policy;
using TopUpGuard.Service;

namespace TopUpGuard.UI
{
    public sealed class MainForm : Form
    {
        private const int WM_NCHITTEST = 0x0084;
        private const int WM_POWERBROADCAST = 0x0218;
        private const int HTCAPTION = 2;
        private const int HTCLIENT = 1;

        private static readonly StringFormat FormatLeft;
        private static readonly StringFormat FormatCenter;
        private static readonly StringFormat FormatRight;
        private static readonly StringFormat FormatLeftPlain;
        private static readonly StringFormat FormatCenterPlain;

        static MainForm()
        {
            FormatLeft = NewFormat(StringAlignment.Near);
            FormatCenter = NewFormat(StringAlignment.Center);
            FormatRight = NewFormat(StringAlignment.Far);
            FormatLeftPlain = NewFormat(StringAlignment.Near);
            FormatLeftPlain.Trimming = StringTrimming.None;
            FormatCenterPlain = NewFormat(StringAlignment.Center);
            FormatCenterPlain.Trimming = StringTrimming.None;
        }

        private readonly BatteryCoordinator _coordinator;
        private readonly SolidBrush _brush = new SolidBrush(Color.Black);
        private readonly Pen _pen = new Pen(Color.Black, 1f);
        private readonly ToolTip _toolTip;
        private readonly Timer _animTimer;
        private readonly Timer _clockTimer;
        private readonly Timer _trimTimer;
        private readonly Stopwatch _animWatch = new Stopwatch();

        private ThemePalette _palette;
        private Icon _formIcon;
        private string _lastTooltipText = string.Empty;
        private int _localPrefInFlight;
        private string _desiredThemeName;
        private int _desiredDurationMinutes;
        private bool _desiredRf;
        private bool _desiredRu;
        private DashboardViewModel _viewModel;
        private List<DashboardRegion> _regions = new List<DashboardRegion>();
        private float _scale = 1f;
        private bool _disposed;
        private bool _paintErrorLogged;
        private bool _hasShownOnce;
        private readonly int _uiThreadId;

        private ChargeSnapshot _cacheSnapshot;
        private PolicyState _cacheState;
        private string _cacheError;
        private string _cacheNotice;
        private bool _cacheCooldown;
        private bool _cacheBusy;
        private bool _cacheStartup;
        private bool _exportBusy;

        private string _hoverRegionId;
        private string _pressedRegionId;
        private string _focusRegionId;
        private bool _topUpClickPending;

        private float _segX;
        private float _segTargetX;
        private float _segAlpha;
        private float _segAlphaTarget;
        private float _fullAnim;
        private float _unplugAnim;
        private float _startupAnim;
        private float _spinnerAngle;
        private double _lastStepSeconds;

        public MainForm(BatteryCoordinator coordinator)
        {
            _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
            _uiThreadId = Environment.CurrentManagedThreadId;

            Text = L.T("AppTitle");
            FormBorderStyle = FormBorderStyle.None;
            ControlBox = false;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = true;
            MaximizeBox = false;
            MinimizeBox = false;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Color.FromArgb(14, 18, 27);
            DoubleBuffered = true;
            KeyPreview = true;
            Font = new Font("Microsoft YaHei UI", 9f);
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);

            _palette = new ThemePalette(PaletteMode.Dark);
            try
            {
                using (var stream = GetType().Assembly.GetManifestResourceStream("TopUpGuard.Assets.AppIcon.ico"))
                {
                    if (stream != null)
                    {
                        _formIcon = new Icon(stream, new Size(32, 32));
                        Icon = _formIcon;
                    }
                }
            }
            catch { }
            _pen.LineJoin = LineJoin.Round;
            _pen.StartCap = LineCap.Round;
            _pen.EndCap = LineCap.Round;

            _toolTip = new ToolTip
            {
                InitialDelay = 350,
                ReshowDelay = 100,
                AutoPopDelay = 6000,
                ShowAlways = false
            };

            _animTimer = new Timer { Interval = 25 };
            _animTimer.Tick += (s, e) =>
            {
                try { StepAnimations(); }
                catch (Exception ex)
                {
                    _animTimer.Stop();
                    TopUpGuard.Service.BatteryReportExporter.Logger?.Error("Animation timer step failed", ex);
                }
            };

            _clockTimer = new Timer { Interval = 1000 };
            _clockTimer.Tick += (s, e) => TickLocalCountdown();

            _trimTimer = new Timer { Interval = 1500 };
            _trimTimer.Tick += (s, e) =>
            {
                _trimTimer.Stop();
                NativeWindowStyle.TrimWorkingSet();
            };

            _coordinator.StateUpdated += OnCoordinatorStateUpdated;
            _scale = DeviceDpi / 96f;
            ApplyClientSize();
            RebuildFromCoordinatorOnUiThread(forceInvalidate: true);
        }

        private ILocalizer L { get { return _coordinator.Localizer ?? new Localizer("zh-CN"); } }

        public event EventHandler HiddenToTrayViaClose;

        internal bool AllowClose { get; set; }

        public void ShowFromTray()
        {
            if (_disposed || IsDisposed) return;
            var wasHidden = !Visible;
            if (wasHidden) Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            if (wasHidden && IsHandleCreated)
            {
                _scale = CurrentWindowScale();
                ApplyClientSize(true);
                NativeWindowStyle.CenterOnWorkArea(Handle, true);
            }
            Activate();
            BringToFront();
            Focus();
            RefreshFromCoordinator();
            _ = SafeBackgroundTickAsync();
        }

        public void RefreshFromCoordinator()
        {
            if (_disposed || IsDisposed) return;
            if (Environment.CurrentManagedThreadId != _uiThreadId)
            {
                if (!IsHandleCreated) return;
                try
                {
                    BeginInvoke(new Action(RefreshFromCoordinator));
                }
                catch (Exception ex) when (ex is InvalidOperationException || ex is ObjectDisposedException)
                {
                }
                return;
            }

            RebuildFromCoordinatorOnUiThread(forceInvalidate: false);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            _scale = CurrentWindowScale();
            ApplyClientSize(true);
            NativeWindowStyle.CenterOnWorkArea(Handle, false);
            NativeWindowStyle.ApplyRoundedShadow(Handle);
            _trimTimer.Stop();
            _trimTimer.Interval = 3000;
            _trimTimer.Start();
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            base.OnDpiChanged(e);
            _scale = CurrentWindowScale();
            ApplyClientSize(true);
            Invalidate();
        }

        protected override void OnShown(EventArgs e)
        {
            _scale = CurrentWindowScale();
            ApplyClientSize(true);
            try
            {
                BeginInvoke(new Action(() =>
                {
                    if (_disposed || IsDisposed) return;
                    _scale = CurrentWindowScale();
                    ApplyClientSize(true);
                    Invalidate(true);
                }));
            }
            catch { }
            base.OnShown(e);
            if (!_hasShownOnce)
            {
                _hasShownOnce = true;
                StartPosition = FormStartPosition.Manual;
            }
            RefreshFromCoordinator();
            Focus();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            SyncClockTimer();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (IsDisposed || _disposed) return;
            if (Visible)
            {
                RebuildFromCoordinatorOnUiThread(forceInvalidate: true);
            }
            else
            {
                _clockTimer.Stop();
                _animTimer.Stop();
                SnapAnimationsToTargets();
                _trimTimer.Stop();
                _trimTimer.Interval = 1500;
                _trimTimer.Start();
            }
        }

        protected override void OnPaintBackground(PaintEventArgs pevent)
        {
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.ResetClip();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;

            var canvasSize = CurrentCanvasSize();
            var scaleX = canvasSize.Width / DashboardLayout.LogicalWidth;
            var scaleY = canvasSize.Height / DashboardLayout.LogicalHeight;
            g.ScaleTransform(scaleX, scaleY);
            try
            {
                DrawWindowBackground(g);
                DrawHeader(g);
                DrawHeroCard(g);
                DrawModeCard(g);
                DrawTopUpCard(g);
                DrawFeedbackStrip(g);
                DrawFooter(g);
                DrawFocusRing(g);
                _paintErrorLogged = false;
            }
            catch (Exception ex)
            {
                if (!_paintErrorLogged)
                {
                    _paintErrorLogged = true;
                    TopUpGuard.Service.BatteryReportExporter.Logger?.Error("MainForm paint failed", ex);
                }
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var pt = new PointF(e.X / _scaleX, e.Y / _scaleY);
            var hit = HitTest(pt);
            string tip = TooltipFor(hit);
            if (hit == null && DashboardLayout.FeedbackStripRect.Contains(pt) && _viewModel != null)
            {
                tip = _viewModel.StatusText;
            }
            if (!string.Equals(tip, _lastTooltipText, StringComparison.Ordinal))
            {
                _lastTooltipText = tip;
                _toolTip.SetToolTip(this, tip ?? string.Empty);
            }
            if (string.Equals(hit, _hoverRegionId, StringComparison.Ordinal)) return;

            _hoverRegionId = hit;
            Cursor = hit != null && IsRegionEnabled(hit) ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hoverRegionId != null || _pressedRegionId != null)
            {
                _hoverRegionId = null;
                _pressedRegionId = null;
                Cursor = Cursors.Default;
                _lastTooltipText = string.Empty;
                _toolTip.SetToolTip(this, string.Empty);
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            _pressedRegionId = HitTest(new PointF(e.X / _scaleX, e.Y / _scaleY));
            _focusRegionId = null;
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            var downId = _pressedRegionId;
            _pressedRegionId = null;
            var upId = HitTest(new PointF(e.X / _scaleX, e.Y / _scaleY));
            if (upId != null && upId == downId && IsRegionEnabled(upId))
            {
                ExecuteRegionAction(upId);
            }
            Invalidate();
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            var key = keyData & Keys.KeyCode;
            if (key == Keys.Tab)
            {
                MoveFocus((keyData & Keys.Shift) == Keys.Shift ? -1 : 1);
                return true;
            }
            if (key == Keys.Escape)
            {
                HideToTray(false);
                return true;
            }
            if (key == Keys.Enter || key == Keys.Space)
            {
                if (_focusRegionId != null && IsRegionEnabled(_focusRegionId))
                {
                    ExecuteRegionAction(_focusRegionId);
                }
                return true;
            }
            return base.ProcessDialogKey(keyData);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!AllowClose && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                HideToTray(true);
                return;
            }
            base.OnFormClosing(e);
        }

        public static bool ShouldTickOnPowerBroadcast(long wParam)
        {
            return wParam == 0x8013 || wParam == 0x000A;
        }

        private const int WM_NCCALCSIZE = 0x0083;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.Style &= ~(0x00C00000 | 0x00080000 | 0x00040000);
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_NCCALCSIZE)
            {
                m.Result = IntPtr.Zero;
                return;
            }

            if (m.Msg == WM_POWERBROADCAST)
            {
                var evt = m.WParam.ToInt64();
                if (ShouldTickOnPowerBroadcast(evt))
                {
                    _ = SafeBackgroundTickAsync();
                    m.Result = (IntPtr)1;
                    return;
                }
                if (evt == 0x0004 || evt == 0x0012 || evt == 0x0007)
                {
                    m.Result = (IntPtr)1;
                    return;
                }
            }

            base.WndProc(ref m);

            if (m.Msg == WM_NCHITTEST && m.Result.ToInt64() == HTCLIENT)
            {
                var lp = m.LParam.ToInt64();
                var sx = unchecked((short)(lp & 0xFFFF));
                var sy = unchecked((short)((lp >> 16) & 0xFFFF));
                var clientPt = PointToClient(new Point(sx, sy));
                var lx = clientPt.X / _scaleX;
                var ly = clientPt.Y / _scaleY;
                if (ly < 58f && !IsHeaderButtonPoint(lx, ly))
                {
                    m.Result = (IntPtr)HTCAPTION;
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_disposed)
            {
                _disposed = true;
                _coordinator.StateUpdated -= OnCoordinatorStateUpdated;
                _animTimer.Stop();
                _clockTimer.Stop();
                _trimTimer.Stop();
                _animTimer.Dispose();
                _clockTimer.Dispose();
                _trimTimer.Dispose();
                _toolTip.Dispose();
                if (_palette != null)
                {
                    _palette.Dispose();
                    _palette = null;
                }
                if (_formIcon != null)
                {
                    Icon = null;
                    _formIcon.Dispose();
                    _formIcon = null;
                }
                _brush.Dispose();
                _pen.Dispose();
            }
            base.Dispose(disposing);
        }

        private float _scaleX { get { return CurrentCanvasSize().Width / DashboardLayout.LogicalWidth; } }
        private float _scaleY { get { return CurrentCanvasSize().Height / DashboardLayout.LogicalHeight; } }

        private float CurrentWindowScale()
        {
            return (IsHandleCreated ? NativeWindowStyle.GetWindowDpi(Handle) : DeviceDpi) / 96f;
        }

        private void ApplyClientSize(bool force = false)
        {
            var w = (int)Math.Round(DashboardLayout.LogicalWidth * _scale);
            var h = (int)Math.Round(DashboardLayout.LogicalHeight * _scale);
            if (IsHandleCreated)
            {
                var nc = NativeWindowStyle.GetNativeClientSize(Handle);
                if (force || nc.Width != w || nc.Height != h)
                {
                    NativeWindowStyle.SetNativeWindowSize(Handle, w, h);
                }
            }
            else if (force || ClientSize.Width != w || ClientSize.Height != h)
            {
                Size = new Size(w, h);
            }
        }

        private Size CurrentCanvasSize()
        {
            if (IsHandleCreated)
            {
                var nc = NativeWindowStyle.GetNativeClientSize(Handle);
                if (nc.Width > 0 && nc.Height > 0) return nc;
            }
            return ClientSize;
        }

        protected override void OnClientSizeChanged(EventArgs e)
        {
            base.OnClientSizeChanged(e);
            if (!_disposed && !IsDisposed && IsHandleCreated)
            {
                Invalidate(true);
            }
        }

        private void HideToTray(bool viaClose)
        {
            Hide();
            if (viaClose)
            {
                try { HiddenToTrayViaClose?.Invoke(this, EventArgs.Empty); } catch { }
            }
        }

        private void RebuildFromCoordinatorOnUiThread(bool forceInvalidate)
        {
            if (_disposed || IsDisposed) return;

            var snap = _coordinator.LastSnapshot ?? new ChargeSnapshot();
            var state = _coordinator.State ?? new PolicyState();

            var effectiveThemeName = (_localPrefInFlight > 0 && !string.IsNullOrEmpty(_desiredThemeName)) ? _desiredThemeName : state.ThemeName;
            var nextPaletteMode = ThemePalette.ParseMode(effectiveThemeName);
            var themeChanged = _palette == null || _palette.Mode != nextPaletteMode;
            if (themeChanged)
            {
                var old = _palette;
                _palette = new ThemePalette(nextPaletteMode);
                BackColor = _palette.WindowBgBottom;
                if (old != null) old.Dispose();
            }

            _cacheSnapshot = snap;
            _cacheState = state;
            _cacheError = _coordinator.LastError;
            _cacheNotice = _coordinator.StatusNotice;
            _cacheCooldown = _coordinator.IsInCooldown;
            _cacheBusy = _coordinator.IsManualBusy;
            _cacheStartup = StartupRegistration.IsEnabled();

            var newVm = BuildViewModel(DateTimeOffset.UtcNow);
            _regions = DashboardLayout.GetRegions(newVm.BuildControlProfile());
            Text = L.T("AppTitle");
            UpdateAnimationTargets(newVm);

            var changed = forceInvalidate || themeChanged || _viewModel == null || !_viewModel.Equals(newVm);
            _viewModel = newVm;

            SyncClockTimer();
            EnsureAnimationLoop();
            if (changed) Invalidate();
        }

        private DashboardViewModel BuildViewModel(DateTimeOffset now)
        {
            var snap = _cacheSnapshot ?? new ChargeSnapshot();
            var state = _cacheState ?? new PolicyState();
            var busy = _cacheBusy || _topUpClickPending || _coordinator.IsManualBusy;
            var vm = DashboardViewModelBuilder.Build(new DashboardInputs
            {
                Snapshot = snap,
                State = state,
                LastError = _cacheError,
                StatusNotice = _cacheNotice,
                IsInCooldown = _cacheCooldown,
                IsManualBusy = busy,
                StartupEnabled = _cacheStartup,
                ExportBusy = _exportBusy,
                NowUtc = now,
                ControlStyle = SafeProviderValue(p => p.ControlStyle, LimitControlStyle.OptionPills),
                SupportLevel = SafeProviderValue(p => p.SupportLevel, SupportLevel.ReadOnly),
                IsControlAvailable = SafeProviderValue(p => p.IsControlAvailable, false),
                Options = SafeGetLimitOptions(),
                FullChargeTargetAvailable = SafeGetFullChargeTarget() != null,
                CardHintText = SafeGetProviderText(p => p.GetCardHintText()),
                UnavailableReason = SafeGetProviderText(p => p.GetUnavailableReasonText()),
                Localizer = L
            });
            if (_localPrefInFlight > 0)
            {
                if (!string.IsNullOrEmpty(_desiredThemeName)) vm.ThemeIsDark = _desiredThemeName != "light";
                vm.DurationMinutes = _desiredDurationMinutes;
                vm.RestoreOnFullChecked = _desiredRf;
                vm.RestoreOnUnplugChecked = _desiredRu;
            }
            return vm;
        }

        private T SafeProviderValue<T>(Func<IChargeControlProvider, T> selector, T fallback)
        {
            try { return _coordinator.Provider != null ? selector(_coordinator.Provider) : fallback; }
            catch { return fallback; }
        }

        private IReadOnlyList<LimitOption> SafeGetLimitOptions()
        {
            var options = SafeProviderValue<IReadOnlyList<LimitOption>>(p => p.GetLimitOptions(), null);
            return options ?? new List<LimitOption>();
        }

        private ProtectionTarget SafeGetFullChargeTarget()
        {
            return SafeProviderValue<ProtectionTarget>(p => p.GetFullChargeTarget(), null);
        }

        private string SafeGetProviderText(Func<IChargeControlProvider, string> selector)
        {
            var text = SafeProviderValue<string>(selector, string.Empty);
            return text ?? string.Empty;
        }

        private void TickLocalCountdown()
        {
            if (_disposed || IsDisposed || !Visible || WindowState == FormWindowState.Minimized || _cacheState == null || _cacheState.TemporarySession == null)
            {
                _clockTimer.Stop();
                return;
            }

            var next = BuildViewModel(DateTimeOffset.UtcNow);
            _regions = DashboardLayout.GetRegions(next.BuildControlProfile());
            var changed = _viewModel == null || !_viewModel.Equals(next);
            _viewModel = next;
            if (changed)
            {
                Invalidate(ScaleLogicalRect(DashboardLayout.CountdownStripRect));
            }
        }

        private void SyncClockTimer()
        {
            var shouldRun = Visible && WindowState != FormWindowState.Minimized && _cacheState != null && _cacheState.TemporarySession != null && !_disposed;
            if (shouldRun && !_clockTimer.Enabled) _clockTimer.Start();
            else if (!shouldRun && _clockTimer.Enabled) _clockTimer.Stop();
        }

        private void UpdateAnimationTargets(DashboardViewModel vm)
        {
            var targetX = CurrentSegmentTargetX(vm, out var alpha);
            if (_segAlpha < 0.01f && alpha > 0f) _segX = targetX;
            _segTargetX = targetX;
            _segAlphaTarget = alpha;

            _fullTarget = vm.RestoreOnFullChecked ? 1f : 0f;
            _unplugTarget = vm.RestoreOnUnplugChecked ? 1f : 0f;
            _startupTarget = vm.StartupChecked ? 1f : 0f;
        }

        private float _fullTarget;
        private float _unplugTarget;
        private float _startupTarget;

        private float CurrentSegmentTargetX(DashboardViewModel vm, out float alpha)
        {
            if (vm.ControlStyle != LimitControlStyle.VendorModes || !vm.IsControlAvailable)
            {
                alpha = 0f;
                return DashboardLayout.SegmentTrack.X + 4f;
            }

            var regionId = vm.SelectedSegment == SegmentOption.Conservation ? "mode-conservation"
                : vm.SelectedSegment == SegmentOption.Normal ? "mode-normal"
                : vm.SelectedSegment == SegmentOption.Rapid ? "mode-rapid"
                : null;

            alpha = regionId != null ? 1f : 0f;
            if (regionId == null)
            {
                var firstMode = _regions.FirstOrDefault(r => r.Id.StartsWith("mode-", StringComparison.Ordinal));
                return firstMode != null ? firstMode.Bounds.X : DashboardLayout.SegmentTrack.X + 4f;
            }

            var match = _regions.FirstOrDefault(r => r.Id == regionId);
            return match != null ? match.Bounds.X : DashboardLayout.SegmentTrack.X + 4f;
        }

        private bool NeedsAnimationStep(out bool spinnerRunning)
        {
            spinnerRunning = _cacheBusy || _topUpClickPending || _coordinator.IsManualBusy;
            return spinnerRunning
                || Math.Abs(_segX - _segTargetX) > 0.05f
                || Math.Abs(_segAlpha - _segAlphaTarget) > 0.005f
                || Math.Abs(_fullAnim - _fullTarget) > 0.005f
                || Math.Abs(_unplugAnim - _unplugTarget) > 0.005f
                || Math.Abs(_startupAnim - _startupTarget) > 0.005f;
        }

        private void EnsureAnimationLoop()
        {
            if (_disposed || IsDisposed || !Visible) return;
            if (NeedsAnimationStep(out _))
            {
                if (!_animTimer.Enabled)
                {
                    _animWatch.Restart();
                    _lastStepSeconds = 0;
                    _animTimer.Start();
                }
            }
            else
            {
                SnapAnimationsToTargets();
                _animTimer.Stop();
            }
        }

        private void StepAnimations()
        {
            if (_disposed || IsDisposed)
            {
                _animTimer.Stop();
                return;
            }

            var now = _animWatch.Elapsed.TotalSeconds;
            var dt = now - _lastStepSeconds;
            _lastStepSeconds = now;
            if (dt <= 0 || dt > 0.2) dt = 0.04;

            var k = (float)(1d - Math.Exp(-dt * 18d));
            _segX += (_segTargetX - _segX) * k;
            if (Math.Abs(_segX - _segTargetX) < 0.12f) _segX = _segTargetX;
            _segAlpha = Approach(_segAlpha, _segAlphaTarget, k);
            _fullAnim = Approach(_fullAnim, _fullTarget, k);
            _unplugAnim = Approach(_unplugAnim, _unplugTarget, k);
            _startupAnim = Approach(_startupAnim, _startupTarget, k);
            if (_cacheBusy || _topUpClickPending || _coordinator.IsManualBusy)
            {
                _spinnerAngle = (_spinnerAngle + (float)(dt * 380d)) % 360f;
            }

            if (!NeedsAnimationStep(out _))
            {
                SnapAnimationsToTargets();
                _animTimer.Stop();
            }

            Invalidate();
        }

        private void SnapAnimationsToTargets()
        {
            _segX = _segTargetX;
            _segAlpha = _segAlphaTarget;
            _fullAnim = _fullTarget;
            _unplugAnim = _unplugTarget;
            _startupAnim = _startupTarget;
        }

        private static float Approach(float current, float target, float k)
        {
            var next = current + (target - current) * k;
            return Math.Abs(target - next) < 0.006f ? target : next;
        }

        private bool IsHeaderButtonPoint(float lx, float ly)
        {
            var pt = new PointF(lx, ly);
            foreach (var r in _regions)
            {
                if ((r.Id == "theme" || r.Id == "minimize" || r.Id == "close") && r.Bounds.Contains(pt)) return true;
            }
            return false;
        }

        private string HitTest(PointF logicalPoint)
        {
            foreach (var r in _regions)
            {
                if (r.Bounds.Contains(logicalPoint)) return r.Id;
            }
            return null;
        }

        private bool IsRegionEnabled(string id)
        {
            if (string.IsNullOrEmpty(id) || _viewModel == null) return false;
            if (id == "diag-export") return true;
            if (id.StartsWith("mode-", StringComparison.Ordinal)
                || id.StartsWith("opt-", StringComparison.Ordinal)
                || id.StartsWith("stop-", StringComparison.Ordinal)
                || id.StartsWith("start-", StringComparison.Ordinal)
                || string.Equals(id, "range-standard", StringComparison.Ordinal))
            {
                return _viewModel.ModeSelectionEnabled;
            }
            if (id.StartsWith("duration-", StringComparison.Ordinal) || id.StartsWith("toggle-", StringComparison.Ordinal)) return _viewModel.TopUpSettingsEnabled;
            if (id == "topup-action") return _viewModel.CtaEnabled && !_topUpClickPending && !_cacheBusy && !_coordinator.IsManualBusy;
            if (id == "report") return !_exportBusy;
            return true;
        }

        private void MoveFocus(int direction)
        {
            var enabled = _regions.Where(r => IsRegionEnabled(r.Id)).Select(r => r.Id).ToList();
            if (enabled.Count == 0) return;
            var idx = _focusRegionId != null ? enabled.IndexOf(_focusRegionId) : -1;
            idx = idx < 0 ? (direction > 0 ? 0 : enabled.Count - 1) : (idx + direction + enabled.Count) % enabled.Count;
            _focusRegionId = enabled[idx];
            Invalidate();
        }

        private string TooltipFor(string id)
        {
            switch (id)
            {
                case "theme": return L.T("TipTheme");
                case "minimize":
                case "close": return L.T("TipMinimize");
                case "mode-conservation": return L.T("TipModeConservation");
                case "mode-normal": return L.T("TipModeNormal");
                case "mode-rapid": return L.T("TipModeRapid");
                case "duration-60":
                case "duration-120":
                case "duration-180": return L.T("TipDuration");
                case "toggle-full": return L.T("TipToggleFull");
                case "toggle-unplug": return L.T("TipToggleUnplug");
                case "topup-action": return L.T("TipTopUpAction");
                case "startup": return L.T("TipStartup");
                case "report": return L.T("TipReport");
                case "logs": return L.T("TipLogs");
                case "refresh": return L.T("TipRefresh");
                case "diag-export": return L.T("ExportDiagButton");
                default:
                    if (_viewModel != null && _viewModel.Options != null && id != null)
                    {
                        foreach (var option in _viewModel.Options)
                        {
                            if (option != null && string.Equals(option.RegionId, id, StringComparison.Ordinal) && !string.IsNullOrEmpty(option.Title))
                            {
                                return option.Title;
                            }
                        }
                    }
                    return string.Empty;
            }
        }

        private void ExecuteRegionAction(string id)
        {
            switch (id)
            {
                case "theme":
                    _ = SafeThemeSwitchAsync();
                    break;
                case "minimize":
                    HideToTray(false);
                    break;
                case "close":
                    HideToTray(true);
                    break;
                case "duration-60":
                    _ = SafeTopUpSettingsAsync(60, _viewModel.RestoreOnFullChecked, _viewModel.RestoreOnUnplugChecked);
                    break;
                case "duration-120":
                    _ = SafeTopUpSettingsAsync(120, _viewModel.RestoreOnFullChecked, _viewModel.RestoreOnUnplugChecked);
                    break;
                case "duration-180":
                    _ = SafeTopUpSettingsAsync(180, _viewModel.RestoreOnFullChecked, _viewModel.RestoreOnUnplugChecked);
                    break;
                case "toggle-full":
                    _ = SafeTopUpSettingsAsync(_viewModel.DurationMinutes, !_viewModel.RestoreOnFullChecked, _viewModel.RestoreOnUnplugChecked);
                    break;
                case "toggle-unplug":
                    _ = SafeTopUpSettingsAsync(_viewModel.DurationMinutes, _viewModel.RestoreOnFullChecked, !_viewModel.RestoreOnUnplugChecked);
                    break;
                case "topup-action":
                    if (!_topUpClickPending && _viewModel != null)
                    {
                        _ = SafeTopUpActionAsync(_viewModel.CtaIsCancelStyle, _viewModel.DurationMinutes, _viewModel.RestoreOnFullChecked, _viewModel.RestoreOnUnplugChecked);
                    }
                    break;
                case "startup":
                    ToggleStartupSetting();
                    break;
                case "report":
                    if (!_exportBusy) _ = SafeExportReportAsync();
                    break;
                case "logs":
                    OpenLogDirectory();
                    break;
                case "refresh":
                    _ = SafeBackgroundTickAsync();
                    break;
                default:
                    ExecuteModeCardRegionAction(id);
                    break;
            }
        }

        private void ExecuteModeCardRegionAction(string id)
        {
            if (string.IsNullOrEmpty(id) || _viewModel == null) return;
            if (string.Equals(id, "diag-export", StringComparison.Ordinal))
            {
                _ = TrayApplicationContext.RunDiagnosticsExportAsync(_coordinator);
                return;
            }

            if (!_viewModel.IsControlAvailable || !_viewModel.ModeSelectionEnabled) return;

            DashboardOptionVm option = null;
            if (_viewModel.Options != null)
            {
                foreach (var candidate in _viewModel.Options)
                {
                    if (candidate != null && string.Equals(candidate.RegionId, id, StringComparison.Ordinal))
                    {
                        option = candidate;
                        break;
                    }
                }
            }
            if (option == null) return;

            if (_viewModel.ControlStyle == LimitControlStyle.ChargeRange
                && (id.StartsWith("stop-", StringComparison.Ordinal) || id.StartsWith("start-", StringComparison.Ordinal)))
            {
                ExecuteChargeRangeSlotAction(id);
                return;
            }

            if (option.Target != null)
            {
                _ = SafeApplyTargetAsync(option.Target.Clone());
            }
        }

        private void ExecuteChargeRangeSlotAction(string id)
        {
            var isStop = id.StartsWith("stop-", StringComparison.Ordinal);
            var suffix = id.Substring(isStop ? 5 : 6);
            int pct;
            if (!int.TryParse(suffix, NumberStyles.Integer, CultureInfo.InvariantCulture, out pct)) return;

            var lastSnap = _coordinator.LastSnapshot;
            var current = lastSnap != null ? lastSnap.CurrentTarget : null;
            var currentIsRange = current != null && string.Equals(current.Kind, "range", StringComparison.Ordinal);

            int? start;
            int? stop;
            if (isStop)
            {
                stop = pct;
                start = currentIsRange ? current.StartPercent : null;
                if (!start.HasValue) start = GetDefaultStartForStop(pct);
            }
            else
            {
                start = pct;
                stop = currentIsRange ? current.StopPercent : null;
                if (!stop.HasValue) stop = GetDefaultStopForStart(pct);
            }

            if (!start.HasValue || !stop.HasValue
                || start.Value >= stop.Value
                || start.Value < 20 || start.Value > 100
                || stop.Value < 20 || stop.Value > 100)
            {
                _coordinator.ReportLocalNotice(L.T("ErrorInvalidRangeOrder"), false);
                return;
            }

            _ = SafeApplyTargetAsync(new ProtectionTarget { Kind = "range", StartPercent = start.Value, StopPercent = stop.Value });
        }

        private int? GetDefaultStartForStop(int stop)
        {
            int? best = null;
            foreach (var s in EnabledPercents("start-"))
            {
                if (s < stop && (!best.HasValue || s > best.Value)) best = s;
            }
            if (best.HasValue) return best;

            var fallback = Math.Max(20, stop - 10);
            if (fallback < stop) return fallback;
            return 40 < stop ? (int?)40 : null;
        }

        private int? GetDefaultStopForStart(int start)
        {
            int? best = null;
            foreach (var s in EnabledPercents("stop-"))
            {
                if (s > start && (!best.HasValue || s < best.Value)) best = s;
            }
            if (best.HasValue) return best;

            return start + 10 <= 100 ? (int?)(start + 10) : null;
        }

        private List<int> EnabledPercents(string prefix)
        {
            var list = new List<int>();
            if (_viewModel != null && _viewModel.Options != null)
            {
                foreach (var option in _viewModel.Options)
                {
                    if (option == null || string.IsNullOrEmpty(option.RegionId) || !option.RegionId.StartsWith(prefix, StringComparison.Ordinal)) continue;
                    int value;
                    if (int.TryParse(option.RegionId.Substring(prefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
                    {
                        list.Add(value);
                    }
                }
            }
            return list;
        }

        private async Task SafeApplyTargetAsync(ProtectionTarget target)
        {
            if (target == null) return;
            try { await _coordinator.RequestApplyTargetAsync(target); }
            catch (Exception ex) { _coordinator.ReportLocalNotice(L.F("NoticeSwitchFailedFormat", ex.Message), true); }
        }

        private async Task SafeThemeSwitchAsync()
        {
            var next = (_viewModel != null && _viewModel.ThemeIsDark) ? "light" : "dark";
            _desiredThemeName = next;
            _localPrefInFlight++;
            RebuildFromCoordinatorOnUiThread(forceInvalidate: true);
            try
            {
                await _coordinator.UpdateThemeAsync(next);
            }
            catch (Exception ex)
            {
                _coordinator.ReportLocalNotice(L.F("NoticeThemeFailedFormat", ex.Message), true);
            }
            finally
            {
                _localPrefInFlight--;
                if (_localPrefInFlight <= 0)
                {
                    _localPrefInFlight = 0;
                    _desiredThemeName = null;
                    RefreshFromCoordinator();
                }
            }
        }

        private async Task SafeTopUpSettingsAsync(int minutes, bool rf, bool ru)
        {
            _desiredDurationMinutes = minutes;
            _desiredRf = rf;
            _desiredRu = ru;
            _localPrefInFlight++;
            RebuildFromCoordinatorOnUiThread(forceInvalidate: true);
            try
            {
                var ok = await _coordinator.UpdateTopUpSettingsAsync(minutes, rf, ru);
                if (!ok && _coordinator.State.TemporarySession != null)
                {
                    _coordinator.ReportLocalNotice(L.T("NoticeSettingsLocked"), false);
                }
            }
            catch (Exception ex)
            {
                _coordinator.ReportLocalNotice(L.F("NoticeSettingsSaveFailedFormat", ex.Message), true);
            }
            finally
            {
                _localPrefInFlight--;
                if (_localPrefInFlight <= 0)
                {
                    _localPrefInFlight = 0;
                    RefreshFromCoordinator();
                }
            }
        }

        private async Task SafeTopUpActionAsync(bool cancel, int minutes, bool rf, bool ru)
        {
            if (_topUpClickPending) return;
            _topUpClickPending = true;
            RebuildFromCoordinatorOnUiThread(forceInvalidate: true);
            try
            {
                if (cancel) await _coordinator.RequestCancelTopUpAsync();
                else await _coordinator.RequestStartTopUpAsync(TimeSpan.FromMinutes(minutes), rf, ru);
            }
            catch (Exception ex)
            {
                _coordinator.ReportLocalNotice(L.F("NoticeOperationFailedFormat", ex.Message), true);
            }
            finally
            {
                _topUpClickPending = false;
                RebuildFromCoordinatorOnUiThread(forceInvalidate: false);
            }
        }

        private async Task SafeExportReportAsync()
        {
            _exportBusy = true;
            RebuildFromCoordinatorOnUiThread(forceInvalidate: true);
            try
            {
                await Task.Run(() => BatteryReportExporter.ExportAndOpen());
                _coordinator.ReportLocalNotice(L.T("NoticeReportExported"));
            }
            catch (Exception ex)
            {
                _coordinator.ReportLocalNotice(L.F("NoticeReportFailedFormat", ex.Message), true);
            }
            finally
            {
                _exportBusy = false;
                RebuildFromCoordinatorOnUiThread(forceInvalidate: false);
            }
        }

        private void ToggleStartupSetting()
        {
            try
            {
                var next = !StartupRegistration.IsEnabled();
                StartupRegistration.SetEnabled(next, Application.ExecutablePath);
                _coordinator.ReportLocalNotice(next ? L.T("NoticeStartupEnabled") : L.T("NoticeStartupDisabled"));
            }
            catch (Exception ex)
            {
                _coordinator.ReportLocalNotice(L.F("NoticeStartupFailedFormat", ex.Message), true);
            }
            RebuildFromCoordinatorOnUiThread(forceInvalidate: false);
        }

        private void OpenLogDirectory()
        {
            try
            {
                var dir = AppLogger.DefaultDirectoryPath;
                Directory.CreateDirectory(dir);
                Process.Start("explorer.exe", "\"" + dir + "\"");
            }
            catch (Exception ex)
            {
                _coordinator.ReportLocalNotice(L.F("NoticeOpenLogsFailedFormat", ex.Message), true);
            }
        }

        private async Task SafeBackgroundTickAsync()
        {
            try
            {
                await _coordinator.TickAsync();
                RefreshFromCoordinator();
            }
            catch
            {
            }
        }

        private void OnCoordinatorStateUpdated(object sender, EventArgs e)
        {
            if (_disposed || IsDisposed) return;
            try
            {
                if (InvokeRequired)
                {
                    if (IsHandleCreated) BeginInvoke(new Action(RefreshFromCoordinator));
                }
                else
                {
                    RefreshFromCoordinator();
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ObjectDisposedException)
            {
            }
        }

        private void DrawWindowBackground(Graphics g)
        {
            var full = new RectangleF(0f, 0f, DashboardLayout.LogicalWidth, DashboardLayout.LogicalHeight);
            using (var bg = new LinearGradientBrush(full, _palette.WindowBgTop, _palette.WindowBgBottom, LinearGradientMode.Vertical))
            {
                g.FillRectangle(bg, full);
            }

            using (var glow = new SolidBrush(Color.FromArgb(_palette.Mode == PaletteMode.Dark ? 14 : 10, _palette.AccentGreen)))
            {
                g.FillEllipse(glow, 280f, -110f, 260f, 210f);
            }
        }

        private void DrawHeader(Graphics g)
        {
            var tileRect = new RectangleF(18f, 15f, 28f, 28f);
            using (var path = RoundedPath(tileRect, 7.5f))
            using (var lg = new LinearGradientBrush(tileRect, Color.FromArgb(20, 78, 68), Color.FromArgb(14, 30, 44), LinearGradientMode.ForwardDiagonal))
            {
                g.FillPath(lg, path);
                VectorIcons.Draw(g, "bolt", new RectangleF(23.5f, 20f, 17f, 18f), Color.White);
            }

            DrawText(g, L.T("AppHeaderTitle"), _palette.TitleFont, _palette.TextPrimary, new RectangleF(55f, 11f, 220f, 26f), FormatLeft);
            DrawText(g, L.T("AppSubtitle"), _palette.TinyFont, _palette.TextMuted, new RectangleF(56f, 37f, 220f, 15f), FormatLeft);

            DrawHeaderButton(g, "theme", _viewModel != null && _viewModel.ThemeIsDark ? "sun" : "moon", false);
            DrawHeaderButton(g, "minimize", "minus", false);
            DrawHeaderButton(g, "close", "close", true);
        }

        private void DrawHeaderButton(Graphics g, string id, string icon, bool isClose)
        {
            var r = FindRegionRect(id);
            var hover = _hoverRegionId == id;
            var pressed = _pressedRegionId == id;
            if (hover || pressed)
            {
                var bgColor = isClose
                    ? Color.FromArgb(pressed ? 70 : 45, _palette.AccentCoral)
                    : Color.FromArgb(pressed ? 90 : 60, _palette.CardBorder);
                FillRounded(g, r, 8f, bgColor);
            }

            var iconColor = isClose && hover ? _palette.AccentCoral : _palette.TextSecondary;
            VectorIcons.Draw(g, icon, new RectangleF(r.X + 4.5f, r.Y + 4.5f, r.Width - 9f, r.Height - 9f), iconColor);
        }

        private void DrawHeroCard(Graphics g)
        {
            FillCard(g, DashboardLayout.HeroCard, 18f);
            if (_viewModel == null) return;

            var vm = _viewModel;
            var tone = _palette.ToneColor(vm.Accent);
            var ring = DashboardLayout.RingRect;
            var arcRect = RectangleF.Inflate(ring, -10f, -10f);

            using (var trackPen = new Pen(Color.FromArgb(_palette.Mode == PaletteMode.Dark ? 50 : 40, _palette.TextMuted), 10f))
            {
                g.DrawEllipse(trackPen, arcRect);
            }

            var pct = ParsePercent(vm.PercentText);
            if (pct.HasValue && pct.Value > 0)
            {
                var sweep = Math.Max(3f, Math.Min(360f, 360f * pct.Value / 100f));
                using (var glowA = new Pen(Color.FromArgb(_palette.Mode == PaletteMode.Dark ? 24 : 14, tone), 19f))
                using (var glowB = new Pen(Color.FromArgb(_palette.Mode == PaletteMode.Dark ? 38 : 22, tone), 14f))
                {
                    glowA.StartCap = glowA.EndCap = LineCap.Round;
                    glowB.StartCap = glowB.EndCap = LineCap.Round;
                    g.DrawArc(glowA, arcRect, -90f, sweep);
                    g.DrawArc(glowB, arcRect, -90f, sweep);
                }

                var endTone = LerpColor(tone, _palette.Mode == PaletteMode.Dark ? Color.White : _palette.AccentCyan, 0.35f);
                using (var grad = new LinearGradientBrush(arcRect, tone, endTone, LinearGradientMode.ForwardDiagonal))
                using (var arcPen = new Pen(grad, 10.5f))
                {
                    arcPen.StartCap = arcPen.EndCap = LineCap.Round;
                    g.DrawArc(arcPen, arcRect, -90f, sweep);
                }
            }

            var cx = ring.X + ring.Width / 2f;
            var cy = ring.Y + ring.Height / 2f;
            var percentDisplay = vm.PercentText == "--" ? "--" : vm.PercentText + "%";
            DrawText(g, percentDisplay, _palette.RingPercentFont, _palette.TextPrimary, new RectangleF(ring.X, cy - 28f, ring.Width, 42f), FormatCenterPlain);
            DrawText(g, L.T("CurrentChargeLabel"), _palette.TinyFont, _palette.TextMuted, new RectangleF(ring.X, cy + 20f, ring.Width, 18f), FormatCenterPlain);

            var toneAlpha = _palette.Mode == PaletteMode.Dark ? 34 : 26;
            var badgeText = vm.BadgeText;
            var badgeSize = g.MeasureString(badgeText, _palette.BadgeFont, new SizeF(300f, 50f), StringFormat.GenericTypographic);
            var badgeW = Math.Min(226f, badgeSize.Width + 34f);
            var badgeRect = new RectangleF(184f, 74f, badgeW, 25f);
            FillRounded(g, badgeRect, 12.5f, Color.FromArgb(toneAlpha, tone));
            FillCircle(g, 195f, 86.5f, 3f, tone);
            DrawText(g, badgeText, _palette.BadgeFont, tone, new RectangleF(203f, 75f, badgeW - 22f, 23f), FormatLeftPlain);

            DrawText(g, vm.ModeTitleText, _palette.TitleFont, _palette.TextPrimary, new RectangleF(184f, 104f, 232f, 26f), FormatLeft);
            DrawText(g, vm.PowerStatusText, _palette.SmallFont, _palette.TextSecondary, new RectangleF(184f, 132f, 232f, 18f), FormatLeft);

            DrawMetric(g, vm.HealthLabel, vm.HealthValue, new PointF(184f, 160f));
            DrawMetric(g, vm.CyclesLabel, vm.CyclesValue, new PointF(300f, 160f));
            DrawMetric(g, vm.TempLabel, vm.TempValue, new PointF(184f, 200f));
            DrawMetric(g, vm.VoltageLabel, vm.VoltageValue, new PointF(300f, 200f));
        }

        private void DrawMetric(Graphics g, string label, string value, PointF origin)
        {
            DrawText(g, label, _palette.TinyFont, _palette.TextMuted, new RectangleF(origin.X, origin.Y, 112f, 15f), FormatLeft);
            DrawText(g, value, _palette.MetricValueFont, _palette.TextPrimary, new RectangleF(origin.X, origin.Y + 16f, 112f, 21f), FormatLeft);
        }

        private void DrawModeCard(Graphics g)
        {
            if (_viewModel != null && (_viewModel.ControlStyle != LimitControlStyle.VendorModes || !_viewModel.IsControlAvailable))
            {
                ModeCardRenderer.Draw(g, _viewModel, _regions, _palette, _hoverRegionId, _pressedRegionId);
                return;
            }

            FillCard(g, DashboardLayout.ModeCard, 16f);
            if (_viewModel == null) return;
            var vm = _viewModel;

            DrawText(g, L.T("ModeCardTitle"), _palette.SectionFont, _palette.TextPrimary, new RectangleF(32f, 264f, 225f, 20f), FormatLeft);
            DrawText(g, vm.ModeCardTopRightText, _palette.TinyFont, _palette.TextMuted, new RectangleF(262f, 266f, 156f, 18f), FormatRight);

            var track = DashboardLayout.SegmentTrack;
            FillRounded(g, track, 13f, _palette.SegmentTrackBg);
            StrokeRounded(g, track, 13f, _palette.CardBorder, 1f);

            if (_segAlpha > 0.005f)
            {
                var w = FindFirstModeWidth();
                var pill = new RectangleF(_segX, 294f, w, 56f);
                var selTone = SelectedSegmentTone(vm.SelectedSegment);
                var alpha = (int)Math.Round(_segAlpha * 255f);
                var pillBg = _palette.Mode == PaletteMode.Dark ? Color.FromArgb(alpha, 35, 47, 68) : Color.FromArgb(alpha, 255, 255, 255);

                if (_palette.Mode == PaletteMode.Light)
                {
                    FillRounded(g, new RectangleF(pill.X, pill.Y + 2f, pill.Width, pill.Height), 11f, Color.FromArgb(alpha / 6, 15, 23, 42));
                }
                FillRoundedAlpha(g, pill, 11f, pillBg);
                StrokeRoundedAlpha(g, pill, 11f, Color.FromArgb(alpha / 2, selTone), 1.2f);
            }

            foreach (var region in _regions)
            {
                if (!region.Id.StartsWith("mode-", StringComparison.Ordinal)) continue;
                DrawSegmentItem(g, region.Bounds, region.Id, vm);
            }

            var hintColor = !vm.CtaIsCancelStyle && (SelectedSegmentIsNormal(vm)) ? _palette.AccentAmber : _palette.TextSecondary;
            DrawText(g, vm.ModeHintText, _palette.SmallFont, hintColor, new RectangleF(32f, 363f, 388f, 30f), FormatLeft);
        }

        private void DrawSegmentItem(Graphics g, RectangleF r, string id, DashboardViewModel vm)
        {
            var selected = (id == "mode-conservation" && vm.SelectedSegment == SegmentOption.Conservation)
                || (id == "mode-normal" && vm.SelectedSegment == SegmentOption.Normal)
                || (id == "mode-rapid" && vm.SelectedSegment == SegmentOption.Rapid);

            string icon;
            string title;
            string sub;
            Color accent;
            if (id == "mode-conservation")
            {
                icon = "leaf"; title = L.T("ModeStorageTitle"); sub = L.T("ModeStorageBandSubtitle"); accent = _palette.AccentGreen;
            }
            else if (id == "mode-normal")
            {
                icon = "plug"; title = L.T("ModeNormalTitle"); sub = "100%"; accent = _palette.AccentAmber;
            }
            else
            {
                icon = "bolt"; title = L.T("ModeQuickTitle"); sub = L.T("ModeQuickSub"); accent = _palette.AccentIndigo;
            }

            var fg = selected ? accent : (vm.ModeSelectionEnabled ? _palette.TextSecondary : _palette.TextMuted);
            var titleColor = selected ? _palette.TextPrimary : fg;

            var iconBox = new RectangleF(r.X + 11f, r.Y + 19f, 17f, 17f);
            VectorIcons.Draw(g, icon, iconBox, fg);
            DrawText(g, title, _palette.BadgeFont, titleColor, new RectangleF(r.X + 32f, r.Y + 11f, r.Width - 36f, 20f), FormatLeft);
            DrawText(g, sub, _palette.TinyFont, fg, new RectangleF(r.X + 32f, r.Y + 30f, r.Width - 36f, 16f), FormatLeft);
        }

        private void DrawTopUpCard(Graphics g)
        {
            FillCard(g, DashboardLayout.TopUpCard, 16f);
            if (_viewModel == null) return;
            var vm = _viewModel;
            var settingsEnabled = vm.TopUpSettingsEnabled;

            DrawText(g, L.T("TopUpLabel"), _palette.SectionFont, _palette.TextPrimary, new RectangleF(32f, 425f, 200f, 20f), FormatLeft);
            DrawText(g, L.T("TopUpScenarioHint"), _palette.TinyFont, _palette.TextMuted, new RectangleF(300f, 428f, 118f, 16f), FormatRight);

            DrawText(g, L.T("DurationLimitLabel"), _palette.BodyFont, settingsEnabled ? _palette.TextSecondary : _palette.TextMuted, new RectangleF(32f, 456f, 180f, 20f), FormatLeft);
            DrawDurationPill(g, "duration-60", L.F("DurationHoursShort", 1), 60, vm);
            DrawDurationPill(g, "duration-120", L.F("DurationHoursShort", 2), 120, vm);
            DrawDurationPill(g, "duration-180", L.F("DurationHoursShort", 3), 180, vm);

            DrawToggleRow(g, "toggle-full", L.T("ToggleFullLabel"), _fullAnim, vm.RestoreOnFullChecked, settingsEnabled);
            DrawToggleRow(g, "toggle-unplug", L.T("ToggleUnplugLabel"), _unplugAnim, vm.RestoreOnUnplugChecked, settingsEnabled);

            DrawCountdownStrip(g, vm);
            DrawCta(g, vm);
        }

        private void DrawDurationPill(Graphics g, string id, string text, int minutes, DashboardViewModel vm)
        {
            var r = FindRegionRect(id);
            var selected = vm.DurationMinutes == minutes;
            var enabled = vm.TopUpSettingsEnabled;
            var hover = enabled && _hoverRegionId == id;

            Color bg;
            Color border;
            Color fg;
            if (selected)
            {
                bg = Color.FromArgb(_palette.Mode == PaletteMode.Dark ? 36 : 26, _palette.AccentCyan);
                border = _palette.AccentCyan;
                fg = _palette.Mode == PaletteMode.Dark ? _palette.AccentCyan : _palette.AccentCyan;
            }
            else
            {
                bg = hover ? _palette.CardBorder : _palette.SegmentTrackBg;
                border = hover ? _palette.TextMuted : _palette.CardBorder;
                fg = enabled ? _palette.TextSecondary : _palette.TextMuted;
            }

            FillRounded(g, r, 8f, bg);
            StrokeRounded(g, r, 8f, border, selected ? 1.3f : 1f);
            DrawText(g, text, selected ? _palette.BadgeFont : _palette.SmallFont, fg, r, FormatCenter);
        }

        private void DrawToggleRow(Graphics g, string id, string label, float anim, bool isOn, bool enabled)
        {
            var r = FindRegionRect(id);
            var hover = enabled && _hoverRegionId == id;
            if (hover)
            {
                FillRounded(g, new RectangleF(r.X - 2f, r.Y, r.Width + 4f, r.Height), 8f, Color.FromArgb(_palette.Mode == PaletteMode.Dark ? 35 : 28, _palette.CardBorder));
            }

            DrawText(g, label, _palette.BodyFont, enabled ? _palette.TextPrimary : _palette.TextMuted, new RectangleF(r.X + 4f, r.Y, r.Width - 56f, r.Height), FormatLeft);
            var track = new RectangleF(r.Right - 44f, r.Y + 4f, 36f, 20f);
            var switchOnColor = enabled ? _palette.AccentGreen : LerpColor(_palette.AccentGreen, _palette.TextMuted, 0.3f);
            DrawSwitch(g, track, anim, isOn, switchOnColor);
        }

        private void DrawSwitch(Graphics g, RectangleF track, float anim, bool isOn, Color onColor)
        {
            var baseOff = _palette.Mode == PaletteMode.Light ? Color.FromArgb(203, 213, 225) : Color.FromArgb(58, 71, 94);
            var bg = LerpColor(baseOff, onColor, anim);
            FillRounded(g, track, track.Height / 2f, bg);
            StrokeRounded(g, track, track.Height / 2f, Color.FromArgb(85, _palette.TextMuted), 1f);

            var knobD = track.Height - 4f;
            var knobX = track.X + 2f + anim * (track.Width - 4f - knobD);
            FillCircle(g, knobX + knobD / 2f + 0.5f, track.Y + track.Height / 2f + 1f, knobD / 2f, Color.FromArgb(45, 0, 0, 0));
            FillCircle(g, knobX + knobD / 2f, track.Y + track.Height / 2f, knobD / 2f, Color.White);
        }

        private void DrawCountdownStrip(Graphics g, DashboardViewModel vm)
        {
            var strip = DashboardLayout.CountdownStripRect;
            var hasSession = vm.CtaIsCancelStyle;
            var mainColor = hasSession ? _palette.AccentCyan : _palette.TextSecondary;

            DrawText(g, vm.CountdownMainText, hasSession ? _palette.SectionFont : _palette.SmallFont, mainColor, new RectangleF(strip.X, strip.Y, 205f, 19f), FormatLeft);
            DrawText(g, vm.CountdownSubText, _palette.TinyFont, _palette.TextMuted, new RectangleF(strip.X + 185f, strip.Y + 1f, strip.Width - 185f, 18f), FormatRight);

            var barBg = new RectangleF(strip.X, strip.Bottom - 2f, strip.Width, 2f);
            FillRounded(g, barBg, 1f, _palette.SegmentTrackBg);
            if (hasSession && _cacheState != null && _cacheState.TemporarySession != null)
            {
                var s = _cacheState.TemporarySession;
                var total = (s.DeadlineUtc - s.StartedUtc).TotalSeconds;
                if (total > 1)
                {
                    var remaining = Math.Max(0d, (s.DeadlineUtc - DateTimeOffset.UtcNow).TotalSeconds);
                    var progress = Math.Max(0f, Math.Min(1f, 1f - (float)(remaining / total)));
                    if (progress > 0.003f)
                    {
                        var fill = new RectangleF(barBg.X, barBg.Y, Math.Max(4f, barBg.Width * progress), barBg.Height);
                        FillRounded(g, fill, 1f, _palette.AccentCyan);
                    }
                }
            }
        }

        private void DrawCta(Graphics g, DashboardViewModel vm)
        {
            var r = FindRegionRect("topup-action");
            var isBusyText = string.Equals(vm.CtaText, L.T("TopUpBusyCta"), StringComparison.Ordinal);
            var hover = _hoverRegionId == "topup-action" && vm.CtaEnabled;
            var pressed = _pressedRegionId == "topup-action" && vm.CtaEnabled;

            if (vm.CtaIsCancelStyle)
            {
                FillRounded(g, r, 11f, Color.FromArgb(_palette.Mode == PaletteMode.Dark ? 36 : 22, _palette.AccentCoral));
                StrokeRounded(g, r, 11f, Color.FromArgb(170, _palette.AccentCoral), 1.3f);
            }
            else if (!vm.CtaEnabled && !isBusyText)
            {
                FillRounded(g, r, 11f, _palette.SegmentTrackBg);
            }
            else if (!vm.CtaEnabled)
            {
                FillRounded(g, r, 11f, Color.FromArgb(_palette.Mode == PaletteMode.Dark ? 55 : 35, _palette.AccentCyan));
            }
            else
            {
                using (var grad = new LinearGradientBrush(r, _palette.AccentGreen, _palette.AccentCyan, LinearGradientMode.Horizontal))
                using (var ctaPath = RoundedPath(r, 11f))
                {
                    g.FillPath(grad, ctaPath);
                }
                if (hover || pressed)
                {
                    FillRounded(g, r, 11f, Color.FromArgb(pressed ? 36 : 20, Color.White));
                }
            }

            Color contentColor;
            if (vm.CtaIsCancelStyle) contentColor = _palette.AccentCoral;
            else if (vm.CtaEnabled) contentColor = Color.White;
            else contentColor = isBusyText ? _palette.AccentCyan : _palette.TextMuted;

            var textSize = g.MeasureString(vm.CtaText, _palette.ButtonFont, new SizeF(600f, 80f), StringFormat.GenericTypographic);
            var iconW = 18f;
            var gap = 8f;
            var groupW = textSize.Width + iconW + gap;
            var startX = r.X + (r.Width - groupW) / 2f;
            var cy = r.Y + r.Height / 2f;

            if (isBusyText)
            {
                using (var spinPen = new Pen(contentColor, 2.2f) { StartCap = LineCap.Round })
                {
                    g.DrawArc(spinPen, startX, cy - 7f, 14f, 14f, _spinnerAngle, 255f);
                }
            }
            else
            {
                VectorIcons.Draw(g, vm.CtaIsCancelStyle ? "refresh" : "bolt", new RectangleF(startX, cy - 9f, 18f, 18f), contentColor);
            }

            DrawText(g, vm.CtaText, _palette.ButtonFont, contentColor, new RectangleF(startX + iconW + gap - 4f, r.Y, textSize.Width + 24f, r.Height), FormatLeftPlain);
        }

        private void DrawFeedbackStrip(Graphics g)
        {
            if (_viewModel == null) return;
            var strip = DashboardLayout.FeedbackStripRect;
            var tone = _palette.ToneColor(_viewModel.StatusTone);
            var cy = strip.Y + strip.Height / 2f;

            FillCircle(g, 37f, cy, 6f, Color.FromArgb(35, tone));
            FillCircle(g, 37f, cy, 3f, tone);

            var textColor = _viewModel.StatusTone == AccentTone.Coral ? _palette.AccentCoral
                : _viewModel.StatusTone == AccentTone.Amber ? _palette.AccentAmber
                : _palette.TextSecondary;
            DrawText(g, _viewModel.StatusText, _palette.SmallFont, textColor, new RectangleF(50f, strip.Y, strip.Right - 50f, strip.Height), FormatLeft);
        }

        private void DrawFooter(Graphics g)
        {
            var startupRect = FindRegionRect("startup");
            var startupHover = _hoverRegionId == "startup";
            if (startupHover) FillRounded(g, startupRect, 8f, Color.FromArgb(35, _palette.CardBorder));
            var miniTrack = new RectangleF(startupRect.X + 2f, startupRect.Y + 8.5f, 26f, 15f);
            DrawMiniSwitch(g, miniTrack, _startupAnim, _viewModel != null && _viewModel.StartupChecked);
            DrawText(g, L.T("FooterStartupShort"), _palette.SmallFont, _palette.TextPrimary, new RectangleF(miniTrack.Right + 7f, startupRect.Y, 72f, startupRect.Height), FormatLeft);

            DrawGhostButton(g, "report", "doc", L.T("FooterReport"), _viewModel != null && _viewModel.FooterActionsEnabled);
            DrawGhostButton(g, "logs", "folder", L.T("FooterLogs"), true);
            DrawGhostButton(g, "refresh", "refresh", L.T("FooterRefresh"), true);
        }

        private void DrawMiniSwitch(Graphics g, RectangleF track, float anim, bool isOn)
        {
            var onColor = _palette.AccentGreen;
            var bg = LerpColor(_palette.Mode == PaletteMode.Light ? Color.FromArgb(203, 213, 225) : Color.FromArgb(58, 71, 94), onColor, anim);
            FillRounded(g, track, track.Height / 2f, bg);
            StrokeRounded(g, track, track.Height / 2f, Color.FromArgb(85, _palette.TextMuted), 1f);
            var d = track.Height - 4f;
            var x = track.X + 2f + anim * (track.Width - 4f - d);
            FillCircle(g, x + d / 2f, track.Y + track.Height / 2f, d / 2f, Color.White);
        }

        private void DrawGhostButton(Graphics g, string id, string icon, string label, bool enabled)
        {
            var r = FindRegionRect(id);
            var hover = enabled && _hoverRegionId == id;
            var pressed = enabled && _pressedRegionId == id;
            var bg = pressed ? _palette.CardBorder : hover ? _palette.SegmentTrackBg : Color.Transparent;
            if (bg != Color.Transparent || hover || pressed)
            {
                FillRounded(g, r, 8f, hover ? _palette.SegmentTrackBg : bg);
            }
            if (hover) StrokeRounded(g, r, 8f, _palette.CardBorder, 1f);

            var fg = enabled ? _palette.TextSecondary : _palette.TextMuted;
            VectorIcons.Draw(g, icon, new RectangleF(r.X + 7f, r.Y + 9f, 14f, 14f), fg);
            DrawText(g, label, _palette.SmallFont, fg, new RectangleF(r.X + 23f, r.Y, r.Width - 24f, r.Height), FormatLeft);
        }

        private void DrawFocusRing(Graphics g)
        {
            if (string.IsNullOrEmpty(_focusRegionId) || !IsRegionEnabled(_focusRegionId)) return;
            var r = FindRegionRect(_focusRegionId);
            if (r.Width <= 0f) return;
            using (var p = new Pen(_palette.AccentCyan, 1.4f) { DashStyle = DashStyle.Dash })
            using (var path = RoundedPath(RectangleF.Inflate(r, 2f, 2f), 10f))
            {
                g.DrawPath(p, path);
            }
        }

        private RectangleF FindRegionRect(string id)
        {
            foreach (var r in _regions)
            {
                if (r.Id == id) return r.Bounds;
            }
            return RectangleF.Empty;
        }

        private float FindFirstModeWidth()
        {
            var modeCount = 0;
            float? firstWidth = null;
            foreach (var r in _regions)
            {
                if (!r.Id.StartsWith("mode-", StringComparison.Ordinal)) continue;
                if (!firstWidth.HasValue) firstWidth = r.Bounds.Width;
                modeCount++;
            }
            if (firstWidth.HasValue) return firstWidth.Value;
            return (DashboardLayout.SegmentTrack.Width - 8f) / Math.Max(1, modeCount);
        }

        private Color SelectedSegmentTone(SegmentOption option)
        {
            switch (option)
            {
                case SegmentOption.Conservation: return _palette.AccentGreen;
                case SegmentOption.Normal: return _palette.AccentAmber;
                case SegmentOption.Rapid: return _palette.AccentIndigo;
                default: return _palette.TextMuted;
            }
        }

        private bool SelectedSegmentIsNormal(DashboardViewModel vm)
        {
            return vm.SelectedSegment == SegmentOption.Normal || vm.SelectedSegment == SegmentOption.Rapid;
        }

        private Rectangle ScaleLogicalRect(RectangleF logical)
        {
            return new Rectangle(
                (int)Math.Floor(logical.X * _scaleX) - 2,
                (int)Math.Floor(logical.Y * _scaleY) - 2,
                (int)Math.Ceiling(logical.Width * _scaleX) + 4,
                (int)Math.Ceiling(logical.Height * _scaleY) + 4);
        }

        private static StringFormat NewFormat(StringAlignment alignment)
        {
            var sf = new StringFormat();
            sf.Alignment = alignment;
            sf.LineAlignment = StringAlignment.Center;
            sf.Trimming = StringTrimming.EllipsisCharacter;
            sf.FormatFlags = StringFormatFlags.NoWrap;
            return sf;
        }

        private void DrawText(Graphics g, string text, Font font, Color color, RectangleF rect, StringFormat format)
        {
            if (string.IsNullOrEmpty(text) || rect.Width <= 0f || rect.Height <= 0f) return;
            _brush.Color = color;
            g.DrawString(text, font, _brush, rect, format);
        }

        private void FillCard(Graphics g, RectangleF rect, float radius)
        {
            FillRounded(g, rect, radius, _palette.CardBg);
            StrokeRounded(g, rect, radius, _palette.CardBorder, 1f);
        }

        private void FillRounded(Graphics g, RectangleF rect, float radius, Color color)
        {
            if (rect.Width <= 0f || rect.Height <= 0f) return;
            using (var path = RoundedPath(rect, radius))
            {
                _brush.Color = color;
                g.FillPath(_brush, path);
            }
        }

        private void FillRoundedAlpha(Graphics g, RectangleF rect, float radius, Color color)
        {
            FillRounded(g, rect, radius, color);
        }

        private void StrokeRounded(Graphics g, RectangleF rect, float radius, Color color, float width)
        {
            if (rect.Width <= 0f || rect.Height <= 0f) return;
            using (var path = RoundedPath(rect, radius))
            {
                _pen.Color = color;
                _pen.Width = width;
                g.DrawPath(_pen, path);
            }
        }

        private void StrokeRoundedAlpha(Graphics g, RectangleF rect, float radius, Color color, float width)
        {
            StrokeRounded(g, rect, radius, color, width);
        }

        private void FillCircle(Graphics g, float cx, float cy, float radius, Color color)
        {
            if (radius <= 0f) return;
            _brush.Color = color;
            g.FillEllipse(_brush, cx - radius, cy - radius, radius * 2f, radius * 2f);
        }

        private static GraphicsPath RoundedPath(RectangleF rect, float radius)
        {
            return VectorIcons.RoundedRectPath(rect, radius);
        }

        private static Color LerpColor(Color a, Color b, float t)
        {
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            return Color.FromArgb(
                (int)(a.A + (b.A - a.A) * t),
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
        }

        private static int? ParsePercent(string text)
        {
            int v;
            if (int.TryParse(text, out v)) return Math.Max(0, Math.Min(100, v));
            return null;
        }
    }
}
