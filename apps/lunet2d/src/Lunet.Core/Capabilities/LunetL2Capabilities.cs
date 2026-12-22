using System.Text;
using System.Text.Json;

namespace Lunet.Core.Capabilities;

/// <summary>Capabilities L2 do Lunet para Mai (LUN-R28–R31) no Host em processo — sem servidor MCP externo.</summary>
public static class LunetL2Capabilities
{
    public static readonly Version Version = new(1, 0, 0);
    public const string Provider = "lunet2d";

    public static readonly string[] Ids =
    [
        "lunet.project.create",
        "lunet.project.read",
        "lunet.project.write",
        "lunet.build.apk",
        "lunet.build.record.read",
        "lunet.test.run",
        "lunet.run.headless",
        "lunet.assets.list",
        "lunet.assets.import"
    ];

    private static readonly LunetHostContext ProductScope = new([
        new("ecosystem", "ecosystem"),
        new("product", "lunet2d")
    ]);

    public static IReadOnlyList<LunetHostCapability> Definitions(LunetL2CapabilityServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return
        [
            Cap("lunet.project.create", ["fs.write"], "stateless",
                CreateInput, CreateOutput, (call, ct) => CreateProject(services, call, ct)),
            Cap("lunet.project.read", ["fs.read"], "stateless",
                ReadInput, ReadOutput, ReadProject),
            Cap("lunet.project.write", ["fs.write"], "stateless",
                WriteInput, WriteOutput, WriteProject),
            Cap("lunet.build.apk", ["execute.code"], "long-running",
                GameIdOnlyInput, BuildApkOutput, (call, ct) => BuildApk(services, call, ct)),
            Cap("lunet.build.record.read", ["fs.read"], "stateless",
                BuildRecordInput, BuildRecordOutput, ReadBuildRecord),
            Cap("lunet.test.run", ["execute.code"], "long-running",
                TestInput, TestOutput, (call, ct) => RunTests(services, call, ct)),
            Cap("lunet.run.headless", ["execute.code"], "long-running",
                HeadlessInput, HeadlessOutput, (call, ct) => RunHeadless(services, call, ct)),
            Cap("lunet.assets.list", ["fs.read"], "stateless",
                AssetsListInput, AssetsListOutput, ListAssets),
            Cap("lunet.assets.import", ["fs.write"], "stateless",
                AssetsImportInput, AssetsImportOutput, ImportAsset)
        ];
    }

    private static LunetHostCapability Cap(
        string id,
        string[] permissions,
        string lifecycle,
        Func<JsonElement, bool> validateInput,
        Func<JsonElement, bool> validateOutput,
        Func<LunetCapabilityInvocation, CancellationToken, Task<JsonElement>> handler) =>
        new(id, Provider, Version, ProductScope, permissions, lifecycle, validateInput, validateOutput, handler);

    // --- helpers OCAP / path / erros tipados ---

    internal static LunetProject RequireProject(LunetCapabilityInvocation call)
    {
        if (call.Project is null)
            throw new LunetHostException("UNAVAILABLE");
        EnsureGameIdMatches(call);
        return call.Project;
    }

    internal static void EnsureGameIdMatches(LunetCapabilityInvocation call)
    {
        if (!TryString(call.Input, "gameId", out var gameId) || gameId.Length == 0)
            return;
        var authorized = call.Context.Path.FirstOrDefault(s => s.Level == "project")?.Id;
        if (authorized is null || !string.Equals(authorized, gameId, StringComparison.Ordinal))
            throw new LunetHostException("FORBIDDEN");
        if (call.Project is not null
            && !string.Equals(call.Project.Manifest.GameId, gameId, StringComparison.Ordinal))
            throw new LunetHostException("FORBIDDEN");
    }

