# 12 — Requisitos NUM-R, estado do código, cobertura §10.4 e gates (complemento Eco)

Continuação de [11 — Reconciliação com o Eco](11-Reconciliacao-Eco.md). Dossiê 00–10 inalterado. Mesma legenda: **[main]**, **[teste-declarado]**, **[candidata]**, **[não testado]**, **[lacuna]**; FATO / INFERÊNCIA / PROPOSTA. Nenhum teste foi executado nesta missão; não há SDK .NET.

**Níveis de prova:** **A** headless/roteirizado (testes automatizados sem processo real); **B** servidor ou processo real; **C** IA real ou uso real; **D** humano/aparelho. Pela ADD-0035/ADD-0034, o nível D **nunca** é alegado por CI, headless ou emulador e **não** vira pendência bloqueante: o não testado entra em `known_issues`.
**Estado:** `proposto` (todos os requisitos abaixo são **[candidata]**, nenhum implementado, nenhum testado), exceto onde se diz **[main]** (comportamento do protótipo, lido, não executado).

---

## 1. Requisitos NUM-R

Fonte primária: [13-Numa](../../../eco/13-Numa.md) (E/13), [17-Contratos](../../../eco/17-Contratos.md) (E/17), mandato 10 e relatórios 00–09. A numeração NUM-R01..R24 parte da [investigação](../../../eco/investigacao-claude-1095/numa-investigacao.md) §3, com conteúdo reescrito após leitura integral. Não confundir com NUM-E01..E07 (E/13), que são os cenários de destino; cada NUM-R aponta o(s) NUM-E que atende.

### 1.1 Terminologia, identidade e autoridade

| ID | Fonte | Comportamento normal | Falhas / limites | Dependências | Aceite | Prova | Estado |
|---|---|---|---|---|---|---|---|
| **NUM-R01** Glossário único Numa/Urbe e dossiês | 11 §2.1, §1.5; E/13:3; E/18:57 | Documentação nova usa "Numa"; "Urbe" só para nome técnico histórico, com mapeamento declarado | Link para "dossiê" ambíguo (§1.5 do 11) | DP-NUM-07 | Revisor reconstrói a distinção sem ajuda; links com caminho completo | A (checagem documental) | proposto |
| **NUM-R02** Consumo das modalidades de referência | 06:82-87; 09:95; E/13 (NUM-E03); contrato canônico E/17 § ResourceRef | Numa usa as seis modalidades e seletores definidos uma única vez em E/17; não mantém enumeração própria. Mapeamento dos termos históricos em 11 §2.2 é informativo | seletor contextual ausente/incompatível; revisão expirada; direitos ou derivação não propagados | NUM-R04 | Cada modalidade/seletor tem resolução, estado e comportamento sob revogação, renomeação e retenção definidos no contrato, com aceites do Numa | A (testes de contrato) + decisão | proposto |
| **NUM-R03** Rastreabilidade do delta | 11 §3 | Cada linha do delta vira requisito, decisão ou nota | Delta desatualizado quando 00–10/Eco mudam | NUM-R20 | Matriz delta→requisito sem órfãos | A | proposto |
| **NUM-R04** ID semântico ↔ recurso Eco | 05:180-201; 09:47; E/17:34; AGENTS §1.2 `.urbe/notas.json`; NN-001 | Todo valor/entidade/campo/nota referenciável tem identidade estável distinta de nome, valor e caminho; mapeável a `provider/tipo/ID/revisão/seletor`; **uma autoridade por conceito** | Colisão de nomes; renomeação externa (08:49 "ambiguidade não deve inventar identidade"); dois registros divergentes | DP-NUM-03 | Renomear/mover/copiar/excluir/restaurar preservam ou diagnosticam referências; nunca caminho/e-mail como identidade | A; B quando houver registro Eco | proposto |

### 1.2 Sincronização por tipo (E/13:6-13; NUM-E01, E02, E07)

