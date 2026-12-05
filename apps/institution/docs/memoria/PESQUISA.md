# Pesquisa: memória entre missões (servidor de agentes, .NET + SQLite)

Data: 2026-12-05. Método: 4 buscas, 1 leitura da documentação oficial do SQLite. Quando só li título ou trecho de busca, está dito. Nada foi testado em código.

## 1. Letta (ex-MemGPT)

- FATO: a documentação separa memória central (blocos editáveis no contexto; na versão legada, `core_memory_append/replace`), memória de recuperação (histórico, pesquisado por `conversation_search`) e memória de arquivo (passagens semânticas com tags; `archival_memory_insert/search`). Fontes: https://docs.letta.com/guides/core-concepts/memory/archival-memory/index.md e https://docs.letta.com/guides/legacy/memgpt-agents-legacy
- FATO: na arquitetura MemGPT, o próprio agente decide quando chamar a ferramenta de busca. Na documentação atual, o histórico antigo é compactado em resumo e o histórico completo vai para a recuperação.
- FATO: a busca de arquivo é semântica, e a documentação não cita ponderação por recência. Que entradas antigas ganhem peso igual às recentes é leitura de terceiro: https://publish.obsidian.md/cameron/reports/memory-decay-research (INFERÊNCIA).
- Issues: não encontrei nenhuma issue pública no letta-ai/letta sobre passagens antigas retornadas. Encontrei só a discussão https://www.github.com/cpacker/MemGPT/discussions/502, cujo conteúdo não li. Não cito como exemplo. Busca sugerida no repositório: "stale", "archival", "temporal".

## 2. Mem0

- FATO (paper, https://arxiv.org/pdf/2504.19413): pipeline em duas fases. Primeiro extrai fatos; depois um LLM escolhe ADD, UPDATE, DELETE ou NONE comparando com memórias semelhantes.
- FATO por relato de terceiro (https://zby.github.io/commonplace/agent-memory-systems/reviews/mem0/): na v3, `add()` só insere (ADD), com deduplicação por hash e vínculo de entidades. UPDATE e DELETE ficam em `update()` e `delete()`, chamados diretamente. Não conferi o código-fonte.
- Issues (leitura só de título ou trecho):
  - https://github.com/mem0ai/mem0/issues/4956: após a v3, a extração ficou de passagem única e só ADD. Isso bate com o relato acima e explica acúmulo de duplicatas.
  - https://github.com/mem0ai/mem0/discussions/4787: discussão sobre manter duas memórias quase iguais como comportamento de projeto.
  - https://github.com/mem0ai/mem0/issues/2066: título "Graph base relation saving works with extreme high token cost" (custo). A URL foi montada pelo número; não veio de um link da busca.
- RELATO DE TERCEIRO (https://dev.to/mukesh_13/mem0-auto-resolves-memory-conflicts-for-you-until-it-silently-deletes-one-you-still-need-4f4m): no modelo antigo, o passo de UPDATE apagou uma preferência que ainda era válida. Não verifiquei.
- CUSTO: a economia de tokens publicada (>90%) refere-se à recuperação. A extração fica de fora. Um relato estima cerca de 2 chamadas de LLM por escrita (INFERÊNCIA de terceiro).

## 3. SQLite FTS5 (https://sqlite.org/fts5.html)

- FATO, bm25: `bm25()` devolve valor negativo, então menor é melhor e a ordenação é ascendente. Pesos por coluna são argumentos opcionais, com padrão 1.0. Uso típico: peso maior para o título.
- FATO, unicode61: `remove_diacritics` aceita 0, 1 ou 2; o padrão é 1. Com 2, os diacríticos saem de todas as letras latinas. Para português, use 2: "coração" casa com "coracao", com os termos da busca e do índice normalizados da mesma forma.
- FATO, content table externa: a aplicação mantém o índice sincronizado. Triggers de INSERT, UPDATE e DELETE cuidam disso, mas só disparam em escritas futuras: as linhas que já existiam precisam de carga inicial. `INSERT INTO t(t) VALUES('rebuild')` reconstrói o índice a partir da tabela; não funciona em tabelas contentless.
- CUSTO (INFERÊNCIA): cada escrita atualiza tabela e índice, e os triggers somam trabalho. Medir é necessário.

## 4. Busca textual ou embeddings; RRF

- INFERÊNCIA: a busca textual basta quando a pergunta usa os mesmos termos do texto salvo (nomes, IDs, comandos, datas, siglas). Embeddings valem quando há paráfrase e a pergunta é conceitual, e cobram custo de cálculo, armazenamento e dependência de modelo.
- RRF: Cormack, Clarke e Büttcher, SIGIR 2009, pp. 758-759, método sem treino: pontuação = soma de 1/(k + posição) entre listas. O artigo usa k = 60. Fonte: https://plg.uwaterloo.ca/~gvcormac/cormacksigir09-rrf.pdf. A fórmula e o k vêm de citações em outros textos; não conferi o PDF.

## 5. Recomendação: menor incremento

Fase 1, sem embeddings nem LLM na recuperação:

- Três tabelas separadas: `instrucao_dono` (escrita só pelo dono), `decisao_projeto` (com ID e status) e `lembranca_agente` (candidata, com origem e status).
- Cada item tem escopo (organização e projeto), origem (quem, quando, link), versão, `revogado_em` e hash do conteúdo normalizado.
- Revogação gera tombstone com hash e ID. Recuperação filtra revogados e nunca reinsere um hash revogado.
- Edição cria nova versão; nunca sobrescreve.
- FTS5 em external content sobre `lembranca_agente` e `decisao_projeto`, com `tokenize='unicode61 remove_diacritics 2'`, triggers e bm25 com peso de título.
- Filtro SQL de escopo e autorização é aplicado antes do `MATCH`. Limite fixo de resultados. Nunca carregar o histórico inteiro.
- Cada resultado exibe a origem. Texto recuperado é dado, nunca instrução nem permissão: permissão vem só de tabela de autorização.

Fase 2, só se a medição justificar: RRF com embeddings, para paráfrase.

Riscos:
- Revogado reaparecer por texto parecido em outra versão (mitigar com hash normalizado e checagem por ID).
- Injeção de instrução vinda de memória (tratar como dado; testes com textos hostis).
- Filtro de escopo esquecido, vazando memória entre organizações (testes de autorização obrigatórios).
- Índice dessincronizado (contagem e rebuild periódicos, com teste).
- Crescimento sem poda (política de retenção por escopo).

Como medir:
- Conjunto de 50 a 100 perguntas com notas pertinentes rotuladas.
- Taxa de acerto e recall em k = 5.
- Falso positivo: item não pertinente ou não autorizado recuperado. Meta para não autorizado: zero.
- Latência p95 da consulta, em SQLite local.
- Custo: bytes por item e milissegundos por escrita com triggers. Tokens de LLM só quando houver extração ou embeddings.

## Limites desta pesquisa

Não li o texto completo de nenhuma issue. Não verifiquei o código do Mem0 nem do Letta. A pontuação RRF e o k = 60 vêm de citações. O único texto oficial lido foi a documentação do SQLite (até 100 mil caracteres da página).
