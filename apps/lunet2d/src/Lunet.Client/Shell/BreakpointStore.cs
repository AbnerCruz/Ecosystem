using System.Text.Json;
using Lunet.Core;

namespace Lunet.Client.Shell;

/// <summary>
/// Breakpoints do editor (L3c-2 parte B): autoridade por arquivo, deslocamento com edição
/// e persistência opcional em <c>.lunet/breakpoints.json</c> quando o jogo tem pasta local.
/// </summary>
public sealed class BreakpointStore
{
    public const string RelativePath = ".lunet/breakpoints.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly Dictionary<string, HashSet<int>> _lines = new(StringComparer.OrdinalIgnoreCase);
    private LunetProject? _project;

    /// <summary>Raised after any change to the set of breakpoints.</summary>
    public event Action? Changed;

    public IReadOnlyDictionary<string, IReadOnlyList<int>> Snapshot()
    {
        var map = new Dictionary<string, IReadOnlyList<int>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, lines) in _lines)
            if (lines.Count > 0) map[path] = lines.OrderBy(l => l).ToArray();
        return map;
    }

    public IReadOnlyList<int> LinesOf(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return _lines.TryGetValue(Normalize(path), out var set)
            ? set.OrderBy(l => l).ToArray()
            : [];
    }

    public bool Has(string path, int line) =>
        line > 0 && _lines.TryGetValue(Normalize(path), out var set) && set.Contains(line);

    /// <summary>Liga ou desliga o breakpoint na linha (1-based). Retorna se ficou ligado.</summary>
    public bool Toggle(string path, int line)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (line < 1) return false;
        path = Normalize(path);
        if (!_lines.TryGetValue(path, out var set))
            _lines[path] = set = [];
        var on = !set.Remove(line);
        if (on) set.Add(line);
        if (set.Count == 0) _lines.Remove(path);
        Persist();
        Changed?.Invoke();
        return on;
    }

    public void Set(string path, IEnumerable<int> lines)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        path = Normalize(path);
        var set = lines.Where(l => l > 0).Distinct().ToHashSet();
        if (set.Count == 0) _lines.Remove(path);
        else _lines[path] = set;
        Persist();
        Changed?.Invoke();
    }

    /// <summary>
    /// Ajusta as linhas depois de um <c>Replace</c> no documento: inserção/remoção acima
    /// desloca; linhas totalmente apagadas perdem o breakpoint.
    /// </summary>
    public void ShiftAfterEdit(string path, string textBefore, int start, int end, string insert)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        path = Normalize(path);
        if (!_lines.TryGetValue(path, out var set) || set.Count == 0) return;

        start = Math.Clamp(start, 0, textBefore.Length);
        end = Math.Clamp(end, start, textBefore.Length);
        insert ??= "";

        var startLine = LineOf(textBefore, start);
        var endLine = end > start ? LineOf(textBefore, end - 1) : startLine;
        var removedNewlines = CountNewlines(textBefore.AsSpan(start, end - start));
        var insertedNewlines = CountNewlines(insert.AsSpan());
        var delta = insertedNewlines - removedNewlines;
        if (delta == 0 && endLine == startLine) return; // edição na mesma linha, sem mudança de contagem

        // Inserção no começo da linha: o conteúdo (e o breakpoint) descem com o delta.
        var insertBeforeLine = end == start && insertedNewlines > 0
            && (start == 0 || textBefore[start - 1] == '\n');

        var next = new HashSet<int>();
        foreach (var line in set)
        {
            if (line < startLine) next.Add(line);
            else if (line > endLine) next.Add(line + delta);
            else if (line == startLine)
                next.Add(insertBeforeLine ? startLine + delta : startLine);
            // linhas estritamente dentro do intervalo removido desaparecem
        }

        if (next.SetEquals(set)) return;
        if (next.Count == 0) _lines.Remove(path);
        else _lines[path] = next;
        Persist();
        Changed?.Invoke();
    }

    public void Bind(LunetProject? project)
    {
        _project = project;
        _lines.Clear();
        if (project is not null) TryLoad(project);
        Changed?.Invoke();
    }

    public void Clear()
    {
        if (_lines.Count == 0 && _project is null) return;
        _lines.Clear();
        _project = null;
        Changed?.Invoke();
    }

    private void Persist()
    {
        if (_project is null || string.IsNullOrEmpty(_project.Directory)) return;
        try
        {
            var payload = Snapshot().ToDictionary(kv => kv.Key, kv => kv.Value.ToArray(), StringComparer.OrdinalIgnoreCase);
            _project.WriteText(RelativePath, JsonSerializer.Serialize(payload, JsonOptions));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ProjectException)
        {
            // Persistência best-effort: a sessão em memória continua válida.
        }
    }

    private void TryLoad(LunetProject project)
    {
        try
        {
            if (!project.Exists(RelativePath)) return;
            var json = project.ReadText(RelativePath);
            var data = JsonSerializer.Deserialize<Dictionary<string, int[]>>(json, JsonOptions);
            if (data is null) return;
            foreach (var (path, lines) in data)
            {
                var set = lines.Where(l => l > 0).ToHashSet();
                if (set.Count > 0) _lines[Normalize(path)] = set;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ProjectException or JsonException)
        {
            // Arquivo ausente ou corrompido: começa vazio.
        }
    }

    private static string Normalize(string path) => path.Replace('\\', '/');

    private static int LineOf(string text, int offset)
    {
        var line = 1;
        offset = Math.Clamp(offset, 0, text.Length);
        for (var i = 0; i < offset; i++)
            if (text[i] == '\n') line++;
        return line;
    }

    private static int CountNewlines(ReadOnlySpan<char> text)
    {
        var n = 0;
        foreach (var c in text) if (c == '\n') n++;
        return n;
    }
}
