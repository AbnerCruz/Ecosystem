using System.Collections.ObjectModel;
using System.Text;
using System.Text.Json;
using Urbe.Core;

namespace Urbe.Client;

/// <summary>
/// A vault in a local folder of the computer (Windows/desktop head). The same rules as the
/// Android SAF host: the user's folder is the authority (no hidden copy of notes), the
/// selection is remembered, reads are bounded, and a save only rewrites ONE existing Markdown
/// note after checking that nothing changed outside Urbe, that the canonical writer agrees,
/// with a recovery copy beside it, and verifying every file of the vault afterwards.
/// </summary>
public sealed class FolderVaultStorage : IUrbeVaultStorage
{
    /// <summary>
    /// DEC-0059: the vault has no limit of items, size or depth. Only a data file this large that is not a note nor of
    /// .urbe/ (a CSV, a JSON export) is not kept in memory to check the vault: it is listed and opened like any other file.
    /// </summary>
    private const long InMemoryTextBytes = 32L * 1024 * 1024;

    private readonly Func<CancellationToken, Task<string?>> _pickFolder;
    private readonly string _selectionFile;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _root;
    private IReadOnlyDictionary<string, VaultFile>? _known;
    /// <summary>Incremented whenever the known files change (a write, an opening): a reading made without the lock is
    /// applied only when nothing was written meanwhile.</summary>
    private long _generation;
    private IReadOnlyDictionary<string, VaultFile>? _baseline
    {
        get => _known;
        set { _known = value; Interlocked.Increment(ref _generation); }
    }

    /// <param name="pickFolder">Asks the person for a folder (native picker); null when cancelled.</param>
    /// <param name="selectionFile">Where the chosen folder is remembered (app data, not the vault).</param>
    public FolderVaultStorage(Func<CancellationToken, Task<string?>> pickFolder, string selectionFile)
    {
        _pickFolder = pickFolder ?? throw new ArgumentNullException(nameof(pickFolder));
        _selectionFile = selectionFile ?? throw new ArgumentNullException(nameof(selectionFile));
    }

    public bool IsConnected => _root is not null && _baseline is not null;
    public string? AtlasVaultSessionKey => _root is null ? null : Path.GetFullPath(_root);

    /// <summary>The connected folder, if any.</summary>
    public string? Folder => _root;

