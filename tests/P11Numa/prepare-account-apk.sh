#!/usr/bin/env bash
# Validate an approved Android account profile. This entry point never builds or signs an APK.
set -euo pipefail
umask 077
if [[ $# != 7 ]]; then
  echo "Usage: $0 work identity.profile identity_sha256 sync.profile sync_sha256 version_name version_code" >&2
  exit 2
fi
work=$1
identity=$2
identity_sha=$3
sync_profile=$4
sync_sha=$5
version_name=$6
version_code=$7
[[ $work = /* && $identity = /* && $sync_profile = /* ]] || exit 2
[[ $version_name =~ ^[A-Za-z0-9.+_-]+$ && $version_code =~ ^[1-9][0-9]*$ ]] || exit 2

[[ ! -e "$work/NumaAccount.rsp" && ! -L "$work/NumaAccount.rsp" ]] || exit 2
here=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
project="$here/../../apps/urbe/csharp/src/Urbe.Android/Urbe.Android.csproj"
bash "$here/verify-feed.sh" "$work" --android-release "$identity" "$identity_sha" "$sync_profile" "$sync_sha"
IFS= read -r registration < "$work/NumaAndroid.profile" || [[ -n $registration ]]
IFS='|' read -r package fingerprint issuer client audience host callback <<< "${registration%$'\r'}"
IFS='|' read -r origin instance < "$work/NumaSync.profile"

profile_args=(-p:Configuration=Release -p:UrbeChannel= -p:UrbeEmulatorBuild=false
  -p:NumaIdentityPilot=true -p:NumaIdentityRelease=true
  -p:AndroidPackageFormat=apk -p:AndroidCreatePackagePerAbi=false -p:AndroidKeyStore=true
  "-p:EcoIdentityPackageProps=$work/IdentityPackage.props" "-p:EcoIdentityFeed=$work/feed"
  "-p:NumaReleaseProfileSha256=$identity_sha" "-p:NumaReleaseSyncSha256=$sync_sha"
  "-p:ApplicationId=$package" "-p:NumaPackage=$package" "-p:NumaSigningSha256=$fingerprint"
  "-p:NumaIssuer=$issuer" "-p:NumaClient=$client" "-p:NumaAudience=$audience"
  "-p:NumaAppLinkHost=$host" "-p:NumaCallbackPath=$callback"
  "-p:NumaSyncOrigin=$origin" "-p:NumaSyncInstance=$instance"
  -p:ApplicationTitle=Numa "-p:ApplicationVersion=$version_code" "-p:ApplicationDisplayVersion=$version_name")

# The signing host must supply its own authorized material. The response file holds only
# public profile inputs and requires a keystore, never a fallback development signature.
response=$(mktemp "$work/.account.XXXXXXXX")
trap 'rm -f -- "$response"' EXIT
for arg in "${profile_args[@]}"; do
  [[ $arg =~ ^-p:[A-Za-z0-9]+=[A-Za-z0-9_./:+~-]*$ ]] || { echo "Unsafe MSBuild input" >&2; exit 2; }
  printf '%s\n' "$arg" >>"$response"
done

evaluated=$(dotnet msbuild "$project" "@$response" -nologo \
  -target:RequireNumaIdentityReleaseProfile,ValidateNumaIdentityProfile \
  -getProperty:ApplicationId,ApplicationTitle,ApplicationVersion,ApplicationDisplayVersion,AndroidManifest,AndroidKeyStore,AndroidPackageFormat,AndroidCreatePackagePerAbi)
python3 - "$evaluated" "$package" "$version_name" "$version_code" <<'PY'
import json
import sys

try:
    properties = json.loads(sys.argv[1])["Properties"]
    expected = dict(zip(("ApplicationId", "ApplicationDisplayVersion", "ApplicationVersion"), sys.argv[2:]))
    expected["ApplicationTitle"] = "Numa"
    expected["AndroidManifest"] = "IdentityPilot/AndroidManifest.AppLink.xml"
    expected.update(AndroidKeyStore="true", AndroidPackageFormat="apk", AndroidCreatePackagePerAbi="false")
    if properties != expected:
        raise ValueError
except (KeyError, TypeError, ValueError):
    sys.exit("Effective Android profile does not match the reviewed inputs")
PY
mv -T -- "$response" "$work/NumaAccount.rsp"
(cd "$work" && sha256sum NumaAccount.rsp)
echo "Android account profile validated. APK build and signing not invoked."
