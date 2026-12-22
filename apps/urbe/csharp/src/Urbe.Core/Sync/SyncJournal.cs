using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Urbe.Core.Assistant;

namespace Urbe.Core.Sync;

/// <summary>The whole sync state of one replica; one file, so cursor, known revisions and pending work commit together.</summary>
public sealed class SyncJournalState
{
    public int Version { get; set; } = SyncJournal.Version;
    public string ReplicaId { get; set; } = "";
    public string? Owner { get; set; }
    public string? Cursor { get; set; }
    public Dictionary<string, NoteSyncState> Notes { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, IncomingDelta> Incoming { get; set; } = new(StringComparer.Ordinal);
    public List<SyncOperation> Ops { get; set; } = [];
    // Optional and local only. Never a pending operation until the vault confirms the move.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AccountNoteMove? PreparedMove { get; set; }

    public SyncJournalState Clone() => SyncJournal.Parse(SyncJournal.Serialize(this));

    internal void Validate()
    {
        if (Version != SyncJournal.Version) throw new InvalidDataException("versão");
        if (string.IsNullOrEmpty(ReplicaId) || Notes is null || Incoming is null || Ops is null) throw new InvalidDataException("campos ausentes");
        if (Owner is not null && !IsHash(Owner)) throw new InvalidDataException("titular");
        foreach (var (id, note) in Notes)
            if (string.IsNullOrEmpty(id) || note is null || !IsHash(note.Revision) || string.IsNullOrEmpty(note.Path)
                || (note.DeletedFrom != null && (!note.Deleted || !IsHash(note.DeletedFrom)))) throw new InvalidDataException("nota " + id);
        foreach (var (id, delta) in Incoming)
            if (string.IsNullOrEmpty(id) || delta is null || !IsHash(delta.Revision) || string.IsNullOrEmpty(delta.Path)
                || (delta.Deleted == (delta.ContentHash is not null)) || (delta.ContentHash is not null && !IsHash(delta.ContentHash)))
                throw new InvalidDataException("delta " + id);
        if (PreparedMove is { } move && (Owner == null || move.OpId == Guid.Empty || string.IsNullOrEmpty(move.NoteId)
            || string.IsNullOrEmpty(move.DocumentId) || string.IsNullOrEmpty(move.From) || move.To == "" ||
            !IsHash(move.ContentHash) || Ops.Any(op => op?.OpId == move.OpId)))
            throw new InvalidDataException("movimento de nota");
        var seen = new HashSet<Guid>();
        foreach (var op in Ops)
        {
            if (op is null || op.OpId == Guid.Empty || !seen.Add(op.OpId) || string.IsNullOrEmpty(op.NoteId) || string.IsNullOrEmpty(op.Path)
                || !Enum.IsDefined(op.Kind) || !Enum.IsDefined(op.Status) || op.Attempts < 0
                || (op.BaseRevision is not null && !IsHash(op.BaseRevision))
                || (op.Kind == SyncOperationKind.Delete ? op.ContentHash is not null : !IsHash(op.ContentHash)))
                throw new InvalidDataException("operação");
        }
    }

    private static bool IsHash(string? value) => value is { Length: 64 } && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
}

/// <summary>
/// The durable sync journal (.urbe/sync/journal.json): pending operations, what this replica knows of each note, the
/// pull cursor. The host gives it a storage rooted at <c>.urbe/sync</c> (<see cref="FolderAssistantStorage"/>: temp file
/// and move). Every commit is verified by reading it back, so a failed write is an error, never silent memory-only state.
/// Nothing is written until the first commit, so a vault that never syncs gets no file.
/// </summary>
public sealed class SyncJournal
{
    public const int Version = 1;
    public const string FileName = "journal.json";
    private const string PayloadPrefix = "payload-";
    private const string CorruptPrefix = "journal.corrupt-";

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    private readonly IAssistantStorage _storage;

    private SyncJournal(IAssistantStorage storage, SyncJournalState state) { _storage = storage; State = state; }

    public SyncJournalState State { get; private set; }

    internal static string Serialize(SyncJournalState state) => JsonSerializer.Serialize(state, Json);

    internal static SyncJournalState Parse(string text)
    {
        var state = JsonSerializer.Deserialize<SyncJournalState>(text, Json) ?? throw new InvalidDataException("vazio");
        state.Validate();
        return state;
    }

