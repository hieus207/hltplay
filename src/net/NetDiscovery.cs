// NetDiscovery.cs : the room search over UDP.
//
// Two sockets: "listen" on 0.0.0.0:<discovery port> (shared with other copies on this PC) hears questions and announcements that were
// broadcast; "send" is bound to the chosen adapter with a free port, so that a broadcast leaves on that adapter, and gets the answers.
// A searcher asks by broadcast (255.255.255.255 and the broadcast address of the adapter's network, e.g. 26.255.255.255 for Radmin)
// and asks every known address directly (needed for Tailscale, which carries no broadcast). A host answers the asker directly and
// also announces its room by broadcast.
// Every question and announcement also goes to a multicast group (RoomOptions.MulticastGroup, TTL 1) on the chosen adapter: the
// ZeroTier group network that comes with the client drops IPv4 broadcast but carries multicast. A room heard twice is one entry
// (rooms are kept by room id).
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace DeCheLan.Net
{
    internal sealed class NetDiscovery
    {
        sealed class Entry { public RoomInfo Info; public long SeenMs; public int Term, Seat, N; }
        sealed class Asker { public IPEndPoint Ep; public long SeenMs; }

        readonly object _l = new object();
        readonly RoomOptions _o;
        readonly NetLog _log;
        readonly Func<bool> _frozen;
        readonly Dictionary<string, Entry> _rooms = new Dictionary<string, Entry>();
        readonly Dictionary<string, Asker> _askers = new Dictionary<string, Asker>();
        readonly List<IPEndPoint> _probes = new List<IPEndPoint>(), _heard = new List<IPEndPoint>();      // _heard: the part of _probes that others told us, the first to make room
        Socket _listen, _send;
        /// <summary>Another network of this PC. The rooms on it are asked for with a socket of its own; a room is never announced there.</summary>
        sealed class Ear { public string Ip, Mask; public Socket S; public List<IPEndPoint> To; }
        List<Ear> _ears = new List<Ear>(); bool _earsOn = true;
        string _bindIp, _mask;
        List<IPEndPoint> _broadcast = new List<IPEndPoint>();
        volatile WDisc _lastOwn;                // the last entry of our own: its echo may still come in after the room was given away
        volatile WDisc _announce;               // set while this client hosts a room
        string _hiddenRoomId;                   // the room this client is in: not shown in its own list
        bool _searching;
        bool _annDirty;
        long _lastQueryMs, _lastAnnounceMs;
        bool _closed;
        bool _started;

        public Action RoomsChanged;                             // called outside of the lock
        public Action<string, int, WDisc> RivalSeen;            // another host announces the room this client hosts

        public readonly NetPeople People;

        public NetDiscovery(RoomOptions o, NetLog log, Func<bool> frozen)
        {
            _o = o; _log = log; _frozen = frozen;
            People = new NetPeople(o.DiscoveryPort, SendPeople, delegate(string ip) { lock (_l) return NetAdapters.SameNetwork(_bindIp, _mask, ip); });
            foreach (string p in o.ProbeAddresses) AddProbe(p);
            LoadKnown();
            People.Met = delegate(string ip, bool heard) { if (heard) Met(ip); else lock (_l) if (_probes.Count < 60) AddProbe(ip, true); };
        }

        // ---- everybody ever met, kept in a file: "ip<TAB>last day". The address of a PC in the group network never changes.
        // Anybody on the network can send us addresses: the list is full at KnownMax, and the file is written at most every KnownEveryMs.
        internal const int KnownMax = 200; const int KnownEveryMs = 30000;
        readonly Dictionary<string, string> _known = new Dictionary<string, string>();
        readonly object _file = new object();
        bool _knownDirty; long _knownMs = -KnownEveryMs;

        void LoadKnown()
        {
            if (_o.KnownFile == null || !File.Exists(_o.KnownFile)) return;
            try
            {
                List<KeyValuePair<string, string>> l = new List<KeyValuePair<string, string>>(); string ip; int port;
                foreach (string line in File.ReadAllLines(_o.KnownFile))
                {
                    string[] f = line.Split('\t');
                    if (NetUtil.ParseEndpoint(f[0], _o.DiscoveryPort, out ip, out port)) l.Add(new KeyValuePair<string, string>(f[0], f.Length > 1 ? f[1] : ""));
                }
                l.Sort(delegate(KeyValuePair<string, string> a, KeyValuePair<string, string> b) { return string.CompareOrdinal(b.Value, a.Value); });
                for (int i = 0; i < l.Count && i < 50; i++) { _known[l[i].Key] = l[i].Value; AddProbe(l[i].Key); }
                _log.Write("Tìm phòng: hỏi thẳng " + _known.Count + " địa chỉ từng gặp.");
            }
            catch (Exception e) { _log.Write("Tìm phòng: không đọc được danh sách địa chỉ từng gặp: " + e.Message); }
        }

        /// <summary>Somebody with this client is (or was just) at this address.</summary>
        public void Met(string ip)
        {
            string day = DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), had; IPAddress a;
            if (!NetUtil.ParseIp(ip, out a)) return;
            AddProbe(ip, true);
            lock (_l)
            {
                if (_o.KnownFile == null || ip == _bindIp || (_known.TryGetValue(ip, out had) && had == day)) return;
                if (_known.Count >= KnownMax && !_known.ContainsKey(ip)) return;
                _known[ip] = day; _knownDirty = true;
            }
        }

        void SaveKnown(long now, bool end)
        {
            lock (_file)
            {
                List<string> lines = new List<string>();
                lock (_l)
                {
                    if (!_knownDirty || (!end && now - _knownMs < KnownEveryMs)) return;
                    _knownDirty = false; _knownMs = now;
                    foreach (KeyValuePair<string, string> k in _known) lines.Add(k.Key + "\t" + k.Value);
                }
                try { File.WriteAllLines(_o.KnownFile, lines.ToArray()); } catch (Exception e) { _log.Noise("Tìm phòng: không ghi được danh sách địa chỉ từng gặp: " + e.Message); }
            }
        }

        void SendPeople(WDisc d, IPEndPoint to)
        {
            byte[] b = Wire.Datagram(d); Socket s; List<IPEndPoint> all; lock (_l) { s = _send; all = new List<IPEndPoint>(_broadcast); all.AddRange(_probes); }
            if (to != null) SendTo(s, b, to); else foreach (IPEndPoint ep in all) SendTo(s, b, ep);
        }

        public bool Started { get { lock (_l) return _started; } }

        public void AddProbe(string address) { AddProbe(address, false); }

        /// <summary>An address that was only heard never pushes out one that the player gave or that was met on an earlier day.</summary>
        void AddProbe(string address, bool heard)
        {
            string ip; int port;
            if (!NetUtil.ParseEndpoint(address, _o.DiscoveryPort, out ip, out port)) return;
            IPEndPoint ep = new IPEndPoint(IPAddress.Parse(ip), port);
            lock (_l)
            {
                if (_probes.Contains(ep)) { if (!heard) _heard.Remove(ep); return; }
                if (_probes.Count >= 64)
                {
                    if (_heard.Count > 0) { _probes.Remove(_heard[0]); _heard.RemoveAt(0); }
                    else if (heard) return;
                    else _probes.RemoveAt(0);
                }
                _probes.Add(ep); if (heard) _heard.Add(ep);
            }
        }

        /// <summary>(Re)opens the sockets for the adapter with this address. null or "" = whatever Windows chooses.</summary>
        public void Rebind(string bindIp)
        {
            Socket oldListen, oldSend, listen = null, send = null;
            string mask = NetAdapters.MaskFor(bindIp);
            List<IPEndPoint> bc = new List<IPEndPoint>();
            bc.Add(new IPEndPoint(IPAddress.Broadcast, _o.DiscoveryPort));
            string directed = NetAdapters.BroadcastOf(bindIp, mask);
            if (directed != null) bc.Add(new IPEndPoint(IPAddress.Parse(directed), _o.DiscoveryPort));
            IPAddress local = IPAddress.Any, parsedLocal, group = null, parsedGroup;
            if (NetUtil.ParseIp(bindIp, out parsedLocal)) local = parsedLocal;
            if (NetUtil.ParseIp(_o.MulticastGroup, out parsedGroup) && parsedGroup.GetAddressBytes()[0] >= 224 && parsedGroup.GetAddressBytes()[0] <= 239) group = parsedGroup;
            bool multicast = false, moved;

            try
            {
                listen = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                listen.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                NoConnReset(listen);
                for (int i = 0; ; i++)
                {
                    int port = _o.DiscoveryPort + i * SpareStep;
                    try { listen.Bind(new IPEndPoint(IPAddress.Any, port)); if (i > 0) _log.Write("Tìm phòng: nghe ở cổng dự phòng " + port + "."); break; }
                    catch (SocketException e) { if (i == Ports - 1) throw; _log.Write("Tìm phòng: cổng UDP " + port + " đang bị chương trình khác giữ (" + NetPeer.Describe(e) + ")."); }
                }
                if (group != null)
                {
                    try { listen.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership, new MulticastOption(group, local)); multicast = true; }
                    catch (Exception e) { _log.Write("Tìm phòng: không vào được nhóm multicast " + group + " (" + NetPeer.Describe(e) + "), chỉ dùng broadcast."); }
                }
            }
            catch (Exception e)
            {
                NetUtil.CloseQuietly(listen);
                listen = null;
                _log.Write("Tìm phòng: không mở được cổng UDP " + _o.DiscoveryPort + " (" + NetPeer.Describe(e) + "). Vẫn hỏi được phòng, nhưng không nghe được thông báo phát chung.");
            }
            try
            {
                send = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                send.EnableBroadcast = true;
                NoConnReset(send);
                try { send.Bind(new IPEndPoint(local, 0)); }
                catch (SocketException)
                {
                    _log.Write("Tìm phòng: máy này không còn địa chỉ " + bindIp + ", dùng mạng mặc định của Windows.");
                    send.Bind(new IPEndPoint(IPAddress.Any, 0));
                    local = IPAddress.Any;
                }
                if (group != null)
                {
                    try
                    {
                        if (!local.Equals(IPAddress.Any)) send.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, local.GetAddressBytes());
                        send.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 1);
                        send.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastLoopback, true);
                        bc.Add(new IPEndPoint(group, _o.DiscoveryPort));
                    }
                    catch (Exception e) { _log.Write("Tìm phòng: không đặt được multicast cho cổng gửi (" + NetPeer.Describe(e) + "), chỉ dùng broadcast."); }
                }
            }
            catch (Exception e)
            {
                NetUtil.CloseQuietly(send);
                send = null;
                _log.Write("Tìm phòng: không mở được cổng gửi UDP (" + NetPeer.Describe(e) + "). Danh sách phòng sẽ trống; vẫn vào phòng bằng địa chỉ được.");
            }

            lock (_l)
            {
                if (_closed) { NetUtil.CloseQuietly(listen); NetUtil.CloseQuietly(send); return; }
                moved = _started && _bindIp != bindIp; oldListen = _listen; oldSend = _send;
                _listen = listen; _send = send;
                _bindIp = bindIp; _mask = mask; _broadcast = bc;
                _started = true;
                _lastQueryMs = 0; _lastAnnounceMs = 0;
            }
            if (moved) People.Forget();
            NetUtil.CloseQuietly(oldListen);
            NetUtil.CloseQuietly(oldSend);
            if (listen != null) { Socket s = listen; NetUtil.StartThread("udp-listen", delegate { ReceiveLoop(s); }); }
            if (send != null) { Socket s = send; NetUtil.StartThread("udp-send", delegate { ReceiveLoop(s); }); }
            _log.Write("Tìm phòng: dùng địa chỉ " + (string.IsNullOrEmpty(bindIp) ? "(mặc định)" : bindIp) + ", mặt nạ " + (mask ?? "?")
                       + ", phát tới " + (directed ?? "255.255.255.255") + (multicast ? " và nhóm " + group : "") + " cổng " + _o.DiscoveryPort + ".");
        }

        public void SetNets(List<string> others, bool search)
        {
            List<Ear> now = new List<Ear>(), old; bool changed = false;
            foreach (string ip in others)
            {
                IPAddress a; if (now.Count >= 8 || !NetUtil.ParseIp(ip, out a)) continue;
                Ear e = new Ear { Ip = a.ToString(), Mask = NetAdapters.MaskFor(ip) }; now.Add(e); if (!search) continue;
                try
                {
                    e.S = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp); e.S.EnableBroadcast = true; NoConnReset(e.S); e.S.Bind(new IPEndPoint(a, 0));
                    e.To = new List<IPEndPoint> { new IPEndPoint(IPAddress.Broadcast, _o.DiscoveryPort) };
                    string d = NetAdapters.BroadcastOf(e.Ip, e.Mask); if (d != null) e.To.Add(new IPEndPoint(IPAddress.Parse(d), _o.DiscoveryPort));
                }
                catch (Exception x) { NetUtil.CloseQuietly(e.S); e.S = null; _log.Write("Tìm phòng: không hỏi được trên mạng " + ip + " (" + NetPeer.Describe(x) + ")."); }
            }
            lock (_l)
            {
                old = _ears; if (_closed) { old = now; now = new List<Ear>(); }
                _ears = now; _earsOn = search; _lastQueryMs = 0;
                foreach (string id in new List<string>(_rooms.Keys)) if (Foreign(_rooms[id].Info.HostIp)) { _rooms.Remove(id); changed = true; }
            }
            foreach (Ear e in old) NetUtil.CloseQuietly(e.S);
            foreach (Ear e in now) if (e.S != null) { Socket s = e.S; NetUtil.StartThread("udp-ear", delegate { ReceiveLoop(s); }); }
            if (changed) Fire();
        }

        /// <summary>Only one network was asked for and this address is on another one. Inside the lock.</summary>
        bool Foreign(string ip)
        {
            if (_earsOn || NetAdapters.SameNetwork(_bindIp, _mask, ip)) return false;
            foreach (Ear e in _ears) if (NetAdapters.SameNetwork(e.Ip, e.Mask, ip)) return true;
            return false;
        }

        // Windows reports "port unreachable" answers to earlier sends as an error of the next receive; switch that off.
        static void NoConnReset(Socket s)
        {
            try { s.IOControl(unchecked((int)0x9800000C), new byte[] { 0, 0, 0, 0 }, null); } catch (Exception) { }
        }

        public void Close()
        {
            Socket a, b; List<Ear> ears;
            lock (_l) { _closed = true; a = _listen; b = _send; ears = _ears; _listen = null; _send = null; _ears = new List<Ear>(); }
            foreach (Ear e in ears) NetUtil.CloseQuietly(e.S);
            NetUtil.CloseQuietly(a);
            NetUtil.CloseQuietly(b);
            SaveKnown(0, true);
        }

        internal int[] Counts() { lock (_l) return new int[] { _known.Count, _probes.Count }; }         // for the tests
        internal bool Asks(string address) { lock (_l) foreach (IPEndPoint e in _probes) if (e.Address.ToString() == address) return true; return false; }

        public void SetSearching(bool on)
        {
            lock (_l)
            {
                if (on && !_searching) _lastQueryMs = 0;
                _searching = on;
            }
        }

        public void SetHiddenRoom(string roomId) { lock (_l) _hiddenRoomId = roomId; }

        /// <summary>The entry of the room this client hosts; null when it hosts none.</summary>
        public void SetAnnounce(WDisc a)
        {
            lock (_l) { _announce = a; _annDirty = true; if (a != null) _lastOwn = a; }
        }

        public void QueryNow() { lock (_l) _lastQueryMs = 0; }

        public List<RoomInfo> Snapshot()
        {
            List<RoomInfo> list = new List<RoomInfo>();
            lock (_l)
            {
                foreach (Entry e in _rooms.Values)
                    if (e.Info.RoomId != _hiddenRoomId) list.Add(NetClone.Deep(e.Info));
            }
            list.Sort(delegate(RoomInfo x, RoomInfo y)
            {
                int c = string.Compare(x.Name, y.Name, StringComparison.CurrentCultureIgnoreCase);
                return c != 0 ? c : string.CompareOrdinal(x.RoomId, y.RoomId);
            });
            return list;
        }

        public RoomInfo Find(string roomId)
        {
            lock (_l)
            {
                Entry e;
                return roomId != null && _rooms.TryGetValue(roomId, out e) ? NetClone.Deep(e.Info) : null;
            }
        }

        public void Forget(string roomId)
        {
            lock (_l) { if (roomId != null) _rooms.Remove(roomId); }
        }

        /// <summary>Tells everybody that the room is closed, so that it leaves their lists at once.</summary>
        public void SendGone(string roomId)
        {
            WDisc g = new WDisc();
            g.t = "g"; g.proto = Wire.Proto; g.roomId = roomId;
            byte[] d = Wire.Datagram(g);
            List<IPEndPoint> to = new List<IPEndPoint>();
            Socket s;
            lock (_l)
            {
                s = _send;
                to.AddRange(_broadcast);
                foreach (Asker a in _askers.Values) to.Add(a.Ep);
            }
            foreach (IPEndPoint ep in to) SendTo(s, d, ep);
        }

        public void Tick(long now)
        {
            bool changed = false;
            byte[] query = null, announce = null;
            List<IPEndPoint> queryTo = null, announceTo = null; List<Ear> ears = null;
            Socket s; List<string> there = People.Addresses();
            lock (_l)
            {
                if (_closed || !_started) return;
                s = _send;
                List<string> dead = null;
                foreach (KeyValuePair<string, Entry> kv in _rooms)
                    if (now - kv.Value.SeenMs > _o.RoomTtlMs) { if (dead == null) dead = new List<string>(); dead.Add(kv.Key); }
                if (dead != null)
                {
                    foreach (string id in dead) { if (id != _hiddenRoomId) changed = true; _rooms.Remove(id); }
                }
                List<string> oldAskers = null;
                foreach (KeyValuePair<string, Asker> kv in _askers)
                    if (now - kv.Value.SeenMs > _o.RoomTtlMs + _o.QueryMs) { if (oldAskers == null) oldAskers = new List<string>(); oldAskers.Add(kv.Key); }
                if (oldAskers != null) foreach (string k in oldAskers) _askers.Remove(k);

                if (_searching && now - _lastQueryMs >= _o.QueryMs)
                {
                    _lastQueryMs = now;
                    WDisc q = new WDisc();
                    q.t = "q"; q.proto = Wire.Proto; q.n = now;
                    query = Wire.Datagram(q);
                    queryTo = new List<IPEndPoint>(_broadcast);
                    queryTo.AddRange(_probes); IPAddress ta;
                    foreach (string ip in there) if (queryTo.Count < 120 && NetUtil.ParseIp(ip, out ta)) { IPEndPoint ep = new IPEndPoint(ta, _o.DiscoveryPort); if (!queryTo.Contains(ep)) queryTo.Add(ep); }
                    if (_hiddenRoomId == null) ears = _ears;         // not while we are in a room
                }
                WDisc ann = _announce;
                if (ann != null && (now - _lastAnnounceMs >= _o.AnnounceMs || (_annDirty && now - _lastAnnounceMs >= 300)))
                {
                    _lastAnnounceMs = now;
                    _annDirty = false;
                    announce = Wire.Datagram(ann);
                    announceTo = new List<IPEndPoint>(_broadcast);
                    foreach (Asker a in _askers.Values) announceTo.Add(a.Ep);
                }
            }
            if (query != null) foreach (IPEndPoint ep in queryTo) SendTo(s, query, ep);
            if (ears != null) foreach (Ear e in ears) if (e.S != null) foreach (IPEndPoint ep in e.To) SendTo(e.S, query, ep);
            if (announce != null) foreach (IPEndPoint ep in announceTo) SendTo(s, announce, ep);
            if (changed) Fire();
            People.Tick(now);
            SaveKnown(now, false);
        }

        void Fire()
        {
            Action h = RoomsChanged;
            if (h != null) h();
        }

        // 47801, 47814, 47827: a client listens on the first one that no other program holds; everything for the search port is sent to all of them
        const int Ports = 3, SpareStep = 13;

        void SendTo(Socket s, byte[] data, IPEndPoint ep)
        {
            if (s == null) return;
            if (ep.Port == _o.DiscoveryPort) for (int i = 1; i < Ports; i++) SendTo(s, data, new IPEndPoint(ep.Address, ep.Port + i * SpareStep));
            try { s.SendTo(data, ep); }
            catch (ObjectDisposedException) { }
            catch (Exception e) { _log.Noise("Tìm phòng: không gửi được tới " + ep + " (" + NetPeer.Describe(e) + ")."); }
        }

        void ReceiveLoop(Socket s)
        {
            byte[] buf = new byte[Wire.MaxDatagram + 1];
            while (true)
            {
                int n;
                EndPoint from = new IPEndPoint(IPAddress.Any, 0);
                try { n = s.ReceiveFrom(buf, ref from); }
                catch (ObjectDisposedException) { return; }
                catch (SocketException e)
                {
                    if (e.SocketErrorCode == SocketError.MessageSize || e.SocketErrorCode == SocketError.ConnectionReset) continue;
                    bool mine;
                    lock (_l) mine = !_closed && (s == _listen || s == _send || _ears.Exists(delegate(Ear x) { return x.S == s; }));
                    if (!mine) return;
                    Thread.Sleep(50);
                    continue;
                }
                catch (Exception) { return; }
                while (_frozen != null && _frozen()) Thread.Sleep(20);
                try { Handle(s, buf, n, (IPEndPoint)from); }
                catch (NetProtocolException) { _log.Noise("Tìm phòng: bỏ một gói lạ từ " + from + "."); }
                catch (Exception e) { _log.Noise("Tìm phòng: lỗi khi đọc gói từ " + from + ": " + e.GetType().Name + " " + e.Message); }
            }
        }

        void Handle(Socket s, byte[] buf, int n, IPEndPoint from)
        {
            if (n < 6 || n > Wire.MaxDatagram) return;
            for (int i = 0; i < 4; i++) if (buf[i] != Wire.UdpMagic[i]) return;
            WDisc m = NetJson.Parse<WDisc>(buf, 4, n - 4);
            if (m.t == null) return;
            long now = NetUtil.Ms;
            string fromIp = from.Address.ToString();

            if (m.t == "p" || m.t == "i" || m.t == "j") { People.Handle(m, from, now); return; }

            if (m.t == "q")
            {
                WDisc ann = _announce;
                if (ann == null) return;
                Socket send;
                lock (_l)
                {
                    if (!NetAdapters.SameNetwork(_bindIp, _mask, fromIp)) return;     // asked over an adapter the room is not played on
                    send = _send;
                    string key = from.ToString();
                    Asker a;
                    if (!_askers.TryGetValue(key, out a))
                    {
                        if (_askers.Count >= 256) return;
                        a = new Asker(); a.Ep = from;
                        _askers[key] = a;
                    }
                    a.SeenMs = now;
                }
                WDisc r = new WDisc();
                r.t = "r"; r.proto = ann.proto; r.n = m.n; r.roomId = ann.roomId; r.room = ann.room; r.term = ann.term; r.seat = ann.seat; r.n2 = ann.n2;
                SendTo(send, Wire.Datagram(r), from);
                return;
            }

            if (m.t == "g")
            {
                bool gone = false;
                lock (_l)
                {
                    Entry e;
                    if (m.roomId != null && _rooms.TryGetValue(m.roomId, out e) && e.Info.HostIp == fromIp)
                    {
                        _rooms.Remove(m.roomId);
                        gone = m.roomId != _hiddenRoomId;
                    }
                }
                if (gone) Fire();
                return;
            }

            if (m.t != "r" && m.t != "a") return;
            RoomInfo info = m.room;
            if (info == null || !NetUtil.ValidId(info.RoomId) || info.Port < 1 || info.Port > 65535) return;
            info.Name = NetUtil.OneLine(info.Name, 40, "Phòng");
            info.HostName = NetUtil.OneLine(info.HostName, 32, "?");
            info.DataGroup = NetUtil.OneLine(info.DataGroup, 32, "");
            info.HostIp = fromIp;
            if (info.Players < 0) info.Players = 0;
            if (info.MaxPlayers < 1 || info.MaxPlayers > 64) info.MaxPlayers = 8;
            int ping = -1;
            if (m.t == "r" && m.n > 0 && now - m.n >= 0 && now - m.n < 10000) ping = (int)(now - m.n);

            WDisc own = _announce, was = _lastOwn;
            if (was != null && was.roomId == info.RoomId && was.term == m.term && was.seat == m.seat) return;       // a new host always has a later term
            if (own != null && own.roomId == info.RoomId)
            {
                // either the echo of the own broadcast, or a second host of the same room
                if (m.seat != own.seat || m.term != own.term)
                {
                    Action<string, int, WDisc> h = RivalSeen;
                    if (h != null) h(fromIp, info.Port, m);
                }
                return;
            }

            bool changed = false;
            lock (_l)
            {
                Entry e; if (Foreign(fromIp)) return;
                if (!_rooms.TryGetValue(info.RoomId, out e))
                {
                    if (_rooms.Count >= 200) return;
                    e = new Entry();
                    info.PingMs = ping;
                    e.Info = info;
                    _rooms[info.RoomId] = e;
                    changed = true;
                }
                else
                {
                    if (e.Info.HostIp != fromIp || e.Info.Port != info.Port)
                    {
                        // two hosts announce the same room for a moment (after a takeover): keep the one that wins
                        bool newWins = Wins(m.n2, m.term, m.seat, e.N, e.Term, e.Seat);
                        if (!newWins && now - e.SeenMs < _o.RoomTtlMs / 2) return;
                    }
                    int oldPing = e.Info.PingMs;
                    info.PingMs = ping >= 0 ? ping : oldPing;
                    if (Sig(e.Info) != Sig(info) || (oldPing < 0) != (info.PingMs < 0) || Math.Abs(oldPing - info.PingMs) >= 10) changed = true;
                    e.Info = info;
                }
                e.SeenMs = now; e.Term = m.term; e.Seat = m.seat; e.N = m.n2;
                if (info.RoomId == _hiddenRoomId) changed = false;
            }
            if (changed) Fire();
        }

        static string Sig(RoomInfo r)
        {
            return r.RoomId + "|" + r.Name + "|" + r.HostName + "|" + r.HostIp + "|" + r.DataGroup + "|" + r.Port + "|" + r.Players + "|" + r.MaxPlayers
                   + "|" + (int)r.Phase + "|" + (int)r.Mode + "|" + (int)r.HostKind;
        }

        /// <summary>Which of two hosts of the same room keeps it: the one that has members, then the later generation, then the lower seat.</summary>
        public static bool Wins(int nA, int termA, int seatA, int nB, int termB, int seatB)
        {
            if ((nA > 0) != (nB > 0)) return nA > 0;
            if (termA != termB) return termA > termB;
            return seatA < seatB;
        }
    }
}
