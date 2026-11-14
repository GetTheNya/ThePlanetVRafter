@echo off
setlocal
cd /d "%~dp0"

echo ========================================================
echo  Uninstalling The Planet VRafter Mod...
echo ========================================================
echo.

:: 1. Remove BepInEx plugin folder
if exist "BepInEx\plugins\ThePlanetVRafter" (
    echo Removing BepInEx\plugins\ThePlanetVRafter...
    rmdir /s /q "BepInEx\plugins\ThePlanetVRafter"
)

:: 2. Remove UnitySubsystems
if exist "Planet Crafter_Data\UnitySubsystems\UnityOpenXR" (
    echo Removing Planet Crafter_Data\UnitySubsystems\UnityOpenXR...
    rmdir /s /q "Planet Crafter_Data\UnitySubsystems\UnityOpenXR"
)
if exist "Planet Crafter_Data\UnitySubsystems" (
    rmdir "Planet Crafter_Data\UnitySubsystems" 2>nul
)

:: 3. Remove native OpenXR plugins
if exist "Planet Crafter_Data\Plugins\UnityOpenXR.dll" (
    echo Removing Planet Crafter_Data\Plugins\UnityOpenXR.dll...
    del /f /q "Planet Crafter_Data\Plugins\UnityOpenXR.dll"
)
if exist "Planet Crafter_Data\Plugins\openxr_loader.dll" (
    echo Removing Planet Crafter_Data\Plugins\openxr_loader.dll...
    del /f /q "Planet Crafter_Data\Plugins\openxr_loader.dll"
)

:: 4. Clean up boot.config VR parameters
if exist "Planet Crafter_Data\boot.config" (
    echo Reverting Planet Crafter_Data\boot.config to flat mode...
    powershell -NoProfile -Command "$cfg = 'Planet Crafter_Data\boot.config'; if (Test-Path $cfg) { (Get-Content $cfg) | Where-Object { $_ -notmatch 'vr-enabled|xrsdk' } | Set-Content $cfg }"
)

:: 5. Remove VR launcher
if exist "Run_PlanetCrafter_VR.bat" (
    del /f /q "Run_PlanetCrafter_VR.bat"
)

echo.
echo ========================================================
echo  The Planet VRafter has been completely uninstalled!
echo  The game is now back to standard flat mode.
echo ========================================================
echo.
pause

:: Self-delete uninstaller script
(goto) 2>nul & del "%~f0"
