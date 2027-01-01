// Ip6Test.cs : IPv6 of the home card (0.3.18): the question with three answers, what the service is asked for, a router that hands out none,
// and the detour that ends in the waiting room once the two have a direct way of their own.
using System;
using System.Collections.Generic;
using HLTPlay;

static partial class CoreTest
{
    static void Peers(Sim s, params string[] relayed)       // everybody is in the group; relayed = "12" pairs that ZeroTier reaches over a server only
    {
        for (int i = 0; i < s.Clients.Count; i++)
        {
            VlanState v = new VlanState { Phase = VlanPhase.Ready, Ip = Ip(i), Net = "k" };
            for (int j = 0; j < s.Clients.Count; j++) if (j != i) v.Peers.Add(new VlanPeer { Ip = Ip(j), LatencyMs = 20, Direct = !Array.Exists(relayed, delegate(string p) { return p == "" + i + j || p == "" + j + i; }) });
            s.Clients[i].Vlan.Put(v);
        }
        s.Settle();
    }
    static Ip6State Card(bool bound, bool global) { return new Ip6State { Card = "Ethernet", CardId = "{11111111-2222-3333-4444-555555555555}", Gate = "192.168.1.1", Bound = bound, Local = bound, Global = global, Gateway = global }; }
    static string NetOf(Sim s, int who) { LinkReport r = LinkReport.Read(s.Clients[0].S.Room.Members.Find(delegate(Member m) { return m.Id == s.Clients[who].S.MyId; }).Status.Links); return r == null ? null : r.Net; }

