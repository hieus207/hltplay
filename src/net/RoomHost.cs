// RoomHost.cs : what the client of the room host does: admit members, keep the state, spread changes, pass messages on,
// notice lost members, and settle the case that two clients both think they host the same room.
using System;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Threading;
using DeCheLan.Net;

namespace DeCheLan
{
    public sealed partial class RoomService
    {
        sealed class Cand { public string Id, Ip; public int Port; }

        readonly Dictionary<string, NetPeer> _peers = new Dictionary<string, NetPeer>();       // connected members
        readonly Dictionary<string, long> _offlineSince = new Dictionary<string, long>();
        readonly Dictionary<string, long> _expectUntil = new Dictionary<string, long>();       // after a takeover: still shown as online until then
        readonly Dictionary<string, int> _meAckBy = new Dictionary<string, int>();             // last own-record message of each member that is in the state
        readonly NetMirror _mirror = new NetMirror();
        readonly List<Cand> _rivalExtra = new List<Cand>();
        long _waitingSinceMs, _rivalDueMs = long.MaxValue;
        RoomPhase _lastPhase;
        string _annSig;
        bool _rivalBusy;
        int _rivalRounds;

        void ClearHostTables()
        {
            _peers.Clear(); _offlineSince.Clear(); _expectUntil.Clear(); _meAckBy.Clear(); _rivalExtra.Clear();
            _mirror.Clear();
            _annSig = null; _rivalDueMs = long.MaxValue; _rivalRounds = 0;
        }

        NetPeer PeerOf(string id)
        {
            NetPeer p;
            return id != null && _peers.TryGetValue(id, out p) ? p : null;
        }

        bool IsMemberPeer(NetPeer p) { return _mode == Mode.Host && p.MemberId != null && PeerOf(p.MemberId) == p; }

        int PortOf(string id)
        {
            int p = NetState.Get(_ports, id);
            return p > 0 ? p : RoomOptions.DefaultRoomPort;
        }

        /// <summary>Connected member with the lowest seat: gets the room when the host leaves.</summary>
        string Successor()
        {
            foreach (Member m in _state.Members) if (m.Id != _memberId && PeerOf(m.Id) != null) return m.Id;
            return null;
        }

        // ------------------------------------------------------------------ state changes
        /// <summary>Host, under the lock: cleans the state, sends the difference to every member, raises RoomChanged. only = see NetMirror.Diff.</summary>
        void Commit(string only)
        {
            RoomState s = _state;
            if (only == null)
            {
                if (s.Chat == null) s.Chat = new List<ChatLine>();
                while (s.Chat.Count > 100) s.Chat.RemoveAt(0);
                NetClone.Fix(s);
                NetState.StripPaths(s);
                NetState.SortBySeat(s);
                if (s.Phase == RoomPhase.Waiting && _lastPhase != RoomPhase.Waiting) _waitingSinceMs = NetUtil.Ms;
                _lastPhase = s.Phase;
            }
            WDelta d = _mirror.Diff(s, only, _ports, _meAckBy);
            if (d == null) return;
            d.b = s.Version; s.Version++; d.v = s.Version; d.term = _term;
            if (_peers.Count > 0)
            {
                byte[] f = Wire.Json(Wire.Delta, d);
                foreach (NetPeer p in _peers.Values) p.SendCtl(f);
            }
            UpdateAnnounce();
            PostRoomChanged();
        }

        void UpdateAnnounce()
        {
            Member me = NetState.Find(_state, _memberId);
            if (me == null) return;
            RoomInfo r = new RoomInfo();
            r.RoomId = _state.RoomId; r.Name = _state.RoomName; r.HostName = me.Nickname; r.DataGroup = _state.DataGroup;
            r.Port = _listenPort; r.Players = _state.Members.Count; r.MaxPlayers = _o.MaxPlayers; r.PingMs = -1;
            r.Phase = _state.Phase; r.Mode = _state.Mode; r.HostKind = me.Status.Kind;
            string sig = r.Name + "|" + r.HostName + "|" + r.DataGroup + "|" + r.Port + "|" + r.Players + "|" + (int)r.Phase + "|" + (int)r.Mode + "|" + (int)r.HostKind
                         + "|" + _term + "|" + me.Seat + "|" + _peers.Count;
            if (sig == _annSig) return;
            _annSig = sig;
            WDisc a = new WDisc();
            a.t = "a"; a.proto = _proto; a.roomId = r.RoomId; a.room = r; a.term = _term; a.seat = me.Seat; a.n2 = _peers.Count;
            _disc.SetAnnounce(a);
        }

