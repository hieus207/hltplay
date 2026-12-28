// NetPeople.cs : who else has the client open in the same network, and invitations into a room. Uses the sockets of the room search (NetDiscovery).
//   p = "I am here" to everybody every 4 s (also when leaving: state Gone);  i = invitation to one;  j = answer to it (got / yes / no / busy)
// An older client ignores all three. Everything here comes from other PCs: lengths, ids and addresses are checked.
using System;
using System.Collections.Generic;
using System.Net;

namespace DeCheLan.Net
{
    internal sealed class WPerson
    {
        public string id, to, nick, room, roomId, key, addr, ans;
        public int st, players;
    }

    internal sealed class NetPeople
    {
        const int EveryMs = 4000, TtlMs = 13000, MaxPeople = 64;
        sealed class Entry { public Person P; public IPEndPoint From; public long SeenMs; }
        sealed class Out { public string To; public RoomInvite Inv; public int Tries; public long NextMs; }

        readonly object _l = new object(); readonly int _port; readonly Action<WDisc, IPEndPoint> _send;      // null = to everybody
        readonly Func<string, bool> _near;                              // an address of the network we play on
        readonly Dictionary<string, Entry> _all = new Dictionary<string, Entry>(); readonly List<Out> _out = new List<Out>(); readonly List<string> _heard = new List<string>();
        List<string> _hints = new List<string>(); Person _me; long _lastMs; bool _dirty;

        public Action<string, bool> Met;                                // an address; true = heard from there, false = only told by somebody
        public Action Changed; public Action<RoomInvite> Invited; public Action<string, string> Answered;

        public NetPeople(int port, Action<WDisc, IPEndPoint> send, Func<string, bool> near) { _port = port; _send = send; _near = near; }

        public void SetMe(Person me) { lock (_l) { _me = me; _dirty = true; } }
        public void SetHints(List<string> ips) { lock (_l) _hints = new List<string>(ips); }
        public void Forget() { bool any; lock (_l) { any = _all.Count > 0; _all.Clear(); _dirty = true; } if (any) Fire(); }      // another network

        /// <summary>Everybody who is there or was named by the group network: the search for rooms asks them directly.</summary>
        public List<string> Addresses() { List<string> l = new List<string>(); lock (_l) { foreach (Entry e in _all.Values) l.Add(e.P.Ip); l.AddRange(_hints); } return l; }

        public List<Person> Snapshot()
        {
            List<Person> l = new List<Person>();
            lock (_l) foreach (Entry e in _all.Values) l.Add(new Person { Id = e.P.Id, Nickname = e.P.Nickname, Ip = e.P.Ip, State = e.P.State, RoomName = e.P.RoomName, RoomId = e.P.RoomId });
            l.Sort(delegate(Person x, Person y) { int c = string.Compare(x.Nickname, y.Nickname, StringComparison.CurrentCultureIgnoreCase); return c != 0 ? c : string.CompareOrdinal(x.Id, y.Id); });
            return l;
        }

        static WDisc Pack(string t, WPerson p) { return new WDisc { t = t, proto = Wire.Proto, who = p }; }
        WPerson Mine(PersonState st) { return new WPerson { id = _me.Id, nick = _me.Nickname, st = (int)st, room = _me.RoomName, roomId = _me.RoomId }; }

        List<IPEndPoint> Direct()
        {
            List<IPEndPoint> l = new List<IPEndPoint>(); HashSet<string> had = new HashSet<string>();
            foreach (Entry e in _all.Values) { l.Add(e.From); had.Add(e.P.Ip); }
            foreach (string ip in _hints) { IPAddress a; if (l.Count < 80 && had.Add(ip) && NetUtil.ParseIp(ip, out a)) l.Add(new IPEndPoint(a, _port)); }
            return l;
        }

        public void Tick(long now)
        {
            WDisc me = null; List<IPEndPoint> to = null; List<KeyValuePair<WDisc, IPEndPoint>> inv = new List<KeyValuePair<WDisc, IPEndPoint>>(); bool changed = false;
            lock (_l)
            {
                foreach (string id in new List<string>(_all.Keys)) if (now - _all[id].SeenMs > TtlMs) { _all.Remove(id); changed = true; }
                if (_me != null && !string.IsNullOrEmpty(_me.Nickname) && (now - _lastMs >= EveryMs || (_dirty && now - _lastMs >= 500)))
                {
                    _lastMs = now; _dirty = false; me = Pack("p", Mine(_me.State)); to = Direct();
                    List<string> l = new List<string>(); foreach (Entry e in _all.Values) if (l.Count < 30) l.Add(e.P.Ip);
                    if (l.Count > 0) me.know = string.Join(",", l.ToArray());
                }
                for (int i = _out.Count - 1; i >= 0; i--)
                {
                    Out o = _out[i]; Entry e; if (now < o.NextMs) continue;
                    if (o.Tries == 5 || _me == null || !_all.TryGetValue(o.To, out e)) { _out.RemoveAt(i); continue; }
                    o.Tries++; o.NextMs = now + 800;
                    WDisc d = Pack("i", new WPerson { id = _me.Id, to = o.To, nick = _me.Nickname, key = o.Inv.Key, room = o.Inv.RoomName, addr = o.Inv.Address, players = o.Inv.Players });
                    inv.Add(new KeyValuePair<WDisc, IPEndPoint>(d, e.From)); inv.Add(new KeyValuePair<WDisc, IPEndPoint>(d, new IPEndPoint(e.From.Address, _port)));
                }
            }
            if (me != null) { _send(me, null); foreach (IPEndPoint ep in to) _send(me, ep); }
            foreach (KeyValuePair<WDisc, IPEndPoint> k in inv) _send(k.Key, k.Value);
            if (changed) Fire();
        }

