# 05 — Arquitetura, dados, sincronização, integrações, segurança e operação

Tudo **PROPOSTA [candidata]**, exceto onde marcado **[main]**. Não inventa contrato paralelo: referencia [`17-Contratos`](../../eco/17-Contratos.md) e [`18-Transicao`](../../eco/18-Transicao.md). Não cria abstração compartilhada (NN-020/NN-022): nada sai de `apps/tabletop-rpg` sem Extraction Review.

## 1. Arquitetura e ownership

**[main]** camadas: `Core` (domínio sem PackageReference, RPG-I08) ← `Persistence`, `ModelGateway`, `PlayerAgent`, `GameMaster`, `Director`. Dependências cruzadas entre Products: nenhuma (`ecosystem.json:161 "dependencies": []`, RPG-I09, NN-002).

Proposta de módulos futuros (cada um só quando o respectivo G2 existir):

| Módulo | Responsabilidade | Autoridade (NN-001) |
|---|---|---|
| Core | agregado, regras de intents, projeção de audiência | domínio da campanha |
| Rules (novo) | modelo e interpretador de ruleset declarativo, validador, compêndios com proveniência | documento do ruleset |
| Persistence | formato, migração, backup, export por papel | formato versionado |
| Agents (PlayerAgent/GameMaster/Director/Npc) | adaptadores de modelo, orquestração dirigida por evento | motor valida |
| Table (novo) | UI context-driven; consome só projeções | projeção |
| Session/Remote (novo, DP-FAN-01) | autoridade remota: valida identidade, versão, regra, persiste antes do ACK | servidor de sessão |

Ownership de dados: a **campanha** é do usuário/mestre (RPG-I10); o **ruleset** pertence a quem o autora (licença); **identidade** é da conta Eco; **segredos de provedor** pertencem ao dispositivo/segredo nativo, nunca à campanha. Nada de "shared" genérico (NN-004).

## 2. Dados, persistência, portabilidade, migração e recuperação

**[main]** formato v2 envelope+checksum, save atômico, backup, recuperação fail-closed ([02] 3.9) **[teste-declarado]**.

