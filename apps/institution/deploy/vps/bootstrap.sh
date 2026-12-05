#!/usr/bin/env bash
# Bootstrap único da Instituição numa VPS Linux (Debian/Ubuntu, x86_64 ou aarch64), para colar na Console Web.
# Uso:  bash bootstrap.sh <commit-sha-de-40-caracteres>
#
# Verificável: compila o servidor a partir de UM commit fixo do repositório público AbnerCruz/Ecosystem
# (o git confere o conteúdo pelo hash) com o .NET SDK 10.0.404 oficial da Microsoft (SHA-512 fixo abaixo).
# Não altera SSH, firewall nem senhas. Não pede nem guarda segredos. A API escuta SOMENTE no IP 100.x do
# Tailscale; o login do Tailscale é feito pelo proprietário no navegador (link mostrado aqui).
set -euo pipefail
SHA="${1:?informe o commit (40 caracteres)}"
[[ "$SHA" =~ ^[0-9a-f]{40}$ ]] || { echo "commit inválido"; exit 1; }
[ "$(id -u)" = 0 ] || { echo "rode como root (sudo -i)"; exit 1; }
REPO=https://github.com/AbnerCruz/Ecosystem.git
SDK_VER=10.0.404
case "$(uname -m)" in
  x86_64)  RID=linux-x64;   SDK_SHA512=577d0eb17fec33d029104c5c63a1ab0accc3e28776274abef2218dbac5af18d2109b5406d26b31d76f5c245215e3ba0926a94c20246c672c41847c9e1eb1dc50;;
  aarch64) RID=linux-arm64; SDK_SHA512=3533a3869da219cac45c567aadac3d8e96cdf1c6a04fe1c1d5fdeefea5d45af8424488f0144730d11b4a751f7ad546fb11e4c2b2725cd8401efee726711f8f11;;
  *) echo "arquitetura não suportada: $(uname -m)"; exit 1;;
esac
log() { echo; echo "== $*"; }
. /etc/os-release; echo "Sistema: $PRETTY_NAME · $(uname -m) · RAM $(free -m | awk '/Mem:/{print $2}') MiB · disco livre $(df -m / | awk 'NR==2{print $4}') MiB"
command -v apt-get >/dev/null || { echo "este bootstrap cobre Debian/Ubuntu (apt)"; exit 1; }

log "1/7 Pacotes base e memória"
apt-get update -qq && DEBIAN_FRONTEND=noninteractive apt-get install -y -qq curl jq git ca-certificates bubblewrap >/dev/null
if [ "$(free -m | awk '/Mem:/{print $2}')" -lt 2000 ] && ! swapon --show | grep -q .; then
  fallocate -l 2G /swapfile && chmod 600 /swapfile && mkswap /swapfile >/dev/null && swapon /swapfile
  grep -q '^/swapfile' /etc/fstab || echo '/swapfile none swap sw 0 0' >> /etc/fstab; echo "swap de 2 GB criado (compilação)"
fi

log "2/7 Tailscale (repositório oficial)"
if ! command -v tailscale >/dev/null; then curl -fsSL https://tailscale.com/install.sh | sh; fi
systemctl enable --now tailscaled
if ! tailscale ip -4 >/dev/null 2>&1; then
  echo ">>> Abra o link abaixo no navegador e autorize esta VPS na SUA conta Tailscale (a mesma do G32):"
  tailscale up --hostname instituicao
fi
TSIP=$(tailscale ip -4 | head -1); [[ "$TSIP" == 100.* ]] || { echo "Tailscale sem IP 100.x"; exit 1; }
echo "IP Tailscale: $TSIP"

log "3/7 .NET SDK $SDK_VER (conferido por SHA-512)"
SDK=/opt/institution-build/dotnet
if [ ! -x "$SDK/dotnet" ] || [ "$("$SDK/dotnet" --version 2>/dev/null)" != "$SDK_VER" ]; then
  T=$(mktemp -d); curl -fsSL "https://builds.dotnet.microsoft.com/dotnet/Sdk/$SDK_VER/dotnet-sdk-$SDK_VER-$RID.tar.gz" -o "$T/sdk.tgz"
  echo "$SDK_SHA512  $T/sdk.tgz" | sha512sum -c - >/dev/null || { echo "SHA-512 do SDK não confere; abortando"; exit 1; }
  rm -rf "$SDK" && mkdir -p "$SDK" && tar -xzf "$T/sdk.tgz" -C "$SDK" && rm -rf "$T"
