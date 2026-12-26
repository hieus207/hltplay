@echo off
rem build.cmd : compiles all of src\ into build\DeCheLAN.exe (x86, window program, icon, manifest, resources embedded).
rem Works from any current folder. Exit code 0 = built, anything else = failed (the old exe is removed first, so no stale exe stays).
rem
rem   build.cmd                  the normal build
rem   build.cmd skip game ui     development only: leave these folders of src\ out; classes that are missing then
rem                              (also when a part is simply not written yet) come from tests\core\standin\
rem
rem Not part of the exe: folders named test or tests inside src\.
setlocal EnableExtensions EnableDelayedExpansion
cd /d "%~dp0"
if errorlevel 1 ( echo [build] FAILED: cannot enter %~dp0 & exit /b 1 )

set "FW=%WINDIR%\Microsoft.NET\Framework\v4.0.30319"
set "CSC=%FW%\csc.exe"
if not exist "%CSC%" ( echo [build] FAILED: %CSC% not found. .NET Framework 4 is needed. & exit /b 1 )
if not exist src\Contracts.cs ( echo [build] FAILED: src\Contracts.cs not found in %CD% & exit /b 1 )
if not exist build mkdir build
set "OUT=build\DeCheLAN.exe"
rem DCL_RELEASE = 1 leaves out what only tests use (--headless, --shots, --desktop, the made-up data of the pictures)
rem DCL_OUT = another file name, for a test build while the normal exe is open
if defined DCL_OUT set "OUT=%DCL_OUT%"
set "RSP=build\DeCheLAN.rsp"
set "LIST=build\DeCheLAN.files"

set "SKIP="
if /i not "%~1"=="skip" goto args_done
:args_next
shift
if "%~1"=="" goto args_done
set "SKIP=!SKIP! %~1"
goto args_next
:args_done

if exist "%OUT%" del "%OUT%"
if exist "%OUT%" ( echo [build] FAILED: %OUT% is in use. Close the program first. & exit /b 1 )
if exist "%LIST%" del "%LIST%"

rem ---- sources: every .cs below src\, without test folders and skipped parts
for /r src %%F in (*.cs) do (
  set "P=%%F"
  set "REL=!P:%CD%\=!"
  set "USE=1"
  if not "!REL:\test\=!"=="!REL!" set "USE=0"
  if not "!REL:\tests\=!"=="!REL!" set "USE=0"
  for %%S in (!SKIP!) do if not "!REL:src\%%S\=!"=="!REL!" set "USE=0"
  if "!USE!"=="1" >>"%LIST%" echo !REL!
)

rem ---- classes that every build needs; a missing one is replaced by its stand-in
set "STAND="
call :need RoomService "class RoomService"
call :need NetAdapters "class NetAdapters"
call :need GameDriver "class GameDriver"
call :need SetupService "class SetupService"
call :need SetupLog "class SetupLog"
call :need SaveStore "class SaveStore"
call :need SettingsStore "class SettingsStore"
call :need UiHost "class UiHost"
call :need VirtualLan "class VirtualLan"
call :need VlanInstallerSteps "static int Install("
if defined STAND (
  >>"%LIST%" echo tests\core\Fakes.cs
  echo.
  echo [build] ************************************************************
  echo [build] WARNING: NOT A REAL CLIENT. Stand-ins are used for:!STAND!
  echo [build] ************************************************************
  echo.
)

rem ---- compiler options
>"%RSP%" echo /nologo /target:winexe /platform:x86 /optimize+ /debug:pdbonly /codepage:65001 /utf8output /warn:3 /nowarn:1591
>>"%RSP%" echo /out:%OUT%
if defined DCL_RELEASE >>"%RSP%" echo /define:RELEASE
>>"%RSP%" echo /main:DeCheLan.Program
>>"%RSP%" echo /win32manifest:src\core\app.manifest
if exist src\ui\app.ico (
  >>"%RSP%" echo /win32icon:src\ui\app.ico
) else (
  echo [build] WARNING: src\ui\app.ico is missing, the exe gets no icon
)
for %%R in (System.dll System.Core.dll System.Xml.dll System.Xaml.dll System.Drawing.dll System.Windows.Forms.dll System.Web.Extensions.dll System.Management.dll System.ServiceProcess.dll WPF\WindowsBase.dll WPF\PresentationCore.dll WPF\PresentationFramework.dll) do (
  if not exist "%FW%\%%R" ( echo [build] FAILED: %FW%\%%R not found & exit /b 1 )
  >>"%RSP%" echo /r:"%FW%\%%R"
)
set /a NRES=0
for %%D in (src\ui\res src\vlan\res src\lang) do if exist %%D for %%F in (%%D\*) do (
  >>"%RSP%" echo /resource:"%%F",%%~nxF
  set /a NRES+=1
)
set /a NSRC=0
for /f "usebackq delims=" %%F in ("%LIST%") do (
  >>"%RSP%" echo "%%F"
  set /a NSRC+=1
)

echo [build] %NSRC% source files, %NRES% resources -^> %OUT%
"%CSC%" @"%RSP%"
if errorlevel 1 goto failed
if not exist "%OUT%" goto failed
for %%F in ("%OUT%") do echo [build] OK: %%~fF  %%~zF bytes
if defined STAND echo [build] remember: built with stand-ins for:%STAND%
exit /b 0

:failed
echo.
echo [build] ################ FAILED: %OUT% was NOT built. See the compiler messages above. ################
if exist "%OUT%" del "%OUT%"
exit /b 1

:need
findstr /m /c:%2 /f:"%LIST%" >nul 2>&1
if errorlevel 1 (
  if not exist tests\core\standin\%1.cs ( echo [build] WARNING: no stand-in for %1 )
  >>"%LIST%" echo tests\core\standin\%1.cs
  set "STAND=!STAND! %1"
)
exit /b 0
