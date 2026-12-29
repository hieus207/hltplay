// The local control interface of the ZeroTier service: http://127.0.0.1:<port>, header X-ZT1-Auth.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;

namespace DeCheLan
{
    internal enum ZtFault { None, NoAnswer, Refused, Bad }          // Refused = the key is wrong

    internal sealed class ZtException : Exception
    {
        public readonly ZtFault Fault;
        public ZtException(ZtFault fault, string message) : base(message) { Fault = fault; }
    }

    internal sealed class ZtNetwork { public string Id, Status, Name; public bool Managed; public List<string> Ip4 = new List<string>(); }
    internal sealed class ZtPeer { public string Address, Role; public int Latency; public bool Direct; }
    internal sealed class ZtStatus { public string Address, Version; public bool Online, TcpRelay, HardNat, Ip6; }        // HardNat = the router gives a new port to every partner, as far as the known addresses show it; Ip6 = seen from outside over IPv6

    internal sealed class ZtApi
    {
        readonly string _base, _key;
        const int MaxAnswer = 4 << 20;
        // The service creates or removes the network adapter inside the call, the first time together with the driver, and holds a lock meanwhile.
        public const int StatusMs = 3000, ListMs = 15000, JoinMs = 90000, LeaveMs = 20000;

        public ZtApi(int port, string key) { _base = "http://127.0.0.1:" + port; _key = key; }

        object Call(string method, string path, string body, int timeoutMs)
        {
            var rq = (HttpWebRequest)WebRequest.Create(_base + path);
            rq.Method = method; rq.Proxy = null; rq.Timeout = timeoutMs; rq.ReadWriteTimeout = timeoutMs;
            rq.KeepAlive = false; rq.AllowAutoRedirect = false; rq.ServicePoint.Expect100Continue = false;
            rq.Headers["X-ZT1-Auth"] = _key;
            try
            {
                if (body != null)
                {
                    byte[] b = Encoding.UTF8.GetBytes(body);
                    rq.ContentType = "application/json"; rq.ContentLength = b.Length;
                    using (var s = rq.GetRequestStream()) s.Write(b, 0, b.Length);
                }
                using (var rs = (HttpWebResponse)rq.GetResponse())
                using (var s = rs.GetResponseStream())
                {
                    var ms = new MemoryStream(); var buf = new byte[16384]; int n;
                    while ((n = s.Read(buf, 0, buf.Length)) > 0) { ms.Write(buf, 0, n); if (ms.Length > MaxAnswer) throw new ZtException(ZtFault.Bad, "answer too long"); }
                    string text = Encoding.UTF8.GetString(ms.ToArray());
                    if (text.Trim().Length == 0) return null;
                    return new JavaScriptSerializer { MaxJsonLength = MaxAnswer }.DeserializeObject(text);
                }
            }
            catch (WebException e)
            {
                var rs = e.Response as HttpWebResponse;
                if (rs == null) throw new ZtException(ZtFault.NoAnswer, e.Status + ": " + e.Message);
                int code = (int)rs.StatusCode; rs.Close();
                if (code == 404) return null;
                throw new ZtException(code == 401 || code == 403 ? ZtFault.Refused : ZtFault.Bad, method + " " + path + " -> " + code);
            }
            catch (IOException e) { throw new ZtException(ZtFault.NoAnswer, e.Message); }
            catch (ArgumentException e) { throw new ZtException(ZtFault.Bad, e.Message); }              // broken JSON
            catch (InvalidOperationException e) { throw new ZtException(ZtFault.Bad, e.Message); }
        }

        static string Str(IDictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : null; }
        static bool Bool(IDictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v is bool && (bool)v; }
        static IEnumerable Items(IDictionary<string, object> d, string k) { object v; d.TryGetValue(k, out v); return v is string ? new object[0] : (v as IEnumerable) ?? new object[0]; }

