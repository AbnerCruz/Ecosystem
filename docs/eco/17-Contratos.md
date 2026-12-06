# 17 — Contratos lógicos e estados de plataforma

Complementa [06](../proposals/eco-foundation/06-Plataforma-dados-sync.md) e [07](../proposals/eco-foundation/07-Composicao.md). Interfaces lógicas exemplares, não API publicada. Reconciliar host-api/capabilities/permissões atuais e ADRs antes de congelar wire format.

| Responsabilidade | Operações lógicas | Autoridade |
|---|---|---|
| Identity | authenticate/refresh/revoke/profile/device | identidade Eco |
| Catalog | list/resolve product/version/platform/artifact | catálogo assinado |
| Resource | resolve/list/export/ref | domínio dono |
| Capability | discover/describe/invoke/cancel/status | provider, registry derivado |
| Grant | request/issue/inspect/revoke | autoridade do recurso |
| Sync | push/pull delta/snapshot/conflicts | domínio e réplicas |
| Blob | reserve/upload/verify/commit/download | storage autorizado + domínio |
| Event | subscribe/resume/ack | domínio emissor |
| Job | enqueue/lease/checkpoint/complete/cancel | executor autorizado |
| Invitation | create/inspect/accept/revoke | domínio que concede acesso |

`Catalog` nesta tabela refere-se ao catálogo de pacotes/versões de Products, cuja assinatura/proveniência deve ser verificável. Listagens de jogos/assets, compras e `Entitlement` são domínio separado: Lunet mantém criação e estado de listing; autoridade para conceder uso precisa seguir a decisão de catálogo/entitlement em `ECO-DP-07` (Hub DP-03/Lunet DP-LUN-10). Nenhum desses nomes escolhe um backend de loja.

Chamada: identidade, audience, autorização, versão e correlation ID; mutação com idempotency key e revisão pertinente. Erros: unauthenticated, forbidden, not found sem vazamento, conflict, invalid input, unavailable, unsupported version, quota, cancelled. Paginação, limites, timeout/cancelamento. Retry somente quando seguro. Recurso identifica provider/tipo/ID/revisão/seletor, nunca caminho ou e-mail como identidade.

### Sequências
SSO: app → navegador/IdP PKCE/state/nonce quando OIDC → redirect específico → token por cliente/audience → API valida e autoriza; Hub não repassa tokens. Sync: journal local → operação/base revision → validação → commit → ACK → delta/reconciliação; perda de ACK provoca retry idempotente, conflito preserva versões. Blob: reserva/quotas → transferência retomável → checksum/scan → commit metadados → referência; incompleto não entra no catálogo. Grant: autoridade define destinatário, recurso, ações, expiração e orçamento → preview/registro → revalidar em cada operação → resultado e proveniência → revogação. Job: fila/lease/fencing → worker isolado → checkpoint/result → confirmação única; indisponibilidade explícita. Convite: token limitado → login → validar identidade, papel, estado → membership transacional; expiração/revogação.

Estados recurso live/tombstoned/archived; referência resolvível/ausente/sem permissão/incompatível/revisão expirada; operação pending/sent/accepted/conflict/rejected; job queued/leased/running/checkpointed/completed/failed/cancelled. UI é projeção. Retenção/exclusão precisa de regra explícita.

Acesso: dono delega dentro da autoridade; colaborador só ações concedidas; agente não lê credenciais/root/outro tenant; serviço não consulta SQL de outro produto; worker recebe payload mínimo; administrador opera infraestrutura conforme função auditada, não lê conteúdo indiscriminadamente. Compatibilidade por versão; consumidor falha explicitamente sem contrato compatível. Novo produto declara identidade, requirements, capabilities, permissões, ownership, migração, distribuição e provas standalone/interoperáveis. Teste de fluxo emergente escolhido após contratos congelados, sem integração específica nova.

## Direção aprovada: Mensagens Eco e inteligência compartilhada

