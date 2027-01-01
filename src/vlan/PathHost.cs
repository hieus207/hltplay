// PathHost.cs : the path service, runs as SYSTEM and is therefore kept small. It takes two kinds of order over a local pipe. The whole wanted state:
//     want 1 f=<0|1> <ip>=<ip> <ip>=<ip> ...      destination = next hop, all of them addresses of the group network (29.x.x.x), at most 8
//     quiet 1 <network id>  /  addr 1 <network id>      before joining, and to give the group's card its address (GroupCard.cs)
//     ip6 1 <0|1>      the tick "IPv6" of the card that leads to the router (Ip6.cs); this one stays when the client goes
// and changes only the group's network adapter: single-address ways, and whether the adapter passes traffic on. Nothing is stored for good:
// when the client is silent for 15 s or its pipe closes, everything is put back and the service ends.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Threading;

namespace HLTPlay
{
    internal sealed class PathHost : ServiceBase
    {
        public const string Nothing = "want 1 f=0"; const int SilentMs = 15000, IdleMs = 30000, MaxLine = 400;

        public static int Run() { ServiceBase.Run(new PathHost { ServiceName = PathSetup.Service, AutoLog = false }); return 0; }

        public static string Write(Dictionary<string, string> routes, bool forward)
        {
            List<string> l = new List<string>(); foreach (KeyValuePair<string, string> r in routes) l.Add(r.Key + "=" + r.Value);
            l.Sort(StringComparer.Ordinal); return "want 1 f=" + (forward ? 1 : 0) + (l.Count == 0 ? "" : " " + string.Join(" ", l.ToArray()));
        }

        /// <summary>null = not an order we take.</summary>
        public static Dictionary<string, string> Read(string line, out bool forward)
        {
            forward = false; if (line == null || line.Length > MaxLine) return null;
            string[] p = line.Split(' '); if (p.Length < 3 || p.Length > 11 || p[0] != "want" || p[1] != "1" || (p[2] != "f=0" && p[2] != "f=1")) return null;
            Dictionary<string, string> r = new Dictionary<string, string>();
            for (int i = 3; i < p.Length; i++)
            {
                string[] f = p[i].Split('=');
                if (f.Length != 2 || !PathSetup.InGroup(f[0]) || !PathSetup.InGroup(f[1]) || f[0] == f[1] || r.ContainsKey(f[0])) return null;
                r[f[0]] = f[1];
            }
            foreach (string hop in r.Values) if (r.ContainsKey(hop)) return null;         // the one in the middle is always reached straight
            forward = p[2] == "f=1"; return r;
        }

        Thread _t; volatile bool _end; readonly ManualResetEvent _stop = new ManualResetEvent(false);
        protected override void OnStart(string[] args) { _t = new Thread(Work) { IsBackground = true }; _t.Start(); }
        protected override void OnStop() { _end = true; _stop.Set(); if (_t != null && _t != Thread.CurrentThread) _t.Join(8000); }

        void Work()
        {
            var ways = new PathWays();
            try
            {
                ways.CleanOld();
                PipeSecurity sec = new PipeSecurity();
                sec.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
                sec.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
                sec.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.InteractiveSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
                while (!_end)
                    using (var p = new NamedPipeServerStream(PathSetup.Pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 512, 512, sec))
                    {
                        IAsyncResult w = p.BeginWaitForConnection(null, null);
                        if (WaitHandle.WaitAny(new WaitHandle[] { w.AsyncWaitHandle, _stop }, IdleMs) != 0) break;      // nobody needs it
                        p.EndWaitForConnection(w);
                        try { Talk(p, ways); } catch (IOException) { }
                        ways.Set(new Dictionary<string, string>(), false);
                    }
            }
            catch (Exception e) { ways.Log("ended: " + e); }
            finally { ways.Set(new Dictionary<string, string>(), false); ways.Log("everything put back"); if (!_end) ThreadPool.QueueUserWorkItem(delegate { Stop(); }); }
        }

