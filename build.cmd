@echo off
cd /d "%~dp0"
set "fx=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319"
"%fx%\csc.exe" /nologo /lib:"%fx%\WPF" /r:UIAutomationClient.dll /r:UIAutomationTypes.dll /r:WindowsBase.dll /r:Microsoft.CSharp.dll /target:winexe /out:Daily.exe Daily.cs || exit /b 1
start "" /wait Daily.exe --test
if errorlevel 1 exit /b 1
echo Tests passed.