A direção em [#1095, decisão do proprietário](https://github.com/AbnerCruz/Ecosystem/issues/1095#issuecomment-7445443416) define uma superfície de Mensagens familiar em Numa e Lunet, com pessoas, agentes e grupos e acesso transparente à inteligência compartilhada. O usuário não precisa instalar, abrir ou configurar a Mai para pedir assistência. Mai permanece produto especializado em organizações, autoridade, recursos, orçamento e missões. O Hub pode facilitar acesso/launcher, mas não é proxy, identidade nem requisito para produto funcionar. Este bloco traduz invariantes em contratos lógicos candidatos; não escolhe serviço, armazenamento, runtime, owner de implantação ou topologia.

### Autoridade e identidade

| Conceito | Fonte lógica única proposta | Limite de autoridade |
|---|---|---|
| Conta humana Eco e sessão | Identity Eco (implementação/owner de serviço ainda não decidido) | Autenticação compartilhada não concede acesso a dados, ferramentas, orçamento ou missões. Tokens são por cliente/audience e rejeitados fora dela. |
| Principal de agente | Identificador estável emitido ou reconhecido pelo domínio que administra aquele agente; relação com conta/patrocinador Eco ainda é decisão pendente | Não é nome de modelo, sessão de conversa nem token do humano. Concessão, expiração, revogação e limites de delegação são verificáveis pelo domínio recurso a recurso. |
| Agente organizacional Mai | Registro da Mai, inclusive instrução, versão, estado e grants sob sua autoridade | A Mai organiza e executa suas missões; não é diretório, backend obrigatório ou dono de agentes de todos os produtos. |
| Agente local/de domínio | Product que oferece a capacidade (por exemplo, IA de regras/GM do Fantasy) | Mantém inteligência e comportamento essenciais do domínio, inclusive modo local quando suportado. Mensageria geral não substitui esse agente. |
| Conversa, membros e histórico | Autoridade única ainda a decidir: domínio da conversa ou serviço lógico Eco dedicado | Produto que apresenta uma conversa não ganha autoridade por renderizá-la. Exigir visibilidade por membro, histórico sem cópias divergentes, eventos de entrega/sync e revogação. Ver `ECO-DP-02`. |
| Missão e execução | Mai para missão organizacional Mai; Product dono para tarefa/executação interna do próprio domínio | Mensagens podem referenciar estado e evidência por ID/revisão; não duplicam estado nem transformam toda conversa em missão. Worker/host, continuidade e cobrança permanecem por decidir. |

**SSO ≠ autorização.** Cliente autentica com Identity, recebe credencial limitada à própria audience, e consulta o Product dono do recurso em toda operação. A autorização considera principal, recurso, ação, política, grants derivados, expiração, quotas/limits, classificação e revogação. Capability descoberta ou conversa aberta não implica grant. Sem credencial ou grant apropriado, retornar `forbidden`/`unavailable` sem vazar conteúdo e sem tentar outra conta silenciosamente.

### Conversa, contexto e execução

Conversa lógica tem identificador estável, membros humanos/agentes explicitamente distinguíveis, visibilidade, ordem, estado de sincronização, revisões/eventos e políticas de retenção. Cada mensagem atribui autor, cliente de origem, audiência e vínculo opcional a missão/execução/resource reference. Uma projeção em outro Product aponta à fonte única e à revisão; exportar/copiar é operação explícita e auditada, nunca uma segunda conversa canônica.

Contexto de trabalho é uma coleção selecionada de `ResourceRef`s e instruções com grants conferidos pelo dono. Para cada invocação são três autorizações separadas: **(1)** grant para ver/continuar a conversa, ler histórico e enviar/respondê-la como membro; **(2)** grant do domínio para ler/escrever a referência/ação específica; **(3)** autorização de divulgar cada trecho selecionado ao provedor/modelo externo como audience própria. Um dos grants não implica os outros. Abrir o mesmo chat em outro Product não amplia nenhum deles. Conteúdo `GmOnly`, privado do Numa ou de classe restrita não sai para o modelo remoto sem permissão explícita da política do dono e consentimento aplicável; por padrão, não enviar. O consentimento precisa nomear provedor/destino e escopo de conteúdo, e não equivale a grant para operar no domínio. Sem regra ou prova de autorização, não fazer dispatch, não mudar para outro modelo nem inferir um default permissivo.

Cada decisão de divulgação deixa um recibo auditável sem armazenar o conteúdo do prompt: IDs/revisões dos recursos, classe/audiência, provedor/modelo/destino, base da autorização, horário, resultado e intervenções. Se não for possível emitir o recibo ou a notificação exigida pela política de origem, a divulgação é negada. O usuário/participantes recebem informação visível sobre quais classes de dados foram enviadas, sem expor conteúdo sigiloso no recibo. Chamadas de modelo ou capability carregam identidade/audience, correlation ID, versão, consentimento aplicável, limites, chave de idempotência quando mutáveis e origem do resultado. Missão, execução e thread são entidades relacionadas, não aliases.

Mensagens distinguem estados `draft`, `queued`, `sent`, `delivered`, `read` quando suportado, `failed`, `conflict` e `revoked/hidden` conforme política; estado não observado não é mostrado como entregue. Operações idempotentes podem repetir; outras não são repetidas após resultado incerto. Cliente fechado não cancela execução durável prometida. Falha de transporte deixa conversa e tarefa com estado/cause explícitos; evento de uma conversa não substitui checkpoint de uma missão.

### `ResourceRef`, direitos e grants

Modelo lógico candidato, sujeito a estudo/ADR antes de congelar schema público:

- `ResourceRef`: domínio/provider dono, tipo, ID opaco, revisão, modo de referência (viva, snapshot imutável ou derivada com proveniência), audiência/classe de sensibilidade, direitos declarados, origem e hash quando o payload é versionado. Classificação e rights viajam com a referência ou seu resultado verificável; consumidores não podem rebaixá-los por projeção.
- `Grant`: principal/subject, recurso ou escopo, ações, audiência, expiração, limites, emissor e grant-pai/delegação. Só autoridade do recurso concede/revoga; Mai pode solicitar, orquestrar e restringir herança dentro do que recebeu. Revalidação ocorre antes de cada efeito externo e no momento de publicação/exportação.
- Grant de `Message`/histórico, grant de recurso no Product e permissão de envio ao provedor são escopos distintos; permissões são verificadas independentemente a cada invocação. `GmOnly`, privado e classes sensíveis não são achatados em "usuário autenticado".
- Proveniência registra sequência de fontes e transformações (resource ID/revision, missão, execução, agente, ferramenta, timestamp e hash quando disponível). Derivado herda restrições relevantes. Revogação não apaga registro: marca dependência e impede uso futuro conforme a política do dono.
- Direitos/licença não são entitlement. Licença/rights descrevem uso permitido dos dados/artefatos; entitlement é autorização de acesso/uso de produto digital e permanece decisão do domínio que a emite (Hub/Lunet DP-03 ainda aberta). Serviço Eco só transporta referência e prova de grant, sem inventar direito.

Vocabulário mínimo de classificação, direito, derivação, revogação em curso e limites ainda requer pesquisa e decisão. Estas linhas respondem à necessidade de uma única autoridade de conceito, mas não constituem compromisso de campo, enum, formato wire ou implantação.

### Evidência anexada a revisão (E-14)

E-14 exige uma operação genérica para anexar evidência a uma revisão/versionamento autorizado, descobrível por capability e reutilizável entre domínios. Proposta lógica: `evidence.attach(target ResourceRef, targetRevision, evidence ResourceRef, correlationId, idempotencyKey)`. O domínio dono da revisão decide se o principal pode anexar; a evidência conserva origem, hash, classificação e direitos; resultado é um evento/referência resolvível e não uma cópia sem autoridade. **`evidence.attach` não autoriza publicação, envio a catálogo, release, mudança de entitlement nem tornar a conversa pública**; publicação é ação separada, sob grants/política do domínio. Se revisão expirou, recurso foi revogado, classe não pode ser divulgada ou hash/verificação falha, retornar conflito/forbidden/integrity error e preservar estado. Testar concessão de conversa/histórico, concessão de domínio e divulgação ao provedor separadamente, incluindo cenário em que não há aviso/recibo de `GmOnly`: nesse caso o teste deve demonstrar ausência de dispatch e de conteúdo nos logs.

### Matriz candidato de integração e falhas

IDs `ECO-X01..X08` são âncoras documentais para este mapa, não capabilities publicadas. Cada operação usa o contrato lógico acima; nenhum consumidor lê a base de dados de outro Product.

| ID / fluxo | Operação lógica e fonte do resultado | Concedente / autorização | Falha e tratamento | Requisitos relacionados |
|---|---|---|---|---|
| ECO-X01 — Identity ↔ Products | Login/sessão e resolução de conta; Identity Eco é autoridade da conta | Product destino valida token para sua audience e aplica sua política de acesso | `unauthenticated`, audience inválida, identity indisponível; não converter indisponibilidade em usuário novo ou acesso anônimo silencioso | NN-001, NN-003, NN-023; `Identity` |
| ECO-X02 — Numa → Mai | Ler/referenciar projeto, estudo ou dado semântico por `ResourceRef`; criar/editar resultado no vault fica sob Numa | Numa concede ação/recurso/revisão; Mai recebe grant limitado e não assume autoridade do vault | referência ausente/revogada/incompatível, grant negado, versão indisponível; estado explícito e progresso parcial com proveniência | [NUM-E03/E05](13-Numa.md), NUM-R14/R17; MAI-E03, MAI-R14/15/54/55; `Resource`, `Grant`, `Capability` |
| ECO-X03 — Mai → Numa | Solicitar capability de autoria Numa (documento, objeto, cálculo ou gráfico suportado) e obter referência de resultado real | Numa autoriza capacidade e destino do resultado; usuário aprova contexto quando política não o cobre | capability ausente ou formato não suportado → bloqueio/resultado parcial; não oferecer só texto para copiar como se fosse artefato integrado | [NUM-E04/E05](13-Numa.md), NUM-R16/R17; MAI-E03/R14 |
| ECO-X04 — Mai ↔ Lunet | Criar/abrir/editar projeto, assets/código, build, teste e retornar artifact/resource refs; operação gráfica é canal complementar autorizado | Lunet é dono do projeto, ferramentas, execução e artefatos; grant Lunet por agente/recurso; Mai só encaminha contexto permitido | sem capability/toolchain/sessão/modelo visual → `unavailable` com estado; sem mock screenshot; execução remota e owner de worker seguem DP | [LUN-E06/E08](14-Lunet.md); MAI-E03/R14/R54/R58; `Capability`, `Job`, `Blob`, `Resource` |
| ECO-X05 — Lunet → jogador/Fantasy | Resolver catálogo, entitlement e baixar conteúdo autorizado; ownership transacional de loja ainda aberto | Autoridade do jogo/asset conforme decisão pendente de entitlement; não atribuir ao Hub por launcher | ausência/expiração de entitlement, versão/licença incompatível, offline → não autorizar uso novo e mostrar estado/alternativa local legítima | [FAN-E05/E07](16-Fantasy.md), Hub DP-03, Lunet DP-LUN-10; `Catalog`, `Resource`, `Grant` |
| ECO-X06 — Mensagens em Numa/Lunet | Iniciar/continuar conversa com agente compartilhado, manter histórico, membros, contexto e estado de tarefa por IDs/referências | Conversa em fonte única (owner por decidir); ação sobre dados segue o domínio Numa/Lunet e grants próprios; envio a provedor requer autorização separada por classe/audience | sync/entrega/falha explícitos; histórico compartilhado não expõe contexto de outro membro/tenant; sem grant do domínio ou autorização de divulgação não enviar conteúdo nem fazer fallback silencioso | [direção aprovada #1095](https://github.com/AbnerCruz/Ecosystem/issues/1095#issuecomment-7445443416); NN-001/003/006/007; ECO-DP-02/06/08; `Message`, `Event`, `Resource`, `Grant` |
| ECO-X07 — Produto → execução compartilhada | Solicitar inferência/job remoto usando capability permitida e receber estado, custo e resultado | Agente/serviço recebe somente grant, audience e payload mínimo; worker executor declarado por contrato ainda pendente | worker/provider indisponível ou resultado incerto → preserve checkpoint e custo, não repita efeito sem idempotência; Product permanece standalone | NN-003/008/023; `Job`, `Capability`, `Event`; Mai MAI-E02/E04 |
| ECO-X08 — Continuidade local | Usar operações essenciais do domínio sem Hub, Mai, rede ou agente compartilhado; inteligência local quando implementada | Cada Product aplica seus próprios recursos/grants locais; não há autorização implícita pelo modo offline | informar que parte compartilhada não está disponível; permitir trabalho essencial local e sincronizar depois sem descartar conflito | NN-003/023; Numa/Lunet/Fantasy dossiês; sync/conflicts |
| ECO-X09 — E-14, anexar evidência a revisão | Anexar genericamente evidência versionada a uma revisão autorizada e retornar `ResourceRef`/evento; sem publicar ou conceder entitlement | Dono da revisão autoriza `evidence.attach` para principal/revisão específicos; publicar continua permissão independente | revisão expirada, grant ausente, classe/provider sem divulgação permitida ou hash inválido → negar e registrar sem efeito parcial; `GmOnly` sem recibo/consentimento não é enviado ao modelo | [E-14](../proposals/eco-foundation/10-Validacao.md); NN-006; MAI-R54/58; contrato `Capability` + `Resource` |

### Pendências técnicas sem duplicar decisões

As perguntas abaixo são um **registro único candidato**, não decisões tomadas. Dossiês de produto devem apontar para estes IDs e apresentar impactos locais, sem recriar cópia de decisão nem usar `D1..D10` genéricos (REV-021/022).

| ID | Pergunta que permanece aberta | Impacto se resolvida |
|---|---|---|
| ECO-DP-01 | Quem responde pelo serviço lógico Identity, SDK/adapters e ciclo de vida de serviços Eco; que consumidores justificam abstração (NN-022)? | Todos os clientes; sem owner não congelar SDK, backend ou implantação. |
| ECO-DP-02 | Conversa é domínio próprio por Product ou serviço lógico comum? Onde fica o registro canônico e como é retomado em mais de uma superfície sem duplicar histórico? | Numa, Lunet, Mai e grupos; requer análise de privacidade, sync, custo e operação. |
| ECO-DP-03 | Agente é principal Eco global, principal de domínio ou principal composto vinculado a patrocinador? Quem emite ID e como revoga descendentes? | Grant cross-product, atribuição, auditoria, convite e execução. |
| ECO-DP-04 | Quais modos de provider existem — local em cliente/dispositivo ativo ou remoto em worker/host isolado — e como transportar capability local/desktop/IDE sem expor rede privada, repassar token ou enfraquecer sandbox; que payload/snapshot é retido; qual operação sobrevive ao cliente fechado? | Declarar para cada provider audience, disponibilidade, local de execução, caminho de retorno, retenção/cópias, consentimento, host e custo; comparar com prova autorizada antes de escolher. |
| ECO-DP-05 | Worker de execução compartilhada: quem o hospeda, fornece toolchain, cobre custo e observa estado durável; como se mantém execução local opcional? | Mai/Lunet/Fantasy e continuação remota; não afirmar capacidade de Qnax antes de prova. |
| ECO-DP-06 | Vocabulário/schema de classificação, audiência, rights, proveniência e modo de referência; comportamento de resultados derivados de fonte revogada. | ResourceRef, grants e exportação; congelar só após evidência e revisão de cada domínio. |
| ECO-DP-07 | Autoridade de catálogo/entitlement, inclusive jogos/assets e loja, e relação com loja pública ou privada. | Hub/Lunet/Fantasy; Hub DP-03 e Lunet DP-LUN-10 são referências à mesma pergunta, sem default escolhido aqui. |
| ECO-DP-08 | Política declarativa de fallback local/remoto e continuidade quando um provedor/worker falha, incluindo transparência de modelo, custo, modo e contexto. | Cada Product mantém seu loop de domínio e não faz fallback pago ou mudança de audience silenciosa. |

**Regra anti-duplicação.** Cada pergunta acima tem este ID como referência transversal candidata. Não registrar as alternativas como DEC/ADR nem remover/alterar contratos existentes nesta missão. Uma solução técnica deve vir após auditoria de código, pesquisa primária/comunidade, prova de hipótese, revisão independente e ADR correspondente.