        void Talk(NamedPipeServerStream p, PathWays ways)
        {
            byte[] b = new byte[256]; StringBuilder line = new StringBuilder();
            while (!_end)
            {
                IAsyncResult a = p.BeginRead(b, 0, b.Length, null, null);
                if (WaitHandle.WaitAny(new WaitHandle[] { a.AsyncWaitHandle, _stop }, SilentMs) != 0) return;
                int n = p.EndRead(a); if (n <= 0) return;
                for (int i = 0; i < n; i++)
                {
                    if (b[i] != '\n') { if (line.Length > MaxLine) return; line.Append((char)b[i]); continue; }
                    string six = Ip6.Order(line.ToString(), ways.Dir, ways.Log);
                    if (six != null) { line.Length = 0; byte[] x = Encoding.ASCII.GetBytes(six + "\n"); p.Write(x, 0, x.Length); continue; }
                    bool quiet; string id = GroupCard.Read(line.ToString(), out quiet);
                    if (id != null) { line.Length = 0; byte[] g = Encoding.ASCII.GetBytes(GroupCard.Order(id, quiet, ways.Log) + "\n"); p.Write(g, 0, g.Length); continue; }
                    bool forward; Dictionary<string, string> r = Read(line.ToString(), out forward); line.Length = 0;
                    if (r == null) return;
                    string answer = ways.Set(r, forward); byte[] o = Encoding.ASCII.GetBytes(answer + "\n"); p.Write(o, 0, o.Length);
                }
            }
        }
    }

    /// <summary>What is changed on this PC, and how it was before.</summary>
    internal sealed class PathWays
    {
        [StructLayout(LayoutKind.Sequential)] struct Row { public uint Dest, Mask, Policy, Hop, If, Type, Proto, Age, NextAs, M1, M2, M3, M4, M5; }
        [DllImport("iphlpapi.dll")] static extern int CreateIpForwardEntry(ref Row r);
        [DllImport("iphlpapi.dll")] static extern int DeleteIpForwardEntry(ref Row r);
        [DllImport("iphlpapi.dll")] static extern int GetIpInterfaceEntry(byte[] row);
        [DllImport("iphlpapi.dll")] static extern int SetIpInterfaceEntry(byte[] row);

        readonly Dictionary<string, Row> _set = new Dictionary<string, Row>(); readonly Dictionary<string, string> _hop = new Dictionary<string, string>();
        bool _forward, _redirects; uint _if; string _dir;
        internal string Dir { get { return _dir ?? (_dir = Path.GetDirectoryName(System.Reflection.Assembly.GetEntryAssembly().Location)); } }
        string StateFile { get { return Path.Combine(Dir, "path-state.txt"); } }

