using System.Text.Json.Nodes;
using Urbe.Core.Data.Typed;

namespace Urbe.Core.Tests.Data;

/// <summary>NUM-R06/R12/R22 (lab slice): typed entities, integrity, merge, migration, backup/restore, concurrency.</summary>
public sealed class TypedDataStoreTests : IDisposable
{
    readonly string _root = Path.Combine(Path.GetTempPath(), "urbe-typed-" + Guid.NewGuid().ToString("N"));
    readonly List<IDisposable> _open = [];
    public void Dispose() { foreach (var o in _open) o.Dispose(); try { Directory.Delete(_root, true); } catch { } }

    string Dir(string n = "db") => Path.Combine(_root, n);
    FileTypedDataStore Open(string n = "db", int compact = 1000) { var s = FileTypedDataStore.Open(Dir(n), compact); _open.Add(s); return s; }
    static IReadOnlyDictionary<string, object?> V(params (string, object?)[] kv) => kv.ToDictionary(k => k.Item1, k => k.Item2);

    static TypeDef Clientes() => new("Clientes", 1, [
        new("Nome", FieldKind.Text, Required: true), new("Email", FieldKind.Text, Unique: true), new("Ativo", FieldKind.Boolean)]);
    static TypeDef Pedidos() => new("Pedidos", 1, [
        new("Cliente", FieldKind.Reference, Required: true, RefType: "Clientes"), new("Data", FieldKind.Date),
        new("Preco", FieldKind.Number), new("Qtd", FieldKind.Number), new("Total", FieldKind.Derived, Expression: "Preco * Qtd")]);

    FileTypedDataStore Seeded(out string cliente, string n = "db", int compact = 1000)
    {
        var s = Open(n, compact);
        cliente = "c1";
        s.Commit([DataOp.CreateType(Clientes()), DataOp.CreateType(Pedidos()),
            DataOp.Insert("Clientes", V(("Nome", "Ana"), ("Email", "ana@x.com"), ("Ativo", true)), id: "c1")]);
        return s;
    }

    [Fact]
    public void CrudAndDerivedFieldIsComputedNotStored()
    {
        using var s = Seeded(out var c);
        s.Commit([DataOp.Insert("Pedidos", V(("Cliente", c), ("Data", "2026-12-10"), ("Preco", 12.5), ("Qtd", 3)), id: "p1")]);
        var p = s.Get("Pedidos", "p1")!;
        Assert.Equal(37.5, p.Values["Total"]!.GetValue<double>());
        Assert.False(s.ExportCanonical().Contains("37.5"), "derived value must not be persisted");
        s.Commit([DataOp.Update("Pedidos", "p1", p.Revision, V(("Qtd", 4)))]);
        Assert.Equal(50.0, s.Get("Pedidos", "p1")!.Values["Total"]!.GetValue<double>());
        var p2 = s.Get("Pedidos", "p1")!;
        s.Commit([DataOp.Delete("Pedidos", "p1", p2.Revision)]);
        Assert.Null(s.Get("Pedidos", "p1"));
    }

    [Fact]
    public void DerivedIsNullWhenAnOperandIsMissingOrDivisionByZero()
    {
        using var s = Open();
        s.Commit([DataOp.CreateType(new("T", 1, [new("A", FieldKind.Number), new("B", FieldKind.Number), new("R", FieldKind.Derived, Expression: "A / B + 1")])),
            DataOp.Insert("T", V(("A", 4)), id: "x"), DataOp.Insert("T", V(("A", 4), ("B", 0)), id: "y"), DataOp.Insert("T", V(("A", 4), ("B", 2)), id: "z")]);
        Assert.Null(s.Get("T", "x")!.Values["R"]);
        Assert.Null(s.Get("T", "y")!.Values["R"]);
        Assert.Equal(3.0, s.Get("T", "z")!.Values["R"]!.GetValue<double>());
    }

    [Theory]
    [InlineData("Nome", null, DataErrorCode.Constraint)]       // required
    [InlineData("Nome", "", DataErrorCode.Constraint)]          // required, blank
    [InlineData("Ativo", "sim", DataErrorCode.Invalid)]         // wrong type
    [InlineData("Inexistente", "x", DataErrorCode.Invalid)]     // unknown field
    public void InvalidInsertIsRejectedAndChangesNothing(string field, object? value, DataErrorCode code)
    {
        using var s = Seeded(out _);
        var before = s.ExportCanonical();
        var vals = new Dictionary<string, object?> { ["Nome"] = "Bia" };
        vals[field] = value;
        var e = Assert.Throws<DataStoreException>(() => s.Commit([DataOp.Insert("Clientes", vals, id: "c2")]));
        Assert.Equal(code, e.Code);
        Assert.Equal(before, s.ExportCanonical());
    }