Cada requisito abaixo vale para um tipo de dado da tabela do 11 §5.1. Comportamento de falha comum: perda de ACK → retry idempotente; conflito **preserva todas as versões**, nunca descarta silenciosamente (E/17:37; E/13:8); sync indisponível não degrada o uso local (NUM-R18).

| ID | Tipo | Comportamento normal [candidata] | Falhas específicas | Aceite | Prova | Estado |
|---|---|---|---|---|---|---|
| **NUM-R05** | Nota e vault | Edição offline em um dispositivo, continuação em outro (NUM-E01); divergência vira duas versões visíveis; referências não se perdem | Edição simultânea; rename vs edit; delete vs edit; sensibilidade a maiúsculas (E/18:61); autoria protegida e conflito externo (08:51) | Cenários rename/delete/case/edição dupla resultam em dados preservados e diagnóstico, sem referência quebrada silenciosa | A (simulador de réplicas), B (dois processos); D fora do escopo | proposto |
| **NUM-R06** | Objeto, entidade, tipo | Operação tipada com revisão esperada; conflito por campo | Mudança de esquema concorrente; migração de tipo (05:106) | Duas edições em campos distintos mesclam; no mesmo campo, conflito exposto | A | proposto |
| **NUM-R07** | Referência | Resolve conforme modalidade; atualiza com renomeação | Alvo ausente, sem permissão, incompatível, revisão expirada (E/17:39) → diagnóstico explícito (09:94), nunca zero/vazio | Todo estado do E/17:39 tem apresentação e teste | A | proposto |
| **NUM-R08** | Anexo/mídia | Blob verificado por hash, origem e licença, disponibilidade offline seletiva (E/13:10) | Transferência parcial (não entra no catálogo, E/17:37); hash divergente; sem espaço | Reserva→upload retomável→verificação→commit; parcial nunca referenciável | A (fake de storage); B | proposto |
| **NUM-R09** | Preferências | Sincronizar só semântica; excluir caminhos físicos, tokens, caches (E/13:11) | Preferência que referencia caminho local; segredo vazando | Lista de campos classificada; teste negativo de segredo/caminho | A | proposto |
| **NUM-R10** | Estudo e memória | Pessoais por padrão; compartilhar é grant explícito (E/13:12; 06:98,100; 08:160-162) | Compartilhar sem querer; memória de agente com credenciais | Estado de estudo de A invisível a B sem grant | A | proposto |
| **NUM-R11** | Migração da beta 70 e reconstrução | Dados da beta 70 abrem na 1.0 sem perda; `.urbe/mapa.json` e `.urbe/mundo.json` não são reescritos (AGENTS §1.2); backup antes de migrar; recuperação de gravação interrompida (08:49; 10:116) | Vault parcialmente migrado; versão futura mais nova que o app | Fixtures da beta 70 migram e reabrem idênticos; migração reversível ou com backup | A (fixtures existentes de `apps/urbe/csharp/tests/fixtures` [main] como ponto de partida); C com vault real, **sem alterar dados reais do usuário** (10:116) | proposto |

### 1.3 Banco, publicação e recuperação

| ID | Fonte | Comportamento normal | Falhas | Dependências | Aceite | Prova | Estado |
|---|---|---|---|---|---|---|---|
| **NUM-R12** Banco do usuário × sync/snapshot | 03:20-33,83-85; 07:91-93; E/13:9 | Banco autoritativo só para seus registros; sync por **operações tipadas** com transação e validação; snapshot/backup consistente; **nunca** copiar arquivo ativo | SAF sem locking/fsync; WAL; transação banco × Markdown; interrupção no meio do backup | Provas isoladas autorizadas (T2 em E/18:49); NUM-R05 | Matriz tipo→política fechada; protocolo de snapshot/restore reproduz o estado; interrupção não corrompe | A (fake de FS), B (FS real; Android SAF real exigiria D, fora de escopo) | proposto; **sem baseline**: nenhuma dependência de SQLite no protótipo (§2) |
| **NUM-R13** Publicação como snapshot | 09:95; 08:140-150; E/13:13 | Publicação referencia revisões consistentes das dependências transitivas; origem rastreável; export não reescreve história | Dependência revogada ou expirada durante a export; exportadores divergentes (09:140) | NUM-R02, R07 | Fixtures PDF/DOCX/EPUB/HTML concordam; export com dependência revogada falha explícito | A | proposto |

