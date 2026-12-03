# ADR-0052 — Instituição: Product independente, servidor C# com SQLite e loop de agentes próprio

## Status

Proposto. Fica pendente da decisão DEC-0070 do proprietário, que avalia o loop próprio frente ao ADR-0033. O código existe em `apps/institution` e funciona sozinho. Nenhum outro Product depende dele.

## Contexto

O proprietário pediu a plataforma institucional descrita em `02-MVP-Plataforma-Institucional.md`. Os requisitos vão de M01 a M18 e os testes de aceitação de A01 a A26. O documento pede cinco coisas:

- organizações, agentes e autoridade compostos livremente pelo dono ("cozinha, não livro de receitas");
- servidor C# próprio;
- cliente Android nativo;
- nenhum fornecedor obrigatório;
- operação contínua num host Linux, e não num celular.

## Problema

O pedido traz cinco necessidades:

1. Onde mora o estado.
2. Como os agentes executam com durabilidade, orçamento e permissões.
3. Como código não confiável é isolado.
4. Como o cliente fala com o servidor.
5. Como fica a relação com o ADR-0033, que veta a criação de um "terceiro Runtime" sem revisão.

## Opções

1. Montar a Instituição sobre o `AgentRuntime.Core` (ecosystem-ai).
2. Escrever um loop próprio, pequeno e dentro do Product, sem extração.
3. Usar um orquestrador externo (LangGraph, CrewAI, Temporal etc.).

## Decisão

Opção 2, como proposta. As razões técnicas observadas:

- **A unidade de trabalho é diferente.** O loop da Instituição é um passo por lease durável, com fencing token, checkpoint por chamada de ferramenta, efeito externo indeterminado e reserva/liquidação de orçamento por escopo. Tudo isso fica na mesma transação SQLite que o estado institucional.
- **A autoridade é central.** O loop chama o mesmo registro de comandos que a API humana. Autorização por concessão (ação × escopo de subárvore), aprovação ligada ao hash dos parâmetros, idempotência e auditoria ficam num lugar só.
- **Acoplar o `AgentRuntime.Core` a esse modelo** mudaria o contrato dele para todos os consumidores. Pela NN-022 isso exigiria uma revisão de extração com dois consumidores reais, o que não existe hoje.

Demais escolhas:

- **Estado:** SQLite (WAL, um escritor, transações IMMEDIATE, eventos e outbox na mesma transação). Arquivos e artefatos ficam endereçados por sha256.
- **Isolamento de execução:** bubblewrap (todos os namespaces, sem rede, prlimit, uid sem privilégio). Onde ele não existe (Android/Termux), `exec.run` fica indisponível e o motivo aparece na interface. Não há execução sem isolamento.
- **Modelos:** um adaptador OpenAI-compatível `/chat/completions` cobre OpenRouter, Groq, Mistral, Ollama, vLLM, LM Studio e similares. Custo desconhecido bloqueia, em vez de gastar sem medida.
- **Cliente:** Android nativo (.NET for Android, views nativas, sem WebView). O token fica cifrado com uma chave do Android Keystore. Eventos chegam por long-poll.
- **Exposição:** a API escuta só em loopback por padrão. Endereço privado (Tailscale/WireGuard) exige `--allow-remote` explícito.

## Consequências

- Passam a existir dois loops de agente no monorepo: o do Urbe/AgentRuntime e este. Se o proprietário preferir convergir, o próximo passo é uma Extraction Review (NN-022), sem reescrita silenciosa.
- O Product é independente: não depende do Hub (NN-003/NN-023), de outros Products (NN-002) nem de um fornecedor específico.
- Celular como host 24/7 não é suportado. O caminho de hospedagem é Linux (VPS gratuita, PC ou Raspberry Pi).

## Alternativas rejeitadas

- **Orquestradores externos:** acrescentam infraestrutura (Postgres/Temporal/Python) e não resolvem a autoridade central.
- **WebView/PWA:** contraria a direção de cliente nativo do pedido.
- **Docker obrigatório para o sandbox:** pesado para hosts pequenos. O bwrap entrega isolamento equivalente para scripts.

## Referências

- Documentos do MVP: `apps/institution/docs/`.
- Normas: NN-002, NN-003, NN-016, NN-020, NN-022, NN-023.
- Decisões: ADR-0011, ADR-0033, DEC-0050, DEC-0070.
