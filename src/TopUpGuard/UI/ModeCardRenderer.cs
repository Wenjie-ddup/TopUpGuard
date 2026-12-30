using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using TopUpGuard.Control;

namespace TopUpGuard.UI
{
    public static class ModeCardRenderer
    {
        private static readonly StringFormat FormatLeft = CreateFormat(StringAlignment.Near);
        private static readonly StringFormat FormatCenter = CreateFormat(StringAlignment.Center);
        private static readonly StringFormat FormatRight = CreateFormat(StringAlignment.Far);
        private static readonly StringFormat FormatHintLeft = CreateWrapFormat(StringAlignment.Near);
        private static readonly StringFormat FormatHintCenter = CreateWrapFormat(StringAlignment.Center);

        public static void Draw(Graphics g, DashboardViewModel vm, IReadOnlyList<DashboardRegion> regions, ThemePalette palette, string hoverRegionId, string pressedRegionId)
        {
            if (g == null || vm == null || palette == null) return;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;

            FillRounded(g, DashboardLayout.ModeCard, 16f, palette.CardBg);
            StrokeRounded(g, DashboardLayout.ModeCard, 16f, palette.CardBorder, 1f);

            if (!vm.IsControlAvailable)
            {
                DrawReadOnly(g, vm, regions, palette, hoverRegionId, pressedRegionId);
                return;
            }

            if (vm.ControlStyle == LimitControlStyle.ChargeRange)
            {
                DrawChargeRange(g, vm, regions, palette, hoverRegionId, pressedRegionId);
                return;
            }

            DrawPills(g, vm, regions, palette, hoverRegionId);
        }

        private static void DrawHeaderTexts(Graphics g, DashboardViewModel vm, ThemePalette palette, float rightBoxLeft, float rightBoxWidth)
        {
            DrawText(g, vm.ModeCardTitleText, palette.SectionFont, palette.TextPrimary, new RectangleF(32f, 262f, 144f, 20f), FormatLeft);
            var rightRect = new RectangleF(rightBoxLeft, 264f, rightBoxWidth, 18f);
            DrawText(g, vm.ModeCardTopRightText, palette.TinyFont, palette.TextMuted, rightRect, FormatRight);
        }

        private static void DrawReadOnly(Graphics g, DashboardViewModel vm, IReadOnlyList<DashboardRegion> regions, ThemePalette palette, string hoverRegionId, string pressedRegionId)
        {
            DrawHeaderTexts(g, vm, palette, 218f, 200f);

            var reasonRect = new RectangleF(36f, 283f, 380f, 19f);
            DrawText(g, vm.UnavailableReason, palette.SmallFont, palette.TextSecondary, reasonRect, FormatCenter);

            var buttonRect = FindRegionBounds(regions, "diag-export", new RectangleF(128f, 304f, 196f, 36f));
            var hover = string.Equals(hoverRegionId, "diag-export", StringComparison.Ordinal);
            var pressed = string.Equals(pressedRegionId, "diag-export", StringComparison.Ordinal);
            var accent = palette.AccentCyan;
            var bg = pressed ? Color.FromArgb(85, accent) : hover ? Color.FromArgb(48, accent) : palette.SegmentTrackBg;
            FillRounded(g, buttonRect, 10f, bg);
            StrokeRounded(g, buttonRect, 10f, accent, pressed ? 1.8f : 1.2f);
            DrawText(g, vm.ExportDiagButtonText, palette.BadgeFont, palette.TextPrimary, buttonRect, FormatCenter);

            DrawText(g, vm.ModeHintText, palette.SmallFont, palette.TextMuted, new RectangleF(36f, 356f, 380f, 40f), FormatHintCenter);
        }

