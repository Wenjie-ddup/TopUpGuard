using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TopUpGuard.Battery;
using TopUpGuard.Control;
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

        public static string ModeDisplayName(ChargeMode mode)
        {
            switch (mode)
            {
                case ChargeMode.Normal: return "满充模式";
                case ChargeMode.Conservation: return "日常养护";
                case ChargeMode.RapidCharge: return "智能快充";
                default: return "未知";
            }
        }

        public static string ReasonDisplayName(string reason)
        {
            switch (reason)
            {
                case "manual": return "手动切换";
                case "manual-already": return "手动切换（已是该模式）";
                case "topup-start":
                case "topup-start-already": return "开始临时充满";
                case "topup-cancel": return "取消临时充满";
                case "topup-timeout": return "临时充满超时自动恢复";
                case "topup-unplug": return "拔掉电源自动恢复";
                case "topup-full": return "电量已达 ≥99% 自动恢复";
                case "topup-resume": return "恢复未完成的临时充满";
                case "topup-active": return "临时充满进行中";
                case "topup-keep": return "临时充满保持满充";
                case "startup-topup-expired": return "启动时发现临时充满已超时";
                case "startup-reconcile": return "启动状态对齐";
                case "adopt-current": return "首次运行采用当前模式";
                case "already-ok":
                case "steady": return "状态保持";
                case "steady-reconcile": return "状态自动对齐";
                case "startup-topup-active": return "临时充满进行中";
                case "external-change": return "检测到外部程序修改";
                case "cooldown-skip": return "写入失败冷却中（暂缓自动重试）";
                case "mode-unknown": return "暂时无法读取模式";
                case null:
                case "": return "状态更新";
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

        public static string FormatTrayTooltip(ChargeSnapshot snapshot, PolicyState state, DateTimeOffset nowUtc)
        {
            snapshot = snapshot ?? new ChargeSnapshot();
            state = state ?? new PolicyState();
            var percent = snapshot.Percent.HasValue ? snapshot.Percent.Value.ToString(CultureInfo.InvariantCulture) : "--";

            string text;
            var session = state.TemporarySession;
            if (session != null)
            {
                var remaining = session.DeadlineUtc - nowUtc;
                text = "临时充满 " + percent + "% · 剩 " + FormatDuration(remaining);
            }
            else
            {
                text = "电池养护 " + percent + "% · " + ModeDisplayName(LegacyModeOf(snapshot));
            }

            return text.Length <= 63 ? text : text.Substring(0, 63);
        }

        public static string FormatStatusSummary(ChargeSnapshot snapshot, PolicyState state, DateTimeOffset nowUtc)
        {
            snapshot = snapshot ?? new ChargeSnapshot();
            state = state ?? new PolicyState();
            var mode = LegacyModeOf(snapshot);

            var percent = snapshot.Percent.HasValue ? snapshot.Percent.Value.ToString(CultureInfo.InvariantCulture) : "--";
            string power;
            if (snapshot.IsAcOnline != true)
            {
                power = "电池供电";
            }
            else if (snapshot.IsChargingNow == true)
            {
                power = "电源已接通，充电中";
            }
            else
            {
                power = "电源已接通，未充电";
            }

            var session = state.TemporarySession;
            var modeLine = "当前模式：" + ModeDisplayName(mode);
            if (session != null)
            {
                modeLine += "（临时充满剩余 " + FormatDuration(session.DeadlineUtc - nowUtc) + "）";
            }

            var details = new List<string>();
            if (snapshot.TemperatureC.HasValue)
            {
                details.Add("温度 " + snapshot.TemperatureC.Value.ToString(CultureInfo.InvariantCulture) + "°C");
            }
            if (snapshot.CycleCount.HasValue)
            {
                details.Add("循环 " + snapshot.CycleCount.Value.ToString(CultureInfo.InvariantCulture) + " 次");
            }
            if (snapshot.DesignCapacityMWh.HasValue && snapshot.DesignCapacityMWh.Value > 0 && snapshot.FullChargeCapacityMWh.HasValue)
            {
                var ratio = (double)snapshot.FullChargeCapacityMWh.Value / snapshot.DesignCapacityMWh.Value;
                details.Add("健康度 " + Math.Round(ratio * 100d, 1).ToString("0.0", CultureInfo.InvariantCulture) + "%");
            }
            if (snapshot.PowerWatts.HasValue)
            {
                details.Add("功率 " + Math.Round(snapshot.PowerWatts.Value, 1).ToString("0.0", CultureInfo.InvariantCulture) + " W");
            }

            string protection;
            if (session != null)
            {
                protection = "临时充满结束后自动恢复为：" + ModeDisplayName(state.DefaultMode);
            }
            else if (mode == ChargeMode.Conservation)
            {
                protection = "电池保护已启用（日常养护，固件区间约 75%–80%）";
            }
            else if (mode == ChargeMode.Normal)
            {
                protection = "当前为常满充，电池保护未启用";
            }
            else if (mode == ChargeMode.RapidCharge)
            {
                protection = "当前为智能快充（目标 100%），电池保护未启用";
            }
            else
            {
                protection = "电池保护状态暂时未知";
            }

            var sb = new StringBuilder();
            sb.Append("电量 ").Append(percent).Append("% · ").Append(power).Append(Environment.NewLine);
            sb.Append(modeLine).Append(Environment.NewLine);
            sb.Append(details.Count > 0 ? string.Join(" · ", details) : "暂无详细电池参数").Append(Environment.NewLine);
            sb.Append(protection);
            return sb.ToString();
        }
    }
}
