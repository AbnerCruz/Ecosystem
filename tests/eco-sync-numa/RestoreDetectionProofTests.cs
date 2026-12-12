using System.Net;
using Microsoft.Data.Sqlite;
using Urbe.Core.Assistant;
using Urbe.Core.Sync;

namespace Ecosystem.Sync.Tests;

/// <summary>
/// Prova C, isolated proof (test code only; no contract, server or production change): how can a Numa client tell a RESTORED server from a valid
/// one, when the old cursor (RestoredServerTests: Gap_*) is no longer beyond the head? Two detectors are compared on the same synthetic scenarios:
///  1. the CURRENT one: the server refuses the old cursor (400 "cursor além da cabeça");
///  2. an EXPLICIT HISTORY GENERATION: an id that lives outside the database file (a sidecar the restore procedure replaces), which the server
///     would send on every answer and the client would keep next to its cursor. Here a test-only proxy plays the server's part by adding the header
///     (the real server and contract are untouched); that is the whole simulation, and it is why this is a proposal, not a finding about the product.
/// The second half (<see cref="RestoreReconcilePrototypeTests"/>) shows, with the journal's public API, what a client may do after detecting a
/// restore without resending everything and without resurrecting deletions. Both halves are evidence for a decision; neither is the decision.
/// </summary>
public sealed class RestoreDetectionProofTests : IAsyncDisposable
{
    internal const string GenerationHeader = "X-Eco-History-Generation";
    private readonly List<IAsyncDisposable> _owned = [];
    private readonly List<string> _dirs = [];
    public async ValueTask DisposeAsync() { foreach (var o in _owned) await o.DisposeAsync(); foreach (var d in _dirs) try { Directory.Delete(d, true); } catch (IOException) { } }

