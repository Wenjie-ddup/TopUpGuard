using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using TopUpGuard.Battery;
using TopUpGuard.Control;
using TopUpGuard.Policy;
using TopUpGuard.Service;
using Microsoft.Win32;

namespace TopUpGuard.UI
{
    public sealed class TrayApplicationContext : ApplicationContext
    {
        private readonly BatteryCoordinator _coordinator;
        private readonly NotifyIcon _notifyIcon;
        private readonly ContextMenuStrip _menu;
        private readonly ToolStripMenuItem _statusItem;
        private readonly ToolStripMenuItem _conservationItem;
        private readonly ToolStripMenuItem _normalItem;
        private readonly ToolStripMenuItem _rapidItem;
        private readonly ToolStripMenuItem _topUpItem;
        private readonly ToolStripMenuItem _cancelTopUpItem;
        private readonly ToolStripMenuItem _startupItem;
        private readonly ToolStripMenuItem _respectExternalItem;
        private readonly ToolStripMenuItem _reportItem;
        public const string ShowSignalEventName = @"Local\BatteryCare.SingleInstance.ShowPanel";

        private readonly Timer _pollTimer;
        private Timer _startupTrimTimer;
        private System.Threading.EventWaitHandle _showEvent;
        private System.Threading.RegisteredWaitHandle _showWaitHandle;
        private readonly MainForm _mainForm;
        private readonly System.Threading.SynchronizationContext _uiContext;

        public static int ComputePollIntervalMs(bool sessionActive, bool formVisible)
        {
            return sessionActive ? 5000 : (formVisible ? 10000 : 60000);
        }

        public static bool ShouldTickOnPowerModeChange(PowerModes mode)
        {
            return mode == PowerModes.Resume || mode == PowerModes.StatusChange;
        }

        private readonly bool _showMainWindowOnStartup;
        private Icon _ownedTrayIcon;
        private Color _lastTrayAccent = Color.Empty;
        private bool _exportMenuBusy;
        private bool _notifiedHiddenOnce;
        private bool _exiting;
        private readonly int _uiThreadId;
        private bool _disposed;

