#!/usr/bin/env bash
set -euo pipefail
here="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
out="$(mktemp -d)"
trap 'rm -rf -- "$out"' EXIT
export DOTNET_GENERATE_ASPNET_CERTIFICATE=false DOTNET_NOLOGO=1 DOTNET_CLI_HOME="$out/dotnet-home" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
export XDG_DATA_HOME="$out/xdg-data" XDG_CONFIG_HOME="$out/xdg-config" XDG_CACHE_HOME="$out/xdg-cache" XDG_RUNTIME_DIR="$out/xdg-runtime" MSBUILDDISABLENODEREUSE=1
mkdir -p "$XDG_RUNTIME_DIR"
chmod 700 "$XDG_RUNTIME_DIR"
dotnet="${DOTNET:-dotnet}"
"$dotnet" --version
node --version
"$dotnet" build "$here/Transport.csproj" --artifacts-path "$out/artifacts" --disable-build-servers -p:UseSharedCompilation=false --nologo -v:q
node "$here/check.mjs" "$dotnet" "$out/artifacts/bin/Transport/debug/Transport.dll" "$out/events.ndjson"
