#:project ../apps/urbe/csharp/src/Urbe.Core/Urbe.Core.csproj
#:property PublishAot=false
#:property SelfContained=false
using System.Net.Http.Headers;
using System.Text.Json;
using Urbe.Core;
using Urbe.Core.Sync;
using Urbe.Core.Assistant;
using Urbe.Core.Data.Typed;

// Only a synthetic subject in the disposable CLI test. No access token in arguments, files or output.
if (args is not (["write" or "read", _] or ["offline" or "other" or "review", _, _])
    || !int.TryParse(args[1], out var port) || port is < 1024 or > 65535)
    return 64;

var mode = args[0];
var ticket = Console.ReadLine() ?? throw new InvalidDataException();
using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false, UseCookies = false })
{
    BaseAddress = new Uri($"http://127.0.0.1:{port}/"),
    Timeout = TimeSpan.FromSeconds(10)
};
using var request = new HttpRequestMessage(HttpMethod.Get, "eco-sync/v1/me/vault");
request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ticket);
using var response = client.Send(request);
response.EnsureSuccessStatusCode();
using var json = JsonDocument.Parse(response.Content.ReadAsStream());
var binding = json.RootElement;
string Field(string field) => binding.GetProperty(field).GetString() ?? throw new InvalidDataException(field);
if (Field("issuer") != "https://identity.example.invalid/realms/test" || Field("audience") != "test-sync"
    || Field("client") != "test-numa" || Field("serviceOrigin") != "https://sync.example.invalid/"
    || Field("serviceInstance") != "test-instance" || Field("subject") != "test-subject"
    || Field("space") != "test-space" || !binding.GetProperty("allowLocalEdits").GetBoolean()
    || response.Headers.CacheControl?.NoStore is not true)
    throw new InvalidDataException("Missing fixture authority.");
