#!/usr/bin/env bash
# Read back frames rendered through Lunet.GameHost on a real wgpu device.
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
stage="$(mktemp -d)"
trap 'rm -rf "$stage"' EXIT
if [[ -n "${LUNET_WGPU_SDK:-}" ]]; then
    sdk="$LUNET_WGPU_SDK"
else
    sdk="$stage"
    archive=wgpu-linux-x86_64-release.zip
    curl -fsSL --retry 2 --max-time 120 "https://github.com/gfx-rs/wgpu-native/releases/download/v29.0.1.1/$archive" -o "$stage/$archive"
    printf '%s  %s\n' 95a4d90c071005a98d03eab348beaa6b07e16eb00d1dcdb9f8348f75eb97ec5a "$stage/$archive" | sha256sum --check
    unzip -q "$stage/$archive" 'include/*' 'lib/libwgpu_native.so' -d "$stage"
fi
if [[ -n "${LUNET_GLSLANG_SOURCE:-}" ]]; then
    glslang="$LUNET_GLSLANG_SOURCE"
else
    bash "$here/fetch-glslang.sh" "$stage"
    glslang="$stage/glslang-16.0.0"
fi
cmake -S "$here" -B "$stage/build" -DCMAKE_BUILD_TYPE=Release \
    -DLUNET_WGPU_SDK="$sdk" -DLUNET_GLSLANG_SOURCE="$glslang"
cmake --build "$stage/build" --parallel 2 --target lunet_wgpu_runtime
export LD_LIBRARY_PATH="$stage/build:$sdk/lib${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"
export WGPU_BACKEND=vulkan
dotnet run "$here/Verify.cs"
