# 01 — Reconstrução por produto, só pelo dossiê

Teste documental, não execução. Para cada produto: (A) o que consegui reconstruir **só pelo dossiê**; (B) confronto com o mandato (`docs/eco/1x`, ADD-0038) e com a matriz de requisitos; (C) lacunas materiais que me impediram de reconstruir sem inferência; (D) verificações de forma (legenda, alegações, decisões); (E) amostragem de código. Referências `REV-NNN` apontam para o [README](README.md).

---

## 1. Hub

### A. Reconstrução (só pelo dossiê)
**Produto pronto.** O Hub do Eco é o aplicativo de acesso do usuário final (Android e desktop). Primeira abertura: entra/cria conta Eco por navegador externo + PKCE, ou usa o modo sem conta; sem rede, vê o catálogo em cache (com idade) e os apps locais. Biblioteca mostra Numa, Lunet, Mai e Fantasy, cada um num de 10 estados (desconhecido, não instalado, instalável, baixando, verificando, aguardando SO, instalado, atualização disponível, incompatível, falha). Instalar/atualizar: catálogo assinado → download retomável → SHA-256 e assinatura/pin → instalador do SO com consentimento → "instalado" só após confirmação. Conta: perfil, sessões, dispositivos, revogação, exportação/exclusão. Atividade: convites, downloads, status de sync. Abrir: lança o app nativo ou deep link autorizado; o Lunet entrega o controle ao Lunet Hub. Não mostra CI/PR/decisões/logs (HUB-R28).
**Jornadas** (hub 04, 08): primeira abertura, instalar, abrir, dispositivo novo, atualizar, convite, troca de conta, revogar dispositivo, desinstalar. Cada uma com falha especificada (pacote adulterado, disco cheio, token revogado, conta errada, offline).
**Regras:** estado de instalação vem do SO (`InstallationResultPolicy`); sem downgrade nem troca de assinante; mapa produto→ID técnico→tag vem do catálogo, nunca derivado do nome; contas nunca se mesclam; desinstalar ≠ excluir conta; "sincronizado" só com ACK.
**Dados e autoridade (hub 01 §6, 05 §1):** conta/dispositivo/sessão = Identidade Eco; catálogo = catálogo assinado (hoje `ecosystem.json` + Releases do GitHub); instalação = SO; convite = domínio dono; sync = domínio e réplicas. O Hub possui só biblioteca local, cache de catálogo, preferências do Hub e logs de transferência.
**Integrações:** 17-Contratos (Identity, Catalog, Resource, Capability/Grant, Sync, Blob, Event, Invitation; Job fora do papel do Hub). Fronteira Hub × Lunet Hub (01 §4): Hub nunca lista, instala ou executa jogos/assets.
**Falhas:** modeladas em 05 §3 e 08 (rede, DNS, certificado, disco, hash, assinatura, consentimento negado, IdP indisponível, token revogado, catálogo expirado, rate limit do GitHub 60/h).
**Aceite:** 35 requisitos HUB-R01–R35 com falha, dependência, aceite, método A–D e estado; independência (R26) e fiscalização (R32).

### B. Confronto com mandato e matriz
- `12-Hub` HUB-11–15: cobertos por R-IDs individualizados; o dossiê notou corretamente que `12-Hub` lista seis aceites para cinco IDs (C12) e tratou o sexto ("UX sem painel de CI") em HUB-R28. **Confere.**
- HUB-01–10 (eco-foundation/05): todos ancorados em R01–R35 (coluna Origem). **Confere.**
- ADD-0038 ("sem logs de desenvolvimento no Hub"): HUB-R28 e DP-01/02. **Confere.**
- Contradição apontada, não resolvida: `ecosystem.json:79` e MANIFEST §5.3 ainda descrevem o `hub` como Control Plane/Registry. Confirmei a descrição em `ecosystem.json:79`. **Registrada como DP-01** (correto não resolver).

