using System.Security.Cryptography;
using System.Text.Json;

namespace Urbe.Client;

public interface IPhysicalTypedSnapshotStorage
{
    string? PhysicalSnapshotIdentity { get; }
    Task<string?> HashPhysicalSnapshotAsync(string identity, string path, CancellationToken token);
    Task<byte[]?> ReadPhysicalSnapshotAsync(string identity, string path, CancellationToken token) =>
        throw new NotSupportedException("Este armazenamento não oferece recuperação de tabelas.");
    Task CreatePhysicalSnapshotAsync(string identity, string path, byte[] snapshot, CancellationToken token);
    Task DeletePhysicalSnapshotIfUnchangedAsync(string identity, string path, string sha256, CancellationToken token);
}
public static class PhysicalTableSnapshotPath
{
    public const string Directory = ".numa-dados";
    public static string New() => Directory + "/Tabelas-" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        + "-" + Guid.NewGuid().ToString("N") + ".numa";
    public static void Validate(string path)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(path, @"\A\.numa-dados/Tabelas-[0-9]{1,17}-[a-f0-9]{32}\.numa\z",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant)) throw new IOException("Caminho de dados de tabela inválido.");
    }
}

/// <summary>Immutable generations; read back before updating private receipt.
/// Interrupted writes cannot truncate the previous verified generation.</summary>
internal sealed class PhysicalTableSnapshotPublisher(IPhysicalTypedSnapshotStorage storage, string identity, string privateReceiptPath)
{
    private sealed record Generation(string Path, string Sha256);
    private sealed record Receipt(string Identity, Generation Latest, Generation? Previous);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> ReceiptGates = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _gate = ReceiptGates.GetOrAdd(Path.GetFullPath(privateReceiptPath), _ => new(1, 1));

    internal async Task PublishAsync(byte[] snapshot, CancellationToken token)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            Receipt? receipt = null;
            if (File.Exists(privateReceiptPath))
            {
                receipt = JsonSerializer.Deserialize<Receipt>(await File.ReadAllBytesAsync(privateReceiptPath, token))
                    ?? throw new IOException("Recibo de dados de tabelas inválido.");
                Validate(receipt.Latest);
                if (receipt.Previous is { } previous) Validate(previous);
                if (receipt.Identity != identity) receipt = null;
            }
            var hash = Convert.ToHexStringLower(SHA256.HashData(snapshot));
            if (receipt?.Latest.Sha256 == hash && await storage.HashPhysicalSnapshotAsync(identity, receipt.Latest.Path, token) == hash) return;
            var next = new Generation(PhysicalTableSnapshotPath.New(), hash);
            await storage.CreatePhysicalSnapshotAsync(identity, next.Path, snapshot, token);
            if (await storage.HashPhysicalSnapshotAsync(identity, next.Path, token) != hash)
                throw new IOException("A cópia física de tabelas não foi confirmada.");
            token.ThrowIfCancellationRequested();
            Directory.CreateDirectory(Path.GetDirectoryName(privateReceiptPath)!);
            var partial = privateReceiptPath + ".partial";
            using (var output = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None))
            { output.Write(JsonSerializer.SerializeToUtf8Bytes(new Receipt(identity, next, receipt?.Latest))); output.Flush(true); }
            File.Move(partial, privateReceiptPath, overwrite: true);
            if (receipt?.Previous is { } oldest)
            {
                try { await storage.DeletePhysicalSnapshotIfUnchangedAsync(identity, oldest.Path, oldest.Sha256, token); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        finally { _gate.Release(); }
    }
    internal async Task<byte[]> ReadVerifiedLatestAsync(CancellationToken token)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var receipt = JsonSerializer.Deserialize<Receipt>(await File.ReadAllBytesAsync(privateReceiptPath, token))
                ?? throw new IOException("Recibo de dados de tabelas inválido.");
            if (receipt.Identity != identity || storage.PhysicalSnapshotIdentity != identity)
                throw new IOException("A cópia não corresponde à pasta atualmente confirmada.");
            Validate(receipt.Latest);
            var bytes = await storage.ReadPhysicalSnapshotAsync(identity, receipt.Latest.Path, token);
            if (bytes == null || Convert.ToHexStringLower(SHA256.HashData(bytes)) != receipt.Latest.Sha256)
                throw new IOException("A última geração verificada não está disponível ou foi modificada.");
            // The receipt does not confer a Sync identity; only portable content is returned.
            _ = Urbe.Core.Data.Typed.FileTypedDataStore.VerifyPortableSnapshot(bytes);
            return bytes;
        }
        finally { _gate.Release(); }
    }

    private static void Validate(Generation? generation)
    {
        if (generation is null || string.IsNullOrEmpty(generation.Path)) throw new IOException("Recibo de dados de tabelas inválido.");
        PhysicalTableSnapshotPath.Validate(generation.Path);
        if (generation.Sha256 is not { Length: 64 } || generation.Sha256.Any(c => !char.IsAsciiHexDigitLower(c)))
            throw new IOException("Recibo de dados de tabelas inválido.");
    }
}

