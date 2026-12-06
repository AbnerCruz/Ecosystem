# 04 — Revalidação dos bloqueios documentais

Relato independente da [#1101](https://github.com/AbnerCruz/Ecosystem/issues/1101), executado pelo Codex `gpt-6.2-sol` com esforço `medium`, sem autoria nos cinco dossiês. Preserva a [revisão original](README.md). As conclusões são específicas aos SHAs identificados.

## Primeira passagem — REV-001 e REV-002

A base remota de retomada é [`16d813446520aa4ea0548de1af293a0c45ff95e5`](https://github.com/AbnerCruz/Ecosystem/commit/16d813446520aa4ea0548de1af293a0c45ff95e5). O [PR #1094](https://github.com/AbnerCruz/Ecosystem/pull/1094) foi integrado em `69838fca778c9f46d09de7b7577e37d4a96384b8`. A leitura da base de retomada reproduziu os dois bloqueios originais. A checagem de caminhos relativos em 59 arquivos, incluindo as entradas Eco e os cinco dossiês, encontrou 392 ocorrências com destino existente. A checagem cobre destinos de links Markdown inline e ignora âncoras e links externos. A completude do índice foi conferida por leitura.

O primeiro checkpoint revisado foi [`053864d4e9781117e98075f8bb48e8a946b427c3`](https://github.com/AbnerCruz/Ecosystem/commit/053864d4e9781117e98075f8bb48e8a946b427c3), confirmado no remoto `docs/eco-1095-luna-mai`. A base comum com a retomada é `69838fca`.

| Achado | Resultado nesse checkpoint | Evidência e correção solicitada |
|---|---|---|
| REV-001 | Parcial | O [índice da Mai](https://github.com/AbnerCruz/Ecosystem/blob/053864d4e9781117e98075f8bb48e8a946b427c3/docs/product-plans/institution/README.md#L1-L5) agora usa um status estável e encaminha estado volátil às Issues e aos handoffs. O [documento 09, §6–7](https://github.com/AbnerCruz/Ecosystem/blob/053864d4e9781117e98075f8bb48e8a946b427c3/docs/product-plans/institution/09-Confronto-roadmap-e-mandato.md#L95-L109) ainda registra a falta de revisão de 03–05. Conferir 03–05 contra 06–09 e registrar cobertura e divergências por fonte. |
| REV-002 | Aberto | A [entrada Eco](https://github.com/AbnerCruz/Ecosystem/blob/053864d4e9781117e98075f8bb48e8a946b427c3/docs/eco/README.md#L16-L24) e [Transição](https://github.com/AbnerCruz/Ecosystem/blob/053864d4e9781117e98075f8bb48e8a946b427c3/docs/eco/18-Transicao.md#L26-L27) acrescentam os cinco dossiês. Ambas apontam Numa 12 para `12-Contratos-e-provas.md`, que não está na árvore da base de retomada. O [arquivo existente](../../product-plans/numa-dinamico/dossie/12-Requisitos-gates-e-estado-Eco.md) é `12-Requisitos-gates-e-estado-Eco.md`. O primeiro checkpoint também antecede a incorporação dos outros dossiês e dos complementos do Numa. Checagem de destinos no checkpoint isolado encontrou 14 ausências em 113 ocorrências de 12 arquivos. Revalidar o destino Numa 12 e a navegação também por `13-Numa` e pelo índice próprio do Numa na árvore combinada. |

O próximo checkpoint depende de um SHA remoto com os destinos válidos e uma revisão cruzada documentada. A reconstrução dos cinco produtos, os demais achados, as duas composições e as jornadas de Mensagens Eco serão avaliados no candidato combinado. Esta passagem verificou conteúdo, caminhos e histórico Git. As provas técnicas, G2 e CI oficial têm evidência própria.
