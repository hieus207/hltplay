// NetTest.cs : small test of the room layer. Three clients in one process on 127.0.0.1: join, chat, messages, a file, host killed -> takeover,
// return of the old host. Exit code 0 = all checks passed. Log: build\net\nettest.log
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using DeCheLan;
using DeCheLan.Net;

static class NetTest
{
    static int _fail;
    static readonly object L = new object();

    static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "OK    " : "FAIL  ") + what);
        if (!ok) _fail++;
    }

    static bool Wait(int ms, Func<bool> cond)
    {
        DateTime until = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < until) { if (cond()) return true; Thread.Sleep(20); }
        return cond();
    }

    sealed class Client
    {
        public string Id;
        public RoomService S;
        public List<RoomMessage> Msgs = new List<RoomMessage>();
        public List<FileMessage> Files = new List<FileMessage>();
        public List<string> Closed = new List<string>();
        public int Count(string kind) { lock (L) { int n = 0; foreach (RoomMessage m in Msgs) if (m.Kind == kind) n++; return n; } }
    }

    static Client New(string name, int n, string log)
    {
        RoomOptions o = new RoomOptions();
        o.Name = name; o.RoomPort = 0; o.DiscoveryPort = 47900 + n;
        o.TickMs = 50; o.HeartbeatMs = 300; o.PeerTimeoutMs = 1500; o.HostGraceMs = 800; o.ElectPatienceMs = 2000;
        o.TakeoverLimitMs = 8000; o.TakeoverWaitMs = 3000; o.ProbeTimeoutMs = 500; o.RivalProbeMs = 1000; o.QueryMs = 300; o.AnnounceMs = 300;
        Client c = new Client();
        c.Id = "test" + name + "0000000000000000";
        c.S = new RoomService(log, o);
        c.S.Message += delegate(RoomMessage m) { lock (L) c.Msgs.Add(m); };
        c.S.FileReceived += delegate(FileMessage m) { lock (L) c.Files.Add(m); };
        c.S.Closed += delegate(string why) { lock (L) c.Closed.Add(why ?? "(tự rời)"); };
        c.S.Start(c.Id, "127.0.0.1");
        return c;
    }

    static Member Me(string nick)
    {
        Member m = new Member();
        m.Nickname = nick;
        m.Status.Kind = GameKind.HD;
        m.Status.DataGroups.Add("n");
        return m;
    }

    static string Json(RoomState s) { return s == null ? "null" : NetJson.Text(s); }

    static bool Same(params Client[] cs)
    {
        string first = Json(cs[0].S.Room);
        if (first == "null") return false;
        for (int i = 1; i < cs.Length; i++) if (Json(cs[i].S.Room) != first) return false;
        return true;
    }

    static int Main(string[] args)
    {
        string log = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "nettest.log");
        try { File.Delete(log); } catch (Exception) { }
        Client a = New("a", 1, log), b = New("b", 2, log), c = New("c", 3, log);
        Client a2 = null;
        try
        {
            // adapters: names and kinds
            Check(NetAdapters.ShownName("ZeroTier One [ff1d2c3b4a000001]") == "ZeroTier One", "tên card ZeroTier không còn mã mạng");
            Check(NetAdapters.Classify("x", "Ethernet 5", "ZeroTier Virtual Port", System.Net.NetworkInformation.NetworkInterfaceType.Ethernet, "29.1.2.3", "255.0.0.0").Kind == "ZeroTier", "29.x.x.x/8 là ZeroTier");
            Check(NetAdapters.BroadcastOf("26.1.2.3", "255.0.0.0") == "26.255.255.255", "địa chỉ phát chung của Radmin");

            // the ways between the players, measured for real
            LinkProbe p1 = new LinkProbe(log), p2 = new LinkProbe(log), p3 = new LinkProbe(log);
            try
            {
                p1.Start("aaaaaaaa", "127.0.0.1"); p2.Start("bbbbbbbb", "127.0.0.1"); p3.Start("cccccccc", "127.0.0.1");
                Check(p1.Port > 0 && p2.Port > 0 && p2.Port != p1.Port, "đo mạng: cổng đã có người dùng thì lấy cổng khác");
                p1.SetPeers(new List<LinkPeer> { new LinkPeer { Id = "bbbbbbbb", Ip = "127.0.0.1", Port = p2.Port }, new LinkPeer { Id = "cccccccc", Ip = "127.0.0.1", Port = p3.Port } });
                p2.SetPeers(new List<LinkPeer> { new LinkPeer { Id = "aaaaaaaa", Ip = "127.0.0.1", Port = p1.Port } });      // the third one does not know the first: a stranger gets no answer
                Check(Wait(9000, delegate { return p1.Results().Count == 2 && p2.Results().Count == 1; }), "đo mạng: có kết quả sau vài giây");
                foreach (LinkResult r in p1.Results()) Check(r.Id == "bbbbbbbb" ? r.Ms >= 0 && r.Ms < 30 && r.Loss == 0 : r.Ms == -1 && r.Loss == 100, "đo mạng: " + r.Id + " " + r.Ms + " ms, mất " + r.Loss + "%");
            }
            finally { p1.Dispose(); p2.Dispose(); p3.Dispose(); }

            // who else is there, invitations: three real services on one PC
            RoomService[] rs = { a.S, b.S, c.S }; string[] ids = { a.Id, b.Id, c.Id }, nick = { "An", "Bình", "Cường" };
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) if (i != j) rs[i].AddProbeAddress("127.0.0.1:" + (47901 + j));
            List<RoomInvite> got = new List<RoomInvite>(); List<string> ans = new List<string>();
            b.S.Invited += delegate(RoomInvite i) { lock (L) got.Add(i); }; a.S.InviteAnswered += delegate(string id, string x) { lock (L) ans.Add(id + "|" + x); };
            for (int i = 0; i < 3; i++) rs[i].SetMe(new Person { Id = ids[i], Nickname = nick[i], State = PersonState.Free });
            Check(Wait(6000, delegate { return a.S.People.Count == 2 && b.S.People.Count == 2 && c.S.People.Count == 2; }), "ba máy thấy nhau");
            Check(a.S.People.Count == 2 && a.S.People[0].Nickname == "Bình" && a.S.People[1].Nickname == "Cường", "đúng tên, xếp theo tên");
            b.S.SetMe(new Person { Id = b.Id, Nickname = "Bình", State = PersonState.InRoom, RoomName = "X", RoomId = "r1" });
            Check(Wait(3000, delegate { return a.S.People[0].State == PersonState.InRoom && a.S.People[0].RoomName == "X"; }), "đổi trạng thái thì máy khác thấy ngay");
            a.S.Invite(b.Id, new RoomInvite { Key = "k1", RoomName = "Phòng thử", Address = "127.0.0.1:5", Players = 2 });
            Check(Wait(3000, delegate { lock (L) return got.Count == 1 && ans.Count > 0; }), "lời mời tới nơi và có báo nhận");
            Thread.Sleep(2500); lock (L) Check(got.Count == 1 && got[0].FromName == "An" && got[0].Address == "127.0.0.1:5" && got[0].Players == 2, "mời gửi lại nhiều lần vẫn chỉ hiện một lần");
            b.S.AnswerInvite(a.Id, "k1", "no"); Check(Wait(2000, delegate { lock (L) return ans.Contains(b.Id + "|k1|no"); }), "câu trả lời về tới người mời");
            a.S.Invite(b.Id, new RoomInvite { Key = "k2", RoomName = "x", Address = "8.8.8.8:5", Players = 2 }); Thread.Sleep(1500); lock (L) Check(got.Count == 1, "địa chỉ ngoài mạng của nhóm bị bỏ qua");
            foreach (RoomService x in rs) x.SetMe(new Person { Id = ids[Array.IndexOf(rs, x)], Nickname = "", State = PersonState.Free });

            // create, find, join
            a.S.CreateRoom("Phòng thử", "n", Me("An"));
            Check(Wait(2000, delegate { return a.S.Room != null && a.S.IsHost; }), "A tạo phòng");
            // a network without broadcast: a fresh start finds the room by the file of the addresses met before
            string kf = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "known-test.txt");
            File.WriteAllText(kf, "rubbish\n127.0.0.1:47901\t2026-12-01\n");
            using (RoomService k = new RoomService(log, new RoomOptions { Name = "k", RoomPort = 0, DiscoveryPort = 47909, TickMs = 50, QueryMs = 300, KnownFile = kf }))
            {
                k.Start("testk0000000000000000", "127.0.0.1"); k.RefreshRooms();
                Check(Wait(3000, delegate { return k.Rooms.Count == 1; }), "mở lại chương trình: thấy phòng nhờ địa chỉ từng gặp");
            }
            File.Delete(kf);
            // somebody floods the network with addresses: the list stays short, the file is written once, the player's own addresses stay
            NetDiscovery f = new NetDiscovery(new RoomOptions { Name = "f", DiscoveryPort = 47910, KnownFile = kf, ProbeAddresses = new List<string> { "10.9.9.9" } }, new NetLog(log, "f"), delegate { return false; });
            for (int i = 0; i < 20000; i++) f.Met("29." + (i >> 16) + "." + ((i >> 8) & 255) + "." + (i & 255));
            Check(!File.Exists(kf) && f.Counts()[0] == NetDiscovery.KnownMax && f.Counts()[1] == 64 && f.Asks("10.9.9.9"), "20000 địa chỉ lạ: danh sách có giới hạn, không ghi đĩa liên tục, địa chỉ của người chơi còn nguyên");
            f.Close(); Check(File.ReadAllLines(kf).Length == NetDiscovery.KnownMax, "đóng chương trình thì ghi danh sách một lần"); File.Delete(kf);
            MemberStatus lt = new MemberStatus { Error = "a\nb" + new string('x', 5000), Step = null }; NetState.ShortTexts(lt);
            Check(lt.Error.Length == 500 && lt.Error.StartsWith("a bx") && lt.Step == null, "lỗi do máy khác gửi: một dòng, có giới hạn");
            // A tells B who else is there
            List<string> met = new List<string>(); NetPeople q = new NetPeople(1, delegate { }, delegate(string ip) { return ip.StartsWith("29."); });
            q.SetMe(new Person { Id = "bbbbbbbbbbbb", Nickname = "B" }); q.Met = delegate(string ip, bool heard) { met.Add(ip + heard); };
            q.Handle(new WDisc { t = "p", know = "29.1.1.1,8.8.8.8,xx", who = new WPerson { id = "aaaaaaaaaaaa", nick = "A" } }, new System.Net.IPEndPoint(System.Net.IPAddress.Parse("29.2.2.2"), 5), 1000);
            Check(string.Join(" ", met.ToArray()) == "29.2.2.2True 29.1.1.1False", "máy khác mách địa chỉ: chỉ nhận địa chỉ cùng mạng: " + string.Join(" ", met.ToArray()));
            int portA = a.S.Port;
            b.S.AddProbeAddress("127.0.0.1:47901");
            b.S.RefreshRooms();
            bool listed = Wait(3000, delegate { return b.S.Rooms.Count == 1; });
            Check(listed, "B thấy phòng trong danh sách (hỏi thẳng địa chỉ)");
            if (listed) Check(b.S.Rooms[0].Port == portA && b.S.Rooms[0].Name == "Phòng thử" && b.S.Rooms[0].HostName == "An", "mục phòng đúng tên, chủ phòng, cổng");
            b.S.JoinRoom("127.0.0.1", portA, Me("Bình"));
            Check(Wait(3000, delegate { return b.S.Room != null; }), "B vào phòng");
            c.S.JoinRoom("127.0.0.1:" + portA, 0, Me("Cường"));
            Check(Wait(3000, delegate { return c.S.Room != null; }), "C vào phòng bằng địa chỉ kèm cổng");
            Check(Wait(3000, delegate { return Same(a, b, c) && a.S.Room.Members.Count == 3; }), "ba máy có cùng trạng thái, 3 thành viên");
            RoomState s0 = a.S.Room;
            Check(s0.Members[0].Id == a.Id && s0.Members[1].Id == b.Id && s0.Members[2].Id == c.Id && s0.Members[2].Seat == 3, "ghế theo thứ tự vào");
            string roomId = s0.RoomId;

            // chat, own record, host edit
            b.S.SendChat("xin chào");
            c.S.SendChat("chào cả nhà");
            a.S.SendChat("vào game thôi");
            Check(Wait(3000, delegate
            {
                RoomState s = c.S.Room; int n = 0;
                foreach (ChatLine l in s.Chat) if (!l.System) n++;
                return n == 3 && Same(a, b, c);
            }), "chat: ba dòng, thứ tự giống nhau trên ba máy");
            c.S.UpdateMe(delegate(Member m) { m.Ready = true; m.Status.Step = "sẵn sàng"; });
            a.S.HostUpdate(delegate(RoomState s) { s.Mode = MatchMode.Load; s.PhaseNote = "thử"; });
            Check(Wait(3000, delegate
            {
                RoomState s = b.S.Room;
                return s.Members[2].Ready && s.Members[2].Status.Step == "sẵn sàng" && s.Mode == MatchMode.Load && s.PhaseNote == "thử" && Same(a, b, c);
            }), "UpdateMe của C và HostUpdate của A tới mọi máy");
            b.S.HostUpdate(delegate(RoomState s) { s.RoomName = "hack"; });
            Thread.Sleep(200);
            Check(a.S.Room.RoomName == "Phòng thử", "HostUpdate trên máy không phải chủ phòng bị bỏ qua");

            // messages
            b.S.Send(null, "all", "1");
            c.S.Send(a.Id, "one", "2");
            a.S.Send(c.Id, "one", "3");
            Check(Wait(3000, delegate { return a.Count("all") == 1 && b.Count("all") == 1 && c.Count("all") == 1 && a.Count("one") == 1 && c.Count("one") == 1; }), "tin gửi cho mọi người tới cả ba, tin riêng tới đúng người");
            string fromAll = null, fromOne = null;
            lock (L) foreach (RoomMessage m in a.Msgs) { if (m.Kind == "all") fromAll = m.FromId; else if (m.Kind == "one") fromOne = m.FromId; }
            Check(b.Count("one") == 0 && fromAll == b.Id && fromOne == c.Id, "tin riêng không tới người khác, người gửi đúng");

            // file from a member to a member (through the host), 1 MB
            byte[] data = new byte[1024 * 1024 + 123];
            new Random(7).NextBytes(data);
            b.S.SendFile(c.Id, "lan_test.gmx", data);
            Check(Wait(8000, delegate { lock (L) return c.Files.Count == 1; }), "C nhận tệp 1 MB từ B");
            if (c.Files.Count == 1)
                Check(c.Files[0].FromId == b.Id && c.Files[0].FileId == "lan_test.gmx" && NetUtil.Sha1Hex(c.Files[0].Data) == NetUtil.Sha1Hex(data), "tệp đúng người gửi, đúng tên, đúng mã kiểm tra");
            Check(a.Files.Count == 0, "chủ phòng không nhận tệp gửi riêng cho C");
            Check(Wait(2500, delegate { RoomState s = a.S.Room; return s.Members[1].PingMs >= 0 && s.Members[1].PingMs < 100; }), "ping của B do chủ phòng đo: " + a.S.Room.Members[1].PingMs + " ms");

            // seats, and the room given to somebody else and back
            a.S.HostUpdate(delegate(RoomState s) { s.Members[0].Seat = 3; });
            Check(a.S.Room.Members[0].Id == a.Id && a.S.Room.Members[0].Seat == 1, "hai người một ghế: không nhận");
            foreach (Client[] g in new Client[][] { new Client[] { a, c, b }, new Client[] { c, b, a }, new Client[] { b, a, c } })
            {
                Client from = g[0], to = g[1], other = g[2];
                Wait(3000, delegate { return from.S.IsHost && Same(a, b, c); });
                from.S.HostUpdate(delegate(RoomState s)
                {
                    Member x = null, y = null;
                    foreach (Member m in s.Members) { if (m.Id == from.Id) x = m; if (m.Id == to.Id) y = m; }
                    int k = x.Seat; x.Seat = y.Seat; y.Seat = k;
                });
                from.S.GiveHost(to.Id);
                DateTime h0 = DateTime.UtcNow;
                to.S.SendChat("mình cầm key"); from.S.SendChat("ok"); from.S.UpdateMe(delegate(Member m) { m.Ready = !m.Ready; });
                Check(Wait(5000, delegate
                {
                    RoomState s = to.S.Room;
                    if (s == null || !to.S.IsHost || from.S.IsHost || other.S.IsHost || s.HostId != to.Id || s.Members.Count != 3 || s.Members[0].Id != to.Id) return false;
                    foreach (Member m in s.Members) if (!m.Online || (m.Id != to.Id && m.PingMs < 0)) return false;
                    int said = 0; foreach (ChatLine l in s.Chat) if (l.Text == "ok") said++;
                    return said > 0 && Same(a, b, c);
                }), from.Id.Substring(4, 1) + " đưa key cho " + to.Id.Substring(4, 1) + ", ba máy như nhau sau " + (int)(DateTime.UtcNow - h0).TotalMilliseconds + " ms");
            }
            Check(a.S.IsHost && a.Closed.Count == 0 && b.Closed.Count == 0 && c.Closed.Count == 0, "key về lại A, không ai bị đẩy khỏi phòng");
            a.S.HostUpdate(delegate(RoomState s) { foreach (Member m in s.Members) m.Seat = m.Id == a.Id ? 1 : m.Id == b.Id ? 2 : 3; });

            // rooms of another network of this PC: X plays on the first one, Y has a room on the second one
            List<AdapterInfo> real = new NetAdapters().List();
            if (real.Count < 2) Console.WriteLine("SKIP  hai mạng: máy này chỉ có " + real.Count + " mạng");
            else
            {
                RoomOptions ox = new RoomOptions { Name = "nx", RoomPort = 0, DiscoveryPort = 47931, QueryMs = 300, AnnounceMs = 60000 }, oy = new RoomOptions { Name = "ny", RoomPort = 0, DiscoveryPort = 47931, QueryMs = 300, AnnounceMs = 60000 };
                using (RoomService x = new RoomService(log, ox)) using (RoomService y = new RoomService(log, oy))
                {
                    y.Start("testny0000000000000000", real[1].Ip); y.CreateRoom("Phòng bên kia", "n", Me("Yên")); Wait(2000, delegate { return y.Room != null; }); Thread.Sleep(500);      // its announcement goes out before X listens
                    List<string> other = new List<string>(); foreach (AdapterInfo a1 in real) if (a1.Ip != real[0].Ip) other.Add(a1.Ip);
                    x.Start("testnx0000000000000000", real[0].Ip); Thread.Sleep(1500); int before = x.Rooms.Count;
                    x.SetNets(other, true);
                    Check(Wait(3000, delegate { return x.Rooms.Exists(delegate(RoomInfo r) { return r.Name == "Phòng bên kia" && r.HostIp == real[1].Ip; }); }), "đứng ở " + real[0].Ip + " thấy phòng bên " + real[1].Ip + " (trước khi mở tất cả mạng: " + before + ")");
                    x.SetNets(other, false); Check(Wait(1000, delegate { return x.Rooms.Count == 0; }), "chỉ chọn một mạng: phòng mạng kia biến mất");
                    Thread.Sleep(1500); Check(x.Rooms.Count == 0, "và không hiện lại");
                    x.SetNets(other, true); Check(Wait(3000, delegate { return x.Rooms.Count == 1; }), "mở lại tất cả mạng thì thấy");
                }
            }

            // other programs hold the search ports: on the PC of the room only 1 and all 3 of them, on both PCs 1 and 2 of them
            {
                string me = real.Count > 0 ? real[0].Ip : "127.0.0.1";
                for (int round = 0; round < 4; round++)
                {
                    int port = 47951 + round, held = new[] { 1, 3, 1, 2 }[round]; bool both = round > 1; List<System.Net.Sockets.Socket> busys = new List<System.Net.Sockets.Socket>();
                    for (int k = 0; k < held; k++)
                    {
                    System.Net.Sockets.Socket busy = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.InterNetwork, System.Net.Sockets.SocketType.Dgram, System.Net.Sockets.ProtocolType.Udp);
                    busy.ExclusiveAddressUse = true; busy.Bind(new System.Net.IPEndPoint(System.Net.IPAddress.Any, port + 13 * k)); busys.Add(busy);
                    }
                    using (RoomService y = new RoomService(log, new RoomOptions { Name = "by" + round, RoomPort = 0, DiscoveryPort = port, QueryMs = 300, AnnounceMs = 300 }))
                    using (RoomService x = new RoomService(log, new RoomOptions { Name = "bx" + round, RoomPort = 0, DiscoveryPort = port, QueryMs = 300, AnnounceMs = 300 }))
                    {
                        y.Start("testby0000000000000000", me); y.CreateRoom("Cổng bận", "n", Me("Yên")); Wait(2000, delegate { return y.Room != null; });
                        if (!both) foreach (System.Net.Sockets.Socket k in busys) k.Close();
                        x.Start("testbx0000000000000000", me);
                        bool seen = Wait(4000, delegate { return x.Rooms.Exists(delegate(RoomInfo r) { return r.Name == "Cổng bận"; }); });
                        Check(seen, "BUSY " + held + "/3 cổng bị chiếm ở " + (both ? "cả hai máy" : "máy chủ phòng") + ": vẫn thấy phòng");
                    }
                    foreach (System.Net.Sockets.Socket k in busys) k.Close();
                }
            }

            // the host gives the key away, leaves and looks for the room again, many times over: an echo of the old entry must not get in between. Z only looks at the list.
            int good = 0, seenZ = 0, back = 0; const int Rounds = 12; string wrong = "";
            for (int round = 0; round < Rounds; round++)
            {
                Client x = New("x", 11, log), y = New("y", 12, log), z = New("z", 15, log);
                try
                {
                    x.S.AddProbeAddress("127.0.0.1:47912"); z.S.AddProbeAddress("127.0.0.1:47911"); z.S.AddProbeAddress("127.0.0.1:47912");
                    x.S.CreateRoom("Phòng nhường", "n", Me("Xuân")); Wait(2000, delegate { return x.S.Room != null; });
                    y.S.JoinRoom("127.0.0.1", x.S.Port, Me("Yến")); Wait(3000, delegate { return x.S.Room.Members.Count == 2 && z.S.Rooms.Count == 1; });
                    Thread.Sleep(round * 25);                       // another moment between two announcements every time
                    if (round % 3 != 2) { x.S.GiveHost(y.Id); Wait(5000, delegate { return y.S.IsHost && !x.S.IsHost; }); }
                    x.S.LeaveRoom(); x.S.RefreshRooms();
                    Func<Client, bool> right = delegate(Client who) { List<RoomInfo> l = who.S.Rooms; return l.Count == 1 && l[0].HostName == "Yến" && l[0].Port == y.S.Port; };
                    if (Wait(1500, delegate { return right(x); })) good++; else wrong += " x" + round + ":" + x.S.Rooms.Count + (x.S.Rooms.Count > 0 ? x.S.Rooms[0].HostName : "");
                    if (Wait(1500, delegate { return right(z); })) seenZ++; else wrong += " z" + round + ":" + z.S.Rooms.Count + (z.S.Rooms.Count > 0 ? z.S.Rooms[0].HostName : "");
                    if (x.S.Rooms.Count == 1) { x.S.JoinRoom(x.S.Rooms[0].HostIp, x.S.Rooms[0].Port, Me("Xuân")); if (Wait(2000, delegate { return x.S.Room != null && y.S.Room.Members.Count == 2; })) back++; }
                }
                finally { x.S.Dispose(); y.S.Dispose(); z.S.Dispose(); }
            }
            Check(good == Rounds && seenZ == Rounds && back == Rounds, "HANDOVER nhường key rồi ra: tìm lại thấy đúng " + good + "/" + Rounds + ", người ngoài thấy đúng " + seenZ + "/" + Rounds + ", vào lại được " + back + "/" + Rounds + wrong);

            // host killed without goodbye -> B (lowest seat) takes over
            a.S.HostUpdate(delegate(RoomState s) { s.Phase = RoomPhase.Playing; });
            Wait(2000, delegate { return Same(a, b, c); });
            a.S.DebugKill();
            DateTime t0 = DateTime.UtcNow;
            bool took = Wait(10000, delegate
            {
                RoomState sb = b.S.Room, sc = c.S.Room;
                return b.S.IsHost && sb != null && sc != null && sc.HostId == b.Id && Same(b, c);
            });
            Check(took, "A bị tắt đột ngột -> B làm chủ phòng, C theo B, sau " + (int)(DateTime.UtcNow - t0).TotalMilliseconds + " ms");
            RoomState s1 = b.S.Room;
            if (s1 != null)
            {
                Check(s1.RoomId == roomId && s1.Phase == RoomPhase.Playing, "vẫn là phòng cũ, giai đoạn giữ nguyên");
                Check(s1.Members.Count == 3 && s1.Members[0].Id == a.Id && !s1.Members[0].Online && s1.Members[1].Seat == 2 && s1.Members[2].Seat == 3 && s1.Members[2].Online, "ghế giữ nguyên, A còn trong danh sách ở trạng thái mất kết nối");
            }
            Check(!c.S.IsHost && b.Closed.Count == 0 && c.Closed.Count == 0, "không ai bị đẩy khỏi phòng, chỉ có một chủ phòng");
            c.S.SendChat("còn đây");
            Check(Wait(3000, delegate { RoomState s = b.S.Room; return s.Chat.Count > 0 && s.Chat[s.Chat.Count - 1].Text == "còn đây" && Same(b, c); }), "chat vẫn chạy sau khi đổi chủ phòng");

            // the old host comes back as a normal member, same seat
            a2 = New("a", 4, log);
            a2.S.JoinRoom("127.0.0.1", b.S.Port, Me("An"));
            Check(Wait(4000, delegate { RoomState s = a2.S.Room; return s != null && Same(a2, b, c) && s.Members[0].Online; }), "A mở lại và vào phòng của B");
            RoomState s2 = a2.S.Room;
            if (s2 != null) Check(s2.Members.Count == 3 && s2.Members[0].Id == a.Id && s2.Members[0].Seat == 1 && s2.HostId == b.Id && !a2.S.IsHost, "A về đúng ghế 1, là thành viên thường");

            // leave
            c.S.LeaveRoom();
            Check(Wait(3000, delegate { RoomState s = b.S.Room; return s != null && s.Members.Count == 2 && c.S.Room == null && c.Closed.Count > 0; }) && c.Closed.Count == 1 && c.Closed[0] == "(tự rời)", "C rời phòng: Closed(null), danh sách còn 2 người");
        }
        catch (Exception e)
        {
            Console.WriteLine("FAIL  ngoại lệ trong bài thử: " + e);
            _fail++;
        }
        finally
        {
            foreach (Client x in new Client[] { a, b, c, a2 }) if (x != null) { try { x.S.Dispose(); } catch (Exception) { } }
        }
        Console.WriteLine(_fail == 0 ? "ALL OK" : _fail + " FAILED");
        return _fail == 0 ? 0 : 1;
    }
}
