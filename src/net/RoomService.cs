// RoomService.cs : the room layer (IRoomService). This file: public members, start and end, the clock thread.
// RoomHost.cs = what the room host does, RoomMember.cs = what a member does (join, come back, take over), RoomFiles.cs = files.
//
// One lock (_l) guards everything. Network I/O never happens under it: sends are queued (NetPeer), connects run on worker threads.
// Events are posted to one queue thread (NetEvents), so they arrive in order and outside of the lock.
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using DeCheLan.Net;

namespace DeCheLan
{
    public sealed partial class RoomService : IRoomService, IPeopleNet, IRoomNets
    {
        enum Mode { Idle, Joining, Host, Member, Recovering }

        /// <summary>Kind of the Message that tells the sender of a file that a member did not get it (FromId = that member, Body = file id).</summary>
        public const string FileFailedKind = "net.file-failed";

        public event Action RoomsChanged;
        public event Action RoomChanged;
        public event Action<string> Closed;
        public event Action<RoomMessage> Message;
        public event Action<FileMessage> FileReceived;

        readonly object _l = new object();
        readonly RoomOptions _o;
        readonly NetLog _log;
        readonly NetEvents _ev;
        readonly NetDiscovery _disc;
        readonly int _proto, _minProto;

        string _memberId, _bindIp;
        Socket _listener;
        int _listenPort;
        bool _tickStarted, _disposed;
        volatile bool _frozen;
        long _lastTickMs;

        Mode _mode = Mode.Idle;
        int _epoch;                             // +1 whenever the situation changes; worker threads of an older epoch give up
        RoomState _state;
        int _term;                              // generation of the host: +1 at every takeover
        readonly Dictionary<string, int> _ports = new Dictionary<string, int>();   // member id -> TCP port that member listens on
        readonly List<NetPeer> _all = new List<NetPeer>();                         // every open connection
        readonly List<NetPeer> _pending = new List<NetPeer>();                     // inbound, no greeting yet
        readonly List<object> _outbox = new List<object>();                        // WMsg / chat text written while the host was being replaced
        int _xid;

        public RoomService(string logFile) : this(logFile, null) { }

        public RoomService(string logFile, RoomOptions options)
        {
            _o = (options ?? new RoomOptions()).Clone();
            _log = new NetLog(logFile, _o.Name);
            _ev = new NetEvents(_log);
            _proto = _o.ProtocolVersion != 0 ? _o.ProtocolVersion : Wire.Proto;
            _minProto = _o.MinProtocolVersion != 0 ? _o.MinProtocolVersion : Wire.MinProto;
            _disc = new NetDiscovery(_o, _log, IsFrozen);
            _disc.RoomsChanged = PostRoomsChanged;
            _disc.RivalSeen = OnRivalSeen;
            _disc.People.Changed = delegate { _ev.Post(delegate { Action h = PeopleChanged; if (h != null) h(); }); };
            _disc.People.Invited = delegate(RoomInvite i) { _ev.Post(delegate { Action<RoomInvite> h = Invited; if (h != null) h(i); }); };
            _disc.People.Answered = delegate(string id, string a) { _ev.Post(delegate { Action<string, string> h = InviteAnswered; if (h != null) h(id, a); }); };
        }

        public event Action PeopleChanged; public event Action<RoomInvite> Invited; public event Action<string, string> InviteAnswered;
        public void SetMe(Person me) { _disc.People.SetMe(me); }
        public void SetHints(List<string> ips) { _disc.People.SetHints(ips); }
        public List<Person> People { get { return _disc.People.Snapshot(); } }
        public void Invite(string id, RoomInvite invite) { _disc.People.Invite(id, invite); }
        public void AnswerInvite(string id, string key, string answer) { _disc.People.Answer(id, key, answer); }

        bool IsFrozen() { return _frozen; }

        /// <summary>TCP port this client listens on (0 = not listening yet). Differs from the default when that one was taken.</summary>
        public int Port { get { lock (_l) return _listenPort; } }

        /// <summary>An address that is asked directly when rooms are searched ("ip" or "ip:port"): for networks without broadcast.</summary>
        public void AddProbeAddress(string address) { _disc.AddProbe(address); }

