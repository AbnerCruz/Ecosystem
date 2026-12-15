using Urbe.Core.Mutation;
using Urbe.Core.Semantics;

namespace Urbe.Core.Tests;

/// <summary>ADR-0056: rename and anchoring go through the verified mutation path (history, revision guard, rollback), never on read.</summary>
public sealed class SemanticMutationTests
{
    private const string Decl = "# Personagens\n\n@PersonagemA = Claudio ^sym-aaaa1111\n";
    private const string Use = "# Capítulo\n\n@PersonagemA chegou.\n";

    private sealed class Host : INoteMutationHost
    {
        public Dictionary<string, string> Disk { get; } = new(StringComparer.Ordinal);
        public LegacyHistory HistoryStore { get; } = new();
        public string? FailOn { get; set; }
        public int Writes { get; private set; }
        public bool Writable => true;
        public long NowMs { get; set; } = 1_800_000_000_000;
        public LegacyHistory? History => HistoryStore;
        public Host Note(string path, string text) { Disk[path] = text; return this; }
        public string? PersistedContent(string path) => Disk.GetValueOrDefault(path);
        public string? DocumentId(string path) => "id:" + path;
        public void MarkHistoryDirty() { }
        public Task PersistHistoryAsync() => Task.CompletedTask;
        public Task WriteExistingAsync(string path, string content)
        {
            if (path == FailOn) throw new IOException("disco cheio");
            Writes++; Disk[path] = content; return Task.CompletedTask;
        }
        public Task CreateAsync(string path, string content) { Disk[path] = content; return Task.CompletedTask; }
        public Task TrashAsync(string path) => Task.CompletedTask;
        public void Applied(MutationRecord record, string content) { }
    }

    private static SemanticIndex Index(Host h) => SemanticIndex.Build(h.Disk.Select(d => new SemanticNote("id:" + d.Key, d.Key, d.Value)));

    [Fact]
    public async Task RenameWritesEveryNoteThroughTheMutationPathAndUndoes()
    {
        var host = new Host().Note("Pers.md", Decl).Note("Cap.md", Use);
        var svc = new NoteMutationService(host);
        var records = new List<MutationRecord>();
        svc.Mutated += records.Add;
        var (result, plan) = await SemanticMutations.RenameAsync(svc, Index(host), "id:Pers.md/sym-aaaa1111", "Protagonista", MutationActor.Person, host.Disk.GetValueOrDefault);
        Assert.True(result.Ok, result.Message);
        Assert.Equal(2, records.Count);
        Assert.Equal("# Personagens\n\n@Protagonista = Claudio ^sym-aaaa1111\n", host.Disk["Pers.md"]);
        Assert.Equal("# Capítulo\n\n@Protagonista chegou.\n", host.Disk["Cap.md"]);
        Assert.Equal(2, host.HistoryStore.List("id:Cap.md").Count + host.HistoryStore.List("id:Pers.md").Count);
        // undo, through the same path
        var undo = await SemanticMutations.ApplyAsync(svc, plan.Inverse(), MutationActor.Person, host.Disk.GetValueOrDefault);
        Assert.True(undo.Ok, undo.Message);
        Assert.Equal(Decl, host.Disk["Pers.md"]);
        Assert.Equal(Use, host.Disk["Cap.md"]);
    }

    [Fact]
    public async Task ANoteThatChangedRefusesTheWholePlanBeforeWritingAnything()
    {
        var host = new Host().Note("Pers.md", Decl).Note("Cap.md", Use);
        var svc = new NoteMutationService(host);
        var index = Index(host);
        host.Disk["Cap.md"] = Use + "mais\n";
        var (result, _) = await SemanticMutations.RenameAsync(svc, index, "id:Pers.md/sym-aaaa1111", "Outro", MutationActor.Person, host.Disk.GetValueOrDefault);
        Assert.False(result.Ok);
        Assert.Equal(0, host.Writes);
        Assert.Equal(Decl, host.Disk["Pers.md"]);
    }

    [Fact]
    public async Task AFailureMidwayPutsTheWrittenNotesBack()
    {
        var host = new Host().Note("Pers.md", Decl).Note("Cap.md", Use);
        host.FailOn = "Pers.md";   // Cap.md is written first (paths in order), Pers.md fails
        var svc = new NoteMutationService(host);
        var (result, _) = await SemanticMutations.RenameAsync(svc, Index(host), "id:Pers.md/sym-aaaa1111", "Outro", MutationActor.Person, host.Disk.GetValueOrDefault);
        Assert.False(result.Ok);
        Assert.True(result.RolledBack);
        Assert.Equal(Use, host.Disk["Cap.md"]);
        Assert.Equal(Decl, host.Disk["Pers.md"]);
    }

    [Fact]
    public async Task ARefusedPlanWritesNothing()
    {
        var host = new Host().Note("Pers.md", Decl);
        var svc = new NoteMutationService(host);
        var (result, plan) = await SemanticMutations.RenameAsync(svc, Index(host), "id:Pers.md/sym-aaaa1111", "1ruim", MutationActor.Person, host.Disk.GetValueOrDefault);
        Assert.False(result.Ok);
        Assert.Equal(SemanticRefusal.InvalidName, plan.Refusal);
        Assert.Equal(0, host.Writes);
    }

    [Fact]
    public async Task AnchoringAddsTheMarkerOnceThroughTheMutationPath()
    {
        const string text = "# Nota\n\n@Heroi = Claudio\n\n@Heroi entrou.\n";
        var host = new Host().Note("N.md", text);
        var svc = new NoteMutationService(host);
        var n = 0;
        Assert.True(await SemanticMutations.AnchorAsync(svc, "N.md", text, MutationActor.Person, () => "sym-test000" + n++));
        Assert.Equal("# Nota\n\n@Heroi = Claudio ^sym-test0000\n\n@Heroi entrou.\n", host.Disk["N.md"]);
        Assert.Equal(1, host.Writes);
        // nothing left to anchor: no second write
        Assert.False(await SemanticMutations.AnchorAsync(svc, "N.md", host.Disk["N.md"], MutationActor.Person));
        Assert.Equal(1, host.Writes);
    }

    [Fact]
    public async Task AnchoringSkipsNotesWithoutDeclarationsOrWithSealsOrThatMoved()
    {
        var host = new Host().Note("A.md", "Sem declaração @x\n").Note("B.md", "@Y = 1\n");
        var svc = new NoteMutationService(host);
        Assert.False(await SemanticMutations.AnchorAsync(svc, "A.md", "Sem declaração @x\n", MutationActor.Person));
        // the text given is not the note on disk: refused by the revision guard
        Assert.False(await SemanticMutations.AnchorAsync(svc, "B.md", "@Y = 2\n", MutationActor.Person));
        Assert.Equal(0, host.Writes);
    }
}
