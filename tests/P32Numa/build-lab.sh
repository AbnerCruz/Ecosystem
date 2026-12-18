#!/usr/bin/env bash
# From the repo root. Materialize the existing P11 library outside the product until it lands on main.
set -euo pipefail
out=${1:?Pass an absolute disposable build directory}
shift
[[ "$out" == /* ]]
revision=e2e3d862fd1374fc969db2da13ce07683d57b9ed
lib=platform/eco-sync/src/Ecosystem.Identity.Client
source_dir=$(mktemp -d)
git archive "$revision" "$lib" | tar -x -C "$source_dir"
dotnet build tests/P32Numa -c Release --artifacts-path "$out" \
  -p:EcoIdentityClientProject="$source_dir/$lib/Ecosystem.Identity.Client.csproj" "$@"