        // ------------------------------------------------------------------ events
        void PostRoomsChanged() { _ev.Post(delegate { Action h = RoomsChanged; if (h != null) h(); }); }
        void PostRoomChanged() { _ev.Post(delegate { Action h = RoomChanged; if (h != null) h(); }); }

        void PostClosed(string why)
        {
            _log.Write("Phòng đã đóng với máy này: " + (why ?? "tự rời phòng"));
            _ev.Post(delegate { Action<string> h = Closed; if (h != null) h(why); });
        }

        void PostMessage(string from, string kind, string body)
        {
            RoomMessage m = new RoomMessage(); m.FromId = from; m.Kind = kind; m.Body = body;
            _ev.Post(delegate { Action<RoomMessage> h = Message; if (h != null) h(m); });
        }

        void PostFile(string from, string fileId, byte[] data)
        {
            FileMessage m = new FileMessage(); m.FromId = from; m.FileId = fileId; m.Data = data;
            _ev.Post(delegate { Action<FileMessage> h = FileReceived; if (h != null) h(m); });
        }

        // ------------------------------------------------------------------ start, listener, clock
        public void Start(string memberId, string bindIp)
        {
            string bind = null;
            IPAddress a;
            if (NetUtil.ParseIp(bindIp, out a)) bind = a.ToString();
            bool rebind;
            lock (_l)
            {
                if (_disposed) return;
                if (!NetUtil.ValidId(memberId)) _log.Write("Start: mã người chơi không hợp lệ, giữ mã cũ.");
                else if (_mode == Mode.Idle || _memberId == null) _memberId = memberId;
                else if (memberId != _memberId) _log.Write("Start: đang ở trong phòng nên chưa đổi mã người chơi.");
                rebind = !_disc.Started || bind != _bindIp;
                _bindIp = bind;
                if (_mode == Mode.Host && bind != null)
                {
                    Member me = NetState.Find(_state, _memberId);
                    if (me != null && me.Ip != bind) { me.Ip = bind; Commit(_memberId); }
                }
            }
            if (rebind) _disc.Rebind(bind);
            _disc.SetSearching(true);
            EnsureListener();
            EnsureTick();
        }

        bool EnsureListener()
        {
            lock (_l)
            {
                if (_disposed) return false;
                if (_listener != null) return true;
            }
            Socket s = null;
            int port = 0;
            for (int attempt = 0; attempt < 2 && s == null; attempt++)
            {
                int want = attempt == 0 ? _o.RoomPort : 0;
                try
                {
                    s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                    s.ExclusiveAddressUse = true;
                    s.Bind(new IPEndPoint(IPAddress.Any, want));
                    s.Listen(32);
                    port = ((IPEndPoint)s.LocalEndPoint).Port;
                    if (attempt == 1) _log.Write("Cổng " + _o.RoomPort + " đang bận (có thể một bản HLTPlay khác đang chạy), dùng cổng " + port + ". Người khác vào bằng danh sách phòng, hoặc nhập địa chỉ kèm cổng này.");
                }
                catch (Exception e)
                {
                    NetUtil.CloseQuietly(s);
                    s = null;
                    _log.Write("Không mở được cổng TCP " + want + " (" + NetPeer.Describe(e) + ").");
                }
            }
            if (s == null) return false;
            lock (_l)
            {
                if (_disposed || _listener != null) { NetUtil.CloseQuietly(s); return _listener != null; }
                _listener = s; _listenPort = port;
            }
            NetUtil.StartThread("accept", delegate { AcceptLoop(s); });
            _log.Write("Đang nghe ở cổng TCP " + port + ".");
            return true;
        }

        void EnsureTick()
        {
            lock (_l)
            {
                if (_tickStarted || _disposed) return;
                _tickStarted = true;
            }
            NetUtil.StartThread("tick", TickLoop);
        }

