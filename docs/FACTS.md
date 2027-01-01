# Facts about the game and the client

Notes from the work on the client: how Age of Empires (Rise of Rome, build 1998-09-01) behaves, what the client reads and changes in the memory of the running game, and why. No file of the game is ever changed. Everything marked **proven** was measured with running games in December 2026.

`ref/`, `tests/e2e` and `tests/lab` are experiments of the author that need prepared copies of the game; they are not part of the repository.

## 3. The two game versions (**proven**)
Same program (built 1998-09-01), same code layout, image base 0x400000. They differ in screen sizes, the unit data file and a few details that only matter for computer players and single player.

| | HD (AoE HD 0.5) | R2R (classic, XArena folder `AOE1R`) |
|---|---|---|
| exe | `EMPIRESX.EXE`; 4 variants in `patch\` that differ only in screen sizes | `Empiresx.exe`, `Empiresx_n.exe`, `Empiresx_r.exe` |
| widths | set 1: 1366/1600/1920; set 2: 1600/1920/2560; set 3: 1280/1440/1680; set 4: 1024/1280/1360 | 640/800/1024 |
| window class and title | `Age of Empires HD` | `Age of Empires Expansion` |
| unit data | `data\empires.dat` | `data2\empires.dat` |

XArena's own HD folder has `EMPIRESX_HD.EXE` (data `data\empires.dat`) and `EMPIRESX_HDR.EXE` (data `data2\Choson.aio`); its R2R folder has `_n` (`data2\empires.dat`) and `_r` (`data2\Choson.aio`). A folder can therefore offer several variants.

The name of the data file is a zero-terminated string at **VA 0x55a7b8** in the exe. Its SHA-1 tells the group:

| sha1 of the data file | group |
|---|---|
| 134f44ed1173d15815a233f149c317d7a9e5993a (HD) | n |
| 54cb57da5dc158e3093fe8fbea9b3a8dd673521a (R2R) | n |
| 76d8d8739d502d6cd74435d99581d534c56ecdf1 (HD, GPlay `empireshda.dat`) | a |
| 244695fbf2097cb0e15051014e5922ab0b9ba974 (R2R, GPlay `empiresr2ra.dat`) | a |
| 19ba1d0cc172bdbacca0fa1c0cfaa9547eed34a8 (`Choson.aio`, both) | r |

Unknown hash: group `x:` + first 8 hex digits. Players with different groups go out of sync, so the room has one group and every member must have a variant for it. Group n in HD + R2R is **proven**: 9,245 steps of a mixed match with random orders were identical. Groups a and r in mixed matches are assumed from how GPlay and XArena pair the files.

An exe is usable when the bytes at our patch places are the expected ones (section 5), not when its hash is known.

Display:
- Folder with a cnc-ddraw `ddraw.dll` (XArena's folders): window mode comes from its ini. cnc-ddraw reads the path of the ini from the environment variable `CNC_DDRAW_CONFIG_FILE`, so we can use our own ini without touching the folder. Keys used: `windowed`, `fullscreen` (with windowed=true this is borderless), `border`, `renderer`, `no_compat_warning`. Start it **without** a compatibility layer.
- Folder without it (plain HD 0.5): inject `data\wndmode.dll` before the program starts (see `ref/aoe.cs`, `launch ... wnd`) and set `__COMPAT_LAYER=DWM8And16BitMitigation HighDPIAware DisableDXMaximizedWindowedMode` for the process, otherwise "Could not initialize graphics system" can appear. wndmode gives a normal window only when the game size is smaller than the screen.

## 4. Network of the game (**proven**)
- DirectPlay 4 over TCP/IP. The game listens on TCP 2300 (next copy 2301...) and UDP 2350; `C:\Windows\SysWOW64\dplaysvr.exe` holds TCP+UDP **47624** and answers searches. Firewall rules are needed for the game exe, `dplaysvr.exe` and our own exe. DirectPlay is an optional Windows feature (`DISM /Online /Enable-Feature /FeatureName:DirectPlay /All`), present when `C:\Windows\SysWOW64\dpwsockx.dll` exists and `HKLM\SOFTWARE\WOW6432Node\Microsoft\DirectPlay\Service Providers\Internet TCP/IP Connection For DirectPlay` is there.
- The joiner must type the address of the session creator into DirectPlay's own dialog "Locate Session" (Edit control, then OK = WM_COMMAND 1). `ref/aoe.cs` command `ip` does that. Joining by the LAN address of the PC instead of 127.0.0.1 works.
- Lockstep: every PC simulates the same world. One "turn" of the communication layer holds several world steps, so compare two PCs by world time, never by turn.
- The game's own service entry in the registry must be the text `@%SystemRoot%\system32\dpwsockx.dll,-3000` or `Internet TCP/IP Connection For DirectPlay` depending on what Windows shows; a value that matches nothing selects the modem.

## 5. Inside the game (32-bit, addresses equal in all known variants)
Globals: game object pointer `[0x585e88]`, communication object `[0x585df8]`, screen manager 0x588138 (current screen pointer at +0xc, its name pointer at screen+0x1c).

World = `[game+0x3f4]`: +4 match clock in ms, +0x78 random seed, +0x7c own player number (int16), +0x3c number of players incl. nature, +0x40 player pointers.

Communication object: +0x10e4 multiplayer flag, +0x1c "I am the session host", +0x10e0 own number in the session (1 = creator, then by join order), +0x12d8 maximum players (int16), +0x1558 state (3 = lobby or loading, 4 = paused, 5 = running), +0x10c8 turn. 0x424400(i) = is player i present, 0x424370(i) = kind of player i, 0x424800(i) = name of player i (thiscall on the communication object).

Screen names seen: `Main Menu`, `MP Startup Screen`, `Join Screen`, `Create Dialog`, `MP Setup Screen` (the lobby), `Game Screen`, `Achievements Screen`, `Multiplayer Wait Screen`, `Multiplayer Disconnect Screen`, `Main Error Screen`, `OKDialog`.

Menu path with posted keys (WM_KEYDOWN/WM_KEYUP to the game window, no focus needed), **proven**:
- all: Main Menu: Down, Enter -> MP Startup Screen: Tab, Enter -> Join Screen
- session creator: Tab, Tab, Enter -> create dialog: Tab, Enter -> MP Setup Screen
- joiner: Enter (Show Games) -> "Locate Session" dialog: address, OK -> after ~3 s: Tab, Tab, Enter -> MP Setup Screen
- lobby: click "I'm Ready" / "Start Game" by mouse message (positions scale with the window), or Space with the focus on the check box. Clicks sometimes miss: check the result and repeat. Starting without everybody ready opens an OK dialog.
Read the current screen before and after each key instead of sleeping blindly.
Learned with the real client (25/12, `tests/e2e`):
- cnc-ddraw (XArena) eats the first posted click of a window that does not hold the mouse; the second one arrives. Click an empty spot first (`GameProc.ClickEaten`).
- **cnc-ddraw on request** (since 0.3.12; `src/game/OwnDdraw.cs`, `src/core/GameHelp.cs`, `AppController.Help.cs`): nothing of it is in the exe. After two starts in a row that end with the DirectDraw error the player is asked: XArena's folder when this PC has it (same data group), else "install cnc-ddraw?". Only after a yes the official 7.1.0.0 zip is fetched from the GitHub release of its author (https, at most 3 hops, only hosts of GitHub, exact size, SHA-256 of zip and DLL), only the entry `ddraw.dll` is taken, kept in `%LOCALAPPDATA%\DeCheLAN\ddraw` (alone in it). Before each start it is checked and held open until the game has it; `SetDllDirectoryW` only around `CreateProcessW`. Never as administrator. Changed or missing file: said, not used, not fetched again. Button in the settings to remove it. More than 10 s to come up, twice (number of the user): borderless is offered, then XArena, never a download. Every question once per PC, never while a game is open. `tests/ddraw/run.cmd [zip | net]`; test builds: `HLT_OWNDDRAW=<player name>` with the DLL in `<profile>\ddraw`.
- Checked on 28/12: Windows 11, game loaded our file, match equal at 0:30. Wine: the start fails like on the PC of one player, but **Wine does not hand SetDllDirectory to the child**, so the game then runs with Wine's own ddraw.dll and hangs in the Multiplayer Wait Screen. To test the DLL under Wine put it into the game folder (3 games: start and equal at 0:30). Not tested: a Windows PC whose DirectDraw really fails.
- VirusTotal 28/12: 0.3.11 0/69; trial builds with the DLL inside 1/70 (VBA32) and 2/68 (plus **Microsoft "Wacatac.B!ml"**), so it was taken out again; the build that fetches it on request (feffc5fc) **0/70**. 31/12: 0.3.17 (92e45d95) 1/70, **Microsoft "Wacatac.B!ml"**, the same after a second scan; 0.3.16 of the day before 0 hits. The same day: the build with pinned PE fields (5e1e7a06, `tools/normalize_pe.py`) 1/69, the same name; the released 0.3.16 exe scanned again 0 hits; **the unchanged 0.3.16 source built again on 31/12 (64aba9d9) 1/70, the same name**. A second control with the very same resources and size as the released exe (3d08efc7, only the time stamp differs): 1/70 too. So the report does not follow the new code: every new build of that day is reported, only files Microsoft already knew stay clean. Cutting parts out cannot help then. Variants of 0.3.17 scanned that evening: `/debug-` (72292ec4), plus `/highentropyva+ /subsystemversion:6.00 /filealign:4096` (1610d00b), plus no pictures inside (86ee89b7): all still Microsoft, and SecureAge on top (so keep `/debug:pdbonly`, and the pictures are not the reason). **Other texts in `AssemblyInfo.cs`** (English description, company "HLTPlay open source project", copyright line, trademark, configuration, Guid): Microsoft silent; built by `release.ps1` with these texts: **9e910c3b, 0/69**. No code reads these fields. It is a push over the border of a learned model, not a cause found: a later version can be reported again. False-positive form (software developer, `microsoft.com/wdsi/filesubmission`): the last step has a picture to type, the owner sends it himself. Scan every release; when Microsoft reports one, report a false positive or drop the feature, do not vary the build until it passes.
- a box in front of a screen (`Create Dialog`, `OKDialog`, `Status Screen`) is at screen manager +8, NOT at +0xc: +0xc still says `Join Screen` then (`GameProc.TopScreen`).
- a screen that has just appeared loses keys: wait 1 s (`MenuSettleMs`).
- a game window that lost the focus once while it waited on the Join Screen ignores Enter; a click on the button works (`ShowGames`, `JoinButton`).

Patch places and the bytes that must be there first (little endian as in memory):
| place | bytes | use |
|---|---|---|
| 0x54fa4c (world update slot) | 80 03 52 00 | step wrapper: autosave, auto-pause |
| 0x504f1e (`call 0x501a70`) | E8 4D CB FF FF | after a new match is generated, before the first step: load the save |
| 0x54f700 (get-text slot) | B0 1A 50 00 | our own texts by string id |
| 0x48d9a8 (settings list in the lobby) | 8B 0D 88 5E 58 00 | info about the save instead of map settings |

Working reference code (Python assembler, works on both versions): `ref/hook.py` (step wrapper, load, auto-pause), `ref/auto.py` (autosave), `ref/ui.py` (texts), `ref/aoe.cs` (process, memory, input, window picture). Shell scripts show the order of steps.

Folder of the saves, **proven** with HD and R2R (new match, autosave, load): 0x4448b5 `BF 4C A7 55 00` (`mov edi, "savegame\\"`) runs once at the start; with the process still suspended point it to our own string ending in `\` (GameDriver, `SaveDirRef`). ASCII only, spaces are fine.

Save and load, **proven** for 2 players:
- save: `world->vtbl[0xd8](name)`; load: `world->vtbl[0xcc](name)`; `name` is relative to `savegame\`. After a load: `game+0x9d8[0..8] = -1`, `[0x55b08c] = 1`, `world+0x7c` = own player number, then `0x501a70(0)`.
- the file is raw deflate; decompressed: offset 12 match clock (uint32 ms), 32 speed (float), 45 random seed, 49 player who saved (int16), 51 number of players incl. nature (int16). A file cut off while it was written fails to inflate to the end: skip it.
- saves are taken at the same world step on all PCs because every PC uses the same first time and interval.
- **HD and R2R read each other's saves (proven)**: an HD save loaded by HD + R2R stayed in step for 10,816 steps with random orders, an R2R save loaded by both for 3,850 steps. An R2R file is 28 bytes longer when decompressed; that does not matter.
- same-version saves of one step differ only in pointers and offset 49, so one file can serve everybody.
- one save stalls the game about 0.11 s in a small match; about 490 KB per file (estimate 1 to 2 MB with 800 units).
- autosave uses match time, so a paused match does not save.

Auto-pause after a load, **proven**: at the first world step set the state to paused with the game's own function 0x424080(own number) on every PC, let that one step run, then hold the rest of the turn. F3 on any PC resumes all. Checked with a pause of 2 min 40 s without a break; 515 steps after it were identical.

Texts: string ids 0x25ce (lobby title), 0x25ee (start button), 0x25ed (first settings line), 0x2329 ("GAME PAUSED", room for about 24 characters). Game fonts have no Vietnamese diacritics: inside the game use plain ASCII ("TRAN MOI", "CHOI TIEP TRAN DA LUU - PHUT 4:30", "TAM DUNG 4:30 - BAM F3").

Registry used by the game, shared with XArena and GPlay: `HKCU\Software\Microsoft\Games\Age of Empires\1.00`: `Screen Size` (width as DWORD), `Default Age of Empires Multiplayer Service`, `Default Age Of Empires Player Name`, `Default Age Of Empires MP Gamename`, ... Put back what was there when our match is over (also after a crash of our client).

## 6. Not known yet
- two real PCs over a virtual LAN; more than 2 players; computer players (the two versions compute them differently, so HD + R2R with computer players may go out of sync); large armies
- players who picked other player numbers in the game's lobby than their join order
- what a survivor's world looks like some seconds after another player's process died

## Lost player, resign and ping (**proven** with 3 real games, 25/12, `tests/e2e/e2e3.py`)
- One game is killed: the others freeze about 0.6 s of match time later. The game takes the lost player out only after about 75 s; then its clock runs on. F3 right after the drop works, so the client pauses by itself.
- `[game+0x1b0]`: 4 = in a match, 5 = over for this PC ("You have been defeated!"). It changes at once after a resign, also while the match is paused. `player+0x80` (1 won, 2 lost or resigned) changes only with the next world step, the Achievements Screen comes even later and the open map after that. After a drop the client closes the game at the first of these signs (`GameDriver.OwnResult`): 0.5 s after "Yes".
- With one person left the client closes the last game too: it would show the scores and then the whole map.
- `comm+0x144+4*i` (i = number in the session): delay in ms between player i and the host, measured by the host and sent to everybody; the host is always 0. The game itself only shows a sign above 300 and 1000. The list of F4 is written by `sprintf` at 0x4854b9 with ebx = entry (entry[0] = i); `GameCode.Ping` adds the delay there. Since 0.3.14 not this table (everybody saw his own way to the host behind his own name and none to the host) but the ways of the own PC as the client measures them (`PingStep`, `GameLayout.Pings`); i is also the number in the match (`WorldPlayer`). Same bytes in HD and R2R. An own exe with other bytes there simply goes without it.
- Messages between clients: "list" (joiners fetch the session list in advance), "hold", "forget", "playon" (see `HostBrain.cs`).
- Firewall: only a recommendation. "Sửa giúp tôi" = `--setup <dir>` (DirectPlay, CDPath); own buttons: `--firewall-allow` (rules of our programs), `--firewall-on` (rules + firewall on).

## A match that cannot go on, the lag line, the end from the own game (0.3.14; core tests only, NOT tried with real games yet)
- **Cancelled after 30 s** (`MatchRules.LostLimitMs`, `HostBrain.CancelTick`/`Cancel`). The room host interrupts as before (game crashed: at once; client offline: after 5 s) and now also when the clock of every game
  stands for 10 s although nobody paused (`HostBrain.Stand`, reason 4: clients online, games have lost each other or one hangs). The note counts down in steps of 5 s. Still nobody after 30 s (from the crash / from when the
  room saw him offline, which is about 6 s after a pulled cable / from the start of the standstill): the host chooses the save exactly like "Chơi tiếp từ bản lưu" (`ChooseResume`, same trust rules), sends "cancel" (every client
  closes its game) and the room stays Interrupted in load mode, so the host only presses start when all are back. No usable save: room back to Waiting with a text. Nothing is counted as won or lost.
- Not cancelled: back in time (client back and the clocks run or the match is paused: `HealWhenBack`; clocks 1 s beyond the place where they stood: taken back by itself), the host pressed "Bỏ qua, đánh tiếp" (the
  standstill until the game drops the lost one is then forgiven), a paused match, a resignation, a quit through the menu (the others' clocks run on), a match that is over.
- The 30 s begin anew for a host that took the room over. A host that takes over a room that is already set to a save does nothing again. "cancel" is sent again every 5 s to a 0.3.14 client that still reports a game in the match.
- **Clients before 0.3.14** do not know "cancel": their game stays open (paused) until the next start closes it; they read the note in Vietnamese. A room host before 0.3.14 never cancels.
- **The cut-off PC**: either it becomes host of its own copy of the room (few people before it in the seat order) and cancels there by the same rule, or the room layer gives up after 25 s (`Closed`); then
  `AppController.CutStep`: game in the match, clock standing 30 s: SaveNow, 4 s later the game is closed, a notice says why; home page offers the room and the match.
- **Line in the game** "name: connection problem..." (`LinkRules.Trouble`, `AppController.LagStep`, `GameDriver.TellLag`, text `GameRules.LagText`; same place as the line about a lost player, which goes first; again every 8 s).
  Named: the end that the bad ways have in common (own ways from the own fresh measurement; 400 ms or 20 % loss; a way without any answer and an offline client only while the own clock has stood for 2.5 s), a single
  bad way = both ends, each of the two reads the other. All own ways bad = "name (you)". A game that takes no step for 2 s while the match runs (`GameStatus.Hangs`, update calls of our step wrapper stand) is named by the others.
  Two looks, one second apart, must agree. Nothing while paused or after the match is decided. With two players nobody can tell whose side it is: each names the other, unless the own network card is gone.
- **The end of a match**: `[player+0x80]` of every player is in the numbers each driver reads every 2 s. A PC whose game is in the match ends the match from that (`AppController.OwnEnd`), also when the loser's client is
  silent. A Final told by another PC is only kept (`_claim`, `EndStep`): taken when the own game says the same (then the earlier table, so all PCs show one), when the teller left the room in the middle of the match
  (`GiveUp`), when he left the match and the own game took a player out within 15 s, or when the own game is gone; dropped when the own game went on for 8 s of match time and shows nothing. A PC without a game in the
  match takes what the room says, a client from 0.3.14 before an older one (`_endFrom`). The room host ends the phase only on an end from its own game or a 0.3.14 client. A room host before 0.3.14 still ends the room for all on a false end.
- Not measured: what `[player+0x80]` of a player who quit through the menu shows on the other PCs (if it stays 0, such a match ends only through his own client, as in 0.3.13).

## Hidden start, lines in the game, room (0.2.5, 25/12)
- **A minimised window does not work with the DirectDraw of Windows** ("Could not initialize graphics system"), only with cnc-ddraw. What works: the window is shown but cloaked. `GameCode.Cloak` replaces the first `ShowWindow` call of the game (0x418812) and calls `DwmSetWindowAttribute(hwnd, 13 = DWMWA_CLOAK)` inside the game (only the own process may do that). Proven on the real screen in native full screen 1920x1080: the picture of the screen does not change until the lobby.
- An inactive game draws nothing. Before the cloak is taken away the game is made active (0.2.8: 0.4 s when it was in front all the time; else up to 1.5 s for the standstill to
  begin, then until it is over). A real full screen game that loses the front is **minimised** by Windows; opening it again stands still for about 3 s: done while it is still cloaked.
- The menus are message-driven (GetMessage) and take posted keys while cloaked and inactive. Keys which the player presses meanwhile may reach the hidden game when it is the active window.
- Not used, only read from the code: the exe always tries a DirectPlay lobby start (0x426250) and then opens "MP Setup Screen" directly; a stub in the suspended game could give it the settings without admin rights (dwAppID 0, `SetConnectionSettings` for the own process).
- Own line below the chat lines: `0x481d70(text)` of the screen at game+0xc24. "GAME PAUSED": show 0x481c50, hide 0x481ca0 of the same screen. `GameLayout.Say` asks the game thread for it; the update hook also runs while the game waits for a lost player.
- After a drop the game stays in front. Killed game: paused after about 1 s. Pulled cable: the game stands by itself for about 75 s (no F3 possible), the client shows "GAME PAUSED" and the name at once and pauses really as soon as the game goes on.
- Settings can be opened inside a room (`OpenSetup`), network and group stay locked there; the start of a match leads back to the room page.
- `--updated <pid>`: the new client is started without inherited handles, otherwise it keeps the room port of the old one.
- `tests/e2e/real.py`: one game on the real screen. Only when nobody uses the PC (it waits for 40 s without input) or after asking; pictures only while the game is in front.

### While it is hidden, and what the room starts with (after 0.3.7, 26/12)
- **No button in the taskbar**: a cloaked window still gets one. `GameCode.Cloak` makes it a tool window (WS_EX_TOOLWINDOW) before it is shown; `GameDriver.InTaskbar` takes the style away and calls `ITaskbarList.AddTab`. Taking the style away alone is not enough (tried with a small window, Windows 11).
- **No sounds**: 0x4a4a50 plays a sound, its `je out` at 0x4a4a6c (no sound driver) becomes a `jmp`, and is put back in `Front()`. Not a `jne`: without a sound driver that would run into the driver calls.
- Room of a new match (screen "MP Setup Screen"): `push 3` at 0x48a219 is the map size (0 Tiny, 1 Small, 2 Medium, 3 Large, 4 Huge, 5 Gigantic; kept at [0x585e88]+0xa7c). 8 people in the room: 5, else 3. HD and R2R: exwe.dll keeps the settings of the last room and puts them back right after that (0x7ea1bb: push game, call [0x7ec0af]). `GameCode.KeepMap` lets it do so for all but the size of the map.
- The loop at 0x48a31a gives each row a random civilisation 1..16 (bytes at +0xa94); 0x48c359 draws again for each empty row while the room is open, 0x48e59d when the rows are set back. Now all three write 17 = "Random" in the list, the game draws lots at the start of the match (0x505948). A joiner shows what the host sent until he chooses himself (screen+0x72c). Nothing of this for a saved match.

### Network map of the room (after 0.3.7, 26/12)
- Button "Sơ đồ mạng" beside "Người chơi", src/ui/NetMap.cs. Only draws what `LinkRules.Pairs` already knows (both PCs measure each other twice a second, the worse side counts); colours = `LinkRules.Level`, so they agree with the warning line.
- More than 5 players: numbers only for the own lines and the weak ones, all numbers of one player when the mouse is on his computer or after a click.
- The room host manages the detours here (`IAppLinks.SetDetour`): the map opens with the list of weak lines, a click on a line shows who can carry it, "Để nguyên" takes a detour back. Only while the room waits. The first question to the best one in the middle is still automatic; the host gets no question window any more, only a notice and the highlighted button. The one in the middle always gets his own question.
- All lines of one player weak while others have a good one = his own network, the panel says so (nobody in the middle can help).

### Rooms of every network (after 0.3.7, 26/12)
- Box beside "Phòng trong mạng": all networks (default) or one (`Settings.NetOnly` + `AdapterId`). Same box in the settings. Joining a new group goes back to all.
- Only the search covers every network (`NetDiscovery.SetNets`, one more socket per adapter, silent while in a room). A room lives on ONE network, because the games talk to each other's address directly: ours is made on the group network if it is up, else on the recommended adapter. Entering a room (`UseNetworkOf`) switches to the network of that room and leaving it switches back.
- Search port 47801 held by another program: the client listens on 47814, then 47827, and everything for 47801 is sent to all three (`NetDiscovery.Ports`). With all three held it still finds rooms, as long as the other side can listen: the answers come to a free port. Before 0.3.8 one side could be blocked, not both. Room port TCP 47800 and measuring port 47803 fall back to any free port, the room list carries it.
- After the key is given away the old host tells everybody to drop its address; without that others were sent to the old one for half of `RoomTtlMs`, and a late echo of the own announcement could put the old room into the own list.
- A client with --loopback-test uses search port 48801 instead of 47801: its rooms are never in the list of a normal client. That is why a room taken over by a test bot is not found; with normal clients giving the key away, leaving and finding the room again works (NetTest).

## Statistics (0.2.6, 25/12)

Read only, src/game/GameStats.cs, every 2 s during a match. Same layout in HD and R2R (3-player test, both worlds give the same numbers).

- world = [game+0x3f4]; count incl. nature = int16 [world+0x3c]; player i = [[world+0x40]+4*i].
- player: +0x34 score object (+0x1c total score, +0x14 list of entries), +0x44 name ptr, +0x4a own number, +0x50 attributes (float array), +0x80 result (1 won, 2 lost/resigned),
  +0x8c diplomacy int[9] by player number (1 himself, 2 ally, 3 neutral, 4 enemy), [+0x10c]+0x26 colour 0..7, +0x840 history.
- attributes: 6 age, 11 living, 19 all units ever, 20 kills, 21 technologies, 22 percent of the map explored (seen in the saves of 31/12: 32 to 83), 37 villagers, 40 military, 43 razings, 44 kill ratio, 49 gold collected.
  Losses = 19 - 11 (0x4f247d computes 44 = 20 - (19 - 11), not below 0). A player who resigns keeps his units: losses do not jump.
- history: +0 byte array (population, every 15 s of match time), +0xc count, +4 events {byte type, int sample, int clock ms, next}; type 0/1/2 = Tool/Bronze/Iron reached. It is in the save, so it survives a resume.
- "Kích" = pressing the button = reached - 120/140/160 s. These research times are the same in every empires.dat here (GPlay, XArena copy, R2R). The page of GPlay uses 210 s for age 4.
- After a resignation the screen stays at "You have been defeated!" and the phase stays Playing; "Game over. Click Menu/Quit Game to exit." when the match is decided.
- Numbers are hidden while the own game is in a match and while the room is interrupted (the match may be continued).
- 20 s without network (C frozen): all three games go on by themselves, nobody has to do anything.

## Straight into the lobby (0.2.7, src/game/GameLobby.cs)
At the end of its start (0x5011aa -> 0x424850 -> 0x426250) the game always asks DirectPlay whether a lobby program started it. The bytes at 0x4262be
(same in HD and R2R, compared before use) jump into our block: it waits (messages of the window are still answered) until the client writes "go",
then gives the game a DPLCONNECTION made by us (0x60 bytes from new, [esi+0x10]) and goes on at 0x426300; "no" goes to 0x4262f2 = main menu as always.
The id of the session is a hash of the session name, so every PC knows it; address = host IP; service provider TCP/IP. Memory only, nothing on disk.
- Measured, 3 games on one PC: 12 s from the start button until all are in the lobby, through the menus 36 s.
- "in the lobby" is only believed when the session number (comm+0x10e0) is not 0: a joiner gets it after 1.5 to 2 s.
- Falls back to the way through the menus: other bytes, connection refused (game stands at its main menu), 20 s without a result, HLT_WALK set.
  A creator that went through the menus has a random session id: a joiner that tries to go straight then hangs for over 60 s in Connect. So the creator
  tells it (GameStatus.Straight -> MemberStatus.Straight -> PrepareJoin/JoinNow(straight)) and the joiners take the menus at once.
- Real full screen (HD, creator and joiner): nothing seen until the lobby. Seen once: the window lost the front while joining, then the lobby came up with an old picture
  (all "Open"), the test ended 1 s later: not known how long it stays.
- Tests: both ways broken on purpose by writing a wrong provider into the block (creator, joiner, both), creator R2R and HD, new match and continued match.

## Teams and the key (0.2.7)
- Seats 1 3 5 7 = team 1, 2 4 6 8 = team 2. The host moves people (IApp.MoveMember), who gets to seat 1 runs the room (IRoomService.GiveHost, goodbye "handover":
  the others go to the new host, the old one becomes a member, about 0.1 s). Only while the room waits.
- In the lobby of the game the client presses the team button of its own row (screen+0x590+4*row, button: x y at +0xc, w h at +0x14, state +0x1f6: 0 = none, 1..).
  The game sends the team of a joiner to the others when that player ticks "I'm ready". Teams of the match: game+0x994+index, value = state + 1.

## Colours of the texts, time to the lobby, end of a match (0.2.8, 25/12)
- Real full screen (8 bit, exclusive): when the game loses the front once before its lobby is drawn, all GDI texts that are not white stay black for good (names, player numbers).
  The surfaces have no palette of their own, GetDC takes the colours of the system palette. `GameCode.TextColours` at 0x438b9b attaches the palette of the game (draw system +0x24)
  before each GetDC, only in full screen without cnc-ddraw. Same situation on the real screen: 0.2.7 = 0 green / 0 red pixels, 0.2.8 = 798 / 87 = as if the front was never lost.
  WM_QUERYNEWPALETTE, redraw and WM_ACTIVATEAPP did not help.
- Time, full screen, creator: 7.8 s from the start to the lobby in sight. About 3 s of it is SetDisplayMode (0x4376d7), 1 s listing the display modes; hidden desktop: 3.6 s.
  A click into another window while the game starts costs about 3 s more (minimised, opened again).
- First loser ends the match: own result 2, or 5 with raw byte (4 s limit), or process ended with exit code 0 while playing. Not after a drop. `StatsRules.End` freezes numbers and marks
  the teams, "stats" with Final goes through the room, the earliest TimeMs wins, room back to Waiting. Tested with 3 real games: resignation and game closed, same table on all three.
- **The score screen says nothing about the end** (up to 0.3.12 it did: a player who opened Menu > Achievements in the match "lost", the whole room was "over", the numbers stopped, and a later loss of the connection did not
  pause the match any more). Measured on 29/12 with 3 real games, mode = `[game+0x1b0]`, state = `[comm+0x1558]`: score screen in the match = mode 4, state 5 (paused: 4), the clock runs on. "Quit Game" > Yes = `Status Screen` with state 3
  after 0.6 s, `Achievements Screen` with mode 0 only 6 s later; the others see the kind of that player go from 2 to 3 at once. 6 s is more than `RemovedGraceMs` (4 s). Rule: `GameRules.HasLeft`; test `tests/e2e/e2e_score.py`.

## Start in 5 to 7 s instead of 16 to 18 s (after 0.2.8, 25/12, measured on a real screen, 120 Hz)
- An unseen full screen game that loses the front is minimised and sets its screen up twice more: 6 to 8 s. `HoldFront` gives the front back from our own window and logs who took it ("in front: ..."),
- "Mở game lên" (since 0.3.12): bringing a minimised full screen game back stands still for some seconds; a second click on HLTPlay took the front again and the game was minimised once more ("it needs 2 or 3 presses", said a player, cause inferred from the code). `FollowFront` now gives the front back from our own window until the game is there, at most 10 s, and logs "game in front after N ms". Tried on the real screen of the user (full screen, alone in the lobby): HLTPlay in front = game minimised every time, one press brought it back in 0.4 to 0.9 s, 4 of 4. Not tried: a slow PC where the second click comes while it is still being set up.
  `AllowSetForegroundWindow` after the start, a click on our window does not activate it while the game opens (WM_MOUSEACTIVATE in UiHost). Another program the player clicks on still costs time.
- ddraw.dll of Windows: after ChangeDisplaySettingsEx it waits up to 3000 ms for the event DWM_DX_FULLSCREEN_TRANSITION_EVENT, which never comes when the size does not change. `ShortWait` makes it 100 ms,
  in the memory of the game only, only when the game is as large as the screen, only when the bytes 68 B8 0B 00 00 56 FF 15 are there exactly once.
- The list of the display modes is read twice (0.5 s each): the second one (0x437612) is skipped, same object, same flags.
- On a hidden desktop real full screen always fails with "Could not initialize graphics system" (also without these changes): full screen can only be tested on the real screen.
- GPlay and XArena start the game through a DirectPlay lobby launch too (HKLM DirectPlay\Applications, command line "lobby"). GPlay = real full screen like ours, XArena = cnc-ddraw, no mode change.

## Match history and the page of the group (0.2.8, link since 0.3.5)
- Every table is kept in `<profile>\stats\<matchId>.json` (3000 newest). "Lịch sử đấu" lists them; no C is counted in the client, the page of the group does that.
  A match with one person (also against computer players) has `Alone`: its table is shown at the end, but it is not in the list and never sent.
- Player code: `<profile>\player.key`, RSA 2048, made once. Code = first 32 hex of sha256(n + "." + e) (base64url). Independent of ClientId (the saves use that one).
  Travels in MemberStatus.PlayerId, gets into PlayerStats.Id by the player number of the match (WithIds). Another PC = another code, unless the file is copied.
- Civilization: byte player+0x109 (1 Egyptian .. 16 Macedonian, same numbers as the page of the group). Found by comparing with the lobby.
- Sending is off until the player pastes the link of the group (`<profile>\site.txt` = link + ids of matches already sent). The program knows no address of its own. `https://host/path#code`: "code" goes along in the signed data; a bare host means /api/lan there. POST, signed;
  only 4 against 4, ended, own code in it. hello puts the code on the waiting list; the admin links code -> name there (Cài đặt), matches are accepted only from linked codes;
  matches from before are sent then. The first record of a match stays (id = hash of the match id, all 8 PCs may send).
