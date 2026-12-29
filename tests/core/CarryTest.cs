// CarryTest.cs : "always let others go over my PC" and the diary of the network map with its reasons.
using System;
using System.Collections.Generic;
using System.IO;
using DeCheLan;

static partial class CoreTest
{
    static RoomState Ways(string[] nets, params string[] relayed)       // nets = LinkReport.Net of each, relayed = "01" pairs of numbers
    {
        RoomState r = new RoomState { Phase = RoomPhase.Waiting, HostId = "aaaaaaa0x" };
        for (int i = 0; i < nets.Length; i++)
        {
            LinkReport q = new LinkReport { Port = 1, Path = true, Net = nets[i] };
            for (int j = 0; j < nets.Length; j++) if (j != i)
            {
                bool rel = Array.Exists(relayed, delegate(string p) { return p == "" + i + j || p == "" + j + i; });
                q.Lines["aaaaaaa" + j] = new LinkReport.LinkLine { Ms = rel ? 170 : 20, Way = rel ? 'r' : 'd' };
            }
            r.Members.Add(new Member { Id = "aaaaaaa" + i + "x", Nickname = "P" + i, Online = true, Status = new MemberStatus { Links = q.Write() } });
        }
        return r;
    }
    static string WhyOf(RoomState r, string a, string b) { string w = LinkRules.Why(r, LinkRules.Find(LinkRules.Pairs(r), "aaaaaaa" + a, "aaaaaaa" + b)); Sentences.All.Add(w ?? ""); Sentences.All.Add(LinkRules.Warning(r) ?? ""); return w ?? ""; }

    static void CarryAlways()
    {
        Console.WriteLine("links: somebody always says yes");
        FakeWays w = new FakeWays(); w.Ms[FakeWays.K(Ip(1), Ip(2))] = 300; w.Ms[FakeWays.K(Ip(0), Ip(1))] = 60; w.Ms[FakeWays.K(Ip(1), Ip(4))] = 40;      // Dung 40, Em 60, An 80 ms
        Sim s = Net(w, true, "An", "Bao", "Cuong", "Dung", "Em"); Client a = s.Clients[0], d = s.Clients[3], e = s.Clients[4];
        Check(!e.S.Settings.AutoCarry, "off as long as nobody switches it on");
        e.App.SetAutoCarry(true); s.Run(20000);
        Check(e.S.Settings.AutoCarry && e.S.DetourAsk == null && d.S.DetourAsk == null && a.S.DetourAsk == null && Count(Via(s), Detour.Agreed) == 1 && w.Paths[Ip(4)].Forward && w.Paths[Ip(1)].Routes.Count == 1, "no question to anybody, over the one who always agrees although another is quicker: " + Via(s));
        Check(a.S.NetLog.Exists(delegate(NetEvent x) { return x.Text.StartsWith("Đang nối nhờ Em"); }), "the diary says over whom");
        e.App.SetAutoCarry(false); s.Run(3000);
        Check(!w.Paths[Ip(4)].Forward && w.Paths[Ip(1)].Routes.Count == 0 && a.S.DetourAsk != null && a.S.DetourAsk.Pick, "switched off: his PC is free again, the host is asked: " + Via(s));
        d.App.SetAutoCarry(true); s.Run(8000);
        Check(a.S.DetourAsk == null && Count(Via(s), Detour.Agreed) == 1 && w.Paths[Ip(3)].Forward, "another one switches it on: goes on by itself: " + Via(s));
        StartNew(s); d.App.SetAutoCarry(false); s.Run(5000); Check(w.Paths[Ip(3)].Forward, "nothing is taken away inside a match");

        w = new FakeWays(); w.Ms[FakeWays.K(Ip(1), Ip(2))] = 300; s = Net(w, true, "An", "Bao", "Cuong", "Dung"); a = s.Clients[0]; d = s.Clients[3]; a.App.SetAutoCarry(true); d.App.SetAutoCarry(true); s.Run(20000);
        int one = w.Paths[Ip(0)].Forward ? 0 : 3; Check(Count(Via(s), Detour.Agreed) == 1 && w.Paths[Ip(one)].Forward, "the room host can be the one: " + Via(s));
        if (one == 3) { d.App.LeaveRoom(); s.Run(15000); Check(Count(Via(s), Detour.Agreed) == 1 && w.Paths[Ip(0)].Forward && a.S.DetourAsk == null, "he leaves: the next one who always agrees takes it: " + Via(s)); }

        w = new FakeWays { DetourSlow = true }; w.Ms[FakeWays.K(Ip(1), Ip(2))] = 300; s = Net(w, true, "An", "Bao", "Cuong", "Dung", "Em"); a = s.Clients[0]; s.Clients[3].App.SetAutoCarry(true); s.Clients[4].App.SetAutoCarry(true); s.Run(90000);
        string via = Via(s); s.Run(60000); Check(Count(via, Detour.Useless) == 1 && Via(s) == via && a.S.DetourAsk != null, "two who do not help are not tried in turns for ever: " + Via(s));

        w = new FakeWays(); s = Net(w, true, "An", "Bao"); a = s.Clients[0]; w.Paths[Ip(0)].Has = false; w.Paths[Ip(0)].SayNo = true;
        a.App.SetAutoCarry(true); Wait(s, delegate { return w.Paths[Ip(0)].Asked == 1; }); s.Run(1500); Check(!a.S.Settings.AutoCarry, "No to Windows: it stays off");
        w.Paths[Ip(0)].SayNo = false; a.App.SetAutoCarry(true); Wait(s, delegate { return w.Paths[Ip(0)].Has; }); s.Run(1500); Check(a.S.Settings.AutoCarry && w.Paths[Ip(0)].Asked == 2, "Yes: on");
        LinkReport q = LinkReport.Read("1;5;1;0;1;kb6z"); Check(q.Auto && q.Net == "kb6" && LinkReport.Read(q.Write()).Net == "kb6" && !LinkReport.Read("1;5;1;0").Auto && LinkReport.Read("1;5;1;0").Net == "", "report with and without the new parts");
    }

