using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TopUpGuard.Battery;
using TopUpGuard.Control;
using TopUpGuard.Localization;
using TopUpGuard.Policy;

namespace TopUpGuard.UI
{
    public static class UiText
    {
        public static ChargeMode LegacyModeOf(ChargeSnapshot snapshot)
        {
            if (snapshot == null) return ChargeMode.Unknown;
            var id = snapshot.CurrentTarget != null ? snapshot.CurrentTarget.OptionId : snapshot.ActiveOptionId;
            if (id != null)
            {
                if (string.Equals(id, "Storage", StringComparison.OrdinalIgnoreCase)) return ChargeMode.Conservation;
                if (string.Equals(id, "Normal", StringComparison.OrdinalIgnoreCase)) return ChargeMode.Normal;
                if (string.Equals(id, "Quick", StringComparison.OrdinalIgnoreCase)) return ChargeMode.RapidCharge;
            }
            if (snapshot.CurrentTarget != null) return ChargeMode.Normal;
            return ChargeMode.Unknown;
        }

        public static bool IsLenovoModeOptionId(string optionId)
        {
            return string.Equals(optionId, "Storage", StringComparison.OrdinalIgnoreCase)
                || string.Equals(optionId, "Normal", StringComparison.OrdinalIgnoreCase)
                || string.Equals(optionId, "Quick", StringComparison.OrdinalIgnoreCase);
        }

        public static string ModeDisplayName(ChargeMode mode, ILocalizer localizer = null)
        {
            var l = localizer ?? new Localizer("zh-CN");
            switch (mode)
            {
                case ChargeMode.Normal: return l.T("ModeNormalTitle");
                case ChargeMode.Conservation: return l.T("ModeStorageTitle");
                case ChargeMode.RapidCharge: return l.T("ModeQuickTitle");
                default: return l.T("ModeUnknown");
            }
        }

        public static string DescribeTarget(ProtectionTarget target, ILocalizer localizer = null)
        {
            var l = localizer ?? new Localizer("zh-CN");
            if (target == null) return l.T("ModeUnknown");

            if (string.Equals(target.Kind, "range", StringComparison.OrdinalIgnoreCase))
            {
                if (target.StartPercent.HasValue && target.StopPercent.HasValue)
                {
                    return string.Format(CultureInfo.InvariantCulture, "{0}–{1}%", target.StartPercent.Value, target.StopPercent.Value);
                }
                if (target.StopPercent.HasValue)
                {
                    return target.StopPercent.Value.ToString(CultureInfo.InvariantCulture) + "%";
                }
                if (target.StartPercent.HasValue)
                {
                    return target.StartPercent.Value.ToString(CultureInfo.InvariantCulture) + "%";
                }
                return l.T("ModeUnknown");
            }

            if (string.Equals(target.Kind, "stop", StringComparison.OrdinalIgnoreCase))
            {
                return target.StopPercent.HasValue ? target.StopPercent.Value.ToString(CultureInfo.InvariantCulture) + "%" : l.T("ModeUnknown");
            }

            if (!string.IsNullOrEmpty(target.OptionId))
            {
                if (string.Equals(target.OptionId, "Storage", StringComparison.OrdinalIgnoreCase)) return ModeDisplayName(ChargeMode.Conservation, l);
                if (string.Equals(target.OptionId, "Normal", StringComparison.OrdinalIgnoreCase)) return ModeDisplayName(ChargeMode.Normal, l);
                if (string.Equals(target.OptionId, "Quick", StringComparison.OrdinalIgnoreCase)) return ModeDisplayName(ChargeMode.RapidCharge, l);
                return target.OptionId;
            }

            return l.T("ModeUnknown");
        }

        public static string ReasonDisplayName(string reason, ILocalizer localizer = null)
        {
            var l = localizer ?? new Localizer("zh-CN");
            switch (reason)
            {
                case "manual": return l.T("ReasonManual");
                case "manual-already": return l.T("ReasonManualAlready");
                case "topup-start":
                case "topup-start-already": return l.T("ReasonTopUpStart");
                case "topup-cancel": return l.T("ReasonTopUpCancel");
                case "topup-timeout": return l.T("ReasonTopUpTimeout");
                case "topup-unplug": return l.T("ReasonTopUpUnplug");
                case "topup-full": return l.T("ReasonTopUpFull");
                case "topup-resume": return l.T("ReasonTopUpResume");
                case "topup-active": return l.T("ReasonTopUpActive");
                case "topup-keep": return l.T("ReasonTopUpKeep");
                case "startup-topup-expired": return l.T("ReasonStartupTopUpExpired");
                case "startup-reconcile": return l.T("ReasonStartupReconcile");
                case "adopt-current": return l.T("ReasonAdoptCurrent");
                case "already-ok":
                case "steady": return l.T("ReasonSteady");
                case "steady-reconcile": return l.T("ReasonSteadyReconcile");
                case "startup-topup-active": return l.T("ReasonTopUpActive");
                case "external-change": return l.T("ReasonExternalChange");
                case "cooldown-skip": return l.T("ReasonCooldownSkip");
                case "mode-unknown": return l.T("ReasonModeUnknown");
                case null:
                case "": return l.T("ReasonDefault");
                default: return reason;
            }
        }

        public static string FormatDuration(TimeSpan remaining)
        {
            if (remaining < TimeSpan.Zero)
            {
                remaining = TimeSpan.Zero;
            }

            var hours = (long)remaining.TotalHours;
            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00}", hours, remaining.Minutes, remaining.Seconds);
        }

