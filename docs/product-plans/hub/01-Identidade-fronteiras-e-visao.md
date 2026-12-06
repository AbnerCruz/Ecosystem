# 01 — Identidade, fronteiras e visão do produto concluído

## 1. Propósito
**FATO normativo:** "Hub é o aplicativo de acesso ao Eco" ([ADD-0038](../../governance/addenda/ADD-0038-fundacao-eco.md)); "aplicativo de acesso, não o backend nem uma dependência obrigatória de execução dos produtos. Público: usuário final" ([12-Hub](../../eco/12-Hub.md)). **FATO de registro:** `ecosystem.json:79` ainda descreve o `hub` como "Control Plane, Host geral, Registry e Launcher do ecossistema (MANIFEST §5.3)" — contradição tratada em [07](07-Confronto-e-decisoes.md) (DP-01).

**Proposta de enunciado (candidata):** o Hub do Eco é o lugar onde uma pessoa entra no Eco uma vez, vê os produtos que tem (Numa, Lunet, Mai, Fantasy), instala, atualiza e abre cada um com versão e compatibilidade reais, cuida de conta, dispositivos e armazenamento, e responde a convites e pendências de sincronização. Não guarda o trabalho dos produtos, não é o servidor, não é painel de desenvolvimento.

## 2. Não objetivos
1. Não é backend, IdP nem armazenamento: "Hub não é o backend" ([06 proposta](../../proposals/eco-foundation/06-Plataforma-dados-sync.md): "Hub é cliente igual aos demais; não proxy obrigatório").
2. Não é monólito que incorpora produtos (NN-002); abre produtos nativos e deep links autorizados.
3. Não mostra CI, PR, decisões, branches, logs de desenvolvimento na navegação do usuário ([12-Hub](../../eco/12-Hub.md), [proposals/05](../../proposals/eco-foundation/05-Hub.md)).
4. Não é dependência de funcionamento nem de distribuição dos produtos (NN-003, NN-023, ADD-0038).
5. Não é a loja de assets nem de jogos do Lunet (ver §4).
6. Não decide estágio (alfa/beta/estável) nem chave de produção: pertencem ao proprietário (ADD-0034; classe `extreme`, ADD-0035).

## 3. Visão do produto concluído (candidata, proposta)
Pessoa abre o Hub (Android e desktop). Primeira vez: entra por navegador/fluxo nativo seguro (OIDC com PKCE, RFC 8252/9700, candidatos em [18](../../eco/18-Transicao.md)); sem rede, vê o catálogo em cache sinalizado e os apps locais. A **Biblioteca** lista cada produto com um dos estados `desconhecido, não instalado, instalável, baixando, verificando, aguardando SO, instalado, atualização disponível, incompatível, falha`. **Descoberta** mostra detalhes, versão, requisitos e notas. **Conta** mostra perfil, dispositivos, sessões, armazenamento e privacidade, com revogação, exportação e exclusão. **Atividade** reúne convites, downloads e sincronização com conflitos. O cartão Mai distingue a instalação/versão do cliente local (por exemplo, cliente Android) da conexão a uma instância Mai autorizada: mostra origem, compatibilidade de protocolo e estado de pareamento/conexão. O Hub não provisiona, atualiza, administra nem torna disponível essa instância. Abrir o cliente local nunca exige Hub depois de instalado. Se o Hub estiver ausente, produtos locais continuam no seu domínio essencial; instalação/atualização seguem canal independente quando existente — ver [05](05-Dominio-arquitetura-dados-e-integracoes.md) §6.

Critério de "concluído": os aceites HUB-11..15 de 12-Hub individualizados em [08](08-Requisitos-testes-e-evidencias.md) com prova nível A–D. Nada disso existe hoje (ver [02](02-Auditoria-interna-por-subsistema.md)).

## 4. Fronteira obrigatória: Hub do Eco × "Lunet Hub" × Hub atual (legado)