### 1.4 Grants e permissões (E/13 NUM-E03; E/17:37)

| ID | Fonte | Comportamento normal | Falhas | Aceite | Prova | Estado |
|---|---|---|---|---|---|---|
| **NUM-R14** Concessão com preview | E/13:17; E/17:27,37 | Dono escolhe recurso, destinatário, ações, modalidade, expiração; vê **preview da abrangência** antes de conceder | Abrangência maior que a percebida (dependências transitivas); destinatário sem conta | Preview lista tudo que o grant cobre, incluindo dependências; recurso fora do preview inacessível | A, B | proposto |
| **NUM-R15** Revogação e leitura≠escrita | E/13:17; E/17:37,40 | Grant revalidado **em cada operação**; leitura não implica escrita nem redistribuição; delegação não amplia | Revogação durante operação longa; cópia/snapshot já entregues (L-03 do 11) | Operação após revogação falha com "sem permissão"; escrita com grant de leitura nega; subconcessão ≤ original | A, B | proposto |

### 1.5 Capabilities e uso por outros produtos

| ID | Fonte | Comportamento normal | Falhas | Dependências | Aceite | Prova | Estado |
|---|---|---|---|---|---|---|---|
| **NUM-R16** Capabilities do Numa | NN-006/007; E/17:26; E/13 NUM-E04; 11 §7.1 | Ler, consultar, editar, exportar, publicar e estruturar expostos como capabilities com ID, versão, provider, inputs, outputs, erros, permissões, lifecycle e compatibilidade; **todas passam pelas mesmas invariantes do editor** (autoria protegida, undo, histórico, revisão esperada, conflitos) | Escrita direta em arquivo/banco contornando invariantes (precedente observado: `PluginHost.WriteNoteAsync`, [main], sem registro de histórico/evento, 11 §3); versão incompatível | NUM-R04, R15; **G2 antes de congelar wire format** (E/17:19) | Teste de contrato; mesma mutação por editor, plugin, IA e capability produz o mesmo resultado auditável; consumidor falha explicitamente em versão incompatível; contrato testado em **dois hosts** se multi-host (NN-007) | A (contrato), B (host real) | proposto |
| **NUM-R17** Transferência de projeto para Mai | E/13 NUM-E05; E/15 MAI-E03; E/13:17 | Manifesto de recursos, revisões, dependências e direitos; destinatário resolve apenas o autorizado; artefatos voltam por operações genéricas | Referência quebrada/revogada; ferramenta ausente no destinatário (vira dado); direitos impedem redistribuição | NUM-R14..R16; frente Mai | Cenário Numa→Mai→Numa com projeto de teste; falhas diagnosticadas | A (fakes), B, C (agente real, depois de G2) | proposto |

### 1.6 Independência, gates, cobertura e provas futuras