/// <summary>Coalesces writes to SAF, captures only private committed data, and reports
/// pending/error separately from server synchronization.</summary>
internal sealed class PhysicalTablePublicationLoop(PhysicalTableSnapshotPublisher publisher) : IDisposable
{
    private readonly object _gate = new();
    private (long Version, byte[] Bytes)? _pending;
    private long _version;
    private Task? _worker;
    private bool _completing;
    private string _status = "Cópia na pasta Numa pendente.";
    private const string Verified = "Cópia de tabelas verificada na pasta Numa.";
    private const string Unconfirmed = "Tabelas guardadas internamente; cópia na pasta Numa não confirmada.";
    internal string Status { get { lock (_gate) return _status; } }
    internal event Action? Changed;
    internal void Queue(byte[] snapshot)
    {
        lock (_gate)
        {
            if (_completing) return;
            _pending = (++_version, snapshot);
            _status = "Cópia na pasta Numa pendente.";
            _worker ??= Task.Run(PublishLoopAsync);
        }
        Changed?.Invoke();
    }
    internal void MarkCaptureFailed()
    {
        lock (_gate) { if (_completing) return; ++_version; _status = Unconfirmed; }
        Changed?.Invoke();
    }
    private async Task PublishLoopAsync()
    {
        while (true)
        {
            (long Version, byte[] Bytes) snapshot;
            lock (_gate)
            {
                if (_pending == null) { _worker = null; return; }
                snapshot = _pending.Value; _pending = null;
            }
            string status;
            try
            {
                // Closing does not cancel a committed local copy. The host supplies an
                // immutable folder identity; if it vanished, the copy fails without
                // following a different folder and the private store remains intact.
                await publisher.PublishAsync(snapshot.Bytes, CancellationToken.None).ConfigureAwait(false);
                status = Verified;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or InvalidOperationException or NotSupportedException or OperationCanceledException)
            { status = Unconfirmed; }
            lock (_gate) { if (_version == snapshot.Version) _status = status; }
            Changed?.Invoke();
        }
    }

    // Waiting may be interrupted by the host's lifecycle deadline; the write itself is not
    // canceled or reported as verified. It remains safe to retry from the private store.
    internal async Task<bool> DrainAsync(CancellationToken token = default)
    {
        while (true)
        {
            Task? worker;
            lock (_gate)
            {
                worker = _worker;
                if (worker == null) return _status == Verified;
            }
            await worker.WaitAsync(token).ConfigureAwait(false);
        }
    }

    internal Task<bool> CompleteAsync(CancellationToken token = default)
    {
        lock (_gate) _completing = true;
        return DrainAsync(token);
    }

    // Synchronous view teardown detaches events but never discards the last commit.
    // The orderly lifecycle path awaits DrainAsync before changing mutable hosts.
    public void Dispose() => _ = CompleteAsync();
}

/// <summary>A synchronous local-store teardown can leave a physical generation draining.
/// Do not let a second local publisher for that private store overtake the final old copy.
/// Account leases already await their own asynchronous teardown.</summary>
internal static class LocalTablePublicationFence
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Task> Draining = new(StringComparer.Ordinal);

    internal static bool IsDraining(string directory) => Draining.TryGetValue(Path.GetFullPath(directory), out var drain) && !drain.IsCompleted;

    internal static void Track(string directory, Task drain)
    {
        if (drain.IsCompleted) return;
        var key = Path.GetFullPath(directory);
        Draining[key] = drain;
        _ = ForgetWhenCompleteAsync(key, drain);
    }

    private static async Task ForgetWhenCompleteAsync(string key, Task drain)
    {
        try { await drain.ConfigureAwait(false); }
        catch (Exception) { /* the source remains private; the next open retries publication */ }
        finally { Draining.TryRemove(new KeyValuePair<string, Task>(key, drain)); }
    }
}
