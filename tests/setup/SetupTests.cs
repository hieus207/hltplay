// SetupTests.cs : small check of the setup part. Reads the real game folders (read only) and writes only below build\setup\tmp.
// Needs copies of the game at the places named below.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using DeCheLan;

static class SetupTests
{
    static int _fail, _ok;

    static void Check(bool cond, string what)
    {
        if (cond) _ok++;
        else { _fail++; Console.WriteLine("  FAIL: " + what); }
    }

    static byte[] FakeSave(int clockMs, int seed)
    {
        var raw = new byte[6000];
        new Random(seed).NextBytes(raw);
        for (int i = 0; i < 64; i++) raw[i] = 0;
        raw[0] = (byte)'V'; raw[1] = (byte)'E'; raw[2] = (byte)'R'; raw[3] = (byte)' '; raw[4] = (byte)'8'; raw[5] = (byte)'.'; raw[6] = (byte)'6';
        BitConverter.GetBytes(clockMs).CopyTo(raw, 12);
        BitConverter.GetBytes((short)1).CopyTo(raw, 49);
        BitConverter.GetBytes((short)3).CopyTo(raw, 51);
        for (int i = 3000; i < 6000; i++) raw[i] = (byte)(i / 100);          // something the compressor can shorten
        using (var ms = new MemoryStream())
        {
            using (var z = new DeflateStream(ms, CompressionMode.Compress, true)) z.Write(raw, 0, raw.Length);
            return ms.ToArray();
        }
    }

    static void Put(string dir, string name, byte[] data, DateTime utc)
    {
        string p = Path.Combine(dir, name);
        File.WriteAllBytes(p, data);
        File.SetLastWriteTimeUtc(p, utc);
    }

