namespace Hub.Core;

/// <summary>Uma linha de tela já em texto. A camada de UI só desenha; a decisão do que mostrar (e do que avisar) é testada aqui.</summary>
public sealed record ScreenLine(string Text, string? Detail = null, string? ProductId = null);

public sealed record ScreenSection(string Title, IReadOnlyList<ScreenLine> Lines);

/// <param name="Banner">Aviso de topo quando o que se vê não é uma leitura atual (cache) ou não há nada para mostrar; <c>null</c> quando tudo é atual.</param>
public sealed record HubScreen(string? Banner, IReadOnlyList<ScreenSection> Sections);

/// <summary>Transforma o <see cref="HubSnapshot"/> no que a tela mostra. Puro e sem UI: só texto, sem inventar dado.</summary>
public static class HubScreenBuilder
{
    /// <summary>Quantas entradas cada bloco do Past/Now/Next mostra; o resto vira "… e mais N".</summary>
    public const int MaxLinesPerSection = 15;

    public const string NoDataBanner = "Sem dados: não foi possível ler o Ecosystem e não há estado anterior guardado.";
    public const string StaleBanner = "Mostrando o último estado conhecido: a leitura atual não foi feita.";

    /// <param name="snapshot">O que foi lido (ou carregado do cache); <c>null</c> se nada existe.</param>
    public static HubScreen Build(HubSnapshot? snapshot)
    {
        if (snapshot is null) return new HubScreen(NoDataBanner, []);

        var sections = new List<ScreenSection> { Products(snapshot) };
        if (snapshot.ReleaseChannels is not null) sections.Add(Catalog(snapshot));
        sections.Add(Block("Passado", snapshot.Timeline.Past));
        sections.Add(Block("Agora", snapshot.Timeline.Now));
        sections.Add(Block("Próximo", snapshot.Timeline.Next));
        if (snapshot.Timeline.Notes.Count > 0)
            sections.Add(new ScreenSection("Avisos", snapshot.Timeline.Notes.Select(n => new ScreenLine(n)).ToList()));

        return new HubScreen(snapshot.Stale ? StaleBanner : null, sections);
    }

    public static string LibraryStatus(HubSnapshot? snapshot, DateTime now) => snapshot switch
    {
        null or { Products.Count: 0 } => "Não foi possível carregar os aplicativos.",
        { Stale: true } => "Mostrando a última biblioteca salva.",
        { DistributionProfileUnavailable: true } => "Alguns canais de download estão indisponíveis.",
        _ => $"Aplicativos consultados às {now:HH:mm}."
    };

    /// <summary>Projeção de uso diário; não inclui dados de desenvolvimento, nem com cache antigo.</summary>
    public static HubScreen BuildLibrary(HubSnapshot? snapshot, Func<string, InstalledObservation>? installed = null, bool loading = false)
    {
        if (loading && (snapshot is null || snapshot.Products.Count == 0))
            return new HubScreen(null, []);
        if (snapshot is null || snapshot.Products.Count == 0)
            return new HubScreen("Biblioteca indisponível. Tente atualizar.", []);

        var lines = snapshot.Products.Select(product =>
        {
            var id = product.Id;
            var channel = snapshot.ReleaseChannels?.GetValueOrDefault(id);
            var history = ReleaseHistoryBuilder.Build(snapshot, id);
            var detail = channel?.Value is null || channel.Availability == Availability.NotAvailable ? "Catálogo indisponível."
                : history.State == ReleaseHistoryState.Unavailable ? "Não foi possível consultar as versões publicadas."
                : history.Releases.FirstOrDefault() is { } last
                    ? $"Versão publicada: {last.Release.Tag}" + (last.Release.Prerelease ? " (pré-lançamento)." : ".")
                    : "Nenhuma versão encontrada no canal consultado.";
            if (channel?.Value is not null && (channel.Availability == Availability.Stale || history.State == ReleaseHistoryState.Stale))
                detail += " Mostrando o último estado conhecido.";
            if (snapshot.MigrationReleaseChannels?.GetValueOrDefault(id)?.Value is { } previous)
                detail += $"\nCanal anterior para migração: {previous.TagPrefix}. Preserve a instalação anterior e seus dados.";
            if (installed?.Invoke(id) is { } local)
            {
                detail += "\n" + local.StatusText;
                if (!loading && !snapshot.Stale && history.State == ReleaseHistoryState.Loaded &&
                    local is { State: InstalledObservationState.Verified, VersionCode: > 0 } &&
                    history.Releases is [var current] && current.Release.Artifacts is [{ Route: not null, DirectCode: { } code }] &&
                    code > local.VersionCode)
                    detail += " Atualização disponível.";
            }
            return new ScreenLine(product.Name.Value ?? id, detail, id);
        }).ToList();

        return new HubScreen(snapshot.Stale ? StaleBanner : null, [new ScreenSection("Biblioteca", lines)]);
    }

