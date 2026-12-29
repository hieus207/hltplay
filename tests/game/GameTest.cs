// GameTest.cs : checks of the game part that need no game.
//   GameTest.exe bytes <file written by refbytes.py>   our assembler and the routines taken over from ref/ give the reference bytes
//   GameTest.exe rows                                  runs the code that gives everybody his row of the lobby, in this process
//   GameTest.exe local <work dir>                      registry backup/restore on a test key, ini file, checks of the launch options
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using DeCheLan;
using DeCheLan.GameCtl;

static class GameTest
{
    static int _bad;
    static void Check(string what, bool ok) { Console.WriteLine((ok ? "ok   " : "FAIL ") + what); if (!ok) _bad++; }
    static string Hex(byte[] b) { return BitConverter.ToString(b).Replace("-", "").ToLowerInvariant(); }

    const uint M = 0x50000000, D = M + 0x1000;

    // ref/hook.py step() and ref/auto.py code(), written with GameAsm: they are not part of the product, they test the assembler
    static byte[] RefStep()
    {
        uint AP = D + 0x28, COMM = 0x585df8, GAME = 0x585e88, TARGET = D, SAVERES = D + 4, COUNT = D + 8, LAST = D + 12, S1 = D + 16, S2 = D + 20, S3 = D + 24, LOG = M + 0x10000, SNAME = D + 0x40;
        GameAsm a = new GameAsm(M);
        a.X("56 57 53 8BF1");
        a.X("833D", AP).B(1).J("0F84", "ap").X("833D", AP).B(2).J("0F85", "go");
        a.X("A1", COMM).X("83B8", 0x1558).B(5).J("0F84", "res");
        a.X("8B80", 0x14d4).X("83B8", 0x124).B(0).J("0F84", "go");
        a.X("C7460C", 0).X("0FB6461D 5B 5F 5E C3").L("res").X("C705", AP, 0).J("E9", "go");
        a.L("ap").X("8B0D", COMM).X("83B9", 0x1558).B(5).J("0F85", "go").X("C705", AP, 2);
        a.X("FFB1", 0x10e0).Rel("E8", 0x424080).L("go").X("8BCE");
        a.Rel("E8", 0x520380).X("8BF8");
        a.X("8B4604").X("3B05", LAST).J("0F84", "end").X("A3", LAST);
        a.X("68", S3).X("68", S2).X("68", S1).X("8B0D", GAME).Rel("E8", 0x41c270);
        a.X("8B1D", COMM).X("8B9B", 0x10c8);
        a.X("8B15", COUNT).X("81FA", 120000).J("0F83", "norec");
        a.X("FF05", COUNT).X("6BD218").X("81C2", LOG).X("891A");
        a.X("8B4604 894204").X("8B4678 894208");
        a.X("A1", S1).X("89420C").X("A1", S2).X("894210").X("A1", S3).X("894214");
        a.L("norec").X("3B1D", TARGET).J("0F85", "end");
        a.X("C705", TARGET, 0).X("68", SNAME).X("8BCE 8B06").X("FF90", 0xd8).X("0FB6C0").X("A3", SAVERES);
        a.L("end").X("8BC7 5B 5F 5E C3");
        return a.Done();
    }

    static byte[] RefAuto()
    {
        uint NEXT = D + 0x100, INTV = NEXT + 4, T0 = NEXT + 8, DUR = NEXT + 12, MAXD = NEXT + 16, NS = NEXT + 20, RES = NEXT + 24, NAME = D + 0x140, DIG = NAME + 8, TGT = 0x7da8cc;
        GameAsm a = new GameAsm(M + 0x800);
        a.X("56 57 8BF1").Rel("E8", M).X("8BF8");
        a.X("8B4604").X("3B05", NEXT).J("0F82", "end").X("0305", INTV).X("A3", NEXT);
        a.X("FF15", TGT).X("A3", T0);
        a.X("68", NAME).X("8BCE 8B06").X("FF90", 0xd8).X("0FB6C0").X("A3", RES);
        a.X("FF15", TGT).X("2B05", T0).X("A3", DUR).X("3B05", MAXD).J("0F86", "m").X("A3", MAXD).L("m");
        a.X("FF05", NS).X("FE05", DIG).X("803D", DIG).B(0x35);
        a.J("0F82", "end").X("C605", DIG).B(0x30);
        a.L("end").X("8BC7 5F 5E C3");
        return a.Done();
    }

    [DllImport("kernel32.dll")] static extern IntPtr VirtualAlloc(IntPtr at, IntPtr size, uint type, uint protect);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void Run0();

