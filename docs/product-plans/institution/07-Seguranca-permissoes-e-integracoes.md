# 07 — Segurança, permissões, direitos e integrações

> Parte do [dossiê Mai](README.md), como especificação candidata, não normativa. Marcas: **[main]**, **[teste-declarado]**, **[candidata]**, **[não testado]**, **[lacuna]**. Evidência em [01-Auditoria-interna.md](01-Auditoria-interna.md) (01 §Sx). Requisitos MAI-R01..R15 em [02](02-Perguntas-lacunas-e-requisitos.md); os novos, **MAI-R48 em diante**, são **[candidata]** (os MAI-R40..R47 estão em [06](06-Arquitetura-dados-e-operacao.md)).
> Nada foi executado nesta missão. Itens de risco marcados **HIPÓTESE** precisam de prova antes de virarem defeito.

## 1. Modelo de autoridade hoje

### 1.1 Peças [main]

| Peça | Como funciona | Evidência |
|---|---|---|
| Dono | Principal único com `is_owner=1`, criado por código de uso único no bootstrap. **Ignora grants** (`Authz.Require` devolve sem checar, `src/Institution.Core/Application/Authz.cs:82-83`) | 01 §S1, S7 |
| Grant | (sujeito, ação com padrão, escopo `instance` ou `org:<id>` com subárvore, `delegable`, `requires_approval`, expiração, pai) | `Authz.cs:35-99` |
| Delegação | Só dentro de grant `delegable` que cubra ação, escopo e validade; autoelevação recusada; revogação **em cascata**, revalidada a cada `Execute` e a cada passo do agente | `Commands.Institution.cs:265-295`, `Platform.cs:113-125`, `AgentRunner.cs:41` |
| Aprovação | SHA-256(`ação\n` + JSON canônico dos parâmetros), vinculada a requerente e ação, expira em 7 dias, uso único; **decisor só o dono**, que não decide o próprio pedido | `Platform.cs:169-203`, `Commands.Institution.cs:321-331` |
| Token | Guardado como hash; revogável; expiração opcional; limite de 10 falhas por IP em 10 min, em memória | `Program.cs:76-86` |
| Auditoria | Append-only por gatilho; parâmetros redigidos por nome de campo | `Db.cs:182-183`, `Kernel.cs:92-100` |

**[teste-declarado]** (A, com `ScriptedModel`): grants/escopo, autoelevação, cascata, aprovação por hash e replay, revogação em trabalho já enfileirado, prompt injection sem autoridade (`InstitutionTests.cs:61,75,98,116,132`). Nenhum com IA real, e nenhum em servidor real **[não testado]** em B/C.

### 1.2 Lacunas de autoridade (FATO de código; impacto = INFERÊNCIA)

1. **Dono = root.** MAI-E08 pede "sem root ou autoelevação". Sem autoelevação, mas root existe, e um grant `*` em `instance` equivale funcionalmente a root para tudo que não seja `Auth.Owner`. Um único dono é ponto único de falha e de comprometimento (01 §S7).
2. **`limits` morto.** O campo é gravado (`Commands.Institution.cs:260,290,310`) e nunca lido (**FATO**, conferido pelo coordenador). Um grant que promete "limite" não limita nada. É armadilha de segurança: o operador pode crer que um teto existe.
3. **Grant só por organização/instância.** Não há grant sobre recurso específico (artefato, projeto Numa, asset Lunet). O doc 15 define `Grant(subject, resource, actions, limits, expiry, parent)`; o contrato [17](../../eco/17-Contratos.md) pede recurso identificado por provider/tipo/ID/revisão. Hoje a autoridade de artefatos/workspace usa regras ad hoc por missão/dono (`Commands.Tools.cs:13-41,276-287`).
4. **Aprovador único.** Só o dono decide. Sem comitê, delegado, regra, nem segundo humano.
5. **`Auth.Self` amplo.** Qualquer principal ativo pode chamar comandos como `messages.send`, com regras internas por entidade. **INFERÊNCIA:** um agente com `messages.*` na allow-list acorda qualquer agente sem grant específico; custo limitado só por profundidade, fan-out e orçamento (MAI-R08).
6. **Token emitido para agente** (`tokens.create` exige só `Must principals`). **INFERÊNCIA:** um agente externo com esse token age com a identidade do agente, sem teste dedicado.
7. **Corrida de aprovação [HIPÓTESE].** A marcação de uso é `UPDATE … WHERE used_at IS NULL` sem checar linhas afetadas (`Platform.cs:135`), com verificação em leitura anterior. Dois usos concorrentes do mesmo `approval_id` podem passar. Sem teste.
8. **Aprovação pendente sem prazo na execução.** A aprovação expira, a execução `waiting` não tem temporizador (01 §S4.3).
9. **Agente reescrevendo as próprias instruções [HIPÓTESE]**, dependente de grant `agents.update` no próprio escopo, sem barreira específica nem revisão (01 §S2).

