// CoreTest.cs : small test of the core with fakes for all services. Several AppController share one room in memory;
// time is moved by hand, so minutes of a match take milliseconds. Exit code = number of failed checks.
//   build:  csc /codepage:65001 /platform:x86 /out:build\core\coretest.exe src\Contracts.cs src\ContractsVlan.cs
//           src\core\*.cs (without Program.cs, which needs the real services) tests\core\Fakes.cs tests\core\CoreTest.cs
using System;
using System.Collections.Generic;
using HLTPlay;

sealed class Client
{
    public string Name;
    public AppController App;
    public FakeRoomService Rooms;
    public FakeGameDriver Game;
    public FakeSaveStore Store = new FakeSaveStore();
    public FakeSettingsStore Settings = new FakeSettingsStore();
    public FakeSetupService Setup = new FakeSetupService();
    public FakeVirtualLan Vlan = new FakeVirtualLan();
    public FakeNetAdapters Net;
    public List<string> Notices = new List<string>();
    public bool Dead; public AppState Last;
    public AppState S { get { return App.State; } }
}

sealed class Sim
{
    public TestClock Clock = new TestClock();
    public FakeHub Hub = new FakeHub();
    public FakeGames Games = new FakeGames();
    public List<Client> Clients = new List<Client>();
    int _n;

    public Client Add(string name) { return Add(name, null); }

    /// <summary>A new client; old = the same PC starting its client again (same settings and saves).</summary>
    public Client Add(string name, Client old)
    {
        Client c = new Client { Name = name };
        _n++;
        if (old != null) { c.Settings = old.Settings; c.Store = old.Store; }
        else { c.Settings.Value.Nickname = name; c.Settings.Value.GameDir = "X:\\Fake\\" + name; c.Settings.Value.SaveDir = "X:\\Fake\\Luu"; c.Settings.Value.ClientId = (name.ToLowerInvariant() + "00000000000000000000000000000000").Substring(0, 32); }
        c.Rooms = new FakeRoomService(Hub);
        c.Game = new FakeGameDriver(Games) { Store = c.Store, Pc = name };
        AppOptions o = new AppOptions { Clock = Clock, ManualPump = true };
        c.App = new AppController(c.Rooms, c.Net = new FakeNetAdapters("10.0.0." + _n), c.Game, c.Store, c.Setup, c.Settings, o, c.Vlan);
        c.App.TestApp = "0.3.14";               // the test program itself has no version
        c.App.Notice += delegate(string t, CheckLevel l) { c.Notices.Add(l + ": " + t); Sentences.All.Add(t); };
        Clients.Add(c);
        Settle();
        return c;
    }

    public void Settle()
    {
        for (int round = 0; round < 200; round++)
        {
            int n = 0;
            foreach (Client c in Clients) if (!c.Dead) n += c.App.Pump();
            if (n == 0) return;
        }
        throw new Exception("the clients never come to rest");
    }

    public void Run(int ms)
    {
        for (int t = 0; t < ms; t += 250)
        {
            Clock.Now = Clock.Now.AddMilliseconds(250);
            Games.Advance(250);
            Settle();
            foreach (Client c in Clients) if (!c.Dead) c.App.Tick();
            Settle();
            foreach (Client c in Clients) if (!c.Dead && c.S != c.Last) Sentences.From(c.Last = c.S, 0);
        }
    }

    public bool Until(Func<bool> cond, int maxMs)
    {
        for (int t = 0; t < maxMs; t += 250) { if (cond()) return true; Run(250); }
        return cond();
    }

    /// <summary>The PC of this client is gone: client and game at once, nobody says goodbye.</summary>
    public void Lose(Client c)
    {
        c.Dead = true;
        c.App.Kill();
        c.Game.Vanish();
        Hub.Drop(c.S.MyId);
        Settle();
    }
}

static partial class CoreTest
{
    static int _fail, _ok;

    internal static void Check(bool ok, string what)
    {
        if (ok) { _ok++; return; }
        _fail++;
        Console.WriteLine("  FAIL: " + what);
    }

    static bool AllGames(Sim s, GamePhase p)
    {
        foreach (Client c in s.Clients) if (!c.Dead && c.S.Game.Phase != p) return false;
        return true;
    }

    static RoomPhase Phase(Client c) { return c.S.Room == null ? (RoomPhase)(-1) : c.S.Room.Phase; }
    static string Note(Client c) { return c.S.Room == null ? "(no room)" : c.S.Room.PhaseNote; }
    static string Last(Client c) { return c.Notices.Count == 0 ? "(no notice)" : c.Notices[c.Notices.Count - 1]; }

    static Sim Room(params string[] names)
    {
        Sim s = new Sim();
        for (int i = 0; i < names.Length; i++)
        {
            Client c = s.Add(names[i]);
            if (i == 0) c.App.CreateRoom("Phòng thử"); else c.App.JoinByIp("10.0.0.1");
            s.Settle();
            Check(c.S.Page == Page.Room && c.S.Room != null, names[i] + " is in the room (" + Last(c) + ")");
        }
        s.Settle();
        return s;
    }

    static void StartNew(Sim s)
    {
        Client a = s.Clients[0];
        Check(a.S.CanStart, "host can start: " + a.S.StartHint);
        a.App.StartMatch();
        Check(s.Until(delegate { return AllGames(s, GamePhase.InLobby); }, 20000), "all games reach the lobby; note: " + Note(a));
        s.Games.StartInGame(a.S.Room.Plan.SessionName);
        Check(s.Until(delegate { return Phase(a) == RoomPhase.Playing; }, 10000), "room goes to Playing");
    }

    // ---------------------------------------------------------------- settings inside a room; a room made while the group was still connecting
    static void SettingsAndNetworkInRoom()
    {
        Console.WriteLine("settings inside a room, room moves to the group's network");
        Sim s = new Sim();
        Client a = s.Add("An");
        a.App.CreateRoom("Phòng"); s.Settle();
        Check(a.S.Page == Page.Room && a.Rooms.MyIp == "10.0.0.1", "room on the LAN address: " + a.Rooms.MyIp);
        a.Net.Items.Add(new AdapterInfo { Id = "zt", Name = "ZeroTier", Kind = "ZeroTier", Ip = "29.44.9.7", Mask = "255.0.0.0", IsVirtualLan = true });
        a.Vlan.Set(VlanPhase.Ready, "29.44.9.7"); s.Settle();
        Check(a.S.Room != null && a.S.Page == Page.Room && a.Rooms.MyIp == "29.44.9.7", "the empty room moved to the group: " + a.Rooms.MyIp);

        // 0.3.8: rooms of every network; the network of the room is used while in it
        a.App.LeaveRoom(); s.Settle();
        Check(a.S.AllNets && a.S.MyIp == "29.44.9.7" && a.Rooms.Nets == "10.0.0.1", "every network is searched, the group is the main one: " + a.S.MyIp + " + " + a.Rooms.Nets);
        a.App.JoinRoom(new RoomInfo { RoomId = "lanroom1", Name = "LAN", HostIp = "10.0.0.77", Port = 47800 }); s.Settle();
        Check(a.Rooms.JoinedAs == "10.0.0.1|10.0.0.1", "a room on the LAN is entered with the LAN address: " + a.Rooms.JoinedAs);
        a.App.LeaveRoom(); s.Run(1000); a.App.GoHome(); s.Settle();
        Check(a.S.Room == null && a.S.MyIp == "29.44.9.7", "out of it again: the group is the main one: " + a.S.MyIp);
        string lan = a.S.Adapters.Find(delegate(AdapterInfo x) { return x.Ip == "10.0.0.1"; }).Id;
        a.App.SetAdapter(lan); s.Settle();
        Check(!a.S.AllNets && a.S.MyIp == "10.0.0.1" && a.Rooms.Nets == "29.44.9.7!", "one network chosen: only that: " + a.S.MyIp + " + " + a.Rooms.Nets);
        a.App.SetAdapter("*"); s.Settle();
        AdapterInfo wide = new AdapterInfo { Id = "w", Ip = "10.0.0.5", Mask = "255.0.0.0" }, narrow = new AdapterInfo { Id = "n", Ip = "10.147.1.5", Mask = "255.255.255.0" }; List<AdapterInfo> two = new List<AdapterInfo> { wide, narrow };
        Check(NetSummaryOf.Of(two, "10.147.1.9", wide) == narrow && NetSummaryOf.Of(two, "10.2.0.1", narrow) == wide && NetSummaryOf.Of(two, "29.1.1.1") == null, "the narrowest network that has the address");
        Check(a.S.AllNets && a.S.MyIp == "29.44.9.7" && a.Rooms.Nets == "10.0.0.1", "back to all of them");

        s = Room("An", "Binh");
        a = s.Clients[0]; Client b = s.Clients[1];
        a.Net.Items.Add(new AdapterInfo { Id = "zt", Name = "ZeroTier", Kind = "ZeroTier", Ip = "29.44.9.7", Mask = "255.0.0.0", IsVirtualLan = true });
        a.Vlan.Set(VlanPhase.Ready, "29.44.9.7"); s.Settle();
        Check(a.Rooms.MyIp == "10.0.0.1" && b.S.Room != null, "a room with others stays where it is");
        b.App.OpenSetup(); s.Settle();
        Check(b.S.Page == Page.Setup && b.S.Room != null, "settings open inside the room");
        b.App.SetNickname("Binh Moi"); b.App.SetDisplay(DisplayMode.Window); s.Settle();
        Check(CoreUtil.FindMember(a.S.Room, b.Settings.Value.ClientId).Nickname == "Binh Moi", "the new name is seen by the others");
        b.App.SetAdapter("x"); s.Settle();
        Check(Last(b).Contains("phòng"), "the network stays: " + Last(b));
        b.App.GoHome(); s.Settle();
        Check(b.S.Page == Page.Room && b.S.Room != null, "back to the room, not to the lobby");
        b.App.OpenSetup(); s.Settle();
        StartNew(s);
        Check(b.S.Page == Page.Room, "the start of the match brings the room back");
        Check(b.Game.Options.Display == DisplayMode.Window && b.Game.Options.PlayerName == "Binh Moi", "the match uses the changed settings");
        b.App.OpenSetup(); s.Settle(); b.App.LeaveRoom(); s.Settle();
        Check(b.S.Page == Page.Setup && b.S.Room == null, "the room is gone while in the settings: they stay open");
        b.App.GoHome(); s.Settle();
        Check(b.S.Page == Page.Home, "and lead home");
    }

