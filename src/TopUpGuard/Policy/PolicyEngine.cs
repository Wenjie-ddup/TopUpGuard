using System;
using TopUpGuard.Battery;

namespace TopUpGuard.Policy
{
    public static class PolicyEngine
    {
        public const int FullThresholdPercent = 99;
        public static readonly TimeSpan DefaultTopUpDuration = TimeSpan.FromHours(2);
        public static readonly TimeSpan MaxTopUpDuration = TimeSpan.FromHours(24);

        public static PolicyState CloneState(PolicyState state)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            var clone = new PolicyState
            {
                Version = state.Version,
                HasUserPreference = state.HasUserPreference,
                DefaultMode = state.DefaultMode,
                UpdatedAtUtc = state.UpdatedAtUtc,
                ThemeName = state.ThemeName,
                TopUpDurationMinutes = state.TopUpDurationMinutes,
                DefaultRestoreOnFull = state.DefaultRestoreOnFull,
                DefaultRestoreOnUnplug = state.DefaultRestoreOnUnplug,
                RespectExternalModeChange = state.RespectExternalModeChange
            };
            var session = state.TemporarySession;
            if (session != null)
            {
                clone.TemporarySession = new TemporaryTopUpSession
                {
                    StartedUtc = session.StartedUtc,
                    DeadlineUtc = session.DeadlineUtc,
                    RestoreOnFull = session.RestoreOnFull,
                    RestoreOnUnplug = session.RestoreOnUnplug
                };
            }
            return clone;
        }

        public static bool IsValidPersistentMode(ChargeMode mode)
        {
            return mode == ChargeMode.Normal || mode == ChargeMode.Conservation || mode == ChargeMode.RapidCharge;
        }

        public static ChargeMode SanitizeDefaultMode(ChargeMode mode)
        {
            return IsValidPersistentMode(mode) ? mode : ChargeMode.Conservation;
        }

        public static PolicyDecision OnUpdateTopUpSettings(PolicyState state, int durationMinutes, bool restoreOnFull, bool restoreOnUnplug, DateTimeOffset nowUtc)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (durationMinutes <= 0 || durationMinutes > 1440) throw new ArgumentOutOfRangeException(nameof(durationMinutes));
            if (state.TemporarySession != null) return Finish(state, null, "settings-ignored-active-session", false, nowUtc);