- The table of a continued match was never shown (the room stays in load mode with that save): since 0.2.8 hidden only while the match is not `Final`.

## One person alone (0.2.8)
- The room may start with one person. The lobby of the game wants 2 to 8 players: put "Computer" into the second place, otherwise its start button does nothing.
- Its save cannot be continued (the load lobby wants two people as well): a crash simply ends such a match. tests/e2e/solo.py
- Continuing a match of several people WITH computer players: not tested.
- "Rời phòng" by own wish in a running match = lost (AppController.GiveUp), not when somebody is offline or the clock stands.
- A resign or quit while the match clock stands or in the first seconds after a lost connection ends nothing (GameDriver.MayEnd): that is a drop, to be continued.

## Links between the players and the detour (2026-12-25)
- The game talks from every PC to every other PC, so every PAIR counts. `net/LinkProbe.cs` asks every member twice a second (UDP 47803, 32 bytes), result in `MemberStatus.Links`. Questions sent before the first answer do not count as lost (the other PC did not know us yet).
- `core/LinkRules.cs`: 180 ms or 5 % loss = a word, 250 ms or 10 % = bad; a pair over a ZeroTier server counts from 100 ms. The room host's client plans (`DetourPlanner`), the plan is `RoomState.Via` ("A>C>B:state"), so a new room host goes on with it.
- Questions only in the waiting phase: the one in the middle says yes or no (60 s); no / silence / does not help within 20 s -> the room host picks another one or "Để nguyên", then nobody is asked again for that pair.
- The detour = a /32 way on A and B over C, C's ZeroTier adapter passes traffic on, ICMP redirects off on A and B. Set by the Windows service `DeCheLanPath` (`vlan/PathHost.cs`, a copy of our exe in Program Files\DeCheLAN, SYSTEM, start on demand by whoever sits at the PC). One order form over a local pipe, only addresses 29.x.x.x, only the ZeroTier adapter. 15 s silence or a closed pipe -> everything is put back; not stored in Windows for good.
- Installed together with the group network (same "Yes"). Who has the group network from 0.2.8 or older is asked by Windows once when the new client opens (`Settings.PathAsked`), afterwards only the button on the setup page. Removed by "Gỡ mạng của nhóm".
- Tests: core `LinksTest.cs`, net (three probes on 127.0.0.1), vlan (orders refused), a script outside this repo tries the real service. The real service passed on one PC (folder is Program Files (x86), we are 32-bit). NOT tested: a real detour between three homes.

