using System;
using System.Globalization;
using TopUpGuard.Battery;
using TopUpGuard.Control;
using TopUpGuard.Policy;

namespace TopUpGuard.UI
{
    public enum AccentTone
    {
        Green = 0,
        Cyan = 1,
        Indigo = 2,
        Amber = 3,
        Coral = 4,
        Muted = 5
    }

    public enum SegmentOption
    {
        None = 0,
        Conservation = 1,
        Normal = 2,
        Rapid = 3
    }

    public sealed class DashboardInputs
    {
        public ChargeSnapshot Snapshot { get; set; }
        public PolicyState State { get; set; }
        public string LastError { get; set; }
        public string StatusNotice { get; set; }
        public bool IsInCooldown { get; set; }
        public bool IsManualBusy { get; set; }
        public bool StartupEnabled { get; set; }
        public bool ExportBusy { get; set; }
        public DateTimeOffset NowUtc { get; set; }
    }

    public sealed class DashboardViewModel : IEquatable<DashboardViewModel>
    {
        public DashboardViewModel()
        {
            PercentText = string.Empty;
            BadgeText = string.Empty;
            ModeTitleText = string.Empty;
            PowerStatusText = string.Empty;
            HealthLabel = string.Empty;
            HealthValue = string.Empty;
            CyclesLabel = string.Empty;
            CyclesValue = string.Empty;
            TempLabel = string.Empty;
            TempValue = string.Empty;
            VoltageLabel = string.Empty;
            VoltageValue = string.Empty;
            ModeHintText = string.Empty;
            CountdownMainText = string.Empty;
            CountdownSubText = string.Empty;
            CtaText = string.Empty;
            StatusText = string.Empty;
        }

        public string PercentText { get; set; }
        public AccentTone Accent { get; set; }
        public string BadgeText { get; set; }
        public string ModeTitleText { get; set; }
        public string PowerStatusText { get; set; }
        public string HealthLabel { get; set; }
        public string HealthValue { get; set; }
        public string CyclesLabel { get; set; }
        public string CyclesValue { get; set; }
        public string TempLabel { get; set; }
        public string TempValue { get; set; }
        public string VoltageLabel { get; set; }
        public string VoltageValue { get; set; }
        public SegmentOption SelectedSegment { get; set; }
        public bool ModeSelectionEnabled { get; set; }
        public string ModeHintText { get; set; }
        public bool TopUpSettingsEnabled { get; set; }
        public int DurationMinutes { get; set; }
        public bool RestoreOnFullChecked { get; set; }
        public bool RestoreOnUnplugChecked { get; set; }
        public string CountdownMainText { get; set; }
        public string CountdownSubText { get; set; }
        public string CtaText { get; set; }
        public bool CtaEnabled { get; set; }
        public bool CtaIsCancelStyle { get; set; }
        public bool StartupChecked { get; set; }
        public bool FooterActionsEnabled { get; set; }
        public AccentTone StatusTone { get; set; }
        public string StatusText { get; set; }
        public bool ThemeIsDark { get; set; }

        public bool Equals(DashboardViewModel other)
        {
            if (ReferenceEquals(null, other)) return false;
            if (ReferenceEquals(this, other)) return true;

            return string.Equals(PercentText, other.PercentText, StringComparison.Ordinal)
                && Accent == other.Accent
                && string.Equals(BadgeText, other.BadgeText, StringComparison.Ordinal)
                && string.Equals(ModeTitleText, other.ModeTitleText, StringComparison.Ordinal)
                && string.Equals(PowerStatusText, other.PowerStatusText, StringComparison.Ordinal)
                && string.Equals(HealthLabel, other.HealthLabel, StringComparison.Ordinal)
                && string.Equals(HealthValue, other.HealthValue, StringComparison.Ordinal)
                && string.Equals(CyclesLabel, other.CyclesLabel, StringComparison.Ordinal)
                && string.Equals(CyclesValue, other.CyclesValue, StringComparison.Ordinal)
                && string.Equals(TempLabel, other.TempLabel, StringComparison.Ordinal)
                && string.Equals(TempValue, other.TempValue, StringComparison.Ordinal)
                && string.Equals(VoltageLabel, other.VoltageLabel, StringComparison.Ordinal)
                && string.Equals(VoltageValue, other.VoltageValue, StringComparison.Ordinal)
                && SelectedSegment == other.SelectedSegment
                && ModeSelectionEnabled == other.ModeSelectionEnabled
                && string.Equals(ModeHintText, other.ModeHintText, StringComparison.Ordinal)
                && TopUpSettingsEnabled == other.TopUpSettingsEnabled
                && DurationMinutes == other.DurationMinutes
                && RestoreOnFullChecked == other.RestoreOnFullChecked
                && RestoreOnUnplugChecked == other.RestoreOnUnplugChecked
                && string.Equals(CountdownMainText, other.CountdownMainText, StringComparison.Ordinal)
                && string.Equals(CountdownSubText, other.CountdownSubText, StringComparison.Ordinal)
                && string.Equals(CtaText, other.CtaText, StringComparison.Ordinal)
                && CtaEnabled == other.CtaEnabled
                && CtaIsCancelStyle == other.CtaIsCancelStyle
                && StartupChecked == other.StartupChecked
                && FooterActionsEnabled == other.FooterActionsEnabled
                && StatusTone == other.StatusTone
                && string.Equals(StatusText, other.StatusText, StringComparison.Ordinal)
                && ThemeIsDark == other.ThemeIsDark;
        }