### C. Lacunas materiais (impedem reconstruir sem inferência)
1. **Dono do Serviço Eco** (identidade, catálogo assinado, blob, sync, convite): o Hub diz que não é; ninguém é (REV-016).
2. **Contrato Hub↔produto para estado de sync** (REV-017) e para **deep link/destino de convite** (REV-018): o Hub depende deles e nenhum dossiê de produto os provê.
3. **Identidade de agente** (REV-006): fora do escopo do Hub, mas o grant que o Hub exibe (R23, convites) não diz quem é o sujeito.
4. **Instância de servidor da Mai** (REV-019).
5. **Desktop:** instalador e transporte desktop dependem de decisão (DP-07); HUB-R27 só garante "indisponível explícito". Mai e Fantasy não têm cliente desktop declarado (Mai: Android nativo; Fantasy: sem UI na main), então "mesma biblioteca nos dois" não é reconstruível para dois dos quatro produtos.
6. **Retenção/exclusão de conta** (L13) e **telemetria** (R31): lacuna declarada, sem política.
7. UX: jornadas existem, mas não há wireframe nem estudo; declarado (L8, HUB-R24).

### D. Verificações de forma
- Legenda `[main]/[teste-declarado]/[candidata]/[não testado]/[lacuna]`: aplicada de modo consistente (ex.: HUB-R02 `[main] parcial … [teste-declarado]`).
- Nenhum gate, CI, teste executado ou DEVICE alegado. O dossiê afirma o contrário em 3 pontos (00:3, 08 §3, 09 §4). O texto "Evidência histórica de DEVICE … não são reafirmados" é correto (NN-017).
- Decisões do proprietário: nenhuma tomada. Todas as DP-01..08 vêm com "recomendação deste dossiê (PROPOSTA)". A DP-01 recomenda B; é proposta, rotulada.
- **Defeito do produto (H1) é um achado, não decisão.** Confirmei no código (abaixo).

### E. Amostragem de código (6 conferências)
| Afirmação do dossiê | Resultado |
|---|---|
| `ecosystem.json:79` descreve o hub como "Control Plane, Host geral, Registry e Launcher" | **Confere** (linha 79). |
| `HubLoader.cs:6-7`: sem token a API pública limita ~60 req/h | **Confere** (comentário do parâmetro `Token`, linha 6). |
| `InstallationPolicy.cs:57-77`: nega sem consentimento, troca de assinante e downgrade | **Confere** (`Evaluate`: "Instalação exige ação explícita", "assinatura incompatível; não será removido", "downgrade bloqueado"; trecho real começa na linha 56). |
| `HubScreen.cs:24-33`: tela com Passado/Agora/Próximo | **Confere** (seções "Passado", "Agora", "Próximo" nas linhas 28-30). |
| H1: `DistributionReader.cs:44` usa `product.Id + "-v"` e o workflow publica `urbe-csharp-v` | **Confere em substância** (a linha real é 42, REV-024; workflow `urbe-csharp-mobile-release.yml:84,90`). |
| 205 atributos `[Fact]/[Theory]` em `Hub.Tests` | **Confere** (205). |

---

## 2. Numa

