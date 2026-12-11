# Revisão adversarial 2 (U)

**Esta NÃO é a revisão independente exigida pelo protocolo §10.5.** É uma inspeção defensiva do próprio código feita por um agente de contexto novo, sem acesso a dispositivo. Nada aqui é validação no aparelho (DEVICE). Só entram defeitos reproduzidos por teste que falhava antes (`apps/urbe/csharp/tests/Urbe.Core.Tests/Review/AdversarialReview2Tests.cs`).

Escopo: `Urbe.Core/Semantics/*`, `Urbe.Core/Data/*`, ponte `SemanticCalc`, codificação privada de valores (`SemanticLiteral`), `SemanticMutations`, fiação do Client (leitura). Fora do escopo por ordem: Sync, Mutation, Mai, PluginHost, assistente, platform, institution, workflows, governança.

| ID | Sev. | Defeito | Evidência | Status |
|----|------|---------|-----------|--------|
| ADV2-01 | Alta (perda de dado) | Ancorar `@a =` (valor vazio, sem aspas) inseria `^sym-…` antes do `=`, e a declaração deixava de existir (virava texto e uso). Gravado pelo salvar do editor. | `AnchoringAnEmptyDeclarationKeepsItADeclaration` | Corrigido: `SemanticAnchors.Ensure` não ancora valor vazio (a gramática não lê marcador ali); fica provisório. |
| ADV2-04 | Média (DoS) | `SemanticSyntax.Scan` era quadrático em declarações × usos (`Any`/`FindIndex` por uso): 20 mil declarações e 20 mil usos levaram 15 s, sem limite, no thread de quem lê. | `ScanOfManyDeclarationsAndUsesIsNotQuadratic` | Corrigido: conjunto de posições e busca binária do dono. |
| ADV2-05a | Alta | `SemanticMutations.ApplyAsync` só desfazia em `NoteMutationException`/`IOException`; um `UnauthorizedAccessException` no meio deixava renomeação pela metade, sem rollback. | `AnUnauthorizedAccessFailureMidwayStillPutsWrittenNotesBack` | Corrigido: qualquer exceção (exceto cancelamento) dispara o rollback. |
| ADV2-05b | Alta | Falha depois da escrita em disco da nota corrente (ex.: persistir o histórico) não a incluía no rollback, e a mensagem dizia "as outras notas voltaram". Nota ficava renomeada. | `AHistoryPersistFailureAfterTheWriteIsRolledBackToo` | Corrigido: a nota que falhou entra no rollback se o texto persistido já é o novo. |
| ADV2-06 | Média | `FileTypedDataStore.Commit`: falha da compactação automática (otimização) depois do log durável lançava exceção, e o chamador tratava como transação perdida (retentaria; entidade já gravada). | `ACompactionFailureAfterADurableCommitDoesNotFailTheCommit` | Corrigido: falha de E/S da compactação é adiada para o próximo commit. |
| ADV2-03 | Média | Texto real da nota com U+E221..E27E (ex.: Font Awesome Extension) é "decodificado" pelo `MarkdownEngine.Render` para ASCII (`` vira `*`), pois a decodificação não distingue valor codificado de texto original. Só na leitura/exportação HTML, o arquivo não muda. | teste `RealPrivateUseCharactersInANoteAreNotRewrittenByTheEngine` (marcado `Skip`) | **Corrigido em `c5b49529c`:** cada caractere codificado vira o par marca U+FDD0 + caractere deslocado; só pares são decodificados, então U+E2xx reais ficam intactos (teste sem `Skip`, mais 3 de ida e volta). Colisão residual: nota com U+FDD0 (não caractere) imediatamente antes de um U+E221..E27E. |

## Examinado sem defeito reproduzido
- Marcadores em notas CRLF: só o marcador é inserido (teste `AnchoringKeepsCrlfAndAddsOnlyTheMarker`). BOM é removido pelo leitor; um BOM literal no texto impediria reconhecer a 1ª declaração, mas o leitor não o entrega.
- Valores com pontuação não vazam caracteres privados em DOCX, EPUB e ODT (`ValuesWithPunctuation...`).
- Regex em notas hostis (`<!--`, `%%`, `$$`, crases desbalanceadas, 60 mil repetições): abaixo de 3 s.
- Log tipado: cauda truncada é descartada, registro corrompido no meio é recusado (cobertos pelos testes existentes); segundo escritor é recusado pelo lock.

## Não verificado
Corrida do Client: `AnchorAsync` reabre a nota (`Editor.Open`) depois de um `await`; digitação durante a escrita pode ser descartada. Não reproduzido (exige teste de UI com o editor). Registrado como suspeita, não como defeito. Políticas de codificação UTF-16 do `VaultWriter.PlanOne` recusam editar originais não UTF-8 (comportamento documentado), sem defeito visto.


## Retificação ADV2-04b (coordenador)

O CI de `82978977b` falhou em `csharp-portable` e `csharp-client-native (windows-latest)` no teste `ScanOfAHugeHostileNoteStaysFast("<!--")` (3,7 s contra o limite de 3 s). A medição local mostrou que não era só lentidão do runner: o caso `<!--` sem `-->` seguia **quadrático** (120/165/629/2480 ms ao dobrar 15 mil → 120 mil repetições), porque `<!--.*?-->` varre até o fim do texto a partir de cada abertura. A correção anterior do ADV2-04 cobria só declarações × usos. Agora o comentário HTML é achado em uma passada linear (`HtmlCommentSpans`; após o primeiro que não fecha, nenhum seguinte fecha), a regex ficou só com as tags, e o teste usa 200 mil repetições: sem a correção o caso levou 8,1 s localmente, com ela fica bem abaixo do limite. Não houve aumento de limite nem retentativa.
