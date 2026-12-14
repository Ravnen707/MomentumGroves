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
echo 5. Reserve a GitHub build number and deploy in place
echo 8. List devices
echo B. Reserve a GitHub build number and build a signed Release APK
echo H. Help / User Guide
echo Q. Close
choice /c 123458BHQ /n /m "Choose an action: "
if errorlevel 9 exit /b
if errorlevel 8 (
    start "" notepad.exe "%~dp0MobileUpdateGuide.md"
    goto menu
)
if errorlevel 7 (set "action=build") else if errorlevel 6 (set "action=devices") else if errorlevel 5 (set "action=deploy") else if errorlevel 4 (set "action=mirror") else if errorlevel 3 (set "action=inspect") else if errorlevel 2 (set "action=connect") else (set "action=setup")
powershell.exe -NoProfile -File "%~dp0mobile.ps1" %action%
goto menu