    /// <summary>The "server side" of the simulation: adds the generation read from a file next to (not inside) the database.</summary>
    internal sealed class GenerationProxy(Func<string?> read) : DelegatingHandler(new SocketsHttpHandler())
    {
        public string? LastSeen;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var res = await base.SendAsync(request, ct);
            if (read() is { } g) { res.Headers.TryAddWithoutValidation(GenerationHeader, g); LastSeen = g; }
            return res;
        }
    }

    internal sealed class MemoryVault : ISyncVault
    {
        public readonly Dictionary<string, SyncLocalNote> Notes = [];
        public SyncLocalNote? Find(string noteId) => Notes.GetValueOrDefault(noteId);
        public void Put(SyncLocalNote note) => Notes[note.NoteId] = note;
        public void Remove(string noteId) => Notes.Remove(noteId);
    }

    internal sealed class Client
    {
        public required string Dir; public required MemoryVault Vault; public required GenerationProxy Proxy; public required HttpClient Http;
        public required ISyncAuthority Authority; public required IAssistantStorage Storage; public required SyncEngine Engine0;
        public SyncEngine Engine = null!;
        /// <summary>What the proposal would store next to the cursor: the generation seen when the last sync finished.</summary>
        public string? RecordedGeneration;
        public void Open() => Engine = new SyncEngine(Storage, Vault, Authority);
        public void Write(string id, string path, string text) { Vault.Put(new SyncLocalNote(id, path, text)); Engine.RecordEdit(id, path, text); }
        public SyncPushSummary SyncOk() { var (push, pull) = Engine.Sync(); Assert.False(push.Interrupted); Assert.False(pull!.Interrupted); RecordedGeneration = Proxy.LastSeen; return push; }
    }

    internal sealed class Rig
    {
        public required TestHost Host; public required string GenerationFile; public required string Root;
        public string? Generation { get => File.Exists(GenerationFile) ? File.ReadAllText(GenerationFile) : null; set { if (value is null) File.Delete(GenerationFile); else File.WriteAllText(GenerationFile, value); } }
        public Client NewClient(string name)
        {
            var dir = Path.Combine(Root, name); Directory.CreateDirectory(dir);
            var proxy = new GenerationProxy(() => Generation);
            var http = new HttpClient(proxy) { BaseAddress = Host.BaseAddress, Timeout = TimeSpan.FromSeconds(10) };
            var storage = new FolderAssistantStorage(dir);
            var vault = new MemoryVault();
            var authority = new HttpSyncAuthority(http, "space-a", () => TestHost.TokenA);
            var c = new Client { Dir = dir, Vault = vault, Proxy = proxy, Http = http, Authority = authority, Storage = storage, Engine0 = null! };
            c.Open();
            return c;
        }
    }

    internal static async Task<Rig> NewRigAsync(List<IAsyncDisposable> owned, List<string> dirs)
    {
        var host = await TestHost.StartAsync(); owned.Add(host);
        var root = Directory.CreateTempSubdirectory("numa-restore-proof-").FullName; dirs.Add(root);
        var rig = new Rig { Host = host, Root = root, GenerationFile = Path.Combine(host.Dir, "history-generation.txt") };
        rig.Generation = "gen-" + Guid.NewGuid().ToString("N")[..8];
        return rig;
    }

    internal static void BackupDb(TestHost h, string file)
    {
        using var src = new SqliteConnection($"Data Source={h.DbPath};Mode=ReadOnly;Pooling=False");
        using var dst = new SqliteConnection($"Data Source={file};Pooling=False");
        src.Open(); dst.Open(); src.BackupDatabase(dst);
    }

    internal static Task RestoreDb(TestHost h, string backup) => h.RestartWithAsync(db =>
    {
        File.Copy(backup, db, overwrite: true);
        foreach (var ext in new[] { "-wal", "-shm" }) if (File.Exists(db + ext)) File.Delete(db + ext);
    });

    /// <summary>Detector 1: ask for the page after the client's cursor; a 400 means the cursor is beyond the head (what the client sees today).</summary>
    private static bool DetectsByCursorError(Client c)
    {
        try { c.Authority.Pull(c.Engine.Cursor, 1); return false; }
        catch (SyncCursorRejectedException) { return true; }          // the typed form of that 400 (it carried a cursor and names it)
        catch (HttpRequestException e) { return e.StatusCode == HttpStatusCode.BadRequest; }
    }

    /// <summary>Detector 2: any answer of the server carries the generation; it differs from the one recorded at the last finished sync.</summary>
    private static async Task<bool> DetectsByGeneration(Client c)
    {
        using var res = await c.Http.GetAsync("eco-sync/v1/info", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var seen = res.Headers.TryGetValues(GenerationHeader, out var v) ? v.Single() : null;
        return seen != c.RecordedGeneration;
    }

    public enum Event { None, RestartSameDatabase, RestoreBackup }

    [Theory]
    //   name                                   event                   bump   sidecarWithBackup  sidecarLost  othersWrite  cursorSays generationSays
    [InlineData("valid history, others write",   Event.None,             false, false, false, 3, false, false)]
    [InlineData("same database reopened",        Event.RestartSameDatabase, false, false, false, 3, false, false)]
    [InlineData("restored, head below cursor",   Event.RestoreBackup,    true,  false, false, 0, true,  true)]
    [InlineData("restored, head caught up",      Event.RestoreBackup,    true,  false, false, 3, false, true)]    // the false "Tudo sincronizado"
    [InlineData("restored, operator forgot bump",Event.RestoreBackup,    false, false, false, 3, false, false)]   // generation depends on the runbook step
    [InlineData("restored, sidecar in backup",   Event.RestoreBackup,    false, true,  false, 3, false, false)]   // a generation stored with the backup comes back with it
    [InlineData("valid, sidecar file lost",      Event.None,             false, false, true,  3, false, true)]    // false positive: safe direction (a reconcile is idempotent)
    public async Task TheTwoDetectorsOnTheSameScenarios(string name, Event @event, bool bump, bool sidecarInBackup, bool sidecarLost, int othersWrite, bool cursorSays, bool generationSays)
    {
        Assert.False(string.IsNullOrEmpty(name));   // the row's name is the label of the scenario in the test report
        var rig = await NewRigAsync(_owned, _dirs);
        var a = rig.NewClient("A"); var other = rig.NewClient("other");
        a.Write("doc_estudo", "Estudo.md", "v1"); a.Write("doc_outra", "Outra.md", "outra");
        a.SyncOk();                                                               // head 2
        var backup = Path.Combine(rig.Host.Dir, "backup.db"); BackupDb(rig.Host, backup);
        var generationAtBackup = rig.Generation;
        a.Write("doc_estudo", "Estudo.md", "v2"); a.Write("doc_terceira", "Terceira.md", "so no historico perdido");
        a.SyncOk();                                                               // head 4, A's cursor c1.4, generation recorded
        Assert.Equal("c1.4", a.Engine.Cursor);

        switch (@event)
        {
            case Event.RestartSameDatabase: await rig.Host.RestartAsync(); break;
            case Event.RestoreBackup:
                await RestoreDb(rig.Host, backup);
                if (sidecarInBackup) rig.Generation = generationAtBackup;          // the sidecar was part of the backed-up set: it returns
                else if (bump) rig.Generation = "gen-" + Guid.NewGuid().ToString("N")[..8]; // the restore procedure replaces it
                break;
        }
        if (sidecarLost) rig.Generation = null;
        for (var i = 0; i < othersWrite; i++) { other.Write("doc_o" + i, "Outro" + i + ".md", "de outro " + i); }
        if (othersWrite > 0) other.SyncOk();

        Assert.Equal(cursorSays, DetectsByCursorError(a));
        Assert.Equal(generationSays, await DetectsByGeneration(a));
    }
}