| ID | Fonte | Comportamento normal | Falhas | Aceite | Prova | Estado |
|---|---|---|---|---|---|---|
| **NUM-R18** Standalone | NN-003/023; E/13 NUM-E06; ADD-0038:11 | Todo o uso essencial sem Hub, conta ou rede; empacotamento e atualização sem o Hub | Hub ausente/desatualizado/quebrado; conta expirada; offline | Suíte do núcleo roda com rede desligada e sem Hub; build do Numa não referencia Hub | A, B | proposto |
| **NUM-R19** Gates e governança | protocolo §10.3; ADD-0034/0035; 10:114-124 | Cada item do gate 1.0 (10 §7) mapeia para G0..G4; estágio do proprietário; não testado em `known_issues` (§4 abaixo) | Conflitos DP-NUM-01/02 | Tabela do §4 aceita pela governança | A (documental) | proposto |
| **NUM-R20** Cobertura §10.4 e rastreabilidade | protocolo:115-121 | Matriz requisito→fonte→teste→estado; separar observado/documentado/proposto/testado/pendente | Requisito sem prova | §3 abaixo sem linha órfã | A | proposto |
| **NUM-R21** Prova: conflitos e rename/delete/case | E/18:49,61 | Provas isoladas (T2) autorizadas antes de escolher tecnologia | Falso positivo por ambiente | Relatório com método, resultados, limitações | A, B | proposto; **não executada** |
| **NUM-R22** Prova: SAF + banco | 03:85; 07:91-93 | idem | Android real inviável aqui | Relatório; parte D registrada como não testada | A, B (D fora) | proposto; **não executada** |
| **NUM-R23** Prova: snapshot/restauração | E/13 NUM-E02 | Restaurar vault e configuração em novo dispositivo; dependências e plugins ausentes **diagnosticados** | Plugin indisponível; versão incompatível | Restauração reproduz estado; ausências listadas | A, B | proposto; **não executada** |
| **NUM-R24** Prova: referência quebrada/revogada | E/13:17; E/17:39 | Referência quebrada ou revogada diagnosticada | Cascata em dependências transitivas | Todos os estados do E/17:39 | A | proposto; **não executada** |

Requisitos de produto de 10 §3 e §5 (exemplo `@PersonagemA`, generalidade, IA, plugins, publicações, audiovisual, estudo) permanecem como **inventário de 00–10** e **não são duplicados aqui**; este complemento só adiciona o que o Eco acrescenta. O exemplo mínimo (10:40; 09:115-130, 12 critérios) continua prova do fundamento, **[não testado]** em qualquer forma.

---

## 2. Estado do código (FATO, lido; nada executado)

| Item | Observação | Rótulo |
|---|---|---|
| Protótipo C# | `apps/urbe/csharp/src`: Urbe.Android, Urbe.Client, Urbe.Core, Urbe.Desktop, Urbe.Readers.Assets; 431 arquivos `.cs` em `src` e 483 em `tests` (contagem por `find`; coincide com 08:7) | [main] |
| Versão | `UrbeBetaVersion 2.0.0-beta.70`; ApplicationId `app.urbe.csharp` (Urbe.Android.csproj:35,55) e `app.urbe.nativepreview` (:13) | [main] |
| Testes | Existem em `tests/Urbe.Core.Tests`, `Urbe.Client.Tests`, `browser`, `fixtures`, `probes`; **não executados** | [teste-declarado] |
| Banco de usuário, SQLite | Nenhuma dependência de SQLite em `csproj`/`props`; ocorrências textuais só em `AssistantTextAttachments.cs` | [main] (ausência no recorte) |
| Sync, conta Eco, host-api de recursos | Não procurado exaustivamente; HIPÓTESE de ausência | [lacuna] |
| Execução isolada | `Urbe.Core/Execution/AssistantCodeRunner.cs` é o único arquivo; plano Wasmtime (04:100) **sem código** no protótipo (grep sem resultado, segundo a investigação) | [main] |
| Caminho de escrita de plugin | `PluginHost.cs:174-185` (ver 11 §3) | [main]; efeito [não testado] |
| `apps/numa-dinamico` | Contém **somente** `tools/` (par de arquivos de chave de desenvolvimento, nome e `.sha256`). Sem código, SPEC, ROADMAP nem AGENTS local. **Os arquivos não foram abertos nem alterados.** | [main] |
| Registro técnico | `ecosystem.json` não tem componente `numa-dinamico` (grep); há `.github/workflows/numa-dinamico-ci.yml` e referências em `.github/integrator/integrate.sh` | [main]; DP-NUM-05 |
| Estrutura do plano | `docs/product-plans/numa-dinamico/` tem só `README.md` e `dossie/`; README lista pastas inexistentes | [main]; DP-NUM-08 |
| Tag da beta 70 | `urbe-csharp-v2.0.0-beta.70` não presente localmente; agentes não enviam tags (`restore-tags.yml`) | [não testado] (remoto não consultado) |

