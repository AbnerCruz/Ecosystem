using System.Collections.ObjectModel;
using System.IO.Compression;
using System.Text;
using Urbe.Core.Data.Typed;

namespace Urbe.Core;

public sealed class VaultArchiveExportOptions
{
    public string? AppVersion { get; init; }
    public string? VaultName { get; init; }
    public int? VaultFormatVersion { get; init; }
    public DateTimeOffset Now { get; init; } = DateTimeOffset.UtcNow;
    public VaultExportState? State { get; init; }

    /// <summary>Consistent typed-data snapshot from memory (<see cref="FileTypedDataStore.ConsistentSnapshot"/>). Not the live file.</summary>
    public byte[]? TypedDataSnapshot { get; init; }

    /// <summary>Semantic declarations carried with the vault. Format <see cref="VaultArchive.SemanticFormat"/> unless <see cref="SemanticFormat"/> says otherwise.</summary>
    public byte[]? SemanticDeclarations { get; init; }

    public string? SemanticFormat { get; init; }
}

public sealed class VaultArchiveExportResult
{
    private readonly byte[] _bytes;

    internal VaultArchiveExportResult(
        byte[] bytes,
        VaultExportManifest manifest,
        IReadOnlyList<VaultFile> files)
    {
        _bytes = (byte[])bytes.Clone();
        Manifest = manifest;
        Files = files;
    }

    public ReadOnlyMemory<byte> Bytes => _bytes;
    public VaultExportManifest Manifest { get; }
    public IReadOnlyList<VaultFile> Files { get; }
}

public sealed class VaultArchiveImportResult
{
    internal VaultArchiveImportResult(
        IReadOnlyDictionary<string, VaultFile> files,
        VaultExportManifestState manifestState,
        VaultExportManifest? manifest,
        VaultExportVerification? verification,
        string? rootPrefix,
        byte[]? typedDataSnapshot = null,
        byte[]? semanticDeclarations = null)
    {
        Files = files;
        ManifestState = manifestState;
        Manifest = manifest;
        Verification = verification;
        RootPrefix = rootPrefix;
        TypedDataSnapshot = typedDataSnapshot;
        SemanticDeclarations = semanticDeclarations;
    }

    public IReadOnlyDictionary<string, VaultFile> Files { get; }
    public VaultExportManifestState ManifestState { get; }
    public VaultExportManifest? Manifest { get; }
    public VaultExportVerification? Verification { get; }
    public string? RootPrefix { get; }
    public byte[]? TypedDataSnapshot { get; }
    public byte[]? SemanticDeclarations { get; }
    public bool IsUrbeExport => ManifestState == VaultExportManifestState.Current;
}

public sealed class VaultRestoreReport
{
    internal VaultRestoreReport(IReadOnlyList<string> diagnostics, string? semanticPath)
    {
        Diagnostics = diagnostics;
        SemanticPath = semanticPath;
    }

    public IReadOnlyList<string> Diagnostics { get; }
    public string? SemanticPath { get; }
}

public static class VaultArchive
{
    public const string LegacyJournalPath = ".urbe/journal.json";
    public const string CurrentJournalPath = ".urbe/journal.v2.json";
    public const string TypedDataEntry = "urbe-typed-data.snapshot.json";
    public const string SemanticEntry = "urbe-semantic-declarations.json";
    public const string SemanticFormat = "urbe.semantics/1";

