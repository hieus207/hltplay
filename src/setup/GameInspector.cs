// GameInspector.cs : recognises the game exes of a folder by their bytes. Reads only, never writes.
// How it decides (all addresses are virtual addresses of the exe, mapped to file offsets through the section table):
//   usable   : the bytes at the four patch places of docs/FACTS.md section 5 are the expected ones
//   kind     : the window class text at 0x55a7e8 : "Age of Empires HD" = HD, "Age of Empires Expansion" = R2R
//   data file: zero-terminated text at 0x55a7b8, its SHA-1 gives the group
//   widths   : the function at 0x416d60 reads "Screen Size" from the registry and compares it with three constants:
//              cmp eax,MID (0x416d96: 3D imm32), cmp eax,SMALL (0x416d9f: 3D imm32), mov ecx,LARGE (0x416dde: B9 imm32).
//              These three immediates are the supported widths (HD 0.5 patches exactly these places; found by
//              comparing the four exes of patch\ with each other and with the R2R exe).
// C# 5 only.
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace DeCheLan
{
    internal sealed class SetupPe
    {
        public struct Section { public uint Va, VSize, RawPtr, RawSize; }
        public uint ImageBase;
        public int Machine;
        public List<Section> Sections = new List<Section>();

        /// <summary>Parses the headers. header = the first bytes of the file (4 KB are enough). Null when this is no 32-bit program.</summary>
        public static SetupPe Parse(byte[] b, int len, out string why)
        {
            why = null;
            if (b == null || len < 0x40 || b[0] != 'M' || b[1] != 'Z') { why = "không phải file chương trình"; return null; }
            long peOff = BitConverter.ToUInt32(b, 0x3c);
            if (peOff < 0x40 || peOff + 24 + 96 > len) { why = "phần đầu file bị cắt cụt"; return null; }
            int o = (int)peOff;
            if (b[o] != 'P' || b[o + 1] != 'E' || b[o + 2] != 0 || b[o + 3] != 0) { why = "không phải file chương trình Windows"; return null; }
            var pe = new SetupPe();
            pe.Machine = BitConverter.ToUInt16(b, o + 4);
            int nSec = BitConverter.ToUInt16(b, o + 6);
            int optSize = BitConverter.ToUInt16(b, o + 20);
            int opt = o + 24;
            if (BitConverter.ToUInt16(b, opt) != 0x10b) { why = "không phải chương trình 32-bit"; return null; }
            pe.ImageBase = BitConverter.ToUInt32(b, opt + 28);
            long sec = (long)opt + optSize;
            if (nSec < 1 || nSec > 96 || sec + 40L * nSec > len) { why = "phần đầu file bị cắt cụt"; return null; }
            for (int i = 0; i < nSec; i++)
            {
                int so = (int)sec + 40 * i;
                Section s;
                s.VSize = BitConverter.ToUInt32(b, so + 8);
                s.Va = BitConverter.ToUInt32(b, so + 12);
                s.RawSize = BitConverter.ToUInt32(b, so + 16);
                s.RawPtr = BitConverter.ToUInt32(b, so + 20);
                pe.Sections.Add(s);
            }
            return pe;
        }

        /// <summary>File offset of a virtual address, -1 when no section holds it on disk.</summary>
        public long Offset(uint va)
        {
            if (va < ImageBase) return -1;
            uint rva = va - ImageBase;
            foreach (Section s in Sections)
            {
                if (rva >= s.Va && (ulong)rva < (ulong)s.Va + s.RawSize) return (long)s.RawPtr + (rva - s.Va);
            }
            return -1;
        }
    }

    internal sealed class SetupExeFacts
    {
        public string Path;
        public bool Usable;
        public string Why;                  // Vietnamese, short; null when usable
        public bool IsGameProgram;          // looked like our game at least by its headers
        public GameKind Kind;
        public string DataFile;
        public int[] Widths = new int[0];
        public string ContentKey;           // equal for copies that run the same (same section bytes)
        public string FileSha1;
    }

    internal static class GameInspector
    {
        public const uint VaDataFile = 0x55a7b8, VaWindowClass = 0x55a7e8;
        public const uint VaWidthSmall = 0x416da0, VaWidthMid = 0x416d97, VaWidthLarge = 0x416ddf;
        const long MaxExeBytes = 16 * 1024 * 1024;

        struct Place { public uint Va; public byte[] Bytes; public Place(uint va, params byte[] bytes) { Va = va; Bytes = bytes; } }

        static readonly Place[] PatchPlaces =
        {
            new Place(0x54fa4c, 0x80, 0x03, 0x52, 0x00),                 // world update slot
            new Place(0x504f1e, 0xE8, 0x4D, 0xCB, 0xFF, 0xFF),           // call 0x501a70
            new Place(0x54f700, 0xB0, 0x1A, 0x50, 0x00),                 // get-text slot
            new Place(0x48d9a8, 0x8B, 0x0D, 0x88, 0x5E, 0x58, 0x00)      // settings list in the lobby
        };

        static readonly Dictionary<string, string> KnownGroups = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "134f44ed1173d15815a233f149c317d7a9e5993a", "n" },         // HD data\empires.dat
            { "54cb57da5dc158e3093fe8fbea9b3a8dd673521a", "n" },         // R2R data2\empires.dat
            { "76d8d8739d502d6cd74435d99581d534c56ecdf1", "a" },         // GPlay HD empireshda.dat
            { "244695fbf2097cb0e15051014e5922ab0b9ba974", "a" },         // GPlay R2R empiresr2ra.dat
            { "19ba1d0cc172bdbacca0fa1c0cfaa9547eed34a8", "r" }          // Choson.aio, both versions
        };

        public static string GroupOfHash(string sha1)
        {
            if (string.IsNullOrEmpty(sha1) || sha1.Length < 8) return null;
            string g;
            if (KnownGroups.TryGetValue(sha1, out g)) return g;
            return "x:" + sha1.Substring(0, 8).ToLowerInvariant();
        }

        // ------------------------------------------------------------------ one exe
        static bool BytesAt(byte[] b, SetupPe pe, uint va, byte[] expect)
        {
            long o = pe.Offset(va);
            if (o < 0 || o + expect.Length > b.Length) return false;
            for (int i = 0; i < expect.Length; i++) if (b[o + i] != expect[i]) return false;
            return true;
        }

        static string AsciiZ(byte[] b, SetupPe pe, uint va, int max)
        {
            long o = pe.Offset(va);
            if (o < 0 || o >= b.Length) return null;
            var sb = new StringBuilder();
            for (long i = o; i < b.Length && sb.Length <= max; i++)
            {
                byte c = b[i];
                if (c == 0) return sb.ToString();
                if (c < 0x20 || c > 0x7e) return null;
                sb.Append((char)c);
            }
            return null;                                              // no end found: not a text
        }

        static int Imm32After(byte[] b, SetupPe pe, uint va, byte opcode)
        {
            long o = pe.Offset(va);
            if (o < 1 || o + 4 > b.Length) return 0;
            if (b[o - 1] != opcode) return 0;
            uint v = BitConverter.ToUInt32(b, (int)o);
            return v >= 320 && v <= 16384 ? (int)v : 0;
        }

        /// <summary>Looks at the bytes of one exe. Never throws.</summary>
        public static SetupExeFacts InspectExe(string path, byte[] b)
        {
            var f = new SetupExeFacts();
            f.Path = path;
            try
            {
                if (b == null) { f.Why = "Windows không cho đọc file"; return f; }
                string why;
                SetupPe pe = SetupPe.Parse(b, b.Length, out why);
                if (pe == null) { f.Why = why; return f; }
                if (pe.Machine != 0x14c) { f.Why = "không phải chương trình 32-bit"; return f; }
                // a file that ends before its last section is a broken copy or download
                long needed = 0;
                foreach (SetupPe.Section s in pe.Sections) needed = Math.Max(needed, (long)s.RawPtr + s.RawSize);
                bool cut = needed > b.Length;

                int good = 0;
                foreach (Place p in PatchPlaces) if (BytesAt(b, pe, p.Va, p.Bytes)) good++;
                string data = AsciiZ(b, pe, VaDataFile, 80);
                string cls = AsciiZ(b, pe, VaWindowClass, 80);
                f.IsGameProgram = good > 0 || (cls != null && cls.StartsWith("Age of Empires", StringComparison.Ordinal));
                if (cut) { f.Why = "file bị cắt cụt (thiếu " + Text.SizeText(needed - b.Length) + "), hãy chép hoặc cài lại game"; return f; }
                if (good != PatchPlaces.Length)
                {
                    f.Why = good == 0 ? "không phải bản Rise of Rome 1.0 / HD 0.5 mà chương trình hỗ trợ" : "bản game đã bị sửa khác đi ở chỗ chương trình cần dùng";
                    return f;
                }
                if (string.IsNullOrEmpty(data) || data.IndexOf("..", StringComparison.Ordinal) >= 0 || data.IndexOf(':') >= 0 || data.StartsWith("\\", StringComparison.Ordinal) || data.StartsWith("/", StringComparison.Ordinal))
                {
                    f.Why = "không đọc được tên file dữ liệu trong file chạy";
                    return f;
                }
                f.DataFile = data;
                if (cls == "Age of Empires HD") f.Kind = GameKind.HD;
                else if (cls == "Age of Empires Expansion") f.Kind = GameKind.R2R;

                var w = new List<int>();
                int small = Imm32After(b, pe, VaWidthSmall, 0x3D), mid = Imm32After(b, pe, VaWidthMid, 0x3D), large = Imm32After(b, pe, VaWidthLarge, 0xB9);
                foreach (int x in new[] { small, mid, large }) if (x > 0 && !w.Contains(x)) w.Add(x);
                w.Sort();
                f.Widths = w.ToArray();
                if (f.Kind == GameKind.Unknown && w.Count > 0) f.Kind = w[w.Count - 1] <= 1024 ? GameKind.R2R : GameKind.HD;

                using (SHA1 sha = SHA1.Create())
                {
                    f.FileSha1 = Text.Hex(sha.ComputeHash(b));
                }
                // key for "runs the same": all section bytes. A copy that only got a digital signature appended, or another
                // header checksum, has the same key.
                using (SHA1 sha = SHA1.Create())
                {
                    foreach (SetupPe.Section s in pe.Sections)
                    {
                        byte[] head = BitConverter.GetBytes(s.Va);
                        sha.TransformBlock(head, 0, 4, null, 0);
                        if (s.RawSize > 0) sha.TransformBlock(b, (int)s.RawPtr, (int)s.RawSize, null, 0);
                    }
                    sha.TransformFinalBlock(new byte[0], 0, 0);
                    f.ContentKey = Text.Hex(sha.Hash);
                }
                f.Usable = true;
                return f;
            }
            catch (Exception e)
            {
                f.Usable = false;
                f.Why = "không đọc được file (" + e.GetType().Name + ")";
                return f;
            }
        }

        /// <summary>Fast test with a few small reads: do the patch places of this exe hold the expected bytes?</summary>
        public static bool QuickUsable(string exePath)
        {
            try
            {
                using (var fs = new FileStream(exePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    var head = new byte[4096];
                    int n = fs.Read(head, 0, head.Length);
                    string why;
                    SetupPe pe = SetupPe.Parse(head, n, out why);
                    if (pe == null || pe.Machine != 0x14c) return false;
                    var buf = new byte[8];
                    foreach (Place p in PatchPlaces)
                    {
                        long o = pe.Offset(p.Va);
                        if (o < 0 || o + p.Bytes.Length > fs.Length) return false;
                        fs.Position = o;
                        if (fs.Read(buf, 0, p.Bytes.Length) != p.Bytes.Length) return false;
                        for (int i = 0; i < p.Bytes.Length; i++) if (buf[i] != p.Bytes[i]) return false;
                    }
                    return true;
                }
            }
            catch (Exception) { return false; }
        }

        /// <summary>
        /// Does this exe still ask the registry for the CD (HKLM ...\Games\Age of Empires\1.00\CDPath)? The check function at
        /// 0x419c00 starts with "jne +0x12" at 0x419c17 in the classic exe; HD 0.5 has "jne +0" there, which switches it off.
        /// Read from the code only , not proven by a run.
        /// </summary>
        public static bool CdCheckActive(string exePath)
        {
            try
            {
                using (var fs = new FileStream(exePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    var head = new byte[4096];
                    int n = fs.Read(head, 0, head.Length);
                    string why;
                    SetupPe pe = SetupPe.Parse(head, n, out why);
                    if (pe == null) return false;
                    long o = pe.Offset(0x419c17);
                    if (o < 0 || o + 2 > fs.Length) return false;
                    fs.Position = o;
                    return fs.ReadByte() == 0x75 && fs.ReadByte() == 0x12;
                }
            }
            catch (Exception) { return false; }
        }

        // ------------------------------------------------------------------ folders
        static string[] GameExes(string dir)
        {
            // names differ between sources: EMPIRESX.EXE, EMPIRESX_HD.EXE, EMPIRESX_HDR.EXE, Empiresx_n.exe, Empiresx_r.exe, patch\EMPIRESX1.EXE ...
            // empires.exe (without x) is the game without the expansion (or, in HD 0.5, a differently patched program): never used.
            string[] f = Directory.GetFiles(dir, "empiresx*.exe");
            var l = new List<string>();
            foreach (string p in f)
            {
                string name = System.IO.Path.GetFileName(p);
                if (name.StartsWith("empiresx", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) l.Add(p);
            }
            return l.ToArray();
        }

        /// <summary>A game folder has a game exe and the data folders next to it. May throw on folders that cannot be read.</summary>
        public static bool LooksLikeGameRoot(string dir)
        {
            if (!Directory.Exists(dir)) return false;
            if (!Directory.Exists(System.IO.Path.Combine(dir, "data")) && !Directory.Exists(System.IO.Path.Combine(dir, "data2"))) return false;
            return GameExes(dir).Length > 0;
        }

        static bool LooksLikeGameRootSafe(string dir)
        {
            try { return LooksLikeGameRoot(dir); }
            catch (Exception) { return false; }
        }

        /// <summary>True when the folder has a game exe whose patch places are right (cheap: a few small reads per exe).</summary>
        public static bool QuickUsableFolder(string dir)
        {
            try
            {
                if (!LooksLikeGameRoot(dir)) return false;
                foreach (string exe in GameExes(dir)) if (QuickUsable(exe)) return true;
            }
            catch (Exception) { }
            return false;
        }

        /// <summary>The user may have picked the game folder itself, one of its sub-folders, or a folder above it.</summary>
        static List<string> ResolveRoots(string dir, out string problem)
        {
            problem = null;
            var roots = new List<string>();
            bool denied = false;
            try
            {
                if (LooksLikeGameRoot(dir)) { roots.Add(dir); return roots; }
            }
            catch (UnauthorizedAccessException) { denied = true; }
            catch (IOException) { denied = true; }

            // upwards: ...\savegame, ...\data\htm, ...\patch
            try
            {
                DirectoryInfo up = Directory.GetParent(dir);
                for (int i = 0; i < 2 && up != null; i++)
                {
                    if (LooksLikeGameRootSafe(up.FullName)) { roots.Add(up.FullName); return roots; }
                    up = up.Parent;
                }
            }
            catch (Exception) { }
            if (denied)
            {
                problem = "Windows không cho chương trình đọc thư mục này: " + dir + ". Hãy chọn thư mục khác, hoặc chép game ra một thư mục bình thường (ví dụ D:\\Game) rồi chọn lại.";
                return roots;
            }

            // downwards, two levels: ...\XArena, ...\XArena\Game, D:\Games
            try
            {
                int seen = 0;
                foreach (string d1 in Directory.GetDirectories(dir))
                {
                    if (++seen > 300) break;
                    if (LooksLikeGameRootSafe(d1)) { roots.Add(d1); continue; }
                    try
                    {
                        foreach (string d2 in Directory.GetDirectories(d1))
                        {
                            if (++seen > 300) break;
                            if (LooksLikeGameRootSafe(d2)) roots.Add(d2);
                        }
                    }
                    catch (Exception) { }
                }
            }
            catch (UnauthorizedAccessException)
            {
                problem = "Windows không cho chương trình đọc thư mục này: " + dir + ". Hãy chọn thư mục khác, hoặc chép game ra một thư mục bình thường (ví dụ D:\\Game) rồi chọn lại.";
            }
            catch (Exception) { }
            return roots;
        }

        sealed class CacheEntry { public string Signature; public GameInstall Install; public List<string> Notes; }
        static readonly Dictionary<string, CacheEntry> Cache = new Dictionary<string, CacheEntry>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, string> HashCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        static readonly object Gate = new object();

        static string Stamp(string file)
        {
            try
            {
                var fi = new FileInfo(file);
                if (!fi.Exists) return file + "|-";
                return file + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks;
            }
            catch (Exception) { return file + "|?"; }
        }

        /// <summary>SHA-1 of a file, remembered by path, size and time. Null when it cannot be read.</summary>
        static string FileHash(string path)
        {
            string stamp = Stamp(path);
            lock (Gate)
            {
                string h;
                if (HashCache.TryGetValue(stamp, out h)) return h;
            }
            byte[] b = SetupFiles.ReadShared(path, 256L * 1024 * 1024);
            if (b == null) return null;
            string hash = Text.Sha1Hex(b);
            lock (Gate)
            {
                if (HashCache.Count > 200) HashCache.Clear();
                HashCache[stamp] = hash;
            }
            return hash;
        }

        static bool IsCncDdraw(string exeDir)
        {
            string dll = System.IO.Path.Combine(exeDir, "ddraw.dll");
            if (!File.Exists(dll)) return false;
            string stamp = "cnc|" + Stamp(dll);
            lock (Gate)
            {
                string v;
                if (HashCache.TryGetValue(stamp, out v)) return v == "1";
            }
            bool yes = false;
            byte[] b = SetupFiles.ReadShared(dll, 32L * 1024 * 1024);
            if (b != null) yes = IndexOf(b, Encoding.ASCII.GetBytes("cnc-ddraw")) >= 0;
            lock (Gate) HashCache[stamp] = yes ? "1" : "0";
            return yes;
        }

        static int IndexOf(byte[] hay, byte[] needle)
        {
            int last = hay.Length - needle.Length;
            byte first = needle[0];
            for (int i = 0; i <= last; i++)
            {
                if (hay[i] != first) continue;
                int k = 1;
                while (k < needle.Length && hay[i + k] == needle[k]) k++;
                if (k == needle.Length) return i;
            }
            return -1;
        }

        /// <summary>Order in which copies are preferred: fixed names like Empiresx_n.exe first (launchers overwrite the plain
        /// Empiresx.exe when the player changes the mode), then Empiresx.exe, then the copies in patch\.</summary>
        static int Rank(string root, string exe)
        {
            bool inRoot = SetupFiles.SamePath(System.IO.Path.GetDirectoryName(exe), root);
            string name = System.IO.Path.GetFileNameWithoutExtension(exe).ToLowerInvariant();
            if (!inRoot) return 3000 + name.Length;
            if (name == "empiresx") return 2000;
            return 1000 + name.Length;
        }

        public static GameInstall Inspect(string dirIn, out List<string> notes)
        {
            notes = new List<string>();
            var install = new GameInstall();
            install.Dir = dirIn;
            string dir = SetupFiles.NormalizeDir(dirIn);
            if (dir == null)
            {
                install.Problem = "Chưa chọn thư mục game. Hãy bấm chọn thư mục có file Empiresx.exe.";
                return install;
            }
            install.Dir = dir;
            try
            {
                if (File.Exists(dir) && !Directory.Exists(dir))
                {
                    dir = System.IO.Path.GetDirectoryName(dir);         // the user picked the exe itself
                    install.Dir = dir;
                }
                if (!Directory.Exists(dir))
                {
                    install.Problem = "Không thấy thư mục này: " + dir + ". Hãy chọn lại thư mục cài game Đế Chế (thư mục có file Empiresx.exe).";
                    return install;
                }
                string problem;
                List<string> roots = ResolveRoots(dir, out problem);
                if (roots.Count == 0)
                {
                    install.Problem = problem ?? ("Trong thư mục này không có game Đế Chế: " + dir + ". Hãy chọn đúng thư mục có file Empiresx.exe (bản HD hoặc bản R2R).");
                    return install;
                }
                GameInstall best = null;
                List<string> bestNotes = null;
                foreach (string root in roots)
                {
                    List<string> n;
                    GameInstall g = InspectRoot(root, out n);
                    if (best == null || Better(g, best)) { best = g; bestNotes = n; }
                }
                if (roots.Count > 1) bestNotes.Add("thư mục " + dir + " chứa " + roots.Count + " bản game, đã chọn " + best.Dir);
                notes = bestNotes;
                return best;
            }
            catch (UnauthorizedAccessException)
            {
                install.Problem = "Windows không cho chương trình đọc thư mục này: " + dir + ". Hãy chọn thư mục khác, hoặc chép game ra một thư mục bình thường (ví dụ D:\\Game) rồi chọn lại.";
                return install;
            }
            catch (Exception e)
            {
                install.Problem = "Không kiểm tra được thư mục game (" + e.Message + "). Hãy thử chọn lại thư mục.";
                notes.Add("lỗi " + e);
                return install;
            }
        }

        static bool Better(GameInstall a, GameInstall b)
        {
            bool ua = a.Problem == null, ub = b.Problem == null;
            if (ua != ub) return ua;
            if (a.Variants.Count != b.Variants.Count) return a.Variants.Count > b.Variants.Count;
            return string.Compare(a.Dir, b.Dir, StringComparison.OrdinalIgnoreCase) < 0;
        }

        static GameInstall InspectRoot(string root, out List<string> notes)
        {
            notes = new List<string>();
            var exes = new List<string>(GameExes(root));
            string patch = System.IO.Path.Combine(root, "patch");
            try { if (Directory.Exists(patch)) exes.AddRange(GameExes(patch)); }
            catch (Exception) { }
            exes.Sort(delegate(string x, string y)
            {
                int c = Rank(root, x).CompareTo(Rank(root, y));
                return c != 0 ? c : string.Compare(x, y, StringComparison.OrdinalIgnoreCase);
            });

            // nothing changed since the last look: same answer without reading the files again
            var sig = new StringBuilder();
            foreach (string exe in exes) sig.Append(Stamp(exe)).Append(';');
            sig.Append(Stamp(System.IO.Path.Combine(root, "ddraw.dll"))).Append(';').Append(Stamp(System.IO.Path.Combine(patch, "ddraw.dll"))).Append(';');
            sig.Append(Stamp(System.IO.Path.Combine(root, "data\\wndmode.dll"))).Append(';');
            string preSig = sig.ToString();

            var install = new GameInstall();
            install.Dir = root;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var dataFiles = new List<string>();
            string firstBad = null, missingData = null;
            bool wnd = File.Exists(System.IO.Path.Combine(root, "data\\wndmode.dll"));
            var facts = new List<SetupExeFacts>();
            foreach (string exe in exes)
            {
                byte[] bytes = null;
                try
                {
                    var fi = new FileInfo(exe);
                    if (fi.Length <= MaxExeBytes) bytes = SetupFiles.ReadShared(exe, MaxExeBytes);
                    else { notes.Add(System.IO.Path.GetFileName(exe) + ": quá lớn, bỏ qua"); continue; }
                }
                catch (Exception) { }
                SetupExeFacts f = InspectExe(exe, bytes);
                facts.Add(f);
            }
            foreach (SetupExeFacts f in facts) if (f.Usable && !dataFiles.Contains(f.DataFile)) dataFiles.Add(f.DataFile);
            foreach (string d in dataFiles) sig.Append(Stamp(System.IO.Path.Combine(root, d))).Append(';');
            string signature = sig.ToString();
            lock (Gate)
            {
                CacheEntry ce;
                if (Cache.TryGetValue(root, out ce) && ce.Signature == signature)
                {
                    notes = new List<string>(ce.Notes);
                    return Clone(ce.Install);
                }
            }

            foreach (SetupExeFacts f in facts)
            {
                string rel = f.Path.Substring(root.Length).TrimStart('\\');
                if (!f.Usable)
                {
                    notes.Add(rel + ": không dùng được - " + f.Why);
                    if (firstBad == null) firstBad = "File " + rel + " không dùng được: " + f.Why + ".";
                    continue;
                }
                if (!seen.Add(f.ContentKey))
                {
                    notes.Add(rel + ": bản sao của một file đã tính, bỏ qua");
                    continue;
                }
                string dataPath = System.IO.Path.Combine(root, f.DataFile);
                string hash = File.Exists(dataPath) ? FileHash(dataPath) : null;
                if (hash == null)
                {
                    seen.Remove(f.ContentKey);
                    notes.Add(rel + ": thiếu file dữ liệu " + f.DataFile);
                    if (missingData == null) missingData = "Thiếu file dữ liệu " + f.DataFile + " mà " + rel + " cần. Hãy chép lại file này từ bộ cài, hoặc cài lại game.";
                    continue;
                }
                var v = new GameVariant();
                v.ExePath = f.Path;
                v.Kind = f.Kind;
                v.DataFile = f.DataFile;
                v.DataGroup = GroupOfHash(hash);
                v.HasCncDdraw = IsCncDdraw(System.IO.Path.GetDirectoryName(f.Path));
                v.HasWndmode = wnd;
                v.Widths = f.Widths;
                install.Variants.Add(v);
                notes.Add(rel + ": " + Text.KindName(v.Kind) + ", dữ liệu " + v.DataFile + " nhóm " + v.DataGroup + ", rộng " + string.Join("/", Array.ConvertAll(v.Widths, delegate(int x) { return x.ToString(); }))
                    + (v.HasCncDdraw ? ", cnc-ddraw" : "") + (v.HasWndmode ? ", wndmode" : ""));
            }
            if (install.Variants.Count > 0)
            {
                install.Kind = install.Variants[0].Kind;
                install.Problem = null;
            }
            else if (exes.Count == 0)
                install.Problem = "Trong thư mục này không có file chạy game Đế Chế (Empiresx.exe): " + root + ". Hãy chọn đúng thư mục game.";
            else if (missingData != null)
                install.Problem = missingData;
            else
                install.Problem = (firstBad ?? "Không có file chạy nào dùng được.") + " Hãy chọn thư mục game khác (bản HD 0.5 hoặc bản R2R / Rise of Rome 1.0).";

            lock (Gate)
            {
                if (Cache.Count > 50) Cache.Clear();
                var ce = new CacheEntry();
                ce.Signature = signature;
                ce.Install = Clone(install);
                ce.Notes = new List<string>(notes);
                Cache[root] = ce;
            }
            GC.KeepAlive(preSig);
            return install;
        }

        static GameInstall Clone(GameInstall g)
        {
            var c = new GameInstall();
            c.Dir = g.Dir; c.Kind = g.Kind; c.Problem = g.Problem;
            foreach (GameVariant v in g.Variants)
            {
                var n = new GameVariant();
                n.ExePath = v.ExePath; n.Kind = v.Kind; n.DataFile = v.DataFile; n.DataGroup = v.DataGroup;
                n.HasCncDdraw = v.HasCncDdraw; n.HasWndmode = v.HasWndmode; n.Widths = (int[])v.Widths.Clone();
                c.Variants.Add(n);
            }
            return c;
        }
    }
}
