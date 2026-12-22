using Urbe.Core;

namespace Urbe.Client;

/// <summary>The picker grants access to a parent, without switching the current vault.</summary>
public interface IRestoreTreeHost
{
    Task<IRestoreParent?> PickRestoreParentAsync();
}

public interface IRestoreParent
{
    string Name { get; }
    INewVaultTree Create(CancellationToken token);
}

/// <summary>A new, empty provider directory. No overwrite or recursive delete operation is exposed.</summary>
public interface INewVaultTree : IDisposable
{
    string Identity { get; }
    void CreateFile(string relativePath, byte[] bytes);
    byte[] ReadFile(string relativePath);
    void Finish();
}

public static class DocumentTreeRestore
{
    public const string Pending = "NUMA-RESTAURACAO-INCOMPLETA.txt";
    internal static void ValidateArchive(VaultArchiveImportResult archive)
    {
        static bool Matches(byte[]? bytes, string? hash) => bytes is null ? hash is null :
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).Equals(hash, StringComparison.OrdinalIgnoreCase);
        if (archive.Manifest is not { } manifest || archive.Verification is not { Ok: true } ||
            !Matches(archive.TypedDataSnapshot, manifest.TypedData?.Sha256) ||
            !Matches(archive.SemanticDeclarations, manifest.Semantics?.Sha256))
            throw new InvalidDataException("O backup está incompleto ou não confere com o manifesto.");
    }

    public static IReadOnlyList<string> Write(VaultArchiveImportResult archive, IRestoreParent parent,
        string? activeIdentity, Func<string, string> databaseFor, string? version, CancellationToken token,
        string? privateRoot = null)
    {
        token.ThrowIfCancellationRequested();
        ValidateArchive(archive);
        if (archive.Files.ContainsKey(Pending))
            throw new InvalidDataException("O backup contém um nome reservado para restauração Android.");
        var currentDb = activeIdentity is null ? null : databaseFor(activeIdentity);
        var root = currentDb is null ? privateRoot ?? throw new ArgumentNullException(nameof(privateRoot))
            : Path.GetDirectoryName(currentDb)!;
        var work = Path.Combine(root, ".restore-" + Guid.NewGuid().ToString("N"));
        var notes = Path.Combine(work, "notes");
        var db = Path.Combine(work, "db");
        try
        {
            // Prepare privately. This also checks companions and preserves unsupported formats.
            var report = VaultArchive.RestoreEmpty(archive, notes, db, version, new HashSet<string>());
            token.ThrowIfCancellationRequested();
            using var tree = parent.Create(token);
            var targetDb = databaseFor(tree.Identity);
            if (tree.Identity == activeIdentity || targetDb == currentDb || Directory.Exists(targetDb) || File.Exists(targetDb))
                throw new IOException("O destino já possui dados. Escolha outra pasta.");
            var marker = "Cópia incompleta. Restaure novamente em outra pasta."u8.ToArray();
            tree.CreateFile(Pending, marker);
            if (!marker.AsSpan().SequenceEqual(tree.ReadFile(Pending))) throw new IOException("Falha ao confirmar o início da cópia.");
            foreach (var file in Directory.EnumerateFiles(notes, "*", SearchOption.AllDirectories))
            {
                token.ThrowIfCancellationRequested();
                var path = Path.GetRelativePath(notes, file).Replace(Path.DirectorySeparatorChar, '/');
                var bytes = File.ReadAllBytes(file);
                tree.CreateFile(path, bytes);
                if (!bytes.AsSpan().SequenceEqual(tree.ReadFile(path)))
                    throw new IOException("A cópia não confere: " + path);
            }
            token.ThrowIfCancellationRequested();
            if (archive.TypedDataSnapshot is { } snapshot)
            {
                var stored = Directory.GetFiles(db).Single();
                if (!snapshot.AsSpan().SequenceEqual(File.ReadAllBytes(stored)))
                    throw new IOException("O banco restaurado não confere.");
                Directory.Move(db, targetDb);
            }
            // Commit point. An interruption leaves the marker and prevents opening a partial vault.
            tree.Finish();
            return report.Diagnostics;
        }
        finally
        {
            if (Directory.Exists(work)) Directory.Delete(work, recursive: true);
        }
    }
}
