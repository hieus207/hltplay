// RoomMember.cs : what a member does: join, follow the state of the host, find the room again when the host is lost,
// and take the room over when it is this client's turn.
//
// Host lost without a goodbye:
//   1. try the same host again for HostGraceMs (a host that was only slow is back in that time);
//   2. the online members by seat are the candidates. Ask the first one: it lets us in (it took over), says "wait" (still in step 1),
//      or sends us on. A candidate that does not answer is skipped after ElectPatienceMs. When this client is the first one left,
//      it takes over: same RoomId, same seats, generation + 1;
//   3. a candidate that is still happily connected to the old host tells us so: then only our own way to the host is broken and we
//      never take over, we keep trying until TakeoverLimitMs.
using System;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Threading;
using DeCheLan.Net;

namespace DeCheLan
{
    public sealed partial class RoomService
    {
        const int LJoined = 0, LRefused = 1, LNoListener = 2, LTimeout = 3, LCancelled = 4, LBad = 5;
        sealed class LinkTry { public int R; public string Code, Text, Ip; public int Port; }

        NetPeer _link;                          // connection to the room host
        string _hostIp;
        int _hostPort;
        Member _mine;                           // own record with changes the host has not confirmed yet; null = none
        Member _joinMe;                         // record given to JoinRoom
        int _meN, _meAck;                       // number of the last own-record message sent / confirmed
        bool _resyncAsked;
        WBye _bye;                              // goodbye of the host, read just before the connection ends

        bool AliveLocked(int ep) { return !_disposed && _epoch == ep; }

        // ------------------------------------------------------------------ frames from the host
        void OnLinkFrame(NetPeer p, byte type, byte[] d)
        {
            switch (type)
            {
                case Wire.Ping: p.SendCtl(Wire.Frame(Wire.Pong, d)); break;
                case Wire.Pong: break;
                case Wire.Delta:
                {
                    WDelta x = NetJson.Parse<WDelta>(d);
                    lock (_l) if (p == _link) ApplyDelta(x);
                    break;
                }
                case Wire.Full:
                {
                    WWelcome w = NetJson.Parse<WWelcome>(d);
                    lock (_l) if (p == _link && GoodState(w)) { TakeState(w); PostRoomChanged(); }
                    break;
                }
                case Wire.Msg:
                {
                    WMsg m = NetJson.Parse<WMsg>(d);
                    string kind = NetUtil.OneLine(m.kind, Wire.MaxKind, null);
                    if (kind == null || (m.body != null && m.body.Length > Wire.MaxBody)) break;
                    lock (_l) if (p == _link) PostMessage(NetUtil.ValidId(m.from) ? m.from : null, kind, m.body);
                    break;
                }
                case Wire.Bye:
                {
                    WBye b = NetJson.Parse<WBye>(d);
                    lock (_l) if (p == _link) _bye = b;
                    p.Close("chủ phòng báo: " + NetLog.Clean(b.code, 20));
                    break;
                }
                case Wire.FileBegin: OnFileBegin(p, NetJson.Parse<WFileBegin>(d)); break;
                case Wire.FileChunk: OnFileChunk(p, d); break;
                case Wire.FileEnd: OnFileEnd(p, NetJson.Parse<WFileEnd>(d).x); break;
                case Wire.FileAbort: OnFileAbort(p, NetJson.Parse<WFileEnd>(d).x); break;
                case Wire.FileNak:
                {
                    WFileNak n = NetJson.Parse<WFileNak>(d);
                    lock (_l) if (p == _link) PostMessage(NetUtil.ValidId(n.by) ? n.by : null, FileFailedKind, NetUtil.OneLine(n.fid, Wire.MaxFileId, ""));
                    break;
                }
                default: _log.Noise("Bỏ gói loại " + type + " không biết từ chủ phòng."); break;
            }
        }

        bool GoodState(WWelcome w)
        {
            return w.state != null && NetUtil.ValidId(w.state.RoomId) && NetUtil.ValidId(w.state.HostId) && NetState.IndexOf(w.state, _memberId) >= 0;
        }

        void TakeState(WWelcome w)
        {
            _state = w.state;
            NetState.StripPaths(_state);
            NetState.SortBySeat(_state);
            if (w.term > 0) _term = w.term;
            _ports.Clear();
            foreach (WPort x in w.ports) if (x != null && NetUtil.ValidId(x.id) && x.port >= 1 && x.port <= 65535) _ports[x.id] = x.port;
            _meAck = w.ack;
            if (_meAck >= _meN) _mine = null;
            _resyncAsked = false;
            foreach (Member m in _state.Members) if (m.Id != _memberId) _disc.AddProbe(m.Ip);
        }

