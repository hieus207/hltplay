// NetAdapters.cs : the network adapters of this PC and which of them is the virtual LAN the friends most likely share.
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using DeCheLan.Net;

namespace DeCheLan
{
    public sealed class NetAdapters : INetAdapters, IDisposable
    {
        public event Action Changed;

        readonly object _lock = new object();
        string _signature;
        Timer _timer;
        bool _disposed;

        public NetAdapters()
        {
            _signature = Signature(List());
            try
            {
                NetworkChange.NetworkAddressChanged += OnNetworkChanged;
                NetworkChange.NetworkAvailabilityChanged += OnAvailabilityChanged;
            }
            catch (Exception) { }
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_disposed) return;
                _disposed = true;
                if (_timer != null) { _timer.Dispose(); _timer = null; }
            }
            try
            {
                NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
                NetworkChange.NetworkAvailabilityChanged -= OnAvailabilityChanged;
            }
            catch (Exception) { }
        }

        void OnNetworkChanged(object sender, EventArgs e) { Schedule(); }
        void OnAvailabilityChanged(object sender, NetworkAvailabilityEventArgs e) { Schedule(); }

        // Windows reports one change of an adapter as several events: look once, a moment later.
        void Schedule()
        {
            lock (_lock)
            {
                if (_disposed) return;
                if (_timer == null) _timer = new Timer(Check, null, 700, Timeout.Infinite);
                else _timer.Change(700, Timeout.Infinite);
            }
        }

        void Check(object state)
        {
            string now = Signature(List());
            bool changed;
            lock (_lock)
            {
                if (_disposed) return;
                changed = now != _signature;
                _signature = now;
            }
            if (!changed) return;
            Action h = Changed;
            if (h != null)
            {
                try { h(); } catch (Exception) { }
            }
        }

        static string Signature(List<AdapterInfo> list)
        {
            StringBuilder sb = new StringBuilder();
            foreach (AdapterInfo a in list) sb.Append(a.Id).Append('|').Append(a.Name).Append('|').Append(a.Ip).Append('|').Append(a.Mask).Append('|').Append(a.Recommended).Append(';');
            return sb.ToString();
        }

        /// <summary>Adapters that are up and have an IPv4 address (no loopback, no 169.254.x.x). The recommended one comes first. Never throws.</summary>
        public List<AdapterInfo> List()
        {
            List<AdapterInfo> result = new List<AdapterInfo>();
            List<int> ranks = new List<int>();
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    try
                    {
                        if (ni.OperationalStatus != OperationalStatus.Up) continue;
                        if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                        IPInterfaceProperties props = ni.GetIPProperties();
                        string ip = null, mask = null;
                        foreach (UnicastIPAddressInformation ua in props.UnicastAddresses)
                        {
                            if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                            byte[] b = ua.Address.GetAddressBytes();
                            if (b[0] == 127 || (b[0] == 169 && b[1] == 254) || b[0] == 0) continue;
                            ip = ua.Address.ToString();
                            try { mask = ua.IPv4Mask == null ? null : ua.IPv4Mask.ToString(); } catch (Exception) { mask = null; }
                            break;
                        }
                        if (ip == null) continue;
                        bool gateway = false;
                        try
                        {
                            foreach (GatewayIPAddressInformation g in props.GatewayAddresses)
                                if (g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)) gateway = true;
                        }
                        catch (Exception) { }
                        AdapterInfo a = Classify(ni.Id, ni.Name, ni.Description, ni.NetworkInterfaceType, ip, mask);
                        // a Hyper-V "external" switch carries the real network of the PC: it has the gateway
                        if (a.Kind == "Khác" && gateway && (ni.Name ?? "").ToLowerInvariant().Contains("vethernet")) a.Kind = "LAN";
                        result.Add(a);
                        ranks.Add(Rank(a, gateway));
                    }
                    catch (Exception) { }
                }
            }
            catch (Exception) { }

            // order: best first, then by name; exactly one is recommended
            List<int> order = new List<int>();
            for (int i = 0; i < result.Count; i++) order.Add(i);
            order.Sort(delegate(int x, int y)
            {
                int c = ranks[x].CompareTo(ranks[y]);
                if (c != 0) return c;
                c = string.Compare(result[x].Name, result[y].Name, StringComparison.OrdinalIgnoreCase);
                return c != 0 ? c : string.CompareOrdinal(result[x].Id, result[y].Id);
            });
            List<AdapterInfo> sorted = new List<AdapterInfo>();
            foreach (int i in order) sorted.Add(result[i]);
            if (sorted.Count > 0) sorted[0].Recommended = true;
            return sorted;
        }

        static bool Has(string hay, params string[] needles)
        {
            for (int i = 0; i < needles.Length; i++) if (hay.IndexOf(needles[i], StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        /// <summary>
        /// The name without a part in square brackets: ZeroTier puts the network id there ("ZeroTier One [ff1d...]"), and that id is
        /// the invitation to the group. It must not be shown or logged.
        /// </summary>
        public static string ShownName(string name)
        {
            if (name == null) return "";
            int cut = name.IndexOf(" [", StringComparison.Ordinal);
            if (cut < 0) cut = name.IndexOf('[');
            return (cut >= 0 ? name.Substring(0, cut) : name).Trim();
        }

        /// <summary>Decides what kind of network an adapter is, from its names and its address.</summary>
        public static AdapterInfo Classify(string id, string name, string description, NetworkInterfaceType type, string ip, string mask)
        {
            AdapterInfo a = new AdapterInfo();
            a.Id = id; a.Name = ShownName(name); a.Ip = ip; a.Mask = mask ?? "";
            string n = ((name ?? "") + " | " + (description ?? "")).ToLowerInvariant();
            byte[] b = new byte[4];
            IPAddress addr;
            if (NetUtil.ParseIp(ip, out addr)) b = addr.GetAddressBytes();
            bool mask8 = mask == "255.0.0.0";

            string kind;
            if (Has(n, "radmin")) kind = "Radmin VPN";
            else if (Has(n, "zerotier")) kind = "ZeroTier";
            else if (Has(n, "hamachi")) kind = "Hamachi";
            else if (Has(n, "tailscale")) kind = "Tailscale";
            else if (Has(n, "vpn client adapter", "softether") || n.StartsWith("vpn - ") || Has(n, " - vpn client")) kind = "SoftEther";
            else if (b[0] == 26 && mask8) kind = "Radmin VPN";                              // renamed adapter: Radmin gives 26.x.x.x/8
            else if (b[0] == 25 && mask8) kind = "Hamachi";                                 // Hamachi gives 25.x.x.x/8
            else if (b[0] == 29 && mask8) kind = "ZeroTier";                                // the group network that comes with the client: 29.x.x.x/8
            else if (b[0] == 100 && (b[1] & 0xC0) == 64 && mask == "255.255.255.255") kind = "Tailscale";
            else if (Has(n, "hyper-v", "vethernet", "vmware", "virtualbox", "wsl", "docker", "npcap", "loopback", "bluetooth", "sandbox")) kind = "Khác";
            else if (Has(n, "tap-windows", "wireguard", "wintun", "openvpn", "fortinet", "forticlient", "cisco", "anyconnect", "wan miniport", "nordlynx", "proton", "warp")) kind = "Khác";
            else if (type == NetworkInterfaceType.Wireless80211) kind = "Wi-Fi";
            else if (type == NetworkInterfaceType.Ethernet || type == NetworkInterfaceType.GigabitEthernet || type == NetworkInterfaceType.FastEthernetT
                     || type == NetworkInterfaceType.FastEthernetFx || type == NetworkInterfaceType.Ethernet3Megabit) kind = "LAN";
            else kind = "Khác";

            a.Kind = kind;
            a.IsVirtualLan = kind == "Radmin VPN" || kind == "ZeroTier" || kind == "Hamachi" || kind == "Tailscale" || kind == "SoftEther";
            return a;
        }

        /// <summary>Lower is better. Virtual LANs with broadcast first, Tailscale (no broadcast) after them, then the real network.</summary>
        public static int Rank(AdapterInfo a, bool hasGateway)
        {
            // the group network that comes with the client (ZeroTier, 29.x.x.x/8) is the one every friend has
            if (a.Kind == "ZeroTier" && a.Ip != null && a.Ip.StartsWith("29.", StringComparison.Ordinal) && a.Mask == "255.0.0.0") return -1;
            switch (a.Kind)
            {
                case "Radmin VPN": return 0;
                case "ZeroTier": return 1;
                case "Hamachi": return 2;
                case "SoftEther": return 3;
                case "Tailscale": return 4;
                case "LAN": return hasGateway ? 5 : 7;
                case "Wi-Fi": return hasGateway ? 6 : 8;
                default: return 9;
            }
        }

        // ------------------------------------------------------------------ address arithmetic used by the room search
        /// <summary>Broadcast address of the network of ip, e.g. 26.255.255.255 for Radmin. null when there is none (mask unknown or /32, as with Tailscale).</summary>
        public static string BroadcastOf(string ip, string mask)
        {
            IPAddress a, m;
            if (!NetUtil.ParseIp(ip, out a) || !NetUtil.ParseIp(mask, out m)) return null;
            byte[] ab = a.GetAddressBytes(), mb = m.GetAddressBytes();
            if (mb[0] == 255 && mb[1] == 255 && mb[2] == 255 && mb[3] >= 254) return null;
            if (mb[0] == 0) return null;
            byte[] r = new byte[4];
            for (int i = 0; i < 4; i++) r[i] = (byte)(ab[i] | (~mb[i] & 0xFF));
            return new IPAddress(r).ToString();
        }

        /// <summary>Mask of the adapter that has this address now; null when no adapter has it.</summary>
        public static string MaskFor(string ip)
        {
            if (string.IsNullOrEmpty(ip)) return null;
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    try
                    {
                        foreach (UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
                        {
                            if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                            if (ua.Address.ToString() == ip) return ua.IPv4Mask == null ? null : ua.IPv4Mask.ToString();
                        }
                    }
                    catch (Exception) { }
                }
            }
            catch (Exception) { }
            return null;
        }

        /// <summary>Is other inside the network of ip/mask? Unknown mask: yes. Tailscale (/32): the whole 100.64.0.0/10.</summary>
        public static bool SameNetwork(string ip, string mask, string other)
        {
            IPAddress a, m, o;
            if (!NetUtil.ParseIp(ip, out a) || !NetUtil.ParseIp(other, out o)) return true;
            if (!NetUtil.ParseIp(mask, out m)) return true;
            byte[] ab = a.GetAddressBytes(), mb = m.GetAddressBytes(), ob = o.GetAddressBytes();
            if (mb[0] == 255 && mb[1] == 255 && mb[2] == 255 && mb[3] >= 254)
            {
                if (ab[0] == 100 && (ab[1] & 0xC0) == 64) return ob[0] == 100 && (ob[1] & 0xC0) == 64;
                return true;        // point-to-point link: the mask says nothing about who is reachable
            }
            for (int i = 0; i < 4; i++) if ((ab[i] & mb[i]) != (ob[i] & mb[i])) return false;
            return true;
        }
    }
}
