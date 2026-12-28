# Real games on a rented Linux machine (Runpod, no screen)
Up to 8 real HD games + 8 headless clients in one container, nobody's PC is needed. Worked on 28/12/2026: 8 people in the lobby, rows and colours right, match started, sync equal at 0:30.

1. `rent.py new` (own script, not in the repository; needs `key`, `key.pub` next to it: `ssh-keygen -t ed25519 -f key`), CPU pod cpu3c with 8 vCPU, $0.24/h, stops by itself after 2 h. `rent.py get` = address, `rent.py del` = delete it, always at the end.
2. Upload: `games.tgz` (AoE-SaveTest + AoE-SaveTest-R2R without _test, savegame, patch), `aoe.exe` (of AoE-SaveTest\_test), the test build as `DeCheLAN-test.exe`, `peek.exe` (csc /platform:x86 peek.cs), the files of this folder.
3. On the pod: `dpkg --add-architecture i386`, apt: curl python3 xvfb xauth x11-utils imagemagick winbind procps gpg winetricks; WineHQ key (compare the fingerprint) to /root/winehq.key, `w11.sh` (Wine 11), `setup.sh`, `prefix.sh`; `127.0.0.1 hieulaptop.host` into /etc/hosts.
4. `KIND=hd bash go.sh match.py 8 0`, result in /root/o.txt (`RESULT rows / looks / sync`), about 2 minutes. `room.py N` = only into the lobby.

- wndmode.dll does not work under Wine ("Could not initialize graphics system"): the HD game gets cnc-ddraw. Only one R2R game per machine: KIND=hd.
- Wine's own dplayx (9 and 11) cannot open a session. /proc/PID/mem is forbidden there, `peek.exe` reads through Wine. `aoe.exe shot` gives a white picture, use `import -window root`.
- Clicks: every window needs one click on an empty place first. The connection to US pods drops now and then: start in the background, short calls.
- Not tested by this: DirectDraw of real cards, firewall, ZeroTier, Windows versions. All games of one machine open one after the other (about 4 s each).