### 1.3 Permissões delegáveis desejadas (PROPOSTA, depende de decisão)

Para sustentar "Mai realiza missões por si dentro das permissões", o modelo deve permitir que o dono delegue, de forma estreita e revogável:
- **Poderes de gestão por escopo**, sem root: criar agentes, orçamentar, aprovar ações de classes declaradas, dentro de uma subárvore e de um teto numérico.
- **Pedido de recurso** pelo agente a quem tem autoridade delegada (MAI-R07), com a missão bloqueada visível até a decisão.
- **Aprovador delegável** com impossibilidade de aprovar o próprio pedido e de aprovar acima do que recebeu.
- **Grant por recurso** com `ResourceRef` e `limits` aplicados (MAI-R14/R15).
- **Revogação entre humanos** dentro do que cada um recebeu (MAI-R11).

Escolher o desenho (papéis, tetos, comitês) é decisão de produto/arquitetura (NN-011) e **não** é tomada aqui. Ver decisões pendentes propostas em [09](09-Confronto-roadmap-e-mandato.md) §3.

### 1.4 Requisitos novos de autoridade

- **MAI-R48 — Autoridade sem ponto único [candidata].** Múltiplos principais com poder de gestão delegado em escopo e teto; o dono pode existir como recuperação, mas a operação normal não depende dele ser root; aprovadores delegáveis sem autoaprovação. *Origem:* MAI-E08, 01 §S7. **Aceite:** A (delegado não excede o recebido; autoaprovação recusada; corrida de aprovação fechada) + C (missão real com aprovação por delegado). Estado: **[lacuna]**.
- **MAI-R49 — Integridade da decisão e da espera [candidata].** Uso de aprovação atômico (falha se nenhuma linha foi marcada), execução em `waiting` por aprovação com prazo e terminal explícito, e instruções de agente alteráveis só por quem tem grant, com revisão auditável. *Origem:* 01 §S4.3, S7, S2. **Aceite:** A (duas chamadas concorrentes; expiração; autoalteração recusada). Estado: **[lacuna]**; corrida **[não testado]**.

## 2. Segurança e privacidade

### 2.1 Sandbox e egress

**FATO [main].** `bwrap --unshare-all --cap-drop ALL --uid 1000`, `/usr` somente leitura, workspace em `/work`, ambiente limpo, `prlimit` (AS/NPROC/FSIZE/CPU/NOFILE), timeout e kill da árvore (`Execution/Sandbox.cs:57-97`); indisponível em vez de degradar sem `bwrap`/fora do Linux (`:32-50`). **Sem seccomp nem cgroups.** Egress: só IP público, resolução fixada, redirects revalidados, portas 80/443/8080/8443 (`Execution/Web.cs:13-80`); **com `HTTPS_PROXY` a fixação de IP é desligada** (`:48-57`). **[teste-declarado]** (escapes, segredos, rede, fork bomb, memória, SSRF), com *skip* se `bwrap` ausente.
**HIPÓTESES:** `prlimit --as` falha com runtimes que reservam muita memória virtual (node/V8); rebinding via proxy; ausência de seccomp amplia superfície de kernel. Nenhuma provada.
**INFERÊNCIA.** Como endereços privados são sempre negados, nem `web.fetch` nem ferramentas http genéricas chegam a Numa/Lunet em rede privada ou Tailscale. A integração precisa de um caminho de ingresso contratual (seção 4), não de relaxar o egress.

### 2.2 Segredos e tokens

- Segredos: `secrets.json` 0600 ou `INSTITUTION_SECRET_*`, em claro, fora de backup, removidos de logs por valor (≥6 caracteres) (`Support.cs:11-46`). **[teste-declarado]** na exclusão do backup.
- `access_token` aceito também por query string (`Program.cs:82`). **HIPÓTESE:** vazamento em logs de proxy/servidor.
- `GET /files/handoff/{file}` exige só autenticação, sem checar missão/organização (`Program.cs:182-185`). Nome não adivinhável (`hof_<20 hex>`); risco baixo (**INFERÊNCIA**).
- Relação com `from_id/to_id` sem validação contra tabela (`Commands.Institution.cs:165-175`): lixo e inferência errada, não vazamento direto.

