Modelo: Claude Sonnet 5.5 (id claude-sonnet-5-5), informado pelo ambiente; esforço de raciocínio: não verificável pelo agente.

# Investigação Numa (Issue #1097, missão #1095) — READ-ONLY
Base: main 69838fca778c9f46d09de7b7577e37d4a96384b8. Nada no repositório foi alterado. Rotulagem: FATO (observado em arquivo/comando), INFERÊNCIA (minha dedução), HIPÓTESE (não verificada).
Escopo de leitura: AGENTS.md, docs/eco/README, 13, 17, 18, ADD-0038, protocolo §10, README do plano e dossiê 00, 09, 10 integralmente; 01–08 por títulos, trechos-chave e busca por termos (Hub/sync/permissão/Lunet/Mai/colaboração); isto NÃO equivale a leitura linha a linha de 01–08. Não li 12/14/15/16 nem docs/proposals/eco-foundation integralmente (só trechos de 06 e 08 sobre Numa).

## 1. Confronto dossiê 00–10 × docs/eco/13 e 17

Abreviação: D = docs/product-plans/numa-dinamico/dossie; E = docs/eco.

### 1.1 Coerência geral (FATO)
- E/13-Numa.md:3 declara que o mandato 1.0 e o dossiê "preservam a autoridade de produto" e que "O Eco amplia continuidade e colaboração, sem substituir o modelo semântico". Isso é coerente com D/10:6 ("este documento atualiza a direção... Os relatórios continuam obrigatórios como evidência") e D/00-Indice:41.
- E/13:3 "Não impor o banco ou a IA para escrever uma nota" é coerente com D/09:172 ("útil mesmo sem IA, sem SQL para notas comuns e sem código para a maioria") e D/00:34-36 (invariante: liberdade de texto comum).
- E/13:3 "Numa é ambiente de autoria, conhecimento e computação" e a "cozinha" (D/10:10) coincidem; docs/proposals/eco-foundation/08-Produtos.md:6 repete "Numa é único produto; Urbe é histórico".
- E/13:15 NUM-E06 (funcionamento local sem Hub) casa com NN-003/023 (AGENTS.md §2) e com ADD-0038:11.
- E/13:9 "não copiar SQLite ativo" casa com D/03:85 e D/07:91-93 ("Não copiar um banco ativo sem protocolo apropriado").
- E/13:8 "revisão, conflito preservado, fonte/visual sem perda" casa com D/09:96,124 e D/06:80-104 (viva/contextual/histórica/snapshot) e com D/09:95.
- E/13:13 "Publicação: snapshot consistente e origem rastreável" casa com D/09:95 e D/06 §6.
- E/13:12 "Estudo e memória pessoais por padrão" casa com D/06 tabela ("Progresso de estudo: Pessoal"; "Memória privada de agente: acesso controlado") e D/09:93.

