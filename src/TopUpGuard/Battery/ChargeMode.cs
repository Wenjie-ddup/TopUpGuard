using System.Collections.Generic;

namespace TopUpGuard.Battery
{
    public enum ChargeMode
    {
        Unknown = -1,
        Normal = 0,
        Conservation = 1,
        RapidCharge = 2
    }

    public enum BatteryChargeStatusState
    {
        Other = 0,
        Charging = 1,
        Discharging = 2,
        NoActivity = 3
    }

    public sealed class BatterySnapshot
    {
        public ChargeMode Mode { get; set; } = ChargeMode.Unknown;
        public bool IsAcOnline { get; set; }
        public int? Percent { get; set; }
        public BatteryChargeStatusState ChargeState { get; set; }
        public int? CycleCount { get; set; }
        public int? DesignCapacityMWh { get; set; }
        public int? FullChargeCapacityMWh { get; set; }
        public int? TemperatureC { get; set; }
        public int? VoltageMv { get; set; }
        public double? PowerWatts { get; set; }
        public List<ChargeMode> SupportedModes { get; set; } = new List<ChargeMode>();
    }
}
