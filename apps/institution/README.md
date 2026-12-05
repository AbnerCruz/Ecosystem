# Instituição

Infraestrutura para montar uma instituição de pessoas e agentes de IA.

O dono compõe livremente organizações, unidades, relações, agentes, autoridade, missões, orçamentos e ferramentas. Não existe empresa, cargo ou hierarquia predefinida: é uma cozinha, não um livro de receitas.

- **Servidor:** C# (.NET 10) com SQLite, em `src/Institution.Server`. O binário se chama `institution`.
- **Cliente:** Android nativo, em `src/Institution.Android`.
- **Núcleo:** `src/Institution.Core`. Inclui o domínio, a fila durável, o sandbox, o adaptador de modelos e o loop de agentes.
- **Testes:** `tests/Institution.Tests`, uma suíte de aceitação com 44 testes.
- **Decisão arquitetural:** [ADR-0052](../../docs/adr/0052-instituicao-produto-e-runtime-proprio.md). A decisão pendente é a DEC-0070.

## Começar

| Para quê | Onde |
|---|---|
| Hospedar a instituição usando só o celular | [docs/GUIA-DO-PROPRIETARIO.md](docs/GUIA-DO-PROPRIETARIO.md) |
| VPS pela Console Web (bootstrap verificável) | [docs/DEPLOY-VPS.md](docs/DEPLOY-VPS.md) |
| Servidor de custo zero (Oracle + Tailscale + Groq) e a prova da equipe | [docs/DEPLOY-ORACLE.md](docs/DEPLOY-ORACLE.md) |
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