        public TrayApplicationContext(BatteryCoordinator coordinator, bool showMainWindowOnStartup = false)
        {
            _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
            _showMainWindowOnStartup = showMainWindowOnStartup;
            _uiContext = new System.Windows.Forms.WindowsFormsSynchronizationContext();
            _uiThreadId = Environment.CurrentManagedThreadId;
            _mainForm = new MainForm(coordinator);

            _menu = new ContextMenuStrip { Font = new Font("Microsoft YaHei UI", 9f) };
            _statusItem = new ToolStripMenuItem("当前状态") { Enabled = false };
            _menu.Items.Add(_statusItem);
            _menu.Items.Add(new ToolStripSeparator());

            _conservationItem = new ToolStripMenuItem("日常养护（约 75–80%）") { CheckOnClick = false };
            _conservationItem.Click += async (s, e) => { await RunMenuCommandAsync(() => _coordinator.RequestApplyTargetAsync(new ProtectionTarget { Kind = "mode", OptionId = "Storage" })); };
            _menu.Items.Add(_conservationItem);

            _normalItem = new ToolStripMenuItem("满充模式（100%）") { CheckOnClick = false };
            _normalItem.Click += async (s, e) => { await RunMenuCommandAsync(() => _coordinator.RequestApplyTargetAsync(new ProtectionTarget { Kind = "mode", OptionId = "Normal" })); };
            _menu.Items.Add(_normalItem);

            _rapidItem = new ToolStripMenuItem("智能快充（充到 100%，速度更快）") { CheckOnClick = false };
            _rapidItem.Click += async (s, e) => { await RunMenuCommandAsync(() => _coordinator.RequestApplyTargetAsync(new ProtectionTarget { Kind = "mode", OptionId = "Quick" })); };
            _menu.Items.Add(_rapidItem);

            _menu.Items.Add(new ToolStripSeparator());

            _topUpItem = new ToolStripMenuItem("临时充满 100%（自动恢复）");
            _topUpItem.Click += async (s, e) =>
            {
                if (_coordinator.State.TemporarySession != null)
                {
                    ShowBalloon("临时充满已在进行中", "当前会话参数已锁定；如需调整，请先取消本次临时充满。", ToolTipIcon.Info);
                    return;
                }
                var st = _coordinator.State;
                var mins = st.TopUpDurationMinutes == 60 || st.TopUpDurationMinutes == 120 || st.TopUpDurationMinutes == 180 ? st.TopUpDurationMinutes : 120;
                await RunMenuCommandAsync(() => _coordinator.RequestStartTopUpAsync(TimeSpan.FromMinutes(mins), st.DefaultRestoreOnFull, st.DefaultRestoreOnUnplug));
            };
            _menu.Items.Add(_topUpItem);

            _cancelTopUpItem = new ToolStripMenuItem("取消临时充满并恢复默认");
            _cancelTopUpItem.Click += async (s, e) => { await RunMenuCommandAsync(() => _coordinator.RequestCancelTopUpAsync()); };
            _menu.Items.Add(_cancelTopUpItem);

            _menu.Items.Add(new ToolStripSeparator());

            var openItem = new ToolStripMenuItem("打开面板");
            openItem.Click += (s, e) => _mainForm.ShowFromTray();
            _menu.Items.Add(openItem);

            _startupItem = new ToolStripMenuItem("开机自动启动") { Checked = StartupRegistration.IsEnabled(), CheckOnClick = false };
            _startupItem.Click += (s, e) =>
            {
                try
                {
                    var next = !StartupRegistration.IsEnabled();
                    StartupRegistration.SetEnabled(next, Application.ExecutablePath);
                    _startupItem.Checked = next;
                }
                catch (Exception ex)
                {
                    ShowBalloon("开机自启设置失败", ex.Message, ToolTipIcon.Warning);
                }
            };
            _menu.Items.Add(_startupItem);

            _respectExternalItem = new ToolStripMenuItem("允许外部修改覆盖默认档位") { CheckOnClick = false, Checked = coordinator.State != null && coordinator.State.RespectExternalModeChange };
            _respectExternalItem.Click += async (s, e) =>
            {
                try
                {
                    await _coordinator.UpdateRespectExternalModeAsync(!_coordinator.State.RespectExternalModeChange);
                }
                catch (Exception ex)
                {
                    ShowBalloon("默认档位守护设置失败", ex.Message, ToolTipIcon.Warning);
                }
                RefreshUi();
            };
            _menu.Items.Add(_respectExternalItem);

            _reportItem = new ToolStripMenuItem("导出电池报告");
            _reportItem.Click += async (s, e) =>
            {
                if (_exportMenuBusy) return;
                _exportMenuBusy = true;
                _reportItem.Enabled = false;
                try
                {
                    await Task.Run(() => BatteryReportExporter.ExportAndOpen());
                }
                catch (Exception ex)
                {
                    ShowBalloon("导出电池报告失败", ex.Message, ToolTipIcon.Warning);
                }
                finally
                {
                    _exportMenuBusy = false;
                    _reportItem.Enabled = true;
                }
            };
            _menu.Items.Add(_reportItem);

            _menu.Items.Add(new ToolStripSeparator());

            var exitItem = new ToolStripMenuItem("退出");
            exitItem.Click += (s, e) => ExitApplication();
            _menu.Items.Add(exitItem);

            _menu.Opened += (s, e) =>
            {
                RefreshUi();
                _ = SafePollTickAsync();
            };

            _notifyIcon = new NotifyIcon
            {
                ContextMenuStrip = _menu,
                Visible = true,
                Text = "电池养护"
            };
            SetTrayAccent(ResolveTrayColor(_coordinator.LastSnapshot, _coordinator.State), force: true);
            _notifyIcon.MouseClick += (s, e) =>
            {
                if (e.Button == MouseButtons.Left) _mainForm.ShowFromTray();
            };

            _coordinator.StateUpdated += OnCoordinatorStateUpdated;
            _coordinator.AutoRestored += OnAutoRestored;
            _mainForm.HiddenToTrayViaClose += OnMainFormHiddenViaClose;
            _mainForm.VisibleChanged += OnMainFormVisibleChanged;
            SystemEvents.PowerModeChanged += OnPowerModeChanged;

            _pollTimer = new Timer { Interval = 60000 };
            _pollTimer.Tick += async (s, e) =>
            {
                if (_exiting) return;
                await SafePollTickAsync();
            };
            _pollTimer.Start();

            _startupTrimTimer = new Timer { Interval = 15000 };
            _startupTrimTimer.Tick += (s, e) =>
            {
                _startupTrimTimer.Stop();
                NativeWindowStyle.TrimWorkingSet();
                _startupTrimTimer.Dispose();
            };
            _startupTrimTimer.Start();

            _showEvent = new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.AutoReset, ShowSignalEventName);
            _showWaitHandle = System.Threading.ThreadPool.RegisterWaitForSingleObject(
                _showEvent,
                (s, timedOut) => ShowMainWindowFromExternal(),
                null,
                System.Threading.Timeout.Infinite,
                false);

