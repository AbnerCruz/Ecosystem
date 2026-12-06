# 02 — Auditoria interna do Hub atual, por subsistema

Escopo: `apps/hub` (Hub.Core net10.0, Hub.Android net10.0-android) na base 69838fca. **Somente leitura.** Contagens e caminhos conferidos por leitura; testes **[teste-declarado]**. Itens marcados *(inv.)* foram encontrados primeiro na [investigação 1095](../../eco/investigacao-claude-1095/hub-investigacao.md), mas não foram reconfirmados em fonte primária nesta auditoria: são **pistas/hipóteses, não fatos da main**. Veja o índice §Fontes e a legenda.

## 0. Inventário
- **FATO [main]:** não há SPEC.md, ROADMAP.md nem AGENTS.md locais em `apps/hub`; autoridade de escopo = `ROADMAP.md` raiz (Fases 3–5, P3-*, P4-*, P5-*, HUB-201..205) + README + `apps/hub/docs/*.md` (8). VERSION `0.0.1-dev.21`.
- 58 arquivos `.cs`; Hub.Core 28, Hub.Android 17 (fora de `Hub.slnx`, compilado só no job `android` de `.github/workflows/hub-ci.yml`) (inv.).
- Testes: 19 arquivos em `apps/hub/tests/Hub.Tests`, **205** atributos `[Fact]/[Theory]` (contados por grep nesta redação; o ROADMAP cita 252 execuções, a diferença deve vir de linhas de `[Theory]`, não verificado). **Hub.Android não tem testes automatizados** **[lacuna]**.
- Só Android (DEC-0022-A, ADR-0013). Sem cliente desktop, conta, sync ou backend (grep de login/oauth/account no src não encontra identidade de usuário) (inv.).

## 1. Leitura de estado e catálogo (`Datum`, `EcosystemReader`, `RepositoryFileSource`, `GitHubReader`, `HubLoader`, `SnapshotPolicy`)
- **[main]** `Datum<T>` com Availability/Source. `EcosystemReader.ReadProducts` lista todo componente `type=="product"` exceto `hub` (`Hub.Core/EcosystemReader.cs:16`). `HubLoader.LoadAsync` lê `ecosystem.json`, `ROADMAP.md`, `docs/governance/decisions.json`, handoffs, perfil de distribuição e API do GitHub (`HubLoader.cs:43-49`). Repositório fixo no código: `new RepositoryRef("AbnerCruz","Ecosystem")` (`Hub.Android/MainActivity.cs:19`). Token opcional, sem ele ~60 req/h (`HubLoader.cs:6-7`). `SnapshotPolicy`: leitura vazia nunca sobrescreve último estado bom.
- **[teste-declarado]** HubLoaderTests 15, EcosystemReaderTests 9, GitHubReaderTests 18, SnapshotPolicyTests 5, DatumTests 3.
- **FATO:** o `ecosystem.json` real contém 8 componentes `product` (`lunet2d, urbe, hub, ecosystem-ai, tabletop-rpg, math-authoring, atlas-forge, institution`; 7 sem o próprio `hub`). O Hub atual **não filtra pela seleção do Eco** (Numa, Lunet, Mai, Fantasy); `ecosystem-ai`, `math-authoring` e `atlas-forge` apareceriam (**INFERÊNCIA**: a tela lista todos; [18](../../eco/18-Transicao.md) preserva os demais "fora da seleção").
- **Divergência de autoridade:** [17-Contratos](../../eco/17-Contratos.md) pede "catálogo assinado"; o código usa o `digest` SHA-256 informado pela API do GitHub (`GitHubReader.cs`, ParseRelease) e dependência de rede pública sem assinatura **[lacuna]**.

## 2. Painel de desenvolvimento (RoadmapReader, Timeline, HubScreen)
- **[main]** `HubScreenBuilder.Build` monta seções Products, Releases, **Passado, Agora, Próximo** e Avisos (`Hub.Core/HubScreen.cs:24-33`); `Timeline` tem EntryKind `RoadmapItem, Gate, Decision, Handoff, HumanValidation, PullRequest, Issue, Branch, Release, CiRun` (inv.). **[teste-declarado]** TimelineTests 13, HubScreenTests 20.
- **Contradição direta (C1):** o gate P3-8 aprovou exatamente "compreende o estado dos produtos sem abrir o GitHub" (`ROADMAP.md:183`), enquanto 12-Hub/proposals/05/ADD-0038 vetam CI/PR/decisões na UX de usuário. **INFERÊNCIA:** subsistema candidato a sair da UX do Hub do Eco; destino não decidido (DP-01/DP-02).
- **Escopo do painel hoje = proprietário-desenvolvedor.** Nenhuma tela de usuário final existe.