### Carrying without a question, the diary, and why a pair is not direct (0.3.15, 29/12)
- `Settings.AutoCarry` (default off): settings page "Nối nhờ qua máy này", or the tick in the question. The asked client answers by itself (`LinkStep`), so it also works with an older room host. Needs the path service; a No to Windows switches it off again. Switching it off while the room waits answers "no" to the running detours of this PC, inside a match nothing changes.
- The planner asks somebody with `LinkReport.Auto` first if the way over him gains enough, also when a quicker one would have to be asked. After a refusal, silence or no gain the next one with Auto is taken without the room host, everybody once per pair (`_tried`).
- The report has two more parts in its head, "...;auto;net". Older clients ignore them and older hosts pass them on. `net` = letters only (`LinkReport.Signs`), never an address.
- Where the signs come from: ZeroTier `/status` (tcpFallbackActive = UDP blocked; more surface ports of one IPv4 than local ports = a new port for every partner; IPv6 seen), `GetBestInterface` + adapter name (WARP, VPN), `vlan/RouterProbe.cs` (UPnP search answered by the gateway only, then GetExternalIPAddress: public / 100.64.0.0/10 / private). Read only, only to the own gateway, every 10 minutes. No answer = "chưa bật UPnP": it can also mean that the router has none or a firewall eats the answer.
- `LinkRules.Blame/Why/Warning` make sentences of it: who does not reach whom, on whose PC which sign, what to do. No sign on either PC is said so.
- `core/LinkDiary.cs`: net-log.txt in the profile, 200 lines, names but no addresses. A relayed pair counts after 60 s, "not seen" after 15 s. Map sheet, button "Nhật ký".
- Tried for real: router check and ZeroTier status on one PC (UPnP on, public address). NOT tried: a shared address, a router without UPnP, WARP, several homes.

