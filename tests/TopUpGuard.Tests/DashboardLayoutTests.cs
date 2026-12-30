using System;
using System.Collections.Generic;
using System.Drawing;
using TopUpGuard.Control;
using TopUpGuard.UI;
using Xunit;

namespace TopUpGuard.Tests
{
    public sealed class DashboardLayoutTests
    {
        [Theory]
        [InlineData(false, 15)]
        [InlineData(true, 16)]
        public void GetRegions_ReturnsExactCountNonOverlappingInsideWindow(bool showRapid, int expectedCount)
        {
            var regions = DashboardLayout.GetRegions(new DashboardControlProfile
            {
                IsControlAvailable = true,
                ControlStyle = LimitControlStyle.VendorModes,
                RegionIds = LenovoIds(showRapid)
            });
            Assert.Equal(expectedCount, regions.Count);
            Assert.Equal(expectedCount, DistinctIds(regions).Count);

            for (var i = 0; i < regions.Count; i++)
            {
                var r = regions[i].Bounds;
                Assert.True(r.Left >= 0f && r.Top >= 0f, regions[i].Id + " outside top/left");
                Assert.True(r.Right <= DashboardLayout.LogicalWidth && r.Bottom <= DashboardLayout.LogicalHeight, regions[i].Id + " outside bottom/right");
                Assert.True(r.Width > 10f && r.Height > 10f, regions[i].Id + " too small");

                for (var j = i + 1; j < regions.Count; j++)
                {
                    var r2 = regions[j].Bounds;
                    var overlapW = Math.Min(r.Right, r2.Right) - Math.Max(r.Left, r2.Left);
                    var overlapH = Math.Min(r.Bottom, r2.Bottom) - Math.Max(r.Top, r2.Top);
                    Assert.False(overlapW > 0.01f && overlapH > 0.01f, regions[i].Id + " overlaps " + regions[j].Id);
                }
            }
        }

        [Theory]
        [InlineData(false, new string[] { "mode-conservation", "mode-normal" })]
        [InlineData(true, new string[] { "mode-conservation", "mode-normal", "mode-rapid" })]
        public void GetRegions_ModeSegmentsRespectOrderAndShareTrack(bool showRapid, string[] expectedOrder)
        {
            var regions = DashboardLayout.GetRegions(new DashboardControlProfile
            {
                IsControlAvailable = true,
                ControlStyle = LimitControlStyle.VendorModes,
                RegionIds = LenovoIds(showRapid)
            });
            var modeRegions = new List<DashboardRegion>();
            foreach (var expected in expectedOrder)
            {
                DashboardRegion match = null;
                foreach (var r in regions)
                {
                    if (r.Id == expected) match = r;
                }
                Assert.NotNull(match);
                modeRegions.Add(match);
            }

            Assert.Equal(expectedOrder.Length, modeRegions.Count);
            var sumWidth = 0f;
            for (var i = 0; i < modeRegions.Count; i++)
            {
                var r = modeRegions[i].Bounds;
                sumWidth += r.Width;
                Assert.True(r.Top >= DashboardLayout.SegmentTrack.Top && r.Bottom <= DashboardLayout.SegmentTrack.Bottom, "mode segment outside track vertically");
                if (i > 0) Assert.Equal(modeRegions[i - 1].Bounds.Right, r.Left, 3);
            }
            Assert.Equal(DashboardLayout.SegmentTrack.Width - 8f, sumWidth, 2);
        }

        [Fact]
        public void GetRegions_AreDeterministicAndFixedAcrossCalls()
        {
            var profileA = new DashboardControlProfile
            {
                IsControlAvailable = true,
                ControlStyle = LimitControlStyle.VendorModes,
                RegionIds = LenovoIds(true)
            };
            var profileB = new DashboardControlProfile
            {
                IsControlAvailable = true,
                ControlStyle = LimitControlStyle.VendorModes,
                RegionIds = LenovoIds(true)
            };
            var a = DashboardLayout.GetRegions(profileA);
            var b = DashboardLayout.GetRegions(profileB);
            for (var i = 0; i < a.Count; i++)
            {
                Assert.Equal(a[i].Id, b[i].Id);
                Assert.Equal(a[i].Bounds, b[i].Bounds);
            }
        }

        private static List<string> LenovoIds(bool showRapid)
        {
            var ids = new List<string> { "mode-conservation", "mode-normal" };
            if (showRapid) ids.Add("mode-rapid");
            return ids;
        }

        private static HashSet<string> DistinctIds(List<DashboardRegion> regions)
        {
            var set = new HashSet<string>();
            foreach (var r in regions) set.Add(r.Id);
            return set;
        }
    }
}
