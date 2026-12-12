@echo off
setlocal
cd /d "%~dp0"
:menu
echo.
echo Momentum Groves Mobile
echo 1. Pair, connect and inspect phone
echo 2. Reconnect over Wi-Fi
echo 3. Inspect installed app
echo 4. Mirror phone
echo 5. Build and deploy in place (automatic build number)
echo 6. Publish signed release (automatic build number)
echo 7. Start update server in a separate window
echo 8. List devices
echo H. Help / User Guide
echo Q. Close
choice /c 12345678HQ /n /m "Choose an action: "
if errorlevel 10 exit /b
if errorlevel 9 (
    start "" notepad.exe "%~dp0MobileUpdateGuide.md"
    goto menu
)
if errorlevel 8 (set "action=devices") else if errorlevel 7 (
    start "Momentum Groves Updates - Ctrl+C to stop" powershell.exe -NoProfile -NoExit -File "%~dp0mobile.ps1" serve
    goto menu
) else if errorlevel 6 (set "action=publish") else if errorlevel 5 (set "action=deploy") else if errorlevel 4 (set "action=mirror") else if errorlevel 3 (set "action=inspect") else if errorlevel 2 (set "action=connect") else (set "action=setup")
powershell.exe -NoProfile -File "%~dp0mobile.ps1" %action%
goto menu
