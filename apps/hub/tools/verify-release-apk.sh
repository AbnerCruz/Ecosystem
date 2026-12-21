#!/usr/bin/env bash
# Fail-closed verification shared by the Hub candidate and publication jobs.
set -euo pipefail

apk=${1:?APK path required}
expected_package=${2:?package required}
expected_version=${3:?versionName required}
expected_code=${4:?versionCode required}
expected_certificate_file=${5:?certificate fingerprint file required}
expected_abi=${6:-arm64-v8a}

[[ -f "$apk" && -s "$apk" ]] || { echo "APK missing or empty: $apk" >&2; exit 2; }
[[ "$expected_code" =~ ^[1-9][0-9]*$ ]] || { echo "Invalid versionCode: $expected_code" >&2; exit 2; }
[[ -f "$expected_certificate_file" ]] || { echo "Certificate fingerprint missing" >&2; exit 2; }

find_tool() {
  local name=$1 override=$2
  if [[ -n "$override" ]]; then
    [[ -x "$override" ]] || { echo "$name override is not executable" >&2; exit 2; }
    printf '%s\n' "$override"
    return
  fi
  : "${ANDROID_HOME:?ANDROID_HOME required when Android tools are not overridden}"
  local found
  found=$(find "$ANDROID_HOME/build-tools" -maxdepth 2 -type f -name "$name" | sort -V | tail -1)
  [[ -n "$found" && -x "$found" ]] || { echo "$name not found" >&2; exit 2; }
  printf '%s\n' "$found"
}

aapt=$(find_tool aapt2 "${AAPT2:-}")
apksigner=$(find_tool apksigner "${APKSIGNER:-}")
if [[ -n "${APKANALYZER:-}" ]]; then
  apkanalyzer=$APKANALYZER
else
  : "${ANDROID_HOME:?ANDROID_HOME required when apkanalyzer is not overridden}"
  apkanalyzer=$(find "$ANDROID_HOME/cmdline-tools" -maxdepth 3 -type f -name apkanalyzer | sort -V | tail -1)
fi
[[ -x "$apkanalyzer" ]] || { echo "apkanalyzer not found" >&2; exit 2; }

unzip -tq "$apk" >/dev/null
badging=$($aapt dump badging "$apk")
package_line=$(grep -m1 '^package:' <<<"$badging")
grep -Fq "name='$expected_package'" <<<"$package_line" || { echo "Unexpected package" >&2; exit 3; }
grep -Fq "versionName='$expected_version'" <<<"$package_line" || { echo "Unexpected versionName" >&2; exit 3; }
grep -Fq "versionCode='$expected_code'" <<<"$package_line" || { echo "Unexpected versionCode" >&2; exit 3; }
grep -Fxq "native-code: '$expected_abi'" <<<"$badging" || { echo "Unexpected native ABI" >&2; exit 3; }

debuggable=$($apkanalyzer manifest debuggable "$apk" | tr -d '\r')
[[ "$debuggable" == false ]] || { echo "Release APK is debuggable" >&2; exit 4; }

signers=$($apksigner verify --verbose --print-certs "$apk")
grep -Fq 'Verified using v2 scheme (APK Signature Scheme v2): true' <<<"$signers" || {
  echo "APK Signature Scheme v2 verification failed" >&2; exit 5;
}
expected=$(tr -d '[:space:]:\r' < "$expected_certificate_file" | tr '[:lower:]' '[:upper:]')
mapfile -t signer_digests < <(sed -n 's/.*certificate SHA-256 digest: //p' <<<"$signers")
[[ "${#signer_digests[@]}" -eq 1 ]] || { echo "Expected exactly one APK signer" >&2; exit 5; }
actual=$(tr -d '[:space:]:\r' <<<"${signer_digests[0]}" | tr '[:lower:]' '[:upper:]')
[[ -n "$expected" && "$actual" == "$expected" ]] || { echo "Unexpected signing certificate" >&2; exit 5; }

sha256sum "$apk"
