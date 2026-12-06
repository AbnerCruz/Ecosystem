# 07 — Integrações, contratos, segurança, direitos, entitlements e build offline

Normas: [17-Contratos](../../eco/17-Contratos.md) (fonte única candidata para mensagens, identidade/principal de agente, grants, rights/provenance, ResourceRef, Capability, Job e transporte; contratos lógicos, **não** API publicada), [Host API v1](../../contracts/host-api.v1.json), [catálogo de permissões](../../contracts/permissions.json), [`capabilities/text.inspect.json`](../../contracts/capabilities/text.inspect.json) (forma de um contrato real), NN-006/007/016. **Este documento não inventa contrato paralelo**: o que segue é a *superfície lógica proposta* que, em G2, vira contrato conforme `capability-contract.schema.json`; Mensagens Eco, autoria `lunet.project.create` e formato de artefato estão detalhados em [13](13-Mensagens-Eco-e-capabilities.md).

## 1. Mapa das responsabilidades de 17 para o Lunet
| Responsabilidade (17) | Uso no Lunet | Autoridade | Estado |
|---|---|---|---|
| Identity (authenticate/refresh/revoke/profile/device) | conta Eco opcional para loja, sync, colaboração, aquisição | identidade Eco | **[lacuna]**; hoje só Host IPC local por pareamento (`EcosystemIpcProtocol` Pair/Challenge/Open) |
| Catalog (list/resolve product/version/platform/artifact) | catálogo de **assets e jogos**; distinto do catálogo de **Products** do Hub | catálogo assinado; para jogos/assets, domínio Lunet | **[lacuna]** |
| Resource (resolve/list/export/ref) | referência a projeto/asset/build/jogo por provider/tipo/ID/revisão, nunca caminho | domínio dono (Lunet) | parcial local (GameId) |
| Capability (discover/describe/invoke/cancel/status) | exposição de operações a Mai e outros | provider (Lunet) | **[main]** Host + só `text.inspect` |
| Grant (request/issue/inspect/revoke) | concessão de projeto/assets/orçamento a agentes | autoridade do recurso (Lunet) | **[main]** modelo de sessão com grants; UI de concessão em `ConnectionsView` |
| Sync (push/pull delta/snapshot/conflicts) | projeto entre aparelhos (revisões Git ou delta), saves se permitido, biblioteca | domínio+réplicas | **[lacuna]** |
| Blob (reserve/upload/verify/commit/download) | assets e builds (pesados), com checksum/scan | storage autorizado | **[lacuna]**; assets e jogos são o maior consumidor de Blob |
| Event | status de submissão/moderação, atualizações | domínio emissor | **[lacuna]** |
| Job | build remoto/execução para agentes sem aparelho | executor autorizado | **[lacuna]**; DP-LUN-09 |
| Invitation | convite a projeto/equipe | domínio que concede | **[lacuna]**; papéis próprios por projeto (06 de eco-foundation) |

Regra de ouro (17): "vínculo de conta não concede acesso cruzado"; "serviço não consulta SQL de outro produto"; "Hub não repassa tokens".

## 2. Hub do Eco ↔ Lunet Hub
- Hub abre Lunet Hub; mostra versão/compatibilidade instaladas ([12](../../eco/12-Hub.md) HUB-02). Contexto de conta é fornecido por contrato (17), **não** por token repassado.
- Sem Hub: Lunet funciona (NN-003/023). Teste de standalone (nível A/B): subir o Lunet sem o serviço do Hub e completar UJ-C1 e UJ-C7 de [04](04-UX-acessibilidade-e-jornadas.md).
- O Android já tem cliente de Host do lado Lunet (`EcosystemHostClient`, `MainActivity.EcosystemIpc.cs`) com política de confiança (`AndroidBindingTrustPolicy`); a evolução para conta Eco precisa **reconciliar** esse caminho com a identidade Eco, sem criar segunda autoridade de identidade (NN-001).

