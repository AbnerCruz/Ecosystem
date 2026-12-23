#!/usr/bin/env bash
set -euo pipefail
ROOT="$(mktemp -d)"; trap 'rm -rf "$ROOT"' EXIT
SCRIPT="$(cd "$(dirname "$0")/.." && pwd)/deploy/linux/rollback.sh"

make_fixture() {
  local root="$1" fail_health="$2"
  mkdir -p "$root/prefix/current" "$root/prefix/previous" "$root/data" "$root/bin"
  printf 'new-binary\n' > "$root/prefix/current/marker"
  printf 'old-data\n' > "$root/data/marker"
  printf 'verified-backup\n' > "$root/backup.tar.gz"
  cat > "$root/prefix/previous/institution" <<'SH'
#!/usr/bin/env bash
set -euo pipefail
[ "$1" = restore ] && [ -f "$2" ] && [ "$3" = --data ]
grep -qx 'verified-backup' "$2"
mkdir -p "$4"; printf 'sqlite-fixture\n' > "$4/institution.db"; printf 'restored-data\n' > "$4/marker"
SH
  chmod +x "$root/prefix/previous/institution"
  printf 'old-binary\n' > "$root/prefix/previous/marker"
  cat > "$root/bin/systemctl" <<'SH'
#!/usr/bin/env bash
set -euo pipefail
printf '%s\n' "$*" >> "${ROLLBACK_LOG:?}"
if [ "$1" = "${FAIL_COMPENSATION:-}" ] && [ "$(grep -c "^$1 " "$ROLLBACK_LOG")" -eq 2 ]; then
  exit 1
fi
SH
  cat > "$root/bin/mv" <<'SH'
#!/usr/bin/env bash
set -euo pipefail
if [ "${FAIL_COMPENSATION:-}" = move ] && [[ "${@: -2:1}" == "$INSTITUTION_DATA".failed.* ]]; then
  exit 1
fi
exec /bin/mv "$@"
SH
  cat > "$root/bin/curl" <<SH
#!/usr/bin/env bash
exit $fail_health
SH
  cat > "$root/bin/chown" <<'SH'
#!/usr/bin/env bash
exit 0
SH
  chmod +x "$root/bin/"*
}

run_rollback() {
  local root="$1"
  PATH="$root/bin:$PATH" FAIL_COMPENSATION="${2:-}" \
  INSTITUTION_TEST_MODE=1 \
  INSTITUTION_PREFIX="$root/prefix" \
  INSTITUTION_DATA="$root/data" \
  INSTITUTION_USER=test \
  INSTITUTION_SYSTEMCTL="$root/bin/systemctl" \
  INSTITUTION_CURL="$root/bin/curl" \
  INSTITUTION_CHOWN="$root/bin/chown" \
  INSTITUTION_HEALTH_ATTEMPTS=2 \
  INSTITUTION_HEALTH_INTERVAL=0 \
  ROLLBACK_LOG="$root/systemctl.log" \
    bash "$SCRIPT" --restore "$root/backup.tar.gz" --health-url http://127.0.0.1:8740/ready
}

success="$ROOT/success"; make_fixture "$success" 0
run_rollback "$success"
[ "$(cat "$success/prefix/current/marker")" = old-binary ]
[ "$(cat "$success/data/marker")" = restored-data ]
test "$(find "$success/prefix" -maxdepth 1 -name 'failed.*' | wc -l)" -eq 1
failed_data="$(find "$success" -maxdepth 1 -name 'data.failed.*')"
[ "$(cat "$failed_data/marker")" = old-data ]

