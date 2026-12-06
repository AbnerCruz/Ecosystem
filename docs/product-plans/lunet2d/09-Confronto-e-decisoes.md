# 09 — Confronto crítico e decisões

Princípio: contradições com documentos normativos são **apontadas, não resolvidas por este dossiê**. Quando a resolução exige o proprietário (direção, contrato, segurança, autoridade; NN-011), vira **decisão pendente proposta (DP-LUN-NN)**: fica registrada aqui como PROPOSTA; **nenhuma entrada foi criada em `decisions.json`** (fora da pasta autorizada desta missão) e nenhum agente responde por ele. A transcrição para o portal/decisions.json cabe ao integrador da missão.

## 1. Contradições e tensões (FATO, com fonte)
| ID | Contradição | Fontes | Efeito |
|---|---|---|---|
| C1 | **Nome/escopo:** "Lunet Hub" (loja, launcher, conta) × "Lunet IDE é o único produto atual" × "Lunet2D" (pasta, `ecosystem.json:19`, descrição "jogos 2D") × SPEC "2D only"/"Lunet2D" | ADD-0038, 14 × ADR 0014 §1, `ecosystem.json:18-22`, SPEC | ADD-0038 prevalece (decisão do proprietário); ADR/SPEC/ecosystem.json precisam ser reconciliados na fase de código, **não agora** |
| C2 | **Loja:** SPEC §21 "Não implemente a loja agora. Apenas prepare metadata" × 14/ADD-0038 (Asset Store, Game Store, Launcher como alvo) | `SPEC.md:769-780`, 14 | cronologia: lojas só entram por fatia com G2; SPEC precisa ser revisada (autoridade local subordinada, MANIFEST §24) |
| C3 | **DEVICE × automação plena:** `apps/lunet2d/AGENTS.md` itens 6–7 ("PR com CI verde ... roteiro de teste no aparelho"; "só marque ✅ após validação do usuário"), ROADMAP "caixa [x] exige validação em aparelho", DEVELOPMENT §4 item 11 × ADD-0035 (DEC-0065) "sem etapa de validação no aparelho e sem aprovações; `known_issues`" e NN-017 | AGENTS local, ROADMAP regras, DEVELOPMENT §4 × AGENTS raiz, ADD-0035 | ROADMAP fica `[ ]` em quase tudo implementado; **estado real subestimado**; risco de agentes criarem validação humana pendente |
| C4 | **IA:** SPEC §16 manda consumir Agent Runtime compartilhado; código tem `Lunet.Ai` próprio (6,1 mil linhas) funcionando, Fase 8 "adaptar" 0/11 | SPEC §16, ADR-0033, `src/Lunet.Ai` | não trocar o loop sem paridade; unificação é incremental (ADD-0027) |
| C5 | **Entitlements:** SPEC §20 `Lunet.Entitlements`/`IEntitlementProvider` no Lunet × 14/17 (Entitlement com conta Eco, uma autoridade) | SPEC §20, 14, 17 | risco de duas autoridades (NN-001) |
| C6 | **Chave de assinatura do jogo:** SPEC §19 pede "geração/importação/proteção/verificação/backup" × código: chave no Keystore sem backup (`AndroidGameApkSigner.cs:10`) | SPEC §19, ADR 0004 | perda de identidade de atualização do jogo |
| C7 | **Chave pública de dev × política:** ADR 0004 usa `tools/lunet-dev.keystore` pública para builds do app; AGENTS raiz "Publicação com chave de teste continua proibida" | ADR 0004, AGENTS raiz §7 | aceitável para dev (já declarado "não aceito como Stable"); **uso real em release não auditado** |
| C8 | **Plugins:** SPEC §14 "requisito fundamental" × zero código; ROADMAP Fase 6 0/8; lojas e mercado de plugins dependem disso | SPEC §14 | adiar (DP-LUN-08) |
| C9 | **ADR 0010 "decisão provisória"** (cloud APK com token do usuário, estável identidade não resolvida) × Fase 9 offline já implementada | ADR 0010 | ADR não registra superação do item 1 ("ainda não existe packager local") |
| C10 | **Processo local:** AGENTS local manda "ordem das fases do SPEC" × protocolo §10 e Eco: fatias por gate G2 | AGENTS local item 3, protocolo §10 | ordem de trabalho do Lunet deve passar a ser por fatia/gate (proposta em [12](12-Roadmap-mandato-e-gates.md)) |
| C11 | **Numeração de adendos:** dois arquivos `ADD-0035-*` (`automacao-plena…` DEC-0065 e `lunet-sem-espelho` DEC-0064) | `docs/governance/addenda/` | NN-001/NN-019 (identidade estável); **fora do escopo deste dossiê**, registrado para o integrador |
| C12 | **LICENSE proprietária provisória** × lojas com assets/jogos de terceiros e redistribuição | `LICENSE.md` | termos de publicador necessários (DP-LUN-12) |

