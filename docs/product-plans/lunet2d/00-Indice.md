# Lunet (Lunet Hub) — dossiê de fundação

**Missão:** #1095 (fundação do Eco), frente Lunet, Issue #1098. **Data:** 05/12/2026. **Natureza:** documentação de estudo e especificação de destino; **não** é código, não autoriza produção e não declara G1/G2 encerrado. **ID técnico:** `lunet2d` (app `apps/lunet2d`, pacote Android `io.lunet.studio`); nome público de destino: **Lunet Hub** (ADD-0038/DEC-0072). Nenhum nome técnico, caminho, pacote ou assinatura é alterado por este dossiê.

**Base de leitura:** commit `1a72d6606` da branch de trabalho da missão (main `69838fc` + commits somente de documentação de outros dossiês); `git diff 69838fc HEAD -- apps/lunet2d` é vazio, logo o código lido é o da main `69838fc`. Nenhum teste, build ou CI foi executado nesta missão (não há .NET SDK no ambiente). Todo "teste prova" abaixo significa **o que o teste declara verificar**, nunca resultado de execução.

## Precedência (de cima para baixo)
1. Decisões registradas do proprietário e adendos: [ADD-0038](../../governance/addenda/ADD-0038-fundacao-eco.md) (DEC-0072), [ADD-0035](../../governance/addenda/ADD-0035-automacao-plena-sem-validacao-no-aparelho.md), [ADD-0034](../../governance/addenda/ADD-0034-autonomia-integracao-releases.md), [ADD-0023](../../governance/addenda/ADD-0023-tudo-no-ecosystem-e-conteudo-dentro-do-urbe.md), [ADD-0036](../../governance/addenda/ADD-0036-lunet-casca-avalonia.md) (casca Avalonia).
2. [MANIFEST](../../../MANIFEST.md) §0.1 (NN-001..023) e [AGENTS.md](../../../AGENTS.md).
3. [Fundação do Eco](../../eco/README.md): [12 Hub](../../eco/12-Hub.md), [14 Lunet](../../eco/14-Lunet.md), [15 Mai](../../eco/15-Mai.md), [16 Fantasy](../../eco/16-Fantasy.md), [17 Contratos](../../eco/17-Contratos.md), [18 Transição](../../eco/18-Transicao.md). Arquitetura técnica de [`docs/proposals/eco-foundation/`](../../proposals/eco-foundation/00-Indice.md) é **candidata**, não normativa.
4. [Protocolo](../../governance/protocolo-estudo-desenvolvimento.md) §10 (método, G0–G4, cobertura, reconstruibilidade).
5. Autoridades locais preservadas **onde compatíveis**: [ADR 0007](../../../apps/lunet2d/docs/adr/0007-framework-ide-studio-code-first.md), [ADR 0014](../../../apps/lunet2d/docs/adr/0014-lunet-ide-e-engine-conceitual.md), [SPEC](../../../apps/lunet2d/docs/SPEC.md), [ROADMAP](../../../apps/lunet2d/ROADMAP.md), [AGENTS local](../../../apps/lunet2d/AGENTS.md). Onde divergem de 1–4, valem 1–4 e a divergência é registrada em [09](09-Confronto-e-decisoes.md), **não** resolvida aqui.
6. Este dossiê **não** cria roadmap concorrente: o ROADMAP do produto segue como autoridade de escopo e IDs; [12](12-Roadmap-mandato-e-gates.md) apenas propõe e aponta.

## Legenda (por afirmação)
**[main]** existe na main e foi lido · **[teste-declarado]** existe teste, não executado · **[candidata]** proposta deste dossiê ou PR não integrado · **[não testado]** · **[lacuna]**. Seções separam **FATO** / **INFERÊNCIA** / **PROPOSTA**. Níveis de prova: **A** headless/roteirizado, **B** servidor/processo real, **C** IA real ou uso real, **D** humano/aparelho (o dossiê **nunca** alega D; ADD-0035: nenhuma validação humana pendente é criada, o que não foi testado no aparelho vai em `known_issues`).

