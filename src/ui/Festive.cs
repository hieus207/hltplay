// Festive.cs : the look of the window around Christmas and New Year (1 December to 6 January): colours of a pine forest at night, falling snow behind the pages,
// a string of lights below the title bar. Also the sticker of the man who calls everybody, which is there all year.
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace DeCheLan
{
    internal static class Festive
    {
        /// <summary>Decided before a window is built (UiHost); the theme is read in these colours.</summary>
        public static bool On;
        public static bool Season(DateTime d) { return d.Month == 12 || (d.Month == 1 && d.Day <= 6); }
        public static string Greeting(DateTime d) { return d.Month == 12 && d.Day <= 26 ? "Giáng sinh an lành" : "Chúc mừng năm mới " + (d.Month == 12 ? d.Year + 1 : d.Year); }

        static readonly string[] Colours =
        {
            "12100D", "0B1613", "1A1713", "10201B", "24201A", "182C25", "2F2A22", "213A31", "100E0B", "091310", "3A332A", "2B463B", "5A4D3D", "4A6F5F", "EFE6D2", "F4EFE2", "C2B59C", "BFCDBF", "9A8E79", "8FA598",
            "E8935A", "FF8B76", "E08A4E", "E0604E", "B5552A", "B32B2B", "C7643A", "CB3B37", "2C1B12", "301719", "7A4226", "8A302E", "D9794B", "E2665A", "3A2014", "4A191B", "24170F", "26201C", "4A4135", "3B5A4D", "6A5C49", "54796A"
        };
        /// <summary>The theme file with the colours of the season.</summary>
        public static string Paint(string xaml)
        {
            if (!On) return xaml;
            Dictionary<string, string> to = new Dictionary<string, string>(); for (int i = 0; i < Colours.Length; i += 2) to[Colours[i]] = Colours[i + 1];
            return Regex.Replace(xaml, "#(FF)?([0-9A-F]{6})(?![0-9A-Fa-f])", delegate(Match m) { string c; return to.TryGetValue(m.Groups[2].Value, out c) ? "#" + m.Groups[1].Value + c : m.Value; });
        }

        static Brush Fixed(byte a, byte r, byte g, byte b) { SolidColorBrush x = new SolidColorBrush(Color.FromArgb(a, r, g, b)); x.Freeze(); return x; }

        /// <summary>Snow and the forest behind the pages. Drawn from the clock alone, so it can stand still at any time.</summary>
        internal sealed class Sky : FrameworkElement
        {
            const int Flakes = 60;
            readonly double[] _x = new double[Flakes], _y = new double[Flakes], _v = new double[Flakes], _r = new double[Flakes], _p = new double[Flakes]; readonly Brush[] _b = new Brush[Flakes];
            readonly Brush _far = Fixed(255, 0x15, 0x2B, 0x23), _near = Fixed(255, 0x1A, 0x36, 0x2B), _snow = Fixed(70, 0xE8, 0xF3, 0xF0);
            public double Seconds = 7, Foot;                 // Foot = height of the bar at the bottom of this page

            public Sky()
            {
                IsHitTestVisible = false; ClipToBounds = true; Random r = new Random(12);
                for (int i = 0; i < Flakes; i++)
                {
                    double near = r.NextDouble(); _x[i] = r.NextDouble(); _y[i] = r.NextDouble(); _p[i] = r.NextDouble() * 6.3;
                    _r[i] = 0.9 + near * 1.9; _v[i] = 14 + near * 26; _b[i] = Fixed((byte)(60 + near * 120), 0xF2, 0xF8, 0xFF);
                }
            }

            DrawingGroup _forest; Size _for;             // drawn once per size of the window
            protected override void OnRender(DrawingContext g)
            {
                double w = ActualWidth, h = ActualHeight - Foot; if (w < 50 || h < 50) return;
                if (_forest == null || _for != new Size(w, h))
                {
                    _forest = new DrawingGroup(); _for = new Size(w, h);
                    using (DrawingContext f = _forest.Open()) { Trees(f, w, h, 5, 40, 74, 44, _far); Trees(f, w, h, 9, 26, 52, 58, _near); }
                    _forest.Freeze();
                }
                g.DrawDrawing(_forest);
                for (int i = 0; i < Flakes; i++)
                {
                    double y = (_y[i] * (h + 12) + _v[i] * Seconds) % (h + 12) - 6, x = _x[i] * w + Math.Sin(Seconds * 0.7 + _p[i]) * 9;
                    g.DrawEllipse(_b[i], null, new Point(x, y), _r[i], _r[i]);
                }
            }

            void Trees(DrawingContext g, double w, double h, int seed, double low, double high, double step, Brush b)
            {
                Random r = new Random(seed); StreamGeometry s = new StreamGeometry(), top = new StreamGeometry();
                using (StreamGeometryContext c = s.Open()) using (StreamGeometryContext t = top.Open())
                    for (double x = -10; x < w + 30; x += step * (0.55 + r.NextDouble() * 0.7))
                    {
                        double z = low + r.NextDouble() * (high - low), half = z * 0.32, y = h - z;
                        c.BeginFigure(new Point(x, y), true, true);
                        for (int k = 1; k <= 3; k++) { double q = half * (0.42 + 0.29 * (k - 1)); c.LineTo(new Point(x + q, y + z * k / 3), false, false); if (k < 3) c.LineTo(new Point(x + q * 0.5, y + z * k / 3), false, false); }
                        for (int k = 3; k >= 1; k--) { double q = half * (0.42 + 0.29 * (k - 1)); c.LineTo(new Point(x - q, y + z * k / 3), false, false); if (k > 1) c.LineTo(new Point(x - q / 1.0 * 0.45, y + z * (k - 1) / 3), false, false); }
                        t.BeginFigure(new Point(x, y), true, true); t.LineTo(new Point(x + half * 0.2, y + z * 0.17), false, false); t.LineTo(new Point(x, y + z * 0.13), false, false); t.LineTo(new Point(x - half * 0.2, y + z * 0.17), false, false);
                    }
                s.Freeze(); top.Freeze(); g.DrawGeometry(b, null, s); g.DrawGeometry(_snow, null, top);
            }
        }

        /// <summary>The string of lights below the title bar; every second time another half of them is bright.</summary>
        internal sealed class Lights : FrameworkElement
        {
            static readonly Color[] Bulbs = { Color.FromRgb(0xF0, 0x4A, 0x3E), Color.FromRgb(0xFF, 0xD0, 0x5A), Color.FromRgb(0x5F, 0xC9, 0x72), Color.FromRgb(0x5B, 0xA8, 0xFF) };
            readonly Brush[] _bright = new Brush[4], _dim = new Brush[4], _glow = new Brush[4]; readonly Pen _wire; readonly Brush _cap = Fixed(255, 0x3E, 0x5A, 0x4E);
            public int Beat;
            public Lights()
            {
                IsHitTestVisible = false; _wire = new Pen(Fixed(255, 0x3E, 0x5A, 0x4E), 1.4); _wire.Freeze();
                for (int i = 0; i < 4; i++)
                {
                    Color c = Bulbs[i]; _bright[i] = Fixed(255, c.R, c.G, c.B); _dim[i] = Fixed(255, (byte)(c.R * 0.5), (byte)(c.G * 0.5), (byte)(c.B * 0.5));
                    RadialGradientBrush q = new RadialGradientBrush(Color.FromArgb(110, c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B)); q.Freeze(); _glow[i] = q;
                }
            }
            protected override void OnRender(DrawingContext g)
            {
                const double Span = 132, Sag = 7; double w = ActualWidth; int n = 0;
                for (double x = 0; x < w; x += Span)
                {
                    StreamGeometry s = new StreamGeometry(); using (StreamGeometryContext c = s.Open()) { c.BeginFigure(new Point(x, 0), false, false); c.QuadraticBezierTo(new Point(x + Span / 2, Sag * 2), new Point(x + Span, 0), true, false); }
                    s.Freeze(); g.DrawGeometry(null, _wire, s);
                    for (int k = 0; k < 4; k++, n++)
                    {
                        double t = (k + 0.5) / 4, bx = x + Span * t, by = Sag * 4 * t * (1 - t) + 1; bool on = (n + Beat) % 2 == 0;
                        if (on) g.DrawEllipse(_glow[n % 4], null, new Point(bx, by + 6), 13, 13);
                        g.DrawRectangle(_cap, null, new Rect(bx - 1.8, by - 1, 3.6, 3)); g.DrawEllipse(on ? _bright[n % 4] : _dim[n % 4], null, new Point(bx, by + 5.6), 2.9, 4.2);
                    }
                }
            }
        }

        /// <summary>Santa's hat for the sun of the logo (22 x 22).</summary>
        public static UIElement Hat()
        {
            Canvas c = new Canvas { IsHitTestVisible = false, RenderTransform = new TranslateTransform(1.5, -5.5) };
            c.Children.Add(new Path { Data = Geometry.Parse("M3,10.5 C4,5 8,1.5 12.5,2 C16.5,2.4 19,5 20,8.6 C18,7.4 16.8,7.2 15.8,7.4 C16.4,8.4 16.8,9.4 17,10.5 Z"), Fill = Fixed(255, 0xDB, 0x38, 0x32) });
            c.Children.Add(new Path { Data = Geometry.Parse("M3,9.6 H17 A1.6,1.6 0 0 1 17,12.8 H3 A1.6,1.6 0 0 1 3,9.6 Z M20.3,7.6 A2,2 0 1 1 20.29,7.6 Z"), Fill = Fixed(255, 0xF6, 0xF8, 0xF6) });
            return c;
        }

        // ------------------------------------------------------------------ the man who calls
        static readonly Dictionary<string, BitmapSource> _pictures = new Dictionary<string, BitmapSource>();
        static BitmapSource Picture(string file)
        {
            BitmapSource b; if (_pictures.TryGetValue(file, out b)) return b;
            using (System.IO.Stream s = Ui.OpenResource(file)) b = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            b.Freeze(); _pictures[file] = b; return b;
        }

        /// <summary>One of the ready stickers with its own words, st-NAME.png.</summary>
        public static Image Sticker(string name, double height)
        {
            Image i = new Image { Source = Picture("st-" + name + ".png"), Height = height, Stretch = Stretch.Uniform, IsHitTestVisible = false }; RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality); return i;
        }

        /// <summary>The sticker with what he shouts beside it. Its lower edge is cut straight: something has to stand in front of it.</summary>
        public static FrameworkElement Caller(string shout, double height)
        {
            BitmapSource m = Picture("sticker.png"); double w = height * m.PixelWidth / m.PixelHeight; StackPanel s = new StackPanel { Orientation = Orientation.Horizontal, IsHitTestVisible = false };
            Image i = new Image { Source = m, Height = height, Width = w, Stretch = Stretch.Uniform }; RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality); s.Children.Add(i);
            TextBlock t = new TextBlock { Text = Lang.T(shout), FontFamily = new FontFamily("Segoe UI Black, Arial Black, Segoe UI"), FontWeight = FontWeights.Black, FontSize = height * 0.135, Foreground = Fixed(255, 0x16, 0x12, 0x0C), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = height * 0.8, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(height * 0.2, height * 0.13, height * 0.2, height * 0.15) };
            // the narrowest width that needs no third line
            for (double k = 0.6; k < 1.6; k += 0.05) { t.MaxWidth = height * k; t.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); if (t.DesiredSize.Height - t.Margin.Top - t.Margin.Bottom < t.FontSize * 3.2) break; }
            Grid b = new Grid { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(-height * 0.1, 0, 0, 0), RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new RotateTransform(-5) };
            b.Children.Add(new Path { Data = Burst(), Stretch = Stretch.Fill, Fill = Fixed(255, 0xFF, 0xE2, 0x1F), Stroke = Fixed(255, 0x16, 0x12, 0x0C), StrokeThickness = 2.5, StrokeLineJoin = PenLineJoin.Round });
            b.Children.Add(t); s.Children.Add(b); return s;
        }

        static Geometry Burst()
        {
            StreamGeometry g = new StreamGeometry(); const int N = 15;
            using (StreamGeometryContext c = g.Open())
                for (int i = 0; i < 2 * N; i++)
                {
                    double a = Math.PI * i / N + 0.1, r = i % 2 == 0 ? 1 : 0.8; if (i % 4 == 0) r = 0.93; Point p = new Point(100 + 100 * r * Math.Cos(a), 50 + 50 * r * Math.Sin(a));
                    if (i == 0) c.BeginFigure(p, true, true); else c.LineTo(p, true, false);
                }
            g.Freeze(); return g;
        }
    }
}
