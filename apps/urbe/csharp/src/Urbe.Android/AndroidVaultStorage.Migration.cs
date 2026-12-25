using Android.Provider;
using Urbe.Client;
namespace Urbe.AndroidHost;
public sealed partial class AndroidVaultStorage
{
    public async Task CreateMigrationFileAsync(string path, byte[] bytes, CancellationToken token)
    {
        ManagedVaultMigration.EnsureContentPath(path);
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            await Task.Run(() =>
            {
                var tree = _fixedScope != null ? CurrentTree() : null;
                if (tree == null) throw new IOException("O destino físico do cofre não está aberto.");
                var directory = Root(tree);
                var pieces = Segments(path);
                foreach (var part in pieces[..^1])
                {
                    token.ThrowIfCancellationRequested();
                    var entries = Entries(tree, directory).Where(e => e.Name.Equals(part, StringComparison.OrdinalIgnoreCase)).ToArray();
                    if (entries.Length == 0) directory = DocumentUri(tree, CreateManagedChild(tree, directory, part));
                    else if (entries.Length == 1 && entries[0] is { Directory: true } existing && existing.Name == part)
                        directory = DocumentUri(tree, existing.Id);
                    else throw new IOException("Conflito no destino da migração.");
                }
                var name = pieces[^1]; var before = Entries(tree, directory);
                if (before.Any(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) throw new IOException("O destino da migração mudou.");
                var mime = global::Android.Webkit.MimeTypeMap.Singleton?.GetMimeTypeFromExtension(Path.GetExtension(name).TrimStart('.').ToLowerInvariant()) ?? "application/octet-stream";
                var file = DocumentsContract.CreateDocument(Resolver, directory, mime, name) ?? throw new IOException("O provedor não criou o arquivo.");
                if (DocumentsContract.GetDocumentId(file) is not { } id || before.Any(x => x.Id == id) ||
                    !Entries(tree, directory).Any(x => x.Id == id && x.Name == name && !x.Directory))
                    throw new IOException("O provedor não confirmou o novo arquivo.");
                token.ThrowIfCancellationRequested(); PutBytes(file, bytes);
                if (!ReadBytes(file).AsSpan().SequenceEqual(bytes)) throw new IOException("O arquivo físico não foi confirmado.");
            }, token).ConfigureAwait(false);
        }
        catch (Java.Lang.Exception ex) { throw new IOException("Cópia física interrompida.", ex); }
        finally { _gate.Release(); }
    }
}
