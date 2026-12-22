using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json;
using Lunet.Core.Rights;

namespace Lunet.Core;

/// <summary>Arquivo versionado da biblioteca, preservando a localização original dentro do jogo.</summary>
public sealed record LibraryAssetFile(string Path, string Sha256, long Length);

/// <summary>Export rendered from a specific source revision, prepared before committing the library version.</summary>
public sealed record LibraryAssetRender(string SourceSha256, string Path, byte[] Bytes);

/// <summary>
/// Manifesto imutável de uma versão; importação em jogos é sempre uma cópia, nunca um link global.
/// Additive LUN-R13 fields (<see cref="LicenseId"/>, <see cref="LicenseTerms"/>, <see cref="ValidUntilUtc"/>)
/// are optional so legacy <c>.lunet/asset-forks/*.json</c> receipts without them still deserialize.
/// </summary>
public sealed record LibraryAssetVersion(
    string Id, int Version, string Title, ProjectAssetKind Kind, string Author, string License,
    string Attribution, string[] Tags, LibraryAssetFile[] Files, DateTime CreatedUtc)
{
    public string? PrimaryPath { get; init; }
    public int? BasedOnVersion { get; init; }

    /// <summary>Canonical SPDX / LicenseRef id when known; null on pre-R13 receipts.</summary>
    public string? LicenseId { get; init; }

    /// <summary>Optional structured terms snapshot; null on pre-R13 receipts (resolve via <see cref="LicenseVocabulary"/>).</summary>
    public StructuredLicense? LicenseTerms { get; init; }

    /// <summary>Optional absolute expiry for catalog publication evaluation.</summary>
    public DateTime? ValidUntilUtc { get; init; }
}

/// <summary>
/// Biblioteca local e versionada de assets do usuário. Não faz rede nem altera um projeto ao publicar.
/// Um projeto importador recebe cópias verificadas e nunca será afetado por revisões posteriores da Library.
/// </summary>
public sealed class ReusableAssetLibrary
{
    private readonly string _root;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public ReusableAssetLibrary(string root)
    {
        _root = Path.GetFullPath(root);
    }

    public IReadOnlyList<LibraryAssetVersion> List()
    {
        if (!Directory.Exists(_root)) return [];
        return Directory.EnumerateDirectories(_root)
            .SelectMany(id => Directory.EnumerateDirectories(id, "v*"))
            .Where(dir => File.Exists(Path.Combine(dir, "asset.json")))
            .Select(dir => ReadManifest(dir))
            .OrderBy(v => v.Title, StringComparer.OrdinalIgnoreCase)
            .ThenByDescending(v => v.Version).ToArray();
    }

