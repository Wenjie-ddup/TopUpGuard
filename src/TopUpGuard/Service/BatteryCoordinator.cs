using System;
using System.Globalization;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using TopUpGuard.Battery;
using TopUpGuard.Diagnostics;
using TopUpGuard.Policy;

namespace TopUpGuard.Service
{
    public sealed class BatteryCoordinator
    {
        public static readonly TimeSpan AutoFailureCooldown = TimeSpan.FromMinutes(2);

        private readonly IBatteryModeController _controller;
        private readonly StateStore _store;
        private readonly AppLogger _logger;
        private readonly Func<DateTimeOffset> _clock;
        private readonly TimeSpan _verifyTimeout;
        private readonly object _gate = new object();

        private PolicyState _state;
        private BatterySnapshot _lastSnapshot = new BatterySnapshot();
        private PolicyDecision _lastDecision = new PolicyDecision { Reason = "none" };
        private string _lastError;
        private string _statusNotice = "就绪";
        private ChargeMode? _lastExpectedMode;
        private bool _initialized;
        private int _manualGeneration;
        private int _manualPending;
        private ChargeMode? _lastAutoFailureTarget;
        private DateTimeOffset? _lastAutoFailureUtc;
        private long _cooldownUntilTicks;
        private readonly object _localChainSync = new object();
        private Task _localChain = Task.FromResult(false);

        public BatteryCoordinator(IBatteryModeController controller, StateStore store, AppLogger logger, Func<DateTimeOffset> clock = null, TimeSpan? verifyTimeout = null)
        {
            if (controller == null) throw new ArgumentNullException(nameof(controller));
            if (store == null) throw new ArgumentNullException(nameof(store));

            _controller = controller;
            _store = store;
            _logger = logger;
            _clock = clock ?? (() => DateTimeOffset.UtcNow);
            _verifyTimeout = verifyTimeout ?? TimeSpan.FromMilliseconds(1500);
            _state = _store.Load();
        }

        public PolicyState State
        {
            get
            {
                var current = _state;
                return PolicyEngine.CloneState(current);
            }
        }

        public BatterySnapshot LastSnapshot
        {
            get { return _lastSnapshot; }
        }

        public PolicyDecision LastDecision
        {
            get { return _lastDecision; }
        }

        public string LastError
        {
            get { return _lastError; }
        }

        public string StatusNotice
        {
            get { return _statusNotice; }
        }

        public bool IsManualBusy
        {
            get { return Interlocked.CompareExchange(ref _manualPending, 0, 0) > 0; }
        }

        public bool IsInCooldown
        {
            get
            {
                var untilTicks = Interlocked.Read(ref _cooldownUntilTicks);
                return untilTicks != 0L && _clock().UtcTicks < untilTicks;
            }
        }

        public event EventHandler StateUpdated;
        public event Action<string, string> AutoRestored;

        public Task<BatterySnapshot> InitializeAsync()
        {
            return RunTickTaskAsync(useSingleFlight: false);
        }

        public Task<BatterySnapshot> TickAsync()
        {
            return RunTickTaskAsync(useSingleFlight: true);
        }

        public Task<BatterySnapshot> RequestManualModeAsync(ChargeMode mode)
        {
            if (!PolicyEngine.IsValidPersistentMode(mode))
            {
                throw new ArgumentOutOfRangeException(nameof(mode));
            }

            return RunManualAsync(
                (snap, candidate) => PolicyEngine.OnManualMode(candidate, mode, snap, _clock()),
                d => "已切换：" + ModeShort(mode));
        }

        public Task<BatterySnapshot> RequestStartTopUpAsync(TimeSpan duration, bool restoreOnFull, bool restoreOnUnplug)
        {
            if (duration <= TimeSpan.Zero || duration > PolicyEngine.MaxTopUpDuration)
            {
                throw new ArgumentOutOfRangeException(nameof(duration));
            }

            return RunManualAsync(
                (snap, candidate) => PolicyEngine.OnStartTopUp(candidate, duration, restoreOnFull, restoreOnUnplug, snap, _clock()),
                d => d.Reason == "topup-already-active" ? "临时充满已在进行中（未重复开启）" : "开始临时充满（" + FormatDurationChinese(duration) + "）");
        }

