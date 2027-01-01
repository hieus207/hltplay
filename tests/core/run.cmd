@echo off
rem Builds and runs the small core test (fakes for all services, about 2 s). Exit code = number of failed checks.
setlocal
cd /d "%~dp0..\.."
if not exist build\core mkdir build\core
set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
"%CSC%" /nologo /codepage:65001 /platform:x86 /warn:3 /r:System.Web.Extensions.dll /res:src\lang\en.json,en.json /res:src\lang\vi.json,vi.json /out:build\core\coretest.exe src\Lang.cs src\Contracts.cs src\ContractsVlan.cs src\core\AppLog.cs src\core\CoreJson.cs src\core\CoreUtil.cs src\core\SaveFolder.cs src\core\MatchRules.cs src\core\HostBrain.cs src\ContractsLinks.cs src\ContractsHelp.cs src\core\GameHelp.cs src\core\PeerNames.cs src\core\AppController.Help.cs src\core\LinkRules.cs src\core\LinkDiary.cs src\core\AppController.Links.cs src\core\AppController.Ip6.cs src\core\AppController.People.cs src\core\AppController.cs src\core\AppController.Match.cs src\core\AppController.Update.cs src\core\Updater.cs src\ContractsUpdate.cs src\ContractsStats.cs src\core\AppController.Stats.cs src\core\AppController.History.cs src\core\PlayerKey.cs src\core\Headless.cs tests\core\Fakes.cs tests\core\LinksTest.cs tests\core\CarryTest.cs tests\core\Ip6Test.cs tests\core\LangTest.cs tests\core\CancelTest.cs tests\core\CoreTest.cs
if errorlevel 1 ( echo [coretest] FAILED: does not compile & exit /b 99 )
build\core\coretest.exe %*