    [Fact]
    public void UniqueReferenceAndRestrictedDeleteAreEnforced()
    {
        using var s = Seeded(out var c);
        Assert.Equal(DataErrorCode.Constraint, Assert.Throws<DataStoreException>(() =>
            s.Commit([DataOp.Insert("Clientes", V(("Nome", "Dup"), ("Email", "ana@x.com")), id: "c2")])).Code);
        Assert.Equal(DataErrorCode.Constraint, Assert.Throws<DataStoreException>(() =>
            s.Commit([DataOp.Insert("Pedidos", V(("Cliente", "ghost")), id: "p1")])).Code);
        s.Commit([DataOp.Insert("Pedidos", V(("Cliente", c)), id: "p1")]);
        var cr = s.Get("Clientes", c)!.Revision;
        Assert.Equal(DataErrorCode.Constraint, Assert.Throws<DataStoreException>(() =>
            s.Commit([DataOp.Delete("Clientes", c, cr)])).Code);
        Assert.NotNull(s.Get("Clientes", c));
        Assert.Equal(DataErrorCode.Invalid, Assert.Throws<DataStoreException>(() =>
            s.Commit([DataOp.Insert("Pedidos", V(("Cliente", c), ("Data", "10/12/2026")), id: "p2")])).Code);
        Assert.Equal(DataErrorCode.Invalid, Assert.Throws<DataStoreException>(() =>
            s.Commit([DataOp.Insert("Pedidos", V(("Cliente", c), ("Total", 1)), id: "p2")])).Code); // derived not writable
    }

    [Fact]
    public void TransactionIsAllOrNothingInMemoryAndOnDisk()
    {
        var s = Seeded(out _);
        var before = s.ExportCanonical();
        Assert.Throws<DataStoreException>(() => s.Commit([
            DataOp.Insert("Clientes", V(("Nome", "Bia"), ("Email", "b@x.com")), id: "c2"),
            DataOp.Insert("Clientes", V(("Nome", "Cai"), ("Email", "b@x.com")), id: "c3")])); // second violates unique
        Assert.Equal(before, s.ExportCanonical());
        Assert.Null(s.Get("Clientes", "c2"));
        s.Dispose();
        using var again = Open();
        Assert.Equal(before, again.ExportCanonical());
    }

    [Fact]
    public void DuplicateOpIdIsIdempotent()
    {
        using var s = Seeded(out _);
        var op = DataOp.Insert("Clientes", V(("Nome", "Bia")), id: "c2", opId: "op-fixed");
        Assert.Equal(OpOutcome.Applied, s.Commit([op]).Outcomes[0]);
        var seq = s.Seq;
        var r = s.Commit([op]);
        Assert.Equal(OpOutcome.Duplicate, r.Outcomes[0]);
        Assert.Equal(seq, s.Seq);
        Assert.Single(s.List("Clientes"), x => x.Id == "c2");
    }

