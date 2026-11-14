@echo off
setlocal
cd /d "%~dp0"

echo ==========================================
echo  Launching The Planet Crafter in VR Mode
echo ==========================================
echo.

if exist "Planet Crafter.exe" (
    start "" "Planet Crafter.exe" -vr %*
) else if exist "The Planet Crafter.exe" (
    start "" "The Planet Crafter.exe" -vr %*
) else (
    echo Error: Could not find Planet Crafter executable in this folder.
    echo Please make sure this file is placed in your main game directory.
    pause
    exit /b 1
)
