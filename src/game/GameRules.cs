// GameRules.cs : everything about the game that is a RULE or a GUESS and may change after the experiments
// (lost player, player numbers, three copies, lobby positions, time limits). The driver asks here; nothing of this is spread in the code.
// Addresses are valid for both versions (FACTS section 5).
using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.Win32;

namespace DeCheLan.GameCtl
{
    public static class GameRules
    {
        // ---------------------------------------------------------------- addresses inside the game
        public const uint Game = 0x585e88, Comm = 0x585df8, ScreenMgr = 0x588138, TickImport = 0x7da8cc;
        public const uint FnUpdate = 0x520380, FnChecksum = 0x41c270, FnPause = 0x424080, FnAfterGen = 0x501a70;
        public const uint FnGetText = 0x501ab0, FnColor = 0x46a1f0, FillBack = 0x48d9ae, FillEnd = 0x48e200;
        public const uint SlotUpdate = 0x54fa4c, CallAfterGen = 0x504f1e, SlotGetText = 0x54f700, FillPatch = 0x48d9a8;
        // the list "name: score" in the match: sprintf(buffer, "%s: %d/%d", name, a, b) with ebx = entry (entry[0] = number in the session)
        public const uint CallScoreText = 0x4854b9, FnSprintf = 0x5288a0;
        public static readonly byte[] ScoreTextBytes = { 0xE8, 0xE2, 0x33, 0x0A, 0x00 };
        public const uint FnShowLine = 0x481d70, GameScreen = 0xc24;       // (text) of the match screen at game+0xc24: one line below the chat lines
        public const uint FnShowPause = 0x481c50, FnHidePause = 0x481ca0;               // "GAME PAUSED" of the same screen
        public static readonly byte[] ShowPauseBytes = { 0x56, 0x8B, 0xF1, 0x68, 0x29, 0x23, 0, 0, 0x8B, 0x8E, 0x84, 5, 0, 0 };
        public static readonly byte[] HidePauseBytes = { 0x56, 0x8B, 0xF1, 0x8B, 0x8E, 0x84, 5, 0, 0, 0x8B, 0x41, 0x6C };
        public static readonly byte[] ShowLineBytes = { 0x8B, 0x44, 0x24, 4, 0x56, 0x8B, 0xF1, 0x6A, 0, 0x6A, 0, 0x6A, 0, 0x8B, 0x8E, 0x24, 7, 0, 0 };
        public const uint GameMode = 0x1b0, ModeMatch = 4, ModeOver = 5;               // 4 = in a match, 5 = resigned or over ("You have been defeated!")
        public const uint WorldOfGame = 0x3f4, WorldClock = 4, WorldSeed = 0x78, WorldMe = 0x7c, WorldPlayers = 0x40, PlayerResult = 0x80;
        /// <summary>The own game still takes part: running or paused, nothing decided.</summary>
        public static bool InMatch(int mode, int state) { return mode == ModeMatch && (state == StateRunning || state == StatePaused); }

        /// <summary>Has this player left the match? The score screen alone says nothing: it can be opened from the menu in the middle of the match, then mode and
        /// state stay as they are. "Quit Game" sets the state back to the lobby at once ("Status Screen", 5 s before the score screen comes).</summary>
        public static bool HasLeft(string scr, int mode, int state)
        {
            if (scr == "Main Menu" || scr == "MP Startup Screen" || scr == "Join Screen") return true;
            if (scr == "Status Screen") return state == StateLobby;
            return scr == "Achievements Screen" && !InMatch(mode, state);
        }

        /// <summary>Screens the player opens from the lobby and comes back from: settings, choice of a scenario, "remove this player" ...; no start of the match.</summary>
        public static bool IsLobbyPart(string scr)
        {
            return scr == "Game Settings Screen" || scr == "Select Scenario Screen" || (scr != null && scr.EndsWith(" Dialog", StringComparison.Ordinal) && scr != "Create Dialog");
        }

        /// <summary>Lobby screen of the game: its team and player number (colour) buttons, one per player; place, size and state of a button.</summary>
        public const uint LobbyTeams = 0x590, LobbyColours = 0x570, PanelX = 0xc, PanelW = 0x14, ButtonState = 0x1f6;
        public const uint CommHost = 0x1c, CommTurn = 0x10c8, CommMe = 0x10e0, CommMulti = 0x10e4, CommMax = 0x12d8, CommState = 0x1558, CommKinds = 0x16d4;
        public const int StateLobby = 3, StatePaused = 4, StateRunning = 5;

