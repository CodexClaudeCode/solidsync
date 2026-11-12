@echo off
rem SolidSync installer for computers where you can't "Run as administrator" (e.g. school laptops).
rem Registers the add-in for your Windows account only. Unzip somewhere permanent first (e.g. Documents\SolidSync).
rem Untested on a locked-down PC: if SOLIDWORKS doesn't list SolidSync afterwards, use install.cmd on a PC where you are admin.
rem To uninstall: install-user.cmd /u
cd /d "%~dp0"
set GUID={6F1E2C3A-9B7D-4E51-A0C2-5D8B1F3E7A91}
if /i "%1"=="/u" (
  reg delete "HKCU\Software\Classes\CLSID\%GUID%" /f >nul 2>&1
  reg delete "HKCU\Software\Classes\SolidSync.Addin" /f >nul 2>&1
  reg delete "HKCU\Software\SolidWorks\Addins\%GUID%" /f >nul 2>&1
  reg delete "HKCU\Software\SolidWorks\AddInsStartup\%GUID%" /f >nul 2>&1
  echo SolidSync removed for this Windows account.
  pause
  exit /b 0
)
rem RegAsm can write a .reg file without admin rights; point it at your own part of the registry instead of the machine's.
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\RegAsm.exe" /codebase /regfile:"%TEMP%\solidsync-user.reg" "%~dp0SolidSync.Addin.dll" >nul
if errorlevel 1 (echo Could not read SolidSync.Addin.dll. & pause & exit /b 1)
powershell -NoProfile -Command "(Get-Content -Raw '%TEMP%\solidsync-user.reg') -replace 'HKEY_CLASSES_ROOT\\','HKEY_CURRENT_USER\Software\Classes\' -replace '^REGEDIT4','Windows Registry Editor Version 5.00' | Set-Content -Encoding Unicode '%TEMP%\solidsync-user.reg'"
reg import "%TEMP%\solidsync-user.reg" >nul 2>&1 || (echo Registering failed. & pause & exit /b 1)
del "%TEMP%\solidsync-user.reg"
reg add "HKCU\Software\SolidWorks\Addins\%GUID%" /ve /t REG_DWORD /d 0 /f >nul
reg add "HKCU\Software\SolidWorks\Addins\%GUID%" /v Title /t REG_SZ /d SolidSync /f >nul
reg add "HKCU\Software\SolidWorks\Addins\%GUID%" /v Description /t REG_SZ /d "Cloud sync, edit locks and live reload for small teams" /f >nul
reg add "HKCU\Software\SolidWorks\AddInsStartup\%GUID%" /ve /t REG_DWORD /d 1 /f >nul
echo Done. Start SOLIDWORKS and open the SolidSync tab on the right.
echo If it isn't there: Tools ^> Add-Ins ^> tick SolidSync.
pause
