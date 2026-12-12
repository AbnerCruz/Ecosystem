using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Urbe.Core;

namespace Urbe.Core.Tests;

/// <summary>
/// Backup -> recovery on real directories with synthetic data (no mock storage): a real vault folder is exported with the existing
/// <see cref="VaultArchive"/>, and recovered into a clean folder through the existing import pipeline and transaction.
/// What these add to the existing unit tests: the whole path on disk with hashes of every file (notes, an attachment of
/// 300 kB, an empty folder), and the refusal of an incomplete or altered backup leaving the vault that was there untouched.
/// No backup service is created here; this is the same code the app uses.
/// </summary>
public sealed class BackupRecoveryOnDiskTests : IDisposable
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "urbe-backup-" + Guid.NewGuid().ToString("N"));
    public BackupRecoveryOnDiskTests() => Directory.CreateDirectory(_root);
    public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } }

    private string Dir(string name) { var d = Path.Combine(_root, name); Directory.CreateDirectory(d); return d; }

    private static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b));

    /// <summary>A synthetic vault written to disk: unicode notes, a binary attachment of 300 kB (seeded, not random), an empty folder.</summary>
    private static Dictionary<string, byte[]> WriteVault(string dir)
    {
        var rng = new Random(20261211);
        var attachment = new byte[300_000]; rng.NextBytes(attachment);
        var files = new Dictionary<string, byte[]>
        {
            ["Estudo/Cálculo 🙂.md"] = Encoding.UTF8.GetBytes("# Cálculo\n\nA derivada de $x^2$ é $2x$.\n\n![[Anexos/foto.bin]]\n"),
            ["Estudo/Física.md"] = Encoding.UTF8.GetBytes("# Física\r\nlinha com CRLF\r\n"),
            ["Solta.md"] = Encoding.UTF8.GetBytes("só uma nota\n"),
            ["Anexos/foto.bin"] = attachment,
        };
        foreach (var (path, bytes) in files)
        {
            var full = Path.Combine(dir, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllBytes(full, bytes);
        }
        Directory.CreateDirectory(Path.Combine(dir, "Vazia"));
        return files;
    }

    private static List<VaultFile> ReadFiles(string dir) =>
        Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
            .Select(p => new VaultFile(Path.GetRelativePath(dir, p).Replace('\\', '/'), File.ReadAllBytes(p))).ToList();

    private static Dictionary<string, string> Tree(string dir) =>
        ReadFiles(dir).ToDictionary(f => f.Path, f => Sha(f.Bytes.ToArray()));

    private static byte[] Backup(string dir) =>
        VaultArchive.Export(ReadFiles(dir), new VaultArchiveExportOptions
        {
            VaultName = "Sintético",
            Now = new DateTimeOffset(2026, 12, 11, 0, 0, 0, TimeSpan.Zero),
            Folders = Directory.GetDirectories(dir, "*", SearchOption.AllDirectories).Select(d => Path.GetRelativePath(dir, d).Replace('\\', '/')).ToArray(),
        }).Bytes.ToArray();

    private static ValueTask<ImportInspection> Inspect(byte[] zip) =>
        ImportPipeline.InspectAsync(new ImportSelection([new ImportSource("backup.zip", _ => ValueTask.FromResult<Stream>(new MemoryStream(zip, false)))]), cancellationToken: Token);

    private static async Task<ImportResult> Restore(string target, byte[] zip)
    {
        var storage = new DirStorage(target);
        var input = await Inspect(zip);
        var snapshot = VaultReader.Read(ReadFiles(target));
        var plan = ImportPipeline.Plan(input, snapshot, ImportTransaction.Revision(snapshot.Files.Values));
        return await ImportPipeline.ExecuteAsync(plan, new ImportTransaction(storage), Token);
    }

    [Fact]
    public async Task ABackupOfARealVaultRestoresEveryFileByteForByteIntoACleanFolder()
    {
        var source = Dir("origem"); var expected = WriteVault(source);
        var zip = Backup(source);

        var clean = Dir("limpo");
        var result = await Restore(clean, zip);

        Assert.Equal(expected.Count, result.Written);
        var all = Tree(clean);
        // the transaction leaves its own record of the import (.urbe/backup/import-*/manifest.json); everything else is the vault
        Assert.Single(all.Keys, k => k.StartsWith(".urbe/backup/import-", StringComparison.Ordinal));
        var restored = all.Where(kv => !kv.Key.StartsWith(".urbe/backup/", StringComparison.Ordinal)).ToDictionary(kv => kv.Key, kv => kv.Value);
        Assert.Equal(expected.Keys.OrderBy(k => k, StringComparer.Ordinal), restored.Keys.OrderBy(k => k, StringComparer.Ordinal));
        foreach (var (path, bytes) in expected) Assert.Equal(Sha(bytes), restored[path]);   // notes, CRLF and the 300 kB attachment
        Assert.True(Directory.Exists(Path.Combine(clean, "Vazia")), "the empty folder came back");
        Assert.False(File.Exists(Path.Combine(clean, ImportTransaction.JournalPath)), "no import journal is left behind");
    }

    [Fact]
    public async Task ARestoreIsIdempotent_TheSecondOneWritesNothing()
    {
        var source = Dir("origem"); WriteVault(source);
        var zip = Backup(source);
        var clean = Dir("limpo");
        await Restore(clean, zip);
        var before = Tree(clean);

        var again = await Restore(clean, zip);

        Assert.Equal(0, again.Written);
        Assert.Equal(before, Tree(clean));   // not even a second import record
    }

    [Fact]
    public async Task ABackupWithAnAlteredAttachment_IsRefused_AndTheExistingVaultIsUntouched()
    {
        var source = Dir("origem"); WriteVault(source);
        var zip = Backup(source);
        var tampered = Rewrite(zip, e => e == "Anexos/foto.bin" ? (_, b) => { var c = b.ToArray(); c[1234] ^= 0x01; return c; } : null);

        var existing = Dir("existente"); File.WriteAllText(Path.Combine(existing, "Minha.md"), "nota que já estava aqui\n");
        var before = Tree(existing);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => Restore(existing, tampered));

        Assert.Contains("não confere", error.Message);
        Assert.Equal(before, Tree(existing));
        Assert.Equal("nota que já estava aqui\n", File.ReadAllText(Path.Combine(existing, "Minha.md")));
    }

    [Fact]
    public async Task ABackupMissingAFileItsManifestLists_IsRefused_AndTheExistingVaultIsUntouched()
    {
        var source = Dir("origem"); WriteVault(source);
        var zip = Backup(source);
        var incomplete = Rewrite(zip, e => e == "Estudo/Física.md" ? (_, _) => null : null, drop: "Estudo/Física.md");

        var existing = Dir("existente"); File.WriteAllText(Path.Combine(existing, "Minha.md"), "intacta\n");
        var before = Tree(existing);

        await Assert.ThrowsAsync<InvalidDataException>(() => Restore(existing, incomplete));

        Assert.Equal(before, Tree(existing));
    }

    [Theory]
    [InlineData(0.9)]
    [InlineData(0.5)]
    [InlineData(0.1)]
    public async Task ATruncatedBackup_IsRefused_AndTheExistingVaultIsUntouched(double keep)
    {
        var source = Dir("origem"); WriteVault(source);
        var zip = Backup(source);
        var cut = zip[..(int)(zip.Length * keep)];

        var existing = Dir("existente"); File.WriteAllText(Path.Combine(existing, "Minha.md"), "intacta\n");
        var before = Tree(existing);

        await Assert.ThrowsAnyAsync<Exception>(() => Restore(existing, cut));

        Assert.Equal(before, Tree(existing));
    }

    /// <summary>The person edits between a refused backup and the valid one: nothing is lost silently, and what Replace overwrites stays recoverable.</summary>
    [Fact]
    public async Task ARefusedBackup_ThenALocalEdit_ThenAValidRestore_NeverDropsTheEditWithoutAChoice_AndKeepsTheReplacedTextRecoverable()
    {
        var source = Dir("origem"); WriteVault(source);
        var zip = Backup(source);
        var tampered = Rewrite(zip, e => e == "Anexos/foto.bin" ? (_, b) => { var c = b.ToArray(); c[7] ^= 0x01; return c; } : null);

        var vault = Dir("vault");
        File.WriteAllText(Path.Combine(vault, "Solta.md"), "versão antiga\n");
        await Assert.ThrowsAsync<InvalidDataException>(() => Restore(vault, tampered));   // refused: nothing written

        File.WriteAllText(Path.Combine(vault, "Solta.md"), "editada depois da recusa\n");        // same path as the backup, other text
        File.WriteAllText(Path.Combine(vault, "Nova.md"), "só existe aqui\n");                   // not in the backup
        var before = Tree(vault);

        var storage = new DirStorage(vault);
        var input = await Inspect(zip);
        var snapshot = VaultReader.Read(ReadFiles(vault));
        var plan = ImportPipeline.Plan(input, snapshot, ImportTransaction.Revision(snapshot.Files.Values));

        // both the edited note and the local-only note are listed as conflicts; executing without a choice writes nothing
        Assert.Contains(plan.Conflicts, c => c.Path == "Solta.md");
        Assert.Contains(plan.Conflicts, c => c.Path == "Nova.md");
        await Assert.ThrowsAsync<InvalidOperationException>(() => ImportPipeline.ExecuteAsync(plan, new ImportTransaction(storage), Token).AsTask());
        Assert.Equal(before, Tree(vault));

        // keeping the current text of a file the backup also has would break the restore: refused, still nothing written
        var keep = plan.Conflicts.ToDictionary(c => c.Path, _ => ImportConflictChoice.KeepCurrent);
        Assert.Throws<InvalidDataException>(() => ImportPipeline.Plan(input, snapshot, ImportTransaction.Revision(snapshot.Files.Values), keep));
        Assert.Equal(before, Tree(vault));

        // the person chooses Replace for everything: the restore happens, and the replaced texts are still somewhere in the vault
        var replace = plan.Conflicts.ToDictionary(c => c.Path, _ => ImportConflictChoice.Replace);
        var resolved = ImportPipeline.Plan(input, snapshot, ImportTransaction.Revision(snapshot.Files.Values), replace);
        await ImportPipeline.ExecuteAsync(resolved, new ImportTransaction(storage), Token);

        Assert.Equal("só uma nota\n", File.ReadAllText(Path.Combine(vault, "Solta.md")));
        var kept = Directory.GetFiles(vault, "*", SearchOption.AllDirectories)
            .Select(f => File.ReadAllBytes(f)).ToList();
        Assert.Contains(kept, b => Encoding.UTF8.GetString(b).Contains("editada depois da recusa"));
        Assert.Contains(kept, b => Encoding.UTF8.GetString(b).Contains("só existe aqui"));
    }

    [Fact]
    public async Task TrickyFiles_SurviveExportAndRestoreByteForByte()
    {
        var source = Dir("origem");
        var files = new Dictionary<string, byte[]>
        {
            ["Vazio.md"] = [],
            ["Com BOM.md"] = [0xEF, 0xBB, 0xBF, .. "# bom\n"u8.ToArray()],
            ["sem-quebra-final.md"] = "termina sem quebra"u8.ToArray(),
            ["Mistura\\CRLF.md"] = "a\r\nb\nc\r\n"u8.ToArray(),
            ["Acentos/Cafe\u0301 (NFD).md"] = "nfd\n"u8.ToArray(),
            ["Acentos/Café (NFC).md"] = "nfc\n"u8.ToArray(),
            ["Pasta com espaços/ç ã õ/日本語.md"] = "unicode\n"u8.ToArray(),
            ["Anexos/zero.bin"] = [],
            ["Anexos/tudo.bin"] = Enumerable.Range(0, 256).Select(i => (byte)i).ToArray(),
        };
        foreach (var (path, bytes) in files)
        {
            var full = Path.Combine(source, path.Replace('\\', '_'));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllBytes(full, bytes);
        }
        var before = Tree(source);
        var clean = Dir("limpo");
        await Restore(clean, Backup(source));
        var after = Tree(clean).Where(e => !e.Key.StartsWith(".urbe/backup/", StringComparison.Ordinal)).ToDictionary(e => e.Key, e => e.Value);   // the import record is the only addition
        Assert.Equal(before.Keys.Order().ToArray(), after.Keys.Order().ToArray());
        foreach (var (k, v) in before) Assert.True(after.TryGetValue(k, out var h) && h == v, "difere: " + k);
    }

    [Fact]
    public async Task ALargeAttachment_SurvivesExportAndRestoreByteForByte()
    {
        var source = Dir("origem");
        var big = new byte[12 * 1024 * 1024]; new Random(1212).NextBytes(big);
        File.WriteAllBytes(Path.Combine(source, "grande.bin"), big);
        File.WriteAllText(Path.Combine(source, "Nota.md"), "![[grande.bin]]\n");
        var clean = Dir("limpo");
        await Restore(clean, Backup(source));
        Assert.Equal(Sha(big), Sha(File.ReadAllBytes(Path.Combine(clean, "grande.bin"))));
    }

    [Fact]
    public async Task NamesThatDifferOnlyByCase_AreNeverMergedSilently()
    {
        var source = Dir("origem");
        File.WriteAllText(Path.Combine(source, "Nota.md"), "maiuscula\n");
        var lower = Path.Combine(source, "nota.md");
        File.WriteAllText(lower, "minuscula\n");
        if (Directory.GetFiles(source).Length < 2) return;   // a case-insensitive disk cannot hold both: nothing to prove here
        var before = Tree(source);
        var clean = Dir("limpo");
        try { await Restore(clean, Backup(source)); }
        catch (InvalidDataException) { return; }   // refusing is safe: it is not silent
        var after = Tree(clean).Where(e => !e.Key.StartsWith(".urbe/backup/", StringComparison.Ordinal)).ToDictionary(e => e.Key, e => e.Value);
        Assert.Equal(before.Values.Order().ToArray(), after.Values.Order().ToArray());   // both texts present, under whatever names
    }

    /// <summary>The archive again with some payloads changed (the manifest is copied as it was) or an entry dropped.</summary>
    private static byte[] Rewrite(byte[] zip, Func<string, Func<string, ReadOnlyMemory<byte>, byte[]?>?> change, string? drop = null)
    {
        using var input = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
        var output = new MemoryStream();
        using (var outZip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var entry in input.Entries)
            {
                if (entry.FullName == drop) continue;
                var created = outZip.CreateEntry(entry.FullName);
                if (entry.FullName.EndsWith('/')) continue;
                using var read = entry.Open(); using var buf = new MemoryStream(); read.CopyTo(buf);
                var bytes = buf.ToArray();
                var edit = change(entry.FullName);
                if (edit is not null) bytes = edit(entry.FullName, bytes) ?? bytes;
                using var write = created.Open(); write.Write(bytes);
            }
        return output.ToArray();
    }

    /// <summary>The import host over a real folder (what a vault storage does), with the exclusive writer gate.</summary>
    private sealed class DirStorage(string root) : IImportStorage
    {
        private readonly SemaphoreSlim _gate = new(1);
        public async ValueTask<IAsyncDisposable> AcquireExclusiveAsync(CancellationToken t) { await _gate.WaitAsync(t); return new Release(_gate); }
        public ValueTask<IReadOnlyList<string>> ListAsync(CancellationToken t) =>
            ValueTask.FromResult<IReadOnlyList<string>>(Directory.GetFiles(root, "*", SearchOption.AllDirectories).Select(p => Path.GetRelativePath(root, p).Replace('\\', '/')).ToArray());
        public async ValueTask<ReadOnlyMemory<byte>?> ReadAsync(string path, CancellationToken t) { var f = Path.Combine(root, path); return File.Exists(f) ? new ReadOnlyMemory<byte>(await File.ReadAllBytesAsync(f, t)) : (ReadOnlyMemory<byte>?)null; }
        public async ValueTask WriteAsync(string path, ReadOnlyMemory<byte> bytes, CancellationToken t) { var f = Path.Combine(root, path); Directory.CreateDirectory(Path.GetDirectoryName(f)!); await File.WriteAllBytesAsync(f, bytes.ToArray(), t); }
        public ValueTask RemoveAsync(string path, CancellationToken t) { File.Delete(Path.Combine(root, path)); return ValueTask.CompletedTask; }
        public ValueTask EnsureFolderAsync(string path, CancellationToken t) { Directory.CreateDirectory(Path.Combine(root, path)); return ValueTask.CompletedTask; }
        private sealed class Release(SemaphoreSlim g) : IAsyncDisposable { public ValueTask DisposeAsync() { g.Release(); return ValueTask.CompletedTask; } }
    }
}