        /// <summary>"mov edi, 0x55a74c" (-> "savegame\\") where the program copies the folder of the saves into its start values; same place in HD and R2R.</summary>
        public const uint SaveDirRef = 0x4448b5;
        public static readonly byte[] SaveDirBytes = { 0xBF, 0x4C, 0xA7, 0x55, 0x00 };

        /// <summary>Places we patch and the bytes that must be there before (FACTS section 5).</summary>
        public static readonly KeyValuePair<uint, byte[]>[] Expected = new KeyValuePair<uint, byte[]>[] {
            new KeyValuePair<uint, byte[]>(SlotUpdate,   new byte[] { 0x80, 0x03, 0x52, 0x00 }),
            new KeyValuePair<uint, byte[]>(CallAfterGen, new byte[] { 0xE8, 0x4D, 0xCB, 0xFF, 0xFF }),
            new KeyValuePair<uint, byte[]>(SlotGetText,  new byte[] { 0xB0, 0x1A, 0x50, 0x00 }),
            new KeyValuePair<uint, byte[]>(FillPatch,    new byte[] { 0x8B, 0x0D, 0x88, 0x5E, 0x58, 0x00 }),
        };

        // ---------------------------------------------------------------- starting the process
        public const string CommandLineArgs = "nostartup systemmemory mfill";
        public const string CompatLayer = "DWM8And16BitMitigation HighDPIAware DisableDXMaximizedWindowedMode";
        public const string RegKey = @"Software\Microsoft\Games\Age of Empires\1.00";
        public const string RegWidth = "Screen Size", RegService = "Default Age of Empires Multiplayer Service";
        public const string RegPlayer = "Default Age Of Empires Player Name", RegSession = "Default Age Of Empires MP Gamename";
        public const string StartMutex = "Local\\DeCheLAN.GameStart";       // two clients on one PC share the registry: one start at a time
        public static bool KillGameWhenClientDies = false;                  // a crash of our client must not end a running match; true = job object, no game process is left behind

        public const int StartMutexWaitMs = 90000, WindowLimitMs = 45000, MenuLimitMs = 70000, ScreenChangeMs = 6000;
        public const int MenuSettleMs = 400;             // a screen that has just appeared still loses keys
        public const int KeyGapMs = 80, KeyHoldMs = 40, ParkLimitMs = 15 * 60000, LoadingLimitMs = 120000;
        public const int LocateDialogMs = 10000, SessionListWaitMs = 3500, JoinLobbyMs = 12000, JoinTries = 2;
        public const int StartCheckMs = 4000, StraightMs = 20000, LobbyMoves = 24, LobbyMisses = 12, LobbyChooseMs = 8000, LobbyTries = 3, StartTries = 6;

        /// <summary>Name of the TCP/IP service as the game lists it; a text that matches nothing selects the modem.</summary>
        public static string ServiceName()
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\DirectPlay\Service Providers\Internet TCP/IP Connection For DirectPlay"))
                {
                    if (k != null)
                    {
                        string d = k.GetValue("DescriptionA", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
                        if (!string.IsNullOrEmpty(d)) return d;
                    }
                }
            }
            catch (Exception) { }
            return "Internet TCP/IP Connection For DirectPlay";
        }

        /// <summary>Height that belongs to a game width (largest plausible one, only used to choose a width that fits).</summary>
        public static int HeightOf(int width)
        {
            switch (width)
            {
                case 640: return 480; case 800: return 600; case 1024: return 768; case 1280: return 1024; case 1360: return 768; case 1366: return 768;
                case 1440: return 900; case 1600: return 900; case 1680: return 1050; case 1920: return 1080; case 2560: return 1440;
            }
            return width * 3 / 4;
        }

