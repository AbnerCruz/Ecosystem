#!/usr/bin/env bash
# Supply a verified Keycloak 26.8.0 archive; this runs an ephemeral loopback lab.
set -euo pipefail
cd "$(dirname "$0")"
archive="$(realpath "${1:?path to keycloak-26.8.0.tar.gz}")"
unset PYTHONOPTIMIZE
dotnet build P11Lab.csproj
dir="$(mktemp -d)"
pid=""
cleanup() {
    if [[ -n "$pid" ]]; then kill "$pid" 2>/dev/null || true; wait "$pid" 2>/dev/null || true; fi
    rm -rf "$dir"
}
trap cleanup EXIT
printf '9e41da899f838a58cd510fc98ed4f7cadc715aed5683e42aca20a0c9a2a3980a  %s\n' "$archive" | sha256sum -c --status
tar -xf "$archive" -C "$dir"
kc="$dir/keycloak-26.8.0"
mkdir -p "$kc/data/import"
python3 -B realm.py "$kc/data/import/eco-lab.json"
"$kc/bin/kc.sh" start-dev --db=dev-mem --http-host=127.0.0.1 --http-port=17610 --import-realm > "$dir/keycloak.log" 2>&1 &
pid=$!
ready=false
for _ in $(seq 1 180); do
    if ! kill -0 "$pid" 2>/dev/null; then break; fi
    if grep -q 'Keycloak 26.8.0 .* started' "$dir/keycloak.log" &&
       curl -fsS --noproxy '*' http://127.0.0.1:17610/realms/eco-lab/.well-known/openid-configuration >/dev/null 2>&1; then
        ready=true
        break
    fi
    sleep 1
done
if [[ "$ready" != true ]]; then tail -25 "$dir/keycloak.log" >&2; exit 2; fi
python3 -B probe.py
python3 -B l14_oidc_revocation.py
