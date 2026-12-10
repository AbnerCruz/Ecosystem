using Urbe.Core;
using Urbe.Core.Sync;

namespace Urbe.Client;

/// <summary>
/// The folders and attachments of a real folder vault as the asset sync engine sees them (<see cref="IAssetVault"/>), on what the app already
/// has: every write goes through the storage's verified paths (create folder, create file, move, delete, remove an empty folder) and keeps
/// their guard against changes made outside the app; the folders the Explorer shows live in <see cref="NoteLibrary"/> and follow. Never
/// writes <c>.urbe/mapa.json</c> or <c>.urbe/mundo.json</c>. Synchronous (call it off the UI thread, through <see cref="UiThreadAssetVault"/>).
/// </summary>
public sealed class FolderAssetVault : IAssetVault
{
    private readonly IUrbeVaultStorage _storage;
    private readonly NoteLibrary _library;

    public FolderAssetVault(IUrbeVaultStorage storage, NoteLibrary library)
    {
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _library = library ?? throw new ArgumentNullException(nameof(library));
    }

    public IReadOnlyList<string> Folders() =>
        (Run(() => _storage.ListFolderPathsAsync()) ?? _library.Folders.ToList()).Where(f => !Hidden(f)).ToList();

    public IReadOnlyList<AssetFileInfo> Files()
    {
        var files = new List<AssetFileInfo>();
        foreach (var path in Run(() => _storage.ListFilePathsAsync()))
        {
            if (!IsAttachment(path)) continue;
            var stamp = Run(() => _storage.FileStampAsync(path));
            var size = stamp is not null && long.TryParse(stamp.Split(':')[0], out var s) ? s : Run(() => _storage.ReadFileAsync(path, 0))?.Size ?? -1;
            if (size >= 0) files.Add(new AssetFileInfo(path, size, stamp));
        }
        return files;
    }

    /// <summary>A file sync carries as an attachment: not a note or a text document, not hidden, and of a type the app can write on the other side.</summary>
    public static bool IsAttachment(string path)
    {
        if (Hidden(path) || VaultTextFiles.IsText(path)) return false;
        try { IUrbeVaultStorage.EnsureWritableBinaryPath(path); return true; }
        catch (Exception e) when (e is InvalidDataException or InvalidOperationException or NotSupportedException) { return false; }
    }

    private static bool Hidden(string path) => path.Split('/').Any(p => p.StartsWith('.'));

    public byte[]? Read(string path) => Run(() => _storage.ReadFileAsync(path, long.MaxValue))?.Bytes;

    public bool HasFolder(string path) => (Run(() => _storage.ListFolderPathsAsync()) ?? _library.Folders.ToList()).Contains(path, StringComparer.Ordinal);

    public void CreateFolder(string path)
    {
        Guarded(() => _storage.CreateDirectoryAsync(path));
        _library.AddFolder(path);
        Persist();
    }

    public void RenameFolder(string from, string to)
    {
        Guarded(() => _storage.RenameFolderAsync(from, to));
        _library.MoveFolder(from, to);
        Persist();
    }

    public bool RemoveFolderIfEmpty(string path)
    {
        // a note of the library under it (not yet on disk, or open) also keeps it
        if (_library.Store.List().Any(d => d.Path.StartsWith(path + "/", StringComparison.Ordinal))) return false;
        if (!Run(() => _storage.RemoveEmptyDirectoryAsync(path))) return false;
        _library.RemoveFolder(path);
        Persist();
        return true;
    }

    public void CreateFile(string path, byte[] bytes)
    {
        Guarded(() => _storage.CreateBinaryFileAsync(path, bytes));
        if (Run(() => _storage.ReadFileAsync(path, long.MaxValue))?.Bytes is not { } back || !back.AsSpan().SequenceEqual(bytes))
            throw new IOException("O anexo gravado não confere com o original: " + path);
        _library.AddFolderOf(path);
        Persist();
    }

    public void DeleteFile(string path) => Guarded(() => _storage.DeleteFileAsync(path));

    public void MoveFile(string from, string to)
    {
        var parent = NoteLibrary.FolderOf(to);
        if (parent.Length > 0 && !HasFolder(parent)) CreateFolder(parent);
        Guarded(() => _storage.MoveFileAsync(from, to));
        _library.AddFolderOf(to);
        Persist();
    }

    /// <summary>One write through the storage; when the folder changed outside the app the storage refuses, the folder is read again and the write tried once more.</summary>
    private void Guarded(Func<Task> write)
    {
        try { Run(write); }
        catch (VaultChangedOutsideException)
        {
            Run(() => _storage.ReloadAsync());
            Run(write);
        }
    }

    private void Persist() => Run(() => _storage.SaveNotesRecordAsync(_library.Serialize()));

    private static void Run(Func<Task> work) => Task.Run(work).GetAwaiter().GetResult();
    private static T Run<T>(Func<Task<T>> work) => Task.Run(work).GetAwaiter().GetResult();
}

/// <summary>The asset vault when the engine runs off the UI thread: every call is done on the UI thread, one at a time, so the library keeps its single owner.</summary>
public sealed class UiThreadAssetVault(IAssetVault inner, ISyncUiThread ui, Action? changed = null) : IAssetVault
{
    public IReadOnlyList<string> Folders() => ui.Invoke(inner.Folders);
    public IReadOnlyList<AssetFileInfo> Files() => ui.Invoke(inner.Files);
    public byte[]? Read(string path) => ui.Invoke(() => inner.Read(path));
    public bool HasFolder(string path) => ui.Invoke(() => inner.HasFolder(path));
    public void CreateFolder(string path) => ui.Invoke(() => { inner.CreateFolder(path); changed?.Invoke(); return 0; });
    public void RenameFolder(string from, string to) => ui.Invoke(() => { inner.RenameFolder(from, to); changed?.Invoke(); return 0; });
    public bool RemoveFolderIfEmpty(string path) => ui.Invoke(() => { var r = inner.RemoveFolderIfEmpty(path); if (r) changed?.Invoke(); return r; });
    public void CreateFile(string path, byte[] bytes) => ui.Invoke(() => { inner.CreateFile(path, bytes); changed?.Invoke(); return 0; });
    public void DeleteFile(string path) => ui.Invoke(() => { inner.DeleteFile(path); changed?.Invoke(); return 0; });
    public void MoveFile(string from, string to) => ui.Invoke(() => { inner.MoveFile(from, to); changed?.Invoke(); return 0; });
}
