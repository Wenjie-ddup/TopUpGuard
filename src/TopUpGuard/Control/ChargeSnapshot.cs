namespace TopUpGuard.Control
{
    public sealed class ChargeSnapshot
    {
        public ProtectionTarget CurrentTarget { get; set; }
        public ReadbackReliability ReadbackReliability { get; set; } = ReadbackReliability.None;
        public bool BlockWritesForUnknownState { get; set; }
        public bool IsPendingReboot { get; set; }
        public string ActiveOptionId { get; set; }
        public int? Percent { get; set; }
        public bool? IsAcOnline { get; set; }
        public bool? IsChargingNow { get; set; }
        public int? CycleCount { get; set; }
        public int? TemperatureC { get; set; }
        public int? VoltageMv { get; set; }
        public int? DesignCapacityMWh { get; set; }
        public int? FullChargeCapacityMWh { get; set; }
        public double? PowerWatts { get; set; }
    }
}