        void ApplyDelta(WDelta d)
        {
            if (_state == null || _mode != Mode.Member) return;
            bool bad = d.b != _state.Version;
            if (!bad) foreach (WMem wm in d.mem) if (wm.a == null && NetState.IndexOf(_state, wm.id) < 0) bad = true;
            if (bad)
            {
                // a change was missed: ask for the whole state once
                if (!_resyncAsked)
                {
                    _resyncAsked = true;
                    _log.Write("Trạng thái phòng lệch (đang có bản " + _state.Version + ", nhận thay đổi từ bản " + d.b + "): xin lại toàn bộ.");
                    _link.SendCtl(Wire.Frame(Wire.Resync, null));
                }
                return;
            }
            if (d.head != null) NetClone.CopyFields(d.head, _state, "Members", "Chat", "Version");
            foreach (WMem wm in d.mem)
            {
                if (!NetUtil.ValidId(wm.id)) continue;
                int i = NetState.IndexOf(_state, wm.id);
                if (wm.a != null)
                {
                    wm.a.Id = wm.id;
                    if (wm.a.Status == null) wm.a.Status = new MemberStatus();
                    wm.a.Status.Saves = i >= 0 ? _state.Members[i].Status.Saves : new List<SaveInfo>();
                    if (i >= 0) _state.Members[i] = wm.a;
                    else { _state.Members.Add(wm.a); i = _state.Members.Count - 1; if (wm.id != _memberId) _disc.AddProbe(wm.a.Ip); }
                }
                if (wm.hs) _state.Members[i].Status.Saves = wm.s ?? new List<SaveInfo>();
                if (wm.port >= 1 && wm.port <= 65535) _ports[wm.id] = wm.port;
                if (wm.id == _memberId) _meAck = wm.ack;
            }
            foreach (string id in d.del)
            {
                int i = NetState.IndexOf(_state, id);
                if (i >= 0) _state.Members.RemoveAt(i);
                _ports.Remove(id);
            }
            if (d.chatDrop > 0) _state.Chat.RemoveRange(0, Math.Min(d.chatDrop, _state.Chat.Count));
            _state.Chat.AddRange(d.chatAdd);
            while (_state.Chat.Count > 100) _state.Chat.RemoveAt(0);
            NetState.StripPaths(_state);
            NetState.SortBySeat(_state);
            _state.Version = d.v;
            if (d.term > _term) _term = d.term;
            if (_meAck >= _meN) _mine = null;
            PostRoomChanged();
        }

        // ------------------------------------------------------------------ joining
        byte[] HelloFrame(bool fresh)
        {
            WHello h = new WHello();
            h.app = Wire.App; h.proto = _proto; h.min = _minProto; h.id = _memberId; h.port = _listenPort;
            if (fresh || _state == null) h.me = _joinMe;
            else
            {
                h.me = _mine ?? NetState.Find(_state, _memberId) ?? _joinMe;
                h.roomId = _state.RoomId; h.term = _term;
            }
            return Wire.Json(Wire.Hello, h);
        }

