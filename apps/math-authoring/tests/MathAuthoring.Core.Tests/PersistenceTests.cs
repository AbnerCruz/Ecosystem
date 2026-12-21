using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using MathAuthoring.Core;
using MathAuthoring.Persistence;

namespace MathAuthoring.Core.Tests;

public sealed class PersistenceTests
{
    private static PortableProject Make(long revision, string title = "Δx → 0") =>
        new(ProjectDocument.Create("math-demo", title), revision,
            Array.AsReadOnly(new[]
            {
                new ProjectAsset("graph", "image/png", new byte[] { 137, 80, 78, 71, 1, 2, 3 }),
                new ProjectAsset("thumb", "image/png", new byte[] { 137, 80, 78, 71, 1, 2, 3 }),
                new ProjectAsset("audio", "audio/wav", new byte[] { 82, 73, 70, 70, 4, 5 })
            }));

    private static byte[] Pack(PortableProject project)
    {
        using var stream = new MemoryStream();
        ProjectPackage.Write(stream, project);
        return stream.ToArray();
    }

    private static PortableProject Unpack(byte[] data) => ProjectPackage.Read(new MemoryStream(data));

    private static byte[] ModifyZip(byte[] source, Action<ZipArchive> change)
    {
        using var stream = new MemoryStream();
        stream.Write(source, 0, source.Length);
        stream.Position = 0;
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
            change(zip);
        return stream.ToArray();
    }

    private static void Overwrite(ZipArchive archive, string name, byte[] data)
    {
        archive.GetEntry(name)?.Delete();
        var entry = archive.CreateEntry(name);
        using var stream = entry.Open();
        stream.Write(data, 0, data.Length);
    }

    [Fact]
    public void Portable_round_trip_keeps_ids_revision_and_asset_bytes()
    {
        var bytes = Pack(Make(7));
        var project = Unpack(bytes);

        Assert.Equal(7, project.Revision);
        Assert.Equal("math-demo", project.Document.ProjectId);
        Assert.Equal("Δx → 0", project.Document.Metadata.Title);
        Assert.Equal(3, project.Assets.Count);
        Assert.Equal(new byte[] { 137, 80, 78, 71, 1, 2, 3 }, project.Assets.Single(a => a.Id == "graph").Bytes);
        Assert.Equal(Pack(Make(7)), bytes);
        using var archive = new ZipArchive(new MemoryStream(bytes));
        Assert.Equal(4, archive.Entries.Count); // duplicated asset content stored only once
        Assert.All(archive.Entries, e => Assert.DoesNotContain("..", e.FullName));
    }

    [Fact]
    public void Corrupted_document_or_asset_is_rejected_by_hash()
    {
        var sample = Pack(Make(1));
        var damagedDocument = ModifyZip(sample,
            zip => Overwrite(zip, "project.json", Encoding.UTF8.GetBytes("{}")));
        Assert.Throws<InvalidDataException>(() => Unpack(damagedDocument));

        var hash = Convert.ToHexStringLower(SHA256.HashData(Make(1).Assets[0].Bytes));
        var damagedAsset = ModifyZip(sample,
            zip => Overwrite(zip, $"assets/{hash}.bin", new byte[] { 1, 2, 3, 4, 5, 6, 7 }));
        Assert.Throws<InvalidDataException>(() => Unpack(damagedAsset));
    }

    [Fact]
    public void Archive_traversal_extra_entries_and_zip_bomb_are_rejected()
    {
        var sample = Pack(Make(1));
        var traversal = ModifyZip(sample, zip => Overwrite(zip, "../escape.txt", new byte[] { 1 }));
        Assert.Throws<InvalidDataException>(() => Unpack(traversal));
        var extra = ModifyZip(sample, zip => Overwrite(zip, "assets/orphan", new byte[] { 1 }));
        Assert.Throws<InvalidDataException>(() => Unpack(extra));

        // highly compressible payload is limited by expanded entry size
        var bomb = ModifyZip(sample, zip => Overwrite(zip,
            "assets/" + new string('a', 64) + ".bin", new byte[ProjectPackage.MaxAssetBytes + 1]));
        Assert.Throws<InvalidDataException>(() => Unpack(bomb));
    }