### 1.2 Por documento do dossiê
- D/00-Indice: tabela só lista 01–09 (00-Indice.md:7-17); o 10 aparece só no rodapé (:41). Estado "não é ordem de implementação" (:3) — superado em parte por D/10 (mandato) e agora por ADD-0038. Cabeçalho aponta "apps/urbe" (:3), sem menção a Eco/Numa-como-identidade-pública. TERMO DIVERGENTE: dossiê usa "Numa" e "Urbe" quase como sinônimos; E/13:3 e E/18:16 fixam Numa = identidade pública, Urbe = histórico.
- D/01 (Numa × Excel) e D/02 (empresarial): capacidades computacionais; coerentes e não tocadas pelo Eco. D/02 §7 (02-Numa-empresarial.md:143-153) lista como barreiras críticas "Sincronização multiusuário confiável, identidade corporativa, permissões por departamento e cargo; auditoria centralizada; governança da IA" e conclui que "Permissões locais de plugins... não equivalem a autorização multiusuário" (:153). SUPERADO/ABSORVIDO: a direção Eco (conta única, grants, E/17 Grant/Sync/Identity) endereça exatamente essas barreiras. Mas D/02:155+ avalia potencial comercial e "piloto local e complementar" — E não retoma isso; Mai (organizações) assume o papel empresarial. LACUNA de reconciliação: dizer onde fica "uso empresarial" (Numa vs Mai).
- D/03 (banco e Inspector): D/03:83-85 ("Não usar arquivo SQLite em rede como solução multiusuário; avaliar sincronização/conflitos ou arquitetura cliente-servidor") é a pergunta que o Eco responde parcialmente: E/13:9 "operações tipadas, transações e validação" e proposals/eco-foundation/06:30 "operações tipadas, transações, validação; CRDT onde seguro". COERENTE; mas D/09:109,149 chama SQLite de "candidato" e E/18:29 lista "SGBD/storage" como decisão aberta — não há contradição, ambos tratam como candidato.
- D/04 (IDE/execução): D/04:102-114 tabela "Numa × Lunet" diz "Não duplicar dois editores sem razão; não importar todo o Lunet para Numa" e sugere "estudar compartilhamento da infraestrutura de edição de código". SUPERADO/TENSIONADO por E/Lunet (ADD-0038:6: Lunet Hub com IDE code-first, loja de assets/jogos, launcher) e por NN-022 (extração exige consumidores reais). D/04 precisa de reconciliação: a "IDE do Numa" e a "IDE do Lunet" continuam produtos distintos; compartilhamento só por Extraction Review. Também D/04:96-100 (IAssistantCodeRunner, plano Wasmtime/DEC-0066 B/ADR-0051) é execução isolada local; E/17 "Job: ... worker isolado" e E/18:29 "execução remota" são outro eixo (remoto no Qnax). Sem contradição, mas dois modelos de execução isolada a unificar conceitualmente (HIPÓTESE).
- D/05 (autoria semântica): gramática `@` ilustrativa e "não aprovada" (D/09:166). Eco não decide gramática; coerente. TERMO: D/05 §6 "escopos e identidade" (vault/projeto/nota/bloco/sessão, D/09:93) vs Eco "recurso = provider/tipo/ID/revisão/seletor, nunca caminho ou e-mail como identidade" (E/17:35). Precisa mapeamento: o ID semântico de entidade/valor do Numa é o "ID" do recurso Eco? (LACUNA).
- D/06 (dinâmico/interativo): referência viva/contextual/histórica/snapshot (D/06:80-90; D/09:95) ↔ E/13:8 e E/13 NUM-E03 "modalidade viva/histórica/cópia/snapshot". Quase mesma taxonomia, mas termos DIVERGENTES: D usa "viva / contextual / histórica (fixada em revisão) / exportação congelada"; E/13 usa "viva / histórica / cópia / snapshot" e E/17:40 usa estados "live/tombstoned/archived" para recurso e "resolvível/ausente/sem permissão/incompatível/revisão expirada" para referência. "contextual" some em E; "cópia" não existe em D. Precisa tabela de equivalência.
- D/07 (referências externas): D/07:27,62-65 cita Ink & Switch local-first e diz que "Sincronização é projeto próprio, não propriedade automática" — coerente com E/18:20 (Automerge, Nextcloud, Syncthing). E/18 acrescenta fontes novas (05/12/2026) que D/07 não tem; D/07 permanece evidência datada de 27/11.
- D/08 (auditoria interna): fotografia de árvore `beacec62...` com 431 arquivos C# de implementação e 483 de testes (D/08:5), MainView >2.100 linhas (D/08:20). Auditoria dedutiva sobre o código ANTERIOR; E/18:8 (T1) exige "Auditoria integral atualizada: código, dados, UX, CI, contratos, Qnax e concorrência" — D/08 não cobre Qnax, concorrência/CI nem contratos Eco. Ainda é baseline válido mas datado (ver §2).
- D/09 (confronto): fases 0–8 (D/09:99-111) são "proposta, não implementação aprovada" (:99,166); D/10:32 diz que "As fases e tecnologias sugeridas nos relatórios são hipóteses". D/09:7 "Não iniciar uma reescrita integral" está EXPRESSAMENTE SUPERADO por D/10:32 e por E/13:17 ("A integração não autoriza interromper a reconstrução do Numa"). Fase 6 "Persistência estruturada: banco do usuário" e fase 7/8 não consideram sync/colaboração/grants: preciso inserir ponto de integração Eco (ver §3).
- D/10 (mandato): 
  * D/10:14-16 "última versão prototipada... reconstruir desde os fundamentos". E/13:15 NUM-E07 "preservar dados da beta 70 e reconstrução 1.0" coerente; E/18:16 diz "Numa/urbe+numa-dinamico" como mapeamento, mas ecosystem.json NÃO tem entrada numa-dinamico (FATO, grep) — só "urbe" (language "javascript", path apps/urbe; ecosystem.json:51-71).
  * D/10:121 "APK instalável publicado... Versão estável, sem sufixo beta ou alpha" ↔ AGENTS.md (diretriz ADD-0034): "estágio alfa/beta/dev/estável pertence exclusivamente ao usuário, agente apenas incrementa número". CONFLITO POTENCIAL: o mandato pede 1.0 estável; a governança vigente reserva o estágio ao proprietário. D/10:121 diz "conforme a direção expressa do proprietário", o que pode sustentar, mas o próprio agente não pode promover estágio. Reconciliar no complemento.
  * D/10:118 "Verificação Android com instalação e uso do APK; teste em aparelho" ↔ AGENTS.md ADD-0035 ("sem etapa de validação no aparelho e sem aprovações"; registrar em known_issues o não testado). CONFLITO a reconciliar: gate de lançamento de D/10:114-124 pede evidência de aparelho "quando disponível"; ADD-0035 proíbe criar validação humana pendente. D/10:118 já relativiza ("quando disponível"), logo compatível se tratado como known_issue, nunca como pendência bloqueante.
  * D/10:44 e D/10:100-104: "Não escrever código... até concluir o estudo" ↔ protocolo §10.3 (G2) e E/18:3 ("documentação na main, código depois") — COERENTE e reforçado.
  * D/10:48 "Ler integralmente os dez documentos anteriores" — D/10 lista "dez" mas há 00–09 = dez; ok.
  * D/10:96 "Operação" e D/10:95 "Android como plataforma prioritária" ↔ ADD-0038 "dados e configurações sincronizados entre plataformas": E/13:15 NUM-E01 (celular→desktop). D/10:95 diz "desktop conforme escopo aprovado": Eco amplia o desktop para requisito de continuidade (NUM-E01). Atualizar.
  * D/10:98 "Não impor SQLite, Power Fx, NCalc, Wasmtime..." ↔ E/13:17 "Provar SAF, conflitos, referências, transações, snapshot e recuperação antes de escolher tecnologia" — coerente.
  * D/10 não menciona Hub, conta, colaboração, grants, Mai, Lunet, Fantasy (FATO: grep "Hub|Mai|Eco|grant|capabilit" em D não achou nada além de Lunet em D/04 e "permissões" de plugins). Esse é o delta principal.