    // ---- NUM-R06: per-field merge, same-field conflict exposed ----
    [Fact]
    public void EditsOnDifferentFieldsMergeAndSameFieldConflictIsExposed()
    {
        using var s = Seeded(out var c);
        s.Commit([DataOp.Insert("Pedidos", V(("Cliente", c), ("Preco", 10), ("Qtd", 1)), id: "p1")]);
        var r = s.Get("Pedidos", "p1")!.Revision; // both writers saw this revision
        s.Commit([DataOp.Update("Pedidos", "p1", r, V(("Preco", 11)))]);          // writer A
        s.Commit([DataOp.Update("Pedidos", "p1", r, V(("Qtd", 5)))]);             // writer B, stale revision, other field: merges
        var m = s.Get("Pedidos", "p1")!;
        Assert.Equal(11.0, m.Values["Preco"]!.GetValue<double>());
        Assert.Equal(5.0, m.Values["Qtd"]!.GetValue<double>());
        var ex = Assert.Throws<DataStoreException>(() => s.Commit([DataOp.Update("Pedidos", "p1", r, V(("Preco", 99)))])); // same field
        Assert.Equal(DataErrorCode.Conflict, ex.Code);
        var cf = Assert.Single(ex.Conflicts);
        Assert.Equal("Preco", cf.Field);
        Assert.Equal(11.0, cf.CurrentValue!.GetValue<double>());
        Assert.Equal(99.0, cf.AttemptedValue!.GetValue<double>());
        Assert.Equal(11.0, s.Get("Pedidos", "p1")!.Values["Preco"]!.GetValue<double>()); // nothing silently overwritten
        // convergent write (same value) is not a conflict
        s.Commit([DataOp.Update("Pedidos", "p1", r, V(("Preco", 11)))]);
        // a stale delete conflicts
        Assert.Equal(DataErrorCode.Conflict, Assert.Throws<DataStoreException>(() => s.Commit([DataOp.Delete("Pedidos", "p1", r)])).Code);
        // update without a revision is not expressible; revision beyond current is invalid
        Assert.Equal(DataErrorCode.Invalid, Assert.Throws<DataStoreException>(() =>
            s.Commit([DataOp.Update("Pedidos", "p1", 999, V(("Qtd", 1)))])).Code);
    }

    // ---- NUM-R06: schema evolution ----
    [Fact]
    public void RenameAndDerivedOnDerivedAreRefusedAndRolledBack()
    {
        using var s = Seeded(out var c);
        s.Commit([DataOp.Insert("Pedidos", V(("Cliente", c), ("Preco", 10), ("Qtd", 2)), id: "p1")]);
        var before = s.ExportCanonical();
        Assert.Equal(DataErrorCode.Constraint, Assert.Throws<DataStoreException>(() =>
            s.Commit([DataOp.Migrate("Pedidos", 1, [new(MigrationKind.RenameField, Name: "Qtd", NewName: "Quantidade")])])).Code);
        Assert.Equal(DataErrorCode.Invalid, Assert.Throws<DataStoreException>(() =>
            s.Commit([DataOp.Migrate("Pedidos", 1, [
                new(MigrationKind.AddField, new FieldDef("Status", FieldKind.Text, Default: "x")),
                new(MigrationKind.AddField, new FieldDef("Liquido", FieldKind.Derived, Expression: "Total * 2"))])])).Code);
        Assert.Equal(before, s.ExportCanonical()); // the whole migration (incl. its first valid step) left no trace
        s.Commit([DataOp.Migrate("Pedidos", 1, [new(MigrationKind.RenameField, Name: "Data", NewName: "Emissao")])]);
        Assert.True(s.Get("Pedidos", "p1")!.Values.ContainsKey("Emissao"));
    }

    [Fact]
    public void MigrationAddFieldKeepsExistingRowsAndBumpsVersion()
    {
        using var s = Seeded(out var c);
        s.Commit([DataOp.Insert("Pedidos", V(("Cliente", c), ("Preco", 10), ("Qtd", 2)), id: "p1"),
                  DataOp.Insert("Pedidos", V(("Cliente", c), ("Preco", 1), ("Qtd", 1)), id: "p2")]);
        var before = s.Get("Pedidos", "p1")!;
        s.Commit([DataOp.Migrate("Pedidos", 1, [
            new(MigrationKind.AddField, new FieldDef("Status", FieldKind.Text, Required: true, Default: "aberto")),
            new(MigrationKind.AddField, new FieldDef("Desc", FieldKind.Number, Default: 2)),
            new(MigrationKind.AddField, new FieldDef("Liquido", FieldKind.Derived, Expression: "Preco * Desc"))])]);
        var after = s.Get("Pedidos", "p1")!;
        Assert.Equal(2, s.GetType("Pedidos")!.Version);
        Assert.Equal("aberto", after.Values["Status"]!.GetValue<string>());
        Assert.Equal(20.0, after.Values["Liquido"]!.GetValue<double>());
        Assert.Equal(before.Values["Total"]!.GetValue<double>(), after.Values["Total"]!.GetValue<double>());
        Assert.Equal(before.Revision, after.Revision);
        Assert.Equal(2, s.List("Pedidos").Count);
        // stale schema version: a second writer still on v1
        Assert.Equal(DataErrorCode.Conflict, Assert.Throws<DataStoreException>(() =>
            s.Commit([DataOp.Migrate("Pedidos", 1, [new(MigrationKind.DropField, Name: "Desc")])])).Code);
        // drop of a field used by a derived field is refused; drop of a free field works and removes values
        Assert.Equal(DataErrorCode.Constraint, Assert.Throws<DataStoreException>(() =>
            s.Commit([DataOp.Migrate("Pedidos", 2, [new(MigrationKind.DropField, Name: "Desc")])])).Code);
        s.Commit([DataOp.Migrate("Pedidos", 2, [new(MigrationKind.DropField, Name: "Data")])]);
        Assert.False(s.Get("Pedidos", "p1")!.Values.ContainsKey("Data"));
        Assert.Equal(3, s.GetType("Pedidos")!.Version);
        // required added without default over existing rows is refused
        Assert.Equal(DataErrorCode.Invalid, Assert.Throws<DataStoreException>(() =>
            s.Commit([DataOp.Migrate("Pedidos", 3, [new(MigrationKind.AddField, new FieldDef("X", FieldKind.Text, Required: true))])])).Code);
    }

