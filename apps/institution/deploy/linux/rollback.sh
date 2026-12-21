#!/usr/bin/env bash
# Reverte binário e, opcionalmente, restaura o backup pré-atualização numa raiz nova.
# Nada é apagado: binário/dados substituídos ficam em failed.* para inspeção.
set -euo pipefail

PREFIX="${INSTITUTION_PREFIX:-/opt/institution}"
DATA="${INSTITUTION_DATA:-/var/lib/institution}"
USER_="${INSTITUTION_USER:-institution}"
SERVICE="${INSTITUTION_SERVICE:-institution}"
SYSTEMCTL="${INSTITUTION_SYSTEMCTL:-systemctl}"
CURL="${INSTITUTION_CURL:-curl}"
CHOWN="${INSTITUTION_CHOWN:-chown}"

RESTORE=""
PASSPHRASE=""
HEALTH_URL=""
BINARY_ONLY=false
while [ $# -gt 0 ]; do
  case "$1" in
    --restore) RESTORE="${2:?--restore exige arquivo}"; shift 2 ;;
    --passphrase-file) PASSPHRASE="${2:?--passphrase-file exige arquivo}"; shift 2 ;;
    --health-url) HEALTH_URL="${2:?--health-url exige URL}"; shift 2 ;;
    --binary-only) BINARY_ONLY=true; shift ;;
    *) echo "opção desconhecida: $1" >&2; exit 2 ;;
  esac
done

if [ "${INSTITUTION_TEST_MODE:-0}" != 1 ]; then
  [ "$(id -u)" = 0 ] || { echo "rode com sudo" >&2; exit 1; }
fi
[ -x "$PREFIX/previous/institution" ] || { echo "não há versão anterior executável" >&2; exit 1; }
if [ -z "$RESTORE" ] && [ "$BINARY_ONLY" != true ]; then
  echo "rollback após migração exige --restore <backup>; use --binary-only somente se o schema não mudou" >&2
  exit 2
fi
if [ -n "$RESTORE" ]; then
  [ -f "$RESTORE" ] || { echo "backup não encontrado: $RESTORE" >&2; exit 1; }
  [ -n "$HEALTH_URL" ] || { echo "--health-url é obrigatório ao restaurar" >&2; exit 2; }
fi

stamp="$(date -u +%Y%m%dT%H%M%S)-$$"
failed_bin="$PREFIX/failed.$stamp"
failed_data="${DATA}.failed.$stamp"
rejected_data="${DATA}.rollback-failed.$stamp"
staging=""
service_touched=false
current_bin_saved=false
previous_bin_promoted=false
current_data_saved=false
restored_data_promoted=false

cleanup() {
  [ -z "$staging" ] || rm -rf -- "$staging"
}
trap cleanup EXIT

restore_original() {
  set +e
  [ "$service_touched" = true ] || return 0
  "$SYSTEMCTL" stop "$SERVICE" >/dev/null 2>&1
  if [ "$restored_data_promoted" = true ]; then
    [ -e "$DATA" ] && mv "$DATA" "$rejected_data"
  fi
  if [ "$current_data_saved" = true ]; then
    [ -e "$failed_data" ] && mv "$failed_data" "$DATA"
  fi
  if [ "$previous_bin_promoted" = true ]; then
    [ -e "$PREFIX/current" ] && mv "$PREFIX/current" "$PREFIX/previous"
  fi
  if [ "$current_bin_saved" = true ]; then
    [ -e "$failed_bin" ] && mv "$failed_bin" "$PREFIX/current"
  fi
  "$SYSTEMCTL" start "$SERVICE" >/dev/null 2>&1
}

on_error() {
  code=$?
  trap - ERR
  restore_original
  if [ "$service_touched" = true ]; then
    echo "rollback recusado; serviço e dados anteriores foram restaurados. Candidato preservado em $rejected_data" >&2
  else
    echo "rollback recusado antes de parar o serviço; binário e dados ativos não foram tocados" >&2
  fi
  exit "$code"
}
trap on_error ERR

if [ -n "$RESTORE" ]; then
  staging="$(mktemp -d "${DATA}.restore.XXXXXX")"
  args=(restore "$RESTORE" --data "$staging")
  [ -z "$PASSPHRASE" ] || args+=(--passphrase-file "$PASSPHRASE")
  "$PREFIX/previous/institution" "${args[@]}" >/dev/null
  [ -f "$staging/institution.db" ] || { echo "restore não produziu institution.db" >&2; false; }
fi

"$SYSTEMCTL" stop "$SERVICE"
service_touched=true
mv "$PREFIX/current" "$failed_bin"
current_bin_saved=true
mv "$PREFIX/previous" "$PREFIX/current"
previous_bin_promoted=true

if [ -n "$RESTORE" ]; then
  mv "$DATA" "$failed_data"
  current_data_saved=true
  mv "$staging" "$DATA"
  staging=""
  restored_data_promoted=true
  "$CHOWN" -R "$USER_:$USER_" "$DATA"
fi

"$SYSTEMCTL" start "$SERVICE"
"$SYSTEMCTL" is-active --quiet "$SERVICE"
if [ -n "$HEALTH_URL" ]; then
  ready=false
  for _ in $(seq "${INSTITUTION_HEALTH_ATTEMPTS:-30}"); do
    if "$CURL" -fsS --max-time 3 "$HEALTH_URL" >/dev/null; then ready=true; break; fi
    sleep "${INSTITUTION_HEALTH_INTERVAL:-1}"
  done
  [ "$ready" = true ] || { echo "versão restaurada não ficou pronta" >&2; false; }
fi

trap - ERR
echo "rollback concluído; binário substituído preservado em $failed_bin"
if [ "$restored_data_promoted" = true ]; then
  echo "dados substituídos preservados em $failed_data; segredos não pertencem ao backup e devem ser reconfigurados"
fi