fi
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

log "4/7 Código do commit $SHA"
SRC=/opt/institution-build/src; rm -rf "$SRC"; mkdir -p "$SRC"; cd "$SRC"
git init -q && git remote add origin "$REPO" && git fetch -q --depth 1 origin "$SHA" && git checkout -q FETCH_HEAD
[ "$(git rev-parse HEAD)" = "$SHA" ] || { echo "commit obtido difere do pedido; abortando"; exit 1; }

log "5/7 Compilação e instalação (escuta só em $TSIP)"
cd "$SRC/apps/institution"
"$SDK/dotnet" publish src/Institution.Server -c Release -r "$RID" --self-contained -p:PublishSingleFile=true -o /opt/institution-build/out -v q
tar -czf /opt/institution-build/institution-$RID.tar.gz -C /opt/institution-build/out institution
sha256sum /opt/institution-build/institution-$RID.tar.gz
deploy/linux/install.sh /opt/institution-build/institution-$RID.tar.gz --bind "$TSIP"
if ss -ltn | grep -E '(0\.0\.0\.0|\*|\[::\]):8740' >/dev/null; then echo "ERRO: porta 8740 aberta em todas as interfaces"; systemctl stop institution; exit 1; fi

log "6/7 Verificação de saúde a cada inicialização e comando de status"
install -m 0755 deploy/vps/instituicao-status.sh /usr/local/bin/instituicao-status
cat > /etc/systemd/system/institution-selfcheck.service <<UNIT
[Unit]
Description=Instituição: verificação de saúde após a inicialização
After=institution.service tailscaled.service
[Service]
Type=oneshot
ExecStart=/bin/sh -c 'for i in \$(seq 60); do if curl -fsS http://$TSIP:8740/ready >/dev/null; then echo "\$(date -u +%%FT%%TZ) OK pronto em $TSIP" >> /var/log/institution-boot-check.log; exit 0; fi; sleep 5; done; echo "\$(date -u +%%FT%%TZ) FALHOU: servidor não respondeu em 5 min" >> /var/log/institution-boot-check.log; exit 1'
[Install]
WantedBy=multi-user.target
UNIT
systemctl daemon-reload && systemctl enable --now institution-selfcheck.service || true

log "7/7 Equipe de teste (criada sozinha quando você conectar o app)"
install -d -m 0755 /opt/institution-team && cp deploy/equipe-de-teste/equipe.json deploy/equipe-de-teste/aplicar-equipe.sh deploy/vps/criar-equipe-quando-pronto.sh /opt/institution-team/
chmod 0755 /opt/institution-team/*.sh
cat > /etc/systemd/system/institution-team.service <<UNIT
[Unit]
Description=Instituição: cria a Empresa de Teste quando o proprietário estiver conectado (uma vez)
After=institution.service
ConditionPathExists=!/var/lib/institution/.equipe-criada
[Service]
Type=oneshot
TimeoutStartSec=infinity
Environment=API=http://$TSIP:8740
ExecStart=/opt/institution-team/criar-equipe-quando-pronto.sh
[Install]
WantedBy=multi-user.target
UNIT
systemctl daemon-reload && systemctl enable institution-team.service && systemctl start --no-block institution-team.service
rm -rf "$SRC"   # o código-fonte não fica na máquina; o SDK fica para atualizações

echo
echo "Pronto. No G32, com o app Tailscale ligado: Conectar instância → http://$TSIP:8740"
[ -f /var/lib/institution/install-code.txt ] && echo "Código de instalação (uso único): $(cat /var/lib/institution/install-code.txt)"
echo "Depois de conectar, a equipe é criada em até 1 minuto. Confira com:  instituicao-status"
