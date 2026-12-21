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

signer_digest() {
  local -a digests
  mapfile -t digests < <(grep -F 'certificate SHA-256 digest:' <<<"$1")
  [[ "${#digests[@]}" -eq 1 && "${digests[0]}" == 'Signer #1 certificate SHA-256 digest: '* ]] || {
    echo "Expected exactly one APK signer" >&2; exit 5;
  }
  tr -d '[:space:]:\r' <<<"${digests[0]#*: }" | tr '[:lower:]' '[:upper:]'
}

signers=$("$apksigner" verify --verbose --print-certs "$apk")
expected=$(tr -d '[:space:]:\r' < "$expected_certificate_file" | tr '[:lower:]' '[:upper:]')
actual=$(signer_digest "$signers")
[[ "$expected" =~ ^[0-9A-F]{64}$ && "$actual" == "$expected" ]] || { echo "Unexpected signing certificate" >&2; exit 5; }

# With minSdk >= 28, apksig can skip v2 when it finds v3. API 27 checks v2 independently.
v2_signers=$("$apksigner" verify --verbose --print-certs --min-sdk-version 27 --max-sdk-version 27 "$apk")
grep -Fxq 'Verified using v2 scheme (APK Signature Scheme v2): true' <<<"$v2_signers" || {
  echo "APK Signature Scheme v2 verification failed" >&2; exit 5;
}
v2_actual=$(signer_digest "$v2_signers")
[[ "$v2_actual" == "$actual" ]] || { echo "Unexpected v2 signing certificate" >&2; exit 5; }

sha256sum "$apk"
