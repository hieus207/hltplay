// MainView.cs : everything inside the window: title bar, the three pages, short messages, the busy cover and questions.
// It only shows AppState and calls IApp. It can be drawn without a window (pictures of the scenes).
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace HLTPlay
{
    internal sealed class MainView
    {
        public readonly Grid Root;
        public readonly IApp App;
        public readonly bool Live;                      // false = picture only: no timers, no clipboard
        public Func<DateTime> Now;                      // local time; fixed for pictures

        readonly Grid _pages, _busy, _confirm;
        readonly StackPanel _toasts;
        readonly StackPanel _confirmChoices;
        readonly TextBlock _busyText, _confirmTitle, _confirmText, _netText, _nickText;
        readonly Button _confirmYes, _confirmNo, _netChip, _nickChip, _settingsBtn;
        readonly Ellipse _netDot;
        readonly Border _updateBar; readonly TextBlock _updateText; readonly Button _updateBtn;
        readonly FrameworkElement _maxIcon, _restoreIcon;
        public readonly Button MinBtn, MaxBtn, CloseBtn;
        readonly Grid _stats; readonly ScrollViewer _statsBody; readonly Button _statsBtn, _statsClose; readonly TextBlock _statsCopyText;
        MatchStats _statsDrawn; int _statsShown = -1;
        SiteState _hmDrawn; bool _list; Button _statsAll, _statsCopy, _statsSave;       // _list = the list of all matches is open
        public readonly FrameworkElement TitleBar;

        SetupPage _setup;
        HomePage _home;
        RoomPage _room;
        Action _confirmAction;
        Festive.Sky _sky; Festive.Lights _lights; DispatcherTimer _snowTimer; readonly Decorator _confirmTop;
        IInputElement _focusBeforeOverlay;
        AppState _last;
        bool _hadPage;
        Page _shownPage;

        public MainView(IApp app, bool live)
        {
            App = app;
            Live = live;
            Now = delegate { return DateTime.Now; };
            Root = (Grid)Ui.LoadXaml("Shell.xaml");
            Root.Resources.MergedDictionaries.Add(Ui.Theme);

            TitleBar = Ui.Find<FrameworkElement>(Root, "TitleBar");
            _pages = Ui.Find<Grid>(Root, "Pages");
            _confirmTop = Ui.Find<Decorator>(Root, "ConfirmTop");
            if (Festive.On) Dress();
            _busy = Ui.Find<Grid>(Root, "Busy");
            _busyText = Ui.Find<TextBlock>(Root, "BusyText");
            _confirm = Ui.Find<Grid>(Root, "Confirm");
            _confirmTitle = Ui.Find<TextBlock>(Root, "ConfirmTitle");
            _confirmText = Ui.Find<TextBlock>(Root, "ConfirmText");
            _confirmYes = Ui.Find<Button>(Root, "ConfirmYes");
            _confirmNo = Ui.Find<Button>(Root, "ConfirmNo");
            _confirmChoices = Ui.Find<StackPanel>(Root, "ConfirmChoices");
            _toasts = Ui.Find<StackPanel>(Root, "Toasts");
            _netChip = Ui.Find<Button>(Root, "NetChip");
            _netText = Ui.Find<TextBlock>(Root, "NetText");
            _netDot = Ui.Find<Ellipse>(Root, "NetDot");
            _updateBar = Ui.Find<Border>(Root, "UpdateBar");
            _updateText = Ui.Find<TextBlock>(Root, "UpdateText");
            _updateBtn = Ui.Find<Button>(Root, "UpdateBtn");
            _updateBtn.Click += delegate { IAppUpdate u = App as IAppUpdate; if (u != null) Do("InstallUpdate", delegate { u.InstallUpdate(); }); };
            _nickChip = Ui.Find<Button>(Root, "NickChip");
            _nickText = Ui.Find<TextBlock>(Root, "NickText");
            _settingsBtn = Ui.Find<Button>(Root, "SettingsBtn");
            _stats = Ui.Find<Grid>(Root, "Stats");
            _statsBody = Ui.Find<ScrollViewer>(Root, "StatsBody");
            _statsBtn = Ui.Find<Button>(Root, "StatsBtn");
            _statsClose = Ui.Find<Button>(Root, "StatsClose");
            _statsCopyText = Ui.Find<TextBlock>(Root, "StatsCopyText");
            _stats.SizeChanged += delegate { FitStats(); };
            _statsBtn.Click += delegate { Do("mở lịch sử đấu", OpenList); };
            _statsAll = Ui.Find<Button>(Root, "StatsAll"); _statsCopy = Ui.Find<Button>(Root, "StatsCopy"); _statsSave = Ui.Find<Button>(Root, "StatsSave");
            _statsAll.Click += delegate { Do("mở lịch sử đấu", OpenList); };
            _statsClose.Click += delegate { OpenStats(false); };
            _statsCopy.Click += delegate { Do("chép ảnh thống kê", CopyStats); };
            _statsSave.Click += delegate { Do("lưu ảnh thống kê", SaveStats); };
            _stats.PreviewKeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Escape) { OpenStats(false); e.Handled = true; } };
            MinBtn = Ui.Find<Button>(Root, "MinBtn");
            MaxBtn = Ui.Find<Button>(Root, "MaxBtn");
            CloseBtn = Ui.Find<Button>(Root, "CloseBtn");
            _maxIcon = Ui.Find<FrameworkElement>(Root, "MaxIcon");
            _restoreIcon = Ui.Find<FrameworkElement>(Root, "RestoreIcon");

            RoutedEventHandler openSetup = delegate { Do("OpenSetup", delegate { App.OpenSetup(); }); };
            _netChip.Click += openSetup;
            _nickChip.Click += openSetup;
            _settingsBtn.Click += openSetup;
            _confirmNo.Click += delegate { CloseConfirm(false); };
            _confirmYes.Click += delegate { CloseConfirm(true); };
            _confirm.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { if (_linkOpen == null) CloseConfirm(false); e.Handled = true; }      // others wait for this answer: only by its button
            };
        }

        /// <summary>Buttons of the title bar must stay clickable inside the drag area of the window.</summary>
        public IEnumerable<UIElement> TitleBarButtons()
        {
            return new UIElement[] { _statsBtn, _netChip, _nickChip, _settingsBtn, MinBtn, MaxBtn, CloseBtn };
        }

        public void SetMaximized(bool maximized)
        {
            Ui.Show(_maxIcon, !maximized);
            Ui.Show(_restoreIcon, maximized);
            MaxBtn.ToolTip = Lang.T(maximized ? "Thu về cỡ cũ" : "Phóng to");
        }

        // ------------------------------------------------------------------ calls into the app never take the window down
        public void Do(string what, Action call)
        {
            try
            {
                Ui.Log("bấm: " + what);
                call();
            }
            catch (Exception e)
            {
                Ui.Log("LỖI khi " + what + ": " + e);
                Notice("Không làm được việc vừa bấm (" + e.Message + "). Thử lại; nếu vẫn lỗi hãy gửi file nhật ký cho người cài.", CheckLevel.Bad);
            }
        }

        // ------------------------------------------------------------------ state -> picture
        public void Render(AppState s)
        {
            if (s == null) return;
            _last = s;
            try { DressPage(s); RenderCore(s); }
            catch (Exception e)
            {
                Ui.Log("LỖI khi vẽ trạng thái: " + e);
                Notice("Giao diện gặp lỗi khi cập nhật (" + e.Message + "). Chương trình vẫn chạy; hãy gửi file nhật ký cho người cài.", CheckLevel.Bad);
            }
        }

        void RenderCore(AppState s)
        {
            if (!_hadPage || _shownPage != s.Page)
            {
                Ui.Log("trang: " + s.Page);
                if (_confirm.Visibility == Visibility.Visible) { _confirmNoAction = null; CloseConfirm(false); }       // the page is gone, that is no answer
            }
            bool entering = !_hadPage || _shownPage != s.Page;
            _hadPage = true;
            _shownPage = s.Page;

            if (s.Page == Page.Setup)
            {
                if (_setup == null) { _setup = new SetupPage(this); _pages.Children.Add(_setup.Root); }
                _setup.Update(s, entering);
            }
            else if (s.Page == Page.Home)
            {
                if (_home == null) { _home = new HomePage(this); _pages.Children.Add(_home.Root); }
                _home.Update(s, entering);
            }
            else
            {
                if (_room == null) { _room = new RoomPage(this); _pages.Children.Add(_room.Root); }
                _room.Update(s, entering);
            }
            if (_setup != null) Ui.Show(_setup.Root, s.Page == Page.Setup);
            if (_home != null) Ui.Show(_home.Root, s.Page == Page.Home);
            if (_room != null) Ui.Show(_room.Root, s.Page == Page.Room);

            RenderStats(s);
            RenderLinks(s);

            // newer version
            UpdateState up = s.Update;
            Ui.Show(_updateBar, up != null && up.Phase != UpdatePhase.Restarting);
            if (up != null)
            {
                string news = string.IsNullOrEmpty(up.Notes) || Lang.Code != "vi" ? "" : "  ·  " + up.Notes;
                Ui.SetText(_updateText, up.Phase == UpdatePhase.Failed ? up.Error : "Có bản mới " + up.Version + news + (s.Room != null ? "  ·  Rời phòng rồi cập nhật." : ""));
                _updateBtn.Content = Lang.T(up.Phase == UpdatePhase.Failed ? "Thử lại" : "Cập nhật ngay");
                Ui.Show(_updateBtn, s.Room == null);
            }

            // title bar
            Settings st = s.Settings ?? new Settings();
            bool hasNick = !string.IsNullOrEmpty(st.Nickname);
            Ui.Show(_nickChip, hasNick && s.Page != Page.Setup);
            Ui.SetRaw(_nickText, st.Nickname);
            NetSummary net = NetSummary.From(s);
            Ui.Show(_netChip, s.Page != Page.Setup && s.Page != Page.Home);        // the home page has the networks beside its rooms
            Ui.SetText(_netText, net.Short);
            _netDot.Fill = Ui.B(net.Level == CheckLevel.Ok ? "Ok" : (net.Level == CheckLevel.Warn ? "Warn" : "Bad"));
            Ui.Show(_settingsBtn, s.Page != Page.Setup);
            _netChip.Opacity = 1; _nickChip.Opacity = 1;

            // busy cover
            bool busy = !string.IsNullOrEmpty(s.Busy);
            if (busy) Ui.SetText(_busyText, s.Busy);
            if (busy != (_busy.Visibility == Visibility.Visible))
            {
                Ui.Show(_busy, busy);
                SetPages();
                Ui.Log(busy ? "bận: " + s.Busy : "hết bận");
            }
        }

        public AppState State { get { return _last; } }

        void SetPages() { _pages.IsEnabled = _busy.Visibility != Visibility.Visible && _confirm.Visibility != Visibility.Visible && _stats.Visibility != Visibility.Visible; }

        // ------------------------------------------------------------------ numbers of the last match
        void RenderStats(AppState s)
        {
            if (_statsShown < 0) _statsShown = Live ? s.StatsShow : 0;
            Ui.Show(_statsBtn, App is IAppHistory && s.Page != Page.Setup);
            if (_list && s.Site != _hmDrawn) DrawList();
            if (s.Stats == null) { if (_statsDrawn != null && _ofLast) OpenStats(false); return; }
            if (s.StatsShow != _statsShown) { _statsShown = s.StatsShow; OpenStats(true); }
            else if (_statsDrawn != null && _ofLast && s.Stats != _statsDrawn) DrawStats(s.Stats);      // somebody stayed longer in the match and knows more
        }

        bool _ofLast;                                   // the sheet that is open is the one of the last match: newer numbers are drawn

        void OpenList()
        {
            if (!(App is IAppHistory)) return;
            _list = true; _ofLast = false; _statsDrawn = null;
            DrawList(); ShowStats(true);
        }

        void DrawList()
        {
            IAppHistory h = (IAppHistory)App; SiteState hm = _last == null ? null : _last.Site; _hmDrawn = hm;
            _statsBody.Content = HistoryView.List(h.History(), hm, h.PlayerId, Now(),
                delegate(MatchStats m) { Do("mở trận trong lịch sử", delegate { _list = false; DrawStats(m); ShowStats(true); }); },
                delegate(string link) { Do(link != null ? "nối trang của nhóm" : "ngắt trang của nhóm", delegate { h.ConnectSite(link); }); }, delegate(string t) { if (Live) Clipboard.SetText(t); });
            FitStats();
        }

        void ShowStats(bool open)
        {
            Ui.Show(_statsAll, _statsDrawn != null && App is IAppHistory); Ui.Show(_statsCopy, _statsDrawn != null); Ui.Show(_statsSave, _statsDrawn != null);
            Ui.Show(_stats, open); SetPages();
            if (open && Live) _statsClose.Focus();
        }

        void DrawStats(MatchStats m) { _statsDrawn = m; _statsBody.Content = StatsView.Sheet(m, Now(), Live); FitStats(); }

        /// <summary>Eight players in a small window: a little smaller instead of scrolling.</summary>
        void FitStats()
        {
            FrameworkElement e = _statsBody.Content as FrameworkElement;
            if (e == null || _stats.ActualHeight < 100) return;
            e.LayoutTransform = null; e.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double k = Math.Min((_stats.ActualHeight - 76) / e.DesiredSize.Height, (_stats.ActualWidth - 20) / e.DesiredSize.Width);
            if (k < 1) { k = Math.Max(.8, k); e.LayoutTransform = new ScaleTransform(k, k); }
        }

        void OpenStats(bool open)
        {
            if (open && (_last == null || _last.Stats == null)) return;
            _list = false; _ofLast = open;
            if (open) DrawStats(_last.Stats); else { _statsBody.Content = null; _statsDrawn = null; }
            ShowStats(open);
        }

        void CopyStats()
        {
            if (_statsDrawn == null) return;
            System.Windows.Media.Imaging.BitmapSource b = StatsView.Picture(_statsDrawn, Now());
            if (Live) Clipboard.SetImage(b);
            Flash(_statsCopyText);
        }

        public void Stop() { if (_home != null) _home.Stop(); if (_room != null) _room.Stop(); if (_snowTimer != null) _snowTimer.Stop(); }

        // ------------------------------------------------------------------ around Christmas
        void Dress()
        {
            _pages.Margin = new Thickness(0, 13, 0, 0);          // room for the lights
            _sky = new Festive.Sky(); Grid.SetRow(_sky, 3); Root.Children.Insert(Root.Children.IndexOf(_pages), _sky);
            _lights = new Festive.Lights { Height = 26, VerticalAlignment = VerticalAlignment.Top }; Grid.SetRow(_lights, 1); Grid.SetRowSpan(_lights, 3); Root.Children.Insert(Root.Children.IndexOf(_pages) + 1, _lights);
            Ui.Find<Grid>(Root, "Logo").Children.Add(Festive.Hat());
            if (!Live || !SystemParameters.ClientAreaAnimation) return;         // Windows is set to show no animations
            int n = 0; _snowTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(50) };
            _snowTimer.Tick += delegate
            {
                Window w = Window.GetWindow(Root);
                if (w == null || !w.IsVisible || w.WindowState == WindowState.Minimized || _last != null && _last.Game != null && _last.Game.Phase != GamePhase.None) return;     // nobody looks, or the PC has better things to do
                _sky.Seconds += 0.05; _sky.InvalidateVisual();
                if (++n % 18 == 0) { _lights.Beat++; _lights.InvalidateVisual(); }
            };
            _snowTimer.Start();
        }

        void DressPage(AppState s)
        {
            if (_sky == null) return;
            double foot = s.Page == Page.Room ? 66 : s.Page == Page.Setup ? 64 : 0; if (_sky.Foot != foot) { _sky.Foot = foot; _sky.InvalidateVisual(); }
            TextBlock g = Ui.Find<TextBlock>(Root, "Greeting"); g.Text = Lang.T(Festive.Greeting(Now())); Ui.Show(g, true);
        }

        void SaveStats()
        {
            if (_statsDrawn == null || !Live) return;
            Microsoft.Win32.SaveFileDialog d = new Microsoft.Win32.SaveFileDialog();
            d.Title = Lang.T("Lưu ảnh thống kê trận"); d.Filter = Lang.T("Ảnh PNG|*.png"); d.DefaultExt = ".png";
            d.FileName = "tran-" + _statsDrawn.TakenUtc.ToLocalTime().ToString("yyyy-MM-dd-HHmm", System.Globalization.CultureInfo.InvariantCulture) + ".png";
            if (d.ShowDialog(Window.GetWindow(Root)) != true) return;
            System.Windows.Media.Imaging.PngBitmapEncoder enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(StatsView.Picture(_statsDrawn, Now())));
            using (System.IO.FileStream f = System.IO.File.Create(d.FileName)) enc.Save(f);
            Notice("Đã lưu ảnh vào " + d.FileName, CheckLevel.Ok);
        }

        // ------------------------------------------------------------------ short messages
        sealed class Toast { public Border Box; public string Text; public DispatcherTimer Timer; }
        readonly List<Toast> _shown = new List<Toast>();

        public void Notice(string text, CheckLevel level)
        {
            if (string.IsNullOrEmpty(text)) return;
            Ui.Log("thông báo [" + level + "]: " + text);
            foreach (Toast old in _shown)
            {
                if (old.Text == text)
                {
                    if (old.Timer != null) { old.Timer.Stop(); old.Timer.Start(); }
                    return;
                }
            }
            while (_shown.Count >= 3) RemoveToast(_shown[0]);

            string key = level == CheckLevel.Ok ? "Ok" : (level == CheckLevel.Warn ? "Warn" : "Bad");
            Toast t = new Toast();
            t.Text = text;
            Border box = new Border();
            box.CornerRadius = new CornerRadius(4);
            box.BorderThickness = new Thickness(1);
            box.Background = Ui.B(key + "Tint");
            box.BorderBrush = Ui.B(key + "Line");
            box.Padding = new Thickness(14, 10, 12, 11);
            box.Margin = new Thickness(0, 8, 0, 0);
            box.MaxWidth = 620;
            box.MinWidth = 280;
            box.HorizontalAlignment = HorizontalAlignment.Center;
            box.Cursor = Cursors.Hand;
            box.ToolTip = Lang.T("Bấm để đóng");
            DockPanel row = new DockPanel();
            Path icon = Ui.Icon(level == CheckLevel.Ok ? "IcOk" : (level == CheckLevel.Warn ? "IcWarn" : "IcBad"), 17, Ui.B(key));
            icon.Margin = new Thickness(0, 1, 11, 0);
            icon.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(icon, Dock.Left);
            row.Children.Add(icon);
            TextBlock tb = new TextBlock();
            tb.Text = Lang.T(text);
            tb.TextWrapping = TextWrapping.Wrap;
            tb.FontSize = 13;
            tb.Foreground = Ui.B("Ink");
            row.Children.Add(tb);
            box.Child = row;
            t.Box = box;
            box.MouseLeftButtonUp += delegate { RemoveToast(t); };
            _toasts.Children.Add(box);
            _shown.Add(t);
            if (Live)
            {
                t.Timer = new DispatcherTimer();
                t.Timer.Interval = TimeSpan.FromSeconds(level == CheckLevel.Bad ? 12 : (level == CheckLevel.Warn ? 9 : 5));
                t.Timer.Tick += delegate { RemoveToast(t); };
                t.Timer.Start();
            }
        }

        void RemoveToast(Toast t)
        {
            if (t.Timer != null) t.Timer.Stop();
            _toasts.Children.Remove(t.Box);
            _shown.Remove(t);
        }

        // ------------------------------------------------------------------ question
        public bool AskOpen { get { return _confirm.Visibility == Visibility.Visible; } }

        /// <summary>The same with a sticker standing on the question.</summary>
        public void Ask(string sticker, string title, string text, string yes, string no, Action onYes)
        {
            Ask(title, text, yes, no, onYes); FrameworkElement i = Festive.Sticker(sticker, 170); i.Margin = new Thickness(0, 0, 0, 8); _confirmTop.Child = i;
        }

        public void Ask(string title, string text, string yes, string no, Action onYes)
        {
            Ui.Log("hỏi: " + title);
            _confirmTitle.Text = Lang.T(title);
            _confirmText.Text = Lang.T(text);
            _confirmYes.Content = Lang.T(yes);
            _confirmNo.Content = Lang.T(no);
            _confirmAction = onYes; _confirmNoAction = null; _linkOpen = null;
            _confirmTop.Child = null; _confirmChoices.Children.Clear(); Ui.Show(_confirmYes, true); Ui.Show(_confirmNo, true); _confirmYes.SetResourceReference(FrameworkElement.StyleProperty, "BtnDanger");
            _focusBeforeOverlay = Keyboard.FocusedElement;
            _confirm.Visibility = Visibility.Visible;
            _pages.IsEnabled = false;
            if (Live) _confirmNo.Focus();
        }

        // ------------------------------------------------------------------ questions about the ways between the players
        string _linkOpen, _linkAnswered, _pickSaid; Action _confirmNoAction;
        /// <summary>Counts the questions of this kind: the window flashes for each.</summary>
        public int LinkQuestions { get; private set; }

        void RenderLinks(AppState s)
        {
            IAppLinks app = App as IAppLinks; if (app == null) return;
            DetourAsk q = s.Page == Page.Room ? s.DetourAsk : null;
            if (q != null && q.Pick)        // the room host chooses on the network map
            {
                if (q.Key != _pickSaid) { _pickSaid = q.Key; LinkQuestions++; if (!_room.MapIsOpen) Notice(q.Text + " Mở «Sơ đồ mạng» để chọn.", CheckLevel.Warn); }
                q = null;
            }
            else _pickSaid = null;
            RoomInvite inv = s.Page == Page.Home ? s.InviteAsk : null;
            bool six = s.Page == Page.Room && s.Ip6Ask != null && q == null && inv == null && s.HelpAsk == null;
            string want = q != null ? q.Key + "|ask" : inv != null ? "inv|" + inv.Key : s.HelpAsk != null ? "help|" + s.HelpAsk.Key : six ? "ip6|ask" : null;
            if (want != _linkAnswered) _linkAnswered = null;
            if (_linkOpen != null && want != _linkOpen) { _confirmNoAction = null; CloseConfirm(false); }                     // settled without this answer
            if (want == null || _linkOpen != null || _linkAnswered != null || AskOpen || !string.IsNullOrEmpty(s.Busy)) return;
            if (six)        // three answers, each of them is remembered; "Để sau" asks again after the next start
            {
                Ask("Bật IPv6 để dễ nối thẳng với bạn bè?", "Máy này đang tắt IPv6 trong Windows. Bật lên có thể giúp nối thẳng với " + s.Ip6Ask + " thay vì phải nối nhờ. Không đụng tới modem.", "Bật", "Để sau", null);
                Ui.Show(_confirmYes, false);
                StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, -6) };
                row.Children.Add(SixButton(app, "Bật", 1, "Btn", "Bật IPv6 và để nguyên, kể cả khi đã tắt HLTPlay."));
                row.Children.Add(SixButton(app, "Chỉ bật khi chạy HLTPlay", 2, "BtnPrimary", "Mở HLTPlay thì bật, tắt HLTPlay thì trả lại như cũ."));
                row.Children.Add(SixButton(app, "Không bật", 3, "Btn", "Giữ nguyên, tiếp tục nối nhờ. Không hỏi lại nữa."));
                _confirmChoices.Children.Add(row);
                _confirmNoAction = delegate { app.SetIp6(0); }; _linkOpen = want; LinkQuestions++; return;
            }
            if (q == null && inv == null)
            {
                IAppHelp hp = App as IAppHelp; HelpAsk h = s.HelpAsk; if (hp == null) return;
                Ask(h.Title, h.Text, h.Yes, h.No, delegate { hp.AnswerHelp(h.Key, true); });
                _confirmYes.SetResourceReference(FrameworkElement.StyleProperty, "BtnPrimary"); _linkOpen = want; LinkQuestions++;
                _confirmNoAction = delegate { hp.AnswerHelp(h.Key, false); }; return;
            }
            if (q == null)
            {
                IAppPeople ppl = (IAppPeople)App; string key = inv.Key;
                Ask(inv.FromName + " mời bạn vào chơi", "«" + inv.RoomName + "», đang có " + inv.Players + "/8 người.", "Vào phòng", "Để sau", delegate { ppl.AnswerInvite(key, true); });
                _confirmTop.Child = Festive.Caller("Vào chơi anh em ơi!", 170);
                _confirmYes.SetResourceReference(FrameworkElement.StyleProperty, "BtnPrimary"); _linkOpen = want; LinkQuestions++;
                _confirmNoAction = delegate { ppl.AnswerInvite(key, false); }; return;
            }
            CheckBox always = new CheckBox { Foreground = Ui.B("Ink"), Margin = new Thickness(0, 6, 0, 0), VerticalContentAlignment = VerticalAlignment.Top, Cursor = Cursors.Hand };
            StackPanel say = new StackPanel { Margin = new Thickness(5, -2, 0, 0) };
            say.Children.Add(new TextBlock { Text = Lang.T("Luôn đồng ý, lần sau không hỏi nữa"), TextWrapping = TextWrapping.Wrap });
            say.Children.Add(new TextBlock { Text = Lang.T("Tắt được trong Cài đặt, mục «Nối nhờ qua máy này»."), FontSize = 11.5, Foreground = Ui.B("Ink3"), TextWrapping = TextWrapping.Wrap });
            always.Content = say; System.Windows.Automation.AutomationProperties.SetName(always, Lang.T("Luôn đồng ý, lần sau không hỏi nữa"));
            Ask(q.Title, q.Text, "Đồng ý", "Từ chối", delegate { app.AnswerDetour(q.Key, true); if (always.IsChecked == true) app.SetAutoCarry(true); });
            _confirmChoices.Children.Add(always);
            _confirmYes.SetResourceReference(FrameworkElement.StyleProperty, "BtnPrimary"); _linkOpen = want; LinkQuestions++;
            _confirmNoAction = delegate { app.AnswerDetour(q.Key, false); };
        }

        Button SixButton(IAppLinks app, string text, int mode, string style, string tip)
        {
            Button b = new Button { Content = Lang.T(text), Height = 36, MinWidth = 72, Margin = new Thickness(8, 0, 0, 0), ToolTip = Lang.T(tip) };
            b.SetResourceReference(FrameworkElement.StyleProperty, style);
            b.Click += delegate { _confirmAction = delegate { app.SetIp6(mode); }; CloseConfirm(true); };
            return b;
        }

        void CloseConfirm(bool yes)
        {
            if (_confirm.Visibility != Visibility.Visible) return;
            _confirm.Visibility = Visibility.Collapsed;
            SetPages();
            Action a = yes ? _confirmAction : _confirmNoAction;
            _confirmAction = _confirmNoAction = null;
            _linkAnswered = _linkOpen; _linkOpen = null;
            Ui.Log("trả lời: " + (yes ? "đồng ý" : "không"));
            if (Live && _focusBeforeOverlay != null)
            {
                try { _focusBeforeOverlay.Focus(); } catch { }
            }
            _focusBeforeOverlay = null;
            if (a != null) Do("việc đã hỏi", a);
        }

        /// <summary>True when leaving now would end a match for this player.</summary>
        public static bool MatchRunning(AppState s)
        {
            if (s == null || s.Room == null) return false;
            if (s.Room.Phase == RoomPhase.Playing || s.Room.Phase == RoomPhase.Preparing) return true;
            if (s.Game != null)
            {
                GamePhase g = s.Game.Phase;
                if (g == GamePhase.Playing || g == GamePhase.Paused || g == GamePhase.Loading || g == GamePhase.InLobby || g == GamePhase.Joining) return true;
            }
            return false;
        }

        /// <summary>The same for a button that has only an icon: a check mark for a moment.</summary>
        public void CopyText(string text, System.Windows.Shapes.Path icon)
        {
            if (string.IsNullOrEmpty(text)) return;
            try { if (Live) Clipboard.SetDataObject(text, true); }
            catch (Exception e) { Ui.Log("không chép được: " + e.Message); return; }
            icon.Data = Ui.G("IcCheck");
            if (!Live) return;
            DispatcherTimer timer = new DispatcherTimer();
            timer.Interval = TimeSpan.FromSeconds(1.6);
            timer.Tick += delegate { timer.Stop(); icon.Data = Ui.G("IcCopy"); };
            timer.Start();
        }

        /// <summary>The label says "Đã chép" for a moment.</summary>
        void Flash(TextBlock label)
        {
            string old = label.Tag as string ?? label.Text; label.Tag = old;      // a second click while it still says "Đã chép"
            label.Text = Lang.T("Đã chép");
            if (!Live) return;
            DispatcherTimer timer = new DispatcherTimer();
            timer.Interval = TimeSpan.FromSeconds(1.6);
            timer.Tick += delegate { timer.Stop(); label.Text = old; };
            timer.Start();
        }

        public void CopyText(string text, TextBlock label)
        {
            if (string.IsNullOrEmpty(text)) return;
            try
            {
                if (Live) Clipboard.SetDataObject(text, true);
                Flash(label);
            }
            catch (Exception e)
            {
                Ui.Log("không chép được: " + e.Message);
                Notice("Không chép được vào bộ nhớ tạm. Hãy tự gõ lại: " + text, CheckLevel.Warn);
            }
        }
    }

    /// <summary>One sentence about the network that is used to play together.</summary>
    internal sealed class NetSummary
    {
        public CheckLevel Level;
        public string Short;        // title bar
        public string Title;        // home page
        public string Hint;
        public AdapterInfo Adapter;
        public bool AnyVirtual;

        public static AdapterInfo Chosen(AppState s)
        {
            if (s.Adapters == null) return null;
            foreach (AdapterInfo a in s.Adapters) if (a.Id == s.AdapterId) return a;
            return null;
        }

        public static bool IsGroup(AppState s, AdapterInfo a) { return a != null && s.Vlan != null && s.Vlan.Phase == VlanPhase.Ready && !string.IsNullOrEmpty(s.Vlan.Ip) && s.Vlan.Ip == a.Ip; }
        public static string Kind(AppState s, AdapterInfo a) { return IsGroup(s, a) ? "Mạng của nhóm" : a.Kind; }

        /// <summary>The list of networks, the same on the home page and in the settings: all of them first, then the group, then the others.</summary>
        public static void Fill(ComboBox box, AppState s, ref string sig, bool wide)
        {
            List<AdapterInfo> list = new List<AdapterInfo>(s.Adapters ?? new List<AdapterInfo>());
            string now = s.AdapterId + "#" + s.AllNets; foreach (AdapterInfo a in list) now += ";" + a.Id + "," + Kind(s, a) + "," + a.Ip + "," + a.Name + "," + a.Recommended;
            if (now == sig || box.IsDropDownOpen) return;
            sig = now; box.Items.Clear(); ComboBoxItem sel = null;
            int g = list.FindIndex(delegate(AdapterInfo a) { return IsGroup(s, a); }); if (g > 0) { AdapterInfo x = list[g]; list.RemoveAt(g); list.Insert(0, x); }
            if (list.Count > 0) { sel = new ComboBoxItem { Uid = "*", Content = Lang.T("Tất cả mạng"), Tag = Lang.T(list.Count + " mạng") }; box.Items.Add(sel); }
            foreach (AdapterInfo a in list)
            {
                string label = Lang.T(Kind(s, a)); if (wide && !string.IsNullOrEmpty(a.Name) && a.Name != a.Kind) label += " (" + a.Name + ")";
                ComboBoxItem it = new ComboBoxItem { Uid = a.Id ?? "", Content = label + "  ·  " + a.Ip }; if (wide && a.Recommended) it.Tag = Lang.T("nên dùng");
                box.Items.Add(it); if (a.Id == s.AdapterId && !s.AllNets) sel = it;
            }
            box.SelectedItem = sel;
        }

        public static NetSummary From(AppState s)
        {
            NetSummary n = new NetSummary();
            AdapterInfo a = Chosen(s);
            n.Adapter = a;
            AdapterInfo best = null;
            if (s.Adapters != null)
                foreach (AdapterInfo x in s.Adapters) if (x.IsVirtualLan) { n.AnyVirtual = true; if (best == null || x.Recommended) best = x; }
            string ip = !string.IsNullOrEmpty(s.MyIp) ? s.MyIp : (a != null ? a.Ip : null);

            VlanState v = s.Vlan;
            if (v != null && v.Phase == VlanPhase.Ready && !string.IsNullOrEmpty(v.Ip) && (a == null || a.Ip == v.Ip || ip == v.Ip))
            {
                n.Level = CheckLevel.Ok;
                n.Short = "Mạng của nhóm · " + v.Ip;
                n.Title = "Mạng của nhóm đang chạy";
                int peers = v.Peers != null ? v.Peers.Count : 0;
                int relayed = 0;
                if (v.Peers != null) foreach (VlanPeer p in v.Peers) if (!p.Direct) relayed++;
                n.Hint = peers == 0
                    ? "Chưa thấy máy nào khác trong nhóm. Gửi mã nhóm cho bạn bè, họ nhập một lần là thấy phòng của nhau."
                    : "Đang thấy " + peers + " máy khác trong nhóm." + (relayed > 0 ? " " + relayed + " máy phải đi đường vòng nên có thể hơi trễ." : "");
                return n;
            }
            if (a == null)
            {
                n.Level = CheckLevel.Bad;
                n.Short = "Chưa có mạng";
                n.Title = "Chưa có mạng để chơi chung";
                n.Hint = "Không thấy kết nối mạng nào. Kiểm tra dây mạng hoặc Wi-Fi, rồi mở Cài đặt để chọn mạng.";
                return n;
            }
            if (a.IsVirtualLan)
            {
                n.Level = CheckLevel.Ok;
                n.Short = a.Kind + " · " + a.Ip;
                n.Title = "Đang dùng " + a.Kind;
                n.Hint = "Bạn bè cùng mạng " + a.Kind + " sẽ thấy phòng của nhau.";
                return n;
            }
            if (n.AnyVirtual && best != null)
            {
                n.Level = CheckLevel.Warn;
                n.Short = a.Kind + " · " + a.Ip;
                n.Title = "Đang dùng " + a.Kind + ", không phải mạng LAN ảo";
                n.Hint = "Máy này có " + best.Kind + ". Bạn bè ở nhà khác thì mở Cài đặt và chọn " + best.Kind + " để thấy nhau.";
                return n;
            }
            n.Level = CheckLevel.Warn;
            n.Short = a.Kind + " · " + a.Ip;
            n.Title = "Chưa thấy mạng LAN ảo";
            n.Hint = "Đang dùng " + a.Kind + ": chỉ máy trong cùng nhà hoặc cùng quán mới thấy nhau. Bạn bè ở nơi khác thì cả nhóm cần chung một mạng LAN ảo.";
            return n;
        }
    }
}