### 2.3 Android

- **Contradição interna (FATO).** `Resources/xml/network_security_config.xml:6` define `cleartextTrafficPermitted="true"` no `base-config` global, enquanto o comentário do arquivo diz "HTTPS everywhere by default". O guia manda digitar `http://100.x.y.z:8740`. O Bearer trafega em claro se o usuário apontar para HTTP fora de rede cifrada (**HIPÓTESE de risco de uso**). **Corrigir exige decisão**: ou o texto claro fica restrito a redes privadas declaradas, ou o produto exige TLS. Não é decidido aqui.
- Token no Android Keystore (AES-GCM, não exportável) **[main]**; `ReadCache` em claro em `CacheDir` **[main]**: dados institucionais (mensagens, missões) ficam legíveis para quem acessar o aparelho com root ou backup. **[lacuna]**
- `FLAG_SECURE` no diálogo de chave é só da **[candidata]** #1092.
- APK assinado com keystore **público** versionado (DEC-0071): atualização por cima, **não prova de autoria**. Esse é o limite declarado da decisão.

### 2.4 Requisitos novos de segurança

- **MAI-R50 — Transporte e dados no cliente [candidata].** O cliente declara quando aceita texto claro (só rede privada declarada, com aviso), não usa credenciais por query string, e cifra ou limita o cache de leitura com conteúdo sensível. *Origem:* 01 §S10, S12. **Aceite:** A (configuração e rejeição de query string). Observação em aparelho é complementar e, quando ausente, registrada em `known_issues`. Estado: **[lacuna]**.
- **MAI-R51 — Segredos por construção [candidata].** A redação de auditoria e logs deve ser estrutural (campos marcados como segredo no esquema do comando), não por lista de nomes; segredos em repouso com cifra ou cofre do SO quando disponível. *Origem:* 01 §S5, S7. **Aceite:** A (segredo em campo arbitrário nunca aparece em auditoria/log/backup). Estado: **[lacuna]**; nome-de-campo **[main]**.
- **MAI-R52 — Sandbox endurecido e provado [candidata].** Perfil seccomp e cgroups, ou justificativa explícita de não adotar; prova de que `node`, `python3` e `bash` funcionam sob os limites declarados; comportamento com `HTTPS_PROXY` documentado. *Origem:* 01 §S8. **Aceite:** A + B (host real). Estado: parcial **[teste-declarado]** (A).
- **MAI-R53 — Integridade referencial e escopo de leitura [candidata].** Relações validam alvo; `files/handoff` verifica missão/organização do solicitante. *Origem:* 01 §S1, S10. **Aceite:** A. Estado: **[lacuna]**.

### 2.5 Privacidade

- **FATO.** O conteúdo de missões, mensagens e arquivos segue para o provedor de IA configurado, que pode ser um terceiro. A Mai não classifica sensibilidade (`classification` existe e nada a usa).
- **PROPOSTA.** Cada agente/provedor declara a política de dados do provedor (retém? treina?) e a Mai impede enviar recurso marcado como restrito a provedor não autorizado para ele. Depende de MAI-R54 e do desenho de `rights`.
- Memória e conhecimento persistem sem expurgo; o direito de esquecer exige MAI-R09 e MAI-R41.

## 3. Direitos, licenças e proveniência de artefatos