### 1.3 O que foi superado ou ampliado pela direção Eco
| Tema Eco | Onde em E | Estado no dossiê D | Situação |
|---|---|---|---|
| Identidade Eco / Numa nome público | ADD-0038:6; E/18:16 | usa Numa/Urbe misturados (00:3 "apps/urbe") | Ampliado; precisa glossário |
| Hub standalone/opcional | ADD-0038:11; E/13 NUM-E06 | D não depende do Hub (nem o cita) | Coerente por omissão; registrar explicitamente |
| Sincronização semântica | E/13:15 NUM-E01; E/17 Sync | D/03:85, D/07:27 só alertam; D/02:147 barreira crítica | Superada como "pergunta aberta"; agora requisito de destino, tecnologia por tipo é aberta (E/18:29) |
| Recursos/proveniência | E/13:10,13-15 NUM-E05; E/17:35 | D/09:47-49 "identidade semântica", D/05 §6; sem recurso Eco | Mapear |
| Permissões delegáveis | E/13 NUM-E03; E/17:27,38 | D/09:96 plugins/IA sem acesso irrestrito; D/02:153 | Ampliado de local → delegação entre pessoas/agentes |
| Capabilities descobríveis | E/17:26 (Capability: discover/describe/invoke) | D/04:98 IAssistantCodeRunner; D/09:32 "ferramentas semânticas" | Mapear Numa→capabilities declaradas (NN-006) |
| Uso por Mai/Lunet/Fantasy | E/13 NUM-E04/E05 | D/04:102 só Lunet como contraste | Novo |
| Colaboração/convites | E/17:33 Invitation | D/02:147 | Novo para Numa |
| Rejeição de "Engine separado"/logs de dev | ADD-0038:6 | D/04 fala IDE/editor de código | Sem conflito direto |

