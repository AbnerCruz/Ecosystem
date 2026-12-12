#!/usr/bin/env bash
# Tables laboratory, Android → Linux (#1107/#1109), on the CI emulator, run from the repository root. Not the smoke, not DEVICE (NN-017).
# A disposable real eco-sync (Kestrel + SQLite, loopback) and a Linux Numa client (tests/eco-sync-numa/TablesAndroidLinuxHarness.cs) create
# a synthetic table with a reference and numbers. The emulator build reaches the server through adb reverse (loopback). On the screen: the
# table arrives, the server goes down, a row is created on the table, the Android process is killed, the app is opened again (the row is
# there and waiting), the server comes back, and the Linux client checks one single arrival with references and totals.
set -u
exec 2>&1
# fd 3 is the job log even inside a function whose output goes to a file (check > file): failures must reach the log
exec 3>&1
# the runner can lose the last lines when the script ends at once: a short pause lets them reach the job log
trap 'c=$?; echo "fim do roteiro: linha $LINENO, código $c" >&3; sleep 3' EXIT
step() { echo "== $*"; }
PKG=app.urbe.nativepreview
OUT=apps/urbe/csharp/artifacts/android-smoke
LAB=/tmp/tables-lab
ROW=Eduarda
mkdir -p "$OUT" "$LAB"
shot() { adb exec-out screencap -p > "$OUT/$1.png"; }
screen() { adb shell uiautomator dump /sdcard/ui.xml > /dev/null 2>&1; adb exec-out cat /sdcard/ui.xml; }
# the job log is the evidence that can be read back (artifacts may not be reachable): what the harness said and what the screen shows
texts() { grep -o '\(text\|content-desc\)="[^"]\+"' "$1" | sort -u | tr '\n' ' ' | cut -c1-3000; echo; }
fail() {
  exec 1>&3
  echo "FALHA: $1"; shot "falha"; screen > "$OUT/falha.xml"; adb logcat -d -v threadtime > "$OUT/logcat.txt"; touch "$LAB/stop"
  echo "--- tela:"; texts "$OUT/falha.xml"
  echo "--- urbe-e2e:"; grep "urbe-e2e" "$OUT/logcat.txt" | tail -20
  echo "--- harness:"; tail -40 "$OUT/harness.log" 2>/dev/null
  echo "--- check:"; cat "$LAB/check.json" 2>/dev/null; echo
  echo "::error::$1"
  exit 1
}
expect() {
  local i
  for i in $(seq 1 ${3:-20}); do
    screen > "$OUT/$2.xml"
    grep -q "$1" "$OUT/$2.xml" && return 0
    if grep -q "isn't responding" "$OUT/$2.xml"; then
      grep -q "Urbe[^\"]*isn't responding" "$OUT/$2.xml" && break
      tap_attr text "Close app" || tap_attr text "Wait"
    fi
    sleep 2
  done
  fail "'$1' not on screen at $2"
}
# taps the first node whose attribute (text or content-desc) is exactly the value
tap_attr() {
  local b; b=$(screen | grep -o "$1=\"$2\"[^>]*bounds=\"[^\"]*\"" | head -1 | grep -o 'bounds="[^"]*"' | tr -dc '0-9,[]' | tr '[]' ' ')
  [ -n "$b" ] && set -- $(echo "$b" | tr ',' ' ') && adb shell input tap $(( ($1 + $3) / 2 )) $(( ($2 + $4) / 2 ))
}
tap_named() { tap_attr content-desc "$1" || tap_attr text "$1"; }
# the keyboard may cover the next field or the button: it is closed only when it is up (BACK with no keyboard would leave the table)
hide_kb() { if adb shell dumpsys input_method | grep -q "mInputShown=true"; then adb shell input keyevent KEYCODE_BACK; sleep 1; fi; }
type_into() { hide_kb; tap_named "$1" || fail "field '$1' not found"; sleep 1; adb shell input text "$2"; sleep 1; }
lab() { touch "$LAB/$1"; local i; for i in $(seq 1 ${2:-60}); do [ -f "$LAB/$1-done" ] && { rm -f "$LAB/$1-done"; return 0; }; sleep 1; done; fail "lab step $1 did not finish"; }
check() { rm -f "$LAB/check.json"; touch "$LAB/check"; local i; for i in $(seq 1 60); do [ -f "$LAB/check.json" ] && { cat "$LAB/check.json"; return 0; }; sleep 1; done; fail "check did not answer"; }
alive() { adb shell pidof "$PKG" > /dev/null || fail "$PKG is not running after: $1"; }

