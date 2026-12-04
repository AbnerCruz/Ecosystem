#!/usr/bin/env bash
# Prepara uma VM Oracle Cloud Always Free (Ubuntu 24.04) para a Instituição, com acesso só pelo Tailscale.
#   AMD  VM.Standard.E2.1.Micro (x86_64, 1 GB) — primeira escolha
#   ARM  VM.Standard.A1.Flex   (aarch64)       — alternativa se houver capacidade (ver docs/DEPLOY-ORACLE.md)
# Uso (na VM, como root):  ./preparar-vm.sh <versão, ex. 0.1.0 | caminho de um institution-linux-*.tar.gz>
# Não abre porta pública, não cria conta, não guarda chave de modelo. O login do Tailscale é feito pelo
# proprietário no navegador (o script mostra o link); nenhuma chave de autenticação passa por aqui.
set -euo pipefail
SRC="${1:?informe a versão (ex.: 0.1.0) ou o caminho do pacote .tar.gz}"
[ "$(id -u)" = 0 ] || { echo "rode com sudo"; exit 1; }
HERE="$(cd "$(dirname "$0")" && pwd)"
case "$(uname -m)" in x86_64) RID=linux-x64;; aarch64) RID=linux-arm64;; *) echo "arquitetura não suportada: $(uname -m)"; exit 1;; esac

# 1. Memória: a E2.1.Micro tem 1 GB; 1 GB de swap evita OOM durante atualizações.
if ! swapon --show | grep -q /swapfile; then
  fallocate -l 1G /swapfile && chmod 600 /swapfile && mkswap /swapfile >/dev/null && swapon /swapfile
  grep -q '^/swapfile' /etc/fstab || echo '/swapfile none swap sw 0 0' >> /etc/fstab
fi
apt-get update -qq && apt-get install -y -qq curl jq bubblewrap ca-certificates >/dev/null

# 2. Tailscale (repositório oficial). O proprietário autoriza esta máquina no próprio navegador.
if ! command -v tailscale >/dev/null; then
  . /etc/os-release
  curl -fsSL "https://pkgs.tailscale.com/stable/ubuntu/${VERSION_CODENAME}.noarmor.gpg" -o /usr/share/keyrings/tailscale-archive-keyring.gpg
  curl -fsSL "https://pkgs.tailscale.com/stable/ubuntu/${VERSION_CODENAME}.tailscale-keyring.list" -o /etc/apt/sources.list.d/tailscale.list
  apt-get update -qq && apt-get install -y -qq tailscale >/dev/null
fi
systemctl enable --now tailscaled
tailscale status >/dev/null 2>&1 || { echo ">>> Abra o link abaixo no seu navegador e autorize esta VM na SUA rede Tailscale:"; tailscale up --hostname instituicao; }
TSIP=$(tailscale ip -4 | head -1)
[[ "$TSIP" == 100.* ]] || { echo "Tailscale sem IP 100.x; abortando"; exit 1; }

# 3. Pacote: versão publicada (conferida pelo SHA256SUMS da release) ou arquivo local.
if [ -f "$SRC" ]; then PKG="$SRC"; else
  BASE="https://github.com/AbnerCruz/Ecosystem/releases/download/institution-v$SRC"
  TMP=$(mktemp -d); PKG="$TMP/institution-$RID.tar.gz"
  curl -fsSL "$BASE/institution-$RID.tar.gz" -o "$PKG"; curl -fsSL "$BASE/SHA256SUMS" -o "$TMP/SHA256SUMS"
  (cd "$TMP" && grep " institution-$RID.tar.gz\$" SHA256SUMS | sha256sum -c -) || { echo "checksum não confere; abortando"; exit 1; }
fi

# 4. Instala o serviço escutando SOMENTE no IP do Tailscale (a API nunca fica na interface pública).
"$HERE/../linux/install.sh" "$PKG" --bind "$TSIP"
ss -ltn | grep -q "$TSIP:8740" || { echo "serviço não está escutando em $TSIP:8740"; exit 1; }
if ss -ltn | grep -E '(0\.0\.0\.0|\*|\[::\]):8740' >/dev/null; then echo "ERRO: porta 8740 exposta em todas as interfaces"; exit 1; fi
echo
echo "Pronto. No Moto G32 (com o app Tailscale ligado na mesma conta): endereço http://$TSIP:8740"
echo "A API não aceita conexões pela internet pública: só pelo Tailscale."
