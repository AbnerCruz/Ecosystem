#!/usr/bin/env bash
# Produces only a reviewed, unsigned Android account release; never signs or publishes.
set -euo pipefail
umask 077
if [[ $# != 8 ]]; then
  echo "Usage: $0 work identity.profile identity_sha256 sync.profile sync_sha256 version_name version_code source_sha" >&2
  exit 2
fi
work=$1 identity=$2 identity_sha=$3 sync_profile=$4 sync_sha=$5
version_name=$6 version_code=$7 source=$8
[[ $work =~ ^/[A-Za-z0-9_./+-]+$ && $source =~ ^[a-f0-9]{40}$ ]] || exit 2
[[ $identity_sha =~ ^[a-f0-9]{64}$ && $sync_sha =~ ^[a-f0-9]{64}$ ]] || exit 2
[[ $version_name =~ ^[A-Za-z0-9.+_-]+$ && $version_code =~ ^[1-9][0-9]*$ ]] || exit 2
here=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
repo=$(cd -- "$here/../.." && pwd)
[[ "$(git -C "$repo" rev-parse HEAD)" == "$source" && -z "$(git -C "$repo" status --porcelain)" ]] || {
  echo "Use a clean reviewed source checkout at the exact SHA" >&2
  exit 2
}
[[ $work == "$(realpath -e -- "$work")" && $work != "$repo" && $work != "$repo/"* ]] || exit 2
# Fresh private input directory with the pinned identity feed already generated.
[[ -d "$work/feed" && ! -e "$work/build" && ! -L "$work/build" &&
   ! -e "$work/unsigned" && ! -L "$work/unsigned" ]] || exit 2
bash "$here/prepare-account-apk.sh" "$work" "$identity" "$identity_sha" \
  "$sync_profile" "$sync_sha" "$version_name" "$version_code"
printf '%s  %s\n' "$identity_sha" "$work/NumaAndroid.profile" "$sync_sha" "$work/NumaSync.profile" | sha256sum -c -
response="$work/NumaAccount.rsp"
project="$repo/apps/urbe/csharp/src/Urbe.Android/Urbe.Android.csproj"
opts=("@$response" "-p:ArtifactsPath=$work/build" -p:UseArtifactsOutput=true
  -p:AndroidBuildApplicationPackage=false -p:AndroidPackageFormats=apk
  -p:EmbedAssembliesIntoApk=true -p:AndroidUseSharedRuntime=false
  -p:AndroidSigningKeyStore= -p:AndroidSigningKeyAlias=
  -p:AndroidSigningStorePass= -p:AndroidSigningKeyPass=)
# Restore uses the independently verified local feed and the ordinary dependency cache.
# No global RuntimeIdentifier is passed to platform-neutral project references.
dotnet msbuild "$project" "${opts[@]}" -nologo -target:Restore
dotnet msbuild "$project" "${opts[@]}" -nologo -target:PackageUnsignedNumaRelease
IFS='|' read -r package _ < "$work/NumaAndroid.profile"
# The package-copy target must produce exactly one final APK in the isolated output.
mapfile -d '' -t apks < <(find "$work/build/bin" -type f -name '*.apk' -print0)
[[ ${#apks[@]} == 1 && $(basename -- "${apks[0]}") == "$package.apk" ]] || {
  echo "Expected exactly one unsigned APK for the reviewed package in the isolated bin directory" >&2
  exit 1
}
apk=${apks[0]}
python3 -I "$here/verify-unsigned-apk.py" "$work/NumaAndroid.profile" "$work/NumaSync.profile" "$apk" \
  --profile-sha256 "$identity_sha" --sync-sha256 "$sync_sha" \
  --version-name "$version_name" --version-code "$version_code" \
  --aapt2 "${AAPT2:-aapt2}" --apkanalyzer "${APKANALYZER:-apkanalyzer}" --apksigner "${APKSIGNER:-apksigner}"
stage=$(mktemp -d "$work/.unsigned.XXXXXXXX")
trap 'rm -rf -- "$stage"' EXIT
cp -- "$apk" "$stage/Numa-unsigned.apk"
cmp -- "$apk" "$stage/Numa-unsigned.apk"
(
  cd "$stage"
  sha256sum Numa-unsigned.apk > SHA256SUMS
  printf 'source=%s\npackage=%s\nversionName=%s\nversionCode=%s\nidentityProfileSha256=%s\nsyncProfileSha256=%s\n' \
    "$source" "$package" "$version_name" "$version_code" "$identity_sha" "$sync_sha" > build-record.txt
)
mv -T -- "$stage" "$work/unsigned"
trap - EXIT
echo "Unsigned APK inspection passed. Transfer only through the approved route; signature and installed proof remain separate."
