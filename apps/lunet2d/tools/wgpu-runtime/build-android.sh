#!/usr/bin/env bash
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
case "$2" in
  arm64-v8a)
    arch=aarch64
    digest=721741f1b05a20c1738166bedf7a5efb2ba4b382da689526d3fc33de22bdd573
    ;;
  x86_64)
    arch=x86_64
    digest=ef16fc0644bf0e308a39ac4516742da8e22d8c201d3a542cc5baf533d272c491
    ;;
  *) echo "ABI Android sem pacote wgpu: $2" >&2; exit 1 ;;
esac
archive="wgpu-android-$arch-release.zip"
version=v29.0.1.1
ndk="${ANDROID_NDK_LATEST_HOME:-${ANDROID_NDK_HOME:-${ANDROID_NDK_ROOT:-}}}"
if [[ -z "$ndk" && -n "${ANDROID_HOME:-}" ]]; then
    ndk="$(find "$ANDROID_HOME/ndk" -mindepth 1 -maxdepth 1 -type d | sort -V | tail -1)"
fi
compiler="$ndk/toolchains/llvm/prebuilt/linux-x86_64/bin/$arch-linux-android29-clang"
test -x "$compiler" || { echo "NDK Android para Linux ausente." >&2; exit 1; }
stage="$(mktemp -d)"
trap 'rm -rf "$stage"' EXIT
curl --fail --silent --show-error --location --retry 2 --max-time 120 \
    "https://github.com/gfx-rs/wgpu-native/releases/download/$version/$archive" -o "$stage/$archive"
printf '%s  %s\n' "$digest" "$stage/$archive" | sha256sum --check
unzip -q "$stage/$archive" 'include/*' 'lib/libwgpu_native.so' -d "$stage"
bash "$here/fetch-glslang.sh" "$stage"
cmake -S "$here" -B "$stage/build" -DCMAKE_BUILD_TYPE=Release \
    -DCMAKE_TOOLCHAIN_FILE="$ndk/build/cmake/android.toolchain.cmake" \
    -DANDROID_ABI="$2" -DANDROID_PLATFORM=android-29 -DANDROID_STL=c++_static \
    -DLUNET_WGPU_SDK="$stage" -DLUNET_GLSLANG_SOURCE="$stage/glslang-16.0.0"
cmake --build "$stage/build" --parallel 2 --target lunet_wgpu_runtime
dynamic="$("$(dirname "$compiler")/llvm-readelf" -d "$stage/build/liblunet_wgpu_runtime.so")"
grep -Fq 'Shared library: [libwgpu_native.so]' <<<"$dynamic"
if grep -E 'NEEDED|RPATH|RUNPATH' <<<"$dynamic" | grep -Fq "$stage"; then
    echo "A ponte Vulkan gravou um caminho temporário nas dependências ELF." >&2
    exit 1
fi
mkdir -p "$1/$2"
install -m 0755 "$stage/lib/libwgpu_native.so" "$stage/build/liblunet_wgpu_runtime.so" "$1/$2/"
