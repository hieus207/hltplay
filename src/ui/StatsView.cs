// StatsView.cs : the sheet "Thống kê trận": a table per player and the timeline (share of the whole population, like the game's own).
// The sheet can be copied or saved as a picture.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace DeCheLan
{
    internal static class StatsView
    {
        public static int PictureSample = -1;           // pictures of the scenes: as if the mouse stood there
        const double W = 904, ChartH = 170;

        // ------------------------------------------------------------------ order: team by team, the winners first, then by player number
        static List<PlayerStats> Ordered(MatchStats m)
        {
            Dictionary<int, int> key = new Dictionary<int, int>();          // player number -> place of his team
            foreach (PlayerStats p in m.Players)
            {
                int k = 1000 + p.Number;
                foreach (PlayerStats q in m.Players)
                    if (q == p || (p.Team > 0 && q.Team == p.Team)) k = Math.Min(k, (q.Result == 1 ? 0 : 1000) + (p.Team > 0 ? p.Team : 10 + p.Number));
                key[p.Number] = k;
            }
            List<PlayerStats> l = new List<PlayerStats>(m.Players);
            l.Sort(delegate(PlayerStats a, PlayerStats b) { return key[a.Number] != key[b.Number] ? key[a.Number] - key[b.Number] : a.Number - b.Number; });
            return l;
        }

        /// <summary>One entry per team, in the order of the table; empty when nobody plays with somebody else.</summary>
        sealed class Team { public string Name; public int First, Count, Share, Result; }

        static List<Team> TeamsOf(List<PlayerStats> ps, int[] share)
        {
            List<Team> l = new List<Team>(); bool any = false;
            for (int i = 0; i < ps.Count; i++)
            {
                Team t = l.Count == 0 ? null : l[l.Count - 1];
                if (t == null || ps[i].Team == 0 || ps[t.First].Team != ps[i].Team)
                { t = new Team { First = i, Name = ps[i].Team > 0 ? Lang.T("Đội " + ps[i].Team) : ps[i].Name }; l.Add(t); }
                else any = true;
                t.Count++; t.Share += share[i];
                if (ps[i].Result == 1) t.Result = 1; else if (t.Count == 1) t.Result = ps[i].Result; else if (ps[i].Result == 0 && t.Result == 2) t.Result = 0;
            }
            if (!any) l.Clear();
            return l;
        }

        delegate int? Value(PlayerStats p);

        sealed class Col
        {
            public string Title, Tip; public Value Of; public bool Time, Low, Sum, Percent;      // Low = the smallest value is the best
            public Col(string title, string tip, Value of) { Title = title; Tip = tip; Of = of; }
        }

        static Col[] Columns()
        {
            return new Col[]
            {
                new Col("Kill", "Số quân đã giết", delegate(PlayerStats p) { return p.Kills; }) { Sum = true },
                new Col("Mất", "Số quân và dân đã mất", delegate(PlayerStats p) { return p.Losses; }) { Low = true, Sum = true },
                new Col("Phá nhà", "Số nhà đã phá", delegate(PlayerStats p) { return p.Razings; }) { Sum = true },
                new Col("Dân", "Số dân nhiều nhất cùng lúc", delegate(PlayerStats p) { return p.VillagersHigh; }),
                new Col("Dân số", "Dân và quân nhiều nhất cùng lúc", delegate(PlayerStats p) { return p.PopulationHigh; }),
                new Col("Timeline", "Phần timeline lúc hết trận: dân số của người đó so với tổng dân số", null) { Sum = true, Percent = true },
                new Col("Kích 2", "Lúc bấm lên Đời 2", delegate(PlayerStats p) { return StatsRules.ClickMs(p, 2); }) { Time = true, Low = true },
                new Col("Kích 3", "Lúc bấm lên Đời 3", delegate(PlayerStats p) { return StatsRules.ClickMs(p, 3); }) { Time = true, Low = true },
                new Col("Kích 4", "Lúc bấm lên Đời 4", delegate(PlayerStats p) { return StatsRules.ClickMs(p, 4); }) { Time = true, Low = true },
                new Col("C.nghệ", "Số công nghệ đã nghiên cứu", delegate(PlayerStats p) { return p.Techs; }),
                new Col("Vàng", "Vàng đã khai thác", delegate(PlayerStats p) { return p.Gold; }) { Sum = true },
                new Col("Điểm", "Tổng điểm game chấm", delegate(PlayerStats p) { return p.Score; }) { Sum = true },
            };
        }

        public static FrameworkElement Sheet(MatchStats m, DateTime nowLocal, bool live)
        {
            List<PlayerStats> ps = Ordered(m); int[] share = StatsRules.Shares(ps, -1); List<Team> teams = TeamsOf(ps, share);
            StackPanel root = new StackPanel { Width = W };
            Border sheet = new Border { Background = Ui.B("Bg1"), Padding = new Thickness(22, 14, 22, 12), Child = root };

            DockPanel head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            TextBlock clock = new TextBlock { Text = Ui.Clock(m.TimeMs), Style = Ui.S("Clock"), FontSize = 30, VerticalAlignment = VerticalAlignment.Bottom };
            DockPanel.SetDock(clock, Dock.Right); head.Children.Add(clock);
            TextBlock len = new TextBlock { Text = Lang.T("Thời gian trận"), Style = Ui.S("Muted"), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 10, 6) };
            DockPanel.SetDock(len, Dock.Right); head.Children.Add(len);
            StackPanel title = new StackPanel();
            title.Children.Add(new TextBlock { Text = Lang.T("Thống kê trận"), Style = Ui.S("H1"), FontSize = 23 });
            title.Children.Add(new TextBlock { Text = Lang.T(ps.Count + " người chơi  ·  " + Ui.When(m.TakenUtc, nowLocal)), Style = Ui.S("Small"), Margin = new Thickness(0, 1, 0, 0) });
            head.Children.Add(title);
            root.Children.Add(head);

            root.Children.Add(Table(ps, share, teams));
            root.Children.Add(new TextBlock { Text = Lang.T("Kích = lúc bấm nâng đời.  Dân, Dân số = nhiều nhất cùng lúc.  Số vàng đậm = tốt nhất cột."), Style = Ui.S("Muted"), Margin = new Thickness(0, 8, 0, 0) });

            if (ps[0].History != null && StatsRules.Samples(ps) > 1)
            {
                StackPanel cap = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 7) };
                cap.Children.Add(new TextBlock { Text = "Timeline", Style = Ui.S("H3"), Foreground = Ui.B("Ink"), VerticalAlignment = VerticalAlignment.Bottom });
                cap.Children.Add(new TextBlock { Text = Lang.T("Phần dân số của mỗi người, % là lúc hết trận. Chấm 2, 3, 4 = lúc lên xong đời đó." + (live ? " Rê chuột để xem từng phút." : "")), Style = Ui.S("Muted"), Margin = new Thickness(10, 0, 0, 1), VerticalAlignment = VerticalAlignment.Bottom });
                root.Children.Add(cap);
                if (teams.Count > 0) root.Children.Add(TeamBar(teams));
                root.Children.Add(Timeline(ps, share, teams, m.TimeMs, live));
            }
            return sheet;
        }

        // ------------------------------------------------------------------ table
        static UIElement Table(List<PlayerStats> ps, int[] share, List<Team> teams)
        {
            Col[] cols = Columns();
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            foreach (Col c in cols) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(c.Time ? 60 : c.Percent ? 66 : 56) });
            int[] row = new int[ps.Count]; int rows = 1, team = 0;
            for (int r = 0; r < ps.Count; r++) { if (team < teams.Count && teams[team].First == r) { team++; rows++; } row[r] = rows++; }
            for (int r = 0; r < rows; r++) g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(r == 0 ? 24 : ps.Count > 4 ? 27 : 32) });

            for (int c = 0; c < cols.Length; c++)
            {
                Put(g, new TextBlock { Text = Lang.T(cols[c].Title), ToolTip = Lang.T(cols[c].Tip), Style = Ui.S("Muted"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) }, 0, c + 1);
                int? best = null; bool differ = false; int? first = null;
                foreach (PlayerStats p in ps)
                {
                    int? v = cols[c].Percent ? share[ps.IndexOf(p)] : cols[c].Of(p);
                    if (v == null) { differ = true; continue; }
                    if (first == null) first = v; else if (first != v) differ = true;
                    if (best == null || (cols[c].Low ? v < best : v > best)) best = v;
                }
                for (int r = 0; r < ps.Count; r++)
                {
                    int? v = cols[c].Percent ? share[r] : cols[c].Of(ps[r]);
                    bool top = differ && v != null && v == best;
                    TextBlock t = new TextBlock { Text = Show(cols[c], v) };
                    t.FontSize = 14; t.Foreground = Ui.B(top ? "Bronze" : v == null || (v == 0 && !cols[c].Time) ? "Ink3" : "Ink");
                    if (top) t.FontWeight = FontWeights.Bold;
                    t.HorizontalAlignment = HorizontalAlignment.Right; t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(0, 0, 8, 0);
                    Put(g, t, row[r], c + 1);
                }
                foreach (Team tm in teams)
                {
                    if (!cols[c].Sum) continue;
                    int sum = 0;
                    for (int r = tm.First; r < tm.First + tm.Count; r++) sum += cols[c].Percent ? share[r] : cols[c].Of(ps[r]) ?? 0;
                    Put(g, new TextBlock { Text = Show(cols[c], sum), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Ui.B("Ink2"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) }, row[tm.First] - 1, c + 1);
                }
            }
            foreach (Team tm in teams)
            {
                Border back = new Border { Background = Ui.B("Bg2"), BorderBrush = Ui.B("Line2"), BorderThickness = new Thickness(0, 1, 0, 0) };
                Grid.SetColumnSpan(back, cols.Length + 1); Panel.SetZIndex(back, -1); Put(g, back, row[tm.First] - 1, 0);
                DockPanel d = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
                if (tm.Result != 0) { TextBlock res = Outcome(tm.Result); DockPanel.SetDock(res, Dock.Right); d.Children.Add(res); }
                d.Children.Add(new TextBlock { Text = tm.Name, FontSize = 13, FontWeight = FontWeights.Bold, Foreground = Ui.B("Ink2"), Margin = new Thickness(6, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
                Put(g, d, row[tm.First] - 1, 0);
            }
            for (int r = 0; r < ps.Count; r++)
            {
                Border line = new Border { BorderBrush = Ui.B("Line"), BorderThickness = new Thickness(0, 1, 0, 0) };
                Grid.SetColumnSpan(line, cols.Length + 1); Put(g, line, row[r], 0);
                DockPanel d = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
                d.Children.Add(new Border { Width = 5, Height = 20, CornerRadius = new CornerRadius(1), Background = Ui.PlayerBrush(ps[r].Color), Margin = new Thickness(0, 0, 9, 0) });
                if (ps[r].Result != 0 && teams.Count == 0)
                {
                    TextBlock res = Outcome(ps[r].Result);
                    DockPanel.SetDock(res, Dock.Right); d.Children.Add(res);
                }
                TextBlock name = new TextBlock { Text = ps[r].Name, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Ui.B("Ink"), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
                if (StatsRules.CivName(ps[r].Civ) != null) name.Inlines.Add(new System.Windows.Documents.Run("  " + StatsRules.CivName(ps[r].Civ)) { FontSize = 12, FontWeight = FontWeights.Normal, Foreground = Ui.B("Ink3") });
                d.Children.Add(name);
                Put(g, d, row[r], 0);
            }
            return g;
        }

        static string Show(Col c, int? v)
        {
            return v == null ? "–" : c.Time ? Ui.Clock(v.Value) : c.Percent ? v.Value + "%" : v.Value.ToString("#,0", CultureInfo.InvariantCulture).Replace(',', Lang.Code == "vi" ? '.' : ',');
        }

        static TextBlock Outcome(int result)
        {
            return new TextBlock { Text = Lang.T(result == 1 ? "Thắng" : "Thua"), FontSize = 12, Foreground = Ui.B(result == 1 ? "Ok" : "Ink3"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 1, 6, 0) };
        }

        static void Put(Grid g, UIElement e, int row, int col) { Grid.SetRow(e, row); Grid.SetColumn(e, col); g.Children.Add(e); }

        // ------------------------------------------------------------------ timeline
        /// <summary>Share of the teams above the timeline, as wide as their percent.</summary>
        static UIElement TeamBar(List<Team> teams)
        {
            Grid g = new Grid { Height = 22, Margin = new Thickness(0, 0, 0, 5) };
            for (int i = 0; i < teams.Count; i++)
            {
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(12, teams[i].Share), GridUnitType.Star) });
                TextBlock t = new TextBlock { Text = teams[i].Name + "  " + teams[i].Share + "%", FontSize = 13, FontWeight = FontWeights.Bold, Foreground = Ui.B("Ink"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
                Border b = new Border { Background = Ui.B("Bg3"), CornerRadius = new CornerRadius(2), Margin = new Thickness(i == 0 ? 0 : 1, 0, i == teams.Count - 1 ? 0 : 1, 0), Child = t };
                Put(g, b, 0, i);
            }
            return g;
        }

        /// <summary>Upper edge of every player's band at a sample, 0..1; entry ps.Count = 1. An empty moment keeps the bands equal.</summary>
        static double[] Edges(List<PlayerStats> ps, int i)
        {
            double[] e = new double[ps.Count + 1]; double sum = 0;
            foreach (PlayerStats p in ps) sum += StatsRules.At(p, i);
            for (int k = 0; k < ps.Count; k++) e[k + 1] = e[k] + (sum > 0 ? StatsRules.At(ps[k], i) / sum : 1.0 / ps.Count);
            return e;
        }

        static UIElement Timeline(List<PlayerStats> ps, int[] share, List<Team> teams, int timeMs, bool live)
        {
            int n = StatsRules.Samples(ps); double span = Math.Max(1, (n - 1) * (double)StatsRules.SampleMs);
            Canvas c = new Canvas { Width = W, Height = ChartH + 22, Background = Brushes.Transparent, ClipToBounds = false };
            double[][] edge = new double[n][];
            for (int i = 0; i < n; i++) edge[i] = Edges(ps, i);

            for (int k = 0; k < ps.Count; k++)
            {
                StreamGeometry geo = new StreamGeometry();
                using (StreamGeometryContext x = geo.Open())
                {
                    x.BeginFigure(new Point(0, edge[0][k] * ChartH), true, true);
                    for (int i = 1; i < n; i++) x.LineTo(new Point(W * i / (n - 1), edge[i][k] * ChartH), false, false);
                    for (int i = n - 1; i >= 0; i--) x.LineTo(new Point(W * i / (n - 1), edge[i][k + 1] * ChartH), false, false);
                }
                geo.Freeze();
                c.Children.Add(new Path { Data = geo, Fill = Ui.PlayerBrush(ps[k].Color) });
            }
            for (int k = 1; k < ps.Count; k++)          // a gap between the bands
            {
                Polyline l = new Polyline { Stroke = Ui.B("Bg1"), StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round };
                for (int i = 0; i < n; i++) l.Points.Add(new Point(W * i / (n - 1), edge[i][k] * ChartH));
                c.Children.Add(l);
            }

            // minutes below
            int stepMin = 1;
            foreach (int s in new int[] { 1, 2, 5, 10, 15, 20, 30, 60 }) { stepMin = s; if (span / 60000 / s <= 12) break; }
            for (int min = 0; min * 60000.0 <= span; min += stepMin)
            {
                double x = W * min * 60000.0 / span;
                if (min > 0) c.Children.Add(new Line { X1 = x, X2 = x, Y1 = 0, Y2 = ChartH + 4, Stroke = Ui.B("Bg1"), StrokeThickness = 1, Opacity = .35 });
                TextBlock t = new TextBlock { Text = Lang.T(min + (min == 0 ? " phút" : "")), Style = Ui.S("Muted"), FontSize = 11 };
                t.Measure(new Size(200, 50));
                Canvas.SetLeft(t, min == 0 ? 0 : Math.Min(W - t.DesiredSize.Width, x - t.DesiredSize.Width / 2)); Canvas.SetTop(t, ChartH + 6);
                c.Children.Add(t);
            }

            for (int k = 0; k < ps.Count; k++)
            {
                List<Rect> taken = new List<Rect>();
                int[] at = { ps[k].ToolMs, ps[k].BronzeMs, ps[k].IronMs };
                for (int a = 0; a < 3; a++)
                {
                    if (at[a] <= 0 || at[a] > timeMs) continue;
                    double pos = Math.Min(n - 1, at[a] / (double)StatsRules.SampleMs); int i = Math.Min(n - 2, (int)pos); double f = pos - i;
                    double y = ((edge[i][k] + edge[i][k + 1]) * (1 - f) + (edge[i + 1][k] + edge[i + 1][k + 1]) * f) / 2 * ChartH, x = Math.Max(9, Math.Min(W - 9, W * pos / (n - 1)));
                    Border dot = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Background = Ui.B("Bg0"), BorderBrush = Ui.B("Bg1"), BorderThickness = new Thickness(1), ToolTip = Lang.T(ps[k].Name + ": Đời " + (a + 2) + " lúc " + Ui.Clock(at[a])) };
                    dot.Child = new TextBlock { Text = (a + 2).ToString(CultureInfo.InvariantCulture), FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Ui.B("Ink"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -1, 0, 0) };
                    Canvas.SetLeft(dot, x - 9); Canvas.SetTop(dot, y - 9); Panel.SetZIndex(dot, 2); c.Children.Add(dot);
                    taken.Add(new Rect(x - 13, y - 9, 26, 18));
                }
                Label(c, ps[k].Name + "  " + share[k] + "%", k, edge, n, taken);
            }
            if (live || PictureSample >= 0) Hover(c, ps, teams, n);
            return c;
        }

        /// <summary>The name inside the band, where it is widest and no age mark stands; a thin band goes without (its colour is in the table).</summary>
        static void Label(Canvas c, string text, int k, double[][] edge, int n, List<Rect> taken)
        {
            TextBlock t = new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Ui.B("Bg0"), IsHitTestVisible = false };
            t.Measure(new Size(400, 50));
            double w = t.DesiredSize.Width, h = t.DesiredSize.Height, best = 0, bx = 0, by = 0;
            for (double x = 8; x + w < W - 8; x += 6)
            {
                double top = 0, bottom = 1;
                int i0 = (int)(x / W * (n - 1)), i1 = Math.Min(n - 1, (int)Math.Ceiling((x + w) / W * (n - 1)));
                for (int i = i0; i <= i1; i++) { top = Math.Max(top, edge[i][k]); bottom = Math.Min(bottom, edge[i][k + 1]); }
                double room = (bottom - top) * ChartH, y = (top + bottom) / 2 * ChartH - h / 2;
                if (room < h + 2 || room <= best + 4) continue;
                bool hit = false; Rect me = new Rect(x, y, w, h);
                foreach (Rect r in taken) if (r.IntersectsWith(me)) hit = true;
                if (hit) continue;
                best = room; bx = x; by = y;
            }
            if (best <= 0) return;
            Canvas.SetLeft(t, bx); Canvas.SetTop(t, by); c.Children.Add(t);
        }

        static void Hover(Canvas c, List<PlayerStats> ps, List<Team> teams, int n)
        {
            Line line = new Line { Y1 = 0, Y2 = ChartH, Stroke = Ui.B("Ink"), StrokeThickness = 1, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            StackPanel rows = new StackPanel();
            Border box = new Border { Background = Ui.B("Bg0"), BorderBrush = Ui.B("Line2"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3), Padding = new Thickness(10, 7, 12, 8), Child = rows, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            int shown = -1;
            Panel.SetZIndex(line, 3); Panel.SetZIndex(box, 4); c.Children.Add(line); c.Children.Add(box);
            c.MouseLeave += delegate { shown = -1; Ui.Show(line, false); Ui.Show(box, false); };
            Action<int> move = delegate(int i)
            {
                if (i == shown) return;
                shown = i;
                line.X1 = line.X2 = W * i / (n - 1);
                rows.Children.Clear();
                int[] now = StatsRules.Shares(ps, i); int next = 0;
                rows.Children.Add(new TextBlock { Text = Lang.T("Phút " + Ui.Clock(i * StatsRules.SampleMs)), Style = Ui.S("Muted"), Margin = new Thickness(0, 0, 0, 3) });
                for (int k = 0; k < ps.Count; k++)
                {
                    if (next < teams.Count && teams[next].First == k)
                    {
                        Team t = teams[next++]; int sum = 0;
                        for (int j = k; j < k + t.Count; j++) sum += now[j];
                        rows.Children.Add(Pair(new TextBlock { Text = t.Name, FontSize = 12, FontWeight = FontWeights.Bold, Foreground = Ui.B("Ink") }, sum + "%", FontWeights.Bold, new Thickness(0, next == 1 ? 0 : 5, 0, 0)));
                    }
                    StackPanel r = new StackPanel { Orientation = Orientation.Horizontal };
                    r.Children.Add(new Border { Width = 9, Height = 9, Background = Ui.PlayerBrush(ps[k].Color), Margin = new Thickness(0, 1, 7, 0), VerticalAlignment = VerticalAlignment.Center });
                    r.Children.Add(new TextBlock { Text = ps[k].Name + "  (" + StatsRules.At(ps[k], i) + ")", FontSize = 12, Foreground = Ui.B("Ink2") });
                    rows.Children.Add(Pair(r, now[k] + "%", FontWeights.Normal, new Thickness(0)));
                }
                Ui.Show(line, true); Ui.Show(box, true);
                box.Measure(new Size(400, 400));
                Canvas.SetLeft(box, line.X1 + 12 + box.DesiredSize.Width > W ? line.X1 - 12 - box.DesiredSize.Width : line.X1 + 12);
                Canvas.SetTop(box, Math.Min(8, ChartH - box.DesiredSize.Height));         // eight players: over the table rather than below the edge
            };
            c.MouseMove += delegate(object s, MouseEventArgs e) { move((int)Math.Round(Math.Max(0, Math.Min(W, e.GetPosition(c).X)) / W * (n - 1))); };
            if (PictureSample >= 0) move(Math.Min(n - 1, PictureSample));
        }

        static UIElement Pair(UIElement left, string right, FontWeight weight, Thickness margin)
        {
            DockPanel d = new DockPanel { Margin = margin };
            TextBlock t = new TextBlock { Text = right, FontSize = 12, FontWeight = weight, Foreground = Ui.B("Ink"), Margin = new Thickness(18, 0, 0, 0) };
            DockPanel.SetDock(t, Dock.Right); d.Children.Add(t); d.Children.Add(left);
            return d;
        }

        // ------------------------------------------------------------------ picture
        public static BitmapSource Picture(MatchStats m, DateTime nowLocal)
        {
            FrameworkElement e = Sheet(m, nowLocal, false);
            e.Resources.MergedDictionaries.Add(Ui.Theme);
            System.Windows.Documents.TextElement.SetFontFamily(e, (FontFamily)Ui.Theme["Sans"]);
            e.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            e.Arrange(new Rect(e.DesiredSize)); e.UpdateLayout();
            const double scale = 1.5;
            RenderTargetBitmap b = new RenderTargetBitmap((int)Math.Ceiling(e.ActualWidth * scale), (int)Math.Ceiling(e.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            b.Render(e); b.Freeze();
            return b;
        }
    }
}
