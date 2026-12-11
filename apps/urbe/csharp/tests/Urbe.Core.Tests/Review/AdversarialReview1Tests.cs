using Urbe.Core.Assistant;
using Urbe.Core.Mai;
using Urbe.Core.Mutation;
using Urbe.Core.Sync;
using Urbe.Core.Tests.Sync;

namespace Urbe.Core.Tests.Review;

/// <summary>Regressions found by REVISAO-ADVERSARIAL-1 (same-family review, not the independent review of protocol 10.5).</summary>
public sealed class AdversarialReview1Tests
{
    private sealed class Host : INoteMutationHost
    {
        public Dictionary<string, string> Disk { get; } = new(StringComparer.Ordinal);
        public bool Writable => true;
        public long NowMs => 1;
        public string? PersistedContent(string path) => Disk.GetValueOrDefault(path);
        public string? DocumentId(string path) => null;
        public LegacyHistory? History => null;
        public void MarkHistoryDirty() { }
        public Task PersistHistoryAsync() => Task.CompletedTask;
        public Task WriteExistingAsync(string path, string content) { Disk[path] = content; return Task.CompletedTask; }
        public Task CreateAsync(string path, string content) { Disk[path] = content; return Task.CompletedTask; }
        public Task TrashAsync(string path) { Disk.Remove(path); return Task.CompletedTask; }
        public void Applied(MutationRecord record, string content) { }
    }

    [Theory]
    [InlineData("Personalização\\plugins\\evil.js")]
    [InlineData("Personalização/plugins\\evil.js")]
    public async Task APluginCannotWriteIntoThePluginFolderWithBackslashes(string path)
    {
        var host = new Host();
        var service = new NoteMutationService(host);
        await Assert.ThrowsAsync<NoteMutationException>(() =>
            service.ApplyAsync(new NoteMutation(path, "urbe.plugin({});", MutationActor.Plugin("x"), MutationMode.Create)));
        Assert.Empty(host.Disk);
    }

    [Theory]
    [InlineData(".urbe\\notas.json")]
    [InlineData("Notas\\..\\x.md")]
    [InlineData("C:/x.md")]
    public async Task NobodyWritesTheAppsOwnDataOrEscapesWithBackslashes(string path)
    {
        var host = new Host();
        var service = new NoteMutationService(host);
        await Assert.ThrowsAsync<NoteMutationException>(() =>
            service.ApplyAsync(new NoteMutation(path, "x", MutationActor.Person, MutationMode.Create)));
        Assert.Empty(host.Disk);
    }

    [Fact]
    public void SyncRefusesTheAppsOwnFolderInAnyCase()
    {
        var engine = new SyncEngine(new MemoryAssistantStorage(), new InMemorySyncVault(), new InMemorySyncAuthority());
        Assert.Throws<ArgumentException>(() => engine.RecordEdit("doc_1", ".URBE/notas.json", "x"));
    }

    [Fact]
    public void ResetAfterCorruptionNeverDeletesAJournalOfANewerVersion()
    {
        var storage = new MemoryAssistantStorage();
        var newer = "{\"version\":99,\"replicaId\":\"r\"}";
        storage.Write(SyncJournal.FileName, newer);
        Assert.Throws<SyncJournalVersionException>(() => SyncJournal.Open(storage));
        try { SyncJournal.ResetAfterCorruption(storage); } catch (Exception) { }
        Assert.Equal(newer, storage.Read(SyncJournal.FileName));
    }

    [Fact]
    public void SavingAConnectionNeverWipesAFileOfANewerVersion()
    {
        var storage = new MemoryAssistantStorage();
        var newer = "{\"version\":2,\"vaults\":{\"outro\":{\"url\":\"https://a.b\",\"space\":\"s\",\"token\":\"t\"}}}";
        storage.Write(NoteSyncDeviceStore.FileName, newer);
        try { new NoteSyncDeviceStore(storage).Save("v", new NoteSyncConnection("https://c.d", "s", "t2")); } catch (Exception) { }
        Assert.Contains(storage.List(), n => storage.Read(n) == newer);
    }

    [Fact]
    public void SavingAMaiConnectionNeverWipesAFileOfANewerVersion()
    {
        var storage = new MemoryAssistantStorage();
        var newer = "{\"version\":2,\"vaults\":{\"outro\":{\"url\":\"https://a.b\",\"token\":\"t\"}}}";
        storage.Write(MaiDeviceStore.FileName, newer);
        try { new MaiDeviceStore(storage).Save("v", new MaiConnection("https://c.d", "t2", "l", "a")); } catch (Exception) { }
        Assert.Contains(storage.List(), n => storage.Read(n) == newer);
    }
}
