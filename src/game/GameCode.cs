// GameCode.cs : the code and data that the driver puts into the memory of the running game.
// Load(), GetText() and Fill() are byte for byte the routines of ref/hook.py and ref/ui.py (with base 0x50000000 the output is equal;
// tests/game checks that). Step() is new: the reference step logger computed the checksum at every step, here it is only
// computed when a save is written, and autosave, SaveNow and the save records are in the same routine.
using System;
using System.Collections.Generic;
using System.Text;

namespace DeCheLan.GameCtl
{
    /// <summary>Addresses inside our block; M is where the block was allocated (anywhere).</summary>
    public sealed class GameLayout
    {
        public const int Size = 0x20000, RecSize = 40;
        public readonly uint M;
        public GameLayout(uint m) { M = m; }

        public uint D { get { return M + 0x1000; } }
        // same places as in ref/hook.py
        public uint Last { get { return D + 0x0c; } }
        public uint S1 { get { return D + 0x10; } }
        public uint S2 { get { return D + 0x14; } }
        public uint S3 { get { return D + 0x18; } }
        public uint MyPlayer { get { return D + 0x1c; } }
        public uint LoadRes { get { return D + 0x20; } }
        public uint Mode { get { return D + 0x24; } }       // 1 = the next match is a load
        public uint AutoPause { get { return D + 0x28; } }  // 1 = pause at the first step, 2 = paused by us
        public uint LoadName { get { return D + 0x80; } }   // 64 bytes
        // our own
        public uint Next { get { return D + 0x100; } }      // match clock of the next autosave
        public uint Interval { get { return D + 0x104; } }
        public uint RecCount { get { return D + 0x108; } }
        public uint Calls { get { return D + 0x10c; } }     // +1 per call of the world update (does it still run?)
        public uint Steps { get { return D + 0x110; } }     // +1 per world step (clock changed)
        public uint SaveNow { get { return D + 0x114; } }   // 1 = save to the extra slot as soon as possible
        public uint Busy { get { return D + 0x118; } }      // 1 = our own thread is saving: the game thread waits in front of the update
        public uint InStep { get { return D + 0x11c; } }    // 1 = the game thread is inside the update
        public uint SleepFn { get { return D + 0x120; } }   // address of kernel32!Sleep
        public uint RemoteRes { get { return D + 0x124; } } // 1 saved, 2 nothing to do, 3 game thread never left the update
        public uint Say { get { return D + 0x128; } }       // 1 = print DropText as one line below the chat lines, 2 = that and "GAME PAUSED", 3 = take "GAME PAUSED" away
        public uint AutoName { get { return D + 0x140; } }  // 64 bytes
        public uint NowName { get { return D + 0x180; } }   // 64 bytes
        public uint Pings { get { return D + 0x1c0; } }     // 9 ints: ms from this PC to player 0..8, -1 = show nothing
        // code
        public uint Step { get { return M; } }
        public uint Load { get { return M + 0x400; } }
        public uint GetText { get { return M + 0x2000; } }
        public uint Fill { get { return M + 0x2200; } }
        public uint Ping { get { return M + 0x2800; } }
        public uint PingText { get { return M + 0x28c0; } }
        public uint Table { get { return M + 0x3000; } }
        public uint Lines { get { return M + 0x3100; } }
        public uint DropText { get { return M + 0x3180; } }  // 0x80 bytes: who was lost
        public uint Text { get { return M + 0x3200; } }     // up to 0xE00 bytes
        public uint Recs { get { return M + 0x4000; } }
        public int MaxRecs { get { return (Size - 0x4000) / RecSize; } }
    }

    /// <summary>One save record written by the game thread (40 bytes).</summary>
    public sealed class SaveRecord
    {
        public int Kind;            // 0 autosave, 1 SaveNow at a world step, 2 SaveNow by our own thread
        public char Slot;
        public int WorldTimeMs, Result, DurationMs, Turn;
        public uint S1, S2, S3, Seed;
        public string Sync { get { return S1.ToString("x8") + S2.ToString("x8") + S3.ToString("x8") + Seed.ToString("x8"); } }

