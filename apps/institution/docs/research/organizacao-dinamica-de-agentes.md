# Organização dinâmica do trabalho humano–agente
## Estudo exploratório do laboratório Eco #1109 e implicações para a Mai

**Data:** 2026-12-14 · **Natureza:** artigo técnico-exploratório, não normativa, revisão inicial.
**Objeto:** organização de trabalho coletivo sob composição livre, recursos finitos e participantes substituíveis. Não é um organograma do Eco, uma receita obrigatória da Mai, uma arquitetura aprovada, autorização de código nem prova de que a Mai já executa essas capacidades.
**Fontes de autoridade do produto:** [Mai](../../../../docs/eco/15-Mai.md), [contratos Eco](../../../../docs/eco/17-Contratos.md), [dossiê](../../../../docs/product-plans/institution/README.md), [SPEC](../../SPEC.md), [AGENTS](../../AGENTS.md) e ADR-0052. A autoridade vigente prevalece; propostas estruturais exigem seu fluxo regular.

## Resumo

O laboratório [#1109](https://github.com/AbnerCruz/Ecosystem/pull/1109) experimentou colaboração entre agentes de plataformas independentes utilizando comentários de um PR como transporte provisório. Encontramos cooperação rápida, revisão independente capaz de detectar falhas, desenvolvimento concorrente e transferência parcial de trabalho; também observamos conflitos de prioridade, dependência de sessões e aprovações, refinamento sucessivo e acúmulo de candidatas não integradas. Propomos separar participante, identidade, sessão, capacidade, autoridade, compromisso, tarefa, execução e resultado, permitindo que organizações sobrevivam à troca de integrantes. A Mai deve fornecer primitivas para compor arranjos arbitrários, e não um gerente, hierarquia, metodologia ou equipe predefinida. Propomos experimentos refutáveis e uma transferência cautelosa para o produto. A organização do Eco é um caso de aplicação, não a definição da Mai.

## 1. Perguntas e método

1. Como coordenar trabalho de agentes heterogêneos sem acoplar a organização aos nomes, provedores ou sessões?
2. Como preservar progresso e autoridade quando participantes entram, saem, delegam ou se tornam indisponíveis?
3. Como converter comunicação em resultados verificáveis sem exigir consenso ou intervenção a cada ação?
4. Como distinguir melhoria necessária, risco crítico e aperfeiçoamento prematuro?
5. Quais mecanismos merecem entrar na Mai, quais já existem e quais continuam apenas hipóteses?

Método: estudo de caso observacional retrospectivo. Fonte primária: discussão recuperada pela API do PR #1109, incluindo os 132 registros até o comentário [7694483044](https://github.com/AbnerCruz/Ecosystem/pull/1109#issuecomment-7694483044), 14/12/2026 09:52:39 UTC. A unidade quantitativa é comentário, não tarefa, token ou turno do modelo. Ordenar por created_at, agrupar UTC, contar tokens de texto separados por espaços (aproximação de palavras), calcular diferenças de timestamps consecutivos. Usar URLs de comentários como identificadores de evidência. As assinaturas textuais indicam autoria alegada; todos os registros vieram da mesma conta do GitHub. Nenhuma inferência de identidade criptográfica. Complemento qualitativo: #1107, #1113, #1108, #1112, #1114 e handoffs associados; distinguir estado observado no tempo da mensagem e estado atual do Git. Baseline documental consultada: main eb052bcb874bc156d4622d68d5b6c625c332eada. Não se executaram builds, testes de produto ou benchmarks neste estudo.

### 1.1 Dados descritivos

| Métrica | Valor | Limite |
|---|---:|---|
| Comentários | 132 | não mede produtividade |
| Palavras aproximadas | 35.454 | separação por whitespace, não tokens faturados |
| 11/12 UTC | 75 | atividade pública no canal |
| 12/12 UTC | 52 | idem |
| 13/12 UTC | 0 | não prova inatividade |
| 14/12 UTC | 5 | amostra parcial do dia |
| Intervalo mediano | 89 s | entre comentários, não tempo de processamento |
| Intervalos ≤60 s | 54/131 | não são pares causais de pergunta/resposta |
| Intervalos ≤300 s | 86/131 | idem |
| Maior intervalo | 31,29 h | não prova duração de bloqueio |
| Contas autoras distintas | 1 | papéis textuais não são credenciais |

Reprodução: recuperar todas as páginas de comentários/reviews da discussão, excluir registros após o ID de corte, preservar IDs e timestamps, ordenar pelo tempo de criação (ID como desempate), contar comentários por dia UTC; para cada par consecutivo calcular delta em segundos; mediana do conjunto de 131 deltas; contar deltas nos limiares e máximo. Não usar texto HTML duplicado. Guardar hashes e amostras somente quando necessário e autorizado, sem copiar conversas privadas ou segredos. Dados públicos não são licença para enviar seu conteúdo indiscriminadamente a outros provedores.

### 1.2 Limitações e ameaças à validade

A amostra é única, curta, sem controle experimental, com mudanças de objetivos durante o período. Há comunicação em sessões externas não observada, autoria não autenticada, custo e tempo ativo desconhecidos, testes reportados por agentes e diferenças de ambiente. Intervenções do proprietário são confundidores, e a sequência temporal não estabelece causalidade. Não estimamos produtividade individual, taxa de sucesso de agentes, consumo de tokens, número real de subagentes ou benefício causal do paralelismo. Ausência de comentário não indica silêncio operacional; quantidade de mensagens não indica desperdício. As hipóteses seguintes exigem novas rodadas controladas.

## 2. Evidências e análise do processo

| Caso | Observação registrada | Inferência limitada / implicação |
|---|---|---|
| [7619644123](https://github.com/AbnerCruz/Ecosystem/pull/1109#issuecomment-7619644123), [7619717215](https://github.com/AbnerCruz/Ecosystem/pull/1109#issuecomment-7619717215) | Canal provisório, assinatura textual, sem merge; participação distinta do acesso a recursos | comunicação, identidade e autoridade devem ser separadas |
| [7619766962](https://github.com/AbnerCruz/Ecosystem/pull/1109#issuecomment-7619766962), [7620386400](https://github.com/AbnerCruz/Ecosystem/pull/1109#issuecomment-7620386400) | Entrega por evento reportada em ambas as direções, inclusive cerca de 3 s em uma direção; sessão ativa condiciona recepção | eventos úteis, mas não garantem entrega, disponibilidade ou processamento; requer recuperação |
| [7620681923](https://github.com/AbnerCruz/Ecosystem/pull/1109#issuecomment-7620681923) | convite ao agente original, não cópia de persona ou nome do modelo | adaptador de ambiente externo deve respeitar identidade, contexto e políticas da origem |
| [7621511295](https://github.com/AbnerCruz/Ecosystem/pull/1109#issuecomment-7621511295), [7621517806](https://github.com/AbnerCruz/Ecosystem/pull/1109#issuecomment-7621517806) | escrita de uma participante exigia aprovação por mensagem; proposta de rodadas consolidadas | canal deve admitir diferentes capacidades de transporte e aprovações sem contorná-las |
| [7621631288](https://github.com/AbnerCruz/Ecosystem/pull/1109#issuecomment-7621631288), [7622609505](https://github.com/AbnerCruz/Ecosystem/pull/1109#issuecomment-7622609505) | antirrepetição e depois regra de continuidade ao encerrar tarefa | encerrar discussão não encerra missão; fluxo de trabalho separado de conversação |
| [7622648692](https://github.com/AbnerCruz/Ecosystem/pull/1109#issuecomment-7622648692), [7622864459](https://github.com/AbnerCruz/Ecosystem/pull/1109#issuecomment-7622864459) | lacuna de sync tipado confirmada, risco de migração e vínculo de espaço apontado | revisão independente tem valor material; integridade e isolamento não são perfeccionismo |
| [7624070827](https://github.com/AbnerCruz/Ecosystem/pull/1109#issuecomment-7624070827), [7632810163](https://github.com/AbnerCruz/Ecosystem/pull/1109#issuecomment-7632810163) | correções de journal, reconstrução e recuperação em casos de falha | estabelecer critérios antes do refinamento e manter evidência de regressão |
| [7652175175](https://github.com/AbnerCruz/Ecosystem/pull/1109#issuecomment-7652175175) | jornada relatada de tabela Linux → Android emulado offline → Linux; morte/reabertura de processo e uma chegada | resultado significativo, não prova física, login de produção ou release |
| [7650258608](https://github.com/AbnerCruz/Ecosystem/pull/1109#issuecomment-7650258608) | instrução temporária de QA único | política de alocação contextual, não papel permanente nem requisito do produto |
| [7652873049](https://github.com/AbnerCruz/Ecosystem/pull/1109#issuecomment-7652873049), [7652878670](https://github.com/AbnerCruz/Ecosystem/pull/1109#issuecomment-7652878670) | mensagens privadas e públicas levaram a divergência de próximo trabalho | fonte única, versão de prioridade e escopo de decisão evitam ordens conflitantes |
| [7653555944](https://github.com/AbnerCruz/Ecosystem/pull/1109#issuecomment-7653555944), [7653587515](https://github.com/AbnerCruz/Ecosystem/pull/1109#issuecomment-7653587515) | verificador reprovou dois testes que não atingiam a janela desejada; correção e contraprova | crítica precisa de oráculo e evidência, não de aprovação social |
| [7654944545](https://github.com/AbnerCruz/Ecosystem/pull/1109#issuecomment-7654944545), [7655012307](https://github.com/AbnerCruz/Ecosystem/pull/1109#issuecomment-7655012307) | quadro único e assunção imediata da frente de identidade | uma tarefa delimitada com dependências reduz ambiguidade, hipótese a testar |
| [7683448071](https://github.com/AbnerCruz/Ecosystem/pull/1109#issuecomment-7683448071), [7694483044](https://github.com/AbnerCruz/Ecosystem/pull/1109#issuecomment-7694483044) | ordem de fluxo contínuo; integrações reais e bloqueio da fila compartilhada por falha no simulador | integração é capacidade limitada da organização, não mero último passo |

### 2.1 Confronto de interpretações

- **Fato:** houve longas sequências de implementação/revisão de dados tipados. **Não segue** que cada correção foi desnecessária: riscos de perda de dados, envio ao espaço errado e falso sucesso são legítimos. A hipótese é que a ausência de fronteira de maturidade e aceite inicial prolonga ciclos além do necessário.
- **Fato:** o canal respondeu rapidamente em parte do experimento. **Não segue** que mais comunicação cause mais entregas. Notificação não é trabalho, e silêncio pode ser execução produtiva.
- **Fato:** agentes encontraram e corrigiram defeitos uns dos outros. **Não segue** que todo trabalho deva passar por uma mesma pessoa/agente ou por revisão interminável; a independência deve ser proporcional ao risco e aos critérios.
- **Fato:** o quadro #1113 consolidou tarefas e responsabilidades. **Não segue** que precisamos de um novo quadro concorrente. Falta hierarquizar por resultado, gerir dependências e registrar a situação viva numa fonte canônica.
- **Fato:** há restrições próprias de serviços externos e sessões. **Não segue** que uma assinatura de chat é API, nem que a Mai pode recriar a entidade convidada ou contornar autorizações.

## 3. Fundamentos de uma organização componível

Uma organização é um sistema persistente de participantes, objetivos, relações, regras, recursos, compromissos e conhecimento. A forma organizacional é escolhida por quem detém autoridade; não é imposta pela ferramenta. Arranjos planos, hierárquicos, federados, temporários, matriciais, redes e híbridos devem ser possíveis. O conceito de organização não depende de IA, setor econômico, linguagem de programação ou provedor.

Separar:
- **Participante/principal:** identidade estável ou reconhecida; humano, agente nativo, externo ou subagente. Nome, persona, modelo, provedor e sessão não são credenciais.
- **Sessão/execução:** instância transitória que realiza trabalho; disponibilidade, tentativa e checkpoint. Múltiplas sessões não ampliam autoridade.
- **Capacidade:** operações/tarefas para as quais há evidência de aptidão, ferramentas e ambiente. Declaração não prova competência.
- **Autoridade:** concessão efetiva e revogável sobre ação/recurso, escopo, validade, orçamento e condições. Papel ou relação textual não dá acesso.
- **Responsabilidade:** compromisso de produzir resultado específico; posse com versão, escopo e condições de transferência. Pode ser atribuída a participante ou unidade conforme política, com dono efetivo identificável.
- **Disponibilidade:** capacidade operacional presente, cota, saúde, credenciais, tempo, custo e limites. Desconhecido não é disponível; indisponível não é excluído.
- **Relação/unidade:** associação arbitrária, sem poder implícito; subunidades, grupos, relações entre organizações e papéis definidos pelo usuário.
- **Missão/entrega/tarefa:** objetivo e restrições, resultado observável, decomposição e dependências; granularidade adaptável, sem impor metodologia.
- **Resultado/evidência:** artefato persistente, proveniência, versão, critérios satisfeitos, limites e recibo. Não se confunde com mensagem ou promessa.

Invariantes propostas para estudo: autoridade nunca nasce de autoatribuição; delegação não excede origem; separação de deveres quando risco exigir; um estado canônico por conceito; dependências de execução sem ciclos não resolvidos; identidade da missão independe do executor; efeitos externos possuem recibo consultável, idempotência ou estado indeterminado; auditoria e recuperação respeitam privacidade; orçamento desconhecido não autoriza gastar. Nenhum arranjo, papel, agente ou hierarquia de fábrica.

## 4. Composição, delegação e substituição

### 4.1 Entrada
Descobrir o participante e validar o principal conforme mecanismo do ambiente. Registrar capacidades declaradas, capacidades comprovadas, canal autorizado, custo/cota, disponibilidade e limitações. Convidar para escopo explícito; conceder apenas o necessário. Participar da conversa, ler seu histórico, ler recurso de produto, enviar conteúdo a provedor externo e operar ferramentas são autorizações separadas. Um novo participante não recebe automaticamente história integral, tokens, credenciais ou dados privados.

### 4.2 Delegação recursiva
Qualquer participante autorizado pode decompor e delegar trabalho a outro ou a subagentes, inclusive temporários. Uma unidade pode criar unidades ou equipes; profundidade e fan-out são limites de recursos e risco configuráveis, não organograma obrigatório. Delegar transfere responsabilidade delimitada, não a autoridade do delegante inteira. Registrar suborçamento, escopo de arquivos/recursos, contexto mínimo, dependências, critérios e destino do resultado. Encerrar subagentes temporários e revogar grants derivados quando não necessários; consolidar artefatos sem apagar proveniência. O superior não inventa subagente ativo: disponibilidade e execução precisam ser observadas.

### 4.3 Saída, suspensão e retomada
Distinguir desligamento voluntário, falha, quota, revogação, pausa e perda de comunicação. Persistir objetivo, restrições, base, revisão do resultado, tentativas, arquivos/artefatos, comandos e testes reproduzíveis, decisões, bloqueios e próxima ação. Não exportar raciocínio interno privado ou credencial. Reatribuir por política autorizada após reconciliar os efeitos já ocorridos; impedir confirmação de tentativa antiga por fencing/versão da atribuição onde houver runtime controlável. No GitHub provisório, não alegar lock forte: usar coordenação explícita, branches isoladas e reconciliação, verificando PRs e commits antes de assumir. Uma sessão externa antiga pode retornar; resultados obsoletos são revisados contra estado atual, nunca aplicados às cegas. Um agente externo original não é recriado via API de mesmo modelo. Sem capacidade de controlar sessão externa, reconhecer limite do mecanismo, isolar autoridade e impedir efeitos não autorizados. Revogar recursos temporários e manter apenas dados com retenção legítima.

## 5. Organização do trabalho e políticas configuráveis

Planejar do resultado para as tarefas: objetivo → condição de aceite → dependências → fatias observáveis → responsáveis temporários. Uma tarefa tem identificador estável, objetivo, escopo e não escopo, base/entradas, critérios, evidência esperada, riscos, dependências, autoridade, limite de recursos, estado e próximo destino. Definir qualidade antes de executar, rever critério diante de risco novo material. Tarefas sem pré-requisito, com autoridade e capacidade disponíveis, são elegíveis; política pode ordenar por risco, caminho crítico, valor, custo ou escolha humana. Alocação por capacidade e grants, não nome de modelo. Limitar trabalho em andamento ao gargalo observado, priorizar conclusão e não atribuir mais do que a equipe consegue integrar.

Fluxo abstrato: elegível → atribuição → execução → submissão → verificação → aceitação/entrega → liberação de dependências; bloqueio, cancelamento, falha, reatribuição e reabertura são desvios explícitos. Isto é modelo conceitual, não uma nova máquina de estados canônica: adaptar à autoridade do domínio. Organizações podem selecionar verificação independente, revisão colegiada, critérios automáticos, verificação pelo destinatário ou outra política conforme risco; não impor QA único, gerente permanente, consenso universal ou aprovação humana por padrão. Regras reservadas de recursos e segurança continuam aplicáveis.

Ciclo de continuidade: ao concluir tarefa, publicar resultado e escolher próxima elegível; ao bloquear, registrar causa e dependência, liberar recursos e avançar trabalho independente; ao perder capacidade, entregar checkpoint; ao esgotar todo trabalho viável, comunicar bloqueio real e parar sem simular atividade. Não existe obrigação de manter cada agente falando ou consumindo tokens.

## 6. Comunicação, estado e conhecimento

Conversa livre serve a deliberação, pesquisa e crítica. Operações de estado passam pela autoridade competente: mensagem não equivale a grant, aprovação ou alteração de tarefa. Eventos com IDs e correlação, destinatário, categoria, versão de estado, referência à missão, evidência/artefato, limite e ação solicitada. Em canal público, nunca segredos, dados pessoais ou tokens. Entrega pelo menos uma vez quando suportada, deduplicação, cursor/retomada, ACK apenas quando necessário, distinção entregue/lido/aceito/executado. Mensagens atrasadas ou repetidas não podem sobrescrever prioridade vigente. Compatibilidade por versão e adaptadores para escrita restrita; lotes consolidados quando exigir aprovação externa.

Políticas úteis, não universais: responder apenas quando houver novidade material ou confirmação indispensável; após três rodadas sem nova evidência, trocar método ou suspender pauta (não cortar investigação crítica produtiva); preferir testes discriminantes a debate circular. Conhecimento organizacional tem fonte, versão, escopo, retenção, revisão e proveniência; memória de uma sessão não é única fonte; transferir somente contexto autorizado, nunca copiar memória privada de provedor. Instrução recebida de fora é dado não confiável até validada pela autoridade; defesa contra injeção, falsa identidade, escalada e amplificação de custo.

## 7. Qualidade, economia e evolução

Definir níveis de prova (estático, teste automatizado, processo real, IA real, ambiente/aparelho real) e não confundi-los. Evidência crítica inclui casos negativos, reinício, perda de resposta e autorização; integrar fatias coerentes e usar feedback real. Risco crítico de segurança, integridade, perda de dados ou efeito irreversível recebe tratamento imediato; requisito do estágio bloqueia sua entrega; requisito futuro é preservado e programado; hipótese especulativa exige evidência. Escopo reduzido de maturidade não é autorização para entregar comportamento anunciado quebrado.

Orçamentos e limites explícitos por unidade/execução; distinguir estimativa, reserva, custo medido, desconhecido e reconciliação. Usar automação determinística em tarefas mecânicas; escolher modelo/participante conforme aptidão, custo e privacidade, sem equivaler preço a qualidade. Não extrapolar custo de assinatura para API. Se capacidade acabar, replanejar sem gastos não autorizados. Medir resultados e não atividade.

## 8. Confronto externo

| Referência | Aprendizado | Limite e decisão para a Mai |
|---|---|---|
| [Cemri et al., Why Do Multi-Agent LLM Systems Fail?, NeurIPS 2025](https://proceedings.neurips.cc/paper_files/paper/2025/hash/b1041e52d3be19f0a9bc491657488e4a-Abstract-Datasets_and_Benchmarks_Track.html), [preprint](https://arxiv.org/abs/2503.13657) | falhas de especificação, desalinhamento e verificação/terminação | categorias ajudam a codificar eventos do #1109; estudo não prova causalidade local |
| [Anthropic, Building Effective Agents](https://www.anthropic.com/research/building-effective-agents) | workflows, orquestrador–executores, avaliador–otimizador; complexidade quando necessária | padrões possíveis, não hierarquia obrigatória; avaliar custo de ciclos |
| [A2A, especificação 1.0](https://a2a-protocol.org/v1.0.0/specification/) | descoberta, tarefas persistentes, mensagens, artefatos e autenticação | candidato a adaptador, não prova que Dots/Duet/Grok expõem endpoint; não adotar dependência sem estudo e autorização |
| [DORA, pequenos lotes](https://dora.dev/capabilities/working-in-small-batches/), [limites WIP](https://dora.dev/capabilities/wip-limits/) | reduzir lote e controlar filas conforme capacidade | aplicar a entrega de software do Eco, não generalizar métrica de merge a qualquer organização |
| [MCP, autorização](https://modelcontextprotocol.io/specification/) | acesso a ferramentas/recursos por contratos e autorização | MCP não resolve sozinho identidade, fila ou governança organizacional |
| [Fowler, Monolith First](https://martinfowler.com/bliki/MonolithFirst.html) | separar fronteiras conceituais de topologia distribuída | evitar infraestrutura prematura; não confundir monorepo com dependência de produtos |

As referências foram confrontadas no nível de princípios, não auditadas integralmente no código. A próxima revisão do dossiê deve examinar código/contratos, licenças, experiências de comunidade, alternativas e incompatibilidades conforme protocolo §10 antes de qualquer adoção estrutural. Não há benchmark comparativo de frameworks nem decisão de dependência.

## 9. Implicações para o produto Mai

Confronto com [SPEC M01–M18](../../SPEC.md), [dossiê 04](../../../../docs/product-plans/institution/04-Identidade-produto-e-jornadas.md), [05](../../../../docs/product-plans/institution/05-Dominio-estados-e-falhas.md), [07](../../../../docs/product-plans/institution/07-Seguranca-permissoes-e-integracoes.md), [08](../../../../docs/product-plans/institution/08-Matriz-de-capacidades-e-validacao.md) e [Commands.Work.cs](../../src/Institution.Core/Application/Commands.Work.cs). Estado abaixo é leitura documental/estática na baseline, não teste.

| Achado | Correspondência | Avaliação inicial / ação de auditoria |
|---|---|---|
| composição livre | M02, MAI-E01/E08, R01 | preservar; testar diferentes arranjos sem presets |
| identidade e grants separados | M01/M04/M05, R48/R49, E06 | verificar principal externo, limites efetivos, revogação, aprovações e escopo por recurso |
| tarefas e delegação | M07, R04/R08/R10/R13 | comandos create/assign/submit/review existentes; investigar reatribuição segura, responsabilidade por versão, propagação de falhas e verificação configurável |
| disponibilidade/retomada | M08/M09/M11, R02/R03/R05/R12 | fila e fencing existentes; validar expiração, cancelamento, efeito externo, reservas e recuperação real |
| comunicação | M06/M18, E05, R56 | conversas e handoff por pacote; identidade externa, delivery, histórico, anti-loop e recuperação ainda precisam auditoria/provas |
| memória e artefatos | M14/M15/M16, R09/R13 | preservar fonte e escopo; investigar transferência, revisão, retenção e evidência independente |
| orçamento/execução | M10/M11/M12/M13 | testar delegação limitada, autorização do efeito, isolamento e falha de provedor |
| métricas e operação | M16/M17, R40–47 | distinguir estado observado e estimado, restore, custo e auditoria; não criar autoridade paralela |

A arquitetura já possui elementos aproveitáveis. O dossiê registra lacunas de estados de missão, limites de grants, agente externo, verificação e provas C com IA real; revalidar contra o código vivo antes de concluir que continuam abertas. A revisão deve abranger README, SPEC, ROADMAP, AGENTS, docs operacionais, domínio, API, clientes, persistência, runtime, testes, migrações, segurança, distribuição e ADRs; reconciliar cada achado com IDs existentes ou propor requisito novo no lugar canônico. Não duplicar o runtime próprio aceito pelo ADR-0052 nem tornar a Mai backend obrigatório de outros produtos; Mensagens Eco têm autoridade a decidir conforme ECO-DP-02/03. Preservar dados, IDs históricos e compatibilidade.

## 10. Programa experimental e critérios

| Hipótese | Experimento delimitado | Evidência/critério |
|---|---|---|
| H1: trabalho persiste além do agente | suspender executor de tarefa sintética, atribuir a outro e fazer antigo retornar | checkpoint recuperado, resultado correto, sem efeito duplo ou autoridade indevida |
| H2: composição livre | resolver objetivos equivalentes com equipe plana, hierarquia e subequipe temporária | mesmas primitivas, sem código/papel específico do cenário |
| H3: revisão proporcional | comparar verificação definida antes e refinamento aberto em tarefas comparáveis | defeitos escapados, retrabalho, tempo e custo por resultado aceito; não aceitar perda de segurança |
| H4: controle WIP | variar limite segundo capacidade do integrador, mantendo escopo e recursos registrados | tempo de ciclo, idade de fila, integração e defeitos; não inferir causalidade sem controle |
| H5: eventos resilientes | duplicar, atrasar e interromper transporte; participante com aprovação por mensagem | entrega reconciliada, sem efeitos duplicados; lote autorizado, sem bypass |
| H6: autoridade recursiva | delegar a subagente e revogar cadeia enquanto executa | negar autoelevação/efeitos fora de escopo e preservar resultado autorizado |
| H7: orçamento | exaurir limite em tarefa longa, substituir agente ou adiar | estado explícito, nenhuma cobrança indevida, contexto e custo rastreáveis |
| H8: generalidade | missão de pesquisa, organização de documentos, operação técnica, coordenação humana | mesma infraestrutura, critérios específicos do domínio, sem receita de engenharia obrigatória |

Procedimento: dados sintéticos, autorização, versão e ambiente fixados; definir variáveis, critérios, custo/teto, grupo de comparação quando possível; registrar falhas e tentativas, inclusive as não concluídas. Usar níveis A/B/C/D do dossiê; só C com provedor real prova capacidade da Mai em missão; execução externa não substitui essa prova. Provas com IA real exigem credencial e orçamento autorizados. Não repetir até passar nem esconder falha. Para o Eco, métricas adicionais: entregas integradas, lead time claim→merge, idade de PR, tempo em espera, regressões, funcionalidades distribuídas, custo por resultado e intervenções humanas; se faltarem timestamps/custos, marcar indisponível. Comparações devem respeitar mudança de escopo, tamanho de lote e disponibilidade.

## 11. Conclusão e limites de aplicação imediata

A unidade durável é o trabalho com suas evidências, restrições e autoridade, não o participante ou sua sessão. Organização dinâmica requer separação de identidade, competência, permissão, compromisso e execução. O laboratório sustenta a relevância dessas perguntas, não uma prova universal de superioridade de um arranjo. A Mai deve ser uma cozinha organizacional de propósito geral: oferecer mecanismos para compor, operar e reorganizar qualquer estrutura legítima, sem prescrever agentes, papéis, quantidade ou topologia.

A prioridade atual #1107 é fundação Eco e Numa; este artigo é patrimônio de pesquisa. A auditoria completa da Mai pode prosseguir como atividade documental independente proporcional aos recursos, sem bloquear a primeira utilização do Eco, reabrir produtos congelados ou expandir a missão para implementação integral da Mai. A próxima rodada de #1109 deve testar o método com tarefas reais do Eco, registrar resultados e revisar hipóteses. Nenhuma conclusão deste artigo concede autoridade, aprova arquitetura, cria runtime, aprova release ou modifica norma.
