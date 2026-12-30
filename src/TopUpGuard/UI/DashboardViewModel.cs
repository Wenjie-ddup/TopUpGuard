using System;
using System.Collections.Generic;
using System.Globalization;
using TopUpGuard.Battery;
using TopUpGuard.Control;
using TopUpGuard.Localization;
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
        public LimitControlStyle ControlStyle { get; set; }
        public SupportLevel SupportLevel { get; set; }
        public bool IsControlAvailable { get; set; } = true;
        public IReadOnlyList<LimitOption> Options { get; set; }
        public bool FullChargeTargetAvailable { get; set; }
        public ProtectionTarget FullChargeTarget { get; set; }
        public string CardHintText { get; set; }
        public string UnavailableReason { get; set; }
        public ILocalizer Localizer { get; set; }
    }

    public sealed class DashboardOptionVm
    {
        public string RegionId { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Subtitle { get; set; } = string.Empty;
        public string IconKey { get; set; } = string.Empty;
        public bool IsSelected { get; set; }
        public ProtectionTarget Target { get; set; }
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
            ModeCardTopRightText = string.Empty;
            UnavailableReason = string.Empty;
            ModeCardTitleText = string.Empty;
            StopAtLabelText = string.Empty;
            StartAtLabelText = string.Empty;
            ExportDiagButtonText = string.Empty;
            Options = new List<DashboardOptionVm>();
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

        public LimitControlStyle ControlStyle { get; set; }
        public bool IsControlAvailable { get; set; }
        public bool CanStartTopUp { get; set; }
        public List<DashboardOptionVm> Options { get; set; }
        public string ModeCardTopRightText { get; set; }
        public string UnavailableReason { get; set; }
        public string ModeCardTitleText { get; set; }
        public string StopAtLabelText { get; set; }
        public string StartAtLabelText { get; set; }
        public string ExportDiagButtonText { get; set; }

        public DashboardControlProfile BuildControlProfile()
        {
            var ids = new List<string>();
            if (IsControlAvailable && Options != null)
            {
                foreach (var option in Options)
                {
                    if (option != null) ids.Add(option.RegionId);
                }
            }

            return new DashboardControlProfile
            {
                ControlStyle = ControlStyle,
                IsControlAvailable = IsControlAvailable,
                RegionIds = ids
            };
        }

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
                && ThemeIsDark == other.ThemeIsDark
                && ControlStyle == other.ControlStyle
                && IsControlAvailable == other.IsControlAvailable
                && CanStartTopUp == other.CanStartTopUp
                && string.Equals(ModeCardTopRightText, other.ModeCardTopRightText, StringComparison.Ordinal)
                && string.Equals(UnavailableReason, other.UnavailableReason, StringComparison.Ordinal)
                && string.Equals(ModeCardTitleText, other.ModeCardTitleText, StringComparison.Ordinal)
                && string.Equals(StopAtLabelText, other.StopAtLabelText, StringComparison.Ordinal)
                && string.Equals(StartAtLabelText, other.StartAtLabelText, StringComparison.Ordinal)
                && string.Equals(ExportDiagButtonText, other.ExportDiagButtonText, StringComparison.Ordinal)
                && OptionsEqual(Options, other.Options);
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
                hash = hash * 31 + (HealthLabel != null ? HealthLabel.GetHashCode() : 0);
                hash = hash * 31 + (HealthValue != null ? HealthValue.GetHashCode() : 0);
                hash = hash * 31 + (CyclesLabel != null ? CyclesLabel.GetHashCode() : 0);
                hash = hash * 31 + (CyclesValue != null ? CyclesValue.GetHashCode() : 0);
                hash = hash * 31 + (TempLabel != null ? TempLabel.GetHashCode() : 0);
                hash = hash * 31 + (TempValue != null ? TempValue.GetHashCode() : 0);
                hash = hash * 31 + (VoltageLabel != null ? VoltageLabel.GetHashCode() : 0);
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
                hash = hash * 31 + ControlStyle.GetHashCode();
                hash = hash * 31 + IsControlAvailable.GetHashCode();
                hash = hash * 31 + CanStartTopUp.GetHashCode();
                hash = hash * 31 + (ModeCardTopRightText != null ? ModeCardTopRightText.GetHashCode() : 0);
                hash = hash * 31 + (UnavailableReason != null ? UnavailableReason.GetHashCode() : 0);
                hash = hash * 31 + (ModeCardTitleText != null ? ModeCardTitleText.GetHashCode() : 0);
                hash = hash * 31 + (StopAtLabelText != null ? StopAtLabelText.GetHashCode() : 0);
                hash = hash * 31 + (StartAtLabelText != null ? StartAtLabelText.GetHashCode() : 0);
                hash = hash * 31 + (ExportDiagButtonText != null ? ExportDiagButtonText.GetHashCode() : 0);
                hash = hash * 31 + OptionsHash(Options);
                return hash;
            }
        }

        private static bool OptionsEqual(List<DashboardOptionVm> a, List<DashboardOptionVm> b)
        {
            var countA = a != null ? a.Count : 0;
            var countB = b != null ? b.Count : 0;
            if (countA != countB) return false;

            for (var i = 0; i < countA; i++)
            {
                var x = a[i];
                var y = b[i];
                if (ReferenceEquals(x, y)) continue;
                if (ReferenceEquals(x, null) || ReferenceEquals(y, null)) return false;
                if (!string.Equals(x.RegionId, y.RegionId, StringComparison.Ordinal)
                    || !string.Equals(x.Title, y.Title, StringComparison.Ordinal)
                    || !string.Equals(x.Subtitle, y.Subtitle, StringComparison.Ordinal)
                    || !string.Equals(x.IconKey, y.IconKey, StringComparison.Ordinal)
                    || x.IsSelected != y.IsSelected
                    || !object.Equals(x.Target, y.Target))
                {
                    return false;
                }
            }
            return true;
        }

        private static int OptionsHash(List<DashboardOptionVm> list)
        {
            unchecked
            {
                var h = 19;
                if (list != null)
                {
                    foreach (var item in list)
                    {
                        if (item == null)
                        {
                            h = h * 31;
                            continue;
                        }
                        h = h * 31 + (item.RegionId != null ? item.RegionId.GetHashCode() : 0);
                        h = h * 31 + (item.Title != null ? item.Title.GetHashCode() : 0);
                        h = h * 31 + (item.Subtitle != null ? item.Subtitle.GetHashCode() : 0);
                        h = h * 31 + (item.IconKey != null ? item.IconKey.GetHashCode() : 0);
                        h = h * 31 + item.IsSelected.GetHashCode();
                        h = h * 31 + (item.Target != null ? item.Target.GetHashCode() : 0);
                    }
                }
                return h;
            }
        }
    }

    public static class DashboardViewModelBuilder
    {
        public static DashboardViewModel Build(DashboardInputs input)
        {
            if (input == null) throw new ArgumentNullException(nameof(input));
            var l = input.Localizer ?? new Localizer("zh-CN");
            var snap = input.Snapshot ?? new ChargeSnapshot();
            var state = input.State ?? new PolicyState();
            var session = state.TemporarySession;
            var active = session != null;
            var currentMode = UiText.LegacyModeOf(snap);
            var controlAvailable = input.IsControlAvailable;

            var options = BuildOptions(input, snap, active, l);
            var canStartTopUp = controlAvailable && input.FullChargeTargetAvailable;

            var vm = new DashboardViewModel
            {
                PercentText = snap.Percent.HasValue ? snap.Percent.Value.ToString(CultureInfo.InvariantCulture) : "--",
                Accent = ResolveAccent(input, state, snap, currentMode, active),
                BadgeText = ResolveBadge(input, currentMode, active, l),
                ModeTitleText = BuildModeTitle(input, snap, currentMode, active, l),
                PowerStatusText = BuildPowerStatus(snap, l),
                HealthLabel = l.T("HealthLabel"),
                HealthValue = BuildHealth(snap),
                CyclesLabel = l.T("CyclesLabel"),
                CyclesValue = snap.CycleCount.HasValue ? l.F("TimesUnitFormat", snap.CycleCount.Value.ToString(CultureInfo.InvariantCulture)) : "--",
                TempLabel = l.T("TempLabel"),
                TempValue = snap.TemperatureC.HasValue ? snap.TemperatureC.Value.ToString(CultureInfo.InvariantCulture) + "°C" : "--",
                VoltageLabel = l.T("VoltageLabel"),
                VoltageValue = BuildVoltage(snap),
                SelectedSegment = active || !controlAvailable ? SegmentOption.None : ResolveSegmentFromTarget(snap.CurrentTarget),
                ModeSelectionEnabled = controlAvailable && state.TemporarySession == null && !snap.BlockWritesForUnknownState,
                ModeHintText = BuildModeHint(input, state, active, currentMode, l),
                TopUpSettingsEnabled = controlAvailable && state.TemporarySession == null && !input.IsManualBusy,
                DurationMinutes = SanitizeDuration(state.TopUpDurationMinutes),
                RestoreOnFullChecked = active ? session.RestoreOnFull : state.DefaultRestoreOnFull,
                RestoreOnUnplugChecked = active ? session.RestoreOnUnplug : state.DefaultRestoreOnUnplug,
                CountdownMainText = active
                    ? l.F("RemainingTimeFormat", UiText.FormatDuration(session.DeadlineUtc - input.NowUtc))
                    : l.F("RestoreTargetFormat", ResolveRestoreTargetDescription(input, state, l)),
                CountdownSubText = active ? l.T("CountdownActiveHint") : l.T("CountdownIdleHint"),
                CtaText = input.IsManualBusy ? l.T("TopUpBusyCta") : (active ? l.T("CancelTopUpCta") : l.T("TopUpCta")),
                CtaEnabled = !input.IsManualBusy && (canStartTopUp || active),
                CtaIsCancelStyle = active,
                StartupChecked = input.StartupEnabled,
                FooterActionsEnabled = !input.ExportBusy,
                ThemeIsDark = state.ThemeName != "light",
                ControlStyle = input.ControlStyle,
                IsControlAvailable = controlAvailable,
                CanStartTopUp = canStartTopUp,
                Options = options,
                ModeCardTopRightText = BuildModeCardTopRight(input, l),
                UnavailableReason = !string.IsNullOrWhiteSpace(input.UnavailableReason) ? input.UnavailableReason : (!controlAvailable ? l.T("StatusReadOnlyUnavailable") : string.Empty),
                ModeCardTitleText = l.T("ModeCardTitle"),
                StopAtLabelText = l.T("StopAtLabel"),
                StartAtLabelText = l.T("StartAtLabel"),
                ExportDiagButtonText = l.T("ExportDiagButton")
            };

            ApplyStatus(vm, input, l);
            return vm;
        }

        private static List<DashboardOptionVm> BuildOptions(DashboardInputs input, ChargeSnapshot snap, bool active, ILocalizer l)
        {
            var result = new List<DashboardOptionVm>();
            if (!input.IsControlAvailable || input.Options == null) return result;

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in input.Options)
            {
                if (item == null || string.IsNullOrEmpty(item.RegionId)) continue;
                if (input.ControlStyle == LimitControlStyle.ChargeRange && !DashboardLayout.IsChargeRangeSlotRegionId(item.RegionId)) continue;
                if (!seen.Add(item.RegionId)) continue;

                result.Add(new DashboardOptionVm
                {
                    RegionId = item.RegionId,
                    Title = !string.IsNullOrEmpty(item.Title) ? item.Title : (!string.IsNullOrEmpty(item.Id) ? item.Id : item.RegionId),
                    Subtitle = item.Subtitle ?? string.Empty,
                    IconKey = item.IconKey ?? string.Empty,
                    IsSelected = ComputeIsSelected(item, snap, active, input.IsControlAvailable, input.ControlStyle),
                    Target = item.Target != null ? item.Target.Clone() : null
                });
            }
            return result;
        }

        private static bool ComputeIsSelected(LimitOption item, ChargeSnapshot snap, bool active, bool controlAvailable, LimitControlStyle style)
        {
            if (active || !controlAvailable || snap.CurrentTarget == null || item.Target == null) return false;

            if (style == LimitControlStyle.ChargeRange)
            {
                if (!string.IsNullOrEmpty(item.RegionId) && item.RegionId.StartsWith("stop-", StringComparison.Ordinal))
                {
                    return string.Equals(snap.CurrentTarget.Kind, "range", StringComparison.Ordinal)
                        && snap.CurrentTarget.StopPercent.HasValue
                        && item.Target.StopPercent == snap.CurrentTarget.StopPercent;
                }
                if (!string.IsNullOrEmpty(item.RegionId) && item.RegionId.StartsWith("start-", StringComparison.Ordinal))
                {
                    return string.Equals(snap.CurrentTarget.Kind, "range", StringComparison.Ordinal)
                        && snap.CurrentTarget.StartPercent.HasValue
                        && item.Target.StartPercent == snap.CurrentTarget.StartPercent;
                }
            }

            return item.Target.Equals(snap.CurrentTarget);
        }

        private static SegmentOption ResolveSegmentFromTarget(ProtectionTarget target)
        {
            if (target == null || !string.Equals(target.Kind, "mode", StringComparison.OrdinalIgnoreCase) || target.OptionId == null)
            {
                return SegmentOption.None;
            }

            if (string.Equals(target.OptionId, "Storage", StringComparison.OrdinalIgnoreCase)) return SegmentOption.Conservation;
            if (string.Equals(target.OptionId, "Normal", StringComparison.OrdinalIgnoreCase)) return SegmentOption.Normal;
            if (string.Equals(target.OptionId, "Quick", StringComparison.OrdinalIgnoreCase)) return SegmentOption.Rapid;
            return SegmentOption.None;
        }

        private static string BuildModeTitle(DashboardInputs input, ChargeSnapshot snap, ChargeMode currentMode, bool active, ILocalizer l)
        {
            if (active) return l.T("TopUpActiveTitle");
            if (!input.IsControlAvailable) return l.T("ReadOnlyModeTitle");
            var target = snap.CurrentTarget;

            if (target != null && string.Equals(target.Kind, "mode", StringComparison.OrdinalIgnoreCase))
            {
                if (input.Options != null)
                {
                    foreach (var opt in input.Options)
                    {
                        if (opt == null || opt.Target == null || !opt.Target.Equals(target)) continue;
                        if (!string.IsNullOrEmpty(opt.Title)) return opt.Title;
                        if (!string.IsNullOrEmpty(opt.Id)) return opt.Id;
                        break;
                    }
                }
                return UiText.ModeDisplayName(currentMode, l);
            }

            return UiText.DescribeTarget(target, l);
        }

        private static string BuildModeCardTopRight(DashboardInputs input, ILocalizer l)
        {
            if (!input.IsControlAvailable)
            {
                return input.SupportLevel == SupportLevel.ReadOnly ? l.T("BadgeReadOnly") : l.T("BadgeExperimental");
            }
            if (input.SupportLevel == SupportLevel.Experimental) return l.T("BadgeExperimental");
            return l.T("ModeCardRightVerified");
        }

        private static string ResolveRestoreTargetDescription(DashboardInputs input, PolicyState state, ILocalizer l)
        {
            if (input.ControlStyle != LimitControlStyle.VendorModes && state.DefaultProtection != null)
            {
                return UiText.DescribeTarget(state.DefaultProtection, l);
            }
            return UiText.ModeDisplayName(state.DefaultMode, l);
        }

        private static void ApplyStatus(DashboardViewModel vm, DashboardInputs input, ILocalizer l)
        {
            var isElevationFailure = !string.IsNullOrWhiteSpace(input.LastError)
                && !string.IsNullOrEmpty(input.StatusNotice)
                && (string.Equals(input.StatusNotice, l.T("ErrorRequiresElevation"), StringComparison.Ordinal)
                    || string.Equals(input.StatusNotice, l.T("ErrorAlreadyAdminWriteRejected"), StringComparison.Ordinal));

            if (isElevationFailure)
            {
                vm.StatusTone = AccentTone.Coral;
                vm.StatusText = input.StatusNotice;
            }
            else if (input.IsInCooldown)
            {
                vm.StatusTone = AccentTone.Amber;
                vm.StatusText = l.T("StatusCooldown");
            }
            else if (!string.IsNullOrEmpty(input.LastError))
            {
                vm.StatusTone = AccentTone.Coral;
                vm.StatusText = !string.IsNullOrEmpty(input.StatusNotice)
                    ? input.StatusNotice
                    : l.F("StatusOperationFailedFormat", input.LastError);
            }
            else
            {
                vm.StatusTone = AccentTone.Green;
                vm.StatusText = !string.IsNullOrEmpty(input.StatusNotice) ? input.StatusNotice : l.T("StatusNormal");
            }
        }

        private static AccentTone ResolveAccent(DashboardInputs input, PolicyState state, ChargeSnapshot snap, ChargeMode mode, bool active)
        {
            if (active) return AccentTone.Cyan;
            if (!input.IsControlAvailable)
            {
                return state.DefaultProtection != null && snap.CurrentTarget != null && state.DefaultProtection.Equals(snap.CurrentTarget)
                    ? AccentTone.Green
                    : AccentTone.Amber;
            }
            if (input.ControlStyle == LimitControlStyle.VendorModes)
            {
                return ResolveVendorAccent(mode);
            }
            if (state.DefaultProtection != null && snap.CurrentTarget != null && state.DefaultProtection.Equals(snap.CurrentTarget))
            {
                return AccentTone.Green;
            }
            return AccentTone.Amber;
        }

        private static AccentTone ResolveVendorAccent(ChargeMode mode)
        {
            switch (mode)
            {
                case ChargeMode.Conservation: return AccentTone.Green;
                case ChargeMode.RapidCharge: return AccentTone.Indigo;
                case ChargeMode.Normal: return AccentTone.Amber;
                default: return AccentTone.Muted;
            }
        }

        private static string ResolveBadge(DashboardInputs input, ChargeMode mode, bool active, ILocalizer l)
        {
            if (active) return l.T("BadgeTopUpActive");
            if (!input.IsControlAvailable) return l.T("BadgeReadOnly");

            var target = input.Snapshot != null ? input.Snapshot.CurrentTarget : null;
            var isNonLenovoTarget = target != null
                && (string.Equals(target.Kind, "range", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(target.Kind, "stop", StringComparison.OrdinalIgnoreCase)
                    || (string.Equals(target.Kind, "mode", StringComparison.OrdinalIgnoreCase) && !UiText.IsLenovoModeOptionId(target.OptionId)));

            if (isNonLenovoTarget)
            {
                var isFull = (input.FullChargeTarget != null && input.FullChargeTarget.Equals(target))
                    || (string.Equals(target.Kind, "stop", StringComparison.OrdinalIgnoreCase) && target.StopPercent.HasValue && target.StopPercent.Value >= 100)
                    || (string.Equals(target.Kind, "mode", StringComparison.OrdinalIgnoreCase)
                        && (string.Equals(target.OptionId, "Normal", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(target.OptionId, "Standard", StringComparison.OrdinalIgnoreCase)));
                return isFull ? l.T("BadgeNormal") : l.T("BadgeConservation");
            }

            switch (mode)
            {
                case ChargeMode.Conservation: return l.T("BadgeConservation");
                case ChargeMode.RapidCharge: return l.T("BadgeRapid");
                case ChargeMode.Normal: return l.T("BadgeNormal");
                default: return l.T("BadgeUnknown");
            }
        }

        private static string BuildPowerStatus(ChargeSnapshot snap, ILocalizer l)
        {
            string text;
            if (snap.IsAcOnline != true)
            {
                text = l.T("PowerBatterySupplyDetail");
            }
            else if (snap.IsChargingNow == true)
            {
                text = l.T("PowerAcCharging");
            }
            else if (snap.IsChargingNow == false)
            {
                text = l.T("PowerAcNotCharging");
            }
            else
            {
                text = l.T("PowerAcConnected");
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

        private static string BuildModeHint(DashboardInputs input, PolicyState state, bool active, ChargeMode mode, ILocalizer l)
        {
            if (active)
            {
                var restoreDesc = input.ControlStyle != LimitControlStyle.VendorModes && state.DefaultProtection != null
                    ? UiText.DescribeTarget(state.DefaultProtection, l)
                    : UiText.ModeDisplayName(state.DefaultMode, l);
                return l.F("ModeHintActiveFormat", restoreDesc);
            }
            if (!input.IsControlAvailable)
            {
                return !string.IsNullOrWhiteSpace(input.CardHintText) ? input.CardHintText : l.T("FallbackCardHint");
            }
            if (input.ControlStyle != LimitControlStyle.VendorModes)
            {
                return !string.IsNullOrWhiteSpace(input.CardHintText) ? input.CardHintText : l.T("ModeHintReading");
            }
            switch (mode)
            {
                case ChargeMode.Conservation: return l.T("ModeHintConservation");
                case ChargeMode.Normal: return l.T("ModeHintNormal");
                case ChargeMode.RapidCharge: return l.T("ModeHintRapid");
                default: return l.T("ModeHintReading");
            }
        }

        private static int SanitizeDuration(int minutes)
        {
            return minutes == 60 || minutes == 120 || minutes == 180 ? minutes : 120;
        }
    }
}
