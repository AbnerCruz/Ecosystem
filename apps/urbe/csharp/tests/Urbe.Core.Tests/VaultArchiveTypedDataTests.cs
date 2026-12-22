using System.Text;
using Urbe.Core;
using Urbe.Core.Semantics;
using Urbe.Core.Data.Typed;

namespace Urbe.Core.Tests;

public sealed class VaultArchiveTypedDataTests : IDisposable
{
    readonly string _root = Path.Combine(Path.GetTempPath(), "urbe-vault-typed-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    string Dir(string name) => Path.Combine(_root, name);

    // Q4 / P25: two local stores and explicit replay only. No service or authentication.
    [Fact]
    public void MigratedBackupRetainsOperationIdsAndExposesOfflineConflictAfterRestart()
    {
        var source = Dir("source");
        var copy = Dir("copy");
        var zip = Dir("backup.zip");
        string canonical;
        long checkpoint;
        using (var first = FileTypedDataStore.Open(source))
        {
            first.Commit([DataOp.CreateType(new TypeDef("Estoque", 1, [new("Item", FieldKind.Text)])),
                DataOp.Insert("Estoque", new Dictionary<string, object?> { ["Item"] = "Caneta" }, id: "r1")]);
            first.Commit([DataOp.Migrate("Estoque", 1, [
                new(MigrationKind.AddField, new FieldDef("Status", FieldKind.Text, Required: true, Default: "novo"))])]);
            checkpoint = first.Seq;
            canonical = first.ExportCanonical();
            File.WriteAllBytes(zip, VaultArchive.Export([new VaultFile("Lista.md", "# Lista"u8.ToArray())],
                new VaultArchiveExportOptions { TypedDataSnapshot = first.ConsistentSnapshot() }).Bytes.ToArray());
        }

        var original = File.ReadAllBytes(Path.Combine(source, "data.log"));
        var archive = VaultArchive.Import(File.ReadAllBytes(zip));
        Assert.Empty(VaultArchive.RestoreEmpty(archive, Dir("notes"), copy).Diagnostics);
        Assert.Equal(original, File.ReadAllBytes(Path.Combine(source, "data.log")));
        using var a = FileTypedDataStore.Open(source);
        using (var b = FileTypedDataStore.Open(copy))
        {
            Assert.Equal(canonical, b.ExportCanonical());
            foreach (var op in a.ReadOps(0)!)
                Assert.Equal(OpOutcome.Duplicate, Assert.Single(b.Commit([op]).Outcomes));
            Assert.Equal(checkpoint, b.Seq);
            var row = Assert.Single(b.List("Estoque"));
            Assert.Equal("novo", row.Values["Status"]!.GetValue<string>());
            a.Commit([DataOp.Update("Estoque", "r1", row.Revision, new Dictionary<string, object?> { ["Status"] = "A" })]);
            b.Commit([DataOp.Update("Estoque", "r1", row.Revision, new Dictionary<string, object?> { ["Status"] = "B" })]);
        }

        using var reopened = FileTypedDataStore.Open(copy);
        var pending = Assert.Single(a.ReadOps(checkpoint)!);
        var before = reopened.ExportCanonical();
        var error = Assert.Throws<DataStoreException>(() => reopened.Commit([pending]));
        Assert.Equal(DataErrorCode.Conflict, error.Code);
        var conflict = Assert.Single(error.Conflicts);
        Assert.Equal("Status", conflict.Field);
        Assert.Equal("B", conflict.CurrentValue!.GetValue<string>());
        Assert.Equal("A", conflict.AttemptedValue!.GetValue<string>());
        Assert.Equal(before, reopened.ExportCanonical());
        Assert.Equal("A", a.Get("Estoque", "r1")!.Values["Status"]!.GetValue<string>());
    }

    [Fact]
    public void EmptyVaultRestoreBringsNotesTablesAndDeclarationsWithoutCopyingTheLiveFile()
    {
        var storeDir = Dir("store");
        byte[] snapshot;
        using (var store = FileTypedDataStore.Open(storeDir))
        {
            store.Commit([
                DataOp.CreateType(new TypeDef("Estoque", 1, [new FieldDef("Item", FieldKind.Text, Required: true)])),
                DataOp.Insert("Estoque", new Dictionary<string, object?> { ["Item"] = "Parafuso" }, id: "r1")
            ]);
            snapshot = store.ConsistentSnapshot();
            File.WriteAllBytes(Path.Combine(storeDir, "data.snapshot.json"), Encoding.UTF8.GetBytes("lixo no arquivo ativo"));
            Assert.Equal(snapshot, store.ConsistentSnapshot());
        }

        var note = "@PersonagemA = Claudio\n";
        var declarations = Encoding.UTF8.GetBytes("""{"format":"urbe.semantics/1","name":"PersonagemA","value":"Claudio"}""");
        var exported = VaultArchive.Export(
            [new VaultFile("Personagens.md", Encoding.UTF8.GetBytes(note)),
             new VaultFile("Cena.md", "Olá @PersonagemA"u8.ToArray())],
            new VaultArchiveExportOptions
            {
                AppVersion = "2.0.0-test",
                VaultName = "MeuVault",
                TypedDataSnapshot = snapshot,
                SemanticDeclarations = declarations,
                State = VaultExportStatePolicy.Collect(
                    new Dictionary<string, string>
                    {
                        ["urbe.plugins.v1"] = """{"MeuVault::plugins/sumiu.js":"sha256:aa"}"""
                    },
                    "MeuVault")
            });

        var zipText = Encoding.UTF8.GetString(exported.Bytes.ToArray());
        Assert.DoesNotContain("lixo no arquivo ativo", zipText);

        var imported = VaultArchive.Import(exported.Bytes);
        Assert.True(imported.Verification!.Ok);
        Assert.Equal(note, Encoding.UTF8.GetString(imported.Files["Personagens.md"].Bytes.Span));

        var vault = Dir("vault");
        var typed = Dir("typed");
        var report = VaultArchive.RestoreEmpty(imported, vault, typed, "2.0.0-test", new HashSet<string>());
        Assert.Equal(note, File.ReadAllText(Path.Combine(vault, "Personagens.md")));
        Assert.Equal(declarations, File.ReadAllBytes(report.SemanticPath!));
        var scene = File.ReadAllText(Path.Combine(vault, "Cena.md"));
        var index = SemanticIndex.Build([
            new SemanticNote("a", "Personagens.md", File.ReadAllText(Path.Combine(vault, "Personagens.md"))),
            new SemanticNote("b", "Cena.md", scene)]);
        Assert.Contains("Claudio", SemanticText.ForReading(index, "b", scene));
        Assert.Contains(report.Diagnostics, line => line.Contains("sumiu.js", StringComparison.Ordinal));

        Assert.True(File.Exists(Path.Combine(typed, "data.snapshot.json")));
        Assert.False(File.Exists(Path.Combine(typed, "data.log")));
        using var restored = FileTypedDataStore.Open(typed);
        Assert.Equal("Parafuso", restored.Get("Estoque", "r1")!.Values["Item"]!.GetValue<string>());
    }

    [Fact]
    public void TruncatedLogKeepsTheRowsAndACopyAndTheArchiveRestoresTheSnapshot()
    {
        var storeDir = Dir("torn");
        using (var store = FileTypedDataStore.Open(storeDir))
            store.Commit([DataOp.CreateType(new TypeDef("Estoque", 1, [new FieldDef("Item", FieldKind.Text)])),
                DataOp.Insert("Estoque", new Dictionary<string, object?> { ["Item"] = "Porca" }, id: "r1")]);

        File.AppendAllText(Path.Combine(storeDir, "data.log"), "deadbeefdeadbeef {\"seq\":99,\"ops\":[{\"opId\":\"x\"");
        byte[] snapshot;
        using (var again = FileTypedDataStore.Open(storeDir))
        {
            Assert.Equal("Porca", again.Get("Estoque", "r1")!.Values["Item"]!.GetValue<string>());
            var preserved = File.ReadAllText(Path.Combine(storeDir, "data.log.preserved"));
            Assert.Contains("deadbeefdeadbeef", preserved, StringComparison.Ordinal);
            snapshot = again.ConsistentSnapshot();
        }

        var exported = VaultArchive.Export(
            [new VaultFile("Estoque.md", Encoding.UTF8.GetBytes("# Estoque\n"))],
            new VaultArchiveExportOptions { TypedDataSnapshot = snapshot });
        var imported = VaultArchive.Import(exported.Bytes);
        var report = VaultArchive.RestoreEmpty(imported, Dir("vault2"), Dir("typed2"));
        Assert.Empty(report.Diagnostics);
        using var restored = FileTypedDataStore.Open(Dir("typed2"));
        Assert.Equal("Porca", restored.Get("Estoque", "r1")!.Values["Item"]!.GetValue<string>());
        Assert.Equal("# Estoque\n", File.ReadAllText(Path.Combine(Dir("vault2"), "Estoque.md")));
    }

    [Fact]
    public void UnknownFeatureAndUnreadableSnapshotAreListedAndTheNoteStays()
    {
        var note = "fica\n";
        var exported = VaultArchive.Export(
            [
                new VaultFile("Extra.md", Encoding.UTF8.GetBytes(note)),
                new VaultFile(".urbe/compatibility.json", Encoding.UTF8.GetBytes(
                    """{"schemaVersion":1,"files":[{"path":"Extra.md","minWriterVersion":"2.0.0-beta.1","features":["future.magic.v1"]}]}"""))
            ],
            new VaultArchiveExportOptions
            {
                TypedDataSnapshot = Encoding.UTF8.GetBytes("nao-e-snapshot"),
                SemanticDeclarations = Encoding.UTF8.GetBytes("{\"name\":\"X\"}"),
                SemanticFormat = "urbe.semantics/9"
            });

        // The companion hash is of these bytes, but the typed format in the manifest is the store format.
        // Rewrite is unnecessary: Export stamps urbe.typed-data/1 even if the bytes are not a snapshot.
        var imported = VaultArchive.Import(exported.Bytes);
        var report = VaultArchive.RestoreEmpty(imported, Dir("vault3"), Dir("typed3"), "9.0.0");
        Assert.Equal(note, File.ReadAllText(Path.Combine(Dir("vault3"), "Extra.md")));
        Assert.Contains(report.Diagnostics, line => line.Contains("future.magic.v1", StringComparison.Ordinal));
        Assert.Contains(report.Diagnostics, line => line.Contains("urbe.semantics/9", StringComparison.Ordinal));
        Assert.Contains(report.Diagnostics, line => line.Contains("Banco tipado ilegível", StringComparison.Ordinal));
        Assert.True(File.Exists(Path.Combine(Dir("typed3"), "typed-data.preserved")));
        Assert.True(File.Exists(Path.Combine(Dir("vault3"), ".urbe", "semantic-declarations.preserved")));
        Assert.False(File.Exists(Path.Combine(Dir("typed3"), "data.snapshot.json")));
    }

    [Fact]
    public void RefusesUnverifiedNoteBeforeCreatingAnyDestination()
    {
        var zip = VaultArchive.Export([new VaultFile("Nota.md", "original"u8.ToArray())]);
        using var stream = new MemoryStream();
        stream.Write(zip.Bytes.Span);
        using (var archive = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Update, true))
        {
            archive.GetEntry("Nota.md")!.Delete();
            using var entry = archive.CreateEntry("Nota.md").Open();
            entry.Write("alterada"u8);
        }
        var imported = VaultArchive.Import(stream.ToArray());
        Assert.False(imported.Verification!.Ok);
        Assert.Throws<InvalidDataException>(() => VaultArchive.RestoreEmpty(imported, Dir("notes"), Dir("typed")));
        Assert.False(Directory.Exists(Dir("notes")));
    }

