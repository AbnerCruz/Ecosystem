using System.Text;
using Urbe.Core;
using Urbe.Core.Sync;

namespace Urbe.Client;

/// <summary>
/// The notes of a real folder vault as the sync engine sees them (<see cref="ISyncVault"/>), built on what the app
/// already has and nothing new:
/// <list type="bullet">
/// <item>ids come from <see cref="NoteLibrary"/> (.urbe/notas.json) only: a note the engine adds takes the id the authority
/// gave it and is registered there, so the same note has the same id in every vault;</item>
/// <item>every write goes through the storage's verified paths (create, save, move) and so keeps their
/// <see cref="VaultChangedOutsideException"/> guard: when the folder changed outside the app the folder is read again and the
/// write is tried once more only if the file it touches is still exactly as it was when the engine looked; otherwise the
/// exception goes to the engine, which keeps the old cursor and applies the page again later;</item>
/// <item>a delete is never a hard delete: the note goes to the trash (.urbe/trash.v2.json, text first, then the file);</item>
/// <item>nothing here writes .urbe/mapa.json or .urbe/mundo.json (ADD-0028).</item>
/// </list>
/// <see cref="ISyncVault"/> is synchronous: call the engine off the UI thread. The library and trash are the host's own
/// objects (one authority each); they are not thread safe, so the host must not use them while the engine applies a pull.
/// </summary>
public sealed class FolderSyncVault : ISyncVault
{
    private readonly IUrbeVaultStorage _storage;
    private readonly NoteLibrary _library;
    private readonly Func<LegacyTrash> _trash;
    private readonly Func<long> _now;

