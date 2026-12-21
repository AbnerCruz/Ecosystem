using System.Net;
using Hub.Core;

namespace Hub.Tests;

public class SnapshotPolicyTests
{
    const string Eco = """{ "components": { "alpha": { "name": "Alpha", "type": "product", "status": "active" } } }""";

    sealed class Fake(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(respond(request));
    }

    static readonly HubOptions Options = new(new RepositoryRef("acme", "hubrepo"));
    static CancellationToken T => TestContext.Current.CancellationToken;

    static Task<HubSnapshot> Load(Func<HttpRequestMessage, HttpResponseMessage> respond) =>
        new HubLoader(new HttpClient(new Fake(respond)), Options).LoadAsync(T);

    static Task<HubSnapshot> Live() => Load(r =>
        r.RequestUri!.AbsolutePath == "/acme/hubrepo/main/ecosystem.json"
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Eco) }
            : new HttpResponseMessage(HttpStatusCode.NotFound));

    static Task<HubSnapshot> Down() => Load(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));

    [Fact]
    public async Task ReadersAlreadyOpenKeepThePreviousCompleteLibrary()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "library.json");
            var previous = SnapshotCache.Serialize(await Live());
            var next = previous.Replace("Alpha", "Beta");
            Assert.NotEqual(previous, next);
            File.WriteAllText(path, previous);
            using var reader = new StreamReader(File.Open(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete));
            await SnapshotCache.SaveAsync(path, next, T);
            Assert.Equal(previous, await reader.ReadToEndAsync(T));
            Assert.Equal(next, File.ReadAllText(path));
            Assert.True(SnapshotCache.Load(File.ReadAllText(path))!.Stale);
            Assert.Single(dir.GetFiles());
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task UnwritableStagingFileCannotDestroyTheOfflineLibrary()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "library.json");
            var previous = SnapshotCache.Serialize(await Live());
            File.WriteAllText(path, previous);
            Directory.CreateDirectory(path + ".next");
            await SnapshotCache.SaveAsync(path, previous.Replace("Alpha", "Beta"), T);
            Assert.Equal(previous, File.ReadAllText(path));
            Assert.True(SnapshotCache.Load(File.ReadAllText(path))!.Stale);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task CancelledRefreshCannotReplaceANewerLibrary()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "library.json");
            var current = SnapshotCache.Serialize(await Live());
            File.WriteAllText(path + ".next", "{");
            await SnapshotCache.SaveAsync(path, current, T);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                SnapshotCache.SaveAsync(path, current.Replace("Alpha", "Older"), new CancellationToken(true)));
            Assert.Equal(current, File.ReadAllText(path));
            Assert.Single(dir.GetFiles());
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task ColdStartReadsCacheOnceOffCallerAndShowsItBeforeNetwork()
    {
        var live = await Live();
        var json = SnapshotCache.Serialize(live);
        var reads = 0;
        HubSnapshot? shown = null;
        int callingThread = 0, readerThread = 0;
        var token = T;
        var result = await Task.Factory.StartNew(() =>
        {
            callingThread = Environment.CurrentManagedThreadId;
            return SnapshotPolicy.LoadLibraryAsync(() =>
            {
                Interlocked.Increment(ref reads);
                readerThread = Environment.CurrentManagedThreadId;
                return json;
            }, _ =>
            {
                Assert.True(shown?.Stale);
                return Task.FromResult(live);
            }, cached => shown = cached, token);
        }, token, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();

        Assert.Equal(1, reads);
        Assert.NotEqual(callingThread, readerThread);
        Assert.True(shown?.Stale);
        Assert.Same(live, result.Fresh);
        Assert.False(result.Choice.Show!.Stale);
        Assert.NotNull(result.Choice.ToCache);
    }

    [Fact]
    public async Task RecreatedDuringTransferOnlyRestoresCacheWithoutGivingItAuthority()
    {
        var json = SnapshotCache.Serialize(await Live());
        var result = await SnapshotPolicy.LoadLibraryAsync(() => json, null,
            _ => throw new InvalidOperationException("Only one final render is expected."), T);
        Assert.True(result.Choice.Show!.Stale);
        Assert.Null(result.Choice.ToCache);
        Assert.Null(result.Fresh);
    }

    [Fact]
    public async Task FailedRefreshKeepsTheDisplayedCacheWithoutWritingOrAuthorizingIt()
    {
        var json = SnapshotCache.Serialize(await Live());
        HubSnapshot? preview = null;
        var result = await SnapshotPolicy.LoadLibraryAsync(() => json,
            _ => throw new HttpRequestException(), s => preview = s, T);
        Assert.NotNull(preview);
        Assert.Same(preview, result.Choice.Show);
        Assert.Null(result.Choice.ToCache);
        Assert.Null(result.Fresh);
    }

    [Fact]
    public async Task CancelDuringCacheReadPreventsBothPreviewAndNetwork()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(T);
        var json = SnapshotCache.Serialize(await Live());
        var callbacks = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            SnapshotPolicy.LoadLibraryAsync(() => { stop.Cancel(); return json; },
                _ => { callbacks++; return Live(); }, _ => callbacks++, stop.Token));
        Assert.Equal(0, callbacks);
    }

    [Fact]
    public async Task MissingFileDoesNotBlockNetworkAndManualRefreshCanSkipPreview()
    {
        var live = await Live();
        var result = await SnapshotPolicy.LoadLibraryAsync(() => throw new IOException(),
            _ => Task.FromResult(live), null, T);
        Assert.Same(live, result.Fresh);
        Assert.NotNull(result.Choice.ToCache);
    }

    [Fact]
    public async Task CanceledNetworkCannotPublishItsLateResult()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(T);
        var live = await Live();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            SnapshotPolicy.LoadLibraryAsync(() => null, _ =>
            {
                stop.Cancel();
                return Task.FromResult(live);
            }, null, stop.Token));
    }

    [Fact]
    public async Task LiveReadingIsShownAndSavedToTheCache()
    {
        var live = await Live();
        var choice = SnapshotPolicy.Choose(live, cachedJson: null);

        Assert.Same(live, choice.Show);
        Assert.False(choice.Show!.Stale);
        Assert.NotNull(choice.ToCache);
        Assert.Equal(["alpha"], SnapshotCache.Load(choice.ToCache)!.Products.Select(p => p.Id));
    }

    [Fact]
    public async Task FailedReadingShowsTheLastGoodStateMarkedAsStaleAndLeavesTheCacheAlone()
    {
        var cached = SnapshotCache.Serialize(await Live());
        var choice = SnapshotPolicy.Choose(await Down(), cached);

        Assert.True(choice.Show!.Stale);
        Assert.Equal(["alpha"], choice.Show.Products.Select(p => p.Id));
        Assert.Null(choice.ToCache); // a leitura ruim nunca sobrescreve o último estado bom
    }

    [Fact]
    public async Task FailedReadingWithoutPreviousStateStillShowsTheNotesInsteadOfHidingTheFailure()
    {
        var down = await Down();
        var choice = SnapshotPolicy.Choose(down, cachedJson: null);

        Assert.Same(down, choice.Show);
        Assert.Null(choice.ToCache);
        Assert.NotEmpty(choice.Show!.Timeline.Notes);
        Assert.Contains(HubScreenBuilder.Build(choice.Show).Sections, s => s.Title == "Avisos");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{ quebrado")]
    public async Task BrokenCacheIsTreatedAsNoPreviousState(string? cached)
    {
        var down = await Down();
        var choice = SnapshotPolicy.Choose(down, cached);

        Assert.Same(down, choice.Show);
        Assert.Null(choice.ToCache);
    }

    [Fact]
    public void NothingAtAllMeansNothingToShow()
    {
        var choice = SnapshotPolicy.Choose(null, cachedJson: null);

        Assert.Null(choice.Show);
        Assert.Null(choice.ToCache);
        Assert.Equal(HubScreenBuilder.NoDataBanner, HubScreenBuilder.Build(choice.Show).Banner);
    }
}