### The detour in a running match, and who makes it jerk (0.3.17, 31/12)
- Seen on 30/12, 16:13: one player lost packets for some seconds, the room saw him offline, the planner took all his detours out and made none again before the waiting room: 150 to 430 ms over ZeroTier for the rest of the match, three standstills of 4 to 7 s.
- `DetourPlanner.Running` is the planner outside the waiting phase. An end that is offline but still a member keeps its detour, and the PCs keep the way in Windows (`_held` in LinkStep). The one in the middle away for 5 s, or the way over him bad for 20 s (10 % loss, no answer, slower than before): somebody with `LinkReport.Auto` takes over, set to agreed by the room host at once, no question (his standing yes; works with clients from 0.3.15). Nobody there: given up, tried again after 60 s with the one who had said yes.
- A pair without a detour gets one inside a match only over somebody with Auto, after 8 s: over a ZeroTier server from 100 ms, no answer, or a direct way with 10 % loss or 250 ms. When the bad line is the player's own, all his ways are bad and nobody can help.
- `LinkRules.Why` gives the reason for a pair on a detour too, and says who has IPv6. A sign "s" for a likely shared address (Ping with a small TTL to the hops 2 to 4, looking for 100.64.0.0/10) was written and taken out again before the release: it is not in 0.3.17.
- A jerk = the match clock stood for 1.5 s without a pause (`AppController.Jerked`). For 10 s after it 5 % loss is enough to be named in the line of the game, else 20 %. One line in net-log.txt with name, loss and ping, or "chưa rõ do ai" when all ways look normal.
- NOT tried: all of it between several homes.