    static ScreenSection Products(HubSnapshot s)
    {
        if (s.Products.Count == 0)
            return new ScreenSection("Products", [new ScreenLine("Nenhum Product lido de ecosystem.json.")]);

        var lines = s.Products.Select(p =>
        {
            var name = Show(p.Name, p.Id);
            var version = Show(p.Version, "versão indisponível");
            var status = Show(p.Status, "estado indisponível");
            var detail = Release(s, p.Id);
            return new ScreenLine($"{name} · {version} · {status}", detail, p.Id);
        }).ToList();
        return new ScreenSection("Products", lines);
    }

    static ScreenSection Catalog(HubSnapshot s)
    {
        var lines = new List<ScreenLine>();
        foreach (var p in s.Products)
        {
            var name = p.Name.Value ?? p.Id;
            if (!s.ReleaseChannels!.TryGetValue(p.Id, out var channel) || channel.Availability == Availability.NotAvailable || channel.Value is null)
            { lines.Add(new($"{name} — catálogo indisponível", channel?.Note ?? "canal de releases não declarado")); continue; }
            var c = channel.Value;
            if (!s.ProductReleases.TryGetValue(p.Id, out var releases) || releases.Availability == Availability.NotAvailable || releases.Value is null)
            { lines.Add(new($"{name} — releases indisponíveis", $"{releases?.Note ?? "sem leitura do canal"}\nCanal: {c.ReleasesUrl}")); continue; }
            var age = s.Stale || channel.Availability == Availability.Stale || releases.Availability == Availability.Stale
                ? " (último estado conhecido)" : "";
            if (releases.Value.Count == 0)
            { lines.Add(new($"{name} — nenhuma release encontrada{age}", $"{releases.Note}\nCanal: {c.ReleasesUrl}")); continue; }
            foreach (var r in releases.Value.Take(3))
            {
                var details = new List<string>();
                if (releases.Note is not null) details.Add(releases.Note);
                if (!string.IsNullOrEmpty(r.Url)) details.Add($"Release: {r.Url}");
                if (r.Artifacts is null) details.Add("Metadados de artefatos não disponíveis nesta leitura.");
                else
                {
                    var apks = r.Artifacts.Where(a => a.IsAndroidApk).ToList();
                    if (apks.Count == 0) details.Add("Nenhum APK nos metadados disponíveis.");
                    foreach (var a in apks.Take(4))
                    {
                        details.Add($"APK: {a.Name} · {a.Size:N0} bytes");
                        details.Add($"Arquivo: {a.Url}");
                        details.Add(a.Sha256 is null ? "SHA-256 não disponível." : $"SHA-256 informado: {a.Sha256}");
                    }
                    if (apks.Count > 4) details.Add($"… e mais {apks.Count - 4} APK(s).");
                }
                if (r.ArtifactNote is not null) details.Add(r.ArtifactNote);
                lines.Add(new($"{name} · {r.Tag}{(r.Prerelease ? " (pré-lançamento)" : "")}{age}", string.Join("\n", details)));
            }
            if (releases.Value.Count > 3) lines.Add(new($"{name} — mais {releases.Value.Count - 3} release(s) no canal{age}", c.ReleasesUrl));
        }
        if (lines.Count == 0) lines.Add(new("Nenhum Product lido de ecosystem.json."));
        return new("Releases e artefatos", lines);
    }

    /// <summary>Valor do dado; marca o que veio do cache e explicita o que não existe, sem esconder.</summary>
    static string Show(Datum<string> d, string whenMissing) => d.Availability switch
    {
        Availability.Derived => d.Value!,
        Availability.Stale => $"{d.Value} (último estado)",
        _ => whenMissing,
    };

    static string? Release(HubSnapshot s, string productId)
    {
        if (!s.ProductReleases.TryGetValue(productId, out var rel)) return null;
        if (rel.Availability == Availability.NotAvailable || rel.Value is null) return $"releases indisponíveis{(rel.Note is null ? "" : $" ({rel.Note})")}";
        var latest = rel.Value?.FirstOrDefault();
        var age = s.Stale || rel.Availability == Availability.Stale ||
            s.ReleaseChannels?.GetValueOrDefault(productId)?.Availability == Availability.Stale
            ? " (último estado conhecido)" : "";
        return (latest is null ? rel.Note ?? "nenhuma release publicada" : $"última release: {latest.Tag}{(latest.Prerelease ? " (pré-lançamento)" : "")}") + age;
    }

    static ScreenSection Block(string title, IReadOnlyList<TimelineEntry> entries)
    {
        if (entries.Count == 0) return new ScreenSection(title, [new ScreenLine("Nada por aqui.")]);

        var lines = entries.Take(MaxLinesPerSection).Select(e => new ScreenLine($"{e.Id} — {e.Title}", e.Detail)).ToList();
        if (entries.Count > MaxLinesPerSection) lines.Add(new ScreenLine($"… e mais {entries.Count - MaxLinesPerSection}"));
        return new ScreenSection(title, lines);
    }
}