client.DefaultRequestHeaders.Add("X-Numa-Vault", Field("vaultId"));
client.DefaultRequestHeaders.Add("X-Numa-History", Field("historyGeneration"));
var remote = new HttpSyncAuthority(client, Field("space"), () => ticket);
if (args.Length == 3)
{
    var dir = args[2];
    var generation = Field("historyGeneration");
    if (Field("vaultId") != "anonymous-test-id" || generation != (mode == "review"
        ? "generation-after-loss" : "generation-before-loss")) throw new InvalidDataException();
    string Owner(string g) => string.Join("/", Field("issuer"), Field("subject"), Field("serviceInstance"),
        Field("vaultId"), Field("space"), g);
    var original = Path.Combine(dir, "original");
    const string edit = "editar.md", remove = "remover.md", local = "edição offline", initial = "texto inicial";
    const string other = "edição remota ainda não vista";
    var location = mode == "offline" ? original : Path.Combine(dir, mode);
    var replica = new AccountNoteJournal(location, Owner(generation));
    bool Transfer() => replica.Sync(remote, (d, _, conflict) =>
        !conflict && !d.Deleted && d.Author == Field("subject"), default);
    if (mode == "offline")
    {
        replica.Save(edit, initial, created: true);
        replica.Save(remove, initial, created: true);
        if (!Transfer() || replica.HasPending) throw new InvalidDataException();
        replica.Save(edit, local, created: false);
        var move = replica.PrepareMove(remove, null, initial, "document", 1234) ?? throw new InvalidDataException();
        File.WriteAllText(Path.Combine(dir, "trash.txt"), initial);
        replica.CompleteMove(move, initial);
        if (!replica.HasPending) throw new InvalidDataException();
        return 0;
    }
    var conflictDir = Path.Combine(dir, "concurrent");
    const string divergent = "minha alteração concorrente";
    if (mode == "other")
    {
        var concurrent = new AccountNoteJournal(conflictDir, Owner(generation));
        if (!Transfer() || !concurrent.Sync(remote, (_, _, conflict) => !conflict, default))
            throw new InvalidDataException();
        concurrent.Save(edit, divergent, created: false);
        replica.Save(edit, other, created: false);
        replica.Save(remove, other, created: false);
        if (!Transfer() || replica.HasPending) throw new InvalidDataException();
        if (!concurrent.Sync(remote, (d, _, conflict) =>
                d.Content == other && conflict == (d.Path == edit), default)
            || concurrent.Inspect(edit, divergent) != AccountNoteJournalStatus.Conflict)
            throw new InvalidDataException();
        return 0;
    }
    // A previously recorded conflict must survive separately from the offline queue.
    var reopened = new AccountNoteJournal(conflictDir, Owner("generation-before-loss"));
    var conflictLog = SyncJournal.Open(new FolderAssistantStorage(conflictDir));
    if (!reopened.TryGetConflict(AccountNoteJournal.ConflictPath(SyncRevision.Of(edit, other)), out var incoming)
        || incoming.Author != Field("subject") || conflictLog.ReadPayload(incoming.ContentHash!) != other
        || conflictLog.ReadPayload(conflictLog.State.Ops.Single(o =>
            o.Status == SyncOperationStatus.Conflict && o.Path == edit).ContentHash!) != divergent)
        throw new InvalidDataException();
    // Never feed a pre-restore queue to the new generation. Inspect both independent copies.
    try { _ = new AccountNoteJournal(original, Owner(generation)); return 3; }
    catch (InvalidDataException) { }
    var prior = SyncJournal.Open(new FolderAssistantStorage(original));
    var pending = prior.State.Ops.Single(o => o.Kind == SyncOperationKind.Edit);
    var deletion = prior.State.Ops.Single(o => o.Kind == SyncOperationKind.Delete);
    if (prior.State.Ops.Count != 2 || prior.State.Ops.Any(o => o.Status != SyncOperationStatus.Pending)
        || prior.ReadPayload(pending.ContentHash!) != local || File.ReadAllText(Path.Combine(dir, "trash.txt")) != initial
        || deletion.BaseRevision != SyncRevision.Of(remove, initial)) throw new InvalidDataException();
    // The inspected replica starts empty. No attempt to apply a tombstone to the unseen revision.
    if (!Transfer() || replica.Inspect(edit, other) != AccountNoteJournalStatus.Confirmed ||
        replica.Inspect(remove, other) != AccountNoteJournalStatus.Confirmed) throw new InvalidDataException();
    var latest = SyncJournal.Open(new FolderAssistantStorage(location)).State;
    if (latest.Notes[deletion.NoteId].Revision != SyncRevision.Of(remove, other)
        || latest.Notes[pending.NoteId].Revision != SyncRevision.Of(edit, other)) throw new InvalidDataException();
    Console.WriteLine("Numa Core: old queue refused, both conflict payloads, pending edit, trash, deletion basis and unseen remote revisions preserved");
    return 0;
}
const string path = "nota.md", text = "Uma nota descartável com autoria preservada.";
var root = Directory.CreateTempSubdirectory("numa-packaged-");
try
{
    var owner = string.Join("/", Field("issuer"), Field("subject"), Field("serviceInstance"),
        Field("vaultId"), Field("space"), Field("historyGeneration"));
    var journal = new AccountNoteJournal(Path.Combine(root.FullName, "journal"), owner);
    if (mode == "write")
        journal.Save(path, text, created: true);
    var applied = 0;
    if (!journal.Sync(remote, (delta, _, conflict) =>
        {
            if (conflict || delta.Deleted || delta.Path != path || delta.Content != text ||
                delta.Revision != SyncRevision.Of(path, text)) return false;
            var document = new VaultWriteDocument(delta.NoteId, delta.Path, delta.Content);
            var plan = VaultWriter.Plan(new VaultWriteRequest { Files = [], Documents = [document] });
            if (!plan.Writable) return false;
            var vault = Path.Combine(root.FullName, "files");
            foreach (var op in plan.Operations)
            {
                if (op.Kind == VaultOperationKind.Remove) throw new InvalidDataException();
                var target = Path.Combine(vault, op.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllBytes(target, op.Bytes!.Value.ToArray());
            }
            var opened = VaultReader.Read(Directory.EnumerateFiles(vault, "*", SearchOption.AllDirectories)
                .Select(file => new VaultFile(Path.GetRelativePath(vault, file), File.ReadAllBytes(file))).ToArray());
            var saved = opened.Documents.Single();
            applied++;
            return saved.Text == text && saved.Path == path;
        }, CancellationToken.None) || journal.HasPending ||
        journal.Inspect(path, text) != AccountNoteJournalStatus.Confirmed || (mode == "read" && applied != 1))
        throw new InvalidDataException("Numa did not confirm the restored note.");
    var scope = new TypedSyncAccountScope(Field("issuer"), Field("subject"), Field("serviceInstance"), Field("space"));
    var directory = Path.Combine(root.FullName, "tables");
    using (var data = SyncedTypedDataStore.OpenForAccount(directory, scope))
    {
        if (mode == "write")
        {
            data.Commit([DataOp.CreateType(new TypeDef("Item", 1, [new FieldDef("amount", FieldKind.Number)]))]);
            data.Commit([DataOp.Insert("Item", new Dictionary<string, object?> { ["amount"] = 42 }, "row")]);
        }
        var result = data.SyncForAccount(remote, scope);
        if (result.Interrupted || result.OtherSpace || result.Rejected != 0 || result.Error != null ||
            result.Pending != 0 || (mode == "write" ? result.Pushed != 2 : result.Pushed != 0))
            throw new InvalidDataException("Table not confirmed by the packaged authority.");
    }
    using var reopened = SyncedTypedDataStore.OpenForAccount(directory, scope);
    if (reopened.List("Item").Count != 1 || reopened.Get("Item", "row") is null || reopened.PendingCount != 0)
        throw new InvalidDataException("One reopened row required.");
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        note = SyncRevision.Of(path, text), table = SyncRevision.HashContent(reopened.ExportCanonical())
    }));
    return 0;
}
finally { root.Delete(recursive: true); }
