# HLTPlay

A small Windows client for playing **Age of Empires 1: The Rise of Rome** with friends over a virtual LAN. When somebody loses the connection or the game crashes, the whole room can **continue the same match**.

The interface is available in English and Vietnamese.

![The waiting room](docs/client.png)

**Download:** https://hieulaptop.host/aoe/ or the [releases](https://github.com/hieus207/hltplay/releases) page. It is one exe, there is nothing to install.

## Features
- Create a room, invite friends, press Start: the game opens on every PC and everybody lands in the same in-game lobby.
- Team and colour follow the seat: team 1 has colours 1 to 4, team 2 has colours 5 to 8. All players join at the same time, each in the row of their colour.
- The match is saved every 30 seconds, and at once when a player drops. The room loads that moment again and plays on.
- The HD and R2R versions can play together when they use the same unit data.
- Network map with the ping between all players. A weak connection can go through another player in the room, if that player agrees.
- Statistics after each match and a match history.
- Closing the window keeps HLTPlay in the system tray, so invitations still arrive. This can be changed in the settings.
- The virtual LAN uses ZeroTier and is joined with a short group code. A real LAN or another virtual LAN works too.

## Requirements
- Windows 10 or 11.
- Your own copy of Age of Empires: The Rise of Rome (HD 0.5 or R2R). **This repository contains no game files.** The Definitive Edition is not supported.

## What it does on your PC
- **It does not change game files.** Saving and loading are added in the memory of the game that HLTPlay itself started, and are gone when the game closes.
- It asks for administrator rights only when you install the group network or fix a missing item in the settings (DirectPlay, firewall). PCs that got the group network from version 0.2.8 or older are asked once more.
- ZeroTier is downloaded from its own site, and installed only when it matches the SHA-256 in the source code. With it comes a small Windows service, `DeCheLanPath`. It runs with system rights and only when needed: it gives the group's network card its address and passes traffic on for two players with a bad direct connection. Leaving the group network with "Remove group network" removes the service too.
- It asks `hieulaptop.host/aoe/version.json` for new versions. An update is accepted only with a valid signature.
- The first start asks `www.cloudflare.com/cdn-cgi/trace` which country your connection is in, to choose between English and Vietnamese.
- Match results stay on your PC. 4v4 results are sent to your group's web page only if you paste its link yourself.
- Everybody with your group code is in one LAN with your PC. Share it only with people you know.

### When the game does not open
On some PCs the DirectDraw of Windows cannot start the game ("Could not initialize graphics system"). When that happens twice in a row, HLTPlay asks before it does anything:
- If XArena is on the PC, it offers to use that game folder, which already contains [cnc-ddraw](https://github.com/FunkyFr3sh/cnc-ddraw).
- If not, it offers to download cnc-ddraw 7.1.0.0 (MIT licence) from its author's GitHub release. Only the exact file with the SHA-256 in the source code is used. It is kept in `%LOCALAPPDATA%\DeCheLAN\ddraw`, is used only by games that HLTPlay starts, and can be removed in the settings. cnc-ddraw is not part of HLTPlay.

### Windows warnings
The exe has no code signing certificate, so SmartScreen may warn you on the first start. Each release lists its SHA-256, which you can compare:

```
certutil -hashfile HLTPlay-0.3.12.exe SHA256
```

If the value is different, do not run the file.

## Build it yourself
Nothing has to be installed: the C# compiler that comes with Windows (.NET Framework 4) is enough.

```
build.cmd
```

This makes `build\DeCheLAN.exe` (the old name of the program). To test the core without the game:

```
tests\core\run.cmd
```

## Source code
| Folder | Contents |
|---|---|
| `src/core` | Rooms, starting and continuing matches, updates |
| `src/game` | Starting and controlling the game, saving, loading |
| `src/net` | Connections between the PCs in a room |
| `src/vlan` | Virtual LAN (ZeroTier) |
| `src/setup` | Checks of the PC, game folder, saved matches |
| `src/ui` | WPF interface |

`docs/FLOWS.md` describes how a match is started and continued. `docs/FACTS.md` lists what has been measured about the game. The code is C# 5, so that the compiler in Windows can build it.

The languages are in `src/lang/` (`vi.json`, `en.json`), one sentence per line: on the left the sentence in the program, on the right the text that is shown. To add a language, add a file such as `de.json`. `py tests/lang/check.py` lists missing sentences.

## Licence
[MIT](LICENSE).

This is a fan project and is not affiliated with Microsoft. Age of Empires is a trademark of Microsoft Corporation.