        public Task<BatterySnapshot> RequestCancelTopUpAsync()
        {
            return RunManualAsync(
                (snap, candidate) => PolicyEngine.OnCancelTopUp(candidate, snap, _clock()),
                d => "已取消临时充满，回到" + ModeShort(State.DefaultMode));
        }

        public Task<bool> UpdateTopUpSettingsAsync(int durationMinutes, bool restoreOnFull, bool restoreOnUnplug)
        {
            if (durationMinutes <= 0 || durationMinutes > 1440)
            {
                throw new ArgumentOutOfRangeException(nameof(durationMinutes));
            }

            return EnqueueLocalUpdate(() =>
            {
                bool ok;
                lock (_gate)
                {
                    var candidate = PolicyEngine.CloneState(_state);
                    var decision = PolicyEngine.OnUpdateTopUpSettings(candidate, durationMinutes, restoreOnFull, restoreOnUnplug, _clock());
                    if (!decision.StateChanged)
                    {
                        return false;
                    }

                    if (!TrySaveStateLocked(candidate))
                    {
                        ok = false;
                    }
                    else
                    {
                        _state = candidate;
                        _lastError = null;
                        _statusNotice = "已更新临时充满偏好";
                        ok = true;
                    }
                }

                RaiseStateUpdated();
                return ok;
            });
        }

        public Task<bool> UpdateThemeAsync(string themeName)
        {
            if (themeName != "dark" && themeName != "light")
            {
                throw new ArgumentOutOfRangeException(nameof(themeName));
            }

            return EnqueueLocalUpdate(() =>
            {
                bool ok;
                lock (_gate)
                {
                    var candidate = PolicyEngine.CloneState(_state);
                    PolicyEngine.OnUpdateTheme(candidate, themeName, _clock());
                    if (!TrySaveStateLocked(candidate))
                    {
                        ok = false;
                    }
                    else
                    {
                        _state = candidate;
                        _lastError = null;
                        ok = true;
                    }
                }

                RaiseStateUpdated();
                return ok;
            });
        }

        public Task<bool> UpdateRespectExternalModeAsync(bool enabled)
        {
            return EnqueueLocalUpdate(() =>
            {
                bool ok;
                lock (_gate)
                {
                    var candidate = PolicyEngine.CloneState(_state);
                    PolicyEngine.OnUpdateRespectExternalMode(candidate, enabled, _clock());
                    if (!TrySaveStateLocked(candidate))
                    {
                        ok = false;
                    }
                    else
                    {
                        _state = candidate;
                        _lastError = null;
                        _statusNotice = enabled ? "已允许外部修改覆盖默认档位" : "已开启默认档位守护（外部改档将自动恢复）";
                        ok = true;
                    }
                }

                RaiseStateUpdated();
                return ok;
            });
        }

        public void ReportLocalNotice(string notice)
        {
            ReportLocalNotice(notice, false);
        }

        public void ReportLocalNotice(string notice, bool isError)
        {
            if (string.IsNullOrWhiteSpace(notice)) return;
            if (isError)
            {
                _lastError = notice;
                _statusNotice = notice;
            }
            else
            {
                _lastError = null;
                _statusNotice = notice;
            }
            RaiseStateUpdated();
        }

        private Task<bool> EnqueueLocalUpdate(Func<bool> action)
        {
            if (action == null) throw new ArgumentNullException(nameof(action));
            lock (_localChainSync)
            {
                var next = _localChain.ContinueWith(
                    _ => action(),
                    CancellationToken.None,
                    TaskContinuationOptions.None,
                    TaskScheduler.Default);
                _localChain = next;
                return next;
            }
        }

