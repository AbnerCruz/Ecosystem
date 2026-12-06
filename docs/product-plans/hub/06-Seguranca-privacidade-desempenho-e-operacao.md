# 06 — Segurança, privacidade, direitos, desempenho, operação e limites

Estado: o Hub atual é read-only com cache; todo o modelo de conta/sync é **[lacuna]**. Threat model completo é pré-requisito de G2 ([18](../../eco/18-Transicao.md) T2/T3); abaixo, o esboço.

## 1. Ativos e atores
Ativos: credenciais e sessões da conta; integridade do pacote instalado; catálogo; metadados de dispositivos; dados dos produtos (não do Hub). Atores: usuário, administrador do Eco, atacante de rede, repositório/release comprometido, app malicioso no aparelho, outro usuário, agente de IA, produto comprometido.

## 2. Ameaças e controles (candidata)
| Ameaça | Controle proposto | Estado hoje |
|---|---|---|
| Pacote adulterado ou de outro assinante | Hash verificado + pin de signatário/package vindo de **catálogo assinado**; PackageInstaller com consentimento; reconferência dos bytes copiados | [main] para Lunet com pin de DEC-0032 (`InstallationPolicy.cs`); [lacuna] catálogo assinado |
| Substituição por pacote com chave pública de dev | Canal estável com chave de produção, fora do repositório (decisão `extreme` do proprietário) | [lacuna] — hoje todas as chaves são públicas de desenvolvimento (`docs/distribution/direct-releases.md`) |
| Catálogo falso (MITM, GitHub comprometido) | Assinatura do catálogo; fallback GitHub apenas com pin local | [lacuna] |
| Token em URL/clipboard | OIDC nativo com navegador externo, PKCE, `state`/`nonce`, redirect específico, tokens por audience; sem token passthrough (RFC 8252/9700, MCP security em 18) | [lacuna] |
| Token de um produto aceito por outro | audience por cliente; rejeitar (E-07 em [proposals/10](../../proposals/eco-foundation/10-Validacao.md)) | [lacuna] |
| Dispositivo perdido | Revogação de sessão/credenciais; bytes já baixados permanecem e isso é dito ao usuário | [lacuna] |
| Ação sensível sem reautenticação | Reautenticar por risco; conta comum ≠ administrador | [lacuna] |
| Confused deputy no IPC | Allowlist package+signer, pareamento Keystore, challenge bilateral, grants deny-by-default | [main] (ADR-0027); `Exported = true` protegido por identidade do peer (`EcosystemCapabilityService.cs:12`) |
| Exfiltração por agente | Agente não lê credenciais; payload mínimo; grants por recurso (17) | [candidata] |
| Rate limit/abuso do GitHub | Token de execução (nunca embutido), cache, Serviço Eco como catálogo | [main] token opcional (`HubLoader.cs:6-7`) |

## 3. Permissões delegáveis (NN-016)
Android hoje: INTERNET, FOREGROUND_SERVICE(+DATA_SYNC), POST_NOTIFICATIONS, REQUEST_INSTALL_PACKAGES, `queries` só `io.lunet.studio` (`AssemblyInfo.cs:4-11`, `AndroidManifest.xml:5`); sem QUERY_ALL_PACKAGES, root, Device Owner (docs/instalar-e-abrir.md). **PROPOSTA:** `queries` por produto do catálogo (lista fechada Numa/Lunet/Mai/Fantasy); `package.install` e `package.open` seguem concessões separadas, nunca ferramenta de agente; nenhuma permissão ampla por conveniência; manifesto de permissões do `hub` em `ecosystem.json` atualizado quando mudar (SCHEMA).

## 4. Privacidade e direitos
- Dados do Hub: conta, dispositivos, sessões, preferências, telemetria de falha. **Proposta:** telemetria mínima, opt-in, sem conteúdo dos produtos, sem identificador estável de publicidade; retenção e exclusão com regra explícita ([17]: "Retenção/exclusão precisa de regra explícita") — **[lacuna] L13** (política, LGPD, termos, idade mínima, comercialização, "decisões abertas" em 18).
- Exportar e excluir conta (HUB-06); exclusão não apaga dados locais dos produtos sem consentimento.
- Licenças/proveniência: o catálogo guarda licença e hash de cada artefato; "direito de uso não equivale a redistribuição" ([14-Lunet](../../eco/14-Lunet.md)); o Hub não redistribui assets/jogos.
- Dependências: Markdig 1.4.0 (notas) [main]; licenças das bibliotecas de IdP/sync **[lacuna]** até a escolha.

## 5. Desempenho, plataforma e limites
- **Metas candidatas (a medir, não alegadas):** abrir biblioteca com cache em tempo curto (valor a medir em aparelho de referência), download mostra progresso real, memória estável com notas e listas longas. Aparelho representativo e metas: **[lacuna]** (sem baseline; nenhum teste executado).
- **FATO [main]:** o limite de 128 MiB por APK está em `ArtifactDownloads.cs:47` (base auditada `69838fca`, confirmado também em [02](02-Auditoria-interna-por-subsistema.md) §4). Uma transferência por vez, 100 releases por consulta, 3 releases/produto e 4 APKs na tela (inv.) foram relatados pela investigação secundária e **não foram revalidados contra código/configuração nesta frente**; não são evidência dos limites atuais da main. O timeout de 5 min é referenciado em [02](02-Auditoria-interna-por-subsistema.md) §4. Segundo ADD-0033 (por analogia, não vinculante ao Hub): quando um limite for inevitável, ficar no máximo possível e ser explicado; propor limite derivado do armazenamento livre e do catálogo, não constante.
- **Plataformas:** Android (net10.0-android) [main]; Windows/desktop [lacuna] (o Urbe já distribui instalador Windows, que o Hub não instala). Tecnologia de UI desktop não decidida.
- **Operação:** sem backend próprio hoje; Serviço Eco, Qnax como primeiro ambiente "pretendido, não dependência conceitual" (ADD-0038), **não instalar nada na Qnax** nesta missão. SLO, backup/restore (RPO/RTO) e observabilidade de usuário sem painel dev são **[lacuna]**; E-12 em proposals/10.
- **Risco Android R-ANDROID (INFERÊNCIA, baixa confiança):** o README do Droid-ify (https://raw.githubusercontent.com/Droid-ify/client/main/README.md) alerta que o Android passará a restringir instalação fora das lojas; se isso se confirmar, o instalador do Hub e o canal independente (NN-023) podem exigir novo desenho. **[lacuna]**: ler a política oficial do Android antes de G2.

## 6. Fiscalização de autonomia (NN-003/NN-023)
CHK-BOUNDARIES/CHK-ARCH-REFS cobrem o grafo declarado, não dependência efetiva de runtime. Se o Serviço Eco virar necessário a produtos, isso não é "dependência do Hub", mas é dependência de rede/conta que ADD-0038 só admite para operações online. **PROPOSTA (DP-07):** teste standalone por produto (Numa/Lunet abrem, editam e salvam com Hub removido e sem rede) como check de release, e novo CHK que falhe se um produto declarar o Hub ou o Serviço Eco como `required` para o fluxo essencial. Mudança de check/gate é governança: exige o processo existente.

## 7. Assinatura e releases
Hub atual: tag `hub-v…-dev.N`, chave pública de dev com fingerprint fixa (CI falha se mudar), exceção declarada ao MANIFEST §30.2 (DEC-0029-A). Para canal estável: chave privada, rotação e pinning exigem decisão `extreme` do proprietário (ADD-0035, DP-06); "estágio" e canais alfa/beta/estável são exclusivamente do proprietário (ADD-0034) — este dossiê não os escolhe.
