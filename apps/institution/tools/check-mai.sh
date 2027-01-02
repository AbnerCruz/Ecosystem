#!/usr/bin/env bash
# Default: offline preview. CI restores ordinary locked dependencies into a fresh cache.
set -euo pipefail
umask 077
cd "$(dirname "$0")/.."
[[ ( $# == 3 || $# == 4 ) && $2 == /* && $3 == /* && -d $2 && ! -e $3 && ! -L $3 &&
   $3 != *';'* && ( $# == 3 || $4 == --ci || ( $4 == /* && -d $4 && $4 != *';'* ) ) ]] || {
  echo "usage: bash tools/check-mai.sh client|android|account|portable /absolute/feed /absolute/new-output [/absolute/offline-packages|--ci]" >&2
  exit 2
}
feed=$2
out=$3
case "$1" in
  client) project=src/Mai.Client ;;
  portable) project=tests/Mai.Tests ;;
  android|account) project=src/Mai.Android ;;
  *) exit 2 ;;
esac
mkdir -m 700 -- "$out"
# Imported build files run code. Pin a private copy before the first evaluation.
cp -- "$feed/IdentityPackage.props" "$out/IdentityPackage.props"
cp -- "$feed/Ecosystem.Identity.Client.0.2.0.nupkg" "$out/Ecosystem.Identity.Client.0.2.0.nupkg"
(
  cd "$out"
  sha256sum --check - <<'PINS'
b527276918db55b95851f2fd6f51b1c1a77099e09c715a733d9c8f3f042eb00b  IdentityPackage.props
9e4c6c9c53bfd8664d5af23028d568b74f180070f6b3ad2084cddb32d75fa692  Ecosystem.Identity.Client.0.2.0.nupkg
PINS
)
if [[ $1 == portable ]]; then
  python3 -ISB -m unittest discover -s tools -p 'test_mai_*.py'
  python3 -ISB -m unittest discover -s deploy/messages -p 'test_transition.py'
fi
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE=true DOTNET_GENERATE_ASPNET_CERTIFICATE=false
opts=(--artifacts-path "$out/build" -p:EcoIdentityVerifiedProps="$out/IdentityPackage.props"
      -p:EcoIdentityFeed="$out" -p:CustomAfterMicrosoftCommonTargets="$PWD/tools/MaiBuild.targets")
if [[ $1 == android || $1 == account ]]; then
  opts+=("-p:AndroidSdkDirectory=${ANDROID_HOME:?}" "-p:JavaSdkDirectory=${JAVA_HOME:?}")
fi
if [[ $1 == account ]]; then
  opts+=(-p:MaiEdition=Account)
fi
sources=(--source "$out")
if [[ ${4:-} == --ci ]]; then
  # Clear the imported RestoreSources only for this explicitly mapped, locked restore.
  export MAI_VERIFIED_FEED="$out" NUGET_PACKAGES="$out/packages" NUGET_HTTP_CACHE_PATH="$out/http"
  sources=(--configfile "$PWD/tools/Mai.CI.NuGet.config" -p:RestoreSources=)
  # Match the locked runtime and the SDK used to build Identity, even on newer runners.
  project="$PWD/$project"
  printf '%s\n' '{"sdk":{"version":"10.0.405","rollForward":"disable"},"test":{"runner":"Microsoft.Testing.Platform"}}' > "$out/global.json"
  cd "$out"
  if [[ $1 == account ]]; then
    opts+=(-p:Configuration=Release -p:AndroidBuildApplicationPackage=false)
  fi
elif [[ $# == 4 ]]; then
  # Start from an empty package cache when a local NuGet mirror is supplied.
  export NUGET_PACKAGES="$out/packages"
  sources+=(--source "$4")
fi
dotnet restore "$project" --locked-mode "${sources[@]}" "${opts[@]}"
if [[ $1 == client ]]; then
  dotnet build "$project" --no-restore "${opts[@]}"
elif [[ $1 == android || $1 == account ]]; then
  dotnet build "$project" --no-restore "${opts[@]}" -t:Compile
else
  dotnet build "$project" --no-restore "${opts[@]}" -p:CopyLocalLockFileAssemblies=false
  for scenario in --start --mai-reply-http --mai-reply-ui --mai-reply-cost --mai-unix-policy; do
    dotnet exec --additionalprobingpath "${NUGET_PACKAGES:-$HOME/.nuget/packages}" \
      "$out/build/bin/Mai.Tests/debug/Mai.Tests.dll" "$scenario"
  done
fi