        private Task<BatterySnapshot> RunTickTaskAsync(bool useSingleFlight)
        {
            return Task.Run(() =>
            {
                string arReason = null;
                string arNotice = null;
                var executed = false;

                if (useSingleFlight)
                {
                    if (Monitor.TryEnter(_gate))
                    {
                        try
                        {
                            executed = true;
                            ExecuteTickCoreLocked(out arReason, out arNotice);
                        }
                        catch (Exception ex)
                        {
                            HandleFailureLocked(ex);
                        }
                        finally
                        {
                            Monitor.Exit(_gate);
                        }
                    }
                }
                else
                {
                    lock (_gate)
                    {
                        executed = true;
                        try
                        {
                            ExecuteTickCoreLocked(out arReason, out arNotice);
                        }
                        catch (Exception ex)
                        {
                            HandleFailureLocked(ex);
                        }
                    }
                }

                if (executed)
                {
                    RaiseStateUpdated();
                    RaiseAutoRestored(arReason, arNotice);
                }

                return _lastSnapshot;
            });
        }

        private Task<BatterySnapshot> RunManualAsync(Func<BatterySnapshot, PolicyState, PolicyDecision> decisionFactory, Func<PolicyDecision, string> successNotice)
        {
            var generation = Interlocked.Increment(ref _manualGeneration);
            Interlocked.Increment(ref _manualPending);
            RaiseStateUpdated();

            return Task.Run(() =>
            {
                try
                {
                    lock (_gate)
                    {
                        if (generation != Thread.VolatileRead(ref _manualGeneration))
                        {
                            return _lastSnapshot;
                        }

                        try
                        {
                            _lastError = null;
                            ClearCooldownLocked();
                            var snap = _controller.ReadSnapshot();
                            var candidate = PolicyEngine.CloneState(_state);
                            var decision = decisionFactory(snap, candidate);
                            var committed = ApplyDecisionLocked(snap, decision, candidate, isAutomatic: false, hadActiveSession: _state.TemporarySession != null, autoRestoredNotice: out _, autoRestoredReason: out _);

                            if (decision.Reason == "mode-unknown")
                            {
                                _statusNotice = "当前充电模式暂时未知，未写入";
                            }
                            else if (committed && string.IsNullOrEmpty(_lastError))
                            {
                                _statusNotice = successNotice(decision);
                            }
                            else if (!committed)
                            {
                                _statusNotice = "操作未生效：" + (_lastError ?? "固件未确认");
                            }
                        }
                        catch (Exception ex)
                        {
                            HandleFailureLocked(ex);
                        }
                    }
                }
                finally
                {
                    Interlocked.Decrement(ref _manualPending);
                    RaiseStateUpdated();
                }

                return _lastSnapshot;
            });
        }

        private void ExecuteTickCoreLocked(out string autoRestoredReason, out string autoRestoredNotice)
        {
            autoRestoredReason = null;
            autoRestoredNotice = null;

            if (!_initialized)
            {
                var snap = _controller.ReadSnapshot();
                var hadSession = _state.TemporarySession != null;
                var candidate = PolicyEngine.CloneState(_state);
                var startupDecision = PolicyEngine.OnStartup(candidate, snap, _clock());
                if (snap.Mode != ChargeMode.Unknown)
                {
                    _initialized = true;
                }
                ApplyDecisionLocked(snap, startupDecision, candidate, isAutomatic: true, hadActiveSession: hadSession, autoRestoredNotice: out autoRestoredNotice, autoRestoredReason: out autoRestoredReason);
                return;
            }

            var tickSnap = _controller.ReadSnapshot();
            var hadSessionOnTick = _state.TemporarySession != null;
            var tickCandidate = PolicyEngine.CloneState(_state);
            var tickDecision = PolicyEngine.OnTick(tickCandidate, tickSnap, _lastExpectedMode, _clock());
            ApplyDecisionLocked(tickSnap, tickDecision, tickCandidate, isAutomatic: true, hadActiveSession: hadSessionOnTick, autoRestoredNotice: out autoRestoredNotice, autoRestoredReason: out autoRestoredReason);
        }

