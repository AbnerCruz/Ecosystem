using System.Text;
using Urbe.Client;
using Urbe.Core;
using Urbe.Core.Sync;
using Urbe.Core.Tests.Sync;

namespace Urbe.Client.Tests;

/// <summary>
/// Folders (empty ones too) and attachments on REAL folder vaults: two temp folders, the same <see cref="InMemorySyncAuthority"/>, the
/// host's own <see cref="NoteSyncHost.Assets"/> engine over the verified folder storage. The 1.8.4 files (.urbe/mapa.json, .urbe/mundo.json)
/// are never touched.
/// </summary>
public sealed class FolderAssetSyncTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("urbe-assets-").FullName;
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private const string Mapa = "{\"v\":4,\"notas\":{\"Antiga.md\":{\"id\":\"doc_antiga\"}}}";
    private const string Mundo = "{\"mundo\":true}";

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private sealed class Device
    {
        public required string Root;
        public required FolderVaultStorage Storage;
        public required NoteLibrary Library;
        public NoteSyncHost Host = null!;
        public AssetSyncEngine Assets => Host.Assets!;

        public static async Task<Device> OpenAsync(string root, string selection, ISyncAuthority authority)
        {
            var storage = new FolderVaultStorage(_ => Task.FromResult<string?>(root), selection);
            var snapshot = await storage.PickAsync(Token) ?? throw new InvalidOperationException();
            string? Text(string path) => snapshot.Files.FirstOrDefault(f => string.Equals(f.Key, path, StringComparison.OrdinalIgnoreCase)).Value is { } f
                ? Encoding.UTF8.GetString(f.Bytes.Span).TrimStart('﻿') : null;
            var notes = snapshot.Documents.Where(d => d.Text is not null).ToList();
            var known = NoteLibrary.Ids(notes.Select(n => n.Path), Text(NoteLibrary.Path), snapshot.MapJson);
            var library = NoteLibrary.Open(notes.Select(n => (n.Path, n.Text!, known[n.Path] ?? DocumentModel.CreateDocumentId())).ToList(),
                Text(NoteLibrary.Path), snapshot.MapJson, null, await storage.ListFolderPathsAsync());
            var device = new Device { Root = root, Storage = storage, Library = library };
            NoteSyncSettings.Set(storage.OpenSyncStorage()!, true);
            var trash = LegacyTrash.Read(Text(LegacyTrash.Path), null, out _);
            device.Host = NoteSyncHost.TryOpen(storage, library, () => trash, authority)!;
            return device;
        }

        public (AssetPushSummary Push, AssetPullSummary? Pull) Sync()
        {
            Host.Reconcile();
            Host.Engine.Sync();
            var r = Host.Assets!.Sync();
            Host.Assets.Reconcile();
            return r;
        }

        public string Path_(string path) => Path.Combine(Root, path);
        public bool HasFile(string path) => File.Exists(Path_(path));
        public bool HasDir(string path) => Directory.Exists(Path_(path));
        public byte[] Bytes(string path) => File.ReadAllBytes(Path_(path));
        public void Write(string path, byte[] bytes) { Directory.CreateDirectory(Path.GetDirectoryName(Path_(path))!); File.WriteAllBytes(Path_(path), bytes); }
        public void MakeDir(string path) { Directory.CreateDirectory(Path_(path)); Library.AddFolder(path); }
        public IEnumerable<string> Files() => Directory.GetFiles(Root, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(Root, f).Replace('\\', '/')).Where(f => !f.StartsWith(".urbe/")).Order();
    }

    private async Task<(Device A, Device B, InMemorySyncAuthority Remote)> TwoAsync(long? maxBody = null)
    {
        var remote = new InMemorySyncAuthority();
        if (maxBody is { } m) remote.MaxBody = m;
        var a = Path.Combine(_dir, "A"); var b = Path.Combine(_dir, "B");
        foreach (var root in new[] { a, b })
        {
            Directory.CreateDirectory(Path.Combine(root, ".urbe"));
            File.WriteAllText(Path.Combine(root, ".urbe", "mapa.json"), Mapa);
            File.WriteAllText(Path.Combine(root, ".urbe", "mundo.json"), Mundo);
        }
        return (await Device.OpenAsync(a, Path.Combine(_dir, "selA.json"), remote), await Device.OpenAsync(b, Path.Combine(_dir, "selB.json"), remote), remote);
    }

    private void CityFilesUntouched(params Device[] devices)
    {
        foreach (var d in devices)
        {
            Assert.Equal(Mapa, File.ReadAllText(Path.Combine(d.Root, ".urbe", "mapa.json")));
            Assert.Equal(Mundo, File.ReadAllText(Path.Combine(d.Root, ".urbe", "mundo.json")));
            Assert.Equal(Encoding.UTF8.GetBytes(Mapa), File.ReadAllBytes(Path.Combine(d.Root, ".urbe", "mapa.json")));
            Assert.Equal(Encoding.UTF8.GetBytes(Mundo), File.ReadAllBytes(Path.Combine(d.Root, ".urbe", "mundo.json")));
        }
    }

    private static byte[] Random(int length, int seed)
    {
        var b = new byte[length];
        new Random(seed).NextBytes(b);
        return b;
    }

    [Fact]
    public async Task EmptyFolders_CreateRenameDelete_TravelBetweenTwoRealVaults()
    {
        var (a, b, remote) = await TwoAsync();
        a.MakeDir("Projetos/Vazia");
        a.Sync(); b.Sync();
        Assert.True(b.HasDir("Projetos/Vazia"));
        Assert.Contains("Projetos/Vazia", b.Library.Folders);
        Assert.Equal(2, remote.RecordsOf(AssetSyncEngine.FolderType));

        // rename on A (the real storage rename), seen as one rekey
        await a.Storage.RenameFolderAsync("Projetos/Vazia", "Projetos/Ocupada", Token);
        a.Library.MoveFolder("Projetos/Vazia", "Projetos/Ocupada");
        a.Sync(); b.Sync();
        Assert.True(b.HasDir("Projetos/Ocupada"));
        Assert.False(b.HasDir("Projetos/Vazia"));
        Assert.Equal(2, remote.RecordsOf(AssetSyncEngine.FolderType));

        // delete the empty folder: a tombstone, and it disappears on the other vault
        Assert.True(await a.Storage.RemoveEmptyDirectoryAsync("Projetos/Ocupada", Token));
        a.Library.RemoveFolder("Projetos/Ocupada");
        a.Sync(); b.Sync();
        Assert.False(b.HasDir("Projetos/Ocupada"));
        Assert.True(b.HasDir("Projetos"));
        Assert.Equal(1, remote.RecordsOf(AssetSyncEngine.FolderType));
        CityFilesUntouched(a, b);
    }

    [Fact]
    public async Task ARemoteDeleteOfAFolderThatIsNotEmptyHereKeepsItAndSaysSo()
    {
        var (a, b, remote) = await TwoAsync();
        a.MakeDir("Mista");
        a.Sync(); b.Sync();
        b.Write("Mista/foto.png", Random(3000, 1));       // here it holds something the other device never saw
        Assert.True(await a.Storage.RemoveEmptyDirectoryAsync("Mista", Token));
        a.Library.RemoveFolder("Mista");
        a.Sync();
        b.Host.Reconcile();
        b.Sync();
        Assert.True(b.HasDir("Mista"));
        Assert.True(b.HasFile("Mista/foto.png"));
        Assert.Contains(b.Assets.Notices, n => n.Message.Contains("Mista") && n.Message.Contains("mantida"));
        b.Sync(); a.Sync();
        Assert.True(a.HasDir("Mista"));
        Assert.Equal(Random(3000, 1), a.Bytes("Mista/foto.png"));   // the file, and so the folder, came back to the other vault
        CityFilesUntouched(a, b);
    }

    [Fact]
    public async Task AnAttachmentTravelsByHashVerifiedChunks_AndHandlesRenameChangeAndDelete()
    {
        var (a, b, remote) = await TwoAsync(maxBody: 8192);
        var bytes = Random(40_000, 3);
        a.Write("Fotos/2026/praia.png", bytes);
        a.Sync(); b.Sync();
        Assert.Equal(bytes, b.Bytes("Fotos/2026/praia.png"));
        Assert.Contains("Fotos/2026", b.Library.Folders);
        var sha = AttachmentManifest.Hash(bytes);
        Assert.Equal((int)Math.Ceiling(40_000 / (double)AttachmentManifest.ChunkBytes(8192)), remote.RecordsOf(AttachmentManifest.BlobType(sha)));
        Assert.Equal(["Fotos/2026/praia.png"], remote.LiveKeys(AssetSyncEngine.AttachmentType));

        File.Move(a.Path_("Fotos/2026/praia.png"), a.Path_("Fotos/praia-renomeada.png"));
        a.Sync(); b.Sync();
        Assert.False(b.HasFile("Fotos/2026/praia.png"));
        Assert.Equal(bytes, b.Bytes("Fotos/praia-renomeada.png"));

        var changed = Random(12_345, 4);
        File.WriteAllBytes(a.Path_("Fotos/praia-renomeada.png"), changed);
        a.Sync(); b.Sync();
        Assert.Equal(changed, b.Bytes("Fotos/praia-renomeada.png"));

        File.Delete(a.Path_("Fotos/praia-renomeada.png"));
        a.Sync(); b.Sync();
        Assert.False(b.HasFile("Fotos/praia-renomeada.png"));
        Assert.Empty(remote.LiveKeys(AssetSyncEngine.AttachmentType));
        CityFilesUntouched(a, b);
    }

    [Fact]
    public async Task AnUploadThatStopsHalfWayIsNeverReferencedAndNothingPartialAppearsInTheOtherVault()
    {
        var (a, b, remote) = await TwoAsync(maxBody: 8192);
        var bytes = Random(30_000, 5);
        a.Write("grande.png", bytes);
        remote.DropRecordPushAfter = 2;
        Assert.True(a.Sync().Push.Interrupted);
        Assert.Equal(0, remote.RecordsOf(AssetSyncEngine.AttachmentType));
        b.Sync();
        Assert.False(b.HasFile("grande.png"));
        remote.DropRecordPushAfter = null;
        a.Sync(); b.Sync();
        Assert.Equal(bytes, b.Bytes("grande.png"));
        // no temporary file is left in either vault
        Assert.Equal(["grande.png"], a.Files());
        Assert.Equal(["grande.png"], b.Files());
        CityFilesUntouched(a, b);
    }

    [Fact]
    public async Task AnAttachmentOverTheServersMaximumSaysSoWithTheLimit_AndStaysOnlyHere()
    {
        var (a, b, remote) = await TwoAsync(maxBody: 4096);
        var limit = AttachmentManifest.MaxAttachmentBytes(4096);
        a.Write("video.png", Random((int)limit + 10, 6));
        a.Sync(); b.Sync();
        Assert.False(b.HasFile("video.png"));
        var op = Assert.Single(a.Assets.Operations);
        Assert.Equal(AssetOpStatus.TooLarge, op.Status);
        Assert.Contains("video.png", op.Outcome);
        Assert.Contains("no máximo", op.Outcome);
        Assert.Contains("175.104 bytes", op.Outcome);
        Assert.Equal(0, remote.RecordsOf(AssetSyncEngine.AttachmentType));
        Assert.True(a.HasFile("video.png"));
        CityFilesUntouched(a, b);
    }

    [Fact]
    public async Task TheSameAttachmentChangedOnBothSides_KeepsEveryVersionAsAVisibleFile()
    {
        var (a, b, remote) = await TwoAsync(maxBody: 8192);
        a.Write("doc.png", Random(5000, 1));
        a.Sync(); b.Sync();
        var fromA = Random(6000, 2);
        var fromB = Random(7000, 3);
        File.WriteAllBytes(a.Path_("doc.png"), fromA);
        File.WriteAllBytes(b.Path_("doc.png"), fromB);
        a.Sync(); b.Sync(); b.Sync(); a.Sync();
        Assert.Equal(fromA, a.Bytes("doc.png"));
        Assert.Equal(fromA, b.Bytes("doc.png"));
        var copy = b.Files().Single(f => f.Contains("(conflito "));
        Assert.Equal(fromB, b.Bytes(copy));
        Assert.Equal(fromB, a.Bytes(copy));
        CityFilesUntouched(a, b);
    }

    [Fact]
    public async Task TheCityFilesAreByteIdenticalAfterEveryKindOfAssetChange()
    {
        var (a, b, remote) = await TwoAsync(maxBody: 8192);
        a.MakeDir("Vazia");
        a.Write("Anexos/a.png", Random(9000, 1));
        a.Write("Anexos/b.pdf", Random(100, 2));
        a.Sync(); b.Sync();
        File.Delete(a.Path_("Anexos/b.pdf"));
        Directory.Delete(a.Path_("Vazia"));
        a.Library.RemoveFolder("Vazia");
        a.Sync(); b.Sync(); b.Sync(); a.Sync();
        Assert.False(b.HasDir("Vazia"));
        Assert.False(b.HasFile("Anexos/b.pdf"));
        CityFilesUntouched(a, b);
    }
}