        public static SaveRecord Parse(byte[] b, int o)
        {
            SaveRecord r = new SaveRecord();
            r.Kind = BitConverter.ToInt32(b, o); r.Slot = (char)b[o + 4]; r.WorldTimeMs = BitConverter.ToInt32(b, o + 8);
            r.Result = BitConverter.ToInt32(b, o + 12); r.DurationMs = BitConverter.ToInt32(b, o + 16);
            r.S1 = BitConverter.ToUInt32(b, o + 20); r.S2 = BitConverter.ToUInt32(b, o + 24); r.S3 = BitConverter.ToUInt32(b, o + 28);
            r.Seed = BitConverter.ToUInt32(b, o + 32); r.Turn = BitConverter.ToInt32(b, o + 36);
            return r;
        }
    }

    public static class GameCode
    {
        /// <summary>Wrapper of the world update (thiscall, ecx = world) plus two helpers behind it. remote = start of the thread routine for SaveNow.</summary>
        public static byte[] Step(GameLayout y, uint digitAddress, int slots, out uint remote)
        {
            GameAsm a = new GameAsm(y.Step);
            a.X("56 57 53 8BF1");                                                   // push esi, edi, ebx ; esi = world
            // keep out while our own thread saves (both sides use xchg, so each sees the other's flag)
            a.L("in").X("B8", 1).X("8705", y.InStep);
            a.X("833D", y.Busy).B(0).J("0F84", "free");
            a.X("C705", y.InStep, 0).X("6A01").X("FF15", y.SleepFn).J("E9", "in");
            a.L("free");
            // auto-pause after a load, as in ref/hook.py
            a.X("833D", y.AutoPause).B(1).J("0F84", "ap").X("833D", y.AutoPause).B(2).J("0F85", "go");
            a.X("A1", GameRules.Comm).X("83B8", GameRules.CommState).B(5).J("0F84", "res");
            a.X("8B80", 0x14d4).X("83B8", 0x124).B(0).J("0F84", "go");              // paused with steps left in this turn: hold them
            a.J("E8", "say").X("C7460C", 0).X("0FB6461D").X("C705", y.InStep, 0).X("5B 5F 5E C3");
            a.L("res").X("C705", y.AutoPause, 0).J("E9", "go");
            a.L("ap").X("8B0D", GameRules.Comm).X("83B9", GameRules.CommState).B(5).J("0F85", "go").X("C705", y.AutoPause, 2);
            a.X("FFB1", GameRules.CommMe).Rel("E8", GameRules.FnPause);              // the game's own pause, the state F3 clears
            a.L("go").X("8BCE").Rel("E8", GameRules.FnUpdate).X("8BF8");             // edi = result of the real update
            a.X("FF05", y.Calls);
            a.X("8B4604").X("3B05", y.Last).J("0F84", "now").X("A3", y.Last).X("FF05", y.Steps);
            a.X("3B05", y.Next).J("0F82", "now");
            a.X("33D2").X("F735", y.Interval).X("40").X("F725", y.Interval).X("A3", y.Next);   // next = (clock / interval + 1) * interval
            a.X("0FB605", digitAddress).X("50").X("6A00").X("68", y.AutoName).J("E8", "saverec");
            a.X("FE05", digitAddress).X("803D", digitAddress).B('0' + slots).J("0F82", "now").X("C605", digitAddress).B('0');
            a.L("now").X("33C0").X("8705", y.SaveNow).X("85C0").J("0F84", "end");
            a.X("6A78").X("6A01").X("68", y.NowName).J("E8", "saverec");
            // a line on wish: the update is called also while the game waits for a lost player
            a.L("end").J("E8", "say").X("C705", y.InStep, 0).X("8BC7 5B 5F 5E C3");

            a.L("say").X("33C0").X("8705", y.Say).X("8BD0").X("85C0").J("0F84", "quiet");
            a.X("8B0D", GameRules.Game).X("85C9").J("0F84", "quiet").X("8B89", GameRules.GameScreen).X("85C9").J("0F84", "quiet");
            a.X("83FA").B(3).J("0F84", "hide").X("52 51");                          // edx = wish, ecx = screen
            a.X("68", y.DropText).Rel("E8", GameRules.FnShowLine);                  // as the game's own "... resigned.", only on this PC
            a.X("59 5A").X("83FA").B(2).J("0F85", "quiet").Rel("E8", GameRules.FnShowPause).X("C3");
            a.L("hide").Rel("E8", GameRules.FnHidePause);
            a.L("quiet").X("C3");

            // saverec(name, kind, slot) : esi = world. Checksums, save, one record. stdcall.
            a.L("saverec").X("55 8BEC 53 57");
            a.X("FF15", GameRules.TickImport).X("8BF8");
            a.X("68", y.S3).X("68", y.S2).X("68", y.S1).X("8B0D", GameRules.Game).Rel("E8", GameRules.FnChecksum);
            a.X("FF7508").X("8BCE 8B06").X("FF90", 0xd8).X("0FB6D8");                 // ebx = world->save(name)
            a.X("FF15", GameRules.TickImport).X("2BC7").X("8BF8");                    // edi = time it took
            a.X("8B15", y.RecCount).X("81FA", (uint)y.MaxRecs).J("0F83", "srend");
            a.X("6BD228").X("81C2", y.Recs);
            a.X("8B450C 8902").X("8B4510 894204").X("8B4604 894208").X("895A0C").X("897A10");
            a.X("A1", y.S1).X("894214").X("A1", y.S2).X("894218").X("A1", y.S3).X("89421C");
            a.X("8B4678 894220").X("A1", GameRules.Comm).X("8B80", GameRules.CommTurn).X("894224");
            a.X("FF05", y.RecCount);
            a.L("srend").X("5F 5B 5D C20C00");

            // thread routine of our own thread: wait until the game thread is outside the update, save, let it go on
            a.L("remote").X("56 57").X("B8", 1).X("8705", y.Busy).X("BF", 2000);
            a.L("rw").X("833D", y.InStep).B(0).J("0F84", "rgo").X("6A01").X("FF15", y.SleepFn).X("4F").J("0F85", "rw");
            a.X("C705", y.RemoteRes, 3).J("E9", "rend");
            a.L("rgo").X("33C0").X("8705", y.SaveNow).X("85C0").J("0F84", "rnone");
            a.X("A1", GameRules.Game).X("85C0").J("0F84", "rnone").X("8BB0", GameRules.WorldOfGame).X("85F6").J("0F84", "rnone");
            a.X("6A78").X("6A02").X("68", y.NowName).J("E8", "saverec");
            a.X("C705", y.RemoteRes, 1).J("E9", "rend");
            a.L("rnone").X("C705", y.RemoteRes, 2);
            a.L("rend").X("C705", y.Busy, 0).X("33C0 5F 5E C20400");
            byte[] code = a.Done();
            remote = a.AddressOf("remote");
            if (code.Length > 0x400) throw new InvalidOperationException("step code too long");
            return code;
        }

