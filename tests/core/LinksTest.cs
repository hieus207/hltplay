// LinksTest.cs : pairs of players, the detour over a third one and all its questions, with a net made of numbers.
using System;
using System.Collections.Generic;
using HLTPlay;

/// <summary>The net between the fake PCs: ms and loss of every pair, and what a detour makes of it.</summary>
sealed class FakeWays
{
    public readonly Dictionary<string, int> Ms = new Dictionary<string, int>(), Loss = new Dictionary<string, int>();
    public readonly Dictionary<string, FakePath> Paths = new Dictionary<string, FakePath>();      // by ip
    public bool DetourSlow;
    public static string K(string a, string b) { return string.CompareOrdinal(a, b) < 0 ? a + b : b + a; }
    public int One(string a, string b) { int v; return Ms.TryGetValue(K(a, b), out v) ? v : 20; }
    public int Way(string a, string b)
    {
        FakePath p; string hop, back;
        if (Paths.TryGetValue(a, out p) && p.Routes.TryGetValue(b, out hop))
        {
            if (!Paths[hop].Forward || !Paths[b].Routes.TryGetValue(a, out back) || back != hop) return -1;
            return DetourSlow ? 900 : One(a, hop) + One(hop, b);
        }
        return One(a, b);
    }
}

sealed class FakeProbe : ILinkProbe
{
    readonly FakeWays _w; string _ip; List<LinkPeer> _p = new List<LinkPeer>();
    public FakeProbe(FakeWays w) { _w = w; }
    public int Port { get; private set; }
    public void Start(string id, string ip) { _ip = ip; Port = 47803; }
    public void Stop() { Port = 0; _p.Clear(); }
    public void SetPeers(List<LinkPeer> peers) { _p = peers; }
    public List<LinkResult> Results()
    {
        List<LinkResult> r = new List<LinkResult>();
        foreach (LinkPeer p in _p) { int l; _w.Loss.TryGetValue(FakeWays.K(_ip, p.Ip), out l); int ms = _w.Way(_ip, p.Ip); r.Add(new LinkResult { Id = p.Id, Ms = ms, Loss = ms < 0 ? 100 : l }); }
        return r;
    }
    public void Dispose() { Stop(); }
}

sealed class FakePath : IPathService
{
    public Dictionary<string, string> Routes = new Dictionary<string, string>(); public bool Forward, Has, SayNo, Aged; public int Asked;
    public bool Installed { get { return Has; } }
    public bool Old { get { return Has && Aged; } }
    public bool Fits(string ip) { return true; }
    public string InstallWithAdmin() { Asked++; if (SayNo) return "không"; Has = true; Aged = false; return null; }
    public void Want(Dictionary<string, string> routes, bool forward) { Routes = new Dictionary<string, string>(routes); Forward = forward; }
    public bool Forwarding { get { return Forward; } }
    public Ip6State Six = new Ip6State(); public bool SixReady = true; public string SixNo; public List<string> SixOrders = new List<string>();
    public Ip6State Ip6Look() { return Six; }
    public bool Ip6Ready { get { return Has && SixReady; } }
    public string Ip6(bool on) { SixOrders.Add(on ? "on" : "off"); if (SixNo != null) return SixNo; if (Six.Card != null) { Six.Bound = on; if (!on) Six.Global = false; } return null; }
    public void Dispose() { Routes.Clear(); Forward = false; }
}

static partial class CoreTest
{
    static Person Who(Client c, string name) { return c.S.People.Find(delegate(Person p) { return p.Nickname == name; }); }