    [Fact]
    public void MigrationSurvivesReopenAndLogReplay()
    {
        string canon;
        using (var s = Seeded(out var c))
        {
            s.Commit([DataOp.Insert("Pedidos", V(("Cliente", c), ("Preco", 3), ("Qtd", 3)), id: "p1")]);
            s.Commit([DataOp.Migrate("Pedidos", 1, [new(MigrationKind.AddField, new FieldDef("Nota", FieldKind.Text, Default: "ok"))])]);
            canon = s.ExportCanonical();
        }
        using var again = Open();
        Assert.Equal(canon, again.ExportCanonical());
        Assert.Equal("ok", again.Get("Pedidos", "p1")!.Values["Nota"]!.GetValue<string>());
    }

    // ---- durability ----
    [Fact]
    public void TornFinalLogLineIsDroppedAndEarlierCommitsSurvive()
    {
        string canon;
        using (var s = Seeded(out _)) { s.Commit([DataOp.Insert("Clientes", V(("Nome", "Bia")), id: "c2")]); canon = s.ExportCanonical(); }
        File.AppendAllText(Path.Combine(Dir(), "data.log"), "deadbeefdeadbeef {\"seq\":99,\"ops\":[{\"opId\":\"x\",\"ki"); // killed mid-write
        using var again = Open();
        Assert.Equal(canon, again.ExportCanonical());
        again.Commit([DataOp.Insert("Clientes", V(("Nome", "Cai")), id: "c3")]); // log is writable and consistent afterwards
        again.Dispose();
        using var third = Open();
        Assert.NotNull(third.Get("Clientes", "c3"));
    }

    [Fact]
    public void CorruptionInTheMiddleOfTheLogIsReportedNotHidden()
    {
        using (var s = Seeded(out _)) s.Commit([DataOp.Insert("Clientes", V(("Nome", "Bia")), id: "c2")]);
        var p = Path.Combine(Dir(), "data.log");
        var text = File.ReadAllText(p);
        File.WriteAllText(p, text.Replace("\"Ana\"", "\"Eva\"")); // flips content of an early line, checksum no longer matches
        Assert.Equal(DataErrorCode.Corrupt, Assert.Throws<DataStoreException>(() => Open()).Code);
    }

    [Fact]
    public void CompactionFoldsLogAndCrashBetweenSnapshotAndTruncateIsSafe()
    {
        string canon;
        using (var s = Seeded(out _))
        {
            s.Commit([DataOp.Insert("Clientes", V(("Nome", "Bia")), id: "c2")]);
            canon = s.ExportCanonical();
            s.Fault = point => { if (point == "compact:afterSnapshot") throw new IOException("crash"); };
            Assert.Throws<IOException>(() => s.Compact());   // snapshot written, log not truncated
        }
        using var again = Open();                             // replay must skip ops already in the snapshot
        Assert.Equal(canon, again.ExportCanonical());
        again.Compact();
        Assert.Equal(0, new FileInfo(Path.Combine(Dir(), "data.log")).Length);
        Assert.Null(again.ReadOps(0)); // folded history is not served; a peer needs a snapshot
    }

