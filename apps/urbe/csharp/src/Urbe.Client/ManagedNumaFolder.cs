namespace Urbe.Client;

public interface IManagedNumaFolderHost : IUrbeVaultStorage
{
    Task<Urbe.Core.VaultSnapshot?> PickNewNumaFolderAsync(CancellationToken token, bool replaceRemembered = false);
    bool HasManagedNumaFolder { get; }
    Task<Urbe.Core.VaultSnapshot?> RestoreManagedNumaFolderAsync(CancellationToken token) => Task.FromResult<Urbe.Core.VaultSnapshot?>(null);
    Task<ManagedNumaContent> OpenAccountContentAsync(string? recordedSelection, string newFolderName, CancellationToken token);
}
public sealed record ManagedNumaContent(string Selection, IAccountFileStorage Storage);
public interface IAccountFileStorage : ISessionNoteStorage
{
    /// <summary>Opaque exact private selection for a fixed managed account tree;
    /// null for ordinary local or legacy private storage.</summary>
    string? ManagedContentSelection => null;
    Task VerifyContentAsync(CancellationToken token) => Task.CompletedTask;
    Task CreateMigrationFileAsync(string path, byte[] bytes, CancellationToken token) => throw new NotSupportedException("A pasta não aceita migração verificada.");
}

/// <summary>IDs supplied by the native document provider are opaque.</summary>
public static class ManagedNumaFolder
{
    public sealed record Entry(string Id, string Name, bool Directory);

    // Only the external-storage provider gives these display labels. The original
    // opaque IDs and witnesses still authorize every file operation.
    public static string DescribeExternalFolder(string documentId, params string[] descendants)
    {
        int split = documentId.IndexOf(':');
        if (split <= 0) return string.Join(" / ", new[] { "Pasta escolhida" }.Concat(descendants));
        var volume = documentId[..split];
        var root = volume.Equals("primary", StringComparison.OrdinalIgnoreCase) ? "Armazenamento interno" : "Armazenamento externo";
        var segments = documentId[(split + 1)..].Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Where(s => s is not ("." or "..") && !s.Any(char.IsControl));
        return string.Join(" / ", new[] { root }.Concat(segments).Concat(descendants));
    }
    public static Entry CreateFresh(Func<IReadOnlyList<Entry>> list, Func<string, string> create, string name)
    {
        var before = list().ToArray();
        if (before.Any(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new IOException("Já existe um item chamado " + name + ". Escolha outra pasta; nenhum arquivo será substituído.");
        var id = create(name);
        if (string.IsNullOrWhiteSpace(id) || before.Any(x => x.Id == id))
            throw new IOException("O provedor não confirmou uma pasta nova.");
        return Confirm(list(), id, name);
    }
    public static Entry Confirm(IReadOnlyList<Entry> entries, string id, string name)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new IOException("Identidade da pasta inválida.");
        var matches = entries.Where(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matches.Length != 1 || matches[0] is not { Directory: true } child ||
            child.Id != id || child.Name != name || entries.Count(x => x.Id == id) != 1)
            throw new IOException("A pasta não pôde ser confirmada. Nenhum arquivo será substituído.");
        return child;
    }
}
