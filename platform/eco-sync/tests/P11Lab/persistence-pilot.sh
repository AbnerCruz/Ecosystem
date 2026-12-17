#!/usr/bin/env bash
# Disposable loopback only. Supply the pinned Keycloak .tar.gz.
set -Eeuo pipefail
umask 077
unset PYTHONOPTIMIZE PGDATABASE PGSERVICE PGSERVICEFILE PGPASSWORD PGPASSFILE PGHOSTADDR PGOPTIONS
[[ "$-" != *x* ]] || exit 2
[[ ${EUID} -ne 0 ]] || { echo 'Run as unprivileged user' >&2; exit 2; }
for dep in initdb pg_ctl psql createdb pg_dump pg_restore java dotnet python3 curl sha256sum tar; do
  command -v "$dep" >/dev/null || { echo "Missing $dep" >&2; exit 2; }
done
archive="$(realpath "${1:?pass verified Keycloak 26.8.0 archive}")"
printf '9e41da899f838a58cd510fc98ed4f7cadc715aed5683e42aca20a0c9a2a3980a  %s\n' "$archive" | sha256sum -c --status
# The existing strict PKCE probe binds its issuer to port 17610.
source_dir="$(cd "$(dirname "$0")" && pwd)"
dir="$(mktemp -d)"
[[ "$(stat -c %a "$dir")" == 700 ]] || exit 2
kc_pid=""
pg_started=0
phase=prepare
stop_kc() {
  if [[ -n "$kc_pid" ]]; then
    kill "$kc_pid" 2>/dev/null || true
    wait "$kc_pid" 2>/dev/null || true
    kc_pid=""
  fi
}
cleanup() {
  local rc=$?
  trap - EXIT
  stop_kc
  if [[ "$pg_started" == 1 ]]; then pg_ctl -D "$dir/pg" -m fast -w stop >/dev/null || true; fi
  rm -rf -- "$dir"
  if [[ "$rc" != 0 ]]; then printf 'FAIL phase=%s exit=%s\n' "$phase" "$rc" >&2; fi
  exit "$rc"
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM
ports="$(python3 - <<'PY'
import socket
with socket.socket() as kc, socket.socket() as pg:
    kc.bind(("127.0.0.1",17610))
    pg.bind(("127.0.0.1",0))
    print(pg.getsockname()[1])
PY
)"
mkdir "$dir/eco-sync" "$dir/socket"
cp -a "$source_dir/../../." "$dir/eco-sync/"
cd "$dir/eco-sync/tests/P11Lab"
tar -xf "$archive" -C "$dir"
kc="$dir/keycloak-26.8.0"
mkdir -p "$kc/data/import"
python3 -B realm.py "$kc/data/import/eco-lab.json"
cp probe.py probe_persist.py
printf '\nprint("subject=" + next(iter(subjects)), flush=True)\n' >> probe_persist.py
dotnet build P11Lab.csproj > "$dir/build.log" 2>&1
initdb -D "$dir/pg" -U eco_lab_admin --auth-local=trust --auth-host=scram-sha-256 > "$dir/initdb.log" 2>&1
pg_ctl -D "$dir/pg" -l "$dir/postgres.log" -o "-h 127.0.0.1 -p $ports -k $dir/socket" -w start > "$dir/pg-start.log" 2>&1
pg_started=1
export PGHOST="$dir/socket" PGPORT="$ports" PGUSER=eco_lab_admin
# Only disposable synthetic database secret; not printed or embedded in repo.
db_secret="$(python3 -c 'import secrets; print(secrets.token_hex(24))')"
printf "CREATE ROLE eco_identity_lab LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE PASSWORD '%s';\n" "$db_secret" |
  psql -X -v ON_ERROR_STOP=1 postgres >/dev/null
