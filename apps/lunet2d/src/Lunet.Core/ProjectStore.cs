namespace Lunet.Core;

/// <summary>Opções reais da criação: dimensões e execução são refletidas também no Game.cs.</summary>
public sealed record ProjectCreationSettings(
    string Name,
    string Orientation = "portrait",
    int VirtualWidth = 360,
    int VirtualHeight = 640,
    int UpdatesPerSecond = 60,
    string ViewportScaling = "Fit",
    string Version = "0.1.0",
    string? PackageId = null);


/// <summary>Pasta que contém os projetos do usuário (uma subpasta por projeto).</summary>
public sealed partial class ProjectStore
{
    public const string ManifestFileName = "lunet.json";

    public ProjectStore(string rootDirectory) : this(new DiskProjectFiles(Path.GetFullPath(rootDirectory)))
    {
        Directory.CreateDirectory(RootDirectory);
    }

    /// <summary>The games in a folder reached through any storage (disk, or the folder chosen on Android).</summary>
    public ProjectStore(IProjectFiles root) => Root = root;

    /// <summary>The folder that holds the games (each game is a folder with a <c>lunet.json</c>).</summary>
    public IProjectFiles Root { get; }

    /// <summary>The folder of games on this device's disk; empty when it is reached only through SAF.</summary>
    public string RootDirectory => Root.LocalDirectory ?? "";

    /// <summary>
    /// Importa um ZIP exportado pelo Lunet (ou com lunet.json na raiz).
    /// Mantém o stream aberto e cria uma cópia com sufixo se o nome já existir.
    /// Nenhum projeto fica visível antes de todos os arquivos serem validados.
    /// </summary>
    public LunetProject ImportZip(Stream source) => ProjectZipImporter.Import(this, source);

    /// <summary>Nomes de pastas que contêm um <c>lunet.json</c>, em ordem alfabética.</summary>
    public IReadOnlyList<string> List() => Root.List("")
        .Where(e => e.IsDirectory && e.Name.Length is >= 1 and <= 60 &&
            e.Name.All(c => char.IsLetterOrDigit(c) || c is '-' or '_') && Root.FileExists(e.Name + "/" + ManifestFileName))
        .Select(e => e.Name)
        .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
        .ToList();

    /// <summary>Compatibilidade com amostras internas: projetos do launcher usam Create(ProjectCreationSettings).</summary>
    public LunetProject Create(string rawName, ProjectTemplate template = ProjectTemplate.Blank, string orientation = "portrait")
    {
        var width = orientation == "landscape" ? 640 : 360;
        var height = orientation == "landscape" ? 360 : 640;
        return CreateCore(new ProjectCreationSettings(rawName, orientation, width, height), template);
    }

    /// <summary>Cria um projeto novo configurado, sem incluir protótipos ou demos.</summary>
    public LunetProject Create(ProjectCreationSettings settings) => CreateCore(settings, ProjectTemplate.Blank);