Proposta:
1. **Campanha em duas camadas:** (a) *mundo completo* (mestre) com fatos/eventos e audiência; (b) *visões por participante* geradas por projeção. O arquivo local é o mundo completo (do dono) e **deve declarar** "contém segredos do mestre" no envelope.
2. **Export por papel:** `export --role gm|player:<id>`; o de jogador sai da projeção ([04] §4). Import valida papel e recusa export de jogador como campanha de mestre.
3. **Log de eventos autoritativo** (`Resolution` persistida) + snapshot periódico (H3); evita arquivo único monolítico e habilita sync delta. Não usar CRDT para combate (16).
4. **Estado de IA** (perfis, NPC, Director, cursor de eventos, uso/custo) persistido com audiência `GmOnly`/`Private`; hoje é transitório e exige "bootstrap do Host" (#526 [candidata]).
5. **Migração v2→v3:** estratégia incremental, v2 lido sempre (como v1 hoje), teste de ida e volta; RPG-REQ-043/046 mantidos. Nunca perder dado do usuário (AGENTS §1.2 análogo).
6. **Mídia/mapas/handouts:** blobs verificados (hash) por contrato Blob (17): reservar → enviar → verificar → commit; referência incompleta não entra na campanha.
7. **Backup/restore:** restaurar em novo dispositivo, diagnóstico de dependências ausentes (ruleset, mídia, provedor); teste de restauração real (nível B).
8. **Retenção/exclusão:** regra explícita ao excluir campanha/convite/membro (17 exige); excluir membro não apaga eventos já resolvidos, mas revoga projeção futura.

## 3. Sessão e autoridade (solo × compartilhado)

- **Solo:** processo único, campanha local; agentes locais; sem conta/rede (cumpre RPG-I07/I10 como estão).
- **Compartilhado (FAN-E02, depende de DP-FAN-01):** servidor valida identidade/controlador, comando, versão e regra; **resolução persistida antes do ACK**; retransmissão idempotente (mesmo `intentId` → mesma `Resolution`); projeção autorizada por participante; reconexão por **snapshot + delta**. Fantasy, como dono da réplica, expõe `Sync.status(scope, revision)` com timestamp, pendências e conflitos; Hub apenas projeta esse status e não infere ACK, sucesso ou lê base do produto. Convite segue `Invitation`: interrupção por indisponibilidade permite retomar a intenção sem aceitar/conceder acesso; expirado ou revogado requer nova emissão pelo Fantasy; role/membership só é aplicado em aceitação autorizada. Versão incompatível recusada (16/17). Offline solo pode divergir; não mesclar combate concorrente.
- **Agentes na sessão remota:** o agente roda onde o dono do assento autoriza (dispositivo do dono ou worker Eco/Mai por Job, 17) e usa as mesmas intents; o servidor trata o assento como qualquer participante.
- **Falhas a provar (B):** perda de ACK, duplicata, dois dispositivos do mesmo participante, jogador cai em combate (turno automático/pular por política do mestre), reordenação de mensagens, versão incompatível.

## 4. Integrações por capability (sem dependência direta, NN-002/003/007/015)

Fantasy declara no `ecosystem.json` **capabilities** próprias quando existirem (hoje nenhuma, [lacuna]); contrato mínimo por NN-006: ID estável, versão, provider, inputs, outputs, erros, permissões, lifecycle e compatibilidade. Candidatas (todas [candidata], cada uma exige ADR/contrato):

| Integração | Direção | Natureza | Observação |
|---|---|---|---|
| **Eco (conta, convite, sync, blobs, jobs)** | Fantasy consome Eco | Identity, Invitation, Sync, Blob, Job (17) | sem Hub como dependência essencial (NN-003/023); Fantasy standalone sem conta |
| **Numa** | Fantasy lê notas/objetos do mundo (lore, NPCs, diário) por referência autorizada; exporta diário/log como publicação | Resource/Grant (17, 13-Numa NUM-E03/E05) | acesso viva/histórica/cópia/snapshot; **leitura não implica escrita nem redistribuição**; sem import direto de código do Numa |
| **Lunet** | Fantasy lê projeto/regras/assets autorizados e adapta (FAN-E05, LUN-E07) | Resource/Grant, Capability | derivação por autoria com validação do motor; preserva origem/direitos. Eventual entitlement comercial, somente quando exigido pelo catálogo, não substitui grant da fonte nem direito/licença para adaptação; conteúdo privado permanece privado na derivação e saída até autorização explícita para outro público/destino; **sem** Lunet → Fantasy ou Fantasy → Lunet direto (NN-002) |
| **Agente Eco externo (possível consumidor)** | Interface genérica de domínio Fantasy somente se capabilities forem publicadas no contrato comum e descobertas pelo chamador; nomes/ações seguem decisão e evidência do contrato, não são assumidos aqui | Capability + Grant (17) | composição opcional, sem mandato Mai↔Fantasy próprio nem dependência; ausência explícita até capability e provider existirem; agente externo não vira Mestre IA nem jogador |
| **IA unificada do Ecosystem** (AGENTS §1.3, ADR-0033) | consumir/alinhar por contrato, sem terceiro Runtime nem dependência dura | Capability | Fantasy mantém seu Model Gateway; extração só com NN-022 e consumidores reais; segredos nativos |

**Mensagens Eco — ownership transversal:** ver [04 §7](04-Dominio-regras-e-segredo.md#7-conversas-mensagens-eco-e-agentes-de-dom%C3%ADnio). Fantasy consome a autoridade comum de conversas e de identidade/agentes quando disponível; não cria produto de mensageria, segundo histórico ou runtime geral. Fantasy é a autoridade exclusiva de regras, sessão, resolução, segredo de campanha, papéis de jogo e política de custos de inteligência dentro de seu domínio. As mensagens carregam apenas contexto explicitamente autorizado e referência estável; não substituem `Resolution`, `Job`, grants ou artefatos.

**Não fazer:** importar tipos de Urbe/Numa/Lunet/Mai; chamar GitHub como IPC (NN-015); criar `shared/` genérico (NN-004).

## 5. Segurança, privacidade, direitos e permissões delegáveis

- **Ameaças relevantes:** vazamento de segredo do mestre (§[04] 4); extração de segredo do prompt de Mestre IA por jogador (injeção via narração/fala); rolagem viciada; replay de intent; escalada de papel; convite vazado; conteúdo licenciado indevidamente; credencial de provedor exfiltrada; prompt injection em compêndios/notas importados; abuso de custo.
- **Injeção:** texto de jogador/NPC/importado é **dado**, nunca instrução; saída de modelo só é aceita se decodifica para intent tipada (já em `PlayerIntentDecoder`/`GameMasterProposalDecoder` **[main]**); o Mestre IA não pode revelar a jogador fora de `reveal_fact` aprovado.
- **Dado a consumidor e provedor — REV-011:** a audiência/classificação e as restrições de divulgação acompanham cada recurso e sua proveniência através de grant, capability, derivação, artefato, export, trace, notificação, busca e processamento por modelo. Um grant para a campanha autoriza somente as ações e leitores nomeados; **não** autoriza encaminhar conteúdo a outro provedor, Mai, export, log ou terceiro. Autorização de conversa/histórico, grant de domínio Fantasy e consentimento/política de divulgação ao provedor são verificações distintas; nenhuma implica as demais. O consumidor revalida a classe e o destino antes de cada efeito e não pode rebaixá-la; conteúdo cuja classe/uso permitido não possa ser determinado fica fail-closed para transmissão externa. A projeção `GmOnly` estritamente local/manual exige papel/sessão local autorizados e grant Fantasy aplicável; autorização de conversa/histórico só se aplica quando a projeção vier de Mensagens, e não se exige consentimento de provedor. Antes de despacho externo pelo Mestre IA, consentimento explícito para o destino/provedor é gate; participantes afetados recebem aviso prévio quando aplicável; o recibo de envio, quando confirmado, é resultado posterior. Se aviso ou capacidade de registro obrigatório não puder ser cumprido conforme contrato/política, o despacho externo não ocorre; falha/timeout não confirma envio. Para Mai/agentes Eco, a mesma classe e restrição devem ser honradas pelo runtime/consumidor compartilhado, sem presumir consentimento por SSO ou membership. O vocabulário e os campos canônicos são responsabilidade de `17-Contratos.md` (consolidação transversal em andamento); este requisito não cria schema concorrente. DP-FAN-08 continua cobrindo a política de Fantasy para seu próprio gateway, separada da obrigação transversal.
- **Credencial do provedor:** hoje por **nome de variável de ambiente** ([02] 3.10); em Android, usar armazenamento seguro nativo / segredos do Eco (AGENTS §1.3); nunca na campanha, no export, no log (RPG-REQ-048 **[main]**). Rotação e revogação.
- **Permissões (NN-016):** deny-by-default por papel: Mestre (tudo na campanha), Jogador (suas personagens + projeção), Observador (projeção pública), Agente (as do assento). Grants a terceiros (Mai/Numa/Lunet) por recurso/ações/expiração; revalidar a cada operação. Identidade/SSO e descoberta não concedem acesso a segredos, execução, ferramentas ou orçamento. Custo segue pay-as-you-go; limites financeiros são opcionais e explícitos, não obrigatórios por padrão.
- **Aleatoriedade:** RNG não criptográfico serve solo; em remoto, o servidor sorteia e registra `(fórmula, resultado, fonte)` na `Resolution`; nunca rolar no cliente.
- **Moderação (R5):** denúncia/bloqueio/expulsão por mestre; conteúdo gerado por IA segue política do provedor; **não** decidir política de conteúdo aqui (DP-FAN-09).
- **Direitos/proveniência — REV-012:** Fantasy usa `ResourceRef` e `Grant` de `docs/eco/17-Contratos.md` para referência, sujeito, ações, validade, escopo e autorização. A proposta transversal em revisão centraliza metadados comuns de proveniência/direitos e classificação no contrato Resource; Fantasy os preserva e os estende apenas com semântica própria de ruleset quando necessária. Não define uma segunda lista de campos, vocabulário de licença ou concessão (`grantRef`/hash etc. não são um esquema paralelo). Metadados conhecidos e desconhecidos permanecem vinculados ao item em derivação, cópia, exportação e publicação; nenhum elo pode apagar ou ampliar os direitos/restrições da origem. Ler/referenciar não concede adaptação, publicação, redistribuição ou sublicença. Derivação de Lunet depende de concessão do titular e mantém vínculo com a revisão de origem; classe ou direito desconhecido/incompatível bloqueia transmissão externa e publicação até contrato/autoridade resolver o caso. CC-BY exige atribuição, link à licença e indicação de alterações; outros regimes exigem análise aplicável. Isto é requisito de integridade, não parecer jurídico.

**Mensagens e estado:** conteúdo de conversa segue a autoridade transversal e seus estados de entrega/sincronização/falha; conteúdo de jogo e resolução seguem a revisão do domínio Fantasy. Sincronizar uma mensagem não resolve uma jogada; resolver uma jogada não implica entregar uma mensagem. Continuidade entre produtos referencia o mesmo histórico autorizado e não duplica conversas com autoridades conflitantes. Mensagens atrasadas, indisponíveis ou sem grant nunca substituem o estado atual de uma sessão.

## 6. Desempenho, plataforma e operação

- **Plataforma:** C# (RPG-REQ-001, NN-005); Android nativo primeiro (sem WebView, #528 [candidata] e padrão do Ecosystem), Windows depois (por analogia ao Urbe; para Fantasy, alvos iniciais são DP-FAN-10 se não houver decisão registrada — RPG-020 `[ ]` no ROADMAP).
- **Orçamentos propostos (hipóteses a medir, nível D onde for aparelho):** abrir campanha e retomar última sessão em poucos segundos em aparelho de entrada; salvar sem bloquear a UI (já atômico); renderização de mapas/fog com limite de tokens por cena a definir; consumo de bateria/rede em sessão de 3 h; memória do prompt limitada e explicada. **Nenhum número medido** [lacuna].
- **Ociosidade zero** (RPG-I05): nenhum polling de LLM; agentes só por evento.
- **Operação:** observabilidade de agentes e uso (NN-008/021): quem agiu, qual modelo, custo ou "desconhecido", correlação com `Resolution`; sem conteúdo de prompt. Servidor de sessão (se houver): SLO, capacidade e restore a medir na T2 do 18-Transicao [lacuna]; **não instalar nada na Qnax**.
- **Limites reais conhecidos [main]:** 4096 entradas/coleção, combate ≤32, mensagens do gateway 64/16k/64k, janelas de prompt 16/16/12. Registrá-los na UX quando atingidos (explicar o limite).
