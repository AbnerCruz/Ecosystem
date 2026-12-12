using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Urbe.Core;

namespace Urbe.Core.Tests;

/// <summary>
/// NUM-R11: a vault written by the previous beta (1.8.4 / beta 70: .urbe/mapa.json, mundo.json, sidecars v1, identity,
/// assets, trash, history) opens with the current C# core and reopens IDENTICALLY. The vault is synthetic and generated
/// here (no personal data). The opening is the one of the app (MainView.OpeningIds + NoteLibrary.Open) and the save is
/// notas.json + VaultWriter.Plan applied to a real folder; mapa.json / mundo.json are asserted by hash, never rewritten.
/// Automated evidence only: nothing here is a device validation.
/// </summary>
public sealed class Beta70VaultCompatibilityTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "urbe-beta70-" + Guid.NewGuid().ToString("N"));

    public Beta70VaultCompatibilityTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private const string IdAlfa = "doc_00000001-0000-4000-8000-000000000000";
    private const string IdBeta = "doc_00000002-0000-4000-8000-000000000000";
    private const string IdGama = "doc_00000003-0000-4000-8000-000000000000";
    private const string IdTrash = "doc_00000009-0000-4000-8000-000000000000";

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0x0D, 0x49, 0x48, 0x44, 0x52, 0xFF, 0xFE, 0x00, 0x0A, 0x0D, 0x0A];
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.4\r\n%âã\r\n1 0 obj<<>>endobj\r\n").Concat(new byte[] { 0xE2, 0xE3, 0xCF, 0xD3, 0, 1 }).ToArray();
    private static readonly byte[] Latin1Note = Encoding.Latin1.GetBytes("# Antiga\r\nacentuação: ção\r\n");
    private static readonly byte[] BomNote = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("# Com BOM\r\nolá\r\n")).ToArray();

    private const string Mapa = """
    {
     "v": 4, "app": "Urbe", "version": "1.8.4-beta", "mundo": "placas-1", "salvo": "2026-10-01T10:00:00.000Z",
     "camera": {"x":120,"y":90,"z":1},
     "regioes": [
      {"caminho":"Pasta","nome":"Pasta","cor":"#4aa3ff","x":30,"y":30,"w":12,"h":10,"cells":null,"descricao":""},
      {"caminho":"Vazia","nome":"Vazia","cor":"#ffaa00","x":50,"y":30,"w":8,"h":8,"cells":null,"descricao":""}
     ],
     "notas": {
      "Alfa.md": {"id":"doc_00000001-0000-4000-8000-000000000000","x":32,"y":32,"sprite":"house1","tags":[],"anexos":[],"criado":"2026-09-01","modificado":"2026-09-02","aiLocal":null},
      "Beta.md": {"id":"doc_00000002-0000-4000-8000-000000000000","x":36,"y":33,"sprite":"house2","tags":["a"],"anexos":["Pasta/logo.png"],"criado":"2026-09-03","modificado":"2026-09-04","aiLocal":null},
      "Pasta/Gama.md": {"id":"doc_00000003-0000-4000-8000-000000000000","x":34,"y":36,"sprite":"house1","tags":[],"anexos":[],"criado":"2026-09-05","modificado":"2026-09-06","aiLocal":null}
     },
     "construcoes": [
      {"id":"ast_1","nome":"logo.png","caminho":"Pasta","parentNoteName":"Beta","parentId":"doc_00000002-0000-4000-8000-000000000000","x":40,"y":40,"files":[{"nome":"logo.png","tipo":"image","mime":"image/png","relPath":"Pasta/logo.png","folderPath":"Pasta","tamanho":22,"cacheId":"asset_1"}]}
     ]
    }
    """;

    private const string Mundo = "{\n \"v\": 1,\n \"semente\": 424242,\n \"placas\": [[0,1],[1,0]]\n}\n";

    private static readonly string Trash =
        """{"version":1,"items":[{"document":{"id":"doc_00000009-0000-4000-8000-000000000000","path":"Velha.md","title":"Velha","content":"# Velha\n","properties":{},"tags":[],"links":[],"created":"2026-08-01","modified":"2026-08-02","revision":1},"deletedAt":1790000000000,"originalPath":"Velha.md"}]}""";
    private static readonly string History =
        """{"version":1,"documents":{"doc_00000001-0000-4000-8000-000000000000":[{"timestamp":1790000000000,"path":"Alfa.md","content":"# Alfa antigo\n"}]}}""";
    private static readonly string Compositions =
        """{"version":1,"items":[{"id":"cmp_1","name":"Livro","type":"book","sources":["doc_00000001-0000-4000-8000-000000000000","doc_00000002-0000-4000-8000-000000000000"],"order":["doc_00000002-0000-4000-8000-000000000000","doc_00000001-0000-4000-8000-000000000000"],"created":"2026-09-01","modified":"2026-09-02"}]}""";
    private const string Tutorial = """{"versao":3,"em":"2026-09-01"}""";
    private const string Merged = """{"Cidade antiga":{"folder":"Cidades/Cidade antiga","importedAt":"2026-08-30"}}""";
    private const string Origem = """{"v":2,"notas":{}}""";

    private static string Identity(string notaAlfa) =>
        "{\"version\":1,\"docs\":{\"" + IdAlfa + "\":{\"path\":\"Alfa.md\",\"fingerprint\":\"" + VaultIdentity.Fingerprint(notaAlfa) + "\",\"seen\":\"2026-09-02\"}}}";

    private const string AlfaText = "# Alfa\nlink para [[Beta]]\n";

    public enum Notes { Absent, WrittenByCurrent, HandWritten }

    /// <summary>Builds the synthetic beta 70 vault in <see cref="_dir"/>.</summary>
    private void BuildBeta70()
    {
        W("Alfa.md", Encoding.UTF8.GetBytes(AlfaText));
        W("Beta.md", Encoding.UTF8.GetBytes("# Beta\r\ncrlf preservado\r\n![[logo.png]]\r\n"));
        W("Pasta/Gama.md", Encoding.UTF8.GetBytes("# Gama\nSem final de linha"));
        W("Antiga.md", Latin1Note);
        W("ComBom.md", BomNote);
        W("Sem registro no mapa.md", Encoding.UTF8.GetBytes("# Sem id\n"));
        W("Pasta/logo.png", Png);
        W("Anexos/manual.pdf", Pdf);
        W("Anexos/dados.bin", Enumerable.Range(0, 300).Select(i => (byte)(i * 7)).ToArray());
        Directory.CreateDirectory(Path.Combine(_dir, "Vazia"));
        W(".urbe/mapa.json", Encoding.UTF8.GetBytes(Mapa));
        W(".urbe/mundo.json", Encoding.UTF8.GetBytes(Mundo));
        W(".urbe/trash.json", Encoding.UTF8.GetBytes(Trash));
        W(".urbe/history.json", Encoding.UTF8.GetBytes(History));
        W(".urbe/compositions.json", Encoding.UTF8.GetBytes(Compositions));
        W(".urbe/tutorial.json", Encoding.UTF8.GetBytes(Tutorial));
        W(".urbe/merged-v1.json", Encoding.UTF8.GetBytes(Merged));
        W(".urbe/origens/Cidade antiga.json", Encoding.UTF8.GetBytes(Origem));
        W(".urbe/identity.json", Encoding.UTF8.GetBytes(Identity(AlfaText)));
    }

    private void W(string rel, byte[] bytes)
    {
        var full = Path.Combine(_dir, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, bytes);
    }

    private static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private Dictionary<string, string> HashAll() =>
        Directory.EnumerateFiles(_dir, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(_dir, f).Replace('\\', '/'), f => Hash(File.ReadAllBytes(f)), StringComparer.Ordinal);

    private List<string> DiskFolders() =>
        Directory.EnumerateDirectories(_dir, "*", SearchOption.AllDirectories)
            .Select(d => Path.GetRelativePath(_dir, d).Replace('\\', '/'))
            .Where(d => !d.Split('/').Any(s => s.StartsWith('.'))).Order(StringComparer.Ordinal).ToList();

    private sealed record Opened(VaultSnapshot Snapshot, NoteLibrary Library, IReadOnlyList<VaultFile> Files, string? Notice);

    /// <summary>The opening of the app: reader, ids (notas.json, else the 1.8.4 map, then identity.json), NoteLibrary with the folders on disk.</summary>
    private Opened Open()
    {
        var files = Directory.EnumerateFiles(_dir, "*", SearchOption.AllDirectories)
            .Select(f => new VaultFile(Path.GetRelativePath(_dir, f).Replace('\\', '/'), File.ReadAllBytes(f))).ToList();
        var snapshot = VaultReader.Read(files);
        string? Text(string p) => snapshot.Files.FirstOrDefault(f => string.Equals(f.Key, p, StringComparison.OrdinalIgnoreCase)).Value is { } f
            ? Encoding.UTF8.GetString(f.Bytes.Span).TrimStart('﻿') : null;
        var record = Text(NoteLibrary.Path);
        var notes = snapshot.Documents.Where(d => d.Text is not null).ToList();
        var known = NoteLibrary.Ids(notes.Select(n => n.Path), record, snapshot.MapJson);
        var items = notes.Select(n => new LegacyIdentity.Item(n.Path, n.Text!, known.GetValueOrDefault(n.Path))).ToList();
        var identityFile = snapshot.Files.FirstOrDefault(f => string.Equals(f.Key, VaultIdentity.Path, StringComparison.OrdinalIgnoreCase)).Value;
        var identity = identityFile is null ? null : VaultIdentity.Parse(identityFile.Bytes, out _);
        if (identity is not null && !snapshot.RecoveredFromJournal) LegacyIdentity.Reconcile(items, identity);
        var ids = new Dictionary<string, string>(StringComparer.Ordinal);
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var i in items) if (i.Id is { } id && used.Add(id)) ids[i.Path] = id;
        foreach (var d in snapshot.Documents)
            if (d.Text is not null && !ids.ContainsKey(d.Path)) ids[d.Path] = used.Add(d.Id) ? d.Id : DocumentModel.CreateDocumentId();
        var other = files.Select(f => f.Path).Where(p => !p.StartsWith(".urbe/", StringComparison.Ordinal) && !notes.Any(n => n.Path == p)).ToList();
        var library = NoteLibrary.Open(notes.Select(n => (n.Path, n.Text!, ids[n.Path])).ToList(), record, snapshot.MapJson, other, DiskFolders());
        return new Opened(snapshot, library, files, null);
    }

    /// <summary>What the app writes after an opening: notas.json (only when it changed) and the VaultWriter plan of the unchanged notes.</summary>
    private void Save(Opened o)
    {
        var json = o.Library.Serialize();
        var current = File.Exists(Path.Combine(_dir, ".urbe/notas.json")) ? File.ReadAllText(Path.Combine(_dir, ".urbe/notas.json")) : null;
        if (!string.Equals(current, json, StringComparison.Ordinal)) W(".urbe/notas.json", Encoding.UTF8.GetBytes(json));
        var files = Directory.EnumerateFiles(_dir, "*", SearchOption.AllDirectories)
            .Select(f => new VaultFile(Path.GetRelativePath(_dir, f).Replace('\\', '/'), File.ReadAllBytes(f))).ToList();
        var plan = VaultWriter.Plan(new VaultWriteRequest
        {
            Files = files,
            Documents = o.Library.Store.List().Select(d => new VaultWriteDocument(d.Id, d.Path, o.Snapshot.Documents.First(x => x.Path == d.Path).Text!)).ToList(),
            AppVersion = "1.0.0-beta.70",
            Now = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero)
        });
        Assert.True(plan.Writable);
        foreach (var op in plan.Operations)
        {
            var full = Path.Combine(_dir, op.Path);
            if (op.Kind == VaultOperationKind.Remove) File.Delete(full);
            else { Directory.CreateDirectory(Path.GetDirectoryName(full)!); File.WriteAllBytes(full, op.Bytes!.Value.ToArray()); }
        }
    }

    private static string Projection(Opened o) => string.Join("\n",
        o.Library.Store.List().OrderBy(d => d.Path, StringComparer.Ordinal).Select(d => $"{d.Path}|{d.Id}|{d.Created}|{d.Modified}|{Hash(Encoding.UTF8.GetBytes(d.Content))}")
            .Concat(o.Library.Folders.Select(f => "folder:" + f)));

    private void Prepare(Notes mode)
    {
        BuildBeta70();
        if (mode == Notes.WrittenByCurrent) Save(Open());
        if (mode == Notes.HandWritten)
            W(".urbe/notas.json", Encoding.UTF8.GetBytes(
                "{\"versao\":1,\"notas\":{\"Alfa.md\":{\"id\":\"" + IdAlfa + "\",\"criado\":\"2026-01-01\",\"modificado\":\"2026-01-02\"}},\"pastas\":[\"Pasta\",\"Vazia\"]}"));
    }

    [Theory]
    [InlineData(Notes.Absent)]
    [InlineData(Notes.WrittenByCurrent)]
    [InlineData(Notes.HandWritten)]
    public void OpensTheBeta70VaultAndReopensIdentically(Notes mode)
    {
        Prepare(mode);
        var mapaBefore = Hash(File.ReadAllBytes(Path.Combine(_dir, ".urbe/mapa.json")));
        var mundoBefore = Hash(File.ReadAllBytes(Path.Combine(_dir, ".urbe/mundo.json")));
        var before = HashAll();

        var first = Open();
        Assert.False(first.Snapshot.IsReadOnly);
        Assert.False(first.Snapshot.IsMapReadOnly);
        Assert.Equal("placas-1", first.Snapshot.Mundo);
        var paths = first.Library.Store.List().Select(d => d.Path).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(["Alfa.md", "Antiga.md", "Beta.md", "ComBom.md", "Pasta/Gama.md", "Sem registro no mapa.md"], paths);
        Assert.Equal(["Anexos", "Pasta", "Vazia"], first.Library.Folders.ToArray());

        // ids, dates: the registry (notas.json) is the authority when present, else the 1.8.4 map
        var alfa = first.Library.Store.Get("Alfa.md")!;
        Assert.Equal(IdAlfa, alfa.Id);
        if (mode == Notes.HandWritten)
        {
            Assert.Equal("2026-01-01", alfa.Created);
            Assert.Equal("2026-01-02", alfa.Modified);
        }
        else
        {
            Assert.Equal("2026-09-01", alfa.Created);
            Assert.Equal("2026-09-02", alfa.Modified);
            Assert.Equal(IdBeta, first.Library.Store.Get("Beta.md")!.Id);
            Assert.Equal(IdGama, first.Library.Store.Get("Pasta/Gama.md")!.Id);
            Assert.Equal("2026-09-03", first.Library.Store.Get("Beta.md")!.Created);
            Assert.Equal("2026-09-06", first.Library.Store.Get("Pasta/Gama.md")!.Modified);
        }
        // opening alone writes nothing
        Assert.Equal(before, HashAll());

        var projection1 = Projection(first);
        var ids1 = first.Library.Store.List().ToDictionary(d => d.Path, d => d.Id);
        Assert.Equal(ids1.Count, ids1.Values.Distinct().Count());

        // save (what the app does), then reopen, twice: identical every time
        Save(first);
        var second = Open();
        Assert.Equal(projection1, Projection(second));
        Save(second);
        var third = Open();
        Assert.Equal(projection1, Projection(third));

        // the city files are never rewritten, never removed
        Assert.Equal(mapaBefore, Hash(File.ReadAllBytes(Path.Combine(_dir, ".urbe/mapa.json"))));
        Assert.Equal(mundoBefore, Hash(File.ReadAllBytes(Path.Combine(_dir, ".urbe/mundo.json"))));

        // every note and attachment of the beta, byte for byte, plus every legacy sidecar the writer does not own
        var after = HashAll();
        foreach (var (path, hash) in before)
        {
            if (path == ".urbe/notas.json" || path == ".urbe/identity.json") continue;
            Assert.True(after.TryGetValue(path, out var now), "sumiu: " + path);
            Assert.True(hash == now, "mudou: " + path);
        }
        Assert.Equal(["Anexos", "Pasta", "Vazia"], DiskFolders().ToArray());
    }

    [Fact]
    public void NoDataIsLostInTheSidecarsOfTheBeta()
    {
        Prepare(Notes.Absent);
        Save(Open());
        var reopened = Open();
        Assert.Equal(1, reopened.Snapshot.TrashCount);
        Assert.Equal(1, reopened.Snapshot.HistoryCount);
        Assert.Equal(1, reopened.Snapshot.CompositionCount);
        var trash = LegacyTrash.Read(Text(".urbe/trash.v2.json"), Text(".urbe/trash.json"), out var readOnly);
        Assert.False(readOnly);
        Assert.Contains(IdTrash, JsonDocument.Parse(Text(".urbe/trash.v2.json")!).RootElement.GetProperty("items")[0].GetProperty("document").GetProperty("id").GetString());
        Assert.NotNull(trash);
        // the v1 files stay as the beta wrote them; the v2 ones carry the same data
        Assert.Equal(Trash, Text(".urbe/trash.json"));
        Assert.Equal(History, Text(".urbe/history.json"));
        Assert.Equal(Compositions, Text(".urbe/compositions.json"));
        Assert.Contains("Alfa antigo", Text(".urbe/history.v2.json"));
        Assert.Contains("cmp_1", Text(".urbe/compositions.v2.json"));
        Assert.Equal(Tutorial, Text(".urbe/tutorial.json"));
        Assert.Equal(Merged, Text(".urbe/merged-v1.json"));
        Assert.Equal(Origem, Text(".urbe/origens/Cidade antiga.json"));
        // identity of Alfa survives (path and fingerprint) and a note without a record got an id once
        using var identity = JsonDocument.Parse(Text(".urbe/identity.json")!);
        Assert.Equal("Alfa.md", identity.RootElement.GetProperty("docs").GetProperty(IdAlfa).GetProperty("path").GetString());
    }

    [Fact]
    public void ANoteWithoutRecordKeepsItsFirstIdAcrossReopenings()
    {
        Prepare(Notes.Absent);
        var first = Open();
        var id = first.Library.Store.Get("Sem registro no mapa.md")!.Id;
        Save(first);
        Assert.Equal(id, Open().Library.Store.Get("Sem registro no mapa.md")!.Id);
    }

    [Fact]
    public void ARenamedNoteOutsideTheAppKeepsItsBetaIdAndMapIsStillUntouched()
    {
        Prepare(Notes.Absent);
        var mapaBefore = File.ReadAllBytes(Path.Combine(_dir, ".urbe/mapa.json"));
        Save(Open());
        File.Move(Path.Combine(_dir, "Alfa.md"), Path.Combine(_dir, "Renomeada.md"));
        var reopened = Open();
        Assert.Equal(IdAlfa, reopened.Library.Store.Get("Renomeada.md")!.Id);
        Assert.Equal(mapaBefore, File.ReadAllBytes(Path.Combine(_dir, ".urbe/mapa.json")));
    }

    [Theory]
    [InlineData("utf8bom")]
    [InlineData("utf16le")]
    [InlineData("utf16be")]
    public void APlanOfUntouchedNotesKeepsBomAndUtf16Bytes(string kind)
    {
        byte[] bytes = kind switch
        {
            "utf8bom" => BomNote,
            "utf16le" => Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("# Olá\r\n")).ToArray(),
            _ => Encoding.BigEndianUnicode.GetPreamble().Concat(Encoding.BigEndianUnicode.GetBytes("# Olá\r\n")).ToArray()
        };
        var files = new[] { new VaultFile("Nota.md", bytes), new VaultFile("Outra.md", Encoding.UTF8.GetBytes("# o\n")) };
        var snapshot = VaultReader.Read(files);
        var plan = VaultWriter.Plan(new VaultWriteRequest
        {
            Files = files,
            Documents = snapshot.Documents.Select(d => new VaultWriteDocument(d.Id, d.Path, d.Text!)).ToList()
        });
        Assert.Equal(bytes, plan.Files["Nota.md"].Bytes.ToArray());
        Assert.DoesNotContain(plan.Operations, o => o.Path == "Nota.md");
    }

    private string? Text(string rel) => File.Exists(Path.Combine(_dir, rel)) ? File.ReadAllText(Path.Combine(_dir, rel)) : null;
}
