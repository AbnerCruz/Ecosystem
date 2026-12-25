using Urbe.Core;
namespace Urbe.Client;
/// <summary>Same-account staged copy; caller freezes the original lease and editing.</summary>
public static class ManagedVaultMigration
{
    public static void EnsureContentPath(string path)
    {
        if (string.IsNullOrEmpty(path) || path.StartsWith('/') || path.Contains('\\') || path.Contains(':') ||
            path.Split('/').Any(s => s.Length == 0 || s is "." or "..") ||
            path.Equals(ImportTransaction.JournalPath, StringComparison.OrdinalIgnoreCase) ||
            path.Equals(".numa-installation.json", StringComparison.OrdinalIgnoreCase) ||
            path.Equals(PhysicalTableSnapshotPath.Directory, StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith(PhysicalTableSnapshotPath.Directory + "/", StringComparison.OrdinalIgnoreCase))
            throw new IOException("Arquivo reservado ou caminho inseguro durante a migração.");
    }
    public static async Task<string> CopyAndVerifyAsync(IAccountFileStorage source, IAccountFileStorage destination, CancellationToken token)
    {
        if (!source.IsConnected || !destination.IsConnected || source.AtlasVaultSessionKey == null ||
            destination.AtlasVaultSessionKey == null || source.AtlasVaultSessionKey == destination.AtlasVaultSessionKey)
            throw new IOException("Origem e destino da migração não foram confirmados.");
        var original = Inventory(await source.ReadAllFilesAsync(token), false);
        var existing = Inventory(await destination.ReadAllFilesAsync(token), true);
        foreach (var item in existing)
            if (!original.TryGetValue(item.Key, out var prior) || item.Value.Path != prior.Path ||
                !item.Value.Bytes.Span.SequenceEqual(prior.Bytes.Span))
                throw new IOException("O destino contém arquivos diferentes. A origem e a cópia foram preservadas.");
        var folders = (await source.ListFolderPathsAsync(token) ?? []).OrderBy(x => x.Count(c => c == '/')).ThenBy(x => x, StringComparer.Ordinal).ToArray();
        var existingFolders = await destination.ListFolderPathsAsync(token) ?? [];
        if (existingFolders.Any(x => !folders.Contains(x, StringComparer.Ordinal))) throw new IOException("O destino contém pastas que não pertencem à origem.");
        foreach (var folder in folders) { EnsureContentPath(folder); await destination.CreateDirectoryAsync(folder, token); }
        foreach (var item in original.Values)
        {
            token.ThrowIfCancellationRequested();
            if (!existing.ContainsKey(item.Path)) await destination.CreateMigrationFileAsync(item.Path, item.Bytes.ToArray(), token);
        }
        var revision = Revision(original, folders);
        await VerifyStillCurrentAsync(source, destination, revision, token);
        return revision;
    }
    public static async Task VerifyStillCurrentAsync(IAccountFileStorage source, IAccountFileStorage destination, string expectedRevision, CancellationToken token)
    {
        var original = Inventory(await source.ReadAllFilesAsync(token), false);
        var physical = Inventory(await destination.ReadAllFilesAsync(token), true);
        var sourceFolders = await source.ListFolderPathsAsync(token) ?? [];
        var physicalFolders = await destination.ListFolderPathsAsync(token) ?? [];
        if (Revision(original, sourceFolders) != expectedRevision || Revision(physical, physicalFolders) != expectedRevision)
            throw new IOException("Os arquivos mudaram antes de concluir a migração. A origem continua ativa.");
    }
    private static string Revision(Dictionary<string, VaultFile> files, IReadOnlyList<string> folders) =>
        ImportTransaction.Revision(files.Values) + "\n" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(folders.OrderBy(x => x, StringComparer.Ordinal)))));
    private static Dictionary<string, VaultFile> Inventory(IReadOnlyList<VaultFile> files, bool destination)
    {
        var result = new Dictionary<string, VaultFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            if (destination && file.Path.StartsWith(PhysicalTableSnapshotPath.Directory + "/", StringComparison.Ordinal))
            { PhysicalTableSnapshotPath.Validate(file.Path); continue; }
            EnsureContentPath(file.Path);
            if (!result.TryAdd(file.Path, file)) throw new IOException("Nomes de arquivos ambíguos no cofre.");
        }
        return result;
    }
}