        /// <summary>Replaces "call 0x501a70" at 0x504f1e (ecx = game): load the save, take the own player, ask for the pause. ref/hook.py load().</summary>
        public static byte[] Load(GameLayout y)
        {
            GameAsm a = new GameAsm(y.Load);
            a.X("56 57 8BF1").X("8BBE", GameRules.WorldOfGame);
            a.X("833D", y.Mode).B(1).J("0F85", "fail");
            a.X("68", y.LoadName).X("8BCF 8B07").X("FF90", 0xcc).X("0FB6C0").X("A3", y.LoadRes).X("85C0").J("0F84", "fail");
            a.X("33C0").L("lp").X("C78486", 0x9d8, 0xffffffff).X("40 83F809").J("0F8C", "lp");
            a.X("C705", 0x55b08c, 1).X("66A1", y.MyPlayer).X("6689477C").X("C705", y.AutoPause, 1).X("C705", y.Mode, 0);
            a.L("fail").X("6A00 8BCE").Rel("E8", GameRules.FnAfterGen).X("5F 5E C20400");
            return a.Done();
        }

        /// <summary>Replaces game->vtbl[0x20](id, buf, size): our own texts by string id. ref/ui.py getstr().</summary>
        public static byte[] GetText(GameLayout y)
        {
            GameAsm a = new GameAsm(y.GetText);
            a.X("8B442404 56 BE", y.Table).L("lp").X("833E00").J("0F84", "no").X("3906").J("0F84", "hit").X("83C610").J("E9", "lp");
            a.L("hit").X("8B460C 8B00 85C0").J("0F84", "new").X("8B4608").J("E9", "c").L("new").X("8B4604");
            a.L("c").X("85C0").J("0F84", "no").X("57 8B7C2410 8BF0").L("cp").X("AC AA 84C0").J("0F85", "cp").X("8B442414 5F 5E C20C00");
            a.L("no").X("5E").Rel("E9", GameRules.FnGetText);
            return a.Done();
        }

