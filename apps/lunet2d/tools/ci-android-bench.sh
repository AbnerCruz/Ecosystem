#!/usr/bin/env bash
# LUNET-547 §5.2 on the CI emulator: the same samples/graphics-bench game, exported offline twice (GLES and
# wgpu/Vulkan), each run for a bounded time. Fails on a crash or when no window is measured. The numbers are
# from SwiftShader on x86_64: functional evidence and raw data only, never a device performance claim.
set -euo pipefail

out=apps/lunet2d/dist/bench
aapt="$(find "$ANDROID_HOME/build-tools" -name aapt | sort -V | tail -n1)"
seconds="${LUNET_BENCH_SECONDS:-180}"
: > "$out/bench.tsv"
printf 'backend\tscenario\tsprites\twindow\tfps\tp50_ms\tp95_ms\tp99_ms\tcpu_p95_ms\tgc0\n' > "$out/bench.tsv"

for backend in gles wgpu; do
    package="io.lunet.game.bench.$backend"
    apk="$out/bench-$backend.apk"
    test -s "$apk"
    adb install -r "$apk"
    activity="$("$aapt" dump badging "$apk" | sed -n "s/^launchable-activity: name='\([^']*\)'.*/\1/p" | head -n1)"
    test -n "$activity"
    adb logcat -c
    adb shell am start -W -n "$package/$activity" | tee "$out/android-bench-$backend-launch.txt"
    grep -q 'Status: ok' "$out/android-bench-$backend-launch.txt"
    log="$out/android-bench-$backend-logcat.txt"
    for ((elapsed=0; elapsed<seconds; elapsed+=5)); do
        sleep 5
        adb logcat -d > "$log"
        if ! adb shell pidof "$package" | grep -q '[0-9]'; then
            echo "O benchmark $backend encerrou antes de terminar (crash?)." >&2
            tail -n 120 "$log"
            exit 1
        fi
        if grep -Fq 'BENCH done' "$log"; then break; fi
    done
    adb exec-out screencap -p > "$out/android-bench-$backend.png"
    adb shell am force-stop "$package"
    grep -E 'FATAL EXCEPTION|ANR in' "$log" && { echo "Falha registrada no benchmark $backend." >&2; exit 1; }
    count=$(grep -c 'BENCH backend=' "$log" || true)
    if [[ "$count" -lt 1 ]]; then
        echo "Nenhuma janela medida em $backend em ${seconds}s." >&2
        tail -n 120 "$log"
        exit 1
    fi
    if [[ "$backend" == wgpu ]] && ! grep -Fq 'BENCH backend=wgpu' "$log"; then
        echo 'O APK wgpu não executou no backend Vulkan.' >&2
        exit 1
    fi
    grep -oE 'BENCH backend=[^ ]+ scenario=.*' "$log" | grep 'window=' |
        sed -E 's/BENCH backend=([^ ]+) scenario=([^ ]+) sprites=([0-9]+) window=([0-9]+) fps=([0-9.]+) p50=([0-9.]+) p95=([0-9.]+) p99=([0-9.]+) cpu_p95=([0-9.]+) gc0=([0-9]+).*/\1\t\2\t\3\t\4\t\5\t\6\t\7\t\8\t\9\t\10/' >> "$out/bench.tsv"
    echo "Benchmark $backend: $count janelas medidas."
done
cat "$out/bench.tsv"
