# Recuperação de backup do Numa: auditoria e lacuna fechada (#1107, 11/12/2026)

Escopo: dados sintéticos, diretórios temporários locais, código existente (`VaultArchive`, `ImportPipeline`, `ImportTransaction`). Nenhum serviço de backup novo, nenhum código de produto alterado, sem rede, credencial ou gasto. **Teste automatizado headless em Linux; não é validação em aparelho (NN-017).**

## O que já estava provado (por leitura e execução)
| Caminho | Prova existente |
|---|---|
| Export com manifesto (sha256 por arquivo), diários excluídos, pastas vazias como entradas de diretório | `VaultArchiveTests`, `EmptyFolderRoundTripTests` |
| Verificação do manifesto acha alterado/faltando/extra (nível do codec, em memória) | `VaultArchiveTests.ManifestVerificationFindsTamperedMissingAndExtraFiles` |
| Importação recusa backup que não confere (`ImportPipeline.cs:78`), limites, traversal, ZIP inválido | `ImportPipelineTests` (arquivos pequenos, em memória) |
| Transação de importação em disco real: falha de IO com rollback, reabertura recupera, revisão velha e cancelamento não alteram o vault | `ImportTransactionTests` (`DiskStorage`) |
| Restauração de backup de migração só em caminhos catalogados | `ImportPipelineTests.ExtractedMigrationBackupOnlyRestoresCataloguedPaths` |
| Eco Sync: persistência de réplica/outbox/cursor e reenvio após perda de resposta | Prova D (checkpoints 28 e 29), separado deste documento |

## Lacuna encontrada
Nenhum teste percorria **o caminho inteiro em pastas reais**: pasta de vault real → backup → pasta limpa, com hash de cada arquivo (nota Unicode, nota com CRLF, anexo binário de 300 kB, pasta vazia) e, ao contrário, **backup alterado, incompleto ou truncado recusado deixando intacto o vault que já estava na pasta de destino**.

## O que foi adicionado
`apps/urbe/csharp/tests/Urbe.Core.Tests/BackupRecoveryOnDiskTests.cs` (7 casos, só teste):
1. restauração em pasta limpa: todos os arquivos conferem byte a byte (sha256), a pasta vazia volta, nenhum diário de importação fica pendente;
2. restauração repetida é idempotente (0 escritas, árvore idêntica, sem segundo registro de importação);
3. anexo com 1 bit alterado e manifesto antigo: recusado ("não confere"), vault existente intacto;
4. arquivo listado no manifesto e ausente do ZIP: recusado, vault existente intacto;
5. backup truncado em 90%, 50% e 10%: recusado, vault existente intacto.

**Contraprova:** desligar a verificação do manifesto em `ImportPipeline.cs:78` (mutação temporária, revertida, não commitada) faz os casos 3 e 4 falharem; os de truncamento continuam recusados pela camada ZIP.

## Observação (não é defeito)
Uma restauração bem-sucedida deixa `.urbe/backup/import-<guid>/manifest.json` (registro da importação), por desenho do `ImportTransaction`; o teste o separa do conteúdo do vault e exige exatamente um.

## Limites
Só o caminho ZIP do Numa Core no Linux, com `IImportStorage` sobre pasta; os hosts Android (SAF) e `FolderVaultStorage` não foram exercitados aqui. Backup de dados do Eco Sync/Hub e restauração entre dispositivos não são cobertos. Criptografia de backup não existe no recorte. Reproduzir: `cd apps/urbe/csharp/tests/Urbe.Core.Tests && dotnet test --project Urbe.Core.Tests.csproj -c Release --filter-class "*BackupRecoveryOnDiskTests"`.
