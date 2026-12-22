using Android.Provider;
using AndroidUri = Android.Net.Uri;
using Urbe.Client;
using Urbe.Core;

namespace Urbe.AndroidHost;

public sealed partial class AndroidVaultStorage
{
    public async Task<IRestoreParent?> PickRestoreParentAsync()
    {
        var activity = MainActivity.Current ?? throw new InvalidOperationException("Activity indisponível.");
        var active = _tree;
        var parent = await activity.PickVaultFolderAsync(persist: false);
        if (parent is null) return null;
        // Only the local provider has the volume:relative/path IDs used to prove separation.
        static string LocalId(AndroidUri tree)
        {
            var id = DocumentsContract.GetTreeDocumentId(tree);
            if (tree.Authority != "com.android.externalstorage.documents" || string.IsNullOrEmpty(id) ||
                id.IndexOf(':') <= 0 || id.Contains('\\'))
                throw new IOException("Use pastas do armazenamento local para a restauração.");
            var path = id[(id.IndexOf(':') + 1)..];
            if (path.Length > 0) Segments(path);
            return id;
        }
        var source = active is null ? null : LocalId(active);
        var destination = LocalId(parent);
        if (source is not null && (destination.Equals(source, StringComparison.OrdinalIgnoreCase) ||
            destination.StartsWith(source.EndsWith(':') ? source : source + "/", StringComparison.OrdinalIgnoreCase)))
            throw new IOException("Escolha uma pasta fora do cofre atual.");
        return new RestoreParent(this, active, parent);
    }

    private sealed class RestoreParent(AndroidVaultStorage host, AndroidUri? active, AndroidUri parent) : IRestoreParent
    {
        public string Name { get; } = "Numa restaurado " + Guid.NewGuid().ToString("N")[..10];
        public INewVaultTree Create(CancellationToken token)
        {
            host._gate.Wait(token);
            try
            {
                if (host._tree != active) throw new IOException("O cofre mudou.");
                if (active is null && Children(parent, Root(parent)).Count != 0)
                    throw new IOException("Escolha uma pasta vazia fora do cofre original.");
                var root = CreateNew(parent, Root(parent), Name, DirectoryMime);
                if (Children(parent, root).Count != 0) throw new IOException("A pasta criada não está vazia.");
                return new NewTree(parent, root, host._gate);
            }
            catch { host._gate.Release(); throw; }
        }
    }

    private static AndroidUri CreateNew(AndroidUri tree, AndroidUri folder, string name, string mime)
    {
        var before = Children(tree, folder);
        if (before.Any(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new IOException("Já existe um item com este nome: " + name);
        var id = DocumentsContract.GetDocumentId(folder)!;
        var expected = id + (id.EndsWith(':') ? "" : "/") + name;
        var created = DocumentsContract.CreateDocument(Resolver, folder, mime, name);
        if (created is not null && mime != DirectoryMime && DocumentsContract.GetDocumentId(created) != expected)
        {
            // Some providers append an extension. Only rename our own new child, into a free slot.
            var actual = DocumentsContract.GetDocumentId(created);
            var after = Children(tree, folder);
            if (before.Any(x => x.DocumentId == actual) ||
                !after.Any(x => x.DocumentId == actual && x.Name.StartsWith(name + ".", StringComparison.Ordinal)) ||
                after.Any(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                throw new IOException("O provedor alterou o nome de " + name);
            created = DocumentsContract.RenameDocument(Resolver, DocumentUri(tree, actual!), name);
        }
        if (created is null || DocumentsContract.GetDocumentId(created) != expected ||
            !Children(tree, folder).Any(x => x.Name == name && x.DocumentId == expected))
            throw new IOException("O provedor não confirmou a criação de " + name);
        return DocumentUri(tree, expected);
    }

    private sealed class NewTree(AndroidUri tree, AndroidUri root, SemaphoreSlim gate) : INewVaultTree
    {
        // Writes use the parent grant. The database uses the future, independently picked tree URI.
        public string Identity { get; } = DocumentsContract.BuildTreeDocumentUri(tree.Authority,
            DocumentsContract.GetDocumentId(root))?.ToString() ?? throw new IOException("Pasta sem identidade.");
        private readonly Dictionary<string, AndroidUri> folders = new();
        private readonly Dictionary<string, AndroidUri> files = new();

        public void CreateFile(string relativePath, byte[] bytes)
        {
            var parts = Segments(relativePath);
            var folder = root;
            var path = "";
            foreach (var part in parts[..^1])
            {
                path += "/" + part;
                if (!folders.TryGetValue(path, out var sub))
                    folders.Add(path, sub = CreateNew(tree, folder, part, DirectoryMime));
                folder = sub;
            }
            var mime = global::Android.Webkit.MimeTypeMap.Singleton?.GetMimeTypeFromExtension(
                Path.GetExtension(relativePath).TrimStart('.').ToLowerInvariant()) ?? VaultFileKinds.Mime(relativePath);
            var file = CreateNew(tree, folder, parts[^1], mime);
            files.Add(relativePath, file);
            PutBytes(file, bytes);
        }

        public byte[] ReadFile(string relativePath) => ReadBytes(files[relativePath]);

        public void Finish()
        {
            if (!DocumentsContract.DeleteDocument(Resolver, files[DocumentTreeRestore.Pending]) ||
                FindChild(tree, root, DocumentTreeRestore.Pending) is not null)
                throw new IOException("Não foi possível confirmar a conclusão da restauração.");
        }

        public void Dispose() => gate.Release();
    }
}