    static void Ip6Choice()
    {
        Console.WriteLine("ip6: the question, the three answers, a router without IPv6");
        FakeWays w = new FakeWays(); w.Ms[FakeWays.K(Ip(1), Ip(2))] = 170;
        Sim s = Net(w, true, "An", "Bao", "Cuong"); Client a = s.Clients[0], b = s.Clients[1], c = s.Clients[2];
        w.Paths[Ip(1)].Six = Card(false, false); w.Paths[Ip(2)].Six = Card(true, true);
        Peers(s, "12"); s.Run(14000);
        Check(b.S.Ip6Ask != null && b.S.Ip6Ask.Contains("Cuong") && !b.S.Ip6Ask.Contains("An"), "the one whose card has it off is asked, with the names he has no direct way to: " + b.S.Ip6Ask);
        Check(a.S.Ip6Ask == null && c.S.Ip6Ask == null && w.Paths[Ip(1)].SixOrders.Count == 0, "nobody else is asked, nothing is switched before an answer");
        Check(NetOf(s, 1) == "ko" && NetOf(s, 2) == "k", "the others see: off in Windows / nothing to say: " + NetOf(s, 1) + " " + NetOf(s, 2));

        b.App.SetIp6(0); s.Run(8000); Check(b.S.Ip6Ask == null && b.S.Settings.Ip6Mode == 0 && w.Paths[Ip(1)].SixOrders.Count == 0, "not now: no question again in this run, nothing chosen");
        b.App.SetIp6(2); s.Run(1500); Wait(s, delegate { return w.Paths[Ip(1)].SixOrders.Count == 1; }); s.Run(1500);
        Check(b.S.Settings.Ip6Mode == 2 && b.S.Settings.Ip6Ours && w.Paths[Ip(1)].Six.Bound && w.Paths[Ip(1)].SixOrders[0] == "on", "only while the program runs: switched on at once, and remembered as ours");
        w.Paths[Ip(1)].Six.Global = true; s.Run(12000);
        Check(NetOf(s, 1) == "k" && b.S.Ip6Note != null && b.S.Ip6Note.StartsWith("IPv6 đã bật") && w.Paths[Ip(1)].SixOrders.Count == 1, "address is there: sign gone, the settings say that the group needs a moment: " + b.S.Ip6Note);
        b.App.SetIp6(3); s.Run(1500); Wait(s, delegate { return w.Paths[Ip(1)].SixOrders.Count == 2; }); s.Run(1500);
        Check(b.S.Settings.Ip6Mode == 3 && !b.S.Settings.Ip6Ours && !w.Paths[Ip(1)].Six.Bound && w.Paths[Ip(1)].SixOrders[1] == "off", "never: what we switched on is switched off again");
        s.Run(130000); Check(w.Paths[Ip(1)].SixOrders.Count == 2 && b.S.Ip6Ask == null, "and it stays so, no question any more");
        Check(c.S.Ip6Fixed && c.S.Ip6Note != null && c.S.Ip6Note.Contains("sẵn"), "a card that has it by itself leaves nothing to choose: " + c.S.Ip6Note);

        // a router that hands out none: back as it was, told once, not tried again on this network
        w = new FakeWays(); s = Net(w, true, "An", "Bao"); a = s.Clients[0]; b = s.Clients[1]; w.Paths[Ip(1)].Six = Card(false, false); Peers(s);
        b.App.SetIp6(1); s.Run(1500); Wait(s, delegate { return w.Paths[Ip(1)].SixOrders.Count == 1; }); s.Run(20000);
        Check(w.Paths[Ip(1)].Six.Bound && w.Paths[Ip(1)].SixOrders.Count == 1 && b.S.Ip6Note != null && b.S.Ip6Note.StartsWith("Đã bật, đang chờ"), "on, waiting for an address: " + b.S.Ip6Note);
        s.Run(25000); Wait(s, delegate { return w.Paths[Ip(1)].SixOrders.Count == 2; }); s.Run(1500);
        Check(!w.Paths[Ip(1)].Six.Bound && (b.S.Settings.Ip6None ?? "").StartsWith("192.168.1.1|") && !b.S.Settings.Ip6Ours && b.S.Settings.Ip6Mode == 1, "no address after half a minute: switched off again and written down: " + b.S.Settings.Ip6None);
        Check(b.Notices.Exists(delegate(string n) { return n.Contains("không cấp IPv6"); }), "and said once");
        s.Run(200000); Check(w.Paths[Ip(1)].SixOrders.Count == 2 && b.S.Ip6Note != null && b.S.Ip6Note.Contains("không cấp"), "not tried again on this network: " + b.S.Ip6Note);
        b.App.SetIp6(1); s.Run(1500); Wait(s, delegate { return w.Paths[Ip(1)].SixOrders.Count == 3; }); Check(w.Paths[Ip(1)].SixOrders[2] == "on", "choosing it again tries once more");

        // the service is too old or missing: Windows is asked once, right after the choice; a No changes nothing on the card
        w = new FakeWays(); s = Net(w, true, "An", "Bao"); b = s.Clients[1]; w.Paths[Ip(1)].Six = Card(false, false); w.Paths[Ip(1)].Has = false; w.Paths[Ip(1)].SayNo = true; Peers(s);
        b.App.SetIp6(2); s.Run(1500); Wait(s, delegate { return w.Paths[Ip(1)].Asked == 1; }); s.Run(70000);
        Check(w.Paths[Ip(1)].SixOrders.Count == 0 && w.Paths[Ip(1)].Asked == 1 && b.S.Ip6Note != null && b.S.Ip6Note.StartsWith("Chưa bật được"), "No to Windows: nothing switched, not asked again by itself: " + b.S.Ip6Note);
        w.Paths[Ip(1)].SayNo = false; b.App.SetIp6(2); s.Run(1500); Wait(s, delegate { return w.Paths[Ip(1)].SixOrders.Count == 1; }); Check(w.Paths[Ip(1)].Asked == 2 && w.Paths[Ip(1)].Has, "chosen again, Yes: installed and switched on");

        // the end of the program: "only while it runs" takes its switch back, "on" leaves it
        s.Run(1500); b.App.Dispose();
        Check(w.Paths[Ip(1)].SixOrders.Count == 2 && w.Paths[Ip(1)].SixOrders[1] == "off" && !w.Paths[Ip(1)].Six.Bound, "only while the program runs: off again when it ends: " + string.Join(" ", w.Paths[Ip(1)].SixOrders.ToArray()));
        w = new FakeWays(); s = Net(w, true, "An", "Bao"); b = s.Clients[1]; w.Paths[Ip(1)].Six = Card(false, false); Peers(s);
        b.App.SetIp6(1); s.Run(1500); Wait(s, delegate { return w.Paths[Ip(1)].SixOrders.Count == 1; }); w.Paths[Ip(1)].Six.Global = true; s.Run(1500); b.App.Dispose();
        Check(w.Paths[Ip(1)].SixOrders.Count == 1 && w.Paths[Ip(1)].Six.Bound, "on: stays on when the program ends");
    }

