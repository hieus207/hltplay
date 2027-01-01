// Ip6.cs : IPv6 of the network card of this home: is it switched on in Windows, did the router hand out an address, and switching it (administrator or SYSTEM only).
// With IPv6 on both sides no router renumbers anything, so two PCs that cannot reach each other over IPv4 may still get a direct way. Nothing in the router is touched.
using System;
using System.Collections.Generic;
using System.IO;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.Win32;

namespace HLTPlay
{
    internal static class Ip6
    {
        const string Query = "SELECT * FROM MSFT_NetAdapterBindingSettingData WHERE ComponentID = 'ms_tcpip6'";
        public const string OrderOn = "ip6 1 1", OrderOff = "ip6 1 0", Done = "ip6 ok";

        /// <summary>The path service's side (SYSTEM). The order names no card: it is always the card that leads to the router, found here. "Off" only takes back
        /// what an "on" of ours has switched on, which is written down in the folder of the service (only administrators can write there). null = not such an order.</summary>
        public static string Order(string line, string dir, Action<string> log)
        {
            if (line != OrderOn && line != OrderOff) return null;
            string file = Path.Combine(dir, "ip6-ours.txt");
            try
            {
                if (line == OrderOn)
                {
                    Ip6State st = Look(); if (st.Card == null) return "ip6 no-card"; if (st.Policy) return "ip6 policy"; if (st.Bound) return Done;
                    File.WriteAllText(file, st.CardId);                        // first: a switch of ours is never forgotten
                    string why = Set(st.CardId, true); log("ip6 on, card " + st.Card + " -> " + (why ?? "ok"));
                    if (why != null) { File.Delete(file); return "ip6 failed"; }
                    return Done;
                }
                if (!File.Exists(file)) return Done;                           // it was on before us, or somebody else switched it: it stays as it is
                string id = File.ReadAllText(file).Trim(), no = Set(id, false); log("ip6 off -> " + (no ?? "ok"));
                if (no == null || no == "card not found") { File.Delete(file); return Done; }
                return "ip6 failed";
            }
            catch (IOException e) { log("ip6: " + e.Message); return "ip6 error"; }
            catch (UnauthorizedAccessException e) { log("ip6: " + e.Message); return "ip6 error"; }
        }

        public static Ip6State Look()
        {
            var st = new Ip6State();
            try
            {
                IPAddress own, gate; NetworkInterface n = RouterProbe.Card(out own, out gate); if (n == null) return st;
                st.Card = n.Name; st.CardId = n.Id; st.Gate = gate == null ? null : gate.ToString(); st.Bound = n.Supports(NetworkInterfaceComponent.IPv6); st.Policy = PolicyOff();
                if (!st.Bound) return st;
                IPInterfaceProperties p = n.GetIPProperties();
                foreach (UnicastIPAddressInformation x in p.UnicastAddresses)
                {
                    if (x.Address.AddressFamily != AddressFamily.InterNetworkV6) continue;
                    if (x.Address.IsIPv6LinkLocal) st.Local = true; else if (IsGlobal(x.Address)) st.Global = true;
                }
                foreach (GatewayIPAddressInformation x in p.GatewayAddresses) if (x.Address.AddressFamily == AddressFamily.InterNetworkV6) st.Gateway = true;
            }
            catch (NetworkInformationException) { }
            return st;
        }

        /// <summary>An address of the Internet (2000::/3), not one of the tunnels Windows makes by itself (Teredo 2001:0::/32, 6to4 2002::/16).</summary>
        internal static bool IsGlobal(IPAddress a)
        {
            if (a == null || a.AddressFamily != AddressFamily.InterNetworkV6) return false;
            byte[] b = a.GetAddressBytes(); if ((b[0] & 0xE0) != 0x20) return false;
            if (b[0] == 0x20 && b[1] == 0x02) return false;
            return !(b[0] == 0x20 && b[1] == 0x01 && b[2] == 0 && b[3] == 0);
        }

