using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using TopUpGuard.Battery;
using TopUpGuard.Control;
using TopUpGuard.Diagnostics;
using TopUpGuard.Localization;
using TopUpGuard.Policy;
using TopUpGuard.Service;
using TopUpGuard.Tests.Fakes;
using TopUpGuard.UI;
using Microsoft.Win32;
using Xunit;

namespace TopUpGuard.Tests
{
    public sealed class DefaultModeGuardTests : IDisposable
    {
        private static readonly DateTimeOffset NowUtc = new DateTimeOffset(2026, 12, 24, 2, 0, 0, TimeSpan.Zero);
        private readonly List<string> _dirs = new List<string>();

        [Fact]
        public void RespectExternalModeChange_DefaultsToFalse_AndCloneCopiesIt()
        {
            var state = new PolicyState { HasUserPreference = true, DefaultMode = ChargeMode.Conservation, DefaultProtection = ModeTarget("Storage") };
            Assert.False(state.RespectExternalModeChange);

            state.RespectExternalModeChange = true;
            var clone = PolicyEngine.CloneState(state);
            Assert.True(clone.RespectExternalModeChange);
            Assert.True(clone.DefaultProtection.Equals(ModeTarget("Storage")));
        }

        [Fact]
        public void StateStore_PersistsRespectExternalModeChange_AndLegacyJsonDefaultsToGuard()
        {
            var dir = Path.Combine(Path.GetTempPath(), "bc-guard-tests", Guid.NewGuid().ToString("N"));
            _dirs.Add(dir);
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, "state.json");
            new StateStore(file).Save(new PolicyState { RespectExternalModeChange = true });
            Assert.True(new StateStore(file).Load().RespectExternalModeChange);

            File.WriteAllText(file, "{\"Version\":1,\"HasUserPreference\":true,\"DefaultMode\":1,\"ThemeName\":\"dark\",\"TopUpDurationMinutes\":120,\"DefaultRestoreOnFull\":true,\"DefaultRestoreOnUnplug\":true,\"UpdatedAtUtc\":\"2026-12-24T00:00:00Z\"}");
            var legacy = new StateStore(file).Load();
            Assert.False(legacy.RespectExternalModeChange);
            Assert.Equal(ChargeMode.Conservation, legacy.DefaultMode);
        }

        [Fact]
        public void OnTick_GuardDefault_RestoresDefaultProtectionWhenExternalChangedToNormal()
        {
            var provider = Provider();
            var state = new PolicyState { HasUserPreference = true, DefaultProtection = ModeTarget("Storage"), DefaultMode = ChargeMode.Conservation };
            var snap = Snap(ModeTarget("Normal"), percent: 95);

            var d = PolicyEngine.OnTick(state, snap, ModeTarget("Storage"), provider, NowUtc);

            Assert.True(ModeTarget("Storage").Equals(d.Target));
            Assert.Equal("protect-default-restore", d.Reason);
            Assert.True(ModeTarget("Storage").Equals(state.DefaultProtection));
            Assert.Null(state.TemporarySession);
        }

        [Fact]
        public void OnTick_GuardDefault_AlsoRestoresWhenLastExpectedMatchesExternalNormal()
        {
            var provider = Provider();
            var state = new PolicyState { HasUserPreference = true, DefaultProtection = ModeTarget("Storage") };
            var snap = Snap(ModeTarget("Normal"), percent: 95);

            var d = PolicyEngine.OnTick(state, snap, ModeTarget("Normal"), provider, NowUtc);

            Assert.True(ModeTarget("Storage").Equals(d.Target));
            Assert.Equal("protect-default-restore", d.Reason);
            Assert.True(ModeTarget("Storage").Equals(state.DefaultProtection));
        }

        [Fact]
        public void OnTick_RespectExternalEnabled_KeepsLegacyAdoptBehavior()
        {
            var provider = Provider();
            var state = new PolicyState { HasUserPreference = true, DefaultProtection = ModeTarget("Storage"), DefaultMode = ChargeMode.Conservation, RespectExternalModeChange = true };
            var snap = Snap(ModeTarget("Normal"), percent: 95);

            var d = PolicyEngine.OnTick(state, snap, ModeTarget("Storage"), provider, NowUtc);

            Assert.Null(d.Target);
            Assert.Equal("external-change", d.Reason);
            Assert.True(ModeTarget("Normal").Equals(state.DefaultProtection));
            Assert.Equal(ChargeMode.Normal, state.DefaultMode);
        }

