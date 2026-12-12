using Urbe.Core.Mutation;

namespace Urbe.Core.Tests.Mutation;

/// <summary>NUM-R16: one mutation path, the editor's invariants whoever asks.</summary>
public sealed class NoteMutationServiceTests
{
    private const long At = 1_800_000_000_000;

    /// <summary>An in-memory vault with a failure switch; the disk is <see cref="Disk"/>.</summary>
    private sealed class FakeHost : INoteMutationHost
    {
        public Dictionary<string, string> Disk { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> Memory { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> Trash { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> Ids { get; } = new(StringComparer.Ordinal);
        public LegacyHistory HistoryStore { get; } = new();
        public bool Writable { get; set; } = true;
        public bool FailWrites { get; set; }
        public int HistoryPersists { get; private set; }
        public bool HistoryDirty { get; private set; }
        public long NowMs { get; set; } = At;
        public LegacyHistory? History => HistoryStore;
        public List<MutationRecord> Applications { get; } = [];

        public FakeHost Note(string path, string content)
        {
            Disk[path] = content; Memory[path] = content; Ids[path] = "id-" + Ids.Count;
            return this;
        }

        public string? PersistedContent(string path) => Memory.GetValueOrDefault(path);
        public string? DocumentId(string path) => Ids.GetValueOrDefault(path);
        public void MarkHistoryDirty() => HistoryDirty = true;
        public Task PersistHistoryAsync() { HistoryPersists++; return Task.CompletedTask; }
        public Task WriteExistingAsync(string path, string content)
        {
            if (FailWrites) throw new IOException("disco cheio");
            Disk[path] = content;
            return Task.CompletedTask;
        }
        public Task CreateAsync(string path, string content)
        {
            if (FailWrites) throw new IOException("disco cheio");
            Disk[path] = content;
            return Task.CompletedTask;
        }
        public Task TrashAsync(string path)
        {
            Trash[path] = Disk[path];
            HistoryStore.CaptureRemoved(new UrbeDocument(Ids[path], path, path, Disk[path], new Dictionary<string, string>(), [], [], null, null, 0), NowMs);
            Disk.Remove(path); Memory.Remove(path);
            return Task.CompletedTask;
        }
        public void Applied(MutationRecord record, string content)
        {
            Memory[record.Path] = content;
            if (!Ids.ContainsKey(record.Path)) Ids[record.Path] = "id-" + Ids.Count;
            Applications.Add(record);
        }
    }

    private static string Seal(string model) => "{ia:\"" + model + "\"}";

    [Fact]
    public async Task TheSameMutationByEditorPluginAndAssistantLeavesTheSameAuditableRecord()
    {
        const string before = "Primeira linha\n", after = "Primeira linha\nSegunda linha\n";
        var actors = new[] { MutationActor.Person, MutationActor.Plugin("relogio"), MutationActor.Assistant("Luna") };
        var results = new List<(MutationRecord Record, LegacyHistory.Revision Version, MutationRecord Event, string Disk)>();
        foreach (var actor in actors)
        {
            var host = new FakeHost().Note("Notas/A.md", before);
            var service = new NoteMutationService(host);
            MutationRecord? seen = null;
            service.Mutated += r => seen = r;
            var record = await service.ApplyAsync(new("Notas/A.md", after, actor, MutationMode.Update, NoteRevision.Of(before), SealsManagedByEngine: true));
            var version = Assert.Single(host.HistoryStore.List(host.Ids["Notas/A.md"]));
            Assert.True(host.HistoryDirty);
            Assert.Equal(1, host.HistoryPersists);
            results.Add((record, version, seen!, host.Disk["Notas/A.md"]));
        }
        // the editor's own record: a person's change is kept by the live capture with no author
        var reference = new LegacyHistory();
        reference.Capture("id-0", "Notas/A.md", before, after, At);
        var expected = reference.List("id-0").Single();

        foreach (var (r, version, evt, disk) in results)
        {
            Assert.Equal(after, disk);
            Assert.Equal(MutationKind.Saved, r.Kind);
            Assert.Equal(NoteRevision.Of(after), r.Revision);
            Assert.True(r.VersionKept);
            Assert.Equal(r, evt);
            Assert.Equal(expected.Path, version.Path);
            Assert.Equal(expected.Content, version.Content);       // the text that was replaced
            Assert.Equal(expected.Timestamp, version.Timestamp);
            Assert.False(version.Removed);
        }
        // only the author differs, and it is who asked
        Assert.Null(results[0].Version.By);
        Assert.Equal("plugin:relogio", results[1].Version.By);
        Assert.Equal("Luna", results[2].Version.By);
        Assert.Equal(results[0].Version.By, expected.By);
    }

    [Fact]
    public async Task CreatingANoteIsRecordedWithoutAVersionAndKnowsItsId()
    {
        var host = new FakeHost();
        var service = new NoteMutationService(host);
        var r = await service.ApplyAsync(new("Nova.md", "oi", MutationActor.Plugin("p")));
        Assert.Equal(MutationKind.Created, r.Kind);
        Assert.False(r.VersionKept);
        Assert.Equal("oi", host.Disk["Nova.md"]);
        Assert.NotNull(r.DocumentId);
        Assert.Empty(host.HistoryStore.List(r.DocumentId!));
    }

    [Fact]
    public async Task AStaleExpectedRevisionIsRefusedAndNothingChanges()
    {
        var host = new FakeHost().Note("A.md", "novo texto da pessoa");
        var service = new NoteMutationService(host);
        int events = 0;
        service.Mutated += _ => events++;
        var ex = await Assert.ThrowsAsync<NoteMutationException>(() =>
            service.ApplyAsync(new("A.md", "sobrescrita", MutationActor.Plugin("p"), MutationMode.Update, NoteRevision.Of("texto antigo lido"))));
        Assert.Equal(MutationRefusal.StaleRevision, ex.Reason);
        Assert.Equal("novo texto da pessoa", host.Disk["A.md"]);
        Assert.Empty(host.HistoryStore.List(host.Ids["A.md"]));
        Assert.False(host.HistoryDirty);
        Assert.Equal(0, events);
        Assert.Empty(host.Applications);
    }

    [Fact]
    public async Task TheRightExpectedRevisionPasses()
    {
        var host = new FakeHost().Note("A.md", "lido");
        var r = await new NoteMutationService(host).ApplyAsync(new("A.md", "mudado", MutationActor.Assistant("Luna"), MutationMode.Update, NoteRevision.Of("lido")));
        Assert.Equal("mudado", host.Disk["A.md"]);
        Assert.Equal(NoteRevision.Of("mudado"), r.Revision);
    }

    [Fact]
    public async Task ModesRefuseWhatDoesNotMatchTheNote()
    {
        var host = new FakeHost().Note("A.md", "x");
        var service = new NoteMutationService(host);
        Assert.Equal(MutationRefusal.AlreadyExists, (await Assert.ThrowsAsync<NoteMutationException>(() =>
            service.ApplyAsync(new("A.md", "y", MutationActor.Assistant(null), MutationMode.Create)))).Reason);
        Assert.Equal(MutationRefusal.NotFound, (await Assert.ThrowsAsync<NoteMutationException>(() =>
            service.ApplyAsync(new("B.md", "y", MutationActor.Assistant(null), MutationMode.Update)))).Reason);
        Assert.Equal("x", host.Disk["A.md"]);
        Assert.False(host.Disk.ContainsKey("B.md"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("../fora.md")]
    [InlineData("a//b.md")]
    [InlineData("./a.md")]
    public async Task InvalidPathsAreRefusedForEveryone(string path)
    {
        var service = new NoteMutationService(new FakeHost());
        foreach (var actor in new[] { MutationActor.Person, MutationActor.Plugin("p"), MutationActor.Assistant("a") })
            Assert.Equal(MutationRefusal.InvalidPath, (await Assert.ThrowsAsync<NoteMutationException>(() => service.ApplyAsync(new(path, "x", actor)))).Reason);
    }

    [Fact]
    public async Task APluginNeverWritesTheAppsDataOrItsOwnPlugins()
    {
        var host = new FakeHost();
        var service = new NoteMutationService(host);
        foreach (var path in new[] { ".urbe/notas.json", LegacyPlugins.Folder + "x.plugin.json" })
            Assert.Equal(MutationRefusal.InvalidPath, (await Assert.ThrowsAsync<NoteMutationException>(() => service.ApplyAsync(new(path, "{}", MutationActor.Plugin("p"))))).Reason);
        Assert.Empty(host.Disk);
        // the Assistente keeps writing Personalização/plugins (the agent creates plugins for the person)
        await service.ApplyAsync(new(LegacyPlugins.Folder + "x.plugin.json", "{}", MutationActor.Assistant("a"), MutationMode.Create, SealsManagedByEngine: true));
        Assert.True(host.Disk.ContainsKey(LegacyPlugins.Folder + "x.plugin.json"));
    }

    [Fact]
    public async Task ReadOnlyVaultsRefuseEverything()
    {
        var host = new FakeHost { Writable = false }.Note("A.md", "x");
        var service = new NoteMutationService(host);
        Assert.Equal(MutationRefusal.ReadOnly, (await Assert.ThrowsAsync<NoteMutationException>(() => service.ApplyAsync(new("A.md", "y", MutationActor.Person)))).Reason);
        Assert.Equal(MutationRefusal.ReadOnly, (await Assert.ThrowsAsync<NoteMutationException>(() => service.TrashAsync("A.md", MutationActor.Person))).Reason);
        Assert.Equal("x", host.Disk["A.md"]);
    }

    [Fact]
    public async Task ANoteWithProtectedAuthorshipRefusesCallersThatDoNotOwnIt()
    {
        var sealedText = "Escrito pela IA " + Seal("m") + "\n";
        var stripped = "Escrito pela IA\n";
        foreach (var actor in new[] { MutationActor.Person, MutationActor.Plugin("p"), MutationActor.Assistant("a") })
        {
            var host = new FakeHost().Note("A.md", sealedText);
            var ex = await Assert.ThrowsAsync<NoteMutationException>(() => new NoteMutationService(host).ApplyAsync(new("A.md", stripped, actor)));
            Assert.Equal(MutationRefusal.ProtectedAuthorship, ex.Reason);
            Assert.Equal(sealedText, host.Disk["A.md"]);
            Assert.Empty(host.HistoryStore.List(host.Ids["A.md"]));
        }
    }

    [Fact]
    public async Task APluginCannotForgeOrMoveASeal()
    {
        var host = new FakeHost().Note("A.md", "Humano\n");
        var service = new NoteMutationService(host);
        var forged = await Assert.ThrowsAsync<NoteMutationException>(() => service.ApplyAsync(new("A.md", "Humano " + Seal("m") + "\n", MutationActor.Plugin("p"))));
        Assert.Equal(MutationRefusal.ProtectedAuthorship, forged.Reason);
        var created = await Assert.ThrowsAsync<NoteMutationException>(() => service.ApplyAsync(new("B.md", "Falso " + Seal("m"), MutationActor.Plugin("p"))));
        Assert.Equal(MutationRefusal.ProtectedAuthorship, created.Reason);
        Assert.Equal("Humano\n", host.Disk["A.md"]);
        Assert.False(host.Disk.ContainsKey("B.md"));
    }

    [Fact]
    public async Task PluginsAndPeopleMayEditAroundASealAndTheAssistantsEngineMayComposeIt()
    {
        var sealedText = "Escrito pela IA " + Seal("m") + "\n";
        var host = new FakeHost().Note("A.md", sealedText);
        var service = new NoteMutationService(host);
        await service.ApplyAsync(new("A.md", sealedText + "Meu comentário\n", MutationActor.Plugin("p")));
        await service.ApplyAsync(new("A.md", "Título\n" + sealedText + "Meu comentário\n", MutationActor.Person));
        // the engine's composed text (a new sealed block) is the Assistente's to write
        var composed = host.Disk["A.md"] + "Bloco novo " + Seal("m") + "\n";
        await service.ApplyAsync(new("A.md", composed, MutationActor.Assistant("a"), MutationMode.Update, SealsManagedByEngine: true));
        Assert.Equal(composed, host.Disk["A.md"]);
    }

    [Fact]
    public async Task AVerifiedUndoOfTheExactPreviousTextPassesTheGuardOnlyOnce()
    {
        var before = "Texto\nDa IA\n";   // the text a verified undo goes back to (the seal is not part of it)
        var aiText = "Texto\nDa IA " + Seal("m") + "\n";
        var host = new FakeHost().Note("A.md", aiText);
        var service = new NoteMutationService(host);
        await service.ApplyAsync(new("A.md", before, MutationActor.Assistant("a"), MutationMode.Update, SealsManagedByEngine: false, ExpectedUndoContent: aiText));
        Assert.Equal(before, host.Disk["A.md"]);
        // not the exact text any more: a replacement that drops a seal is refused again
        host.Note("B.md", aiText);
        await Assert.ThrowsAsync<NoteMutationException>(() =>
            service.ApplyAsync(new("B.md", before, MutationActor.Assistant("a"), MutationMode.Update, SealsManagedByEngine: false, ExpectedUndoContent: "outro texto")));
    }

    [Fact]
    public async Task AFailedWriteLeavesTheDiskMemoryHistoryAndEventsUntouched()
    {
        var host = new FakeHost().Note("A.md", "original");
        var service = new NoteMutationService(host);
        int events = 0;
        service.Mutated += _ => events++;
        host.FailWrites = true;
        await Assert.ThrowsAsync<IOException>(() => service.ApplyAsync(new("A.md", "novo", MutationActor.Plugin("p"))));
        await Assert.ThrowsAsync<IOException>(() => service.ApplyAsync(new("Nova.md", "novo", MutationActor.Plugin("p"))));
        Assert.Equal("original", host.Disk["A.md"]);
        Assert.Equal("original", host.Memory["A.md"]);
        Assert.False(host.Disk.ContainsKey("Nova.md"));
        Assert.Empty(host.HistoryStore.List(host.Ids["A.md"]));
        Assert.False(host.HistoryDirty);
        Assert.Equal(0, host.HistoryPersists);
        Assert.Empty(host.Applications);
        Assert.Equal(0, events);
        // and the next write, once the disk works, is not blocked by the failed one
        host.FailWrites = false;
        await service.ApplyAsync(new("A.md", "novo", MutationActor.Plugin("p")));
        Assert.Equal("novo", host.Disk["A.md"]);
    }

    [Fact]
    public async Task DeletionGoesToTheTrashKeepingTheLastTextAndIsRecorded()
    {
        var host = new FakeHost().Note("A.md", "último texto");
        var service = new NoteMutationService(host);
        MutationRecord? seen = null;
        service.Mutated += r => seen = r;
        var id = host.Ids["A.md"];
        var r = await service.TrashAsync("A.md", MutationActor.Assistant("Luna"), NoteRevision.Of("último texto"));
        Assert.Equal(MutationKind.Trashed, r.Kind);
        Assert.Equal(r, seen);
        Assert.False(host.Disk.ContainsKey("A.md"));
        Assert.Equal("último texto", host.Trash["A.md"]);
        var kept = Assert.Single(host.HistoryStore.List(id));
        Assert.True(kept.Removed);
        Assert.Equal("último texto", kept.Content);
    }

    [Fact]
    public async Task TrashingAStaleOrMissingNoteIsRefusedAndKeepsTheNote()
    {
        var host = new FakeHost().Note("A.md", "atual");
        var service = new NoteMutationService(host);
        Assert.Equal(MutationRefusal.StaleRevision, (await Assert.ThrowsAsync<NoteMutationException>(() =>
            service.TrashAsync("A.md", MutationActor.Plugin("p"), NoteRevision.Of("velho")))).Reason);
        Assert.Equal(MutationRefusal.NotFound, (await Assert.ThrowsAsync<NoteMutationException>(() =>
            service.TrashAsync("Z.md", MutationActor.Person))).Reason);
        Assert.Equal("atual", host.Disk["A.md"]);
        Assert.Empty(host.Trash);
    }

    [Fact]
    public async Task ConcurrentMutationsAreSerializedSoTheGuardCannotBeRaced()
    {
        var host = new FakeHost().Note("A.md", "v0");
        var service = new NoteMutationService(host);
        var a = service.ApplyAsync(new("A.md", "v1", MutationActor.Plugin("a"), MutationMode.Update, NoteRevision.Of("v0")));
        var b = service.ApplyAsync(new("A.md", "v2", MutationActor.Plugin("b"), MutationMode.Update, NoteRevision.Of("v0")));
        var outcomes = await Task.WhenAll(Wrap(a), Wrap(b));
        Assert.Equal(1, outcomes.Count(o => o is null));
        Assert.Equal(1, outcomes.Count(o => o == MutationRefusal.StaleRevision));
        static async Task<MutationRefusal?> Wrap(Task<MutationRecord> t)
        {
            try { await t; return null; } catch (NoteMutationException e) { return e.Reason; }
        }
    }
}