    [Fact]
    public void OccupiedDatabaseIsNeverUsedAsARecoveryFolder()
    {
        var zip = VaultArchive.Export([new VaultFile("Nota.md", "texto"u8.ToArray())],
            new VaultArchiveExportOptions { TypedDataSnapshot = "invalid"u8.ToArray() });
        Directory.CreateDirectory(Dir("typed"));
        var prior = Path.Combine(Dir("typed"), "typed-data.preserved");
        File.WriteAllText(prior, "original");
        Assert.Throws<InvalidDataException>(() => VaultArchive.RestoreEmpty(VaultArchive.Import(zip.Bytes), Dir("notes"), Dir("typed")));
        Assert.Equal("original", File.ReadAllText(prior));
        Assert.False(Directory.Exists(Dir("notes")));
    }

    [Fact]
    public void SidecarCannotOverwriteARegularVaultFile()
    {
        var zip = VaultArchive.Export([new VaultFile(".urbe/semantic-declarations.json", "original"u8.ToArray())],
            new VaultArchiveExportOptions { SemanticDeclarations = "auxiliar"u8.ToArray() });
        Assert.Throws<InvalidDataException>(() => VaultArchive.RestoreEmpty(VaultArchive.Import(zip.Bytes), Dir("notes"), Dir("typed")));
        Assert.False(Directory.Exists(Dir("notes")));
    }