### A. Reconstrução (só pelo dossiê 10–12)
**Produto pronto.** Ambiente de autoria, conhecimento e computação de propósito geral ("cozinha, não livro de receitas"): notas Markdown em pasta real (vault), objetos/tipos/referências, banco de dados do usuário e Inspector, cálculo, documentos interativos, estudo, publicações, mídia, IA e extensibilidade; reescrita 1.0 a partir de fundamentos, preservando dados da beta 70 (`.urbe/mapa.json` e `mundo.json` nunca reescritos). Exemplo-prova: `@PersonagemA = Claudio`, referenciado no editor, exibido na leitura/exportação, editável pelo Inspector. Eco: o vault pode ter vínculo revogável com a conta; sync por tipo; grants a pessoas e agentes; capabilities para outros produtos.
**Jornadas Eco (13-Numa + 11 §5–7):** NUM-E01 offline celular→desktop com conflito visível; NUM-E02 restaurar em dispositivo novo; NUM-E03 conceder acesso (viva/histórica/cópia/snapshot, preview, revogação); NUM-E04 qualquer operação passa pelas invariantes do editor; NUM-E05 transferir projeto para Mai por manifesto; NUM-E06 standalone; NUM-E07 dados da beta 70.
**Regras:** nota/arquivo como fonte; banco por operações tipadas (nunca copiar SQLite ativo); leitura ≠ escrita ≠ redistribuição; estudo e memória pessoais por padrão; segredos e caminhos físicos não sincronizam.
**Dados e autoridade:** vault (arquivos) + `.urbe/notas.json` como autoridade única de ID/datas/pastas (AGENTS §1.2); índice e cache são projeções. Autoridade do ID semântico vs recurso Eco **em aberto** (L-01, DP-NUM-03).
**Falhas:** conflito preservado como duas versões; referência ausente/sem permissão/incompatível/revisão expirada (E/17:39); transferência parcial de blob; rename/delete/case; revogação durante operação longa.
**Aceite:** NUM-R01–R24 (24 requisitos, método A/B/C, estado `proposto`); provas T2 NUM-R21–R24 "não executadas".

### B. Confronto
- NUM-E01–E07 → R05, R23, R14/R15, R16, R17, R18, R11: **cobertura completa**.
- Mandato 10 §7 (gate 1.0) mapeado a G0–G4 em 12 §4. Duas contradições com ADD-0034/0035 apontadas como DP-NUM-01/02 (estágio "estável sem beta" e APK em aparelho). Correto não resolver.
- O dossiê original 00–10 **não menciona** Hub, Mai, Fantasy, conta, grants (11 §3): assumido, e é o "delta principal". Boa honestidade.
- 12 §3 mostra a cobertura §10.4: dos 17 itens, 7 são `[lacuna]` (G-01..G-09), todos assumidos.

### C. Lacunas materiais
1. **"Projeto" não tem semântica** (05:190; 11 §2.2): a transferência para Mai (NUM-E05) parte de "projeto", que não está definido; eco-foundation/08 diz "conjunto de recursos e relações, não zip opaco". Impede reconstruir o passo 1 da jornada (arquivo 03).
2. **ID semântico ↔ `ResourceRef`** (L-01, NUM-R04) e **autoridade de ID** (DP-NUM-03) sem resposta.
3. **Direitos/licenças de conteúdo e anexos** (G-05; NUM-R14/R15 só cobrem permissões): REV-012.
4. **Revogação × cópia/snapshot entregues, retenção** (L-03): REV-009.
5. **UX/jornadas finais** (G-01, G-04) e **comunidades** (G-03): o dossiê não mostra como é o produto na mão do usuário nas jornadas Eco (preview de concessão, resolução de conflito).
6. **Complemento não ligado** (REV-002, REV-013) e **Fantasy/Lunet/Hub não lidos linha a linha** (12 §5).
7. Dois eixos de execução (local isolada × `Job` remoto, L-02): REV-008.

### D. Verificações de forma
- Legenda aplicada em toda afirmação relevante. Cada afirmação classificada FATO/INFERÊNCIA/PROPOSTA.
- Nenhum teste, CI, gate ou DEVICE alegado ("Nada aqui alega G1, G2, CI ou DEVICE", 11:5; 12 §3).
- Decisões do proprietário: nenhuma tomada; DP-NUM-01..08 são propostas. A "Posição reconciliada" sobre IDE compartilhada (11 §8: "duas IDEs, dois produtos") está rotulada [candidata] e remete a NN-022/ADR. Aceitável.
- **Achado de segurança de repositório:** keystore de desenvolvimento versionado em `apps/numa-dinamico/tools/`. O dossiê **não abriu** os arquivos e os reporta à governança. Conduta correta (AGENTS §7, classe `extreme`). Registrado em REV-023.