        /// <summary>One attempt to become a member at ip:port. Blocks for at most the connect time plus the handshake time.</summary>
        LinkTry TryLink(int ep, string ip, int port, int connectMs, bool fresh)
        {
            LinkTry r = new LinkTry();
            byte[] hello;
            lock (_l)
            {
                if (!AliveLocked(ep)) { r.R = LCancelled; return r; }
                hello = HelloFrame(fresh);
            }
            bool refused;
            Socket s = NetPeer.Connect(ip, port, connectMs, out refused);
            if (s == null) { r.R = refused ? LNoListener : LTimeout; return r; }
            try
            {
                s.SendTimeout = _o.HandshakeTimeoutMs; s.ReceiveTimeout = _o.HandshakeTimeoutMs;
                NetPeer.WriteAll(s, hello);
                byte type;
                byte[] d = NetPeer.ReadFrame(s, Wire.MaxCtlFrame, out type);
                if (type == Wire.Refuse)
                {
                    WRefuse f = NetJson.Parse<WRefuse>(d);
                    NetUtil.CloseQuietly(s);
                    r.R = LRefused; r.Code = f.code ?? ""; r.Text = NetUtil.OneLine(f.text, 400, null); r.Ip = f.ip; r.Port = f.port;
                    if (r.Code == "redirect")
                    {
                        string rip; int rport;
                        if (!NetUtil.ParseEndpoint(f.ip, f.port, out rip, out rport)) { r.R = LBad; r.Text = "chỉ sang một địa chỉ sai"; }
                        else r.Ip = rip;
                    }
                    return r;
                }
                if (type != Wire.Welcome) throw new NetProtocolException("trả lời bằng gói loại " + type);
                WWelcome w = NetJson.Parse<WWelcome>(d);
                if (!GoodState(w)) throw new NetProtocolException("trạng thái phòng gửi về không dùng được");
                NetPeer p = new NetPeer(s, false, _o, IsFrozen);
                p.Authed = true; p.IsLink = true;
                lock (_l)
                {
                    if (!AliveLocked(ep)) { NetUtil.CloseQuietly(s); r.R = LCancelled; return r; }
                    _link = p; _hostIp = ip; _hostPort = port;
                    _mode = Mode.Member;
                    _meN = 0; _meAck = 0;
                    TakeState(w);
                    _mine = null; _joinMe = null; _bye = null;
                    _disc.SetHiddenRoom(_state.RoomId);
                    _disc.SetAnnounce(null);
                    foreach (object o in _outbox)
                    {
                        WMsg m = o as WMsg;
                        if (m != null) p.SendCtl(Wire.Json(Wire.Msg, m));
                        else { WChat c = new WChat(); c.text = (string)o; p.SendCtl(Wire.Json(Wire.Chat, c)); }
                    }
                    _outbox.Clear();
                    _all.Add(p);
                    p.Start(OnFrame, OnPeerClosed);
                    _log.Write("Đã vào phòng \"" + _state.RoomName + "\" (" + _state.RoomId + ") ở " + ip + ":" + port + ", bản " + _state.Version + ", đời chủ phòng " + _term + ".");
                    PostRoomChanged();
                }
                r.R = LJoined;
                return r;
            }
            catch (Exception e)
            {
                NetUtil.CloseQuietly(s);
                SocketException se = e as SocketException;
                r.R = se != null && se.SocketErrorCode == SocketError.TimedOut ? LTimeout : LBad;
                r.Text = e is NetProtocolException ? e.Message : NetPeer.Describe(e);
                return r;
            }
        }

        static bool FatalCode(string code)
        {
            return code == "full" || code == "sameid" || code == "old" || code == "hostold" || code == "badid" || code == "wrongnet";
        }

        void JoinLoop(int ep, string ip, int port)
        {
            long start = NetUtil.Ms;
            int hops = 0;
            string text;
            while (true)
            {
                LinkTry r = TryLink(ep, ip, port, _o.ConnectTimeoutMs, true);
                if (r.R == LJoined || r.R == LCancelled) return;
                if (r.R == LRefused && r.Code == "redirect" && ++hops <= 3) { ip = r.Ip; port = r.Port; continue; }
                if (r.R == LRefused && r.Code == "electing" && NetUtil.Ms - start < _o.ElectingRetryMs) { Thread.Sleep(400); continue; }
                if (r.R == LRefused) text = r.Text ?? ("Chủ phòng từ chối (" + r.Code + ").");
                else if (r.R == LNoListener) text = "Máy " + ip + " hiện không mở HLTPlay ở cổng " + port + ". Nhờ chủ phòng mở chương trình và tạo phòng, rồi thử lại.";
                else if (r.R == LTimeout) text = "Không kết nối được tới " + ip + ":" + port + ". Kiểm tra: hai máy đã vào cùng mạng LAN ảo chưa, địa chỉ có đúng không, tường lửa trên máy chủ phòng có chặn HLTPlay không.";
                else text = "Máy " + ip + ":" + port + " trả lời không đúng kiểu của HLTPlay (" + r.Text + "). Có thể đó là chương trình khác đang dùng cổng này.";
                break;
            }
            lock (_l)
            {
                if (!AliveLocked(ep)) return;
                ResetLocked();
                PostClosed(text);
            }
        }