    public async Task<VaultSnapshot?> PickAsync(CancellationToken cancellationToken = default)
    {
        var selected = await _pickFolder(cancellationToken);
        if (string.IsNullOrWhiteSpace(selected)) return null;
        var snapshot = await OpenAsync(Path.GetFullPath(selected), cancellationToken);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_selectionFile))!);
        await File.WriteAllTextAsync(_selectionFile, JsonSerializer.Serialize(new Selection(_root!)), cancellationToken);
        return snapshot;
    }

    public async Task<VaultSnapshot?> RestoreAsync(CancellationToken cancellationToken = default)
    {
        if (IsConnected || !File.Exists(_selectionFile)) return null;
        Selection? stored;
        try { stored = JsonSerializer.Deserialize<Selection>(await File.ReadAllTextAsync(_selectionFile, cancellationToken)); }
        catch (JsonException) { return null; }
        if (stored is null || string.IsNullOrWhiteSpace(stored.Folder)) return null;
        if (!Directory.Exists(stored.Folder))
            throw new DirectoryNotFoundException("A pasta do vault não existe mais: " + stored.Folder);
        return await OpenAsync(stored.Folder, cancellationToken);
    }

    public async Task<string?> PeekTextAsync(string path, CancellationToken cancellationToken = default)
    {
        try
        {
            var root = _root;
            if (root is null)
            {
                if (!File.Exists(_selectionFile)) return null;
                root = JsonSerializer.Deserialize<Selection>(await File.ReadAllTextAsync(_selectionFile, cancellationToken).ConfigureAwait(false))?.Folder;
            }
            if (string.IsNullOrWhiteSpace(root) || ExistingFile(root, path) is not { } full) return null;
            var bytes = await File.ReadAllBytesAsync(full, cancellationToken).ConfigureAwait(false);
            return new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF');
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or DecoderFallbackException or ArgumentException) { return null; }
    }

    public async Task<VaultSnapshot?> ReloadAsync(CancellationToken cancellationToken = default) =>
        _root is { } root ? await OpenAsync(root, cancellationToken) : null;

    /// <summary>The vault read again without holding the lock (the window activated); applied only when nothing was
    /// written meanwhile, else null.</summary>
    public async Task<VaultSnapshot?> ReloadQuietlyAsync(CancellationToken cancellationToken = default)
    {
        if (_root is not { } root) return null;
        long generation = Interlocked.Read(ref _generation);
        var files = await Task.Run(() => ReadFiles(root, cancellationToken), cancellationToken).ConfigureAwait(false);
        var snapshot = VaultReader.Read(files, UrbeApp.InstalledVersion);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!string.Equals(root, _root, StringComparison.Ordinal) || Interlocked.Read(ref _generation) != generation) return null;
            _baseline = Snapshot(files);
            return snapshot;
        }
        finally { _gate.Release(); }
    }

    private async Task<VaultSnapshot> OpenAsync(string root, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var files = await Task.Run(() => ReadFiles(root, cancellationToken), cancellationToken).ConfigureAwait(false);
            var snapshot = VaultReader.Read(files, UrbeApp.InstalledVersion);
            _root = root;
            _baseline = Snapshot(files);
            return snapshot;
        }
        finally { _gate.Release(); }
    }

    public Task SaveExistingNoteAsync(string path, string content, CancellationToken cancellationToken = default)
    {
        if (!IsSupportedNote(path)) throw new NotSupportedException("Esta etapa grava somente notas Markdown existentes.");
        return WriteTextFileAsync(path, content, create: false, cancellationToken);
    }

    public Task CreateTextFileAsync(string path, string content, CancellationToken cancellationToken = default) =>
        WriteTextFileAsync(path, content, create: true, cancellationToken);

    public Task SaveExistingTextFileIfUnchangedAsync(string path, string content, byte[] expectedSha256, CancellationToken cancellationToken = default) =>
        WriteTextFileAsync(path, content, create: false, cancellationToken, expectedSha256);

    public Task SaveExistingTextFileAsync(string path, string content, CancellationToken cancellationToken = default) =>
        WriteTextFileAsync(path, content, create: false, cancellationToken);

    public Task CreateBinaryFileAsync(string path, byte[] bytes, CancellationToken cancellationToken = default) =>
        CreateRawFileAsync(path, bytes, imported: false, cancellationToken);

    public Task CreateImportedFileAsync(string path, byte[] bytes, CancellationToken cancellationToken = default) =>
        CreateRawFileAsync(path, bytes, imported: true, cancellationToken);

    private async Task CreateRawFileAsync(string path, byte[] bytes, bool imported, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (imported) IUrbeVaultStorage.EnsureWritableImportedPath(path);
        else IUrbeVaultStorage.EnsureWritableBinaryPath(path);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var root = _root ?? throw new InvalidOperationException("Selecione a pasta do vault.");
            if (_baseline is null) throw new InvalidOperationException("Reabra a pasta do vault.");
            await Task.Run(() =>
            {
                var full = Inside(root, path);
                // every folder on the way must be a real folder: never a file, never a link out of the vault
                var current = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
                foreach (var segment in Segments(path)[..^1])
                {
                    current = Path.Combine(current, segment);
                    if (File.Exists(current)) throw new IOException("Já existe um arquivo com esse nome: " + path);
                    if (Directory.Exists(current) && new DirectoryInfo(current).LinkTarget is not null)
                        throw new IOException("A pasta é um atalho e não pode ser usada: " + path);
                }
                if (File.Exists(full) || Directory.Exists(full)) throw new IOException("Já existe um arquivo com esse nome: " + path);
                cancellationToken.ThrowIfCancellationRequested();
                // The baseline covers editable text only; binary files are verified directly by CreateVerified.
                // Validate pre-existing tracked files before and after the new write.
                EnsureUnchanged(_baseline!, ReadFiles(root, cancellationToken));
                CreateVerified(full, bytes, path);
                var observed = Snapshot(ReadFiles(root, cancellationToken));
                if (observed.Any(pair => !_baseline!.TryGetValue(pair.Key, out var previous) &&
                    !string.Equals(pair.Key, path, StringComparison.OrdinalIgnoreCase)) ||
                    _baseline!.Any(pair => !observed.TryGetValue(pair.Key, out var current) ||
                        !current.Bytes.Span.SequenceEqual(pair.Value.Bytes.Span)))
                    throw new IOException("O vault mudou durante a importação: " + path);
                if (IsIncluded(path) &&
                    (!observed.TryGetValue(path, out var saved) || !saved.Bytes.Span.SequenceEqual(bytes)))
                    throw new IOException("O arquivo extraído não corresponde ao original: " + path);
                _baseline = observed;
            }, cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    public async Task CreateDirectoryAsync(string path, CancellationToken cancellationToken = default)
    {
        IUrbeVaultStorage.EnsureWritableFolderPath(path);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var root = _root ?? throw new InvalidOperationException("Selecione a pasta do vault.");
            if (_baseline is null) throw new InvalidOperationException("Reabra a pasta do vault.");
            await Task.Run(() =>
            {
                var rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
                var full = Path.GetFullPath(Path.Combine([root, .. Segments(path)]));
                if (!full.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                    throw new InvalidDataException("Caminho fora do vault: " + path);
                // every step must be a real folder: never a file, never a link out of the vault
                var current = rootFull;
                foreach (var segment in Segments(path))
                {
                    current = Path.Combine(current, segment);
                    if (File.Exists(current)) throw new IOException("Já existe um arquivo com esse nome: " + path);
                    if (Directory.Exists(current) && new DirectoryInfo(current).LinkTarget is not null)
                        throw new IOException("A pasta é um atalho e não pode ser usada: " + path);
                }
                Directory.CreateDirectory(full);
                if (!Directory.Exists(full)) throw new IOException("A pasta criada não passou na verificação: " + path);
            }, cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    public IImportStorage? ImportStorage => _root is null ? null : new Importer(this);

    /// <summary>The folder for ImportTransaction: every file (attachments and .urbe too), under the host's lock.</summary>
    private sealed class Importer(FolderVaultStorage host) : IImportStorage
    {
        private string Root => host._root ?? throw new InvalidOperationException("Selecione a pasta do vault.");

        public async ValueTask<IAsyncDisposable> AcquireExclusiveAsync(CancellationToken cancellationToken)
        {
            await host._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            return new Release(host);
        }

        private sealed class Release(FolderVaultStorage host) : IAsyncDisposable
        {
            public ValueTask DisposeAsync()
            {
                try { if (host._root is { } root) host._baseline = Snapshot(ReadFiles(root, CancellationToken.None)); }
                finally { host._gate.Release(); }
                return ValueTask.CompletedTask;
            }
        }

        public ValueTask<IReadOnlyList<string>> ListAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<string>>(ReadFiles(Root, cancellationToken, includeAll: true).Select(f => f.Path).ToList());

        public ValueTask<ReadOnlyMemory<byte>?> ReadAsync(string path, CancellationToken cancellationToken)
        {
            var full = Inside(Root, path);
            return ValueTask.FromResult<ReadOnlyMemory<byte>?>(File.Exists(full) ? new ReadOnlyMemory<byte>(File.ReadAllBytes(full)) : (ReadOnlyMemory<byte>?)null);
        }

        public ValueTask WriteAsync(string path, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
        {
            var full = Inside(Root, path);
            WriteVerified(Root, path, bytes.ToArray(), create: !File.Exists(full));
            return ValueTask.CompletedTask;
        }

        public ValueTask RemoveAsync(string path, CancellationToken cancellationToken)
        {
            var full = Inside(Root, path);
            if (File.Exists(full)) File.Delete(full);
            return ValueTask.CompletedTask;
        }

        public ValueTask EnsureFolderAsync(string path, CancellationToken cancellationToken)
        {
            var full = Inside(Root, path);
            // every step must be a real folder: never a file, never a link out of the vault (as CreateDirectoryAsync)
            var current = Path.GetFullPath(Root).TrimEnd(Path.DirectorySeparatorChar);
            foreach (var segment in Segments(path))
            {
                current = Path.Combine(current, segment);
                if (File.Exists(current)) throw new IOException("Já existe um arquivo com esse nome: " + path);
                if (Directory.Exists(current) && new DirectoryInfo(current).LinkTarget is not null)
                    throw new IOException("A pasta é um atalho e não pode ser usada: " + path);
            }
            Directory.CreateDirectory(full);
            if (!Directory.Exists(full)) throw new IOException("A pasta criada não passou na verificação: " + path);
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>The sync state of this replica, in <c>.urbe/sync</c> of the folder; created only when written to.</summary>
    public Urbe.Core.Assistant.IAssistantStorage? OpenSyncStorage() =>
        _root is null ? null : new Urbe.Core.Assistant.FolderAssistantStorage(Path.Combine(_root, ".urbe", "sync"));

    public string? VaultName => _root is null ? null : Path.GetFileName(Path.GetFullPath(_root).TrimEnd(Path.DirectorySeparatorChar));

    public async Task<IReadOnlyList<VaultFile>> ReadAllFilesAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var root = _root ?? throw new InvalidOperationException("Selecione a pasta do vault.");
            return await Task.Run(() => ReadFiles(root, cancellationToken, includeAll: true), cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    public async Task<IReadOnlyList<string>> ListFilePathsAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var root = _root ?? throw new InvalidOperationException("Selecione a pasta do vault.");
            return await Task.Run(() =>
            {
                var paths = new List<string>();
                foreach (var (entry, path) in Entries(root, cancellationToken))
                    if (entry is FileInfo && !path.Split('/').Any(part => part.StartsWith('.'))) paths.Add(path);
                return (IReadOnlyList<string>)paths;
            }, cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    public async Task<IReadOnlyList<string>?> ListFolderPathsAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var root = _root ?? throw new InvalidOperationException("Selecione a pasta do vault.");
            return await Task.Run(() =>
            {
                var folders = new List<string>();
                foreach (var (entry, path) in Entries(root, cancellationToken))
                    if (entry is DirectoryInfo && !path.Split('/').Any(part => part.StartsWith('.'))) folders.Add(path);
                return (IReadOnlyList<string>?)folders;
            }, cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    public async Task MoveFileAsync(string from, string to, CancellationToken cancellationToken = default)
    {
        IUrbeVaultStorage.EnsureAttachmentPath(from);
        IUrbeVaultStorage.EnsureAttachmentPath(to);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var root = _root ?? throw new InvalidOperationException("Selecione a pasta do vault.");
            var baseline = _baseline ?? throw new InvalidOperationException("Reabra a pasta do vault.");
            var files = await Task.Run(() => ReadFiles(root, cancellationToken), cancellationToken).ConfigureAwait(false);
            EnsureUnchanged(baseline, files);
            await Task.Run(() =>
            {
                var source = ExistingFile(root, from) ?? throw new FileNotFoundException("O arquivo não existe na pasta.", from);
                var targetDir = to.Contains('/') ? ExistingDirectory(root, to[..to.LastIndexOf('/')]) : Path.GetFullPath(root);
                if (targetDir is null) throw new DirectoryNotFoundException("A pasta de destino não existe no vault: " + to);
                var target = Path.Combine(targetDir, to[(to.LastIndexOf('/') + 1)..]);
                bool caseOnly = string.Equals(from, to, StringComparison.OrdinalIgnoreCase);
                if (!caseOnly && (File.Exists(target) || Directory.Exists(target))) throw new IOException("Já existe um arquivo com esse nome: " + to);
                long size = new FileInfo(source).Length;
                if (caseOnly)
                {
                    var temp = source + ".urbe-move-" + Guid.NewGuid().ToString("N");
                    File.Move(source, temp);
                    File.Move(temp, target);
                }
                else File.Move(source, target);
                if (!File.Exists(target) || new FileInfo(target).Length != size || (!caseOnly && File.Exists(source)))
                    throw new IOException("O arquivo movido não passou na verificação: " + to);
                EnsureUnchanged(baseline, ReadFiles(root, cancellationToken));
            }, cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    public async Task DeleteFileAsync(string path, CancellationToken cancellationToken = default)
    {
        IUrbeVaultStorage.EnsureAttachmentPath(path);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var root = _root ?? throw new InvalidOperationException("Selecione a pasta do vault.");
            var baseline = _baseline ?? throw new InvalidOperationException("Reabra a pasta do vault.");
            var files = await Task.Run(() => ReadFiles(root, cancellationToken), cancellationToken).ConfigureAwait(false);
            EnsureUnchanged(baseline, files);
            await Task.Run(() =>
            {
                var full = ExistingFile(root, path) ?? throw new FileNotFoundException("O arquivo não existe na pasta.", path);
                File.Delete(full);
                if (File.Exists(full)) throw new IOException("O arquivo não foi excluído: " + path);
                EnsureUnchanged(baseline, ReadFiles(root, cancellationToken));
            }, cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    /// <summary>The full path of an existing folder of the vault ("" is the root), through real folders only.</summary>
    private static string? ExistingDirectory(string root, string path)
    {
        var current = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
        if (path.Length == 0) return current;
        string[] segments;
        try { segments = Segments(path); }
        catch (InvalidDataException) { return null; }
        foreach (var segment in segments)
        {
            current = Path.Combine(current, segment);
            var info = new DirectoryInfo(current);
            if (!info.Exists || info.LinkTarget is not null) return null;
        }
        return current;
    }

    public async Task RenameFolderAsync(string from, string to, CancellationToken cancellationToken = default)
    {
        IUrbeVaultStorage.EnsureFolderRename(from, to);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var root = _root ?? throw new InvalidOperationException("Selecione a pasta do vault.");
            var baseline = _baseline ?? throw new InvalidOperationException("Reabra a pasta do vault.");
            var files = await Task.Run(() => ReadFiles(root, cancellationToken), cancellationToken).ConfigureAwait(false);
            EnsureUnchanged(baseline, files);
            await Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
                var source = Path.GetFullPath(Path.Combine([root, .. Segments(from)]));
                var target = Path.GetFullPath(Path.Combine([root, .. Segments(to)]));
                if (!source.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
                    !target.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                    throw new InvalidDataException("Caminho fora do vault: " + to);
                // every step a real folder, never a link out of the vault
                var current = rootFull;
                foreach (var segment in Segments(from))
                {
                    current = Path.Combine(current, segment);
                    var info = new DirectoryInfo(current);
                    if (!info.Exists || info.LinkTarget is not null) throw new DirectoryNotFoundException("A pasta não existe no vault: " + from);
                }
                bool caseOnly = string.Equals(from, to, StringComparison.OrdinalIgnoreCase);
                if (!caseOnly && (Directory.Exists(target) || File.Exists(target))) throw new IOException("Já existe uma pasta ou arquivo com esse nome: " + to);
                if (caseOnly)
                {
                    // a case-insensitive disk: through a temporary name the vault does not list
                    var temp = source + ".urbe-rename-" + Guid.NewGuid().ToString("N");
                    Directory.Move(source, temp);
                    Directory.Move(temp, target);
                }
                else Directory.Move(source, target);
                var observed = Snapshot(ReadFiles(root, cancellationToken));
                IUrbeVaultStorage.EnsureRenamed(baseline, observed, from, to);
                _baseline = observed;
            }, cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    public async Task<string?> FileStampAsync(string path, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_root is not { } root || ExistingFile(root, path) is not { } full) return null;
            var info = new FileInfo(full);
            return info.Length + ":" + info.LastWriteTimeUtc.Ticks;
        }
        finally { _gate.Release(); }
    }

    public async Task<VaultFileRead?> ReadFileAsync(string path, long maxBytes, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_root is not { } root || ExistingFile(root, path) is not { } full) return null;
            return await Task.Run(() =>
            {
                var info = new FileInfo(full);
                return new VaultFileRead(info.Length, info.Length <= maxBytes ? File.ReadAllBytes(full) : null);
            }, cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    /// <summary>One explicitly opened source, resolved through the vault's symlink/traversal checks.</summary>
    public async Task<string?> ReaderRevisionAsync(string path, CancellationToken cancellationToken = default)
    {
        await using var stream=await OpenReaderStreamAsync(path,cancellationToken);
        return stream is null ? null : Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(stream,cancellationToken)).ToLowerInvariant();
    }
    public async Task<Stream?> OpenReaderStreamAsync(string path, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_root is not { } root || ExistingFile(root, path) is not { } full) return null;
            return new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.Asynchronous | FileOptions.RandomAccess);
        }
        finally { _gate.Release(); }
    }

    public async Task<bool> OpenExternallyAsync(string path, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_root is not { } root || ExistingFile(root, path) is not { } full) return false;
            try
            {
                using var _ = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(full) { UseShellExecute = true });
                return true;
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or PlatformNotSupportedException) { return false; }
        }
        finally { _gate.Release(); }
    }

    /// <summary>The full path of an existing file of the vault, reached through real folders only (no link on any step).</summary>
    private static string? ExistingFile(string root, string path)
    {
        string[] segments;
        try { segments = Segments(path).ToArray(); }
        catch (InvalidDataException) { return null; }
        var rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
        var current = rootFull;
        for (int i = 0; i < segments.Length; i++)
        {
            current = Path.Combine(current, segments[i]);
            FileSystemInfo entry = i < segments.Length - 1 ? new DirectoryInfo(current) : new FileInfo(current);
            if (!entry.Exists || entry.LinkTarget is not null) return null;
        }
        return current.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? current : null;
    }

    public async Task<bool> RemoveEmptyDirectoryAsync(string path, CancellationToken cancellationToken = default)
    {
        IUrbeVaultStorage.EnsureWritableFolderPath(path);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var root = _root ?? throw new InvalidOperationException("Selecione a pasta do vault.");
            if (_baseline is null) throw new InvalidOperationException("Reabra a pasta do vault.");
            return await Task.Run(() =>
            {
                var rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
                var full = Path.GetFullPath(Path.Combine([root, .. Segments(path)]));
                if (!full.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.Ordinal)) return false;
                // the exact folder (same case), a real folder on every step, never a link
                var current = rootFull;
                foreach (var segment in Segments(path))
                {
                    var parent = current;
                    current = Path.Combine(current, segment);
                    if (!Directory.Exists(current) || new DirectoryInfo(current).LinkTarget is not null) return false;
                    if (!Directory.EnumerateDirectories(parent).Any(d => Path.GetFileName(d) == segment)) return false;
                }
                if (Directory.EnumerateFileSystemEntries(full).Any()) return false;
                Directory.Delete(full, recursive: false);
                return !Directory.Exists(full);
            }, cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    /// <summary>Writes ONE user text file (a note, or a Personalização JSON): creates it when
    /// <paramref name="create"/> and it does not exist yet, else rewrites the existing one.</summary>
    private async Task WriteTextFileAsync(string path, string content, bool create, CancellationToken cancellationToken, byte[]? expectedSha256 = null)
    {
        ArgumentNullException.ThrowIfNull(content);
        IUrbeVaultStorage.EnsureWritableTextPath(path);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var root = _root ?? throw new InvalidOperationException("Selecione a pasta do vault.");
            var baseline = _baseline ?? throw new InvalidOperationException("Reabra a pasta do vault.");
            if (create && baseline.ContainsKey(path))
                throw new IOException("Já existe um arquivo com esse nome: " + path);
            if (!create && !baseline.ContainsKey(path))
                throw new FileNotFoundException("O arquivo não existe na pasta.", path);
            var files = await Task.Run(() => Known(root, baseline, [path]), cancellationToken).ConfigureAwait(false);
            if (expectedSha256 is not null)
            {
                if (expectedSha256.Length != 32 || files.FirstOrDefault(f => string.Equals(f.Path, path, StringComparison.Ordinal)) is not { } current ||
                    !System.Security.Cryptography.SHA256.HashData(current.Bytes.Span).AsSpan().SequenceEqual(expectedSha256))
                    throw new IOException("Conflito: este mapa foi alterado por outro editor ou não é mais o arquivo aberto.");
            }
            var snapshot = VaultReader.Read(files, UrbeApp.InstalledVersion);
            if (snapshot.IsReadOnly || snapshot.FutureFiles.Contains(path, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException("Formato futuro de vault ou arquivo protegido: escrita recusada.");
            snapshot.EnsureNotCaseCollision(path);
            var existing = snapshot.Documents.SingleOrDefault(d => string.Equals(d.Path, path, StringComparison.OrdinalIgnoreCase));
            if (!create && existing?.Text is null)
                throw new InvalidDataException("O arquivo não pôde ser lido como texto seguro.");
            var target = existing?.Path ?? path;

            // The canonical writer must agree; only this one file is written (UC-60: its plan for this file alone)
            var planned = VaultWriter.PlanOne(files, snapshot, target, content)
                ?? throw new InvalidOperationException("O plano canônico recusou o arquivo.");
            var expected = Encoding.UTF8.GetBytes(content);
            if (!planned.AsSpan().SequenceEqual(expected) &&
                !(planned.Length == expected.Length + 3 && planned[0] == 0xef && planned[1] == 0xbb && planned[2] == 0xbf &&
                  planned.AsSpan(3).SequenceEqual(expected)))
                throw new InvalidDataException("O plano canônico modificaria o conteúdo inesperadamente.");

            await Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                WriteVerified(root, target, planned, create);
                // the file is read back from the disk under the name asked
                if (OnDisk(root, target) is not { } made || !made.AsSpan().SequenceEqual(planned))
                    throw new IOException(create ? "O arquivo criado não passou na verificação: " + target : "Verificação pós-gravação detectou divergência em: " + target);
                _baseline = After(baseline, [], (target, planned));
            }, cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    public async Task MoveTextFileAsync(string from, string to, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var root = _root ?? throw new InvalidOperationException("Selecione a pasta do vault.");
            var baseline = _baseline ?? throw new InvalidOperationException("Reabra a pasta do vault.");
            var files = await Task.Run(() => Known(root, baseline, [from]), cancellationToken).ConfigureAwait(false);
            var (source, bytes, caseOnly) = IUrbeVaultStorage.PlanMove(files, from, to);

            await Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var sourceFull = Inside(root, source);
                if (caseOnly)
                {
                    // the same file on a case-insensitive disk: through a temporary copy the vault does not list
                    var temp = sourceFull + ".urbe-move-" + Guid.NewGuid().ToString("N");
                    CreateVerified(temp, bytes, source);
                    File.Delete(sourceFull);
                    CreateVerified(Inside(root, to), bytes, to);
                    File.Delete(temp);
                }
                else
                {
                    CreateVerified(Inside(root, to), bytes, to);
                    File.Delete(sourceFull);
                }
                // the new name holds the text and the old one is gone (a change of case keeps the one entry)
                if (OnDisk(root, to) is not { } moved || !moved.AsSpan().SequenceEqual(bytes) ||
                    (!caseOnly && File.Exists(Inside(root, source))))
                    throw new IOException("O arquivo movido não passou na verificação: " + to);
                _baseline = After(baseline, [source], (to, bytes));
            }, cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    public async Task TrashTextFileAsync(string path, string trashJson, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var root = _root ?? throw new InvalidOperationException("Selecione a pasta do vault.");
            var baseline = _baseline ?? throw new InvalidOperationException("Reabra a pasta do vault.");
            var files = await Task.Run(() => Known(root, baseline, [path, LegacyTrash.Path]), cancellationToken).ConfigureAwait(false);
            var (source, trashPath, trashBytes) = IUrbeVaultStorage.PlanTrash(files, path, trashJson);
            bool create = !baseline.ContainsKey(trashPath);

            await Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                // the trash holds the text before the file goes
                WriteVerified(root, trashPath, trashBytes, create);
                File.Delete(Inside(root, source));
                if (File.Exists(Inside(root, source)))
                    throw new IOException("Verificação pós-gravação encontrou arquivos inesperados.");
                if (OnDisk(root, trashPath) is not { } written || !written.AsSpan().SequenceEqual(trashBytes))
                    throw new IOException("A lixeira não passou na verificação: " + trashPath);
                _baseline = After(baseline, [source], (trashPath, trashBytes));
            }, cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    public async Task TrashTextFilesAsync(IReadOnlyList<string> paths, string trashJson, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var root = _root ?? throw new InvalidOperationException("Selecione a pasta do vault.");
            var baseline = _baseline ?? throw new InvalidOperationException("Reabra a pasta do vault.");
            var files = await Task.Run(() => Known(root, baseline, [.. paths, LegacyTrash.Path]), cancellationToken).ConfigureAwait(false);
            var (sources, trashPath, trashBytes) = IUrbeVaultStorage.PlanTrashMany(files, paths, trashJson);
            bool create = !baseline.ContainsKey(trashPath);
            var gone = new HashSet<string>(sources, StringComparer.OrdinalIgnoreCase);

            await Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                // the trash holds every text before any file goes
                WriteVerified(root, trashPath, trashBytes, create);
                foreach (var source in sources) File.Delete(Inside(root, source));
                if (sources.Any(source => File.Exists(Inside(root, source))))
                    throw new IOException("Verificação pós-gravação encontrou arquivos inesperados.");
                if (OnDisk(root, trashPath) is not { } written || !written.AsSpan().SequenceEqual(trashBytes))
                    throw new IOException("A lixeira não passou na verificação: " + trashPath);
                _baseline = After(baseline, gone, (trashPath, trashBytes));
            }, cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    public Task SaveTrashAsync(string trashJson, CancellationToken cancellationToken = default) =>
        SaveUrbeFileAsync(files => IUrbeVaultStorage.PlanTrashWrite(files, trashJson), "A lixeira", cancellationToken);

    public Task SaveMaintenanceAsync(System.Text.Json.Nodes.JsonObject maintenance, CancellationToken cancellationToken = default) =>
        SaveUrbeFileAsync(files => IUrbeVaultStorage.PlanMaintenanceWrite(files, maintenance), "O registro de manutenção", cancellationToken);

    public Task SaveIdentityAsync(byte[] identityJson, CancellationToken cancellationToken = default) =>
        SaveUrbeFileAsync(files => IUrbeVaultStorage.PlanIdentityWrite(files, identityJson), "A identidade das notas", cancellationToken);

    public Task SaveHistoryAsync(string historyJson, CancellationToken cancellationToken = default) =>
        SaveUrbeFileAsync(files => IUrbeVaultStorage.PlanHistoryWrite(files, historyJson), "O histórico", cancellationToken);

    public Task SaveTutorialMarkAsync(string json, CancellationToken cancellationToken = default) =>
        SaveUrbeFileAsync(files => IUrbeVaultStorage.PlanTutorialMarkWrite(files, json), "A marca do Tutorial", cancellationToken);

    public Task SaveNotesRecordAsync(string json, CancellationToken cancellationToken = default) =>
        SaveUrbeFileAsync(files => IUrbeVaultStorage.PlanNotesRecordWrite(files, json), "O registro das notas", cancellationToken);

    public Task SaveFlashcardsAsync(string json, CancellationToken cancellationToken = default) =>
        SaveUrbeFileAsync(files => IUrbeVaultStorage.PlanFlashcardsWrite(files, json), "Os flashcards", cancellationToken);

    public Task SaveAreaLayoutAsync(string json, CancellationToken cancellationToken = default) =>
        SaveUrbeFileAsync(files => IUrbeVaultStorage.PlanAreaLayoutWrite(files, json), "A aparência das caixas", cancellationToken);

    public Task SaveConstellationAsync(string json, CancellationToken cancellationToken = default) =>
        SaveUrbeFileAsync(files => IUrbeVaultStorage.PlanConstellationWrite(files, json), "A Constelação", cancellationToken);

    /// <summary>One internal file of .urbe/ (the trash, the Tutorial's mark), planned on the files as they are now,
    /// written with verification of it and of every other file.</summary>
    private async Task SaveUrbeFileAsync(Func<IReadOnlyList<VaultFile>, (string, byte[])> plan, string what, CancellationToken cancellationToken, bool createOnly = false)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var root = _root ?? throw new InvalidOperationException("Selecione a pasta do vault.");
            var baseline = _baseline ?? throw new InvalidOperationException("Reabra a pasta do vault.");
            var (target, planned) = plan([.. baseline.Values]);
            // only the file written is checked against the disk (it was planned on what is known of it)
            await Task.Run(() => Known(root, baseline, [target]), cancellationToken).ConfigureAwait(false);
            bool create = !baseline.ContainsKey(target);
            if (createOnly && !create) throw new IOException(what + " já existe: " + target);
            await Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                WriteVerified(root, target, planned, create);
                if (OnDisk(root, target) is not { } made || !made.AsSpan().SequenceEqual(planned))
                    throw new IOException(what + " não passou na verificação: " + target);
                _baseline = After(baseline, [], (target, planned));
            }, cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    /// <summary>
    /// The vault's files for a write that touches <paramref name="touched"/>: the files known since the last reading,
    /// after checking that each touched file is on disk exactly as known (one not known must not exist). Only those are
    /// read: a write no longer reads the whole vault twice (observation of 15/11/2026: moving and deleting took longer as
    /// the vault grew), and a file changed outside the app that the write does not touch no longer refuses it.
    /// </summary>
    private static List<VaultFile> Known(string root, IReadOnlyDictionary<string, VaultFile> baseline, IEnumerable<string> touched)
    {
        foreach (var path in touched.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var known = baseline.TryGetValue(path, out var k) ? k : null;
            var full = Path.GetFullPath(Path.Combine([root, .. Segments(known?.Path ?? path)]));
            if (known is null)
            {
                if (File.Exists(full)) throw new VaultChangedOutsideException();
                continue;
            }
            if (ExistingFile(root, known.Path) is not { } existing || !File.ReadAllBytes(existing).AsSpan().SequenceEqual(known.Bytes.Span))
                throw new VaultChangedOutsideException();
        }
        return [.. baseline.Values];
    }

    /// <summary>The known files after a verified write: <paramref name="removed"/> gone, <paramref name="written"/> as written.</summary>
    private static IReadOnlyDictionary<string, VaultFile> After(IReadOnlyDictionary<string, VaultFile> baseline,
        IEnumerable<string> removed, params (string Path, byte[] Bytes)[] written)
    {
        var next = new Dictionary<string, VaultFile>(baseline, StringComparer.OrdinalIgnoreCase);
        foreach (var r in removed) next.Remove(r);
        foreach (var (path, bytes) in written) { next.Remove(path); next[path] = new VaultFile(path, bytes); }
        return new System.Collections.ObjectModel.ReadOnlyDictionary<string, VaultFile>(next);
    }

    /// <summary>The bytes on disk now of a vault file (null when it is not there).</summary>
    private static byte[]? OnDisk(string root, string path) => ExistingFile(root, path) is { } full ? File.ReadAllBytes(full) : null;

    /// <summary>The full path of a vault path, refused when it leaves the vault.</summary>
    private static string Inside(string root, string path)
    {
        var full = Path.GetFullPath(Path.Combine([root, .. Segments(path)]));
        if (!full.StartsWith(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidDataException("Caminho fora do vault: " + path);
        return full;
    }

    /// <summary>A new file with exactly these bytes, never over an existing one, read back.</summary>
    private static void CreateVerified(string full, byte[] content, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        using (var stream = new FileStream(full, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            stream.Write(content);
            stream.Flush(flushToDisk: true);
        }
        if (!File.ReadAllBytes(full).AsSpan().SequenceEqual(content))
            throw new IOException("O arquivo criado não passou na verificação: " + path);
    }

    // ---------------------------------------------------------------- reading

    private static List<VaultFile> ReadFiles(string root, CancellationToken token, bool includeAll = false)
    {
        var files = new List<VaultFile>();
        foreach (var (entry, path) in Entries(root, token))
        {
            if (entry is not FileInfo file || (!includeAll && !IsIncluded(path))) continue;
            // this replica's sync state is not vault content: never part of the baseline, an export or a restore
            if (path.StartsWith(".urbe/sync/", StringComparison.OrdinalIgnoreCase)) continue;
            if (file.Length > InMemoryTextBytes && !includeAll && !IsSupportedNote(path) && !path.StartsWith(".urbe/", StringComparison.OrdinalIgnoreCase)) continue;
            files.Add(new VaultFile(path, ReadListed(file)));
        }
        return files;
    }

    /// <summary>Every file and folder of the vault, in name order, at any depth; links are never followed out of it.</summary>
    private static IEnumerable<(FileSystemInfo Entry, string Path)> Entries(string root, CancellationToken token)
    {
        // a stack instead of recursion: no folder is too deep; the order is the recursive walk's (a folder's content
        // right after the folder, names in ordinal order)
        IEnumerator<FileSystemInfo> Children(string dir) =>
            new DirectoryInfo(dir).EnumerateFileSystemInfos().Where(e => e.LinkTarget is null).OrderBy(e => e.Name, StringComparer.Ordinal).ToList().GetEnumerator();
        var pending = new Stack<(IEnumerator<FileSystemInfo> Children, string Prefix)>();
        pending.Push((Children(root), ""));
        while (pending.TryPeek(out var at))
        {
            token.ThrowIfCancellationRequested();
            if (!at.Children.MoveNext()) { pending.Pop(); continue; }
            var entry = at.Children.Current;
            var path = at.Prefix + entry.Name;
            yield return (entry, path);
            if (entry is DirectoryInfo) pending.Push((Children(entry.FullName), path + "/"));
        }
    }

    /// <summary>
    /// UC-60, as the Android vault does (UC-48): what was read of each file, kept while the disk reports the same size
    /// and modification time, so a save no longer reads every note of the vault twice. A file changed less than 3 s
    /// before it was read, or bigger than 512 KB, is never kept: a change in the same second is always read again, and
    /// the file a save writes is read back from the disk on its own.
    /// </summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (long Size, long Modified, byte[] Bytes)> FileCache = new();

    private static byte[] ReadListed(FileInfo file)
    {
        long modified = file.LastWriteTimeUtc.Ticks, size = file.Length;
        if (FileCache.TryGetValue(file.FullName, out var hit) && hit.Size == size && hit.Modified == modified && hit.Bytes.LongLength == size)
            return hit.Bytes;
        var bytes = File.ReadAllBytes(file.FullName);
        if (bytes.LongLength == size && size <= 512 * 1024 && DateTime.UtcNow.Ticks - modified > TimeSpan.TicksPerSecond * 3)
            FileCache[file.FullName] = (size, modified, bytes);
        else FileCache.TryRemove(file.FullName, out _);
        return bytes;
    }

    private static bool IsSupportedNote(string path) =>
        path.EndsWith(".md", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".markdown", StringComparison.OrdinalIgnoreCase);

    private static bool IsIncluded(string path) =>
        path.StartsWith(".urbe/", StringComparison.OrdinalIgnoreCase) ||
        VaultTextFiles.IsText(path);

    /// <summary>
    /// The files by path, case-insensitively. Files that differ only by case (a case-sensitive disk; F3) all stay:
    /// the ordinal-first has its path as key, the others a key made of their exact path, so the reader still sees every
    /// file and a change to any of them is still noticed.
    /// </summary>
    private static IReadOnlyDictionary<string, VaultFile> Snapshot(IEnumerable<VaultFile> files)
    {
        var map = new Dictionary<string, VaultFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in files.OrderBy(f => f.Path, StringComparer.Ordinal))
            if (!map.TryAdd(f.Path, f)) map.Add("\0caixa\0" + Convert.ToHexString(Encoding.UTF8.GetBytes(f.Path)), f);
        return new ReadOnlyDictionary<string, VaultFile>(map);
    }

    private static void EnsureUnchanged(IReadOnlyDictionary<string, VaultFile> original, IEnumerable<VaultFile> current)
    {
        var recent = Snapshot(current);
        if (original.Count != recent.Count ||
            original.Any(pair => !recent.TryGetValue(pair.Key, out var file) || !pair.Value.Bytes.Span.SequenceEqual(file.Bytes.Span)))
            throw new VaultChangedOutsideException();
    }

    private static string[] Segments(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.StartsWith('/') || path.Contains('\\') || path.Contains(':'))
            throw new InvalidDataException("Caminho inválido no vault: " + path);
        var segments = path.Split('/');
        if (segments.Any(s => s.Length == 0 || s is "." or ".."))
            throw new InvalidDataException("Caminho inseguro no vault: " + path);
        return segments;
    }

    // ---------------------------------------------------------------- writing

    private static void WriteVerified(string root, string path, byte[] content, bool create)
    {
        var full = Path.GetFullPath(Path.Combine([root, .. Segments(path)]));
        if (!full.StartsWith(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidDataException("Caminho fora do vault: " + path);
        if (create)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            using (var stream = new FileStream(full, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(content);
                stream.Flush(flushToDisk: true);
            }
            if (!File.ReadAllBytes(full).AsSpan().SequenceEqual(content))
                throw new IOException("O arquivo criado não passou na verificação: " + path);
            return;
        }
        var previous = File.ReadAllBytes(full);
        if (previous.AsSpan().SequenceEqual(content)) return;

        // A recoverable copy in the same folder before replacing; a crash leaves it visible.
        var backup = full + ".urbe-recovery-" + Guid.NewGuid().ToString("N");
        File.WriteAllBytes(backup, previous);
        if (!File.ReadAllBytes(backup).AsSpan().SequenceEqual(previous))
            throw new IOException("Cópia de segurança inválida: " + Path.GetFileName(backup));
        try
        {
            using (var stream = new FileStream(full, FileMode.Truncate, FileAccess.Write, FileShare.None))
            {
                stream.Write(content);
                stream.Flush(flushToDisk: true);
            }
            if (!File.ReadAllBytes(full).AsSpan().SequenceEqual(content))
                throw new IOException("Gravação não confirmada: " + path);
        }
        catch
        {
            try
            {
                File.WriteAllBytes(full, previous);
                if (File.ReadAllBytes(full).AsSpan().SequenceEqual(previous)) File.Delete(backup);
            }
            catch
            {
                // Leave the recoverable copy visible for manual recovery.
            }
            throw;
        }
        File.Delete(backup);
    }

    private sealed record Selection(string Folder);
}
