using System.Collections.Generic;
using TopUpGuard.Control;

namespace TopUpGuard.UI
{
    public sealed class DashboardControlProfile
    {
        public LimitControlStyle ControlStyle { get; set; }
        public List<string> RegionIds { get; set; } = new List<string>();
        public bool IsControlAvailable { get; set; }
    }
}
