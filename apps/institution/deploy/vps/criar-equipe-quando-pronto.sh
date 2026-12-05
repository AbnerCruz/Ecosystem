#!/usr/bin/env bash
# Espera o proprietário conectar o app (até 24 h), cria a Empresa de Teste com um token temporário e o revoga.
# O token só existe em memória neste processo; nunca vai para arquivo, argumento ou log.
set -euo pipefail
API="${API:?}"; BIN="${BIN:-/opt/institution/current/institution}"; DATA="${DATA:-/var/lib/institution}"; TEAM="${TEAM:-/opt/institution-team}"
as_inst() { if [ "$(id -u)" = 0 ] && id institution >/dev/null 2>&1; then runuser -u institution -- "$@"; else "$@"; fi; }
for i in $(seq 1440); do
  if TOKEN=$(as_inst "$BIN" owner-token --data "$DATA" --label equipe-setup 2>/dev/null); then break; fi
  TOKEN=""; sleep 60
done
[ -n "$TOKEN" ] || { echo "proprietário não conectou em 24 h"; exit 1; }
INSTITUTION_TOKEN="$TOKEN" "$TEAM/aplicar-equipe.sh" "$API"
# Revoga todo token "equipe-setup" ainda ativo (sobras primeiro, o deste processo — o mais novo — por último).
for ID in $(curl -fsS -X POST "$API/api/v1/commands/tokens.list" -H "Authorization: Bearer $TOKEN" -H 'Content-Type: application/json' -d '{}' | jq -r '[.data[]|select(.label=="equipe-setup" and .revoked_at==null)]|reverse|.[].id'); do
  curl -fsS -X POST "$API/api/v1/commands/tokens.revoke" -H "Authorization: Bearer $TOKEN" -H 'Content-Type: application/json' -d "{\"token_id\":\"$ID\"}" >/dev/null
done
echo "tokens temporários revogados"
touch "$DATA/.equipe-criada"
