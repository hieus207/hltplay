// SetupService.cs : finds and inspects the game, checks the machine, and repairs what needs admin rights.
// Nothing here changes the machine except RunElevatedSetup, which is the body of "DeCheLAN.exe --setup <dir>".
// The admin work is first built as a list of steps (SetupPlan.Build) so that the exact commands can be read and tested as text.
// C# 5 only.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace DeCheLan
{
    internal sealed class SetupStep
    {
        public string Tag;                  // "dism", "fw-clear", "fw-del", "fw-add", "cdpath"
        public string File;                 // program to run; null for a registry step
        public string Args;
        public string What;                 // Vietnamese, for the log
        public bool IgnoreExit;             // "delete rule" answers 1 when there was no rule
        public int TimeoutMs = 60000;
        public string RegValue;             // cdpath: text to store
        public override string ToString() { return File == null ? "[registry] " + Args + " = " + RegValue : "\"" + File + "\" " + Args; }
    }

    internal sealed class SetupFacts
    {
        public string SystemDir;            // where dism.exe and netsh.exe are (Sysnative for a 32-bit program on 64-bit Windows)
        public bool DirectPlayOk;
        public List<string> Programs = new List<string>();      // exact program paths that must receive connections
        public List<string> BlockedPrograms = new List<string>(); // of these, the ones with an inbound block rule
        public string CdPathValue;          // null = nothing to add
    }

    internal static class SetupPlan
    {
        public const string RuleName = "De Che LAN";
        public const string CdKey = @"SOFTWARE\Microsoft\Games\Age of Empires\1.00";    // 32-bit view of HKLM

        /// <summary>firewall false = everything but the firewall ("Sửa giúp tôi"), true = only the firewall rules (its own button).</summary>
        public static List<SetupStep> Build(SetupFacts f, bool firewall)
        {
            var steps = new List<SetupStep>();
            string netsh = Path.Combine(f.SystemDir, "netsh.exe");
            if (!firewall && !f.DirectPlayOk)
                steps.Add(new SetupStep
                {
                    Tag = "dism", File = Path.Combine(f.SystemDir, "dism.exe"), Args = "/Online /Enable-Feature /FeatureName:DirectPlay /All /NoRestart /English",
                    What = "bật DirectPlay của Windows", TimeoutMs = 10 * 60 * 1000
                });
            if (firewall) foreach (string p in f.Programs)
            {
                if (string.IsNullOrEmpty(p) || p.IndexOf('"') >= 0 || !Path.IsPathRooted(p)) continue;   // only exact, quotable paths
                bool blocked = false;
                foreach (string b in f.BlockedPrograms) if (string.Equals(b, p, StringComparison.OrdinalIgnoreCase)) blocked = true;
                if (blocked)
                    steps.Add(new SetupStep { Tag = "fw-clear", File = netsh, Args = "advfirewall firewall delete rule name=all dir=in program=\"" + p + "\"", What = "bỏ luật đang chặn " + Path.GetFileName(p), IgnoreExit = true });
                steps.Add(new SetupStep { Tag = "fw-del", File = netsh, Args = "advfirewall firewall delete rule name=\"" + RuleName + "\" program=\"" + p + "\"", What = "bỏ luật cũ của " + Path.GetFileName(p), IgnoreExit = true });
                steps.Add(new SetupStep { Tag = "fw-add", File = netsh, Args = "advfirewall firewall add rule name=\"" + RuleName + "\" dir=in action=allow program=\"" + p + "\" enable=yes profile=any", What = "cho phép " + Path.GetFileName(p) + " nhận kết nối" });
            }
            if (!firewall && f.CdPathValue != null)
                steps.Add(new SetupStep { Tag = "cdpath", Args = @"HKLM\" + CdKey + @"\CDPath (32-bit)", RegValue = f.CdPathValue, What = "thêm mục CDPath mà bản R2R hỏi" });
            return steps;
        }
    }

    public sealed class SetupService : ISetupService
    {
        public const int ExitOk = 0, ExitRestart = 3010, ExitNotAdmin = 21, ExitDismNoSource = 23, ExitDismFailed = 24, ExitFirewallFailed = 25, ExitUnexpected = 29;

        /// <summary>Tests: replaces the start of the elevated process. Arguments: exe, arguments; returns the exit code.</summary>
        internal Func<string, string, int> StartElevated;
        internal string SelfExeOverride;

        public SetupService() { }

        // ------------------------------------------------------------------ game folder
        public GameInstall Inspect(string dir)
        {
            try
            {
                List<string> notes;
                GameInstall g = GameInspector.Inspect(dir, out notes);
                string key = (dir ?? "") + "|" + (g.Problem ?? "ok") + "|" + g.Variants.Count;
                if (key != _lastInspect)
                {
                    _lastInspect = key;
                    SetupLog.Write("game", "xem " + dir + " -> " + (g.Problem ?? (Text.KindName(g.Kind) + ", " + g.Variants.Count + " bản chạy được")));
                    foreach (string n in notes) SetupLog.Write("game", "  " + n);
                }
                return g;
            }
            catch (Exception e)
            {
                SetupLog.Write("game", "LỖI xem " + dir + ": " + e);
                var g = new GameInstall();
                g.Dir = dir;
                g.Problem = "Không kiểm tra được thư mục game (" + e.Message + "). Hãy thử chọn lại thư mục.";
                return g;
            }
        }
        string _lastInspect;

        const string GameKeyHkcu = @"Software\Microsoft\Games\Age of Empires\1.00";

        static string RegText(RegistryHive hive, RegistryView view, string key, string name)
        {
            try
            {
                using (RegistryKey root = RegistryKey.OpenBaseKey(hive, view))
                using (RegistryKey k = root.OpenSubKey(key, false))
                {
                    if (k == null) return null;
                    string s = k.GetValue(name) as string;
                    return string.IsNullOrEmpty(s) ? null : s;
                }
            }
            catch (Exception) { return null; }
        }

        public List<string> FindGameFolders()
        {
            var found = new List<string>();
            var tried = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Stopwatch sw = Stopwatch.StartNew();
            const int budgetMs = 800;
            try
            {
                // 1. what the game, XArena and GPlay wrote into the registry
                Probe(RegText(RegistryHive.CurrentUser, RegistryView.Default, GameKeyHkcu, "InstallationDirectory"), 0, found, tried, sw, budgetMs);
                Probe(RegText(RegistryHive.LocalMachine, RegistryView.Registry32, SetupPlan.CdKey, "InstallationDirectory"), 0, found, tried, sw, budgetMs);
                Probe(RegText(RegistryHive.LocalMachine, RegistryView.Registry32, SetupPlan.CdKey, "CDPath"), 0, found, tried, sw, budgetMs);
                try
                {
                    using (RegistryKey root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32))
                    using (RegistryKey games = root.OpenSubKey(@"SOFTWARE\Microsoft\Microsoft Games", false))
                    {
                        if (games != null)
                            foreach (string name in games.GetSubKeyNames())
                            {
                                if (!name.StartsWith("Age of Empires", StringComparison.OrdinalIgnoreCase)) continue;
                                using (RegistryKey g = games.OpenSubKey(name, false))
                                {
                                    if (g == null) continue;
                                    foreach (string ver in g.GetSubKeyNames())
                                        using (RegistryKey v = g.OpenSubKey(ver, false))
                                            if (v != null) Probe(v.GetValue("EXE Path") as string, 0, found, tried, sw, budgetMs);
                                }
                            }
                    }
                }
                catch (Exception) { }
                foreach (RegistryView view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
                {
                    string xa = RegText(RegistryHive.LocalMachine, view, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\XArena", "InstallLocation");
                    if (xa != null) Probe(Path.Combine(xa, "Game"), 1, found, tried, sw, budgetMs);
                }

                // 2. usual places on every fixed drive; never deeper than two levels below a known name
                var roots = new List<string>();
                foreach (DriveInfo d in DriveInfo.GetDrives())
                {
                    try { if (d.DriveType == DriveType.Fixed && d.IsReady) roots.Add(d.Name); }
                    catch (Exception) { }
                }
                foreach (string r in roots)
                {
                    foreach (string sub in new[] { @"Program Files\XArena\Game", @"Program Files (x86)\XArena\Game", @"XArena\Game", @"GPlay", @"Program Files (x86)\GPlay", @"Program Files\GPlay", @"Game", @"Games", @"Program Files (x86)\Microsoft Games", @"Program Files\Microsoft Games" })
                        Probe(Path.Combine(r, sub), 1, found, tried, sw, budgetMs);
                }
                var loose = new List<string>(roots);
                foreach (Environment.SpecialFolder sf in new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.UserProfile })
                {
                    string p = Environment.GetFolderPath(sf);
                    if (!string.IsNullOrEmpty(p)) loose.Add(p);
                }
                string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrEmpty(profile)) loose.Add(Path.Combine(profile, "Downloads"));
                foreach (string r in loose)
                {
                    if (sw.ElapsedMilliseconds > budgetMs) break;
                    string[] dirs;
                    try { dirs = Directory.GetDirectories(r); }
                    catch (Exception) { continue; }
                    foreach (string d in dirs)
                    {
                        string n = Text.StripDiacritics(Path.GetFileName(d)).ToLowerInvariant();
                        if (n.Contains("aoe") || n.Contains("empire") || n.Contains("de che") || n.Contains("deche") || n.Contains("gplay") || n.Contains("xarena") || n.Contains("age of") || n.Contains("r2r"))
                            Probe(d, 1, found, tried, sw, budgetMs);
                    }
                }
            }
            catch (Exception e) { SetupLog.Write("game", "tìm thư mục game: " + e.Message); }
            SetupLog.Write("game", "tìm thấy " + found.Count + " thư mục game trong " + sw.ElapsedMilliseconds + " ms" + (sw.ElapsedMilliseconds > budgetMs ? " (dừng sớm vì hết thời gian)" : ""));
            return found;
        }

        static void Probe(string dir, int depth, List<string> found, HashSet<string> tried, Stopwatch sw, int budgetMs)
        {
            if (sw.ElapsedMilliseconds > budgetMs) return;
            string d = SetupFiles.NormalizeDir(dir);
            if (d == null || !tried.Add(d)) return;
            try
            {
                if (!Directory.Exists(d)) return;
                if (GameInspector.QuickUsableFolder(d)) { found.Add(d); return; }
                if (depth <= 0) return;
                int n = 0;
                foreach (string sub in Directory.GetDirectories(d))
                {
                    if (++n > 60) break;
                    Probe(sub, depth - 1, found, tried, sw, budgetMs);
                }
            }
            catch (Exception) { }
        }

        // ------------------------------------------------------------------ machine check
        static string System32ForGame()
        {
            string win = Environment.GetEnvironmentVariable("SystemRoot") ?? @"C:\Windows";
            return Path.Combine(win, Environment.Is64BitOperatingSystem ? "SysWOW64" : "System32");
        }

        static string SystemToolsDir()
        {
            string win = Environment.GetEnvironmentVariable("SystemRoot") ?? @"C:\Windows";
            // a 32-bit program on 64-bit Windows gets the 32-bit dism.exe under System32, which cannot change this Windows
            if (Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess) return Path.Combine(win, "Sysnative");
            return Path.Combine(win, "System32");
        }

        internal static bool DirectPlayPresent()
        {
            string sys = System32ForGame();
            if (!File.Exists(Path.Combine(sys, "dpwsockx.dll")) || !File.Exists(Path.Combine(sys, "dplaysvr.exe"))) return false;
            try
            {
                using (RegistryKey root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32))
                using (RegistryKey k = root.OpenSubKey(@"SOFTWARE\Microsoft\DirectPlay\Service Providers\Internet TCP/IP Connection For DirectPlay", false))
                    return k != null;
            }
            catch (Exception) { return true; }                         // files are there, the registry could not be asked: no false alarm
        }

        string SelfExe()
        {
            if (SelfExeOverride != null) return SelfExeOverride;
            try
            {
                Assembly a = Assembly.GetEntryAssembly();
                if (a != null && !string.IsNullOrEmpty(a.Location)) return a.Location;
                using (Process p = Process.GetCurrentProcess()) return p.MainModule.FileName;
            }
            catch (Exception) { return null; }
        }

        /// <summary>The exact programs that must be allowed to receive connections: this client, every game exe we may start, DirectPlay's helper.</summary>
        internal List<string> Programs(GameInstall game)
        {
            var l = new List<string>();
            string self = SelfExe();
            if (self != null) l.Add(self);
            if (game != null) foreach (GameVariant v in game.Variants) if (!l.Contains(v.ExePath)) l.Add(v.ExePath);
            string svr = Path.Combine(System32ForGame(), "dplaysvr.exe");
            if (File.Exists(svr)) l.Add(svr);
            return l;
        }

        static bool HasCdPath()
        {
            if (RegText(RegistryHive.LocalMachine, RegistryView.Registry32, SetupPlan.CdKey, "CDPath") != null) return true;
            // what an old program without admin rights wrote "into HKLM" is kept here by Windows, and the game sees it
            return RegText(RegistryHive.CurrentUser, RegistryView.Default, @"Software\Classes\VirtualStore\MACHINE\SOFTWARE\WOW6432Node\Microsoft\Games\Age of Empires\1.00", "CDPath") != null
                || RegText(RegistryHive.CurrentUser, RegistryView.Default, @"Software\Classes\VirtualStore\MACHINE\SOFTWARE\Microsoft\Games\Age of Empires\1.00", "CDPath") != null;
        }

        static bool NeedsCdPath(GameInstall game)
        {
            if (game == null || game.Problem != null) return false;
            bool asks = false;
            foreach (GameVariant v in game.Variants) if (GameInspector.CdCheckActive(v.ExePath)) asks = true;
            return asks && !HasCdPath();
        }

        static CheckItem Item(string key, CheckLevel level, string title, string detail, bool fixable)
        {
            return new CheckItem { Key = key, Level = level, Title = title, Detail = detail, Fixable = fixable };
        }

        public SetupReport Check(string gameDir, string saveDir)
        {
            var rep = new SetupReport();
            try
            {
                GameInstall game = Inspect(gameDir);
                rep.Game = game;

                // ---- game
                if (game.Problem != null) rep.Items.Add(Item("game", CheckLevel.Bad, "Chưa có game dùng được", game.Problem, false));
                else
                {
                    var groups = new List<string>();
                    foreach (GameVariant v in game.Variants) if (!groups.Contains(Text.GroupName(v.DataGroup))) groups.Add(Text.GroupName(v.DataGroup));
                    string ok = "Bản " + Text.KindName(game.Kind) + " ở " + game.Dir + ", dữ liệu: " + string.Join(", ", groups.ToArray()) + ".";
                    string saveProblem = string.IsNullOrEmpty(saveDir) ? SaveFolderProblem(game.Dir) : SaveFolder.Problem(saveDir);
                    if (saveProblem != null) rep.Items.Add(Item("game", CheckLevel.Warn, "Game dùng được, thư mục lưu bị khoá", saveProblem, false));
                    else rep.Items.Add(Item("game", CheckLevel.Ok, "Game dùng được", ok, false));
                }

                // ---- DirectPlay
                if (DirectPlayPresent()) rep.Items.Add(Item("directplay", CheckLevel.Ok, "DirectPlay đã bật", "Windows đã có DirectPlay để game nối mạng.", false));
                else rep.Items.Add(Item("directplay", CheckLevel.Bad, "Windows chưa bật DirectPlay", "Thiếu nó thì game thường không vào được phần chơi mạng. Bấm «Sửa giúp tôi» (Windows hỏi quyền quản trị, có thể cần Internet) để bật.", true));

                // ---- firewall
                rep.Items.Add(FirewallItem(SetupFirewall.ReadMachine(700), Programs(game)));

                // ---- registry
                if (NeedsCdPath(game))
                    rep.Items.Add(Item("registry", CheckLevel.Warn, "Bản R2R thiếu mục CDPath", "Bản R2R hỏi đĩa CD qua mục CDPath trong registry và máy này chưa có, nên game có thể báo \"One game CD is required for every three players\" khi bắt đầu trận. Bấm «Sửa giúp tôi» (cần quyền quản trị) để thêm mục này.", true));
                else
                    rep.Items.Add(Item("registry", CheckLevel.Ok, "Registry của game ổn", "Các mục còn lại game tự tạo khi chạy; chương trình đặt cỡ màn hình và tên người chơi trước mỗi trận rồi trả lại như cũ.", false));
            }
            catch (Exception e)
            {
                SetupLog.Write("check", "LỖI kiểm tra máy: " + e);
                rep.Items.Add(Item("game", CheckLevel.Bad, "Không kiểm tra được máy", "Có lỗi khi kiểm tra (" + e.Message + "). Hãy bấm kiểm tra lại.", false));
            }
            rep.CanPlay = true;
            var sb = new StringBuilder();
            foreach (CheckItem i in rep.Items)
            {
                if (i.Key == "game" && i.Level == CheckLevel.Bad) rep.CanPlay = false;
                sb.Append(i.Key).Append('=').Append(i.Level).Append(' ');
            }
            string line = sb.ToString();
            if (line != _lastCheck) { _lastCheck = line; SetupLog.Write("check", line + "| " + gameDir); }
            return rep;
        }
        string _lastCheck;

        static string SaveFolderProblem(string gameDir)
        {
            try
            {
                string save = Path.Combine(gameDir, "savegame");
                bool? can = Directory.Exists(save) ? SetupAccess.CanCreateFiles(save) : SetupAccess.CanCreateFiles(gameDir);
                if (can != false) return null;
                string twin = SaveStore.VirtualTwin(save);
                if (twin != null) return "Thư mục savegame của game không cho ghi (game nằm trong thư mục được Windows bảo vệ). Vẫn chơi được. Hãy chọn «Thư mục lưu trận» ở bên cạnh, ví dụ D:\\HLTPlay\\Luu.";
                return "Thư mục savegame của game không cho ghi nên không lưu được trận để chơi tiếp. Hãy chọn «Thư mục lưu trận» ở bên cạnh, ví dụ D:\\HLTPlay\\Luu.";
            }
            catch (Exception) { return null; }
        }

        /// <summary>"--loopback-test": two clients of one PC need no firewall rules, so missing ones do not stop them.</summary>
        internal static bool LoopbackTest;

        internal static CheckItem FirewallItem(SetupFwSnapshot snap, List<string> programs)
        {
            if (LoopbackTest) return Item("firewall", CheckLevel.Warn, "Đang chạy thử trên một máy", "Không xét tường lửa.", false);
            string others = snap.OtherProducts.Count > 0 ? string.Join(", ", snap.OtherProducts.ToArray()) : null;
            if (!snap.ReadOk)
                return FirewallHint("Không đọc được tường lửa", "Không đọc được cấu hình tường lửa Windows. Nếu bạn bè không vào được phòng, hãy bấm «Cho phép qua tường lửa».", "firewall-allow");
            if (snap.EnabledProfiles == 0)
            {
                if (others != null)
                    return Item("firewall", CheckLevel.Warn, "Tường lửa Windows đang tắt", "Máy dùng tường lửa khác (" + others + "). Nếu bạn bè không vào được phòng, hãy mở nó và cho phép HLTPlay cùng game nhận kết nối.", false);
                return FirewallHint("Tường lửa Windows đang tắt", "Tường lửa Windows đang tắt ở mọi loại mạng. Vẫn chơi bình thường, không bắt buộc bật. Nên bật nếu nhóm có người lạ, vì người chung nhóm chạm được vào những gì máy này đang mở cho mạng (ví dụ thư mục chia sẻ).", "firewall-on");
            }
            var missing = new List<string>();
            var blocked = new List<string>();
            foreach (string p in programs)
            {
                SetupFwState st = SetupFirewall.Judge(snap, p);
                if (st == SetupFwState.Blocked) blocked.Add(Path.GetFileName(p));
                else if (st != SetupFwState.Allowed) missing.Add(Path.GetFileName(p));
            }
            if (missing.Count == 0 && blocked.Count == 0)
                return Item("firewall", CheckLevel.Ok, "Tường lửa đã cho phép", "Tường lửa Windows đã cho chương trình và game nhận kết nối." + (others != null ? " Máy còn có tường lửa khác (" + others + "): nếu bạn bè không vào được phòng, hãy cho phép cả ở đó." : ""), false);
            string stops = string.Join(", ", blocked.ToArray()), lacks = string.Join(", ", missing.ToArray());
            string say = blocked.Count > 0 && missing.Count > 0 ? "Tường lửa Windows đang chặn " + stops + " và chưa cho phép " + lacks + " nhận kết nối"
                : blocked.Count > 0 ? "Tường lửa Windows đang chặn " + stops + " nhận kết nối" : "Tường lửa Windows chưa cho phép " + lacks + " nhận kết nối";
            say += " nên bạn bè có thể không vào được phòng của bạn. Không bắt buộc. Muốn cho phép thì bấm nút dưới đây (Windows hỏi quyền quản trị một lần).";
            if (others != null) say += " Máy còn có tường lửa khác (" + others + "), có thể phải cho phép cả ở đó.";
            return FirewallHint(blocked.Count > 0 ? "Tường lửa đang chặn" : "Tường lửa chưa cho phép", say, "firewall-allow");
        }

        /// <summary>A recommendation with its own button; "Sửa giúp tôi" leaves the firewall alone.</summary>
        static CheckItem FirewallHint(string title, string detail, string action)
        {
            CheckItem i = Item("firewall", CheckLevel.Warn, title, detail, false);
            i.Action = action;
            return i;
        }

        // ------------------------------------------------------------------ repair with admin rights
        internal SetupFacts Gather(string gameDir)
        {
            var f = new SetupFacts();
            f.SystemDir = SystemToolsDir();
            f.DirectPlayOk = DirectPlayPresent();
            GameInstall game = Inspect(gameDir);
            f.Programs = Programs(game);
            SetupFwSnapshot snap = SetupFirewall.ReadMachine(0);
            foreach (string p in f.Programs) if (SetupFirewall.BlockedAppTexts(snap, p).Count > 0) f.BlockedPrograms.Add(p);
            if (NeedsCdPath(game)) f.CdPathValue = game.Dir.TrimEnd('\\') + "\\";
            return f;
        }

        static bool IsAdmin()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                    return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch (Exception) { return false; }
        }

        /// <summary>Runs one program without a window, with a time limit. -1 = did not start or did not end in time.</summary>
        static int Run(SetupStep s, out string tail)
        {
            tail = "";
            var sb = new StringBuilder();
            try
            {
                var psi = new ProcessStartInfo(s.File, s.Args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = new Process())
                {
                    p.StartInfo = psi;
                    DataReceivedEventHandler h = delegate(object o, DataReceivedEventArgs e)
                    {
                        if (string.IsNullOrEmpty(e.Data)) return;
                        lock (sb) { if (sb.Length > 4000) sb.Remove(0, 2000); sb.Append(e.Data.Trim()).Append(" | "); }
                    };
                    p.OutputDataReceived += h;
                    p.ErrorDataReceived += h;
                    p.Start();
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    if (!p.WaitForExit(s.TimeoutMs))
                    {
                        try { p.Kill(); } catch (Exception) { }        // our own child
                        lock (sb) tail = "quá " + (s.TimeoutMs / 1000) + " giây chưa xong, đã dừng. " + sb;
                        return -1;
                    }
                    p.WaitForExit();
                    lock (sb) tail = sb.ToString();
                    return p.ExitCode;
                }
            }
            catch (Exception e)
            {
                tail = "không chạy được: " + e.Message;
                return -1;
            }
        }

        static bool DismNoSource(int code)
        {
            uint c = unchecked((uint)code);
            return c == 0x800F0906 || c == 0x800F081F || c == 0x800F0907 || c == 0x80072EE7 || c == 0x80072EFD || c == 0x80072EE2 || c == 0x8024402C || c == 0x80240438 || c == 0x8024401C;
        }

        public int RunElevatedSetup(string gameDir, bool firewall)
        {
            try
            {
                SetupLog.SetFileIfUnset(Path.Combine(SettingsStore.DefaultProfileDir(), "setup.log"));
                SetupLog.Write("admin", (firewall ? "bắt đầu cho phép qua tường lửa cho " : "bắt đầu sửa máy cho ") + gameDir);
                if (!IsAdmin())
                {
                    SetupLog.Write("admin", "không có quyền quản trị, dừng");
                    return ExitNotAdmin;
                }
                List<SetupStep> steps = SetupPlan.Build(Gather(gameDir), firewall);
                int result = ExitOk;
                foreach (SetupStep s in steps)
                {
                    if (s.Tag == "cdpath")
                    {
                        try
                        {
                            using (RegistryKey root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32))
                            using (RegistryKey k = root.CreateSubKey(SetupPlan.CdKey))
                            {
                                if (string.IsNullOrEmpty(k.GetValue("CDPath") as string)) k.SetValue("CDPath", s.RegValue, RegistryValueKind.String);   // never replaces a value
                            }
                            SetupLog.Write("admin", s.What + ": xong (" + s.RegValue + ")");
                        }
                        catch (Exception e) { SetupLog.Write("admin", s.What + ": LỖI " + e.Message); }
                        continue;
                    }
                    string tail;
                    int code = Run(s, out tail);
                    SetupLog.Write("admin", s.What + ": mã " + code + " : " + s + (code != 0 ? " : " + Text.Short(tail, 600) : ""));
                    if (code == 0 || s.IgnoreExit) continue;
                    if (s.Tag == "dism")
                    {
                        if (code == 3010) { if (result == ExitOk) result = ExitRestart; }
                        else result = DismNoSource(code) ? ExitDismNoSource : ExitDismFailed;
                    }
                    else if (result == ExitOk || result == ExitRestart) result = ExitFirewallFailed;
                }
                SetupLog.Write("admin", "kết thúc sửa máy, mã " + result);
                return result;
            }
            catch (Exception e)
            {
                SetupLog.Write("admin", "LỖI sửa máy: " + e);
                return ExitUnexpected;
            }
        }

        /// <summary>Vietnamese sentence for an exit code of RunElevatedSetup; null for 0.</summary>
        public static string ExitText(int code) { return ExitText(code, "Sửa giúp tôi"); }
        static string ExitText(int code, string button)
        {
            switch (code)
            {
                case ExitOk: return null;
                case ExitRestart: return "Đã bật DirectPlay. Hãy khởi động lại máy rồi mở lại chương trình.";
                case ExitNotAdmin: return "Chưa có quyền quản trị nên chưa làm được. Hãy bấm «" + button + "» lại và chọn Có (Yes) ở hộp hỏi của Windows.";
                case ExitDismNoSource: return "Windows không tải được DirectPlay. Hãy kết nối Internet rồi bấm «Sửa giúp tôi» lại; hoặc tự bật: Control Panel > Programs > Turn Windows features on or off > Legacy Components > DirectPlay.";
                case ExitDismFailed: return "Windows không bật được DirectPlay. Hãy khởi động lại máy rồi bấm «Sửa giúp tôi» lại; hoặc tự bật: Control Panel > Programs > Turn Windows features on or off > Legacy Components > DirectPlay.";
                case ExitFirewallFailed: return "Không đổi được tường lửa. Hãy bấm «" + button + "» lại; nếu vẫn lỗi, hãy tự cho phép HLTPlay và game trong Windows Defender Firewall > Allow an app.";
                default: return "Việc sửa máy chưa xong (mã " + code + "). Hãy bấm «" + button + "» lại.";
            }
        }

        public string FixWithAdmin(string gameDir) { return Elevate(gameDir, null, "Sửa giúp tôi"); }
        public string AllowFirewall(string gameDir) { return Elevate(gameDir, "--firewall-allow", "Cho phép qua tường lửa"); }
        public string TurnOnFirewall(string gameDir) { return Elevate(gameDir, "--firewall-on", "Bật tường lửa"); }

        /// <summary>Elevated: the Windows firewall on for all kinds of networks. The rules for our programs are added before.</summary>
        public static int EnableWindowsFirewall()
        {
            try
            {
                var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "netsh.exe"), "advfirewall set allprofiles state on") { UseShellExecute = false, CreateNoWindow = true };
                using (Process p = Process.Start(psi))
                {
                    int code = p.WaitForExit(30000) ? p.ExitCode : -1;
                    SetupLog.Write("admin", "bật tường lửa Windows -> " + code);
                    return code == 0 ? ExitOk : ExitFirewallFailed;
                }
            }
            catch (Exception e) { SetupLog.Write("admin", "bật tường lửa: LỖI " + e.Message); return ExitFirewallFailed; }
        }

        /// <summary>firewall = the switch for the firewall part, null = everything else.</summary>
        string Elevate(string gameDir, string firewall, string button)
        {
            try
            {
                string self = SelfExe();
                if (self == null || !File.Exists(self)) return "Không tìm thấy file chương trình để chạy với quyền quản trị. Hãy mở lại HLTPlay rồi thử lại.";
                string dir = SetupFiles.NormalizeDir(gameDir) ?? "";
                if (dir.EndsWith("\\", StringComparison.Ordinal)) dir += "\\";      // a backslash before the closing quote would swallow it
                string args = "--setup \"" + dir + "\"" + (firewall != null ? " " + firewall : "");
                SetupLog.Write("admin", "xin quyền quản trị: " + self + " " + args);
                int code;
                try
                {
                    if (StartElevated != null) code = StartElevated(self, args);
                    else
                    {
                        var psi = new ProcessStartInfo(self, args);
                        psi.UseShellExecute = true;
                        psi.Verb = "runas";
                        using (Process p = Process.Start(psi))
                        {
                            if (p == null) return "Windows không chạy được chương trình với quyền quản trị. Hãy thử lại.";
                            if (!p.WaitForExit(15 * 60 * 1000))
                            {
                                SetupLog.Write("admin", "quá 15 phút chưa xong");
                                return "Việc sửa máy chạy quá 15 phút chưa xong (Windows có thể đang tải DirectPlay). Hãy chờ thêm vài phút rồi bấm kiểm tra lại.";
                            }
                            code = p.ExitCode;
                        }
                    }
                }
                catch (Win32Exception e)
                {
                    SetupLog.Write("admin", "không lên được quyền quản trị: " + e.NativeErrorCode + " " + e.Message);
                    if (e.NativeErrorCode == 1223) return "Bạn đã bấm Không ở hộp hỏi của Windows nên chưa đổi gì. Hãy bấm «" + button + "» lại và chọn Có (Yes).";
                    return "Windows không cho chạy với quyền quản trị (" + e.Message + "). Hãy nhờ người có tài khoản quản trị của máy bấm «" + button + "».";
                }
                SetupLog.Write("admin", "tiến trình sửa máy kết thúc, mã " + code);
                if (code == ExitRestart) return ExitText(code);
                // the truth is what the machine looks like now, whatever the exit code of the whole "--setup" run was
                SetupReport rep = Check(gameDir, null);
                foreach (CheckItem i in rep.Items)
                {
                    if (firewall != null ? i.Key != "firewall" || i.Action == null : !i.Fixable || i.Level != CheckLevel.Bad) continue;
                    if (code != ExitOk) return ExitText(code, button);
                    if (firewall != null && !i.Title.StartsWith("Tường lửa", StringComparison.Ordinal)) continue;       // cannot be read: believe the exit code
                    return "Vẫn chưa được: " + i.Title + ". " + i.Detail;
                }
                return null;
            }
            catch (Exception e)
            {
                SetupLog.Write("admin", "LỖI FixWithAdmin: " + e);
                return "Không sửa được (" + e.Message + "). Hãy thử lại.";
            }
        }
    }
}
