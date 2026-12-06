# 02 — Coerência transversal entre os cinco dossiês e `17-Contratos`

Teste documental, não execução. Para cada tema da #1095: o que cada dossiê diz, se há **uma** definição (NN-001) ou **duas**, e onde. Convenções: "17" = `docs/eco/17-Contratos.md`; "E-06" = `docs/proposals/eco-foundation/06-Plataforma-dados-sync.md`; "E-07" = `…/07-Composicao.md`. Julgamento: **coerente** (uma definição, os dossiês concordam), **coerente com lacuna** (concordam no que dizem, mas ninguém define uma peça) ou **duas definições** (NN-001).

| # | Tema | Julgamento |
|---|---|---|
| 1 | Identidade Eco única | coerente com lacuna (identidade de agente) |
| 2 | Hub de usuário final e standalone | coerente (com um ponto de contrato aberto) |
| 3 | Sincronização por semântica | coerente com lacuna (dono e estado) |
| 4 | Catálogos e licenças | **duas definições** (entitlement/catálogo) |
| 5 | Recursos e proveniência | **duas definições** (modalidades, direitos) |
| 6 | Permissões delegáveis | coerente com lacuna (grant de recurso × grant organizacional) |
| 7 | APIs/capabilities descobríveis | coerente com lacuna (registry e transporte remoto) |
| 8 | Execução remota autorizada | **duas definições** (Job × Execution × executor) |
| 9 | Composição emergente | coerente com lacuna grave (matriz de integração ausente) |
| 10 | Fronteira Hub do Eco × Lunet Hub | coerente no princípio; DP duplicada |

---

## 1. Identidade Eco única
- **17** `Identity`: authenticate/refresh/revoke/profile/device; autoridade "identidade Eco". **E-06**: conta com ID estável não baseado em e-mail; IdP autentica, domínio autoriza; nativos públicos usam OIDC com navegador externo e PKCE.
- **Hub** (05 §1–2, R04–R07): cliente OIDC; nunca guarda senha; refresh no cofre do SO; contas nunca se mesclam. **Numa** (11 §4): consome identidade, não implementa IdP; vault ↔ conta é vínculo revogável. **Lunet** (07 §1): conta Eco opcional; deve reconciliar o `EcosystemHostClient` (Binder) com a identidade Eco sem segunda autoridade. **Mai** (02 Q8, D6): humanos hoje são principais locais com token; espera `Identity`/`Invitation` Eco ou convite local transitório com migração. **Fantasy** (FAN-R02/R03): conta Eco, membership e papéis por campanha.
- **Coerência:** todos assumem a mesma conta e o mesmo fluxo; ninguém cria identidade paralela. Mai e Lunet mantêm mecanismos locais *até* o contrato existir, declarando migração (Mai D6/R43; Lunet 07 §2).
- **Lacuna:** **identidade de agente** (REV-006). 17 não a define; Numa ("agente é participante autenticado"), Mai (`Participant` = conta humana ou `agent id`; MAI-R56 agente externo como principal próprio), Fantasy ("assento" de agente) e Lunet ("concessão a agentes") a usam sem definição comum. Também não definem se o convite de MAI-R11 e de FAN-R03 usa o mesmo `Invitation` (17).
- **Lacuna:** quem opera o IdP/serviços (REV-016).

## 2. Hub de usuário final e standalone
- **ADD-0038/12-Hub**: Hub não é backend nem dependência de execução; sem logs de desenvolvimento. NN-003/023.
- **Hub** (01 §2, 05 §6, R26/R32): Hub só abre, instala, mostra estado; o essencial dos produtos roda sem ele; fiscalização nova proposta (DP-07). **Numa** (11 §10, NUM-R18), **Lunet** (R35), **Mai** (04 §1.1; 07 §4.1 "Mai nunca pede token ao Hub"), **Fantasy** (FAN-R01/R64): cada um declara o standalone com prova própria.
- **Coerência:** uma só definição, repetida sem divergência. O Hub não aparece como dependência em nenhum dossiê de produto (conferi por busca: Numa 11 §10, Mai 06:23, Fantasy 05 §4, Lunet 07 §2).
- **Ponto aberto de contrato:** o Hub depende de contratos que os produtos não prometem (estado de sync, deep link/destino de convite; REV-017, REV-018), e a Mai é servidor (REV-019).
- **Defeito encontrado (não é incoerência):** a UX atual do Hub (Passado/Agora/Próximo, painel de CI) contradiz 12-Hub; o dossiê o registra (C1, C2, C11) e não decide.

