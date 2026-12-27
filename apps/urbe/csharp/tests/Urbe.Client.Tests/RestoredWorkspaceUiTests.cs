#if NUMA_IDENTITY_PILOT
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Avalonia.Controls;
using Avalonia.Threading;
using Ecosystem.Identity.Client;
using Urbe.Client;
using Urbe.Client.Ui;
using Urbe.Core.Assistant;
using Urbe.Core.Sync;

namespace Urbe.Client.Tests;

public sealed partial class HeadlessUiTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public async Task RestoredWorkspace_ResumesOnlySelectedPhysicalFolder(bool interrupt, bool occupied, bool reconnect) =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            using var temp = new TempWorkspace();
            var root = temp.Root;
            var issuer = new Uri("https://identity.invalid/realms/abi");
            var origin = new Uri("https://sync.invalid/");
            var before = new NumaTableBinding(new(issuer.AbsoluteUri, "subject-a", "test-instance", "space-a"),
                origin, "sync-numa-test", "numa-test", "vault-a", "generation-1");
            var after = before with { HistoryGeneration = "generation-2" };
            using var identity = new HttpClient(new FirstRunIssuer(issuer));
            using var server = new RestoredHistory(after);
            using var sync = new HttpClient(server, false);
            var discovery = new NumaSyncDiscovery(origin, "test-instance", Path.Combine(root, "private"), sync, server);
            var prior = discovery.Workspace(before);
            var host = new ManagedAccountWorkspaceTests.FakeHost(root);
            var storage = await prior.OpenAsync(host, false, default);
            await storage.PickAsync();
            var physical = storage.AtlasVaultSessionKey!;
            var attachment = Path.Combine(physical, "imagem.bin");
            File.WriteAllBytes(attachment, [8, 1, 7]);
            const string name = "Apagada.md", text = "antes";
            var owner = prior.Owner + "/" + before.HistoryGeneration;
            using (SyncedTypedDataStore.OpenForAccount(Path.Combine(prior.Queue, "tables"), before.Scope)) { }
            _ = new AccountAttachmentJournal(Path.Combine(prior.Queue, "attachments"), owner);
            var notes = new AccountNoteJournal(Path.Combine(prior.Queue, "notes"), owner);
            Assert.True(notes.Sync(new PriorHistory(), (_, _, _) => true, default));
            var deletion = notes.PrepareMove(name, null, text, "document", 1234)!;
            notes.CompleteMove(deletion, text);
            var oldPath = Path.Combine(prior.Queue, "notes", SyncJournal.FileName);
            var oldJournal = File.ReadAllBytes(oldPath);
            var oldSelector = File.ReadAllBytes(Path.Combine(prior.Root, "account.scope"));
            var conflict = AccountNoteJournal.ConflictPath(SyncRevision.Of(name, RestoredHistory.Body));
            var copy = Path.Combine(physical, conflict);
            var credentials = new StoredWorkspace(before);
            var previous = MainView.DeviceLogin;
            var priorActive = UrbeApp.ActiveView;
            var active = typeof(UrbeApp).GetProperty(nameof(UrbeApp.ActiveView))!;
            var browser = 0;
            async Task Open(bool shouldBind)
            {
                MainView.DeviceLogin = new NumaDeviceLogin(identity, issuer, before.Client, before.Audience,
                    new Uri("https://identity.invalid/numa/callback"), credentials,
                    (_, _) => { browser++; throw new InvalidOperationException(); }, () => true, () => {}, discovery: discovery);
                var managed = new FirstRunManagedFolder(root, root, host);
                if (reconnect) await managed.PickNewNumaFolderAsync(default);
                var view = new MainView(managed);
                view.Customization.Device = new MemoryDeviceStore();
                active.SetValue(null, view);
                var window = new Window { Width = 412, Height = 860, Content = view };
                window.Show();
                try
                {
                    var offline = reconnect && server.Reads == 0;
                    if (offline)
                    {
                        server.Offline = true;
                        view.NotifyTableNetworkLost();
                    }
                    await view.InitializeAsync();
                    await view.AccountStartup;
                    if (offline)
                    {
                        Assert.NotNull(view.AccountNoteCreated);
                        Assert.Equal(oldSelector, File.ReadAllBytes(Path.Combine(prior.Root, "account.scope")));
                        Assert.False(File.Exists(copy));
                        server.Offline = false;
                        view.NotifyTableNetworkAvailable();
                        await UiWait.UntilAsync(() => server.Reads > 0 && view.AccountNoteCreated != null &&
                            view.AccountStartup.IsCompleted, "mesma pasta retomada na nova geração", 8000,
                            () => Dispatcher.UIThread.RunJobs());
                    }
                    Assert.Equal(reconnect ? 1 : 0, managed.ManagedPicks);
                    Assert.Equal(0, managed.LegacyPicks);
                    if (!shouldBind) { Assert.Null(view.AccountNoteCreated); return; }
                    Assert.NotNull(view.AccountNoteCreated);
                    view.OpenNoteByPath(conflict);
                    await Settle(window, view);
                    Assert.Equal(conflict, view.Editor.Current?.Path);
                    Assert.Equal(RestoredHistory.Body, view.Editor.Current?.Content);
                    Assert.Equal(AccountNoteStatus.Conflict, view.Editor.GetNoteSyncState!(conflict, RestoredHistory.Body));
                }
                finally
                {
                    await view.CloseAccountTablesAsync();
                    window.Close();
                    active.SetValue(null, priorActive);
                    MainView.DeviceLogin = previous;
                }
            }
            if (occupied)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.WriteAllText(copy, "não substituir");
                await Open(false);
                Assert.Equal("não substituir", File.ReadAllText(copy));
                Assert.Equal(oldSelector, File.ReadAllBytes(Path.Combine(prior.Root, "account.scope")));
                Assert.Equal(oldJournal, File.ReadAllBytes(oldPath));
                Assert.Equal(0, browser);
                Assert.Equal(0, server.Writes);
                Assert.True(server.Reads > 0);
                return true;
            }
            if (interrupt)
            {
                host.BeforeVerify = _ => File.Exists(copy) ? throw new IOException("cut") : Task.CompletedTask;
                await Open(false);
                Assert.Equal(oldSelector, File.ReadAllBytes(Path.Combine(prior.Root, "account.scope")));
                Assert.True(File.Exists(copy));
                host.BeforeVerify = null;
            }
            await Open(true);
            var current = discovery.Workspace(after).Current();
            Assert.Equal(after, current.Binding);
            Assert.NotNull(current.Slot);
            Assert.True(current.Succeeds(before));
            Assert.Equal(RestoredHistory.Body, File.ReadAllText(copy));
            var selectedNotes = Path.Combine(current.Queue, "notes");
            var journal = new AccountNoteJournal(selectedNotes, current.Owner + "/" + after.HistoryGeneration);
            Assert.True(journal.TryGetConflict(conflict, out var remote));
            Assert.Equal("author-b", remote.Author);
            var op = Assert.Single(SyncJournal.Open(new FolderAssistantStorage(selectedNotes)).State.Ops);
            Assert.Equal(deletion.OpId, op.OpId);
            Assert.Equal(SyncOperationStatus.Conflict, op.Status);
            await Open(true);
            Assert.Equal(current, discovery.Workspace(after).Current());
            Assert.Single(Directory.GetFiles(Path.Combine(physical, "Conflitos")));
            Assert.Equal(oldJournal, File.ReadAllBytes(oldPath));
            Assert.Equal(new byte[] { 8, 1, 7 }, File.ReadAllBytes(attachment));
            Assert.Equal(1, host.Created);
            Assert.False(Directory.Exists(current.Notes));
            Assert.Equal(0, browser);
            Assert.Equal(0, server.Writes);
            Assert.True(server.Reads > 0);
            return true;
        }, CancellationToken.None));

    private sealed class TempWorkspace : IDisposable
    {
        internal string Root { get; } = Directory.CreateTempSubdirectory().FullName;
        public void Dispose() => Directory.Delete(Root, true);
    }

    private sealed class StoredWorkspace(NumaTableBinding binding) : IRefreshTokenStore, INumaLocalSelection
    {
        private string? _refresh = "fixture";
        private string? _selection = NumaSyncDiscovery.Encode(binding);
        public string? Load() => _refresh;
        public void Save(string? value) => _refresh = value;
        public string? LoadSelection() => _selection;
        public void SaveSelection(string? value) => _selection = value;
    }

    private sealed class PriorHistory : ISyncAuthority
    {
        public SyncPushResult Push(SyncPushRequest request) => throw new InvalidOperationException();
        public SyncPullPage Pull(string? cursor, int limit) =>
            new([new(1, "id", SyncRevision.Of("Apagada.md", "antes"), "Apagada.md", false, "antes")], "old", false);
    }

    private sealed class RestoredHistory(NumaTableBinding binding) : HttpMessageHandler
    {
        public const string Body = "outra edição";
        public int Writes, Reads;
        public volatile bool Offline;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("sync.invalid", request.RequestUri!.Host);
            Assert.Equal("synthetic", request.Headers.Authorization?.Parameter);
            if (request.Method != HttpMethod.Get) Interlocked.Increment(ref Writes);
            if (Offline) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            var reply = new HttpResponseMessage(HttpStatusCode.OK);
            reply.Headers.CacheControl = new CacheControlHeaderValue { NoStore = true };
            if (request.RequestUri.AbsolutePath == "/eco-sync/v1/me/vault")
                reply.Content = new StringContent(NumaSyncDiscovery.Encode(binding), Encoding.UTF8, "application/json");
            else
            {
                Assert.Equal(binding.HistoryGeneration, Assert.Single(request.Headers.GetValues("X-Numa-History")));
                Assert.Equal(binding.VaultId, Assert.Single(request.Headers.GetValues("X-Numa-Vault")));
                Assert.Equal("/eco-sync/v1/spaces/space-a/pull", request.RequestUri.AbsolutePath);
                var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
                Assert.NotEqual("old", query["cursor"]);
                object[] deltas = [];
                if (query["type"] == "numa.note" && query["cursor"] == null)
                {
                    Interlocked.Increment(ref Reads);
                    deltas = [new { seq = 2, recordId = "id", key = "Apagada.md", body = Body,
                        deleted = false, author = "author-b", revision = SyncRevision.Of("Apagada.md", Body) }];
                }
                reply.Content = JsonContent.Create(new { deltas, nextCursor = "new", hasMore = false });
            }
            return Task.FromResult(reply);
        }
    }
}
#endif
