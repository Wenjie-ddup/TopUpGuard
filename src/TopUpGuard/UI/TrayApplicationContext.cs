using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading.Tasks;
using System.Windows.Forms;
using TopUpGuard.Battery;
using TopUpGuard.Control;
using TopUpGuard.Diagnostics;
using TopUpGuard.Localization;
using TopUpGuard.Policy;
using TopUpGuard.Service;
using Microsoft.Win32;

namespace TopUpGuard.UI
{
    public sealed class TrayApplicationContext : ApplicationContext
    {
        public const string ShowSignalEventName = @"Local\TopUpGuard.SingleInstance.ShowPanel";

        private readonly BatteryCoordinator _coordinator;
        private readonly NotifyIcon _notifyIcon;
        private readonly ContextMenuStrip _menu;
        private readonly ToolStripMenuItem _statusItem;
        private readonly ToolStripMenuItem _readOnlyMenuItem;
        private readonly ToolStripSeparator _optionsSeparator;
        private readonly List<ToolStripMenuItem> _dynamicOptionItems = new List<ToolStripMenuItem>();
        private readonly List<string> _dynamicBoundRegionIds = new List<string>();
        private readonly ToolStripMenuItem _topUpItem;
        private readonly ToolStripMenuItem _cancelTopUpItem;
        private readonly ToolStripMenuItem _openItem;
        private readonly ToolStripMenuItem _langMenu;
        private readonly ToolStripMenuItem _startupItem;
        private readonly ToolStripMenuItem _respectExternalItem;
        private readonly ToolStripMenuItem _reportItem;
        private readonly ToolStripMenuItem _diagItem;
        private readonly ToolStripMenuItem _adminRestartItem;
        private readonly ToolStripMenuItem _exitItem;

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

        private ILocalizer L { get { return _coordinator.Localizer ?? new Localizer("zh-CN"); } }

