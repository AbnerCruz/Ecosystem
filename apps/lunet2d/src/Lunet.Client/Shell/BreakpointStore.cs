using System.Text.Json;
using Lunet.Core;

namespace Lunet.Client.Shell;

/// <summary>
/// Breakpoints do editor (L3c-2 parte B): autoridade por arquivo, deslocamento com edição
/// e persistência em <c>.lunet/breakpoints.json</c> quando o jogo tem pasta local.
/// </summary>
public sealed class BreakpointStore
{
    public const string RelativePath = ".lunet/breakpoints.json";

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly Dictionary<string, HashSet<int>> _lines = new(StringComparer.OrdinalIgnoreCase);
    private LunetProject? _project;
    private bool _dirty;

    /// <summary>Raised after any change to the set of breakpoints.</summary>
    public event Action? Changed;

    public IReadOnlyDictionary<string, IReadOnlyList<int>> Snapshot() =>
        _lines.Where(kv => kv.Value.Count > 0)
            .ToDictionary(kv => kv.Key, kv => (IReadOnlyList<int>)kv.Value.OrderBy(l => l).ToArray(), StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<int> LinesOf(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return _lines.TryGetValue(Normalize(path), out var set) ? set.OrderBy(l => l).ToArray() : [];
    }

    public bool Has(string path, int line) =>
        line > 0 && _lines.TryGetValue(Normalize(path), out var set) && set.Contains(line);

    /// <summary>Liga ou desliga o breakpoint na linha (1-based). Retorna se ficou ligado.</summary>
    public bool Toggle(string path, int line)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (line < 1) return false;
        path = Normalize(path);
        if (!_lines.TryGetValue(path, out var set)) _lines[path] = set = [];
        var on = !set.Remove(line);
        if (on) set.Add(line);
        if (set.Count == 0) _lines.Remove(path);
        Commit(persist: true);
        return on;
    }

