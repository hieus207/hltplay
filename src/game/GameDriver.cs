// GameDriver.cs : starts and controls the game of this PC (IGameDriver). One worker thread per start; it looks at the game
// (screen name, state of the communication layer, our counters in its memory) and acts on what it sees. Every wait has a limit.
// Rules that may still change (lost player, player numbers, lobby positions, limits) are in GameRules.cs.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using DeCheLan.GameCtl;

namespace DeCheLan
{
    public sealed class GameDriver : IGameDriver, IGameStats
    {
        readonly string _workDir;
        readonly GameLog _log;
        readonly object _lock = new object();
        GameStatus _status = new GameStatus();
        Session _cur;

        public event Action Changed;

        public GameDriver(string workDir, string logFile, OwnDdraw ddraw)
        {
            _ddraw = ddraw;
            _workDir = workDir;
            _log = new GameLog(logFile);
            try
            {
                Directory.CreateDirectory(workDir);
                // our client crashed and the match goes on: leave game and registry alone, the next Launch cleans up
                if (LeftoverRuns()) { _log.Write("a game of an earlier run is still open, left alone"); return; }
                KillLeftover();
                new GameRegistry(GameRules.RegKey, Path.Combine(workDir, "reg-backup.txt"), _log).RestoreLeftover();
            }
            catch (Exception e) { _log.Write("start-up check failed: " + e.Message); }
        }

        public GameStatus Status { get { lock (_lock) return _status; } }

        MatchStats _stats;
        public MatchStats Stats { get { lock (_lock) return _stats; } }

        public void Launch(GameLaunch options)
        {
            Session s;
            lock (_lock)
            {
                Session old = _cur;
                if (old != null) old.Stop = true;
                s = new Session(this, options, old);
                _cur = s; _stats = null;
                _status = new GameStatus { Phase = GamePhase.Starting, Step = "Đang chuẩn bị mở game…" };
            }
            s.Thread = new Thread(s.Run) { IsBackground = true, Name = "game-driver" };
            s.Thread.Start();
            Raise();
        }

        public void JoinNow(bool straight) { Session s = _cur; if (s != null) { s.HostStraight = straight; s.JoinReq = true; } }
        public void ReadyUp() { Session s = _cur; if (s != null) s.ReadyReq = true; }
        public void PressStart() { Session s = _cur; if (s != null) { s.StartTries = 0; s.StartReq = true; } }
        public void SaveNow() { Session s = _cur; if (s != null) s.SaveReq = true; }
        public void SetPaused(bool paused) { Session s = _cur; if (s != null) s.PauseReq = paused ? 1 : 2; }
        public void BringToFront() { Session s = _cur; if (s != null) s.FrontReq = true; }
        public void PrepareJoin(bool straight) { Session s = _cur; if (s != null) { s.HostStraight = straight; s.ListReq = true; } }
        public void HoldAfterDrop(bool pause, bool alone, string who) { Session s = _cur; if (s != null) { s.Holding = true; s.Who = who; s.TellReq = 1; if (pause) s.HoldReq = true; if (alone) s.AloneReq = true; } }
        public void ForgetDrop() { Session s = _cur; if (s != null) { s.TellReq = 2; s.ForgetReq = true; } }
        public void SetPings(int[] ms) { Session s = _cur; if (s != null) s.Pings = ms; }
        public void SayLag(string names) { Session s = _cur; if (s != null) s.Lag = names; }
        public void PlayOnAfterDrop() { Session s = _cur; if (s != null) { s.Holding = false; s.HoldReq = false; s.AloneReq = false; s.TellReq = 2; s.ForgetReq = true; s.PauseReq = 2; s.FrontReq = true; } }

        public void Close()
        {
            Session s = _cur;
            if (s == null) return;
            s.Stop = true;
            if (s.Thread != null && s.Thread != Thread.CurrentThread) s.Thread.Join(8000);
        }

        public void Dispose() { Close(); }

        void Publish(Session s, GameStatus st, bool raise)
        {
            lock (_lock) { if (_cur != s) return; _status = st; }
            if (raise) Raise();
        }

        void Raise()
        {
            Action h = Changed;
            if (h == null) return;
            try { h(); } catch (Exception e) { _log.Write("Changed handler failed: " + e.Message); }
        }

        volatile bool _walk;                            // the way straight into the lobby failed once: not again in this run
        readonly OwnDdraw _ddraw;
        DisplayMode _worked = DisplayMode.Full, _wanted = DisplayMode.Full;     // how the last start succeeded

        string PidFile { get { return Path.Combine(_workDir, "game.pid"); } }

        /// <summary>The game of an earlier run of this client (which crashed) is still open.</summary>
        bool LeftoverRuns()
        {
            if (!File.Exists(PidFile)) return false;
            try
            {
                string[] p = File.ReadAllText(PidFile).Split('\t');
                using (Process pr = Process.GetProcessById(int.Parse(p[0]))) return pr.StartTime.ToUniversalTime().Ticks.ToString() == p[1];
            }
            catch (Exception) { return false; }
        }

        /// <summary>Closes a game that an earlier run of this client left open. Called at start when none runs, and before every start of a game.</summary>
        void KillLeftover()
        {
            if (!File.Exists(PidFile)) return;
            try
            {
                string[] p = File.ReadAllText(PidFile).Split('\t');
                using (Process pr = Process.GetProcessById(int.Parse(p[0])))
                {
                    if (pr.StartTime.ToUniversalTime().Ticks.ToString() == p[1]) { _log.Write("closing game " + p[0] + " left over from an earlier run"); pr.Kill(); pr.WaitForExit(3000); }
                }
            }
            catch (Exception) { }                 // no such process any more
            try { File.Delete(PidFile); } catch (Exception) { }
        }

        // =====================================================================================================
        sealed class StopException : Exception { }

        sealed class Session
        {
            readonly GameDriver _d; readonly GameLaunch O; readonly Session _previous; readonly GameLog _log;
            public Thread Thread;
            public volatile bool Stop, HostStraight, JoinReq, ListReq, ReadyReq, StartReq, SaveReq, FrontReq, HoldReq, ForgetReq, AloneReq, Holding;
            public volatile int PauseReq, StartTries, TellReq;     // TellReq: 1 = show who was lost, 2 = nothing to show any more
            public volatile string Who;
            public volatile int[] Pings;                            // for the list of F4, see GameLayout.Pings
            public volatile string Lag;                             // names for the line "...: connection problem...", null = nobody

            GameProc _p; GameLayout _y; uint _remote; GameRegistry _reg; Mutex _mutex; bool _mutexHeld;
#if !RELEASE
            IntPtr _desk;
#endif
            GamePhase _phase = GamePhase.Starting; string _step = "Đang chuẩn bị mở game…", _error;
            int _clock, _lobby, _number, _me, _dropAt, _recSeen; readonly List<SaveStamp> _saves = new List<SaveStamp>();
            string _sig; long _lastRaise; bool _readyDone; int _bw, _bh;
            readonly Stopwatch _sw = Stopwatch.StartNew();

            public Session(GameDriver d, GameLaunch o, Session previous) { _d = d; O = o; _previous = previous; _log = d._log; }

            long Now { get { return _sw.ElapsedMilliseconds; } }
            string Dir { get { return Path.GetDirectoryName(O.Variant.ExePath); } }

            // ------------------------------------------------------------------------------------ frame
            public void Run()
            {
                bool gone = false;
                try
                {
                    if (_previous != null && _previous.Thread != null) { _previous.Stop = true; _previous.Thread.Join(10000); }
                    _d.KillLeftover();
                    Open();
                    Menus();
                    if (!O.CreatesSession) Join();
                    ReleaseMutex();
                    Lobby();
                    Match();
                }
                catch (StopException) { Stop = true; }
                catch (GameGoneException) { gone = true; }
                catch (GameFailException f) { Fail(f.Message); }
                catch (Exception e) { _log.Write("unexpected: " + e); Fail("Có lỗi khi điều khiển game: " + e.Message + " Hãy đóng game và thử lại."); }
                try
                {
                    ReleaseMutex();
                    while (!Stop && _p != null && !_p.Exited) Thread.Sleep(200);       // Failed: the game may stay until Close or a new Launch
                    if (_p != null && !_p.Exited && Stop) { _p.Kill(); _log.Write("game " + _p.Pid + " closed by us"); }
                    else if (_p != null) { gone = true; _log.Write("game " + _p.Pid + " ended by itself, exit code " + _p.ExitCode.ToString("x") + ", phase " + _phase); }
                    if (gone && !Stop && _p != null && _p.ExitCode == 0 && !_over && (_phase == GamePhase.Playing || _phase == GamePhase.Paused))      // quit without a word: lost
                    { if (MayEnd()) End(true); else if (_stuck) _late = _lateLost = true; }
                    if (_phase != GamePhase.Failed)
                    {
                        // code 0 = the player left through the menu or closed the window: no crash, the others were left on purpose
                        if (gone && !Stop && _p != null && _p.ExitCode == 0 && _phase != GamePhase.Starting) { _phase = GamePhase.Closed; _step = "Bạn đã thoát game"; }
                        else if (Stop || _p == null || _phase == GamePhase.Finished || _phase == GamePhase.None) { _phase = GamePhase.Closed; _step = "Game đã đóng"; }
                        else if (gone) { _error = CoreUtil.IsBeforeMatch(_phase) ? "Game của bạn đã tắt đột ngột khi chưa vào trận." : "Game của bạn đã tắt đột ngột. Có thể chơi tiếp từ bản tự lưu gần nhất."; _phase = GamePhase.Crashed; _step = "Game đã tắt đột ngột"; }
                    }
                    if (_reg != null) _reg.Release();
                    try { File.Delete(_d.PidFile); } catch (Exception) { }
                    if (_p != null) _p.Dispose();
                    FreeDdraw();
#if !RELEASE
                    if (_desk != IntPtr.Zero) GameNative.CloseDesktop(_desk);
#endif
                }
                catch (Exception e) { _log.Write("clean-up failed: " + e); }
                Publish(true);
                while (_late && !_over && !Stop && !Holding && _dropAt == 0 && _stuckSince >= 0) { if (LateEnd()) End(_lateLost); else Thread.Sleep(200); }
            }

            void Fail(string text)
            {
                _log.Write("FAILED in phase " + _phase + ": " + text);
                _phase = GamePhase.Failed; _error = text; _step = "Không thành công";
                Publish(true);
            }

            void Set(GamePhase phase, string step)
            {
                if (phase != _phase) _log.Write("phase " + _phase + " -> " + phase + " (" + step + ")");
                _phase = phase; _step = step;
                Publish(false);
            }

