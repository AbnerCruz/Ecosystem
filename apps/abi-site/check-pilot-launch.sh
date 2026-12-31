#!/usr/bin/env bash
# Run only in a fresh disposable emulator. No user accounts or app data.
set -euo pipefail
: "${ANDROID_SERIAL:?Select a disposable emulator}"
[[ "$ANDROID_SERIAL" == emulator-* && "$(adb shell getprop ro.kernel.qemu | tr -d '\r')" == 1 ]] || exit 2
apk=${1:?Signed pilot APK required}
expected=${2:?Expected APK SHA256 required}
[[ "$expected" =~ ^[0-9a-f]{64}$ && "$(sha256sum "$apk" | cut -d' ' -f1)" == "$expected" ]] || exit 3
cert=3b14d6d48e930f5e434908693a764c027607500e9679c7a610cba6eff81a4b6e
signers=$(apksigner verify --verbose --print-certs "$apk")
# Keep the independent check inside the probe covered by probe_sha256.
LC_ALL=C awk -v cert="$cert" '
    $0 == "Verifies" { verified++ }
    $0 == "Number of signers: 1" { count++; next }
    /^Verified using v3 scheme/ {
        schemes++
        if ($0 == "Verified using v3 scheme (APK Signature Scheme v3): true") v3++
    }
    tolower($0) ~ /signer/ {
        if (tolower($0) ~ /signer.*signer/) unknown++
        if (index($0, "Signer #1 ") == 1) legacy++
        else if (index($0, "V3.0 Signer: ") == 1) modern++
        else unknown++
    }
    tolower($0) ~ /certificate sha-256 digest/ { digests++; digest = $0 }
    END {
        label = modern ? "V3.0 Signer: " : "Signer #1 "
        exit !(verified == 1 && count == 1 && !unknown && digests == 1 &&
               ((legacy && !modern) || (!legacy && modern && schemes == 1 && v3 == 1)) &&
               digest == label "certificate SHA-256 digest: " cert)
    }
' <<<"$signers" || exit 4
pkg=io.ecosystem.hub.pilot
application=$(apkanalyzer manifest application-id "$apk")
debuggable=$(apkanalyzer manifest debuggable "$apk")
[[ "$application" == "$pkg" && "$debuggable" == false ]] || exit 8
packages=$(adb shell pm list packages "$pkg")
if grep -q "^package:" <<<"$packages"; then
    echo 'Use a clean emulator.' >&2
    exit 5