| | **Hub do Eco** (este dossiê) | **Lunet Hub** (casca do produto Lunet) | **Hub atual** (`apps/hub` 0.0.1-dev.21) |
|---|---|---|---|
| Natureza | App de acesso do Eco, nível acima dos produtos | Superfície do produto Lunet: "biblioteca, abrir IDE/projeto, lojas, launcher e conta" ([14-Lunet](../../eco/14-Lunet.md)) | Painel de desenvolvimento Android, leitura do GitHub, instala só o Lunet |
| Público | Usuário final de qualquer produto | Criador e jogador do Lunet | O proprietário/desenvolvedor |
| Itens que lista | **Produtos** do Eco | Projetos, assets (Asset Store), jogos (Game Store), jogos instalados | Componentes do `ecosystem.json`, timeline, releases |
| "Biblioteca" | Apps do Eco | Projetos e jogos | n/a |
| "Launcher" | Abre o app-produto (Lunet incluso) | Instala/atualiza/executa **jogos**; saves | Instala APK do Lunet |
| "Catálogo" | Versões de produtos | Listings de assets/jogos, moderação | Releases GitHub |
| Conta | Conta Eco única (identidade) | Consome a conta Eco; entitlements de assets/jogos são do Lunet | Não existe |

**INFERÊNCIA consolidada (candidata):** são dois níveis com o mesmo vocabulário (biblioteca/loja/launcher). Regra proposta: **o Hub do Eco nunca lista, instala nem executa jogos ou assets**; ele abre o Lunet e o Lunet Hub assume. O Lunet Hub **não** reimplementa conta, instalação do próprio app Lunet nem atualização do Lunet: usa a conta Eco e é instalado/atualizado pelo Hub do Eco **ou** pelo canal independente. O launcher de jogos e a loja são do domínio Lunet, com autoridade própria de catálogo e licença ([14-Lunet](../../eco/14-Lunet.md), domínio Entitlement/Listing). Pontos que os documentos **não** resolvem e ficam como **decisão pendente proposta DP-03** ([07](07-Confronto-e-decisoes.md)): quem possui conta/entitlements/pagamento entre os dois; se o jogador pode instalar jogo pelo Hub do Eco; se o Lunet Hub é binário separado ("decisão técnica futura", 14-Lunet).

Efeito prático para o requisito: HUB-02 diz "Lunet (abre Lunet Hub)". Interpretação adotada: um cartão "Lunet" na Biblioteca com ação **Abrir** que entrega o controle ao Lunet Hub; nenhuma loja de jogos aparece no Hub do Eco ([08](08-Requisitos-testes-e-evidencias.md), HUB-R03/HUB-R30).

## 5. Glossário
- **Eco**: identidade do ecossistema (ADD-0038). **Ecosystem**: nome técnico histórico do repositório/registro; não renomear IDs, tags, pacotes ou paths ([18](../../eco/18-Transicao.md)).
- **Produto**: app instalável do Eco; identidades técnicas históricas em [18](../../eco/18-Transicao.md): Numa→`urbe`, Lunet→`lunet2d`, cliente Mai→`institution`, Fantasy→`tabletop-rpg`, Hub→`hub`. `numa-dinamico` é um caminho de estudo/artefato legado, não um segundo produto instalável inferido pelo Hub. O pacote Android observado para o cliente Urbe C# é `app.urbe.csharp` (`apps/urbe/csharp/src/Urbe.Android/Urbe.Android.csproj:55`); nenhum desses IDs autoriza renomear pacote, tag ou assinatura.
- **Hub atual / Hub-dev**: `apps/hub` em 0.0.1-dev.21, evidência histórica.
- **Serviço Eco**: capacidades de servidor (identidade, catálogo, blob, sync, convites) de [17-Contratos](../../eco/17-Contratos.md). Distinto do app Hub.
- **Catálogo**: lista de produtos/versões/artefatos; autoridade desejada = catálogo assinado (17), hoje = releases do GitHub.
- **Superfície administrativa**: administração de servidor, "superfície separada" (12-Hub).