    static void Diary()
    {
        Console.WriteLine("the diary of the network map");
        Check(WhyOf(Ways(new[] { "k", "k", "k" }), "0", "1") == "", "direct: no reason needed");
        string x = WhyOf(Ways(new[] { "kw", "k", "k" }, "01"), "0", "1"); Check(x.StartsWith("Máy P0 đang bật WARP.") && !x.Contains("P1"), "VPN: " + x);
        x = WhyOf(Ways(new[] { "k", "kb", "k" }, "01"), "0", "1"); Check(x.Contains("Máy P1 bị chặn UDP"), "UDP: " + x);
        x = WhyOf(Ways(new[] { "kh", "kn", "" }, "02"), "0", "2"); Check(x.Contains("Có thể do modem của P0") && x.Contains("P2 dùng bản cũ"), "router and an old client: " + x);
        x = WhyOf(Ways(new[] { "k", "k", "k", "k" }, "01", "02"), "0", "1"); Check(x.Contains("P0 vướng với 2 trên 3 người, P1 chỉ vướng với một"), "one has trouble with several: " + x);
        x = WhyOf(Ways(new[] { "kn", "kc", "kup" }, "01"), "0", "1"); Check(x.Contains("Nhà mạng của P1 dùng IP chung") && x.Contains("Có thể do modem của P0 chưa bật UPnP") && x.Contains("P0 vào trang quản lý modem bật UPnP"), "shared address and UPnP: " + x);
        x = LinkRules.Warning(Ways(new[] { "kw", "k", "k", "kn" }, "01", "02")); Check(x == "P0 không nối thẳng được với P1, P2 (170 ms). Máy P0 đang bật WARP.", "the line in the room says who, with whom and why: " + x);
        x = LinkRules.Warning(Ways(new[] { "kn", "kn", "k" }, "01")); Check(x == "P0 và P1 không nối thẳng được với nhau (170 ms). Có thể do modem của P0 chưa bật UPnP (hỏi không thấy trả lời). Có thể do modem của P1 chưa bật UPnP (hỏi không thấy trả lời).", "both the same: " + x);
        x = WhyOf(Ways(new[] { "kr", "kv", "k" }, "01"), "0", "1"); Check(x.Contains("nằm sau một router khác") && x.Contains("đang bật VPN"), "both have something: " + x);
        x = WhyOf(Ways(new[] { "k", "k", "k" }, "01"), "0", "1"); Check(x.StartsWith("Chưa tìm ra"), "nothing to see is said so: " + x);

        string f = Path.Combine(Path.GetTempPath(), "dcl-netlog-" + Guid.NewGuid().ToString("N") + ".txt"); DateTime t = new DateTime(2026, 12, 29, 9, 0, 0, DateTimeKind.Utc);
        try
        {
            LinkDiary l = new LinkDiary(f, delegate { }); RoomState bad = Ways(new[] { "kw", "k", "k" }, "01"), good = Ways(new[] { "k", "k", "k" });
            for (int i = 0; i < 59; i++) l.Step(bad, t = t.AddSeconds(1)); Check(l.All.Count == 0, "a minute is needed for the direct way");
            for (int i = 0; i < 200; i++) l.Step(bad, t = t.AddSeconds(1)); Check(l.All.Count == 1 && l.All[0].Pair == "P0 ↔ P1" && l.All[0].Text.StartsWith("Không nối thẳng được") && l.All[0].Why.Contains("WARP"), "then one line, with the reason");
            for (int i = 0; i < 10; i++) l.Step(good, t = t.AddSeconds(1)); Check(l.All.Count == 2 && l.All[1].Text.StartsWith("Đã nối thẳng") && l.All[1].Why == null, "direct after all: one line");
            for (int i = 0; i < 70; i++) l.Step(bad, t = t.AddSeconds(1)); Check(l.All.Count == 3 && l.All[2].Text.StartsWith("Mất đường nối thẳng"), "and lost again");
            LinkDiary again = new LinkDiary(f, delegate { }); Check(again.All.Count == 3 && again.All[0].Text == l.All[0].Text && again.All[0].TimeUtc == l.All[0].TimeUtc && again.All[0].Why == l.All[0].Why && again.All[1].Why == null, "still there after a new start");
            for (int k = 0; k < 250; k++) { for (int i = 0; i < 7; i++) l.Step(good, t = t.AddSeconds(1)); for (int i = 0; i < 62; i++) l.Step(bad, t = t.AddSeconds(1)); }
            Check(l.All.Count == LinkDiary.Keep && File.ReadAllLines(f).Length <= 2 * LinkDiary.Keep && new LinkDiary(f, delegate { }).All.Count == LinkDiary.Keep, "it does not grow for ever");
            Sentences.From(l.All, 0);
        }
        finally { File.Delete(f); }
    }
}
