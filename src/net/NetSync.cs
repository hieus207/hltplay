// NetSync.cs : helpers around RoomState and the "mirror" with which the room host finds out what changed since the last send.
using System;
using System.Collections.Generic;

namespace DeCheLan.Net
{
    internal static class NetState
    {
        public static int IndexOf(RoomState s, string id)
        {
            if (s == null || id == null) return -1;
            for (int i = 0; i < s.Members.Count; i++) if (s.Members[i].Id == id) return i;
            return -1;
        }

        public static Member Find(RoomState s, string id)
        {
            int i = IndexOf(s, id);
            return i < 0 ? null : s.Members[i];
        }

        public static int Get(Dictionary<string, int> d, string key)
        {
            int v;
            return key != null && d.TryGetValue(key, out v) ? v : 0;
        }

        public static MemberStatus LightStatus(MemberStatus st)
        {
            MemberStatus r = new MemberStatus();
            if (st != null) NetClone.CopyFields(st, r, "Saves");
            if (r.DataGroups == null) r.DataGroups = new List<string>();
            return r;
        }

        /// <summary>The record without the list of saves (that list travels on its own, only when it changed).</summary>
        public static Member Light(Member m)
        {
            Member r = new Member();
            NetClone.CopyFields(m, r, "Status");
            r.Status = LightStatus(m.Status);
            return r;
        }

        // A path of one PC means nothing on another one, and nothing from the network may ever be used as a file name.
        public static void StripPaths(SaveInfo s) { if (s != null) s.File = null; }

        /// <summary>What a member says about itself is shown to everybody, also in lines of the program: one line each, not longer than ours ever are.</summary>
        public static void ShortTexts(MemberStatus s)
        {
            s.Step = NetUtil.OneLine(s.Step, 200, null); s.Error = NetUtil.OneLine(s.Error, 500, null); s.SetupProblem = NetUtil.OneLine(s.SetupProblem, 500, null);
        }

        public static void StripPaths(Member m)
        {
            if (m == null) return;
            if (m.Status == null) m.Status = new MemberStatus();
            if (m.Status.Saves == null) m.Status.Saves = new List<SaveInfo>();
            foreach (SaveInfo s in m.Status.Saves) StripPaths(s);
        }

        public static void StripPaths(RoomState s)
        {
            if (s == null) return;
            StripPaths(s.Save);
            if (s.Plan != null) StripPaths(s.Plan.Save);
            foreach (Member m in s.Members) StripPaths(m);
        }

        public static void SortBySeat(RoomState s)
        {
            s.Members.Sort(delegate(Member a, Member b)
            {
                int c = a.Seat.CompareTo(b.Seat);
                return c != 0 ? c : string.CompareOrdinal(a.Id, b.Id);
            });
        }

        public static bool IsLoopback(string ip) { return ip != null && ip.StartsWith("127.", StringComparison.Ordinal); }
    }

    /// <summary>What the members have got so far, as JSON pieces. Diff() compares the new state with it and returns only the difference.</summary>
    internal sealed class NetMirror
    {
        string _head;
        readonly Dictionary<string, string> _a = new Dictionary<string, string>();
        readonly Dictionary<string, string> _s = new Dictionary<string, string>();
        readonly Dictionary<string, int> _ack = new Dictionary<string, int>();
        readonly Dictionary<string, int> _port = new Dictionary<string, int>();
        List<string> _chat = new List<string>();

        public void Clear()
        {
            _head = null; _a.Clear(); _s.Clear(); _ack.Clear(); _port.Clear(); _chat = new List<string>();
        }

        /// <summary>only = id of the one member whose record may have changed (cheap path), null = compare everything. null result = no change.</summary>
        public WDelta Diff(RoomState s, string only, Dictionary<string, int> ports, Dictionary<string, int> acks)
        {
            WDelta d = new WDelta();
            bool any = false;
            if (only == null)
            {
                RoomState shell = new RoomState();
                NetClone.CopyFields(s, shell, "Members", "Chat", "Version");
                shell.Members = new List<Member>(); shell.Chat = new List<ChatLine>(); shell.Version = 0;
                string hj = NetJson.Text(shell);
                if (hj != _head) { _head = hj; d.head = shell; any = true; }

                List<string> gone = new List<string>();
                foreach (string id in _a.Keys) if (NetState.IndexOf(s, id) < 0) gone.Add(id);
                foreach (string id in gone)
                {
                    _a.Remove(id); _s.Remove(id); _ack.Remove(id); _port.Remove(id);
                    d.del.Add(id); any = true;
                }

                List<string> cj = new List<string>(s.Chat.Count);
                foreach (ChatLine line in s.Chat) cj.Add(NetJson.Text(line));
                int drop = 0;
                for (; drop < _chat.Count; drop++)
                {
                    int n = _chat.Count - drop;
                    if (n > cj.Count) continue;
                    bool same = true;
                    for (int i = 0; i < n; i++) if (_chat[drop + i] != cj[i]) { same = false; break; }
                    if (same) break;
                }
                int kept = _chat.Count - drop;
                if (drop > 0 || cj.Count > kept)
                {
                    d.chatDrop = drop;
                    for (int i = kept; i < cj.Count; i++) d.chatAdd.Add(s.Chat[i]);
                    any = true;
                }
                _chat = cj;
            }
            foreach (Member m in s.Members)
            {
                if (only != null && m.Id != only) continue;
                Member light = NetState.Light(m);
                string aj = NetJson.Text(light), sj = NetJson.Text(m.Status.Saves);
                int ack = NetState.Get(acks, m.Id), port = NetState.Get(ports, m.Id);
                string old;
                bool na = !_a.TryGetValue(m.Id, out old) || old != aj;
                bool ns = !_s.TryGetValue(m.Id, out old) || old != sj;
                bool nk = NetState.Get(_ack, m.Id) != ack || NetState.Get(_port, m.Id) != port;
                if (!na && !ns && !nk) continue;
                WMem w = new WMem();
                w.id = m.Id; w.port = port; w.ack = ack;
                if (na) w.a = light;
                if (ns) { w.hs = true; w.s = m.Status.Saves; }
                _a[m.Id] = aj; _s[m.Id] = sj; _ack[m.Id] = ack; _port[m.Id] = port;
                d.mem.Add(w); any = true;
            }
            return any ? d : null;
        }
    }
}
