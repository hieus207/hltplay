// CancelTest.cs : a match that cannot go on (somebody cannot be reached for 30 seconds) is cancelled for everybody and the room is set to go on
// from the save; the line in the game that says whose connection holds the match up; the end of a match as the own game shows it.
using System;
using System.Collections.Generic;
using DeCheLan;

static partial class CoreTest
{
    const int Never = 100000000;                 // a standstill that only the test ends

    static FakeGames.Session Match(Sim s, Client a) { return s.Games.Sessions[a.S.Room.Plan.SessionName]; }
    static bool Did(Client c, string call) { return c.Game.Calls.Contains(call); }
    static bool Open(Client c) { return CoreUtil.IsInMatch(c.S.Game.Phase); }

    /// <summary>Runs until so much time has passed since t0.</summary>
    static void RunTo(Sim s, DateTime t0, int ms) { int left = ms - (int)(s.Clock.Now - t0).TotalMilliseconds; if (left > 0) s.Run(left); }

    static bool Resumes(Sim s, Client host, int clock)
    {
        host.App.StartMatch();
        return s.Until(delegate { return Phase(host) == RoomPhase.Playing && AllGames(s, GamePhase.Paused); }, 30000) && host.S.Room.Plan.Attempt == 2 && host.S.Game.WorldTimeMs == clock;
    }

    // ---------------------------------------------------------------- lost for less than 30 seconds
    static void LostAndBack()
    {
        Console.WriteLine("cancel: a player is away for 29 seconds and comes back");
        Sim s = Room("An", "Binh", "Chi");
        Client a = s.Clients[0], b = s.Clients[1], c = s.Clients[2];
        StartNew(s); s.Run(70000);
        FakeGames.Session m = Match(s, a);
        m.StallMs = Never; s.Hub.Drop(c.S.MyId); s.Settle();           // the network of Chi is gone: his client is away and the games wait for each other
        DateTime t0 = s.Clock.Now;
        Check(s.Until(delegate { return Phase(a) == RoomPhase.Interrupted; }, 8000), "interrupted after the grace time");
        string first = Note(a);
        Check(first.Contains("Chi") && first.Contains("25 giây nữa") && first.Contains("Bỏ qua, đánh tiếp"), "the note names him, says what the host can do and counts down: " + first);
        s.Run(6000);
        Check(Note(a) != first && Note(a).Contains("20 giây nữa"), "the countdown goes on: " + Note(a));
        RunTo(s, t0, 28000);
        Check(Phase(a) == RoomPhase.Interrupted && Open(a) && Open(b) && a.S.Room.Mode == MatchMode.New, "28 s: still waiting, nothing closed");
        m.StallMs = 0; s.Run(1000); s.Hub.Return(c.Rooms); s.Settle();   // back after 29 s
        Check(s.Until(delegate { return Phase(a) == RoomPhase.Playing; }, 750) && (s.Clock.Now - t0).TotalMilliseconds < 30000, "back in time: the match goes on (" + (int)(s.Clock.Now - t0).TotalMilliseconds + " ms)");
        int clock = a.S.Game.WorldTimeMs;
        s.Run(60000);
        Check(Phase(a) == RoomPhase.Playing && a.S.Game.Phase == GamePhase.Playing && c.S.Game.Phase == GamePhase.Playing && a.S.Game.WorldTimeMs > clock + 50000, "and is not cancelled later: " + Phase(a) + " " + Note(a));
        Check(!Did(a, "close") && !Did(b, "close") && !Did(c, "close") && a.S.Room.Mode == MatchMode.New && a.S.Room.PhaseNote == null, "no game was closed, the room is as before");
    }