## Mapa do dossiê
| Arquivo | Conteúdo |
|---|---|
| [01-Identidade-e-visao](01-Identidade-e-visao.md) | Propósito, públicos, produto concluído, não objetivos, nomes |
| [02-Auditoria-interna](02-Auditoria-interna.md) | Subsistemas, caminho:linha, testes declarados, lacunas, baseline |
| [03-Pesquisa-externa-e-comunidades](03-Pesquisa-externa-e-comunidades.md) | Godot, Defold, GDevelop, MonoGame, Bevy, Unity, Toolbox, Android; limites |
| [04-UX-acessibilidade-e-jornadas](04-UX-acessibilidade-e-jornadas.md) | Criador e jogador, jornadas, acessibilidade, falhas de UX |
| [05-Dominio-e-estados](05-Dominio-e-estados.md) | Entidades, regras, ciclos de vida, estados de falha, jogos como produtos |
| [06-Arquitetura-dados-e-portabilidade](06-Arquitetura-dados-e-portabilidade.md) | Subsistemas, fronteiras, ownership, dados, migração, recuperação |
| [07-Integracoes-seguranca-e-direitos](07-Integracoes-seguranca-e-direitos.md) | Contratos Eco, Mai/Fantasy/Numa, segurança, direitos, entitlements, build offline |
| [08-Desempenho-plataforma-e-operacao](08-Desempenho-plataforma-e-operacao.md) | Android/desktop, orçamentos, operação, limites |
| [09-Confronto-e-decisoes](09-Confronto-e-decisoes.md) | Contradições, decisões pendentes propostas, rejeitadas, hipóteses H1–H3 |
| [10-Especificacao-de-requisitos](10-Especificacao-de-requisitos.md) | LUN-R01+ mapeando LUN-E01..E08 |
| [11-Testes-e-evidencias](11-Testes-e-evidencias.md) | Testes declarados, provas faltantes, baseline impedido |
| [12-Roadmap-mandato-e-gates](12-Roadmap-mandato-e-gates.md) | Fatias propostas, G1–G4, concorrência, reconstruibilidade |
| [13-Mensagens-Eco-e-capabilities](13-Mensagens-Eco-e-capabilities.md) | Jornada de Mensagens nativa, criação de projeto, resultado verificável, fronteiras e paridade |

## Fontes e insumos
- Insumo reaproveitado e verificado por amostragem: [`investigacao-claude-1095/lunet-investigacao.md`](../../eco/investigacao-claude-1095/lunet-investigacao.md). Pontos críticos reconferidos no código nesta redação (ver [02](02-Auditoria-interna.md) §0).
- Referência de estrutura e profundidade (não de arquitetura): [dossiê Numa](../numa-dinamico/dossie/00-Indice.md). Não se copia arquitetura do Numa (protocolo §10.4).
- Pesquisa externa: [03](03-Pesquisa-externa-e-comunidades.md), com URL, grau de confiança e limitações de rede.

## Histórico
| Data | Alteração |
|---|---|
| 05/12/2026 | Criação do dossiê (Issue #1098), a partir do insumo da investigação e de verificação no código e nas fontes primárias acessíveis. |

## Retomada (para quem continuar)
1. Reler [ADD-0038](../../governance/addenda/ADD-0038-fundacao-eco.md), [14](../../eco/14-Lunet.md) e [09](09-Confronto-e-decisoes.md) (decisões pendentes propostas DP-LUN-01..).
2. Fixar novo commit-base e refazer a conferência de [02](02-Auditoria-interna.md) §0 (a main muda; PRs #1089, #1075, #1073, #1072, #1038 são de outros agentes e aparecem aqui apenas como **[candidata]**; não interferir).
3. Rodar o baseline que esta missão não pôde rodar ([11](11-Testes-e-evidencias.md) §3) antes de qualquer G2.
4. Só então escolher a primeira fatia de [12](12-Roadmap-mandato-e-gates.md); sem G2 da fatia não há scaffolding produtivo.
5. Revalidar as jornadas Eco de [13](13-Mensagens-Eco-e-capabilities.md) contra a versão vigente de [17-Contratos](../../eco/17-Contratos.md); não copiar esquemas ou dar por decididas as DP.
6. Atualizar a pesquisa de comunidades (03 §5) antes do G2; referências públicas desta retomada estão em [03](03-Pesquisa-externa-e-comunidades.md).
