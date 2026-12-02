#!/usr/bin/env bash
# Android emulator contract of LUNET-450. Executed in ONE shell, since
# android-emulator-runner runs each 'script:' line in its own /bin/sh process.
set -euo pipefail

journey=apps/lunet2d/dist/journey
package="$(cat "$journey/journey-package-id.txt")"
apk="$journey/journey.apk"
test -s "$apk"

adb install -r "$apk"
adb shell pm path "$package" | grep -q '^package:'
aapt="$(find "$ANDROID_HOME/build-tools" -name aapt | sort -V | tail -n1)"
test -n "$aapt"
activity="$("$aapt" dump badging "$apk" | sed -n "s/^launchable-activity: name='\\([^']*\\)'.*/\\1/p" | head -n1)"
test -n "$activity" || { echo 'Activity de lançamento ausente'; exit 1; }

adb logcat -c
adb shell am start -W -n "$package/$activity" | tee "$journey/android-launch.txt"
grep -q 'Status: ok' "$journey/android-launch.txt"

tap_authored_ui() {
    local log="$1" coords x y
    sleep 2 # let the first frames settle the surface size
    for attempt in $(seq 1 15); do
        adb logcat -d > "$log"
        if grep -Fq 'Interface autoria acionada start' "$log"; then return; fi
        # Re-read the latest position each time: the game logs it again when the surface changes.
        coords="$(sed -nE 's/.*Interface autoria x=([0-9]+) y=([0-9]+).*/\1 \2/p' "$log" | tail -n1)"
        test -n "$coords"
        read -r x y <<< "$coords"
        if (( attempt % 3 == 1 )); then adb shell input tap "$x" "$y"; fi
        sleep 1
    done
    echo "O APK não registrou o toque de autoria em $x × $y." >&2
    tail -n 80 "$log"
    return 1
}

running=false
for attempt in 1 2 3 4 5 6 7 8 9 10; do
    adb logcat -d > "$journey/android-logcat.txt"
    if adb shell pidof "$package" | grep -q '[0-9]' &&
       grep -Fq 'Recursos de autoria carregados' "$journey/android-logcat.txt" &&
       grep -Fq 'Interface autoria x=' "$journey/android-logcat.txt"; then
        running=true
        break
    fi
    sleep 2
done

if [[ "$running" != true ]]; then
    echo 'Jogo não iniciou, não carregou assets ou não escreveu o log de Game.cs'
    tail -n 100 "$journey/android-logcat.txt"
    exit 1
fi

tap_authored_ui "$journey/android-logcat.txt"
adb shell screencap -p /sdcard/journey.png
adb pull /sdcard/journey.png "$journey/android-screen.png"
adb shell am force-stop "$package"
echo "Jornada E2E Android: APK $package instalado, iniciado, PNG e tilemap carregados."

# Launch the same compiled authored project in a separate, offline-built Vulkan APK.
package=io.lunet.game.offline.wgpu
apk="$journey/journey-wgpu.apk"
adb install -r "$apk"
activity="$("$aapt" dump badging "$apk" | sed -n "s/^launchable-activity: name='\([^']*\)'.*/\1/p" | head -n1)"
test -n "$activity"
adb logcat -c
adb shell am start -W -n "$package/$activity" | tee "$journey/android-wgpu-launch.txt"
grep -q 'Status: ok' "$journey/android-wgpu-launch.txt"
presented=false
for ((attempt=0; attempt<15; attempt++)); do
    adb logcat -d > "$journey/android-wgpu-logcat.txt"
    if adb shell pidof "$package" | grep -q '[0-9]' &&
       grep -Fq 'Recursos de autoria carregados' "$journey/android-wgpu-logcat.txt" &&
       grep -Fq 'Composição Vulkan desenhada' "$journey/android-wgpu-logcat.txt" &&
       grep -Fq 'Interface autoria x=' "$journey/android-wgpu-logcat.txt" &&
       grep -Fq 'runtime_presented size=' "$journey/android-wgpu-logcat.txt"; then
        presented=true
        break
    fi
    sleep 2
done
if [[ "$presented" != true ]]; then
    tail -n 100 "$journey/android-wgpu-logcat.txt"
    exit 1
fi
tap_authored_ui "$journey/android-wgpu-logcat.txt"
adb exec-out screencap -p > "$journey/android-wgpu-screen.png"
adb shell am force-stop "$package"

# The editor APK includes the Vulkan gate only for the emulator configuration.
bash apps/lunet2d/tools/wgpu-probe/ci-android.sh
