#!/usr/bin/env bash
# Android UI journey on the CI emulator (urbe-checks.yml → android-runtime-smoke), run from the repository root.
# The emulator build (URBE_EMULATOR) opens the example vault copied (run-as) into the app's private files and accepts
# "--es urbe.open <file> --ez urbe.play true". It leaves screenshots, a screen recording and the logcat in $OUT.
# Emulator evidence does not imply execution on a physical device.
#
# After that journey, an in-place update phase (P60-A3 / U1-G) builds the preview at tag
# urbe-csharp-v2.0.0-beta.72 (c817e97c3, which already has the e2e-vault hook), installs it,
# types EcoImeProbe731 with the same keyboard steps, then `adb install -r` the PR apk.
# URBE_E2E_UPDATE_UNINSTALL=1 uninstalls between those two builds; the data check must then fail.
# URBE_E2E_PARSE_CHECK=1 runs only the local parsers and exits before adb.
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

# Previous preview pinned to the published beta.72 commit. The tag is fetched at depth 1; a moved tag fails the run.
PREVIOUS_TAG=urbe-csharp-v2.0.0-beta.72
PREVIOUS_COMMIT=c817e97c3adef9da1fd811fde3016435f9395389
PREVIOUS_VERSION_NAME=2.0.0-beta.72-anterior
UPDATE_MARKER=EcoImeProbe731
UPDATE_NOTE='Roteiro/Abertura.md'
UPDATE_BODY='O Urbe transforma notas em vídeos de motion graphics editáveis.'

update_fail() {
  echo "::error::in-place update: $*"
  shot "update-failure" || true
  adb logcat -d -v threadtime > "$OUT/update-failure-logcat.txt" || true
  exit 1
}

pkg_version_code() {
  tr -d '\r' < "$1" | sed -n 's/^[[:space:]]*versionCode=\([0-9][0-9]*\).*/\1/p' | head -n 1
}

pkg_field() {
  local file="$1" key="$2"
  tr -d '\r' < "$file" | sed -n "s/^[[:space:]]*${key}=//p" | head -n 1 | sed 's/[[:space:]]*$//'
}

# 0 = vault bytes match, 10 = they differ, 2 = the before snapshot had no vault files.
compare_vault_hashes() {
  local before="$1" after="$2" b a
  b=$(grep '  files/e2e-vault/' "$before" | sort || true)
  a=$(grep '  files/e2e-vault/' "$after" | sort || true)
  if [ -z "$b" ]; then
    return 2
  fi
  if [ "$b" = "$a" ]; then
    return 0
  fi
  return 10
}

# Maps a hash result and marker flag to the attempt status: 0 preserved, 10 data check failed, 1 broken snapshot.
retention_code() {
  local hashes="$1" marker="$2"
  if [ "$hashes" -eq 2 ]; then
    return 1
  fi
  if [ "$marker" -ne 1 ] || [ "$hashes" -ne 0 ]; then
    return 10
  fi
  return 0
}

assert_package_times() {
  local label="$1" mode="$2"
  local before after code_b code_a name_b name_a first_b first_a last_b last_a
  before="$OUT/update-${label}-dumpsys-before.txt"
  after="$OUT/update-${label}-dumpsys-after.txt"
  code_b=$(pkg_version_code "$before")
  code_a=$(pkg_version_code "$after")
  name_b=$(pkg_field "$before" versionName)
  name_a=$(pkg_field "$after" versionName)
  first_b=$(pkg_field "$before" firstInstallTime)
  first_a=$(pkg_field "$after" firstInstallTime)
  last_b=$(pkg_field "$before" lastUpdateTime)
  last_a=$(pkg_field "$after" lastUpdateTime)
  {
    echo "mode=$mode"
    echo "versionCode_before=$code_b"
    echo "versionCode_after=$code_a"
    echo "versionName_before=$name_b"
    echo "versionName_after=$name_a"
    echo "firstInstallTime_before=$first_b"
    echo "firstInstallTime_after=$first_a"
    echo "lastUpdateTime_before=$last_b"
    echo "lastUpdateTime_after=$last_a"
  } | tee "$OUT/update-${label}-package.txt"
  [ -n "$code_b" ] && [ -n "$code_a" ] && [ -n "$name_b" ] && [ -n "$name_a" ] || return 1
  [ -n "$first_b" ] && [ -n "$first_a" ] && [ -n "$last_b" ] && [ -n "$last_a" ] || return 1
  if [ "$mode" = "uninstall" ]; then
    [ "$first_b" != "$first_a" ] || return 1
    return 0
  fi
  [ "$first_b" = "$first_a" ] || return 1
  [ "$last_b" != "$last_a" ] || return 1
  {
    if [ "$code_b" = "$code_a" ]; then
      echo "versionCode equal ($code_b). The preview csproj fixes ApplicationVersion at 1 and this script does not edit it. -p:ApplicationVersion=2 is not applied to the PR apk: that apk is the one urbe-checks already published. Replacement is firstInstallTime unchanged and lastUpdateTime changed."
    else
      echo "versionCode changed: $code_b -> $code_a"
    fi
    if [ "$name_b" = "$name_a" ]; then
      echo "versionName equal ($name_b). The previous publish requested ApplicationDisplayVersion=$PREVIOUS_VERSION_NAME."
    else
      echo "versionName changed: $name_b -> $name_a"
    fi
  } | tee "$OUT/update-${label}-version-note.txt"
  return 0
}

