using System;
using System.Drawing;

namespace TopUpGuard.UI
{
    public static class WindowPlacement
    {
        public static Point CenterInWorkArea(Rectangle workArea, Size windowSize)
        {
            var dx = (workArea.Width - windowSize.Width) / 2;
            var dy = (workArea.Height - windowSize.Height) / 2;
            var x = workArea.Left + Math.Max(0, dx);
            var y = workArea.Top + Math.Max(0, dy);
            return new Point(x, y);
        }
    }
}