# 0. the disposable server and the Linux client (built here; the emulator waits)
echo "$ROW" > "$LAB/wanted.txt"
# from its own folder: its global.json picks the Microsoft.Testing.Platform runner (the repository root would pick VSTest)
HLOG="$PWD/$OUT/harness.log"
(cd tests/eco-sync-numa && ECO_TABLES_LAB_DIR=$LAB dotnet test --project Ecosystem.Sync.NumaTests.csproj -c Release --filter-method "*Lab_TablesServerAndLinuxClient*" > "$HLOG" 2>&1 &)
for i in $(seq 1 900); do [ -f "$LAB/ready" ] && break; grep -q "error MSB\|error CS\|Unknown switch" "$HLOG" 2>/dev/null && break; sleep 1; done
echo "laboratório pronto em ${i}s"
[ -f "$LAB/ready" ] || fail "the laboratory server did not start (harness.log)"
cp "$LAB/info.json" "$OUT/info.json"; cat "$LAB/info.json"; echo
PORT=$(jq -r .port "$LAB/info.json")
[ "$(jq -r .seed_error "$LAB/info.json")" = "null" ] || fail "the Linux client could not send the table"
adb reverse tcp:$PORT tcp:$PORT || fail "adb reverse"

# 1. a tiny synthetic vault (the emulator build opens files/e2e-vault without the picker)
VAULT=$(mktemp -d)/e2e-vault; mkdir -p "$VAULT"; printf '# Tabelas\n\nLaboratório sintético.\n' > "$VAULT/Tabelas.md"
adb install -r "$(find apps/urbe/csharp/artifacts/emulator -name '*-Signed.apk' | head -1)" || fail "install"
adb push "$VAULT" /data/local/tmp/ > /dev/null && adb shell chmod -R a+rX /data/local/tmp/e2e-vault
adb shell run-as "$PKG" mkdir -p files
adb shell run-as "$PKG" cp -r /data/local/tmp/e2e-vault files/ || fail "vault copy"
adb logcat -c
adb shell monkey -p "$PKG" -c android.intent.category.LAUNCHER 1 > /dev/null
sleep 12
alive "launch"
expect "Tabelas" 01-notas
tap_attr text "Entendi"
sleep 1
ACTIVITY=$(adb shell cmd package resolve-activity --brief -c android.intent.category.LAUNCHER "$PKG" | tail -1 | tr -d '\r')
intent() { adb shell am start --activity-single-top -n "$ACTIVITY" "$@" > /dev/null; }

# 2. sync on (disposable server through loopback), the table arrives from the Linux client
intent --es urbe.sync "http://127.0.0.1:$PORT,space-a,dev-token-a"
sleep 8
adb logcat -d -s urbe-e2e | tail -3
intent --ez urbe.table true
sleep 4
expect "Pessoa" 02-tabela 15
tap_named "Pessoa"; sleep 2
intent --ez urbe.table true   # opening the table also brings what other devices changed
expect "Bruno" 03-linhas-do-linux 30
shot 03-linhas-do-linux
adb logcat -d -s urbe-e2e > "$OUT/e2e-1.txt"

# 3. server down; a row is created on the table
lab server-down
type_into "Novo Nome" "$ROW"
type_into "Novo Equipe" "Azul"
type_into "Novo Horas" "6"
shot 04a-linha-digitada
screen > "$OUT/04a.xml"; echo "--- linha digitada:"; texts "$OUT/04a.xml"
hide_kb
tap_named "Adicionar linha" || fail "no Adicionar linha"
sleep 3
screen > "$OUT/04b.xml"; echo "--- depois de Adicionar linha:"; texts "$OUT/04b.xml"
expect 'text="6"' 04-linha-criada
expect "esperando para ir" 04-esperando 10
shot 04-linha-criada