        /// <summary>Settings list of the lobby: info about the save instead of the map settings. ref/ui.py fill().</summary>
        public static byte[] Fill(GameLayout y)
        {
            GameAsm a = new GameAsm(y.Fill);
            a.X("8B0D", GameRules.Game).X("833D", y.Mode).B(1).J("0F84", "L").Rel("E9", GameRules.FillBack);
            a.L("L").X("8B8D", 0x624); Col(a); a.X("8B8D", 0x478); Col(a); a.X("33F6");
            a.L("lp").X("8B04B5", y.Lines).X("85C0").J("0F84", "end").X("8BBCB5", 0x630).X("50 8BCF 8B17").X("FF92", 0xec);
            a.X("8BCF"); Col(a); a.X("6A01 8BCF 8B17 FF5214 46").J("E9", "lp").L("end").Rel("E9", GameRules.FillEnd);
            return a.Done();
        }

        static void Col(GameAsm a) { a.X("6A00 68", 0x00ffff).Rel("E8", GameRules.FnColor); }

        /// <summary>Jump that replaces the 6 bytes at 0x48d9a8.</summary>
        public static byte[] FillJump(GameLayout y)
        {
            byte[] r = new byte[6]; r[0] = 0xE9; BitConverter.GetBytes(y.Fill - (GameRules.FillPatch + 5)).CopyTo(r, 1); r[5] = 0x90; return r;
        }

        /// <summary>Call that replaces the 5 bytes at 0x504f1e.</summary>
        public static byte[] LoadCall(GameLayout y)
        {
            byte[] r = new byte[5]; r[0] = 0xE8; BitConverter.GetBytes(y.Load - (GameRules.CallAfterGen + 5)).CopyTo(r, 1); return r;
        }

        /// <summary>In place of the sprintf of the list "name: score": the same text, then " 45 ms" = the way from this PC to that player, as the client measures it (GameLayout.Pings).
        /// Not the numbers of the game: those are the ways of everybody to its host (same table on all PCs), so nobody could see his way to the host, and saw one behind his own name.</summary>
        public static byte[] Ping(GameLayout y)
        {
            GameAsm a = new GameAsm(y.Ping);
            for (int i = 0; i < 5; i++) a.X("FF742414");                             // the five arguments once more
            a.Rel("E8", GameRules.FnSprintf).X("83C414");                           // eax = length
            a.X("8B0B").X("83F901").J("0F82", "end").X("83F908").J("0F87", "end");   // ecx = number of the player
            a.X("8B15", GameRules.Comm).X("85D2").J("0F84", "end");
            a.X("83BC8A", GameRules.CommKinds).B(2).J("0F85", "end");               // people only
            a.X("8B148D", y.Pings).X("85D2").J("0F88", "end").X("52").X("68", y.PingText);
            a.X("8B4C240C").X("03C8").X("51").Rel("E8", GameRules.FnSprintf).X("83C40C");
            a.L("end").X("C3");
            byte[] code = a.Done();
            if (code.Length > 0xc0) throw new InvalidOperationException("ping code too long");
            return code;
        }

