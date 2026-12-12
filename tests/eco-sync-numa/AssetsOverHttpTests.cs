using System.Text;
using Ecosystem.Sync.Server;
using Urbe.Client;
using Urbe.Core;
using Urbe.Core.Sync;

namespace Ecosystem.Sync.Tests;

/// <summary>
/// Folders (empty ones too) and attachments of two real Numa folder vaults through the real eco-sync server over HTTP: the same opaque record
/// types under wire v1 (<c>numa.folder</c>, <c>numa.attachment</c>, <c>numa.blob:*</c>), no new contract version.
/// </summary>
public sealed class AssetsOverHttpTests : IAsyncDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("numa-assets-http-").FullName;
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private const string Mapa = "{\"v\":4,\"notas\":{}}";
    private const string Mundo = "{\"mundo\":true}";
    private readonly List<TestHost> _hosts = [];

    public async ValueTask DisposeAsync()
    {
        foreach (var h in _hosts) await h.DisposeAsync();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    /// <summary>Lets a number of pushes through, then fails every one (the connection drops in the middle of an upload).</summary>
    private sealed class DropAfterHandler : DelegatingHandler
    {
        public DropAfterHandler() : base(new SocketsHttpHandler()) { }
        public int? DropAfter;
        private int _posts;
        public int Posts => _posts;
        private void Check(HttpRequestMessage r)
        {
            if (r.Method != HttpMethod.Post) return;
            if (DropAfter is { } n && Interlocked.Increment(ref _posts) > n) throw new HttpRequestException("conexão caiu");
            if (DropAfter is null) Interlocked.Increment(ref _posts);
        }
        protected override HttpResponseMessage Send(HttpRequestMessage r, CancellationToken ct) { Check(r); return base.Send(r, ct); }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) { Check(r); return base.SendAsync(r, ct); }
    }

    private sealed class Device
    {
        public required string Root;
        public required NoteSyncHost Host;
        public required NoteLibrary Library;
        public required FolderVaultStorage Storage;
        public required DropAfterHandler Net;

        public (AssetPushSummary Push, AssetPullSummary? Pull) Sync()
        {
            Host.Reconcile();
            Host.Engine.Sync();
            var r = Host.Assets!.Sync();
            Host.Assets.Reconcile();
            return r;
        }
        public string P(string path) => Path.Combine(Root, path);
        public bool HasFile(string path) => File.Exists(P(path));
        public bool HasDir(string path) => Directory.Exists(P(path));
        public byte[] Bytes(string path) => File.ReadAllBytes(P(path));
        public void Write(string path, byte[] bytes) { Directory.CreateDirectory(Path.GetDirectoryName(P(path))!); File.WriteAllBytes(P(path), bytes); }
        public IEnumerable<string> Files() => Directory.GetFiles(Root, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(Root, f).Replace('\\', '/')).Where(f => !f.StartsWith(".urbe/")).Order();
    }

    private async Task<Device> OpenAsync(TestHost host, string name)
    {
        var root = Path.Combine(_dir, name);
        Directory.CreateDirectory(Path.Combine(root, ".urbe"));
        File.WriteAllText(Path.Combine(root, ".urbe", "mapa.json"), Mapa);
        File.WriteAllText(Path.Combine(root, ".urbe", "mundo.json"), Mundo);
        var storage = new FolderVaultStorage(_ => Task.FromResult<string?>(root), Path.Combine(_dir, "sel-" + name + ".json"));
        var snapshot = await storage.PickAsync(Token) ?? throw new InvalidOperationException();
        string? Text(string path) => snapshot.Files.FirstOrDefault(f => string.Equals(f.Key, path, StringComparison.OrdinalIgnoreCase)).Value is { } f
            ? Encoding.UTF8.GetString(f.Bytes.Span).TrimStart('﻿') : null;
        var notes = snapshot.Documents.Where(d => d.Text is not null).ToList();
        var known = NoteLibrary.Ids(notes.Select(n => n.Path), Text(NoteLibrary.Path), snapshot.MapJson);
        var library = NoteLibrary.Open(notes.Select(n => (n.Path, n.Text!, known[n.Path] ?? DocumentModel.CreateDocumentId())).ToList(),
            Text(NoteLibrary.Path), snapshot.MapJson, null, await storage.ListFolderPathsAsync());
        var net = new DropAfterHandler();
        var http = new HttpClient(net) { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(30) };
        NoteSyncSettings.Set(storage.OpenSyncStorage()!, true);
        var trash = LegacyTrash.Read(Text(LegacyTrash.Path), null, out _);
        var syncHost = NoteSyncHost.TryOpen(storage, library, () => trash, new HttpSyncAuthority(http, "space-a", () => TestHost.TokenA))!;
        return new Device { Root = root, Host = syncHost, Library = library, Storage = storage, Net = net };
    }

    private async Task<(TestHost Host, Device A, Device B)> TwoAsync(long maxBody = 1024 * 1024)
    {
        var host = await TestHost.StartAsync(maxBody);
        _hosts.Add(host);
        return (host, await OpenAsync(host, "A"), await OpenAsync(host, "B"));
    }

    private static async Task<List<(string Id, string? Key, bool Deleted)>> Records(TestHost host, string type)
    {
        var (_, page) = await W.Pull(host.Http, TestHost.TokenA, "space-a", "?limit=500&type=" + Uri.EscapeDataString(type));
        return page!["deltas"]!.AsArray().Select(d => (d!["recordId"]!.GetValue<string>(), d["key"]?.GetValue<string>(), d["deleted"]!.GetValue<bool>())).ToList();
    }

    private static byte[] Random(int length, int seed) { var b = new byte[length]; new System.Random(seed).NextBytes(b); return b; }

    private void CityFilesUntouched(params Device[] devices)
    {
        foreach (var d in devices)
        {
            Assert.Equal(Encoding.UTF8.GetBytes(Mapa), File.ReadAllBytes(Path.Combine(d.Root, ".urbe", "mapa.json")));
            Assert.Equal(Encoding.UTF8.GetBytes(Mundo), File.ReadAllBytes(Path.Combine(d.Root, ".urbe", "mundo.json")));
        }
    }

    [Fact]
    public async Task EmptyFoldersAndAnAttachmentTravelThroughTheRealServer()
    {
        var (host, a, b) = await TwoAsync();
        Directory.CreateDirectory(a.P("Projetos/Vazia"));
        a.Library.AddFolder("Projetos/Vazia");
        var photo = Random(1_700_000, 1);   // more than two chunks of 512 KiB
        a.Write("Fotos/praia.png", photo);
        a.Sync(); b.Sync();
        Assert.True(b.HasDir("Projetos/Vazia"));
        Assert.Equal(photo, b.Bytes("Fotos/praia.png"));
        var sha = AttachmentManifest.Hash(photo);
        Assert.Equal(4, (await Records(host, AttachmentManifest.BlobType(sha))).Count);   // ceil(1_700_000 / 524_288)
        Assert.Equal(["Fotos/praia.png"], (await Records(host, AssetSyncEngine.AttachmentType)).Select(r => r.Key));
        Assert.Equal(["Fotos", "Projetos", "Projetos/Vazia"], (await Records(host, AssetSyncEngine.FolderType)).Select(r => r.Key).Order());

        // rename and delete go as a rekey and a tombstone
        File.Move(a.P("Fotos/praia.png"), a.P("Fotos/praia-2026.png"));
        a.Sync(); b.Sync();
        Assert.False(b.HasFile("Fotos/praia.png"));
        Assert.Equal(photo, b.Bytes("Fotos/praia-2026.png"));
        Assert.Equal(2, (await Records(host, AssetSyncEngine.AttachmentType)).Count);                  // the put and the rekey: no new content went up
        Assert.Equal(4, (await Records(host, AttachmentManifest.BlobType(sha))).Count);
        File.Delete(a.P("Fotos/praia-2026.png"));
        a.Sync(); b.Sync();
        Assert.False(b.HasFile("Fotos/praia-2026.png"));
        Assert.True((await Records(host, AssetSyncEngine.AttachmentType)).Last().Deleted);
        CityFilesUntouched(a, b);
    }

    [Fact]
    public async Task AnUploadCutInTheMiddleIsNeverReferenced_AndResumesAfterTheConnectionComesBack()
    {
        var (host, a, b) = await TwoAsync(maxBody: 8192);   // 6 KiB chunks
        var bytes = Random(40_000, 2);
        a.Write("grande.png", bytes);
        a.Host.Reconcile();
        a.Host.Assets!.Reconcile();
        a.Net.DropAfter = 3;
        var cut = a.Sync();
        Assert.True(cut.Push.Interrupted);
        Assert.Empty(await Records(host, AssetSyncEngine.AttachmentType));                   // nothing refers to the pieces
        Assert.NotEmpty(await Records(host, AttachmentManifest.BlobType(AttachmentManifest.Hash(bytes))));
        b.Sync();
        Assert.False(b.HasFile("grande.png"));                                               // and no stub or partial file on the other vault
        Assert.Empty(b.Files());
        a.Net.DropAfter = null;
        var posts = a.Net.Posts;
        a.Sync(); b.Sync();
        Assert.Equal(bytes, b.Bytes("grande.png"));
        Assert.True(a.Net.Posts - posts <= 8);                                                  // the rest of the pieces and the manifest, not everything again
        CityFilesUntouched(a, b);
    }

    [Fact]
    public async Task TheServersMaximumIsTheLimit_ExactlyAtItGoesUp_OneByteOverSaysSoClearly()
    {
        var (host, a, b) = await TwoAsync(maxBody: 4096);
        var limit = AttachmentManifest.MaxAttachmentBytes(4096);
        a.Write("no-limite.png", Random((int)limit, 3));
        a.Write("acima.png", Random((int)limit + 1, 4));
        a.Sync(); b.Sync();
        Assert.Equal(Random((int)limit, 3), b.Bytes("no-limite.png"));      // the real server took every chunk and the manifest at its own limit
        Assert.False(b.HasFile("acima.png"));
        var op = Assert.Single(a.Host.Assets!.Operations);
        Assert.Equal(AssetOpStatus.TooLarge, op.Status);
        Assert.Contains("acima.png", op.Outcome);
        Assert.Contains("no máximo", op.Outcome);
        Assert.Contains("175.105 bytes", op.Outcome);
        Assert.Contains("175.104 bytes", op.Outcome);
        Assert.True(a.HasFile("acima.png"));
        CityFilesUntouched(a, b);
    }

    [Fact]
    public async Task ARemoteDeleteOfAFolderThatStillHoldsAFileKeepsItAndSaysSo()
    {
        var (host, a, b) = await TwoAsync();
        Directory.CreateDirectory(a.P("Mista"));
        a.Library.AddFolder("Mista");
        a.Sync(); b.Sync();
        b.Write("Mista/foto.png", Random(2_000, 5));
        Directory.Delete(a.P("Mista"));
        a.Library.RemoveFolder("Mista");
        a.Sync(); b.Sync();
        Assert.True(b.HasDir("Mista"));
        Assert.Contains(b.Host.Assets!.Notices, n => n.Message.Contains("Mista") && n.Message.Contains("mantida"));
        b.Sync(); a.Sync();
        Assert.Equal(Random(2_000, 5), a.Bytes("Mista/foto.png"));
        CityFilesUntouched(a, b);
    }
}