    public FolderSyncVault(IUrbeVaultStorage storage, NoteLibrary library, Func<LegacyTrash> trash, Func<long>? now = null)
    {
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _library = library ?? throw new ArgumentNullException(nameof(library));
        _trash = trash ?? throw new ArgumentNullException(nameof(trash));
        _now = now ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    /// <summary>The note as it is on the disk now (not as the library last saw it), or null when it is not there.</summary>
    public SyncLocalNote? Find(string noteId)
    {
        if (Doc(noteId) is not { } doc) return null;
        return DiskText(doc.Path) is { } text ? new SyncLocalNote(doc.Id, doc.Path, text) : null;
    }

    public void Put(SyncLocalNote note)
    {
        ArgumentNullException.ThrowIfNull(note);
        var doc = Doc(note.NoteId);
        if (doc is null)
        {
            Create(note);
            return;
        }
        var target = note.Path;
        if (!string.Equals(doc.Path, target, StringComparison.Ordinal))
        {
            if (DiskText(doc.Path) is null && DiskText(target) is not null)
            {
                // a move finished on disk but not in the record (a crash): adopt it
                doc = NoteLibrary.MoveDocument(_library.Store, doc, target);
                _library.AddFolderOf(target);
            }
            else
            {
                var caseOnly = string.Equals(doc.Path, target, StringComparison.OrdinalIgnoreCase);
                if (!caseOnly) target = FreePath(target, doc.Id);
                var from = doc.Path;
                Guarded(() => _storage.MoveTextFileAsync(from, target), from);
                doc = NoteLibrary.MoveDocument(_library.Store, doc, target);
                _library.AddFolderOf(target);
            }
        }
        if (DiskText(doc.Path) != note.Content)
        {
            var path = doc.Path;
            Guarded(() => _storage.SaveExistingTextFileAsync(path, note.Content), path);
        }
        if (doc.Content != note.Content) _library.Edited(doc.Path, note.Content, _now());
        Persist();
    }

    public void Remove(string noteId)
    {
        if (Doc(noteId) is not { } doc) return; // already gone: idempotent
        var path = doc.Path;
        var onDisk = DiskText(path);
        if (onDisk is null)
        {
            // the file is already gone: only the record forgets it
            _library.Store.Remove(doc.Id, "sync.remove");
            Persist();
            return;
        }
        if (doc.Content != onDisk)
            doc = _library.Store.Upsert(new DocumentInput { Id = doc.Id, Path = doc.Path, Title = doc.Title, Content = onDisk, Created = doc.Created, Modified = doc.Modified }, "sync.remove");
        var trash = _trash();
        var now = _now();
        var json = trash.ExportWith(doc, now);
        Guarded(() => _storage.TrashTextFileAsync(path, json), path);
        trash.Trash(_library.Store, doc.Id, now, "sync.remove");
        Persist();
    }

    // ---- creating

    private void Create(SyncLocalNote note)
    {
        var path = note.Path;
        var onDisk = DiskText(path);
        var taken = _library.Store.Get(path) is { } other && other.Id != note.NoteId;
        if (onDisk is not null && !taken && onDisk == note.Content)
        {
            // the file is already there with this text and no note owns it (a crash between the write and the record): adopt it
        }
        else
        {
            if (onDisk is not null || taken) path = FreePath(path, note.NoteId);
            Guarded(() => _storage.CreateTextFileAsync(path, note.Content), path, mustNotExist: true);
        }
        var today = NoteLibrary.NowDate(_now());
        _library.Store.Upsert(new DocumentInput { Id = note.NoteId, Path = path, Content = note.Content, Created = today, Modified = today }, "sync.create");
        _library.AddFolderOf(path);
        Persist();
    }

    /// <summary>The path itself when nothing is there, else "name (2).ext", "name (3).ext"... (nothing existing is touched).</summary>
    private string FreePath(string path, string forId)
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in _library.Store.List()) if (d.Id != forId) taken.Add(d.Path);
        foreach (var f in Run(() => _storage.ListFilePathsAsync())) taken.Add(f);
        if (!taken.Contains(path) && DiskText(path) is null) return path;
        int slash = path.LastIndexOf('/'), dot = path.LastIndexOf('.');
        string stem = dot > slash ? path[..dot] : path, ext = dot > slash ? path[dot..] : "";
        for (int n = 2; ; n++)
        {
            var candidate = stem + " (" + n + ")" + ext;
            if (!taken.Contains(candidate) && DiskText(candidate) is null) return candidate;
        }
    }

    // ---- helpers

    private UrbeDocument? Doc(string noteId) => _library.Store.Get(noteId) is { } d && d.Id == noteId ? d : null;

    /// <summary>The text of the file on disk now (UTF-8 or a BOM, like the vault reader), null when it is not there; a file that is not text is an error, not an overwrite.</summary>
    private string? DiskText(string path)
    {
        var read = Run(() => _storage.ReadFileAsync(path, long.MaxValue));
        if (read?.Bytes is not { } bytes) return null;
        try { return Decode(bytes); }
        catch (DecoderFallbackException) { throw new InvalidDataException("O arquivo não é texto UTF-8 e não é sincronizado: " + path); }
    }

    internal static string Decode(byte[] bytes)
    {
        if (bytes.AsSpan().StartsWith(new byte[] { 0xff, 0xfe })) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.AsSpan().StartsWith(new byte[] { 0xfe, 0xff })) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        var strict = new UTF8Encoding(false, true);
        return bytes.AsSpan().StartsWith(new byte[] { 0xef, 0xbb, 0xbf }) ? strict.GetString(bytes, 3, bytes.Length - 3) : strict.GetString(bytes);
    }

    /// <summary>
    /// One write through the storage. When the folder changed outside the app the storage refuses; the folder is then
    /// read again and the write retried once, but only if <paramref name="path"/> is still exactly as it was before
    /// (or still absent, for a creation). Anything else is the person's or another app's change: the exception goes up.
    /// </summary>
    private void Guarded(Func<Task> write, string path, bool mustNotExist = false)
    {
        var before = mustNotExist ? null : DiskText(path);
        try { Run(write); }
        catch (VaultChangedOutsideException)
        {
            Run(() => _storage.ReloadAsync());
            if (DiskText(path) != before) throw;
            Run(write);
        }
    }

    private void Persist() => Run(() => _storage.SaveNotesRecordAsync(_library.Serialize()));

    private static void Run(Func<Task> work) => Task.Run(work).GetAwaiter().GetResult();
    private static T Run<T>(Func<Task<T>> work) => Task.Run(work).GetAwaiter().GetResult();
}
