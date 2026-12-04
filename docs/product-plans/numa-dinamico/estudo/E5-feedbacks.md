# E5 — Matriz de feedbacks, problemas e requisitos

Fonte de máquina: [`feedbacks.json`](feedbacks.json), gerada por [`tools/gerar_feedbacks.py`](../tools/gerar_feedbacks.py) sobre [`snapshot-github.json`](snapshot-github.json). O snapshot reúne 513 Issues e PRs do Ecosystem, até o #1081, que citam o protótipo (Urbe/Numa, UC, CST), mais os números citados em commits.

## Resultado

Todas as 513 entradas estão mapeadas: `cobertura.py --estrito` dá 100%.

| Destino | Entradas | Significado no Numa 1.0 |
|---|---|---|
| incorporar | 235 | O relato ou a entrega vira critério do teste de aceite (`ACE-*`) da capacidade |
| processo | 168 | Governança, release, CI, roadmap: muda como trabalhamos, não o produto |
| historico | 42 | Casca Blazor/MAUI, dependências do app 1.8.4: só contexto |
| fora-do-escopo | 37 | Outro Product (Lunet, Hub, Atlas Forge, Ecosystem 1.0) citado no corpo |
| rejeitado | 31 | Simulação da cidade (ADD-0028) e IA local (retirada pelo proprietário em 16/11/2026) |

Tipos: uma Issue é **feedback** (relato, pedido ou ordem → requisito); um PR é **entrega** (comportamento já provado no protótipo, a reconstruir).

## Ordens e Issues abertas: interpretação

Estas são as que mais pesam, porque são pedidos do proprietário ainda sem resposta.