        void AcceptLoop(Socket ls)
        {
            while (true)
            {
                Socket c;
                try { c = ls.Accept(); }
                catch (Exception)
                {
                    lock (_l) if (_disposed || _listener != ls) return;
                    Thread.Sleep(50);
                    continue;
                }
                while (_frozen) Thread.Sleep(20);
                NetPeer p = new NetPeer(c, true, _o, IsFrozen);
                bool ok = false, wrongNet = false;
                string bind = null;
                lock (_l)
                {
                    if (!_disposed && _listener == ls && _pending.Count < 32)
                    {
                        bind = _bindIp;
                        wrongNet = _o.OnlyBoundAdapter && bind != null && p.LocalIp != bind && !NetState.IsLoopback(p.LocalIp);
                        _pending.Add(p); _all.Add(p);
                        ok = true;
                    }
                }
                if (!ok) { p.Close("quá nhiều kết nối đang chờ"); continue; }
                p.Start(OnFrame, OnPeerClosed);
                if (wrongNet)
                {
                    _log.Noise("Từ chối " + p.Where + ": gọi vào địa chỉ " + p.LocalIp + ", không phải mạng đang chọn (" + bind + ").");
                    Refuse(p, "wrongnet", "Máy kia đang dùng mạng khác để chơi (địa chỉ " + bind + "). Hãy vào phòng bằng địa chỉ đó, hoặc cả hai chọn cùng một mạng trong HLTPlay.", null, 0);
                }
            }
        }

        void TickLoop()
        {
            while (true)
            {
                Thread.Sleep(_o.TickMs);
                lock (_l) if (_disposed) return;
                if (_frozen) continue;
                try { Tick(); }
                catch (Exception e) { _log.Write("LỖI trong vòng kiểm tra định kỳ: " + e.GetType().Name + ": " + e.Message); }
            }
        }

        void Tick()
        {
            long now = NetUtil.Ms;
            lock (_l)
            {
                if (_disposed) return;
                // this program itself stood still (PC was asleep, very busy): do not blame the others for the silence
                if (_lastTickMs != 0 && now - _lastTickMs > _o.TickMs + 1500)
                {
                    _log.Write("Chương trình vừa bị đứng " + (now - _lastTickMs) + " ms; tính lại thời gian chờ của các kết nối.");
                    foreach (NetPeer p in _all) p.LastRecvMs = now;
                }
                _lastTickMs = now;
                foreach (NetPeer p in new List<NetPeer>(_all))
                {
                    if (p.ClosingSinceMs != 0) { if (now - p.ClosingSinceMs > 5000) p.Close("đóng sau lời cuối"); continue; }
                    bool owned = p == _link || _pending.Contains(p) || (p.MemberId != null && PeerOf(p.MemberId) == p);
                    if (!owned) p.Close("không còn dùng");
                    else if (!p.Authed && now - p.CreatedMs > _o.HandshakeTimeoutMs) p.Close("không gửi lời chào trong thời hạn");
                }
                if (_mode == Mode.Host) HostTick(now);
                else if (_mode == Mode.Member && _link != null && now - _link.LastRecvMs > _o.PeerTimeoutMs)
                {
                    _log.Write("Không nghe thấy chủ phòng trong " + _o.PeerTimeoutMs + " ms, đóng kết nối và tìm lại phòng.");
                    _link.Close("không nghe thấy chủ phòng");
                }
                FilesTick(now);
            }
            _disc.Tick(now);
        }

        // ------------------------------------------------------------------ frames of all connections
        void OnFrame(NetPeer p, byte type, byte[] d)
        {
            if (p.IsLink) OnLinkFrame(p, type, d);
            else OnInboundFrame(p, type, d);
        }

        void OnPeerClosed(NetPeer p, string reason)
        {
            lock (_l)
            {
                _all.Remove(p);
                _pending.Remove(p);
                if (_disposed) return;
                DropPeerFiles(p);
                if (p == _link)
                {
                    _link = null;
                    LinkLost(p, reason);
                }
                else if (p.MemberId != null && _mode == Mode.Host && PeerOf(p.MemberId) == p)
                {
                    _peers.Remove(p.MemberId);
                    MemberGone(p.MemberId, p.ByeCode == "leave", reason);
                }
            }
        }

        void Refuse(NetPeer p, string code, string text, string ip, int port)
        {
            WRefuse r = new WRefuse();
            r.code = code; r.text = text; r.ip = ip; r.port = port; r.proto = _proto;
            p.SendCtl(Wire.Json(Wire.Refuse, r), true);
        }

