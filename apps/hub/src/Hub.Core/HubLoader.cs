using System.Text.Json;

namespace Hub.Core;

/// <param name="Repository">Repositório do Ecosystem a ler. Vem da configuração do app: é o ponto de partida, a única coisa que o Hub não pode descobrir sozinho.</param>
/// <param name="Token">Opcional, fornecido em execução (nunca embutido). Sem ele, a API pública limita ~60 requisições/hora.</param>
public sealed record HubOptions(RepositoryRef Repository, string Branch = "main", string? Token = null);

/// <summary>Tudo o que o Hub mostra, numa leitura. <see cref="Stale"/> = veio do cache (último estado conhecido), não da leitura atual.</summary>
public sealed record HubSnapshot(
    IReadOnlyList<ProductSummary> Products,
    PastNowNext Timeline,
    IReadOnlyDictionary<string, Datum<IReadOnlyList<ReleaseInfo>>> ProductReleases,
    bool Stale,
    IReadOnlyDictionary<string, Datum<ReleaseChannel>>? ReleaseChannels = null,
    bool DistributionProfileUnavailable = false);

/// <summary>
/// Carrega o estado do Ecosystem a partir do repositório e do GitHub — só leitura, nada é gravado de volta, nada é inventado.
/// Cada arquivo ou chamada que falha vira nota/NotAvailable sem derrubar o resto. Orquestra os leitores de P3-4, P3-5 e P3-6.
/// </summary>
public sealed class HubLoader
{
    const string HandoffsDir = "docs/governance/handoffs";
    const int MaxParallelFiles = 8;

    readonly HttpClient _http;
    readonly HubOptions _options;
    readonly Func<ReleaseChannel, IReleaseProvider>? _releaseProvider;

    public HubLoader(HttpClient http, HubOptions options, Func<ReleaseChannel, IReleaseProvider>? releaseProvider = null)
    {
        _http = http;
        _options = options;
        _releaseProvider = releaseProvider;
    }

    /// <summary>Biblioteca do usuário: lê identidade, distribuição e versões publicadas, sem consultar desenvolvimento.</summary>
    public async Task<HubSnapshot> LoadLibraryAsync(CancellationToken ct = default)
    {
        var files = new RepositoryFileSource(_http, _options.Repository, _options.Branch, _options.Token);
        var (products, channels, unavailable) = await ReadLibraryChannels(files, ct).ConfigureAwait(false);
        var releases = await ReadProductReleases(products, channels, ownReleases: null, ct).ConfigureAwait(false);
        return new HubSnapshot(products, new PastNowNext([], [], []), releases, Stale: false, channels,
            DistributionProfileUnavailable: unavailable);
    }

    /// <summary>Instalar e Abrir releem o canal da Biblioteca e a decisão atual, sem confiar no cache da seleção.</summary>
    public async Task<AndroidProductTrust?> LoadInstallationTrustAsync(ArtifactChoice choice,
        IReadOnlySet<string> visiblePackages, CancellationToken ct = default)
    {
        var files = new RepositoryFileSource(_http, _options.Repository, _options.Branch, _options.Token);
        var catalog = files.ReadTextAsync("docs/architecture/hub-android-products.json", ct);
        var decisions = files.ReadTextAsync("docs/governance/decisions.json", ct);
        var library = ReadLibraryChannels(files, ct);
        await Task.WhenAll(catalog, decisions, library).ConfigureAwait(false);
        if (catalog.Result is not { Availability: Availability.Derived, Value: { } json }
            || library.Result.Channels.GetValueOrDefault(choice.ProductId) is not
                { Availability: Availability.Derived, Value: { } channel }
            || channel != choice.Channel) return null;

        var candidates = JsonSerializer.Deserialize<AndroidProductTrust[]>(json) ?? [];
        var candidate = candidates.SingleOrDefault(x => x.ProductId == choice.ProductId);
        if (candidate is null || !visiblePackages.Contains(candidate.PackageId)) return null;
        var approved = InstallationPolicy.Approved(candidate, decisions.Result);
        return approved is not null && InstallationPolicy.MatchesRelease(approved, choice) ? approved : null;
    }

    async Task<(IReadOnlyList<ProductSummary> Products, Dictionary<string, Datum<ReleaseChannel>> Channels,
        bool Unavailable)> ReadLibraryChannels(RepositoryFileSource files, CancellationToken ct)
    {
        var eco = files.ReadTextAsync("ecosystem.json", ct);
        var profile = files.ReadTextAsync(DistributionReader.ProfilePath, ct);
        var automatic = files.ReadTextAsync(DistributionReader.AutomaticReleasesPath, ct);
        await Task.WhenAll(eco, profile, automatic).ConfigureAwait(false);

        // Versão no código e versão publicada são informações distintas.
        var products = eco.Result is { Availability: Availability.Derived, Value: { } json }
            ? EcosystemReader.ReadProducts(json, _ => null, eco.Result.Source) : [];
        var channels = ReadChannels(products, profile.Result.Availability == Availability.Derived
            ? profile.Result : Datum<string>.Missing(profile.Result.Source, profile.Result.Note));
        var prefixes = DistributionReader.ReadAutomaticTagPrefixes(automatic.Result);
        bool missedDirectPublication = false;
        foreach (var product in products)
        {
            var entry = channels[product.Id];
            if (entry.Value is not { TagPrefix: not null } direct) continue;
            if (prefixes is not null && prefixes.TryGetValue(product.Id, out var prefix))
                channels[product.Id] = Datum<ReleaseChannel>.From(direct with { TagPrefix = prefix }, entry.Source);
            else
            {
                missedDirectPublication = true;
                channels[product.Id] = Datum<ReleaseChannel>.Missing(entry.Source, "prefixo atual de publicação indisponível");
            }
        }

        return (products, channels, !DistributionReader.IsCurrentProfile(profile.Result) || missedDirectPublication);
    }

