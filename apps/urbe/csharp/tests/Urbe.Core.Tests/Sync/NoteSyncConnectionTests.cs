using Urbe.Core.Assistant;
using Urbe.Core.Sync;

namespace Urbe.Core.Tests.Sync;

public sealed class NoteSyncConnectionTests
{
    [Theory]
    [InlineData("https://sync.exemplo.com", "meu-espaco", "tok", null)]
    [InlineData("http://127.0.0.1:5077", "meu-espaco", "tok", null)]
    [InlineData("http://localhost:5077/", "meu-espaco", "tok", null)]
    [InlineData("http://[::1]:5077", "meu-espaco", "tok", null)]
    [InlineData("", "meu-espaco", "tok", "endereço")]
    [InlineData("sync.exemplo.com", "meu-espaco", "tok", "https://")]
    [InlineData("ftp://sync.exemplo.com", "meu-espaco", "tok", "https://")]
    [InlineData("http://sync.exemplo.com", "meu-espaco", "tok", "sem proteção")]
    [InlineData("http://192.168.0.10:5077", "meu-espaco", "tok", "sem proteção")]
    [InlineData("https://eu:senha@sync.exemplo.com", "meu-espaco", "tok", "usuário e senha")]
    [InlineData("https://sync.exemplo.com", " ", "tok", "espaço")]
    [InlineData("https://sync.exemplo.com", "meu-espaco", "", "token")]
    public void TheConnectionIsValidatedBeforeAnythingIsSaved(string url, string space, string token, string? problem)
    {
        var result = NoteSyncConnection.Problem(url, space, token);
        if (problem is null) Assert.Null(result);
        else Assert.Contains(problem, result);
    }

    [Fact]
    public void TheTokenIsNeverPrinted() =>
        Assert.DoesNotContain("segredo-123", new NoteSyncConnection("https://a.b", "s", "segredo-123").ToString());

    [Fact]
    public void TheDeviceStoreKeepsEachVaultsConnectionAndSurvivesRepeatedSaves()
    {
        var storage = new MemoryAssistantStorage();
        var store = new NoteSyncDeviceStore(storage);
        Assert.Null(store.Load("v1"));
        store.Save("v1", new NoteSyncConnection("https://a.exemplo.com", "um", "tok-1"));
        store.Save("v2", new NoteSyncConnection("https://b.exemplo.com", "dois", "tok-2"));
        store.Save("v1", new NoteSyncConnection("https://a.exemplo.com", "um", "tok-1-novo"));
        var reopened = new NoteSyncDeviceStore(storage);
        Assert.Equal(new NoteSyncConnection("https://a.exemplo.com", "um", "tok-1-novo"), reopened.Load("v1"));
        Assert.Equal("tok-2", reopened.Load("v2")!.Token);
        reopened.Forget("v1");
        Assert.Null(reopened.Load("v1"));
        Assert.NotNull(reopened.Load("v2"));
    }

    [Fact]
    public void AcknowledgedConflictsPersistPerVault_AndForgettingTheTokenKeepsThem()
    {
        var storage = new MemoryAssistantStorage();
        var store = new NoteSyncDeviceStore(storage);
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        store.Save("v1", new NoteSyncConnection("https://a.exemplo.com", "um", "tok"));
        store.Acknowledge("v1", [a]);
        store.Acknowledge("v1", [a, b]);
        Assert.Equal(new HashSet<Guid> { a, b }, new NoteSyncDeviceStore(storage).Acknowledged("v1"));
        Assert.Empty(store.Acknowledged("outro"));
        store.Forget("v1");
        Assert.Equal(2, store.Acknowledged("v1").Count);
    }

    [Fact]
    public void AnUnreadableOrNewerFileReadsAsNothingSaved_AndTheNextSaveStartsOver()
    {
        var storage = new MemoryAssistantStorage();
        storage.Write(NoteSyncDeviceStore.FileName, "{ não é json");
        var store = new NoteSyncDeviceStore(storage);
        Assert.Null(store.Load("v1"));
        storage.Write(NoteSyncDeviceStore.FileName, "{\"version\":9,\"vaults\":{\"v1\":{\"url\":\"https://x.y\",\"space\":\"s\",\"token\":\"t\"}}}");
        Assert.Null(store.Load("v1"));
        store.Save("v1", new NoteSyncConnection("https://a.exemplo.com", "um", "tok"));
        Assert.Equal("tok", store.Load("v1")!.Token);
    }

    [Fact]
    public void TheStatusSaysItsStateInWordsWithoutColour()
    {
        Assert.Equal("Sincronização desligada", NoteSyncStatus.Off.Label);
        Assert.Equal("1 alteração para enviar", new NoteSyncStatus(NoteSyncPhase.Pending, 1).Label);
        Assert.Equal("3 alterações para enviar · sem conexão", new NoteSyncStatus(NoteSyncPhase.Pending, 3, Offline: true).Label);
        Assert.Equal("Sincronizando…", new NoteSyncStatus(NoteSyncPhase.Syncing, 2).Label);
        Assert.StartsWith("Tudo sincronizado às ", new NoteSyncStatus(NoteSyncPhase.UpToDate, LastSyncedAt: DateTimeOffset.UtcNow).Label);
        Assert.Equal("Tudo sincronizado", new NoteSyncStatus(NoteSyncPhase.UpToDate).Label);
        Assert.Equal("2 conflitos para revisar", new NoteSyncStatus(NoteSyncPhase.Conflict, Conflicts: 2).Label);
        Assert.Equal("Erro na sincronização", new NoteSyncStatus(NoteSyncPhase.Error, Detail: "x").Label);
    }
}
