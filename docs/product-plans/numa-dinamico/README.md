# Numa Dinâmico 1.0 — estudo e planejamento

Material de estudo para a primeira versão estável do Numa Dinâmico (Numa 1.0). Nada aqui é código de produto.

## Porta de leitura atual

- O [dossiê histórico 00–10](dossie/00-Indice.md) continua preservado e é a autoridade de produto conforme [10 — Mandato Numa 1.0](dossie/10-Mandato-Numa-1.0.md); não editar seus arquivos como efeito de padronização.
- Os complementos sobre integração Eco são [11 — Reconciliação](dossie/11-Reconciliacao-Eco.md) e [12 — Requisitos, gates e estado](dossie/12-Requisitos-gates-e-estado-Eco.md). São subordinados ao mandato e não substituem decisões normativas.
- A entrada da fundação é [Eco/13 — Numa](../../eco/13-Numa.md), com ligações a 11/12 e ao protocolo canônico (seção 10) em [Protocolo de Estudo, Consolidação e Desenvolvimento](../../governance/protocolo-estudo-desenvolvimento.md). O índice geral vive em [docs/eco](../../eco/README.md); a revisão independente está em [revisao-1095](../../eco/revisao-1095/README.md).

## Fonte normativa

O mandato do proprietário é `dossie/10-Mandato-Numa-1.0.md`. Os relatórios `00`–`09` do dossiê são evidência obrigatória. O dossiê foi copiado sem alterações do pacote entregue pelo proprietário (`Numa-Dinamico-dossie-e-mandato-1.0.zip`).

## Protótipo estudado (fixado)

O protótipo é o cliente C# em `apps/urbe/csharp`. É fonte de conhecimento, não arquitetura obrigatória (mandato §1).

| Campo | Valor |
|---|---|
| Commit da `main` no início do estudo | `e187d0e` (sem mudanças em `apps/urbe` até `c934da7`) |
| Release correspondente | tag `urbe-csharp-v2.0.0-beta.70` (versão `2.0.0-beta.70`, código 2000070) |
| App id | `app.urbe.csharp` |

Agentes não enviam tags (`restore-tags.yml`). Por isso a fixação usa a tag de release já existente e o SHA acima.

## Organização

| Pasta | Conteúdo |
|---|---|
| `dossie/` | Mandato e relatórios 00–10, sem alteração. |
| `estudo/` | Entregáveis E0–E9 do estudo integral (Gate G1). |
| `evidencias/` | Prints e registros finais comprimidos. |
| `tools/` | Ferramentas de estudo (cobertura e rastreabilidade). |

Os documentos normativos do produto (SPEC, arquitetura e plano 1.0) ficam no próprio Product, depois do bootstrap.