        /// <summary>Best width of the variant. Window: the largest that leaves room for the frame. Full, Borderless: the largest that is not larger than the screen.</summary>
        public static int PickWidth(int[] widths, DisplayMode mode, bool hasCncDdraw, int wanted, int screenW, int screenH)
        {
            if (widths == null || widths.Length == 0) return wanted;
            if (wanted > 0) { foreach (int w in widths) if (w == wanted) return w; }
            int best = 0;
            foreach (int w in widths)
            {
                bool fits = mode != DisplayMode.Window ? (w <= screenW && HeightOf(w) <= screenH)
                                                           : (w < screenW && HeightOf(w) + 60 <= screenH);
                // wndmode gives a normal window only when the game is smaller than the screen; cnc-ddraw scales, so equal is fine there
                if (mode == DisplayMode.Window && hasCncDdraw && w == screenW && HeightOf(w) <= screenH) fits = true;
                if (fits && w > best) best = w;
            }
            if (best == 0) { best = widths[0]; foreach (int w in widths) if (w < best) best = w; }
            return best;
        }

        // ---------------------------------------------------------------- lobby (positions as a fraction of the client area; ref/go.sh, 1366x768)
        public static readonly double[] ReadyCreator = { 0.0381, 0.948 }, ReadyJoiner = { 0.1786, 0.948 }, StartButton = { 0.4597, 0.948 };
        /// <summary>Buttons of the menus. A window that lost the focus once (somebody looked at another program while waiting) ignores Enter, a click still works.</summary>
        public static readonly double[] ShowGames = { 0.499, 0.799 }, JoinButton = { 0.171, 0.947 }, CreateButton = { 0.499, 0.947 }, ServiceOk = { 0.296, 0.953 };

        /// <summary>true = tick "I'm Ready" with Tab, Space (proven for an R2R joiner); false = click (proven for HD).</summary>
        public static bool ReadyByKeys(GameKind kind, bool creator) { return kind == GameKind.R2R && !creator; }

        /// <summary>Is the own "I'm Ready" set? 1 yes, 0 no, -1 not known. The place in memory is NOT known yet: until it is,
        /// the driver ticks once per lobby and cannot repeat a missed click.</summary>
        public static int ReadReady(GameProc p, uint comm, int me) { return -1; }

        // ---------------------------------------------------------------- players
        /// <summary>Kind of a session player: 2 and 5 count as a human who is there (the game's own test 0x424400), 4 = computer.</summary>
        public const int KindComputer = 4;
        public static bool IsHuman(int kind) { return kind == 2 || kind == 5; }

        /// <summary>A loaded match is only known to work when the join order equals the player number in the save (no gaps).</summary>
        public static string LoadNumberProblem(GameLaunch o)
        {
            if (o.LoadFile != null && o.ExpectedNumber != o.LoadWorldPlayer)
                return "số trong phòng game (" + o.ExpectedNumber + ") khác số người chơi trong bản lưu (" + o.LoadWorldPlayer + ")";
            return null;
        }

        /// <summary>Somebody who was a human at the start of the match is no human any more: the game removed that player.</summary>
        public static bool PlayerRemoved(int[] kindsAtStart, int[] kindsNow)
        {
            for (int i = 1; i < kindsAtStart.Length && i < kindsNow.Length; i++)
                if (IsHuman(kindsAtStart[i]) && !IsHuman(kindsNow[i])) return true;
            return false;
        }

        // ---------------------------------------------------------------- lost player / SaveNow
        // where the game asks for a drawing context for its texts: mov eax,[edx]  push esi  push edx  call [eax+44]   (edx = surface, ecx = its owner, esi = where the answer goes)
        /// <summary>The display modes are listed twice at the start (0.5 s each); the second time (push edi, call 0x437280) sets the same flags in the same object.</summary>
        public const uint ListModes = 0x437612;
        public static readonly byte[] ListModesBytes = { 0x57, 0xE8, 0x68, 0xFC, 0xFF, 0xFF };
        /// <summary>ddraw.dll of Windows waits up to 3000 ms for the event DWM_DX_FULLSCREEN_TRANSITION_EVENT after each mode change (push 3000 / push esi / call). It never comes when the size of the screen stays the same.</summary>
        public static readonly byte[] DdrawWait = { 0x68, 0xB8, 0x0B, 0x00, 0x00, 0x56, 0xFF, 0x15 };
        public const byte DdrawWaitMs = 100;
        public const uint TextDc = 0x438b9b;
        public static readonly byte[] TextDcBytes = { 0x8B, 0x02, 0x56, 0x52, 0xFF, 0x50, 0x44 };
        public const uint CallShowWindow = 0x418812, ShowWindowImport = 0x7da7f4;
        public static readonly byte[] ShowWindowBytes = { 0xFF, 0x15, 0xF4, 0xA7, 0x7D, 0 };
        public const uint GetWindowLongImport = 0x7da828, SetWindowLongImport = 0x7da850;

