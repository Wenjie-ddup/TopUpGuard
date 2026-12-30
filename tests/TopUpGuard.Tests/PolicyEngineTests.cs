using System;
using TopUpGuard.Battery;
using TopUpGuard.Policy;
using Xunit;

namespace TopUpGuard.Tests
{
    public sealed class PolicyEngineTests
    {
        private static readonly DateTimeOffset NowUtc = new DateTimeOffset(2026, 12, 22, 4, 0, 0, TimeSpan.Zero);

        [Fact]
        public void OnStartup_FirstRun_AdoptsCurrentModeWithoutWritingHardware()
        {
            var state = new PolicyState { HasUserPreference = false };
            var decision = PolicyEngine.OnStartup(state, Snap(ChargeMode.Normal), NowUtc);

            Assert.Null(decision.TargetMode);
            Assert.Equal("adopt-current", decision.Reason);
            Assert.Equal(ChargeMode.Normal, state.DefaultMode);
            Assert.True(state.HasUserPreference);
            Assert.True(decision.StateChanged);
            Assert.Equal(NowUtc, state.UpdatedAtUtc);
        }

        [Fact]
        public void OnStartup_ExistingPreference_ReconcilesToSavedDefault()
        {
            var state1 = new PolicyState { HasUserPreference = true, DefaultMode = ChargeMode.Conservation };
            var decision1 = PolicyEngine.OnStartup(state1, Snap(ChargeMode.Normal), NowUtc);
            Assert.Equal(ChargeMode.Conservation, decision1.TargetMode);
            Assert.Equal("startup-reconcile", decision1.Reason);

            var state2 = new PolicyState { HasUserPreference = true, DefaultMode = ChargeMode.Conservation };
            var decision2 = PolicyEngine.OnStartup(state2, Snap(ChargeMode.Conservation), NowUtc);
            Assert.Null(decision2.TargetMode);
        }

        [Fact]
        public void OnManualMode_SetsPreferenceAndClearsTopUp_AlreadyInModeStillPersists()
        {
            var state = MakeTopUpState();
            var decision = PolicyEngine.OnManualMode(state, ChargeMode.Normal, Snap(ChargeMode.Normal), NowUtc);

            Assert.Null(state.TemporarySession);
            Assert.Equal(ChargeMode.Normal, state.DefaultMode);
            Assert.Null(decision.TargetMode);
            Assert.Equal("manual-already", decision.Reason);
            Assert.True(decision.StateChanged);
            Assert.Equal(NowUtc, state.UpdatedAtUtc);

            Assert.Throws<ArgumentOutOfRangeException>(() => PolicyEngine.OnManualMode(new PolicyState(), ChargeMode.Unknown, Snap(ChargeMode.Normal), NowUtc));
        }

        [Fact]
        public void OnStartTopUp_RejectsInvalidDuration()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => PolicyEngine.OnStartTopUp(new PolicyState(), TimeSpan.Zero, true, true, Snap(ChargeMode.Conservation), NowUtc));
            Assert.Throws<ArgumentOutOfRangeException>(() => PolicyEngine.OnStartTopUp(new PolicyState(), TimeSpan.FromHours(-1), true, true, Snap(ChargeMode.Conservation), NowUtc));
            Assert.Throws<ArgumentOutOfRangeException>(() => PolicyEngine.OnStartTopUp(new PolicyState(), TimeSpan.FromHours(24.5), true, true, Snap(ChargeMode.Conservation), NowUtc));