## 3. Consumo por Mai via capability (sem dependência direta)
**Requisito:** LUN-E06 (14) — Mai descobre framework/toolchain/asset/project/build/test **autorizados** e gera produto real no executor disponível; **não** usar biblioteca alternativa para maquiar resultado; ausência de ferramenta vira dado, não gambiarra (MAI-E03 em [15](../../eco/15-Mai.md)).
Mecanismo: Mai **não** referencia código Lunet (NN-002/NN-007); descobre capabilities pelo registry derivado e invoca com grants. Superfície lógica **PROPOSTA [candidata]** (nomes provisórios; cada uma com ID estável, versão, entradas, saídas, erros, permissões, lifecycle, compatibilidade — NN-006):
| Capability (provisória) | Efeito | Permissões do catálogo | Lifecycle | Erros-chave |
|---|---|---|---|---|
| `lunet.project.open@1` | resolve projeto por GameId/revisão no Context | `fs.read` | session | NOT_FOUND, NO_GRANT |
| `lunet.project.create@1` | cria novo projeto/template em destino autorizado; ownership inicial e solicitante são explícitos | `fs.write` + grant para destino/ação | stateless | NO_GRANT, INVALID_INPUT, CONFLICT |
| `lunet.project.read@1` / `lunet.project.edit@1` | ler/propor edições com hash base (diff com desfazer, reuso de `LunetAiEditSafety`) | `fs.read` / `fs.write` + `agent.act` | stateless | CONFLICT (hash), INVALID_INPUT |
| `lunet.build.record.read@1` | lê BuildRecord/ledger autorizados por recurso e revisão | `fs.read` | stateless | NOT_FOUND, NO_GRANT, REVISION_EXPIRED |
| `lunet.project.search@1` | busca textual/símbolos (reuso de `LunetAiProjectFiles.Search`) | `fs.read` | stateless | — |
| `lunet.build.compile@1` | compila e devolve diagnósticos (Roslyn) | `execute.code` | long-running | EXECUTION_FAILED, CANCELLED |
| `lunet.test.run@1` | roda testes do projeto (**[lacuna]**: runner de usuário não existe) | `execute.code` | long-running | UNSUPPORTED |
| `lunet.build.package@1` | gera APK offline e BuildRecord; entrega somente após commit verificado como Blob/ResourceRef com hash, target, toolchain, revisão, direitos/proveniência e ownership explícitos | `execute.code` + `fs.write` | long-running | SIGNER_LOST, INCOMPATIBLE_RUNTIME, ARTIFACT_INCOMPLETE, HASH_MISMATCH, UNAVAILABLE |
| `lunet.assets.search@1` / `lunet.assets.import@1` | descobre e instala assets autorizados por entitlement comercial quando exigido, licença/direitos e grant por projeto/finalidade, atômico | `network.access`(busca remota) + `fs.write` | session | LICENSE_*, NO_GRANT, HASH_MISMATCH, CONFLICT_PATHS |
| `lunet.run.headless@1` | executa o jogo em `HeadlessGameRunner`/servidor e devolve resultados | `execute.code` | long-running | UNAVAILABLE |
Pontos de design: (i) **uma permissão `publish`** (publicar release na loja) não existe no catálogo; criar exige decisão (NN-011) — DP-LUN-10 inclui. (ii) Grants de leitura/edição incidem em recurso/projeto, não só em conta (17). Criação não possui ainda projeto preexistente: exige grant explícito sobre o destino e ação `project.create`; daí em diante, o novo ResourceRef/Lunet Project recebe owner identificável e concessões próprias, sem herdar acesso da organização Mai automaticamente. Essa exceção não altera quem emite o grant: é a autoridade do recurso/destino. (iii) Orçamento e proveniência de cada chamada por `Grant`/`Job`. (iv) Ações irreversíveis (publicar, assinar release) **nunca** herdadas por agente (`agent.act` "nunca herdado por padrão", `package.install` "não herdada por agentes/plugins" [main]). (v) Executor remoto: só se provado; senão, "aguardar disponibilidade sem fingir execução" (07-Composicao, candidata). (vi) Entitlement comercial/autorização de acesso à loja não substitui grant sobre recurso nem licença/direito de derivação: Fantasy pode produzir material privado/custom quando a autoridade Lunet concede leitura e a finalidade/direitos permitem; isso não confere entitlement de loja, redistribuição ou publicação. Titular de pasta, proprietário do projeto/recurso e provedor de um serviço são papéis distintos; o provedor transporta/invoca, mas não adquire autoridade sobre o recurso.
**Prova (níveis):** A com agente simulado e Host em processo; B com dois processos (Mai de teste ↔ Lunet Host) e teste de consumidor real; C com agente de IA real sobre um projeto Lunet pequeno gerando artefato; D (aparelho) **não alegado**.

