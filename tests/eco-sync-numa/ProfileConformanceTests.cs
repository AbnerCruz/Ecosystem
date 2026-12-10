using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ecosystem.Sync.Server;
using Institution.Core.Integration;
using Urbe.Client;
using Urbe.Core;
using Urbe.Core.Sync;

namespace Ecosystem.Sync.Tests;

/// <summary>
/// Conformance of the published write profile <c>numa.note-write</c> (platform/eco-sync/profiles). One set of vectors, two sides:
/// the real Numa code (provider) computes the same revisions and refuses the same paths, and the Mai writer (consumer) follows the
/// profile as data and agrees on every vector. Then Mai writes through the real server (loopback) and a Numa folder vault pulls
/// the result as normal, editable notes. Only this root test project knows both sides (NN-002, NN-007).
/// </summary>
public sealed class ProfileConformanceTests : IAsyncDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _dir = Directory.CreateTempSubdirectory("profile-conf-").FullName;
    private readonly List<TestHost> _hosts = [];

    public async ValueTask DisposeAsync()
    {
        foreach (var h in _hosts) await h.DisposeAsync();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static string P(string name) => Path.Combine(AppContext.BaseDirectory, "profiles", name);
    private static WriteProfile Profile() => WriteProfile.Load(P("numa-note.write-profile.v1.json"));
    private static JsonObject Fixtures() => (JsonObject)JsonNode.Parse(File.ReadAllText(P(Path.Combine("conformance", "numa-note.write-profile.v1.fixtures.json"))))!;
    private static IEnumerable<JsonObject> Cases(string key) => Fixtures()[key]!.AsArray().Select(n => (JsonObject)n!);
    public static IEnumerable<object[]> PathCases() => Cases("paths").Select(c => new object[] { c["id"]!.ToString() });
    private static JsonObject PathCase(string id) => Cases("paths").Single(c => c["id"]!.ToString() == id);
    private static HashSet<string> ReaderRules() => JsonNode.Parse(File.ReadAllText(P("numa-note.write-profile.v1.json")))!["path"]!["enforcedByReader"]!.AsArray().Select(r => r!.ToString()).ToHashSet();

    // ---- the profile itself

    [Fact]
    public void ProfileDeclaresTheRecordTypeAndMatchesItsSchemaShape()
    {
        var p = Profile();
        Assert.Equal("numa.note", p.RecordType);
        Assert.Equal("numa.note-write", p.Id);
        var schema = JsonNode.Parse(File.ReadAllText(P("eco-sync-write-profile.v1.schema.json")))!["properties"]!.AsObject();
        var profile = JsonNode.Parse(p.Json)!.AsObject();
        foreach (var k in profile.Select(x => x.Key)) Assert.True(schema.ContainsKey(k), "profile field not in the schema: " + k);
    }

    // ---- provider side: the real Numa code

    [Fact]
    public void Numa_ComputesTheRevisionsOfTheVectors()
    {
        foreach (var v in Cases("revisions"))
        {
            var body = v["body"]!.ToString(); var path = v["path"]!.ToString();
            Assert.Equal(v["contentHash"]!.ToString(), SyncRevision.HashContent(body));
            Assert.Equal(v["revision"]!.ToString(), SyncRevision.Of(path, body));
            Assert.Equal(v["revision"]!.ToString(), SyncRevision.OfHash(path, v["contentHash"]!.ToString()));
        }
    }

    [Theory, MemberData(nameof(PathCases))]
    public async Task Numa_RefusesExactlyTheReaderEnforcedPathViolations(string id)
    {
        var c = PathCase(id);
        var engine = await OpenEngineAsync();
        var violates = c["violates"]?.ToString();
        var refused = violates is not null && ReaderRules().Contains(violates);
        var path = c["path"]!.ToString();
        if (refused) Assert.Throws<ArgumentException>(() => engine.RecordEdit(Guid.NewGuid().ToString(), path, "x"));
        else Assert.NotNull(engine.RecordEdit(Guid.NewGuid().ToString(), path, "x"));
    }

    // ---- consumer side: Mai's writer follows the profile as data

    [Fact]
    public void Mai_ComputesTheSameRevisionsAsTheVectors()
    {
        var p = Profile();
        foreach (var v in Cases("revisions"))
        {
            var h = p.ContentHash(v["body"]!.ToString());
            Assert.Equal(v["contentHash"]!.ToString(), h);
            Assert.Equal(v["revision"]!.ToString(), p.Revision(v["path"]!.ToString(), h));
        }
    }

    [Theory, MemberData(nameof(PathCases))]
    public void Mai_JudgesEveryPathVectorLikeTheProfile(string id)
    {
        var c = PathCase(id);
        var p = Profile();
        Assert.Equal(c["violates"]?.ToString(), p.PathViolation(c["path"]!.ToString()));
        Assert.Equal(c["valid"]!.GetValue<bool>(), p.PathProblem(c["path"]!.ToString()) is null);
    }

    [Fact]
    public void Mai_JudgesTheDesignatedFolderVectors()
    {
        var p = Profile();
        foreach (var c in Cases("prefixes"))
            Assert.True(c["valid"]!.GetValue<bool>() == (p.PrefixProblem(c["prefix"]!.ToString()) is null), "prefix " + c["id"]);
    }

    // ---- Mai writes through the real server; a Numa folder vault pulls editable notes

    [Fact]
    public async Task MaiWrites_NumaFolderVaultPullsNormalEditableNotes()
    {
        var host = await TestHost.StartAsync();
        _hosts.Add(host);
        var profile = Profile();
        using var http = new HttpClient { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(30) };
        var writer = new EcoSyncWriter(http, "space-a", TestHost.TokenA, profile);
        var notes = new[] { ("Mai/Resumo.md", "# Resumo\nescrito pela Mai"), ("Mai/Pasta/Detalhe.md", "detalhe") };
        foreach (var (path, body) in notes)
        {
            var hash = profile.ContentHash(body);
            var rid = NoteLedgerIds.RecordId("space-a", "job-1", path);
            var r = writer.Put("mai-test", NoteLedgerIds.OpId(rid, hash), rid, null, profile.Revision(path, hash), path, body, hash);
            Assert.Equal(EcoPushOutcome.Accepted, r.Outcome);
        }

        var numa = await OpenAsync(host, "numa");
        var (_, pull) = numa.Host.Engine.Sync();
        Assert.NotNull(pull);
        Assert.Equal("# Resumo\nescrito pela Mai", File.ReadAllText(Path.Combine(numa.Root, "Mai", "Resumo.md")));
        Assert.Equal("detalhe", File.ReadAllText(Path.Combine(numa.Root, "Mai", "Pasta", "Detalhe.md")));

        // editable: the person edits it in Numa and the edit syncs back as a normal revision
        await numa.Storage.SaveExistingTextFileAsync("Mai/Resumo.md", "# Resumo\neditado no Numa", Ct);
        numa.Library.Edited("Mai/Resumo.md", "# Resumo\neditado no Numa", 2_000);
        await numa.Storage.SaveNotesRecordAsync(numa.Library.Serialize(), Ct);
        numa.Host.Reconcile();
        var (push, _) = numa.Host.Engine.Sync();
        Assert.True(push.Accepted >= 1, "the edit of a Mai-written note must be accepted by the server");

        // and the writer never overwrites it: same path, other content, from the old revision -> conflict
        var body2 = "# Resumo\nreescrito pela Mai";
        var h2 = profile.ContentHash(body2);
        var rid2 = NoteLedgerIds.RecordId("space-a", "job-1", "Mai/Resumo.md");
        var again = writer.Put("mai-test", NoteLedgerIds.OpId(rid2, h2), rid2, profile.Revision("Mai/Resumo.md", profile.ContentHash(notes[0].Item2)), profile.Revision("Mai/Resumo.md", h2), "Mai/Resumo.md", body2, h2);
        Assert.Equal(EcoPushOutcome.Conflict, again.Outcome);
    }

    // ---- helpers

    private sealed class Vault
    {
        public required string Root; public required FolderVaultStorage Storage; public required NoteLibrary Library; public NoteSyncHost Host = null!;
        public LegacyTrash Trash = new();
    }

    private async Task<Vault> OpenAsync(TestHost? host, string name)
    {
        var root = Path.Combine(_dir, name);
        Directory.CreateDirectory(Path.Combine(root, ".urbe"));
        File.WriteAllText(Path.Combine(root, ".urbe", "mapa.json"), "{\"v\":4,\"notas\":{}}");
        var storage = new FolderVaultStorage(_ => Task.FromResult<string?>(root), Path.Combine(_dir, "sel-" + name + ".json"));
        var snapshot = await storage.PickAsync(Ct) ?? throw new InvalidOperationException();
        string? Text(string path) => snapshot.Files.FirstOrDefault(f => string.Equals(f.Key, path, StringComparison.OrdinalIgnoreCase)).Value is { } f
            ? Encoding.UTF8.GetString(f.Bytes.Span).TrimStart('﻿') : null;
        var notes = snapshot.Documents.Where(d => d.Text is not null).ToList();
        var known = NoteLibrary.Ids(notes.Select(n => n.Path), Text(NoteLibrary.Path), snapshot.MapJson);
        var library = NoteLibrary.Open(notes.Select(n => (n.Path, n.Text!, known[n.Path] ?? DocumentModel.CreateDocumentId())).ToList(), Text(NoteLibrary.Path), snapshot.MapJson, null, await storage.ListFolderPathsAsync());
        var v = new Vault { Root = root, Storage = storage, Library = library };
        NoteSyncSettings.Set(storage.OpenSyncStorage()!, true);
        var http = new HttpClient { BaseAddress = host?.BaseAddress ?? new Uri("http://127.0.0.1:1/"), Timeout = TimeSpan.FromSeconds(30) };
        v.Host = NoteSyncHost.TryOpen(storage, library, () => v.Trash, new HttpSyncAuthority(http, "space-a", () => TestHost.TokenA))!;
        return v;
    }

    private async Task<SyncEngine> OpenEngineAsync() => (await OpenAsync(null, "paths-" + Guid.NewGuid().ToString("N")[..6])).Host.Engine;
}
