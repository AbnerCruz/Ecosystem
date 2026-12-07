# T2/T3 — Provas, critérios e plano de produção

Cada execução registra revisão, comando, versão, ambiente, dados e saídas; guardar resultados negativos. **Não executado** difere de **FALHOU**; em um cenário composto PASS depende da execução pelo produto/agente alvo. Teste controlado, script e captura não provam uma missão autônoma nem uma UX de ponta a ponta. Este recorte não aprova G2.

## Evidências iniciais

| Evidência | O que ocorreu | Limite |
|---|---|---|
| L01, armazenamento e replay | [Script e saída](README.md#resultados-l01): três execuções; filho recebeu SIGKILL; atomicidade, replay e validação de referências a blob confirmados no SQLite real. | Mecanismo isolado, não runtime Eco nem PostgreSQL, concorrência, cold restore em host distinto ou perda de energia. |
| L02, recuperação do worker Mai | Worker e SQLite versionados no SHA de base; processo encerrado após commit de ferramenta interna e antes do checkpoint final; segunda instância recuperou e preservou exatamente uma mudança. | Modelo roteirizado para cravar o ponto de falha, não IA real nem efeito externo, uptime ou Qnax. |
| L03, orçamento Mai | Controle com dados fictícios verificou **FALHA**: execução recusada por falta de orçamento, nenhuma chamada de modelo, mas ficou reserva de 2.389 tokens na primeira conta. | É regressão do mecanismo de reserva no runtime observado, não gasto real. TDD futuro: ou reserva em todos os escopos, ou zero em todos. |
| L05/L06/L07, protocolos, isolamento e fila | [Execuções e ambientes](lab/README.md). IdP em loopback e motor PostgreSQL em WASM passaram; servidor PostgreSQL 17.12 aceitou duas conexões concorrentes e recusou fencing antigo. | Sem app nativo, API de produto ou carga real. |
| L08–L10, backup, sync e transporte | [Resultados](lab/README.md): restore lógico com escrita concorrente e verificação de blobs; conflito de revisões offline preservado; reconexão com histórico fora do transporte. | Bancadas sintéticas; sem PITR, produto, clientes nativos ou proxy. |
| L11, ordem do cursor no PostgreSQL | [Ensaio](lab/README.md#l11--cursor-não-pode-seguir-a-sequência-de-inserção): ID sequencial perdeu commit tardio no delta; contador transacional por stream preservou ordem com teste de rollback. | Sem escala, expiração de cursor ou produtos. |
| L12, artefato editável | [Numa real](lab/numa/README.md) grava, edita e reabre Markdown em três processos. Duplicata e hash antigo foram recusados; fonte preservada. | Armazenamento local de pasta; autoria declarada pela fixture, sem autoridade Mai/Eco, UI ou sync. |
| L13, backup selado | [Restauração sem origem](lab/README.md): 8 referências recuperadas, dois blobs preservados na coleta controlada e pacote incompleto recusado. | Mesmo host, sem GC concorrente, perda física, S3 ou PITR. |
| L04, release Hub | APK público dev.21 baixado e SHA-256 comparado com manifesto e API; controle negativo com um byte alterado rejeitado. [Evidência e limites](03-Clientes-distribuicao.md). | Integridade dos bytes, não assinatura de produção, instalação nem distribuição do Eco. |
| Baseline de sandbox | `bwrap 0.12.0`, unshare do ambiente bloqueado pelo host, cf. índice. | Não rodar ferramenta fora de isolamento para mascarar; estado da Qnax não foi medido. |
| Baseline de governança | `dotnet run tests/consistency/Check.cs` com SDK 10.0.404, 22 checks passaram. Advertências de histórico raso, snapshot de issues ausente e consequências pendentes DEC-0031/0041/0057/0061/0064. | CI oficial usa histórico completo; não confundir a execução local com portão G3 ou testes funcionais. |
| Baseline executada dos produtos | Hub.Core 280 PASS; Urbe.Core 1.904 PASS; Mai 41 PASS + 5 SKIP (bwrap). Execução direta dos assemblies após build; teste CLI pode bater no IPC restrito. | Sem dispositivo, UI de cliente ou prova vertical. Fantasy: 91 PASS após corrigir cache e modo de build da bancada, sem UI. Suposta falha de Lunet era anterior à suíte; o piloto P6-4 passou oficialmente, sem comprovar jogo ou E-13. |

## Matriz de rastreabilidade e provas antes de G2

A [rastreabilidade individual](09-Rastreabilidade.md) complementa a visão abaixo. IDs são os da [matriz T0](../eco-foundation/10-Validacao.md), não uma matriz de autoridade concorrente. Cada cenário precisa de dados sintéticos e controle negativo pré-definido. Evidência de sucesso em laboratório não substitui a jornada real com os clientes quando esta for o requisito.

| Requisito | Fatia/contrato | Prova e oráculo | Estado |
|---|---|---|---|
| E-01/E-07 | Identidade, OIDC/PKCE | Dois clientes nativos e APIs de teste com audiences exclusivas; uma conta, rejeição da credencial trocada, nova operação negada após revogação, edição offline segue. Medir p95 e RSS do IdP. | L05 parcial: IdP real + clientes simulados; não executada nos clientes nativos. |
| E-02/E-03 | Sync/vault | Android SAF e desktop fazem edit/edit, rename/delete, Unicode/case, offline prolongado. Deltas convergem preservando conteúdo e IDs, cópias explícitas e sem ressurreição. A/B merge explícito e CRDT para mesmo corpus. | L09 parcial: duas réplicas SQLite e autoridade sintética com conflito preservado, idempotência e tombstone. Sem HTTP/PostgreSQL, SAF, clientes de produto ou CRDT. |
| E-04/E-12 | Blob e restore | Fonte derivada, blob grande, disco cheio, restore novo com referências, manifest e hashes idênticos, medir RPO/RTO. DB e mídia cruzados com escrita ativa, histórico/tombstone e efeitos externos pausados. | L01 e L08 parciais: snapshot lógico PostgreSQL enquanto 8 escritas confirmam; restore em segundo cluster e 2 controles de blob. PITR, retenção e fluxo de produto pendentes. |
| E-05 | Commit/consistência | Dois processos competem sobre única restrição com mesmo/esforços diferentes, oráculo no banco de domínio; um commit ou conflito inequívoco, nunca dupla cobrança/estoque. | L07 passou no oráculo de claims entre duas conexões; domínio real e carga seguem não demonstrados. |
| E-06/E-16/E-20 | Tenant, classificação e grants | Verificar principal A/B, resolução, mensagem, resultado, notificação, export e provedor. Revogar ação e revalidar antes de executar e antes de devolver resultado histórico; payload sintético sem segredos. Falha fechada no cliente e no servidor. | L06 parcial para role/SQL; controles integrados de app, Fantasy e provedor não executados. |
| E-08 | Execução e retomada | Queda real entre reserve/execute/commit/checkpoint; lease/fencing e idempotência; efeito externo indeterminado vira reconciliação. Oráculos contam saída/uso, inclusive orçamento sem efeito. | L01/L02 parciais; L03 falhou. |
| E-09 | Offline independente | Numa cria/edita, Lunet cria/compila/testa local com toolchain, Fantasy abre campanha e Hub mostra cache marcado, sem Hub/Mai ou rede; Mai mostra remoto indisponível sem enganar. | Não testado na jornada composta. |
| E-10/E-11 | Artefatos/migração | Detetar arquivo alterado e certificado incompatível; instalar/versionar em ambientes sintéticos, preservar vault/projeto/organização/campanha; rollback em cópia, dados persistem. | L04 parcial, instalação/assinatura/migração não testadas. |
| E-13/E-14 | Composição por capability | Primeira prova Hub→Numa→worker→Mai→Numa, depois Numa→Mai→Lunet→Fantasy, e tarefa surpresa com contrato congelado. `evidence.attach` só à revisão autorizada: alteração produz stale/conflict, revogação forbidden, nunca reanexa à nova revisão nem publica. Auditor verifica digest, história da execução, autoria e grant. | Não comprovada; L02 não substitui execução com IA real. |
| E-15/E-17/E-18 | Extensão, regras, licenças | Inserir Fantasy via catálogo e manifesto sem alterar clientes; regra inválida rejeitada antes de agir, licença incompatível impede redistribuição. | Não executado. |
| E-19 | UX e operação | Tarefas de ponta a ponta em cada superfície que se declara suportada, prints reais, acessibilidade, toque/teclado, p95/CPU/RSS e devolução de erro recuperável. | Baselines separados; sem prova iOS, web ou aparelho desta missão. |

## Primeira fatia vertical e critérios

1. Preparar **tenant totalmente sintético** e um documento Numa criado no fluxo real. Fixar [identidade e grants](02-Arquitetura-candidata.md), contrato de sessão por audience, resource-ref, job e recibo N/N−1. Hub facilita login; Numa funciona sem Hub. Marcar E-01/02/06/07/09.
2. Mensagem envia pedido de artefato com grant explícito e referência a revisão fixa. ACK significa mensagem persistida, não execução. Deixar o app fechado depois do pedido. Worker executa com ferramenta autorizada, decide internamente (sem receita/trabalho feito por outro agente), registra efeito e resume o job após reinício. Se exigir provedor pago, separar autorização e orçamento, sem execução até a liberação aplicável.
3. Reabrir Numa e consultar o artefato canônico; a Mai vê referencial de missão só com grant/organização corretos. Revisor recupera o mesmo artefato por hash, não o edita. Revogar grant e verificar no próximo lookup/efeito, incluindo projeção atrasada, sem presumir recall de cópia legítima. Fazer run controle sem sabotagem; repetir com falhas e rótulos de causa.
4. E-13 depende também da passagem autorizada em Lunet/Fantasy; E-14 seleciona missão inédita **depois** de marcar os contratos. Nenhum especialista pode pré-semear resultado ou prestar socorro durante a execução. Se o próprio produto tentar e não conseguir, registrar a etapa; sem tentativa verificável, NÃO COMPROVADO.

## Plano de produção executável, condicionado aos gates

| Ordem / responsável por domínio | Dependência e trabalho | Saída/degrau e rollback |
|---|---|---|
| P1 Plataforma + Hub/Identity | A/B IdP e sessões, audiences, grants, backup e UX login nativo; reconciliar Binder e catálogo existente. | G1→lab→revisão da fatia→G2 se autorizado. Manter instalação direta e experiência offline; login remoto feature-gated. |
| P2 Numa + Mensagens + dados | IDs/migração reversível, SQLite outbox e Markdown/SAF, cursor por audiência, publicação com revisões, blob, restore. | Provar E-02–07/09/11/12, três clientes de laboratório e API N/N−1. Manter conteúdo no formato original; desligar sync não apaga alterações. |
| P3 Mai + execução | Fencing, autorização no uso, orçamento atômico, memória recuperável com ACL pré-ranking, outbox e APIs de modelos, telemetria com redaction. | Controlar falhas reais com sandbox compatível; auditar efeitos indeterminados. Não lançar fallback pago nem migração de loop. |
| P4 Lunet + Fantasy | Adapter de projeto e campanha, classificação, entrega/export real, leases só autorizados, prova de duas integrações sem acesso SQL cruzado. | Registrar proveniência/license, jogo/campanha verificáveis por revisores e prova surpresa. Reverter integração sem invalidar formatos locais. |
| P5 Distribuição + operação | Provas clients por superfície, recuperação, segurança, custo, migração de versões e entitlements devidamente autorizados. | G3 pelos checks de estado combinado e integrador; G4 por artefato verificável e estágio do proprietário. Nenhum deploy/assinatura/portão nesta issue. |

### Backlog imediato dentro de #1103

- Completar laboratório do IdP/PKCE, PostgreSQL e refresh/revogação cross-domain; medir alternativas representativas, incluindo custo operacional. Fixar alvo Linux descartável que permita isolamento e rodar limites. Não parar as demais provas pela restrição desta máquina.
- Rerodar as jornadas de recuperação com restore sob escrita e efeito externo reconciliável **benigno**, validar contenção e orçamentos sem gasto.
- Testar interfaces, portable data, direitos e distribuição só com os toolchains e ambientes autorizados. Fechar os oito ECO-DP com contraprovas ou impedimento explícito; emitir ADR apenas conforme processo.
- Solicitar revisão independente de reconstruibilidade, registrar perguntas/lacunas, corrigir e atualizar handoff; só então preparar a entrega para integrador. Este PR é checkpoint, não aceite integral.
