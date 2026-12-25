#!/bin/bash
# Compiles the interface with its test program into build\ui\uitest.exe, writes app.ico and draws all scenes into shots\.
# Usage (Git Bash, from anywhere):  bash src/ui/test/build.sh [shots]
cd "$(dirname "$0")/../../.." || exit 1
FW='C:\Windows\Microsoft.NET\Framework\v4.0.30319'
RES=""
for f in src/ui/res/*; do n=$(basename "$f"); RES="$RES -resource:src\\ui\\res\\$n,$n"; done
SRC=""
for f in src/ui/*.cs src/ui/test/*.cs; do SRC="$SRC $(echo "$f" | tr '/' '\\')"; done
mkdir -p build/ui
MSYS_NO_PATHCONV=1 "$FW\\csc.exe" -nologo -target:exe -platform:x86 -warn:4 -out:build\\ui\\uitest.exe \
  "-r:$FW\\WPF\\PresentationCore.dll" "-r:$FW\\WPF\\PresentationFramework.dll" "-r:$FW\\WPF\\WindowsBase.dll" \
  "-r:$FW\\System.Xaml.dll" "-r:$FW\\System.Drawing.dll" \
  $RES 'src\Contracts.cs' 'src\ContractsVlan.cs' $SRC || exit 1
if [ ! -f src/ui/app.ico ]; then build/ui/uitest.exe icon 'src\ui\app.ico' || exit 1; mv src/ui/app.png build/ui/app-256.png; fi
if [ "$1" = "shots" ]; then build/ui/uitest.exe shots shots || exit 1; fi
