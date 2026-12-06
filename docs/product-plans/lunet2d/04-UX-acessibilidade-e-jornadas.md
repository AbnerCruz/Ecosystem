# 04 — UX, acessibilidade e jornadas

Fontes: [14](../../eco/14-Lunet.md), [12 Hub](../../eco/12-Hub.md), SPEC §11 (IDE mobile) e §29 (fluxos de aceite), [design global v2](../../design/linguagem-visual.md) (ADD-0037: papéis semânticos, estados, acessibilidade e adaptação; **não** uma paleta obrigatória), código do cliente [main]. A UX do Lunet **preserva a identidade própria** (casca Avalonia, ADR 0013); não copia Numa nem o Hub.

## 1. Princípios
1. **Celular primeiro, não desktop espremido** (SPEC §11): landscape prioritário, portrait utilizável; alvos de toque ≥48 dp (`AccessibilityAuditTests` [teste-declarado], breadcrumbs 48 dp conforme LUNET-542 [main]).
2. **Offline primeiro:** tudo do criador funciona sem rede/conta (NN-003/023); rede só para loja, sync, colaboração (ADD-0038). A UI **mostra o estado real** (indisponível/sem rede), nunca simulado (12-Hub HUB-02).
3. **Código é a autoridade; Studio acelera sem esconder lógica** (ADR 0007).
4. **Nada do usuário se perde:** gravação verificada, diário de recuperação, perda silenciosa é defeito (auditoria 26/11 E-13 corrigiu perda ao sair de Studio, `StudioLeaveSavesTests` [teste-declarado]).
5. **Direitos e confiança visíveis** na hora da escolha (licença, publicador, versão, compatibilidade, verificação), não só no fim.

## 2. Jornadas do criador (UJ-C)
| ID | Jornada | Estado hoje | Falhas a tratar (UX) |
|---|---|---|---|
| UJ-C1 | Instalar, abrir offline, criar projeto de modelo, programar, executar no Preview | **[main]** casca, templates, Roslyn, Preview isolado; SPEC §29 "Principal" | Preview crashando (LUNET-536 aberto); partida a frio lenta |
| UJ-C2 | Abrir projeto existente (pasta/SAF/ZIP/Git) com histórico | **[main]** pasta, ZIP, SAF, Git (clone/commit) | conflito de nome (cópia com sufixo), manifesto inválido, árvore divergente na migração |
| UJ-C3 | Escrever C# com teclado próprio, atalhos, sugestões | **[main]** `LunetKeyboard` | acentos/latência/TalkBack **[não testado]**; teclado físico deve prevalecer |
| UJ-C4 | Usar Studio (sprite, tile, som, dados…) e voltar ao código | **[main]** domínio+telas | telas curtas (<760 px): painel "espiada" **[candidata]** #1089; gesto de pinça sobre desenho **[candidata]** #1072 |
| UJ-C5 | Depurar (variáveis, passo, breakpoints) | **[lacuna]** só console/problemas/inspector | requisito LUN-R05 |
| UJ-C6 | Rodar testes e perfil | parcial: Profiler/PerformanceView; testes de usuário **[lacuna]** | LUN-R06/R08 |
| UJ-C7 | Gerar APK offline, instalar e jogar o próprio jogo | **[main]** `OfflineGameApkBuilder`+signer; gate em aparelho **[não testado]** | assinatura perdida ao reinstalar o Lunet; instalação desconhecida bloqueada; espaço |
| UJ-C8 | Adquirir asset (Asset Store) e instalar em projeto autorizado | **[lacuna]** (só biblioteca local) | licença incompatível, conflito de arquivo (prévia), hash divergente, dependência ausente; falha **não corrompe** (LUN-E03) |
| UJ-C9 | Publicar jogo (rascunho → submissão → rejeição/publicação/retirada) | **[lacuna]** | pendência de moderação com mensagem acionável; repetir envio sem alteração é recusado (referência Unity 2.1.h) |
| UJ-C10 | Pedir a um agente (IA local ou Mai) para criar/alterar algo | **[main]** IA no editor; Mai **[lacuna]** | grants, orçamento, falha de provider, diff com desfazer |
| UJ-C11 | Colaborar/sincronizar projeto entre aparelhos e pessoas | **[lacuna]** | conflito preserva versões (17-Contratos) |
| UJ-C12 | Abrir **Mensagens** dentro do Lunet Hub, falar com pessoa/agente sem abrir Mai, conceder contexto de projeto, pedir criação/alteração, acompanhar execução e revisar diff, testes, capturas e artefatos | **[lacuna]**: IA atual fica na IDE/editor; não prova Mensagens Eco, execução compartilhada ou entrega persistente | offline mantém IDE/projeto; indisponibilidade do agente não bloqueia autoria local; sem contexto/grant a conversa não lê projeto; cancelamento/revogação preserva estado e evidência parcial |
| UJ-C13 | Continuar conversa autorizada iniciada noutro Product ou retomá-la noutro cliente Lunet (Android/desktop) | **[lacuna]**; identidade/histórico/transporte pertencem a contratos Eco ainda a definir | conta Eco autentica, mas não autoriza sozinha; diferença de capabilities/plataforma aparece antes de executar; falha de sync não cria histórico divergente silencioso |

