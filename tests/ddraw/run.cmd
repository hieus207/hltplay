@echo off
rem run.cmd [path of the released zip | net]
setlocal
cd /d "%~dp0..\.."
if not exist build\ddraw mkdir build\ddraw
"%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe" /nologo /codepage:65001 /platform:x86 /out:build\ddraw\ddrawtest.exe src\ContractsHelp.cs src\game\OwnDdraw.cs tests\ddraw\DdrawTest.cs
if errorlevel 1 exit /b 99
build\ddraw\ddrawtest.exe %1
