// PlayerKey.cs : the player code that never changes. A key pair made once, kept in <profile>\player.key; the code is a hash of the public half, so nobody
// else can claim it. Used for the match history and for the page of the group (docs/FACTS.md "Match history and the page of the group"). To take it to another PC: copy that file.
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace DeCheLan
{
    public sealed class PlayerKey
    {
        public string Id, N, E;                         // 32 hex digits; the public half as base64url
        string _xml;

        /// <summary>Reads the key or makes one. Null when neither works: the program goes on without a code.</summary>
        public static PlayerKey Load(string dir, Action<string> log)
        {
            if (dir == null) return null;
            string file = Path.Combine(dir, "player.key");
            try
            {
                if (File.Exists(file))
                {
                    PlayerKey k = From(File.ReadAllText(file, Encoding.ASCII));
                    if (k != null) return k;
                    string bad = file + "." + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".bad";
                    File.Move(file, bad); log("player key: unreadable, kept as " + bad);
                }
                using (RSACryptoServiceProvider rsa = new RSACryptoServiceProvider(2048, new CspParameters(24)))
                {
                    rsa.PersistKeyInCsp = false;
                    string xml = rsa.ToXmlString(true);
                    Directory.CreateDirectory(dir);
                    File.WriteAllText(file + ".tmp", xml, Encoding.ASCII); File.Move(file + ".tmp", file);
                    log("player key: made");
                    return From(xml);
                }
            }
            catch (Exception e) { log("player key: " + e.Message); return null; }
        }

        static PlayerKey From(string xml)
        {
            try
            {
                using (RSACryptoServiceProvider rsa = new RSACryptoServiceProvider(new CspParameters(24)))
                {
                    rsa.PersistKeyInCsp = false;
                    rsa.FromXmlString(xml);
                    if (rsa.PublicOnly) return null;
                    RSAParameters p = rsa.ExportParameters(false);
                    PlayerKey k = new PlayerKey { _xml = xml, N = Url(p.Modulus), E = Url(p.Exponent) };
                    using (SHA256 h = SHA256.Create()) k.Id = Hex(h.ComputeHash(Encoding.ASCII.GetBytes(k.N + "." + k.E))).Substring(0, 32);
                    return k;
                }
            }
            catch (Exception) { return null; }
        }

        public string Sign(string text)
        {
            using (RSACryptoServiceProvider rsa = new RSACryptoServiceProvider(new CspParameters(24)))
            {
                rsa.PersistKeyInCsp = false;
                rsa.FromXmlString(_xml);
                return Convert.ToBase64String(rsa.SignData(Encoding.UTF8.GetBytes(text), "SHA256"));
            }
        }

        static string Url(byte[] b) { return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }
        public static string Hex(byte[] b) { return BitConverter.ToString(b).Replace("-", "").ToLowerInvariant(); }
    }
}