        /// <summary>DisabledComponents: bit 4 = off on every card that is no tunnel, 0xFF = off everywhere.</summary>
        static bool PolicyOff()
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\Tcpip6\Parameters"))
                {
                    object v = k == null ? null : k.GetValue("DisabledComponents"); if (v == null) return false;
                    int i = Convert.ToInt32(v); return (i & 0x10) != 0 || (i & 0xFF) == 0xFF;
                }
            }
            catch (Exception) { return false; }
        }

        /// <summary>Sets the tick of this card, exactly what a person does in the properties of the card. Needs administrator rights. null = it is as wanted now, else the reason.</summary>
        public static string Set(string cardId, bool on)
        {
            if (string.IsNullOrEmpty(cardId) || cardId.Length != 38 || cardId[0] != '{') return "bad card id";
            try
            {
                using (var s = new ManagementObjectSearcher(new ManagementScope(@"\\.\root\StandardCimv2"), new ObjectQuery(Query)))
                using (ManagementObjectCollection all = s.Get())
                    foreach (ManagementObject o in all)
                        using (o)
                        {
                            string id = Convert.ToString(o["InstanceID"]);
                            if (!id.StartsWith(cardId + "::", StringComparison.OrdinalIgnoreCase)) continue;
                            if (Convert.ToBoolean(o["Enabled"]) == on) return null;
                            using (ManagementBaseObject r = o.InvokeMethod(on ? "Enable" : "Disable", null, null))
                            {
                                uint rc = r == null ? 0 : Convert.ToUInt32(r["ReturnValue"]);
                                return rc == 0 ? null : "Windows answered " + rc;
                            }
                        }
                return "card not found";
            }
            catch (ManagementException e) { return e.ErrorCode + ": " + e.Message; }
            catch (UnauthorizedAccessException) { return "no administrator rights"; }
            catch (System.Runtime.InteropServices.COMException e) { return "0x" + e.ErrorCode.ToString("x8"); }
        }
    }

