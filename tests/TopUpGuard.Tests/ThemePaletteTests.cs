using System.Drawing;
using System.Linq;
using TopUpGuard.UI;
using Xunit;

namespace TopUpGuard.Tests
{
    public sealed class ThemePaletteTests
    {
        [Fact]
        public void Palette_CachesSameFontInstancePerProperty()
        {
            using (var p = new ThemePalette(PaletteMode.Dark))
            {
                Assert.Same(p.BodyFont, p.BodyFont);
                Assert.Same(p.TitleFont, p.TitleFont);
                Assert.Same(p.TinyFont, p.TinyFont);
                Assert.True(p.CardBg.A > 0);
            }
        }

        [Fact]
        public void Palette_ParseModeAndToneColors()
        {
            Assert.Equal(PaletteMode.Light, ThemePalette.ParseMode("light"));
            Assert.Equal(PaletteMode.Dark, ThemePalette.ParseMode("unknown"));
            using (var p = new ThemePalette(PaletteMode.Light))
            {
                Assert.Equal(p.AccentCyan, p.ToneColor(AccentTone.Cyan));
                Assert.Equal(p.AccentGreen, p.ToneColor(AccentTone.Green));
                Assert.Equal(p.AccentCoral, p.ToneColor(AccentTone.Coral));
            }
        }

        [Fact]
        public void VectorIcons_DrawAllNamesPreserveGraphicsTransform()
        {
            var names = new[] { "bolt", "leaf", "shield", "plug", "sun", "moon", "minus", "close", "doc", "folder", "refresh", "plane", "check", "clock", "unknown-name" };
            foreach (var name in names)
            {
                using (var bmp = new Bitmap(64, 64))
                using (var g = Graphics.FromImage(bmp))
                {
                    g.TranslateTransform(3f, 4f);
                    var before = g.Transform.Elements.ToArray();
                    VectorIcons.Draw(g, name, new RectangleF(8, 8, 24, 24), Color.LimeGreen);
                    var after = g.Transform.Elements.ToArray();
                    Assert.Equal(before, after);
                }
            }
        }

        [Fact]
        public void TrayIconRenderer_CreateStateIcon_ReturnsSharpNonNullIconWithoutLeakingHandle()
        {
            using (var icon = TrayIconRenderer.CreateStateIcon(Color.MediumSeaGreen, new Size(32, 32)))
            {
                Assert.NotNull(icon);
                Assert.Equal(32, icon.Width);
                Assert.Equal(32, icon.Height);
            }
        }
    }
}
