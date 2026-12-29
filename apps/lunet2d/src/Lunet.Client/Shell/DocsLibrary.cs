using Lunet.Docs;

namespace Lunet.Client.Shell;

/// <summary>
/// The offline documentation of the shell (P3): the generated API reference, the manual and the guides, read from the
/// client's embedded resources — the same files the previous Android screens ship as assets. Works without internet.
/// </summary>
public static class DocsLibrary
{
    private static readonly Lazy<DocumentationBrowser> Shared = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>A browser with its own history over the shared, loaded documentation.</summary>
    public static DocumentationBrowser NewBrowser() => Shared.Value.NewNavigation();

    /// <summary>The XML-doc summary of an API symbol (Roslyn documentation id), or null. May load: call off the UI thread.</summary>
    public static string? SummaryOf(string documentationId) => Summaries.Value.GetValueOrDefault(documentationId);

    // Its own index: ApiDocumentation builds its index lazily and is read on the UI thread.
    private static readonly Lazy<Dictionary<string, string>> Summaries = new(() =>
    {
        var index = new Dictionary<string, string>(StringComparer.Ordinal);
        void Add(string id, string? summary)
        {
            var plain = (summary ?? "").Replace("`", "", StringComparison.Ordinal).Trim();
            if (plain.Length > 0) index[id] = plain;
        }
        foreach (var type in Shared.Value.Api.Types)
        {
            Add(type.Id, type.Summary);
            foreach (var member in type.Members) Add(member.Id, member.Summary);
        }
        return index;
    }, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>Loads the documentation in the background (it is a few MB of JSON), so the first open is instant.</summary>
    public static Task WarmUpAsync() => Task.Run(() => _ = Shared.Value);

    private static DocumentationBrowser Load()
    {
        var assembly = typeof(DocsLibrary).Assembly;
        string Read(string name)
        {
            using var stream = assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException("Recurso ausente: " + name);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        var guides = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in assembly.GetManifestResourceNames())
            if (name.StartsWith("lunet/guides/", StringComparison.Ordinal) && name.EndsWith(".md", StringComparison.Ordinal))
                guides[Path.GetFileNameWithoutExtension(name["lunet/guides/".Length..])] = Read(name);
        return new DocumentationBrowser(ApiDocumentation.FromJson(Read("lunet/api.json")), guides, ManualCatalog.Read(Read("lunet/manual-catalog.json")));
    }
}
