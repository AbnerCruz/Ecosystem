using System.Text;
using Urbe.Client;
using Urbe.Core;
using Urbe.Core.Sync;

namespace Ecosystem.Sync.Tests;

/// <summary>Numa's sync worker (NoteSyncCoordinator) against the real eco-sync server over HTTP: debounce, offline and back, "Sincronizar agora".</summary>
public sealed class CoordinatorOverHttpTests : IAsyncDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("numa-coord-").FullName;
    private readonly List<IAsyncDisposable> _owned = [];
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync()
    {
        foreach (var o in _owned) await o.DisposeAsync();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private sealed class Stopper(NoteSyncCoordinator c) : IAsyncDisposable { public async ValueTask DisposeAsync() => await c.StopAsync(); }

    private static async Task<NoteSyncStatus> UntilAsync(NoteSyncCoordinator c, Func<NoteSyncStatus, bool> done)
    {
        for (var i = 0; i < 300; i++)
        {
            if (done(c.Status)) return c.Status;
            await Task.Delay(50, Token);
        }
        throw new TimeoutException("status: " + c.Status.Phase + " " + c.Status.Label + " " + c.Status.Detail);
    }

    [Fact]
    public async Task TheWorker_SyncsAfterTheDebounce_WaitsOfflineWithoutAnError_AndCatchesUpWhenTheServerReturns()
    {
        var host = await TestHost.StartAsync();
        _owned.Add(host);
        var root = Path.Combine(_dir, "A");
        Directory.CreateDirectory(Path.Combine(root, ".urbe"));
        File.WriteAllText(Path.Combine(root, ".urbe", "mapa.json"), "{\"v\":4,\"notas\":{}}");
        var storage = new FolderVaultStorage(_ => Task.FromResult<string?>(root), Path.Combine(_dir, "sel-A.json"));
        var snapshot = await storage.PickAsync(Token) ?? throw new InvalidOperationException();
        var library = NoteLibrary.Open([], null, snapshot.MapJson, null, await storage.ListFolderPathsAsync(Token));
        NoteSyncSettings.Set(storage.OpenSyncStorage()!, true);

        var http = new HttpClient { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(5) };
        var observed = new ObservedSyncAuthority(new HttpSyncAuthority(http, "space-a", () => TestHost.TokenA));
        var ui = new InlineSyncUiThread();
        var trash = new LegacyTrash();
        NoteSyncCoordinator? coordinator = null;
        var noteHost = NoteSyncHost.TryOpen(storage, library, () => trash, observed, NoteSyncCoordinator.Vault(ui, () => coordinator?.NoteVaultChanged()))!;
        var options = new NoteSyncOptions
        {
            Debounce = TimeSpan.FromMilliseconds(100), MaxWait = TimeSpan.FromSeconds(1),
            RetryDelays = [TimeSpan.FromMilliseconds(200)], DeferredRetry = TimeSpan.FromMilliseconds(200),
        };
        coordinator = new NoteSyncCoordinator(noteHost, observed, ui, options);
        _owned.Add(new Stopper(coordinator));

        async Task Write(string path, string text, bool create)
        {
            if (create) { await storage.CreateTextFileAsync(path, text, Token); library.AddNote(path, text, 1_000); }
            else { await storage.SaveExistingTextFileAsync(path, text, Token); library.Edited(path, text, 2_000); }
            await storage.SaveNotesRecordAsync(library.Serialize(), Token);
            coordinator.NotifyChanged();
        }

        await Write("Ideia.md", "primeira", create: true);
        // "UpToDate" alone is also the status before the write is recorded (the empty vault's own first cycle can finish first, LastSyncedAt included),
        // so the observable fact to wait for is the server holding the revision; only then does the status mean "this write is settled"
        await UntilRevisionsAsync(host, 1);
        var status = await UntilAsync(coordinator, s => s.Phase == NoteSyncPhase.UpToDate && s.Pending == 0 && s.LastSyncedAt is not null);
        Assert.Equal(0, status.Pending);
        Assert.Equal(1, await RevisionsAsync(host));

        // the server goes away: the edit waits, quietly
        await host.StopAsync();
        await Write("Ideia.md", "segunda", create: false);
        status = await UntilAsync(coordinator, s => s.Phase == NoteSyncPhase.Pending && s.Offline);
        Assert.Equal(1, status.Pending);
        Assert.NotEqual(NoteSyncPhase.Error, coordinator.Status.Phase);

        // it comes back: the retry (or "Sincronizar agora") settles it
        await host.RestartAsync();
        var after = await coordinator.SyncNowAsync();
        if (after.Phase != NoteSyncPhase.UpToDate || after.Pending != 0) after = await UntilAsync(coordinator, s => s.Phase == NoteSyncPhase.UpToDate && s.Pending == 0);
        Assert.Equal(0, after.Pending);
        Assert.Equal(2, await RevisionsAsync(host));
    }

    private static async Task UntilRevisionsAsync(TestHost host, int count)
    {
        for (var i = 0; i < 300; i++)
        {
            if (await RevisionsAsync(host) >= count) return;
            await Task.Delay(50, Token);
        }
        throw new TimeoutException("o servidor não recebeu " + count + " revisão(ões)");
    }

    private static async Task<int> RevisionsAsync(TestHost host)
    {
        var (_, page) = await W.Pull(host.Http, TestHost.TokenA, "space-a", "?limit=500");
        return page!["deltas"]!.AsArray().Count;
    }
}
