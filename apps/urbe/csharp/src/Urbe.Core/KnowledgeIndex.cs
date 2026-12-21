using System.Collections.ObjectModel;
using System.Text.RegularExpressions;

namespace Urbe.Core;

public sealed record KnowledgeIndexStats(
    int Documents,
    int Links,
    int Tags,
    int Tokens);

public sealed record KnowledgeIndexedEventArgs(
    int Documents,
    int Links);

public sealed partial class KnowledgeIndex : IDisposable
{
    private readonly DocumentStore _store;
    private readonly Dictionary<string, List<string>> _byTitle =
        new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _byTag =
        new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _outgoing =
        new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _incoming =
        new(StringComparer.Ordinal);
    // Inverted terms can be shared by thousands of documents. A List.Contains
    // per insert made rebuilding the index quadratic (CST-114 / 2,000-note CI).
    // Search explicitly orders its final results by DocumentStore order, so
    // token posting order does not need to be stored as a list.
    private readonly Dictionary<string, HashSet<string>> _tokens =
        new(StringComparer.Ordinal);
    // F4: every name a link can use (title, path with and without the extension, then properties' aliases) and the notes
    // that answer to it; more than one is an ambiguous link. The graph above keeps resolving to one, as before.
    private readonly Dictionary<string, List<string>> _names = new(StringComparer.Ordinal);
    private ProjectTags _projects = ProjectTags.Empty;

    public KnowledgeIndex(DocumentStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _store.Changed += OnDocumentStoreChanged;
        // built at the first question (an Assistente run makes one and may never search)
        _stale = true;
    }

    public event EventHandler<KnowledgeIndexedEventArgs>? Indexed;

    public void Dispose()
    {
        _store.Changed -= OnDocumentStoreChanged;
        GC.SuppressFinalize(this);
    }

    public void Rebuild()
    {
        _stale = false;
        _byTitle.Clear();
        _byTag.Clear();
        _outgoing.Clear();
        _incoming.Clear();
        _tokens.Clear();
        _names.Clear();

        var all = _store.List();
        _projects = ProjectTags.Of(all);
        var aliases = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var document in all.Where(document => ArtifactModel.Linkable(document.Path)))
        {
            Add(_byTitle, document.Title, document.Id);
            aliases[Normalize(document.Title)] = document.Id;
            aliases[Normalize(ArtifactModel.WithoutNoteExtension(document.Path))] = document.Id;
            aliases[Normalize(document.Path)] = document.Id;
            Add(_names, document.Title, document.Id);
            Add(_names, ArtifactModel.WithoutNoteExtension(document.Path), document.Id);
            Add(_names, document.Path, document.Id);
        }

        // the aliases of the properties (aliases: [a, b]): a link written with one reaches the note, after titles and paths
        foreach (var document in all.Where(document => ArtifactModel.Linkable(document.Path) && document.Content.StartsWith("---", StringComparison.Ordinal)))
            foreach (var alias in NoteProperties.AliasesOf(document.Content))
            {
                aliases.TryAdd(Normalize(alias), document.Id);
                if (!_names.ContainsKey(Normalize(alias))) Add(_names, alias, document.Id);
            }

