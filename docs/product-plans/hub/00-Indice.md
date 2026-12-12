# Hub do Eco — dossiê de fundação (frente #1096, missão #1095)

**Data:** 06/12/2026. **Estado:** estudo documental candidato em revalidação. Não é ordem de implementação e não autoriza código nem scaffolding (protocolo §10.3, sem G2). **Atualização 10/12/2026:** na Operação Fundação (#1107) a implementação pode iniciar sem G2 aprovado, por dispensa do proprietário, em fatias mínimas do Hub necessárias à fundação e ao Numa; ver nota em 09. **Base de auditoria:** `main` 69838fca778c9f46d09de7b7577e37d4a96384b8 (#1094); **base de revisão documental:** 16d813446520aa4ea0548de1af293a0c45ff95e (#1101). **Produto:** Hub do Eco (ID técnico `hub`, `apps/hub`, `ecosystem.json`). Dossiê inicial 00–09 publicado em `9415feb6` por `claude-sonnet-5-5`, esforço medium; correções desta revalidação produzidas por GPT-6-Luna, esforço medium, sob autorização explícita do proprietário. **Nenhum teste foi executado nesta revalidação nem código compilado**; os testes de código citados abaixo são **[teste-declarado]**, não evidência de execução.

## Sequência de leitura

| Arquivo | Conteúdo | Cobertura §10.4 |
|---|---|---|
| [01](01-Identidade-fronteiras-e-visao.md) | Propósito, visão do produto concluído, glossário, **fronteira Hub do Eco × Lunet Hub**, mapa de autoridade e Mensagens Eco | identidade; visão |
| [02](02-Auditoria-interna-por-subsistema.md) | Auditoria de `apps/hub` por subsistema (caminho:linha), testes declarados, achados | auditoria interna |
| [03](03-Pesquisa-externa-e-comunidades.md) | Referências (Toolbox, Obtainium, itch/butler, Flathub, F-Droid, Steam…), comunidades, limites da pesquisa | pesquisa externa |
| [04](04-UX-jornadas-e-acessibilidade.md) | Jornadas com falha e aceite, continuidade autorizada de Mensagens, acessibilidade, estados de tela, plano de usabilidade | UX |
| [05](05-Dominio-arquitetura-dados-e-integracoes.md) | Entidades, regras, máquinas de estado, arquitetura, ownership, convites, sync, continuidade, dados e contratos | domínio; arquitetura; dados; integrações |
| [06](06-Seguranca-privacidade-desempenho-e-operacao.md) | Ameaças, permissões delegáveis, assinatura, privacidade, direitos, desempenho, operação, limites | segurança; desempenho |
| [07](07-Confronto-e-decisoes.md) | Contradições, **decisões pendentes propostas** inclusive autoridade única de Mensagens, alternativas rejeitadas, hipóteses | confronto |
| [08](08-Requisitos-testes-e-evidencias.md) | **HUB-R01…R37** com fonte, normal/falha, dependência, aceite, método A–D, estado; evidências | especificação; testes |
| [09](09-Roadmap-mandato-e-gates.md) | Mandato, fatias propostas, gates G0–G4 e o que falta, reconstruibilidade | roadmap; gates |

## Precedência (do mais forte ao mais fraco)
Decisão registrada do proprietário (DEC-0072/[ADD-0038](../../governance/addenda/ADD-0038-fundacao-eco.md)) > [MANIFEST](../../../MANIFEST.md) (NN-001..023; §5.3 e §47 subordinados a ADD-0038 apenas quanto a nomes, finalidade futura, contas, backend opcional e catálogos) > ADRs aceitos > [docs/eco/12-Hub](../../eco/12-Hub.md), [17-Contratos](../../eco/17-Contratos.md), [18-Transicao](../../eco/18-Transicao.md), [14-Lunet](../../eco/14-Lunet.md) > [proposals/eco-foundation](../../proposals/eco-foundation/05-Hub.md) (candidato) > este dossiê (candidato) > código/ROADMAP históricos do Hub (evidência). Este dossiê **não** cria roadmap concorrente (autoridade: `ROADMAP.md` raiz, que ainda trata o Hub pelas Fases 3–5) nem decide o que é do proprietário.

## Legenda (por afirmação)
**[main]** existe na main (lido). **[teste-declarado]** há teste no repositório, NÃO executado. **[candidata]** proposta deste dossiê ou de PR/documento não normativo. **[não testado]**. **[lacuna]**. Separação: **FATO** (visto em arquivo), **INFERÊNCIA**, **PROPOSTA**, **DECISÃO** (só quando registrada em `decisions.json`/ADD). Estados de requisito: `[main]`, `[candidata]`, `[lacuna]`.

## Fontes
Normativas: MANIFEST.md §0.1/§5.3; AGENTS.md; ADD-0034, [ADD-0035 — automação plena sem validação no aparelho](../../governance/addenda/ADD-0035-automacao-plena-sem-validacao-no-aparelho.md), ADD-0038; DEC-0072; `docs/eco/README.md`, 12, 14, 17, 18; protocolo §10; `docs/design/linguagem-visual.md` (v2). Há outro ADD-0035 sobre Lunet; para gate/DEVICE, esta missão linka o filename explícito. Internas do Hub: `apps/hub/**` (README, 8 docs em `apps/hub/docs/`, 58 arquivos .cs), `docs/architecture/hub-android-products.json`, `docs/distribution/*.json`, ADR-0013/0018/0019/0023/0024/0027, `docs/validation/hub/`, handoffs `HO-*hub*`. [hub-investigacao.md](../../eco/investigacao-claude-1095/hub-investigacao.md) é insumo secundário de pistas, não fonte canônica: nenhuma afirmação factual se apoia só nele. Para auditoria, toda indicação `(inv.)` ou `[inv.]` nos arquivos deste dossiê é hipótese/lead até confirmação nas fontes primárias citadas; contagens ou fatos não confirmados devem ser lidos como não verificados, nunca como `[main]`.

## Histórico
- 05/12/2026 — dossiê 00–09 publicado no SHA `9415feb6` como rascunho, sujeito a revisão independente #1101.
- 06/12/2026 — revalidação documental pela frente #1096 a partir de `16d81344`; incorporados limites de autoridade para entitlements, sessão/grants, convites e sync, standalone com Mensagens Eco, continuidade autorizada e separação cliente Mai/instância, produto Numa/pacote e IDs de distribuição conforme #1095 comentário 7445443416 e observações da #1101. Decisões compartilhadas pendentes são referenciadas como propostas/candidatas até consolidação no contrato transversal. A revisão independente de `16d81344` continua como base anterior; não se declara aprovação da versão corrigida até nova leitura em SHA candidato.

## Retomada (para quem continuar)
1. Leia [07](07-Confronto-e-decisoes.md) e veja quais decisões pendentes já foram respondidas no portal. 2. Rode a baseline (`dotnet test apps/hub/tests/Hub.Tests`) e o Check de consistência; compare com as contagens de [02](02-Auditoria-interna-por-subsistema.md). 3. Confirme H1 (tags `urbe-csharp-v`) por teste antes de qualquer correção. 4. Só então trate [08](08-Requisitos-testes-e-evidencias.md) como base de G2 da primeira fatia.
