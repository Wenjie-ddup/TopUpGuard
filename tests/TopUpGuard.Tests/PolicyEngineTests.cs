using System;
using TopUpGuard.Battery;
using TopUpGuard.Control;
using TopUpGuard.Policy;
using TopUpGuard.Tests.Fakes;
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
            var decision = PolicyEngine.OnStartup(state, Snap(ModeTarget("Normal")), DefaultProvider(), NowUtc);

            Assert.Null(decision.Target);
            Assert.Equal("adopt-current", decision.Reason);
            Assert.NotNull(state.DefaultProtection);
            Assert.Equal("Normal", state.DefaultProtection.OptionId);
            Assert.Equal(ChargeMode.Normal, state.DefaultMode);
            Assert.True(state.HasUserPreference);
            Assert.True(decision.StateChanged);
            Assert.Equal(NowUtc, state.UpdatedAtUtc);
        }

        [Fact]
        public void OnStartup_FirstRun_NullCurrentTarget_AdoptsWithoutWriting()
        {
            var state = new PolicyState { HasUserPreference = false };
            var snap = new ChargeSnapshot { CurrentTarget = null, BlockWritesForUnknownState = false };
            var decision = PolicyEngine.OnStartup(state, snap, DefaultProvider(), NowUtc);

            Assert.Null(decision.Target);
            Assert.Equal("adopt-current", decision.Reason);
            Assert.True(decision.StateChanged);
            Assert.True(state.HasUserPreference);
            Assert.NotNull(state.DefaultProtection);
        }

        [Fact]
        public void OnStartup_ExistingPreference_ReconcilesToSavedDefault()
        {
            var provider = DefaultProvider();
            var state1 = MakePreferenceState(ModeTarget("Storage"));
            var decision1 = PolicyEngine.OnStartup(state1, Snap(ModeTarget("Normal")), provider, NowUtc);
            Assert.Equal(ModeTarget("Storage"), decision1.Target);
            Assert.Equal("startup-reconcile", decision1.Reason);

            var state2 = MakePreferenceState(ModeTarget("Storage"));
            var decision2 = PolicyEngine.OnStartup(state2, Snap(ModeTarget("Storage")), provider, NowUtc);
            Assert.Null(decision2.Target);
            Assert.Equal("already-ok", decision2.Reason);
        }

        [Fact]
        public void OnStartup_CrossBrandUnsupportedDefault_SanitizesToRecommendedDefault()
        {
            var provider = DefaultProvider();
            provider.RecommendedTarget = RangeTarget(50, 80);
            provider.SupportedPredicate = t => t != null && t.Kind == "range";
            var state = MakePreferenceState(ModeTarget("Storage"));

            var d = PolicyEngine.OnStartup(state, Snap(ModeTarget("Storage")), provider, NowUtc);

            Assert.NotNull(state.DefaultProtection);
            Assert.True(state.DefaultProtection.Equals(RangeTarget(50, 80)));
            Assert.True(d.StateChanged);
            Assert.NotNull(d.Target);
            Assert.True(d.Target.Equals(RangeTarget(50, 80)));
        }

        [Fact]
        public void OnStartup_ReadOnlyProvider_NeverTargetsWriteAndClearsStaleSession()
        {
            var provider = DefaultProvider();
            provider.IsControlAvailable = false;
            var state = MakeTopUpState();
            Assert.True(state.HasUserPreference);

            var startup = PolicyEngine.OnStartup(state, Snap(ModeTarget("Normal")), provider, NowUtc);
            Assert.Null(startup.Target);
            Assert.Equal("read-only", startup.Reason);
            Assert.Null(state.TemporarySession);
            Assert.True(startup.StateChanged);

            for (var i = 0; i < 3; i++)
            {
                var tick = PolicyEngine.OnTick(state, Snap(ModeTarget("Normal")), ModeTarget("Normal"), provider, NowUtc.AddMinutes(i + 1));
                Assert.Null(tick.Target);
                Assert.Equal("read-only", tick.Reason);
            }
        }

        [Fact]
        public void OnStartup_LegacySessionRestoreSnapshotIsUsedWhenDefaultChanged()
        {
            var provider = DefaultProvider();
            var state = new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = RangeTarget(50, 80),
                TemporarySession = new TemporaryTopUpSession
                {
                    StartedUtc = NowUtc.AddHours(-3),
                    DeadlineUtc = NowUtc.AddHours(-1),
                    RestoreTargetSnapshot = RangeTarget(60, 85)
                }
            };

            var d = PolicyEngine.OnTick(state, Snap(RangeTarget(50, 80)), null, provider, NowUtc);

            Assert.Null(state.TemporarySession);
            Assert.Equal("topup-timeout", d.Reason);
            Assert.NotNull(d.Target);
            Assert.True(d.Target.Equals(RangeTarget(60, 85)));
            Assert.True(d.StateChanged);

            var legacyState = new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = RangeTarget(50, 80),
                TemporarySession = new TemporaryTopUpSession
                {
                    StartedUtc = NowUtc.AddHours(-3),
                    DeadlineUtc = NowUtc.AddHours(-1),
                    RestoreTargetSnapshot = null
                }
            };
            var legacyD = PolicyEngine.OnTick(legacyState, Snap(ModeTarget("Normal")), null, provider, NowUtc);
            Assert.NotNull(legacyD.Target);
            Assert.True(legacyD.Target.Equals(RangeTarget(50, 80)));
            Assert.NotSame(legacyState.DefaultProtection, legacyD.Target);
        }

        [Fact]
        public void OnTick_RespectExternalTrue_PreservesFullLegacyExternalChangeSemantics()
        {
            var provider = DefaultProvider();
            provider.FullTarget = ModeTarget("Normal");
            var expected = ModeTarget("Default");
            var externalSnap = Snap(ModeTarget("Other"));

            var idleState = new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = ModeTarget("Storage"),
                RespectExternalModeChange = true
            };
            var idleD = PolicyEngine.OnTick(idleState, externalSnap, expected, provider, NowUtc);
            Assert.Null(idleD.Target);
            Assert.Equal("external-change", idleD.Reason);
            Assert.True(idleD.StateChanged);
            Assert.Equal("Other", idleState.DefaultProtection.OptionId);

            var sessionState = new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = ModeTarget("Storage"),
                RespectExternalModeChange = true,
                TemporarySession = new TemporaryTopUpSession
                {
                    StartedUtc = NowUtc,
                    DeadlineUtc = NowUtc.AddHours(1),
                    RestoreOnFull = true,
                    RestoreOnUnplug = true,
                    RestoreTargetSnapshot = ModeTarget("Storage")
                }
            };
            var sessionD = PolicyEngine.OnTick(sessionState, Snap(ModeTarget("Other")), expected, provider, NowUtc);
            Assert.Equal("external-change", sessionD.Reason);
            Assert.Null(sessionD.Target);
            Assert.Null(sessionState.TemporarySession);
            Assert.Equal("Other", sessionState.DefaultProtection.OptionId);

            var expiredExternal = new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = ModeTarget("Storage"),
                RespectExternalModeChange = true,
                TemporarySession = new TemporaryTopUpSession
                {
                    StartedUtc = NowUtc.AddHours(-3),
                    DeadlineUtc = NowUtc.AddHours(-1),
                    RestoreOnFull = true,
                    RestoreOnUnplug = true,
                    RestoreTargetSnapshot = ModeTarget("Storage")
                }
            };
            var expiredD = PolicyEngine.OnTick(expiredExternal, new ChargeSnapshot
            {
                CurrentTarget = ModeTarget("Other"),
                IsAcOnline = false,
                Percent = 100
            }, expected, provider, NowUtc);
            Assert.Equal("external-change", expiredD.Reason);
            Assert.Null(expiredD.Target);

            var guardIdle = new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = ModeTarget("Storage"),
                RespectExternalModeChange = false
            };
            var guardIdleD = PolicyEngine.OnTick(guardIdle, Snap(ModeTarget("Other")), expected, provider, NowUtc);
            Assert.Equal("protect-default-restore", guardIdleD.Reason);
            Assert.True(guardIdleD.Target.Equals(ModeTarget("Storage")));
            Assert.True(guardIdle.DefaultProtection.Equals(ModeTarget("Storage")));

            var guardSession = new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = ModeTarget("Storage"),
                RespectExternalModeChange = false,
                TemporarySession = new TemporaryTopUpSession
                {
                    StartedUtc = NowUtc,
                    DeadlineUtc = NowUtc.AddHours(1),
                    RestoreOnFull = true,
                    RestoreOnUnplug = true,
                    RestoreTargetSnapshot = ModeTarget("Storage")
                }
            };
            var guardSessionD = PolicyEngine.OnTick(guardSession, Snap(ModeTarget("Other")), expected, provider, NowUtc);
            Assert.Equal("topup-keep", guardSessionD.Reason);
            Assert.True(guardSessionD.Target.Equals(ModeTarget("Normal")));
            Assert.NotNull(guardSession.TemporarySession);
        }

        [Fact]
        public void OnTick_ASUSNullCurrentTarget_SessionTimeoutUnplugAndManualStillWrite_ButAutoAlignDoesNotWrite()
        {
            var provider = new FakeProvider
            {
                ControlStyle = LimitControlStyle.OptionPills,
                FullTarget = StopTarget(100),
                RecommendedTarget = StopTarget(80)
            };
            provider.SupportedPredicate = t => t != null && t.Kind == "stop" && provider.IsControlAvailable;
            var nullTargetSnap = new ChargeSnapshot
            {
                CurrentTarget = null,
                BlockWritesForUnknownState = false,
                IsAcOnline = true,
                Percent = 50
            };

            var idleState = new PolicyState { HasUserPreference = true, DefaultProtection = StopTarget(80) };
            var idleD = PolicyEngine.OnTick(idleState, nullTargetSnap, null, provider, NowUtc);
            Assert.Null(idleD.Target);
            Assert.Equal("target-read-unknown", idleD.Reason);
            Assert.False(idleD.StateChanged);

            var timeoutState = new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = StopTarget(80),
                TemporarySession = new TemporaryTopUpSession
                {
                    StartedUtc = NowUtc.AddHours(-2),
                    DeadlineUtc = NowUtc,
                    RestoreOnFull = true,
                    RestoreOnUnplug = true,
                    RestoreTargetSnapshot = StopTarget(80)
                }
            };
            var timeoutD = PolicyEngine.OnTick(timeoutState, nullTargetSnap, null, provider, NowUtc);
            Assert.Equal("topup-timeout", timeoutD.Reason);
            Assert.True(timeoutD.Target.Equals(StopTarget(80)));
            Assert.Null(timeoutState.TemporarySession);

            var unplugState = new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = StopTarget(80),
                TemporarySession = new TemporaryTopUpSession
                {
                    StartedUtc = NowUtc,
                    DeadlineUtc = NowUtc.AddHours(1),
                    RestoreOnFull = true,
                    RestoreOnUnplug = true,
                    RestoreTargetSnapshot = StopTarget(80)
                }
            };
            var unplugSnap = new ChargeSnapshot { CurrentTarget = null, IsAcOnline = false, Percent = 50 };
            var unplugD = PolicyEngine.OnTick(unplugState, unplugSnap, null, provider, NowUtc);
            Assert.Equal("topup-unplug", unplugD.Reason);
            Assert.True(unplugD.Target.Equals(StopTarget(80)));

            var fullState = new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = StopTarget(80),
                TemporarySession = new TemporaryTopUpSession
                {
                    StartedUtc = NowUtc,
                    DeadlineUtc = NowUtc.AddHours(1),
                    RestoreOnFull = true,
                    RestoreOnUnplug = true,
                    RestoreTargetSnapshot = StopTarget(80)
                }
            };
            var fullSnap = new ChargeSnapshot { CurrentTarget = null, IsAcOnline = true, Percent = 99 };
            var fullD = PolicyEngine.OnTick(fullState, fullSnap, null, provider, NowUtc);
            Assert.Equal("topup-full", fullD.Reason);
            Assert.True(fullD.Target.Equals(StopTarget(80)));

            var manualState = new PolicyState { HasUserPreference = true, DefaultProtection = StopTarget(80) };
            var setD = PolicyEngine.OnSetProtection(manualState, StopTarget(70), nullTargetSnap, provider, NowUtc);
            Assert.NotEqual("mode-unknown", setD.Reason);
            Assert.True(setD.Target.Equals(StopTarget(70)));
            Assert.True(manualState.DefaultProtection.Equals(StopTarget(70)));

            var startD = PolicyEngine.OnStartTopUp(manualState, TimeSpan.FromHours(1), true, true, nullTargetSnap, provider, NowUtc);
            Assert.NotEqual("mode-unknown", startD.Reason);
            Assert.NotNull(startD.Target);
            Assert.True(startD.Target.Equals(StopTarget(100)));

            var cancelD = PolicyEngine.OnCancelTopUp(manualState, nullTargetSnap, provider, NowUtc);
            Assert.Equal("topup-cancel", cancelD.Reason);
            Assert.NotEqual("mode-unknown", cancelD.Reason);
            Assert.NotNull(cancelD.Target);
            Assert.True(cancelD.Target.Equals(StopTarget(70)));

            var unknownSnap = new ChargeSnapshot { CurrentTarget = null, BlockWritesForUnknownState = true, Percent = 50 };
            var blockedSet = PolicyEngine.OnSetProtection(new PolicyState { HasUserPreference = true, DefaultProtection = StopTarget(80) }, StopTarget(70), unknownSnap, provider, NowUtc);
            Assert.Null(blockedSet.Target);
            Assert.Equal("mode-unknown", blockedSet.Reason);

            var blockedStart = PolicyEngine.OnStartTopUp(new PolicyState { HasUserPreference = true, DefaultProtection = StopTarget(80) }, TimeSpan.FromHours(1), true, true, unknownSnap, provider, NowUtc);
            Assert.Null(blockedStart.Target);
            Assert.Equal("mode-unknown", blockedStart.Reason);

            var blockedTick = PolicyEngine.OnTick(new PolicyState { HasUserPreference = true, DefaultProtection = StopTarget(80) }, unknownSnap, null, provider, NowUtc);
            Assert.Null(blockedTick.Target);
            Assert.Equal("mode-unknown", blockedTick.Reason);
        }

        [Fact]
        public void OnStartTopUp_NullFullTarget_RefusesToCreateSession()
        {
            var provider = DefaultProvider();
            provider.FullTarget = null;
            var state = MakePreferenceState(ModeTarget("Storage"));

            var d = PolicyEngine.OnStartTopUp(state, TimeSpan.FromHours(2), true, true, Snap(ModeTarget("Storage")), provider, NowUtc);

            Assert.Equal("topup-unsupported", d.Reason);
            Assert.Null(d.Target);
            Assert.False(d.StateChanged);
            Assert.Null(state.TemporarySession);

            var setD = PolicyEngine.OnSetProtection(state, ModeTarget("Normal"), Snap(ModeTarget("Storage")), provider, NowUtc);
            Assert.NotNull(setD.Target);
            Assert.True(setD.Target.Equals(ModeTarget("Normal")));
        }

        [Fact]
        public void CloneState_CopiesDefaultProtectionSnapshotLanguageAndNestedSessionSnapshot()
        {
            var original = MakeTopUpState();
            original.DefaultProtection = RangeTarget(50, 80);
            original.LanguagePreference = "en-US";
            original.DefaultMode = ChargeMode.Normal;
            original.TemporarySession.RestoreTargetSnapshot = RangeTarget(55, 85);

            var clone = PolicyEngine.CloneState(original);
            clone.DefaultProtection.StartPercent = 99;
            clone.TemporarySession.RestoreTargetSnapshot.StopPercent = 99;
            clone.LanguagePreference = "zh-CN";
            clone.TemporarySession.RestoreOnFull = false;

            Assert.Equal(50, original.DefaultProtection.StartPercent);
            Assert.Equal(85, original.TemporarySession.RestoreTargetSnapshot.StopPercent);
            Assert.Equal("en-US", original.LanguagePreference);
            Assert.True(original.TemporarySession.RestoreOnFull);
            Assert.Equal("zh-CN", clone.LanguagePreference);
            Assert.Equal(ChargeMode.Normal, clone.DefaultMode);

            foreach (var pair in new[]
            {
                new { Id = "Storage", Expected = ChargeMode.Conservation },
                new { Id = "Normal", Expected = ChargeMode.Normal },
                new { Id = "Quick", Expected = ChargeMode.RapidCharge }
            })
            {
                var s = new PolicyState { DefaultMode = ChargeMode.RapidCharge, DefaultProtection = ModeTarget(pair.Id) };
                var c = PolicyEngine.CloneState(s);
                Assert.Equal(pair.Expected, c.DefaultMode);
            }

            var custom = new PolicyState { DefaultMode = (ChargeMode)999, DefaultProtection = StopTarget(80) };
            Assert.Equal((ChargeMode)999, PolicyEngine.CloneState(custom).DefaultMode);
        }

        [Fact]
        public void OnUpdateLanguage_ValidatesAndSetsPreference()
        {
            var state = new PolicyState { LanguagePreference = "zh-CN" };
            foreach (var pref in new[] { "auto", "zh-CN", "en-US" })
            {
                var d = PolicyEngine.OnUpdateLanguage(state, pref, NowUtc);
                Assert.Equal(pref, state.LanguagePreference);
                Assert.Equal("language-updated", d.Reason);
                Assert.True(d.StateChanged);
                Assert.Null(d.Target);
                Assert.Equal(NowUtc, state.UpdatedAtUtc);
            }

            foreach (var bad in new[] { "klingon", "ZH-CN", "", null })
            {
                Assert.Throws<ArgumentException>(() => PolicyEngine.OnUpdateLanguage(state, bad, NowUtc));
                Assert.Equal("en-US", state.LanguagePreference);
            }
        }

        [Fact]
        public void OnTick_RespectExternalTrue_NonSessionNullCurrentTarget_ReturnsSteadyReason()
        {
            var provider = DefaultProvider();
            var state = new PolicyState
            {
                HasUserPreference = true,
                RespectExternalModeChange = true,
                DefaultProtection = ModeTarget("Storage"),
                DefaultMode = ChargeMode.Conservation
            };
            var snap = new ChargeSnapshot { CurrentTarget = null, BlockWritesForUnknownState = false, IsAcOnline = true, Percent = 50 };

            var d = PolicyEngine.OnTick(state, snap, ModeTarget("Storage"), provider, NowUtc);

            Assert.Equal("steady", d.Reason);
            Assert.Null(d.Target);
            Assert.False(d.StateChanged);
            Assert.True(state.DefaultProtection.Equals(ModeTarget("Storage")));
            Assert.Null(state.TemporarySession);

            var guardState = new PolicyState
            {
                HasUserPreference = true,
                RespectExternalModeChange = false,
                DefaultProtection = ModeTarget("Storage")
            };
            var guardD = PolicyEngine.OnTick(guardState, snap, ModeTarget("Storage"), provider, NowUtc);
            Assert.Equal("target-read-unknown", guardD.Reason);
            Assert.Null(guardD.Target);
            Assert.False(guardD.StateChanged);
        }

        [Fact]
        public void OnStartup_ActiveSessionNullFullTarget_UsesTopUpRestoreUnsupportedAndOnTickKeepsTimeout()
        {
            var provider = DefaultProvider();
            provider.FullTarget = null;

            var startupState = new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = ModeTarget("Storage"),
                DefaultMode = ChargeMode.Conservation,
                TemporarySession = new TemporaryTopUpSession
                {
                    StartedUtc = NowUtc,
                    DeadlineUtc = NowUtc.AddHours(1),
                    RestoreOnFull = true,
                    RestoreOnUnplug = true,
                    RestoreTargetSnapshot = ModeTarget("Quick")
                }
            };
            var expectedRestore = PolicyEngine.ResolveRestoreTarget(startupState.TemporarySession, startupState, provider);

            var dNormal = PolicyEngine.OnStartup(startupState, Snap(ModeTarget("Normal")), provider, NowUtc);

            Assert.Equal("topup-restore-unsupported", dNormal.Reason);
            Assert.Null(startupState.TemporarySession);
            Assert.NotNull(dNormal.Target);
            Assert.True(dNormal.Target.Equals(expectedRestore));
            Assert.True(dNormal.Target.Equals(ModeTarget("Quick")));
            Assert.True(dNormal.StateChanged);
            Assert.True(startupState.DefaultProtection.Equals(ModeTarget("Storage")));

            var nullCurrentState = new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = ModeTarget("Storage"),
                DefaultMode = ChargeMode.Conservation,
                TemporarySession = new TemporaryTopUpSession
                {
                    StartedUtc = NowUtc,
                    DeadlineUtc = NowUtc.AddHours(1),
                    RestoreOnFull = true,
                    RestoreOnUnplug = true,
                    RestoreTargetSnapshot = ModeTarget("Quick")
                }
            };
            var nullCurrentSnap = new ChargeSnapshot { CurrentTarget = null, BlockWritesForUnknownState = false, IsAcOnline = true, Percent = 50 };
            var dNull = PolicyEngine.OnStartup(nullCurrentState, nullCurrentSnap, provider, NowUtc);
            Assert.Equal("topup-restore-unsupported", dNull.Reason);
            Assert.Null(nullCurrentState.TemporarySession);
            Assert.NotNull(dNull.Target);
            Assert.True(dNull.Target.Equals(ModeTarget("Quick")));

            var tickState = new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = ModeTarget("Storage"),
                TemporarySession = new TemporaryTopUpSession
                {
                    StartedUtc = NowUtc,
                    DeadlineUtc = NowUtc.AddHours(1),
                    RestoreOnFull = true,
                    RestoreOnUnplug = true,
                    RestoreTargetSnapshot = ModeTarget("Storage")
                }
            };
            var dTick = PolicyEngine.OnTick(tickState, Snap(ModeTarget("Normal")), ModeTarget("Normal"), provider, NowUtc);
            Assert.Equal("topup-timeout", dTick.Reason);
            Assert.Null(tickState.TemporarySession);
        }

        [Fact]
        public void ResolveRestoreTarget_PriorityAndCloningRules()
        {
            var provider = DefaultProvider();
            provider.RecommendedTarget = RangeTarget(40, 70);
            var state = new PolicyState { DefaultProtection = RangeTarget(50, 80) };
            var session = new TemporaryTopUpSession { RestoreTargetSnapshot = RangeTarget(60, 85) };

            var fromSession = PolicyEngine.ResolveRestoreTarget(session, state, provider);
            Assert.True(fromSession.Equals(RangeTarget(60, 85)));
            Assert.NotSame(session.RestoreTargetSnapshot, fromSession);

            session.RestoreTargetSnapshot = null;
            var fromDefault = PolicyEngine.ResolveRestoreTarget(session, state, provider);
            Assert.True(fromDefault.Equals(RangeTarget(50, 80)));
            Assert.NotSame(state.DefaultProtection, fromDefault);

            var narrowProvider = DefaultProvider();
            narrowProvider.RecommendedTarget = RangeTarget(40, 70);
            narrowProvider.SupportedPredicate = t => t != null && t.Kind == "range" && t.StartPercent >= 40 && t.StopPercent <= 72;
            session.RestoreTargetSnapshot = RangeTarget(60, 90);
            var fallbackRec = PolicyEngine.ResolveRestoreTarget(session, state, narrowProvider);
            Assert.NotNull(fallbackRec);
            Assert.True(fallbackRec.Equals(RangeTarget(40, 70)));
        }

        [Fact]
        public void PolicyEngine_NullGuardsAndLastExpectedNull_Handled()
        {
            var provider = DefaultProvider();
            Assert.Throws<ArgumentNullException>(() => PolicyEngine.OnStartup(null, Snap(ModeTarget("Normal")), provider, NowUtc));
            Assert.Throws<ArgumentNullException>(() => PolicyEngine.OnStartup(new PolicyState(), null, provider, NowUtc));
            Assert.Throws<ArgumentNullException>(() => PolicyEngine.OnStartup(new PolicyState(), Snap(ModeTarget("Normal")), null, NowUtc));
            Assert.Throws<ArgumentNullException>(() => PolicyEngine.OnTick(null, Snap(ModeTarget("Normal")), null, provider, NowUtc));
            Assert.Throws<ArgumentNullException>(() => PolicyEngine.OnTick(new PolicyState(), null, null, provider, NowUtc));
            Assert.Throws<ArgumentNullException>(() => PolicyEngine.OnTick(new PolicyState(), Snap(ModeTarget("Normal")), null, null, NowUtc));
            Assert.Throws<ArgumentNullException>(() => PolicyEngine.OnSetProtection(new PolicyState(), null, Snap(ModeTarget("Normal")), provider, NowUtc));

            var tickNoExpected = PolicyEngine.OnTick(new PolicyState { HasUserPreference = true, DefaultProtection = ModeTarget("Storage") }, Snap(ModeTarget("Storage")), null, provider, NowUtc);
            Assert.Equal("steady", tickNoExpected.Reason);
            Assert.Null(tickNoExpected.Target);

            var nullDefaultState = new PolicyState();
            var nullDefaultTick = PolicyEngine.OnTick(nullDefaultState, Snap(ModeTarget("Normal")), null, provider, NowUtc);
            Assert.NotNull(nullDefaultState.DefaultProtection);
            Assert.True(nullDefaultState.DefaultProtection.Equals(ModeTarget("Storage")));
            Assert.True(nullDefaultTick.Target.Equals(ModeTarget("Storage")));
            Assert.True(nullDefaultTick.StateChanged);
        }

        [Fact]
        public void OnSetProtection_SetsPreferenceAndClearsTopUp_AlreadyInModeStillPersists()
        {
            var provider = DefaultProvider();
            var state = MakeTopUpState();
            var decision = PolicyEngine.OnSetProtection(state, ModeTarget("Normal"), Snap(ModeTarget("Normal")), provider, NowUtc);

            Assert.Null(state.TemporarySession);
            Assert.True(state.DefaultProtection.Equals(ModeTarget("Normal")));
            Assert.Equal(ChargeMode.Normal, state.DefaultMode);
            Assert.Null(decision.Target);
            Assert.Equal("manual-already", decision.Reason);
            Assert.True(decision.StateChanged);
            Assert.Equal(NowUtc, state.UpdatedAtUtc);

            var state2 = MakeTopUpState();
            var d2 = PolicyEngine.OnSetProtection(state2, ModeTarget("Normal"), Snap(ModeTarget("Storage")), provider, NowUtc);
            Assert.True(d2.Target.Equals(ModeTarget("Normal")));
            Assert.Equal("manual", d2.Reason);
            Assert.True(d2.StateChanged);

            var unsupportedProvider = DefaultProvider();
            unsupportedProvider.SupportedPredicate = t => t != null && t.Kind == "range";
            var untouched = MakeTopUpState();
            Assert.Throws<ArgumentException>(() => PolicyEngine.OnSetProtection(untouched, ModeTarget("Quick"), Snap(ModeTarget("Storage")), unsupportedProvider, NowUtc));
            Assert.True(untouched.DefaultProtection.Equals(ModeTarget("Storage")));
            Assert.NotNull(untouched.TemporarySession);
        }

        [Fact]
        public void OnStartTopUp_RejectsInvalidDuration()
        {
            var provider = DefaultProvider();
            provider.FullTarget = ModeTarget("Normal");
            Assert.Throws<ArgumentOutOfRangeException>(() => PolicyEngine.OnStartTopUp(new PolicyState(), TimeSpan.Zero, true, true, Snap(ModeTarget("Storage")), provider, NowUtc));
            Assert.Throws<ArgumentOutOfRangeException>(() => PolicyEngine.OnStartTopUp(new PolicyState(), TimeSpan.FromHours(-1), true, true, Snap(ModeTarget("Storage")), provider, NowUtc));
            Assert.Throws<ArgumentOutOfRangeException>(() => PolicyEngine.OnStartTopUp(new PolicyState(), TimeSpan.FromHours(24.5), true, true, Snap(ModeTarget("Storage")), provider, NowUtc));

            var okState = new PolicyState();
            var ok = PolicyEngine.OnStartTopUp(okState, TimeSpan.FromHours(24), true, true, Snap(ModeTarget("Storage")), provider, NowUtc);
            Assert.True(ok.Target.Equals(ModeTarget("Normal")));
        }

        [Fact]
        public void OnStartTopUp_FromConservation_TargetsNormalAndCreatesSession()
        {
            var provider = DefaultProvider();
            provider.FullTarget = ModeTarget("Normal");
            var state = MakePreferenceState(ModeTarget("Storage"));
            var duration = TimeSpan.FromHours(2);
            var decision = PolicyEngine.OnStartTopUp(state, duration, false, true, Snap(ModeTarget("Storage")), provider, NowUtc);

            Assert.True(decision.Target.Equals(ModeTarget("Normal")));
            Assert.Equal("topup-start", decision.Reason);
            Assert.True(decision.StateChanged);
            Assert.NotNull(state.TemporarySession);
            Assert.False(state.TemporarySession.RestoreOnFull);
            Assert.True(state.TemporarySession.RestoreOnUnplug);
            Assert.Equal(NowUtc, state.TemporarySession.StartedUtc);
            Assert.Equal(NowUtc.Add(duration), state.TemporarySession.DeadlineUtc);
            Assert.True(state.TemporarySession.RestoreTargetSnapshot.Equals(ModeTarget("Storage")));
            Assert.NotSame(state.DefaultProtection, state.TemporarySession.RestoreTargetSnapshot);
        }

        [Fact]
        public void OnStartTopUp_WhenAlreadyNormal_StillPersistsSession()
        {
            var provider = DefaultProvider();
            provider.FullTarget = ModeTarget("Normal");
            var state = MakePreferenceState(ModeTarget("Storage"));
            var decision = PolicyEngine.OnStartTopUp(state, TimeSpan.FromHours(1), true, true, Snap(ModeTarget("Normal")), provider, NowUtc);

            Assert.Null(decision.Target);
            Assert.Equal("topup-start-already", decision.Reason);
            Assert.True(decision.StateChanged);
            Assert.NotNull(state.TemporarySession);
        }

        [Fact]
        public void OnTick_TopUpRestoreRulesAndPrecedence()
        {
            var provider = DefaultProvider();
            provider.FullTarget = ModeTarget("Normal");
            var expected = ModeTarget("Normal");

            var full99 = MakeTopUpState(defaultTarget: ModeTarget("Storage"));
            var dFull99 = PolicyEngine.OnTick(full99, Snap(ModeTarget("Normal"), true, 99), expected, provider, NowUtc);
            Assert.Null(full99.TemporarySession);
            Assert.True(dFull99.Target.Equals(ModeTarget("Storage")));
            Assert.Equal("topup-full", dFull99.Reason);
            Assert.True(dFull99.StateChanged);

            var pct98 = MakeTopUpState(defaultTarget: ModeTarget("Storage"));
            var dPct98 = PolicyEngine.OnTick(pct98, Snap(ModeTarget("Normal"), true, 98), expected, provider, NowUtc);
            Assert.NotNull(pct98.TemporarySession);
            Assert.Null(dPct98.Target);
            Assert.Equal("topup-active", dPct98.Reason);
            Assert.False(dPct98.StateChanged);

            var rapidDefaultFull = MakeTopUpState(defaultTarget: ModeTarget("Quick"));
            var dRapidFull = PolicyEngine.OnTick(rapidDefaultFull, Snap(ModeTarget("Normal"), true, 99), expected, provider, NowUtc);
            Assert.True(dRapidFull.Target.Equals(ModeTarget("Quick")));

            var rapidDefaultTimeout = MakeTopUpState(duration: TimeSpan.FromMinutes(5), defaultTarget: ModeTarget("Quick"));
            var dRapidTimeout = PolicyEngine.OnTick(rapidDefaultTimeout, Snap(ModeTarget("Normal"), true, 50), expected, provider, NowUtc.AddMinutes(10));
            Assert.True(dRapidTimeout.Target.Equals(ModeTarget("Quick")));
            Assert.Equal("topup-timeout", dRapidTimeout.Reason);

            var noFullRestore = MakeTopUpState(restoreOnFull: false, defaultTarget: ModeTarget("Storage"));
            var dNoFull = PolicyEngine.OnTick(noFullRestore, Snap(ModeTarget("Normal"), true, 100), expected, provider, NowUtc);
            Assert.NotNull(noFullRestore.TemporarySession);
            Assert.Equal("topup-active", dNoFull.Reason);

            var noUnplugRestore = MakeTopUpState(restoreOnUnplug: false, defaultTarget: ModeTarget("Storage"));
            var dNoUnplug = PolicyEngine.OnTick(noUnplugRestore, Snap(ModeTarget("Normal"), false, 50), expected, provider, NowUtc);
            Assert.NotNull(noUnplugRestore.TemporarySession);
            Assert.Equal("topup-active", dNoUnplug.Reason);

            var unknownAcNoUnplug = MakeTopUpState(restoreOnUnplug: true, defaultTarget: ModeTarget("Storage"));
            var dNullAc = PolicyEngine.OnTick(unknownAcNoUnplug, new ChargeSnapshot { CurrentTarget = ModeTarget("Normal"), IsAcOnline = null, Percent = 50 }, expected, provider, NowUtc);
            Assert.Equal("topup-active", dNullAc.Reason);
            Assert.NotNull(unknownAcNoUnplug.TemporarySession);

            var unplugRestore = MakeTopUpState(restoreOnUnplug: true, defaultTarget: ModeTarget("Storage"));
            var dUnplug = PolicyEngine.OnTick(unplugRestore, Snap(ModeTarget("Normal"), false, 50), expected, provider, NowUtc);
            Assert.Null(unplugRestore.TemporarySession);
            Assert.Equal("topup-unplug", dUnplug.Reason);
            Assert.True(dUnplug.Target.Equals(ModeTarget("Storage")));

            var timeoutAndUnplug = MakeTopUpState(duration: TimeSpan.FromMinutes(5), restoreOnUnplug: true, defaultTarget: ModeTarget("Storage"));
            var dTimeoutFirst = PolicyEngine.OnTick(timeoutAndUnplug, Snap(ModeTarget("Normal"), false, 50), expected, provider, NowUtc.AddMinutes(10));
            Assert.Equal("topup-timeout", dTimeoutFirst.Reason);

            var unplugAndFull = MakeTopUpState(restoreOnFull: true, restoreOnUnplug: true, defaultTarget: ModeTarget("Storage"));
            var dUnplugFirst = PolicyEngine.OnTick(unplugAndFull, Snap(ModeTarget("Normal"), false, 100), expected, provider, NowUtc);
            Assert.Equal("topup-unplug", dUnplugFirst.Reason);

            var sleepState = MakePreferenceState(ModeTarget("Storage"));
            PolicyEngine.OnStartTopUp(sleepState, TimeSpan.FromHours(1), true, true, Snap(ModeTarget("Normal")), provider, NowUtc);
            var dAfterSleep = PolicyEngine.OnTick(sleepState, Snap(ModeTarget("Normal"), true, 100), expected, provider, NowUtc.AddHours(3));
            Assert.Equal("topup-timeout", dAfterSleep.Reason);
            Assert.Null(sleepState.TemporarySession);
            Assert.True(dAfterSleep.Target.Equals(ModeTarget("Storage")));

            var keepState = MakeTopUpState(defaultTarget: ModeTarget("Storage"));
            var dKeep = PolicyEngine.OnTick(keepState, Snap(ModeTarget("Storage"), true, 50), ModeTarget("Storage"), provider, NowUtc);
            Assert.True(dKeep.Target.Equals(ModeTarget("Normal")));
            Assert.Equal("topup-keep", dKeep.Reason);

            var nullFullDuringSession = MakeTopUpState(defaultTarget: ModeTarget("Storage"));
            var nullFullProvider = DefaultProvider();
            nullFullProvider.FullTarget = null;
            var dNullFull = PolicyEngine.OnTick(nullFullDuringSession, Snap(ModeTarget("Normal"), true, 50), expected, nullFullProvider, NowUtc);
            Assert.Equal("topup-timeout", dNullFull.Reason);
            Assert.Null(nullFullDuringSession.TemporarySession);
            Assert.True(dNullFull.Target.Equals(ModeTarget("Storage")));
        }

        [Fact]
        public void OnTick_UnknownHardwareMode_NeverWrites()
        {
            var provider = DefaultProvider();
            var withSession = MakeTopUpState();
            var unknownSnap = new ChargeSnapshot { CurrentTarget = null, BlockWritesForUnknownState = true, IsAcOnline = true, Percent = 50 };
            var d1 = PolicyEngine.OnTick(withSession, unknownSnap, ModeTarget("Normal"), provider, NowUtc);
            Assert.Null(d1.Target);
            Assert.Equal("mode-unknown", d1.Reason);
            Assert.False(d1.StateChanged);
            Assert.NotNull(withSession.TemporarySession);

            var noSession = MakePreferenceState(ModeTarget("Storage"));
            var d2 = PolicyEngine.OnTick(noSession, unknownSnap, ModeTarget("Normal"), provider, NowUtc);
            Assert.Null(d2.Target);
            Assert.Equal("mode-unknown", d2.Reason);
        }

        [Fact]
        public void OnCancelTopUp_RestoresDefault()
        {
            var provider = DefaultProvider();
            var state = MakeTopUpState(defaultTarget: ModeTarget("Storage"));
            var decision = PolicyEngine.OnCancelTopUp(state, Snap(ModeTarget("Normal")), provider, NowUtc);

            Assert.Null(state.TemporarySession);
            Assert.Equal("topup-cancel", decision.Reason);
            Assert.True(decision.Target.Equals(ModeTarget("Storage")));
            Assert.True(decision.StateChanged);

            var alreadyThere = MakeTopUpState(defaultTarget: ModeTarget("Storage"));
            var dAlready = PolicyEngine.OnCancelTopUp(alreadyThere, Snap(ModeTarget("Storage")), provider, NowUtc);
            Assert.Null(dAlready.Target);
            Assert.Equal("topup-cancel", dAlready.Reason);
        }

        [Fact]
        public void ManualCommands_WhenSnapshotModeUnknown_DoNotWriteOrMutateState()
        {
            var provider = DefaultProvider();
            var unknownSnap = new ChargeSnapshot { CurrentTarget = null, BlockWritesForUnknownState = true };

            var manualState = MakePreferenceState(ModeTarget("Storage"));
            var dManual = PolicyEngine.OnSetProtection(manualState, ModeTarget("Normal"), unknownSnap, provider, NowUtc);
            Assert.Null(dManual.Target);
            Assert.Equal("mode-unknown", dManual.Reason);
            Assert.False(dManual.StateChanged);
            Assert.True(manualState.DefaultProtection.Equals(ModeTarget("Storage")));

            var startState = MakePreferenceState(ModeTarget("Storage"));
            var dStart = PolicyEngine.OnStartTopUp(startState, TimeSpan.FromHours(1), true, true, unknownSnap, provider, NowUtc);
            Assert.Null(dStart.Target);
            Assert.Equal("mode-unknown", dStart.Reason);
            Assert.False(dStart.StateChanged);
            Assert.Null(startState.TemporarySession);

            var cancelState = MakeTopUpState();
            var dCancel = PolicyEngine.OnCancelTopUp(cancelState, unknownSnap, provider, NowUtc);
            Assert.Null(dCancel.Target);
            Assert.Equal("mode-unknown", dCancel.Reason);
            Assert.False(dCancel.StateChanged);
            Assert.NotNull(cancelState.TemporarySession);

            var readOnly = DefaultProvider();
            readOnly.IsControlAvailable = false;
            var dRoManual = PolicyEngine.OnSetProtection(MakePreferenceState(ModeTarget("Storage")), ModeTarget("Normal"), Snap(ModeTarget("Storage")), readOnly, NowUtc);
            Assert.Null(dRoManual.Target);
            Assert.Equal("mode-unknown", dRoManual.Reason);
            Assert.False(dRoManual.StateChanged);
        }

        [Fact]
        public void OnUpdateTopUpSettings_WhenIdle_UpdatesDefaultsWithoutHardwareTarget()
        {
            var state = new PolicyState { DefaultRestoreOnFull = true, DefaultRestoreOnUnplug = true };
            var d = PolicyEngine.OnUpdateTopUpSettings(state, 60, false, true, NowUtc);

            Assert.Null(d.Target);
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

            Assert.Null(d.Target);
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
            Assert.Null(d.Target);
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
            original.LanguagePreference = "en-US";

            var clone = PolicyEngine.CloneState(original);
            clone.ThemeName = "dark";
            clone.TopUpDurationMinutes = 180;
            clone.TemporarySession.RestoreOnFull = false;

            Assert.Equal("light", original.ThemeName);
            Assert.Equal(60, original.TopUpDurationMinutes);
            Assert.False(original.DefaultRestoreOnFull);
            Assert.False(original.DefaultRestoreOnUnplug);
            Assert.True(original.TemporarySession.RestoreOnFull);
            Assert.Equal("en-US", clone.LanguagePreference);
        }

        [Fact]
        public void OnStartTopUp_WhenAlreadyActive_PreservesDeadlineFlagsAndDoesNotRestart()
        {
            var provider = DefaultProvider();
            provider.FullTarget = ModeTarget("Normal");
            var state = MakePreferenceState(ModeTarget("Storage"));
            PolicyEngine.OnStartTopUp(state, TimeSpan.FromHours(1), false, true, Snap(ModeTarget("Storage")), provider, NowUtc);
            var originalDeadline = state.TemporarySession.DeadlineUtc;

            var later = NowUtc.AddMinutes(15);
            var d = PolicyEngine.OnStartTopUp(state, TimeSpan.FromHours(3), true, false, Snap(ModeTarget("Normal")), provider, later);

            Assert.Null(d.Target);
            Assert.False(d.StateChanged);
            Assert.Equal("topup-already-active", d.Reason);
            Assert.Equal(originalDeadline, state.TemporarySession.DeadlineUtc);
            Assert.False(state.TemporarySession.RestoreOnFull);
            Assert.True(state.TemporarySession.RestoreOnUnplug);
        }

        private static FakeProvider DefaultProvider()
        {
            return new FakeProvider
            {
                RecommendedTarget = ModeTarget("Storage"),
                FullTarget = ModeTarget("Normal")
            };
        }

        private static PolicyState MakePreferenceState(ProtectionTarget defaultTarget)
        {
            return new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = defaultTarget?.Clone(),
                DefaultMode = ChargeMode.Conservation
            };
        }

        private static PolicyState MakeTopUpState(TimeSpan? duration = null, bool restoreOnFull = true, bool restoreOnUnplug = true, ProtectionTarget defaultTarget = null)
        {
            var def = defaultTarget ?? ModeTarget("Storage");
            var state = new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = def.Clone(),
                DefaultMode = ChargeMode.Conservation
            };
            var d = duration ?? TimeSpan.FromHours(1);
            state.TemporarySession = new TemporaryTopUpSession
            {
                StartedUtc = NowUtc,
                DeadlineUtc = NowUtc.Add(d),
                RestoreOnFull = restoreOnFull,
                RestoreOnUnplug = restoreOnUnplug,
                RestoreTargetSnapshot = def.Clone()
            };
            return state;
        }

        private static ChargeSnapshot Snap(ProtectionTarget current, bool ac = true, int? percent = 50)
        {
            return new ChargeSnapshot { CurrentTarget = current?.Clone(), IsAcOnline = ac, Percent = percent };
        }

        private static ProtectionTarget ModeTarget(string id)
        {
            return new ProtectionTarget { Kind = "mode", OptionId = id };
        }

        private static ProtectionTarget StopTarget(int stop)
        {
            return new ProtectionTarget { Kind = "stop", StopPercent = stop };
        }

        private static ProtectionTarget RangeTarget(int start, int stop)
        {
            return new ProtectionTarget { Kind = "range", StartPercent = start, StopPercent = stop };
        }
    }
}
