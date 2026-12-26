using System.Net;
using System.Reflection;
using System.Text.Json.Nodes;
using SkiaSharp;
using Urbe.Core;
using Urbe.Core.Sync;

namespace Urbe.Client.Tests;

public sealed partial class HeadlessUiTests
{
    // Replace the HTTP transport only. Keep both native vaults, the account lease, codec and dispatcher.
    private sealed class AttachmentWire : HttpMessageHandler
    {
        public bool LoseReceipt, CorruptPart, WrongAuthor;
        public int Requests;
        public readonly List<JsonObject> Log = [];
        public readonly List<string> Attempts = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Requests);
            Assert.Equal("synthetic", request.Headers.Authorization?.Parameter);
            Assert.Equal("vault1", Assert.Single(request.Headers.GetValues("X-Numa-Vault")));
            Assert.Equal("generation1", Assert.Single(request.Headers.GetValues("X-Numa-History")));
            var uri = request.RequestUri!;
            object answer;
            if (uri.AbsolutePath.EndsWith("/info", StringComparison.Ordinal)) answer = new { maxBodyBytes = 1048576 };
            else if (request.Method == HttpMethod.Post)
            {
                Assert.EndsWith("/spaces/work/push", uri.AbsolutePath);
                var push = JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!.AsObject();
                Assert.Equal(SyncRevision.HashContent((string)push["body"]!), (string?)push["bodyHash"]);
                Assert.True(((string)push["body"]!).Length <= 1048576);
                Assert.InRange(((string)push["recordType"]!).Length, 1, 64);
                Assert.False(push.ContainsKey("author"));
                string id = (string)push["opId"]!;
                Attempts.Add(id);
                var previous = Log.Find(item => (string?)item["opId"] == id);
                if (previous == null)
                {
                    push["seq"] = Log.Count + 1;
                    push["deleted"] = false;
                    push["author"] = "alice";
                    Log.Add(push);
                }
                else Assert.Equal((string?)previous["bodyHash"], (string?)push["bodyHash"]);
                if (LoseReceipt && (string?)push["recordType"] == "numa.attachment")
                {
                    LoseReceipt = false;
                    throw new HttpRequestException("Resposta interrompida.");
                }
                answer = new { outcome = previous == null ? "accepted" : "duplicate", receipt = previous ?? push };
            }
            else
            {
                Assert.EndsWith("/spaces/work/pull", uri.AbsolutePath);
                var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
                var type = query["type"]!;
                var limit = int.Parse(query["limit"]!);
                var records = Log.Skip(int.Parse(query["cursor"] ?? "0")).Where(d => (string?)d["recordType"] == type).ToArray();
                var page = records.Take(limit).Select(d => d.DeepClone()).ToArray();
                var more = records.Length > limit;
                if (!more && page.Length != 0 && type.StartsWith("numa.blob:", StringComparison.Ordinal))
                {
                    if (CorruptPart) page[^1]["body"] = "AAAA";
                    if (WrongAuthor) page[^1]["author"] = "other";
                }
                answer = new { deltas = page, nextCursor = (more ? (int)page[^1]["seq"]! : Log.Count).ToString(), hasMore = more };
            }
            return new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StringContent(System.Text.Json.JsonSerializer.Serialize(answer)) };
        }
    }

    [Fact]
    public async Task AccountAttachment_OfflineReopenRetryAndVerifiedBytesReachTheOtherVault() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var dir = Directory.CreateTempSubdirectory("numa-attachments-");
            var scope = new TypedSyncAccountScope("https://issuer.invalid", "alice", "instance", "work");
            var wire = new AttachmentWire();
            using var http = new HttpClient(wire) { BaseAddress = new Uri("https://sync.invalid") };
            using var lease = new CancellationTokenSource();
            bool authorized = false;
            var opened = new List<(MainView View, Avalonia.Controls.Window Window)>();
            var previous = UrbeApp.LocalStatePath;
            var previousRoot = MainView.TypedDataFolder;
            MainView.TypedDataFolder = Path.Combine(dir.FullName, "tables");
            UrbeApp.LocalStatePath = Path.Combine(dir.FullName, "state.json");
            string Vault(string name) => Path.Combine(dir.FullName, name, "vault");
            const string path = "Anexos/Imagem.png";
            async Task<MainView> Open(string name)
            {
                var root = Path.Combine(dir.FullName, name);
                var vault = Vault(name);
                Directory.CreateDirectory(vault);
                var note = Path.Combine(vault, "Nota.md");
                if (!File.Exists(note)) File.WriteAllText(note, "![[Anexos/Imagem.png]]");
                var pair = await OpenTypedDataVaultAsync(root, vault, 412, 860);
                opened.Add(pair);
                var view = pair.View;
                var grant = new ProvisionedTypedSyncSession(scope, http.BaseAddress, _ => authorized ? "synthetic" : null,
                    new BoundDocuments(Path.Combine(root, "queue"), "owner", "vault1", "generation1", (_, _, _, _) => false));
                Assert.True(await view.BindAccountTablesAsync(vault, grant, lease.Token));
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                var session = typeof(MainView).GetField("_accountTables", flags)!.GetValue(view);
                var authority = typeof(TypedSyncAccountSession).GetField("_authority", flags)!.GetValue(session);
                var field = typeof(HttpSyncAuthority).GetField("_http", flags)!;
                var original = (HttpClient)field.GetValue(authority)!;
                if (!http.DefaultRequestHeaders.Any())
                    foreach (var header in original.DefaultRequestHeaders) http.DefaultRequestHeaders.Add(header.Key, header.Value);
                field.SetValue(authority, http);
                return view;
            }
            async Task Close()
            {
                foreach (var (view, window) in opened)
                {
                    await UntilNotesSaved(view);
                    await view.CloseAccountTablesAsync();
                    window.Close();
                }
                opened.Clear();
            }
            try
            {
                using var bitmap = new SKBitmap(640, 640, SKColorType.Rgba8888, SKAlphaType.Opaque);
                new Random(42).NextBytes(bitmap.GetPixelSpan());
                using var image = SKImage.FromBitmap(bitmap);
                using var encoded = image.Encode(SKEncodedImageFormat.Png, 90);
                var provenance = new ImageProvenance("synthetic", "local", "Teste offline", DateTimeOffset.UnixEpoch);
                var bytes = provenance.Embed(encoded.ToArray());
                Assert.True(bytes.Length > 1024 * 1024);
                Directory.CreateDirectory(Vault("a"));
                File.WriteAllBytes(Path.Combine(Vault("a"), "Anterior.pdf"), [5, 4, 3]);
                var a = await Open("a");
                await a.SaveChatAttachmentAsync(path, null, bytes);
                Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(Vault("a"), path)));
                Assert.NotNull(a.CaptureAccountTableResume());
                await a.CaptureAccountTableResume()!();
                Assert.Empty(wire.Log);
                await Close();
                a = await Open("a");
                Assert.NotNull(a.CaptureAccountTableResume());
                Assert.Throws<IOException>(() => new AccountAttachmentJournal(
                    Path.Combine(dir.FullName, "a", "queue", "attachments"), "another/generation1"));
                authorized = true;
                wire.LoseReceipt = true;
                await a.CaptureAccountTableResume()!();
                Assert.NotNull(a.CaptureAccountTableResume());
                string originalId = wire.Attempts.Last();
                await a.CaptureAccountTableResume()!();
                Assert.Null(a.CaptureAccountTableResume());
                Assert.Equal(2, wire.Attempts.Count(id => id == originalId));
                Assert.Single(wire.Log, item => (string?)item["recordType"] == "numa.attachment");
                Assert.True(wire.Log.Count(item => ((string)item["recordType"]!).StartsWith("numa.blob:", StringComparison.Ordinal)) > 4);
                Assert.Equal(wire.Log.Count + 1, wire.Attempts.Count);
                Assert.DoesNotContain(wire.Log, item => (string?)item["key"] == "Anterior.pdf");
                var b = await Open("b");
                wire.CorruptPart = true;
                await b.CaptureAccountTableResume(foreground: true)!();
                Assert.False(File.Exists(Path.Combine(Vault("b"), path)));
                wire.CorruptPart = false;
                wire.WrongAuthor = true;
                await b.CaptureAccountTableResume(foreground: true)!();
                Assert.False(File.Exists(Path.Combine(Vault("b"), path)));
                wire.WrongAuthor = false;
                await b.CaptureAccountTableResume(foreground: true)!();
                Assert.True(((IAssistantApp)b).FileExists(path));
                Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(Vault("b"), path)));
                Assert.False(File.Exists(Path.Combine(Vault("b"), "Anterior.pdf")));
                Assert.Null(b.CaptureAccountTableResume());
                Directory.CreateDirectory(Path.Combine(Vault("c"), "Anexos"));
                File.WriteAllBytes(Path.Combine(Vault("c"), path), [11, 22]);
                var c = await Open("c");
                await c.CaptureAccountTableResume(foreground: true)!();
                await c.CaptureAccountTableResume(foreground: true)!();
                Assert.Equal(new byte[] { 11, 22 }, File.ReadAllBytes(Path.Combine(Vault("c"), path)));
                var copy = Assert.Single(Directory.GetFiles(Path.Combine(Vault("c"), "Conflitos")));
                Assert.Equal(bytes, File.ReadAllBytes(copy));
                await Close();
                authorized = false;
                b = await Open("b");
                byte[]? read = null;
                b.SaveFileCopy = (_, content) => { read = content; return Task.FromResult<bool?>(true); };
                await b.DownloadFileAsync(path);
                Assert.Equal(bytes, read);
                Assert.Equal(provenance, ImageProvenance.Read(read!));
                using var decoded = SKBitmap.Decode(read);
                Assert.Equal((640, 640), (decoded.Width, decoded.Height));
                return true;
            }
            finally
            {
                await Close();
                MainView.TypedDataFolder = previousRoot;
                UrbeApp.LocalStatePath = previous;
                Directory.Delete(dir.FullName, true);
            }
        }, CancellationToken.None));
}
