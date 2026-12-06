# 12 — Roadmap proposto, mandato e gates G1–G4

**Autoridade de escopo e IDs do produto continua sendo o [ROADMAP do Lunet](../../../apps/lunet2d/ROADMAP.md).** Este documento **não** cria roadmap concorrente: propõe fatias e IDs `LUN-R*` ([10](10-Especificacao-de-requisitos.md)) para serem incorporados ao ROADMAP **quando** G2 de cada fatia estiver satisfeito e as decisões pendentes de [09](09-Confronto-e-decisoes.md) forem respondidas ou delegadas. Estado vivo das tarefas fica em Issues (DEC-0003); a Issue desta frente é #1098.

## 1. Mandato (PROPOSTA para G0)
**Objetivo:** Lunet Hub como ambiente especializado de criação, descoberta, distribuição e consumo de jogos (14, ADD-0038), preservando a IDE code-first existente, o Framework independente e a identidade técnica (`lunet2d`, `io.lunet.studio`).
**Autoridade:** [ADD-0038](../../governance/addenda/ADD-0038-fundacao-eco.md) > MANIFEST/NN > ADR 0007/0014 > SPEC/ROADMAP locais (subordinados).
**Não objetivos desta missão:** código, renomeação física, migração de dados, execução em servidor, deploy, alteração de PRs de terceiros, escolha de modelo comercial, implementação de plugins (DP-LUN-08 é adiamento proposto, não capacidade herdada), Engine separado.
**Definição de sucesso 1.0 (alto nível):** aceites LUN-E01..E08 com prova até o nível exigido e `known_issues` explícitos; standalone preservado (NN-003/023); estágio de lançamento é do proprietário (ADD-0034), o agente só incrementa número.
**Concorrência:** PRs #1089 (Studios mobile, aberto/limpo), #1075, #1073, #1072 (rascunhos, bases empilhadas) e #1038 (conflito/obsoleto provável) são de outros agentes: **não interromper**, não depender; se integrados, rebasear este dossiê no commit novo; cada um é **[candidata]** até a main conter. A fatia L0 abaixo deve coordenar com #1089 antes de mexer em ROADMAP/AGENTS local.

## 2. Fatias propostas (ordem por dependência e independência; sem prazo artificial)
| Fatia | Conteúdo (LUN-R) | Dependências | Pode andar já? | Gate necessário |
|---|---|---|---|---|
| **L0** Reconciliação documental | alinhar AGENTS/ROADMAP/SPEC/ADR/ecosystem.json a ADD-0035/0038 (C1–C3, C9, C10); reclassificar caixas "feito, sem validação em aparelho" | DP-LUN-01, 02, 03, 11 | só após decisão | G3 (docs) |
| **L1** Jogo como produto local | R14 ledger, R15 notices, R16 BuildRecord, R17 chave exportável, R19 verificação, R21 identidade | DP-LUN-06 (chave); sem rede; sem plataforma Eco | **sim** (independente) | G2 da fatia |
| **L2** Lunet para Mai (capabilities) | R28–R31 sobre `LunetCapabilityHost` existente; contratos `docs/contracts/capabilities/*.json` | Host API v1; DP-LUN-09/10; permissões novas (NN-011) | sim, no escopo local (A/B) | G2 + contratos |
| **L3** Debug e testes de usuário | R05, R06, R08 | R04 | sim (IDE) | G2 |
| **L4** Domínio de catálogo e direitos (puro) | R12, R13, R33 + cliente fake `ICatalogClient` | DP-LUN-12 parcial | sim (A) | G2 |
| **L5** Asset Store ponta a ponta | R11, R30, R34 (parcial) | L4; Identity/Catalog/Blob (17, T2/T3 do Eco); Entitlement (DP-LUN-10) | **não** até plataforma | G1→G2 |
| **L6** Game Store + Launcher | R20, R22–R27, R34 | L1, L4, L5; DP-LUN-05 (H3), DP-LUN-07; Sync (17) | **não** | G1→G2 (prova PX2) |
| **L7** Conta, sync e colaboração | R02, R25 (integral), R27 | Identity/Sync (17); Hub do Eco | **não** | G2 |
| **L8** Hardening | R35–R42 testes standalone, acessibilidade, migração, desempenho | todas | contínuo | G3/G4 |
Plugins (R37) ficam **fora** até DP-LUN-08. A ordem respeita "avançar trabalho independente enquanto algo espera" (protocolo): L1–L4 não dependem da plataforma Eco ainda inexistente.

## 3. Gates G0–G4 (estado hoje)
| Gate | Critério (protocolo §10.3) | Estado Lunet | Falta |
|---|---|---|---|
| **G0 mandato** | direção/autoridade/escopo/sucesso registrados | **Proposto** em §1; direção do proprietário existe em ADD-0038/14 | confirmação das DPs que mudam direção (C1–C3) |
| **G1 entendimento** | auditoria e pesquisa rastreáveis, lacunas/hipóteses explícitas, fluxos e alternativas | **Parcial**: auditoria estática e pesquisa documental feitas (02, 03), jornadas (04), domínio (05), hipóteses (09). **Não** declarado completo | baseline executado (§11.3), comunidades primárias, Steamworks/Play, app-ownership, revisão independente (§11.6), reconciliação de contagem de testes, auditoria de uso de chave dev |
| **G2 produção (por fatia)** | especificação suficiente, arquitetura/contratos, riscos, critérios/testes; reconstruibilidade; provas críticas | **Não satisfeito para nenhuma fatia**. L1–L4 são as mais próximas (dependem só de decisões locais) | contratos reais (NN-006), PX1–PX7 pertinentes, decisões DP, plano de teste por fatia |
| **G3 integração** | DoD, CI, evidências, integração pelo processo | n/a (nenhuma fatia produzida); este dossiê integra como documentação pelo processo vigente | — |
| **G4 lançamento** | critérios, estágio do proprietário, artefato e provas de distribuição/migração/recuperação | n/a; estágio é do proprietário; chaves de assinatura são `extreme` | provas de distribuição (PX2, PX3), migração (R40) e recuperação |
"Nenhuma prova de runtime, revisão independente, SSH ou auditoria integral foi executada" (18): vale aqui.

## 4. Dependências da plataforma Eco (marcos T de 18)
T1 auditoria integral atualizada → T2 provas isoladas (SSO, sync, isolamento, storage/restore, distribuição, worker) → T3 decisão técnica/ADR/schemas → T4 fatia Hub/identidade → **T5 integrações Numa, Lunet e Mai**. As fatias L5–L7 só começam após T3/T4 do Eco; L1–L4 não esperam.

## 5. O que fica explicitamente não decidido (guarda)
Modelo comercial, pagamento, assinatura, comissão, execução de jogos de terceiros em sandbox, toolchain remota, plugins, divisão em binários, nomes de IDs técnicos, estágio do Lunet. Cada um é DP em [09](09-Confronto-e-decisoes.md).

## 6. Retomada
Próximo passo executável sem decisão do proprietário: baseline de §11.3 quando houver SDK; fatia L1 (R14–R17, R19) em coordenação com a Issue #1098, só após G2 da fatia (contratos de ledger e BuildRecord, PX3/PX4). Próximo passo que exige o proprietário: DP-LUN-01/02/03 (L0), DP-LUN-06 (chave).