#if !RELEASE
    /// <summary>"--ip6-try &lt;file&gt;", started as administrator on a PC whose card has IPv6 off: switches it on, measures, and switches it off again. Writes what it saw to the file.
    /// No address is written, only how many and of which kind.</summary>
    internal static class Ip6Try
    {
        static StreamWriter _w; static readonly DateTime T0 = DateTime.UtcNow;
        static void Say(string s) { string l = ((DateTime.UtcNow - T0).TotalSeconds).ToString("0.0").PadLeft(6) + " s  " + s; lock (_w) { _w.WriteLine(l); _w.Flush(); } }

        public static int Run(string file, int seconds)
        {
            using (_w = new StreamWriter(file, false, new System.Text.UTF8Encoding(false)))
            {
                Ip6State st = Ip6.Look(); Say("before: " + st);
                if (st.Card == null) { Say("STOP: no home card"); return 3; }
                if (st.Bound) { Say("STOP: IPv6 is on already, nothing is changed"); return 4; }
                foreach (System.Diagnostics.Process p in System.Diagnostics.Process.GetProcesses())
                    if (p.ProcessName.StartsWith("empires", StringComparison.OrdinalIgnoreCase)) { Say("STOP: a game is running"); return 5; }
                IPAddress own, gate; RouterProbe.Card(out own, out gate);
                var gaps = new List<int>(); bool stop = false; int sent = 0, lost = 0, run = 0, longest = 0;
                var pinger = new System.Threading.Thread(delegate()
                {
                    using (var ping = new Ping())
                        while (!stop)
                        {
                            bool ok; try { ok = ping.Send(gate, 400).Status == IPStatus.Success; } catch (Exception) { ok = false; }
                            sent++; if (ok) { if (run > 0) gaps.Add(run); run = 0; } else { lost++; run++; if (run > longest) longest = run; }
                            System.Threading.Thread.Sleep(200);
                        }
                }) { IsBackground = true };
                pinger.Start(); System.Threading.Thread.Sleep(3000); Say("IPv4 to the router before: " + sent + " asked, " + lost + " lost");
                bool on = false;
                try
                {
                    int t = Environment.TickCount; string why = Ip6.Set(st.CardId, true); Say("switch on: " + (why ?? "ok") + ", took " + unchecked(Environment.TickCount - t) + " ms");
                    if (why != null) return 6;
                    on = true; bool bound = false, local = false, global = false, gw = false;
                    for (int i = 0; i < 180 && !(global && gw); i++)
                    {
                        Ip6State now = Ip6.Look();
                        if (now.Bound && !bound) { bound = true; Say("Windows shows the tick"); }
                        if (now.Local && !local) { local = true; Say("local address (fe80) is there"); }
                        if (now.Global && !global) { global = true; Say("ADDRESS OF THE INTERNET is there: the router hands out IPv6"); }
                        if (now.Gateway && !gw) { gw = true; Say("a router for IPv6 is known"); }
                        System.Threading.Thread.Sleep(250);
                    }
                    if (!global) Say("NO address of the Internet after 45 s: this router (or the provider) hands out no IPv6");
                    else
                    {
                        foreach (string host in new[] { "2001:4860:4860::8888", "2606:4700:4700::1111" })
                        {
                            int ok = 0, ms = 0;
                            using (var ping = new Ping())
                                for (int i = 0; i < 3; i++)
                                    try { PingReply r = ping.Send(IPAddress.Parse(host), 1500); if (r.Status == IPStatus.Success) { ok++; ms = (int)r.RoundtripTime; } } catch (Exception) { }
                            Say("IPv6 out to a public server " + (host.StartsWith("2001") ? "A" : "B") + ": " + ok + " of 3 answered" + (ok > 0 ? ", " + ms + " ms" : ""));
                        }
                        Zt(seconds);
                    }
                }
                catch (Exception e) { Say("ERROR " + e.GetType().Name + ": " + e.Message); }
                finally
                {
                    if (on)
                    {
                        int t = Environment.TickCount; string why = Ip6.Set(st.CardId, false); Say("switch off again: " + (why ?? "ok") + ", took " + unchecked(Environment.TickCount - t) + " ms");
                        System.Threading.Thread.Sleep(4000); Say("after: " + Ip6.Look());
                    }
                    stop = true; pinger.Join(2000);
                    Say("IPv4 to the router during all of it: " + sent + " asked, " + lost + " lost, longest row of lost ones " + longest + " (one = about 0.2 to 0.6 s)");
                }
                return 0;
            }
        }

        /// <summary>Does the ZeroTier service of this PC see itself with an IPv6 address from outside, and over which kind of address does it reach the others?</summary>
        static void Zt(int seconds)
        {
            string home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"ZeroTier\One"), key, port;
            try { key = File.ReadAllText(Path.Combine(home, "authtoken.secret")).Trim(); port = File.ReadAllText(Path.Combine(home, "zerotier-one.port")).Trim(); }
            catch (Exception e) { Say("ZeroTier: cannot read its key (" + e.GetType().Name + ")"); return; }
            var js = new System.Web.Script.Serialization.JavaScriptSerializer(); int end = Environment.TickCount + seconds * 1000; bool seen = false; string last = null;
            while (unchecked(end - Environment.TickCount) > 0)
            {
                try
                {
                    var st = js.DeserializeObject(Get(port, key, "/status")) as IDictionary<string, object>; int v4 = 0, v6 = 0, l6 = 0;
                    var set = ((IDictionary<string, object>)st["config"])["settings"] as IDictionary<string, object>;
                    foreach (object o in (System.Collections.IEnumerable)set["surfaceAddresses"]) { string a = Convert.ToString(o); if (a.IndexOf(':') >= 0) v6++; else v4++; }
                    foreach (object o in (System.Collections.IEnumerable)set["listeningOn"]) { string a = Convert.ToString(o); if (a.IndexOf(':') >= 0 && !a.StartsWith("fe80", StringComparison.OrdinalIgnoreCase)) l6++; }
                    int leaf = 0, direct4 = 0, direct6 = 0, relayed = 0, also6 = 0, root = 0, root6 = 0;
                    foreach (object o in (System.Collections.IEnumerable)js.DeserializeObject(Get(port, key, "/peer")))
                    {
                        var d = o as IDictionary<string, object>; if (d == null) continue;
                        bool isLeaf = Convert.ToString(d["role"]) == "LEAF"; string pref = null; bool any6 = false;
                        foreach (object x in (System.Collections.IEnumerable)d["paths"])
                        {
                            var q = x as IDictionary<string, object>; if (q == null) continue; string ad = Convert.ToString(q["address"]);
                            if (ad.IndexOf(':') >= 0) any6 = true;
                            if (q.ContainsKey("preferred") && q["preferred"] is bool && (bool)q["preferred"]) pref = ad;
                        }
                        if (!isLeaf) { root++; if (any6) root6++; continue; }
                        leaf++; if (any6) also6++;
                        if (pref == null) relayed++; else if (pref.IndexOf(':') >= 0) direct6++; else direct4++;
                    }
                    string line = "ZeroTier: seen from outside with " + v4 + " IPv4 and " + v6 + " IPv6 addresses, listens on " + l6 + " IPv6 addresses of the Internet; friends online " + leaf + ": direct over IPv4 " + direct4 + ", direct over IPv6 " + direct6 + ", over a server " + relayed + ", with any IPv6 way " + also6 + "; servers of ZeroTier " + root + ", reached over IPv6 " + root6;
                    if (line != last) { Say(line); last = line; }
                    if ((v6 > 0 || root6 > 0) && !seen) { seen = true; Say("ZEROTIER USES IPv6 NOW"); end = Math.Min(end, Environment.TickCount + 90000); }
                }
                catch (Exception e) { string line = "ZeroTier: " + e.GetType().Name + " " + e.Message; if (line != last) { Say(line); last = line; } }
                System.Threading.Thread.Sleep(2000);
            }
            if (!seen) Say("ZeroTier did not show an IPv6 address of its own within " + seconds + " s");
        }

        static string Get(string port, string key, string path)
        {
            var rq = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + port + path); rq.Headers["X-ZT1-Auth"] = key; rq.Timeout = 4000; rq.Proxy = null;
            using (var rs = rq.GetResponse()) using (var r = new StreamReader(rs.GetResponseStream())) return r.ReadToEnd();
        }
    }
#endif
}
