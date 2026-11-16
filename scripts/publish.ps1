param(
    [string]$Configuration = "Release",
    [string]$Version = "0.1.0"
)

$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$projectDir = Resolve-Path (Join-Path $scriptDir "..")
Set-Location $projectDir

Write-Host "=== Building The Planet VRafter ($Configuration) ===" -ForegroundColor Cyan

$builtDll = "$projectDir\bin\$Configuration\netstandard2.1\ThePlanetVRafter.dll"
if (Test-Path $builtDll) {
    Remove-Item $builtDll -Force
}

dotnet build -c $Configuration -p:NoAutoDeploy=true

if ($LASTEXITCODE -ne 0) {
    Write-Host "=== Build failed (exit code $LASTEXITCODE). Aborting ZIP creation. ===" -ForegroundColor Red
    exit $LASTEXITCODE
}

$distDir = Join-Path $projectDir "dist"
$stagingDir = Join-Path $distDir "staging"
$zipPath = Join-Path $distDir "ThePlanetVRafter-v$Version.zip"

if (Test-Path $stagingDir) {
    Remove-Item $stagingDir -Recurse -Force
}
if (Test-Path $zipPath) {
    try {
        Remove-Item $zipPath -Force -ErrorAction Stop
    } catch {
        Write-Host "=== ERROR: '$zipPath' is locked by another program! ===" -ForegroundColor Red
        Write-Host "Please close File Explorer, 7-Zip, or any archive viewer that currently has the ZIP file open, then re-run publish." -ForegroundColor Yellow
        exit 1
    }
}

New-Item -ItemType Directory -Force -Path $stagingDir | Out-Null

Write-Host "=== Staging distribution package ===" -ForegroundColor Cyan

# 1. Base PackageData (scripts, boot.config, UnitySubsystems) directly into root
Copy-Item "$projectDir\PackageData\*" -Destination $stagingDir -Recurse -Force

# 2. BepInEx plugin folder
$pluginStaging = Join-Path $stagingDir "BepInEx\plugins\ThePlanetVRafter"
New-Item -ItemType Directory -Force -Path $pluginStaging | Out-Null

Copy-Item "$projectDir\bin\$Configuration\netstandard2.1\ThePlanetVRafter.dll" -Destination "$pluginStaging\ThePlanetVRafter.dll" -Force
Copy-Item "$projectDir\Libs\*.dll" -Destination "$pluginStaging\" -Force
Copy-Item "$projectDir\Assets\*" -Destination "$pluginStaging" -Recurse -Force

# 3. Native Plugins into Planet Crafter_Data\Plugins
$nativePluginsStaging = Join-Path $stagingDir "Planet Crafter_Data\Plugins"
New-Item -ItemType Directory -Force -Path $nativePluginsStaging | Out-Null
Copy-Item "$projectDir\Native\x64\UnityOpenXR.dll" -Destination "$nativePluginsStaging\UnityOpenXR.dll" -Force
Copy-Item "$projectDir\Native\x64\openxr_loader.dll" -Destination "$nativePluginsStaging\openxr_loader.dll" -Force

Write-Host "=== Creating ZIP archive: $zipPath ===" -ForegroundColor Cyan
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($stagingDir, $zipPath)

Remove-Item $stagingDir -Recurse -Force

Write-Host "=== Successfully created $zipPath ===" -ForegroundColor Green
Get-Item $zipPath | Select-Object Name, Length, LastWriteTime
