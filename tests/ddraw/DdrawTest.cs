// DdrawTest.cs : the download of cnc-ddraw. Without arguments nothing is fetched; "net" fetches the real file from its author; a path = the released zip, for the checks that need it.
using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using DeCheLan.GameCtl;

static class DdrawTest
{
    static int _ok, _bad;
    static void Check(bool c, string what) { if (c) _ok++; else { _bad++; Console.WriteLine("  FAILED: " + what); } }

    static byte[] Zip(string name, byte[] data, int saySize)
    {
        MemoryStream p = new MemoryStream(); using (DeflateStream d = new DeflateStream(p, CompressionMode.Compress, true)) d.Write(data, 0, data.Length);
        byte[] c = p.ToArray(), n = Encoding.ASCII.GetBytes(name); MemoryStream m = new MemoryStream(); BinaryWriter w = new BinaryWriter(m);
        w.Write(0x04034b50); w.Write(new byte[4]); w.Write((short)8); w.Write(new byte[8]); w.Write(c.Length); w.Write(saySize); w.Write((short)n.Length); w.Write((short)0); w.Write(n); w.Write(c);
        int cd = (int)m.Position; w.Write(0x02014b50); w.Write(new byte[6]); w.Write((short)8); w.Write(new byte[8]); w.Write(c.Length); w.Write(saySize); w.Write((short)n.Length); w.Write(new byte[12]); w.Write(0); w.Write(n);
        int end = (int)m.Position; w.Write(0x06054b50); w.Write(new byte[4]); w.Write((short)1); w.Write((short)1); w.Write(end - cd); w.Write(cd); w.Write((short)0);
        return m.ToArray();
    }

    static int Main(string[] a)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        Uri g = new Uri(OwnDdraw.Source);
        Check(OwnDdraw.NextHop(g, "https://release-assets.githubusercontent.com/x?y=1") != null, "file store of GitHub");
        foreach (string bad in new string[] { null, "", "http://github.com/x", "https://github.com.evil.example/x", "https://evil.example/github.com", "https://github.com:8443/x", "https://a@github.com/x", "file:///c:/x", "//evil.example/x" })
            Check(OwnDdraw.NextHop(g, bad) == null, "must not follow " + bad);

        byte[] some = Encoding.ASCII.GetBytes("some bytes some bytes some bytes");
        Check(OwnDdraw.FromZip(Zip("ddraw.dll", some, some.Length), "ddraw.dll", 100) != null, "small zip");
        Check(OwnDdraw.FromZip(Zip("..\\ddraw.dll", some, some.Length), "ddraw.dll", 100) == null, "name with a path");
        Check(OwnDdraw.FromZip(Zip("ddraw.dll", some, some.Length), "ddraw.dll", 10) == null, "larger than allowed");
        Check(OwnDdraw.FromZip(Zip("ddraw.dll", some, 5), "ddraw.dll", 100) == null, "longer than it says");
        Check(OwnDdraw.FromZip(new byte[10], "ddraw.dll", 100) == null && OwnDdraw.FromZip(new byte[500], "ddraw.dll", 100) == null, "no zip");

        string top = Path.Combine(Path.GetTempPath(), "hltplay thử Đế Chế " + Guid.NewGuid().ToString("N").Substring(0, 6)), dir = Path.Combine(top, "ddraw");
        Directory.CreateDirectory(top);
        try
        {
            OwnDdraw d = new OwnDdraw(dir, Console.WriteLine); d.Admin = delegate { return false; };
            Check(d.Problem() != null, "nothing there yet");
            d.Fetch = delegate { throw new System.Net.WebException("offline"); }; string r = d.Install(null); Check(r != null && r.Contains(OwnDdraw.Page) && !Directory.Exists(dir), "offline: " + r);
            d.Fetch = delegate { return Zip("ddraw.dll", some, some.Length); }; Check(d.Install(null) != null && !Directory.Exists(dir), "another zip");
            byte[] zip = a.Length > 0 && a[0] != "net" ? File.ReadAllBytes(a[0]) : null;
            if (a.Length > 0 && a[0] == "net")
            {
                OwnDdraw n = new OwnDdraw(dir, Console.WriteLine); n.Admin = d.Admin; int last = 0; string bad = n.Install(delegate(int p) { last = p; });
                Check(bad == null && last == 100, "from its author: " + bad); n.Remove(); Check(!Directory.Exists(dir), "removed");
            }
            if (zip != null)
            {
                d.Fetch = delegate { return zip; };
                Check(d.Install(null) == null && d.Problem() == null && Directory.GetFiles(top, "*", SearchOption.AllDirectories).Length == 1, "installed, one file");
                string f = Path.Combine(dir, "ddraw.dll");
                using (d.Open())
                {
                    bool w = false, del = false;
                    try { File.OpenWrite(f).Dispose(); w = true; } catch (IOException) { }
                    try { File.Delete(f); del = true; } catch (IOException) { }
                    Check(!w && !del, "nobody changes it while the game is started");
                }
                File.WriteAllText(Path.Combine(dir, "dsound.dll"), "x"); Check(d.Problem() != null, "another library beside it"); File.Delete(Path.Combine(dir, "dsound.dll"));
                byte[] b = File.ReadAllBytes(f); b[5000] ^= 1; File.WriteAllBytes(f, b); Check(d.Problem() != null, "one bit changed");
                Check(d.Install(null) == null && d.Problem() == null, "installed once more over it");
                File.Delete(f); Check(d.Problem() != null, "file taken away");
                Check(d.Install(null) == null, "again"); d.Admin = delegate { return true; }; Check(d.Problem() != null && d.Install(null) != null, "not as administrator");
                d.Remove(); Check(!Directory.Exists(dir), "removed");
                zip[1000000] ^= 1; d.Admin = delegate { return false; }; Check(d.Install(null) != null && !Directory.Exists(dir), "one bit of the zip changed");
            }
        }
        finally { Directory.Delete(top, true); }
        Console.WriteLine(_bad == 0 ? "ALL OK: " + _ok : "FAILED " + _bad + ", ok " + _ok);
        return _bad;
    }
}
