param(
    [string]$Configuration = "Release",
    [string]$Version = "",
    [switch]$Debug,
    [switch]$Both
)

$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$projectDir = Resolve-Path (Join-Path $scriptDir "..")
Set-Location $projectDir

function Resolve-Version {
    param([string]$ExplicitVersion)

    $candidate = $ExplicitVersion

    if ([string]::IsNullOrWhiteSpace($candidate)) {
        if ($env:GITHUB_REF_NAME -and ($env:GITHUB_REF_TYPE -eq "tag" -or $env:GITHUB_REF -like "refs/tags/*")) {
            $candidate = $env:GITHUB_REF_NAME
        }
    }

    if ([string]::IsNullOrWhiteSpace($candidate)) {
        try {
            $tag = (git describe --tags --exact-match 2>$null | Select-Object -First 1)
            if ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($tag)) {
                $candidate = $tag.Trim()
            }
        } catch {}
    }

    if ([string]::IsNullOrWhiteSpace($candidate)) {
        try {
            $tag = (git describe --tags --abbrev=0 2>$null | Select-Object -First 1)
            if ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($tag)) {
                $candidate = $tag.Trim()
            }
        } catch {}
    }

    if ([string]::IsNullOrWhiteSpace($candidate)) {
        $candidate = "0.1.0"
    }

    $candidate = $candidate.Trim() -replace '^[vV]', ''
    if ([string]::IsNullOrWhiteSpace($candidate)) {
        $candidate = "0.1.0"
    }

    return $candidate
}

$Version = Resolve-Version -ExplicitVersion $Version
Write-Host "=== Resolved package version: v$Version ===" -ForegroundColor Cyan

$distDir = Join-Path $projectDir "dist"
if (-not (Test-Path $distDir)) {
    New-Item -ItemType Directory -Force -Path $distDir | Out-Null
}

function Build-And-Package {
    param(
        [string]$Config
    )

    # Normalize casing
    if ($Config -eq "Debug") { $Config = "Debug" }
    elseif ($Config -eq "Release") { $Config = "Release" }

    $isDbg = $Config -eq "Debug"
    $zipSuffix = if ($isDbg) { "-Debug" } elseif ($Config -ne "Release") { "-$Config" } else { "" }
    $zipName = "ThePlanetVRafter-v$Version$zipSuffix.zip"
    $zipPath = Join-Path $distDir $zipName

    Write-Host "`n=== Building The Planet VRafter v$Version ($Config) ===" -ForegroundColor Cyan

    $builtDll = "$projectDir\bin\$Config\netstandard2.1\ThePlanetVRafter.dll"
    if (Test-Path $builtDll) {
        Remove-Item $builtDll -Force
    }

    $buildArgs = @("build", "-c", $Config)
    if ($Version -match '^\d+\.\d+\.\d+') {
        $buildArgs += "-p:Version=$Version"
    }
    & dotnet @buildArgs

    if ($LASTEXITCODE -ne 0) {
        Write-Host "=== Build failed for $Config (exit code $LASTEXITCODE). Aborting ZIP creation. ===" -ForegroundColor Red
        exit $LASTEXITCODE
    }

    $stagingDir = Join-Path $distDir "staging_$Config"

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

    Write-Host "=== Staging distribution package ($Config) ===" -ForegroundColor Cyan

    # 1. Base PackageData (scripts, boot.config, UnitySubsystems) directly into root
    Copy-Item "$projectDir\PackageData\*" -Destination $stagingDir -Recurse -Force

    # 2. BepInEx plugin folder
    $pluginStaging = Join-Path $stagingDir "BepInEx\plugins\ThePlanetVRafter"
    New-Item -ItemType Directory -Force -Path $pluginStaging | Out-Null

    Copy-Item "$projectDir\bin\$Config\netstandard2.1\ThePlanetVRafter.dll" -Destination "$pluginStaging\ThePlanetVRafter.dll" -Force

    $pdbPath = "$projectDir\bin\$Config\netstandard2.1\ThePlanetVRafter.pdb"
    if (Test-Path $pdbPath) {
        Copy-Item $pdbPath -Destination "$pluginStaging\ThePlanetVRafter.pdb" -Force
    }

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
}

if ($Both -or $Configuration -match '^(both|all)$') {
    Build-And-Package -Config "Release"
    Build-And-Package -Config "Debug"
} elseif ($Debug -or $Configuration -eq "Debug") {
    Build-And-Package -Config "Debug"
} else {
    Build-And-Package -Config $Configuration
}
