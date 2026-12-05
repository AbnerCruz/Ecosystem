# Hub do Eco — dossiê de fundação (frente #1096, missão #1095)

**Data:** 05/12/2026. **Estado:** estudo documental candidato. Não é ordem de implementação, não autoriza código nem scaffolding (protocolo §10.3, sem G2). **Base:** `main` 69838fca778c9f46d09de7b7577e37d4a96384b8 (a árvore pode ter avançado; fixe o commit antes de qualquer produção). **Produto:** Hub do Eco (ID técnico `hub`, `apps/hub`, `ecosystem.json`). **Redação:** Sonnet 5.5 (claude-sonnet-5-5), esforço de raciocínio não verificável. **Nenhum teste foi executado, nada foi compilado, não há .NET SDK**; todo teste citado é **[teste-declarado]**.

## Sequência de leitura

| Arquivo | Conteúdo | Cobertura §10.4 |
|---|---|---|
| [01](01-Identidade-fronteiras-e-visao.md) | Propósito, visão do produto concluído, glossário, **fronteira Hub do Eco × Lunet Hub**, mapa de autoridade | identidade; visão |
| [02](02-Auditoria-interna-por-subsistema.md) | Auditoria de `apps/hub` por subsistema (caminho:linha), testes declarados, achados | auditoria interna |
| [03](03-Pesquisa-externa-e-comunidades.md) | Referências (Toolbox, Obtainium, itch/butler, Flathub, F-Droid, Steam…), comunidades, limites da pesquisa | pesquisa externa |
| [04](04-UX-jornadas-e-acessibilidade.md) | Jornadas com falha e aceite, acessibilidade, plataformas, estados de tela, plano de usabilidade | UX |
| [05](05-Dominio-arquitetura-dados-e-integracoes.md) | Entidades, regras, máquinas de estado, arquitetura, ownership, dados, migração, integrações/contratos | domínio; arquitetura; dados; integrações |
| [06](06-Seguranca-privacidade-desempenho-e-operacao.md) | Ameaças, permissões delegáveis, assinatura, privacidade, direitos, desempenho, operação, limites | segurança; desempenho |
| [07](07-Confronto-e-decisoes.md) | Contradições, **decisões pendentes propostas**, alternativas rejeitadas, hipóteses H1–H4 | confronto |
| [08](08-Requisitos-testes-e-evidencias.md) | **HUB-R01…** com fonte, normal/falha, dependência, aceite, método A–D, estado; evidências | especificação; testes |
| [09](09-Roadmap-mandato-e-gates.md) | Mandato, fatias propostas, gates G0–G4 e o que falta, reconstruibilidade | roadmap; gates |

## Precedência (do mais forte ao mais fraco)
Decisão registrada do proprietário (DEC-0072/[ADD-0038](../../governance/addenda/ADD-0038-fundacao-eco.md)) > [MANIFEST](../../../MANIFEST.md) (NN-001..023; §5.3 e §47 subordinados a ADD-0038 apenas quanto a nomes, finalidade futura, contas, backend opcional e catálogos) > ADRs aceitos > [docs/eco/12-Hub](../../eco/12-Hub.md), [17-Contratos](../../eco/17-Contratos.md), [18-Transicao](../../eco/18-Transicao.md), [14-Lunet](../../eco/14-Lunet.md) > [proposals/eco-foundation](../../proposals/eco-foundation/05-Hub.md) (candidato) > este dossiê (candidato) > código/ROADMAP históricos do Hub (evidência). Este dossiê **não** cria roadmap concorrente (autoridade: `ROADMAP.md` raiz, que ainda trata o Hub pelas Fases 3–5) nem decide o que é do proprietário.

## Legenda (por afirmação)
**[main]** existe na main (lido). **[teste-declarado]** há teste no repositório, NÃO executado. **[candidata]** proposta deste dossiê ou de PR/documento não normativo. **[não testado]**. **[lacuna]**. Separação: **FATO** (visto em arquivo), **INFERÊNCIA**, **PROPOSTA**, **DECISÃO** (só quando registrada em `decisions.json`/ADD). Estados de requisito: `[main]`, `[candidata]`, `[lacuna]`.

## Fontes
Normativas: MANIFEST.md §0.1/§5.3; AGENTS.md; ADD-0034/0035/0038; DEC-0072; `docs/eco/README.md`, 12, 14, 17, 18; protocolo §10; `docs/design/linguagem-visual.md` (v2). Internas do Hub: `apps/hub/**` (README, 8 docs em `apps/hub/docs/`, 58 arquivos .cs), `docs/architecture/hub-android-products.json`, `docs/distribution/*.json`, ADR-0013/0018/0019/0023/0024/0027, `docs/validation/hub/`, handoffs `HO-*hub*`. Insumo reaproveitado e **reverificado** nos pontos críticos: [hub-investigacao.md](../../eco/investigacao-claude-1095/hub-investigacao.md) (o achado de tags, o painel de CI, o mapa de produtos Android e a assinatura foram relidos no código nesta redação; o restante foi aceito como FATO de terceira mão, marcado quando relevante).

## Histórico
- 05/12/2026 — primeira versão (esta). Sem revisão independente (§10.5): **[lacuna]** bloqueada, ver [09](09-Roadmap-mandato-e-gates.md).

## Retomada (para quem continuar)
1. Leia [07](07-Confronto-e-decisoes.md) e veja quais decisões pendentes já foram respondidas no portal. 2. Rode a baseline (`dotnet test apps/hub/tests/Hub.Tests`) e o Check de consistência; compare com as contagens de [02](02-Auditoria-interna-por-subsistema.md). 3. Confirme H1 (tags `urbe-csharp-v`) por teste antes de qualquer correção. 4. Só então trate [08](08-Requisitos-testes-e-evidencias.md) como base de G2 da primeira fatia.
