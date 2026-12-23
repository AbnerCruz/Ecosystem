using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Threading;
using Urbe.Core;
using Urbe.Core.Assistant;
using Urbe.Core.Sync;

namespace Urbe.Client.Tests;

public sealed partial class HeadlessUiTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task P25_NotePathChangesPropagateAndStaleDeleteNeverWins(bool legacy) =>
        Assert.True(await Session.Dispatch<bool>(async () =>
    {
        var root = Directory.CreateTempSubdirectory("numa-moves-");
        var savedState = UrbeApp.LocalStatePath;
        UrbeApp.LocalStatePath = Path.Combine(root.FullName, "state.json");
        try
        {
            using var server = new NoteHistory(legacy);
            await using var first = new NoteScreen(root, "alice", server);
            await using var second = new NoteScreen(root, "bea", server);
            await first.OpenAsync();
            await second.OpenAsync();

            Assert.Equal("Nota.md", await first.View.CreateNoteInNotesAsync("Nota"));
            await first.EditAsync("Nota.md", "texto de origem");
            await first.SyncAsync();
            await second.SyncAsync();
            var originalId = second.View.Library!.Store.Get("Nota.md")!.Id;
            await first.View.RenameNoteAsync("Nota.md", "Rascunho.md");
            var rename = Assert.Single(first.State.Ops);
            Assert.Equal(SyncOperationKind.Rename, rename.Kind);
            Assert.Equal(SyncRevision.Of("Nota.md", "texto de origem"), rename.BaseRevision);
            Assert.Equal("Rascunho.md", rename.Path);
            await first.OpenAsync();
            await first.SyncAsync();
            await second.SyncAsync();
            Assert.False(File.Exists(second.FileFor("Nota.md")));
            Assert.Equal("texto de origem", File.ReadAllText(second.FileFor("Rascunho.md")));
            Assert.Equal(originalId, second.View.Library!.Store.Get("Rascunho.md")!.Id);
            Assert.Empty(second.State.Ops);

            // An ordinary removal is reversible in the other vault. Reusing the name creates
            // a distinct id; it must not edit, inherit or resurrect the previous tombstone.
            Assert.True(await first.View.DeleteNoteAsync("Rascunho.md", confirmed: true));
            var removed = Assert.Single(first.State.Ops);
            Assert.Equal(SyncOperationKind.Delete, removed.Kind);
            Assert.Equal(rename.NoteId, removed.NoteId);
            Assert.Equal(rename.ResultRevision(), removed.BaseRevision);
            Assert.Null(removed.ContentHash);
            Assert.Equal("Rascunho.md", await first.View.CreateNoteInNotesAsync("Rascunho"));
            await first.EditAsync("Rascunho.md", "base confirmada");
            await first.SyncAsync();
            await second.SyncAsync();
            Assert.Contains("Rascunho.md", second.View.TrashOriginalPaths());
            Assert.Contains("texto de origem", File.ReadAllText(second.FileFor(LegacyTrash.Path)));
            Assert.True(second.State.Notes[removed.NoteId].Deleted);
            Assert.Equal(removed.BaseRevision, first.State.Notes[removed.NoteId].DeletedFrom);
            Assert.Null(second.State.Notes[removed.NoteId].DeletedFrom);
            var replacement = Assert.Single(first.State.Notes, pair => !pair.Value.Deleted);
            Assert.NotEqual(removed.NoteId, replacement.Key);
            Assert.Equal("base confirmada", File.ReadAllText(second.FileFor("Rascunho.md")));

            // First is offline while the other person edits the revision first has just trashed.
            Assert.True(await first.View.DeleteNoteAsync("Rascunho.md", confirmed: true));
            var deletion = Assert.Single(first.State.Ops);
            Assert.Equal(replacement.Value.Revision, deletion.BaseRevision);
            await second.EditAsync("Rascunho.md", "edição da outra pessoa");
            await second.SyncAsync();
            await first.OpenAsync();
            await first.SyncAsync();
            Assert.False(File.Exists(first.FileFor("Rascunho.md")));
            Assert.Contains("base confirmada", File.ReadAllText(first.FileFor(LegacyTrash.Path)));
            var copy = Assert.Single(Directory.GetFiles(first.FileFor("Conflitos"), "*.md"));
            Assert.Equal("edição da outra pessoa", File.ReadAllText(copy));
            Assert.NotNull(first.View.Library!.Store.Get("Conflitos/" + Path.GetFileName(copy)));
            Assert.Equal("edição da outra pessoa", File.ReadAllText(second.FileFor("Rascunho.md")));
            Assert.Equal("edição da outra pessoa", server.Latest);
            Assert.Equal(SyncOperationStatus.Conflict, Assert.Single(first.State.Ops).Status);
            Assert.Equal(legacy ? null : "bea", first.State.Incoming[replacement.Key].Author);
            var attempts = server.Sent.Count;
            await first.OpenAsync();
            await first.SyncAsync();
            Assert.Equal(attempts, server.Sent.Count);
            Assert.Single(server.Sent, id => id == deletion.OpId);
            Assert.False(first.Journal.HasPending);
            Assert.Equal(removed.BaseRevision, first.State.Notes[removed.NoteId].DeletedFrom);
            var copyPath = "Conflitos/" + Path.GetFileName(copy);
            Assert.Equal(AccountNoteJournalStatus.Conflict, first.Journal.Inspect(copyPath, File.ReadAllText(copy)));
            Assert.True(first.Journal.TryGetConflict(copyPath, out var origin));
            Assert.Equal(legacy ? null : "bea", origin.Author);
            Assert.Equal(deletion.OpId, Assert.Single(first.State.Ops).OpId);
            Assert.Equal(copy, Assert.Single(Directory.GetFiles(first.FileFor("Conflitos"), "*.md")));
            Assert.Equal("edição da outra pessoa", File.ReadAllText(copy));
            return true;
        }
        finally
        {
            UrbeApp.LocalStatePath = savedState;
            root.Delete(true);
        }
    }, TestContext.Current.CancellationToken));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task P25_NotePathRecoveryRequiresMatchingTrashEvidence(bool verified) =>
        Assert.True(await Session.Dispatch<bool>(async () =>
    {
        var root = Directory.CreateTempSubdirectory("numa-recovery-");
        var savedState = UrbeApp.LocalStatePath;
        UrbeApp.LocalStatePath = Path.Combine(root.FullName, "state.json");
        try
        {
            using var server = new NoteHistory(false);
            await using var screen = new NoteScreen(root, "alice", server);
            await screen.OpenAsync();
            Assert.Equal("Teste.md", await screen.View.CreateNoteInNotesAsync("Teste"));
            await screen.EditAsync("Teste.md", "última revisão");
            await screen.SyncAsync();
            var doc = screen.View.Library!.Store.Get("Teste.md")!;
            var move = screen.Journal.PrepareMove(doc.Path, null, doc.Content, doc.Id, 10)!;
            Assert.Empty(screen.State.Ops);
            // End before the second journal commit. An unrelated trash entry is not a receipt.
            await screen.Storage.TrashTextFileAsync(doc.Path, new LegacyTrash().ExportWith(doc, verified ? 10 : 9));
            await screen.OpenAsync();
            await screen.OpenAsync();
            var attempts = server.Sent.Count;
            if (verified)
            {
                Assert.Equal(move.OpId, Assert.Single(screen.State.Ops).OpId);
                Assert.Null(screen.State.PreparedMove);
            }
            else
            {
                Assert.Equal(move, screen.State.PreparedMove);
                Assert.Empty(screen.State.Ops);
            }
            await screen.SyncAsync();
            Assert.Equal(attempts + (verified ? 1 : 0), server.Sent.Count);
            Assert.Equal(verified ? null : "última revisão", server.Latest);
            return true;
        }
        finally
        {
            UrbeApp.LocalStatePath = savedState;
            root.Delete(true);
        }
    }, TestContext.Current.CancellationToken));

    private sealed class NoteScreen(DirectoryInfo root, string principal, NoteHistory history) : IAsyncDisposable
    {
        private readonly DirectoryInfo _dir = root.CreateSubdirectory(principal);
        private readonly CancellationTokenSource _grant = new();
        private Window? _window;
        internal MainView View { get; private set; } = null!;
        internal FolderVaultStorage Storage { get; private set; } = null!;
        internal AccountNoteJournal Journal { get; private set; } = null!;
        private string Queue => Path.Combine(_dir.FullName, "queue");
        private string Vault => Path.Combine(_dir.FullName, "files");
        internal string FileFor(string path) => Path.Combine(Vault, path);
        internal SyncJournalState State => SyncJournal.Open(new FolderAssistantStorage(Path.Combine(Queue, "notes"))).State;

        internal async Task OpenAsync()
        {
            await CloseAsync();
            Directory.CreateDirectory(Vault);
            Storage = new FolderVaultStorage(_ => Task.FromResult<string?>(Vault), Path.Combine(_dir.FullName, "sel.json"));
            View = new MainView(Storage);
            _window = new Window { Width = 390, Height = 800, Content = View };
            _window.Show();
            await View.OpenVaultAsync();
            Assert.True(await View.BindAccountTablesAsync(Vault,
                new(new("https://issuer.invalid", principal, "server", "space"), new Uri("https://sync.invalid/"), _ => null,
                    new(Queue, principal, "vault", "generation", (_, _, _, _) => false)), _grant.Token));
            Journal = new AccountNoteJournal(Path.Combine(Queue, "notes"), principal + "/generation");
            View.AccountNoteCreated = (path, text) => Journal.Save(path, text, true);
            View.AccountNotePersisted = (path, text) => Journal.Save(path, text, false);
        }

        internal async Task EditAsync(string path, string text)
        {
            View.Editor.Open(new CityNote(path, File.ReadAllText(FileFor(path))));
            View.Editor.SetMode(EditorMode.Fonte);
            View.Editor.Editor.Text = text;
            Assert.True(await View.Editor.SaveAsync());
            Assert.Equal("saved", View.Editor.SaveState);
            Assert.Equal(text, File.ReadAllText(FileFor(path)));
        }

        internal async Task SyncAsync()
        {
            using var http = new HttpClient(history, disposeHandler: false) { BaseAddress = new Uri("https://sync.invalid/") };
            var authority = new HttpSyncAuthority(http, "space", () => principal);
            Assert.True(await Task.Run(() => Journal.Sync(authority, (delta, known, conflict) =>
                Dispatcher.UIThread.InvokeAsync<bool>(() => View.ApplyAccountNoteDeltaAsync(delta, known, conflict,
                    _grant.Token, () => true, () => { })).GetAwaiter().GetResult(), _grant.Token), _grant.Token));
        }

        private async Task CloseAsync()
        {
            if (_window == null) return;
            await View.FlushPendingAsync();
            await View.CloseAccountTablesAsync();
            _window.Close();
            _window = null;
        }

        public async ValueTask DisposeAsync()
        {
            await CloseAsync();
            _grant.Dispose();
        }
    }

    // In-process transport only. The real HTTP client supplies the wire operation, and
    // the authenticated principal, never the author field of an upload, stamps each delta.
    private sealed class NoteHistory(bool legacy) : HttpMessageHandler
    {
        private readonly List<JsonObject> _log = [];
        internal List<Guid> Sent { get; } = [];
        internal string? Latest => (string?)_log[^1]["body"];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var author = request.Headers.Authorization!.Parameter!;
            if (request.Method == HttpMethod.Get)
            {
                var cursor = System.Web.HttpUtility.ParseQueryString(request.RequestUri!.Query)["cursor"];
                var from = cursor == null ? 0 : int.Parse(cursor);
                return Reply(new { deltas = _log.Skip(from), nextCursor = _log.Count.ToString(), hasMore = false });
            }
            var push = JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!.AsObject();
            Assert.False(push.ContainsKey("author"));
            var opId = Guid.Parse((string)push["opId"]!);
            Sent.Add(opId);
            var recordId = (string)push["recordId"]!;
            var current = _log.LastOrDefault(item => (string?)item["recordId"] == recordId);
            var canonicalRevision = (string?)current?["revision"];
            if ((string?)push["expectedRevision"] != canonicalRevision)
                return Reply(new { outcome = "conflict", canonicalRevision, receipt = new { opId, recordId, revision = canonicalRevision, seq = _log.Count } });
            var revision = (string)push["revision"]!;
            var kind = (string)push["kind"]!;
            var deleted = kind == "delete";
            var key = deleted ? (string)current!["key"]! : (string)push["key"]!;
            var body = kind == "rekey" ? (string)current!["body"]! : (string?)push["body"];
            if (kind != "put") Assert.False(push.ContainsKey("body"));
            if (deleted) Assert.False(push.ContainsKey("bodyHash"));
            else Assert.Equal(SyncRevision.HashContent(body!), (string?)push["bodyHash"]);
            Assert.Equal(deleted ? SyncRevision.Tombstone(recordId) : SyncRevision.Of(key, body!), revision);
            var seq = _log.Count + 1;
            var entry = new JsonObject
            {
                ["seq"] = seq, ["recordType"] = "numa.note", ["recordId"] = recordId, ["revision"] = revision,
                ["key"] = key, ["body"] = body, ["deleted"] = deleted
            };
            if (!legacy) entry["author"] = author;
            _log.Add(entry);
            return Reply(new { outcome = "accepted", receipt = new { opId, recordId, revision, seq } });
        }

        private static HttpResponseMessage Reply(object data) =>
            new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(data)) };
    }
}