        // ------------------------------------------------------------------ room list
        public List<RoomInfo> Rooms { get { return _disc.Snapshot(); } }

        public void SetNets(List<string> others, bool search) { _disc.SetNets(others, search); }

        public void RefreshRooms() { _disc.QueryNow(); }

        // ------------------------------------------------------------------ state
        public RoomState Room { get { lock (_l) return _state == null ? null : NetClone.Deep(_state); } }

        public bool IsHost { get { lock (_l) return _mode == Mode.Host; } }

        public string RoomAddress
        {
            get
            {
                lock (_l)
                {
                    if (_mode == Mode.Idle || _state == null) return null;
                    Member h = NetState.Find(_state, _state.HostId);
                    if (h == null || string.IsNullOrEmpty(h.Ip)) return null;
                    int p = _mode == Mode.Host ? _listenPort : PortOf(h.Id);
                    return p == RoomOptions.DefaultRoomPort ? h.Ip : h.Ip + ":" + p;
                }
            }
        }

        Member CleanMember(Member me, string id)
        {
            Member m = me == null ? new Member() : NetClone.Deep(me);
            NetClone.Fix(m);
            m.Id = id;
            m.Nickname = NetUtil.OneLine(m.Nickname, 32, "Người chơi");
            NetState.StripPaths(m);
            return m;
        }

        public void CreateRoom(string roomName, string dataGroup, Member me)
        {
            bool listening = EnsureListener();
            EnsureTick();
            lock (_l)
            {
                if (_disposed) return;
                if (_mode != Mode.Idle) LeaveLocked();
                if (_memberId == null && me != null && NetUtil.ValidId(me.Id)) _memberId = me.Id;
                if (_memberId == null) { PostClosed("Chưa tạo được phòng: chương trình chưa có mã người chơi. Hãy đóng HLTPlay rồi mở lại."); return; }
                if (!listening) { PostClosed("Chưa tạo được phòng: không mở được cổng mạng trên máy này. Hãy đóng các bản HLTPlay khác đang chạy rồi thử lại."); return; }
                Member m = CleanMember(me, _memberId);
                m.Seat = 1; m.Online = true; m.PingMs = 0; m.Ip = _bindIp ?? "";
                RoomState s = new RoomState();
                s.RoomId = NetUtil.NewId(16);
                s.RoomName = UniqueRoomName(NetUtil.OneLine(roomName, 40, "Phòng của " + m.Nickname));
                s.HostId = _memberId;
                s.DataGroup = NetUtil.OneLine(dataGroup, 32, "");
                s.Phase = RoomPhase.Waiting;
                s.Members.Add(m);
                _state = s; _mode = Mode.Host; _epoch++; _term = 1;
                ClearHostTables();
                _waitingSinceMs = NetUtil.Ms; _lastPhase = RoomPhase.Waiting;
                _disc.SetHiddenRoom(s.RoomId);
                _log.Write("Tạo phòng \"" + s.RoomName + "\" (" + s.RoomId + "), cổng " + _listenPort + ".");
                Commit(null);
            }
        }

        // two rooms with the same name are told apart by a number; they are different rooms anyway (RoomId)
        string UniqueRoomName(string name)
        {
            List<RoomInfo> seen = _disc.Snapshot();
            string candidate = name;
            for (int n = 2; n < 20; n++)
            {
                bool taken = false;
                foreach (RoomInfo r in seen) if (string.Equals(r.Name, candidate, StringComparison.CurrentCultureIgnoreCase)) taken = true;
                if (!taken) return candidate;
                candidate = (name.Length > 35 ? name.Substring(0, 35) : name) + " (" + n + ")";
            }
            return candidate;
        }

