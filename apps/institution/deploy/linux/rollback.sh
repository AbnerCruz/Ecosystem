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

move_back() {
  # No nesting or replacement. GNU mv -n can succeed without moving the source.
  if ! mv -nT -- "$1" "$2" || [ -e "$1" ] || [ -L "$1" ] || [ ! -d "$2" ]; then
    echo "compensação interrompida por falha ao mover $1 para $2" >&2
    return 1
  fi
}

restore_original() {
  if ! "$SYSTEMCTL" stop "$SERVICE"; then
    echo "compensação interrompida, parada do candidato não confirmada" >&2
    return 1
  fi
  if [ "$restored_data_promoted" = true ]; then
    move_back "$DATA" "$rejected_data" || return 1
    restored_data_promoted=false
  fi
  if [ "$current_data_saved" = true ]; then
    move_back "$failed_data" "$DATA" || return 1
    current_data_saved=false
  fi
  if [ "$previous_bin_promoted" = true ]; then
    move_back "$PREFIX/current" "$PREFIX/previous" || return 1
    previous_bin_promoted=false
  fi
  if [ "$current_bin_saved" = true ]; then
    move_back "$failed_bin" "$PREFIX/current" || return 1
    current_bin_saved=false
  fi
  if [ ! -d "$PREFIX/current" ] || [ ! -d "$DATA" ]; then
    echo "compensação interrompida, diretórios originais incompletos" >&2
    return 1
  fi
  if ! "$SYSTEMCTL" start "$SERVICE"; then
    echo "arquivos originais repostos, mas o início do serviço falhou" >&2
    return 1
  fi
  if ! "$SYSTEMCTL" is-active --quiet "$SERVICE"; then
    echo "arquivos originais repostos, mas o estado ativo não foi confirmado" >&2
    return 1
  fi
}

report_copy() {
  if [ -e "$2" ]; then
    printf '%s: %s\n' "$1" "$2" >&2
  else
    printf '%s: localização não confirmada em %s\n' "$1" "$2" >&2
  fi
}

report_copies() {
  local original_bin="$PREFIX/current" candidate_bin="$PREFIX/previous"
  local original_data="$DATA" candidate_data="${staging:-$rejected_data}"
  if [ "$current_bin_saved" = true ]; then original_bin="$failed_bin"; fi
  if [ "$previous_bin_promoted" = true ]; then candidate_bin="$PREFIX/current"; fi
  if [ "$current_data_saved" = true ]; then original_data="$failed_data"; fi
  if [ "$restored_data_promoted" = true ]; then candidate_data="$DATA"; fi
  report_copy "binário original" "$original_bin"
  report_copy "binário candidato" "$candidate_bin"
  report_copy "dados originais" "$original_data"
  if [ -n "$RESTORE" ]; then report_copy "dados candidatos" "$candidate_data"; fi
}

on_error() {
  local code=$?
  trap - ERR
  if [ "$service_touched" != true ]; then
    echo "rollback recusado antes da troca de arquivos" >&2
  elif restore_original; then
    echo "rollback recusado, arquivos originais repostos e serviço original ativo" >&2
    if [ -d "$rejected_data" ]; then echo "dados candidatos: $rejected_data" >&2; fi
  else
    trap - EXIT # Keep an unpromoted restore for manual recovery.
    echo "rollback recusado, compensação incompleta. Verifique o estado antes de reiniciar." >&2
    report_copies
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
