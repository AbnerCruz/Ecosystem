using System.Text;
using Urbe.Core;

namespace Urbe.Core.Tests.Compat;

/// <summary>
/// NUM-R11: a fixture sintética em tests/fixtures/numa-beta70 abre no código atual.
/// A forma do registro é a da tag urbe-csharp-v2.0.0-beta.70 (NoteLibrary versao 1).
/// </summary>
public sealed class Beta70CompatTests
{
    private const string RecoveryId = "0123456789abcdef0123456789abcdef";

    [Fact]
    public void Beta70FixtureOpensWithoutLosingTheNoteTheRecordOrTheCityFiles()
    {
        var files = Load();
        var snapshot = VaultReader.Read(files);
        var note = Assert.Single(snapshot.Documents);
        Assert.Equal("Casa.md", note.Path);
        Assert.Equal("doc_casa", note.Id);
        Assert.False(note.IdGenerated);
        Assert.Equal("# Casa\n\nTexto da beta.\n", note.Text);
        Assert.Equal(Bytes(files, "Casa.md"), note.Bytes.ToArray());

        var notas = Text(files, ".urbe/notas.json");
        var mapa = Text(files, ".urbe/mapa.json");
        var library = NoteLibrary.Open([("Casa.md", note.Text!, "doc_casa")], notas, mapa);
        var record = library.Store.Get("Casa.md");
        Assert.NotNull(record);
        Assert.Equal(("doc_casa", "2026-11-02", "2026-11-03"), (record.Id, record.Created, record.Modified));
        Assert.Contains("Projetos", library.Folders);

        Assert.Equal(Bytes(files, ".urbe/mapa.json"), snapshot.Files[".urbe/mapa.json"].Bytes.ToArray());
        Assert.Equal(Bytes(files, ".urbe/mundo.json"), snapshot.Files[".urbe/mundo.json"].Bytes.ToArray());
        Assert.Equal(Bytes(files, ".urbe/notas.json"), snapshot.Files[".urbe/notas.json"].Bytes.ToArray());
    }

    [Fact]
    public void TheFirstSaveBacksUpBeforeMigratingAndDoesNotRewriteCityFiles()
    {
        var files = Load();
        var mapa = Bytes(files, ".urbe/mapa.json");
        var mundo = Bytes(files, ".urbe/mundo.json");
        var notas = Bytes(files, ".urbe/notas.json");
        var snapshot = VaultReader.Read(files);
        var note = Assert.Single(snapshot.Documents);
        var result = VaultWriter.Plan(new VaultWriteRequest
        {
            Files = files,
            Documents = [new VaultWriteDocument(note.Id, note.Path, note.Text + "linha nova\n")],
            AppVersion = "2.0.0-beta.73",
            Now = new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero)
        });

        Assert.True(result.Writable);
        Assert.True(result.Migrated);
        Assert.NotNull(result.BackupDirectory);
        var backupAt = IndexOf(result, VaultOperationKind.Write, result.BackupDirectory + "/manifest.json");
        var noteAt = IndexOf(result, VaultOperationKind.Write, "Casa.md");
        Assert.True(backupAt >= 0 && noteAt > backupAt);

        Assert.Equal(mapa, result.Files[".urbe/mapa.json"].Bytes.ToArray());
        Assert.Equal(mundo, result.Files[".urbe/mundo.json"].Bytes.ToArray());
        Assert.Equal(notas, result.Files[".urbe/notas.json"].Bytes.ToArray());
        Assert.DoesNotContain(result.Operations, op => op.Path is ".urbe/mapa.json" or ".urbe/mundo.json" or ".urbe/notas.json");
        Assert.Contains(result.Files.Keys, path => path.StartsWith(result.BackupDirectory + "/files/", StringComparison.Ordinal) && path.EndsWith("mapa.json", StringComparison.Ordinal));

