@echo off
rem Builds the add-in and zips what a teammate needs into dist\SolidSync-addin.zip.
cd /d "%~dp0"
call "%~dp0build.cmd" || exit /b 1
if exist dist\pkg rmdir /s /q dist\pkg
mkdir dist\pkg
copy /y bin\SolidSync.Addin.dll dist\pkg\ >nul
copy /y bin\SolidWorks.Interop.*.dll dist\pkg\ >nul
copy /y install.cmd dist\pkg\ >nul
copy /y install-user.cmd dist\pkg\ >nul
powershell -NoProfile -Command "Compress-Archive -Force -Path dist\pkg\* -DestinationPath dist\SolidSync-addin.zip"
rmdir /s /q dist\pkg
echo Created dist\SolidSync-addin.zip
