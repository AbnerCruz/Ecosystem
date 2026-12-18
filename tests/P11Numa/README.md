# Conta própria do Numa

Depende da integração de #1170. Use o empacotador da plataforma desse PR
para gerar o feed privado local com Ecosystem.Identity.Client [0.1.0] e
IdentityPackage.props. Aponte work para uma pasta absoluta privada com
esse feed em feed/. Use o cache das dependências normais do Urbe.Client
já restauradas com o piloto desligado. Na raiz, em Bash:

```bash
set -e
cp "$work/feed/IdentityPackage.props" "$work/IdentityPackage.props"
echo "9a72b316e998584e0f96a8ad938c738b2182a26ef87e6eb7bc1a38b012c5f1a7  $work/IdentityPackage.props" | sha256sum -c -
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