        foreach (var document in all)
        {
            foreach (var tag in document.Tags)
                Add(_byTag, tag, document.Id);
            // the tags of the project the note is in (DEC-0058): found by tag like its own
            foreach (var inherited in _projects.For(document.Path, document.Content, document.Tags))
                Add(_byTag, inherited.Tag, document.Id);

            var outgoing = new HashSet<string>(StringComparer.Ordinal);
            foreach (var raw in document.Links)
            {
                if (!aliases.TryGetValue(Normalize(raw), out var target))
                    continue;

                outgoing.Add(target);
                Add(_incoming, target, document.Id);
            }

            _outgoing[document.Id] = outgoing;

            var text = (document.Title + " " + document.Path + " " + document.Content)
                .ToLowerInvariant();
            var seenWords = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match match in TokenRegex().Matches(text))
            {
                var word = match.Value;
                if (!seenWords.Add(word)) continue;
                if (!_tokens.TryGetValue(word, out var ids))
                    _tokens[word] = ids = new HashSet<string>(StringComparer.Ordinal);
                ids.Add(document.Id);
            }
        }

        Indexed?.Invoke(
            this,
            new KnowledgeIndexedEventArgs(
                all.Count,
                _outgoing.Values.Sum(set => set.Count)));
    }

    public IReadOnlyList<UrbeDocument> Backlinks(string? idOrPath)
    {
        Fresh();
        var document = _store.Get(idOrPath);
        if (document is null)
            return Array.Empty<UrbeDocument>();

        return Resolve(_incoming.GetValueOrDefault(Normalize(document.Id)));
    }

    public IReadOnlyList<UrbeDocument> Links(string? idOrPath)
    {
        Fresh();
        var document = _store.Get(idOrPath);
        if (document is null)
            return Array.Empty<UrbeDocument>();

        if (!_outgoing.TryGetValue(document.Id, out var ids))
            return Array.Empty<UrbeDocument>();

        return Array.AsReadOnly(
            ids.Select(id => _store.Get(id))
                .Where(document => document is not null)
                .Cast<UrbeDocument>()
                .ToArray());
    }

    /// <summary>
    /// F4: the links of a note that do not lead to exactly one note: a wiki link or a Markdown link to a note that is not in
    /// the vault (<see cref="BrokenLinkReason.Missing"/>), or a wiki link whose name more than one note answers to
    /// (<see cref="BrokenLinkReason.Ambiguous"/>, with the candidates). Links to other files (an image, a PDF) are not
    /// judged here: this index knows the notes only. The text of the note is not changed.
    /// </summary>
    public IReadOnlyList<BrokenLink> Unresolved(string? idOrPath)
    {
        Fresh();
        if (_store.Get(idOrPath) is not { } document) return [];
        var broken = new List<BrokenLink>();
        foreach (var site in DocumentModel.ParseLinkSites(document.Content))
        {
            if (BrokenLinks.IsOtherFile(site.Target)) continue;
            var ids = _names.GetValueOrDefault(Normalize(site.Target));
            if (ids is null || ids.Count == 0) broken.Add(new BrokenLink(BrokenLinkKind.Wiki, site.Target, BrokenLinkReason.Missing, [], site.Line, site.Embed));
            else if (ids.Count > 1)
                broken.Add(new BrokenLink(BrokenLinkKind.Wiki, site.Target, BrokenLinkReason.Ambiguous,
                    ids.Select(id => _store.Get(id)?.Path).OfType<string>().Order(StringComparer.Ordinal).ToArray(), site.Line, site.Embed));
        }
        if (ArtifactModel.IsNote(document.Path))
            foreach (var target in LinkRename.MarkdownTargets(document.Content, document.Path))
            {
                if (!ArtifactModel.IsNote(target.Target)) continue;
                if (target.Candidates.Any(c => _store.Get(c) is not null)) continue;
                broken.Add(new BrokenLink(BrokenLinkKind.Markdown, target.Target, BrokenLinkReason.Missing, [], target.Line, false));
            }
        return broken;
    }

    /// <summary>The folder notes that give tags to what is inside their folders (DEC-0058).</summary>
    public ProjectTags Projects { get { Fresh(); return _projects; } }

    /// <summary>The tags a note inherits from its project, with where each comes from.</summary>
    public IReadOnlyList<InheritedTag> Inherited(string? idOrPath) =>
        _store.Get(idOrPath) is { } document ? Projects.For(document.Path, document.Content, document.Tags) : [];

    /// <summary>Own tags and then the inherited ones.</summary>
    public IReadOnlyList<string> EffectiveTags(string? idOrPath) =>
        _store.Get(idOrPath) is { } document ? Projects.Effective(document) : [];

    public IReadOnlyList<UrbeDocument> Tagged(string? tag)
    {
        Fresh();
        return Resolve(_byTag.GetValueOrDefault(Normalize(tag)));
    }

    public IReadOnlyList<UrbeDocument> Search(string? query, int? limit = null)
    {
        Fresh();
        var q = Normalize(query);
        var max = limit.GetValueOrDefault(50);
        if (max == 0)
            max = 50;

        var all = _store.List();
        if (q.Length == 0)
            return SliceLikeJavaScript(all, max);

        var terms = TokenRegex()
            .Matches(q)
            .Select(match => match.Value)
            .ToArray();

        var scores = new Dictionary<string, int>(StringComparer.Ordinal);
        var order = all
            .Select((document, index) => (document.Id, index))
            .ToDictionary(pair => pair.Id, pair => pair.index, StringComparer.Ordinal);

        foreach (var document in all)
        {
            var haystack = (document.Title + " " + document.Path).ToLowerInvariant();
            if (haystack.Contains(q, StringComparison.Ordinal))
                scores[document.Id] = scores.GetValueOrDefault(document.Id) + 10;
        }

        foreach (var term in terms)
        {
            if (!_tokens.TryGetValue(term, out var ids))
                continue;

            foreach (var id in ids)
                scores[id] = scores.GetValueOrDefault(id) + 1;
        }

        var ranked = scores
            .OrderByDescending(pair => pair.Value)
            .ThenBy(pair => order.GetValueOrDefault(pair.Key, int.MaxValue))
            .Select(pair => _store.Get(pair.Key))
            .Where(document => document is not null)
            .Cast<UrbeDocument>()
            .ToArray();

        return SliceLikeJavaScript(ranked, max);
    }

    public KnowledgeIndexStats Stats()
    {
        Fresh();
        return new(
            _store.List().Count,
            _outgoing.Values.Sum(set => set.Count),
            _byTag.Count,
            _tokens.Count);
    }

    public IReadOnlyDictionary<string, IReadOnlyList<string>> Titles
    {
        get { Fresh(); return Snapshot(_byTitle); }
    }

    public IReadOnlyDictionary<string, IReadOnlyList<string>> Tags
    {
        get { Fresh(); return Snapshot(_byTag); }
    }

    // A change only marks the index stale; the next question rebuilds it. Rebuilding on every change ran the whole
    // vault's indexing on the UI thread at each autosave and each note an agent wrote while a run held an index
    // (CST-148: "Urbe não está respondendo" during AI work).
    private bool _stale;

    private void OnDocumentStoreChanged(
        object? sender,
        DocumentStoreChangedEventArgs args) =>
        _stale = true;

    private void Fresh()
    {
        if (_stale) Rebuild();
    }

    private IReadOnlyList<UrbeDocument> Resolve(IEnumerable<string>? ids)
    {
        if (ids is null)
            return Array.Empty<UrbeDocument>();

        return Array.AsReadOnly(
            ids.Select(id => _store.Get(id))
                .Where(document => document is not null)
                .Cast<UrbeDocument>()
                .ToArray());
    }

    private static string Normalize(string? value) =>
        (value ?? string.Empty).Trim().ToLowerInvariant();

    private static void Add(
        IDictionary<string, List<string>> map,
        string? key,
        string value)
    {
        var normalized = Normalize(key);
        if (normalized.Length == 0)
            return;

        if (!map.TryGetValue(normalized, out var values))
        {
            values = [];
            map[normalized] = values;
        }

        if (!values.Contains(value, StringComparer.Ordinal))
            values.Add(value);
    }

    private static IReadOnlyList<UrbeDocument> SliceLikeJavaScript(
        IReadOnlyList<UrbeDocument> source,
        int end)
    {
        var count = end >= 0
            ? Math.Min(end, source.Count)
            : Math.Max(0, source.Count + end);

        return Array.AsReadOnly(source.Take(count).ToArray());
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<string>> Snapshot(
        IReadOnlyDictionary<string, List<string>> source)
    {
        var copy = source.ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlyList<string>)Array.AsReadOnly(pair.Value.ToArray()),
            StringComparer.Ordinal);
        return new ReadOnlyDictionary<string, IReadOnlyList<string>>(copy);
    }

    [GeneratedRegex(
        @"[\p{L}\p{N}_-]{2,}",
        RegexOptions.CultureInvariant)]
    private static partial Regex TokenRegex();
}