    public static VaultArchiveExportResult Export(
        IEnumerable<VaultFile> source,
        VaultArchiveExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        options ??= new VaultArchiveExportOptions();

        var normalized = new Dictionary<string, VaultFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in source)
        {
            ArgumentNullException.ThrowIfNull(file);
            var path = NormalizeArchivePath(file.Path);

            if (string.Equals(path, VaultExportManifest.FileName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(path, TypedDataEntry, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(path, SemanticEntry, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(
                    "O nome " + path +
                    " é reservado para o pacote de export.");

            if (IsJournal(path))
                continue;

            if (!normalized.TryAdd(path, new VaultFile(path, file.Bytes.ToArray())))
                throw new InvalidDataException("Caminho duplicado no vault: " + path);
        }

        var exportedFiles = normalized.Values
            .OrderBy(file => file.Path, StringComparer.Ordinal)
            .ToArray();

        VaultExportCompanion? typedCompanion = null;
        if (options.TypedDataSnapshot is { Length: > 0 } snapshot)
            typedCompanion = new VaultExportCompanion(
                TypedDataEntry,
                VaultExportManifestCodec.Sha256(snapshot),
                FileTypedDataStore.SnapshotFormat);
        VaultExportCompanion? semanticCompanion = null;
        if (options.SemanticDeclarations is { Length: > 0 } declarations)
            semanticCompanion = new VaultExportCompanion(
                SemanticEntry,
                VaultExportManifestCodec.Sha256(declarations),
                string.IsNullOrWhiteSpace(options.SemanticFormat) ? SemanticFormat : options.SemanticFormat);

        var manifest = VaultExportManifestCodec.Build(
            exportedFiles,
            options.AppVersion,
            options.Now,
            options.VaultName,
            options.VaultFormatVersion,
            options.State,
            typedCompanion,
            semanticCompanion);

        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var file in exportedFiles)
            {
                var entry = zip.CreateEntry(file.Path, CompressionLevel.Optimal);
                using var stream = entry.Open();
                stream.Write(file.Bytes.Span);
            }

            var manifestEntry = zip.CreateEntry(
                VaultExportManifest.FileName,
                CompressionLevel.Optimal);
            var manifestBytes = VaultExportManifestCodec.Serialize(manifest);
            using (var manifestStream = manifestEntry.Open())
                manifestStream.Write(manifestBytes);

            WriteCompanion(zip, manifest.TypedData, options.TypedDataSnapshot);
            WriteCompanion(zip, manifest.Semantics, options.SemanticDeclarations);
        }

        return new VaultArchiveExportResult(
            output.ToArray(),
            manifest,
            Array.AsReadOnly(exportedFiles));
    }

    public static VaultArchiveImportResult Import(ReadOnlyMemory<byte> bytes, ImportLimits? limits = null)
    {
        limits ??= new ImportLimits();
        if (bytes.Length > limits.TotalBytes) throw new InvalidDataException("ZIP excede o limite seguro.");
        if (bytes.Length == 0)
            throw new InvalidDataException("ZIP vazio.");

        using var input = new MemoryStream(bytes.ToArray(), writable: false);
        using var zip = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: false);

        var entries = zip.Entries
            .Where(entry => !string.IsNullOrEmpty(entry.Name))
            .ToArray();

        if (entries.Length > limits.FileCount || entries.Sum(e => e.Length) > limits.TotalBytes || entries.Any(e => e.Length > limits.FileBytes))
            throw new InvalidDataException("ZIP excede o limite seguro de importação.");

        var rawNames = entries
            .Select(entry => NormalizeZipEntryName(entry.FullName))
            .ToArray();

        // Valide o caminho bruto antes de remover um possível diretório-raiz.
        // Caso contrário "../evil.md" poderia ser confundido com um ZIP
        // embrulhado na pasta ".." e escapar da proteção de traversal.
        foreach (var rawName in rawNames)
            _ = NormalizeArchivePath(rawName);

        // Finder adds a sibling directory outside a wrapped vault. An exported
        // vault may also own files under this name, so defer filtering to its manifest.
        static bool IsMacMetadata(string path) =>
            path.StartsWith("__MACOSX/", StringComparison.Ordinal) &&
            Path.GetFileName(path).StartsWith("._", StringComparison.Ordinal);
        var rootPrefix = DetectRootPrefix(rawNames.Where(name => !IsMacMetadata(name)).ToArray());
        var files = new Dictionary<string, VaultFile>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < entries.Length; i++)
        {
            var rawName = rawNames[i];
            if (rootPrefix is not null && IsMacMetadata(rawName)) continue;
            var relative = rootPrefix is not null &&
                           rawName.StartsWith(rootPrefix, StringComparison.Ordinal)
                ? rawName[rootPrefix.Length..]
                : rawName;

            var path = NormalizeArchivePath(relative);
            using var stream = entries[i].Open();
            using var buffer = new MemoryStream();
            var chunk = new byte[64 * 1024];
            int read;
            while ((read = stream.Read(chunk)) != 0)
            {
                if (buffer.Length + read > limits.FileBytes || buffer.Length + read > entries[i].Length)
                    throw new InvalidDataException("ZIP expandido excede o tamanho declarado ou o limite seguro.");
                buffer.Write(chunk, 0, read);
            }

            if (!files.TryAdd(path, new VaultFile(path, buffer.ToArray())))
                throw new InvalidDataException(
                    "ZIP contém caminho duplicado após normalização: " + path);
        }

