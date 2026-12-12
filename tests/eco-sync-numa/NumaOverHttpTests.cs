using System.Text;
using Ecosystem.Sync.Server;
using Urbe.Client;
using Urbe.Core;
using Urbe.Core.Sync;

namespace Ecosystem.Sync.Tests;

/// <summary>Two real folder vaults of Numa syncing through the real eco-sync server over HTTP (loopback, Kestrel, SQLite file).</summary>
public sealed class NumaOverHttpTests : IAsyncDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("numa-http-").FullName;
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private const string Mapa = "{\"v\":4,\"notas\":{}}";

    public async ValueTask DisposeAsync()
    {
        foreach (var h in _hosts) await h.DisposeAsync();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private readonly List<TestHost> _hosts = [];

    /// <summary>Forwards the request to the server and then drops the answer, as a flaky network does.</summary>
    private sealed class LoseAckHandler : DelegatingHandler
    {
        public LoseAckHandler() : base(new SocketsHttpHandler()) { }
        public volatile bool LoseNextPush;
        private HttpResponseMessage Maybe(HttpRequestMessage r, HttpResponseMessage res)
        {
            if (!LoseNextPush || r.Method != HttpMethod.Post) return res;
            LoseNextPush = false; res.Dispose();
            throw new HttpRequestException("resposta perdida");
        }
        protected override HttpResponseMessage Send(HttpRequestMessage r, CancellationToken ct) => Maybe(r, base.Send(r, ct));
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) => Maybe(r, await base.SendAsync(r, ct));
    }

    private sealed class Device
    {
        public required string Root;
        public required FolderVaultStorage Storage;
        public required NoteLibrary Library;
        public LegacyTrash Trash = new();
        public NoteSyncHost Host = null!;
        public LoseAckHandler Net = null!;
        public string? Token = TestHost.TokenA;

        public async Task CreateAsync(string path, string content)
        {
            await Storage.CreateTextFileAsync(path, content, NumaOverHttpTests.Token);
            Library.AddNote(path, content, 1_000);
            await Storage.SaveNotesRecordAsync(Library.Serialize(), NumaOverHttpTests.Token);
            Host.Reconcile();
        }

        public async Task EditAsync(string path, string content)
        {
            await Storage.SaveExistingTextFileAsync(path, content, NumaOverHttpTests.Token);
            Library.Edited(path, content, 2_000);
            await Storage.SaveNotesRecordAsync(Library.Serialize(), NumaOverHttpTests.Token);
            Host.Reconcile();
        }

        public async Task RenameAsync(string from, string to)
        {
            await Storage.MoveTextFileAsync(from, to, NumaOverHttpTests.Token);
            NoteLibrary.MoveDocument(Library.Store, Library.Store.Get(from)!, to);
            await Storage.SaveNotesRecordAsync(Library.Serialize(), NumaOverHttpTests.Token);
            Host.Reconcile();
        }

        public async Task DeleteAsync(string path)
        {
            var doc = Library.Store.Get(path)!;
            await Storage.TrashTextFileAsync(path, Trash.ExportWith(doc, 3_000), NumaOverHttpTests.Token);
            Trash.Trash(Library.Store, doc.Id, 3_000);
            await Storage.SaveNotesRecordAsync(Library.Serialize(), NumaOverHttpTests.Token);
            Host.Reconcile();
        }

        public (SyncPushSummary Push, SyncPullSummary? Pull) Sync() { Host.Reconcile(); return Host.Engine.Sync(); }
        public string Id(string path) => Library.Store.Get(path)!.Id;
        public string Disk(string path) => File.ReadAllText(Path.Combine(Root, path));
        public bool Has(string path) => File.Exists(Path.Combine(Root, path));
        public IEnumerable<string> Notes() => Directory.GetFiles(Root, "*.md", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(Root, f).Replace('\\', '/')).Order();
    }

    private async Task<Device> OpenAsync(TestHost host, string name, string space = "space-a", string? token = TestHost.TokenA)
    {
        var root = Path.Combine(_dir, name);
        Directory.CreateDirectory(Path.Combine(root, ".urbe"));
        File.WriteAllText(Path.Combine(root, ".urbe", "mapa.json"), Mapa);
        var storage = new FolderVaultStorage(_ => Task.FromResult<string?>(root), Path.Combine(_dir, "sel-" + name + ".json"));
        var snapshot = await storage.PickAsync(Token) ?? throw new InvalidOperationException();
        string? Text(string path) => snapshot.Files.FirstOrDefault(f => string.Equals(f.Key, path, StringComparison.OrdinalIgnoreCase)).Value is { } f
            ? Encoding.UTF8.GetString(f.Bytes.Span).TrimStart('﻿') : null;
        var notes = snapshot.Documents.Where(d => d.Text is not null).ToList();
        var known = NoteLibrary.Ids(notes.Select(n => n.Path), Text(NoteLibrary.Path), snapshot.MapJson);
        var library = NoteLibrary.Open(notes.Select(n => (n.Path, n.Text!, known[n.Path] ?? DocumentModel.CreateDocumentId())).ToList(),
            Text(NoteLibrary.Path), snapshot.MapJson, null, await storage.ListFolderPathsAsync());
        var net = new LoseAckHandler();
        var http = new HttpClient(net) { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(30) };
        var device = new Device { Root = root, Storage = storage, Library = library, Net = net, Token = token };
        NoteSyncSettings.Set(storage.OpenSyncStorage()!, true);
        device.Host = NoteSyncHost.TryOpen(storage, library, () => device.Trash, new HttpSyncAuthority(http, space, () => device.Token))!;
        return device;
    }

    private async Task<(TestHost Host, Device A, Device B)> TwoAsync(long maxBody = 1024 * 1024)
    {
        var host = await TestHost.StartAsync(maxBody);
        _hosts.Add(host);
        return (host, await OpenAsync(host, "A"), await OpenAsync(host, "B"));
    }

    private static async Task<int> Revisions(TestHost host, string space = "space-a")
    {
        var (_, page) = await W.Pull(host.Http, TestHost.TokenA, space, "?limit=500");
        return page!["deltas"]!.AsArray().Count;
    }

    [Fact]
    public async Task CreateEditRenameDelete_RoundTripBetweenTwoVaults_WithTheSameIds()
    {
        var (host, a, b) = await TwoAsync();
        await a.CreateAsync("Ideias.md", "# Ideias\nprimeira");
        await a.CreateAsync("Pasta/Fundo.md", "no fundo");
        a.Sync(); b.Sync();
        Assert.Equal(["Ideias.md", "Pasta/Fundo.md"], b.Notes());
        Assert.Equal(a.Id("Ideias.md"), b.Id("Ideias.md"));

        await a.EditAsync("Ideias.md", "# Ideias\neditada");
        a.Sync(); b.Sync();
        Assert.Equal("# Ideias\neditada", b.Disk("Ideias.md"));

        await b.RenameAsync("Ideias.md", "Ideias novas.md");
        var id = b.Id("Ideias novas.md");
        b.Sync(); a.Sync();
        Assert.True(a.Has("Ideias novas.md"));
        Assert.False(a.Has("Ideias.md"));
        Assert.Equal(id, a.Id("Ideias novas.md"));
        await a.RenameAsync("Ideias novas.md", "ideias novas.md"); // case-only rename keeps the note
        a.Sync(); b.Sync();
        Assert.Equal(id, b.Id("ideias novas.md"));
        Assert.Equal(2, b.Notes().Count());

        await a.DeleteAsync("Pasta/Fundo.md");
        a.Sync(); b.Sync();
        Assert.False(b.Has("Pasta/Fundo.md"));

        var before = await Revisions(host);
        a.Sync(); b.Sync();
        Assert.Equal(before, await Revisions(host)); // nothing else moves
    }

    [Fact]
    public async Task ALostAck_IsRetriedWithTheSameOpId_AndMakesOneRevision()
    {
        var (host, a, b) = await TwoAsync();
        await a.CreateAsync("Ack.md", "texto");
        a.Net.LoseNextPush = true;
        var (push, pull) = a.Sync();
        Assert.True(push.Interrupted);
        Assert.Null(pull);
        Assert.Equal(1, push.Remaining);
        Assert.Equal(1, await Revisions(host)); // the server did record it
        var again = a.Sync();
        Assert.False(again.Push.Interrupted);
        Assert.Equal(1, again.Push.Accepted); // settled through the duplicate receipt
        Assert.Equal(0, again.Push.Remaining);
        Assert.Equal(1, await Revisions(host));
        b.Sync();
        Assert.Equal("texto", b.Disk("Ack.md"));
    }

    [Fact]
    public async Task AConflict_KeepsBothTexts_AndTheCopyReachesTheOtherVault()
    {
        var (_, a, b) = await TwoAsync();
        await a.CreateAsync("Disputa.md", "base");
        a.Sync(); b.Sync();
        await a.EditAsync("Disputa.md", "versão de A");
        await b.EditAsync("Disputa.md", "versão de B");
        a.Sync();
        var (push, _) = b.Sync();
        Assert.Equal(1, push.Conflicts);
        Assert.Equal("versão de A", b.Disk("Disputa.md"));
        var copy = Assert.Single(b.Notes(), n => n.Contains("(conflito "));
        Assert.Equal("versão de B", b.Disk(copy));
        b.Sync(); a.Sync();
        Assert.Equal("versão de B", a.Disk(copy));
    }

    [Fact]
    public async Task EditingAfterARemoteDelete_IsATombstoneRejection_TheTextSurvivesAsACopy_AndNothingResurrects()
    {
        var (host, a, b) = await TwoAsync();
        await a.CreateAsync("Plano.md", "original");
        a.Sync(); b.Sync();
        await a.DeleteAsync("Plano.md");
        a.Sync();
        await b.EditAsync("Plano.md", "trabalho offline de B");
        var (push, _) = b.Sync();
        Assert.Equal(1, push.Rejected);
        Assert.Contains(b.Notes(), n => n.Contains("(conflito "));
        Assert.Equal("trabalho offline de B", b.Disk(b.Notes().Single(n => n.Contains("(conflito "))));
        b.Sync(); a.Sync();
        Assert.False(a.Has("Plano.md"));
        Assert.False(b.Has("Plano.md"));
        var (_, page) = await W.Pull(host.Http, TestHost.TokenA, "space-a", "?limit=500");
        Assert.Contains(page!["deltas"]!.AsArray(), d => (bool)d!["deleted"]!);
    }

    [Fact]
    public async Task ServerRestart_LosesNothing_AndBothVaultsKeepSyncing()
    {
        var (host, a, b) = await TwoAsync();
        for (var i = 0; i < 5; i++) await a.CreateAsync($"Nota {i}.md", "conteúdo " + i);
        a.Sync();
        await host.RestartAsync();
        b.Sync();
        Assert.Equal(5, b.Notes().Count());
        await b.EditAsync("Nota 3.md", "editada depois do reinício");
        b.Sync(); a.Sync();
        Assert.Equal("editada depois do reinício", a.Disk("Nota 3.md"));
    }

    [Fact]
    public async Task ServerDown_KeepsEverythingPending_ThenSyncsWhenBack()
    {
        var (host, a, b) = await TwoAsync();
        await a.CreateAsync("Offline.md", "escrito sem servidor");
        await host.StopAsync();
        var (push, _) = a.Sync();
        Assert.True(push.Interrupted);
        Assert.Equal(1, push.Remaining);
        await host.RestartAsync();
        Assert.False(a.Sync().Push.Interrupted);
        b.Sync();
        Assert.Equal("escrito sem servidor", b.Disk("Offline.md"));
    }

    [Fact]
    public async Task ARevokedToken_StopsTheSync_WithoutLosingAnything_AndANewTokenResumes()
    {
        var (host, a, b) = await TwoAsync();
        await a.CreateAsync("Token.md", "um");
        a.Sync();
        host.Tokens.Revoke(TestHost.TokenA);
        await a.EditAsync("Token.md", "dois, depois da revogação");
        var (push, _) = a.Sync();
        Assert.True(push.Interrupted);
        Assert.Contains("401", push.Error);
        Assert.Equal(1, push.Remaining);
        host.Tokens.Add("dev-token-a-v2", "tenant-a", ("space-a", SpaceAccess.ReadWrite));
        a.Token = "dev-token-a-v2";
        b.Token = "dev-token-a-v2";
        Assert.False(a.Sync().Push.Interrupted);
        b.Sync();
        Assert.Equal("dois, depois da revogação", b.Disk("Token.md"));
    }

    [Fact]
    public async Task AnotherTenantsVault_CannotReachTheSpace_AndNothingLeaks()
    {
        var (host, a, _) = await TwoAsync();
        await a.CreateAsync("Privada.md", "só do tenant A");
        a.Sync();
        var intruder = await OpenAsync(host, "Intruso", space: "space-a", token: TestHost.TokenB);
        await intruder.CreateAsync("Invasao.md", "tentativa");
        var (push, pull) = intruder.Sync();
        Assert.True(push.Interrupted);
        Assert.Contains("404", push.Error);
        Assert.Null(pull);
        Assert.False(intruder.Has("Privada.md"));
        Assert.Equal(1, await Revisions(host)); // nothing was written by the intruder
    }

    [Fact]
    public async Task ANoteOverTheServerLimit_IsRejectedVisibly_AndTheOtherNotesStillSync()
    {
        var (_, a, b) = await TwoAsync(maxBody: 2048);
        await a.CreateAsync("Gigante.md", new string('g', 5000));
        await a.CreateAsync("Pequena.md", "cabe");
        var (push, _) = a.Sync();
        Assert.Equal(1, push.Rejected);
        Assert.Equal(1, push.Accepted);
        Assert.Contains(a.Host.Engine.Operations, o => o.Status == SyncOperationStatus.Rejected && o.Outcome!.Contains("413"));
        b.Sync();
        Assert.Equal(["Pequena.md"], b.Notes());
    }
}
