using Lunet.Core;
using Lunet.Git;

namespace Lunet.Client.Shell;

/// <summary>
/// Clona um repositório Git para a pasta de projetos do app e exige <c>lunet.json</c> na raiz
/// (mesma regra do caminho nativo Android). Sem UI: a Home e testes headless usam este serviço.
/// </summary>
public static class ProjectCloneService
{
    public sealed record Result(string ProjectName, string Directory);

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
    /// Resolve o nome e o caminho absoluto do destino sob <paramref name="projectsRoot"/>.
    /// Recusa se a pasta já existir (mesmo vazia).
    /// </summary>
    public static (string Name, string Target) ResolveTarget(string projectsRoot, string url, string? folderName)
    {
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
            // Mensagem já em pt-BR do ValidateName; se a derivação da URL falhou, diga o motivo.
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
    /// Clona o repositório em <paramref name="projectsRoot"/>/<paramref name="folderName"/> (ou nome derivado da URL),
    /// usa a conta só para o transporte (não grava segredos) e abre o jogo só se houver <c>lunet.json</c>.
    /// Cancelamento ou falha limpa a pasta parcial.
    /// </summary>
    public static async Task<Result> CloneAsync(
        string url,
        string projectsRoot,
        string? folderName,
        GitAccount account,
        Func<string, GitAccount, IGitTransport> transportFactory,
        IProgress<string>? progress = null,
        CancellationToken cancellation = default)
    {
        var (name, target) = ResolveTarget(projectsRoot, url, folderName);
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

            return new Result(name, target);
        }
        catch (OperationCanceledException)
        {
            TryDelete(target);
            throw;
        }
        catch
        {
            // CloneAsync já tenta limpar; reforçamos para cancelamentos e falhas anteriores à criação.
            if (Directory.Exists(target) && !File.Exists(Path.Combine(target, ProjectStore.ManifestFileName)))
                TryDelete(target);
            throw;
        }
    }

    /// <summary>Traduz falhas de rede/auth/IO para frases curtas em pt-BR (a mensagem original já costuma ser clara).</summary>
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
