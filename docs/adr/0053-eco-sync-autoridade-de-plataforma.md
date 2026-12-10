# ADR-0053 — Eco Sync: autoridade de sincronização como componente de plataforma

## Status

Proposto. Implementação inicial feita sob a missão #1107, em que o proprietário dispensou o G2 como pré-requisito de implementação; **o G2 não foi aprovado** e este ADR não o substitui. Decisões abertas: DEC-0073 (pendente, não respondida por agente).

## Contexto

A fundação do Eco ([ADD-0038](../governance/addenda/ADD-0038-fundacao-eco.md), [docs/eco/17-Contratos.md](../eco/17-Contratos.md)) coloca conta, sincronização e colaboração como direção. O Numa já tem o lado cliente: [`ISyncAuthority`](../../apps/urbe/csharp/src/Urbe.Core/Sync/SyncModel.cs), o motor, o diário offline e o vault de pasta ([SYNC.md](../../apps/urbe/docs/csharp/SYNC.md)), todos testados contra uma `InMemorySyncAuthority`. O laboratório `sync_two_clients.py` (branch `docs/eco-1103-fundacao-tecnica`) validou o modelo: log ordenado, recibo por (réplica, operação), revisão esperada, tombstone final e SQLite em WAL. Falta a autoridade real, num processo à parte.

## Problema

Onde mora a autoridade que ordena e guarda o histórico canônico, como ela fala com os clientes, e como se garante que um principal só toca nos seus espaços, sem acoplar o servidor a um Product (NN-002, NN-007), sem tornar o Hub necessário (NN-003, NN-023) e sem decidir identidade, banco de produção ou hospedagem (NN-011).

## Opções

1. Cada Product implementa o seu próprio servidor de sincronização.
2. Um componente de plataforma `platform/eco-sync`: contrato de fio versionado + servidor genérico de registros opacos, com resolução de principal por interface.
3. Usar um serviço externo (CouchDB/PouchDB, Supabase, Firebase) como autoridade.

## Decisão

Proposta: opção 2. Implementada como `platform/eco-sync` (tipo `service`, ecosystem.json), com:

- contrato de fio v1 em JSON sobre HTTP, cujo esquema (`contract/eco-sync-wire.v1.schema.json`) é a única autoridade; os clientes o implementam pelo esquema, **sem referência de projeto** ao servidor;
- servidor ASP.NET Core minimal API, SQLite WAL, `seq` por espaço alocada na transação do push; registros opacos (tipo, id, corpo de texto, chave única opcional, revisão escolhida pelo cliente), de modo que o servidor não conhece notas nem tarefas;
- isolamento por espaço: bearer resolvido a cada pedido por `IPrincipalResolver`; espaço não concedido responde 404 (igual a inexistente), concessão somente leitura que escreve responde 403; negado por padrão (NN-016);
- resolvedor único incluído: `DevStaticTokenResolver`, rotulado como só para desenvolvimento e teste.

### NN-022: respostas

1. **Complexidade removida:** idempotência por recibo, ordem total por espaço, conflito por revisão esperada, tombstones finais, paginação por cursor e isolamento por espaço deixam de ser reinventados por Product. Sem isso, o Numa teria a única implementação e o contrato ficaria preso a ela.
2. **Consumidores reais:** (a) Numa, via `HttpSyncAuthority` em `Urbe.Core`, exercitado por dois cofres de pasta reais em `tests/eco-sync-numa`; (b) um cliente independente mínimo (`MiniClient`, Prova D) que sincroniza registros `tasks.item` com esquema de revisão próprio, sem referência a Urbe nem ao servidor. **Ressalva honesta:** (b) é semente de teste, não um Product; o segundo consumidor de produção (Lunet, Mai, Fantasy, outro) não existe ainda. No `ecosystem.json` só `urbe` consta em `consumers`, porque o campo exige componentes existentes.
3. **Contrato:** `eco-sync-wire.v1.schema.json` + `eco-sync-wire.v1.md`; compatibilidade pelo caminho `/eco-sync/v1`; testes de contrato do lado servidor (HTTP cru) e dos dois clientes.
4. **Custo novo de versionamento/integração:** um contrato de fio a manter, um VERSION próprio, um cliente por Product que sincronize; a camada de teste de raiz que conhece as duas pontas. Mudança incompatível exige `/v2` e convivência.
5. **Saldo:** positivo enquanto o servidor permanecer pequeno (registros opacos, sem regras de domínio) e o Numa continuar funcionando sem ele (sync é opt-in e desligado por padrão; a autoridade em memória e o modo offline seguem). Se um segundo consumidor de produção não aparecer, o componente deve ser reavaliado (NN-020).

### Decisões que permanecem abertas (DEC-0073, não respondida)

- **Provedor de identidade (IdP)** e o resolvedor de produção: nada foi implementado além do resolvedor de desenvolvimento.
- **PostgreSQL ou SQLite em produção:** o protótipo usa SQLite WAL por simplicidade e porque o laboratório o validou; um único escritor serializa os pushes.
- **Implantação, incluindo Qnax, TLS e domínio:** nada foi implantado; nenhum Dockerfile, workflow de release ou segredo foi criado.

## Consequências

- `HttpSyncAuthority` (Urbe.Core) fala o contrato só pelo esquema; Urbe não referencia `platform/eco-sync`. A integração das duas pontas fica em `tests/eco-sync-numa`, fora dos dois componentes.
- O servidor não depende de nenhum Product nem do Hub; nenhum Product depende do servidor para funcionar (NN-002, NN-003, NN-023).
- Limites assumidos e documentados no README do componente: sem IdP real, sem TLS, sem deploy, sem quotas nem retenção do log, sem DEVICE.
- A capacidade medida é local e indicativa, não prevê produção.

## Alternativas rejeitadas

- **Servidor por Product:** repete idempotência, ordem e isolamento, e impede que a conta Eco enxergue um histórico comum.
- **Serviço externo:** escolheria identidade, banco e hospedagem pelo proprietário, o que esta missão não pode decidir, e prenderia o modelo de revisão/tombstone já validado.
- **Servidor que entende notas:** acoplaria o componente ao Numa (NN-007); o corpo opaco com chave única opcional cobre o caso do caminho de nota.

## Referências

NN-002, NN-003, NN-004, NN-006, NN-011, NN-016, NN-020, NN-022, NN-023; [ADD-0038](../governance/addenda/ADD-0038-fundacao-eco.md); [docs/eco/17-Contratos.md](../eco/17-Contratos.md); [SYNC.md](../../apps/urbe/docs/csharp/SYNC.md); `platform/eco-sync/README.md`; DEC-0073 (pendente).
