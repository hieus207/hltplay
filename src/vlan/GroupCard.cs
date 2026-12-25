// GroupCard.cs : gives the network card of the group its address, without the PowerShell runs ZeroTier needs for it (13 s each on a PC whose
// virus scanner reads every script). Part of the path service, which runs as SYSTEM: the orders name only the network, "quiet 1 <network id>" before it is
// joined and "addr 1 <network id>" as soon as it is;
// the address is worked out here from ZeroTier's own identity file, and only cards made by ZeroTier for a group network are touched.
// Nothing is stored for good: the address goes with the card or with the next start of Windows, and is then ordered again.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Threading;

namespace DeCheLan
{
    internal static class GroupCard
    {
        public const string Busy = "busy"; public const string Quiet = "quiet 1 ", Address = "addr 1 "; const string Good = "ok";
        [DllImport("iphlpapi.dll")] static extern void InitializeUnicastIpAddressEntry(byte[] row);
        [DllImport("iphlpapi.dll")] static extern int CreateUnicastIpAddressEntry(byte[] row);
        [DllImport("iphlpapi.dll")] static extern int DeleteUnicastIpAddressEntry(byte[] row);

        // ------------------------------------------------------------------ the service's side
        /// <summary>The network id of the order; null = no order we take.</summary>
        public static string Read(string line, out bool quiet)
        {
            quiet = line != null && line.StartsWith(Quiet, StringComparison.Ordinal); string head = quiet ? Quiet : Address;
            if (line == null || line.Length != head.Length + 16 || !line.StartsWith(head, StringComparison.Ordinal)) return null;
            string id = line.Substring(head.Length); return IsId(id) ? id : null;
        }

