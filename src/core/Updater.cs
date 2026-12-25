// Updater.cs : asks https://hieulaptop.host/aoe/version.json for a newer DeCheLAN.exe and replaces the running one.
// The answer is signed (RSA 3072, SHA-256) with a key that only the publisher's PC has; the public half is below. So whoever
// controls the web server or the line still cannot make the clients run a foreign program, and an old answer cannot take them back.
// tools\release.ps1 is the other half.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace DeCheLan
{
    public sealed class UpdateInfo { public string Version, Url, Sha256, Notes; public long Size; }

    public interface IUpdater
    {
        UpdateInfo Check(out string error);                         // null and no error = this is the newest
        string Install(UpdateInfo u, Action<int> percent);          // null = the new version was started
    }

    public sealed class Updater : IUpdater
    {
        public const string Page = "https://hieulaptop.host/aoe/";
        const string PublicKey = "<RSAKeyValue><Modulus>58ojereNZ4erhju2xRVzYK3lVP/Tz12QIm+71gtaCaURa6ZJ+bBd3Jar7D9ZyabZwQU4N04lb2VmqZ/raV7y95Fasotnq3oAERHOJdu04eDba7Y7PdXe5fb+M5MVYxt0EVtWBPxxzXiVKu6apVvnc1AIUqZLlmUXd5bfg2LL1gZ7b0UlvEvGt/Qah9S/ecgGkSbVLpsl++DKcG+k/tuI9LikadN5aKkwp+UsWhUN5vcDOCpp+vPD9jamlHje5edP7Jsk6hfubDTcR3n1lpdu2qJ4FNV32PwCyHiNfVbgkBVOhelKrVqcIgNBR3TSO4VLpkk3QUsAZ3my8MR5uth6Xsj4M/tF4ooHo1Q/OxeHooiRyPzFyG1WZIOiKV7JlI0DHLDMCcTSdPIg+WBcf+0u2uPvPDHrBmR+x7i9iFOJeBIm10rfqsuTbDCkVAN2i1LVIV5+4MYYLucZ7wimXuOXWuYa2vAvl1nsVP93PUmSjJq8QXJzWNxi2DN8U10t8965</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";
        const long MaxSize = 100L * 1024 * 1024;
        readonly string _exe, _restartArgs, _base;
        readonly Action<string> _log;

        /// <param name="testBase">null, or "http://127.0.0.1:port/" for a test; the signature is asked for all the same</param>
        public Updater(string restartArgs, string testBase, Action<string> log)
        {
            _exe = Assembly.GetEntryAssembly().Location; _restartArgs = restartArgs; _log = log;
            _base = testBase != null && testBase.StartsWith("http://127.0.0.1:", StringComparison.Ordinal) ? testBase : Page;
        }

        public static Version Own { get { return Assembly.GetExecutingAssembly().GetName().Version; } }

        public UpdateInfo Check(out string error)
        {
            error = null;
            try
            {
                string json;
                using (HttpWebResponse r = Get(_base + "version.json?t=" + DateTime.UtcNow.Ticks))
                using (Stream s = r.GetResponseStream())
                {
                    byte[] b = new byte[65536]; int all = 0, n;
                    while (all < b.Length && (n = s.Read(b, all, b.Length - all)) > 0) all += n;
                    json = Encoding.UTF8.GetString(b, 0, all);
                }
                Dictionary<string, object> d = CoreJson.Parse(json) as Dictionary<string, object>;
                if (d == null) { error = "version.json is no object"; return null; }
                UpdateInfo u = new UpdateInfo { Version = Str(d, "version"), Url = Str(d, "url"), Sha256 = Str(d, "sha256"), Notes = Str(d, "notes") };
                if (!long.TryParse(Str(d, "size"), out u.Size) || u.Size < 1000 || u.Size > MaxSize) { error = "bad size"; return null; }
                if (!Signed(Signable(u), Str(d, "sig"))) { error = "the signature does not fit, answer ignored"; return null; }
                Version v;
                if (!Version.TryParse(u.Version, out v)) { error = "bad version"; return null; }
                return Norm(v) > Norm(Own) ? u : null;
            }
            catch (Exception e) { error = "check: " + e.Message; return null; }
        }

        static Version Norm(Version v) { return new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision)); }
        static string Str(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : ""; }
        public static string Signable(UpdateInfo u) { return "DeCheLAN\n" + u.Version + "\n" + u.Url + "\n" + u.Size + "\n" + u.Sha256 + "\n" + u.Notes; }

        public static bool Signed(string text, string sig)
        {
            try
            {
                using (RSACryptoServiceProvider rsa = new RSACryptoServiceProvider(new CspParameters(24)))
                {
                    rsa.PersistKeyInCsp = false;
                    rsa.FromXmlString(PublicKey);
                    return rsa.VerifyData(Encoding.UTF8.GetBytes(text), "SHA256", Convert.FromBase64String(sig));
                }
            }
            catch (Exception) { return false; }
        }

        static HttpWebResponse Get(string url)
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;       // TLS 1.2
            HttpWebRequest q = (HttpWebRequest)WebRequest.Create(url);
            q.Timeout = 12000; q.ReadWriteTimeout = 20000; q.AllowAutoRedirect = false; q.UserAgent = "DeCheLAN/" + Own;
            q.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
            HttpWebResponse r = (HttpWebResponse)q.GetResponse();
            if (r.StatusCode != HttpStatusCode.OK) { r.Close(); throw new WebException("answer " + (int)r.StatusCode); }
            return r;
        }

        public string Install(UpdateInfo u, Action<int> percent)
        {
            string fresh = _exe + ".new", old = _exe + ".old";
            try
            {
                // only a file name comes from the answer: the place is always ours
                if (u.Url.Length == 0 || u.Url.IndexOfAny(new char[] { '/', '\\', ':', '?', '%' }) >= 0) return "Thông tin bản mới không đúng, chưa cập nhật.";
                using (HttpWebResponse r = Get(_base + u.Url))
                using (Stream s = r.GetResponseStream())
                using (FileStream f = new FileStream(fresh, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    byte[] b = new byte[65536]; long all = 0; int n;
                    while ((n = s.Read(b, 0, b.Length)) > 0)
                    {
                        all += n;
                        if (all > u.Size) break;
                        f.Write(b, 0, n);
                        percent((int)(all * 100 / u.Size));
                    }
                }
                using (FileStream f = File.OpenRead(fresh))
                using (SHA256 h = SHA256.Create())
                    if (f.Length != u.Size || !string.Equals(BitConverter.ToString(h.ComputeHash(f)).Replace("-", ""), u.Sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        f.Close(); File.Delete(fresh);
                        return "File tải về không đúng bản đã phát hành nên không dùng. Hãy bấm cập nhật lại.";
                    }
            }
            catch (UnauthorizedAccessException) { return "Thư mục chứa " + Path.GetFileName(_exe) + " không cho ghi. Hãy chuyển file ra chỗ khác, ví dụ Desktop, mở lại rồi cập nhật."; }
            catch (Exception e)
            {
                _log("update: download " + e.Message);
                try { File.Delete(fresh); } catch (Exception) { }
                return "Không tải được bản mới (" + e.Message + "). Kiểm tra Internet rồi bấm lại.";
            }
            try
            {
                if (File.Exists(old)) File.Delete(old);
                File.Move(_exe, old);                               // Windows lets a running exe be renamed
                try { File.Move(fresh, _exe); }
                catch (Exception) { File.Move(old, _exe); throw; }
                try { using (Process p = Process.Start(new ProcessStartInfo(_exe, "--updated " + Process.GetCurrentProcess().Id + _restartArgs) { UseShellExecute = true })) { } }
                catch (Exception) { File.Delete(_exe); File.Move(old, _exe); throw; }
                return null;
            }
            catch (Exception e)
            {
                _log("update: replace " + e);
                return "Tải xong nhưng không thay được file cũ (" + e.Message + "). Phần mềm diệt virus có thể đang giữ file; hãy thử lại hoặc tải ở " + Page;
            }
        }

        /// <summary>First thing after an update: wait until the old one is gone. Every start: remove its file.</summary>
        public static void AfterStart(int oldPid)
        {
            if (oldPid > 0) { try { using (Process p = Process.GetProcessById(oldPid)) p.WaitForExit(20000); } catch (Exception) { } }
            string old = Assembly.GetEntryAssembly().Location + ".old";
            for (int i = 0; i < 10 && File.Exists(old); i++) { try { File.Delete(old); } catch (Exception) { if (oldPid == 0) break; Thread.Sleep(200); } }
        }
    }
}
