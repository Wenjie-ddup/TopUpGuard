using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using TopUpGuard.Battery;
using TopUpGuard.Control;
using TopUpGuard.Policy;

namespace TopUpGuard.UI
{
    public static class TrayIconRenderer
    {
        public static Color AccentFor(ChargeSnapshot snapshot, PolicyState state, DateTimeOffset nowUtc)
        {
            if (state != null && state.TemporarySession != null)
            {
                return Color.DarkOrange;
            }

            var mode = UiText.LegacyModeOf(snapshot);
            switch (mode)
            {
                case ChargeMode.Conservation: return Color.SeaGreen;
                case ChargeMode.RapidCharge: return Color.DodgerBlue;
                case ChargeMode.Normal: return Color.Goldenrod;
                default: return Color.Gray;
            }
        }

        public static Color ModernAccentFor(AccentTone tone)
        {
            switch (tone)
            {
                case AccentTone.Green: return Color.FromArgb(52, 211, 153);
                case AccentTone.Cyan: return Color.FromArgb(56, 189, 248);
                case AccentTone.Indigo: return Color.FromArgb(129, 140, 248);
                case AccentTone.Amber: return Color.FromArgb(251, 191, 36);
                case AccentTone.Coral: return Color.FromArgb(251, 113, 133);
                default: return Color.FromArgb(148, 163, 184);
            }
        }

        public static Icon CreateStateIcon(Color accent, Size pixelSize)
        {
            if (pixelSize.Width <= 0 || pixelSize.Height <= 0)
            {
                pixelSize = new Size(24, 24);
            }

            var ss = 4;
            var superW = pixelSize.Width * ss;
            var superH = pixelSize.Height * ss;

            using (var super = new Bitmap(superW, superH, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(super))
                {
                    g.Clear(Color.Transparent);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;

                    var margin = superW * 0.045f;
                    var tileRect = new RectangleF(margin, margin, superW - 2f * margin, superH - 2f * margin);
                    using (var tilePath = VectorIcons.RoundedRectPath(tileRect, tileRect.Width * 0.25f))
                    using (var bg = new LinearGradientBrush(new PointF(0, 0), new PointF(superW, superH), Color.FromArgb(25, 38, 54), Color.FromArgb(13, 19, 29)))
                    using (var border = new Pen(Color.FromArgb(70, accent), Math.Max(1f, ss * 0.7f)))
                    {
                        g.FillPath(bg, tilePath);
                        g.DrawPath(border, tilePath);
                    }

                    var pad = tileRect.Width * 0.13f;
                    var ringRect = RectangleF.FromLTRB(tileRect.Left + pad, tileRect.Top + pad, tileRect.Right - pad, tileRect.Bottom - pad);
                    using (var glowPen = new Pen(Color.FromArgb(46, accent), tileRect.Width * 0.18f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    {
                        g.DrawArc(glowPen, ringRect, -90f, 285f);
                    }
                    using (var ringPen = new Pen(accent, tileRect.Width * 0.11f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    {
                        g.DrawArc(ringPen, ringRect, -90f, 285f);
                    }

                    var iconSize = tileRect.Width * 0.50f;
                    var boltRect = new RectangleF(
                        tileRect.X + (tileRect.Width - iconSize) / 2f,
                        tileRect.Y + (tileRect.Height - iconSize) / 2f + tileRect.Height * 0.015f,
                        iconSize,
                        iconSize);
                    VectorIcons.Draw(g, "bolt", boltRect, Color.White);
                }

                using (var finalBmp = new Bitmap(pixelSize.Width, pixelSize.Height, PixelFormat.Format32bppArgb))
                using (var fg = Graphics.FromImage(finalBmp))
                {
                    fg.Clear(Color.Transparent);
                    fg.CompositingMode = CompositingMode.SourceCopy;
                    fg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    fg.SmoothingMode = SmoothingMode.HighQuality;
                    fg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    fg.CompositingQuality = CompositingQuality.HighQuality;
                    fg.DrawImage(super, new Rectangle(0, 0, pixelSize.Width, pixelSize.Height));
                    return IconFromBitmap(finalBmp);
                }
            }
        }

        public static Icon CreateIcon(Color accent, string badgeText = null)
        {
            using (var bmp = new Bitmap(32, 32, PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                using (var bodyBrush = new SolidBrush(accent))
                using (var borderPen = new Pen(Color.FromArgb(55, 60, 65), 2f))
                using (var nubBrush = new SolidBrush(Color.FromArgb(70, 75, 80)))
                {
                    var body = new Rectangle(3, 7, 23, 19);
                    g.FillRectangle(bodyBrush, body);
                    g.DrawRectangle(borderPen, body);
                    g.FillRectangle(nubBrush, 26, 12, 3, 9);
                }

                return IconFromBitmap(bmp);
            }
        }

        private static Icon IconFromBitmap(Bitmap bmp)
        {
            var handle = bmp.GetHicon();
            Icon wrapper = null;
            try
            {
                wrapper = Icon.FromHandle(handle);
                return (Icon)wrapper.Clone();
            }
            finally
            {
                DestroyIcon(handle);
                if (wrapper != null)
                {
                    wrapper.Dispose();
                }
            }
        }

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr handle);
    }
}
