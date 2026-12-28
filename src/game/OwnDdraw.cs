// OwnDdraw.cs : cnc-ddraw (MIT, github.com/FunkyFr3sh/cnc-ddraw) for PCs where the DirectDraw of Windows does not open the game.
// Not part of this program: fetched from the release of its author after the player said yes, one version, known by its hash. Nothing is written into game folders or Windows.
using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Security.Principal;

namespace DeCheLan.GameCtl
{
    public sealed class OwnDdraw : IDdrawFile
    {
        public const string Page = "https://github.com/FunkyFr3sh/cnc-ddraw/releases/tag/v7.1.0.0", Source = "https://github.com/FunkyFr3sh/cnc-ddraw/releases/download/v7.1.0.0/cnc-ddraw.zip";
        const string ZipSha = "0b13ab89a64c9918189b1dadd449ef6ed3cb3b7b19cabd96d8adbd95505bb908", DllSha = "85e0f7d530dfda134793a57cb3e76b0287dcc96892ee57162dd68f47283b03a9";
        const int ZipSize = 2688079, DllSize = 411648;

        readonly string _dir; readonly Action<string> _log;
        internal Func<Action<int>, byte[]> Fetch;       // tests put their own in
        internal Func<bool> Admin = IsAdmin;

        public OwnDdraw(string dir, Action<string> log) { _dir = dir; _log = log ?? delegate { }; Fetch = Download; }

