using System.Text;
using Urbe.Core.Assistant;
using Urbe.Core.Sync;

namespace Urbe.Client;

internal sealed partial record NumaWorkspace
{
    internal bool Succeeds(NumaTableBinding binding)
    {
        if (Slot == null || Binding != (binding with { HistoryGeneration = Binding.HistoryGeneration }) ||
            Binding.Origin.AbsoluteUri != binding.Origin.AbsoluteUri) return false;
        var prior = File.ReadAllText(Path.Combine(Queue, "previous.scope")).Split('\n');
        return prior.Length is 3 or 4 && prior[^1] == "" && prior[0] == Owner &&
            prior[1] == binding.HistoryGeneration && (prior.Length == 3 || Guid.TryParseExact(prior[2], "N", out _));
    }

    // The old queue is never rebound, renamed or truncated. A single file replacement
    // selects all three reconciled journals after their on-disk copies have been checked.
    internal async Task<(NumaWorkspace Workspace, IReadOnlyList<IncomingDelta> Conflicts)> ReconcileAsync(
        NumaVaultSession live, IManagedNumaFolderHost? managed, HttpMessageHandler? handler,
        Func<bool> current, CancellationToken ct)
    {
        var updated = live.Binding;
        if (updated != (Binding with { HistoryGeneration = updated.HistoryGeneration }) ||
            updated.Origin.AbsoluteUri != Binding.Origin.AbsoluteUri || updated.HistoryGeneration == Binding.HistoryGeneration ||
            !NumaSyncDiscovery.Token(updated.HistoryGeneration) || !current())
            throw new NumaScopeChangedException();

        var storage = await OpenAsync(managed, existingOnly: true, ct);
        if (await storage.PickAsync(ct) is not { IsReadOnly: false } || !MatchesMountedStorage(storage))
            throw new NumaScopeChangedException();
        var next = this with { Slot = Guid.NewGuid().ToString("N"), Binding = updated };
        var pending = Path.Combine(next.Queue, "next.scope");
        using var guard = new FileStream(Path.Combine(Root, "reconciling.lock"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);
        void Check()
        {
            ct.ThrowIfCancellationRequested();
            if (!current() || !MatchesMountedStorage(storage) || File.ReadAllText(Marker) != Contents) throw new NumaScopeChangedException();
        }
        async Task Authorize()
        {
            Check();
            if (await live.Account.VerifiedAccessAsync(updated, ct) == null) throw new NumaScopeChangedException();
            Check();
        }
        await Authorize();
        if (Path.Exists(next.Queue)) throw new IOException("Destino da recuperação ocupado.");
        var selected = false;
        try
        {
            var conflicts = await Task.Run(() =>
            {
                using var http = TypedSyncAccountSession.OpenTransport(updated.Origin, updated.VaultId, updated.HistoryGeneration, handler);
                var server = new HttpSyncAuthority(http, updated.Scope.Space,
                    () => live.Account.VerifiedAccessAsync(updated, ct).GetAwaiter().GetResult()
                        ?? throw new NumaScopeChangedException(), ct);
                return AccountNoteJournal.StageRestoredHistory(Queue, next.Queue, Owner,
                    Binding.HistoryGeneration!, updated.HistoryGeneration!, updated.Scope, server, ct);
            }, ct);
            await Authorize();
            await storage.VerifyContentAsync(ct);
            var journal = SyncJournal.Open(new FolderAssistantStorage(Path.Combine(next.Queue, "notes")));
            foreach (var remote in conflicts.Where(c => !c.Deleted))
            {
                Check();
                var path = AccountNoteJournal.ConflictPath(remote.Revision);
                var text = journal.ReadPayload(remote.ContentHash!);
                if (SyncRevision.Of(remote.Path, text) != remote.Revision) throw new InvalidDataException();
                // If interrupted before marker replacement, a matching copy is already final.
                // An unrelated file at the same path is never overwritten.
                var bytes = Encoding.UTF8.GetBytes(text);
                if (await storage.ReadFileAsync(path, bytes.Length, ct) == null)
                {
                    // The selected SAF provider and the desktop storage both implement
                    // create-only with read-back. A torn or unrelated copy blocks selection.
                    await Authorize();
                    await storage.CreateMigrationFileAsync(path, bytes, ct);
                }
                if (await storage.ReadFileAsync(path, bytes.Length, ct) is not { Bytes: { } found } ||
                    !bytes.AsSpan().SequenceEqual(found)) throw new InvalidDataException();
            }
            await storage.VerifyContentAsync(ct);
            await Authorize();
            WriteNew(Path.Combine(next.Queue, "previous.scope"), Contents);
            WriteNew(pending, next.Contents);
            Check();
            File.Move(pending, Marker, overwrite: true);
            selected = true;
            return (next, conflicts);
        }
        catch (HttpRequestException ex) when (ex.StatusCode is System.Net.HttpStatusCode.Forbidden
            or System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.NotFound)
        {
            // A live refusal during a page request also invalidates the stored selection.
            throw new NumaScopeChangedException();
        }
        finally
        {
            if (!selected && Directory.Exists(next.Queue)) Directory.Delete(next.Queue, recursive: true);
        }

        static void WriteNew(string path, string contents)
        {
            using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(Encoding.UTF8.GetBytes(contents));
                file.Flush(true);
            }
            if (File.ReadAllText(path) != contents) throw new IOException("A geração não pôde ser confirmada.");
        }
    }
}
