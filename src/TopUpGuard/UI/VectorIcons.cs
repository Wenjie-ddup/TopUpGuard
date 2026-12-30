using System.Drawing;
using System.Drawing.Drawing2D;

namespace TopUpGuard.UI
{
    public static class VectorIcons
    {
        public static void Draw(Graphics g, string iconName, RectangleF logicalRect, Color color)
        {
            if (g == null || logicalRect.Width <= 0f || logicalRect.Height <= 0f) return;

            var state = g.Save();
            try
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TranslateTransform(logicalRect.X, logicalRect.Y);
                g.ScaleTransform(logicalRect.Width / 24f, logicalRect.Height / 24f);

                using (var pen = new Pen(color, 1.8f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;
                    using (var brush = new SolidBrush(color))
                    {
                        switch (iconName)
                        {
                            case "bolt":
                                DrawBolt(g, pen, brush);
                                break;
                            case "leaf":
                                DrawLeaf(g, pen, brush);
                                break;
                            case "shield":
                                DrawShield(g, pen, brush);
                                break;
                            case "plug":
                                DrawPlug(g, pen, brush);
                                break;
                            case "sun":
                                DrawSun(g, pen, brush);
                                break;
                            case "moon":
                                DrawMoon(g, pen, brush);
                                break;
                            case "minus":
                                pen.Width = 2.2f;
                                g.DrawLine(pen, 5.5f, 12f, 18.5f, 12f);
                                break;
                            case "close":
                                pen.Width = 2.2f;
                                g.DrawLine(pen, 6.5f, 6.5f, 17.5f, 17.5f);
                                g.DrawLine(pen, 17.5f, 6.5f, 6.5f, 17.5f);
                                break;
                            case "doc":
                                DrawDoc(g, pen, brush);
                                break;
                            case "folder":
                                DrawFolder(g, pen, brush);
                                break;
                            case "refresh":
                                DrawRefresh(g, pen);
                                break;
                            case "plane":
                                DrawPlane(g, pen, brush);
                                break;
                            case "check":
                                g.DrawLines(pen, new[] { new PointF(5f, 12.5f), new PointF(10f, 17.5f), new PointF(19f, 7f) });
                                break;
                            case "clock":
                                g.DrawEllipse(pen, 3.5f, 3.5f, 17f, 17f);
                                g.DrawLines(pen, new[] { new PointF(12f, 7f), new PointF(12f, 12.2f), new PointF(15.5f, 14f) });
                                break;
                            default:
                                g.FillEllipse(brush, 9f, 9f, 6f, 6f);
                                break;
                        }
                    }
                }
            }
            finally
            {
                g.Restore(state);
            }
        }

        private static void DrawBolt(Graphics g, Pen pen, SolidBrush brush)
        {
            using (var path = new GraphicsPath())
            {
                path.AddPolygon(new[]
                {
                    new PointF(13.5f, 2.5f), new PointF(5f, 13.2f), new PointF(11f, 13.2f),
                    new PointF(10f, 21.5f), new PointF(19f, 10.5f), new PointF(12.8f, 10.5f)
                });
                path.CloseFigure();
                pen.Width = 1.4f;
                pen.LineJoin = LineJoin.Round;
                g.DrawPath(pen, path);
                g.FillPath(brush, path);
            }
        }

        private static void DrawLeaf(Graphics g, Pen pen, SolidBrush brush)
        {
            using (var path = new GraphicsPath())
            {
                path.AddBezier(new PointF(5f, 19f), new PointF(4f, 9f), new PointF(10f, 4f), new PointF(20f, 4f));
                path.AddBezier(new PointF(20f, 4f), new PointF(20f, 14f), new PointF(15f, 20f), new PointF(5f, 19f));
                path.CloseFigure();
                using (var soft = new SolidBrush(Color.FromArgb(40, brush.Color))) g.FillPath(soft, path);
                g.DrawPath(pen, path);
                g.DrawLine(pen, 5.5f, 18.5f, 15.5f, 8.5f);
            }
        }

        private static void DrawShield(Graphics g, Pen pen, SolidBrush brush)
        {
            using (var path = new GraphicsPath())
            {
                path.AddLines(new[]
                {
                    new PointF(12f, 2.8f), new PointF(20f, 6f), new PointF(20f, 12f),
                    new PointF(18.5f, 17f), new PointF(12f, 21.2f), new PointF(5.5f, 17f), new PointF(4f, 12f), new PointF(4f, 6f)
                });
                path.CloseFigure();
                g.DrawPath(pen, path);
                g.DrawLines(pen, new[] { new PointF(8.5f, 12f), new PointF(11f, 14.5f), new PointF(15.5f, 9.5f) });
            }
        }