        // ------------------------------------------------------------------ the host is lost
        /// <summary>Under the lock: the connection to the host ended.</summary>
        void LinkLost(NetPeer p, string reason)
        {
            if (_mode != Mode.Member || _state == null) return;
            WBye bye = _bye;
            _bye = null;
            string code = bye == null ? null : bye.code;
            _log.Write("Kết nối với chủ phòng đã đóng (" + reason + ")" + (code != null ? ", lời chào: " + NetLog.Clean(code, 20) : ", không có lời chào") + ".");
            if (code == "kick") { ResetLocked(); PostClosed("Chủ phòng đã mời bạn ra khỏi phòng."); return; }
            if (code == "closed") { ResetLocked(); PostClosed("Chủ phòng đã đóng phòng."); return; }
            if (code == "replaced")
            {
                ResetLocked();
                PostClosed("Mã người chơi của máy này vừa vào phòng từ một kết nối khác, nên kết nối này bị thay. Nếu bạn mở hai bản HLTPlay thì hãy đóng một bản.");
                return;
            }
            string oldHost = _state.HostId;
            string mip; int mport;
            if (code == "moved" && NetUtil.ParseEndpoint(bye.ip, bye.port, out mip, out mport)) { StartRecovery(mip, mport, true, null, null, 0); return; }
            if (code == "handover")
            {
                if (bye.next == _memberId) { BecomeHostLocked(null); return; }
                Member nx = NetState.Find(_state, bye.next);
                if (nx != null) { StartRecovery(nx.Ip, PortOf(nx.Id), true, null, null, 0); return; }
            }
            if (code == "hostleft")
            {
                int i = NetState.IndexOf(_state, oldHost);
                if (i >= 0) _state.Members.RemoveAt(i);
                _ports.Remove(oldHost);
                if (bye.next == _memberId)
                {
                    Member me = NetState.Find(_state, _memberId);
                    if (me != null && !_state.Members.Exists(delegate(Member m) { return m.Seat == 1; })) me.Seat = 1;
                    BecomeHostLocked(null);
                    return;
                }
                Member nx = NetState.Find(_state, bye.next);
                if (nx != null) StartRecovery(nx.Ip, PortOf(nx.Id), true, null, null, 0);
                else StartRecovery(null, 0, true, null, null, 0);
                return;
            }
            StartRecovery(null, 0, false, oldHost, _hostIp, _hostPort);
        }

        /// <summary>Under the lock. first = an address to go to at once; hostGone = do not try the old host again.</summary>
        void StartRecovery(string firstIp, int firstPort, bool hostGone, string oldHostId, string oldIp, int oldPort)
        {
            _mode = Mode.Recovering;
            int ep = ++_epoch;
            Member h = NetState.Find(_state, oldHostId);
            if (h != null && h.Online) h.Online = false;        // only in this client's copy, until the next host sends the real state
            PostRoomChanged();
            NetUtil.StartThread("recover", delegate
            {
                try { RecoverLoop(ep, firstIp, firstPort, hostGone, oldHostId, oldIp, oldPort); }
                catch (Exception e) { _log.Write("LỖI khi tìm lại phòng: " + e.GetType().Name + ": " + e.Message); }
            });
        }

        /// <summary>true = this recovery is over (inside the room again, cancelled, or the room said a final no).</summary>
        bool Done(int ep, LinkTry r)
        {
            if (r.R == LJoined || r.R == LCancelled) return true;
            if (r.R == LRefused && FatalCode(r.Code))
            {
                lock (_l)
                {
                    if (!AliveLocked(ep)) return true;
                    ResetLocked();
                    PostClosed(r.Text ?? ("Không vào lại được phòng (" + r.Code + ")."));
                }
                return true;
            }
            return false;
        }

        bool TryUntil(int ep, string ip, int port, long untilMs, out LinkTry r)
        {
            int noListener = 0;
            while (true)
            {
                r = TryLink(ep, ip, port, _o.ProbeTimeoutMs, false);
                if (Done(ep, r)) return true;
                if (r.R == LNoListener && ++noListener >= 2) return false;
                if (r.R == LRefused && r.Code != "electing") return false;
                if (NetUtil.Ms >= untilMs) return false;
                Thread.Sleep(250);
            }
        }

        List<Cand> Candidates(string oldHostId)
        {
            List<Cand> list = new List<Cand>();
            bool me = false;
            foreach (Member m in _state.Members)
            {
                if (m.Id == oldHostId) continue;
                if (m.Id == _memberId) me = true;
                else if (!m.Online || string.IsNullOrEmpty(m.Ip)) continue;
                Cand c = new Cand(); c.Id = m.Id; c.Ip = m.Ip; c.Port = PortOf(m.Id);
                list.Add(c);
            }
            if (!me) { Cand c = new Cand(); c.Id = _memberId; list.Add(c); }
            return list;
        }

