// The elevated steps: fetch ZeroTier One from its maker, check it, install it silently, allow this user to control it; and take it away again.
// Safety rules: the installer is not part of our program; it comes from the fixed address below and must
// have the fixed hash; check and start happen here, on a file in a folder that only administrators can write; nothing is taken from the caller.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace DeCheLan
{
    internal static partial class VlanInstaller
    {
        const string Url = "https://download.zerotier.com/RELEASES/1.16.2/dist/ZeroTierOne.msi";
        const string Sha256 = "42514072B0FE44B8F66E0395BCD23A0B1D1642C28ED00831F1527B2F41B14670";
        const long Size = 12003840;
        const string ProductCode = "{92C58C3B-8397-4484-BC62-3E038F546773}";

        const int NoDownload = 21, WrongFile = 22, SetupFailed = 23, NoService = 24, NoUser = 25, TooOld = 26;

        static string OwnFolder { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "DeCheLAN"); } }
        static string Marker { get { return Path.Combine(OwnFolder, "zerotier-installed-by-us.txt"); } }
        static string ZtHome { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"ZeroTier\One"); } }

        // ------------------------------------------------------------------ called by the normal client
        public static string StartElevated(Action<string> log, string what)
        {
            try
            {
                using (Process p = Process.Start(new ProcessStartInfo(Assembly.GetEntryAssembly().Location, what) { UseShellExecute = true, Verb = "runas" }))
                {
                    if (!p.WaitForExit(8 * 60000)) return "Việc này lâu quá 8 phút. Khởi động lại máy rồi thử lại.";
                    log("elevated step ended with " + p.ExitCode);
                    return what == "--vlan-remove" && p.ExitCode != 0 ? "Windows chưa gỡ được mạng nhóm. Khởi động lại máy rồi thử lại." : Explain(p.ExitCode);
                }
            }
            catch (Win32Exception e)
            {
                log("elevated step: " + e.NativeErrorCode + " " + e.Message);
                return e.NativeErrorCode == 1223 ? "Bạn đã chọn No nên chưa có gì thay đổi." : "Không mở được bước cài: " + e.Message;
            }
        }

        public static string Explain(int code)
        {
            switch (code)
            {
                case 0: return null;
                case NoDownload: return "Không tải được ZeroTier. Kiểm tra Internet rồi thử lại.";
                case WrongFile: return "File ZeroTier tải về không đúng bản đã kiểm tra nên không được cài. Có thể tự cài từ zerotier.com/download.";
                case SetupFailed: return "Windows không cài được ZeroTier. Khởi động lại máy rồi thử lại.";
                case NoService: return "ZeroTier đã cài nhưng dịch vụ chưa chạy. Khởi động lại máy rồi thử lại.";
                case NoUser: return "Không xác định được người dùng đang đăng nhập, client chưa được phép điều khiển mạng nhóm.";
                case TooOld: return "Máy này có sẵn ZeroTier bản cũ. Cập nhật tại zerotier.com/download rồi thử lại.";
                default: return "Bước cài mạng nhóm bị lỗi (mã " + code + ").";
            }
        }

        // ------------------------------------------------------------------ elevated
        public static int Install(Action<string> log)
        {
            string have = InstalledVersion();
            if (have != null && !IsNewEnough(have)) { log("ZeroTier " + have + " is too old, left alone"); return TooOld; }   // a ZeroTier that was there before is never changed
            if (have == null)
            {
                Directory.CreateDirectory(OwnFolder);                                   // below Program Files: only administrators can write
                string dir = Path.Combine(OwnFolder, "setup-" + Guid.NewGuid().ToString("N")), msi = Path.Combine(dir, "ZeroTierOne.msi");
                Directory.CreateDirectory(dir);
                try
                {
                    string error = Fetch(msi, log);
                    if (error != null) { log("download: " + error); return NoDownload; }
                    using (var keep = new FileStream(msi, FileMode.Open, FileAccess.Read, FileShare.Read))      // stays open until the installer is done
                    {
                        if (!HashOk(keep)) { log("the downloaded file has another hash"); return WrongFile; }
                        int rc = Msiexec("/i \"" + msi + "\" /qn /norestart ZTHEADLESS=Yes /l*v \"" + Path.Combine(OwnFolder, "zerotier-install.log") + "\"", log);
                        if (rc != 0 && rc != 3010 && rc != 1641) return SetupFailed;
                    }
                    File.WriteAllText(Marker, DateTime.Now.ToString("s") + "\r\n" + ProductCode + "\r\n");
                }
                finally { try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
            }
            else log("ZeroTier " + have + " is already there, only the key is needed");

            string token = null, port = null;
            for (int i = 0; i < 60 && (string.IsNullOrEmpty(token) || string.IsNullOrEmpty(port)); i++)
            {
                try { token = File.ReadAllText(Path.Combine(ZtHome, "authtoken.secret")).Trim(); port = File.ReadAllText(Path.Combine(ZtHome, "zerotier-one.port")).Trim(); }
                catch (IOException) { }
                if (string.IsNullOrEmpty(token) || string.IsNullOrEmpty(port)) Thread.Sleep(500);
            }
            if (string.IsNullOrEmpty(token) || string.IsNullOrEmpty(port)) { log("no key or port file from the service"); return NoService; }
            string user = UserKeyFile();
            if (user == null) { log("no user folder"); return NoUser; }
            Directory.CreateDirectory(Path.GetDirectoryName(user));
            if (File.Exists(user)) File.Delete(user);
            File.WriteAllText(user, port + "\r\n" + token + "\r\n");                    // inherits the rights of the user's own profile
            log("key stored for the user");
            if (PathSetup.Install(log) != 0) log("the path service is not installed, the group network works without it");       // same admin question, so nobody is asked again later
            return 0;
        }

        public static int Remove(Action<string> log)
        {
            try
            {
                string token = File.ReadAllText(Path.Combine(ZtHome, "authtoken.secret")).Trim(); int port = int.Parse(File.ReadAllText(Path.Combine(ZtHome, "zerotier-one.port")).Trim());
                var api = new ZtApi(port, token);
                foreach (ZtNetwork n in api.Networks()) if (GroupCode.IsOurs(n.Id)) api.Leave(n.Id);
            }
            catch (Exception e) { log("leaving: " + e.Message); }
            PathSetup.Remove(log);
            string key = UserKeyFile();
            if (key != null && File.Exists(key)) File.Delete(key);
            if (!File.Exists(Marker)) { log("ZeroTier was not installed by us and stays"); return 0; }
            int rc = Msiexec("/x " + ProductCode + " /qn /norestart", log);
            if (rc != 0 && rc != 3010 && rc != 1641 && rc != 1605) return SetupFailed;  // 1605 = already gone
            File.Delete(Marker);
            return 0;                                                                   // C:\ProgramData\ZeroTier\One (identity) stays
        }

        internal static string Fetch(string file, Action<string> log)                   // null = OK
        {
            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;       // TLS 1.2
                var rq = (HttpWebRequest)WebRequest.Create(Url);
                rq.Timeout = 30000; rq.ReadWriteTimeout = 30000; rq.AllowAutoRedirect = false; rq.UserAgent = "DeCheLAN";
                int start = Environment.TickCount;
                using (var rs = (HttpWebResponse)rq.GetResponse())
                using (Stream s = rs.GetResponseStream())
                using (var f = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    if (rs.StatusCode != HttpStatusCode.OK) return "answer " + (int)rs.StatusCode;
                    var buf = new byte[65536]; long all = 0; int n;
                    while ((n = s.Read(buf, 0, buf.Length)) > 0)
                    {
                        all += n; if (all > Size) return "longer than expected";
                        if (Environment.TickCount - start > 5 * 60000) return "slower than 5 minutes";
                        f.Write(buf, 0, n);
                    }
                    log("downloaded " + all + " bytes in " + (Environment.TickCount - start) / 1000 + " s");
                }
                return null;
            }
            catch (WebException e) { return e.Status + ": " + e.Message; }
            catch (IOException e) { return e.Message; }
        }

        internal static bool HashOk(string file) { using (var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read)) return HashOk(s); }
        static bool HashOk(Stream s)
        {
            if (s.Length != Size) return false;
            using (SHA256 h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(s)).Replace("-", "") == Sha256;
        }

        static int Msiexec(string args, Action<string> log)
        {
            using (Process p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe"), args) { UseShellExecute = false, CreateNoWindow = true }))
            {
                p.WaitForExit();                                                        // never cut off a running installation
                log("msiexec ended with " + p.ExitCode);
                return p.ExitCode;
            }
        }

        // ------------------------------------------------------------------ who sits at this PC (the elevated step may run as another account)
        [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool WTSQuerySessionInformationW(IntPtr server, int session, int what, out IntPtr buffer, out int bytes);
        [DllImport("wtsapi32.dll")]
        static extern void WTSFreeMemory(IntPtr p);
        static string SessionText(int what)
        {
            IntPtr p; int n;
            if (!WTSQuerySessionInformationW(IntPtr.Zero, Process.GetCurrentProcess().SessionId, what, out p, out n)) return null;
            try { return Marshal.PtrToStringUni(p); } finally { WTSFreeMemory(p); }
        }

        /// <summary>%LOCALAPPDATA% of the user who is logged on in this session; null = unknown.</summary>
        internal static string UserLocalFolder()
        {
            try
            {
                string name = SessionText(5), domain = SessionText(7);                  // WTSUserName, WTSDomainName
                if (string.IsNullOrEmpty(name)) return null;
                string sid = new NTAccount(domain, name).Translate(typeof(SecurityIdentifier)).Value;
                using (RegistryKey lm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey k = lm.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\" + sid))
                {
                    string home = k == null ? null : k.GetValue("ProfileImagePath") as string;
                    if (home == null) return null;
                    string local = Path.Combine(home, @"AppData\Local");
                    return Directory.Exists(local) ? local : null;
                }
            }
            catch (IdentityNotMappedException) { return null; }
            catch (SystemException) { return null; }
        }

        static string UserKeyFile()
        {
            string local = UserLocalFolder(); if (local == null) return null;
            string dir = Path.Combine(local, "DeCheLAN");
            if (Directory.Exists(dir) && (File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) return null;    // do not write through a link
            return Path.Combine(dir, "zt.key");
        }

        // ------------------------------------------------------------------ firewall
        /// <summary>Windows firewall on for private and public networks, or another firewall is registered in its place.</summary>
        public static bool FirewallOn()
        {
            try
            {
                object pol = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2", true));
                bool on = Get(pol, "FirewallEnabled", 2) && Get(pol, "FirewallEnabled", 4);
                if (on) return true;
                object pr = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwProducts", true));
                return Convert.ToInt32(pr.GetType().InvokeMember("Count", BindingFlags.GetProperty, null, pr, null)) > 0;
            }
            catch (Exception) { return false; }                                         // unknown counts as not protected
        }
        static bool Get(object o, string name, int arg) { return (bool)o.GetType().InvokeMember(name, BindingFlags.GetProperty, null, o, new object[] { arg }); }
    }
}
