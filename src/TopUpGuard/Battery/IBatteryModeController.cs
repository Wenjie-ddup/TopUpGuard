using System;

namespace TopUpGuard.Battery
{
    public interface IBatteryModeController
    {
        BatterySnapshot ReadSnapshot();
        void SetModeVerified(ChargeMode mode, TimeSpan verifyTimeout);
    }
}
