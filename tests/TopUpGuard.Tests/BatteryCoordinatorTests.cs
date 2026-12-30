using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TopUpGuard.Battery;
using TopUpGuard.Diagnostics;
using TopUpGuard.Policy;
using TopUpGuard.UI;
using Xunit;

namespace TopUpGuard.Tests
{
    public sealed class BatteryCoordinatorTests : IDisposable
    {
        private readonly List<string> _dirs = new List<string>();

        [Fact]
        public async Task Initialize_FirstRun_DoesNotWriteHardware_AdoptsCurrent()
        {
            var file = NextFile();
            var fake = new FakeBatteryController { CurrentMode = ChargeMode.Normal };
            var logger = new AppLogger(Path.Combine(Path.GetDirectoryName(file), "logs"));
            var c = new TopUpGuard.Service.BatteryCoordinator(fake, new StateStore(file), logger);

            await c.InitializeAsync();

            Assert.Empty(fake.GetWriteCalls());
            Assert.Equal(ChargeMode.Normal, c.LastSnapshot.Mode);
            Assert.True(c.State.HasUserPreference);
        }

        [Fact]
        public async Task Startup_ReconcilesExpiredTemporarySessionToDefault()
        {
            var file = NextFile();
            var now = DateTimeOffset.UtcNow;
            new StateStore(file).Save(new PolicyState
            {
                HasUserPreference = true,
                DefaultMode = ChargeMode.Conservation,
                TemporarySession = new TemporaryTopUpSession
                {
                    StartedUtc = now.AddHours(-3),
                    DeadlineUtc = now.AddHours(-1)
                }
            });

            var fake = new FakeBatteryController { CurrentMode = ChargeMode.Normal };
            var logger = new AppLogger(Path.Combine(Path.GetDirectoryName(file), "logs"));
            var c = new TopUpGuard.Service.BatteryCoordinator(fake, new StateStore(file), logger);

            await c.InitializeAsync();

            Assert.Equal(new[] { ChargeMode.Conservation }, fake.GetWriteCalls());
            Assert.Equal(ChargeMode.Conservation, c.LastSnapshot.Mode);
            Assert.Null(new StateStore(file).Load().TemporarySession);
        }

        [Fact]
        public async Task Tick_WhenPreviousTickStillRunning_SkipsWithoutConcurrentCalls()
        {
            var file = NextFile();
            var fake = new FakeBatteryController
            {
                CurrentMode = ChargeMode.Normal,
                ReadEntered = new ManualResetEventSlim(false),
                ReleaseRead = new ManualResetEventSlim(false)
            };
            var logger = new AppLogger(Path.Combine(Path.GetDirectoryName(file), "logs"));
            var c = new TopUpGuard.Service.BatteryCoordinator(fake, new StateStore(file), logger);

            var t1 = c.TickAsync();
            Assert.True(fake.ReadEntered.Wait(TimeSpan.FromSeconds(2)));

            var t2 = c.TickAsync();
            var completedSecond = await Task.WhenAny(t2, Task.Delay(TimeSpan.FromSeconds(1)));
            Assert.Same(t2, completedSecond);
            await t2;
            Assert.Empty(fake.GetWriteCalls());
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
            new StateStore(file).Save(new PolicyState { HasUserPreference = true, DefaultMode = ChargeMode.Conservation });
            var fake = new FakeBatteryController { CurrentMode = ChargeMode.Normal, Percent = 50 };
            var logger = new AppLogger(Path.Combine(Path.GetDirectoryName(file), "logs"));
            var c = new TopUpGuard.Service.BatteryCoordinator(fake, new StateStore(file), logger);

            await c.InitializeAsync();
            await c.RequestStartTopUpAsync(TimeSpan.FromHours(2), true, true);
            Assert.Equal(ChargeMode.Normal, c.LastSnapshot.Mode);
            Assert.NotNull(c.State.TemporarySession);

            fake.Percent = 99;
            await c.TickAsync();
            Assert.Equal(ChargeMode.Conservation, c.LastSnapshot.Mode);
            Assert.Null(c.State.TemporarySession);

            await c.TickAsync();
            Assert.Equal(new[] { ChargeMode.Conservation, ChargeMode.Normal, ChargeMode.Conservation }, fake.GetWriteCalls());
        }

