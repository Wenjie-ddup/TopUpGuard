using System;

namespace TopUpGuard.Battery
{
    public sealed class RequiresElevationException : BatteryControlException
    {
        public RequiresElevationException(string message, Exception inner = null)
            : base(message, inner)
        {
        }
    }
}