            var okState = new PolicyState();
            var ok = PolicyEngine.OnStartTopUp(okState, TimeSpan.FromHours(24), true, true, Snap(ChargeMode.Conservation), NowUtc);
            Assert.Equal(ChargeMode.Normal, ok.TargetMode);
        }

        [Fact]
        public void OnStartTopUp_FromConservation_TargetsNormalAndCreatesSession()
        {
            var state = new PolicyState { HasUserPreference = true, DefaultMode = ChargeMode.Conservation };
            var duration = TimeSpan.FromHours(2);
            var decision = PolicyEngine.OnStartTopUp(state, duration, false, true, Snap(ChargeMode.Conservation), NowUtc);

            Assert.Equal(ChargeMode.Normal, decision.TargetMode);
            Assert.Equal("topup-start", decision.Reason);
            Assert.True(decision.StateChanged);
            Assert.NotNull(state.TemporarySession);
            Assert.False(state.TemporarySession.RestoreOnFull);
            Assert.True(state.TemporarySession.RestoreOnUnplug);
            Assert.Equal(NowUtc, state.TemporarySession.StartedUtc);
            Assert.Equal(NowUtc.Add(duration), state.TemporarySession.DeadlineUtc);
        }

        [Fact]
        public void OnStartTopUp_WhenAlreadyNormal_StillPersistsSession()
        {
            var state = new PolicyState { HasUserPreference = true, DefaultMode = ChargeMode.Conservation };
            var decision = PolicyEngine.OnStartTopUp(state, TimeSpan.FromHours(1), true, true, Snap(ChargeMode.Normal), NowUtc);

            Assert.Null(decision.TargetMode);
            Assert.Equal("topup-start-already", decision.Reason);
            Assert.True(decision.StateChanged);
            Assert.NotNull(state.TemporarySession);
        }

        [Fact]
        public void OnTick_TopUpRestoreRulesAndPrecedence()
        {
            var full99 = MakeTopUpState();
            var dFull99 = PolicyEngine.OnTick(full99, Snap(ChargeMode.Normal, true, 99), ChargeMode.Normal, NowUtc);
            Assert.Null(full99.TemporarySession);
            Assert.Equal(ChargeMode.Conservation, dFull99.TargetMode);
            Assert.Equal("topup-full", dFull99.Reason);
            Assert.True(dFull99.StateChanged);

            var pct98 = MakeTopUpState();
            var dPct98 = PolicyEngine.OnTick(pct98, Snap(ChargeMode.Normal, true, 98), ChargeMode.Normal, NowUtc);
            Assert.NotNull(pct98.TemporarySession);
            Assert.Null(dPct98.TargetMode);
            Assert.Equal("topup-active", dPct98.Reason);
            Assert.False(dPct98.StateChanged);

            var rapidDefaultFull = MakeTopUpState();
            rapidDefaultFull.DefaultMode = ChargeMode.RapidCharge;
            var dRapidFull = PolicyEngine.OnTick(rapidDefaultFull, Snap(ChargeMode.Normal, true, 99), ChargeMode.Normal, NowUtc);
            Assert.Equal(ChargeMode.RapidCharge, dRapidFull.TargetMode);

            var rapidDefaultTimeout = MakeTopUpState(duration: TimeSpan.FromMinutes(5));
            rapidDefaultTimeout.DefaultMode = ChargeMode.RapidCharge;
            var dRapidTimeout = PolicyEngine.OnTick(rapidDefaultTimeout, Snap(ChargeMode.Normal, true, 50), ChargeMode.Normal, NowUtc.AddMinutes(10));
            Assert.Equal(ChargeMode.RapidCharge, dRapidTimeout.TargetMode);
            Assert.Equal("topup-timeout", dRapidTimeout.Reason);

            var noFullRestore = MakeTopUpState(restoreOnFull: false);
            var dNoFull = PolicyEngine.OnTick(noFullRestore, Snap(ChargeMode.Normal, true, 100), ChargeMode.Normal, NowUtc);
            Assert.NotNull(noFullRestore.TemporarySession);
            Assert.Equal("topup-active", dNoFull.Reason);

            var noUnplugRestore = MakeTopUpState(restoreOnUnplug: false);
            var dNoUnplug = PolicyEngine.OnTick(noUnplugRestore, Snap(ChargeMode.Normal, false, 50), ChargeMode.Normal, NowUtc);
            Assert.NotNull(noUnplugRestore.TemporarySession);
            Assert.Equal("topup-active", dNoUnplug.Reason);

            var unplugRestore = MakeTopUpState(restoreOnUnplug: true);
            var dUnplug = PolicyEngine.OnTick(unplugRestore, Snap(ChargeMode.Normal, false, 50), ChargeMode.Normal, NowUtc);
            Assert.Null(unplugRestore.TemporarySession);
            Assert.Equal("topup-unplug", dUnplug.Reason);
            Assert.Equal(ChargeMode.Conservation, dUnplug.TargetMode);

            var timeoutAndUnplug = MakeTopUpState(duration: TimeSpan.FromMinutes(5), restoreOnUnplug: true);
            var dTimeoutFirst = PolicyEngine.OnTick(timeoutAndUnplug, Snap(ChargeMode.Normal, false, 50), ChargeMode.Normal, NowUtc.AddMinutes(10));
            Assert.Equal("topup-timeout", dTimeoutFirst.Reason);

            var unplugAndFull = MakeTopUpState(restoreOnFull: true, restoreOnUnplug: true);
            var dUnplugFirst = PolicyEngine.OnTick(unplugAndFull, Snap(ChargeMode.Normal, false, 100), ChargeMode.Normal, NowUtc);
            Assert.Equal("topup-unplug", dUnplugFirst.Reason);

            var sleepState = new PolicyState { HasUserPreference = true, DefaultMode = ChargeMode.Conservation };
            PolicyEngine.OnStartTopUp(sleepState, TimeSpan.FromHours(1), true, true, Snap(ChargeMode.Normal), NowUtc);
            var dAfterSleep = PolicyEngine.OnTick(sleepState, Snap(ChargeMode.Normal, true, 100), ChargeMode.Normal, NowUtc.AddHours(3));
            Assert.Equal("topup-timeout", dAfterSleep.Reason);
            Assert.Null(sleepState.TemporarySession);
            Assert.Equal(ChargeMode.Conservation, dAfterSleep.TargetMode);

            var keepState = MakeTopUpState();
            var dKeep = PolicyEngine.OnTick(keepState, Snap(ChargeMode.Conservation, true, 50), ChargeMode.Conservation, NowUtc);
            Assert.Equal(ChargeMode.Normal, dKeep.TargetMode);
            Assert.Equal("topup-keep", dKeep.Reason);
        }

        [Fact]
        public void OnTick_UnknownHardwareMode_NeverWrites()
        {
            var withSession = MakeTopUpState();
            var d1 = PolicyEngine.OnTick(withSession, Snap(ChargeMode.Unknown), ChargeMode.Normal, NowUtc);
            Assert.Null(d1.TargetMode);
            Assert.Equal("mode-unknown", d1.Reason);
            Assert.False(d1.StateChanged);
            Assert.NotNull(withSession.TemporarySession);

            var noSession = new PolicyState { HasUserPreference = true, DefaultMode = ChargeMode.Conservation };
            var d2 = PolicyEngine.OnTick(noSession, Snap(ChargeMode.Unknown), ChargeMode.Normal, NowUtc);
            Assert.Null(d2.TargetMode);
            Assert.Equal("mode-unknown", d2.Reason);
        }

        [Fact]
        public void OnTick_ManualCancel_RestoresDefault()
        {
            var state = MakeTopUpState();
            state.DefaultMode = ChargeMode.Conservation;
            var decision = PolicyEngine.OnCancelTopUp(state, Snap(ChargeMode.Normal), NowUtc);

            Assert.Null(state.TemporarySession);
            Assert.Equal("topup-cancel", decision.Reason);
            Assert.Equal(ChargeMode.Conservation, decision.TargetMode);
            Assert.True(decision.StateChanged);
        }

        [Fact]
        public void ManualCommands_WhenSnapshotModeUnknown_DoNotWriteOrMutateState()
        {
            var manualState = new PolicyState { HasUserPreference = true, DefaultMode = ChargeMode.Conservation };
            var dManual = PolicyEngine.OnManualMode(manualState, ChargeMode.Normal, Snap(ChargeMode.Unknown), NowUtc);
            Assert.Null(dManual.TargetMode);
            Assert.Equal("mode-unknown", dManual.Reason);
            Assert.False(dManual.StateChanged);
            Assert.Equal(ChargeMode.Conservation, manualState.DefaultMode);

            var startState = new PolicyState { HasUserPreference = true, DefaultMode = ChargeMode.Conservation };
            var dStart = PolicyEngine.OnStartTopUp(startState, TimeSpan.FromHours(1), true, true, Snap(ChargeMode.Unknown), NowUtc);
            Assert.Null(dStart.TargetMode);
            Assert.Equal("mode-unknown", dStart.Reason);
            Assert.False(dStart.StateChanged);
            Assert.Null(startState.TemporarySession);

            var cancelState = MakeTopUpState();
            var dCancel = PolicyEngine.OnCancelTopUp(cancelState, Snap(ChargeMode.Unknown), NowUtc);
            Assert.Null(dCancel.TargetMode);
            Assert.Equal("mode-unknown", dCancel.Reason);
            Assert.False(dCancel.StateChanged);
            Assert.NotNull(cancelState.TemporarySession);
        }

        [Fact]
        public void OnUpdateTopUpSettings_WhenIdle_UpdatesDefaultsWithoutHardwareTarget()
        {
            var state = new PolicyState { DefaultRestoreOnFull = true, DefaultRestoreOnUnplug = true };
            var d = PolicyEngine.OnUpdateTopUpSettings(state, 60, false, true, NowUtc);

            Assert.Null(d.TargetMode);
            Assert.Equal("settings-updated", d.Reason);
            Assert.True(d.StateChanged);
            Assert.Equal(60, state.TopUpDurationMinutes);
            Assert.False(state.DefaultRestoreOnFull);
            Assert.True(state.DefaultRestoreOnUnplug);
            Assert.Equal(NowUtc, state.UpdatedAtUtc);

            Assert.Throws<ArgumentOutOfRangeException>(() => PolicyEngine.OnUpdateTopUpSettings(new PolicyState(), 0, true, true, NowUtc));
            Assert.Throws<ArgumentOutOfRangeException>(() => PolicyEngine.OnUpdateTopUpSettings(new PolicyState(), 1500, true, true, NowUtc));
        }

        [Fact]
        public void OnUpdateTopUpSettings_WhenSessionActive_DoesNotTouchSessionOrState()
        {
            var state = MakeTopUpState();
            state.TopUpDurationMinutes = 120;
            var d = PolicyEngine.OnUpdateTopUpSettings(state, 60, false, false, NowUtc);

            Assert.Null(d.TargetMode);
            Assert.False(d.StateChanged);
            Assert.Equal("settings-ignored-active-session", d.Reason);
            Assert.Equal(120, state.TopUpDurationMinutes);
            Assert.True(state.DefaultRestoreOnFull);
            Assert.True(state.DefaultRestoreOnUnplug);
            Assert.NotNull(state.TemporarySession);
            Assert.True(state.TemporarySession.RestoreOnFull);
        }

        [Fact]
        public void OnUpdateTheme_AcceptsDarkAndLight_RejectsOthers()
        {
            var state = new PolicyState();
            var d = PolicyEngine.OnUpdateTheme(state, "light", NowUtc);
            Assert.Equal("light", state.ThemeName);
            Assert.True(d.StateChanged);
            Assert.Null(d.TargetMode);
            Assert.Equal("theme-updated", d.Reason);

            Assert.Throws<ArgumentOutOfRangeException>(() => PolicyEngine.OnUpdateTheme(state, "blue", NowUtc));
            Assert.Throws<ArgumentOutOfRangeException>(() => PolicyEngine.OnUpdateTheme(state, null, NowUtc));
        }

        [Fact]
        public void CloneState_CopiesNewUiPreferencesAndIsolatesSession()
        {
            var original = MakeTopUpState();
            original.ThemeName = "light";
            original.TopUpDurationMinutes = 60;
            original.DefaultRestoreOnFull = false;
            original.DefaultRestoreOnUnplug = false;

            var clone = PolicyEngine.CloneState(original);
            clone.ThemeName = "dark";
            clone.TopUpDurationMinutes = 180;
            clone.TemporarySession.RestoreOnFull = false;

            Assert.Equal("light", original.ThemeName);
            Assert.Equal(60, original.TopUpDurationMinutes);
            Assert.False(original.DefaultRestoreOnFull);
            Assert.False(original.DefaultRestoreOnUnplug);
            Assert.True(original.TemporarySession.RestoreOnFull);
        }

        [Fact]
        public void OnStartTopUp_WhenAlreadyActive_PreservesDeadlineFlagsAndDoesNotRestart()
        {
            var state = new PolicyState { HasUserPreference = true, DefaultMode = ChargeMode.Conservation };
            PolicyEngine.OnStartTopUp(state, TimeSpan.FromHours(1), false, true, Snap(ChargeMode.Conservation), NowUtc);
            var originalDeadline = state.TemporarySession.DeadlineUtc;

            var later = NowUtc.AddMinutes(15);
            var d = PolicyEngine.OnStartTopUp(state, TimeSpan.FromHours(3), true, false, Snap(ChargeMode.Normal), later);

            Assert.Null(d.TargetMode);
            Assert.False(d.StateChanged);
            Assert.Equal("topup-already-active", d.Reason);
            Assert.Equal(originalDeadline, state.TemporarySession.DeadlineUtc);
            Assert.False(state.TemporarySession.RestoreOnFull);
            Assert.True(state.TemporarySession.RestoreOnUnplug);
        }

        private static PolicyState MakeTopUpState(TimeSpan? duration = null, bool restoreOnFull = true, bool restoreOnUnplug = true)
        {
            var state = new PolicyState { HasUserPreference = true, DefaultMode = ChargeMode.Conservation };
            var d = duration ?? TimeSpan.FromHours(1);
            state.TemporarySession = new TemporaryTopUpSession
            {
                StartedUtc = NowUtc,
                DeadlineUtc = NowUtc.Add(d),
                RestoreOnFull = restoreOnFull,
                RestoreOnUnplug = restoreOnUnplug
            };
            return state;
        }

        private static BatterySnapshot Snap(ChargeMode mode, bool ac = true, int? percent = 50)
        {
            return new BatterySnapshot { Mode = mode, IsAcOnline = ac, Percent = percent };
        }
    }
}
