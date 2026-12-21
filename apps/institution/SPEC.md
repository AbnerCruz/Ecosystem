# SPEC — Instituição

Esta SPEC é derivada do contrato do MVP (`02-MVP-Plataforma-Institucional.md`). Cada requisito aponta para o lugar onde está implementado.

| Req. | Conteúdo | Onde |
|---|---|---|
| M01 | Instalação com código de uso único, dono e tokens revogáveis | `Application/Bootstrap.cs`, `tokens.*`, CLI `owner-token` |
| M02 | Composição livre de organizações (árvore, move, estados) e relações arbitrárias | `organizations.*`, `relations.*`, `memberships.*` |
| M03 | Agentes com instruções versionadas, modelo, ferramentas, ativação e estado | `agents.*` |
| M04 | Autoridade por concessão (ação × escopo), delegação limitada, revogação em cascata, sem autoelevação | `Application/Authz.cs`, `grants.*` |
| M05 | Aprovações ligadas ao hash exato dos parâmetros, de uso único e consumo atômico (`rowsAffected == 1`) antes do efeito; prazo em `expires_at` encerra espera e pode bloquear missão; agente não reescreve as próprias instruções | `approvals.*`, `Platform.ConsumeApproval`, `Platform.ExpireDueApprovals`, `agents.update` |
| M06 | Conversas entre humanos e agentes; mensagem acorda o agente | `conversations.*`, `messages.*` |
| M07 | Missões com responsável, dependências sem ciclo, evidência, revisão humana | `missions.*` |
| M08 | Execução durável com lease, fencing, retomada e cancelamento | `Runtime/Worker.cs`, `executions.*` |
| M09 | Gatilhos por agenda e por evento | `triggers.*`, `Worker.Tick` |
| M10 | Provedores OpenAI-compatíveis, sem fornecedor obrigatório; falhas classificadas | `Runtime/ChatCompletionsAdapter.cs`, `providers.*` |
| M11 | Orçamento: reserva, liquidação, contas por escopo, custo desconhecido bloqueia | `resources.*` |
| M12 | Arquivos de workspace, execução isolada (bwrap), web com proteção SSRF | `files.*`, `exec.run`, `web.*` |
| M13 | Ferramentas criadas por agentes: registrar → testar → ativar → invocar | `tools.*` |
| M14 | Conhecimento com busca e escopo de leitura | `knowledge.*` (FTS5) |
| M15 | Artefatos versionados por sha256 com proveniência | `artifacts.*` |
| M16 | Auditoria append-only; eventos em tempo real | `audit.list`, `/api/v1/events` |
| M17 | Backup (cifrado opcional, sem segredos), restauração, pausa global | `backups.export`, CLI `restore`, `instance.set_dispatch` |
| M18 | Handoff com agentes externos (Claude Code/Codex) por pacote | `missions.export_package`, `/missions/import_result` |

Fora do escopo do MVP:

- multi-instância e federação;
- intermediação de assinaturas Claude/ChatGPT (proibida sem autorização comprovada);
- celular como servidor 24/7.
