using System;

namespace TopUpGuard.Battery
{
    public class BatteryControlException : Exception
    {
        public BatteryControlException()
        {
        }

        public BatteryControlException(string message) : base(message)
        {
        }

        public BatteryControlException(string message, Exception innerException) : base(message, innerException)
        {
        }
    }
}