        void SystemChat(string text)
        {
            if (!_o.SystemChat) return;
            ChatLine c = new ChatLine();
            c.TimeUtc = DateTime.UtcNow; c.From = ""; c.Text = text; c.System = true;
            _state.Chat.Add(c);
        }

        void HostChat(string fromId, string text)
        {
            Member m = NetState.Find(_state, fromId);
            if (m == null) return;
            ChatLine c = new ChatLine();
            c.TimeUtc = DateTime.UtcNow; c.From = m.Nickname; c.Text = text;
            _state.Chat.Add(c);
            Commit(null);
        }

        void RemoveMember(string id)
        {
            int i = NetState.IndexOf(_state, id);
            if (i >= 0) _state.Members.RemoveAt(i);
            _ports.Remove(id); _offlineSince.Remove(id); _expectUntil.Remove(id); _meAckBy.Remove(id);
        }

        void SendKick(string id)
        {
            NetPeer p = PeerOf(id);
            if (p == null) return;
            _peers.Remove(id);
            WBye b = new WBye(); b.code = "kick";
            p.SendCtl(Wire.Json(Wire.Bye, b), true);
        }

        public void Kick(string memberId)
        {
            lock (_l)
            {
                if (_disposed || _mode != Mode.Host || memberId == _memberId) return;
                Member m = NetState.Find(_state, memberId);
                if (m == null) return;
                SendKick(memberId);
                RemoveMember(memberId);
                SystemChat(m.Nickname + " đã được chủ phòng mời ra khỏi phòng.");
                _log.Write("Chủ phòng mời " + memberId + " ra khỏi phòng.");
                Commit(null);
            }
        }

        public void HostUpdate(Action<RoomState> edit)
        {
            if (edit == null) return;
            lock (_l)
            {
                if (_disposed || _mode != Mode.Host || _state == null) return;
                RoomState w = NetClone.Deep(_state);
                try { edit(w); }
                catch (Exception e) { _log.Write("HostUpdate: phần sửa báo lỗi " + e.GetType().Name + ": " + e.Message + ". Bỏ qua thay đổi này."); return; }
                w.RoomId = _state.RoomId; w.HostId = _state.HostId; w.Version = _state.Version;
                w.RoomName = NetUtil.OneLine(w.RoomName, 40, _state.RoomName);
                if (w.Members == null) w.Members = new List<Member>();
                // members cannot be invented, and who they are does not change; a member that was taken out is asked to leave
                List<Member> keep = new List<Member>();
                foreach (Member old in _state.Members)
                {
                    Member nm = null;
                    foreach (Member x in w.Members) if (x != null && x.Id == old.Id) { nm = x; break; }
                    if (nm == null)
                    {
                        if (old.Id == _memberId) nm = old;
                        else { SendKick(old.Id); _ports.Remove(old.Id); _offlineSince.Remove(old.Id); _expectUntil.Remove(old.Id); _meAckBy.Remove(old.Id); continue; }
                    }
                    nm.Ip = old.Ip; nm.Online = old.Online; nm.PingMs = old.PingMs;
                    if (nm.Status == null) nm.Status = old.Status;
                    keep.Add(nm);
                }
                bool[] sits = new bool[9]; bool seatsOk = true;
                foreach (Member x in keep) { if (x.Seat < 1 || x.Seat > 8 || sits[x.Seat]) { seatsOk = false; break; } sits[x.Seat] = true; }
                if (!seatsOk) foreach (Member x in keep) x.Seat = NetState.Find(_state, x.Id).Seat;
                w.Members = keep;
                _state = w;
                Commit(null);
            }
        }

