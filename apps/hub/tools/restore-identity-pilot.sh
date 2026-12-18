#!/usr/bin/env bash
# Restore only. No build, signing or configuration of a pilot installation.
set -euo pipefail
hub=$(cd "$(dirname "$0")/.." && pwd)
work=${1:?usage: restore-identity-pilot.sh ABSOLUTE_WORK_WITH_FEED [--portable]}
[[ $work == /* && -d $work/feed && $work != *';'* && $# -le 2 ]] || exit 2
case "${2-}" in
    '') base="$hub/src/Hub.Android"; pilot="$base" ;;
    --portable) base="$hub/src/Hub.Core"; pilot="$hub/tests/Hub.IdentityPilot.Tests" ;;
    *) exit 2 ;;
esac

# A fresh root per invocation. Never reuse a populated global packages folder.
umask 077
mkdir "$work/restore"
export NUGET_PACKAGES="$work/restore/packages"
export NUGET_HTTP_CACHE_PATH="$work/restore/http"
common=(--no-http-cache -p:Configuration=Release)
# The ordinary project has no reference to the private package.
dotnet restore "$base" "${common[@]}" --artifacts-path "$work/restore/base" -p:HubIdentityPilot=false
# Restrict the entire graph, including Hub.Core, to the local source and the cache above.
dotnet restore "$pilot" "${common[@]}" --artifacts-path "$work/restore/pilot" \
    -p:HubIdentityPilot=true -p:EcoIdentityFeed="$work/feed" --source "$work/feed"
