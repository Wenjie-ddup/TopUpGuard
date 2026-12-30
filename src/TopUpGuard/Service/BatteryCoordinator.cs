using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using TopUpGuard.Battery;
using TopUpGuard.Control;
using TopUpGuard.Diagnostics;
using TopUpGuard.Localization;
using TopUpGuard.Policy;

namespace TopUpGuard.Service
{
    public sealed class BatteryCoordinator
    {
        public static readonly TimeSpan AutoFailureCooldown = TimeSpan.FromMinutes(2);

        private readonly IChargeControlProvider _provider;
        private readonly StateStore _store;
        private readonly AppLogger _logger;
        private readonly ILocalizer _localizer;
        private readonly Func<DateTimeOffset> _clock;
        private readonly TimeSpan _verifyTimeout;
        private readonly Func<bool> _isAdminProcess;
        private readonly object _gate = new object();

        private PolicyState _state;
        private ChargeSnapshot _lastSnapshot = new ChargeSnapshot();
        private PolicyDecision _lastDecision = new PolicyDecision { Reason = "none" };
        private string _lastError;
        private string _statusNotice;
        private ProtectionTarget _lastExpectedTarget;
        private bool _initialized;
        private int _manualGeneration;
        private int _manualPending;
        private ProtectionTarget _lastAutoFailureTarget;
        private DateTimeOffset? _lastAutoFailureUtc;
        private long _cooldownUntilTicks;
        private readonly object _localChainSync = new object();
        private Task _localChain = Task.FromResult(false);

        public BatteryCoordinator(
            IChargeControlProvider provider,
            StateStore store,
            AppLogger logger,
            ILocalizer localizer = null,
            Func<DateTimeOffset> clock = null,
            TimeSpan? verifyTimeout = null,
            Func<bool> isAdminProcess = null)
        {
            if (provider == null) throw new ArgumentNullException(nameof(provider));
            if (store == null) throw new ArgumentNullException(nameof(store));

            _provider = provider;
            _store = store;
            _logger = logger;
            _localizer = localizer ?? new Localizer("zh-CN");
            _clock = clock ?? (() => DateTimeOffset.UtcNow);
            _verifyTimeout = verifyTimeout ?? TimeSpan.FromMilliseconds(1500);
            _isAdminProcess = isAdminProcess ?? DefaultIsAdminProcess;
            _state = _store.Load();
            _statusNotice = _localizer.T("StatusReady");
        }

        public IChargeControlProvider Provider
        {
            get { return _provider; }
        }

        public ILocalizer Localizer
        {
            get { return _localizer; }
        }

        public string StoreFilePath
        {
            get { return _store.FilePath; }
        }

        public PolicyState State
        {
            get
            {
                var current = _state;
                return PolicyEngine.CloneState(current);
            }
        }

        public ChargeSnapshot LastSnapshot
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
            get { return IsInCooldownWindowLocked(); }
        }

        public event EventHandler StateUpdated;
        public event Action<string, string> AutoRestored;

        public Task<ChargeSnapshot> InitializeAsync()
        {
            return RunTickTaskAsync(useSingleFlight: false);
        }

        public Task<ChargeSnapshot> TickAsync()
        {
            return RunTickTaskAsync(useSingleFlight: true);
        }

