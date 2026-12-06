# Protótipo do primeiro fluxo e teste de compreensão

O protótipo clicável está em [`prototipo/index.html`](prototipo/index.html). As capturas, geradas com Playwright, estão em `prototipo/capturas/`: `estreito-*` a 360 dp e `largo-*` a 1280 dp.

O fluxo:

1. Entrar.
2. Informar o servidor.
3. Escolher quem processa a IA (provedor ou máquina própria) e o modelo, com o preço marcado.
4. Criar o assistente por ação explícita.
5. Dar uma ordem.
6. Ver as subtarefas, quem fez cada uma e o custo, com a fonte do valor.

Na tela larga, o app usa um trilho lateral e mostra a conversa ao lado do trabalho. Na tela estreita, usa uma coluna e navegação inferior. O menu só aparece depois do login.

Os dados do protótipo são **ilustrativos** e não vêm de um servidor. "Llama 3.3 70B grátis" é um exemplo de rótulo, não uma afirmação de preço.

## Percurso cognitivo (feito por agente, **não** é teste com pessoas)

Para cada passo, quatro perguntas:

- (a) A pessoa sabe o que fazer?
- (b) Vê o controle?
- (c) Associa o controle à intenção?
- (d) Entende o resultado?

| Passo | a | b | c | d | Risco encontrado |
|---|---|---|---|---|---|
| Entrar | ✓ | ✓ | ? | ✓ | "Conta da Instituição" desabilitada pode frustrar. Mitigação: dizer por quê e quando. |
| Servidor | ? | ✓ | ✓ | ✓ | Quem não instalou o servidor não sabe o endereço. Precisa do link "Como instalar" e de QR/convite (fase 2). |
| Modelo | ✓ | ✓ | ✓ | ? | A diferença entre preço "informado" e "estimado" não é óbvia. Mitigação: legenda ao lado (larga) ou "?" (estreita). |
| Assistente | ✓ | ✓ | ✓ | ✓ | — |
| Ordem | ✓ | ✓ | ✓ | ? | Precisa mostrar o estado "trabalhando" na conversa, e não só no Trabalho. |
| Trabalho e custo | ✓ | ✓ | ✓ | ✓ | "R$ 0,00 informado" precisa diferir visualmente de "desconhecido". |

## Protocolo de teste para a QA (Mai), com pessoas e sem guia na tela

1. Entregar o APK e o endereço de um servidor de teste. Não explicar o app.
2. Tarefa: "Faça o assistente pesquisar algo e descubra quanto custou."
3. Observar sem ajudar e registrar:
   - onde a pessoa hesitou por mais de 5 s;
   - toques errados;
   - se ela conseguiu dizer de onde veio o valor do custo.
4. Repetir em tela estreita (celular) e larga (tablet ou janela de desktop).
5. Guardar as capturas e as lacunas no handoff de QA.

**Nenhum resultado humano foi registrado até agora.**
