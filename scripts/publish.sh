#!/usr/bin/env bash
set -euo pipefail

CONFIGURATION="${1:-Release}"
VERSION="${2:-0.1.0}"

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT_DIR="$(cd "${SCRIPT_DIR}/.." && pwd)"
cd "${PROJECT_DIR}"

echo "=== Building The Planet VRafter (${CONFIGURATION}) ==="
dotnet build -c "${CONFIGURATION}" -p:NoAutoDeploy=true

DIST_DIR="${PROJECT_DIR}/dist"
STAGING_DIR="${DIST_DIR}/staging"
ZIP_PATH="${DIST_DIR}/ThePlanetVRafter-v${VERSION}.zip"

rm -rf "${STAGING_DIR}" "${ZIP_PATH}"
mkdir -p "${DIST_DIR}" "${STAGING_DIR}"

echo "=== Staging distribution package ==="
# 1. Base PackageData directly into staging root
cp -r "${PROJECT_DIR}/PackageData/"* "${STAGING_DIR}/"

# 2. BepInEx plugin folder
PLUGIN_STAGING="${STAGING_DIR}/BepInEx/plugins/ThePlanetVRafter"
mkdir -p "${PLUGIN_STAGING}"

cp "${PROJECT_DIR}/bin/${CONFIGURATION}/netstandard2.1/ThePlanetVRafter.dll" "${PLUGIN_STAGING}/"
cp "${PROJECT_DIR}/Libs/Unity.XR.Management.dll" "${PLUGIN_STAGING}/"
cp "${PROJECT_DIR}/Libs/Unity.XR.OpenXR.dll" "${PLUGIN_STAGING}/"

# 3. Native Plugins
NATIVE_STAGING="${STAGING_DIR}/Planet Crafter_Data/Plugins"
mkdir -p "${NATIVE_STAGING}"
cp "${PROJECT_DIR}/Native/x64/UnityOpenXR.dll" "${NATIVE_STAGING}/"
cp "${PROJECT_DIR}/Native/x64/openxr_loader.dll" "${NATIVE_STAGING}/"

echo "=== Creating ZIP archive: ${ZIP_PATH} ==="
(cd "${STAGING_DIR}" && zip -r "${ZIP_PATH}" .)

rm -rf "${STAGING_DIR}"
echo "=== Successfully created ${ZIP_PATH} ==="
