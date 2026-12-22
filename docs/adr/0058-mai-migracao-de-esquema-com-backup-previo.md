# ADR-0058 — Mai/Instituição: migração de esquema versionada com backup prévio

## Status

Proposto

## Contexto

A Mai (`apps/institution`) persiste o estado em SQLite (`institution.db`) com `schema_version`. Até o ADR, `Migrations` só aplicava V1 em instalação nova e rejeitava esquema futuro; não havia caminho incremental N → N+1 nem backup automático antes de alterar um banco existente (lacuna MAI-R40 / fatia F1 do dossiê).

O Product já tem snapshot consistente via `VACUUM INTO` para `backups.export` (ADR-0052). A operação documenta que, se o banco já tiver sido migrado, o rollback é restaurar o backup pré-atualização.

## Problema

Sem migração versionada com backup prévio:

1. qualquer evolução de esquema arrisca corromper ou deixar estado parcial;
2. não há artefato determinístico para reverter uma falha de upgrade;
3. a rejeição de esquema futuro precisa continuar explícita.

## Opções

1. **Migração incremental no Product**, com `VACUUM INTO` pré-migração em caminho determinístico, um passo transacional por versão, e rejeição de esquema futuro (recomendado).
2. Exigir restore completo de `backups.export` a cada upgrade de esquema (operacionalmente pesado; não cobre abertura automática).
3. Extrair motor de migração para `platform/` (NN-022: sem segundo consumidor real).

## Decisão

Opção 1 (proposta):

- `Migrations.Current` sobe com a build; abertura aplica passos `v → v+1` até o alvo.
- Se `v >= 1` e há passos pendentes: backup pré-migração por `VACUUM INTO` em `{dataDir}/backups/pre-migration/institution-pre-v{from}-to-v{to}.db` antes do primeiro passo.
- Cada passo corre em transação IMMEDIATE/própria; falha não avança `schema_version` e preserva o backup.
- `v > Current` continua abortando com mensagem que pede roll-forward ou restore.
- A primeira migração sintética (V2) só prova o mecanismo (ex.: `schema_upgrade_log`); mudanças de domínio futuras são passos novos no mesmo contrato.

## Consequências

- Evolução de esquema da Mai passa a ter caminho testável (aceite A de MAI-R40) sem dependência do Hub.
- Operação ganha um artefato local explícito além do backup de exportação.
- ADR permanece `Proposto` até o proprietário aceitar; a implementação F1/R40 segue este contrato candidata sem alterar estágio nem distribuição.

## Alternativas rejeitadas

- Cópia cega do arquivo com WAL aberto (snapshot inconsistente).
- Motor compartilhado em `platform/` sem segundo consumidor (NN-004/NN-022).
- Aceitar meia-migração e “reparar depois” (viola o aceite de R40).

## Referências

- MAI-R40 em `docs/product-plans/institution/06-Arquitetura-dados-e-operacao.md`; matriz/F1 em `08-*` / `09-*`.
- ADR-0052 (Product e SQLite); NN-001, NN-011, NN-017, NN-018, NN-022.
- `apps/institution/src/Institution.Core/Storage/Db.cs`; `apps/institution/docs/OPERACAO.md`.