        private static void DrawPlug(Graphics g, Pen pen, SolidBrush brush)
        {
            g.DrawLine(pen, 9f, 3f, 9f, 8f);
            g.DrawLine(pen, 15f, 3f, 15f, 8f);
            using (var path = RoundedRectPath(new RectangleF(6f, 8f, 12f, 8f), 2.5f))
            {
                g.DrawPath(pen, path);
            }
            using (var path = new GraphicsPath())
            {
                path.AddBezier(new PointF(12f, 16f), new PointF(12f, 20f), new PointF(18f, 21f), new PointF(19f, 18f));
                g.DrawPath(pen, path);
            }
        }

        private static void DrawSun(Graphics g, Pen pen, SolidBrush brush)
        {
            g.DrawEllipse(pen, 7.5f, 7.5f, 9f, 9f);
            for (var i = 0; i < 8; i++)
            {
                var angle = i * System.Math.PI / 4d;
                var cos = (float)System.Math.Cos(angle);
                var sin = (float)System.Math.Sin(angle);
                g.DrawLine(pen, 12f + 6.5f * cos, 12f + 6.5f * sin, 12f + 9.3f * cos, 12f + 9.3f * sin);
            }
        }

        private static void DrawMoon(Graphics g, Pen pen, SolidBrush brush)
        {
            using (var path = new GraphicsPath())
            {
                path.FillMode = FillMode.Alternate;
                path.AddEllipse(new RectangleF(3.5f, 3f, 17.5f, 17.5f));
                path.AddEllipse(new RectangleF(9f, -0.5f, 17.5f, 17.5f));
                g.FillPath(brush, path);
            }
        }

        private static void DrawDoc(Graphics g, Pen pen, SolidBrush brush)
        {
            using (var path = new GraphicsPath())
            {
                path.AddLines(new[]
                {
                    new PointF(6f, 3.5f), new PointF(14.5f, 3.5f), new PointF(19f, 8f),
                    new PointF(19f, 20.5f), new PointF(6f, 20.5f)
                });
                path.CloseFigure();
                g.DrawPath(pen, path);
            }
            g.DrawLines(pen, new[] { new PointF(14.5f, 3.8f), new PointF(14.5f, 8f), new PointF(18.5f, 8f) });
            g.DrawLine(pen, 9f, 12.5f, 16f, 12.5f);
            g.DrawLine(pen, 9f, 16f, 14f, 16f);
        }

        private static void DrawFolder(Graphics g, Pen pen, SolidBrush brush)
        {
            using (var path = new GraphicsPath())
            {
                path.AddLines(new[]
                {
                    new PointF(3f, 6.5f), new PointF(3f, 5f), new PointF(9.5f, 5f), new PointF(11.5f, 7.5f),
                    new PointF(20.5f, 7.5f), new PointF(20.5f, 18.5f), new PointF(3.5f, 18.5f), new PointF(3f, 18f)
                });
                path.CloseFigure();
                g.DrawPath(pen, path);
            }
        }

        private static void DrawRefresh(Graphics g, Pen pen)
        {
            using (var path = new GraphicsPath())
            {
                path.AddArc(4f, 4f, 16f, 16f, -35f, 275f);
                g.DrawPath(pen, path);
            }
            g.DrawLines(pen, new[] { new PointF(15.5f, 3.8f), new PointF(19.5f, 4.5f), new PointF(19f, 8.5f) });
        }

        private static void DrawPlane(Graphics g, Pen pen, SolidBrush brush)
        {
            using (var path = new GraphicsPath())
            {
                path.AddPolygon(new[] { new PointF(3f, 11f), new PointF(21f, 3.5f), new PointF(15f, 20.5f), new PointF(10.8f, 14f) });
                path.CloseFigure();
                g.DrawPath(pen, path);
            }
            g.DrawLine(pen, 10.8f, 14f, 21f, 3.5f);
        }

        internal static GraphicsPath RoundedRectPath(RectangleF rect, float radius)
        {
            var path = new GraphicsPath();
            var d = radius * 2f;
            if (d > rect.Width) d = rect.Width;
            if (d > rect.Height) d = rect.Height;
            if (d <= 0.2f)
            {
                path.AddRectangle(rect);
                path.CloseFigure();
                return path;
            }
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
