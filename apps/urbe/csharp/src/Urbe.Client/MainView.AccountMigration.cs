using Urbe.Core;
using Urbe.Core.Data.Typed;
using Urbe.Core.Mutation;
using Urbe.Core.Sync;

namespace Urbe.Client;

public sealed partial class MainView
{
    // A restored folder stays local. Only an explicitly confirmed copy may enter the
    // current account. Never restore the source's settings, history, identity or queue.
    private bool IsAccountImport => _accountTables?.Notes != null || !ReferenceEquals(_vault, LocalRestoreStorage);

    private async Task CopyAccountTablesAsync(ImportSelection selection)
    {
        if (_accountTables is not { Notes: not null } session || !Current(session))
        {
            ShowLifeNotice("Confira o acesso ao cofre e selecione o backup novamente.");
            return;
        }
        var grant = _grantEnd;
        try
        {
            var archive = await ReadRestoreArchiveAsync(selection);
            var tables = await Task.Run(() => new FileTypedDataStore.BackupTables(archive), grant);
            if (!Current(session)) throw new OperationCanceledException();
            if (tables.Names.Count == 0)
            {
                await Dialogs.AlertAsync("Sem tabelas", "Não há tabelas para copiar neste backup.");
                return;
            }
            if (!await Dialogs.ConfirmAsync("Copiar tabelas para a Conta Abi?",
                $"Tabelas do backup: {string.Join(", ", tables.Names)}. Total de linhas: {tables.Count}. " +
                "A cópia vai para o cofre da conta aberta e será sincronizada. O original permanece intacto. " +
                "Notas, anexos, histórico e preferências não serão copiados aqui.", "Copiar")) return;
            if (!Current(session)) throw new OperationCanceledException();
            var count = await session.CopyFirstTablesAsync(tables, grant);
            if (!Current(session)) return;
            if (AccountTables?.Table is { HasCellDraft: false } grid) grid.Refresh();
            RefreshOpenNoteTableBlocks();
            ShowLifeNotice($"Tabelas copiadas neste aparelho. Total de linhas: {count}.");
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            ShowLifeNotice("O acesso ou o cofre mudou. Confira o cofre anterior antes de tentar novamente.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or DataStoreException)
        {
            await Dialogs.AlertAsync("Cópia das tabelas interrompida",
                ex is DataStoreException ? ex.Message : StorageProblems.Explain(ex));
        }
    }

    private async Task CopyIntoAccountAsync(ImportInspection inspection, string? folder)
    {
        if (_accountTables is not { Notes: { } journal } session || !Current(session) ||
            AccountNoteCreated is not { } created || _vault is not ISessionNoteStorage storage ||
            storage.AtlasVaultSessionKey is not { } key)
        {
            ShowLifeNotice("Abra a conta com acesso ao cofre antes de copiar.");
            return;
        }
        var lifetime = _grantEnd;
        bool SameTarget() => Current(session) && _vault == storage && storage.AtlasVaultSessionKey == key &&
            ReferenceEquals(AccountNoteCreated, created) && !lifetime.IsCancellationRequested;

        if (inspection.Kind == ImportKind.Backup || inspection.Manifest != null)
        {
            await Dialogs.AlertAsync("Backup local", "Use Restaurar em nova pasta. Depois, escolha Pasta inteira para copiar as notas e os anexos para a Conta Abi.");
            return;
        }
        var written = 0;
        try
        {
            if (folder != null && (folder + "/").StartsWith(LegacyCustomize.Folder + "/", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Escolha uma pasta de notas fora de Personalização.");
            var allowed = inspection.Files.Where(pair => !pair.Key.Split('/').Any(s => s.StartsWith('.')) &&
                !pair.Key.StartsWith(LegacyCustomize.Folder + "/", StringComparison.OrdinalIgnoreCase) &&
                (AccountNoteJournal.IsTextNote(pair.Key) || IUrbeVaultStorage.BinaryExtensions.Contains(Path.GetExtension(pair.Key))))
                .ToDictionary(StringComparer.OrdinalIgnoreCase);
            var folders = await storage.ListFolderPathsAsync(lifetime);
            if (!SameTarget()) return;
            var plan = ImportDocuments.Plan(inspection with { Files = allowed }, _contents, folder, _attachments, folders);
            if (plan.Kept.Count > 0)
            {
                // Renaming imported notes or keeping unrelated attachments could redirect their links.
                await Dialogs.AlertAsync("Há arquivos com o mesmo nome",
                    $"Nenhum arquivo foi copiado. Escolha outra pasta para preservar as referências.\n{plan.Kept[0]}");
                return;
            }
            if (plan.Skipped.Count != 0)
            {
                await Dialogs.AlertAsync("Anexo grande demais", $"O anexo {plan.Skipped[0]} excede o limite de importação. Nenhum arquivo foi copiado.");
                return;
            }
            var paths = plan.New.Select(n => n.Path).Concat(plan.Attachments.Select(a => a.Path)).ToList();
            if (paths.Count == 0)
            {
                await Dialogs.AlertAsync("Nada para copiar", "Não há notas ou anexos novos compatíveis. As tabelas e os metadados permanecem no cofre local.");
                return;
            }
            var target = string.IsNullOrEmpty(folder) ? "raiz do cofre" : folder;
            var message = $"Destino na Conta Abi aberta: {target}. Copiar {plan.New.Count} nota(s) e {plan.Attachments.Count} anexo(s) para sincronização? " +
                "A pasta original fica intacta. As tabelas, preferências e metadados permanecem locais. " +
                "Somente os arquivos listados serão copiados.\n\n" + string.Join("\n", paths);
            if (!await Dialogs.ConfirmAsync("Copiar para a Conta Abi?", message, "Copiar")) return;
            if (!SameTarget() || _refreshingFromDisk)
            {
                ShowLifeNotice("O acesso ou o cofre mudou. Nenhum arquivo foi copiado.");
                return;
            }
            var writer = new NoteMutationService(new MutationHost(this, async (path, text) =>
            {
                if (!SameTarget()) throw new OperationCanceledException();
                await EnsureFolderAsync(DirOf(path));
                if (!SameTarget()) throw new OperationCanceledException();
                PrepareAccountNoteWrite(created, key, path, text, created: true);
                await storage.CreateInSessionAsync(key, path, text, lifetime);
                if (!SameTarget()) throw new OperationCanceledException();
            }));
            writer.Mutated += OnMutated;
            await InBatchAsync(paths.Count, async () =>
            {
                foreach (var (path, text) in plan.New)
                {
                    if (!SameTarget()) throw new OperationCanceledException();
                    await writer.ApplyAsync(new NoteMutation(path, text, MutationActor.Person, MutationMode.Create));
                    written++;
                    if (!SameTarget()) throw new OperationCanceledException();
                    PublishAccountNoteWrite(created, AccountNoteCreated, key, path, text);
                    if (journal.Inspect(path, text) == AccountNoteJournalStatus.LocalOnly)
                        throw new IOException("A nota foi salva localmente, mas a fila não foi confirmada. Confira a nota antes de tentar novamente.");
                }
                foreach (var (path, bytes) in plan.Attachments)
                {
                    if (!SameTarget()) throw new OperationCanceledException();
                    await CreateImportedAttachmentAsync(path, bytes, lifetime);
                    written++;
                }
                return true;
            });
            if (SameTarget()) ShowLifeNotice($"{written} arquivo(s) copiado(s) neste aparelho. Confira o estado de sincronização nas notas.");
        }
        catch (OperationCanceledException)
        {
            ShowLifeNotice("Cópia interrompida. Confira os arquivos no cofre anterior. A origem foi mantida.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            await Dialogs.AlertAsync("Cópia interrompida", $"{written} arquivo(s) gravado(s). A origem foi mantida. {StorageProblems.Explain(ex)}");
        }
    }
}
