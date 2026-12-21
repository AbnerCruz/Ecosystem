namespace Hub.Core;

/// <param name="Show">O que a tela mostra; <c>null</c> quando não há nada (nem leitura atual nem estado anterior).</param>
/// <param name="ToCache">Conteúdo a gravar no cache, ou <c>null</c> quando o cache não deve mudar.</param>
public sealed record SnapshotChoice(HubSnapshot? Show, string? ToCache);

/// <summary>
/// Decide o que o app mostra e o que guarda, sem UI (para ser testado sem aparelho). Uma leitura que não conseguiu nem o
/// <c>ecosystem.json</c> não é "estado": ela nunca sobrescreve o último estado bom, e o último estado bom (marcado como tal)
/// vale mais para o proprietário do que uma tela vazia.
/// </summary>
public static class SnapshotPolicy
{
    public static SnapshotChoice Choose(HubSnapshot? fresh, string? cachedJson) =>
        ChooseWithPrevious(fresh, SnapshotCache.Load(cachedJson));

    /// <summary>
    /// Lê e decodifica o cache uma vez fora da UI. A prévia volta ao contexto do chamador.
    /// Sem consulta (transferência em andamento), só devolve a projeção local.
    /// Fresh mantém a resposta original separada do histórico reaproveitado.
    /// </summary>
    public static async Task<(HubSnapshot? Fresh, SnapshotChoice Choice)> LoadLibraryAsync(
        Func<string?> readCache, Func<CancellationToken, Task<HubSnapshot>>? fetch,
        Action<HubSnapshot>? preview, CancellationToken ct)
    {
        var previous = await Task.Run(() =>
        {
            try { return SnapshotCache.Load(readCache()); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
        }, ct);
        ct.ThrowIfCancellationRequested();
        if (fetch is null) return (null, new SnapshotChoice(previous, null));
        if (previous is not null) preview?.Invoke(previous);
        ct.ThrowIfCancellationRequested();

        HubSnapshot? fresh = null;
        try { fresh = await Task.Run(() => fetch(ct), ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception error) when (error is not OutOfMemoryException) { /* manter a última leitura */ }
        ct.ThrowIfCancellationRequested();
        var choice = await Task.Run(() => ChooseWithPrevious(fresh, previous), ct);
        ct.ThrowIfCancellationRequested();
        return (fresh, choice);
    }

    static SnapshotChoice ChooseWithPrevious(HubSnapshot? fresh, HubSnapshot? cachedHistory)
    {
        if (fresh is { Products.Count: > 0 })
        {
            // Sem perfil atual válido não sabemos se os canais mudaram. Mostre a
            // indisponibilidade sem reusar um canal antigo nem apagar o último cache.
            if (fresh.DistributionProfileUnavailable && cachedHistory is { DistributionProfileUnavailable: false })
                return new SnapshotChoice(fresh, null);

            // Uma falha parcial não apaga releases confiáveis; nunca cruza canais ou transforma vazio válido em fallback.
            if (cachedHistory is not null)
            {
                var releases = fresh.ProductReleases.ToDictionary(x => x.Key, x => x.Value);
                foreach (var (id, failed) in fresh.ProductReleases)
                    if (failed.Availability == Availability.NotAvailable &&
                        fresh.ReleaseChannels?.GetValueOrDefault(id) is { Availability: Availability.Derived, Value: { } channel } &&
                        cachedHistory.ReleaseChannels?.GetValueOrDefault(id)?.Value == channel &&
                        cachedHistory.ProductReleases.GetValueOrDefault(id) is { Value: not null, Availability: not Availability.NotAvailable } saved)
                        releases[id] = saved.AsStale() with { Note = "Último histórico conhecido; consulta atual indisponível: " + failed.Note };
                fresh = fresh with { ProductReleases = releases };
            }
            return new SnapshotChoice(fresh, SnapshotCache.Serialize(fresh));
        }

        if (cachedHistory is { } previous)
            return new SnapshotChoice(previous, null);

        // Sem estado anterior: mostra o que a leitura trouxe (as notas explicam o que falhou) em vez de esconder.
        return new SnapshotChoice(fresh, null);
    }
}
