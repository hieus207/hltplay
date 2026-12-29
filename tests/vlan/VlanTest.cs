// VirtualLan against a small fake of the ZeroTier control interface. Installs nothing, joins nothing.
using System; using System.Collections.Generic; using System.IO; using System.Net; using System.Net.Sockets; using System.Text; using System.Threading;
namespace DeCheLan {
class FakeZt {
  public readonly int Port; public string Key = "secretkey1"; public List<string> Nets = new List<string>(), Calls = new List<string>();
  public bool Udp = true; public string Seen = "\"5.6.7.8/9993\",\"5.6.7.8/20000\""; public bool Down, Online = true, GiveIp = true, Garbage; public string Status = "OK"; public int Delay, JoinDelay; public bool NoAdapter; public HashSet<string> Free = new HashSet<string>(); readonly TcpListener _l;
  public FakeZt() { _l = new TcpListener(IPAddress.Loopback, 0); _l.Start(); Port = ((IPEndPoint)_l.LocalEndpoint).Port; new Thread(Run) { IsBackground = true }.Start(); }
  void Run() { while (true) { var c = _l.AcceptTcpClient(); ThreadPool.QueueUserWorkItem(delegate { try { Serve(c); } catch (Exception) { } finally { c.Close(); } }); } }
  void Serve(TcpClient c) {
    if (Down) return;
    var s = c.GetStream(); var r = new StreamReader(s); string first = r.ReadLine(), h, key = null; int len = 0;
    while (!string.IsNullOrEmpty(h = r.ReadLine())) { if (h.StartsWith("X-ZT1-Auth: ")) key = h.Substring(12); if (h.StartsWith("Content-Length: ")) len = int.Parse(h.Substring(16)); }
    var bd = new StringBuilder(); for (int i = 0; i < len; i++) bd.Append((char)r.Read());
    Thread.Sleep(Delay); string code = "200 OK", b = "{}"; string[] q = first.Split(' ');
    if (key != Key) code = "401 Unauthorized"; else if (Garbage) b = "[{{not json"; else lock (Nets) {
      if (q[0] != "GET") Calls.Add(q[0] + " " + q[1]);
      if (q[1] == "/status") b = "{\"address\":\"0123456789\",\"version\":\"1.16.2\",\"online\":" + (Online ? "true" : "false") + ",\"tcpFallbackActive\":" + (Udp ? "false" : "true") + ",\"config\":{\"settings\":{\"listeningOn\":[\"192.168.1.5/9993\",\"192.168.1.5/20000\",\"192.168.1.5/30000\"],\"surfaceAddresses\":[" + Seen + "]}}}";
      else if (q[1] == "/network") b = "[" + string.Join(",", Nets.ConvertAll(One).ToArray()) + "]";
      else if (q[1].StartsWith("/network/")) { string id = q[1].Substring(9); if (q[0] == "POST") { if (bd.ToString().Contains("\"allowManaged\":false")) Free.Add(id); else Free.Remove(id); Monitor.Exit(Nets); try { Thread.Sleep(JoinDelay); } finally { Monitor.Enter(Nets); } if (!NoAdapter && !Nets.Contains(id)) Nets.Add(id); } else Nets.Remove(id); }
      else if (q[1] == "/peer") b = "[{\"address\":\"aa00010203\",\"latency\":23,\"role\":\"LEAF\",\"tunneled\":false,\"paths\":[{\"active\":true,\"expired\":false,\"preferred\":true}]},{\"address\":\"bb000a0b0c\",\"latency\":-1,\"role\":\"LEAF\",\"paths\":[{\"active\":true,\"expired\":false,\"preferred\":false}]},{\"address\":\"cc00000001\",\"latency\":200,\"role\":\"PLANET\",\"paths\":[]}]";
    }
    byte[] o = Encoding.UTF8.GetBytes(b), hd = Encoding.ASCII.GetBytes("HTTP/1.1 " + code + "\r\nContent-Length: " + o.Length + "\r\nConnection: close\r\n\r\n"); s.Write(hd, 0, hd.Length); s.Write(o, 0, o.Length);
  }
  string One(string id) { return "{\"id\":\"" + id + "\",\"status\":\"" + Status + "\",\"name\":\"adhoc\",\"allowManaged\":" + (Free.Contains(id) ? "false" : "true") + ",\"assignedAddresses\":[" + (GiveIp && !Free.Contains(id) ? "\"fc00::1/40\",\"29.69.103.137/8\"" : "") + "]}"; }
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
    var z = new FakeZt(); string ver = null; string key = null; bool adapter = true, wall = true, quick = false, works = true; string card = null; int asked = 0, quiets = 0; bool hush = true;
    string vpn = "", home = "up"; var at = new VlanPlaces { Vpn = delegate { return vpn; }, Router = delegate { return home; }, InstalledVersion = delegate { return ver; }, Key = delegate { return new KeyValuePair<int, string>(z.Port, key); }, AdapterOfIp = delegate(string ip) { return !adapter ? null : card != null ? "ZeroTier One [" + card + "]" : "ZeroTier One [ff1d]"; }, GivesAddress = delegate { return quick; },
        Order = delegate(string what, string x) { if (what == GroupCard.Quiet) { quiets++; return hush ? null : "no-folder"; } asked++; if (!works) return "no-card"; card = x; return null; }, Protected = delegate { return wall; }, FastMs = 40, SlowMs = 60, ConnectLimitMs = 600, SettleMs = 100 };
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
    Ok(Wait(delegate { return v.State.Net == "kup"; }, 2000), "signs, nothing wrong: " + v.State.Net); vpn = "w"; z.Udp = false; Ok(Wait(delegate { return v.State.Net == "kbwup"; }, 2000), "signs: no UDP, WARP: " + v.State.Net);
    z.Udp = true; vpn = ""; z.Seen = "\"5.6.7.8/1\",\"5.6.7.8/2\",\"5.6.7.8/3\",\"5.6.7.8/4\",\"2405:1::5/9993\""; Ok(Wait(delegate { return v.State.Net == "kuph6"; }, 2000), "signs: a new port for every partner, IPv6: " + v.State.Net);
    foreach (string x in new[] { "8.8.8.8 p", "100.64.1.1 c", "100.127.9.9 c", "100.128.0.1 p", "10.1.1.1 r", "192.168.0.1 r", "172.16.0.1 r", "172.32.0.1 p", "0.0.0.0 ?", "x ?" }) Ok(RouterProbe.Kind(x.Split(' ')[0]) == x[x.Length - 1], "kind of address " + x);
    var gate = IPAddress.Parse("192.168.1.1"); Ok(RouterProbe.Mine("http://192.168.1.1:5000/a.xml", gate) && !RouterProbe.Mine("http://192.168.1.2/a", gate) && !RouterProbe.Mine("https://evil.example/a", gate) && !RouterProbe.Mine("file:///c:/a", gate), "only pages of the router itself");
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
    // the quick way: ZeroTier only makes the card, our service gives it the address; the group before is silenced and left later
    lock (z.Nets) { z.Nets.Clear(); z.Calls.Clear(); } File.Delete(Path.Combine(dir, "vlan-joined.txt")); quick = true; var q = new VirtualLan(dir, log, at);
    q.Connect(g1); Ok(Wait(delegate { return q.State.Phase == VlanPhase.Ready; }, 4000) && q.State.Ip == "29.69.103.137" && z.Free.Contains(id1) && card == id1 && asked == 1 && quiets == 1, "quick way: ready, asked " + asked + " " + quiets); Ok(q.State.AdapterName == "ZeroTier One", "quick way: adapter name");
    q.Connect(g2); s = q.State; Ok(s.Step == VlanStep.Card && !s.Leaves, "quick way: no step for leaving"); Ok(Wait(delegate { return q.State.Phase == VlanPhase.Ready && q.State.GroupCode == g2; }, 4000) && card == id2, "quick way: the card of the new group has the address");
    lock (z.Nets) Ok(z.Nets.Contains(id1) && z.Nets.Contains(id2) && !z.Calls.Exists(delegate(string c) { return c.StartsWith("DELETE"); }), "the old group is only silenced"); Ok(q.State.Peers.Count == 2, "peers are still told with a silenced group");
    q.Connect(g1); Ok(Wait(delegate { return q.State.Phase == VlanPhase.Ready && q.State.GroupCode == g1; }, 4000) && card == id1, "back to the first"); lock (z.Nets) Ok(z.Calls.FindAll(delegate(string c) { return c.StartsWith("POST"); }).Count == 2, "going back joins nothing again");
    z.Delay = 700; q.Tidy(); bool stays = true; Ok(Wait(delegate { stays &= q.State.Phase == VlanPhase.Ready; lock (z.Nets) return !z.Nets.Contains(id2) && z.Nets.Contains(id1); }, 6000) && stays, "tidy leaves the old group and nothing is seen of it"); z.Delay = 0; Thread.Sleep(1500); Ok(q.State.Phase == VlanPhase.Ready, "after tidy");
    card = id2; Ok(Wait(delegate { return card == id1; }, 3000) && Wait(delegate { return q.State.Phase == VlanPhase.Ready; }, 3000), "an address lost later is ordered again");
    works = false; adapter = false; lock (z.Nets) z.Calls.Clear(); q.Connect(g2); Ok(Wait(delegate { lock (z.Nets) return z.Nets.Contains(id2) && !z.Free.Contains(id2); }, 6000), "the service cannot: ZeroTier does it itself"); adapter = true; card = null;
    Ok(Wait(delegate { return q.State.Phase == VlanPhase.Ready && q.State.GroupCode == g2; }, 4000), "and gets there the old way"); lock (z.Nets) Ok(!z.Nets.Contains(id1), "the old way leaves the group before");
    works = true; q.Connect(g1); Ok(Wait(delegate { return q.State.Phase == VlanPhase.Ready && q.State.GroupCode == g1; }, 4000) && z.Free.Contains(id1), "the next group is tried the quick way again");
    hush = false; card = null; lock (z.Nets) z.Free.Clear(); q.Connect(g2); Ok(Wait(delegate { return q.State.Phase == VlanPhase.Ready && q.State.GroupCode == g2; }, 4000) && !z.Free.Contains(id2), "ZeroTier cannot be kept quiet: the old way at once"); hush = true; q.Connect(g1); Wait(delegate { return q.State.Phase == VlanPhase.Ready && q.State.GroupCode == g1; }, 4000);
    q.Disconnect(); Thread.Sleep(300); lock (z.Nets) Ok(z.Nets.Count == 0, "the end leaves all of them: " + z.Nets.Count); quick = false; card = null;
    lock (z.Nets) { z.Nets.Add(id1); z.Free.Add(id1); } File.WriteAllText(Path.Combine(dir, "vlan-joined.txt"), id1); q.Connect(g1); Ok(Wait(delegate { return q.State.Phase == VlanPhase.Ready; }, 4000) && !z.Free.Contains(id1), "joined quickly before, but the service is gone: handed to ZeroTier"); q.Disconnect(); q.Dispose();
    foreach (string x in new[] { null, "", "addr 1 ", "addr 1 " + id1 + " ", "addr 2 " + id1, "addr 1 8056c2e21c000001", "addr 1 ff1dzzzzzzzzzz01", "addr 1 " + id1.ToUpperInvariant().Replace("FF1D", "FF1D"), "addr 1 ff1d00000000010", "want 1 f=0", "quiet 1 ", "quiet 1 " + id1 + "x", "quiet 1 ../../" + id1.Substring(6), "quiet 2 " + id1 }) Ok(GroupCard.Read(x, out fw) == null, "address order refused: " + x);
    Ok(GroupCard.Read("addr 1 " + id1, out fw) == id1 && !fw && GroupCard.Read("quiet 1 " + id1, out fw) == id1 && fw, "address orders"); Ok(GroupCard.IdOfCard("ZeroTier One [" + id1 + "]") == id1 && GroupCard.IdOfCard("ZeroTier One [8056c2e21c000001]") == null && GroupCard.IdOfCard("Ethernet") == null && GroupCard.IdOfCard(null) == null, "id of a card");
    Ok(!File.ReadAllText(log).Contains(z.Key), "key not in the log"); Ok(changes > 5, "events");
    Console.WriteLine("firewall of this PC on: " + VlanInstaller.FirewallOn() + ", installed: " + (VlanInstaller.InstalledVersion() ?? "no") + ", user folder: " + (VlanInstaller.UserLocalFolder() == Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) ? "right" : "WRONG " + VlanInstaller.UserLocalFolder()));
    if (a.Length > 1) { string f = Path.Combine(dir, "zt.msi"); Ok(VlanInstaller.Fetch(f, Console.WriteLine) == null && VlanInstaller.HashOk(f), "real download"); File.AppendAllText(f, "x"); Ok(!VlanInstaller.HashOk(f), "changed file is refused"); File.Delete(f); }
    Console.WriteLine((n - bad) + " of " + n + " checks pass"); return bad;
  } } }
