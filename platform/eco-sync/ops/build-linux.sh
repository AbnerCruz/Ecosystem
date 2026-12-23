#!/usr/bin/env bash
# Build the review-only Linux service archive from a locally available SDK and feed.
# No remote destination, service manager, credentials or data directories are used.
set -euo pipefail
umask 077
[[ $# == 2 && "$1" == /* && -d "$1" && "$2" == /* && ! -e "$2" && ! -L "$2" ]] || {
  echo "usage: build-linux.sh <absolute-offline-nuget-source> <new-absolute-output-dir>" >&2
  exit 64
}
[[ "$1" != *";"* && "$1" != *","* && "$1" != *"%"* ]] || exit 64
here=$(cd -- "$(dirname -- "$0")" && pwd)
project="$here/../src/Ecosystem.Sync.Server/Ecosystem.Sync.Server.csproj"
cd "$here"
[[ -z "$(git status --porcelain=v1 -- . ../src/Ecosystem.Sync.Server)" ]] || {
  echo 'Use a clean reviewed source and packaging directory' >&2; exit 2
}
commit=$(git rev-parse --verify HEAD)
tree=$(git rev-parse --verify HEAD:platform/eco-sync/src/Ecosystem.Sync.Server)
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE=true
export DOTNET_NOLOGO=1 DOTNET_GENERATE_ASPNET_CERTIFICATE=false
[[ $(dotnet --version) == 10.0.405 && $(uname -sm) == "Linux x86_64" ]] || {
  echo 'Expected the reviewed .NET SDK 10.0.405 on Linux x64' >&2; exit 2
}
tmp=$(mktemp -d -- "$(dirname -- "$2")/.eco-build.XXXXXXXX")
trap 'rm -rf -- "$tmp"' EXIT
mkdir "$tmp/dist"
# Both runtime packs and the NuGet dependency graph are pinned separately.
(cd "$1" && sha256sum -c "$here/linux-x64-runtime.sha256")
export NUGET_PACKAGES="$tmp/cache" NUGET_FALLBACK_PACKAGES="$1"
common=(--disable-build-servers -r linux-x64 -p:ArtifactsPath="$tmp/work" -p:Configuration=Release
  -p:SourceRevisionId="$commit" -p:SelfContained=true -p:RuntimeFrameworkVersion=10.0.16 -p:NuGetAudit=false
  -p:UseSharedCompilation=false -p:DebugType=None -p:DebugSymbols=false
  -p:RestoreSources="$1" -p:NuGetLockFilePath="$here/linux-x64.lock.json")
dotnet restore "$project" "${common[@]}" --locked-mode
dotnet publish "$project" "${common[@]}" --no-restore -o "$tmp/service"
cd "$tmp/service"
for runtime in microsoft.netcore.app microsoft.aspnetcore.app; do
  src="$1/$runtime.runtime.linux-x64/10.0.16"
  cp "$src"/LICENSE.[Tt][Xx][Tt] "$runtime-license.txt"
  cp "$src/THIRD-PARTY-NOTICES.TXT" "$runtime-third-party-notices.txt"
done
test -x Ecosystem.Sync.Server
for dep in libcoreclr.so libhostfxr.so libe_sqlite3.so Ecosystem.Sync.Server.deps.json; do test -s "$dep"; done
# A single immutable, flat directory. Never package runtime databases or settings.
if find . -mindepth 1 ! -type f -print -quit | grep -q .; then exit 3; fi
LC_ALL=C
export LC_ALL
for file in * .[!.]*; do
  [[ -e "$file" ]] || continue
  case "$file" in
    Ecosystem.Sync.Server|*.dll|*.so|createdump|Ecosystem.Sync.Server.deps.json|Ecosystem.Sync.Server.runtimeconfig.json|Ecosystem.Sync.Server.staticwebassets.endpoints.json|*.txt) ;;
    *) echo "Unexpected publish output: $file" >&2; exit 3 ;;
  esac
done
tar --sort=name --format=gnu --mtime=@0 --owner=0 --group=0 --numeric-owner \
    --mode='u=rwX,go=' -cf - . | gzip -n > "$tmp/dist/eco-sync-linux-x64.tar.gz"
cd "$tmp/dist"
printf 'commit=%s\nserver_tree=%s\nsdk=10.0.405\nruntime=10.0.16\nrid=linux-x64\n' "$commit" "$tree" > BUILD.txt
sha256sum eco-sync-linux-x64.tar.gz BUILD.txt | tee SHA256SUMS
mv -T --no-clobber "$tmp/dist" "$2"
test ! -d "$tmp/dist"
