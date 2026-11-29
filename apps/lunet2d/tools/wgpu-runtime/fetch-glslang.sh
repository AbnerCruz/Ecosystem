#!/usr/bin/env bash
set -euo pipefail
version=16.0.0
archive="$1/glslang-$version.tar.gz"
curl -fsSL --retry 2 --max-time 120 \
    "https://codeload.github.com/KhronosGroup/glslang/tar.gz/refs/tags/$version" -o "$archive"
printf '%s  %s\n' 172385478520335147d3b03a1587424af0935398184095f24beab128a254ecc7 "$archive" | sha256sum --check
tar -xzf "$archive" -C "$1"