        /// <summary>Start of "play this sound": cmp byte [eax],0 / je out. SoundOff makes the je a jmp, so nothing is heard while the game is hidden (our clicks on colour and team).</summary>
        public const uint PlaySound = 0x4a4a69;
        public static readonly byte[] PlaySoundBytes = { 0x80, 0x38, 0, 0x0F, 0x84, 0xE8, 0, 0, 0 }, SoundOff = { 0x90, 0xE9 }, SoundOn = { 0x0F, 0x84 };

        // the room of the game sets its first values itself: push 3 / call SetMapSize, and for each row: rand & 15 + 1 / push eax / push ebx / call SetCivilisation.
        // The same lots are drawn again for each empty row while the room is open (there into ebp), and when the rows are set back
        public const uint RoomMapSize = 0x48a219, GameObject = 0x585e88, MapSize = 0xa7c, Civilisations = 0xa94;
        public static readonly byte[] RoomMapSizeBytes = { 0x6A, 0x03, 0xE8, 0xD0, 0xD6, 0x07, 0 };
        public const byte MapLarge = 3, MapGigantic = 5;
        /// <summary>address, bytes there, bytes instead: mov eax,17 or mov ebp,17. 17 = "Random" in the list of the room.</summary>
        public static readonly object[][] RoomCivilisation =
        {
            new object[] { 0x48a335u, new byte[] { 0x83, 0xE0, 0x0F, 0x33, 0xC2, 0x2B, 0xC2, 0x40, 0x50, 0x53, 0xE8 }, new byte[] { 0xB8, 17, 0, 0, 0, 0x90, 0x90, 0x90 } },
            new object[] { 0x48c359u, new byte[] { 0x83, 0xE0, 0x0F, 0x33, 0xC2, 0x8B, 0xE8, 0x2B, 0xEA, 0x45, 0xE8 }, new byte[] { 0xBD, 17, 0, 0, 0, 0x90, 0x90, 0x90, 0x90, 0x90 } },
            new object[] { 0x48e59du, new byte[] { 0x83, 0xE0, 0x0F, 0x33, 0xC2, 0x2B, 0xC2, 0x40, 0x50, 0x56, 0xE8 }, new byte[] { 0xB8, 17, 0, 0, 0, 0x90, 0x90, 0x90 } }
        };
        /// <summary>exwe.dll of the game puts the settings of the last room back when the own room opens: push game / call [0x7ec0af].</summary>
        public const uint OldSettings = 0x7ea1bb;
        /// <summary>Host, somebody comes into the lobby: lea ecx,[ebp+16d8] in front of the search for the first row with state 0; the search ends 21 bytes further on (esi = row, 0 = none).</summary>
        public const uint FreeRow = 0x421286;
        public static readonly byte[] FreeRowBytes = { 0x8D, 0x8D, 0xD8, 0x16, 0, 0, 0x83, 0x39, 0, 0x74, 0x0A, 0x46, 0x83, 0xC1, 0x04, 0x3B, 0xF0, 0x76, 0xF3, 0x33, 0xF6, 0x85, 0xF6 };
        public static readonly byte[] OldSettingsBytes = { 0xFF, 0x35, 0x88, 0x5E, 0x58, 0, 0xFF, 0x15, 0xAF, 0xC0, 0x7E, 0 };
        public static byte MapFor(int players) { return players >= 8 ? MapGigantic : MapLarge; }
        public const int SayAgainMs = 8000;
        public const int FrontAgainMs = 1000, SlowFrontMs = 10000, FrontLimitMs = 20000;      // "bring the game up": tried again this often, called slow (the user's number), given up after
        public const int FullDrawMs = 1500;             // so long for the standstill of a new full screen to begin, its end is waited for in any case
        public const int QuietStartMs = 25000;           // no main menu after that: maybe the game does not get on while it is minimised
        public const int LostKnownMs = 30000;            // after that the room would know of a lost player
        public const int StallMs = 3000;                 // clock stands still that long while the state says "running": say so in Step
        public const int HangMs = 2000;                  // the world update of a running match was not called for so long: this game hangs, the others wait for it (while it waits for them the update is still called)
        public const int HoldRepeatMs = 3000;            // F3 for all after a drop: a second press only when the first one did nothing for so long
        public const int SaveNowStepWaitMs = 1500;       // first the save is left to the next world step (game thread, safe)
        public static bool SaveNowRemote = true;         // then: save from a thread of our own while the game thread is kept out of the world update (NOT tested yet)
        public const int SaveNowRemoteLimitMs = 10000;