        void RemoveUnlistedMetadata(VaultExportManifest? manifest)
        {
            var listed = manifest?.Files.Select(file => file.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var path in files.Keys.Where(IsMacMetadata).ToArray())
                if (listed?.Contains(path) != true) files.Remove(path);
        }

        if (!files.TryGetValue(VaultExportManifest.FileName, out var manifestFile))
        {
            RemoveUnlistedMetadata(null);
            return new VaultArchiveImportResult(
                new ReadOnlyDictionary<string, VaultFile>(files),
                VaultExportManifestState.Absent,
                null,
                null,
                rootPrefix);
        }

        var parse = VaultExportManifestCodec.Parse(manifestFile.Bytes);
        RemoveUnlistedMetadata(parse.Manifest);
        if (parse.State == VaultExportManifestState.Corrupt)
        {
            // Um arquivo com este nome que não é manifesto válido não ganha autoridade.
            return new VaultArchiveImportResult(
                new ReadOnlyDictionary<string, VaultFile>(files),
                VaultExportManifestState.Corrupt,
                null,
                null,
                rootPrefix);
        }

        if (parse.State == VaultExportManifestState.Future)
            throw new InvalidDataException(
                "Export de versão mais nova: formatVersion=" +
                (parse.DetectedFormatVersion?.ToString(
                    System.Globalization.CultureInfo.InvariantCulture) ?? "?") +
                ".");

        var manifest = parse.Manifest!;
        foreach (var listed in manifest.Files)
        {
            var normalizedPath = NormalizeArchivePath(listed.Path);
            if (!string.Equals(normalizedPath, listed.Path, StringComparison.Ordinal))
                throw new InvalidDataException(
                    "Manifesto contém caminho não canônico: " + listed.Path);
        }

        files.Remove(VaultExportManifest.FileName);
        var typed = TakeCompanion(files, manifest.TypedData, TypedDataEntry);
        var semantics = TakeCompanion(files, manifest.Semantics, SemanticEntry);
        var verification = VaultExportManifestCodec.Verify(
            manifest,
            files.Values);

