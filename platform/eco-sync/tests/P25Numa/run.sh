#!/usr/bin/env bash
set -euo pipefail
umask 077
unset PYTHONOPTIMIZE
archive=$(realpath "$1")
printf '9e41da899f838a58cd510fc98ed4f7cadc715aed5683e42aca20a0c9a2a3980a  %s\n' "$archive" | sha256sum -c --status
cd "$(dirname "$0")"
dir=$(mktemp -d)
pid=
cleanup() {
  if [[ -n "$pid" ]]; then kill "$pid" 2>/dev/null || true; wait "$pid" 2>/dev/null || true; fi
  rm -rf -- "$dir"
}
trap cleanup EXIT
bash prepare.sh "$dir"
cd "$dir/platform/eco-sync/tests/P25Numa"
dotnet build -v:q
tar xf "$archive" -C "$dir"
kc="$dir/keycloak-26.8.0"
mkdir -p "$kc/data/import"
realm="$kc/data/import/eco-lab.json"
(cd ../P11Lab && P12_SYNC_LAB=1 python3 -B realm.py "$realm")
python3 - "$realm" <<'PY'
import json, socket, sys
from pathlib import Path
with socket.socket() as sock:
    # A prior closed lab can still have TIME_WAIT sockets. Never share a listener.
    sock.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    sock.bind(("127.0.0.1",17610))
    sock.listen()
path = Path(sys.argv[1])
r = json.loads(path.read_text())
r["users"].append(dict(r["users"][0], username="synthetic-second", email="second@example.invalid"))
path.write_text(json.dumps(r))
PY
"$kc/bin/kc.sh" start-dev --db=dev-mem --http-host=127.0.0.1 --http-port=17610 --import-realm >"$dir/kc.log" 2>&1 &
pid=$!
for _ in $(seq 1 150); do
  kill -0 "$pid" || exit 2
  if grep -q 'Keycloak 26.8.0 .* started' "$dir/kc.log" && curl -fsS --max-time 2 --noproxy '*' http://127.0.0.1:17610/realms/eco-lab/.well-known/openid-configuration >/dev/null 2>&1; then
    PYTHONPATH=../P11Lab dotnet bin/Debug/net10.0/P25Numa.dll
    exit 0
  fi
  sleep 1
done
exit 3
