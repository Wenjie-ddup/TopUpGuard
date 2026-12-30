using System;
using System.Collections.Generic;

namespace TopUpGuard.Control
{
    public interface IChargeControlProvider
    {
        string VendorKey { get; }
        SupportLevel SupportLevel { get; }
        LimitControlStyle ControlStyle { get; }
        bool IsControlAvailable { get; }

        bool TryProbe(out string reasonUnavailable);
        void EnsureInitialized();
        IReadOnlyList<LimitOption> GetLimitOptions();
        string GetCardHintText();
        string GetUnavailableReasonText();
        ProtectionTarget GetRecommendedDefaultTarget();
        ProtectionTarget GetFullChargeTarget();
        bool IsSupportedTarget(ProtectionTarget target);
        ChargeSnapshot ReadSnapshot();
        ApplyResult ApplyTarget(ProtectionTarget target, TimeSpan verifyTimeout);
    }
}
