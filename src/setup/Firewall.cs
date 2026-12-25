// Firewall.cs : reads the Windows firewall without admin rights and judges whether our programs may receive connections.
// Source: the rule list in the registry (readable by every user):
//   HKLM\SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules   (local rules)
//   HKLM\SOFTWARE\Policies\Microsoft\WindowsFirewall\FirewallRules                                 (rules set by policy)
// one value per rule: v2.33|Action=Allow|Active=TRUE|Dir=In|Protocol=6|Profile=Public|App=C:\x\y.exe|Name=...|
// and ...\FirewallPolicy\{DomainProfile,StandardProfile,PublicProfile}\EnableFirewall (policy key first).
// Other firewall products are listed by Windows Security Center (WMI root\SecurityCenter2, class FirewallProduct).
// C# 5 only.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using Microsoft.Win32;

namespace DeCheLan
{
    internal sealed class SetupFwRule
    {
        public string Id;
        public bool Allow;                  // false = Block
        public bool Active;
        public bool Inbound;
        public int Protocol = -1;           // -1 any, 6 TCP, 17 UDP
        public int Profiles;                // bits: 1 domain, 2 private, 4 public ; 7 = all
        public string App;                  // as stored
        public string AppFull;              // expanded, full path
        public string Name;
        public bool Restricted;             // limited to ports, addresses, services or interfaces

