# Fixture sintética da beta.70 (NUM-R11)

Dados inventados para o teste `Beta70CompatTests`. Não são notas de uma pessoa.

**FATO:** a tag `urbe-csharp-v2.0.0-beta.70` (`8f98bf796`) já grava `.urbe/notas.json` com `versao` 1 (`NoteLibrary`). Esta pasta repete esse registro, uma nota, `.urbe/mapa.json` e `.urbe/mundo.json`. O código da main só lê. O teste confere que a migração faz backup e não reescreve os dois arquivos da cidade.
