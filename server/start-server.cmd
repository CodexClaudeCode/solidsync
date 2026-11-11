@echo off
rem Starts the SolidSync server on this PC (port 8090). The first run creates a random team key in teamkey.txt.
rem Share that key with teammates privately; never post it on the website.
cd /d "%~dp0"
if not exist node_modules call npm.cmd install --no-fund --no-audit
if not exist teamkey.txt node -e "require('fs').writeFileSync('teamkey.txt', require('crypto').randomBytes(18).toString('base64url'))"
set /p SOLIDSYNC_TEAM_KEY=<teamkey.txt
if "%PORT%"=="" set PORT=8090
echo Team key (share privately): %SOLIDSYNC_TEAM_KEY%
node src\index.js
