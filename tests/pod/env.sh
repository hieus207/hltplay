export DISPLAY=:7 WINEARCH=win32 WINEPREFIX=/root/pfx11 WINEDEBUG=${WINEDEBUG:--all} LANG=C.UTF-8
pgrep Xvfb >/dev/null || (Xvfb :7 -screen 0 1920x1080x24 >/root/xvfb.log 2>&1 &)