parse_self_check() {
  local saved_out tmp status
  saved_out="$OUT"
  tmp=$(mktemp -d)
  OUT="$tmp"
  write_dump() {
    local dest="$1" code="$2" name="$3" first="$4" last="$5"
    cat > "$dest" <<EOF
    versionCode=${code} minSdk=24 targetSdk=35
    versionCodeMajor=0
    versionName=${name}
    firstInstallTime=${first}
    lastUpdateTime=${last}
EOF
  }
  write_dump "$OUT/update-preserve-dumpsys-before.txt" 1 "2.0.0-beta.72-anterior" "2026-12-14 15:00:00" "2026-12-14 15:00:00"
  write_dump "$OUT/update-preserve-dumpsys-after.txt" 1 "2.0.0-beta.72-previa" "2026-12-14 15:00:00" "2026-12-14 15:04:00"
  [ "$(pkg_version_code "$OUT/update-preserve-dumpsys-before.txt")" = "1" ] || { echo "self-check: versionCode parser" >&2; OUT="$saved_out"; return 1; }
  assert_package_times preserve preserve || { echo "self-check: preserve times" >&2; OUT="$saved_out"; return 1; }
  grep -q "versionCode equal" "$OUT/update-preserve-version-note.txt" || { echo "self-check: versionCode note" >&2; OUT="$saved_out"; return 1; }
  grep -q "versionName changed" "$OUT/update-preserve-version-note.txt" || { echo "self-check: versionName note" >&2; OUT="$saved_out"; return 1; }
  write_dump "$OUT/update-same-dumpsys-before.txt" 1 "same" "2026-12-14 15:00:00" "2026-12-14 15:00:00"
  write_dump "$OUT/update-same-dumpsys-after.txt" 1 "same" "2026-12-14 15:00:00" "2026-12-14 15:00:00"
  assert_package_times same preserve
  status=$?
  [ "$status" -eq 1 ] || { echo "self-check: equal lastUpdateTime must fail, got $status" >&2; OUT="$saved_out"; return 1; }
  write_dump "$OUT/update-uninstall-dumpsys-before.txt" 1 "old" "2026-12-14 15:00:00" "2026-12-14 15:00:00"
  write_dump "$OUT/update-uninstall-dumpsys-after.txt" 1 "new" "2026-12-14 15:00:00" "2026-12-14 15:05:00"
  assert_package_times uninstall uninstall
  status=$?
  [ "$status" -eq 1 ] || { echo "self-check: uninstall with the same firstInstallTime must fail, got $status" >&2; OUT="$saved_out"; return 1; }
  write_dump "$OUT/update-fresh-dumpsys-before.txt" 1 "old" "2026-12-14 15:00:00" "2026-12-14 15:00:00"
  write_dump "$OUT/update-fresh-dumpsys-after.txt" 1 "new" "2026-12-14 15:09:00" "2026-12-14 15:09:00"
  assert_package_times fresh uninstall || { echo "self-check: fresh install times" >&2; OUT="$saved_out"; return 1; }
  printf 'aaa  files/e2e-vault/Roteiro/Abertura.md\n' > "$tmp/before.txt"
  printf 'aaa  files/e2e-vault/Roteiro/Abertura.md\n' > "$tmp/after.txt"
  compare_vault_hashes "$tmp/before.txt" "$tmp/after.txt"
  status=$?
  [ "$status" -eq 0 ] || { echo "self-check: equal vault hashes, got $status" >&2; OUT="$saved_out"; return 1; }
  printf 'bbb  files/e2e-vault/Roteiro/Abertura.md\n' > "$tmp/after.txt"
  compare_vault_hashes "$tmp/before.txt" "$tmp/after.txt"
  status=$?
  [ "$status" -eq 10 ] || { echo "self-check: changed vault hash, got $status" >&2; OUT="$saved_out"; return 1; }
  : > "$tmp/after.txt"
  compare_vault_hashes "$tmp/before.txt" "$tmp/after.txt"
  status=$?
  [ "$status" -eq 10 ] || { echo "self-check: wiped vault, got $status" >&2; OUT="$saved_out"; return 1; }
  : > "$tmp/before.txt"
  compare_vault_hashes "$tmp/before.txt" "$tmp/after.txt"
  status=$?
  [ "$status" -eq 2 ] || { echo "self-check: empty snapshot, got $status" >&2; OUT="$saved_out"; return 1; }
  retention_code 0 1
  status=$?
  [ "$status" -eq 0 ] || { echo "self-check: retention preserved, got $status" >&2; OUT="$saved_out"; return 1; }
  retention_code 10 0
  status=$?
  [ "$status" -eq 10 ] || { echo "self-check: retention wiped, got $status" >&2; OUT="$saved_out"; return 1; }
  retention_code 0 0
  status=$?
  [ "$status" -eq 10 ] || { echo "self-check: marker missing, got $status" >&2; OUT="$saved_out"; return 1; }
  retention_code 2 1
  status=$?
  [ "$status" -eq 1 ] || { echo "self-check: broken snapshot, got $status" >&2; OUT="$saved_out"; return 1; }
  OUT="$saved_out"
  rm -rf "$tmp"
  return 0
}

