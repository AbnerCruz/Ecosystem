# 11 — Reconciliação do dossiê Numa com a direção Eco (complemento)

**Data:** 05/12/2026. **Natureza:** complemento. Os arquivos [00](00-Indice.md) a [10](10-Mandato-Numa-1.0.md) permanecem **inalterados**, inclusive o `00-Indice.md`, que por isso não aponta para este arquivo (ver §1.4). Este documento só acrescenta: precedência, glossário, delta por documento, e a reconciliação com [ADD-0038](../../../governance/addenda/ADD-0038-fundacao-eco.md), [13-Numa](../../../eco/13-Numa.md) e [17-Contratos](../../../eco/17-Contratos.md). Continua em [12](12-Requisitos-gates-e-estado-Eco.md): requisitos NUM-R, estado do código, cobertura §10.4, gates e lacunas.

**Missão:** #1095, frente Numa (Issue #1097). **Base desta revisão:** checkpoint remoto `16d813446520aa4ea0548de1af293a0c45ff95e5`, descendente de `main` `69838fca778c9f46d09de7b7577e37d4a96384b8` (#1094 integrado). **Nenhum teste, build ou CI foi executado nesta revisão; nada aqui alega G1, G2, CI ou DEVICE.** Este complemento e [12](12-Requisitos-gates-e-estado-Eco.md) foram estendidos para registrar os aceites propostos de Mensagens e autoria nativa; ver [13-Numa](../../../eco/13-Numa.md).

**Legenda:** **[main]** existe na main e foi lido; **[teste-declarado]** existe teste, não executado; **[candidata]** proposta deste complemento, não normativa; **[não testado]**; **[lacuna]**. Cada afirmação relevante é rotulada FATO / INFERÊNCIA / PROPOSTA. Citações `NN:linha` são do dossiê (`NN` = arquivo 00–10) salvo indicação; `E/13`, `E/17`, `E/18` = `docs/eco/13-Numa.md`, `17-Contratos.md`, `18-Transicao.md`.

Insumo: [investigação](../../../eco/investigacao-claude-1095/numa-investigacao.md). Ela leu 01–08 só por trechos; **esta reconciliação releu integralmente 00–10** e corrige/precisa pontos da investigação onde indicado.

---

## 1. Precedência e uso deste complemento

### 1.1 Ordem de autoridade para o Numa (FATO, a partir das fontes)

1. Decisão registrada do proprietário e MANIFEST/NN (hierarquia em AGENTS.md §3). ADD-0038/DEC-0072 é decisão do proprietário (ADD-0038:3).
2. [ADD-0038](../../../governance/addenda/ADD-0038-fundacao-eco.md) e [docs/eco/README](../../../eco/README.md) (direção e destino; "arquitetura técnica candidata", README:3,16 e E/18:44).
3. [docs/eco/13-Numa.md](../../../eco/13-Numa.md): semântica de integração ao Eco (NUM-E01–E07).
4. **Produto Numa:** [10-Mandato](10-Mandato-Numa-1.0.md) (10:6 prevalece sobre as recomendações de escopo e arquitetura de 00–09) e 00–09 como evidência/histórico (00-Indice.md:41; 10:6).
5. Método: [protocolo](../../../governance/protocolo-estudo-desenvolvimento.md) §10, "única autoridade do método" (ADD-0038:8; E/README:16). O dossiê Numa é "referência de cobertura" (protocolo:75), **não arquitetura obrigatória** (AGENTS.md §1).
6. Este complemento: **[candidata]**, subordinado a todos os itens acima; não cria decisão. O que exige decisão do proprietário aparece em §9 como decisão pendente proposta.

### 1.2 Três formulações de "autoridade" (reconciliadas)

| Formulação | Fonte | Escopo |
|---|---|---|
| "autoridade de produto" | 10:6; E/13:3 | O que o Numa deve ser (mandato). |
| "referência de cobertura" | protocolo:75 | Profundidade esperada de um dossiê de fundação. |
| "não arquitetura obrigatória" | AGENTS.md §1; protocolo §10.4 | Outros produtos não copiam a arquitetura do Numa; e o próprio Numa 1.0 não é obrigado a manter a do protótipo (10:14,16). |

INFERÊNCIA: são compatíveis se lidas por escopo (produto / método / arquitetura). Nenhuma contradição real.

### 1.3 Regra de conflito interno ao dossiê (FATO)

10:6 declara que o mandato atualiza 00–09. Logo: 09:7 ("Não iniciar uma reescrita integral") está **superado** por 10:14-16,32; as fases 0–8 de 09:99-111 são hipóteses de engenharia (10:32; 09:99 já diz "proposta, não implementação aprovada"). Registrado como histórico, sem apagar (protocolo §10.4: preservar decisões rejeitadas).

