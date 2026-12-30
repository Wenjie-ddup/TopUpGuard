param(
    [string]$OutputIco = "",
    [string]$PreviewPng = ""
)

$ErrorActionPreference = 'Stop'
$scriptDir = Split-Path $PSScriptRoot -Parent
if ([string]::IsNullOrEmpty($OutputIco)) { $OutputIco = Join-Path $scriptDir 'src\TopUpGuard\Assets\AppIcon.ico' }
if ([string]::IsNullOrEmpty($PreviewPng)) { $PreviewPng = Join-Path $scriptDir 'artifacts\icon-preview.png' }

Add-Type -AssemblyName System.Drawing

Add-Type -ReferencedAssemblies System.Drawing.dll -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

public static class IconMaker
{
    private static GraphicsPath RoundRect(RectangleF r, float radius)
    {
        GraphicsPath path = new GraphicsPath();
        float d = radius * 2f;
        if (d > r.Width) d = r.Width;
        if (d > r.Height) d = r.Height;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static Bitmap RenderMaster(int size)
    {
        Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.Clear(Color.Transparent);

            float scale = size / 1024f;
            g.ScaleTransform(scale, scale);

            RectangleF tile = new RectangleF(48, 48, 928, 928);
            using (GraphicsPath bodyPath = RoundRect(tile, 214f))
            {
                using (LinearGradientBrush bg = new LinearGradientBrush(tile, Color.FromArgb(255, 18, 66, 58), Color.FromArgb(255, 11, 19, 33), LinearGradientMode.ForwardDiagonal))
                {
                    g.FillPath(bg, bodyPath);
                }
                using (LinearGradientBrush sheen = new LinearGradientBrush(tile, Color.FromArgb(54, 52, 211, 153), Color.FromArgb(0, 52, 211, 153), LinearGradientMode.Vertical))
                {
                    g.FillPath(sheen, bodyPath);
                }
                using (Pen borderPen = new Pen(Color.FromArgb(82, 167, 243, 209), 7f))
                {
                    g.DrawPath(borderPen, bodyPath);
                }
            }

            RectangleF ringBounds = new RectangleF(168, 168, 688, 688);
            using (Pen glow1 = new Pen(Color.FromArgb(16, 52, 211, 153), 168f))
            using (Pen glow2 = new Pen(Color.FromArgb(26, 52, 211, 153), 122f))
            {
                glow1.StartCap = glow1.EndCap = LineCap.Round;
                glow2.StartCap = glow2.EndCap = LineCap.Round;
                g.DrawArc(glow1, ringBounds, -90f, 282f);
                g.DrawArc(glow2, ringBounds, -90f, 282f);
            }
            using (Pen trackPen = new Pen(Color.FromArgb(46, 148, 233, 205), 44f))
            {
                trackPen.StartCap = trackPen.EndCap = LineCap.Round;
                g.DrawArc(trackPen, ringBounds, 0f, 359.9f);
            }
            using (LinearGradientBrush arcBrush = new LinearGradientBrush(ringBounds, Color.FromArgb(255, 52, 211, 153), Color.FromArgb(255, 56, 189, 248), LinearGradientMode.ForwardDiagonal))
            using (Pen arcPen = new Pen(arcBrush, 76f))
            {
                arcPen.StartCap = arcPen.EndCap = LineCap.Round;
                g.DrawArc(arcPen, ringBounds, -90f, 282f);
            }

            PointF[] boltPts = new PointF[]
            {
                new PointF(568f, 232f),
                new PointF(346f, 546f),
                new PointF(490f, 546f),
                new PointF(444f, 786f),
                new PointF(682f, 458f),
                new PointF(534f, 458f)
            };
            using (GraphicsPath shadowPath = new GraphicsPath())
            {
                PointF[] shifted = new PointF[boltPts.Length];
                for (int i = 0; i < boltPts.Length; i++) shifted[i] = new PointF(boltPts[i].X, boltPts[i].Y + 12f);
                shadowPath.AddPolygon(shifted);
                shadowPath.CloseFigure();
                using (SolidBrush shadowBrush = new SolidBrush(Color.FromArgb(80, 0, 0, 0))) g.FillPath(shadowBrush, shadowPath);
            }

            using (GraphicsPath boltPath = new GraphicsPath())
            {
                boltPath.AddPolygon(boltPts);
                boltPath.CloseFigure();
                using (LinearGradientBrush boltBrush = new LinearGradientBrush(new RectangleF(330, 225, 370, 570), Color.White, Color.FromArgb(255, 209, 250, 229), LinearGradientMode.Vertical))
                using (Pen boltPen = new Pen(boltBrush, 10f))
                {
                    boltPen.LineJoin = LineJoin.Round;
                    g.DrawPath(boltPen, boltPath);
                    g.FillPath(boltBrush, boltPath);
                }
            }
        }
        return bmp;
    }