    // ---------------------------------------------------------------- numbers of a match
    static MatchStats Num(Client c, int timeMs, int kills)
    {
        MatchPlan p = c.S.Room.Plan;
        MatchStats m = new MatchStats { MatchId = p.MatchId, Attempt = p.Attempt, TimeMs = timeMs, TakenUtc = DateTime.UtcNow };
        m.Players.Add(new PlayerStats { Number = 1, Name = "An", Color = 1, Civ = 6, Team = 2, Kills = kills, ToolMs = 420000, BronzeMs = 100000, History = new byte[] { 3, 4, 200 } });
        m.Players.Add(new PlayerStats { Number = 2, Name = "Binh", Color = 2, Civ = 6, Team = 1, History = new byte[0] });
        return m;
    }

    static void SeatsAndKey()
    {
        Console.WriteLine("seats and the key");
        Sim s = Room("An", "Binh", "Chi");
        Client a = s.Clients[0], b = s.Clients[1], c = s.Clients[2];
        Func<Client, int> seat = delegate(Client x) { return CoreUtil.FindMember(a.S.Room, x.S.MyId).Seat; };
        a.App.MoveMember(b.S.MyId, 5); s.Settle();
        Check(seat(b) == 5 && a.S.IsHost, "to an empty seat");
        a.App.MoveMember(b.S.MyId, 3); s.Settle();
        Check(seat(b) == 3 && seat(c) == 5, "changed places");
        b.App.MoveMember(c.S.MyId, 1); s.Settle();
        Check(seat(c) == 5 && seat(a) == 1, "only the host moves people");
        a.App.MoveMember(c.S.MyId, 1); s.Settle();
        Check(seat(c) == 1 && seat(a) == 5 && c.S.IsHost && !a.S.IsHost && a.S.Room.HostId == c.S.MyId, "seat 1 runs the room");
        c.App.MoveMember(c.S.MyId, 3); s.Settle();
        Check(seat(b) == 1 && seat(c) == 3 && b.S.IsHost && !c.S.IsHost, "the host changed with somebody: that one runs the room");
        s.Settle();
        b.App.StartMatch(); s.Settle();
        Check(b.S.Room.Plan != null && b.S.Room.Plan.Order[0] == b.S.MyId, "the new host starts and creates the session");
        b.App.MoveMember(a.S.MyId, 1); s.Settle();
        Check(seat(b) == 1 && b.S.IsHost, "not while a match starts");
    }

    static void FirstLoserEnds()
    {
        Console.WriteLine("the first who loses ends the match");
        MatchStats four = new MatchStats { MatchId = "m", TimeMs = 5000 };
        for (int i = 1; i <= 4; i++) four.Players.Add(new PlayerStats { Number = i, Name = "P" + i, Color = i, Team = i % 2 == 1 ? 1 : 2 });
        Func<MatchStats, string> res = delegate(MatchStats m) { string t = ""; foreach (PlayerStats p in m.Players) t += p.Result; return t; };
        Check(res(StatsRules.End(four, 1, true)) == "2121" && res(StatsRules.End(four, 1, false)) == "1212" && res(four) == "0000", "two teams: the whole team lost, the other won");
        MatchStats e1 = StatsRules.End(four, 1, true), e2 = StatsRules.End(four, 2, true);
        Check(StatsRules.Earlier(e1, e2) && !StatsRules.Earlier(e2, e1) && !StatsRules.Earlier(e1, e1), "two give up in the same pause: every PC takes the same one");
        foreach (PlayerStats p in four.Players) p.Team = 1;
        Check(res(StatsRules.End(four, 3, true)) == "0020", "all are allies: only he has lost");
        for (int i = 1; i <= 4; i++) four.Players[i - 1].Team = i % 2 == 1 ? 1 : 2;
        four.Players[3].Team = 0; four.Players[1].Team = 0;
        Check(res(StatsRules.End(four, 2, true)) == "0200" && res(StatsRules.End(four, 3, true)) == "2020", "three sides: only the side of the loser is marked");

        Sim s = Room("An", "Binh", "Chi");
        Client a = s.Clients[0], b = s.Clients[1], c = s.Clients[2];
        StartNew(s); s.Run(3000);
        MatchStats end = StatsRules.End(Num(b, 9000, 7), 2, true);
        b.Game.Stats = end; s.Run(1500);
        Check(b.S.Stats == null && a.S.Stats == null, "nobody sees numbers while he is in the match");
        Check(Phase(a) == RoomPhase.Waiting && a.S.Room.PhaseNote.Contains("Binh thua"), "the room says who lost: " + a.S.Room.PhaseNote);
        b.Game.Finish(); s.Settle();
        Check(b.S.StatsShow == 1 && b.S.Stats != null && b.S.Stats.TimeMs == 9000, "the loser sees them when he is out, also after 9 seconds");
        c.Game.Stats = StatsRules.End(Num(c, 9400, 7), 1, false); s.Run(1000);
        c.Game.Crash(); s.Run(20000);
        Check(Phase(a) == RoomPhase.Waiting, "a lost game after the end interrupts nothing");
        Check(c.S.StatsShow == 1 && c.S.Stats.TimeMs == 9000 && c.S.Stats.Players[1].Result == 2, "same numbers for who leaves later");
        a.Game.Stats = Num(a, 700000, 30); s.Run(1000); a.Game.Finish(); s.Settle();
        Check(a.S.StatsShow == 1 && a.S.Stats.TimeMs == 9000 && a.S.Stats.Players[0].Kills == 7, "and for who plays on for ten minutes");
        foreach (Client x in s.Clients) x.Game.Close(); s.Settle();
        s.Settle();
        StartNew(s); s.Run(65000); c.Game.Crash();
        Check(s.Until(delegate { return Phase(a) == RoomPhase.Interrupted; }, 60000) && a.S.Stats == null, "the next match: a drop interrupts again");
        b.Game.Stats = StatsRules.End(Num(b, 66000, 9), 2, true); s.Run(3000);
        Check(Phase(a) == RoomPhase.Interrupted, "who gives up after the drop ends nothing");
        b.App.LeaveRoom(); s.Settle(); s.Run(3000);
        Check(Phase(a) == RoomPhase.Interrupted, "nor who leaves the room then");

        foreach (string who in new string[] { "guest", "host" })
        {
            s = Room("An", "Binh", "Chi"); a = s.Clients[0]; b = s.Clients[1]; c = s.Clients[2];
            StartNew(s); s.Run(65000); foreach (Client x in s.Clients) x.Game.Stats = Num(x, 64000, 2); s.Run(1000);
            if (who == "guest") { Client q = b; b = c; c = q; }        // Chi sits in team 1 like An: number 2
            Client gone = who == "host" ? a : b, stays = who == "host" ? b : a; int n = who == "host" ? 1 : 2;
            gone.App.LeaveRoom(); s.Settle(); s.Run(3000);
            Check(gone.S.Stats != null && gone.S.StatsShow == 1 && gone.S.Stats.Players[n - 1].Result == 2 && gone.S.Page == Page.Home, who + " leaves the room in a match: lost, sees the numbers");
            Check(Phase(stays) == RoomPhase.Waiting && Phase(c) == RoomPhase.Waiting, "over for the others: " + Phase(stays) + " " + Note(stays));
            c.Game.Finish(); s.Settle();
            Check(c.S.Stats != null && c.S.Stats.Final && c.S.Stats.Players[n - 1].Result == 2, "same numbers for the others");
        }
    }