**Achado do keystore para a governança:** registrado em 11 §9 (última linha). Aqui só se reafirma: nenhuma inspeção, nenhuma alteração; apenas o fato de que há um par de arquivos de chave de desenvolvimento versionado, com commit de origem 9f72ab1e1 (classe `extreme`, "bootstrap do integrador, CI e certificado"), em contexto onde AGENTS.md §7 proíbe publicação com chave de teste.

---

## 3. Cobertura §10.4 (protocolo:115) versus dossiê 00–10 e este complemento

| Item exigido | Onde está em 00–10 | Situação | Tratamento |
|---|---|---|---|
| Identidade e propósito | 00:30-36; 10:8-18 | Coberto | 11 §2 (nome público) |
| Visão do produto concluído | 10:12,36-40; 06:108 | Coberto (visão); **jornada de produto final por perfil** é parcial | 12 §5 [lacuna] G-01 |
| Auditoria interna | 08; 03 §1; 04 §1-3 | Coberto, **datado** e seletivo (08:7) | 12 §2; refazer em T1 (E/18:48) [lacuna] G-02 |
| Pesquisa externa | 07; 01:132 etc. | Coberto para mecanismos; **comunidades** (aprovam/rejeitam/desejam, E3) não há | [lacuna] G-03 |
| UX, acessibilidade, jornadas | 10:61 pede; 08:107-113; 09:75-84 (Inspector) | **Não existe mapa de UX** (10:61 é exigência, não entrega); acessibilidade não tratada | [lacuna] G-04 |
| Domínio, entidades, regras, estados | 05; 06:51-78; 09:86-97 | Coberto conceitualmente; **estados de falha** parciais (09:94) | NUM-R07 |
| Arquitetura, subsistemas, ownership | 08; 09:43-71 | Coberto como hipótese; ownership **por recurso Eco** ausente | NUM-R04; DP-NUM-03/04 |
| Dados, persistência, portabilidade, migração, recuperação | 03; 08:32-51; 07:91-93 | Coberto; sync e migração para a 1.0 não | NUM-R05..R12 |
| Integrações e contratos | 08:166-172 (IA, plugins) | Só internos; Eco ausente | 11 §6-7; NUM-R16/17 |
| Segurança, privacidade, direitos/licenças/proveniência, permissões delegáveis | 09:86-97; 02:277-287; 08:160 | Locais apenas; direitos/licenças **sem tratamento** além de proveniência | NUM-R14/15; [lacuna] G-05 (modelo de direitos/licença de conteúdo e anexos; E/13:10 só cita) |
| Desempenho, plataforma, operação, limites | 01:27 (limites de dados); 04:137 (risco); 09:132 | Parcial; **sem medições** | [lacuna] G-06 |
| Confronto crítico e decisões | 09; 10 §2; 07 | Coberto; decisões rejeitadas parciais | 11 §1.3, §9 |
| Requisitos com ID, aceite, prova, estado | 09:115-130, 09:153-162 (checklists) | **Sem IDs**; checklists sem método/estado | NUM-R (este arquivo); IDs para os de 10 [lacuna] G-07 |
| Testes e evidências | 10:63,117 | Exigido, **não entregue** (matriz feedbacks/requisitos ausente) | [lacuna] G-08 |
| Roadmap e mandato | 09:99-111; 10 §6-7 | Coberto como hipótese; **não** criar roadmap concorrente | §4 abaixo aponta a autoridade |
| Índice, precedência, histórico, fontes | 00; 10:6 | Coberto (índice não lista o 10 na tabela) | 11 §1 |
| Reconstruibilidade (§10.5) | — | **Não executada** | [lacuna] G-09 |

