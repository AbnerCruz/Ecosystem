# 05 — Domínio, entidades, regras e estados

Parte de [14](../../eco/14-Lunet.md) (entidades Project, Asset, Entitlement, Build, Listing, InstalledGame, Save) e acrescenta o necessário para **jogos como produtos**. Os nomes são **PROPOSTA [candidata]**; contratos de plataforma (Identity, Catalog, Resource, Grant, Sync, Blob, Job, Invitation) pertencem a [17](../../eco/17-Contratos.md); este documento **não** cria contrato paralelo: referencia-os.

## 1. Entidades
| Entidade | Atributos centrais (14 + proposta) | Dono (autoridade, NN-001) | Hoje no código |
|---|---|---|---|
| **Project** | id (=GameId), owner, members, revision, source tree, framework/runtime version, asset refs, build profiles | Lunet (pasta local; commits como revisões) | **[main]** `ProjectManifest` (`GameId`, `PackageId`, `Version`, `FrameworkVersion`); sem members/revision de plataforma |
| **Game** (produto publicável) | GameId, PackageId, DeveloperId, título, descrição, ícone, capturas, tags, AgeMetadata, ReleaseChannel (SPEC §21), licença do jogo | Lunet (criador) | parcial: GameId/PackageId/Version; **[lacuna]** resto |
| **Asset / AssetVersion** | id, publisher, versão imutável, hash por arquivo, tipo, dependências, licença, visibilidade, atribuição | Lunet (loja) para o catálogo; criador para a fonte | **[main]** local: `LibraryAssetVersion` (id, versão, autor, licença livre, atribuição, tags, SHA-256); sem dependências, visibilidade, publisher |
| **RightsLedger / AssetUse** | para cada Game/Release: lista (asset, versão, hash, licença, base legal, direito de redistribuição, aviso exigido) | Lunet | **[lacuna]** |
| **Entitlement** | account, asset/game, rights, status, origem, validade | autoridade de catálogo/entitlement a definir em ECO-DP-07; identidade Eco é autoridade da conta, não resolve a autoridade comercial | **[lacuna]**; SPEC §20 pede `Lunet.Entitlements`/`IEntitlementProvider` (não existe) |
| **Build** | project revision, toolchain id, target, diagnostics, artifact hash, provenance, signer | Lunet | parcial: `PlayableRevision` (snapshot e chave de revisão, toolchain identity), `OfflineGameApkBuilder`; **sem registro persistente** de hash/proveniência |
| **Release** | game, versão, build, canal, notas, requisitos (min SDK, ABI, framework), assinatura, estado | Lunet (loja) | **[lacuna]** |
| **Listing** | game, publisher, releases, requisitos, estado de moderação, visibilidade | Lunet (loja) | **[lacuna]** |
| **ReviewCase** (moderação) | listing/asset, motivo, evidência, decisão, apelação | Lunet (loja) | **[lacuna]** |
| **InstalledGame** | device, GameId, versão, verificação (hash/assinatura), origem, estado | dispositivo (Launcher) | **[lacuna]** (só grade local "Jogar") |
| **Save** | game, account/slot, schema version, revision, payload | **o jogo** (contrato de saves); sync só se o contrato do jogo permitir (14) | parcial: `ISaveStore` texto chave-valor (`Storage/ISaveStore.cs:12`) |
| **SigningIdentity** | alias, certificado, política de backup | criador (chave privada nunca sai sem ação do criador) | parcial: por GameId no Keystore, **não exportável** |
| **CapabilityGrant** (consumo por Mai) | destinatário, recurso (projeto/asset/build), ações, expiração, orçamento | autoridade do recurso (Lunet) conforme 17 | **[main]** modelo de grants no `LunetCapabilityHost` (permissões declaradas, sessão); capabilities de domínio **[lacuna]** |

## 2. Regras de domínio (invariantes propostas)
1. **Projeto = pasta comum;** nenhum estado do projeto só existe em banco oculto (SPEC §5; NN-001). A pasta é exportável e portável (ZIP/Git).
2. **GameId é identidade;** nome de pasta, PackageId e título podem mudar (`LauncherProjectCatalog`: ID ambíguo ou ausente nunca resolve outro projeto) **[main]**. PackageId Android é imutável depois de publicado (compatibilidade de atualização).
3. **Direito de uso ≠ redistribuição.** O entitlement emitido pela autoridade ainda a definir em ECO-DP-07 pode permitir acesso/uso conforme seus termos; incluí-lo num jogo publicado só se a licença permitir *redistribuição embutida*; o ledger registra e **bloqueia** a publicação quando o direito falta (LUN-E03/E08, 14).
3a. **Entitlement comercial ≠ grant ≠ licença/direito de derivação.** Entitlement autoriza acesso/uso do produto conforme seus termos e autoridade emissora, ainda não decidida em ECO-DP-07; grants são emitidos pela autoridade do recurso e limitam ações/escopo. Fantasy pode criar derivado privado/custom quando há grant de leitura e os direitos/finalidade permitem, sem inferir compra de loja. Nenhum derivado herda autorização de redistribuição ou publicação.
4. **Publicação não concede código nem assets.** A listagem de um jogo não torna a fonte acessível; fonte privada por padrão (14).
5. **Versões e hashes imutáveis:** uma versão publicada (asset ou jogo) não é editada; correção gera nova versão; retirada é estado (`withdrawn`), não apagamento do histórico (histórico/proveniência preservados) **[main parcial]** (`ReusableAssetLibrary` versiona imutável).
6. **Artefato de build não é automaticamente confiável** (14): confiança vem de hash + assinatura + proveniência verificados no cliente e no servidor; o cliente **verifica** antes de instalar.
7. **Falha não corrompe:** importar asset, instalar jogo, migrar pasta e gravar são atômicos (staging + verificação + troca) com rollback (`ReusableAssetLibrary.ImportToProject`, `AtomicFile`, `ProjectFolderMigration` **[main]**).
8. **Assinatura expirada ou conta ausente nunca impede acesso, edição ou exportação dos próprios projetos** (SPEC §20 regra absoluta; NN-003).
9. **Saves pertencem ao jogador e ao jogo;** atualização compatível preserva; incompatível pede migração do jogo ou preserva cópia (**PROPOSTA**).
10. **Chave de assinatura do jogo é do criador;** Lunet nunca assina jogos de terceiros com chave própria (SPEC §19, ADR 0004).
11. **Entitlement tem uma autoridade a definir** (NN-001; ECO-DP-07). Identidade Eco autentica a conta, mas não determina o operador nem a autoridade técnica/comercial de catálogo e entitlement. Lunet mantém autoridade sobre listings e estado do domínio dos jogos; o provider/adaptador só será descrito após decisão de ECO-DP-07. Em desenvolvimento, provider que habilita tudo (SPEC §20) **só** em build de desenvolvimento.

