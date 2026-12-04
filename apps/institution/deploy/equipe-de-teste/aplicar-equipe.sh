#!/usr/bin/env bash
# Cria a Empresa de Teste (equipe.json) numa Instituição já instalada. Rode NO SERVIDOR (a API não é pública).
# Uso: INSTITUTION_TOKEN=<token do proprietário> ./aplicar-equipe.sh [http://127.0.0.1:8740]
# O token é lido do ambiente (ou perguntado sem eco); nunca vai para argumentos, arquivos ou logs.
# Não pede nem grava chave de modelo: o proprietário informa a chave do Groq no app, numa janela segura.
set -euo pipefail
API="${1:-http://127.0.0.1:8740}"
DIR="$(cd "$(dirname "$0")" && pwd)"
command -v jq >/dev/null || { echo "instale jq (apt install -y jq)"; exit 1; }
if [ -z "${INSTITUTION_TOKEN:-}" ]; then read -r -s -p "Token do proprietário: " INSTITUTION_TOKEN; echo; fi
call() { # comando, json → resultado (falha com a mensagem do servidor)
  local out; out=$(curl -sS -X POST "$API/api/v1/commands/$1" -H "Authorization: Bearer $INSTITUTION_TOKEN" -H 'Content-Type: application/json' --data-binary @- <<<"$2")
  if [ "$(jq -r 'has("error")' <<<"$out")" = true ]; then echo "falhou $1: $(jq -c .error <<<"$out")" >&2; exit 1; fi
  jq -c '.data' <<<"$out"
}
if [ "$(call organizations.list '{}' | jq '[.[]|select(.name=="Empresa de Teste — Pesquisa")]|length')" != 0 ]; then
  echo "A Empresa de Teste já existe nesta instância; nada a fazer."; exit 0
fi
VARS=$(jq -c '.variaveis' "$DIR/equipe.json")
n=$(jq '.passos|length' "$DIR/equipe.json")
for i in $(seq 0 $((n-1))); do
  step=$(jq -c ".passos[$i]" "$DIR/equipe.json")
  cmd=$(jq -r .comando <<<"$step")
  params=$(jq -c --argjson v "$VARS" '.params | walk(if type=="string" then gsub("\\$\\{(?<k>\\w+)\\}"; ($v[.k] // error("variável desconhecida: \(.k)"))) else . end)' <<<"$step")
  res=$(call "$cmd" "$params")
  if [ "$(jq -r '.como // empty' <<<"$step")" != "" ]; then VARS=$(jq -c --arg k "$(jq -r .como <<<"$step")" --arg id "$(jq -r .id <<<"$res")" '. + {($k): $id}' <<<"$VARS"); fi
  echo "ok  $cmd"
done
echo
echo "Equipe criada. Próximos passos no app (Moto G32):"
echo " 1. Recursos → Groq (free tier) → Trocar chave → cole a chave do Groq (janela segura) → Testar conexão."
echo " 2. Missões → Nova: título e descrição da ordem (veja ordem_do_proprietario em equipe.json), Organização 'Empresa de Teste — Pesquisa', Responsável 'Coordenação'. Criar."
