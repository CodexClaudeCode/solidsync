@echo off
rem Registers the add-in with Windows and SOLIDWORKS. Needs admin (run as administrator). "register.cmd /u" unregisters.
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\RegAsm.exe" /codebase %1 bin\SolidSync.Addin.dll
pause