            _ = InitializeStartupAsync();
        }

        public void ShowMainWindowFromExternal()
        {
            if (_disposed || _exiting || _mainForm.IsDisposed) return;
            try
            {
                if (System.Threading.Thread.CurrentThread.ManagedThreadId != _uiThreadId)
                {
                    _uiContext.Post(_ => ShowMainWindowFromExternal(), null);
                    return;
                }
                _mainForm.ShowFromTray();
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ObjectDisposedException)
            {
            }
        }

        protected override void ExitThreadCore()
        {
            _exiting = true;
            _pollTimer.Stop();
            base.ExitThreadCore();
        }

        protected override void Dispose(bool disposing)
        {
            if (_disposed)
            {
                base.Dispose(disposing);
                return;
            }

            if (disposing)
            {
                _exiting = true;
                _disposed = true;
                _pollTimer.Stop();
                _pollTimer.Dispose();
                if (_startupTrimTimer != null)
                {
                    _startupTrimTimer.Stop();
                    _startupTrimTimer.Dispose();
                    _startupTrimTimer = null;
                }
                if (_showWaitHandle != null)
                {
                    _showWaitHandle.Unregister(null);
                    _showWaitHandle = null;
                }
                if (_showEvent != null)
                {
                    _showEvent.Dispose();
                    _showEvent = null;
                }
                _coordinator.StateUpdated -= OnCoordinatorStateUpdated;
                _coordinator.AutoRestored -= OnAutoRestored;
                _mainForm.HiddenToTrayViaClose -= OnMainFormHiddenViaClose;
                _mainForm.VisibleChanged -= OnMainFormVisibleChanged;
                SystemEvents.PowerModeChanged -= OnPowerModeChanged;

                _notifyIcon.Visible = false;
                _notifyIcon.Dispose();
                if (_ownedTrayIcon != null)
                {
                    _ownedTrayIcon.Dispose();
                    _ownedTrayIcon = null;
                }

                _menu.Dispose();
                (_uiContext as System.IDisposable)?.Dispose();
                _mainForm.AllowClose = true;
                if (!_mainForm.IsDisposed)
                {
                    _mainForm.Dispose();
                }
            }

            base.Dispose(disposing);
        }

        private async Task InitializeStartupAsync()
        {
            try { await _coordinator.InitializeAsync(); }
            catch { }

            if (_exiting) return;
            RefreshUi();
            if (_showMainWindowOnStartup)
            {
                _mainForm.ShowFromTray();
            }
        }

        private async Task SafePollTickAsync()
        {
            try { await _coordinator.TickAsync(); }
            catch { }
            RefreshUi();
        }

        private async Task RunMenuCommandAsync(Func<Task<ChargeSnapshot>> action)
        {
            try
            {
                await action();
                var lastError = _coordinator.LastError;
                if (!string.IsNullOrEmpty(lastError))
                {
                    ShowBalloon("电池养护操作未生效", lastError, ToolTipIcon.Warning);
                }
            }
            catch (Exception ex)
            {
                ShowBalloon("电池养护操作失败", ex.Message, ToolTipIcon.Warning);
            }
            RefreshUi();
        }

        private void ExitApplication()
        {
            if (_exiting) return;
            _exiting = true;
            _pollTimer.Stop();
            _mainForm.AllowClose = true;
            try { _mainForm.Close(); } catch { }
            ExitThread();
        }