        public ZtStatus Status()
        {
            var d = Call("GET", "/status", null, StatusMs) as IDictionary<string, object>;
            if (d == null || Str(d, "address") == null) throw new ZtException(ZtFault.Bad, "no status");
            var st = new ZtStatus { Address = Str(d, "address"), Version = Str(d, "version"), Online = Bool(d, "online"), TcpRelay = Bool(d, "tcpFallbackActive") };
            object c, s; IDictionary<string, object> set = d.TryGetValue("config", out c) && c is IDictionary<string, object> && ((IDictionary<string, object>)c).TryGetValue("settings", out s) ? s as IDictionary<string, object> : null;
            if (set != null) Surface(st, Items(set, "surfaceAddresses"), Items(set, "listeningOn"));
            return st;
        }

        /// <summary>The service sends from up to three ports. A usual router shows each of them to everybody under one port; more ports of one address than that = a new one for every partner.</summary>
        internal static void Surface(ZtStatus st, IEnumerable seen, IEnumerable own)
        {
            var mine = new HashSet<string>(); var outside = new Dictionary<string, HashSet<string>>();
            foreach (object o in own) { string a = o as string; int i = a == null ? -1 : a.LastIndexOf('/'); if (i > 0 && a.IndexOf(':') < 0) mine.Add(a.Substring(i + 1)); }
            foreach (object o in seen)
            {
                string a = o as string; int i = a == null ? -1 : a.LastIndexOf('/'); if (i <= 0) continue;
                if (a.IndexOf(':') >= 0) { if (a[0] == '2' || a[0] == '3') st.Ip6 = true; continue; }
                HashSet<string> p; if (!outside.TryGetValue(a.Substring(0, i), out p)) outside[a.Substring(0, i)] = p = new HashSet<string>();
                p.Add(a.Substring(i + 1));
            }
            foreach (HashSet<string> p in outside.Values) if (p.Count > Math.Max(3, mine.Count)) st.HardNat = true;
        }

        static ZtNetwork Net(IDictionary<string, object> d)
        {
            if (d == null || Str(d, "id") == null) return null;
            var n = new ZtNetwork { Id = Str(d, "id").ToLowerInvariant(), Status = Str(d, "status") ?? "", Name = Str(d, "name"), Managed = !d.ContainsKey("allowManaged") || Bool(d, "allowManaged") };
            foreach (object a in Items(d, "assignedAddresses"))
            {
                string s = a as string; if (s == null) continue;
                int slash = s.IndexOf('/'); if (slash > 0) s = s.Substring(0, slash);
                if (s.IndexOf(':') < 0) n.Ip4.Add(s);
            }
            return n;
        }

        public List<ZtNetwork> Networks()
        {
            var r = new List<ZtNetwork>();
            var a = Call("GET", "/network", null, ListMs) as IEnumerable;
            if (a != null) foreach (object o in a) { var n = Net(o as IDictionary<string, object>); if (n != null) r.Add(n); }
            return r;
        }

        /// <summary>managed = ZeroTier sets the address itself and runs PowerShell for its firewall rules; else GroupCard does it.</summary>
        public void Join(string id, bool managed) { Call("POST", "/network/" + id, "{\"allowManaged\":" + (managed ? "true" : "false") + ",\"allowGlobal\":false,\"allowDefault\":false,\"allowDNS\":false}", JoinMs); }
        public void Leave(string id) { Call("DELETE", "/network/" + id, null, LeaveMs); }

        public List<ZtPeer> Peers()
        {
            var r = new List<ZtPeer>();
            var a = Call("GET", "/peer", null, ListMs) as IEnumerable;
            if (a == null) return r;
            foreach (object o in a)
            {
                var d = o as IDictionary<string, object>; if (d == null) continue;
                int lat; if (!int.TryParse(Str(d, "latency"), out lat)) lat = -1;
                var p = new ZtPeer { Address = Str(d, "address"), Role = Str(d, "role"), Latency = lat };
                foreach (object x in Items(d, "paths")) { var q = x as IDictionary<string, object>; if (q != null && Bool(q, "preferred")) p.Direct = true; }
                if (Bool(d, "tunneled")) p.Direct = false;
                r.Add(p);
            }
            return r;
        }
    }
}