### 1.4 Por que este arquivo não está no índice (FATO / PROPOSTA)

FATO: 00-Indice.md lista 01–09 na tabela (:9-17) e cita o 10 só no rodapé (:41); o 00 aponta `apps/urbe` (:3). A instrução da frente é preservar 00–10 byte a byte. **Feito neste complemento:** descoberta pela porta atual [`README.md`](../README.md) e por [13-Numa](../../../eco/13-Numa.md), que aponta para 11, 12 e para a revisão independente em `docs/eco/revisao-1095/`. O índice da fundação já lista 13-Numa; esse caminho preserva o índice histórico 00 sem editar 00–10.

### 1.5 Ambiguidade de "dossiê" (FATO / PROPOSTA)

FATO (versão inicial, já corrigida): uma versão anterior de [E/README](../../../eco/README.md) chamava o pacote [docs/proposals/eco-foundation](../../../proposals/eco-foundation/00-Indice.md) de “Dossiê de estudos 00–11”; o título atual usa “Fundação Eco — estudos 00–11”, cujo item 11 é `11-Mandato.md`. O [E/18 atual](../../../eco/18-Transicao.md) também qualifica o mapeamento Numa/Urbe pelos estados técnicos observados e esclarece que `apps/numa-dinamico` não é um segundo app/runtime distribuído. Os documentos Numa 00–10 continuam sendo o dossiê original do produto. Este arquivo tem o número 11 por continuidade do diretório, não do pacote Eco. **Pendência futura:** manter caminhos e referências inequívocos e decidir a numeração deste complemento mediante governança (DP-NUM-07), sem inferir Products distintos a partir de caminhos históricos.

---

## 2. Glossário e equivalência de termos

### 2.1 Numa × Urbe (FATO)

| Termo | Significado reconciliado | Fonte |
|---|---|---|
| **Numa** | Identidade pública do produto de autoria, conhecimento e computação | ADD-0038:6; E/13:3; E/18:57 |
| **Urbe** | Nome histórico; **não é outro produto**. Permanece em caminhos, ID técnico (`urbe` em ecosystem.json), pacotes (`app.urbe.csharp`) e no vault (`.urbe/`) | E/13:3; E/18:57 ("Nomes públicos não alteram IDs") |
| **Numa Dinâmico** | Nome do plano/estudo de reconstrução; 1.0 = "primeira versão estável" | 10:16; docs/product-plans/numa-dinamico/README.md |
| **Protótipo** | Última versão prototipada, cliente C# `apps/urbe/csharp`, beta 70 | 10:14; README do plano |
| **Eco** | Identidade do ecossistema; Hub é o app de acesso | ADD-0038:6 |

Regra de leitura: onde 00–10 dizem "Urbe" ou "apps/urbe", ler "o produto Numa em sua implementação histórica" **[candidata]**. O dossiê original mistura os nomes (00-Indice.md:3 "apps/urbe"; 10:5); nenhuma contradição semântica, só de nomenclatura.

### 2.2 Taxonomias de referência (reconciliação, sem autoridade duplicada)

As modalidades de `ResourceRef` têm uma única definição canônica em [17 — Contratos e estados de plataforma](../../../eco/17-Contratos.md). O Numa consome esse contrato e não cria uma enumeração paralela. O contrato estabelece seis modalidades: viva, histórica, cópia independente, derivação com proveniência, snapshot de execução e vinculação bidirecional explicitamente autorizada. A referência também pode conter seletor de escopo/instante; seletor é parâmetro de resolução, não uma sétima modalidade. Estados do recurso e da referência continuam sendo os definidos em 17.

Reconciliação dos termos históricos de Numa 06:82–87 e 09:95, mantidos aqui apenas como mapeamento informativo, não como decisão: “viva” mapeia para modalidade viva; “contextual” é resolvida por modalidade viva ou histórica parametrizada por seletor, conforme contrato e autoridade do recurso; “fixada em revisão” corresponde a referência histórica; “exportação congelada” pode ser representada por snapshot quando a semântica exigida é conjunto consistente de revisões e dependências. Cópia, derivação e vinculação não têm equivalentes diretos nos textos 06/09 e devem seguir as definições de 17. O Numa não infere equivalência de direitos ou propagação de revogação a partir desse mapeamento. Política de retenção e validade de revisões permanece requisito/prova futura, não decidida por esta reconciliação.

### 2.3 Termos de dados

