using System.Text.Json.Nodes;

namespace Urbe.Core.Data.Typed;

/// <summary>NUM-R06/R12: the kind of a field of a user-created type. Derived fields are computed on read, never stored.</summary>
public enum FieldKind { Text, Number, Boolean, Date, Reference, Derived }

/// <summary>A typed field. <c>RefType</c> for Reference; <c>Expression</c> for Derived (e.g. <c>preco * quantidade</c>).</summary>
public sealed record FieldDef(
    string Name, FieldKind Kind, bool Required = false, bool Unique = false,
    string? RefType = null, string? Expression = null, object? Default = null);

/// <summary>A user-created type. <c>Version</c> starts at 1 and grows by one per migration.</summary>
public sealed record TypeDef(string Name, int Version, IReadOnlyList<FieldDef> Fields);

/// <summary>A read-only view of an entity. <c>Values</c> include derived fields; <c>FieldRevisions</c> say when each stored field last changed.</summary>
public sealed record EntityView(
    string Type, string Id, long Revision,
    IReadOnlyDictionary<string, JsonNode?> Values,
    IReadOnlyDictionary<string, long> FieldRevisions);

public enum MigrationKind { AddField, DropField, RenameField }

/// <summary>One step of a versioned schema evolution of a type. AddField of a Required field needs a Default.</summary>
public sealed record MigrationStep(MigrationKind Kind, FieldDef? Field = null, string? Name = null, string? NewName = null);

public enum OpKind { CreateType, MigrateType, Insert, Update, Delete }

/// <summary>
/// A typed operation: the only way data changes (UI, assistants and plugins would all use it) and the shape that could
/// ride a sync record later. <c>OpId</c> makes replays idempotent; <c>ExpectedRevision</c> is the entity revision the
/// writer last saw (Update/Delete); <c>ExpectedVersion</c> is the type version it last saw (MigrateType).
/// </summary>
public sealed record DataOp(
    string OpId, OpKind Kind, string Type, string? Id = null,
    long? ExpectedRevision = null, int? ExpectedVersion = null,
    TypeDef? TypeDef = null, IReadOnlyList<MigrationStep>? Steps = null,
    IReadOnlyDictionary<string, object?>? Values = null)
{
    public static string NewId() => Guid.NewGuid().ToString("N");
    public static DataOp CreateType(TypeDef def, string? opId = null) => new(opId ?? NewId(), OpKind.CreateType, def.Name, TypeDef: def);
    public static DataOp Migrate(string type, int expectedVersion, IReadOnlyList<MigrationStep> steps, string? opId = null) =>
        new(opId ?? NewId(), OpKind.MigrateType, type, ExpectedVersion: expectedVersion, Steps: steps);
    public static DataOp Insert(string type, IReadOnlyDictionary<string, object?> values, string? id = null, string? opId = null) =>
        new(opId ?? NewId(), OpKind.Insert, type, id ?? NewId(), Values: values);
    public static DataOp Update(string type, string id, long expectedRevision, IReadOnlyDictionary<string, object?> changes, string? opId = null) =>
        new(opId ?? NewId(), OpKind.Update, type, id, ExpectedRevision: expectedRevision, Values: changes);
    public static DataOp Delete(string type, string id, long expectedRevision, string? opId = null) =>
        new(opId ?? NewId(), OpKind.Delete, type, id, ExpectedRevision: expectedRevision);
}

public enum DataErrorCode { Invalid, NotFound, Constraint, Conflict, Locked, Corrupt, Io }

/// <summary>A same-field conflict, exposed instead of silently resolved (NUM-R06).</summary>
public sealed record FieldConflict(string Type, string Id, string Field, long ExpectedRevision, long FieldRevision, JsonNode? CurrentValue, JsonNode? AttemptedValue);

public class DataStoreException(DataErrorCode code, string message, IReadOnlyList<FieldConflict>? conflicts = null, Exception? inner = null)
    : Exception(message, inner)
{
    public DataErrorCode Code { get; } = code;
    public IReadOnlyList<FieldConflict> Conflicts { get; } = conflicts ?? [];
}

public enum OpOutcome { Applied, Duplicate }

/// <summary>Result of an accepted transaction: the sequence it was logged at (0 when all ops were duplicates).</summary>
public sealed record CommitResult(long Seq, IReadOnlyList<OpOutcome> Outcomes);

public sealed record BackupInfo(string Path, long Seq, string Sha256, int Types, int Entities);

/// <summary>
/// The typed data store of Numa (NUM-R06/R12). No UI, no host: Core only. The store is authoritative only for the
/// records that live in it; notes stay Markdown files. See DATA.md and ADR-0055.
/// </summary>
public interface ITypedDataStore : IDisposable
{
    long Seq { get; }
    IReadOnlyList<TypeDef> Types { get; }
    TypeDef? GetType(string name);
    EntityView? Get(string type, string id);
    IReadOnlyList<EntityView> List(string type);
    /// <summary>Atomic: all ops are validated and applied, or none is and nothing is logged.</summary>
    CommitResult Commit(IReadOnlyList<DataOp> ops);
    /// <summary>Canonical text of the whole state (sorted, with revisions): equal text means equal data.</summary>
    string ExportCanonical();
    /// <summary>Backup by typed operation: serialises the in-memory state; never copies the live files.</summary>
    BackupInfo Backup(string directory);
    /// <summary>Ops logged after <paramref name="afterSeq"/>, or null if compaction already folded them into the snapshot.</summary>
    IReadOnlyList<DataOp>? ReadOps(long afterSeq);
}