## 3. Catálogo de releases e canal (`DistributionReader`, `GitHubReader.ForChannel`, `ReleaseHistory`, `ReleaseNotes`)
- **[main]** `ReleaseChannelFor` aceita só `kind=github-release` + `role=primary`, resolve `locationFrom` (`source.repository|ecosystem.repository|publicUrl`) e, se o repositório for o próprio Ecosystem, impõe prefixo de tag `product.Id + "-v"` (`DistributionReader.cs:44`). `ForChannel` filtra `Tag.StartsWith(TagPrefix)` (`GitHubReader.cs:44-47`). Até 100 releases, Markdig para notas. **[teste-declarado]** DistributionReaderTests 6, ReleaseHistoryTests 9, ReleaseNotesTests 10, ArtifactCatalogTests 4. ROADMAP HUB-202 [x] corrigiu a resolução do repositório; **HUB-203 está `[~]`** (`ROADMAP.md:232`).
- **ACHADO A1 (FATO por leitura + INFERÊNCIA do efeito; hipótese H1):** o prefixo derivado do id é `urbe-v`; o pipeline do Urbe C# publica tags `urbe-csharp-v<versão>` (`.github/workflows/urbe-csharp-mobile-release.yml:84,90`; `docs/distribution/automatic-releases.json` `"tagPrefix": "urbe-csharp-v"`). `"urbe-csharp-v…".StartsWith("urbe-v")` é falso. Pelo código, o Hub-dev **não enxergaria** as releases C# atuais do Numa/Urbe, apenas as `urbe-v1.8.x` históricas, e emitiria "nenhuma release deste Product entre as releases consultadas" (`GitHubReader.cs:47`). Nenhum teste usa `urbe-csharp` (grep em `apps/hub/tests`: só `alpha-v`, `beta-v`, `other-v`). **[não testado]** — confirmar por teste antes de qualquer correção.
- **Acoplamento:** o catálogo depende de convenção `<id>-v` por tag, enquanto 18-Transicao proíbe renomear tags por marca. Solução candidata em DP-05 (tabela de mapeamento no catálogo, não regra implícita).
- Não existe seletor de canal por usuário (estágio/canal é do proprietário, ADD-0034); `updateMechanism: none` para Lunet, Urbe(APK) e Hub em `docs/distribution/current.profile.json`.

## 4. Download (`ArtifactDownloader`, `ArtifactTransferSession`, `ArtifactDownloadService`)
- **[main]** `ArtifactDownloader.Ineligible` exige URL exata `https://github.com/<owner>/<repo>/releases/download/<tag>/<asset>`, sem query/fragmento, `.apk`, tamanho > 0 e ≤ 128 MiB (`ArtifactDownloads.cs:46-70`), SHA-256 obrigatório; só `IsAndroidApk` (`GitHubModels.cs:25`). Streaming, timeout 5 min, `.part`→arquivo verificado, uma transferência por vez, serviço foreground `dataSync` não exportado (`ArtifactDownloadService.cs:36`), cache privado `CacheDir/hub-artifacts` (inv.). **[teste-declarado]** ArtifactDownloadTests 19, ArtifactTransferSessionTests 10.
- **Lacunas frente a 12-Hub/proposals:** sem pausar/retomar (HUB-03), sem fila, limite fixo 128 MiB (inadequado para artefatos grandes do Lunet — **INFERÊNCIA**), só APK (sem Windows, embora `current.profile.json` liste `windows-installer` do Urbe), só github.com.

