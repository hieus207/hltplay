// What is installed on this PC, and the key of the control interface. The elevated steps follow below.
using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Win32;

namespace DeCheLan
{
    internal static partial class VlanInstaller
    {
        public const string Service = "ZeroTierOneService";
        public static readonly Version MinVersion = new Version(1, 8, 8);        // older ones have a known hole (CVE-2022-1316); a newer ZeroTier that is already there is used as it is
        public static string KeyFile { get { return Path.Combine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeCheLAN"), "zt.key"); } }

        /// <summary>Version of the installed ZeroTier One; "0.0" when it is there but does not say which; null = not installed.</summary>
        public static string InstalledVersion()
        {
            try
            {
                using (RegistryKey lm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32))
                {
                    using (RegistryKey s = lm.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + Service)) if (s == null) return null;
                    using (RegistryKey k = lm.OpenSubKey(@"SOFTWARE\ZeroTier, Inc.\ZeroTier One")) return (k == null ? null : k.GetValue("Version") as string) ?? "0.0";
                }
            }
            catch (System.Security.SecurityException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (IOException) { return null; }
        }

        public static bool IsNewEnough(string version) { Version v; return Version.TryParse(version, out v) && v >= MinVersion; }

        /// <summary>Line 1 port, line 2 key; written by the elevated step.</summary>
        public static KeyValuePair<int, string> ReadKey()
        {
            try
            {
                string[] l = File.ReadAllLines(KeyFile); int port;
                if (l.Length >= 2 && int.TryParse(l[0], out port) && port > 0 && port < 65536 && l[1].Trim().Length >= 8) return new KeyValuePair<int, string>(port, l[1].Trim());
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
            return new KeyValuePair<int, string>(0, null);
        }
    }
}