        public TrayApplicationContext(BatteryCoordinator coordinator, bool showMainWindowOnStartup = false)
        {
            _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
            _showMainWindowOnStartup = showMainWindowOnStartup;
            _uiContext = new System.Windows.Forms.WindowsFormsSynchronizationContext();
            _uiThreadId = Environment.CurrentManagedThreadId;
            _mainForm = new MainForm(coordinator);

            _menu = new ContextMenuStrip { Font = new Font("Microsoft YaHei UI", 9f) };
            _statusItem = new ToolStripMenuItem(L.T("TrayStatusInitial")) { Enabled = false };
            _menu.Items.Add(_statusItem);

            _readOnlyMenuItem = new ToolStripMenuItem(L.T("StatusReadOnlyUnavailable")) { Enabled = false, Visible = false, CheckOnClick = false };
            _menu.Items.Add(_readOnlyMenuItem);

            _optionsSeparator = new ToolStripSeparator();
            _menu.Items.Add(_optionsSeparator);

            _topUpItem = new ToolStripMenuItem(L.T("TrayTopUpMenu"));
            _topUpItem.Click += async (s, e) =>
            {
                if (_coordinator.State.TemporarySession != null)
                {
                    ShowBalloon(L.T("BalloonTopUpAlreadyTitle"), L.T("BalloonTopUpLockedBody"), ToolTipIcon.Info);
                    return;
                }
                var st = _coordinator.State;
                var mins = st.TopUpDurationMinutes == 60 || st.TopUpDurationMinutes == 120 || st.TopUpDurationMinutes == 180 ? st.TopUpDurationMinutes : 120;
                await RunMenuCommandAsync(() => _coordinator.RequestStartTopUpAsync(TimeSpan.FromMinutes(mins), st.DefaultRestoreOnFull, st.DefaultRestoreOnUnplug));
            };
            _menu.Items.Add(_topUpItem);

            _cancelTopUpItem = new ToolStripMenuItem(L.T("CancelTopUpMenu"));
            _cancelTopUpItem.Click += async (s, e) => { await RunMenuCommandAsync(() => _coordinator.RequestCancelTopUpAsync()); };
            _menu.Items.Add(_cancelTopUpItem);

            _menu.Items.Add(new ToolStripSeparator());

            _openItem = new ToolStripMenuItem(L.T("TrayOpenPanel"));
            _openItem.Click += (s, e) => _mainForm.ShowFromTray();
            _menu.Items.Add(_openItem);

            _langMenu = new ToolStripMenuItem(L.T("LangMenu"));
            AddLanguageChild("auto");
            AddLanguageChild("zh-CN");
            AddLanguageChild("en-US");
            _menu.Items.Add(_langMenu);

            _menu.Items.Add(new ToolStripSeparator());

            _startupItem = new ToolStripMenuItem(L.T("TrayStartupMenu")) { Checked = StartupRegistration.IsEnabled(), CheckOnClick = false };
            _startupItem.Click += (s, e) =>
            {
                try
                {
                    var next = !StartupRegistration.IsEnabled();
                    StartupRegistration.SetEnabled(next, Application.ExecutablePath);
                    _startupItem.Checked = next;
                    RefreshUi();
                }
                catch (Exception ex)
                {
                    ShowBalloon(L.T("BalloonStartupFailedTitle"), ex.Message, ToolTipIcon.Warning);
                }
            };
            _menu.Items.Add(_startupItem);

            _respectExternalItem = new ToolStripMenuItem(L.T("TrayRespectExternalMenu")) { CheckOnClick = false, Checked = coordinator.State != null && coordinator.State.RespectExternalModeChange };
            _respectExternalItem.Click += async (s, e) =>
            {
                try
                {
                    await _coordinator.UpdateRespectExternalModeAsync(!_coordinator.State.RespectExternalModeChange);
                }
                catch (Exception ex)
                {
                    ShowBalloon(L.T("BalloonRespectExternalFailedTitle"), ex.Message, ToolTipIcon.Warning);
                }
                RefreshUi();
            };
            _menu.Items.Add(_respectExternalItem);

            _menu.Items.Add(new ToolStripSeparator());

            _reportItem = new ToolStripMenuItem(L.T("TrayExportReport"));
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
                    ShowBalloon(L.T("BalloonReportFailedTitle"), ex.Message, ToolTipIcon.Warning);
                }
                finally
                {
                    _exportMenuBusy = false;
                    _reportItem.Enabled = true;
                }
            };
            _menu.Items.Add(_reportItem);

            _diagItem = new ToolStripMenuItem(L.T("DiagExportMenu"));
            _diagItem.Click += async (s, e) =>
            {
                try
                {
                    await RunDiagnosticsExportAsync(_coordinator);
                }
                catch (Exception ex)
                {
                    ShowBalloon(L.T("DiagExportMenu"), ex.Message, ToolTipIcon.Warning);
                }
                RefreshUi();
            };
            _menu.Items.Add(_diagItem);

            _adminRestartItem = new ToolStripMenuItem(L.T("RestartAsAdminMenu"));
            _adminRestartItem.Click += (s, e) =>
            {
                try { RestartAsAdministrator(); }
                catch (Exception ex) { ShowBalloon(L.T("RestartAsAdminMenu"), ex.Message, ToolTipIcon.Warning); }
            };
            _menu.Items.Add(_adminRestartItem);

            _menu.Items.Add(new ToolStripSeparator());

            _exitItem = new ToolStripMenuItem(L.T("TrayExit"));
            _exitItem.Click += (s, e) => ExitApplication();
            _menu.Items.Add(_exitItem);

            _menu.Opened += (s, e) =>
            {
                RefreshUi();
                _ = SafePollTickAsync();
            };