    public void Set(string path, IEnumerable<int> lines)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        path = Normalize(path);
        var set = lines.Where(l => l > 0).ToHashSet();
        if (set.Count == 0) _lines.Remove(path);
        else _lines[path] = set;
        Commit(persist: true);
    }

    /// <summary>Um arquivo ou pasta foi renomeado (<paramref name="to"/>) ou apagado (null).</summary>
    public void Moved(string from, string? to)
    {
        from = Normalize(from);
        var affected = _lines.Keys.Where(p => p.Equals(from, StringComparison.OrdinalIgnoreCase)
            || p.StartsWith(from + "/", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (affected.Length == 0) return;
        foreach (var path in affected)
        {
            var set = _lines[path];
            _lines.Remove(path);
            if (to is not null) _lines[Normalize(to) + path[from.Length..]] = set;
        }
        Commit(persist: true);
    }

    /// <summary>
    /// Ajusta as linhas depois de trocar [start, end) de <paramref name="textBefore"/> por <paramref name="insert"/>:
    /// linhas inseridas ou removidas acima deslocam o breakpoint; uma linha apagada perde o seu.
    /// A gravação em disco fica para <see cref="Flush"/>, junto com o salvamento do código.
    /// </summary>
    public bool ShiftAfterEdit(string path, string textBefore, int start, int end, string insert)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        path = Normalize(path);
        if (!_lines.TryGetValue(path, out var set) || set.Count == 0) return false;

        start = Math.Clamp(start, 0, textBefore.Length);
        end = Math.Clamp(end, start, textBefore.Length);
        insert ??= "";

        // Substituições do documento inteiro (formatar, substituir tudo) só mexem no trecho que mudou.
        var removed = textBefore.AsSpan(start, end - start);
        var added = insert.AsSpan();
        var prefix = removed.CommonPrefixLength(added);
        start += prefix;
        removed = removed[prefix..];
        added = added[prefix..];
        var suffix = 0;
        while (suffix < removed.Length && suffix < added.Length && removed[^(suffix + 1)] == added[^(suffix + 1)]) suffix++;
        removed = removed[..^suffix];
        added = added[..^suffix];
        end = start + removed.Length;

        var removedNewlines = removed.Count('\n');
        var insertedNewlines = added.Count('\n');
        if (removedNewlines == 0 && insertedNewlines == 0) return false;
        var delta = insertedNewlines - removedNewlines;

        var startLine = textBefore.AsSpan(0, start).Count('\n') + 1;
        var endLine = startLine + removedNewlines;
        var lineStart = start == 0 ? 0 : textBefore.LastIndexOf('\n', start - 1) + 1;
        var atLineStart = textBefore.AsSpan(lineStart, start - lineStart).IsWhiteSpace();

        Dictionary<int, int>? region = null;
        if (removedNewlines > 0 && added.Length > 0)
            region = MapRegion(textBefore, lineStart, start, end, added);

        var next = new HashSet<int>();
        foreach (var line in set)
        {
            if (line < startLine) next.Add(line);
            else if (line > endLine) next.Add(line + delta);
            else if (region is not null)
            {
                if (region.TryGetValue(line - startLine, out var mapped)) next.Add(startLine + mapped);
            }
            else if (line == startLine)
            {
                if (removedNewlines == 0) next.Add(atLineStart ? startLine + insertedNewlines : startLine);
                else if (!atLineStart) next.Add(startLine);
            }
            else if (line == endLine) next.Add(startLine + insertedNewlines);
        }

        if (next.SetEquals(set)) return false;
        if (next.Count == 0) _lines.Remove(path);
        else _lines[path] = next;
        Commit(persist: false);
        return true;
    }

    /// <summary>Casa as linhas antigas do trecho substituído com as novas, ignorando espaços.</summary>
    private static Dictionary<int, int> MapRegion(string text, int lineStart, int start, int end, ReadOnlySpan<char> added)
    {
        var lineEnd = text.IndexOf('\n', end);
        if (lineEnd < 0) lineEnd = text.Length;
        var before = text[lineStart..lineEnd].Split('\n');
        var after = string.Concat(text.AsSpan(lineStart, start - lineStart), added, text.AsSpan(end, lineEnd - end)).Split('\n');
        static string Key(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));
        var oldKeys = before.Select(Key).ToArray();
        var newKeys = after.Select(Key).ToArray();

        var map = new Dictionary<int, int>();
        var cursor = 0;
        for (var i = 0; i < oldKeys.Length; i++)
        {
            var found = -1;
            if (oldKeys[i].Length > 0)
                for (var j = cursor; j < newKeys.Length && j <= cursor + 64; j++)
                    if (newKeys[j] == oldKeys[i]) { found = j; break; }
            if (found >= 0)
            {
                map[i] = found;
                cursor = found + 1;
            }
            else if (oldKeys.Length == newKeys.Length) map[i] = i;
            else if (i == 0 || i == oldKeys.Length - 1) map[i] = i == 0 ? 0 : newKeys.Length - 1;
        }
        return map;
    }

    public void Bind(LunetProject? project)
    {
        Flush();
        _project = project;
        _lines.Clear();
        if (project is not null) TryLoad(project);
        Changed?.Invoke();
    }

    public void Clear()
    {
        Flush();
        if (_lines.Count == 0 && _project is null) return;
        _lines.Clear();
        _project = null;
        Changed?.Invoke();
    }

    private void Commit(bool persist)
    {
        _dirty = true;
        if (persist) Flush();
        Changed?.Invoke();
    }

    /// <summary>Grava os breakpoints no projeto local, se mudaram.</summary>
    public void Flush()
    {
        if (!_dirty) return;
        _dirty = false;
        if (_project is null || string.IsNullOrEmpty(_project.Directory)) return;
        try
        {
            var payload = Snapshot().OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .ToDictionary(kv => kv.Key, kv => kv.Value.ToArray());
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
            var data = JsonSerializer.Deserialize<Dictionary<string, int[]?>>(project.ReadText(RelativePath), JsonOptions);
            if (data is null) return;
            foreach (var (path, lines) in data)
            {
                if (string.IsNullOrWhiteSpace(path) || lines is null) continue;
                var set = lines.Where(l => l > 0).ToHashSet();
                if (set.Count > 0) _lines[Normalize(path)] = set;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ProjectException or JsonException or ArgumentException)
        {
            // Arquivo ausente ou corrompido: começa vazio.
        }
    }

    private static string Normalize(string path) => path.Replace('\\', '/');
}