        void RecoverLoop(int ep, string firstIp, int firstPort, bool hostGone, string oldHostId, string oldIp, int oldPort)
        {
            long start = NetUtil.Ms, limit = start + _o.TakeoverLimitMs;
            LinkTry r;
            if (firstIp != null && TryUntil(ep, firstIp, firstPort, start + _o.ElectPatienceMs, out r)) return;
            if (!hostGone && oldIp != null)
            {
                int noListener = 0;
                while (NetUtil.Ms - start < _o.HostGraceMs)
                {
                    r = TryLink(ep, oldIp, oldPort, _o.ProbeTimeoutMs, false);
                    if (Done(ep, r)) return;
                    if (r.R == LNoListener && ++noListener >= 2) break;         // the program of the host is gone, the PC is still there
                    if (r.R == LRefused && r.Code == "redirect")
                    {
                        if (TryUntil(ep, r.Ip, r.Port, NetUtil.Ms + _o.ProbeTimeoutMs * 2, out r)) return;
                        break;
                    }
                    if (r.R == LRefused && r.Code != "electing") break;         // it has no such room any more
                    Thread.Sleep(250);
                }
                _log.Write("Chủ phòng cũ không trở lại sau " + (NetUtil.Ms - start) + " ms: tìm chủ phòng mới.");
            }
            string altIp = null;
            int altPort = 0;
            while (NetUtil.Ms < limit)
            {
                List<Cand> cands;
                lock (_l)
                {
                    if (!AliveLocked(ep)) return;
                    cands = Candidates(oldHostId);
                }
                bool hostAlive = false;
                foreach (Cand c in cands)
                {
                    if (c.Id == _memberId)
                    {
                        lock (_l) if (AliveLocked(ep)) BecomeHostLocked(oldHostId);
                        return;
                    }
                    long patience = NetUtil.Ms + _o.ElectPatienceMs;
                    int noListener = 0;
                    bool skip = false;
                    while (!skip && NetUtil.Ms < patience)
                    {
                        r = TryLink(ep, c.Ip, c.Port, _o.ProbeTimeoutMs, false);
                        if (Done(ep, r)) return;
                        if (r.R == LNoListener) skip = ++noListener >= 2;
                        else if (r.R == LRefused && r.Code == "redirect")
                        {
                            // that member is with a host: either the new one, or the old one which only we have lost
                            LinkTry r2;
                            if (TryUntil(ep, r.Ip, r.Port, NetUtil.Ms + _o.ProbeTimeoutMs * 2, out r2)) return;
                            hostAlive = true; altIp = r.Ip; altPort = r.Port; skip = true;
                        }
                        else if (r.R == LRefused && r.Code != "electing") skip = true;
                        if (!skip) Thread.Sleep(250);
                    }
                    if (hostAlive) break;
                }
                if (hostAlive)
                {
                    r = TryLink(ep, altIp, altPort, _o.ConnectTimeoutMs, false);
                    if (Done(ep, r)) return;
                    Thread.Sleep(1000);
                }
            }
            lock (_l)
            {
                if (!AliveLocked(ep)) return;
                ResetLocked();
                PostClosed("Mất kết nối với phòng và không tìm lại được sau " + (_o.TakeoverLimitMs / 1000) + " giây. Kiểm tra mạng LAN ảo rồi vào lại phòng; phòng vẫn giữ chỗ của bạn.");
            }
        }

        /// <summary>Under the lock: this client is the room host from now on. oldHostId = host that was lost (stays in the list as offline), null = it left.</summary>
        void BecomeHostLocked(string oldHostId)
        {
            long now = NetUtil.Ms;
            Member old = NetState.Find(_state, oldHostId);
            _mode = Mode.Host; _epoch++; _term++;
            ClearHostTables();
            _link = null;
            _state.HostId = _memberId;
            string myNick = "?";
            foreach (Member m in _state.Members)
            {
                if (m.Id == _memberId)
                {
                    if (_mine != null) { m.Nickname = _mine.Nickname; m.Ready = _mine.Ready; m.Status = _mine.Status; }
                    m.Online = true; m.PingMs = 0;
                    myNick = m.Nickname;
                    continue;
                }
                m.PingMs = -1;
                if (m.Id == oldHostId) { m.Online = false; _offlineSince[m.Id] = now; }
                else if (m.Online) _expectUntil[m.Id] = now + _o.TakeoverWaitMs;
                else _offlineSince[m.Id] = now;
            }
            _mine = null; _meN = 0; _meAck = 0;
            _ports[_memberId] = _listenPort;
            _waitingSinceMs = now; _lastPhase = _state.Phase;
            _rivalDueMs = now + _o.RivalProbeMs;
            SystemChat(myNick + " giờ là chủ phòng" + (old != null ? " vì mất kết nối với " + old.Nickname : "") + ".");
            _log.Write("Nhận làm chủ phòng " + _state.RoomId + ", đời " + _term + (oldHostId != null ? ", thay " + oldHostId : "") + ".");
            Commit(null);
            List<object> box = new List<object>(_outbox);
            _outbox.Clear();
            foreach (object o in box)
            {
                WMsg m = o as WMsg;
                if (m != null) Route(m, _memberId); else HostChat(_memberId, (string)o);
            }
        }
    }
}
