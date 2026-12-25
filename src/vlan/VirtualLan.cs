// The virtual LAN that comes with the client: joins and leaves the group network of ZeroTier One and watches it.
// Installing and removing (elevated) is in VlanInstaller.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace DeCheLan
{
    /// <summary>Where things are on this PC; tests replace the functions.</summary>
    public sealed class VlanPlaces
    {
        public Func<string> InstalledVersion = VlanInstaller.InstalledVersion;      // null = not installed
        public Func<KeyValuePair<int, string>> Key = VlanInstaller.ReadKey;         // port and key of the control interface; Value null = none
        public Func<string, string> AdapterOfIp = VirtualLan.FindAdapter;           // name of the adapter that has this address; null = none yet
        public Func<bool> Protected = VlanInstaller.FirewallOn;                     // false = nothing shields this PC from the others in the group
        public int FastMs = 700, SlowMs = 4000, ConnectLimitMs = 120000,
                   SettleMs = 6000;                                 // the service tells the others about a new address at its next look at the adapters, every 5 s
    }

    public sealed class VirtualLan : IVirtualLan
    {
        readonly string _dir, _logFile; readonly VlanPlaces _at;
        readonly object _lock = new object(), _apiLock = new object();
        readonly AutoResetEvent _wake = new AutoResetEvent(false);
        readonly Thread _thread;
        volatile bool _end; volatile bool _installing;
        VlanState _state = new VlanState { Phase = VlanPhase.Unknown };
        string _want;                       // group code to be in, null = none
        int _wantSince, _addressSince; bool _hasAddress; string _lastLog;
        string _joinId; volatile bool _joining;     // network we sent the join for (once per Connect), and whether the service still works on it
        string _stateKey = "";
        // One change of the group from the order to Ready. It takes long on some PCs: the service runs PowerShell for each firewall rule (two when leaving,
        // two when joining, 13 to 21 s each on a PC with a slow virus scanner) and answers nobody meanwhile. So the window has to say where it stands.
        const int MoveLimitMs = 240000;
        DateTime _moveUtc; bool _moving, _moveLeaves, _settling;

        public VirtualLan(string profileDir, string logFile) : this(profileDir, logFile, null) { }
        public VirtualLan(string profileDir, string logFile, VlanPlaces places)
        {
            _dir = profileDir; _logFile = logFile; _at = places ?? new VlanPlaces();
            _thread = new Thread(Loop) { IsBackground = true, Name = "vlan" };
            _thread.Start();
        }

        public VlanState State { get { lock (_lock) return _state; } }
        public event Action Changed;

        public string NewGroupCode() { return GroupCode.New(); }
        public string NormalizeCode(string text) { return GroupCode.Normalize(text); }
        public void Refresh() { _wake.Set(); }

        public void Connect(string groupCode)
        {
            string code = GroupCode.Normalize(groupCode);
            VlanState now = null;
            lock (_lock)
            {
                bool other = code != _want;
                if (other || _state.Phase == VlanPhase.Failed) { _want = code; _wantSince = Environment.TickCount; if (!_joining) _joinId = null; }
                if (code != null && (other || _state.Phase == VlanPhase.Failed))
                {
                    string id = GroupCode.NetworkId(code);
                    _moving = true; _moveUtc = DateTime.UtcNow; _settling = false; _moveLeaves = Joined().Exists(delegate(string j) { return j != id; });
                    VlanPhase p = _state.Phase;                             // seen at once, the first look at the service can take a minute
                    if (p == VlanPhase.Ready || p == VlanPhase.Connecting || p == VlanPhase.NoGroup || p == VlanPhase.Failed || p == VlanPhase.ServiceDown) now = Steps(new VlanState { Phase = VlanPhase.Connecting, GroupCode = code, Product = _state.Product });
                }
                if (code == null) _moving = false;
            }
            Log(code == null ? "no group" : "group wanted");
            if (now != null) Publish(now);
            _wake.Set();
        }

        VlanState Steps(VlanState s)
        {
            string id = s.GroupCode == null ? null : GroupCode.NetworkId(s.GroupCode); List<string> joined = Joined();
            s.Step = joined.Exists(delegate(string j) { return j != id; }) ? VlanStep.Leave : _joining || !joined.Contains(id) ? VlanStep.Card : _settling ? VlanStep.Announce : VlanStep.Windows;
            s.Leaves = _moveLeaves; s.SinceUtc = _moveUtc; s.UsualMs = Usual(_moveLeaves, 0); return s;
        }

        /// <summary>How long it took the last time, with and without leaving another group; ms > 0 writes it down.</summary>
        int Usual(bool leaves, int ms)
        {
            string file = Path.Combine(_dir, "vlan-time.txt"); int[] v = new int[2];
            try { if (File.Exists(file)) { string[] p = File.ReadAllText(file).Trim().Split(' '); for (int i = 0; i < 2 && i < p.Length; i++) if (!int.TryParse(p[i], out v[i]) || v[i] < 0 || v[i] > 600000) v[i] = 0; } }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
            if (ms > 0) { v[leaves ? 1 : 0] = ms; try { File.WriteAllText(file, v[0] + " " + v[1]); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
            return v[leaves ? 1 : 0];
        }

        public void Disconnect()
        {
            lock (_lock) _want = null;
            // Not under _apiLock: a look at the service can take long. Once the request is sent the service leaves by itself; the id stays
            // in our file until the network is really gone, so the next look or the next start repeats it when needed.
            ZtApi api = Api(); List<string> ids = Joined();
            if (api != null && ids.Count > 0)
            {
                var t = new Thread(delegate() { foreach (string id in ids) try { api.Leave(id); Log("left " + Mask(id)); } catch (ZtException e) { Log("leave: " + e.Message); } }) { IsBackground = true };
                t.Start(); if (!t.Join(3000)) Log("the service is still busy with leaving");
            }
            _wake.Set();
        }

        public void Dispose() { _end = true; _wake.Set(); if (Thread.CurrentThread != _thread) _thread.Join(3500); }

        public string InstallWithAdmin()
        {
            _installing = true; _wake.Set();
            try { return VlanInstaller.StartElevated(Log, "--vlan-setup"); }
            finally { _installing = false; lock (_lock) _wantSince = Environment.TickCount; _wake.Set(); }
        }
        public string RemoveWithAdmin()
        {
            lock (_lock) { _want = null; _joinId = null; }
            try { return VlanInstaller.StartElevated(Log, "--vlan-remove"); }
            finally { _wake.Set(); }
        }
        public int RunElevatedInstall() { return VlanInstaller.Install(Log); }
        public int RunElevatedRemove() { return VlanInstaller.Remove(Log); }

        // ------------------------------------------------------------------ watching
        void Loop()
        {
            while (!_end)
            {
                VlanState s;
                try { lock (_apiLock) s = Look(); }
                catch (Exception e) { Log("vlan: " + e); s = Fail(VlanPhase.Failed, "Mạng nhóm gặp lỗi lạ: " + e.Message); }
                lock (_lock)
                {
                    if (s.GroupCode != _want && !_end) continue;                    // the group was changed during this look: what it saw is old
                    if (s.Phase == VlanPhase.Connecting)
                    {
                        if (!_moving) { _moving = true; _moveUtc = DateTime.UtcNow; _moveLeaves = false; }
                        Steps(s);
                    }
                    else if (s.Phase == VlanPhase.Failed || s.Phase == VlanPhase.NotInstalled) _moving = false;
                    else if (s.Phase == VlanPhase.Ready && _moving)
                    {
                        int took = (int)(DateTime.UtcNow - _moveUtc).TotalMilliseconds; _moving = false;
                        Log("ready after " + took + " ms" + (_moveLeaves ? ", another group left before" : "")); Usual(_moveLeaves, Math.Max(1, took));
                    }
                }
                Publish(s);
                bool fast = s.Phase == VlanPhase.Connecting || s.Phase == VlanPhase.ServiceDown || s.Phase == VlanPhase.Installing;
                _wake.WaitOne(fast ? _at.FastMs : _at.SlowMs);
            }
        }

        ZtApi Api() { var k = _at.Key(); return k.Value == null ? null : new ZtApi(k.Key, k.Value); }

        VlanState Fail(VlanPhase phase, string error) { string w; lock (_lock) w = _want; return new VlanState { Phase = phase, Error = error, GroupCode = w }; }

        VlanState Look()
        {
            string want; int since;
            lock (_lock) { want = _want; since = _wantSince; }
            if (_installing) return Fail(VlanPhase.Installing, null);
            string version = _at.InstalledVersion();
            if (version == null) return Fail(VlanPhase.NotInstalled, "Chưa có mạng nhóm. Bấm \"Cài mạng nhóm\" rồi chọn Yes: client tải ZeroTier One 1.16.2 từ trang chính thức của ZeroTier, Inc. và thêm một dịch vụ cùng một card mạng ảo vào Windows.");
            string product = "ZeroTier One " + version;
            if (!VlanInstaller.IsNewEnough(version)) { var o = Fail(VlanPhase.NotInstalled, "ZeroTier trên máy này là bản cũ (" + version + "). Cập nhật tại zerotier.com/download rồi mở lại client."); o.Product = product; return o; }

            ZtApi api = Api();
            if (api == null) { var o = Fail(VlanPhase.NotInstalled, "Máy này đã có ZeroTier nhưng client chưa được phép dùng. Bấm \"Cài mạng nhóm\" một lần để cho phép."); o.Product = product; return o; }

            VlanState s = new VlanState { GroupCode = want, Product = product };
            ZtStatus st;
            try { st = api.Status(); }
            catch (ZtException e)
            {
                LogOnce("control interface: " + e.Fault + " " + e.Message);
                if (e.Fault == ZtFault.Refused) { s.Phase = VlanPhase.NotInstalled; s.Error = "Khóa điều khiển mạng nhóm đã đổi. Bấm \"Cài mạng nhóm\" một lần để lấy lại."; }
                else if (_joining || Busy(e)) s.Phase = VlanPhase.Connecting;
                else { s.Phase = VlanPhase.ServiceDown; s.Error = "Dịch vụ mạng nhóm (ZeroTier) chưa chạy. Chờ một lát; nếu vẫn vậy thì khởi động lại máy."; }
                return s;
            }
            try
            {
                string id = want == null ? null : GroupCode.NetworkId(want);
                // The group network lets everything through, so without a firewall every open port of this PC can be reached by the group.
                // The player decides: it is a recommendation in the window, never a condition.
                s.FirewallOff = id != null && !_at.Protected();
                if (s.FirewallOff) LogOnce("Windows firewall is off, joining all the same");
                bool joining = _joining;                                    // before the list is read: a join that ends right after it is not missing yet
                List<ZtNetwork> nets = LeaveOthers(api, id);
                if (id == null) { s.Phase = VlanPhase.NoGroup; return s; }

                ZtNetwork net = nets.Find(delegate(ZtNetwork n) { return n.Id == id; });
                if (net == null)
                {
                    _hasAddress = false;
                    if (_joinId != id && !_joining) StartJoin(api, id, want);
                    if (joining || _joining) { s.Phase = VlanPhase.Connecting; return s; }
                    // The service forgets a network when it could not make the adapter. It must not be asked again by itself.
                    s.Phase = VlanPhase.Failed; s.Error = "Windows không tạo được card mạng ảo. Khởi động lại máy rồi bấm thử lại.";
                    LogOnce("network missing after joining; reason may be in " + @"C:\ProgramData\ZeroTier\One\port_error_log.txt");
                    return s;
                }
                string ip = net.Ip4.Find(GroupCode.IsGroupIp), adapter = ip == null ? null : _at.AdapterOfIp(ip);
                if (adapter == null) _hasAddress = false; else if (!_hasAddress) { _hasAddress = true; _addressSince = Environment.TickCount; }
                _settling = net.Status == "OK" && adapter != null;
                if (net.Status == "OK" && adapter != null && unchecked(Environment.TickCount - _addressSince) < _at.SettleMs) { s.Phase = VlanPhase.Connecting; return s; }
                if (net.Status == "OK" && adapter != null)
                {
                    s.Phase = VlanPhase.Ready; s.Ip = ip; int cut = adapter.IndexOf(" ["); s.AdapterName = cut > 0 ? adapter.Substring(0, cut) : adapter;     // the rest is the network id = the invitation
                    if (!st.Online) s.Error = "Mạng nhóm đang mất kết nối Internet, chờ nối lại.";
                    if (nets.Count == 1)                                    // the list has the peers of all networks: with a second one we cannot tell whose they are
                      foreach (ZtPeer p in api.Peers())
                        if (p.Role == "LEAF") s.Peers.Add(new VlanPeer { Ip = GroupCode.IpOfNode(p.Address), LatencyMs = p.Latency > 0 ? p.Latency : -1, Direct = p.Direct });
                    return s;
                }
                if (_joining) { s.Phase = VlanPhase.Connecting; return s; }         // Windows is still making the network card, up to a minute
                bool late = unchecked(Environment.TickCount - since) > _at.ConnectLimitMs;
                if (net.Status == "PORT_ERROR") { s.Phase = VlanPhase.Failed; s.Error = "Windows không tạo được card mạng ảo. Khởi động lại máy rồi thử lại."; }
                else if (late)
                {
                    s.Phase = VlanPhase.Failed;
                    s.Error = st.Online ? "Đã vào nhóm nhưng chưa nhận được địa chỉ. Khởi động lại máy rồi thử lại."
                                        : "Không ra được máy chủ của ZeroTier. Kiểm tra Internet, hoặc mạng đang chặn (UDP 9993).";
                }
                else s.Phase = VlanPhase.Connecting;
                LogOnce("network " + net.Status + ", address " + (ip ?? "none") + ", adapter " + (adapter == null ? "none" : "there") + ", online " + st.Online);
                return s;
            }
            catch (ZtException e)
            {
                LogOnce("control interface: " + e.Fault + " " + e.Message);
                if (_joining || Busy(e)) { s.Phase = VlanPhase.Connecting; return s; }         // the service answers nobody while it makes the card
                s.Phase = VlanPhase.ServiceDown; s.Error = "Dịch vụ mạng nhóm không trả lời, đang thử lại.";
                return s;
            }
        }

        /// <summary>The service runs but does not answer in time while a group is being changed: it is at work, not down.</summary>
        bool Busy(ZtException e) { lock (_lock) return _moving && _want != null && e.Fault == ZtFault.NoAnswer && e.Message.StartsWith("Timeout", StringComparison.Ordinal) && (DateTime.UtcNow - _moveUtc).TotalMilliseconds < MoveLimitMs; }

        void StartJoin(ZtApi api, string id, string code)
        {
            lock (_lock) { if (_want != code) return; _joinId = id; _joining = true; }
            Remember(id);
            var t = new Thread(delegate()
            {
                int start = Environment.TickCount;
                try { api.Join(id); Log("joined " + Mask(id) + " in " + (Environment.TickCount - start) + " ms"); }
                catch (ZtException e) { Log("join: " + e.Fault + " " + e.Message); if (e.Fault != ZtFault.NoAnswer) lock (_lock) _joinId = null; }
                finally { lock (_lock) _wantSince = Environment.TickCount; _joining = false; _wake.Set(); }                  // the group changed meanwhile: the next look leaves this one
            }) { IsBackground = true, Name = "vlan join" };
            t.Start();
        }

        // The id is written down before joining, so that a group is also left after a crash of the client.
        // Networks that this client did not join stay untouched, even when they look like ours.
        string JoinedFile { get { return Path.Combine(_dir, "vlan-joined.txt"); } }
        List<string> Joined()
        {
            var r = new List<string>();
            try { if (File.Exists(JoinedFile)) foreach (string l in File.ReadAllLines(JoinedFile)) if (GroupCode.IsOurs(l.Trim())) r.Add(l.Trim().ToLowerInvariant()); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            return r;
        }
        void WriteJoined(List<string> ids)
        {
            try { Directory.CreateDirectory(_dir); File.WriteAllLines(JoinedFile, ids.ToArray()); }
            catch (IOException e) { Log("vlan-joined.txt: " + e.Message); } catch (UnauthorizedAccessException e) { Log("vlan-joined.txt: " + e.Message); }
        }
        void Remember(string id) { var l = Joined(); if (!l.Contains(id)) { l.Add(id); WriteJoined(l); } }

        List<ZtNetwork> LeaveOthers(ZtApi api, string keep)
        {
            List<ZtNetwork> nets = api.Networks(); List<string> mine = Joined(), left = new List<string>();
            foreach (string id in mine)
            {
                bool there = nets.Exists(delegate(ZtNetwork n) { return n.Id == id; });
                if (id == keep || (_joining && id == _joinId)) { left.Add(id); continue; }
                if (!there) continue;                                       // gone for sure: forget it
                left.Add(id); if (id == _joinId) _joinId = null;
                api.Leave(id); Log("left " + Mask(id));
            }
            if (left.Count != mine.Count) WriteJoined(left);
            return nets;
        }

        internal static string FindAdapter(string ip)
        {
            IPAddress a = IPAddress.Parse(ip);
            foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (n.OperationalStatus != OperationalStatus.Up) continue;
                try { foreach (UnicastIPAddressInformation u in n.GetIPProperties().UnicastAddresses) if (u.Address.AddressFamily == AddressFamily.InterNetwork && u.Address.Equals(a)) return n.Name; }
                catch (NetworkInformationException) { }
            }
            return null;
        }

        void Publish(VlanState s)
        {
            var sb = new StringBuilder().Append(s.Phase).Append('|').Append(s.GroupCode).Append('|').Append(s.Ip).Append('|').Append(s.AdapterName).Append('|').Append(s.Product).Append('|').Append(s.Error).Append(s.FirewallOff).Append(s.Step).Append(s.SinceUtc.Ticks);
            foreach (VlanPeer p in s.Peers) sb.Append('|').Append(p.Ip).Append(p.Direct).Append(p.LatencyMs / 10);
            string key = sb.ToString(); bool phase;
            lock (_lock) { if (key == _stateKey) return; _stateKey = key; phase = s.Phase != _state.Phase; _state = s; }
            if (phase) Log("state " + s.Phase + (s.Ip == null ? "" : " " + s.Ip) + (s.Error == null ? "" : " : " + s.Error));
            Action h = Changed; if (h != null) try { h(); } catch (Exception e) { Log("Changed handler: " + e); }
        }

        static string Mask(string id) { return id.Substring(0, 6) + "..." + id.Substring(12); }     // the id is the invitation: a log that is passed around must not contain it
        void LogOnce(string line) { if (line == _lastLog) return; _lastLog = line; Log(line); }
        void Log(string line)
        {
            if (_logFile == null) return;
            try { lock (_wake) File.AppendAllText(_logFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " [vlan] " + line + "\r\n", Encoding.UTF8); }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