        return new VaultArchiveImportResult(
            new ReadOnlyDictionary<string, VaultFile>(files),
            VaultExportManifestState.Current,
            manifest,
            verification,
            rootPrefix,
            typed,
            semantics);
    }

    /// <summary>
    /// Writes an empty vault and, beside it, the typed-data snapshot. Notes and declarations come back.
    /// A missing plugin, a future feature or an unreadable snapshot is listed and the bytes are kept.
    /// </summary>
    public static VaultRestoreReport RestoreEmpty(
        VaultArchiveImportResult imported,
        string emptyVaultDirectory,
        string typedDataDirectory,
        string? installedVersion = null,
        IReadOnlySet<string>? installedPlugins = null)
    {
        ArgumentNullException.ThrowIfNull(imported);
        if (imported.ManifestState != VaultExportManifestState.Current || imported.Manifest is null)
            throw new InvalidDataException("Só um export desta versão restaura para um vault vazio.");
        if (imported.Verification is not { Ok: true })
            throw new InvalidDataException("O backup não confere com seu manifesto.");

        var vault = FreshDestination(emptyVaultDirectory);
        var typed = imported.TypedDataSnapshot is null ? null : FreshDestination(typedDataDirectory);
        if (typed is not null && (ContainsPath(vault, typed) || ContainsPath(typed, vault)))
            throw new InvalidDataException("O banco e o vault precisam de pastas separadas.");
        var stage = vault + ".restore-" + Guid.NewGuid().ToString("N");
        var dbStage = typed + ".restore-" + Guid.NewGuid().ToString("N");
        try
        {
            var report = WriteStaged(imported, stage, dbStage, installedVersion, installedPlugins);
            if (typed is not null) Publish(dbStage, typed);
            try { Publish(stage, vault); }
            catch
            {
                // A concurrent writer may have opened this directory. Keep its bytes outside staging.
                if (typed is not null) Directory.Move(typed, typed + ".recovery-" + Guid.NewGuid().ToString("N"));
                throw;
            }
            return new VaultRestoreReport(report.Diagnostics, report.SemanticPath is null ? null :
                Path.Combine(vault, Path.GetRelativePath(stage, report.SemanticPath)));
        }
        finally
        {
            if (Directory.Exists(stage)) Directory.Delete(stage, true);
            if (typed is not null && Directory.Exists(dbStage)) Directory.Delete(dbStage, true);
        }
    }

    private static string FreshDestination(string path)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (File.Exists(full) || Directory.Exists(full) &&
            (new DirectoryInfo(full).LinkTarget is not null || Directory.EnumerateFileSystemEntries(full).Any()))
            throw new InvalidDataException("A restauração pede uma pasta nova ou vazia: " + full);
        return full;
    }

    private static bool ContainsPath(string parent, string child) =>
        (child + Path.DirectorySeparatorChar).StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static void Publish(string stage, string destination)
    {
        if (Directory.Exists(destination)) Directory.Delete(destination, recursive: false);
        Directory.Move(stage, destination);
    }

    private static VaultRestoreReport WriteStaged(VaultArchiveImportResult imported, string emptyVaultDirectory,
        string typedDataDirectory, string? installedVersion, IReadOnlySet<string>? installedPlugins)
    {
        var manifest = imported.Manifest!;
        var diagnostics = new List<string>();
        diagnostics.AddRange(VaultCompatibility.Diagnose(imported.Files, installedVersion));
        if (manifest.State.Plugins is not null && installedPlugins is not null)
        {
            foreach (var key in manifest.State.Plugins.Keys.OrderBy(key => key, StringComparer.Ordinal))
            {
                if (!installedPlugins.Contains(key))
                    diagnostics.Add("Plugin ausente no destino: " + key + ". O registro permanece no pacote.");
            }
        }

        Directory.CreateDirectory(emptyVaultDirectory);
        foreach (var file in imported.Files.Values)
        {
            var dest = Path.Combine(emptyVaultDirectory, file.Path.Replace('/', Path.DirectorySeparatorChar));
            var parent = Path.GetDirectoryName(dest);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            using var output = new FileStream(dest, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            output.Write(file.Bytes.Span);
        }

        string? semanticPath = null;
        if (imported.SemanticDeclarations is { } declarations && manifest.Semantics is { } semantic)
        {
            var understood = string.Equals(semantic.Format, SemanticFormat, StringComparison.Ordinal);
            var name = understood ? "semantic-declarations.json" : "semantic-declarations.preserved";
            if (!understood)
                diagnostics.Add("Declarações semânticas em formato " + semantic.Format + " não são compreendidas por esta versão. O arquivo foi guardado e não foi aplicado.");
            else if (!HashEquals(declarations, semantic.Sha256))
                diagnostics.Add("Declarações semânticas não conferem com o manifesto. A cópia foi guardada e não foi aplicada.");
            if (!understood || !HashEquals(declarations, semantic.Sha256))
                name = "semantic-declarations.preserved";
            if (imported.Files.ContainsKey(".urbe/" + name))
                throw new InvalidDataException("Declarações em conflito com arquivo do vault: " + name);
            semanticPath = Path.Combine(emptyVaultDirectory, ".urbe", name);
            Directory.CreateDirectory(Path.GetDirectoryName(semanticPath)!);
            using var output = new FileStream(semanticPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            output.Write(declarations);
        }
        else if (manifest.Semantics is not null)
            diagnostics.Add("O manifesto anuncia declarações semânticas que não vieram no pacote.");

        if (imported.TypedDataSnapshot is { } snapshot && manifest.TypedData is { } typed)
        {
            var hashOk = HashEquals(snapshot, typed.Sha256);
            var formatOk = string.Equals(typed.Format, FileTypedDataStore.SnapshotFormat, StringComparison.Ordinal);
            if (!formatOk)
                diagnostics.Add("Banco tipado em formato " + typed.Format + " não é compreendido por esta versão. A cópia foi guardada e os dados locais não foram substituídos.");
            else if (!hashOk)
                diagnostics.Add("Banco tipado não confere com o manifesto. A cópia foi guardada e não foi aplicada.");
            if (!formatOk || !hashOk)
                PreserveTyped(typedDataDirectory, snapshot);
            else
            {
                try { FileTypedDataStore.RestoreSnapshot(snapshot, typedDataDirectory); }
                catch (DataStoreException ex) when (ex.Code == DataErrorCode.Corrupt)
                {
                    diagnostics.Add("Banco tipado ilegível (" + ex.Message + "). A cópia foi guardada e nenhum dado anterior foi apagado.");
                    PreserveTyped(typedDataDirectory, snapshot);
                }
            }
        }
        else if (manifest.TypedData is not null)
            diagnostics.Add("O manifesto anuncia o banco tipado e ele não veio no pacote.");

        return new VaultRestoreReport(diagnostics, semanticPath);
    }

    private static void WriteCompanion(ZipArchive zip, VaultExportCompanion? companion, byte[]? bytes)
    {
        if (companion is null || bytes is null) return;
        var entry = zip.CreateEntry(companion.Path, CompressionLevel.Optimal);
        using var stream = entry.Open();
        stream.Write(bytes);
    }

    private static byte[]? TakeCompanion(Dictionary<string, VaultFile> files, VaultExportCompanion? companion, string expectedPath)
    {
        if (companion is null) return null;
        if (companion.Path != expectedPath)
            throw new InvalidDataException("Caminho inesperado para o acompanhante: " + companion.Path);
        if (!files.TryGetValue(companion.Path, out var file)) return null;
        files.Remove(companion.Path);
        return file.Bytes.ToArray();
    }

    private static bool HashEquals(byte[] bytes, string expected) =>
        string.Equals(VaultExportManifestCodec.Sha256(bytes), expected, StringComparison.OrdinalIgnoreCase);

    private static void PreserveTyped(string directory, byte[] snapshot)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllBytes(Path.Combine(directory, "typed-data.preserved"), snapshot);
    }

    private static string? DetectRootPrefix(IReadOnlyList<string> rawNames)
    {
        var candidates = rawNames
            .Where(name =>
            {
                var segments = name.Split('/');
                var baseName = segments[^1];
                return baseName.Length > 0 && baseName[0] != '.';
            })
            .Select(name => name.Split('/'))
            .ToArray();

        if (candidates.Length == 0 ||
            candidates.Any(parts => parts.Length <= 1))
            return null;

        var root = candidates[0][0];
        // Diretórios de sistema/ocultos pertencem ao vault; nunca são apenas
        // uma embalagem descartável do ZIP (ex.: ".urbe/").
        if (root.Length == 0 || root == "__MACOSX" ||
            root[0] == '.' ||
            candidates.Any(parts =>
                !string.Equals(parts[0], root, StringComparison.Ordinal)))
            return null;

        return root + "/";
    }

    private static string NormalizeZipEntryName(string path)
    {
        var normalized = path.Replace('\\', '/');
        while (normalized.StartsWith("./", StringComparison.Ordinal))
            normalized = normalized[2..];
        return normalized;
    }

    internal static string NormalizeArchivePath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        var normalized = path.Replace('\\', '/');
        if (normalized.Length == 0 ||
            normalized[0] == '/' ||
            normalized.EndsWith("/", StringComparison.Ordinal))
            throw new InvalidDataException("Caminho inválido no ZIP: " + path);

        var segments = normalized.Split('/');
        if (segments.Any(segment =>
                segment.Length == 0 ||
                segment is "." or ".."))
            throw new InvalidDataException("Caminho inválido no ZIP: " + path);

        if (segments[0].Length == 2 &&
            char.IsLetter(segments[0][0]) &&
            segments[0][1] == ':')
            throw new InvalidDataException("Caminho absoluto inválido no ZIP: " + path);

        return string.Join('/', segments);
    }

    private static bool IsJournal(string path) =>
        string.Equals(path, LegacyJournalPath, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(path, CurrentJournalPath, StringComparison.OrdinalIgnoreCase);
}
