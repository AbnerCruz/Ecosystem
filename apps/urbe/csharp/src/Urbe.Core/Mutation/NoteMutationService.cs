namespace Urbe.Core.Mutation;

/// <summary>
/// What the vault gives the mutation service. The host (the app's vault session) owns the disk, the in-memory notes and
/// the history file; the service owns the rules and their order. There is deliberately no "delete" here: a note leaves
/// the vault only through <see cref="TrashAsync"/>.
/// </summary>
public interface INoteMutationHost
{
    /// <summary>A vault folder is open and may be written.</summary>
    bool Writable { get; }
    long NowMs { get; }
    /// <summary>The note's text as the vault holds it now, or null when there is no such note.</summary>
    string? PersistedContent(string path);
    string? DocumentId(string path);
    /// <summary>The "Versões anteriores" of the vault, or null when it cannot be written (a newer format was preserved).</summary>
    LegacyHistory? History { get; }
    void MarkHistoryDirty();
    Task PersistHistoryAsync();
    /// <summary>Rewrites an existing note on disk, verified; throws when the text is not there.</summary>
    Task WriteExistingAsync(string path, string content);
    /// <summary>Creates a new note on disk (and the folders above it), verified.</summary>
    Task CreateAsync(string path, string content);
    /// <summary>Moves the note to the trash (the trash first, then the file) and keeps its last text in the history; throws when it cannot.</summary>
    Task TrashAsync(string path);
    /// <summary>The disk holds the change: brings the in-memory notes (the documents, the library) up to date.</summary>
    void Applied(MutationRecord record, string content);
}

