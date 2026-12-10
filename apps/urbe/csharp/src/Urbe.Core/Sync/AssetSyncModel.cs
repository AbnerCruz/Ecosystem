using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Urbe.Core.Assistant;

namespace Urbe.Core.Sync;

public enum AssetKind { Folder, Attachment }

public enum AssetOpStatus
{
    /// <summary>Waiting to reach the authority.</summary>
    Pending,
    /// <summary>The authority had a different canonical state; nothing was lost (an attachment keeps its local bytes in a visible copy).</summary>
    Conflict,
    /// <summary>The authority refused it; kept for inspection.</summary>
    Rejected,
    /// <summary>The attachment is bigger than the server's maximum; looked at again whenever the server's limit is read.</summary>
    TooLarge
}

/// <summary>One file of the vault that sync treats as an attachment. <see cref="Stamp"/> (size and time where the host knows them) tells a changed file from a untouched one without reading it.</summary>
public sealed record AssetFileInfo(string Path, long Size, string? Stamp);

/// <summary>
/// The folders and attachments of the vault as the asset engine sees them. Every call is synchronous and idempotent where it can
/// be; none of them ever overwrites or removes something it was not asked to touch.
/// </summary>
public interface IAssetVault
{
    /// <summary>Every folder of the vault, empty ones too, without hidden ones.</summary>
    IReadOnlyList<string> Folders();
    /// <summary>Every attachment (a file that is not a note or a text document), without reading it.</summary>
    IReadOnlyList<AssetFileInfo> Files();
    byte[]? Read(string path);
    bool HasFolder(string path);
    void CreateFolder(string path);
    /// <summary>A same-parent rename of one folder (used for a change of case only).</summary>
    void RenameFolder(string from, string to);
    /// <summary>Removes the folder only when it holds nothing at all; false when it holds anything or is not there.</summary>
    bool RemoveFolderIfEmpty(string path);
    /// <summary>Creates a file that must not exist yet, with exactly these bytes, verified.</summary>
    void CreateFile(string path, byte[] bytes);
    void DeleteFile(string path);
    void MoveFile(string from, string to);
}

/// <summary>What this replica knows of one folder or attachment at the authority.</summary>
public sealed record AssetRecord(string Path, string Revision, bool Deleted, long Seq, string? Sha256, long Size, string? ManifestHash, string? Stamp);

public sealed record AssetOp(
    Guid OpId, AssetKind Entity, string Id, RecordPushKind Kind, string? BaseRevision, string Path, string? Sha256, long Size,
    AssetOpStatus Status, int Attempts, string? Outcome, int ChunksSent)
{
    public string ResultRevision() => Kind == RecordPushKind.Delete
        ? AssetRevision.Tombstone(Id)
        : Entity == AssetKind.Folder ? AssetRevision.Folder(Path) : AssetRevision.Attachment(Path, Sha256 ?? throw new InvalidDataException("Anexo sem hash."));
}

/// <summary>Something the person should know (a folder kept because it still holds files, a copy made to keep a file). Acknowledged by id.</summary>
public sealed record AssetNotice(Guid Id, string Message);

/// <summary>A delta that arrived and waits to be applied (it may need a download, or the item has local work first).</summary>
public sealed record AssetIncoming(AssetKind Entity, string Id, long Seq, string Revision, string? Key, bool Deleted, string? Body);

/// <summary>Revisions of folders and attachments: content addressed like the notes', so a chain of local changes predicts its own bases.</summary>
public static class AssetRevision
{
    public static string Folder(string path) => SyncRevision.Hex(Encoding.UTF8.GetBytes("numa-folder-rev-v1\0" + path));
    public static string Attachment(string path, string sha256) => SyncRevision.Hex(Encoding.UTF8.GetBytes("numa-att-rev-v1\0" + path + "\0" + sha256));
    public static string Tombstone(string id) => SyncRevision.Hex(Encoding.UTF8.GetBytes("numa-asset-tomb-v1\0" + id));
}

/// <summary>
/// An attachment is a manifest record (path as its key, content hash, size and the list of its chunks) plus content-addressed chunk
/// records of the type <see cref="BlobType"/>. The manifest is pushed only after every chunk was accepted, so a transfer that
/// stops half way is never referenced (NUM-R08); a receiver writes the file only after every chunk and the whole were verified.
/// </summary>
public sealed record AttachmentManifest(string Sha256, long Size, IReadOnlyList<string> Chunks)
{
    /// <summary>The largest raw chunk: 512 KiB, which is 700 KB of base64 text, inside the server's 1 MiB body.</summary>
    public const int DefaultChunkBytes = 512 * 1024;
    private const int ManifestOverhead = 256;
    private const int PerChunk = 64 + 3;   // "hex",

    /// <summary>The record type that holds the chunks of the content with this hash (the server filters pulls by type, so a receiver reads exactly what it needs).</summary>
    public static string BlobType(string sha256) => "numa.blob:" + sha256[..32];

    public static int ChunkBytes(long maxBodyBytes) => (int)Math.Max(3, Math.Min(DefaultChunkBytes, maxBodyBytes / 4 * 3));