# 4. the Android process is killed and the app opened again, server still down
PID1=$(adb shell pidof "$PKG" | tr -d '\r')
adb shell am force-stop "$PKG"
sleep 3
adb shell pidof "$PKG" > /dev/null && fail "the process survived force-stop"
adb shell monkey -p "$PKG" -c android.intent.category.LAUNCHER 1 > /dev/null
sleep 12
alive "relaunch"
PID2=$(adb shell pidof "$PKG" | tr -d '\r')
echo "processo antes: $PID1, depois: $PID2" | tee "$OUT/processo.txt"
[ "$PID1" != "$PID2" ] || fail "same process"
step "reaberto: abrir a tabela"
intent --ez urbe.table true
sleep 4
screen > "$OUT/05a.xml"; echo "--- reaberto:"; texts "$OUT/05a.xml"
tap_named "Pessoa"; sleep 2
intent --ez urbe.table true   # as in step 2: the table chosen on screen is shown again by the intent
sleep 4
screen > "$OUT/05b.xml"; echo "--- reaberto, Pessoa:"; texts "$OUT/05b.xml"
step "reaberto: procurar a linha"
expect 'text="6"' 05-reaberto
expect "esperando para ir" 05-reaberto-esperando 10
shot 05-reaberto
adb logcat -d -s urbe-e2e | tail -3
# the server is down, so the Linux client cannot have the row yet (the single arrival is counted on the server after it comes back)
check > "$OUT/check-offline.json"; cat "$OUT/check-offline.json"; echo
[ "$(jq -r .wanted_found "$OUT/check-offline.json")" = "false" ] || fail "Linux had the row while the server was down?"

# 5. the server comes back; the app sends by itself (its retry); the Linux client checks one single arrival
lab server-up
for i in $(seq 1 30); do
  check > "$OUT/check-online.json"
  [ "$(jq -r .wanted_found "$OUT/check-online.json")" = "true" ] && break
  sleep 10
done
cat "$OUT/check-online.json"; echo
# the row must have left by itself (the app's own retry): nothing on the screen was touched since the server came back
BYITSELF=$(jq -r .wanted_found "$OUT/check-online.json")
echo "chegou sozinha, sem tocar no app: $BYITSELF (depois de ${i}0 s no máximo)"
intent --ez urbe.table true; sleep 3   # the hook logs what Sincronização says now
adb logcat -d -s urbe-e2e | tail -6
[ "$BYITSELF" = "true" ] || fail "the row did not leave by itself after the server came back"
shot 06-enviado
sleep 30
check > "$OUT/check-final.json"; cat "$OUT/check-final.json"; echo
J="$OUT/check-final.json"
[ "$(jq -r .wanted_found $J)" = "true" ] || fail "the row never reached Linux"
[ "$(jq -r .server_txs_with_wanted $J)" = "1" ] || fail "the row is in $(jq -r .server_txs_with_wanted $J) transactions on the server"
[ "$(jq -r .wanted_team $J)" = "eq-azul" ] || fail "the reference did not survive"
[ "$(jq -r .broken_refs $J)" = "0" ] || fail "broken references"
[ "$(jq -r .pessoas $J)" = "5" ] || fail "rows: $(jq -r .pessoas $J)"
[ "$(jq -r .hours $J)" = "20.5" ] || fail "total of hours: $(jq -r .hours $J)"
[ "$(jq -r .rejected $J)" = "0" ] && [ "$(jq -r .notices $J)" = "0" ] || fail "refusals"
alive "end"
touch "$LAB/stop"
adb logcat -d -v threadtime > "$OUT/logcat.txt"
adb logcat -d -s urbe-e2e > "$OUT/e2e-2.txt"
if grep -E 'FATAL EXCEPTION|Fatal signal|ANR in app.urbe' "$OUT/logcat.txt"; then exit 1; fi
echo "Tables laboratory passed: $(ls "$OUT" | tr '\n' ' ')"
