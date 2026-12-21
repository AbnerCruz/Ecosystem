using System.Security.Cryptography;
using System.Runtime.InteropServices.JavaScript;
using System.Text;
using System.Text.Json;
using Urbe.Client;
using Urbe.Core;

namespace Urbe.Browser;

/// <summary>
/// The Web head's first storage slice: one origin-private vault in the browser's OPFS. A write only completes after
/// JavaScript closes and reads the file back. The compare-and-write happens under the Web Locks API, so another tab
/// cannot silently replace a file read by this instance. This is persistent browser storage, not a user-selected
/// native folder and not Eco Sync (ADR-0058).
/// </summary>
public sealed class BrowserVaultStorage : IUrbeVaultStorage
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IReadOnlyDictionary<string, VaultFile>? _known;

    public bool IsConnected => _known is not null;
    public string? AtlasVaultSessionKey => IsConnected ? "opfs:numa-vault" : null;
    public string? VaultName => "Numa Web";

    public Task<VaultSnapshot?> PickAsync(CancellationToken cancellationToken = default) => OpenAsync(cancellationToken);
    public Task<VaultSnapshot?> RestoreAsync(CancellationToken cancellationToken = default) => OpenAsync(cancellationToken);
    public Task<VaultSnapshot?> ReloadAsync(CancellationToken cancellationToken = default) => OpenAsync(cancellationToken);
    public Task<VaultSnapshot?> ReloadQuietlyAsync(CancellationToken cancellationToken = default) => OpenAsync(cancellationToken);

    private async Task<VaultSnapshot?> OpenAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var files = await BrowserVaultInterop.ReadAll();
            cancellationToken.ThrowIfCancellationRequested();
            _known = Decode(files);
            return VaultReader.Read(_known.Values, UrbeApp.InstalledVersion);
        }
        finally { _gate.Release(); }
    }

    public Task SaveExistingNoteAsync(string path, string content, CancellationToken cancellationToken = default) =>
        WriteTextAsync(path, content, create: false, expectedSha256: null, cancellationToken);

    public Task CreateTextFileAsync(string path, string content, CancellationToken cancellationToken = default) =>
        WriteTextAsync(path, content, create: true, expectedSha256: null, cancellationToken);

    public Task SaveExistingTextFileAsync(string path, string content, CancellationToken cancellationToken = default) =>
        WriteTextAsync(path, content, create: false, expectedSha256: null, cancellationToken);

    public Task SaveExistingTextFileIfUnchangedAsync(string path, string content, byte[] expectedSha256, CancellationToken cancellationToken = default) =>
        WriteTextAsync(path, content, create: false, expectedSha256, cancellationToken);

    private async Task WriteTextAsync(string path, string content, bool create, byte[]? expectedSha256, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        IUrbeVaultStorage.EnsureWritableTextPath(path);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var known = RequireKnown();
            var sameCase = known.Values.SingleOrDefault(f => string.Equals(f.Path, path, StringComparison.Ordinal));
            var caseCollision = known.Keys.Any(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
            if (create && caseCollision) throw new IOException("Já existe um arquivo com esse nome: " + path);
            if (!create && sameCase is null) throw new FileNotFoundException("O arquivo não existe no vault.", path);
            if (expectedSha256 is not null && !CryptographicOperations.FixedTimeEquals(expectedSha256, SHA256.HashData(sameCase!.Bytes.Span)))
                throw new VaultChangedOutsideException();

            var bytes = Encoding.UTF8.GetBytes(content);
            await BrowserVaultInterop.WriteIfUnchanged(path, Convert.ToBase64String(bytes),
                sameCase is null ? null : Convert.ToBase64String(sameCase.Bytes.Span), create);
            _known = known.Set(path, bytes);
        }
        catch (JSException ex) when (ex.Message.Contains("changed-outside", StringComparison.Ordinal))
        {
            throw new VaultChangedOutsideException();
        }
        finally { _gate.Release(); }
    }

    public async Task<IReadOnlyList<VaultFile>> ReadAllFilesAsync(CancellationToken cancellationToken = default)
    {
        if (!IsConnected) await OpenAsync(cancellationToken);
        return RequireKnown().Values.ToArray();
    }

    public async Task<IReadOnlyList<string>> ListFilePathsAsync(CancellationToken cancellationToken = default) =>
        (await ReadAllFilesAsync(cancellationToken)).Select(f => f.Path).Order(StringComparer.Ordinal).ToArray();

    public async Task<IReadOnlyList<string>?> ListFolderPathsAsync(CancellationToken cancellationToken = default)
    {
        var folders = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in await ListFilePathsAsync(cancellationToken))
        {
            var parts = path.Split('/');
            for (var i = 1; i < parts.Length; i++) folders.Add(string.Join('/', parts.Take(i)));
        }
        return folders.Where(p => !p.Split('/').Any(s => s.StartsWith('.'))).Order(StringComparer.Ordinal).ToArray();
    }

    public async Task<string?> PeekTextAsync(string path, CancellationToken cancellationToken = default)
    {
        if (!IsConnected) await OpenAsync(cancellationToken);
        if (!RequireKnown().TryGetValue(path, out var file)) return null;
        try { return new UTF8Encoding(false, true).GetString(file.Bytes.Span).TrimStart('\uFEFF'); }
        catch (DecoderFallbackException) { return null; }
    }

    public async Task<VaultFileRead?> ReadFileAsync(string path, long maxBytes, CancellationToken cancellationToken = default)
    {
        if (!IsConnected) await OpenAsync(cancellationToken);
        if (!RequireKnown().TryGetValue(path, out var file)) return null;
        return new VaultFileRead(file.Bytes.Length, file.Bytes.Length <= maxBytes ? file.Bytes.ToArray() : null);
    }

    public async Task<Stream?> OpenReaderStreamAsync(string path, CancellationToken cancellationToken = default) =>
        await ReadFileAsync(path, long.MaxValue, cancellationToken) is { Bytes: { } bytes } ? new MemoryStream(bytes, writable: false) : null;

    public Task<string?> ReaderRevisionAsync(string path, CancellationToken cancellationToken = default) => RevisionAsync(path, cancellationToken);

    private async Task<string?> RevisionAsync(string path, CancellationToken cancellationToken)
    {
        var read = await ReadFileAsync(path, long.MaxValue, cancellationToken);
        return read?.Bytes is { } bytes ? Convert.ToHexString(SHA256.HashData(bytes)) : null;
    }

    public Task SaveNotesRecordAsync(string json, CancellationToken cancellationToken = default) =>
        PlanAndWriteAsync(files => IUrbeVaultStorage.PlanNotesRecordWrite(files, json), cancellationToken);
    public Task SaveHistoryAsync(string json, CancellationToken cancellationToken = default) =>
        PlanAndWriteAsync(files => IUrbeVaultStorage.PlanHistoryWrite(files, json), cancellationToken);
    public Task SaveTrashAsync(string json, CancellationToken cancellationToken = default) =>
        PlanAndWriteAsync(files => IUrbeVaultStorage.PlanTrashWrite(files, json), cancellationToken);
    public Task SaveTutorialMarkAsync(string json, CancellationToken cancellationToken = default) =>
        PlanAndWriteAsync(files => IUrbeVaultStorage.PlanTutorialMarkWrite(files, json), cancellationToken);
    public Task SaveIdentityAsync(byte[] json, CancellationToken cancellationToken = default) =>
        PlanAndWriteAsync(files => IUrbeVaultStorage.PlanIdentityWrite(files, json), cancellationToken);
    public Task SaveAreaLayoutAsync(string json, CancellationToken cancellationToken = default) =>
        PlanAndWriteAsync(files => IUrbeVaultStorage.PlanAreaLayoutWrite(files, json), cancellationToken);
    public Task SaveConstellationAsync(string json, CancellationToken cancellationToken = default) =>
        PlanAndWriteAsync(files => IUrbeVaultStorage.PlanConstellationWrite(files, json), cancellationToken);
    public Task SaveFlashcardsAsync(string json, CancellationToken cancellationToken = default) =>
        PlanAndWriteAsync(files => IUrbeVaultStorage.PlanFlashcardsWrite(files, json), cancellationToken);

    private async Task PlanAndWriteAsync(Func<IReadOnlyList<VaultFile>, (string Path, byte[] Bytes)> plan, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var known = RequireKnown();
            var (path, bytes) = plan(known.Values.ToArray());
            known.TryGetValue(path, out var existing);
            await BrowserVaultInterop.WriteIfUnchanged(path, Convert.ToBase64String(bytes),
                existing is null ? null : Convert.ToBase64String(existing.Bytes.Span), existing is null);
            _known = known.Set(path, bytes);
        }
        catch (JSException ex) when (ex.Message.Contains("changed-outside", StringComparison.Ordinal))
        {
            throw new VaultChangedOutsideException();
        }
        finally { _gate.Release(); }
    }

    private IReadOnlyDictionary<string, VaultFile> RequireKnown() =>
        _known ?? throw new InvalidOperationException("O vault Web ainda não foi aberto.");

    private static IReadOnlyDictionary<string, VaultFile> Decode(string json)
    {
        var rows = JsonSerializer.Deserialize<StoredFile[]>(json) ?? [];
        var files = new Dictionary<string, VaultFile>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (string.IsNullOrWhiteSpace(row.Path) || files.ContainsKey(row.Path))
                throw new InvalidDataException("O vault Web contém um caminho inválido ou duplicado.");
            files.Add(row.Path, new VaultFile(row.Path, Convert.FromBase64String(row.Content)));
        }
        return files;
    }

    private sealed record StoredFile(string Path, string Content);
}

internal static class BrowserVaultDictionary
{
    internal static IReadOnlyDictionary<string, VaultFile> Set(this IReadOnlyDictionary<string, VaultFile> source, string path, byte[] bytes)
    {
        var next = source.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        next[path] = new VaultFile(path, bytes);
        return next;
    }
}

internal static partial class BrowserVaultInterop
{
    internal const string Module = "numa-vault";

    [JSImport("readAll", Module)]
    internal static partial Task<string> ReadAll();

    [JSImport("writeIfUnchanged", Module)]
    internal static partial Task WriteIfUnchanged(string path, string contentBase64, string? expectedBase64, bool create);
}