## 2. Decisões pendentes propostas (para o proprietário; sem resposta por agente)
Cada uma: objeto, alternativas, recomendação **PROPOSTA**, evidência exigida, consequência. Nenhuma bloqueia trabalho independente.

### DP-LUN-01 — Nome público e identificadores (C1)
Alternativas: (a) manter IDs técnicos (`lunet2d`, `io.lunet.studio`, tags) e atualizar só nomes de exibição para "Lunet Hub"/"Lunet" e corrigir descrições (recomendada, alinhada a ADD-0038/18); (b) renomear IDs (exige inventário, migração e rollback; 18); (c) manter "Lunet IDE" como nome da superfície de código dentro do Lunet Hub. Consequência: reconciliar `ecosystem.json` (descrição), ADR 0014 e SPEC §1/§2/§13 **após** a decisão.
### DP-LUN-02 — SPEC §21 × lojas (C2)
Alternativas: (a) revogar o "não implemente a loja agora" e adotar 14 como direção, com lojas só por fatia G2 após requisitos de [10](10-Especificacao-de-requisitos.md) (recomendada); (b) manter SPEC como está até o Lunet 1.0 da IDE. Consequência: emenda do SPEC e ordem das fatias.
### DP-LUN-03 — Regra DEVICE do Lunet × ADD-0035 (C3, C10)
Alternativa recomendada: o ROADMAP e AGENTS locais passam a seguir ADD-0035: caixa `[x]` com implementação+testes+docs+integração; o que não foi testado no aparelho vai em `known_issues`; **nenhuma** validação humana pendente é criada; CI/headless/emulador nunca são apresentados como aparelho. Consequência: reconciliar `apps/lunet2d/{AGENTS.md,ROADMAP.md,docs/DEVELOPMENT.md}` (item de documentação local, sujeito às regras de governança) e reclassificar caixas "feito, sem validação em aparelho".
### DP-LUN-04 — Binários e fronteira com o Hub do Eco (H1)
Opções H1a/H1b/H1c ([06](06-Arquitetura-dados-e-portabilidade.md) §2.1). Recomendação: **não decidir sem prova** de tamanho/partida/assinatura/permissões; manter H1a até lá (nada muda). Fronteira "Hub gerencia instalação do Lunet; Lunet Hub gerencia biblioteca de jogos" é PROPOSTA.
### DP-LUN-05 — Instalar × executar jogos de terceiros (H3)
Opções: (a) cada jogo é APK próprio instalado por `PackageInstaller` com consentimento do sistema (recomendada para o G1/G2; segurança do SO; coerente com SPEC §19 "sem download arbitrário de código remoto"); (b) executar dentro do launcher/sandbox (risco alto, sem prova, pode violar políticas Android/Play). Exige prova isolada (T2) antes do G2 do Launcher.
### DP-LUN-06 — Chave do criador e canal Stable do app (C6, C7)
Decidir: chave de release do jogo exportável com backup guiado (recomendada) ou chave por conta Eco; e quando substituir a chave pública de dev do **app** por chave privada em segredo de CI (ADR 0004). Consequência: quem possui a identidade de atualização; **extreme** (chaves de assinatura são classe `extreme` em AGENTS raiz): só o proprietário.
### DP-LUN-07 — Modelo comercial, pagamento, retirada e política de IA (14 proíbe decidir sem provas)
Registrar apenas que **não foi decidido**: preço/assinatura/comissão/gratuito, reembolso, o que acontece com cópias já adquiridas ao retirar, conteúdo gerado por IA. O dossiê só exige que a arquitetura permita Entitlement com provider único.
### DP-LUN-08 — Plugins (C8)
SPEC §14 permanece requisito local vigente. Recomendação de produto ainda **proposta, não decidida**: considerar adiar o Plugin SDK até haver segundo consumidor real e modelo de permissões aprovado (NN-016/NN-020), removendo-o do critério de 1.0 ou mantendo-o como fase posterior. A implementação de plugins está fora da missão documental atual; ela não revoga nem marca como atendido o requisito vigente. A opção imediata mantém a superfície de ataque antes de haver modelo de permissões e consumidor validados.
### DP-LUN-09 — Toolchain remota/executor para Mai (14, H2)
Não decidir. Hipótese **H2:** o Lunet local continua standalone e a execução por agentes só ocorre quando houver executor autorizado (aparelho/desktop do usuário, ou worker remoto provado); sem executor, a capability devolve `UNAVAILABLE`. Exige prova T2 (Job/lease, isolamento, custo).
### DP-LUN-10 — Autoridade de Entitlement e permissões novas (C5)
Remete à pergunta transversal **ECO-DP-07** de [17](../../eco/17-Contratos.md); não escolhe autoridade, operador, provider técnico ou armazenamento. `IEntitlementProvider` do SPEC §20 é uma interface local existente no documento, sem decisão de backend. Permissões novas (ex.: publicar release, adquirir asset) exigem decisão/contrato (NN-011).
### DP-LUN-11 — ADR 0010 (C9)
Registrar superação/atualização: packager offline existe; cloud APK permanece fallback opcional para AAB/dependências nativas; retirar "decisão provisória" ou mantê-la com data de revisão.
### DP-LUN-12 — Termos de publicador e licença do Lunet (C12)
Termos para quem publica assets/jogos (direitos, indenização, moderação, retirada), política de conteúdo e relação com `LICENSE.md` provisória; depende de DP-LUN-07.
(C11 é governança geral, sem DP próprio aqui.)

