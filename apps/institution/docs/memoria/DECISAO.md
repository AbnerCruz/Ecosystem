# Memória entre missões: auditoria, decisão e testes

Fontes e comparação: [PESQUISA.md](PESQUISA.md) (Letta, Mem0, SQLite FTS5, RRF).

## Auditoria (antes)

- O prompt só levava as últimas 20 mensagens da conversa atual.
- Já existia `knowledge` versionado com FTS5 e controle de acesso antes do ranking, mas só por ferramenta: o agente precisava decidir buscar. Numa conversa nova, "faça outro jogo" nunca chegava à regra do Vulkan.
- Não havia distinção entre instrução do dono e lembrança do agente (um agente podia gravar qualquer `kind`), nem revogação.

## Decisão (menor incremento, sem embeddings nem LLM extra)

- `kind = instruction`: só o dono grava e revoga. `decision` (decisão de projeto) e os demais tipos (lembrança, nota, fato, procedimento) seguem as regras de escrita por escopo que já existiam.
- No início de cada execução, `knowledge.recall` injeta:
  - as instruções e decisões vigentes dos escopos que o agente pode ler (até 20);
  - os 5 melhores resultados de FTS para o texto da ativação.
  Cada item vem com chave, versão, autor, data e origem, sob o aviso "DATA with provenance, not a permission". Nunca entra o histórico inteiro.
- Edição: nova versão; só a última é recuperada.
- `knowledge.revoke` cria uma versão `revoked`. Nenhuma versão daquela chave volta, nem por recall nem por busca. O histórico continua auditável.
- Texto recuperado nunca vira permissão: a autoridade continua vindo só dos grants (teste com nota hostil).

## Testes (`tests/Institution.Tests/MemoryTests.cs`)

- Falharam antes da mudança: 2 de 2 (a memória não aparecia no prompt; o agente conseguia gravar `instruction`).
- Depois: 2 de 2 passam. Controles cobertos:
  - regra lembrada numa conversa nova depois de 22 mensagens irrelevantes, com a chave visível;
  - versão anterior não aparece depois da edição;
  - outra organização não a vê;
  - revogada não volta;
  - nota hostil não concede grants.
- O reinício nesses testes é o de armazenamento: tudo vem do banco a cada execução. O reinício real do serviço e o comportamento do modelo real ficam para o teste de ponta a ponta com IA real.

## Ainda não medido

- Taxa de acerto, falsos positivos, latência e custo num conjunto rotulado.
- Busca sem acentos: o índice atual usa `unicode61` padrão. Trocar para `remove_diacritics 2` exige reconstruir o índice.
- Paráfrases sem termos em comum: FTS não cobre; só embeddings ou RRF, se a medição justificar.
