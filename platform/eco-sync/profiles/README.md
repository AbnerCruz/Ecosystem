# Perfis de escrita do eco-sync

Um perfil de escrita é um **contrato de dado** entre o provedor de um tipo de registro (quem o lê e fiscaliza) e escritores externos. O servidor não os lê: registros continuam opacos (ADR-0053). Formato genérico: [`eco-sync-write-profile.v1.schema.json`](eco-sync-write-profile.v1.schema.json). Decisão: [ADR-0054](../../../docs/adr/0054-perfil-de-escrita-numa-note.md) (proposto).

| Perfil | Provedor | Tipo de registro | Escritor conhecido |
|---|---|---|---|
| [`numa-note.write-profile.v1.json`](numa-note.write-profile.v1.json) | Numa | `numa.note` | Mai |

- Vetores de conformidade: [`conformance/`](conformance). Testes: `tests/eco-sync-numa` (código real do Numa e da Mai sobre os mesmos vetores).
- Um escritor carrega o arquivo em execução; não o copia para dentro do próprio código. Regra desconhecida: recusar o perfil.
- Mudança incompatível cria `*.v2` e novos vetores; o `version` do perfil é SemVer.