        /// <summary>Full screen with 256 colours: the surface the texts are drawn on has no palette of its own, Windows takes the one of the system. That one is lost for good
        /// when another window comes to the front, and every colour but white turns black (names in the lobby). So the palette of the game is attached before each GetDC.</summary>
        public static byte[] TextColours(uint at)
        {
            GameAsm a = new GameAsm(at);
            a.X("8B01 85C0").J("0F84", "dc").X("83783408").J("0F85", "dc").X("3B501C").J("0F84", "dc");       // eax = drawing system: 8 bits, not its primary surface
            a.X("8B4024 85C0").J("0F84", "dc");                                                              // its palette
            a.X("52 50 52 8B02 FF507C 5A");                                                                  // surface->SetPalette(palette)
            a.L("dc").X("8B02 56 52 FF5044 C3");
            return a.Done();
        }

        /// <summary>Stands in for the first ShowWindow(hwnd, how) of the game: the window is shown, but Windows is told not to draw it ("cloaked"). DirectDraw refuses a
        /// minimised or hidden window. As a tool window it has no button in the taskbar until GameDriver.InTaskbar. open = start of a thread routine that takes the cloak away again. result at + 0x1f8, 0 = done.</summary>
        public static byte[] Cloak(uint at, uint loadLibrary, uint getProcAddress, out uint open)
        {
            uint dll = at + 0x180, fn = at + 0x190, on = at + 0x1f0, off = at + 0x1f4, res = at + 0x1f8, wnd = at + 0x1fc;
            GameAsm a = new GameAsm(at);
            a.X("55 8BEC").X("8B4508").X("A3", wnd).X("68", on).J("E8", "set");
            a.X("6AEC").X("FF7508").X("FF15", GameRules.GetWindowLongImport).X("0D", 0x80).X("50").X("6AEC").X("FF7508").X("FF15", GameRules.SetWindowLongImport);     // extended style |= WS_EX_TOOLWINDOW
            a.X("6A04").X("FF7508").X("FF15", GameRules.ShowWindowImport).X("5D C20800");       // SW_SHOWNOACTIVATE
            a.L("open").X("68", off).J("E8", "set").X("33C0 C20400");
            a.L("set").X("68", dll).X("B8", loadLibrary).X("FFD0").X("85C0").J("0F84", "no");
            a.X("68", fn).X("50").X("B8", getProcAddress).X("FFD0").X("85C0").J("0F84", "no");
            a.X("6A04").X("FF74").B(0x24).B(8).X("6A0D").X("FF35", wnd).X("FFD0").X("A3", res).X("C20400");
            a.L("no").X("C705", res, 1).X("C20400");
            byte[] code = a.Done(), all = new byte[0x200];
            if (code.Length > 0x180) throw new InvalidOperationException("cloak code too long");
            code.CopyTo(all, 0);
            Encoding.ASCII.GetBytes("dwmapi.dll").CopyTo(all, 0x180); Encoding.ASCII.GetBytes("DwmSetWindowAttribute").CopyTo(all, 0x190);
            BitConverter.GetBytes(1).CopyTo(all, 0x1f0); BitConverter.GetBytes(0xffffffffu).CopyTo(all, 0x1f8);
            open = a.AddressOf("open");
            return all;
        }

        /// <summary>Stands in for "put the settings of the last room back" (game): all of them but the size of the map, which stays what it is now.</summary>
        public static byte[] KeepMap(uint at)
        {
            GameAsm a = new GameAsm(at);
            a.X("8B4C2404").X("FFB1", GameRules.MapSize).X("51").X("FF15", 0x7ec0afu);
            a.X("8B0D", GameRules.GameObject).X("B8", 0x5078f0u).X("FFD0").X("C20400");        // SetMapSize(what was pushed first)
            return a.Done();
        }

