using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TopUpGuard.Battery;
using TopUpGuard.Control;
using TopUpGuard.Diagnostics;
using TopUpGuard.Localization;
using TopUpGuard.Policy;
using TopUpGuard.Service;
using TopUpGuard.Tests.Fakes;
using TopUpGuard.UI;
using Xunit;

namespace TopUpGuard.Tests
{
    public sealed class BatteryCoordinatorTests : IDisposable
    {
        private readonly List<string> _dirs = new List<string>();
        private static readonly DateTimeOffset FixedNow = new DateTimeOffset(2026, 12, 30, 4, 0, 0, TimeSpan.Zero);

        [Fact]
        public async Task Initialize_FirstRun_DoesNotWriteHardware_AdoptsCurrent()
        {
            var file = NextFile();
            var fake = NewLenovoFake(ModeTarget("Normal"));
            var c = NewCoordinator(fake, file);

            await c.InitializeAsync();

            Assert.Empty(fake.AppliedTargets);
            Assert.True(ModeTarget("Normal").Equals(c.LastSnapshot.CurrentTarget));
            Assert.True(c.State.HasUserPreference);
            Assert.True(c.State.DefaultProtection.Equals(ModeTarget("Normal")));
            Assert.Equal("adopt-current", c.LastDecision.Reason);
        }

        [Fact]
        public async Task Startup_ReconcilesExpiredTemporarySessionToDefault()
        {
            var file = NextFile();
            new StateStore(file).Save(new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = ModeTarget("Storage"),
                DefaultMode = ChargeMode.Conservation,
                TemporarySession = new TemporaryTopUpSession
                {
                    StartedUtc = FixedNow.AddHours(-3),
                    DeadlineUtc = FixedNow.AddHours(-1),
                    RestoreTargetSnapshot = null
                }
            });

            var fake = NewLenovoFake(ModeTarget("Normal"));
            var clockNow = FixedNow;
            var c = NewCoordinator(fake, file, clock: () => clockNow);

            await c.InitializeAsync();

            Assert.Single(fake.AppliedTargets);
            Assert.True(ModeTarget("Storage").Equals(fake.AppliedTargets[0]));
            Assert.True(ModeTarget("Storage").Equals(c.LastSnapshot.CurrentTarget));
            Assert.Null(c.State.TemporarySession);
            Assert.Null(new StateStore(file).Load().TemporarySession);
        }

        [Fact]
        public async Task Tick_WhenPreviousTickStillRunning_SkipsWithoutConcurrentCalls()
        {
            var file = NextFile();
            var inner = NewLenovoFake(ModeTarget("Normal"));
            var fake = new GateProvider(inner)
            {
                ReadEntered = new ManualResetEventSlim(false),
                ReleaseRead = new ManualResetEventSlim(false)
            };
            var c = NewCoordinator(fake, file);

            var t1 = c.TickAsync();
            Assert.True(fake.ReadEntered.Wait(TimeSpan.FromSeconds(2)));

            var t2 = c.TickAsync();
            var completedSecond = await Task.WhenAny(t2, Task.Delay(TimeSpan.FromSeconds(1)));
            Assert.Same(t2, completedSecond);
            await t2;
            Assert.Empty(inner.AppliedTargets);
            Assert.Equal(1, fake.MaxConcurrentReads);

            fake.ReleaseRead.Set();
            var firstDone = await Task.WhenAny(t1, Task.Delay(TimeSpan.FromSeconds(5)));
            Assert.Same(t1, firstDone);
            Assert.Equal(1, fake.MaxConcurrentReads);
        }

        [Fact]
        public async Task TopUpFlow_StartThenReachFull_RestoresConservationOnce()
        {
            var file = NextFile();
            new StateStore(file).Save(new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = ModeTarget("Storage"),
                DefaultMode = ChargeMode.Conservation
            });
            var fake = NewLenovoFake(ModeTarget("Normal"), percent: 50);
            var c = NewCoordinator(fake, file);

            await c.InitializeAsync();
            await c.RequestStartTopUpAsync(TimeSpan.FromHours(2), true, true);
            Assert.True(ModeTarget("Normal").Equals(c.LastSnapshot.CurrentTarget));
            Assert.NotNull(c.State.TemporarySession);

            fake.Snapshot.Percent = 99;
            await c.TickAsync();
            Assert.True(ModeTarget("Storage").Equals(c.LastSnapshot.CurrentTarget));
            Assert.Null(c.State.TemporarySession);

