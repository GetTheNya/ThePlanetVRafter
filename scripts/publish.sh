#!/usr/bin/env bash
set -euo pipefail

CONFIGURATION="${1:-Release}"
EXPLICIT_VERSION="${2:-}"

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT_DIR="$(cd "${SCRIPT_DIR}/.." && pwd)"
cd "${PROJECT_DIR}"

resolve_version() {
    local candidate="${1:-}"

    if [ -z "${candidate}" ] && [ -n "${GITHUB_REF_NAME:-}" ]; then
        if [ "${GITHUB_REF_TYPE:-}" = "tag" ] || [[ "${GITHUB_REF:-}" == refs/tags/* ]]; then
            candidate="${GITHUB_REF_NAME}"
        fi
    fi

    if [ -z "${candidate}" ]; then
        candidate="$(git describe --tags --exact-match 2>/dev/null || true)"
    fi

    if [ -z "${candidate}" ]; then
        candidate="$(git describe --tags --abbrev=0 2>/dev/null || true)"
    fi

    if [ -z "${candidate}" ]; then
        candidate="0.1.0"
    fi

    candidate="${candidate#v}"
    candidate="${candidate#V}"
    echo "${candidate:-0.1.0}"
}

VERSION="$(resolve_version "${EXPLICIT_VERSION}")"
echo "=== Resolved package version: v${VERSION} ==="

build_and_package() {
    local config="$1"
    local zip_suffix=""
    local lower_cfg="$(echo "${config}" | tr '[:upper:]' '[:lower:]')"
    if [ "${lower_cfg}" = "debug" ]; then
        zip_suffix="-Debug"
        config="Debug"
    elif [ "${lower_cfg}" = "release" ]; then
        zip_suffix=""
        config="Release"
    else
        zip_suffix="-${config}"
    fi

    local dist_dir="${PROJECT_DIR}/dist"
    local staging_dir="${dist_dir}/staging_${config}"
    local zip_path="${dist_dir}/ThePlanetVRafter-v${VERSION}${zip_suffix}.zip"

    echo "=== Building The Planet VRafter v${VERSION} (${config}) ==="
    local build_args=(-c "${config}")
    if [[ "${VERSION}" =~ ^[0-9]+\.[0-9]+\.[0-9]+ ]]; then
        build_args+=("-p:Version=${VERSION}")
    fi
    dotnet build "${build_args[@]}"

    rm -rf "${staging_dir}" "${zip_path}"
    mkdir -p "${dist_dir}" "${staging_dir}"

    echo "=== Staging distribution package (${config}) ==="
    # 1. Base PackageData directly into staging root
    cp -r "${PROJECT_DIR}/PackageData/"* "${staging_dir}/"

    # 2. BepInEx plugin folder
    local plugin_staging="${staging_dir}/BepInEx/plugins/ThePlanetVRafter"
    mkdir -p "${plugin_staging}"

    cp "${PROJECT_DIR}/bin/${config}/netstandard2.1/ThePlanetVRafter.dll" "${plugin_staging}/"
    if [ -f "${PROJECT_DIR}/bin/${config}/netstandard2.1/ThePlanetVRafter.pdb" ]; then
        cp "${PROJECT_DIR}/bin/${config}/netstandard2.1/ThePlanetVRafter.pdb" "${plugin_staging}/"
    fi
    cp "${PROJECT_DIR}/Libs/"*.dll "${plugin_staging}/"
    cp -r "${PROJECT_DIR}/Assets/"* "${plugin_staging}/"

    # 3. Native Plugins
    local native_staging="${staging_dir}/Planet Crafter_Data/Plugins"
    mkdir -p "${native_staging}"
    cp "${PROJECT_DIR}/Native/x64/UnityOpenXR.dll" "${native_staging}/"
    cp "${PROJECT_DIR}/Native/x64/openxr_loader.dll" "${native_staging}/"

    echo "=== Creating ZIP archive: ${zip_path} ==="
    (cd "${staging_dir}" && zip -r "${zip_path}" .)

    rm -rf "${staging_dir}"
    echo "=== Successfully created ${zip_path} ==="
}

lower_input="$(echo "${CONFIGURATION}" | tr '[:upper:]' '[:lower:]')"
if [ "${lower_input}" = "both" ] || [ "${lower_input}" = "all" ]; then
    build_and_package "Release"
    build_and_package "Debug"
elif [ "${lower_input}" = "debug" ] || [ "${lower_input}" = "-debug" ]; then
    build_and_package "Debug"
else
    build_and_package "${CONFIGURATION}"
fi
