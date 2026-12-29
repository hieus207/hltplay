// RoomPage.cs : the room: seats, kind of match (NEW = terracotta + sun, CONTINUED = lapis + hourglass), chat,
// what every PC is doing while a match is prepared or runs, and the way back after somebody dropped.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Shapes;

namespace DeCheLan
{
    internal sealed class RoomPage
    {
        public readonly Grid Root;
        readonly MainView _view;
        readonly IApp _app;

        readonly Border _head, _headStripe, _modeBadge, _prepPanel, _playPanel, _intPanel, _modeCard, _wait;
        readonly Button _leave, _showGame, _pause, _saveNow, _start, _chatSend;
        readonly RadioButton _modeNew, _modeLoad;
        readonly FrameworkElement _modeSwitch, _newInfo, _loadInfo, _groupBox, _chatEmpty;
        readonly Control _prepSpin;
        readonly TextBlock _roomName, _roomSub, _modeBadgeText, _prepTitle, _prepText, _playClock, _playState, _playSave, _playNote;
        readonly TextBlock _intTitle, _intWho, _intSave, _seatCount, _groupText, _loadTitle, _loadClock, _loadLine1, _loadLine2, _loadNote;
        readonly TextBlock _pauseText, _hint, _startText, _waitText, _waitSub;
        readonly Path _modeBadgeIcon, _playIcon, _intSaveIcon, _pauseIcon, _hintIcon, _startIcon, _waitIcon;
        readonly StackPanel _problems, _chat;
        readonly UniformGrid _seatsGrid;
        readonly ComboBox _groupPick, _savePick;
        readonly ScrollViewer _chatScroll;
        readonly TextBox _chatBox;
        readonly ColumnDefinition _sideCol;
        readonly SeatView[] _seats = new SeatView[8];
        readonly FrameworkElement _teams, _moveHint;
        readonly FrameworkElement _invite, _inviteCodeBox; readonly TextBlock _inviteCode, _inviteIp, _inviteNote;

        AppState _s;
        bool _updating;
        string _groupSig, _saveSig, _problemSig, _roomId;
        readonly List<string> _chatKeys = new List<string>();
        Action _startAction;

