using System;
using System.Drawing;
using TopUpGuard.Battery;
using TopUpGuard.Control;
using TopUpGuard.Localization;
using TopUpGuard.Policy;
using TopUpGuard.UI;
using Xunit;

namespace TopUpGuard.Tests
{
    public sealed class UiTextTests
    {
        [Fact]
        public void ModeDisplayName_MapsAllModes()
        {
            Assert.Equal("满充模式", UiText.ModeDisplayName(ChargeMode.Normal));
            Assert.Equal("日常养护", UiText.ModeDisplayName(ChargeMode.Conservation));
            Assert.Equal("智能快充", UiText.ModeDisplayName(ChargeMode.RapidCharge));
            Assert.Equal("未知", UiText.ModeDisplayName(ChargeMode.Unknown));
            Assert.Equal("Full Charge", UiText.ModeDisplayName(ChargeMode.Normal, new Localizer("en-US")));
            Assert.Equal("Daily Care", UiText.ModeDisplayName(ChargeMode.Conservation, new Localizer("en-US")));
            Assert.Equal("Quick Charge", UiText.ModeDisplayName(ChargeMode.RapidCharge, new Localizer("en-US")));
        }

        [Fact]
        public void ReasonDisplayName_HandlesKnownNullAndUnknown()
        {
            Assert.Equal("手动切换", UiText.ReasonDisplayName("manual"));
            Assert.Equal("检测到外部程序修改", UiText.ReasonDisplayName("external-change"));
            Assert.False(string.IsNullOrEmpty(UiText.ReasonDisplayName(null)));
            Assert.False(string.IsNullOrEmpty(UiText.ReasonDisplayName("some-unmapped-reason")));
            Assert.Equal("Manual switch", UiText.ReasonDisplayName("manual", new Localizer("en-US")));
        }

        [Fact]
        public void FormatDuration_FormatsHoursMinutesSeconds()
        {
            Assert.Equal("02:05:06", UiText.FormatDuration(TimeSpan.FromHours(2).Add(TimeSpan.FromMinutes(5)).Add(TimeSpan.FromSeconds(6))));
            Assert.Equal("00:00:00", UiText.FormatDuration(TimeSpan.FromSeconds(-10)));
        }

        [Fact]
        public void FormatTrayTooltip_NeverExceedsWinFormsLimit()
        {
            var now = new DateTimeOffset(2026, 12, 22, 4, 0, 0, TimeSpan.Zero);
            var state = new PolicyState
            {
                TemporarySession = new TemporaryTopUpSession
                {
                    StartedUtc = now.AddMinutes(-1),
                    DeadlineUtc = now.AddHours(2).AddMinutes(-1)
                }
            };
            var snapshot = new ChargeSnapshot { CurrentTarget = ModeTarget("Normal"), IsAcOnline = true, Percent = 95 };
            var tip = UiText.FormatTrayTooltip(snapshot, state, now);
            Assert.True(tip.Length <= 63, "tooltip length was " + tip.Length);
            Assert.Contains("临时充满", tip);
            Assert.Contains("01:59", tip);

            var idleState = new PolicyState();
            var idleSnapshot = new ChargeSnapshot { CurrentTarget = ModeTarget("Storage"), IsAcOnline = true, Percent = null };
            var idleTip = UiText.FormatTrayTooltip(idleSnapshot, idleState, now);
            Assert.Contains("--", idleTip);
            Assert.True(idleTip.Length <= 63);
        }

        [Fact]
        public void FormatStatusSummary_ShowsHealthRatioAndProtectionHintWithoutHardcodedRange()
        {
            var now = new DateTimeOffset(2026, 12, 22, 4, 0, 0, TimeSpan.Zero);
            var snapshot = new ChargeSnapshot
            {
                DesignCapacityMWh = 85000,
                FullChargeCapacityMWh = 75980,
                CycleCount = 187,
                TemperatureC = 26,
                Percent = 90,
                IsAcOnline = true,
                IsChargingNow = true,
                CurrentTarget = ModeTarget("Storage")
            };
            var state = new PolicyState();

            var summary = UiText.FormatStatusSummary(snapshot, state, now, new Localizer("zh-CN"));
            Assert.Contains("89.4%", summary);
            Assert.Contains("日常养护", summary);
            Assert.DoesNotContain("75–80", summary);
            Assert.DoesNotContain("75-80", summary);

            snapshot.CurrentTarget = ModeTarget("Normal");
            var fullSummary = UiText.FormatStatusSummary(snapshot, state, now, new Localizer("zh-CN"));
            Assert.Contains("电池保护未启用", fullSummary);
            Assert.DoesNotContain("75–80", fullSummary);

            var enSummary = UiText.FormatStatusSummary(snapshot, state, now, new Localizer("en-US"));
            Assert.Contains("Full Charge", UiText.FormatTrayTooltip(snapshot, state, now, new Localizer("en-US")));
            Assert.DoesNotContain("日常", enSummary);
        }

        [Fact]
        public void TrayIconRenderer_AccentFor_ReflectsModeAndSession()
        {
            var now = new DateTimeOffset(2026, 12, 22, 4, 0, 0, TimeSpan.Zero);
            var sessionState = new PolicyState
            {
                TemporarySession = new TemporaryTopUpSession { StartedUtc = now, DeadlineUtc = now.AddHours(1) }
            };
            Assert.Equal(Color.DarkOrange, TopUpGuard.UI.TrayIconRenderer.AccentFor(new ChargeSnapshot { CurrentTarget = ModeTarget("Storage") }, sessionState, now));

            var idleState = new PolicyState();
            Assert.Equal(Color.SeaGreen, TopUpGuard.UI.TrayIconRenderer.AccentFor(new ChargeSnapshot { CurrentTarget = ModeTarget("Storage") }, idleState, now));
            Assert.Equal(Color.DodgerBlue, TopUpGuard.UI.TrayIconRenderer.AccentFor(new ChargeSnapshot { CurrentTarget = ModeTarget("Quick") }, idleState, now));
            Assert.Equal(Color.Goldenrod, TopUpGuard.UI.TrayIconRenderer.AccentFor(new ChargeSnapshot { CurrentTarget = ModeTarget("Normal") }, idleState, now));
            Assert.Equal(Color.Gray, TopUpGuard.UI.TrayIconRenderer.AccentFor(new ChargeSnapshot { CurrentTarget = null }, idleState, now));
        }

        private static ProtectionTarget ModeTarget(string id)
        {
            return new ProtectionTarget { Kind = "mode", OptionId = id };
        }
    }
}