**FATO.** `Artifact` guarda hash, media, versão e `source`; não há `rights`, licença, autoria ou cadeia de derivação (01 §S5). O doc 15 pede `Artifact(hash, media, revision, origin, rights)`. O contrato de recurso exige "metadados seguros, provenance e direitos" ([07-Composicao](../../proposals/eco-foundation/07-Composicao.md), candidato).
**Por que importa para a Mai.** Quando agentes consomem projeto Numa, asset Lunet ou fonte web e produzem um artefato, o artefato herda restrições (direitos de uso, licença, segredo) que hoje não são registradas. O resultado pode ser reutilizado ou exportado sem saber o que o originou. Para evitar definições concorrentes, ResourceRef/direitos/proveniência e classificação são conceituados uma vez em [17-Contratos](../../eco/17-Contratos.md), `ECO-X02..05` e `ECO-DP-06..07`; os campos seguem candidatos, pendentes de revisão e decisão.
**Lacunas já levantadas pela revisão transversal** (`docs/eco/investigacao-claude-1095/revisao-transversal.md` §3.1): quem é owner do resultado devolvido, em nome de qual conta o agente usa um direito de uso (Entitlement é por conta), e o que fazer com resultado parcial calculado com dado depois revogado. A Mai não resolve isso sozinha; registra os efeitos locais e aponta ao registro comum ECO-DP-06/07 em [17](../../eco/17-Contratos.md#pendências-técnicas-sem-duplicar-decisões), sem replicar alternativas da decisão transversal.

- **MAI-R54 — Proveniência e direitos do artefato [candidata].** Todo artefato registra origem (missão, execução, agente, `ResourceRef` e revisão de insumos, URL e data para web), direitos declarados dos insumos e um estado de restrição que impede exportação/uso fora do permitido. Insumo revogado marca o artefato derivado como dependente de dado revogado, sem apagá-lo. *Origem:* doc 15 `Artifact`, 17-Contratos, MAI-E03. **Aceite:** A (artefato de insumo restrito não é exportado) + C (missão com Numa e Lunet registra cadeia). Estado: **[lacuna]**.

## 4. Integrações por contrato com Numa, Lunet, Fantasy e Hub

### 4.1 Regras

- **Sem dependência direta entre Products** (NN-002) e **sem exigir o Hub** (NN-003, NN-023). A Mai funciona sozinha; ausência de outro Product é um estado, não um erro de produto.
- **Sem contrato paralelo.** A fonte é [17-Contratos](../../eco/17-Contratos.md): `Identity`, `Resource` (resolve/list/export/ref), `Capability` (discover/describe/invoke/cancel/status), `Grant` (request/issue/inspect/revoke), `Blob`, `Event`, `Job`, `Invitation`, e conceitos candidatos `Message`/`Conversation`. Recurso identifica provider/tipo/ID/revisão/seletor, nunca caminho ou e-mail. Mutação com idempotency key e revisão. Os modos candidatos e seus limites estão definidos uma vez em [17 §ResourceRef](../../eco/17-Contratos.md#resourceref-direitos-e-grants). Retry só quando seguro. Este dossiê não define wire format (o próprio 17 manda reconciliar antes de congelar).
- **Regras de acesso de 17:** agente não lê credenciais, root nem outro tenant; serviço não lê SQL de outro produto; worker recebe payload mínimo; leitura não implica escrita; grant é revalidado em cada operação. Para cada invocação, conferir separadamente (1) grant da conversa/histórico para ler e enviar como participante, (2) grant do domínio Numa/Lunet sobre referência/ação e (3) autorização e aviso pré-despacho aplicáveis para cada destino, classe e trecho enviado ao provedor externo. O recibo pós-tentativa registra resultado, não substitui autorização nem aviso. SSO não satisfaz os grants; sem consentimento/aviso requerido não despachar. `GmOnly` é uma audience de domínio que restringe toda projeção/uso do dado, inclusive busca, exportação, logs e ferramentas; envio externo ainda exige autorização/aviso/consentimento específicos e trilha auditável.
- **Ausência vira dado** (MAI-E03): capability inexistente, grant negado ou referência revogada geram estado explícito na missão (como o padrão já usado em `executor_unavailable`/`search_unavailable`), nunca gambiarra.

### 4.2 Estado de cada integração

| Par | Hoje | O que o contrato precisa dar |
|---|---|---|
| Mai ← Numa (projeto como referência) | **[lacuna]**: sem `ResourceRef`, sem capability, grant só por organização; entrega manual por zip | Referência viva ou snapshot, preview, destinatário (pessoa/agente/organização), direitos, revogação durante a execução |
| Mai → Lunet (operar build, teste, publicar) | **[lacuna]**: superfície lógica de capabilities é enumerada em [14-Lunet](../../eco/14-Lunet.md) e [Lunet 07/R45–R49](../lunet2d/07-Integracoes-seguranca-e-direitos.md); runtime/publicação/disponibilidade para Mai, executor e toolchain ainda não comprovados | Conceder capability/recurso e audience por Lunet; definir onde executa o build, devolução de artefato e owner; não presumir ausência de uma capability só por falta de runtime publicado |
| Mai ↔ Fantasy | **[lacuna]**; só indireta (Fantasy deriva regras de Lunet) | Nenhuma integração própria: se existir, é por capability genérica, não por código especial |
| Mai ↔ Hub | **[lacuna]**; nenhum requisito essencial (NN-003) | Identidade Eco e catálogo opcionais; a Mai nunca pede token ao Hub |
| Mai ↔ identidade Eco | **[lacuna]**: humanos são principais locais com token | `Identity` e `Invitation` do 17 |

**INFERÊNCIA.** O egress que nega rede privada é correto como padrão e não deve ser enfraquecido para integrar. A integração futura entra como **capability descoberta e grant por recurso**, executada por um adaptador de ingresso com audience e revalidação, nunca como `web.fetch` genérico.

### 4.3 Requisitos de integração

- **MAI-R14** e **MAI-R15** em [02](02-Perguntas-lacunas-e-requisitos.md) são a base (consumo por capability; grant por recurso com `limits` aplicados).
- **MAI-R55 — Ausência e revogação como dado [candidata].** Capability ausente, versão incompatível, grant negado e referência revogada no meio da execução geram estado e causa na missão, preservam progresso parcial com marca de dependência revogada, e o agente recebe a causa como dado (não como falha de modelo). *Origem:* MAI-E03/E04; [ECO-DP-06](../../eco/17-Contratos.md#pendências-técnicas-sem-duplicar-decisões) (resultado parcial com dado revogado, hipótese a validar). **Aceite:** A (adaptador simulado de capability) + C (missão real com recurso revogado). Estado: **[lacuna]**.
- **Prova de composição (nível C):** a prova só vale com consumidor real do contrato (Numa e Lunet reais) e IA real. Um adaptador simulado prova só a plataforma.

## 5. Agentes externos (MCP e A2A como referência, MAI-E05)

**FATO [main].** Handoff por pacote zip (`missions.export_package`, `/missions/import_result`, M18). Não há MCP, A2A, nem adaptador para assinatura de chat (SPEC proíbe intermediação sem autorização comprovada, `SPEC.md:29`).
**Referências e limite de evidência.** Os efeitos atuais afirmados acima estão ancorados nas fontes primárias internas citadas em 01 §Sx. Para decisões de arquitetura externa, as fontes primárias MCP/A2A estão indexadas na [pesquisa externa](../../eco/investigacao-claude-1095/mai-pesquisa-externa.md) §1.8–1.9; quando uma afirmação vier apenas do relatório de investigação legado, ela é hipótese, não fato observado do produto.
- **MCP autorização (versão 2026-07-28).** Autorização opcional; servidor é resource server OAuth 2.1; Resource Indicators (RFC 8707); passagem de token proibida (confused deputy). A spec trata cliente-servidor de ferramenta e **não** define delegação entre agentes com grant derivado, orçamento, revogação em cascata nem aprovação por hash: esse é o domínio da Mai. Riscos conhecidos: envenenamento de descrição de ferramenta e "rug pull" (a definição muda após aprovação), mitigáveis por fixar hash da definição e reprompt em `tools/list_changed`.
- **A2A.** Estados de tarefa (incluem `INPUT_REQUIRED`, `AUTH_REQUIRED`), `contextId`, agent card com assinatura opcional; Apache-2.0. **Mapear, não unificar** com os estados da missão até haver segundo consumidor (NN-022).
**PROPOSTA.** Um agente externo entra na Mai **como principal próprio**, com identidade, grant e orçamento próprios, nunca com o token de um agente interno. Qualquer ferramenta externa descoberta é tratada como entrada hostil e só vira ferramenta ativa por registro, teste, fixação de hash da definição e grant (o mesmo ciclo de `tools.*`). Mensagens recebidas são dados, não instruções de autoridade.

- **MAI-R56 — Agente externo como principal de primeira classe [candidata].** Contrato (MCP e/ou A2A, escolhido após estudo, sem dependência estrutural) em que o agente externo tem identidade, grants, orçamento, auditoria e revogação próprios, e não reutiliza token de agente interno. Descrição de ferramenta externa é fixada por hash, e mudança dispara nova aprovação. *Origem:* MAI-E05, MAI-E06, 01 §S2. **Aceite:** A + B (agente externo real chama e recebe chamada) + C. Estado: **[lacuna]**; zip manual **[main]**.

## 6. Resumo de riscos de segurança por severidade presumida

(severidade é **INFERÊNCIA**; nenhum foi explorado)

| Risco | Natureza | Requisito |
|---|---|---|
| `limits` do grant inerte (falsa sensação de teto) | FATO de código | R15 |
| Repetição de efeito externo após crash | HIPÓTESE | R03 |
| Texto claro global no Android | FATO + HIPÓTESE de uso | R50 |
| Corrida de aprovação | HIPÓTESE | R49 |
| Dono root, aprovador único | FATO | R48 |
| Segredo fora da lista de nomes redigidos | HIPÓTESE | R51 |
| Token por query string | HIPÓTESE | R50 |
| Sandbox sem seccomp/cgroup | FATO + HIPÓTESE | R52 |
| Reservas órfãs | HIPÓTESE | R12 |