        public RoomPage(MainView view)
        {
            _view = view;
            _app = view.App;
            Root = (Grid)Ui.LoadXaml("Room.xaml");
            _head = F<Border>("Head"); _headStripe = F<Border>("HeadStripe");
            _leave = F<Button>("Leave"); _roomName = F<TextBlock>("RoomName"); _roomSub = F<TextBlock>("RoomSub");
            _modeSwitch = F<FrameworkElement>("ModeSwitch"); _modeNew = F<RadioButton>("ModeNew"); _modeLoad = F<RadioButton>("ModeLoad");
            _modeBadge = F<Border>("ModeBadge"); _modeBadgeIcon = F<Path>("ModeBadgeIcon"); _modeBadgeText = F<TextBlock>("ModeBadgeText");
            _sideCol = (ColumnDefinition)Root.FindName("SideCol");
            _prepPanel = F<Border>("PrepPanel"); _prepSpin = F<Control>("PrepSpin"); _prepTitle = F<TextBlock>("PrepTitle"); _prepText = F<TextBlock>("PrepText");
            _playPanel = F<Border>("PlayPanel"); _playClock = F<TextBlock>("PlayClock"); _playIcon = F<Path>("PlayIcon");
            _playState = F<TextBlock>("PlayState"); _playSave = F<TextBlock>("PlaySave"); _playNote = F<TextBlock>("PlayNote");
            _intPanel = F<Border>("IntPanel"); _intTitle = F<TextBlock>("IntTitle"); _intWho = F<TextBlock>("IntWho");
            _intSaveIcon = F<Path>("IntSaveIcon"); _intSave = F<TextBlock>("IntSave");
            _problems = F<StackPanel>("Problems"); _seatCount = F<TextBlock>("SeatCount");
            _groupBox = F<FrameworkElement>("GroupBox"); _groupPick = F<ComboBox>("GroupPick"); _groupText = F<TextBlock>("GroupText");
            _seatsGrid = F<UniformGrid>("Seats"); _teams = F<FrameworkElement>("Teams"); _moveHint = F<FrameworkElement>("MoveHint");
            _invite = F<FrameworkElement>("Invite"); _inviteCodeBox = F<FrameworkElement>("InviteCodeBox");
            _inviteCode = F<TextBlock>("InviteCode"); _inviteIp = F<TextBlock>("InviteIp"); _inviteNote = F<TextBlock>("InviteNote");
            F<Button>("OpenInvite").Click += delegate { OpenInvite(true); }; F<Button>("CloseInvite").Click += delegate { OpenInvite(false); };
            FrameworkElement list = F<FrameworkElement>("InviteList");
            list.PreviewKeyDown += delegate(object o, KeyEventArgs e) { if (e.Key == Key.Escape) { OpenInvite(false); e.Handled = true; } };
            list.MouseLeftButtonDown += delegate(object o, MouseButtonEventArgs e) { if (e.OriginalSource == list) OpenInvite(false); };      // beside the card
            _map = new NetMap(F<Canvas>("MapBoard"), F<TextBlock>("MapSay"), F<TextBlock>("MapHint"), F<Border>("MapPair"), F<StackPanel>("MapPairBox"),
                delegate(string a, string b, string over) { IAppLinks app = _app as IAppLinks; if (app != null) _view.Do("SetDetour " + (over ?? "-"), delegate { app.SetDetour(a, b, over); }); }); NetMap.Legend(F<Panel>("MapLegend"));
            F<Button>("OpenMap").Click += delegate { OpenMap(true); }; F<Button>("CloseMap").Click += delegate { OpenMap(false); }; F<Button>("MapLogBtn").Click += delegate { ShowDiary(!_diary); };
            FrameworkElement sheet = F<FrameworkElement>("MapSheet");
            sheet.PreviewKeyDown += delegate(object o, KeyEventArgs e) { if (e.Key == Key.Escape) { OpenMap(false); e.Handled = true; } };
            sheet.MouseLeftButtonDown += delegate(object o, MouseButtonEventArgs e) { if (e.OriginalSource == sheet) OpenMap(false); };
            F<Button>("CopyInviteCode").Click += delegate { _view.CopyText(_inviteCode.Text, F<Path>("CopyInviteCodeIcon")); };
            F<Button>("CopyInviteIp").Click += delegate { _view.CopyText(_inviteIp.Text, F<Path>("CopyInviteIpIcon")); };
            _modeCard = F<Border>("ModeCard"); _newInfo = F<FrameworkElement>("NewInfo"); _loadInfo = F<FrameworkElement>("LoadInfo");
            _loadTitle = F<TextBlock>("LoadTitle"); _loadClock = F<TextBlock>("LoadClock"); _loadLine1 = F<TextBlock>("LoadLine1");
            _loadLine2 = F<TextBlock>("LoadLine2"); _savePick = F<ComboBox>("SavePick"); _loadNote = F<TextBlock>("LoadNote");
            _chatScroll = F<ScrollViewer>("ChatScroll"); _chat = F<StackPanel>("Chat"); _chatEmpty = F<FrameworkElement>("ChatEmpty");
            _chatBox = F<TextBox>("ChatBox"); _chatSend = F<Button>("ChatSend");
            _showGame = F<Button>("ShowGame"); _pause = F<Button>("Pause"); _pauseIcon = F<Path>("PauseIcon"); _pauseText = F<TextBlock>("PauseText");
            _saveNow = F<Button>("SaveNow"); _hintIcon = F<Path>("HintIcon"); _hint = F<TextBlock>("Hint");
            _start = F<Button>("Start"); _startIcon = F<Path>("StartIcon"); _startText = F<TextBlock>("StartText");
            _wait = F<Border>("Wait"); _waitIcon = F<Path>("WaitIcon"); _waitText = F<TextBlock>("WaitText"); _waitSub = F<TextBlock>("WaitSub");

            for (int i = 0; i < 8; i++)
            {
                _seats[i] = new SeatView(this, i + 1);
                _seatsGrid.Children.Add(_seats[i].Root);
            }

            _leave.Click += delegate { Leave(); };
            _modeNew.Checked += delegate { if (!_updating) _view.Do("SetMode trận mới", delegate { _app.SetMode(MatchMode.New); }); };
            _modeLoad.Checked += delegate { if (!_updating) _view.Do("SetMode chơi tiếp", delegate { _app.SetMode(MatchMode.Load); }); };
            _groupPick.SelectionChanged += delegate
            {
                if (_updating) return;
                ComboBoxItem it = _groupPick.SelectedItem as ComboBoxItem;
                if (it != null) { string g = it.Uid; _view.Do("SetDataGroup " + g, delegate { _app.SetDataGroup(g); }); }
            };
            _savePick.SelectionChanged += delegate
            {
                if (_updating) return;
                ComboBoxItem it = _savePick.SelectedItem as ComboBoxItem;
                if (it != null) { string h = it.Uid; _view.Do("ChooseSave", delegate { _app.ChooseSave(h); }); }
            };
            _chatBox.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Enter) { SendChat(); e.Handled = true; } };
            _chatSend.Click += delegate { SendChat(); _chatBox.Focus(); };
            _showGame.Click += delegate { _view.Do("ShowGame", delegate { _app.ShowGame(); }); };
            _pause.Click += delegate
            {
                if (_s != null && _s.Room != null && _s.Room.Phase == RoomPhase.Interrupted) { _view.Do("PlayOnAfterDrop", delegate { _app.PlayOnAfterDrop(); }); return; }
                bool paused = _s != null && _s.Game != null && _s.Game.Phase == GamePhase.Paused;
                _view.Do("SetPaused " + !paused, delegate { _app.SetPaused(!paused); });
            };
            _saveNow.Click += delegate { _view.Do("SaveNow", delegate { _app.SaveNow(); }); };
            _start.Click += delegate { Action a = _startAction; if (a != null) a(); };
            F<ScrollViewer>("LeftScroll").SizeChanged += delegate { FitCaller(); }; ((FrameworkElement)F<ScrollViewer>("LeftScroll").Content).SizeChanged += delegate { FitCaller(); };
            Root.SizeChanged += delegate(object s, SizeChangedEventArgs e)
            {
                double w = e.NewSize.Width < 1040 ? 316 : 352;
                if (_sideCol != null && _sideCol.Width.Value != w)
                {
                    _sideCol.Width = new GridLength(w);
                    if (_s != null && _s.Room != null) Update(_s, false);
                }
            };
        }

        T F<T>(string name) where T : class { return Ui.Find<T>(Root, name); }

        void Leave()
        {
            if (_s == null) return;
            if (MainView.MatchRunning(_s))
            {
                bool host = _s.IsHost;
                _view.Ask("conguoi", "Rời phòng khi trận đang chạy?",
                    (_s.Room.Phase == RoomPhase.Playing && _s.Game != null && CoreUtil.IsInMatch(_s.Game.Phase)
                        ? "Tự rời giữa trận thì tính là thua: game của bạn bị đóng, trận kết thúc và đội bạn thua. Ai rớt mạng thì không bị tính."
                        : "Game của bạn sẽ bị đóng và trận dừng lại với cả phòng. Trận vẫn được lưu, sau này mở lại phòng là chơi tiếp được.")
                    + (host ? " Bạn đang là chủ phòng: người kế tiếp sẽ giữ phòng." : ""),
                    "Rời phòng", "Ở lại", delegate { _app.LeaveRoom(); });
            }
            else _view.Do("LeaveRoom", delegate { _app.LeaveRoom(); });
        }

        void SendChat()
        {
            string t = _chatBox.Text.Trim();
            if (t.Length == 0) return;
            _chatBox.Text = "";
            _view.Do("SendChat", delegate { _app.SendChat(t); });
        }

        static bool GameAlive(GamePhase g)
        {
            return g != GamePhase.None && g != GamePhase.Closed && g != GamePhase.Crashed && g != GamePhase.Finished && g != GamePhase.Failed;
        }

        static bool InMatch(GamePhase g) { return g == GamePhase.Playing || g == GamePhase.Paused; }

        static bool HasGroup(Member m, string group)
        {
            if (m.Status == null || m.Status.DataGroups == null || m.Status.DataGroups.Count == 0 || string.IsNullOrEmpty(group)) return true;   // not told yet
            return m.Status.DataGroups.Contains(group);
        }

        // ------------------------------------------------------------------ state -> picture
        public void Update(AppState s, bool entering)
        {
            RoomState r = s.Room;
            if (r == null) return;
            _s = s;
            _updating = true;
            try
            {
                bool host = s.IsHost;
                Member me = Ui.FindMember(r, s.MyId);
                Member hostM = Ui.FindMember(r, r.HostId);
                bool running = r.Phase == RoomPhase.Preparing || r.Phase == RoomPhase.Playing;
                MatchMode mode = running && r.Plan != null ? r.Plan.Mode : r.Mode;
                SaveInfo save = mode == MatchMode.Load ? (running && r.Plan != null && r.Plan.Save != null ? r.Plan.Save : r.Save) : null;
                bool resumeLook = r.Phase == RoomPhase.Interrupted && !Prepared(r, s) && s.ResumeSave != null;
                if (resumeLook) { mode = MatchMode.Load; save = s.ResumeSave; }
                bool load = mode == MatchMode.Load;
                string c = load ? "Load" : "New";
                bool canEdit = host && (r.Phase == RoomPhase.Waiting || (r.Phase == RoomPhase.Interrupted && !resumeLook));
                bool narrow = Root.ActualWidth > 0 && Root.ActualWidth < 1040;
                GameStatus game = s.Game ?? new GameStatus();
                string saveClock = save != null ? Ui.Clock(save.WorldTimeMs) : null;

                if (entering || _roomId != r.RoomId)
                {
                    _roomId = r.RoomId; OpenMap(false);
                    _chat.Children.Clear(); _chatKeys.Clear();
                    if (entering) _chatBox.Text = "";
                }

                // ---- head
                _head.Background = Ui.B(c + "Glow"); _head.BorderBrush = Ui.B(c + "Line"); _headStripe.Background = Ui.B(c);
                Ui.SetText(_roomName, string.IsNullOrEmpty(r.RoomName) ? "Phòng không tên" : r.RoomName);
                int online = 0;
                foreach (Member m in r.Members) if (m.Online) online++;
                Ui.SetText(_roomSub, "Chủ phòng " + (hostM != null ? hostM.Nickname : "?") + "  ·  " + r.Members.Count + "/8 người  ·  " + Ui.PhaseText(r.Phase));
                Ui.Show(_modeSwitch, canEdit);
                Ui.Show(_modeBadge, !canEdit);
                _modeNew.IsChecked = !load; _modeLoad.IsChecked = load;
                _modeBadge.Background = Ui.B(c + "Tint"); _modeBadge.BorderBrush = Ui.B(c + "Line");
                _modeBadgeIcon.Data = Ui.G(load ? "IcHourglass" : "IcSun"); _modeBadgeIcon.Fill = Ui.B(c);
                _modeBadgeText.Foreground = Ui.B(c);
                Ui.SetText(_modeBadgeText, load ? (saveClock != null ? "Chơi tiếp từ " + saveClock : "Chơi tiếp trận đã lưu") : "Trận mới");

                // ---- side card: what kind of match
                _modeCard.Background = Ui.B(c + "Tint"); _modeCard.BorderBrush = Ui.B(c + "Line");
                Ui.Show(_newInfo, !load); Ui.Show(_loadInfo, load);
                if (!load) Ui.SetText(F<TextBlock>("NewText"), NewText(r));
                if (load) UpdateLoadInfo(s, r, save, canEdit, host);

                // ---- panels of the phase
                Ui.Show(_prepPanel, r.Phase == RoomPhase.Preparing);
                Ui.Show(_playPanel, r.Phase == RoomPhase.Playing);
                Ui.Show(_intPanel, r.Phase == RoomPhase.Interrupted);
                UpdateCaller(s, r, load);
                if (r.Phase == RoomPhase.Preparing) UpdatePrep(r, load, c, saveClock);
                if (r.Phase == RoomPhase.Playing) UpdatePlay(r, game, load, c);
                int dropAt = game.DropAtMs;
                foreach (Member m in r.Members) if (m.Status != null && m.Status.DropAtMs > dropAt) dropAt = m.Status.DropAtMs;
                if (r.Phase == RoomPhase.Interrupted) UpdateInterrupted(s, r, dropAt, load, save);

                if (F<FrameworkElement>("MapSheet").Visibility == Visibility.Visible) { if (_diary) ShowDiary(true); else _map.Update(s); }
                bool choose = s.DetourAsk != null && s.DetourAsk.Pick; F<Button>("OpenMap").Style = Ui.S(choose ? "BtnPrimary" : "Btn"); Ui.SetText(F<TextBlock>("OpenMapText"), choose ? "Sơ đồ mạng: cần bạn chọn" : "Sơ đồ mạng");
                UpdateInvite(s, r);
                UpdateProblems(s, r, load && !resumeLook, save);

                // ---- seats
                Ui.SetText(_seatCount, r.Members.Count + "/8" + (online < r.Members.Count ? "  ·  " + (r.Members.Count - online) + " người mất kết nối" : ""));
                UpdateGroup(r, canEdit);
                Ui.Show(_moveHint, canEdit && (load || r.Phase == RoomPhase.Waiting)); Ui.SetText(F<TextBlock>("MoveHint"), load ? "Kéo người để đổi quân" : "Kéo người để đổi chỗ, vị trí 1 cầm key");
                Member[] bySeat = new Member[9];
                foreach (Member m in r.Members) if (m.Seat >= 1 && m.Seat <= 8 && bySeat[m.Seat] == null) bySeat[m.Seat] = m;
                SaveInfo from = !resumeLook ? save : r.Mode != MatchMode.Load ? null : r.Plan != null && r.Plan.Save != null ? r.Plan.Save : r.Save;      // interrupted: the seats show the match that was running
                SavePlayer[] places = load && from != null ? MatchRules.SavePlaces(from.Match) : null;       // a match that goes on: everybody at the place of his colour
                List<SavePlayer> t1, t2; Ui.Show(_teams, r.Mode != MatchMode.Load || (places != null && MatchRules.Sides(from.Match, out t1, out t2)));
                if (places != null)
                {
                    Member[] there = new Member[9]; List<Member> rest = new List<Member>();
                    foreach (Member m in r.Members)
                    {
                        int at = 0; for (int i = 1; i <= 8; i++) if (places[i] != null && m.SavePlayer == places[i].Number && there[i] == null) at = i;
                        if (at > 0) there[at] = m; else rest.Add(m);
                    }
                    foreach (Member m in rest)       // without a player: first to the places that stay empty anyway
                    {
                        int at = 0; for (int i = 8; i >= 1; i--) if (there[i] == null && (at == 0 || places[at] != null || places[i] == null)) at = i;
                        if (at > 0) there[at] = m;
                    }
                    bySeat = there;
                }
                for (int i = 0; i < 8; i++) _seats[i].Update(bySeat[i + 1], s, r, load, from, places, canEdit, narrow);

                UpdateChat(r, s, entering);
                UpdateBottom(s, r, me, game, host, load, c, save, saveClock);
            }
            finally { _updating = false; }
        }

        // ------------------------------------------------------------------ how friends get in
        /// <summary>The room is reached over the group: only then the code is of use to somebody.</summary>
        static bool OverGroup(AppState s)
        {
            VlanState v = s.Vlan;
            if (v == null || v.Phase != VlanPhase.Ready || string.IsNullOrEmpty(v.Ip) || string.IsNullOrEmpty(v.GroupCode) || s.RoomAddress == null) return false;
            if (!s.IsHost) return s.MyIp == v.Ip;
            return s.RoomAddress == v.Ip || s.RoomAddress.StartsWith(v.Ip + ":", StringComparison.Ordinal);
        }

        void UpdateInvite(AppState s, RoomState r)
        {
            bool show = !string.IsNullOrEmpty(s.RoomAddress) && (r.Phase == RoomPhase.Waiting || r.Phase == RoomPhase.Interrupted);
            Ui.Show(_invite, show); Ui.Show(F<FrameworkElement>("InviteLine"), show); F<Grid>("HeadGrid").Height = show ? 58 : 46;
            if (!show) { Ui.Show(_inviteNote, false); OpenInvite(false); return; }
            VlanState v = s.Vlan;
            bool over = OverGroup(s), wait = v != null && v.Phase == VlanPhase.Connecting;
            Ui.Show(_inviteCodeBox, over);
            if (over) Ui.SetRaw(_inviteCode, v.GroupCode);
            Ui.SetText(_inviteIp, s.RoomAddress);
            string note = over ? "Bạn bè nhập mã nhóm ở sảnh là thấy phòng. Không thấy thì nhập địa chỉ phòng."
                : wait && s.IsHost && r.Members.Count == 1 ? "Nhóm đang nối. Nối xong phòng tự chuyển sang mạng của nhóm, lúc đó hãy gửi lời mời."
                : v != null && v.Phase == VlanPhase.Ready && s.IsHost ? "Phòng đang mở trên mạng trong nhà, người ở nơi khác chưa vào được. Muốn họ vào thì rời phòng rồi tạo lại."
                : "Chỉ máy cùng mạng với chủ phòng vào được bằng địa chỉ này.";
            Ui.SetText(_inviteNote, note); Ui.Show(_inviteNote, !over); F<FrameworkElement>("InviteLine").ToolTip = Lang.T(note);
            UpdatePeople(s, r);
        }

        static int InviteRank(Person p) { return p.State != PersonState.Free ? 2 : p.Invite == null || p.Invite == "lost" ? 0 : 1; }
        readonly NetMap _map; public bool MapIsOpen { get { return F<FrameworkElement>("MapSheet").Visibility == Visibility.Visible; } }
        bool _diary; List<NetEvent> _diarySeen;
        /// <summary>The map or the diary, in the same sheet.</summary>
        void ShowDiary(bool on)
        {
            bool turn = on != _diary || _diarySeen == null; _diary = on; Ui.Show(F<FrameworkElement>("MapLog"), on);
            foreach (string n in new[] { "MapBoard", "MapFoot", "MapSay" }) Ui.Show(F<FrameworkElement>(n), !on);
            if (on) Ui.Show(F<FrameworkElement>("MapPair"), false);
            F<Button>("MapLogBtn").Content = Lang.T(on ? "Sơ đồ" : "Nhật ký");
            if (!on) { if (turn && _s != null && _s.Room != null) { _map.Forget(); _map.Update(_s); } _diarySeen = null; return; }
            List<NetEvent> all = _s == null ? new List<NetEvent>() : _s.NetLog; if (all == _diarySeen) return;
            _diarySeen = all; NetMap.Diary(F<StackPanel>("MapLogBox"), all);
        }

        void OpenMap(bool open)
        {
            FrameworkElement l = F<FrameworkElement>("MapSheet"); if (open == (l.Visibility == Visibility.Visible)) return;
            Ui.Show(l, open); if (!open) _map.Forget(); else if (_s != null && _s.Room != null) _map.Update(_s);
            if (open) ShowDiary(NetMap.PictureLog);
            Ui.Log("sơ đồ mạng: " + (open ? "mở" : "đóng"));
            if (_view.Live) F<Button>(open ? "CloseMap" : "OpenMap").Focus();
        }

        string _peopleSig;
        void OpenInvite(bool open)
        {
            FrameworkElement l = F<FrameworkElement>("InviteList"); if (open == (l.Visibility == Visibility.Visible)) return;
            Ui.Show(l, open);
            if (_view.Live) F<Button>(open ? "CloseInvite" : "OpenInvite").Focus();
        }

        /// <summary>The others who have the client open and are not in this room: a line for each, with a button for those who are free.</summary>
        void UpdatePeople(AppState s, RoomState r)
        {
            List<Person> l = s.People.FindAll(delegate(Person p) { return p.RoomId != r.RoomId && Ui.FindMember(r, p.Id) == null; });
            l.Sort(delegate(Person x, Person y) { int c = InviteRank(x).CompareTo(InviteRank(y)); return c != 0 ? c : string.Compare(x.Nickname, y.Nickname, StringComparison.CurrentCultureIgnoreCase); });
            bool full = r.Members.Count >= 8; string sig = r.RoomId + full; foreach (Person p in l) sig += p.Id + p.Nickname + p.State + p.RoomName + p.Invite + ";";
            if (sig == _peopleSig) return;
            if (_peopleSig == null || !_peopleSig.StartsWith(r.RoomId, StringComparison.Ordinal)) OpenInvite(false);      // another room
            _peopleSig = sig; StackPanel box = F<StackPanel>("InvitePeople"); box.Children.Clear();
            int free = l.FindAll(delegate(Person p) { return p.State == PersonState.Free; }).Count;
            Ui.SetText(F<TextBlock>("OpenInviteText"), free > 0 ? "Mời bạn (" + free + ")" : "Mời bạn");
            Ui.SetText(F<TextBlock>("InviteListNote"), full ? "Phòng đã đủ 8 người." : l.Count == 0 ? "Chưa thấy ai khác đang mở HLTPlay trong mạng. Ai mở lên thì tự hiện ở đây, máy họ phải dùng bản mới." : "Những người đang mở HLTPlay trong mạng của bạn.");
            IAppPeople app = (IAppPeople)_app;
            foreach (Person p in l)
            {
                string id = p.Id; bool isFree = p.State == PersonState.Free, can = isFree && !full && (p.Invite == null || p.Invite == "lost");
                DockPanel d = new DockPanel { Height = 30 };
                Ellipse e = new Ellipse { Width = 8, Height = 8, Margin = new Thickness(0, 1, 10, 0), VerticalAlignment = VerticalAlignment.Center, Fill = Ui.B(isFree ? "Ok" : p.State == PersonState.Busy ? "Ink3" : "Warn") };
                DockPanel.SetDock(e, Dock.Left); d.Children.Add(e);
                if (isFree)
                {
                    Button b = new Button { Style = Ui.S("Btn"), Height = 28, MinWidth = 84, FontSize = 12, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(12, 0, 0, 0), IsEnabled = can,
                        Content = Lang.T(p.Invite == null ? "Mời" : p.Invite == "lost" ? "Mời lại" : p.Invite == "no" ? "Để sau" : p.Invite == "busy" ? "Đang bận" : "Đã mời") };
                    System.Windows.Automation.AutomationProperties.SetName(b, b.Content + " " + p.Nickname);
                    b.Click += delegate { _view.Do("Invite", delegate { app.Invite(id); }); };
                    DockPanel.SetDock(b, Dock.Right); d.Children.Add(b);
                }
                TextBlock st = new TextBlock { Text = Lang.T(p.Invite == "lost" && isFree ? "lời mời chưa tới" : Ui.PersonText(p)), Style = Ui.S("Small"), MaxWidth = 170, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
                DockPanel.SetDock(st, Dock.Right); d.Children.Add(st);
                d.Children.Add(new TextBlock { Text = p.Nickname, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Foreground = Ui.B("Ink") });
                box.Children.Add(new Border { Child = d, Padding = new Thickness(0, 6, 4, 6), BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = Ui.B("Line") });
            }
        }

        static string NewText(RoomState r)
        {
            List<string> old = new List<string>(); foreach (Member m in r.Members) if (string.IsNullOrEmpty(m.Status.App)) old.Add(m.Nickname);
            return "Bắt đầu từ đầu. Vào game, cả phòng chọn quân và bản đồ. " + (old.Count == 0 ? "Đội và màu đã chọn sẵn theo chỗ ngồi: đội 1 màu 1 đến 4, đội 2 màu 5 đến 8."
                : "Đội đã chọn sẵn theo hai cột bên trái, còn màu thì tự chọn vì " + CoreUtil.Names(old) + " đang dùng bản cũ.") + " Trận tự lưu mỗi 30 giây.";
        }

        string _looksSig;
        /// <summary>The players of the saved match with colour, name and civilisation: one column per side, sorted by colour. No two clear sides = two columns without a heading.</summary>
        void LoadPlayers(MatchRecord m, int me)
        {
            List<SavePlayer> l = m == null ? new List<SavePlayer>() : m.Players.FindAll(delegate(SavePlayer p) { return p.Color > 0 && p.Color < 9; });
            string sig = m == null ? "" : m.MatchId; foreach (SavePlayer p in l) sig += "|" + p.Number + p.Nickname + p.Color + p.Civ + p.Team + (p.Number == me);
            if (sig == _looksSig) return;
            _looksSig = sig; UniformGrid box = F<UniformGrid>("LoadPlayers"); box.Children.Clear(); Ui.Show(box, l.Count > 0);
            if (l.Count == 0) return;
            l.Sort(delegate(SavePlayer x, SavePlayer y) { int c = x.Color.CompareTo(y.Color); return c != 0 ? c : x.Number.CompareTo(y.Number); });
            List<SavePlayer> a, b; bool sides = MatchRules.Sides(m, out a, out b);
            if (!sides) { int half = (l.Count + 1) / 2; a = l.GetRange(0, half); b = l.GetRange(half, l.Count - half); }
            box.Columns = 2;
            foreach (List<SavePlayer> side in new[] { a, b })
            {
                StackPanel col = new StackPanel { Margin = side == a ? new Thickness(0, 0, 12, 0) : new Thickness(4, 0, 4, 0) };
                if (sides) col.Children.Add(new TextBlock { Text = Lang.T(side == a ? "Đội 1" : "Đội 2"), Style = Ui.S("Small"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 2) });
                foreach (SavePlayer p in side)
                {
                    DockPanel d = new DockPanel { Margin = new Thickness(0, 3, 0, 3), ToolTip = Lang.T("Màu " + Ui.ColorNames[p.Color] + (p.Civ == null ? "" : ", quân " + p.Civ)) };
                    Border c = new Border { Width = 13, Height = 13, CornerRadius = new CornerRadius(2), Background = Ui.PlayerBrush(p.Color), BorderBrush = Ui.B("Line2"), BorderThickness = new Thickness(1), Margin = new Thickness(0, 3, 8, 0), VerticalAlignment = VerticalAlignment.Top };
                    DockPanel.SetDock(c, Dock.Left); d.Children.Add(c);
                    StackPanel t = new StackPanel();
                    t.Children.Add(new TextBlock { Text = p.Nickname, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = p.Number == me ? FontWeights.SemiBold : FontWeights.Normal, Foreground = Ui.B(p.Number == me ? "Bronze" : "Ink") });
                    t.Children.Add(new TextBlock { Text = p.Civ ?? "?", Style = Ui.S("Small"), TextWrapping = TextWrapping.NoWrap });
                    d.Children.Add(t); col.Children.Add(d);
                }
                box.Children.Add(col);
            }
        }

        void UpdateLoadInfo(AppState s, RoomState r, SaveInfo save, bool canEdit, bool host)
        {
            List<SaveInfo> saves = s.Saves ?? new List<SaveInfo>();
            if (save != null)
            {
                Ui.SetText(_loadTitle, "Chơi tiếp từ");
                Ui.SetText(_loadClock, Ui.Clock(save.WorldTimeMs));
                string name = save.Match != null && !string.IsNullOrEmpty(save.Match.RoomName) ? "«" + save.Match.RoomName + "»  ·  " : "";
                Ui.SetText(_loadLine1, name + "lưu lúc " + Ui.When(save.WrittenUtc, _view.Now()));
                string names = save.Match != null ? Ui.Names(save.Match.Players, 8) : "";
                bool looks = save.Match != null && save.Match.Players.Exists(delegate(SavePlayer p) { return p.Color > 0 && p.Color < 9; });
                Ui.SetText(_loadLine2, looks ? "" : names.Length > 0 ? "Người chơi: " + names : "Chưa rõ ai đã chơi trận này.");
                Ui.SetText(_loadNote, looks && save.Match.Players.Count > 4 ? "Vào trận game tự tạm dừng, bấm F3 để chạy tiếp." : "Vào trận, game tự tạm dừng ở đúng phút đã lưu. Cả phòng xong xuôi thì bấm F3 trong game để chạy tiếp.");
            }
            else
            {
                Ui.SetText(_loadTitle, "Chơi tiếp trận đã lưu");
                Ui.SetText(_loadClock, "");
                Ui.SetText(_loadLine1, host
                    ? (saves.Count == 0 ? "Máy này chưa có trận nào đã lưu." : "Chọn bản lưu muốn chơi tiếp ở dưới.")
                    : "Chủ phòng đang chọn bản lưu…");
                Ui.SetText(_loadLine2, host && saves.Count == 0 ? "Chuyển sang «Trận mới» để chơi từ đầu." : "");
                Ui.SetText(_loadNote, "");
            }
            Member own = Ui.FindMember(r, s.MyId); LoadPlayers(save != null ? save.Match : null, own == null ? 0 : own.SavePlayer);
            Ui.Show(_loadLine2, _loadLine2.Text.Length > 0);
            Ui.Show(_loadNote, _loadNote.Text.Length > 0);
            bool pick = canEdit && saves.Count > 0;
            Ui.Show(_savePick, pick);
            if (!pick) return;
            string sig = (save != null ? save.Hash : "") + "#";
            foreach (SaveInfo x in saves) sig += x.Hash + ";";
            if (sig == _saveSig || _savePick.IsDropDownOpen) return;
            _saveSig = sig;
            _savePick.Items.Clear();
            ComboBoxItem sel = null;
            foreach (SaveInfo x in saves)
            {
                ComboBoxItem it = new ComboBoxItem();
                it.Uid = x.Hash ?? "";
                it.Content = Lang.T("Phút " + Ui.Clock(x.WorldTimeMs) + "  ·  " + (x.AtDrop && x.Match != null && x.Match.DroppedAtMs > 0 ? "lúc rớt mạng, " : "") + Ui.When(x.WrittenUtc, _view.Now()));
                if (x.Match != null && !string.IsNullOrEmpty(x.Match.RoomName)) it.Tag = Lang.T(x.Match.RoomName);
                _savePick.Items.Add(it);
                if (save != null && x.Hash == save.Hash) sel = it;
            }
            _savePick.SelectedItem = sel;
        }

        // ------------------------------------------------------------------ the man who calls
        // several for each situation, taken by chance: a name = the sticker st-NAME.png, a sentence = the man with this shout
        static readonly string[] Ready = { "ok", "quang", "moianh", "xem", "Chẵn đội rồi, chiến thôi!" }, Full = { "Đủ 8 người, chiến luôn!", "ok", "quang", "moianh" },
            Guest = { "emoi", "Chủ phòng ơi, bắt đầu đi!", "noiit", "tim", "conguoi" }, NotYet = { "noiit", "Từ từ, còn vướng kìa!", "itumi" }, Away = { "amtham", "Có người rớt mạng, đợi tí!", "itumi" },
            Alone = { "Có mỗi mình à, gọi anh em đi!", "tim", "amtham" }, Odd = { "Lẻ người rồi, gọi thêm đi!", "emoi", "noiit", "phim" }, Old = { "xem", "Chơi tiếp trận cũ nào!", "quang", "ok" },
            OldWaits = { "Chờ đủ đội hình cũ đã!", "emoi", "noiit", "amtham" }, Again = { "Đủ người rồi, chiến tiếp!", "ok", "quang" },
            Enters = { "quang", "ok", "moianh", "xem" }, Plays = { "phim", "xem", "moianh", "noiit", "conguoi" }, Rests = { "raubun", "tim", "noiit", "amtham" }, Broken = { "itumi", "amtham", "noiit", "conguoi" };
        const int ChangeSeconds = 25;
        readonly Random _chance = new Random(); string _shout, _said; string[] _pool; DateTime _saidAt;

        DispatcherTimer _callTimer; bool _callLoad;
        public void Stop() { if (_callTimer != null) _callTimer.Stop(); }
        void CallAgain() { if (_s != null && _s.Page == Page.Room && _s.Room != null && (DateTime.UtcNow - _saidAt).TotalSeconds >= ChangeSeconds) UpdateCaller(_s, _s.Room, _callLoad); }

        void UpdateCaller(AppState s, RoomState r, bool load)
        {
            _callLoad = load;
            if (_view.Live && _callTimer == null) { _callTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) }; _callTimer.Tick += delegate { CallAgain(); }; _callTimer.Start(); }
            int n = r.Members.Count; bool away = false; foreach (Member m in r.Members) if (!m.Online) away = true;
            string panel = null; string[] pool;     // while a match runs or stands still he is in the panel at the top, below the seats there is little room
            if (r.Phase == RoomPhase.Preparing) { panel = "PrepSticker"; pool = Enters; }
            else if (r.Phase == RoomPhase.Playing) { panel = "PlaySticker"; pool = s.Game != null && s.Game.Phase == GamePhase.Paused ? Rests : Plays; }
            else if (r.Phase == RoomPhase.Interrupted) { if (away || !s.CanStart) { panel = "IntSticker"; pool = Broken; } else pool = Again; }
            else if (away) pool = Away;
            else if (n == 1) pool = Alone;
            else if (load) pool = s.CanStart ? Old : OldWaits;
            else if (n % 2 == 1) pool = Odd;
            else if (!s.IsHost) pool = Guest;
            else pool = !s.CanStart ? NotYet : n == 8 ? Full : Ready;

            DateTime t = DateTime.UtcNow;
            if (pool != _pool || Math.Abs((t - _saidAt).TotalSeconds) >= ChangeSeconds)
            {
                string old = _said; _pool = pool; _saidAt = t;
                if (!_view.Live) _said = pool[0]; else do _said = pool[_chance.Next(pool.Length)]; while (_said == old);        // never the same twice in a row
            }
            Panel("PrepSticker", panel == "PrepSticker" ? _said : null, 112); Panel("PlaySticker", panel == "PlaySticker" ? _said : null, 108); Panel("IntSticker", panel == "IntSticker" ? _said : null, 124);
            string below = panel == null ? _said : null; bool shout = below != null && below.IndexOf(' ') > 0;
            Viewbox v = F<Viewbox>("Caller");
            if (below != _shout) { _shout = below; v.Child = below == null ? null : shout ? Festive.Caller(below, 150) : Festive.Sticker(below, 170); }
            v.Margin = new Thickness(0, 0, 0, shout ? 0 : 5);            // a sticker has its own edge all around
            FitCaller();
        }

        void Panel(string place, string sticker, double height)
        {
            Decorator d = F<Decorator>(place); if ((d.Tag as string) != sticker) { d.Tag = sticker; d.Child = sticker == null ? null : Festive.Sticker(sticker, height); }
            Ui.Show(d, sticker != null);
        }

        /// <summary>As tall as the space below the seats allows, gone when that is too little.</summary>
        void FitCaller()
        {
            Viewbox v = F<Viewbox>("Caller"); ScrollViewer l = F<ScrollViewer>("LeftScroll"); FrameworkElement c = (FrameworkElement)l.Content;
            double h = Math.Min(v.Child is Image ? 170 : 150, l.ActualHeight - c.DesiredSize.Height - 4 - v.Margin.Bottom); bool room = _shout != null && c.DesiredSize.Height > 0 && h >= (v.Child is Image ? 84 : 64);
            Ui.Show(v, room); if (room) v.Height = h;
        }

        void UpdatePrep(RoomState r, bool load, string c, string saveClock)
        {
            _prepPanel.BorderBrush = Ui.B(c + "Line");
            _prepSpin.Foreground = Ui.B(c);
            int inLobby = 0, total = 0;
            string failed = null;
            foreach (Member m in r.Members)
            {
                if (r.Plan != null && r.Plan.Order.Count > 0 && !r.Plan.Order.Contains(m.Id)) continue;
                total++;
                GamePhase g = m.Status != null ? m.Status.Game : GamePhase.None;
                if (g == GamePhase.InLobby || g == GamePhase.Loading || InMatch(g)) inLobby++;
                if ((g == GamePhase.Failed || g == GamePhase.Crashed) && failed == null)
                    failed = "Máy của " + m.Nickname + ": " + (m.Status != null && !string.IsNullOrEmpty(m.Status.Error) ? m.Status.Error : Ui.GameText(g).ToLowerInvariant() + ".");
            }
            string title, text;
            if (total > 0 && inLobby == total && !load)
            {
                title = "Cả phòng đã vào sảnh trong game";
                text = "Chọn quân và bản đồ. Đội đã chọn sẵn theo hai cột, đổi được trong game. Chủ phòng bấm Start Game trong game để bắt đầu trận mới.";
            }
            else
            {
                title = load ? "Đang mở lại trận" + (saveClock != null ? " từ phút " + saveClock : "") + "…" : "Đang vào trận mới…";
                text = inLobby + "/" + total + (load ? " máy đã vào sảnh trong game. Game đang mở ẩn, trận nạp xong sẽ tự hiện lên." : " máy đã vào sảnh trong game. Game đang mở ẩn, vào tới phòng sẽ tự hiện lên.");
            }
            if (failed != null) text = failed;
            Ui.SetText(_prepTitle, title);
            Ui.SetText(_prepText, text);
            _prepText.Foreground = Ui.B(failed != null ? "Bad" : "Ink2");
        }

        void UpdatePlay(RoomState r, GameStatus game, bool load, string c)
        {
            _playPanel.BorderBrush = Ui.B(c + "Line");
            int clock = game.WorldTimeMs;
            if (!InMatch(game.Phase))
                foreach (Member m in r.Members) if (m.Status != null && m.Status.WorldTimeMs > clock) clock = m.Status.WorldTimeMs;
            Ui.SetText(_playClock, Ui.Clock(clock));
            string icon = "IcPlay", key = "Ok", state, note;
            if (game.Phase == GamePhase.Paused)
            {
                icon = "IcPause"; key = "Warn"; state = "Đang tạm dừng";
                note = load ? "Game tự dừng sau khi mở lại trận. Cả phòng xong xuôi thì bấm F3 trong game hoặc nút «Chơi tiếp»."
                            : "Bấm F3 trong game hoặc nút «Chơi tiếp» để chạy lại.";
            }
            else if (game.Phase == GamePhase.Playing)
            {
                state = load ? "Đang chơi tiếp trận đã lưu" : "Đang chơi trận mới";
                note = "Tự lưu mỗi 30 giây. Ai rớt mạng thì cả phòng chơi tiếp được từ bản lưu.";
            }
            else if (game.Phase == GamePhase.Loading) { state = "Đang tải trận…"; key = "Ink2"; note = ""; }
            else if (GameAlive(game.Phase)) { state = Ui.GameText(game.Phase); key = "Ink2"; note = ""; }
            else
            {
                bool died = game.Phase == GamePhase.Crashed || !string.IsNullOrEmpty(game.Error);
                icon = died ? "IcBad" : "IcInfo"; key = died ? "Bad" : "Ink2"; state = died ? "Game trên máy bạn không còn chạy" : "Bạn đã ra khỏi trận";
                note = !string.IsNullOrEmpty(game.Error) ? game.Error : died ? "Chờ chủ phòng cho cả phòng chơi tiếp từ bản lưu." : "Những người khác vẫn đang chơi.";
            }
            _playIcon.Data = Ui.G(icon); _playIcon.Fill = Ui.B(key);
            Ui.SetText(_playState, state);
            SaveStamp last = game.Saves != null && game.Saves.Count > 0 ? game.Saves[game.Saves.Count - 1] : null;
            Ui.SetText(_playSave, last != null ? "Bản lưu gần nhất: phút " + Ui.Clock(last.WorldTimeMs) : (load ? "Trận mở lại từ bản lưu. Bản lưu kế tiếp có sau 30 giây chơi." : "Chưa có bản lưu. Bản đầu tiên có sau 30 giây chơi."));
            Ui.SetText(_playNote, note);
            Ui.Show(_playNote, note.Length > 0);
        }

        void UpdateInterrupted(AppState s, RoomState r, int dropAt, bool load, SaveInfo roomSave)
        {
            Ui.SetText(_intTitle, "Trận bị gián đoạn" + (dropAt > 0 ? " ở phút " + Ui.Clock(dropAt) : ""));
            string who = r.PhaseNote;
            if (string.IsNullOrEmpty(who))
            {
                List<string> names = new List<string>();
                foreach (Member m in r.Members)
                    if (!m.Online || (m.Status != null && m.Status.Game == GamePhase.Crashed)) names.Add(m.Nickname);
                who = names.Count > 0 ? string.Join(", ", names.ToArray()) + " đã rớt khỏi trận." : "Có người đã rớt khỏi trận.";
            }
            Ui.SetText(_intWho, who);
            SaveInfo sv = Prepared(r, s) ? roomSave : (s.ResumeSave ?? roomSave);
            if (sv != null)
            {
                string t = "Có bản lưu ở phút " + Ui.Clock(sv.WorldTimeMs);
                if (dropAt > sv.WorldTimeMs) t += ", chỉ mất " + Ui.Span(dropAt - sv.WorldTimeMs) + " cuối";
                t += ". " + (s.IsHost ? "Khi mọi người đã vào lại phòng, bấm nút xanh lam để cả phòng chơi tiếp."
                                      : "Cứ ở lại phòng, chủ phòng sẽ cho cả phòng chơi tiếp.");
                _intSaveIcon.Data = Ui.G("IcHourglass"); _intSaveIcon.Fill = Ui.B("Load");
                Ui.SetText(_intSave, t);
            }
            else
            {
                _intSaveIcon.Data = Ui.G("IcInfo"); _intSaveIcon.Fill = Ui.B("Ink2");
                Ui.SetText(_intSave, "Chưa thấy bản lưu nào dùng được (trận chưa chạy đủ 30 giây). " + (s.IsHost ? "Bạn có thể chuyển sang «Trận mới»." : "Chủ phòng có thể mở trận mới."));
            }
        }

        /// <summary>After an interruption: has the host already set the room to continue from the save?</summary>
        static bool Prepared(RoomState r, AppState s)
        {
            if (r.Mode != MatchMode.Load || r.Save == null) return false;
            return s.ResumeSave == null || s.ResumeSave.Hash == r.Save.Hash;
        }

        void UpdateProblems(AppState s, RoomState r, bool load, SaveInfo save)
        {
            List<KeyValuePair<CheckLevel, string>> list = new List<KeyValuePair<CheckLevel, string>>();
            bool waiting = r.Phase == RoomPhase.Waiting || r.Phase == RoomPhase.Interrupted;
            if (r.Phase == RoomPhase.Playing && !string.IsNullOrEmpty(r.PhaseNote)) Add(list, CheckLevel.Warn, r.PhaseNote);
            if (waiting && s.LinkWarn != null) Add(list, CheckLevel.Warn, s.LinkWarn);
            if (waiting)
            {
                foreach (Member m in r.Members)
                {
                    if (!m.Online) continue;
                    if (!HasGroup(m, r.DataGroup))
                        Add(list, CheckLevel.Bad, m.Nickname + " không có bộ dữ liệu «" + Ui.GroupName(r.DataGroup) + "» của phòng. Chủ phòng đổi bộ dữ liệu, hoặc " + m.Nickname + " chọn thư mục game khác trong Cài đặt.");
                    else if (m.Status != null && !m.Status.SetupOk && !string.IsNullOrEmpty(m.Status.SetupProblem))
                        Add(list, CheckLevel.Warn, "Máy của " + m.Nickname + " chưa chơi được: " + m.Status.SetupProblem);
                }
                if (load && save != null && save.Match != null)
                {
                    List<string> missing = new List<string>();
                    foreach (SavePlayer p in save.Match.Players)
                    {
                        bool taken = false;
                        foreach (Member m in r.Members) if (m.SavePlayer == p.Number) taken = true;
                        if (!taken) missing.Add(p.Nickname + " (số " + MatchRules.ShownNumber(save.Match, p.Number) + ")");
                    }
                    if (missing.Count > 0)
                        Add(list, CheckLevel.Warn, "Trận đã lưu còn thiếu người cầm quân: " + string.Join(", ", missing.ToArray()) + ". Chờ họ vào phòng" + (s.IsHost ? ", hoặc kéo người khác vào chỗ đó." : "."));
                }
            }
            string sig = "";
            foreach (KeyValuePair<CheckLevel, string> p in list) sig += p.Key + p.Value + "\n";
            if (sig == _problemSig) return;
            _problemSig = sig;
            _problems.Children.Clear();
            int shown = 0;
            foreach (KeyValuePair<CheckLevel, string> p in list)
            {
                if (shown == 3) break;
                shown++;
                string key = p.Key == CheckLevel.Bad ? "Bad" : "Warn";
                Border b = new Border();
                b.CornerRadius = new CornerRadius(4); b.BorderThickness = new Thickness(1);
                b.Background = Ui.B(key + "Tint"); b.BorderBrush = Ui.B(key + "Line");
                b.Padding = new Thickness(12, 8, 12, 9); b.Margin = new Thickness(0, 0, 0, 8);
                DockPanel d = new DockPanel();
                Path ic = Ui.Icon("Ic" + key, 15, Ui.B(key));
                ic.VerticalAlignment = VerticalAlignment.Top; ic.Margin = new Thickness(0, 1, 10, 0);
                DockPanel.SetDock(ic, Dock.Left);
                d.Children.Add(ic);
                TextBlock t = new TextBlock();
                t.Text = Lang.T(p.Value + (shown == 3 && list.Count > 3 ? "  (và " + (list.Count - 3) + " việc nữa)" : ""));
                t.Style = Ui.S("Body");
                d.Children.Add(t);
                b.Child = d;
                _problems.Children.Add(b);
            }
            Ui.Show(_problems, shown > 0);
        }

        static void Add(List<KeyValuePair<CheckLevel, string>> list, CheckLevel level, string text)
        {
            list.Add(new KeyValuePair<CheckLevel, string>(level, text));
        }

        void UpdateGroup(RoomState r, bool canEdit)
        {
            Dictionary<string, int> have = new Dictionary<string, int>();
            List<string> order = new List<string>();
            if (!string.IsNullOrEmpty(r.DataGroup)) { order.Add(r.DataGroup); have[r.DataGroup] = 0; }
            int told = 0;
            foreach (Member m in r.Members)
            {
                if (m.Status == null || m.Status.DataGroups == null || m.Status.DataGroups.Count == 0) continue;
                told++;
                foreach (string g in m.Status.DataGroups)
                {
                    if (string.IsNullOrEmpty(g)) continue;
                    if (!have.ContainsKey(g)) { have[g] = 0; order.Add(g); }
                    have[g]++;
                }
            }
            bool pick = canEdit && order.Count > 1;
            Ui.Show(_groupPick, pick);
            Ui.Show(_groupText, !pick);
            Ui.SetText(_groupText, Ui.GroupName(r.DataGroup));
            if (!pick) return;
            string sig = r.DataGroup + "#" + told;
            foreach (string g in order) sig += g + "=" + have[g] + ";";
            if (sig == _groupSig || _groupPick.IsDropDownOpen) return;
            _groupSig = sig;
            _groupPick.Items.Clear();
            ComboBoxItem sel = null;
            foreach (string g in order)
            {
                ComboBoxItem it = new ComboBoxItem();
                it.Uid = g;
                it.Content = Lang.T(Ui.GroupName(g));
                it.Tag = have[g] >= told ? Lang.T("cả phòng có") : Lang.T(have[g] + "/" + told + " người có");
                _groupPick.Items.Add(it);
                if (g == r.DataGroup) sel = it;
            }
            _groupPick.SelectedItem = sel;
        }

        // ------------------------------------------------------------------ chat: only new lines are added, the place of the reader stays
        void UpdateChat(RoomState r, AppState s, bool entering)
        {
            List<ChatLine> lines = r.Chat ?? new List<ChatLine>();
            List<string> keys = new List<string>(lines.Count);
            foreach (ChatLine l in lines) keys.Add(l.TimeUtc.Ticks + "|" + l.From + "|" + l.Text);
            Ui.Show(_chatEmpty, keys.Count == 0);
            bool same = keys.Count == _chatKeys.Count;
            if (same) for (int i = 0; i < keys.Count; i++) if (keys[i] != _chatKeys[i]) { same = false; break; }
            if (same) return;

            bool atEnd = _chatScroll.VerticalOffset >= _chatScroll.ScrollableHeight - 8;
            int drop = -1;      // how many old lines fell out at the top
            for (int d = 0; d <= _chatKeys.Count; d++)
            {
                int keep = _chatKeys.Count - d;
                if (keep > keys.Count) continue;
                bool ok = true;
                for (int i = 0; i < keep; i++) if (_chatKeys[d + i] != keys[i]) { ok = false; break; }
                if (ok) { drop = d; break; }
            }
            int from;
            if (drop < 0) { _chat.Children.Clear(); from = 0; }
            else
            {
                if (drop > 0) _chat.Children.RemoveRange(0, drop);
                from = _chatKeys.Count - drop;
            }
            string myName = null;
            Member me = Ui.FindMember(r, s.MyId);
            if (me != null) myName = me.Nickname;
            bool mine = false;
            for (int i = from; i < lines.Count; i++)
            {
                ChatLine l = lines[i];
                TextBlock t = new TextBlock();
                t.TextWrapping = TextWrapping.Wrap;
                t.Margin = new Thickness(0, 2, 6, 3);
                t.FontSize = 13;
                if (l.System)
                {
                    t.Foreground = Ui.B("Ink3");
                    t.FontSize = 12;
                    t.Inlines.Add(new Run("—  " + Lang.T(l.Text)));
                }
                else
                {
                    bool own = myName != null && l.From == myName;
                    if (own) mine = true;
                    Run n = new Run(l.From ?? "?");
                    n.FontWeight = FontWeights.SemiBold;
                    n.Foreground = Ui.B(own ? "Bronze" : "Ink2");
                    t.Inlines.Add(n);
                    Run x = new Run("  " + l.Text);
                    x.Foreground = Ui.B("Ink");
                    t.Inlines.Add(x);
                }
                if (l.TimeUtc.Year > 2000)
                    t.ToolTip = DateTime.SpecifyKind(l.TimeUtc, DateTimeKind.Utc).ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture);
                _chat.Children.Add(t);
            }
            _chatKeys.Clear();
            _chatKeys.AddRange(keys);
            if (atEnd || entering || mine || drop < 0) _chatScroll.ScrollToEnd();
        }

        // ------------------------------------------------------------------ bottom bar
        void UpdateBottom(AppState s, RoomState r, Member me, GameStatus game, bool host, bool load, string c, SaveInfo save, string saveClock)
        {
            bool alive = GameAlive(game.Phase);
            bool waiting = r.Phase == RoomPhase.Waiting, prep = r.Phase == RoomPhase.Preparing, playing = r.Phase == RoomPhase.Playing, broken = r.Phase == RoomPhase.Interrupted;

            // my own part
            bool lobby = game.Phase == GamePhase.InLobby || game.Phase == GamePhase.Loading || InMatch(game.Phase);
            Ui.Show(_showGame, (playing && alive) || (prep && lobby) || (broken && alive));
            _showGame.Style = Ui.S(playing || prep ? "BtnPrimary" : "Btn");
            bool someoneIn = false;
            foreach (Member m in r.Members) if (m.Online && m.Status != null && InMatch(m.Status.Game)) someoneIn = true;
            Ui.Show(_pause, (playing && InMatch(game.Phase)) || (broken && host && someoneIn));
            bool paused = game.Phase == GamePhase.Paused || broken;
            _pauseIcon.Data = Ui.G(paused ? "IcPlay" : "IcPause");
            Ui.SetText(_pauseText, broken ? "Bỏ qua, đánh tiếp" : paused ? "Chơi tiếp" : "Tạm dừng");
            Ui.Show(_saveNow, playing && InMatch(game.Phase));

            // the one big button, or the same place as a sign for those who wait
            string text = null, sub = null, hint = s.StartHint;
            bool button = false, enabled = false, loadLook = load;
            string style = load ? "BtnLoad" : "BtnNew";
            _startAction = null;
            if (waiting)
            {
                text = load ? (saveClock != null ? "Chơi tiếp từ " + saveClock : "Chơi tiếp trận đã lưu") : "Bắt đầu trận mới";
                if (host)
                {
                    button = true; enabled = s.CanStart;
                    List<string> busy = new List<string>();
                    foreach (Member m in r.Members) if (m.Id != s.MyId && m.Online && (InMatch(m.Status.Game) || m.Status.Game == GamePhase.Loading)) busy.Add(m.Nickname);
                    Action go = delegate { _view.Do("StartMatch", delegate { _app.StartMatch(); }); };
                    _startAction = busy.Count == 0 ? go : delegate
                    { _view.Ask("Bắt đầu trận khác?", CoreUtil.Names(busy) + " vẫn đang đánh trận trước. Bắt đầu bây giờ thì game trên máy đó bị đóng.", "Vẫn bắt đầu", "Chờ đánh xong", go); };
                }
                else { text = load ? (saveClock != null ? "Chơi tiếp từ " + saveClock : "Chơi tiếp trận đã lưu") : "Trận mới"; sub = "Chờ chủ phòng bắt đầu"; }
                if (string.IsNullOrEmpty(hint))
                    hint = host ? (s.CanStart ? "Đủ người thì bấm Bắt đầu." : "Chưa bắt đầu được.") : "Chờ chủ phòng bấm Bắt đầu.";
            }
            else if (prep)
            {
                if (host)
                {
                    button = true; enabled = true; style = "BtnDanger"; text = "Dừng vào trận";
                    _startAction = delegate { _view.Do("AbortStart", delegate { _app.AbortStart(); }); };
                }
                else { text = load ? "Đang mở lại trận" : "Đang vào trận mới"; sub = "Chương trình tự làm, chờ chút"; }
                if (string.IsNullOrEmpty(hint)) hint = !string.IsNullOrEmpty(game.Step) ? "Máy bạn: " + game.Step : "Đang đưa cả phòng vào trận…";
            }
            else if (playing)
            {
                text = load ? "Chơi tiếp trận đã lưu" : "Trận mới"; sub = "Đang chơi  ·  tự lưu mỗi 30 giây";
                if (string.IsNullOrEmpty(hint)) hint = "Bấm «Mở game lên» nếu cửa sổ game bị che.";
            }
            else
            {
                loadLook = true; style = "BtnLoad";
                bool prepared = Prepared(r, s);
                SaveInfo sv = prepared ? r.Save : s.ResumeSave;
                string clock = sv != null ? Ui.Clock(sv.WorldTimeMs) : null;
                if (!load && prepared == false && sv == null && host && r.Mode == MatchMode.New && s.CanStart)
                {
                    // no save to go back to: the host may begin a new match
                    loadLook = false; style = "BtnNew"; button = true; enabled = true; text = "Bắt đầu trận mới";
                    _startAction = delegate { _view.Do("StartMatch", delegate { _app.StartMatch(); }); };
                }
                else if (host)
                {
                    button = true;
                    text = clock != null ? "Chơi tiếp từ " + clock : "Chơi tiếp từ bản lưu";
                    if (prepared)
                    {
                        enabled = s.CanStart;
                        _startAction = delegate { _view.Do("StartMatch (chơi tiếp)", delegate { _app.StartMatch(); }); };
                        if (string.IsNullOrEmpty(hint)) hint = s.CanStart ? "Mọi người đã đủ. Bấm để cả phòng vào lại trận." : "Chờ mọi người vào lại phòng.";
                    }
                    else
                    {
                        enabled = s.CanResume;
                        _startAction = delegate { _view.Do("ResumeAfterDrop", delegate { _app.ResumeAfterDrop(); }); };
                        if (string.IsNullOrEmpty(hint)) hint = s.CanResume ? "Bấm để cả phòng lấy bản lưu và xếp lại quân như cũ." : "Chưa có bản lưu nào dùng được.";
                    }
                }
                else
                {
                    text = clock != null ? "Chơi tiếp từ " + clock : "Chờ chơi tiếp"; sub = "Chờ chủ phòng cho chơi tiếp";
                    if (string.IsNullOrEmpty(hint)) hint = "Cứ ở lại phòng. Chủ phòng sẽ cho cả phòng chơi tiếp từ bản lưu.";
                }
            }

            string lc = style == "BtnDanger" ? "Bad" : (loadLook ? "Load" : "New");
            Ui.Show(_start, button);
            Ui.Show(_wait, !button);
            if (button)
            {
                _start.Style = Ui.S(style);
                _start.IsEnabled = enabled;
                Ui.SetText(_startText, text);
                _startIcon.Data = Ui.G(style == "BtnDanger" ? "IcCross" : (loadLook ? "IcHourglass" : "IcSun"));
                _startIcon.Width = _startIcon.Height = style == "BtnDanger" ? 12 : 18;
            }
            else
            {
                _wait.Background = Ui.B(lc + "Tint"); _wait.BorderBrush = Ui.B(lc + "Line");
                _waitIcon.Data = Ui.G(loadLook ? "IcHourglass" : "IcSun"); _waitIcon.Fill = Ui.B(lc);
                _waitText.Foreground = Ui.B(lc);
                Ui.SetText(_waitText, text); Ui.SetText(_waitSub, sub);
            }
            Ui.SetText(_hint, hint);
            bool good = host && s.CanStart && (waiting || (broken && button && Prepared(r, s)));
            _hintIcon.Data = Ui.G(good ? "IcOk" : "IcInfo");
            _hintIcon.Fill = Ui.B(good ? "Ok" : "Ink3");
        }

        // ------------------------------------------------------------------ one seat
        sealed class SeatView
        {
            public readonly Grid Root;
            readonly RoomPage _page;
            readonly TextBlock _emptyNo, _emptyText; bool _byColour, _noPlayer; int _placeOf;        // match that goes on: the places are the players of the save ; whose place this is
            readonly FrameworkElement _empty, _crown, _you, _kindBadge, _stateSpin;
            readonly Border _card, _kindBorder;
            readonly Ellipse _medalBg;
            readonly TextBlock _medalNo, _name, _line2, _ping, _kindText;
            readonly Path _stateIcon;
            readonly Button _kick, _give;
            readonly FrameworkElement _drop;
            readonly int _seat;
            bool _canMove;
            Point _downAt;
            string _memberId, _memberName;

            public SeatView(RoomPage page, int seat)
            {
                _page = page; _seat = seat;
                Root = (Grid)Ui.LoadXaml("Seat.xaml");
                _empty = Ui.Find<FrameworkElement>(Root, "EmptyBox");
                _emptyNo = Ui.Find<TextBlock>(Root, "EmptyNo"); _emptyText = Ui.Find<TextBlock>(Root, "EmptyText");
                Root.Margin = seat % 2 == 1 ? new Thickness(0, 0, 14, 8) : new Thickness(6, 0, 8, 8);
                _card = Ui.Find<Border>(Root, "Card");
                _medalBg = Ui.Find<Ellipse>(Root, "MedalBg"); _medalNo = Ui.Find<TextBlock>(Root, "MedalNo");
                _crown = Ui.Find<FrameworkElement>(Root, "Crown"); _you = Ui.Find<FrameworkElement>(Root, "You");
                _name = Ui.Find<TextBlock>(Root, "Name"); _line2 = Ui.Find<TextBlock>(Root, "Line2"); _ping = Ui.Find<TextBlock>(Root, "Ping");
                _kindBorder = Ui.Find<Border>(Root, "KindBadge"); _kindBadge = _kindBorder; _kindText = Ui.Find<TextBlock>(Root, "KindText");
                _stateIcon = Ui.Find<Path>(Root, "StateIcon"); _stateSpin = Ui.Find<FrameworkElement>(Root, "StateSpin");
                _kick = Ui.Find<Button>(Root, "Kick"); _give = Ui.Find<Button>(Root, "Give"); _drop = Ui.Find<FrameworkElement>(Root, "Drop");
                _give.Click += delegate { string id = _memberId; if (id != null) _page._view.Do("MoveMember 1", delegate { _page._app.MoveMember(id, 1); }); };
                _downAt = new Point(-1, -1);
                Root.AllowDrop = true;
                _card.MouseLeftButtonDown += delegate(object o, MouseButtonEventArgs e) { _downAt = e.GetPosition(Root); };
                _card.MouseLeftButtonUp += delegate { _downAt = new Point(-1, -1); };
                _card.MouseMove += delegate(object o, MouseEventArgs e)
                {
                    if (_downAt.X < 0 || e.LeftButton != MouseButtonState.Pressed || !_canMove || _memberId == null) return;
                    Vector d = e.GetPosition(Root) - _downAt;
                    if (Math.Abs(d.X) < 5 && Math.Abs(d.Y) < 5) return;
                    _downAt = new Point(-1, -1);
                    Root.Opacity = 0.45;
                    try { DragDrop.DoDragDrop(Root, new DataObject(DragKey, _memberId), DragDropEffects.Move); }
                    finally { Root.Opacity = 1; }
                };
                Root.DragOver += delegate(object o, DragEventArgs e)
                {
                    string id = e.Data.GetData(DragKey) as string;
                    bool ok = id != null && (_byColour ? _placeOf > 0 && (id != _memberId || _noPlayer) : id != _memberId);
                    e.Effects = ok ? DragDropEffects.Move : DragDropEffects.None; e.Handled = true;
                    Ui.Show(_drop, ok);
                };
                Root.DragLeave += delegate { Ui.Show(_drop, false); };
                Root.Drop += delegate(object o, DragEventArgs e) { Ui.Show(_drop, false); e.Handled = true; Move(e.Data.GetData(DragKey) as string, _seat); };

                _kick.Click += delegate
                {
                    string id = _memberId, name = _memberName;
                    if (id == null) return;
                    _page._view.Ask("ngoai", "Mời " + name + " ra khỏi phòng?", name + " sẽ phải vào lại phòng nếu muốn chơi tiếp.", "Mời ra", "Thôi",
                        delegate { _page._app.Kick(id); });
                };
            }

            const string DragKey = "DeCheLAN.member";

            void Move(string id, int seat)
            {
                if (id != null && _byColour && seat == _seat) { int n = _placeOf; if (n > 0) _page._view.Do("AssignSavePlayer " + n, delegate { _page._app.AssignSavePlayer(id, n); }); return; }
                if (id != null) _page._view.Do("MoveMember " + seat, delegate { _page._app.MoveMember(id, seat); });
            }

            void State(string icon, string key, bool spin)
            {
                Ui.Show(_stateSpin, spin);
                Ui.Show(_stateIcon, icon != null && !spin);
                if (icon != null) { _stateIcon.Data = Ui.G(icon); _stateIcon.Fill = Ui.B(key); }
            }

            public void Update(Member m, AppState s, RoomState r, bool load, SaveInfo save, SavePlayer[] places, bool canEdit, bool narrow)
            {
                Ui.Show(_empty, m == null);
                Ui.Show(_card, m != null);
                _memberId = m != null ? m.Id : null;
                _memberName = m != null ? m.Nickname : null;
                _canMove = m != null && s.IsHost && (r.Phase == RoomPhase.Waiting || (places != null && canEdit)); _noPlayer = m != null && m.SavePlayer == 0;
                _card.Cursor = _canMove ? Cursors.SizeAll : null;
                bool colours = r.Mode != MatchMode.Load && (r.Phase != RoomPhase.Waiting ? r.Plan != null && r.Plan.Colours != null && r.Plan.Colours.Count > 0 : MatchRules.ChoosesColours(r));
                _byColour = places != null; _placeOf = _byColour && places[_seat] != null ? places[_seat].Number : 0;
                Ui.SetText(_emptyNo, places == null ? (colours ? MatchRules.ColourOfSeat(_seat) : _seat).ToString(CultureInfo.InvariantCulture) : _placeOf > 0 ? MatchRules.ShownNumber(save.Match, _placeOf).ToString(CultureInfo.InvariantCulture) : "");
                Ui.SetText(_emptyText, _placeOf > 0 ? "Chờ " + places[_seat].Nickname : "Ghế trống");
                if (m == null) return;
                MemberStatus st = m.Status ?? new MemberStatus();
                bool me = m.Id == s.MyId;
                Ui.SetRaw(_name, m.Nickname);
                _name.ToolTip = m.Nickname + (string.IsNullOrEmpty(m.Ip) ? "" : "  ·  " + m.Ip);
                Ui.Show(_crown, m.Id == r.HostId);
                Ui.Show(_you, me);
                bool hd = st.Kind == GameKind.HD;
                Ui.Show(_kindBadge, st.Kind != GameKind.Unknown);
                _kindText.Text = Lang.T(Ui.KindText(st.Kind));
                _kindText.Foreground = Ui.B(hd ? "Bronze" : "Ink");
                _kindBorder.BorderBrush = Ui.B(hd ? "BronzeDim" : "Line2");
                _kindBorder.Background = hd ? Brushes.Transparent : Ui.B("Bg3");
                _kindBorder.ToolTip = Lang.T(hd ? "Bản HD" : "Bản R2R (gốc). Chơi chung với bản HD được.");

                // medal
                bool inMatch = (r.Phase == RoomPhase.Playing || r.Phase == RoomPhase.Preparing) && st.WorldPlayer > 0;
                int pn = colours ? MatchRules.ColourOfSeat(m.Seat) : inMatch ? st.WorldPlayer : (load ? m.SavePlayer : 0), col = pn;       // col: the colour ; differs from the number in the save
                SavePlayer had = load && save != null && save.Match != null ? save.Match.Players.Find(delegate(SavePlayer p) { return p.Number == pn; }) : null;
                if (had != null && had.Color > 0 && had.Color < 9) col = had.Color;
                if (pn >= 1 && pn <= 8)
                {
                    _medalBg.Fill = Ui.PlayerBrush(col); _medalBg.Stroke = Ui.PlayerBrush(col);
                    _medalNo.Text = (had == null ? pn : MatchRules.ShownNumber(save.Match, pn)).ToString(CultureInfo.InvariantCulture);
                    _medalNo.Foreground = col == 1 || col == 2 || col == 4 ? Brushes.White : Ui.B("OnBronze");
                    _medalBg.ToolTip = Lang.T(colours ? "Màu " + Ui.ColorNames[col] + ", chọn sẵn theo chỗ ngồi" : "Quân số " + _medalNo.Text + " (" + Ui.ColorNames[col] + ") trong trận");
                }
                else if (load && save != null)
                {
                    _medalBg.Fill = Ui.B("WarnTint"); _medalBg.Stroke = Ui.B("Warn");
                    _medalNo.Text = "?"; _medalNo.Foreground = Ui.B("Warn");
                    _medalBg.ToolTip = Lang.T("Chưa được xếp quân trong trận đã lưu");
                }
                else
                {
                    _medalBg.Fill = Ui.B("Bg3"); _medalBg.Stroke = Ui.B("Line2");
                    _medalNo.Text = m.Seat.ToString(CultureInfo.InvariantCulture); _medalNo.Foreground = Ui.B("Ink2");
                    _medalBg.ToolTip = Lang.T("Ghế " + m.Seat);
                }

                // second line and the sign at the right
                string text, key = "Ink3", border = "Line";
                bool hasGroup = HasGroup(m, r.DataGroup);
                GamePhase g = st.Game;
                if (!m.Online)
                {
                    text = r.Phase == RoomPhase.Waiting ? "Mất kết nối, đang chờ vào lại" : "Mất kết nối";
                    key = "Warn"; border = "WarnLine"; State("IcWarn", "Warn", false);
                }
                else if (r.Phase == RoomPhase.Preparing)
                {
                    text = Ui.GameText(st);
                    if (g == GamePhase.Failed || g == GamePhase.Crashed) { key = "Bad"; border = "BadLine"; State("IcBad", "Bad", false); }
                    else if (g == GamePhase.InLobby || g == GamePhase.Loading || InMatch(g)) { key = "Ok"; State("IcOk", "Ok", false); }
                    else { key = "Ink2"; State(null, null, true); }
                }
                else if (r.Phase == RoomPhase.Playing)
                {
                    text = Ui.GameText(st);
                    if (g == GamePhase.Playing) { key = "Ok"; State("IcPlay", "Ok", false); }
                    else if (g == GamePhase.Paused) { key = "Warn"; State("IcPause", "Warn", false); }
                    else if (g == GamePhase.Loading) { key = "Ink2"; State(null, null, true); }
                    else { key = "Bad"; border = "BadLine"; State("IcBad", "Bad", false); }
                }
                else
                {
                    bool broken = r.Phase == RoomPhase.Interrupted;
                    if (!hasGroup) { text = "Thiếu bộ dữ liệu của phòng"; key = "Bad"; border = "BadLine"; State("IcBad", "Bad", false); }
                    else if (!st.SetupOk && !string.IsNullOrEmpty(st.SetupProblem)) { text = "Máy chưa chơi được"; key = "Warn"; border = "WarnLine"; State("IcWarn", "Warn", false); }
                    else if (broken && g == GamePhase.Crashed) { text = "Game bị thoát"; key = "Warn"; border = "WarnLine"; State("IcWarn", "Warn", false); }
                    else if (broken && InMatch(g)) { text = "Vẫn ở trong trận"; key = "Ink2"; State(null, null, false); }
                    else if (load && save != null && m.SavePlayer == 0) { text = "Chưa xếp quân"; key = "Warn"; State(null, null, false); }
                    else { text = "Trong phòng"; State(null, null, false); }
                    if (load && save != null && save.Match != null && m.SavePlayer > 0 && (key == "Ok" || key == "Ink3"))
                        foreach (SavePlayer p in save.Match.Players)
                            if (p.Number == m.SavePlayer && !string.IsNullOrEmpty(p.Nickname) && p.Nickname != m.Nickname && p.MemberId != m.Id)
                                text += "  ·  cầm quân của " + p.Nickname;
                }
                Ui.SetText(_line2, text);
                _line2.Foreground = Ui.B(key);
                _line2.ToolTip = !m.Online ? null : Lang.T(!string.IsNullOrEmpty(st.Error) ? st.Error : (!st.SetupOk ? st.SetupProblem : null));
                _card.BorderBrush = Ui.B(border); _card.ToolTip = Lang.T(LinkRules.Of(r, m));
                _card.Opacity = m.Online ? 1 : 0.62;

                bool showPing = m.Online && m.PingMs >= 0 && m.Id != r.HostId && !me;
                Ui.Show(_ping, showPing);
                if (showPing)
                {
                    Ui.SetText(_ping, m.PingMs + " ms");
                    _ping.Foreground = Ui.B(m.PingMs <= 80 ? "Ink3" : (m.PingMs <= 180 ? "Warn" : "Bad"));
                }

                Ui.Show(_give, s.IsHost && r.Phase == RoomPhase.Waiting && !me && m.Online);
                Ui.Show(_kick, s.IsHost && !me && (r.Phase == RoomPhase.Waiting || r.Phase == RoomPhase.Interrupted || !m.Online));
            }
        }
    }
}