/// <summary>
/// The one path a note's text takes to the vault for the editor's invariants (NUM-R16): the change is checked (writable
/// vault, valid path, expected revision, protected authorship), written and verified by the host, and only then
/// recorded — one "Versões anteriores" entry under the caller's name, the in-memory notes brought up to date, the
/// record published on <see cref="Mutated"/>. A refusal or a failed write changes nothing. Used by plugins and the
/// Assistente; the editor keeps its own save (it records versions as the person types, see MUTATION.md).
/// </summary>
public sealed class NoteMutationService(INoteMutationHost host)
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Raised after a change is complete (disk, memory and history).</summary>
    public event Action<MutationRecord>? Mutated;

    public async Task<MutationRecord> ApplyAsync(NoteMutation request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Require(request.Path, request.Actor);
        await _gate.WaitAsync();
        try
        {
            var current = host.PersistedContent(request.Path);
            if (request.Mode == MutationMode.Create && current is not null)
                throw new NoteMutationException(MutationRefusal.AlreadyExists, "Já existe " + request.Path + ".");
            if (request.Mode == MutationMode.Update && current is null)
                throw new NoteMutationException(MutationRefusal.NotFound, "A nota " + request.Path + " não existe.");
            if (request.ExpectedRevision is not null && (current is null || !string.Equals(NoteRevision.Of(current), request.ExpectedRevision, StringComparison.Ordinal)))
                throw new NoteMutationException(MutationRefusal.StaleRevision, "A nota " + request.Path + " mudou desde que foi lida; leia de novo antes de alterar.");
            CheckAuthorship(request, current);

            if (current is null) await host.CreateAsync(request.Path, request.Content);
            else await host.WriteExistingAsync(request.Path, request.Content);

            // the disk holds it: now the memory and the history
            long now = host.NowMs;
            var id = host.DocumentId(request.Path);
            bool kept = false;
            if (current is not null && id is not null && host.History is { } history &&
                history.Capture(id, request.Path, current, request.Content, now, request.Actor.HistoryBy))
            {
                kept = true;
                host.MarkHistoryDirty();
            }
            var record = new MutationRecord(request.Path, id, current is null ? MutationKind.Created : MutationKind.Saved, request.Actor,
                NoteRevision.Of(request.Content), now, kept);
            host.Applied(record, request.Content);
            record = record with { DocumentId = host.DocumentId(request.Path) };
            await host.PersistHistoryAsync();
            Mutated?.Invoke(record);
            return record;
        }
        finally { _gate.Release(); }
    }

    /// <summary>Sends the note to the trash (never deletes it), refusing when the note is not the text the caller read.</summary>
    public async Task<MutationRecord> TrashAsync(string path, MutationActor actor, string? expectedRevision = null)
    {
        ArgumentNullException.ThrowIfNull(actor);
        Require(path, actor);
        await _gate.WaitAsync();
        try
        {
            var current = host.PersistedContent(path) ?? throw new NoteMutationException(MutationRefusal.NotFound, "A nota " + path + " não existe.");
            if (expectedRevision is not null && !string.Equals(NoteRevision.Of(current), expectedRevision, StringComparison.Ordinal))
                throw new NoteMutationException(MutationRefusal.StaleRevision, "A nota " + path + " mudou desde que foi lida; leia de novo antes de alterar.");
            var id = host.DocumentId(path);
            await host.TrashAsync(path);
            var record = new MutationRecord(path, id, MutationKind.Trashed, actor, NoteRevision.Of(current), host.NowMs, true);
            Mutated?.Invoke(record);
            return record;
        }
        finally { _gate.Release(); }
    }

    private void Require(string path, MutationActor actor)
    {
        if (!host.Writable)
            throw new NoteMutationException(MutationRefusal.ReadOnly, "O vault está só para leitura. Abra a pasta do seu vault para alterar notas.");
        // the storage reads a backslash as a separator and a drive letter as a root: judge the path the way the disk will
        var unified = (path ?? "").Replace('\\', '/');
        if (string.IsNullOrWhiteSpace(path) || unified.Split('/').Any(s => s is "" or "." or "..") || unified.Any(char.IsControl)
            || (unified.Length >= 2 && unified[1] == ':'))
            throw new NoteMutationException(MutationRefusal.InvalidPath, "Caminho inválido: " + path);
        // a plugin never writes the app's own data nor the plugins (it could install itself or others)
        if (actor.Kind == MutationActorKind.Plugin &&
            (unified.StartsWith(".urbe", StringComparison.OrdinalIgnoreCase) || unified.StartsWith(LegacyPlugins.Folder, StringComparison.OrdinalIgnoreCase)))
            throw new NoteMutationException(MutationRefusal.InvalidPath, "Caminho inválido para um plugin: " + path);
        if (unified.StartsWith(".urbe/", StringComparison.OrdinalIgnoreCase))
            throw new NoteMutationException(MutationRefusal.InvalidPath, "Caminho inválido: " + path);
    }

    /// <summary>
    /// The AI authorship seals are the app's. The person keeps the editor's guard (a verified undo of the exact previous
    /// AI text and a person's split or join of a block pass); a plugin may not create, replace, move or remove one; the
    /// Assistente's engine composes its own, and when it does not, it keeps the person's guard.
    /// </summary>
    private static void CheckAuthorship(NoteMutation r, string? current)
    {
        if (RefusesAuthorship(r.Path, current, r.Content, r.Actor.Kind, r.SealsManagedByEngine, r.ExpectedUndoContent))
            throw new NoteMutationException(MutationRefusal.ProtectedAuthorship, ProtectedAuthorshipMessage);
    }

    public const string ProtectedAuthorshipMessage =
        "A marca de autoria da IA é protegida pelo Numa. A alteração não foi salva; preserve o selo e edite somente o conteúdo.";

    /// <summary>
    /// The one authorship rule (NN-001): the service and the editor's own save ask it, so the two cannot drift apart.
    /// True when <paramref name="next"/> would drop, forge or move a seal the caller does not own.
    /// </summary>
    public static bool RefusesAuthorship(string path, string? current, string next, MutationActorKind actor, bool sealsManagedByEngine = false, string? expectedUndoContent = null)
    {
        if (!path.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) return false;
        return actor switch
        {
            MutationActorKind.Plugin => !NoteMarks.AllowsUserAuthorshipEdit(current, next),
            _ when sealsManagedByEngine => false,
            _ => current is not null && !NoteMarks.PreservesAiAuthorship(current, next) &&
                 next != AiAuthorship.Attribute(current, next, null) &&
                 !string.Equals(current, expectedUndoContent, StringComparison.Ordinal)
        };
    }
}
