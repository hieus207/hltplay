// UiHost.cs : the window and the two entry points of the interface.
//   UiHost.Run(app)            shows the window, returns when it is closed
//   UiHost.RenderScenes(dir)   draws every scene of FakeApp into PNG files without showing anything
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;

namespace DeCheLan
{
    public static class UiHost
    {
        /// <summary>Lines of the window go here (one per important step). Set one of the two before Run.</summary>
        public static string LogFile;
        public static Action<string> LogSink;

        public static void Run(IApp app)
        {
            if (app == null) throw new ArgumentNullException("app");
            if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA) { RunCore(app); return; }
            Thread t = new Thread(delegate() { RunCore(app); });
            t.SetApartmentState(ApartmentState.STA);
            t.Name = "ui";
            t.Start();
            t.Join();
        }

        static void RunCore(IApp app)
        {
            try
            {
                Ui.Log("mở cửa sổ");
                Application a = Application.Current ?? new Application();
                a.ShutdownMode = ShutdownMode.OnMainWindowClose;
                MainWindow w = new MainWindow(app);
                a.DispatcherUnhandledException += delegate(object s, DispatcherUnhandledExceptionEventArgs e)
                {
                    Ui.Log("LỖI chưa lường trước: " + e.Exception);
                    e.Handled = true;
                    try { w.View.Notice("Giao diện gặp lỗi (" + e.Exception.Message + "). Chương trình vẫn chạy; nếu lặp lại hãy gửi file nhật ký cho người cài.", CheckLevel.Bad); } catch { }
                };
                a.SessionEnding += delegate { w.EndNow(); };
                a.Run(w);
                Ui.Log("đóng cửa sổ");
            }
            catch (Exception e)
            {
                Ui.Log("LỖI không mở được cửa sổ: " + e);
                try
                {
                    MessageBox.Show(Lang.T("HLTPlay không mở được cửa sổ: " + e.Message + "\n\nHãy tải lại bản đầy đủ. Nếu vẫn lỗi, gửi file nhật ký cho người cài."),
                        "HLTPlay", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                catch { }
            }
        }

        // ------------------------------------------------------------------ pictures
#if !RELEASE
        /// <summary>Writes one PNG per scene (1100 x 700; crowded scenes also 960 x 600, two also at 125 % and 150 %). Shows no window.</summary>
        public static void RenderScenes(string outDir)
        {
            Exception error = null;
            ThreadStart work = delegate
            {
                try { RenderScenesCore(outDir); }
                catch (Exception e) { error = e; }
            };
            if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA) work();
            else
            {
                Thread t = new Thread(work);
                t.SetApartmentState(ApartmentState.STA);
                t.Start();
                t.Join();
            }
            if (error != null) throw new InvalidOperationException("Không vẽ được ảnh giao diện: " + error.Message, error);
        }

        static void RenderScenesCore(string outDir)
        {
            Directory.CreateDirectory(outDir);
            List<BitmapSource> groupShots = new List<BitmapSource>();
            string only = Environment.GetEnvironmentVariable("DCL_SCENES");          // part of the name: only these
            foreach (string name in FakeApp.SceneNames)
            {
                if (!string.IsNullOrEmpty(only) && name.IndexOf(only, StringComparison.Ordinal) < 0) continue;
                bool noel = name.StartsWith("noel-", StringComparison.Ordinal); if (Festive.On != noel) { Festive.On = noel; Ui.NewTheme(); }
                FakeApp app = FakeApp.Scene(name);
                BitmapSource big = RenderOne(app, 1100, 700, 1.0);
                Save(big, System.IO.Path.Combine(outDir, name + ".png"));
                if (name == "stats-8") Save(StatsView.Picture(app.State.Stats, FakeApp.Now), System.IO.Path.Combine(outDir, "stats-picture.png"));
                if (app.Crowded) Save(RenderOne(FakeApp.Scene(name), 960, 600, 1.0), System.IO.Path.Combine(outDir, name + "-960.png"));
                if (app.Scaled)
                {
                    Save(RenderOne(FakeApp.Scene(name), 1100, 700, 1.25), System.IO.Path.Combine(outDir, name + "-125.png"));
                    Save(RenderOne(FakeApp.Scene(name), 1100, 700, 1.5), System.IO.Path.Combine(outDir, name + "-150.png"));
                }
                if (name.StartsWith("nhom-", StringComparison.Ordinal)) groupShots.Add(new CroppedBitmap(big, new Int32Rect(752, 300, 348, 400)));
                Ui.Log("ảnh: " + name);
            }
            if (groupShots.Count > 0)
            {
                // all states of the group card next to each other
                int cols = 4, rows = (groupShots.Count + cols - 1) / cols;
                DrawingVisual dv = new DrawingVisual();
                using (DrawingContext dc = dv.RenderOpen())
                {
                    dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, cols * 352, rows * 404));
                    for (int i = 0; i < groupShots.Count; i++)
                        dc.DrawImage(groupShots[i], new Rect((i % cols) * 352 + 2, (i / cols) * 404 + 2, 348, 400));
                }
                RenderTargetBitmap sheet = new RenderTargetBitmap(cols * 352, rows * 404, 96, 96, PixelFormats.Pbgra32);
                sheet.Render(dv);
                Save(sheet, System.IO.Path.Combine(outDir, "nhom-tat-ca.png"));
            }
        }

        static BitmapSource RenderOne(FakeApp app, int width, int height, double scale)
        {
            MainView view = new MainView(app, false);
            view.Now = delegate { return FakeApp.Now; };
            view.Render(app.State);
            foreach (KeyValuePair<string, CheckLevel> n in app.SceneNotices) view.Notice(n.Key, n.Value);
            Layout(view.Root, width, height);
            if (app.ClickText != null)
            {
                ButtonBase b = FindButton(view.Root, app.ClickText) ?? FindButton(view.Root, Lang.T(app.ClickText));
                if (b != null) b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                view.Render(app.State);
            }
            Layout(view.Root, width, height);
            Layout(view.Root, width, height);
            RenderTargetBitmap bmp = new RenderTargetBitmap((int)Math.Round(width * scale), (int)Math.Round(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bmp.Render(view.Root);
            bmp.Freeze();
            return bmp;
        }

        static void Layout(FrameworkElement root, int width, int height)
        {
            root.Measure(new Size(width, height));
            root.Arrange(new Rect(0, 0, width, height));
            root.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(delegate { }));
        }

        static ButtonBase FindButton(DependencyObject root, string text)
        {
            ButtonBase b = root as ButtonBase;
            if (b != null && b.Visibility == Visibility.Visible && ((b.Content as string) == text || b.Name == text)) return b;
            foreach (object child in LogicalTreeHelper.GetChildren(root))
            {
                DependencyObject d = child as DependencyObject;
                if (d == null) continue;
                ButtonBase found = FindButton(d, text);
                if (found != null) return found;
            }
            return null;
        }

        static void Save(BitmapSource bmp, string file)
        {
            PngBitmapEncoder enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using (FileStream f = File.Create(file)) enc.Save(f);
        }
#endif
    }

    /// <summary>The window: own title bar, shows AppState, calls IApp. Events of the app come from any thread and are brought to the window's thread.</summary>
    internal sealed class MainWindow : Window
    {
        public MainView View;
        readonly IApp _app;
        readonly Border _frame;
        int _pending;
        bool _closeConfirmed, _closed;
        RoomPhase _lastPhase;

        public MainWindow(IApp app)
        {
            _app = app; AppState first = null; try { first = app.State; } catch (Exception e) { Ui.Log("LỖI đọc trạng thái: " + e); }
            Festive.On = Look(first); Ui.NewTheme();
            Title = "HLTPlay";
            Width = 1100; Height = 700; MinWidth = 960; MinHeight = 600;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.CanResize;
            Background = Ui.B("Bg1");
            UseLayoutRounding = true;
            double workW = SystemParameters.WorkArea.Width, workH = SystemParameters.WorkArea.Height;
            if (Width > workW) Width = Math.Max(640, workW);
            if (Height > workH) Height = Math.Max(480, workH);
            if (MinWidth > Width) MinWidth = Width;
            if (MinHeight > Height) MinHeight = Height;

            WindowChrome chrome = new WindowChrome();
            chrome.CaptionHeight = 38;
            chrome.ResizeBorderThickness = new Thickness(6);
            chrome.GlassFrameThickness = new Thickness(0);
            chrome.CornerRadius = new CornerRadius(0);
            chrome.UseAeroCaptionButtons = false;
            WindowChrome.SetWindowChrome(this, chrome);

            _frame = new Border();
            _frame.BorderBrush = Ui.B("Line2");
            _frame.BorderThickness = new Thickness(1);
            Content = _frame;
            MakeView();
            StateChanged += delegate { OnWindowState(); };
            Loaded += delegate { Render(); };
            _tray = new Tray(ShowUp, Quit);
            ShowSignal.Listen(delegate { try { Dispatcher.BeginInvoke(new Action(ShowUp)); } catch (Exception) { } });
            SourceInitialized += delegate { HwndSource.FromHwnd(new WindowInteropHelper(this).Handle).AddHook(OnMessage); };
            Closing += OnClosing;
            Closed += delegate
            {
                _closed = true; _tray.Dispose();
                try { _app.Changed -= OnAppChanged; _app.Notice -= OnAppNotice; } catch { }
            };
            _app.Changed += OnAppChanged;
            _app.Notice += OnAppNotice;
            IAppUpdate up = _app as IAppUpdate;
            if (up != null) up.ExitWanted += delegate { Dispatcher.BeginInvoke(new Action(delegate { _closeConfirmed = true; Close(); })); };
            Render();
        }

        /// <summary>The inside of the window, at the start and again when the language changes.</summary>
        void MakeView()
        {
            if (View != null) View.Stop();
            View = new MainView(_app, true);
            foreach (UIElement e in View.TitleBarButtons()) WindowChrome.SetIsHitTestVisibleInChrome(e, true);
            View.MinBtn.Click += delegate { WindowState = WindowState.Minimized; };
            View.MaxBtn.Click += delegate { WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; };
            View.CloseBtn.Click += delegate { Close(); };
            View.SetMaximized(WindowState == WindowState.Maximized);
            _frame.Child = View.Root;
        }

        static bool Look(AppState s) { return Festive.Season(DateTime.Now) && (s == null || s.Settings == null || !s.Settings.PlainLook); }

        string _language;

        // ------------------------------------------------------------------ the icon next to the clock
        readonly Tray _tray; bool _quit;

        void ShowUp()
        {
            if (_closed) return;
            if (!IsVisible) { ShowActivated = !_gameOpens; Show(); Ui.Log("mở lại từ khay"); Hidden(false); }
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            if (!_gameOpens) Activate();
        }

        void ToTray()
        {
            Settings set = View.State == null ? null : View.State.Settings;
            Hide(); Ui.Log("thu xuống khay"); Hidden(true);
            // on the setup page he counts as busy and nobody could invite him
            if (set != null && View.State.Page == Page.Setup && View.State.Room == null && !string.IsNullOrEmpty(set.Nickname) && !string.IsNullOrEmpty(set.GameDir)) View.Do("GoHome (khay)", delegate { _app.GoHome(); });
            if (set == null || set.TrayTold) return;
            _tray.Say("HLTPlay vẫn chạy ở đây", "Bấm biểu tượng này để mở lại, chuột phải để thoát hẳn. Muốn bấm X là thoát luôn thì đổi trong Cài đặt.");
            IAppTray t = _app as IAppTray; if (t != null) t.TrayTold();
        }

        void Hidden(bool on) { IAppTray t = _app as IAppTray; if (t != null) t.WindowHidden(on); }

        /// <summary>"Thoát hẳn": while a match runs the window comes up and asks first.</summary>
        void Quit()
        {
            if (_closed) return;
            _quit = true;
            if (MainView.MatchRunning(View.State)) ShowUp();
            Close();
        }

        /// <summary>Windows is shutting down.</summary>
        public void EndNow() { _closeConfirmed = true; }

        bool _gameOpens;

        /// <summary>While the game opens unseen in full screen, a click on this window works but does not take the front from the game: that would make it start its screen again.</summary>
        IntPtr OnMessage(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg == 0x21 && _gameOpens) { handled = true; return (IntPtr)3; }       // WM_MOUSEACTIVATE: MA_NOACTIVATE
            return IntPtr.Zero;
        }

        void OnWindowState()
        {
            bool max = WindowState == WindowState.Maximized;
            View.SetMaximized(max);
            // a maximized window without the system frame hangs over the screen edges by the width of the resize border
            if (max)
            {
                Thickness t = SystemParameters.WindowResizeBorderThickness;
                _frame.BorderThickness = new Thickness(0);
                _frame.Padding = new Thickness(t.Left + 4, t.Top + 4, t.Right + 4, t.Bottom + 4);
            }
            else
            {
                _frame.BorderThickness = new Thickness(1);
                _frame.Padding = new Thickness(0);
            }
        }

        // any thread
        void OnAppChanged()
        {
            if (_closed) return;
            if (Interlocked.Exchange(ref _pending, 1) == 1) return;     // one drawing for many changes
            try { Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(Render)); }
            catch (Exception e) { _pending = 0; Ui.Log("không gửi được thay đổi tới cửa sổ: " + e.Message); }
        }

        // any thread
        void OnAppNotice(string text, CheckLevel level)
        {
            if (_closed) return;
            try { Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(delegate { if (!_closed) View.Notice(text, level); })); }
            catch (Exception e) { Ui.Log("không gửi được thông báo tới cửa sổ: " + e.Message); }
        }

        void Render()
        {
            Interlocked.Exchange(ref _pending, 0);
            if (_closed) return;
            AppState s;
            try { s = _app.State; }
            catch (Exception e) { Ui.Log("LỖI đọc trạng thái: " + e); return; }
            if (s == null) return;
            string lang = s.Settings == null ? null : s.Settings.Language;
            if (lang != null && lang != _language)
            {
                _language = lang;
                if (lang != Lang.Code)
                {
                    Lang.Set(lang); Ui.Log("ngôn ngữ: " + Lang.Code);
                    MakeView(); _tray.Menu(); View.Render(s); _linkQuestions = View.LinkQuestions;
                }
            }
            if (Look(s) != Festive.On)
            {
                Festive.On = !Festive.On; Ui.NewTheme(); Ui.Log("giao diện Noel: " + Festive.On);
                Background = Ui.B("Bg1"); _frame.BorderBrush = Ui.B("Line2"); MakeView(); View.Render(s); _linkQuestions = View.LinkQuestions;
            }
            View.Render(s);
            bool hides = s.Settings == null || !s.Settings.CloseQuits; _tray.Visible = hides || !IsVisible && IsLoaded;
            GamePhase g = s.Game != null ? s.Game.Phase : GamePhase.None;
            _gameOpens = g == GamePhase.Starting || g == GamePhase.Menu || g == GamePhase.WaitingTurn || g == GamePhase.Joining;
            RoomPhase phase = s.Room != null ? s.Room.Phase : RoomPhase.Waiting;
            // somebody was lost: who still sits in his game reads it there and stays in it; this window only comes to those whose game is gone
            bool stop = phase == RoomPhase.Interrupted, inGame = s.Game != null && (s.Game.Phase == GamePhase.Playing || s.Game.Phase == GamePhase.Paused);
            if (View.LinkQuestions != _linkQuestions) {
                _linkQuestions = View.LinkQuestions; Flash();
                if (!IsVisible && s.InviteAsk != null) _tray.Say(s.InviteAsk.FromName + " mời bạn vào chơi", "«" + s.InviteAsk.RoomName + "». Bấm vào đây để trả lời.");
                else if (!IsVisible) _tray.Say("Phòng đang chờ bạn trả lời", "Bấm vào đây để mở HLTPlay.");
            }
            if (stop && _lastPhase != RoomPhase.Interrupted) { Flash(); _cameForward = false; }
            _lastPhase = phase;
            if (stop && !inGame && !_cameForward) { _cameForward = true; ComeForward(delegate { return _lastPhase == RoomPhase.Interrupted; }); }
            // the table of the match is open: the window comes up with it, but not before the own game is gone (its last pages are still looked at)
            if (_statsShow < 0) _statsShow = s.StatsShow;
            if (s.Stats != null && s.StatsShow != _statsShow && (s.Game == null || s.Game.Phase == GamePhase.None || s.Game.Phase == GamePhase.Closed || s.Game.Phase == GamePhase.Crashed || s.Game.Phase == GamePhase.Failed))
            { _statsShow = s.StatsShow; ComeForward(null); }
        }

        bool _cameForward; int _statsShow = -1, _linkQuestions;

        /// <summary>Somebody was lost, or the match is over: this window comes to the front when the own game is closed.</summary>
        void ComeForward(Func<bool> still)
        {
            DispatcherTimer t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            t.Tick += delegate
            {
                t.Stop();
                if (_closed || (still != null && !still())) return;
                try { ShowUp(); Topmost = true; Activate(); Topmost = false; }
                catch (Exception e) { Ui.Log("không đưa được cửa sổ lên trước: " + e.Message); }
            };
            t.Start();
        }

        void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_closeConfirmed) return;
            AppState s = View.State; bool quit = _quit; _quit = false;
            if (!quit && s != null && s.Settings != null && !s.Settings.CloseQuits) { e.Cancel = true; ToTray(); return; }
            if (!MainView.MatchRunning(s)) { Ui.Log("đóng chương trình"); return; }
            e.Cancel = true;
            if (View.AskOpen) return;
            View.Ask("conguoi", "Đóng HLTPlay khi trận đang chạy?",
                "Game của bạn sẽ bị đóng và trận dừng lại với cả phòng. Trận vẫn được lưu, mở lại chương trình là chơi tiếp được.",
                "Đóng chương trình", "Ở lại",
                delegate { _closeConfirmed = true; Dispatcher.BeginInvoke(new Action(Close)); });
        }

        [StructLayout(LayoutKind.Sequential)]
        struct FLASHWINFO { public uint cbSize; public IntPtr hwnd; public uint dwFlags; public uint uCount; public uint dwTimeout; }
        [DllImport("user32.dll")] static extern bool FlashWindowEx(ref FLASHWINFO info);

        /// <summary>The players are inside the game when somebody drops: the taskbar button calls them.</summary>
        void Flash()
        {
            try
            {
                IntPtr h = new WindowInteropHelper(this).Handle;
                if (h == IntPtr.Zero) return;
                FLASHWINFO f = new FLASHWINFO();
                f.cbSize = (uint)Marshal.SizeOf(typeof(FLASHWINFO));
                f.hwnd = h; f.dwFlags = 3 | 12; f.uCount = 0; f.dwTimeout = 0;     // caption + tray, until the window comes to the front
                FlashWindowEx(ref f);
            }
            catch { }
        }
    }
}
