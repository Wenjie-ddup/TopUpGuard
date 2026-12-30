using System;
using System.Collections.Generic;
using TopUpGuard.Battery;
using TopUpGuard.Control;
using TopUpGuard.Localization;
using TopUpGuard.Policy;
using TopUpGuard.UI;
using Xunit;

namespace TopUpGuard.Tests
{
    public sealed class DashboardViewModelTests
    {
        private static readonly DateTimeOffset NowUtc = new DateTimeOffset(2026, 12, 23, 2, 0, 0, TimeSpan.Zero);

        [Fact]
        public void Build_ConservationMode_ComputesHeroMetricsAndTones()
        {
            var vm = DashboardViewModelBuilder.Build(BaseInputs(new ChargeSnapshot
            {
                CurrentTarget = ModeTarget("Storage"),
                ActiveOptionId = "Storage",
                IsAcOnline = true,
                IsChargingNow = false,
                Percent = 76,
                DesignCapacityMWh = 85000,
                FullChargeCapacityMWh = 75980,
                CycleCount = 187,
                TemperatureC = 26,
                VoltageMv = 17750,
                PowerWatts = 0.0
            }, new PolicyState()));

            Assert.Equal("76", vm.PercentText);
            Assert.Equal(AccentTone.Green, vm.Accent);
            Assert.Equal("日常养护中", vm.BadgeText);
            Assert.Equal(SegmentOption.Conservation, vm.SelectedSegment);
            Assert.Equal("89.4%", vm.HealthValue);
            Assert.Equal("187 次", vm.CyclesValue);
            Assert.Equal("26°C", vm.TempValue);
            Assert.Equal("17.8 V", vm.VoltageValue);
            Assert.Equal(AccentTone.Green, vm.StatusTone);
            Assert.True(vm.ThemeIsDark);
            Assert.True(vm.TopUpSettingsEnabled);
            Assert.True(vm.CtaEnabled);
            Assert.False(vm.CtaIsCancelStyle);
        }

        [Fact]
        public void Build_ActiveTopUpSession_LocksSettingsAndShowsExactCountdown()
        {
            var state = new PolicyState
            {
                DefaultMode = ChargeMode.Conservation,
                TemporarySession = new TemporaryTopUpSession
                {
                    StartedUtc = NowUtc,
                    DeadlineUtc = NowUtc.AddMinutes(90),
                    RestoreOnFull = false,
                    RestoreOnUnplug = true
                }
            };
            var snap = new ChargeSnapshot { CurrentTarget = ModeTarget("Normal"), ActiveOptionId = "Normal", IsAcOnline = true, IsChargingNow = true, Percent = 92 };
            var vm = DashboardViewModelBuilder.Build(BaseInputs(snap, state));

            Assert.Equal(AccentTone.Cyan, vm.Accent);
            Assert.Equal("临时充满中", vm.BadgeText);
            Assert.Equal(SegmentOption.None, vm.SelectedSegment);
            Assert.False(vm.TopUpSettingsEnabled);
            Assert.True(vm.CtaIsCancelStyle);
            Assert.Contains("取消", vm.CtaText);
            Assert.True(vm.CtaEnabled);
            Assert.Equal("剩余 01:30:00", vm.CountdownMainText);
            Assert.False(vm.RestoreOnFullChecked);
            Assert.True(vm.RestoreOnUnplugChecked);
            Assert.False(vm.ModeSelectionEnabled);
        }

        [Fact]
        public void Build_ManualBusy_DisablesCtaAndSettingsWithBusyText()
        {
            var input = BaseInputs(new ChargeSnapshot { CurrentTarget = ModeTarget("Storage"), IsAcOnline = true, IsChargingNow = false, Percent = 80 }, new PolicyState());
            input.IsManualBusy = true;
            var vm = DashboardViewModelBuilder.Build(input);

            Assert.False(vm.CtaEnabled);
            Assert.False(vm.TopUpSettingsEnabled);
            Assert.Contains("正在", vm.CtaText);
        }

        [Fact]
        public void Build_Cooldown_ShowsAmberCooldownStatus()
        {
            var input = BaseInputs(new ChargeSnapshot { CurrentTarget = ModeTarget("Normal"), IsAcOnline = true, Percent = 80 }, new PolicyState());
            input.IsInCooldown = true;
            input.LastError = "firmware timeout";
            var vm = DashboardViewModelBuilder.Build(input);

            Assert.Equal(AccentTone.Amber, vm.StatusTone);
            Assert.Contains("冷却", vm.StatusText);
        }

        [Fact]
        public void Build_SuccessNotice_ShowsGreenPersistentNotice()
        {
            var input = BaseInputs(new ChargeSnapshot { CurrentTarget = ModeTarget("Storage"), IsAcOnline = true, Percent = 80 }, new PolicyState { ThemeName = "light" });
            input.StatusNotice = "已切换：日常养护";
            var vm = DashboardViewModelBuilder.Build(input);

            Assert.Equal(AccentTone.Green, vm.StatusTone);
            Assert.Equal("已切换：日常养护", vm.StatusText);
            Assert.False(vm.ThemeIsDark);
        }

        [Fact]
        public void ViewModel_ValueEquality_DrivesNoOpRepaintSuppression()
        {
            var input = BaseInputs(new ChargeSnapshot { CurrentTarget = ModeTarget("Storage"), IsAcOnline = true, Percent = 76 }, new PolicyState());
            var vm1 = DashboardViewModelBuilder.Build(input);
            var vm2 = DashboardViewModelBuilder.Build(input);
            Assert.Equal(vm1, vm2);
            Assert.Equal(vm1.GetHashCode(), vm2.GetHashCode());

            vm2.StatusText = "改了状态";
            Assert.False(vm1.Equals(vm2));
            Assert.False(vm1.Equals(null));
        }

        private static ProtectionTarget ModeTarget(string id)
        {
            return new ProtectionTarget { Kind = "mode", OptionId = id };
        }

        private static DashboardInputs BaseInputs(ChargeSnapshot snap, PolicyState state)
        {
            return new DashboardInputs
            {
                Snapshot = snap,
                State = state,
                LastError = null,
                StatusNotice = "就绪",
                NowUtc = NowUtc,
                StartupEnabled = false,
                Localizer = new Localizer("zh-CN"),
                ControlStyle = LimitControlStyle.VendorModes,
                SupportLevel = SupportLevel.Verified,
                IsControlAvailable = true,
                FullChargeTargetAvailable = true,
                Options = new List<LimitOption>
                {
                    new LimitOption { RegionId = "mode-conservation", Id = "Storage", Title = "日常养护", Subtitle = "固件区间", IconKey = "leaf", Target = ModeTarget("Storage") },
                    new LimitOption { RegionId = "mode-normal", Id = "Normal", Title = "满充模式", Subtitle = "100%", IconKey = "plug", Target = ModeTarget("Normal") },
                    new LimitOption { RegionId = "mode-rapid", Id = "Quick", Title = "智能快充", Subtitle = "极速", IconKey = "bolt", Target = ModeTarget("Quick") }
                }
            };
        }
    }
}