    public static SyncJournal Open(IAssistantStorage storage)
    {
        ArgumentNullException.ThrowIfNull(storage);
        var exists = storage.List().Contains(FileName, StringComparer.Ordinal);
        var text = storage.Read(FileName);
        if (!exists) return new SyncJournal(storage, new SyncJournalState { ReplicaId = Guid.NewGuid().ToString("N") });
        // present but unreadable is an IO problem: never treated as an empty journal (that would lose pending work)
        if (text is null) throw new IOException("Não foi possível ler o diário de sincronização; nada foi alterado.");
        try { return new SyncJournal(storage, Parse(text)); }
        catch (Exception e) when (e is JsonException or InvalidDataException)
        {
            if (e is JsonException || !TryVersion(text, out var found) || found <= Version) throw Quarantine(storage, text, e.Message);
            throw new SyncJournalVersionException(found);
        }
    }

    private static bool TryVersion(string text, out int version)
    {
        version = 0;
        try
        {
            using var doc = JsonDocument.Parse(text);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("version", out var v) && v.TryGetInt32(out version);
        }
        catch (JsonException) { return false; }
    }

    private static SyncJournalCorruptException Quarantine(IAssistantStorage storage, string text, string reason)
    {
        var name = CorruptPrefix + SyncRevision.Hex(Encoding.UTF8.GetBytes(text))[..16] + ".json";
        if (storage.Read(name) != text)
        {
            storage.Write(name, text);
            if (storage.Read(name) != text) throw new IOException("Não foi possível guardar a cópia do diário corrompido; o original não foi alterado.");
        }
        return new SyncJournalCorruptException(name, reason);
    }

    /// <summary>After <see cref="SyncJournalCorruptException"/>: sets the corrupt file aside (its copy was already kept) so a new journal can start.</summary>
    public static void ResetAfterCorruption(IAssistantStorage storage)
    {
        var text = storage.Read(FileName);
        if (text is null) return;
        try { Parse(text); throw new InvalidOperationException("O diário não está corrompido."); }
        catch (Exception e) when (e is JsonException or InvalidDataException)
        {
            // a journal of a newer app is not corrupt: it is never set aside
            if (e is InvalidDataException && TryVersion(text, out var found) && found > Version) throw new SyncJournalVersionException(found);
        }
        _ = Quarantine(storage, text, "reinício");
        storage.Delete(FileName);
        if (storage.Read(FileName) is not null) throw new IOException("Não foi possível afastar o diário corrompido.");
    }

    /// <summary>Writes <paramref name="next"/> and verifies it; only then does it become the state.</summary>
    public void Commit(SyncJournalState next)
    {
        next.Validate();
        var text = Serialize(next);
        _storage.Write(FileName, text);
        if (_storage.Read(FileName) != text) throw new IOException("Não foi possível gravar o diário de sincronização.");
        State = next;
        CollectPayloads();
    }

    public string WritePayload(string content)
    {
        var hash = SyncRevision.HashContent(content);
        var name = PayloadPrefix + hash + ".txt";
        if (_storage.Read(name) != content)
        {
            _storage.Write(name, content);
            if (_storage.Read(name) != content) throw new IOException("Não foi possível gravar o conteúdo pendente de sincronização.");
        }
        return hash;
    }

    public string ReadPayload(string hash)
    {
        var content = _storage.Read(PayloadPrefix + hash + ".txt") ?? throw new InvalidDataException("Conteúdo pendente de sincronização ausente: " + hash);
        if (SyncRevision.HashContent(content) != hash) throw new InvalidDataException("Conteúdo pendente de sincronização alterado: " + hash);
        return content;
    }

    private void CollectPayloads()
    {
        var keep = State.Ops.Select(o => o.ContentHash).Concat(State.Incoming.Values.Select(i => i.ContentHash)).OfType<string>().ToHashSet(StringComparer.Ordinal);
        foreach (var name in _storage.List().ToList())
            if (name.StartsWith(PayloadPrefix, StringComparison.Ordinal) && name.EndsWith(".txt", StringComparison.Ordinal)
                && !keep.Contains(name[PayloadPrefix.Length..^4]))
                _storage.Delete(name);
    }
}
