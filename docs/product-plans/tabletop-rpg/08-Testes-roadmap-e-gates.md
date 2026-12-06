# 08 — Testes, roadmap (proposta), gates e lacunas

## 1. Testes e evidências

**Nenhum teste foi executado nesta missão** (sem .NET SDK; rodar criaria `bin/obj`). Evidência disponível é **[teste-declarado]**: 72 testes estáticos em `apps/tabletop-rpg/tests/TabletopRpg.Core.Tests/` (CoreDomain 10, Combat 10, PlayerAgent 9, Director 8, GameMaster 8, WorldState 8, ModelGateway 7, PersistenceFormat 6, Recovery 3, RoundTrip 3), mais o CI do Product `tabletop-rpg-ci.yml`, que só roda `dotnet test --project tests/TabletopRpg.Core.Tests`. Resultado de CI e de execução anterior: [não testado] por mim.

**Cobertura útil já existente (declarada):** isolamento de conhecimento entre personagens; fato do mundo não vira conhecimento sem revelar; `PlayerView` sem superfície de mundo; GM com segredo sem vazar para `PlayerView`/eventos; proposta obsoleta falha; combate sem dupla ação concorrente; recuperação por backup; recusa de schema futuro/checksum.

**Testes que faltam para os requisitos críticos (PROPOSTA):**
1. *Vazamento negativo por superfície* (FAN-R23): sentinel em fato `GmOnly`; verificar UI/projeção, log de eventos, export de jogador, cache, busca, prompt do Player Agent, recibos de uso. Nível A; repetir B no servidor.
2. *Teste de arquitetura:* nenhuma camada de apresentação referencia `Campaign` integral (FAN-R21; NN-002/ARCH).
3. *Equivalência de ruleset:* BasicD20 declarativo × `BasicD20` C# (FAN-R12).
4. *Idempotência de intent* e `Resolution` (FAN-R05/R06), sorteio no servidor (R07).
5. *Persistência de combate e estado de IA* (R17/R37), ida e volta v2→v3 (R71).
6. *Simulação de rede* com perda de ACK, duplicata, reordenação (R50..R52).
7. *Contract tests* de capabilities (R60) e consumidor real antes de qualquer extração (NN-022).
8. *Composição de Mensagens Eco* (FAN-R84): uma conversa/histórico, autorização por audiência e capability, mensagem nunca equivale a resolução, preservação de continuidade sem grant implícito e fallback solo offline.
9. *Mutação/regressão* nos pontos de segredo e rolagem.
10. *Prova C:* sessão solo longa com provedor real para memória/consistência (R31/R32), custo registrado.
11. *Nível D:* jornadas J1..J8 em aparelho e leitor de tela ainda não foram observadas; registrar a lacuna em `known_issues`. [ADD-0035 automação plena sem validação no aparelho](../../governance/addenda/ADD-0035-automacao-plena-sem-validacao-no-aparelho.md) não exige etapa nem marca/validação do proprietário.

**Provas isoladas propostas (T2 do 18-Transicao; exigem autorização):** (a) interpretador de ruleset (R10..R13); (b) projeção por audiência com sentinel (R21..R23); (c) servidor de sessão mínimo com idempotência (R50..R52); (d) armazenamento seguro de credencial em Android (R73). Experimento novo deve ser separado e não disfarçar produção (protocolo §10.3).

## 2. Roadmap — proposta, subordinada ao ROADMAP do Product

Autoridade de fases e IDs: [`apps/tabletop-rpg/ROADMAP.md`](../../../apps/tabletop-rpg/ROADMAP.md). **Este dossiê não cria roadmap concorrente.** Mapeamento sugerido (a decidir pelo agente do Product/coordenador):

