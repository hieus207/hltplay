// SettingsStore.cs : settings.json in the profile folder. A crash while writing cannot destroy the old file
// (temporary file, flush, swap; the file before the last one stays as settings.json.bak).
// The client id also lives in its own small file client.id, so a broken settings file never changes who this PC is.
// C# 5 only.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace HLTPlay
{
    public sealed class SettingsStore : ISettingsStore
    {
        readonly string _dir;
        readonly object _gate = new object();

        public SettingsStore(string profileDirOrNull)
        {
            string d = SetupFiles.NormalizeDir(profileDirOrNull);
            if (d == null) d = DefaultProfileDir();
            _dir = d;
            try { Directory.CreateDirectory(_dir); }
            catch (Exception e) { SetupLog.Write("settings", "không tạo được thư mục " + _dir + ": " + e.Message); }
            SetupLog.SetFileIfUnset(Path.Combine(_dir, "setup.log"));
        }

        public static string DefaultProfileDir()
        {
            string app = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrEmpty(app)) app = Path.GetTempPath();
            return Path.Combine(app, "DeCheLAN");
        }

        public string ProfileDir { get { return _dir; } }

        string FilePath { get { return Path.Combine(_dir, "settings.json"); } }
        string IdPath { get { return Path.Combine(_dir, "client.id"); } }

        public Settings Load()
        {
            lock (_gate)
            {
                Settings s = null;
                try
                {
                    s = ReadFile(FilePath);
                    if (s == null)
                    {
                        s = ReadFile(FilePath + ".bak");
                        if (s != null) SetupLog.Write("settings", "settings.json hỏng hoặc thiếu, dùng bản dự phòng");
                    }
                }
                catch (Exception e) { SetupLog.Write("settings", "lỗi đọc: " + e.Message); }
                bool fresh = s == null;
                if (s == null) s = new Settings();

                string id = null;
                try
                {
                    byte[] b = SetupFiles.ReadShared(IdPath, 1024);
                    if (b != null) id = Encoding.ASCII.GetString(b).Trim();
                }
                catch (Exception) { }
                if (!Text.IsHex(id, 32)) id = Text.IsHex(s.ClientId, 32) ? s.ClientId : null;
                bool newId = id == null;
                if (newId) id = Text.NewClientId();
                bool changed = fresh || s.ClientId != id;
                s.ClientId = id;
                if (s.Nickname == null) s.Nickname = "";
                if (s.LastRoomPort < 0 || s.LastRoomPort > 65535) s.LastRoomPort = 0;
                if (newId || !File.Exists(IdPath))
                {
                    try { SetupFiles.WriteAtomic(IdPath, IdPath + ".tmp", null, Encoding.ASCII.GetBytes(id)); }
                    catch (Exception e) { SetupLog.Write("settings", "không ghi được client.id: " + e.Message); }
                }
                if (changed)
                {
                    try { Write(s); }
                    catch (Exception e) { SetupLog.Write("settings", "không ghi được settings.json: " + e.Message); }
                }
                return s;
            }
        }

        public void Save(Settings settings)
        {
            if (settings == null) return;
            lock (_gate)
            {
                try { Write(settings); }
                catch (Exception e) { SetupLog.Write("settings", "không ghi được settings.json: " + e.Message); }
            }
        }

        void Write(Settings s)
        {
            var d = new Dictionary<string, object>();
            d["clientId"] = s.ClientId;
            d["nickname"] = s.Nickname;
            d["gameDir"] = s.GameDir;
            d["saveDir"] = s.SaveDir;
            d["adapterId"] = s.AdapterId; d["netOnly"] = s.NetOnly ? 1 : 0;
            d["screen"] = s.Display == DisplayMode.Borderless ? "borderless" : s.Display == DisplayMode.Window ? "window" : "full";      // "display" of versions before 0.2.1 had no full screen
            d["lastRoomIp"] = s.LastRoomIp;
            d["lastRoomPort"] = s.LastRoomPort;
            d["lastRoomId"] = s.LastRoomId;
            d["lastMatchId"] = s.LastMatchId;
            d["groupCode"] = s.GroupCode;
            d["language"] = s.Language;
            d["helpSaid"] = s.HelpSaid; d["slowUps"] = s.SlowUps; d["useDdraw"] = s.UseDdraw ? 1 : 0;
            d["pathAsked"] = s.PathAsked ? 1 : 0; d["addrAsked"] = s.AddrAsked ? 1 : 0; d["closeQuits"] = s.CloseQuits ? 1 : 0; d["trayTold"] = s.TrayTold ? 1 : 0; d["autoCarry"] = s.AutoCarry ? 1 : 0; d["ip6Mode"] = s.Ip6Mode; d["ip6Ours"] = s.Ip6Ours ? 1 : 0; d["ip6None"] = s.Ip6None ?? ""; d["plainLook"] = s.PlainLook ? 1 : 0;      // every field of Settings has to be here and below; SetupTests checks it
            byte[] data = new UTF8Encoding(false).GetBytes(SetupJson.Write(d) + "\r\n");
            SetupFiles.WriteAtomic(FilePath, FilePath + ".tmp", FilePath + ".bak", data);
        }

        static Settings ReadFile(string path)
        {
            if (!File.Exists(path)) return null;
            byte[] b = SetupFiles.ReadShared(path, 1024 * 1024);
            if (b == null || b.Length == 0) return null;
            IDictionary<string, object> d;
            try { d = SetupJson.Parse(new UTF8Encoding(false).GetString(b)) as IDictionary<string, object>; }
            catch (FormatException) { return null; }
            if (d == null) return null;
            var s = new Settings();
            s.ClientId = SetupJson.Str(d, "clientId");
            s.Nickname = SetupJson.Str(d, "nickname");
            s.GameDir = SetupJson.Str(d, "gameDir");
            s.SaveDir = SetupJson.Str(d, "saveDir");
            if (s.SaveDir != null && s.SaveDir.Length == 0) s.SaveDir = null;
            s.AdapterId = SetupJson.Str(d, "adapterId"); s.NetOnly = SetupJson.Int(d, "netOnly", 0) == 1;
            string screen = SetupJson.Str(d, "screen");
            s.Display = screen == "borderless" ? DisplayMode.Borderless : screen == "window" ? DisplayMode.Window : DisplayMode.Full;
            s.LastRoomIp = SetupJson.Str(d, "lastRoomIp");
            s.LastRoomPort = SetupJson.Int(d, "lastRoomPort", 0);
            s.LastRoomId = SetupJson.Str(d, "lastRoomId");
            s.LastMatchId = SetupJson.Str(d, "lastMatchId");
            s.GroupCode = SetupJson.Str(d, "groupCode");
            if (s.GroupCode != null && s.GroupCode.Length == 0) s.GroupCode = null;
            s.Language = SetupJson.Str(d, "language"); if (s.Language != null && s.Language.Length == 0) s.Language = null;
            s.HelpSaid = SetupJson.Str(d, "helpSaid"); if (s.HelpSaid != null && s.HelpSaid.Length == 0) s.HelpSaid = null; s.SlowUps = SetupJson.Int(d, "slowUps", 0); s.UseDdraw = SetupJson.Int(d, "useDdraw", 0) != 0;
            s.PathAsked = SetupJson.Int(d, "pathAsked", 0) != 0; s.AddrAsked = SetupJson.Int(d, "addrAsked", 0) != 0; s.CloseQuits = SetupJson.Int(d, "closeQuits", 0) != 0; s.TrayTold = SetupJson.Int(d, "trayTold", 0) != 0; s.AutoCarry = SetupJson.Int(d, "autoCarry", 0) != 0; s.Ip6Mode = SetupJson.Int(d, "ip6Mode", 0); s.Ip6Ours = SetupJson.Int(d, "ip6Ours", 0) != 0; string none = SetupJson.Str(d, "ip6None"); s.Ip6None = string.IsNullOrEmpty(none) ? null : none; s.PlainLook = SetupJson.Int(d, "plainLook", 0) != 0;
            return s;
        }
    }
}