    public async Task<HubSnapshot> LoadAsync(CancellationToken ct = default)
    {
        var o = _options;
        var files = new RepositoryFileSource(_http, o.Repository, o.Branch, o.Token);
        var github = new GitHubReader(_http, o.Repository, o.Token);

        var ecoT = files.ReadTextAsync("ecosystem.json", ct);
        var profileT = files.ReadTextAsync(DistributionReader.ProfilePath, ct);
        var roadmapT = files.ReadTextAsync("ROADMAP.md", ct);
        var decisionsT = files.ReadTextAsync("docs/governance/decisions.json", ct);
        var handoffListT = files.ListFilesAsync(HandoffsDir, ct);
        var ghT = github.ReadAllAsync(o.Branch, ct);
        await Task.WhenAll(ecoT, profileT, roadmapT, decisionsT, handoffListT, ghT).ConfigureAwait(false);

        var notes = new List<string>();
        void Need<T>(Datum<T> d, string what)
        {
            if (d.Availability != Availability.Derived)
                notes.Add($"{what} indisponível{(d.Note is null ? "" : $" — {d.Note}")} [{d.Source}]");
        }

        // Products: a versão tem autoridade em arquivos que precisam ser lidos antes.
        var eco = ecoT.Result;
        Need(eco, "ecosystem.json");
        var products = new List<ProductSummary>();
        if (eco.Value is { } ecoJson)
        {
            var versions = await ReadAll(files, EcosystemReader.VersionFiles(ecoJson), ct).ConfigureAwait(false);
            products.AddRange(EcosystemReader.ReadProducts(ecoJson, f => versions.GetValueOrDefault(f)));
        }

        // Handoffs: lista + cada arquivo, com concorrência limitada.
        var handoffs = new List<(string, string)>();
        if (handoffListT.Result.Value is { } names)
        {
            var paths = names.Where(n => n.EndsWith(".json", StringComparison.OrdinalIgnoreCase)).Select(n => $"{HandoffsDir}/{n}").ToList();
            var texts = await ReadAll(files, paths, ct).ConfigureAwait(false);
            handoffs.AddRange(paths.Where(texts.ContainsKey).Select(p => (p, texts[p]!)));
            var missing = paths.Count - handoffs.Count;
            if (missing > 0) notes.Add($"{missing} handoff(s) indisponível(is) — o Now pode estar incompleto");
        }
        else Need(handoffListT.Result, "lista de handoffs");

        Need(roadmapT.Result, "ROADMAP.md");
        Need(decisionsT.Result, "decisions.json");
        Need(profileT.Result, "perfil de distribuição");

        var timeline = TimelineBuilder.Build(roadmapT.Result.Value ?? "", decisionsT.Result.Value ?? "", handoffs);
        timeline = TimelineGitHub.AddGitHub(timeline, ghT.Result, o.Branch);
        timeline = timeline with { Notes = notes.Concat(timeline.Notes).ToList() };

        var channels = ReadChannels(products, profileT.Result);
        var releases = await ReadProductReleases(products, channels, ghT.Result.Releases, ct).ConfigureAwait(false);
        return new HubSnapshot(products, timeline, releases, Stale: false, channels,
            DistributionProfileUnavailable: !DistributionReader.IsCurrentProfile(profileT.Result));
    }

    Dictionary<string, Datum<ReleaseChannel>> ReadChannels(IEnumerable<ProductSummary> products, Datum<string> profile) =>
        products.ToDictionary(p => p.Id, p => DistributionReader.ReleaseChannelFor(p, profile, _options.Repository));

