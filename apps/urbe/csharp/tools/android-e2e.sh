#!/usr/bin/env bash
# Android UI journey on the CI emulator (urbe-checks.yml → android-runtime-smoke), run from the repository root.
# The emulator build (URBE_EMULATOR) opens the example vault copied (run-as) into the app's private files and accepts
# "--es urbe.open <file> --ez urbe.play true". It leaves screenshots, a screen recording and the logcat in $OUT.
# Emulator evidence does not imply execution on a physical device.
set -u
PKG=app.urbe.nativepreview
OUT=apps/urbe/csharp/artifacts/android-smoke
mkdir -p "$OUT"
shot() { adb exec-out screencap -p > "$OUT/$1.png"; }
# the screen as the accessibility tree sees it (Avalonia exposes its texts and names)
screen() {
  adb shell rm -f /sdcard/ui.xml &&
    adb shell uiautomator dump /sdcard/ui.xml > /dev/null 2>&1 &&
    adb exec-out cat /sdcard/ui.xml
}
# the emulator's own launcher sometimes stops answering right after boot and its system dialog covers the app (the app
# logs no error). The check retries for a while; a dialog about another app is closed ("Close app" closes that app, the
# launcher, never the Urbe), one about the Urbe is a real failure.
expect() {
  local i
  for i in $(seq 1 20); do
    screen > "$OUT/$2.xml"
    grep -q "$1" "$OUT/$2.xml" && return 0
    if grep -q "isn't responding" "$OUT/$2.xml"; then
      grep -q "Urbe[^\"]*isn't responding" "$OUT/$2.xml" && break
      echo "a system dialog of another app covers the Urbe (attempt $i): $(grep -o 'text="[^"]*responding"' "$OUT/$2.xml" | head -1)"
      tap_text "Close app" || tap_text "Wait"
    fi
    sleep 2
  done
  echo "::error::'$1' not on screen at $2"; shot "$2"; adb logcat -d -v threadtime > "$OUT/logcat.txt"; exit 1
}
tap_text() {
  local b; b=$(screen | grep -o "text=\"$1\"[^>]*bounds=\"[^\"]*\"" | head -1 | grep -o 'bounds="[^"]*"' | tr -dc '0-9,[]' | tr '[]' ' ')
  [ -n "$b" ] && set -- $(echo "$b" | tr ',' ' ') && adb shell input tap $(( ($1 + $3) / 2 )) $(( ($2 + $4) / 2 ))
}
alive() { adb shell pidof "$PKG" > /dev/null || { echo "::error::$PKG is not running after: $1"; adb logcat -d -v threadtime > "$OUT/logcat.txt"; exit 1; }; }

adb install -r "$(find apps/urbe/csharp/artifacts/emulator -name '*-Signed.apk' | head -1)" || exit 1
# into the app's own files (the debuggable emulator build allows run-as): the app reads it like any folder
adb push apps/urbe/csharp/tests/fixtures/e2e-vault /data/local/tmp/ > /dev/null || exit 1
adb shell chmod -R a+rX /data/local/tmp/e2e-vault
adb shell run-as "$PKG" mkdir -p files
adb shell run-as "$PKG" cp -r /data/local/tmp/e2e-vault files/ || exit 1
adb logcat -c

# 1. opening: the example vault's notes
adb shell monkey -p "$PKG" -c android.intent.category.LAUNCHER 1 > /dev/null
sleep 12
adb logcat -d -v threadtime > "$OUT/startup-logcat.txt"
alive "launch"
grep "urbe-e2e" "$OUT/startup-logcat.txt"
grep -q "urbe-e2e.*vault de exemplo: [1-9]" "$OUT/startup-logcat.txt" || { echo "::error::the example vault did not reach the app"; shot 01-notas; exit 1; }
expect "Roteiro" 01-notas
shot 01-notas
tap_text "Entendi"   # the first-use tip
sleep 1

# 2. the video publication opens in the Estúdio (not as JSON) and plays — recorded
adb shell screenrecord --time-limit 24 /sdcard/urbe-video.mp4 &
REC=$!
sleep 1
# its own action: an intent equal to the task's MAIN/LAUNCHER (extras do not count) only brings the task forward
ACTIVITY=$(adb shell cmd package resolve-activity --brief -c android.intent.category.LAUNCHER "$PKG" | tail -1 | tr -d '\r')
adb shell am start --activity-single-top -n "$ACTIVITY" -a app.urbe.e2e.OPEN \
  --es urbe.open "Publicações/Demo.publication.json" --ez urbe.play true
# screenshots first: an accessibility dump takes seconds and the video lasts 12
sleep 3
shot 02-estudio
adb shell input swipe 540 1700 540 900 300
sleep 1
shot 03-video-tocando
sleep 4
shot 04-video-cena-2
expect "Prévia do vídeo" 04-estudio
adb shell input swipe 540 1700 540 900 400
sleep 3
shot 05-cenas
wait $REC
adb pull /sdcard/urbe-video.mp4 "$OUT/estudio-video.mp4" > /dev/null
alive "video playback"

# 3. back to the notes and resume from Home (lifecycle)
adb shell input keyevent KEYCODE_BACK
sleep 2
adb shell input keyevent KEYCODE_HOME
sleep 2
adb shell monkey -p "$PKG" -c android.intent.category.LAUNCHER 1 > /dev/null
sleep 5
alive "resume"
shot 06-retomado

# 4. Android IME in the real note editor (not covered by video playback).
# Operate only on the throwaway example vault, after taking all video captures.
ime_failure() {
  echo "::error::Android editor/IME: $*"
  shot 07-ime-failure
  adb logcat -d -v threadtime > "$OUT/logcat.txt"
  exit 1
}
note_point() {
  python3 - "$1" "$2" "$3" <<'PY'
import re
import sys
import xml.etree.ElementTree as ET

path, title, needle = sys.argv[1:]
# The explorer also has a TextBlock with the stem. Anchor the current title to the rename button.
in_title = False
in_editor = False
for node in ET.parse(path).iter("node"):
    values = (node.get("text", ""), node.get("content-desc", ""))
    if node.get("class") == "Button" and values[0].startswith(title + " — ") and "Toque para renomear" in values[0]:
        in_title = True
    if in_title and values[0] == title and node.get("class") == "TextBlock":
        in_editor = True
        continue
    if not in_editor:
        continue
    if not any(needle in value for value in values):
        continue
    numbers = [int(v) for v in re.findall(r"-?\d+", node.get("bounds", ""))]
    if len(numbers) != 4:
        continue
    left, top, right, bottom = numbers
    if left >= 0 and top >= 0 and right > left and bottom > top:
        print(left + (right - left) // 4, top + (bottom - top) // 4)
        break
else:
    sys.exit(1)
PY
}
wait_ime() {
  local visible="$1" i
  for i in $(seq 1 12); do
    adb shell dumpsys input_method > "$OUT/ime-state-$visible.txt"
    if grep -Eq "mInputShown=$visible([[:space:]]|$)" "$OUT/ime-state-$visible.txt"; then
      return 0
    fi
    sleep 1
  done
  return 1
}
# Wait for the system state AND an idle accessibility snapshot before pixels.
# The input service can report shown before the keyboard frame is composited.
capture_ime() {
  local visible="$1" name="$2"
  wait_ime "$visible" &&
    screen > "$OUT/$name.xml" &&
    shot "$name" &&
    wait_ime "$visible"
}
note='Roteiro/Abertura.md'
body='O Urbe transforma notas em vídeos de motion graphics editáveis.'
marker='EcoImeProbe731'
adb shell am start --activity-single-top -n "$ACTIVITY" -a app.urbe.e2e.OPEN --es urbe.open "$note" >/dev/null || ime_failure "não abriu a nota"
expect "Toque para renomear" 07-nota-original
point=$(note_point "$OUT/07-nota-original.xml" "Abertura" "$body") || ime_failure "bloco não encontrado no editor"
# Safe split: note_point emits exactly two integer coordinates.
read -r x y <<< "$point"
adb shell input tap "$x" "$y" || ime_failure "toque no editor falhou"
capture_ime true 07-ime-aberto || ime_failure "captura do teclado aberto não confirmada"
adb shell input keyevent KEYCODE_MOVE_END || ime_failure "não posicionou o cursor"
adb shell input text "$marker" || ime_failure "digitação de teste falhou"
adb shell input keyevent KEYCODE_BACK || ime_failure "não conseguiu fechar teclado"
capture_ime false 08-ime-fechado || ime_failure "captura do teclado fechado não confirmada"
python3 - "$OUT/07-ime-aberto.xml" "$OUT/08-ime-fechado.xml" > "$OUT/08-toolbar-bounds.txt" <<'PY'
import re
import sys
import xml.etree.ElementTree as ET

def finish_button_bottom(path):
    buttons = [n for n in ET.parse(path).iter("node")
               if n.get("content-desc") == "Concluir edição"]
    if len(buttons) != 1:
        sys.exit("Botão Concluir edição ausente ou ambíguo")
    numbers = [int(v) for v in re.findall(r"-?\d+", buttons[0].get("bounds", ""))]
    if len(numbers) != 4 or numbers[3] <= numbers[1]:
        sys.exit("Geometria inválida da barra de edição")
    return numbers[3]

opened, closed = map(finish_button_bottom, sys.argv[1:])
print(f"bottom_open={opened}\nbottom_closed={closed}")
if not 0 < opened < closed:
    sys.exit("A barra de edição não subiu ao abrir o teclado")
PY
[ "$?" -eq 0 ] || ime_failure "posição da barra de edição não confirmada"
for i in $(seq 1 12); do
  adb shell run-as "$PKG" cat "files/e2e-vault/$note" > "$OUT/09-nota-editada.md"
  grep -Fq "$marker" "$OUT/09-nota-editada.md" && break
  sleep 1
done
grep -Fq "$marker" "$OUT/09-nota-editada.md" || ime_failure "texto não persistiu no arquivo"
pid() { adb shell pidof "$PKG" | tr -d '\r'; }
old_pid=$(pid)
[ -n "$old_pid" ] || ime_failure "não identificou o processo original"
adb shell am force-stop "$PKG" || ime_failure "force-stop falhou"
for i in $(seq 1 10); do
  [ -z "$(pid)" ] && break
  sleep 1
done
[ -z "$(pid)" ] || ime_failure "o processo anterior não encerrou"
adb shell monkey -p "$PKG" -c android.intent.category.LAUNCHER 1 >/dev/null || ime_failure "reinício falhou"
new_pid=
for i in $(seq 1 10); do
  new_pid=$(pid)
  [ -n "$new_pid" ] && [ "$new_pid" != "$old_pid" ] && break
  sleep 1
done
[ -n "$new_pid" ] && [ "$new_pid" != "$old_pid" ] || ime_failure "o processo não mudou no reinício"
printf '%s\n%s\n' "$old_pid" "$new_pid" > "$OUT/09-pids.txt"
adb shell am start --activity-single-top -n "$ACTIVITY" -a app.urbe.e2e.OPEN --es urbe.open "$note" >/dev/null || ime_failure "reabertura falhou"
reopened=false
for i in $(seq 1 12); do
  if screen > "$OUT/09-nota-reaberta.xml" &&
    note_point "$OUT/09-nota-reaberta.xml" "Abertura" "$marker" >/dev/null; then
    reopened=true
    break
  fi
  sleep 1
done
[ "$reopened" = true ] || ime_failure "marcador não apareceu no editor reaberto"
shot 09-nota-reaberta

adb logcat -d -v threadtime > "$OUT/logcat.txt"
if grep -E 'FATAL EXCEPTION|Fatal signal|ANR in app.urbe' "$OUT/logcat.txt"; then exit 1; fi
echo "Android journey passed: $(ls "$OUT" | tr '\n' ' ')"
