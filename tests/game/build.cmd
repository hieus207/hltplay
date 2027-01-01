@echo off
rem builds build\game\HLTPlay.Game.dll (the game part alone) and build\game\GameTest.exe
cd /d "%~dp0..\.."
set CSC=C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe
%CSC% /nologo /codepage:65001 /platform:x86 /target:library /out:build\game\HLTPlay.Game.dll src\Lang.cs src\Contracts.cs src\ContractsVlan.cs src\ContractsHelp.cs src\ContractsUpdate.cs src\ContractsStats.cs src\ContractsLinks.cs src\core\SaveFolder.cs src\core\CoreUtil.cs src\game\*.cs || exit /b 1
%CSC% /nologo /codepage:65001 /platform:x86 /target:exe /out:build\game\GameTest.exe /r:build\game\HLTPlay.Game.dll tests\game\GameTest.cs || exit /b 1
echo built