    static void Invitations()
    {
        Console.WriteLine("people of the network and invitations");
        Sim s = Room("An", "Bao"); Client a = s.Clients[0], b = s.Clients[1], c = s.Add("Cuong"), d = s.Add("Dung"); c.App.GoHome(); d.App.GoHome(); s.Run(2500);
        Check(a.S.People.Count == 3 && Who(a, "Cuong").State == PersonState.Free && Who(a, "Bao").State == PersonState.InRoom && Who(c, "An").RoomName == "Phòng thử", "everybody sees names and states");
        a.App.Invite(Who(a, "Cuong").Id); s.Run(500);
        Check(Who(a, "Cuong").Invite == "got" && c.S.InviteAsk != null && c.S.InviteAsk.FromName == "An" && c.S.InviteAsk.Players == 2, "the invitation arrives");
        b.App.Invite(Who(b, "Cuong").Id); s.Run(500);
        Check(Who(b, "Cuong").Invite == "busy" && c.S.InviteAsk.FromName == "An", "a second one at the same time: busy");
        c.App.AnswerInvite(c.S.InviteAsk.Key, false); s.Run(500);
        Check(Who(a, "Cuong").Invite == "no" && c.S.InviteAsk == null && c.S.Page == Page.Home, "later: the inviter sees it");
        s.Run(22000); Check(Who(a, "Cuong").Invite == null, "after 20 s he may be asked again");
        a.App.Invite(Who(a, "Cuong").Id); s.Run(500); c.App.AnswerInvite(c.S.InviteAsk.Key, true); s.Run(1500);
        Check(c.S.Page == Page.Room && a.S.Room.Members.Count == 3 && Who(a, "Cuong").State == PersonState.InRoom, "yes: he is in the room");
        d.Rooms.Deaf = true; b.App.Invite(Who(b, "Dung").Id); s.Run(500); Check(Who(b, "Dung").Invite == "sent", "sent, no answer yet");
        s.Run(7000); Check(Who(b, "Dung").Invite == "lost", "did not arrive: said so");
        d.Rooms.Deaf = false; b.App.Invite(Who(b, "Dung").Id); s.Run(500); Check(d.S.InviteAsk != null, "asked again"); s.Run(62000);
        Check(d.S.InviteAsk == null && Who(b, "Dung").Invite == null, "no answer for a minute: the question goes away");
        s.Run(500); a.App.StartMatch(); s.Run(3000);
        Check(Who(d, "An").State == PersonState.Playing, "in the match: playing"); a.App.Invite(Who(a, "Dung").Id); s.Run(500); Check(d.S.InviteAsk == null, "no invitations out of a running match");
    }

    static string Ip(int i) { return "10.0.0." + (i + 1); }

    /// <summary>A room whose clients measure; the pair 1-2 (Bao, Cuong) is bad. An is the room host.</summary>
    static Sim Net(FakeWays w, bool service, params string[] names)
    {
        Sim s = Room(names);
        for (int i = 0; i < names.Length; i++)
        {
            FakePath p = new FakePath { Has = service }; w.Paths[Ip(i)] = p; s.Clients[i].App.UseLinks(new FakeProbe(w), p);
        }
        s.Settle(); return s;
    }

    static string Via(Sim s) { return s.Clients[0].S.Room.Via ?? ""; }
    static int Count(string v, char state) { int n = 0; foreach (Detour d in Detour.Read(v)) if (d.State == state) n++; return n; }

    static void LinksAgree()
    {
        Console.WriteLine("links: a bad pair, the one in the middle says yes");
        FakeWays w = new FakeWays(); w.Ms[FakeWays.K(Ip(1), Ip(2))] = 300; w.Ms[FakeWays.K(Ip(0), Ip(1))] = 60;       // Dung (3) is nearer than An (0)
        Sim s = Net(w, true, "An", "Bao", "Cuong", "Dung"); w.Paths[Ip(3)].Has = false; Client a = s.Clients[0], b = s.Clients[1], c = s.Clients[2], d = s.Clients[3];
        s.Run(4000);
        Check(a.S.LinkWarn != null && a.S.LinkWarn.Contains("300 ms") && c.S.LinkWarn != null, "everybody reads which pair is bad: " + a.S.LinkWarn);
        Check(Via(s) == "", "no question after 4 s");
        s.Run(9000);
        Check(d.S.DetourAsk != null && !d.S.DetourAsk.Pick && a.S.DetourAsk == null && b.S.DetourAsk == null && c.S.DetourAsk == null, "only the best one in the middle is asked: " + Via(s));
        Check(d.S.DetourAsk != null && d.S.DetourAsk.Text.Contains("40 ms") && d.S.DetourAsk.Text.Contains("Yes/No"), "he reads the ping over his PC and that Windows asks once");
        Check(w.Paths[Ip(1)].Routes.Count == 0 && !w.Paths[Ip(3)].Forward, "nothing is changed before the yes");
        d.App.AnswerDetour(d.S.DetourAsk.Key, true); Wait(s, delegate { return w.Paths[Ip(3)].Has; });
        s.Run(2500);
        Check(w.Paths[Ip(3)].Asked == 1 && d.S.DetourAsk == null && Count(Via(s), Detour.Agreed) == 1, "yes: Windows asked once, agreed: " + Via(s));
        s.Run(6000);
        Check(w.Paths[Ip(1)].Routes[Ip(2)] == Ip(3) && w.Paths[Ip(2)].Routes[Ip(1)] == Ip(3) && w.Paths[Ip(3)].Forward && w.Paths[Ip(3)].Routes.Count == 0 && !w.Paths[Ip(0)].Forward, "ways set on both ends, the middle passes on");
        Check(a.S.LinkWarn == null, "no warning any more: " + a.S.LinkWarn);
        s.Run(60000);
        Check(Count(Via(s), Detour.Agreed) == 1 && w.Paths[Ip(1)].Asked == 0, "stays so for a minute");
        StartNew(s); s.Run(20000);
        Check(w.Paths[Ip(1)].Routes.Count == 1, "stays so in the match");
        d.App.LeaveRoom(); s.Run(4000);
        Check(w.Paths[Ip(1)].Routes.Count == 0 && !w.Paths[Ip(3)].Forward && Via(s) == "", "the middle leaves: everything taken back");
        Check(a.S.DetourAsk == null, "no question while a match runs");
    }