    [Fact]
    public void Manifest_unknown_fields_duplicate_keys_and_future_versions_fail()
    {
        var sample = Pack(Make(1));
        using var reader = new ZipArchive(new MemoryStream(sample));
        using var manifestStream = reader.GetEntry("manifest.json")!.Open();
        using var stringReader = new StreamReader(manifestStream);
        var original = stringReader.ReadToEnd();
        var unknown = ModifyZip(sample, zip => Overwrite(zip, "manifest.json",
            Encoding.UTF8.GetBytes(original.Replace("\"bundleVersion\":1", "\"bundleVersion\":1,\"exec\":true", StringComparison.Ordinal))));
        Assert.Throws<InvalidDataException>(() => Unpack(unknown));

        var duplicate = ModifyZip(sample, zip => Overwrite(zip, "manifest.json",
            Encoding.UTF8.GetBytes(original.Replace("\"bundleVersion\":1", "\"bundleVersion\":1,\"bundleVersion\":1", StringComparison.Ordinal))));
        Assert.Throws<InvalidDataException>(() => Unpack(duplicate));

        var future = ModifyZip(sample, zip => Overwrite(zip, "manifest.json",
            Encoding.UTF8.GetBytes(original.Replace("\"bundleVersion\":1", "\"bundleVersion\":2", StringComparison.Ordinal))));
        Assert.Throws<InvalidDataException>(() => Unpack(future));
    }

    [Fact]
    public void Untrusted_asset_ids_or_media_types_are_never_written_as_paths()
    {
        var bad = new PortableProject(ProjectDocument.Create("p", "Title"), 1,
            new[] { new ProjectAsset("../etc/passwd", "application/x-msdownload", new byte[] { 1 }) });
        Assert.Throws<InvalidDataException>(() => Pack(bad));
        var dup = new PortableProject(ProjectDocument.Create("p", "Title"), 1,
            new[] { new ProjectAsset("asset", "image/png", new byte[] { 1 }),
                    new ProjectAsset("asset", "image/png", new byte[] { 2 }) });
        Assert.Throws<InvalidDataException>(() => Pack(dup));
    }

    [Fact]
    public void Fault_before_replace_preserves_original_and_cleans_temporary()
    {
        InTempDirectory(directory =>
        {
            var path = Path.Combine(directory, "lesson.maproj");
            ProjectStorage.Save(path, Make(1, "Original"));
            Assert.Throws<IOException>(() => ProjectStorage.Save(path, Make(2, "Edited"),
                checkpoint => { if (checkpoint == SaveCheckpoint.AfterTempSync) throw new IOException("Injected"); }));

            var recovery = ProjectStorage.Recover(path);
            Assert.Equal(ProjectCopy.Primary, recovery.SelectedCopy);
            Assert.Equal(1, recovery.Project.Revision);
            Assert.Equal("Original", recovery.Project.Document.Metadata.Title);
            Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
        });
    }

    [Fact]
    public void Fault_after_replace_leaves_a_valid_latest_or_backup_checkpoint()
    {
        InTempDirectory(directory =>
        {
            var path = Path.Combine(directory, "lesson.maproj");
            ProjectStorage.Save(path, Make(1));
            Assert.Throws<IOException>(() => ProjectStorage.Save(path, Make(2),
                checkpoint => { if (checkpoint == SaveCheckpoint.AfterPublish) throw new IOException("Injected"); }));

            var recovered = ProjectStorage.Recover(path);
            Assert.Equal(2, recovered.Project.Revision);
            using var backup = File.OpenRead(path + ".bak");
            Assert.Equal(1, ProjectPackage.Read(backup).Revision);
            Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
        });
    }

    [Fact]
    public void Corrupt_primary_recovers_from_backup_without_overwriting_corruption()
    {
        InTempDirectory(directory =>
        {
            var path = Path.Combine(directory, "lesson.maproj");
            ProjectStorage.Save(path, Make(1));
            ProjectStorage.Save(path, Make(2));
            File.WriteAllBytes(path, new byte[] { 1, 2, 3, 4 });
            Assert.Throws<InvalidDataException>(() => ProjectStorage.Save(path, Make(3)));

            var recovery = ProjectStorage.Recover(path);
            Assert.Equal(ProjectCopy.Backup, recovery.SelectedCopy);
            Assert.Equal(1, recovery.Project.Revision);
            Assert.NotEmpty(recovery.Warnings);
            Assert.Equal(new byte[] { 1, 2, 3, 4 }, File.ReadAllBytes(path));
        });
    }