            state.TopUpDurationMinutes = durationMinutes;
            state.DefaultRestoreOnFull = restoreOnFull;
            state.DefaultRestoreOnUnplug = restoreOnUnplug;
            return Finish(state, null, "settings-updated", true, nowUtc);
        }

        public static PolicyDecision OnUpdateTheme(PolicyState state, string themeName, DateTimeOffset nowUtc)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (themeName != "dark" && themeName != "light") throw new ArgumentOutOfRangeException(nameof(themeName));

            state.ThemeName = themeName;
            return Finish(state, null, "theme-updated", true, nowUtc);
        }

        public static PolicyDecision OnUpdateRespectExternalMode(PolicyState state, bool enabled, DateTimeOffset nowUtc)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            state.RespectExternalModeChange = enabled;
            return Finish(state, null, "respect-external-updated", true, nowUtc);
        }

        public static PolicyDecision OnManualMode(PolicyState state, ChargeMode mode, BatterySnapshot snapshot, DateTimeOffset nowUtc)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            if (!IsValidPersistentMode(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
            if (snapshot.Mode == ChargeMode.Unknown) return Finish(state, null, "mode-unknown", false, nowUtc);

            state.TemporarySession = null;
            state.DefaultMode = mode;
            state.HasUserPreference = true;
            var target = snapshot.Mode == mode ? (ChargeMode?)null : mode;
            return Finish(state, target, target.HasValue ? "manual" : "manual-already", true, nowUtc);
        }

        public static PolicyDecision OnStartTopUp(PolicyState state, TimeSpan duration, bool restoreOnFull, bool restoreOnUnplug, BatterySnapshot snapshot, DateTimeOffset nowUtc)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            if (duration <= TimeSpan.Zero || duration > MaxTopUpDuration) throw new ArgumentOutOfRangeException(nameof(duration));
            if (state.TemporarySession != null) return Finish(state, null, "topup-already-active", false, nowUtc);
            if (snapshot.Mode == ChargeMode.Unknown) return Finish(state, null, "mode-unknown", false, nowUtc);

            state.TemporarySession = new TemporaryTopUpSession
            {
                StartedUtc = nowUtc,
                DeadlineUtc = nowUtc.Add(duration),
                RestoreOnFull = restoreOnFull,
                RestoreOnUnplug = restoreOnUnplug
            };

            var already = snapshot.Mode == ChargeMode.Normal;
            return Finish(state, already ? (ChargeMode?)null : ChargeMode.Normal, already ? "topup-start-already" : "topup-start", true, nowUtc);
        }

        public static PolicyDecision OnCancelTopUp(PolicyState state, BatterySnapshot snapshot, DateTimeOffset nowUtc)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            if (snapshot.Mode == ChargeMode.Unknown) return Finish(state, null, "mode-unknown", false, nowUtc);

            var defaultMode = SanitizeDefaultMode(state.DefaultMode);
            state.DefaultMode = defaultMode;
            state.TemporarySession = null;
            var target = snapshot.Mode == defaultMode ? (ChargeMode?)null : defaultMode;
            return Finish(state, target, "topup-cancel", true, nowUtc);
        }

        public static PolicyDecision OnStartup(PolicyState state, BatterySnapshot snapshot, DateTimeOffset nowUtc)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));

            if (snapshot.Mode == ChargeMode.Unknown)
            {
                return Finish(state, null, "mode-unknown", false, nowUtc);
            }

            if (!state.HasUserPreference)
            {
                state.DefaultMode = IsValidPersistentMode(snapshot.Mode) ? snapshot.Mode : ChargeMode.Conservation;
                state.HasUserPreference = true;
                state.TemporarySession = null;
                return Finish(state, null, "adopt-current", true, nowUtc);
            }

            var sanitizedDefault = SanitizeDefaultMode(state.DefaultMode);
            var sanitizedChanged = sanitizedDefault != state.DefaultMode;
            state.DefaultMode = sanitizedDefault;

            var session = state.TemporarySession;
            if (session != null)
            {
                if (IsExpired(session, nowUtc))
                {
                    state.TemporarySession = null;
                    var restoreTarget = snapshot.Mode == state.DefaultMode ? (ChargeMode?)null : state.DefaultMode;
                    return Finish(state, restoreTarget, "startup-topup-expired", true, nowUtc);
                }

                var resumeTarget = snapshot.Mode == ChargeMode.Normal ? (ChargeMode?)null : ChargeMode.Normal;
                return Finish(state, resumeTarget, resumeTarget.HasValue ? "topup-resume" : "topup-active", sanitizedChanged, nowUtc);
            }

            var startupTarget = snapshot.Mode == state.DefaultMode ? (ChargeMode?)null : state.DefaultMode;
            return Finish(state, startupTarget, startupTarget.HasValue ? "startup-reconcile" : "already-ok", sanitizedChanged, nowUtc);
        }

        public static PolicyDecision OnTick(PolicyState state, BatterySnapshot snapshot, ChargeMode? lastExpectedMode, DateTimeOffset nowUtc)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));

            if (snapshot.Mode == ChargeMode.Unknown)
            {
                return Finish(state, null, "mode-unknown", false, nowUtc);
            }

            if (!state.RespectExternalModeChange && state.HasUserPreference && state.TemporarySession == null)
            {
                var protectedDefault = SanitizeDefaultMode(state.DefaultMode);
                if (snapshot.Mode != protectedDefault)
                {
                    var defaultSanitized = state.DefaultMode != protectedDefault;
                    state.DefaultMode = protectedDefault;
                    return Finish(state, protectedDefault, "protect-default-restore", defaultSanitized, nowUtc);
                }
            }

            if (state.RespectExternalModeChange && lastExpectedMode.HasValue && snapshot.Mode != lastExpectedMode.Value)
            {
                state.TemporarySession = null;
                state.DefaultMode = snapshot.Mode;
                state.HasUserPreference = true;
                return Finish(state, null, "external-change", true, nowUtc);
            }

            var session = state.TemporarySession;
            if (session != null)
            {
                if (IsExpired(session, nowUtc))
                {
                    state.TemporarySession = null;
                    return RestoreDefaultDecision(state, snapshot, "topup-timeout", nowUtc);
                }

                if (session.RestoreOnUnplug && !snapshot.IsAcOnline)
                {
                    state.TemporarySession = null;
                    return RestoreDefaultDecision(state, snapshot, "topup-unplug", nowUtc);
                }

                if (session.RestoreOnFull && snapshot.Percent.HasValue && snapshot.Percent.Value >= FullThresholdPercent)
                {
                    state.TemporarySession = null;
                    return RestoreDefaultDecision(state, snapshot, "topup-full", nowUtc);
                }

                var keepTarget = snapshot.Mode == ChargeMode.Normal ? (ChargeMode?)null : ChargeMode.Normal;
                return Finish(state, keepTarget, keepTarget.HasValue ? "topup-keep" : "topup-active", false, nowUtc);
            }

            var cleanDefault = SanitizeDefaultMode(state.DefaultMode);
            var sanitizedChanged = cleanDefault != state.DefaultMode;
            state.DefaultMode = cleanDefault;
            var steadyTarget = snapshot.Mode == state.DefaultMode ? (ChargeMode?)null : state.DefaultMode;
            return Finish(state, steadyTarget, steadyTarget.HasValue ? "steady-reconcile" : "steady", sanitizedChanged, nowUtc);
        }

        private static PolicyDecision RestoreDefaultDecision(PolicyState state, BatterySnapshot snapshot, string reason, DateTimeOffset nowUtc)
        {
            state.DefaultMode = SanitizeDefaultMode(state.DefaultMode);
            var target = snapshot.Mode == state.DefaultMode ? (ChargeMode?)null : state.DefaultMode;
            return Finish(state, target, reason, true, nowUtc);
        }

        private static bool IsExpired(TemporaryTopUpSession session, DateTimeOffset nowUtc)
        {
            return session.DeadlineUtc == default(DateTimeOffset) || nowUtc >= session.DeadlineUtc;
        }

        private static PolicyDecision Finish(PolicyState state, ChargeMode? target, string reason, bool changed, DateTimeOffset nowUtc)
        {
            if (changed)
            {
                state.UpdatedAtUtc = nowUtc;
            }

            return new PolicyDecision
            {
                TargetMode = target,
                Reason = reason,
                StateChanged = changed
            };
        }
    }
}