        // ------------------------------------------------------------------ inbound connections
        void OnInboundFrame(NetPeer p, byte type, byte[] d)
        {
            if (!p.Authed)
            {
                if (p.ClosingSinceMs != 0) return;
                if (type == Wire.Hello) HandleHello(p, NetJson.Parse<WHello>(d));
                else if (type == Wire.Claim) HandleClaim(p, NetJson.Parse<WClaim>(d));
                else throw new NetProtocolException("gói đầu tiên không phải lời chào");
                return;
            }
            switch (type)
            {
                case Wire.Ping: p.SendCtl(Wire.Frame(Wire.Pong, d)); break;
                case Wire.Pong: if (d.Length == 8) p.NoteRtt((int)Math.Min(60000, NetUtil.Ms - BitConverter.ToInt64(d, 0))); break;
                case Wire.Me:
                {
                    WMe m = NetJson.Parse<WMe>(d);
                    lock (_l)
                    {
                        Member rec = IsMemberPeer(p) ? NetState.Find(_state, p.MemberId) : null;
                        if (rec == null) return;
                        if (m.nick != null) rec.Nickname = NetUtil.OneLine(m.nick, 32, rec.Nickname);
                        if (m.ready >= 0) rec.Ready = m.ready != 0;
                        if (m.st != null) { List<SaveInfo> saves = rec.Status.Saves; rec.Status = m.st; rec.Status.Saves = saves; NetState.ShortTexts(rec.Status); }
                        if (m.hsaves) { rec.Status.Saves = m.saves ?? new List<SaveInfo>(); NetState.StripPaths(rec); }
                        _meAckBy[rec.Id] = m.n;
                        Commit(rec.Id);
                    }
                    break;
                }
                case Wire.Chat:
                {
                    WChat c = NetJson.Parse<WChat>(d);
                    string t = NetUtil.OneLine(c.text, Wire.MaxChat, null);
                    if (t == null) return;
                    lock (_l) if (IsMemberPeer(p)) HostChat(p.MemberId, t);
                    break;
                }
                case Wire.Msg:
                {
                    WMsg m = NetJson.Parse<WMsg>(d);
                    m.kind = NetUtil.OneLine(m.kind, Wire.MaxKind, null);
                    if (m.kind == null || (m.body != null && m.body.Length > Wire.MaxBody)) return;
                    lock (_l) if (IsMemberPeer(p)) Route(m, p.MemberId);
                    break;
                }
                case Wire.Resync:
                    lock (_l) if (IsMemberPeer(p)) p.SendCtl(Wire.Json(Wire.Full, BuildWelcome(p.MemberId)));
                    break;
                case Wire.Bye:
                {
                    WBye b = NetJson.Parse<WBye>(d);
                    lock (_l) p.ByeCode = b.code == "leave" ? "leave" : "other";
                    p.Close("thành viên chào rời phòng");
                    break;
                }
                case Wire.FileBegin: OnFileBegin(p, NetJson.Parse<WFileBegin>(d)); break;
                case Wire.FileChunk: OnFileChunk(p, d); break;
                case Wire.FileEnd: OnFileEnd(p, NetJson.Parse<WFileEnd>(d).x); break;
                case Wire.FileAbort: OnFileAbort(p, NetJson.Parse<WFileEnd>(d).x); break;
                case Wire.FileNak: { WFileNak n = NetJson.Parse<WFileNak>(d); lock (_l) if (IsMemberPeer(p)) RouteNak(n.to, p.MemberId, n.fid); break; }
                default: _log.Noise("Bỏ gói loại " + type + " không biết từ " + p.Where + "."); break;
            }
        }

        /// <summary>Host, under the lock: passes a message on. The sender is whoever the connection belongs to, never what the message claims.</summary>
        void Route(WMsg m, string from)
        {
            m.from = from;
            if (m.all)
            {
                byte[] f = Wire.Json(Wire.Msg, m);
                foreach (NetPeer p in _peers.Values) p.SendCtl(f);
                PostMessage(from, m.kind, m.body);
            }
            else if (m.to == _memberId) PostMessage(from, m.kind, m.body);
            else
            {
                NetPeer p = PeerOf(m.to);
                if (p != null) p.SendCtl(Wire.Json(Wire.Msg, m));
                else _log.Write("Tin \"" + m.kind + "\" gửi cho " + NetLog.Clean(m.to, 40) + " bị bỏ: người đó không ở trong phòng hoặc đang mất kết nối.");
            }
        }

