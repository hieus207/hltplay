// HomePage.cs : the interrupted match, rooms in the network, create, join by address, own address and the network.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace DeCheLan
{
    internal sealed class HomePage
    {
        public readonly Grid Root;
        readonly MainView _view;
        readonly IApp _app;

        readonly FrameworkElement _resume, _roomsSpin, _empty, _netBox, _groupCard, _groupSpin, _groupInfo, _codeRow, _codeEntry, _ipRow;
        readonly TextBlock _resumeTitle, _resumeLine, _resumeBtnText, _roomsCount, _emptyTitle, _emptyText, _ipError;
        readonly TextBlock _netTitle, _netHint, _codeText, _copyCodeText, _myIp, _copyIpText, _ipHint, _groupState, _groupHint, _groupIp, _peersText;
        readonly Button _resumeBtn, _refresh, _emptyAction, _create, _joinIp, _copyCode, _codeJoin, _copyIp, _copyGroupIp;
        readonly TextBox _roomName, _ip, _codeBox;
        readonly StackPanel _rooms, _peerDots;
        readonly WrapPanel _netActions;
        readonly ScrollViewer _roomsScroll;
        readonly Ellipse _netDot, _groupDot;

        readonly Dictionary<string, RoomRow> _rows = new Dictionary<string, RoomRow>();
        AppState _s;
        readonly ComboBox _netPick; readonly TextBlock _createNet; string _netSig;
        bool _roomNameTouched, _updating, _enterCode;
        string _actionsSig, _peerSig;
        Action _emptyClick;

        public HomePage(MainView view)
        {
            _view = view;
            _app = view.App;
            Root = (Grid)Ui.LoadXaml("Home.xaml");
            _resume = Ui.Find<FrameworkElement>(Root, "Resume");
            _resumeTitle = Ui.Find<TextBlock>(Root, "ResumeTitle");
            _resumeLine = Ui.Find<TextBlock>(Root, "ResumeLine");
            _resumeBtn = Ui.Find<Button>(Root, "ResumeBtn");
            _resumeBtnText = Ui.Find<TextBlock>(Root, "ResumeBtnText");
            _roomsSpin = Ui.Find<FrameworkElement>(Root, "RoomsSpin");
            _roomsCount = Ui.Find<TextBlock>(Root, "RoomsCount");
            _refresh = Ui.Find<Button>(Root, "Refresh");
            _roomsScroll = Ui.Find<ScrollViewer>(Root, "RoomsScroll");
            _rooms = Ui.Find<StackPanel>(Root, "Rooms");
            _empty = Ui.Find<FrameworkElement>(Root, "Empty");
            _emptyTitle = Ui.Find<TextBlock>(Root, "EmptyTitle");
            _emptyText = Ui.Find<TextBlock>(Root, "EmptyText");
            _emptyAction = Ui.Find<Button>(Root, "EmptyAction");
            _roomName = Ui.Find<TextBox>(Root, "RoomName");
            _create = Ui.Find<Button>(Root, "Create");
            _ip = Ui.Find<TextBox>(Root, "Ip");
            _joinIp = Ui.Find<Button>(Root, "JoinIp");
            _ipError = Ui.Find<TextBlock>(Root, "IpError");
            _netDot = Ui.Find<Ellipse>(Root, "NetDot");
            _netTitle = Ui.Find<TextBlock>(Root, "NetTitle");
            _netBox = Ui.Find<FrameworkElement>(Root, "NetBox");
            _groupCard = Ui.Find<FrameworkElement>(Root, "GroupCard");
            _groupSpin = Ui.Find<FrameworkElement>(Root, "GroupSpin");
            _groupDot = Ui.Find<Ellipse>(Root, "GroupDot");
            _groupState = Ui.Find<TextBlock>(Root, "GroupState");
            _groupHint = Ui.Find<TextBlock>(Root, "GroupHint");
            _groupInfo = Ui.Find<FrameworkElement>(Root, "GroupInfo");
            _groupIp = Ui.Find<TextBlock>(Root, "GroupIp");
            _copyGroupIp = Ui.Find<Button>(Root, "CopyGroupIp");
            _peerDots = Ui.Find<StackPanel>(Root, "PeerDots");
            _peersText = Ui.Find<TextBlock>(Root, "PeersText");
            _netHint = Ui.Find<TextBlock>(Root, "NetHint");
            _codeRow = Ui.Find<FrameworkElement>(Root, "CodeRow");
            _codeText = Ui.Find<TextBlock>(Root, "CodeText");
            _copyCode = Ui.Find<Button>(Root, "CopyCode");
            _copyCodeText = Ui.Find<TextBlock>(Root, "CopyCodeText");
            _codeEntry = Ui.Find<FrameworkElement>(Root, "CodeEntry");
            _codeBox = Ui.Find<TextBox>(Root, "CodeBox");
            _codeJoin = Ui.Find<Button>(Root, "CodeJoin");
            _netActions = Ui.Find<WrapPanel>(Root, "NetActions");
            _ipRow = Ui.Find<FrameworkElement>(Root, "IpRow");
            _myIp = Ui.Find<TextBlock>(Root, "MyIp");
            _copyIp = Ui.Find<Button>(Root, "CopyIp");
            _copyIpText = Ui.Find<TextBlock>(Root, "CopyIpText");
            _ipHint = Ui.Find<TextBlock>(Root, "IpHint");

            _resumeBtn.Click += delegate { _view.Do("OpenRoomForResume", delegate { _app.OpenRoomForResume(); }); };
            _netPick = Ui.Find<ComboBox>(Root, "NetPick"); _createNet = Ui.Find<TextBlock>(Root, "CreateNet");
            _netPick.SelectionChanged += delegate
            {
                ComboBoxItem it = _netPick.SelectedItem as ComboBoxItem; if (_updating || it == null) return;
                string id = it.Uid; _view.Do("SetAdapter " + (id == "*" ? "tất cả" : "một mạng"), delegate { _app.SetAdapter(id); });
            };
            _refresh.Click += delegate { _view.Do("RefreshRooms", delegate { _app.RefreshRooms(); }); };
            _emptyAction.Click += delegate { if (_emptyClick != null) _emptyClick(); };
            _roomName.TextChanged += delegate { if (!_updating) _roomNameTouched = true; };
            _roomName.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Enter) { CreateRoom(); e.Handled = true; } };
            _create.Click += delegate { CreateRoom(); };
            _ip.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Enter) { JoinByIp(); e.Handled = true; } };
            _ip.TextChanged += delegate { Ui.Show(_ipError, false); };
            _joinIp.Click += delegate { JoinByIp(); };
            _copyIp.Click += delegate { if (_s != null) _view.CopyText(_myIp.Text, _copyIpText); };
            _copyCode.Click += delegate { _view.CopyText(_codeText.Text, _copyCodeText); };
            _codeBox.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Enter) { JoinGroup(); e.Handled = true; } };
            _codeJoin.Click += delegate { JoinGroup(); };
            _copyGroupIp.Click += delegate
            {
                if (_view.Live) { try { Clipboard.SetDataObject(_groupIp.Text, true); } catch { } }
                _view.Notice("Đã chép địa chỉ " + _groupIp.Text + ".", CheckLevel.Ok);
            };
        }

        string DefaultRoomName(AppState s)
        {
            string nick = s.Settings != null ? s.Settings.Nickname : null;
            return string.IsNullOrEmpty(nick) ? Lang.T("Phòng Đế Chế") : Lang.T("Phòng của " + nick);
        }

        void CreateRoom()
        {
            if (_s == null) return;
            string name = _roomName.Text.Trim();
            if (name.Length == 0) name = DefaultRoomName(_s);
            _view.Do("CreateRoom", delegate { _app.CreateRoom(name); });
        }

        void JoinByIp()
        {
            string t = _ip.Text.Trim();
            string problem = CheckAddress(t);
            if (problem != null)
            {
                _ipError.Text = Lang.T(problem);
                Ui.Show(_ipError, true);
                return;
            }
            _view.Do("JoinByIp " + t, delegate { _app.JoinByIp(t); });
        }

        /// <summary>null = looks like an address ("26.1.2.3", "26.1.2.3:47800" or a PC name).</summary>
        internal static string CheckAddress(string t)
        {
            if (string.IsNullOrEmpty(t)) return "Hãy nhập địa chỉ chủ phòng gửi cho bạn, ví dụ 26.113.42.7.";
            string host = t;
            int colon = t.LastIndexOf(':');
            if (colon > 0)
            {
                int port;
                if (!int.TryParse(t.Substring(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out port) || port < 1 || port > 65535)
                    return "Số sau dấu hai chấm chưa đúng. Ví dụ đúng: 26.113.42.7 hoặc 26.113.42.7:47800.";
                host = t.Substring(0, colon);
            }
            bool digitsOnly = true;
            foreach (char c in host)
            {
                if (char.IsDigit(c) || c == '.') continue;
                digitsOnly = false;
                if (!(char.IsLetterOrDigit(c) || c == '-' || c == '_')) return "Địa chỉ có ký tự lạ. Ví dụ đúng: 26.113.42.7.";
            }
            if (digitsOnly)
            {
                string[] parts = host.Split('.');
                if (parts.Length != 4) return "Địa chỉ phải có 4 nhóm số, ví dụ 26.113.42.7.";
                foreach (string p in parts)
                {
                    int n;
                    if (p.Length == 0 || p.Length > 3 || !int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out n) || n > 255)
                        return "Mỗi nhóm số phải từ 0 đến 255, ví dụ 26.113.42.7.";
                }
            }
            return null;
        }

        void JoinGroup()
        {
            IAppVlan v = _app as IAppVlan;
            string code = _codeBox.Text.Trim();
            if (v == null) return;
            if (code.Length == 0) { _view.Notice("Hãy nhập mã nhóm bạn bè gửi cho bạn.", CheckLevel.Warn); return; }
            _enterCode = false;
            _view.Do("SetGroupCode", delegate { v.SetGroupCode(code); });
            _codeBox.Text = "";
        }

        public void Update(AppState s, bool entering)
        {
            _s = s;
            _updating = true;
            try
            {
                if (entering) { Ui.Show(_ipError, false); _enterCode = false; }
                if (!_roomNameTouched && !_roomName.IsKeyboardFocusWithin)
                {
                    string def = DefaultRoomName(s);
                    if (_roomName.Text != def) _roomName.Text = def;
                }
                UpdateResume(s);
                UpdateRooms(s);
                UpdateNet(s);
            }
            finally { _updating = false; }
        }

        void UpdateResume(AppState s)
        {
            SaveInfo r = s.Resume;
            Ui.Show(_resume, r != null);
            if (r == null) return;
            string clock = Ui.Clock(r.WorldTimeMs);
            string room = r.Match != null && !string.IsNullOrEmpty(r.Match.RoomName) ? r.Match.RoomName : "Trận chưa xong";
            _resumeTitle.Text = Lang.T(room + ", dừng ở phút " + clock);
            string names = r.Match != null ? Ui.Names(r.Match.Players, 4) : "";
            string line = "Lưu lúc " + Ui.When(r.WrittenUtc, _view.Now());
            if (names.Length > 0) line += "  ·  " + names;
            _resumeLine.Text = Lang.T(line);
            _resumeBtnText.Text = Lang.T("Mở phòng chơi tiếp từ " + clock);
        }

        void UpdateRooms(AppState s)
        {
            List<RoomInfo> list = s.Rooms ?? new List<RoomInfo>();
            Ui.Show(_roomsSpin, s.RoomsBusy);
            _roomsCount.Text = Lang.T(s.RoomsBusy ? "đang tìm…" : (list.Count == 0 ? "" : list.Count + " phòng"));
            bool empty = list.Count == 0;
            Ui.Show(_empty, empty);
            Ui.Show(_roomsScroll, !empty);
            if (empty) UpdateEmpty(s);

            // keep the rows that are still there, so the mouse and the keyboard stay where they are
            List<string> keys = new List<string>();
            int index = 0;
            foreach (RoomInfo r in list)
            {
                string key = !string.IsNullOrEmpty(r.RoomId) ? r.RoomId : (r.HostIp + ":" + r.Port);
                if (keys.Contains(key)) continue;
                keys.Add(key);
                RoomRow row;
                if (!_rows.TryGetValue(key, out row))
                {
                    row = new RoomRow(this);
                    _rows[key] = row;
                }
                AdapterInfo on = s.AllNets && s.Adapters != null && s.Adapters.Count > 1 ? NetSummaryOf.Of(s.Adapters, r.HostIp) : null; row.Update(r, on == null || on.Id == s.AdapterId ? null : NetSummary.Kind(s, on));
                int at = _rooms.Children.IndexOf(row.Root);
                if (at != index)
                {
                    if (at >= 0) _rooms.Children.RemoveAt(at);
                    _rooms.Children.Insert(index, row.Root);
                }
                index++;
            }
            List<string> gone = new List<string>();
            foreach (KeyValuePair<string, RoomRow> kv in _rows) if (!keys.Contains(kv.Key)) gone.Add(kv.Key);
            foreach (string k in gone) { _rooms.Children.Remove(_rows[k].Root); _rows.Remove(k); }
        }

        void UpdateEmpty(AppState s)
        {
            NetSummary n = NetSummary.From(s);
            _emptyClick = null;
            string action = null;
            if (s.RoomsBusy)
            {
                _emptyTitle.Text = Lang.T("Đang tìm phòng…");
                _emptyText.Text = Lang.T("Chờ vài giây. Phòng của bạn bè cùng mạng sẽ tự hiện ra ở đây.");
            }
            else if (n.Level == CheckLevel.Ok)
            {
                _emptyTitle.Text = Lang.T("Chưa có ai mở phòng");
                _emptyText.Text = Lang.T("Bạn tạo phòng ở bên phải, anh em cùng mạng sẽ thấy ngay. Nếu có người đã mở phòng mà ở đây không hiện, xin địa chỉ của chủ phòng rồi nhập vào ô «Vào bằng địa chỉ».");
            }
            else if (n.Adapter == null)
            {
                _emptyTitle.Text = Lang.T("Máy chưa có mạng");
                _emptyText.Text = Lang.T("Không thấy kết nối mạng nào nên không tìm được phòng. Kiểm tra dây mạng hoặc Wi-Fi rồi bấm «Tìm lại».");
            }
            else
            {
                _emptyTitle.Text = Lang.T("Chưa thấy phòng nào");
                _emptyText.Text = Lang.T(n.Hint + " Sau đó bấm «Tìm lại».");
                action = "Mở Cài đặt để chọn mạng";
                _emptyClick = delegate { _view.Do("OpenSetup", delegate { _app.OpenSetup(); }); };
            }
            bool call = !s.RoomsBusy && n.Level == CheckLevel.Ok && s.InviteAsk == null;           // everything is fine, only nobody has begun; not twice while he stands on an invitation
            Decorator man = Ui.Find<Decorator>(Root, "EmptyCallerPlace"); if (call && man.Child == null) man.Child = Festive.Caller("Tạo phòng đi anh em!", 132);
            Ui.Show(Ui.Find<FrameworkElement>(Root, "EmptyCaller"), call); Ui.Show(Ui.Find<FrameworkElement>(Root, "EmptyCamp"), !call);
            Ui.Show(_emptyAction, action != null);
            if (action != null) _emptyAction.Content = Lang.T(action);
        }

        // ------------------------------------------------------------------ the network and the group
        void UpdateNet(AppState s)
        {
            NetSummary n = NetSummary.From(s);
            VlanState v = s.Vlan;
            IAppVlan vapp = _app as IAppVlan;
            bool card = v != null && vapp != null;
            string ip = !string.IsNullOrEmpty(s.MyIp) ? s.MyIp : (n.Adapter != null ? n.Adapter.Ip : null);
            bool ready = card && v.Phase == VlanPhase.Ready && !string.IsNullOrEmpty(v.Ip);
            bool groupInUse = ready && (string.IsNullOrEmpty(ip) || ip == v.Ip);

            // the network line: not needed while the group is the network
            Ui.Show(_netBox, !groupInUse);
            string title = n.Title, hint = n.Hint;
            CheckLevel level = n.Level;
            if (card && !ready && n.Level != CheckLevel.Ok && n.Adapter != null)
            {
                title = "Đang dùng " + n.Adapter.Kind;
                hint = "Chỉ máy trong cùng nhà hoặc cùng quán thấy nhau. Anh em ở nơi khác thì dùng nhóm ở dưới.";
            }
            _netDot.Fill = Ui.B(level == CheckLevel.Ok ? "Ok" : (level == CheckLevel.Warn ? "Warn" : "Bad"));
            Ui.SetText(_netTitle, title);
            NetSummary.Fill(_netPick, s, ref _netSig, false); _netPick.IsEnabled = _netPick.Items.Count > 0;
            bool many = s.AllNets && n.Adapter != null && s.Adapters != null && s.Adapters.Count > 1; Ui.Show(_createNet, many);
            if (many) Ui.SetText(_createNet, "Phòng mở trên: " + NetSummary.Kind(s, n.Adapter) + ". Muốn mở trên mạng khác thì chọn mạng đó ở bên trái.");
            Ui.SetText(_netHint, hint);

            Ui.Show(_groupCard, card);
            if (card) UpdateGroup(s, v, vapp);

            bool showIp = !string.IsNullOrEmpty(ip) && !groupInUse;
            Ui.Show(_ipRow, showIp);
            Ui.Show(_ipHint, showIp);
            Ui.SetText(_myIp, ip);
        }

        void UpdateGroup(AppState s, VlanState v, IAppVlan vapp)
        {
            string key; bool spin;
            Ui.SetText(_groupState, VlanUi.StateWord(v, out key, out spin));
            _groupState.Foreground = Ui.B(key);
            _groupDot.Fill = Ui.B(key);
            Ui.Show(_groupSpin, spin);
            Ui.Show(_groupDot, !spin);

            bool hasCode = !string.IsNullOrEmpty(v.GroupCode);
            bool joined = v.Phase == VlanPhase.Ready || v.Phase == VlanPhase.Connecting;
            bool showCode = hasCode && (joined || v.Phase == VlanPhase.Failed || v.Phase == VlanPhase.ServiceDown);
            Ui.Show(_codeRow, showCode);
            if (showCode) Ui.SetRaw(_codeText, v.GroupCode);
            _codeText.Opacity = v.Phase == VlanPhase.Ready ? 1 : 0.6;

            int peers = v.Peers != null ? v.Peers.Count : 0;
            string hint = VlanUi.Hint(v);
            Ui.SetText(_groupHint, hint);
            Ui.Show(_groupHint, !string.IsNullOrEmpty(hint));
            _groupHint.Foreground = Ui.B(v.Phase == VlanPhase.Failed || v.Phase == VlanPhase.ServiceDown ? "Ink" : "Ink2");

            UpdateSteps(v);
            bool ready = v.Phase == VlanPhase.Ready && !string.IsNullOrEmpty(v.Ip);
            Ui.Show(_groupInfo, ready);
            if (ready)
            {
                Ui.SetText(_groupIp, v.Ip);
                Ui.SetText(_peersText, VlanUi.PeersText(v));
                string sigP = "";
                if (v.Peers != null) foreach (VlanPeer p in v.Peers) sigP += p.Direct ? "d" : "r";
                UpdatePeople(s);
                if (sigP != _peerSig)
                {
                    _peerSig = sigP;
                    _peerDots.Children.Clear();
                    for (int i = 0; i < sigP.Length && i < 7; i++)
                    {
                        Ellipse e = new Ellipse();
                        e.Width = 8; e.Height = 8; e.Margin = new Thickness(0, 0, 3, 0);
                        e.Fill = Ui.B(sigP[i] == 'd' ? "Ok" : "Warn");
                        _peerDots.Children.Add(e);
                    }
                    Ui.Show(_peerDots, sigP.Length > 0);
                }
            }

            bool canEnter = v.Phase == VlanPhase.NoGroup || v.Phase == VlanPhase.Failed || joined;
            if (!canEnter) _enterCode = false;
            Ui.Show(_codeEntry, _enterCode);

            string sig = v.Phase + "|" + _enterCode + "|" + hasCode;
            if (sig == _actionsSig) return;
            _actionsSig = sig;
            _netActions.Children.Clear();
            Action newGroup = delegate
            {
                Action go = delegate { _enterCode = false; _view.Do("NewGroup", delegate { vapp.NewGroup(); }); };
                VlanState cur = _s != null ? _s.Vlan : null;
                if (cur != null && !string.IsNullOrEmpty(cur.GroupCode))
                    _view.Ask("Tạo nhóm mới?", "Máy bạn sẽ rời nhóm " + cur.GroupCode + " và nhận một mã mới. Anh em phải nhập mã mới thì mới thấy nhau.", "Tạo nhóm mới", "Thôi", go);
                else go();
            };
            Action enter = delegate { _enterCode = true; if (_s != null) UpdateNet(_s); if (_view.Live) _codeBox.Focus(); };
            if (_enterCode)
            {
                AddAction("Thôi", "BtnGhost", delegate { _enterCode = false; _codeBox.Text = ""; if (_s != null) UpdateNet(_s); });
            }
            else if (v.Phase == VlanPhase.NotInstalled)
                AddAction("Cài mạng của nhóm", "BtnPrimary", delegate { _view.Do("InstallVlan", delegate { vapp.InstallVlan(); }); });
            else if (v.Phase == VlanPhase.ServiceDown)
                AddAction("Thử lại", "Btn", delegate { _view.Do("ReconnectVlan", delegate { vapp.ReconnectVlan(); }); });
            else if (v.Phase == VlanPhase.Failed)
            {
                AddAction("Thử lại", "Btn", delegate { _view.Do("ReconnectVlan", delegate { vapp.ReconnectVlan(); }); });
                AddAction("Nhập mã nhóm", "BtnGhost", enter);
            }
            else if (v.Phase == VlanPhase.NoGroup)
            {
                AddAction("Tạo nhóm mới", "BtnPrimary", newGroup);
                AddAction("Nhập mã nhóm", "Btn", enter);
            }
            else if (joined)
            {
                AddAction("Nhập mã nhóm", "BtnGhost", enter);
                AddAction("Tạo nhóm mới", "BtnGhost", newGroup);
            }
            Ui.Show(_netActions, _netActions.Children.Count > 0);
        }

        DispatcherTimer _stepTimer; VlanState _stepOf;

        /// <summary>This page is replaced by a new one (other language).</summary>
        public void Stop() { if (_stepTimer != null) _stepTimer.Stop(); }
        /// <summary>While the PC gets into a group: a bar per step, the step in words, and the time, which goes on by itself.</summary>
        void UpdateSteps(VlanState v)
        {
            bool on = v.Phase == VlanPhase.Connecting && v.Step != VlanStep.None; _stepOf = on ? v : null;
            Ui.Show(Ui.Find<FrameworkElement>(Root, "GroupSteps"), on);
            if (!on) { if (_stepTimer != null) _stepTimer.Stop(); return; }
            int now, all; Ui.SetText(Ui.Find<TextBlock>(Root, "GroupStep"), VlanUi.StepText(v, out now, out all));
            UniformGrid bars = Ui.Find<UniformGrid>(Root, "GroupBars");
            if (bars.Children.Count != all) { bars.Children.Clear(); for (int i = 0; i < all; i++) bars.Children.Add(new Border { CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 4, 0) }); }
            for (int i = 0; i < all; i++) { Border b = (Border)bars.Children[i]; b.Background = Ui.B(i + 1 < now ? "Ok" : i + 1 == now ? "Bronze" : "Line2"); }
            StepTime();
            if (!_view.Live) return;
            if (_stepTimer == null) { _stepTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) }; _stepTimer.Tick += delegate { StepTime(); }; }
            _stepTimer.Start();
        }
        void StepTime() { if (_stepOf != null) Ui.SetText(Ui.Find<TextBlock>(Root, "GroupTime"), VlanUi.TimeText(_stepOf, _view.Live ? DateTime.UtcNow : _stepOf.SinceUtc.AddSeconds(35))); }

        string _peopleSig;
        /// <summary>Everybody who has the client open, by the name he plays with.</summary>
        void UpdatePeople(AppState s)
        {
            string sig = ""; foreach (Person p in s.People) sig += p.Id + p.Nickname + p.State + p.RoomName + ";"; sig += "|" + string.Join(";", s.Quiet.ToArray()) + s.Quiet.Count; if (sig == _peopleSig) return;
            _peopleSig = sig; StackPanel box = Ui.Find<StackPanel>(Root, "People"); box.Children.Clear();
            for (int i = 0; i < s.People.Count && i < 8; i++)
            {
                Person p = s.People[i];
                PersonLine(box, p.Nickname, Ui.PersonText(p), p.State == PersonState.Free ? "Ok" : p.State == PersonState.Busy ? "Ink3" : "Warn", "Ink");
            }
            if (s.People.Count > 8) box.Children.Add(new TextBlock { Text = Lang.T("và " + (s.People.Count - 8) + " người nữa"), Style = Ui.S("Small"), Margin = new Thickness(16, 4, 0, 0) });
            // the other PCs of the group: on, but their players are not in HLTPlay
            int unknown = 0, room = 8 - Math.Min(8, s.People.Count);
            foreach (string q in s.Quiet) if (q.Length > 0 && room-- > 0) PersonLine(box, q, "chưa vào HLTPlay", "Line2", "Ink3"); else unknown++;
            if (unknown > 0) PersonLine(box, Lang.T(unknown + " máy khác"), "chưa vào HLTPlay", "Line2", "Ink3");
        }

        static void PersonLine(StackPanel box, string name, string state, string dot, string ink)
        {
            DockPanel d = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
            Ellipse e = new Ellipse { Width = 8, Height = 8, Margin = new Thickness(0, 1, 8, 0), VerticalAlignment = VerticalAlignment.Center, Fill = Ui.B(dot) };
            TextBlock st = new TextBlock { Text = Lang.T(state), Style = Ui.S("Small"), MaxWidth = 150, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            TextBlock n = new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Foreground = Ui.B(ink) };
            DockPanel.SetDock(e, Dock.Left); DockPanel.SetDock(st, Dock.Right); d.Children.Add(e); d.Children.Add(st); d.Children.Add(n); box.Children.Add(d);
        }

        void AddAction(string text, string style, Action click)
        {
            Button b = new Button();
            b.Style = Ui.S(style);
            b.Content = Lang.T(text);
            bool ghost = style == "BtnGhost";
            b.Height = ghost ? 26 : 32;
            if (ghost) { b.Foreground = Ui.B("Bronze"); b.Margin = new Thickness(_netActions.Children.Count == 0 ? -10 : 0, 0, 2, 0); }
            else b.Margin = new Thickness(0, 0, 8, 0);
            b.Click += delegate { click(); };
            _netActions.Children.Add(b);
        }

        // ------------------------------------------------------------------ one room of the list
        sealed class RoomRow
        {
            public readonly Button Root;
            readonly HomePage _page;
            readonly Border _tile, _kind;
            readonly Path _icon;
            readonly TextBlock _name, _sub, _kindText, _players, _phase, _mode, _ping;
            RoomInfo _info;

            public RoomRow(HomePage page)
            {
                _page = page;
                Root = new Button();
                Root.Style = Ui.S("BtnRow");
                Root.Margin = new Thickness(0, 0, 0, 8);
                Grid g = new Grid();
                g.Height = 62;
                for (int i = 0; i < 5; i++) g.ColumnDefinitions.Add(new ColumnDefinition());
                g.ColumnDefinitions[0].Width = GridLength.Auto;
                g.ColumnDefinitions[1].Width = new GridLength(1, GridUnitType.Star);
                g.ColumnDefinitions[2].Width = new GridLength(150);
                g.ColumnDefinitions[3].Width = new GridLength(62);
                g.ColumnDefinitions[4].Width = new GridLength(64);

                _tile = new Border();
                _tile.Width = 40; _tile.Height = 40;
                _tile.CornerRadius = new CornerRadius(3);
                _tile.BorderThickness = new Thickness(1);
                _tile.Margin = new Thickness(11, 0, 13, 0);
                _icon = new Path();
                _icon.Width = 22; _icon.Height = 22; _icon.Stretch = Stretch.Uniform;
                _tile.Child = _icon;
                g.Children.Add(_tile);

                StackPanel mid = new StackPanel();
                mid.VerticalAlignment = VerticalAlignment.Center;
                _name = new TextBlock();
                _name.FontSize = 15; _name.FontWeight = FontWeights.SemiBold;
                _name.TextTrimming = TextTrimming.CharacterEllipsis;
                _name.Foreground = Ui.B("Ink");
                mid.Children.Add(_name);
                DockPanel subRow = new DockPanel();
                subRow.Margin = new Thickness(0, 3, 0, 0);
                subRow.LastChildFill = true;
                _kind = new Border();
                _kind.CornerRadius = new CornerRadius(2);
                _kind.BorderThickness = new Thickness(1);
                _kind.Padding = new Thickness(4, 0, 4, 1);
                _kind.Margin = new Thickness(0, 0, 7, 0);
                _kind.VerticalAlignment = VerticalAlignment.Center;
                _kindText = new TextBlock();
                _kindText.FontSize = 10.5; _kindText.FontWeight = FontWeights.SemiBold;
                _kind.Child = _kindText;
                DockPanel.SetDock(_kind, Dock.Left);
                subRow.Children.Add(_kind);
                _sub = new TextBlock();
                _sub.FontSize = 12; _sub.Foreground = Ui.B("Ink2");
                _sub.TextTrimming = TextTrimming.CharacterEllipsis;
                subRow.Children.Add(_sub);
                mid.Children.Add(subRow);
                Grid.SetColumn(mid, 1);
                g.Children.Add(mid);

                StackPanel st = new StackPanel();
                st.VerticalAlignment = VerticalAlignment.Center;
                st.Margin = new Thickness(12, 0, 0, 0);
                _mode = new TextBlock();
                _mode.FontSize = 13; _mode.FontWeight = FontWeights.SemiBold;
                st.Children.Add(_mode);
                _phase = new TextBlock();
                _phase.FontSize = 12; _phase.Margin = new Thickness(0, 3, 0, 0);
                st.Children.Add(_phase);
                Grid.SetColumn(st, 2);
                g.Children.Add(st);

                StackPanel pl = new StackPanel();
                pl.VerticalAlignment = VerticalAlignment.Center;
                _players = new TextBlock();
                _players.Style = Ui.S("Clock");
                _players.FontSize = 18;
                _players.HorizontalAlignment = HorizontalAlignment.Center;
                pl.Children.Add(_players);
                TextBlock plLabel = new TextBlock();
                plLabel.Text = Lang.T("người");
                plLabel.FontSize = 11; plLabel.Foreground = Ui.B("Ink3");
                plLabel.HorizontalAlignment = HorizontalAlignment.Center;
                plLabel.Margin = new Thickness(0, -1, 0, 0);
                pl.Children.Add(plLabel);
                Grid.SetColumn(pl, 3);
                g.Children.Add(pl);

                _ping = new TextBlock();
                _ping.FontSize = 12;
                _ping.VerticalAlignment = VerticalAlignment.Center;
                _ping.HorizontalAlignment = HorizontalAlignment.Right;
                _ping.Margin = new Thickness(0, 0, 14, 0);
                Grid.SetColumn(_ping, 4);
                g.Children.Add(_ping);

                Root.Content = g;
                Root.Click += delegate
                {
                    RoomInfo r = _info;
                    if (r != null) _page._view.Do("JoinRoom " + r.Name, delegate { _page._app.JoinRoom(r); });
                };
            }

            public void Update(RoomInfo r, string net)
            {
                _info = r;
                bool load = r.Mode == MatchMode.Load;
                string c = load ? "Load" : "New";
                _tile.Background = Ui.B(c + "Tint");
                _tile.BorderBrush = Ui.B(c + "Line");
                _icon.Data = Ui.G(load ? "IcHourglass" : "IcSun");
                _icon.Fill = Ui.B(c);
                Ui.SetText(_name, string.IsNullOrEmpty(r.Name) ? "Phòng không tên" : r.Name);
                bool hd = r.HostKind == GameKind.HD;
                _kindText.Text = Lang.T(Ui.KindText(r.HostKind));
                _kindText.Foreground = Ui.B(hd ? "Bronze" : "Ink");
                _kind.BorderBrush = Ui.B(hd ? "BronzeDim" : "Line2");
                _kind.Background = hd ? Brushes.Transparent : Ui.B("Bg3");
                Ui.Show(_kind, r.HostKind != GameKind.Unknown);
                Ui.SetText(_sub, "Chủ phòng " + (r.HostName ?? "?") + (net == null ? "" : "  ·  " + net) + "  ·  " + Ui.GroupName(r.DataGroup));
                Ui.SetText(_mode, load ? "Chơi tiếp trận cũ" : "Trận mới");
                _mode.Foreground = Ui.B(c);
                string phase = Ui.PhaseText(r.Phase);
                bool full = r.MaxPlayers > 0 && r.Players >= r.MaxPlayers;
                if (r.Phase == RoomPhase.Waiting && full) phase = "Đã đủ người";
                Ui.SetText(_phase, phase);
                _phase.Foreground = Ui.B(r.Phase == RoomPhase.Waiting ? (full ? "Ink3" : "Ok") : (r.Phase == RoomPhase.Interrupted ? "Warn" : "Ink2"));
                Ui.SetText(_players, r.Players + "/" + (r.MaxPlayers > 0 ? r.MaxPlayers : 8));
                Ui.SetText(_ping, r.PingMs >= 0 ? r.PingMs + " ms" : "");
                _ping.Foreground = Ui.B(r.PingMs < 0 ? "Ink3" : (r.PingMs <= 80 ? "Ok" : (r.PingMs <= 180 ? "Warn" : "Bad")));
                Root.ToolTip = Lang.T(r.Phase == RoomPhase.Waiting
                    ? "Bấm để vào phòng này"
                    : "Phòng đang có trận. Bấm để vào lại nếu bạn vừa bị rớt khỏi phòng này.");
            }
        }
    }
}
