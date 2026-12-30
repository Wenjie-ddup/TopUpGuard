using System;
using System.Collections.Generic;
using TopUpGuard.Battery;
using TopUpGuard.Control;

namespace TopUpGuard.Tests.Fakes
{
    public sealed class FakeProvider : IChargeControlProvider
    {
        public FakeProvider()
        {
            Options = new List<LimitOption>();
            RecommendedTarget = new ProtectionTarget { Kind = "mode", OptionId = "Default" };
            Snapshot = new ChargeSnapshot { Percent = 50, IsAcOnline = true };
            SupportedPredicate = t => t != null && IsControlAvailable;
            NextApplyResult = new ApplyResult();
            AppliedTargets = new List<ProtectionTarget>();
        }

        public string VendorKey { get; set; } = "fake";
        public SupportLevel SupportLevel { get; set; } = SupportLevel.Experimental;
        public LimitControlStyle ControlStyle { get; set; } = LimitControlStyle.OptionPills;
        public bool IsControlAvailable { get; set; } = true;
        public List<LimitOption> Options { get; set; }
        public string HintText { get; set; } = "hint";
        public string UnavailableReason { get; set; } = "unavailable";
        public ProtectionTarget RecommendedTarget { get; set; }
        public ProtectionTarget FullTarget { get; set; }
        public Func<ProtectionTarget, bool> SupportedPredicate { get; set; }
        public ChargeSnapshot Snapshot { get; set; }
        public Exception ReadException { get; set; }
        public Exception ApplyException { get; set; }
        public Exception FailException { get; set; }
        public int FailAppliesRemaining { get; set; }
        public ApplyResult NextApplyResult { get; set; }
        public bool ApplyUpdatesSnapshotOnSuccess { get; set; } = true;
        public List<ProtectionTarget> AppliedTargets { get; set; }
        public int ReadCount { get; set; }
        public bool ProbeResult { get; set; } = true;
        public int ProbeCallCount { get; set; }
        public Action ProbeAction { get; set; }

        public bool TryProbe(out string reasonUnavailable)
        {
            ProbeCallCount++;
            ProbeAction?.Invoke();
            reasonUnavailable = ProbeResult ? null : "fake-probe-false";
            return ProbeResult;
        }

        public void EnsureInitialized()
        {
        }

        public IReadOnlyList<LimitOption> GetLimitOptions()
        {
            return Options;
        }

        public string GetCardHintText()
        {
            return HintText;
        }

        public string GetUnavailableReasonText()
        {
            return UnavailableReason;
        }

        public ProtectionTarget GetRecommendedDefaultTarget()
        {
            return RecommendedTarget;
        }

        public ProtectionTarget GetFullChargeTarget()
        {
            return FullTarget;
        }

        public bool IsSupportedTarget(ProtectionTarget target)
        {
            return SupportedPredicate != null
                ? SupportedPredicate(target)
                : target != null && IsControlAvailable;
        }

        public ChargeSnapshot ReadSnapshot()
        {
            ReadCount++;
            if (ReadException != null)
            {
                throw ReadException;
            }

            if (Snapshot == null)
            {
                return new ChargeSnapshot();
            }

            return new ChargeSnapshot
            {
                CurrentTarget = Snapshot.CurrentTarget?.Clone(),
                ReadbackReliability = Snapshot.ReadbackReliability,
                BlockWritesForUnknownState = Snapshot.BlockWritesForUnknownState,
                IsPendingReboot = Snapshot.IsPendingReboot,
                ActiveOptionId = Snapshot.ActiveOptionId,
                Percent = Snapshot.Percent,
                IsAcOnline = Snapshot.IsAcOnline,
                IsChargingNow = Snapshot.IsChargingNow,
                CycleCount = Snapshot.CycleCount,
                TemperatureC = Snapshot.TemperatureC,
                VoltageMv = Snapshot.VoltageMv,
                DesignCapacityMWh = Snapshot.DesignCapacityMWh,
                FullChargeCapacityMWh = Snapshot.FullChargeCapacityMWh,
                PowerWatts = Snapshot.PowerWatts
            };
        }

        public ApplyResult ApplyTarget(ProtectionTarget target, TimeSpan verifyTimeout)
        {
            AppliedTargets.Add(target.Clone());
            if (FailAppliesRemaining > 0)
            {
                FailAppliesRemaining--;
                throw FailException ?? ApplyException ?? new BatteryControlException("fake apply fail");
            }

            if (ApplyException != null) throw ApplyException;
            if (ApplyUpdatesSnapshotOnSuccess && target != null)
            {
                Snapshot.CurrentTarget = target.Clone();
                Snapshot.ActiveOptionId = target.OptionId;
            }

            return NextApplyResult ?? new ApplyResult();
        }
    }
}
