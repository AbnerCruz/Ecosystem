# Itens que precisam de decisão do proprietário (não respondidos aqui)

Cada item é **pendente**; nenhuma alternativa foi escolhida. Devem aparecer no portal (`decisions.json`, DEC-0007) pela governança; este arquivo apenas os lista com o objeto. Origem das siglas: dossiê 11 §9.

1. **DP-NUM-04 Onde vive o código 1.0 e se é reescrita ou evolução.** Fato observado: o protótipo C# em `apps/urbe/csharp` já implementa 10 de 18 escopos do dossiê (MATRIZ §2) e 5 de 24 NUM-R com teste; o mandato 10 §1 pede reconstrução desde fundamentos; AGENTS.md §1.2 proíbe outro cliente. Efeito: define se as prioridades #1-#3 entram no `Urbe.Core` atual.
2. **DP-NUM-03 Autoridade de identidade** (`.urbe/notas.json` x ID de recurso Eco). Bloqueia R04 e a prioridade #1.
3. **Sintaxe e representação persistente de variáveis/referências** (ex.: forma de `@PersonagemA`, escopo entre notas, rascunho x leitura). Exige ADR (NN-011); 10 §3 diz que a sintaxe final é estudo.
4. **Tecnologia do banco do usuário** (ou nenhum banco inicial) e política tipo->política de sync (R12). 10 §5 não impõe SQLite; exige ADR/NN-005.
5. **DP-NUM-01 Estágio "1.0 estável"** (ADD-0034: estágio é do proprietário) e **DP-NUM-02 evidência de aparelho** (ADD-0035 x 10:118): tratar como `known_issues`?
6. **DEC-0074** (IdP, TLS, quotas, hospedagem do eco-sync) e **DEC-0075** (Web/iOS): bloqueiam R05 em produção, R14-R15, R09/R10.
7. **F3: comportamento de um vault com nomes que só diferem por caixa** (hoje recusado inteiro): abrir somente leitura, avisar, ou manter recusa. Toca ADD-0033 ("sem limitadores").
8. **Escrita por plugin** (`PluginHost.WriteNoteAsync`): aceitar que vire a mesma rota do editor (afeta compatibilidade pública da API de plugins, NN-011).
9. **DP-NUM-06 Uso empresarial** (Numa x Mai) e **DP-NUM-05/08** (registro técnico `numa-dinamico`, README do plano): afetam escopo de R13-R15.
10. **Achado de governança (já registrado em 11 §9)**: keystore de desenvolvimento versionado em `apps/numa-dinamico/tools/` (AGENTS.md §7). Não inspecionado por mim.
