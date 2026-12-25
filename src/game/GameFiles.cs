// GameFiles.cs : things around the game that are files or registry values: log, the registry values of the game with
// backup and restore, our own cnc-ddraw ini, the match clock inside a save.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using Microsoft.Win32;

namespace DeCheLan.GameCtl
{
    public sealed class GameLog
    {
        readonly string _file; readonly object _lock = new object();
        public GameLog(string file) { _file = file; }
        public void Write(string text)
        {
            if (string.IsNullOrEmpty(_file)) return;
            try
            {
                lock (_lock) File.AppendAllText(_file, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " [game] " + text + "\r\n", Encoding.UTF8);
            }
            catch (Exception) { }
        }
    }

    /// <summary>
    /// The game keeps its settings in HKCU and shares them with XArena and GPlay. Before our first start the old values go into
    /// a file (so they can be put back after a crash of our client too); after the last game of this process ended they are put back.
    /// Several drivers in one process share one backup. Two CLIENTS on one PC are only serialised while starting (GameRules.StartMutex):
    /// the one that ends last restores what it saw, which may be the values of the other client.
    /// </summary>
    public sealed class GameRegistry
    {
        static readonly object Lock = new object();
        static readonly Dictionary<string, int> Holders = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, string> ActiveFile = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        readonly string _key, _file; readonly GameLog _log; bool _holds;
        const string Header = "DeCheLAN registry backup 1";

        /// <param name="keyPath">path below HKEY_CURRENT_USER</param>
        public GameRegistry(string keyPath, string backupFile, GameLog log) { _key = keyPath; _file = backupFile; _log = log; }

        /// <summary>A backup file that nobody in this process holds is left over from a crash: put the values back.</summary>
        public void RestoreLeftover()
        {
            lock (Lock)
            {
                if (Holders.ContainsKey(_key) || !File.Exists(_file)) return;
                _log.Write("registry: backup of an earlier run found, restoring");
                RestoreFrom(_file);
            }
        }

        /// <summary>Backup (first holder only), then set the values (string or int).</summary>
        public void Set(Dictionary<string, object> values)
        {
            lock (Lock)
            {
                if (!_holds)
                {
                    int n; Holders.TryGetValue(_key, out n);
                    if (n == 0)
                    {
                        if (File.Exists(_file)) RestoreFrom(_file);
                        Backup(new List<string>(values.Keys));
                        ActiveFile[_key] = _file;
                    }
                    Holders[_key] = n + 1; _holds = true;
                }
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(_key))
                {
                    foreach (KeyValuePair<string, object> v in values)
                    {
                        if (v.Value is int) k.SetValue(v.Key, (int)v.Value, RegistryValueKind.DWord);
                        else k.SetValue(v.Key, (string)v.Value, RegistryValueKind.String);
                    }
                }
            }
        }

        /// <summary>Call when the game of this driver has ended. The last holder puts the old values back.</summary>
        public void Release()
        {
            lock (Lock)
            {
                if (!_holds) return;
                _holds = false;
                int n; Holders.TryGetValue(_key, out n);
                if (n > 1) { Holders[_key] = n - 1; return; }
                Holders.Remove(_key);
                string f; if (!ActiveFile.TryGetValue(_key, out f)) f = _file;
                ActiveFile.Remove(_key);
                RestoreFrom(f);
            }
        }

