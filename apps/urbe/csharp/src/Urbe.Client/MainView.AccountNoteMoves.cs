using System.Security.Cryptography;
using System.Text;
using Avalonia.VisualTree;
using Urbe.Client.Ui;
using Urbe.Core;
using Urbe.Core.Sync;

namespace Urbe.Client;

public sealed partial class MainView
{
    private bool _applyingAccountNote;

#if NUMA_IDENTITY_PILOT
    private bool NoteWritesInProgress => !Editor.CanSwitchAccountVault;
#else
    private bool NoteWritesInProgress => Editor.UnsavedNotes.Count != 0;
#endif

    // A remote edit can finish while the confirmation dialog is open. The old
    // selection must not authorize moving the replacement revision.
    private bool SelectedNoteUnchanged(UrbeDocument selected)
    {
        if (_accountTables?.Notes == null || (!_applyingAccountNote && _store?.Get(selected.Path) == selected)) return true;
        ShowLifeNotice("A nota mudou. Confira a versão atual antes de continuar.", ToastKind.Warning);
        return false;
    }

    // Capture the owner and revision *before* touching the native file. Only the verified
    // local operation enters the outbox. Never send, or replay into a replacement lease.
    private async Task<bool> WriteNoteMoveAsync(UrbeDocument doc, string? to, long now,
        string failure, Func<Task> write, Func<Task<bool>> happened)
    {
        if (_accountTables is not { Notes: { } notes } session || _batch > 0)
            return await WriteOrAskAsync(failure, write, happened);
        if (!Current(session) || _applyingAccountNote || NoteWritesInProgress) return false;
        var lockEditor = Editor.IsVisible && Editor.Current?.Path == doc.Path && Editor.IsEnabled;
        if (lockEditor) Editor.IsEnabled = false;
        _applyingAccountNote = true;
        try
        {
            var text = _contents.GetValueOrDefault(doc.Path, doc.Content);
            var move = notes.PrepareMove(doc.Path, to, text, doc.Id, now);
            // On a lost filesystem reply, a failed read is not proof that the note disappeared.
            async Task<bool> Verified()
            {
                if (move == null) return await happened();
                if (!Current(session) || _vault == null || !await happened()) return false;
                var paths = await _vault.ListFilePathsAsync();
                return Current(session) && !paths.Contains(doc.Path, StringComparer.Ordinal) &&
                    (to != null || await OnDiskAsync(LegacyTrash.Path) == _trash.ExportWith(doc, now));
            }
            bool saved = await WriteOrAskAsync(failure, write, Verified);
            if (!Current(session)) return false;
            if (move != null)
            {
                try
                {
                    notes.CompleteMove(move, saved ? text : null);
                    if (saved && notes.HasPending) RequestAccountResume?.Invoke();
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    ShowLifeNotice("A fila não foi confirmada. Reabra o cofre para conferir a mudança local.", ToastKind.Warning);
                }
            }
            return saved;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            ShowLifeNotice("Não foi possível confirmar a revisão da nota. A mudança foi suspensa.", ToastKind.Warning);
            return false;
        }
        finally
        {
            _applyingAccountNote = false;
            if (lockEditor) Editor.IsEnabled = true;
        }
    }

    // A crash can occur after the filesystem mutation but before its operation commits.
    // Disappearance alone never authorizes deleting anything on another device.
    private void RecoverNoteMove(TypedSyncAccountSession session)
    {
        if (!Current(session) || session.Notes is not { PreparedMove: { } move } notes) return;
        try
        {
            string? text = null;
            if (!_contents.ContainsKey(move.From))
            {
                if (move.To is { } path) text = _contents.GetValueOrDefault(path);
                else if (!_trashReadOnly)
                    text = (string?)_trash.Items.FirstOrDefault(item =>
                        (string?)item["originalPath"] == move.From && (string?)item["document"]?["id"] == move.DocumentId &&
                        (long?)item["deletedAt"] == move.DeletedAt)?["document"]?["content"];
                if (text == null) throw new InvalidDataException("Mudança de nota não confirmada.");
            }
            notes.CompleteMove(move, text);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException)
        {
            ShowLifeNotice("Mudança local não confirmada. A sincronização dessa nota está suspensa.", ToastKind.Warning);
        }
    }

