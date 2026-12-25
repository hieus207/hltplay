// SaveFolder.cs : where the matches are saved. The player chooses it once (first start); the game is told by GameDriver, the store by SetSaveDir.
using System;
using System.Collections.Generic;
using System.IO;

namespace DeCheLan
{
    public static class SaveFolder
    {
        public const int MaxLength = 150;               // the game keeps folder + file name in 260 characters

        /// <summary>Suggestion for the first start: a drive that is not the Windows drive when there is one, the drive of the game first. Always a path.</summary>
        public static string Suggest(string gameDir)
        {
            string sys = "C";
            try { sys = Path.GetPathRoot(Environment.SystemDirectory).Substring(0, 1); } catch { }
            string best = null; long bestFree = 0;
            try
            {
                foreach (DriveInfo d in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (d.DriveType != DriveType.Fixed || !d.IsReady || d.Name.StartsWith(sys, StringComparison.OrdinalIgnoreCase)) continue;
                        long free = d.AvailableFreeSpace;
                        if (free < 1L << 30) continue;
                        if (gameDir != null && gameDir.StartsWith(d.Name, StringComparison.OrdinalIgnoreCase)) free = long.MaxValue;
                        if (free > bestFree) { bestFree = free; best = d.Name; }
                    }
                    catch (Exception) { }
                }
            }
            catch (Exception) { }
            return (best ?? sys + ":\\") + "HLTPlay\\Luu";
        }

        /// <summary>What the player typed or picked as a clean path; a bare drive gets our own folder on it. Null = no path.</summary>
        public static string Normalize(string dir)
        {
            string d = (dir ?? "").Trim().Trim('"').Trim().Replace('/', '\\');
            if (d.Length < 2 || d[1] != ':') return null;
            d = d.TrimEnd('\\');
            if (d.Length == 2) d += "\\HLTPlay\\Luu";
            try { return Path.GetFullPath(d); } catch (Exception) { return null; }
        }

        /// <summary>Makes the folder and tries to write there. Null = fine, else a sentence for the player.</summary>
        public static string Problem(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return "Chưa có thư mục lưu trận. Hãy chọn một thư mục trên máy, ví dụ D:\\HLTPlay\\Luu.";
            foreach (char c in dir) if (c < 32 || c > 126) return "Game đời cũ không đọc được đường dẫn có dấu. Hãy chọn thư mục lưu có tên không dấu, ví dụ D:\\HLTPlay\\Luu.";
            if (dir.Length > MaxLength) return "Đường dẫn thư mục lưu dài quá. Hãy chọn thư mục ngắn hơn, ví dụ D:\\HLTPlay\\Luu.";
            string probe = Path.Combine(dir, "thu-ghi.tmp");
            try
            {
                Directory.CreateDirectory(dir);
                File.WriteAllText(probe, "x");
                File.Delete(probe);
                return null;
            }
            catch (Exception e) { return "Không ghi được vào " + dir + " (" + e.Message.Trim() + "). Hãy chọn thư mục khác."; }
        }

        /// <summary>Folder the game uses: the chosen one, or its own savegame folder.</summary>
        public static string Of(string gameDir, string saveDir)
        {
            return !string.IsNullOrEmpty(saveDir) ? saveDir : (gameDir == null ? null : Path.Combine(gameDir, "savegame"));
        }

        /// <summary>Takes our own saves (lan_*.gmx, nothing else) along to the new folder. Returns how many were moved.</summary>
        public static int MoveOurs(string from, string to, List<string> failed)
        {
            int n = 0;
            if (string.IsNullOrEmpty(from) || string.IsNullOrEmpty(to) || !Directory.Exists(from)) return 0;
            if (string.Equals(Path.GetFullPath(from).TrimEnd('\\'), Path.GetFullPath(to).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return 0;
            foreach (string f in Directory.GetFiles(from, "lan_*.gmx"))
            {
                try
                {
                    string t = Path.Combine(to, Path.GetFileName(f));
                    if (File.Exists(t)) continue;
                    File.Copy(f, t);                    // keeps the time of the file, by which the saves are sorted
                    File.Delete(f); n++;
                }
                catch (Exception e) { if (failed != null) failed.Add(Path.GetFileName(f) + ": " + e.Message); }
            }
            return n;
        }
    }
}
