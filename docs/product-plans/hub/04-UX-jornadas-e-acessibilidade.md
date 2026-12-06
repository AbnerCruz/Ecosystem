# 04 — UX, jornadas e acessibilidade

Fonte normativa: [12-Hub](../../eco/12-Hub.md) (navegação lógica, 9 jornadas, estados) e [linguagem visual v2](../../design/linguagem-visual.md). **Nada aqui é wireframe aprovado**: "prototipar e observar em aparelho, não decidir paleta ou menu pela ilustração do chat" ([proposals/05](../../proposals/eco-foundation/05-Hub.md) HUB-09). Sem número obrigatório de abas, paleta ou layout.

## 1. Estado atual da UX [main]
Tela única de lista em Views nativas (`Hub.Android/ScreenRenderer.cs`): seções Products, Releases, Passado/Agora/Próximo, Avisos (`Hub.Core/HubScreen.cs:24-33`), diálogos de patch notes e ferramentas locais. Banners de dados antigos ("Mostrando o último estado conhecido…", `HubScreen.cs:17-18`). Sem conta, sem biblioteca de usuário, sem busca. Acessibilidade/escala de fonte/rede lenta: **[lacuna]** (não auditado).

## 2. Superfícies lógicas (proposta, candidata)
1. **Biblioteca** — produtos do Eco com estado, versão, compatibilidade, ação principal (Abrir/Instalar/Atualizar/Retomar/Corrigir).
2. **Descoberta** — detalhes por produto: descrição, versão e canal reais, requisitos, notas, tamanho, o que muda no armazenamento.
3. **Conta** — perfil, dispositivos, sessões, segurança, armazenamento, privacidade, exportar/excluir.
4. **Atividade** — convites, downloads, sincronização e conflitos; nada de CI/PR/decisões.
A organização em abas, rail ou outra é decisão de protótipo (G1/G2), não deste dossiê.

## 3. Jornadas com falha, aceite e prova
Notação: Prova A/B/C/D conforme [08](08-Requisitos-testes-e-evidencias.md) §1. "Estado" = situação hoje.

