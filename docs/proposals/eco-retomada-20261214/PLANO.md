# Eco — Retomada por estágios de maturidade
**Data:** 14/12/2026. **Natureza:** proposta executiva subordinada ao mandato #1107, para execução quando o proprietário emitir a ordem de retomada. Não é novo roadmap concorrente, não concede permissões, não altera estágio de release, não aceita ADR nem substitui o integrador. Estado vivo permanece em #1113, PRs, handoffs e releases.
**Atualização de execução · 18/12.** [Ordem para S1 integral](https://github.com/AbnerCruz/Ecosystem/issues/1113#issuecomment-7838046477). A Mai coordena pelo [roteiro de execução](PROMPT.md). As prioridades originais de U0/U1 abaixo descrevem a retomada de 14/12. São provas de uso e não encerram S1. Os estados e responsáveis históricos das §§3–4 devem ser reconferidos no #1113 e nos PRs.
**Fontes:** [#1107](https://github.com/AbnerCruz/Ecosystem/issues/1107), [#1113](https://github.com/AbnerCruz/Ecosystem/issues/1113), [#1109](https://github.com/AbnerCruz/Ecosystem/pull/1109), [fundação Eco](../../eco/README.md), [Numa 1.0](../../product-plans/numa-dinamico/dossie/10-Mandato-Numa-1.0.md), [plano candidato #1103](https://github.com/AbnerCruz/Ecosystem/blob/4ae2ce6d68fb78addd264dbbc071232c0c741f94/docs/proposals/eco-technical-foundation/17-Plano-executavel.md), [artigo de pesquisa Mai](../../../apps/institution/docs/research/organizacao-dinamica-de-agentes.md), [protocolo](../../governance/protocolo-estudo-desenvolvimento.md), [ADD-0035](../../governance/addenda/ADD-0035-automacao-plena-sem-validacao-no-aparelho.md). Decisões soberanas persistidas e MANIFEST prevalecem.

## 1. O que significa entregar hoje

O Eco não é um APK único; é uma plataforma compartilhada e produtos independentes. Uma primeira versão privada utilizável é uma entrega intermediária operacional, não a estabilidade final do Numa 1.0 nem conclusão de #1107. Não confundir com MVP substitutivo do escopo. A próxima janela de recursos deve maximizar resultados que o proprietário pode instalar e usar, não número de agentes, mensagens, commits ou testes.

**Alvo U1:** Hub instalável e funcional para acesso/biblioteca; Numa instalável, com autoria dinâmica real e persistência local; conta Eco funcional e reconhecida nas superfícies; serviços remotos seguros, operacionais no ambiente autorizado (Qnax inicial); sync real dos documentos/dados suportados na versão; inteligência acessível pelo Numa, execução real autorizada, tarefas persistentes e resultados nativos editáveis. O usuário não configura tokens, IDs de organização, URLs de serviço ou caminhos artificiais no percurso ordinário. O Numa continua útil sem Hub, conta, rede ou IA, no domínio local. Operações remotas indisponíveis mostram estado real.

Não exige hoje todos os tipos de componentes, audiovisual, plugins, publicações, federação externa ou alta escala; esses requisitos permanecem no escopo e na fila de seus estágios, salvo decisão explícita. Não anunciar uma capacidade que não foi implementada ou que não funciona na plataforma entregue. Não transformar Apple assinada ou seis plataformas completas em bloqueio para a primeira entrega privada Android; DEC-0075 já adia iOS e macOS assinado até autorização Apple, sem eliminar o destino. Aplicar consequência registrada a Web. Sem portão humano G32: emulação e execução automatizada são identificadas, aparelho físico só quando realmente testado, ausência em known_issues.

**Entrega parcial honesta U0:** se algum requisito U1 não for alcançado, publicar os incrementos autorizados que de fato são utilizáveis por si (por exemplo Numa local dinâmico atualizado), indicar exatamente o que funciona, link direto, versões, limitações e bloqueadores. Não chamar U0 de Eco integrado, não encerrar missão, não esconder lacuna da Mai/sync/conta. Evitar segurar um aplicativo utilizável por serviço independente ainda não pronto.

### 1.1 Critérios de aceite U1 (prova combinada)

| ID | Jornada / requisito verificável | Evidência mínima |
|---|---|---|
| U1-A | Instalar Hub pelo canal autorizado; biblioteca identifica versão real, download, integridade e instalação/abertura do Numa | APKs/releases, hashes, registro de install/open em ambiente disponível, estados de erro honestos |
| U1-B | Conta Eco, sessão própria por app, login/logout/renovação, revogação e isolamento A/B | IdP real autorizado, cliente real, testes negativos de audiência e acesso, sem token repassado |
| U1-C | Criar projeto/nota, variável com referência e tabela; alterar valor/linha e observar documento; formulário existente quando integrado; fechar e reabrir; exportar e recuperar | APK/cliente do SHA combinado; evidência automatizada e visual, operação e dados persistidos |
| U1-D | Trabalho offline, servidor volta, sync dos documentos e dados suportados chega a outro cliente, sem duplicata ou perda; conflito visível | dois clientes reais, serviço real e estado remoto verificável; integração de DEC-0076 aplicável; falhas testadas |
| U1-E | Solicitar trabalho à IA no Numa sem abrir/configurar Mai separada, aprovar quando necessário, receber artefato editável; recusar não grava; fechar/reabrir preserva acompanhamento | provedor real autorizado e custo registrado, serviço/worker efetivos, recibo e autoria, teste de resposta perdida |
| U1-F | Servidor com TLS, credenciais fora de logs/código, limites e autorização efetivos, backup/restore e recuperação verificáveis; local não depende dele | runbook, ambiente, logs saneados, health, provas negativas, backup restaurado e limites explicitados |
| U1-G | Atualizar APK preservando dados e assinatura compatível; release e serviços operacionais coerentes | tag, SHA, assets, checksum, install/upgrade/reopen, migração e rollback documentados |

Critérios são condições do marco U1, não novos portões de cada PR. Faltou uma prova obrigatória? U1 não confirmado; entregar U0 quando elegível, indicar faltantes. Usar critérios formais de #1107 para conclusão final. IA real exige provedor, credencial, teto e autorização; renovar assinatura de chat não concede API ou custo. Não iniciar deploy público sem autorização de ambiente, domínio/TLS, operação e credenciais aplicáveis. Não expor resolvedor estático de teste.

## 2. Estágios cumulativos (modelo de maturidade, não canais de release)

| Estágio | Finalidade e saída | Adiar deliberadamente |
|---|---|---|
| S0 Concepção | direção, produtos, fronteiras, requisitos e método rastreáveis; dossiês e decisões | implementação sem entendimento |
| S1 Fundação | autoridades e contratos coerentes, código integrado, dados locais/remotos, identidade/grants, execução/mensagens, build/test/release, migração e backup, ambiente de ensaio reproduzível; provar um consumidor independente | complexidade de alta escala, funções avançadas não dependentes |
| S2 Operacionalização | walking skeleton real de Hub/conta/Numa/sync/IA; serviços operacionais seguros e uma jornada vertical com dados reais de teste; U1-A/B/D/E/F/G no recorte inicial | federação externa generalizada, roteamento sofisticado, otimizações especulativas |
| S3 Utilização | U1 completo, fluxo cotidiano de autoria dinâmica, continuidade, UX sem controles falsos, atualização; distribuir incrementos e recolher feedback | capacidades de estágio posterior, sem retirá-las do escopo |
| S4 Consolidação | todos os requisitos #1107 e Numa 1.0; Hub/Mai no escopo necessário, Provas A–E, plataformas conforme decisões e distribuição estável se autorizada | expansão de produtos congelados e comércio não autorizado |
| S5 Expansão | após autorização, outros produtos consomem contratos existentes; generalidade e interoperabilidade comprovadas, Mai completa segundo mandato próprio | acoplamento específico por conveniência, abstração sem consumidor |
| S6 Maturidade | operação comercial, confiabilidade, suporte, escala e eficiência medidos, todos mandatos de produtos em vigor cumpridos | escala hipotética sem evidência |

S0–S6 não são uma segunda máquina de estados ou porcentagem de desenvolvimento. O estágio do Eco é o maior marco cumulativo comprovado; subsistemas podem estar mais adiantados. Não esperar todos os fundamentos perfeitos antes de produzir uma vertical; S1/S2 avançam em fatias entrelaçadas para verificar contratos cedo. Testar continuidade de versões. Segurança, integridade, isolamento, compatibilidade e recuperação necessárias ao uso presente nunca são adiadas para S6. Estágio de lançamento beta/dev/estável é decisão separada do proprietário.

### 2.1 Princípios técnicos de crescimento

**Simplicidade em S2.** Resolver a jornada na tela em que a pessoa já está. Reutilizar a Conta Abi, as operações do produto e a recuperação aprovada quando comprovada. Evitar pedir ao titular outro aparelho, QR, chaves ou repetições de ensaios. Se faltar uma condição operacional, manter fechada a etapa dependente e avançar o trabalho independente. Preservar autorização, revogação, confidencialidade e recuperação verificável.

Começar com topologia pequena, não com produto descartável. O plano #1103 compara C#/.NET/ASP.NET Core, OIDC/PKCE, PostgreSQL remoto e persistência local; candidato, não decisão de implantação. Uma VPS pode executar autoridades lógicas separadas, com boundaries, contratos versionados, credenciais distintas, backup fora do host e medição. Não criar Kubernetes, malha de microsserviços, multi-região, abstração genérica ou filas adicionais sem necessidade demonstrada. Não tornar Hub/Mai dependências essenciais do Numa; manter autonomia local. Integrar por contratos/capabilities e não por acesso direto a tabela de outro domínio. Nenhuma nova tecnologia estrutural sem estudo proporcional e ADR aplicável. DEC-0074 requer decidir IdP, banco e hospedagem juntos; usar evidências existentes, confrontar disponibilidade/custo/segurança/Qnax, produzir uma escolha concreta pelo fluxo devido, não fingir que alternativa A já escolheu fornecedor ou autorizou deploy.

## 3. Reconciliação factual (snapshot, não fila canônica)

Base consultada: main eb052bcb874bc156d4622d68d5b6c625c332eada, merge #1124. Ao retomar, verificar refs vivas e estados, sem presumir que snapshot permaneceu igual. PR #1109 corte 14/12/2026 09:52 UTC. Candidatas citadas não são automaticamente elegíveis. Código e testes abaixo reportados por seus autores; nenhum executado nesta preparação documental.

| Item | Situação observada / evidência | Ação concreta |
|---|---|---|
| [#1110](https://github.com/AbnerCruz/Ecosystem/pull/1110) | aberto, fix de head pela API e fetch por SHA; revisão extreme | verificar head/main/checks, fechar handoff e apresentar revisão exata apenas se elegível |
| [#1118](https://github.com/AbnerCruz/Ecosystem/pull/1118) | aberto, fix de fixtures de releases herdadas, QA focal reportado; pendente evidência integral/handoff | não misturar com #1110 automaticamente; confrontar hunks e sequência, verificar checks combinados; review extreme |
| [#1114](https://github.com/AbnerCruz/Ecosystem/pull/1114) | aberto; Hub biblioteca e testes próprios, consistência falhou em simulações não-Hub | reavaliar depois da correção oficial do integrador, manter responsável até integrar e publicar |
| [#1108](https://github.com/AbnerCruz/Ecosystem/pull/1108) | aberto/rascunho reportado; grande diff de sync, Numa e outras mudanças | inventariar delta semântico, separar limpeza bin/obj, contratos estruturais, docs e fatias independentes; preservar ancestralidade, testes e dados |
| [#1112](https://github.com/AbnerCruz/Ecosystem/pull/1112) | aberto; recusa/cancelamento com resposta perdida, baseado em #1108 | revalidar sobre fatia correspondente, empilhar explicitamente ou separar quando possível |
| [66372dda](https://github.com/AbnerCruz/Ecosystem/commit/66372dda50e7d641f6823df75747b5c49531e4c7) | candidata combinada Numa/Mai P20–P23; 2220/846 testes reportados, headless | extrair recortes semanticamente completos e trazer para main pelo integrador; não promover pacote cego |
| [4f33c1e13](https://github.com/AbnerCruz/Ecosystem/commit/4f33c1e13) | relato de separação de 55 handoffs working; NN-011 estrutural ainda citado | confirmar ref e pré-voo; preservar histórico, consolidar handoffs reais, selecionar ADR pertinente, não reclassificar trabalho falsamente |
| [361a0ce8f](https://github.com/AbnerCruz/Ecosystem/commit/361a0ce8f) | retomada Mai, dois testes focais com servidor real de teste e simulação | reaproveitar no recorte P31/P33, testar efeitos reais autorizados |
| [#1117](https://github.com/AbnerCruz/Ecosystem/pull/1117) | fechado; beta 72 publicada segundo laboratório | verificar release e assets, preservar correção Android |
| [#1123](https://github.com/AbnerCruz/Ecosystem/pull/1123), [#1124](https://github.com/AbnerCruz/Ecosystem/pull/1124) | integrados, recibo idempotente e composição Android | não reimplementar; usar main viva e ampliar só o que falta |
| Duet P10/P12 e demais candidatas #1113 | resolvedor OIDC, grants e revogação em laboratório; pacotes Linux/Windows/macOS e Hub candidatos | verificar SHA/branch, arquivos, testes, dependências e caminho de integração; usar contratos vigentes |
| DEC-0074/75/76 | status decided, consequencesApplied=false na leitura | aplicar consequências por fatias; B2 de DEC-0076 (índice C do portal): geração fora do banco e cópia de conflito visível, não cursor opaco |

Links de SHA abreviado são referências de relatos, resolver SHA completo antes de alterar. Não repetir auditorias já válidas. #1109 não recebe merge, é registro experimental de comunicação. Não ressuscitar Lunet/Fantasy/WeBook sem ordem.

## 4. Caminho crítico, reconciliado com #1113

Os IDs Pxx abaixo são os existentes do quadro único. Não criar issues duplicadas, não editar dossiês para falsificar conclusão. Os blocos R são agrupamentos de prioridade temporários e critérios de passagem; vincular subtarefas ao P existente. Em cada P, distinguir parte necessária a U1 e parte de consolidação S4; requisitos remanescentes mantidos com aceite. Só marcar P completo quando seu aceite integral for atingido.

| Bloco | P existentes | Primeiro resultado observável | Dependências / paralelismo |
|---|---|---|---|
| R0 Convergência | P00/P01 | inventário de candidatos/branches, fatia elegível pronta, lista de decisões e próximo passo; resolver fila de integração | prioridade transversal; trabalho de plataforma/produto independente começa em paralelo |
| R1 Identidade | P10/P11/P12 | IdP real laboratório, login em dois clientes, sessão/grants, integração de identidade no sync e rejeição acesso alheio | DEC-0074 e ADR aplicáveis para produção; avançar laboratório autorizado sem esperar deploy |
| R2 Operação | P13/P61 | runbook de implantação, banco/configuração, TLS, limites, health, backup externo restaurado; deploy autorizado | pode preparar em paralelo R1; operacional depende de decisões/credenciais |
| R3 Numa local | P20/P21/P22/P23/P24/P26 | integrar recortes já desenvolvidos, editor/ref/variável/tabela/formulário, persistência/export, corrigir jornada visual essencial, APK disponível | R0 para integrar; produto local independe do servidor; P24/26 integral S4 |
| R4 Continuidade | P25/P50/P52 | sync de nota/dados suportados em dois clientes, offline/retry, conflito/restauração sem falso sucesso, isolamento | R1/R2 para uso remoto; aplicar DEC-0076; aproveitar prova Android emulada→Linux |
| R5 IA/Mensagens | P30/P31/P32/P33/P51 | conversa real e persistente, autenticação/discovery nativos, provedor autorizado, tarefa e recibo, nota editável e cancelamento | R1/R2/R4 conforme recurso; usar #1123/#1124 e #1112, decidir ECO-DP necessário sem criar terceiro runtime |
| R6 Hub | P40/P41/P42 | biblioteca integrada, conta, instalação/upgrade Numa com consentimento e verificação | #1114 e integrador; R1, artefatos R3; não depender de painel técnico |
| R7 Distribuição/aceite | P54/P55/P60/P62/P63; P53/P34 para extensibilidade | APKs e releases autorizados, teste combinado U1, manifest/hashes/known_issues, links diretos; seguir provas restantes #1107 | em paralelo preparar empacotamento; R1–R6 para U1; conclusão S4 inclui todos os P e Provas A–E |

**Ordem de seleção:** risco crítico comprovado ou hipótese plausível de alto impacto (confirmar e conter) → desbloqueio de entrega existente → dependência do caminho crítico U1 → fatia U1 pronta → requisito S4 que não atrapalhe U1 → pesquisa/otimização futura. Não parar trabalho autorizado por decisão de outra frente. Não bloquear entrega local por remoto não pronto. Não duplicar trabalho em recorte já ocupado. Ao terminar integração de um PR, seguir a próxima dependência desbloqueada.

### 4.1 Primeira rodada após o prompt (ações imediatamente executáveis)

1. Cada participante registra disponibilidade real, capacidades, ferramentas, permissões, sessão/cota e o que já executa. Ler normas e plano, consultar main/PRs/branches, não esperar que todos respondam. Se não tem ferramenta de código, atuar somente no que pode verificar/documentar e devolver evidências.
2. Usar #1113 como único quadro. Um participante autorizado coordena a revisão da primeira fila; se sair, outro assume pelo registro. Declarar por tarefa: P, dono efetivo, escopo/arquivos, base, dependências, aceite, próxima ação e destino. Não prescrever agentes ou quantidade. Evitar duas atribuições concorrentes pelo canal; GitHub não oferece lease forte por comentário, reconciliar colisões. Se houver subagentes, declarar escopos e consolidar resultados.
3. Separar trabalho já produzido em PRs pequenos quando possível; primeiro terminar os candidatos elegíveis. Resolver #1110/#1118 sem contornar portões, encaminhar #1114 depois. Priorizar fatias de Numa local já verificadas para disponibilizar U0 cedo. Não aguardar publicação geral para mergear recortes aptos.
4. Plataforma avança R1/R2; resultado mínimo real em laboratório, proposta única concreta DEC-0074 com decisão efetivamente necessária. Preparar deploy autorizado, sem segredos no Git.
5. Produto avança R3/R5/R6 e continuidade conforme dependências. Não gastar rodada em novo estudo geral de gramática, marca ou conselho externo se não bloquear U1. Decidir detalhe reversível com evidência, preservar intenção final e registrar posterior; risco de integridade não é adiado.
6. Convergência/QA valida o estado combinado, realiza testes discriminantes dos fluxos atuais, mantém fila de release e instrui o autor sobre falha objetiva. Nenhum autor abandona PR até integrado, bloqueado com causa ou transferido explicitamente. Se a fila acumula, reduzir trabalho em andamento e concluir os existentes.
7. Publicar primeira versão que satisfaça sua descrição e autorização. Confirmar assets, integridade, versão e instruções simples. Ao chegar U1, entregar links ao proprietário, evidências e limitações; continuar S4 automaticamente dentro das autorizações e recursos.

## 5. Organização agnóstica (aplicação do artigo)

Participante ≠ modelo ≠ sessão ≠ papel ≠ autoridade. Não depender de Mai, Duet, Claude Code, GPT, Grok ou qualquer nome. Qualquer agente humano/IA capaz e autorizado pode executar, coordenar, revisar, assumir ou delegar; funções transitórias atribuídas conforme tarefa e disponibilidade. Sem gerente ou QA permanente obrigatório, sem centralização artificial. Preserve a instrução atual de QA independente único enquanto útil e vigente para esta missão; não transformá-la em requisito geral da Mai, nem criar novo gate para cada PR. Reavaliação por autoridade competente se gargalo ou indisponibilidade. Autores fazem TDD/testes. Crítica independente proporcional a risco e governança. Uma única autoridade por tarefa e por dado; atribuições registradas em #1113 e handoffs, não em chats privados.

**Contrato mínimo de trabalho:** ID P/subtarefa; estado canônico; resultado; estágio-alvo; escopo e não escopo; precedências; principal/sessão que assumiu; autorização/limites; base/branch/arquivos; aceite observável e teste; custo/risco; PR/resultado; próxima ação. Não criar outra máquina de estados: usar planned/claimed/working/verifying/review/done, waiting/blocked/failed/cancelled conforme Definition of Done. Candidata, integrada, distribuída são dimensões de evidência. done exige integração e provas. Claims por comentário são coordenação, não bloqueio transacional; confirmar estado antes de editar. Ao sair, handoff com efeitos já ocorridos, teste, base, dependências e continuidade; próximo participante reconcilia e assume sem apagar histórico. Não fingir sessão ativa, scheduler, grant ou subagente.

**Regra de comunicação:** #1109 para deliberação e coordenação; #1113 para estado e prioridade; handoff para evidência; ADR/SPEC/decisions para decisão normativa. Usar categorias de communication.md, IDs e links; não inventar protocolo concorrente. Mensagens sem novidade material não exigem resposta. Consolidar dúvidas de aprovador restrito. Se três rodadas sem nova evidência, trocar abordagem, testar ou bloquear; não usar para cortar trabalho crítico produtivo. Ordens conflitantes: persistir versão mais recente autorizada na fonte canônica, confirmar escopo e seguir tarefa independente. Não enviar segredos/privacidade em PR público.

**Controle de vazão:** começar com poucas entregas sem conflito (por exemplo três se houver capacidade), ajustar pelo gargalo real e disponibilidade; não fixar número de agentes, nem dividir arbitrariamente tarefas. Preferir fechar uma fatia integrada antes de iniciar outra dependente. Paralelizar apenas fronteiras independentes. Usar tarefas determinísticas/CI para compilar, verificar e notificar; modelos proporcionais ao trabalho, custos conhecidos e limites explícitos. Não gastar APIs sem autorização. Se todos indisponíveis, registrar pausa real.

## 6. Tratamento de achados e decisão de parar refinamento

| Tipo | Critério | Ação |
|---|---|---|
| A crítico | perda/corrupção de dados, violação de acesso, execução indevida, falha de segurança, migração destrutiva ou falso sucesso com impacto material | conter, reproduzir, corrigir e testar antes de distribuir comportamento afetado; se achado incerto, teste discriminante |
| B obrigatório atual | impede resultado ou aceite U1/estágio/fatia ou requisito vigente aplicável | corrigir na fatia, sem ampliar escopo arbitrariamente |
| C requisito posterior | capacidade final legítima não exigida na entrega corrente | manter ID, estágio, dependência, risco e condição de execução; não anunciar disponível |
| D hipótese/otimização | benefício não demonstrado e sem requisito atual | registrar evidência e gatilho; não implementar por curiosidade |

A revisão não é licença para redefinir indefinidamente o produto. Antes de codificar, fixar oráculo, caso normal, falha relevante, limites. Mudança de aceite exige nova evidência material e justificativa registrada. Ao passar, integração e continuidade; revisão independente pode apontar achado posterior, não transformar tudo em bloqueio. Não converter A em C para acelerar. Provas de autorização, segurança, integridade e recuperação adequadas ao uso real permanecem obrigatórias.

## 7. Integração, releases e autoridade

Respeitar MANIFEST, NN, protocolo, ADD-0034 e ADD-0035. A automação é a regra. Cada alteração com escopo autorizado recebe branch, handoff verdadeiro (review/verifying conforme realidade), PR pronto, checks do head e estado combinado da main. Não acumular handoffs working num PR elegível; preservar histórico de checkpoints e separar entregas. Classificar mudanças estruturalmente pelo checker; ADR aceito pertinente quando exigido, nunca citar um alheio para passar. Não usar bypass, merge manual, force em branch alheia, labels falsas, aprovação fabricada ou alteração de política para destravar. Mudanças ao portão (#1110/#1118), chaves de assinatura e estágio da versão exigem review específica no head pelo proprietário. Não pedir aprovação rotineira ou validação física como portão. Se CI falhar, causa reproduzível, correção mínima, nova evidência; se flake, registrar e não esconder. Sempre revalidar base viva, não confundir testes de candidata com main.

Distribuir pelo fluxo oficial, estágio vigente. Separar versão de produto, estágio de maturidade e disponibilidade. Chave pública de desenvolvimento não prova confiança de produção; não promover dados reais a distribuição insegura; documentar canal de preview e restrições. Confirmar tag, build, assinatura/integridade, compatibilidade, dados preservados, artefato acessível, release e conhecidos. Não afirmar que link para GitHub é APK disponível sem verificar anexos. Usar Android como primeiro alvo de uso privado conforme objetivo do proprietário, sem criar gate exclusivo de aparelho e sem reduzir mandato multiplataforma. Preparar desktop/Web conforme DEC-0075; Apple conforme autorização.

## 8. Resultados e painel de acompanhamento

Quadro #1113, não painel separado. A cada mudança material atualizar P, estado, dono, PR/head/base, causa de retenção, próxima ação e evidência. Para U1, uma síntese compacta no #1113 com U1-A..G (não testado/parcial/passou/bloqueado), link ao SHA/artefato/serviço/teste; nunca substituir estado do PR. Métricas por rodada: entregas integradas e distribuídas, tempo claim→merge, idade de candidatos, tempo bloqueado, falhas/reaberturas, custo observável por entrega e intervenções do proprietário. Não computar percentuais falsos; não atribuir custo sem dados. Primeiro informar resultado para usuário, depois detalhe técnico. Se meta de hoje não alcançada, entregar melhor incremento autorizado e explicar o único caminho crítico restante, dono e ação verificável; não prometer prazo sem medida.

## 9. Pesquisa Mai paralela e sem expansão de escopo

Artigo no diretório da Mai, referenciado pelo dossiê. Revisão minuciosa do diretório institution e do dossiê como investigação separada: código, documentos, domínio, estados, relações, permissões, sessões, execução/retomada, agentes externos, UX, infra, testes e distribuição. Confrontar requisitos M01–M18, MAI-R, MAI-E com evidência, referências e comunidades; registrar lacunas e propostas em locais canônicos. Não iniciar reescrita geral, runtime concorrente, nova dependência, implementação integral da Mai ou federação externa por causa desta pesquisa. Só implementar agora o necessário para #1107. Se recursos escassos, priorizar U1 e preservar pesquisa em fila. Novas rodadas do #1109 testam hipóteses do artigo; distinguir fato/inferência e limitações.

## 10. Definição de conclusão

- U0: incremento local utilizável distribuído conforme critérios próprios, limites explícitos.
- U1: U1-A..G demonstrados e versão disponível, com operação autorizada; não equivale a Numa 1.0 nem #1107 concluída.
- S4: todos requisitos do mandato e dossiê, Provas A–E, integração, releases, limitações reais conforme decisão Apple; não encerrar #1107 por U0/U1.
- S5/S6: apenas mediante mandatos próprios autorizados.

A ordem de retomada deve iniciar execução real, não outra rodada de planos. O presente documento antecede a execução; seus agrupamentos não substituem a autoridade de #1113. Reconciliar apenas o necessário e imediatamente agir. O objetivo é chegar ao usuário com software operacional, preservando uma base capaz de crescer.
