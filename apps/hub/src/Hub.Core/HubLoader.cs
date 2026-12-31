using System.Text.Json;

namespace Hub.Core;

/// <param name="Repository">Repositório do Ecosystem a ler. Vem da configuração do app: é o ponto de partida, a única coisa que o Hub não pode descobrir sozinho.</param>
/// <param name="Token">Opcional, fornecido em execução (nunca embutido). Sem ele, a API pública limita ~60 requisições/hora.</param>
public sealed record HubOptions(RepositoryRef Repository, string Branch = "main", string? Token = null)
{
    public AbiDistribution? Distribution { get; init; }
}

/// <summary>Tudo o que o Hub mostra, numa leitura. <see cref="Stale"/> = veio do cache (último estado conhecido), não da leitura atual.</summary>
public sealed record HubSnapshot(
    IReadOnlyList<ProductSummary> Products,
    PastNowNext Timeline,
    IReadOnlyDictionary<string, Datum<IReadOnlyList<ReleaseInfo>>> ProductReleases,
    bool Stale,
    IReadOnlyDictionary<string, Datum<ReleaseChannel>>? ReleaseChannels = null,
    bool DistributionProfileUnavailable = false,
    IReadOnlyDictionary<string, Datum<ReleaseChannel>>? MigrationReleaseChannels = null);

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
    public async Task<HubSnapshot> LoadLibraryAsync(CancellationToken ct = default, IReadOnlySet<string>? visiblePackages = null)
    {
        if (_options.Distribution is { } direct)
            return await direct.ReadLibraryAsync(_options.Repository, visiblePackages, ct).ConfigureAwait(false);
        var files = new RepositoryFileSource(_http, _options.Repository, _options.Branch, _options.Token);
        var (products, channels, unavailable, migration) = await ReadLibraryChannels(files, ct, visiblePackages).ConfigureAwait(false);
        var releases = await ReadProductReleases(products, channels, ownReleases: null, ct).ConfigureAwait(false);
        products = products.Where(p => AccountEdition.For(p.Id) is null ||
            releases[p.Id] is { Availability: Availability.Derived, Value.Count: > 0 }).ToArray();
        return new HubSnapshot(products, new PastNowNext([], [], []), releases, Stale: false, channels,
            DistributionProfileUnavailable: unavailable, MigrationReleaseChannels: migration);
    }

    /// <summary>Instalar e Abrir releem o canal, a decisão e o APK publicado, sem confiar no cache da seleção.</summary>
    public async Task<AndroidProductTrust?> LoadInstallationTrustAsync(ArtifactChoice choice,
        IReadOnlySet<string> visiblePackages, CancellationToken ct = default)
    {
        if (choice.Stale || ArtifactDownloader.Ineligible(choice) is not null) return null;
        if (_options.Distribution is { } direct)
            return await direct.TrustAsync(_options.Repository, choice, visiblePackages, ct).ConfigureAwait(false);
        if (choice.Asset.Route is not null) return null;
        var files = new RepositoryFileSource(_http, _options.Repository, _options.Branch, _options.Token);
        var catalog = files.ReadTextAsync("docs/architecture/hub-android-products.json", ct);
        var decisions = files.ReadTextAsync("docs/governance/decisions.json", ct);
        var library = ReadLibraryChannels(files, ct, visiblePackages, catalog, decisions);
        await Task.WhenAll(catalog, decisions, library).ConfigureAwait(false);
        if (library.Result.Channels.GetValueOrDefault(choice.ProductId) is not
                { Availability: Availability.Derived, Value: { } channel }
            || channel != choice.Channel) return null;

        var candidates = InstallationPolicy.CatalogCandidates(catalog.Result)
            .Where(x => x.ProductId == choice.ProductId).Take(2).ToArray();
        if (candidates.Length != 1 || !visiblePackages.Contains(candidates[0].PackageId)) return null;
        var candidate = candidates[0];
        var approved = InstallationPolicy.Approved(candidate, decisions.Result);
        if (approved is null || !InstallationPolicy.MatchesRelease(approved, choice)) return null;

        // Recheck only this Product's current release namespace, not all repositories.
        // A prior verified download or signer approval does not authorize a removed,
        // replaced, draft or ambiguous asset. Do not fall back to cached release metadata.
        var products = library.Result.Products.Where(p => p.Id == choice.ProductId).Take(2).ToArray();
        if (products.Length != 1) return null;
        var releases = await ReadProductReleases(products, library.Result.Channels, ownReleases: null, ct).ConfigureAwait(false);
        if (releases.GetValueOrDefault(choice.ProductId) is not { Availability: Availability.Derived, Value: { } data }) return null;
        var matching = data.Where(r => r.Tag == choice.Tag).Take(2).ToArray();
        if (matching.Length != 1 || matching[0].Artifacts is not { } assets || assets.Count != matching[0].Assets) return null;
        var named = assets.Where(a => a.Name == choice.Asset.Name).Take(2).ToArray();
        if (named.Length != 1 || named[0] != choice.Asset) return null;
        var current = new HubSnapshot(products, new PastNowNext([], [], []), releases, false, library.Result.Channels);
        return ArtifactCatalog.Choices(current).Count(item => item == choice) == 1 ? approved : null;
    }

    async Task<(IReadOnlyList<ProductSummary> Products, Dictionary<string, Datum<ReleaseChannel>> Channels,
        bool Unavailable, Dictionary<string, Datum<ReleaseChannel>> Migration)> ReadLibraryChannels(
        RepositoryFileSource files, CancellationToken ct, IReadOnlySet<string>? visiblePackages,
        Task<Datum<string>>? catalog = null,
        Task<Datum<string>>? decisions = null)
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
                missedDirectPublication |= AccountEdition.For(product.Id) is null;
                channels[product.Id] = Datum<ReleaseChannel>.Missing(entry.Source, "prefixo atual de publicação indisponível");
            }
        }

        // Reserve the display name and download path for a current, explicit account decision.
        foreach (var edition in AndroidQueries.Direct)
        {
            if (!channels.TryGetValue(edition.Product, out var entry)) continue;
            bool admitted = false;
            if (entry.Value?.TagPrefix == edition.Prefix && visiblePackages?.Contains(edition.Package) == true &&
                products.Count(p => p.Id == edition.Product && p.Status.Value == "active") == 1)
            {
                catalog ??= files.ReadTextAsync("docs/architecture/hub-android-products.json", ct);
                decisions ??= files.ReadTextAsync("docs/governance/decisions.json", ct);
                admitted = edition.Approved(entry.Value, InstallationPolicy.CatalogCandidates(await catalog.ConfigureAwait(false)),
                    await decisions.ConfigureAwait(false));
            }
            if (!admitted) channels.Remove(edition.Product);
            products = products.Where(p => p.Id != edition.Product || admitted)
                .Select(p => p.Id == edition.Product ? p with { Name = Datum<string>.From(edition.Name, entry.Source) } : p)
                .ToArray();
        }

        var migration = new Dictionary<string, Datum<ReleaseChannel>>();
        // The automatic release registry remains authoritative for the public development channel.
        // A separate private APK channel is opt-in, with an explicit migration source AND
        // current approval of its distinct package/repository/prefix/certificate tuple.
        if (prefixes is not null && channels.Values.Any(c => c.Value?.TagPrefix is not null))
        {
            var currentCatalog = await (catalog ?? files.ReadTextAsync(
                "docs/architecture/hub-android-products.json", ct)).ConfigureAwait(false);
            var candidates = InstallationPolicy.CatalogCandidates(currentCatalog)
                .GroupBy(t => t.ProductId)
                .Where(g => g.Count() == 1)
                .Select(g => g.Single())
                .Where(t => t is { PublicDevelopmentKey: false, MigrationTagPrefix: { Length: > 0 },
                    ProductId: { Length: > 0 }, TagPrefix: { Length: > 0 } }
                    && t.Repository == _options.Repository.FullName
                    && t.TagPrefix.StartsWith(t.ProductId + "-", StringComparison.Ordinal)
                    && t.TagPrefix.EndsWith("-v", StringComparison.Ordinal)
                    && t.TagPrefix.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '-')
                    && !prefixes.Values.Any(prefix => PrefixesOverlap(prefix, t.TagPrefix))
                    && channels.GetValueOrDefault(t.ProductId) is { Availability: Availability.Derived, Value: { } channel }
                    && channel.Repository.FullName == t.Repository && channel.TagPrefix == t.MigrationTagPrefix)
                .ToArray();
            if (candidates.Length > 0)
            {
                var currentDecisions = await (decisions ?? files.ReadTextAsync(
                    "docs/governance/decisions.json", ct)).ConfigureAwait(false);
                foreach (var candidate in candidates)
                {
                    if (candidates.Any(other => other.ProductId != candidate.ProductId &&
                            PrefixesOverlap(other.TagPrefix, candidate.TagPrefix))
                        || InstallationPolicy.Approved(candidate, currentDecisions) is null) continue;

                    var beta = channels[candidate.ProductId];
                    migration[candidate.ProductId] = beta;
                    channels[candidate.ProductId] = Datum<ReleaseChannel>.From(
                        beta.Value! with { TagPrefix = candidate.TagPrefix },
                        $"{currentCatalog.Source}#{candidate.ProductId}");
                }
            }
        }

        return (products, channels, !DistributionReader.IsCurrentProfile(profile.Result) || missedDirectPublication, migration);
    }

    static bool PrefixesOverlap(string first, string second) =>
        first.StartsWith(second, StringComparison.Ordinal) || second.StartsWith(first, StringComparison.Ordinal);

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
                    var filtered = GitHubReader.ForChannel(data, c);
                    if (AccountEdition.For(p.Id) is { } edition && filtered.Value is { } items)
                        filtered = filtered with { Value = items.GroupBy(r => r.Tag).Where(g => g.Count() == 1)
                            .Select(g => g.Single()).Where(r => edition.Eligible(r, c)).ToArray() };
                    return (p.Id, Data: filtered);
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
                // Old caches may contain the legacy Product under the same id. Never promote it offline.
                Products = s.Products.Where(p => AccountEdition.For(p.Id) is null).Select(p => p.AsStale()).ToList(), Stale = true,
                ProductReleases = s.ProductReleases.ToDictionary(p => p.Key, p => p.Value.AsStale()),
                ReleaseChannels = s.ReleaseChannels?.ToDictionary(p => p.Key, p => p.Value.AsStale()),
                MigrationReleaseChannels = s.MigrationReleaseChannels?.ToDictionary(p => p.Key, p => p.Value.AsStale()),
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
        (s.ReleaseChannels is null || ValidChannels(s.ReleaseChannels)) &&
        (s.MigrationReleaseChannels is null || ValidChannels(s.MigrationReleaseChannels));

    static bool ValidChannels(IReadOnlyDictionary<string, Datum<ReleaseChannel>> channels) =>
        channels.Values.All(channel => channel is not null &&
            (channel.Value is null || channel.Value.Repository is not null));
}
