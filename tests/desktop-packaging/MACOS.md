# Bundle macOS local do Numa (P60)

Sonda recuperada do commit da Mai `4e864588521ead418b9485670d3251dce02ea6d9`
(`mai/p60-numa-macos-lab-20261212`) e mantida em `tests/desktop-packaging/`
para não disparar o ciclo de release do produto.

Ela gera um `.app` de laboratório autocontido para `osx-arm64` ou `osx-x64`,
com proveniência, arquivo determinístico e SHA-256. Não usa conta Apple, não
faz notarização, não cria assinatura de distribuição, não instala e não publica.
Isso respeita a DEC-0075-B: macOS assinado e iOS continuam adiados até existir
conta Apple autorizada.

## Uso

Em host capaz de executar o SDK .NET 10, a partir de qualquer diretório:

```bash
python3 tests/desktop-packaging/package-macos.py arm64 /saida/nova \
  --checkout /raiz/limpa/da/candidata
```

O checkout é sempre explícito, deve ser a raiz Git limpa e deve conter
`apps/urbe/csharp/src/Urbe.Desktop/Urbe.Desktop.csproj`. A saída é um diretório
novo com `Numa-Lab-macOS-<arch>.tar.gz` e
`SHA256SUMS-macOS-<arch>.txt`. Dentro do bundle, `BUILD-INFO.txt` registra SHA,
SDK, RID e a ausência de assinatura de distribuição.

## Verificação desta sonda

```bash
PYTHONDONTWRITEBYTECODE=1 python3 tests/desktop-packaging/test-package-macos.py -v
```

Os testes usam Mach-O mínimos apenas como fixtures. Eles verificam arquitetura,
layout do bundle, proveniência, determinismo, permissões, recusa de sidecars e
de symlinks inesperados e a exigência de checkout explícito. Não compilam nem
executam o Numa no macOS.