        [Fact]
        public async Task Tick_ExternalChangeDuringTopUp_CancelsSessionAndDoesNotFight()
        {
            var file = NextFile();
            new StateStore(file).Save(new PolicyState { RespectExternalModeChange = true });
            var logDir = Path.Combine(Path.GetDirectoryName(file), "logs");
            var fake = new FakeBatteryController { CurrentMode = ChargeMode.Normal };
            var logger = new AppLogger(logDir);
            var c = new TopUpGuard.Service.BatteryCoordinator(fake, new StateStore(file), logger);

            await c.InitializeAsync();
            await c.RequestStartTopUpAsync(TimeSpan.FromHours(2), true, true);
            Assert.NotNull(c.State.TemporarySession);
            var writesBeforeExternal = fake.GetWriteCalls().Count;

            fake.CurrentMode = ChargeMode.RapidCharge;
            await c.TickAsync();

            Assert.Equal(writesBeforeExternal, fake.GetWriteCalls().Count);
            Assert.Null(c.State.TemporarySession);
            Assert.Equal(ChargeMode.RapidCharge, c.State.DefaultMode);
            Assert.Equal("external-change", c.LastDecision.Reason);

            await c.TickAsync();
            Assert.Equal(writesBeforeExternal, fake.GetWriteCalls().Count);

            var logFiles = Directory.GetFiles(logDir, "battery-care-*.log");
            Assert.Single(logFiles);
            Assert.Contains("external-change", File.ReadAllText(logFiles[0]));
        }

        [Fact]
        public async Task AutoWriteFailure_WithinCooldown_SkipsSameTargetAutoWrite()
        {
            FakeBatteryController fake = null;
            var clock = new ClockBox(DateTimeOffset.UtcNow);
            var c = await CreateCooldownFailedCoordinator(clock, (f, fp) => { fake = f; });
            fake.FailWritesRemaining = 0;

            clock.Advance(TimeSpan.FromMinutes(1));
            await c.TickAsync();

            Assert.Single(fake.GetWriteCalls());
            Assert.Equal("cooldown-skip", c.LastDecision.Reason);
            Assert.Equal(ChargeMode.Normal, c.LastSnapshot.Mode);
        }

        [Fact]
        public async Task AutoWriteCooldown_AfterTwoMinutes_AllowsRetry_AndManualBypassesCooldown()
        {
            FakeBatteryController fake1 = null;
            var clock1 = new ClockBox(DateTimeOffset.UtcNow);
            var c1 = await CreateCooldownFailedCoordinator(clock1, (f, fp) => { fake1 = f; });
            fake1.FailWritesRemaining = 0;

            clock1.Advance(TopUpGuard.Service.BatteryCoordinator.AutoFailureCooldown + TimeSpan.FromSeconds(1));
            await c1.TickAsync();

            Assert.Equal(2, fake1.GetWriteCalls().Count);
            Assert.Equal(ChargeMode.Conservation, fake1.CurrentMode);
            Assert.Null(c1.LastError);

            FakeBatteryController fake2 = null;
            var clock2 = new ClockBox(DateTimeOffset.UtcNow);
            var c2 = await CreateCooldownFailedCoordinator(clock2, (f, fp) => { fake2 = f; });
            fake2.FailWritesRemaining = 0;

            await c2.RequestManualModeAsync(ChargeMode.Conservation);

            Assert.Equal(2, fake2.GetWriteCalls().Count);
            Assert.Equal(ChargeMode.Conservation, fake2.CurrentMode);
            Assert.Null(c2.LastError);
        }

