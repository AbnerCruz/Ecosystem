#!/usr/bin/env bash
set -euo pipefail

out=apps/lunet2d/dist/shell
package=io.lunet.studio
activity="$package/$package.WgpuProbeActivity"
apk="$out/lunet-x64.apk"
test -s "$apk"
adb install -r "$apk"
adb shell pm list features | grep -i vulkan > "$out/android-wgpu-features.txt"
previous="$(adb shell wm size | tr -d '\r' | sed -n 's/^Override size: //p')"

cleanup() {
    adb logcat -d -s LunetWgpu AndroidRuntime > "$out/android-wgpu-logcat.txt" || true
    adb shell am force-stop "$package" || true
    adb shell wm size "${previous:-reset}" || true
}
trap cleanup EXIT
adb logcat -c

wait_log() {
    local term="$1" minimum="$2"
    for ((i = 0; i < 30; ++i)); do
        adb logcat -d -s LunetWgpu AndroidRuntime > "$out/android-wgpu-logcat.txt"
        if grep -q 'probe_failed=' "$out/android-wgpu-logcat.txt"; then break; fi
        if [[ "$(grep -Ec "$term" "$out/android-wgpu-logcat.txt" || true)" -ge "$minimum" ]]; then return 0; fi
        sleep 2
    done
    tail -80 "$out/android-wgpu-logcat.txt" >&2
    return 1
}

frame='surface_present=ok size='
adb shell am start -S -W -n "$activity" | tee "$out/android-wgpu-launch.txt"
grep -q 'Status: ok' "$out/android-wgpu-launch.txt"
wait_log "$frame" 1
grep -q 'offscreen_texture_depth=ok' "$out/android-wgpu-logcat.txt"
grep -q 'wgsl:' "$out/android-wgpu-logcat.txt"
adb exec-out screencap -p > "$out/android-wgpu-first.png"

initial="$(sed -nE 's/.*surface_present=ok size=([0-9]+x[0-9]+).*/\1/p' "$out/android-wgpu-logcat.txt" | tail -1)"
adb shell wm size 432x864
for ((i = 0; i < 30; ++i)); do
    adb logcat -d -s LunetWgpu AndroidRuntime > "$out/android-wgpu-logcat.txt"
    resized="$(sed -nE 's/.*surface_present=ok size=([0-9]+x[0-9]+).*/\1/p' "$out/android-wgpu-logcat.txt" | tail -1)"
    [[ -n "$resized" && "$resized" != "$initial" ]] && break
    sleep 2
done
[[ -n "$resized" && "$resized" != "$initial" ]]
adb exec-out screencap -p > "$out/android-wgpu-resized.png"

adb shell input keyevent KEYCODE_HOME
wait_log 'surface_destroyed' 1
presented="$(grep -c "$frame" "$out/android-wgpu-logcat.txt")"
adb shell am start -W -n "$activity"
wait_log "$frame" "$((presented + 1))"
adb exec-out screencap -p > "$out/android-wgpu-reopened.png"