## 3. Sincronização por semântica de dado
- **E-06** (ECO-SYNC) fixa o envelope (recurso, operação idempotente, revisão-base, ACK só após persistir, cursor + snapshot, tombstones, conflito preserva ambas as versões) e uma tabela de consistência por tipo (texto/código; assets por hash; preferências; registros Numa; Mai servidor/lease; Fantasy eventos com autoridade; histórico por snapshot).
- **Numa** (11 §5.1, NUM-R05–R12): detalha por tipo de dado do vault; banco por journal de operações tipadas, nunca arquivo. **Lunet** (R02, R27, 07 §1): projeto via Git/delta; saves por schema/revisão; conflito preserva versões. **Mai**: servidor é a autoridade; sem CRDT; grants/orçamento/jobs por lease. **Fantasy** (05 §3, R05, R06, R50–R52): autoridade remota, `Resolution` persistida antes do ACK, snapshot+delta, sem CRDT em combate. **Hub** (R18): só exibe estado.
- **Coerência:** concordam com E-06 e com a regra "cada domínio é dono do seu conflito". Não há duas definições do envelope.
- **Lacunas:** (a) quem implementa o transporte/journal (REV-016); (b) como o Hub lê o estado (REV-017); (c) a mesma operação de "conflito preservado" é prometida em Numa (NUM-E01), Lunet (R02) e Fantasy (R50), mas 17 `Sync` só tem `conflicts` como verbo, sem estado de conflito comum (17, seção "Estados", lista `pending/sent/accepted/conflict/rejected`; ninguém mapeia seus estados locais a ele).

## 4. Catálogos e licenças — **duas (na verdade três) definições**
| Fonte | Quem é a autoridade de catálogo/licença/entitlement de asset e jogo |
|---|---|
| E-06 (tabela de ownership) | "Catálogo e licença de asset/jogo: **Lunet**" |
| 14-Lunet (domínio) | `Entitlement`, `Listing`, `Asset` dentro do domínio Lunet |
| Lunet 05:12, 06:55, DP-LUN-10, LUN-R25 | "autoridade comercial futura (**Eco/loja**)"; "Conta, entitlements, biblioteca online, catálogos: **Plataforma Eco**" |
| Lunet 07 §1 | catálogo de assets/jogos: "para jogos/assets, domínio Lunet" |
| Hub 05:17, 01 §4, DP-03 | "Entitlement (Lunet): fora do Hub"; entitlements/loja/launcher do Lunet |
| 17 | só `Catalog` de produtos/versões/plataforma/artefato (catálogo assinado); **nenhuma** responsabilidade de Entitlement, Listing, moderação ou pagamento |
- **Resultado:** conflito NN-001 (REV-004), com uma contradição **dentro** do Lunet (REV-003). Não é só semântico: a fonte do direito decide quem pode revogar, se o Hub vê o direito e onde mora o dado de pagamento.
- **Catálogo de produtos do Hub × catálogo de jogos do Lunet:** os dois dossiês os distinguem corretamente (Hub 01 §4; Lunet 07 §1). **Coerente.**
- **Licenças:** quatro vocabulários (REV-012).
- **Seleção de produtos:** Hub R30 limita o catálogo aos quatro produtos Eco; `ecosystem-ai`, `math-authoring`, `atlas-forge` fora; coerente com E-08 ("Demais componentes … não anunciar como produtos ativos"). **Coerente.**

## 5. Recursos e proveniência — **duas definições**
- **17** `ResourceRef` = provider/tipo/ID/revisão/seletor; "nunca caminho ou e-mail". **E-07**: `ResourceRef` com "metadados seguros, provenance e direitos".
- **Modalidades:** seis (E-07), quatro (13-Numa; Fantasy 05 §4), quatro diferentes (Numa 06/09) (REV-005).
- **Identidade de recurso × ID do produto:** Numa não resolveu (L-01, DP-NUM-03); Lunet usa `GameId`/`PackageId` (parcial local) e promete `ResourceRef` (R21); Mai não tem `ResourceRef` (07 §4.2); Fantasy usa `projectId + revision` na derivação (04:50). Cada produto vai ter de mapear seu ID ao 17; ninguém prova que o mapeamento é injetivo e estável.
- **Proveniência:** Mai (R54: origem do artefato + estado de restrição), Lunet (R14: ledger por build), Fantasy (R14: `grantRef`/`hash`) e Numa (08:160: SHA-256 de fontes, sem modelo de direitos) usam campos diferentes.
- **Coerente:** o *princípio* ("direito de uso ≠ redistribuição; leitura ≠ escrita; referência quebrada é diagnóstico") aparece idêntico nos cinco.

