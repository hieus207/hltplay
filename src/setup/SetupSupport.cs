// SetupSupport.cs : helpers of the setup part: log file, small JSON, safe file writing, folder rights.
// C# 5 only. Names start with "Setup" so that they do not collide with helpers of other parts.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;

namespace DeCheLan
{
    /// <summary>
    /// Log of the setup part. No file is written until SetFile was called (SaveStore does that with the profile folder
    /// when nobody did it before); the last lines are always kept in memory.
    /// </summary>
    public static class SetupLog
    {
        static readonly object Gate = new object();
        static string _file;
        static readonly Queue<string> Last = new Queue<string>();
        const int KeepLines = 400;
        const long MaxBytes = 2 * 1024 * 1024;

        /// <summary>Optional second receiver (the core's own log). Called on the thread that writes, must not throw.</summary>
        public static Action<string> Sink;

        public static string File { get { lock (Gate) return _file; } }

        public static void SetFile(string path) { lock (Gate) _file = string.IsNullOrEmpty(path) ? null : path; }

        public static void SetFileIfUnset(string path) { lock (Gate) { if (_file == null && !string.IsNullOrEmpty(path)) _file = path; } }

        public static string[] Recent() { lock (Gate) return Last.ToArray(); }

        public static void Write(string area, string message)
        {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + " [" + area + "] " + (message ?? "").Replace("\r", " ").Replace("\n", " | ");
            lock (Gate)
            {
                Last.Enqueue(line);
                while (Last.Count > KeepLines) Last.Dequeue();
                if (_file != null)
                {
                    try
                    {
                        string dir = Path.GetDirectoryName(_file);
                        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                        try
                        {
                            var fi = new FileInfo(_file);
                            if (fi.Exists && fi.Length > MaxBytes)
                            {
                                string old = _file + ".old";
                                if (System.IO.File.Exists(old)) System.IO.File.Delete(old);
                                System.IO.File.Move(_file, old);
                            }
                        }
                        catch (Exception) { }
                        using (var fs = new FileStream(_file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
                        {
                            byte[] b = new UTF8Encoding(false).GetBytes(line + "\r\n");
                            fs.Write(b, 0, b.Length);
                        }
                    }
                    catch (Exception) { }                             // a log must never break the program
                }
            }
            Action<string> sink = Sink;
            if (sink != null) { try { sink(line); } catch (Exception) { } }
        }
    }

    /// <summary>Very small JSON reader and writer (objects, arrays, strings, numbers, true/false/null). Throws FormatException on bad text.</summary>
    internal static class SetupJson
    {
        public static string Write(object value)
        {
            var sb = new StringBuilder();
            WriteValue(sb, value, 0);
            return sb.ToString();
        }

        static void WriteValue(StringBuilder sb, object v, int indent)
        {
            if (v == null) { sb.Append("null"); return; }
            if (v is string) { WriteString(sb, (string)v); return; }
            if (v is bool) { sb.Append((bool)v ? "true" : "false"); return; }
            if (v is int) { sb.Append(((int)v).ToString(CultureInfo.InvariantCulture)); return; }
            if (v is long) { sb.Append(((long)v).ToString(CultureInfo.InvariantCulture)); return; }
            if (v is double) { sb.Append(((double)v).ToString("R", CultureInfo.InvariantCulture)); return; }
            var d = v as IDictionary<string, object>;
            if (d != null)
            {
                sb.Append('{');
                bool first = true;
                foreach (var kv in d)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    sb.Append("\r\n").Append(' ', 2 * (indent + 1));
                    WriteString(sb, kv.Key);
                    sb.Append(": ");
                    WriteValue(sb, kv.Value, indent + 1);
                }
                if (!first) sb.Append("\r\n").Append(' ', 2 * indent);
                sb.Append('}');
                return;
            }
            var l = v as System.Collections.IEnumerable;
            if (l != null)
            {
                sb.Append('[');
                bool first = true;
                foreach (object o in l)
                {
                    if (!first) sb.Append(", ");
                    first = false;
                    WriteValue(sb, o, indent + 1);
                }
                sb.Append(']');
                return;
            }
            WriteString(sb, Convert.ToString(v, CultureInfo.InvariantCulture));
        }

        static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20 || char.IsSurrogate(c) && false) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        public static object Parse(string text)
        {
            if (text == null) throw new FormatException("json: empty");
            int i = 0;
            if (text.Length > 0 && text[0] == '\uFEFF') i = 1;
            object v = ParseValue(text, ref i, 0);
            SkipWs(text, ref i);
            if (i != text.Length) throw new FormatException("json: text after the end at " + i);
            return v;
        }

