# 12 — Hub: especificação funcional e experiência

Hub é o aplicativo de acesso, não o backend nem uma dependência obrigatória de execução dos produtos. Público: usuário final. O feedback do proprietário é que não usa o Ecosystem Panel; logs de desenvolvimento não fazem parte da experiência cotidiana. GitHub e governança mantêm os registros técnicos. Administração de servidor é superfície separada, se necessária.

Navegação lógica: biblioteca (instalados/disponíveis/atualizações, abrir), descoberta (catálogo, detalhes, versão, requisitos), conta (perfil, dispositivos, sessões, segurança, armazenamento e privacidade), atividade útil (convites, downloads, sync e conflitos). Sem obrigação de número de abas, paleta ou layout. Usar norma visual global v2, adaptar a Android/desktop, toque, teclado, acessibilidade, escalas de fonte e rede lenta.

| Jornada | Comportamento | Falha |
|---|---|---|
| Primeira abertura | criar/entrar em conta Eco por fluxo nativo seguro, apresentar catálogo | sem rede: catálogo cacheado sinalizado e apps locais disponíveis |
| Instalar | verificar compatibilidade, obter artefato, hash/assinatura, consentimento do SO, confirmar instalação | pacote adulterado/incompatível ou disco cheio: recusar e explicar |
| Abrir | iniciar app nativo, deep link autorizado, SSO sem repassar token em URL | recurso sem grant: negar sem vazar conteúdo |
| Dispositivo novo | autenticar, recuperar biblioteca, instalar e abrir produto, escolher recursos offline | transferência parcial: progresso real e retry |
| Atualizar | canal e versão reais, preservação de dados, consentimento e resultado | não forçar downgrade ou sobrescrever assinatura incompatível |
| Convite | mostrar remetente e papel autorizado, aceitar no domínio dono | expiração, revogação ou conta errada |
| Troca de conta | preservar/exportar dados, separar contas, confirmar escolha | não mesclar contas |
| Revogar dispositivo | encerrar sessão, revogar credenciais pertinentes | offline não permite remoção instantânea dos bytes já baixados |
| Desinstalar | explicar efeito no armazenamento local, backup/export, consentimento SO | não confundir desinstalação com exclusão de conta |

Estados app: desconhecido, não instalado, instalável, baixando, verificando, aguardando SO, instalado, atualização disponível, incompatível, falha. Sessão: visitante, autenticando, autenticada, expirada, revogada, offline com dados autorizados. Sync: não configurado, pendente, transferindo, atualizado em revisão confirmada, conflito, bloqueado. Notificação e cache não são autoridades; revalidar operações. Não anunciar sincronização sem ACK.

## Mensagens Eco e continuidade entre produtos

A direção aprovada pelo proprietário na [missão #1095](https://github.com/AbnerCruz/Ecosystem/issues/1095#issuecomment-7445443416) prevê superfícies nativas de Mensagens no Numa e no Lunet, com participantes humanos, agentes e grupos, e continuidade autorizada entre produtos. O usuário não precisa abrir/instalar Mai nem criar uma organização para usar inteligência compartilhada autorizada. Mai é especializada em organização de pessoas, agentes, equipes, missões, recursos, autoridade e orçamento; não é backend obrigatório. Identidade Eco única e SSO não concedem autorização universal nem orçamento/créditos ilimitados.

O Hub não é autoridade de conversa, histórico, memória de agente, execução ou grant; não é proxy obrigatório e não cria outra caixa de entrada nesta especificação. Uma eventual descoberta de convites/conversas no Hub exige contrato e pesquisa de UX e não pode manter histórico divergente. Para continuar uma conversa, o produto de destino autentica a sessão com sua própria audience e o domínio dono revalida recurso e grants, mostrando apenas a revisão autorizada. Pessoas e agentes permanecem distinguíveis; custos, autoria, missão e bloqueios são transparentes quando pertinentes. Ausência de rede, Hub, Mai ou inteligência compartilhada não bloqueia o trabalho local essencial do produto. Transporte, serviço, runtime e dono único do contrato de Mensagens continuam pendentes de decisão e prova.

Aceites HUB-11–15: jornada instalação/login/abrir/retomar; funcionamento independente do Hub; autenticação e revogação seguras; falhas e recuperação sem perda; mesma conta e recursos autorizados em Android e desktop; UX sem painel de CI. Reusar downloader/installer/cache atuais após auditoria. Estudos de referência: JetBrains Toolbox, Adobe Creative Cloud, lojas nativas e Steam, sem impor cópia visual. Empacotamento, layout e política de atualização finais dependem de provas.
