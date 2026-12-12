using System.Collections.Concurrent;
using System.Diagnostics.Tracing;
using Avalonia.Threading;
using Urbe.Client;
using Urbe.Core;

namespace Urbe.Client.Tests;

[CollectionDefinition(nameof(OfflineCoreTests), DisableParallelization = true)]
public sealed class OfflineCoreCollection;

/// <summary>
/// NN-003 / NN-023 / R18: the essential flow (open a vault, edit, save, reopen, search) with the network off.
/// "Off" is proved by watching the runtime's own network event sources (HTTP requests, DNS lookups, socket connects)
/// for the whole flow and requiring zero events. The collection runs alone so no other test's traffic is counted.
/// Headless, in process: it says nothing about a real device or its connectivity states.
/// </summary>
[Collection(nameof(OfflineCoreTests))]
public sealed class OfflineCoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "urbe-offline-" + Guid.NewGuid().ToString("N"));
    private string Vault => Path.Combine(_dir, "vault");
    private string Selection => Path.Combine(_dir, "app", "native-vault.json");

    public OfflineCoreTests()
    {
        Directory.CreateDirectory(Path.Combine(Vault, "Pasta"));
        File.WriteAllText(Path.Combine(Vault, "Comece.md"), "# Comece\n\nVeja [[Pasta/Dois]].\n");
        File.WriteAllText(Path.Combine(Vault, "Pasta", "Dois.md"), "# Dois\n\nTexto sobre jabuticaba.\n");
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private FolderVaultStorage Storage() => new(_ => Task.FromResult<string?>(Vault), Selection);

    /// <summary>Records every event of the runtime's network sources while alive.</summary>
    private sealed class NetworkWatch : EventListener
    {
        private static readonly string[] Sources =
            ["System.Net.Sockets", "System.Net.NameResolution", "Microsoft-System-Net-Http", "System.Net.Http", "System.Net.Security"];
        private readonly ConcurrentQueue<string> _seen = new();
        private readonly List<EventSource> _pending = [];
        private bool _ready;

        public NetworkWatch()
        {
            lock (_pending)
            {
                _ready = true;
                foreach (var source in _pending) Enable(source);
                _pending.Clear();
            }
        }

        protected override void OnEventSourceCreated(EventSource source)
        {
            lock (_pending)
            {
                if (!_ready) { _pending.Add(source); return; }
            }
            Enable(source);
        }

        private void Enable(EventSource source)
        {
            if (Sources.Contains(source.Name, StringComparer.Ordinal)) EnableEvents(source, EventLevel.Verbose, EventKeywords.All);
        }

        protected override void OnEventWritten(EventWrittenEventArgs e) => _seen.Enqueue(e.EventSource.Name + "/" + e.EventName);

        public IReadOnlyCollection<string> Seen => _seen.ToArray();
    }

    [Fact]
    public async Task TheWatchSeesARealNetworkAttempt()
    {
        // the guard is only worth something if it can fail: a request to a closed local port must be seen
        using var watch = new NetworkWatch();
        using var http = new HttpClient();
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => http.GetAsync("http://127.0.0.1:1/", Ct));
        Assert.NotEmpty(watch.Seen);
    }

    [Fact]
    public async Task OpenEditSaveReopenAndSearchNeedNoNetwork()
    {
        using var watch = new NetworkWatch();

        var storage = Storage();
        var snapshot = await storage.PickAsync(Ct);
        Assert.NotNull(snapshot);
        Assert.Contains(snapshot!.Documents, d => d.Path == "Pasta/Dois.md");

        // edit in the real editor surface, then save through the storage
        var edited = "# Dois\n\nTexto sobre jabuticaba e pitanga.\n";
        var current = await HeadlessUiTests.Session.Dispatch<string>(() =>
        {
            var editor = new EditorOverlay();
            editor.Open(new CityNote("Pasta/Dois.md", snapshot.Documents.Single(d => d.Path == "Pasta/Dois.md").Text!));
            editor.Editor.Text = edited;
            Dispatcher.UIThread.RunJobs();
            return editor.Current!.Content;
        }, Ct);
        Assert.Equal(edited, current);
        await storage.SaveExistingNoteAsync("Pasta/Dois.md", current, Ct);

        // reopen from the remembered selection, as the next app start does
        var reopened = await Storage().RestoreAsync(Ct);
        Assert.NotNull(reopened);
        Assert.Equal(edited, reopened!.Documents.Single(d => d.Path == "Pasta/Dois.md").Text);
        Assert.Equal(edited, File.ReadAllText(Path.Combine(Vault, "Pasta", "Dois.md")));

        // search over what was reopened
        var store = new DocumentStore();
        foreach (var d in reopened.Documents.Where(d => d.Text is not null))
            store.Upsert(new DocumentInput { Path = d.Path, Content = d.Text });
        using var index = new KnowledgeIndex(store);
        Assert.Equal("Pasta/Dois.md", Assert.Single(index.Search("pitanga")).Path);
        Assert.Equal("Pasta/Dois.md", Assert.Single(index.Search("jabuticaba")).Path);

        Assert.Empty(watch.Seen);
    }

    [Fact]
    public async Task NoteSyncIsOffByDefaultAndLeavesNoFileInAVaultThatNeverTurnedItOn()
    {
        var storage = Storage();
        await storage.PickAsync(Ct);
        var sync = storage.OpenSyncStorage();
        Assert.NotNull(sync);
        Assert.False(Urbe.Core.Sync.NoteSyncSettings.IsEnabled(sync!));
        Assert.False(File.Exists(Path.Combine(Vault, ".urbe", "sync", "settings.json")));
    }
}
