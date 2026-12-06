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
| Entitlement (Lunet) | conta, asset/jogo, direitos | domínio Lunet; fronteira com eventual catálogo/comércio Eco requer decisão (DP-03/REV-004) | **fora do Hub**; não inferir direito de instalação/uso pela presença do produto na biblioteca |
| Conversa Eco | ID opaco, participantes tipados, revisão e referência de continuação | **lacuna: autoridade única de Mensagens precisa de contrato transversal** | Hub não retém histórico como autoridade nem cria réplica divergente |

## 2. Regras de domínio
1. Estado de instalação vem do SO, não de memória ou notificação; "instalado" só após confirmação de sessão+token+consulta do pacote [main] (`InstallationResultPolicy`, inv.).
2. Nenhum downgrade nem substituição de pacote com assinante diferente (`InstallationPolicy.cs:57-77`) [main].
3. Mapeamento nome público→ID técnico é dado do catálogo; nunca derivado do nome (corrige a fragilidade de `product.Id + "-v"`, H1).
4. Operação sensível revalida identidade, audience do cliente e grant emitido pelo domínio dono na hora; SSO autentica, mas cache não concede nem a sessão da conta vira permissão universal.
5. Contas nunca se mesclam; logout oferece manter/exportar/remover dados locais por consentimento.
6. Desinstalar ≠ excluir conta; revogar dispositivo ≠ apagar bytes já baixados.
7. Não anunciar "sincronizado" sem ACK persistido pelo domínio; perda de ACK → retry idempotente ([17](../../eco/17-Contratos.md)). O Hub só exibe revisão, pendência e idade recebidas; estado visual não confirma sync por si.
8. Mensagens têm uma autoridade e um histórico canônicos. Uma referência de conversa entre produtos é opaca e autorizada; o destino autentica-se em fluxo nativo e revalida audience, domínio e grants. O Hub não possui transporte ou memória de agente. O contrato e o serviço responsável permanecem em aberto. Indisponibilidade da conversa não bloqueia criação, edição ou jogo locais.

## 3. Máquinas de estado (de 12-Hub; transições propostas)
**Aplicação (por produto/dispositivo):** `desconhecido → não instalado | instalado`; `não instalado → instalável` (compatível e artefato resolvido); `instalável → baixando → verificando → aguardando SO → instalado`; qualquer passo → `falha` (com causa e ação); `instalado → atualização disponível → baixando…`; `incompatível` quando requisito/arquitetura não atende. Hoje [main] cobre "versão instalada desconhecida" e as etapas baixar→verificar→SO só para APK do Lunet.
**Sessão:** `visitante → autenticando → autenticada → expirada | revogada`; `autenticada → offline com dados autorizados` (não concede novas permissões remotas).
**Sync (por produto):** `não configurado → pendente → transferindo → atualizado (revisão confirmada) | conflito | bloqueado`.
**Convite (Hub como apresentador, domínio como autoridade):** `recebido → conta destinatária autenticada → aceito pelo domínio | rejeitado | expirado | revogado`; divergência de conta não transfere o convite sem confirmação explícita.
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
| Sync | exibe estado; não executa sync dos produtos | [lacuna] |
| Blob | transferência de artefatos | [lacuna] (hoje GitHub, 128 MiB) |
| Event | recebe convites/notificações | [lacuna] |
| Invitation | mostra/aceita; domínio dono concede | [lacuna] |
| Job | **fora do papel do Hub** | n/a |
Chamada: identidade, audience, versão, correlation ID; mutação com idempotency key ([17]). Reconciliar `host-api.v1`/capabilities/permissões antes de congelar wire format (17). **Deep links:** formato por produto é contrato do produto, registrado no catálogo; o Hub não conhece rotas internas (NN-007). **Fronteira Lunet Hub:** o Hub entrega ao Lunet apenas "abrir"; reservas em [01](01-Identidade-fronteiras-e-visao.md) §4.
**Transporte não-Android [lacuna L7]:** ADR-0027 não se estende; desktop exige decisão própria (ADR novo).