    // ---------------------------------------------------------------- lost for more than 30 seconds
    static void LostTooLong()
    {
        Console.WriteLine("cancel: a player is away for more than 30 seconds");
        Sim s = Room("An", "Binh", "Chi");
        Client a = s.Clients[0], b = s.Clients[1], c = s.Clients[2];
        string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "DeCheLAN-cancel-" + Guid.NewGuid().ToString("N"));
        for (int i = 0; i < 3; i++) s.Clients[i].Settings._dir = System.IO.Path.Combine(root, i.ToString());
        try
        {
            StartNew(s); s.Run(64000);
            foreach (Client x in s.Clients) x.Game.Stats = Num(x, 64000, 2);
            s.Run(6000);
            FakeGames.Session m = Match(s, a);
            m.StallMs = Never; s.Hub.Drop(c.S.MyId); s.Settle();
            DateTime t0 = s.Clock.Now;
            Check(s.Until(delegate { return Phase(a) == RoomPhase.Interrupted; }, 8000), "interrupted");
            Check(Did(a, "savenow") && Did(b, "savenow"), "the match was saved at once");
            RunTo(s, t0, 29500);
            Check(Phase(a) == RoomPhase.Interrupted && Open(a) && Open(b) && a.S.Room.Mode == MatchMode.New && !Did(a, "close"), "29 s: not cancelled yet");
            RunTo(s, t0, 31500);
            RoomState r = a.S.Room;
            Check(r.Phase == RoomPhase.Interrupted && r.Mode == MatchMode.Load && r.Save != null && r.Save.AtDrop && r.Save.WorldTimeMs >= 70000 && r.Save.MatchId == r.Plan.MatchId, "31 s: the room is set to the newest save of the match: " + (r.Save == null ? "none" : r.Save.WorldTimeMs + " atDrop=" + r.Save.AtDrop));
            Check(a.S.Game.Phase == GamePhase.Closed && b.S.Game.Phase == GamePhase.Closed, "the games of all who can be reached are closed: " + a.S.Game.Phase + " " + b.S.Game.Phase);
            Check(Note(a).Contains("Chi") && Note(a).Contains("đã hủy") && Note(a).Contains("không tính thắng thua") && Last(b).Contains("đã hủy") && b.S.Page == Page.Room, "everybody reads why, in the room: " + Note(a));
            Check(!a.S.CanStart && a.S.StartHint.Contains("Chi"), "the host waits for the lost one: " + a.S.StartHint);
            Check(a.S.Stats == null && b.S.Stats == null && a.App.History().TrueForAll(delegate(MatchStats h) { return !h.Final; }) && b.App.History().TrueForAll(delegate(MatchStats h) { return !h.Final; }), "no numbers, nobody won or lost");
            int at = r.Save.WorldTimeMs; string note = Note(a);
            s.Run(20000);
            Check(Phase(a) == RoomPhase.Interrupted && Note(a) == note && a.S.Room.Save.WorldTimeMs == at, "and stays so until he is back");
            s.Hub.Return(c.Rooms); s.Run(7000);                        // he comes back, his game still stands there
            Check(c.S.Game.Phase == GamePhase.Closed && Did(c, "close"), "the game he comes back with is closed too: " + c.S.Game.Phase);
            Check(a.S.CanStart, "now the host only presses start: " + a.S.StartHint);
            Check(Resumes(s, a, at), "everybody loads the save: " + Note(a) + " / " + Last(a));
            foreach (Client x in s.Clients) Check(x.App.History().TrueForAll(delegate(MatchStats h) { return !h.Final; }), x.Name + ": the cancelled attempt is in nobody's history as won or lost");
        }
        finally { if (System.IO.Directory.Exists(root)) System.IO.Directory.Delete(root, true); }
    }

    // ---------------------------------------------------------------- all clients are there, but the games do not reach each other
    static void GamesLoseEachOther()
    {
        Console.WriteLine("cancel: the clients are online, the games have lost each other");
        Sim s = Room("An", "Binh", "Chi");
        Client a = s.Clients[0], b = s.Clients[1], c = s.Clients[2];
        StartNew(s); s.Run(70000);
        FakeGames.Session m = Match(s, a);
        m.StallMs = Never; DateTime t0 = s.Clock.Now;
        RunTo(s, t0, 8500);
        Check(Phase(a) == RoomPhase.Playing && !Did(a, "savenow"), "8 s of standstill: nothing yet");
        Check(s.Until(delegate { return Phase(a) == RoomPhase.Interrupted; }, 4000), "then the room says so");
        Check(Note(a).Contains("đứng hình") && Note(a).Contains("giây nữa"), "with the reason and the countdown: " + Note(a));
        Check(Did(a, "savenow") && Did(b, "savenow") && Did(c, "savenow") && !a.Game.Calls.Exists(delegate(string x) { return x.StartsWith("hold"); }), "saved on every PC, nobody is paused or named as lost");
        RunTo(s, t0, 20000);
        m.StallMs = 0;                                                 // the games find each other again
        Check(s.Until(delegate { return Phase(a) == RoomPhase.Playing; }, 4000) && Note(a) == null, "the clocks run again: the match goes on by itself");
        s.Run(40000);
        Check(Phase(a) == RoomPhase.Playing && Open(a) && Open(b) && Open(c) && !Did(a, "close"), "and nothing is cancelled");

        m.StallMs = Never; t0 = s.Clock.Now;                           // and now for good
        Check(s.Until(delegate { return Phase(a) == RoomPhase.Interrupted; }, 13000), "standstill again");
        RunTo(s, t0, 29000);
        Check(Phase(a) == RoomPhase.Interrupted && Open(a) && Open(b) && Open(c), "29 s: still waiting");
        RunTo(s, t0, 32500);
        RoomState r = a.S.Room;
        Check(r.Phase == RoomPhase.Interrupted && r.Mode == MatchMode.Load && r.Save != null && r.Save.AtDrop, "after 30 s the room is set to the save: " + Note(a));
        Check(AllGames(s, GamePhase.Closed), "all three games are closed");
        Check(Note(a).Contains("đứng hình") && Note(a).Contains("đã hủy"), "the reason stays in the text: " + Note(a));
        s.Run(1500);
        Check(a.S.CanStart && Resumes(s, a, r.Save.WorldTimeMs), "all are there: the host presses start and the match is back: " + a.S.StartHint);
    }

    // ---------------------------------------------------------------- what never cancels a match
    static void PauseAndLeaveCancelNothing()
    {
        Console.WriteLine("cancel: a pause, a player who quits and the end of a match cancel nothing");
        Sim s = Room("An", "Binh", "Chi", "Dung");
        Client a = s.Clients[0], b = s.Clients[1], c = s.Clients[2], d = s.Clients[3];
        StartNew(s); s.Run(40000);
        b.App.SetPaused(true); s.Run(300000);
        Check(Phase(a) == RoomPhase.Playing && AllGames(s, GamePhase.Paused) && Note(a) == null, "a pause of five minutes: the room says nothing");
        Check(!Did(a, "savenow") && !Did(a, "close") && a.Game.Lag == null && !a.Game.Calls.Exists(delegate(string x) { return x.StartsWith("lag"); }), "no save, no closed game, no line in the game");
        b.App.SetPaused(false);
        Check(s.Until(delegate { return AllGames(s, GamePhase.Playing); }, 2000), "it runs on");
        d.Game.LeaveByMenu(); s.Run(60000);
        Check(Phase(a) == RoomPhase.Playing && Open(a) && Open(b) && Open(c) && !Did(a, "savenow") && !Did(a, "close"), "somebody quits through the menu: the others play on: " + Note(a));
        c.Game.Stats = StatsRules.End(Num(c, 150000, 4), 2, true); s.Run(2000);
        Check(Phase(a) == RoomPhase.Waiting && Note(a).Contains("thua"), "a resignation ends the match: " + Note(a));
        s.Run(60000);
        Check(Phase(a) == RoomPhase.Waiting && a.S.Room.Mode == MatchMode.New && !Did(a, "close") && !Did(b, "close") && Note(a).Contains("thua"), "and after the end nothing is cancelled: " + Note(a));
    }

    // ---------------------------------------------------------------- the host lets the others play on
    static void PlayOnStopsTheCountdown()
    {
        Console.WriteLine("cancel: the host presses \"Bỏ qua, đánh tiếp\"");
        Sim s = Room("An", "Binh", "Chi");
        Client a = s.Clients[0], b = s.Clients[1], c = s.Clients[2];
        StartNew(s); s.Run(70000);
        c.Game.Crash();
        Check(s.Until(delegate { return Phase(a) == RoomPhase.Interrupted; }, 3000) && Note(a).Contains("30 giây nữa"), "a crash: interrupted, 30 seconds: " + Note(a));
        s.Run(1000);
        a.App.PlayOnAfterDrop(); s.Settle();
        Check(Phase(a) == RoomPhase.Playing && Note(a) == null, "the host lets them play on");
        int clock = a.S.Game.WorldTimeMs;
        s.Run(90000);                                                   // the games still wait for the lost one for a while: that is no new interruption
        Check(Phase(a) == RoomPhase.Playing && a.S.Game.Phase == GamePhase.Playing && b.S.Game.Phase == GamePhase.Playing && a.S.Game.WorldTimeMs > clock + 60000, "nothing is cancelled for that loss: " + Phase(a) + " " + Note(a));
        Check(!Did(a, "close") && !Did(b, "close") && a.S.Room.Mode == MatchMode.New, "no game closed, no save chosen");
        b.Game.Crash();
        Check(s.Until(delegate { return Phase(a) == RoomPhase.Interrupted; }, 3000), "the next loss counts again");
        s.Run(31500);
        Check(a.S.Room.Mode == MatchMode.Load && Note(a).Contains("đã hủy"), "and is cancelled after 30 seconds: " + Note(a));
    }

    // ---------------------------------------------------------------- the PC of the room host is the lost one
    static void HostLostTooLong()
    {
        Console.WriteLine("cancel: the PC of the room host is gone");
        Sim s = Room("An", "Binh", "Chi");
        Client a = s.Clients[0], b = s.Clients[1], c = s.Clients[2];
        StartNew(s); s.Run(70000);
        s.Lose(a); DateTime t0 = s.Clock.Now;
        Check(b.S.IsHost && s.Until(delegate { return Phase(b) == RoomPhase.Interrupted; }, 8000), "the next one has the key and interrupts the match");
        Check(Note(b).Contains("An") && Note(b).Contains("giây nữa"), "the countdown is his now: " + Note(b));
        RunTo(s, t0, 29000);
        Check(Phase(b) == RoomPhase.Interrupted && Open(b) && Open(c) && b.S.Room.Mode == MatchMode.New, "29 s: still waiting");
        RunTo(s, t0, 32000);
        RoomState r = b.S.Room;
        Check(r.Phase == RoomPhase.Interrupted && r.Mode == MatchMode.Load && r.Save != null && r.Save.WorldTimeMs >= 60000, "cancelled by the new host, the save is chosen: " + Note(b));
        Check(b.S.Game.Phase == GamePhase.Closed && c.S.Game.Phase == GamePhase.Closed && Note(c).Contains("đã hủy"), "the two who are left are out of the game");
        Client a2 = s.Add("An", a);                                    // his PC is on again
        a2.App.JoinByIp(b.S.MyIp); s.Settle(); s.Run(1500);
        Check(a2.S.Room != null && !a2.S.IsHost && b.S.CanStart, "he comes back as a member, the new host can start: " + b.S.StartHint);
        Check(Resumes(s, b, r.Save.WorldTimeMs) && a2.Game.Options.LoadWorldPlayer == 1, "and the match goes on with everybody");
    }

    // ---------------------------------------------------------------- the PC that is cut off itself
    static void CutOffPc()
    {
        Console.WriteLine("cancel: the PC that is cut off comes out by itself");
        Sim s = Room("An", "Binh", "Chi");
        Client a = s.Clients[0], b = s.Clients[1], c = s.Clients[2];
        StartNew(s); s.Run(70000);
        string match = a.S.Room.Plan.MatchId;
        c.Game.CutOff(); c.Rooms.LoseRoom("Mất kết nối với phòng và không tìm lại được sau 25 giây. Kiểm tra mạng LAN ảo rồi vào lại phòng; phòng vẫn giữ chỗ của bạn."); s.Settle();
        DateTime t0 = s.Clock.Now;
        Check(c.S.Room == null && c.S.Page == Page.Home && c.S.Game.Phase == GamePhase.Playing, "it has lost the room, its game still stands there");
        RunTo(s, t0, 6000);
        Check(c.Game.Lag == "Chi (you)", "its game says that it is the own connection: " + c.Game.Lag);
        RunTo(s, t0, 28500);
        Check(c.S.Game.Phase == GamePhase.Playing && !Did(c, "savenow") && !Did(c, "close"), "28 s: nothing yet");
        RunTo(s, t0, 31500);
        Check(Did(c, "savenow") && !Did(c, "close"), "30 s: it saves");
        RunTo(s, t0, 36500);
        Check(c.S.Game.Phase == GamePhase.Closed && Last(c).Contains("mất kết nối với cả phòng") && Last(c).Contains("không tính thắng thua"), "then closes its game and says why: " + Last(c));
        Check(c.S.Resume != null && c.S.Resume.MatchId == match && c.S.Resume.WorldTimeMs >= 70000, "the home page offers the match, with the save it made");
        Check(Phase(a) == RoomPhase.Interrupted && a.S.Room.Mode == MatchMode.Load && a.S.Game.Phase == GamePhase.Closed && b.S.Game.Phase == GamePhase.Closed, "the others cancelled as well");
        int at = a.S.Room.Save.WorldTimeMs;
        c.App.JoinByIp("10.0.0.1"); s.Settle(); s.Run(1500);
        Check(c.S.Room != null && a.S.CanStart, "back in the room: the host can start: " + a.S.StartHint);
        Check(Resumes(s, a, at), "and all three go on");
    }

    // ---------------------------------------------------------------- nothing to go on from
    static void CancelWithoutSave()
    {
        Console.WriteLine("cancel: no save to go on from");
        Sim s = Room("An", "Binh", "Chi");
        Client a = s.Clients[0], b = s.Clients[1], c = s.Clients[2];
        s.Games.StallAfterLossMs = 3000;                                // the games take the lost one out at once: the save made then is not to be trusted
        StartNew(s); s.Run(15000);
        c.Game.Crash(); DateTime t0 = s.Clock.Now;
        Check(s.Until(delegate { return Phase(a) == RoomPhase.Interrupted; }, 3000), "interrupted in the first seconds of a match");
        RunTo(s, t0, 31500);
        Check(Phase(a) == RoomPhase.Waiting && Note(a).Contains("đã hủy") && Note(a).Contains("Chưa có bản lưu"), "cancelled, and the text says that there is no save: " + Note(a));
        Check(a.S.Game.Phase == GamePhase.Closed && b.S.Game.Phase == GamePhase.Closed && a.S.Room.Mode == MatchMode.New && a.S.Room.Save == null && Last(b).Contains("Chưa có bản lưu"), "games closed, the room simply waits");
        s.Run(1500);
        Check(a.S.CanStart, "a new match can start: " + a.S.StartHint);
    }

    // ---------------------------------------------------------------- the line in the game
    static void Slow(FakeWays w, int who, int n, int ms) { for (int i = 0; i < n; i++) if (i != who) w.Ms[FakeWays.K(Ip(who), Ip(i))] = ms; }
    static string Lags(Sim s) { string t = ""; foreach (Client c in s.Clients) t += (t.Length > 0 ? " | " : "") + (c.Game.Lag ?? "-"); return t; }

    static void LagLine()
    {
        Console.WriteLine("the line in the game: whose connection holds the match up");
        FakeWays w = new FakeWays();
        Sim s = Net(w, false, "An", "Binh", "Chi", "Dung");
        Client a = s.Clients[0], b = s.Clients[1], c = s.Clients[2], d = s.Clients[3];
        StartNew(s); s.Run(8000);
        Check(Lags(s) == "- | - | - | -" && !a.Game.Calls.Exists(delegate(string x) { return x.StartsWith("lag"); }), "a healthy match: no line");
        FakeGames.Session m = Match(s, a);

        // the measuring fails for a moment and the match stands for two seconds: too short to name anybody
        Slow(w, 2, 4, -1); m.StallMs = 2000; s.Run(3000); Slow(w, 2, 4, 20); s.Run(5000);
        Check(s.Clients.TrueForAll(delegate(Client x) { return !x.Game.Calls.Exists(delegate(string y) { return y.StartsWith("lag"); }); }), "a short blip: no line: " + Lags(s));

        Slow(w, 2, 4, 600); s.Run(4000);                                // every way of Chi is slow
        Check(a.Game.Lag == "Chi" && b.Game.Lag == "Chi" && d.Game.Lag == "Chi", "the others read his name, nobody who only waits is named: " + Lags(s));
        Check(c.Game.Lag == "Chi (you)", "he reads that it is his own: " + c.Game.Lag);
        string pa = string.Join(",", a.Game.Pings), pd = string.Join(",", d.Game.Pings);       // An 1, Chi 2, Binh 3, Dung 4
        Check(pa == "-1,-1,600,20,20,-1,-1,-1,-1", "list of F4 on the PC of the host: his way to every other player, nothing behind his own name: " + pa);
        Check(pd == "-1,20,600,20,-1,-1,-1,-1,-1", "on the PC of player 4: his own way to everybody, also to player 1: " + pd);
        a.App.SetPaused(true); s.Run(3000);
        Check(Lags(s) == "- | - | - | -", "paused: no line: " + Lags(s));
        a.App.SetPaused(false); s.Run(4000);
        Check(a.Game.Lag == "Chi", "running again: it is back");
        Slow(w, 2, 4, 20); s.Run(4000);
        Check(Lags(s) == "- | - | - | -", "his connection is fine again: the line stops: " + Lags(s));

        w.Ms[FakeWays.K(Ip(1), Ip(2))] = 700; s.Run(4000);              // one way between two of them
        Check(a.Game.Lag == "Binh, Chi" && d.Game.Lag == "Binh, Chi" && b.Game.Lag == "Chi" && c.Game.Lag == "Binh", "a single bad way: its two ends, each of them reads the other: " + Lags(s));
        w.Ms[FakeWays.K(Ip(1), Ip(2))] = 20; s.Run(4000);
        Check(Lags(s) == "- | - | - | -", "fine again");

        // lost packets: 8% alone is nothing to say, together with a jerk that everybody felt it is
        for (int i = 0; i < 4; i++) if (i != 2) w.Loss[FakeWays.K(Ip(2), Ip(i))] = 8;
        s.Run(6000); Check(Lags(s) == "- | - | - | -", "few lost packets while the match runs well: no line: " + Lags(s));
        m.StallMs = 2200; s.Run(5000);
        Check(a.Game.Lag == "Chi" && b.Game.Lag == "Chi" && d.Game.Lag == "Chi" && c.Game.Lag == "Chi (you)", "the match jerks and Chi loses packets: named on every screen: " + Lags(s));
        NetEvent jn = a.S.NetLog.FindLast(delegate(NetEvent x) { return x.Text.StartsWith("Trận bị khựng"); });
        Check(jn != null && jn.Pair == "Chi" && jn.Text.Contains("mất 8% gói tin"), "and in the diary, for afterwards: " + (jn == null ? "-" : jn.Pair + ": " + jn.Text)); if (jn != null) Sentences.All.Add(jn.Text);
        w.Loss.Clear(); s.Run(12000); Check(Lags(s) == "- | - | - | -", "over: no line: " + Lags(s));
        s.Run(60000); DateTime from = s.Clock.Now; Func<int> notes = delegate { return a.S.NetLog.FindAll(delegate(NetEvent x) { return x.TimeUtc >= from.AddSeconds(-1) && x.Text.StartsWith("Trận bị khựng"); }).Count; }; m.StallMs = 2200; s.Run(8000);
        jn = a.S.NetLog[a.S.NetLog.Count - 1]; Check(notes() == 1 && jn.Pair == "Cả trận" && jn.Text.Contains("chưa rõ do ai") && a.Game.Lag == null, "a jerk without a bad connection names nobody, but is written down: " + jn.Pair + ": " + jn.Text); Sentences.All.Add(jn.Text); Sentences.All.Add(jn.Pair);
        s.Run(120000); Check(notes() == 1, "a match that runs well writes nothing");

        d.Game.Hang(true); m.StallMs = Never; s.Run(6500);              // the game of Dung takes no step, all the others wait for it
        Check(a.Game.Lag == "Dung" && b.Game.Lag == "Dung" && c.Game.Lag == "Dung" && d.Game.Lag == null, "a PC that makes everybody wait is named: " + Lags(s));
        d.Game.Hang(false); m.StallMs = 0; s.Run(4000);
        Check(Lags(s) == "- | - | - | -" && Phase(a) == RoomPhase.Playing, "over: " + Lags(s));

        m.StallMs = Never; Slow(w, 2, 4, -1); s.Run(5500);              // the network of Chi is gone: no answer from him, the match stands
        Check(a.Game.Lag == "Chi" && b.Game.Lag == "Chi" && d.Game.Lag == "Chi" && c.Game.Lag == "Chi (you)", "lost connection: named on every screen: " + Lags(s));
    }

    // ---------------------------------------------------------------- who says that a match is over
    /// <summary>Two against two, as the game counts: An 1 and Chi 2 (left column) against Binh 3 and Dung 4. loser = the number that is out, 0 = nobody.</summary>
    static MatchStats Four(Client any, int timeMs, int loser)
    {
        MatchPlan p = any.S.Room.Plan; string[] n = { "An", "Chi", "Binh", "Dung" };
        MatchStats m = new MatchStats { MatchId = p.MatchId, Attempt = p.Attempt, TimeMs = timeMs, TakenUtc = DateTime.UtcNow };
        for (int i = 1; i <= 4; i++) m.Players.Add(new PlayerStats { Number = i, Name = n[i - 1], Color = i, Civ = 6, Team = i <= 2 ? 1 : 2, Kills = 3, Result = i == loser ? 2 : 0, History = new byte[0] });
        return m;
    }

    static string Results(MatchStats m) { string t = ""; if (m != null) foreach (PlayerStats p in m.Players) t += p.Result; return t + (m != null && m.Final ? "" : "?"); }

    static void EndFromOwnGame()
    {
        Console.WriteLine("the end of a match is what the own game shows");
        string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "DeCheLAN-end-" + Guid.NewGuid().ToString("N")); int dirs = 0;
        try
        {
            // 1. a client up to 0.3.12 calls the match over because its player looked at the scores: who is in the match does not believe it
            Sim s = Room("An", "Binh", "Chi", "Dung");
            Client a = s.Clients[0], b = s.Clients[1], c = s.Clients[2], d = s.Clients[3];
            foreach (Client x in s.Clients) x.Settings._dir = System.IO.Path.Combine(root, (dirs++).ToString());
            StartNew(s); s.Run(5000);
            Check(a.Game.Options.ExpectedNumber == 1 && c.Game.Options.ExpectedNumber == 2 && b.Game.Options.ExpectedNumber == 3, "numbers in the match: An 1, Chi 2, Binh 3, Dung 4");
            foreach (Client x in s.Clients) x.Game.Stats = Four(a, 60000, 0);
            b.App.TestApp = "0.3.12"; s.Run(2000);
            b.Game.Claim(StatsRules.End(Four(a, 61000, 0), 3, true)); s.Run(3000);
            Check(Phase(a) == RoomPhase.Playing && Note(a) == null, "a false end told by another PC does not end the match: " + Phase(a) + " " + Note(a));
            foreach (Client x in new Client[] { a, c, d }) x.Game.Stats = Four(a, 90000, 0);
            s.Run(15000);
            Check(Phase(a) == RoomPhase.Playing && a.S.Stats == null, "also not later");

            // 2. the real loss. The client of the loser says nothing (it does not run any more): every game of the match shows who is out
            c.Dead = true; c.App.Kill();
            a.Game.Stats = Four(a, 120000, 2); d.Game.Stats = Four(a, 121000, 2); s.Run(2000);
            Check(Phase(a) == RoomPhase.Waiting && Note(a).Contains("An và Chi thua"), "the own game ends the match, with the right side: " + Note(a));
            a.Game.Finish(); d.Game.Finish(); s.Settle();
            Check(Results(a.S.Stats) == "2211" && a.S.Stats.TimeMs == 120000, "the host: his team lost, numbers of that moment, not of the false end: " + Results(a.S.Stats) + " " + (a.S.Stats == null ? 0 : a.S.Stats.TimeMs));
            Check(Results(d.S.Stats) == "2211" && d.S.Stats.TimeMs == 120000, "the same table on another PC of the match: " + Results(d.S.Stats) + " " + (d.S.Stats == null ? 0 : d.S.Stats.TimeMs));
            Check(a.App.History().Count == 1 && Results(a.App.History()[0]) == "2211", "and in the history");

            // a false end does not switch the drop handling off either
            s = Room("An", "Binh", "Chi"); a = s.Clients[0]; b = s.Clients[1]; c = s.Clients[2];
            foreach (Client x in s.Clients) x.Settings._dir = System.IO.Path.Combine(root, (dirs++).ToString());
            StartNew(s); s.Run(40000);
            b.App.TestApp = "0.3.12"; s.Run(1500);
            b.Game.Claim(StatsRules.End(Num(b, 41000, 1), 2, true)); s.Run(12000);
            c.Game.Crash();
            Check(s.Until(delegate { return Phase(a) == RoomPhase.Interrupted; }, 3000) && Did(a, "savenow"), "a lost player after a false end still interrupts the match");

            // 3. a PC without a game in the match has only the room to ask; a client of this version is believed before an older one
            s = Room("An", "Binh", "Chi", "Dung"); a = s.Clients[0]; b = s.Clients[1]; c = s.Clients[2]; d = s.Clients[3];
            foreach (Client x in s.Clients) x.Settings._dir = System.IO.Path.Combine(root, (dirs++).ToString());
            StartNew(s); s.Run(5000);
            foreach (Client x in s.Clients) x.Game.Stats = Four(a, 70000, 0);
            s.Run(2000);
            a.Game.Finish(); s.Run(1500);                                // the room host is out of the match (he sits at the scores)
            b.App.TestApp = "0.3.12"; s.Run(1500);
            b.Game.Claim(StatsRules.End(Four(a, 71000, 0), 3, true)); s.Run(3000);
            Check(Results(a.S.Stats) == "1122" && a.S.Stats.TimeMs == 71000, "own game closed: the end told in the room is taken: " + Results(a.S.Stats));
            Check(Phase(a) == RoomPhase.Playing, "but what only an older client says does not end the match for the room");
            c.Game.Stats = Four(a, 130000, 2); d.Game.Stats = Four(a, 130000, 2); s.Run(2000);
            Check(Results(a.S.Stats) == "2211" && a.S.Stats.TimeMs == 130000, "the end from clients of this version replaces it: " + Results(a.S.Stats));
            Check(Phase(a) == RoomPhase.Waiting && Note(a).Contains("An và Chi thua"), "and ends the match: " + Note(a));

            // 4. two people (1 and 2) and two computer players: a beaten computer player ends nothing, a person who is out does
            s = Room("An", "Binh"); a = s.Clients[0]; b = s.Clients[1];
            foreach (Client x in s.Clients) x.Settings._dir = System.IO.Path.Combine(root, (dirs++).ToString());
            StartNew(s); s.Run(5000);
            foreach (Client x in s.Clients) x.Game.Stats = Four(a, 80000, 3);
            s.Run(12000);
            Check(Phase(a) == RoomPhase.Playing && Results(a.S.Stats) == "0000?" || a.S.Stats == null && Phase(a) == RoomPhase.Playing, "a beaten computer player does not end the match: " + Phase(a) + " " + Results(a.S.Stats));
            foreach (Client x in s.Clients) x.Game.Stats = Four(a, 95000, 2);
            s.Run(2000);
            Check(Phase(a) == RoomPhase.Waiting && Note(a) != null && Note(a).Contains("thua"), "a person who is out does: " + Note(a));
        }
        finally { if (System.IO.Directory.Exists(root)) System.IO.Directory.Delete(root, true); }
    }
}
