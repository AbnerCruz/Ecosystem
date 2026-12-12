# Auditoria de testes que afirmam tempo absoluto (#1107)

Motivo: o CI de `82978977b` falhou porque `ScanOfAHugeHostileNoteStaysFast` afirmava 3 s de relógio num runner Windows
compartilhado; a causa real (varredura quadrática) já foi corrigida em `c724536a4`. Esta auditoria olha os outros testes
com limite de tempo absoluto em `apps/urbe/csharp/tests` e `platform/eco-sync/tests`. `apps/lunet2d` não foi tocado.

Método: tempo típico medido neste ambiente (4 núcleos, Linux, Debug), com e sem 4 processos de laço ocupado ("carga").
Margem = limite / tempo sob carga. Classes: seguro (margem >= 10x sob carga), frágil, ou mede propriedade de complexidade.
Os tempos de testes de UI vêm do `PerfLog` (só o trecho medido); os demais, da duração do teste ou de sondagem de escala.
Nenhum resultado é validação no aparelho (NN-017): são medidas headless/CI.

| Teste | Típico (ms) | Sob carga (ms) | Limite | Veredito | Ação |
|---|---|---|---|---|---|
| `AiAuthorshipTests.AttributingALargeNoteStaysFast` | ~20 (trecho medido; teste todo 245) | ~40; teste todo 500 | 400 ms | mede complexidade (diff linear) e frágil como número absoluto num runner lento | trocado por razão de escala t(16000 linhas)/t(2000) < 34 (linear = 8, quadrático = 64), melhor de 5 após aquecimento; correção do resultado mantida |
| `ConstellationTests.FiveThousandNotesGetTheirSkyQuicklyAndApart` | 135 (inclui JIT) | 300 a 345 | 2000 ms | mede complexidade; margem sob carga ~6x, frágil | trocado por razão t(20000)/t(2500) < 34 sobre posicionar + salvar + reabrir; asserts de correção (estrelas, separação, nada se move) mantidos |
| `VideoRenderTests.TwoThousandParticlesAt720pAreDrawnAndMeasured` | teste todo 710 (20 quadros + revisão) | teste todo 1130 | 1000 ms por quadro; 20 s na revisão | seguro (>= 18x sob carga mesmo contando o teste inteiro; entrada fixa no máximo permitido) | nenhuma: são guardas de travamento sobre entrada de tamanho fixo |
| `ProvaCIsolationAndConcurrencyTests.SqliteWriteLock...503` | 5300 | 5500 | 20 s | seguro por construção: a espera é o `BusySeconds` (5 s) do próprio store, determinística; margem 3,6x | limite agora derivado de `SyncStore.BusySeconds * 4` (mesmo valor, relação explícita) |
| `MemoryGraphScaleTests.TwoThousandMemories...` | 716 | 1280 a 1630 | 1500 ms, só com `URBE_PERF=1` | orçamento opt-in, fora do CI; falha sob carga (1,6 s) quando ligado. Dominado por `PotentialConflicts` (custo fixo ~250 ms: `Take(240)` e até 28 mil comparações) | nenhuma no teste. Achado de produto abaixo |
| `ActivityExpansionUiTests` (open300, limite 300) | 30 | 79 a 97 | 300 ms, só `URBE_PERF=1` | orçamento de percepção, opt-in; margem sob carga ~3x | nenhuma: é para rodar sozinho (documentado no teste) |
| `ActivityExpansionUiTests` (openHugeResult, 150) | 52 | 83 a 144 | 150 ms, só `URBE_PERF=1` | opt-in; margem ~1x sob carga | nenhuma, idem |
| `UxFoundationUiTests` (ux.press, 100) | 41 | 42 a 96 | 100 ms, só `URBE_PERF=1` | opt-in; margem ~1x sob carga | nenhuma, idem |
| `AssistantLongChatUiTests` (open400, 800) | 183 | 190 a 248 | 800 ms, só `URBE_PERF=1` | opt-in; margem ~3x | nenhuma, idem |

Os quatro de UI com `URBE_PERF=1` são orçamentos de desempenho percebido (NN-017), por desenho absolutos e só valem num
processo isolado; no CI normal o `if` os desliga e o que se afirma é só o comportamento. Não foram alterados para não
transformar um orçamento de produto em número arbitrário.

## Achado de produto (não corrigido: fora do escopo autorizado)

`MemoryGraph.Build` (`src/Urbe.Core/Assistant/MemoryGraph.cs`) é super-linear: sondagem com 1k, 2k, 4k, 8k e 16k memórias deu
Build de 2, 6, 16, 50 e 190 ms (cerca de 3 a 4x a cada dobra). Causa provável: `records.FirstOrDefault(r => r.Id == other)` dentro
do laço de relações, que varre a lista para cada relação (O(n²)). Em 2000 memórias custa ~10 ms (irrelevante hoje); só
aparece perto de 16 mil. Correção mínima sugerida: reutilizar um dicionário id para registro, como já existe `nodes`.
Fica registrado porque `Assistant/` está fora do escopo desta tarefa; um teste de escala (`Scaling.AssertNearLinear` com
4000 e 16000) deve nascer vermelho antes da correção.

## Fora da lista pedida, mas do mesmo padrão

`AdversarialReview2Tests.ScanOfManyDeclarationsAndUsesIsNotQuadratic` afirma 3 s absolutos (142 ms típico, 346 a 461 ms sob
carga: margem ~7x, frágil) e `ScanOfAHugeHostileNoteStaysFast` ainda afirma 3 s (típico 76 a 196 ms, sob carga até 375 ms;
margem ~8x). Candidatos ao mesmo `Scaling.AssertNearLinear`; não alterados aqui por não constarem da lista.

## Ferramenta nova

`apps/urbe/csharp/tests/Urbe.Core.Tests/Scaling.cs`: `Scaling.AssertNearLinear(prepare, small, big)` compara t(big)/t(small)
(melhor de 5 após aquecimento; piso de 0,5 ms no denominador); limite padrão = fator x raiz(fator) x 1,5, entre linear e quadrático.
Verificada com uma carga sintética quadrática (falha: x55 contra limite x34) e uma linear (passa), e com 4 laços ocupados
(os dois testes alterados passaram 5 de 5).

Limitação: a razão não pega uma regressão por fator constante (por exemplo 10x mais lento e ainda linear); isso continua
com os orçamentos `URBE_PERF=1` e as medições do PerformanceBudgetTests.


## Seguimento (coordenador): MemoryGraph.Build

O defeito super-linear de `MemoryGraph.Build` (relações achavam o alvo com `records.FirstOrDefault` por id) foi corrigido com um dicionário por id (o primeiro registro de um id vence, como antes). Teste novo `BuildingTheGraphGrowsNearLinearlyWithTheMemories` (2 mil -> 16 mil memórias, `Scaling.AssertNearLinear`): falhava antes da correção (x36,8 contra o limite x34, 1,5 s para 16 mil) e passa depois, 3 execuções seguidas. Era inofensivo na escala de hoje (~10 ms a 2 mil memórias); a correção evita o custo crescer com o histórico.
