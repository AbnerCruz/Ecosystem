using System.Security.Cryptography;
using Android.Provider;
using Urbe.Client;
namespace Urbe.AndroidHost;

public sealed partial class AndroidVaultStorage : IPhysicalTypedSnapshotStorage
{
    public string? PhysicalSnapshotIdentity => (_fixedScope ?? _managedLocalScope)?.Witness;
    public async Task<string?> HashPhysicalSnapshotAsync(string identity, string path, CancellationToken token)
    {
        PhysicalTableSnapshotPath.Validate(path);
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try { return await Task.Run(() => FindDocument(PhysicalTableTree(identity), path) is { } uri ? HashSnapshot(uri, token) : null, token).ConfigureAwait(false); }
        catch (Java.Lang.Exception ex) { throw new IOException("Não foi possível conferir os dados de tabelas.", ex); }
        finally { _gate.Release(); }
    }
    public async Task<byte[]?> ReadPhysicalSnapshotAsync(string identity, string path, CancellationToken token)
    {
        PhysicalTableSnapshotPath.Validate(path);
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                if (FindDocument(PhysicalTableTree(identity), path) is not { } file) return null;
                using var input = Resolver.OpenInputStream(file) ?? throw new IOException("Dados de tabelas indisponíveis.");
                using var output = new MemoryStream();
                var chunk = new byte[64 * 1024];
                int count;
                while ((count = input.Read(chunk, 0, chunk.Length)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    if (output.Length + count > Urbe.Core.Data.Typed.FileTypedDataStore.MaxPortableRecoveryBytes)
                        throw new IOException("A cópia excede o limite de recuperação neste aparelho.");
                    output.Write(chunk, 0, count);
                }
                return output.ToArray();
            }, token).ConfigureAwait(false);
        }
        catch (Java.Lang.Exception ex) { throw new IOException("Não foi possível ler a geração de tabelas.", ex); }
        finally { _gate.Release(); }
    }

    public async Task CreatePhysicalSnapshotAsync(string identity, string path, byte[] snapshot, CancellationToken token)
    {
        PhysicalTableSnapshotPath.Validate(path);
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            await Task.Run(() =>
            {
                var tree = PhysicalTableTree(identity);
                var directory = FindChild(tree, Root(tree), PhysicalTableSnapshotPath.Directory);
                if (directory == null) directory = DocumentUri(tree, CreateManagedChild(tree, Root(tree), PhysicalTableSnapshotPath.Directory));
                var name = path[(path.LastIndexOf('/') + 1)..];
                var before = Entries(tree, directory);
                if (before.Any(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) throw new IOException("Já existe uma geração de dados com este nome.");
                var file = DocumentsContract.CreateDocument(Resolver, directory, "application/octet-stream", name) ?? throw new IOException("O provedor não criou a geração de tabelas.");
                var idMade = DocumentsContract.GetDocumentId(file);
                if (string.IsNullOrWhiteSpace(idMade) || before.Any(x => x.Id == idMade) ||
                    !Entries(tree, directory).Any(x => x.Id == idMade && x.Name == name && !x.Directory)) throw new IOException("O provedor não confirmou a nova geração de tabelas.");
                token.ThrowIfCancellationRequested(); PutBytes(file, snapshot);
                if (HashSnapshot(file, token) != Convert.ToHexStringLower(SHA256.HashData(snapshot))) throw new IOException("A geração física de tabelas não foi confirmada.");
            }, token).ConfigureAwait(false);
        }
        catch (Java.Lang.Exception ex) { throw new IOException("Não foi possível guardar os dados de tabelas.", ex); }
        finally { _gate.Release(); }
    }
    public async Task DeletePhysicalSnapshotIfUnchangedAsync(string identity, string path, string sha256, CancellationToken token)
    {
        PhysicalTableSnapshotPath.Validate(path);
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            await Task.Run(() =>
            {
                var tree = PhysicalTableTree(identity);
                if (FindDocument(tree, path) is not { } file || HashSnapshot(file, token) != sha256) return;
                token.ThrowIfCancellationRequested(); _ = DocumentsContract.DeleteDocument(Resolver, file);
            }, token).ConfigureAwait(false);
        }
        catch (Java.Lang.Exception ex) { throw new IOException("Não foi possível limpar a geração antiga.", ex); }
        finally { _gate.Release(); }
    }
    private global::Android.Net.Uri PhysicalTableTree(string identity) =>
        PhysicalSnapshotIdentity == identity && CurrentTree() is { } tree ? tree : throw new IOException("Pasta Numa não confirmada.");
    private static string HashSnapshot(global::Android.Net.Uri uri, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var input = Resolver.OpenInputStream(uri) ?? throw new IOException("Dados de tabelas indisponíveis.");
        return Convert.ToHexStringLower(SHA256.HashData(input));
    }
}