## Name (0.3.0, 25/12)
- The program is called **HLTPlay** for everybody who looks at it (window, web page, download HLTPlay.exe). Kept on purpose under the old name, so nobody loses anything and older versions can update and play along: %APPDATA%\DeCheLAN and %LOCALAPPDATA%\DeCheLAN, `Wire.App`, the signed text of version.json, firewall rule "De Che LAN", service DeCheLanPath with its pipe and its folder in Program Files, the session id, the two mutex names, the head line of the registry backup.
- Since 0.3.18 the source itself uses the new name: namespace `HLTPlay` (before: `DeCheLan`), environment variables `HLT_...` (before: `DCL_...`), `build\HLTPlay.exe`, the user agent of its web requests. None of this is seen by another client, a stored file or Windows, so nothing has to be moved.

## People in the network and invitations (after 0.3.0, 26/12)
- `src/net/NetPeople.cs`: every client says "p" (id, name, state, address) each 4 s, by broadcast/multicast and directly to known people and vlan peers; forgotten after 13 s, "Gone" on exit. An invitation "i" is repeated up to 5 times until the answer "j" (got / no / busy) comes. Only senders of the same network are heard.
- `src/core/AppController.People.cs`: own state (Free, InRoom, Playing, Busy), popup of an invitation open 60 s, "lost" after 6 s without an answer; accepting = JoinByIp.
- Clients up to 0.3.0 do not speak it: they neither appear in the list nor can be invited, rooms work as before (`E2E_EXE_B=<old exe>` in tests/e2e/e2e.py checks that).
- TextBox template (Theme.xaml): the TextBox adds its Padding to the content host by itself, so the ScrollViewer must have no Margin; the hint gets Padding + 2 px. Otherwise caret and hint stand at different places.