        [Fact]
        public async Task RapidManualRequests_DropsStaleQueuedCommands_KeepsLatest()
        {
            var file = NextFile();
            var fake = new FakeBatteryController { CurrentMode = ChargeMode.RapidCharge };
            var logger = new AppLogger(Path.Combine(Path.GetDirectoryName(file), "logs"));
            var c = new TopUpGuard.Service.BatteryCoordinator(fake, new StateStore(file), logger);
            await c.InitializeAsync();

            fake.BlockFirstWrite = true;
            var t1 = c.RequestManualModeAsync(ChargeMode.Conservation);
            Assert.True(fake.WriteStarted.Wait(TimeSpan.FromSeconds(2)));

            var t2 = c.RequestManualModeAsync(ChargeMode.Normal);
            var t3 = c.RequestManualModeAsync(ChargeMode.RapidCharge);

            fake.ReleaseFirstWrite.Set();
            var all = Task.WhenAll(t1, t2, t3);
            var done = await Task.WhenAny(all, Task.Delay(TimeSpan.FromSeconds(5)));
            Assert.Same(all, done);
            await all;

            Assert.Equal(new[] { ChargeMode.Conservation, ChargeMode.RapidCharge }, fake.GetWriteCalls());
            Assert.Equal(ChargeMode.RapidCharge, fake.CurrentMode);
        }

        [Fact]
        public async Task FailedTopUpStart_DoesNotCommitOrPersistActiveSession()
        {
            var file = NextFile();
            var fake = new FakeBatteryController { CurrentMode = ChargeMode.Conservation };
            var logger = new AppLogger(Path.Combine(Path.GetDirectoryName(file), "logs"));
            var store = new StateStore(file);
            var c = new TopUpGuard.Service.BatteryCoordinator(fake, store, logger);

            await c.InitializeAsync();
            fake.FailWritesRemaining = 1;
            await c.RequestStartTopUpAsync(TimeSpan.FromHours(2), true, true);

            Assert.Null(c.State.TemporarySession);
            Assert.Null(store.Load().TemporarySession);
            Assert.NotNull(c.LastError);
            Assert.Equal(ChargeMode.Conservation, fake.CurrentMode);
            Assert.NotEqual(System.Drawing.Color.DarkOrange, TopUpGuard.UI.TrayIconRenderer.AccentFor(c.LastSnapshot, c.State, DateTimeOffset.UtcNow));
        }

        [Fact]
        public async Task FailedCancelTopUp_DoesNotCommitClearedSession()
        {
            var file = NextFile();
            var fake = new FakeBatteryController { CurrentMode = ChargeMode.Conservation };
            var logger = new AppLogger(Path.Combine(Path.GetDirectoryName(file), "logs"));
            var store = new StateStore(file);
            var c = new TopUpGuard.Service.BatteryCoordinator(fake, store, logger);

            await c.InitializeAsync();
            await c.RequestStartTopUpAsync(TimeSpan.FromHours(2), true, true);
            Assert.NotNull(c.State.TemporarySession);

            fake.FailWritesRemaining = 1;
            await c.RequestCancelTopUpAsync();

            Assert.NotNull(c.State.TemporarySession);
            Assert.NotNull(store.Load().TemporarySession);
            Assert.NotNull(c.LastError);
            Assert.Equal(ChargeMode.Normal, c.LastSnapshot.Mode);
        }

        [Fact]
        public async Task FailedManualMode_DoesNotPersistUnconfirmedDefaultMode()
        {
            var file = NextFile();
            new StateStore(file).Save(new PolicyState { HasUserPreference = true, DefaultMode = ChargeMode.Conservation });
            var fake = new FakeBatteryController { CurrentMode = ChargeMode.Conservation };
            var logger = new AppLogger(Path.Combine(Path.GetDirectoryName(file), "logs"));
            var store = new StateStore(file);
            var c = new TopUpGuard.Service.BatteryCoordinator(fake, store, logger);

            await c.InitializeAsync();
            fake.FailWritesRemaining = 1;
            await c.RequestManualModeAsync(ChargeMode.RapidCharge);

            Assert.Equal(ChargeMode.Conservation, c.State.DefaultMode);
            Assert.Equal(ChargeMode.Conservation, store.Load().DefaultMode);
            Assert.Equal(ChargeMode.Conservation, fake.CurrentMode);
            Assert.NotNull(c.LastError);
        }