        /// <summary>Host: which row of the lobby a newcomer gets. In front of the search of the game for the first free one: his name is in the list and that row is free = this one.
        /// So all can come in at the same time and still sit where they sit in the room. back = where the search ends. esi = row; everything else stays.</summary>
        public static byte[] RowByName(uint at, uint back, List<KeyValuePair<int, string>> rows)
        {
            const int Entry = 0x18;                                                         // row, name (up to 15 letters and 0)
            uint table = at + 0x80;
            GameAsm a = new GameAsm(at);
            a.X("52 57 50");
            a.X("8B442434 8B4020 85C0").J("0F84", "none");                                  // DPMSG_CREATEPLAYERORGROUP -> short name
            a.X("B9", table);
            a.L("loop").X("8B11 85D2").J("0F84", "none");
            a.X("3B1424").J("0F87", "next");                                                // more rows than this room has
            a.X("83BC95", 0x16d4).B(0).J("0F85", "next");                                   // taken
            a.X("50 8D7904");
            a.L("same").X("8A10 3A17").J("0F85", "other").X("84D2").J("0F84", "found").X("40 47").J("E9", "same");
            a.L("other").X("58");
            a.L("next").X("83C1").B(Entry).J("E9", "loop");
            a.L("found").X("58 8B31 58 5F 5A 83C404").Rel("E9", back);
            a.L("none").X("58 5F 5A 8D8D", 0x16d8).X("C3");
            byte[] code = a.Done(), all = new byte[0x80 + Entry * (rows.Count + 1)];
            if (code.Length > 0x80) throw new InvalidOperationException("row code too long");
            code.CopyTo(all, 0);
            for (int i = 0; i < rows.Count; i++)
            {
                BitConverter.GetBytes(rows[i].Key).CopyTo(all, 0x80 + Entry * i);
                byte[] n = Encoding.ASCII.GetBytes(rows[i].Value); Array.Copy(n, 0, all, 0x80 + Entry * i + 4, Math.Min(n.Length, Entry - 5));
            }
            return all;
        }

        public static byte[] PingCall(GameLayout y)
        {
            byte[] r = new byte[5]; r[0] = 0xE8; BitConverter.GetBytes(y.Ping - (GameRules.CallScoreText + 5)).CopyTo(r, 1); return r;
        }

        /// <summary>Text table (id, text for a new match, text for a load, address of the flag that chooses), the lines of the settings list and the strings. ref/ui.py.</summary>
        public static void Texts(GameLayout y, bool load, string clock, string when, out byte[] table, out byte[] lines, out byte[] text)
        {
            List<byte> blob = new List<byte>(), tab = new List<byte>(), lin = new List<byte>();
            string t = load ? clock : "";
            Row(y, tab, blob, 0x25ce, "TRAN MOI", "CHOI TIEP TRAN DA LUU - PHUT " + t, y.Mode);
            Row(y, tab, blob, 0x25ee, "BAT DAU TRAN MOI", "CHOI TIEP TU " + t, y.Mode);
            Row(y, tab, blob, 0x25ed, null, "TRAN DA LUU", y.Mode);
            Row(y, tab, blob, 0x2329, null, "TAM DUNG " + t + " - BAM F3", y.AutoPause);
            for (int i = 0; i < 16; i++) tab.Add(0);
            string[] ls = { "Phut thu: " + t, "Luu luc: " + (load ? when : ""), "Vao tran se tu tam dung", "Bam F3 de choi tiep" };
            foreach (string s in ls) lin.AddRange(BitConverter.GetBytes(Str(y, blob, s)));
            lin.AddRange(BitConverter.GetBytes(0u));
            if (blob.Count > 0xE00) throw new InvalidOperationException("texts too long");
            table = tab.ToArray(); lines = lin.ToArray(); text = blob.ToArray();
        }

        static void Row(GameLayout y, List<byte> tab, List<byte> blob, uint id, string forNew, string forLoad, uint flag)
        {
            tab.AddRange(BitConverter.GetBytes(id)); tab.AddRange(BitConverter.GetBytes(Str(y, blob, forNew)));
            tab.AddRange(BitConverter.GetBytes(Str(y, blob, forLoad))); tab.AddRange(BitConverter.GetBytes(flag));
        }

        static uint Str(GameLayout y, List<byte> blob, string s)
        {
            if (s == null) return 0;
            uint at = y.Text + (uint)blob.Count;
            blob.AddRange(Encoding.ASCII.GetBytes(GameRules.Plain(s))); blob.Add(0);
            return at;
        }
    }
}
