using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using TopUpGuard.Control;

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

        private static readonly Dictionary<string, RectangleF> ChargeRangeSlotRects = new Dictionary<string, RectangleF>(StringComparer.Ordinal)
        {
            ["stop-60"] = new RectangleF(102f, 290f, 70f, 28f),
            ["stop-70"] = new RectangleF(178f, 290f, 70f, 28f),
            ["stop-80"] = new RectangleF(254f, 290f, 70f, 28f),
            ["stop-90"] = new RectangleF(330f, 290f, 70f, 28f),
            ["start-40"] = new RectangleF(102f, 322f, 92f, 28f),
            ["start-50"] = new RectangleF(202f, 322f, 92f, 28f),
            ["start-60"] = new RectangleF(302f, 322f, 92f, 28f),
            ["range-standard"] = new RectangleF(338f, 264f, 74f, 22f)
        };

        public static RectangleF HeroCard { get { return new RectangleF(18f, 60f, 416f, 184f); } }
        public static RectangleF RingRect { get { return new RectangleF(36f, 86f, 132f, 132f); } }
        public static RectangleF ModeCard { get { return new RectangleF(18f, 254f, 416f, 150f); } }
        public static RectangleF SegmentTrack { get { return new RectangleF(32f, 290f, 388f, 64f); } }
        public static RectangleF TopUpCard { get { return new RectangleF(18f, 414f, 416f, 222f); } }
        public static RectangleF CountdownStripRect { get { return new RectangleF(32f, 554f, 388f, 24f); } }
        public static RectangleF FeedbackStripRect { get { return new RectangleF(32f, 642f, 388f, 24f); } }

        public static IReadOnlyCollection<string> ChargeRangeSlotRegionIds
        {
            get { return ChargeRangeSlotRects.Keys; }
        }

        public static bool IsChargeRangeSlotRegionId(string regionId)
        {
            return !string.IsNullOrEmpty(regionId) && ChargeRangeSlotRects.ContainsKey(regionId);
        }

        public static List<DashboardRegion> GetRegions(DashboardControlProfile profile)
        {
            var list = new List<DashboardRegion>
            {
                new DashboardRegion("theme", new RectangleF(344f, 15f, 28f, 28f)),
                new DashboardRegion("minimize", new RectangleF(378f, 15f, 28f, 28f)),
                new DashboardRegion("close", new RectangleF(412f, 15f, 28f, 28f))
            };

            AddModeCardRegions(list, profile);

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

        private static void AddModeCardRegions(List<DashboardRegion> list, DashboardControlProfile profile)
        {
            if (profile == null || !profile.IsControlAvailable)
            {
                list.Add(new DashboardRegion("diag-export", new RectangleF(128f, 304f, 196f, 36f)));
                return;
            }

            var ids = DistinctRegionIds(profile.RegionIds);
            if (ids.Count == 0) return;

            if (profile.ControlStyle == LimitControlStyle.ChargeRange)
            {
                foreach (var id in ids)
                {
                    RectangleF bounds;
                    if (ChargeRangeSlotRects.TryGetValue(id, out bounds))
                    {
                        list.Add(new DashboardRegion(id, bounds));
                    }
                }
                return;
            }

            var track = SegmentTrack;
            var count = ids.Count;
            var segW = (track.Width - 8f) / count;
            for (var i = 0; i < count; i++)
            {
                list.Add(new DashboardRegion(ids[i], new RectangleF(36f + i * segW, 294f, segW, 56f)));
            }
        }

        private static List<string> DistinctRegionIds(List<string> source)
        {
            var result = new List<string>();
            if (source == null) return result;

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var id in source)
            {
                if (string.IsNullOrEmpty(id)) continue;
                if (seen.Add(id)) result.Add(id);
            }
            return result;
        }

        public static ProtectionTarget TryBuildRangeTarget(string regionId, ProtectionTarget currentTarget, IReadOnlyList<LimitOption> options)
        {
            if (string.IsNullOrEmpty(regionId)) return null;
            var isStop = regionId.StartsWith("stop-", StringComparison.Ordinal);
            if (!isStop && !regionId.StartsWith("start-", StringComparison.Ordinal)) return null;

            int pct;
            var suffix = regionId.Substring(isStop ? 5 : 6);
            if (!int.TryParse(suffix, NumberStyles.Integer, CultureInfo.InvariantCulture, out pct)) return null;

            var currentIsRange = currentTarget != null && string.Equals(currentTarget.Kind, "range", StringComparison.Ordinal);
            int? start;
            int? stop;
            if (isStop)
            {
                stop = pct;
                start = currentIsRange ? currentTarget.StartPercent : null;
                if (!start.HasValue) start = DefaultStartForStop(pct, options);
            }
            else
            {
                start = pct;
                stop = currentIsRange ? currentTarget.StopPercent : null;
                if (!stop.HasValue) stop = DefaultStopForStart(pct, options);
            }

            if (!start.HasValue || !stop.HasValue
                || start.Value >= stop.Value
                || start.Value < 20 || start.Value > 100
                || stop.Value < 20 || stop.Value > 100)
            {
                return null;
            }

            return new ProtectionTarget { Kind = "range", StartPercent = start.Value, StopPercent = stop.Value };
        }

        private static int? DefaultStartForStop(int stop, IReadOnlyList<LimitOption> options)
        {
            int? best = null;
            foreach (var s in CollectSlotPercents("start-", options))
            {
                if (s < stop && (!best.HasValue || s > best.Value)) best = s;
            }
            if (best.HasValue) return best;

            var fallback = Math.Max(20, stop - 10);
            if (fallback < stop) return fallback;
            return 40 < stop ? (int?)40 : null;
        }

        private static int? DefaultStopForStart(int start, IReadOnlyList<LimitOption> options)
        {
            int? best = null;
            foreach (var s in CollectSlotPercents("stop-", options))
            {
                if (s > start && (!best.HasValue || s < best.Value)) best = s;
            }
            if (best.HasValue) return best;

            return start + 10 <= 100 ? (int?)(start + 10) : null;
        }

        private static List<int> CollectSlotPercents(string prefix, IReadOnlyList<LimitOption> options)
        {
            var list = new List<int>();
            if (options == null) return list;

            foreach (var option in options)
            {
                if (option == null || string.IsNullOrEmpty(option.RegionId) || !option.RegionId.StartsWith(prefix, StringComparison.Ordinal)) continue;
                int value;
                if (int.TryParse(option.RegionId.Substring(prefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
                {
                    list.Add(value);
                }
            }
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