        void Backup(List<string> names)
        {
            StringBuilder b = new StringBuilder();
            b.Append(Header).Append('\t').Append(_key).Append("\r\n");
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(_key))
            {
                foreach (string name in names)
                {
                    object v = k == null ? null : k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                    string kind = "none", data = "";
                    if (v != null)
                    {
                        RegistryValueKind rk = k.GetValueKind(name);
                        if (rk == RegistryValueKind.DWord) { kind = "dword"; data = ((int)v).ToString(); }
                        else if (rk == RegistryValueKind.String || rk == RegistryValueKind.ExpandString)
                        { kind = rk == RegistryValueKind.String ? "sz" : "expand"; data = Convert.ToBase64String(Encoding.UTF8.GetBytes((string)v)); }
                        else kind = "keep";                       // a type we do not write: leave it alone on restore
                    }
                    b.Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(name))).Append('\t').Append(kind).Append('\t').Append(data).Append("\r\n");
                }
            }
            Directory.CreateDirectory(Path.GetDirectoryName(_file));
            string tmp = _file + ".tmp";
            File.WriteAllText(tmp, b.ToString(), Encoding.ASCII);
            if (File.Exists(_file)) File.Delete(_file);
            File.Move(tmp, _file);
            _log.Write("registry: old values saved to " + _file);
        }

        void RestoreFrom(string file)
        {
            try
            {
                if (!File.Exists(file)) return;
                string[] lines = File.ReadAllLines(file, Encoding.ASCII);
                if (lines.Length == 0 || !lines[0].StartsWith(Header + "\t", StringComparison.Ordinal) || lines[0].Substring(Header.Length + 1) != _key)
                { _log.Write("registry: backup file is not ours or for another key, left alone: " + file); return; }
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(_key))
                {
                    for (int i = 1; i < lines.Length; i++)
                    {
                        string[] p = lines[i].Split('\t');
                        if (p.Length < 3) continue;
                        string name = Encoding.UTF8.GetString(Convert.FromBase64String(p[0]));
                        if (p[1] == "none") k.DeleteValue(name, false);
                        else if (p[1] == "dword") k.SetValue(name, int.Parse(p[2]), RegistryValueKind.DWord);
                        else if (p[1] == "sz") k.SetValue(name, Encoding.UTF8.GetString(Convert.FromBase64String(p[2])), RegistryValueKind.String);
                        else if (p[1] == "expand") k.SetValue(name, Encoding.UTF8.GetString(Convert.FromBase64String(p[2])), RegistryValueKind.ExpandString);
                    }
                }
                File.Delete(file);
                _log.Write("registry: old values put back");
            }
            catch (Exception e) { _log.Write("registry: restore failed, the backup file stays: " + e.Message); }
        }
    }

    public static class GameFiles
    {
        /// <summary>Our own cnc-ddraw ini: the one of the game folder (when there is one) with our window settings on top.
        /// cnc-ddraw reads it through CNC_DDRAW_CONFIG_FILE, the folder of the game is not touched.</summary>
        public static string DdrawIni(string folderIniOrNull, DisplayMode mode)
        {
            Dictionary<string, string> ours = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (mode == DisplayMode.Full)
            {
                ours["windowed"] = "false";                                     // the rest stays as the folder has it: the same picture as without us
                if (folderIniOrNull == null) ours["fullscreen"] = "true";
            }
            else
            {
                ours["windowed"] = "true";
                ours["fullscreen"] = mode == DisplayMode.Borderless ? "true" : "false";   // with windowed=true this is borderless
                ours["border"] = mode == DisplayMode.Borderless ? "false" : "true";
            }
            ours["no_compat_warning"] = "true";
            List<string> o = new List<string>();
            bool inDdraw = false, seen = false; int end = -1;
            string[] lines = folderIniOrNull == null ? new string[0] : folderIniOrNull.Replace("\r", "").Split('\n');
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.StartsWith("[", StringComparison.Ordinal))
                {
                    if (inDdraw) end = o.Count;
                    inDdraw = string.Equals(line, "[ddraw]", StringComparison.OrdinalIgnoreCase);
                    if (inDdraw) seen = true;
                }
                else if (inDdraw)
                {
                    int eq = line.IndexOf('=');
                    if (eq > 0 && ours.ContainsKey(line.Substring(0, eq).Trim())) continue;     // ours replaces it
                }
                o.Add(raw);
            }
            if (inDdraw) end = o.Count;
            List<string> add = new List<string>();
            if (!seen) { add.Add("[ddraw]"); add.Add("renderer=gdi"); end = 0; }               // no ini in the folder: the settings that are proven
            foreach (KeyValuePair<string, string> v in ours) add.Add(v.Key + "=" + v.Value);
            o.InsertRange(end, add);
            return string.Join("\r\n", o.ToArray()) + "\r\n";
        }

        /// <summary>Match clock (ms) inside a save, -1 when the file cannot be read. Only the beginning is inflated.</summary>
        public static int SaveClock(string file)
        {
            try
            {
                using (FileStream f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (DeflateStream z = new DeflateStream(f, CompressionMode.Decompress))
                {
                    byte[] b = new byte[16]; int n = 0;
                    while (n < 16) { int r = z.Read(b, n, 16 - n); if (r <= 0) return -1; n += r; }
                    return BitConverter.ToInt32(b, 12);
                }
            }
            catch (Exception) { return -1; }
        }
    }
}