        /// <summary>The folder of the user himself, not the one that roams.</summary>
        public static string UserDir { get { return Path.Combine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeCheLAN"), "ddraw"); } }

        public string Dir { get { return _dir; } }
        string FilePath { get { return Path.Combine(_dir, "ddraw.dll"); } }

        public string Problem()
        {
            try { using (Open()) return null; }
            catch (Exception e) { return e.Message; }
        }

        /// <summary>The checked file, held open so that nobody changes or replaces it until the game has loaded it. Throws when anything is not as it was installed.</summary>
        public FileStream Open()
        {
            if (Admin()) throw new InvalidOperationException("HLTPlay runs as administrator");        // a file that every program of the user can write must not get into a program with more rights
            if (!File.Exists(FilePath)) throw new FileNotFoundException("no file");
            if (Directory.GetFileSystemEntries(_dir).Length != 1) throw new InvalidOperationException("other files in the folder");      // the game looks for its other libraries there too
            FileStream f = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            try
            {
                if (f.Length != DllSize || Hash(f) != DllSha) throw new InvalidOperationException("not the checked file");
                return f;
            }
            catch (Exception) { f.Dispose(); throw; }
        }

        public string Install(Action<int> percent)
        {
            string byHand = " Trang của tác giả: " + Page;
            if (Admin()) return "HLTPlay đang chạy bằng quyền quản trị nên không cài cnc-ddraw. Hãy đóng HLTPlay, mở lại bình thường rồi thử lại.";
            byte[] zip;
            try { zip = Fetch(percent ?? delegate { }); }
            catch (Exception e) { _log("ddraw: download: " + e.Message); return "Không tải được cnc-ddraw. Kiểm tra mạng rồi thử lại sau." + byHand; }
            try
            {
                if (zip == null || zip.Length != ZipSize || Hash(new MemoryStream(zip)) != ZipSha) { _log("ddraw: not the released file, " + (zip == null ? 0 : zip.Length) + " bytes"); return "File tải về không đúng bản của tác giả nên HLTPlay đã bỏ, chưa cài gì."; }
                byte[] dll = FromZip(zip, "ddraw.dll", DllSize);
                if (dll == null || dll.Length != DllSize || Hash(new MemoryStream(dll)) != DllSha) { _log("ddraw: ddraw.dll in the zip is not the checked one"); return "File tải về không đúng bản của tác giả nên HLTPlay đã bỏ, chưa cài gì."; }
                Remove();
                Directory.CreateDirectory(_dir);
                string tmp = _dir.TrimEnd('\\') + ".new";
                File.WriteAllBytes(tmp, dll); File.Move(tmp, FilePath);
            }
            catch (Exception e) { _log("ddraw: " + e.Message); return "Không cất được cnc-ddraw vào máy: " + e.Message; }
            string bad = Problem();
            if (bad != null) { _log("ddraw: after installing: " + bad); return "cnc-ddraw vừa cài đã bị xoá hoặc bị đổi, có thể do phần mềm diệt virus. HLTPlay sẽ không dùng nó."; }
            _log("ddraw: installed in " + _dir);
            return null;
        }

        public void Remove()
        {
            if (File.Exists(FilePath)) File.Delete(FilePath);
            if (Directory.Exists(_dir) && Directory.GetFileSystemEntries(_dir).Length == 0) Directory.Delete(_dir);
        }

        // ------------------------------------------------------------------ download
        /// <summary>Where the answer sends us: only on to the file store of GitHub, only https. null = not followed.</summary>
        internal static Uri NextHop(Uri from, string location)
        {
            Uri to;
            if (string.IsNullOrEmpty(location) || !Uri.TryCreate(from, location, out to) || to.Scheme != "https" || !to.IsDefaultPort || to.UserInfo.Length > 0) return null;
            string h = to.Host.ToLowerInvariant();
            return h == "github.com" || h == "objects.githubusercontent.com" || h == "release-assets.githubusercontent.com" ? to : null;
        }

        static byte[] Download(Action<int> percent)
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;       // TLS 1.2
            Uri at = new Uri(Source); int start = Environment.TickCount;
            for (int hop = 0; hop <= 3; hop++)
            {
                HttpWebRequest q = (HttpWebRequest)WebRequest.Create(at);
                q.Timeout = 15000; q.ReadWriteTimeout = 20000; q.AllowAutoRedirect = false; q.UserAgent = "HLTPlay";
                using (HttpWebResponse r = (HttpWebResponse)q.GetResponse())
                {
                    int code = (int)r.StatusCode;
                    if (code >= 300 && code < 400)
                    {
                        at = NextHop(at, r.Headers["Location"]);
                        if (at == null) throw new WebException("sent to a place that is not GitHub");
                        continue;
                    }
                    if (code != 200) throw new WebException("answer " + code);
                    using (Stream s = r.GetResponseStream())
                    {
                        byte[] all = new byte[ZipSize]; int n = 0, k;
                        while (n < all.Length && (k = s.Read(all, n, all.Length - n)) > 0)
                        {
                            n += k; percent((int)(n * 100L / all.Length));
                            if (Environment.TickCount - start > 5 * 60000) throw new WebException("slower than 5 minutes");
                        }
                        if (n < all.Length) throw new WebException("ended after " + n + " bytes");
                        if (s.ReadByte() >= 0) throw new WebException("longer than expected");
                        return all;
                    }
                }
            }
            throw new WebException("sent on too often");
        }

        // ------------------------------------------------------------------ zip: one entry by its exact name; names never become paths
        internal static byte[] FromZip(byte[] z, string name, int max)
        {
            int e = -1; for (int i = z.Length - 22; i >= 0 && i > z.Length - 66000; i--) if (BitConverter.ToUInt32(z, i) == 0x06054b50) { e = i; break; }
            if (e < 0) return null;
            int count = BitConverter.ToUInt16(z, e + 10), at = BitConverter.ToInt32(z, e + 16);
            for (int i = 0; i < count; i++)
            {
                if (at < 0 || at + 46 > z.Length || BitConverter.ToUInt32(z, at) != 0x02014b50) return null;
                int method = BitConverter.ToUInt16(z, at + 10), packed = BitConverter.ToInt32(z, at + 20), size = BitConverter.ToInt32(z, at + 24), nl = BitConverter.ToUInt16(z, at + 28), head = BitConverter.ToInt32(z, at + 42);
                if (at + 46 + nl > z.Length) return null;
                if (System.Text.Encoding.ASCII.GetString(z, at + 46, nl) == name)
                {
                    if (size < 0 || size > max || packed < 0 || head < 0 || head + 30 > z.Length || (method != 8 && method != 0)) return null;
                    int from = head + 30 + BitConverter.ToUInt16(z, head + 26) + BitConverter.ToUInt16(z, head + 28);
                    if (from + (long)packed > z.Length) return null;
                    byte[] b = new byte[size]; int n = 0, k;
                    using (MemoryStream m = new MemoryStream(z, from, packed))
                    using (Stream s = method == 8 ? (Stream)new DeflateStream(m, CompressionMode.Decompress) : m)
                    { while (n < size && (k = s.Read(b, n, size - n)) > 0) n += k; if (n < size || s.ReadByte() >= 0) return null; }
                    return b;
                }
                at += 46 + nl + BitConverter.ToUInt16(z, at + 30) + BitConverter.ToUInt16(z, at + 32);
            }
            return null;
        }

        static string Hash(Stream s) { using (SHA256 h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(s)).Replace("-", "").ToLowerInvariant(); }

        static bool IsAdmin()
        {
            try { using (WindowsIdentity id = WindowsIdentity.GetCurrent()) return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator); }
            catch (Exception) { return true; }
        }
    }
}
