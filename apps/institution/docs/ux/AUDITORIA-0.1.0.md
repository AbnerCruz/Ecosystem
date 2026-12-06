# Auditoria da jornada real — Instituição 0.1.0

Data: 05/12/2026. Release auditada: `institution-v0.1.0`, com o APK `instituicao-0.1.0-beta.apk` (SHA-256 `19455df7…555db`) e o servidor `institution-linux-x64` da mesma release.

Ambiente da auditoria: emulador Android (AVD 320×640 dp, sem KVM, TCG) e o servidor 0.1.0 com dados novos em 127.0.0.1, ligado ao emulador por `adb reverse`.

**Limite:** isto **não** é teste no aparelho nem teste com pessoas. As observações são de um agente percorrendo a jornada. A tela larga foi simulada com `wm size 1280x800` e `density 160`.

As capturas estão em [`auditoria-0.1.0/`](auditoria-0.1.0/).

## Jornada percorrida

| # | Tela | Captura | Problema observado | Gravidade |
|---|------|---------|--------------------|-----------|
| 1 | Conectar instância | 01 | Três caminhos aparecem empilhados numa só tela: endereço, código de instalação e token. O endereço vem antes da pergunta "quem é você". Não existe conta da Instituição nem escolha entre servidor hospedado e servidor próprio. O jargão aparece ao usuário: "instância", "`institution owner-token`" e "install-code.txt dentro da pasta de dados". | Alta |
| 2 | Instalação preenchida | 02 | O código precisa ser copiado à mão de um arquivo no servidor. Não há QR nem link. O botão "Instalar e entrar" fica abaixo do teclado. | Média |
| 3 | Sede vazia | 03 | A tela vazia orienta a "criar organização ou agente". Não oferece o assistente pessoal nem diz qual é o primeiro passo útil (configurar um modelo). | Alta |
| 4–5 | Novo agente | 04, 05 | **Ferramentas são digitadas separadas por vírgula** (`messages.*, missions.*, …`), e o modelo é digitado como texto livre (`openai/gpt-4o-mini`). O app conhece as duas listas válidas: o catálogo de ferramentas (66 ferramentas) e os modelos do provedor. | Alta (falha comprovada) |
| 6 | Nova relação | 06 | Pede "De (id de organização/agente)" e "Para (id)". Os IDs precisam ser digitados. | Alta (falha comprovada) |
| 7 | Recursos | 07 | O texto "Sem contas de recurso: o uso é registrado, mas sem teto" é correto, mas técnico. | Baixa |
| 8 | Novo provedor | 08, 08b | O custo é digitado como `priced \| declared_free \| unknown`, com `unknown` como valor inicial. A moeda e os preços também são texto livre. Não há catálogo de modelos nem descoberta de preço. | Alta (falha comprovada) |
| 9 | Conta de recurso | 09 | O escopo é digitado como `instance \| org:<id> \| agent:<id>` e o tipo como `limit \| credit \| quota \| subscription_quota`. | Alta |
| 10 | Gestão | 10 | Mostra o ID cru da instância e os estados crus ("ativo", "bwrap"). | Média |
| 11–12 | Permissões → Conceder | 11, 12 | O texto ensina a sintaxe `missions.*`/`org:<id>`. A janela "Para quem" abre **vazia, sem explicação** quando ainda não existe agente nem pessoa. | Alta |
| 13 | Tela larga | 13 | Os elementos ficam esticados numa coluna só, e a barra de navegação inferior continua mesmo a 1280 dp. Aparecem estados crus ("healthy", "X64"). Faltam navegação lateral e divisão lista/detalhe. | Média |

## Falhas relatadas pelo proprietário, confrontadas com o código

| Falha relatada | Evidência no código (main a677deb) | Causa provável |
|---|---|---|
| Ferramentas digitadas com vírgulas | `Institution.Android/Screens.cs:194` | O formulário usa `A.Form` com campos de texto; não existe componente de seleção múltipla com busca. |
| Revisor escolhido por ID | `Screens.cs:208` (relações). Revisão e atribuição usam o mesmo padrão. | Mesma causa. |
| Preço com `unknown`/`declared_free` em texto livre | `Screens2.cs:230` e `Screens2.cs:248` | Mesma causa. O valor inicial `unknown` também bloqueia execuções (`Commands.Resources.cs`, Reserve). |
| Primeira execução mostrou custo ≠ 0 com provedor declarado grátis | `AgentRunner.cs:111` grava `reported_cost` do provedor. `Commands.Resources.cs` (Settle) ignora esse valor no débito quando `declared_free`, mas a interface o exibe. | Não há verificação de divergência entre a política declarada e o custo informado. **Não há prova de cobrança:** o número veio da resposta do provedor (`usage.cost`), não de uma fatura. |
| Missão-mãe ficou "ready" com a subtarefa concluída | `Commands.Work.cs:244`: o estado da mãe só muda por submissão própria. Não existe regra de agregação. | Falta uma regra de fechamento configurável. |
| O ZIP tem o resultado em `mission.json`, mas não em `MISSION.md` | `Commands.Operations.cs:185-200`: `MISSION.md` só traz descrição, critérios, contexto e instruções. | O texto legível não inclui resultado, revisão, subtarefas nem autores. |
| Status e logs técnicos expostos | capturas 10 e 13 | Falta uma camada de rótulos legíveis. |

## O que funciona e deve ser preservado

- O servidor é a autoridade: comandos, concessões, aprovações e auditoria.
- A instalação limpa começa vazia, sem receita (verificado: 0 organizações, agentes, missões e provedores).
- O segredo fica só no servidor.
- A janela de concessão já usa uma lista ("Para quem"): é a base certa, só falta o estado vazio.
- A base nativa Android funciona por toque. Descartá-la não se justifica (ver CRITERIOS-E-ALTERNATIVAS).