if [ "${URBE_E2E_PARSE_CHECK:-}" = "1" ]; then
  parse_self_check || exit 1
  echo "parse self-check passed"
  exit 0
fi

PR_APK=$(find apps/urbe/csharp/artifacts/emulator -name '*-Signed.apk' | head -n 1)
[ -n "${PR_APK:-}" ] || { echo "::error::emulator apk not found"; exit 1; }
adb install -r "$PR_APK" || exit 1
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
in_editor = False
for node in ET.parse(path).iter("node"):
    values = (node.get("text", ""), node.get("content-desc", ""))
    if values[0] == title and node.get("class") == "TextBlock":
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
point=$(note_point "$OUT/07-nota-original.xml" "Abertura.md" "$body") || ime_failure "bloco não encontrado no editor"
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
    note_point "$OUT/09-nota-reaberta.xml" "Abertura.md" "$marker" >/dev/null; then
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

cleanup_previous_worktree() {
  if [ -n "${PREVIOUS_WORKTREE:-}" ] && [ -d "${PREVIOUS_WORKTREE}" ]; then
    git worktree remove --force "$PREVIOUS_WORKTREE" >/dev/null 2>&1 || rm -rf "$PREVIOUS_WORKTREE"
  fi
  git worktree prune >/dev/null 2>&1 || true
  PREVIOUS_WORKTREE=""
}

