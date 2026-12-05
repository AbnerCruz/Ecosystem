#!/usr/bin/env bash
# Instala ou atualiza a Instituição num Linux com systemd (VPS, PC, Raspberry Pi 64-bit).
# Uso: sudo ./install.sh <pacote institution-linux-<arch>.tar.gz> [--bind 100.x.y.z]
# Idempotente: rodar de novo atualiza o binário, preservando dados. Antes de atualizar, faz backup
# e guarda o binário anterior para rollback (./rollback.sh).
set -euo pipefail
PKG="${1:?informe o pacote .tar.gz}"; shift || true
BIND="127.0.0.1"
while [ $# -gt 0 ]; do case "$1" in --bind) BIND="$2"; shift 2;; *) echo "opção desconhecida: $1"; exit 2;; esac; done
[ "$(id -u)" = 0 ] || { echo "rode com sudo"; exit 1; }
PREFIX=/opt/institution; DATA=/var/lib/institution; USER_=institution
id "$USER_" >/dev/null 2>&1 || useradd --system --home "$DATA" --shell /usr/sbin/nologin "$USER_"
install -d -o "$USER_" -g "$USER_" -m 0700 "$DATA"
command -v bwrap >/dev/null || { (apt-get install -y bubblewrap || dnf install -y bubblewrap || true) >/dev/null 2>&1; }
command -v bwrap >/dev/null || echo "AVISO: bubblewrap ausente; exec.run e ferramentas de script ficarão indisponíveis (o resto funciona)."
if [ -x "$PREFIX/current/institution" ]; then
  systemctl stop institution || true
  sudo -u "$USER_" "$PREFIX/current/institution" backup --data "$DATA" && echo "backup pré-atualização feito em $DATA/backups"
  rm -rf "$PREFIX/previous"; mv "$PREFIX/current" "$PREFIX/previous"
fi
install -d "$PREFIX/current"; tar -xzf "$PKG" -C "$PREFIX/current"; chmod 0755 "$PREFIX/current/institution"
EXTRA=""; AFTER_TS=""; [ "$BIND" != "127.0.0.1" ] && EXTRA="--allow-remote"
# Endereço do Tailscale (100.x): o serviço espera o tailscaled subir antes de abrir a porta.
case "$BIND" in 100.*) AFTER_TS="tailscaled.service";; esac
cat > /etc/systemd/system/institution.service <<UNIT
[Unit]
Description=Instituição (servidor)
After=network-online.target $AFTER_TS
Wants=network-online.target
[Service]
User=$USER_
ExecStart=$PREFIX/current/institution serve --data $DATA --urls http://$BIND:8740 $EXTRA
Restart=on-failure
RestartSec=5
NoNewPrivileges=false
ProtectSystem=strict
ReadWritePaths=$DATA
ProtectHome=true
PrivateTmp=true
UMask=0077
[Install]
WantedBy=multi-user.target
UNIT
systemctl daemon-reload; systemctl enable --now institution
sleep 2; curl -fsS "http://$BIND:8740/ready" && echo
[ -f "$DATA/install-code.txt" ] && echo "Código de instalação (uso único): $(cat "$DATA/install-code.txt")"
echo "Pronto. Endereço para o app: http://$BIND:8740"
