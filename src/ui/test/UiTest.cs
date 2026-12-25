// UiTest.cs : test program of the interface (not part of DeCheLAN.exe).
//   uitest shots <dir>     draw all scenes off-screen
//   uitest icon <file>     write app.ico
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace DeCheLan
{
    static class UiTest
    {
        [STAThread]
        static int Main(string[] args)
        {
            try
            {
                if (args.Length == 2 && args[0] == "shots")
                {
                    UiHost.LogSink = delegate(string line) { };
                    UiHost.RenderScenes(args[1]);
                    Console.WriteLine("OK " + FakeApp.SceneNames.Length + " scenes");
                    return 0;
                }
                if (args.Length == 2 && args[0] == "icon") { WriteIcon(args[1]); Console.WriteLine("OK icon"); return 0; }
                Console.WriteLine("uitest shots <dir> | icon <file>");
                return 2;
            }
            catch (Exception e) { Console.WriteLine("FAIL " + e); return 1; }
        }

        // ------------------------------------------------------------------ the icon: the sun rising behind a stepped temple
        static Bitmap Draw(int n)
        {
            Bitmap b = new Bitmap(n, n, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);
                float u = n / 28f;                                  // the drawing lives on a 24 grid with 2 units of air
                float r = Math.Max(2f, n * 0.19f);
                using (GraphicsPath bg = Rounded(0.5f, 0.5f, n - 1f, n - 1f, r))
                using (LinearGradientBrush night = new LinearGradientBrush(new PointF(0, 0), new PointF(0, n), Color.FromArgb(0x1D, 0x26, 0x45), Color.FromArgb(0x1A, 0x17, 0x13)))
                {
                    g.FillPath(night, bg);
                    if (n >= 32) using (Pen p = new Pen(Color.FromArgb(0x8C, 0x6F, 0x3E), Math.Max(1f, n / 64f))) g.DrawPath(p, bg);
                }
                // sun
                float cx = 14 * u, cy = 12.5f * u, sr = 6.2f * u;
                using (SolidBrush sun = new SolidBrush(Color.FromArgb(0xE8, 0x93, 0x5A))) g.FillEllipse(sun, cx - sr, cy - sr, sr * 2, sr * 2);
                // temple: three steps, snapped to whole pixels so that small sizes stay sharp
                g.SmoothingMode = SmoothingMode.None;
                g.PixelOffsetMode = PixelOffsetMode.None;
                using (SolidBrush bronze = new SolidBrush(Color.FromArgb(0xD0, 0xAA, 0x63)))
                {
                    int bottom = (int)Math.Round(24 * u), step = Math.Max(2, (int)Math.Round(3.4f * u));
                    int half = (int)Math.Round(10.5f * u), shrink = Math.Max(1, (int)Math.Round(3.2f * u)), mid = n / 2;
                    for (int i = 0; i < 3; i++)
                    {
                        int w = half - i * shrink;
                        g.FillRectangle(bronze, mid - w, bottom - (i + 1) * step, w * 2, step);
                    }
                }
            }
            return b;
        }

        static GraphicsPath Rounded(float x, float y, float w, float h, float r)
        {
            GraphicsPath p = new GraphicsPath();
            float d = r * 2;
            p.AddArc(x, y, d, d, 180, 90); p.AddArc(x + w - d, y, d, d, 270, 90);
            p.AddArc(x + w - d, y + h - d, d, d, 0, 90); p.AddArc(x, y + h - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        static void WriteIcon(string file)
        {
            int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
            List<byte[]> images = new List<byte[]>();
            foreach (int n in sizes)
            {
                using (Bitmap b = Draw(n))
                {
                    if (n == 256) { using (MemoryStream ms = new MemoryStream()) { b.Save(ms, ImageFormat.Png); images.Add(ms.ToArray()); } }
                    else images.Add(Dib(b));
                }
            }
            using (FileStream f = File.Create(file))
            using (BinaryWriter w = new BinaryWriter(f))
            {
                w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    w.Write((byte)(sizes[i] == 256 ? 0 : sizes[i])); w.Write((byte)(sizes[i] == 256 ? 0 : sizes[i]));
                    w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32);
                    w.Write(images[i].Length); w.Write(offset);
                    offset += images[i].Length;
                }
                foreach (byte[] img in images) w.Write(img);
            }
            using (Bitmap big = Draw(256)) big.Save(Path.ChangeExtension(file, ".png"), ImageFormat.Png);
        }

        /// <summary>32-bit picture as icons store it: header with doubled height, rows bottom-up, then the 1-bit mask.</summary>
        static byte[] Dib(Bitmap b)
        {
            int n = b.Width;
            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter w = new BinaryWriter(ms))
            {
                w.Write(40); w.Write(n); w.Write(n * 2); w.Write((short)1); w.Write((short)32); w.Write(0);
                w.Write(0); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
                for (int y = n - 1; y >= 0; y--)
                    for (int x = 0; x < n; x++) w.Write(b.GetPixel(x, y).ToArgb());
                int maskRow = ((n + 31) / 32) * 4;
                for (int y = n - 1; y >= 0; y--)
                {
                    byte[] row = new byte[maskRow];
                    for (int x = 0; x < n; x++) if (b.GetPixel(x, y).A == 0) row[x / 8] |= (byte)(0x80 >> (x % 8));
                    w.Write(row);
                }
                w.Flush();
                return ms.ToArray();
            }
        }
    }
}
