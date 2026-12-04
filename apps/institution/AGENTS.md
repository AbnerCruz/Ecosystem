# AGENTS.md — Instituição

Estas regras complementam o `AGENTS.md` da raiz, sem contradizê-lo.

- **Comandos:** toda operação de estado passa por `Platform.Execute`, ou seja, pelo registro de comandos. Não crie um endpoint que escreva no banco por fora: autoridade, aprovação, idempotência e auditoria vivem ali.
- **Sem receitas:** não adicione organizações, cargos, papéis ou agentes predefinidos. Papel é texto livre, e só concessões dão autoridade.
- **Execução:** sem bwrap, `exec.run` e as ferramentas de script ficam indisponíveis. Nunca rode código sem isolamento.
- **IA simulada:** o modelo roteirizado (`ScriptedModel`) existe só nos testes. Nunca apresente esse modelo nem testes headless como IA real ou teste no aparelho.
- **Segredos:** ficam somente em `secrets.json` (0600) ou nas variáveis `INSTITUTION_SECRET_*`. Nunca entram em banco, log, backup, APK ou prompt.
- **Validação:** testes em `tests/Institution.Tests`. Rode também `dotnet run tests/consistency/Check.cs` na raiz.