    private static readonly System.Text.UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private LunetProject CreateCore(ProjectCreationSettings settings, ProjectTemplate template)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var name = ValidateName(settings.Name);
        if (settings.Orientation is not ("portrait" or "landscape"))
            throw new ProjectException("Orientação inválida: use portrait ou landscape.");
        if (settings.VirtualWidth is < 1 or > 8192 || settings.VirtualHeight is < 1 or > 8192)
            throw new ProjectException("Resolução virtual: largura e altura entre 1 e 8192.");
        if (settings.UpdatesPerSecond is < 1 or > 1000)
            throw new ProjectException("Atualizações por segundo: escolha de 1 a 1000.");
        if (settings.ViewportScaling is not ("Fit" or "Fill"))
            throw new ProjectException("Ajuste de tela inválido: use Fit ou Fill.");
        if (string.IsNullOrWhiteSpace(settings.Version) || settings.Version.Length > 40 ||
            settings.Version.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '+')))
            throw new ProjectException("Versão inválida: use algo como 0.1.0 ou 1.0.0-beta.");

        if (Root.DirectoryExists(name) || Root.FileExists(name)) throw new ProjectException("Esse projeto já existe.");

        var manifest = new ProjectManifest
        {
            Name = name,
            Orientation = settings.Orientation,
            VirtualWidth = settings.VirtualWidth,
            VirtualHeight = settings.VirtualHeight,
            UpdatesPerSecond = settings.UpdatesPerSecond,
            ViewportScaling = settings.ViewportScaling,
            Version = settings.Version,
            SdkImportsVersion = ProjectImports.ExplicitSdkVersion,
        };
        // Cada novo projeto possui uma identidade única; não altere IDs existentes.
        manifest.PackageId = string.IsNullOrWhiteSpace(settings.PackageId)
            ? PackageIdFor(name, manifest.GameId)
            : settings.PackageId.Trim();
        if (!OfflineGameApkBuilder.ValidPackage(manifest.PackageId))
            throw new ProjectException("ID Android inválido: use algo como com.exemplo.meujogo.");
        string? conflict = FindIdentityConflict(manifest);
        if (conflict is not null)
            throw new ProjectException($"O ID Android já pertence ao projeto \"{conflict}\".");

        Root.CreateDirectory(name);
        var game = Root.Sub(name);
        try
        {
            game.Write(ManifestFileName, Utf8.GetBytes(manifest.ToJson()));
            var className = ClassName(name);
            game.Write(ProjectImports.Path, Utf8.GetBytes(ProjectImports.Source()));
            game.Write(manifest.EntryPoint, Utf8.GetBytes(
                ProjectImports.RemoveCoveredFromGenerated(template switch
                {
                    ProjectTemplate.CoinCatcher => ProjectTemplates.CoinCatcherSource(className),
                    ProjectTemplate.Lab => ProjectTemplates.LabSource(className),
                    ProjectTemplate.Animation => ProjectTemplates.AnimationSource(className),
                    ProjectTemplate.Particles => ProjectTemplates.ParticlesSource(className),
                    _ => ProjectTemplates.ProjectBlankGameSource(className),
                }, broad: false)));
            game.CreateDirectory("Content");
            if (template is ProjectTemplate.CoinCatcher or ProjectTemplate.Lab)
                game.Write("Content/Audio/beep.wav", WavGenerator.Beep(880, 0.12));
            if (template == ProjectTemplate.Lab)
                game.Write("Content/Audio/loop.wav", WavGenerator.ArpeggioLoop());
        }
        catch
        {
            Root.Delete(name);
            throw;
        }
        return Open(name);
    }

    public LunetProject Open(string name)
    {
        var folder = ValidateName(name);
        if (!Root.FileExists(folder + "/" + ManifestFileName)) throw new ProjectException($"Projeto \"{name}\" não encontrado.");
        var game = Root.Sub(folder);
        return new LunetProject(game, ProjectManifest.Parse(Decode(game.Read(ManifestFileName))));
    }

    private static string Decode(byte[] bytes)
    {
        using var reader = new StreamReader(new MemoryStream(bytes), System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    /// <summary>Apaga a pasta inteira do projeto. Só apaga pastas que são projetos Lunet (com lunet.json).</summary>
    public void Delete(string name)
    {
        var folder = ValidateName(name);
        if (!Root.FileExists(folder + "/" + ManifestFileName)) throw new ProjectException($"Projeto \"{name}\" não encontrado.");
        Root.Delete(folder);
    }

    public static string ValidateName(string rawName)
    {
        var name = (rawName ?? "").Trim();
        if (name.Length is < 1 or > 60 || name.Any(c => !char.IsLetterOrDigit(c) && c != '-' && c != '_'))
            throw new ProjectException("Use de 1 a 60 caracteres: letras, números, _ ou -.");
        return name;
    }

    /// <summary>Stable, globally unique package for a newly created or explicitly forked game.</summary>
    internal static string PackageIdFor(string name, string gameId)
    {
        var id = Guid.Parse(gameId);
        return "com.lunet.games." + PackageSegment(name) + ".g" + id.ToString("N");
    }

    /// <summary>Find another local project that would overwrite this game's APK or reuse its signing key.</summary>
    /// <param name="exceptDirectory">The game to skip: its folder name or its folder path.</param>
    public string? FindIdentityConflict(ProjectManifest candidate, string? exceptDirectory = null)
    {
        var except = string.IsNullOrEmpty(exceptDirectory) ? null : Path.GetFileName(exceptDirectory.TrimEnd('/', Path.DirectorySeparatorChar));
        foreach (var entry in Root.List(""))
        {
            if (!entry.IsDirectory) continue;
            if (except is not null && entry.Name.Equals(except, StringComparison.OrdinalIgnoreCase)) continue;
            var path = entry.Name + "/" + ManifestFileName;
            if (!Root.FileExists(path)) continue;
            ProjectManifest other;
            try { other = ProjectManifest.Parse(Decode(Root.Read(path))); }
            catch (Exception ex) when (ex is ProjectException or IOException or UnauthorizedAccessException)
            { continue; }
            bool duplicatePackage = !string.IsNullOrWhiteSpace(candidate.PackageId) &&
                candidate.PackageId.Equals(other.PackageId, StringComparison.OrdinalIgnoreCase);
            bool duplicateKey = Guid.TryParse(candidate.GameId, out var first) &&
                Guid.TryParse(other.GameId, out var second) && first == second;
            if (duplicatePackage || duplicateKey) return entry.Name;
        }
        return null;
    }

    /// <summary>
    /// Explicitly fork a conflicting legacy project; do not silently break the
    /// installed package's update identity. The caller must obtain user consent.
    /// </summary>
    public void ForkIdentity(LunetProject project)
    {
        if (FindIdentityConflict(project.Manifest, Path.GetFileName(project.Files.Location)) is null)
            throw new ProjectException("Este projeto não possui conflito de identidade.");
        // LUN-R21: a published PackageId must stay install/update-compatible; do not invent a new one.
        if (GameIdentity.IsPublished(project.Manifest))
        {
            var locked = project.Manifest.PublishedPackageId!.Trim();
            throw new ProjectException(
                $"Não é possível separar a identidade depois da publicação. Este jogo foi publicado como \"{locked}\". " +
                "Duplicar o jogo cria uma cópia com identidade nova; o original mantém o PackageId publicado.");
        }
        string oldGameId = project.Manifest.GameId;
        string oldPackageId = project.Manifest.PackageId;
        try
        {
            project.Manifest.GameId = Guid.NewGuid().ToString("D");
            project.Manifest.PackageId = PackageIdFor(project.Name, project.Manifest.GameId);
            project.WriteText(ManifestFileName, project.Manifest.ToJson());
        }
        catch
        {
            project.Manifest.GameId = oldGameId;
            project.Manifest.PackageId = oldPackageId;
            throw;
        }
    }

    private static string PackageSegment(string name)
    {
        var segment = new string(name.ToLowerInvariant().Where(char.IsAsciiLetterOrDigit).ToArray());
        if (segment.Length == 0 || char.IsAsciiDigit(segment[0])) segment = "g" + segment;
        return segment;
    }

    private static string ClassName(string name)
    {
        var parts = name.Split(['-', '_'], StringSplitOptions.RemoveEmptyEntries);
        var identifier = string.Concat(parts.Select(p => char.ToUpperInvariant(p[0]) + p[1..]));
        if (identifier.Length == 0 || char.IsDigit(identifier[0])) identifier = "Game" + identifier;
        return identifier;
    }
}