        private static void DrawChargeRange(Graphics g, DashboardViewModel vm, IReadOnlyList<DashboardRegion> regions, ThemePalette palette, string hoverRegionId, string pressedRegionId)
        {
            var hasStandardRegion = FindRegion(regions, "range-standard") != null;
            if (hasStandardRegion)
            {
                DrawText(g, vm.ModeCardTitleText, palette.SectionFont, palette.TextPrimary, new RectangleF(32f, 262f, 144f, 20f), FormatLeft);
                DrawText(g, vm.ModeCardTopRightText, palette.TinyFont, palette.TextMuted, new RectangleF(180f, 264f, 150f, 18f), FormatRight);
            }
            else
            {
                DrawHeaderTexts(g, vm, palette, 218f, 200f);
            }

            var labelColor = vm.ModeSelectionEnabled ? palette.TextSecondary : palette.TextMuted;
            DrawText(g, vm.StopAtLabelText, palette.SmallFont, labelColor, new RectangleF(36f, 290f, 62f, 28f), FormatRight);
            DrawText(g, vm.StartAtLabelText, palette.SmallFont, labelColor, new RectangleF(36f, 322f, 62f, 28f), FormatRight);

            if (regions != null)
            {
                foreach (var region in regions)
                {
                    if (region == null || !DashboardLayout.IsChargeRangeSlotRegionId(region.Id)) continue;
                    var option = FindOption(vm.Options, region.Id);
                    var selected = option != null && option.IsSelected;
                    var text = option != null && !string.IsNullOrEmpty(option.Title) ? option.Title : FallbackSlotText(region.Id);
                    var isStandard = string.Equals(region.Id, "range-standard", StringComparison.Ordinal);

                    DrawSlotPill(g, region.Bounds, text, selected, isStandard, vm.ModeSelectionEnabled,
                        string.Equals(hoverRegionId, region.Id, StringComparison.Ordinal),
                        string.Equals(pressedRegionId, region.Id, StringComparison.Ordinal),
                        palette);
                }
            }

            DrawText(g, vm.ModeHintText, palette.SmallFont, palette.TextSecondary, new RectangleF(36f, 356f, 380f, 40f), FormatHintLeft);
        }

        private static void DrawSlotPill(Graphics g, RectangleF r, string text, bool selected, bool isStandard, bool enabled, bool hover, bool pressed, ThemePalette palette)
        {
            var accent = selected ? palette.AccentGreen : palette.TextMuted;
            Color bg;
            Color border;
            if (selected)
            {
                bg = Color.FromArgb(palette.Mode == PaletteMode.Dark ? 38 : 28, accent);
                border = accent;
            }
            else
            {
                bg = hover && enabled ? palette.CardBorder : palette.SegmentTrackBg;
                border = pressed && enabled ? palette.AccentGreen : palette.CardBorder;
            }

            FillRounded(g, r, 8f, bg);
            StrokeRounded(g, r, 8f, border, selected ? 1.3f : 1f);

            var fg = !enabled ? palette.TextMuted : (selected ? palette.TextPrimary : palette.TextSecondary);
            using (var font = CreateFont(isStandard ? 8f : 8.5f, selected ? FontStyle.Bold : FontStyle.Regular))
            {
                DrawText(g, text, font, fg, r, FormatCenter);
            }
        }

        private static void DrawPills(Graphics g, DashboardViewModel vm, IReadOnlyList<DashboardRegion> regions, ThemePalette palette, string hoverRegionId)
        {
            DrawHeaderTexts(g, vm, palette, 218f, 200f);

            var track = DashboardLayout.SegmentTrack;
            FillRounded(g, track, 13f, palette.SegmentTrackBg);
            StrokeRounded(g, track, 13f, palette.CardBorder, 1f);

            var accent = palette.ToneColor(vm.Accent);
            if (accent == palette.TextMuted || accent.ToArgb() == 0) accent = palette.AccentGreen;

            if (vm.Options != null && regions != null)
            {
                foreach (var option in vm.Options)
                {
                    if (option == null || string.IsNullOrEmpty(option.RegionId)) continue;
                    var region = FindRegion(regions, option.RegionId);
                    if (region == null) continue;

                    var r = new RectangleF(region.Bounds.X + 3f, region.Bounds.Y + 2f, region.Bounds.Width - 6f, region.Bounds.Height - 4f);
                    if (r.Width <= 0f || r.Height <= 0f) continue;

                    var selected = option.IsSelected;
                    var enabled = vm.ModeSelectionEnabled;
                    var hover = enabled && string.Equals(hoverRegionId, option.RegionId, StringComparison.Ordinal);

                    Color bg;
                    Color border;
                    if (selected)
                    {
                        bg = Color.FromArgb(palette.Mode == PaletteMode.Dark ? 38 : 28, accent);
                        border = accent;
                    }
                    else
                    {
                        bg = hover ? palette.CardBorder : palette.SegmentTrackBg;
                        border = hover ? palette.TextMuted : palette.CardBorder;
                    }

                    FillRounded(g, r, 11f, bg);
                    StrokeRounded(g, r, 11f, border, selected ? 1.5f : 1f);

                    var titleColor = !enabled ? palette.TextMuted : (selected ? palette.TextPrimary : palette.TextSecondary);
                    var subColor = palette.TextMuted;
                    var titleText = option.Title ?? string.Empty;
                    var hasSub = !string.IsNullOrEmpty(option.Subtitle)
                        && r.Height >= 40f
                        && titleText.IndexOf(option.Subtitle, StringComparison.OrdinalIgnoreCase) < 0;

                    var titleFontSize = hasSub ? 9f : 9.5f;
                    using (var measureFont = CreateFont(titleFontSize, FontStyle.Bold))
                    {
                        if (g.MeasureString(titleText, measureFont).Width > r.Width - 8f) titleFontSize = 8f;
                    }

                    using (var titleFont = CreateFont(titleFontSize, FontStyle.Bold))
                    {
                        if (hasSub)
                        {
                            DrawText(g, titleText, titleFont, titleColor, new RectangleF(r.X + 3f, r.Y + 7f, r.Width - 6f, 21f), FormatCenter);
                            DrawText(g, option.Subtitle, palette.TinyFont, subColor, new RectangleF(r.X + 3f, r.Y + 29f, r.Width - 6f, 18f), FormatCenter);
                        }
                        else
                        {
                            DrawText(g, titleText, titleFont, titleColor, r, FormatCenter);
                        }
                    }
                }
            }

            DrawText(g, vm.ModeHintText, palette.SmallFont, palette.TextSecondary, new RectangleF(36f, 356f, 380f, 40f), FormatHintLeft);
        }

