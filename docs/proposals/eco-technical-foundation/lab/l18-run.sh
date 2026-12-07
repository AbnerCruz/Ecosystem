#!/usr/bin/env bash
# Run only on a disposable host; fixture PostgreSQL uses trust on loopback.
set -euo pipefail
cd "$(dirname "$0")"
bin="$(realpath "${1:?path to PostgreSQL 17 bin directory}")"
tmp="$(mktemp -d)"
cleanup() {
    "$bin/pg_ctl" -D "$tmp/pg" -m fast -w stop >/dev/null 2>&1 || true
    rm -rf "$tmp"
}
trap cleanup EXIT
port=17418
"$bin/initdb" -D "$tmp/pg" -U lab -A trust --no-locale >/dev/null
"$bin/pg_ctl" -D "$tmp/pg" -l "$tmp/server.log" -w \
    -o "-h 127.0.0.1 -p $port -c unix_socket_directories='' -c dynamic_shared_memory_type=mmap" start >/dev/null
"$bin/postgres" --version
python3 -B -c 'import sqlite3; print("SQLite", sqlite3.sqlite_version)'
for suffix in first second third; do
    db="l18_$suffix"
    env -i PATH=/usr/bin:/bin "$bin/createdb" -w -h 127.0.0.1 -p "$port" -U lab "$db"
    printf 'run %s\n' "$suffix"
    LAB_PORT="$port" LAB_PSQL="$bin/psql" LAB_DB="$db" python3 -B l18_receipt.py "$tmp/$db.sqlite"
done
