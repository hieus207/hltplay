// PeerNames.cs : the names of the PCs of the group network, kept in <profile>\names.txt ("ip<TAB>name"), so that a PC that is on but not in HLTPlay
// is shown with the name its player used last. The address of a PC in the group network never changes.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DeCheLan
{
    public sealed class PeerNames
    {
        public const int Max = 100, WriteEveryMs = 30000, QuietMs = 10000;         // QuietMs: a PC that has just come gets so long to say its name
        readonly string _file; readonly Action<string> _log; readonly Dictionary<string, string> _names = new Dictionary<string, string>(); readonly Dictionary<string, DateTime> _since = new Dictionary<string, DateTime>();
        bool _dirty; DateTime _written = DateTime.MinValue;

        public PeerNames(string file, Action<string> log)
        {
            _file = file; _log = log;
            try
            {
                if (file != null && File.Exists(file))
                    foreach (string l in File.ReadAllLines(file, Encoding.UTF8)) { string[] f = l.Split('\t'); if (f.Length == 2 && f[0].Length <= 15 && f[1].Length > 0 && f[1].Length <= 40 && _names.Count < Max) _names[f[0]] = f[1]; }
            }
            catch (Exception e) { log("names: not read: " + e.Message); }
        }

        /// <summary>The PCs of the group network nobody is heard from, by the last name; "" = never met by name. Those with a name first.</summary>
        public List<string> Quiet(List<VlanPeer> peers, List<Person> people, DateTime now)
        {
            HashSet<string> here = new HashSet<string>(), seen = new HashSet<string>();
            foreach (Person p in people)
            {
                if (string.IsNullOrEmpty(p.Ip)) continue;
                here.Add(p.Ip); string had;
                if (!string.IsNullOrEmpty(p.Nickname) && (_names.TryGetValue(p.Ip, out had) ? had != p.Nickname : _names.Count < Max)) { _names[p.Ip] = p.Nickname; _dirty = true; }
            }
            List<string> r = new List<string>();
            if (peers != null)
                foreach (VlanPeer p in peers)
                {
                    if (p.Ip == null || !seen.Add(p.Ip)) continue;
                    if (here.Contains(p.Ip)) { _since.Remove(p.Ip); continue; }
                    DateTime t; if (!_since.TryGetValue(p.Ip, out t)) _since[p.Ip] = t = now;
                    string name; if ((now - t).TotalMilliseconds >= QuietMs) r.Add(_names.TryGetValue(p.Ip, out name) ? name : "");
                }
            foreach (string ip in new List<string>(_since.Keys)) if (!seen.Contains(ip)) _since.Remove(ip);
            r.Sort(delegate(string a, string b) { return a.Length == 0 || b.Length == 0 ? b.Length.CompareTo(a.Length) : string.Compare(a, b, StringComparison.CurrentCultureIgnoreCase); });
            return r;
        }

        public void Save(DateTime now, bool end)
        {
            if (!_dirty || _file == null || (!end && (now - _written).TotalMilliseconds < WriteEveryMs)) return;
            _dirty = false; _written = now; StringBuilder b = new StringBuilder();
            foreach (KeyValuePair<string, string> k in _names) b.Append(k.Key).Append('\t').Append(k.Value.Replace('\t', ' ')).Append("\r\n");
            try { File.WriteAllText(_file, b.ToString(), new UTF8Encoding(false)); } catch (Exception e) { _dirty = true; _log("names: not written: " + e.Message); }
        }
    }
}