        static void SkipWs(string s, ref int i) { while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\r' || s[i] == '\n')) i++; }

        static object ParseValue(string s, ref int i, int depth)
        {
            if (depth > 32) throw new FormatException("json: too deep");
            SkipWs(s, ref i);
            if (i >= s.Length) throw new FormatException("json: cut off");
            char c = s[i];
            if (c == '{')
            {
                i++;
                var d = new Dictionary<string, object>();
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == '}') { i++; return d; }
                while (true)
                {
                    SkipWs(s, ref i);
                    if (i >= s.Length || s[i] != '"') throw new FormatException("json: name expected at " + i);
                    string k = ParseString(s, ref i);
                    SkipWs(s, ref i);
                    if (i >= s.Length || s[i] != ':') throw new FormatException("json: ':' expected at " + i);
                    i++;
                    d[k] = ParseValue(s, ref i, depth + 1);
                    SkipWs(s, ref i);
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    if (i < s.Length && s[i] == '}') { i++; return d; }
                    throw new FormatException("json: ',' or '}' expected at " + i);
                }
            }
            if (c == '[')
            {
                i++;
                var l = new List<object>();
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ']') { i++; return l; }
                while (true)
                {
                    l.Add(ParseValue(s, ref i, depth + 1));
                    SkipWs(s, ref i);
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    if (i < s.Length && s[i] == ']') { i++; return l; }
                    throw new FormatException("json: ',' or ']' expected at " + i);
                }
            }
            if (c == '"') return ParseString(s, ref i);
            if (string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
            if (string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
            if (string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
            int st = i;
            while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '-' || s[i] == '+' || s[i] == '.' || s[i] == 'e' || s[i] == 'E')) i++;
            if (i == st) throw new FormatException("json: unexpected character at " + i);
            string num = s.Substring(st, i - st);
            long lv;
            if (long.TryParse(num, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out lv)) return lv;
            double dv;
            if (double.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out dv)) return dv;
            throw new FormatException("json: bad number at " + st);
        }

