#!/usr/bin/env bash
# ADR 0013: Lunet (entry = the Avalonia shell) on the CI emulator (Android 13, x86_64). Runs in ONE shell, since
# android-emulator-runner runs each 'script:' line separately. Emulator evidence, not a device test (ADD-0035).
set -euo pipefail

out=apps/lunet2d/dist/shell
apk="$out/lunet-x64.apk"
package=io.lunet.studio
test -s "$apk"
aapt="$(find "$ANDROID_HOME/build-tools" -name aapt | sort -V | tail -n1)"
activity="$("$aapt" dump badging "$apk" | sed -n "s/^launchable-activity: name='\([^']*\)'.*/\1/p" | head -n1)"
test -n "$activity"

adb install -r "$apk"
adb shell pm path "$package" | grep -q '^package:'

# Cold start: TotalTime from the activity manager ("time to initial display").
adb logcat -c
adb shell am start -W -n "$package/$activity" | tee "$out/android-launch.txt"
grep -q 'Status: ok' "$out/android-launch.txt"
sleep 6
adb shell pidof "$package" | grep -q '[0-9]' || { adb logcat -d | tail -n 150; echo 'Lunet fechou ao abrir'; exit 1; }
adb shell screencap -p /sdcard/shell-home.png
adb pull /sdcard/shell-home.png "$out/android-shell-home.png"
adb shell am force-stop "$package"

wait_log() {
    local pattern="$1"
    local tag="${2:-lunet-e2e}"
    for attempt in $(seq 1 30); do
        adb logcat -d > "$out/android-logcat.txt"
        if grep -q "$tag.*$pattern" "$out/android-logcat.txt"; then return; fi
        if grep -q 'lunet-e2e.*falhou' "$out/android-logcat.txt"; then break; fi
        sleep 2
    done
    grep -E 'lunet-e2e|LunetGraphics|LunetPreview|ANR in io.lunet.studio|AndroidRuntime.*FATAL EXCEPTION' "$out/android-logcat.txt" | tail -40 || true
    echo "O log esperado não chegou: $pattern" >&2
    return 1
}