failure="$ROOT/failure"; make_fixture "$failure" 1
if run_rollback "$failure" >"$failure/result" 2>&1; then echo "health failure was accepted" >&2; exit 1; fi
grep -Fq 'serviço original ativo' "$failure/result"
[ "$(grep -c '^is-active ' "$failure/systemctl.log")" -eq 2 ]
[ "$(cat "$failure/prefix/current/marker")" = new-binary ]
[ "$(cat "$failure/prefix/previous/marker")" = old-binary ]
[ "$(cat "$failure/data/marker")" = old-data ]
rejected="$(find "$failure" -maxdepth 1 -name 'data.rollback-failed.*')"
[ "$(cat "$rejected/marker")" = restored-data ]

check_copy() {
  local label="$1" path="$2" marker="$3"
  [ "$(cat "$path/marker")" = "$marker" ]
  grep -Fxq "$label: $path" "$case_root/result"
}

for fault in stop move start is-active; do
  case_root="$ROOT/$fault"; make_fixture "$case_root" 1
  if run_rollback "$case_root" "$fault" >"$case_root/result" 2>&1; then
    echo "failed compensation accepted: $fault" >&2; exit 1
  fi
  if grep -Eq 'serviço original ativo|serviço e dados anteriores foram restaurados|rollback concluído' "$case_root/result"; then
    echo "false recovery: $fault" >&2; exit 1
  fi
  log="$case_root/systemctl.log"
  [ "$(grep -c '^stop ' "$log")" -eq 2 ]
  if [ "$fault" = stop ] || [ "$fault" = move ]; then
    [ "$(grep -c '^start ' "$log")" -eq 1 ]
    check_copy 'binário original' "$case_root"/prefix/failed.* new-binary
    check_copy 'binário candidato' "$case_root/prefix/current" old-binary
    check_copy 'dados originais' "$case_root"/data.failed.* old-data
    if [ "$fault" = stop ]; then
      grep -Fq 'parada do candidato não confirmada' "$case_root/result"
      check_copy 'dados candidatos' "$case_root/data" restored-data
    else
      grep -Fq 'falha ao mover' "$case_root/result"
      check_copy 'dados candidatos' "$case_root"/data.rollback-failed.* restored-data
      [ ! -e "$case_root/data" ]
    fi
  else
    [ "$(grep -c '^start ' "$log")" -eq 2 ]
    check_copy 'binário original' "$case_root/prefix/current" new-binary
    check_copy 'binário candidato' "$case_root/prefix/previous" old-binary
    check_copy 'dados originais' "$case_root/data" old-data
    check_copy 'dados candidatos' "$case_root"/data.rollback-failed.* restored-data
    if [ "$fault" = start ]; then
      grep -Fq 'arquivos originais repostos, mas o início do serviço falhou' "$case_root/result"
      [ "$(grep -c '^is-active ' "$log")" -eq 1 ]
    else
      grep -Fq 'arquivos originais repostos, mas o estado ativo não foi confirmado' "$case_root/result"
      [ "$(grep -c '^is-active ' "$log")" -eq 2 ]
    fi
  fi
  echo "PASS P61 compensation: $fault"
done

guard="$ROOT/guard"; make_fixture "$guard" 0
if INSTITUTION_TEST_MODE=1 INSTITUTION_PREFIX="$guard/prefix" INSTITUTION_DATA="$guard/data" \
  bash "$SCRIPT"; then echo "unacknowledged binary-only rollback was accepted" >&2; exit 1; fi
[ "$(cat "$guard/prefix/current/marker")" = new-binary ]
[ "$(cat "$guard/data/marker")" = old-data ]

invalid="$ROOT/invalid"; make_fixture "$invalid" 0
printf 'corrupt-backup\n' > "$invalid/backup.tar.gz"
if run_rollback "$invalid"; then echo "invalid backup was accepted" >&2; exit 1; fi
[ ! -e "$invalid/systemctl.log" ]
[ "$(cat "$invalid/prefix/current/marker")" = new-binary ]
[ "$(cat "$invalid/prefix/previous/marker")" = old-binary ]
[ "$(cat "$invalid/data/marker")" = old-data ]

echo "PASS P61 rollback: verified restore+swap, failed health compensation, invalid backup isolation, migration guard"