    static void Statistics()
    {
        Console.WriteLine("statistics after the match");
        Sim s = Room("An", "Binh", "Chi");
        Client a = s.Clients[0], b = s.Clients[1], c = s.Clients[2];
        string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "HLTPlay-stats-" + Guid.NewGuid().ToString("N"));
        for (int i = 0; i < 3; i++) s.Clients[i].Settings._dir = System.IO.Path.Combine(root, i.ToString());
        try
        {
            StartNew(s);
            foreach (Client x in s.Clients) x.Game.Stats = Num(x, 70000, 1);
            s.Run(3000);
            Check(a.S.Stats == null && a.S.StatsShow == 0, "nobody sees numbers while the match runs");
            foreach (Client x in s.Clients) { MatchRecord rec = x.Store.ReadMatch(a.S.Room.Plan.MatchId); Check(rec.Players.Count == 3 && rec.Players.TrueForAll(delegate(SavePlayer p) { return p.Number == 3 ? p.Color == 0 && p.Civ == null : p.Color == p.Number && p.Civ == "Hittite" && p.Team == p.Number % 2 + 1; }), "colour, civilisation and side are in the record of " + x.S.MyId); }
            b.Game.Stats = Num(b, 300000, 5); b.Game.Finish(); s.Settle();
            Check(b.S.Stats != null && b.S.StatsShow == 1 && b.S.Stats.TimeMs == 300000, "out of the match: his numbers up to then are shown");
            Check(a.S.Stats == null && c.S.Stats == null, "the others still play and see nothing");
            a.Game.Stats = Num(a, 900000, 12); a.Game.Finish();
            c.Game.Stats = Num(c, 899000, 11); c.Game.Finish(); s.Settle();
            foreach (Client x in s.Clients) Check(x.S.Stats != null && x.S.Stats.TimeMs == 900000 && x.S.Stats.Players[0].Kills == 12 && x.S.StatsShow == 1, "everybody has the longest numbers, opened once: " + (x.S.Stats == null ? "none" : x.S.Stats.TimeMs + " / " + x.S.StatsShow));
            Check(b.S.Stats.Players[0].History.Length == 3 && b.S.Stats.Players[0].History[2] == 200, "the timeline came through the network");
            Check(System.IO.Directory.GetFiles(System.IO.Path.Combine(root, "1", "stats")).Length == 1, "kept in one file");
            Check(StatsRules.ClickMs(b.S.Stats.Players[0], 2) == 300000 && StatsRules.ClickMs(b.S.Stats.Players[0], 3) == null && StatsRules.ClickMs(b.S.Stats.Players[0], 4) == null, "click times");
            List<PlayerStats> three = new List<PlayerStats>();
            foreach (byte h in new byte[] { 1, 1, 1 }) three.Add(new PlayerStats { History = new byte[] { h, (byte)(three.Count * 50) } });
            Check(string.Join(",", StatsRules.Shares(three, 0)) == "34,33,33" && string.Join(",", StatsRules.Shares(three, -1)) == "0,33,67", "shares: " + string.Join(",", StatsRules.Shares(three, 0)) + " / " + string.Join(",", StatsRules.Shares(three, -1)));
            b.Rooms.Send(null, "stats", "{\"MatchId\":null}"); b.Rooms.Send(null, "stats", "rubbish"); s.Settle();
            Check(a.S.Stats != null && a.S.Stats.TimeMs == 900000, "rubbish from the network changes nothing");
            foreach (Client x in s.Clients) x.Game.Close(); s.Run(5000);
            Check(a.S.Stats != null && a.S.StatsShow == 1, "still there after the game was closed, not opened again: " + a.S.StatsShow);

            s = Room("An", "Binh", "Chi"); a = s.Clients[0]; b = s.Clients[1]; c = s.Clients[2];
            for (int i = 0; i < 3; i++) s.Clients[i].Settings._dir = null;
            StartNew(s); s.Run(65000);
            foreach (Client x in s.Clients) x.Game.Stats = Num(x, 65000, 1);
            s.Run(1000); c.Game.Crash();
            Check(s.Until(delegate { return Phase(a) == RoomPhase.Interrupted; }, 60000), "a drop");
            a.Game.Close(); b.Game.Close(); s.Settle();
            Check(a.S.Stats == null && a.S.StatsShow == 0, "a match that can be continued shows nothing");
        }
        finally { if (System.IO.Directory.Exists(root)) System.IO.Directory.Delete(root, true); }
    }

    // ---------------------------------------------------------------- one player alone: try the game, crash, continue, end
    static void Alone()
    {
        Console.WriteLine("one player alone");
        Sim s = Room("An"); Client a = s.Clients[0];
        Check(a.S.CanStart && a.S.StartHint.Contains("mình bạn"), "may start: " + a.S.StartHint);
        string dir = a.Settings._dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "HLTPlay-alone-" + Guid.NewGuid().ToString("N"));
        StartNew(s); s.Run(70000);
        Check(Phase(a) == RoomPhase.Playing, "the match runs");
        a.Game.Crash();
        Check(s.Until(delegate { return Phase(a) == RoomPhase.Waiting; }, 60000) && !a.S.CanResume, "a crash ends it: " + Note(a));
        StartNew(s); a.Game.Stats = StatsRules.End(Num(a, 90000, 3), 1, true); s.Run(1000); a.Game.Finish(); s.Settle();
        Check(a.S.Stats != null && a.S.StatsShow == 1 && a.App.History().Count == 0, "the table is shown, the history stays empty");
        a.App.SetMode(MatchMode.Load); s.Settle();
        Check(!a.S.CanStart && a.S.StartHint.Contains("2 người"), "no save alone: " + a.S.StartHint);
        System.IO.Directory.Delete(dir, true);
    }

    // ---------------------------------------------------------------- history: player codes, records for the page of the group
    static MatchStats Two(int hour, int minute, int winner, int kills, params string[] names)
    {
        MatchStats m = new MatchStats { MatchId = "h" + hour + "m" + minute, TimeMs = 1200000, Final = true, TakenUtc = new DateTime(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc).AddMinutes(hour * 60 + minute) };
        for (int i = 0; i < names.Length; i++) m.Players.Add(new PlayerStats { Number = i + 1, Name = names[i], Color = i + 1, Team = i % 2 + 1, Kills = kills, Result = winner == 0 ? 0 : names[i][0] == 'x' == (winner == 1) ? 1 : 2 });
        return m;
    }

    static void HistoryAndCodes()
    {
        Console.WriteLine("history: player codes, records for the page of the group");
        string[] links = { "https://c.example.com/api/lan", "https://c.example.com/api/lan", " c.example.com ", "https://c.example.com/api/lan", "https://c.example.com/#abc", "https://c.example.com/api/lan#abc", "https://c.example.com/x?a=1#k%20z", "https://c.example.com/x?a=1#k%20z",
            "http://127.0.0.1:8991/api/lan", "http://127.0.0.1:8991/api/lan", "http://c.example.com/api/lan", null, "https://me:pw@c.example.com/", null, "file:///C:/x", null, "xin chao", null, "", null, null, null };
        for (int i = 0; i < links.Length; i += 2) Check(AppController.CleanLink(links[i]) == links[i + 1], "link [" + links[i] + "] -> " + AppController.CleanLink(links[i]));
        string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "HLTPlay-history-" + Guid.NewGuid().ToString("N"));
        try
        {
            System.IO.Directory.CreateDirectory(root); Action<string> no = delegate(string t) { };
            PlayerKey k = PlayerKey.Load(root, no), k2 = PlayerKey.Load(root, no);
            Check(k != null && k.Id.Length == 32 && k2.Id == k.Id, "the code is the same after a restart");
            Check(PlayerKey.Load(System.IO.Path.Combine(root, "other"), no).Id != k.Id, "another PC has another code");

            Sim s = Room("An", "Binh", "Chi");
            Client a = s.Clients[0];
            string[] codes = new string[3];
            for (int i = 0; i < 3; i++) { codes[i] = new string((char)('a' + i), 32); s.Clients[i].Settings._dir = System.IO.Path.Combine(root, i.ToString()); s.Clients[i].App.TestPlayerId = codes[i]; }
            s.Run(3000); StartNew(s);
            foreach (Client x in s.Clients) x.Game.Stats = Num(x, 70000, 1); s.Run(2000);
            Client gone = s.Clients[1]; gone.Game.Finish(); gone.App.LeaveRoom(); s.Run(2000); foreach (Client x in s.Clients) if (x != gone) x.Game.Stats = Num(x, 80000, 1); s.Run(500);
            Check(a.App.History().Count == 0, "a match that still runs is not in the history");
            foreach (Client x in s.Clients) x.Game.Finish(); s.Settle();
            foreach (Client x in s.Clients) if (x != gone)
            {
                List<MatchStats> h = x.App.History();
                Check(h.Count == 1 && h[0].Players[0].Id == codes[0] && h[0].Players[1].Id == codes[2], x.Name + " has the match with the codes of the players: " + (h.Count == 0 ? "none" : h[0].Players[0].Id + " " + h[0].Players[1].Id));
            }

            MatchStats m8 = Two(12, 0, 1, 5, "x1", "y1", "x2", "y2", "x3", "y3", "x\"4\u1ea1", "y4");
            Check(StatsRules.ForSite(m8, codes[0]) == null, "not my match");
            m8.Players[2].Id = "0123456789abcdef0123456789abcd\"}"; Check(!StatsRules.Valid(m8), "a code that is none");
            m8.Players[2].Id = codes[0];
            string j = StatsRules.ForSite(m8, codes[0]);
            Check(j != null && j.Contains("\\u00224\\u1ea1") && j.Contains("\"dur\":1200") && j.Contains("\"lp\":") && !j.Contains("\"x\":"), "record: " + j);
            m8.Players[0].Explored = 67; Check(StatsRules.ForSite(m8, codes[0]).Contains("\"x\":67"), "how much of the map was seen"); m8.Players[0].Explored = 0;
            m8.Players[3].Id = codes[1];
            Check(StatsRules.ForSite(m8, codes[0]).Substring(0, 40) == j.Substring(0, 40), "the same match has the same number on every PC");
            m8.Final = false; Check(StatsRules.ForSite(m8, codes[0]) == null, "a match that did not end is not sent");
            Check(StatsRules.ForSite(Two(10, 0, 1, 5, "x1", "y1", "x2", "y2"), "x") == null, "2 against 2 is not sent");
        }
        finally { if (System.IO.Directory.Exists(root)) System.IO.Directory.Delete(root, true); }
    }

    // ---------------------------------------------------------------- the games take the lost one out at once: the save written then may be without him
    static void RemovedAtOnce()
    {
        Console.WriteLine("the lost player is taken out at once");
        Sim s = Room("An", "Binh", "Chi");
        Client a = s.Clients[0], c = s.Clients[2];
        s.Games.StallAfterLossMs = 3000;
        StartNew(s);
        s.Run(70000);
        c.Game.Crash();
        Check(s.Until(delegate { return Phase(a) == RoomPhase.Interrupted; }, 3000), "interrupted");
        s.Run(20000);
        MatchRecord rec = a.Store.ReadMatch(a.S.Room.Plan.MatchId);
        Check(a.S.Game.DropAtMs > 0 && rec.DroppedAtMs > 60000 && rec.DropSaveMs == 0, "the extra save is not trusted (" + rec.DroppedAtMs + "/" + rec.DropSaveMs + ")");
        Check(a.S.CanResume && a.S.ResumeSave.WorldTimeMs == 60000 && !a.S.ResumeSave.AtDrop, "the last regular save is offered: " + (a.S.ResumeSave == null ? 0 : a.S.ResumeSave.WorldTimeMs));
    }

    // ---------------------------------------------------------------- new match, somebody is lost, continue from the save
    static void NewMatchDropResume()
    {
        Console.WriteLine("new match, drop, resume (3 players)");
        Sim s = Room("An", "Binh", "Chi");
        Client a = s.Clients[0], b = s.Clients[1], c = s.Clients[2];
        Check(a.S.CanStart, "nobody has to press ready: " + a.S.StartHint);
        s.Run(1500); Check(a.S.Room.Members[1].Ready && a.S.Room.Members[2].Ready, "an old host is told that all are ready");
        StartNew(s);
        string match = a.S.Room.Plan.MatchId;
        foreach (Client x in s.Clients)
        {
            MatchRecord r = x.Store.ReadMatch(match);
            Check(r != null && r.Players.Count == 3 && r.Players[0].Number == 1 && r.Players[2].Number == 3, x.Name + " stored the match record");
            Check(x.Settings.Value.LastMatchId == match, x.Name + " remembers the match");
            Check(x.Game.Options.SavePrefix == "lan_" + match + "_01_" && x.Game.Options.SaveIntervalMs == 30000, x.Name + " save prefix");
        }
        Check(a.Game.Options.Colour == 1 && b.Game.Options.Colour == 5 && c.Game.Options.Colour == 2 && b.Game.Options.Team == 2, "colours by the seats");
        a.S.Room.Members[1].Status.App = null; Check(!MatchRules.ChoosesColours(a.S.Room), "an older client in the room: nobody chooses a colour"); a.S.Room.Members[1].Status.App = "0.3.3";
        Check(string.Join(",", Array.ConvertAll(new[] { 1, 2, 3, 4, 5, 6, 7, 8 }, delegate(int q) { return MatchRules.ColourOfSeat(q).ToString(); })) == "1,5,2,6,3,7,4,8", "colour of every seat");
        Func<string, string> put = delegate(string def)       // number:colour:team ... -> number at seats 1..8, shown number of player 2
        {
            MatchRecord q = new MatchRecord();
            foreach (string x in def.Split(' ')) { string[] f = x.Split(':'); q.Players.Add(new SavePlayer { Number = int.Parse(f[0]), Color = int.Parse(f[1]), Team = int.Parse(f[2]) }); }
            SavePlayer[] pl = MatchRules.SavePlaces(q); string t = ""; if (pl == null) t = "null"; else for (int i = 1; i <= 8; i++) t += pl[i] == null ? "-" : pl[i].Number.ToString();
            return t + "/" + MatchRules.ShownNumber(q, 2);
        };
        Check(put("1:1:1 2:5:2 3:2:1 4:6:2") == "1234----/5" && put("1:1:0 2:5:0") == "12------/5", "places in a save by colour: " + put("1:1:1 2:5:2 3:2:1 4:6:2"));
        Check(put("1:1:1 2:2:2 3:3:1 4:4:2") == "1234----/2" && put("1:1:0 2:2:0") == "12------/2" && put("1:3:0 2:1:1 3:2:1") == "213-----/1", "older colours: the sides side by side: " + put("1:3:0 2:1:1 3:2:1"));
        Check(put("1:1:1 2:0:2") == "12------/2" && put("1:1:1 2:1:1 3:2:2 4:3:2") == "1324----/2" && put("1:1:0 2:2:0 3:6:0") == "1-23----/2", "colours not known, shared, three sides: " + put("1:1:0 2:2:0 3:6:0"));
        Check(a.Game.Options.CreatesSession && !b.Game.Options.CreatesSession && b.Game.Options.HostIp == "10.0.0.1" && c.Game.Options.ExpectedNumber == 2, "launch options (creator, address, order)");

        s.Run(70000);
        Check(a.S.Game.Saves.Count == 2 && a.S.Saves.Count == 2, "two autosaves after 70 s (" + a.S.Game.Saves.Count + "/" + a.S.Saves.Count + ")");
        Check(Phase(a) == RoomPhase.Playing && a.S.Room.PhaseNote == null, "no warning while in sync");

        c.Game.Crash();
        Check(s.Until(delegate { return Phase(a) == RoomPhase.Interrupted; }, 3000), "interrupted when a game crashed");
        Check(Note(a) != null && Note(a).Contains("Chi"), "note names the lost player: " + Note(a));
        Check(a.Game.Calls.Contains("savenow") && b.Game.Calls.Contains("savenow"), "the others saved at once");
        MatchRecord rec = b.Store.ReadMatch(match);
        Check(rec != null && rec.DroppedAtMs > 60000, "record carries the drop clock (" + (rec == null ? 0 : rec.DroppedAtMs) + ")");
        Check(b.Store.Files.Exists(delegate(FakeSaveStore.Entry e) { return e.Name.EndsWith("_k.gmx"); }), "newest save was protected");
        s.Run(20000);                                   // the games of the two wait, then take the lost one out
        Check(a.S.Game.DropAtMs > 0, "game reported the removal");
        Check(AllGames(s, GamePhase.Paused) || (a.S.Game.Phase == GamePhase.Paused && b.S.Game.Phase == GamePhase.Paused), "the match was paused for those who are left");
        Check(a.Game.Calls.Exists(delegate(string hl) { return hl.StartsWith("hold True False ") && hl.Length > 16; }) && b.Game.Calls.Exists(delegate(string hl) { return hl.StartsWith("hold False False ") && hl.Length > 17; }), "one of them pauses, both read the name in the game");
        Check(a.S.CanResume && a.S.ResumeSave != null && a.S.ResumeSave.WorldTimeMs > 60000 && a.S.ResumeSave.AtDrop, "resume offers the save written at the drop: "
            + (a.S.ResumeSave == null ? "none" : a.S.ResumeSave.WorldTimeMs + " atDrop=" + a.S.ResumeSave.AtDrop));

        int at = a.S.ResumeSave.WorldTimeMs;
        a.App.ResumeAfterDrop(); s.Settle();
        RoomState r2 = a.S.Room;
        Check(r2.Mode == MatchMode.Load && r2.Save != null && r2.Save.Hash == a.S.ResumeSave.Hash && r2.Members[2].SavePlayer == 2 && r2.Members[1].Ready, "resume sets load, save, numbers and ready");
        Check(a.S.CanStart, "can start again: " + a.S.StartHint);
        a.App.StartMatch();
        Check(s.Until(delegate { return Phase(a) == RoomPhase.Playing && AllGames(s, GamePhase.Paused); }, 30000), "match loaded and paused on all; note: " + Note(a) + " / " + Last(a));
        Check(a.S.Room.Plan.Attempt == 2 && a.S.Room.Plan.MatchId == match, "same match, attempt 2");
        foreach (Client x in s.Clients)
        { MatchRecord r = x.Store.ReadMatch(match); Check(r.Attempt == 2 && r.DroppedAtMs == 0 && r.Past.Count == 1 && r.Past[0].Attempt == 1 && r.Past[0].DroppedAtMs == rec.DroppedAtMs, x.Name + " still knows the drop of attempt 1"); }
        Check(c.Game.Options.LoadFile != null && c.Game.Options.LoadFile.EndsWith("_02_i.gmx") && c.Game.Options.LoadWorldPlayer == 2, "Chi got the file from the host and loads as player 2: " + c.Game.Options.LoadFile);
        Check(a.S.Game.WorldTimeMs == at, "clock is the one of the save");
        b.App.SetPaused(false);
        Check(s.Until(delegate { return AllGames(s, GamePhase.Playing); }, 2000), "one F3 resumes all");

        b.Game.Stats = StatsRules.End(Num(b, 90000, 3), 2, true); s.Run(1000);
        foreach (Client x in s.Clients) x.App.CloseGame();
        s.Settle(); foreach (Client x in s.Clients) Check(x.S.StatsShow == 1 && x.S.Stats != null && x.S.Stats.TimeMs == 90000, x.Name + " sees the numbers at the end of a continued match");
        Check(s.Until(delegate { return Phase(a) == RoomPhase.Waiting; }, 5000), "room is Waiting after the match");
        Check(a.S.CanStart && b.Settings.Value.LastMatchId == null, "the next match can start at once, nothing left to continue");
    }

    // ---------------------------------------------------------------- leaving is no drop; play on without the lost player; the last one
    static void LeaveAndPlayOn()
    {
        Console.WriteLine("one leaves through the menu, then one crashes, the others play on, then only one is left");
        Sim s = Room("An", "Binh", "Chi", "Dung");
        Client a = s.Clients[0], b = s.Clients[1], c = s.Clients[2], d = s.Clients[3];
        StartNew(s);
        s.Run(40000);
        d.Game.LeaveByMenu();
        s.Run(20000);
        Check(a.S.Game.DropAtMs == 0 && Phase(a) == RoomPhase.Playing && !a.Game.Calls.Contains("savenow"), "leaving through the menu is no interruption");
        c.Game.Crash();
        Check(s.Until(delegate { return Phase(a) == RoomPhase.Interrupted; }, 3000), "a crash after that is one");
        s.Run(20000);
        b.App.PlayOnAfterDrop(); s.Settle();
        Check(Phase(a) == RoomPhase.Interrupted, "only the host decides");
        a.App.PlayOnAfterDrop(); s.Settle();
        Check(Phase(a) == RoomPhase.Playing && Phase(b) == RoomPhase.Playing && Note(a) == null, "the host lets the match go on");
        Check(s.Until(delegate { return a.S.Game.Phase == GamePhase.Playing && b.S.Game.Phase == GamePhase.Playing; }, 2000), "it runs again");
        int t = a.S.Game.WorldTimeMs;
        s.Run(65000);
        Check(Phase(a) == RoomPhase.Playing && a.S.Game.WorldTimeMs > t + 60000, "and is not interrupted again by the same loss");
        b.Game.Crash();
        Check(s.Until(delegate { return Phase(a) == RoomPhase.Interrupted && a.S.Game.Phase == GamePhase.Closed; }, 3000), "the last one left: game closed instead of showing the map");
        Check(a.S.CanResume && a.S.ResumeSave.WorldTimeMs > t, "a save from after playing on is offered");
        s.Run(3000);
        Check(Phase(a) == RoomPhase.Interrupted, "the room still waits for the decision");
    }

    // ---------------------------------------------------------------- load a save from the home page
    static void LoadFromHome()
    {
        Console.WriteLine("continue an old match from the home page (2 players, numbers 1 and 3, newest file broken)");
        Sim s = new Sim();
        Client a = s.Add("An");
        MatchRecord rec = new MatchRecord { MatchId = "0a1b2c3d", RoomName = "Tối thứ sáu", DataGroup = "n", Attempt = 1, StartedUtc = s.Clock.Now };
        rec.Players.Add(new SavePlayer { Number = 1, MemberId = "someoneelse", Nickname = "Binh" });
        rec.Players.Add(new SavePlayer { Number = 3, MemberId = a.S.MyId, Nickname = "An" });
        a.Store.WriteMatch(rec);
        a.Store.GameWrote("lan_0a1b2c3d_01_0.gmx", 270000, "An");
        a.Store.GameWrote("lan_0a1b2c3d_01_1.gmx", 300000, "An");
        a.Store.Files[1].Broken = true;                 // the newest file was cut off
        a.Settings.Value.LastMatchId = "0a1b2c3d";
        a.App.Kill(); a.Game.Vanish();
        s.Clients.Clear();
        a = s.Add("An", a);
        Check(a.S.Resume != null && a.S.Resume.WorldTimeMs == 270000, "home page offers the newest valid save");
        a.App.OpenRoomForResume(); s.Settle();
        Check(a.S.Room != null && a.S.Room.Mode == MatchMode.Load && a.S.Room.Save != null && a.S.Room.Members[0].SavePlayer == 3, "room opened for the save, host is player 3 (" + Last(a) + ")");
        Client b = s.Add("Binh");
        b.App.JoinByIp("10.0.0.1"); s.Settle();
        s.Run(500);
        Check(a.S.Room.Members.Count == 2 && a.S.Room.Members[1].SavePlayer == 1, "Binh gets number 1 by name");
        string who = a.S.Room.Members[1].Id; Func<string> has = delegate { return a.S.Room.Members[0].SavePlayer + " " + a.S.Room.Members[1].SavePlayer; };
        a.App.AssignSavePlayer(who, 3); s.Settle(); s.Run(3000); Check(has() == "1 3", "the host exchanges them, it stays: " + has());
        a.App.AssignSavePlayer(who, 1); s.Settle(); s.Run(3000); Check(has() == "3 1", "and back: " + has());
        Check(a.S.CanStart && a.S.StartHint.Contains("4:30"), "hint says from when: " + a.S.StartHint);
        a.App.StartMatch();
        Check(s.Until(delegate { return Phase(a) == RoomPhase.Playing; }, 30000), "loaded; note: " + Note(a) + " / " + Last(a));
        Check(b.Game.Options.CreatesSession && !a.Game.Options.CreatesSession, "the lowest player number creates the session, not the room host");
        Check(a.S.Game.WorldPlayer == 3 && b.S.Game.WorldPlayer == 1 && a.S.Room.Plan.Attempt == 2, "player numbers and attempt");
    }

    // ---------------------------------------------------------------- the host is lost
    static void HostLoss()
    {
        Console.WriteLine("host lost while playing, and while a start is prepared");
        Sim s = Room("An", "Binh", "Chi");
        Client a = s.Clients[0], b = s.Clients[1], c = s.Clients[2];
        StartNew(s);
        s.Run(40000);
        s.Lose(a);
        Check(b.S.IsHost && !c.S.IsHost, "lowest seat takes over");
        Check(s.Until(delegate { return Phase(b) == RoomPhase.Interrupted; }, 8000), "new host interrupts the match after the grace time");
        Check(Note(b) != null && Note(b).Contains("An") && Note(c).Contains("An"), "note names the old host: " + Note(b));
        Check(b.Store.ReadMatch(b.S.Room.Plan.MatchId).DroppedAtMs > 0, "new host wrote the drop into the record");
        s.Run(3000);
        Check(b.S.CanResume && b.S.ResumeSave.WorldTimeMs >= 30000 && b.S.ResumeSave.AtDrop, "new host can offer the save");
        int from = b.S.ResumeSave.WorldTimeMs;
        Client a2 = s.Add("An", a);                     // the old host comes back after a restart of the PC
        Check(a2.S.Resume != null, "home page of the returned client offers the match");
        a2.App.JoinByIp(b.S.MyIp); s.Settle();
        Check(a2.S.Room != null && !a2.S.IsHost && a2.S.Room.Members[0].Online, "old host is back in its seat as a member (" + Last(a2) + ")");
        b.App.ResumeAfterDrop(); s.Settle();
        b.App.StartMatch();
        Check(s.Until(delegate { return Phase(b) == RoomPhase.Playing; }, 30000), "match continued with everybody; note: " + Note(b) + " / " + Last(b));
        Check(a2.S.Game.Phase == GamePhase.Paused && a2.S.Game.WorldTimeMs == from && a2.Game.Options.CreatesSession, "returned player loads as player 1 and creates the session");

        Sim t = Room("An", "Binh", "Chi");
        a = t.Clients[0]; b = t.Clients[1]; c = t.Clients[2];
        a.App.StartMatch();
        t.Run(1500);
        Check(Phase(b) == RoomPhase.Preparing && b.S.Game.Phase != GamePhase.None, "start is under way");
        t.Lose(a);
        t.Run(1000);
        Check(Phase(b) == RoomPhase.Waiting && b.S.IsHost, "new host cancels the start");
        Check(t.Until(delegate { return b.S.Game.Phase == GamePhase.Closed && c.S.Game.Phase == GamePhase.Closed; }, 2000), "games of the cancelled start are closed");
        Check(Note(b) != null && b.Notices.Count > 0, "everybody is told why: " + Note(b));
    }

    // ---------------------------------------------------------------- a joiner that hangs
    static void Hang()
    {
        Console.WriteLine("a joiner hangs once, then always");
        Sim s = Room("An", "Binh");
        Client a = s.Clients[0], b = s.Clients[1];
        b.Game.HangJoins = 1;
        a.App.StartMatch();
        Check(s.Until(delegate { return AllGames(s, GamePhase.InLobby); }, 90000), "second try gets in; note: " + Note(a));
        Check(b.Game.Calls.FindAll(delegate(string x) { return x == "launch"; }).Count == 2, "the game was started twice");
        a.App.AbortStart();
        Check(s.Until(delegate { return Phase(a) == RoomPhase.Waiting && AllGames(s, GamePhase.Closed); }, 2000), "abort closes the games");
        b.Game.HangJoins = 5;
        a.App.StartMatch();
        s.Run(1000);
        Check(s.Until(delegate { return Phase(a) == RoomPhase.Waiting; }, 200000), "start fails after two tries");
        Check(Note(a).Contains("Binh") && Note(a).Contains("2 lần"), "clear text: " + Note(a));
        Check(s.Until(delegate { return AllGames(s, GamePhase.Closed); }, 2000), "all games closed after the failure");

        // 0.3.9: one slow PC does not keep the others out; first his game opens slowly, then only his short way into the lobby fails
        for (int how = 0; how < 2; how++)
        {
            s = Room("An", "Binh", "Chi", "Dung"); a = s.Clients[0]; b = s.Clients[1];
            if (how == 0) b.Game.SlowMenuMs = 50000; else b.Game.WalkJoins = 1;
            a.App.StartMatch();
            Check(s.Until(delegate { return s.Clients[2].S.Game.Phase == GamePhase.InLobby && s.Clients[3].S.Game.Phase == GamePhase.InLobby; }, 25000) && b.S.Game.Phase != GamePhase.InLobby, "the others are in before the slow one");
            s.Run(1500); Check(Note(a).Contains("đợi") && Note(a).Contains("Binh"), "all see who is waited for: " + Note(a));
            Check(s.Until(delegate { return AllGames(s, GamePhase.InLobby); }, 60000), "the slow one is in as the last: " + Note(a));
            Check(b.Game.Calls.FindAll(delegate(string x) { return x == "launch"; }).Count == 1, "without a second start of his game");
        }
        // the order in the lobby of the game: team 1 from the top, then team 2
        s = Room("An", "Binh", "Chi", "Dung", "Em", "Phu", "Giang", "Hoa"); a = s.Clients[0]; a.App.StartMatch(); s.Run(500);
        string row = ""; foreach (string id in a.S.Room.Plan.Order) row += CoreUtil.FindMember(a.S.Room, id).Seat;
        Check(row == "13572468" && string.Join(",", a.S.Room.Plan.Colours.ConvertAll(delegate(int q) { return q.ToString(); }).ToArray()) == "1,2,3,4,5,6,7,8", "team 1 goes in first, colours 1 to 8 in that order: " + row);
        // all come in at the same time, each into the row of his colour
        Check(s.Until(delegate { return s.Clients.FindAll(delegate(Client q) { return q.S.Game.Phase == GamePhase.Joining; }).Count == 7; }, 10000), "seven come in at the same time");
        Check(s.Until(delegate { return AllGames(s, GamePhase.InLobby); }, 5000), "all are in: " + Note(a));
        foreach (Client q in s.Clients) { int c = MatchRules.ColourOfSeat(CoreUtil.FindMember(a.S.Room, q.S.MyId).Seat); Check(q.Game.Row == c && q.Game.Options.Colour == c, q.Name + " sits in the row of his colour: " + q.Game.Row + "/" + c); }
        // colour 2 is late: nobody else gets row 2
        s = Room("An", "Binh", "Chi", "Dung"); a = s.Clients[0]; s.Clients[2].Game.SlowMenuMs = 40000; a.App.StartMatch();
        Check(s.Until(delegate { return s.Clients[1].S.Game.Phase == GamePhase.InLobby && s.Clients[3].S.Game.Phase == GamePhase.InLobby; }, 10000) && s.Clients[1].Game.Row == 5 && s.Clients[3].Game.Row == 6, "row 2 stays free: " + s.Clients[1].Game.Row + " " + s.Clients[3].Game.Row);
        Check(s.Until(delegate { return AllGames(s, GamePhase.InLobby); }, 40000) && s.Clients[2].Game.Row == 2, "and the late one gets it: " + s.Clients[2].Game.Row);
        // a PC where the game does not open at all: one more try, then a text that says what to do
        s = Room("An", "Binh", "Chi"); a = s.Clients[0]; b = s.Clients[1]; b.Game.FailStarts = 1; a.App.StartMatch();
        Check(s.Until(delegate { return AllGames(s, GamePhase.InLobby); }, 20000), "the second start works: " + Note(a));
        a.App.AbortStart(); s.Run(2000); b.Game.FailStarts = 9; a.App.StartMatch();
        Client chi = s.Clients[2];
        Check(s.Until(delegate { return Note(a).Contains("chưa vào được") && Note(a).Contains("Binh") && a.S.Game.Phase == GamePhase.InLobby && chi.S.Game.Phase == GamePhase.InLobby; }, 20000), "Binh cannot open the game: the others stay in the lobby: " + Note(a));
        s.Run(200000); Check(Phase(a) == RoomPhase.Preparing && chi.S.Game.Phase == GamePhase.InLobby, "for as long as they like");
        s.Games.StartInGame(a.S.Room.Plan.SessionName);
        Check(s.Until(delegate { return Phase(a) == RoomPhase.Playing; }, 10000) && a.S.Room.Plan.Order.Count == 2 && a.S.Room.Plan.Colours.Count == 2, "they play without him: " + Note(a));
        s.Run(65000); Check(Phase(a) == RoomPhase.Playing && a.S.Game.Saves.Count > 0 && b.S.Game.Phase == GamePhase.Closed, "nothing stops their match, his game is closed: " + b.S.Game.Phase + " " + Phase(a));
        s = Room("An", "Binh"); a = s.Clients[0]; b = s.Clients[1]; b.Game.FailStarts = 9; a.App.StartMatch(); s.Run(1000);
        Check(s.Until(delegate { return Phase(a) == RoomPhase.Waiting; }, 10000) && Note(a).Contains("Máy của Binh không mở được game") && Note(a).Contains("rời phòng"), "clear text: " + Note(a));

        // everybody chooses civilisations in the game, then somebody goes out of it: the one with the key, then another one
        for (int who = 0; who < 2; who++)
        {
            Sim t = Room("An", "Binh", "Chi");
            Client k = t.Clients[0], x = t.Clients[who];
            k.App.StartMatch();
            Check(t.Until(delegate { return AllGames(t, GamePhase.InLobby); }, 90000), "all are in the lobby of the game");
            t.Run(3000);
            x.Game.LeaveByMenu();
            Check(t.Until(delegate { return Phase(k) == RoomPhase.Waiting && AllGames(t, GamePhase.Closed); }, 5000), x.Name + " leaves the game's lobby: all games close; " + Note(k));
            Check(k.S.IsHost && k.S.Room.Members.Count == 3 && t.Clients[2].S.Room != null && Note(k).Contains(x.Name), "all are still in the room and told who it was: " + Note(k));
            t.Run(1500); Check(k.S.CanStart, "can start again");
        }
        // the R2R game of Binh crashes when An goes out, and An's own game needs 5 s for it: An is named, and Binh hears of no crash
        Sim v = Room("An", "Binh", "Chi");
        a = v.Clients[0]; b = v.Clients[1]; a.App.StartMatch();
        Check(v.Until(delegate { return AllGames(v, GamePhase.InLobby); }, 90000), "all are in the lobby of the game");
        int told = b.Notices.Count; a.Game.CancelLobby(b.Game); v.Run(5000); a.Game.LeaveByMenu();
        Check(v.Until(delegate { return Phase(a) == RoomPhase.Waiting && v.Clients[2].S.Game.Phase == GamePhase.Closed; }, 3000), "all are back: " + Note(a));
        Check(Note(a).StartsWith("An đã thoát") && b.Notices.Count == told + 1, "the one who went out is named, once: " + Last(b));
        a.App.StartMatch();
        Check(v.Until(delegate { return AllGames(v, GamePhase.InLobby); }, 90000), "and again in the lobby");
        b.Game.Crash(); Check(v.Until(delegate { return Phase(a) == RoomPhase.Waiting; }, 2500) && Note(a).Contains("của Binh"), "a real crash of Binh: " + Note(a));

        // the key looks at the settings of the lobby (0.3.3 reported Loading for it): two minutes later all are still there
        v = Room("An", "Binh", "Chi"); a = v.Clients[0]; b = v.Clients[1]; a.App.StartMatch();
        Check(v.Until(delegate { return AllGames(v, GamePhase.InLobby); }, 90000), "all are in the lobby of the game"); v.Run(1000);
        a.Game.Report(GamePhase.Loading); v.Run(3000); a.Game.Report(GamePhase.InLobby); v.Run(130000);
        Check(Phase(a) == RoomPhase.Preparing && AllGames(v, GamePhase.InLobby) && Note(a).Contains("Chọn quân"), "a look at the settings ends nothing: " + Note(a));
        // Chi has the number of An: that is up to the players, nothing is said and the match goes on
        v.Clients[2].Game.Number(1); v.Run(1000); Check(Note(a).Contains("Chọn quân"), "the same number: no word about it: " + Note(a));
        v.Games.StartInGame(a.S.Room.Plan.SessionName);
        Check(v.Until(delegate { return Phase(a) == RoomPhase.Playing; }, 10000), "and the match is played: " + Note(a));
        v = Room("An", "Binh", "Chi"); a = v.Clients[0]; b = v.Clients[1];
        // a crash while all load: nobody goes on in a match the room does not know of
        v.Clients[2].Game.Number(0); a.App.StartMatch();
        Check(v.Until(delegate { return AllGames(v, GamePhase.InLobby); }, 90000), "all are in the lobby of the game, started again at once");
        v.Games.StartInGame(a.S.Room.Plan.SessionName); v.Run(300); b.Game.Crash(); v.Run(9000);
        Check(Phase(a) == RoomPhase.Waiting && a.S.Game.Phase == GamePhase.Closed && v.Clients[2].S.Game.Phase == GamePhase.Closed, "all games are closed: " + a.S.Game.Phase + " " + Note(a));
        // stopped and started again before the old games are reported as closed
        a.App.StartMatch(); Check(v.Until(delegate { return AllGames(v, GamePhase.InLobby); }, 90000), "in the lobby");
        a.App.AbortStart(); a.App.StartMatch();
        Check(v.Until(delegate { return Phase(a) == RoomPhase.Waiting; }, 1000), "stopped"); a.App.StartMatch();
        Check(v.Until(delegate { return AllGames(v, GamePhase.InLobby) && Note(a).Contains("Chọn quân"); }, 30000), "all come in again: " + Note(a));

        // the one with the key presses "leave room" in that moment
        Sim u = Room("An", "Binh", "Chi");
        u.Clients[0].App.StartMatch();
        Check(u.Until(delegate { return AllGames(u, GamePhase.InLobby); }, 90000), "all are in the lobby of the game");
        u.Clients[0].App.LeaveRoom();
        Check(u.Until(delegate { return Phase(u.Clients[1]) == RoomPhase.Waiting && AllGames(u, GamePhase.Closed); }, 8000), "the key leaves the room: all games close; " + Note(u.Clients[1]));
        Check(u.Clients[1].S.IsHost && u.Clients[1].S.Room.Members.FindAll(delegate(Member m) { return m.Online; }).Count == 2, "the next one has the key");
    }

    const string NoDdraw = "Game vừa mở đã tự tắt, nó báo: \"Could not initialize graphics system. Make sure that your video card and driver are compatible with DirectDraw.\" (mã 0, file EMPIRESX.EXE). Hãy thử mở game bằng tay trên máy này xem có lên không.";
    static string Offer(Client c) { return c.S.HelpAsk == null ? null : c.S.HelpAsk.Key; }

    /// <summary>n starts that end with this error; back in the waiting room afterwards.</summary>
    static void FailStarts(Sim s, Client c, int n, string error)
    {
        for (int i = 0; i < n; i++)
        {
            c.App.StartMatch(); s.Until(delegate { return CoreUtil.IsGameAlive(c.Game.Status.Phase); }, 20000);
            if (error != null) c.Game.FailNow(error); s.Settle();
            if (Phase(c) != RoomPhase.Waiting) { c.App.AbortStart(); s.Settle(); }
            c.Game.Close(); s.Run(3000);
        }
    }

    static void QuietPeers()
    {
        string f = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "names-" + Guid.NewGuid().ToString("N") + ".txt"); DateTime t = new DateTime(2026, 12, 29); Action<string> log = delegate { };
        List<VlanPeer> peers = new List<VlanPeer> { new VlanPeer { Ip = "29.1.1.1" }, new VlanPeer { Ip = "29.1.1.2" }, new VlanPeer { Ip = "29.1.1.3" }, new VlanPeer() };
        List<Person> both = new List<Person> { new Person { Id = "a", Ip = "29.1.1.1", Nickname = "An" }, new Person { Id = "b", Ip = "29.1.1.2", Nickname = "Bình" } };
        PeerNames n = new PeerNames(f, log);
        Check(n.Quiet(peers, both, t).Count == 0, "a PC that has just come gets time to say its name");
        List<string> q = n.Quiet(peers, both, t.AddSeconds(11)); Check(q.Count == 1 && q[0] == "", "a PC never heard of is shown without a name");
        both.RemoveAt(1); n.Quiet(peers, both, t.AddSeconds(12)); q = n.Quiet(peers, both, t.AddSeconds(23));
        Check(q.Count == 2 && q[0] == "Bình" && q[1] == "", "who has closed HLTPlay stays in the list with his name");
        n.Save(t, true); PeerNames m = new PeerNames(f, log); m.Quiet(peers, new List<Person>(), t); q = m.Quiet(peers, new List<Person>(), t.AddSeconds(11));
        Check(string.Join(",", q.ToArray()) == "An,Bình,", "the names are known after a new start: " + string.Join(",", q.ToArray()));
        Check(m.Quiet(null, both, t.AddSeconds(12)).Count == 0, "no group network, nobody listed");
        for (int i = 0; i < 500; i++) m.Quiet(null, new List<Person> { new Person { Id = "x", Ip = "29.2." + i / 200 + "." + i % 200, Nickname = "N" + i } }, t); m.Save(t, true);
        Check(System.IO.File.ReadAllLines(f).Length == PeerNames.Max, "the list of names has an end"); System.IO.File.Delete(f);
    }

    static void HelpOffers()
    {
        Console.WriteLine("help for a PC whose DirectDraw does not work, or is slow");
        Check(GameHelp.Next(1, 1, false, true, DisplayMode.Full, null) == null, "once is nothing");
        Check(GameHelp.Next(2, 0, false, true, DisplayMode.Full, null) == "xarena" && GameHelp.Next(2, 0, false, false, DisplayMode.Full, null) == "cnc", "XArena first, a download only without it");
        Check(GameHelp.Next(2, 0, false, true, DisplayMode.Full, "xarena") == null && GameHelp.Next(2, 0, true, false, DisplayMode.Full, null) == null, "asked once; not when it is there");
        Check(GameHelp.Next(0, 2, false, true, DisplayMode.Full, null) == "borderless" && GameHelp.Next(0, 2, false, true, DisplayMode.Borderless, "borderless") == "xarena", "slow: borderless, then XArena");
        Check(GameHelp.Next(0, 9, false, false, DisplayMode.Borderless, "borderless") == null, "slow never leads to a download");

        Sim s = Room("An"); Client a = s.Clients[0]; FakeDdraw f = new FakeDdraw(); a.App.UseDdraw(f);
        FailStarts(s, a, 1, NoDdraw); Check(Offer(a) == null, "nothing after one failure");
        a.App.StartMatch(); Check(s.Until(delegate { return a.Game.Status.Phase == GamePhase.InLobby; }, 60000), "the next start works"); a.App.AbortStart(); s.Settle(); a.Game.Close(); s.Run(3000);
        FailStarts(s, a, 1, NoDdraw); Check(Offer(a) == null, "one more, but it worked in between");
        FailStarts(s, a, 1, NoDdraw); Check(Offer(a) == "cnc" && f.Installs == 0, "offered after two in a row, nothing fetched yet: " + Offer(a));
        f.Fails = "Không tải được cnc-ddraw. Kiểm tra mạng rồi thử lại sau."; a.App.AnswerHelp("cnc", true); s.Settle(); Check(f.Installs == 1 && !a.Settings.Value.UseDdraw && Offer(a) == null, "failed download: said, not tried again by itself");
        f.Fails = null; FailStarts(s, a, 2, NoDdraw); a.App.AnswerHelp("cnc", true); s.Settle(); Check(f.Installs == 2 && a.Settings.Value.UseDdraw, "offered again, installed");
        FailStarts(s, a, 2, NoDdraw); Check(a.Game.Options.OwnDdraw && Offer(a) == null, "the game starts with it, nothing more is offered");
        f.There = false; FailStarts(s, a, 1, null); Check(!a.Game.Options.OwnDdraw && f.Installs == 2 && a.Notices[a.Notices.Count - 1] != null && a.Notices.Exists(delegate(string t) { return t.Contains("Không dùng cnc-ddraw"); }), "file taken away: said, not used, not fetched again");
        a.App.RemoveDdraw(); s.Settle(); Check(!a.Settings.Value.UseDdraw, "removed");

        s = Room("Chi"); Client c = s.Clients[0]; c.App.UseDdraw(new FakeDdraw());
        c.App.StartMatch(); s.Until(delegate { return c.Game.Status.Phase == GamePhase.InLobby; }, 60000); c.Game.Slow(); s.Settle(); c.Game.Slow(); s.Settle();
        Check(Offer(c) == null && c.Settings.Value.SlowUps == 2, "slow twice: no question while the game is open");
        c.App.AbortStart(); s.Settle(); c.Game.Close(); s.Run(3000); Check(Offer(c) == "borderless", "then it is offered: " + Offer(c));
        c.App.AnswerHelp("borderless", false); s.Settle(); Check(Offer(c) == null && c.Settings.Value.Display == DisplayMode.Full && c.Settings.Value.HelpSaid == "borderless", "no is no");
        c.App.RemoveDdraw(); s.Settle(); c.App.StartMatch(); s.Until(delegate { return c.Game.Status.Phase == GamePhase.InLobby; }, 60000); c.Game.Slow(); c.Game.Slow(); s.Settle(); c.App.AbortStart(); s.Settle(); c.Game.Close(); s.Run(3000);
        c.App.AnswerHelp("borderless", true); s.Settle(); Check(c.Settings.Value.Display == DisplayMode.Borderless, "yes changes the display");
    }

    static void HelpXArena()
    {
        Console.WriteLine("help: the folder of XArena");
        Sim s = new Sim(); FakeSetupService.NextXArena = "X:\\XArena\\Game\\AoE-HD";
        Client a = s.Add("An"); FakeSetupService.NextXArena = null; a.App.UseDdraw(new FakeDdraw()); a.App.GoHome(); s.Settle(); a.App.CreateRoom("P"); s.Run(1000);
        FailStarts(s, a, 2, NoDdraw); Check(Offer(a) == "xarena", "offered instead of a download: " + Offer(a));
        a.App.AnswerHelp("xarena", true); s.Run(1000); Check(a.Settings.Value.GameDir == "X:\\XArena\\Game\\AoE-HD" && Offer(a) == null, "the folder is changed: " + a.Settings.Value.GameDir);
        FailStarts(s, a, 2, NoDdraw); Check(Offer(a) == null, "it has cnc-ddraw already: nothing more is offered");
    }

    static int Main(string[] only)          // names of tests: only these
    {
        Console.OutputEncoding = new System.Text.UTF8Encoding(false);
        DateTime t0 = DateTime.UtcNow; string standin = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "HLTPlay-standin"); System.IO.Directory.CreateDirectory(standin); System.IO.File.Delete(System.IO.Path.Combine(standin, "net-log.txt"));     // the diary of the last run
        Action[] all = new Action[] { LanguageTest, QuietPeers, HelpOffers, HelpXArena, Invitations, LinksAgree, LinksRefuse, CarryAlways, CarryInMatch, Ip6Choice, Ip6FreesDetour, Diary, SettingsAndNetworkInRoom, SeatsAndKey, Statistics, Alone, HistoryAndCodes, FirstLoserEnds, RemovedAtOnce, NewMatchDropResume, LeaveAndPlayOn, LoadFromHome, HostLoss, Hang,
            LostAndBack, LostTooLong, GamesLoseEachOther, PauseAndLeaveCancelNothing, PlayOnStopsTheCountdown, HostLostTooLong, CutOffPc, CancelWithoutSave, LagLine, EndFromOwnGame };
        foreach (Action test in all)
        {
            if (only.Length > 0 && Array.IndexOf(only, test.Method.Name) < 0) continue;
            try { test(); }
            catch (Exception e) { _fail++; Console.WriteLine("  EXCEPTION: " + e); }
        }
        Sentences.InEnglish();
        Console.WriteLine((_fail == 0 ? "ALL OK: " : "FAILED " + _fail + ", ok ") + _ok + " checks, " + (int)(DateTime.UtcNow - t0).TotalMilliseconds + " ms");
        return _fail;
    }
}