Lacunas materiais fora desta lista: **L-01** (ID semântico × recurso), **L-02** (contextual; unificar execução local×remota), **L-03** (revogação×cópia/snapshot; retenção), **L-04** (Fantasy não lido em profundidade) do 11.

---

## 4. Gates G0–G4 e o que falta

Autoridade do roadmap: o **ROADMAP do produto** (a ser criado no próprio Product depois do bootstrap, conforme o README do plano) e o ROADMAP.md raiz para fases. **Este complemento não cria roadmap.** Proposta [candidata] de mapeamento do gate de lançamento (10 §7) ao protocolo:

| Gate (protocolo:107-111) | Estado desta frente | O que falta |
|---|---|---|
| **G0 mandato** | Mandato 10 + ADD-0038 + 13-Numa: **[main]**. Conflitos DP-NUM-01/04 não resolvidos | Decisões pendentes propostas em 11 §9 |
| **G1 entendimento** | **Não alegado.** Dossiê 00–10 é estudo substancial, mas datado (08:7); há apenas sinal comunitário limitado para conflito/sync (G-03), UX/acessibilidade (G-04) e auditoria atualizada com Eco/CI/concorrência ainda faltam (E/18:48) | Auditoria atualizada (T1); escuta comunitária representativa; UX; decisão DP-NUM-03/04/05; relatório de lacunas G-01..G-09 |
| **G2 produção** | **Não alegado.** A revisão documental independente existe no checkpoint `16d8134`, mas precede estas mudanças e ainda requer revalidação do SHA candidato; não há provas T2 executadas | Revalidação de reconstruibilidade; NUM-R21..R31; ADR de arquitetura/local do código (NN-011); schemas/contratos (E/17:19) |
| **G3 integração** | O gate aplica o DoD e a CI oficial ao artefato de cada frente; para esta missão documental, a integração segue o processo oficial do integrador. Requisitos técnicos de código/aplicativo só são avaliáveis em trabalho posterior autorizado. | Review independente, checks oficiais, DoD e integração pelo integrador; evidência técnica somente em trabalho futuro autorizado |
| **G4 lançamento** | Fora de alcance | Estágio **do proprietário** (DP-NUM-01); artefato, distribuição, migração e recuperação (NUM-R11, NUM-R18); aparelho tratado como `known_issues` (DP-NUM-02), nunca inventado |

Mapa dos nove itens de 10 §7: 10:114 → G2/G3; 115-116 → G3 (provas A/B); 117 → G3; **118 → G4 + `known_issues` (DP-NUM-02)**; 119 → G3/G4; 120 → G4; **121 → G4 + decisão do proprietário (DP-NUM-01)**; 122 → G4.

Frentes independentes enquanto decisões aguardam (AGENTS.md §1: avançar o independente): fechar lacunas de documentação (G-03/G-04), preparar desenhos de prova T2 sem executar, e levar DP-NUM-* à governança.

### 4.1 Mensagens Eco e autoria nativa — requisitos candidatos