        public override bool Equals(object obj)
        {
            return Equals(obj as DashboardViewModel);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = 17;
                hash = hash * 31 + (PercentText != null ? PercentText.GetHashCode() : 0);
                hash = hash * 31 + Accent.GetHashCode();
                hash = hash * 31 + (BadgeText != null ? BadgeText.GetHashCode() : 0);
                hash = hash * 31 + (ModeTitleText != null ? ModeTitleText.GetHashCode() : 0);
                hash = hash * 31 + (PowerStatusText != null ? PowerStatusText.GetHashCode() : 0);
                hash = hash * 31 + (HealthValue != null ? HealthValue.GetHashCode() : 0);
                hash = hash * 31 + (CyclesValue != null ? CyclesValue.GetHashCode() : 0);
                hash = hash * 31 + (TempValue != null ? TempValue.GetHashCode() : 0);
                hash = hash * 31 + (VoltageValue != null ? VoltageValue.GetHashCode() : 0);
                hash = hash * 31 + SelectedSegment.GetHashCode();
                hash = hash * 31 + ModeSelectionEnabled.GetHashCode();
                hash = hash * 31 + (ModeHintText != null ? ModeHintText.GetHashCode() : 0);
                hash = hash * 31 + TopUpSettingsEnabled.GetHashCode();
                hash = hash * 31 + DurationMinutes.GetHashCode();
                hash = hash * 31 + RestoreOnFullChecked.GetHashCode();
                hash = hash * 31 + RestoreOnUnplugChecked.GetHashCode();
                hash = hash * 31 + (CountdownMainText != null ? CountdownMainText.GetHashCode() : 0);
                hash = hash * 31 + (CountdownSubText != null ? CountdownSubText.GetHashCode() : 0);
                hash = hash * 31 + (CtaText != null ? CtaText.GetHashCode() : 0);
                hash = hash * 31 + CtaEnabled.GetHashCode();
                hash = hash * 31 + CtaIsCancelStyle.GetHashCode();
                hash = hash * 31 + StartupChecked.GetHashCode();
                hash = hash * 31 + FooterActionsEnabled.GetHashCode();
                hash = hash * 31 + StatusTone.GetHashCode();
                hash = hash * 31 + (StatusText != null ? StatusText.GetHashCode() : 0);
                hash = hash * 31 + ThemeIsDark.GetHashCode();
                return hash;
            }
        }
    }

    public static class DashboardViewModelBuilder
    {
        public static DashboardViewModel Build(DashboardInputs input)
        {
            if (input == null) throw new ArgumentNullException(nameof(input));
            var snap = input.Snapshot ?? new ChargeSnapshot();
            var state = input.State ?? new PolicyState();
            var session = state.TemporarySession;
            var active = session != null;
            var currentMode = UiText.LegacyModeOf(snap);

            var vm = new DashboardViewModel
            {
                PercentText = snap.Percent.HasValue ? snap.Percent.Value.ToString(CultureInfo.InvariantCulture) : "--",
                Accent = ResolveAccent(currentMode, active),
                BadgeText = ResolveBadge(currentMode, active),
                ModeTitleText = active ? "临时充到 100%" : UiText.ModeDisplayName(currentMode),
                PowerStatusText = BuildPowerStatus(snap),
                HealthLabel = "健康度",
                HealthValue = BuildHealth(snap),
                CyclesLabel = "循环次数",
                CyclesValue = snap.CycleCount.HasValue ? snap.CycleCount.Value.ToString(CultureInfo.InvariantCulture) + " 次" : "--",
                TempLabel = "温度",
                TempValue = snap.TemperatureC.HasValue ? snap.TemperatureC.Value.ToString(CultureInfo.InvariantCulture) + "°C" : "--",
                VoltageLabel = "电压",
                VoltageValue = BuildVoltage(snap),
                SelectedSegment = active ? SegmentOption.None : ResolveSegment(currentMode),
                ModeSelectionEnabled = currentMode != ChargeMode.Unknown,
                ModeHintText = BuildModeHint(state, active, currentMode),
                TopUpSettingsEnabled = !active && !input.IsManualBusy,
                DurationMinutes = SanitizeDuration(state.TopUpDurationMinutes),
                RestoreOnFullChecked = active ? session.RestoreOnFull : state.DefaultRestoreOnFull,
                RestoreOnUnplugChecked = active ? session.RestoreOnUnplug : state.DefaultRestoreOnUnplug,
                CountdownMainText = active
                    ? "剩余 " + UiText.FormatDuration(session.DeadlineUtc - input.NowUtc)
                    : "恢复目标：" + UiText.ModeDisplayName(state.DefaultMode),
                CountdownSubText = active ? "满足条件自动恢复" : "拔电 / 到点 / 充满即恢复",
                CtaText = input.IsManualBusy ? "正在写入固件…" : (active ? "取消临时充满并恢复" : "一键充满到 100%"),
                CtaEnabled = !input.IsManualBusy && currentMode != ChargeMode.Unknown,
                CtaIsCancelStyle = active,
                StartupChecked = input.StartupEnabled,
                FooterActionsEnabled = !input.ExportBusy,
                ThemeIsDark = state.ThemeName != "light"
            };

            ApplyStatus(vm, input);
            return vm;
        }

        private static void ApplyStatus(DashboardViewModel vm, DashboardInputs input)
        {
            if (input.IsInCooldown)
            {
                vm.StatusTone = AccentTone.Amber;
                vm.StatusText = "写入冷却中（暂缓自动重试），可点击手动重试";
            }
            else if (!string.IsNullOrEmpty(input.LastError))
            {
                vm.StatusTone = AccentTone.Coral;
                vm.StatusText = !string.IsNullOrEmpty(input.StatusNotice)
                    ? input.StatusNotice
                    : "操作未生效：" + input.LastError;
            }
            else
            {
                vm.StatusTone = AccentTone.Green;
                vm.StatusText = !string.IsNullOrEmpty(input.StatusNotice) ? input.StatusNotice : "状态正常";
            }
        }

        private static AccentTone ResolveAccent(ChargeMode mode, bool active)
        {
            if (active) return AccentTone.Cyan;
            switch (mode)
            {
                case ChargeMode.Conservation: return AccentTone.Green;
                case ChargeMode.RapidCharge: return AccentTone.Indigo;
                case ChargeMode.Normal: return AccentTone.Amber;
                default: return AccentTone.Muted;
            }
        }

        private static string ResolveBadge(ChargeMode mode, bool active)
        {
            if (active) return "临时充满中";
            switch (mode)
            {
                case ChargeMode.Conservation: return "日常养护中";
                case ChargeMode.RapidCharge: return "智能快充中";
                case ChargeMode.Normal: return "常满充模式";
                default: return "状态未知";
            }
        }

        private static SegmentOption ResolveSegment(ChargeMode mode)
        {
            switch (mode)
            {
                case ChargeMode.Conservation: return SegmentOption.Conservation;
                case ChargeMode.Normal: return SegmentOption.Normal;
                case ChargeMode.RapidCharge: return SegmentOption.Rapid;
                default: return SegmentOption.None;
            }
        }

        private static string BuildPowerStatus(ChargeSnapshot snap)
        {
            string text;
            if (snap.IsAcOnline != true)
            {
                text = "电池供电中";
            }
            else if (snap.IsChargingNow == true)
            {
                text = "电源已接通 · 充电中";
            }
            else
            {
                text = "电源已接通 · 未充电";
            }

            if (snap.PowerWatts.HasValue)
            {
                text += " · " + Math.Round(snap.PowerWatts.Value, 1, MidpointRounding.AwayFromZero).ToString("0.0", CultureInfo.InvariantCulture) + " W";
            }
            return text;
        }

        private static string BuildHealth(ChargeSnapshot snap)
        {
            if (snap.DesignCapacityMWh.HasValue && snap.DesignCapacityMWh.Value > 0 && snap.FullChargeCapacityMWh.HasValue)
            {
                var ratio = (double)snap.FullChargeCapacityMWh.Value / snap.DesignCapacityMWh.Value * 100d;
                return Math.Round(ratio, 1, MidpointRounding.AwayFromZero).ToString("0.0", CultureInfo.InvariantCulture) + "%";
            }
            return "--";
        }

        private static string BuildVoltage(ChargeSnapshot snap)
        {
            if (!snap.VoltageMv.HasValue) return "--";
            var volts = Math.Round(snap.VoltageMv.Value / 1000d, 1, MidpointRounding.AwayFromZero);
            return volts.ToString("0.0", CultureInfo.InvariantCulture) + " V";
        }

        private static string BuildModeHint(PolicyState state, bool active, ChargeMode mode)
        {
            if (active) return "临时充满进行中，恢复后回到「" + UiText.ModeDisplayName(state.DefaultMode) + "」";
            switch (mode)
            {
                case ChargeMode.Conservation: return "固件区间约 75%–80%，高于上限时只停充、不放电";
                case ChargeMode.Normal: return "持续充至 100%，电池保护未启用";
                case ChargeMode.RapidCharge: return "智能快充至 100%，日常保护未启用";
                default: return "正在读取充电模式…";
            }
        }

        private static int SanitizeDuration(int minutes)
        {
            return minutes == 60 || minutes == 120 || minutes == 180 ? minutes : 120;
        }
    }
}