        [Fact]
        public void OnTick_GuardDefault_DuringSession_DoesNotCancelSessionOrOverwriteDefault()
        {
            var provider = Provider();
            var state = new PolicyState { HasUserPreference = true, DefaultProtection = ModeTarget("Storage"), DefaultMode = ChargeMode.Conservation };
            PolicyEngine.OnStartTopUp(state, TimeSpan.FromHours(1), true, true, Snap(ModeTarget("Storage")), provider, NowUtc);
            var externalSnap = Snap(ModeTarget("Storage"), percent: 80);

            var d = PolicyEngine.OnTick(state, externalSnap, ModeTarget("Normal"), provider, NowUtc);

            Assert.NotNull(state.TemporarySession);
            Assert.True(ModeTarget("Storage").Equals(state.DefaultProtection));
            Assert.True(ModeTarget("Normal").Equals(d.Target));
            Assert.Equal("topup-keep", d.Reason);
        }

        [Fact]
        public async Task Coordinator_Tick_GuardDefault_WritesDefaultBackAndKeepsSavedDefaultAndNotice()
        {
            var file = NewTempFile();
            new StateStore(file).Save(new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = ModeTarget("Storage"),
                DefaultMode = ChargeMode.Conservation
            });
            var fake = Provider(current: ModeTarget("Storage"));
            var c = NewCoordinator(fake, file);

            await c.InitializeAsync();
            fake.Snapshot.CurrentTarget = ModeTarget("Normal");
            await c.TickAsync();