        [Fact]
        public async Task StateProperty_ReturnedSnapshot_DoesNotMutateWhenLaterOperationsRun()
        {
            var file = NextFile();
            var fake = new FakeBatteryController { CurrentMode = ChargeMode.Conservation };
            var logger = new AppLogger(Path.Combine(Path.GetDirectoryName(file), "logs"));
            var c = new TopUpGuard.Service.BatteryCoordinator(fake, new StateStore(file), logger);

            await c.InitializeAsync();
            var snapshotBefore = c.State;
            Assert.Null(snapshotBefore.TemporarySession);

            await c.RequestStartTopUpAsync(TimeSpan.FromHours(2), true, true);

            Assert.Null(snapshotBefore.TemporarySession);
            Assert.NotNull(c.State.TemporarySession);
        }

        [Fact]
        public async Task Startup_WhenFirstReadUnknown_DoesNotCorruptBaselineOrDefaultMode()
        {
            var file = NextFile();
            new StateStore(file).Save(new PolicyState { HasUserPreference = true, DefaultMode = ChargeMode.Conservation });
            var fake = new FakeBatteryController { CurrentMode = ChargeMode.Normal, UnknownReadsRemaining = 1 };
            var logger = new AppLogger(Path.Combine(Path.GetDirectoryName(file), "logs"));
            var c = new TopUpGuard.Service.BatteryCoordinator(fake, new StateStore(file), logger);

            await c.InitializeAsync();
            Assert.Equal("mode-unknown", c.LastDecision.Reason);

            await c.TickAsync();

            Assert.Equal(ChargeMode.Conservation, c.State.DefaultMode);
            Assert.NotEqual("external-change", c.LastDecision.Reason);
            Assert.NotEqual("mode-unknown", c.LastDecision.Reason);
        }

        [Fact]
        public async Task ReadFailure_ThenExternalChangeDuringOutage_IsDetectedAsExternalChange()
        {
            var file = NextFile();
            new StateStore(file).Save(new PolicyState { HasUserPreference = true, DefaultMode = ChargeMode.Conservation, RespectExternalModeChange = true });
            var fake = new FakeBatteryController { CurrentMode = ChargeMode.Conservation };
            var logger = new AppLogger(Path.Combine(Path.GetDirectoryName(file), "logs"));
            var c = new TopUpGuard.Service.BatteryCoordinator(fake, new StateStore(file), logger);

            await c.InitializeAsync();
            Assert.Empty(fake.GetWriteCalls());

            fake.OnReadFailure = () => { fake.CurrentMode = ChargeMode.Normal; };
            fake.FailReadsRemaining = 1;
            await c.TickAsync();
            Assert.NotNull(c.LastError);

            await c.TickAsync();

            Assert.Equal("external-change", c.LastDecision.Reason);
            Assert.Equal(ChargeMode.Normal, c.State.DefaultMode);
            Assert.Empty(fake.GetWriteCalls());
        }

        [Fact]
        public async Task ManualRequest_WhenSnapshotModeUnknown_BlocksHardwareWrite()
        {
            var file = NextFile();
            var fake = new FakeBatteryController { CurrentMode = ChargeMode.Conservation };
            var logger = new AppLogger(Path.Combine(Path.GetDirectoryName(file), "logs"));
            var c = new TopUpGuard.Service.BatteryCoordinator(fake, new StateStore(file), logger);

            await c.InitializeAsync();
            fake.CurrentMode = ChargeMode.Unknown;

            await c.RequestManualModeAsync(ChargeMode.Normal);
            await c.RequestStartTopUpAsync(TimeSpan.FromHours(1), true, true);

            Assert.Empty(fake.GetWriteCalls());
            Assert.Null(c.State.TemporarySession);
            Assert.Equal(ChargeMode.Conservation, c.State.DefaultMode);
        }

