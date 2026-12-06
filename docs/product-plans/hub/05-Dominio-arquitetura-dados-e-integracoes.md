# 05 — Domínio, arquitetura, dados e integrações

Tudo **[candidata]** salvo indicação. Arquitetura técnica final é condicionada a provas (T2/T3 de [18](../../eco/18-Transicao.md)); este documento delimita responsabilidades, não impõe tecnologia (NN-005/NN-020).

## 1. Entidades
| Entidade | Atributos-chave | Autoridade | Retenção |
|---|---|---|---|
| Conta | ID estável não baseado em e-mail, perfil, método de auth | Identidade Eco | até exclusão solicitada + janela legal (**[lacuna]**) |
| Dispositivo | ID, nome, plataforma, última atividade, estado de revogação | Identidade Eco | enquanto conta |
| Sessão | ID, dispositivo, audience, expiração, estado | Identidade Eco | curta; refresh no cofre do SO; autenticação não autoriza operações de domínio |
| Produto | ID técnico + nome público, plataformas, requisitos | Catálogo | n/a |
| Versão/Release | número, canal, notas, data | Catálogo | n/a |
| Artefato | URL, hash SHA-256, tamanho, plataforma, assinatura/pin | Catálogo (assinado) | n/a |
| Instalação | produto, versão de pacote, signatário, local | SO (leitura) | local |
| Convite | emissor, conta destinatária, recurso, papel solicitado, expiração, estado | domínio dono | até expirar; aceitar/rejeitar é operação no domínio, mesmo quando descoberta/aviso venha do Hub |
| SyncState (por produto) | pendências, última revisão confirmada, conflitos | domínio e réplicas | cache local do Hub é projeção datada, sem autoridade |
| Entitlement (Lunet) | conta/principal, item, escopo de direito, origem e revisão | autoridade ainda pendente: ver ECO-DP-07 na [tabela de DPs em 17-Contratos](../../eco/17-Contratos.md#pendências-técnicas-sem-duplicar-decisões) e DP-03 | **fora do Hub**. Catálogo de releases do Product não é listing de comércio e não prova compra/licença/direito; presença na biblioteca só autoriza descobrir/instalar o cliente distribuído, sujeita ao SO, não uso de asset/jogo |
| Conversa Eco | ID opaco, participantes tipados, revisão e referência de continuação | **lacuna: autoridade única de Mensagens precisa de contrato transversal** | Hub não retém histórico como autoridade nem cria réplica divergente |

## 2. Regras de domínio
1. Estado de instalação vem do SO, não de memória ou notificação; "instalado" só após confirmação de sessão+token+consulta do pacote [main] (`InstallationResultPolicy`, inv.).
2. Nenhum downgrade nem substituição de pacote com assinante diferente (`InstallationPolicy.cs:57-77`) [main].
3. Mapeamento nome público→ID técnico é dado do catálogo; nunca derivado do nome (corrige a fragilidade de `product.Id + "-v"`, H1).
4. Operação sensível revalida identidade, audience do cliente e grant emitido pelo domínio dono na hora; SSO autentica, mas cache não concede nem a sessão da conta vira permissão universal.
5. Contas nunca se mesclam; logout oferece manter/exportar/remover dados locais por consentimento.
6. Desinstalar ≠ excluir conta; revogar dispositivo ≠ apagar bytes já baixados.
7. O produtor publica `Sync.status(scope, revision)` como projeção datada, com revisão e instante/origem verificáveis; Hub só consome e projeta. Produtor indisponível ou status vencido significa desconhecido/última verificação, nunca sucesso nem ACK inferido. Não anunciar "sincronizado" sem confirmação persistida pelo domínio; perda de confirmação → retry idempotente ([17](../../eco/17-Contratos.md), matriz candidata X10–X12).
8. Mensagens têm uma autoridade e um histórico canônicos. Uma referência de conversa entre produtos é opaca e autorizada; o destino autentica-se em fluxo nativo e revalida audience, domínio e grants. O Hub não possui transporte ou memória de agente. O contrato e o serviço responsável permanecem em aberto. Indisponibilidade da conversa não bloqueia criação, edição ou jogo locais.

## 3. Máquinas de estado (de 12-Hub; transições propostas)
**Aplicação (por produto/dispositivo):** `desconhecido → não instalado | instalado`; `não instalado → instalável` (compatível e artefato resolvido); `instalável → baixando → verificando → aguardando SO → instalado`; qualquer passo → `falha` (com causa e ação); `instalado → atualização disponível → baixando…`; `incompatível` quando requisito/arquitetura não atende. Hoje [main] cobre "versão instalada desconhecida" e as etapas baixar→verificar→SO só para APK do Lunet.
**Sessão:** `visitante → autenticando → autenticada → expirada | revogada`; `autenticada → offline com dados autorizados` (não concede novas permissões remotas).
**Sync (por produto):** o produtor publica `Sync.status(scope, revision)` com carimbo de verificação, origem e última revisão confirmada; estados candidatos `não configurado → pendente → transferindo → atualizado (revisão confirmada) | conflito | bloqueado`. Status ausente, velho ou produtor indisponível é desconhecido/última verificação, não sucesso; Hub não sincroniza nem arbitra.
**Convite (Hub como roteador/apresentador, domínio como autoridade):** `recebido → autenticação da conta destinatária → app destino ausente? instalar → retorno ao deep link/convite → domínio valida → aceito | rejeitado | expirado | revogado | indisponível (pendente/retomável)`. Domínio offline/indisponível é falha transitória: preservar referência e estado pendente para retry/retomada, sem conceder acesso. Expirado ou revogado é rejeitado; conta destinatária divergente também é rejeitada sem vazar conteúdo. Transferência não é ação do Hub nem é permitida por mera confirmação do usuário; só o domínio pode emitir/modificar outro convite após autenticação e autorização próprias segundo sua política. Catálogo declara destino/deep link registrado pelo produto; Hub preserva referência opaca e reapresenta/retoma o convite após instalação e login, sem conceder membership ou papel. Contrato lógico e cenário ECO-X10 em [17](../../eco/17-Contratos.md#matriz-candidato-de-integração-e-falhas), dono operacional e formato publicados continuam candidatos.
**Continuidade de conversa (se contrato for aprovado):** `referência recebida → destino autenticado → grant revalidado → histórico acessível na revisão autorizada`; falha de identidade, audience, grant, rede ou domínio bloqueia com estado claro, sem servir cópia local obsoleta.
**Falhas modeladas:** rede, DNS, certificado, quota/disco, hash divergente, assinatura incompatível, consentimento negado, permissão de instalação revogada, IdP indisponível, token revogado, catálogo expirado/ inválido (assinatura), dado do GitHub limitado por rate limit (60/h sem token, `HubLoader.cs:6-7`).

## 4. Arquitetura proposta (separação de responsabilidades)
```
Produtos (Numa, Lunet, Mai, Fantasy)  <-- independentes, abrem/editam/salvam sem o Hub
        ^ grants/contratos (NN-006/007/016), deep links autorizados
Hub do Eco (cliente Android + desktop)
   UI  |  Núcleo do Hub (catálogo, download, verificação, política de instalação, biblioteca)  |  adaptadores por plataforma (PackageInstaller / instalador desktop)
        v  Serviço Eco (identidade, catálogo assinado, blob, sync, convites)  -- opcional para o essencial dos produtos
        v  Fallback independente: GitHub Releases (NN-023)
```
- **Hub não é proxy obrigatório** ([06 proposta](../../proposals/eco-foundation/06-Plataforma-dados-sync.md)); produtos falam com o Serviço Eco diretamente (SDK/contrato), usando o Hub só para descoberta e abertura. Hipótese **H5** (INFERÊNCIA): "serviço Eco ≠ app Hub".
- **Reuso (após auditoria, [02](02-Auditoria-interna-por-subsistema.md) §10):** núcleo do Hub herda `Hub.Core` (downloader, política, cache). Extração de núcleo multiplataforma para `platform/` exige NN-022 (consumidor real: Android e desktop do próprio Hub **não bastam**; não é segundo consumidor de outro Product). **PROPOSTA:** manter dentro de `apps/hub` até haver consumidor externo.
- **Subsistemas candidatos:** Catálogo (leitor + verificador de assinatura), Biblioteca (estado local), Transferência (download retomável), Instalação (política + adaptadores), Identidade (cliente OIDC), Atividade (convites/sync), Host/Grants (reuso do existente). O Timeline/RoadmapReader/Painel **não** é subsistema de usuário (DP-02).
- **Dependências proibidas:** produto→Hub em código/manifesto (CHK-ARCH-REFS) [main]; `if host==Hub` em tools (NN-007); Hub→internos de produto (lê só contratos). Fiscalização nova necessária para dependência efetiva de runtime ([06](06-Seguranca-privacidade-desempenho-e-operacao.md) §6).
- **Ownership:** Hub possui biblioteca local, cache de catálogo, preferências do Hub e logs de transferência; não possui conteúdo, conta, catálogo, entitlements.

## 5. Dados, persistência e portabilidade
| Dado no Hub | Local hoje [main] | Proposta |
|---|---|---|
| Snapshot de leitura | `FilesDir/hub-snapshot.json` (MainActivity) (inv.) | substituir por cache de catálogo com idade e assinatura |
| APK baixado | `CacheDir/hub-artifacts/` privado | idem + retomável |
| Marcador de instalação | `FilesDir/hub-install.json` (`HubInstaller.cs:18`) | manter |
| Pareamento IPC | `FilesDir/ecosystem-ipc-pairings-v1.json` | manter |
| Sessão/refresh | — | cofre do SO (Keystore/DPAPI equivalente); nunca em arquivo plano |
| Preferências | — | comuns × por dispositivo (HUB-05) |
**Migração:** o Hub atual "não guarda dados do usuário: só lê e mantém um cache" (docs/assinatura-de-desenvolvimento.md); migração = descartar cache, preservar `hub-install.json` e pareamentos. Nenhum dado do usuário a migrar **[main]**. Compatibilidade de pacote: manter `applicationId` e assinante do Hub atual senão atualização falha (lição F-Droid, [03](03-Pesquisa-externa-e-comunidades.md)); renomear exige estratégia (DP-08). **Recuperação:** reinstalar o Hub + entrar recupera biblioteca (J4); exportação de conta (HUB-06). Backup do trabalho dos produtos é responsabilidade deles.

## 6. Autonomia dos produtos (NN-003/NN-023) — o que o Hub deve provar
(i) Numa e Lunet abrem, editam e salvam offline sem Hub nem conta; (ii) instalar/atualizar pelo canal independente continua possível; (iii) integração Hub↔produto só por contrato/grant; (iv) IPC com o Hub é opcional (Lunet implementa Host API in-process, P5-5); (v) sync/conta são capacidades dos produtos via Serviço Eco, não do app Hub. Lista do "domínio essencial" por produto sem conta/rede: **[lacuna] L4** (a produzir com os donos dos produtos).

## 7. Integrações e contratos
Sem inventar contrato paralelo: tudo referencia [17-Contratos](../../eco/17-Contratos.md).
| Responsabilidade (17) | Papel do Hub | Existe? |
|---|---|---|
| Identity | cliente OIDC; nunca guarda senha | [lacuna] |
| Catalog | consome `list/resolve product/version/platform/artifact` | [lacuna] (hoje GitHub) |
| Capability/Grant | Host local (Android) + abertura | [main] parcial (`host-api.v1`, ADR-0024/0027) |
| Resource | referências para deep link, nunca caminho/e-mail | [lacuna] |
| Sync | consome `Sync.status(scope, revision)` publicado por cada produtor e projeta idade/origem; não executa sync | candidato em [17, ECO-X12](../../eco/17-Contratos.md#matriz-candidato-de-integração-e-falhas); donos de serviço/transporte ainda pendentes |
| Blob | transferência de artefatos | [lacuna] (hoje GitHub, 128 MiB) |
| Event | recebe convites/notificações | [lacuna] |
| Invitation | roteia deep link, estado de instalação e retorno/retomada do convite; domínio dono aceita e concede membership/papel | candidato em [17, ECO-X10](../../eco/17-Contratos.md#matriz-candidato-de-integração-e-falhas); formato e dono operacional ainda pendentes |
| Job | **fora do papel do Hub** | n/a |
Chamada: identidade, audience, versão, correlation ID; mutação com idempotency key ([17]). Reconciliar `host-api.v1`/capabilities/permissões antes de congelar wire format (17). **Deep links/convites:** cada produto registra no catálogo seu destino de abertura/convite. Se o destino ainda não estiver instalado, Hub preserva a referência opaca, orienta instalar e retoma o fluxo após login; o domínio emissor valida novamente e concede membership/papel. O Hub não conhece rotas internas nem concede direitos (NN-007; cenário candidato [ECO-X10](../../eco/17-Contratos.md#matriz-candidato-de-integração-e-falhas)). **Fronteira Lunet Hub:** o Hub entrega ao Lunet apenas "abrir"; reservas em [01](01-Identidade-fronteiras-e-visao.md) §4.
**Transporte não-Android [lacuna L7]:** ADR-0027 não se estende; desktop exige decisão própria (ADR novo).