### 1.4 Contradições e termos divergentes (lista fechada)
1. "Reescrita": D/09:7 (não iniciar reescrita integral) × D/10:32 (superado) × E/13:17 (não interromper reconstrução). Resolvido pela precedência D/10 > D/09 já declarada (D/10:6).
2. "Numa/Urbe": D/00:3 e todo link para apps/urbe × E/13:3, E/18:16.
3. Taxonomia de referência: D/06:80-90 vs E/13 NUM-E03 vs E/17:40 (ver 1.2).
4. "Dossiê" é ambíguo: E/README:6 chama "Dossiê de estudos 00–11" ao pacote docs/proposals/eco-foundation (11-Mandato), e E/README:8, E/13:3, E/18:27 chamam "dossiê original" o D/00–10 — dois dossiês 00–1x com numeração parecida (HIPÓTESE: risco de confusão de citação).
5. "Autoridade": D/10:6 e E/13:3 dizem que D preserva "autoridade de produto"; E/18:27 "Numa: dossiê original/13" como cobertura; ADD-0038 diz que o protocolo é "única autoridade do método" e que o protocolo §10 cita D "como referência de cobertura" (protocolo:75) e AGENTS.md §1 "não de arquitetura obrigatória". Não é contradição, mas há 3 formulações (autoridade de produto / referência de cobertura / não arquitetura obrigatória) — coerentes se distinguidas: produto = D/10; método = protocolo; arquitetura = nenhum.
6. Estágio/gate: D/10:121 (estável sem beta) vs AGENTS.md ADD-0034 (estágio é do usuário). D/10:118 aparelho vs ADD-0035.
7. D/README (plano) afirma pastas `estudo/`, `evidencias/`, `tools/` (README.md:21-28) e "Os documentos normativos do produto (SPEC...) ficam no próprio Product" — FATO: só existem README.md e dossie/ em docs/product-plans/numa-dinamico (ls). Documentação afirma estrutura inexistente.
8. D/README:7 "Os relatórios 00–09 são evidência obrigatória" e "O dossiê foi copiado sem alterações do pacote" — FATO: git log mostra um commit (bb7539a); não verifiquei hash-a-hash contra o zip (indisponível).

