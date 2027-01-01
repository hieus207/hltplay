// RouterProbe.cs : asks the router of this home (and nobody else) two things: does it answer to UPnP, and does it have an address of its own in the Internet.
// Only reads. Nothing is opened or changed in the router, no password is needed, and only letters come out of here, never an address.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace HLTPlay
{
    internal static class RouterProbe
    {
        const int MaxPage = 256 * 1024, WaitMs = 2500, PageMs = 3000;

        /// <summary>n = no answer to UPnP, u = answers; with u also p = own public address, c = shared address of the provider (100.64.0.0/10), r = private address (another router or the provider in front of it).
        /// "" = no usual home network here, nothing can be said.</summary>
        public static string Look(Action<string> log)
        {
            try
            {
                IPAddress own, gate; if (!Home(out own, out gate)) return "";
                string page = Find(own, gate); if (page == null) return "n";
                string wan = Address(page, gate); char k = Kind(wan); return k == '?' ? "u" : "u" + k;
            }
            catch (SocketException e) { log("router: " + e.SocketErrorCode); }
            catch (WebException e) { log("router: " + e.Status); return "u"; }                  // it is there, but does not tell its address
            catch (IOException e) { log("router: " + e.GetType().Name); }
            catch (NetworkInformationException e) { log("router: " + e.ErrorCode); }
            return "";
        }

        /// <summary>The adapter with a router in front of it, a real one: a VPN has no router that could be asked.</summary>
        static bool Home(out IPAddress own, out IPAddress gate) { return Card(out own, out gate) != null; }

        /// <summary>The same adapter itself; null = none.</summary>
        internal static NetworkInterface Card(out IPAddress own, out IPAddress gate)
        {
            own = gate = null;
            foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (n.OperationalStatus != OperationalStatus.Up || VirtualLan.IsVpn(n.Name + " | " + n.Description) || n.Description.IndexOf("ZeroTier", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (n.NetworkInterfaceType == NetworkInterfaceType.Loopback || n.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                IPInterfaceProperties p = n.GetIPProperties(); IPAddress g = null, a = null;
                foreach (GatewayIPAddressInformation x in p.GatewayAddresses) if (x.Address.AddressFamily == AddressFamily.InterNetwork && Kind(x.Address.ToString()) == 'r') g = x.Address;
                foreach (UnicastIPAddressInformation x in p.UnicastAddresses) if (x.Address.AddressFamily == AddressFamily.InterNetwork) a = x.Address;
                if (g != null && a != null) { own = a; gate = g; return n; }
            }
            return null;
        }

        /// <summary>The usual search in the local network; only the answer of the router itself counts. Returns the address of its description.</summary>
        static string Find(IPAddress own, IPAddress gate)
        {
            using (var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
            {
                s.Bind(new IPEndPoint(own, 0)); s.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 2);
                var all = new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900); int end = Environment.TickCount + WaitMs, asked = 0; var buf = new byte[4096];
                while (unchecked(end - Environment.TickCount) > 0)
                {
                    if (asked < 2 && unchecked(end - Environment.TickCount) <= WaitMs - asked * 800)
                    {
                        asked++;
                        foreach (string what in new[] { "urn:schemas-upnp-org:device:InternetGatewayDevice:1", "urn:schemas-upnp-org:device:InternetGatewayDevice:2" })
                        {
                            byte[] q = Encoding.ASCII.GetBytes("M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: 1\r\nST: " + what + "\r\n\r\n");
                            s.SendTo(q, all); s.SendTo(q, new IPEndPoint(gate, 1900));      // some answer only when asked directly
                        }
                    }
                    if (!s.Poll(200000, SelectMode.SelectRead)) continue;
                    EndPoint from = new IPEndPoint(IPAddress.Any, 0); int n;
                    try { n = s.ReceiveFrom(buf, ref from); } catch (SocketException) { continue; }         // "port not reachable" of the direct question
                    if (!((IPEndPoint)from).Address.Equals(gate)) continue;
                    Match m = Regex.Match(Encoding.ASCII.GetString(buf, 0, n), @"^LOCATION:\s*(\S+)", RegexOptions.IgnoreCase | RegexOptions.Multiline);
                    if (m.Success && Mine(m.Groups[1].Value, gate)) return m.Groups[1].Value;
                }
            }
            return null;
        }

        /// <summary>Only pages of the router itself are opened, whatever an answer says.</summary>
        internal static bool Mine(string url, IPAddress gate)
        {
            Uri u; IPAddress a; return Uri.TryCreate(url, UriKind.Absolute, out u) && u.Scheme == "http" && IPAddress.TryParse(u.Host, out a) && a.Equals(gate);
        }

        static string Address(string page, IPAddress gate)
        {
            string text = Get(page, null, null);
            foreach (Match m in Regex.Matches(text, @"<service>.*?</service>", RegexOptions.Singleline | RegexOptions.IgnoreCase))
            {
                string type = Inner(m.Value, "serviceType"), ctl = Inner(m.Value, "controlURL"); Uri u;
                if (type == null || ctl == null || !Regex.IsMatch(type, @"^urn:schemas-upnp-org:service:WAN(IP|PPP)Connection:\d$") || !Uri.TryCreate(new Uri(page), ctl, out u) || !Mine(u.AbsoluteUri, gate)) continue;
                string a; try { a = Inner(Get(u.AbsoluteUri, type, "<?xml version=\"1.0\"?><s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\" s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\"><s:Body><u:GetExternalIPAddress xmlns:u=\"" + type + "\"/></s:Body></s:Envelope>"), "NewExternalIPAddress"); }
                catch (WebException) { continue; }
                if (Kind(a) != '?') return a;                       // a router can have several, the unused ones are empty or 0.0.0.0
            }
            return null;
        }

        static string Inner(string xml, string tag) { Match m = Regex.Match(xml, "<" + tag + @"[^>]*>\s*([^<]*?)\s*</" + tag + ">", RegexOptions.IgnoreCase); return m.Success ? m.Groups[1].Value : null; }

        static string Get(string url, string type, string body)
        {
            var q = (HttpWebRequest)WebRequest.Create(url); q.Proxy = null; q.Timeout = q.ReadWriteTimeout = PageMs; q.AllowAutoRedirect = false; q.KeepAlive = false; q.ServicePoint.Expect100Continue = false;
            if (body != null)
            {
                byte[] b = Encoding.UTF8.GetBytes(body); q.Method = "POST"; q.ContentType = "text/xml; charset=\"utf-8\""; q.Headers["SOAPAction"] = "\"" + type + "#GetExternalIPAddress\""; q.ContentLength = b.Length;
                using (Stream s = q.GetRequestStream()) s.Write(b, 0, b.Length);
            }
            using (var r = (HttpWebResponse)q.GetResponse()) using (Stream s = r.GetResponseStream())
            {
                var m = new MemoryStream(); var buf = new byte[8192]; int n; while ((n = s.Read(buf, 0, buf.Length)) > 0 && m.Length < MaxPage) m.Write(buf, 0, n);
                return Encoding.UTF8.GetString(m.ToArray());
            }
        }

        /// <summary>p public, c shared by the provider, r private, ? none.</summary>
        internal static char Kind(string ip)
        {
            IPAddress a; if (ip == null || !IPAddress.TryParse(ip, out a) || a.AddressFamily != AddressFamily.InterNetwork) return '?';
            byte[] b = a.GetAddressBytes(); if (b[0] == 0 || b[0] == 127 || b[0] >= 224) return '?';
            if (b[0] == 100 && (b[1] & 0xC0) == 64) return 'c';
            return b[0] == 10 || (b[0] == 172 && (b[1] & 0xF0) == 16) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254) ? 'r' : 'p';
        }
    }
}