        private bool ApplyDecisionLocked(BatterySnapshot snap, PolicyDecision decision, PolicyState candidateState, bool isAutomatic, bool hadActiveSession, out string autoRestoredNotice, out string autoRestoredReason)
        {
            autoRestoredNotice = null;
            autoRestoredReason = null;

            if (decision.Reason == "external-change")
            {
                _logger.Info("external-change: mode=" + snap.Mode + ", adopting external mode");
                ClearCooldownLocked();
                _lastError = null;
                _statusNotice = "已同步外部程序的模式修改";
                CommitCandidateLocked(candidateState, decision, snap);
                _lastExpectedMode = snap.Mode;
                return true;
            }

            if (decision.TargetMode.HasValue)
            {
                var target = decision.TargetMode.Value;

                if (snap.Mode == ChargeMode.Unknown)
                {
                    _lastError = "Current charge mode is Unknown; write blocked.";
                    _logger.Error("Blocked hardware write because current charge mode is Unknown", null);
                    _lastSnapshot = snap;
                    _lastDecision = new PolicyDecision { TargetMode = null, Reason = "mode-unknown", StateChanged = false };
                    if (isAutomatic)
                    {
                        _statusNotice = "操作未生效：当前充电模式暂时未知";
                    }
                    return false;
                }

                if (isAutomatic
                    && _lastAutoFailureTarget == target
                    && _lastAutoFailureUtc.HasValue
                    && (_clock() - _lastAutoFailureUtc.Value) < AutoFailureCooldown)
                {
                    _lastDecision = new PolicyDecision
                    {
                        TargetMode = null,
                        Reason = "cooldown-skip",
                        StateChanged = false
                    };
                    _lastSnapshot = snap;
                    return false;
                }

                try
                {
                    _controller.SetModeVerified(target, _verifyTimeout);
                    _lastError = null;
                    ClearCooldownLocked();
                    _lastSnapshot = _controller.ReadSnapshot();
                    _lastExpectedMode = target;
                    _logger.Info("Applied " + target + " (" + decision.Reason + ")");
                    CommitCandidateLocked(candidateState, decision, _lastSnapshot);

                    if (isAutomatic && hadActiveSession && IsAutoRestoreReason(decision.Reason))
                    {
                        autoRestoredReason = decision.Reason;
                        autoRestoredNotice = BuildAutoRestoreNotice(decision.Reason, candidateState.DefaultMode);
                        _statusNotice = autoRestoredNotice;
                    }
                    else if (decision.Reason == "protect-default-restore")
                    {
                        _statusNotice = "已恢复" + ModeShort(candidateState.DefaultMode) + "（已纠正外部档位变更）";
                    }
                    return true;
                }
                catch (Exception ex)
                {
                    _lastError = Unwrap(ex).Message;
                    _logger.Error("Failed to apply " + target + " (" + decision.Reason + ")", ex);
                    if (isAutomatic)
                    {
                        _lastAutoFailureTarget = target;
                        _lastAutoFailureUtc = _clock();
                        Interlocked.Exchange(ref _cooldownUntilTicks, _lastAutoFailureUtc.Value.Add(AutoFailureCooldown).UtcTicks);
                    }

                    try
                    {
                        _lastSnapshot = _controller.ReadSnapshot();
                    }
                    catch
                    {
                    }
                    if (_lastSnapshot.Mode != ChargeMode.Unknown)
                    {
                        _lastExpectedMode = _lastSnapshot.Mode;
                    }
                    _lastDecision = new PolicyDecision
                    {
                        TargetMode = null,
                        Reason = decision.Reason,
                        StateChanged = false
                    };
                    if (isAutomatic)
                    {
                        _statusNotice = "操作未生效：" + _lastError;
                    }
                    return false;
                }
            }

            CommitCandidateLocked(candidateState, decision, snap);
            if (_lastExpectedMode == null && snap.Mode != ChargeMode.Unknown)
            {
                _lastExpectedMode = snap.Mode;
            }

            if (isAutomatic && hadActiveSession && IsAutoRestoreReason(decision.Reason))
            {
                autoRestoredReason = decision.Reason;
                autoRestoredNotice = BuildAutoRestoreNotice(decision.Reason, candidateState.DefaultMode);
                _statusNotice = autoRestoredNotice;
            }
            else if (decision.Reason == "adopt-current")
            {
                _statusNotice = "已采用当前充电模式";
            }

            return true;
        }