        WWelcome BuildWelcome(string forId)
        {
            WWelcome w = new WWelcome();
            w.proto = _proto; w.term = _term; w.state = _state; w.ack = NetState.Get(_meAckBy, forId);
            foreach (KeyValuePair<string, int> kv in _ports) { WPort x = new WPort(); x.id = kv.Key; x.port = kv.Value; w.ports.Add(x); }
            return w;
        }

        void HandleHello(NetPeer p, WHello h)
        {
            if (h.app != Wire.App) throw new NetProtocolException("không phải HLTPlay");
            string code, text, rip = null;
            int rport = 0;
            lock (_l)
            {
                bool sameRoom = _state != null && (h.roomId == null || h.roomId == _state.RoomId);
                if (h.proto < _minProto)
                {
                    code = "old";
                    text = "Bản HLTPlay trên máy bạn cũ hơn bản của chủ phòng (giao thức " + h.proto + ", chủ phòng cần từ " + _minProto + "). Hãy xin chủ phòng bản mới rồi vào lại.";
                }
                else if (h.min > _proto)
                {
                    code = "hostold";
                    text = "Bản HLTPlay của chủ phòng cũ hơn bản trên máy bạn. Nhờ chủ phòng dùng bản mới, hoặc để người có bản mới tạo phòng.";
                }
                else if (!NetUtil.ValidId(h.id)) { code = "badid"; text = "Mã người chơi không hợp lệ. Hãy đóng HLTPlay rồi mở lại."; }
                else if (_mode == Mode.Host) { if (HostAdmit(p, h, out code, out text)) return; }
                else if (_mode == Mode.Member && _link != null && sameRoom)
                {
                    code = "redirect"; text = "Phòng đã chuyển sang máy khác.";
                    Member hm = NetState.Find(_state, _state.HostId);
                    rip = NetState.IsLoopback(_hostIp) && !NetState.IsLoopback(p.RemoteIp) && hm != null ? hm.Ip : _hostIp;
                    rport = _hostPort;
                }
                else if (_mode == Mode.Recovering && sameRoom) { code = "electing"; text = "Phòng đang đổi chủ phòng, thử lại sau ít giây."; }
                else if (_state != null) { code = "otherroom"; text = "Máy này đang ở một phòng khác với phòng bạn tìm."; }
                else { code = "noroom"; text = "Máy này hiện không mở phòng nào. Nhờ chủ phòng tạo phòng rồi bấm tìm lại."; }
            }
            _log.Noise("Từ chối " + p.Where + ": " + code + ".");
            Refuse(p, code, text, rip, rport);
        }