            void Publish(bool force)
            {
                GameStatus st = new GameStatus { Phase = _phase, WorldTimeMs = _clock, LobbyPlayers = _lobby, WorldPlayer = _me, DropAtMs = _dropAt, Straight = _straight, Number = _number, SlowUps = _slowUps, Hangs = _hangs, Step = _step, Error = _error };
                st.Saves.AddRange(_saves);
                string sig = _phase + "|" + _step + "|" + _error + "|" + (_clock / 1000) + "|" + _lobby + "|" + _number + "|" + _slowUps + "|" + _me + "|" + _dropAt + "|" + _hangs + "|" + _saves.Count + "|" + (_saves.Count > 0 ? _saves[_saves.Count - 1].WorldTimeMs : 0);
                bool phaseChanged = _sig == null || !_sig.StartsWith(_phase + "|", StringComparison.Ordinal);
                bool raise = force || phaseChanged || (sig != _sig && Now - _lastRaise >= 250);
                if (raise) { _sig = sig; _lastRaise = Now; }
                _d.Publish(this, st, raise);
            }

            void Sleep(int ms)
            {
                int left = ms;
                do
                {
                    if (Stop) throw new StopException();
                    if (_p != null && _p.Exited) throw new GameGoneException();
                    StayQuiet(); HoldFront(); InTaskbar();
                    int d = Math.Min(left, 50);
                    Thread.Sleep(d); left -= d;
                } while (left > 0);
            }

            void ReleaseMutex()
            {
                if (_mutexHeld) { try { _mutex.ReleaseMutex(); } catch (Exception) { } _mutexHeld = false; }
                if (_mutex != null) { _mutex.Close(); _mutex = null; }
            }

            // ------------------------------------------------------------------------------------ start of the process
            DisplayMode _show; string _box; bool _inSight, _own;
            bool Cnc { get { return O.Variant.HasCncDdraw || _own; } }      // _own: with the cnc-ddraw of HLTPlay, the DirectDraw of this Windows does not open the game

            /// <summary>Starts the game up to its main menu. When it ends by itself on the way, the next way to show it is tried: on some PCs the full screen does not open.</summary>
            void Open()
            {
                _own = O.OwnDdraw && !O.Variant.HasCncDdraw && _d._ddraw != null;
#if !RELEASE
                if (_d._ddraw != null && !O.Variant.HasCncDdraw && Environment.GetEnvironmentVariable("DCL_OWNDDRAW") == O.PlayerName) _own = true;
#endif
                DisplayMode[] ways = O.Display == DisplayMode.Full ? new DisplayMode[] { DisplayMode.Full, DisplayMode.Borderless, DisplayMode.Window }
                                   : O.Display == DisplayMode.Borderless ? new DisplayMode[] { DisplayMode.Borderless, DisplayMode.Window } : new DisplayMode[] { DisplayMode.Window };
                int first = 0;
                for (int i = 0; i < ways.Length; i++) if (ways[i] == _d._worked && _d._wanted == O.Display) first = i;       // known from an earlier start
                for (int i = first; ; i++)
                {
                    _show = ways[i]; _box = null; bool unseen = O.Quiet && !_inSight;
                    try { StartGame(); Install(); if (_own) LogDdraw(); _d._worked = _show; _d._wanted = O.Display; return; }
                    catch (GameGoneException)
                    {
                        string code = _p.ExitCode.ToString("x");
                        _log.Write("game " + _p.Pid + " ended before its main menu: display " + _show + ", exit code " + code + ", message of the game: " + (_box ?? "none"));
                        if (_reg != null) _reg.Release();
                        _reg = null; _p.Dispose(); _p = null; FreeDdraw();
                        if (unseen) { _inSight = true; i--; _log.Write("the same way once more, in sight"); continue; }      // maybe it is the hiding that this PC does not like
                        _inSight = false;
                        if (i + 1 >= ways.Length)
                            throw new GameFailException("Game vừa mở đã tự tắt" + (_box != null ? ", nó báo: \"" + _box + "\"" : "") + " (mã " + code + ", file " + Path.GetFileName(O.Variant.ExePath) + "). Hãy thử mở game bằng tay trên máy này xem có lên không.");
                    }
                }
            }

            FileStream _hold;                           // our ddraw.dll stays closed to others until the game has it

            void LogDdraw()
            {
                StringBuilder path = new StringBuilder(600); IntPtr m = Ddraw();
                _log.Write("ddraw.dll of the game: " + (m != IntPtr.Zero && GameNative.GetModuleFileNameExW(_p.Handle, m, path, path.Capacity) > 0 ? path.ToString() : "not found"));
                FreeDdraw();
            }

            void FreeDdraw() { if (_hold != null) { _hold.Dispose(); _hold = null; } }