build_previous_preview() {
  local wt out pub got
  command -v git >/dev/null || update_fail "git is not available"
  command -v dotnet >/dev/null || update_fail "dotnet is not available"
  command -v timeout >/dev/null || update_fail "timeout is not available"
  echo "update-phase: $(date -u +%Y-%m-%dT%H:%M:%SZ) git fetch --depth=1 $PREVIOUS_TAG"
  if ! git fetch --depth=1 origin "refs/tags/${PREVIOUS_TAG}:refs/tags/${PREVIOUS_TAG}"; then
    echo "update-phase: tag fetch failed; fetching pinned commit $PREVIOUS_COMMIT"
    git fetch --depth=1 origin "$PREVIOUS_COMMIT" || update_fail "could not fetch $PREVIOUS_TAG or $PREVIOUS_COMMIT"
  fi
  if git rev-parse -q --verify "refs/tags/${PREVIOUS_TAG}^{commit}" >/dev/null; then
    got=$(git rev-parse "${PREVIOUS_TAG}^{commit}")
    [ "$got" = "$PREVIOUS_COMMIT" ] || update_fail "tag $PREVIOUS_TAG is $got, expected $PREVIOUS_COMMIT"
  fi
  git cat-file -e "${PREVIOUS_COMMIT}^{commit}" || update_fail "commit $PREVIOUS_COMMIT is not in this clone"
  wt=$(mktemp -d /tmp/urbe-e2e-previous.XXXXXX)
  rmdir "$wt"
  PREVIOUS_WORKTREE="$wt"
  trap cleanup_previous_worktree EXIT
  git worktree add --detach "$wt" "$PREVIOUS_COMMIT" || update_fail "could not add a worktree for $PREVIOUS_COMMIT"
  out=/tmp/urbe-e2e-previous-apk
  rm -rf "$out"
  mkdir -p "$out"
  echo "update-phase: $(date -u +%Y-%m-%dT%H:%M:%SZ) publish previous preview (ApplicationDisplayVersion=$PREVIOUS_VERSION_NAME, ApplicationVersion stays 1)"
  [ -n "$PREVIOUS_VERSION_NAME" ] || update_fail "previous version name is empty"
  export PREV_WT="$wt" PREV_OUT="$out" PREV_VERSION_NAME="$PREVIOUS_VERSION_NAME"
  # shellcheck disable=SC2016 # the child shell expands PREV_WT, PREV_OUT and PREV_VERSION_NAME
  timeout 15m bash -c '
    cd "$PREV_WT/apps/urbe/csharp" || exit 1
    export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 NUGET_XMLDOC_MODE=skip
    exec dotnet publish src/Urbe.Android/Urbe.Android.csproj \
      -c Debug \
      -p:UrbeEmulatorBuild=true \
      -p:EmbedAssembliesIntoApk=true \
      -p:ApplicationDisplayVersion="$PREV_VERSION_NAME" \
      -o "$PREV_OUT" \
      --verbosity minimal
  ' 2>&1 | tee "$OUT/update-previous-publish.log"
  pub=${PIPESTATUS[0]}
  cleanup_previous_worktree
  if [ "$pub" -eq 124 ]; then
    update_fail "previous preview publish exceeded 15 minutes"
  fi
  if [ "$pub" -ne 0 ]; then
    update_fail "previous preview publish exited $pub"
  fi
  PREV_APK=$(find "$out" -name '*-Signed.apk' -type f | head -n 1)
  [ -n "${PREV_APK:-}" ] || update_fail "previous preview apk was not produced"
  sha256sum "$PREV_APK" "$PR_APK" | tee "$OUT/update-apk.sha256"
  echo "update-phase: $(date -u +%Y-%m-%dT%H:%M:%SZ) previous apk ready"
}

copy_sample_vault() {
  local i
  adb push apps/urbe/csharp/tests/fixtures/e2e-vault /data/local/tmp/e2e-vault >/dev/null || return 1
  adb shell chmod -R a+rX /data/local/tmp/e2e-vault || return 1
  for i in 1 2 3 4 5 6 7 8 9 10; do
    if adb shell run-as "$PKG" mkdir -p files && adb shell run-as "$PKG" cp -r /data/local/tmp/e2e-vault files/; then
      return 0
    fi
    sleep 1
  done
  return 1
}