        /// <summary>ZeroTier reads this file when it has made the card and before it sets an address. "allowManaged" in the request to join comes too late:
        /// by then the address and its two firewall rules are often on their way, and are then taken away again, which makes four PowerShell runs.
        /// ZeroTier deletes the file when the network is left.</summary>
        static string BeQuiet(string id, Action<string> log)
        {
            string dir = Path.Combine(ZtHome, "networks.d"); if (!Directory.Exists(dir)) { log("quiet: no folder networks.d"); return "no-folder"; }
            File.WriteAllText(Path.Combine(dir, id + ".local.conf"), "allowManaged=0\nallowGlobal=0\nallowDefault=0\nallowDNS=0\n", new ASCIIEncoding());
            return Good;
        }
        static string ZtHome { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"ZeroTier\One"); } }

        static bool IsId(string id)
        {
            foreach (char c in id) if (!(c >= '0' && c <= '9') && !(c >= 'a' && c <= 'f')) return false;
            return GroupCode.IsOurs(id);
        }

        /// <summary>The network a card was made for: "ZeroTier One [ff1d....01]"; null = not a card of a group.</summary>
        public static string IdOfCard(string name)
        {
            int a = name == null ? -1 : name.LastIndexOf('['); if (a < 0 || name.Length != a + 18 || name[a + 17] != ']') return null;
            string id = name.Substring(a + 1, 16); return IsId(id) ? id : null;
        }

        static byte[] Row(int index, IPAddress ip)                              // MIB_UNICASTIPADDRESS_ROW, 80 bytes
        {
            byte[] r = new byte[80], a = ip.GetAddressBytes(); InitializeUnicastIpAddressEntry(r);
            r[0] = (byte)(a.Length == 4 ? 2 : 23); a.CopyTo(r, a.Length == 4 ? 4 : 8);
            BitConverter.GetBytes(index).CopyTo(r, 40); return r;
        }

        static int IndexOf(NetworkInterface n)
        {
            try { IPv4InterfaceProperties v = n.GetIPProperties().GetIPv4Properties(); return v == null ? 0 : v.Index; } catch (NetworkInformationException) { return 0; }
        }

        public static string Order(string id, bool quiet, Action<string> log)
        {
            try
            {
                if (quiet) return BeQuiet(id, log);
                string node = File.ReadAllText(Path.Combine(ZtHome, "identity.public"));
                string text = node.Length < 11 || node[10] != ':' ? null : GroupCode.IpOfNode(node.Substring(0, 10));
                if (!PathSetup.InGroup(text)) { log("address: no usable identity"); return "no-identity"; }
                IPAddress ip = IPAddress.Parse(text); int start = Environment.TickCount, rc;
                while (true)
                {
                    int index = 0; bool there = false;
                    foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
                    {
                        string of = IdOfCard(n.Name); if (of == null || n.Description.IndexOf("ZeroTier", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        int i = IndexOf(n); if (i == 0) continue;
                        List<IPAddress> has = new List<IPAddress>(); foreach (UnicastIPAddressInformation u in n.GetIPProperties().UnicastAddresses) has.Add(u.Address);
                        if (of == id) { index = i; there = has.Contains(ip); continue; }
                        // the card of a group that was left: it stays until ZeroTier takes it away, but no address of it can be reached any more
                        foreach (IPAddress a in has)
                            if (a.Equals(ip) || (a.AddressFamily == AddressFamily.InterNetworkV6 && !a.IsIPv6LinkLocal))
                                log("address taken from the card of an old group -> " + DeleteUnicastIpAddressEntry(Row(i, a)));
                    }
                    if (there) return Good;
                    if (index != 0)
                    {
                        byte[] r = Row(index, ip);
                        BitConverter.GetBytes(1).CopyTo(r, 44); BitConverter.GetBytes(1).CopyTo(r, 48);      // origin of prefix and suffix: manual
                        r[60] = 8; BitConverter.GetBytes(4).CopyTo(r, 64);                                   // 29.0.0.0/8; usable at once, the address belongs to our node alone
                        rc = CreateUnicastIpAddressEntry(r); log("address on the card of the group -> " + rc);
                        if (rc == 0 || rc == 5010) return Good;                                              // 5010 = it is there already
                    }
                    if (Environment.TickCount - start > 6000) return index == 0 ? "no-card" : "failed";
                    Thread.Sleep(200);
                }
            }
            catch (Exception e) { log("address: " + e); return "error"; }
        }

        // ------------------------------------------------------------------ the client's side
        /// <summary>Has the service do it, at the latest after about 25 s. null = done, "busy" = the service works for a room just now, else the reason.</summary>
        public static string Ask(string order, string id)
        {
            try
            {
                using (var s = new ServiceController(PathSetup.Service))
                    if (s.Status != ServiceControllerStatus.Running) { if (s.Status == ServiceControllerStatus.Stopped) s.Start(); s.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(10)); }
                using (var p = new NamedPipeClientStream(".", PathSetup.Pipe, PipeDirection.InOut, PipeOptions.Asynchronous, System.Security.Principal.TokenImpersonationLevel.Anonymous))
                {
                    try { p.Connect(4000); } catch (System.TimeoutException) { return Busy; }
                    byte[] o = Encoding.ASCII.GetBytes(order + id + "\n"), b = new byte[64]; p.Write(o, 0, o.Length); string a = "";
                    while (a.IndexOf('\n') < 0)
                    {
                        IAsyncResult r = p.BeginRead(b, 0, b.Length, null, null);
                        if (!r.AsyncWaitHandle.WaitOne(10000)) return "no answer";
                        int n = p.EndRead(r); if (n <= 0 || a.Length > 200) return "the service ended the talk";
                        a += Encoding.ASCII.GetString(b, 0, n);
                    }
                    a = a.Trim(); return a == Good ? null : a;
                }
            }
            catch (InvalidOperationException e) { return e.Message + (e.InnerException == null ? "" : " / " + e.InnerException.Message); }
            catch (System.ServiceProcess.TimeoutException e) { return e.Message; }
            catch (IOException e) { return e.Message; }
            catch (UnauthorizedAccessException e) { return e.Message; }
        }
    }
}
