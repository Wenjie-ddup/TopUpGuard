using System.Drawing;
using TopUpGuard.UI;
using Xunit;

namespace TopUpGuard.Tests.UI
{
    public class WindowPlacementTests
    {
        [Fact]
        public void CenterInWorkArea_PlacesWindowCenteredInsideWorkArea()
        {
            var work = new Rectangle(0, 0, 3072, 1824);
            var win = new Size(904, 1444);

            var p = WindowPlacement.CenterInWorkArea(work, win);
            var rect = new Rectangle(p, win);

            Assert.Equal(1084, p.X);
            Assert.Equal(190, p.Y);
            Assert.True(work.Contains(rect));
        }

        [Fact]
        public void CenterInWorkArea_WindowTallerThanWorkArea_PinsTopToWorkAreaTopAndCentersHorizontally()
        {
            var work = new Rectangle(0, 0, 3072, 1300);
            var win = new Size(904, 1444);

            var p = WindowPlacement.CenterInWorkArea(work, win);
            var rect = new Rectangle(p, win);

            Assert.Equal(0, p.Y);
            Assert.Equal(1084, p.X);
            Assert.True(rect.Right <= work.Right);
            Assert.True(rect.Bottom > work.Bottom);
        }

        [Fact]
        public void CenterInWorkArea_RespectsOffsetWorkAreaOrigin()
        {
            var work = new Rectangle(-2560, 30, 2560, 1400);
            var win = new Size(904, 1444);

            var p = WindowPlacement.CenterInWorkArea(work, win);
            var rect = new Rectangle(p, win);

            Assert.Equal(-1732, p.X);
            Assert.Equal(30, p.Y);
            Assert.True(p.X >= work.Left);
            Assert.True(rect.Right <= work.Right);
        }
    }
}