    private static Bitmap ResizeHighQuality(Bitmap source, int targetSize)
    {
        Bitmap dst = new Bitmap(targetSize, targetSize, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(dst))
        {
            g.Clear(Color.Transparent);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.DrawImage(source, new Rectangle(0, 0, targetSize, targetSize));
        }
        return dst;
    }

    private static void WriteU16(byte[] b, int o, ushort v)
    {
        b[o] = (byte)(v & 0xFF);
        b[o + 1] = (byte)((v >> 8) & 0xFF);
    }

    private static void WriteU32(byte[] b, int o, uint v)
    {
        b[o] = (byte)(v & 0xFF);
        b[o + 1] = (byte)((v >> 8) & 0xFF);
        b[o + 2] = (byte)((v >> 16) & 0xFF);
        b[o + 3] = (byte)((v >> 24) & 0xFF);
    }

    private static byte[] EncodeDibFrame(Bitmap bmp)
    {
        int w = bmp.Width, h = bmp.Height;
        BitmapData data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        byte[] raw = new byte[w * h * 4];
        try { System.Runtime.InteropServices.Marshal.Copy(data.Scan0, raw, 0, raw.Length); }
        finally { bmp.UnlockBits(data); }

        int xorSize = w * h * 4;
        int maskStride = ((w + 31) / 32) * 4;
        int andSize = maskStride * h;
        int headerSize = 40;
        byte[] frame = new byte[headerSize + xorSize + andSize];

        WriteU32(frame, 0, 40);
        WriteU32(frame, 4, (uint)w);
        WriteU32(frame, 8, (uint)(h * 2));
        WriteU16(frame, 12, 1);
        WriteU16(frame, 14, 32);
        WriteU32(frame, 16, 0);
        WriteU32(frame, 20, (uint)xorSize);

        int srcRowBytes = w * 4;
        for (int y = 0; y < h; y++)
        {
            int srcStart = y * srcRowBytes;
            int dstStart = headerSize + (h - 1 - y) * srcRowBytes;
            for (int x = 0; x < srcRowBytes; x += 4)
            {
                int o = dstStart + x;
                frame[o] = raw[srcStart + x];
                frame[o + 1] = raw[srcStart + x + 1];
                frame[o + 2] = raw[srcStart + x + 2];
                frame[o + 3] = raw[srcStart + x + 3];
            }
        }
        return frame;
    }

    public static void WriteIco(Bitmap master, string path, int[] sizes)
    {
        string dir = Path.GetDirectoryName(Path.GetFullPath(path));
        Directory.CreateDirectory(dir);
        List<byte[]> frames = new List<byte[]>();
        foreach (int s in sizes)
        {
            using (Bitmap resized = ResizeHighQuality(master, s))
            {
                frames.Add(EncodeDibFrame(resized));
            }
        }

        using (FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write))
        using (BinaryWriter bw = new BinaryWriter(fs))
        {
            bw.Write((ushort)0);
            bw.Write((ushort)1);
            bw.Write((ushort)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                int s = sizes[i];
                bw.Write((byte)(s >= 256 ? 0 : s));
                bw.Write((byte)(s >= 256 ? 0 : s));
                bw.Write((byte)0);
                bw.Write((byte)0);
                bw.Write((ushort)1);
                bw.Write((ushort)32);
                bw.Write((uint)frames[i].Length);
                bw.Write((uint)offset);
                offset += frames[i].Length;
            }
            foreach (byte[] f in frames) bw.Write(f);
        }
    }
}
'@

$master = [IconMaker]::RenderMaster(1024)
try {
    $sizes = [int[]]@(16, 20, 24, 32, 48, 64, 128, 256)
    [IconMaker]::WriteIco($master, $OutputIco, $sizes)

    [System.IO.Directory]::CreateDirectory((Split-Path $PreviewPng -Parent))
    $preview = New-Object System.Drawing.Bitmap(256, 256, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($preview)
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $g.Clear([System.Drawing.Color]::FromArgb(255, 40, 44, 54))
    $g.DrawImage($master, 16, 16, 224, 224)
    $g.Dispose()
    $preview.Save($PreviewPng, [System.Drawing.Imaging.ImageFormat]::Png)
    $preview.Dispose()

    foreach ($s in $sizes) {
        $ico = New-Object System.Drawing.Icon($OutputIco, $s, $s)
        $ico.Dispose()
    }
    Write-Output ("ICON_OK size_bytes=" + (Get-Item $OutputIco).Length + " sizes_verified=" + $sizes.Count)
} finally {
    $master.Dispose()
}
