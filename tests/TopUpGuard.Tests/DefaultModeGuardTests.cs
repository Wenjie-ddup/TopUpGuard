using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using TopUpGuard.Battery;
using TopUpGuard.Diagnostics;
using TopUpGuard.Policy;
using TopUpGuard.Service;
using TopUpGuard.UI;
using Microsoft.Win32;
using Xunit;

namespace TopUpGuard.Tests
{
    public sealed class DefaultModeGuardTests
    {
        private static readonly DateTimeOffset NowUtc = new DateTimeOffset(2026, 12, 24, 2, 0, 0, TimeSpan.Zero);

        private sealed class StubController : IBatteryModeController
        {
            public ChargeMode CurrentMode = ChargeMode.Conservation;
            public int FailWritesRemaining;
            public List<ChargeMode> Writes { get; } = new List<ChargeMode>();

            public BatterySnapshot ReadSnapshot()
            {
                return new BatterySnapshot
                {
                    Mode = CurrentMode,
                    IsAcOnline = true,
                    Percent = 80,
                    SupportedModes = new List<ChargeMode> { ChargeMode.Normal, ChargeMode.Conservation, ChargeMode.RapidCharge }
                };
            }

            public void SetModeVerified(ChargeMode mode, TimeSpan timeout)
            {
                Writes.Add(mode);
                if (FailWritesRemaining > 0)
                {
                    FailWritesRemaining--;
                    throw new BatteryControlException("stub write failure");
                }
                CurrentMode = mode;
            }
        }

        private static string NewTempFile()
        {
            return Path.Combine(Path.GetTempPath(), "bc-guard-tests", Guid.NewGuid().ToString("N"), "state.json");
        }

        [Fact]
        public void RespectExternalModeChange_DefaultsToFalse_AndCloneCopiesIt()
        {
            var state = new PolicyState { HasUserPreference = true, DefaultMode = ChargeMode.Conservation };
            Assert.False(state.RespectExternalModeChange);

            state.RespectExternalModeChange = true;
            var clone = PolicyEngine.CloneState(state);
            Assert.True(clone.RespectExternalModeChange);
        }

