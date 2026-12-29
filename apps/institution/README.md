# Mai

A entrada da Mai é a conversa. Pessoas e agentes acompanham pedidos, missões e entregas no contexto de cada grupo. O identificador técnico continua sendo `institution`. Consulte a [direção da Mai](../../docs/eco/15-Mai.md).

## Prévia local

- [Mai.Client](src/Mai.Client) contém as conversas, o editor, a recuperação de rascunhos e a organização do trabalho.
- [Mai.Android](src/Mai.Android) hospeda o cliente Avalonia. A prévia `invalid.local.mai.preview`, versão 1.0.0 (1), mantém o vínculo de conta desativado. Sem perfil aprovado, a abertura informa indisponibilidade.
- [Mai.Tests](tests/Mai.Tests) compila os adaptadores de [Mai.Local](src/Mai.Local) somente no executável de testes. A jornada local usa o domínio existente com identidade sintética. O aplicativo Android não incorpora esses adaptadores nem o servidor.

Na raiz do repositório, com SDK .NET 10.0.405 e cache NuGet das dependências ordinárias já preenchido, execute em diretório temporário novo. O passo Android requer workload Android, JDK, SDK e as variáveis JAVA_HOME e ANDROID_HOME.

```bash
work=$(mktemp -d)
python3 platform/eco-sync/tools/pack-identity.py "$work/feed"
bash apps/institution/tools/check-mai.sh portable "$work/feed" "$work/portable"
bash apps/institution/tools/check-mai.sh android "$work/feed" "$work/android"
```

O script confere o pacote local de identidade e o arquivo MSBuild antes de importá-lo, seguindo o [ADR-0057](../../docs/adr/0057-cliente-interno-da-conta-eco.md). Usa restauração travada e fonte local. As dependências portáteis do núcleo têm arquivo próprio em `tests/Mai.Tests/Institution.Core.lock.json` para preservar o grafo de publicação Linux. O passo portátil executa `--start`. O passo Android compila o código ARM64 sem emitir APK. A identidade de distribuição e a autorização para ativar a Conta Abi permanecem pendentes.

## Instituição e runtime existente

O dono compõe livremente organizações, unidades, relações, agentes, autoridade, missões, orçamentos e ferramentas. Não existe empresa, cargo ou hierarquia predefinida: é uma cozinha, não um livro de receitas.

- **Servidor:** C# (.NET 10) com SQLite, em `src/Institution.Server`. O binário se chama `institution`.
- **Cliente histórico:** Android nativo em `src/Institution.Android`. Os comandos e guias abaixo se referem a essa geração e ao servidor.
- **Núcleo:** `src/Institution.Core`. Inclui o domínio, a fila durável, o sandbox, o adaptador de modelos e o loop de agentes.
- **Testes:** `tests/Institution.Tests`, uma suíte de aceitação com 93 testes (verificado em 2026-12-21 no commit `addcf51ca` com `dotnet test tests/Institution.Tests/Institution.Tests.csproj --nologo`: 88 passou, 5 pulados por ausência de bubblewrap).
- **Decisão arquitetural:** [ADR-0052](../../docs/adr/0052-instituicao-produto-e-runtime-proprio.md). DEC-0070 está `decided` (03/12/2026, opção A: loop próprio, sem extração; `consequencesApplied: true`).

## Começar

| Para quê | Onde |
|---|---|
| Hospedar a instituição usando só o celular | [docs/GUIA-DO-PROPRIETARIO.md](docs/GUIA-DO-PROPRIETARIO.md) |
| Instalação limpa numa VPS (Console Web) | [docs/DEPLOY-VPS.md](docs/DEPLOY-VPS.md) |
| Operação, backup, atualização e rollback | [docs/OPERACAO.md](docs/OPERACAO.md) |
| Segurança | [docs/MODELO-DE-AMEACAS.md](docs/MODELO-DE-AMEACAS.md) |
| O que foi testado e o que não foi | [docs/RELATORIO-DE-TESTES.md](docs/RELATORIO-DE-TESTES.md) |
| Referências estudadas | [docs/FONTES.md](docs/FONTES.md) |
| Dependências | [docs/DEPENDENCIAS.md](docs/DEPENDENCIAS.md) |

## Desenvolver

```bash
dotnet build tests/Institution.Tests && dotnet run --no-build --project tests/Institution.Tests
dotnet run --project src/Institution.Server -- serve --data /tmp/inst      # API em http://127.0.0.1:8740
dotnet build src/Institution.Android -c Release -p:AndroidSdkDirectory=... # APK
```

A API está descrita em `GET /api/v1/openapi.json`, e o catálogo de comandos em `GET /api/v1/catalog`. Humanos e agentes usam os mesmos comandos, com as mesmas regras de autoridade.
