# 05 — Reconstrução transversal e revalidação dos 32 achados

Revisão independente de autoria na [#1101](https://github.com/AbnerCruz/Ecosystem/issues/1101) por Codex `gpt-6.2-sol`, esforço `medium`. A reconstrução parte dos dossiês alcançáveis pela [entrada Eco](../README.md), de suas fontes canônicas e do [contrato transversal](../17-Contratos.md). Os relatórios anteriores forneceram a lista de regressões e os cenários. A conferência cruzada compara a reconstrução ao mandato, à matriz de requisitos e à direção de [Mensagens Eco](https://github.com/AbnerCruz/Ecosystem/issues/1095#issuecomment-7445443416). A verificação aqui é documental, com conferências estáticas identificadas por arquivo. As provas de software, CI oficial, G2 e dispositivo têm registros próprios.

## Candidato da primeira passagem

[`a383c16f78aecc37da3ec2ace13d3c1f5e083797`](https://github.com/AbnerCruz/Ecosystem/commit/a383c16f78aecc37da3ec2ace13d3c1f5e083797), publicado na branch de coordenação e descendente de `16d81344`. Esta árvore incorpora as primeiras correções de Hub, Numa, Lunet e Mai. Os complementos Fantasy e contratos transversais serão avaliados no candidato que os contiver.

## Reconstrução só pelos dossiês

| Produto | O que o leitor consegue reconstruir | Dependências ou perguntas que alteram o resultado |
|---|---|---|
| Hub | Aplicativo de acesso de usuário final. Biblioteca, identidade, convites e alertas mostram projeções. O sistema operacional confirma instalação. Cada cliente autentica para sua audiência e cada domínio concede acesso aos recursos. Abre produtos nativos e tem modo visitante com catálogo local sinalizado. Cliente Mai instalado e instância acessível são estados distintos. A ausência do Hub preserva a via de distribuição independente e o trabalho local dos produtos. [Dossiê 01, 04, 05 e 08](../../product-plans/hub/00-Indice.md) | IdP e autoridade técnica do catálogo, resumo semântico de sync, instalação seguida de convite e compatibilidade desktop precisam de evidência ou contrato comum. |
| Numa | Ambiente local de autoria computacional com vault de arquivos reais, objetos tipados, relações, referências, reatividade e Inspector. Escrita e desfazer passam pela autoridade do editor. Pessoa pode trabalhar offline, compartilhar uma referência autorizada e produzir curso com objetos editáveis no vault por Mensagens. Referência revogada, conflito e artefato incompleto aparecem explicitamente. [Mandato 10 e complementos 11–12](../../product-plans/numa-dinamico/README.md) | Semântica de projeto e mapeamento estável de IDs de vault para ResourceRef, modalidades, direitos em transit e UX/acessibilidade ainda condicionam composição e prova do produto acabado. |
| Lunet | Criadores abrem ou criam em pasta autorizada e escrevem código como fonte autoritativa. Studios, Framework, preview, testes e build verificável convivem com uso local. Jogadores usam loja e launcher do Lunet, com licença, versões e saves. Grantees podem descobrir `project.create`, propor e aplicar diff e recuperar BuildRecord e artefato. Sem executor autorizado retorna indisponibilidade. [Dossiê 01, 04–07, 10 e 13](../../product-plans/lunet2d/00-Indice.md) | Autoridade comercial em disputa histórica, acesso a providers remotos, modelo de teste de projetos, toolchain/captura visual por plataforma e execução/entrega de fato são condições de prova. |
| Mai | Organização de pessoas, agentes, missões, recursos, autoridade, orçamento e verificação independente. Instância Linux durável com cliente Android, SQLite, leases/fencing, concessões e aprovação ligada à ação. Preexiste loop local à instância autorizado por DEC-0070. Indisponibilidade de executor, efeito indeterminado, revogação e recuperação em novo host têm saídas explícitas. Uma credencial local atual não representa identidade Eco. [Dossiê 04–09](../../product-plans/institution/README.md) | Interoperabilidade de agente, grant organizacional × grant de recurso, egress e executor local/remoto permanecem centrais ao cruzar produtos. Provas de missão real requerem host/provedor e permissões reais. |
| Fantasy | RPG solo e compartilhado com humano, mestre, NPC e agente em papéis distintos. O motor persiste resolução de intents e projeta por audiência. Campanha e regras declarativas têm autoria, versão, derivação e export controlados. Agente propõe ações e o motor aplica. A separação entre conversa Eco e resolução ainda precisa ser explicitada no dossiê. Pay-as-you-go transparente e jogo local manual sobrevivem a falhas externas. [Dossiê 01, 04, 05, 07 e 08](../../product-plans/tabletop-rpg/00-Indice.md) | Contratos de sessão remota, direitos e segredos em trânsito, UI integrada, regra de consentimento de provedor e prova de jogo real condicionam o aceite. |

O produto acabado é reconstruível com lacunas em cada dossiê. As fronteiras de domínio estão mais nítidas nas cinco descrições. A composição depende de uma especificação comum de permissões, identidade de agente, transporte, direitos e continuidade que atravesse os documentos.

## Revalidação dos achados

**Corrigido** significa que a contradição documental indicada foi removida. **Parcial** significa que há evidência de avanço, com comportamento ou responsabilidade que ainda precisa ser documentado. **Aberto** significa que falta o elo indicado. **Registrado** preserva observação ou decisão futura rastreável e não representa prova técnica.

| ID | Estado | Conferência e efeito |
|---|---|---|
| REV-001 | Corrigido | Índice Mai e 03–09 concordam nos pontos conferidos, incluindo J8/MAI-R16 e uso complementar de D. [Âncoras](04-Revalidacao-dos-bloqueios.md). |
| REV-002 | Corrigido | As entradas Eco e Transição levam aos cinco dossiês. Eco/13 e a porta do Numa alcançam 11–12. 00–10 idênticos à main de referência. [Âncoras](04-Revalidacao-dos-bloqueios.md). |
| REV-003 | Corrigido | Lunet 06 §2 e 07 §1/§3 atribuem grants ao dono de recurso ou destino da criação. A plataforma fornece envelope e transporte. |
| REV-004 | Aberto | Hub 07 DP-03 reconhece a divergência. Lunet 05–06 e LUN-R25 ainda mencionam autoridade comercial Eco/loja, enquanto a fundação E-06 e Eco/14 dão domínio ao Lunet. Falta uma pergunta/autoridade compartilhada para revogação de entitlement, licença e processamento comercial. |
| REV-005 | Aberto | Numa 11 §2.2 mantém a tabela de equivalências como hipótese. Eco/17 enumera estados e ResourceRef, e E-07 enumera modalidades. Derivação, snapshot e vínculo bidirecional carecem de uma fonte compartilhada referenciada pelos demais dossiês. |
| REV-006 | Aberto | Os dossiês distinguem agente e pessoa, com grants por recurso. Eco/17 limita Identity a conta/dispositivo/sessão. Falta identidade interoperável com emissor, sujeito/ator delegado e revogação entre organização e recurso. |
| REV-007 | Corrigido | Lunet 07/13 e R45–R47 definem `lunet.project.create`, grant de destino, proprietário, `lunet.build.record.read` e saída verificável por Blob/ResourceRef. Transporte e executor seguem dependências da composição. |
| REV-008 | Parcial | Lunet explicita indisponibilidade e toolchain. Mai preserva Execution durável e Eco/17 expõe Job lógico. A relação, autoridade operacional, custo e critérios do executor remoto além da instância Mai continuam abertos. |
| REV-009 | Aberto | Dossiês distinguem domínio local de serviço remoto. Em 07 da Mai o egress nega rede privada. Falta caminho contratual entre provider local autorizado e worker remoto, incluindo retenção, download, revogação e comportamento sem provider. |
| REV-010 | Aberto | Fantasy 01 J7, 05 §4 e FAN-R62 ainda derivam operação sobre Fantasy de MAI-E03/E06. A matriz Mai em 07 §4.2 não descreve consumo Fantasy. A extensão por capability genérica precisa de origem FAN-E07/contrato comum. |
| REV-011 | Aberto | Fantasy 05 §5 trata divulgação/consentimento do seu gateway. Mai e o contrato comum ainda não propagam restrição de audiência e uso por provedor no grant, no material derivado e na telemetria. |
| REV-012 | Parcial | Numa NUM-R28 e Lunet R47 exigem metadados de direitos no resultado. A representação mínima compartilhada e conduta em ausência ou mudança de direito entre quatro domínios continuam abertas. |
| REV-013 | Corrigido | O Numa descreve precedência e preserva o índice histórico. Eco/13 e README atual levam a 11/12. Numa 11 §7.3 usa capacidades genéricas e recomenda cotejo com os dossiês consumidores. |
| REV-014 | Parcial | A pesquisa recente do Numa explicita fontes primárias e duas discussões públicas contestadas. Hub 00 mantém parte da investigação como fonte de terceira mão. Outros fatos de Mai 07 e demais dossiês ainda precisam de fonte rastreável quando a investigação histórica é a única referência. |
| REV-015 | Aberto | Visões de cada ponta ainda não constituem a matriz F5 única produtor/consumidor, capability, grant, direitos, dono e prova. |
| REV-016 | Aberto | Hub aponta serviço de identidade, catálogos, convites e transporte independente da UI. Falta autoridade de cada responsabilidade e proposta de ownership do componente/cliente comum por NN-022, sem converter SDK ou service em dependência local. |
| REV-017 | Parcial | HUB-R18 define projeção de revisão, origem e estado confirmado, com falha explícita. Eco/17 e os produtores ainda não expõem resumo convergente de sync por domínio. |
| REV-018 | Parcial | Hub 05 e HUB-R23 definem reautenticação e autor da concessão. O destino de convite, continuidade quando o produto ainda não está instalado e consumo pelos domínios carecem de acordo compartilhado. |
| REV-019 | Corrigido | Hub 01/08 e HUB-R37 distinguem APK cliente, pareamento/compatibilidade da instância, falhas remotas e administração fora do Hub. |
| REV-020 | Parcial | Hub e Lunet distinguem catálogo de produtos e loja/launcher de jogos. LUN-R22 ainda herda fonte do Hub para biblioteca de jogos e há perguntas pendentes parcialmente superpostas. |
| REV-021 | Aberto | Perguntas sobre identidade distribuída, etapa/assinatura, entitlement, titularidade de conversas e retenção ainda aparecem com IDs e escopos concorrentes. |
| REV-022 | Aberto | D1–D10 ainda podem designar coisas diferentes na Mai e Fantasy. IDs do Hub sem prefixo dependem de contexto. |
| REV-023 | Parcial | Hub 01 e 07 já distinguem Numa público, componente `urbe` e pasta de estudo `apps/numa-dinamico`. Eco/18 ainda usa o mapeamento agregado e a autoridade de distribuição precisa de uma fonte. |
| REV-024 | Corrigido | Hub 07 C10 usa `DistributionReader.cs:42`, comparado ao prefixo `urbe-csharp-v` em `.github/workflows/urbe-csharp-mobile-release.yml:84,90`. É hipótese de comportamento por leitura estática. |
| REV-025 | Corrigido | Hub 01/07 registra `app.urbe.csharp` observado em `apps/urbe/csharp/src/Urbe.Android/Urbe.Android.csproj:55`. |
| REV-026 | Aberto | Lunet 01 §4 ainda inclui plugins em não objetivos herdados, embora reconheça SPEC §14 e DP-LUN-08 como proposta de adiamento. |
| REV-027 | Parcial | Mai 04/05/08/09 corrigiram D para evidência complementar. Fantasy 08 ainda declara que o proprietário marca o nível D. |
| REV-028 | Corrigido | Mai 09 C10 separa estados abertos em `Commands.Work.cs:13` e rótulo de falha em `Ui.cs:69`. |
| REV-029 | Parcial | Numa distingue o pacote histórico e os complementos 11–12. A entrada Eco ainda chama o estudo transversal de «dossiê de estudos 00–11», nomenclatura que pede prefixo inequívoco. |
| REV-030 | Parcial | Hub 00/09 e Mai 09 ligam a automação plena pelo nome do arquivo. As duas ADD-0035 continuam no histórico e nem todas as menções dos dossiês estão desambiguadas. |
| REV-031 | Registrado | A autoria e os perfis das frentes são registrados nas Issues e checkpoints. Hub 00 explicita os modelos. A independência desta revisão é identificada neste relatório. |
| REV-032 | Registrado | A contagem estática repetida na base encontrou 1.244 atributos Fact/Theory nos arquivos C# de `tests/Lunet.Tests`. O número 1.459 referenciado pelo PR #1072 permanece sem reconciliação e não é transformado em contagem de execução. |

## Composições

### E-13 — Numa → Mai → Lunet → Fantasy

O teste mantém os 11 passos originais de [E-13](03-Jornadas-e-composicao.md). Testei se a descrição documental conduz o leitor do efeito pedido ao titular, grant, saída verificável e erro observável. Onde o contrato não define um elo, a descrição de destino permanece parcial.

| Passo | Reconstrução e limite | Sustentação |
|---|---|---|
| 0. Entrar e abrir | Identidade Eco por cliente e Hub como acesso. Instalação do cliente Mai já separada de instância e compatibilidade. IdP, registro de produtos e destino dos convites ainda condicionam a passagem. | Parcial |
| 1. Conceder projeto Numa | NUM-R14–17 deixam escolher contexto, revisar direitos e autorizar referência. Projeto, modalidade e identificador interoperável ainda condicionam a referência. | Parcial |
| 2. Mai resolve a referência | MAI-R14/R15/R55 descrevem descoberta e falha. Sem forma compartilhada de identificar organização/agente delegado e caminho local/remoto, o leitor não consegue passar do vault ao worker. | Não sustenta |
| 3. Agentes investigam | Mai J4, MAI-R04/R05/R12/R13 são suficientes para descrever plano, custo e revisão. Classificação do conteúdo Numa e autorização para processamento externo ainda não atravessam o elo. | Parcial |
| 4. Criar projeto Lunet | Lunet agora documenta creation grant sobre destino, owner, template versionado e efeito atômico (R45). Falta o meio para o executor autorizado alcançar essa capability. | Parcial |
| 5. Editar, compilar e testar | A autoria real passa pela IDE/Framework e revisão base de projeto. LUN-R46 preserva registros e respeita escopos. Não há portabilidade de direitos e origem Numa até o ledger nem prova de runner de projetos autorizado. | Parcial |
| 6. Entregar e aceitar | R47 dá BuildRecord e Blob/ResourceRef recuperável com revisão e hash. MAI-R54 presume acesso ao artefato sob suas restrições, sem formato comum de direitos. Guarda o progresso parcial. | Parcial |
| 7. Derivar regras em Fantasy | FAN-R16 e LUN-R32 sustentam adaptação no domínio Fantasy por leitura autorizada. A revisão de origem e licenças precisam chegar completas. Capabilities de consulta são candidatas. | Parcial |
| 8. Convidar, instalar, entrar | Domínio Fantasy é dono do convite e membership. Hub encaminha descoberta. Ainda falta destino de convite reinstalável com autenticação e checagem de destinatário. | Parcial |
| 9. Jogar sessão com retomada | FAN-R05/R06/R50–R53 descrevem ACK persistido, deduplicação e projeção do jogador. Sessão remota e política de dado encaminhado ao provedor permanecem dependentes de desenho e prova. | Parcial |
| 10. Revogar e recuperar | Numa/Lunet/Mai negam novos acessos, mas não há contrato comum para dependências/revisões derivadas, bytes já materializados e invalidação no Fantasy. | Não sustenta |

Nesta passagem, 9 passos estão parciais e 2 não se sustentam.

### E-14 — Auditoria de direitos antes da publicação

Mantive a composição não prevista da [revisão anterior](03-Jornadas-e-composicao.md) como teste de regressão genérico. Uma criadora pede a um agente de leitura um relatório de origem Numa e de licença do que entrou no build Lunet. A publicação é ato separado da criadora.

| Passo | Reconstrução e limite | Sustentação |
|---|---|---|
| a. Autorizar e descobrir o registro | REV-007 acrescentou leitura própria de BuildRecord. A autoridade Lunet emite grant de leitura por revisão. A identidade delegada e o transporte do executor são condições. | Parcial |
| b. Ler o snapshot Numa | Referência/export com grant e revisão são documentados. Direito de notas, citações e anexos ainda precisa de vocabulário comum. | Parcial |
| c. Correlacionar item com origem | A importação por cópia precisa preservar ligação rastreável à revisão Numa. A ausência dessa ligação impede conclusão por similaridade ou inferência do agente. | Não sustenta |
| d. Produzir relatório | MAI-R54 pede origem e restrições, mas o tratamento de partes privadas e o caminho para o provedor não estão definidos ponta a ponta. | Parcial |
| e. Anexar evidência à transição | A pessoa pode usar o relatório manualmente. A associação a um ato Lunet verificável por operação genérica ainda não está especificada. | Não sustenta |
| f. Publicar separadamente | Lunet exige permissão própria. O grant de leitura/build não concede publicação, assinatura ou redistribuição. | Sustenta |
| g. Revogar ou alterar material | O relatório depende das revisões e do grant. Falta uma regra comum para desatualizar ou invalidar a evidência sem apagar bytes ou direitos que continuam válidos. | Parcial |

Nesta passagem, 1 passo se sustenta, 4 estão parciais e 2 não se sustentam.

## Mensagens Eco

1. **Numa, pergunta seguida de curso.** Eco/13 e NUM-R25–R31 descrevem conversa nativa, seleção de contexto, decisão de autorização, curso formado por objetos no vault, proveniência e revisão/desfazer com resultado verificável. Em indisponibilidade, o vault e cálculo local continuam. O contrato de agente, destino efetivo da escrita, estado compartilhado da conversa e processamento de fontes restritas ainda precisam fechar como composição.
2. **Lunet, criação e avaliação de jogo.** Lunet 04/13 e R43–R49 descrevem grant de destino, edição com diff e revisão base, progresso ligado à execução, BuildRecord/APK e ausência explícita de capability ou executor. A sessão gráfica real é separada de autoria estruturada, exige consentimento por sessão, revogação, checkpoint e modelo visual autorizado, com Android físico, emulador e desktop distinguidos. A face Mai e o estado compartilhado de trabalho precisam de confirmação no contrato combinado. Sem execução, relatórios e capturas continuam critérios de prova futura.
3. **Continuidade entre produtos.** Numa NUM-R31, Lunet 13 e HUB-R36 sustentam um histórico com referência opaca, verificação de audiência, revogação e conservação do domínio local offline. Falta no contrato comum o encadeamento de identidade, revisão/cursor, entrega/retry idempotente, permissão de acesso ao histórico e distinção entre revogar membro, grant de recurso e execução em curso. Os estados de mensagem, job e efeito local não são intercambiáveis.
4. **Fantasy, isolamento da campanha.** O motor detém regras, rolagens e `Resolution`; a conversa não concede assento, audiência, segredo ou custo. O teste exige que nenhuma notificação, busca, ferramenta ou modelo externo revele um fato ausente da projeção, mesmo com um participante presente em dois produtos. A jogada não se duplica por repetição de uma mensagem. O desenho local do motor permanece verificável por leitura; o elo de segredo/audiência em trânsito continua dependência.

## Segunda passagem — primeiro candidato com cinco frentes e contratos

O segundo alvo, [`a029f66e838bb1e7171000780fb714e9de856b8e`](https://github.com/AbnerCruz/Ecosystem/commit/a029f66e838bb1e7171000780fb714e9de856b8e), inclui Fantasy e o contrato comum. O diff documenta exclusivamente alterações em `docs/` comparado à main de referência. `git diff --check` passou no intervalo desde a base de retomada. Conferi 495 caminhos relativos em 72 arquivos Markdown e não encontrei destino ausente. Nos 58 arquivos Markdown dos cinco dossiês, identifiquei 212 IDs prefixados usados e definidos. A aparente segunda definição de MAI-R14 é remissão à fonte original em Mai 02 §3.

### Estado dos 32 achados nesse candidato

| Grupo | IDs | Evidência e alcance da revalidação |
|---|---|---|
| Corrigidos documentalmente | REV-001–003, REV-007, REV-010–011, REV-013, REV-019, REV-022–025, REV-027–028 | REV-010 passa a descrever consumidor externo e capability genérica Fantasy em 01/05/07 sem mandato de integração direta. REV-011 usa três escopos independentes em Eco/17 e Fantasy R25 exige conservar classificação e audiência até consumidor, derivado, export, trace e provedor. Sem identidade/destino autorizado, consentimento, recibo ou aviso aplicável, a operação fica bloqueada, inclusive para `GmOnly`. REV-022 usa PFAN e DP-MAI e qualifica as DPs do Hub pelo domínio. Eco/18 agora separa `urbe` de `apps/numa-dinamico`, coerente com REV-023 e o registro. REV-027 foi revalidado nas provas de Mai e em FAN-R80–R82, com D observacional e `known_issues`. As demais correções do grupo se mantêm na árvore. |
| Escolhas futuras explicitadas | REV-006, REV-008–009, REV-016 | [Eco/17](../17-Contratos.md) e ECO-DP-01/03/04/05 distinguem as autoridades e registram quem ainda precisa decidir o emissor interoperável do principal, o owner operacional, os modos do provider, o canal entre cliente local e executor remoto, a toolchain, a retenção e o custo. A falha honesta é indisponibilidade. A forma final de implementação e transição de loops permanece em aberto. Esses itens limitam prova futura, enquanto o dono do recurso ainda revalida toda ação e nenhum app entrega seu token ou SQL a outro. |
| Correção parcial | REV-004–005, REV-012, REV-014–015, REV-017–018, REV-020–021, REV-029–030 | A fonte transversal agora é rastreável, mas o acerto de citações e de fronteiras ainda tem lacunas materiais indicadas abaixo. |
| Aberto | REV-026 | Lunet 01 §4 continua a pôr plugins no grupo de não objetivos herdados. O próprio texto aponta SPEC §14 e adiamento proposto em DP-LUN-08. |
| Observação mantida | REV-031–032 | Modelos efetivos registrados em Issues e nesta revisão. O PR #1072, ainda aberto na leitura, declara 1.459 testes. A contagem estática separada e não comparável de atributos da base segue referenciada. |

### Inconsistências devolvidas à coordenação e às frentes

- **REV-004/015/020/021.** Eco/17 e ECO-DP-07 separam catálogo de Products, listing comercial e entitlement, mas X05 funde o consumo comercial pelo jogador com a derivação autorizada pelo Fantasy. Essa derivação exige grant, revisão, direitos e a operação de domínio relevante, sem pressupor compra em loja. Em X04, distinguir o provedor/autorizador de domínio Lunet do titular da pasta, do projeto e dos insumos. LUN-R22 ainda cita Eco/12 e usa «Hub de teste» no aceite da biblioteca de jogos. As decisões duplicadas devem usar a referência ECO-DP comum ou explicitar a pergunta local diferente. O cabeçalho da matriz também diz X01–X08 e contém X09.
- **REV-005/012.** Eco/17 lista viva, snapshot e derivada. A [fonte de composição](../../proposals/eco-foundation/07-Composicao.md) enumera também histórica, cópia independente e vínculo bidirecional. O mapeamento de Numa 11 §2.2 precisa apontar à mesma semântica, incluindo seletor contextual. O formato físico do registro permanece futuro. O contrato candidato de origem/direitos passou a ser único em 17, mas o elo de associação e revalidação de evidência a mudanças de revisão, fonte ou grant segue insuficiente para E-14.
- **REV-014.** Fontes externas novas foram acrescentadas em Hub, Numa e Fantasy com limites explícitos. Hub 00 ainda rotula fatos como terceira mão. Mai 07 §3 ainda usa o relatório histórico de investigação como origem de algumas lacunas. As afirmações sobre efeitos atuais que dependerem exclusivamente dessa investigação precisam de fonte primária, ou de rótulo de hipótese, para revisão sem o material de apoio.
- **REV-017/018.** HUB-R18 pede resumo de sync com revisão, origem e idade. A matriz de Eco/17 ainda carece de produtor, consumidor e operação de resumo. A sequência lógica de convite em 17 não indica como o destinatário retoma a operação depois de instalar o produto, valida identidade novamente e recebe negativa por expiração/revogação. Faltam elos rastreáveis Hub/convite/produto Fantasy na matriz.
- **REV-029/030.** Os caminhos do Numa estão funcionalmente distintos. A entrada Eco ainda usa «Dossiê de estudos 00–11» sem o qualificador de pacote Eco. A referência à automação plena está inequívoca onde o arquivo é ligado pelo nome, mas as referências soltas restantes devem distinguir a outra ADD-0035.
- **Mensagens Mai/Lunet.** J10/MAI-R58 e Lunet R43–R49 descrevem a mesma jornada futura de duas vias, incluindo grant de sessão visual, portabilidade de artefato, capturas reais periódicas ou por evento, modelo visual, custo, isolamento, revogação e ausência explícita. O campo «Hoje» da jornada Mai e a tabela Mai 07 §4.2 ainda dizem que o dossiê Lunet precisa registrar criação/entrega e que capabilities não são enumeradas. A lacuna real é a disponibilidade executável da superfície já especificada.
- **E-14, anexo e invalidação.** X09 adiciona `evidence.attach`, que exige permissão para a revisão de destino e não implica publicar. Nova revisão ou mudança de restrição deve tornar explícita a obsolescência da evidência ligada à revisão anterior e bloquear reuso indevido. O domínio que revisa e publica decide a autorização separadamente, preservando a evidência histórica.

### Efeito das correções nas jornadas

- **E-13.** X01–X05 e X07–X08 já permitem ao leitor narrar todo o percurso, incluindo os dois passos anteriormente sem sustentação. A Mai pode solicitar grant de referência Numa mantendo a autoridade do vault, e a revogação impede usos futuros sob a política do dono com marca no derivado. Permanecem parciais o tratamento de cópias sob revogação, a passagem técnica pelo executor, o convite após instalação, a distinção entre derivação Fantasy e direito comercial e as decisões de modalidade. A leitura não dá evidência suficiente para classificar a jornada completa como sustentada sem inferências materiais.
- **E-14.** Resource comum, BuildRecord e derivação com proveniência dão um caminho contratual para correlacionar origem. X09 sustenta logicamente a anexação a uma revisão e preserva o ato de publicar separado. Para a auditoria ponta a ponta, a inclusão do relatório no fluxo Lunet e a invalidação/revisão por mudanças no ledger ainda exigem condição explícita no domínio. O relatório, os direitos e a revisão não podem ser inferidos a partir de similaridade nem de um chat.
- **Mensagens Eco.** A pergunta seguida do curso Numa resolve a experiência esperada pela combinação de NUM-R25–R31 e X02/X03/X06. A operação Lunet e a avaliação visual têm requisitos de destino em MAI-R58 e LUN-R49. A continuidade descreve um histórico referenciado e a preservação de autor/audiência, com acesso conversacional, autorização de recursos e divulgação ao provedor verificadas separadamente. O histórico e a tarefa compartilham referências, e as falhas de entrega não são falhas de domínio. O desenho lógico permite descrever o comportamento e as recusas enquanto owner do serviço, transporte, paridade e provas ficam explícitos como escolhas ou validações futuras.

**Conclusão desse SHA.** Os cinco dossiês permitem reconstruir produto e fronteiras com lacunas. A composição transversal passou de lacunas desconexas a contratos candidatos com pontos de ajuste identificados. Os pontos materiais acima retornam aos autores antes da nova passagem de revisão. Esta avaliação documenta o que se sustenta no candidato e preserva a separação entre reconstruibilidade, integração e prova técnica.