    // The private host supplies the workspace check. No account can be inferred from a folder.
    internal async Task<bool> ApplyAccountNoteDeltaAsync(SyncDelta delta, NoteSyncState? known, bool conflict,
        CancellationToken ct, Func<bool> sameWorkspace, Action received)
    {
        if (_accountTables is not { Notes: not null } session || _vault is not IAccountFileStorage storage ||
            _library is not { } library || _store is not { } store || _applyingAccountNote) return false;
        bool Active() => !ct.IsCancellationRequested && Current(session) && sameWorkspace() &&
            _vault == storage && _library == library && !_refreshingFromDisk && _batch == 0;
        if (!Active()) return false;
        if (delta.Deleted && conflict)
        {
            ShowLifeNotice("Exclusão remota em conflito. A cópia local foi mantida.", ToastKind.Warning);
            return true;
        }
        var path = conflict ? AccountNoteJournal.ConflictPath(delta.Revision) : delta.Path;
        if (path.Split('/').Any(p => p.StartsWith('.')) || Path.IsPathRooted(path)) return false;
        var moving = !conflict && known != null && (delta.Deleted || known.Path != path);
        var source = moving ? known!.Path : path;
        bool Editing() => Editor.IsVisible && Editor.Current?.Path == source;
        var editing = Editing();
        if (NoteWritesInProgress || (editing && (Editor.SaveState != "saved" || Editor.HasChanges ||
            Editor.Surface.IsEditing || Editor.GetVisualDescendants().OfType<IAtlasMapPendingEdits>().Any()))) return false;
        // Never disable the editor while awaiting the server.
        var wasEnabled = Editor.IsEnabled;
        if (editing) Editor.IsEnabled = false;
        _applyingAccountNote = true;
        try
        {
            if (moving)
            {
                if (!_contents.TryGetValue(source, out var before))
                {
                    // Replayed after applying locally but before acknowledging the cursor.
                    return delta.Deleted
                        ? _trash.Items.Any(item => (string?)item["originalPath"] == source &&
                            (string?)item["document"]?["content"] is { } removed && SyncRevision.Of(source, removed) == known!.Revision)
                        : _contents.TryGetValue(path, out var moved) && moved == delta.Content && await OnDiskAsync(path) == moved && Active();
                }
                if (SyncRevision.Of(source, before) != known!.Revision || store.Get(source) is not { } doc ||
                    doc.Content != before || (delta.Deleted ? _trashReadOnly || path != source :
                        delta.Content != before || _contents.ContainsKey(path))) return false;

                var now = Now;
                if (delta.Deleted)
                {
                    await storage.TrashTextFileAsync(source, _trash.ExportWith(doc, now), ct);
                    if (!Active()) return false;
                    _trash.Trash(store, doc.Id, now, "sync.delete");
                    _contents.Remove(source);
                    if (Editing()) Editor.IsVisible = false;
                    await CaptureRemovedAsync(doc);
                    if (!Active()) return false;
                }
                else
                {
                    await storage.MoveTextFileAsync(source, path, ct);
                    if (!Active()) return false;
                    _contents.Remove(source);
                    _contents[path] = before;
                    NoteLibrary.MoveDocument(store, doc, path);
                    library.Edited(path, before, now);
                    if (Editing()) Editor.Renamed(path);
                }
                NotesChanged();
                RefreshNotes();
                received();
                return true;
            }
            if (delta.Content is not { } text) return false;
            var present = _contents.TryGetValue(path, out var previous);
            if (present && previous != text && (conflict || known == null ||
                known.Revision != SyncRevision.Of(path, previous!))) return false;
            if (!present && !conflict && known != null) return false;
            if (present && previous != text)
                await storage.SaveExistingTextFileIfUnchangedAsync(path, text,
                    SHA256.HashData(Encoding.UTF8.GetBytes(previous!)), ct);
            else if (!present) await storage.CreateTextFileAsync(path, text, ct);
            if (!Active() || await OnDiskAsync(path) != text || !Active()) return false;
            if (present && previous == text) return true;
            if (_contents.GetValueOrDefault(path) != previous || (Editing() && Editor.HasChanges)) return false;
            received();
            _contents[path] = text;
            if (present) RecordSaved(path, text);
            else { library.AddNote(path, text, Now, "sync.receive"); NotesChanged(); }
            RefreshNotes();
            if (Editing()) Editor.Open(new CityNote(path, text));
            if (conflict)
                ShowLifeNotice("Versão remota preservada em Conflitos. " + ConflictAuthor(delta.Author), ToastKind.Warning);
            return true;
        }
        finally
        {
            _applyingAccountNote = false;
            if (editing) Editor.IsEnabled = wasEnabled;
        }
    }

    private static string ConflictAuthor(string? author) => string.IsNullOrWhiteSpace(author)
        ? "Autoria desconhecida." : "Autoria na origem: " + author;
}