## 5. Instalação e abertura (`InstallationPolicy`, `HubInstaller`, `MainActivity.Installation`)
- **[main]** `InstallationPolicy.Evaluate` nega sem aprovação atual, sem consentimento explícito, produto/canal divergente, assinatura incompatível, downgrade (`InstallationPolicy.cs:57-77`); aprovação lida de `decisions.json` (DEC-0032, `decided`), não do cache; reconferência dos bytes na cópia à sessão (`CopyVerifiedAsync`); `PackageInstaller.Session` com consentimento do SO; resultado só confirmado por sessão+token+consulta do pacote. `docs/architecture/hub-android-products.json` tem **um** item: `lunet2d`/`io.lunet.studio`/cert `4807F9…9207`/`PublicDevelopmentKey: true`. **[teste-declarado]** InstallationPolicyTests 20.
- **FATO:** `queries` do manifesto só `io.lunet.studio` (`Hub.Android/Properties/AndroidManifest.xml:5`); permissões Internet, ForegroundService(+DataSync), PostNotifications, RequestInstallPackages (`Properties/AssemblyInfo.cs:4-11`).
- **Contradições:** Numa/Mai/Fantasy sem pin de identidade (usa "canal independente"); sem detecção de atualização (docs: "Não há detecção de update"); o aviso do próprio código reconhece que chave pública de dev "não comprova autoria" — o oposto de HUB-03 ("não substituir versão legítima por pacote assinado com chave pública de dev"). A confiança de usuário final depende de uma DEC no repositório de desenvolvimento (**INFERÊNCIA**: modelo de governança usado como autoridade de segurança do usuário).
- **DEVICE:** P4-3 (Issue #135), P4-4 (#163, `docs/validation/P4-4-device-gate.md`) e dev.7 foram validados por humano no passado **[main]** (registros em `docs/validation/hub/`); HUB-204/205 (recuperação) constam "candidato, DEVICE pendente" (docs). Nada disso é reafirmado aqui; ADD-0035 veda criar validação humana pendente nova.

## 6. Capability runtime local, Host API e IPC
- **[main]** `LocalCapabilityHost` (grants deny-by-default, revogação), `AuthenticatedHostGateway` adapta Host API v1 (`docs/contracts/host-api.v1.json`), Binder service `EcosystemCapabilityService` com `Exported = true` (`:12`) protegido por pareamento por instalação (Keystore), challenge bilateral e allowlist package+signer. Capability pública única `text.inspect@1.0.0` (Library `platform/text-inspection`). **[teste-declarado]** LocalCapabilityHostTests 25, AuthenticatedHostGatewayTests 13, HostApiConformanceTests 1, TextInspectionContractTests 2. DEVICE A–E aprovado no passado (Issues #225, #246, #242) (inv.).
- **Relação com [17-Contratos](../../eco/17-Contratos.md):** existem parcialmente Capability e Grant (Android/Binder). **Não existem** Identity de usuário, Catalog assinado, Resource, Sync, Blob, Event, Job, Invitation. ADR-0027 limita o IPC a Android e "não se estende automaticamente a Web/Windows". A capability `text.inspect` tem pouco valor ao usuário final (**INFERÊNCIA**); a infraestrutura de Host/Grant é a parte reaproveitável.
- **Consumidor real do IPC:** só o Lunet; o Urbe/Numa não referencia o Hub (consistente com NN-003).

## 7. Inicialização e UI Android
- **[main]** `HubStartupDiagnostic` (tela opaca com hash truncado), `MainActivity` (~262 linhas), `ScreenRenderer` em Views programáticas, diálogos de notas e ferramentas locais. **[teste-declarado]** HubStartupDiagnosticTests 3. Aderência à linguagem visual v2, acessibilidade, escala de fonte e rede lenta: **[lacuna]** (não auditado; sem capturas nesta missão).

## 8. Assinatura e release do próprio Hub
- **[main]** chave de desenvolvimento **pública** (`apps/hub/tools/hub-dev.keystore`, DEC-0029-A, exceção declarada ao MANIFEST §30.2), CI falha se a fingerprint muda; tag `hub-vX.Y.Z-dev.N`; `hub-release.yml`. Sem chave de produção nem canal estável **[lacuna]** (classe `extreme`, decisão do proprietário).

## 9. NN-003/NN-023 hoje
- **[main]** `docs/governance/enforcement-matrix.json`: NN-003 `implemented` por ARCH (CHK-BOUNDARIES, CHK-ARCH-REFS); NN-023 por DOC/ARCH/SCHEMA, DEVICE manual. `hub` em `current.profile.json` é `availability: optional`; nenhum produto depende do `hub`. Limite declarado pela própria matriz: cobre o grafo declarado, não o conteúdo dos pacotes. **INFERÊNCIA:** se o Hub virar fonte de conta/sync consumida pelos produtos, a dependência efetiva de runtime não será vista por esses checks (ver DP-07/H5 em [07](07-Confronto-e-decisoes.md) e [06](06-Seguranca-privacidade-desempenho-e-operacao.md)).

## 10. Síntese: o que é reaproveitável
| Ativo | Estado | Reuso no Hub do Eco | Condição |
|---|---|---|---|
| `Datum<T>`, `SnapshotPolicy`, cache | [main] | leitura com origem/idade e "último estado bom" | trocar a fonte (catálogo do Serviço Eco) |
| `ArtifactDownloader`/`TransferSession` | [main] | base do download verificado | remover limite fixo, adicionar retomada, desacoplar de github.com (H3) |
| `InstallationPolicy`, `HubInstaller` | [main] | base de instalação Android | pins por produto vindos de catálogo assinado |
| `LocalCapabilityHost`/Host API/IPC | [main] | base de Grants e abertura | só se houver consumidor real além do Lunet (NN-022) |
| Timeline/RoadmapReader/HubScreen painel | [main] | **não** na UX de usuário | destino DP-02 |
| UI Android atual | [main] | substituição provável | prototipar e avaliar ([04](04-UX-jornadas-e-acessibilidade.md)) |
