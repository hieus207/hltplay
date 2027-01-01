// LinkRules.cs : what the members report about their ways to each other, which pair is bad, and over whom a detour helps. No clock, no network: easy to test.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace HLTPlay
{
    /// <summary>One member's report, MemberStatus.Links: "1;port;path;forward;auto;net|id,ms,loss,way|...". Clients before 0.3.15 neither send nor read what comes after "forward".</summary>
    public sealed class LinkReport
    {
        public int Port; public bool Path, Forward, Auto;     // Path = the service is installed; Auto = carries others without asking
        public string Net = "";                         // signs of that network, letters of Signs; "" = not known
        /// <summary>k looked at, b UDP blocked, w WARP, v another VPN, c shared address of the provider, r router behind another one, h router with a new port for every partner,
        /// n router does not answer to UPnP, u it does, p it has a public address, 6 has IPv6 (ZeroTier is seen with it from outside),
        /// o the card has IPv6 switched off in Windows (the client can switch it on), x it is on but the router hands out none.</summary>
        public const string Signs = "kbwvcrhnup6ox";
        public readonly HashSet<string> Free = new HashSet<string>();     // those ZeroTier has a direct way to although a detour carries the traffic now. Clients before 0.3.18 neither send nor read it
        public readonly Dictionary<string, LinkLine> Lines = new Dictionary<string, LinkLine>();
        public sealed class LinkLine { public int Ms, Loss; public char Way; }     // d direct, r over a server of ZeroTier, v detour over a member, ? not known

        public string Write()
        {
            StringBuilder b = new StringBuilder("1;" + Port + ";" + (Path ? 1 : 0) + ";" + (Forward ? 1 : 0) + ";" + (Auto ? 1 : 0) + ";" + Net);
            if (Free.Count > 0) { List<string> f = new List<string>(Free); f.Sort(StringComparer.Ordinal); b.Append(';').Append(string.Join(".", f.ToArray())); }
            List<string> ids = new List<string>(Lines.Keys); ids.Sort(StringComparer.Ordinal);
            foreach (string id in ids) b.Append('|').Append(id).Append(',').Append(Lines[id].Ms).Append(',').Append(Lines[id].Loss).Append(',').Append(Lines[id].Way);
            return b.ToString();
        }

        /// <summary>null = none (older client) or not readable. It comes from another PC.</summary>
        public static LinkReport Read(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length > 1000) return null;
            string[] p = s.Split('|'), h = p[0].Split(';'); LinkReport r = new LinkReport();
            if (h.Length < 4 || h[0] != "1" || !int.TryParse(h[1], out r.Port) || r.Port < 0 || r.Port > 65535) return null;
            r.Path = h[2] == "1"; r.Forward = h[3] == "1"; r.Auto = h.Length > 4 && h[4] == "1";
            if (h.Length > 5) foreach (char c in Signs) if (h[5].IndexOf(c) >= 0) r.Net += c;
            if (h.Length > 6) foreach (string f in h[6].Split('.')) if (f.Length == 8 && r.Free.Count < 8) r.Free.Add(f);
            for (int i = 1; i < p.Length && i <= 8; i++)
            {
                string[] f = p[i].Split(','); LinkLine l = new LinkLine();
                if (f.Length < 4 || f[0].Length != 8 || f[3].Length != 1 || !int.TryParse(f[1], out l.Ms) || !int.TryParse(f[2], out l.Loss)) continue;
                l.Ms = Math.Max(-1, Math.Min(9999, l.Ms)); l.Loss = Math.Max(0, Math.Min(100, l.Loss)); l.Way = f[3][0];
                r.Lines[f[0]] = l;
            }
            return r;
        }
    }

    public sealed class LinkPair { public Member A, B; public int Ms, Loss; public char Way; public bool Free; }     // Free: both ends say that ZeroTier has a direct way of its own under the detour

    /// <summary>One pair and what is decided about it, RoomState.Via: "A>C>B:state,...". Everybody sees it, so a new room host goes on with it.</summary>
    public sealed class Detour
    {
        public const string ZeroTier = "zerotier";      // in the place of C: the room host decided to leave the pair as it is
        public const char Asked = 'q', Agreed = 'y', Refused = 'n', Silent = 't', Useless = 'f', Left = 'z';    // n, t and f wait for the room host to decide
        public string A, B, C; public char State;       // short ids; C passes the traffic on, A < B
        public string Key { get { return A + ">" + C + ">" + B; } }
        public bool Open { get { return State == Refused || State == Silent || State == Useless; } }

        public static List<Detour> Read(string s)
        {
            List<Detour> l = new List<Detour>();
            if (string.IsNullOrEmpty(s) || s.Length > 1500) return l;
            foreach (string t in s.Split(','))
            {
                string[] q = t.Split(':'), p = q[0].Split('>');
                if (q.Length == 2 && q[1].Length == 1 && p.Length == 3 && p[0].Length == 8 && p[1].Length == 8 && p[2].Length == 8 && p[0] != p[1] && p[1] != p[2] && p[0] != p[2])
                    l.Add(new Detour { A = p[0], C = p[1], B = p[2], State = q[1][0] });
            }
            return l;
        }
        public static string Write(List<Detour> l)
        {
            if (l.Count == 0) return null;
            List<string> t = new List<string>(); foreach (Detour d in l) t.Add(d.Key + ":" + d.State);
            t.Sort(StringComparer.Ordinal); return string.Join(",", t.ToArray());
        }
    }

    public static class NetSummaryOf
    {
        /// <summary>This address is on the network of this adapter. A point-to-point adapter says nothing about that, only its own address counts.</summary>
        public static bool Reaches(AdapterInfo a, string ip)
        {
            if (a == null || string.IsNullOrEmpty(ip) || string.IsNullOrEmpty(a.Ip)) return false; if (a.Ip == ip) return true;
            System.Net.IPAddress x, m, y; if (!System.Net.IPAddress.TryParse(a.Ip, out x) || !System.Net.IPAddress.TryParse(a.Mask ?? "", out m) || !System.Net.IPAddress.TryParse(ip, out y)) return false;
            byte[] xb = x.GetAddressBytes(), mb = m.GetAddressBytes(), yb = y.GetAddressBytes(); if (xb.Length != 4 || mb.Length != 4 || yb.Length != 4) return false;
            if (mb[3] >= 254 && xb[0] == 100) return yb[0] == 100 && (yb[1] & 0xC0) == (xb[1] & 0xC0);       // Tailscale
            for (int i = 0; i < 4; i++) if ((xb[i] & mb[i]) != (yb[i] & mb[i])) return false;
            return true;
        }
        /// <summary>The adapter an address belongs to: the narrowest network that has it (a LAN 10.x/8 may enclose a virtual 10.147.1.x/24), first = the one that wins between equals.</summary>
        public static AdapterInfo Of(List<AdapterInfo> all, string ip, AdapterInfo first = null)
        {
            AdapterInfo best = first != null && Reaches(first, ip) ? first : null;
            if (all != null) foreach (AdapterInfo a in all) if (a != best && Reaches(a, ip) && (best == null || Bits(a) > Bits(best))) best = a;
            return best;
        }
        static int Bits(AdapterInfo a)
        {
            System.Net.IPAddress m; int n = 0; if (!System.Net.IPAddress.TryParse(a.Mask ?? "", out m)) return 0;
            foreach (byte b in m.GetAddressBytes()) for (int i = 0; i < 8; i++) if ((b & (1 << i)) != 0) n++;
            return n;
        }
    }

    public static class LinkRules
    {
        public const int WarnMs = 180, BadMs = 250, RelayWarnMs = 100, WarnLoss = 5, BadLoss = 10;
        public const int LagMs = 400, LagLoss = 20;     // one way in a running match: slower or worse than this holds everybody up
        public const int GainMs = 30;                   // a detour has to be at least this much and a third faster
        public const int BadForMs = 8000;               // so long before a detour is chosen
        public const int AnswerMs = 60000;             // the one in the middle has so long to answer
        public const int ProveMs = 20000;               // so long a detour may take to become good
        public const int GoneMs = 5000;                 // running match: the one in the middle is away so long before somebody else takes over
        public const int AgainMs = 60000;               // running match: a detour that went bad is tried once more after this
        public const int FreeMs = 10000;                // waiting room: both ends have had a direct way of their own for so long, then a detour that replaced a server ends

        public static string Short(string id) { return id == null || id.Length < 8 ? null : id.Substring(0, 8); }

        /// <summary>A number that only moves when it really changed: the report goes to everybody in the room.</summary>
        public static int Calm(int old, int now)
        {
            if (old < 0 || now < 0) return now;
            return Math.Abs(old - now) < Math.Max(10, old / 5) ? old : now;
        }

        /// <summary>Every pair with a report from at least one side; the worse of the two counts.</summary>
        public static List<LinkPair> Pairs(RoomState room)
        {
            List<LinkPair> l = new List<LinkPair>();
            if (room == null) return l;
            LinkReport[] r = new LinkReport[room.Members.Count];
            for (int i = 0; i < r.Length; i++) r[i] = room.Members[i].Online && room.Members[i].Status != null ? LinkReport.Read(room.Members[i].Status.Links) : null;
            for (int i = 0; i < r.Length; i++)
                for (int j = i + 1; j < r.Length; j++)
                {
                    LinkReport.LinkLine x = null, y = null;
                    if (r[i] == null || r[j] == null) continue;             // an older client on one side never answers: that says nothing about the way
                    r[i].Lines.TryGetValue(Short(room.Members[j].Id) ?? "", out x); r[j].Lines.TryGetValue(Short(room.Members[i].Id) ?? "", out y);
                    if (x == null && y == null) continue;
                    x = x ?? y; y = y ?? x;
                    LinkPair p = new LinkPair { A = room.Members[i], B = room.Members[j] };
                    p.Ms = x.Ms < 0 || y.Ms < 0 ? -1 : Math.Max(x.Ms, y.Ms); p.Loss = p.Ms < 0 ? 100 : Math.Max(x.Loss, y.Loss);
                    p.Way = x.Way == 'v' || y.Way == 'v' ? 'v' : x.Way == 'r' || y.Way == 'r' ? 'r' : x.Way == 'd' || y.Way == 'd' ? 'd' : '?';
                    p.Free = r[i].Free.Contains(Short(room.Members[j].Id) ?? "") && r[j].Free.Contains(Short(room.Members[i].Id) ?? "");
                    l.Add(p);
                }
            return l;
        }

        /// <summary>0 fine, 1 worth a word, 2 will be felt by everybody.</summary>
        public static int Level(LinkPair p)
        {
            if (p.Ms < 0 || p.Ms >= BadMs || p.Loss >= BadLoss) return 2;
            return p.Ms >= WarnMs || p.Loss >= WarnLoss || (p.Way == 'r' && p.Ms >= RelayWarnMs) ? 1 : 0;
        }

        public static string Text(LinkPair p)
        {
            string s = CoreUtil.Name(p.A) + " ↔ " + CoreUtil.Name(p.B) + ": ";
            if (p.Ms < 0) return s + "không thấy nhau";
            s += p.Ms + " ms";
            if (p.Loss >= WarnLoss) s += ", mất " + p.Loss + "% gói tin";
            return s + (p.Way == 'r' ? ", đi vòng qua máy chủ ZeroTier" : p.Way == 'v' ? ", nối qua một người trong phòng" : "");
        }

        public static LinkPair Find(List<LinkPair> l, string a, string b)
        {
            foreach (LinkPair p in l) { string x = Short(p.A.Id), y = Short(p.B.Id); if ((x == a && y == b) || (x == b && y == a)) return p; }
            return null;
        }

        /// <summary>Whose connection holds the running match up. The game sends from every PC to every other PC and waits for all of them, so one bad way stops everybody; the
        /// one to name is the end that the bad ways have in common, never somebody who only waits. myId = the PC that looks (its own fresh measurement "own" counts for its ways),
        /// null = nobody's view. stands = the match clock stands although nobody paused: only then a way without any answer and a lost client count, with a running clock only what
        /// was measured as slow; "jerks" = it stood for a moment just now, then less lost packets are enough to be named. Returns the member of myId alone when this PC itself is the one: every way of it is bad (with one other player: only when "cut", its network is gone).</summary>
        public static List<Member> Trouble(RoomState room, string myId, LinkReport own, bool stands, bool cut, bool jerks = false)
        {
            List<Member> who = new List<Member>(), on = new List<Member>();
            if (room == null || room.Plan == null) return who;
            Member me = null;
            foreach (Member m in room.Members)
            {
                if (!room.Plan.Order.Contains(m.Id) || m.Status == null || Short(m.Id) == null) continue;
                if (m.Id == myId) { me = m; on.Add(m); continue; }
                if (!CoreUtil.IsInMatch(m.Status.Game)) continue;               // he left the match, or never came into it
                if (!m.Online) { if (stands) who.Add(m); continue; }            // while the clock runs only his client is away
                if (m.Status.Hangs && stands) { who.Add(m); continue; }         // his game takes no step
                on.Add(m);
            }
            // the bad ways between those who are there
            List<Member[]> bad = new List<Member[]>(), all = new List<Member[]>();
            for (int i = 0; i < on.Count; i++)
                for (int j = i + 1; j < on.Count; j++)
                {
                    LinkReport a = on[i] == me && own != null ? own : LinkReport.Read(on[i].Status.Links), b = on[j] == me && own != null ? own : LinkReport.Read(on[j].Status.Links);
                    if (a == null || b == null) continue;                       // an older client on one side never answers: that says nothing about the way
                    LinkReport.LinkLine x, y; a.Lines.TryGetValue(Short(on[j].Id), out x); b.Lines.TryGetValue(Short(on[i].Id), out y);
                    if (x == null && y == null) continue;
                    Member[] pair = new Member[] { on[i], on[j] }; all.Add(pair);
                    if (Slow(x, stands, jerks) || Slow(y, stands, jerks)) bad.Add(pair);
                }
            if (me != null)
            {
                int mine = all.FindAll(delegate(Member[] p) { return p[0] == me || p[1] == me; }).Count, lost = bad.FindAll(delegate(Member[] p) { return p[0] == me || p[1] == me; }).Count;
                if (lost > 0 && lost == mine && (mine > 1 || cut)) { who.Clear(); who.Add(me); return who; }
                foreach (Member[] p in bad) if (p[0] == me || p[1] == me) { Member other = p[0] == me ? p[1] : p[0]; if (!who.Contains(other)) who.Add(other); }
            }
            // of the rest: who has more bad ways than good ones, the worst first; a single bad way left over names both its ends
            while (true)
            {
                Remove(all, who); Remove(bad, who);
                Member worst = null; int most = 0;
                foreach (Member m in on)
                {
                    if (who.Contains(m)) continue;
                    int n = all.FindAll(delegate(Member[] p) { return p[0] == m || p[1] == m; }).Count, b = bad.FindAll(delegate(Member[] p) { return p[0] == m || p[1] == m; }).Count;
                    if (b > 1 && b * 2 > n && b > most) { worst = m; most = b; }
                }
                if (worst == null) break;
                who.Add(worst);
            }
            foreach (Member[] p in bad) foreach (Member m in p) if (!who.Contains(m) && m != me) who.Add(m);
            return who;
        }

        static bool Slow(LinkReport.LinkLine l, bool stands, bool jerks) { return l != null && (l.Ms < 0 ? stands : l.Ms >= LagMs || l.Loss >= (jerks ? WarnLoss : LagLoss)); }

        /// <summary>The worst way of this member, for the diary; null = nothing measured.</summary>
        public static LinkPair Worst(RoomState room, Member m)
        {
            LinkPair w = null;
            foreach (LinkPair p in Pairs(room)) if ((p.A == m || p.B == m) && (w == null || p.Loss > w.Loss || (p.Loss == w.Loss && p.Ms > w.Ms))) w = p;
            return w;
        }

        static void Remove(List<Member[]> pairs, List<Member> who) { pairs.RemoveAll(delegate(Member[] p) { return who.Contains(p[0]) || who.Contains(p[1]); }); }

        /// <summary>The worst pairs of the room as one line; null = nothing to say.</summary>
        public static string Warning(RoomState room)
        {
            List<LinkPair> l = Pairs(room); l.RemoveAll(delegate(LinkPair p) { return Level(p) == 0; });
            if (l.Count == 0) return null;
            l.Sort(delegate(LinkPair x, LinkPair y) { int c = Level(y).CompareTo(Level(x)); if (c == 0) c = (y.Ms < 0 ? 99999 : y.Ms).CompareTo(x.Ms < 0 ? 99999 : x.Ms); return c != 0 ? c : string.CompareOrdinal(x.A.Id + x.B.Id, y.A.Id + y.B.Id); });
            LinkPair w = l[0]; string weak = "Mạng yếu: " + Text(w) + (l.Count > 1 ? " (và " + (l.Count - 1) + " cặp nữa)" : "") + ".", say = Straight(w) ? weak : Apart(room, w, l), a = Short(w.A.Id), b = Short(w.B.Id);
            Detour d = Detour.Read(room.Via).Find(delegate(Detour x) { return (x.A == a && x.B == b) || (x.A == b && x.B == a); });
            if (d != null && d.State == Detour.Asked) return say + " Đang hỏi " + NameOf(room, d.C) + " cho nối nhờ.";
            if (d != null && d.State == Detour.Agreed && w.Way != 'v') { string yes = NameOf(room, d.C) + " đã đồng ý, đang chuyển đường."; return say + " " + yes; }
            if (d != null && d.Open) return say + " Chủ phòng đang chọn người nối giúp.";
            string lack = d == null ? Lacks(w) : null; if (lack != null) return say + " Muốn nối nhờ người khác trong phòng thì " + lack + " vào Cài đặt bấm «Cài phần nối vòng».";
            if (!Straight(w)) return say;
            string cable = "Cắm dây mạng thay WiFi, tắt tải file sẽ đỡ hơn."; return say + " " + cable;
        }

        static bool Straight(LinkPair p) { return p.Ms >= 0 && p.Way != 'r'; }

        /// <summary>Who does not reach whom, and why: "Bao không nối thẳng được với Nam, Dũng (174 ms). Máy Bao đang bật WARP." l = all weak pairs, w among them.</summary>
        static string Apart(RoomState room, LinkPair w, List<LinkPair> l)
        {
            Member bad = Blame(room, w); int n = 1; string say, x = CoreUtil.Name(w.A), y = CoreUtil.Name(w.B);
            if (bad == null) { if (w.Ms < 0) say = x + " và " + y + " không thấy nhau."; else say = x + " và " + y + " không nối thẳng được với nhau (" + w.Ms + " ms)."; }
            else
            {
                List<string> who = new List<string>(); foreach (LinkPair p in l) if (!Straight(p) && (p.A == bad || p.B == bad) && p.Ms < 0 == w.Ms < 0) who.Add(CoreUtil.Name(p.A == bad ? p.B : p.A));
                n = who.Count; x = CoreUtil.Name(bad); y = string.Join(", ", who.ToArray());
                if (w.Ms < 0) say = x + " không thấy máy của " + y + "."; else say = x + " không nối thẳng được với " + y + " (" + w.Ms + " ms).";
            }
            say += " " + string.Join(" ", Reasons(room, w, false).ToArray());
            if (l.Count > n) { string more = "Còn " + (l.Count - n) + " cặp yếu nữa, xem Sơ đồ mạng."; say += " " + more; }
            return say;
        }

        static LinkReport Rep(Member m) { return m.Status == null ? null : LinkReport.Read(m.Status.Links); }
        static bool Sign(Member m, string any) { LinkReport r = Rep(m); return r != null && r.Net.IndexOfAny(any.ToCharArray()) >= 0; }

        /// <summary>The end whose network is to blame for the missing direct way; null = cannot be told. First what surely is in the way, then who has trouble with several, then what only makes it harder.</summary>
        public static Member Blame(RoomState room, LinkPair p)
        {
            bool a = Sign(p.A, "bwvcr"), b = Sign(p.B, "bwvcr"); if (a != b) return a ? p.A : p.B;
            if (Many(room, p.A, p.B)) return p.A; if (Many(room, p.B, p.A)) return p.B;
            foreach (string weak in new[] { "h", "n" }) { a = Sign(p.A, weak); b = Sign(p.B, weak); if (a != b) return a ? p.A : p.B; }
            return null;
        }

        /// <summary>m has no direct way to several, the other one only not to him.</summary>
        static bool Many(RoomState room, Member m, Member other) { int[] x = Around(room, m), y = Around(room, other); return x[0] >= 2 && y[0] == 1 && y[1] > 1; }

        /// <summary>How many of his ways are not direct, and how many there are; a detour hides what is below it and counts as not direct.</summary>
        static int[] Around(RoomState room, Member m)
        {
            int[] n = new int[2]; foreach (LinkPair p in Pairs(room)) if (p.A == m || p.B == m) { n[1]++; if (p.Way == 'v' || !Straight(p)) n[0]++; }
            return n;
        }

        /// <summary>What was found on each of the two PCs, one sentence each. What was measured is said straight, what is only likely begins with "Có thể do". all = also what only makes it harder, although something worse is there.</summary>
        static List<string> Reasons(RoomState room, LinkPair p, bool all)
        {
            List<string> l = new List<string>(); bool sure = Sign(p.A, "bwvcr") || Sign(p.B, "bwvcr");
            foreach (Member m in new[] { p.A, p.B })
            {
                string n = CoreUtil.Name(m); LinkReport r = Rep(m);
                if (Sign(m, "b")) l.Add("Máy " + n + " bị chặn UDP.");
                if (Sign(m, "w")) l.Add("Máy " + n + " đang bật WARP.");
                if (Sign(m, "v")) l.Add("Máy " + n + " đang bật VPN.");
                if (Sign(m, "c")) l.Add("Nhà mạng của " + n + " dùng IP chung (CGNAT), modem không có IP riêng.");
                if (Sign(m, "r")) l.Add("Modem của " + n + " nằm sau một router khác, hoặc nhà mạng dùng IP chung.");
                if (sure && !all) continue;
                if (Sign(m, "h") && !Sign(m, "cr")) l.Add("Có thể do modem của " + n + " mỗi lần nối đổi một cổng khác.");
                if (Sign(m, "n")) l.Add("Có thể do modem của " + n + " chưa bật UPnP (hỏi không thấy trả lời).");
                if (r != null && r.Net == "") l.Add(n + " dùng bản cũ nên chưa xem được máy bên đó.");
            }
            if (Many(room, p.A, p.B) || Many(room, p.B, p.A))
            {
                Member bad = Many(room, p.A, p.B) ? p.A : p.B; int[] x = Around(room, bad);
                if (all || l.Count == 0) l.Add(CoreUtil.Name(bad) + " vướng với " + x[0] + " trên " + x[1] + " người, " + CoreUtil.Name(bad == p.A ? p.B : p.A) + " chỉ vướng với một, nên nhiều khả năng do mạng của " + CoreUtil.Name(bad) + ".");
            }
            if (l.Count == 0) l.Add("Chưa tìm ra lý do, hai máy đều không có dấu hiệu gì lạ.");
            return l;
        }

        /// <summary>Why this pair has no direct way, as far as the two PCs can see it themselves, and what each of them can do; null = it has one. A detour is none: the reason below it stays the same.</summary>
        public static string Why(RoomState room, LinkPair p)
        {
            if (p.Way != 'v' && Straight(p)) return null;
            string say = string.Join(" ", Reasons(room, p, true).ToArray()); List<string> l = new List<string>();
            foreach (Member m in new[] { p.A, p.B })
            {
                string n = CoreUtil.Name(m); LinkReport r = Rep(m);
                if (Sign(m, "b")) l.Add("Cách sửa: " + n + " xem lại tường lửa, phần mềm diệt virus, hoặc đổi mạng khác.");
                if (Sign(m, "w")) l.Add("Cách sửa: " + n + " tắt WARP rồi vào lại phòng.");
                if (Sign(m, "v")) l.Add("Cách sửa: " + n + " tắt VPN rồi vào lại phòng.");
                if (Sign(m, "c")) l.Add("Cách sửa: " + n + " gọi nhà mạng xin IP public.");
                if (Sign(m, "r")) l.Add("Cách sửa: " + n + " cắm máy vào modem chính, hoặc gọi nhà mạng xin IP public.");
                if (Sign(m, "n")) l.Add("Thử: " + n + " vào trang quản lý modem bật UPnP.");
                if (r != null && r.Net == "") l.Add("Cách sửa: " + n + " cập nhật client lên bản mới.");
            }
            if (p.Ms < 0) l.Add("Hai người xem dòng Tường lửa trong Cài đặt."); l.Insert(0, say);
            if (Sign(p.A, "k") && Sign(p.B, "k") && !Sign(p.A, "bwv") && !Sign(p.B, "bwv"))      // ZeroTier takes IPv6 by itself when both have it, no router is in the way then
            {
                bool x = Sign(p.A, "6"), y = Sign(p.B, "6"); string a = CoreUtil.Name(p.A), b = CoreUtil.Name(p.B);
                if (x && y) l.Insert(1, "IPv6: cả hai máy đều có mà vẫn chưa nối thẳng được.");
                else if (x || y)
                {
                    Member no = x ? p.B : p.A; string has = x ? a : b, n = x ? b : a;
                    if (Sign(no, "o")) { l.Insert(1, "IPv6: " + has + " có, " + n + " đang tắt trong Windows."); l.Add("Thử: " + n + " chọn Bật ở dòng IPv6 trong Cài đặt."); }
                    else if (Sign(no, "x")) l.Insert(1, "IPv6: " + has + " có, modem nhà " + n + " không cấp.");
                    else { l.Insert(1, "IPv6: " + has + " có, " + n + " không có."); l.Add("Thử: " + n + " bật IPv6 trong trang quản lý modem."); }
                }
                else if (!Sign(p.A, "ox") && !Sign(p.B, "ox")) { l.Insert(1, "IPv6: cả hai máy đều không có."); l.Add("Thử: cả hai bật IPv6 trong trang quản lý modem."); }
                else
                    foreach (Member m in new[] { p.B, p.A })
                    {
                        string n = CoreUtil.Name(m);
                        if (Sign(m, "o")) { l.Insert(1, "IPv6: " + n + " đang tắt trong Windows."); l.Add("Thử: " + n + " chọn Bật ở dòng IPv6 trong Cài đặt."); }
                        else if (Sign(m, "x")) l.Insert(1, "IPv6: modem nhà " + n + " không cấp.");
                        else l.Insert(1, "IPv6: " + n + " không có.");
                    }
            }
            return string.Join("\n", l.ToArray());
        }

        /// <summary>Which end has no path service; null = both have it.</summary>
        public static string Lacks(LinkPair p)
        {
            LinkReport a = LinkReport.Read(p.A.Status.Links), b = LinkReport.Read(p.B.Status.Links); bool x = a == null || !a.Path, y = b == null || !b.Path;
            return x && y ? CoreUtil.Name(p.A) + " và " + CoreUtil.Name(p.B) : x ? CoreUtil.Name(p.A) : y ? CoreUtil.Name(p.B) : null;
        }

        /// <summary>One member's ways to all others, one per line; null = nothing measured.</summary>
        public static string Of(RoomState room, Member m)
        {
            List<string> l = new List<string>(); foreach (LinkPair p in Pairs(room)) if (p.A == m || p.B == m) l.Add(Text(p));
            return l.Count == 0 ? null : string.Join("\n", l.ToArray());
        }

        /// <summary>Good enough to carry somebody else's traffic: straight, no loss, and not a detour itself.</summary>
        static bool Leg(List<LinkPair> pairs, List<Detour> all, string x, string c)
        {
            LinkPair p = Find(pairs, x, c);
            if (p == null || p.Ms < 0 || p.Loss >= WarnLoss || p.Way == 'r' || p.Way == 'v') return false;
            return !all.Exists(delegate(Detour d) { return d.State == Detour.Agreed && ((d.A == x && d.B == c) || (d.A == c && d.B == x)); });
        }

        /// <summary>The detour of this pair, null = none (short ids, any order).</summary>
        public static Detour For(RoomState room, string a, string b)
        {
            return Detour.Read(room.Via).Find(delegate(Detour x) { return (x.A == a && x.B == b) || (x.A == b && x.B == a); });
        }

        /// <summary>What is decided about it, as a sentence; null = nothing.</summary>
        public static string Say(RoomState room, Detour d, LinkPair p)
        {
            if (d == null) return null;
            string c = NameOf(room, d.C);
            return d.State == Detour.Left ? "Chủ phòng chọn để nguyên đường này." : d.State == Detour.Asked ? "Đang chờ " + c + " đồng ý cho nối nhờ." : d.State == Detour.Refused ? c + " đã từ chối."
                : d.State == Detour.Silent ? c + " không trả lời." : d.State == Detour.Useless ? "Đi qua " + c + " không nhanh hơn." : p != null && p.Way == 'v' ? "Đang nối nhờ " + c + "." : c + " đã đồng ý, đang chuyển đường.";
        }

        /// <summary>Who could be in the middle, best first.</summary>
        public static List<DetourChoice> Choices(RoomState room, string a, string b)
        {
            List<DetourChoice> l = new List<DetourChoice>(); List<LinkPair> pairs = Pairs(room); List<Detour> all = Detour.Read(room.Via);
            foreach (Member m in room.Members)
            {
                string c = Short(m.Id); if (c == null || c == a || c == b || !m.Online || !Leg(pairs, all, a, c) || !Leg(pairs, all, b, c)) continue;
                l.Add(new DetourChoice { Id = c, Name = CoreUtil.Name(m), Ms = Find(pairs, a, c).Ms + Find(pairs, b, c).Ms, Auto = Rep(m) != null && Rep(m).Auto });
            }
            l.Sort(delegate(DetourChoice x, DetourChoice y) { return x.Ms != y.Ms ? x.Ms.CompareTo(y.Ms) : string.CompareOrdinal(x.Id, y.Id); });
            return l;
        }

        public static bool Gains(LinkPair p, int over)
        {
            return over < BadMs && (p.Ms < 0 || p.Loss >= BadLoss || (over <= p.Ms - GainMs && over * 3 <= p.Ms * 2));
        }

        /// <summary>The way between these two already carries somebody else (one of them is in the middle of a detour, the other one an end of it). It cannot get a detour itself: Windows would be told
        /// to go to b over c and to c over d, and our service refuses such an order as a whole.</summary>
        internal static bool Carries(RoomState room, string a, string b)
        {
            return Detour.Read(room.Via).Exists(delegate(Detour d) { return d.State == Detour.Agreed && ((d.C == a && (d.A == b || d.B == b)) || (d.C == b && (d.A == a || d.B == a))); });
        }

        /// <summary>Whom to ask first: somebody who says yes by himself, if the way over him is good enough, else the quickest; null = nobody helps.</summary>
        public static DetourChoice First(RoomState room, LinkPair p, string a, string b, ICollection<string> not, bool autoOnly)
        {
            if (Carries(room, a, b)) return null;
            List<DetourChoice> l = Choices(room, a, b).FindAll(delegate(DetourChoice c) { return Gains(p, c.Ms) && (not == null || !not.Contains(c.Id)); });
            return l.Find(delegate(DetourChoice c) { return c.Auto; }) ?? (autoOnly || l.Count == 0 ? null : l[0]);
        }

        static string Now(LinkPair p) { return p == null ? "" : p.Ms < 0 ? "hiện không thấy nhau" : "hiện " + p.Ms + " ms" + (p.Loss >= WarnLoss ? ", mất " + p.Loss + "% gói tin" : ""); }

        /// <summary>The question this member has to answer now; null = none.</summary>
        public static DetourAsk AskFor(RoomState room, string myId)
        {
            if (room == null || room.Phase != RoomPhase.Waiting) return null;
            string me = Short(myId); List<Detour> all = Detour.Read(room.Via); List<LinkPair> pairs = all.Count == 0 ? null : Pairs(room);
            foreach (Detour d in all)
            {
                string a = NameOf(room, d.A), b = NameOf(room, d.B); LinkPair p = Find(pairs, d.A, d.B); string now = Now(p); if (now != "") now = " (" + now + ")";
                if (d.State == Detour.Asked && d.C == me)
                {
                    int over = -1; foreach (DetourChoice c in Choices(room, d.A, d.B)) if (c.Id == me) over = c.Ms;
                    return new DetourAsk { Key = d.Key, Title = "Cho " + a + " và " + b + " nối nhờ máy bạn?", Text = a + " và " + b + " nối với nhau yếu" + now + "."
                        + (over >= 0 ? " Đi qua máy bạn còn khoảng " + over + " ms." : "") + " Tốn rất ít mạng, máy bạn không bị chậm đi. Bạn rời phòng thì hai người tự trở về đường cũ." + (HasPath(room, me) ? "" : " Lần đầu Windows sẽ hỏi Yes/No một lần để cài phần nối vòng.") };
                }
                if (d.Open && room.HostId == myId)
                {
                    string c = NameOf(room, d.C);
                    DetourAsk q = new DetourAsk { Key = d.Key, Pick = true, Title = "Chọn người nối giúp " + a + " và " + b,
                        Text = (d.State == Detour.Refused ? c + " đã từ chối. " : d.State == Detour.Silent ? c + " không trả lời. " : "Đi qua " + c + " không nhanh hơn. ")
                            + a + " và " + b + " nối với nhau yếu" + now + ".",
                        Stay = "Để nguyên" + (p == null || p.Way == '?' ? "" : p.Way == 'r' ? " (qua máy chủ ZeroTier)" : " (nối thẳng)") + (p != null && p.Ms >= 0 ? "  ·  " + p.Ms + " ms" : "") };
                    foreach (DetourChoice x in Choices(room, d.A, d.B)) if (x.Id != d.C) q.Choices.Add(x);
                    return q;
                }
            }
            return null;
        }

        static bool HasPath(RoomState room, string me)
        {
            foreach (Member m in room.Members) if (Short(m.Id) == me && m.Status != null) { LinkReport r = LinkReport.Read(m.Status.Links); return r != null && r.Path; }
            return false;
        }

        public static string NameOf(RoomState room, string shortId)
        {
            foreach (Member m in room.Members) if (Short(m.Id) == shortId) return CoreUtil.Name(m);
            return "một người";
        }
    }

    /// <summary>Room host: finds the pairs that need a detour, waits for the answers and watches whether it helps.</summary>
    public sealed class DetourPlanner
    {
        readonly Dictionary<string, DateTime> _badSince = new Dictionary<string, DateTime>(), _since = new Dictionary<string, DateTime>();
        readonly Dictionary<string, int> _before = new Dictionary<string, int>();
        readonly Dictionary<string, HashSet<string>> _tried = new Dictionary<string, HashSet<string>>();      // pair -> who was asked for it already, so that two who do not help are not asked in turns

        readonly Dictionary<string, DateTime> _gone = new Dictionary<string, DateTime>(), _rest = new Dictionary<string, DateTime>();      // running match: pair -> the one in the middle is away since / the detour was given up at
        // a detour that was made because the pair went over a server ends in the waiting room once both ends have a direct way of their own (IPv6 came up, a router was opened).
        // _relay: pairs whose detour replaced a server; _free: both have the direct way since; _freed: ended for that; _noFree: that direct way was no good, never again in this room
        readonly HashSet<string> _relay = new HashSet<string>(), _freed = new HashSet<string>(), _noFree = new HashSet<string>(); readonly Dictionary<string, DateTime> _free = new Dictionary<string, DateTime>();

        static bool Same(Detour d, string a, string b) { return d.A == a && d.B == b; }

        /// <summary>The answer of the one who was asked. Returns the new Via.</summary>
        public string Answer(RoomState room, string fromId, string key, bool yes)
        {
            List<Detour> l = Detour.Read(room.Via); string from = LinkRules.Short(fromId);
            foreach (Detour d in l) if (d.Key == key && d.C == from && (d.State == Detour.Asked || (d.State == Detour.Agreed && !yes))) { d.State = yes ? Detour.Agreed : Detour.Refused; Remember(room, d); }
            return Detour.Write(l);
        }

        /// <summary>The room host decided: member = the next one to ask, null = leave it to ZeroTier.</summary>
        public string Pick(RoomState room, string key, string member)
        {
            List<Detour> l = Detour.Read(room.Via);
            foreach (Detour d in l)
                if (d.Key == key && d.Open)
                {
                    bool own = member != null && member == LinkRules.Short(room.HostId);        // naming himself is a yes
                    d.C = member ?? Detour.ZeroTier; d.State = member == null ? Detour.Left : own ? Detour.Agreed : Detour.Asked; Remember(room, d); break;
                }
            return Detour.Write(l);
        }

        /// <summary>The room host chooses for any pair, also one that is not weak or already has a detour. Only while the room waits: nobody sees a question inside the game.</summary>
        public string Set(RoomState room, string a, string b, string member)
        {
            if (a == null || b == null || a == b || member == a || member == b || room.Phase != RoomPhase.Waiting) return room.Via;
            if (string.CompareOrdinal(a, b) > 0) { string t = a; a = b; b = t; }
            List<Detour> l = Detour.Read(room.Via); l.RemoveAll(delegate(Detour x) { return Same(x, a, b); });
            bool own = member != null && member == LinkRules.Short(room.HostId);
            Detour d = new Detour { A = a, B = b, C = member ?? Detour.ZeroTier, State = member == null ? Detour.Left : own ? Detour.Agreed : Detour.Asked };
            l.Add(d); Remember(room, d); return Detour.Write(l);
        }

        void Remember(RoomState room, Detour d)
        {
            _since.Remove(d.Key); if (d.State != Detour.Agreed) return;
            LinkPair p = LinkRules.Find(LinkRules.Pairs(room), d.A, d.B); _before[d.A + d.B] = p != null && p.Way != 'v' && p.Ms >= 0 && p.Loss < LinkRules.BadLoss ? p.Ms : -1;
            if (p != null && p.Way == 'r') _relay.Add(d.A + d.B); else if (p != null && p.Way == 'd') _relay.Remove(d.A + d.B);
        }

        public string Step(RoomState room, DateTime now, Action<string> log)
        {
            List<LinkPair> pairs = LinkRules.Pairs(room); List<Detour> keep = new List<Detour>(); bool waiting = room.Phase == RoomPhase.Waiting;
            Dictionary<string, LinkReport> rep = new Dictionary<string, LinkReport>();
            foreach (Member m in room.Members)
            {
                string s = LinkRules.Short(m.Id); LinkReport r = m.Online && m.Status != null ? LinkReport.Read(m.Status.Links) : null;
                if (s != null && r != null) rep[s] = r;
            }
            HashSet<string> here = new HashSet<string>(); foreach (Member m in room.Members) { string s = LinkRules.Short(m.Id); if (s != null) here.Add(s); }
            foreach (Detour d in Detour.Read(room.Via))
            {
                if (!waiting)
                {
                    Detour r = Running(room, now, d, LinkRules.Find(pairs, d.A, d.B), rep, here, log);
                    if (r != null) keep.Add(r);
                    continue;
                }
                _gone.Remove(d.A + d.B); _rest.Remove(d.A + d.B);
                string k = d.A + d.B; bool there = d.C == Detour.ZeroTier || rep.ContainsKey(d.C);
                if (!rep.ContainsKey(d.A) || !rep.ContainsKey(d.B)) { _badSince.Remove(k); _tried.Remove(k); continue; }
                LinkPair p = LinkRules.Find(pairs, d.A, d.B);
                if (d.Open && p != null && p.Way != 'v')
                {
                    HashSet<string> not; if (!_tried.TryGetValue(k, out not)) _tried[k] = not = new HashSet<string>(); not.Add(d.C);
                    DetourChoice c = LinkRules.Level(p) == 0 || LinkRules.Lacks(p) != null ? null : LinkRules.First(room, p, d.A, d.B, not, true);
                    if (c != null) { log("links: " + d.Key + " " + d.State + " -> asks " + c.Name + ", who always says yes"); not.Add(c.Id); d.C = c.Id; d.State = Detour.Asked; _since.Remove(d.Key); }
                }
                if (d.State == Detour.Left || d.Open) { keep.Add(d); continue; }
                if (!there) { log("links: " + d.Key + " ended, the one in the middle is gone"); _since.Remove(d.Key); _badSince.Remove(k); continue; }
                if (!_since.ContainsKey(d.Key)) _since[d.Key] = now;
                double age = (now - _since[d.Key]).TotalMilliseconds;
                if (d.State == Detour.Asked)
                {
                    if (age > LinkRules.AnswerMs) { d.State = Detour.Silent; log("links: " + d.Key + " no answer"); }
                    keep.Add(d); continue;
                }
                if (!rep[d.A].Path || !rep[d.B].Path || !rep[d.C].Path || !rep[d.C].Forward) { _since[d.Key] = now; keep.Add(d); continue; }       // still waits for the one "Yes" of Windows
                if (p != null && p.Way == 'v' && p.Free && _relay.Contains(k) && !_noFree.Contains(k))
                {
                    DateTime f; if (!_free.TryGetValue(k, out f)) _free[k] = f = now;
                    if ((now - f).TotalMilliseconds >= LinkRules.FreeMs)
                    {
                        log("links: " + d.Key + " ended, the two have a direct way of their own now");
                        _free.Remove(k); _freed.Add(k); _since.Remove(d.Key); _badSince.Remove(k); continue;
                    }
                }
                else _free.Remove(k);
                int before; if (!_before.TryGetValue(k, out before)) before = -1;
                if (p != null && p.Way == 'v' && p.Ms >= 0 && p.Loss < LinkRules.BadLoss && (before < 0 || p.Ms < before)) _since[d.Key] = now;
                else if (age > LinkRules.ProveMs) { d.State = Detour.Useless; log("links: " + d.Key + " does not help" + (p == null ? "" : ": " + p.Ms + " ms, " + p.Loss + "% lost, before " + before)); }
                keep.Add(d);
            }
            foreach (LinkPair p in pairs)
            {
                string a = LinkRules.Short(p.A.Id), b = LinkRules.Short(p.B.Id); if (string.CompareOrdinal(a, b) > 0) { string t = a; a = b; b = t; }
                string k = a + b;
                if (keep.Exists(delegate(Detour d) { return Same(d, a, b); })) continue;
                if (LinkRules.Level(p) == 0 || (!waiting && p.Way != 'r' && LinkRules.Level(p) < 2)) { _badSince.Remove(k); continue; }      // running match: a direct way is only left when it is really bad
                if (!_badSince.ContainsKey(k)) _badSince[k] = now;
                if ((now - _badSince[k]).TotalMilliseconds < LinkRules.BadForMs || LinkRules.Lacks(p) != null) continue;     // nobody is asked for something that cannot work
                if (_freed.Remove(k)) { _noFree.Add(k); log("links: the direct way of " + a + " and " + b + " is no good, they stay on a detour from now on"); }
                if (!waiting)                                                   // nobody sees a question inside the game: only over somebody who always says yes
                {
                    _tried.Remove(k); Detour o = Over(room, p, new Detour { A = a, B = b, C = "", State = Detour.Agreed }, now, log); if (o != null) keep.Add(o);
                    continue;
                }
                _tried.Remove(k); DetourChoice c = LinkRules.First(room, p, a, b, null, false);
                if (c != null)
                {
                    Detour n = new Detour { A = a, B = b, C = c.Id, State = Detour.Asked }; keep.Add(n);
                    log("links: " + LinkRules.Text(p) + " -> asks " + c.Name + ", about " + c.Ms + " ms");
                }
            }
            return Detour.Write(keep);
        }

        /// <summary>A detour while a match runs (or is prepared or interrupted). A few seconds without a player end nothing: he comes back and the way is still there. When the one in the middle
        /// stays away or the way over him goes bad, somebody who always says yes takes over without a question. Null = the detour ends.</summary>
        Detour Running(RoomState room, DateTime now, Detour d, LinkPair p, Dictionary<string, LinkReport> rep, HashSet<string> here, Action<string> log)
        {
            string k = d.A + d.B; DateTime t;
            if (!here.Contains(d.A) || !here.Contains(d.B)) { _badSince.Remove(k); _tried.Remove(k); _gone.Remove(k); _rest.Remove(k); return null; }      // left the room
            if (d.State == Detour.Left) return d;
            if (!rep.ContainsKey(d.A) || !rep.ContainsKey(d.B)) { _since[d.Key] = now; _gone.Remove(k); return d; }
            if (d.State != Detour.Agreed)
            {
                if (d.State == Detour.Asked) _since[d.Key] = now;               // nobody sees a question inside the game: his time to answer runs in the waiting room only
                if (p == null || p.Way == 'v' || LinkRules.Level(p) == 0 || LinkRules.Lacks(p) != null) return d;
                bool rested = false;
                if (_rest.TryGetValue(k, out t))
                {
                    if ((now - t).TotalMilliseconds < LinkRules.AgainMs) return d;
                    _rest.Remove(k); _tried.Remove(k); rested = true;
                    DetourChoice again = LinkRules.Choices(room, d.A, d.B).Find(delegate(DetourChoice c) { return c.Id == d.C; });      // he had said yes for this pair
                    if (again != null && LinkRules.Gains(p, again.Ms) && !LinkRules.Carries(room, d.A, d.B)) { log("links: " + d.Key + " is tried again"); d.State = Detour.Agreed; Remember(room, d); return d; }
                }
                Detour other = Over(room, p, d, now, log); if (other != null) return other;
                if (rested) _rest[k] = now;                                     // not now: once more after the next rest
                return d;
            }
            if (!rep.ContainsKey(d.C))
            {
                if (!_gone.TryGetValue(k, out t)) _gone[k] = t = now;
                _since[d.Key] = now;
                Detour o = p == null || p.Way == 'v' || LinkRules.Level(p) == 0 || (now - t).TotalMilliseconds < LinkRules.GoneMs ? null : Over(room, p, d, now, log);
                if (o != null) return o;
                if (here.Contains(d.C)) return d;
                log("links: " + d.Key + " ended, the one in the middle is gone"); _since.Remove(d.Key); _badSince.Remove(k); _gone.Remove(k); return null;
            }
            _gone.Remove(k);
            if (!_since.ContainsKey(d.Key)) _since[d.Key] = now;
            if (!rep[d.A].Path || !rep[d.B].Path || !rep[d.C].Path || !rep[d.C].Forward) { _since[d.Key] = now; return d; }
            int before; if (!_before.TryGetValue(k, out before)) before = -1;
            if (p == null || (p.Way == 'v' && p.Ms >= 0 && p.Loss < LinkRules.BadLoss && (before < 0 || p.Ms < before))) { _since[d.Key] = now; return d; }
            if ((now - _since[d.Key]).TotalMilliseconds <= LinkRules.ProveMs) return d;
            log("links: " + d.Key + " went bad in the match: " + p.Ms + " ms, " + p.Loss + "% lost, before " + before);
            Detour n = Over(room, p, d, now, log); if (n != null) return n;
            _since.Remove(d.Key); _rest[k] = now; d.State = Detour.Useless; return d;
        }

        /// <summary>Somebody else who always says yes for this pair, already agreed; null = nobody. Everybody is taken once until the pair has rested.</summary>
        Detour Over(RoomState room, LinkPair p, Detour d, DateTime now, Action<string> log)
        {
            string k = d.A + d.B; HashSet<string> not; if (!_tried.TryGetValue(k, out not)) _tried[k] = not = new HashSet<string>(); not.Add(d.C);
            DetourChoice c = LinkRules.First(room, p, d.A, d.B, not, true); if (c == null) return null;
            log("links: " + LinkRules.Text(p) + " -> over " + c.Name + ", who always says yes, about " + c.Ms + " ms");
            not.Add(c.Id); _since.Remove(d.Key); _gone.Remove(k); _rest.Remove(k); int before; bool had = _before.TryGetValue(k, out before);
            Detour n = new Detour { A = d.A, B = d.B, C = c.Id, State = Detour.Agreed }; Remember(room, n); if (p.Way == 'v' && had) _before[k] = before;
            return n;
        }
    }
}