| Fatia proposta | ROADMAP existente | Requisitos | Pré-requisito de decisão |
|---|---|---|---|
| S0 Reconciliar estado e rótulos | (deriva RPG-010..013) | R90 | DP-FAN-02/03 |
| S1 Audiência + projeção + export por papel | novo item em R1/R3 (RPG-033 "informação por participante" é futuro; pedir antecipar o núcleo) | R20–R26, R22 | — (sem dependência de rede) |
| S2 Ruleset declarativo + compêndio com proveniência | RPG-035/040/041 | R10–R15 | DP-FAN-05/06 |
| S3 Player Agent completo + memória + persistência de IA | RPG-011 restante, RPG-014/015/016 (PRs #521/#523/#526 [candidata]) | R30–R37 | DP-FAN-04/08/12 |
| S4 Mobile solo | RPG-020..025 (#528 [candidata]) | R80–R82 | DP-FAN-10/11 |
| S5 Mapas, fog, handouts | RPG-030..034 | R40, R41 | S1 |
| S6 Autoridade remota e sync | RPG-050..054 | R02–R06, R50–R53 | DP-FAN-01 |
| S7 Capabilities e integrações (Mai, Numa, Lunet) | RPG-042..044 | R60–R64, R16 | contratos 17 |

Ordem por dependência, sem prazo artificial; PRs concorrentes não são interrompidos.

## 3. Mandato proposto

Mandato (PROPOSTA ao coordenador/proprietário): **Fantasy, produto legítimo de RPG de mesa, entregando primeiro o solo seguro (segredo estrutural + ruleset como dado + Mestre/Player Agent úteis), depois o compartilhado.** Escopo imediato autorizável sem decisão nova: S0 e S1 (não dependem de rede, nem de licença). S2 depende de DP-FAN-05/06; S6 depende de DP-FAN-01.

## 4. Gates (protocolo §10.3)

| Gate | Situação em 05/12/2026 | O que falta |
|---|---|---|
| **G0 mandato** | direção registrada em 16/ADD-0038; mandato de produto de Fantasy não está fechado | proprietário/coordenador confirmar mandato e DP-FAN-01/04/06/08 |
| **G1 entendimento** | parcial: auditoria interna rastreável; fontes primárias de Foundry e CC-BY consultadas; amostra pública de comunidade lida e suas limitações explícitas | leitura do ORC/SRD aplicáveis, demais VTTs/comunidades, estudo de UX e revisão do fluxo de rights-in-transit ainda faltam; **não alego G1 completo** |
| **G2 produção** | não atingido | especificação testável da fatia (S1 é a mais próxima), arquitetura e contratos justificados, riscos tratados, provas isoladas T2 pertinentes, revisão de reconstruibilidade (§10.5) |
| **G3 integração** | Não realizado para o lote documental local | Revisão de conteúdo/document links, PR apenas documental, CI oficial aplicável e integração pelo processo oficial. G3 técnico de app pertence a uma futura fatia de código; esta documentação não exige validação humana pendente (ADD-0034; [ADD-0035 automação plena sem validação no aparelho](../../governance/addenda/ADD-0035-automacao-plena-sem-validacao-no-aparelho.md)). |
| **G4 lançamento** | n/a | critérios do produto, estágio do proprietário, artefato e provas de distribuição/migração/recuperação; DEVICE nunca simulado |

**Teste de reconstruibilidade (§10.5):** **não executado**; nenhum revisor independente disponível. Registrar como bloqueio para G2 de fundação. Perguntas-guia para o revisor: o que é Fantasy e quem joga; como o segredo é impedido em cada superfície; como um ruleset é criado, versionado e licenciado; como duas pessoas jogam remotamente sem duplicar ação; como um agente joga e o que ele vê; como o custo é registrado; que dados saem num export e para quem; quais decisões ainda pendem.

## 5. Lacunas (rastro para retomada)

1. **[lacuna]** Fontes primárias: Paizo/ORC e SRD 5.2 ainda não lidos; OGL; demais VTTs (Tabletop Simulator, Fantasy Grounds, Let's Role, Talespire, Demiplane) e Roll20 ToS; feedback de mais comunidades Reddit/Discord e UX com jogadores/mestres. Foundry e CC-BY foram consultados nesta retomada. ORC host não abriu no leitor; não assumir proxy como bloqueio permanente.
2. **[lacuna]** Parecer jurídico sobre SRD/ORC/CC-BY e conteúdo comercial.
3. **[lacuna]** Leitura integral de `MainActivity` (#528), `NpcRuntime` (#521), `QuickStartFactory` (#526), workflow `tabletop-rpg-android-preview.yml`; e verificação de checks de CI dos PRs.
4. **[lacuna]** Nenhum teste executado; CI não consultado.
5. **[lacuna]** Estudo de UX com mestres e jogadores; acessibilidade; orçamentos de desempenho medidos.
6. **[lacuna]** Modelo de identidade/conta Eco (depende do Hub/17).
7. **[lacuna]** Formato do ruleset e linguagem de fórmulas; sandbox para extensão programável.
8. **[lacuna]** Memória longa de IA e verificador de consistência (provas C).
9. **[lacuna]** Mapas/fog/handouts/áudio: formato, mídia e desempenho mobile.
10. **[lacuna]** Capabilities de Fantasy e contratos com Numa/Lunet/Mai (ADR/contrato).
11. **[lacuna]** Reconciliação de AGENTS local RPG-I07/SPEC/ROADMAP e deriva de estado (DP-FAN-01..03).
12. **[lacuna]** Destino dos PRs draft #521/#523/#526/#528 (DP-FAN-12) e risco de #528 (DP-FAN-11).
13. **[lacuna]** Integração com a IA unificada do Ecosystem (ledger/registro) só por contrato.
14. **[lacuna]** Contrato transversal de Mensagens/identidade de agente/continuidade está em consolidação na autoridade canônica; dossiê registra requisitos Fantasy sem escolher transporte, runtime ou serviço.

## 6. Consulta normativa registrada (NN-010)

Consultados diretamente: `MANIFEST.md` §0.1 (NN-001..023, via AGENTS §2), `AGENTS.md` (§1.3 IA unificada; §1.4 design; §7), `docs/eco/16`, `17`, `18`, `15-Mai`, `14-Lunet`, `13-Numa`, ADD-0038 (referência), protocolo §10.2–§10.5, `apps/tabletop-rpg/{SPEC,ROADMAP,AGENTS}.md`, `ecosystem.json`. NN relevantes: 001, 002, 003, 004, 006, 007, 008, 015, 016, 017, 018, 019, 020, 021, 022, 023. Respeitados por: nenhuma mudança de código; propostas só por capability/contrato; DEVICE não alegado; contradições como decisões pendentes.
