// Lang.cs : the languages on the screen. The program builds every sentence in Vietnamese, also those that go over the network,
// and Lang.T puts it into the language of the player at the moment it is shown. So two players of one room can read different
// languages, and older versions understand the newer ones. One file per language: src\lang\vi.json, en.json ...
// (left the sentence of the program, right what is shown); a new file there is a new language in the settings.
// tests\lang\check.py says what a file lacks and adds new sentences.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace DeCheLan
{
    public static class Lang
    {
        sealed class Tpl { public string Vi, To; public string[] Parts; public int Weight; public bool Open; public Regex Rx; }

        static readonly object Gate = new object();
        static bool _on;                                                    // false: nothing to replace
        static string _code = "vi";
        static Dictionary<string, string> _exact, _loose, _cache, _parts;           // _loose: also when only big and small letters differ
        static List<Tpl> _tpls;

        public static string Code { get { return _code; } }

        public static void Set(string code)
        {
            lock (Gate)
            {
                _exact = new Dictionary<string, string>(); _loose = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); _cache = new Dictionary<string, string>(); _parts = new Dictionary<string, string>(); _tpls = new List<Tpl>(); _code = "vi";
                if (Load(code)) _code = code; else if (code != "vi") Load("vi");
                _tpls.Sort(delegate(Tpl x, Tpl y) { int c = y.Weight.CompareTo(x.Weight); return c != 0 ? c : string.CompareOrdinal(x.Vi, y.Vi); });
                _on = _exact.Count + _tpls.Count > 0;
            }
        }

        /// <summary>Code and own name of every language in the program, Vietnamese and English first.</summary>
        public static List<KeyValuePair<string, string>> All()
        {
            List<KeyValuePair<string, string>> l = new List<KeyValuePair<string, string>>();
            foreach (string n in typeof(Lang).Assembly.GetManifestResourceNames())
            {
                Match m = Regex.Match(n, "^([a-z]{2})\\.json$"); if (!m.Success) continue;
                Match name = Regex.Match(File(m.Groups[1].Value) ?? "", "\"_name\"\\s*:\\s*\"([^\"]+)\"");
                l.Add(new KeyValuePair<string, string>(m.Groups[1].Value, name.Success ? name.Groups[1].Value : m.Groups[1].Value));
            }
            l.Sort(delegate(KeyValuePair<string, string> a, KeyValuePair<string, string> b) { return string.CompareOrdinal(Order(a.Key), Order(b.Key)); });
            return l;
        }
        static string Order(string code) { return code == "vi" ? "0" : code == "en" ? "1" : "2" + code; }

        /// <summary>The sentence in the language of this player; what the table does not know stays as it is.</summary>
        public static string T(string s)
        {
            if (!_on || string.IsNullOrEmpty(s)) return s;
            lock (Gate)
            {
                string r;
                if (_cache.TryGetValue(s, out r)) return r;
                r = Go(s, 0) ?? s;
                if (_cache.Count > 3000) { _cache.Clear(); _parts.Clear(); }     // clocks and percents make ever new sentences
                _cache[s] = r;
                return r;
            }
        }

        /// <summary>The same inside the text of a XAML file: whole attribute values and element texts.</summary>
        public static string Xaml(string x)
        {
            if (!_on) return x;
            return Regex.Replace(x, "(?<=\")[^\"<>]+(?=\")|(?<=>)[^<>]+(?=<)", delegate(Match m)
            {
                if (!Vietnamese(m.Value)) return m.Value;
                string r = T(m.Value.Trim().Replace("&quot;", "\"").Replace("&amp;", "&"));
                return r.Replace("&", "&amp;").Replace("\"", "&quot;").Replace("<", "&lt;");
            });
        }

        const string Marks = "àáảãạăằắẳẵặâầấẩẫậèéẻẽẹêềếểễệìíỉĩịòóỏõọôồốổỗộơờớởỡợùúủũụưừứửữựỳýỷỹỵđ";
        public static bool Vietnamese(string s)
        {
            foreach (char c in s) if (c > 127 && Marks.IndexOf(char.ToLowerInvariant(c)) >= 0) return true;
            return false;
        }

        // ------------------------------------------------------------------ the table
        static string File(string code)
        {
            using (Stream s = typeof(Lang).Assembly.GetManifestResourceStream(code + ".json"))
            {
                if (s == null) return null;                                 // also in a test without the files
                using (StreamReader r = new StreamReader(s, Encoding.UTF8)) return r.ReadToEnd();
            }
        }

        static bool Load(string code)
        {
            string all = File(code); if (all == null) return false;
            foreach (Match m in Regex.Matches(all, "\"((?:[^\"\\\\]|\\\\.)+)\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\""))
            {
                string vi = Plain(m.Groups[1].Value), to = Plain(m.Groups[2].Value);
                if (to.Length == 0 || to == vi || vi == "_name") continue;             // not translated, or nothing to change
                bool holes = vi.IndexOf("{0}", StringComparison.Ordinal) >= 0;
                if (holes) Add(vi, to); else { _exact[vi] = to; if (!_loose.ContainsKey(vi)) _loose[vi] = to; }
                // the end or the beginning of a longer sentence: whatever stands before or after it comes along
                char a = vi[0], z = vi[vi.Length - 1];
                if (a == ' ' || a == ',' || a == '.' || a == ';' || a == '(') Add("{8}" + vi, "{8}" + to);
                if (z == ' ') Add(vi + "{9}", to + "{9}");
            }
            return true;
        }

        static string Plain(string s)
        {
            return Regex.Replace(s, "\\\\(u[0-9a-fA-F]{4}|.)", delegate(Match m)
            {
                string c = m.Groups[1].Value;
                return c.Length == 5 ? ((char)Convert.ToInt32(c.Substring(1), 16)).ToString() : c == "n" ? "\n" : c == "t" ? "\t" : c == "r" ? "\r" : c;
            });
        }

        static void Add(string vi, string to)
        {
            Tpl t = new Tpl { Vi = vi, To = to, Open = vi.StartsWith("{8}", StringComparison.Ordinal) || vi.EndsWith("{9}", StringComparison.Ordinal), Parts = Regex.Split(vi, "\\{\\d\\}") };
            foreach (string p in t.Parts) t.Weight += p.Length;
            _tpls.Add(t);
        }

        // ------------------------------------------------------------------ one sentence
        const string Dot = "  ·  ";

        /// <summary>null = not known.</summary>
        static string Go(string s, int depth)
        {
            if (s.Length == 0 || depth > 8) return null;
            string en;
            // inside a sentence a single word with a capital is somebody's name ("Quân", "Vàng"), not the heading of a column
            bool name = depth > 0 && s != "Khác" && char.IsUpper(s[0]) && s.IndexOf(' ') < 0;
            if (!name && _exact.TryGetValue(s, out en)) return en;
            if (!name && _loose.TryGetValue(s, out en)) return char.IsLower(s[0]) && en.Length > 0 && char.IsUpper(en[0]) && !Pronoun(en) ? char.ToLowerInvariant(en[0]) + en.Substring(1) : en;
            if (name || !Vietnamese(s)) return null;
            if (_parts.TryGetValue(s, out en)) return en;
            // the best of all ways: the one that leaves the fewest words untranslated, of equal ones the first
            string best = null; int left = int.MaxValue;
            foreach (Tpl t in _tpls) if (!t.Open && Better(Try(t, s, depth), ref best, ref left)) break;
            // several sentences or parts behind each other
            for (int k = 0; k < Seps.Length && left > 0; k++)
            {
                string sep = Seps[k];
                for (int i = s.IndexOf(sep, StringComparison.Ordinal); i > 0 && left > 0; i = s.IndexOf(sep, i + 1, StringComparison.Ordinal))
                {
                    int cut = sep == ". " ? i + 1 : i, next = i + sep.Length;
                    if (next >= s.Length) break;
                    string l = s.Substring(0, cut), r = s.Substring(next), tl = Go(l, depth + 1), tr = Go(r, depth + 1);
                    if (tl != null || tr != null) Better((tl ?? l) + s.Substring(cut, next - cut) + (tr ?? r), ref best, ref left);
                }
            }
            if (left > 0) foreach (Tpl t in _tpls) if (t.Open && Better(Try(t, s, depth), ref best, ref left)) break;
            // something in brackets or quotes
            if (left > 0)
            {
                string core = s.Trim(' ', '(', ')', '«', '»', '.'), to = core.Length == s.Length || core.Length == 0 ? null : Go(core, depth + 1);
                if (to != null) { int at = s.IndexOf(core, StringComparison.Ordinal); Better(s.Substring(0, at) + to + s.Substring(at + core.Length), ref best, ref left); }
            }
            if (depth > 0) _parts[s] = best;
            return best;
        }

        static readonly string[] Seps = { "\n", Dot, ". ", ": ", "; ", ", " };

        static bool Better(string en, ref string best, ref int left)
        {
            if (en == null) return false;
            int n = 0;
            foreach (Match w in Regex.Matches(en, "\\w+")) if (char.IsLower(w.Value[0]) && Vietnamese(w.Value)) n++;      // with a capital it is a name
            if (n < left) { best = en; left = n; }
            return left == 0;
        }

        static bool Pronoun(string en) { return en.StartsWith("I ", StringComparison.Ordinal) || en.StartsWith("Windows", StringComparison.Ordinal) || en.StartsWith("HLT", StringComparison.Ordinal) || en.StartsWith("DirectPlay", StringComparison.Ordinal); }

        static string Try(Tpl t, string s, int depth)
        {
            int at = 0;
            foreach (string p in t.Parts)
            {
                if (p.Length == 0) continue;
                int i = s.IndexOf(p, at, StringComparison.OrdinalIgnoreCase);
                if (i < 0) return null;
                at = i + p.Length;
            }
            if (t.Rx == null)
            {
                StringBuilder rx = new StringBuilder("^"); int last = 0;
                foreach (Match h in Regex.Matches(t.Vi, "\\{(\\d)\\}"))
                {
                    rx.Append(Regex.Escape(t.Vi.Substring(last, h.Index - last))).Append("(?<h").Append(h.Groups[1].Value).Append(">.*?)"); last = h.Index + h.Length;
                }
                t.Rx = new Regex(rx.Append(Regex.Escape(t.Vi.Substring(last))).Append("$").ToString(), RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            }
            Match m = t.Rx.Match(s);
            if (!m.Success) return null;
            // a line of parts with dots between them is translated part by part
            if (t.Vi.IndexOf(Dot, StringComparison.Ordinal) < 0 && s.IndexOf(Dot, StringComparison.Ordinal) >= 0) return null;
            string en = Regex.Replace(t.To, "\\[(\\d):([^|\\]]*)\\|([^\\]]*)\\]", delegate(Match n) { return m.Groups["h" + n.Groups[1].Value].Value.Trim() == "1" ? n.Groups[2].Value : n.Groups[3].Value; });
            en = Regex.Replace(en, "\\{(\\d)\\}", delegate(Match h) { string v = m.Groups["h" + h.Groups[1].Value].Value; return Go(v, depth + 1) ?? v; });
            return t.Vi[0] != '{' && char.IsLower(s[0]) && char.IsUpper(t.Vi[0]) && en.Length > 0 && t.To[0] != '{' && !Pronoun(en) ? char.ToLowerInvariant(en[0]) + en.Substring(1) : en;
        }

        // ------------------------------------------------------------------ the very first start
        /// <summary>"vi" in Vietnam, else "en", by the country of the Internet address; null = no answer in time. Asks Cloudflare, which sees nothing but the address.</summary>
        public static string ByAddress(int limitMs, Action<string> log)
        {
            string found = null;                                            // looking up the name of the site is not covered by the time limit of the request
            System.Threading.Thread t = new System.Threading.Thread(delegate() { found = Ask(limitMs, log); });
            t.IsBackground = true; t.Start();
            return t.Join(limitMs + 500) ? found : null;
        }

        static string Ask(int limitMs, Action<string> log)
        {
            try
            {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;                // TLS 1.2, not on by itself with .NET 4.0
                HttpWebRequest q = (HttpWebRequest)WebRequest.Create("https://www.cloudflare.com/cdn-cgi/trace");
                q.UserAgent = "Mozilla/5.0"; q.Timeout = q.ReadWriteTimeout = limitMs;
                using (WebResponse a = q.GetResponse()) using (StreamReader r = new StreamReader(a.GetResponseStream()))
                {
                    string land = Country(r.ReadToEnd());
                    log("language: country " + (land ?? "unknown"));
                    return land == null ? null : land == "VN" ? "vi" : "en";
                }
            }
            catch (Exception e) { log("language: " + e.Message); return null; }
        }

        /// <summary>The line "loc=VN" of the answer.</summary>
        public static string Country(string answer)
        {
            Match m = Regex.Match(answer ?? "", "^loc=([A-Z]{2})\\s*$", RegexOptions.Multiline);
            return m.Success && m.Groups[1].Value != "XX" ? m.Groups[1].Value : null;
        }

        /// <summary>Without an answer: a Windows in Vietnamese or with the clock of Vietnam.</summary>
        public static string ByWindows()
        {
            return System.Globalization.CultureInfo.InstalledUICulture.TwoLetterISOLanguageName == "vi" || System.Globalization.CultureInfo.CurrentCulture.TwoLetterISOLanguageName == "vi"
                || TimeZoneInfo.Local.Id == "SE Asia Standard Time" ? "vi" : "en";
        }
    }
}