createdb --owner=eco_identity_lab eco_identity_src
base=http://127.0.0.1:17610/realms/eco-lab
start_kc() {
  local db="$1"; shift
  KC_DB=postgres KC_DB_URL="jdbc:postgresql://127.0.0.1:$ports/$db" \
    KC_DB_USERNAME=eco_identity_lab KC_DB_PASSWORD="$db_secret" \
    "$kc/bin/kc.sh" start-dev --http-host=127.0.0.1 --http-port=17610 "$@" > "$dir/$phase.kc.log" 2>&1 &
  kc_pid=$!
  for _ in $(seq 1 150); do
    kill -0 "$kc_pid" 2>/dev/null || return 3
    if curl --noproxy '*' -fsS --max-time 2 "$base/.well-known/openid-configuration" > "$dir/discovery.json" 2>/dev/null; then
      python3 - "$dir/discovery.json" "$base" <<'PY'
import json, sys
with open(sys.argv[1]) as f:
    if json.load(f)["issuer"] != sys.argv[2]:
        raise SystemExit("issuer mismatch")
PY
      return
    fi
    sleep 1
  done
  return 4
}
probe() {
  python3 -B probe_persist.py > "$dir/$phase.probe.log" 2>&1
  [[ "$(grep -c '^subject=' "$dir/$phase.probe.log")" == 1 ]]
  grep '^subject=' "$dir/$phase.probe.log" > "$dir/$phase.sub"
  curl --noproxy '*' -fsS --max-time 5 "$base/protocol/openid-connect/certs" |
    python3 -c 'import json,sys; j=json.load(sys.stdin)["keys"]; assert j; print(json.dumps(sorted(j,key=lambda k:k["kid"]),sort_keys=True))' > "$dir/$phase.jwks"
}
check_account() {
  local database="$1"
  psql -X -At -v ON_ERROR_STOP=1 "$database" -c "SELECT 'subject=' || u.id FROM user_entity u JOIN realm r ON r.id=u.realm_id WHERE r.name='eco-lab' AND u.username='synthetic-eco' AND u.enabled" > "$dir/account"
  cmp -s "$dir/account" "$dir/initial.sub"
}
check_connection() {
  [[ "$(psql -X -At -v ON_ERROR_STOP=1 postgres -c "SELECT DISTINCT datname FROM pg_stat_activity WHERE usename='eco_identity_lab'")" == "$1" ]]
}
mark() {
  printf 'PASS phase=%s elapsed_seconds=%d\n' "$phase" "$((SECONDS - started))"
  started=$SECONDS
}
[[ "$(stat -c %a "$dir/socket")" == 700 ]]
[[ "$(psql -X -At -v ON_ERROR_STOP=1 postgres -c "SELECT NOT (rolsuper OR rolcreatedb OR rolcreaterole) FROM pg_roles WHERE rolname='eco_identity_lab'")" == t ]]
started=$SECONDS
phase=initial
start_kc eco_identity_src --import-realm
probe
check_account eco_identity_src
check_connection eco_identity_src
mark
stop_kc
mv "$kc/data/import" "$kc/data/import-used"
phase=restart
start_kc eco_identity_src
probe
cmp -s "$dir/initial.sub" "$dir/restart.sub"
cmp -s "$dir/initial.jwks" "$dir/restart.jwks"
check_account eco_identity_src
check_connection eco_identity_src
mark
stop_kc
phase=restore
pg_dump -Fc -f "$dir/idp.dump" eco_identity_src
[[ "$(stat -c %a "$dir/idp.dump")" == 600 ]]
digest="$(sha256sum < "$dir/idp.dump")"
verify_dump() { [[ "$(sha256sum < "$1")" == "$digest" ]]; }
head -c 128 "$dir/idp.dump" > "$dir/truncated"
if verify_dump "$dir/truncated"; then exit 5; fi
verify_dump "$dir/idp.dump"
createdb --owner=eco_identity_lab eco_identity_restored
pg_restore --exit-on-error --single-transaction -d eco_identity_restored "$dir/idp.dump"
check_account eco_identity_restored
start_kc eco_identity_restored
probe
cmp -s "$dir/initial.sub" "$dir/restore.sub"
cmp -s "$dir/initial.jwks" "$dir/restore.jwks"
check_connection eco_identity_restored
check_account eco_identity_restored
check_account eco_identity_src
python3 -B reject-invalid.py > "$dir/negative.log" 2>&1
mark
printf '%s\n' 'PASS: strict PKCE, same issuer, subject and JWKS after restart and restore into separate database'
