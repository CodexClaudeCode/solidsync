@echo off
rem SolidSync add-in installer. Unzip this folder somewhere permanent (e.g. C:\SolidSync) first:
rem SOLIDWORKS loads the add-in from wherever this file is. Right-click > Run as administrator.
rem To uninstall: run "install.cmd /u" as administrator.
cd /d "%~dp0"
net session >nul 2>&1
if errorlevel 1 (
  echo Please right-click install.cmd and choose "Run as administrator".
  pause
  exit /b 1
)
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\RegAsm.exe" /codebase %1 "%~dp0SolidSync.Addin.dll"
if errorlevel 1 (echo Install failed.) else (echo Done. Start SOLIDWORKS and open the SolidSync tab on the right.)
pause
