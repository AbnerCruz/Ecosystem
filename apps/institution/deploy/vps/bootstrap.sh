#!/usr/bin/env bash
# Instala a Instituição LIMPA numa VPS Ubuntu/Debian (x86_64 ou aarch64), para colar na Console Web.
# Cria só a instância: nenhuma organização, agente, missão, provedor, gatilho ou token é criado.
# O dono entra pelo app com o código de instalação de uso único.
#
# Verificável: usa a release oficial institution-v0.1.0 (commit a677deb da main), com SHA-256 de cada
# arquivo fixado abaixo. Não altera SSH, firewall nem senhas; não apaga dados (atualização faz backup).
# A API escuta SOMENTE no IP 100.x do Tailscale; o login do Tailscale é feito pelo dono no navegador.
set -euo pipefail
[ "$(id -u)" = 0 ] || { echo "rode como root (sudo -i)"; exit 1; }
REL=https://github.com/AbnerCruz/Ecosystem/releases/download/institution-v0.1.0
INSTALL_SHA=ba90e630d97ba8c5beb535c5f0697233d130eb5661b70fb3da875e0d844bd576
case "$(uname -m)" in
  x86_64)  PKG=institution-linux-x64.tar.gz;   PKG_SHA=fb812e64724d76515a9b4866cb114b82512586d1a7eb45cb323e4a87e3ae017e;;
  aarch64) PKG=institution-linux-arm64.tar.gz; PKG_SHA=131950644db69f62f79c1d35c79656b75cb64d7a49fabae13e15b6471bb307e9;;
  *) echo "arquitetura não suportada: $(uname -m)"; exit 1;;
esac
. /etc/os-release; echo "Sistema: $PRETTY_NAME · $(uname -m) · RAM $(free -m | awk '/Mem:/{print $2}') MiB · disco livre $(df -m / | awk 'NR==2{print $4}') MiB"
command -v apt-get >/dev/null || { echo "este bootstrap cobre Ubuntu/Debian (apt)"; exit 1; }
[ -d /var/lib/institution ] && echo "Dados existentes em /var/lib/institution: serão preservados (backup antes de atualizar)."

echo "== 1/4 Pacotes"
apt-get update -qq && DEBIAN_FRONTEND=noninteractive apt-get install -y -qq curl ca-certificates bubblewrap >/dev/null

echo "== 2/4 Tailscale (instalador oficial; pacotes apt assinados)"
command -v tailscale >/dev/null || curl -fsSL https://tailscale.com/install.sh | sh
systemctl enable --now tailscaled
if ! tailscale ip -4 >/dev/null 2>&1; then
  echo ">>> Abra o link abaixo no navegador e autorize esta VPS na SUA conta Tailscale (a mesma do celular):"
  tailscale up --hostname instituicao
fi
TSIP=$(tailscale ip -4 | head -1); [[ "$TSIP" == 100.* ]] || { echo "Tailscale sem IP 100.x"; exit 1; }

echo "== 3/4 Release 0.1.0 conferida por SHA-256"
T=$(mktemp -d)
curl -fsSL "$REL/$PKG" -o "$T/$PKG"; curl -fsSL "$REL/install.sh" -o "$T/install.sh"
echo "$PKG_SHA  $T/$PKG" | sha256sum -c - && echo "$INSTALL_SHA  $T/install.sh" | sha256sum -c - || { echo "checksum não confere; nada foi instalado"; exit 1; }
bash "$T/install.sh" "$T/$PKG" --bind "$TSIP" || echo "(o instalador não viu o servidor pronto em 2 s; conferindo de novo)"
for i in $(seq 30); do curl -fsS "http://$TSIP:8740/ready" >/dev/null 2>&1 && break; sleep 2; done
curl -fsS "http://$TSIP:8740/ready" >/dev/null || { echo "servidor não respondeu; veja: journalctl -u institution -n 50"; exit 1; }
mkdir -p /etc/systemd/system/institution.service.d
printf '[Unit]\nAfter=tailscaled.service\nWants=tailscaled.service\n' > /etc/systemd/system/institution.service.d/tailscale.conf
if ss -ltn | grep -E '(0\.0\.0\.0|\*|\[::\]):8740' >/dev/null; then echo "ERRO: porta 8740 aberta em todas as interfaces"; systemctl stop institution; exit 1; fi

echo "== 4/4 Verificação de saúde a cada inicialização (só leitura)"
cat > /etc/systemd/system/institution-selfcheck.service <<UNIT
[Unit]
Description=Instituição: verificação de saúde após a inicialização (somente leitura)
After=institution.service tailscaled.service
[Service]
Type=oneshot
ExecStart=/bin/sh -c 'for i in \$(seq 60); do if curl -fsS http://$TSIP:8740/ready >/dev/null; then echo "\$(date -u +%%FT%%TZ) OK pronto em $TSIP" >> /var/log/institution-boot-check.log; exit 0; fi; sleep 5; done; echo "\$(date -u +%%FT%%TZ) FALHOU: sem resposta em 5 min" >> /var/log/institution-boot-check.log; exit 1'
[Install]
WantedBy=multi-user.target
UNIT
cat > /usr/local/bin/instituicao-status <<'SH'
#!/usr/bin/env bash
TSIP=$(tailscale ip -4 2>/dev/null | head -1)
echo "Tailscale:  ${TSIP:-desconectado}"
echo "Serviço:    $(systemctl is-active institution)"
echo "Saúde:      $(curl -fsS --max-time 5 "http://$TSIP:8740/ready" 2>/dev/null || echo 'sem resposta')"
echo "Porta:      $(ss -ltn | awk '$4 ~ /:8740$/ {print $4}' | tr '\n' ' ')(deve ser só o IP 100.x)"
echo "Pós-boot:   $(tail -1 /var/log/institution-boot-check.log 2>/dev/null || echo 'ainda sem registro')"
echo "Versão:     $(/opt/institution/current/institution version 2>/dev/null)"
SH
chmod 0755 /usr/local/bin/instituicao-status
systemctl daemon-reload && systemctl enable institution-selfcheck.service >/dev/null && systemctl restart institution && systemctl start institution-selfcheck.service || true
rm -rf "$T"
echo
instituicao-status
echo
echo "No celular, com o Tailscale ligado: app Instituição → Conectar instância → http://$TSIP:8740"
[ -f /var/lib/institution/install-code.txt ] && echo "Código de instalação (uso único): $(cat /var/lib/institution/install-code.txt)"