    /// <summary>The largest attachment the server can take: the most chunks its manifest body can list, times the chunk size. Null body limit unknown never reaches here.</summary>
    public static long MaxAttachmentBytes(long maxBodyBytes)
    {
        var chunks = Math.Max(0, (maxBodyBytes - ManifestOverhead) / PerChunk);
        return chunks * ChunkBytes(maxBodyBytes);
    }

    public static IReadOnlyList<byte[]> Split(byte[] bytes, int chunkBytes)
    {
        var list = new List<byte[]>();
        for (int i = 0; i < bytes.Length; i += chunkBytes) list.Add(bytes.AsSpan(i, Math.Min(chunkBytes, bytes.Length - i)).ToArray());
        return list;
    }

    public static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    /// <summary>Deterministic JSON: the same attachment always gives the same body, so its hash can be remembered.</summary>
    public string ToBody() => "{\"v\":1,\"sha256\":\"" + Sha256 + "\",\"size\":" + Size + ",\"chunks\":[" + string.Join(",", Chunks.Select(c => "\"" + c + "\"")) + "]}";

    public static AttachmentManifest Parse(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.GetProperty("v").GetInt32() != 1) throw new SyncProtocolException("Versão de anexo desconhecida.");
            var sha = root.GetProperty("sha256").GetString();
            var size = root.GetProperty("size").GetInt64();
            var chunks = root.GetProperty("chunks").EnumerateArray().Select(c => c.GetString() ?? "").ToList();
            if (!IsHash(sha) || size < 0 || chunks.Any(c => !IsHash(c))) throw new SyncProtocolException("Manifesto de anexo inválido.");
            return new AttachmentManifest(sha!, size, chunks);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new SyncProtocolException("Manifesto de anexo ilegível: " + e.Message);
        }
    }

    public static bool IsHash(string? s) => s is { Length: 64 } && s.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
}

public sealed class AssetJournalState
{
    public int Version { get; set; } = AssetJournal.Version;
    public string ReplicaId { get; set; } = "";
    /// <summary>The pull cursor of each record type (folders, attachment manifests).</summary>
    public Dictionary<string, string> Cursors { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, AssetRecord> Folders { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, AssetRecord> Attachments { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, AssetIncoming> Incoming { get; set; } = new(StringComparer.Ordinal);
    public List<AssetOp> Ops { get; set; } = [];
    public List<AssetNotice> Notices { get; set; } = [];

    public AssetJournalState Clone() => AssetJournal.Parse(AssetJournal.Serialize(this));

    internal void Validate()
    {
        if (Version != AssetJournal.Version) throw new InvalidDataException("versão");
        if (string.IsNullOrEmpty(ReplicaId) || Cursors is null || Folders is null || Attachments is null || Incoming is null || Ops is null || Notices is null) throw new InvalidDataException("campos ausentes");
        var seen = new HashSet<Guid>();
        foreach (var op in Ops)
            if (op is null || op.OpId == Guid.Empty || !seen.Add(op.OpId) || string.IsNullOrEmpty(op.Id) || string.IsNullOrEmpty(op.Path)
                || !Enum.IsDefined(op.Kind) || !Enum.IsDefined(op.Status) || !Enum.IsDefined(op.Entity) || op.Attempts < 0)
                throw new InvalidDataException("operação");
    }
}

/// <summary>The durable state of folder and attachment sync (<c>.urbe/sync/assets.json</c>): the same verified write as the note journal.</summary>
public sealed class AssetJournal
{
    public const int Version = 1;
    public const string FileName = "assets.json";
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    private readonly IAssistantStorage _storage;
    private AssetJournal(IAssistantStorage storage, AssetJournalState state) { _storage = storage; State = state; }
    public AssetJournalState State { get; private set; }

    internal static string Serialize(AssetJournalState state) => JsonSerializer.Serialize(state, Json);

    internal static AssetJournalState Parse(string text)
    {
        var state = JsonSerializer.Deserialize<AssetJournalState>(text, Json) ?? throw new InvalidDataException("vazio");
        state.Validate();
        return state;
    }

    public static AssetJournal Open(IAssistantStorage storage, string? replicaId)
    {
        ArgumentNullException.ThrowIfNull(storage);
        if (!storage.List().Contains(FileName, StringComparer.Ordinal))
            return new AssetJournal(storage, new AssetJournalState { ReplicaId = replicaId ?? Guid.NewGuid().ToString("N") });
        var text = storage.Read(FileName) ?? throw new IOException("Não foi possível ler o diário de pastas e anexos; nada foi alterado.");
        try { return new AssetJournal(storage, Parse(text)); }
        catch (Exception e) when (e is JsonException or InvalidDataException)
        {
            // never read as empty (that would forget pending work); a copy is kept and the file left alone
            var name = "assets.corrupt-" + SyncRevision.Hex(Encoding.UTF8.GetBytes(text))[..16] + ".json";
            if (storage.Read(name) != text) storage.Write(name, text);
            throw new SyncJournalCorruptException(name, e.Message);
        }
    }

    public void Commit(AssetJournalState next)
    {
        next.Validate();
        var text = Serialize(next);
        _storage.Write(FileName, text);
        if (_storage.Read(FileName) != text) throw new IOException("Não foi possível gravar o diário de pastas e anexos.");
        State = next;
    }
}