            void StartGame()
            {
                string bad = GameRules.Validate(O);
                if (bad != null) throw new GameFailException(bad);
                if (IntPtr.Size != 4) throw new GameFailException("HLTPlay phải chạy ở chế độ 32-bit để điều khiển được game.");
                string np = GameRules.LoadNumberProblem(O);
                if (np != null) _log.Write("WARNING load: " + np);
                _log.Write("launch " + O.Variant.ExePath + " kind=" + O.Variant.Kind + " creator=" + O.CreatesSession + " host=" + O.HostIp + " number=" + O.ExpectedNumber + "/" + O.TotalPlayers
                    + " load=" + O.LoadFile + " as " + O.LoadWorldPlayer + " prefix=" + O.SavePrefix + " display=" + _show + " desktop=" + O.DesktopName);

#if !RELEASE
                if (!string.IsNullOrEmpty(O.DesktopName) && _desk == IntPtr.Zero)
                {
                    _desk = GameNative.CreateDesktopW(O.DesktopName, IntPtr.Zero, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero);
                    if (_desk == IntPtr.Zero || !GameNative.SetThreadDesktop(_desk)) throw new GameFailException("Không tạo được màn hình ẩn để chạy game (lỗi " + Marshal.GetLastWin32Error() + ").");
                }
#endif

                // one start at a time on this PC: the registry values are shared
                if (_mutex == null) _mutex = new Mutex(false, GameRules.StartMutex);
                long t0 = Now;
                while (!_mutexHeld)
                {
                    try { _mutexHeld = _mutex.WaitOne(300); } catch (AbandonedMutexException) { _mutexHeld = true; }
                    if (_mutexHeld) break;
                    Set(GamePhase.Starting, "Đợi game khác trên máy này mở xong…");
                    if (Now - t0 > GameRules.StartMutexWaitMs) throw new GameFailException("Một game khác trên máy này mở mãi chưa xong. Hãy đóng nó rồi thử lại.");
                    Sleep(1);
                }
                Set(GamePhase.Starting, "Đang mở game…");

                int width = GameRules.PickWidth(O.Variant.Widths, _show, Cnc, O.ScreenWidth, GameNative.GetSystemMetrics(0), GameNative.GetSystemMetrics(1));
                Dictionary<string, object> values = new Dictionary<string, object>();
                if (width > 0) values[GameRules.RegWidth] = width;
                values[GameRules.RegService] = GameRules.ServiceName();
                values[GameRules.RegPlayer] = O.PlayerName;
                values[GameRules.RegSession] = O.SessionName;
                _reg = new GameRegistry(GameRules.RegKey, Path.Combine(_d._workDir, "reg-backup.txt"), _log);
                _reg.Set(values);
                _log.Write("registry set: width " + width + ", service " + values[GameRules.RegService]);

                Dictionary<string, string> env = new Dictionary<string, string>();
                env["__COMPAT_LAYER"] = null; env["CNC_DDRAW_CONFIG_FILE"] = null;
                if (Cnc)
                {
                    string folderIni = Path.Combine(Dir, "ddraw.ini"), ini = Path.Combine(_d._workDir, "ddraw.ini");
                    File.WriteAllText(ini, GameFiles.DdrawIni(File.Exists(folderIni) ? File.ReadAllText(folderIni) : null, _show), new UTF8Encoding(false));
                    env["CNC_DDRAW_CONFIG_FILE"] = AsciiPath(ini);
                }
                else env["__COMPAT_LAYER"] = GameRules.CompatLayer;

                GameNative.STARTUPINFO si = new GameNative.STARTUPINFO();
                si.cb = Marshal.SizeOf(typeof(GameNative.STARTUPINFO));
                _quiet = O.Quiet && !_inSight;
                if (!string.IsNullOrEmpty(O.DesktopName)) si.lpDesktop = "WinSta0\\" + O.DesktopName;
                GameNative.PROCESS_INFORMATION pi;
                FreeDdraw();
                if (_own)
                    try { _hold = _d._ddraw.Open(); }
                    catch (Exception e) { _log.Write("cnc-ddraw: " + e.Message); throw new GameFailException("cnc-ddraw đã cài không còn đúng file ban đầu, có thể do phần mềm diệt virus, nên HLTPlay không mở game bằng nó. Vào Cài đặt bấm Gỡ cnc-ddraw rồi bấm Bắt đầu lại."); }
                string own = _own ? _d._ddraw.Dir : null;
                IntPtr block = GameNative.EnvironmentBlock(env);
                try
                {
                    StringBuilder cmd = new StringBuilder("\"" + O.Variant.ExePath + "\" " + GameRules.CommandLineArgs);
                    if (own != null) { GameNative.SetDllDirectoryW(own); _log.Write("our own cnc-ddraw instead of the DirectDraw of Windows"); }      // the game takes this over: looked through before the folder of Windows
                    if (!GameNative.CreateProcessW(O.Variant.ExePath, cmd, IntPtr.Zero, IntPtr.Zero, false, 0x4 | 0x400, block, Dir, ref si, out pi))
                        throw new GameFailException("Không mở được game (lỗi Windows " + Marshal.GetLastWin32Error() + "). Kiểm tra lại thư mục game.");
                }
                finally { Marshal.FreeHGlobal(block); if (own != null) GameNative.SetDllDirectoryW(null); }
                GameNative.AllowSetForegroundWindow(pi.pid);
                _p = new GameProc { Handle = pi.hProcess, Pid = pi.pid, ClickEaten = Cnc };
                try
                {
                    if (GameRules.KillGameWhenClientDies)
                    {
                        _p.Job = GameNative.CreateJobObjectW(IntPtr.Zero, null);
                        GameNative.JOBLIMIT lim = new GameNative.JOBLIMIT(); lim.LimitFlags = 0x2000 | 0x1000;     // kill on close ; helpers the game starts (dplaysvr) stay out
                        if (_p.Job == IntPtr.Zero || !GameNative.SetInformationJobObject(_p.Job, 9, ref lim, Marshal.SizeOf(typeof(GameNative.JOBLIMIT)))
                            || !GameNative.AssignProcessToJobObject(_p.Job, _p.Handle)) _log.Write("job object not set, error " + Marshal.GetLastWin32Error());
                    }
                    try { using (Process pr = Process.GetProcessById(pi.pid)) File.WriteAllText(_d.PidFile, pi.pid + "\t" + pr.StartTime.ToUniversalTime().Ticks + "\t" + O.Variant.ExePath); }
                    catch (Exception e) { _log.Write("pid file: " + e.Message); }
                    if (O.SaveDir != null)
                    {
                        // before the first instruction of the program: its save folder becomes the chosen one
                        byte[] have = _p.TryRead(GameRules.SaveDirRef, GameRules.SaveDirBytes.Length);
                        if (have == null || BitConverter.ToString(have) != BitConverter.ToString(GameRules.SaveDirBytes))
                        {
                            _log.Write("save folder: bytes at " + GameRules.SaveDirRef.ToString("x") + " are " + (have == null ? "unreadable" : BitConverter.ToString(have)));
                            throw new GameFailException("Bản game này khác với bản mà HLTPlay hỗ trợ nên không lưu trận được. Hãy dùng bản HD 0.5 hoặc bản R2R gốc.");
                        }
                        Directory.CreateDirectory(O.SaveDir);
                        uint s = _p.Alloc(512);
                        _p.WriteStr(s, O.SaveDir.TrimEnd('\\') + "\\");
                        _p.WriteU32(GameRules.SaveDirRef + 1, s);
                        _log.Write("save folder of the game: " + O.SaveDir);
                    }
                    _uncloak = 0; _outOfTaskbar = _soundOff = false; _taskbarNext = 0;
                    if (_quiet)
                    {
                        if (Same(GameRules.CallShowWindow, GameRules.ShowWindowBytes))
                        {
                            IntPtr k = GameNative.GetModuleHandleA("kernel32");
                            uint at = _p.Alloc(0x200);
                            _p.Write(at, GameCode.Cloak(at, (uint)(int)GameNative.GetProcAddress(k, "LoadLibraryA"), (uint)(int)GameNative.GetProcAddress(k, "GetProcAddress"), out _uncloak));
                            _cloakRes = at + 0x1f8;
                            byte[] call = { 0xE8, 0, 0, 0, 0, 0x90 };
                            BitConverter.GetBytes(at - (GameRules.CallShowWindow + 5)).CopyTo(call, 1);
                            _p.Write(GameRules.CallShowWindow, call);
                            _outOfTaskbar = true;
                        }
                        else { _quiet = Cnc; _log.Write((_quiet ? "start minimised" : "start in sight") + ": other bytes at " + GameRules.CallShowWindow.ToString("x")); }
                        if (_quiet && Same(GameRules.PlaySound, GameRules.PlaySoundBytes)) { _p.Write(GameRules.PlaySound + 3, GameRules.SoundOff); _soundOff = true; }
                    }
                    if (_show == DisplayMode.Full && !Cnc)
                    {
                        if (Same(GameRules.TextDc, GameRules.TextDcBytes))
                        {
                            uint at = _p.Alloc(0x80);
                            _p.Write(at, GameCode.TextColours(at));
                            byte[] call = { 0xE8, 0, 0, 0, 0, 0x90, 0x90 };
                            BitConverter.GetBytes(at - (GameRules.TextDc + 5)).CopyTo(call, 1);
                            _p.Write(GameRules.TextDc, call);
                        }
                        else _log.Write("colours of the texts left alone: other bytes at " + GameRules.TextDc.ToString("x"));
                    }
                    _shortWait = false;
                    if (_show == DisplayMode.Full && !Cnc)
                    {
                        if (Same(GameRules.ListModes, GameRules.ListModesBytes)) _p.Write(GameRules.ListModes, new byte[] { 0x90, 0x90, 0x90, 0x90, 0x90, 0x90 });
                        else _log.Write("list of the display modes left alone: other bytes at " + GameRules.ListModes.ToString("x"));
                        _shortWait = width > 0 && width == GameNative.GetSystemMetrics(0) && GameRules.HeightOf(width) == GameNative.GetSystemMetrics(1);
                    }
                    _direct = 0;
                    if (!_d._walk && Environment.GetEnvironmentVariable("DCL_WALK") == null && Same(GameLobby.At, GameLobby.Bytes))
                    {
                        uint at = _p.Alloc(GameLobby.Size);
                        _p.Write(at, GameLobby.Block(at, (uint)(int)GameNative.GetProcAddress(GameNative.GetModuleHandleA("kernel32"), "Sleep"),
                            (uint)(int)GameNative.GetProcAddress(GameNative.GetModuleHandleA("user32"), "PeekMessageA"), (uint)(int)GameNative.GetProcAddress(GameNative.GetModuleHandleA("user32"), "DispatchMessageA"),
                            _p.Read(GameLobby.AppGuid, 16), O.CreatesSession, O.SessionName, O.PlayerName, O.HostIp));
                        _p.Write(GameLobby.At, GameLobby.Jump(at));
                        _direct = at;
                    }
                    if (!Cnc && O.Variant.HasWndmode && _show != DisplayMode.Full)
                    {
                        uint m = _p.Alloc(4096);
                        _p.Write(m, Encoding.Default.GetBytes(Path.Combine(Path.Combine(Dir, "data"), "wndmode.dll") + "\0"));
                        IntPtr loadLibrary = GameNative.GetProcAddress(GameNative.GetModuleHandleA("kernel32"), "LoadLibraryA");
                        int? r = _p.RunThread((uint)(int)loadLibrary, m, 15000);
                        _log.Write("wndmode.dll loaded at " + (r.HasValue ? r.Value.ToString("x") : "(no answer)"));
                    }
                }
                finally { GameNative.ResumeThread(pi.hThread); GameNative.CloseHandle(pi.hThread); }
                _log.Write("game process " + pi.pid + " started");

                // window and main menu; error boxes of the first seconds are closed as ref/aoe.cs "guard" does
                t0 = Now;
                while (true)
                {
                    for (int i = 0; i < 10 && _shortWait; i++) { ShortWait(); if (_shortWait) Sleep(15); }        // has to be there before the game sets up its screen
                    Sleep(150);
                    if (_p.Window == IntPtr.Zero && _p.FindGameWindow() != IntPtr.Zero) _log.Write("window found");
                    IntPtr dlg = _p.FindDialog(null);
                    if (dlg != IntPtr.Zero)
                    {
                        string said = GameNative.BoxText(dlg);
                        if (said.Length > 0) _box = said;
                        _log.Write("dialog at start closed: [" + GameNative.TextOf(dlg) + "] " + said);
                        GameNative.PostMessageA(dlg, GameNative.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                        GameNative.PostMessageA(dlg, GameNative.WM_COMMAND, (IntPtr)1, IntPtr.Zero);
                        GameNative.PostMessageA(dlg, GameNative.WM_COMMAND, (IntPtr)2, IntPtr.Zero);
                    }
                    if (_quiet && Now - t0 > GameRules.QuietStartMs) Reveal("no main menu yet");
                    if (_p.Window != IntPtr.Zero && _p.ScreenName() == "Main Menu") { if (_direct != 0) { _direct = 0; _log.Write("the game did not ask for a lobby: through the menus"); } break; }
                    if (_p.Window != IntPtr.Zero && _direct != 0 && _p.U32(_direct + GameLobby.OArrived) != 0) { _log.Write("start is done, the game waits in front of its lobby"); break; }
                    if (Now - t0 > GameRules.WindowLimitMs)
                        throw new GameFailException("Game mở quá lâu mà chưa tới màn hình chính. Hãy thử mở game bằng tay một lần để xem nó báo gì.");
                }
                Borderless();
                if (_direct == 0) Sleep(700);                   // the menus need it
            }

            [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern int GetShortPathNameW(string path, StringBuilder shortPath, int n);

            static string AsciiPath(string path)
            {
                foreach (char c in path)
                    if (c > 126) { StringBuilder s = new StringBuilder(520); int n = GetShortPathNameW(path, s, 520); return n > 0 && n < 520 ? s.ToString() : path; }
                return path;
            }

            /// <summary>Plain HD with wndmode has no borderless mode of its own: take the frame away and centre the window. To be looked at on a real screen.</summary>
            void Borderless()
            {
                if (_show != DisplayMode.Borderless || Cnc || _p.Window == IntPtr.Zero || GameNative.IsIconic(_p.Window)) return;
                GameNative.RECT r;
                if (!GameNative.GetClientRect(_p.Window, out r) || r.r <= 0 || (r.r == _bw && r.b == _bh)) return;
                int style = GameNative.GetWindowLongA(_p.Window, -16);
                GameNative.SetWindowLongA(_p.Window, -16, style & ~(0x00C00000 | 0x00040000 | 0x00080000 | 0x00020000 | 0x00010000));
                int sw = GameNative.GetSystemMetrics(0), sh = GameNative.GetSystemMetrics(1);
                GameNative.SetWindowPos(_p.Window, IntPtr.Zero, Math.Max(0, (sw - r.r) / 2), Math.Max(0, (sh - r.b) / 2), r.r, r.b, 0x0020 | 0x0004 | 0x0010);
                _bw = r.r; _bh = r.b;
                _log.Write("borderless: frame removed, client " + r.r + "x" + r.b + " on screen " + sw + "x" + sh);
            }

            // ------------------------------------------------------------------------------------ our code in the game
            void Install()
            {
                Set(GamePhase.Starting, "Đang cài phần lưu trận vào game…");
                if (O.LoadFile == null) RoomDefaults();
                foreach (KeyValuePair<uint, byte[]> e in GameRules.Expected)
                {
                    byte[] have = _p.TryRead(e.Key, e.Value.Length);
                    if (have == null || BitConverter.ToString(have) != BitConverter.ToString(e.Value))
                    {
                        _log.Write("bytes at " + e.Key.ToString("x") + " are " + (have == null ? "unreadable" : BitConverter.ToString(have)) + ", expected " + BitConverter.ToString(e.Value));
                        throw new GameFailException("Bản game này khác với bản mà HLTPlay hỗ trợ nên không lưu trận được. Hãy dùng bản HD 0.5 hoặc bản R2R gốc.");
                    }
                }
                bool load = O.LoadFile != null;
                string loadPath = load ? Path.Combine(SaveFolder.Of(Dir, O.SaveDir), O.LoadFile) : null;
                int clock = load ? GameFiles.SaveClock(loadPath) : 0;
                if (clock < 0) clock = O.LoadWorldTimeMs;
                uint interval = (uint)O.SaveIntervalMs, next = ((uint)clock / interval + 1) * interval;     // counted from a multiple of the interval: the same step on every PC

                _y = new GameLayout(_p.Alloc(GameLayout.Size));
                string auto = O.SavePrefix + (char)('0' + O.FirstSlot) + ".gmx";
                byte[] table, lines, text;
                GameCode.Texts(_y, load, GameRules.Clock(clock), load ? File.GetLastWriteTime(loadPath).ToString("HH:mm dd/MM") : "", out table, out lines, out text);
                _p.Write(_y.Step, GameCode.Step(_y, _y.AutoName + (uint)O.SavePrefix.Length, O.SaveSlots, out _remote));
                _p.Write(_y.Load, GameCode.Load(_y));
                _p.Write(_y.GetText, GameCode.GetText(_y));
                _p.Write(_y.Fill, GameCode.Fill(_y));
                _p.Write(_y.Table, table); _p.Write(_y.Lines, lines); _p.Write(_y.Text, text);
                _p.WriteU32(_y.Next, next); _p.WriteU32(_y.Interval, interval);
                _p.WriteU32(_y.SleepFn, (uint)(int)GameNative.GetProcAddress(GameNative.GetModuleHandleA("kernel32"), "Sleep"));
                _p.WriteU32(_y.LoadRes, 0xffffffff);
                _p.WriteStr(_y.AutoName, auto); _p.WriteStr(_y.NowName, O.SavePrefix + "x.gmx");
                if (load) { _p.WriteStr(_y.LoadName, O.LoadFile); _p.WriteU32(_y.MyPlayer, (uint)O.LoadWorldPlayer); _p.WriteU32(_y.Mode, 1); }

                _p.WriteU32(GameRules.SlotGetText, _y.GetText);
                if (load) { _p.Write(GameRules.FillPatch, GameCode.FillJump(_y)); _p.Write(GameRules.CallAfterGen, GameCode.LoadCall(_y)); }
                _canSay = Same(GameRules.FnShowLine, GameRules.ShowLineBytes) && Same(GameRules.FnShowPause, GameRules.ShowPauseBytes) && Same(GameRules.FnHidePause, GameRules.HidePauseBytes);
                if (!_canSay) _log.Write("no line in the game about a lost player: other bytes at " + GameRules.FnShowLine.ToString("x"));
                byte[] list = _p.TryRead(GameRules.CallScoreText, 5);        // only an extra: another game version goes without it
                if (list != null && BitConverter.ToString(list) == BitConverter.ToString(GameRules.ScoreTextBytes))
                { WritePings(null); _p.Write(_y.Ping, GameCode.Ping(_y)); _p.WriteStr(_y.PingText, "  %d ms"); _p.Write(GameRules.CallScoreText, GameCode.PingCall(_y)); }
                else _log.Write("no ping behind the names: other bytes at " + GameRules.CallScoreText.ToString("x"));
                _p.WriteU32(GameRules.SlotUpdate, _y.Step);
                _log.Write("code installed at " + _y.M.ToString("x") + (load ? ", load " + O.LoadFile + " clock " + clock : ", new match") + ", first autosave at " + next + " every " + interval + " into " + auto);
            }

            // ------------------------------------------------------------------------------------ menus
            void Keys(params int[] keys)
            {
                foreach (int k in keys) { _p.Key(k); Sleep(GameRules.KeyGapMs); }
            }

            string WaitScreen(string leave, string want, int ms)
            {
                long t0 = Now; string scr;
                while (true)
                {
                    scr = _p.TopScreen();
                    if (want != null ? scr == want : (scr != null && scr != leave)) return scr;
                    if (Now - t0 > ms) return scr;
                    Sleep(100);
                }
            }

            bool _straight; uint _direct;                                   // our block in front of the lobby, 0 = through the menus

            /// <summary>Lets the game go on into its lobby. False = it went to its main menu instead.</summary>
            bool Straight()
            {
                uint at = _direct; _direct = 0;
                long t0 = Now;
                _p.WriteU32(at + GameLobby.OGo, 1);
                string scr = null;
                while (Now - t0 < GameRules.StraightMs)
                {
                    Sleep(100); scr = _p.ScreenName();
                    if (scr == "MP Setup Screen" && (_p.U32(_p.CommPtr + GameRules.CommMe) != 0 || Now - t0 > 6000)) { _log.Write("straight in the lobby after " + (Now - t0) + " ms"); return true; }
                    if (scr == "Main Menu") break;
                }
                _d._walk = true;                            // does not work on this PC (or with this host): from now on through the menus
                _log.Write("not straight into the lobby, after " + (Now - t0) + " ms at [" + scr + "]: through the menus");
                return false;
            }

            /// <summary>From wherever the game stands to the lobby (session creator) or to the list of sessions (joiner).</summary>
            void Menus()
            {
                if (_direct != 0)
                {
                    if (!O.CreatesSession) return;          // Join() goes on
                    Set(GamePhase.Menu, "Đang mở phòng trong game…");
                    if (Straight()) { _straight = true; return; }
                }
                Set(GamePhase.Menu, "Đang vào mục chơi mạng trong game…");
                long t0 = Now; string last = null; int same = 0;
                while (true)
                {
                    string scr = _p.TopScreen();
                    if (scr == "MP Setup Screen") return;
                    if (scr == "Join Screen" && !O.CreatesSession) return;
                    if (Now - t0 > GameRules.MenuLimitMs)
                        throw new GameFailException("Game không vào được mục chơi mạng (đang đứng ở \"" + scr + "\"). Hãy bấm Kiểm tra máy rồi thử lại.");
                    int[] keys = null;
                    if (scr == "Main Menu") keys = new int[] { GameNative.VK_DOWN, GameNative.VK_RETURN };
                    else if (scr == "MP Startup Screen") keys = new int[] { GameNative.VK_TAB, GameNative.VK_RETURN };
                    else if (scr == "Join Screen") keys = new int[] { GameNative.VK_TAB, GameNative.VK_TAB, GameNative.VK_RETURN };
                    else if (scr == "Create Dialog") keys = new int[] { GameNative.VK_TAB, GameNative.VK_RETURN };
                    else if (scr == "OKDialog" || scr == "Main Error Screen") keys = new int[] { GameNative.VK_RETURN };
                    if (keys == null) { Sleep(200); continue; }
                    Sleep(GameRules.MenuSettleMs);
                    if (_p.TopScreen() != scr) continue;                   // moved on by itself meanwhile
                    if (scr == last) same++; else { last = scr; same = 0; }
                    if (same == 3) Reveal("keys and clicks do nothing at [" + scr + "]");
                    if (same >= 5)
                        throw new GameFailException(scr == "OKDialog" || scr == "Main Error Screen"
                            ? "Game báo lỗi khi mở phần chơi mạng. Hãy bấm Kiểm tra máy (DirectPlay, tường lửa) rồi thử lại."
                            : "Game không đi tiếp được ở màn hình \"" + scr + "\". Hãy đóng game và thử lại.");
                    _log.Write("screen [" + scr + "] -> keys " + string.Join(",", Array.ConvertAll(keys, delegate(int k) { return k.ToString("x"); })));
                    double[] at = scr == "Join Screen" ? GameRules.CreateButton : scr == "MP Startup Screen" ? GameRules.ServiceOk : null;
                    if (same % 2 == 1 && at != null && Answers()) { _log.Write("keys did nothing: click"); _p.Click(at[0], at[1]); }
                    else Keys(keys);
                    string after = WaitScreen(scr, null, GameRules.ScreenChangeMs);
                    if (scr == "Create Dialog" && after == "Join Screen") after = WaitScreen("Join Screen", null, GameRules.ScreenChangeMs);    // the lobby is being opened
                    _log.Write("screen now [" + after + "]");
                }
            }

            /// <summary>Joiner: wait for the turn, then type the address into DirectPlay's "Locate Session" box and enter the session.</summary>
            void Join()
            {
                ReleaseMutex();
                Set(GamePhase.WaitingTurn, "Đợi tới lượt vào phòng trong game…");
                long t0 = Now;
                if (_direct != 0)
                {
                    while (!JoinReq && (!ListReq || HostStraight)) Turn(t0);
                    if (HostStraight)
                    {
                        Set(GamePhase.Joining, "Đang vào phòng trong game của máy " + O.HostIp + "…");
                        if (Straight()) return;
                    }
                    else
                    {
                        _log.Write("the creator opened the session through the menus: the same way in");
                        _p.WriteU32(_direct + GameLobby.OGo, 2); _direct = 0;
                        for (long w = Now; _p.ScreenName() != "Main Menu" && Now - w < GameRules.StraightMs; ) Sleep(100);
                        Sleep(300);
                    }
                    AgainThroughMenus();
                    t0 = Now;
                }
                while (!JoinReq && !ListReq) Turn(t0);
                for (int attempt = 1; ; attempt++)
                {
                    if (JoinReq) Set(GamePhase.Joining, "Đang vào phòng trong game của máy " + O.HostIp + "…");
                    _p.Key(GameNative.VK_RETURN);                                           // "Show Games"
                    IntPtr dlg = IntPtr.Zero; t0 = Now;
                    bool clicked = false;
                    while (dlg == IntPtr.Zero && Now - t0 < GameRules.LocateDialogMs)
                    {
                        Sleep(100); dlg = _p.FindDialog("Locate Session");
                        if (dlg == IntPtr.Zero && !clicked && Now - t0 > 2000) { clicked = true; _p.Click(GameRules.ShowGames[0], GameRules.ShowGames[1]); _log.Write("Enter did nothing: click on Show Games"); }
                    }
                    if (dlg != IntPtr.Zero)
                    {
                        IntPtr edit = GameNative.FindWindowExA(dlg, IntPtr.Zero, "Edit", null), res;
                        GameNative.SendMessageTimeoutA(edit, GameNative.WM_SETTEXT, IntPtr.Zero, O.HostIp, 2, 3000, out res);
                        GameNative.PostMessageA(dlg, GameNative.WM_COMMAND, (IntPtr)1, IntPtr.Zero);
                        _log.Write("Locate Session: address " + O.HostIp + " given");
                    }
                    else _log.Write("Locate Session box did not appear");
                    Sleep(GameRules.SessionListWaitMs);
                    t0 = Now;
                    if (!JoinReq) _log.Write("the list is there, waiting for the turn");
                    while (!JoinReq) Turn(t0);
                    Set(GamePhase.Joining, "Đang vào phòng trong game của máy " + O.HostIp + "…");
                    if (clicked) _p.Click(GameRules.JoinButton[0], GameRules.JoinButton[1]);
                    else Keys(GameNative.VK_TAB, GameNative.VK_TAB, GameNative.VK_RETURN);
                    string scr = WaitScreen(null, "MP Setup Screen", clicked ? GameRules.JoinLobbyMs : 5000);
                    // The Join button lies where the lobby has "I'm Ready": a click that comes while the game is already joining ticks it, and his number, team and civilisation are locked.
                    // A game that is joining does not answer, or shows a box: wait for it.
                    for (long w = Now; scr != "MP Setup Screen" && scr != "OKDialog" && scr != "Main Menu" && (scr != "Join Screen" || !Answers()) && Now - w < GameRules.JoinLobbyMs; ) scr = WaitScreen(null, "MP Setup Screen", 500);
                    if (scr == "Join Screen" && !clicked && Answers() && _p.TopScreen() == "Join Screen") { _log.Write("keys did nothing: click on Join"); _p.Click(GameRules.JoinButton[0], GameRules.JoinButton[1]); scr = WaitScreen(null, "MP Setup Screen", GameRules.JoinLobbyMs); }
                    if (scr == "MP Setup Screen") return;
                    _log.Write("join attempt " + attempt + " ended at screen [" + scr + "]");
                    Reveal("joining did not work");
                    if (attempt >= GameRules.JoinTries)
                        throw new GameFailException("Không vào được phòng trong game của máy " + O.HostIp + ". Kiểm tra mạng LAN ảo và tường lửa của máy mở phòng rồi thử lại.");
                    if (scr == "OKDialog") { _p.Key(GameNative.VK_RETURN); Sleep(500); }
                    _p.Key(GameNative.VK_ESCAPE);                                           // back one screen, then the walk leads here again (not proven yet)
                    WaitScreen("Join Screen", null, 3000);
                    AgainThroughMenus();
                }
            }

            /// <summary>The way in took a while: the host may have given the turn to somebody else (since 0.3.9), so it is asked for again. An older host says "join" again within 10 s.</summary>
            void AgainThroughMenus()
            {
                Set(GamePhase.Menu, "Đang vào mục chơi mạng trong game…");
                JoinReq = false; ListReq = true;
                Menus();
                Set(GamePhase.WaitingTurn, "Đợi tới lượt vào phòng trong game…");
            }

            /// <summary>The game takes messages at the moment; false = it is busy, a click would only reach what it shows next.</summary>
            bool Answers()
            {
                IntPtr res;
                return GameNative.SendMessageTimeoutA(_p.Window, 0, IntPtr.Zero, "", 2, 400, out res) != IntPtr.Zero;
            }

            void Turn(long since)
            {
                if (Now - since > GameRules.ParkLimitMs) throw new GameFailException("Đợi quá lâu mà chưa tới lượt vào phòng trong game. Hãy bắt đầu lại.");
                Sleep(100);
            }

            // ------------------------------------------------------------------------------------ lobby
            int Humans(int[] kinds) { int n = 0; for (int i = 1; i < kinds.Length; i++) if (GameRules.IsHuman(kinds[i])) n++; return n; }

            void Lobby()
            {
                uint c = _p.CommPtr;
                _log.Write("in lobby: session number " + _p.U32(c + GameRules.CommMe) + " (expected " + O.ExpectedNumber + "), host flag " + _p.U32(c + GameRules.CommHost));
                Set(GamePhase.InLobby, O.CreatesSession ? "Đã mở phòng trong game, đợi mọi người vào" : "Đã vào phòng trong game");
                long menuSince = -1, loadSince = -1, nextStart = 0; string lastScr = null;
                bool coloured = O.LoadFile != null || O.Colour < 1 || O.Colour > 8 || Choose("colour", GameRules.LobbyColours, O.Colour - 1);
                for (int i = 1; i < GameRules.LobbyTries && !coloured; i++) { Sleep(500); coloured = Choose("colour", GameRules.LobbyColours, O.Colour - 1); }      // only while he does not see the window
                if (O.LoadFile == null && O.Team > 0) Choose("team", GameRules.LobbyTeams, O.Team);
                if (O.LoadFile == null)
                {
                    uint g = _p.U32(GameRules.GameObject); byte[] civ = _p.TryRead(g + GameRules.Civilisations, 8);
                    _log.Write("lobby: map size " + _p.U32(g + GameRules.MapSize) + ", civilisations " + (civ == null ? "?" : BitConverter.ToString(civ)));
                    Reveal("lobby of the game");
                }
                while (true)
                {
                    Sleep(200);
                    if (_p.U32(_y.Steps) > 0) return;
                    string scr = _p.TopScreen();
                    if (scr != lastScr) { _log.Write("lobby: screen [" + scr + "]"); lastScr = scr; }
                    int[] kinds = _p.PlayerKinds(); int was = _lobby; _lobby = Humans(kinds);
                    if (was != _lobby) _log.Write("lobby: rows " + string.Join(" ", Array.ConvertAll(kinds, delegate(int k) { return k.ToString(); }), 1, Math.Max(0, kinds.Length - 1)));
                    if (FrontReq) Front(); else FollowFront();
                    if (scr == "MP Setup Screen")
                    {
                        menuSince = loadSince = -1;
                        if (_phase != GamePhase.InLobby) Set(GamePhase.InLobby, "Đang ở phòng trong game");
                        if (!coloured) { int n = OwnNumber(); coloured = n == O.Colour; _number = coloured ? 0 : n; }      // the room warns when somebody else has it
                        if (ReadyReq) { ReadyReq = false; Ready(); }
                        if (StartReq && Now >= nextStart)
                        {
                            if (StartTries >= GameRules.StartTries)
                            { StartReq = false; _step = "Chưa bắt đầu được trận: có người chưa sẵn sàng trong game"; _log.Write("start: gave up after " + StartTries + " tries"); }
                            else
                            {
                                StartTries = StartTries + 1;
                                if (StartTries % 2 == 1) { _p.Click(GameRules.StartButton[0], GameRules.StartButton[1]); _log.Write("start: click, try " + StartTries); }
                                else { _p.Key(GameNative.VK_RETURN); _log.Write("start: Enter, try " + StartTries); }
                                _step = "Đang bấm bắt đầu trận…";
                                nextStart = Now + GameRules.StartCheckMs;
                            }
                        }
                    }
                    else if (GameRules.IsLobbyPart(scr))
                    {
                        menuSince = loadSince = -1;             // he looks at the settings, the lobby is still there behind it
                        if (_phase != GamePhase.InLobby) Set(GamePhase.InLobby, "Đang ở phòng trong game");
                    }
                    else if (scr == "OKDialog" && O.LoadFile == null) { menuSince = loadSince = -1; }      // new match: he sees the lobby and does everything himself
                    else if (scr == "OKDialog")
                    {
                        _log.Write("lobby: message box of the game closed with Enter");
                        Sleep(400); _p.Key(GameNative.VK_RETURN); Sleep(400);
                        if (StartReq) _step = "Có người chưa sẵn sàng, đang thử lại…";
                    }
                    else if (scr == "Main Menu" || scr == "MP Startup Screen" || scr == "Join Screen" || scr == "Create Dialog" || scr == "Main Error Screen")
                    {
                        if (menuSince < 0) menuSince = Now;
                        if (Now - menuSince > 1500) throw new GameFailException("Phòng trong game đã đóng (máy mở phòng thoát hoặc mất kết nối). Hãy bắt đầu lại.");
                    }
                    else
                    {
                        StartReq = false;
                        if (loadSince < 0) { loadSince = Now; Set(GamePhase.Loading, O.LoadFile != null ? "Đang nạp trận đã lưu…" : "Đang tạo trận mới…"); }
                        if (Now - loadSince > GameRules.LoadingLimitMs) throw new GameFailException("Trận không bắt đầu được sau " + (GameRules.LoadingLimitMs / 1000) + " giây. Hãy đóng game và thử lại.");
                    }
                    Publish(false);
                }
            }

            /// <summary>Presses a button of the own row (team, player number) as often as needed, like the player would. Only a help: he can change it.</summary>
            bool Choose(string what, uint buttons, int want)
            {
                try
                {
                    int me = (int)_p.U32(_p.CommPtr + GameRules.CommMe), clicks = 0, moves = 0, state = -1;
                    uint screen = _p.U32(GameRules.ScreenMgr + 0xc), b = me < 1 || me > 8 ? 0 : _p.U32(screen + buttons + 4 * (uint)(me - 1));
                    int sw = (int)_p.U32(screen + GameRules.PanelW), sh = (int)_p.U32(screen + GameRules.PanelW + 4);
                    if (b != 0 && _p.ScreenName() == "MP Setup Screen" && sw >= 640 && sh >= 480)
                    {
                        double x = (_p.U32(b + GameRules.PanelX) + _p.U32(b + GameRules.PanelW) / 2.0) / sw, y = (_p.U32(b + GameRules.PanelX + 4) + _p.U32(b + GameRules.PanelW + 4) / 2.0) / sh;
                        state = _p.I16(b + GameRules.ButtonState); long since = Now;       // not for ever: the player does not see the game meanwhile
                        while (state >= 0 && Now - since < GameRules.LobbyChooseMs && _p.ScreenName() == "MP Setup Screen" && moves < GameRules.LobbyMoves && clicks - moves < GameRules.LobbyMisses && x > 0 && x < 1 && y > 0 && y < 1)
                        {
                            if (state == want)                  // a click that was thought lost may still come
                            {
                                if (clicks == moves) break;
                                Sleep(400); state = _p.I16(b + GameRules.ButtonState); if (state == want) break;
                                moves++; continue;
                            }
                            _p.Click(x, y); clicks++;
                            int was = state;
                            for (int i = 0; i < 20 && state == was; i++) { Sleep(50); state = _p.I16(b + GameRules.ButtonState); }
                            if (state != was) moves++;           // a busy game misses clicks or answers late (then one is too many and it goes round again)
                        }
                    }
                    _log.Write(what + ": " + (state == want ? "chosen " : "NOT chosen ") + want + ", button " + state + " after " + clicks + " clicks");
                    return state == want;
                }
                catch (GameGoneException) { throw; }
                catch (Exception e) { _log.Write(what + ": " + e.Message); return false; }
            }

            /// <summary>Own player number in the lobby (it is the colour), 0 = not known.</summary>
            int OwnNumber()
            {
                int me = (int)_p.U32(_p.CommPtr + GameRules.CommMe);
                uint b = me < 1 || me > 8 || _p.ScreenName() != "MP Setup Screen" ? 0 : _p.U32(_p.U32(GameRules.ScreenMgr + 0xc) + GameRules.LobbyColours + 4 * (uint)(me - 1));
                int state = b == 0 ? -1 : _p.I16(b + GameRules.ButtonState);
                return state < 0 || state > 7 ? 0 : state + 1;
            }

            void Ready()
            {
                int state = GameRules.ReadReady(_p, _p.CommPtr, (int)_p.U32(_p.CommPtr + GameRules.CommMe));
                if (state == 1 || (state < 0 && _readyDone)) { _log.Write("ready: already set"); return; }
                for (int i = 0; i < 3; i++)
                {
                    if (GameRules.ReadyByKeys(O.Variant.Kind, O.CreatesSession)) Keys(GameNative.VK_TAB, GameNative.VK_SPACE);
                    else { double[] at = O.CreatesSession ? GameRules.ReadyCreator : GameRules.ReadyJoiner; _p.Click(at[0], at[1]); }
                    _readyDone = true;
                    Sleep(500);
                    state = GameRules.ReadReady(_p, _p.CommPtr, (int)_p.U32(_p.CommPtr + GameRules.CommMe));
                    _log.Write("ready: ticked, state " + state);
                    if (state != 0) break;                      // set, or not known: a second tick would take it away again
                }
            }

            bool _quiet, _cameUp; uint _uncloak, _cloakRes;

            /// <summary>The player takes over (or the way there does not work without a window): the game comes to the front.</summary>
            void Reveal(string why)
            {
                if (!_quiet) return;
                _quiet = false;
                _log.Write("window shown: " + why + (_uncloak != 0 ? ", cloak result " + _p.U32(_cloakRes).ToString("x") : ""));
                Front();
                Borderless();
            }

            /// <summary>Without the cloak: minimised. Only cnc-ddraw takes that, the DirectDraw of Windows does not start with a minimised window.</summary>
            void StayQuiet()
            {
                if (!_quiet || _p == null || _uncloak != 0 || _p.Window == IntPtr.Zero || GameNative.IsIconic(_p.Window)) return;
                if (!_cameUp) { _cameUp = true; _log.Write("window minimised"); }
                GameNative.ShowWindowAsync(_p.Window, 7);
            }

            bool _outOfTaskbar, _soundOff; long _taskbarNext;

            /// <summary>Shown now: the game gets its button in the taskbar. DirectDraw may put back the old style of the window later, so it is looked at again now and then.</summary>
            void InTaskbar()
            {
                if (_quiet || !_outOfTaskbar || _p == null || _p.Window == IntPtr.Zero || Now < _taskbarNext) return;
                _taskbarNext = Now + 2000;
                try
                {
                    int style = GameNative.GetWindowLongA(_p.Window, -20);
                    if ((style & 0x80) == 0) return;
                    GameNative.SetWindowLongA(_p.Window, -20, style & ~0x80);
                    if (_show != DisplayMode.Full) GameNative.SetWindowPos(_p.Window, IntPtr.Zero, 0, 0, 0, 0, 0x4037);        // the frame of a normal window: no size, place, order, activation; without waiting
                    if (!string.IsNullOrEmpty(O.DesktopName)) return;
                    ITaskbarList bar = (ITaskbarList)new TaskbarList();
                    bar.HrInit(); bar.AddTab(_p.Window); Marshal.ReleaseComObject(bar);
                    _log.Write("button in the taskbar");
                }
                catch (GameGoneException) { throw; }
                catch (Exception e) { _log.Write("button in the taskbar: " + e.Message); }
            }

            /// <summary>What the room of a new match starts with: Random for everybody, and the map by the number of people. The players can change both.
            /// exwe.dll would put the size of the last room back over it.</summary>
            void RoomDefaults()
            {
                foreach (object[] c in GameRules.RoomCivilisation)
                    if (Same((uint)c[0], (byte[])c[1])) _p.Write((uint)c[0], (byte[])c[2]);
                    else _log.Write("civilisations left alone: other bytes at " + ((uint)c[0]).ToString("x"));
                byte[] map = _p.TryRead(GameRules.RoomMapSize, GameRules.RoomMapSizeBytes.Length), known = (byte[])GameRules.RoomMapSizeBytes.Clone();
                if (map != null) known[1] = map[1];              // other games have another size there
                if (map != null && BitConverter.ToString(map) == BitConverter.ToString(known))
                {
                    _p.Write(GameRules.RoomMapSize + 1, new byte[] { GameRules.MapFor(O.TotalPlayers) });
                    _log.Write("map size of the room: " + GameRules.MapFor(O.TotalPlayers) + " instead of " + map[1]);
                }
                else _log.Write("map size left alone: other bytes at " + GameRules.RoomMapSize.ToString("x"));
                if (Same(GameRules.OldSettings, GameRules.OldSettingsBytes))
                {
                    uint at = _p.Alloc(0x40); byte[] call = { 0xE8, 0, 0, 0, 0, 0x90 };
                    _p.Write(at, GameCode.KeepMap(at));
                    BitConverter.GetBytes(at - (GameRules.OldSettings + 6 + 5)).CopyTo(call, 1);
                    _p.Write(GameRules.OldSettings + 6, call);
                }
                else _log.Write("settings of the last room left alone: other bytes at " + GameRules.OldSettings.ToString("x"));
                if (!O.CreatesSession || O.Rows.Count == 0) return;
                if (Same(GameRules.FreeRow, GameRules.FreeRowBytes))
                {
                    byte[] code = GameCode.RowByName(0, GameRules.FreeRow + 21, O.Rows); uint at = _p.Alloc(code.Length); byte[] call = { 0xE8, 0, 0, 0, 0, 0x90 };
                    _p.Write(at, GameCode.RowByName(at, GameRules.FreeRow + 21, O.Rows));
                    BitConverter.GetBytes(at - (GameRules.FreeRow + 5)).CopyTo(call, 1);
                    _p.Write(GameRules.FreeRow, call);
                    _log.Write("rows of the lobby: " + string.Join(", ", O.Rows.ConvertAll(delegate(KeyValuePair<int, string> r) { return r.Key + " " + r.Value; }).ToArray()));
                }
                else _log.Write("rows of the lobby left to the game: other bytes at " + GameRules.FreeRow.ToString("x"));
            }

            bool _shortWait;

            /// <summary>The ddraw.dll that the game has loaded, zero when there is none (yet).</summary>
            IntPtr Ddraw()
            {
                IntPtr[] mods = new IntPtr[256]; int need; StringBuilder name = new StringBuilder(260);
                if (!GameNative.EnumProcessModules(_p.Handle, mods, mods.Length * IntPtr.Size, out need)) return IntPtr.Zero;
                for (int i = 0; i < Math.Min(mods.Length, need / IntPtr.Size); i++)
                    if (GameNative.GetModuleBaseNameW(_p.Handle, mods[i], name, 260) > 0 && string.Equals(name.ToString(), "ddraw.dll", StringComparison.OrdinalIgnoreCase)) return mods[i];
                return IntPtr.Zero;
            }

            /// <summary>The game is as large as the screen: Windows' DirectDraw has nothing to wait for, see GameRules.DdrawWait. Only in the memory of this game; without the known bytes nothing is changed.</summary>
            void ShortWait()
            {
                try
                {
                    uint lib = (uint)(int)Ddraw();
                    if (lib == 0) return;       // too early
                    _shortWait = false;
                    uint pe = lib + _p.U32(lib + 0x3c), sec = pe + 24 + (uint)_p.I16(pe + 20);       // first section = the code
                    byte[] code = _p.TryRead(lib + _p.U32(sec + 12), (int)Math.Min(_p.U32(sec + 8), 4u << 20)), want = GameRules.DdrawWait;
                    int at = -1, found = 0;
                    for (int i = 0; code != null && i + want.Length <= code.Length; i++)
                    {
                        int k = 0; while (k < want.Length && code[i + k] == want[k]) k++;
                        if (k == want.Length) { at = i; found++; }
                    }
                    if (found != 1) { _log.Write("wait of ddraw.dll left alone: found " + found + " times"); return; }
                    _p.Write(lib + _p.U32(sec + 12) + (uint)at + 1, new byte[] { GameRules.DdrawWaitMs, 0 });
                    _log.Write("wait of ddraw.dll shortened at " + (lib + _p.U32(sec + 12) + (uint)at).ToString("x"));
                }
                catch (GameGoneException) { throw; }
                catch (Exception e) { _shortWait = false; _log.Write("wait of ddraw.dll: " + e.Message); }
            }

            IntPtr _seenFront = (IntPtr)(-1);

            /// <summary>An unseen full screen game that loses the front costs 6 to 8 seconds: Windows minimises it and sets the screen up twice more. So it gets the front back from our own window; who else took it is only written down.</summary>
            void HoldFront()
            {
                if (!_quiet || _p == null || _uncloak == 0 || _show != DisplayMode.Full || Cnc || !string.IsNullOrEmpty(O.DesktopName)) return;
                IntPtr f = GameNative.GetForegroundWindow(); int pid = 0;
                if (f != IntPtr.Zero) GameNative.GetWindowThreadProcessId(f, out pid);
                bool own = pid == Process.GetCurrentProcess().Id;
                if (f != _seenFront)
                {
                    _seenFront = f; string who = "nobody";
                    if (pid == _p.Pid) who = "the game";
                    else if (own) who = "our window";
                    else if (f != IntPtr.Zero)
                        try { using (Process pr = Process.GetProcessById(pid)) who = pr.ProcessName + ", " + GameNative.ClassOf(f); } catch (Exception) { who = "process " + pid; }
                    _log.Write("in front: " + who);
                }
                if (own && _p.Window != IntPtr.Zero) GameNative.SetForegroundWindow(_p.Window);
            }

            void Front()
            {
                FrontReq = false; _quiet = false;
                if (_uncloak != 0 && _p.Window != IntPtr.Zero)
                {
                    // still unseen: make it active, so that it draws the screen it stands at. Until now it drew nothing, the picture is an old one
                    bool real = string.IsNullOrEmpty(O.DesktopName), full = real && _show == DisplayMode.Full && !Cnc;
                    long t = Now, busy = 0; IntPtr res;
                    bool small = GameNative.IsIconic(_p.Window), was = !small && GameNative.GetForegroundWindow() == _p.Window;       // in front all the time: the screen is set up already, no long wait
                    if (small) GameNative.ShowWindowAsync(_p.Window, 9);               // Windows minimises a full screen game that loses the front: open it now, while nobody sees it
                    if (real) GameNative.SetForegroundWindow(_p.Window);
                    // full screen of Windows' own DirectDraw: the game stands still for some seconds while the screen is set up anew, only then it draws
                    while (!Stop && !_p.Exited && Now - t < (full && !was ? GameRules.FullDrawMs : 400))
                    {
                        long t1 = Now;
                        GameNative.SendMessageTimeoutA(_p.Window, 0, IntPtr.Zero, null, 2, 5000, out res);
                        busy = Math.Max(busy, Now - t1);
                        Thread.Sleep(150);
                        if (busy > 1000) { Thread.Sleep(400); break; }
                    }
                    _log.Write("drawn unseen for " + (Now - t) + " ms, longest standstill " + busy + " ms, was in front: " + was + (small ? ", minimised" : ""));
                }
                if (_uncloak != 0) { _p.RunThread(_uncloak, 0, 3000); _log.Write("cloak off: result " + _p.U32(_cloakRes).ToString("x")); _uncloak = 0; }
                if (_soundOff) { _soundOff = false; _p.Write(GameRules.PlaySound + 3, GameRules.SoundOn); }
                if (_p.Window == IntPtr.Zero) return;
                InTaskbar();
                bool min = GameNative.IsIconic(_p.Window);
                if (min) GameNative.ShowWindowAsync(_p.Window, 9);
                if (!string.IsNullOrEmpty(O.DesktopName)) return;
                GameNative.SetForegroundWindow(_p.Window);
                if (_frontAsked >= 0) return;               // asked for again: the first one is still being followed
                _frontAsked = Now; _frontNext = Now + GameRules.FrontAgainMs; _frontWas = min;
            }

            long _frontAsked = -1, _frontNext; bool _frontWas; int _slowUps;

            /// <summary>A minimised full screen game stands still for some seconds while its screen is set up. Who clicks HLTPlay again meanwhile takes the front from it, and Windows minimises it once more.
            /// So the game gets the front back from our own window until it is there. Another program in front is left alone.</summary>
            void FollowFront()
            {
                if (_frontAsked < 0 || _p.Window == IntPtr.Zero) return;
                IntPtr f = GameNative.GetForegroundWindow(); int pid = 0; bool min = GameNative.IsIconic(_p.Window);
                if (f != IntPtr.Zero) GameNative.GetWindowThreadProcessId(f, out pid);
                bool there = f == _p.Window && !min && Answers();
                if (there || Now - _frontAsked > GameRules.FrontLimitMs)
                {
                    _log.Write((there ? "game in front after " : "game NOT in front after ") + (Now - _frontAsked) + " ms" + (_frontWas ? ", was minimised" : "") + (min ? ", is minimised" : ""));
                    // another program in front at the end: the player went there himself
                    if (Now - _frontAsked >= GameRules.SlowFrontMs && (there || f == IntPtr.Zero || pid == _p.Pid || pid == Process.GetCurrentProcess().Id)) _slowUps++;
                    _frontAsked = -1; return;
                }
                if (Now < _frontNext || (f != IntPtr.Zero && pid != Process.GetCurrentProcess().Id && pid != _p.Pid) || !Answers()) return;
                _frontNext = Now + GameRules.FrontAgainMs;
                if (min) GameNative.ShowWindowAsync(_p.Window, 9);
                GameNative.SetForegroundWindow(_p.Window);
            }

            bool Same(uint at, byte[] want)
            {
                byte[] have = _p.TryRead(at, want.Length);
                return have != null && BitConverter.ToString(have) == BitConverter.ToString(want);
            }

            bool _canSay, _telling, _wasPaused, _saidPause; long _pausedSince = -1, _sayNext;

            /// <summary>Who was lost is printed inside the game: while it stands and waits for him, and below the game's own "Game paused/unpaused." when the pause is there.</summary>
            void Tell(bool lost)
            {
                TellReq = 0;
                _telling = lost && _canSay; _wasPaused = false; _sayNext = 0;
                if (!lost) { if (_saidPause) { _saidPause = false; _p.WriteU32(_y.Say, 3); } return; }
                string text = GameRules.DropText(Who);
                _p.WriteStr(_y.DropText, text);
                _log.Write("line in the game: " + text);
            }

            string _lagSaid; long _lagNext; bool _hangs; int[] _pingsIn;

            void WritePings(int[] ms)
            {
                byte[] b = new byte[36];
                for (int i = 0; i < 9; i++) BitConverter.GetBytes(ms != null && i < ms.Length ? ms[i] : -1).CopyTo(b, 4 * i);
                _p.Write(_y.Pings, b); _pingsIn = ms;
            }

            /// <summary>Whose connection holds the match up, below the chat lines, again and again while it lasts. A line about somebody who was lost (Tell) uses
            /// the same place and goes first; nothing while the match is paused.</summary>
            void TellLag(bool running)
            {
                string lag = Lag;
                if (lag == null || !running || !_canSay || _telling || _saidPause || Holding) { if (lag == null) _lagSaid = null; return; }
                if (lag == _lagSaid && Now < _lagNext) return;
                string text = GameRules.LagText(lag);
                if (lag != _lagSaid) _log.Write("line in the game: " + text);
                _lagSaid = lag; _lagNext = Now + GameRules.SayAgainMs;
                _p.WriteStr(_y.DropText, text); _p.WriteU32(_y.Say, 1);
            }

            // ------------------------------------------------------------------------------------ statistics
            MatchStats _numbers; long _nextNumbers; bool _noNumbers;

            /// <summary>Only an extra: whatever goes wrong here, the match goes on without statistics.</summary>
            void ReadNumbers(uint world, bool now)
            {
                if (world == 0 || _noNumbers || (!now && Now < _nextNumbers)) return;
                _nextNumbers = Now + 2000;
                try
                {
                    MatchStats s = GameStats.Read(_p, world, _numbers ?? O.StatsBefore);
                    if (s == null) return;
                    if (_over) return;
                    s.MatchId = O.MatchId; s.Attempt = O.Attempt; _numbers = s;
                    lock (_d._lock) if (_d._cur == this) _d._stats = s;
                }
                catch (GameGoneException) { throw; }
                catch (Exception e) { _noNumbers = true; _log.Write("statistics switched off: " + e.Message); }
            }

            volatile bool _over; long _endSince = -1; int[] _kinds;

            /// <summary>Own result is there: from now on the numbers stay as they are. Not when somebody was lost: that match can be continued.</summary>
            void MatchEnd(uint world, int res)
            {
                if (res == 0) _stuck = _stands;             // the clock stood already when he gave up: most likely somebody is being lost right now, nobody knows it yet
                if (_over || res == 0 || !MayEnd()) return;
                int raw = RawResult(world);                 // "over" comes at once, who won only with the next world step
                if (raw == 0) { if (_endSince < 0) _endSince = Now; if (Now - _endSince < 4000) return; }
                End(raw != 1);
            }

            bool _stands; volatile bool _stuck; long _stuckSince = -1; MatchStats _endNumbers; int _endClock;     // the numbers of the moment he gave up

            bool MayEnd()
            {
                if (Holding || _dropAt != 0 || _numbers == null || _kinds == null || (!_p.Exited && GameRules.PlayerRemoved(_kinds, _p.PlayerKinds()))) return false;
                if (!_stuck) return true;
                if (_stuckSince < 0) { _stuckSince = Now; _endNumbers = _numbers; _endClock = _clock; _log.Write("the clock stood still before the end: waiting whether somebody was lost"); }
                return Now - _stuckSince > GameRules.LostKnownMs;       // nobody was
            }

            bool _late, _lateLost;                      // left while it was not known whether somebody was being lost: the end is told when nobody was

            bool LateEnd() { return !Holding && _dropAt == 0 && _numbers != null && _stuckSince >= 0 && Now - _stuckSince > GameRules.LostKnownMs; }

            void End(bool lost)
            {
                _over = true;
                MatchStats f = StatsRules.End(_endNumbers ?? _numbers, _me, lost); int clock = _endNumbers == null ? _clock : _endClock;
                if (clock > f.TimeMs) f.TimeMs = clock;
                lock (_d._lock) if (_d._cur == this) _d._stats = f;
                _log.Write("the match is over at " + f.TimeMs + ": player " + _me + (lost ? " lost" : " won") + ", numbers kept");
                Publish(true);
            }

            // ------------------------------------------------------------------------------------ match
            void Match()
            {
                if (O.LoadFile != null && _p.U32(_y.LoadRes) != 1)
                    throw new GameFailException("Game không nạp được bản lưu " + O.LoadFile + " (trận vừa mở là trận mới). Hãy đóng game và chọn bản lưu khác.");
                Reveal("the match is there");
                int[] kindsAtStart = _kinds = _p.PlayerKinds();
                _log.Write("match runs: humans " + Humans(kindsAtStart) + ", world player " + _p.I16(_p.WorldPtr + GameRules.WorldMe) + ", session number " + _p.U32(_p.CommPtr + GameRules.CommMe));
                long clockSince = Now, callsSince = Now, lastLook = Now; int lastClock = -1; uint lastCalls = 0; bool finished = false, stallLogged = false, forgive = false; string lastScr = null; long nextHold = 0;
                bool held = false, wasOut = false, ran = false; int result = 0;
                while (true)
                {
                    ReadRecords();
                    uint world = _p.WorldPtr, comm = _p.CommPtr;
                    string scr = _p.ScreenName();
                    int mode = world == 0 ? 0 : (int)_p.U32(_p.U32(GameRules.Game) + GameRules.GameMode), cs = comm == 0 ? 0 : (int)_p.U32(comm + GameRules.CommState);
                    if (scr != lastScr) { _log.Write("match: screen [" + scr + "] clock " + _clock + " mode " + mode + " state " + cs); lastScr = scr; }
                    if (GameRules.InMatch(mode, cs)) ran = true;
                    bool left = ran && GameRules.HasLeft(scr, mode, cs);
                    // after a drop the match is to be continued from the save: whoever resigns now must not get to see the map.
                    // The score screen comes first, the open map only after it.
                    // While the match is paused or waits for the lost one, that screen does not come: the result of our own player tells it at once.
                    int res = OwnResult(world);
                    if (!finished) ReadNumbers(world, res != result);
                    if (res != result) { result = res; _log.Write("own result is now " + res + " (1 won, 2 lost or resigned, 5 the game says it is over) at clock " + _clock); }
                    if (!finished) MatchEnd(world, res);
                    if (_late && !_over && LateEnd()) End(_lateLost);
                    if (!Holding) held = false;
                    else if (!held) { held = true; wasOut = finished || result != 0; }       // out before the drop: has seen the map already, may go on watching
                    if (held && !wasOut && (finished || result != 0 || left))
                    { _log.Write("out of the match after a drop: closing the game before it shows the map"); throw new StopException(); }
                    if (!finished && left)
                    {
                        if (!_over && MayEnd()) End(RawResult(world) != 1);          // left through the menu
                        else if (!_over && _stuck) { _late = true; _lateLost = RawResult(world) != 1; }
                        finished = true; Set(GamePhase.Finished, "Trận đã kết thúc");
                    }
                    if (!finished && world != 0)
                    {
                        _clock = (int)_p.U32(world + GameRules.WorldClock);
                        int me = _p.I16(world + GameRules.WorldMe);
                        if (me > 0) _me = me;
                        int state = comm == 0 ? 0 : (int)_p.U32(comm + GameRules.CommState);
                        if (_clock != lastClock) { lastClock = _clock; clockSince = Now; stallLogged = false; }
                        _stands = state == GameRules.StateRunning && Now - clockSince > 1500;
                        bool stalled = state == GameRules.StateRunning && Now - clockSince > GameRules.StallMs;
                        if (stalled && !stallLogged)
                        {
                            uint calls = _p.U32(_y.Calls);
                            _log.Write("clock stands still at " + _clock + " while the state says running; update calls " + calls + " (before " + lastCalls + "), screen [" + scr + "]");
                            stallLogged = true;
                        }
                        uint callsNow = _p.U32(_y.Calls);
                        if (callsNow != lastCalls || Now - lastLook > 1000) callsSince = Now;       // after a long step of our own (a save) the count starts anew
                        lastCalls = callsNow; lastLook = Now;
                        bool hangs = state == GameRules.StateRunning && Now - callsSince > GameRules.HangMs;
                        if (hangs != _hangs) { _hangs = hangs; _log.Write(hangs ? "the game takes no step: update calls stay at " + callsNow + ", clock " + _clock : "the game takes steps again"); }
                        if (ForgetReq)                                  // the others play on: only the next lost player counts
                        {
                            ForgetReq = false;
                            if (_dropAt == 0) forgive = true;           // the game still waits for the lost one and removes him later
                            _dropAt = 0; kindsAtStart = _kinds = _p.PlayerKinds();
                        }
                        if (forgive && GameRules.PlayerRemoved(kindsAtStart, _p.PlayerKinds())) { forgive = false; kindsAtStart = _kinds = _p.PlayerKinds(); }
                        if (_dropAt == 0 && GameRules.PlayerRemoved(kindsAtStart, _p.PlayerKinds()))
                        {
                            _dropAt = Math.Max(1, _clock);
                            _log.Write("the game removed a player at clock " + _clock + ": kinds now " + string.Join(",", Array.ConvertAll(_p.PlayerKinds(), delegate(int k) { return k.ToString(); })));
                        }
                        if (state == GameRules.StatePaused)
                            Set(GamePhase.Paused, _p.U32(_y.AutoPause) == 2 ? "Trận đã nạp xong và đang tạm dừng – bấm F3 trong game để chơi tiếp" : "Đang tạm dừng");
                        else if (state == GameRules.StateRunning || _phase == GamePhase.Loading || _phase == GamePhase.InLobby)
                            Set(GamePhase.Playing, stalled ? "Game đang chờ người bị mất kết nối, khoảng 1 phút là chạy tiếp" : "Đang chơi");
                        if (SaveReq) { SaveReq = false; SaveNowNow(); }
                        int pr = PauseReq;
                        if (pr != 0) { PauseReq = 0; Pause(pr == 1); }
                        if (AloneReq)
                        {
                            AloneReq = false;
                            if (Array.IndexOf(_p.PlayerKinds(), GameRules.KindComputer) < 0) { _log.Write("nobody else is left in the match: closing the game"); throw new StopException(); }
                        }
                        if (TellReq != 0) Tell(TellReq == 1);
                        if (state != GameRules.StatePaused) _pausedSince = -1; else if (_pausedSince < 0) _pausedSince = Now;
                        // the game takes such a line away after some seconds: again and again as long as the match stands
                        if (_telling && _pausedSince >= 0 && Now - _pausedSince > 700)
                        {
                            if (!_wasPaused) { _wasPaused = true; _saidPause = false; _sayNext = 0; }
                            if (Now >= _sayNext) { _sayNext = Now + GameRules.SayAgainMs; _p.WriteU32(_y.Say, 1); }
                        }
                        else if (_telling && _pausedSince < 0 && _wasPaused) _telling = false;                 // somebody pressed F3: they know
                        else if (_telling && _pausedSince < 0 && Now - clockSince > 1000 && Now >= _sayNext)
                        { _sayNext = Now + GameRules.SayAgainMs; _p.WriteU32(_y.Say, _saidPause ? 1u : 2u); _saidPause = true; }
                        else if (_saidPause && _pausedSince < 0 && Now - clockSince < 300) { _saidPause = false; _p.WriteU32(_y.Say, 3); }      // runs again
                        TellLag(state == GameRules.StateRunning);
                        if (Pings != null && Pings != _pingsIn) WritePings(Pings);
                        if (HoldReq && state == GameRules.StatePaused) { HoldReq = false; _log.Write("hold: the match is paused at " + _clock); }
                        // F3 pressed while the game waits for the lost player would be one press too many later: only when the clock runs
                        else if (HoldReq && state == GameRules.StateRunning && Now >= nextHold && Now - clockSince < 300)
                        { nextHold = Now + GameRules.HoldRepeatMs; _p.Key(GameNative.VK_F3); _log.Write("hold: F3 at " + _clock); }
                    }
                    else { SaveReq = false; PauseReq = 0; _hangs = false; }
                    if (FrontReq) Front(); else FollowFront();
                    if (!GameNative.IsIconic(_p.Window)) Borderless();
                    Publish(false);
                    Sleep(250);
                }
            }

            /// <summary>0 = still playing, 1 = won, 2 = lost or resigned, 5 = over for this PC. The last one comes at once, also while the match
            /// is paused or waits for a lost player; the result in the world only with the next world step.</summary>
            int OwnResult(uint world)
            {
                if (world == 0 || _me <= 0) return 0;
                return _p.U32(_p.U32(GameRules.Game) + GameRules.GameMode) == GameRules.ModeOver ? 5 : RawResult(world);
            }

            int RawResult(uint world)
            {
                if (world == 0 || _me <= 0) return 0;
                uint list = _p.U32(world + GameRules.WorldPlayers), pl = list == 0 ? 0 : _p.U32(list + (uint)(4 * _me));
                byte[] b = pl == 0 ? null : _p.TryRead(pl + GameRules.PlayerResult, 1);
                return b == null || b[0] > 2 ? 0 : b[0];
            }

            void ReadRecords()
            {
                int n = (int)Math.Min(_p.U32(_y.RecCount), (uint)_y.MaxRecs);
                if (n <= _recSeen) return;
                byte[] b = _p.TryRead(_y.Recs + (uint)(_recSeen * GameLayout.RecSize), (n - _recSeen) * GameLayout.RecSize);
                if (b == null) return;
                for (int i = 0; i < n - _recSeen; i++)
                {
                    SaveRecord r = SaveRecord.Parse(b, i * GameLayout.RecSize);
                    string file = O.SavePrefix + (r.Kind == 0 ? r.Slot : 'x') + ".gmx";
                    _log.Write("save " + file + " kind " + r.Kind + " clock " + r.WorldTimeMs + " result " + r.Result + " took " + r.DurationMs + " ms turn " + r.Turn + " sync " + r.Sync);
                    if (r.Result == 0) continue;
                    _saves.Add(new SaveStamp { File = file, WorldTimeMs = r.WorldTimeMs, Sync = r.Sync, AtDrop = r.Kind != 0 });
                    if (_saves.Count > 40) _saves.RemoveAt(0);
                }
                _recSeen = n;
            }

            /// <summary>Save to the extra slot: at the next world step when there is one soon, else from a thread of our own (world stands still).</summary>
            void SaveNowNow()
            {
                uint before = _p.U32(_y.RecCount);
                _p.WriteU32(_y.SaveNow, 1);
                long t0 = Now;
                while (Now - t0 < GameRules.SaveNowStepWaitMs && _p.U32(_y.SaveNow) != 0) Sleep(50);
                if (_p.U32(_y.SaveNow) != 0)
                {
                    if (!GameRules.SaveNowRemote)
                    { _p.WriteU32(_y.SaveNow, 0); _log.Write("SaveNow: no world step and the own thread is switched off"); _step = "Chưa lưu ngay được, sẽ dùng bản tự lưu gần nhất"; return; }
                    _log.Write("SaveNow: no world step for " + GameRules.SaveNowStepWaitMs + " ms, saving from our own thread");
                    _p.WriteU32(_y.RemoteRes, 0);
                    int? code = _p.RunThread(_remote, 0, GameRules.SaveNowRemoteLimitMs);
                    uint res = _p.U32(_y.RemoteRes);
                    if (!code.HasValue) _p.WriteU32(_y.Busy, 0);                 // never keep the game thread waiting
                    _p.WriteU32(_y.SaveNow, 0);
                    _log.Write("SaveNow: own thread " + (code.HasValue ? "ended" : "did NOT end in time") + ", result " + res + " (1 saved, 2 already done, 3 game thread busy)");
                }
                t0 = Now;
                while (Now - t0 < 3000 && _p.U32(_y.RecCount) == before) Sleep(50);
                int had = _saves.Count;
                ReadRecords();
                if (_saves.Count == had && _p.U32(_y.RecCount) == before) _step = "Chưa lưu ngay được, sẽ dùng bản tự lưu gần nhất";
            }

            void Pause(bool want)
            {
                for (int i = 0; i < 3; i++)
                {
                    int state = (int)_p.U32(_p.CommPtr + GameRules.CommState);
                    if (want ? state != GameRules.StateRunning : state != GameRules.StatePaused) return;       // already as wanted (or not in a match)
                    _p.Key(GameNative.VK_F3);
                    _log.Write("pause: F3 for " + (want ? "pause" : "resume") + ", try " + (i + 1));
                    Sleep(700);
                }
            }
        }
    }
}
