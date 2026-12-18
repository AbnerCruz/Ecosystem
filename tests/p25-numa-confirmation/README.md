# P25 · Confirmação e reconexão de tabelas do Numa

Evidência de componentes para #1107 e #1113, conforme [aceite do vínculo pelo Eco Sync](https://github.com/AbnerCruz/Ecosystem/issues/1113#issuecomment-7854920826).
Program.cs e Proof.csproj são os arquivos executados. O bloco abaixo substitui os
caminhos temporários da bancada por raízes explícitas. Use Linux x64, Bash,
Python 3 e .NET SDK 10.0.405. Execute deste diretório com quatro checkouts
limpos descartáveis do Ecosystem nos commits indicados e cache NuGet local
pré-populado com as dependências comuns (incluindo Microsoft.Data.Sqlite
10.0.16). CACHE deve ser um caminho absoluto. Reserve ao SDK de identidade
somente a origem local gerada pelo empacotador da plataforma.

```bash
set -eu
# CORE_ROOT, SERVER_ROOT, NUMA_ROOT e SDK_ROOT são caminhos absolutos.
check_root() {
  test "$(git -C "$1" rev-parse HEAD)" = "$2"
  test -z "$(git -C "$1" status --porcelain)"
}
check_root "$CORE_ROOT"   3b7f0bcdc7e6889dc039bab37436f6b5cd77ee0d
check_root "$SERVER_ROOT" 4a8496f63288d00f1db86a15d6201dde49034e1a
check_root "$NUMA_ROOT"   377dde790e171c4b8f3cdccfec97a898faf583ca
# Ferramenta da plataforma que produziu o pacote local 0.1.0
check_root "$SDK_ROOT"    9b04ee1c3e02b7b11502f87644e9918dee392715
test "$(dotnet --version)" = 10.0.405
work=$(mktemp -d)
cp Proof.csproj Program.cs "$work/"
cd "$work"
sha256sum -c <<'HASH'
c772cb2f9befd11d4ea850a596e12dda67cd2a684244c440d1d42057df8df83b  Program.cs
8d03239dc796e9e3ea4440cdd76ee1269259b9ada8ea575bb187847a0f3d8ffa  Proof.csproj
HASH
export NUGET_PACKAGES="$CACHE"
server="$SERVER_ROOT/platform/eco-sync/src/Ecosystem.Sync.Server"
dotnet build "$server" -c Release --source "$CACHE"
dotnet build "$CORE_ROOT/apps/urbe/csharp/src/Urbe.Core" -c Release --source "$CACHE"
python3 "$SDK_ROOT/platform/eco-sync/tools/pack-identity.py" "$work/feed"
sha256sum -c <<'HASH'
303a1b3ffc8875e620c210ff2ee5e85f395f4934357ac1079afd4854503b2e81  feed/Ecosystem.Identity.Client.0.1.0.nupkg
9a72b316e998584e0f96a8ad938c738b2182a26ef87e6eb7bc1a38b012c5f1a7  feed/IdentityPackage.props
HASH
export NUGET_PACKAGES="$work/cache" NUGET_FALLBACK_PACKAGES="$CACHE"
dotnet build -c Release -p:CoreRoot="$CORE_ROOT" -p:Server="$server" \
  -p:Numa="$NUMA_ROOT" -p:Feed="$work/feed" -p:EcoIdentityFeed="$work/feed" \
  --source "$work/feed" --disable-build-servers -v:q
dotnet bin/Release/net10.0/linux-x64/Proof.dll
```

Resultado observado em Release, sem avisos ou erros.

```text
PASS Numa session -> P12 RW -> exact provisioned scope and origin
PASS revoked on reconnect, interrupted, zero transport calls on retry, one pending after reopen, local journal unchanged
```

O emissor é sintético. A chave RSA é efêmera e o cofre opaco já consta de
um mapeamento em memória. A confirmação chama o serviço em processo com
SQLite descartável. A edição cria o tipo Item na fila da conta. A primeira
tentativa após revogação interrompe com zero envios contabilizados e uma
pendência. O contador de chamadas ao transporte cobre a nova tentativa após
reabrir. A fila local preexistente recusa adoção e seu sync.json permanece
idêntico. Sem cadastro inicial, rota HTTP de confirmação, política de prazo
offline, integração de produto ou prova em Android.