tap_accessible() {
    local label="$1"
    local id="${2:-}"
    local coords
    for attempt in $(seq 1 8); do
        adb shell uiautomator dump /sdcard/lunet-ui.xml >/dev/null || continue
        if coords=$(adb exec-out cat /sdcard/lunet-ui.xml | python3 -c '
import re
import sys
import xml.etree.ElementTree as ET
for node in ET.parse(sys.stdin).iter("node"):
    if node.get("enabled") == "true" and (sys.argv[1].casefold() in (node.get("text", "").casefold(), node.get("content-desc", "").casefold()) or (sys.argv[2] and node.get("resource-id", "").endswith(sys.argv[2]))):
        x0, y0, x1, y1 = map(int, re.findall(r"\d+", node.attrib["bounds"]))
        print((x0 + x1) // 2, (y0 + y1) // 2)
        break
else:
    sys.exit(1)
' "$label" "$id"); then
            read -r x y <<< "$coords"
            adb shell input tap "$x" "$y"
            return
        fi
    done
    adb exec-out cat /sdcard/lunet-ui.xml > "$out/android-ui-failure.xml" || true
    echo "A ação $label não apareceu na árvore de acessibilidade do Android" >&2
    return 1
}

wait_visible() {
    local label="$1" dump="$2"
    for attempt in $(seq 1 8); do
        if adb shell uiautomator dump /sdcard/lunet-studio.xml >/dev/null &&
           adb exec-out cat /sdcard/lunet-studio.xml > "$dump" &&
           { grep -Fq "text=\"$label\"" "$dump" || grep -Fq "content-desc=\"$label\"" "$dump"; }; then
            return
        fi
        sleep 1
    done
    echo "O título $label não apareceu na árvore de acessibilidade do Android" >&2
    return 1
}

# A fresh process is required to deliver the test Intent. Let ActivityManager sequence the stop and launch.
adb logcat -c
adb shell am start -S -W -n "$package/$activity" --ez lunet.studio.touch true | tee "$out/android-studio-launch.txt"
grep -q 'Status: ok' "$out/android-studio-launch.txt"
grep -Fq "Activity: $package/" "$out/android-studio-launch.txt"
wait_log 'studio=pronto'
coords="$(sed -nE 's/.*studio=pronto x=([0-9]+) y=([0-9]+).*/\1 \2/p' "$out/android-logcat.txt" | tail -n1)"
test -n "$coords"
read -r sprite_x sprite_y <<< "$coords"
# The canvas has been measured when it logs studio=pronto, but Android can still present Home.
# Wait for the editor's title in the window's accessibility tree before injecting the one real tap.
if ! wait_visible ci-touch.sprite.json "$out/android-studio-layout.xml"; then
    adb exec-out screencap -p > "$out/android-studio-sprite-failure.png"
    exit 1
fi
adb exec-out screencap -p > "$out/android-studio-sprite-before.png"
adb shell input tap "$sprite_x" "$sprite_y"
if ! wait_log 'studio=toque-salvo'; then
    adb exec-out screencap -p > "$out/android-studio-sprite-failure.png"
    exit 1
fi
adb exec-out screencap -p > "$out/android-studio-sprite-after.png"
cp "$out/android-logcat.txt" "$out/android-studio-logcat.txt"
adb shell input keyevent KEYCODE_BACK
adb shell pidof "$package" | grep -q '[0-9]'

# Compile a vertex/fragment pair offline, capture its output and persist the real WGSL source.
adb logcat -c
adb shell am start -S -W -n "$package/$activity" --ez lunet.studio.shader true >/dev/null
wait_log 'shader=aberto'
tap_accessible Executar ShaderRun
if ! wait_log 'shader=vulkan'; then
    adb exec-out screencap -p > "$out/android-shader-failure.png"
    exit 1
fi
adb exec-out screencap -p > "$out/android-shader-vulkan.png"
tap_accessible Salvar ShaderSave
wait_log 'shader=salvo'
cp "$out/android-logcat.txt" "$out/android-shader-logcat.txt"

# Create, select and extrude real geometry through Android input.
adb logcat -c
adb shell am start -S -W -n "$package/$activity" --ez lunet.studio.geometry true >/dev/null
wait_log 'geometria=aberta'
tap_accessible Plano GeometryPlane
wait_log 'geometria=plano'
coords="$(sed -nE 's/.*geometria=plano tabX=([0-9]+) tabY=([0-9]+).*/\1 \2/p' "$out/android-logcat.txt" | tail -n1)"
test -n "$coords"
read -r face_x face_y <<< "$coords"
adb exec-out screencap -p > "$out/android-geometry-plane.png"
adb shell input tap "$face_x" "$face_y"
# The face point is logged only after Faces opened and the layout settled (it is a triangle's centroid).
wait_log 'geometria=faces'
coords="$(sed -nE 's/.*geometria=faces x=([0-9]+) y=([0-9]+).*/\1 \2/p' "$out/android-logcat.txt" | tail -n1)"
test -n "$coords"
read -r geometry_x geometry_y <<< "$coords"
adb shell input tap "$geometry_x" "$geometry_y"
wait_log 'geometria=face selecionadas=1'
# Extrudir is the first action of the Faces tools, in the sheet that opens expanded: no scrolling needed.
adb exec-out screencap -p > "$out/android-geometry-face-actions.png"
tap_accessible Extrudir GeometryExtrude
sleep 2
adb exec-out screencap -p > "$out/android-geometry-extruded.png"
tap_accessible Salvar GeometrySave
wait_log 'geometria=exportada faces=8'
cp "$out/android-logcat.txt" "$out/android-geometry-logcat.txt"

# A long arrangement exceeds the byte-array preview budget. Exercise the studio save through Android input.
adb logcat -c
adb shell am start -S -W -n "$package/$activity" --ez lunet.studio.music true | tee "$out/android-music-launch.txt"
grep -q 'Status: ok' "$out/android-music-launch.txt"
wait_log 'music=pronto'
wait_visible "Música longa do CI" "$out/android-studio-music-layout.xml"
tap_accessible 'Música' PlaySong
wait_log 'music=tocando duration='
duration="$(sed -nE 's/.*music=tocando duration=([0-9]+).*/\1/p' "$out/android-logcat.txt" | tail -n1)"
test "$duration" -ge 180000
adb exec-out screencap -p > "$out/android-studio-music-playing.png"
tap_accessible 'Parar' StopMusic
tap_accessible 'Salvar e voltar'
if ! wait_log 'music=exportado bytes='; then
    adb exec-out screencap -p > "$out/android-studio-music-failure.png"
    exit 1
fi
adb exec-out screencap -p > "$out/android-studio-music-exported.png"
cp "$out/android-logcat.txt" "$out/android-studio-music-logcat.txt"

# The hook seeds the project and opens the keyboard. Android itself delivers the tap and Back.
adb logcat -c
trap 'adb logcat -d > "$out/android-final-logcat.txt" || true' EXIT
adb shell am start -S -W -n "$package/$activity" --ez lunet.e2e true > /dev/null

wait_log 'editor=pronto'
ide_pid=$(adb shell pidof "$package" | tr -d '\r')
test -n "$ide_pid"
tap_accessible Rodar
wait_log 'quadros=[1-9]'
preview_pid=$(adb shell pidof "$package:preview" | tr -d '\r')
test -n "$preview_pid"
test "$preview_pid" != "$ide_pid"
# Preview hang regression: while Update is hung, Back must end that preview and leave the editor in the original process.
wait_log 'LUNET_G6_UPDATE_BLOQUEADO'
adb shell input keyevent KEYCODE_BACK
wait_log 'preview=recuperado'
grep -q 'LunetPreview.*não respondeu ao comando de saída' "$out/android-logcat.txt"
cp "$out/android-logcat.txt" "$out/android-preview-crash-logcat.txt"
test "$(adb shell pidof "$package" | tr -d '\r')" = "$ide_pid"

# Reopen the same game and exercise the Android Back key on the new preview.
adb logcat -c
tap_accessible Rodar
wait_log 'quadros=[1-9]'
adb shell screencap -p /sdcard/shell-game.png
adb pull /sdcard/shell-game.png "$out/android-shell-game.png"
adb shell input keyevent KEYCODE_BACK
wait_log 'preview=cheio retorno=editor'
wait_log 'barra=visivel ime=on texto={'
test "$(adb shell pidof "$package" | tr -d '\r')" = "$ide_pid"
adb shell screencap -p /sdcard/shell-keyboard.png
adb pull /sdcard/shell-keyboard.png "$out/android-shell-keyboard.png"
adb shell dumpsys input_method | grep -E 'mInputShown|mIsInputViewShown' > "$out/android-ime.txt" || true
grep 'lunet-e2e' "$out/android-preview-crash-logcat.txt" "$out/android-logcat.txt"
adb shell am force-stop "$package"
echo "Lunet: Rodar abriu o preview, a IDE sobreviveu à saída do processo e o segundo Rodar voltou ao arquivo com Voltar."


# Run a regular C# project through the runtime Vulkan surface and return to the same IDE.
adb logcat -c
adb shell am start -W -n "$package/$activity" --ez lunet.wgpu.runtime true >/dev/null
wait_log 'vulkan=editor-pronto'
tap_accessible Rodar
if ! wait_log 'runtime_presented size=' LunetGraphics; then
    adb exec-out screencap -p > "$out/android-wgpu-runtime-failure.png"
    exit 1
fi
adb exec-out screencap -p > "$out/android-wgpu-runtime.png"
wait_log 'runtime_manifest 960x540 75Hz'
wait_log 'runtime_compute values=6,2,10,18'
cp "$out/android-logcat.txt" "$out/android-wgpu-runtime-logcat.txt"
adb shell input keyevent KEYCODE_BACK
sleep 1
adb shell pidof "$package" | grep -q '[0-9]'
adb shell am force-stop "$package"

# Select an ordinary shared folder through the Android picker, then check the provider files and restart Lunet.
adb logcat -c
adb shell mkdir -p /sdcard/Documents/LunetCi
adb shell am start -W -n "$package/$activity" --ez lunet.saf true >/dev/null
tap_accessible 'USE THIS FOLDER' ':id/action_menu_select'
tap_accessible Allow 'android:id/button1'
wait_log 'saf=gravado rascunho=preparado'
adb shell cat /sdcard/Documents/LunetCi/ProjetoSaf/Game.cs | grep -qF '// lunet-e2e salvamento direto'
cp "$out/android-logcat.txt" "$out/android-saf-logcat.txt"
adb shell am force-stop "$package"
adb logcat -c
adb shell am start -W -n "$package/$activity" --ez lunet.saf.verify true >/dev/null
wait_log 'saf=permissao-persistida rascunho=recuperado'
adb shell cat /sdcard/Documents/LunetCi/ProjetoSaf/Game.cs | grep -qF '// lunet-e2e rascunho'
adb shell am force-stop "$package"

# Existing SAF project, open tabs and real Android taps for cancel/create.
adb logcat -c
adb shell am start -W -n "$package/$activity" --ez lunet.files.ux true >/dev/null
wait_log 'filesux=pronto'
tap_accessible 'Novo arquivo C#' ExplorerNewFile
sleep 1
adb exec-out screencap -p > "$out/android-file-create.png"
tap_accessible Cancelar ExplorerCancelCreate
tap_accessible 'Novo arquivo C#' ExplorerNewFile
tap_accessible 'Nome do novo arquivo ou pasta' ExplorerCreateName
adb shell input text Player
tap_accessible Criar ExplorerConfirmCreate
sleep 3
adb shell input keyevent KEYCODE_BACK
adb shell uiautomator dump /sdcard/lunet-files.xml >/dev/null
adb exec-out cat /sdcard/lunet-files.xml > "$out/android-file-tabs.xml"
grep -q 'Player.cs' "$out/android-file-tabs.xml"
adb shell cat /sdcard/Documents/LunetCi/ProjetoSaf/ExistingTab.cs | grep -qF '// edição do emulador'
adb shell cat /sdcard/Documents/LunetCi/ProjetoSaf/Player.cs | grep -qF 'class Player'
adb exec-out screencap -p > "$out/android-file-tabs.png"
adb shell pidof "$package" | grep -q '[0-9]'
adb shell am force-stop "$package"

# Long chat, local provider, switching games and cancelling while the first game still owns the run.
adb logcat -c
adb shell am start -W -n "$package/$activity" --ez lunet.ai.stability true >/dev/null
wait_log 'ai=preservada turnos=218'
cp "$out/android-logcat.txt" "$out/android-ai-logcat.txt"
adb shell dumpsys meminfo "$package" > "$out/android-ai-memory.txt"

# The same session opens the sample through the IDE command used by Rodar.
wait_log 'quadros=[1-9]'
adb exec-out screencap -p > "$out/android-random-preview.png"
adb shell input keyevent KEYCODE_BACK
sleep 1
adb exec-out screencap -p > "$out/android-random-editor.png"
adb shell pidof "$package" | grep -q '[0-9]'