        public void JoinRoom(string ip, int port, Member me)
        {
            string hostIp; int hostPort;
            bool okAddr = NetUtil.ParseEndpoint(ip, port > 0 ? port : RoomOptions.DefaultRoomPort, out hostIp, out hostPort);
            EnsureListener();
            EnsureTick();
            int ep;
            lock (_l)
            {
                if (_disposed) return;
                if (_mode != Mode.Idle) LeaveLocked();
                if (_memberId == null && me != null && NetUtil.ValidId(me.Id)) _memberId = me.Id;
                if (_memberId == null) { PostClosed("Chưa vào được phòng: chương trình chưa có mã người chơi. Hãy đóng HLTPlay rồi mở lại."); return; }
                if (!okAddr) { PostClosed("Địa chỉ \"" + NetLog.Clean(ip, 40) + "\" không đúng dạng. Địa chỉ gồm bốn số cách nhau bằng dấu chấm, ví dụ 29.12.34.56."); return; }
                _joinMe = CleanMember(me, _memberId);
                _mode = Mode.Joining;
                ep = ++_epoch;
            }
            _disc.AddProbe(hostIp);
            _log.Write("Vào phòng ở " + hostIp + ":" + hostPort + ".");
            NetUtil.StartThread("join", delegate { JoinLoop(ep, hostIp, hostPort); });
        }

        public void LeaveRoom()
        {
            lock (_l)
            {
                if (_disposed || _mode == Mode.Idle) return;
                LeaveLocked();
            }
        }

        /// <summary>Says goodbye, forgets the room, raises Closed(null).</summary>
        void LeaveLocked()
        {
            if (_mode == Mode.Host)
            {
                string next = Successor();
                WBye b = new WBye();
                b.code = next != null ? "hostleft" : "closed"; b.next = next;
                byte[] f = Wire.Json(Wire.Bye, b);
                foreach (NetPeer p in new List<NetPeer>(_peers.Values)) p.SendCtl(f, true);
                _disc.SetAnnounce(null); _disc.SendGone(_state.RoomId);          // also when somebody takes the room over: he tells his own address
                _log.Write(next != null ? "Rời phòng, giao phòng cho " + next + "." : "Rời phòng, phòng đóng vì không còn ai.");
            }
            else if (_mode == Mode.Member && _link != null)
            {
                WBye b = new WBye(); b.code = "leave";
                _link.SendCtl(Wire.Json(Wire.Bye, b), true);
            }
            ResetLocked();
            PostClosed(null);
        }

        void ResetLocked()
        {
            _epoch++;
            _mode = Mode.Idle;
            _state = null;
            if (_link != null && _link.ClosingSinceMs == 0) _link.Close("rời phòng");
            _link = null;
            foreach (NetPeer p in _peers.Values) if (p.ClosingSinceMs == 0) p.Close("rời phòng");
            ClearHostTables();
            _ports.Clear(); _outbox.Clear();
            _mine = null; _joinMe = null; _meN = 0; _meAck = 0;
            _disc.SetAnnounce(null);
            _disc.SetHiddenRoom(null);
        }

        public void Dispose()
        {
            lock (_l)
            {
                if (_disposed) return;
                if (_mode != Mode.Idle) LeaveLocked();
                _disposed = true; _epoch++;
            }
            _disc.People.Bye();
            // let the goodbyes leave
            long until = NetUtil.Ms + 400;
            while (NetUtil.Ms < until)
            {
                bool waiting = false;
                lock (_l) foreach (NetPeer p in _all) if (p.ClosingSinceMs != 0 && !p.Closed) waiting = true;
                if (!waiting) break;
                Thread.Sleep(20);
            }
            Shutdown(false);
        }

        void Shutdown(bool hard)
        {
            List<NetPeer> all;
            Socket ls;
            lock (_l) { all = new List<NetPeer>(_all); _all.Clear(); ls = _listener; _listener = null; }
            foreach (NetPeer p in all) { if (hard) p.Kill(); else p.Close("chương trình đóng"); }
            NetUtil.CloseQuietly(ls);
            _disc.Close();
            _ev.Stop();
            _log.Write(hard ? "Dừng đột ngột (thử nghiệm)." : "Đã dừng.");
        }

