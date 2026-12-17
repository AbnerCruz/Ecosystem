# Fundação Técnica Eco · missão #1103

**Estado: em investigação.** Este material não é ADR aceito, não altera contratos vigentes, não autoriza produção e não substitui o [protocolo canônico §10](../../governance/protocolo-estudo-desenvolvimento.md#10-fundação-integral-direção-e-reconstruibilidade-evolução-do-método-de-05122026).

- Mandato e registros: [#1103](https://github.com/AbnerCruz/Ecosystem/issues/1103).
- Baseline fixada: [6e90b2c](https://github.com/AbnerCruz/Ecosystem/commit/6e90b2c7e260f1df00495561da2aa617fcd7a668).
- Direção: [DEC-0072 / ADD-0038](../../governance/addenda/ADD-0038-fundacao-eco.md), [contratos lógicos](../../eco/17-Contratos.md), [transição](../../eco/18-Transicao.md) e [matriz de provas](../eco-foundation/10-Validacao.md).
- Faixa autorizada: T1–T3, somente auditoria, pesquisa, experimentos isolados e especificação. T4–T7 requerem autoridade e G2 da fatia. Nenhuma alteração em produção, infraestrutura real, assinaturas, políticas ou portões. C#/.NET, ASP.NET Core, PostgreSQL, SQLite/arquivos e IA somente via APIs/runtimes orientam a arquitetura. Offline essencial não depende de rede, Hub ou Mai. Não criar novos loops.
- Frentes efetivamente acionadas: identidade/capabilities; dados/mensagens/sync; IA/memória/execução; clientes/distribuição. Todas só leem a base. Integração e experimentos ficam com a coordenação; a revisão de reconstruibilidade deve vir de quem não escreveu o conjunto.

## Recorte de laboratório L01: recuperação local, sem integração de produto

Auditoria inicial: Mai mantém journal e fila em SQLite; usa WAL/NORMAL, artefatos de arquivo e efeitos externos não atômicos com a transação do banco. As provas atuais de baseline não substituem queda real. Numa preserva arquivo nativo e metadado em autoridade distinta; Lunet verifica arquivo contra base declarada. O mecanismo é aplicável como hipótese compartilhada, não como extração (NN-022).

Referências de mecanismo: [SQLite WAL](https://sqlite.org/wal.html), [backup do SQLite](https://sqlite.org/backup.html), [PostgreSQL: cópia lógica](https://www.postgresql.org/docs/current/app-pgdump.html). Prova autorizada no escopo da #1103 com processo filho, SQLite de verdade e arquivos inventados, sem rede. Hipótese: após SIGKILL, transação incompleta é descartada, transação confirmada com perda do ACK pode ser reexecutada sem duplicar efeito local e o restore valida os bytes referenciados. Controle negativo: mesmo ID com outro conteúdo deve ser recusado; snapshot inconsistente ou blob alterado não pode parecer saudável. Um efeito externo real, queda de energia, cross-tenant, MAI executando ferramentas, restore do runtime atual e PostgreSQL não serão comprovados por L01.

### Resultados L01

Comando na raiz: `python3 -B docs/proposals/eco-technical-foundation/lab/l01_recovery.py`. Linux Debian 13, Python 3.12.16, SQLite 3.53.1, WAL/FULL, sem rede. Saídas iguais em três execuções:

```text
SIGKILL before: observed=(0, 0, 0); retry=committed; effects=(1,1,1)
SIGKILL after: observed=(1, 1, 1); retry=replay; effects=(1,1,1)
SQLite backup + referenced blobs: restore valid; corruption and missing blob denied
```

Ordem das contagens: revisão, recibo idempotente, outbox. A perda de ACK é em fronteira instrumentada depois do commit, não na pilha HTTP; o kill do processo filho é real. Não se prova entrega única externa; o consumidor de outbox ainda precisa de autoridade, dedupe e reconciliação. Pode sobrar blob órfão, que é preferível a publicar referência quebrada; limpar só após horizonte de retenção/backup medido. O backup foi feito em estado estável, sem concorrência; é controle para a futura prova de snapshot vivo e PITR, não substituto. Mutação com chave repetida e payload alterado foi recusada (controle interno).

### Capacidade de sandbox observada

Bubblewrap 0.12.0 está instalado, mas o smoke com `--unshare-all` desta execução falhou com `NETLINK_ROUTE socket: Operation not permitted`. O executor do produto documenta caminho degradado em [Sandbox.cs](https://github.com/AbnerCruz/Ecosystem/blob/6e90b2c7e260f1df00495561da2aa617fcd7a668/apps/institution/src/Institution.Core/Execution/Sandbox.cs#L30-L75). Isto descreve o **laboratório**; não medimos Qnax, nem execução de ferramenta em isolamento. Nenhum fallback para execução sem sandbox.

## Leitura da candidata

Comece pelo [plano por fatia](17-Plano-executavel.md); estados individuais em [E-01–20](09-Rastreabilidade.md).

- [Auditoria de código](01-Auditoria.md)
- [Decisões candidatas e arquitetura](02-Arquitetura-candidata.md)
- [Clientes, distribuição e entitlements](03-Clientes-distribuicao.md)
- [Rastreabilidade, provas e plano](04-Provas-e-plano.md)

- [Auditoria de execução e memória](05-Execucao-memoria.md)
- [Laboratórios da Mai](lab/mai/README.md)

- [Contratos de ensaio](06-Contratos-de-ensaio.md)

- [Parecer de revisão independente](07-Revisao-independente.md)
- [Plano da primeira prova vertical](08-Prova-vertical.md)
- [Rastreabilidade individual E-01–20](09-Rastreabilidade.md)
- [Auditoria do recibo cruzado Numa–Mai](10-Recibo-cruzado.md)
- [Confronto de armazenamento e recuperação](11-Armazenamento-e-restore.md)

- [Identidade e revogação em laboratório (L14)](12-Identidade-e-revogacao.md)
- [ECO-DP-01–08: opções, provas e dependências](13-Decisoes-e-dependencias.md)

- [Identidade depois de restaurar backups (L15)](14-Recuperacao-de-identidade.md)

- [Autorizar a ferramenta e o retorno do resultado (L16)](15-Autorizacao-e-entrega.md)

- [Isolamento por classe de trabalho (L17)](16-Isolamento-de-workers.md)

- [Plano de produção e critérios por fatia](17-Plano-executavel.md)

- [Comandos e limites dos laboratórios](lab/README.md)