    async Task<Dictionary<string, Datum<IReadOnlyList<ReleaseInfo>>>> ReadProductReleases(
        IEnumerable<ProductSummary> products, IReadOnlyDictionary<string, Datum<ReleaseChannel>> channels,
        Datum<IReadOnlyList<ReleaseInfo>>? ownReleases, CancellationToken ct)
    {
        // A resposta do mesmo repositório pode atender vários canais, cada um com seu filtro declarado.
        var byRepository = new Dictionary<string, Task<Datum<IReadOnlyList<ReleaseInfo>>>>(StringComparer.OrdinalIgnoreCase);
        if (ownReleases is not null) byRepository[_options.Repository.FullName] = Task.FromResult(ownReleases);
        Task<Datum<IReadOnlyList<ReleaseInfo>>> Read(ReleaseChannel channel)
        {
            if (_releaseProvider is not null) return _releaseProvider(channel).ReadReleasesAsync(ct);
            var repo = channel.Repository;
            if (!byRepository.TryGetValue(repo.FullName, out var request))
                byRepository[repo.FullName] = request = new GitHubReader(_http, repo, _options.Token).ReadReleasesAsync(ct);
            return request;
        }
        var releaseTasks = products
            .Select(async p =>
            {
                var channel = channels[p.Id];
                if (channel.Value is not { } c)
                    return (p.Id, Data: Datum<IReadOnlyList<ReleaseInfo>>.Missing(channel.Source, channel.Note));
                try
                {
                    var data = await Read(c).ConfigureAwait(false);
                    return (p.Id, Data: GitHubReader.ForChannel(data, c));
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception)
                { return (p.Id, Data: Datum<IReadOnlyList<ReleaseInfo>>.Missing(channel.Source, "provider de releases indisponível")); }
            })
            .ToList();
        return (await Task.WhenAll(releaseTasks).ConfigureAwait(false)).ToDictionary(x => x.Id, x => x.Data);
    }

    static async Task<Dictionary<string, string?>> ReadAll(RepositoryFileSource files, IEnumerable<string> paths, CancellationToken ct)
    {
        var result = new Dictionary<string, string?>();
        using var gate = new SemaphoreSlim(MaxParallelFiles);
        var tasks = paths.Distinct().Select(async path =>
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try { return (path, Data: await files.ReadTextAsync(path, ct).ConfigureAwait(false)); }
            finally { gate.Release(); }
        }).ToList();
        foreach (var (path, data) in await Task.WhenAll(tasks).ConfigureAwait(false))
            if (data.Value is not null) result[path] = data.Value;
        return result;
    }
}

/// <summary>Cache do último <see cref="HubSnapshot"/> para funcionar offline. Projeção, não autoridade: tudo que volta dele sai com <c>Stale = true</c>.</summary>
public static class SnapshotCache
{
    // One private cache per app process. Serializing writers also lets a new
    // Activity reclaim an interrupted write without deleting a live staging file.
    static readonly object WriteGate = new();

    public static Task SaveAsync(string path, string json, CancellationToken ct) => Task.Run(() =>
    {
        lock (WriteGate)
        {
            ct.ThrowIfCancellationRequested();
            var pending = path + ".next";
            try
            {
                File.WriteAllText(pending, json);
                ct.ThrowIfCancellationRequested();
                if (File.ReadAllText(pending) != json) return;
                ct.ThrowIfCancellationRequested();
                File.Move(pending, path, overwrite: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // A full disk or a read-only directory must not hide the live catalog.
            }
            finally
            {
                try { File.Delete(pending); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
    }, ct);

    public static string Serialize(HubSnapshot snapshot) => JsonSerializer.Serialize(snapshot);

    /// <summary>Conteúdo ausente ou inválido vira <c>null</c> (sem estado anterior), nunca exceção.</summary>
    public static HubSnapshot? Load(string? cached)
    {
        if (string.IsNullOrWhiteSpace(cached)) return null;
        try
        {
            var s = JsonSerializer.Deserialize<HubSnapshot>(cached);
            if (s is null || !HasRequiredData(s)) return null;
            return s with
            {
                Products = s.Products.Select(p => p.AsStale()).ToList(), Stale = true,
                ProductReleases = s.ProductReleases.ToDictionary(p => p.Key, p => p.Value.AsStale()),
                ReleaseChannels = s.ReleaseChannels?.ToDictionary(p => p.Key, p => p.Value.AsStale()),
            };
        }
        catch (JsonException) { return null; }
    }

    // JSON válido pode conter membros obrigatórios ausentes ou nulos. Não deixar uma
    // projeção parcial chegar à tela nem contaminar a escolha do próximo catálogo.
    static bool HasRequiredData(HubSnapshot s) =>
        s.Products is not null && s.Products.All(p => p is
            { Name: not null, Type: not null, Status: not null, Version: not null,
              Repository: not null, PublicUrl: not null } && !string.IsNullOrWhiteSpace(p.Id)) &&
        s.Timeline is { Past: not null, Now: not null, Next: not null, Notes: not null } t &&
        t.Past.All(e => e is not null) && t.Now.All(e => e is not null) &&
        t.Next.All(e => e is not null) && t.Notes.All(n => n is not null) &&
        s.ProductReleases is not null && s.ProductReleases.Values.All(history =>
            history is not null && (history.Value is null || history.Value.All(release =>
                release is not null && !string.IsNullOrWhiteSpace(release.Tag) &&
                (release.Artifacts is null || release.Artifacts.All(asset => asset is not null))))) &&
        (s.ReleaseChannels is null || s.ReleaseChannels.Values.All(channel =>
            channel is not null && (channel.Value is null || channel.Value.Repository is not null)));
}