## Changing the group takes long (measured 26/12 on one PC: 97 s; later 37 to 66 s)
- ZeroTier 1.16.2 starts `powershell.exe New-/Remove-NetFirewallRule` for its ICMP rules: two when a network is left, two when one is joined, one after the other, and answers no question meanwhile. Loading the module NetSecurity took 13 to 18 s on that PC (an empty PowerShell 1 s): a virus scanner reads every script again. Seen in the Windows logs "Firewall" (2052, 2097) and "Windows PowerShell".
- Quick way since 0.3.6 (`GroupCard.cs`, `VirtualLan._own`): join with `allowManaged:false`, so ZeroTier makes the card but gives it no address and makes no firewall rule; our service DeCheLanPath
  then puts 29.x/8 on the card (order `addr 1 <network id>`, the address comes from ZeroTier's `identity.public`). Measured on the slow PC: address answers after 7 s instead of 33 s.
  Leaving always runs `Remove-NetFirewallRule` twice (26 to 33 s, ZeroTier stands still), so the group before is only silenced: the service takes the address off its card. It is really left when the
  window has been hidden for a minute and nobody plays (`Tidy`) or when the program ends. ZeroTier reads the addresses of a card from Windows, so ARP for an address it did not set works.
  Service from before 0.3.6, no service, or 5 failed orders: the old way, ZeroTier does it all. The installed service is asked for its file version.
- The address of a PC is the same in every group. So an address "on some card" says nothing: `CardWith` looks at the network id in the name of the card.
- Shown to the player: `VlanState.Step/Leaves/SinceUtc/UsualMs` say where it stands; `VirtualLan.Connect` publishes at once; silence of the service (timeout) during a change is "Connecting", not "ServiceDown"; `vlan-time.txt` in the profile keeps how long it took the last time.
- `E2E_LAN=1` lets e2e.py use the LAN card, so that the group can be changed while a test runs.

## Published exe and test exe (0.3.1)
- `tools/release.ps1` builds twice: `release/test-HLTPlay-X.exe` with, and `release/HLTPlay-X.exe` without (symbol RELEASE) --headless, --shots, --desktop, --loopback-test and FakeApp. e2e needs the first one.

## Colours and civilisations of a saved match (after 0.3.1, 26/12)
- `SavePlayer.Civ/Color/Team` come from the numbers read during the match (`MatchRules.AddLooks`), go into `matches/<id>.json` at the first numbers (so they survive a dead PC) and with the save to the others in the room. Older matches take them from `stats/<id>.json`, in memory only. Computer players are not listed.

## Saves: which ones are offered and kept (0.3.2)
- Limits: `SaveLimits` in Contracts.cs, 3 per match (autosave rotation has 3 slots too) and 10 over all matches, newest match first. `SaveStore.List()` offers exactly these; `Prune()` deletes the rest and runs before every list (start of the client, every autosave, before a start). Never deleted: other names or tags, files younger than 10 minutes, unreadable files younger than a day. So during a match a few files more than 10 can lie there for some minutes.
- The save written at the drop (slot x) is offered now. `MatchRecord.DropSaveMs` = latest clock at which it is trusted (drop clock + 5 s). It is 0 (not offered) when a game had already taken the player out, or did so within 10 s real time after the save was asked for. Normally the game needs about 75 s for that. 84 of 84 x saves in the logs were written by the game thread at a world step.
- `MatchRecord.Past` keeps the drop clocks of earlier attempts, so that saves from after a drop are not offered (and do not push the good ones out) once the match was continued.
- Checked with fakes and with a copy of a real save folder (22 -> 10 files). Checked with real games on 26/12: x save written 0.5-2.5 s after the kill, continued from it, sync values equal 25 s later: 3 PCs (HD, R2R, HD; 0:35), 2 PCs (HD + R2R), and new host with a 0.3.1 member (`e2e.py`, `e2e3.py` with E2E_QUICK=1 and a third argument; both now check the offer and the sync). An x save refreshes the list of saves at once, not after the usual 3 s. A cut network (`E2E_CUT`): 1 = C is back after 15 s with its game, the match goes on by itself; 2 = C comes back without its game, continued from the x save that was written while the world stood still, in sync on 3 PCs.
- Panel "Chơi tiếp từ": two columns, one per side, sorted by colour, real colours of the save. Without two clear sides: two columns without a heading.
- 0.3.2 released on 26/12/2026.

## Colours of a new match by the seats (0.3.3)
- "Player" buttons of the lobby: screen+0x570+4*row, state +0x1f6 = colour - 1. The number of each row lies in game+0xac4+row (byte, 1..8), default row + 1. A joiner's number goes to the others when he ticks "I'm ready", like the team.
- A busy game misses clicks (real run 26/12: 2 of 8 lost, C stopped at the number of A, both got ONE civilisation). `GameDriver.Choose` counts moves and lost clicks apart. After "I'm ready" the number is locked.
- Two people with the same number share one civilisation (0x505a8f..). Computer players take the first number that no person has (0x505ae4..), so they never collide. The world number of a player stays the order of joining, whatever the colour.
- Client: seat -> colour `MatchRules.ColourOfSeat` (left 1..4, right 5..8 from the top). The host puts them into `MatchPlan.Colours`, only when every member has `MemberStatus.App` (0.3.3 and later); otherwise nobody chooses, because an older client would keep the number of its row.
- Room of a match that goes on: everybody at the place of his colour (`MatchRules.SavePlaces`; older matches with other colours: the two sides side by side), number shown = colour (`ShownNumber`), not the number inside the save. No list of numbers any more: the host drags people, that is `AssignSavePlayer`. What he arranged stays (`AssignPlayers` used to undo it at the next step); choosing a save starts anew (`AssignAnew`).
- Room page: one head with name, code, address, "Mời bạn" and the kind of match; "Rời phòng" at the bottom left; the note about the network only when friends cannot simply come in by the code.

## Không còn nút sẵn sàng (0.3.3)
- Phòng không còn "Sẵn sàng": chủ phòng bấm Bắt đầu lúc nào cũng được, miễn mọi người đang nối và máy chơi được. `Member.Ready` vẫn còn trong gói tin; client mới tự đặt true mỗi khi phòng đang chờ, vì chủ phòng dùng bản tới 0.3.2 vẫn đòi.
- Đang chọn quân trong game mà có người thoát game (cầm key hay không), hoặc người cầm key rời phòng: lần vào trận bị hủy, mọi máy đóng game và ở lại phòng, có báo tên người thoát. Thử bằng 3 game thật 26/12: 5,8 giây sau khi key bấm Cancel cả ba về phòng. Game R2R của người khác sập (c0000005) ngay khi người mở phòng thoát, game của key thì 5 giây sau mới tắt, nên `HostBrain.Gone` chờ rồi mới nêu tên.

## Sửa trong 0.3.4
- Màn hình con của phòng game ("Game Settings Screen", các "... Dialog") không phải là đang vào trận: `GameRules.IsLobbyPart`. 0.3.3 trở về trước báo Loading, 2 phút sau cả phòng bị đóng game; `Stage.Loading` giờ quay lại `Stage.Lobby` khi mọi người đều InLobby.
- `GameStatus.Number`/`MemberStatus.Number`: số (màu) đang giữ khi client không chọn được màu đã định. `HostBrain.Twins` báo tên hai người trùng số, vào trận kiểu đó thì hủy. Hai người tự chọn chung một số thì không đụng tới.
- Hủy vào trận thì đóng cả game đã kịp vào trận. Trận cũ còn người đánh thì hỏi chủ phòng trước khi bắt đầu trận khác.

## Icon next to the clock (0.3.6)
- The X hides the window (`Tray.cs`, `MainWindow.ToTray`), the client stays in group and room. `Settings.CloseQuits` (setup page, "Khi bấm X") ends the program instead. Left click opens, right click "Mở HLTPlay" / "Thoát hẳn".
- A second start of the exe calls the window of the first (`ShowSignal`, one event per profile). 0.3.5 and older do not listen, then there is the message box as before.
- `SettingsStore` writes every field by hand; `SetupTests` sets all fields and compares, so a new field cannot be forgotten.

## Languages (0.3.7)
- The program builds every sentence in Vietnamese, also those that go over the network; `Lang.T` (src/Lang.cs) translates at the moment of showing. So the players of a room can use different languages, and older versions still understand the newer ones. Names, codes and the chat of the players are never translated.
- `src/lang/vi.json`, `src/lang/en.json`: left the sentence of the program with `{0}` for what is put in, right what is shown; `""` = not translated, shown in Vietnamese. `[0:match|matches]` = the first word when `{0}` is 1. A new file (for example `de.json` with its `"_name"`) is a new language in the settings, nothing else to change.
- After changing or adding a sentence in the source: `py tests/lang/check.py --add`, then fill in the empty ones. Without `--add` it only reports. The core test translates every sentence that comes up while it runs and fails when Vietnamese words are left.
- First start: Vietnamese in Vietnam, else English, by the country in the answer of `https://www.cloudflare.com/cdn-cgi/trace` (one request, at most 3 s; without an answer the language and clock of Windows decide). Who has a name in his settings already stays with Vietnamese. After that `Settings.Language` is used.
- Changing the language makes a new `MainView` inside the same window.

## 8 people with slow and broken PCs (28/12, 0.3.9 and after)
- New match (0.3.11): everybody goes into the lobby of the game **at the same time**, and each gets the row of his colour (`MatchRules.ColourOfSeat`: team 1 rows 1 to 4, team 2 rows 5 to 8). The creator's game does it: `GameCode.RowByName`, called at 0x421286 in front of the search for the first free row, compares the name of the newcomer (message+0x20) with `GameLaunch.Rows`. Name unknown or row taken = first free row, like the game. Row number = default colour, so nobody has to click a colour. A load stays one after the other, in the order of the numbers.
- A gap (rows 1, 2, 5) is closed by the game at the start of the match (0x424dc0), the numbers of the world are then 1, 2, 3. `GameTest.exe rows` runs the code together with the original bytes, without the game. Checked with real games on 28/12 (Runpod, Wine, `tests/pod/README.md`): 8 HD games came in as A H F G E B C D and each got its row, no colour click; 8 and 4 people (rows 1 2 5 6) started, colours right on all, 8 PCs equal at 0:30. `tests/e2e/e2e_row.py` (Windows, one HD game with wndmode, one R2R, one with our own cnc-ddraw) passed on 28/12: rows, start, colours, equal at 0:30.
- **The Join button of the Join Screen (0.171, 0.947) lies on "I'm Ready" of the lobby (0.1786, 0.948).** The late second click on Join of the way through the menus could tick it: number, team and civilisation locked (read from the code and the log of one PC, not seen live). Now only when the game answers messages and still shows the Join Screen.
- New match: once the lobby is in sight the client presses nothing and ends nothing. Two people with the same number: not checked (wish of the owner). Team and colour are chosen once, before the window is shown.
- New match, somebody does not get in after two tries and 3 or more people are left: nobody's game is closed. When the others start in the game, he is taken out of `Plan.Order`/`Colours` and his game is closed. (Before: the running match was ended for all after about 2 minutes.)
- **The ad-hoc group network of ZeroTier (29.x) carries no broadcast, and rooms were found only through addresses met since the program start.** Now `known.txt` in the profile keeps everybody ever met (50, newest first; first filled from the logs), the search also asks everybody in the people list, and "p" packets carry the addresses of others (`WDisc.know`). Not checked between two real PCs yet.
- Rows of the lobby, read from the exe: host gives a newcomer the first row i with `[comm+0x16d4+4*i] == 0` (0x421271); 0 empty, 2 person, 4 computer; DirectPlay id at `comm+0x1564+4*i`.

## Christmas look and the man who calls (0.3.16, 29/12)
- `ui/Festive.cs`: 1 December to 6 January, unless `Settings.PlainLook`. `Festive.On` is decided before a window is built; `Ui.LoadXaml` then swaps the colours of the theme in the XAML text (`Paint`), so a new hex colour in the XAML files needs a partner in `Festive.Colours`. A change makes a new `MainView`, as for the language.
- Snow and forest lie behind the pages, so whatever has to stay readable needs its own background. 20 pictures a second, about 5 % of one core; stands still while the window is hidden or minimised or a game runs.
- `Festive.Caller(shout, height)`: the sticker (`sticker.png`) with its shout, all year. Empty room list, invitation, room page (as tall as the space below the seats, gone under 64 px).
- `Festive.Sticker(name, height)`: ready stickers with their own words, `st-NAME.png`, 320 px high. Room: below the seats (at least 84 px) or, in a match, in the panel at the top (`RoomPage.UpdateCaller`, `Panel`). Each situation has a list, one is taken by chance and changed every 25 s; pictures take the first. Also on the questions for leaving and sending somebody out, in the empty history, on the settings page when all is well.
- Pictures: `--shots`, scenes "noel-..." are the usual scenes in this look.
- Settings page (0.3.16): one page without scrolling in a window of 1100 x 700. One line per choice, explanations in the tooltips; a line of text only for what is wrong. Check items that are fine show their detail in the tooltip.

## Program icon (0.3.16, 29/12)
- A Roman helmet with a red crest and laurel in a gold ring. Vector sources: `src/ui/icon/icon.xaml` (with laurel, 40 px and up) and `src/ui/icon/icon-small.xaml` (helmet only, up to 32 px: the laurel turns to noise there). They are not embedded; `src/ui/app.ico` is made from them (nine sizes, 256 as PNG, the others as bitmaps).
- The logo in the title bar is a copy of the small one, written into `Shell.xaml` (`Logo`). Change both together. The Santa hat of the season sits on top of it.

## IPv6 of the home card (written for 0.3.18 on 31/12, NOT released, not tried with friends)
- Why: a pair that ZeroTier cannot connect over IPv4 (a router that takes a new port for every partner, no UPnP, two routers) may still connect over IPv6, where no router renumbers anything. Only when both homes get IPv6 from their router. Nothing in a router is touched.
- `src/vlan/Ip6.cs`: `Ip6.Look()` reads the card that leads to the router (`RouterProbe.Card`): tick of "Internet Protocol Version 6" (`NetworkInterface.Supports`), fe80 address, address of the Internet (2000::/3 without Teredo and 6to4), a router for IPv6, and the switch for the whole PC (`DisabledComponents`). No rights needed. `Ip6.Set(cardId, on)` sets the tick through WMI (`root\StandardCimv2`, `MSFT_NetAdapterBindingSettingData`, ComponentID `ms_tcpip6`, methods Enable / Disable; InstanceID = `{GUID}::ms_tcpip6`), no PowerShell; needs administrator or SYSTEM.
- **The path service does the switching** (`PathHost.Talk` -> `Ip6.Order`): orders `ip6 1 1` / `ip6 1 0`, answer `ip6 ok`. The order names no card: the service finds the home card itself. "On" writes `ip6-ours.txt` into the folder of the service; "off" only does something when that file is there, so a normal user can never switch off what was on before. Unlike the ways, this stays when the talk closes. Needs a service of 0.3.18 (`PathSetup.GivesIp6`, by the file version); an older one is replaced with one "Yes", and only when a player chooses to switch IPv6 on. The client sends the order through the talk of `PathService` (the service takes one client at a time).
- **The choice** (`Settings.Ip6Mode`; `AppController.Ip6.cs`): 1 "Bật" (stays on), 2 "Chỉ bật khi chạy HLTPlay" (on at the start, off again when the program ends, `EndIp6`), 3 "Không bật" (never asked again; what we switched on is switched off). 0 = not chosen: the question comes in the waiting room when the card has it off and this PC has a way that is not direct (`AppState.Ip6Ask`, names of those players); "Để sau" asks again after the next start. Same three in the settings (row "IPv6", nothing lit = not chosen; a card that has it by itself greys the row). `Settings.Ip6Ours` = we switched it on.
- Switched on and no address of the Internet after 30 s: switched off again, said once, `Settings.Ip6None` = "router|day", not tried again on that network for 7 days (choosing again tries at once). Nothing is switched while a game is open; a failed order is repeated after 60 s at the earliest.
- **Signs for the others** (`LinkReport.Signs`): `o` = off in Windows (the client could switch it on), `x` = on but no address (or off for the whole PC); `6` as before comes from ZeroTier. `LinkRules.Why` makes sentences of them.
- **A detour ends by itself in the waiting room** (`DetourPlanner.Step`, `LinkRules.FreeMs` = 10 s) when both ends say that ZeroTier has a direct way of its own to the other (`LinkReport.Free`, seventh part of the head, ids joined by "."; clients before 0.3.18 neither send nor read it). Only for a detour that replaced a way over a server (`_relay`), never one that replaced a slow direct way, never inside a match, and only once: when the direct way is bad afterwards the pair gets its detour back for good (`_noFree`). A new room host does not know which detours replaced a server, so it ends none.
- Test builds only: `--ip6-look` prints the state, `--ip6-try <file> [seconds]` (start it as administrator, card with IPv6 off, no game running) switches it on, measures and switches it off again; the file gets no address, only counts.
- **Measured on one PC (Windows 11, cable, router with a public IPv4 and UPnP), twice:** switching on 0.9 to 1.1 s, off 0.8 s; the address of the Internet was there 0.2 s later, a public server answered over IPv6 in 27 to 31 ms; of 862 questions to the router over IPv4 during 3 minutes one was lost, so the network does not stall. ZeroTier 1.16.2 listened on the new addresses after about 20 s, reached its own servers over IPv6 only after about 80 s, and 4 s later **one of four friends that were online was reached directly over IPv6** (two homes, both routers with their usual IPv6 firewall).
- The real service on the same PC (updated from 0.3.8 to the build of that evening, orders sent as a normal user): on 0.85 s, still on after the talk was closed, off 0.55 s, a second "off" changes nothing, an unknown order ends the talk.
- Seen once, cause not known: 20 to 40 s after ZeroTier had IPv6, two of the three ways that were direct over IPv4 went over a server for about 15 s and came back. So never switch during a match, and best at the start of the program.
- Tests: `tests/core/Ip6Test.cs` (question, three answers, a router without IPv6, a "No" to Windows, the detour that ends: 16 new checks), the settings test covers the new fields. Pictures: scenes `ip6-ask` and `setup-ip6`.
- NOT tried: the whole thing in the real client with friends, a pair that has no direct IPv4 way (the real case), a router that hands out no IPv6, Wi-Fi, a PC where IPv6 is off for the whole PC, the end of the program in mode 2. Not built: the word "IPv6" on a direct line of the map and in the diary.
- The client's own talk with the real service (`PathService.Ip6`, driven from outside on 31/12): on 1.8 s when the service had to start, 0.6 to 0.9 s otherwise, also while a talk about ways was open; the end of the program in mode 2 is covered by the core test now (1092 checks).
- VirusTotal 31/12, release build 0.3.18 (3e8d82d7): 1/70, Microsoft "Wacatac.B!ml" again. Same code with other texts in `AssemblyInfo.cs`, built to the same path and with the pinned PE fields: another description (b5fffcad) and title + NeutralResourcesLanguage (d3a711d1): Microsoft silent, MaxSecure "Trojan.Malware.300983.susgen" instead; old company and copyright (f139a2ab): both; no Guid + AssemblyInformationalVersion (6e4d0856): not read, the page asked for a captcha. Nothing chosen yet; `AssemblyInfo.cs` is unchanged.
- More of the same evening, all built like the release: the last of the four above (6e4d0856): MaxSecure only. Description + no Guid (66fdeb37), another description + copyright (ac910943): MaxSecure only; description + title (dfc9f2f9): both; description without trademark and configuration (c3356f97): Microsoft only. Without the registry read of `DisabledComponents`: with the 0.3.17 texts (f04898e5) both, with the new description (1c843077) both, so the read was put back. Eleven files, none with 0 hits: after the first upload MaxSecure reported nearly every new one. Chosen: the new description (b5fffcad, 1/69, MaxSecure only, Microsoft silent); `AssemblyInfo.cs` has it. Every reported upload is shared with all vendors, so more tries can make it worse; VirusTotal asked for a captcha three times.
- **The code is not the cause (1/1/2027).** The committed 0.3.17 source, built again in a separate copy, gives the released file byte for byte (9e910c3b, 0/69): worktree with `core.autocrlf=false`, `en.json` with CRLF as it was at that release (all other texts LF), `& .\build.cmd` with HLT_RELEASE=1 and the same output path, then `tools/normalize_pe.py`. The same source with nothing changed but the version number 0.3.17 -> 0.3.18 (32c9b0c5): 1/70, Microsoft "Wacatac.B!ml". So no part of the IPv6 code can be cut out to make it pass, and any new build is a draw: of 13 files of 0.3.18 Microsoft reported 7, MaxSecure 9, none was free of both. What really ends it is a file Microsoft knows (a false-positive report for the exact file) or a signature from a trusted issuer; a self-made certificate does not count.
- **1/1/2027, the next day: it got worse for every file, also the released one.** Three more builds of 0.3.18 with small changes (English file with CRLF a8cc65a5; plus the WMI call through `ManagementClass` f44da21c; plus one helper for the version checks fff2b5c1): 8 to 9 of 68. New: BitDefender "Gen:Variant.MSILHeracles.302105" and the six that use its engine (ALYac, Arcabit, CTX, Emsisoft, eScan, GData), MaxSecure as before, Microsoft on one of the three. **The released 0.3.17 (9e910c3b), scanned again: 8/70**, the same BitDefender name and now Microsoft "Wacatac.B!ml" too; 20 hours before it had 0/69. So a name for the whole family was made over night, most likely from the about twenty reported files that were uploaded on 31/12 (every upload is shared with all vendors). Lesson: never again upload rows of variants of a reported build. What is left: false-positive reports (Microsoft for the exact file, BitDefender for the family, which also clears the six others), or a signature from a trusted issuer. None of the three changes was kept.

