using System;
using TopUpGuard.Battery;
using TopUpGuard.Control;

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
                DefaultProtection = state.DefaultProtection?.Clone(),
                LanguagePreference = state.LanguagePreference,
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
                    RestoreOnUnplug = session.RestoreOnUnplug,
                    RestoreTargetSnapshot = session.RestoreTargetSnapshot?.Clone()
                };
            }

            SyncLegacyDefaultMode(clone, clone.DefaultProtection);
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

        public static ProtectionTarget ResolveRestoreTarget(TemporaryTopUpSession session, PolicyState state, IChargeControlProvider provider)
        {
            if (provider == null) throw new ArgumentNullException(nameof(provider));

            if (session != null
                && session.RestoreTargetSnapshot != null
                && provider.IsSupportedTarget(session.RestoreTargetSnapshot))
            {
                return session.RestoreTargetSnapshot.Clone();
            }

            if (state != null
                && state.DefaultProtection != null
                && provider.IsSupportedTarget(state.DefaultProtection))
            {
                return state.DefaultProtection.Clone();
            }

            return provider.GetRecommendedDefaultTarget()?.Clone();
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

        public static PolicyDecision OnUpdateLanguage(PolicyState state, string pref, DateTimeOffset nowUtc)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (pref != "auto" && pref != "zh-CN" && pref != "en-US")
            {
                throw new ArgumentException("Unsupported language preference.", nameof(pref));
            }

            state.LanguagePreference = pref;
            return Finish(state, null, "language-updated", true, nowUtc);
        }

        public static PolicyDecision OnSetProtection(PolicyState state, ProtectionTarget target, ChargeSnapshot snap, IChargeControlProvider provider, DateTimeOffset nowUtc)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (snap == null) throw new ArgumentNullException(nameof(snap));
            if (provider == null) throw new ArgumentNullException(nameof(provider));

            if (IsManualWriteBlocked(provider, snap))
            {
                return Finish(state, null, "mode-unknown", false, nowUtc);
            }

            if (!provider.IsSupportedTarget(target))
            {
                throw new ArgumentException("Unsupported protection target.", nameof(target));
            }

            state.DefaultProtection = target.Clone();
            SyncLegacyDefaultMode(state, state.DefaultProtection);
            state.TemporarySession = null;
            state.HasUserPreference = true;

            var writeTarget = (snap.CurrentTarget != null && snap.CurrentTarget.Equals(target)) ? null : target.Clone();
            return Finish(state, writeTarget, writeTarget == null ? "manual-already" : "manual", true, nowUtc);
        }

        public static PolicyDecision OnStartTopUp(PolicyState state, TimeSpan duration, bool restoreOnFull, bool restoreOnUnplug, ChargeSnapshot snap, IChargeControlProvider provider, DateTimeOffset nowUtc)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (snap == null) throw new ArgumentNullException(nameof(snap));
            if (provider == null) throw new ArgumentNullException(nameof(provider));
            if (duration <= TimeSpan.Zero || duration > MaxTopUpDuration) throw new ArgumentOutOfRangeException(nameof(duration));

            if (IsManualWriteBlocked(provider, snap))
            {
                return Finish(state, null, "mode-unknown", false, nowUtc);
            }

            if (state.TemporarySession != null)
            {
                return Finish(state, null, "topup-already-active", false, nowUtc);
            }

            var full = provider.GetFullChargeTarget();
            if (full == null)
            {
                return Finish(state, null, "topup-unsupported", false, nowUtc);
            }

            ProtectionTarget restoreSnapshot = null;
            if (state.DefaultProtection != null && provider.IsSupportedTarget(state.DefaultProtection))
            {
                restoreSnapshot = state.DefaultProtection.Clone();
            }
            else
            {
                var recommended = provider.GetRecommendedDefaultTarget();
                restoreSnapshot = recommended != null ? recommended.Clone() : state.DefaultProtection?.Clone();
            }

            state.TemporarySession = new TemporaryTopUpSession
            {
                StartedUtc = nowUtc,
                DeadlineUtc = nowUtc.Add(duration),
                RestoreOnFull = restoreOnFull,
                RestoreOnUnplug = restoreOnUnplug,
                RestoreTargetSnapshot = restoreSnapshot
            };
            state.HasUserPreference = true;

            var target = (snap.CurrentTarget != null && snap.CurrentTarget.Equals(full)) ? null : full.Clone();
            return Finish(state, target, target == null ? "topup-start-already" : "topup-start", true, nowUtc);
        }

        public static PolicyDecision OnCancelTopUp(PolicyState state, ChargeSnapshot snap, IChargeControlProvider provider, DateTimeOffset nowUtc)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (snap == null) throw new ArgumentNullException(nameof(snap));
            if (provider == null) throw new ArgumentNullException(nameof(provider));

            if (IsManualWriteBlocked(provider, snap))
            {
                return Finish(state, null, "mode-unknown", false, nowUtc);
            }

            var session = state.TemporarySession;
            state.TemporarySession = null;
            var restore = ResolveRestoreTarget(session, state, provider);
            var target = (restore == null || (snap.CurrentTarget != null && snap.CurrentTarget.Equals(restore)))
                ? null
                : restore.Clone();
            return Finish(state, target, "topup-cancel", true, nowUtc);
        }

        public static PolicyDecision OnStartup(PolicyState state, ChargeSnapshot snap, IChargeControlProvider provider, DateTimeOffset nowUtc)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (snap == null) throw new ArgumentNullException(nameof(snap));
            if (provider == null) throw new ArgumentNullException(nameof(provider));

            if (!provider.IsControlAvailable)
            {
                var changed = state.TemporarySession != null;
                state.TemporarySession = null;
                if (!state.HasUserPreference)
                {
                    state.HasUserPreference = true;
                    changed = true;
                    if (state.DefaultProtection == null || !provider.IsSupportedTarget(state.DefaultProtection))
                    {
                        var rec = provider.GetRecommendedDefaultTarget();
                        if (rec != null)
                        {
                            state.DefaultProtection = rec.Clone();
                            SyncLegacyDefaultMode(state, state.DefaultProtection);
                        }
                    }
                }
                return Finish(state, null, "read-only", changed, nowUtc);
            }

            if (snap.BlockWritesForUnknownState)
            {
                return Finish(state, null, "mode-unknown", false, nowUtc);
            }

            var defaultChanged = SanitizeDefaultProtection(state, provider);

            if (!state.HasUserPreference)
            {
                state.HasUserPreference = true;
                state.TemporarySession = null;
                if (snap.CurrentTarget != null && provider.IsSupportedTarget(snap.CurrentTarget))
                {
                    state.DefaultProtection = snap.CurrentTarget.Clone();
                    SyncLegacyDefaultMode(state, state.DefaultProtection);
                }
                else if (state.DefaultProtection == null)
                {
                    state.DefaultProtection = provider.GetRecommendedDefaultTarget()?.Clone();
                    SyncLegacyDefaultMode(state, state.DefaultProtection);
                }
                return Finish(state, null, "adopt-current", true, nowUtc);
            }

            var session = state.TemporarySession;
            if (session != null)
            {
                if (IsExpired(session, nowUtc))
                {
                    state.TemporarySession = null;
                    return BuildRestoreDecision(state, session, snap, provider, "startup-topup-expired", nowUtc, true);
                }

                var full = provider.GetFullChargeTarget();
                if (full == null)
                {
                    state.TemporarySession = null;
                    return BuildRestoreDecision(state, session, snap, provider, "topup-restore-unsupported", nowUtc, true);
                }

                if (snap.CurrentTarget == null || snap.CurrentTarget.Equals(full))
                {
                    return Finish(state, null, "topup-active", defaultChanged, nowUtc);
                }

                return Finish(state, full.Clone(), "topup-resume", defaultChanged, nowUtc);
            }

            if (snap.CurrentTarget == null || state.DefaultProtection == null || snap.CurrentTarget.Equals(state.DefaultProtection))
            {
                return Finish(state, null, "already-ok", defaultChanged, nowUtc);
            }

            return Finish(state, state.DefaultProtection.Clone(), "startup-reconcile", defaultChanged, nowUtc);
        }

        public static PolicyDecision OnTick(PolicyState state, ChargeSnapshot snapshot, ProtectionTarget lastExpectedTarget, IChargeControlProvider provider, DateTimeOffset nowUtc)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            if (provider == null) throw new ArgumentNullException(nameof(provider));

            if (!provider.IsControlAvailable)
            {
                if (state.TemporarySession != null)
                {
                    state.TemporarySession = null;
                    return Finish(state, null, "read-only", true, nowUtc);
                }
                return Finish(state, null, "read-only", false, nowUtc);
            }

            if (snapshot.BlockWritesForUnknownState)
            {
                return Finish(state, null, "mode-unknown", false, nowUtc);
            }

            if (state.RespectExternalModeChange
                && lastExpectedTarget != null
                && snapshot.CurrentTarget != null
                && !snapshot.CurrentTarget.Equals(lastExpectedTarget))
            {
                state.TemporarySession = null;
                state.DefaultProtection = snapshot.CurrentTarget.Clone();
                SyncLegacyDefaultMode(state, state.DefaultProtection);
                state.HasUserPreference = true;
                return Finish(state, null, "external-change", true, nowUtc);
            }

            var session = state.TemporarySession;
            if (session != null)
            {
                string restoreReason = null;
                if (IsExpired(session, nowUtc))
                {
                    restoreReason = "topup-timeout";
                }
                else if (session.RestoreOnUnplug && snapshot.IsAcOnline == false)
                {
                    restoreReason = "topup-unplug";
                }
                else if (session.RestoreOnFull && snapshot.Percent.HasValue && snapshot.Percent.Value >= FullThresholdPercent)
                {
                    restoreReason = "topup-full";
                }

                if (restoreReason != null)
                {
                    state.TemporarySession = null;
                    return BuildRestoreDecision(state, session, snapshot, provider, restoreReason, nowUtc, true);
                }

                var full = provider.GetFullChargeTarget();
                if (full == null)
                {
                    state.TemporarySession = null;
                    return BuildRestoreDecision(state, session, snapshot, provider, "topup-timeout", nowUtc, true);
                }

                if (snapshot.ReadbackReliability == ReadbackReliability.CacheOnlyReadback)
                {
                    return Finish(state, null, "topup-active", false, nowUtc);
                }

                if (snapshot.CurrentTarget == null || !snapshot.CurrentTarget.Equals(full))
                {
                    return Finish(state, full.Clone(), "topup-keep", false, nowUtc);
                }

                return Finish(state, null, "topup-active", false, nowUtc);
            }

            var sanitizedChanged = SanitizeDefaultProtection(state, provider);
            if (snapshot.ReadbackReliability == ReadbackReliability.CacheOnlyReadback)
            {
                return Finish(state, null, "steady", sanitizedChanged, nowUtc);
            }

            if (!state.RespectExternalModeChange)
            {
                if (snapshot.CurrentTarget == null)
                {
                    return Finish(state, null, "target-read-unknown", sanitizedChanged, nowUtc);
                }

                if (state.DefaultProtection != null && !snapshot.CurrentTarget.Equals(state.DefaultProtection))
                {
                    return Finish(state, state.DefaultProtection.Clone(), "protect-default-restore", sanitizedChanged, nowUtc);
                }
            }

            if (snapshot.CurrentTarget == null)
            {
                return Finish(state, null, "steady", sanitizedChanged, nowUtc);
            }

            if (state.DefaultProtection == null || snapshot.CurrentTarget.Equals(state.DefaultProtection))
            {
                return Finish(state, null, "steady", sanitizedChanged, nowUtc);
            }

            return Finish(state, state.DefaultProtection.Clone(), "steady-reconcile", sanitizedChanged, nowUtc);
        }

        private static bool IsManualWriteBlocked(IChargeControlProvider provider, ChargeSnapshot snapshot)
        {
            return !provider.IsControlAvailable || snapshot.BlockWritesForUnknownState;
        }

        private static bool SanitizeDefaultProtection(PolicyState state, IChargeControlProvider provider)
        {
            if (state.DefaultProtection != null && provider.IsSupportedTarget(state.DefaultProtection))
            {
                return false;
            }

            var old = state.DefaultProtection;
            state.DefaultProtection = provider.GetRecommendedDefaultTarget()?.Clone();
            SyncLegacyDefaultMode(state, state.DefaultProtection);
            return !object.Equals(old, state.DefaultProtection);
        }

        private static PolicyDecision BuildRestoreDecision(PolicyState state, TemporaryTopUpSession session, ChargeSnapshot snap, IChargeControlProvider provider, string reason, DateTimeOffset nowUtc, bool forceCacheOnlyRestore = false)
        {
            var restore = ResolveRestoreTarget(session, state, provider);
            var bypassCachedMatch = forceCacheOnlyRestore
                && restore != null
                && snap != null
                && snap.ReadbackReliability == ReadbackReliability.CacheOnlyReadback;
            var target = (restore != null && (bypassCachedMatch || snap.CurrentTarget == null || !snap.CurrentTarget.Equals(restore)))
                ? restore.Clone()
                : null;
            return Finish(state, target, reason, true, nowUtc);
        }

        private static void SyncLegacyDefaultMode(PolicyState state, ProtectionTarget target)
        {
            if (state == null || target == null || target.Kind != "mode" || string.IsNullOrEmpty(target.OptionId))
            {
                return;
            }

            if (string.Equals(target.OptionId, "Storage", StringComparison.OrdinalIgnoreCase))
            {
                state.DefaultMode = ChargeMode.Conservation;
            }
            else if (string.Equals(target.OptionId, "Normal", StringComparison.OrdinalIgnoreCase))
            {
                state.DefaultMode = ChargeMode.Normal;
            }
            else if (string.Equals(target.OptionId, "Quick", StringComparison.OrdinalIgnoreCase))
            {
                state.DefaultMode = ChargeMode.RapidCharge;
            }
        }

        private static bool IsExpired(TemporaryTopUpSession session, DateTimeOffset nowUtc)
        {
            return session.DeadlineUtc == default(DateTimeOffset) || nowUtc >= session.DeadlineUtc;
        }

        private static PolicyDecision Finish(PolicyState state, ProtectionTarget target, string reason, bool changed, DateTimeOffset nowUtc)
        {
            if (changed)
            {
                state.UpdatedAtUtc = nowUtc;
            }

            return new PolicyDecision
            {
                Target = target,
                Reason = reason,
                StateChanged = changed
            };
        }
    }
}