        private static string FallbackSlotText(string regionId)
        {
            if (string.IsNullOrEmpty(regionId)) return string.Empty;
            if (regionId.StartsWith("stop-", StringComparison.Ordinal) || regionId.StartsWith("start-", StringComparison.Ordinal))
            {
                var suffix = regionId.Substring(regionId.IndexOf('-') + 1);
                int pct;
                if (int.TryParse(suffix, out pct)) return pct.ToString() + "%";
            }
            return regionId;
        }

        private static DashboardOptionVm FindOption(List<DashboardOptionVm> options, string regionId)
        {
            if (options == null || string.IsNullOrEmpty(regionId)) return null;
            foreach (var option in options)
            {
                if (option != null && string.Equals(option.RegionId, regionId, StringComparison.Ordinal)) return option;
            }
            return null;
        }

        private static DashboardRegion FindRegion(IReadOnlyList<DashboardRegion> regions, string id)
        {
            if (regions == null) return null;
            foreach (var region in regions)
            {
                if (region != null && string.Equals(region.Id, id, StringComparison.Ordinal)) return region;
            }
            return null;
        }

        private static RectangleF FindRegionBounds(IReadOnlyList<DashboardRegion> regions, string id, RectangleF fallback)
        {
            var found = FindRegion(regions, id);
            return found != null ? found.Bounds : fallback;
        }

        private static Font CreateFont(float pointSize, FontStyle style)
        {
            var logicalPixels = pointSize * 96f / 72f;
            try
            {
                return new Font("Microsoft YaHei UI", logicalPixels, style, GraphicsUnit.Pixel);
            }
            catch
            {
                return new Font(FontFamily.GenericSansSerif, logicalPixels, style, GraphicsUnit.Pixel);
            }
        }

        private static StringFormat CreateWrapFormat(StringAlignment alignment)
        {
            var sf = new StringFormat();
            sf.Alignment = alignment;
            sf.LineAlignment = StringAlignment.Center;
            sf.Trimming = StringTrimming.EllipsisWord;
            sf.FormatFlags = StringFormatFlags.LineLimit;
            return sf;
        }

        private static StringFormat CreateFormat(StringAlignment alignment)
        {
            var sf = new StringFormat();
            sf.Alignment = alignment;
            sf.LineAlignment = StringAlignment.Center;
            sf.Trimming = StringTrimming.EllipsisCharacter;
            sf.FormatFlags = StringFormatFlags.NoWrap;
            return sf;
        }

        private static void DrawText(Graphics g, string text, Font font, Color color, RectangleF rect, StringFormat format)
        {
            if (string.IsNullOrEmpty(text) || rect.Width <= 0f || rect.Height <= 0f) return;
            using (var brush = new SolidBrush(color))
            {
                g.DrawString(text, font, brush, rect, format);
            }
        }

        private static void FillRounded(Graphics g, RectangleF rect, float radius, Color color)
        {
            if (rect.Width <= 0f || rect.Height <= 0f) return;
            using (var path = VectorIcons.RoundedRectPath(rect, radius))
            using (var brush = new SolidBrush(color))
            {
                g.FillPath(brush, path);
            }
        }

        private static void StrokeRounded(Graphics g, RectangleF rect, float radius, Color color, float width)
        {
            if (rect.Width <= 0f || rect.Height <= 0f) return;
            using (var path = VectorIcons.RoundedRectPath(rect, radius))
            using (var pen = new Pen(color, width))
            {
                pen.LineJoin = LineJoin.Round;
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawPath(pen, path);
            }
        }
    }
}