snapshot_files() {
  local tag="$1" list names rel tmp sum
  list="$OUT/update-${tag}-files.txt"
  names="$OUT/update-${tag}-filelist.txt"
  : > "$list"
  : > "$names"
  adb shell run-as "$PKG" find files -type f 2>/dev/null | tr -d '\r' | sort > "$names" || true
  while IFS= read -r rel; do
    [ -n "$rel" ] || continue
    case "$rel" in
      files/*) ;;
      *) echo "update-phase: unexpected path $rel" >&2; return 1 ;;
    esac
    tmp=$(mktemp)
    if ! adb exec-out run-as "$PKG" cat "$rel" > "$tmp" 2>/dev/null; then
      if ! adb shell run-as "$PKG" cat "$rel" > "$tmp"; then
        rm -f "$tmp"
        echo "update-phase: failed to read $rel" >&2
        return 1
      fi
    fi
    sum=$(sha256sum "$tmp" | awk '{print $1}')
    rm -f "$tmp"
    printf '%s  %s\n' "$sum" "$rel" >> "$list"
  done < "$names"
  return 0
}

dump_package() {
  local dest="$1" i
  for i in 1 2 3 4 5; do
    adb shell dumpsys package "$PKG" > "$dest" || true
    if [ -n "$(pkg_version_code "$dest")" ]; then
      return 0
    fi
    sleep 1
  done
  return 1
}

marker_on_disk() {
  local dest="$1"
  : > "$dest"
  adb shell run-as "$PKG" cat "files/e2e-vault/$UPDATE_NOTE" > "$dest" 2>/dev/null || true
  grep -Fq "$UPDATE_MARKER" "$dest"
}

# Same keyboard entry as section 4 (open, tap the body, IME, type, dismiss, wait for the file).
# The toolbar geometry and force-stop checks stay in that section, on the PR build.
type_update_marker() {
  local label="$1" activity point x y i
  activity=$(adb shell cmd package resolve-activity --brief -c android.intent.category.LAUNCHER "$PKG" | tail -n 1 | tr -d '\r')
  [ -n "$activity" ] || update_fail "$label: launcher activity not resolved"
  adb logcat -c || true
  adb shell monkey -p "$PKG" -c android.intent.category.LAUNCHER 1 >/dev/null || update_fail "$label: launch failed"
  sleep 12
  adb logcat -d -v threadtime > "$OUT/update-${label}-startup-logcat.txt"
  grep -q "urbe-e2e" "$OUT/update-${label}-startup-logcat.txt" || update_fail "$label: no urbe-e2e log"
  grep -q "urbe-e2e.*vault de exemplo: [1-9]" "$OUT/update-${label}-startup-logcat.txt" || update_fail "$label: example vault did not reach the app"
  expect "Roteiro" "update-${label}-notas"
  shot "update-${label}-notas"
  tap_text "Entendi"
  sleep 1
  adb shell am start --activity-single-top -n "$activity" -a app.urbe.e2e.OPEN --es urbe.open "$UPDATE_NOTE" >/dev/null || update_fail "$label: did not open the note"
  expect "Toque para renomear" "update-${label}-nota"
  point=$(note_point "$OUT/update-${label}-nota.xml" "Abertura.md" "$UPDATE_BODY") || update_fail "$label: editor block not found"
  read -r x y <<< "$point"
  adb shell input tap "$x" "$y" || update_fail "$label: tap failed"
  capture_ime true "update-${label}-ime" || update_fail "$label: keyboard did not open"
  adb shell input keyevent KEYCODE_MOVE_END || update_fail "$label: cursor move failed"
  adb shell input text "$UPDATE_MARKER" || update_fail "$label: typing failed"
  adb shell input keyevent KEYCODE_BACK || update_fail "$label: could not dismiss the keyboard"
  capture_ime false "update-${label}-ime-closed" || update_fail "$label: keyboard did not close"
  for i in 1 2 3 4 5 6 7 8 9 10 11 12; do
    adb shell run-as "$PKG" cat "files/e2e-vault/$UPDATE_NOTE" > "$OUT/update-${label}-note-typed.md"
    grep -Fq "$UPDATE_MARKER" "$OUT/update-${label}-note-typed.md" && return 0
    sleep 1
  done
  update_fail "$label: marker was not saved before the update"
}

reopen_marker_visible() {
  local label="$1" activity i
  activity=$(adb shell cmd package resolve-activity --brief -c android.intent.category.LAUNCHER "$PKG" | tail -n 1 | tr -d '\r')
  [ -n "$activity" ] || return 1
  adb shell monkey -p "$PKG" -c android.intent.category.LAUNCHER 1 >/dev/null || return 1
  sleep 12
  adb shell am start --activity-single-top -n "$activity" -a app.urbe.e2e.OPEN --es urbe.open "$UPDATE_NOTE" >/dev/null || return 1
  for i in 1 2 3 4 5 6 7 8 9 10 11 12; do
    if screen > "$OUT/update-${label}-reopened.xml" && note_point "$OUT/update-${label}-reopened.xml" "Abertura.md" "$UPDATE_MARKER" >/dev/null; then
      shot "update-${label}-reopened"
      return 0
    fi
    sleep 1
  done
  shot "update-${label}-reopened-miss" || true
  return 1
}

run_update_attempt() {
  local label mode marker_ok hashes data
  if [ "${URBE_E2E_UPDATE_UNINSTALL:-}" = "1" ]; then
    label=uninstall
    mode=uninstall
  else
    label=preserve
    mode=preserve
  fi
  echo "update-phase: $(date -u +%Y-%m-%dT%H:%M:%SZ) begin $mode"
  adb uninstall "$PKG" > "$OUT/update-${label}-reset.txt" 2>&1 || true
  if ! adb install "$PREV_APK" > "$OUT/update-${label}-install-previous.txt" 2>&1; then
    echo "update-phase: install of the previous preview failed" >&2
    return 1
  fi
  if ! copy_sample_vault; then
    echo "update-phase: could not copy the sample vault" >&2
    return 1
  fi
  type_update_marker "$label"
  snapshot_files "${label}-before" || return 1
  dump_package "$OUT/update-${label}-dumpsys-before.txt" || return 1
  adb logcat -c || true
  if [ "$mode" = "uninstall" ]; then
    echo "update-phase: URBE_E2E_UPDATE_UNINSTALL=1 — adb uninstall, then adb install of the PR build"
    if ! adb uninstall "$PKG" > "$OUT/update-${label}-uninstall.txt" 2>&1; then
      return 1
    fi
    if ! adb install "$PR_APK" > "$OUT/update-${label}-install-pr.txt" 2>&1; then
      return 1
    fi
  else
    echo "update-phase: adb install -r of the PR build (no uninstall)"
    if ! adb install -r "$PR_APK" > "$OUT/update-${label}-install-pr.txt" 2>&1; then
      echo "update-phase: adb install -r failed" >&2
      return 1
    fi
  fi
  snapshot_files "${label}-after" || return 1
  dump_package "$OUT/update-${label}-dumpsys-after.txt" || return 1
  if ! assert_package_times "$label" "$mode"; then
    echo "update-phase: package times did not match mode $mode" >&2
    return 1
  fi
  if marker_on_disk "$OUT/update-${label}-note-after.md"; then
    marker_ok=1
  else
    marker_ok=0
  fi
  compare_vault_hashes "$OUT/update-${label}-before-files.txt" "$OUT/update-${label}-after-files.txt"
  hashes=$?
  if [ "$marker_ok" -ne 1 ]; then
    REASON=marker_missing_in_file
  elif [ "$hashes" -eq 10 ]; then
    REASON=vault_hash_mismatch
  elif [ "$hashes" -eq 2 ]; then
    REASON=vault_snapshot_empty
  else
    REASON=preserved
  fi
  retention_code "$hashes" "$marker_ok"
  data=$?
  if [ "$data" -eq 0 ] && [ "$mode" = "preserve" ]; then
    if ! reopen_marker_visible "$label"; then
      REASON=marker_missing_in_reopened_note
      data=10
    fi
  fi
  adb logcat -d -v threadtime > "$OUT/update-${label}-logcat.txt" || true
  if grep -E 'FATAL EXCEPTION|Fatal signal|ANR in app.urbe' "$OUT/update-${label}-logcat.txt"; then
    echo "update-phase: fatal exception or ANR" >&2
    return 1
  fi
  if [ "$data" -eq 10 ]; then
    echo "update-phase: data check failed ($REASON)"
    return 10
  fi
  if [ "$data" -ne 0 ]; then
    echo "update-phase: data check could not run (hashes=$hashes marker=$marker_ok)" >&2
    return 1
  fi
  echo "update-phase: data preserved ($REASON)"
  return 0
}

run_inplace_update() {
  local status
  build_previous_preview
  if [ "${URBE_E2E_UPDATE_UNINSTALL:-}" = "1" ]; then
    echo "update-phase: outer URBE_E2E_UPDATE_UNINSTALL=1; the data check is expected to fail and this script then exits 1"
    run_update_attempt
    status=$?
    if [ "$status" -eq 10 ]; then
      {
        echo "mode=URBE_E2E_UPDATE_UNINSTALL=1"
        echo "data_check=failed"
        echo "status=10"
        echo "reason=${REASON:-unknown}"
      } | tee "$OUT/update-discriminator.txt"
      exit 1
    fi
    update_fail "uninstall mode returned $status, expected data-check failure 10"
  fi
  echo "update-phase: preserve path (adb install -r)"
  run_update_attempt
  status=$?
  [ "$status" -eq 0 ] || update_fail "preserve path returned $status"
  echo "update-phase: discriminator — same roteiro with URBE_E2E_UPDATE_UNINSTALL=1"
  URBE_E2E_UPDATE_UNINSTALL=1 run_update_attempt
  status=$?
  if [ "$status" -ne 10 ]; then
    update_fail "discriminator returned $status, expected data-check failure 10"
  fi
  {
    echo "mode=URBE_E2E_UPDATE_UNINSTALL=1"
    echo "data_check=failed"
    echo "status=10"
    echo "reason=${REASON:-unknown}"
    echo "meaning=the same update roteiro with adb uninstall between the previous preview and the PR build failed the marker and vault check"
  } | tee "$OUT/update-discriminator.txt"
  echo "update-phase: $(date -u +%Y-%m-%dT%H:%M:%SZ) discriminator failed the data check, as required"
}

run_inplace_update
echo "Android in-place update passed: $(find "$OUT" -maxdepth 1 -printf '%f ')"