            Assert.True(ModeTarget("Storage").Equals(fake.Snapshot.CurrentTarget));
            Assert.True(ModeTarget("Storage").Equals(c.LastSnapshot.CurrentTarget));
            Assert.True(ModeTarget("Storage").Equals(c.State.DefaultProtection));
            Assert.Equal("protect-default-restore", c.LastDecision.Reason);
            Assert.True(ModeTarget("Storage").Equals(new StateStore(file).Load().DefaultProtection));
            Assert.Equal(c.Localizer.T("StatusProtectDefaultRestored"), c.StatusNotice);
            Assert.Contains("日常保护", c.StatusNotice);
            Assert.Null(c.LastError);
        }

        [Fact]
        public async Task Coordinator_GuardRestore_FailureEntersCooldownAndDoesNotLoopEveryTick()
        {
            var file = NewTempFile();
            new StateStore(file).Save(new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = ModeTarget("Storage"),
                DefaultMode = ChargeMode.Conservation
            });
            var fake = Provider(current: ModeTarget("Storage"));
            var c = NewCoordinator(fake, file);

            await c.InitializeAsync();
            fake.Snapshot.CurrentTarget = ModeTarget("Normal");
            fake.FailAppliesRemaining = 1;
            await c.TickAsync();
            Assert.True(c.IsInCooldown);
            Assert.NotNull(c.LastError);

            fake.ApplyException = null;
            await c.TickAsync();
            Assert.Single(fake.AppliedTargets);
            Assert.True(ModeTarget("Normal").Equals(fake.Snapshot.CurrentTarget));
            Assert.Equal("cooldown-skip", c.LastDecision.Reason);
        }

        [Fact]
        public async Task Coordinator_UpdateRespectExternalModeAsync_PersistsAndAllowsLegacyAdopt()
        {
            var file = NewTempFile();
            new StateStore(file).Save(new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = ModeTarget("Storage"),
                DefaultMode = ChargeMode.Conservation
            });
            var fake = Provider(current: ModeTarget("Storage"));
            var c = NewCoordinator(fake, file);

            await c.InitializeAsync();
            var ok = await c.UpdateRespectExternalModeAsync(true);
            Assert.True(ok);
            Assert.True(c.State.RespectExternalModeChange);
            Assert.True(new StateStore(file).Load().RespectExternalModeChange);

            fake.Snapshot.CurrentTarget = ModeTarget("Normal");
            await c.TickAsync();
            Assert.Equal("external-change", c.LastDecision.Reason);
            Assert.True(ModeTarget("Normal").Equals(c.State.DefaultProtection));
        }

        [Fact]
        public async Task DefaultProtection_NullFromFreshStoreLoad_IsHandledAndReconciled()
        {
            var dir = Path.Combine(Path.GetTempPath(), "bc-guard-tests", Guid.NewGuid().ToString("N"));
            _dirs.Add(dir);
            var file = Path.Combine(dir, "state.json");

            var fresh = new StateStore(file).Load();
            Assert.Null(fresh.DefaultProtection);
            Assert.False(File.Exists(file));

            var provider = Provider(current: ModeTarget("Storage"));
            var c = NewCoordinator(provider, file);
            await c.InitializeAsync();

            Assert.NotNull(c.State.DefaultProtection);
            Assert.True(c.State.DefaultProtection.Equals(ModeTarget("Storage")));
            Assert.True(c.State.HasUserPreference);
            Assert.Null(c.State.TemporarySession);
            Assert.Empty(provider.AppliedTargets);
            Assert.True(File.Exists(file));
            Assert.NotNull(new StateStore(file).Load().DefaultProtection);
            Assert.True(c.State.DefaultProtection.Equals(c.LastSnapshot.CurrentTarget));

            var existingState = new PolicyState { HasUserPreference = true, DefaultProtection = null };
            var startDecision = PolicyEngine.OnStartup(existingState, Snap(ModeTarget("Normal")), provider, NowUtc);
            Assert.NotNull(existingState.DefaultProtection);
            Assert.True(existingState.DefaultProtection.Equals(provider.RecommendedTarget));
            Assert.True(startDecision.Target.Equals(provider.RecommendedTarget));

            var tickState = new PolicyState { HasUserPreference = true, DefaultProtection = null };
            var tickDecision = PolicyEngine.OnTick(tickState, Snap(ModeTarget("Storage")), ModeTarget("Storage"), provider, NowUtc);
            Assert.NotNull(tickState.DefaultProtection);
            Assert.True(tickState.DefaultProtection.Equals(ModeTarget("Storage")));
            Assert.Null(tickDecision.Target);
        }

        [Fact]
        public async Task DefaultProtection_NullFromCorruptStoreBackup_IsHandledWithoutCrash()
        {
            var dir = Path.Combine(Path.GetTempPath(), "bc-guard-tests", Guid.NewGuid().ToString("N"));
            _dirs.Add(dir);
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, "state.json");
            File.WriteAllText(file, "{\"Version\":1,\"HasUserPreference\":");

            var loaded = new StateStore(file).Load();
            Assert.Null(loaded.DefaultProtection);
            Assert.Single(Directory.GetFiles(dir, "state.json.corrupt-*.bak"));

            var provider = Provider(current: ModeTarget("Storage"));
            var c = NewCoordinator(provider, file);
            await c.InitializeAsync();

            Assert.NotNull(c.State.DefaultProtection);
            Assert.True(c.State.HasUserPreference);
            Assert.Empty(provider.AppliedTargets);
        }

        [Fact]
        public void PowerEvents_TriggerTickForAcStatusChangeAndResume()
        {
            Assert.True(TrayApplicationContext.ShouldTickOnPowerModeChange(PowerModes.StatusChange));
            Assert.True(TrayApplicationContext.ShouldTickOnPowerModeChange(PowerModes.Resume));
            Assert.False(TrayApplicationContext.ShouldTickOnPowerModeChange(PowerModes.Suspend));

            Assert.True(MainForm.ShouldTickOnPowerBroadcast(0x8013));
            Assert.True(MainForm.ShouldTickOnPowerBroadcast(0x000A));
            Assert.False(MainForm.ShouldTickOnPowerBroadcast(0x0004));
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

        private static FakeProvider Provider(ProtectionTarget current = null)
        {
            var p = new FakeProvider
            {
                VendorKey = "lenovo",
                RecommendedTarget = ModeTarget("Storage"),
                FullTarget = ModeTarget("Normal"),
                Snapshot = new ChargeSnapshot
                {
                    CurrentTarget = (current ?? ModeTarget("Storage")).Clone(),
                    IsAcOnline = true,
                    Percent = 80
                }
            };
            return p;
        }

        private static BatteryCoordinator NewCoordinator(FakeProvider fake, string file)
        {
            return new BatteryCoordinator(
                fake,
                new StateStore(file),
                new AppLogger(Path.Combine(Path.GetDirectoryName(file), "logs")),
                localizer: new Localizer("zh-CN"));
        }

        private static ProtectionTarget ModeTarget(string id)
        {
            return new ProtectionTarget { Kind = "mode", OptionId = id };
        }

        private static ChargeSnapshot Snap(ProtectionTarget current, int? percent = 50)
        {
            return new ChargeSnapshot { CurrentTarget = current?.Clone(), IsAcOnline = true, Percent = percent };
        }

        private string NewTempFile()
        {
            var dir = Path.Combine(Path.GetTempPath(), "bc-guard-tests", Guid.NewGuid().ToString("N"));
            _dirs.Add(dir);
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "state.json");
        }
    }
}
