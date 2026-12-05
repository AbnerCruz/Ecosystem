# 03 — Pesquisa externa e comunidades

## 0. Limites e método
O proxy da missão bloqueou a maioria dos sites de documentação (docs.flatpak.org, f-droid.org, jetbrains.com, itch.io, steampowered.com não foram lidos por esta redação). Foram lidos integralmente os **README de repositórios oficiais** via `raw.githubusercontent.com` (confiança **alta** para o que o README afirma) e reaproveitados resumos de buscador da [investigação 1095](../../eco/investigacao-claude-1095/hub-investigacao.md) (confiança **média/baixa**, páginas não lidas por inteiro). Fontes citadas por [18-Transicao](../../eco/18-Transicao.md) (RFC 8252, RFC 9700, Keycloak, Android PackageInstaller/update ownership) foram "verificadas em 05/12/2026 pelos autores"; **não reabertas aqui**, confiança herdada. Nada abaixo é imposição de cópia visual (12-Hub).

## 1. Referências de mecanismo

| Referência | Mecanismo relevante | Fonte (grau de confiança) | Lição para o Hub do Eco | Estado |
|---|---|---|---|---|
| **Obtainium** | Instala e atualiza apps "direto das páginas de releases" de GitHub, GitLab, Forgejo, F-Droid; deep links de importação; integra "Verified Apps" | https://raw.githubusercontent.com/ImranR98/Obtainium/main/README.md (**alta**, README lido) | Valida o modelo GitHub Releases como canal independente do Eco (NN-023); mostra a demanda por "atualizar pela fonte" sem loja | [lacuna]: sem leitura do wiki sobre verificação de assinatura |
| **itch app + butler/butlerd** | Lógica de biblioteca, download, atualização movida para um daemon (`butlerd`) com API; patches (wharf), `savior`, `httpkit` | https://raw.githubusercontent.com/itchio/butler/master/README.md (**alta**, README lido); blog "Meet the new itch app" (**média**, buscador) | Separar "motor de transferência/instalação" da UI: coincide com H3 (Hub.Core reaproveitável em desktop); download retomável e delta são prática de mercado | [lacuna]: detalhes de retomada não lidos |
| **Flathub / Flatpak** | Repositório assinado (OSTree) verificado pelo cliente; "verificação de app" por domínio; usuário pode restringir a apps verificados | https://docs.flathub.org/docs/for-users/verification e blog "app safety layered approach" (**média**, buscador; páginas não lidas) | Distinguir **proveniência** de **identidade de pacote**; catálogo assinado + selo de verificação | [lacuna] |
| **F-Droid / IzzyOnDroid / Droid-ify** | F-Droid constrói do fonte e assina com chaves próprias salvo builds reprodutíveis; `AllowedAPKSigningKeys` fixa certificado; troca de chaves quebra atualizações (relato: 26 de 1105 em repositórios de terceiros). Droid-ify (cliente de repositórios F-Droid): instalação por Session/Root/Shizuku, navegação offline após sync | https://f-droid.org/en/2023/09/03/reproducible-builds-signing-keys-and-binary-repos.html (**média**); https://raw.githubusercontent.com/Droid-ify/client/main/README.md (**alta**, README lido) | Pinning e rotação de chave (DEC-0032) são problema real; planejar rotação desde o desenho (HUB-R21). O README do Droid-ify alerta que "Android livre está sob ameaça" por restrições de instalação planejadas pelo Google (campanha keepandroidopen.org, **baixa** como fonte técnica) | **[lacuna]**: verificar política Android de verificação de desenvolvedor; risco R-ANDROID em [06](06-Seguranca-privacidade-desempenho-e-operacao.md) |
| **JetBrains Toolbox** | Instala/atualiza IDEs, mantém versão anterior para rollback instantâneo (limpeza padrão após 3 dias), versões lado a lado | https://www.jetbrains.com/help/toolbox-app/frequently-asked-questions.html (**média**, buscador) | Rollback e versões lado a lado para produtos que guardam dados; sem downgrade forçado (HUB-03/12-Hub) | [lacuna] |
| **Steam** | Sync de nuvem e modo offline; relatos de falso "Cloud Sync Failure" e risco de conflito jogando offline; a Valve avisa do risco | https://help.steampowered.com/faqs/view/68D2-35AB-09A9-7678 e fóruns (**média/baixa**) | "Não anunciar sincronização sem ACK" (12-Hub); mensagens de estado precisas; conflito preserva as duas versões | [lacuna] |
| **Android PackageInstaller / update ownership** | Sessões de instalação, consentimento, `setRequireUserAction`, propriedade de atualização | https://developer.android.com/reference/android/content/pm/PackageInstaller.SessionParams e https://source.android.com/docs/setup/create/app-ownership (herdado de 18, **média**) | Base do instalador atual; "update ownership" afeta atualização de apps instalados por outro instalador | [lacuna]: regras Android 14+ de terceiros não pesquisadas |
| **OIDC nativo** | RFC 8252 (navegador externo), RFC 9700 (OAuth security BCP), PKCE | https://www.rfc-editor.org/rfc/rfc8252.html , https://www.rfc-editor.org/rfc/rfc9700.html (herdado de 18, **alta** pela natureza, não relido) | Padrão para SSO "sem token em URL" (12-Hub) | [candidata] IdP: Keycloak vs alternativa não decidido |

