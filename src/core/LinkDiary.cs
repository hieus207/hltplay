// LinkDiary.cs : the diary of the network map: which pair of players did not get a direct way, since when and why as far as it can be seen from here.
// Kept in the profile (net-log.txt), so that it can still be read the day after. Names only, never an address.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace DeCheLan
{
    public sealed class LinkDiary
    {
        public const int RelayMs = 60000;               // ZeroTier begins over its servers and finds the direct way within some seconds: only after a minute it has failed
        public const int LostMs = 15000, DirectMs = 5000, ViaMs = 3000, GapMs = 5000, ForgetMs = 600000, Keep = 200;

        sealed class Seen { public char Now, Said; public DateTime Since, Last; }        // d direct, r over a server, v over a player, x no answer
        readonly Dictionary<string, Seen> _pairs = new Dictionary<string, Seen>(); readonly Dictionary<string, char> _via = new Dictionary<string, char>();
        readonly string _file; readonly Action<string> _log; List<NetEvent> _all = new List<NetEvent>(); int _lines;

        public LinkDiary(string file, Action<string> log) { _file = file; _log = log; Load(); }

        /// <summary>Oldest first; a new list after every change, never changed itself.</summary>
        public List<NetEvent> All { get { return _all; } }
        public void Forget() { _pairs.Clear(); _via.Clear(); }

        /// <summary>true = something was written down.</summary>
        public bool Step(RoomState room, DateTime now)
        {
            List<NetEvent> add = new List<NetEvent>();
            foreach (LinkPair p in LinkRules.Pairs(room))
            {
                char way = p.Ms < 0 ? 'x' : p.Way; if (way != 'd' && way != 'r' && way != 'v' && way != 'x') continue;
                string a = LinkRules.Short(p.A.Id), b = LinkRules.Short(p.B.Id), k = string.CompareOrdinal(a, b) < 0 ? a + b : b + a; Seen s;
                if (!_pairs.TryGetValue(k, out s) || (now - s.Last).TotalMilliseconds > ForgetMs) _pairs[k] = s = new Seen { Since = now, Last = now, Now = way };
                if (s.Now != way || (now - s.Last).TotalMilliseconds > GapMs) { s.Now = way; s.Since = now; }
                s.Last = now;
                if (s.Said == way || (now - s.Since).TotalMilliseconds < (way == 'r' ? RelayMs : way == 'x' ? LostMs : way == 'v' ? ViaMs : DirectMs)) continue;
                char was = s.Said; s.Said = way; if (way == 'd' && was == '\0') continue;             // the good case is not worth a line
                Detour d = LinkRules.For(room, a, b);
                string text = way == 'd' ? "Đã nối thẳng, " + p.Ms + " ms."
                    : way == 'v' ? "Đang nối nhờ " + LinkRules.NameOf(room, d == null ? null : d.C) + ", " + p.Ms + " ms."
                    : way == 'x' ? "Hai máy không thấy nhau."
                    : was == 'd' ? "Mất đường nối thẳng, đang đi vòng qua máy chủ ZeroTier, " + p.Ms + " ms."
                    : was == 'v' ? "Hết nối nhờ, đang đi vòng qua máy chủ ZeroTier, " + p.Ms + " ms."
                    : "Không nối thẳng được, đang đi vòng qua máy chủ ZeroTier, " + p.Ms + " ms.";
                add.Add(new NetEvent { TimeUtc = now, Pair = CoreUtil.Name(p.A) + " ↔ " + CoreUtil.Name(p.B), Text = text, Why = LinkRules.Why(room, p), Level = way == 'd' || way == 'v' ? 0 : Math.Max(1, LinkRules.Level(p)) });
            }
            List<Detour> all = Detour.Read(room.Via);
            foreach (Detour d in all)
            {
                char old; if (_via.TryGetValue(d.Key, out old) && old == d.State) continue;
                _via[d.Key] = d.State; if (!d.Open) continue;                   // refused, no answer, no help
                add.Add(new NetEvent { TimeUtc = now, Pair = LinkRules.NameOf(room, d.A) + " ↔ " + LinkRules.NameOf(room, d.B), Text = LinkRules.Say(room, d, null), Level = 1 });
            }
            foreach (string k in new List<string>(_via.Keys)) if (!all.Exists(delegate(Detour d) { return d.Key == k; })) _via.Remove(k);
            if (add.Count == 0) return false;
            List<NetEvent> n = new List<NetEvent>(_all); n.AddRange(add); if (n.Count > Keep) n.RemoveRange(0, n.Count - Keep); _all = n;
            Save(add); return true;
        }

        /// <summary>Something that is no change of a pair: a match that stood still, and whose connection it was.</summary>
        public void Note(DateTime now, string who, string text, int level)
        {
            List<NetEvent> add = new List<NetEvent> { new NetEvent { TimeUtc = now, Pair = who, Text = text, Level = level } }, n = new List<NetEvent>(_all);
            n.AddRange(add); if (n.Count > Keep) n.RemoveRange(0, n.Count - Keep); _all = n; Save(add);
        }

        // ---- the file: one line each, "time <tab> level <tab> pair <tab> text <tab> why"
        static string Flat(string s) { return (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' '); }
        static string Line(NetEvent e) { return e.TimeUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) + "\t" + e.Level + "\t" + Flat(e.Pair) + "\t" + Flat(e.Text) + "\t" + Flat((e.Why ?? "").Replace("\n", "¶")) + "\r\n"; }

        void Load()
        {
            if (_file == null) return;
            try
            {
                if (!File.Exists(_file)) return;
                foreach (string l in File.ReadAllLines(_file, Encoding.UTF8))
                {
                    _lines++; string[] f = l.Split('\t'); DateTime t; int level;
                    if (f.Length < 5 || !DateTime.TryParse(f[0], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t) || !int.TryParse(f[1], out level)) continue;
                    _all.Add(new NetEvent { TimeUtc = t, Level = level, Pair = f[2], Text = f[3], Why = f[4].Length == 0 ? null : f[4].Replace("¶", "\n") });
                }
                if (_all.Count > Keep) _all.RemoveRange(0, _all.Count - Keep);
            }
            catch (IOException e) { _log("net log: " + e.Message); }
            catch (UnauthorizedAccessException e) { _log("net log: " + e.Message); }
        }

        void Save(List<NetEvent> add)
        {
            foreach (NetEvent e in add) _log("net log: " + e.Pair + ": " + e.Text + (e.Why == null ? "" : " " + e.Why));
            if (_file == null) return;
            bool whole = (_lines += add.Count) > 2 * Keep; StringBuilder b = new StringBuilder(); foreach (NetEvent e in whole ? _all : add) b.Append(Line(e));
            try { if (whole) { File.WriteAllText(_file, b.ToString(), Encoding.UTF8); _lines = _all.Count; } else File.AppendAllText(_file, b.ToString(), Encoding.UTF8); }
            catch (IOException e) { _log("net log: " + e.Message); }
            catch (UnauthorizedAccessException e) { _log("net log: " + e.Message); }
        }
    }
}
