using System.Collections.Generic;
using System.Drawing;

namespace TopUpGuard.UI
{
    public sealed class DashboardRegion
    {
        public DashboardRegion(string id, RectangleF bounds)
        {
            Id = id;
            Bounds = bounds;
        }

        public string Id { get; private set; }
        public RectangleF Bounds { get; private set; }
    }

    public static class DashboardLayout
    {
        public const float LogicalWidth = 452f;
        public const float LogicalHeight = 722f;

        public static RectangleF HeroCard { get { return new RectangleF(18f, 60f, 416f, 184f); } }
        public static RectangleF RingRect { get { return new RectangleF(36f, 86f, 132f, 132f); } }
        public static RectangleF ModeCard { get { return new RectangleF(18f, 254f, 416f, 150f); } }
        public static RectangleF SegmentTrack { get { return new RectangleF(32f, 290f, 388f, 64f); } }
        public static RectangleF TopUpCard { get { return new RectangleF(18f, 414f, 416f, 222f); } }
        public static RectangleF CountdownStripRect { get { return new RectangleF(32f, 554f, 388f, 24f); } }
        public static RectangleF FeedbackStripRect { get { return new RectangleF(32f, 642f, 388f, 24f); } }

        public static List<DashboardRegion> GetRegions(bool showRapid)
        {
            var list = new List<DashboardRegion>
            {
                new DashboardRegion("theme", new RectangleF(344f, 15f, 28f, 28f)),
                new DashboardRegion("minimize", new RectangleF(378f, 15f, 28f, 28f)),
                new DashboardRegion("close", new RectangleF(412f, 15f, 28f, 28f))
            };

            var track = SegmentTrack;
            var segCount = showRapid ? 3 : 2;
            var segW = (track.Width - 8f) / segCount;
            list.Add(new DashboardRegion("mode-conservation", new RectangleF(36f, 294f, segW, 56f)));
            list.Add(new DashboardRegion("mode-normal", new RectangleF(36f + segW, 294f, segW, 56f)));
            if (showRapid)
            {
                list.Add(new DashboardRegion("mode-rapid", new RectangleF(36f + 2f * segW, 294f, segW, 56f)));
            }

            list.Add(new DashboardRegion("duration-60", new RectangleF(232f, 452f, 58f, 28f)));
            list.Add(new DashboardRegion("duration-120", new RectangleF(296f, 452f, 58f, 28f)));
            list.Add(new DashboardRegion("duration-180", new RectangleF(360f, 452f, 58f, 28f)));
            list.Add(new DashboardRegion("toggle-full", new RectangleF(32f, 488f, 388f, 28f)));
            list.Add(new DashboardRegion("toggle-unplug", new RectangleF(32f, 520f, 388f, 28f)));
            list.Add(new DashboardRegion("topup-action", new RectangleF(32f, 582f, 388f, 40f)));

            list.Add(new DashboardRegion("startup", new RectangleF(24f, 674f, 118f, 32f)));
            list.Add(new DashboardRegion("report", new RectangleF(228f, 674f, 66f, 32f)));
            list.Add(new DashboardRegion("logs", new RectangleF(298f, 674f, 66f, 32f)));
            list.Add(new DashboardRegion("refresh", new RectangleF(368f, 674f, 66f, 32f)));

            return list;
        }

        public static RectangleF ScaleRect(RectangleF logical, float scale)
        {
            return new RectangleF(logical.X * scale, logical.Y * scale, logical.Width * scale, logical.Height * scale);
        }

        public static Rectangle ToPhysicalRect(RectangleF logical, float scale)
        {
            var x = (int)System.Math.Floor(logical.X * scale) - 2;
            var y = (int)System.Math.Floor(logical.Y * scale) - 2;
            var right = (int)System.Math.Ceiling(logical.Right * scale) + 2;
            var bottom = (int)System.Math.Ceiling(logical.Bottom * scale) + 2;
            return Rectangle.FromLTRB(x, y, right, bottom);
        }
    }
}