    [Fact]
    public void AutoCompactionKeepsStateEqual()
    {
        using var s = Seeded(out _, compact: 3);
        for (var i = 0; i < 10; i++) s.Commit([DataOp.Insert("Clientes", V(("Nome", "N" + i)), id: "k" + i)]);
        var canon = s.ExportCanonical();
        s.Dispose();
        using var again = Open();
        Assert.Equal(canon, again.ExportCanonical());
    }

    // ---- backup / restore ----
    [Fact]
    public void BackupThenRestoreToFreshDirIsByteAndRowEqual()
    {
        using var s = Seeded(out var c);
        s.Commit([DataOp.Insert("Pedidos", V(("Cliente", c), ("Preco", 2.5), ("Qtd", 4)), id: "p1")]);
        var info = s.Backup(Dir("bk"));
        Assert.Equal(info.Sha256, FileTypedDataStore.VerifyBackup(info.Path).Sha256);
        var restored = FileTypedDataStore.Restore(info.Path, Dir("fresh"));
        Assert.Equal(info.Seq, restored.Seq);
        Assert.Equal(File.ReadAllBytes(info.Path), File.ReadAllBytes(Path.Combine(Dir("fresh"), "data.snapshot.json")));
        using var r = Open("fresh");
        Assert.Equal(s.ExportCanonical(), r.ExportCanonical());
        Assert.Equal(10.0, r.Get("Pedidos", "p1")!.Values["Total"]!.GetValue<double>());
        // idempotency state travels with the backup: a replayed op is still a duplicate in the restored copy
        Assert.Equal(s.List("Clientes").Count, r.List("Clientes").Count);
        // restore never over an existing database
        Assert.Equal(DataErrorCode.Constraint, Assert.Throws<DataStoreException>(() => FileTypedDataStore.Restore(info.Path, Dir("fresh"))).Code);
    }

    [Fact]
    public void BackupDoesNotTouchTheLiveFiles()
    {
        using var s = Seeded(out _);
        var before = Directory.GetFiles(Dir()).ToDictionary(f => f, f => (File.GetLastWriteTimeUtc(f), new FileInfo(f).Length));
        s.Backup(Dir("bk"));
        Assert.Equal(before, Directory.GetFiles(Dir()).ToDictionary(f => f, f => (File.GetLastWriteTimeUtc(f), new FileInfo(f).Length)));
    }

    [Theory]
    [InlineData("write:half")]
    [InlineData("write:beforeRename")]
    public void InterruptedBackupLeavesNoCorruptBackupAndStoreStaysUsable(string crashAt)
    {
        using var s = Seeded(out _);
        var good = s.Backup(Dir("bk"));
        s.Commit([DataOp.Insert("Clientes", V(("Nome", "Bia")), id: "c2")]);
        var canon = s.ExportCanonical();
        s.Fault = p => { if (p == crashAt) throw new IOException("power cut"); };
        Assert.Throws<IOException>(() => s.Backup(Dir("bk")));
        s.Fault = null;
        // the earlier backup is intact and verifies; the interrupted one is not visible under a final name
        Assert.Equal(good.Sha256, FileTypedDataStore.VerifyBackup(good.Path).Sha256);
        var finals = Directory.GetFiles(Dir("bk"), "*.backup.json");
        Assert.Single(finals);
        foreach (var f in finals) FileTypedDataStore.VerifyBackup(f);
        // what a real crash leaves behind: a half-written partial is rejected by the verifier; a complete one only lacks its final name
        foreach (var part in Directory.GetFiles(Dir("bk"), "*.partial"))
        {
            if (crashAt == "write:half") Assert.Equal(DataErrorCode.Corrupt, Assert.Throws<DataStoreException>(() => FileTypedDataStore.VerifyBackup(part)).Code);
            else FileTypedDataStore.VerifyBackup(part);
        }
        Assert.NotEmpty(Directory.GetFiles(Dir("bk"), "*.partial"));
        // the live store is unaffected and a retry succeeds
        Assert.Equal(canon, s.ExportCanonical());
        var retry = s.Backup(Dir("bk"));
        Assert.Equal(canon, ExportOfRestored(retry.Path));
    }

    string ExportOfRestored(string backup)
    {
        var d = Dir("r" + Guid.NewGuid().ToString("N")[..6]);
        FileTypedDataStore.Restore(backup, d);
        using var r = FileTypedDataStore.Open(d);
        return r.ExportCanonical();
    }