    /// <summary>Runs GameCode.RowByName in this process together with the original bytes of the game around it: comm object, message and registers as in the host's handler. Returns the row; bad = a register was changed.</summary>
    static int NewRow(string name, int[] states, int max, List<KeyValuePair<int, string>> rows, bool hook, out bool bad)
    {
        IntPtr p = VirtualAlloc(IntPtr.Zero, (IntPtr)0x8000, 0x3000, 0x40); uint m = (uint)p.ToInt32(), comm = m + 0x2000, msg = m + 0x1000, str = m + 0x1100, res = m + 0x1200, stub = m + 0x400;
        for (int i = 0; i < 9; i++) Marshal.WriteInt32((IntPtr)(comm + 0x16d4 + 4 * i), states[i]);
        Marshal.WriteInt32((IntPtr)(msg + 0x20), (int)(name == null ? 0 : str)); if (name != null) Marshal.Copy(Encoding.ASCII.GetBytes(name + "\0"), 0, (IntPtr)str, name.Length + 1);
        GameAsm a = new GameAsm(m);
        a.X("60 83EC40").X("C7442424", msg).X("BD", comm).X("BF", 0x77777777).X("BA", 3).X("B8", (uint)max).X("BB", 1).X("8BF3");
        int at = a.Done().Length; uint back = m + (uint)at + 21;
        if (hook) a.Rel("E8", stub).X("90"); else a.X(BitConverter.ToString(GameRules.FreeRowBytes, 0, 6).Replace("-", ""));
        a.X(BitConverter.ToString(GameRules.FreeRowBytes, 6, 15).Replace("-", ""));
        a.X("8935", res).X("8915", res + 4).X("893D", res + 8).X("892D", res + 12).X("891D", res + 16).X("A3", res + 20).X("8925", res + 24).X("83C440 8925", res + 28).X("61 C3");
        byte[] code = a.Done(); Marshal.Copy(code, 0, p, code.Length);
        byte[] s = GameCode.RowByName(stub, back, rows); Marshal.Copy(s, 0, (IntPtr)stub, s.Length);
        ((Run0)Marshal.GetDelegateForFunctionPointer(p, typeof(Run0)))();
        int[] r = new int[8]; Marshal.Copy((IntPtr)res, r, 0, 8);
        bad = r[1] != 3 || r[2] != 0x77777777 || r[3] != (int)comm || r[4] != 1 || r[5] != max || r[7] - r[6] != 0x40;
        return r[0];
    }

    /// <summary>Values measured in real games on 29/12: score screen in the running and in the paused match, "Quit Game", end of a match.</summary>
    static void Leaving()
    {
        Check("score screen in the running match: still there", !GameRules.HasLeft("Achievements Screen", 4, 5));
        Check("score screen in the paused match: still there", !GameRules.HasLeft("Achievements Screen", 4, 4));
        Check("Quit Game: gone before the score screen", GameRules.HasLeft("Status Screen", 4, 3));
        Check("Quit Game: score screen after it", GameRules.HasLeft("Achievements Screen", 0, 3));
        Check("score screen after the end", GameRules.HasLeft("Achievements Screen", 5, 5));
        Check("in the match", !GameRules.HasLeft("Game Screen", 4, 5) && !GameRules.HasLeft("Status Screen", 4, 5));
        Check("back in the menu", GameRules.HasLeft("Main Menu", 0, 0));
    }

    static void Rows()
    {
        List<KeyValuePair<int, string>> t = new List<KeyValuePair<int, string>>();
        string[] n = { "Khanh123", "B", "Khanh", "Nguyen Van Long", "Same", "Same", "h" }; for (int i = 0; i < n.Length; i++) t.Add(new KeyValuePair<int, string>(i + 2, n[i]));
        int[] free = { 0, 2, 0, 0, 0, 0, 0, 0, 0 }; bool bad;
        for (int i = 0; i < n.Length; i++) { int want = n[i] == "Same" ? 6 : i + 2, r = NewRow(n[i], free, 8, t, true, out bad); Check(n[i] + " gets row " + want + ": " + r + (bad ? ", registers changed" : ""), r == want && !bad); }
        int q = NewRow("Same", new int[] { 0, 2, 0, 0, 0, 0, 2, 0, 0 }, 8, t, true, out bad); Check("second one with the same name gets the other row: " + q, q == 7 && !bad);
        q = NewRow("Khanh12", free, 8, t, true, out bad); Check("unknown name: first free row " + q, q == 2 && !bad);
        q = NewRow("b", free, 8, t, true, out bad); Check("other letters are another name: " + q, q == 2 && !bad);
        q = NewRow(null, free, 8, t, true, out bad); Check("no name: " + q, q == 2 && !bad);
        q = NewRow("B", new int[] { 0, 2, 0, 2, 0, 0, 0, 0, 0 }, 8, t, true, out bad); Check("his row is taken: first free one " + q, q == 2 && !bad);
        q = NewRow("h", free, 4, t, true, out bad); Check("more rows than the room has: " + q, q == 2 && !bad);
        q = NewRow("B", new int[] { 0, 2, 2, 2, 2, 2, 2, 2, 2 }, 8, t, true, out bad); Check("everything full: " + q, q == 0 && !bad);
        q = NewRow("B", free, 8, t, false, out bad); Check("without our code the game gives the first free one: " + q, q == 2 && !bad);
    }

