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
  local -a digests counts
  mapfile -t counts < <(grep -F 'Number of signers:' <<<"$1")
  mapfile -t digests < <(grep -F 'certificate SHA-256 digest:' <<<"$1")
  # Build Tools 37 labels a single signer by scheme. Count all certificate lines first.
  local pattern='^(Signer #1|V2 Signer:|V3\.0 Signer:) certificate SHA-256 digest: ([0-9A-Fa-f]{64})$'
  [[ "${#counts[@]}" -eq 1 && "${counts[0]}" == 'Number of signers: 1' &&
     "${#digests[@]}" -eq 1 && "${digests[0]}" =~ $pattern ]] || {
    echo "Expected exactly one APK signer" >&2; exit 5;
  }
  local label=${BASH_REMATCH[1]} digest=${BASH_REMATCH[2]}
  case "$label" in
    'V3.0 Signer:')
      [[ "$2" == normal ]] && grep -Fxq 'Verified using v3 scheme (APK Signature Scheme v3): true' <<<"$1" || exit 5 ;;
    'V2 Signer:')
      grep -Fxq 'Verified using v2 scheme (APK Signature Scheme v2): true' <<<"$1" || exit 5 ;;
  esac
  printf '%s\n' "${digest^^}"
}

# Only emit fixed label classes and numeric fields. Never forward certificate data or tool stderr.
signer_failure() {
  local pass=$1 rc=$2 version
  version=$("$apksigner" version 2>/dev/null) || version=unavailable
  [[ "$version" =~ ^[0-9]{1,4}([.][0-9]{1,4}){1,3}$ ]] || version=unavailable
  printf 'apksigner=%s pass=%s verify_rc=%s\n' "$version" "$pass" "$rc" >&2
  LC_ALL=C awk '
    BEGIN { n = "unavailable" }
    /^Number of signers: [0-9]+$/ && length($4) <= 9 { n = $4 }
    /certificate SHA-256 digest:/ {
      total++
      if (/^Signer #1 certificate SHA-256 digest: /) first++
      else if (/^Signer #[0-9]+ certificate SHA-256 digest: /) numbered++
      else if (/^Signer \(minSdkVersion=/) sdk++
      else if (/^Source Stamp Signer certificate SHA-256 digest: /) stamp++
      else other++
    }
    END {
      print "Number of signers: " n
      printf "certificate SHA-256: total=%d signer#1=%d other-numbered=%d sdk=%d stamp=%d other=%d\n", total, first, numbered, sdk, stamp, other
    }
  ' <<<"$3" >&2
  exit "$((rc == 0 ? 5 : rc))"
}

signers=$("$apksigner" verify --verbose --print-certs "$apk" 2>/dev/null) || signer_failure normal "$?" "$signers"
expected=$(tr -d '[:space:]:\r' < "$expected_certificate_file" | tr '[:lower:]' '[:upper:]')
actual=$(signer_digest "$signers" normal) || signer_failure normal 0 "$signers"
[[ "$expected" =~ ^[0-9A-F]{64}$ && "$actual" == "$expected" ]] || { echo "Unexpected signing certificate" >&2; signer_failure normal 0 "$signers"; }

# With minSdk >= 28, apksig can skip v2 when it finds v3. API 27 checks v2 independently.
v2_signers=$("$apksigner" verify --verbose --print-certs --min-sdk-version 27 --max-sdk-version 27 "$apk" 2>/dev/null) ||
  signer_failure API27 "$?" "$v2_signers"
grep -Fxq 'Verified using v2 scheme (APK Signature Scheme v2): true' <<<"$v2_signers" || {
  echo "APK Signature Scheme v2 verification failed" >&2; signer_failure API27 0 "$v2_signers";
}
v2_actual=$(signer_digest "$v2_signers" API27) || signer_failure API27 0 "$v2_signers"
[[ "$v2_actual" == "$actual" ]] || { echo "Unexpected v2 signing certificate" >&2; signer_failure API27 0 "$v2_signers"; }

sha256sum "$apk"