## 2. Estado do código (FATO, com comandos)
- apps/numa-dinamico: contém SOMENTE `tools/numa-dinamico-dev.keystore` e `.sha256` (find). Nenhum código, SPEC, ROADMAP nem AGENTS local. Não há entrada "numa-dinamico" em ecosystem.json (grep). Um keystore de desenvolvimento versionado: não inspecionei; AGENTS.md proíbe publicação com chave de teste (§7) — apenas observar.
- Protótipo: apps/urbe/csharp (src: Urbe.Android, Urbe.Client, Urbe.Core, Urbe.Desktop, Urbe.Readers.Assets; tests: Urbe.Client.Tests, Urbe.Core.Tests, browser etc.). Contagem agora: 431 .cs em src e 483 em tests (find|wc) — IGUAL ao inventário de D/08:5 (431/483), ou seja, números batem com a árvore de 27/11. (Observação: git log -1 em apps/urbe/csharp mostra e2d03e2 "Lunet F5", portanto a pasta teve commits depois; o fato da contagem idêntica sugere que mudanças foram em arquivos existentes ou que a contagem foi coincidente — não verificado por diff.)
- Versão: Urbe.Android.csproj:35 `UrbeBetaVersion 2.0.0-beta.70`; ApplicationId `app.urbe.csharp` (:55) e outro `app.urbe.nativepreview` (:13). Coerente com README do plano (tag urbe-csharp-v2.0.0-beta.70, README.md:16-17). e187d0e existe (2026-12-02) — o README diz "commit da main no início do estudo e187d0e"; a tag citada não existe localmente (git tag -l vazio; `restore-tags.yml` restaura no CI, README:19) — não verificada no remoto.
- D/08:9-20 descreve Core com subdiretórios Assistant, Calculus, Data, Execution, Pages, Plugins, Study: FATO conferido parcialmente (Assistant, Calculus, Data, Execution presentes; ls truncado em 80, não conferi Pages/Plugins/Study).
- Banco do usuário (D/03 "não identificado"): FATO, grep por sqlite em apps/urbe/csharp só acha menções em AssistantTextAttachments.cs e AssistantCodeRunner.cs (nenhuma dependência SQLite em csproj/props). Wasmtime: grep sem resultado em apps/urbe/csharp (D/04 plano Wasmtime não implementado no código C#) — a execução é via AssistantCodeRunner (existe).
- Sync / conta Eco / host-api de recursos em Numa: não identificado (grep não procurado exaustivamente; HIPÓTESE de ausência).
- Testes: existem 483 arquivos de teste; NÃO executei testes (read-only, sem dotnet build); então afirmações "testes passam" não verificáveis por mim. D/10 exige testes de aceitação para 1.0: nenhum específico de reconstrução existe porque o código novo não existe.
- Primeiro experimento vertical (D/09 §9, `@PersonagemA`): FATO: nenhum código/teste do experimento no repo novo; no protótipo, a sintaxe `@` é HIPÓTESE (não procurei) — D/09 declara "Demonstração, não implementação" (:41).
- docs/eco: 12–18 são documentos de direção; nada de código (E/README:16).

## 3. Complemento mínimo proposto (dossiê 00–10 intocado)
Proposta: UM novo documento, fora do dossiê (para não alterar 00–10), por exemplo `docs/product-plans/numa-dinamico/11-Reconciliacao-Eco.md` (ou ao lado do dossiê, nunca dentro dele), declarado como complemento. Mais um ajuste em E/13 só se a frente de documentação decidir; não necessário. Número 11 possivelmente colide semanticamente com docs/proposals/eco-foundation/11-Mandato — preferir nome distinto, p.ex. `Complemento-Eco-01.md` (decisão da frente).

Seções e requisitos rastreáveis (IDs sugeridos NUM-R-xx; fonte entre parênteses):
1. Precedência e glossário: Numa=Urbe histórico; dois "dossiês"; taxonomia de referência (viva/contextual/histórica/cópia/snapshot) com tabela de equivalência D/06 ↔ E/13 ↔ E/17. NUM-R01 glossário único; NUM-R02 mapeamento de referência (D/06:80-90, E/13 NUM-E03, E/17:40).
2. Tabela de delta por documento 00–10 (como §1.2 acima): "mantido / ampliado / superado / sem mudança", com ponteiro caminho:linha. NUM-R03.
3. Identidade e autoridade de dados: ID do vault, nota, entidade, valor e relação ↔ ID de recurso Eco (provider/tipo/ID/revisão/seletor, E/17:35); nunca caminho/e-mail. NUM-R04 (fonte D/05 §6, D/09:47; E/17:35). Autoridade única por conceito (NN-001): `.urbe/notas.json` (AGENTS.md §1.2) vs registro Eco — definir quem é autoridade.
4. Sincronização semântica por tipo (nota/objeto/banco/anexo/preferência/estudo/publicação, E/13:5-13): fonte, operação, política de conflito, o que nunca sincroniza (caminho físico/token/cache, E/13:11). NUM-R05..R11 uma por linha da tabela E/13, cada uma com normal/falha/aceite/prova (protocolo §10.4 último parágrafo). Ligar a NUM-E01, E02, E07.
5. Banco do usuário × sync: decisões abertas (SAF, WAL, locking, D/03:85, D/07:91-93, E/13:9). NUM-R12 protocolo de snapshot/backup; prova isolada G1-autorizada.
6. Permissões e grants (NUM-E03): modalidades viva/histórica/cópia/snapshot, revogação, "leitura não implica escrita nem redistribuição" (E/13:17); relação com permissões de plugin/IA de D/09:96 e D/02:153. NUM-R13..R15.
7. Capabilities do Numa (NN-006): quais operações são públicas (ler, consultar, editar, exportar, publicar — NUM-E04), com contrato (ID, versão, inputs/outputs, erros, permissões, lifecycle) e garantia de passar pelas "mesmas invariantes do editor". NUM-R16; teste de dois hosts quando multi-host (NN-007). Sem criar API/wire format antes de G2 (E/17:3).
8. Transferência de projeto para Mai (NUM-E05) e uso por Lunet/Fantasy: manifesto de recursos/revisões/dependências/direitos; resolução pelo destinatário. NUM-R17; pontos de atrito com D/04:102-114 (compartilhamento de editor com Lunet exige Extraction Review NN-022).
9. Independência: standalone sem Hub/rede (NN-003/023, NUM-E06). NUM-R18, teste de execução standalone.
10. Gates e estágio: reconciliar D/10 §7 com ADD-0034/0035 (estágio do proprietário; sem validação de aparelho obrigatória; known_issues) e com protocolo §10.3 G0–G4. NUM-R19 mapeamento G0–G4 ↔ D/10 §4.3 e §7.
11. Cobertura do protocolo §10.4: matriz dos 16 itens exigidos × onde D/10/E cobre × lacuna. NUM-R20.
12. Rastreabilidade: matriz requisito→fonte→teste→estado, separando observado/documentado/proposto/testado/pendente (protocolo §10.4). Exige NUM-R01..R20 com campo "estado".
13. Provas futuras (E/18 T2): SSO nativo não é do Numa; para o Numa: sync/conflito/rename/case, SAF+banco, snapshot/restauração, referência quebrada/revogada. NUM-R21..R24, todas "não executadas".
14. Reconstruibilidade (protocolo §10.5): lista de perguntas ao revisor independente específicas do Numa; registrar bloqueio se não houver revisor.
15. Histórico: lista de decisões rejeitadas/superadas (reescrita evitada, D/09:7), sem apagar.

Restrição: não alterar 00–10; qualquer correção (p.ex. README do plano que cita pastas inexistentes) vira nota no complemento, ou item próprio de governança fora desta frente.

## 4. Lacunas, hipóteses, não verificado
- Não li linha a linha D/01–D/08; apoio em títulos, trechos e busca de termos. Possíveis tensões em partes não lidas.
- Não li E/12, 14, 15, 16 nem proposals/eco-foundation/05–11 (só 06 e 08 por trecho): NUM-E05 (Mai recebe projeto) depende de 15-Mai.md (trecho curto visto: MAI-E03 consome projeto Numa).
- Não verifiquei se o dossiê foi copiado byte a byte do zip (zip ausente); só que um commit (bb7539a) o introduziu e nenhum commit posterior o tocou.
- Não executei build nem testes; nada afirma saúde do código.
- Contagem 431/483 idêntica à de D/08:5 mas o caminho teve commits posteriores; não comparei árvores.
- Tag urbe-csharp-v2.0.0-beta.70 não verificada no remoto (local vazio, restore-tags.yml).
- Não investiguei ADRs/decisões que tocam Numa além de DEC-0066 e DEC-0072 (existem em decisions.json); ADR-0051 existe (docs/adr/0051-urbe-execucao-de-codigo-isolada.md).
- Hipótese: o keystore em apps/numa-dinamico/tools pertence a um bootstrap anterior do plano (README do plano menciona "depois do bootstrap"); não confirmado.
- Pergunta aberta para o proprietário/governança (não decidida por mim): "Numa 1.0 estável" (D/10:121) como estágio — AGENTS.md reserva estágio ao proprietário; deve ficar como dependência registrada, não como ação do agente.