        private void OnCoordinatorStateUpdated(object sender, EventArgs e)
        {
            if (_exiting || _disposed || _mainForm.IsDisposed) return;
            try
            {
                if (_uiContext != null && System.Threading.Thread.CurrentThread.ManagedThreadId != _uiThreadId)
                {
                    _uiContext.Post(_ => RefreshUi(), null);
                }
                else
                {
                    RefreshUi();
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ObjectDisposedException)
            {
            }
        }

        private void OnAutoRestored(string reason, string message)
        {
            if (_exiting || _disposed || _mainForm.IsDisposed) return;
            try
            {
                if (_uiContext != null)
                {
                    _uiContext.Post(_ =>
                    {
                        if (!_exiting) ShowBalloon("电池养护已自动恢复", message, ToolTipIcon.Info, 4500);
                    }, null);
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ObjectDisposedException)
            {
            }
        }

        private void OnMainFormHiddenViaClose(object sender, EventArgs e)
        {
            if (_notifiedHiddenOnce || _exiting) return;
            _notifiedHiddenOnce = true;
            ShowBalloon("电池养护仍在后台保护", "点击关闭只是隐藏到系统托盘，右键托盘图标可快速切换模式。", ToolTipIcon.Info, 4500);
        }

        private void OnMainFormVisibleChanged(object sender, EventArgs e)
        {
            RefreshUi();
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (!_exiting && ShouldTickOnPowerModeChange(e.Mode))
            {
                _ = SafePollTickAsync();
            }
        }

        private void RefreshUi()
        {
            if (_exiting || _disposed || _mainForm.IsDisposed) return;
            if (System.Threading.Thread.CurrentThread.ManagedThreadId != _uiThreadId)
            {
                try { _uiContext.Post(_ => RefreshUi(), null); }
                catch { }
                return;
            }

            var snapshot = _coordinator.LastSnapshot ?? new ChargeSnapshot();
            var state = _coordinator.State ?? new PolicyState();
            var sessionActive = state.TemporarySession != null;
            var mode = UiText.LegacyModeOf(snapshot);

            _statusItem.Text = "当前：" + UiText.ModeDisplayName(mode) + " · 电量 "
                + (snapshot.Percent.HasValue ? snapshot.Percent.Value.ToString() : "--") + "%"
                + (sessionActive ? "（临时充满中）" : "");
            _conservationItem.Checked = !sessionActive && mode == ChargeMode.Conservation;
            _normalItem.Checked = !sessionActive && mode == ChargeMode.Normal;
            _rapidItem.Checked = !sessionActive && mode == ChargeMode.RapidCharge;
            _rapidItem.Visible = _coordinator.Provider.IsSupportedTarget(new ProtectionTarget { Kind = "mode", OptionId = "Quick" });
            _cancelTopUpItem.Enabled = sessionActive;
            _topUpItem.Enabled = !sessionActive;
            _startupItem.Checked = StartupRegistration.IsEnabled();
            _respectExternalItem.Checked = state.RespectExternalModeChange;

            var mins = state.TopUpDurationMinutes == 60 || state.TopUpDurationMinutes == 120 || state.TopUpDurationMinutes == 180 ? state.TopUpDurationMinutes : 120;
            _topUpItem.Text = "临时充满 100%（" + (mins / 60) + " 小时自动恢复）";

            _notifyIcon.Text = UiText.FormatTrayTooltip(snapshot, state, DateTimeOffset.UtcNow);
            SetTrayAccent(ResolveTrayColor(snapshot, state), force: false);

            var targetInterval = ComputePollIntervalMs(sessionActive, _mainForm.Visible);
            if (_pollTimer.Interval != targetInterval) _pollTimer.Interval = targetInterval;
            if (!_pollTimer.Enabled && !_exiting) _pollTimer.Start();
        }

        private void SetTrayAccent(Color accent, bool force)
        {
            if (!force && _ownedTrayIcon != null && accent.ToArgb() == _lastTrayAccent.ToArgb()) return;
            var next = TrayIconRenderer.CreateStateIcon(accent, SystemInformation.SmallIconSize);
            _notifyIcon.Icon = next;
            var previous = _ownedTrayIcon;
            _ownedTrayIcon = next;
            _lastTrayAccent = accent;
            if (previous != null) previous.Dispose();
        }

        private static Color ResolveTrayColor(ChargeSnapshot snapshot, PolicyState state)
        {
            if (state != null && state.TemporarySession != null) return Color.FromArgb(56, 189, 248);
            var mode = UiText.LegacyModeOf(snapshot);
            switch (mode)
            {
                case ChargeMode.Conservation: return Color.FromArgb(52, 211, 153);
                case ChargeMode.RapidCharge: return Color.FromArgb(129, 140, 248);
                case ChargeMode.Normal: return Color.FromArgb(251, 191, 36);
                default: return Color.FromArgb(148, 163, 184);
            }
        }

        private void ShowBalloon(string title, string message, ToolTipIcon icon, int timeoutMs = 3500)
        {
            try
            {
                _notifyIcon.ShowBalloonTip(timeoutMs, title, message, icon);
            }
            catch
            {
            }
        }
    }
}