        public Task<ChargeSnapshot> RequestApplyTargetAsync(ProtectionTarget target)
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            var requested = target.Clone();
            return RunManualAsync(
                (snap, candidate) => PolicyEngine.OnSetProtection(candidate, requested, snap, _provider, _clock()));
        }

        public Task<ChargeSnapshot> RequestStartTopUpAsync(TimeSpan duration, bool restoreOnFull, bool restoreOnUnplug)
        {
            if (duration <= TimeSpan.Zero || duration > PolicyEngine.MaxTopUpDuration)
            {
                throw new ArgumentOutOfRangeException(nameof(duration));
            }

            return RunManualAsync(
                (snap, candidate) => PolicyEngine.OnStartTopUp(candidate, duration, restoreOnFull, restoreOnUnplug, snap, _provider, _clock()));
        }

        public Task<ChargeSnapshot> RequestCancelTopUpAsync()
        {
            return RunManualAsync(
                (snap, candidate) => PolicyEngine.OnCancelTopUp(candidate, snap, _provider, _clock()));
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

                    ok = TrySaveStateLocked(candidate);
                    if (ok)
                    {
                        _state = candidate;
                        _lastError = null;
                        _statusNotice = _localizer.T("StatusTopUpSettingsUpdated");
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
                    ok = TrySaveStateLocked(candidate);
                    if (ok)
                    {
                        _state = candidate;
                        _lastError = null;
                        _statusNotice = _localizer.T("StatusThemeUpdated");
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
                    ok = TrySaveStateLocked(candidate);
                    if (ok)
                    {
                        _state = candidate;
                        _lastError = null;
                        _statusNotice = _localizer.T(enabled ? "StatusRespectExternalEnabled" : "StatusRespectExternalDisabled");
                    }
                }

                RaiseStateUpdated();
                return ok;
            });
        }

        public Task<bool> UpdateLanguageAsync(string pref)
        {
            if (pref != "auto" && pref != "zh-CN" && pref != "en-US")
            {
                throw new ArgumentException("Unsupported language preference.", nameof(pref));
            }

            return EnqueueLocalUpdate(() =>
            {
                bool ok;
                lock (_gate)
                {
                    var candidate = PolicyEngine.CloneState(_state);
                    PolicyEngine.OnUpdateLanguage(candidate, pref, _clock());
                    ok = TrySaveStateLocked(candidate);
                    if (ok)
                    {
                        _state = candidate;
                        _localizer.ApplyPreference(pref);
                        _lastError = null;
                        _statusNotice = _localizer.T("StatusLanguageUpdated");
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

        private Task<ChargeSnapshot> RunTickTaskAsync(bool useSingleFlight)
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

        private Task<ChargeSnapshot> RunManualAsync(Func<ChargeSnapshot, PolicyState, PolicyDecision> decisionFactory)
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
                            var snap = _provider.ReadSnapshot();
                            var candidate = PolicyEngine.CloneState(_state);
                            var decision = decisionFactory(snap, candidate);
                            ApplyDecisionLocked(snap, decision, candidate, isAutomatic: false, hadActiveSession: _state.TemporarySession != null, autoRestoredNotice: out _, autoRestoredReason: out _);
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
                var snap = _provider.ReadSnapshot();
                var hadSession = _state.TemporarySession != null;
                var candidate = PolicyEngine.CloneState(_state);
                var startupDecision = PolicyEngine.OnStartup(candidate, snap, _provider, _clock());
                if (!snap.BlockWritesForUnknownState)
                {
                    _initialized = true;
                }
                ApplyDecisionLocked(snap, startupDecision, candidate, isAutomatic: true, hadActiveSession: hadSession, autoRestoredNotice: out autoRestoredNotice, autoRestoredReason: out autoRestoredReason);
                return;
            }

            var tickSnap = _provider.ReadSnapshot();
            var hadSessionOnTick = _state.TemporarySession != null;
            var tickCandidate = PolicyEngine.CloneState(_state);
            var tickDecision = PolicyEngine.OnTick(tickCandidate, tickSnap, _lastExpectedTarget, _provider, _clock());
            ApplyDecisionLocked(tickSnap, tickDecision, tickCandidate, isAutomatic: true, hadActiveSession: hadSessionOnTick, autoRestoredNotice: out autoRestoredNotice, autoRestoredReason: out autoRestoredReason);
        }

        private bool ApplyDecisionLocked(ChargeSnapshot snap, PolicyDecision decision, PolicyState candidateState, bool isAutomatic, bool hadActiveSession, out string autoRestoredNotice, out string autoRestoredReason)
        {
            autoRestoredNotice = null;
            autoRestoredReason = null;

            if (decision.Reason == "external-change")
            {
                _logger.Info("external-change: mode=" + TargetLogText(snap.CurrentTarget) + ", adopting external target");
                ClearCooldownLocked();
                _lastError = null;
                _statusNotice = _localizer.T("StatusExternalAdopted");
                var committedExternal = CommitCandidateLocked(candidateState, decision, snap);
                _lastExpectedTarget = snap.CurrentTarget != null ? snap.CurrentTarget.Clone() : candidateState.DefaultProtection?.Clone();
                return committedExternal;
            }

            if (decision.Target != null)
            {
                var target = decision.Target;

                if (!_provider.IsControlAvailable || snap.BlockWritesForUnknownState)
                {
                    _logger.Info("Blocked hardware write: controlAvailable=" + _provider.IsControlAvailable + ", blockUnknown=" + snap.BlockWritesForUnknownState);
                    _lastSnapshot = snap;
                    var blockedReason = !_provider.IsControlAvailable ? "read-only" : "mode-unknown";
                    _lastDecision = new PolicyDecision { Target = null, Reason = blockedReason, StateChanged = false };
                    _statusNotice = _localizer.T(!_provider.IsControlAvailable ? "StatusReadOnlyUnavailable" : "StatusModeUnknownNoWrite");
                    return false;
                }

                if (isAutomatic
                    && IsInCooldownWindowLocked()
                    && (_lastAutoFailureTarget == null || _lastAutoFailureTarget.Equals(target)))
                {
                    _lastDecision = new PolicyDecision
                    {
                        Target = null,
                        Reason = "cooldown-skip",
                        StateChanged = false
                    };
                    _lastSnapshot = snap;
                    return false;
                }

                ApplyResult result;
                try
                {
                    result = _provider.ApplyTarget(target, _verifyTimeout) ?? new ApplyResult();
                }
                catch (Exception ex)
                {
                    var failure = Unwrap(ex);
                    _lastError = failure.Message;
                    _logger.Error("Failed to apply target (" + decision.Reason + ")", failure);

                    if (failure is RequiresElevationException)
                    {
                        _statusNotice = _localizer.T(IsAdminProcessSafe() ? "ErrorAlreadyAdminWriteRejected" : "ErrorRequiresElevation");
                        RecordCooldownLocked(null);
                    }
                    else
                    {
                        _statusNotice = _localizer.F("StatusOperationFailedFormat", _lastError);
                        if (isAutomatic)
                        {
                            RecordCooldownLocked(target.Clone());
                        }
                    }

                    var afterFail = TryReadSnapshotOrNull();
                    if (afterFail != null)
                    {
                        _lastSnapshot = afterFail;
                    }
                    if (_lastSnapshot != null && _lastSnapshot.CurrentTarget != null)
                    {
                        _lastExpectedTarget = _lastSnapshot.CurrentTarget.Clone();
                    }

                    _lastDecision = new PolicyDecision
                    {
                        Target = null,
                        Reason = decision.Reason,
                        StateChanged = false
                    };
                    return false;
                }

                _lastError = null;
                ClearCooldownLocked();
                var afterSnap = TryReadSnapshotOrNull();
                ChargeSnapshot effectiveSnap;
                if (afterSnap != null)
                {
                    effectiveSnap = afterSnap;
                }
                else
                {
                    effectiveSnap = CloneSnapshot(snap);
                    effectiveSnap.CurrentTarget = target.Clone();
                }

                if (result.Status == ApplyStatus.PendingReboot)
                {
                    effectiveSnap.CurrentTarget = target.Clone();
                    effectiveSnap.IsPendingReboot = true;
                }
                else if (afterSnap == null)
                {
                    effectiveSnap.CurrentTarget = target.Clone();
                }

                _lastExpectedTarget = target.Clone();
                _logger.Info("Applied " + TargetLogText(target) + " (" + decision.Reason + ", status=" + result.Status + ")");

                if (!CommitCandidateLocked(candidateState, decision, effectiveSnap))
                {
                    return false;
                }

                if (result.Status == ApplyStatus.PendingReboot)
                {
                    _statusNotice = _localizer.T("StatusPendingRebootApplied");
                    return true;
                }

                if (isAutomatic && hadActiveSession && IsAutoRestoreReason(decision.Reason))
                {
                    autoRestoredReason = decision.Reason;
                    autoRestoredNotice = BuildLocalizedAutoRestoreNotice(decision.Reason, candidateState.DefaultProtection);
                    _statusNotice = autoRestoredNotice;
                }
                else if (decision.Reason == "protect-default-restore")
                {
                    _statusNotice = _localizer.T("StatusProtectDefaultRestored");
                }
                else if (decision.Reason == "manual")
                {
                    _statusNotice = _localizer.F("StatusAppliedWithDesc", DescribeTarget(target));
                }
                else if (decision.Reason == "manual-already")
                {
                    _statusNotice = _localizer.T("StatusAppliedTarget");
                }
                else if (decision.Reason == "topup-start")
                {
                    var duration = candidateState.TemporarySession != null
                        ? candidateState.TemporarySession.DeadlineUtc - candidateState.TemporarySession.StartedUtc
                        : PolicyEngine.DefaultTopUpDuration;
                    _statusNotice = _localizer.F("StatusTopUpStartedFormat", FormatDurationText(duration));
                }
                else if (decision.Reason == "topup-resume")
                {
                    _statusNotice = _localizer.T("ReasonTopUpResume");
                }
                else
                {
                    _statusNotice = _localizer.F("StatusAppliedWithDesc", DescribeTarget(target));
                }

                if (result.IsReadbackCacheOnly)
                {
                    _statusNotice += _localizer.T("CacheReadbackSuffix");
                }

                return true;
            }

            if (!CommitCandidateLocked(candidateState, decision, snap))
            {
                return false;
            }

            if (snap.CurrentTarget != null)
            {
                _lastExpectedTarget = snap.CurrentTarget.Clone();
            }
            else if (_lastExpectedTarget == null && candidateState.DefaultProtection != null)
            {
                _lastExpectedTarget = candidateState.DefaultProtection.Clone();
            }

            if (isAutomatic && hadActiveSession && IsAutoRestoreReason(decision.Reason))
            {
                autoRestoredReason = decision.Reason;
                autoRestoredNotice = BuildLocalizedAutoRestoreNotice(decision.Reason, candidateState.DefaultProtection);
                _statusNotice = autoRestoredNotice;
            }
            else if (decision.Reason == "adopt-current")
            {
                _statusNotice = _localizer.T("AdoptCurrent");
            }
            else if (decision.Reason == "manual-already")
            {
                _statusNotice = _localizer.T("StatusAppliedTarget");
            }
            else if (decision.Reason == "topup-start-already" || decision.Reason == "topup-already-active")
            {
                _statusNotice = _localizer.T("StatusTopUpAlreadyActive");
            }
            else if (decision.Reason == "topup-cancel")
            {
                _statusNotice = _localizer.F("StatusTopUpCancelledFormat", DescribeTarget(candidateState.DefaultProtection));
            }
            else if (decision.Reason == "topup-unsupported")
            {
                _statusNotice = _localizer.T("TopUpUnsupportedHint");
            }
            else if (decision.Reason == "mode-unknown")
            {
                _statusNotice = _localizer.T("StatusModeUnknownNoWrite");
            }
            else if (decision.Reason == "read-only")
            {
                _statusNotice = _localizer.T("StatusReadOnlyUnavailable");
            }

            return true;
        }

        private static bool IsAutoRestoreReason(string reason)
        {
            return reason == "topup-full" || reason == "topup-unplug" || reason == "topup-timeout" || reason == "startup-topup-expired" || reason == "topup-restore-unsupported";
        }

        private string BuildLocalizedAutoRestoreNotice(string reason, ProtectionTarget defaultProtection)
        {
            string key;
            switch (reason)
            {
                case "topup-full": key = "AutoRestoreFull"; break;
                case "topup-unplug": key = "AutoRestoreUnplug"; break;
                default: key = "AutoRestoreTimeout"; break;
            }
            return _localizer.F(key, DescribeTarget(defaultProtection));
        }

        private string DescribeTarget(ProtectionTarget target)
        {
            if (target == null)
            {
                return string.Empty;
            }

            IReadOnlyList<LimitOption> options = null;
            try
            {
                options = _provider.GetLimitOptions();
            }
            catch
            {
            }

            if (options != null)
            {
                foreach (var option in options)
                {
                    if (option != null && option.Target != null && option.Target.Equals(target))
                    {
                        if (!string.IsNullOrEmpty(option.Title)) return option.Title;
                        if (!string.IsNullOrEmpty(option.Id)) return option.Id;
                    }
                }
            }

            if (target.Kind == "mode")
            {
                if (string.Equals(target.OptionId, "Storage", StringComparison.OrdinalIgnoreCase))
                {
                    return _localizer.T("ModeStorageTitle");
                }
                if (string.Equals(target.OptionId, "Normal", StringComparison.OrdinalIgnoreCase))
                {
                    return _localizer.T("ModeNormalTitle");
                }
                if (string.Equals(target.OptionId, "Quick", StringComparison.OrdinalIgnoreCase))
                {
                    return _localizer.T("ModeQuickTitle");
                }
                return target.OptionId ?? string.Empty;
            }

            if (target.Kind == "stop" && target.StopPercent.HasValue)
            {
                return target.StopPercent.Value.ToString(CultureInfo.InvariantCulture) + "%";
            }

            if (target.Kind == "range" && target.StartPercent.HasValue && target.StopPercent.HasValue)
            {
                return target.StartPercent.Value.ToString(CultureInfo.InvariantCulture) + "–" + target.StopPercent.Value.ToString(CultureInfo.InvariantCulture) + "%";
            }

            return target.OptionId ?? target.Kind ?? string.Empty;
        }

        private string FormatDurationText(TimeSpan duration)
        {
            var totalMinutes = (int)Math.Round(duration.TotalMinutes);
            if (totalMinutes >= 60 && totalMinutes % 60 == 0)
            {
                return _localizer.F("TopUpHoursFormat", totalMinutes / 60);
            }
            return _localizer.F("TopUpMinutesFormat", totalMinutes);
        }

        private bool IsInCooldownWindowLocked()
        {
            var untilTicks = Interlocked.Read(ref _cooldownUntilTicks);
            return untilTicks != 0L && _clock().UtcTicks < untilTicks;
        }

        private void RecordCooldownLocked(ProtectionTarget failureTarget)
        {
            _lastAutoFailureTarget = failureTarget;
            _lastAutoFailureUtc = _clock();
            Interlocked.Exchange(ref _cooldownUntilTicks, _lastAutoFailureUtc.Value.Add(AutoFailureCooldown).UtcTicks);
        }

        private void ClearCooldownLocked()
        {
            _lastAutoFailureUtc = null;
            _lastAutoFailureTarget = null;
            Interlocked.Exchange(ref _cooldownUntilTicks, 0L);
        }

        private bool CommitCandidateLocked(PolicyState candidateState, PolicyDecision decision, ChargeSnapshot snapshot)
        {
            _lastSnapshot = snapshot;
            _lastDecision = decision;
            if (decision.StateChanged)
            {
                if (!TrySaveStateLocked(candidateState))
                {
                    return false;
                }
            }

            _state = candidateState;
            return true;
        }

        private void HandleFailureLocked(Exception ex)
        {
            _lastError = Unwrap(ex).Message;
            _statusNotice = _localizer.F("StatusOperationFailedFormat", _lastError);
            _logger.Error("Coordinator operation failed", ex);
            _lastDecision = new PolicyDecision
            {
                Target = null,
                Reason = _lastDecision != null && _lastDecision.Reason != null ? _lastDecision.Reason : "error",
                StateChanged = false
            };

            var snap = TryReadSnapshotOrNull();
            if (snap != null)
            {
                _lastSnapshot = snap;
            }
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
                _statusNotice = _localizer.F("StatusSaveFailedFormat", ex.Message);
                _logger.Error("Failed to save state.json", ex);
                return false;
            }
        }

        private ChargeSnapshot TryReadSnapshotOrNull()
        {
            try
            {
                return _provider.ReadSnapshot();
            }
            catch
            {
                return null;
            }
        }

        private bool IsAdminProcessSafe()
        {
            try
            {
                return _isAdminProcess();
            }
            catch
            {
                return false;
            }
        }

        private static bool DefaultIsAdminProcess()
        {
            try
            {
                using (var identity = WindowsIdentity.GetCurrent())
                {
                    if (identity == null) return false;
                    var principal = new WindowsPrincipal(identity);
                    return principal.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch
            {
                return false;
            }
        }

        private static string TargetLogText(ProtectionTarget target)
        {
            if (target == null) return "null";
            return target.Kind + ":" + (target.OptionId ?? target.StopPercent.ToString());
        }

        private static ChargeSnapshot CloneSnapshot(ChargeSnapshot source)
        {
            if (source == null) return new ChargeSnapshot();
            return new ChargeSnapshot
            {
                CurrentTarget = source.CurrentTarget?.Clone(),
                ReadbackReliability = source.ReadbackReliability,
                BlockWritesForUnknownState = source.BlockWritesForUnknownState,
                IsPendingReboot = source.IsPendingReboot,
                ActiveOptionId = source.ActiveOptionId,
                Percent = source.Percent,
                IsAcOnline = source.IsAcOnline,
                IsChargingNow = source.IsChargingNow,
                CycleCount = source.CycleCount,
                TemperatureC = source.TemperatureC,
                VoltageMv = source.VoltageMv,
                DesignCapacityMWh = source.DesignCapacityMWh,
                FullChargeCapacityMWh = source.FullChargeCapacityMWh,
                PowerWatts = source.PowerWatts
            };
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
