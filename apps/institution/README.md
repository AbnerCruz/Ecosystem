# Instituição

Infraestrutura para montar uma instituição de pessoas e agentes de IA.

O dono compõe livremente organizações, unidades, relações, agentes, autoridade, missões, orçamentos e ferramentas. Não existe empresa, cargo ou hierarquia predefinida: é uma cozinha, não um livro de receitas.

- **Servidor:** C# (.NET 10) com SQLite, em `src/Institution.Server`. O binário se chama `institution`.
- **Cliente:** Android nativo, em `src/Institution.Android`.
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
