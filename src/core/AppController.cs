// AppController.cs : the brain of the client. One queue, one thread: everything that happens (clicks of the window,
// events of the services, the timer) is handled here in order, and after each step a new immutable AppState is published.
// The window only renders AppState and calls IApp; no call of IApp waits for anything.
// The part of a room member is in AppController.Match.cs, the decisions of the room host in HostBrain.cs,
// the rules about lost players and player numbers in MatchRules.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace HLTPlay
{
    public sealed partial class AppController : IApp, IAppVlan, IAppUpdate, IAppTray, IAppLanguage, IAppLook, IDisposable
    {
        // ------------------------------------------------------------------ services
        readonly IRoomService _rooms;
        readonly INetAdapters _net;
        readonly IGameDriver _driver;
        readonly ISaveStore _store;
        readonly ISetupService _setupSvc;
        readonly ISettingsStore _settingsStore;
        readonly IVirtualLan _vlanSvc;
        readonly AppOptions _opt;
        readonly IAppClock _clock;
        readonly AppLog _log;

        // ------------------------------------------------------------------ queue
        readonly Queue<Action> _queue = new Queue<Action>();
        readonly Queue<Action> _lane = new Queue<Action>();         // calls into the game driver, so a slow driver never holds up the brain
        readonly AutoResetEvent _wake = new AutoResetEvent(false);
        readonly AutoResetEvent _laneWake = new AutoResetEvent(false);
        Thread _thread, _laneThread;
        volatile bool _stop;
        bool _dirty = true, _disposed;
        volatile AppState _state = new AppState();

        // ------------------------------------------------------------------ what the client knows
        Settings _set = new Settings();
        string _myId;
        Page _page = Page.Setup;
        SetupReport _setup;
        bool _setupBusy, _checkAgain;
        List<string> _folders;
        List<AdapterInfo> _adapters = new List<AdapterInfo>();
        string _adapterId, _myIp, _startedIp, _netsSig;
        bool _vlanChosen, _vlanTell;          // _vlanTell: the player changed the group and waits for the end of it
        VlanState _vlan;
        string _groupCode;
        DateTime _vlanConnectAt = DateTime.MinValue;
        List<RoomInfo> _roomList = new List<RoomInfo>();
        DateTime _roomsBusyUntil = DateTime.MinValue;
        string _busy;
        DateTime _busySince;
        int _joinPort;
        RoomState _room;
        bool _isHost;
        GameStatus _game = new GameStatus();
        List<SaveInfo> _saves = new List<SaveInfo>();
        DateTime _savesAt = DateTime.MinValue;
        bool _savesDue;
        SaveInfo _resume, _pendingResume;
        MatchRecord _record;
        HostBrain _brain;

        public AppController(IRoomService rooms, INetAdapters adapters, IGameDriver driver, ISaveStore saves, ISetupService setup, ISettingsStore settings, AppOptions options)
            : this(rooms, adapters, driver, saves, setup, settings, options, null) { }

        public AppController(IRoomService rooms, INetAdapters adapters, IGameDriver driver, ISaveStore saves, ISetupService setup, ISettingsStore settings, AppOptions options, IVirtualLan vlan)
        {
            _rooms = rooms; _net = adapters; _driver = driver; _store = saves; _setupSvc = setup; _settingsStore = settings; _vlanSvc = vlan;
            _opt = options ?? new AppOptions();
            _clock = _opt.Clock ?? new SystemAppClock();
            _log = new AppLog(_opt.LogFile);

            _rooms.RoomChanged += delegate { Post(OnRoom); };
            _rooms.RoomsChanged += delegate { Post(OnRoomList); };
            _rooms.Closed += delegate(string reason) { Post(delegate { OnClosed(reason); }); };
            _rooms.Message += delegate(RoomMessage m) { Post(delegate { OnMessage(m); }); };
            _rooms.FileReceived += delegate(FileMessage f) { Post(delegate { OnFile(f); }); };
            _net.Changed += delegate { Post(OnAdapters); };
            UsePeople();
            _driver.Changed += delegate { Post(OnGame); };
            if (_vlanSvc != null) _vlanSvc.Changed += delegate { Post(OnVlan); };

            Post(Init);
            if (!_opt.ManualPump)
            {
                _thread = new Thread(Loop) { IsBackground = true, Name = "core" };
                _thread.Start();
                _laneThread = new Thread(LaneLoop) { IsBackground = true, Name = "core-game" };
                _laneThread.Start();
            }
        }

        public AppLog Log { get { return _log; } }

        // ================================================================== queue and thread
        void Post(Action a)
        {
            if (_stop) return;
            lock (_queue) _queue.Enqueue(a);
            _wake.Set();
        }

        void Run(Action a)
        {
            try { a(); }
            catch (Exception e)
            {
                _log.Write("ERROR " + e);
                Tell("Chương trình gặp lỗi bên trong (" + e.Message + "). Nếu việc vừa làm không có tác dụng, hãy thử lại; vẫn lỗi thì gửi file nhật ký cho người cài.", CheckLevel.Bad);
            }
            _dirty = true;
        }

        int Drain()
        {
            int n = 0;
            while (true)
            {
                Action a;
                lock (_queue) { if (_queue.Count == 0) break; a = _queue.Dequeue(); }
                Run(a);
                n++;
            }
            return n;
        }

        /// <summary>Tests (ManualPump): handle everything that is queued. Returns how many things were done.</summary>
        public int Pump()
        {
            int n = Drain();
            Publish();
            return n;
        }

        /// <summary>Tests (ManualPump): what the timer does about four times a second.</summary>
        public void Tick()
        {
            Run(TimerStep);
            Drain();
            Publish();
        }

        void Loop()
        {
            DateTime last = _clock.UtcNow;
            while (!_stop)
            {
                _wake.WaitOne(100);
                Drain();
                DateTime now = _clock.UtcNow;
                if ((now - last).TotalMilliseconds >= 250) { last = now; Run(TimerStep); Drain(); }
                Publish();
            }
        }

        void LaneLoop()
        {
            while (!_stop)
            {
                _laneWake.WaitOne(500);
                while (true)
                {
                    Action a;
                    lock (_lane) { if (_lane.Count == 0) break; a = _lane.Dequeue(); }
                    a();
                }
            }
        }

        /// <summary>A call into the game driver. Never blocks the brain; an error becomes a notice.</summary>
        void Drv(string what, Action call)
        {
            _log.Write("game: " + what);
            Action safe = delegate
            {
                try { call(); }
                catch (Exception e)
                {
                    _log.Write("game: " + what + " FAILED " + e);
                    Post(delegate { Tell("Không điều khiển được game (" + e.Message + "). Thử lại; nếu vẫn lỗi hãy đóng game rồi vào trận lại.", CheckLevel.Bad); });
                }
            };
            if (_opt.ManualPump) { safe(); return; }
            lock (_lane) _lane.Enqueue(safe);
            _laneWake.Set();
        }

        /// <summary>Slow work (machine check, admin questions) outside the brain; done() runs in the brain again.</summary>
        void Background(string what, Action work, Action done)
        {
            Action safe = delegate
            {
                try { work(); }
                catch (Exception e) { _log.Write(what + " FAILED " + e); }
            };
            if (_opt.ManualPump) { safe(); done(); return; }
            ThreadPool.QueueUserWorkItem(delegate { safe(); Post(done); });
        }

        void Tell(string text, CheckLevel level)
        {
            if (string.IsNullOrEmpty(text)) return;
            _log.Write("notice " + level + ": " + text);
            Action<string, CheckLevel> n = Notice;
            if (n != null) { try { n(text, level); } catch (Exception e) { _log.Write("notice handler: " + e.Message); } }
        }

        // ================================================================== IApp: state
        public AppState State { get { return _state; } }
        public event Action Changed;
        public event Action<string, CheckLevel> Notice;

        void Publish()
        {
            if (!_dirty) return;
            _dirty = false;
            AppState s = new AppState();
            s.Page = _page;
            s.Settings = CoreUtil.Copy(_set);
            s.SaveDir = _set.SaveDir ?? _suggestSave;
            s.Setup = _setup == null ? null : WithLanItem(_setup);
            s.SetupBusy = _setupBusy;
            if (_folders != null) s.GameFolders = new List<string>(_folders);
            s.Adapters = CoreUtil.Copy(_adapters);
            s.AdapterId = _adapterId; s.AllNets = AllNets;
            s.MyIp = _myIp;
            s.Vlan = _vlan;
            s.Update = _update;
            s.Rooms = CoreUtil.Copy(_roomList);
            s.RoomsBusy = _clock.UtcNow < _roomsBusyUntil;
            s.Busy = _busy;
            s.Resume = _resume == null ? null : CoreUtil.Copy(_resume);
            s.Saves = CoreUtil.Copy(_saves);
            s.Room = _room == null ? null : CoreUtil.Copy(_room);
            s.MyId = _myId;
            if (_room != null) s.RoomAddress = _rooms.RoomAddress;
            s.IsHost = _isHost && _room != null; s.People = _people; s.Quiet = _quiet; s.InviteAsk = _inviteAsk; s.PathMissing = _pathMissing; s.PathOld = _pathOld; s.PathBusy = _pathBusy;
            s.Game = CoreUtil.Copy(_game);
            if (_room != null)
            {
                StartCheck c = MatchRules.Evaluate(_room, _myId);
                s.CanStart = c.Can && _isHost;
                s.StartHint = c.Hint;
                if (_netLog != null) s.NetLog = _netLog.All; s.LinkWarn = _linkSaid; s.DetourAsk = _ask; s.Ip6Ask = _ip6Ask; s.Ip6Note = _ip6Note; s.Ip6Fixed = _ip6Fixed; s.HelpAsk = HelpNow();
                if (_room.Phase == RoomPhase.Interrupted || (_room.Phase == RoomPhase.Waiting && _room.Plan != null))
                {
                    MatchRules.ResumeChoice ch = MatchRules.ChooseResume(_room, _myId, _saves, _record);
                    s.ResumeSave = ch.Save == null ? null : CoreUtil.Copy(ch.Save);
                    s.CanResume = _isHost && ch.Save != null && _room.Phase == RoomPhase.Interrupted;
                }
            }
            PublishStats(s);
            _state = s;
            Action h = Changed;
            if (h != null) { try { h(); } catch (Exception e) { _log.Write("state handler: " + e.Message); } }
        }

        // ================================================================== start and end
        void Init()
        {
            try { _set = _settingsStore.Load() ?? new Settings(); }
            catch (Exception e) { _log.Write("settings: " + e.Message); _set = new Settings(); }
            if (string.IsNullOrEmpty(_set.ClientId) || _set.ClientId.Length < 8) { _set.ClientId = CoreUtil.NewHex(32); SaveSettings(); }
            _myId = _set.ClientId;
            StartHistory();
            _log.Write("start: client " + _myId.Substring(0, 8) + " nickname=" + _set.Nickname + " gameDir=" + _set.GameDir + " tag=" + _opt.SaveTag);
            _page = string.IsNullOrEmpty(_set.Nickname) || string.IsNullOrEmpty(_set.GameDir) || string.IsNullOrEmpty(_set.SaveDir) ? Page.Setup : Page.Home;
            if (string.IsNullOrEmpty(_set.SaveDir)) _suggestSave = SaveFolder.Suggest(_set.GameDir);
            else { try { _store.SetSaveDir(_set.SaveDir); } catch (Exception e) { _log.Write("saves: " + e.Message); } }
            if (!string.IsNullOrEmpty(_set.GameDir)) { try { _store.SetGameDir(_set.GameDir); } catch (Exception e) { _log.Write("saves: " + e.Message); } }
            RefreshSaves();
            try { _game = _driver.Status ?? new GameStatus(); } catch { }
            _stats = LoadStats(null);

            // virtual LAN that comes with the client
            if (_vlanSvc != null)
            {
                _groupCode = _vlanSvc.NormalizeCode(_set.GroupCode);
                if (_groupCode == null)
                {
                    try
                    {
                        string file = Path.Combine(_opt.ExeDir ?? AppDomain.CurrentDomain.BaseDirectory, "nhom.txt");
                        if (File.Exists(file))
                        {
                            string[] lines = File.ReadAllLines(file);
                            if (lines.Length > 0) _groupCode = _vlanSvc.NormalizeCode(lines[0]);
                            _log.Write("vlan: nhom.txt " + (_groupCode == null ? "has no valid code" : "gives the group code"));
                            if (_groupCode != null) { _set.GroupCode = _groupCode; SaveSettings(); }
                        }
                    }
                    catch (Exception e) { _log.Write("vlan: nhom.txt " + e.Message); }
                }
                _vlan = _vlanSvc.State;
                if (_groupCode != null && _vlan.Phase != VlanPhase.NotInstalled) VlanConnect("program start");
                else _vlanSvc.Refresh();
            }
            OnAdapters();
            StartCheckSetup();
        }

        void SaveSettings()
        {
            try { _settingsStore.Save(CoreUtil.Copy(_set)); }
            catch (Exception e) { _log.Write("settings not saved: " + e.Message); }
        }

        /// <summary>Program end. Leaves the room; a match that still runs is left alone (and then the virtual LAN stays connected).</summary>
        public void Dispose()
        {
            if (_siteTimer != null) _siteTimer.Dispose();
            if (_peerNames != null) _peerNames.Save(_clock.UtcNow, true);
            if (_disposed) return;
            _disposed = true;
            ManualResetEvent done = new ManualResetEvent(false);
            Action end = delegate { try { Shutdown(); } catch (Exception e) { _log.Write("end: " + e); } done.Set(); };
            if (_opt.ManualPump) { Drain(); end(); _stop = true; return; }
            Post(end);
            if (!done.WaitOne(8000)) _log.Write("end: took longer than 8 s");
            _stop = true;
            _wake.Set(); _laneWake.Set();
        }

        /// <summary>Tests: the client dies without saying goodbye.</summary>
        public void Kill() { _disposed = true; _stop = true; _wake.Set(); _laneWake.Set(); }

        void Shutdown()
        {
            bool running = CoreUtil.IsInMatch(_game.Phase) || _game.Phase == GamePhase.Loading;
            _log.Write("end: room=" + (_room != null) + " game=" + _game.Phase);
            if (_room != null) { try { _rooms.LeaveRoom(); } catch (Exception e) { _log.Write("end: leave " + e.Message); } }
            if (running)
            {
                // The player closed the client in the middle of a match: the match goes on. The driver is not disposed
                // (that could end the game) and the virtual LAN stays up, otherwise the match would be cut.
                _log.Write("end: a match is still running, game and virtual LAN are left as they are");
                return;
            }
            try { if (CoreUtil.IsGameAlive(_game.Phase) || _game.Phase == GamePhase.Finished || _game.Phase == GamePhase.Failed) _driver.Close(); } catch (Exception e) { _log.Write("end: close game " + e.Message); }
            try { _driver.Dispose(); } catch (Exception e) { _log.Write("end: driver " + e.Message); }
            EndLinks();
            if (_vlanSvc != null)
            {
                Thread t = new Thread(delegate() { try { _vlanSvc.Disconnect(); } catch (Exception e) { _log.Write("end: vlan " + e.Message); } }) { IsBackground = true };
                t.Start();
                if (!t.Join(4000)) _log.Write("end: leaving the virtual LAN took longer than 4 s");
                else _log.Write("end: left the virtual LAN group");
            }
        }

        // ================================================================== timer
        void TimerStep()
        {
            DateTime now = _clock.UtcNow;
            if (_busy != null && _room == null && (now - _busySince).TotalMilliseconds >= MatchRules.JoinRoomLimitMs)
            {
                _log.Write("room: no answer after " + MatchRules.JoinRoomLimitMs + " ms: " + _busy);
                _busy = null;
                try { _rooms.LeaveRoom(); } catch { }
                OnAdapters();                           // back from the network of that room
                Tell("Không vào được phòng sau " + (MatchRules.JoinRoomLimitMs / 1000) + " giây. Kiểm tra hai máy có chung mạng LAN (ảo) không, rồi thử lại.", CheckLevel.Bad);
            }
            TidyStep(now);
            if (_savesDue && (now - _savesAt).TotalMilliseconds >= 3000) RefreshSaves();
            EndStep(now);
            if (_room != null) { MemberStep(); HostStep(); PushStatus(false); }
            LinkStep(now); LagStep(now); CutStep(now); PeopleStep(now);
            if (_state.RoomsBusy && now >= _roomsBusyUntil) _dirty = true;
            UpdateStep(now);
        }

        // ================================================================== setup page
        bool GameUsable { get { return _setup != null && _setup.Game != null && _setup.Game.Problem == null && _setup.Game.Variants.Count > 0; } }
        bool GameBusy { get { return CoreUtil.IsGameAlive(_game.Phase); } }

        void StartCheckSetup()
        {
            if (_setupBusy) { _checkAgain = true; return; }
            _setupBusy = true;
            string dir = _set.GameDir;
            string saveDir = _set.SaveDir;
            bool wantFolders = _folders == null;
            List<string> folders = null; string picked = null; SetupReport rep = null; List<GameInstall> xarena = null;
            Background("setup check", delegate
            {
                if (wantFolders) { folders = _setupSvc.FindGameFolders() ?? new List<string>(); xarena = XArenaFolders(folders); }
                if (string.IsNullOrEmpty(dir) && folders != null)
                    for (int i = 0; i < folders.Count && picked == null; i++)
                    {
                        GameInstall g = _setupSvc.Inspect(folders[i]);
                        if (g != null && g.Problem == null && g.Variants.Count > 0) picked = folders[i];
                    }
                string use = string.IsNullOrEmpty(dir) ? picked : dir;
                if (!string.IsNullOrEmpty(use)) rep = _setupSvc.Check(use, saveDir);
            }, delegate
            {
                _setupBusy = false;
                if (folders != null) { _folders = folders; _xarena = xarena; }
                if (picked != null && string.IsNullOrEmpty(_set.GameDir))
                {
                    _set.GameDir = picked; SaveSettings();
                    if (string.IsNullOrEmpty(_set.SaveDir)) _suggestSave = SaveFolder.Suggest(picked);
                    try { _store.SetGameDir(picked); } catch { }
                    _log.Write("setup: game folder found by itself: " + picked);
                    RefreshSaves();
                }
                if (rep == null)
                {
                    rep = new SetupReport();
                    rep.Items.Add(new CheckItem { Key = "game", Level = CheckLevel.Bad, Title = "Chưa có thư mục game", Detail = string.IsNullOrEmpty(_set.GameDir) ? "Hãy chọn thư mục đang cài Đế Chế (nơi có file Empiresx.exe)." : "Không kiểm tra được thư mục game. Hãy chọn lại thư mục.", Fixable = false });
                    rep.CanPlay = false;
                }
                _setup = rep;
                _log.Write("setup: canPlay=" + rep.CanPlay + " game=" + (rep.Game == null ? "none" : rep.Game.Kind + " " + rep.Game.Variants.Count + " variant(s) " + rep.Game.Problem));
                for (int i = 0; i < rep.Items.Count; i++)
                    if (rep.Items[i].Level != CheckLevel.Ok) _log.Write("setup: " + rep.Items[i].Key + " " + rep.Items[i].Level + ": " + rep.Items[i].Detail);
                if (_page == Page.Home && !GameUsable && _room == null) { _page = Page.Setup; Tell("Thư mục game không dùng được nữa. Hãy xem lại phần Cài đặt.", CheckLevel.Warn); }
                if (_room != null) PushStatus(true);
                if (_checkAgain) { _checkAgain = false; StartCheckSetup(); }
            });
        }

        SetupReport WithLanItem(SetupReport rep)
        {
            SetupReport r = CoreUtil.Copy(rep);
            CheckItem lan = new CheckItem { Key = "lan", Fixable = false };
            AdapterInfo virt = null;
            for (int i = 0; i < _adapters.Count; i++) if (_adapters[i].IsVirtualLan) { virt = _adapters[i]; break; }
            if (_vlan != null && _vlan.Phase == VlanPhase.Ready)
            { lan.Level = CheckLevel.Ok; lan.Title = "Mạng LAN ảo của nhóm đã sẵn sàng"; lan.Detail = "Địa chỉ của bạn trong nhóm: " + _vlan.Ip + "."; }
            else if (virt != null)
            { lan.Level = CheckLevel.Ok; lan.Title = "Đã có mạng LAN ảo"; lan.Detail = virt.Name + " (" + virt.Ip + ")."; }
            else
            {
                lan.Level = CheckLevel.Warn; lan.Title = "Chưa có mạng LAN ảo";
                if (_vlan == null) lan.Detail = "Chơi chung mạng nhà thì không cần. Chơi qua Internet thì cả nhóm cài Radmin VPN hoặc ZeroTier và vào chung một mạng.";
                else if (_vlan.Phase == VlanPhase.NotInstalled) lan.Detail = "Chơi chung mạng nhà thì không cần. Chơi qua Internet thì bấm “Cài mạng LAN ảo” ở trang chính.";
                else if (_vlan.Phase == VlanPhase.NoGroup) lan.Detail = "Nhập mã nhóm bạn bè gửi cho bạn, hoặc tạo nhóm mới rồi gửi mã cho họ.";
                else if (!string.IsNullOrEmpty(_vlan.Error)) lan.Detail = _vlan.Error;
                else lan.Detail = "Mạng LAN ảo đang kết nối, chờ một chút.";
            }
            bool put = false;
            for (int i = 0; i < r.Items.Count; i++) if (r.Items[i].Key == "lan") { r.Items[i] = lan; put = true; }
            if (!put) r.Items.Add(lan);
            return r;
        }

        public void SetNickname(string name)
        {
            Post(delegate
            {
                string n = (name ?? "").Trim();
                if (n.Length > 20) n = n.Substring(0, 20);
                if (n.Length == 0) { Tell("Hãy nhập tên để bạn bè nhận ra bạn.", CheckLevel.Warn); return; }
                _set.Nickname = n; SaveSettings();
                if (_room != null) _rooms.UpdateMe(delegate(Member m) { m.Nickname = n; });
            });
        }

        public void SetGameDir(string dir)
        {
            Post(delegate
            {
                if (GameBusy || (_room != null && _room.Phase != RoomPhase.Waiting))
                { Tell("Đang có trận nên chưa đổi thư mục game được. Xong trận rồi đổi.", CheckLevel.Warn); return; }
                string d = (dir ?? "").Trim().Trim('"');
                if (d.Length == 0) { Tell("Hãy chọn thư mục đang cài Đế Chế.", CheckLevel.Warn); return; }
                _set.GameDir = d; SaveSettings();
                if (string.IsNullOrEmpty(_set.SaveDir)) _suggestSave = SaveFolder.Suggest(d);
                _log.Write("setup: game folder set to " + d);
                try { _store.SetGameDir(d); } catch (Exception e) { _log.Write("saves: " + e.Message); }
                RefreshSaves();
                StartCheckSetup();
            });
        }

        string _suggestSave;                            // shown until the player has chosen

        public void SetSaveDir(string dir)
        {
            Post(delegate { UseSaveDir(dir); });
        }

        bool UseSaveDir(string dir)
        {
            if (GameBusy || (_room != null && _room.Phase != RoomPhase.Waiting))
            { Tell("Đang có trận nên chưa đổi thư mục lưu được. Xong trận rồi đổi.", CheckLevel.Warn); return false; }
            string d = SaveFolder.Normalize(dir), bad = SaveFolder.Problem(d);
            if (bad != null) { Tell(bad, CheckLevel.Warn); _log.Write("saves: folder refused: " + dir + " : " + bad); return false; }
            string old = SaveFolder.Of(_set.GameDir, _set.SaveDir);
            _set.SaveDir = d; SaveSettings();
            List<string> failed = new List<string>(); int n = 0;
            try { n = SaveFolder.MoveOurs(old, d, failed); } catch (Exception e) { failed.Add(e.Message); }
            _log.Write("saves: folder set to " + d + ", " + n + " save(s) taken along from " + old + (failed.Count > 0 ? ", NOT taken: " + string.Join(" ; ", failed.ToArray()) : ""));
            try { _store.SetSaveDir(d); } catch (Exception e) { _log.Write("saves: " + e.Message); }
            RefreshSaves();
            StartCheckSetup();
            return true;
        }

        // ------------------------------------------------------------------ the icon next to the clock
        const int HiddenBeforeTidyMs = 60000;
        DateTime? _hiddenAt; bool _tidied;
        public void SetLanguage(string code) { Post(delegate { _set.Language = code; SaveSettings(); _dirty = true; }); }
        public void SetPlainLook(bool plain) { Post(delegate { _set.PlainLook = plain; SaveSettings(); _dirty = true; }); }
        public void SetCloseQuits(bool quits) { Post(delegate { _set.CloseQuits = quits; SaveSettings(); _dirty = true; }); }
        public void TrayTold() { Post(delegate { _set.TrayTold = true; SaveSettings(); }); }
        public void WindowHidden(bool hidden) { Post(delegate { _hiddenAt = hidden ? (DateTime?)_clock.UtcNow : null; }); }

        /// <summary>Groups that were only silenced are really left while nobody looks and nobody plays: ZeroTier stands still meanwhile, up to half a minute.</summary>
        void TidyStep(DateTime now)
        {
            if (_tidied || _hiddenAt == null || (now - _hiddenAt.Value).TotalMilliseconds < HiddenBeforeTidyMs || _room != null || _busy != null || _inviteAsk != null || GameBusy || _vlan == null || _vlan.Phase != VlanPhase.Ready) return;
            _tidied = true; _vlanSvc.Tidy();
        }

        public void SetDisplay(DisplayMode mode) { Post(delegate { _set.Display = mode; SaveSettings(); }); }
        public void RecheckSetup() { Post(delegate { StartCheckSetup(); if (_vlanSvc != null) _vlanSvc.Refresh(); }); }

        public void FixSetup()
        {
            Post(delegate
            {
                if (GameBusy) { Tell("Đang có game chạy nên chưa sửa được. Đóng game rồi bấm lại.", CheckLevel.Warn); return; }
                if (_setupBusy) return;
                if (string.IsNullOrEmpty(_set.GameDir)) { Tell("Hãy chọn thư mục game trước.", CheckLevel.Warn); return; }
                _setupBusy = true;
                string dir = _set.GameDir, reason = null;
                _log.Write("setup: asking for admin rights");
                Background("setup fix", delegate { reason = _setupSvc.FixWithAdmin(dir); }, delegate
                {
                    _setupBusy = false;
                    _log.Write("setup: fix " + (reason == null ? "done" : "failed: " + reason));
                    if (reason == null) Tell("Đã cài xong những thứ còn thiếu.", CheckLevel.Ok);
                    else Tell(reason, CheckLevel.Bad);
                    StartCheckSetup();
                    if (_vlanSvc != null) _vlanSvc.Refresh();
                });
            });
        }

        public void GoHome()
        {
            Post(delegate
            {
                if (_room != null) { _page = Page.Room; return; }
                if (string.IsNullOrEmpty(_set.Nickname)) { Tell("Hãy nhập tên của bạn trước.", CheckLevel.Warn); return; }
                if (_setup == null) { Tell("Đang kiểm tra máy, chờ vài giây rồi bấm lại.", CheckLevel.Warn); return; }
                if (!GameUsable) { Tell("Chưa có thư mục game dùng được. Hãy chọn thư mục đang cài Đế Chế.", CheckLevel.Warn); return; }
                if (string.IsNullOrEmpty(_set.SaveDir) && !UseSaveDir(_suggestSave)) return;
                _page = Page.Home;
                _updateNext = DateTime.MinValue;
            });
        }

        public void OpenSetup()
        {
            Post(delegate
            {
                _page = Page.Setup;
                StartCheckSetup();
            });
        }

        // ================================================================== adapters and the virtual LAN
        public void SetAdapter(string adapterId)
        {
            Post(delegate
            {
                if (_room != null || _busy != null) { Tell("Đang ở trong phòng nên chưa đổi mạng được. Rời phòng rồi chọn lại.", CheckLevel.Warn); return; }
                _set.NetOnly = adapterId != "*"; _set.AdapterId = _set.NetOnly ? adapterId : null; SaveSettings();
                _log.Write("net: the player chose " + (_set.NetOnly ? adapterId : "every network"));
                _roomsBusyUntil = _clock.UtcNow.AddMilliseconds(1500);
                ApplyAdapter();
            });
        }

        void OnAdapters()
        {
            try { _adapters = _net.List() ?? new List<AdapterInfo>(); }
            catch (Exception e) { _log.Write("adapters: " + e.Message); _adapters = new List<AdapterInfo>(); }
            ApplyAdapter();
        }

        AdapterInfo AdapterById(string id)
        {
            if (id == null) return null;
            for (int i = 0; i < _adapters.Count; i++) if (_adapters[i].Id == id) return _adapters[i];
            return null;
        }

        /// <summary>Nobody else is in our room and nothing was started: it may still move to another network.</summary>
        bool AloneInRoom { get { return _room != null && _isHost && _room.Phase == RoomPhase.Waiting && _room.Members.Count == 1 && !GameBusy; } }

        /// <summary>Chooses the adapter and (re)starts the room search on it. A room with others in it is never disturbed.</summary>
        void ApplyAdapter()
        {
            if ((_room != null && !AloneInRoom) || _busy != null) return;
            AdapterInfo pick = null;
            if (_set.NetOnly) pick = AdapterById(_set.AdapterId);
            if (pick == null && _vlan != null && _vlan.Phase == VlanPhase.Ready && _vlan.Ip != null)
            {
                for (int i = 0; i < _adapters.Count; i++) if (_adapters[i].Ip == _vlan.Ip) pick = _adapters[i];
                if (pick != null) _vlanChosen = true;
            }
            if (pick == null && !_vlanChosen) pick = AdapterById(_set.AdapterId);      // the choice of an earlier day
            if (pick == null)
                for (int i = 0; i < _adapters.Count; i++) if (_adapters[i].Recommended) { pick = _adapters[i]; break; }
            if (pick == null && _adapters.Count > 0) pick = _adapters[0];
            UseAdapter(pick);
        }

        /// <summary>One network was chosen and is there; otherwise the rooms of all of them are shown.</summary>
        bool AllNets { get { return !_set.NetOnly || AdapterById(_set.AdapterId) == null; } }

        /// <summary>A room is played on one network. The one of the room we go to becomes ours, until we are out of it again.</summary>
        void UseNetworkOf(string ip)
        {
            AdapterInfo now = AdapterById(_adapterId), a = NetSummaryOf.Of(_adapters, ip, now); if (a == null || a == now) return;
            _log.Write("net: the room is on " + a.Name + " " + a.Ip); UseAdapter(a);
        }

        void UseAdapter(AdapterInfo pick)
        {
            _adapterId = pick == null ? null : pick.Id;
            _myIp = pick == null ? null : pick.Ip;
            if (_myIp != null && _myIp != _startedIp && _myId != null)
            {
                _log.Write("net: looking for rooms on " + pick.Name + " " + _myIp);
                _startedIp = _myIp;
                try { _rooms.Start(_myId, _myIp); }
                catch (Exception e) { _log.Write("net: start " + e.Message); _startedIp = null; Tell("Không dùng được mạng " + pick.Name + " (" + e.Message + "). Hãy chọn mạng khác.", CheckLevel.Bad); }
            }
            IRoomNets nets = _rooms as IRoomNets; if (nets == null || _myIp == null) return;
            List<string> others = new List<string>(); foreach (AdapterInfo a in _adapters) if (a != pick && !string.IsNullOrEmpty(a.Ip) && a.Ip != _myIp) others.Add(a.Ip);
            string sig = _myIp + "|" + AllNets + "|" + string.Join(",", others.ToArray()); if (sig == _netsSig) return;
            _netsSig = sig; _log.Write("net: rooms of " + (AllNets ? "every network, also " : "this network only, not ") + (others.Count == 0 ? "-" : string.Join(" ", others.ToArray())));
            try { nets.SetNets(others, AllNets); } catch (Exception e) { _log.Write("net: nets " + e.Message); }
        }

        void OnVlan()
        {
            VlanState old = _vlan;
            _vlan = _vlanSvc.State;
            if (old == null || old.Phase != _vlan.Phase || old.Ip != _vlan.Ip)
                _log.Write("vlan: " + _vlan.Phase + " ip=" + _vlan.Ip + (_vlan.Error == null ? "" : " error=" + _vlan.Error));
            bool changed = old == null || old.Phase != _vlan.Phase || old.Ip != _vlan.Ip;
            if (_vlanTell && _vlan.Phase == VlanPhase.Ready && _vlan.GroupCode == _groupCode)
            {
                if (_set.NetOnly) { _set.NetOnly = false; _set.AdapterId = null; SaveSettings(); changed = true; }      // a group was joined just now: its rooms have to show up
                _vlanTell = false; Tell("Đã vào nhóm " + _groupCode + ".", CheckLevel.Ok); }
            else if (_vlanTell && _vlan.Phase == VlanPhase.Failed) { _vlanTell = false; Tell("Chưa vào được nhóm. " + _vlan.Error, CheckLevel.Bad); }
            if (_room != null || _busy != null)                         // a room is never disturbed, but one made while the group was connecting moves over as long as nobody is in it
            {
                if (changed && _vlan.Phase == VlanPhase.Ready && AloneInRoom && _busy == null) OnAdapters();
                return;
            }
            if (_groupCode != null && _vlan.Phase == VlanPhase.NoGroup && (_clock.UtcNow - _vlanConnectAt).TotalMilliseconds > 10000) VlanConnect("installed now");
            if (changed) OnAdapters();
        }

        void VlanConnect(string why)
        {
            _vlanConnectAt = _clock.UtcNow; _tidied = false;
            _log.Write("vlan: connect (" + why + ")");
            try { _vlanSvc.Connect(_groupCode); } catch (Exception e) { _log.Write("vlan: connect " + e.Message); }
        }

        bool VlanAllowed()
        {
            if (_vlanSvc == null) { Tell("Bản này không kèm mạng LAN ảo. Hãy dùng Radmin VPN hoặc mạng LAN ảo khác.", CheckLevel.Warn); return false; }
            if (_room != null || _busy != null) { Tell("Đang ở trong phòng nên chưa đổi mạng LAN ảo được. Rời phòng rồi làm lại.", CheckLevel.Warn); return false; }
            return true;
        }

        public void InstallVlan()
        {
            Post(delegate
            {
                if (!VlanAllowed()) return;
                if (GameBusy) { Tell("Đang có game chạy. Đóng game rồi cài.", CheckLevel.Warn); return; }
                if (_setupBusy) return;
                _setupBusy = true;
                string reason = null;
                _log.Write("vlan: asking for admin rights to install");
                Background("vlan install", delegate { reason = _vlanSvc.InstallWithAdmin(); }, delegate
                {
                    _setupBusy = false;
                    _log.Write("vlan: install " + (reason == null ? "done" : "failed: " + reason));
                    if (reason != null) Tell(reason, CheckLevel.Bad);
                    else
                    {
                        Tell("Đã cài mạng LAN ảo.", CheckLevel.Ok);
                        if (_groupCode != null && _room == null) VlanConnect("after install");
                    }
                    _vlanSvc.Refresh();
                });
            });
        }

        public void RemoveVlan()
        {
            Post(delegate
            {
                if (!VlanAllowed()) return;
                if (GameBusy) { Tell("Đang có game chạy. Đóng game rồi gỡ.", CheckLevel.Warn); return; }
                if (_setupBusy) return;
                _setupBusy = true;
                _groupCode = null; _set.GroupCode = null; SaveSettings();
                string reason = null;
                Background("vlan remove", delegate { reason = _vlanSvc.RemoveWithAdmin(); }, delegate
                {
                    _setupBusy = false;
                    _log.Write("vlan: remove " + (reason == null ? "done" : "failed: " + reason));
                    if (reason != null) Tell(reason, CheckLevel.Bad); else Tell("Đã gỡ mạng của nhóm.", CheckLevel.Ok);
                    _vlanSvc.Refresh();
                });
            });
        }

        public void AllowFirewall() { Firewall(false); }
        public void TurnOnFirewall() { Firewall(true); }

        void Firewall(bool on)
        {
            Post(delegate
            {
                if (GameBusy) { Tell("Đang có game chạy. Đóng game rồi bấm lại.", CheckLevel.Warn); return; }
                if (_setupBusy) return;
                if (string.IsNullOrEmpty(_set.GameDir)) { Tell("Hãy chọn thư mục game trước.", CheckLevel.Warn); return; }
                _setupBusy = true;
                string dir = _set.GameDir, reason = null, what = on ? "firewall on" : "firewall allow";
                _log.Write("setup: asking for admin rights, " + what);
                Background(what, delegate { reason = on ? _setupSvc.TurnOnFirewall(dir) : _setupSvc.AllowFirewall(dir); }, delegate
                {
                    _setupBusy = false;
                    _log.Write("setup: " + what + (reason == null ? " done" : " failed: " + reason));
                    if (reason != null) Tell(reason, CheckLevel.Bad);
                    else Tell(on ? "Đã bật tường lửa Windows và cho phép client cùng game." : "Đã cho phép client và game qua tường lửa.", CheckLevel.Ok);
                    StartCheckSetup();
                    if (_vlanSvc != null) _vlanSvc.Refresh();
                });
            });
        }

        public void NewGroup()
        {
            Post(delegate
            {
                if (!VlanAllowed()) return;
                string code = _vlanSvc.NormalizeCode(_vlanSvc.NewGroupCode());
                if (code == null) { Tell("Không tạo được mã nhóm. Thử lại.", CheckLevel.Bad); return; }
                _groupCode = code; _set.GroupCode = code; SaveSettings();
                VlanConnect("new group"); _vlanTell = true;
                Tell("Đã tạo nhóm mới. Gửi mã nhóm cho bạn bè để họ vào chung.", CheckLevel.Ok);
            });
        }

        public void SetGroupCode(string code)
        {
            Post(delegate
            {
                if (!VlanAllowed()) return;
                string c = _vlanSvc.NormalizeCode(code);
                if (c == null) { Tell("Mã nhóm không đúng. Hãy chép lại đúng mã bạn bè gửi (không phân biệt hoa thường, bỏ qua dấu gạch).", CheckLevel.Warn); return; }
                if (c == _groupCode && _vlan != null && _vlan.GroupCode == c && (_vlan.Phase == VlanPhase.Ready || _vlan.Phase == VlanPhase.Connecting))
                { Tell(_vlan.Phase == VlanPhase.Ready ? "Bạn đang ở nhóm " + c + " rồi." : "Đang vào nhóm " + c + ", chờ thêm một lát.", CheckLevel.Ok); return; }
                _groupCode = c; _set.GroupCode = c; SaveSettings();
                VlanConnect("code typed"); _vlanTell = true;
            });
        }

        public void ReconnectVlan()
        {
            Post(delegate
            {
                if (!VlanAllowed()) return;
                if (_groupCode == null) { Tell("Chưa có mã nhóm. Nhập mã bạn bè gửi hoặc tạo nhóm mới.", CheckLevel.Warn); _vlanSvc.Refresh(); return; }
                VlanConnect("asked by the player");
                _vlanSvc.Refresh();
            });
        }

        // ================================================================== home page: rooms
        void OnRoomList()
        {
            try { _roomList = _rooms.Rooms ?? new List<RoomInfo>(); } catch (Exception e) { _log.Write("rooms: " + e.Message); }
        }

        public void RefreshRooms()
        {
            Post(delegate
            {
                _roomsBusyUntil = _clock.UtcNow.AddMilliseconds(1500);
                try { _rooms.RefreshRooms(); } catch (Exception e) { _log.Write("rooms: " + e.Message); }
            });
        }

        bool CanEnterRoom()
        {
            if (_room != null || _busy != null) return false;
            if (string.IsNullOrEmpty(_set.Nickname)) { Tell("Hãy nhập tên của bạn trước.", CheckLevel.Warn); return false; }
            if (!GameUsable) { Tell(_setup == null ? "Đang kiểm tra máy, chờ vài giây rồi bấm lại." : "Chưa có thư mục game dùng được. Mở phần Cài đặt để chọn.", CheckLevel.Warn); return false; }
            if (_myIp == null) { Tell("Máy chưa có mạng nào dùng được. Bật mạng LAN ảo (hoặc cắm mạng) rồi thử lại.", CheckLevel.Bad); return false; }
            return true;
        }

        Member Me()
        {
            Member m = new Member();
            m.Id = _myId; m.Nickname = _set.Nickname; m.Ip = _myIp; m.Online = true; m.PingMs = -1;
            m.Status = BuildStatus();
            return m;
        }

        string DefaultGroup()
        {
            if (!GameUsable) return null;
            List<GameVariant> v = _setup.Game.Variants;
            for (int i = 0; i < v.Count; i++) if (v[i].DataGroup == "n") return "n";
            return v[0].DataGroup;
        }

        public void CreateRoom(string name) { Post(delegate { DoCreateRoom(name, null); }); }

        void DoCreateRoom(string name, SaveInfo resume)
        {
            if (!CanEnterRoom()) return;
            string n = (name ?? "").Trim();
            if (n.Length == 0) n = "Phòng của " + _set.Nickname;
            if (n.Length > 30) n = n.Substring(0, 30);
            string group = DefaultGroup();
            if (resume != null && resume.Match != null && !string.IsNullOrEmpty(resume.Match.DataGroup)) group = resume.Match.DataGroup;
            _pendingResume = resume;
            _busy = "Đang tạo phòng…"; _busySince = _clock.UtcNow; _joinPort = _opt.RoomPort;
            _log.Write("room: create \"" + n + "\" group=" + group + (resume == null ? "" : " to continue match " + resume.MatchId));
            _rooms.CreateRoom(n, group, Me());
        }

        public void JoinRoom(RoomInfo room)
        {
            Post(delegate
            {
                if (room == null || !CanEnterRoom()) return;
                _busy = "Đang vào phòng " + room.Name + "…"; _busySince = _clock.UtcNow; _joinPort = room.Port;
                _log.Write("room: join " + room.Name + " at " + room.HostIp + ":" + room.Port);
                UseNetworkOf(room.HostIp); _rooms.JoinRoom(room.HostIp, room.Port, Me());
            });
        }

        public void JoinByIp(string ip)
        {
            Post(delegate
            {
                string text = (ip ?? "").Trim();
                int port = 0;
                int colon = text.LastIndexOf(':');
                if (colon > 0) { port = CoreUtil.ParseInt(text.Substring(colon + 1), -1); text = text.Substring(0, colon).Trim(); }
                IPAddress a;
                if (port < 0 || port > 65535 || !IPAddress.TryParse(text, out a) || a.AddressFamily != AddressFamily.InterNetwork || text.Split('.').Length != 4)
                { Tell("Địa chỉ không đúng. Hãy gõ địa chỉ chủ phòng gửi cho bạn, ví dụ 26.12.34.56.", CheckLevel.Warn); return; }
                if (!CanEnterRoom()) return;
                _busy = "Đang vào phòng ở " + text + "…"; _busySince = _clock.UtcNow; _joinPort = port;
                _log.Write("room: join by address " + text + ":" + port);
                UseNetworkOf(text); _rooms.JoinRoom(text, port, Me());
            });
        }

        public void OpenRoomForResume()
        {
            Post(delegate
            {
                if (_resume == null) { Tell("Không còn bản lưu nào của trận dở để chơi tiếp.", CheckLevel.Warn); return; }
                SaveInfo s = CoreUtil.Copy(_resume);
                if (s.Match == null) { try { s.Match = _store.ReadMatch(s.MatchId); } catch { } }
                DoCreateRoom(s.Match == null ? null : s.Match.RoomName, s);
            });
        }

        public void LeaveRoom()
        {
            Post(delegate
            {
                if (_room == null && _busy == null) return;
                _log.Write("room: leave by own wish, game=" + _game.Phase);
                GiveUp();
                if (GameBusy || _game.Phase == GamePhase.Failed) Drv("Close (left the room)", delegate { _driver.Close(); });
                try { _rooms.LeaveRoom(); } catch (Exception e) { _log.Write("room: leave " + e.Message); }
                _set.LastRoomId = null; _set.LastRoomIp = null; _set.LastRoomPort = 0; SaveSettings();
                OutOfRoom();
            });
        }

        void OutOfRoom()
        {
            _room = null; _isHost = false; _brain = null; _busy = null; _pendingResume = null;
            ResetMatchSide();
            if (_page == Page.Room) _page = Page.Home;
            RefreshSaves();
            _updateNext = DateTime.MinValue;
            OnAdapters();                               // changes of the network that were held back while in the room
            if (_vlanSvc != null) OnVlan();
        }

        void OnClosed(string reason)
        {
            bool was = _room != null || _busy != null;
            _log.Write("room: closed for us" + (reason == null ? " (own wish)" : ": " + reason));
            if (!was) return;
            if (reason != null)
            {
                Tell(reason, CheckLevel.Bad);
                if (CoreUtil.IsBeforeMatch(_game.Phase) || _game.Phase == GamePhase.Failed) Drv("Close (room is gone)", delegate { _driver.Close(); });
            }
            bool cut = reason != null && CoreUtil.IsInMatch(_game.Phase);
            OutOfRoom();
            _cutGame = cut; _cutSaved = DateTime.MinValue;
        }

        bool _cutGame; DateTime _cutSaved = DateTime.MinValue;

        /// <summary>This PC lost the room in the middle of a match and nobody can tell it anything: when its game stands for as long as the others wait before they cancel
        /// the match, it saves and closes the game by itself. The match can be continued from the room, or from the home page.</summary>
        void CutStep(DateTime now)
        {
            if (!_cutGame) return;
            if (_room != null || !CoreUtil.IsInMatch(_game.Phase)) { _cutGame = false; return; }
            if (StandMs(now) < MatchRules.LostLimitMs) { _cutSaved = DateTime.MinValue; return; }      // it runs (the others are there) or somebody paused
            if (_cutSaved == DateTime.MinValue)
            {
                _cutSaved = now; _savesDue = true;
                Drv("SaveNow (cut off from everybody)", delegate { _driver.SaveNow(); });
                return;
            }
            if ((now - _cutSaved).TotalMilliseconds < MatchRules.CutSaveMs) return;
            _cutGame = false; _savesDue = true;
            _log.Write("match: cut off from everybody for " + StandMs(now) + " ms, the game is closed");
            Drv("Close (cut off from everybody)", delegate { _driver.Close(); });
            Tell("Máy bạn mất kết nối với cả phòng quá " + (MatchRules.LostLimitMs / 1000) + " giây nên game đã đóng, trận không tính thắng thua. Trận đã được lưu: có mạng lại thì vào lại phòng để chơi tiếp cùng mọi người.", CheckLevel.Bad);
        }

        // ================================================================== room page: simple calls
        bool HostOnly()
        {
            if (_room == null) return false;
            if (!_isHost) { Tell("Chỉ chủ phòng mới làm được việc này.", CheckLevel.Warn); return false; }
            return true;
        }

        static bool Open(RoomState r) { return r.Phase == RoomPhase.Waiting || r.Phase == RoomPhase.Interrupted; }

        bool RoomOpen()
        {
            if (!HostOnly()) return false;
            if (!Open(_room)) { Tell("Đang vào trận hoặc đang chơi nên chưa đổi được.", CheckLevel.Warn); return false; }
            return true;
        }

        public void SendChat(string text)
        {
            Post(delegate
            {
                string t = (text ?? "").Trim();
                if (_room == null || t.Length == 0) return;
                if (t.Length > 300) t = t.Substring(0, 300);
                _rooms.SendChat(t);
            });
        }

        public void SetMode(MatchMode mode)
        {
            Post(delegate
            {
                if (!RoomOpen()) return;
                _rooms.HostUpdate(delegate(RoomState r) { if (Open(r)) { r.Mode = mode; if (mode == MatchMode.Load) MatchRules.AssignAnew(r); } });
            });
        }

        public void ChooseSave(string saveHash)
        {
            Post(delegate
            {
                if (!RoomOpen()) return;
                RefreshSaves();
                SaveInfo found = null;
                for (int i = 0; i < _saves.Count; i++) if (_saves[i].Hash == saveHash) found = _saves[i];
                if (found == null) { Tell("Không tìm thấy bản lưu đó trên máy này nữa. Hãy chọn bản khác.", CheckLevel.Warn); return; }
                PutSave(found);
            });
        }

        void PutSave(SaveInfo found)
        {
            SaveInfo s = CoreUtil.Copy(found);
            s.File = null;
            if (s.Match == null) { try { s.Match = _store.ReadMatch(s.MatchId); } catch { } }
            _log.Write("room: save chosen " + s.Hash + " match=" + s.MatchId + " t=" + s.WorldTimeMs + " record=" + (s.Match != null));
            _rooms.HostUpdate(delegate(RoomState r)
            {
                if (!Open(r)) return;
                r.Mode = MatchMode.Load;
                r.Save = CoreUtil.Copy(s);
                if (s.Match != null && !string.IsNullOrEmpty(s.Match.DataGroup)) r.DataGroup = s.Match.DataGroup;
                MatchRules.AssignAnew(r);
            });
        }

        public void SetDataGroup(string group)
        {
            Post(delegate
            {
                if (!RoomOpen() || string.IsNullOrEmpty(group)) return;
                _rooms.HostUpdate(delegate(RoomState r) { if (Open(r)) r.DataGroup = group; });
            });
        }

        public void AssignSavePlayer(string memberId, int number)
        {
            Post(delegate
            {
                if (!RoomOpen()) return;
                if (number < 0 || number > 8) { Tell("Số người chơi phải từ 1 đến 8.", CheckLevel.Warn); return; }
                _rooms.HostUpdate(delegate(RoomState r)
                {
                    Member m = CoreUtil.FindMember(r, memberId);
                    if (m == null || !Open(r)) return;
                    if (number != 0)
                        for (int i = 0; i < r.Members.Count; i++)
                            if (r.Members[i] != m && r.Members[i].SavePlayer == number) r.Members[i].SavePlayer = m.SavePlayer;   // swap
                    m.SavePlayer = number;
                });
            });
        }

        public void Kick(string memberId)
        {
            Post(delegate
            {
                if (!HostOnly() || memberId == _myId) return;
                _log.Write("room: kick " + memberId);
                _rooms.Kick(memberId);
            });
        }

        public void MoveMember(string memberId, int seat)
        {
            Post(delegate
            {
                if (!HostOnly() || seat < 1 || seat > 8) return;
                if (_room.Phase != RoomPhase.Waiting) { Tell("Chỉ đổi chỗ được khi phòng đang chờ, chưa vào trận.", CheckLevel.Warn); return; }
                Member m = CoreUtil.FindMember(_room, memberId), other = null;
                if (m == null || m.Seat == seat) return;
                foreach (Member x in _room.Members) if (x.Seat == seat) other = x;
                int from = m.Seat;
                Member first = seat == 1 ? m : (from == 1 ? other : null);         // who gets to seat 1 runs the room
                if (first != null && first.Id == _myId) first = null;
                if (first != null && !first.Online) { Tell(CoreUtil.Name(first) + " đang mất kết nối nên chưa cầm key được.", CheckLevel.Warn); return; }
                string otherId = other == null ? null : other.Id;
                _log.Write("room: " + memberId + " from seat " + from + " to " + seat + (otherId != null ? ", changes with " + otherId : "") + (first != null ? ", runs the room: " + first.Id : ""));
                _rooms.HostUpdate(delegate(RoomState r)
                {
                    Member a = CoreUtil.FindMember(r, memberId), b = CoreUtil.FindMember(r, otherId);
                    if (a == null) return;
                    a.Seat = seat;
                    if (b != null) b.Seat = from;
                });
                if (first != null) _rooms.GiveHost(first.Id);
            });
        }

        public void StartMatch() { Post(delegate { if (HostOnly()) Apply(_brain.RequestStart(HostInput())); }); }
        public void AbortStart() { Post(delegate { if (HostOnly()) Apply(_brain.RequestAbort(HostInput())); }); }
        public void ResumeAfterDrop() { Post(delegate { if (HostOnly()) { RefreshSaves(); Apply(_brain.RequestResume(HostInput())); } }); }

        public void PlayOnAfterDrop() { Post(delegate { if (HostOnly()) Apply(_brain.RequestPlayOn(HostInput())); }); }

        public void SaveNow()
        {
            Post(delegate
            {
                if (!CoreUtil.IsInMatch(_game.Phase)) { Tell("Chỉ lưu được khi đang trong trận.", CheckLevel.Warn); return; }
                Drv("SaveNow (asked by the player)", delegate { _driver.SaveNow(); });
                _savesDue = true;
            });
        }

        public void SetPaused(bool paused)
        {
            Post(delegate
            {
                if (!CoreUtil.IsInMatch(_game.Phase)) return;
                Drv("SetPaused " + paused, delegate { _driver.SetPaused(paused); });
            });
        }

        public void ShowGame()
        {
            Post(delegate
            {
                if (!GameBusy && _game.Phase != GamePhase.Finished) { Tell("Game chưa mở.", CheckLevel.Warn); return; }
                Tell("Đang đưa game lên, có thể mất vài giây. Không cần bấm lại.", CheckLevel.Ok);
                Drv("BringToFront", delegate { _driver.BringToFront(); });
            });
        }

        public void CloseGame()
        {
            Post(delegate { Drv("Close (asked by the player)", delegate { _driver.Close(); }); });
        }

        // ================================================================== saves
        void RefreshSaves()
        {
            _savesAt = _clock.UtcNow;
            _savesDue = false;
            try { _store.Prune(); } catch (Exception e) { _log.Write("saves: prune " + e.Message); }
            try { _saves = _store.List() ?? new List<SaveInfo>(); }
            catch (Exception e) { _log.Write("saves: list " + e.Message); _saves = new List<SaveInfo>(); }
            foreach (SaveInfo x in _saves) AddLooks(x.Match);
            _resume = null;
            if (!string.IsNullOrEmpty(_set.LastMatchId))
                for (int i = 0; i < _saves.Count; i++)
                {
                    SaveInfo s = _saves[i];
                    if (s.MatchId != _set.LastMatchId || !MatchRules.Offer(s, s.Match)) continue;
                    if (_resume == null || MatchRules.CompareNewest(s, _resume) > 0) _resume = s;
                }
        }

        SaveInfo LocalByHash(string hash)
        {
            for (int i = 0; i < _saves.Count; i++) if (_saves[i].Hash == hash && _saves[i].File != null) return _saves[i];
            return null;
        }
    }
}