| Issue | Interpretação para o Numa 1.0 | Capacidade |
|---|---|---|
| #948 | O app é uma **representação 1:1 da pasta**, não uma sincronização. O que está na pasta aparece; o que o app mostra existe na pasta. Gravação rápida, multisseleção, botões que respondem na hora. | CAP-010, CAP-060 |
| #1005 | Ordem transversal de UX, dados e IA. Fontes copiadas em [`fontes/ux-2026-11-20/`](../fontes/ux-2026-11-20/). Detalhada abaixo. | CAP-181, CAP-041, CAP-130 |
| #1004, #986 | Motion graphics programável e nativo, no nível de ChatGPT/Claude. A IA não pode entrar em loop por ID de documento errado: as ferramentas operam por ID estável e devolvem erro tipado. | CAP-100, CAP-130 |
| #1000, #762 | O painel de etapas da IA travou o app. A UI nunca espera a IA; a lista de passos é virtualizada (1000 passos é o teste). | CAP-020, CAP-144 |
| #954, #899, #963 | PDF grande anexado derrubou o app (alocação de 512 MiB). Anexos são lidos em fluxo, por página, com teto de memória. | CAP-136, CAP-142 |
| #956 | Estudo à la NotebookLM: fontes → produtos (flashcards, quiz, vídeo) pelo mesmo motor de publicações. | CAP-164, CAP-100 |
| #955, #745, #746, #754, #756, #759, #760 | Chat de excelência: acesso flutuante, contexto da seleção, espaços por agente, permissões coerentes, menos densidade visual. | CAP-130–135, CAP-141 |
| #945, #805, #549 | Revisão do editor: teclado, toque, cursor, formatação, fórmulas, rolagem estável. A qualidade do editor é preservada e testada (R1–R8). | CAP-030–032, CAP-040 |
| #902, #551 | Painel vazio com fixação universal; leitura e estudo completos (CST-229–246). | CAP-160, CAP-036 |
| #872, #878, #879 | Confiabilidade do editor e Publicações com fontes vivas; abas explícitas. | CAP-039, CAP-090, CAP-094 |
| #809, #815 | Selo de autoria protegido; Desfazer/Refazer à vista. | CAP-050 |
| #818, #826 | Anexos de texto no chat; arquivos recebidos vão para a pasta real. | CAP-134 |
| #793 | Voltar do Android coerente; export do diário dos agentes. Patch notes são processo. | CAP-021, CAP-132 |
| #574 | Desempenho e acessibilidade no celular: metas medidas, não declaradas. | CAP-003 |
| #552, #553, #564 | Tutorial em painel; comentários e tags estilizados; relógio/timer como plugin. | CAP-180, CAP-035, CAP-080 |
| #838 | O visualizador HTML recebe conteúdo externo com isolamento. | CAP-033, CAP-150 |
| #603 | Diretriz de IA unificada (ADR-0033): o Numa não cria terceiro runtime compartilhado; a IA é do próprio Product. | CAP-148 |
| #281, #386, #550, #651, #852, #822 | Cobertas por capacidades já existentes; o restante é processo do protótipo. | — |
| #547, #561, #562 | Simulação: **rejeitada** (ADD-0028). | CAP-192 |
| PRs de dependências (#585–590, #998, #1079) | Do app 1.8.4 ou do Android do protótipo: histórico. | CAP-190 |
| #610, #657, #664, #860 | Outros Products: fora do escopo. | — |

### O que a ordem #1005 exige da arquitetura (vai para E7/E8)

1. Separar sete classes de dado: conteúdo humano, objetos do produto, ativos, área de trabalho transitória, estado privado por vault, estado privado global e cache. O Explorer só mostra conteúdo humano e objetos.
2. **Uma operação de domínio** serve UI, IA, plugins e automações. Não há segundo caminho de escrita.
3. Registro de capacidades tipado: gera a documentação e informa a disponibilidade real. O guia devolve NOT_FOUND em vez de resposta vaga.
4. A IA escolhe capacidades nativas. Teste de regressão: "crie 2 flashcards" produz exatamente 2 cartões num deck tipado, sem `write_plugin` nem nota extra.
5. Verificação do resultado contra a intenção, separada da execução.
6. Painéis são visões do domínio. Prioridade: Estudo > biblioteca de flashcards.
7. O editor é considerado excelente: preservar a qualidade.
8. Sessão nova abre na Home; continuação retoma o último estado. Nada de caixas dentro de caixas.
9. O doc 04 define o benchmark reproduzível (fixtures com 100 decks, 1000 cards e 1000 passos; 30 dias de uso simulado; cancelamento e morte do processo; backup e restauração; 320/412 dp, tablet e desktop) e a Definition of Done por jornada. Isso entra no PLANO-1.0 (E9) como suíte de aceite.

## Limites do método (declarados)

- **A classificação é por regras.** O título tem prioridade, depois o corpo. As Issues abertas e os erros vistos por amostragem foram revistos à mão (dicionário `MANUAL`). Numa amostra antes das correções, cerca de 30% erravam; depois, a amostra revista não mostrou erro, mas isso não é garantia para as 513.
- **PRs de release cobrem muitas capacidades.** São mapeados à principal; os itens individuais aparecem também pelas Issues e pelo rastreio CST/UC (E1).
- **Repositórios espelho não lidos.** O acesso a `AbnerCruz/Urbe` e `AbnerCruz/Numa` foi recusado nesta sessão. Feedbacks que só existem lá (ex.: `Urbe#50`) entram apenas quando citados nos documentos do protótipo (CONSOLIDATION, FeaturesCheck, OWNER-ORDERS), já cobertos em E1 e no rastreio das ordens.
- **Patch notes, CONSOLIDATION, EDITOR-REVIEW e relatos de crash/ANR** entram pelo rastreio de arquivos do protótipo (`subsistemas.json`) e pelas capacidades. Este documento cobre só GitHub.
- **Evidência de execução do protótipo** (no pin `e187d0e`, rodada neste contêiner, sem aparelho): `Urbe.Core.Tests` 1904/1904 e `Urbe.Client.Tests` 736/736 verdes (headless).
