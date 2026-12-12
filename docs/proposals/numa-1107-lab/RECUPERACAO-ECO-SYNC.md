# Recuperação do banco do Eco Sync local: auditoria e lacuna fechada (Prova C, #1107, 11/12/2026)

Escopo: o banco SQLite do servidor eco-sync, que o ZIP do Numa **não** cobre (ver `RECUPERACAO-BACKUP.md`). Dados sintéticos, processo local em loopback, tokens de laboratório; nenhum serviço novo, nenhum código de produto alterado, sem credencial real, gasto, tabelas, Web ou workflow. **Teste automatizado em Linux; não é validação em aparelho nem prova de produção (NN-017).**

## Mecanismo existente e autorizado
Runbook em `docs/proposals/eco-sync-defensive/prova-c-recuperacao-e-limites.md` §3: backup com a API de backup do SQLite (`sqlite3 .backup`, `VACUUM INTO` ou, em código, `SqliteConnection.BackupDatabase`), `integrity_check`, restauração com o servidor parado (copiar o backup, **apagar `-wal` e `-shm`**), subir o servidor. O CLI `sqlite3` não está instalado neste contêiner; o teste usa a API em código, que o runbook nomeia ("é o que o teste faz"). Nenhum backup agendado, retenção ou criptografia existe (lacunas já registradas lá).

## Já provado antes (`ProvaCRecoveryTests`)
Backup online consistente com escritores ativos; restauração em servidor novo sem buracos de `seq`; a cabeça continua; uma operação antiga volta `duplicate`; cursor além da cabeça recebe 400; `VACUUM INTO` válido; banco corrompido é recusado, não recriado; `kill -9` repetido. Prova D (reabrir o mesmo banco) **não** é restauração e não foi reutilizada.

## Lacuna
A restauração só era comparada por números de `seq`. Nada comparava o **conteúdo** (corpo, revisão do registro, tipo da operação, autoria) com o original, com mais de um autor, edição, exclusão, conflito e corpo grande, nem o reenvio idempotente por principal depois de restaurar.

## Adicionado: `platform/eco-sync/tests/Ecosystem.Sync.Tests/ProvaCBackupContentRestoreTests.cs` (2 testes, só teste)
Histórico sintético no espaço `shared-name`, dois principais (`tenant-a`, `tenant-b`): nota Unicode e matemática, edição de B sobre a revisão de A, rascunho de A excluído por B, nota de ~20 kB, edição velha de A recusada com `conflict`, nota só de B.
1. **Conteúdo idêntico:** backup online verificado (`integrity_check = ok`) → restauração num diretório limpo e servidor novo (runbook: `-wal`/`-shm` removidos) → o histórico completo (todas as páginas, cada delta como o servidor o serializa: corpo, revisão, tipo, autor) é igual ao do original, visto pelos dois principais; uma operação gravada no original depois do backup **não** aparece; `Invariants.Check` passa.
2. **Reenvio idempotente por principal:** cada operação reenviada pelo seu próprio principal volta `duplicate` com o `seq` e o autor originais, sem gravar nada; a operação perdida depois do backup é `accepted` de novo no `seq` seguinte à cabeça restaurada, com autor correto; cursor da história perdida recebe 400.
3. **Comparação não vazia:** um backup mais antigo restaura um prefixo estrito do histórico (igual até ali, diferente do final); reenviadas as operações posteriores, as duas histórias voltam a coincidir operação por operação.

**Contraprova (mutação temporária, revertida, não commitada):** anular o `author` de uma linha do backup antes de restaurar faz o teste 1 falhar ("Collections differ at index 1", sem `"author":"tenant-b"`).

## Limites e achados
- Backup **sem escritores** durante o teste de conteúdo (ponto consistente; a consistência com escritores ativos já era coberta). Servidor de restauração é Kestrel em processo (`TestHost`), não um segundo executável; `ServerProcess` só existe para `kill -9`.
- Não cobre: backup agendado, retenção, criptografia, cópia externa, disco de produção (`fsync` do contêiner), tokens/concessões (vêm de configuração, não do banco), clientes reais (Numa) reconciliando após restaurar.
- **Achado, não corrigido:** `ProvaCNetworkAndInputTests.OversizedBody_DeclaredOrChunked_IsRefusedWith413_WithoutBufferingIt` (teste anterior, soquete bruto) falhou 1 vez em 3 execuções da suíte completa e 0 em 12 execuções isoladas da classe. Causa não investigada (provável corrida de soquete sob carga paralela). Não toquei no teste.
- Reproduzir: `dotnet test --project platform/eco-sync/tests/Ecosystem.Sync.Tests/Ecosystem.Sync.Tests.csproj -c Release --filter-class "*ProvaCBackupContentRestoreTests"`.