        [Fact]
        public async Task UpdateThemeAndTopUpSettings_DoNotWriteHardware_AndPersist()
        {
            var file = NextFile();
            var fake = new FakeBatteryController { CurrentMode = ChargeMode.Conservation };
            var logger = new AppLogger(Path.Combine(Path.GetDirectoryName(file), "logs"));
            var store = new StateStore(file);
            var c = new TopUpGuard.Service.BatteryCoordinator(fake, store, logger);
            var updates = 0;
            c.StateUpdated += (s, e) => updates++;

            await c.InitializeAsync();
            Assert.True(await c.UpdateThemeAsync("light"));
            Assert.True(await c.UpdateTopUpSettingsAsync(60, false, true));

            Assert.Empty(fake.GetWriteCalls());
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
            var fake = new FakeBatteryController { CurrentMode = ChargeMode.Conservation };
            var logger = new AppLogger(Path.Combine(Path.GetDirectoryName(file), "logs"));
            var c = new TopUpGuard.Service.BatteryCoordinator(fake, new StateStore(file), logger);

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
            var fake = new FakeBatteryController { CurrentMode = ChargeMode.Normal, Percent = 50 };
            var logger = new AppLogger(Path.Combine(Path.GetDirectoryName(file), "logs"));
            var c = new TopUpGuard.Service.BatteryCoordinator(fake, new StateStore(file), logger);

            await c.InitializeAsync();
            await c.RequestManualModeAsync(ChargeMode.Conservation);
            Assert.Contains("日常养护", c.StatusNotice);

            await c.RequestStartTopUpAsync(TimeSpan.FromHours(2), true, true);
            Assert.Contains("临时充满", c.StatusNotice);

            fake.Percent = 99;
            await c.TickAsync();
            Assert.True(c.StatusNotice.Contains("自动恢复") || c.StatusNotice.Contains("99"), "notice was: " + c.StatusNotice);

            var savedNotice = c.StatusNotice;
            await c.TickAsync();
            await c.TickAsync();
            Assert.Equal(savedNotice, c.StatusNotice);
        }

        [Fact]
        public async Task IsManualBusy_IsTrueDuringSlowHardwareWrite_AndFalseAfterCompletion()
        {
            var file = NextFile();
            var fake = new FakeBatteryController { CurrentMode = ChargeMode.Conservation };
            var logger = new AppLogger(Path.Combine(Path.GetDirectoryName(file), "logs"));
            var c = new TopUpGuard.Service.BatteryCoordinator(fake, new StateStore(file), logger);
            await c.InitializeAsync();

            fake.BlockNextWriteOnce = true;
            var task = c.RequestManualModeAsync(ChargeMode.Normal);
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
            FakeBatteryController fake = null;
            var clock = new ClockBox(DateTimeOffset.UtcNow);
            var c = await CreateCooldownFailedCoordinator(clock, (f, fp) => { fake = f; });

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
            var fake = new FakeBatteryController { CurrentMode = ChargeMode.Conservation, Percent = 50 };
            var logger = new AppLogger(Path.Combine(Path.GetDirectoryName(file), "logs"));
            var c = new TopUpGuard.Service.BatteryCoordinator(fake, new StateStore(file), logger);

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

            fake.Percent = 99;
            await c.TickAsync();
            Assert.Single(reasons);
            Assert.Equal("topup-full", reasons[0]);
            Assert.False(string.IsNullOrEmpty(notices[0]));

            await c.TickAsync();
            Assert.Single(reasons);
        }

        [Fact]
        public async Task ExternalChange_ClearsPreviousLastError()
        {
            var file = NextFile();
            new StateStore(file).Save(new PolicyState { RespectExternalModeChange = true });
            var fake = new FakeBatteryController { CurrentMode = ChargeMode.Conservation };
            var logger = new AppLogger(Path.Combine(Path.GetDirectoryName(file), "logs"));
            var c = new TopUpGuard.Service.BatteryCoordinator(fake, new StateStore(file), logger);

            await c.InitializeAsync();
            fake.FailWritesRemaining = 1;
            await c.RequestManualModeAsync(ChargeMode.Normal);
            Assert.NotNull(c.LastError);

            fake.CurrentMode = ChargeMode.RapidCharge;
            await c.TickAsync();

            Assert.Null(c.LastError);
            Assert.Equal("external-change", c.LastDecision.Reason);
            Assert.Contains("外部", c.StatusNotice);
        }