    static int Main(string[] args)
    {
        Console.OutputEncoding = new System.Text.UTF8Encoding(false);
        string tmp = Path.GetFullPath(args.Length > 0 ? args[0] : @"build\setup\tmp");
        if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        Directory.CreateDirectory(tmp);
        SetupLog.SetFile(Path.Combine(tmp, "setup.log"));
        var svc = new SetupService();
        Stopwatch sw = Stopwatch.StartNew();

        Console.WriteLine("== real folders (read only)");
        string[] real = { @"E:\AoE-SaveTest", @"E:\AoE-SaveTest-R2R", @"E:\GPlay\Aoe-HD", @"C:\Program Files\XArena\Game\AoE-HD", @"C:\Program Files\XArena\Game\AOE1R", @"C:\Program Files\XArena", @"E:\AoE-SaveTest\savegame", @"C:\Windows\Fonts", @"Q:\khong\co" };
        var got = new Dictionary<string, GameInstall>();
        foreach (string d in real)
        {
            GameInstall g = svc.Inspect(d);
            got[d] = g;
            Console.WriteLine(d + " -> " + (g.Problem ?? (g.Kind + " @ " + g.Dir)));
            foreach (GameVariant v in g.Variants)
                Console.WriteLine("    " + v.ExePath.Substring(g.Dir.Length + 1) + " " + v.Kind + " " + v.DataFile + " nhóm " + v.DataGroup + " rộng " + string.Join("/", Array.ConvertAll(v.Widths, delegate(int x) { return x.ToString(); })) + (v.HasCncDdraw ? " cnc" : "") + (v.HasWndmode ? " wnd" : "") + (GameInspector.CdCheckActive(v.ExePath) ? " hỏi-CD" : ""));
        }
        Check(got[real[0]].Problem == null && got[real[0]].Kind == GameKind.HD, "AoE-SaveTest is HD");
        Check(got[real[1]].Problem == null && got[real[1]].Kind == GameKind.R2R, "AoE-SaveTest-R2R is R2R");
        Check(got[real[3]].Problem == null && got[real[3]].Kind == GameKind.HD && got[real[3]].Variants.Count >= 2, "XArena HD has two variants");
        Check(got[real[4]].Problem == null && got[real[4]].Kind == GameKind.R2R, "XArena AOE1R is R2R");
        Check(got[real[5]].Problem == null, "parent folder XArena resolves to a game");
        Check(got[real[6]].Problem == null && SetupFiles.SamePath(got[real[6]].Dir, real[0]), "sub-folder savegame resolves to the game");
        Check(got[real[7]].Problem != null && got[real[8]].Problem != null, "wrong folders give a problem text");
        bool hasN = false;
        foreach (GameVariant v in got[real[0]].Variants) if (v.DataGroup == "n") hasN = true;
        Check(hasN, "HD has group n");

        Console.WriteLine("== save names");
        string id; int att; string tag; char slot;
        Check(Text.SaveFileName("1a2b3c4d", 2, "", '0') == "lan_1a2b3c4d_02_0.gmx", "name of slot 0");
        Check(Text.ParseSaveName("lan_1a2b3c4d_02_0.gmx", out id, out att, out tag, out slot) && id == "1a2b3c4d" && att == 2 && tag == "" && slot == '0', "parse plain");
        Check(Text.ParseSaveName("LAN_1A2B3C4D_13ab_k.GMX", out id, out att, out tag, out slot) && att == 13 && tag == "ab" && slot == 'k', "parse tag");
        foreach (string bad in new[] { "lan_1a2b3c4d_02_0.gm", "lan_1a2b3c4g_02_0.gmx", "lan_1a2b3c4d_00_0.gmx", "lan_1a2b3c4d_02_z.gmx", "lan_1a2b3c4d_02.gmx", "mpauto_A0.gmx", "lan_.gmx", "lan_1a2b3c4d_02_0.gmx.tmp" })
            Check(!Text.ParseSaveName(bad, out id, out att, out tag, out slot), "foreign name refused: " + bad);
        Check(Text.ToGameName("Đặng Hiếu đẹp trai quá") == "Dang Hieu dep t" && Text.ToGameName("  ") == Text.GameNameFallback && Text.Clock(270000) == "4:30", "ToGameName and Clock");

        Console.WriteLine("== saves");
        string game = Path.Combine(tmp, "g"), save = Path.Combine(game, "savegame"), profile = Path.Combine(tmp, "profile");
        Directory.CreateDirectory(save);
        var store = new SaveStore(profile, "");
        store.SetGameDir(game);
        string realSave = @"E:\AoE-SaveTest\savegame\keep_4m30.gmx";
        if (File.Exists(realSave))
        {
            SaveInfo r = store.Inspect(realSave);
            Console.WriteLine("  keep_4m30.gmx -> " + (r == null ? "null" : Text.Clock(r.WorldTimeMs) + " " + r.Size + " byte"));
            Check(r != null && r.WorldTimeMs == 270010, "real save is read, clock 270010");
            byte[] whole = File.ReadAllBytes(realSave);
            var cut = new byte[whole.Length - 1000];
            Array.Copy(whole, cut, cut.Length);
            Check(SaveStore.Parse(cut) == null, "cut-off real save is refused");
            Check(store.Import(cut, new MatchRecord { MatchId = "aaaaaaaa" }, 1) == null, "Import refuses a cut-off save");
        }
        else Console.WriteLine("  (no real save on this PC)");

        DateTime old = DateTime.UtcNow.AddDays(-2);
        const string M = "1a2b3c4d";
        Put(save, "lan_" + M + "_01_0.gmx", FakeSave(30000, 1), old);
        Put(save, "lan_" + M + "_01_1.gmx", FakeSave(60000, 2), old.AddMinutes(1));
        Put(save, "lan_" + M + "_02_0.gmx", FakeSave(90000, 3), old.AddMinutes(2));
        Put(save, "lan_" + M + "_02_1.gmx", FakeSave(120000, 4), old.AddMinutes(3));
        Put(save, "lan_" + M + "_02_x.gmx", FakeSave(125000, 5), old.AddMinutes(4));
        byte[] broken = FakeSave(150000, 6);
        Array.Resize(ref broken, broken.Length / 2);
        Put(save, "lan_" + M + "_02_2.gmx", broken, old.AddMinutes(5));
        store.WriteMatch(new MatchRecord { MatchId = M, RoomName = "Phòng thử", StartedUtc = old, DataGroup = "n", Attempt = 2, DroppedAtMs = 100000, Players = new List<SavePlayer> { new SavePlayer { Number = 1, MemberId = "m1", Nickname = "An" }, new SavePlayer { Number = 2, MemberId = "m2", Nickname = "Tùng" } } });
        List<SaveInfo> list = store.List();
        foreach (SaveInfo s in list) Console.WriteLine("  " + Path.GetFileName(s.File) + " lần " + s.Attempt + " " + Text.Clock(s.WorldTimeMs));
        Check(list.Count == 3, "3 saves offered (after-drop and broken left out), got " + list.Count);
        Check(list.Count > 0 && list[0].Attempt == 2 && list[0].WorldTimeMs == 90000, "newest = attempt 2 at 1:30, not later than the drop");
        Check(list.Count == 3 && list[1].WorldTimeMs == 60000 && list[2].WorldTimeMs == 30000, "then attempt 1 newest first");
        Check(list.Count > 0 && list[0].Match != null && list[0].Match.Players.Count == 2 && list[0].Match.Players[0].Nickname == "An", "match record attached");
        SaveInfo k = list.Count > 0 ? store.Protect(list[0]) : null;
        Check(k != null && Path.GetFileName(k.File) == "lan_" + M + "_02_k.gmx" && k.Hash == list[0].Hash, "Protect writes slot k");
        Check(store.List().Count == 3, "protected copy is not listed twice");
        SaveInfo imp = store.Import(FakeSave(200000, 7), new MatchRecord { MatchId = "0badf00d", Attempt = 1 }, 1);
        Check(imp != null && Path.GetFileName(imp.File) == "lan_0badf00d_01_i.gmx" && store.ReadMatch("0badf00d") != null, "Import writes slot i and the record");

        Console.WriteLine("== prune");
        string[] foreign = { "keep_me.gmx", "lan_notours.gmx", "lan_zzzzzzzz_01_0.gmx", "lan_" + M + "_01b_0.gmx", "lan_" + M + "_01_0.gmx.bak", "default0.gam" };
        foreach (string f in foreign) Put(save, f, FakeSave(1000, 9), old.AddDays(-30));
        // M: attempt 1 (0:30, 1:00), attempt 2 (1:30 = k and slot 0, 2:00 after the drop, x 2:05, a broken one), attempt 3 (2:10)
        for (int i = 0; i < 6; i++) for (int n = 0; n < 5; n++) Put(save, "lan_0000000" + i + "_01_" + n + ".gmx", FakeSave(1000 * i + 60000 * (n + 1), (byte)(20 + 5 * i + n)), old.AddDays(-10 - i).AddMinutes(n));
        store.WriteMatch(new MatchRecord { MatchId = "00000005", Attempt = 1 }); store.WriteMatch(new MatchRecord { MatchId = "00000000", Attempt = 1 });
        File.SetLastWriteTimeUtc(Path.Combine(profile, "matches", "00000005.json"), old); File.SetLastWriteTimeUtc(Path.Combine(profile, "matches", "00000000.json"), old);
        Put(save, "lan_" + M + "_03_0.gmx", FakeSave(130000, 80), old.AddMinutes(9));
        MatchRecord third = new MatchRecord { MatchId = M, Attempt = 3 }; third.CarryDrops(store.ReadMatch(M)); store.WriteMatch(third);
        Check(store.ReadMatch(M).Past.Count == 1 && store.ReadMatch(M).Past[0].Attempt == 2 && store.ReadMatch(M).Past[0].DroppedAtMs == 100000, "the drop of attempt 2 stays known in attempt 3");
        File.SetLastWriteTimeUtc(Path.Combine(save, "lan_0badf00d_01_i.gmx"), old.AddMinutes(10));
        Put(save, "lan_" + M + "_03_1.gmx", FakeSave(1000, 81), DateTime.UtcNow.AddMinutes(-2));
        Func<string, bool> there = delegate(string f) { return File.Exists(Path.Combine(save, "lan_" + f + ".gmx")); };
        list = store.List();
        Check(list.Count == SaveLimits.Total, "at most 10 saves are offered: " + list.Count);
        Check(list.FindAll(delegate(SaveInfo q) { return q.MatchId == M; }).ConvertAll(delegate(SaveInfo q) { return q.WorldTimeMs; }).ToArray().Length == 3 && list[0].WorldTimeMs == 130000 && list[2].WorldTimeMs == 90000, "3 newest of a match, none from after the drop of an earlier attempt");
        store.Prune();
        foreach (string f in foreign) Check(File.Exists(Path.Combine(save, f)), "foreign file kept: " + f);
        Check(there(M + "_03_0") && there(M + "_03_1") && there(M + "_02_k"), "kept: what is offered");
        Check(!there(M + "_01_0") && !there(M + "_01_1") && !there(M + "_02_0") && !there(M + "_02_1") && !there(M + "_02_x") && !there(M + "_02_2"), "deleted: older ones, the second copy, those after the drop, the old broken one");
        Check(there("0badf00d_01_i") && there("00000000_01_4") && there("00000000_01_3") && there("00000000_01_2") && !there("00000000_01_1") && !there("00000000_01_0"), "3 newest of another match kept");
        Check(there("00000001_01_2") && there("00000001_01_4") && !there("00000001_01_1") && !there("00000002_01_4") && !there("00000005_01_4"), "older matches beyond 10 saves deleted");
        Check(store.ReadMatch("00000005") == null && store.ReadMatch("00000000") != null, "record of a match without saves deleted");
        Check(store.List().Count == SaveLimits.Total && Directory.GetFiles(save, "lan_????????_??_?.gmx").Length == SaveLimits.Total + 1, "10 files left");      // + the one of group zzzzzzzz, which is not ours
        Put(save, "lan_" + M + "_03_2.gmx", broken, DateTime.UtcNow.AddMinutes(-2)); Put(save, "lan_" + M + "_02_1.gmx", FakeSave(120000, 4), DateTime.UtcNow.AddMinutes(-5));
        Put(save, "lan_" + M + "_03_3.gmx", broken, DateTime.UtcNow.AddHours(-2));
        store.Prune();
        Check(there(M + "_03_2") && there(M + "_02_1") && there(M + "_03_3"), "never deleted: younger than 10 minutes, unreadable younger than a day");

        Console.WriteLine("== the save at the drop");
        MatchRecord dr = new MatchRecord { MatchId = M, Attempt = 2, DroppedAtMs = 100000, DropSaveMs = 105000 };
        Func<int, bool, int, bool> may = delegate(int att2, bool x, int t2) { return MatchRecord.Allows(dr, new SaveInfo { MatchId = M, Attempt = att2, AtDrop = x, WorldTimeMs = t2 }); };
        Check(may(2, true, 102000) && !may(2, true, 106000) && !may(2, false, 102000) && may(2, false, 100000) && may(1, false, 200000) && !may(1, true, 50000), "offered up to its limit, the regular ones only up to the drop");
        dr.DropSaveMs = 0; Check(!may(2, true, 99000) && may(2, false, 99000), "not offered when the game had already taken the player out");
        dr.DroppedAtMs = 0; Check(may(2, true, 99000), "«Lưu ngay» without a drop is offered");

        Console.WriteLine("== settings");
        var st = new SettingsStore(profile);
        Settings a = st.Load();
        a.Nickname = "An"; a.GroupCode = "abcd-1234"; a.GameDir = game; a.Display = DisplayMode.Borderless;
        st.Save(a);
        Settings b = new SettingsStore(profile).Load();
        Check(Text.IsHex(a.ClientId, 32) && b.ClientId == a.ClientId && b.Nickname == "An" && b.GroupCode == "abcd-1234" && b.Display == DisplayMode.Borderless, "settings round trip with GroupCode");
        Settings all = new Settings { ClientId = a.ClientId }; string lost = "";
        foreach (System.Reflection.FieldInfo f in typeof(Settings).GetFields())
            if (f.Name != "ClientId") f.SetValue(all, f.FieldType == typeof(string) ? (object)("x" + f.Name) : f.FieldType == typeof(int) ? 7 : f.FieldType == typeof(bool) ? (object)true : DisplayMode.Window);
        st.Save(all); Settings back = new SettingsStore(profile).Load();
        foreach (System.Reflection.FieldInfo f in typeof(Settings).GetFields()) if (!Equals(f.GetValue(all), f.GetValue(back))) lost += " " + f.Name;
        Check(lost == "", "every setting survives a new start; lost:" + lost); st.Save(a);
        File.WriteAllText(Path.Combine(profile, "settings.json"), "{ \"clientId\": \"");
        Settings c = new SettingsStore(profile).Load();
        Check(c.ClientId == a.ClientId, "broken settings file keeps the client id");

        Console.WriteLine("== this machine (read only)");
        Stopwatch t = Stopwatch.StartNew();
        List<string> folders = svc.FindGameFolders();
        Console.WriteLine("  FindGameFolders " + t.ElapsedMilliseconds + " ms: " + string.Join(" ; ", folders.ToArray()));
        Check(folders.Count >= 2, "game folders found");
        t.Restart();
        SetupReport rep = svc.Check(@"C:\Program Files\XArena\Game\AOE1R", null);
        Console.WriteLine("  Check " + t.ElapsedMilliseconds + " ms, CanPlay=" + rep.CanPlay);
        foreach (CheckItem i in rep.Items) Console.WriteLine("    " + i.Key + " " + i.Level + (i.Fixable ? " (sửa được)" : "") + " : " + i.Title + " - " + i.Detail);
        Console.WriteLine("  plan (text only, nothing is executed):");
        SetupFacts facts = svc.Gather(@"C:\Program Files\XArena\Game\AOE1R");
        facts.DirectPlayOk = false;
        facts.CdPathValue = @"C:\x\";
        List<SetupStep> fix = SetupPlan.Build(facts, false), fw = SetupPlan.Build(facts, true);
        foreach (SetupStep s in fix) Console.WriteLine("    fix: " + s);
        foreach (SetupStep s in fw) Console.WriteLine("    firewall: " + s);
        Check(fix.Count == 2 && fix.TrueForAll(delegate(SetupStep s) { return !s.Tag.StartsWith("fw"); }), "the repair button leaves the firewall alone");
        Check(fw.Count >= 2 && fw.TrueForAll(delegate(SetupStep s) { return s.Tag.StartsWith("fw"); }), "the firewall button does nothing else");
        var asked = new List<string>();
        svc.StartElevated = delegate(string exe, string line) { asked.Add(line.Substring(line.LastIndexOf('"') + 1).Trim()); return SetupService.ExitNotAdmin; };
        svc.FixWithAdmin(game); svc.AllowFirewall(game); svc.TurnOnFirewall(game);
        Check(string.Join(",", asked.ToArray()) == ",--firewall-allow,--firewall-on", "each button asks for its own part only");
        var on = new SetupFwSnapshot { ReadOk = true, EnabledProfiles = 7 };
        CheckItem hint = SetupService.FirewallItem(on, new List<string>(new string[] { @"C:\x\a.exe" }));
        Check(hint.Action == "firewall-allow" && !hint.Fixable && hint.Level == CheckLevel.Warn, "missing rule: own button, only a hint");
        hint = SetupService.FirewallItem(new SetupFwSnapshot { ReadOk = true }, new List<string>());
        Check(hint.Action == "firewall-on" && !hint.Fixable && hint.Level == CheckLevel.Warn, "firewall off: own button, only a hint");

        Console.WriteLine(_fail == 0 ? "ALL OK (" + _ok + " checks, " + sw.ElapsedMilliseconds + " ms)" : _fail + " FAILED of " + (_ok + _fail));
        return _fail == 0 ? 0 : 1;
    }
}