Estes requisitos refinam NUM-E03–E05, NUM-R14–R17 e o complemento em [13-Numa](../../../eco/13-Numa.md#mensagens-eco-e-autoria-nativa-complemento-candidato). São candidatos documentais, não contratos implementados nem autorização de produção. A identidade comum do agente e como um grant nomeia/limita um agente delegado dependem de contrato Eco (REV-006); o transporte remoto/local segue REV-009; direitos/proveniência comuns, REV-012. REV-010 é a discrepância Mai↔Fantasy e não é tratada por estes requisitos. Numa especifica o comportamento de domínio e consome os contratos que forem aprovados.

| ID | Requisito candidato | Aceite documental/técnico futuro | Estado |
|---|---|---|---|
| NUM-R25 | Mensagens no Numa expõem conversas de humanos/agentes por identidade Eco autenticada, com autoria verificável separada do texto gerado. | Em conversa, emissor e agente resolvem a um principal; conteúdo sem assinatura/atribuição confiável não aparece como autoria verificada. | Proposto; sem prova |
| NUM-R26 | Sessão autenticada não concede acesso implícito a vault/projeto; cada ação respeita scope/audience, recurso, grant e capability autorizados, com revogação efetiva. | Leitura e escrita fora do scope são negadas; revogar impede operação posterior, inclusive execução iniciada por delegação expirada. | Proposto; sem prova |
| NUM-R27 | Agente autorizado pode gerar curso como objetos Numa reais, respeitando invariantes de editor/Inspector e mostrando plano, progresso, fontes, efeitos, diff e falhas parciais. | Após autorização, artefatos existem no vault e podem ser abertos/editados; simular sucesso ou responder só com texto não satisfaz o aceite. | Proposto; sem prova |
| NUM-R28 | Proveniência acompanha cada artefato e referência até revisão/fontes, agente/ator, capability/grant, aprovação e restrição/direito conhecido. | Auditoria reconstrói origem e permissões; falta de metadado de direito bloqueia distribuição, sem impedir trabalho privado permitido. | Proposto; sem prova |
| NUM-R29 | Conversa, missão e artefato têm estados explícitos de sync/entrega, autorização, execução e persistência; retries não duplicam mensagens nem operações. | Simular desconexão, conflito, retry e recuperação preserva dados, mostra pendências e nunca declara execução remota sem recibo. | Proposto; sem prova |
| NUM-R30 | Mensagens e agentes não tornam Numa dependente de Hub/Mai: autoria local, edição, cálculo, revisão e recuperação do vault permanecem utilizáveis sem serviço. | Em modo offline ou indisponibilidade, operações locais continuam e limitações remotas são expostas sem descartar conteúdo pendente. | Proposto; sem prova |
| NUM-R31 | Continuidade de conversa entre Products transfere referências e estado somente com visibilidade/grants compatíveis, sem criar histórico autoritativo divergente. | Reabrir em outro Product preserva identidade/referências autorizadas; revogação/ausência de permissão é diagnosticada e não expõe o conteúdo. | Proposto; sem prova |

Feedback de sincronização citado em 13-Numa torna detecção visível de conflitos, revisão de mudanças e restauração critérios explícitos; é amostragem comunitária pequena e não substitui G1. Fontes primárias e limites estão no próprio complemento 13.

---

## 5. Lacunas e limites desta frente

- **G-01** jornadas do produto concluído por perfil (escritor, estudante, operação, desenvolvedor).
- **G-02** auditoria integral atualizada do código/CI/contratos (08 é seletivo; este complemento não a refaz).
- **G-03** escuta das comunidades (aprovam/rejeitam/desejam). Há só duas discussões públicas de uma comunidade como sinal de risco para sync/conflitos; faltam feedback sobre autoria agentiva, acessibilidade, direitos e curso, e cobertura comunitária mais ampla.
- **G-04** mapa de UX e acessibilidade (10:61).
- **G-05** confirmação e prova de consumo do esquema comum candidato de direitos/licenças e proveniência em E/17 § ResourceRef para conteúdo e anexos; proveniência da origem não é licença de redistribuição.
- **G-06** medições de desempenho/plataforma.
- **G-07** IDs para requisitos de produto de 10 §3/§5.
- **G-08** matriz feedbacks/problemas→requisitos (10:63).
- **G-09** teste de reconstruibilidade independente (protocolo §10.5): há relatório independente no checkpoint `16d8134` em `docs/eco/revisao-1095/`; revalidação sobre este candidato permanece pendente. Nenhum aceite técnico foi executado.
- Não foram lidos linha a linha: `docs/eco/12`, `14`, `16` e `docs/proposals/eco-foundation/05–11` (só trechos), nem ADRs além dos citados (0034, 0051, 0052 existem). O dossiê não foi comparado byte a byte com o pacote original (zip indisponível); só se sabe que um commit o introduziu (bb7539a, segundo a investigação) **[não testado]**.
- Nenhum teste, build, CI ou aparelho. Nada aqui afirma saúde do código.

## 6. Organização do cofre: proposta de validação do feedback da beta 77

**Estado:** proposta rastreada em [#1113](https://github.com/AbnerCruz/Ecosystem/issues/1113#issuecomment-7812825576), fundamentada em leitura de código em `5a8f09c5` e feedback do proprietário. Não é prova de execução, decisão de migração nem novo requisito de saída do S1.

**Achado.** PDFs grandes do chat podem virar arquivos em `Livros/` (`AssistantPanel.cs`); imagens pequenas podem continuar na mensagem. Narrações persistem em `Narração/` com vínculo por caminho (`MainView.Video.cs`); o MP4 final escolhido no seletor é outro caso. Estudos usam `Estudos/`, e infográficos geram arquivos ao lado da nota. O Explorer projeta o inventário físico (`MainView.cs`). O [#949](https://github.com/AbnerCruz/Ecosystem/pull/949) mantém fidelidade à pasta pessoal e às mudanças externas; isso não exige exibir como documento pessoal todo recurso criado por um fluxo. Uma pasta pessoal chamada `Livros` não deve ser ocultada por heurística.

**Alternativas e direção candidata.** (A) Só esconder nomes de pasta é barato, mas mistura arquivos do usuário e do app, não protege dados e mascara referências órfãs. (B) Classificar explicitamente recursos na origem e separar a projeção do Explorer permite manter a portabilidade física e começar sem mover arquivos: documentos pessoais aparecem por padrão, recursos operacionais pelo contexto, e promoção é explícita, idempotente e não amplia direitos. É a menor hipótese a testar. Metadados desconhecidos permanecem visíveis; reconciliar registro e bytes após interrupção. (C) Mover tudo para armazenamento privado reduz exposição física, mas dificulta portabilidade e recuperação; avaliar privacidade física separadamente para dados internos e cache. Segredos devem usar o cofre nativo, fora de vault, busca, logs e exportação comum. Dados duráveis não são cache; limpeza deve respeitar referências, quotas e retenção. Não há cinco pastas obrigatórias. No Android, [SAF](https://developer.android.com/training/data-storage/shared/documents-files) não garante acesso à mesma URI depois de mover ou remover um documento; caminho e URI não substituem identidade estável. [Armazenamento específico do app](https://developer.android.com/training/data-storage/app-specific) tem ciclo de vida próprio; não deve ser a única cópia de dados duráveis.

**Provas propostas e precedências**, nos passos existentes de [#1113](https://github.com/AbnerCruz/Ecosystem/issues/1113), sem novo marco U nem alteração de S:

| Passo e frente | Prova verificável |
| --- | --- |
| P24/P26 · Numa + QA Android | Em cofre sintético e por toque, anexar PDF à conversa, gerar imagens/áudio/roteiro em projeto e exportar um resultado escolhido. Pasta pessoal homônima permanece no Explorer; intermediários aparecem no contexto; promover duas vezes não duplica nem perde autoria. Inspecionar tela, busca e reabertura. |
| P25/P33 · Numa + integração, após identidade e grants quando envolver sync | Mover/renomear e reabrir; referência resolve pelo dono/ID conforme contrato de recursos do Eco, ou mostra indisponibilidade explícita sem leitura indevida. Exportar/restaurar e sync autorizado conservam bytes, IDs e vínculos; revogação bloqueia leitura e exportação, não só visibilidade. |
| P13/P31 · plataforma/Mai + QA, antes de migração e limpeza | Negativas para segredos no Explorer, na busca, em logs, exportação e ferramentas não autorizadas. Em cópia sintética representativa, manifesto e registro de migração: copiar, verificar bytes/IDs/vínculos, publicar ou manter a origem íntegra em caso de falha. Repetir a recuperação sem remover recurso durável referenciado. |

Reusa NUM-R04/R05/R11/R12/R15/R16/R18/R23. Nenhum cofre real, alteração de produção, custo ou implementação autorizado por esta proposta.