| # | Jornada (12-Hub) | Normal | Falhas e comportamento | Aceite (resumo) | Req. | Estado |
|---|---|---|---|---|---|---|
| J1 | Primeira abertura | Criar/entrar por navegador externo + PKCE; catálogo | Sem rede: catálogo cacheado com idade + apps locais; IdP indisponível: erro acionável e modo visitante; fechar navegador no meio: volta ao início sem estado preso | Entrar sem digitar senha no app; token nunca em URL | HUB-R04, R05, R06 | [lacuna] conta |
| J2 | Instalar | Compatibilidade → artefato → hash/assinatura → consentimento SO → confirma | Adulterado, incompatível, disco cheio, permissão revogada, rede cai: recusar, explicar, limpar parcial | Resultado só "instalado" após o SO confirmar | HUB-R10..R14 | [main] parcial (Lunet/APK) |
| J3 | Abrir | Inicia app nativo ou deep link autorizado; SSO sem token em URL | Recurso sem grant: negar sem vazar conteúdo; app ausente: oferecer instalar | Abrir funciona com Hub fechado (produto já instalado) | HUB-R16, R17 | [main] parcial (launch Lunet) |
| J4 | Dispositivo novo | Autenticar, recuperar biblioteca, instalar, escolher recursos offline | Transferência parcial: progresso real e retry/retomada | Biblioteca restaurada em ≤ 1 ação por produto | HUB-R08, R12, R25 | [lacuna] |
| J5 | Atualizar | Canal e versão reais, dados preservados, consentimento | Não forçar downgrade nem sobrescrever assinatura incompatível; update falha: versão anterior segue funcionando | Dados do usuário intactos após atualização | HUB-R15, R21 | [main] parcial (sem detecção de update) |
| J6 | Convite | Remetente e papel; abrir cliente de destino ou instalar se ausente, preservar referência opaca e retomar após autenticação; aceite é chamado no domínio dono | Domínio offline/indisponível: manter pendente e permitir retomar; expirado, revogado ou conta errada: rejeitar sem revelar conteúdo. Hub não transfere convite; só o domínio pode reemitir/modificar convite após autenticação e autorização próprias. Instalar/entrar não aceita automaticamente | Catálogo registra destino; aceite cria membership no domínio dono, não no Hub | HUB-R23; ECO-X10 candidato em [17](../../eco/17-Contratos.md#matriz-candidato-de-integração-e-falhas) | [lacuna] |
| J7 | Troca de conta | Preserva/exporta dados, separa contas | Nunca mesclar contas; dados locais da conta anterior permanecem separados | Duas contas não compartilham cache | HUB-R07 | [lacuna] |
| J8 | Revogar dispositivo | Encerra sessão, revoga credenciais pertinentes | Offline: bytes já baixados permanecem (documentado ao usuário) | Token revogado falha no próximo uso | HUB-R07, R22 | [lacuna] |
| J9 | Desinstalar | Explica efeito no armazenamento, backup/export, consentimento SO | Não confundir desinstalar com excluir conta | Texto explícito antes; dados exportáveis | HUB-R14, R20 | [lacuna] |
| J10 | Continuar conversa em outro produto | Numa/Lunet oferecem Mensagens nativas; produto destino retoma por referência autorizada, com identidade, histórico, referências e estado de trabalho na revisão permitida | Sem grant, com conta/audience divergente, serviço indisponível ou revogação: não carregar conteúdo; informar causa; domínio local segue utilizável | Continuidade sem abrir Mai, instalar Hub ou pedir organização; agente e pessoa distinguíveis; estado de missão, autoria, custo e bloqueio visíveis quando relevantes | HUB-R36 | [lacuna; contrato compartilhado e dono da conversa não definidos] |

## 4. Estados de tela obrigatórios (candidata)
Vazio (sem produtos/sem conta), carregando com progresso real (não spinner eterno), offline com idade do cache, erro acionável (o que aconteceu / o que fazer / como obter ajuda; sem hash opaco como única informação — hoje o diagnóstico de inicialização é só hash truncado, `HubStartupDiagnostic.cs`), parcial (alguns produtos com dados antigos, como o `Stale` por produto de HUB-203), bloqueado (sem consentimento do SO), conflito de sync. Para continuidade, distinguir conversa inacessível por falta de rede/serviço, referência inválida, autorização revogada e destino não instalado; jamais apresentar cópia obsoleta como conversa atual. Estados de aplicação, sessão, convite, conversa e sync: máquinas em [05](05-Dominio-arquitetura-dados-e-integracoes.md).

**Superfície de Mensagens do Hub:** não proposta nesta missão. O proprietário pediu superfícies nativas em Numa e Lunet e uma autoridade única para conversas/histórico. Descoberta/convites/continuidade no Hub só podem ser prototipados após pesquisar se isso reduz fricção sem criar uma caixa de entrada concorrente. Não criar novo chat nem UX obrigatória para usar inteligência compartilhada.

## 5. Acessibilidade, plataforma e entrada
- Leitor de tela (TalkBack e equivalente desktop), alvos de toque, foco por teclado e atalhos, contraste e tema claro/escuro, escala de fonte e densidade, movimento reduzido, rede lenta — requisitos obrigatórios do contrato v2 §0; evidência exigida: checklist §9 e capturas antes de PR ([AGENTS.md](../../../AGENTS.md) §1.4).
- Android + desktop adaptam **layout**, nunca perdem dados (HUB-09).
- A identidade do Hub é do Hub: não copiar a interface do Lunet nem de produto algum (AGENTS.md §1.4).
- Idioma: português primeiro; internacionalização **[lacuna]** (nenhuma decisão).

## 6. Plano de usabilidade (PROPOSTA, nível D)
1. Protótipos de 2–3 organizações de navegação em baixa fidelidade (papel/figma-equivalente ou tela Android descartável **fora do produto**); G1 permite prova isolada autorizada.
2. Tarefas: primeira entrada, instalar Numa, abrir Lunet, atualizar offline→online, aceitar convite, trocar de conta.
3. Métricas: sucesso na tarefa, tempo, erros, compreensão do estado (instalado × atualização × falha), verificação por leitor de tela.
4. **Restrição ADD-0035:** nenhuma etapa humana pendente é criada como bloqueio de integração; o resultado de uma sessão de usabilidade é registrado como evidência quando existir, e o que não foi testado em aparelho vai em `known_issues`. CI/headless/emulador nunca são apresentados como teste em aparelho (NN-017).
