# 32-bit Wine prefix: .NET (wine-mono), cnc-ddraw for the HD game, DirectPlay of Microsoft (Wine's own cannot open a session)
. /root/env.sh; sleep 1; cd /root
curl -sSfLO https://dl.winehq.org/wine/wine-mono/10.4.1/wine-mono-10.4.1-x86.msi; echo "071f4b2887e1c97a11d791ff3d65be9429eed6dec4c2708888bfd546ba358e23  wine-mono-10.4.1-x86.msi" | sha256sum -c || exit 1
WINEDLLOVERRIDES="mscoree,mshtml=" timeout 50 wineboot -i; wineserver -w; ln -sfn /games $WINEPREFIX/dosdevices/e:
timeout 60 wine msiexec /i Z:\\root\\wine-mono-10.4.1-x86.msi /qn
wine reg add 'HKCU\Software\Wine\DllOverrides' /v ddraw /d native,builtin /f >/dev/null; cp /games/AoE-SaveTest-R2R/ddraw.* /games/AoE-SaveTest/
timeout 110 winetricks -q directplay