        // ---------------------------------------------------------------- checks of the launch options
        public static bool IsAscii(string s, int min, int max)
        {
            if (s == null || s.Length < min || s.Length > max) return false;
            foreach (char c in s) if (c < 32 || c > 126) return false;
            return true;
        }

        /// <summary>null = fine, else a Vietnamese sentence.</summary>
        public static string Validate(GameLaunch o)
        {
            if (o == null || o.Variant == null || string.IsNullOrEmpty(o.Variant.ExePath)) return "Chưa chọn bản game để mở.";
            if (!System.IO.File.Exists(o.Variant.ExePath)) return "Không thấy file game " + o.Variant.ExePath + ". Hãy chọn lại thư mục game.";
            if (!IsAscii(o.PlayerName, 1, 15)) return "Tên trong game phải là chữ không dấu, từ 1 đến 15 ký tự.";
            if (!IsAscii(o.SessionName, 1, 30)) return "Tên phòng trong game không hợp lệ.";
            if (!o.CreatesSession && !IsIp(o.HostIp)) return "Thiếu địa chỉ của máy mở phòng trong game.";
            if (!IsAscii(o.SavePrefix, 1, 50) || o.SavePrefix.IndexOfAny(new char[] { '\\', '/', ':', '*', '?', '"', '<', '>', '|' }) >= 0) return "Tên file tự lưu không hợp lệ.";
            if (o.SaveSlots < 1 || o.SaveSlots > 10 || o.FirstSlot < 0 || o.FirstSlot >= o.SaveSlots) return "Số ô tự lưu không hợp lệ.";
            if (o.SaveIntervalMs < 5000) return "Khoảng cách tự lưu quá ngắn.";
            if (o.LoadFile != null)
            {
                if (!IsAscii(o.LoadFile, 1, 60) || o.LoadFile.IndexOfAny(new char[] { '\\', '/', ':' }) >= 0) return "Tên bản lưu không hợp lệ.";
                if (o.LoadWorldPlayer < 1 || o.LoadWorldPlayer > 8) return "Chưa biết bạn chơi vị trí nào trong bản lưu.";
                string f = System.IO.Path.Combine(SaveFolder.Of(System.IO.Path.GetDirectoryName(o.Variant.ExePath), o.SaveDir), o.LoadFile);
                if (!System.IO.File.Exists(f)) return "Không thấy bản lưu " + o.LoadFile + " trong thư mục lưu trận.";
            }
            if (o.SaveDir != null && !IsAscii(o.SaveDir, 3, SaveFolder.MaxLength)) return "Thư mục lưu trận phải có tên không dấu. Hãy chọn lại trong phần Cài đặt.";
            return null;
        }

        public static bool IsIp(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            string[] p = s.Split('.');
            if (p.Length != 4) return false;
            foreach (string x in p) { int v; if (x.Length == 0 || x.Length > 3 || !int.TryParse(x, out v) || v < 0 || v > 255) return false; }
            return true;
        }

        public static string Clock(int ms) { int s = ms / 1000; return (s / 60) + ":" + (s % 60).ToString("00"); }

        /// <summary>The line in the game after a drop: the same English words as for a bad connection, in every language of the client (the wish of the owner).</summary>
        public static string DropText(string who) { return LagText(who); }

        /// <summary>The line in the game while somebody's connection holds the match up, in the words of the game itself: "name: connection problem...". No name = nobody is known.</summary>
        public static string LagText(string who)
        {
            string w = Plain((who ?? "").Trim());
            return (w.Length == 0 ? "" : (w.Length > 90 ? w.Split(',').Length + " players" : w) + ": ") + "connection problem...";
        }

        /// <summary>Texts inside the game: its fonts have no Vietnamese diacritics, so plain ASCII.</summary>
        public static string Plain(string s)
        {
            StringBuilder b = new StringBuilder();
            foreach (char c in s ?? "") b.Append(c >= 32 && c <= 126 ? c : '?');
            return b.ToString();
        }
    }
}
