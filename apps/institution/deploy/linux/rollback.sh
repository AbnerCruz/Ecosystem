#!/usr/bin/env bash
# Volta ao binário anterior. Os dados não são tocados; se a versão nova migrou o banco,
# restaure o backup pré-atualização com: institution restore <arquivo> --data <pasta vazia>.
set -euo pipefail
[ -d /opt/institution/previous ] || { echo "não há versão anterior"; exit 1; }
systemctl stop institution
mv /opt/institution/current /opt/institution/failed.$(date +%s); mv /opt/institution/previous /opt/institution/current
systemctl start institution; echo "versão anterior restaurada"
