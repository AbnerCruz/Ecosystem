# 06 — Arquitetura, subsistemas, dependências, ownership, dados e recuperação

Premissas: NN-001 (uma autoridade por conceito), NN-002 (Lunet independente de Urbe/Numa/Mai/Fantasy), NN-003/023 (Hub do Eco não é dependência essencial nem de funcionamento nem de distribuição), NN-020/022 (nenhuma abstração sem saldo). **Não se copia a arquitetura do Numa** nem se impõe tecnologia ao Eco; o que segue descreve o Lunet e **propõe** onde a direção do Eco exige novo componente.

## 1. Arquitetura existente [main]
Dependências fiscalizadas por `tests/Lunet.Tests/ArchitectureTests.cs` [teste-declarado]: Framework não depende de nada Lunet (`:25`); Core não depende de Compiler/Runtime/Android (`:28`); Compiler, Docs, Git sem dependências Lunet (`:31`,`:38`,`:41`); Runtime só do Framework (`:34`); Editor só do Compiler (`:44`); Framework não referencia Studio/Editor/PluginHost/Android (`:57`); sem ciclos (`:76`).

```
Lunet.Framework  ◄── Lunet.Runtime (wgpu, GL, headless, loader, perfil)
Lunet.Compiler   ◄── Lunet.Editor (PieceTable, análise Roslyn)
Lunet.Core  (projeto, manifesto, bibliotecas, APK builder, capabilities host, sessão/recuperação)
Lunet.Studio (domínio dos Studios)      Lunet.Ai    Lunet.Git    Lunet.Networking   Lunet.Docs
Lunet.Client (casca Avalonia: views)     ← hospedada por →   Lunet.Desktop | Lunet.Android (ShellActivity, io.lunet.studio)
Lunet.Server (jogo headless)   runtime-template/ (APK de jogo)   tools/wgpu-runtime (nativo, C)
```
Decisões vigentes: ADR 0007 (Framework · IDE · Studio, código é autoridade), ADR 0013/ADD-0036 (casca única Avalonia; sem nova tela na `MainActivity.*`), ADR 0014 (IDE como produto; Engine só conceito), ADR 0010 (cloud APK, provisório), ADR 0005 (Git em C#).

## 2. Fronteiras propostas para o destino (PROPOSTA [candidata])
| Capacidade | Dono | Observação |
|---|---|---|
| Conta/autenticação Eco e sessões | **Identidade Eco** (17) | Hub do Eco e Lunet são clientes/audiences; login não cria autoridade local nem grant de conteúdo |
| Catálogo e atualização do Product Lunet | **Catálogo Eco + Hub como cliente de acesso** (12/17) | download/instalação é coordenado pela superfície Hub, estado efetivo é confirmado pelo SO; o Lunet Hub não duplica |
| Biblioteca, projetos, recursos e convites de domínio Lunet | **Lunet Hub / autoridade do domínio** (14/17) | convite é emitido/aceito pelo domínio que concede; Hub só apresenta estado quando o contrato permite |
| Biblioteca de **projetos/jogos/assets**, IDE, Studios, build, publicação, Asset Store, Game Store, Launcher | **Lunet Hub** (este Product) | domínio próprio; catálogos expostos por contrato de Catalog (17) |
| Identidade/audience, registry derivado, transporte e envelope de Sync/Blob/Job | **Plataforma Eco** (17) | contratos comuns; não ganha autoridade de domínio por transportar a chamada |
| Grant para projeto, asset, BuildRecord ou destino de criação | **Lunet / autoridade do recurso** (17) | request/inspect/revoke seguem contrato comum; organização Mai pode solicitar/delegar, mas não emite acesso sobre recurso Lunet por si; criação é autorizada no destino antes de existir projeto |
| Framework, Runtime | **Lunet.Framework/Runtime** | independentes; jogo publicado carrega-os, nunca o Hub |
| Toolchain remota (executor para Mai) | **indefinido** (14 proíbe decidir sem prova) | DP-LUN-09 |

Fronteira nuclear: **o Lunet Hub funciona sem o Hub do Eco** para abrir, programar, compilar, executar, gerar APK e instalar jogos de arquivo (NN-003/023). O Hub do Eco pode abrir o Lunet; o contrário (Lunet exigir o Hub) é proibido. Capacidades que dependem de rede (loja, aquisição, sync, colaboração) degradam explicitamente.

### 2.1 Divisão em binários (H1) — registrada, não decidida
- **H1a (um APK):** `io.lunet.studio` com modos criador/jogador. + atualização única, - jogador carrega IDE e Roslyn, superfície de ataque e tamanho maiores (APK do Lunet já ~88–94 MB no insumo, ROADMAP LUNET-535).
- **H1b (apps separados):** Lunet Hub (biblioteca/lojas/launcher leve) + Lunet IDE (pesado). + jogador sem IDE (LUN-E05 "não precisa IDE"), + atualização independente; - duas assinaturas/continuidade de identidade, pacote atual não pode quebrar atualização (18).
- **H1c (APK único com feature split, módulos sob demanda):** meio-termo, depende de limites de instalação por módulo; **[não testado]**.
**Prova exigida antes de decidir:** tamanho, tempo de partida, permissões e continuidade de atualização por assinatura (18: "Não renomear ... assinatura"). Sem prova, o dossiê não escolhe (ver DP-LUN-04).

## 3. Componentes novos propostos (G2 por fatia; **não** autorização)
Cada um só nasce com NN-022 respondido (complexidade removida, consumidores reais, contrato, custo, saldo) e dentro do Lunet (feature nasce no Product, ADR-0011):
1. **Domínio de catálogo e direitos** (`Lunet.Catalog`/`Lunet.Rights`?): Asset/Game/Release/Listing/Ledger, puro, testável em A. Não é "shared"; pertence ao Lunet.
2. **BuildRecord** em `Lunet.Core`: persistir hash/proveniência (extensão de `PlayableRevision`/`OfflineGameApkBuilder`).
3. **SigningIdentity** exportável/backup, em `Lunet.Android` (nativo) com porta em Core.
4. **Cliente de catálogo** (`ICatalogClient`) com adaptadores: arquivo local (offline/teste) e rede (contrato Eco 17). Teste de consumidor real = Lunet; Mai pode ser segundo consumidor via capability (não via código).
5. **Capabilities do Lunet** (ver [07](07-Integracoes-seguranca-e-direitos.md) §3), registradas no `LunetCapabilityHost` existente.
6. **Launcher** (módulo do Lunet Hub): instalação por `PackageInstaller`, verificação, saves.
**Rejeitado agora:** extrair `Ecosystem.Ui`/Data Studio para plataforma sem segundo consumidor (LUNET-532 permanece aberto; ver [09](09-Confronto-e-decisoes.md)).

## 4. Dados e persistência
### 4.1 Mapa de autoridades
| Dado | Autoridade | Forma | Portabilidade |
|---|---|---|---|
| Projeto (fontes, conteúdo, manifesto `lunet.json`) | pasta do projeto | arquivos | ZIP (`LunetProject.ExportZip`), Git, SAF **[main]** |
| Biblioteca global de assets | `ReusableAssetLibrary` (raiz local) | versões imutáveis + manifesto com SHA-256 | ZIP por versão (`ExportZip`) **[main]** |
| Preferências, recentes, fixados | `LauncherPreferences` (fora dos projetos) | JSON | export de configurações **[lacuna]** |
| Notas/sessão do editor, rascunhos | `EditorSession` + `AutosaveJournal` (privado) | diário | recuperação **[main]** |
| Build | `.lunet/builds` + (proposto) `BuildRecord` | arquivo + registro | **[lacuna]** registro |
| Chave de assinatura por jogo | Android Keystore (alias `lunet-game-<GameId>`) | não exportável | **[lacuna]** backup |
| Conta e autenticação; catálogo de Products | **Identidade Eco; Catálogo Eco** | contratos 17 | `Identity`, `Catalog`, `Sync` e `Blob` (17) |
| Operador/autoridade técnica do catálogo comercial e entitlement de jogos/assets; armazenamento do entitlement | **A definir em ECO-DP-07** | 17 §ECO-DP-07; Hub DP-03 e Lunet DP-LUN-10 remetem à mesma pergunta | nenhuma escolha de provider, backend ou persistência neste dossiê |
| Biblioteca de jogos/listings e autoridade do domínio Lunet | **Lunet Hub** | contratos 14/17; catálogo de jogos é domínio Lunet, distinto do catálogo Eco de Products | catálogo/Resource/Sync/Blob conforme 17; instalação confirmada pelo SO |
| Instalados no aparelho | Launcher (estado local) | local | reinstalação a partir do catálogo |
| Saves | dados do jogo (`ISaveStore`) | texto K/V | export/import por jogo; sync só se contrato permitir |
Cache/índices declaram a fonte (NN-001): busca de assets e catálogo derivam do manifesto/servidor. A identidade Eco resolve a conta; não se deve inferir dela o emissor de entitlement. A fonte autoritativa, operador e persistência de entitlement comercial continuam pendentes de ECO-DP-07.

### 4.2 Gravação e consistência [main]
Escrita atômica (`AtomicFile`), **gravação verificada** (releitura), migração de pasta com verificação de árvore e bytes antes de trocar e preservação da origem (`ProjectFolderMigration`), diário privado de autosave com recuperação, proteção contra edição externa. Importações de ZIP com limites (256 MiB, 10.000 entradas, `ProjectZipImporter.cs:8-10`) e recusa de links/caminhos ambíguos. Dado perdido silenciosamente é defeito (auditoria 26/11).

### 4.3 Compatibilidade e migração
- Formato do projeto: `FormatVersion = 1` (`ProjectManifest.cs:9`). **PROPOSTA:** campos novos (`DeveloperId`, `Release`, ledger) entram como extensões em `Extra`/arquivos próprios; leitura de projetos existentes **nunca** os reescreve sem ação; qualquer migração com backup, dry-run e rollback (SPEC §22 recuperação). Preservar `GameId`, `PackageId` e assinatura (ADD-0038/18).
- Importação de projeto de outro lugar: validação de manifesto, jamais sobrescrever (§4.2).
- **Renomeação pública** (Lunet2D → Lunet Hub): não altera `io.lunet.studio`, `lunet2d`, tags `lunet2d-v*` nem pasta (18). Se o proprietário decidir mudar IDs, é item próprio com inventário de consumidores/CI/links/dados e rollback (18).
### 4.4 Recuperação
Cenários a provar (A, depois B/D): reinstalação do Lunet preserva projetos e **chaves** (hoje chave não preserva, §0 de 02); aparelho novo recupera biblioteca por conta Eco (17 Sync/Blob) **sem** exigir o Hub para abrir projetos locais; restauração de backup de chave; reparação de jogo `broken` sem perder saves; exclusão de conta preserva o que o usuário exportou.
Retenção e exclusão exigem regra explícita (17): **[lacuna]** para catálogo e entitlements.

## 5. Concorrência, tarefas e modelo de execução
Compilação, build e IA rodam fora do thread de UI e são canceláveis (padrão já adotado: busca cancelável, preview isolado em processo separado). Worker remoto para build/execução (Mai) segue o modelo Job (17): fila, lease, checkpoint, resultado único, **indisponibilidade explícita**; **não** é decisão deste dossiê (DP-LUN-09).