    /// <summary>Metadados internos: lunet.json e .lunet/** não são graváveis por capability.</summary>
    internal static bool IsProtectedWriteTarget(string relative)
    {
        var n = relative.Replace('\\', '/').Trim('/');
        return n.Equals(ProjectStore.ManifestFileName, StringComparison.OrdinalIgnoreCase)
            || n.Equals(".lunet", StringComparison.OrdinalIgnoreCase)
            || n.StartsWith(".lunet/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Normaliza o path relativo e garante que o alvo real (symlinks intermediários e finais)
    /// permanece sob a raiz canônica do projeto. Escape → FORBIDDEN.
    /// </summary>
    internal static string EnsureContainedRelative(LunetProject project, string relativePath)
    {
        _ = ResolveRealRelative(project, relativePath);
        return LunetProject.Relative(relativePath);
    }

    /// <summary>
    /// Resolve o caminho real relativo à raiz: segue cada componente existente (symlink
    /// intermediário ou final) e o diretório pai quando o arquivo ainda não existe.
    /// </summary>
    internal static string ResolveRealRelative(LunetProject project, string relativePath)
    {
        var relative = LunetProject.Relative(relativePath);
        var root = project.Files.LocalDirectory;
        if (string.IsNullOrEmpty(root))
            return relative; // SAF sem path local: Relative já bloqueia ".."

        var rootNoSep = Path.GetFullPath(root)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var canonicalRoot = rootNoSep + Path.DirectorySeparatorChar;

        var cursor = rootNoSep;
        var parts = relative.Split('/');
        for (var i = 0; i < parts.Length; i++)
        {
            var next = Path.Combine(cursor, parts[i]);
            if (PathExistsOrLink(next))
            {
                next = ResolveIfLink(next, canonicalRoot);
                if (!IsInsideRoot(canonicalRoot, next))
                    throw new LunetHostException("FORBIDDEN");
                cursor = next.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                continue;
            }

            var rest = string.Join(Path.DirectorySeparatorChar, parts.Skip(i));
            cursor = Path.GetFullPath(Path.Combine(cursor, rest));
            if (!IsInsideRoot(canonicalRoot, cursor)
                && !IsInsideRoot(canonicalRoot, Path.GetDirectoryName(cursor) ?? cursor))
                throw new LunetHostException("FORBIDDEN");
            break;
        }

        if (!IsInsideRoot(canonicalRoot, cursor))
            throw new LunetHostException("FORBIDDEN");

        return ToProjectRelative(rootNoSep, cursor);
    }

    /// <summary>Recusa escrita quando o path pedido ou o alvo real é lunet.json ou .lunet/**.</summary>
    internal static void EnsureWritableRelative(LunetProject project, string relativePath)
    {
        var requested = EnsureContainedRelative(project, relativePath);
        var resolved = ResolveRealRelative(project, relativePath);
        if (IsProtectedWriteTarget(requested) || IsProtectedWriteTarget(resolved))
            throw new LunetHostException("FORBIDDEN");

        var acc = "";
        foreach (var part in resolved.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            acc = acc.Length == 0 ? part : acc + "/" + part;
            if (IsProtectedWriteTarget(acc))
                throw new LunetHostException("FORBIDDEN");
        }
    }

    private static string ResolveIfLink(string path, string canonicalRoot)
    {
        if (!IsReparsePoint(path))
            return Path.GetFullPath(path);

        var target = ResolveFinalTarget(path)
            ?? throw new LunetHostException("FORBIDDEN");
        if (!IsInsideRoot(canonicalRoot, target))
            throw new LunetHostException("FORBIDDEN");
        return target.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    private static string ToProjectRelative(string rootNoSep, string fullPath)
    {
        var full = Path.GetFullPath(fullPath)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        if (string.Equals(full, rootNoSep, comparison))
            return "";
        var prefix = rootNoSep + Path.DirectorySeparatorChar;
        if (!full.StartsWith(prefix, comparison))
            throw new LunetHostException("FORBIDDEN");
        return full[prefix.Length..].Replace('\\', '/');
    }

    private static bool PathExists(string path) => File.Exists(path) || Directory.Exists(path);

    private static bool PathExistsOrLink(string path)
    {
        if (PathExists(path)) return true;
        try
        {
            _ = File.GetAttributes(path);
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private static bool IsReparsePoint(string path)
    {
        try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private static string? ResolveFinalTarget(string path)
    {
        try
        {
            FileSystemInfo info = Directory.Exists(path)
                ? new DirectoryInfo(path)
                : new FileInfo(path);
            var target = info.ResolveLinkTarget(returnFinalTarget: true);
            return target is null ? null : Path.GetFullPath(target.FullName);
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    private static bool IsInsideRoot(string canonicalRootWithSep, string candidate)
    {
        var full = Path.GetFullPath(candidate);
        if (Directory.Exists(full)
            && !full.EndsWith(Path.DirectorySeparatorChar)
            && !full.EndsWith(Path.AltDirectorySeparatorChar))
            full += Path.DirectorySeparatorChar;

        return full.StartsWith(canonicalRootWithSep, OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal)
            || string.Equals(
                full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                canonicalRootWithSep.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    private static bool TryString(JsonElement input, string name, out string value)
    {
        value = "";
        if (input.ValueKind != JsonValueKind.Object || !input.TryGetProperty(name, out var el))
            return false;
        if (el.ValueKind != JsonValueKind.String) return false;
        value = el.GetString() ?? "";
        return true;
    }

    private static bool ObjectWithOptionalStrings(JsonElement input, params string[] names)
    {
        if (input.ValueKind != JsonValueKind.Object) return false;
        foreach (var prop in input.EnumerateObject())
        {
            if (!names.Contains(prop.Name, StringComparer.Ordinal)) return false;
            if (prop.Value.ValueKind is not (JsonValueKind.String or JsonValueKind.Number
                or JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null
                or JsonValueKind.Object))
                return false;
        }
        return true;
    }

    private static bool HasStringProps(JsonElement output, params string[] required)
    {
        if (output.ValueKind != JsonValueKind.Object) return false;
        foreach (var name in required)
        {
            if (!output.TryGetProperty(name, out var el) || el.ValueKind != JsonValueKind.String)
                return false;
        }
        return true;
    }

    // --- lunet.project.create ---

    private static bool CreateInput(JsonElement input) =>
        input.ValueKind == JsonValueKind.Object
        && TryString(input, "name", out var name) && name.Length is >= 1 and <= 60
        && ObjectWithOptionalStrings(input, "name", "orientation");

    private static bool CreateOutput(JsonElement output) =>
        HasStringProps(output, "gameId", "name", "packageId");

    private static Task<JsonElement> CreateProject(
        LunetL2CapabilityServices services, LunetCapabilityInvocation call, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        // OCAP: create não roda numa sessão já presa a outro projeto.
        if (call.Project is not null
            || call.Context.Path.Any(s => s.Level == "project"))
            throw new LunetHostException("FORBIDDEN");
        if (services.ProjectStore is null)
            throw new LunetHostException("UNAVAILABLE");

        var name = call.Input.GetProperty("name").GetString()!;
        var orientation = TryString(call.Input, "orientation", out var o) && o.Length > 0 ? o : "portrait";
        try
        {
            var project = services.ProjectStore.Create(name, orientation: orientation);
            return Task.FromResult(JsonSerializer.SerializeToElement(new
            {
                gameId = project.Manifest.GameId,
                name = project.Name,
                packageId = project.Manifest.PackageId
            }));
        }
        catch (ProjectException)
        {
            throw new LunetHostException("INVALID_INPUT");
        }
    }

    // --- lunet.project.read ---

    private static bool ReadInput(JsonElement input) =>
        input.ValueKind == JsonValueKind.Object
        && ObjectWithOptionalStrings(input, "gameId", "path");

    private static bool ReadOutput(JsonElement output) =>
        HasStringProps(output, "gameId")
        && (output.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.Array
            || HasStringProps(output, "path", "content"));

    private static Task<JsonElement> ReadProject(LunetCapabilityInvocation call, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var project = RequireProject(call);
        if (!TryString(call.Input, "path", out var path) || path.Length == 0)
        {
            var files = project.ListFiles()
                .Where(f =>
                {
                    try { EnsureContainedRelative(project, f); return true; }
                    catch (LunetHostException) { return false; }
                    catch (ProjectException) { return false; }
                })
                .ToArray();
            return Task.FromResult(JsonSerializer.SerializeToElement(new
            {
                gameId = project.Manifest.GameId,
                files
            }));
        }

        try
        {
            var relative = EnsureContainedRelative(project, path);
            if (!project.Exists(relative))
                throw new LunetHostException("NOT_FOUND");
            return Task.FromResult(JsonSerializer.SerializeToElement(new
            {
                gameId = project.Manifest.GameId,
                path = relative,
                content = project.ReadText(relative)
            }));
        }
        catch (ProjectException)
        {
            throw new LunetHostException("FORBIDDEN");
        }
    }

    // --- lunet.project.write ---

    private static bool WriteInput(JsonElement input) =>
        input.ValueKind == JsonValueKind.Object
        && TryString(input, "path", out var path) && path.Length > 0
        && input.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String
        && ObjectWithOptionalStrings(input, "gameId", "path", "content");

    private static bool WriteOutput(JsonElement output) =>
        HasStringProps(output, "gameId", "path")
        && output.TryGetProperty("bytes", out var bytes)
        && bytes.ValueKind == JsonValueKind.Number
        && bytes.TryGetInt32(out var n) && n >= 0;

    private static Task<JsonElement> WriteProject(LunetCapabilityInvocation call, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var project = RequireProject(call);
        var path = call.Input.GetProperty("path").GetString()!;
        var content = call.Input.GetProperty("content").GetString()!;
        try
        {
            var relative = EnsureContainedRelative(project, path);
            EnsureWritableRelative(project, relative);
            project.WriteText(relative, content);
            var bytes = Encoding.UTF8.GetByteCount(content);
            return Task.FromResult(JsonSerializer.SerializeToElement(new
            {
                gameId = project.Manifest.GameId,
                path = relative,
                bytes
            }));
        }
        catch (ProjectException)
        {
            throw new LunetHostException("FORBIDDEN");
        }
    }

    // --- lunet.build.apk ---

    private static bool GameIdOnlyInput(JsonElement input) =>
        input.ValueKind == JsonValueKind.Object
        && ObjectWithOptionalStrings(input, "gameId");

    private static bool BuildApkOutput(JsonElement output) =>
        HasStringProps(output, "gameId", "status");

    private static async Task<JsonElement> BuildApk(
        LunetL2CapabilityServices services, LunetCapabilityInvocation call, CancellationToken ct)
    {
        _ = RequireProject(call);
        if (services.BuildApk is null)
            throw new LunetHostException("UNAVAILABLE");
        return await services.BuildApk(call, ct).ConfigureAwait(false);
    }

    // --- lunet.build.record.read ---

    private const string BuildsFolder = ".lunet/builds";

    private static bool BuildRecordInput(JsonElement input) =>
        input.ValueKind == JsonValueKind.Object
        && ObjectWithOptionalStrings(input, "gameId", "buildId");

    private static bool BuildRecordOutput(JsonElement output) =>
        HasStringProps(output, "gameId")
        && (output.TryGetProperty("builds", out var builds) && builds.ValueKind == JsonValueKind.Array
            || (HasStringProps(output, "buildId")
                && output.TryGetProperty("record", out var record)
                && record.ValueKind == JsonValueKind.Object));

    private static Task<JsonElement> ReadBuildRecord(LunetCapabilityInvocation call, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var project = RequireProject(call);
        if (!project.Files.DirectoryExists(BuildsFolder))
            throw new LunetHostException("UNAVAILABLE");

        if (!TryString(call.Input, "buildId", out var buildId) || buildId.Length == 0)
        {
            var ids = project.Files.List(BuildsFolder)
                .Where(e => !e.IsDirectory && e.Name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                .Select(e => Path.GetFileNameWithoutExtension(e.Name))
                .OrderBy(x => x, StringComparer.Ordinal)
                .ToArray();
            if (ids.Length == 0)
                throw new LunetHostException("UNAVAILABLE");
            return Task.FromResult(JsonSerializer.SerializeToElement(new
            {
                gameId = project.Manifest.GameId,
                builds = ids
            }));
        }

        if (buildId.Contains('/') || buildId.Contains('\\') || buildId is "." or "..")
            throw new LunetHostException("FORBIDDEN");

        var relative = BuildsFolder + "/" + buildId + ".json";
        if (!project.Files.FileExists(relative))
            throw new LunetHostException("UNAVAILABLE");

        using var doc = JsonDocument.Parse(project.Files.Read(relative));
        return Task.FromResult(JsonSerializer.SerializeToElement(new
        {
            gameId = project.Manifest.GameId,
            buildId,
            record = doc.RootElement.Clone()
        }));
    }

    // --- lunet.test.run ---

    private static bool TestInput(JsonElement input) =>
        input.ValueKind == JsonValueKind.Object
        && ObjectWithOptionalStrings(input, "gameId", "filter");

    private static bool TestOutput(JsonElement output) =>
        HasStringProps(output, "gameId")
        && output.TryGetProperty("passed", out var passed) && passed.TryGetInt32(out _)
        && output.TryGetProperty("failed", out var failed) && failed.TryGetInt32(out _);

    private static async Task<JsonElement> RunTests(
        LunetL2CapabilityServices services, LunetCapabilityInvocation call, CancellationToken ct)
    {
        _ = RequireProject(call);
        if (services.RunTests is null)
            throw new LunetHostException("UNAVAILABLE");
        return await services.RunTests(call, ct).ConfigureAwait(false);
    }

    // --- lunet.run.headless ---

    private static bool HeadlessInput(JsonElement input) =>
        input.ValueKind == JsonValueKind.Object
        && ObjectWithOptionalStrings(input, "gameId", "frames");

    private static bool HeadlessOutput(JsonElement output) =>
        HasStringProps(output, "gameId", "status")
        && output.TryGetProperty("frames", out var frames) && frames.TryGetInt32(out var n) && n >= 0;

    private static async Task<JsonElement> RunHeadless(
        LunetL2CapabilityServices services, LunetCapabilityInvocation call, CancellationToken ct)
    {
        _ = RequireProject(call);
        if (services.RunHeadless is null)
            throw new LunetHostException("UNAVAILABLE");
        return await services.RunHeadless(call, ct).ConfigureAwait(false);
    }

    // --- lunet.assets.list ---

    private static bool AssetsListInput(JsonElement input) =>
        input.ValueKind == JsonValueKind.Object
        && ObjectWithOptionalStrings(input, "gameId", "kind");

    private static bool AssetsListOutput(JsonElement output) =>
        HasStringProps(output, "gameId")
        && output.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array;

    private static Task<JsonElement> ListAssets(LunetCapabilityInvocation call, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var project = RequireProject(call);
        var contained = project.ListFiles()
            .Where(f =>
            {
                try { EnsureContainedRelative(project, f); return true; }
                catch (LunetHostException) { return false; }
                catch (ProjectException) { return false; }
            });
        var assets = ProjectAssetCatalog.Build(contained).AsEnumerable();
        if (TryString(call.Input, "kind", out var kind) && kind.Length > 0)
            assets = assets.Where(a => string.Equals(a.Kind.ToString(), kind, StringComparison.OrdinalIgnoreCase));

        return Task.FromResult(JsonSerializer.SerializeToElement(new
        {
            gameId = project.Manifest.GameId,
            assets = assets.Select(a => new { path = a.Path, kind = a.Kind.ToString() }).ToArray()
        }));
    }

    // --- lunet.assets.import ---

    private static bool AssetsImportInput(JsonElement input) =>
        input.ValueKind == JsonValueKind.Object
        && TryString(input, "fileName", out var fileName) && fileName.Length > 0
        && TryString(input, "contentBase64", out _)
        && ObjectWithOptionalStrings(input, "gameId", "fileName", "contentBase64", "directory",
            "requiresEntitlement", "entitlementProof")
        && (!input.TryGetProperty("requiresEntitlement", out var entitlementFlag)
            || entitlementFlag.ValueKind is JsonValueKind.True or JsonValueKind.False);

    private static bool AssetsImportOutput(JsonElement output) =>
        HasStringProps(output, "gameId", "path")
        && output.TryGetProperty("bytes", out var bytes)
        && bytes.ValueKind == JsonValueKind.Number
        && bytes.TryGetInt32(out var n) && n >= 0;

    private static Task<JsonElement> ImportAsset(LunetCapabilityInvocation call, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var project = RequireProject(call);

        // Fail closed: requiresEntitlement só aceita booleano JSON. L4 ainda não autoriza true.
        if (call.Input.TryGetProperty("requiresEntitlement", out var req))
        {
            if (req.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                throw new LunetHostException("INVALID_INPUT");
            if (req.ValueKind == JsonValueKind.True)
                throw new LunetHostException("UNAVAILABLE");
        }

        var fileName = call.Input.GetProperty("fileName").GetString()!;
        var directory = TryString(call.Input, "directory", out var dir) && dir.Length > 0 ? dir : "Assets";
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(call.Input.GetProperty("contentBase64").GetString()!);
        }
        catch (FormatException)
        {
            throw new LunetHostException("INVALID_INPUT");
        }

        try
        {
            var destination = directory.TrimEnd('/') + "/" + Path.GetFileName(fileName);
            EnsureWritableRelative(project, destination);
            EnsureWritableRelative(project, directory);

            using var stream = new MemoryStream(bytes);
            var path = project.Import(directory, fileName, stream);
            EnsureWritableRelative(project, path);
            return Task.FromResult(JsonSerializer.SerializeToElement(new
            {
                gameId = project.Manifest.GameId,
                path,
                bytes = bytes.Length
            }));
        }
        catch (ProjectException)
        {
            throw new LunetHostException("FORBIDDEN");
        }
    }
}