        private void ClearCooldownLocked()
        {
            _lastAutoFailureUtc = null;
            _lastAutoFailureTarget = null;
            Interlocked.Exchange(ref _cooldownUntilTicks, 0L);
        }

        private static bool IsAutoRestoreReason(string reason)
        {
            return reason == "topup-full" || reason == "topup-unplug" || reason == "topup-timeout" || reason == "startup-topup-expired";
        }

        private static string BuildAutoRestoreNotice(string reason, ChargeMode defaultMode)
        {
            var target = ModeShort(defaultMode);
            switch (reason)
            {
                case "topup-full": return "已自动恢复" + target + "：电量已达 ≥99%";
                case "topup-unplug": return "已自动恢复" + target + "：检测到拔掉电源";
                default: return "已自动恢复" + target + "：到达恢复时限";
            }
        }

        private static string FormatDurationChinese(TimeSpan duration)
        {
            if (duration.TotalMinutes < 120 || Math.Abs(duration.TotalHours - Math.Round(duration.TotalHours)) < 0.001)
            {
                var minutes = (int)Math.Round(duration.TotalMinutes);
                if (minutes % 60 == 0)
                {
                    return (minutes / 60).ToString(CultureInfo.InvariantCulture) + " 小时";
                }
            }
            return ((int)Math.Round(duration.TotalMinutes)).ToString(CultureInfo.InvariantCulture) + " 分钟";
        }

        private static string ModeShort(ChargeMode mode)
        {
            switch (mode)
            {
                case ChargeMode.Conservation: return "日常养护";
                case ChargeMode.Normal: return "满充模式";
                case ChargeMode.RapidCharge: return "智能快充";
                default: return "默认模式";
            }
        }

        private void CommitCandidateLocked(PolicyState candidateState, PolicyDecision decision, BatterySnapshot snapshot)
        {
            _state = candidateState;
            _lastSnapshot = snapshot;
            _lastDecision = decision;
            if (decision.StateChanged)
            {
                SaveStateSafeLocked();
            }
        }

        private void HandleFailureLocked(Exception ex)
        {
            _lastError = Unwrap(ex).Message;
            _statusNotice = "操作未生效：" + _lastError;
            _logger.Error("Coordinator operation failed", ex);
            try
            {
                _lastSnapshot = _controller.ReadSnapshot();
            }
            catch
            {
            }
        }

        private bool SaveStateSafeLocked()
        {
            return TrySaveStateLocked(_state);
        }

        private bool TrySaveStateLocked(PolicyState stateToSave)
        {
            try
            {
                _store.Save(stateToSave);
                _lastError = null;
                return true;
            }
            catch (Exception ex)
            {
                _lastError = ex.Message;
                _statusNotice = "保存配置失败：" + ex.Message;
                _logger.Error("Failed to save state.json", ex);
                return false;
            }
        }

        private void RaiseStateUpdated()
        {
            try
            {
                StateUpdated?.Invoke(this, EventArgs.Empty);
            }
            catch
            {
            }
        }

        private void RaiseAutoRestored(string reason, string notice)
        {
            if (string.IsNullOrEmpty(reason)) return;
            try
            {
                AutoRestored?.Invoke(reason, notice);
            }
            catch
            {
            }
        }

        private static Exception Unwrap(Exception ex)
        {
            while ((ex is TargetInvocationException || ex is AggregateException) && ex.InnerException != null)
            {
                ex = ex.InnerException;
            }
            return ex;
        }
    }
}