    /// <summary>Busca offline por título, tipo, autoria, licença, atribuição e tags; termos combinados.</summary>
    public IReadOnlyList<LibraryAssetVersion> Search(string? query)
    {
        var entries = List();
        if (string.IsNullOrWhiteSpace(query)) return entries;
        var terms = NormalizeSearch(query).Split((char[]?)null,
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return entries.Where(asset =>
        {
            var searchable = NormalizeSearch(string.Join(" ", new[] { asset.Title, asset.Kind.ToString(),
                asset.Author, asset.License, asset.Attribution }.Concat(asset.Tags).Concat(asset.Files.Select(file => file.Path))));
            return terms.All(term => searchable.Contains(term, StringComparison.Ordinal));
        }).ToArray();
    }

    // Keep the original metadata untouched; normalize only the search index and query.
    // This also matches canonically decomposed Unicode typed by some mobile keyboards.
    private static string NormalizeSearch(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var result = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
                result.Append(char.ToLowerInvariant(character));
        return result.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>The stored PNG of a version to show as its picture (the primary file when it is one, else the first PNG), or null.</summary>
    public string? PreviewFile(LibraryAssetVersion asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ValidateId(asset.Id);
        var png = asset.PrimaryPath is { } primary && primary.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? primary
            : asset.Files.Select(f => f.Path).FirstOrDefault(f => f.EndsWith(".png", StringComparison.OrdinalIgnoreCase));
        if (png is null) return null;
        var file = FilePath(Path.Combine(VersionDirectory(asset.Id, asset.Version), "files"), png);
        return File.Exists(file) ? file : null;
    }

    public LibraryAssetVersion Find(string id, int version)
    {
        ValidateId(id);
        if (version < 1) throw new ArgumentOutOfRangeException(nameof(version));
        var dir = VersionDirectory(id, version);
        if (!File.Exists(Path.Combine(dir, "asset.json")))
            throw new FileNotFoundException("Versão do asset não encontrada.");
        return ReadManifest(dir);
    }

    public LibraryAssetVersion Publish(LunetProject project, string primaryPath, string title,
        string author, string license, string attribution = "", IEnumerable<string>? tags = null,
        string? existingAssetId = null, LibraryAssetRender? render = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        return PublishFromFiles(project.Directory, project.ListFiles(), primaryPath,
            title, author, license, attribution, tags, existingAssetId, render);
    }

    /// <summary>Publishes editable Studio drafts without requiring a game project.</summary>
    public LibraryAssetVersion PublishWorkspace(string workspaceRoot, string primaryPath, string title,
        string author, string license, string attribution = "", IEnumerable<string>? tags = null,
        string? existingAssetId = null, LibraryAssetRender? render = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceRoot);
        string root = Path.GetFullPath(workspaceRoot);
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException("Workspace do Studio não encontrado.");
        if (File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("O Studio não publica através de links.");
        foreach (var directory in new[] { "Assets", "Content" }) EnsureNoLinks(root, directory);
        var files = new[] { "Assets", "Content" }.Select(folder => Path.Combine(root, folder)).Where(Directory.Exists)
            .SelectMany(folder => Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            .Select(p => Path.GetRelativePath(root, p).Replace('\\', '/')).ToArray();
        foreach (var path in files)
        {
            ValidatePath(path);
            EnsureNoLinks(root, path);
        }
        return PublishFromFiles(root, files, primaryPath,
            title, author, license, attribution, tags, existingAssetId, render);
    }

    private LibraryAssetVersion PublishFromFiles(string sourceRoot, IReadOnlyList<string> sourceFiles,
        string primaryPath, string title, string author, string license,
        string attribution, IEnumerable<string>? tags, string? existingAssetId, LibraryAssetRender? render)
    {
        ValidatePath(primaryPath);
        if (render is not null)
        {
            string? expected = primaryPath.EndsWith(".sprite.json", StringComparison.OrdinalIgnoreCase)
                ? primaryPath[..^".sprite.json".Length] + ".png"
                : primaryPath.EndsWith(".song.json", StringComparison.OrdinalIgnoreCase) ||
                  primaryPath.EndsWith(".sfx.json", StringComparison.OrdinalIgnoreCase)
                    ? primaryPath[..primaryPath.LastIndexOf('.', primaryPath.Length - 6)] + ".wav" : null;
            if (render.Path != expected || render.Bytes.Length == 0)
                throw new ArgumentException("Derivado não corresponde à fonte.", nameof(render));
            sourceFiles = [.. sourceFiles, render.Path];
        }
        var asset = ProjectAssetCatalog.Build(sourceFiles)
            .SingleOrDefault(a => string.Equals(a.Path, primaryPath, StringComparison.Ordinal));
        if (asset is null) throw new ArgumentException("Selecione um asset real de Assets/ ou Content/.", nameof(primaryPath));

        var paths = CollectFiles(sourceRoot, sourceFiles, asset);

        var id = existingAssetId ?? Guid.NewGuid().ToString("D");
        ValidateId(id);
        // Validate before reading existing versions: List() must never traverse an asset-ID symlink.
        if (Directory.Exists(_root)) EnsureNoLinks(_root, id);
        int version = 1;
        if (existingAssetId is not null)
        {
            var versions = List().Where(a => a.Id == id).ToArray();
            if (versions.Length == 0) throw new InvalidOperationException("Asset de origem não encontrado.");
            if (versions[0].Kind != asset.Kind)
                throw new InvalidOperationException("Uma revisão não pode mudar o tipo original do asset.");
            version = versions.Max(a => a.Version) + 1;
        }

        var safeTags = (tags ?? []).Select(t => Bounded(t, 60, "Tag", true))
            .Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (safeTags.Length > 30) throw new ArgumentException("Até 30 tags por asset.");
        string boundedLicense = Bounded(license, 120, "Licença");
        var resolvedLicense = LicenseVocabulary.Resolve(boundedLicense);
        var manifest = new LibraryAssetVersion(id, version,
            Bounded(title, 160, "Título"), asset.Kind,
            Bounded(author, 120, "Autor", true), boundedLicense,
            Bounded(attribution, 500, "Atribuição", true), safeTags, [], DateTime.UtcNow)
        {
            PrimaryPath = primaryPath,
            BasedOnVersion = version > 1 ? version - 1 : null,
            LicenseId = resolvedLicense.LicenseId,
            LicenseTerms = resolvedLicense,
            ValidUntilUtc = null,
        };

        // A pre-existing library ID directory may be a symlink to an unrelated location.
        // Never publish a revision through such a link.
        if (Directory.Exists(_root)) EnsureNoLinks(_root, id);
        var parent = Path.Combine(_root, id);
        Directory.CreateDirectory(parent);
        var target = VersionDirectory(id, version);
        if (Directory.Exists(target)) throw new IOException("Esta versão do asset já existe.");
        var staging = Path.Combine(parent, ".staging-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            var files = new List<LibraryAssetFile>();
            foreach (var path in paths)
            {
                ValidatePath(path);
                var copy = FilePath(Path.Combine(staging, "files"), path);
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                string after;
                if (render is not null && path == render.Path)
                {
                    File.WriteAllBytes(copy, render.Bytes);
                    after = HashFile(copy);
                }
                else
                {
                    var original = FilePath(sourceRoot, path);
                    EnsureNoLinks(sourceRoot, path);
                    if (!File.Exists(original)) throw new FileNotFoundException("Arquivo de origem não encontrado.", path);
                    var before = HashFile(original);
                    if (render is not null && path == primaryPath && before != render.SourceSha256)
                        throw new IOException("A fonte mudou depois de gerar o derivado. Gere e publique novamente.");
                    File.Copy(original, copy, overwrite: false);
                    after = HashFile(copy);
                    if (before != after || HashFile(original) != before)
                        throw new IOException("O asset foi alterado durante a publicação; tente novamente.");
                }
                files.Add(new LibraryAssetFile(path, after, new FileInfo(copy).Length));
            }
            if (render is not null && HashFile(FilePath(sourceRoot, primaryPath)) != render.SourceSha256)
                throw new IOException("A fonte mudou antes de publicar a revisão.");
            manifest = manifest with { Files = files.ToArray() };
            File.WriteAllText(Path.Combine(staging, "asset.json"), JsonSerializer.Serialize(manifest, JsonOptions));
            Directory.Move(staging, target);
            return manifest;
        }
        finally
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        }
    }

    private static IReadOnlyList<string> CollectFiles(string root, IReadOnlyList<string> files, ProjectAsset primary)
    {
        var available = files.ToHashSet(StringComparer.Ordinal);
        var paths = new List<string>();
        var included = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string path, bool required = true)
        {
            ValidatePath(path);
            if (!available.Contains(path))
            {
                if (required) throw new FileNotFoundException("Dependência não encontrada: " + path, path);
                return;
            }
            if (included.Add(path)) paths.Add(path);
        }
        JsonDocument Read(string path)
        {
            EnsureNoLinks(root, path);
            try { return JsonDocument.Parse(File.ReadAllText(FilePath(root, path))); }
            catch (JsonException ex) { throw new InvalidDataException("JSON inválido: " + path, ex); }
        }

        Add(primary.Path);
        if (primary.PreviewPath is { } preview) Add(preview);
        for (int i = 0; i < paths.Count; i++)
        {
            string path = paths[i];
            if (path.EndsWith(".sprite.json", StringComparison.OrdinalIgnoreCase))
            {
                Add(path[..^".sprite.json".Length] + ".png", required: false);
                Add(path[..^".sprite.json".Length] + ".sprite-clips.json", required: false);
            }
            else if (path.EndsWith(".tilemap.json", StringComparison.OrdinalIgnoreCase))
            {
                using var map = Read(path);
                if (!map.RootElement.TryGetProperty("texture", out var texture) || texture.ValueKind != JsonValueKind.String)
                    throw new InvalidDataException("O mapa precisa declarar o caminho do tileset.");
                var atlas = "Content/" + texture.GetString();
                Add(atlas);
                if (atlas.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                    Add(atlas[..^4] + ".sprite.json", required: false);
            }
            else if (path.EndsWith(".song.json", StringComparison.OrdinalIgnoreCase) ||
                     path.EndsWith(".sfx.json", StringComparison.OrdinalIgnoreCase))
            {
                Add(path[..path.LastIndexOf('.', path.Length - 6)] + ".wav", required: false);
            }
            else if (path.EndsWith(ProjectAssetCatalog.ModuleExtension, StringComparison.OrdinalIgnoreCase))
            {
                using var module = Read(path);
                if (module.RootElement.ValueKind != JsonValueKind.Object || !module.RootElement.TryGetProperty("parts", out var parts) ||
                    parts.ValueKind != JsonValueKind.Array)
                    throw new InvalidDataException("Montagem sem lista de peças.");
                foreach (var part in parts.EnumerateArray())
                {
                    if (part.ValueKind != JsonValueKind.Object || !part.TryGetProperty("source", out var source) ||
                        source.ValueKind != JsonValueKind.String || !source.GetString()!.EndsWith(".sprite.json", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Peça sem sprite de origem.");
                    Add("Content/" + source.GetString());
                }
            }
            else if (path.EndsWith(ProjectAssetCatalog.InterfaceExtension, StringComparison.OrdinalIgnoreCase))
            {
                using var layout = Read(path);
                if (layout.RootElement.ValueKind != JsonValueKind.Object || !layout.RootElement.TryGetProperty("root", out var tree))
                    throw new InvalidDataException("Interface sem raiz.");
                var pending = new Stack<JsonElement>();
                pending.Push(tree);
                while (pending.TryPop(out var node))
                {
                    if (node.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Elemento de interface inválido.");
                    foreach (string property in new[] { "texture", "font" })
                    {
                        if (!node.TryGetProperty(property, out var value) || value.ValueKind == JsonValueKind.Null) continue;
                        if (value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
                            throw new InvalidDataException("Referência de interface inválida.");
                        Add("Content/" + value.GetString());
                    }
                    if (!node.TryGetProperty("children", out var children)) continue;
                    if (children.ValueKind != JsonValueKind.Array) throw new InvalidDataException("Filhos da interface inválidos.");
                    foreach (var child in children.EnumerateArray()) pending.Push(child);
                }
            }
            else if (path.EndsWith(ProjectAssetCatalog.AtlasPackingExtension, StringComparison.OrdinalIgnoreCase))
            {
                using var atlas = Read(path);
                var definition = atlas.RootElement;
                if (definition.ValueKind != JsonValueKind.Object || !definition.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array)
                    throw new InvalidDataException("Atlas sem lista de entradas.");
                foreach (var item in entries.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("texture", out var texture) || texture.ValueKind != JsonValueKind.String)
                        throw new InvalidDataException("Região do atlas sem textura.");
                    Add("Content/" + texture.GetString());
                }
                Add(path[..^ProjectAssetCatalog.AtlasPackingExtension.Length] + ".atlas-set.json", required: false);
            }
            else if (path.EndsWith(".atlas-set.json", StringComparison.OrdinalIgnoreCase))
            {
                using var index = Read(path);
                if (index.RootElement.ValueKind != JsonValueKind.Object || !index.RootElement.TryGetProperty("pages", out var pages) ||
                    pages.ValueKind != JsonValueKind.Array)
                    throw new InvalidDataException("Índice de atlas inválido.");
                foreach (var page in pages.EnumerateArray())
                {
                    if (page.ValueKind != JsonValueKind.String || !page.GetString()!.EndsWith(".atlas.json", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Página de atlas inválida.");
                    Add("Content/" + page.GetString());
                }
            }
            else if (path.EndsWith(".atlas.json", StringComparison.OrdinalIgnoreCase))
            {
                using var page = Read(path);
                if (page.RootElement.ValueKind != JsonValueKind.Object || !page.RootElement.TryGetProperty("texture", out var texture) ||
                    texture.ValueKind != JsonValueKind.String)
                    throw new InvalidDataException("Página de atlas sem textura.");
                Add("Content/" + texture.GetString());
            }
            else if (path.EndsWith(ProjectAssetCatalog.PhysicsExtension, StringComparison.OrdinalIgnoreCase))
            {
                using var physics = Read(path);
                var json = physics.RootElement;
                if (json.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Documento de física inválido.");
                if (json.TryGetProperty("reference", out var image) && image.ValueKind != JsonValueKind.Null)
                {
                    if (image.ValueKind != JsonValueKind.String || !image.GetString()!.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("A referência visual da física deve ser um PNG.");
                    string reference = "Content/" + image.GetString();
                    Add(reference);
                    Add(reference[..^4] + ".sprite.json", required: false);
                }
            }
            else if (path.EndsWith(ProjectAssetCatalog.CompositionExtension, StringComparison.OrdinalIgnoreCase))
            {
                using var composition = Read(path);
                var json = composition.RootElement;
                if (json.ValueKind != JsonValueKind.Object ||
                    !json.TryGetProperty("objects", out var objects) || objects.ValueKind != JsonValueKind.Array)
                    throw new InvalidDataException("A composição precisa de um array de objetos.");
                foreach (var node in objects.EnumerateArray())
                {
                    if (node.ValueKind != JsonValueKind.Object ||
                        !node.TryGetProperty("kind", out var kind) || kind.ValueKind != JsonValueKind.String)
                        throw new InvalidDataException("Instância de composição sem tipo explícito.");
                    string extension = kind.GetString()?.ToLowerInvariant() switch
                    {
                        "group" => "",
                        "mesh" => ".glb",
                        "sprite" => ".png",
                        "tilemap" => ".tilemap.json",
                        _ => throw new InvalidDataException("Tipo de instância não reconhecido na composição.")
                    };
                    if (extension.Length == 0) continue;
                    if (!node.TryGetProperty("source", out var resource) || resource.ValueKind != JsonValueKind.String ||
                        !resource.GetString()!.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("A instância precisa referenciar um recurso compatível.");
                    string reference = "Content/" + resource.GetString();
                    Add(reference);
                    if (extension == ".png") Add(reference[..^4] + ".sprite.json", required: false);
                    if (extension == ".glb") Add(reference[..^4] + ProjectAssetCatalog.GeometrySourceExtension, required: false);
                }
            }
            else if (path.EndsWith(ProjectAssetCatalog.MaterialExtension, StringComparison.OrdinalIgnoreCase))
            {
                using var material = Read(path);
                var json = material.RootElement;
                if (json.ValueKind != JsonValueKind.Object ||
                    !json.TryGetProperty("shader", out var shader) || shader.ValueKind != JsonValueKind.String ||
                    !shader.GetString()!.EndsWith(".wgsl", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("O material precisa referenciar um shader WGSL.");
                Add("Content/" + shader.GetString());
                if (!json.TryGetProperty("bindings", out var bindings)) continue;
                if (bindings.ValueKind != JsonValueKind.Array) throw new InvalidDataException("O material precisa declarar bindings em um array.");
                foreach (var binding in bindings.EnumerateArray())
                {
                    if (binding.ValueKind != JsonValueKind.Object || !binding.TryGetProperty("kind", out var kind) ||
                        kind.ValueKind != JsonValueKind.String)
                        throw new InvalidDataException("Binding de material sem tipo.");
                    if (!string.Equals(kind.GetString(), "texture", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!binding.TryGetProperty("path", out var texture) || texture.ValueKind != JsonValueKind.String ||
                        !texture.GetString()!.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("O binding de textura precisa referenciar um PNG.");
                    string png = "Content/" + texture.GetString();
                    Add(png);
                    Add(png[..^4] + ".sprite.json", required: false);
                }
            }
            else if (path.EndsWith(ProjectAssetCatalog.GeometrySourceExtension, StringComparison.OrdinalIgnoreCase))
            {
                Add(path[..^ProjectAssetCatalog.GeometrySourceExtension.Length] + ".glb", required: false);
            }
            else if (path.EndsWith(".palette.json", StringComparison.OrdinalIgnoreCase))
            {
                Add(path[..^".palette.json".Length] + ".gpl", required: false);
            }
            else if (path.StartsWith("Content/Data/", StringComparison.Ordinal) &&
                     path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) &&
                     !path.EndsWith(".schema.json", StringComparison.OrdinalIgnoreCase))
            {
                string schema = path[..^5] + ".schema.json";
                Add(schema, required: false);
                if (!available.Contains(schema)) continue;
                using var doc = Read(schema);
                if (!doc.RootElement.TryGetProperty("Columns", out var columns) || columns.ValueKind != JsonValueKind.Array)
                    throw new InvalidDataException("Esquema de dados sem colunas: " + schema);
                foreach (var column in columns.EnumerateArray())
                {
                    if (!column.TryGetProperty("ReferenceTable", out var reference) || reference.ValueKind == JsonValueKind.Null) continue;
                    var name = reference.GetString();
                    if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(['/', '\\', ':']) >= 0)
                        throw new InvalidDataException("Nome de tabela referenciada inválido.");
                    Add("Content/Data/" + name + ".json");
                }
            }
        }
        return paths;
    }

    /// <summary>
    /// Previews destination path collisions without writing files. The actual import
    /// repeats every check because another editor may change the project meanwhile.
    /// </summary>
    public IReadOnlyList<string> FindImportConflicts(string assetId, int version, LunetProject destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        var manifest = Find(assetId, version);
        var conflicts = new List<string>();
        foreach (var file in manifest.Files)
        {
            ValidatePath(file.Path);
            destination.EnsureInsideProject(file.Path);
            EnsureNoLinks(destination.Directory, file.Path);
            var target = Path.Combine(destination.Directory,
                file.Path.Replace('/', Path.DirectorySeparatorChar));
            // A file in an ancestor directory also prevents import.
            var parent = Path.GetDirectoryName(target);
            var blockedByParent = false;
            while (parent is not null && parent.Length >= destination.Directory.Length)
            {
                if (File.Exists(parent)) { blockedByParent = true; break; }
                if (string.Equals(parent, destination.Directory, StringComparison.Ordinal)) break;
                parent = Path.GetDirectoryName(parent);
            }
            if (blockedByParent || File.Exists(target) || Directory.Exists(target) || HasCaseInsensitiveCollision(destination.Directory, file.Path))
                conflicts.Add(file.Path);
        }
        return conflicts;
    }

    // Android filesystems may be case-sensitive, but assets are also exported to
    // case-insensitive desktops. Reject paths whose spelling collides at any level.
    private static bool HasCaseInsensitiveCollision(string projectRoot, string relativePath)
    {
        var current = projectRoot;
        foreach (var component in relativePath.Split('/'))
        {
            if (!Directory.Exists(current)) return false;
            var entries = Directory.EnumerateFileSystemEntries(current);
            foreach (var entry in entries)
            {
                var name = Path.GetFileName(entry);
                if (!name.Equals(component, StringComparison.OrdinalIgnoreCase)) continue;
                if (!name.Equals(component, StringComparison.Ordinal)) return true;
            }
            current = Path.Combine(current, component);
        }
        return false;
    }

    /// <summary>
    /// Pré-valida a versão inteira; rejeita colisões sem sobrescrita. Staging e rollback impedem
    /// importação parcial em erros de IO. Uma edição concorrente nunca é apagada pelo rollback.
    /// </summary>
    public IReadOnlyList<string> ImportToProject(string assetId, int version, LunetProject destination) =>
        ImportToProject(assetId, version, destination, CancellationToken.None);

    public IReadOnlyList<string> ImportToProject(string assetId, int version, LunetProject destination, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(destination);
        cancellationToken.ThrowIfCancellationRequested();
        var manifest = Find(assetId, version);
        var root = VersionDirectory(assetId, version);
        var checkedFiles = new List<(string Relative, string Source, string Target, string Hash)>();
        foreach (var item in manifest.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ValidatePath(item.Path);
            destination.EnsureInsideProject(item.Path);
            EnsureNoLinks(destination.Directory, item.Path);
            var target = Path.Combine(destination.Directory, item.Path.Replace('/', Path.DirectorySeparatorChar));
            // Mirror the preview's ancestor-file check before creating staging or directories.
            // Otherwise a file named Content/Art blocks Content/Art/sprite.png only at commit time.
            var parent = Path.GetDirectoryName(target);
            var blockedByParent = false;
            while (parent is not null && parent.Length >= destination.Directory.Length)
            {
                if (File.Exists(parent)) { blockedByParent = true; break; }
                if (string.Equals(parent, destination.Directory, StringComparison.Ordinal)) break;
                parent = Path.GetDirectoryName(parent);
            }
            if (blockedByParent || File.Exists(target) || Directory.Exists(target) || HasCaseInsensitiveCollision(destination.Directory, item.Path))
                throw new IOException("Conflito de importação: " + item.Path + " já existe ou está bloqueado por um arquivo ancestral. Nenhum arquivo foi alterado.");
            var source = FilePath(Path.Combine(root, "files"), item.Path);
            EnsureNoLinks(Path.Combine(root, "files"), item.Path);
            if (!File.Exists(source) || new FileInfo(source).Length != item.Length || !HashFile(source).Equals(item.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Asset da biblioteca corrompido: " + item.Path);
            checkedFiles.Add((item.Path, source, target, item.Sha256));
        }

        EnsureNoLinks(destination.Directory, ".lunet");
        var staging = Path.Combine(destination.Directory, ".lunet", "import-" + Guid.NewGuid().ToString("N"));
        var created = new List<(string Path, string Hash)>();
        Directory.CreateDirectory(staging);
        try
        {
            foreach (var item in checkedFiles)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var temporary = FilePath(staging, item.Relative);
                Directory.CreateDirectory(Path.GetDirectoryName(temporary)!);
                File.Copy(item.Source, temporary, overwrite: false);
                if (!HashFile(temporary).Equals(item.Hash, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Erro de integridade durante o preparo da importação.");
            }
            foreach (var item in checkedFiles)
            {
                cancellationToken.ThrowIfCancellationRequested();
                EnsureNoLinks(destination.Directory, item.Relative);
                Directory.CreateDirectory(Path.GetDirectoryName(item.Target)!);
                File.Move(FilePath(staging, item.Relative), item.Target, overwrite: false);
                created.Add((item.Target, item.Hash));
            }
            cancellationToken.ThrowIfCancellationRequested();
            const string forks = ".lunet/asset-forks";
            EnsureNoLinks(destination.Directory, forks);
            var records = FilePath(destination.Directory, forks);
            Directory.CreateDirectory(records);
            var receipt = Path.Combine(records, Guid.NewGuid().ToString("N") + ".json");
            var pendingReceipt = Path.Combine(staging, "fork.json");
            File.WriteAllText(pendingReceipt, JsonSerializer.Serialize(manifest, JsonOptions));
            File.Move(pendingReceipt, receipt, overwrite: false);
            return checkedFiles.Select(x => x.Relative).ToArray();
        }
        catch
        {
            foreach (var item in created)
                if (File.Exists(item.Path) && HashFile(item.Path).Equals(item.Hash, StringComparison.OrdinalIgnoreCase))
                    File.Delete(item.Path);
            throw;
        }
        finally
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        }
    }

    /// <summary>
    /// Verifies all stored files before a user imports or exports a version.
    /// This is read-only: damaged files remain available for manual recovery.
    /// </summary>
    public void VerifyIntegrity(string assetId, int version)
    {
        var manifest = Find(assetId, version);
        var root = Path.Combine(VersionDirectory(assetId, version), "files");
        foreach (var file in manifest.Files)
        {
            ValidatePath(file.Path);
            EnsureNoLinks(root, file.Path);
            var source = FilePath(root, file.Path);
            if (!File.Exists(source) || new FileInfo(source).Length != file.Length ||
                !HashFile(source).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Arquivo ausente ou corrompido: " + file.Path);
        }
    }

    /// <summary>
    /// Exports a self-contained immutable version with its manifest and source/derived files.
    /// The destination is never overwritten; a failed export leaves no partial ZIP behind.
    /// </summary>
    public void ExportZip(string assetId, int version, string destinationZip)
    {
        var manifest = Find(assetId, version);
        var sourceRoot = Path.Combine(VersionDirectory(assetId, version), "files");
        var verified = new List<(string Path, string Source)>();
        foreach (var file in manifest.Files)
        {
            ValidatePath(file.Path);
            EnsureNoLinks(sourceRoot, file.Path);
            var source = FilePath(sourceRoot, file.Path);
            if (!File.Exists(source) || new FileInfo(source).Length != file.Length ||
                !HashFile(source).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Asset da biblioteca corrompido: " + file.Path);
            verified.Add((file.Path, source));
        }

        var destination = Path.GetFullPath(destinationZip);
        if (File.Exists(destination) || Directory.Exists(destination))
            throw new IOException("O ZIP de destino já existe.");
        var parent = Path.GetDirectoryName(destination)!;
        Directory.CreateDirectory(parent);
        var temporary = Path.Combine(parent, ".lunet-export-" + Guid.NewGuid().ToString("N") + ".zip");
        try
        {
            using (var archive = ZipFile.Open(temporary, ZipArchiveMode.Create))
            {
                var metadata = archive.CreateEntry("asset.json", CompressionLevel.Optimal);
                using (var writer = new StreamWriter(metadata.Open()))
                    writer.Write(JsonSerializer.Serialize(manifest, JsonOptions));
                foreach (var file in verified)
                {
                    // Hash the actual bytes written into the archive, not a separate pre-copy read:
                    // a source can change between preflight and compression.
                    var expected = manifest.Files.Single(f => f.Path == file.Path);
                    var entry = archive.CreateEntry("files/" + file.Path, CompressionLevel.Optimal);
                    using var input = File.OpenRead(file.Source);
                    using var output = entry.Open();
                    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    var buffer = new byte[81920];
                    long copied = 0;
                    int count;
                    while ((count = input.Read(buffer, 0, buffer.Length)) != 0)
                    {
                        hash.AppendData(buffer, 0, count);
                        output.Write(buffer, 0, count);
                        copied += count;
                    }
                    if (copied != expected.Length ||
                        !Convert.ToHexString(hash.GetHashAndReset()).Equals(expected.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Asset alterado durante a exportação: " + file.Path);
                }
            }
            File.Move(temporary, destination, overwrite: false);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private LibraryAssetVersion ReadManifest(string dir)
    {
        LibraryAssetVersion item;
        try
        {
            item = JsonSerializer.Deserialize<LibraryAssetVersion>(File.ReadAllText(Path.Combine(dir, "asset.json")))
                ?? throw new InvalidDataException("Manifesto de asset vazio.");
        }
        catch (JsonException ex) { throw new InvalidDataException("Manifesto de asset inválido; dados preservados.", ex); }
        if (item.Id is null || !Guid.TryParseExact(item.Id, "D", out _))
            throw new InvalidDataException("ID inválido no manifesto de asset; dados preservados.");
        if (item.Version < 1 || VersionDirectory(item.Id, item.Version) != dir ||
            !Enum.IsDefined(item.Kind) || item.CreatedUtc == default ||
            item.Files is null || item.Files.Length == 0 ||
            item.Files.Any(f => f is null || f.Path is null || f.Sha256 is null) ||
            item.Files.GroupBy(f => f.Path, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
            throw new InvalidDataException("Manifesto de asset inconsistente, mantido sem alteração.");
        // A manifest must not describe a file and a child of that same file as separate
        // entries. Such a package can never be imported or extracted safely.
        var paths = new HashSet<string>(item.Files.Select(f => f.Path), StringComparer.OrdinalIgnoreCase);
        if (item.Files.Any(f =>
        {
            var ancestor = f.Path.LastIndexOf('/');
            while (ancestor > 0)
            {
                if (paths.Contains(f.Path[..ancestor])) return true;
                ancestor = f.Path.LastIndexOf('/', ancestor - 1);
            }
            return false;
        }))
            throw new InvalidDataException("Manifesto contém colisão entre arquivo e diretório; dados preservados.");
        // The manifest is local persisted input, not trusted code. Reject malformed metadata
        // before Android renders it or the import workflow reads it.
        if (item.PrimaryPath is { } primary && !paths.Contains(primary) ||
            item.BasedOnVersion is { } parent && (parent < 1 || parent >= item.Version))
            throw new InvalidDataException("Origem da revisão inválida.");
        if (item.Title is null || item.License is null || item.Author is null ||
            item.Attribution is null || item.Tags is null || item.Tags.Any(t => t is null))
            throw new InvalidDataException("Metadados incompletos no manifesto de asset; dados preservados.");
        try
        {
            Bounded(item.Title, 160, "Título");
            Bounded(item.Author, 120, "Autor", true);
            Bounded(item.License, 120, "Licença");
            Bounded(item.Attribution, 500, "Atribuição", true);
            if (item.Tags.Length > 30)
                throw new ArgumentException("Até 30 tags por asset.");
            foreach (var tag in item.Tags) Bounded(tag, 60, "Tag", true);
        }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException("Metadados inválidos no manifesto de asset; dados preservados.", ex);
        }
        foreach (var file in item.Files)
        {
            ValidatePath(file.Path);
            if (file.Sha256.Length != 64 || !file.Sha256.All(Uri.IsHexDigit) || file.Length < 0)
                throw new InvalidDataException("Hash ou tamanho inválido na biblioteca.");
        }
        // Retrocompat: pre-R13 manifests omit LicenseId/LicenseTerms; normalize via vocabulary.
        if (string.IsNullOrWhiteSpace(item.LicenseId) || item.LicenseTerms is null)
        {
            var resolved = LicenseVocabulary.Resolve(item.License);
            return item with
            {
                LicenseId = string.IsNullOrWhiteSpace(item.LicenseId) ? resolved.LicenseId : item.LicenseId,
                LicenseTerms = item.LicenseTerms ?? resolved,
            };
        }
        return item;
    }

    private static string FilePath(string root, string relative) =>
        Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));

    private string VersionDirectory(string id, int version) => Path.Combine(_root, id, "v" + version);

    private static string HashFile(string file)
    {
        using var input = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(input));
    }

    private static void ValidateId(string id)
    {
        if (!Guid.TryParseExact(id, "D", out _)) throw new ArgumentException("ID de asset inválido.");
    }

    private static void ValidatePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Contains('\\') || path.Contains(':') ||
            path.StartsWith('/') || Path.IsPathRooted(path) ||
            !(path.StartsWith("Assets/", StringComparison.Ordinal) ||
              path.StartsWith("Content/", StringComparison.Ordinal)) ||
            path.Split('/').Any(part => part.Length == 0 || part is "." or ".." || part.StartsWith('.')))
            throw new InvalidDataException("Caminho de asset inválido: " + path);
    }

    private static void EnsureNoLinks(string root, string relative)
    {
        var current = root;
        foreach (var part in relative.Split('/'))
        {
            current = Path.Combine(current, part);
            try
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("Links simbólicos não podem participar da biblioteca.");
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
    }

    private static string Bounded(string? value, int max, string label, bool optional = false)
    {
        var trimmed = (value ?? "").Trim();
        if (trimmed.Length > max || (!optional && trimmed.Length == 0))
            throw new ArgumentException(label + " inválido.");
        return trimmed;
    }
}