        [Fact]
        public async Task AutoFailureCooldown_ExternalChangeDuringCooldown_ClearsCooldownAndError()
        {
            FakeBatteryController fake = null;
            var clock = new ClockBox(DateTimeOffset.UtcNow);
            var c = await CreateCooldownFailedCoordinator(clock, (f, fp) => { fake = f; }, true);
            Assert.True(c.IsInCooldown);
            fake.FailWritesRemaining = 0;

            fake.CurrentMode = ChargeMode.RapidCharge;
            await c.TickAsync();

            Assert.False(c.IsInCooldown);
            Assert.Null(c.LastError);
            Assert.Contains("外部", c.StatusNotice);
            Assert.Equal(ChargeMode.RapidCharge, c.State.DefaultMode);
        }

        [Fact]
        public async Task RequestStartTopUp_WhenAlreadyActive_PreservesSessionAndWritesNothing()
        {
            var file = NextFile();
            var fake = new FakeBatteryController { CurrentMode = ChargeMode.Conservation };
            var logger = new AppLogger(Path.Combine(Path.GetDirectoryName(file), "logs"));
            var c = new TopUpGuard.Service.BatteryCoordinator(fake, new StateStore(file), logger);

            await c.InitializeAsync();
            await c.RequestStartTopUpAsync(TimeSpan.FromHours(1), false, true);
            var deadline = c.State.TemporarySession.DeadlineUtc;
            var writesBefore = fake.GetWriteCalls().Count;

            await c.RequestStartTopUpAsync(TimeSpan.FromHours(3), true, false);

            Assert.NotNull(c.State.TemporarySession);
            Assert.Equal(deadline, c.State.TemporarySession.DeadlineUtc);
            Assert.False(c.State.TemporarySession.RestoreOnFull);
            Assert.True(c.State.TemporarySession.RestoreOnUnplug);
            Assert.Equal(writesBefore, fake.GetWriteCalls().Count);
            Assert.Contains("已在进行", c.StatusNotice);
        }

