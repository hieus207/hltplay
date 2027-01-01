// SetupPage.cs : name, game folder, network, window mode and the check of the PC.
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path = System.Windows.Shapes.Path;

namespace HLTPlay
{
    internal sealed class SetupPage
    {
        const string SourceUrl = "https://github.com/hieus207/hltplay";
        public readonly Grid Root;
        readonly MainView _view;
        readonly IApp _app;

        readonly TextBlock _title, _sub, _gameText, _adapterHint, _checkSummary, _fixText, _goHint, _goText;
        readonly TextBox _nick, _dir;
        readonly Button _browse, _recheck, _fix, _go;
        readonly Path _gameIcon, _adapterIcon, _goIcon;
        readonly StackPanel _suggest, _suggestBox, _checks, _vlanRow;
        readonly ComboBox _adapter;
        readonly RadioButton _modeFull, _modeWindow, _modeBorderless;
        readonly FrameworkElement _checkSpin, _fixBox, _gameInfo;

        bool _first, _updating, _enterCode;
        string _adapterSig, _suggestSig, _checkSig, _vlanSig;
        AppState _s;

        public SetupPage(MainView view)
        {
            _view = view;
            _app = view.App;
            Root = (Grid)Ui.LoadXaml("Setup.xaml");
            _title = Ui.Find<TextBlock>(Root, "Title");
            _sub = Ui.Find<TextBlock>(Root, "Sub");
            _nick = Ui.Find<TextBox>(Root, "Nick");
            _dir = Ui.Find<TextBox>(Root, "Dir");
            _browse = Ui.Find<Button>(Root, "Browse");
            _gameInfo = Ui.Find<FrameworkElement>(Root, "GameInfo");
            _gameIcon = Ui.Find<Path>(Root, "GameIcon");
            _gameText = Ui.Find<TextBlock>(Root, "GameText");
            _suggestBox = Ui.Find<StackPanel>(Root, "SuggestBox");
            _suggest = Ui.Find<StackPanel>(Root, "Suggest");
            _adapter = Ui.Find<ComboBox>(Root, "Adapter");
            _adapterIcon = Ui.Find<Path>(Root, "AdapterIcon");
            _adapterHint = Ui.Find<TextBlock>(Root, "AdapterHint");
            _modeFull = Ui.Find<RadioButton>(Root, "ModeFull");
            _modeWindow = Ui.Find<RadioButton>(Root, "ModeWindow");
            _modeBorderless = Ui.Find<RadioButton>(Root, "ModeBorderless");
            _checkSpin = Ui.Find<FrameworkElement>(Root, "CheckSpin");
            _recheck = Ui.Find<Button>(Root, "Recheck");
            _checkSummary = Ui.Find<TextBlock>(Root, "CheckSummary");
            _checks = Ui.Find<StackPanel>(Root, "Checks");
            _vlanRow = Ui.Find<StackPanel>(Root, "VlanRow");
            _fixBox = Ui.Find<FrameworkElement>(Root, "FixBox");
            _fixText = Ui.Find<TextBlock>(Root, "FixText");
            _fix = Ui.Find<Button>(Root, "Fix");
            _goIcon = Ui.Find<Path>(Root, "GoIcon");
            _goHint = Ui.Find<TextBlock>(Root, "GoHint");
            _go = Ui.Find<Button>(Root, "Go");
            _goText = Ui.Find<TextBlock>(Root, "GoText");

            _nick.LostKeyboardFocus += delegate { CommitNick(); };
            _nick.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Enter) { CommitNick(); e.Handled = true; } };
            _nick.TextChanged += delegate { if (!_updating && _s != null) UpdateGo(_s); };
            _dir.LostKeyboardFocus += delegate { CommitDir(); };
            _dir.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Enter) { CommitDir(); e.Handled = true; } };
            _browse.Click += delegate { BrowseForGame(); };
            _save = Ui.Find<TextBox>(Root, "SaveDir");
            _save.LostKeyboardFocus += delegate { CommitSave(); };
            _save.KeyDown += delegate(object o, System.Windows.Input.KeyEventArgs e) { if (e.Key == System.Windows.Input.Key.Enter) CommitSave(); };
            _version = Ui.Find<TextBlock>(Root, "Version");
            _version.Text = Lang.T("Phiên bản " + Updater.Own.ToString(3));
            Ui.Find<Button>(Root, "CheckUpdate").Click += delegate { IAppUpdate u = _app as IAppUpdate; if (u != null) _view.Do("CheckUpdate", delegate { u.CheckUpdate(); }); };
            Ui.Find<Button>(Root, "Source").ToolTip = SourceUrl;
            Ui.Find<Button>(Root, "Source").Click += delegate
            {
                _view.Do("mở GitHub", delegate { using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(SourceUrl) { UseShellExecute = true })) { } });
            };
            Ui.Find<Button>(Root, "SaveBrowse").Click += delegate { BrowseForSave(); };
            _adapter.SelectionChanged += delegate
            {
                if (_updating) return;
                ComboBoxItem it = _adapter.SelectedItem as ComboBoxItem;
                if (it != null) { string id = it.Uid; _view.Do("SetAdapter", delegate { _app.SetAdapter(id); }); }
            };
            _modeFull.Checked += delegate { if (!_updating) _view.Do("SetDisplay full", delegate { _app.SetDisplay(DisplayMode.Full); }); };
            _modeWindow.Checked += delegate { if (!_updating) _view.Do("SetDisplay cửa sổ", delegate { _app.SetDisplay(DisplayMode.Window); }); };
            Ui.Find<Button>(Root, "DdrawRemove").Click += delegate { IAppHelp h = _app as IAppHelp; if (h != null) _view.Do("RemoveDdraw", delegate { h.RemoveDdraw(); }); };
            _modeBorderless.Checked += delegate { if (!_updating) _view.Do("SetDisplay không viền", delegate { _app.SetDisplay(DisplayMode.Borderless); }); };
            ComboBox lang = Ui.Find<ComboBox>(Root, "Language");
            foreach (KeyValuePair<string, string> l in Lang.All()) lang.Items.Add(new ComboBoxItem { Uid = l.Key, Content = l.Value, IsSelected = l.Key == Lang.Code });
            lang.SelectionChanged += delegate
            {
                ComboBoxItem it = lang.SelectedItem as ComboBoxItem; IAppLanguage a = _app as IAppLanguage;
                if (it != null && a != null && it.Uid != Lang.Code) _view.Do("SetLanguage " + it.Uid, delegate { a.SetLanguage(it.Uid); });
            };
            Ui.Find<ScrollViewer>(Root, "Scroll").SizeChanged += delegate { FitSticker(); };
            Ui.Find<Button>(Root, "OtherDirs").Click += delegate { _otherDirs = !_otherDirs; if (_s != null) UpdateSuggest(_s, _s.Settings ?? new Settings()); };
            Ui.Find<RadioButton>(Root, "CloseHides").Checked += delegate { CloseQuits(false); };
            Ui.Find<RadioButton>(Root, "CloseQuits").Checked += delegate { CloseQuits(true); };
            Ui.Find<RadioButton>(Root, "LookNoel").Checked += delegate { Look(false); }; Ui.Find<RadioButton>(Root, "LookPlain").Checked += delegate { Look(true); };
            Ui.Find<RadioButton>(Root, "CarryAsk").Checked += delegate { Carry(false); };
            Ui.Find<RadioButton>(Root, "CarryAuto").Checked += delegate { Carry(true); };
            Ui.Find<RadioButton>(Root, "SixOn").Checked += delegate { Six(1); }; Ui.Find<RadioButton>(Root, "SixRun").Checked += delegate { Six(2); }; Ui.Find<RadioButton>(Root, "SixOff").Checked += delegate { Six(3); };
            _recheck.Click += delegate { _view.Do("RecheckSetup", delegate { _app.RecheckSetup(); }); };
            _fix.Click += delegate { _view.Do("FixSetup", delegate { _app.FixSetup(); }); };
            _go.Click += delegate
            {
                if (_nick.Text.Trim().Length == 0) { _view.Do("AskNick", delegate { AskNick(true); }); return; }
                CommitNick();
                CommitSave();
                _view.Do("GoHome", delegate { _app.GoHome(); });
            };
        }

        void CloseQuits(bool on) { IAppTray t = _app as IAppTray; if (!_updating && t != null) _view.Do("SetCloseQuits " + on, delegate { t.SetCloseQuits(on); }); }

        void Look(bool plain) { IAppLook l = _app as IAppLook; if (!_updating && l != null) _view.Do("SetPlainLook " + plain, delegate { l.SetPlainLook(plain); }); }
        void Six(int mode) { IAppLinks l = _app as IAppLinks; if (!_updating && l != null) _view.Do("SetIp6 " + mode, delegate { l.SetIp6(mode); }); }
        void Carry(bool on) { IAppLinks l = _app as IAppLinks; if (!_updating && l != null) _view.Do("SetAutoCarry " + on, delegate { l.SetAutoCarry(on); }); }

        bool _asking, _otherDirs;
        /// <summary>Without a name nobody gets on: the box glows and says so, and the button at the bottom leads back to it.</summary>
        void ShowNickAsk(bool on)
        {
            if (on == _asking) return;
            _asking = on;
            FrameworkElement glow = Ui.Find<FrameworkElement>(Root, "NickGlow"), ask = Ui.Find<FrameworkElement>(Root, "NickAsk");
            glow.Visibility = ask.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            glow.BeginAnimation(UIElement.OpacityProperty, on && _view.Live ? new DoubleAnimation(1, 0.15, TimeSpan.FromMilliseconds(650)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever } : null);
        }

        void AskNick(bool shake)
        {
            if (!_view.Live) return;
            _nick.BringIntoView(); _nick.Focus();
            if (!shake) return;
            DoubleAnimationUsingKeyFrames k = new DoubleAnimationUsingKeyFrames(); int i = 0;
            foreach (double x in new double[] { 0, -9, 9, -7, 7, -4, 4, 0 }) k.KeyFrames.Add(new LinearDoubleKeyFrame(x, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(60 * i++))));
            ((TranslateTransform)Ui.Find<FrameworkElement>(Root, "NickBox").RenderTransform).BeginAnimation(TranslateTransform.XProperty, k);
        }

        void CommitNick()
        {
            if (_s == null) return;
            string t = _nick.Text.Trim();
            string cur = _s.Settings != null ? (_s.Settings.Nickname ?? "") : "";
            if (t.Length == 0 || t == cur) return;
            _view.Do("SetNickname", delegate { _app.SetNickname(t); });
        }

        void CommitDir()
        {
            if (_s == null) return;
            string t = _dir.Text.Trim().Trim('"');
            string cur = _s.Settings != null ? (_s.Settings.GameDir ?? "") : "";
            if (t.Length == 0 || string.Equals(t, cur, StringComparison.OrdinalIgnoreCase)) return;
            // somebody pasted the path of the exe: take its folder
            try { if (t.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) t = System.IO.Path.GetDirectoryName(t); } catch { }
            if (string.IsNullOrEmpty(t)) return;
            _view.Do("SetGameDir", delegate { _app.SetGameDir(t); });
        }

        readonly TextBox _save;
        readonly TextBlock _version;

        void CommitSave()
        {
            if (_s == null) return;
            string t = _save.Text.Trim().Trim('"');
            if (t.Length == 0) { _save.Text = _s.SaveDir ?? ""; return; }
            if (string.Equals(t.TrimEnd('\\'), _s.SaveDir ?? "", StringComparison.OrdinalIgnoreCase)) return;      // the suggestion is taken with the big button
            _view.Do("SetSaveDir", delegate { _app.SetSaveDir(t); });
        }

        sealed class Owner : System.Windows.Forms.IWin32Window { public IntPtr H; public IntPtr Handle { get { return H; } } }

        void BrowseForSave()
        {
            try
            {
                using (System.Windows.Forms.FolderBrowserDialog dlg = new System.Windows.Forms.FolderBrowserDialog())
                {
                    dlg.Description = Lang.T("Chọn thư mục để lưu các trận đấu (tên không dấu)");
                    dlg.ShowNewFolderButton = true;
                    string cur = _save.Text.Trim();
                    try { while (!string.IsNullOrEmpty(cur) && !Directory.Exists(cur)) cur = System.IO.Path.GetDirectoryName(cur); } catch { cur = null; }
                    if (!string.IsNullOrEmpty(cur)) dlg.SelectedPath = cur;
                    Window w = Window.GetWindow(Root);
                    Owner own = new Owner { H = w == null ? IntPtr.Zero : new System.Windows.Interop.WindowInteropHelper(w).Handle };
                    if (dlg.ShowDialog(own) != System.Windows.Forms.DialogResult.OK || string.IsNullOrEmpty(dlg.SelectedPath)) return;
                    string dir = dlg.SelectedPath;
                    Ui.Log("chọn thư mục lưu: " + dir);
                    _view.Do("SetSaveDir", delegate { _app.SetSaveDir(dir); });
                }
            }
            catch (Exception e)
            {
                Ui.Log("LỖI hộp chọn thư mục lưu: " + e);
                _view.Notice("Không mở được hộp chọn thư mục. Hãy gõ đường dẫn vào ô bên cạnh rồi bấm Enter.", CheckLevel.Warn);
            }
        }

        void BrowseForGame()
        {
            try
            {
                Microsoft.Win32.OpenFileDialog dlg = new Microsoft.Win32.OpenFileDialog();
                dlg.Title = Lang.T("Chỉ tới file chạy game (EMPIRESX.EXE) trong thư mục Đế Chế");
                dlg.Filter = Lang.T("File chạy Đế Chế (Empires*.exe)|Empires*.exe|Mọi file chạy (*.exe)|*.exe");
                dlg.CheckFileExists = true;
                string cur = _dir.Text.Trim();
                try { if (cur.Length > 0 && Directory.Exists(cur)) dlg.InitialDirectory = cur; } catch { }
                Window owner = Window.GetWindow(Root);
                bool? ok = owner != null ? dlg.ShowDialog(owner) : dlg.ShowDialog();
                if (ok != true) return;
                string dir = System.IO.Path.GetDirectoryName(dlg.FileName);
                if (string.IsNullOrEmpty(dir)) return;
                Ui.Log("chọn thư mục game: " + dir);
                _dir.Text = dir;
                _view.Do("SetGameDir", delegate { _app.SetGameDir(dir); });
            }
            catch (Exception e)
            {
                Ui.Log("LỖI hộp chọn thư mục: " + e);
                _view.Notice("Không mở được hộp chọn thư mục. Hãy dán đường dẫn thư mục game vào ô bên cạnh rồi bấm Enter.", CheckLevel.Warn);
            }
        }

        public void Update(AppState s, bool entering)
        {
            _s = s;
            _updating = true;
            try
            {
                Settings st = s.Settings ?? new Settings();
                if (entering)
                {
                    _enterCode = false; _otherDirs = false;
                    _first = string.IsNullOrEmpty(st.Nickname) || string.IsNullOrEmpty(st.GameDir);
                    _save.Text = s.SaveDir ?? "";
                    _nick.Text = st.Nickname ?? "";
                    _dir.Text = st.GameDir ?? "";
                    if (_nick.Text.Length == 0) Root.Dispatcher.BeginInvoke((Action)delegate { AskNick(false); }, DispatcherPriority.Input);
                }
                _title.Text = Lang.T(_first ? "Chào mừng đến HLTPlay" : "Cài đặt");
                _sub.Text = Lang.T("Làm một lần: đặt tên, chỉ thư mục game, để máy tự kiểm tra. Xong là vào sảnh chơi với anh em.");
                Ui.Show(_sub, _first); Ui.Show(Ui.Find<FrameworkElement>(Root, "Options"), !_first);
                _goText.Text = Lang.T(_first ? "Vào sảnh" : s.Room != null ? "Xong, về phòng" : "Xong, về sảnh");
                Ui.SyncBox(_nick, st.Nickname);
                Ui.SyncBox(_dir, st.GameDir);
                Ui.SyncBox(_save, s.SaveDir);

                UpdateGame(s, st);
                UpdateSuggest(s, st);
                UpdateAdapters(s);

                Ui.Find<RadioButton>(Root, "CloseHides").IsChecked = !st.CloseQuits; Ui.Find<RadioButton>(Root, "CloseQuits").IsChecked = st.CloseQuits;
                bool look = _app is IAppLook && Festive.Season(_view.Now()); Ui.Show(Ui.Find<FrameworkElement>(Root, "LookBox"), look); Ui.Show(Ui.Find<FrameworkElement>(Root, "LookLabel"), look);
                Ui.Find<RadioButton>(Root, "LookNoel").IsChecked = !st.PlainLook; Ui.Find<RadioButton>(Root, "LookPlain").IsChecked = st.PlainLook;
                Ui.Find<RadioButton>(Root, "CarryAsk").IsChecked = !st.AutoCarry; Ui.Find<RadioButton>(Root, "CarryAuto").IsChecked = st.AutoCarry;
                // IPv6: nothing lit = not chosen yet, the question comes when it could help; a card that has it by itself leaves nothing to choose
                Ui.Find<RadioButton>(Root, "SixOn").IsChecked = st.Ip6Mode == 1; Ui.Find<RadioButton>(Root, "SixRun").IsChecked = st.Ip6Mode == 2; Ui.Find<RadioButton>(Root, "SixOff").IsChecked = st.Ip6Mode == 3;
                foreach (string n in new[] { "SixOn", "SixRun", "SixOff" }) Ui.Find<RadioButton>(Root, n).IsEnabled = !s.Ip6Fixed;
                TextBlock note = Ui.Find<TextBlock>(Root, "SixNote"); note.Text = Lang.T(s.Ip6Note ?? ""); Ui.Show(note, !string.IsNullOrEmpty(s.Ip6Note));
                _modeFull.IsChecked = st.Display == DisplayMode.Full;
                _modeWindow.IsChecked = st.Display == DisplayMode.Window;
                _modeBorderless.IsChecked = st.Display == DisplayMode.Borderless;

                Ui.Show(Ui.Find<DockPanel>(Root, "DdrawRow"), st.UseDdraw);

                UpdateChecks(s);
                UpdateVlan(s);
                UpdateGo(s);
            }
            finally { _updating = false; }
        }

        void UpdateGame(AppState s, Settings st)
        {
            GameInstall g = s.Setup != null ? s.Setup.Game : null;
            if (string.IsNullOrEmpty(st.GameDir))
            {
                SetLine(_gameIcon, _gameText, CheckLevel.Warn, "Chưa chọn thư mục game.");
            }
            else if (g == null)
            {
                SetLine(_gameIcon, _gameText, CheckLevel.Warn, s.Setup == null ? "Đang kiểm tra thư mục game này…" : "Chưa xem được thư mục này. Bấm «Kiểm tra lại».");
                _gameIcon.Data = Ui.G("IcInfo"); _gameIcon.Fill = Ui.B("Ink3");
            }
            else if (!string.IsNullOrEmpty(g.Problem))
            {
                SetLine(_gameIcon, _gameText, CheckLevel.Bad, g.Problem);
            }
            else
            {
                List<string> groups = new List<string>();
                foreach (GameVariant v in g.Variants)
                {
                    string n = Ui.GroupName(v.DataGroup);
                    if (!groups.Contains(n)) groups.Add(n);
                }
                string kind = g.Kind == GameKind.HD ? "Bản HD" : (g.Kind == GameKind.R2R ? "Bản R2R (gốc)" : "Đế Chế");
                string text = kind + ", dùng được.";
                if (groups.Count > 0) text += " Bộ dữ liệu: " + string.Join(", ", groups.ToArray()) + ".";
                SetLine(_gameIcon, _gameText, CheckLevel.Ok, text); _dir.ToolTip = Lang.T(text + " Bản HD và R2R chơi chung với nhau được.");
            }
        }

        static void SetLine(Path icon, TextBlock text, CheckLevel level, string value)
        {
            icon.Data = Ui.G(level == CheckLevel.Ok ? "IcOk" : (level == CheckLevel.Warn ? "IcWarn" : "IcBad"));
            icon.Fill = Ui.B(level == CheckLevel.Ok ? "Ok" : (level == CheckLevel.Warn ? "Warn" : "Bad"));
            text.Text = Lang.T(value ?? "");
        }

        void UpdateSuggest(AppState s, Settings st)
        {
            List<string> list = new List<string>();
            if (s.GameFolders != null)
                foreach (string f in s.GameFolders)
                {
                    if (string.IsNullOrEmpty(f)) continue;
                    if (st.GameDir != null && string.Equals(f.TrimEnd('\\'), st.GameDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) continue;
                    if (list.Count < 3) list.Add(f);
                }
            string sig = string.Join("|", list.ToArray());
            // with a folder that works the others wait behind a small button
            bool works = s.Setup != null && s.Setup.Game != null && string.IsNullOrEmpty(s.Setup.Game.Problem) && !string.IsNullOrEmpty(st.GameDir);
            Button other = Ui.Find<Button>(Root, "OtherDirs"); Ui.Show(other, works && list.Count > 0);
            other.ToolTip = Lang.T("Thấy " + list.Count + " thư mục khác trên máy"); Ui.Find<Path>(Root, "OtherDirsIcon").RenderTransform = new ScaleTransform(1, _otherDirs ? -1 : 1, 5.5, 5.5);
            Ui.Show(_suggestBox, list.Count > 0 && (!works || _otherDirs));
            if (sig == _suggestSig) return;
            _suggestSig = sig;
            _suggest.Children.Clear();
            foreach (string f in list)
            {
                string folder = f;
                Button b = new Button();
                b.Style = Ui.S("BtnRow");
                b.Margin = new Thickness(0, 0, 0, 6);
                b.ToolTip = folder;
                DockPanel row = new DockPanel();
                row.Margin = new Thickness(11, 7, 11, 8);
                Path ic = Ui.Icon("IcFolder", 14, Ui.B("BronzeDim"));
                ic.Margin = new Thickness(0, 0, 10, 0);
                DockPanel.SetDock(ic, Dock.Left);
                row.Children.Add(ic);
                TextBlock t = new TextBlock();
                t.Text = Ui.ShortPath(folder, 58);
                t.TextTrimming = TextTrimming.CharacterEllipsis;
                t.Foreground = Ui.B("Ink");
                row.Children.Add(t);
                b.Content = row;
                b.Click += delegate
                {
                    _dir.Text = folder; _otherDirs = false;
                    _view.Do("SetGameDir (gợi ý)", delegate { _app.SetGameDir(folder); });
                };
                _suggest.Children.Add(b);
            }
        }

        void UpdateAdapters(AppState s)
        {
            List<AdapterInfo> list = s.Adapters ?? new List<AdapterInfo>();
            NetSummary.Fill(_adapter, s, ref _adapterSig, true);
            _adapter.IsEnabled = list.Count > 0 && s.Room == null;
            NetSummary n = NetSummary.From(s);
            string hint = n.Hint;
            if (n.Level == CheckLevel.Ok && n.Adapter != null && n.Adapter.IsVirtualLan) hint = "Bạn bè cùng mạng " + n.Adapter.Kind + " sẽ thấy phòng của nhau.";
            if (s.AllNets && list.Count > 1 && n.Adapter != null) hint = "Tìm phòng trên mọi mạng của máy. Phòng bạn tạo thì mở trên: " + NetSummary.Kind(s, n.Adapter) + ".";
            if (s.Room != null) hint = "Đang ở trong phòng nên mạng giữ nguyên. Muốn đổi thì rời phòng trước.";
            if (list.Count == 0) hint = "Không thấy kết nối mạng nào. Cắm dây mạng hoặc bật Wi-Fi, rồi bấm «Kiểm tra lại».";
            SetLine(_adapterIcon, _adapterHint, n.Level, hint); _adapter.ToolTip = Lang.T(hint);
            Ui.Show(Ui.Find<FrameworkElement>(Root, "AdapterLine"), n.Level != CheckLevel.Ok || list.Count == 0);       // a line only for what is wrong
        }

        void UpdateChecks(AppState s)
        {
            Ui.Show(_checkSpin, s.SetupBusy || s.Setup == null);
            _recheck.IsEnabled = !s.SetupBusy && s.Setup != null;
            _fix.IsEnabled = !s.SetupBusy;

            string sig = s.Setup == null ? "null" : "";
            int bad = 0, warn = 0, fixable = 0;
            if (s.Setup != null)
                foreach (CheckItem c in s.Setup.Items)
                {
                    sig += c.Key + "|" + c.Level + "|" + c.Title + "|" + c.Detail + "|" + c.Action + "|" + s.SetupBusy + "|" + HideLanItem(s, _app, c) + ";";
                    if (c.Level == CheckLevel.Bad) bad++;
                    if (c.Level == CheckLevel.Warn) warn++;
                    if (c.Level != CheckLevel.Ok && c.Fixable) fixable++;
                }

            if (s.Setup == null) _checkSummary.Text = Lang.T("Đang kiểm tra, vài giây thôi…");
            else if (s.SetupBusy) _checkSummary.Text = Lang.T("Đang làm việc, chờ một chút…");
            else if (!s.Setup.CanPlay) _checkSummary.Text = Lang.T("Chưa có game dùng được.");
            else if (bad > 0) _checkSummary.Text = Lang.T("Còn " + bad + " mục đỏ nên sửa, không sửa thì có thể không vào được trận.");
            else if (warn > 0) _checkSummary.Text = Lang.T("Chơi được. Có " + warn + " gợi ý, không bắt buộc.");
            else _checkSummary.Text = Lang.T("Máy đã sẵn sàng để chơi.");
            _checkSummary.Foreground = Ui.B(s.Setup == null || s.SetupBusy ? "Ink2" : (bad > 0 ? "Bad" : (warn > 0 ? "Warn" : "Ok")));

            Ui.Show(_fixBox, fixable > 0);
            _fixText.Text = Lang.T(fixable == 1
                ? "Có 1 mục chương trình tự sửa được. Windows sẽ hỏi quyền quản trị một lần, bấm «Yes»."
                : "Có " + fixable + " mục chương trình tự sửa được. Windows sẽ hỏi quyền quản trị một lần, bấm «Yes».");

            if (sig == _checkSig) return;
            _checkSig = sig;
            _checks.Children.Clear();
            if (s.Setup == null) return;
            bool firstRow = true;
            foreach (CheckItem c in s.Setup.Items)
            {
                if (HideLanItem(s, _app, c)) continue;
                Border row = new Border();
                row.BorderBrush = Ui.B("Line");
                row.BorderThickness = new Thickness(0, firstRow ? 0 : 1, 0, 0);
                row.Padding = new Thickness(0, 6, 0, 7);
                firstRow = false;
                DockPanel d = new DockPanel();
                string key = c.Level == CheckLevel.Ok ? "Ok" : (c.Level == CheckLevel.Warn ? "Warn" : "Bad");
                Path ic = Ui.Icon("Ic" + key, 17, Ui.B(key));
                ic.VerticalAlignment = VerticalAlignment.Top;
                ic.Margin = new Thickness(0, 1, 12, 0);
                DockPanel.SetDock(ic, Dock.Left);
                d.Children.Add(ic);
                StackPanel sp = new StackPanel();
                TextBlock t = new TextBlock();
                t.Text = Lang.T(c.Title ?? "");
                t.FontWeight = FontWeights.SemiBold;
                t.FontSize = 13;
                t.TextWrapping = TextWrapping.Wrap;
                sp.Children.Add(t);
                bool fine = c.Level == CheckLevel.Ok && c.Action == null; if (fine && !string.IsNullOrEmpty(c.Detail)) row.ToolTip = Lang.T(c.Detail);
                if (!string.IsNullOrEmpty(c.Detail) && !fine)
                {
                    TextBlock dt = new TextBlock();
                    dt.Text = Lang.T(c.Detail);
                    dt.Style = Ui.S("Small");
                    dt.Margin = new Thickness(0, 2, 0, 0);
                    if (c.Level == CheckLevel.Ok) dt.Foreground = Ui.B("Ink3");
                    sp.Children.Add(dt);
                }
                if (c.Action == "firewall-allow" && _app is IAppVlan)
                {
                    WrapPanel w = new WrapPanel(); w.Margin = new Thickness(0, 7, 0, 0);
                    VlanButton(w, "Cho phép qua tường lửa", "Btn", delegate { _view.Do("AllowFirewall", delegate { ((IAppVlan)_app).AllowFirewall(); }); });
                    sp.Children.Add(w);
                }
                if (c.Action == "firewall-on" && _app is IAppVlan)
                {
                    WrapPanel w = new WrapPanel(); w.Margin = new Thickness(0, 7, 0, 0);
                    VlanButton(w, "Bật tường lửa", "Btn", delegate { _view.Ask("Bật tường lửa Windows?", "Client bật tường lửa cho mọi loại mạng và cho phép HLTPlay cùng game. Phần mềm khác đang nhận kết nối từ ngoài, như AnyDesk, có thể hỏi lại quyền hoặc cần bạn cho phép riêng. Windows sẽ hỏi quyền quản trị, bấm «Yes».", "Bật tường lửa", "Thôi", delegate { _view.Do("TurnOnFirewall", delegate { ((IAppVlan)_app).TurnOnFirewall(); }); }); });
                    sp.Children.Add(w);
                }
                d.Children.Add(sp);
                row.Child = d;
                _checks.Children.Add(row);
            }
        }

        // ------------------------------------------------------------------ the group as one line of the check list
        static bool VlanShown(AppState s, IApp app) { return s.Vlan != null && app is IAppVlan; }

        /// <summary>The line "lan" of the check says the same as the group line, except when another virtual LAN makes it fine.</summary>
        static bool HideLanItem(AppState s, IApp app, CheckItem c)
        {
            if (c.Key != "lan" || !VlanShown(s, app)) return false;
            return !(c.Level == CheckLevel.Ok && s.Vlan.Phase != VlanPhase.Ready);
        }

        void UpdateVlan(AppState s)
        {
            bool show = VlanShown(s, _app) && s.Setup != null;
            Ui.Show(_vlanRow, show);
            if (!show) { _vlanSig = null; return; }
            VlanState v = s.Vlan;
            IAppVlan vapp = (IAppVlan)_app;
            bool otherLan = false;
            foreach (CheckItem c in s.Setup.Items) if (c.Key == "lan" && c.Level == CheckLevel.Ok && v.Phase != VlanPhase.Ready) otherLan = true;
            bool canEnter = v.Phase == VlanPhase.NoGroup || v.Phase == VlanPhase.Failed || v.Phase == VlanPhase.Ready || v.Phase == VlanPhase.Connecting;
            if (!canEnter) _enterCode = false;
            string title = VlanUi.LineTitle(v), detail = VlanUi.LineDetail(v);
            string sig = title + "|" + detail + "|" + v.Phase + "|" + v.FirewallOff + "|" + _enterCode + "|" + otherLan + "|" + s.SetupBusy;
            sig += s.PathMissing + "" + s.PathOld + s.PathBusy; if (sig == _vlanSig) return;
            _vlanSig = sig;
            _vlanRow.Children.Clear();

            CheckLevel level = VlanUi.Level(v);
            string key = level == CheckLevel.Ok ? "Ok" : (level == CheckLevel.Bad ? "Bad" : "Warn");
            string icon = "Ic" + key;
            if (otherLan && level != CheckLevel.Bad) { key = "Ink3"; icon = "IcInfo"; detail = "Không bắt buộc, vì máy đã có mạng LAN ảo khác. " + detail; }
            Border row = new Border();
            row.BorderBrush = Ui.B("Line");
            row.BorderThickness = new Thickness(0, 1, 0, 0);
            row.Padding = new Thickness(0, 6, 0, 0);
            DockPanel d = new DockPanel();
            Path ic = Ui.Icon(icon, 17, Ui.B(key));
            ic.VerticalAlignment = VerticalAlignment.Top;
            ic.Margin = new Thickness(0, 1, 12, 0);
            DockPanel.SetDock(ic, Dock.Left);
            d.Children.Add(ic);
            StackPanel sp = new StackPanel();
            TextBlock t = new TextBlock();
            t.Text = Lang.T(title); t.FontWeight = FontWeights.SemiBold; t.FontSize = 13; t.TextWrapping = TextWrapping.Wrap;
            sp.Children.Add(t);
            if (!string.IsNullOrEmpty(detail))
            {
                TextBlock dt = new TextBlock();
                dt.Text = Lang.T(detail); dt.Style = Ui.S("Small"); dt.Margin = new Thickness(0, 2, 0, 0);
                if (level == CheckLevel.Ok) dt.Foreground = Ui.B("Ink3");
                sp.Children.Add(dt);
            }
            if (_enterCode)
            {
                Grid g = new Grid();
                g.Margin = new Thickness(0, 8, 0, 0);
                g.ColumnDefinitions.Add(new ColumnDefinition());
                ColumnDefinition c1 = new ColumnDefinition(); c1.Width = GridLength.Auto; g.ColumnDefinitions.Add(c1);
                ColumnDefinition c2 = new ColumnDefinition(); c2.Width = GridLength.Auto; g.ColumnDefinitions.Add(c2);
                TextBox box = new TextBox();
                box.MaxLength = 24; box.Tag = Lang.T("Mã anh em gửi, ví dụ 7K3F-9QX2");
                Action join = delegate
                {
                    string code = box.Text.Trim();
                    if (code.Length == 0) { _view.Notice("Hãy nhập mã nhóm anh em gửi cho bạn.", CheckLevel.Warn); return; }
                    _enterCode = false;
                    _view.Do("SetGroupCode", delegate { vapp.SetGroupCode(code); });
                    if (_s != null) UpdateVlan(_s);
                };
                box.KeyDown += delegate(object o, KeyEventArgs e) { if (e.Key == Key.Enter) { join(); e.Handled = true; } };
                g.Children.Add(box);
                Button ok = new Button(); ok.Style = Ui.S("BtnPrimary"); ok.Content = Lang.T("Vào nhóm"); ok.Margin = new Thickness(8, 0, 0, 0);
                ok.Click += delegate { join(); };
                Grid.SetColumn(ok, 1); g.Children.Add(ok);
                Button no = new Button(); no.Style = Ui.S("BtnGhost"); no.Content = Lang.T("Thôi");
                no.Click += delegate { _enterCode = false; if (_s != null) UpdateVlan(_s); };
                Grid.SetColumn(no, 2); g.Children.Add(no);
                sp.Children.Add(g);
                if (_view.Live) box.Loaded += delegate { box.Focus(); };
            }
            else
            {
                WrapPanel w = new WrapPanel();
                w.Margin = new Thickness(0, 7, 0, 0);
                Action enter = delegate { _enterCode = true; if (_s != null) UpdateVlan(_s); };
                Action newGroup = delegate
                {
                    Action go = delegate { _view.Do("NewGroup", delegate { vapp.NewGroup(); }); };
                    VlanState cur = _s != null ? _s.Vlan : null;
                    if (cur != null && !string.IsNullOrEmpty(cur.GroupCode))
                        _view.Ask("Tạo nhóm mới?", "Máy bạn sẽ rời nhóm " + cur.GroupCode + " và nhận một mã mới. Anh em phải nhập mã mới thì mới thấy nhau.", "Tạo nhóm mới", "Thôi", go);
                    else go();
                };
                if (v.Phase == VlanPhase.NotInstalled) VlanButton(w, "Cài mạng của nhóm", otherLan ? "Btn" : "BtnPrimary", delegate { _view.Do("InstallVlan", delegate { vapp.InstallVlan(); }); });
                else if (v.Phase == VlanPhase.ServiceDown) VlanButton(w, "Thử lại", "Btn", delegate { _view.Do("ReconnectVlan", delegate { vapp.ReconnectVlan(); }); });
                else if (v.Phase == VlanPhase.Failed)
                {
                    VlanButton(w, "Thử lại", "Btn", delegate { _view.Do("ReconnectVlan", delegate { vapp.ReconnectVlan(); }); });
                    VlanButton(w, "Nhập mã nhóm", "Btn", enter);
                }
                else if (v.Phase == VlanPhase.NoGroup)
                {
                    VlanButton(w, "Tạo nhóm mới", "BtnPrimary", newGroup);
                    VlanButton(w, "Nhập mã nhóm", "Btn", enter);
                }
                else if (v.Phase == VlanPhase.Ready || v.Phase == VlanPhase.Connecting)
                {
                    string code = v.GroupCode;
                    VlanButton(w, "Chép mã", "Btn", delegate
                    {
                        if (_view.Live) { try { Clipboard.SetDataObject(code ?? "", true); } catch { } }
                        _view.Notice("Đã chép mã nhóm " + code + ". Dán vào Zalo gửi anh em.", CheckLevel.Ok);
                    });
                    VlanButton(w, "Nhập mã nhóm", "Btn", enter);
                    VlanButton(w, "Tạo nhóm mới", "Btn", newGroup);
                }
                IAppLinks links = _view.App as IAppLinks;
                if (links != null && _s != null && _s.PathMissing)
                {
                    Button p = VlanButton(w, _s.PathOld ? "Cập nhật phần mạng" : "Cài phần nối vòng", "Btn", delegate { _view.Do("InstallPath", delegate { links.InstallPath(); }); });
                    p.IsEnabled = !_s.PathBusy; p.ToolTip = Lang.T(_s.PathOld ? "Để vào nhóm và đổi nhóm nhanh hơn. Windows hỏi Yes/No một lần." : "Khi hai người nối thẳng với nhau yếu, client cho họ nối nhờ một người khác trong phòng. Windows hỏi Yes/No một lần.");
                }
                if (v.Phase == VlanPhase.NoGroup || v.Phase == VlanPhase.Failed || v.Phase == VlanPhase.Ready)
                    VlanButton(w, "Gỡ mạng của nhóm", "Btn", delegate
                    {
                        _view.Ask("Gỡ mạng của nhóm?", "Client rời nhóm và gỡ ZeroTier One mà nó đã cài. ZeroTier do bạn tự cài từ trước thì được giữ lại. Muốn chơi từ xa lại thì phải cài lại và nhập mã nhóm.", "Gỡ", "Thôi",
                            delegate { _view.Do("RemoveVlan", delegate { vapp.RemoveVlan(); }); });
                    });
                if (w.Children.Count > 0) sp.Children.Add(w);
            }
            d.Children.Add(sp);
            row.Child = d;
            _vlanRow.Children.Add(row);
        }

        Button VlanButton(WrapPanel w, string text, string style, Action click)
        {
            Button b = new Button();
            b.Style = Ui.S(style);
            b.Content = Lang.T(text);
            b.Height = 28; b.Padding = new Thickness(11, 0, 11, 0); b.FontSize = 12;
            b.Margin = new Thickness(0, 0, 8, 6);
            b.IsEnabled = _s == null || !_s.SetupBusy;
            b.Click += delegate { click(); };
            w.Children.Add(b); return b;
        }

        bool _fine;
        /// <summary>Only when the page still fits into the window with him.</summary>
        void FitSticker()
        {
            Decorator d = Ui.Find<Decorator>(Root, "ReadySticker"); bool show = _fine && Ui.Find<ScrollViewer>(Root, "Scroll").ActualHeight >= 540 && !_enterCode;
            if (show && d.Child == null) d.Child = Festive.Sticker("moianh", 124); Ui.Show(d, show);
        }

        void UpdateGo(AppState s)
        {
            Settings st = s.Settings ?? new Settings();
            bool hasNick = _nick.Text.Trim().Length > 0;
            GameInstall g = s.Setup != null ? s.Setup.Game : null;
            bool gameOk = g != null && string.IsNullOrEmpty(g.Problem) && !string.IsNullOrEmpty(st.GameDir);
            CheckLevel level; string hint;
            if (!hasNick) { level = CheckLevel.Warn; hint = "Hãy đặt tên của bạn trước."; }
            else if (s.Setup == null) { level = CheckLevel.Warn; hint = "Đang kiểm tra máy, chờ vài giây…"; }
            else if (!gameOk) { level = CheckLevel.Warn; hint = "Chưa có thư mục game dùng được. Bấm «Chọn thư mục…» và chỉ tới file EMPIRESX.EXE."; }
            else if (s.SetupBusy) { level = CheckLevel.Warn; hint = "Đang làm việc, chờ một chút…"; }
            else if (s.Setup.Items.Exists(delegate(CheckItem i) { return i.Level == CheckLevel.Bad; })) { level = CheckLevel.Warn; hint = "Vào chơi được. Còn mục đỏ nên sửa trước, bấm «Sửa giúp tôi»."; }
            else { level = CheckLevel.Ok; hint = "Mọi thứ đã sẵn sàng."; }
            _go.IsEnabled = !hasNick || (gameOk && !s.SetupBusy);           // without a name it leads to the name box
            _go.Opacity = hasNick ? 1 : 0.6; ShowNickAsk(!hasNick);
            _goHint.Text = Lang.T(hint);
            _fine = level == CheckLevel.Ok; FitSticker();
            _goIcon.Data = Ui.G(level == CheckLevel.Ok ? "IcOk" : "IcInfo");
            _goIcon.Fill = Ui.B(level == CheckLevel.Ok ? "Ok" : (_go.IsEnabled || !hasNick ? "Warn" : "Ink2"));
        }
    }
}