| Termo | Definição para este complemento | Fonte |
|---|---|---|
| Vault | Pasta real do usuário, fonte de verdade das notas | 08:34; E/13:8 ("ID estável, arquivos reais") |
| Recurso (Eco) | provider/tipo/ID/revisão/seletor; nunca caminho ou e-mail como identidade | E/17:34 |
| ID semântico (Numa) | ID estável de valor, entidade, campo e escopo | 09:47; 05:201 |
| Autoridade | Única fonte canônica de um conceito (NN-001); projeções declaram sua fonte | AGENTS.md NN-001; 09:89 |
| Capability | Contrato com ID estável, versão, provider, inputs, outputs, erros, permissões, lifecycle, compatibilidade | NN-006; E/17:26 |
| Grant | Concessão: destinatário, recurso, ações, expiração, orçamento; revalidada a cada operação | E/17:37 |

**[lacuna] L-01:** o mapeamento "ID semântico do Numa = ID de recurso Eco?" não está definido em nenhuma fonte. 05:201 exige separar identidade, nome, origem e revisão; E/17:34 define recurso; a ponte é requisito NUM-R04 (ver [12](12-Requisitos-gates-e-estado-Eco.md)).

---

## 3. Delta por documento 00–10

Classificação: **coerente** (compatível, sem ação) · **ampliado** (a direção Eco acrescenta algo; o texto original segue válido) · **superado** (texto original substituído por decisão posterior) · **contraditório** (conflito com norma vigente, exige decisão). Todos os rótulos são INFERÊNCIA deste complemento sobre texto **[main]**.