    [Fact]
    public void Autosave_newer_than_primary_is_reported_without_rewriting_files()
    {
        InTempDirectory(directory =>
        {
            var path = Path.Combine(directory, "lesson.maproj");
            ProjectStorage.Save(path, Make(3));
            ProjectStorage.Autosave(path, Make(4));
            var recovered = ProjectStorage.Recover(path);
            Assert.Equal(ProjectCopy.Autosave, recovered.SelectedCopy);
            Assert.Equal(4, recovered.Project.Revision);
            using var stream = File.OpenRead(path);
            Assert.Equal(3, ProjectPackage.Read(stream).Revision);
            Assert.Throws<InvalidDataException>(() => ProjectStorage.Save(path, Make(2)));
        });
    }

    [Fact]
    public void Unrelated_project_cannot_overwrite_or_mix_recovery_checkpoints()
    {
        InTempDirectory(directory =>
        {
            var path = Path.Combine(directory, "lesson.maproj");
            ProjectStorage.Save(path, Make(1));
            var other = Make(2) with { Document = ProjectDocument.Create("unrelated", "Outro") };
            Assert.Throws<InvalidDataException>(() => ProjectStorage.Save(path, other));
            ProjectStorage.Autosave(path, other);
            Assert.Throws<InvalidDataException>(() => ProjectStorage.Recover(path));
        });
    }

    [Fact]
    public void Concurrent_save_attempts_do_not_rollback_newest_revision()
    {
        InTempDirectory(directory =>
        {
            var path = Path.Combine(directory, "concurrent.maproj");
            ProjectStorage.Save(path, Make(1));
            using var start = new System.Threading.ManualResetEventSlim();
            Exception? olderError = null;
            Exception? newerError = null;
            var older = new Thread(() =>
            {
                start.Wait();
                try { ProjectStorage.Save(path, Make(2)); }
                catch (InvalidDataException e) { olderError = e; }
            });
            var newer = new Thread(() =>
            {
                start.Wait();
                try { ProjectStorage.Save(path, Make(3)); }
                catch (InvalidDataException e) { newerError = e; }
            });
            older.Start();
            newer.Start();
            start.Set();
            older.Join();
            newer.Join();

            Assert.Null(newerError);
            if (olderError is not null)
                Assert.Contains("Revisão", olderError.Message, StringComparison.Ordinal);
            Assert.Equal(3, ProjectStorage.Recover(path).Project.Revision);
            using var primary = File.OpenRead(path);
            Assert.Equal(3, ProjectPackage.Read(primary).Revision);
            Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
        });
    }

    // Gate MA-003 complementar. A suíte acima veio da Issue #299 / PR #322
    // (branch chatgpt/math-authoring-ma003-clean) e já está na main. Estes casos
    // provam o que o gate ainda não cobria, sem reescrever o adapter.

    [Fact]
    public void Fault_before_first_publish_leaves_no_checkpoint()
    {
        InTempDirectory(directory =>
        {
            var path = Path.Combine(directory, "lesson.maproj");
            Assert.Throws<IOException>(() => ProjectStorage.Save(path, Make(1),
                checkpoint => { if (checkpoint == SaveCheckpoint.AfterTempSync) throw new IOException("Injected"); }));

            Assert.False(File.Exists(path));
            Assert.False(File.Exists(path + ".bak"));
            Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
            Assert.Throws<FileNotFoundException>(() => ProjectStorage.Recover(path));
        });
    }

