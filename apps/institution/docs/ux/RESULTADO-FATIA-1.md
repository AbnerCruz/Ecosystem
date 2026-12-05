# Fatia 1: primeiro fluxo implementado (antes e depois)

Capturas: "antes" em [`auditoria-0.1.0/`](auditoria-0.1.0/) (release 0.1.0) e "depois" em [`depois/`](depois/) (este branch).

**Limites:** as capturas são do emulador Android (320×640 dp e 1280×800 simulado), **não** de aparelho. O modelo usado na jornada é um **stub local** que imita a API OpenAI e devolve respostas fixas, todas marcadas "[stub]" e "teste, não é IA". Ele prova a interface e o caminho de dados, **não** prova IA real.

## Jornada no emulador

| Passo | Antes (0.1.0) | Depois | Captura |
|---|---|---|---|
| Entrar | Endereço, código e token empilhados, com jargão técnico | "Como você quer entrar?" Conta da Instituição aparece como indisponível no beta, com o motivo; "Usar meu próprio servidor" é o caminho direto, sem conta central | 00a |
| Servidor | Campo + "Testar conexão" | Uma pergunta por tela, com erro claro quando o campo está vazio ou o servidor não responde | 00b |
| Primeiro acesso | Código e nome abaixo do teclado | Tela própria; código errado dá mensagem humana | 00c, 00d |
| Já instalado | Token, com o comando `owner-token` no texto | "Entrar com um acesso", com orientação | largo-01 |
| Sede vazia | "Crie uma organização ou agente" | "Comece pelo seu assistente pessoal" + botão; nada é criado sozinho | 01 |
| Quem processa a IA | Formulário de texto, com custo `unknown` | Escolha entre OpenRouter, Groq, Modelo na minha máquina e Outro compatível, cada um com descrição | 02 |
| Provedor | 8 campos de texto | Nome, endereço e chave (secreta, só no servidor); resumo de erros no topo | 03, 04, 04b |
| Modelo | Digitado | Lista vinda do próprio provedor, com preço **informado**, **desconhecido** ou **grátis (informado)**. Preço não informado leva à pergunta "Tem preço / Grátis, eu confirmo / Não sei", nunca a um palpite | 05 |
| Assistente | Não existia | Nome + alternador "Pode criar e organizar missões", com explicação; criado só ao tocar "Criar assistente" | 06 |
| Ordem | — | A conversa abre direto; o assistente cria a missão | 07, 08 |
| Trabalho e custo | Custo cru, sem fonte | "Consumo": chamadas, tokens, custo **com fonte** e aviso de divergência quando o provedor informa custo num modelo declarado grátis (a falha relatada) | 11, largo-03 |
| Missão | Sem subtarefas | Subtarefas com autor e resultado, "N de M concluídas"; a missão-mãe **não fecha sozinha** | (teste de servidor) |
| Formulários | Ferramentas com vírgula, IDs, enumerações digitadas | Seletores com busca, nome e descrição; estado vazio explicado | 12, 13, 13b, 14 |
| Tela larga | Barra inferior esticada | Trilho lateral a partir de 840 dp | largo-* |
| Reabrir | — | Fechar e reabrir mantém sessão, assistente e consumo | 10 |

## Testes automáticos (servidor)

Arquivo: `tests/Institution.Tests/UxSliceTests.cs`. Rodada local: **56/56**.

- Provedor declarado grátis que informa custo → divergência visível; desconhecido nunca vira zero; estimado rotulado como estimado.
- Custo informado só por parte das chamadas → total **parcial**, nunca confirmado (QA 05/12).
- Subtarefa sem permissão de leitura não aparece em linhas, resultados, contagem, custo nem no ZIP; o vínculo de subtarefa não é autorização (QA 05/12).
- `MISSION.md` traz situação, resultado, subtarefas com autor e revisão.
- A missão-mãe continua aberta quando as subtarefas terminam.

**Problema conhecido, não causado por esta fatia:** o executor de testes às vezes aborta com `PAL_SEHException` **depois** do resumo, e numa rodada travou. Isso também acontece na `main` (a677deb), reproduzido em 1 de 3 rodadas lá e em 1 de 3 aqui.

## Lacunas desta fatia

- Tela larga: tem o trilho lateral, mas ainda não a divisão conversa | trabalho lado a lado do protótipo.
- A conversa liga ao consumo do assistente, mas o custo não é separado por ordem nem por conversa.
- Não testado: aparelho (Moto G32), IA real, pessoas (teste de compreensão).
- Convite, recuperação e troca de aparelho por QR: fatias seguintes (PLANO.md).