fi
abis=$(adb shell getprop ro.product.cpu.abilist | tr -d '\r')
[[ ",$abis," == *,arm64-v8a,* ]] || { echo 'ARM64 required' >&2; exit 7; }
api=$(adb shell getprop ro.build.version.sdk | tr -d '\r')
[[ "$api" == 33 ]] || exit 9
# Boot completion can precede Android selecting a default network. A missing
# route at install time can prevent the automatic domain verification attempt.
wait_for_network() {
    local deadline=$((SECONDS + 60)) remaining poll routes
    for poll in {1..30}; do
        remaining=$((deadline - SECONDS))
        (( remaining > 0 )) || break
        routes=$(timeout -k 1 "$remaining" adb shell dumpsys connectivity |
            tr -d '\r' | sed -n 's/^[[:space:]]*Active default network: //p') || {
            echo 'Cannot query default network before installation.' >&2
            exit 15
        }
        if [[ "$routes" =~ ^[1-9][0-9]*$ ]]; then return 0; fi
        [[ "$routes" == none ]] || break
        (( poll < 30 && SECONDS + 2 < deadline )) || break
        sleep 2
    done
    echo 'No unambiguous default network before installation.' >&2
    exit 15
}
wait_for_network
adb install "$apk"
# The pilot ships one APK. Bind both starts to the bytes installed by Android.
installed=$(adb shell pm path "$pkg" | tr -d '\r')
[[ "$installed" =~ ^package:/data/app/[[:alnum:]_./~+=-]+/base\.apk$ ]] || exit 10
digest=$(adb exec-out cat "${installed#package:}" | sha256sum | cut -d' ' -f1)
[[ "$digest" == "$expected" ]] || { echo 'Installed APK differs.' >&2; exit 11; }
# Android verifies App Links asynchronously after install. Only observe the
# package's domain state, never a user's link selection or a forced approval.
wait_for_app_link() {
    local deadline=$((SECONDS + 60)) poll remaining links row section
    for poll in {1..30}; do
        remaining=$((deadline - SECONDS))
        (( remaining > 0 )) || break
        links=$(timeout -k 1 "$remaining" adb shell pm get-app-links "$pkg" | tr -d '\r') || {
            case $? in
                124|137) break ;;
                *) echo 'App Link query failed before launch.' >&2; exit 14 ;;
            esac
        }
        section=''
        while read -r row; do
            case "$row" in
                "$pkg:") section=package ;;
                'Domain verification state:') if [[ "$section" == package ]]; then section=domains; fi ;;
                *:) section='' ;;
                'conta.abicruz.com.br: verified') if [[ "$section" == domains ]]; then return 0; fi ;;
            esac
        done <<<"$links"
        (( poll < 30 && SECONDS + 2 < deadline )) || break
        sleep 2
    done
    echo 'App Link verification timeout before launch.' >&2
    exit 13
}
wait_for_app_link
launcher=$(adb shell cmd package resolve-activity --brief -a android.intent.action.MAIN -c android.intent.category.LAUNCHER "$pkg" | tr -d '\r' | tail -1)
[[ "$launcher" == "$pkg/"*MainActivity ]] || exit 6
# A diagnostic only. Never restart the timed-out process or issue a receipt here.
observe_timeout() {
    local wait_ms=unknown value frames
    value=$(grep '^WaitTime:' <<<"$start" || true)
    if [[ "$value" =~ ^WaitTime:\ ([0-9]{1,9})$ ]]; then wait_ms=${BASH_REMATCH[1]}; fi
    frames=$(timeout -k 1 12 python3 -EsB - "$pkg" "$previous_pid" <<'PY'
import re
import subprocess
import sys
import time

package, previous = sys.argv[1:]

def shell(*args):
    return subprocess.check_output(['adb', 'shell', *args], timeout=2,
                                   stderr=subprocess.DEVNULL, text=True)

def pid():
    return shell('pidof', package).strip()

def measure(current):
    lines = shell('dumpsys', 'gfxinfo', package).splitlines()
    headers = [line.strip() for line in lines if 'Graphics info for pid' in line]
    counts = [line.strip() for line in lines if 'Total frames rendered:' in line]
    if (headers != [f'** Graphics info for pid {current} [{package}] **']
            or len(counts) != 1 or pid() != current):
        raise ValueError()
    match = re.fullmatch(r'Total frames rendered: ([0-9]{1,9})', counts[0])
    if not match:
        raise ValueError()
    return match[1]

try:
    current = pid()
    if not re.fullmatch('[1-9][0-9]*', current) or current == previous:
        raise ValueError()
    first = measure(current)
    time.sleep(2)
    print(first + ',' + measure(current))
except (OSError, ValueError, subprocess.SubprocessError):
    sys.exit(1)
PY
    ) || frames=unknown,unknown
    echo "Timeout observation wait_ms=$wait_ms frames=$frames" >&2
}
previous_pid=''
for attempt in 1 2; do
    adb shell am force-stop "$pkg"
    start=$(adb shell am start -W -a android.intent.action.MAIN -c android.intent.category.LAUNCHER -n "$launcher" | tr -d '\r')
    # On API 33 a zero exit code alone does not prove a cold start of this activity.
    [[ "$(grep '^Status:' <<<"$start")" == 'Status: ok' &&
       "$(grep '^LaunchState:' <<<"$start")" == 'LaunchState: COLD' &&
       "$(grep '^Activity:' <<<"$start")" == "Activity: $launcher" ]] || {
        # Log only a closed set of states. The foreground app may be unrelated.
        observed=$(grep '^LaunchState:' <<<"$start" || true)
        case "$observed" in
            'LaunchState: COLD'|'LaunchState: WARM'|'LaunchState: HOT') observed=${observed#*: } ;;
            *) observed=unknown ;;
        esac
        ok=false; target=false
        [[ "$(grep '^Status:' <<<"$start")" == 'Status: ok' ]] && ok=true
        [[ "$(grep '^Activity:' <<<"$start")" == "Activity: $launcher" ]] && target=true
        echo "Launch refused attempt=$attempt expected=COLD observed=$observed status_ok=$ok target_ok=$target" >&2
        if [[ "$target" == true && "$(grep '^Status:' <<<"$start")" == 'Status: timeout' ]]; then
            observe_timeout
        fi
        exit 12
    }
    # am start may return Status: ok even when the app dies during startup.
    trap 'adb shell dumpsys activity exit-info "$pkg" | grep -E "reason=|subreason=" | head -5 >&2 || true' ERR
    first=$(adb shell pidof "$pkg")
    [[ "$first" =~ ^[1-9][0-9]*$ && "$first" != "$previous_pid" ]]
    previous_pid=$first
    sleep 12
    [[ "$(adb shell pidof "$pkg")" == "$first" ]]
    # A failed UI capture can leave the previous dump in place.
    adb shell rm -f /sdcard/abi-launch.xml
    adb shell uiautomator dump /sdcard/abi-launch.xml >/dev/null
    xml=$(adb shell cat /sdcard/abi-launch.xml)
    adb shell rm /sdcard/abi-launch.xml
    python3 -c '
import sys, xml.etree.ElementTree as ET
nodes = ET.fromstring(sys.stdin.read()).iter("node")
if not any(n.get("package") == sys.argv[1] and n.get("text") == "Entrar ou criar Conta Abi"
           and n.get("enabled") == "true" and n.get("clickable") == "true" for n in nodes):
    sys.exit("Abihub login control missing or unavailable")
' "$pkg" <<<"$xml"
    [[ "$(adb shell pidof "$pkg")" == "$first" ]]
    trap - ERR
    printf 'PASS launch %s package=%s sha256=%s cert=%s api=%s\n' "$attempt" "$pkg" "$digest" "$cert" "$api"
done
