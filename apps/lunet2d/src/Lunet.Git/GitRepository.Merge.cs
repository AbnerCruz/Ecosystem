using System.Text;
using System.Text.Json;

namespace Lunet.Git;

public sealed partial class GitRepository
{
    private const string MergeStateFile = "lunet-merge.json";
    private static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);

    private sealed class MergeState
    {
        public string Ours { get; set; } = "";
        public string Theirs { get; set; } = "";
        public string Message { get; set; } = "";
        public string TheirsLabel { get; set; } = "";
        public List<string> Touched { get; set; } = [];
        public List<ConflictRecord> Conflicts { get; set; } = [];
    }

    private sealed class ConflictRecord
    {
        public string Path { get; set; } = "";
        public bool IsBinary { get; set; }
        public string? Ours { get; set; }
        public string? Theirs { get; set; }
        public string OursMode { get; set; } = "100644";
        public string TheirsMode { get; set; } = "100644";
        public string? Chosen { get; set; } // ours | theirs | manual
    }

    private string MergeStatePath => Path.Combine(GitDirectory, MergeStateFile);

    /// <summary>Há um merge com conflitos em andamento, aberto por <see cref="MergeWithConflicts"/>.</summary>
    public bool IsMerging => File.Exists(MergeStatePath);

    private void EnsureNotMerging()
    {
        if (IsMerging) throw new GitException("Há um merge em andamento. Conclua ou cancele o merge antes.");
    }

    private void BeginConflictedMerge(ObjectId ours, ObjectId theirs,
        IReadOnlyDictionary<string, (string Mode, ObjectId Id)> baseTree,
        IReadOnlyDictionary<string, (string Mode, ObjectId Id)> ourTree,
        IReadOnlyDictionary<string, (string Mode, ObjectId Id)> theirTree,
        IReadOnlyDictionary<string, (string Mode, ObjectId Id)> merged,
        IReadOnlyList<string> conflicts, string message)
    {
        var state = new MergeState { Ours = ours.Hex, Theirs = theirs.Hex, Message = message, TheirsLabel = "servidor" };
        state.Touched = ourTree.Keys.Concat(merged.Keys).Distinct()
            .Where(p => ourTree.TryGetValue(p, out var a) != merged.TryGetValue(p, out var b) || a != b)
            .Concat(conflicts).Distinct().OrderBy(p => p, StringComparer.Ordinal).ToList();
        foreach (var path in conflicts.OrderBy(p => p, StringComparer.Ordinal))
        {
            var hasOurs = ourTree.TryGetValue(path, out var mine);
            var hasTheirs = theirTree.TryGetValue(path, out var other);
            var hasBase = baseTree.TryGetValue(path, out var origin);
            if (!hasOurs && (File.Exists(WorkPath(path)) || Directory.Exists(WorkPath(path))))
                throw new GitException($"Suas alterações locais seriam perdidas nestes arquivos: {path}. Faça commit ou descarte-as antes.");
            var binary = hasOurs && !IsText(mine.Mode, mine.Id) || hasTheirs && !IsText(other.Mode, other.Id) || hasBase && !IsText(origin.Mode, origin.Id);
            state.Conflicts.Add(new ConflictRecord
            {
                Path = path, IsBinary = binary,
                Ours = hasOurs ? mine.Id.Hex : null, Theirs = hasTheirs ? other.Id.Hex : null,
                OursMode = hasOurs ? mine.Mode : "100644", TheirsMode = hasTheirs ? other.Mode : "100644",
            });
        }

        // ApplyTree recusa antes de gravar quando algo local seria sobrescrito.
        ApplyTree(ourTree, merged);
        try
        {
            SaveMergeState(state);
            File.WriteAllText(Path.Combine(GitDirectory, "MERGE_HEAD"), theirs.Hex + "\n");
            foreach (var record in state.Conflicts.Where(c => !c.IsBinary)) WriteMarkers(state, record);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            RestoreMerge(state);
            throw;
        }
    }

    private bool IsText(string mode, ObjectId id)
    {
        if (mode is "120000" or "160000") return false;
        var data = Objects.Read(id).Data;
        if (Array.IndexOf(data, (byte)0) >= 0) return false;
        try { StrictUtf8.GetCharCount(data); return true; }
        catch (DecoderFallbackException) { return false; }
    }

    private string BlobText(string? hex) => hex is null ? "" : Utf8.GetString(Objects.Read(ObjectId.Parse(hex)).Data);

    private void WriteMarkers(MergeState state, ConflictRecord record)
    {
        var mine = BlobText(record.Ours);
        var other = BlobText(record.Theirs);
        var bom = "";
        if (mine.StartsWith('\uFEFF') || other.StartsWith('\uFEFF'))
        {
            bom = "\uFEFF";
            mine = mine.TrimStart('\uFEFF');
            other = other.TrimStart('\uFEFF');
        }
        var newline = (record.Ours is null ? other : mine).Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var a = SplitLines(mine);
        var b = SplitLines(other);
        var prefix = 0;
        while (prefix < a.Count && prefix < b.Count && a[prefix] == b[prefix]) prefix++;
        var suffix = 0;
        while (suffix < a.Count - prefix && suffix < b.Count - prefix && a[a.Count - 1 - suffix] == b[b.Count - 1 - suffix]) suffix++;

        var text = new StringBuilder(bom);
        void Lines(IEnumerable<string> lines) { foreach (var line in lines) text.Append(line).Append(newline); }
        Lines(a.Take(prefix));
        Lines([$"<<<<<<< minha ({CurrentBranch ?? "HEAD"})"]);
        Lines(a.Skip(prefix).Take(a.Count - prefix - suffix));
        Lines(["======="]);
        Lines(b.Skip(prefix).Take(b.Count - prefix - suffix));
        Lines([">>>>>>> " + state.TheirsLabel]);
        Lines(a.Skip(a.Count - suffix));
        var absolute = WorkPath(record.Path);
        Directory.CreateDirectory(Path.GetDirectoryName(absolute)!);
        File.WriteAllBytes(absolute, Utf8.GetBytes(text.ToString()));
    }

    private static List<string> SplitLines(string text)
    {
        if (text.Length == 0) return [];
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        if (text.EndsWith('\n')) lines.RemoveAt(lines.Count - 1);
        return lines;
    }

    private static Dictionary<string, int> MarkerCounts(string text)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r').TrimStart('\uFEFF');
            if (line == "=======" || line == "<<<<<<<" || line == ">>>>>>>"
                || line.StartsWith("<<<<<<< ", StringComparison.Ordinal) || line.StartsWith(">>>>>>> ", StringComparison.Ordinal))
                counts[line] = counts.GetValueOrDefault(line) + 1;
        }
        return counts;
    }

    /// <summary>Arquivos em conflito do merge atual (vazio quando não há merge).</summary>
    public IReadOnlyList<MergeConflictInfo> Conflicts()
    {
        if (!IsMerging) return [];
        return LoadMergeState().Conflicts.Select(r => new MergeConflictInfo(r.Path, r.IsBinary, IsResolved(r), r.Chosen)).ToList();
    }

    /// <summary>
    /// Verificador de marcadores restantes de um conflito: conta só os marcadores que não existiam em nenhum dos dois lados.
    /// </summary>
    public Func<string, bool> ConflictMarkerCheck(string path)
    {
        var record = LoadMergeState().Conflicts.FirstOrDefault(c => c.Path == path) ?? throw new GitException($"«{path}» não está na lista de conflitos.");
        return MarkerCheck(record);
    }

    private Func<string, bool> MarkerCheck(ConflictRecord record)
    {
        if (record.IsBinary) return _ => false;
        var mine = MarkerCounts(BlobText(record.Ours));
        var other = MarkerCounts(BlobText(record.Theirs));
        return text => MarkerCounts(text).Any(m => m.Value > Math.Max(mine.GetValueOrDefault(m.Key), other.GetValueOrDefault(m.Key)));
    }

    /// <summary>Verdadeiro quando o arquivo de texto ainda tem marcadores de conflito no disco.</summary>
    public bool HasConflictMarkers(string path)
    {
        var absolute = WorkPath(path);
        return File.Exists(absolute) && ConflictMarkerCheck(path)(Utf8.GetString(File.ReadAllBytes(absolute)));
    }

    private bool IsResolved(ConflictRecord record)
    {
        var absolute = WorkPath(record.Path);
        var exists = File.Exists(absolute);
        if (record.IsBinary) return record.Chosen is "ours" or "theirs";
        if (exists && MarkerCheck(record)(Utf8.GetString(File.ReadAllBytes(absolute)))) return false;
        // Sem escolha explícita, só vale se a pessoa tirou os marcadores no editor.
        return record.Chosen is not null || exists;
    }

    /// <summary>Mantém a versão local (a minha) e marca o arquivo como resolvido.</summary>
    public void ResolveOurs(string path) => ResolveSide(path, ours: true);

    /// <summary>Usa a versão do outro lado (servidor) e marca o arquivo como resolvido.</summary>
    public void ResolveTheirs(string path) => ResolveSide(path, ours: false);

    private void ResolveSide(string path, bool ours)
    {
        var state = LoadMergeState();
        var record = state.Conflicts.FirstOrDefault(r => r.Path == path) ?? throw new GitException($"«{path}» não está na lista de conflitos.");
        var hex = ours ? record.Ours : record.Theirs;
        var absolute = WorkPath(path);
        if (hex is null)
        {
            if (File.Exists(absolute)) File.Delete(absolute);
            RemoveEmptyParents(absolute);
        }
        else WriteBlob(absolute, ObjectId.Parse(hex));
        record.Chosen = ours ? "ours" : "theirs";
        SaveMergeState(state);
    }

    /// <summary>Prepara a edição manual: grava os marcadores quando o arquivo ainda não estava em edição manual.</summary>
    public void BeginManualResolution(string path)
    {
        var state = LoadMergeState();
        var record = state.Conflicts.FirstOrDefault(r => r.Path == path) ?? throw new GitException($"«{path}» não está na lista de conflitos.");
        if (record.IsBinary) throw new GitException("Arquivo binário: escolha a minha ou a do servidor.");
        if (record.Chosen is "ours" or "theirs" || !File.Exists(WorkPath(path))) WriteMarkers(state, record);
        record.Chosen = "manual";
        SaveMergeState(state);
    }

    /// <summary>Cria o commit de merge com os dois pais. Recusa enquanto houver conflito sem resolver ou marcadores restantes.</summary>
    public ObjectId CommitMerge(GitSignature author)
    {
        var state = LoadMergeState();
        var ours = ObjectId.Parse(state.Ours);
        var theirs = ObjectId.Parse(state.Theirs);
        if (Head != ours) throw new GitException("A linha mudou durante o merge. Cancele o merge e receba de novo.");
        var pending = state.Conflicts.Where(c => !IsResolved(c)).Select(c => c.Path).ToList();
        if (pending.Count > 0)
            throw new GitException("Ainda há conflitos sem resolver: " + string.Join(", ", pending.Take(5)) + (pending.Count > 5 ? "…" : "") + ".");

        var index = LoadIndex();
        foreach (var entry in index.Entries.Where(WorkFileChanged).Select(e => e.Path).ToList()) StageInto(index, entry);
        foreach (var record in state.Conflicts)
        {
            var absolute = WorkPath(record.Path);
            if (!File.Exists(absolute)) { index.Remove(record.Path); continue; }
            var id = Objects.Write(ObjectType.Blob, File.ReadAllBytes(absolute));
            var mode = record.Chosen == "theirs" || record.Ours is null ? record.TheirsMode : record.OursMode;
            index.Set(EntryFor(record.Path, mode, id));
        }
        SaveIndex(index);
        var commit = CommitTree(WriteTree(index), [ours, theirs], state.Message, author, author);
        ClearMergeState();
        return commit;
    }

    /// <summary>Aborta o merge e devolve os arquivos tocados ao estado anterior; o HEAD não muda.</summary>
    public void AbortMerge() => RestoreMerge(LoadMergeState());

    private void RestoreMerge(MergeState state)
    {
        var before = Flatten(GetCommit(ObjectId.Parse(state.Ours)).Tree);
        var index = LoadIndex();
        foreach (var path in state.Touched)
        {
            var absolute = WorkPath(path);
            if (before.TryGetValue(path, out var entry))
            {
                WriteBlob(absolute, entry.Id);
                index.Set(EntryFor(path, entry.Mode, entry.Id));
            }
            else
            {
                if (File.Exists(absolute)) File.Delete(absolute);
                RemoveEmptyParents(absolute);
                index.Remove(path);
            }
        }
        SaveIndex(index);
        ClearMergeState();
    }

    private void ClearMergeState()
    {
        var head = Path.Combine(GitDirectory, "MERGE_HEAD");
        if (File.Exists(head)) File.Delete(head);
        if (File.Exists(MergeStatePath)) File.Delete(MergeStatePath);
    }

    private void SaveMergeState(MergeState state)
    {
        var temporary = MergeStatePath + ".lock";
        File.WriteAllText(temporary, JsonSerializer.Serialize(state));
        File.Move(temporary, MergeStatePath, overwrite: true);
    }

    private MergeState LoadMergeState()
    {
        if (!IsMerging) throw new GitException("Não há merge em andamento.");
        try { return JsonSerializer.Deserialize<MergeState>(File.ReadAllText(MergeStatePath)) ?? throw new GitException("Estado do merge ilegível."); }
        catch (JsonException) { throw new GitException("Estado do merge ilegível."); }
    }
}