        [Fact]
        public void StateStore_PersistsRespectExternalModeChange_AndLegacyJsonDefaultsToGuard()
        {
            var dir = Path.GetDirectoryName(NewTempFile());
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
        public void OnTick_GuardDefault_RestoresDefaultModeWhenExternalChangedToNormal()
        {
            var state = new PolicyState { HasUserPreference = true, DefaultMode = ChargeMode.Conservation };
            var snap = new BatterySnapshot { Mode = ChargeMode.Normal, IsAcOnline = true, Percent = 95 };

            var d = PolicyEngine.OnTick(state, snap, ChargeMode.Conservation, NowUtc);

            Assert.Equal(ChargeMode.Conservation, d.TargetMode);
            Assert.Equal("protect-default-restore", d.Reason);
            Assert.Equal(ChargeMode.Conservation, state.DefaultMode);
            Assert.Null(state.TemporarySession);
        }

        [Fact]
        public void OnTick_GuardDefault_AlsoRestoresWhenLastExpectedMatchesExternalNormal()
        {
            // Covers post-failure state where _lastExpectedMode was synced to external Normal
            var state = new PolicyState { HasUserPreference = true, DefaultMode = ChargeMode.Conservation };
            var snap = new BatterySnapshot { Mode = ChargeMode.Normal, IsAcOnline = true, Percent = 95 };

            var d = PolicyEngine.OnTick(state, snap, ChargeMode.Normal, NowUtc);

            Assert.Equal(ChargeMode.Conservation, d.TargetMode);
            Assert.Equal("protect-default-restore", d.Reason);
            Assert.Equal(ChargeMode.Conservation, state.DefaultMode);
        }

        [Fact]
        public void OnTick_RespectExternalEnabled_KeepsLegacyAdoptBehavior()
        {
            var state = new PolicyState { HasUserPreference = true, DefaultMode = ChargeMode.Conservation, RespectExternalModeChange = true };
            var snap = new BatterySnapshot { Mode = ChargeMode.Normal, IsAcOnline = true, Percent = 95 };

            var d = PolicyEngine.OnTick(state, snap, ChargeMode.Conservation, NowUtc);

            Assert.Null(d.TargetMode);
            Assert.Equal("external-change", d.Reason);
            Assert.Equal(ChargeMode.Normal, state.DefaultMode);
        }

        [Fact]
        public void OnTick_GuardDefault_DuringSession_DoesNotCancelSessionOrOverwriteDefault()
        {
            var state = new PolicyState { HasUserPreference = true, DefaultMode = ChargeMode.Conservation };
            PolicyEngine.OnStartTopUp(state, TimeSpan.FromHours(1), true, true, new BatterySnapshot { Mode = ChargeMode.Conservation }, NowUtc);
            var externalSnap = new BatterySnapshot { Mode = ChargeMode.Conservation, IsAcOnline = true, Percent = 80 };

            var d = PolicyEngine.OnTick(state, externalSnap, ChargeMode.Normal, NowUtc);

            Assert.NotNull(state.TemporarySession);
            Assert.Equal(ChargeMode.Conservation, state.DefaultMode);
            Assert.Equal(ChargeMode.Normal, d.TargetMode);
            Assert.Equal("topup-keep", d.Reason);
        }

        [Fact]
        public async Task Coordinator_Tick_GuardDefault_WritesDefaultBackAndKeepsSavedDefaultAndNotice()
        {
            var file = NewTempFile();
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            new StateStore(file).Save(new PolicyState { HasUserPreference = true, DefaultMode = ChargeMode.Conservation });
            var stub = new StubController { CurrentMode = ChargeMode.Conservation };
            var c = new BatteryCoordinator(stub, new StateStore(file), new AppLogger(Path.Combine(Path.GetDirectoryName(file), "logs")));

            await c.InitializeAsync();
            stub.CurrentMode = ChargeMode.Normal; // external switch behind coordinator's back
            await c.TickAsync();

            Assert.Equal(ChargeMode.Conservation, stub.CurrentMode);
            Assert.Equal(ChargeMode.Conservation, c.LastSnapshot.Mode);
            Assert.Equal(ChargeMode.Conservation, c.State.DefaultMode);
            Assert.Equal("protect-default-restore", c.LastDecision.Reason);
            Assert.Equal(ChargeMode.Conservation, new StateStore(file).Load().DefaultMode);
            Assert.Contains("日常养护", c.StatusNotice);
            Assert.Equal("protect-default-restore", c.LastDecision.Reason);
            Assert.Null(c.LastError);
        }

        [Fact]
        public async Task Coordinator_GuardRestore_FailureEntersCooldownAndDoesNotLoopEveryTick()
        {
            var file = NewTempFile();
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            new StateStore(file).Save(new PolicyState { HasUserPreference = true, DefaultMode = ChargeMode.Conservation });
            var stub = new StubController { CurrentMode = ChargeMode.Conservation };
            var c = new BatteryCoordinator(stub, new StateStore(file), new AppLogger(Path.Combine(Path.GetDirectoryName(file), "logs")));

            await c.InitializeAsync();
            stub.CurrentMode = ChargeMode.Normal;
            stub.FailWritesRemaining = 1;
            await c.TickAsync();
            Assert.True(c.IsInCooldown);
            Assert.NotNull(c.LastError);

            stub.FailWritesRemaining = 0;
            await c.TickAsync();
            Assert.Single(stub.Writes);
            Assert.Equal(ChargeMode.Normal, stub.CurrentMode);
            Assert.Equal("cooldown-skip", c.LastDecision.Reason);
        }

        [Fact]
        public async Task Coordinator_UpdateRespectExternalModeAsync_PersistsAndAllowsLegacyAdopt()
        {
            var file = NewTempFile();
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            new StateStore(file).Save(new PolicyState { HasUserPreference = true, DefaultMode = ChargeMode.Conservation });
            var stub = new StubController { CurrentMode = ChargeMode.Conservation };
            var c = new BatteryCoordinator(stub, new StateStore(file), new AppLogger(Path.Combine(Path.GetDirectoryName(file), "logs")));

            await c.InitializeAsync();
            var ok = await c.UpdateRespectExternalModeAsync(true);
            Assert.True(ok);
            Assert.True(c.State.RespectExternalModeChange);
            Assert.True(new StateStore(file).Load().RespectExternalModeChange);

            stub.CurrentMode = ChargeMode.Normal;
            await c.TickAsync();
            Assert.Equal("external-change", c.LastDecision.Reason);
            Assert.Equal(ChargeMode.Normal, c.State.DefaultMode);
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
    }
}
