using System.IO.Compression;
using System.Text;
using Urbe.Core;

namespace Urbe.Core.Tests;

/// <summary>
/// NUM-R23.11 / lab finding F2: an empty folder must survive export -> restore, and a folder recorded in
/// .urbe/notas.json is never dropped silently. The archive keeps the format (urbe-export.json is unchanged, formatVersion
/// 1): empty folders travel as standard ZIP directory entries ("Pasta/"), which older readers ignore.
/// </summary>
public sealed class EmptyFolderRoundTripTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private static VaultFile Text(string path, string text) => new(path, Encoding.UTF8.GetBytes(text));

    [Fact]
    public void Export_WritesDirectoryEntries_ManifestUnchanged_AndImportReadsThem()
    {
        var export = VaultArchive.Export([Text("Nota.md", "# Nota\n")], new VaultArchiveExportOptions { Folders = ["Vazia", "A/B", ".urbe", "Vazia"] });

        using (var zip = new ZipArchive(new MemoryStream(export.Bytes.ToArray())))
        {
            var names = zip.Entries.Select(e => e.FullName).ToList();
            Assert.Contains("Vazia/", names);
            Assert.Contains("A/B/", names);
            Assert.DoesNotContain(".urbe/", names);
            Assert.Equal(1, names.Count(n => n == "Vazia/"));
        }
        Assert.Equal(["Nota.md"], export.Manifest.Files.Select(f => f.Path).ToArray());

        var back = VaultArchive.Import(export.Bytes);
        Assert.Equal(["A", "A/B", "Vazia"], back.Folders.OrderBy(f => f, StringComparer.Ordinal).ToArray());
        Assert.True(back.Verification!.Ok);
        Assert.Equal(["Nota.md"], back.Files.Keys.ToArray());
    }

    [Fact]
    public void OldArchiveWithoutDirectoryEntries_StillImports_WithNoFolders()
    {
        var export = VaultArchive.Export([Text("Nota.md", "# Nota\n")]);
        var back = VaultArchive.Import(export.Bytes);
        Assert.Empty(back.Folders);
        Assert.Equal(["Nota.md"], back.Files.Keys.ToArray());
    }

    [Fact]
    public void DirectoryEntriesInsideAWrapperFolder_LoseTheWrapper_AndTraversalIsRefused()
    {
        var bytes = Zip(("Embrulho/Nota.md", "x"), ("Embrulho/Vazia/", null));
        Assert.Equal(["Vazia"], VaultArchive.Import(bytes).Folders.ToArray());

        var evil = Zip(("Nota.md", "x"), ("../fora/", null));
        Assert.Throws<InvalidDataException>(() => VaultArchive.Import(evil));
    }

    [Fact]
    public async Task Inspect_CollectsFoldersOfTheArchiveAndOfTheRecord_AndCommitCreatesThem()
    {
        var notas = "{\"versao\":1,\"notas\":{\"Nota.md\":{\"id\":\"id-1\"}},\"pastas\":[\"Registrada\"]}";
        var export = VaultArchive.Export([Text("Nota.md", "# Nota\n"), Text(".urbe/notas.json", notas)], new VaultArchiveExportOptions { Folders = ["Vazia"] });
        var inspection = await ImportPipeline.InspectAsync(new ImportSelection([new ImportSource("Urbe-vault.zip", _ => ValueTask.FromResult<Stream>(new MemoryStream(export.Bytes.ToArray())))]), cancellationToken: Token);
        Assert.Equal(["Registrada", "Vazia"], inspection.Folders!.OrderBy(f => f, StringComparer.Ordinal).ToArray());

        var storage = new RecordingStorage();
        var plan = ImportPipeline.Plan(inspection, VaultReader.Read([]), ImportTransaction.Revision([]));
        await ImportPipeline.ExecuteAsync(plan, new ImportTransaction(storage), Token);
        Assert.Equal(["Registrada", "Vazia"], storage.Folders.OrderBy(f => f, StringComparer.Ordinal).ToArray());
        Assert.Contains("Nota.md", storage.Files.Keys);
    }

    [Fact]
    public void RecordedFolderAbsentFromDisk_IsReportedNotSilentlyDropped()
    {
        var notas = "{\"versao\":1,\"notas\":{\"Nota.md\":{\"id\":\"id-1\"}},\"pastas\":[\"Vazia\",\"Com\"]}";
        var library = NoteLibrary.Open([("Nota.md", "# n", "id-1"), ("Com/X.md", "# x", "id-2")], notas, null, diskFolders: ["Com"]);
        Assert.Equal(["Vazia"], library.DroppedFolders.ToArray());
        Assert.DoesNotContain("Vazia", library.Folders);

        var onDisk = NoteLibrary.Open([("Nota.md", "# n", "id-1")], notas, null, diskFolders: ["Vazia", "Com"]);
        Assert.Empty(onDisk.DroppedFolders);
        Assert.Contains("Vazia", onDisk.Folders);
        Assert.Contains("\"Vazia\"", onDisk.Serialize());
    }

    private static byte[] Zip(params (string Name, string? Content)[] entries)
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
            foreach (var (name, content) in entries)
            {
                var entry = zip.CreateEntry(name);
                if (content is null) continue;
                using var w = new StreamWriter(entry.Open());
                w.Write(content);
            }
        return output.ToArray();
    }

    private sealed class RecordingStorage : IImportStorage
    {
        public Dictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);
        public List<string> Folders { get; } = [];
        public ValueTask<IAsyncDisposable> AcquireExclusiveAsync(CancellationToken c) => ValueTask.FromResult<IAsyncDisposable>(new Nop());
        public ValueTask<IReadOnlyList<string>> ListAsync(CancellationToken c) => ValueTask.FromResult<IReadOnlyList<string>>(Files.Keys.ToList());
        public ValueTask<ReadOnlyMemory<byte>?> ReadAsync(string path, CancellationToken c) =>
            ValueTask.FromResult(Files.TryGetValue(path, out var b) ? new ReadOnlyMemory<byte>(b) : (ReadOnlyMemory<byte>?)null);
        public ValueTask WriteAsync(string path, ReadOnlyMemory<byte> bytes, CancellationToken c) { Files[path] = bytes.ToArray(); return ValueTask.CompletedTask; }
        public ValueTask RemoveAsync(string path, CancellationToken c) { Files.Remove(path); return ValueTask.CompletedTask; }
        public ValueTask EnsureFolderAsync(string path, CancellationToken c) { Folders.Add(path); return ValueTask.CompletedTask; }
        private sealed class Nop : IAsyncDisposable { public ValueTask DisposeAsync() => ValueTask.CompletedTask; }
    }
}
