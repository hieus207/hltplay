// NetSupport.cs : small helpers of the net part: log, clock, event queue, JSON, deep copy and clean-up of data.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace DeCheLan.Net
{
    internal sealed class NetProtocolException : Exception
    {
        public NetProtocolException(string message) : base(message) { }
    }

    // ------------------------------------------------------------------------------------------ log
    internal sealed class NetLog
    {
        static readonly object FileLock = new object();
        const long MaxBytes = 2 * 1024 * 1024;
        readonly string _file;
        readonly string _tag;
        long _noiseWindow;
        int _noiseCount;

        public NetLog(string file, string tag)
        {
            _file = string.IsNullOrEmpty(file) ? null : file;
            _tag = string.IsNullOrEmpty(tag) ? "net" : "net:" + tag;
        }

        public void Write(string text)
        {
            if (_file == null) return;
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " [" + _tag + "] " + Clean(text, 600) + "\r\n";
            lock (FileLock)
            {
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    try
                    {
                        try
                        {
                            FileInfo fi = new FileInfo(_file);
                            if (fi.Exists && fi.Length > MaxBytes)
                            {
                                string old = _file + ".1";
                                if (File.Exists(old)) File.Delete(old);
                                File.Move(_file, old);
                            }
                        }
                        catch (Exception) { }
                        using (FileStream fs = new FileStream(_file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                        {
                            byte[] b = Encoding.UTF8.GetBytes(line);
                            fs.Write(b, 0, b.Length);
                        }
                        return;
                    }
                    catch (IOException) { Thread.Sleep(5); }
                    catch (Exception) { return; }
                }
            }
        }

        /// <summary>For things a stranger can cause as often as he likes (garbage packets): at most 20 lines per minute.</summary>
        public void Noise(string text)
        {
            long now = NetUtil.Ms;
            lock (FileLock)
            {
                if (now - _noiseWindow > 60000) { _noiseWindow = now; _noiseCount = 0; }
                _noiseCount++;
                if (_noiseCount > 20) return;
            }
            Write(text);
        }

        public static string Clean(string s, int max)
        {
            if (s == null) return "";
            StringBuilder sb = new StringBuilder(Math.Min(s.Length, max) + 8);
            for (int i = 0; i < s.Length && sb.Length < max; i++)
            {
                char c = s[i];
                sb.Append(c < ' ' ? ' ' : c);
            }
            if (s.Length > max) sb.Append("…");
            return sb.ToString();
        }
    }

    // ------------------------------------------------------------------------------------------ misc
    internal static class NetUtil
    {
        static readonly Stopwatch Watch = Stopwatch.StartNew();
        static int _threadNo;

        /// <summary>Milliseconds on a clock that never jumps.</summary>
        public static long Ms { get { return Watch.ElapsedMilliseconds + 100000; } }

        public static string Sha1Hex(byte[] data)
        {
            using (SHA1 sha = SHA1.Create())
            {
                byte[] h = sha.ComputeHash(data ?? new byte[0]);
                StringBuilder sb = new StringBuilder(40);
                for (int i = 0; i < h.Length; i++) sb.Append(h[i].ToString("x2"));
                return sb.ToString();
            }
        }

        public static string NewId(int hexChars)
        {
            byte[] b = new byte[(hexChars + 1) / 2];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create()) rng.GetBytes(b);
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < b.Length; i++) sb.Append(b[i].ToString("x2"));
            return sb.ToString(0, hexChars);
        }

        /// <summary>Member and room ids: 1..64 characters of letters, digits, '-' and '_'.</summary>
        public static bool ValidId(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > 64) return false;
            for (int i = 0; i < id.Length; i++)
            {
                char c = id[i];
                bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '-' || c == '_';
                if (!ok) return false;
            }
            return true;
        }

        /// <summary>One line of text: no control characters, trimmed, at most max characters.</summary>
        public static string OneLine(string s, int max, string fallback)
        {
            if (s == null) return fallback;
            StringBuilder sb = new StringBuilder(Math.Min(s.Length, max));
            bool space = false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c < ' ' || c == '\u007f' || c == '\u2028' || c == '\u2029' || c == '\u202e' || c == '\u202d') c = ' ';
                if (c == ' ')
                {
                    if (sb.Length == 0 || space) continue;
                    space = true;
                }
                else space = false;
                if (sb.Length >= max) break;
                sb.Append(c);
            }
            string r = sb.ToString().Trim();
            if (r.Length > 0 && char.IsHighSurrogate(r[r.Length - 1])) r = r.Substring(0, r.Length - 1);
            return r.Length == 0 ? fallback : r;
        }

        public static bool ParseIp(string text, out IPAddress ip)
        {
            ip = null;
            if (string.IsNullOrEmpty(text) || text.Length > 15) return false;
            string[] parts = text.Split('.');
            if (parts.Length != 4) return false;
            byte[] b = new byte[4];
            for (int i = 0; i < 4; i++)
            {
                int v;
                if (parts[i].Length == 0 || parts[i].Length > 3 || !int.TryParse(parts[i], out v) || v < 0 || v > 255) return false;
                for (int k = 0; k < parts[i].Length; k++) if (parts[i][k] < '0' || parts[i][k] > '9') return false;
                b[i] = (byte)v;
            }
            ip = new IPAddress(b);
            return true;
        }

        /// <summary>"1.2.3.4" or "1.2.3.4:47800", with blanks around it.</summary>
        public static bool ParseEndpoint(string text, int defaultPort, out string ip, out int port)
        {
            ip = null; port = defaultPort;
            if (text == null) return false;
            string t = text.Trim();
            int colon = t.IndexOf(':');
            if (colon >= 0)
            {
                int p;
                if (!int.TryParse(t.Substring(colon + 1).Trim(), out p) || p < 1 || p > 65535) return false;
                port = p;
                t = t.Substring(0, colon).Trim();
            }
            IPAddress a;
            if (!ParseIp(t, out a)) return false;
            ip = a.ToString();
            return port >= 1 && port <= 65535;
        }

        public static Thread StartThread(string name, ThreadStart body)
        {
            Thread t = new Thread(body);
            t.IsBackground = true;
            t.Name = "net-" + name + "-" + Interlocked.Increment(ref _threadNo);
            t.Start();
            return t;
        }

        public static void CloseQuietly(System.Net.Sockets.Socket s)
        {
            if (s == null) return;
            try { s.Close(); } catch (Exception) { }
        }
    }

    // ------------------------------------------------------------------------------------------ events
    /// <summary>Raises the events of one service on one thread, in the order they were posted, outside of all locks.</summary>
    internal sealed class NetEvents
    {
        readonly Queue<Action> _queue = new Queue<Action>();
        readonly NetLog _log;
        readonly Thread _thread;
        bool _stop;

        public NetEvents(NetLog log)
        {
            _log = log;
            _thread = NetUtil.StartThread("events", Run);
        }

        public void Post(Action a)
        {
            lock (_queue)
            {
                if (_stop) return;
                _queue.Enqueue(a);
                Monitor.Pulse(_queue);
            }
        }

        public void Stop()
        {
            lock (_queue)
            {
                _stop = true;
                _queue.Clear();
                Monitor.PulseAll(_queue);
            }
        }

        public bool IsEventThread { get { return Thread.CurrentThread == _thread; } }

        void Run()
        {
            while (true)
            {
                Action a;
                lock (_queue)
                {
                    while (_queue.Count == 0 && !_stop) Monitor.Wait(_queue);
                    if (_stop) return;
                    a = _queue.Dequeue();
                }
                try { a(); }
                catch (Exception e) { _log.Write("LỖI trong phần xử lý sự kiện của chương trình: " + e.GetType().Name + ": " + e.Message); }
            }
        }
    }

    // ------------------------------------------------------------------------------------------ JSON
    internal static class NetJson
    {
        static JavaScriptSerializer New()
        {
            JavaScriptSerializer s = new JavaScriptSerializer();
            s.MaxJsonLength = 64 * 1024 * 1024;
            s.RecursionLimit = 40;
            return s;
        }

        public static string Text(object o) { return New().Serialize(o); }

        public static byte[] Bytes(object o) { return Encoding.UTF8.GetBytes(New().Serialize(o)); }

        /// <summary>Never returns null; data that does not fit raises NetProtocolException. The result is cleaned (NetClone.Fix).</summary>
        public static T Parse<T>(byte[] utf8, int offset, int count) where T : class
        {
            T r;
            try { r = New().Deserialize<T>(Encoding.UTF8.GetString(utf8, offset, count)); }
            catch (Exception e) { throw new NetProtocolException("không đọc được nội dung (" + e.GetType().Name + ")"); }
            if (r == null) throw new NetProtocolException("nội dung rỗng");
            NetClone.Fix(r);
            return r;
        }

        public static T Parse<T>(byte[] utf8) where T : class { return Parse<T>(utf8, 0, utf8.Length); }
    }

    // ------------------------------------------------------------------------------------------ copy and clean
    /// <summary>
    /// Deep copy and clean-up by reflection over public fields, so that new fields in Contracts.cs are carried without a change here.
    /// Clean-up: lists are never null and have a sane length, no null entries, strings have a sane length, DateTime is UTC in whole
    /// milliseconds (that is what the JSON carries), enum values are defined ones.
    /// </summary>
    internal static class NetClone
    {
        const int MaxDepth = 24;
        const int DefaultString = 4096;
        const int DefaultList = 256;
        static readonly Dictionary<Type, FieldInfo[]> FieldCache = new Dictionary<Type, FieldInfo[]>();
        static readonly Dictionary<Type, HashSet<string>> NonNullCache = new Dictionary<Type, HashSet<string>>();

        static FieldInfo[] Fields(Type t)
        {
            lock (FieldCache)
            {
                FieldInfo[] f;
                if (!FieldCache.TryGetValue(t, out f))
                {
                    f = t.GetFields(BindingFlags.Public | BindingFlags.Instance);
                    FieldCache[t] = f;
                }
                return f;
            }
        }

        /// <summary>Fields that a freshly constructed object has non-null: they must never be null.</summary>
        static HashSet<string> NonNull(Type t)
        {
            lock (NonNullCache)
            {
                HashSet<string> set;
                if (NonNullCache.TryGetValue(t, out set)) return set;
                set = new HashSet<string>();
                try
                {
                    object fresh = Activator.CreateInstance(t);
                    foreach (FieldInfo f in Fields(t))
                        if (!f.FieldType.IsValueType && f.FieldType != typeof(string) && f.GetValue(fresh) != null) set.Add(f.Name);
                }
                catch (Exception) { }
                NonNullCache[t] = set;
                return set;
            }
        }

        public static DateTime Utc(DateTime d)
        {
            if (d.Kind == DateTimeKind.Local) d = d.ToUniversalTime();
            long ticks = d.Ticks - (d.Ticks % TimeSpan.TicksPerMillisecond);
            return new DateTime(ticks, DateTimeKind.Utc);
        }

        public static T Deep<T>(T o) { return (T)Copy(o, 0); }

        static object Copy(object o, int depth)
        {
            if (o == null) return null;
            Type t = o.GetType();
            if (t == typeof(string)) return o;
            if (t == typeof(DateTime)) return Utc((DateTime)o);
            if (t.IsPrimitive || t.IsEnum || t.IsValueType) return o;
            if (depth > MaxDepth) return null;
            if (t.IsArray)
            {
                Array a = (Array)o;
                Type et = t.GetElementType();
                Array r = Array.CreateInstance(et, a.Length);
                if (et.IsPrimitive) Array.Copy(a, r, a.Length);
                else for (int i = 0; i < a.Length; i++) r.SetValue(Copy(a.GetValue(i), depth + 1), i);
                return r;
            }
            IList list = o as IList;
            if (list != null && t.IsGenericType)
            {
                IList r = (IList)Activator.CreateInstance(t);
                for (int i = 0; i < list.Count; i++) r.Add(Copy(list[i], depth + 1));
                return r;
            }
            if (t.IsClass && t.GetConstructor(Type.EmptyTypes) != null)
            {
                object r = Activator.CreateInstance(t);
                foreach (FieldInfo f in Fields(t)) f.SetValue(r, Copy(f.GetValue(o), depth + 1));
                return r;
            }
            return o;
        }

        static int StringLimit(string field)
        {
            switch (field)
            {
                case "Nickname": case "HostName": return 32;
                case "RoomName": case "Name": return 40;
                case "Text": case "text": return 500;
                case "Body": case "body": return 300 * 1024;
                default: return DefaultString;
            }
        }

        static int ListLimit(string field)
        {
            switch (field)
            {
                case "Members": return 16;
                case "Chat": case "chatAdd": return 100;
                case "Order": case "order": case "DataGroups": case "Players": return 16;
                case "Saves": case "s": case "saves": return 64;
                default: return DefaultList;
            }
        }

        static string Cut(string s, int max)
        {
            if (s == null || s.Length <= max) return s;
            if (max > 0 && char.IsHighSurrogate(s[max - 1])) max--;
            return s.Substring(0, max);
        }

        /// <summary>Cleans an object tree in place. Never throws on strange data.</summary>
        public static void Fix(object o) { FixObject(o, 0); }

        static void FixObject(object o, int depth)
        {
            if (o == null || depth > MaxDepth) return;
            Type t = o.GetType();
            if (!t.IsClass || t == typeof(string) || t.IsArray) return;
            HashSet<string> nonNull = NonNull(t);
            foreach (FieldInfo f in Fields(t))
            {
                Type ft = f.FieldType;
                object v = f.GetValue(o);
                if (ft == typeof(string))
                {
                    string s = (string)v;
                    if (s != null && s.Length > StringLimit(f.Name)) f.SetValue(o, Cut(s, StringLimit(f.Name)));
                }
                else if (ft == typeof(DateTime))
                {
                    f.SetValue(o, Utc((DateTime)v));
                }
                else if (ft.IsEnum)
                {
                    if (!Enum.IsDefined(ft, v)) f.SetValue(o, Activator.CreateInstance(ft));
                }
                else if (ft.IsValueType)
                {
                }
                else if (ft.IsArray)
                {
                    Array a = v as Array;
                    if (a != null && a.Length > DefaultList)
                    {
                        Array cut = Array.CreateInstance(ft.GetElementType(), DefaultList);
                        Array.Copy(a, cut, DefaultList);
                        f.SetValue(o, cut);
                    }
                }
                else if (typeof(IList).IsAssignableFrom(ft) && ft.IsGenericType)
                {
                    IList list = v as IList;
                    if (list == null)
                    {
                        list = (IList)Activator.CreateInstance(ft);
                        f.SetValue(o, list);
                        continue;
                    }
                    Type et = ft.GetGenericArguments()[0];
                    int limit = ListLimit(f.Name);
                    while (list.Count > limit) list.RemoveAt(list.Count - 1);
                    for (int i = list.Count - 1; i >= 0; i--)
                    {
                        object e = list[i];
                        if (e == null) { list.RemoveAt(i); continue; }
                        if (et == typeof(string)) { string s = (string)e; if (s.Length > DefaultString) list[i] = Cut(s, DefaultString); }
                        else if (et.IsClass) FixObject(e, depth + 1);
                    }
                }
                else if (ft.IsClass)
                {
                    if (v == null)
                    {
                        if (nonNull.Contains(f.Name))
                        {
                            try { v = Activator.CreateInstance(ft); f.SetValue(o, v); } catch (Exception) { }
                        }
                    }
                    if (v != null) FixObject(v, depth + 1);
                }
            }
        }

        /// <summary>Copies every public field except the named ones from one object to another of the same type (references, not deep).</summary>
        public static void CopyFields(object from, object to, params string[] except)
        {
            foreach (FieldInfo f in Fields(from.GetType()))
            {
                bool skip = false;
                for (int i = 0; i < except.Length; i++) if (except[i] == f.Name) { skip = true; break; }
                if (!skip) f.SetValue(to, f.GetValue(from));
            }
        }
    }
}