    /// <summary>Unit level: the planner alone, with reports made by hand.</summary>
    static void Ip6FreesDetour()
    {
        Console.WriteLine("ip6: a detour ends when the two have a direct way of their own");
        LinkReport q = LinkReport.Read("1;5;1;0;1;k6ox;aaaaaaa1.aaaaaaa2.zz"); Check(q != null && q.Net == "k6ox" && q.Free.Count == 2 && q.Free.Contains("aaaaaaa2") && LinkReport.Read(q.Write()).Free.Count == 2, "report with the direct ways under a detour");
        Check(new LinkReport { Port = 5, Path = true, Net = "k" }.Write() == "1;5;1;0;0;k", "nothing to say: the report is as before");

        DateTime t = new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc); List<string> log = new List<string>(); Action<string> say = delegate(string x) { log.Add(x); };
        Func<char, int, bool, bool, bool, RoomState> room = delegate(char way, int ms, bool free0, bool free1, bool slowDirect)
        {
            RoomState r = new RoomState { Phase = RoomPhase.Waiting, HostId = "aaaaaaa2x" };
            for (int i = 0; i < 3; i++)
            {
                LinkReport rep = new LinkReport { Port = 1, Path = true, Forward = i == 2, Auto = i == 2, Net = "k" };
                for (int j = 0; j < 3; j++) if (j != i) { bool pair = i + j == 1; rep.Lines["aaaaaaa" + j] = new LinkReport.LinkLine { Ms = pair ? ms : 20, Way = pair ? way : 'd' }; }
                if ((i == 0 && free0) || (i == 1 && free1)) rep.Free.Add("aaaaaaa" + (1 - i));
                r.Members.Add(new Member { Id = "aaaaaaa" + i + "x", Nickname = "P" + i, Online = true, Ip = "29.0.0." + (i + 1), Status = new MemberStatus { Links = rep.Write() } });
            }
            return r;
        };
        Func<DetourPlanner, RoomState, int, string> run = delegate(DetourPlanner p, RoomState r, int seconds) { for (int i = 0; i < seconds; i++) { t = t.AddSeconds(1); r.Via = p.Step(r, t, say); } return r.Via ?? ""; };

        DetourPlanner pl = new DetourPlanner(); RoomState rm = room('r', 170, false, false, false);
        Func<DetourPlanner, RoomState, string, string> yes = delegate(DetourPlanner p, RoomState r, string v) { r.Via = v; return p.Answer(r, "aaaaaaa2x", Detour.Read(v)[0].Key, true); };     // the client of the one in the middle agrees by itself
        string via = yes(pl, rm, run(pl, rm, 12)); Check(Count(via, Detour.Agreed) == 1 && via.Contains(">aaaaaaa2>"), "over a server: the one who always agrees carries them: " + via);
        rm = room('v', 40, false, false, false); rm.Via = via; via = run(pl, rm, 40); Check(Count(via, Detour.Agreed) == 1, "the detour works and stays: " + via);
        rm = room('v', 40, true, false, false); rm.Via = via; via = run(pl, rm, 30); Check(Count(via, Detour.Agreed) == 1, "one end alone has a direct way: stays: " + via);
        rm = room('v', 40, true, true, false); rm.Via = via; via = run(pl, rm, 8); Check(Count(via, Detour.Agreed) == 1, "both have it, but not for 10 s yet: " + via);
        via = run(pl, rm, 4); Check(via == "" && log.Exists(delegate(string x) { return x.Contains("direct way of their own"); }), "both for 10 s: the detour ends: '" + via + "'");
        rm = room('d', 25, false, false, false); via = run(pl, rm, 60); Check(via == "", "the direct way is good: nothing more happens");
        rm = room('r', 170, false, false, false); via = yes(pl, rm, run(pl, rm, 12)); Check(Count(via, Detour.Agreed) == 1, "it goes over a server again: detour again: " + via);
        rm = room('v', 40, true, true, false); rm.Via = via; via = run(pl, rm, 60); Check(Count(via, Detour.Agreed) == 1 && log.Exists(delegate(string x) { return x.Contains("is no good"); }), "and this time it stays, whatever the two say: " + via);

        pl = new DetourPlanner(); rm = room('d', 300, false, false, true); via = yes(pl, rm, run(pl, rm, 12)); Check(Count(via, Detour.Agreed) == 1, "a slow direct way gets a detour too: " + via);
        rm = room('v', 40, true, true, false); rm.Via = via; via = run(pl, rm, 60); Check(Count(via, Detour.Agreed) == 1, "that one never ends for a direct way: it had one and it was bad: " + via);

        pl = new DetourPlanner(); rm = room('r', 170, false, false, false); via = yes(pl, rm, run(pl, rm, 12)); rm = room('v', 40, true, true, false); rm.Via = via; rm.Phase = RoomPhase.Playing; rm.Plan = new MatchPlan();
        via = run(pl, rm, 60); Check(Count(via, Detour.Agreed) == 1, "nothing ends inside a match: " + via);

        string x1 = WhyOf(Ways(new[] { "kn6", "kho", "k" }, "01"), "0", "1"); Check(x1.Contains("IPv6: P0 có, P1 đang tắt trong Windows.") && x1.Contains("P1 chọn Bật") && !x1.Contains("bật IPv6 trong trang"), "off in Windows is said so: " + x1);
        x1 = WhyOf(Ways(new[] { "kn6", "khx", "k" }, "01"), "0", "1"); Check(x1.Contains("modem nhà P1 không cấp") && !x1.Contains("chọn Bật"), "a router that hands out none: " + x1);
        x1 = WhyOf(Ways(new[] { "kno", "khx", "k" }, "01"), "0", "1"); Check(x1.Contains("IPv6: P0 đang tắt trong Windows.") && x1.Contains("IPv6: modem nhà P1 không cấp.") && x1.Contains("P0 chọn Bật"), "one each: " + x1);
    }
}