        public static string FormatTrayTooltip(ChargeSnapshot snapshot, PolicyState state, DateTimeOffset nowUtc, ILocalizer localizer = null)
        {
            var l = localizer ?? new Localizer("zh-CN");
            snapshot = snapshot ?? new ChargeSnapshot();
            state = state ?? new PolicyState();
            var percent = snapshot.Percent.HasValue ? snapshot.Percent.Value.ToString(CultureInfo.InvariantCulture) : "--";

            string text;
            var session = state.TemporarySession;
            if (session != null)
            {
                var remaining = session.DeadlineUtc - nowUtc;
                text = l.T("TopUpLabel") + " " + percent + "% · " + l.T("RemainingShortLabel") + " " + FormatDuration(remaining);
            }
            else
            {
                var currentTarget = snapshot.CurrentTarget;
                var useTargetDescription = currentTarget != null
                    && (string.Equals(currentTarget.Kind, "range", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(currentTarget.Kind, "stop", StringComparison.OrdinalIgnoreCase)
                        || (string.Equals(currentTarget.Kind, "mode", StringComparison.OrdinalIgnoreCase) && !IsLenovoModeOptionId(currentTarget.OptionId)));
                text = l.T("BatteryCareLabel") + " " + percent + "% · " + (useTargetDescription ? DescribeTarget(currentTarget, l) : ModeDisplayName(LegacyModeOf(snapshot), l));
            }

            return text.Length <= 63 ? text : text.Substring(0, 63);
        }

        public static string FormatStatusSummary(ChargeSnapshot snapshot, PolicyState state, DateTimeOffset nowUtc, ILocalizer localizer = null)
        {
            var l = localizer ?? new Localizer("zh-CN");
            snapshot = snapshot ?? new ChargeSnapshot();
            state = state ?? new PolicyState();
            var mode = LegacyModeOf(snapshot);

            var percent = snapshot.Percent.HasValue ? snapshot.Percent.Value.ToString(CultureInfo.InvariantCulture) : "--";
            string power;
            if (snapshot.IsAcOnline != true)
            {
                power = l.T("PowerBatterySupply");
            }
            else if (snapshot.IsChargingNow == true)
            {
                power = l.T("PowerAcCharging");
            }
            else
            {
                power = l.T("PowerAcNotCharging");
            }

            var session = state.TemporarySession;
            var modeLine = l.T("CurrentModePrefix") + (snapshot.CurrentTarget != null ? DescribeTarget(snapshot.CurrentTarget, l) : ModeDisplayName(mode, l));
            if (session != null)
            {
                modeLine += l.F("TopUpRemainingParenFormat", FormatDuration(session.DeadlineUtc - nowUtc));
            }

            var details = new List<string>();
            if (snapshot.TemperatureC.HasValue)
            {
                details.Add(l.F("DetailTempFormat", snapshot.TemperatureC.Value.ToString(CultureInfo.InvariantCulture)));
            }
            if (snapshot.CycleCount.HasValue)
            {
                details.Add(l.F("DetailCyclesFormat", snapshot.CycleCount.Value.ToString(CultureInfo.InvariantCulture)));
            }
            if (snapshot.DesignCapacityMWh.HasValue && snapshot.DesignCapacityMWh.Value > 0 && snapshot.FullChargeCapacityMWh.HasValue)
            {
                var ratio = (double)snapshot.FullChargeCapacityMWh.Value / snapshot.DesignCapacityMWh.Value;
                details.Add(l.F("DetailHealthFormat", Math.Round(ratio * 100d, 1).ToString("0.0", CultureInfo.InvariantCulture)));
            }
            if (snapshot.PowerWatts.HasValue)
            {
                details.Add(l.F("DetailPowerFormat", Math.Round(snapshot.PowerWatts.Value, 1).ToString("0.0", CultureInfo.InvariantCulture)));
            }

            string protection;
            if (session != null)
            {
                var restoreDesc = state.DefaultProtection != null ? DescribeTarget(state.DefaultProtection, l) : ModeDisplayName(state.DefaultMode, l);
                protection = l.F("ProtectionAfterTopUpFormat", restoreDesc);
            }
            else if (snapshot.CurrentTarget != null && string.Equals(snapshot.CurrentTarget.Kind, "range", StringComparison.OrdinalIgnoreCase)
                || snapshot.CurrentTarget != null && string.Equals(snapshot.CurrentTarget.Kind, "stop", StringComparison.OrdinalIgnoreCase))
            {
                protection = l.F("ProtectionCustomActiveFormat", DescribeTarget(snapshot.CurrentTarget, l));
            }
            else if (mode == ChargeMode.Conservation)
            {
                protection = l.T("ProtectionConservationActive");
            }
            else if (mode == ChargeMode.Normal)
            {
                protection = l.T("ProtectionNormalActive");
            }
            else if (mode == ChargeMode.RapidCharge)
            {
                protection = l.T("ProtectionRapidActive");
            }
            else
            {
                protection = l.T("ProtectionUnknown");
            }

            var sb = new StringBuilder();
            sb.Append(l.F("ChargePercentFormat", percent)).Append(" · ").Append(power).Append(Environment.NewLine);
            sb.Append(modeLine).Append(Environment.NewLine);
            sb.Append(details.Count > 0 ? string.Join(" · ", details) : l.T("NoBatteryDetails")).Append(Environment.NewLine);
            sb.Append(protection);
            return sb.ToString();
        }
    }
}