## 3. Jornadas do jogador (UJ-P)
| ID | Jornada | Estado |
|---|---|---|
| UJ-P1 | Abrir Lunet Hub como jogador (sem IDE), ver biblioteca e loja | **[lacuna]** |
| UJ-P2 | Descobrir, ver requisitos/licença/classificação, adquirir (grátis ou conforme modelo comercial decidido depois) | **[lacuna]**; modelo comercial **não decidido** |
| UJ-P3 | Baixar com verificação (hash/assinatura), instalar, abrir | **[lacuna]**; instalação sujeita a consentimento do sistema |
| UJ-P4 | Atualizar jogo preservando saves compatíveis; ver o que mudou | **[lacuna]**; `ISaveStore` não tem schema |
| UJ-P5 | Jogo indisponível/retirado/revogado: mensagem clara, saves preservados | **[lacuna]** |
| UJ-P6 | Offline: jogar instalados, saves locais; sync ao voltar | **[lacuna]** |
| UJ-P7 | Jogador que também cria: alternar para a IDE sem perder biblioteca | **[lacuna]**; decisão H1 |

## 4. Acessibilidade
- Meta: tokens com contraste AA (LUNET-537 D6 `Tokens_TonalSurfacesStepUpAndKeepTextAA` [teste-declarado]); alvos ≥48 dp; navegação por teclado físico (Esc/Back, Ctrl+P etc.); `AccessibilityAuditTests` [teste-declarado].
- **[não testado]** com leitor de tela (TalkBack) no editor customizado e no teclado próprio; risco típico: teclado customizado sem exposição semântica. Registrar em `known_issues` (ADD-0035), nunca como validação humana pendente.
- Requisito do Launcher: jogos publicados declaram acessibilidade/idade (SPEC §21 `AgeMetadata`); a UI do Lunet Hub não impõe a do jogo, só a exibe.
- Movimento reduzido, tamanho de fonte, daltonismo: seguir [linguagem-visual §acessibilidade](../../design/linguagem-visual.md); **[lacuna]** de verificação no Lunet.

## 5. Estados de interface e falhas (comuns a todas as superfícies)
carregando · vazio · offline/indisponível · sem permissão (grant-required) · incompatível (versão de framework/SO) · conflito · verificação falhou (hash/assinatura) · espaço insuficiente · cancelado · parcial (progresso real e retry). Cada estado precisa de texto acionável; o **Console/Problemas** é ferramenta do criador, **não** requisito de UX de usuário (ADD-0038: sem painel de logs de desenvolvimento no Hub).

## 6. Fronteira de UX com o Hub do Eco
O Hub (12) é o **acesso do usuário final ao Eco**: biblioteca de Products, instalação/atualização, conta, convites, downloads, sync. O **Lunet Hub** é o ambiente *dentro* do Lunet: biblioteca de **projetos e jogos**, IDE, lojas de assets e jogos, launcher. Regras (**PROPOSTA**, DP-LUN-04): (a) o Hub do Eco abre o Lunet Hub; (b) conta e sessões vêm do Eco, **sem** repassar token de app para app (17); (c) o Lunet Hub não reimplementa instalação/atualização do próprio Lunet; (d) sem o Hub do Eco, o Lunet Hub continua funcional no domínio essencial. A divisão em binários continua **decisão técnica futura** (14).

## 7. Mensagens como superfície nativa
Mensagens é uma área de produto do Lunet Hub, acessível ao criador sem abrir Mai e sem configurar uma organização. A origem da conversa pode ser exibida como contexto, mas domínio do projeto, ferramentas, permissões e resultado continuam sob autoridade Lunet. A conversa não converte o Lunet em mensageiro genérico nem substitui ferramentas locais da IDE. O contrato comum de identidade, conversas/mensagens, participantes, estados, grants, recursos e execução está centralizado em [17-Contratos](../../eco/17-Contratos.md); esta tabela de UX não define wire protocol nem schema paralelo.

| Estado visível | Comportamento requerido |
|---|---|
| sem sessão / offline | IDE, projeto e execução local continuam utilizáveis; Mensagens remota mostra indisponibilidade verdadeira e mantém rascunho local sem alegar envio |
| sessão válida | mostrar participante humano/agente e audience; não inferir permissão do SSO; ações/contexto só aparecem após política/grant autorizado |
| execução ativa | estado, etapa, ferramenta, custo/modelo quando disponíveis, cancelamento; sem inventar progresso; evitar bloquear editor |
| alteração proposta | diff/preview, autoria, revisão-base e desfazer; aplicar só na árvore de projeto autorizada; conflito mantém versões |
| resultado | links de recursos/artefatos, BuildRecord, hash, testes/capturas realmente produzidos e proveniência; erro e resultado parcial distinguíveis |
| outro Product/dispositivo | continuar quando conta, política, recurso e capability autorizarem; histórico e ACK têm uma única autoridade, com sync/falha explícitos |
| tarefa visual assistida | explicar sessão gráfica e ação permitida; registrar checkpoints reais e a interpretação do modelo visual autorizado; sessão/modelo ausente mostra bloqueio, não simula percepção |
