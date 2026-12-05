# Matriz viva de paridade funcional da Instituição

Estado em 05/12/2026. Escrita por um agente de pesquisa; nenhum arquivo além deste foi alterado e nada foi commitado.

**Meta (diretriz do proprietário):** paridade **funcional** com Dots, Grok (bot/app), Claude (app, Claude Code e Claude Duet) e ChatGPT. Não é clone visual nem dependência das assinaturas deles.

## Como ler esta matriz

**Estados permitidos**

- **validado**: só com teste automatizado ou prova registrada. Stub ou roteiro fixo **não** valida comportamento de IA. Emulador **não** é aparelho.
- **parcial**: existe código ou prova com limites explícitos.
- **parcial/branch**: existe trabalho que **não** está integrado na `main`. Fica fora da release até ser integrado.
- **ausente**: não há código.
- **bloqueado**: depende de algo que só o proprietário pode fornecer (credencial, aparelho, decisão).

**Fontes e rótulos.** FATO vem com link. INFERÊNCIA é marcada como tal. As páginas dos concorrentes foram lidas pelo resumo de busca, não abertas uma a uma, salvo onde indicado. Quando as fontes divergem, a divergência aparece no texto.

**Estado da árvore.** O HEAD verificado é a branch `ccr-c61b92c8-sl3ghr-candidata`, 19 commits à frente de `origin/main` (`a677deb6`). Tudo o que está só nessa branch é tratado como "não integrado na main".

**Limites desta pesquisa.** Foram usadas 13 buscas. Não encontrei fonte oficial da Anthropic sobre o Claude Duet nos resultados (há cobertura da imprensa). Feedback público foi pouco: achei avaliações de loja e um ponto de conflito em documentação, mas não fiz varredura de fóruns e issues.

---

## Evidências da própria Instituição (lidas)

| Fonte | O que comprova |
|---|---|
| `apps/institution/src/Institution.Core/Application` (comandos) | 89 comandos distintos registrados, incluindo `agents.*`, `missions.*`, `triggers.*`, `grants.*`, `approvals.*`, `knowledge.*`, `artifacts.*`, `files.*`, `exec.run`, `web.*`, `resources.*`, `tools.*`, `providers.*` |
| `docs/autonomia/PROVA.md` | Prova curta com SIGKILL do serviço e reinício, fila com lease, gatilho de 60 s, executor bwrap. **Inferência usa stub** ("não é IA"). Sem aparelho, sem teste de 24 h |
| `docs/autonomia/SOAK.md` | Teste de 24 h **em andamento**, com risco de o contêiner ser recolhido antes |
| `docs/autonomia/VALIDACAO-G32.md` | Roteiro do Moto G32, **não executado** |
| `docs/blender/PROVA.md` | Equipe (coordenação, modeladora, revisora) faz um farol no Blender 4.0.2. **Inferência é stub**. Emulador, não aparelho |
| `docs/memoria/DECISAO.md` | Memória entre missões com origem e revogação. Testes 2/2. "Ainda não medido": acerto, latência, custo com modelo real |
| `docs/ux/RESULTADO-FATIA-1.md` | Jornada no emulador Android; consumo com fonte; testes 56/56. Modelo usado é **stub** |
| `docs/RELATORIO-DE-TESTES.md` | Suíte 46/46 (headless, modelo roteirizado); `web.fetch` real em example.com; bloqueio SSRF; benchmark |
| `docs/ia-real/evidencia/rodada2/` | Modelo real gratuito (`nvidia/nemotron-3-ultra-550b-a55b:free`). Estados `completed` para a criação de missão, agente e gatilho. **Não há evidência do código entregue** |
| `docs/ia-real/evidencia/rodada3/falha.txt` | Falha: JSON truncado (`JsonReaderException` na posição 4003) em um passo de execução com IA real |
| `ROADMAP.md` | Provedor real **disponível**: OpenRouter com a chave autorizada do dono, injetada pelo proxy da sessão de teste. Rodadas 2 a 5 em rota gratuita (custo informado 0), com 2 chamadas pagas anteriores (US$ 0,0018684). Ordem inédita **ainda não concluída** (ver docs/ia-real). Teste no G32 **não realizado** |
| Branches | `github` (conector GitHub, testado só com API falsa), `caixa` (simulado, sem dinheiro real), `clientes` (ADR-0053 proposto, ClientCore sem UI), `blender` e `autonomia` (provas) |

---

## Referências externas (fontes)