        public void Log(string s)
        {
            try { string f = Path.Combine(Dir, "path.log"); if (File.Exists(f) && new FileInfo(f).Length > 200000) File.Delete(f); File.AppendAllText(f, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff ") + s + "\r\n"); } catch (Exception) { }
        }

        /// <summary>The group's adapter: made by ZeroTier and with an address of the group. 0 = not there.</summary>
        public static uint Adapter(out string own)
        {
            own = null;
            foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (n.OperationalStatus != OperationalStatus.Up || n.Description.IndexOf("ZeroTier", StringComparison.OrdinalIgnoreCase) < 0) continue;
                IPInterfaceProperties p = n.GetIPProperties(); IPv4InterfaceProperties v = p.GetIPv4Properties(); if (v == null) continue;
                foreach (UnicastIPAddressInformation u in p.UnicastAddresses) if (PathSetup.InGroup(u.Address.ToString())) { own = u.Address.ToString(); return (uint)v.Index; }
            }
            return 0;
        }

        static byte[] Interface(uint index) { byte[] r = new byte[168]; r[0] = 2; BitConverter.GetBytes(index).CopyTo(r, 16); return GetIpInterfaceEntry(r) == 0 ? r : null; }
        static bool Forwards(uint index) { byte[] r = Interface(index); return r != null && r[41] != 0; }
        static int SetForward(uint index, bool on)
        {
            byte[] r = Interface(index); if (r == null) return -1;
            r[41] = (byte)(on ? 1 : 0); BitConverter.GetBytes(0).CopyTo(r, 144); return SetIpInterfaceEntry(r);        // the prefix length has to be 0 for IPv4
        }

        static uint Num(string ip) { return BitConverter.ToUInt32(IPAddress.Parse(ip).GetAddressBytes(), 0); }

        /// <summary>The one in the middle tells us "go straight" for every packet; that must not undo the detour.</summary>
        void Redirects(bool on)
        {
            using (Process p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "netsh.exe"), "interface ipv4 set global icmpredirects=" + (on ? "enabled" : "disabled") + " store=active") { UseShellExecute = false, CreateNoWindow = true }))
            { if (!p.WaitForExit(8000)) { Log("netsh does not end"); return; } Log("redirects " + on + " -> " + p.ExitCode); }
        }
        static bool RedirectsOn()
        {
            using (var s = new ManagementObjectSearcher(@"root\StandardCimv2", "SELECT IcmpRedirects FROM MSFT_NetIPv4Protocol"))
                foreach (ManagementObject o in s.Get()) return Convert.ToInt32(o["IcmpRedirects"]) != 0;
            return false;
        }

        /// <summary>Makes the wanted state. Answer: "ok 1" / "ok 0" (passes traffic on or not) and how many ways are set.</summary>
        public string Set(Dictionary<string, string> want, bool forward)
        {
            try
            {
                string own; uint now = Adapter(out own);
                if (_if != 0 && now != _if) { if (now != 0) Log("the adapter is another one now"); _set.Clear(); _hop.Clear(); _forward = false; }      // gone with the adapter
                _if = now;
                foreach (string d in new List<string>(_set.Keys))
                {
                    string h; if (want.TryGetValue(d, out h) && h == _hop[d]) continue;
                    Row r = _set[d]; Log("way to " + d + " removed -> " + DeleteIpForwardEntry(ref r)); _set.Remove(d); _hop.Remove(d);
                }
                if (now != 0)
                {
                    byte[] i = Interface(now); uint metric = i == null ? 50 : BitConverter.ToUInt32(i, 148);
                    if (want.Count > 0 && !_redirects && RedirectsOn()) { _redirects = true; Remember(); Redirects(false); }
                    foreach (KeyValuePair<string, string> w in want)
                    {
                        if (_set.ContainsKey(w.Key) || w.Key == own || w.Value == own) continue;
                        Row r = new Row { Dest = Num(w.Key), Mask = 0xffffffff, Hop = Num(w.Value), If = now, Type = 4, Proto = 3, M1 = metric, M2 = 0xffffffff, M3 = 0xffffffff, M4 = 0xffffffff, M5 = 0xffffffff };
                        int rc = CreateIpForwardEntry(ref r); Log("way to " + w.Key + " over " + w.Value + " -> " + rc);
                        if (rc == 0) { _set[w.Key] = r; _hop[w.Key] = w.Value; Remember(); }
                    }
                    if (forward && !_forward && !Forwards(now)) { _forward = true; Remember(); Log("pass on -> " + SetForward(now, true)); }
                    if (!forward && _forward) { Log("pass on ended -> " + SetForward(now, false)); _forward = false; }
                }
                if (_set.Count == 0 && _redirects) { Redirects(true); _redirects = false; }
                Remember();
                return "ok " + (now != 0 && forward && Forwards(now) ? 1 : 0) + " " + _set.Count;
            }
            catch (Exception e) { Log("set: " + e); return "ok 0 " + _set.Count; }
        }

        /// <summary>For the case that the service is killed: the next start cleans up.</summary>
        void Remember()
        {
            if (_set.Count == 0 && !_forward && !_redirects) { if (File.Exists(StateFile)) File.Delete(StateFile); return; }
            StringBuilder b = new StringBuilder(); b.AppendLine("if " + _if); if (_forward) b.AppendLine("forward"); if (_redirects) b.AppendLine("redirects");
            foreach (KeyValuePair<string, string> h in _hop) b.AppendLine("way " + h.Key + " " + h.Value);
            string text = b.ToString(); if (!File.Exists(StateFile) || File.ReadAllText(StateFile) != text) File.WriteAllText(StateFile, text);
        }

        public void CleanOld()
        {
            try
            {
                if (!File.Exists(StateFile)) return;
                Log("cleaning up after a start that did not end well"); uint index = 0; string own; uint now = Adapter(out own);
                foreach (string l in File.ReadAllLines(StateFile))
                {
                    string[] p = l.Split(' ');
                    if (p[0] == "if") uint.TryParse(p[1], out index);
                    else if (p[0] == "redirects") Redirects(true);
                    else if (index == 0 || index != now) continue;
                    else if (p[0] == "forward") SetForward(index, false);
                    else if (p[0] == "way" && p.Length == 3 && PathSetup.InGroup(p[1]) && PathSetup.InGroup(p[2])) { Row r = new Row { Dest = Num(p[1]), Mask = 0xffffffff, Hop = Num(p[2]), If = index, Type = 4, Proto = 3 }; DeleteIpForwardEntry(ref r); }
                }
                File.Delete(StateFile);
            }
            catch (Exception e) { Log("cleaning: " + e.Message); }
        }
    }
}