        /// <summary>The client ends: it disappears from the other lists at once.</summary>
        public void Bye()
        {
            WDisc d; List<IPEndPoint> to;
            lock (_l) { if (_me == null) return; d = Pack("p", Mine(PersonState.Gone)); to = Direct(); _me = null; }
            _send(d, null); foreach (IPEndPoint ep in to) _send(d, ep);
        }

        public void Invite(string to, RoomInvite inv) { lock (_l) { _out.RemoveAll(delegate(Out o) { return o.To == to; }); _out.Add(new Out { To = to, Inv = inv }); } }

        public void Answer(string to, string key, string ans)
        {
            WDisc d; Entry e;
            lock (_l) { if (_me == null || !_all.TryGetValue(to, out e)) return; d = Pack("j", new WPerson { id = _me.Id, to = to, key = key, ans = ans }); }
            for (int i = 0; i < 2; i++) { _send(d, e.From); _send(d, new IPEndPoint(e.From.Address, _port)); }          // twice: nothing repeats it
        }

        void Fire() { Action h = Changed; if (h != null) h(); }

        public void Handle(WDisc m, IPEndPoint from, long now)
        {
            WPerson w = m.who; string ip = from.Address.ToString(); if (w == null || !NetUtil.ValidId(w.id) || w.id.Length < 8 || !_near(ip)) return;
            string me; lock (_l) me = _me == null ? null : _me.Id; if (me == null || me == w.id) return;
            if (m.t == "p")
            {
                if (w.st < 0 || w.st > (int)PersonState.Gone) return;
                Person p = new Person { Id = w.id, Ip = ip, State = (PersonState)w.st, Nickname = NetUtil.OneLine(w.nick, 32, "?"), RoomName = NetUtil.OneLine(w.room, 40, ""), RoomId = NetUtil.ValidId(w.roomId) ? w.roomId : null };
                bool changed;
                lock (_l)
                {
                    Entry e; bool had = _all.TryGetValue(p.Id, out e);
                    if (p.State == PersonState.Gone) changed = _all.Remove(p.Id);
                    else
                    {
                        if (!had) { if (_all.Count >= MaxPeople) return; _dirty = true; }               // a new one gets to know us soon too
                        changed = !had || e.P.State != p.State || e.P.Nickname != p.Nickname || e.P.RoomName != p.RoomName || e.P.RoomId != p.RoomId || e.P.Ip != p.Ip;
                        // the search socket has a port of its own on every client; a packet can only come from there
                        _all[p.Id] = new Entry { P = p, From = from, SeenMs = now };
                    }
                }
                if (Met != null && p.State != PersonState.Gone)
                {
                    Met(ip, true); int n = 0; IPAddress a;
                    if (m.know != null && m.know.Length < 1000) foreach (string x in m.know.Split(',')) if (++n <= 30 && NetUtil.ParseIp(x, out a) && _near(x)) Met(x, false);
                }
                if (changed) Fire(); return;
            }
            if (w.to != me || !NetUtil.ValidId(w.key)) return;
            lock (_l) if (!_all.ContainsKey(w.id)) return;                  // somebody we do not see in the list
            if (m.t == "i")
            {
                string host; int port; if (!NetUtil.ParseEndpoint(w.addr, 1, out host, out port) || !_near(host)) return;
                Answer(w.id, w.key, "got");
                lock (_l) { if (_heard.Contains(w.key)) return; _heard.Add(w.key); if (_heard.Count > 50) _heard.RemoveAt(0); }
                Action<RoomInvite> h = Invited;
                if (h != null) h(new RoomInvite { Key = w.key, FromId = w.id, FromName = NetUtil.OneLine(w.nick, 32, "?"), RoomName = NetUtil.OneLine(w.room, 40, "Phòng"), Address = w.addr, Players = Math.Max(1, Math.Min(8, w.players)) });
            }
            else if (m.t == "j" && (w.ans == "got" || w.ans == "yes" || w.ans == "no" || w.ans == "busy"))
            {
                lock (_l) _out.RemoveAll(delegate(Out o) { return o.To == w.id && o.Inv.Key == w.key; });
                Action<string, string> h = Answered; if (h != null) h(w.id, w.key + "|" + w.ans);
            }
        }
    }
}
