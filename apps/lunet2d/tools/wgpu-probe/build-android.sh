#!/usr/bin/env bash
# Builds the pinned test binary for the x86-64 Android emulator.
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
destination="$1/x86_64"
mkdir -p "$destination"
archive=wgpu-android-x86_64-release.zip
version=v29.0.1.1
digest=ef16fc0644bf0e308a39ac4516742da8e22d8c201d3a542cc5baf533d272c491
ndk="${ANDROID_NDK_LATEST_HOME:-${ANDROID_NDK_HOME:-${ANDROID_NDK_ROOT:-}}}"
if [[ -z "$ndk" && -n "${ANDROID_HOME:-}" ]]; then
    ndk="$(find "$ANDROID_HOME/ndk" -mindepth 1 -maxdepth 1 -type d | sort -V | tail -1)"
fi
compiler="$ndk/toolchains/llvm/prebuilt/linux-x86_64/bin/x86_64-linux-android29-clang"
test -x "$compiler" || { echo "NDK Android para Linux ausente." >&2; exit 1; }

stage="$(mktemp -d)"
trap 'rm -rf "$stage"' EXIT
curl --fail --silent --show-error --location --retry 2 --max-time 120 \
    "https://github.com/gfx-rs/wgpu-native/releases/download/$version/$archive" -o "$stage/$archive"
printf '%s  %s\n' "$digest" "$stage/$archive" | sha256sum --check
unzip -q "$stage/$archive" 'include/*' 'lib/libwgpu_native.so' -d "$stage"
"$compiler" -std=c11 -O2 -Wall -Wextra -Werror -shared -fPIC \
    -Wl,-z,max-page-size=16384 -I"$stage/include" "$here/probe.c" \
    -L"$stage/lib" -lwgpu_native -llog -o "$stage/liblunet_wgpu_probe.so"
install -m 0755 "$stage/lib/libwgpu_native.so" "$stage/liblunet_wgpu_probe.so" "$destination/"
