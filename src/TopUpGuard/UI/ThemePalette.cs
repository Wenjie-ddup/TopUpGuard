using System;
using System.Drawing;

namespace TopUpGuard.UI
{
    public enum PaletteMode
    {
        Dark = 0,
        Light = 1
    }

    public sealed class ThemePalette : IDisposable
    {
        private bool _disposed;
        private readonly Font _titleFont;
        private readonly Font _sectionFont;
        private readonly Font _bodyFont;
        private readonly Font _smallFont;
        private readonly Font _tinyFont;
        private readonly Font _badgeFont;
        private readonly Font _heroNumberFont;
        private readonly Font _ringPercentFont;
        private readonly Font _heroUnitFont;
        private readonly Font _metricValueFont;
        private readonly Font _buttonFont;

        public ThemePalette(PaletteMode mode)
        {
            Mode = mode;
            if (mode == PaletteMode.Light)
            {
                WindowBgTop = Color.FromArgb(245, 248, 253);
                WindowBgBottom = Color.FromArgb(236, 242, 251);
                CardBg = Color.FromArgb(255, 255, 255);
                CardBorder = Color.FromArgb(225, 232, 242);
                SegmentTrackBg = Color.FromArgb(236, 241, 249);
                TextPrimary = Color.FromArgb(15, 23, 42);
                TextSecondary = Color.FromArgb(71, 85, 105);
                TextMuted = Color.FromArgb(100, 116, 139);
                AccentGreen = Color.FromArgb(5, 150, 105);
                AccentCyan = Color.FromArgb(2, 132, 199);
                AccentIndigo = Color.FromArgb(99, 102, 241);
                AccentAmber = Color.FromArgb(217, 119, 6);
                AccentCoral = Color.FromArgb(225, 29, 72);
                ShadowColor = Color.FromArgb(24, 15, 23, 42);
            }
            else
            {
                WindowBgTop = Color.FromArgb(19, 26, 40);
                WindowBgBottom = Color.FromArgb(12, 17, 26);
                CardBg = Color.FromArgb(23, 31, 46);
                CardBorder = Color.FromArgb(38, 50, 72);
                SegmentTrackBg = Color.FromArgb(15, 22, 34);
                TextPrimary = Color.FromArgb(241, 245, 249);
                TextSecondary = Color.FromArgb(154, 168, 190);
                TextMuted = Color.FromArgb(100, 116, 139);
                AccentGreen = Color.FromArgb(52, 211, 153);
                AccentCyan = Color.FromArgb(56, 189, 248);
                AccentIndigo = Color.FromArgb(129, 140, 248);
                AccentAmber = Color.FromArgb(251, 191, 36);
                AccentCoral = Color.FromArgb(251, 113, 133);
                ShadowColor = Color.FromArgb(85, 0, 0, 0);
            }

            _titleFont = CreateFont(15f, FontStyle.Bold);
            _sectionFont = CreateFont(10.5f, FontStyle.Bold);
            _bodyFont = CreateFont(9.5f, FontStyle.Regular);
            _smallFont = CreateFont(8.5f, FontStyle.Regular);
            _tinyFont = CreateFont(7.5f, FontStyle.Regular);
            _badgeFont = CreateFont(8.5f, FontStyle.Bold);
            _heroNumberFont = CreateFont(30f, FontStyle.Bold);
            _ringPercentFont = CreateFont(25f, FontStyle.Bold);
            _heroUnitFont = CreateFont(11f, FontStyle.Bold);
            _metricValueFont = CreateFont(11f, FontStyle.Bold);
            _buttonFont = CreateFont(10f, FontStyle.Bold);
        }

        public PaletteMode Mode { get; private set; }

        public Color WindowBgTop { get; private set; }
        public Color WindowBgBottom { get; private set; }
        public Color CardBg { get; private set; }
        public Color CardBorder { get; private set; }
        public Color SegmentTrackBg { get; private set; }
        public Color TextPrimary { get; private set; }
        public Color TextSecondary { get; private set; }
        public Color TextMuted { get; private set; }
        public Color AccentGreen { get; private set; }
        public Color AccentCyan { get; private set; }
        public Color AccentIndigo { get; private set; }
        public Color AccentAmber { get; private set; }
        public Color AccentCoral { get; private set; }
        public Color ShadowColor { get; private set; }

        public Font TitleFont { get { return _titleFont; } }
        public Font SectionFont { get { return _sectionFont; } }
        public Font BodyFont { get { return _bodyFont; } }
        public Font SmallFont { get { return _smallFont; } }
        public Font TinyFont { get { return _tinyFont; } }
        public Font BadgeFont { get { return _badgeFont; } }
        public Font HeroNumberFont { get { return _heroNumberFont; } }
        public Font RingPercentFont { get { return _ringPercentFont; } }
        public Font HeroUnitFont { get { return _heroUnitFont; } }
        public Font MetricValueFont { get { return _metricValueFont; } }
        public Font ButtonFont { get { return _buttonFont; } }

        public Color ToneColor(AccentTone tone)
        {
            switch (tone)
            {
                case AccentTone.Green: return AccentGreen;
                case AccentTone.Cyan: return AccentCyan;
                case AccentTone.Indigo: return AccentIndigo;
                case AccentTone.Amber: return AccentAmber;
                case AccentTone.Coral: return AccentCoral;
                default: return TextMuted;
            }
        }

        public static PaletteMode ParseMode(string themeName)
        {
            return themeName == "light" ? PaletteMode.Light : PaletteMode.Dark;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _titleFont.Dispose();
            _sectionFont.Dispose();
            _bodyFont.Dispose();
            _smallFont.Dispose();
            _tinyFont.Dispose();
            _badgeFont.Dispose();
            _heroNumberFont.Dispose();
            _ringPercentFont.Dispose();
            _heroUnitFont.Dispose();
            _metricValueFont.Dispose();
            _buttonFont.Dispose();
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
    }
}