    static void LinksRefuse()
    {
        Console.WriteLine("links: refused, the host names another one, silence, ZeroTier");
        FakeWays w = new FakeWays(); w.Ms[FakeWays.K(Ip(1), Ip(2))] = 300; w.Ms[FakeWays.K(Ip(0), Ip(1))] = 60; w.Ms[FakeWays.K(Ip(1), Ip(4))] = 40;
        Sim s = Net(w, true, "An", "Bao", "Cuong", "Dung", "Em"); Client a = s.Clients[0], b = s.Clients[1], d = s.Clients[3], e = s.Clients[4];
        s.Run(13000);
        d.App.AnswerDetour(d.S.DetourAsk.Key, false); s.Run(1500);
        DetourAsk q = a.S.DetourAsk;
        Check(q != null && q.Pick && q.Title.Contains("Bao") && q.Text.Contains("Dung đã từ chối") && d.S.DetourAsk == null, "the host is asked: " + (q == null ? "-" : q.Text));
        Check(q != null && q.Choices.Count == 2 && q.Choices[0].Name == "Em" && q.Choices[0].Ms == 60 && q.Choices[1].Name == "An" && q.Choices[1].Ms == 80, "others with their ping, best first, not the one who refused");
        Check(q != null && q.Stay.StartsWith("Để nguyên") && q.Stay.Contains("300 ms"), "leave it, with its ping: " + (q == null ? "-" : q.Stay));
        a.App.PickDetour(q.Key, q.Choices[0].Id); s.Run(1500);
        Check(e.S.DetourAsk != null && !e.S.DetourAsk.Pick && a.S.DetourAsk == null, "the named one is asked");
        s.Run(62000);
        Check(e.S.DetourAsk == null && a.S.DetourAsk != null && a.S.DetourAsk.Text.Contains("Em không trả lời"), "no answer for a minute: the host again");
        a.App.PickDetour(a.S.DetourAsk.Key, null); s.Run(90000);
        Check(a.S.DetourAsk == null && d.S.DetourAsk == null && e.S.DetourAsk == null && Count(Via(s), Detour.Left) == 1, "ZeroTier chosen: nobody is asked again");
        Check(w.Paths[Ip(1)].Routes.Count == 0 && a.S.LinkWarn != null, "nothing changed, the warning stays");

        // 0.3.8: the host decides on the network map, also without having been asked
        string ka = LinkRules.Short(b.S.MyId), kb = LinkRules.Short(s.Clients[2].S.MyId), kd = LinkRules.Short(d.S.MyId);
        b.App.SetDetour(ka, kb, kd); s.Run(1500);
        Check(d.S.DetourAsk == null && Count(Via(s), Detour.Left) == 1, "map: only the host can set it");
        a.App.SetDetour(ka, kb, kd); s.Run(1500);
        Check(d.S.DetourAsk != null && !d.S.DetourAsk.Pick && a.S.DetourAsk == null && Count(Via(s), Detour.Asked) == 1, "map: the named one is asked, also one who refused before: " + Via(s));
        d.App.AnswerDetour(d.S.DetourAsk.Key, false); s.Run(1500);
        Check(d.S.DetourAsk == null && a.S.DetourAsk != null && a.S.DetourAsk.Pick, "map: refused, the host has to choose again");
        a.App.SetDetour(kb, ka, kd); s.Run(1500);
        Check(d.S.DetourAsk != null && a.S.DetourAsk == null, "map: the same one again, the question is there again");
        d.App.AnswerDetour(d.S.DetourAsk.Key, true); s.Run(6000);
        Check(Count(Via(s), Detour.Agreed) == 1 && w.Paths[Ip(3)].Forward && w.Paths[Ip(1)].Routes.Count == 1 && a.S.LinkWarn == null, "map: agreed and in use: " + Via(s));
        a.App.SetDetour(ka, kb, null); s.Run(5000);
        Check(Count(Via(s), Detour.Left) == 1 && !w.Paths[Ip(3)].Forward && w.Paths[Ip(1)].Routes.Count == 0, "map: taken back, the old way again: " + Via(s));
        s.Run(60000); Check(d.S.DetourAsk == null && e.S.DetourAsk == null && a.S.DetourAsk == null, "map: nobody is asked after that");
        a.App.SetDetour(ka, kb, LinkRules.Short(a.S.MyId)); s.Run(5000);
        Check(Count(Via(s), Detour.Agreed) == 1 && w.Paths[Ip(0)].Forward && a.S.DetourAsk == null, "map: the host over himself needs no question");
        a.App.SetDetour(ka, kb, null); s.Run(3000); w.Paths[Ip(0)].Has = false; int asked = w.Paths[Ip(0)].Asked;
        a.App.SetDetour(ka, kb, LinkRules.Short(a.S.MyId)); Wait(s, delegate { return w.Paths[Ip(0)].Has; }); s.Run(5000);
        Check(w.Paths[Ip(0)].Asked == asked + 1 && w.Paths[Ip(0)].Forward && Count(Via(s), Detour.Agreed) == 1, "map: the host without the service is asked by Windows: " + Via(s));
        string via = Via(s); StartNew(s); a.App.SetDetour(ka, kb, null); s.Run(3000); Check(Via(s) == via, "map: nothing is changed during a match");

        Console.WriteLine("links: the host names himself; the detour does not help; an end refuses the service");
        w = new FakeWays { DetourSlow = true }; w.Ms[FakeWays.K(Ip(1), Ip(2))] = 300; w.Ms[FakeWays.K(Ip(0), Ip(1))] = 60;
        s = Net(w, true, "An", "Bao", "Cuong", "Dung"); a = s.Clients[0]; b = s.Clients[1]; d = s.Clients[3];
        s.Run(13000); d.App.AnswerDetour(d.S.DetourAsk.Key, false); s.Run(1500);
        a.App.PickDetour(a.S.DetourAsk.Key, LinkRules.Short(a.S.MyId)); s.Run(4000);
        Check(w.Paths[Ip(0)].Forward && w.Paths[Ip(1)].Routes.Count == 1 && a.S.DetourAsk == null, "naming himself is a yes");
        s.Run(25000);
        Check(!w.Paths[Ip(0)].Forward && w.Paths[Ip(1)].Routes.Count == 0 && a.S.DetourAsk != null && a.S.DetourAsk.Text.Contains("không nhanh hơn"), "does not help: taken back, the host is asked: " + Via(s));

        w = new FakeWays(); w.Ms[FakeWays.K(Ip(0), Ip(1))] = 400;                                       // the host is one end himself
        s = Net(w, true, "An", "Bao", "Cuong"); a = s.Clients[0]; b = s.Clients[1]; Client c = s.Clients[2]; w.Paths[Ip(1)].Has = false; w.Paths[Ip(2)].Has = false; w.Paths[Ip(2)].SayNo = true;
        s.Run(20000);
        Check(Via(s) == "" && c.S.DetourAsk == null && a.S.LinkWarn.Contains("thì Bao vào Cài đặt"), "an end without the service: nobody is asked, the line says what to do: " + a.S.LinkWarn);
        b.App.InstallPath(); Wait(s, delegate { return w.Paths[Ip(1)].Has; }); s.Run(4000);
        Check(c.S.DetourAsk != null, "installed: now the one in the middle is asked");
        c.App.AnswerDetour(c.S.DetourAsk.Key, true); Wait(s, delegate { return w.Paths[Ip(2)].Asked == 1; }); s.Run(2500);
        Check(Count(Via(s), Detour.Refused) == 1 && a.S.DetourAsk != null && !w.Paths[Ip(2)].Forward, "he says No to Windows: the same as a refusal: " + Via(s));

        w = new FakeWays(); w.Ms[FakeWays.K(Ip(0), Ip(1))] = 400; w.Ms[FakeWays.K(Ip(0), Ip(2))] = 380; // the room host has a bad line: nobody can help
        s = Net(w, true, "An", "Bao", "Cuong"); s.Run(30000);
        Check(Via(s) == "" && s.Clients[1].S.DetourAsk == null && s.Clients[2].S.DetourAsk == null && s.Clients[1].S.LinkWarn != null, "no good way over anybody: only the warning");

        // the service comes with the group network; who has that from an older client is asked by Windows once
        s = new Sim(); a = s.Add("An"); FakePath fp = new FakePath { SayNo = true }; a.App.UseLinks(new FakeProbe(w), fp); a.App.GoHome(); s.Run(5000);
        Check(fp.Asked == 0 && !a.S.PathMissing, "no group network: no question");
        a.Vlan.Set(VlanPhase.NoGroup, null); Wait(s, delegate { return a.S.Page != Page.Home; }); s.Run(5000);
        Check(fp.Asked == 1 && a.S.PathMissing, "group network without the service: Windows is asked once (" + fp.Asked + ", " + a.S.Page + ")");
        s.Run(30000); a.App.Kill(); s.Clients.Clear(); b = s.Add("An", a); b.Vlan.Set(VlanPhase.NoGroup, null); b.App.UseLinks(new FakeProbe(w), fp); b.App.GoHome(); s.Run(10000);
        Check(fp.Asked == 1 && b.S.PathMissing, "never again by itself, also after a new start");
        fp.SayNo = false; b.App.InstallPath(); Wait(s, delegate { return fp.Has; }); s.Run(2000);
        Check(fp.Asked == 2 && !b.S.PathMissing, "the button on the setup page installs it");

        // 0.3.6: a service from an older client is asked for once more; groups that were only silenced are left while the window is hidden and nobody plays
        s = new Sim(); a = s.Add("An"); fp = new FakePath { Has = true, Aged = true, SayNo = true }; a.App.UseLinks(new FakeProbe(w), fp); a.App.GoHome(); a.Vlan.Set(VlanPhase.Ready, "29.1.1.1"); s.Run(5000);
        Check(fp.Asked == 1 && a.S.PathMissing && a.S.PathOld, "service from an older client: asked once"); s.Run(20000); Check(fp.Asked == 1, "and not again after a No");
        fp.SayNo = false; a.App.InstallPath(); Wait(s, delegate { return !fp.Aged; }); s.Run(2000); Check(!a.S.PathMissing && !a.S.PathOld, "the button brings the new one");
        s.Run(120000); Check(!a.Vlan.Calls.Contains("tidy"), "open window: old groups stay silenced"); a.App.WindowHidden(true); s.Run(30000); a.App.WindowHidden(false); s.Run(60000); Check(!a.Vlan.Calls.Contains("tidy"), "opened again in time: nothing");
        a.App.WindowHidden(true); s.Run(70000); Check(a.Vlan.Calls.FindAll(delegate(string x) { return x == "tidy"; }).Count == 1, "hidden for a minute: tidied"); s.Run(200000); Check(a.Vlan.Calls.FindAll(delegate(string x) { return x == "tidy"; }).Count == 1, "once per group");
        a.App.SetCloseQuits(true); a.App.TrayTold(); s.Run(500); Check(a.S.Settings.CloseQuits && a.S.Settings.TrayTold, "choice for the X is kept");
        a.App.SetPlainLook(true); a.App.SetAutoCarry(true); a.App.SetDisplay(DisplayMode.Window); s.Run(500); Check(a.S.Settings.CloseQuits && a.S.Settings.PlainLook && a.S.Settings.AutoCarry && a.S.Settings.Display == DisplayMode.Window, "one choice in the settings leaves the others alone");
        a.App.SetPlainLook(false); a.App.SetAutoCarry(false); s.Run(500); Check(a.S.Settings.CloseQuits && !a.S.Settings.PlainLook && !a.S.Settings.AutoCarry && a.S.Settings.Display == DisplayMode.Window, "also when it is taken back");

        // reports from other PCs are not trusted
        Check(LinkReport.Read("1;99999;1;1") == null && LinkReport.Read("x") == null && LinkReport.Read("1;5;1;1|abc,1,1,d").Lines.Count == 0, "bad reports are left out");
        Check(Detour.Read("a>b>c:y,12345678>12345678>87654321:y").Count == 0, "bad detours are left out");
    }

    static void Wait(Sim s, Func<bool> cond) { for (int i = 0; i < 200 && !cond(); i++) { System.Threading.Thread.Sleep(10); s.Settle(); } System.Threading.Thread.Sleep(30); s.Settle(); }
}