| Ref. | Fonte | Tipo | Observação |
|---|---|---|---|
| D1 | [OpenAI: introducing dots](https://openai.com/index/introducing-dots/) | oficial (resultado de busca, não aberto) | Lançamento em 29/09/2026 |
| D2 | [Dots: tasks and memory](https://learn.chatgpt.com/docs/dots/tasks-and-memory) | docs (resultado de busca) | Memória, notas próprias e tarefas |
| D3 | [TechCrunch: como a OpenAI transformou ferramentas de código em dots](https://techcrunch.com/2026/10/26/how-openai-turned-its-coding-tools-into-dots-an-always-on-personal-assistant/) | imprensa | Dots com trabalho em nuvem e Codex |
| G1 | [Grok: visão geral e conectores](https://docs.x.ai/grok/overview) | docs oficiais | Voz mãos-livres, Imagine, conectores, "Bring Your Own MCP" |
| G2 | [Grok: automações](https://x.ai/news/grok-automations) | anúncio oficial | Agendamentos para todos; gatilho por e-mail no SuperGrok |
| G3 | [Grok Bot: docs](https://docs.x.ai/grok-bot/overview) | docs oficiais (resultado de busca) | "Teammates" duráveis em computador na nuvem, aprovações, rotinas |
| G4 | [Grok Build: /loop](https://docs.x.ai/build/features/background-tasks) | docs oficiais (resultado de busca) | Limite de 50 tarefas agendadas ativas; loops expiram em 7 dias (dado de busca, não confirmado) |
| G5 | [App Store Grok](https://apps.apple.com/app/6670324846) | avaliações de usuários | Relato: personalizar estilo de voz faz a voz perder busca web. **Feedback, não fato verificado** |
| C1 | [Claude Duet (TechCrunch)](https://techcrunch.com/2026/10/22/claude-duet-app-is-anthropics-bet-on-agents/) | imprensa | Agente proativo em pré-visualização de pesquisa (out/2026), para assinantes elegíveis dos EUA. **Não encontrei o anúncio oficial da Anthropic nos resultados** |
| C2 | [Claude Code: routines](https://code.claude.com/docs/en/routines) | docs oficiais | Rotinas agendadas e por gatilho na nuvem; ainda em pré-visualização de pesquisa |
| C3 | [Claude Code: subagentes](https://code.claude.com/docs/en/sub-agents) | docs oficiais | Subagentes na mesma sessão; equipes e agentes em segundo plano são outra coisa |
| C4 | [Claude in Chrome](https://support.claude.com/en/articles/12012173-claude-in-chrome) | ajuda oficial | Navegação e cliques no Chrome, com controle de permissão. Prompt injection é o risco principal |
| C5 | [Claude: modo de voz](https://support.claude.com/en/articles/11101966-use-voice-mode) | ajuda oficial | Voz em beta em todos os planos; mãos-livres ou pressionar para falar |
| C6 | [MCP: conceitos do cliente](https://modelcontextprotocol.io/docs/learn/client-concepts) | especificação | Elicitation, roots e sampling. Roots e sampling aparecem como depreciados na versão 2026-07-28 |
| O1 | [ChatGPT: tarefas agendadas](https://help.openai.com/en/articles/10291617-scheduled-tasks-in-chatgpt) | ajuda oficial | Tarefas únicas ou recorrentes; gatilhos por Gmail, Slack e GitHub conforme o plano. **Conflito de planos entre páginas** |
| O2 | [ChatGPT: conectores](https://help.openai.com/en/articles/10291617-connectors-in-chatgpt) | ajuda oficial | Conectores de apps |
| O3 | [ChatGPT: voz (FAQ)](https://help.openai.com/en/articles/9260256-chatgpt-voice-mode-faq) | ajuda oficial | Upload de arquivos e Projects na voz (nota de 07/08/2026). O título da página não bate com o conteúdo, então confira |
| O4 | [ChatGPT: memória](https://help.openai.com/en/articles/6825453-chatgpt-memory) | ajuda oficial | Memória do ChatGPT |

Nota sobre o agente do ChatGPT: uma página diz que o "agent" foi substituído pelo ChatGPT Work; outras páginas ainda o descrevem como atual. **Conflito não resolvido**.

---

## Matriz por capacidade

### 1. Conversa

- **Referências:** Dots (D1, D2); Grok (G1); Claude (app, Claude Code); ChatGPT (O4). Todos oferecem conversa com memória e troca de modelo.
- **Estado:** **parcial**.
- **Evidência:** comandos `conversations.*` e `messages.*`; telas "Conversa" e "Conversar" (`Screens.cs`, `Screens2.cs`); a fatia de UX tem 10 testes em `UxSliceTests.cs` (o total de 56/56 é de uma rodada local da suíte inteira). Com IA real há uma rodada de modelo gratuito (`ia-real/rodada2`), mas com evidência limitada à criação de missão.
- **Dependências:** rodadas com IA real em andamento; as rodadas 3 e 4 expuseram falhas do servidor, já corrigidas (JSON de auditoria truncado, chamada escrita como texto, laço repetindo chamada).
- **Critério de aceitação:** uma conversa com modelo real, em rodada registrada, com resposta íntegra, sem truncamento, em dois provedores diferentes. Testes roteirizados não contam.

### 2. Voz

- **Referências:** Grok (G1, mãos-livres); Claude (C5, beta em todos os planos); ChatGPT (O3); Dots (usa voz, sem fonte detalhada).
- **Estado:** **ausente**.
- **Evidência:** busca no código não achou reconhecimento nem síntese de fala. Os únicos hits de "voice" estão em Android sem relação com voz.
- **Dependências:** escolha de provedor de voz (não há no catálogo de provedores); permissão de microfone no Android; decisão de produto sobre privacidade do áudio.
- **Critério de aceitação:** ditado e resposta falada em teste automatizado com provedor de voz simulado, e uma conversa falada com modelo real registrada em evidência.

### 3. Multimodal (imagem, arquivo)

- **Referências:** ChatGPT (O3, imagens e arquivos); Grok (G1, Imagine); Claude (anexos em conversa); Dots (D1, sem fonte detalhada).
- **Estado:** **parcial**. Saída visual existe; entrada de imagem para o modelo não existe.
- **Evidência:** `Screens2.cs` linhas 174–189 mostram imagens dos artefatos a partir dos bytes verificados; `files.write` e `artifacts.*` com SHA-256. **Não há comando que envie imagem ao modelo.** A captura `app-png.png` é do emulador.
- **Dependências:** modelo com entrada visual; limite de tamanho; política de dados.
- **Critério de aceitação:** imagem anexada numa conversa chega ao modelo (teste com provedor simulado que valide o payload) e aparece na resposta.

### 4. Artefatos (documentos, código, imagens)

- **Referências:** Claude (artefatos); ChatGPT (Canvas, O3); Grok (G1, Imagine); Dots (D3).
- **Estado:** **parcial**.
- **Evidência:** `artifacts.create`, `artifacts.list`, `artifacts.read`; versão por SHA-256 com proveniência (`origem = principal:<agente>/exec:<execução>`, `docs/blender/PROVA.md`); exibição de imagem no Android. Não há editor colaborativo nem pré-visualização de documentos.
- **Dependências:** editor de documento; pré-visualização de Markdown e código.
- **Critério de aceitação:** um documento criado por um agente pode ser editado pelo dono e revisado, com histórico de versões verificável em teste.

### 5. Pesquisa na web

- **Referências:** ChatGPT, Claude e Grok oferecem busca com citação. Dots usa navegador próprio (D3, dado de imprensa).
- **Estado:** **parcial**.
- **Evidência:** `web.search` e `web.fetch` em `Execution/Web.cs`; proteção SSRF; `web.fetch` real em `https://example.com` com 200 e sha256; bloqueio de `169.254.169.254` com `egress_denied` (`RELATORIO-DE-TESTES.md`).
- **Dependências:** provedor de busca; política de citação.
- **Critério de aceitação:** resposta com fontes e URLs citadas, validada com modelo real em uma consulta registrada.

### 6. Memória

- **Referências:** ChatGPT (O4); Dots (D2, memória e notas); Claude (memória, blog oficial); Grok (conectores).
- **Estado:** **parcial/branch**. A parte de memória entre missões está na branch `candidata` (commit `813d15b8`), não na `main`.
- **Evidência:** `docs/memoria/DECISAO.md`; `MemoryTests.cs` 2/2; instruções e decisões vigentes injetadas por `knowledge.recall`; revogação por versão. **Não medido:** acerto, falsos positivos, latência, custo com modelo real.
- **Dependências:** integração na `main`; medição com conjunto rotulado.
- **Critério de aceitação (proposta, a definir com o proprietário):** em conjunto rotulado com modelo real, a regra é lembrada numa conversa nova em uma taxa-alvo a fixar, com registro da rodada. Hoje, nada disso é validado.

### 7. Operação persistente e proativa (agendamento, gatilhos, app fechado)

- **Referências:** ChatGPT (O1, tarefas agendadas e gatilhos); Grok (G2, automações; G3, teammates); Claude Code (C2, rotinas na nuvem); Dots (D1, agentes sempre ativos); Claude Duet (C1, proativo).
- **Estado:** **parcial**. Provado com stub, no servidor.
- **Evidência:** `triggers.*` com `interval` (mínimo 60 s), `daily` e `event` (`Commands.Work.cs`); `Worker.cs`. `autonomia/PROVA.md` passou: SIGKILL e reinício do serviço durante execução, gatilho de 60 s, fila com lease. **Stub, não IA.** O teste de 24 h está em andamento e não terminou. Aparelho não testado.
- **Dependências:** teste de 24 h concluído; execução com modelo real; teste no G32.
- **Critério de aceitação:** prova com modelo real: app fechado, gatilho dispara, trabalho entregue e revisado, e serviço reiniciado no meio, tudo em evidência. Depois, o mesmo no G32, com validação humana registrada.

### 8. Coordenação de equipes de agentes

- **Referências:** Dots (D3, equipes de dots, visão de longo prazo); Claude Code (C3, subagentes); Grok Bot (G3, teammates); ChatGPT (Codex, O3).
- **Estado:** **parcial**.
- **Evidência:** `agents.*`; `missions.*` com responsável, dependências sem ciclo (`missions.add_dependency`), revisão (`missions.review`); prova de equipe de três agentes no Blender (`docs/blender/PROVA.md`). A cadeia usou **stub** ("[stub]").
- **Dependências:** equipe com modelo real; limites de custo por agente.
- **Critério de aceitação:** missão com três agentes e um revisor, conduzida por modelo real, com revisão aceita ou recusada em evidência.

### 9. Arquivos e código (escrever, rodar, testar)

- **Referências:** Claude Code (C2, C3); ChatGPT (Codex, O3); Grok Build (G4); Dots (D3, computador na nuvem).
- **Estado:** **parcial**.
- **Evidência:** `files.*` (leitura, escrita, append); `exec.run` em bwrap, com rlimits e sem rede; a prova do Blender rodou Blender 4.0.2 e capturou a janela. `memory_mb` tem teto do dono (`INSTITUTION_EXEC_MAX_MEMORY_MB`). `docs/autonomia/PROVA.md` rodou `python3 unittest`. Código escrito por modelo real: **não há evidência** (rodada3 falhou). Branch `candidata` tem "escrita de arquivo grande não derruba a execução" (`c267d392`).
- **Dependências:** modelo real que escreva código; teste no bwrap em máquina do proprietário (a prova notou que bwrap não iniciou em outra máquina).
- **Critério de aceitação:** modelo real escreve um módulo com testes, roda os testes e entrega com saída registrada, 3 de 3 vezes em rodada controlada.

### 10. Navegador e computador

- **Referências:** Claude in Chrome (C4); Claude desktop (navegador embutido, C4); ChatGPT (Dots com navegador próprio, D3); Grok Bot (G3, computador na nuvem).
- **Estado:** **ausente**. `web.fetch` não é navegador.
- **Evidência:** nenhum código de navegação ou automação de interface no repositório.
- **Dependências:** decisão de produto e de segurança (prompt injection, C4); permissão por site; sandbox de navegador.
- **Critério de aceitação:** navegação com permissão por site, em teste com página hostil que tenta injetar instrução e falha em executar. Antes disso, nada a validar.

### 11. Conectores e MCP como cliente

- **Referências:** ChatGPT (O2, conectores); Grok (G1, conectores e "Bring Your Own MCP"); Claude (conectores e MCP, C6); Dots (D1, mais de 4 mil apps via plugins, dado de imprensa).
- **Estado:** **parcial/branch** (conector GitHub) e **ausente** (cliente MCP).
- **Evidência:** branch `github` tem conector GitHub (App, tokens por operação, git no servidor), testado **apenas contra API falsa**. O roteiro com repositório real está em `docs/conectores/GITHUB-TESTE-REAL.md` e **não foi executado**. O comando `tools.register` existe, mas é ferramenta criada por agente, não cliente MCP. Não há código de cliente MCP.
- **Dependências:** integração do branch na `main`; GitHub App e repositório descartável (credencial do proprietário, **bloqueado**); decisão sobre MCP (C6 indica que roots e sampling estão depreciados).
- **Critério de aceitação:** GitHub: leitura e escrita num repositório descartável autorizado pelo dono, com evidência. MCP: lista de ferramentas de um servidor MCP público chamada com sucesso, em teste de contrato.

### 12. Permissões

- **Referências:** Claude Code (C3, permissões de ferramenta); ChatGPT (O2, conectores com aprovação); Grok Bot (G3, aprovações); Dots (D1, leituras em segundo plano só de leitura).
- **Estado:** **validado** (no servidor, por teste determinístico). Não é validação de comportamento de IA.
- **Evidência:** `grants.*` com revogação em cascata; `approvals.*` ligadas ao hash dos parâmetros, de uso único (SPEC M04, M05); `InstitutionTests.cs` e `AutonomyTests.cs`.
- **Dependências:** nenhuma para o servidor. Para a experiência, o teste no aparelho.
- **Critério de aceitação já coberto por teste; falta só a tela testada no G32.**

### 13. Custos e consumo

- **Referências:** ChatGPT (O1, tarefas contam no limite de mensagens, dado de página antiga); Claude (C4, navegador gasta mais limite); Grok (G4, limite de tarefas); Dots (D1, plano pago).
- **Estado:** **validado** no servidor (status `reported`, `estimated`, `declared_free`, `unknown`, nunca mostra zero para desconhecido; `CostView.cs`; testes em `UxSliceTests.cs`). **Custo real pago não medido.**
- **Evidência:** `resources.*`; testes de divergência e de custo parcial; `ia-real/rodada2` com modelo gratuito reportou custo zero.
- **Dependências:** provedor pago real (credencial do proprietário, **bloqueado**).
- **Critério de aceitação:** uma rodada com provedor pago, registrando custo reportado pelo provedor contra o calculado pela Instituição, com diferença explicada.

### 14. Plataformas (Android, iOS, desktop, web)

- **Referências:** Claude (app em iOS e Android, Claude Code no terminal e desktop, C2); ChatGPT (app e desktop, O3); Grok (app iOS e Android, G5); Dots (ChatGPT e Slack/Teams, D3).
- **Estado:** **parcial**. Servidor em Linux (deploy com systemd e backup, `ROADMAP.md`). Cliente só Android (`csproj` com `net10.0-android`, API 29+).
- **Evidência:** APK no **emulador** Android 14 (`RELATORIO-DE-TESTES.md`, `capturas-emulador/`). Teste no G32 **não realizado** (`ROADMAP.md`). Não há iOS, desktop nem web.
- **Dependências:** aparelho do proprietário (G32); decisão de produto sobre iOS e desktop; arquitetura de clientes (ADR-0053 proposto, branch `clientes`).
- **Critério de aceitação:** APK instalado no G32 pelo roteiro `VALIDACAO-G32.md`, com validação humana registrada. Emulador não conta.

---

## Pendências de validação e divergências

- **Teste no G32:** não realizado. Nenhuma linha acima pode ser "validado" por causa do aparelho.
- **Modelo real:** `ia-real/rodada3` falhou (JSON truncado). Nenhum comportamento de IA está validado.
- **Credenciais do proprietário (bloqueado):** GitHub real (App e repositório descartável) e aparelho G32. Rodadas pagas só pontuais, com registro.
- **Branches não integrados:** `github`, `caixa`, `clientes`, parte da memória e do executor na `candidata`.
- **Divergências de fonte:** planos do ChatGPT (tarefas agendadas e agent); planos do Claude Routines; detalhes de Dots (preço, região, número de dots). Cada uma está marcada no texto.

---

## Para a próxima candidata

**Requisito agora** (pelo que está escrito no `ROADMAP.md` e na `SPEC.md`):

1. Concluir uma ordem inédita com IA real (rota gratuita; rodada paga pontual só se necessária e registrada).
2. Teste no aparelho G32 seguindo `VALIDACAO-G32.md`, com validação humana registrada.
3. Integrar o que já está provado na `candidata` (memória, escrita de arquivo grande, agente preso) e reconciliar com a `main`.
4. Fechar o teste de 24 h (`SOAK.md`) ou registrar até onde chegou.

**Roadmap** (não é requisito desta candidata; não encontrei diretriz do proprietário que os torne obrigatórios):

- Voz (linhas 2).
- Entrada de imagem para o modelo (linha 3).
- Navegador e computador (linha 10).
- Cliente MCP (linha 11). Só o conector GitHub entra se o proprietário autorizar o teste real.
- Equipes de agentes com mais de três membros (linha 8).
- iOS e desktop (linha 14).
- Memória com medição de acerto (linha 6).

Não presuma que tudo acima é requisito desta candidata. Cada item precisa de autorização explícita antes de entrar no escopo.
