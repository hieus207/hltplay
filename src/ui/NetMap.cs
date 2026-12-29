// NetMap.cs : the sheet "Sơ đồ mạng": a computer for each player, a line for every pair with its ping. Colour = how good (LinkRules.Level), dashes = the way it takes.
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace DeCheLan
{
    internal sealed class NetMap
    {
        public static int PictureFocus = -1;            // pictures of the scenes: as if the mouse stood on this player
        public static bool PictureLog;                  // ... or the diary is open
        public static string[] PicturePair;             // ... or this pair was clicked
        const double NodeW = 122, NodeH = 82;
        const int AllUpTo = 5;                          // more players: too many numbers at once, only the own lines and the weak ones get theirs

        sealed class Line { public Member A, B; public LinkPair P; public Shape Seen, Hit; public Border Label; public int Level; }     // Level -1 = not measured
        sealed class Node { public Member M; public Point At; public Border Box; }

        readonly Canvas _board; readonly TextBlock _say, _hint; readonly Border _side; readonly StackPanel _box;
        readonly Action<string, string, string> _set;       // the room host: a, b, over whom (null = as it is), short ids
        bool _host, _group; string _pairA, _pairB, _askKey;  // member ids of the pair that was clicked
        readonly List<Line> _lines = new List<Line>(); readonly List<Node> _nodes = new List<Node>();
        RoomState _room; string _myId, _sig, _held, _over;

        public NetMap(Canvas board, TextBlock say, TextBlock hint, Border side, StackPanel box, Action<string, string, string> set)
        {
            _board = board; _say = say; _hint = hint; _side = side; _box = box; _set = set;
            _board.SizeChanged += delegate { Draw(); };
            _board.MouseLeftButtonDown += delegate { _held = null; Pick(null, null); };           // beside the computers
        }

        public void Update(AppState s)
        {
            _room = s.Room; _myId = s.MyId; _host = s.IsHost;
            _group = s.Vlan != null && s.Vlan.Phase == VlanPhase.Ready && !string.IsNullOrEmpty(s.Vlan.Ip) && s.Vlan.Ip == s.MyIp;
            DetourAsk q = s.DetourAsk != null && s.DetourAsk.Pick ? s.DetourAsk : null;          // the host has to choose: that pair is opened for him, once
            if (q != null && q.Key != _askKey && _room != null)
            {
                string[] k = q.Key.Split('>'); Member a = Of(k[0]), b = Of(k[k.Length - 1]);
                if (a != null && b != null) { _pairA = a.Id; _pairB = b.Id; _held = null; }
            }
            _askKey = q == null ? null : q.Key;
            Draw();
        }
        /// <summary>The diary, newest first.</summary>
        public static void Diary(StackPanel box, List<NetEvent> all)
        {
            box.Children.Clear();
            if (all.Count == 0) box.Children.Add(new TextBlock { Style = Ui.S("Muted"), TextWrapping = TextWrapping.Wrap, Text = Lang.T("Chưa ghi gì. Cặp nào không nối thẳng được sau 1 phút thì hiện ở đây kèm lý do.") });
            for (int i = all.Count - 1; i >= 0; i--)
            {
                NetEvent e = all[i]; Grid g = new Grid { Margin = new Thickness(0, 0, 0, 12) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(92) }); g.ColumnDefinitions.Add(new ColumnDefinition());
                g.Children.Add(new TextBlock { Text = e.TimeUtc.ToLocalTime().ToString("dd/MM HH:mm", System.Globalization.CultureInfo.InvariantCulture), Foreground = Ui.B("Ink3"), FontSize = 12.5, Margin = new Thickness(0, 1, 0, 0) });
                StackPanel s = new StackPanel(); Grid.SetColumn(s, 1); g.Children.Add(s);
                s.Children.Add(new TextBlock { Text = e.Pair, FontWeight = FontWeights.SemiBold, Foreground = Ui.B("Ink"), TextWrapping = TextWrapping.Wrap });
                s.Children.Add(new TextBlock { Text = Lang.T(e.Text), Foreground = Colour(e.Level), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0) });
                if (!string.IsNullOrEmpty(e.Why)) s.Children.Add(new TextBlock { Text = Lang.T(e.Why), Foreground = Ui.B("Ink2"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
                box.Children.Add(g);
            }
        }

        public void Forget() { _held = _over = _sig = _pairA = _pairB = _askKey = null; }

        Member Of(string shortId) { return _room.Members.Find(delegate(Member m) { return LinkRules.Short(m.Id) == shortId; }); }
        void Pick(string a, string b) { _pairA = a; _pairB = b; _sig = null; Draw(); }

        static Brush Colour(int level) { return Ui.B(level < 0 ? "Ink3" : level == 0 ? "Ok" : level == 1 ? "Warn" : "Bad"); }

        static DoubleCollection Dashes(char way)
        {
            return way == 'r' ? new DoubleCollection { 5, 3 } : way == 'v' ? new DoubleCollection { 1, 2 } : way == '-' ? new DoubleCollection { 1, 4 } : null;
        }

        /// <summary>The computers stand on an ellipse, the own one at the bottom, the others clockwise by their places.</summary>
        internal static List<Point> Places(int n, double w, double h)
        {
            List<Point> l = new List<Point>(); double rx = Math.Max(0, (w - NodeW) / 2 - 4), ry = Math.Max(0, (h - NodeH) / 2 - 4);
            for (int i = 0; i < n; i++)
            {
                double a = (n == 2 ? Math.PI : Math.PI / 2) + 2 * Math.PI * i / Math.Max(1, n);
                l.Add(n == 1 ? new Point(w / 2, h / 2) : new Point(w / 2 + rx * Math.Cos(a), h / 2 + ry * Math.Sin(a)));
            }
            return l;
        }

        void Draw()
        {
            RoomState r = _room; double w = _board.ActualWidth, h = _board.ActualHeight;
            if (r == null || w < 200 || h < 150) return;
            string sig = w + "x" + h + r.HostId + _myId + r.Via + r.Phase + _host + _group + _pairA + _pairB;
            foreach (Member m in r.Members) sig += "|" + m.Id + m.Nickname + m.Seat + m.Online + (m.Status == null ? "" : m.Status.Links);
            if (sig == _sig) return;
            _sig = sig; _board.Children.Clear(); _lines.Clear(); _nodes.Clear();

            List<Member> who = new List<Member>(r.Members);
            who.Sort(delegate(Member x, Member y) { return x.Seat != y.Seat ? x.Seat.CompareTo(y.Seat) : string.CompareOrdinal(x.Id, y.Id); });
            int me = who.FindIndex(delegate(Member m) { return m.Id == _myId; });
            if (me > 0) { List<Member> turned = who.GetRange(me, who.Count - me); turned.AddRange(who.GetRange(0, me)); who = turned; }
            List<Point> at = Places(who.Count, w, h); List<LinkPair> pairs = LinkRules.Pairs(r);
            for (int i = 0; i < who.Count; i++) _nodes.Add(new Node { M = who[i], At = at[i] });
            for (int i = 0; i < who.Count; i++)
                for (int j = i + 1; j < who.Count; j++) if (who[i].Online && who[j].Online) AddLine(_nodes[i], _nodes[j], pairs);
            foreach (Line l in _lines) _board.Children.Add(l.Label);
            foreach (Node n in _nodes) AddNode(n, r);
            if (_held != null && !who.Exists(delegate(Member m) { return m.Id == _held; })) _held = null;
            if (_over != null && !who.Exists(delegate(Member m) { return m.Id == _over; })) _over = null;
            if (PictureFocus >= 0 && PictureFocus < who.Count) _held = who[PictureFocus].Id;

            if (PicturePair != null) { _pairA = PicturePair[0]; _pairB = PicturePair[1]; }
            if (_pairA != null && !_lines.Exists(delegate(Line l) { return IsPicked(l); })) _pairA = _pairB = null;

            LinkPair slow = null; foreach (LinkPair p in pairs) if (slow == null || p.Ms > slow.Ms) slow = p;
            Ui.SetText(_say, who.Count < 2 ? "Chưa có ai khác trong phòng. Có người vào là đường nối hiện ra." : LinkRules.Warning(r) ?? (slow == null ? "Đang đo, chờ vài giây…" : "Mọi đường đều tốt. Chậm nhất là " + LinkRules.Text(slow) + "."));
            Ui.SetText(_hint, who.Count < 3 ? "" : (who.Count > AllUpTo ? "Đang ghi số của bạn và của các đường yếu. Rê chuột hoặc bấm vào một máy để xem hết các đường của máy đó." : "Rê chuột hoặc bấm vào một máy để chỉ xem các đường của máy đó.")
                + (_host ? " Bấm vào một đường để chọn người nối giúp." : " Bấm vào một đường để xem kỹ."));
            Side(); Focus();
        }

        bool IsPicked(Line l) { return _pairA != null && ((l.A.Id == _pairA && l.B.Id == _pairB) || (l.A.Id == _pairB && l.B.Id == _pairA)); }

        // ------------------------------------------------------------------ the pair that was clicked
        void Side()
        {
            Line l = _lines.Find(delegate(Line x) { return IsPicked(x); }); _box.Children.Clear();
            List<Line> weak = l != null ? null : _lines.FindAll(delegate(Line x) { Detour y = LinkRules.For(_room, LinkRules.Short(x.A.Id), LinkRules.Short(x.B.Id)); return x.P != null && (x.Level > 0 || (y != null && y.State != Detour.Left)); });
            Ui.Show(_side, l != null || (_host && weak.Count > 0));
            if (l == null)
            {
                if (!_host || weak.Count == 0) return;
                weak.Sort(delegate(Line x, Line y) { return y.Level != x.Level ? y.Level - x.Level : (y.P.Ms < 0 ? 9999 : y.P.Ms) - (x.P.Ms < 0 ? 9999 : x.P.Ms); });
                Say("Đường cần xử lý", "Ink", 15, 0, true); Say("Bấm vào từng cặp để chọn cách chữa.", "Ink3", 12.5, 2, false);
                Member one = Bad(); if (one != null) Say(Fault(one), "Warn", 12.5, 8, false);
                foreach (Line x in weak)
                {
                    string ia = x.A.Id, ib = x.B.Id; Detour y = LinkRules.For(_room, LinkRules.Short(ia), LinkRules.Short(ib));
                    string what = x.P.Ms < 0 ? "Không thấy nhau" : x.P.Ms + " ms" + (x.P.Loss >= LinkRules.WarnLoss ? ", mất " + x.P.Loss + "% gói tin" : "");
                    string how = y == null ? "" : y.State == Detour.Asked ? ", đang hỏi " + LinkRules.NameOf(_room, y.C) : y.State == Detour.Agreed ? ", đang qua " + LinkRules.NameOf(_room, y.C) : y.Open ? ", cần bạn chọn" : ", để nguyên";
                    Choice(CoreUtil.Name(x.A) + " ↔ " + CoreUtil.Name(x.B), Lang.T(what) + Lang.T(how), y != null && y.Open, delegate { _held = null; Pick(ia, ib); });
                }
                return;
            }
            string a = LinkRules.Short(l.A.Id), b = LinkRules.Short(l.B.Id); LinkPair p = l.P; Detour d = LinkRules.For(_room, a, b);
            Say(CoreUtil.Name(l.A) + " ↔ " + CoreUtil.Name(l.B), "Ink", 15, 0, true);
            Say(p == null ? "Chưa có số đo." : p.Ms < 0 ? "Không thấy nhau" : p.Ms + " ms" + (p.Loss >= LinkRules.WarnLoss ? ", mất " + p.Loss + "% gói tin" : ""), l.Level == 0 ? "Ok" : l.Level == 1 ? "Warn" : l.Level == 2 ? "Bad" : "Ink3", 20, 4, false);
            if (p != null && p.Ms >= 0) Say(p.Way == 'r' ? "Đi vòng qua máy chủ ZeroTier" : p.Way == 'v' ? "Nối nhờ một người trong phòng" : "Nối thẳng với nhau", "Ink2", 12.5, 0, false);
            string why = p == null ? null : LinkRules.Why(_room, p); if (why != null) Say(why, "Ink2", 12.5, 8, false);
            string now = LinkRules.Say(_room, d, p); if (now != null) Say(now, d.Open ? "Warn" : "Ink", 13, 10, false);

            Member own = Bad(); if (own == l.A || own == l.B) { if (own != null) Say(Fault(own), "Warn", 12.5, 10, false); }

            string no = !_host ? "Chỉ chủ phòng đổi được người nối giúp." : !_group ? "Nối nhờ người khác chỉ dùng được khi cả phòng chơi qua mạng của nhóm."
                : _room.Phase != RoomPhase.Waiting ? "Đang trong trận nên chưa đổi được, về phòng chờ rồi chọn." : p == null ? "Đo được đường này rồi mới chọn được." : null;
            string lack = no == null ? LinkRules.Lacks(p) : null;
            if (lack != null) no = "Muốn nối nhờ thì " + lack + " vào Cài đặt bấm «Cài phần nối vòng».";
            if (no != null) { Say(no, "Ink3", 12.5, 12, false); return; }

            Say("Nối nhờ qua", "Ink3", 12.5, 14, false); int n = 0;
            foreach (DetourChoice c in LinkRules.Choices(_room, a, b))
            {
                bool on = d != null && d.C == c.Id && (d.State == Detour.Asked || d.State == Detour.Agreed), slow = p.Way != 'v' && p.Ms >= 0 && c.Ms >= p.Ms; string id = c.Id;
                Choice(c.Name + (c.Id == LinkRules.Short(_myId) ? Lang.T(" (máy bạn)") : ""), "khoảng " + c.Ms + " ms" + (c.Auto && !on ? ", luôn đồng ý" : "") + (on ? d.State == Detour.Asked ? ", đang hỏi" : ", đang dùng" : slow ? ", không nhanh hơn" : ""), on, on ? (Action)null : delegate { _set(a, b, id); }); n++;
            }
            if (n == 0) Say("Không còn ai trong phòng nối tốt với cả hai người.", "Ink2", 12.5, 4, false);
            bool left = d != null && d.State == Detour.Left;
            Choice(Lang.T("Để nguyên, không nhờ ai"), left ? "đang chọn" : d != null && d.State == Detour.Agreed ? "bỏ nối nhờ, về đường cũ" : d == null ? "yếu quá thì client tự hỏi người nối giúp" : "không hỏi thêm ai nữa", left, left ? (Action)null : delegate { _set(a, b, null); });
            Say("Người được chọn sẽ thấy câu hỏi và phải đồng ý, trừ khi đã bật luôn đồng ý trong Cài đặt.", "Ink3", 12, 10, false);
        }

        /// <summary>The one player whose lines are all weak while others have a good one: it is his own network, nobody in the middle helps.</summary>
        Member Bad()
        {
            Member bad = null; if (!_lines.Exists(delegate(Line x) { return x.Level == 0; })) return null;
            foreach (Node n in _nodes)
            {
                List<Line> own = _lines.FindAll(delegate(Line x) { return x.P != null && (x.A == n.M || x.B == n.M); });
                if (own.Count < 2 || own.Exists(delegate(Line x) { return x.Level <= 0; })) continue;
                if (bad != null) return null; bad = n.M;
            }
            return bad;
        }
        static string Fault(Member m) { return "Mọi đường của " + CoreUtil.Name(m) + " đều yếu, nên nhiều khả năng do mạng hoặc tường lửa của " + CoreUtil.Name(m) + ". Người đó thử cắm dây mạng, tắt tải, xem dòng Tường lửa trong Cài đặt."; }

        void Say(string text, string brush, double size, double top, bool bold)
        {
            _box.Children.Add(new TextBlock { Text = Lang.T(text), Foreground = Ui.B(brush), FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0) });
        }

        void Choice(string name, string note, bool on, Action act)
        {
            StackPanel s = new StackPanel { Margin = new Thickness(0, 5, 0, 5) };
            s.Children.Add(new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis });
            s.Children.Add(new TextBlock { Text = Lang.T(note), FontSize = 11.5, FontWeight = FontWeights.Normal, Foreground = Ui.B(on ? "Bronze" : "Ink3"), TextWrapping = TextWrapping.Wrap });
            Button b = new Button { Style = Ui.S("Btn"), Content = s, HorizontalContentAlignment = HorizontalAlignment.Left, HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(11, 0, 11, 0), Margin = new Thickness(0, 6, 0, 0), MinHeight = 44, Height = double.NaN };
            if (on) b.BorderBrush = Ui.B("Bronze");
            System.Windows.Automation.AutomationProperties.SetName(b, name);
            if (act != null) b.Click += delegate { act(); };
            _box.Children.Add(b);
        }

        void AddLine(Node a, Node b, List<LinkPair> pairs)
        {
            LinkPair p = pairs.Find(delegate(LinkPair x) { return (x.A == a.M && x.B == b.M) || (x.A == b.M && x.B == a.M); });
            Line l = new Line { A = a.M, B = b.M, P = p, Level = p == null ? -1 : LinkRules.Level(p) };
            bool old = string.IsNullOrEmpty(a.M.Status == null ? null : a.M.Status.Links) || string.IsNullOrEmpty(b.M.Status == null ? null : b.M.Status.Links);
            string tip = Lang.T(p != null ? LinkRules.Text(p) : CoreUtil.Name(a.M) + " ↔ " + CoreUtil.Name(b.M) + ": " + (old ? "chưa có số đo, có thể một máy đang dùng bản cũ" : "đang đo"));
            l.Seen = new System.Windows.Shapes.Line { X1 = a.At.X, Y1 = a.At.Y, X2 = b.At.X, Y2 = b.At.Y, Stroke = Colour(l.Level), StrokeThickness = l.Level > 0 ? 3 : 2, StrokeDashArray = Dashes(p == null || p.Ms < 0 ? '-' : p.Way), IsHitTestVisible = false };
            l.Hit = new System.Windows.Shapes.Line { X1 = a.At.X, Y1 = a.At.Y, X2 = b.At.X, Y2 = b.At.Y, Stroke = Brushes.Transparent, StrokeThickness = 14, ToolTip = tip };
            Detour d = LinkRules.For(_room, LinkRules.Short(a.M.Id), LinkRules.Short(b.M.Id)); string c = d == null ? null : LinkRules.NameOf(_room, d.C);
            string note = d != null && d.Open ? "  ·  cần chọn" : "";
            if (d != null && d.State == Detour.Asked) note = "  ·  hỏi " + c + "…";
            if (d != null && d.State == Detour.Agreed) note = "  ·  nhờ " + c;
            string text = p == null ? "?" : p.Ms < 0 ? "không thấy nhau" : p.Ms + " ms" + (p.Loss >= LinkRules.WarnLoss ? "  ·  mất " + p.Loss + "%" : ""); text = Lang.T(text) + Lang.T(note);
            l.Label = new Border
            {
                Background = Ui.B("Bg0"), BorderBrush = Colour(l.Level), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Padding = new Thickness(7, 1, 7, 2), ToolTip = tip,
                Cursor = Cursors.Hand, Child = new TextBlock { Text = text, FontSize = 12, FontWeight = l.Level > 0 ? FontWeights.SemiBold : FontWeights.Normal, Foreground = Ui.B("Ink") }
            };
            l.Hit.Cursor = Cursors.Hand; string ia = a.M.Id, ib = b.M.Id;
            MouseButtonEventHandler pick = delegate(object o, MouseButtonEventArgs e) { _held = null; if (IsPicked(l)) Pick(null, null); else Pick(ia, ib); e.Handled = true; };
            l.Hit.MouseLeftButtonDown += pick; l.Label.MouseLeftButtonDown += pick;
            _board.Children.Add(l.Seen); _board.Children.Add(l.Hit); _lines.Add(l);
        }

        void AddNode(Node n, RoomState r)
        {
            Member m = n.M; bool me = m.Id == _myId, host = m.Id == r.HostId; string id = m.Id;
            Grid pc = new Grid { Width = 46, Height = 36, HorizontalAlignment = HorizontalAlignment.Center };
            pc.Children.Add(new Path { Data = Ui.G("IcComputer"), Stretch = Stretch.Uniform, Fill = Ui.B(!m.Online ? "Ink3" : me ? "Bronze" : "Ink2") });
            if (host) pc.Children.Add(new Path { Data = Ui.G("IcKey"), Stretch = Stretch.Uniform, Width = 19, Height = 15, Margin = new Thickness(0, 7, 0, 0), VerticalAlignment = VerticalAlignment.Top, Fill = Ui.B("Bronze") });
            StackPanel s = new StackPanel(); s.Children.Add(pc);
            s.Children.Add(new TextBlock { Text = m.Nickname, FontSize = 12.5, FontWeight = me ? FontWeights.SemiBold : FontWeights.Normal, Foreground = Ui.B(m.Online ? "Ink" : "Ink2"), TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) });
            string under = !m.Online ? "mất kết nối" : me && host ? "bạn, chủ phòng" : me ? "bạn" : host ? "chủ phòng" : null;
            if (under != null) s.Children.Add(new TextBlock { Text = Lang.T(under), FontSize = 11, Foreground = Ui.B(m.Online ? "Ink3" : "Warn"), TextAlignment = TextAlignment.Center });
            n.Box = new Border { Width = NodeW, Height = NodeH, Background = Ui.B("Bg3"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(6, 4, 6, 2), Child = s, Cursor = Cursors.Hand, ToolTip = Lang.T(LinkRules.Of(r, m)) };
            (n.Box.Child as StackPanel).VerticalAlignment = VerticalAlignment.Center;
            n.Box.MouseEnter += delegate { _over = id; Focus(); };
            n.Box.MouseLeave += delegate { if (_over == id) _over = null; Focus(); };
            n.Box.MouseLeftButtonDown += delegate(object o, MouseButtonEventArgs e) { _held = _held == id ? null : id; Focus(); e.Handled = true; };
            Canvas.SetLeft(n.Box, n.At.X - NodeW / 2); Canvas.SetTop(n.Box, n.At.Y - NodeH / 2);
            _board.Children.Add(n.Box);
        }

        /// <summary>One player looked at: his lines with all numbers, the others step back. Nobody: see AllUpTo.</summary>
        void Focus()
        {
            string on = _over ?? _held; Line one = on != null ? null : _lines.Find(delegate(Line x) { return IsPicked(x); }); string mid = null;
            if (one != null) { Detour d = LinkRules.For(_room, LinkRules.Short(one.A.Id), LinkRules.Short(one.B.Id)); Member c = d == null ? null : Of(d.C); if (c != null && !d.Open) mid = c.Id; }
            List<Rect> taken = new List<Rect>();
            foreach (Node n in _nodes)
            {
                n.Box.BorderBrush = Ui.B(n.M.Id == on || (one != null && (n.M.Id == mid || n.M == one.A || n.M == one.B)) ? "Bronze" : "Line2");
                taken.Add(new Rect(n.At.X - NodeW / 2 - 2, n.At.Y - NodeH / 2 - 2, NodeW + 4, NodeH + 4));
            }
            List<Line> show = new List<Line>();
            foreach (Line l in _lines)
            {
                bool his = on != null && (l.A.Id == on || l.B.Id == on), mine = l.A.Id == _myId || l.B.Id == _myId;
                if (one != null)                    // the pair that was clicked, and the two ways over the one in the middle
                {
                    bool leg = mid != null && l != one && (l.A.Id == mid || l.B.Id == mid) && (l.A == one.A || l.B == one.A || l.A == one.B || l.B == one.B);
                    l.Seen.Opacity = l == one || leg ? 1 : 0.18; Ui.Show(l.Label, l == one || leg || l.Level > 0); if (l.Label.Visibility == Visibility.Visible) show.Add(l);
                    continue;
                }
                l.Seen.Opacity = on == null ? (mine || l.Level != 0 || _nodes.Count <= AllUpTo ? 1 : 0.4) : his ? 1 : 0.12;
                bool say = on != null ? his : _nodes.Count <= AllUpTo || mine || l.Level > 0;
                Ui.Show(l.Label, say); if (say) show.Add(l);
            }
            show.Sort(delegate(Line x, Line y) { return y.Level.CompareTo(x.Level); });         // the weak ones choose their place first
            foreach (Line l in show)
            {
                l.Label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); Size z = l.Label.DesiredSize;
                Point a = At(l.A), b = At(l.B); Rect best = Rect.Empty; double least = double.MaxValue;
                foreach (double t in new[] { .5, .43, .57, .36, .64, .3, .7, .25, .75 })
                {
                    Rect q = new Rect(a.X + (b.X - a.X) * t - z.Width / 2, a.Y + (b.Y - a.Y) * t - z.Height / 2, z.Width, z.Height); double over = 0;
                    foreach (Rect o in taken) { Rect c = Rect.Intersect(o, q); if (!c.IsEmpty) over += c.Width * c.Height; }
                    if (over < least) { least = over; best = q; }
                    if (over == 0) break;
                }
                taken.Add(Rect.Inflate(best, 2, 2)); Canvas.SetLeft(l.Label, best.X); Canvas.SetTop(l.Label, best.Y);
            }
        }

        Point At(Member m) { foreach (Node n in _nodes) if (n.M == m) return n.At; return new Point(); }

        /// <summary>A short piece of line for the legend.</summary>
        static UIElement Key(string text, int level, char way)
        {
            StackPanel s = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 18, 0) };
            s.Children.Add(new System.Windows.Shapes.Line { X1 = 0, X2 = 26, Y1 = 0, Y2 = 0, Stroke = level < 0 ? Ui.B("Ink2") : Colour(level), StrokeThickness = level < 0 ? 2 : 3, StrokeDashArray = Dashes(way), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 7, 0) });
            s.Children.Add(new TextBlock { Text = Lang.T(text), Style = Ui.S("Small") });
            return s;
        }

        public static void Legend(Panel box)
        {
            box.Children.Add(Key("tốt", 0, 'd')); box.Children.Add(Key("hơi chậm", 1, 'd')); box.Children.Add(Key("yếu, cả phòng dễ bị giật", 2, 'd'));
            box.Children.Add(Key("nối thẳng", -1, 'd')); box.Children.Add(Key("vòng qua máy chủ ZeroTier", -1, 'r')); box.Children.Add(Key("nối nhờ một người trong phòng", -1, 'v'));
        }
    }
}
