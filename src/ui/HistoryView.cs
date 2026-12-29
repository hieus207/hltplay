// HistoryView.cs : "Lịch sử đấu": the list of all matches of this PC, and the connection to the web page of the group (the C are counted there, not here).
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace DeCheLan
{
    internal static class HistoryView
    {
        const double W = 780;

        public static FrameworkElement List(List<MatchStats> all, SiteState hm, string me, DateTime now, Action<MatchStats> open, Action<string> connect, Action<string> copy)
        {
            StackPanel root = new StackPanel { Width = W, Margin = new Thickness(22, 14, 22, 14) };
            root.Children.Add(new TextBlock { Text = Lang.T("Lịch sử đấu"), Style = Ui.S("H1"), FontSize = 23 });
            root.Children.Add(new TextBlock { Text = Lang.T(all.Count == 0 ? "Chưa có trận nào trên máy này." : all.Count + " trận trên máy này. Bấm vào trận để xem bảng thống kê."), Style = Ui.S("Small"), Margin = new Thickness(0, 1, 0, 12) });
            root.Children.Add(Link(hm ?? new SiteState(), me, connect, copy));
            if (all.Count > 0)
            {
                Grid head = Columns(new Thickness(13, 0, 21, 4)); string[] t = { "Lúc", "Thời gian", "Quân", "Kích 3", "Người chơi" };
                for (int i = 0; i < t.Length; i++) Cell(head, i, new TextBlock { Text = Lang.T(t[i]), Style = Ui.S("Muted") });
                root.Children.Add(head);
            }
            else { FrameworkElement st = Festive.Sticker("tim", 170); st.Margin = new Thickness(0, 6, 0, 0); root.Children.Add(st); }
            StackPanel rows = new StackPanel();
            for (int i = 0; i < all.Count && i < 300; i++) rows.Children.Add(Row(all[i], me, now, open));
            root.Children.Add(new ScrollViewer { Content = rows, MaxHeight = 370, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
            return new Border { Background = Ui.B("Bg1"), Child = root };
        }

        static UIElement Link(SiteState hm, string me, Action<string> connect, Action<string> copy)
        {
            DockPanel d = new DockPanel();
            TextBox link = new TextBox { Tag = Lang.T("Dán link nhóm gửi"), Width = 250, Height = 32, MaxLength = 500, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 0) };
            Button b = new Button { Content = Lang.T(hm.On ? "Ngắt" : "Nối"), Style = Ui.S(hm.On ? "BtnGhost" : "Btn"), Height = 32, Padding = new Thickness(14, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center, IsEnabled = me != null };
            b.ToolTip = Lang.T(hm.On ? "Không gửi trận tới " + hm.Host + " nữa" : "Gửi mã, tên của bạn và các trận 4v4 (tên người chơi, kill, dân, giờ lên đời) tới trang của link này");
            b.Click += delegate { connect(hm.On ? null : link.Text); };
            link.KeyDown += delegate(object s, System.Windows.Input.KeyEventArgs e) { if (e.Key == System.Windows.Input.Key.Enter) { connect(link.Text); e.Handled = true; } };
            DockPanel.SetDock(b, Dock.Right); d.Children.Add(b);
            if (!hm.On && me != null) { DockPanel.SetDock(link, Dock.Right); d.Children.Add(link); }
            StackPanel t = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            t.Children.Add(new TextBlock { Text = Lang.T(hm.Text ?? (hm.On ? "Đang nối…" : "Nhóm có trang tính C riêng thì dán link vào đây, trận 4v4 sẽ tự gửi lên trang đó.")), Style = Ui.S("Body"), TextWrapping = TextWrapping.Wrap });
            StackPanel code = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 0) };
            code.Children.Add(new TextBlock { Text = Lang.T("Mã người chơi của bạn: " + (me ?? "chưa có")), Style = Ui.S("Muted"), VerticalAlignment = VerticalAlignment.Center });
            if (me != null)
            {
                Button c = new Button { Content = Lang.T("Chép"), Style = Ui.S("BtnGhost"), Height = 22, Padding = new Thickness(7, 0, 7, 0), Margin = new Thickness(6, 0, 0, 0), FontSize = 12 };
                c.Click += delegate { copy(me); c.Content = Lang.T("Đã chép"); };
                code.Children.Add(c);
            }
            t.Children.Add(code); d.Children.Add(t);
            return new Border { Background = Ui.B("Bg2"), BorderBrush = Ui.B("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(14, 9, 12, 9), Margin = new Thickness(0, 0, 0, 12), Child = d };
        }

        static UIElement Row(MatchStats m, string me, DateTime now, Action<MatchStats> open)
        {
            Grid g = Columns(new Thickness(12, 7, 12, 7));
            PlayerStats own = m.Players.Find(delegate(PlayerStats p) { return p.Id != null && p.Id == me; });
            int? click = own == null ? null : StatsRules.ClickMs(own, 3);
            Cell(g, 0, new TextBlock { Text = Lang.T(Ui.When(m.TakenUtc, now)), Style = Ui.S("Small"), VerticalAlignment = VerticalAlignment.Center });
            Cell(g, 1, new TextBlock { Text = Ui.Clock(m.TimeMs), Style = Ui.S("Body"), VerticalAlignment = VerticalAlignment.Center });
            TextBlock t = new TextBlock { Style = Ui.S("Body"), TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            string all = "";
            List<List<PlayerStats>> sides = StatsRules.Sides(m);
            for (int i = 0; i < sides.Count; i++)
            {
                bool won = sides[i][0].Result == 1;
                all += (i > 0 ? "  vs  " : "") + StatsRules.NamesOf(sides[i]);
                if (i > 0) t.Inlines.Add(new Run("   vs   ") { Foreground = Ui.B("Ink3") });
                t.Inlines.Add(new Run(StatsRules.NamesOf(sides[i]) + (won ? Lang.T(" (thắng)") : "")) { FontWeight = won ? FontWeights.SemiBold : FontWeights.Normal, Foreground = Ui.B(won ? "Bronze" : "Ink2") });
            }
            Cell(g, 2, new TextBlock { Text = (own == null ? null : StatsRules.CivName(own.Civ)) ?? "–", Style = Ui.S("Body"), VerticalAlignment = VerticalAlignment.Center });
            Cell(g, 3, new TextBlock { Text = click == null ? "–" : Ui.Clock(click.Value), Style = Ui.S("Body"), VerticalAlignment = VerticalAlignment.Center });
            Cell(g, 4, t);
            Button b = new Button { Style = Ui.S("BtnRow"), Content = g, Margin = new Thickness(0, 0, 8, 4) };
            b.ToolTip = all;
            b.Click += delegate { open(m); };
            return b;
        }

        static Grid Columns(Thickness margin)
        {
            Grid g = new Grid { Margin = margin };
            foreach (double w in new double[] { 122, 72, 96, 62, 0 }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w > 0 ? new GridLength(w) : new GridLength(1, GridUnitType.Star) });
            return g;
        }

        static void Cell(Grid g, int c, UIElement e) { Grid.SetColumn(e, c); g.Children.Add(e); }
    }
}
