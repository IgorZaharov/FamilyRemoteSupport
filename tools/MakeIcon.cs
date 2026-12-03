// Build-time tool: draws the app icon (white heart on a blue square) and writes a multi-size .ico.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

static class MakeIcon
{
    static byte[] Draw(int size)
    {
        using (var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb))
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            float s = size;
            float r = s * 0.22f;
            using (var path = new GraphicsPath())
            {
                path.AddArc(0, 0, r * 2, r * 2, 180, 90);
                path.AddArc(s - 2 * r - 1, 0, r * 2, r * 2, 270, 90);
                path.AddArc(s - 2 * r - 1, s - 2 * r - 1, r * 2, r * 2, 0, 90);
                path.AddArc(0, s - 2 * r - 1, r * 2, r * 2, 90, 90);
                path.CloseFigure();
                using (var b = new SolidBrush(Color.FromArgb(37, 99, 235))) g.FillPath(b, path);
            }
            using (var heart = new GraphicsPath())
            {
                // Two circles and a point form the heart.
                float cr = s * 0.17f;
                heart.AddEllipse(s * 0.35f - cr, s * 0.40f - cr, 2 * cr, 2 * cr);
                heart.AddEllipse(s * 0.65f - cr, s * 0.40f - cr, 2 * cr, 2 * cr);
                heart.AddPolygon(new[]
                {
                    new PointF(s * 0.195f, s * 0.47f), new PointF(s * 0.5f, s * 0.80f),
                    new PointF(s * 0.805f, s * 0.47f), new PointF(s * 0.5f, s * 0.38f),
                });
                heart.FillMode = FillMode.Winding;
                g.FillPath(Brushes.White, heart);
            }
            using (var ms = new MemoryStream())
            {
                bmp.Save(ms, ImageFormat.Png);
                return ms.ToArray();
            }
        }
    }

    static void Main(string[] args)
    {
        var sizes = new[] { 16, 24, 32, 48, 64, 256 };
        var images = new List<byte[]>();
        foreach (var size in sizes) images.Add(Draw(size));
        using (var fs = File.Create(args[0]))
        using (var w = new BinaryWriter(fs))
        {
            w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                w.Write((byte)0); w.Write((byte)0);
                w.Write((ushort)1); w.Write((ushort)32);
                w.Write(images[i].Length); w.Write(offset);
                offset += images[i].Length;
            }
            foreach (var img in images) w.Write(img);
        }
    }
}
