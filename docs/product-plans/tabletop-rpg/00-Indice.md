# Fantasy (`tabletop-rpg`) — dossiê de fundação

**Missão:** #1095 (frente Issue #1100). **Redação:** 05–06/12/2026. **Estado:** estudo documental; **não é ordem de implementação nem especificação aprovada**. Nenhum código de app, workflow ou PR foi alterado. O checkout de trabalho parte do checkpoint remoto `16d813446520aa4ea0548de1af293a0c45ff95e5`, descendente da main `69838fca778c9f46d09de7b7577e37d4a96384b8`; a main local não foi modificada. Testes não foram executados; `git diff --check` será verificado no lote. O mapeamento de identidade é: **Fantasy** (nome público, ADD-0038) = `tabletop-rpg` (ID técnico, path `apps/tabletop-rpg`, `ecosystem.json:138`); nada é renomeado.

## Precedência

1. Decisões do proprietário e adendos (ADD-0038, ADD-0034, [ADD-0035 automação plena sem validação no aparelho](../../governance/addenda/ADD-0035-automacao-plena-sem-validacao-no-aparelho.md)); `MANIFEST.md` e NN-001..023; `AGENTS.md`.
2. `docs/eco/README.md`, [`16-Fantasy`](../../eco/16-Fantasy.md), [`17-Contratos`](../../eco/17-Contratos.md), [`18-Transicao`](../../eco/18-Transicao.md), protocolo `docs/governance/protocolo-estudo-desenvolvimento.md` §10.
3. `apps/tabletop-rpg/{SPEC,ROADMAP,AGENTS}.md` (autoridade local de produto e de fases; este dossiê **não** cria roadmap concorrente).
4. Este dossiê (estudo, proposta). Insumo prévio: [`fantasy-investigacao.md`](../../eco/investigacao-claude-1095/fantasy-investigacao.md), reutilizado e reverificado onde indicado.
5. `docs/proposals/eco-foundation/` é candidato, não normativo.

Onde este dossiê diverge de um documento normativo, a divergência é registrada como **decisão pendente proposta** (`DP-FAN-nn`, em [06](06-Confronto-e-decisoes.md)); nenhuma é resolvida aqui (NN-011).

## Legenda

Por afirmação: **[main]** existe na main (lido por mim); **[teste-declarado]** existe teste, **não executado** nesta missão; **[candidata]** proposta deste dossiê ou PR draft não integrado; **[não testado]**; **[lacuna]**. Natureza: FATO / INFERÊNCIA / PROPOSTA. Níveis de prova: **A** headless/roteirizado; **B** servidor/processo real; **C** IA real ou uso real; **D** humano/aparelho. Confiança externa: alta (fonte primária lida), média (documentação oficial por resumo), baixa (busca/fórum).

**Limites:** sem .NET SDK, nenhum teste rodou. Não se alega G1/G2 completo, CI verde nem DEVICE (NN-017, ADD-0034/0035). Estágio de versão é do proprietário.

## Sequência

| Arquivo | Conteúdo |
|---|---|
| [01](01-Identidade-visao-e-jornadas.md) | Identidade, propósito, visão do produto concluído, UX, acessibilidade, jornadas |
| [02](02-Auditoria-interna.md) | Auditoria por subsistema (caminho:linha), deriva de estado, PRs #521/#523/#526/#528 |
| [03](03-Pesquisa-externa-e-comunidades.md) | VTTs, IA como mestre, licenças (SRD/ORC/CC-BY), comunidades, acessos bloqueados |
| [04](04-Dominio-regras-e-segredo.md) | Domínio, estados, falhas; ruleset como dado e proveniência; segredo e audiência de eventos; Player Agent e Mestre IA |
| [05](05-Arquitetura-dados-integracoes-e-seguranca.md) | Arquitetura, dados/migração, multiplayer/sync, integrações Eco/Numa/Lunet/Mai, segurança, desempenho |
| [06](06-Confronto-e-decisoes.md) | Confronto crítico, decisões tomadas/rejeitadas, contradições, decisões pendentes propostas |
| [07](07-Requisitos.md) | Requisitos FAN-R01+ mapeando FAN-E01..E08 |
| [08](08-Testes-roadmap-e-gates.md) | Testes e evidências, proposta de roadmap (aponta a autoridade), G1–G4, lacunas, retomada |
| [09](09-Mensagens-Eco-e-composicao.md) | Mensagens transversais, autoridade Fantasy, agentes, continuidade, direitos em trânsito e aceites documentais |

## Histórico

| Data | Evento |
|---|---|
| 05/12/2026 | Primeira redação: reaproveita a investigação read-only do insumo; reverifica no código o segredo do mestre (arquivo/export/prompt), `PlayerView`, eventos globais, credencial do gateway; leitura de fontes primárias em `raw.githubusercontent.com` (Foundry dnd5e/pf2e). |
| 06/12/2026 | Retomada Luna high: adiciona alinhamento com direção aprovada de Mensagens Eco, agente de domínio e direitos/proveniência em trânsito; revisa fontes primárias oficiais e pequena amostra pública de feedback comunitário. |

## Retomada

Quem retomar deve: (1) conferir main e estado dos PRs; (2) tratar `DP-FAN-*` com autoridade adequada antes da fatia produtiva; (3) completar lacunas de pesquisa/UX e testes em [08](08-Testes-roadmap-e-gates.md) §5; (4) pedir revalidação independente pela #1101. Nenhum PR draft foi tocado; sua adoção é decisão do coordenador. Mensagens Eco é direção aprovada, mas protocolo, transporte e ownership da infraestrutura transversal continuam sujeitos à consolidação canônica de 17-Contratos e decisões/gates aplicáveis.
