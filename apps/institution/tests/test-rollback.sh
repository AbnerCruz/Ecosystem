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
exit 0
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
if run_rollback "$failure"; then echo "health failure was accepted" >&2; exit 1; fi
[ "$(cat "$failure/prefix/current/marker")" = new-binary ]
[ "$(cat "$failure/prefix/previous/marker")" = old-binary ]
[ "$(cat "$failure/data/marker")" = old-data ]
rejected="$(find "$failure" -maxdepth 1 -name 'data.rollback-failed.*')"
[ "$(cat "$rejected/marker")" = restored-data ]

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
