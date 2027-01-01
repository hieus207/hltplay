// Program.cs : the command line of HLTPlay.exe.
//   (nothing)                 the window
//   --setup <gameDir>         elevated step: DirectPlay + firewall rules; with --firewall-allow only the firewall rules, with --firewall-on the rules + the Windows firewall itself; no window
//   --vlan-setup              elevated step: only the virtual LAN
//   --vlan-remove             elevated step: takes away what --vlan-setup added
//   --shots <dir>             pictures of all scenes, off-screen
//   --headless                no window; commands on stdin, state as JSON lines on stdout (Headless.cs)
//   with any of them: --profile <dir>  --tag <text>  --desktop <name>  --port <n>  --loopback-test
//   The published exe (build.cmd with HLT_RELEASE=1, symbol RELEASE) does not have --shots, --headless, --desktop and --loopback-test.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace HLTPlay
{
    public static class Program
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern int MessageBoxW(IntPtr hwnd, string text, string caption, uint type);

        static AppLog _log;
        static bool _window, _firewall, _firewallOn;
        static string _updateBase, _restartArgs = "";

        [STAThread]
        public static int Main(string[] args)
        {
            string mode = "window", modeArg = null, profile = null, tag = "", desktop = null;
            int port = 0, after = 0;
            string updateBase = null; bool again = false;
            try
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i].ToLowerInvariant();
                    if (a == "--setup") { mode = a.Substring(2); modeArg = Next(args, ref i); }
                    else if (a == "--vlan-setup" || a == "--vlan-remove" || a == "--path-setup" || a == "--path-service") mode = a.Substring(2);
#if !RELEASE
                    else if (a == "--shots") { mode = a.Substring(2); modeArg = Next(args, ref i); }
                    else if (a == "--headless") mode = a.Substring(2);
                    else if (a == "--loopback-test") SetupService.LoopbackTest = true;
                    else if (a == "--desktop") desktop = Next(args, ref i);
                    else if (a == "--ip6-look") { Console.WriteLine(Ip6.Look()); return 0; }
                    else if (a == "--ip6-try") { string f = Next(args, ref i); return Ip6Try.Run(f, i + 1 < args.Length ? CoreUtil.ParseInt(Next(args, ref i), 60) : 60); }
#endif
                    else if (a == "--firewall-on") _firewall = _firewallOn = true;
                    else if (a == "--firewall-allow") _firewall = true;
                    // both: started by an update, process id of the old one. Up to 0.2.4 ("--after") the new one inherits the open sockets of the old one,
                    // so the port of the rooms stays taken by nobody: start once more without them.
                    else if (a == "--updated") after = CoreUtil.ParseInt(Next(args, ref i), 0);
                    else if (a == "--after") { after = CoreUtil.ParseInt(Next(args, ref i), 0); again = true; }
                    else if (a == "--update-test") updateBase = Next(args, ref i);
                    else if (a == "--profile") profile = Next(args, ref i);
                    else if (a == "--tag") tag = Next(args, ref i) ?? "";
                    else if (a == "--port") port = CoreUtil.ParseInt(Next(args, ref i), 0);
                    else { Console.Error.WriteLine("Không hiểu tham số: " + args[i]); return 2; }
                }
            }
            catch (Exception e) { Console.Error.WriteLine(e.Message); return 2; }
            if (mode == "path-service") return PathHost.Run();             // started by Windows, not by a person: no profile, no window
            _window = mode == "window";
            _updateBase = updateBase;
            if (profile != null) _restartArgs += " --profile \"" + profile.TrimEnd('\\') + "\"";
            if (updateBase != null) _restartArgs += " --update-test " + updateBase;
            if (_window) Updater.AfterStart(after);
            if (_window && again)
            {
                try { using (Process p = Process.Start(new ProcessStartInfo(Assembly.GetEntryAssembly().Location, _restartArgs.Trim()) { UseShellExecute = true })) { } return 0; }
                catch (Exception) { }                                   // then go on as we are
            }

            ISettingsStore settings = new SettingsStore(profile);
            string profileDir = settings.ProfileDir;
            string logDir = Path.Combine(profileDir, "log");
            try { Directory.CreateDirectory(logDir); } catch { }
            _log = new AppLog(Path.Combine(logDir, "core.log"));
            _log.Write("==== HLTPlay " + Assembly.GetExecutingAssembly().GetName().Version + " mode=" + mode + " profile=" + profileDir
                + " windows=" + Environment.OSVersion.Version + " 64bit=" + Environment.Is64BitOperatingSystem);
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e) { Fatal(e.ExceptionObject as Exception); };

            try
            {
                switch (mode)
                {
                    case "setup": return RunSetup(modeArg, profileDir, logDir);
                    case "path-setup": { int rc = PathSetup.Install(_log.Write); _log.Write(mode + " -> " + rc); return rc; }
                    case "vlan-setup":
                    case "vlan-remove":
                    {
                        using (VirtualLan vlan = new VirtualLan(profileDir, Path.Combine(logDir, "vlan.log")))
                        {
                            int rc = mode == "vlan-setup" ? vlan.RunElevatedInstall() : vlan.RunElevatedRemove();
                            _log.Write(mode + " -> " + rc);
                            return rc;
                        }
                    }
#if !RELEASE
                    case "shots":
                        if (string.IsNullOrEmpty(modeArg)) { Console.Error.WriteLine("--shots cần tên thư mục"); return 2; }
                        Lang.Set(Environment.GetEnvironmentVariable("HLT_LANG") ?? "vi");
                        UiHost.RenderScenes(modeArg);
                        return 0;
#endif
                }
                return RunClient(mode == "headless", settings, profileDir, logDir, tag, desktop, port);
            }
            catch (Exception e)
            {
                Fatal(e);
                return 1;
            }
        }

        static string Next(string[] args, ref int i)
        {
            if (i + 1 >= args.Length) throw new ArgumentException("Thiếu giá trị sau " + args[i]);
            return args[++i];
        }

        static void Fatal(Exception e)
        {
            try { if (_log != null) _log.Write("FATAL " + e); } catch { }
            string text = Lang.T("HLTPlay gặp lỗi và phải dừng: " + (e == null ? "không rõ" : e.Message)
                + "\n\nHãy mở lại chương trình. Nếu vẫn lỗi, gửi file nhật ký này cho người cài:\n" + (_log == null ? "" : _log.FilePath));
            if (_window) { try { MessageBoxW(IntPtr.Zero, text, "HLTPlay", 0x10); } catch { } }
            else { try { Console.Error.WriteLine(text); } catch { } }
        }

        static int RunSetup(string gameDir, string profileDir, string logDir)
        {
            if (string.IsNullOrEmpty(gameDir)) { Console.Error.WriteLine("--setup cần thư mục game"); return 2; }
            SetupLog.SetFile(Path.Combine(logDir, "setup.log"));
            int rc = new SetupService().RunElevatedSetup(gameDir, _firewall);
            _log.Write("setup: elevated step -> " + rc);
            // the virtual LAN has its own button, which says what gets installed
            if (_firewallOn) { int f = SetupService.EnableWindowsFirewall(); if (rc == 0) rc = f; }
            return rc;
        }

        /// <summary>The first start with a list of known addresses (0.3.11): the logs already name people of the group network.</summary>
        static void KnownFromLogs(string file, string logDir)
        {
            try
            {
                if (File.Exists(file)) return;
                List<string> l = new List<string>();
                foreach (string log in new string[] { "net.log", "core.log" })
                    if (File.Exists(Path.Combine(logDir, log)))
                        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(Path.Combine(logDir, log)), @"\b29\.\d{1,3}\.\d{1,3}\.\d{1,3}\b"))
                            if (l.Count < 40 && m.Value != "29.255.255.255" && !l.Contains(m.Value)) l.Add(m.Value);
                File.WriteAllLines(file, l.ToArray());
                _log.Write("net: " + l.Count + " known address(es) from the logs");
            }
            catch (Exception e) { _log.Write("net: known addresses: " + e.Message); }
        }

        static IRoomService MakeRooms(string logFile, int port, string lastRoomIp, string profileDir)
        {
            RoomOptions o = new RoomOptions();
            if (port > 0) { o.RoomPort = port; _log.Write("net: room port " + port); }
            if (SetupService.LoopbackTest) o.DiscoveryPort += 1000;                 // rooms of a test do not show up at real players
            else { o.KnownFile = Path.Combine(profileDir, "known.txt"); KnownFromLogs(o.KnownFile, Path.GetDirectoryName(logFile)); }
            RoomService rooms = new RoomService(logFile, o);
            // the last room is asked directly too, in case the broadcast does not get through the virtual LAN
            if (!string.IsNullOrEmpty(lastRoomIp)) { try { rooms.AddProbeAddress(lastRoomIp); } catch (Exception e) { _log.Write("net: probe " + e.Message); } }
            return rooms;
        }

        /// <summary>The first start decides by the country of the Internet address, and without an answer by the language of Windows.
        /// Who used the program before it had languages stays with Vietnamese.</summary>
        static void Language(ISettingsStore settings)
        {
            try
            {
                Settings s = settings.Load();
                if (s.Language == null)
                {
                    s.Language = !string.IsNullOrEmpty(s.Nickname) ? "vi" : Lang.ByAddress(2500, _log.Write) ?? Lang.ByWindows();
                    settings.Save(s);
                }
                Lang.Set(s.Language);
                _log.Write("language: " + Lang.Code);
            }
            catch (Exception e) { _log.Write("language: " + e.Message); }
        }

        static int RunClient(bool headless, ISettingsStore settings, string profileDir, string logDir, string tag, string desktop, int port)
        {
            if (!headless) Language(settings);
            // one client per profile: two would fight over the settings and the saves
            bool mine;
            string own = CoreUtil.Sha1Hex(Encoding.UTF8.GetBytes(profileDir.ToLowerInvariant())).Substring(0, 16), show = "DeCheLAN-show-" + own;
            Mutex one = new Mutex(true, "DeCheLAN-" + own, out mine);
            if (!mine)
            {
                _log.Write("already running for this profile");
                if (!headless && ShowSignal.Call(show)) return 0;               // its window comes to the front, also from the icon next to the clock
                if (!headless) { try { mine = one.WaitOne(10000); } catch (AbandonedMutexException) { mine = true; } }       // it is just ending
            }
            if (!mine)
            {
                string text = "HLTPlay đang mở sẵn rồi. Hãy dùng cửa sổ đang mở (xem trên thanh tác vụ).";
                if (headless) Console.Error.WriteLine(text); else MessageBoxW(IntPtr.Zero, Lang.T(text), "HLTPlay", 0x40);
                return 3;
            }
            try
            {
                SetupLog.SetFile(Path.Combine(logDir, "setup.log"));
                if (!headless) ShowSignal.Make(show);
                UiHost.LogFile = Path.Combine(logDir, "ui.log");
                AppOptions opt = new AppOptions();
                opt.SaveTag = tag ?? ""; opt.DesktopName = desktop; opt.RoomPort = port;
                opt.LogFile = Path.Combine(logDir, "core.log");
                if (!headless) opt.Updater = new Updater(_restartArgs, _updateBase, _log.Write);
                string workDir = Path.Combine(profileDir, "game");
                try { Directory.CreateDirectory(workDir); } catch { }

                string lastRoomIp = null;
                try { lastRoomIp = settings.Load().LastRoomIp; } catch { }
                IRoomService rooms = MakeRooms(Path.Combine(logDir, "net.log"), port, lastRoomIp, profileDir);
                NetAdapters adapters = new NetAdapters();
                // a profile of its own (tests) keeps everything together; normally the folder that does not roam
                HLTPlay.GameCtl.OwnDdraw ddraw = new HLTPlay.GameCtl.OwnDdraw(profileDir.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), StringComparison.OrdinalIgnoreCase) ? HLTPlay.GameCtl.OwnDdraw.UserDir : Path.Combine(profileDir, "ddraw"), _log.Write);
                IGameDriver driver = new GameDriver(workDir, Path.Combine(logDir, "game.log"), ddraw);
                ISaveStore saves = new SaveStore(profileDir, tag ?? "");
                ISetupService setup = new SetupService();
                IVirtualLan vlan = null;
                try { if (!SetupService.LoopbackTest) vlan = new VirtualLan(profileDir, Path.Combine(logDir, "vlan.log")); }
                catch (Exception e) { _log.Write("vlan: not available: " + e.Message); }

                AppController app = new AppController(rooms, adapters, driver, saves, setup, settings, opt, vlan);
                app.UseDdraw(ddraw);
                app.UseLinks(new HLTPlay.Net.LinkProbe(Path.Combine(logDir, "net.log")), vlan == null || headless ? null : new PathService(_log.Write));
                try
                {
#if !RELEASE
                    if (headless)
                    {
                        // own streams: a window program has no console, and the code page of a pipe is anybody's guess
                        UTF8Encoding utf8 = new UTF8Encoding(false);
                        using (StreamReader input = new StreamReader(Console.OpenStandardInput(), utf8))
                        using (StreamWriter output = new StreamWriter(Console.OpenStandardOutput(), utf8))
                            Headless.Run(app, input, output);
                    }
                    else
#endif
                    { UiHost.Run(app); ShowSignal.End(); }
                }
                finally
                {
                    app.Dispose();                      // leaves the room; a running match and its virtual LAN are left alone
                    try { rooms.Dispose(); } catch (Exception e) { _log.Write("end: net " + e.Message); }
                    try { IDisposable d = (object)adapters as IDisposable; if (d != null) d.Dispose(); } catch { }
                    try { if (vlan != null) vlan.Dispose(); } catch (Exception e) { _log.Write("end: vlan " + e.Message); }
                    _log.Write("==== end");
                }
                return 0;
            }
            finally { try { one.ReleaseMutex(); } catch { } }
        }
    }
}