    [Fact]
    public void RepeatedTornWritesPreserveBothLogsByteForByte()
    {
        var path = Path.Combine(Dir("typed"), "data.log");
        using (FileTypedDataStore.Open(Dir("typed"))) { }
        foreach (var suffix in new[] { "primeiro", "segundo" })
        {
            File.AppendAllText(path, suffix);
            using var recovered = FileTypedDataStore.Open(Dir("typed"));
        }
        Assert.Equal("primeiro", File.ReadAllText(path + ".preserved"));
        Assert.Contains(Directory.GetFiles(Dir("typed"), "data.log.preserved*"), p => File.ReadAllText(p) == "segundo");
    }

    [Fact]
    public void ManifestCannotClaimANoteAsATypedSnapshot()
    {
        var zip = VaultArchive.Export([new VaultFile("Nota.md", "texto"u8.ToArray())],
            new VaultArchiveExportOptions { TypedDataSnapshot = "snapshot"u8.ToArray() });
        using var stream = new MemoryStream();
        stream.Write(zip.Bytes.Span);
        using (var archive = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Update, true))
        {
            var manifest = archive.GetEntry(VaultExportManifest.FileName)!;
            string json;
            using (var reader = new StreamReader(manifest.Open())) json = reader.ReadToEnd();
            manifest.Delete();
            using var writer = new StreamWriter(archive.CreateEntry(VaultExportManifest.FileName).Open());
            writer.Write(json.Replace(VaultArchive.TypedDataEntry, "Nota.md"));
        }
        Assert.Throws<InvalidDataException>(() => VaultArchive.Import(stream.ToArray()));
    }
}
