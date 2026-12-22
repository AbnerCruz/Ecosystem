using Urbe.Client;
using Urbe.Core;
using Urbe.Core.Data.Typed;

namespace Urbe.Client.Tests;

public sealed class DocumentTreeRestoreTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "q4-tree-" + Guid.NewGuid().ToString("N"));
    string Database(string identity) => Path.Combine(root, identity);
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }

    private sealed class Target : IRestoreParent, INewVaultTree
    {
        public string Name => "Nova";
        public string Identity { get; set; } = "copy";
        public Dictionary<string, byte[]> Files { get; } = [];
        public bool Created, Complete;
        public string? Fault;
        public Action? OnWrite;
        public INewVaultTree Create(CancellationToken token) { Created = true; return this; }
        public void CreateFile(string path, byte[] bytes)
        {
            if (path != DocumentTreeRestore.Pending && Fault == "write") throw new IOException("provider");
            Files.Add(path, bytes.ToArray());
            if (path != DocumentTreeRestore.Pending) OnWrite?.Invoke();
        }
        public byte[] ReadFile(string path) => Fault == "corrupt" && path != DocumentTreeRestore.Pending ? [0] : Files[path];
        public void Finish()
        {
            if (Fault == "finish") throw new IOException("commit");
            Complete = Files.Remove(DocumentTreeRestore.Pending);
        }
        public void Dispose() { }
    }

    private VaultArchiveImportResult Backup()
    {
        using var store = FileTypedDataStore.Open(Database("active"));
        store.Commit([DataOp.CreateType(new TypeDef("Itens", 1, [new("Nome", FieldKind.Text)])),
            DataOp.Insert("Itens", new Dictionary<string, object?> { ["Nome"] = "Caneta" }, id: "r1")]);
        return VaultArchive.Import(VaultArchive.Export([new VaultFile("Pasta/Nota.md", "@A = Claudio"u8.ToArray()),
            new VaultFile("anexo.bin", new byte[] { 0, 255, 1 })],
            new VaultArchiveExportOptions { TypedDataSnapshot = store.ConsistentSnapshot() }).Bytes);
    }

    [Fact]
    public void FirstUseStagesPrivatelyAndKeysTablesOnlyByTheNewTree()
    {
        var archive = Backup();
        var target = new Target();
        var privateRoot = Path.Combine(root, "new-app", "typed-data");
        var database = Path.Combine(privateRoot, "new-tree-only");
        string Lookup(string identity)
        {
            Assert.Equal(target.Identity, identity);
            return database;
        }

        Assert.Throws<ArgumentNullException>(() => DocumentTreeRestore.Write(
            archive, target, null, Lookup, null, TestContext.Current.CancellationToken));
        Assert.False(target.Created);
        Assert.Empty(DocumentTreeRestore.Write(archive, target, null, Lookup, null,
            TestContext.Current.CancellationToken, privateRoot));
        Assert.True(target.Complete);
        Assert.DoesNotContain(DocumentTreeRestore.Pending, target.Files.Keys);
        Assert.Equal(archive.Files.Count, target.Files.Count);
        foreach (var file in archive.Files.Values) Assert.Equal(file.Bytes.ToArray(), target.Files[file.Path]);
        Assert.Equal(database, Assert.Single(Directory.EnumerateDirectories(privateRoot)));
        using var restored = FileTypedDataStore.Open(database);
        Assert.Equal("Caneta", restored.Get("Itens", "r1")!.Values["Nome"]!.GetValue<string>());
    }

    [Fact]
    public void VerifiedTreeOpensWithItsOwnDatabase()
    {
        var target = new Target();
        var backup = Backup();
        Assert.Empty(DocumentTreeRestore.Write(backup, target, "active", Database, null, TestContext.Current.CancellationToken));
        Assert.True(target.Complete);
        Assert.Equal(2, target.Files.Count);
        foreach (var file in backup.Files.Values) Assert.Equal(file.Bytes.ToArray(), target.Files[file.Path]);
        using var restored = FileTypedDataStore.Open(Database("copy"));
        Assert.Equal("Caneta", restored.Get("Itens","r1")!.Values["Nome"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("write")]
    [InlineData("corrupt")]
    [InlineData("finish")]
    public void FailureNeverPublishesAnIncompleteTree(string fault)
    {
        var target = new Target { Fault = fault };
        var backup = Backup();
        var log = Path.Combine(Database("active"), "data.log");
        var before = File.ReadAllBytes(log);
        Assert.Throws<IOException>(() => DocumentTreeRestore.Write(backup, target, "active", Database, null, TestContext.Current.CancellationToken));
        Assert.Equal(before, File.ReadAllBytes(log));
        Assert.False(target.Complete);
        Assert.True(target.Files.ContainsKey(DocumentTreeRestore.Pending));
        Assert.Equal(fault == "finish", Directory.Exists(Database("copy")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CancelBeforeOrDuringWrite(bool during)
    {
        using var cancellation = new CancellationTokenSource();
        var target = new Target { OnWrite = cancellation.Cancel };
        var backup = Backup();
        if (!during) cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => DocumentTreeRestore.Write(backup, target, "active", Database, null, cancellation.Token));
        Assert.Equal(during, target.Created);
        Assert.False(target.Complete);
        Assert.False(Directory.Exists(Database("copy")));
    }

    [Fact]
    public void RefusesActiveIdentityWithoutWriting()
    {
        var target = new Target { Identity = "active" };
        var backup = Backup();
        Assert.Throws<IOException>(() => DocumentTreeRestore.Write(backup, target, "active", Database, null, TestContext.Current.CancellationToken));
        Assert.Empty(target.Files);
    }

    [Fact]
    public void RejectsModifiedSnapshotBeforeCreatingFolder()
    {
        var target = new Target();
        var backup = Backup();
        backup.TypedDataSnapshot![0] ^= 1;
        Assert.Throws<InvalidDataException>(() => DocumentTreeRestore.Write(backup, target, "active", Database, null, TestContext.Current.CancellationToken));
        Assert.False(target.Created);
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("write")]
    [InlineData("finish")]
    public void RetryUsesFreshTreeAndPreservesOriginalAndFailedCopy(string fault)
    {
        var archive = Backup();
        var log = Path.Combine(Database("active"), "data.log");
        var original = File.ReadAllBytes(log);
        using var stop = new CancellationTokenSource();
        var failed = new Target { Fault = fault };
        if (fault == "cancel") failed.OnWrite = stop.Cancel;
        void Restore() => DocumentTreeRestore.Write(archive, failed, "active", Database, null, stop.Token);
        if (fault == "cancel") Assert.Throws<OperationCanceledException>(Restore);
        else Assert.Throws<IOException>(Restore);
        Assert.Equal(original, File.ReadAllBytes(log));
        var failedDb = Database(failed.Identity);
        Assert.Equal(fault == "finish", Directory.Exists(failedDb));
        var published = fault == "finish"
            ? Directory.GetFiles(failedDb, "*", SearchOption.AllDirectories).ToDictionary(path => path, File.ReadAllBytes)
            : new Dictionary<string, byte[]>();
        if (fault == "finish") Assert.NotEmpty(published);
        var partial = failed.Files.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray());
        Assert.True(partial.ContainsKey(DocumentTreeRestore.Pending));

        var retry = new Target { Identity = "retry" };
        DocumentTreeRestore.Write(archive, retry, "active", Database, null, TestContext.Current.CancellationToken);
        Assert.True(retry.Complete);
        Assert.Empty(retry.Files.Keys.Except(archive.Files.Keys));
        foreach (var file in archive.Files.Values) Assert.Equal(file.Bytes.ToArray(), retry.Files[file.Path]);
        Assert.Equal(fault == "finish", Directory.Exists(failedDb));
        if (fault == "finish")
        {
            Assert.Equal(published.Count, Directory.GetFiles(failedDb, "*", SearchOption.AllDirectories).Length);
            foreach (var entry in published) Assert.Equal(entry.Value, File.ReadAllBytes(entry.Key));
        }
        Assert.Equal(original, File.ReadAllBytes(log));
        Assert.Equal(partial.Count, failed.Files.Count);
        foreach (var item in partial) Assert.Equal(item.Value, failed.Files[item.Key]);
        using var reopened = FileTypedDataStore.Open(Database("retry"));
        Assert.Equal("Caneta", reopened.Get("Itens", "r1")!.Values["Nome"]!.GetValue<string>());
    }
}