| Doc | Trecho (caminho:linha) | Situação | Delta |
|---|---|---|---|
| 00 | 00-Indice.md:3 "não é ordem de implementação"; :41 | superado em parte | Mandato (10) e ADD-0038 autorizam direção; implementação segue G2 (protocolo §10.3). Nota 10 só no rodapé (:41). |
| 00 | 00-Indice.md:3 `apps/urbe` | ampliado | Nome público é Numa (§2.1). |
| 00 | 00-Indice.md:34-36 (invariante: texto comum, arquivos reais, identidade das fontes) | coerente | Casa com E/13:3 "não impor o banco ou a IA para escrever uma nota". |
| 01 | 01:7,126 (não é planilha completa; lacunas: grade, XLSX, joins, recálculo) | coerente | Eco não toca capacidade computacional. Lacunas continuam hipóteses (01:126 "não são ordens de implementação"). |
| 01 | 01:45 `query_data` leitura com proveniência | ampliado | Candidata a capability de **consulta** com proveniência (NUM-R16, uso por Mai: §7). |
| 02 | 02:143-153 (barreiras: sync multiusuário, identidade corporativa, permissões por cargo, auditoria, governança de IA = "Crítica"; "permissões locais ... não equivalem a autorização multiusuário") | ampliado / superado como "pergunta aberta" | Conta Eco, grants e sync (E/17) endereçam as barreiras no **desenho**; nenhuma está implementada. Permanece verdadeiro que permissões de plugin ≠ autorização multiusuário. |
| 02 | 02:155-167 (potencial comercial, segmentos, "piloto local e complementar") | lacuna de reconciliação | Mai (organizações; sem Corp, ADD-0038:3) assume organização do trabalho. Onde fica "uso empresarial" do Numa × Mai não está dito (DP-NUM-06). |
| 02 | 02:65 (plugins: painéis, botões, estado, eventos, permissões) | coerente | Permissões locais permanecem; delegação entre pessoas/agentes é camada nova (§6). |
| 03 | 03:83-85 (SAF/SQLite; "não usar arquivo SQLite em rede ... avaliar sincronização/conflitos ou cliente-servidor") | ampliado | Pergunta respondida só em direção: "operações tipadas, transações e validação; não copiar SQLite ativo" (E/13:9). Tecnologia segue aberta (E/18:69 "SGBD/storage", "sync por tipo"). |
| 03 | 03:73-81 (índice × banco do usuário × cache; "não migrar notas para SQL") | coerente | Mesma classificação serve para sync (§5). |
| 03 | 03:53,55 (Inspector não bypassa validação) | coerente | E/13 NUM-E04: toda operação passa pelas invariantes do editor. |
| 04 | 04:98 `IAssistantCodeRunner`; 04:100 plano Wasmtime (DEC-0066 B/ADR-0051) | coerente, **dois eixos de execução** | Execução isolada **local** (04) × `Job`/worker isolado **remoto** (E/17:31,37; E/18:69 "execução remota"). Unificação conceitual é [lacuna] L-02. |
| 04 | 04:102-114 (Numa × Lunet; "estudar compartilhamento da infraestrutura de edição de código") | **tensionado** | ADD-0038:6 define Lunet Hub com IDE code-first. Compartilhar editor só via Extraction Review NN-022 (§8). |
| 05 | 05:7-9 (@PersonagemA; referência resolvida no contexto de leitura) | coerente | Comportamento obrigatório de 10:40; sintaxe não aprovada (09:166; 05:60). |
| 05 | 05:180-201 (escopos vault/projeto/nota/bloco; identidade ≠ nome) | ampliado | Precisa mapear para recurso Eco (L-01). Escopo "projeto" ainda indefinido (05:190). |
| 05 | 05:215 (segurança: não usar `Replace` global) | coerente | |
| 06 | 06:82-89 (viva/contextual/histórica/congelada) | ampliado | Taxonomia diverge de E/13 (§2.2). |
| 06 | 06:91-102 tabela "Progresso de estudo: Pessoal"; "Memória privada de agente: acesso controlado" | coerente | E/13:12 "Estudo e memória pessoais por padrão". |
| 06 | 06:106 (não regenerar mídia automaticamente) | coerente | |
| 07 | 07:27 (Ink & Switch: "sincronização é projeto próprio") | coerente | E/18:60-61 acrescenta Automerge, Nextcloud, Syncthing (05/12/2026); 07 permanece evidência de 27/11. |
| 07 | 07:91-93 (SQLite/SAF/WAL/backup) | coerente | Prova NUM-R12. |
| 07 | 07:103-120 (experimentos antes da decisão) | coerente | Base dos aceites dos requisitos (§12). |
| 08 | 08:7 (431 C# impl.; 483 testes; leitura seletiva) | datado | Auditoria do protótipo anterior, **não** cobre Qnax, concorrência/CI nem contratos Eco (E/18:48 T1 exige "auditoria integral atualizada"). Seletiva por declaração (08:7). |
| 08 | 08:49 (`VaultIdentity`, `NoteLibrary` IDs, datas, pastas) e AGENTS.md §1.2 (`.urbe/notas.json` autoridade única) | **tensão de autoridade** | Dois candidatos a autoridade de ID: registro do vault vs recurso Eco (DP-NUM-03; NN-001). |
| 08 | 08:80-90 (caminho de escrita de plugin diferente do comum) | coerente, **FATO confirmado [main]** | `PluginHost.WriteNoteAsync` (apps/urbe/csharp/src/Urbe.Client/PluginHost.cs:174-185) grava e chama `RefreshNotes`, sem `RecordSaved`/`SaveHistoryAsync`/`NoteSaved` (grep sem ocorrências no arquivo). Reforça NUM-E04: operações pelas mesmas invariantes. Efeito em runtime **[não testado]**. |
| 08 | 08:160-162 (revisão SHA-256 de fontes; estado pessoal) | coerente | Precedente útil para histórica/snapshot e blobs verificados (E/13:10). |
| 08 | 08:166-168 (`AiAuthoredWrite`, aprovações; futuro: ferramentas semânticas) | ampliado | Base para capabilities com permissão e proveniência (§6-7). |
| 09 | 09:7 (não reescrever) | **superado** por 10:16,32 | |
| 09 | 09:93 (valores privados não globais), 09:96-97 (plugins/IA sem acesso irrestrito) | coerente | Deny-by-default (NN-016) estendido a grants (§6). |
| 09 | 09:99-111 (fases 0–8) | hipótese; ampliada | Nenhuma fase cobre sync, conta, grants, capabilities públicas. Pontos de integração propostos em §5-§7 e [12](12-Requisitos-gates-e-estado-Eco.md) §3. |
| 09 | 09:132 (aparelho-alvo moto g32; evidências headless/CI separadas) | **contraditório com ADD-0035** em parte | Ver §9 DP-NUM-02. |
| 10 | 10:14-16 (reconstruir a partir de fundamentos) | coerente com E/13:17 NUM-E07 | Preservação de dados da beta 70 é requisito (NUM-R11). |
| 10 | 10:44 (sem código antes do gate de entendimento) | coerente | Reforçado por protocolo §10.3 G2 e E/18:44. |
| 10 | 10:95 (Android prioritário; desktop "conforme escopo") | ampliado | NUM-E01 faz da continuidade celular→desktop requisito. |
| 10 | 10:98 (não impor SQLite/Power Fx/NCalc/Wasmtime) | coerente | E/13:17 "provar ... antes de escolher tecnologia". |
| 10 | 10:93-94 tabela (IA e agentes; extensibilidade) | ampliado | Capabilities descobríveis para agentes externos (Mai). |
| 10 | 10:118 (Android: APK em aparelho "quando disponível") | **contraditório em potencial** | AGENTS.md ADD-0035 (sem etapa de validação no aparelho). DP-NUM-02. |
| 10 | 10:121 ("Versão estável, sem sufixo beta ou alpha") | **contraditório** | ADD-0034: estágio é exclusivo do proprietário. DP-NUM-01. |
| 10 | 10:102-103 (preservar protótipo por commit/tag; sem apagar dados) | coerente | Tag `urbe-csharp-v2.0.0-beta.70` citada no README do plano; restaurada por `restore-tags.yml` (não verificada no remoto). |

**Ausência material (FATO por leitura integral):** 00–10 **não mencionam** Hub, conta, grants, Mai, Fantasy, capabilities públicas ou colaboração entre pessoas. Lunet aparece apenas em 04:102-114 (tabela Numa × Lunet) e 04:128 (pilares). "Colaboração" aparece só em 08:176 (planos 2.5/2.6, "memória/colaboração", sem detalhe) e 07:27/139 (Ink & Switch). Esse é o delta principal e é tratado nas seções seguintes.

---

## 4. Identidade Eco e conta

FATO: o Numa atual não tem conta; identidade é o vault (`VaultIdentity`, 08:49) e o dispositivo. Conta Eco única é decisão do proprietário (ADD-0038:6), "operações online" apenas (ADD-0038:11).

| Aspecto | Direção (fonte) | Proposta [candidata] |
|---|---|---|
| Conta | Conta Eco única; SSO nativo não é do Numa (E/18:61 RFC8252/9700; E/17:37) | Numa **consome** identidade (cliente OAuth/PKCE por audience); não implementa IdP. |
| Local-first | NN-003/023; E/13 NUM-E06 | Conta ausente **não** impede abrir, editar, salvar, exportar, backup. Conta só habilita sync, convites, grants a terceiros. |
| Dispositivo | `device` em Identity (E/17:22) | Dispositivo é par (journal local + réplica), não identidade de recurso. |
| Pessoa × agente | grants a "pessoas/agentes" (E/13 NUM-E03) | Agente é participante autenticado, nunca root; não lê credenciais/outro tenant (E/17:40). |
| Segredos | AGENTS NN-016; E/13:11 | Tokens e chaves de provedores de IA **não sincronizam** como preferência; cofre nativo por plataforma. |
| Vault ↔ conta | NN-001 | Vault tem ID próprio; associar a uma conta é **vínculo revogável**, não nova identidade do vault (L-01, DP-NUM-03). |

Falhas a especificar (NUM-R04/R05): conta revogada; dispositivo perdido; troca de conta no mesmo vault; vault aberto por duas contas.

---

## 5. Sincronização por semântica de dado; banco × sync

### 5.1 Semântica por tipo (de E/13:6-13 + 03/05/06/08)

FATO: E/13 lista sete linhas sem tecnologia. Esta tabela as expande com a fonte local no dossiê e a política candidata. **Tudo [candidata]; tecnologia de sync é decisão aberta (E/18:69).**

| Tipo de dado | Fonte local (dossiê) | Unidade de operação / conflito (candidata) | Nunca sincroniza |
|---|---|---|---|
| Nota (texto/Markdown) | arquivo real, 08:34,49 | Revisão por nota; divergência **preservada** como duas versões visíveis (E/13:8 "conflito preservado"); merge textual só quando seguro | Rascunho do editor e `_contents` (08:64,106: projeções, não autoridade) |
| Objeto/entidade/tipo | arquivos estruturados (05:151-162) | Operação tipada por campo com revisão esperada (03:55; 09:96); conflito por campo | Resultado derivado (05:162 "projeção descartável") |
| Referência | ID + modalidade (§2.2) | Atualiza com renomeação; referência quebrada vira estado "ausente" (E/17:39), nunca zero/vazio silencioso (09:94) | — |
| Banco do usuário | candidato SQLite (03:20-33; 07:91) | **Journal de operações tipadas**, não arquivo; snapshot consistente para restore (03:85) | Arquivo SQLite ativo/WAL (E/13:9) |
| Anexo/mídia | arquivos | Blob verificado por hash, origem/licença, disponibilidade offline seletiva (E/13:10; E/17:29,37) | Cache local, miniaturas |
| Preferências | arquivos de configuração (08:172) | Semânticas portáveis sim | Caminhos físicos, tokens, caches (E/13:11) |
| Estudo, memória | estado pessoal (08:160-162; 06:98,100) | **Pessoais por padrão**; compartilhar é grant explícito (E/13:12) | Memória privada de agente salvo grant |
| Publicação | exportação (08:140+) | Snapshot consistente com origem rastreável; export não reescreve história (E/13:13) | — |
| Vault metadata | `.urbe/notas.json` (AGENTS §1.2; 08:49) | Depende de DP-NUM-03 | `.urbe/mapa.json`, `.urbe/mundo.json` (nunca reescritos, AGENTS §1.2) |

### 5.2 Banco do usuário × sync

PROPOSTA [candidata]: manter a classificação de 03:73-81 (índice derivado / banco autoritativo / cache). Só o **banco autoritativo** exige sync de operações; índice e cache reconstroem-se na réplica. Perguntas abertas (provas, nenhuma executada **[não testado]**): SAF sem locking/fsync (03:85; 07:91); WAL/backup consistente (07:93); transação SQLite × arquivo Markdown (07:93); CRDT×revisão por tipo (E/18:60; proposals/eco-foundation/06). Resultado esperado: matriz "tipo → política" **antes** de escolher SGBD/sync (E/13:17; E/18:69).

### 5.3 Princípios (derivados de E/13, E/17)

1. Leitura de estado comprometido, rascunho e snapshot de export são **políticas distintas** (08:106); sync só transporta estado comprometido.
2. Mutação com idempotency key e revisão pertinente (E/17:34); perda de ACK = retry idempotente; conflito preserva versões (E/17:37).
3. Rename/delete/case-sensitivity entre Android (SAF) e desktop são casos de prova (E/18:61 issues Syncthing citadas como relato, sem assumir causa).
4. Cabe a cada domínio ser dono do seu conflito; o Eco não resolve semântica de nota (E/13:3 "sem substituir o modelo semântico").

---

## 6. Grants e permissões delegáveis

FATO: hoje há permissões **locais** de plugin (08:172) e ferramentas de IA com aprovação (08:166). Nenhum grant entre pessoas existe no dossiê.

| Conceito | Eco (E/17:27,37; E/13 NUM-E03) | Numa [candidata] |
|---|---|---|
| Recurso concedível | vault, projeto, nota, objeto, coleção/banco, anexo, publicação | Granularidade mínima é decisão aberta; projeto (05:190) ainda sem semântica fechada. |
| Ações | ler, consultar, editar, exportar, publicar (NUM-E04) | **Leitura não implica escrita, nem redistribuição** (E/13:17). Exportar/redistribuir é ação separada. |
| Modalidade | viva / histórica / cópia / snapshot | Escolhida no preview da concessão (E/13:17). |
| Revogação | revalidada em **cada operação** (E/17:37) | Referência revogada → "sem permissão"; cópia/snapshot já entregues seguem política de direitos (L-03). |
| Delegação | "dono delega dentro da autoridade" (E/17:40) | Subconcessão limitada pela autoridade original; não amplia. |
| Agente | grants a agentes; aprovação por hash (E/15) | Agente externo vê só o que o grant cobre; não lê credenciais/root. |
| Auditoria | proveniência do resultado (E/17:37) | Registro local de quem leu/alterou o quê, sem ler conteúdo além do grant. |

**[lacuna] L-03:** efeito de revogação sobre cópia e snapshot já entregues; retenção e "revisão expirada" (E/17:39).
INFERÊNCIA: 09:97 ("SQL, plugins, JS e agentes não recebem acesso irrestrito") é a regra local equivalente e deve ser **preservada** quando a mesma operação vier de um grant remoto.

---

## 7. Capabilities descobríveis e uso por Mai, Lunet e Fantasy

### 7.1 Numa como provedor de recursos (E/13 NUM-E04/E05; E/17:26; NN-006/NN-007)

PROPOSTA [candidata]; **não define wire format nem API** (E/17:19 "exemplares, não API publicada"; congelar só após G2).

| Capability candidata | Operações lógicas (E/17) | Invariante | Fonte local |
|---|---|---|---|
| Resolver recurso | `Resource.resolve/list/ref` | Retorna recurso + revisão + proveniência; não vaza existência sem permissão | 08:160; 05:201 |
| Ler/consultar | `Capability.invoke` | Pura; sem efeito (09:92); `query_data` como precedente com proveniência (01:45) | 01:45 |
| Editar | `invoke` + revisão esperada | **Mesmo caminho do editor**: autoria protegida, undo, histórico, conflitos externos (09:96; E/13 NUM-E04) | 08:67-80 |
| Exportar/publicar | `invoke`, `Job` se longo | Snapshot consistente com dependências transitivas (09:95) | 08:140-150 |
| Estruturar (inspecionar/criar tipo/entidade) | `invoke` | Valida contra tipo; Inspector e IA usam o mesmo serviço (03:55; 08:168) | 03:53 |

Obrigações: cada capability com ID estável, versão, provider, inputs, outputs, erros, permissões, lifecycle e compatibilidade (NN-006); sem lógica `if host == X` (NN-007); teste de contrato em **dois hosts** se declarada multi-host (NN-007); descoberta **não** é autoridade (E/18:62 MCP "confused deputy"; audience, sem token passthrough).

### 7.2 Mai (E/15 MAI-E03; E/13 NUM-E05)

FATO: E/15 declara "consumir projeto Numa e operar Lunet por capabilities autorizadas". Sequência de E/13:17 resumida: selecionar projeto → preview da abrangência → destinatário/direitos/modalidade → conceder ou criar snapshot → Mai recebe **referência** → usa capabilities autorizadas → devolve artefatos por operações genéricas.
PROPOSTA: transferência por **manifesto** (recursos, revisões, dependências, direitos), resolvido pelo destinatário, sem fluxo dedicado Numa→Mai. Ausência de ferramenta no destinatário é **dado** (resultado "incompatível"), não gambiarra (E/15).
Falhas: referência quebrada/revogada diagnosticada (E/13:17); dependência não coberta pelo grant; direitos/licença impedem redistribuição (L-03).

### 7.3 Lunet e Fantasy

- **Lunet** (E/14): Numa pode ser fonte de recurso (texto, dados, mídia) para jogos e receber artefatos, sempre por capabilities; **nenhuma dependência direta Numa↔Lunet2D** (NN-002). Ver §8 para a IDE. Pela direção aprovada de Mensagens Eco (#1095, comentário 7445443416), a mesma identidade/conversa pode continuar entre Numa e Lunet sob visibilidade e grants válidos, sem exigir Mai aberta/instalada nem copiar para dois históricos autoritativos. Isso é composição genérica de comunicação/execução Eco; projeto, ferramentas, jogos e efeitos continuam sob autoridade Lunet. As capabilities de domínio do Numa só são consumidas quando descobertas e autorizadas; mensagens não são atalho para editar projeto Lunet.
- **Fantasy** (E/16): campanha/mundo/ficha e regras como domínio próprio; Numa pode fornecer notas/mapas/handouts como recursos referenciados com direitos. Pela mesma direção, Fantasy pode ser participante de uma conversa Eco e receber referência/artefato Numa somente se política, grant e direitos permitirem; Fantasy continua dono da autoridade de regras e dos dados privados de campanha/personagem. Não definir integração específica nova (E/17:40 "sem integração específica nova"). Fantasy é prova de extensibilidade: o Numa não ganha caso especial para ele. **[lacuna] L-04:** os complementos relevantes da frente Fantasy e seus protocolos precisam ser cotejados na revisão transversal; esta proposta não inventa capability Fantasy.

---

## 8. Tensão da IDE compartilhada com o Lunet

FATO: 04:102-114 sugere "estudar compartilhamento da infraestrutura de edição de código" e "não duplicar dois editores sem razão". ADD-0038:6 e E/14 definem o Lunet Hub com IDE code-first própria (sem Engine separado). A IDE do Numa é "opcional, não centro" (04:128; 10:98).

Posição reconciliada [candidata]: **duas IDEs, dois produtos.** Compartilhar um componente de edição de código exige Extraction Review NN-022: (1) complexidade removida; (2) consumidores reais (Numa e Lunet); (3) contrato estável; (4) custo de versionamento; (5) saldo positivo. Sem isso, o editor continua local (AGENTS.md §3 "feature nova nasce no Product"). `reuse_assessment` desta frente: `possible-candidate` apenas; não autoriza extração. Decisão arquitetural (NN-011) fica com ADR futuro.

---

## 9. Conflitos de governança: decisões pendentes propostas

Regra: o agente **não** resolve nem responde decisões do proprietário (AGENTS.md §3). As entradas abaixo são **propostas** para registro em `docs/governance/decisions.json` pela governança; **este arquivo não altera decisions.json**. Nenhuma cria "validação humana pendente" (ADD-0035).

| ID proposto | Conflito | Fontes | Alternativas | Efeito de não decidir |
|---|---|---|---|---|
| **DP-NUM-01** Estágio "1.0 estável" | 10:121 pede "versão estável, sem beta ou alpha" × ADD-0034: estágio alfa/beta/dev/estável é do proprietário, agente só incrementa número | 10:121; AGENTS.md (diretriz ADD-0034) | (a) proprietário define o estágio no G4; (b) 10:121 tratado como direção expressa já suficiente | Bloqueia só G4 (lançamento); não bloqueia estudo, G2 nem G3 |
| **DP-NUM-02** Evidência de aparelho | 10:118 e 09:132 (Android real, moto g32) × ADD-0035 (sem etapa de validação no aparelho e sem aprovações; não alegar CI/emulador como aparelho) | 10:118; 09:132; AGENTS.md (ADD-0035); NN-017 | (a) tratar como `known_issues` "não testado em aparelho"; (b) dispositivo opcional sem bloquear integração | Sem decisão, aplicar (a): registrar o não testado, nunca bloquear |
| **DP-NUM-03** Autoridade de identidade do vault/nota | `.urbe/notas.json` (`NoteLibrary`, AGENTS §1.2) × ID de recurso Eco (E/17:34) | AGENTS.md §1.2; 08:49; E/17:34; NN-001 | (a) notas.json segue autoridade, Eco **referencia**; (b) migração para registro Eco; (c) projeção declarada | NN-001 em risco se ambos virarem canônicos |
| **DP-NUM-04** Onde vive o código 1.0 | 10:14-16 reconstruir desde fundamentos × AGENTS.md §1.2 (cliente C# nativo em `apps/urbe/csharp`; "não criar outro cliente") × existência de `apps/numa-dinamico` (§12 do arquivo 12) e do workflow `numa-dinamico-ci.yml` | 10:16; AGENTS.md §1.2; E/18:57; NN-005/NN-011 | (a) evoluir em `apps/urbe/csharp`; (b) novo caminho `apps/numa-dinamico` com ADR; (c) híbrido | Precisa de ADR antes de qualquer scaffolding (G2) |
| **DP-NUM-05** Registro técnico e path `numa-dinamico` | E/18 corrigido já distingue Numa como identidade pública do Product, `urbe` como componente distribuído/histórico em `apps/urbe`, e `apps/numa-dinamico`/o dossiê como paths técnicos de naturezas diferentes; `ecosystem.json` não declara componente `numa-dinamico`, embora integrador/workflow o citem | E/18 (mapeamento corrigido); `ecosystem.json`; `.github/integrator/integrate.sh`; `.github/workflows/numa-dinamico-ci.yml` | Inventariar consumidores e decidir no futuro a autoridade do path/registro técnico, preservando distinção entre app/runtime e documentação/artefatos históricos; não pressupor dois Products | Path e registro permanecem pendentes (NN-001/021); CI refere componente sem declaração correspondente |
| **DP-NUM-06** Uso empresarial | 02:155-167 (potencial empresarial) × Mai (organizações) | 02; E/15 | (a) Numa só local/pessoal-colaborativo; Mai para organização; (b) pacotes empresariais Numa (02:125) | Escopo de NUM-R13..R15 e de grants "por departamento" |
| **DP-NUM-07** Numeração/nome deste complemento | "11" colide com `eco-foundation/11-Mandato` (E/README:6) | §1.5 | Manter, ou renomear | Só confusão de citação |
| **DP-NUM-08** Correção do README do plano | README do plano lista `estudo/`, `evidencias/`, `tools/`; **só existem** `README.md` e `dossie/` | docs/product-plans/numa-dinamico/README.md ("Organização"); `ls` | Criar pastas conforme gates ou ajustar o README | Documentação afirma estrutura inexistente (NN-021) |
| **Achado para a governança (sem decisão proposta sobre o conteúdo)** | Keystore de desenvolvimento versionado em `apps/numa-dinamico/tools/` (par `.keystore` + `.sha256`), introduzido no commit 9f72ab1e1 "bootstrap do integrador, CI e certificado (extreme)". AGENTS.md §7: publicação com chave de teste é proibida; outros produtos têm `*-dev.keystore` análogos referenciados em workflows | `ls apps/numa-dinamico/tools`; `git log -- apps/numa-dinamico`; AGENTS.md §7; `.github/workflows/urbe-csharp-mobile-release.yml:89`, `hub-ci.yml:75` | — | **O arquivo não foi aberto nem inspecionado nem alterado nesta frente**; apenas registrado. A classificação (chave de assinatura = classe `extreme`, ADD-0035) e o uso em release cabem à governança |

---

## 10. Standalone (NN-003 / NN-023)

FATO: E/13 NUM-E06 e ADD-0038:11 mantêm funcionamento local sem Hub; "rede/conta necessárias somente para operações online". O dossiê não depende do Hub (nem o cita).

PROPOSTA [candidata], por capacidade:

| Capacidade | Sem Hub / sem conta / offline |
|---|---|
| Criar/editar/salvar/recuperar notas, banco local, Inspector, cálculo, exportar, backup, IA com chave própria | **Deve funcionar** (NUM-E06; NN-003) |
| Distribuição/instalação/atualização do Numa | Independe da distribuição do Hub (NN-023); Hub pode ficar privado |
| Sync, convites, grants a terceiros, loja, execução remota | Exigem conta e rede; falha **explícita** ("indisponível"), nunca degradar o local |
| Capability para agentes externos | Só online/autorizada; a ausência não afeta o uso local |

Prova prevista: execução standalone em **nível A** (headless) para o núcleo e **B** (processo real) para empacotamento; aparelho fora de escopo de prova (DP-NUM-02). Todas **[não testado]**.

Prossegue em [12 — Requisitos, estado do código, cobertura e gates](12-Requisitos-gates-e-estado-Eco.md).
