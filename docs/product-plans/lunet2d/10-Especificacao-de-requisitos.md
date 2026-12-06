# 10 — Especificação: requisitos LUN-R*

Cada requisito tem ID, fonte, comportamento normal e de falha, dependências, aceite, método de prova (A headless/roteirizado, B servidor/processo real, C IA real/uso real, D humano/aparelho) e estado. **D nunca é alegado**: quando o requisito toca aparelho, o nível D vira item de `known_issues` (ADD-0035), não pendência humana. Estado usa a legenda de [00](00-Indice.md): "existe" = [main]; "declarado" = [teste-declarado]; "novo" = [lacuna]. Todos os requisitos nascem **[candidata]** (proposta deste dossiê) até aprovação; os aceites LUN-E01..E08 vêm de [14](../../eco/14-Lunet.md). Este documento **não** substitui o ROADMAP do produto: apenas propõe IDs (prefixo `LUN-R`) para sua eventual incorporação (ver [12](12-Roadmap-mandato-e-gates.md)).

## 1. Matriz de cobertura LUN-E → LUN-R
| Aceite (14) | Requisitos |
|---|---|
| LUN-E01 abrir projeto existente, fontes e recursos autorizados, histórico e conflitos | R01, R02, R03, R35, R38 |
| LUN-E02 criar por código, Studio opcional, testar, depurar, executar | R04–R09, R37 |
| LUN-E03 adquirir/importar asset com licença, hash e dependências; falha não corrompe | R10–R15 |
| LUN-E04 build verificável e publicação controlada | R16–R21 |
| LUN-E05 jogador instala/atualiza/executa sem IDE, saves compatíveis | R22–R27 |
| LUN-E06 Mai descobre e opera Lunet por capabilities autorizadas | R28–R31 |
| LUN-E07 Fantasy consulta regras/fontes/assets autorizados | R32 |
| LUN-E08 catálogo draft/submitted/rejected/published/withdrawn, moderação e direitos | R33, R34, R14, R15 |
| Transversais (NN-003/023, segurança, identidade, desempenho, migração) | R35–R42 |
| Mensagens Eco e resultado interoperável (ECO-2, #1101 REV-007; [13](13-Mensagens-Eco-e-capabilities.md)) | R43–R48 |

## 2. IDE e projetos (LUN-E01, LUN-E02)
| ID | Requisito (normal / falha) | Fonte | Dependências | Aceite | Prova | Estado |
|---|---|---|---|---|---|---|
| LUN-R01 | Abrir projeto existente em pasta comum/SAF/ZIP/Git, preservando GameId e fontes; **falha:** manifesto inválido, caminho ambíguo, link, conflito de nome → não sobrescreve, mensagem acionável | E01; SPEC §5 | R38 | projeto de modelo e projeto antigo abrem; ZIP malicioso recusado | A | existe; declarado (importer, DirectProjectFolder); aparelho não testado |
| LUN-R02 | Histórico e revisões do projeto (commits, snapshots) e **conflitos** na colaboração/sincronização preservam versões divergentes | E01; 17 Sync | R35 | dois aparelhos editam o mesmo arquivo → ambas versões acessíveis, nenhuma perde | A (fake sync), B | Git local existe; conflitos de colaboração: novo |
| LUN-R03 | Recursos autorizados: acessar só projeto/pasta concedidos; **falha:** sem permissão SAF → estado "sem acesso", sem crash | E01; NN-016 | — | pasta revogada → UI recuperável | A | parcial |
| LUN-R04 | Criar jogo por código a partir de template, compilar (Roslyn) com diagnósticos; **falha:** erro de compilação mostra problemas navegáveis | E02; SPEC §9 | — | template compila e roda no Preview headless | A | existe; declarado |
| LUN-R05 | **Depurar:** pausar, inspecionar variáveis, passo a passo; breakpoints no código de usuário | E02; SPEC §29 "Inspect variables" | R04, R07 | breakpoint pausa execução do jogo em teste; variáveis legíveis | A (host de teste), B | novo (nenhum "breakpoint" em `src/`) |
| LUN-R06 | **Testes do projeto do usuário:** descobrir/rodar `Tests/` do jogo, mostrar resultados | E02 ("testar") | R04 | projeto com teste falho e passante: ambos reportados | A | novo (`PlayableRevision.IsSource` exclui `Tests/`) |
| LUN-R07 | Executar/preview do jogo isolado em processo separado; falha do jogo não derruba a IDE | E02 | — | jogo que lança exceção → IDE segue; diagnóstico | A, B (emulador no CI não é aparelho) | existe; crash LUNET-536 aberto |
| LUN-R08 | Profiling integrado (frame time, draw calls, memória, GC) | 14 "testes/profiling"; SPEC §23 | R07 | profiler mostra métricas de jogo de teste | A | parcial (PerformanceView) |
| LUN-R09 | **Studios opcionais Source↔Visual** sem esconder lógica: todo recurso visual tem fonte/arquivo de dados aberto; alterar um reflete no outro; **falha:** arquivo ilegível/corrompido preserva original | E02; ADR 0007; SPEC §13 | — | round-trip Studio↔arquivo preserva bytes semânticos | A | existe; declarado (Studios) |

## 3. Assets (LUN-E03)
| ID | Requisito | Fonte | Dep. | Aceite | Prova | Estado |
|---|---|---|---|---|---|---|
| LUN-R10 | Biblioteca local versionada (imutável, hash SHA-256, licença/atribuição/tags) e importação por **cópia** em projeto autorizado; prévia de conflitos e rollback | E03 | — | importar e reverter deixa projeto idêntico; hash inválido rejeitado | A | existe; declarado (26 testes) |
| LUN-R11 | **Aquisição** de asset na Asset Store (descoberta, filtros, prévia, aquisição, instalação) com entitlement; **falha:** sem rede/sem direito/preço desconhecido → estado claro, nada instalado | E03; 14 | R13, R25, Catalog/Blob/Identity (17) | asset gratuito e licenciado instala em projeto autorizado; sem direito → recusado | A (catálogo fake), B (servidor) | novo |
| LUN-R12 | **Dependências e compatibilidade** de asset (outros assets, versão mínima de framework/runtime, plataforma); resolução determinística e erro explícito | E03 | R11 | dependência ausente/ciclo/incompatível → bloqueia com lista | A | novo |
| LUN-R13 | **Licença estruturada** com direito de redistribuição embutida, atribuição, copyleft e validade; vocabulário versionado | E03; E08 | R10 | licença desconhecida marcada; ledger usa estes campos | A | novo (`License` é texto livre ≤120) |
| LUN-R14 | **Ledger de proveniência** por build/release: asset, versão, hash, licença, origem, aviso exigido | E03/E04/E08; pedido "jogos como produtos" | R13, R16 | build de jogo com 3 assets produz ledger exato; asset removido some | A | novo |
| LUN-R15 | **Notices de terceiros** (assets + runtime) empacotados no jogo; build recusa quando exigido e ausente | E08; ref. Unity 1.2.a | R14 | APK contém `THIRD-PARTY` completo | A | novo |

## 4. Build, assinatura e publicação (LUN-E04)
| ID | Requisito | Fonte | Dep. | Aceite | Prova | Estado |
|---|---|---|---|---|---|---|
| LUN-R16 | Build offline de APK sem conta/rede (já existente) com identificação de toolchain, **BuildRecord** persistido (hash, revisão-fonte, toolchain, diagnósticos, signer) | E04 | R04 | build duas vezes do mesmo projeto: registro idêntico (quando reprodutível) | A | APK existe; BuildRecord novo |
| LUN-R17 | **Assinatura do criador:** gerar, importar, **exportar/fazer backup** e verificar a chave; aviso de perda; **falha:** chave ausente → impede atualização com mesma identidade, orienta restauração | E04; SPEC §19; DP-LUN-06 | — | restaurar backup permite assinar update compatível (APK de teste, verificar fingerprint) | A (signer fake) | parcial: Keystore sem backup |
| LUN-R18 | **AAB** e fallback de build avançado (cloud opcional, token do usuário) | E04; SPEC §18; ADR 0010 | R16 | pacote avançado produzido e verificado | B | novo/parcial |
| LUN-R19 | **Verificação do artefato** (hash + assinatura + fingerprint) por quem instala; artefato não é confiável por padrão | E04; 14 | R16, R17 | APK adulterado recusado | A | novo |
| LUN-R20 | **Publicação controlada:** criar Listing (metadados SPEC §21 + ledger), enviar, acompanhar estado; **falha:** metadados/ledger incompletos bloqueiam o envio | E04/E08 | R14, R33 | envio com ledger pendente rejeitado localmente | A, B | novo |
| LUN-R21 | **Identidade de jogo/publicador** (GameId, PackageId imutável após publicação, DeveloperId) | SPEC §21 | R01 | alterar PackageId após publicar é bloqueado | A | parcial (GameId, PackageId) |

## 5. Jogador, launcher, saves e entitlements (LUN-E05)
| ID | Requisito | Fonte | Dep. | Aceite | Prova | Estado |
|---|---|---|---|---|---|---|
| LUN-R22 | **Biblioteca do jogador** (comprados/gratuitos/instalados/atualizáveis) sem exigir IDE; estado real (sem rede = indicado) | E05; domínio Lunet; catálogo/listing e entitlement conforme 17 | R35 | Lunet Hub lista jogos e estado de acesso/instalação; offline mostra instalados e indica frescor/indisponibilidade | A | novo |
| LUN-R23 | **Download verificado, retomável e instalação** (APK por `PackageInstaller`, consentimento do sistema); **falha:** hash/assinatura divergentes, espaço, cancelamento → nada instalado, estado preservado | E05; DP-LUN-05 | R19, R22 | falhas injetadas deixam estado anterior | A (fake installer), B (emulador) | novo |
| LUN-R24 | **Atualização** preservando saves compatíveis; mostra o que mudou; **falha:** update incompatível mantém versão atual | E05 | R23, R27 | update compatível mantém saves; incompatível não apaga | A | novo |
| LUN-R25 | **Entitlements:** uma autoridade de catálogo/entitlement a definir em ECO-DP-07; consulta e cache offline conforme política futura; sem DRM no asset; assinatura expirada nunca bloqueia projetos | E05; SPEC §20; 17 §ECO-DP-07; DP-LUN-10 (referência à mesma pergunta) | Identity (17) para autenticação da conta, sem presumir autoridade comercial | jogo pago só instala com direito válido segundo a autoridade decidida; projetos próprios abrem sempre | A, B | novo |
| LUN-R26 | **Execução** do jogo instalado (Launcher abre; sem IDE); `package.open` explícito | E05; permissions.json | R23 | abrir jogo instalado via launcher | A (fake), B (emulador) | novo |
| LUN-R27 | **Saves:** contrato de saves do jogo com schema/revisão e opção de sync; incompatibilidade preserva cópia | E05; 14 "saves sincronizam se contrato do jogo permitir" | Sync (17) | schema novo sem migração não sobrescreve; sync resolve conflito preservando ambos | A, B | parcial (`ISaveStore` K/V) |

## 6. Mai, agentes e Fantasy (LUN-E06, LUN-E07)
| ID | Requisito | Fonte | Dep. | Aceite | Prova | Estado |
|---|---|---|---|---|---|---|
| LUN-R28 | Capabilities de projeto/código (`lunet.project.*`) com contrato NN-006, versão, erros, permissões e Context por projeto | E06; 17; NN-006 | Host API v1 | Mai de teste descobre, é recusada sem grant, e executa com grant | A, B | Host existe; capabilities novas |
| LUN-R29 | Capabilities de build/teste/execução (`lunet.build.*`, `lunet.test.run`, `lunet.run.headless`) com cancelamento e diagnósticos | E06 | R04, R06, R16 | agente compila e recebe diagnósticos; cancelar interrompe | A, B | novo |
| LUN-R30 | Capabilities de assets (`lunet.assets.*`) verificam separadamente entitlement comercial quando exigido, licença/direitos, grant por projeto e finalidade/escopo | E06; E03; 17 | R11, R14 | agente importa asset autorizado; derivação privada/custom não implica compra ou publicação; não autorizado recusado | A | novo |
| LUN-R31 | **Executor indisponível = dado, não gambiarra:** devolve `UNAVAILABLE`, sem biblioteca alternativa que maquie resultado; proveniência por chamada | E06; DP-LUN-09 | R28 | desligar executor produz erro claro e progresso preservado | A, B | novo |
| LUN-R32 | **Fantasy** consulta código, regras, dados e assets **autorizados**; segredos do mestre não entram; derivação sem conversor fixo | E07; FAN-E05 | R28, R30 | Fantasy de teste lê projeto concedido e propõe ruleset | A, B, C | novo |

## 7. Catálogo e moderação (LUN-E08)
| ID | Requisito | Fonte | Dep. | Aceite | Prova | Estado |
|---|---|---|---|---|---|---|
| LUN-R33 | **Estados** do catálogo draft/submitted/rejected/published/withdrawn com versões; rejeição com motivo; reenvio idêntico recusado; `withdrawn` preserva histórico | E08; ref. Unity 2.1.h | R20 | máquina de estados completa, transições inválidas bloqueadas | A | novo |
| LUN-R34 | **Moderação e direitos claros:** política de conteúdo, denúncia, retirada, apelação, motivo e evidência; moderador audita | E08; DP-LUN-12 | R33 | caso aberto → decisão registrada com trilha | A, B | novo |

## 8. Transversais
| ID | Requisito | Fonte | Aceite | Prova | Estado |
|---|---|---|---|---|---|
| LUN-R35 | **Standalone:** criar, programar, compilar, executar e gerar APK sem Hub, sem conta e sem rede (NN-003/023); recursos de rede degradam com estado explícito | NN-003/023; ADD-0038 | suíte completa de UJ-C1/UJ-C7 rodando com Hub e rede desligados | A, B | existe parcial; teste dedicado: novo |
| LUN-R36 | **Fronteira de dependências:** Lunet não referencia Urbe/Numa/Mai/Fantasy/Hub; `ArchitectureTests` ampliado | NN-002/007 | teste de arquitetura falha ao adicionar referência proibida | A | existe parcial |
| LUN-R37 | Plugins/código de terceiros: **não implementar** até DP-LUN-08; teste de arquitetura fiscaliza ausência | DP-LUN-08 | sem `Lunet.PluginHost` até decisão | A | existe (ausência) |
| LUN-R38 | Acessibilidade: alvos ≥48 dp, contraste AA, teclado físico, semântica para leitor de tela no editor e no teclado | design v2; ADD-0037 | `AccessibilityAuditTests` ampliado; TalkBack não alegado | A; D não alegado (known_issues) | parcial |
| LUN-R39 | Segredos nativos (Keystore) para tokens Git/cloud/IA; nunca em texto simples/handoff/log | NN-016; ADR 0010 risco 3 | tokens no Keystore; log sem segredos | A | parcial (IA no Keystore, Git em arquivo) |
| LUN-R40 | Migração e compatibilidade: projetos e bibliotecas existentes abrem sem reescrita; migração com backup/dry-run/rollback | NN-005/013; 18 | versões antigas do manifesto/biblioteca carregam; migração reversível | A | parcial |
| LUN-R41 | Identidade pública × técnica: renomear exibição para Lunet Hub **sem** alterar `io.lunet.studio`, `lunet2d`, tags, assinatura | ADD-0038; 18; DP-LUN-01 | atualizar de versão anterior mantém instalação e dados | A, B | novo |
| LUN-R42 | Desempenho e orçamentos: partida a frio, digitação, frame time e tamanho com limites explícitos; limites inevitáveis explicados e no máximo possível | ADD-0033; SPEC §23 | medições registradas em CI com limites | A, B | parcial (LUNET-535 aberto) |

## 9. Mensagens, criação por capability e artefatos (direção aprovada; contrato comum em 17)
| ID | Requisito | Fonte | Aceite | Prova | Estado |
|---|---|---|---|---|---|
| LUN-R43 | Mensagens nativa para humanos/agentes/grupos dentro do Lunet Hub; conta Eco/sessão autorizada não exige abrir Mai, instalar Mai nem criar organização | #1095 comentário 7445443416; [13](13-Mensagens-Eco-e-capabilities.md) | pessoa inicia conversa contextual no Lunet; sem sessão mostra entrada/estado; sem Mai permanece funcional | A/B | lacuna (IA atual fica na IDE) |
| LUN-R44 | Separar envio de mensagem, estado de execução/Job e entrega/ACK; progresso, erro, custo/modelo quando fornecidos e cancelamento refletem fonte real | 17-Contratos; [13](13-Mensagens-Eco-e-capabilities.md) | teste de reconexão/retry não duplica conversa nem declara missão concluída antes do resultado | A/B | lacuna |
| LUN-R45 | Capability `lunet.project.create` cria estrutura autorizada em destino selecionável sem path arbitrário, com identidade do solicitante e autoria rastreável; ownership de organização não inferido | #1101 REV-007; NN-001/006/016; 17 | recusa sem grant/destino permitido; falha atômica sem pasta parcial; autor/dono visíveis | A/B | lacuna; superfície lógica candidata |
| LUN-R46 | Capabilities de projeto/build/teste declaram versões, audience/contexto, revisão base, entradas, erros, cancelamento e permissões; `lunet.project.read` expõe a árvore autorizada; `lunet.build.record.read` é a leitura própria de BuildRecord/proveniência | #1101 REV-007; 17 | discovery descreve cada capacidade; leituras do projeto e registro respeitam seus ResourceRefs, revisões e grants | A/B | lacuna; contrato ainda não publicado |
| LUN-R47 | Saída de build retorna Blob/ResourceRef com hash/tipo/tamanho, revisão de fonte, toolchain, target, status de assinatura/verificação e provenance/direitos; completa/recuperável após processo encerrar | 14 LUN-E04/E06; #1101 REV-007; 17 | build produz APK e registro referenciados que outro cliente autorizado baixa/verifica; incompleto não é sucesso | A/B/C | lacuna; não foi executado nesta missão |
| LUN-R48 | Revisão de execução mostra diff, teste/diagnóstico, capturas reais e artefatos persistidos; autoria/direitos são atribuídos e ações irreversíveis exigem autorização própria | ADD-0038; #1095; [13](13-Mensagens-Eco-e-capabilities.md) | revisão do projeto diferencia captura real de preview estático; publicação não é herdada do grant de build | B/C | lacuna |
| LUN-R49 | Operação visual de IDE/Studios por agente usa capability gráfica genérica, consentimento explícito da sessão e limites de ação; checkpoint por intervalo/evento captura tela real para inspeção visual autorizada | #1099 comentário 7445218081; #1098 comentário 7445218454; [13](13-Mensagens-Eco-e-capabilities.md) | sessão gráfica consentida com ferramenta visual produz checkpoints observáveis; sem sessão, autorização ou modelo visual disponível, declarar bloqueio/UNAVAILABLE e não fingir observação | B/C; Android, emulador e desktop identificados separadamente | lacuna; não testado |

## 10. Critérios de plataforma para R43–R49
Executar cada aceitação em Android, desktop suportado e standalone/local-first separadamente. Na matriz, registrar host real, provider de storage, capabilities disponíveis, diferenças de toolchain/target e estado visual. A ausência de Mensagens ou executor remoto não bloqueia criação/edição/build local suportados. Não extrapolar uma prova Android para desktop; não alegar screenshots, APK, teste, IA real, paridade, DEVICE ou CI sem identificador de run/artefato e revisão SHA correspondente. Referências de UX e estados estão em [04 §7](04-UX-acessibilidade-e-jornadas.md#7-mensagens-como-superfície-nativa) e a sequência em [13](13-Mensagens-Eco-e-capabilities.md).

## 11. Riscos de especificação (consolidados)
Estado dos requisitos acima é **[candidata]**; R11–R15 e R20–R27 dependem de Identity/Catalog/Blob/Sync (17), ainda sem implementação (T2). R17 e R19 envolvem chave de assinatura (classe `extreme`, só o proprietário decide). R25 depende de DP-LUN-07/10. Nada disto autoriza código (G2 por fatia, [12](12-Roadmap-mandato-e-gates.md)).
