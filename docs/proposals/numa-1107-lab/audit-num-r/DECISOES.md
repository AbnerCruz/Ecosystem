# Decisões: engenharia reversível x reservadas ao proprietário

Nada aqui foi decidido por mim. Início de implementação e testes na #1107 está dispensado pelo proprietário (dispensa 7583537691; isto não afirma que G2 foi aprovado nem altera checks ou protocolo). Origem das siglas: dossiê 11 §9.

## A. Engenharia reversível (autonomia do mandato; não pedir ao proprietário)
Registrar em ADR/handoff pelo fluxo correto (NN-011 quando mudar persistência, protocolo ou tecnologia estrutural).
1. **DP-NUM-04 (recomendação de engenharia):** preservar o núcleo e o editor C# existentes (`apps/urbe/csharp`; o protótipo já implementa 10 de 18 escopos, MATRIZ §2) e implementar os fundamentos dinâmicos de forma modular, como evolução e não reescrita. Formalizar pelo fluxo correto (ADR). AGENTS.md §1.2 já proíbe outro cliente.
2. **DP-NUM-03:** ID estável local, independente de nome e caminho, com mapeamento explícito ao recurso Eco; editar nunca exige ID remoto. `.urbe/notas.json` segue autoridade local (NN-001); o mapeamento Eco é projeção declarada.
3. **Sintaxe e representação persistente de variáveis/referências** (forma de `@PersonagemA`, escopo, rascunho x leitura): sintaxe `.md` (ADD-0033), ADR.
4. **Tecnologia do banco do usuário** (ou nenhum no início) e política tipo->sync: ADR; 10 §5 não impõe SQLite.
5. **Rota de escrita de plugins** pela mesma via do editor (histórico, autoria, evento): ADR por afetar a API de plugins.
6. Ordem do backlog, sandbox de execução, estados de referência, sync de preferências/estudo: escolhas técnicas dentro do mandato.
7. Itens F3, F4, F5 e o 413 do servidor: **já resolvidos** (d65c9df, 07bf56c, 8265f41, f89bcaa).

## B. Reservadas (governança, estágio, despesa, assinatura, produção)
1. **DP-NUM-01** estágio "1.0 estável" (ADD-0034: do proprietário).
2. **DP-NUM-02** evidência de aparelho (ADD-0035: vira `known_issues`, nunca alegar CI/emulador como aparelho).
3. **DEC-0074** (IdP, TLS, quotas, hospedagem/deploy do eco-sync) e **DEC-0075** (Web/iOS e despesa Apple).
4. Assinatura Windows/macOS/Android e chaves; publicação (classe `extreme`).
5. **DP-NUM-06** uso empresarial Numa x Mai; **DP-NUM-05/08** registro técnico `numa-dinamico` e README do plano (governança).
6. Achado já registrado em 11 §9: keystore de desenvolvimento versionado em `apps/numa-dinamico/tools/` (AGENTS.md §7); não inspecionado por mim.