        var again = VaultReader.Read(result.Files.Values);
        var saved = Assert.Single(again.Documents);
        Assert.Equal("doc_casa", saved.Id);
        Assert.Equal("# Casa\n\nTexto da beta.\nlinha nova\n", saved.Text);
        var reopened = NoteLibrary.Open([("Casa.md", saved.Text!, "doc_casa")], Text(result.Files.Values, ".urbe/notas.json"), Text(result.Files.Values, ".urbe/mapa.json"));
        Assert.Equal("2026-11-02", reopened.Store.Get("Casa.md")!.Created);
    }

    [Fact]
    public void ANewerVaultVersionIsRefusedAndLeavesEveryByteUntouched()
    {
        var files = Load().Append(new VaultFile(".urbe/vault.json", Encoding.UTF8.GetBytes("{\"formatVersion\":99}"))).ToArray();
        var before = files.ToDictionary(file => file.Path, file => file.Bytes.ToArray(), StringComparer.Ordinal);
        var snapshot = VaultReader.Read(files);
        Assert.Equal(VaultFormatState.Future, snapshot.FormatState);
        Assert.True(snapshot.IsReadOnly);
        Assert.Equal("# Casa\n\nTexto da beta.\n", Assert.Single(snapshot.Documents).Text);

        var result = VaultWriter.Plan(new VaultWriteRequest
        {
            Files = files,
            Documents = [new VaultWriteDocument("doc_casa", "Casa.md", "não gravar\n")],
            AppVersion = "2.0.0-beta.73",
            Now = new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero)
        });

        Assert.False(result.Writable);
        Assert.False(result.Migrated);
        Assert.Null(result.BackupDirectory);
        Assert.Empty(result.Operations);
        foreach (var (path, bytes) in before)
            Assert.Equal(bytes, result.Files[path].Bytes.ToArray());
    }

    [Fact]
    public void ANewerNotesRecordIsNotRewritten()
    {
        var files = Load().Select(file => file.Path == ".urbe/notas.json"
            ? new VaultFile(file.Path, Encoding.UTF8.GetBytes("{\"versao\":99,\"notas\":{\"Casa.md\":{\"id\":\"doc_futuro\"}},\"pastas\":[]}"))
            : file).ToArray();
        var future = Text(files, ".urbe/notas.json");
        Assert.True(NoteLibrary.IsFuture(future));
        Assert.False(NoteLibrary.IsRecord(future));
        var snapshot = VaultReader.Read(files);
        Assert.Equal("doc_casa", Assert.Single(snapshot.Documents).Id);

        var result = VaultWriter.Plan(new VaultWriteRequest
        {
            Files = files,
            Documents = snapshot.Documents.Select(document => new VaultWriteDocument(document.Id, document.Path, document.Text + "ok\n")).ToArray(),
            AppVersion = "2.0.0-beta.73",
            Now = new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero)
        });

        Assert.Equal(future, Text(result.Files.Values, ".urbe/notas.json"));
        Assert.Equal(Bytes(files, ".urbe/mapa.json"), result.Files[".urbe/mapa.json"].Bytes.ToArray());
        Assert.Equal(Bytes(files, ".urbe/mundo.json"), result.Files[".urbe/mundo.json"].Bytes.ToArray());
        Assert.DoesNotContain(result.Operations, op => op.Path == ".urbe/notas.json");
    }

    [Fact]
    public void AnInterruptedWriteOfTheBeta70NoteIsRestoredFromItsCopy()
    {
        var original = Text(Load(), "Casa.md");
        var files = Load().Select(file => file.Path == "Casa.md"
            ? new VaultFile(file.Path, [])
            : file).Append(new VaultFile("Casa.md.urbe-recovery-" + RecoveryId, Encoding.UTF8.GetBytes(original))).ToArray();
        var plan = InterruptedWrites.Plan(files.ToDictionary(file => file.Path, file => file, StringComparer.Ordinal));
        var recovery = Assert.Single(plan);
        Assert.Equal(InterruptedWrites.Resolution.Restore, recovery.Resolution);
        Assert.Equal("Casa.md", recovery.Target);
        Assert.Equal(original.TrimStart('\uFEFF'), recovery.Text);
        Assert.DoesNotContain(plan, item => item.Target.StartsWith(".urbe/", StringComparison.Ordinal));
    }

    private static int IndexOf(VaultWriteResult result, VaultOperationKind kind, string path)
    {
        for (var i = 0; i < result.Operations.Count; i++)
            if (result.Operations[i].Kind == kind && result.Operations[i].Path == path) return i;
        return -1;
    }

    private static VaultFile[] Load()
    {
        var root = FixtureDir();
        return Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(path => !string.Equals(Path.GetFileName(path), "README.md", StringComparison.Ordinal))
            .Select(path => new VaultFile(Relative(root, path), File.ReadAllBytes(path)))
            .ToArray();
    }

    private static string FixtureDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "tests", "fixtures", "numa-beta70", "Casa.md");
            if (File.Exists(candidate)) return Path.GetDirectoryName(candidate)!;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Fixture tests/fixtures/numa-beta70 ausente.");
    }

    private static string Relative(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

    private static byte[] Bytes(IEnumerable<VaultFile> files, string path) =>
        files.Single(file => string.Equals(file.Path, path, StringComparison.OrdinalIgnoreCase)).Bytes.ToArray();

    private static string Text(IEnumerable<VaultFile> files, string path) => Encoding.UTF8.GetString(Bytes(files, path));
}
