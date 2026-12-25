# How the parts work together

`src/Contracts.cs` has the types. This file says who does what and in which order.

## Parts and folders
| part | folder | implements |
|---|---|---|
| net | `src/net` | `IRoomService` (class `RoomService`), `INetAdapters` (class `NetAdapters`) |
| game | `src/game` | `IGameDriver` (class `GameDriver`) |
| setup | `src/setup` | `ISetupService` (class `SetupService`), `ISaveStore` (class `SaveStore`), `ISettingsStore` (class `SettingsStore`), `Text` helpers |
| core | `src/core` | `IApp` (class `AppController`), `Program`, headless mode, log |
| ui | `src/ui` | `MainWindow` over `IApp`, `FakeApp` for demo and pictures |

Constructors, so that everybody can compile against them:
- `new RoomService(string logFile)`; `new NetAdapters()`
- `new GameDriver(string workDir, string logFile)` (`workDir` = a folder in the profile for our ini file etc.)
- `new SetupService()`, `new SaveStore(string profileDir, string saveTag)`, `new SettingsStore(string profileDirOrNull)`
- `new AppController(IRoomService, INetAdapters, IGameDriver, ISaveStore, ISetupService, ISettingsStore, AppOptions)`; `AppOptions` (in core): `SaveTag` (text added to save names, for two clients on one PC), `DesktopName`, `RoomPort`
- `UiHost.Run(IApp app)` shows the window and returns when it is closed; `UiHost.RenderScenes(string outDir)` writes PNG pictures of all scenes off-screen
- `static class Text` (setup): `ToGameName(string nickname)` (ASCII, no diacritics, at most 15 characters, never empty), `Clock(int ms)` ("4:30")

Shared helper code goes into the part that needs it; do not edit other folders.

## Command line (`Program`, core)
- no arguments: the window
- `--setup <gameDir>`: `ISetupService.RunElevatedSetup`, no window
- `--shots <dir>`: `UiHost.RenderScenes`
- `--headless`: no window; commands as lines on stdin, state as JSON lines on stdout (for end-to-end tests); together with `--profile <dir>`, `--tag <text>`, `--desktop <name>`, `--port <n>`

## Room
The client that creates a room is the server for the others (TCP, default port 47800; search by UDP broadcast 47801 on the chosen adapter). All members hold the same `RoomState`. When the host's connection is lost, the online member with the lowest seat takes over with the last state and the same `RoomId`; the others connect to that member's `Ip`. Somebody who comes back with the same member id gets the old seat. A member whose connection is lost stays in the list as `Online=false`: for 30 s while the room waits, without limit while a match runs or is interrupted (the host can remove it).

## Starting a match (core of the room host)
Allowed when: phase Waiting or Interrupted, everybody online, `SetupOk`, and has a variant for the room's `DataGroup`; for Load: a save is chosen, its known human players equal the members, everybody has a different valid `SavePlayer`.

1. Host: `HostUpdate`: phase Preparing, new `Plan` (Attempt + 1). New match: `Order` = by seat with the host first; `MatchId` new. Load: `Order` = by `SavePlayer` ascending (join order must equal the player number; the creator of the session is the member with the lowest number, not necessarily the room host); `MatchId` stays.
2. Load: the host sends the save file to every member that does not have it (`Send` "need" / `SendFile`). Each member checks the hash, `ISaveStore.Import`, answers "have".
3. Every member calls `GameDriver.Launch` at the same time. The creator goes to InLobby, the others stop at WaitingTurn.
4. When the creator is InLobby, the host lets member 2 join (`Send` "join"), waits for its InLobby, then member 3, and so on. No progress for 60 s: one more try for that member, then the start fails with a clear text and all games are closed.
5. New match: the players choose civilisation, map and team in the game's lobby and start there. Load: when all are InLobby the host sends "ready"; every client calls `ReadyUp`, then the creator `PressStart`.
6. All Playing or Paused: phase Playing; the host builds the `MatchRecord` from every `WorldPlayer` and spreads it; every member stores it with `ISaveStore.WriteMatch`, then `Prune()`.

## While playing
Each client reports its `MemberStatus` about once a second and after every phase change. `Sync` of the last autosave is compared by the host for equal match times; a difference raises a clear warning ("Hai máy đã lệch nhau từ phút ...").

Save names and the meaning of "newest save": see the comment above `ISaveStore` in the contract. Example: `lan_1a2b3c4d_02_0.gmx` is slot 0 of the second attempt. Three slots, 30 s of match time.

## When somebody drops
A member's game is Crashed or its client is offline for more than 5 s while phase Playing: the host sets phase Interrupted with a note (who, at which match clock) and sends "savenow" to the others. Every client at once protects its newest save from before the drop (`ISaveStore.Protect`): the autosave goes by the match clock, so it stands still while the game waits for the lost player, but when the others play on it starts again and would overwrite all five old saves within about 2.5 minutes. Saves written after a player was removed from the match are never offered for continuing with everybody. Nobody's game is closed by that; the players see it in the window and may also play on.

`ResumeAfterDrop` (host): takes the newest save (rule in the contract) that is valid on any online member and fetches the file when it is not local, sets Mode Load, assigns `SavePlayer` by member id, then nickname. When all needed players are there the host presses start; old game processes are closed by the next `Launch`.

If the save made at the drop does not turn out to be trustworthy (see FACTS section 6) it is not offered; then the last regular autosave is used, at most 30 s older.

A match that ended normally (Finished) brings the room back to Waiting.

After a crash of the whole PC the client offers the way back: the last room if it still exists, otherwise "continue match" on the home page from the newest save.

## Virtual LAN that comes with the client
The friends must not have to install or configure a virtual LAN themselves. Types in `src/ContractsVlan.cs`; part `vlan`, folder `src/vlan`, class `VirtualLan : IVirtualLan`, constructor `new VirtualLan(string profileDir, string logFile)`. It is an offer, not a must: a real LAN, Radmin VPN or any other virtual LAN keeps working through the adapter list.

Core:
- `AppController` gets it as an extra last constructor argument `IVirtualLan vlan` (null = not available), shows `AppState.Vlan` and implements `IAppVlan`.
- Program start: the code is `Settings.GroupCode`; when that is empty, the first line of `nhom.txt` next to the exe (so one person can hand out a ready-made copy). With a code and an installed program: `Connect(code)`.
- Phase becomes Ready: the adapter with `VlanState.Ip` is chosen by itself (`IRoomService.Start` again), unless the player is in a room or chose another adapter by hand since the program started. Lost again: back to the recommended adapter.
- A room or a running match is never disturbed: no reconnect, no other adapter, no installation while the player is in a room.
- Program end: `Disconnect()`, so that the PC is reachable for the group only while the client is open.
- `--setup <gameDir>` runs `ISetupService.RunElevatedSetup` and then `IVirtualLan.RunElevatedInstall`, so the player answers one admin question. `--vlan-setup` and `--vlan-remove` run only the vlan part.
- Check list item "lan": Ok when the own virtual LAN is Ready or another virtual LAN adapter exists, otherwise Warn with what to do.
- Everything it reports is shown as text; nothing in the client waits for it without a limit.

## Threads
Services raise events on any thread. `AppController` handles all of them one after the other on its own queue and publishes a new `AppState`. The window only renders `AppState` and calls `IApp`; it never blocks.
