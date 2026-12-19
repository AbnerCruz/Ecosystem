# Conta própria do Numa

Use Linux e .NET SDK 10.0.405 com o empacotador da plataforma integrado
em #1173 (ADR-0057). A origem da identidade é exclusivamente local. Use o
cache das dependências normais de Urbe.Client já restauradas com o piloto
desligado. Na raiz, execute em Bash com um diretório privado novo.

```bash
set -e
work=$(mktemp -d)
python3 platform/eco-sync/tools/pack-identity.py "$work/feed"
bash tests/P11Numa/verify-feed.sh "$work"
opts=(--artifacts-path "$work/sep" -p:Configuration=Release -p:NumaIdentityPilot=true
      -p:EcoIdentityPackageProps="$work/IdentityPackage.props" -p:EcoIdentityFeed="$work/feed")
dotnet restore tests/P11Numa "${opts[@]}" --source "$work/feed"
dotnet build tests/P11Numa "${opts[@]}" --no-restore
dotnet "$work/sep/bin/P11Numa/release/P11Numa.dll"
dotnet "$work/sep/bin/P11Numa/release/P11Numa.dll" --store
```

O primeiro comando de execução usa o adaptador de Urbe.Client, transporte
sintético e armazenamento em memória. O segundo exercita o arquivo cifrado
com chaves em memória. O adaptador Android requer validação no dispositivo.
O perfil normal e o beta excluem a composição. O login por navegador ainda
depende do perfil próprio autorizado do Numa e de retorno verificado.

A fixture também exercita ForBrowser e SignInAsync com transporte sintético.
O host privado deve fornecer os endpoints aprovados, registro público e cofre
exclusivos do Numa, HttpClient sem redirecionamento automático e navegador
do sistema que devolva somente o App Link HTTPS verificado para essa tentativa.
O host deve cancelar a tentativa ao abandonar o navegador. A solicitação PKCE
fica em memória e um retorno sem tentativa ativa não inicia uma sessão.
O adaptador confere o destino e o SDK valida o estado e troca o código.
Nenhuma atividade Android, associação de domínio ou credencial é provisionada aqui.