## 3. Decisões consideradas e rejeitadas (com razões)
| Alternativa | Razão da rejeição | Fonte |
|---|---|---|
| **Lunet Engine como app/artefato separado** | decisão do proprietário (ADD-0038 "rejeição de Engine separado"; ADR 0014 §2) | ADD-0038 |
| Reintroduzir Mode2D/Mode3D, ECS ou árvore obrigatória | código é autoridade; especialização é de experiência | ADR 0014 §3 |
| Reescrever IDE/Framework por causa do Eco | NN-005/NN-013: migração ≠ refatoração; benefício não demonstrado | MANIFEST |
| **Extrair Ecosystem.Ui/Data Studio para plataforma agora** | NN-022: consumidores reais insuficientes | LUNET-532 |
| Hub do Eco como dependência de abrir/compilar/gerar APK | NN-003/NN-023 | MANIFEST |
| Executar `Game.dll` baixado dentro do Lunet/launcher | download arbitrário de código remoto; sem prova (H3) | SPEC §19 |
| Plugins imediatos | zero base de código; permissão e sandbox não decididos; risco de segurança (DP-LUN-08) | SPEC §14 |
| Publicar com chave de teste/dev | proibido | AGENTS raiz §7 |
| Segunda infraestrutura de IA no Lunet / terceiro Runtime | ADR-0033 | AGENTS raiz §1.3 |
| Capability "especial para Mai" ou `if host == Mai` | NN-007 | MANIFEST |
| Mai usar biblioteca alternativa para "maquiar" o resultado do Lunet | LUN-E06 explícito | 14 |
| Promover DEVICE a gate do Lunet | ADD-0035; NN-017 só distingue verificação, não cria pendência | ADD-0035 |
| Telemetria/conta obrigatórias | SPEC §2, NN-003 | SPEC |

## 4. Hipóteses (do insumo) e contraprova necessária
| Hip. | Enunciado | Contraprova (nível) |
|---|---|---|
| H1 | Um só APK com modos criador/jogador versus apps separados | medir tamanho, partida, permissões, continuidade de assinatura (A+B; D não alegado) |
| H2 | Lunet local fica standalone; loja só online; execução por agentes só com executor provado | prova de standalone (A/B) e protótipo de Job/lease (B) |
| H3 | Jogos de terceiros instalados por `PackageInstaller` (com consentimento) em vez de executados no launcher | protótipo isolado em emulador (B) para fluxo de sessão; consentimento real em aparelho **não** alegado |

## 5. Observações de confronto sobre o insumo
- O insumo trata o número de testes como lacuna; a contagem estática reconfirmada é 1.244 atributos; o "1.459" do #1072 inclui expansão de Theory (não reconciliado).
- O insumo marca o uso de `lunet-dev.keystore` como não auditado; permanece **[lacuna]**.
- O insumo não verificou obsolescência de #1072/#1073/#1075/#1038; aqui só se confirmam metadados REST de 05/12 (#1038 `mergeable_state dirty`). Qualquer decisão sobre esses PRs é de seus donos/integrador.