    [Fact]
    public void Autosave_fault_before_replace_preserves_primary_and_prior_autosave()
    {
        InTempDirectory(directory =>
        {
            var path = Path.Combine(directory, "lesson.maproj");
            ProjectStorage.Save(path, Make(1, "Original"));
            Assert.Throws<IOException>(() => ProjectStorage.Autosave(path, Make(2, "Rascunho"),
                checkpoint => { if (checkpoint == SaveCheckpoint.AfterTempSync) throw new IOException("Injected"); }));
            Assert.False(File.Exists(path + ".autosave"));
            Assert.Equal(1, ProjectStorage.Recover(path).Project.Revision);

            ProjectStorage.Autosave(path, Make(2, "Rascunho"));
            var prior = File.ReadAllBytes(path + ".autosave");
            Assert.Throws<IOException>(() => ProjectStorage.Autosave(path, Make(3, "Novo"),
                checkpoint => { if (checkpoint == SaveCheckpoint.AfterTempSync) throw new IOException("Injected"); }));

            Assert.Equal(prior, File.ReadAllBytes(path + ".autosave"));
            var recovered = ProjectStorage.Recover(path);
            Assert.Equal(ProjectCopy.Autosave, recovered.SelectedCopy);
            Assert.Equal(2, recovered.Project.Revision);
            Assert.Equal("Rascunho", recovered.Project.Document.Metadata.Title);
            using var primary = File.OpenRead(path);
            Assert.Equal(1, ProjectPackage.Read(primary).Revision);
            Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
        });
    }

    [Fact]
    public void Autosave_fault_after_replace_keeps_published_autosave_backup_and_primary()
    {
        InTempDirectory(directory =>
        {
            var path = Path.Combine(directory, "lesson.maproj");
            ProjectStorage.Save(path, Make(1, "Original"));
            ProjectStorage.Autosave(path, Make(2, "Rascunho"));
            Assert.Throws<IOException>(() => ProjectStorage.Autosave(path, Make(3, "Novo"),
                checkpoint => { if (checkpoint == SaveCheckpoint.AfterPublish) throw new IOException("Injected"); }));

            using (var primary = File.OpenRead(path))
                Assert.Equal(1, ProjectPackage.Read(primary).Revision);
            using (var autosave = File.OpenRead(path + ".autosave"))
            {
                var published = ProjectPackage.Read(autosave);
                Assert.Equal(3, published.Revision);
                Assert.Equal("Novo", published.Document.Metadata.Title);
            }
            using (var backup = File.OpenRead(path + ".autosave.bak"))
                Assert.Equal(2, ProjectPackage.Read(backup).Revision);

            var recovered = ProjectStorage.Recover(path);
            Assert.Equal(ProjectCopy.Autosave, recovered.SelectedCopy);
            Assert.Equal(3, recovered.Project.Revision);
            Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
        });
    }

    [Fact]
    public void Save_then_recover_reopens_revision_document_and_asset_bytes()
    {
        InTempDirectory(directory =>
        {
            var path = Path.Combine(directory, "lesson.maproj");
            var original = Make(4, "Δx → 0");
            ProjectStorage.Save(path, original);

            var recovered = ProjectStorage.Recover(path);
            Assert.Equal(ProjectCopy.Primary, recovered.SelectedCopy);
            Assert.Empty(recovered.Warnings);
            AssertSame(original, recovered.Project);

            var edited = Make(5, "Reaberto");
            ProjectStorage.Save(path, edited);
            var again = ProjectStorage.Recover(path);
            Assert.Equal(ProjectCopy.Primary, again.SelectedCopy);
            AssertSame(edited, again.Project);
            using var backup = File.OpenRead(path + ".bak");
            AssertSame(original, ProjectPackage.Read(backup));
        });
    }