            await c.TickAsync();
            Assert.Equal(new[] { ModeTarget("Storage"), ModeTarget("Normal"), ModeTarget("Storage") }, fake.AppliedTargets);
        }

        [Fact]
        public async Task Tick_ExternalChangeDuringTopUp_CancelsSessionAndDoesNotFight()
        {
            var file = NextFile();
            new StateStore(file).Save(new PolicyState { RespectExternalModeChange = true });
            var logDir = Path.Combine(Path.GetDirectoryName(file), "logs");
            var fake = NewLenovoFake(ModeTarget("Normal"));
            var c = NewCoordinator(fake, file, logDir: logDir);

            await c.InitializeAsync();
            await c.RequestStartTopUpAsync(TimeSpan.FromHours(2), true, true);
            Assert.NotNull(c.State.TemporarySession);
            var writesBeforeExternal = fake.AppliedTargets.Count;

            fake.Snapshot.CurrentTarget = ModeTarget("Quick");
            await c.TickAsync();

            Assert.Equal(writesBeforeExternal, fake.AppliedTargets.Count);
            Assert.Null(c.State.TemporarySession);
            Assert.True(c.State.DefaultProtection.Equals(ModeTarget("Quick")));
            Assert.Equal(ChargeMode.RapidCharge, c.State.DefaultMode);
            Assert.Equal("external-change", c.LastDecision.Reason);
            Assert.Equal(c.Localizer.T("StatusExternalAdopted"), c.StatusNotice);

            await c.TickAsync();
            Assert.Equal(writesBeforeExternal, fake.AppliedTargets.Count);

            var logFiles = Directory.GetFiles(logDir, "battery-care-*.log");
            Assert.Single(logFiles);
            Assert.Contains("external-change", File.ReadAllText(logFiles[0]));
        }

        [Fact]
        public async Task AutoWriteFailure_WithinCooldown_SkipsSameTargetAutoWrite()
        {
            FakeProvider fake = null;
            var clock = new ClockBox(FixedNow);
            var c = await CreateCooldownFailedCoordinator(clock, (f) => { fake = f; });

            clock.Advance(TimeSpan.FromMinutes(1));
            await c.TickAsync();

            Assert.Single(fake.AppliedTargets);
            Assert.Equal("cooldown-skip", c.LastDecision.Reason);
            Assert.True(ModeTarget("Normal").Equals(c.LastSnapshot.CurrentTarget));
        }

        [Fact]
        public async Task AutoWriteCooldown_AfterTwoMinutes_AllowsRetry_AndManualBypassesCooldown()
        {
            FakeProvider fake1 = null;
            var clock1 = new ClockBox(FixedNow);
            var c1 = await CreateCooldownFailedCoordinator(clock1, (f) => { fake1 = f; });
            fake1.ApplyException = null;

            clock1.Advance(TopUpGuard.Service.BatteryCoordinator.AutoFailureCooldown + TimeSpan.FromSeconds(1));
            await c1.TickAsync();

            Assert.Equal(new[] { ModeTarget("Storage"), ModeTarget("Storage") }, fake1.AppliedTargets);
            Assert.True(ModeTarget("Storage").Equals(fake1.Snapshot.CurrentTarget));
            Assert.Null(c1.LastError);
            Assert.False(c1.IsInCooldown);

            FakeProvider fake2 = null;
            var clock2 = new ClockBox(FixedNow);
            var c2 = await CreateCooldownFailedCoordinator(clock2, (f) => { fake2 = f; });
            fake2.ApplyException = null;
            Assert.True(c2.IsInCooldown);

            await c2.RequestApplyTargetAsync(ModeTarget("Storage"));

            Assert.Equal(new[] { ModeTarget("Storage"), ModeTarget("Storage") }, fake2.AppliedTargets);
            Assert.True(ModeTarget("Storage").Equals(fake2.Snapshot.CurrentTarget));
            Assert.Null(c2.LastError);
        }

        [Fact]
        public async Task RapidManualRequests_DropsStaleQueuedCommands_KeepsLatest()
        {
            var file = NextFile();
            var inner = NewLenovoFake(ModeTarget("Quick"));
            var fake = new GateProvider(inner);
            var c = NewCoordinator(fake, file);
            await c.InitializeAsync();

            fake.BlockFirstWrite = true;
            var t1 = c.RequestApplyTargetAsync(ModeTarget("Storage"));
            Assert.True(fake.WriteStarted.Wait(TimeSpan.FromSeconds(2)));

            var t2 = c.RequestApplyTargetAsync(ModeTarget("Normal"));
            var t3 = c.RequestApplyTargetAsync(ModeTarget("Quick"));

            fake.ReleaseFirstWrite.Set();
            var all = Task.WhenAll(t1, t2, t3);
            var done = await Task.WhenAny(all, Task.Delay(TimeSpan.FromSeconds(5)));
            Assert.Same(all, done);
            await all;

            Assert.Equal(new[] { ModeTarget("Storage"), ModeTarget("Quick") }, fake.GetWriteCalls());
            Assert.True(ModeTarget("Quick").Equals(fake.Snapshot.CurrentTarget));
            Assert.True(c.State.DefaultProtection.Equals(ModeTarget("Quick")));
        }

        [Fact]
        public async Task SlowCancelThenRapidManual_LastIntentWinsWithoutInversion()
        {
            var file = NextFile();
            new StateStore(file).Save(new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = ModeTarget("Storage"),
                DefaultMode = ChargeMode.Conservation
            });
            var inner = NewLenovoFake(ModeTarget("Storage"));
            var fake = new GateProvider(inner);
            var c = NewCoordinator(fake, file);
            await c.InitializeAsync();
            await c.RequestStartTopUpAsync(TimeSpan.FromHours(2), true, true);
            Assert.NotNull(c.State.TemporarySession);

            fake.BlockNextWriteOnce = true;
            var cancelTask = c.RequestCancelTopUpAsync();
            Assert.True(fake.WriteStarted.Wait(TimeSpan.FromSeconds(2)));

            var manualTask = c.RequestApplyTargetAsync(ModeTarget("Quick"));
            fake.ReleaseFirstWrite.Set();
            var all = Task.WhenAll(cancelTask, manualTask);
            Assert.Same(all, await Task.WhenAny(all, Task.Delay(TimeSpan.FromSeconds(5))));
            await all;

            Assert.Null(c.State.TemporarySession);
            Assert.True(c.State.DefaultProtection.Equals(ModeTarget("Quick")));
            Assert.True(ModeTarget("Quick").Equals(fake.Snapshot.CurrentTarget));
            Assert.True(ModeTarget("Quick").Equals(fake.GetWriteCalls().Last()));
        }

        [Fact]
        public async Task FailedTopUpStart_DoesNotCommitOrPersistActiveSession()
        {
            var file = NextFile();
            var fake = NewLenovoFake(ModeTarget("Storage"));
            var store = new StateStore(file);
            var c = NewCoordinator(fake, file, store: store);

            await c.InitializeAsync();
            fake.FailAppliesRemaining = 1;
            await c.RequestStartTopUpAsync(TimeSpan.FromHours(2), true, true);

            Assert.Null(c.State.TemporarySession);
            Assert.Null(store.Load().TemporarySession);
            Assert.NotNull(c.LastError);
            Assert.True(ModeTarget("Storage").Equals(fake.Snapshot.CurrentTarget));
            Assert.NotEqual(System.Drawing.Color.DarkOrange, TopUpGuard.UI.TrayIconRenderer.AccentFor(c.LastSnapshot, c.State, DateTimeOffset.UtcNow));
        }

        [Fact]
        public async Task FailedCancelTopUp_DoesNotCommitClearedSession()
        {
            var file = NextFile();
            var fake = NewLenovoFake(ModeTarget("Storage"));
            var store = new StateStore(file);
            var c = NewCoordinator(fake, file, store: store);

            await c.InitializeAsync();
            await c.RequestStartTopUpAsync(TimeSpan.FromHours(2), true, true);
            Assert.NotNull(c.State.TemporarySession);

            fake.FailAppliesRemaining = 1;
            await c.RequestCancelTopUpAsync();

            Assert.NotNull(c.State.TemporarySession);
            Assert.NotNull(store.Load().TemporarySession);
            Assert.NotNull(c.LastError);
            Assert.True(ModeTarget("Normal").Equals(c.LastSnapshot.CurrentTarget));
        }

        [Fact]
        public async Task FailedSetProtection_DoesNotPersistUnconfirmedDefaultProtection()
        {
            var file = NextFile();
            new StateStore(file).Save(new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = ModeTarget("Storage"),
                DefaultMode = ChargeMode.Conservation
            });
            var fake = NewLenovoFake(ModeTarget("Storage"));
            var store = new StateStore(file);
            var c = NewCoordinator(fake, file, store: store);

            await c.InitializeAsync();
            fake.FailAppliesRemaining = 1;
            await c.RequestApplyTargetAsync(ModeTarget("Quick"));

            Assert.True(ModeTarget("Storage").Equals(c.State.DefaultProtection));
            Assert.True(ModeTarget("Storage").Equals(store.Load().DefaultProtection));
            Assert.True(ModeTarget("Storage").Equals(fake.Snapshot.CurrentTarget));
            Assert.NotNull(c.LastError);
        }

        [Fact]
        public async Task ManualApplyTarget_UpdatesDefaultProtectionAndClearsSession()
        {
            var file = NextFile();
            var fake = NewLenovoFake(ModeTarget("Storage"));
            var store = new StateStore(file);
            var c = NewCoordinator(fake, file, store: store);

            await c.InitializeAsync();
            await c.RequestStartTopUpAsync(TimeSpan.FromHours(2), true, true);
            Assert.NotNull(c.State.TemporarySession);

            var range = new ProtectionTarget { Kind = "range", StartPercent = 50, StopPercent = 85 };
            fake.SupportedPredicate = t => t != null;
            await c.RequestApplyTargetAsync(range);

            Assert.True(range.Equals(c.State.DefaultProtection));
            Assert.True(range.Equals(store.Load().DefaultProtection));
            Assert.Null(c.State.TemporarySession);
            Assert.Null(store.Load().TemporarySession);
            Assert.True(c.State.HasUserPreference);
            Assert.True(range.Equals(c.LastSnapshot.CurrentTarget));
        }

        [Fact]
        public async Task StateProperty_ReturnedSnapshot_DoesNotMutateWhenLaterOperationsRun()
        {
            var file = NextFile();
            var fake = NewLenovoFake(ModeTarget("Storage"));
            var c = NewCoordinator(fake, file);

            await c.InitializeAsync();
            var snapshotBefore = c.State;
            Assert.Null(snapshotBefore.TemporarySession);

            await c.RequestStartTopUpAsync(TimeSpan.FromHours(2), true, true);

            Assert.Null(snapshotBefore.TemporarySession);
            Assert.NotNull(c.State.TemporarySession);
            Assert.NotSame(snapshotBefore.DefaultProtection, c.State.DefaultProtection);
        }

        [Fact]
        public async Task Startup_WhenFirstReadUnknown_DoesNotCorruptBaselineOrDefaultMode()
        {
            var file = NextFile();
            new StateStore(file).Save(new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = ModeTarget("Storage"),
                DefaultMode = ChargeMode.Conservation
            });
            var fake = NewLenovoFake(ModeTarget("Normal"));
            fake.Snapshot.BlockWritesForUnknownState = true;
            var c = NewCoordinator(fake, file);

            await c.InitializeAsync();
            Assert.Equal("mode-unknown", c.LastDecision.Reason);

            fake.Snapshot.BlockWritesForUnknownState = false;
            await c.TickAsync();

            Assert.True(ModeTarget("Storage").Equals(c.State.DefaultProtection));
            Assert.Equal(ChargeMode.Conservation, c.State.DefaultMode);
            Assert.NotEqual("external-change", c.LastDecision.Reason);
            Assert.NotEqual("mode-unknown", c.LastDecision.Reason);
        }

        [Fact]
        public async Task ReadFailure_ThenExternalChangeDuringOutage_IsDetectedAsExternalChange()
        {
            var file = NextFile();
            new StateStore(file).Save(new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = ModeTarget("Storage"),
                RespectExternalModeChange = true
            });
            var fake = NewLenovoFake(ModeTarget("Storage"));
            var c = NewCoordinator(fake, file);

            await c.InitializeAsync();
            Assert.Empty(fake.AppliedTargets);

            fake.Snapshot.CurrentTarget = ModeTarget("Normal");
            fake.ReadException = new BatteryControlException("simulated read failure");
            await c.TickAsync();
            Assert.NotNull(c.LastError);
            Assert.Null(c.LastDecision.Target);

            fake.ReadException = null;
            await c.TickAsync();

            Assert.Equal("external-change", c.LastDecision.Reason);
            Assert.True(ModeTarget("Normal").Equals(c.State.DefaultProtection));
            Assert.Empty(fake.AppliedTargets);
        }

        [Fact]
        public async Task ManualRequest_WhenSnapshotModeUnknown_BlocksHardwareWrite()
        {
            var file = NextFile();
            var fake = NewLenovoFake(ModeTarget("Storage"));
            var c = NewCoordinator(fake, file);

            await c.InitializeAsync();
            fake.Snapshot.BlockWritesForUnknownState = true;
            fake.Snapshot.CurrentTarget = null;

            await c.RequestApplyTargetAsync(ModeTarget("Normal"));
            await c.RequestStartTopUpAsync(TimeSpan.FromHours(1), true, true);

            Assert.Empty(fake.AppliedTargets);
            Assert.Null(c.State.TemporarySession);
            Assert.True(ModeTarget("Storage").Equals(c.State.DefaultProtection));
        }

        [Fact]
        public async Task UpdateThemeAndTopUpSettings_DoNotWriteHardware_AndPersist()
        {
            var file = NextFile();
            var fake = NewLenovoFake(ModeTarget("Storage"));
            var store = new StateStore(file);
            var c = NewCoordinator(fake, file, store: store);
            var updates = 0;
            c.StateUpdated += (s, e) => updates++;

            await c.InitializeAsync();
            Assert.True(await c.UpdateThemeAsync("light"));
            Assert.True(await c.UpdateTopUpSettingsAsync(60, false, true));

            Assert.Empty(fake.AppliedTargets);
            Assert.Equal("light", c.State.ThemeName);
            Assert.Equal(60, c.State.TopUpDurationMinutes);
            Assert.False(c.State.DefaultRestoreOnFull);
            var reloaded = store.Load();
            Assert.Equal("light", reloaded.ThemeName);
            Assert.Equal(60, reloaded.TopUpDurationMinutes);
            Assert.True(updates >= 2);

            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => c.UpdateThemeAsync("neon"));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => c.UpdateTopUpSettingsAsync(0, true, true));
        }

        [Fact]
        public async Task UpdateTopUpSettings_WhenSessionActive_ReturnsFalseAndKeepsSessionUnchanged()
        {
            var file = NextFile();
            var fake = NewLenovoFake(ModeTarget("Storage"));
            var c = NewCoordinator(fake, file);

            await c.InitializeAsync();
            await c.RequestStartTopUpAsync(TimeSpan.FromHours(2), true, false);
            Assert.False(await c.UpdateTopUpSettingsAsync(60, false, true));

            Assert.NotNull(c.State.TemporarySession);
            Assert.True(c.State.TemporarySession.RestoreOnFull);
            Assert.False(c.State.TemporarySession.RestoreOnUnplug);
            Assert.Equal(120, c.State.TopUpDurationMinutes);
        }

        [Fact]
        public async Task StatusNotice_ReflectsManualTopUpAndAutoFullRestore_NotOverwrittenBySteadyTick()
        {
            var file = NextFile();
            var fake = NewLenovoFake(ModeTarget("Normal"), percent: 50);
            var c = NewCoordinator(fake, file);
            await c.InitializeAsync();

            await c.RequestApplyTargetAsync(ModeTarget("Storage"));
            Assert.Contains("日常养护", c.StatusNotice);

            await c.RequestStartTopUpAsync(TimeSpan.FromHours(2), true, true);
            Assert.Contains("临时充满", c.StatusNotice);

            fake.Snapshot.Percent = 99;
            await c.TickAsync();
            Assert.Contains("自动恢复", c.StatusNotice);

            var savedNotice = c.StatusNotice;
            await c.TickAsync();
            await c.TickAsync();
            Assert.Equal(savedNotice, c.StatusNotice);
        }

        [Fact]
        public async Task IsManualBusy_IsTrueDuringSlowHardwareWrite_AndFalseAfterCompletion()
        {
            var file = NextFile();
            var inner = NewLenovoFake(ModeTarget("Storage"));
            var fake = new GateProvider(inner);
            var c = NewCoordinator(fake, file);
            await c.InitializeAsync();

            fake.BlockNextWriteOnce = true;
            var task = c.RequestApplyTargetAsync(ModeTarget("Normal"));
            var deadline = DateTime.UtcNow.AddSeconds(3);
            while (!fake.WriteStarted.IsSet && DateTime.UtcNow < deadline)
            {
                await Task.Delay(10);
            }
            Assert.True(fake.WriteStarted.IsSet);
            Assert.True(c.IsManualBusy);

            fake.ReleaseFirstWrite.Set();
            await task;
            Assert.False(c.IsManualBusy);
        }

        [Fact]
        public async Task IsInCooldown_TrueAfterAutoWriteFailure_FalseAfterCooldownExpires()
        {
            FakeProvider fake = null;
            var clock = new ClockBox(FixedNow);
            var c = await CreateCooldownFailedCoordinator(clock, (f) => { fake = f; });
            GC.KeepAlive(fake);

            Assert.True(c.IsInCooldown);
            clock.Advance(TimeSpan.FromMinutes(1));
            await c.TickAsync();
            Assert.True(c.IsInCooldown);

            clock.Advance(TopUpGuard.Service.BatteryCoordinator.AutoFailureCooldown);
            Assert.False(c.IsInCooldown);
        }

        [Fact]
        public async Task AutoRestored_OriginalBehaviorCountAndReasonStillHeld()
        {
            var file = NextFile();
            new StateStore(file).Save(new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = ModeTarget("Storage")
            });
            var fake = NewLenovoFake(ModeTarget("Storage"), percent: 50);
            var c = NewCoordinator(fake, file);

            var reasons = new List<string>();
            var notices = new List<string>();
            c.AutoRestored += (reason, notice) =>
            {
                var probe = c.StatusNotice;
                Assert.False(string.IsNullOrEmpty(probe));
                lock (reasons)
                {
                    reasons.Add(reason);
                    notices.Add(notice);
                }
            };

            await c.InitializeAsync();
            await c.RequestStartTopUpAsync(TimeSpan.FromHours(2), true, true);
            Assert.Empty(reasons);

            fake.Snapshot.Percent = 99;
            await c.TickAsync();
            Assert.Single(reasons);
            Assert.Equal("topup-full", reasons[0]);
            Assert.False(string.IsNullOrEmpty(notices[0]));

            await c.TickAsync();
            Assert.Single(reasons);
        }

        [Fact]
        public async Task TopUpThreeRestoreTriggers_FullUnplugTimeout_FireAutoRestoredOnceEach()
        {
            var cases = new[]
            {
                new { Kind = "full", Reason = "topup-full", Key = "AutoRestoreFull" },
                new { Kind = "unplug", Reason = "topup-unplug", Key = "AutoRestoreUnplug" },
                new { Kind = "timeout", Reason = "topup-timeout", Key = "AutoRestoreTimeout" }
            };

            foreach (var item in cases)
            {
                var file = NextFile();
                var clock = new ClockBox(FixedNow);
                var fake = NewLenovoFake(ModeTarget("Storage"), percent: 50);
                fake.Snapshot.IsAcOnline = true;
                var c = NewCoordinator(fake, file, clock: () => clock.Value);

                var fired = new List<string>();
                c.AutoRestored += (r, n) => { lock (fired) { fired.Add(r + "|" + n); } };

                await c.InitializeAsync();
                await c.RequestStartTopUpAsync(TimeSpan.FromHours(1), true, true);
                Assert.NotNull(c.State.TemporarySession);

                if (item.Kind == "full") fake.Snapshot.Percent = 99;
                else if (item.Kind == "unplug") fake.Snapshot.IsAcOnline = false;
                else clock.Advance(TimeSpan.FromHours(2));

                await c.TickAsync();

                Assert.Single(fired);
                Assert.StartsWith(item.Reason + "|", fired[0], StringComparison.Ordinal);
                Assert.Null(c.State.TemporarySession);
                Assert.True(ModeTarget("Storage").Equals(fake.Snapshot.CurrentTarget));
                var expectedNotice = c.Localizer.F(item.Key, c.Localizer.T("ModeStorageTitle"));
                Assert.Equal(expectedNotice, c.StatusNotice);

                await c.TickAsync();
                Assert.Single(fired);
            }
        }

        [Fact]
        public async Task ExternalChange_ClearsPreviousLastError()
        {
            var file = NextFile();
            new StateStore(file).Save(new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = ModeTarget("Storage"),
                RespectExternalModeChange = true
            });
            var fake = NewLenovoFake(ModeTarget("Storage"));
            var c = NewCoordinator(fake, file);

            await c.InitializeAsync();
            fake.FailAppliesRemaining = 1;
            await c.RequestApplyTargetAsync(ModeTarget("Normal"));
            Assert.NotNull(c.LastError);

            fake.Snapshot.CurrentTarget = ModeTarget("Quick");
            await c.TickAsync();

            Assert.Null(c.LastError);
            Assert.Equal("external-change", c.LastDecision.Reason);
            Assert.Contains("外部", c.StatusNotice);
        }

        [Fact]
        public async Task AutoFailureCooldown_ExternalChangeDuringCooldown_ClearsCooldownAndError()
        {
            FakeProvider fake = null;
            var clock = new ClockBox(FixedNow);
            var c = await CreateCooldownFailedCoordinator(clock, (f) => { fake = f; }, true);
            Assert.True(c.IsInCooldown);
            fake.ApplyException = null;

            fake.Snapshot.CurrentTarget = ModeTarget("Quick");
            await c.TickAsync();

            Assert.False(c.IsInCooldown);
            Assert.Null(c.LastError);
            Assert.Contains("外部", c.StatusNotice);
            Assert.True(ModeTarget("Quick").Equals(c.State.DefaultProtection));
        }

        [Fact]
        public async Task RequestStartTopUp_WhenAlreadyActive_PreservesSessionAndWritesNothing()
        {
            var file = NextFile();
            var fake = NewLenovoFake(ModeTarget("Storage"));
            var c = NewCoordinator(fake, file);

            await c.InitializeAsync();
            await c.RequestStartTopUpAsync(TimeSpan.FromHours(1), false, true);
            var deadline = c.State.TemporarySession.DeadlineUtc;
            var writesBefore = fake.AppliedTargets.Count;

            await c.RequestStartTopUpAsync(TimeSpan.FromHours(3), true, false);

            Assert.NotNull(c.State.TemporarySession);
            Assert.Equal(deadline, c.State.TemporarySession.DeadlineUtc);
            Assert.False(c.State.TemporarySession.RestoreOnFull);
            Assert.True(c.State.TemporarySession.RestoreOnUnplug);
            Assert.Equal(writesBefore, fake.AppliedTargets.Count);
            Assert.Contains("已在进行", c.StatusNotice);
        }

        [Fact]
        public async Task EnqueueLocalUpdate_RunsQueuedActionsStrictlyInFifoOrder()
        {
            var file = NextFile();
            var fake = NewLenovoFake(ModeTarget("Storage"));
            var c = NewCoordinator(fake, file);

            var methods = typeof(TopUpGuard.Service.BatteryCoordinator).GetMethods(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            System.Reflection.MethodInfo method = null;
            foreach (var m in methods)
            {
                if (m.Name == "EnqueueLocalUpdate" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(Func<bool>)) method = m;
            }
            Assert.NotNull(method);

            var order = new List<string>();
            var tasks = new List<Task<bool>>();
            Func<bool>[] actions =
            {
                () => { Thread.Sleep(150); lock (order) { order.Add("A"); } return true; },
                () => { lock (order) { order.Add("B"); } return true; },
                () => { lock (order) { order.Add("C"); } return true; }
            };
            foreach (var a in actions)
            {
                tasks.Add((Task<bool>)method.Invoke(c, new object[] { a }));
            }

            await Task.WhenAll(tasks);
            Assert.Equal(new[] { "A", "B", "C" }, order);
        }

        [Fact]
        public async Task UpdateTopUpSettings_PublicCalls_ExecuteInFifoOrderWhenFirstIsSlow()
        {
            var file = NextFile();
            var fake = NewLenovoFake(ModeTarget("Storage"));
            var c = NewCoordinator(fake, file);
            await c.InitializeAsync();

            using (var gate = new ManualResetEventSlim(false))
            {
                var enqueue = typeof(BatteryCoordinator).GetMethods(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    .First(m => m.Name == "EnqueueLocalUpdate" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(Func<bool>));

                var slowFirst = (Task<bool>)enqueue.Invoke(c, new object[] { (Func<bool>)(() => { gate.Wait(TimeSpan.FromSeconds(5)); return true; }) });
                var t1 = c.UpdateTopUpSettingsAsync(60, false, false);
                var t2 = c.UpdateTopUpSettingsAsync(180, true, true);

                await Task.Delay(150);
                Assert.False(slowFirst.IsCompleted);
                Assert.False(t1.IsCompleted);
                Assert.False(t2.IsCompleted);

                gate.Set();
                var results = await Task.WhenAll(slowFirst, t1, t2);
                Assert.True(results[1]);
                Assert.True(results[2]);
                Assert.Equal(180, c.State.TopUpDurationMinutes);
                Assert.Equal(180, new StateStore(file).Load().TopUpDurationMinutes);
            }
        }

        [Fact]
        public async Task UpdateTopUpSettings_SaveFailure_RollsBackMemoryAndKeepsErrorNotice()
        {
            var file = NewCollidingStorePath();
            var fake = NewLenovoFake(ModeTarget("Storage"));
            var c = NewCoordinator(fake, file);
            await c.InitializeAsync();

            var ok = await c.UpdateTopUpSettingsAsync(60, false, false);

            Assert.False(ok);
            Assert.Equal(120, c.State.TopUpDurationMinutes);
            Assert.True(c.State.DefaultRestoreOnFull);
            Assert.NotNull(c.LastError);
            Assert.Contains("保存", c.StatusNotice);
            Assert.DoesNotContain("参数已锁定", c.StatusNotice);

            var vm = BuildVmFrom(c, false);
            Assert.Equal(AccentTone.Coral, vm.StatusTone);
        }

        [Fact]
        public async Task UpdateTheme_SaveFailure_KeepsPreviousThemeAndConsistentErrorView()
        {
            var file = NewCollidingStorePath();
            var fake = NewLenovoFake(ModeTarget("Storage"));
            var c = NewCoordinator(fake, file);
            await c.InitializeAsync();

            var ok = await c.UpdateThemeAsync("light");

            Assert.False(ok);
            Assert.Equal("dark", c.State.ThemeName);
            Assert.NotNull(c.LastError);
            Assert.Contains("保存", c.StatusNotice);

            var vm = BuildVmFrom(c, false);
            Assert.Equal(AccentTone.Coral, vm.StatusTone);
            Assert.Equal(c.StatusNotice, vm.StatusText);
        }

        [Fact]
        public async Task ManualTarget_WhenStateFileSaveFails_DoesNotShowPureSuccessNoticeAndRollsBackMemory()
        {
            var file = NewCollidingStorePath();
            var fake = NewLenovoFake(ModeTarget("Storage"));
            var c = NewCoordinator(fake, file);
            await c.InitializeAsync();
            var before = c.State;

            await c.RequestApplyTargetAsync(ModeTarget("Normal"));

            Assert.True(ModeTarget("Normal").Equals(fake.Snapshot.CurrentTarget));
            Assert.NotNull(c.LastError);
            Assert.Contains("保存", c.StatusNotice);
            Assert.Equal(before.DefaultProtection, c.State.DefaultProtection);
            Assert.Equal(before.HasUserPreference, c.State.HasUserPreference);
            var vm = BuildVmFrom(c, false);
            Assert.Equal(AccentTone.Coral, vm.StatusTone);
        }

        [Fact]
        public async Task ApplyDecision_SaveFailureAfterHealthyInit_RollsBackMemoryStateAndKeepsErrorNotice()
        {
            var file = NextFile();
            new StateStore(file).Save(new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = ModeTarget("Storage"),
                DefaultMode = ChargeMode.Conservation
            });
            var fake = NewLenovoFake(ModeTarget("Storage"));
            var c = NewCoordinator(fake, file);
            await c.InitializeAsync();
            Assert.True(ModeTarget("Storage").Equals(c.State.DefaultProtection));

            File.Delete(file);
            Directory.CreateDirectory(file);

            var settingsOk = await c.UpdateTopUpSettingsAsync(60, false, false);
            Assert.False(settingsOk);
            Assert.Equal(120, c.State.TopUpDurationMinutes);

            await c.RequestApplyTargetAsync(ModeTarget("Normal"));
            Assert.True(ModeTarget("Normal").Equals(fake.Snapshot.CurrentTarget));
            Assert.True(ModeTarget("Storage").Equals(c.State.DefaultProtection));
            Assert.NotNull(c.LastError);
            Assert.Contains("保存", c.StatusNotice);
        }

        [Fact]
        public async Task ReportLocalNotice_DuringSlowHardwareWrite_DoesNotBlockOnGate()
        {
            var file = NextFile();
            var inner = NewLenovoFake(ModeTarget("Storage"));
            var fake = new GateProvider(inner);
            var c = NewCoordinator(fake, file);
            await c.InitializeAsync();

            fake.BlockNextWriteOnce = true;
            var slowWrite = c.RequestApplyTargetAsync(ModeTarget("Normal"));
            var deadline = DateTime.UtcNow.AddSeconds(3);
            while (!fake.WriteStarted.IsSet && DateTime.UtcNow < deadline) await Task.Delay(10);
            Assert.True(fake.WriteStarted.IsSet);

            var sw = System.Diagnostics.Stopwatch.StartNew();
            c.ReportLocalNotice("ui immediate");
            sw.Stop();

            fake.ReleaseFirstWrite.Set();
            await slowWrite;

            Assert.True(sw.ElapsedMilliseconds < 400, "ReportLocalNotice blocked for " + sw.ElapsedMilliseconds + " ms");
            Assert.NotNull(c.StatusNotice);
        }

        [Fact]
        public async Task ReportLocalNotice_SuccessAfterError_ProducesConsistentGreenStatus()
        {
            var file = NextFile();
            var fake = NewLenovoFake(ModeTarget("Storage"));
            var c = NewCoordinator(fake, file);
            await c.InitializeAsync();
            fake.FailAppliesRemaining = 1;
            await c.RequestApplyTargetAsync(ModeTarget("Normal"));
            Assert.NotNull(c.LastError);

            c.ReportLocalNotice("电池报告已导出");

            var vm = BuildVmFrom(c, false);
            Assert.Equal(AccentTone.Green, vm.StatusTone);
            Assert.Equal("电池报告已导出", vm.StatusText);
        }

        [Fact]
        public void ReportLocalNotice_HasErrorOverload_AndPollIntervalHelperExists()
        {
            var m = typeof(TopUpGuard.Service.BatteryCoordinator).GetMethod("ReportLocalNotice", new[] { typeof(string), typeof(bool) });
            Assert.NotNull(m);

            var pm = typeof(TopUpGuard.UI.TrayApplicationContext).GetMethod("ComputePollIntervalMs", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            Assert.NotNull(pm);
            Assert.Equal(5000, (int)pm.Invoke(null, new object[] { true, true }));
            Assert.Equal(5000, (int)pm.Invoke(null, new object[] { true, false }));
            Assert.Equal(10000, (int)pm.Invoke(null, new object[] { false, true }));
            Assert.Equal(60000, (int)pm.Invoke(null, new object[] { false, false }));
        }

        [Fact]
        public async Task AutoRestored_StrictOutsideLock_CallbackBlocksWhileGateRemainsUsable()
        {
            var file = NextFile();
            var fake = NewLenovoFake(ModeTarget("Storage"), percent: 50);
            var c = NewCoordinator(fake, file);
            await c.InitializeAsync();
            await c.RequestStartTopUpAsync(TimeSpan.FromHours(2), true, true);
            fake.Snapshot.Percent = 99;

            using (var entered = new ManualResetEventSlim(false))
            using (var release = new ManualResetEventSlim(false))
            {
                string seenReason = null;
                string seenNotice = null;
                var calls = 0;
                c.AutoRestored += (r, n) =>
                {
                    seenReason = r;
                    seenNotice = n;
                    Interlocked.Increment(ref calls);
                    entered.Set();
                    release.Wait(TimeSpan.FromSeconds(4));
                };

                var tickTask = c.TickAsync();
                try
                {
                    Assert.True(entered.Wait(TimeSpan.FromSeconds(2)));
                    bool finishedWhileCallbackBlocked;
                    using (var innerDone = new ManualResetEventSlim(false))
                    {
                        var inner = c.UpdateThemeAsync("dark");
                        _ = inner.ContinueWith(_ => innerDone.Set(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
                        finishedWhileCallbackBlocked = innerDone.Wait(TimeSpan.FromSeconds(1));
                    }
                    release.Set();
                    await tickTask;

                    Assert.True(finishedWhileCallbackBlocked, "Gate was held while AutoRestored callback ran");
                    Assert.Equal("topup-full", seenReason);
                    Assert.False(string.IsNullOrEmpty(seenNotice));
                    Assert.Equal(1, calls);
                }
                finally
                {
                    release.Set();
                    try { await tickTask; } catch { }
                }
            }
        }

        [Fact]
        public async Task PendingReboot_AppliedFromProvider_CommitsSessionAndDefaultProtectionWithoutErrorOrCooldown()
        {
            var file = NextFile();
            new StateStore(file).Save(new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = ModeTarget("Storage"),
                DefaultMode = ChargeMode.Conservation
            });
            var fake = NewLenovoFake(ModeTarget("Storage"));
            fake.NextApplyResult = new ApplyResult { Status = ApplyStatus.PendingReboot };
            var store = new StateStore(file);
            var c = NewCoordinator(fake, file, store: store);

            await c.InitializeAsync();
            await c.RequestStartTopUpAsync(TimeSpan.FromHours(2), true, true);

            Assert.NotNull(c.State.TemporarySession);
            Assert.NotNull(store.Load().TemporarySession);
            Assert.Null(c.LastError);
            Assert.False(c.IsInCooldown);
            var zh = new Localizer("zh-CN");
            Assert.Equal(zh.T("StatusPendingRebootApplied"), c.StatusNotice);
            Assert.Contains("重启", c.StatusNotice);

            fake.ApplyException = new BatteryControlException("must not write again while pending");
            var writesBeforeTick = fake.AppliedTargets.Count;
            await c.TickAsync();

            Assert.Equal(writesBeforeTick, fake.AppliedTargets.Count);
            Assert.Null(c.LastDecision.Target);
            Assert.NotNull(c.State.TemporarySession);

            fake.ApplyException = null;
            await c.RequestApplyTargetAsync(ModeTarget("Quick"));
            Assert.True(ModeTarget("Quick").Equals(c.State.DefaultProtection));
            Assert.True(ModeTarget("Quick").Equals(store.Load().DefaultProtection));
            Assert.Null(c.State.TemporarySession);
            Assert.Null(c.LastError);
            Assert.False(c.IsInCooldown);
        }

        [Fact]
        public async Task PendingReboot_ClearsExistingSessionOnRestore_CommitsClearedSessionToDisk()
        {
            var file = NextFile();
            new StateStore(file).Save(new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = ModeTarget("Storage"),
                DefaultMode = ChargeMode.Conservation,
                TemporarySession = new TemporaryTopUpSession
                {
                    StartedUtc = FixedNow,
                    DeadlineUtc = FixedNow.AddHours(2),
                    RestoreOnFull = true,
                    RestoreOnUnplug = true,
                    RestoreTargetSnapshot = ModeTarget("Storage")
                }
            });
            var fake = NewLenovoFake(ModeTarget("Normal"), percent: 50);
            var store = new StateStore(file);
            var c = NewCoordinator(fake, file, store: store, clock: () => FixedNow);

            await c.InitializeAsync();
            Assert.NotNull(c.State.TemporarySession);

            fake.NextApplyResult = new ApplyResult { Status = ApplyStatus.PendingReboot };
            fake.Snapshot.Percent = 99;
            await c.TickAsync();

            Assert.Null(c.State.TemporarySession);
            Assert.Null(store.Load().TemporarySession);
            Assert.Null(c.LastError);
            Assert.False(c.IsInCooldown);
            Assert.True(ModeTarget("Storage").Equals(c.LastSnapshot.CurrentTarget));
        }

        [Fact]
        public async Task Startup_FullTargetMissingWithActiveSession_UsesUnifiedRestoreNoticeAndFiresAutoRestoredOnce()
        {
            var file = NextFile();
            new StateStore(file).Save(new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = ModeTarget("Storage"),
                DefaultMode = ChargeMode.Conservation,
                TemporarySession = new TemporaryTopUpSession
                {
                    StartedUtc = FixedNow,
                    DeadlineUtc = FixedNow.AddHours(2),
                    RestoreOnFull = true,
                    RestoreOnUnplug = true,
                    RestoreTargetSnapshot = ModeTarget("Storage")
                }
            });
            var fake = NewLenovoFake(ModeTarget("Normal"), percent: 50);
            fake.FullTarget = null;
            var store = new StateStore(file);
            var c = NewCoordinator(fake, file, store: store, clock: () => FixedNow);

            var fired = new List<string>();
            var notices = new List<string>();
            c.AutoRestored += (r, n) =>
            {
                lock (fired)
                {
                    fired.Add(r);
                    notices.Add(n);
                }
            };

            await c.InitializeAsync();

            Assert.Equal("topup-restore-unsupported", c.LastDecision.Reason);
            Assert.Null(c.State.TemporarySession);
            Assert.Null(store.Load().TemporarySession);
            Assert.Null(c.LastError);
            Assert.False(c.IsInCooldown);
            Assert.Single(fake.AppliedTargets);
            Assert.True(ModeTarget("Storage").Equals(fake.AppliedTargets[0]));

            var expectedNotice = c.Localizer.F("AutoRestoreTimeout", c.Localizer.T("ModeStorageTitle"));
            Assert.Single(fired);
            Assert.Equal("topup-restore-unsupported", fired[0]);
            Assert.Equal(expectedNotice, notices[0]);
            Assert.Equal(expectedNotice, c.StatusNotice);

            await c.TickAsync();
            Assert.Single(fired);
        }

        [Fact]
        public async Task CacheReadbackOnly_AppendedToStatusNoticeWithoutBreakingPendingExactNotice()
        {
            var file = NextFile();
            new StateStore(file).Save(new PolicyState { HasUserPreference = true, DefaultProtection = ModeTarget("Storage") });
            var fake = NewLenovoFake(ModeTarget("Storage"));
            var c = NewCoordinator(fake, file);

            await c.InitializeAsync();
            fake.NextApplyResult = new ApplyResult { Status = ApplyStatus.Applied, IsReadbackCacheOnly = true };
            await c.RequestApplyTargetAsync(ModeTarget("Normal"));

            Assert.EndsWith(c.Localizer.T("CacheReadbackSuffix"), c.StatusNotice, StringComparison.Ordinal);
            Assert.True(c.StatusNotice.Length > c.Localizer.T("CacheReadbackSuffix").Length);
            Assert.Null(c.LastError);
        }

        [Fact]
        public async Task RequiresElevation_NonAdminShowsRestartGuidance_EntersCooldown()
        {
            var file = NextFile();
            new StateStore(file).Save(new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = ModeTarget("Storage")
            });
            var fake = NewLenovoFake(ModeTarget("Storage"));
            var clock = new ClockBox(FixedNow);
            var store = new StateStore(file);
            var c = new BatteryCoordinator(
                fake,
                store,
                new AppLogger(Path.Combine(Path.GetDirectoryName(file), "logs")),
                localizer: new Localizer("zh-CN"),
                clock: () => clock.Value,
                isAdminProcess: () => false);

            await c.InitializeAsync();
            fake.SupportedPredicate = t => t != null && fake.IsControlAvailable;
            fake.ApplyException = new RequiresElevationException("denied");
            var target = new ProtectionTarget { Kind = "stop", StopPercent = 70 };

            await c.RequestApplyTargetAsync(target);

            var zh = new Localizer("zh-CN");
            Assert.Equal(zh.T("ErrorRequiresElevation"), c.StatusNotice);
            Assert.Contains("以管理员身份重启", c.StatusNotice);
            Assert.True(c.IsInCooldown);
            Assert.NotNull(c.LastError);
            Assert.True(ModeTarget("Storage").Equals(c.State.DefaultProtection));
            Assert.True(ModeTarget("Storage").Equals(store.Load().DefaultProtection));
            Assert.Single(fake.AppliedTargets);

            fake.ApplyException = null;
            fake.Snapshot.CurrentTarget = ModeTarget("Normal");
            await c.TickAsync();

            Assert.Single(fake.AppliedTargets);
            Assert.Equal("cooldown-skip", c.LastDecision.Reason);
            Assert.True(c.IsInCooldown);
        }

        [Fact]
        public async Task IsAdminShowsStillRejected()
        {
            var file = NextFile();
            new StateStore(file).Save(new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = ModeTarget("Storage")
            });
            var fake = NewLenovoFake(ModeTarget("Storage"));
            var c = new BatteryCoordinator(
                fake,
                new StateStore(file),
                new AppLogger(Path.Combine(Path.GetDirectoryName(file), "logs")),
                localizer: new Localizer("zh-CN"),
                isAdminProcess: () => true);

            await c.InitializeAsync();
            fake.ApplyException = new RequiresElevationException("denied");
            await c.RequestApplyTargetAsync(ModeTarget("Quick"));

            var zh = new Localizer("zh-CN");
            Assert.Equal(zh.T("ErrorAlreadyAdminWriteRejected"), c.StatusNotice);
            Assert.DoesNotContain("重启", c.StatusNotice);
            Assert.True(c.IsInCooldown);
            Assert.True(ModeTarget("Storage").Equals(c.State.DefaultProtection));
            Assert.Single(fake.AppliedTargets);
        }

        [Fact]
        public async Task ReadFailure_SnapshotReadThrows_BatteryControlExceptionHandledGracefully()
        {
            var file = NextFile();
            new StateStore(file).Save(new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = ModeTarget("Storage")
            });
            var fake = NewLenovoFake(ModeTarget("Storage"));
            var c = NewCoordinator(fake, file);

            await c.InitializeAsync();
            var before = c.State;

            fake.ReadException = new BatteryControlException("read fail");
            await c.TickAsync();

            Assert.NotNull(c.LastError);
            Assert.Equal(before.DefaultProtection, c.State.DefaultProtection);
            Assert.Equal(before.HasUserPreference, c.State.HasUserPreference);
            Assert.NotNull(c.LastSnapshot);
            Assert.Null(c.LastDecision.Target);
            Assert.False(string.IsNullOrEmpty(c.StatusNotice));
        }

        [Fact]
        public async Task UpdateLanguageAsync_PersistsPreferenceAndUsesLocalizer()
        {
            var file = NextFile();
            var fake = NewLenovoFake(ModeTarget("Storage"));
            var sharedLocalizer = new Localizer("zh-CN");
            var store = new StateStore(file);
            var c = new BatteryCoordinator(
                fake,
                store,
                new AppLogger(Path.Combine(Path.GetDirectoryName(file), "logs")),
                localizer: sharedLocalizer);

            await c.InitializeAsync();
            Assert.True(await c.UpdateLanguageAsync("en-US"));
            Assert.Equal("en-US", c.Localizer.Language);
            Assert.Equal("en-US", sharedLocalizer.Language);
            Assert.Equal("en-US", store.Load().LanguagePreference);
            Assert.Equal("en-US", c.State.LanguagePreference);

            await Assert.ThrowsAsync<ArgumentException>(() => c.UpdateLanguageAsync("klingon"));
            await Assert.ThrowsAsync<ArgumentException>(() => c.UpdateLanguageAsync("ZH-CN"));
            Assert.Equal("en-US", c.Localizer.Language);
            Assert.Equal("en-US", store.Load().LanguagePreference);
        }

        [Fact]
        public async Task UpdateLanguageAsync_DefaultLocalizerIsIndependentPerCoordinator()
        {
            var f1 = NextFile();
            var f2 = NextFile();
            var c1 = new BatteryCoordinator(NewLenovoFake(ModeTarget("Storage")), new StateStore(f1), new AppLogger(Path.Combine(Path.GetDirectoryName(f1), "logs")));
            var c2 = new BatteryCoordinator(NewLenovoFake(ModeTarget("Storage")), new StateStore(f2), new AppLogger(Path.Combine(Path.GetDirectoryName(f2), "logs")));

            Assert.Equal("zh-CN", c2.Localizer.Language);
            Assert.True(await c1.UpdateLanguageAsync("en-US"));
            Assert.Equal("en-US", c1.Localizer.Language);
            Assert.Equal("zh-CN", c2.Localizer.Language);
        }

        [Fact]
        public async Task UpdateLanguageAsync_SaveFailure_RollsBackMemoryAndSharedLanguage()
        {
            var file = NewCollidingStorePath();
            var fake = NewLenovoFake(ModeTarget("Storage"));
            var shared = new Localizer("zh-CN");
            var c = new BatteryCoordinator(fake, new StateStore(file), new AppLogger(Path.Combine(file, "..", "logs")), localizer: shared);
            await c.InitializeAsync();

            var ok = await c.UpdateLanguageAsync("en-US");

            Assert.False(ok);
            Assert.Equal("zh-CN", c.Localizer.Language);
            Assert.Equal("zh-CN", shared.Language);
            Assert.NotEqual("en-US", c.State.LanguagePreference);
            Assert.NotNull(c.LastError);
        }

        [Fact]
        public void PublicSurface_ExposesLockedContractsAndNoLegacyModeMethod()
        {
            var t = typeof(BatteryCoordinator);
            Assert.Equal(typeof(IChargeControlProvider), t.GetProperty("Provider").PropertyType);
            Assert.Equal(typeof(ILocalizer), t.GetProperty("Localizer").PropertyType);
            Assert.Equal(typeof(ChargeSnapshot), t.GetProperty("LastSnapshot").PropertyType);
            Assert.Equal(typeof(string), t.GetProperty("StoreFilePath").PropertyType);
            Assert.NotNull(t.GetMethod("RequestApplyTargetAsync", new[] { typeof(ProtectionTarget) }));
            Assert.NotNull(t.GetMethod("UpdateLanguageAsync", new[] { typeof(string) }));
            Assert.Null(t.GetMethod("RequestManualModeAsync"));
            Assert.NotNull(t.GetConstructor(new[]
            {
                typeof(IChargeControlProvider), typeof(StateStore), typeof(AppLogger),
                typeof(ILocalizer), typeof(Func<DateTimeOffset>), typeof(TimeSpan?), typeof(Func<bool>)
            }));
            Assert.DoesNotContain(t.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance), f => f.FieldType == typeof(IBatteryModeController));
        }

        private static ProtectionTarget ModeTarget(string id)
        {
            return new ProtectionTarget { Kind = "mode", OptionId = id };
        }

        private static FakeProvider NewLenovoFake(ProtectionTarget current, int? percent = 50)
        {
            var p = new FakeProvider
            {
                VendorKey = "lenovo",
                RecommendedTarget = ModeTarget("Storage"),
                FullTarget = ModeTarget("Normal"),
                Snapshot = new ChargeSnapshot
                {
                    CurrentTarget = current?.Clone(),
                    ActiveOptionId = current != null ? current.OptionId : null,
                    IsAcOnline = true,
                    IsChargingNow = false,
                    Percent = percent
                }
            };
            p.SupportedPredicate = t => t != null && p.IsControlAvailable && t.Kind == "mode"
                && (string.Equals(t.OptionId, "Storage", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(t.OptionId, "Normal", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(t.OptionId, "Quick", StringComparison.OrdinalIgnoreCase));
            return p;
        }

        private BatteryCoordinator NewCoordinator(FakeProvider fake, string file, string logDir = null, StateStore store = null, Func<DateTimeOffset> clock = null)
        {
            return new BatteryCoordinator(
                fake,
                store ?? new StateStore(file),
                new AppLogger(logDir ?? Path.Combine(Path.GetDirectoryName(file), "logs")),
                localizer: new Localizer("zh-CN"),
                clock: clock);
        }

        private BatteryCoordinator NewCoordinator(GateProvider fake, string file, string logDir = null, StateStore store = null, Func<DateTimeOffset> clock = null)
        {
            return new BatteryCoordinator(
                fake,
                store ?? new StateStore(file),
                new AppLogger(logDir ?? Path.Combine(Path.GetDirectoryName(file), "logs")),
                localizer: new Localizer("zh-CN"),
                clock: clock);
        }

        private DashboardViewModel BuildVmFrom(TopUpGuard.Service.BatteryCoordinator c, bool startupEnabled)
        {
            return DashboardViewModelBuilder.Build(new DashboardInputs
            {
                Snapshot = c.LastSnapshot,
                State = c.State,
                LastError = c.LastError,
                StatusNotice = c.StatusNotice,
                IsInCooldown = c.IsInCooldown,
                IsManualBusy = c.IsManualBusy,
                StartupEnabled = startupEnabled,
                NowUtc = DateTimeOffset.UtcNow
            });
        }

        private string NewCollidingStorePath()
        {
            var dir = Path.Combine(Path.GetTempPath(), "BatteryCareTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var stateAsDir = Path.Combine(dir, "state.json");
            Directory.CreateDirectory(stateAsDir);
            _dirs.Add(dir);
            return stateAsDir;
        }

        public void Dispose()
        {
            foreach (var dir in _dirs)
            {
                try
                {
                    if (Directory.Exists(dir))
                    {
                        Directory.Delete(dir, true);
                    }
                }
                catch
                {
                }
            }
        }

        private async Task<TopUpGuard.Service.BatteryCoordinator> CreateCooldownFailedCoordinator(ClockBox clock, Action<FakeProvider> onCreate, bool respectExternalModeChange = false)
        {
            var file = NextFile();
            new StateStore(file).Save(new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = ModeTarget("Storage"),
                DefaultMode = ChargeMode.Conservation,
                RespectExternalModeChange = respectExternalModeChange
            });
            var fake = NewLenovoFake(ModeTarget("Normal"));
            fake.FailException = new BatteryControlException("fake apply fail");
            fake.FailAppliesRemaining = 1;
            var logger = new AppLogger(Path.Combine(Path.GetDirectoryName(file), "logs"));
            var c = new TopUpGuard.Service.BatteryCoordinator(fake, new StateStore(file), logger, localizer: new Localizer("zh-CN"), clock: () => clock.Value);

            onCreate(fake);
            await c.InitializeAsync();

            Assert.Single(fake.AppliedTargets);
            Assert.NotNull(c.LastError);
            Assert.True(ModeTarget("Normal").Equals(fake.Snapshot.CurrentTarget));
            return c;
        }

        private string NextFile()
        {
            var dir = Path.Combine(Path.GetTempPath(), "BatteryCareTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            _dirs.Add(dir);
            return Path.Combine(dir, "state.json");
        }

        private sealed class ClockBox
        {
            public ClockBox(DateTimeOffset initial) { Value = initial; }
            public DateTimeOffset Value { get; private set; }
            public void Advance(TimeSpan delta) { Value = Value.Add(delta); }
        }

        private sealed class GateProvider : IChargeControlProvider
        {
            private readonly object _sync = new object();
            private readonly List<ProtectionTarget> _writeAttempts = new List<ProtectionTarget>();
            private readonly FakeProvider _inner;
            private bool _blockNextWriteOnce;
            private int _concurrentReads;
            private int _maxConcurrentReads;

            public GateProvider(FakeProvider inner)
            {
                _inner = inner;
                WriteStarted = new ManualResetEventSlim(false);
                ReleaseFirstWrite = new ManualResetEventSlim(false);
            }

            public FakeProvider Inner { get { return _inner; } }
            public ChargeSnapshot Snapshot { get { return _inner.Snapshot; } }
            public string VendorKey { get { return _inner.VendorKey; } }
            public SupportLevel SupportLevel { get { return _inner.SupportLevel; } }
            public LimitControlStyle ControlStyle { get { return _inner.ControlStyle; } }
            public bool IsControlAvailable { get { return _inner.IsControlAvailable; } }

            public ManualResetEventSlim ReadEntered { get; set; }
            public ManualResetEventSlim ReleaseRead { get; set; }
            public ManualResetEventSlim WriteStarted { get; private set; }
            public ManualResetEventSlim ReleaseFirstWrite { get; private set; }
            public bool BlockFirstWrite { get; set; }

            public bool BlockNextWriteOnce
            {
                get { lock (_sync) { return _blockNextWriteOnce; } }
                set { lock (_sync) { _blockNextWriteOnce = value; } }
            }

            public int MaxConcurrentReads
            {
                get { lock (_sync) { return _maxConcurrentReads; } }
            }

            public List<ProtectionTarget> GetWriteCalls()
            {
                lock (_sync) { return new List<ProtectionTarget>(_writeAttempts); }
            }

            public bool TryProbe(out string reasonUnavailable) { return _inner.TryProbe(out reasonUnavailable); }
            public void EnsureInitialized() { _inner.EnsureInitialized(); }
            public IReadOnlyList<LimitOption> GetLimitOptions() { return _inner.GetLimitOptions(); }
            public string GetCardHintText() { return _inner.GetCardHintText(); }
            public string GetUnavailableReasonText() { return _inner.GetUnavailableReasonText(); }
            public ProtectionTarget GetRecommendedDefaultTarget() { return _inner.GetRecommendedDefaultTarget(); }
            public ProtectionTarget GetFullChargeTarget() { return _inner.GetFullChargeTarget(); }
            public bool IsSupportedTarget(ProtectionTarget target) { return _inner.IsSupportedTarget(target); }

            public ChargeSnapshot ReadSnapshot()
            {
                lock (_sync)
                {
                    _concurrentReads++;
                    if (_concurrentReads > _maxConcurrentReads) _maxConcurrentReads = _concurrentReads;
                }

                try
                {
                    var readEntered = ReadEntered;
                    var releaseRead = ReleaseRead;
                    if (readEntered != null && releaseRead != null)
                    {
                        readEntered.Set();
                        releaseRead.Wait(TimeSpan.FromSeconds(5));
                    }
                    return _inner.ReadSnapshot();
                }
                finally
                {
                    lock (_sync) { _concurrentReads--; }
                }
            }

            public ApplyResult ApplyTarget(ProtectionTarget target, TimeSpan verifyTimeout)
            {
                bool shouldBlock;
                lock (_sync)
                {
                    _writeAttempts.Add(target.Clone());
                    shouldBlock = _blockNextWriteOnce || (BlockFirstWrite && _writeAttempts.Count == 1);
                    if (_blockNextWriteOnce)
                    {
                        _blockNextWriteOnce = false;
                        WriteStarted.Reset();
                        ReleaseFirstWrite.Reset();
                    }
                }

                if (shouldBlock)
                {
                    WriteStarted.Set();
                    ReleaseFirstWrite.Wait(TimeSpan.FromSeconds(5));
                }

                return _inner.ApplyTarget(target, verifyTimeout);
            }
        }
    }
}