## 6. Mapa de autoridade por conceito (NN-001) — proposta
| Conceito | Autoridade proposta | Cópias/projeções do Hub |
|---|---|---|
| Conta, dispositivo, sessão | Identidade Eco (serviço) | cache local mínimo |
| Catálogo de produtos, versões, artefatos | Catálogo assinado (a definir; DP-04); hoje `ecosystem.json` + Releases | cache com idade |
| Instalação (pacote presente, versão) | Sistema operacional (PackageManager) | estado da biblioteca (projeção) |
| Aprovação de identidade/cert de produto | Hoje: `decisions.json` (DEC-0032); proposta: catálogo assinado + pin | `hub-android-products.json` (candidato) |
| Conteúdo dos produtos | Cada produto | nada |
| Convite | Domínio que concede acesso | notificação |
| Estado de sync | Domínio e réplicas | contador/pendência |
| Registro técnico de desenvolvimento | GitHub, portal, governança | nada na UX de usuário |
| Mensagens, conversas, participantes e histórico | **[lacuna normativa]** autoridade única a definir no contrato transversal; Hub só cliente/projeção se vier a expor essas mensagens | nenhuma cópia divergente; sem transcrição paralela |
| Agentes, execução e capacidades | runtimes/capabilities autorizados por domínio; Mai organiza pessoas, equipes, missões, recursos, autoridade e orçamento | Hub não executa, não concede acesso e não é proxy obrigatório |

Cache, notificação e estado de tela **não** são autoridades; revalidar a operação ([12-Hub](../../eco/12-Hub.md)).

## 7. Mensagens Eco e continuidade — fronteira do Hub

**Direção aprovada pelo proprietário** ([mandato #1095, comentário 7445443416](https://github.com/AbnerCruz/Ecosystem/issues/1095#issuecomment-7445443416)): Numa e Lunet devem oferecer superfícies nativas de Mensagens com pessoas, agentes e grupos. A identidade Eco e uma sessão autorizada bastam para iniciar o uso permitido; não se exige abrir/instalar a Mai nem criar uma organização. Mai especializa-se em organização e controle, mas não é backend obrigatório. A direção exige autoridade e visibilidade únicas para conversas, participantes distinguíveis, contexto com escopo mínimo, grants por domínio, revogação, estados de entrega/sincronização/falha e continuidade autorizada entre produtos. SSO autentica; cada domínio autoriza separadamente. Estar na conta ou numa conversa não dá acesso universal, orçamento ilimitado nem permissão de execução.

**Consequência para o Hub:** não é dono de Mensagens, de histórico de conversa, memória de agente, execução ou decisão de grant; não instala nem abre Mai como condição para Numa/Lunet usarem as capacidades já autorizadas. O Hub pode, depois de pesquisa e contrato aprovados, apresentar descoberta de conversas/convites e estado de continuidade como cliente fino. Até essa definição, não propõe uma nova caixa de entrada nem espelha conteúdo. Se abrir uma conversa em outro produto, o destino recebe apenas uma referência opaca autorizada; a sessão é obtida pelo fluxo nativo e cada produto revalida sua audience, domínio e grants. Sem serviço ou rede, o Hub informa indisponibilidade e não retém mensagens como autoridade.

Jornada mínima: a pessoa recebe ou inicia uma conversa no Numa/Lunet sem conhecer Mai; muda para outro produto que oferece o mesmo contrato de conversa; vê histórico, referências e trabalho somente se sua identidade e permissões ainda autorizarem; pode continuar localmente o trabalho essencial do produto quando Hub, Mai, mensageria ou rede estiver indisponível. O Hub não adiciona etapa obrigatória a essa jornada.

## 8. Mandato resumido
G0 deste produto: direção clara (DEC-0072, ADD-0038 [main]); escopo e critérios de sucesso em [08](08-Requisitos-testes-e-evidencias.md)/[09](09-Roadmap-mandato-e-gates.md) [candidata]. Faltam decisões do proprietário para fechar G0 integral (DP-01..DP-08).