        // ------------------------------------------------------------------ own record, chat, messages
        public void UpdateMe(Action<Member> edit)
        {
            if (edit == null) return;
            lock (_l)
            {
                if (_disposed || _state == null || _mode == Mode.Joining) return;
                Member cur = NetState.Find(_state, _memberId);
                if (cur == null) return;
                // what the host decides is never taken from the edit
                Member basis = NetClone.Deep(_mode == Mode.Host || _mine == null ? cur : _mine);
                basis.Id = cur.Id; basis.Seat = cur.Seat; basis.Ip = cur.Ip; basis.Online = cur.Online; basis.PingMs = cur.PingMs; basis.SavePlayer = cur.SavePlayer;
                Member w = NetClone.Deep(basis);
                try { edit(w); }
                catch (Exception e) { _log.Write("UpdateMe: phần sửa báo lỗi " + e.GetType().Name + ", bỏ qua thay đổi này."); return; }
                NetClone.Fix(w);
                w.Nickname = NetUtil.OneLine(w.Nickname, 32, basis.Nickname);
                NetState.StripPaths(w);
                if (_mode == Mode.Host)
                {
                    cur.Nickname = w.Nickname; cur.Ready = w.Ready; cur.Status = w.Status;
                    Commit(_memberId);
                    return;
                }
                WMe me = new WMe();
                bool any = false;
                if (w.Nickname != basis.Nickname) { me.nick = w.Nickname; any = true; }
                if (w.Ready != basis.Ready) { me.ready = w.Ready ? 1 : 0; any = true; }
                MemberStatus light = NetState.LightStatus(w.Status);
                if (NetJson.Text(light) != NetJson.Text(NetState.LightStatus(basis.Status))) { me.st = light; any = true; }
                if (NetJson.Text(w.Status.Saves) != NetJson.Text(basis.Status.Saves)) { me.hsaves = true; me.saves = w.Status.Saves; any = true; }
                if (!any) return;
                w.Id = cur.Id; w.Seat = cur.Seat; w.Ip = cur.Ip; w.Online = cur.Online; w.PingMs = cur.PingMs; w.SavePlayer = cur.SavePlayer;
                _mine = w;
                me.n = ++_meN;
                // while the host is being replaced nothing is sent: the greeting to the next host carries _mine
                if (_mode == Mode.Member && _link != null) _link.SendCtl(Wire.Json(Wire.Me, me));
            }
        }

        public void SendChat(string text)
        {
            string t = NetUtil.OneLine(text, Wire.MaxChat, null);
            if (t == null) return;
            lock (_l)
            {
                if (_disposed || _state == null) return;
                if (_mode == Mode.Host) { HostChat(_memberId, t); return; }
                if (_mode == Mode.Member && _link != null)
                {
                    WChat c = new WChat(); c.text = t;
                    _link.SendCtl(Wire.Json(Wire.Chat, c));
                }
                else if (_mode == Mode.Recovering && _outbox.Count < 200) _outbox.Add(t);
            }
        }

        public void Send(string toMemberId, string kind, string body)
        {
            string k = NetUtil.OneLine(kind, Wire.MaxKind, null);
            if (k == null) return;
            if (body != null && body.Length > Wire.MaxBody)
            {
                _log.Write("Send: bỏ tin \"" + k + "\" vì nội dung dài " + body.Length + " ký tự, quá giới hạn " + Wire.MaxBody + ".");
                return;
            }
            WMsg m = new WMsg();
            m.to = toMemberId; m.all = toMemberId == null; m.kind = k; m.body = body;
            lock (_l)
            {
                if (_disposed || _state == null) return;
                if (_mode == Mode.Host) Route(m, _memberId);
                else if (_mode == Mode.Member && _link != null) _link.SendCtl(Wire.Json(Wire.Msg, m));
                else if (_mode == Mode.Recovering && _outbox.Count < 200) _outbox.Add(m);
            }
        }

        // ------------------------------------------------------------------ for tests (same assembly)
        /// <summary>Behaves like a program that hangs: nothing is read, written or checked.</summary>
        internal void DebugFreeze(bool on) { _frozen = on; }

        /// <summary>Behaves like a program that was killed: every connection is reset, no goodbye.</summary>
        internal void DebugKill()
        {
            lock (_l) { if (_disposed) return; _disposed = true; _epoch++; }
            Shutdown(true);
        }

        internal string DebugMode { get { lock (_l) return _mode.ToString(); } }
        internal int DebugTerm { get { lock (_l) return _term; } }
    }
}
