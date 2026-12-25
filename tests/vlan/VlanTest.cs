// VirtualLan against a small fake of the ZeroTier control interface. Installs nothing, joins nothing.
using System; using System.Collections.Generic; using System.IO; using System.Net; using System.Net.Sockets; using System.Text; using System.Threading;
namespace DeCheLan {
class FakeZt {
  public readonly int Port; public string Key = "secretkey1"; public List<string> Nets = new List<string>(), Calls = new List<string>();
  public bool Down, Online = true, GiveIp = true, Garbage; public string Status = "OK"; public int Delay, JoinDelay; public bool NoAdapter; readonly TcpListener _l;
  public FakeZt() { _l = new TcpListener(IPAddress.Loopback, 0); _l.Start(); Port = ((IPEndPoint)_l.LocalEndpoint).Port; new Thread(Run) { IsBackground = true }.Start(); }
  void Run() { while (true) { var c = _l.AcceptTcpClient(); ThreadPool.QueueUserWorkItem(delegate { try { Serve(c); } catch (Exception) { } finally { c.Close(); } }); } }
  void Serve(TcpClient c) {
    if (Down) return;
    var s = c.GetStream(); var r = new StreamReader(s); string first = r.ReadLine(), h, key = null; int len = 0;
    while (!string.IsNullOrEmpty(h = r.ReadLine())) { if (h.StartsWith("X-ZT1-Auth: ")) key = h.Substring(12); if (h.StartsWith("Content-Length: ")) len = int.Parse(h.Substring(16)); }
    for (int i = 0; i < len; i++) r.Read();
    Thread.Sleep(Delay); string code = "200 OK", b = "{}"; string[] q = first.Split(' ');
    if (key != Key) code = "401 Unauthorized"; else if (Garbage) b = "[{{not json"; else lock (Nets) {
      if (q[0] != "GET") Calls.Add(q[0] + " " + q[1]);
      if (q[1] == "/status") b = "{\"address\":\"0123456789\",\"version\":\"1.16.2\",\"online\":" + (Online ? "true" : "false") + ",\"tcpFallbackActive\":false}";
      else if (q[1] == "/network") b = "[" + string.Join(",", Nets.ConvertAll(One).ToArray()) + "]";
      else if (q[1].StartsWith("/network/")) { string id = q[1].Substring(9); if (q[0] == "POST") { Monitor.Exit(Nets); try { Thread.Sleep(JoinDelay); } finally { Monitor.Enter(Nets); } if (!NoAdapter && !Nets.Contains(id)) Nets.Add(id); } else Nets.Remove(id); }
      else if (q[1] == "/peer") b = "[{\"address\":\"aa00010203\",\"latency\":23,\"role\":\"LEAF\",\"tunneled\":false,\"paths\":[{\"active\":true,\"expired\":false,\"preferred\":true}]},{\"address\":\"bb000a0b0c\",\"latency\":-1,\"role\":\"LEAF\",\"paths\":[{\"active\":true,\"expired\":false,\"preferred\":false}]},{\"address\":\"cc00000001\",\"latency\":200,\"role\":\"PLANET\",\"paths\":[]}]";
    }
    byte[] o = Encoding.UTF8.GetBytes(b), hd = Encoding.ASCII.GetBytes("HTTP/1.1 " + code + "\r\nContent-Length: " + o.Length + "\r\nConnection: close\r\n\r\n"); s.Write(hd, 0, hd.Length); s.Write(o, 0, o.Length);
  }
  string One(string id) { return "{\"id\":\"" + id + "\",\"status\":\"" + Status + "\",\"name\":\"adhoc\",\"assignedAddresses\":[" + (GiveIp ? "\"fc00::1/40\",\"29.69.103.137/8\"" : "") + "]}"; }
}
static class VlanTest {
  static int bad, n; static void Ok(bool c, string what) { n++; if (!c) { bad++; Console.WriteLine("FAIL " + what); } }
  static bool Wait(Func<bool> f, int ms) { int t = Environment.TickCount; while (Environment.TickCount - t < ms) { if (f()) return true; Thread.Sleep(15); } return f(); }
  static int Main(string[] a) {
    // codes
    for (int i = 0; i < 2000; i++) { string c = GroupCode.New(); if (c.Length != 9 || GroupCode.Normalize(c) != c || GroupCode.Normalize(" " + c.ToLower().Replace("-", " ")) != c || !GroupCode.IsOurs(GroupCode.NetworkId(c))) { Ok(false, "code " + c); break; } }
    Ok(GroupCode.NetworkId("0000-0001") == "ff1d000000000101", "id low"); Ok(GroupCode.NetworkId("ZZZZ-ZZZZ") == "ff1dffffffffff01", "id high");
    Ok(GroupCode.Normalize("oil0-0001") == "0110-0001", "O I L"); foreach (string x in new[] { null, "", "0000-0000", "7K3F", "7K3F-9QX22", "7K3F-9QU2", "ab/../cd" }) Ok(GroupCode.Normalize(x) == null, "refuse " + x);
    Ok(GroupCode.IpOfNode("0123456789") == "29.69.103.137", "ip of node"); Ok(!GroupCode.IsOurs("8056c2e21c000001"), "foreign id");
    Ok(!VlanInstaller.IsNewEnough("1.6.6") && VlanInstaller.IsNewEnough("1.16.2") && !VlanInstaller.IsNewEnough("0.0") && VlanInstaller.IsNewEnough("1.20.0"), "versions");

    // orders to the path service: it runs as SYSTEM, so only exactly this form is taken
    bool fw; var want = new Dictionary<string, string>(); want["29.1.2.3"] = "29.9.9.9"; want["29.1.2.4"] = "29.9.9.9";
    string line = PathHost.Write(want, true); var back = PathHost.Read(line, out fw); Ok(line == "want 1 f=1 29.1.2.3=29.9.9.9 29.1.2.4=29.9.9.9" && fw && back.Count == 2 && back["29.1.2.4"] == "29.9.9.9", "path order there and back");
    Ok(PathHost.Read(PathHost.Nothing, out fw) != null && !fw, "path order: nothing");
    foreach (string x in new[] { null, "", "want 1", "want 2 f=0", "want 1 f=2", "want 1 f=1 8.8.8.8=29.1.1.1", "want 1 f=1 29.1.1.1=192.168.1.1", "want 1 f=1 29.1.1.1=29.1.1.1", "want 1 f=1 29.01.1.1=29.1.1.2", "want 1 f=1 29.1.1=29.1.1.2",
        "want 1 f=1 0.0.0.0=29.1.1.2", "want 1 f=1 29.0.0.0=29.1.1.2", "want 1 f=1 29.255.255.255=29.1.1.2", "want 1 f=1 29.1.1.1=29.1.1.2 29.1.1.1=29.1.1.3", "want 1 f=1 29.1.1.1=29.1.1.2 29.1.1.2=29.1.1.3", "want 1 f=1  29.1.1.1=29.1.1.2",
        "want 1 f=1 29.1.1.1=29.2.1.1 29.1.1.2=29.2.1.1 29.1.1.3=29.2.1.1 29.1.1.4=29.2.1.1 29.1.1.5=29.2.1.1 29.1.1.6=29.2.1.1 29.1.1.7=29.2.1.1 29.1.1.8=29.2.1.1 29.1.1.9=29.2.1.1", "want 1 f=1 " + new string('9', 500) })
        Ok(PathHost.Read(x, out fw) == null, "path order refused: " + x);

    string dir = a[0]; if (Directory.Exists(dir)) Directory.Delete(dir, true); Directory.CreateDirectory(dir);
    var z = new FakeZt(); string ver = null; string key = null; bool adapter = true, wall = true;
    var at = new VlanPlaces { InstalledVersion = delegate { return ver; }, Key = delegate { return new KeyValuePair<int, string>(z.Port, key); }, AdapterOfIp = delegate(string ip) { return adapter ? "ZeroTier One [ff1d]" : null; }, Protected = delegate { return wall; }, FastMs = 40, SlowMs = 60, ConnectLimitMs = 600, SettleMs = 100 };
    string log = Path.Combine(dir, "log.txt"); var v = new VirtualLan(dir, log, at); int changes = 0; v.Changed += delegate { changes++; throw new Exception("handler"); };
    Func<VlanPhase, bool> ph = delegate(VlanPhase p) { return Wait(delegate { return v.State.Phase == p; }, 3000); };
    Ok(ph(VlanPhase.NotInstalled) && v.State.Error != null, "not installed"); ver = "1.6.6"; Ok(Wait(delegate { return v.State.Error.Contains("1.6.6"); }, 2000), "old version");
    ver = "1.16.2"; Ok(Wait(delegate { return v.State.Error.Contains("cho phép"); }, 2000), "no key"); key = "wrongkey00"; Ok(Wait(delegate { return v.State.Error.Contains("đã đổi"); }, 2000), "wrong key");
    key = z.Key; Ok(ph(VlanPhase.NoGroup), "no group");
    int t0; string g1 = v.NewGroupCode(), g2 = v.NewGroupCode(), id1 = GroupCode.NetworkId(g1), id2 = GroupCode.NetworkId(g2);
    adapter = false; v.Connect(g1.ToLower()); Ok(ph(VlanPhase.Connecting), "connecting"); Ok(ph(VlanPhase.Failed), "limit"); adapter = true;
    Ok(ph(VlanPhase.Ready), "ready after late adapter"); var s = v.State; Ok(s.Ip == "29.69.103.137" && s.GroupCode == g1 && s.Peers.Count == 2 && s.Peers[0].Ip == "29.1.2.3" && s.Peers[0].Direct && s.Peers[0].LatencyMs == 23 && !s.Peers[1].Direct, "state");
    z.Online = false; Ok(Wait(delegate { return v.State.Error != null; }, 2000) && v.State.Phase == VlanPhase.Ready, "offline hint"); z.Online = true;
    lock (z.Nets) z.Nets.Add("8056c2e21c000001"); Ok(Wait(delegate { return v.State.Peers.Count == 0; }, 2000), "foreign network: no guessing about peers");
    Ok(v.State.AdapterName == "ZeroTier One", "adapter name without the id");
    z.Delay = 400; t0 = Environment.TickCount; v.Connect(g2); s = v.State; Ok(Environment.TickCount - t0 < 200 && s.Phase == VlanPhase.Connecting && s.GroupCode == g2 && s.Step == VlanStep.Leave && s.Leaves && s.SinceUtc.Ticks > 0, "a change of the group is seen at once");
    var seen = new List<string>(); Ok(Wait(delegate { s = v.State; string k = s.Phase + " " + s.GroupCode + " " + s.Step; if (seen.Count == 0 || seen[seen.Count - 1] != k) seen.Add(k); return s.Phase == VlanPhase.Ready; }, 9000) && v.State.GroupCode == g2, "switch"); z.Delay = 0;
    Ok(!seen.Exists(delegate(string k) { return !k.Contains(g2) || (!k.StartsWith("Connecting") && !k.StartsWith("Ready")); }), "nothing old and no error on the way: " + string.Join(" > ", seen.ToArray())); Ok(File.ReadAllText(Path.Combine(dir, "vlan-time.txt")).Split(' ').Length == 2, "time written down"); lock (z.Nets) Ok(!z.Nets.Contains(id1) && z.Nets.Contains(id2) && z.Nets.Contains("8056c2e21c000001"), "old left, foreign stays");
    z.Down = true; Ok(ph(VlanPhase.ServiceDown), "service down"); z.Down = false; Ok(ph(VlanPhase.Ready), "service back"); z.Garbage = true; Ok(ph(VlanPhase.ServiceDown), "garbage"); z.Garbage = false; Ok(ph(VlanPhase.Ready), "after garbage");
    z.Status = "PORT_ERROR"; Ok(ph(VlanPhase.Failed), "port error"); z.Status = "OK"; Ok(ph(VlanPhase.Ready), "after port error");
    wall = false; Ok(Wait(delegate { return v.State.FirewallOff; }, 3000) && v.State.Phase == VlanPhase.Ready && v.State.Error == null, "firewall off: only a hint"); lock (z.Nets) Ok(z.Nets.Contains(id2), "firewall off stays in the group"); wall = true; Ok(Wait(delegate { return !v.State.FirewallOff; }, 3000), "firewall on again");
    // crash of the client: the next start leaves the forgotten group; a look-alike that we did not join stays
    v.Dispose(); lock (z.Nets) { Ok(z.Nets.Contains(id2), "still joined"); z.Nets.Add(id1); }
    var w = new VirtualLan(dir, log, at); Ok(Wait(delegate { lock (z.Nets) return !z.Nets.Contains(id2); }, 3000), "leaves after crash"); lock (z.Nets) Ok(z.Nets.Contains(id1), "not joined by us stays");
    w.Connect(g2); Ok(Wait(delegate { return w.State.Phase == VlanPhase.Ready; }, 3000), "again"); w.Disconnect(); lock (z.Nets) Ok(!z.Nets.Contains(id2), "disconnect leaves at once"); Ok(Wait(delegate { return w.State.Phase == VlanPhase.NoGroup; }, 2000), "no group after disconnect"); Thread.Sleep(200); lock (z.Nets) Ok(!z.Nets.Contains(id2), "stays left");
    // slow and failing adapter
    z.JoinDelay = 1500; w.Connect(g1); lock (z.Nets) z.Nets.Remove(id1); Thread.Sleep(700); Ok(w.State.Phase == VlanPhase.Connecting, "slow join is no fault"); Ok(Wait(delegate { return w.State.Phase == VlanPhase.Ready; }, 3000), "slow join arrives"); z.JoinDelay = 0;
    w.Disconnect(); Wait(delegate { return w.State.Phase == VlanPhase.NoGroup; }, 2000); z.NoAdapter = true; lock (z.Nets) z.Calls.Clear(); w.Connect(g2); Ok(Wait(delegate { return w.State.Phase == VlanPhase.Failed; }, 3000), "no adapter"); Thread.Sleep(400);
    lock (z.Nets) Ok(z.Calls.FindAll(delegate(string c) { return c.StartsWith("POST"); }).Count == 1, "asked once only"); z.NoAdapter = false; w.Connect(g2); Ok(Wait(delegate { return w.State.Phase == VlanPhase.Ready; }, 3000), "works when the player retries");
    z.JoinDelay = 600; w.Connect(g1); Thread.Sleep(200); w.Disconnect(); Thread.Sleep(1200); lock (z.Nets) Ok(!z.Nets.Contains(id1) && !z.Nets.Contains(id2), "leaving during a join"); z.JoinDelay = 0;
    // the service is silent for longer than we wait while it changes the group: that is work, not "service down"
    w.Connect(g1); Wait(delegate { return w.State.Phase == VlanPhase.Ready; }, 3000); z.Delay = 3600; w.Connect(g2); bool down = false; Wait(delegate { down |= w.State.Phase != VlanPhase.Connecting; return false; }, 8000); Ok(!down, "silent service during a change stays Connecting");
    z.Delay = 0; Ok(Wait(delegate { return w.State.Phase == VlanPhase.Ready && w.State.GroupCode == g2; }, 9000), "and gets there");
    z.Delay = 5000; int t = Environment.TickCount; w.Connect(g1); w.Disconnect(); Ok(Environment.TickCount - t < 3600, "disconnect limit"); z.Delay = 0; w.Dispose();
    Ok(!File.ReadAllText(log).Contains(z.Key), "key not in the log"); Ok(changes > 5, "events");
    Console.WriteLine("firewall of this PC on: " + VlanInstaller.FirewallOn() + ", installed: " + (VlanInstaller.InstalledVersion() ?? "no") + ", user folder: " + (VlanInstaller.UserLocalFolder() == Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) ? "right" : "WRONG " + VlanInstaller.UserLocalFolder()));
    if (a.Length > 1) { string f = Path.Combine(dir, "zt.msi"); Ok(VlanInstaller.Fetch(f, Console.WriteLine) == null && VlanInstaller.HashOk(f), "real download"); File.AppendAllText(f, "x"); Ok(!VlanInstaller.HashOk(f), "changed file is refused"); File.Delete(f); }
    Console.WriteLine((n - bad) + " of " + n + " checks pass"); return bad;
  } } }