        /// <summary>true = admitted. false = code and text say why not.</summary>
        bool HostAdmit(NetPeer p, WHello h, out string code, out string text)
        {
            long now = NetUtil.Ms;
            code = null; text = null;
            if (h.roomId != null && h.roomId != _state.RoomId) { code = "otherroom"; text = "Phòng ở địa chỉ này không phải phòng bạn vừa chơi. Hãy chọn phòng trong danh sách."; return false; }
            if (h.roomId != null && h.term > _term)
            {
                // the caller knows a later host of this room: this client was left behind
                code = "stale"; text = "Máy này không còn là chủ của phòng đó.";
                _rivalDueMs = now;
                return false;
            }
            if (h.id == _memberId) { code = "sameid"; text = "Máy bạn và chủ phòng đang dùng cùng một mã người chơi (thư mục cấu hình bị chép từ máy này sang máy kia). Xóa thư mục cấu hình của HLTPlay trên một máy rồi mở lại."; return false; }
            Member rec = NetState.Find(_state, h.id);
            NetPeer old = PeerOf(h.id);
            if (old != null)
            {
                // the same member again: either its old connection is dead and we do not know yet, or a second PC uses the same id
                bool silent = now - old.LastRecvMs > _o.HeartbeatMs * 3 / 2;
                if (old.RemoteIp != p.RemoteIp && !silent)
                {
                    code = "sameid"; text = "Một máy khác trong phòng đang dùng cùng mã người chơi với máy bạn. Nếu bạn chép thư mục cấu hình từ máy khác sang, hãy xóa nó rồi mở lại HLTPlay.";
                    return false;
                }
                _peers.Remove(h.id);
                DropPeerFiles(old);
                WBye b = new WBye(); b.code = "replaced";
                old.SendCtl(Wire.Json(Wire.Bye, b), true);
            }
            bool returning = rec != null;
            if (rec == null)
            {
                if (_state.Members.Count >= _o.MaxPlayers) { code = "full"; text = "Phòng đã đủ " + _o.MaxPlayers + " người."; return false; }
                rec = new Member();
                rec.Id = h.id;
                for (int n = 2; ; n++)
                {
                    int seat = n > 8 ? 1 : n;               // seat 1 belongs to who runs the room: the last one to be given away
                    bool taken = false;
                    foreach (Member m in _state.Members) if (m.Seat == seat) taken = true;
                    if (!taken) { rec.Seat = seat; break; }
                }
                _state.Members.Add(rec);
            }
            Member me = h.me ?? new Member();
            rec.Nickname = NetUtil.OneLine(me.Nickname, 32, "Người chơi " + rec.Seat);
            rec.Ready = me.Ready;
            rec.Status = me.Status ?? new MemberStatus();
            NetState.StripPaths(rec); NetState.ShortTexts(rec.Status);
            rec.Ip = p.RemoteIp; rec.Online = true; rec.PingMs = -1;
            _ports[h.id] = h.port >= 1 && h.port <= 65535 ? h.port : RoomOptions.DefaultRoomPort;
            _offlineSince.Remove(h.id); _expectUntil.Remove(h.id);
            _meAckBy[h.id] = 0;
            Member host = NetState.Find(_state, _memberId);
            if (host != null && string.IsNullOrEmpty(host.Ip)) host.Ip = p.LocalIp;
            SystemChat(rec.Nickname + (returning ? " đã trở lại phòng." : " đã vào phòng."));
            _log.Write((returning ? "Trở lại phòng: " : "Vào phòng: ") + h.id + " từ " + p.Where + ", ghế " + rec.Seat + ", giao thức " + h.proto + ".");
            _disc.Met(rec.Ip);
            // the others get the difference, the newcomer gets everything
            Commit(null);
            _pending.Remove(p);
            p.MemberId = h.id; p.Authed = true; p.LastRecvMs = now;
            _peers[h.id] = p;
            p.SendCtl(Wire.Json(Wire.Welcome, BuildWelcome(h.id)));
            UpdateAnnounce();
            return true;
        }

        /// <summary>Under the lock: a member's connection ended.</summary>
        void MemberGone(string id, bool left, string reason)
        {
            Member m = NetState.Find(_state, id);
            if (m == null) return;
            long now = NetUtil.Ms;
            if (left)
            {
                RemoveMember(id);
                SystemChat(m.Nickname + " đã rời phòng.");
            }
            else
            {
                m.Online = false;
                _offlineSince[id] = now;
                SystemChat(m.Nickname + " mất kết nối.");
                if (_rivalDueMs > now + _o.RivalProbeMs) _rivalDueMs = now + _o.RivalProbeMs;
            }
            _log.Write((left ? "Rời phòng: " : "Mất kết nối: ") + id + " (" + reason + ").");
            Commit(null);
        }