        static string ParseString(string s, ref int i)
        {
            i++;                                                      // opening quote
            var sb = new StringBuilder();
            while (true)
            {
                if (i >= s.Length) throw new FormatException("json: text cut off inside a string");
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= s.Length) throw new FormatException("json: text cut off inside a string");
                char e = s[i++];
                switch (e)
                {
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u':
                        if (i + 4 > s.Length) throw new FormatException("json: bad \\u");
                        int code;
                        if (!int.TryParse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code)) throw new FormatException("json: bad \\u");
                        sb.Append((char)code);
                        i += 4;
                        break;
                    default: sb.Append(e); break;                     // \" \\ \/
                }
            }
        }

        // ---- typed access that never throws
        public static string Str(IDictionary<string, object> d, string key)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return null;
            return v as string ?? Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        public static int Int(IDictionary<string, object> d, string key, int fallback)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return fallback;
            try
            {
                if (v is long) { long l = (long)v; return l > int.MaxValue || l < int.MinValue ? fallback : (int)l; }
                if (v is double) { double x = (double)v; return x > int.MaxValue || x < int.MinValue || double.IsNaN(x) ? fallback : (int)x; }
                int r;
                if (v is string && int.TryParse((string)v, NumberStyles.Integer, CultureInfo.InvariantCulture, out r)) return r;
            }
            catch (Exception) { }
            return fallback;
        }

        public static IDictionary<string, object> Obj(IDictionary<string, object> d, string key)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v)) return null;
            return v as IDictionary<string, object>;
        }

        public static List<object> Arr(IDictionary<string, object> d, string key)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v)) return null;
            return v as List<object>;
        }
    }

    /// <summary>File writing that cannot destroy the old file: write a temporary file next to it, flush to disk, then swap.</summary>
    internal static class SetupFiles
    {
        /// <summary>Writes data to path. tempPath must be on the same volume (normally path + ".tmp"). backupPath may be null.</summary>
        public static void WriteAtomic(string path, string tempPath, string backupPath, byte[] data)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(data, 0, data.Length);
                fs.Flush(true);                                       // really on disk before the swap
            }
            Exception last = null;
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    if (File.Exists(path))
                    {
                        try { File.Replace(tempPath, path, backupPath, true); }
                        catch (PlatformNotSupportedException) { ReplaceByMove(path, tempPath, backupPath); }
                        catch (IOException)
                        {
                            if (!File.Exists(tempPath)) return;       // Replace did its work but reported a side problem
                            ReplaceByMove(path, tempPath, backupPath);
                        }
                    }
                    else File.Move(tempPath, path);
                    return;
                }
                catch (IOException e) { last = e; }
                catch (UnauthorizedAccessException e) { last = e; }
                Thread.Sleep(40);                                     // somebody (virus scanner, the game) holds the file for a moment
            }
            try { File.Delete(tempPath); } catch (Exception) { }
            if (last != null) throw last;
        }

        static void ReplaceByMove(string path, string tempPath, string backupPath)
        {
            if (backupPath != null)
            {
                try { File.Copy(path, backupPath, true); } catch (Exception) { }
            }
            // MoveFileEx with "replace existing" is one step for the file system: the name always points to a whole file
            if (!MoveFileEx(tempPath, path, 1 | 8)) throw new IOException("MoveFileEx " + System.Runtime.InteropServices.Marshal.GetLastWin32Error());
        }

        [System.Runtime.InteropServices.DllImport("kernel32", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern bool MoveFileEx(string from, string to, int flags);

        /// <summary>Reads a whole file that somebody else may be writing. Null when it cannot be opened now.</summary>
        public static byte[] ReadShared(string path, long maxBytes)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    long len = fs.Length;
                    if (len > maxBytes) return null;
                    var b = new byte[(int)len];
                    int got = 0;
                    while (got < b.Length)
                    {
                        int n = fs.Read(b, got, b.Length - got);
                        if (n <= 0) break;
                        got += n;
                    }
                    if (got != b.Length) Array.Resize(ref b, got);
                    return b;
                }
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (System.Security.SecurityException) { return null; }
            catch (NotSupportedException) { return null; }
            catch (ArgumentException) { return null; }
        }

        public static string NormalizeDir(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return null;
            try
            {
                string d = dir.Trim().Trim('"').Trim();
                if (d.Length == 0) return null;
                d = Path.GetFullPath(d);
                if (d.Length > 3) d = d.TrimEnd('\\', '/');
                return d;
            }
            catch (Exception) { return null; }
        }

        public static bool SamePath(string a, string b)
        {
            if (a == null || b == null) return false;
            return string.Equals(a.TrimEnd('\\', '/'), b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>Rights of the current user on a folder, read from the access list only: nothing is written to find out.</summary>
    internal static class SetupAccess
    {
        /// <summary>True/false when the access list gives an answer, null when it cannot be read.</summary>
        public static bool? CanCreateFiles(string dir)
        {
            return Has(dir, FileSystemRights.CreateFiles);
        }

        public static bool? CanList(string dir)
        {
            return Has(dir, FileSystemRights.ListDirectory);
        }

        static bool? Has(string dir, FileSystemRights needed)
        {
            try
            {
                var di = new DirectoryInfo(dir);
                if (!di.Exists) return null;
                DirectorySecurity sec = di.GetAccessControl(AccessControlSections.Access);
                AuthorizationRuleCollection rules = sec.GetAccessRules(true, true, typeof(SecurityIdentifier));
                var mine = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                {
                    if (id.User != null) mine.Add(id.User.Value);
                    if (id.Groups != null) foreach (IdentityReference g in id.Groups) mine.Add(g.Value);   // groups that are "deny only" are not in this list
                }
                mine.Add("S-1-1-0");                                  // Everyone
                mine.Add("S-1-5-11");                                 // Authenticated Users
                foreach (AuthorizationRule r0 in rules)
                {
                    var r = r0 as FileSystemAccessRule;
                    if (r == null) continue;
                    if ((r.PropagationFlags & PropagationFlags.InheritOnly) != 0) continue;   // for children only
                    if (!mine.Contains(r.IdentityReference.Value)) continue;
                    if ((r.FileSystemRights & needed) == 0) continue;
                    return r.AccessControlType == AccessControlType.Allow;                    // first matching entry decides, as Windows does
                }
                return false;
            }
            catch (Exception) { return null; }
        }
    }
}