        [Fact]
        public async Task EnqueueLocalUpdate_RunsQueuedActionsStrictlyInFifoOrder()
        {
            var file = NextFile();
            var fake = new FakeBatteryController { CurrentMode = ChargeMode.Conservation };
            var logger = new AppLogger(Path.Combine(Path.GetDirectoryName(file), "logs"));
            var c = new TopUpGuard.Service.BatteryCoordinator(fake, new StateStore(file), logger);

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
        public async Task UpdateTopUpSettings_SaveFailure_RollsBackMemoryAndKeepsErrorNotice()
        {
            var file = NewCollidingStorePath();
            var fake = new FakeBatteryController { CurrentMode = ChargeMode.Conservation };
            var logger = new AppLogger(Path.Combine(Path.GetTempPath(), "BatteryCareTests", Guid.NewGuid().ToString("N"), "logs"));
            var c = new TopUpGuard.Service.BatteryCoordinator(fake, new StateStore(file), logger);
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
            var fake = new FakeBatteryController { CurrentMode = ChargeMode.Conservation };
            var logger = new AppLogger(Path.Combine(Path.GetTempPath(), "BatteryCareTests", Guid.NewGuid().ToString("N"), "logs"));
            var c = new TopUpGuard.Service.BatteryCoordinator(fake, new StateStore(file), logger);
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
        public async Task ManualCommand_WhenStateFileSaveFails_DoesNotShowPureSuccessNotice()
        {
            var file = NewCollidingStorePath();
            var fake = new FakeBatteryController { CurrentMode = ChargeMode.Conservation };
            var logger = new AppLogger(Path.Combine(Path.GetTempPath(), "BatteryCareTests", Guid.NewGuid().ToString("N"), "logs"));
            var c = new TopUpGuard.Service.BatteryCoordinator(fake, new StateStore(file), logger);
            await c.InitializeAsync();

            await c.RequestManualModeAsync(ChargeMode.Normal);

            Assert.Equal(ChargeMode.Normal, fake.CurrentMode);
            Assert.NotNull(c.LastError);
            Assert.Contains("保存", c.StatusNotice);
            var vm = BuildVmFrom(c, false);
            Assert.Equal(AccentTone.Coral, vm.StatusTone);
        }

        [Fact]
        public async Task ReportLocalNotice_DuringSlowHardwareWrite_DoesNotBlockOnGate()
        {
            var file = NextFile();
            var fake = new FakeBatteryController { CurrentMode = ChargeMode.Conservation };
            var logger = new AppLogger(Path.Combine(Path.GetDirectoryName(file), "logs"));
            var c = new TopUpGuard.Service.BatteryCoordinator(fake, new StateStore(file), logger);
            await c.InitializeAsync();

            fake.BlockNextWriteOnce = true;
            var slowWrite = c.RequestManualModeAsync(ChargeMode.Normal);
            var deadline = DateTime.UtcNow.AddSeconds(3);
            while (!fake.WriteStarted.IsSet && DateTime.UtcNow < deadline) await Task.Delay(10);
            Assert.True(fake.WriteStarted.IsSet);

            var sw = System.Diagnostics.Stopwatch.StartNew();
            c.ReportLocalNotice("ui immediate");
            sw.Stop();

            fake.ReleaseFirstWrite.Set();
            await slowWrite;

            Assert.True(sw.ElapsedMilliseconds < 400, "ReportLocalNotice blocked for " + sw.ElapsedMilliseconds + " ms");
            Assert.True(c.StatusNotice == "ui immediate" || c.StatusNotice != null);
        }

        [Fact]
        public async Task ReportLocalNotice_SuccessAfterError_ProducesConsistentGreenStatus()
        {
            var file = NextFile();
            var fake = new FakeBatteryController { CurrentMode = ChargeMode.Conservation };
            var logger = new AppLogger(Path.Combine(Path.GetDirectoryName(file), "logs"));
            var c = new TopUpGuard.Service.BatteryCoordinator(fake, new StateStore(file), logger);
            await c.InitializeAsync();
            fake.FailWritesRemaining = 1;
            await c.RequestManualModeAsync(ChargeMode.Normal);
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
            var fake = new FakeBatteryController { CurrentMode = ChargeMode.Conservation, Percent = 50 };
            var logger = new AppLogger(Path.Combine(Path.GetDirectoryName(file), "logs"));
            var c = new TopUpGuard.Service.BatteryCoordinator(fake, new StateStore(file), logger);
            await c.InitializeAsync();
            await c.RequestStartTopUpAsync(TimeSpan.FromHours(2), true, true);
            fake.Percent = 99;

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

        private async Task<TopUpGuard.Service.BatteryCoordinator> CreateCooldownFailedCoordinator(ClockBox clock, Action<FakeBatteryController, string> onCreate, bool respectExternalModeChange = false)
        {
            var file = NextFile();
            new StateStore(file).Save(new PolicyState { HasUserPreference = true, DefaultMode = ChargeMode.Conservation, RespectExternalModeChange = respectExternalModeChange });
            var fake = new FakeBatteryController { CurrentMode = ChargeMode.Normal, FailWritesRemaining = 1 };
            var logger = new AppLogger(Path.Combine(Path.GetDirectoryName(file), "logs"));
            var c = new TopUpGuard.Service.BatteryCoordinator(fake, new StateStore(file), logger, () => clock.Value);

            onCreate(fake, file);
            await c.InitializeAsync();

            Assert.Single(fake.GetWriteCalls());
            Assert.NotNull(c.LastError);
            Assert.Equal(ChargeMode.Normal, fake.CurrentMode);
            return c;
        }

        private string NextFile()
        {
            var dir = Path.Combine(Path.GetTempPath(), "BatteryCareTests", Guid.NewGuid().ToString("N"));
            _dirs.Add(dir);
            return Path.Combine(dir, "state.json");
        }

        private sealed class ClockBox
        {
            public ClockBox(DateTimeOffset initial) { Value = initial; }
            public DateTimeOffset Value { get; private set; }
            public void Advance(TimeSpan delta) { Value = Value.Add(delta); }
        }

        public sealed class FakeBatteryController : IBatteryModeController
        {
            private readonly object _sync = new object();
            private readonly List<ChargeMode> _writes = new List<ChargeMode>();
            private int _concurrentReads;
            private int _maxConcurrentReads;
            private int _failWritesRemaining;

            public FakeBatteryController()
            {
                WriteStarted = new ManualResetEventSlim(false);
                ReleaseFirstWrite = new ManualResetEventSlim(false);
            }

            public ChargeMode CurrentMode { get; set; } = ChargeMode.Normal;
            public bool IsAcOnline { get; set; } = true;
            public int? Percent { get; set; } = 50;
            public ManualResetEventSlim ReadEntered { get; set; }
            public ManualResetEventSlim ReleaseRead { get; set; }
            public ManualResetEventSlim WriteStarted { get; private set; }
            public ManualResetEventSlim ReleaseFirstWrite { get; private set; }
            public bool BlockFirstWrite { get; set; }

            private bool _blockNextWriteOnce;
            public int UnknownReadsRemaining { get; set; }
            public int FailReadsRemaining { get; set; }
            public Action OnReadFailure { get; set; }
            public bool BlockNextWriteOnce
            {
                get { lock (_sync) { return _blockNextWriteOnce; } }
                set { lock (_sync) { _blockNextWriteOnce = value; } }
            }

            public int FailWritesRemaining
            {
                get { lock (_sync) { return _failWritesRemaining; } }
                set { lock (_sync) { _failWritesRemaining = value; } }
            }

            public int MaxConcurrentReads
            {
                get { lock (_sync) { return _maxConcurrentReads; } }
            }

            public List<ChargeMode> GetWriteCalls()
            {
                lock (_sync)
                {
                    return new List<ChargeMode>(_writes);
                }
            }

            public BatterySnapshot ReadSnapshot()
            {
                lock (_sync)
                {
                    _concurrentReads++;
                    if (_concurrentReads > _maxConcurrentReads) _maxConcurrentReads = _concurrentReads;
                }

                try
                {
                    if (ReadEntered != null && ReleaseRead != null)
                    {
                        ReadEntered.Set();
                        ReleaseRead.Wait(TimeSpan.FromSeconds(5));
                    }

                    bool failRead;
                    Action onFailure;
                    lock (_sync)
                    {
                        failRead = FailReadsRemaining > 0;
                        if (failRead) FailReadsRemaining--;
                        onFailure = OnReadFailure;
                    }
                    if (failRead)
                    {
                        if (onFailure != null) onFailure();
                        throw new BatteryControlException("simulated read failure");
                    }

                    lock (_sync)
                    {
                        var mode = CurrentMode;
                        if (UnknownReadsRemaining > 0)
                        {
                            UnknownReadsRemaining--;
                            mode = ChargeMode.Unknown;
                        }
                        return new BatterySnapshot
                        {
                            Mode = mode,
                            IsAcOnline = IsAcOnline,
                            Percent = Percent,
                            SupportedModes = new List<ChargeMode> { ChargeMode.Normal, ChargeMode.Conservation, ChargeMode.RapidCharge }
                        };
                    }
                }
                finally
                {
                    lock (_sync)
                    {
                        _concurrentReads--;
                    }
                }
            }

            public void SetModeVerified(ChargeMode mode, TimeSpan verifyTimeout)
            {
                bool shouldBlock;
                lock (_sync)
                {
                    _writes.Add(mode);
                    if (_failWritesRemaining > 0)
                    {
                        _failWritesRemaining--;
                        throw new BatteryControlException("simulated firmware reject");
                    }
                    shouldBlock = _blockNextWriteOnce || (BlockFirstWrite && _writes.Count == 1);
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

                Thread.Sleep(30);
                lock (_sync)
                {
                    CurrentMode = mode;
                }
            }
        }
    }
}
