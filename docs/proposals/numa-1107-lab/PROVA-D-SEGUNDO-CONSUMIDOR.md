# Prova D — segundo consumidor independente (fatia 2: identidade, persistência, sincronização)

Cliente: `platform/eco-sync/tests/Ecosystem.Sync.MiniClient` (escrito só a partir do esquema, `tasks.item`, esquema de revisão próprio, sem referência ao Numa nem ao servidor). Servidor: o real (`Ecosystem.Sync.Server`) em Kestrel/loopback com SQLite em arquivo, dentro do processo do teste. Comando: `(cd platform/eco-sync && dotnet test --project tests/Ecosystem.Sync.Tests/Ecosystem.Sync.Tests.csproj)` — 79/79.

## O que cada afirmação tem de prova

| Aspecto | Provado com o cliente independente | Teste |
|---|---|---|
| Sincronização, remoções, conflito, outro locatário | sim (fatia 1) | `ProvaDTests` |
| Autoria carimbada pelo servidor a partir do token, não pelo `replicaId` | **sim (nova)** | `AuthorIsStampedByTheServer…` |
| Concessão somente leitura lê; a escrita falha com 403, fica pendente e nada é gravado | **sim (nova)** | `AReadOnlyGrantReads…` |
| Token revogado é recusado (401) e a escrita fica pendente | **sim (nova)** | idem |
| O reconhecido sobrevive a reinício do servidor; réplica nova reconstrói o fluxo; o mesmo cliente continua | **sim (nova)** | `WhatWasAcknowledgedSurvives…` |
| Resposta perdida + reenvio com a mesma operação = `duplicate`, sem segunda revisão | **sim (nova)**; falha se o cliente trocar o id da operação (mutação feita) | `ALostAnswer_…` |
| Mesmas garantias com o cliente de produto (Numa) | sim, mas por outros testes (`tests/eco-sync-numa`, Prova C) | não é desta fatia |

## O que NÃO está provado
- **Execução de IA pelo mesmo contrato.** O lado de IA (Instituição, `numa.jobs.*`) é testado com **modelo roteirizado**; isso prova o contrato no laboratório, não provedor real. Não há teste que ligue o cliente independente a um job de IA. Sem credencial externa, nada foi contratado nem gasto.
- Identidade real: os tokens são de laboratório (`DevStaticTokenResolver`); não há login, emissão nem rotação real.
- Servidor em rede real, outro processo/máquina e carga (Prova C cobre carga e recuperação).
- O MiniClient guarda a réplica só em memória; "persistência" aqui é a do servidor.
