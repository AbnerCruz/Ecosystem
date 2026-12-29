using Lunet.Core;
using Lunet.Git;

namespace Lunet.Client.Shell;

/// <summary>
/// Clona um repositório Git para a pasta de projetos do app e exige <c>lunet.json</c> na raiz
/// (mesma regra do caminho nativo Android). Sem UI: a Home e testes headless usam este serviço.
/// Quando a pasta de jogos é SAF (sem caminho de disco), clona num staging interno e instala na pasta escolhida.
/// </summary>
public static class ProjectCloneService
{
    public const string StagingFolder = ".lunet/clone-staging";

    public sealed record Result(
        string ProjectName,
        string Directory,
        bool InstalledIntoChosenFolder,
        string DestinationDescription);

    /// <summary>A pasta de jogos atual não tem caminho de disco (ex.: SAF no Android).</summary>
    public static bool IsSafStore(IProjectFiles root) =>
        string.IsNullOrEmpty(root.LocalDirectory);

    /// <summary>Nome sugerido a partir da URL (último segmento sem .git).</summary>
    public static string DeriveName(string url)
    {
        var trimmed = (url ?? "").Trim().TrimEnd('/');
        var leaf = Path.GetFileNameWithoutExtension(trimmed);
        if (leaf.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            leaf = leaf[..^4];
        return leaf;
    }

    /// <summary>Recusa URL vazia ou que não seja http(s).</summary>
    public static void ValidateUrl(string url)
    {
        url = (url ?? "").Trim();
        if (url.Length == 0)
            throw new GitException("Informe o endereço do repositório (https://…).");
        if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            && !url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            throw new GitException("URL inválida. Use um endereço https, por exemplo https://github.com/usuario/projeto.git");
    }

    /// <summary>
    /// Resolve o nome e o caminho absoluto do destino sob <paramref name="projectsRoot"/> (deve ser disco real).
    /// Recusa se a pasta já existir (mesmo vazia) ou se o root estiver vazio.
    /// </summary>
    public static (string Name, string Target) ResolveTarget(string projectsRoot, string url, string? folderName)
    {
        if (string.IsNullOrWhiteSpace(projectsRoot))
            throw new ProjectException(
                "Não há pasta de disco para o Git. Em Ajustes, use a pasta interna do app ou escolha uma pasta com caminho real.");

        ValidateUrl(url);
        var derived = DeriveName(url);
        string name;
        try
        {
            name = ProjectStore.ValidateName(
                !string.IsNullOrWhiteSpace(folderName) ? folderName! : derived);
        }
        catch (ProjectException)
        {
            if (string.IsNullOrWhiteSpace(folderName))
                throw new ProjectException(
                    "Não deu para usar o nome do repositório como pasta. Escolha um nome com letras, números, _ ou - (1 a 60).");
            throw;
        }

        var root = Path.GetFullPath(projectsRoot);
        var target = Path.GetFullPath(Path.Combine(root, name));
        if (!target.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            && !string.Equals(target, root, StringComparison.Ordinal))
            throw new ProjectException("A pasta de destino precisa ficar dentro da pasta de projetos do app.");

        if (Directory.Exists(target))
            throw new ProjectException($"Já existe um projeto chamado \"{name}\".");

        return (name, target);
    }

    /// <summary>
    /// Clona o repositório. Se <paramref name="store"/> for SAF (sem disco), usa
    /// <paramref name="diskAppRoot"/> como staging e instala o jogo na pasta escolhida.
    /// </summary>
    public static async Task<Result> CloneAsync(
        string url,
        ProjectStore store,
        string diskAppRoot,
        string? folderName,
        GitAccount account,
        Func<string, GitAccount, IGitTransport> transportFactory,
        IProgress<string>? progress = null,
        CancellationToken cancellation = default)
    {
        ValidateUrl(url);
        string name;
        try
        {
            name = ProjectStore.ValidateName(
                !string.IsNullOrWhiteSpace(folderName) ? folderName! : DeriveName(url));
        }
        catch (ProjectException)
        {
            if (string.IsNullOrWhiteSpace(folderName))
                throw new ProjectException(
                    "Não deu para usar o nome do repositório como pasta. Escolha um nome com letras, números, _ ou - (1 a 60).");
            throw;
        }

        if (store.Root.DirectoryExists(name))
            throw new ProjectException($"Já existe um projeto chamado \"{name}\".");

        if (!IsSafStore(store.Root))
        {
            var diskRoot = store.Root.LocalDirectory
                ?? throw new ProjectException("Pasta de projetos sem caminho de disco.");
            var result = await CloneToDiskAsync(
                url, diskRoot, name, account, transportFactory, progress, cancellation)
                .ConfigureAwait(false);
            return new Result(result.ProjectName, result.Directory, false, diskRoot);
        }

        // SAF: Git precisa de disco — clona num staging interno e copia para a pasta escolhida.
        if (string.IsNullOrWhiteSpace(diskAppRoot))
            throw new ProjectException(
                "A pasta de projetos escolhida não tem caminho de disco, e o Git precisa de um. "
                + "Em Ajustes → Pasta de projetos, volte à pasta interna do app para clonar, "
                + "ou use um cliente Git com acesso à pasta escolhida.");

        var stagingRoot = Path.Combine(Path.GetFullPath(diskAppRoot), StagingFolder.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(stagingRoot);
        progress?.Report("Clonando para pasta interna…");

        string? stagingTarget = null;
        try
        {
            var diskResult = await CloneToDiskAsync(
                url, stagingRoot, name, account, transportFactory, progress, cancellation)
                .ConfigureAwait(false);
            stagingTarget = diskResult.Directory;
            progress?.Report("Copiando para a pasta escolhida…");
            cancellation.ThrowIfCancellationRequested();
            ProjectFolderMigration.Install(new DiskProjectFiles(stagingTarget), store.Root, name);
            TryDelete(stagingTarget);
            stagingTarget = null;
            var where = string.IsNullOrWhiteSpace(store.Root.Location) ? "pasta escolhida" : store.Root.Location;
            return new Result(name, where, true, where);
        }
        catch
        {
            if (stagingTarget is not null) TryDelete(stagingTarget);
            if (store.Root.DirectoryExists(name)
                && !store.Root.FileExists(name + "/" + ProjectStore.ManifestFileName))
            {
                try { store.Root.Delete(name); }
                catch (IOException) { /* melhor esforço */ }
                catch (UnauthorizedAccessException) { /* melhor esforço */ }
            }
            throw;
        }
    }

    /// <summary>Compatível com o fluxo só-disco (testes e destino com LocalDirectory).</summary>
    public static Task<Result> CloneAsync(
        string url,
        string projectsRoot,
        string? folderName,
        GitAccount account,
        Func<string, GitAccount, IGitTransport> transportFactory,
        IProgress<string>? progress = null,
        CancellationToken cancellation = default) =>
        CloneAsync(
            url,
            new ProjectStore(projectsRoot),
            projectsRoot,
            folderName,
            account,
            transportFactory,
            progress,
            cancellation);

    private static async Task<(string ProjectName, string Directory)> CloneToDiskAsync(
        string url,
        string projectsRoot,
        string name,
        GitAccount account,
        Func<string, GitAccount, IGitTransport> transportFactory,
        IProgress<string>? progress,
        CancellationToken cancellation)
    {
        var (_, target) = ResolveTarget(projectsRoot, url, name);
        cancellation.ThrowIfCancellationRequested();
        progress?.Report("Conectando…");

        var transport = transportFactory(url.Trim(), account ?? new GitAccount());
        try
        {
            await GitRepository.CloneAsync(url.Trim(), target, transport, progress, cancellation)
                .ConfigureAwait(false);

            if (!File.Exists(Path.Combine(target, ProjectStore.ManifestFileName)))
            {
                TryDelete(target);
                throw new GitException(
                    "Este repositório não é um projeto Lunet (falta o arquivo lunet.json na raiz).");
            }

            return (name, target);
        }
        catch (OperationCanceledException)
        {
            TryDelete(target);
            throw;
        }
        catch
        {
            if (Directory.Exists(target) && !File.Exists(Path.Combine(target, ProjectStore.ManifestFileName)))
                TryDelete(target);
            throw;
        }
    }

    /// <summary>Traduz falhas de rede/auth/IO para frases curtas em pt-BR.</summary>
    public static string DescribeError(Exception error) => error switch
    {
        OperationCanceledException => "Clone cancelado.",
        ProjectException or GitException or IOException or UnauthorizedAccessException
            or HttpRequestException or InvalidDataException => error.Message,
        _ when error.InnerException is HttpRequestException http =>
            "Sem rede ou o servidor não respondeu: " + http.Message,
        _ => "Não foi possível clonar: " + error.Message,
    };

    private static void TryDelete(string directory)
    {
        try
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
        catch (IOException) { /* melhor esforço */ }
        catch (UnauthorizedAccessException) { /* melhor esforço */ }
    }
}