    [Fact]
    public void Zip_traversal_absolute_nested_and_symlink_entries_are_rejected()
    {
        var sample = Pack(Make(1));
        foreach (var name in new[]
        {
            "/etc/passwd",
            "assets/../escape.txt",
            "assets/../../" + new string('a', 64) + ".bin"
        })
        {
            var hostile = ModifyZip(sample, zip => Overwrite(zip, name, new byte[] { 1 }));
            var error = Assert.Throws<InvalidDataException>(() => Unpack(hostile));
            Assert.Contains("insegura", error.Message, StringComparison.Ordinal);
        }

        var symlink = ModifyZip(sample, zip =>
        {
            var entry = zip.CreateEntry("assets/" + new string('b', 64) + ".bin");
            entry.ExternalAttributes = 0xA000 << 16;
            using var stream = entry.Open();
            stream.Write(new byte[] { 1 }, 0, 1);
        });
        var symlinkError = Assert.Throws<InvalidDataException>(() => Unpack(symlink));
        Assert.Contains("insegura", symlinkError.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Asset_archive_and_expansion_limits_are_rejected()
    {
        var oversized = new PortableProject(ProjectDocument.Create("p", "Title"), 1,
            new[] { new ProjectAsset("blob", "image/png", new byte[ProjectPackage.MaxAssetBytes + 1]) });
        var writeError = Assert.Throws<InvalidDataException>(() => Pack(oversized));
        Assert.Contains("grande demais", writeError.Message, StringComparison.Ordinal);

        var archiveError = Assert.Throws<InvalidDataException>(() =>
            ProjectPackage.Read(new CountingByteStream(ProjectPackage.MaxArchiveBytes + 1)));
        Assert.Contains("tamanho máximo", archiveError.Message, StringComparison.Ordinal);

        var names = new List<(string Name, int Uncompressed)>
        {
            ("manifest.json", 32),
            ("project.json", 32)
        };
        for (var i = 0; i < 9; i++)
            names.Add(("assets/" + new string('a', 63) + i.ToString("x") + ".bin", ProjectPackage.MaxAssetBytes));
        var expansionError = Assert.Throws<InvalidDataException>(() => Unpack(ZipWithClaimedLengths(names)));
        Assert.Contains("limite de expansão", expansionError.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Corrupt_autosave_is_diagnosed_and_primary_bytes_stay()
    {
        InTempDirectory(directory =>
        {
            var path = Path.Combine(directory, "lesson.maproj");
            ProjectStorage.Save(path, Make(3, "Original"));
            ProjectStorage.Autosave(path, Make(4, "Rascunho"));
            var primary = File.ReadAllBytes(path);
            File.WriteAllBytes(path + ".autosave", new byte[] { 9, 9, 9 });

            var recovery = ProjectStorage.Recover(path);
            Assert.Equal(ProjectCopy.Primary, recovery.SelectedCopy);
            Assert.Equal(3, recovery.Project.Revision);
            Assert.Equal("Original", recovery.Project.Document.Metadata.Title);
            Assert.Contains(recovery.Warnings, warning => warning.StartsWith("Autosave:", StringComparison.Ordinal));
            Assert.Equal(primary, File.ReadAllBytes(path));
            Assert.Equal(new byte[] { 9, 9, 9 }, File.ReadAllBytes(path + ".autosave"));
        });
    }

    [Fact]
    public void Legacy_schema_reopens_only_with_trusted_migration_and_keeps_previous_bytes()
    {
        InTempDirectory(directory =>
        {
            var path = Path.Combine(directory, "lesson.maproj");
            ProjectStorage.Save(path, Make(1, "Original"));
            ProjectStorage.Save(path, Make(2, "Segunda"));
            var legacy = LegacyPackage(Make(3, "Legado"));
            File.WriteAllBytes(path, legacy);

            Assert.Throws<InvalidDataException>(() => ProjectPackage.Read(new MemoryStream(legacy)));
            var migration = new DocumentMigration(0, 1,
                source => source.Replace("\"schemaVersion\": 0", "\"schemaVersion\": 1", StringComparison.Ordinal));
            var opened = ProjectPackage.Read(new MemoryStream(legacy), migration);
            Assert.Equal(1, opened.Document.SchemaVersion);
            Assert.Equal(3, opened.Revision);
            Assert.Equal("Legado", opened.Document.Metadata.Title);
            Assert.Equal(3, opened.Assets.Count);

            var recovery = ProjectStorage.Recover(path);
            Assert.Equal(ProjectCopy.Backup, recovery.SelectedCopy);
            Assert.Equal(1, recovery.Project.Revision);
            Assert.Equal("Original", recovery.Project.Document.Metadata.Title);
            Assert.Contains(recovery.Warnings, warning => warning.StartsWith("Primary:", StringComparison.Ordinal));
            Assert.Equal(legacy, File.ReadAllBytes(path));
        });
    }

    private static void AssertSame(PortableProject expected, PortableProject actual)
    {
        Assert.Equal(expected.Revision, actual.Revision);
        Assert.Equal(ProjectJson.Format(expected.Document), ProjectJson.Format(actual.Document));
        Assert.Equal(expected.Assets.Count, actual.Assets.Count);
        foreach (var asset in expected.Assets)
        {
            var found = Assert.Single(actual.Assets, candidate => candidate.Id == asset.Id);
            Assert.Equal(asset.MediaType, found.MediaType);
            Assert.Equal(asset.Bytes, found.Bytes);
        }
    }

    private static byte[] LegacyPackage(PortableProject project)
    {
        var packed = Pack(project);
        string json;
        string manifest;
        using (var archive = new ZipArchive(new MemoryStream(packed), ZipArchiveMode.Read))
        {
            using var document = archive.GetEntry("project.json")!.Open();
            using var documentReader = new StreamReader(document);
            json = documentReader.ReadToEnd();
            using var manifestStream = archive.GetEntry("manifest.json")!.Open();
            using var manifestReader = new StreamReader(manifestStream);
            manifest = manifestReader.ReadToEnd();
        }

        var legacyJson = json.Replace("\"schemaVersion\": 1", "\"schemaVersion\": 0", StringComparison.Ordinal);
        if (legacyJson == json)
            throw new InvalidOperationException("O documento de teste não continha schemaVersion 1.");
        var legacyBytes = Encoding.UTF8.GetBytes(legacyJson);
        var previousHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
        var nextHash = Convert.ToHexStringLower(SHA256.HashData(legacyBytes));
        var legacyManifest = manifest.Replace(previousHash, nextHash, StringComparison.Ordinal);
        if (legacyManifest == manifest)
            throw new InvalidOperationException("O manifest de teste não continha o hash do documento.");
        return ModifyZip(packed, zip =>
        {
            Overwrite(zip, "project.json", legacyBytes);
            Overwrite(zip, "manifest.json", Encoding.UTF8.GetBytes(legacyManifest));
        });
    }

    private static byte[] ZipWithClaimedLengths(IReadOnlyList<(string Name, int Uncompressed)> entries)
    {
        using var output = new MemoryStream();
        var locals = new List<(byte[] Name, int Uncompressed, uint Offset)>();
        foreach (var (name, size) in entries)
        {
            var offset = (uint)output.Position;
            var nameBytes = Encoding.UTF8.GetBytes(name);
            WriteLocal(output, nameBytes, size);
            locals.Add((nameBytes, size, offset));
        }

        var directory = (uint)output.Position;
        foreach (var (name, size, offset) in locals)
            WriteCentral(output, name, size, offset);
        var directorySize = (uint)(output.Position - directory);
        using (var writer = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(0x06054b50);
            writer.Write((ushort)0);
            writer.Write((ushort)0);
            writer.Write((ushort)locals.Count);
            writer.Write((ushort)locals.Count);
            writer.Write(directorySize);
            writer.Write(directory);
            writer.Write((ushort)0);
        }
        return output.ToArray();
    }

    private static void WriteLocal(Stream output, byte[] name, int uncompressed)
    {
        using var writer = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true);
        writer.Write(0x04034b50);
        writer.Write((ushort)20);
        writer.Write((ushort)0);
        writer.Write((ushort)0);
        writer.Write((ushort)0);
        writer.Write((ushort)0);
        writer.Write(0);
        writer.Write(0);
        writer.Write(uncompressed);
        writer.Write((ushort)name.Length);
        writer.Write((ushort)0);
        writer.Write(name);
    }

    private static void WriteCentral(Stream output, byte[] name, int uncompressed, uint offset)
    {
        using var writer = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true);
        writer.Write(0x02014b50);
        writer.Write((ushort)20);
        writer.Write((ushort)20);
        writer.Write((ushort)0);
        writer.Write((ushort)0);
        writer.Write((ushort)0);
        writer.Write((ushort)0);
        writer.Write(0);
        writer.Write(0);
        writer.Write(uncompressed);
        writer.Write((ushort)name.Length);
        writer.Write((ushort)0);
        writer.Write((ushort)0);
        writer.Write((ushort)0);
        writer.Write((ushort)0);
        writer.Write(0);
        writer.Write(offset);
        writer.Write(name);
    }

    private sealed class CountingByteStream : Stream
    {
        private long _remaining;
        public CountingByteStream(long length) => _remaining = length;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_remaining == 0) return 0;
            var n = (int)Math.Min(count, _remaining);
            Array.Clear(buffer, offset, n);
            _remaining -= n;
            return n;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static void InTempDirectory(Action<string> action)
    {
        var folder = Path.Combine(Path.GetTempPath(), "math-authoring-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try { action(folder); }
        finally { Directory.Delete(folder, recursive: true); }
    }
}