        void HostTick(long now)
        {
            bool changed = false;
            foreach (KeyValuePair<string, NetPeer> kv in new List<KeyValuePair<string, NetPeer>>(_peers))
            {
                NetPeer p = kv.Value;
                if (now - p.LastRecvMs > _o.PeerTimeoutMs) { p.Close("không nghe thấy gì trong " + _o.PeerTimeoutMs + " ms"); continue; }
                if (now - p.LastPingSentMs >= _o.HeartbeatMs) { p.LastPingSentMs = now; p.SendCtl(Wire.Time(Wire.Ping, now)); }
                Member m = NetState.Find(_state, kv.Key);
                int rtt = p.RttMs;
                if (m != null && rtt >= 0 && (m.PingMs < 0 || Math.Abs(m.PingMs - rtt) >= 10)) { m.PingMs = rtt; changed = true; }
            }
            foreach (Member m in new List<Member>(_state.Members))
            {
                if (m.Id == _memberId) continue;
                if (m.Online && PeerOf(m.Id) == null)
                {
                    long until;
                    if (_expectUntil.TryGetValue(m.Id, out until) && now <= until) continue;
                    _expectUntil.Remove(m.Id);
                    m.Online = false; _offlineSince[m.Id] = now; changed = true;
                    _log.Write("Không thấy " + m.Id + " quay lại sau khi đổi chủ phòng: ghi là mất kết nối.");
                    if (_rivalDueMs > now + _o.RivalProbeMs) _rivalDueMs = now + _o.RivalProbeMs;
                }
                if (!m.Online && _state.Phase == RoomPhase.Waiting)
                {
                    long since;
                    if (!_offlineSince.TryGetValue(m.Id, out since)) { since = now; _offlineSince[m.Id] = now; }
                    if (now - Math.Max(since, _waitingSinceMs) > _o.OfflineKeepMs)
                    {
                        RemoveMember(m.Id);
                        SystemChat(m.Nickname + " đã bị bỏ khỏi phòng vì mất kết nối quá " + (_o.OfflineKeepMs / 1000) + " giây.");
                        _log.Write("Bỏ " + m.Id + " khỏi phòng: mất kết nối quá lâu khi phòng đang chờ.");
                        changed = true;
                    }
                }
            }
            if (changed) Commit(null);
            RivalTick(now);
        }

        // ------------------------------------------------------------------ two hosts of one room
        // After a broken network two clients can both host the same room. A host asks the members it has lost ("Claim"); whoever has
        // members wins, then the later generation, then the lower seat. The loser sends its members to the winner and joins it.
        void OnRivalSeen(string ip, int port, WDisc m)
        {
            lock (_l)
            {
                if (_mode != Mode.Host || _rivalExtra.Count >= 8) return;
                foreach (Cand c in _rivalExtra) if (c.Ip == ip && c.Port == port) return;
                Cand n = new Cand(); n.Ip = ip; n.Port = port;
                _rivalExtra.Add(n);
                _rivalDueMs = NetUtil.Ms;
            }
        }

        void RivalTick(long now)
        {
            if (_rivalBusy || now < _rivalDueMs) return;
            List<Cand> targets = new List<Cand>(_rivalExtra);
            _rivalExtra.Clear();
            foreach (Member m in _state.Members)
            {
                if (m.Online || m.Id == _memberId || string.IsNullOrEmpty(m.Ip)) continue;
                Cand c = new Cand(); c.Id = m.Id; c.Ip = m.Ip; c.Port = PortOf(m.Id);
                targets.Add(c);
            }
            _rivalRounds++;
            _rivalDueMs = targets.Count == 0 ? long.MaxValue : now + (_rivalRounds <= 3 ? _o.RivalProbeMs : _o.RivalProbeMs * 5);
            if (targets.Count == 0) return;
            Member me = NetState.Find(_state, _memberId);
            WClaim claim = new WClaim();
            claim.app = Wire.App; claim.proto = _proto; claim.roomId = _state.RoomId; claim.hostId = _memberId;
            claim.term = _term; claim.seat = me == null ? 99 : me.Seat; claim.n = _peers.Count; claim.port = _listenPort;
            byte[] frame = Wire.Json(Wire.Claim, claim);
            int ep = _epoch;
            _rivalBusy = true;
            NetUtil.StartThread("rival", delegate { RivalLoop(ep, targets, frame); });
        }

