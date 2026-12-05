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

Aceites HUB-11–15: jornada instalação/login/abrir/retomar; funcionamento independente do Hub; autenticação e revogação seguras; falhas e recuperação sem perda; mesma conta e recursos autorizados em Android e desktop; UX sem painel de CI. Reusar downloader/installer/cache atuais após auditoria. Estudos de referência: JetBrains Toolbox, Adobe Creative Cloud, lojas nativas e Steam, sem impor cópia visual. Empacotamento, layout e política de atualização finais dependem de provas.