    static void Bytes(string file)
    {
        Dictionary<string, string> want = new Dictionary<string, string>();
        foreach (string line in File.ReadAllLines(file)) { int eq = line.IndexOf('='); if (eq > 0) want[line.Substring(0, eq)] = line.Substring(eq + 1); }
        GameLayout y = new GameLayout(M);
        Check("assembler: ref step()   " + want["step"].Length / 2 + " bytes", Hex(RefStep()) == want["step"]);
        Check("assembler: ref auto code()", Hex(RefAuto()) == want["auto"]);
        Check("product Load()    = ref load()", Hex(GameCode.Load(y)) == want["load"]);
        Check("product GetText() = ref getstr()", Hex(GameCode.GetText(y)) == want["getstr"]);
        Check("product Fill()    = ref fill()", Hex(GameCode.Fill(y)) == want["fill"]);
        Check("product FillJump / LoadCall", Hex(GameCode.FillJump(y)) == want["filljump"] && Hex(GameCode.LoadCall(y)) == want["loadcall"]);
        byte[] tab, lines, txt;
        GameCode.Texts(y, true, "4:30", "15:00 25/12", out tab, out lines, out txt);
        Check("product texts (load) = ref table, lines, strings", Hex(tab) == want["tab_load"] && Hex(lines) == want["lines_load"] && Hex(txt) == want["txt_load"]);
        GameCode.Texts(y, false, "", "", out tab, out lines, out txt);
        Check("product texts (new)  = ref table, lines, strings", Hex(tab) == want["tab_new"] && Hex(lines) == want["lines_new"] && Hex(txt) == want["txt_new"]);
        uint remote;
        byte[] step = GameCode.Step(y, y.AutoName + 16, 5, out remote);
        Check("product Step() builds: " + step.Length + " bytes, thread routine at +" + (remote - y.Step).ToString("x") + " (new code, no reference to compare)", step.Length > 200 && remote > y.Step && remote < y.Step + step.Length);
        GameLayout y2 = new GameLayout(0x03210000); uint r2;
        Check("product Step() at another base has the same length", GameCode.Step(y2, y2.AutoName + 16, 5, out r2).Length == step.Length && r2 - y2.Step == remote - y.Step);
        Check("map of the room: 8 people Gigantic, fewer Large", GameRules.MapFor(8) == 5 && GameRules.MapFor(7) == 3 && GameRules.MapFor(2) == 3 && GameRules.MapFor(1) == 3);
        Check("keep the map size when the old settings come back", Hex(GameCode.KeepMap(M)) == "8b4c2404ffb17c0a000051ff15afc07e008b0d885e5800b8f0785000ffd0c20400");
        uint open; byte[] cloak = GameCode.Cloak(M, 0x11111111, 0x22222222, out open);
        Check("cloak: tool window before the window is shown", Hex(cloak).Contains("6aecff7508ff1528a87d000d80000000506aecff7508ff1550a87d006a04ff7508ff15f4a77d00"));
        File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file)), "cloak.bin"), cloak);
    }

    static void Local(string work)
    {
        Directory.CreateDirectory(work);
        GameLog log = new GameLog(Path.Combine(work, "test.log"));
        // registry: on a key of our own
        string key = @"Software\DeCheLAN-test\Age of Empires\1.00", file = Path.Combine(work, "reg-backup.txt");
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\DeCheLAN-test", false);
        if (File.Exists(file)) File.Delete(file);
        using (RegistryKey k = Registry.CurrentUser.CreateSubKey(key))
        {
            k.SetValue("Screen Size", 0x780, RegistryValueKind.DWord);
            k.SetValue("Default Age of Empires Multiplayer Service", @"@%SystemRoot%\system32\dpwsockx.dll,-3000", RegistryValueKind.String);
            k.SetValue("Default Age Of Empires Player Name", "555", RegistryValueKind.String);
            k.SetValue("Other", "stays", RegistryValueKind.String);
        }
        Dictionary<string, object> v = new Dictionary<string, object>();
        v["Screen Size"] = 1366; v["Default Age of Empires Multiplayer Service"] = "X"; v["Default Age Of Empires Player Name"] = "Tuan"; v["Default Age Of Empires MP Gamename"] = "lan1";
        GameRegistry a = new GameRegistry(key, file, log), b = new GameRegistry(key, Path.Combine(work, "reg-backup-b.txt"), log);
        a.Set(v);
        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(key))
            Check("registry: values set, backup file written", (int)k.GetValue("Screen Size") == 1366 && (string)k.GetValue("Default Age Of Empires MP Gamename") == "lan1" && File.Exists(file));
        v["Default Age Of Empires Player Name"] = "Hai"; b.Set(v);                       // a second driver in the same process
        a.Release();
        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(key))
            Check("registry: first of two drivers ends, nothing restored yet", (string)k.GetValue("Default Age Of Empires Player Name") == "Hai" && File.Exists(file));
        b.Release();
        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(key))
            Check("registry: last driver ends, all old values back, value that was not there removed, backup file gone",
                (int)k.GetValue("Screen Size") == 0x780 && (string)k.GetValue("Default Age Of Empires Player Name") == "555" && k.GetValue("Default Age Of Empires MP Gamename") == null
                && (string)k.GetValue("Default Age of Empires Multiplayer Service", null, RegistryValueOptions.DoNotExpandEnvironmentNames) == @"@%SystemRoot%\system32\dpwsockx.dll,-3000"
                && k.GetValueKind("Default Age of Empires Multiplayer Service") == RegistryValueKind.String && (string)k.GetValue("Other") == "stays" && !File.Exists(file));
        a.Set(v);                                                                       // crash of the client: the file stays, the next start restores
        GameRegistry c = new GameRegistry(key + "-other", file, log); c.RestoreLeftover();
        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(key))
            Check("registry: a backup for another key is not applied", (int)k.GetValue("Screen Size") == 1366 && File.Exists(file));
        string kept = File.ReadAllText(file); a.Release(); File.WriteAllText(file, kept);
        using (RegistryKey k = Registry.CurrentUser.CreateSubKey(key)) k.SetValue("Screen Size", 1366, RegistryValueKind.DWord);
        new GameRegistry(key, file, log).RestoreLeftover();
        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(key))
            Check("registry: backup left over from a crash is restored at the next start", (int)k.GetValue("Screen Size") == 0x780 && !File.Exists(file));
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\DeCheLAN-test", false);
        Check("registry: test key removed", Registry.CurrentUser.OpenSubKey(@"Software\DeCheLAN-test") == null);

        // ini
        string ini = GameFiles.DdrawIni("[ddraw]\nwindowed=false\nfullscreen=true\nrenderer=opengl\nborder=false\n\n[other]\nwindowed=false\n", DisplayMode.Window);
        Check("ini: our keys replace those of the folder inside [ddraw] only, the rest stays",
            ini.Contains("renderer=opengl") && ini.Contains("windowed=true") && ini.Contains("fullscreen=false") && ini.Contains("border=true") && ini.Contains("no_compat_warning=true")
            && ini.IndexOf("windowed=true") < ini.IndexOf("[other]") && ini.IndexOf("windowed=false") > ini.IndexOf("[other]") && !ini.Contains("fullscreen=true"));
        ini = GameFiles.DdrawIni(null, DisplayMode.Borderless);
        Check("ini: without a folder ini, borderless", ini.StartsWith("[ddraw]\r\nrenderer=gdi\r\n") && ini.Contains("windowed=true") && ini.Contains("fullscreen=true") && ini.Contains("border=false"));

        ini = GameFiles.DdrawIni("[ddraw]\nwindowed=true\nfullscreen=false\nborder=true\nrenderer=auto\n", DisplayMode.Full);
        Check("ini: full screen only turns the window off", ini.Contains("windowed=false") && !ini.Contains("windowed=true") && ini.Contains("fullscreen=false") && ini.Contains("border=true") && ini.Contains("renderer=auto"));
        Check("width: full screen 1920x1080 -> 1920", GameRules.PickWidth(new int[] { 1366, 1600, 1920 }, DisplayMode.Full, false, 0, 1920, 1080) == 1920);

        // launch options
        string exe = Path.Combine(work, "Empiresx.exe"); File.WriteAllText(exe, "x");
        Directory.CreateDirectory(Path.Combine(work, "savegame")); File.WriteAllText(Path.Combine(Path.Combine(work, "savegame"), "lan_1a2b3c4d_02_3.gmx"), "x");
        Func<GameLaunch> good = delegate
        {
            return new GameLaunch { Variant = new GameVariant { ExePath = exe, Kind = GameKind.R2R, Widths = new int[] { 640, 800, 1024 } }, PlayerName = "Tuan", SessionName = "lan1a2b3c4d02",
                CreatesSession = false, HostIp = "10.147.17.5", ExpectedNumber = 2, TotalPlayers = 2, SavePrefix = "lan_1a2b3c4d_02_", SaveSlots = 5, SaveIntervalMs = 30000 };
        };
        GameLaunch o = good(); Check("options: a good joiner", GameRules.Validate(o) == null);
        o = good(); o.PlayerName = "Tuấn"; Check("options: name with diacritics refused", GameRules.Validate(o) != null);
        o = good(); o.HostIp = "10.147.17"; Check("options: joiner without a full address refused", GameRules.Validate(o) != null);
        o = good(); o.CreatesSession = true; o.HostIp = null; Check("options: creator needs no address", GameRules.Validate(o) == null);
        o = good(); o.FirstSlot = 5; Check("options: first slot outside the slots refused", GameRules.Validate(o) != null);
        o = good(); o.LoadFile = "lan_1a2b3c4d_02_3.gmx"; o.LoadWorldPlayer = 2; Check("options: load of a file that is there", GameRules.Validate(o) == null && GameRules.LoadNumberProblem(o) == null);
        o.LoadWorldPlayer = 3; Check("options: join order 2 but player 3 of the save is reported", GameRules.LoadNumberProblem(o) != null);
        o = good(); o.LoadFile = "missing.gmx"; o.LoadWorldPlayer = 1; Check("options: load of a missing file refused", GameRules.Validate(o) != null);
        o = good(); o.Variant.ExePath = Path.Combine(work, "nothere.exe"); Check("options: missing exe refused", GameRules.Validate(o) != null);
        Check("width: window 1920x1080 HD set 1 -> 1600", GameRules.PickWidth(new int[] { 1366, 1600, 1920 }, DisplayMode.Window, false, 0, 1920, 1080) == 1600);
        Check("width: borderless 1920x1080 HD set 1 -> 1920", GameRules.PickWidth(new int[] { 1366, 1600, 1920 }, DisplayMode.Borderless, false, 0, 1920, 1080) == 1920);
        Check("width: R2R on 1366x768 window -> 800, asked 1024 -> 1024", GameRules.PickWidth(new int[] { 640, 800, 1024 }, DisplayMode.Window, true, 0, 1366, 768) == 800 && GameRules.PickWidth(new int[] { 640, 800, 1024 }, DisplayMode.Window, true, 1024, 1366, 768) == 1024);

        // driver without a game: a bad start ends in Failed with a text, nothing hangs
        GameDriver d = new GameDriver(Path.Combine(work, "drv"), Path.Combine(work, "test.log"), null);
        int events = 0; d.Changed += delegate { events++; };
        o = good(); o.Variant.ExePath = Path.Combine(work, "nothere.exe"); d.Launch(o);
        for (int i = 0; i < 40 && d.Status.Phase != GamePhase.Failed; i++) System.Threading.Thread.Sleep(50);
        Check("driver: start with a missing exe -> Failed with a Vietnamese text, Changed raised (" + events + ")", d.Status.Phase == GamePhase.Failed && d.Status.Error != null && d.Status.Error.Contains("Không thấy") && events >= 2);
        d.Close();
        Check("driver: Close after a failed start returns, phase " + d.Status.Phase, d.Status.Phase == GamePhase.Failed);
        d.Dispose();
    }

    static int Main(string[] a)
    {
        try
        {
            if (a.Length == 2 && a[0] == "bytes") Bytes(a[1]);
            else if (a.Length == 1 && a[0] == "rows") { Rows(); Leaving(); }
            else if (a.Length == 2 && a[0] == "local") Local(a[1]);
            else { Console.WriteLine("GameTest bytes <file> | local <dir> | rows"); return 2; }
        }
        catch (Exception e) { Console.WriteLine("FAIL exception: " + e); _bad++; }
        Console.WriteLine(_bad == 0 ? "ALL OK" : _bad + " FAILED");
        return _bad == 0 ? 0 : 1;
    }
}