            _notifyIcon = new NotifyIcon
            {
                ContextMenuStrip = _menu,
                Visible = true,
                Text = L.T("BatteryCareLabel")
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

            _showEvent = CreateShowEvent();
            _showWaitHandle = System.Threading.ThreadPool.RegisterWaitForSingleObject(
                _showEvent,
                (s, timedOut) => ShowMainWindowFromExternal(),
                null,
                System.Threading.Timeout.Infinite,
                false);

            RefreshUi();
            _ = InitializeStartupAsync();
        }

        public static EventWaitHandleSecurity CreateShowEventSecurity()
        {
            return KernelObjectSecurity.CreateEventSecurity();
        }

        private static System.Threading.EventWaitHandle CreateShowEvent()
        {
            try
            {
                bool createdNew;
                var ev = new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.AutoReset, ShowSignalEventName, out createdNew, CreateShowEventSecurity());
                if (createdNew)
                {
                    KernelObjectSecurity.TryApplyMediumIntegrityLabel(ev.SafeWaitHandle);
                }
                return ev;
            }
            catch (Exception)
            {
                try
                {
                    return new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.AutoReset, ShowSignalEventName);
                }
                catch (Exception)
                {
                    return new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.AutoReset);
                }
            }
        }

        public static async Task RunDiagnosticsExportAsync(BatteryCoordinator coordinator)
        {
            if (coordinator == null) throw new ArgumentNullException(nameof(coordinator));

            try
            {
                var overrideHook = DiagnosticExporter.OverrideExportForTest;
                if (overrideHook != null)
                {
                    await overrideHook();
                    return;
                }

                var appVersion = Assembly.GetExecutingAssembly().GetName().Version.ToString();
                var path = await Task.Run(() => DiagnosticExporter.ExportForProvider(new SystemManagementWmiGateway(), coordinator.Provider, appVersion, null));
                coordinator.ReportLocalNotice(coordinator.Localizer.F("DiagExported", path), false);
            }
            catch (Exception ex)
            {
                coordinator.ReportLocalNotice(coordinator.Localizer.F("DiagExportFailedFormat", ex.Message), true);
            }
        }

        public void RestartAsAdministrator()
        {
            try
            {
                if (IsCurrentProcessAdmin())
                {
                    ShowBalloon(L.T("RestartAsAdminMenu"), L.T("AlreadyAdminNotice"), ToolTipIcon.Info);
                    _coordinator.ReportLocalNotice(L.T("AlreadyAdminNotice"), false);
                    return;
                }

                var started = StartupHandover.TryOldSideHandover(
                    () => StartupHandover.StartElevatedProcess(Application.ExecutablePath, Process.GetCurrentProcess().Id, _coordinator.StoreFilePath),
                    () => ExitApplication());

                if (!started)
                {
                    ShowBalloon(L.T("RestartAsAdminMenu"), L.T("AdminRestartCancelled"), ToolTipIcon.Info, 4500);
                    _coordinator.ReportLocalNotice(L.T("AdminRestartCancelled"), false);
                }
            }
            catch (Exception ex)
            {
                ShowBalloon(L.T("RestartAsAdminMenu"), ex.Message, ToolTipIcon.Warning);
            }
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

        public void RefreshMenuTexts()
        {
            if (_exiting || _disposed) return;
            if (System.Threading.Thread.CurrentThread.ManagedThreadId != _uiThreadId)
            {
                try { _uiContext.Post(_ => RefreshMenuTexts(), null); }
                catch { }
                return;
            }
            RefreshUi();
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

        private void AddLanguageChild(string tag)
        {
            var item = new ToolStripMenuItem(GetLanguageLabel(tag)) { Tag = tag, CheckOnClick = false };
            item.Click += async (s, e) =>
            {
                var selected = (s as ToolStripMenuItem)?.Tag as string ?? tag;
                await SelectLanguageAsync(selected);
            };
            _langMenu.DropDownItems.Add(item);
        }

        private string GetLanguageLabel(string tag)
        {
            if (tag == "zh-CN") return L.T("LangZhCn");
            if (tag == "en-US") return L.T("LangEnglish");
            return L.T("LangAuto");
        }

        private async Task SelectLanguageAsync(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return;
            try
            {
                await _coordinator.UpdateLanguageAsync(tag);
            }
            catch (Exception ex)
            {
                ShowBalloon(L.T("LangMenu"), ex.Message, ToolTipIcon.Warning);
            }
            RefreshMenuTexts();
            if (!_mainForm.IsDisposed) _mainForm.RefreshFromCoordinator();
        }

        private async Task InitializeStartupAsync()
        {
            try { await _coordinator.InitializeAsync(); }
            catch { }

            if (_exiting || _disposed) return;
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
                    ShowBalloon(L.T("BalloonActionNotAppliedTitle"), lastError, ToolTipIcon.Warning);
                }
            }
            catch (Exception ex)
            {
                ShowBalloon(L.T("BalloonActionFailedTitle"), ex.Message, ToolTipIcon.Warning);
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
                        if (!_exiting && !_disposed) ShowBalloon(L.T("BalloonAutoRestoredTitle"), message, ToolTipIcon.Info, 4500);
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
            ShowBalloon(L.T("BalloonStillProtectingTitle"), L.T("BalloonStillProtectingBody"), ToolTipIcon.Info, 4500);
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
            var isControlAvailable = SafeProviderBool(p => p.IsControlAvailable, false);

            SyncDynamicOptionItems(snapshot, sessionActive, isControlAvailable);

            var targetDesc = snapshot.CurrentTarget != null ? UiText.DescribeTarget(snapshot.CurrentTarget, L) : UiText.ModeDisplayName(mode, L);
            _statusItem.Text = L.T("CurrentStatusPrefix") + targetDesc + " · "
                + L.F("ChargePercentFormat", snapshot.Percent.HasValue ? snapshot.Percent.Value.ToString() : "--")
                + (sessionActive ? L.T("TopUpParenSuffix") : "");

            var fullTarget = SafeGetFullChargeTarget();
            var mins = state.TopUpDurationMinutes == 60 || state.TopUpDurationMinutes == 120 || state.TopUpDurationMinutes == 180 ? state.TopUpDurationMinutes : 120;
            _topUpItem.Visible = true;
            _topUpItem.Enabled = isControlAvailable && fullTarget != null && !sessionActive;
            _topUpItem.Text = L.F("TrayTopUpAutoRestoreFormat", mins / 60)
                + (isControlAvailable && fullTarget == null ? " (" + L.T("TopUpUnsupportedHint") + ")" : "");

            _cancelTopUpItem.Text = L.T("CancelTopUpMenu");
            _cancelTopUpItem.Enabled = sessionActive;
            _openItem.Text = L.T("TrayOpenPanel");

            _langMenu.Text = L.T("LangMenu");
            var pref = state.LanguagePreference ?? "auto";
            foreach (ToolStripItem dropItem in _langMenu.DropDownItems)
            {
                var child = dropItem as ToolStripMenuItem;
                if (child == null) continue;
                var tag = child.Tag as string ?? string.Empty;
                child.Text = GetLanguageLabel(tag);
                child.Checked = string.Equals(tag, pref, StringComparison.OrdinalIgnoreCase);
            }

            _startupItem.Text = L.T("TrayStartupMenu");
            _startupItem.Checked = StartupRegistration.IsEnabled();
            _respectExternalItem.Text = L.T("TrayRespectExternalMenu");
            _respectExternalItem.Checked = state.RespectExternalModeChange;
            _reportItem.Text = L.T("TrayExportReport");
            _diagItem.Text = L.T("DiagExportMenu");
            _adminRestartItem.Text = L.T("RestartAsAdminMenu");
            _exitItem.Text = L.T("TrayExit");

            _notifyIcon.Text = UiText.FormatTrayTooltip(snapshot, state, DateTimeOffset.UtcNow, L);
            SetTrayAccent(ResolveTrayColor(snapshot, state), force: false);

            var targetInterval = ComputePollIntervalMs(sessionActive, _mainForm.Visible);
            if (_pollTimer.Interval != targetInterval) _pollTimer.Interval = targetInterval;
            if (!_pollTimer.Enabled && !_exiting) _pollTimer.Start();
        }

        private void SyncDynamicOptionItems(ChargeSnapshot snapshot, bool sessionActive, bool isControlAvailable)
        {
            var options = new List<LimitOption>();
            if (isControlAvailable)
            {
                var raw = SafeGetLimitOptions();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var opt in raw)
                {
                    if (opt == null || opt.Target == null || string.IsNullOrEmpty(opt.RegionId)) continue;
                    if (seen.Add(opt.RegionId)) options.Add(opt);
                }
            }

            var desiredIds = new List<string>();
            foreach (var opt in options) desiredIds.Add(opt.RegionId);

            var sequenceUnchanged = isControlAvailable && SequenceEquals(_dynamicBoundRegionIds, desiredIds);
            if (!sequenceUnchanged)
            {
                foreach (var item in _dynamicOptionItems)
                {
                    _menu.Items.Remove(item);
                    item.Dispose();
                }
                _dynamicOptionItems.Clear();
                _dynamicBoundRegionIds.Clear();

                if (isControlAvailable)
                {
                    var insertIndex = _menu.Items.IndexOf(_readOnlyMenuItem);
                    var optionsSnapshot = options.ToArray();
                    for (var i = 0; i < options.Count; i++)
                    {
                        var capturedRegionId = options[i].RegionId;
                        var capturedTarget = options[i].Target != null ? options[i].Target.Clone() : null;
                        var capturedOptions = optionsSnapshot;
                        var item = new ToolStripMenuItem(ResolveOptionTitle(options[i])) { CheckOnClick = false };
                        item.Click += async (s, e) =>
                        {
                            if (IsChargeRangePartialSlot(capturedRegionId))
                            {
                                var current = _coordinator.LastSnapshot != null ? _coordinator.LastSnapshot.CurrentTarget : null;
                                var combined = DashboardLayout.TryBuildRangeTarget(capturedRegionId, current, capturedOptions);
                                if (combined == null)
                                {
                                    _coordinator.ReportLocalNotice(L.T("ErrorInvalidRangeOrder"), false);
                                    return;
                                }
                                await RunMenuCommandAsync(() => _coordinator.RequestApplyTargetAsync(combined.Clone()));
                                return;
                            }

                            if (capturedTarget == null) return;
                            await RunMenuCommandAsync(() => _coordinator.RequestApplyTargetAsync(capturedTarget));
                        };
                        _menu.Items.Insert(insertIndex + i, item);
                        _dynamicOptionItems.Add(item);
                        _dynamicBoundRegionIds.Add(options[i].RegionId);
                    }
                }
            }

            if (isControlAvailable)
            {
                _readOnlyMenuItem.Visible = false;
                for (var i = 0; i < _dynamicOptionItems.Count && i < options.Count; i++)
                {
                    var opt = options[i];
                    var item = _dynamicOptionItems[i];
                    item.Text = ResolveOptionTitle(opt);
                    item.Checked = ComputeTrayOptionChecked(opt, snapshot, sessionActive);
                }
            }
            else
            {
                _readOnlyMenuItem.Visible = true;
                _readOnlyMenuItem.Text = L.T("StatusReadOnlyUnavailable");
                _readOnlyMenuItem.Checked = false;
            }

            _optionsSeparator.Visible = _dynamicOptionItems.Count > 0 || !isControlAvailable;
        }

        private bool IsChargeRangePartialSlot(string regionId)
        {
            if (string.IsNullOrEmpty(regionId)) return false;
            if (!regionId.StartsWith("stop-", StringComparison.Ordinal) && !regionId.StartsWith("start-", StringComparison.Ordinal)) return false;
            return SafeProviderStyle() == LimitControlStyle.ChargeRange;
        }

        private LimitControlStyle SafeProviderStyle()
        {
            try { return _coordinator.Provider != null ? _coordinator.Provider.ControlStyle : LimitControlStyle.OptionPills; }
            catch { return LimitControlStyle.OptionPills; }
        }

        private bool ComputeTrayOptionChecked(LimitOption opt, ChargeSnapshot snapshot, bool sessionActive)
        {
            if (opt == null || sessionActive || snapshot == null || snapshot.CurrentTarget == null || opt.Target == null) return false;
            if (IsChargeRangePartialSlot(opt.RegionId))
            {
                if (opt.RegionId.StartsWith("stop-", StringComparison.Ordinal))
                {
                    return string.Equals(snapshot.CurrentTarget.Kind, "range", StringComparison.Ordinal)
                        && opt.Target.StopPercent.HasValue
                        && snapshot.CurrentTarget.StopPercent == opt.Target.StopPercent;
                }
                return string.Equals(snapshot.CurrentTarget.Kind, "range", StringComparison.Ordinal)
                    && opt.Target.StartPercent.HasValue
                    && snapshot.CurrentTarget.StartPercent == opt.Target.StartPercent;
            }
            return opt.Target.Equals(snapshot.CurrentTarget);
        }

        private static string ResolveOptionTitle(LimitOption opt)
        {
            if (opt == null) return string.Empty;
            if (!string.IsNullOrEmpty(opt.Title)) return opt.Title;
            if (!string.IsNullOrEmpty(opt.Id)) return opt.Id;
            return opt.RegionId ?? string.Empty;
        }

        private static bool SequenceEquals(List<string> a, List<string> b)
        {
            if (a.Count != b.Count) return false;
            for (var i = 0; i < a.Count; i++)
            {
                if (!string.Equals(a[i], b[i], StringComparison.Ordinal)) return false;
            }
            return true;
        }

        private IReadOnlyList<LimitOption> SafeGetLimitOptions()
        {
            try
            {
                var list = _coordinator.Provider != null ? _coordinator.Provider.GetLimitOptions() : null;
                return list ?? new List<LimitOption>();
            }
            catch
            {
                return new List<LimitOption>();
            }
        }

        private ProtectionTarget SafeGetFullChargeTarget()
        {
            try { return _coordinator.Provider != null ? _coordinator.Provider.GetFullChargeTarget() : null; }
            catch { return null; }
        }

        private bool SafeProviderBool(Func<IChargeControlProvider, bool> selector, bool fallback)
        {
            try { return _coordinator.Provider != null ? selector(_coordinator.Provider) : fallback; }
            catch { return fallback; }
        }

        private static bool IsCurrentProcessAdmin()
        {
            try
            {
                using (var identity = WindowsIdentity.GetCurrent())
                {
                    if (identity == null) return false;
                    return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch
            {
                return false;
            }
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
            var target = snapshot != null ? snapshot.CurrentTarget : null;
            if (target != null)
            {
                if (string.Equals(target.Kind, "stop", StringComparison.OrdinalIgnoreCase))
                {
                    return target.StopPercent.HasValue && target.StopPercent.Value >= 100
                        ? Color.FromArgb(251, 191, 36)
                        : Color.FromArgb(52, 211, 153);
                }
                if (string.Equals(target.Kind, "range", StringComparison.OrdinalIgnoreCase))
                {
                    return Color.FromArgb(52, 211, 153);
                }
                if (string.Equals(target.Kind, "mode", StringComparison.OrdinalIgnoreCase) && !UiText.IsLenovoModeOptionId(target.OptionId))
                {
                    return TopUpGuard.Providers.Hp.HpChargeProvider.IsKnownFullChargeModeOption(target.OptionId)
                        ? Color.FromArgb(251, 191, 36)
                        : Color.FromArgb(52, 211, 153);
                }
            }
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
                if (_disposed) return;
                _notifyIcon.ShowBalloonTip(timeoutMs, title, message, icon);
            }
            catch
            {
            }
        }
    }
}