### E. Amostragem de código (5 conferências)
| Afirmação | Resultado |
|---|---|
| `PluginHost.cs:174-185` grava e chama `RefreshNotes` sem `RecordSaved`/`SaveHistoryAsync`/`NoteSaved` | **Confere** (trecho lido, 0 ocorrências dos três nomes no arquivo; a verificação de efeito em runtime segue `[não testado]`, como declarado). |
| 431 `.cs` em `src` e 483 em `tests` | **Confere** (431/483; o arquivo 08:7 também fala em "483 arquivos", não em 483 testes). |
| `UrbeBetaVersion 2.0.0-beta.70`; ApplicationId `app.urbe.csharp` (:35, :55) e `app.urbe.nativepreview` (:13) | **Confere**. |
| Nenhuma dependência de SQLite em `csproj/props` | **Confere** (grep case-insensitive em csproj/props sem resultado). |
| `ecosystem.json` sem `numa-dinamico`; `apps/numa-dinamico` só com `tools/`; workflow `numa-dinamico-ci.yml` existe | **Confere** (0 ocorrências no JSON; só `tools/` com `.keystore` e `.sha256`; workflow presente). |

---

## 3. Lunet

### A. Reconstrução (só pelo dossiê)
**Produto pronto.** Lunet Hub = ambiente de criação, descoberta, distribuição e consumo de jogos 2D/2.5D mobile-first. Cinco superfícies: Biblioteca/entrada; IDE code-first (projeto em pasta comum, C#, Roslyn, preview GPU, debug, testes, profiling, IA, Studios Source↔Visual); Asset Store (aquisição com entitlement e licença em projeto autorizado); Game Store (draft/submitted/rejected/published/withdrawn, moderação, fonte privada); Launcher (download verificado, instalação por `PackageInstaller`, atualização, saves, sem IDE). **Jogo como produto:** GameId/PackageId estáveis, versões, build verificável (`BuildRecord`), ledger de proveniência de assets, assinatura do criador, saves versionados por schema. Offline-first no essencial (NN-003/023); sem Engine separado.
**Jornadas:** UJ-C1..C7 (04) e J criador/jogador; **Mai:** descobre `lunet.project.*`, `lunet.build.*`, `lunet.test.run`, `lunet.assets.*`, `lunet.run.headless`, com grants por projeto; ausência = `UNAVAILABLE` como dado; **Fantasy** lê projeto/regras/assets autorizados.
**Regras:** direito de uso ≠ redistribuição; artefato de build não é confiável por padrão; ações irreversíveis (publicar, assinar) nunca herdadas por agente; sem DRM; entitlement com uma autoridade (NN-001).
**Dados e autoridade:** projeto/código = Lunet; catálogo/licença de asset/jogo = Lunet (domínio) **ou** Eco (conflito, REV-004); instalação física e configuração = locais; saves sincronizam se o contrato do jogo permitir.
**Falhas:** manifesto inválido, ZIP malicioso, hash divergente, update incompatível mantém versão atual, chave de assinatura perdida (Keystore não exportável), executor indisponível, crash LUNET-536, partida a frio lenta LUNET-535.
**Aceite:** LUN-R01–R42, método A/B/C; D nunca alegado.

### B. Confronto
- LUN-E01–E08 → matriz 10 §1: **cobertura completa** (cada E tem R).
- Contradições com a SPEC/ROADMAP local (C1–C12) apontadas com DP-LUN-01..12: regra DEVICE do ROADMAP × ADD-0035; SPEC §21 "não implemente a loja agora" × 14; entitlement duplo; plugins; ADR 0010 desatualizado; LICENSE provisória. Nenhuma resolvida.
- `14-Lunet`: "Não decidir modelo comercial, pagamento, assinatura, execução de jogos ou toolchain remota sem provas" — **respeitado** (DP-LUN-05/07/09 não decididos).

### C. Lacunas materiais
1. **Sem `lunet.project.create` e sem saída de artefato** (REV-007).
2. **Entitlement/grant** (REV-003, REV-004).
3. **Executor/execução remota** (REV-008) e **transporte** (REV-009).
4. **Fronteira de binário** (H1a/b/c): lacuna declarada, DP-LUN-04.
5. **Modelo comercial, pagamento, moderação** — fora de escopo declarado, mas a jornada do jogador pago (LUN-R25) depende deles; aceite de R25 só testa "jogo pago só instala com direito válido" sem dizer quem emite o direito.
6. Chave do criador (R17): Keystore não exportável confirmado; aceite exige "backup" sem decidir formato (DP-LUN-06, `extreme`).

### D. Verificações de forma
- Legenda aplicada em toda tabela de requisitos (coluna Estado: "existe; declarado", "novo", "parcial").
- Nenhuma alegação de teste/CI/DEVICE; "1.244 atributos" é contagem estática (declara que não reconcilia com 1.459 do PR #1072).
- Decisões do proprietário: nenhuma tomada. Um deslize menor: 01 §4 lista "Plugins imediatos" entre os "não objetivos herdados" (REV-026).

### E. Amostragem de código (7 conferências)
| Afirmação | Resultado |
|---|---|
| `LunetCapabilityHost.CreateDefault()` registra só `text.inspect` (`:162`) | **Confere** (linha 162 e 163: apenas `LunetTextInspectionCapability`). |
| `AndroidGameApkSigner`: chave por jogo no Android Keystore, não exportável, backup "not supported in this beta" | **Confere** (linhas 10-14; doc da classe). |
| `ISaveStore` texto chave-valor (`:12`) | **Confere** (interface em `:12`). |
| `ArchitectureTests.cs:57` proíbe `Lunet.PluginHost` e `:70-72` fiscaliza Box2D 3.1.654 | **Confere** (linhas 57 e 70-72). |
| 1.244 atributos `[Fact]/[Theory]` em `tests/Lunet.Tests` | **Confere** (1.244). |
| Nenhum "breakpoint" em `src/` | **Confere** (0). |
| `VERSION` = `0.0.1-dev.1000628` | **Confere**. |

---

## 4. Mai

### A. Reconstrução (só pelo dossiê)
**Produto pronto.** Cozinha organizacional de propósito geral: pessoas, agentes, conhecimento, ferramentas, recursos, missões, relações e autoridade componíveis por primitivos, sem templates (holding por composição). Servidor C# (.NET 10) + SQLite (loop de agentes próprio, ADR-0052/DEC-0070), cliente Android nativo, sandbox `bwrap`, adaptador OpenAI-compatível. Missão com objetivo/restrições/recursos/aceite; execução durável (fila, lease, fencing, checkpoint) que sobrevive ao cliente fechado; orçamento reservado/liquidado; aprovação por hash de ação; grants delegáveis com cascata; auditoria append-only. O produto não é chatbot, nem software house, nem backend do Eco.
**Jornadas:** J1 primeiro uso, J2 compor organização, J3 convidar humano, J4 missão desconhecida investigada pela Mai, J5 pedir recurso, J6 falha e retomada com cliente fechado, J7 revisão e aceite, J8 revogação, J9 backup/restauração/migração de identidade.
**Princípio de prova (02 P1/P2, 08):** só vale como capacidade quando a **própria Mai com IA real** realiza a missão; `ScriptedModel`, CI, emulador não provam capacidade; falha observada é dado. 13 missões de prova PV-01..13.
**Dados e autoridade:** Organization, Participant, Agent, Grant, Mission, Execution, Tool, Approval, Artifact, Message, Trigger (doc 15); estados e invariantes I1–I17, falhas F1–F29 (05). Autoridade única no servidor.
**Integrações (07 §4):** só lacuna: sem `ResourceRef`, grant só por organização, egress nega rede privada; Numa por zip manual; Lunet capabilities "não enumeradas"; agente externo por zip (MCP/A2A só como referência).
**Falhas:** efeito externo pode repetir após crash (R03), estados `blocked/failed` nunca atribuídos (R10), autoconclusão sem verificação (R13), `limits` do grant ignorado (R15), reservas órfãs (R12), cleartext global no Android (C7).
**Aceite:** MAI-R01–R24 e R40–R56 (41), matriz 08 §3 por MAI-E × R × estado × prova; sequência F0–F6.

### B. Confronto
- MAI-E01–E08 → matriz 08 §3: **cobertura completa**; E03 (Numa/Lunet) e E05 (agente externo) estão em `[lacuna]`, assumido.
- `15-Mai`: "Mai antes Instituição", "sem receita", "modelos adequados à engenharia, avaliar custo/qualidade", "assinatura de chat ≠ API", "Qnax não modificada": **todos refletidos** (04 §1.2, 09 §1, SPEC:29).
- DEC-0070/0071 `decided` (conferi em `decisions.json`); o dossiê aponta que DEC-0070 foi tomada por delegação (C4/D1) e **não** a reabre sozinho. Correto.
- Contradição **entre dossiês** (REV-010): Fantasy trata "Mai opera Fantasy por capability" como requisito; Mai diz que não há integração.

### C. Lacunas materiais
1. **Integração Eco em `[lacuna]` total** (R14, R54–R56): impede reconstruir "Mai realiza missão com Numa e Lunet" (MAI-E03 é o centro da #1095).
2. **Dois conceitos de Grant:** o `Grant` da Mai (sujeito-ação-escopo organizacional, doc 15) e o grant de recurso do 17 ("autoridade do recurso"). O dossiê pede "grant por recurso com `ResourceRef`" (R14/R15), mas não diz quem emite: a Mai ou o dono do recurso (Numa/Lunet). Sem isso a delegação Eco não é reconstruível (REV-006).
3. Identidade humana: D6 (convite local provisório × contrato Eco) em aberto.
4. **Estado do documento** (REV-001): banner "não integrado", 03–05 não revisados com 06–09.
5. **Serviço**: aceite B (host Linux limpo, `kill -9`) nunca executado; `install.sh` "nunca executado em systemd real" (declarado).
6. D9 (credencial de provedor real) bloqueia todas as provas C; sem C, "capacidade da Mai" é lacuna por definição do próprio dossiê.

### D. Verificações de forma
- Legenda definida no README e aplicada. Distingue FATO/INFERÊNCIA/PROPOSTA.
- Nenhuma alegação de teste/CI/DEVICE: "Nenhum teste foi executado; não há `dotnet`" (01:28); "CI não prova DEVICE" (01:186).
- Decisões do proprietário: D1–D10 formuladas como perguntas; D10 (estágio) declarada exclusiva do proprietário. **Colisão de nome** `D1–D10` com Fantasy (REV-022).
- O README admite "rascunho" (REV-001).

### E. Amostragem de código (7 conferências)
| Afirmação | Resultado |
|---|---|
| 2.526 arquivos `bin/obj` rastreados | **Confere** (`git ls-files` conta 2.526 em `apps/institution`). |
| `network_security_config.xml` permite cleartext global com comentário "HTTPS everywhere" | **Confere** (`cleartextTrafficPermitted="true"` no `base-config`). |
| README diz 44 testes; RELATORIO diz 46; atributos = 35 `[Fact]` + 1 `[Theory]` com 11 `[InlineData]` | **Confere** (README linha 6 "44"; 18+17=35 `[Fact]`, 1 `[Theory]`, 11 `[InlineData]` = 46). |
| `Harness.cs` `ScriptedModel` marcado "SIMULATED… never evidence of real AI" | **Confere** (comentário nas linhas 10-12). |
| `Db.cs:6` cita "ADR-0001 of this Product" | **Confere**. |
| `limits` do grant gravado e não aplicado (`Commands.Institution.cs:260,290,310`) | **Confere em substância** (campo inserido e listado, sem leitura de decisão; não procurei em todo o repo). |
| Dois `ADD-0035-*` em `docs/governance/addenda/` | **Confere** (REV-030). |
Imprecisão menor: C10 diz que `failed` está em `Commands.Work.cs:13` (REV-028).

---

## 5. Fantasy

### A. Reconstrução (só pelo dossiê)
**Produto pronto.** Plataforma para RPG de mesa solo, compartilhado e híbrido (humanos e agentes). Mestre cria campanha, escolhe/constrói ruleset **declarativo** (sem programar), mundo, personagens, cenas, mapas, handouts; convida participantes por conta Eco, atribui papéis; conduz a sessão. Jogador aceita convite, assume ficha, vê só o que é autorizado. Motor determinístico é autoridade; modelo só propõe intents tipadas; rolagens reais registradas; resolução persistida antes do ACK; sessão remota por snapshot+delta; sem CRDT para combate. Verdade do mundo, conhecimento e memória separados; **audiência explícita** (`GmOnly` por padrão) e **projeção única** por participante; segredo não chega a UI/API/cache/busca/IA/export de jogador.
**Jornadas:** J1 solo com companheiros e Mestre IA; J2 mestre humano; J3 mestre + 2 jogadores remotos; J4 regras próprias; J5 derivar regras de projeto Lunet; J6 export/import/restore; J7 missão de Mai; J8 acessibilidade/mobile.
**Dados e autoridade:** Campaign/Ruleset/Actor/Scene/Session/ActionIntent/Resolution/WorldFact/Knowledge/Memory (16 + 04); compêndio com `source/license/attribution/rightsHolder/grantRef/hash`.
**Falhas:** vazamento por export/log/busca (defeito crítico), proposta obsoleta, perda de ACK, dispositivo duplo, provedor sem crédito, ruleset inválido, licença desconhecida.
**Aceite:** FAN-R01–R90 (51 requisitos), mapeados a FAN-E01–E08.

### B. Confronto
- FAN-E01–E08 → mapeamento no fim de 07: **cobertura completa**.
- `16-Fantasy` × SPEC local: coerentes; tensões RPG-I07 ("MVP não cria rede, conta ou servidor") × FAN-E02 e RPG-REQ-047 × FAN-E04 apontadas (DP-FAN-01, 3 §).
- `16`: "não fixar D&D", "não copiar conteúdo comercial", "segredo do mestre não chega ao cliente, API, cache, busca, IA nem export": refletido em D2, FAN-R14/R15/R20–R26.
- Fantasy como "prova de extensibilidade" (ECO-COMP-01/02, E-15): FAN-R60/R64 cobrem "distribuição Eco sem alterar outros produtos", **sem** especificar o contrato de capabilities do Fantasy (lacuna, "ausente").

### C. Lacunas materiais
1. **Produto pronto sem UI na main:** a reconstrução da experiência (mesa mobile "context-driven") é PROPOSTA; FAN-R80–R82 estão `ausente`, prova D. O leitor reconstrói o motor e a segurança, não a experiência.
2. **Arquitetura remota** só em princípio (05 §3); servidor de sessão sem desenho, e depende de DP-FAN-01 (RPG-I07).
3. **Mai × Fantasy** (REV-010) e **consentimento ao provedor atravessando a fronteira** (REV-011).
4. **Identidade de agente/assento** (REV-006) e **execução remota de agente** (REV-008).
5. **Direitos** de conteúdo: política SRD/ORC/CC-BY pendente de parecer (DP-FAN-06).
6. **Deep link/convite para jogador sem Fantasy instalado** (REV-018).
7. Contagem do ROADMAP defasada (RPG-010..013): lacuna declarada (DP-FAN-03).

### D. Verificações de forma
- Legenda aplicada (coluna Estado em 07: `atende [main]/[teste-declarado]`, `parcial`, `ausente`).
- Nenhuma alegação de teste/CI/DEVICE ("Nenhum teste foi executado"; "nunca alegar DEVICE").
- Decisões do proprietário: nenhuma tomada. Porém "Decisões deste dossiê D1–D10" (06 §1) usa a palavra "decisão" para propostas (a seção diz "PROPOSTA; nenhuma altera norma"); D5/D8/D9 repetem o AGENTS ou antecipam DP-FAN-01/08 (REV-022). Também 08 §1 item 10 ("só o proprietário marca") — REV-027.

### E. Amostragem de código (7 conferências)
| Afirmação | Resultado |
|---|---|
| Combate hard-coded em `hp`/`strength` (`CombatEncounter.cs:92,167,197`) | **Confere** (`ChangeResource(…,"hp",…)`, `resource.Key == "hp"`, `AttributeModifier("strength")`). |
| `WorldFact` sem audiência (`Perspective.cs:3`) | **Confere** (`record WorldFact(FactId Id, string Statement)`). |
| `GameEvent` global, sem audiência (`Campaign.cs:5-10`) | **Confere** (sem campo de audiência). |
| `CampaignCodec.cs:158-172` serializa `WorldFacts` e `Perspectives` sem projeção | **Confere** em substância (linhas 158-162 lidas). |
| `GameMasterAgent.cs:63-74` envia `worldFacts` ao modelo | **Confere** (`worldFacts = view.WorldFacts.TakeLast(16)…`). |
| `GameMasterView.cs:69` registra narração do GM | **Confere** (`RecordEvent("gm-narration", …)`); o dossiê cita a aprovação nessa linha, que está nas redondezas. |
| `ecosystem.json:138` (`tabletop-rpg`) e 72 testes em `tests/TabletopRpg.Core.Tests` | **Confere** (chave na linha 138; 72 atributos). |

---

## 6. Resumo da checagem de forma (os cinco dossiês)

| Verificação | Hub | Numa 11–12 | Lunet | Mai | Fantasy |
|---|---|---|---|---|---|
| Legenda `[main]/[teste-declarado]/[candidata]/[não testado]/[lacuna]` | sim | sim | sim | sim | sim |
| Teste, CI, gate ou DEVICE alegado | não | não | não | não | não |
| Decisão do proprietário tomada pelo autor | não | não | não (REV-026 menor) | não (DEC-0070 por delegação, apontado) | não (rotulagem "decisões", REV-022) |
| Todas as E do mandato mapeadas a R | sim | sim | sim | sim | sim |
| IDs de requisito sem órfãos | sim | sim | sim | sim | sim |
| Links relativos resolvem | sim | sim | sim | sim | sim |
| Lacunas e bloqueios registrados | sim | sim | sim | sim | sim |
| §10.5 declarado bloqueado/não executado | sim (09 §4) | sim (G-09) | sim (12 §3) | sim (09 §6/7) | sim (08) |
| Fonte de fatos fora das fontes canônicas | sim (REV-014) | sim | sim | sim | sim |
| Amostragem de código (≥3) | 6/6 confere | 5/5 | 7/7 | 7/7 (1 imprecisão) | 7/7 |

Observação honesta sobre a amostragem: escolhi afirmações **críticas e verificáveis em arquivo**. Não conferi afirmações de comportamento em tempo de execução (nada foi executado) nem as que dependem de PRs abertos (#1089, #1075, #1073, #1072, #1038; #1092/#1093; #521/#523/#526/#528), que os dossiês marcam como `[candidata]`.
