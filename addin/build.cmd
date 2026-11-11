@echo off
rem Builds bin\SolidSync.Addin.dll with the C# compiler that ships with Windows (.NET Framework 4.8). No Visual Studio needed.
setlocal
set SW=%SOLIDWORKS_DIR%
if "%SW%"=="" set SW=C:\Program Files\SOLIDWORKS Corp\SOLIDWORKS
set API=%SW%\api\redist
if not exist "%API%\SolidWorks.Interop.sldworks.dll" (
  echo Can't find the SOLIDWORKS API at "%API%". Set SOLIDWORKS_DIR to your SOLIDWORKS install folder.
  exit /b 1
)
cd /d "%~dp0"
if not exist bin mkdir bin
rem SOLIDWORKS (even its hidden background copy) locks the loaded DLL; a locked DLL can't be overwritten but can be renamed.
if not exist bin\old mkdir bin\old
del /q bin\old\*.dll 2>nul
if exist bin\SolidSync.Addin.dll move /y bin\SolidSync.Addin.dll bin\old\SolidSync.Addin.%RANDOM%%RANDOM%.dll >nul
copy /y "%API%\SolidWorks.Interop.sldworks.dll" bin\ >nul
copy /y "%API%\SolidWorks.Interop.swconst.dll" bin\ >nul
copy /y "%API%\SolidWorks.Interop.swpublished.dll" bin\ >nul
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:library /platform:x64 /optimize+ ^
  /out:bin\SolidSync.Addin.dll ^
  /r:bin\SolidWorks.Interop.sldworks.dll /r:bin\SolidWorks.Interop.swconst.dll /r:bin\SolidWorks.Interop.swpublished.dll ^
  /r:System.Web.Extensions.dll /r:System.Security.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll ^
  src\*.cs