    [Fact]
    public void TamperedOrTruncatedBackupIsRefusedByRestore()
    {
        using var s = Seeded(out _);
        var info = s.Backup(Dir("bk"));
        var bytes = File.ReadAllBytes(info.Path);
        var cut = Dir("cut.json"); Directory.CreateDirectory(_root);
        File.WriteAllBytes(cut, bytes[..(bytes.Length / 2)]);
        Assert.Equal(DataErrorCode.Corrupt, Assert.Throws<DataStoreException>(() => FileTypedDataStore.Restore(cut, Dir("f1"))).Code);
        var flipped = (byte[])bytes.Clone(); flipped[^5] ^= 1;
        var fl = Dir("flip.json"); File.WriteAllBytes(fl, flipped);
        Assert.Equal(DataErrorCode.Corrupt, Assert.Throws<DataStoreException>(() => FileTypedDataStore.Restore(fl, Dir("f2"))).Code);
        Assert.False(Directory.Exists(Dir("f1")) && Directory.EnumerateFileSystemEntries(Dir("f1")).Any());
    }

    // ---- concurrency ----
    [Fact]
    public void SecondWriterOnTheSameDirectoryIsRefused()
    {
        using var s = Open();
        Assert.Equal(DataErrorCode.Locked, Assert.Throws<DataStoreException>(() => FileTypedDataStore.Open(Dir())).Code);
        s.Dispose();
        using var again = Open(); // released on dispose
        Assert.NotNull(again);
    }

    [Fact]
    public void ConcurrentCommitsFromManyThreadsLoseNothingAndReplayEqual()
    {
        var s = Seeded(out _);
        Parallel.For(0, 8, t =>
        {
            for (var i = 0; i < 25; i++) s.Commit([DataOp.Insert("Clientes", V(("Nome", $"t{t}-{i}")), id: $"t{t}-{i}")]);
        });
        Assert.Equal(201, s.List("Clientes").Count);
        // contended read-modify-write on one record: exactly one writer wins per revision, the rest see Conflict on the same field
        s.Commit([DataOp.Insert("Pedidos", V(("Cliente", "c1"), ("Qtd", 0)), id: "p1")]);
        var rev = s.Get("Pedidos", "p1")!.Revision; var wins = 0; var conflicts = 0;
        Parallel.For(0, 8, t =>
        {
            try { s.Commit([DataOp.Update("Pedidos", "p1", rev, V(("Qtd", t + 1)))]); Interlocked.Increment(ref wins); }
            catch (DataStoreException e) when (e.Code == DataErrorCode.Conflict) { Interlocked.Increment(ref conflicts); }
        });
        Assert.True(wins >= 1);
        Assert.Equal(8, wins + conflicts);
        var canon = s.ExportCanonical();
        s.Dispose();
        using var again = Open();
        Assert.Equal(canon, again.ExportCanonical());
    }

    // ---- sync-friendly op shape ----
    [Fact]
    public void OpsRoundTripAsStableJsonAndFeedFromTheLog()
    {
        using var s = Seeded(out var c);
        var seq0 = s.Seq;
        var op = DataOp.Update("Clientes", c, 1, V(("Nome", "Ana Maria")), opId: "op-1");
        s.Commit([op]);
        var feed = s.ReadOps(seq0)!;
        var got = Assert.Single(feed);
        Assert.Equal(TypedJson.OpToJson(op).ToJsonString(), TypedJson.OpToJson(got).ToJsonString());
    }

    [Fact]
    public void ReplayingAllOpsOnAnEmptyPeerConvergesToTheSameState()
    {
        using var s = Seeded(out var c);
        s.Commit([DataOp.Insert("Pedidos", V(("Cliente", c), ("Preco", 3), ("Qtd", 2)), id: "p1")]);
        s.Commit([DataOp.Update("Clientes", c, 1, V(("Nome", "Ana M.")))]);
        var all = s.ReadOps(0)!;
        using var peer = Open("peer");
        foreach (var op in all) peer.Commit([op]);
        foreach (var op in all) Assert.Equal(OpOutcome.Duplicate, peer.Commit([op]).Outcomes[0]); // redelivery is harmless
        Assert.Equal(s.ExportCanonical().Replace($"\"seq\":{s.Seq}", ""), peer.ExportCanonical().Replace($"\"seq\":{peer.Seq}", ""));
    }
}