## 6. Permissões delegáveis
- **17** `Grant`: request/issue/inspect/revoke; "autoridade do recurso"; "dono delega dentro da autoridade; colaborador só ações concedidas; agente não lê credenciais/root". **E-07** ECO-GRANT: delegado não expande nem concede a si mesmo; revalidação em execução; aprovação ligada ao hash.
- **Numa** (NUM-R14/R15): preview de abrangência, revogação a cada operação, leitura ≠ escrita ≠ redistribuição, subconcessão ≤ original. **Lunet** (07 §3): concessão por projeto, `agent.act` nunca herdado, ações irreversíveis (publicar/assinar) nunca herdadas. **Mai** (07 §1.3, R48/R49): delegação sem root, aprovador delegável sem autoaprovação, `limits` aplicado, aprovação atômica. **Fantasy** (05 §5): deny-by-default por papel; grants a terceiros por recurso/ação/expiração. **Hub** (R34): Host/Grants locais (Android) reaproveitado.
- **Coerência:** as regras são as mesmas em substância (revalidar, não ampliar, revogar em cascata, hash da ação). Nenhum dossiê enfraquece NN-016.
- **Lacuna / duas leituras de "Grant":** há (a) o `Grant` do Host local Android (Hub/Lunet, ADR-0024/0027), (b) o `Grant` do doc 15 da Mai (sujeito/ação/escopo organizacional, "só por organização" hoje) e (c) o `Grant` de recurso do 17 (emitido pela autoridade do recurso). A cadeia "dono do vault → organização Mai → agente → capability Numa" exige que (b) e (c) se componham; nenhum dossiê define como. Também não há revogação cruzada: revogar o grant Numa invalida o grant interno da Mai? (Mai R15/MAI-R55 só trata referência revogada como dado.)
- **Propriedade de segredo:** REV-011 (classificação não atravessa a fronteira).

## 7. APIs e capabilities descobríveis
- **17/E-07**: CapabilityDescriptor (ID/versão, schemas, erros, efeitos, escopo, permissões, idempotência, cancelamento, custo, compatibilidade); "registro de providers"; descoberta devolve só o que o chamador pode ver; **descoberta não é autoridade**; MCP é candidato de interoperabilidade com agentes, não substitui identidade, permissões ou operações de domínio.
- **Hub:** não define capabilities de produto (NN-007) e só abre. **Numa** (11 §7.1): ler/consultar/editar/exportar/estruturar, todas pelas invariantes do editor; **Lunet** (07 §3): oito capabilities `lunet.*@1`; **Fantasy** (05 §4): `fantasy.ruleset.validate`, `fantasy.campaign.generate-encounter`, `fantasy.session.summarize` (candidatas); **Mai**: consome; `tools.list` interno; MCP/A2A só como referência (07 §5).
- **Coerência:** NN-006/NN-007 respeitados por todos; nenhum usa `if host == X`.
- **Lacunas:** (a) o **registry** é três coisas: `ecosystem.json provides` (estático; Lunet só tem `text.inspect@1.0.0`, confirmei `LunetCapabilityHost.cs:162`), Host local Android, e o "registro de providers" do E-07 (inexistente); (b) **transporte remoto** (REV-009); (c) **lacunas de conteúdo** da superfície Lunet (REV-007) e do consumidor Mai ("capabilities do Lunet não enumeradas", Mai 07 §4.2) — as duas pontas descrevem a mesma interface sem se referenciarem.

## 8. Execução remota autorizada — **duas definições**
- **17** `Job`: enqueue/lease/checkpoint/complete/cancel; autoridade "executor autorizado"; sequência com fila/lease/fencing/worker isolado. **E-06/07**: worker remoto só se runtime e ferramentas remotas forem implementados e provados; "se só local, aguardar disponibilidade sem fingir execução".
- **Mai**: `Execution` interna com lease/fencing/checkpoint, fila durável, sandbox `bwrap` sem rede; proposta de "mapear, não unificar" com `Job` 17 (05:259). **Lunet**: DP-LUN-09 sem decisão (H2: sem executor → `UNAVAILABLE`). **Fantasy** (05 §3): "worker Eco/Mai por Job". **Numa** (11 L-02): execução isolada local × `Job` remoto sem unificação. **Hub**: fora do papel.
- **Resultado:** quatro modelos mutuamente coerentes no *princípio* (nada de fingir execução), sem uma definição única de **quem é o executor** (Mai? serviço Eco? aparelho do usuário?) e com uma incompatibilidade técnica não examinada: o sandbox da Mai nega rede e roda em Linux; o build Lunet depende de toolchain Android (Lunet 07 §6). REV-008.