        void RivalLoop(int ep, List<Cand> targets, byte[] claim)
        {
            try
            {
                for (int i = 0; i < targets.Count && i < 16; i++)
                {
                    lock (_l) if (_disposed || _epoch != ep) return;
                    Cand t = targets[i];
                    WClaimReply r = null;
                    bool refused;
                    Socket s = NetPeer.Connect(t.Ip, t.Port, _o.ProbeTimeoutMs, out refused);
                    if (s == null) continue;
                    try
                    {
                        s.SendTimeout = _o.ProbeTimeoutMs; s.ReceiveTimeout = _o.ProbeTimeoutMs * 2;
                        NetPeer.WriteAll(s, claim);
                        byte type;
                        byte[] d = NetPeer.ReadFrame(s, Wire.MaxPreAuthFrame, out type);
                        if (type == Wire.ClaimReply) r = NetJson.Parse<WClaimReply>(d);
                    }
                    catch (Exception) { }
                    NetUtil.CloseQuietly(s);
                    if (r == null || r.r == null) continue;
                    if (r.r == "mine")
                    {
                        _log.Write("Máy " + t.Ip + ":" + t.Port + " cũng đang giữ phòng này và được ưu tiên hơn: chuyển sang làm thành viên ở đó.");
                        lock (_l) if (_epoch == ep) Yield(t.Ip, t.Port);
                        return;
                    }
                    if (r.r == "yield") _log.Write("Máy " + t.Ip + ":" + t.Port + " cũng đang giữ phòng này và sẽ nhường: nó chuyển sang đây.");
                    else if (r.r == "member" && r.port >= 1 && r.port <= 65535 && r.ip != null)
                    {
                        bool known = false;
                        foreach (Cand c in targets) if (c.Ip == r.ip && c.Port == r.port) known = true;
                        if (!known) { Cand c = new Cand(); c.Ip = r.ip; c.Port = r.port; targets.Add(c); }
                    }
                }
            }
            finally { lock (_l) _rivalBusy = false; }
        }

        void HandleClaim(NetPeer p, WClaim c)
        {
            if (c.app != Wire.App) throw new NetProtocolException("không phải HLTPlay");
            WClaimReply r = new WClaimReply();
            r.r = "none";
            bool yield = false;
            lock (_l)
            {
                if (_state != null && c.roomId == _state.RoomId && NetUtil.ValidId(c.hostId) && c.hostId != _memberId)
                {
                    if (_mode == Mode.Host)
                    {
                        Member me = NetState.Find(_state, _memberId);
                        r.term = _term; r.seat = me == null ? 99 : me.Seat; r.n = _peers.Count;
                        if (NetDiscovery.Wins(r.n, r.term, r.seat, c.n, c.term, c.seat)) r.r = "mine";
                        else { r.r = "yield"; yield = true; }
                    }
                    else if (_mode == Mode.Member && _link != null) { r.r = "member"; r.ip = _hostIp; r.port = _hostPort; }
                    else if (_mode == Mode.Recovering) r.r = "electing";
                }
                p.SendCtl(Wire.Json(Wire.ClaimReply, r), true);
                if (yield && c.port >= 1 && c.port <= 65535)
                {
                    _log.Write("Máy " + p.RemoteIp + ":" + c.port + " cũng đang giữ phòng này và được ưu tiên hơn: chuyển sang làm thành viên ở đó.");
                    Yield(p.RemoteIp, c.port);
                }
            }
        }

        public void GiveHost(string memberId)
        {
            lock (_l)
            {
                if (_disposed || _mode != Mode.Host || memberId == _memberId) return;
                Member to = NetState.Find(_state, memberId);
                if (to == null || PeerOf(memberId) == null || string.IsNullOrEmpty(to.Ip)) return;
                _log.Write("Đưa phòng cho " + memberId + ".");
                WBye b = new WBye();
                b.code = "handover"; b.next = memberId;
                byte[] f = Wire.Json(Wire.Bye, b);
                foreach (NetPeer p in new List<NetPeer>(_peers.Values)) p.SendCtl(f, true);
                string ip = to.Ip; int port = PortOf(memberId);
                ClearHostTables();
                _disc.SetAnnounce(null); _disc.SendGone(_state.RoomId);          // others drop our address at once, the new host tells them his own
                StartRecovery(ip, port, true, null, null, 0);
            }
        }

        /// <summary>Under the lock: stop hosting, send the members to the other host, go there as a member.</summary>
        void Yield(string ip, int port)
        {
            if (_mode != Mode.Host) return;
            WBye b = new WBye();
            b.code = "moved"; b.ip = ip; b.port = port;
            byte[] f = Wire.Json(Wire.Bye, b);
            foreach (NetPeer p in _peers.Values) p.SendCtl(f, true);
            ClearHostTables();
            _disc.SetAnnounce(null);
            StartRecovery(ip, port, true, null, null, 0);
        }
    }
}