## 2. Referências nomeadas e não pesquisadas
Epic Games Launcher, GOG Galaxy, Google Play, Microsoft Store, Aurora Store, Unity Hub, Adobe Creative Cloud (12-Hub o cita) **não foram pesquisados** [lacuna L10]. Unity Hub é relevante por unir "instalador de versões" e "projetos" — exatamente a fronteira Hub × Lunet Hub — e precisa ser estudado antes de DP-03.

## 3. Comunidades: o que aprovam, rejeitam e desejam
Cobertura **fraca**; nenhuma comunidade de usuários de "launcher de uma família de apps" foi lida. Evidência disponível:
- **Aprovam:** biblioteca que funciona offline (itch app; Droid-ify); atualização direto da fonte sem loja (Obtainium, README); rollback do Toolbox (**média**).
- **Rejeitam:** falsos alertas de falha de sync e risco de perder progresso por conflito (Steam, fóruns, **baixa**); redesigns que pioram a experiência de quem desenvolve (queixa pontual sobre o itch app, **baixa**); login expirado atrapalhando uso offline (itch, **baixa**).
- **Desejam (INFERÊNCIA do que 12-Hub prescreve, não de pesquisa):** login uma vez; saber o que está pendente; instalar sem entender o GitHub.
- **Feedback do proprietário [main]:** não usa o "Ecosystem Panel"; logs de desenvolvimento não pertencem à experiência cotidiana (12-Hub; ADD-0038).
- **[lacuna]:** Reddit/HN sobre Toolbox, Unity Hub, Steam, Epic; reclamações de launcher inchado, login obrigatório e atualização forçada. Próximo passo: coleta com URL e data antes de G1 (ver [09](09-Roadmap-mandato-e-gates.md)).

## 4. O que a pesquisa muda no desenho (PROPOSTA)
1. Motor de transferência/instalação separado da UI (itch/butler; H3).
2. GitHub Releases como **fallback independente** e o catálogo assinado do Serviço Eco como fonte primária quando houver rede/conta (H4; NN-023). O Obtainium mostra que o canal de releases basta para o caso "sem Hub, sem conta".
3. Rotação e pinning de chave projetados antes da primeira assinatura de produção (F-Droid).
4. Sync com ACK e conflito explícito (Steam, 12-Hub).
5. Distinguir verificação de **proveniência** (catálogo assinado) da **identidade de pacote** (cert do APK) (Flathub).