## 9. Composição emergente
- **E-07** descreve ECO-COMP-01 (Numa→Mai→Lunet→Fantasy) e ECO-COMP-02 (fluxo não antecipado); **E-13/E-14** em `eco-foundation/10-Validacao.md`.
- Cada dossiê descreve **sua ponta** corretamente: Numa (NUM-E05/R17), Mai (MAI-E03/R14/R54/R55), Lunet (R28–R32), Fantasy (FAN-R16/R61/R62). Ninguém descreve o **meio**: o grant entre elos, o transporte, o dono do artefato, os direitos que acompanham.
- **Faltas:** a matriz de integração (mandato F5, REV-015), a identidade de agente (REV-006), o transporte (REV-009), o esquema de direitos (REV-012), o registry (§7).
- A prova E-14 ("fluxo escolhido depois") só é possível se as lacunas acima forem fechadas **antes** de congelar contratos; hoje o desenho para a ponta Mai→Numa é "zip manual" (Mai 07 §4.2).
- Teste documental da jornada: arquivo 03.

## 10. Fronteira Hub do Eco × Lunet Hub
- **Hub 01 §4:** Hub nunca lista/instala/executa jogos e assets; Lunet Hub não reimplementa conta nem instalação do próprio app Lunet; o Hub apenas abre.
- **Lunet 07 §2 e DP-LUN-04:** "Hub gerencia instalação do Lunet; Lunet Hub gerencia biblioteca de jogos" (PROPOSTA); binário separado ou único (H1a/b/c) em aberto.
- **Coerência:** concordam no princípio, nos mesmos termos. A diferença está em (a) Lunet 10:54 cita `12-Hub` como fonte de uma biblioteca de jogos, o que o Hub proíbe (REV-020), e (b) cada um tem sua DP (DP-03, DP-LUN-04) para o mesmo objeto (REV-021). Também há risco de duplicação do instalador (PackageInstaller): Hub (R14) e Lunet Launcher (LUN-R23) implementam o mesmo adaptador; NN-022 não se aplica (consumidores reais agora existem, mas a extração não foi estudada).

---

## 11. Conflitos de IDs

**Requisitos (sem colisão):** HUB-R/HUB-NN, NUM-E/NUM-R, LUN-E/LUN-R, MAI-E/MAI-R, FAN-E/FAN-R, E-NN (provas), ECO-* (contratos candidatos). Conferi: nenhum ID de requisito definido duas vezes; nenhuma referência órfã. Um ponto de cuidado: `HUB-01..15` (E-05/12-Hub) e `HUB-R01..R35` (dossiê) coexistem; o Hub traduz (08 §1). Há dois "11" e dois "12" nas pastas (REV-029).

**Decisões (colisões e duplicatas):**
- IDs: Hub `DP-01..08` (sem prefixo), Numa `DP-NUM-01..08`, Lunet `DP-LUN-01..12`, Fantasy `DP-FAN-01..12` e `D1..D10` (propostas do dossiê), Mai `D1..D10` (pendentes). `D1..D10` aparece em Mai e em Fantasy com sentidos opostos (REV-022). Nenhum dos 5 formatos corresponde ao de `decisions.json` (`DEC-NNNN`), e nenhum agente pode registrá-las (AGENTS §3).
- Duplicatas de pergunta (REV-021): (a) identidade técnica × nome público; (b) regra de aparelho × ADD-0035 (Numa DP-NUM-02, Lunet DP-LUN-03; Mai e Fantasy tratam como já resolvido pela ADD-0035); (c) estágio de versão; (d) chaves de assinatura (Hub DP-06, Lunet DP-LUN-06, Fantasy DP-FAN-11, Numa keystore em `apps/numa-dinamico/tools`, Mai DEC-0071); (e) fronteira Hub/Lunet Hub; (f) entitlement; (g) execução remota; (h) identidade de agente; (i) retenção/exclusão.
- **Duas recomendações em sentido oposto sobre o mesmo objeto:** (f) acima. As demais duplicatas concordam.

## 12. O que ficou fora desta análise
Não verifiquei `eco-foundation/01–04, 09`, o conteúdo de `docs/contracts/*.json` (host-api, permissions) nem ADRs além dos citados. Os julgamentos acima valem para o que os dossiês dizem, não para o código dos Hosts (exceto os pontos amostrados no arquivo 01).