        /// <summary>Parses one registry value. Null when it is no rule text.</summary>
        public static SetupFwRule Parse(string id, string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf('|') < 0) return null;
            var r = new SetupFwRule();
            r.Id = id;
            bool sawAction = false;
            foreach (string part in text.Split('|'))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                string k = part.Substring(0, eq), v = part.Substring(eq + 1);
                switch (k.ToLowerInvariant())
                {
                    case "action": r.Allow = v.Equals("Allow", StringComparison.OrdinalIgnoreCase); sawAction = true; break;
                    case "active": r.Active = v.Equals("TRUE", StringComparison.OrdinalIgnoreCase); break;
                    case "dir": r.Inbound = v.Equals("In", StringComparison.OrdinalIgnoreCase); break;
                    case "protocol": { int p; r.Protocol = int.TryParse(v, out p) ? p : -2; break; }
                    case "profile":
                        if (v.Equals("Domain", StringComparison.OrdinalIgnoreCase)) r.Profiles |= 1;
                        else if (v.Equals("Private", StringComparison.OrdinalIgnoreCase)) r.Profiles |= 2;
                        else if (v.Equals("Public", StringComparison.OrdinalIgnoreCase)) r.Profiles |= 4;
                        break;
                    case "app": r.App = v; break;
                    case "name": r.Name = v; break;
                    case "lport": case "lport2_10": case "rport": case "rport2_10": case "ra4": case "ra6": case "la4": case "la6":
                    case "svc": case "if": case "iftype": case "security": case "ruser": case "rmauth": case "luauth": case "luown": case "apppkgid": case "icmp4": case "icmp6":
                        r.Restricted = true; break;
                }
            }
            if (!sawAction) return null;
            if (r.Profiles == 0) r.Profiles = 7;
            if (!string.IsNullOrEmpty(r.App)) r.AppFull = SetupFirewall.FullPath(r.App);
            return r;
        }
    }

    internal sealed class SetupFwSnapshot
    {
        public int EnabledProfiles;                         // bits as in SetupFwRule.Profiles; 0 = Windows firewall is off everywhere
        public bool ReadOk = true;                          // false = the registry could not be read
        public List<SetupFwRule> Rules = new List<SetupFwRule>();
        public List<string> OtherProducts = new List<string>();   // names of running firewalls of other makers
    }

    internal enum SetupFwState { Allowed, Partial, Missing, Blocked }

    internal static class SetupFirewall
    {
        public static string FullPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            try
            {
                string p = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
                return Path.GetFullPath(p);
            }
            catch (Exception) { return path; }
        }

        /// <summary>May this program receive connections, as far as the rule list tells? Looks at TCP and UDP on every profile where the firewall is on.</summary>
        public static SetupFwState Judge(SetupFwSnapshot snap, string exePath)
        {
            string full = FullPath(exePath);
            int on = snap.EnabledProfiles;
            if (on == 0) return SetupFwState.Allowed;
            int allowTcp = 0, allowUdp = 0, weakTcp = 0, weakUdp = 0;
            bool blocked = false;
            foreach (SetupFwRule r in snap.Rules)
            {
                if (!r.Active || !r.Inbound || r.AppFull == null) continue;
                if (!string.Equals(r.AppFull, full, StringComparison.OrdinalIgnoreCase)) continue;
                if ((r.Profiles & on) == 0) continue;
                bool tcp = r.Protocol == -1 || r.Protocol == 6, udp = r.Protocol == -1 || r.Protocol == 17;
                if (!tcp && !udp) continue;
                if (!r.Allow) { blocked = true; continue; }
                if (r.Restricted)
                {
                    if (tcp) weakTcp |= r.Profiles;
                    if (udp) weakUdp |= r.Profiles;
                }
                else
                {
                    if (tcp) allowTcp |= r.Profiles;
                    if (udp) allowUdp |= r.Profiles;
                }
            }
            if (blocked) return SetupFwState.Blocked;                 // in Windows a block rule beats every allow rule
            if ((allowTcp & on) == on && (allowUdp & on) == on) return SetupFwState.Allowed;
            if (((allowTcp | allowUdp | weakTcp | weakUdp) & on) != 0) return SetupFwState.Partial;
            return SetupFwState.Missing;
        }

        /// <summary>Active inbound block rules of exactly this program (their stored App texts, without doubles).</summary>
        public static List<string> BlockedAppTexts(SetupFwSnapshot snap, string exePath)
        {
            string full = FullPath(exePath);
            var l = new List<string>();
            foreach (SetupFwRule r in snap.Rules)
            {
                if (r.Allow || !r.Inbound || r.AppFull == null) continue;   // also rules that are switched off: they come back to life when somebody enables them
                if (!r.Active) continue;
                if (!string.Equals(r.AppFull, full, StringComparison.OrdinalIgnoreCase)) continue;
                bool known = false;
                foreach (string s in l) if (string.Equals(s, r.App, StringComparison.OrdinalIgnoreCase)) known = true;
                if (!known) l.Add(r.App);
            }
            return l;
        }

        // ------------------------------------------------------------------ reading the real machine
        const string LocalPolicy = @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy";
        const string GroupPolicy = @"SOFTWARE\Policies\Microsoft\WindowsFirewall";

        public static SetupFwSnapshot ReadMachine(int wmiWaitMs)
        {
            var snap = new SetupFwSnapshot();
            Thread wmi = null;
            List<string> products = null;
            if (wmiWaitMs > 0)
            {
                wmi = new Thread(delegate() { products = OtherFirewalls(); });
                wmi.IsBackground = true;
                wmi.Name = "setup-wmi";
                try { wmi.Start(); } catch (Exception) { wmi = null; }
            }
            try
            {
                using (RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default))
                {
                    snap.EnabledProfiles = 0;
                    string[] names = { "DomainProfile", "StandardProfile", "PublicProfile" };
                    for (int i = 0; i < 3; i++)
                    {
                        int? v = ReadDword(hklm, GroupPolicy + "\\" + names[i], "EnableFirewall");
                        if (v == null) v = ReadDword(hklm, LocalPolicy + "\\" + names[i], "EnableFirewall");
                        if (v == null || v.Value != 0) snap.EnabledProfiles |= 1 << i;   // unknown counts as on
                    }
                    ReadRules(hklm, LocalPolicy + "\\FirewallRules", snap);
                    ReadRules(hklm, GroupPolicy + "\\FirewallRules", snap);
                }
            }
            catch (Exception e)
            {
                snap.ReadOk = false;
                SetupLog.Write("firewall", "không đọc được danh sách luật: " + e.Message);
            }
            if (wmi != null)
            {
                if (wmi.Join(wmiWaitMs))
                {
                    if (products != null) snap.OtherProducts = products;
                }
                else SetupLog.Write("firewall", "Security Center không trả lời trong " + wmiWaitMs + " ms, bỏ qua");
            }
            return snap;
        }

        static int? ReadDword(RegistryKey root, string key, string name)
        {
            try
            {
                using (RegistryKey k = root.OpenSubKey(key, false))
                {
                    if (k == null) return null;
                    object v = k.GetValue(name);
                    if (v is int) return (int)v;
                    return null;
                }
            }
            catch (Exception) { return null; }
        }

        static void ReadRules(RegistryKey root, string key, SetupFwSnapshot snap)
        {
            using (RegistryKey k = root.OpenSubKey(key, false))
            {
                if (k == null) return;
                foreach (string name in k.GetValueNames())
                {
                    string text = k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
                    if (text == null || text.IndexOf("App=", StringComparison.OrdinalIgnoreCase) < 0) continue;   // only program rules matter here
                    SetupFwRule r = SetupFwRule.Parse(name, text);
                    if (r != null && r.App != null) snap.Rules.Add(r);
                }
            }
        }

        static readonly object WmiGate = new object();
        static List<string> _wmiLast;
        static DateTime _wmiAt = DateTime.MinValue;

        /// <summary>Names of switched-on firewalls of other makers. Empty when there is none or Security Center does not answer.</summary>
        public static List<string> OtherFirewalls()
        {
            lock (WmiGate)
            {
                if (_wmiLast != null && (DateTime.UtcNow - _wmiAt).TotalSeconds < 60) return new List<string>(_wmiLast);
            }
            var names = new List<string>();
            try
            {
                Type t = Type.GetTypeFromProgID("WbemScripting.SWbemLocator");
                if (t == null) return names;
                object locator = Activator.CreateInstance(t);
                object services = t.InvokeMember("ConnectServer", BindingFlags.InvokeMethod, null, locator, new object[] { ".", @"root\SecurityCenter2" });
                object set = services.GetType().InvokeMember("ExecQuery", BindingFlags.InvokeMethod, null, services, new object[] { "SELECT displayName, productState FROM FirewallProduct" });
                foreach (object item in (IEnumerable)set)
                {
                    try
                    {
                        string name = Convert.ToString(item.GetType().InvokeMember("displayName", BindingFlags.GetProperty, null, item, null));
                        int state = Convert.ToInt32(item.GetType().InvokeMember("productState", BindingFlags.GetProperty, null, item, null));
                        bool on = ((state >> 12) & 0xF) == 1;        // 0x1000 = running
                        if (on && !string.IsNullOrEmpty(name) && name.IndexOf("Windows", StringComparison.OrdinalIgnoreCase) < 0) names.Add(name);
                    }
                    catch (Exception) { }
                }
            }
            catch (Exception e)
            {
                SetupLog.Write("firewall", "không hỏi được Security Center: " + e.GetType().Name);
            }
            lock (WmiGate) { _wmiLast = new List<string>(names); _wmiAt = DateTime.UtcNow; }
            return names;
        }
    }
}