**REV-007 (revisão #1101, snapshot anterior):** esta superfície lógica proposta agora nomeia criação, leitura do BuildRecord e saída recuperável para cobrir os elos anteriormente não especificados. A correção documental não cria capability executável, não decide o dono de executor/serviço, transporte ou quem detém um projeto solicitado por organização, e não prova a entrega de APK. O revisor independente precisa validar se as ligações com 17-Contratos e o conjunto completo satisfazem a composição, sem autorrelatar o achado como encerrado.

### 3.1 Fantasy e Numa
- **Fantasy** (FAN-E05, 16): consulta regras/fontes/assets **autorizados** de um projeto Lunet e deriva ruleset sem conversor fixo; usa `lunet.project.read@1` e `lunet.assets.search@1`; segredos do mestre nunca entram no Lunet; derivação é autoria própria da Fantasy. Sem dependência direta.
- **Numa:** nenhum requisito de 14. Data Studio ↔ banco do Numa é INFERÊNCIA; só Extraction Review (NN-022) com segundo consumidor real.

## 4. Segurança
### 4.1 Ameaças e controles (proposta de modelo, a refinar no G2)
| Ameaça | Controle exigido | Estado |
|---|---|---|
| Jogo/asset malicioso baixado | verificação de assinatura e hash no cliente; revisão/moderação; análise estática/dinâmica no servidor (candidata); **não** executar código sem instalação consentida | **[lacuna]** |
| Execução de código do jogo com privilégio do Lunet | jogo é APK independente com UID próprio (SO isola); **não** executar `Game.dll` baixado dentro do processo do IDE/Launcher | **[main]** para jogos gerados; H3 **[não testado]** |
| Asset com malware/zip bomb/path traversal | limites e recusa de links/caminhos ambíguos (já em ZIP importer `:8-10`); extensão a assets baixados | **[main]** parcial |
| Código de plugin | adiado; quando existir, "código executável confiado pelo usuário", permissões declarativas, sem prometer sandbox perfeita (SPEC §14) | **[lacuna]** |
| Token Git e token de cloud build no arquivo privado do app | mover para Keystore (ADR 0010 risco 3) | **[lacuna]**; ROADMAP |
| Prompt injection/exfiltração por agente | grants por projeto, `agent.act` nunca herdado, saída sem segredos, ações irreversíveis exigem usuário | **[main]** parcial (IA do editor); Mai **[lacuna]** |
| Confused deputy / token passthrough | audience por cliente, nunca repasse (17, MCP security) | **[lacuna]** |
| Chave de assinatura perdida/roubada | backup do criador; revogação e rotação com plano de continuidade de identidade do app | **[lacuna]** |
| Chave de dev pública (`lunet-dev.keystore`) usada em canal Stable | ADR 0004 prevê chave de release em segredo de CI; AGENTS: publicação com chave de teste proibida | **[não testado]**; DP-LUN-06 |
| Saves/telemetria de jogador | sem telemetria obrigatória (SPEC §2); saves sincronizam só se contrato do jogo permitir | **[main]** princípio; sync **[lacuna]** |
### 4.2 Privacidade
Conta e dados online só quando o usuário opta; código-fonte privado por padrão (14); dados do usuário **não** treinam modelos sem consentimento explícito (referência Unity 1.1.l como boa prática); exclusão e retenção exigem regra explícita (17) **[lacuna]**.

## 5. Direitos, licenças e proveniência de assets (jogos como produtos)
**FATO [main]:** a biblioteca local guarda `Author`, `License` (texto livre ≤120 caracteres), `Attribution` e SHA-256 por arquivo ([02](02-Auditoria-interna.md) §2.7). **Lacunas:** licença não estruturada, sem permissões de redistribuição, sem vínculo asset→jogo/versão, sem notices de terceiros no APK, sem inventário de componentes do runtime.
**Requisitos propostos (concretos em [10](10-Especificacao-de-requisitos.md)):**
1. **Vocabulário de licença** estruturado (identificador SPDX quando existir + termos próprios), com campos: uso comercial, modificação, **redistribuição embutida em jogo**, atribuição, share-alike/copyleft, validade territorial; licença "Proprietária da loja" para assets pagos.
2. **Ledger de proveniência por Release:** lista (asset id, versão, hash, licença, origem, aviso exigido); calculada na hora do build a partir dos arquivos efetivamente usados (**não** do que está na biblioteca). O relatório de auditoria pode ser anexado à revisão de domínio via operação genérica `evidence.attach` de 17, com grant na revisão-alvo; anexar não publica nem aprova release. Ele referencia revisão e ledger/escopo inspecionados e mantém o histórico da evidência associada ao alvo/revisão original. Se mudar revisão, origem, ledger, escopo ou grant antes da confirmação, preservar a evidência histórica como stale/conflitante e não aplicar à revisão nova. Se uma dessas bases mudar depois da confirmação, preservar o registro histórico, invalidar leituras/reusos futuros da evidência para a decisão atual e exigir nova inspeção e anexação autorizada; nunca reanexar ou atualizar silenciosamente. A revisão e publicação continuam sob decisão/autorização separada da autoridade Lunet; derivado não vira publicação por associação.
3. **Notices de terceiros:** o build produz arquivo de avisos (assets + componentes do Framework/Runtime: Box2D.NET, SharpGLTF etc., a inventariar) e o empacota no APK; recusa publicar sem eles quando exigido (referência Unity 1.2.a, Defold, Godot).
4. **Bloqueio de publicação** quando o ledger tem pendência (`LICENSE_UNKNOWN`/`LICENSE_INCOMPATIBLE`); aviso para licenças copyleft incompatíveis com a política da loja (referência Unity 1.2.b).
5. **Direito de uso ≠ redistribuição:** entitlement comercial pode autorizar acesso/uso do produto segundo os termos do provedor; grant da autoridade Lunet permite ações sobre o recurso; licença/direitos determinam os usos e redistribuição permitidos. Nenhum desses sinais substitui os demais. Revenda/redistribuição exige direito explícito no manifesto da versão. Derivação Fantasy privada/custom pode ocorrer com grant e direitos compatíveis sem entitlement de loja e não implica publicar.
6. **Proveniência de IA:** assets gerados por IA registram origem (modelo/provedor) e restrições conhecidas; **sem** decidir política legal (DP-LUN-07).
7. **Licença do Lunet:** `LICENSE.md` do Lunet é proprietária provisória e **permite distribuir jogos criados** com os componentes embarcados (item 2.3). A inclusão de terceiros na loja exige termos de publicador **[lacuna]**; **não** decidir aqui (DP-LUN-12).

## 6. Build offline Android, assinatura e entitlements
**Pipeline [main]:** `Game.cs`+`Content` → Roslyn → `Game.dll` → `OfflineGameApkBuilder.Build` (`Core/OfflineGameApkBuilder.cs:37`; template do runtime; patch de manifesto/orientação) → alinhamento → assinatura (`AndroidGameApkSigner`, chave RSA 2048 por GameId no Android Keystore) → APK. Fallback cloud (ADR 0010) é opcional e usa token do usuário, **nunca** código no Ecosystem.
**Garantias já declaradas/testadas [teste-declarado]:** `ValidPackage` rejeita ids inválidos (`:129`), orientação, zip-align (`OfflineApkZipAlignmentTests`), regressão do signer, jornada no emulador (CI, nível B headless/emulador, **não** aparelho).
**Lacunas e exigências para jogos como produtos:**
1. **BuildRecord** (hash do APK, toolchain, revisão-fonte, diagnósticos, signer fingerprint, notices) persistido e assinável; reprodutibilidade quando viável.
2. **Chave do criador exportável/backup** (padrão de mercado, [03](03-Pesquisa-externa-e-comunidades.md) §2.2) ou plano de continuidade: perder a chave impede atualizar o jogo instalado com a mesma identidade; **risco alto** hoje (assinatura presa ao Keystore do aparelho; reinstalação apaga). DP-LUN-06.
3. **AAB** e chave de release do usuário para Play (Fases 9–10) **[lacuna]**.
4. **Verificação no cliente:** o Launcher recalcula hash e confere assinatura/fingerprint conforme o Listing antes de instalar; instalação por `PackageInstaller` com consentimento do sistema (permissão `package.install`; H3).
5. **Entitlements:** a autoridade comercial, o operador e o provider técnico para catálogo/entitlement de jogos e assets permanecem por decidir em ECO-DP-07 de 17 (referenciada também por Hub DP-03 e Lunet DP-LUN-10). Identidade Eco autentica a conta, mas não estabelece por si só a autoridade do entitlement; Lunet mantém autoridade sobre seus listings e o estado de domínio dos jogos. O APK instalado **não** carrega DRM implícito nem chaves de API da loja (Unity 1.4.a/1.5.b como boa prática); jogos podem consultar entitlement via contrato opcional após a decisão. Entitlement não é grant de leitura, licença de uso/redistribuição, nem direito de derivação: cada um permanece avaliado no domínio e finalidade correspondentes. Em desenvolvimento, provider que habilita tudo (SPEC §20) **apenas** em build de desenvolvimento; cuidado para que não vaze para o canal público (teste de arquitetura).
6. **Assinatura expirada/ausente nunca impede acesso a projetos** (SPEC §20; invariante §2.8 de [05](05-Dominio-e-estados.md)).
7. **Canais:** `ReleaseChannel` (SPEC §21) separa dev/beta/stable **do jogo**; o estágio **do Lunet** (alfa/beta/dev/estável) é do proprietário (ADD-0034), o agente só incrementa número.