## 3. Ciclos de vida
### 3.1 Asset/Jogo no catálogo (LUN-E08, 14)
`draft → submitted → (rejected | published) → withdrawn`; novas versões repetem `submitted→…` sem alterar versões anteriores. Transições: `draft→submitted` exige metadados completos, licença válida, hashes e (para jogo) ledger sem pendência; `submitted→rejected` registra motivo/evidência e permite nova submissão **com modificação**; `published→withdrawn` preserva cópias já adquiridas conforme política (a definir, ver DP-LUN-07). Falhas: submissão repetida idêntica recusada; publicador sem conta/identidade válida (`unauthenticated`); conflito de versão; payload incompleto não entra no catálogo (17 Blob: "incompleto não entra no catálogo").
### 3.2 Build
`requested → compiling → (failed[diagnostics] | packaged) → signed → verified`. `failed` guarda diagnósticos e a revisão-fonte; `verified` guarda hash do artefato e identificador da toolchain. **PROPOSTA:** cada Build é imutável e reproduzível a partir de (revisão-fonte, toolchain, perfil).
### 3.3 InstalledGame
`discovered → downloading(retomável) → verifying → (rejected | installing) → installed → (updating | broken | removed)`; `verifying` falha = descartar, nada instalado; `broken` = reparar por reinstalação sem apagar saves.
### 3.4 Entitlement
`granted → (active | suspended | revoked | expired)`; revogação preserva acesso offline conforme política comercial (a decidir; não decidir aqui).
### 3.5 Referências a recursos (17)
resolvível · ausente · sem permissão · incompatível · revisão expirada. Aplicável a "asset X v2 na biblioteca do projeto Y", "projeto Y concedido a um agente".

## 4. Estados de falha de domínio (catálogo)
| Código lógico | Quando | Resposta | Nível de prova |
|---|---|---|---|
| `LICENSE_UNKNOWN`/`LICENSE_INCOMPATIBLE` | asset sem licença estruturada ou sem redistribuição, usado em jogo a publicar | bloqueia publicação, lista ativos | A |
| `HASH_MISMATCH` | arquivo difere do manifesto (asset, release) | descarta, preserva estado anterior | A |
| `CONFLICT_PATHS` | importação colide com arquivo/pasta ancestral (já prevista em `FindImportConflicts`) | mostra prévia, não escreve | A [teste-declarado] |
| `SIGNER_LOST` | chave do jogo ausente (Keystore apagado) | impede publicar atualização com mesma identidade; orienta restauração de backup | A (fake signer) + D |
| `OFFLINE` | operação online sem rede | estado explícito; fila local quando seguro | A |
| `INCOMPATIBLE_RUNTIME` | release exige framework/SO maior | não instala, explica | A |
| `NO_GRANT`/`CONTEXT_MISMATCH` | agente sem concessão ou fora do projeto | recusa (já há `Status`: grant-required/context-mismatch) **[main]** | A [teste-declarado] |
| `QUOTA`/`UNAVAILABLE`/`CANCELLED` | erros padrão de 17 | idempotência e retry seguro | A/B |
| `SAVE_INCOMPATIBLE` | schema de save novo ≠ antigo sem migração | mantém cópia, não sobrescreve | A |

## 5. Jogos como produtos: cinco camadas (resumo)
1. **Identidade:** GameId, PackageId, DeveloperId.
2. **Conteúdo:** código do criador + assets com ledger de proveniência.
3. **Artefato:** build verificável, assinado pelo criador.
4. **Comércio/direitos:** listing, entitlements, licença do jogo, requisitos.
5. **Consumo:** Launcher, instalação, saves, atualização.
O ledger (camada 2) é o elo que impede que a loja de jogos publique conteúdo cujos direitos o criador não tem; ver [07](07-Integracoes-seguranca-e-direitos.md) §4–5.
