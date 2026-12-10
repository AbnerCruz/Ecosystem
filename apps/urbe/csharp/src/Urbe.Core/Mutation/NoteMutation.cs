using System.Security.Cryptography;
using System.Text;

namespace Urbe.Core.Mutation;

/// <summary>Who asks for a change to a note. The kind decides the authorship rule; the name becomes the author of the kept version.</summary>
public enum MutationActorKind
{
    /// <summary>The person, through the editor or the Explorer.</summary>
    Person,
    /// <summary>A plugin (native or from the vault), identified by its id.</summary>
    Plugin,
    /// <summary>The Assistente (an agent, by its name).</summary>
    Assistant
}

public sealed record MutationActor(MutationActorKind Kind, string Name)
{
    public static MutationActor Person { get; } = new(MutationActorKind.Person, "");
    public static MutationActor Plugin(string id) => new(MutationActorKind.Plugin, id);
    public static MutationActor Assistant(string? agent) => new(MutationActorKind.Assistant, string.IsNullOrWhiteSpace(agent) ? "assistente" : agent);

    /// <summary>The "by" of the version kept in "Versões anteriores": none for the person, "plugin:id" for a plugin, the agent's name for the Assistente.</summary>
    public string? HistoryBy => Kind switch
    {
        MutationActorKind.Person => null,
        MutationActorKind.Plugin => "plugin:" + Name,
        _ => Name
    };
}

/// <summary>How a write relates to the note's existence.</summary>
public enum MutationMode
{
    /// <summary>Saves the note when it exists, creates it when it does not (what a plugin's write has always meant).</summary>
    Upsert,
    /// <summary>The note must not exist yet.</summary>
    Create,
    /// <summary>The note must already exist.</summary>
    Update
}

/// <summary>
/// One request to write a note's text. <see cref="ExpectedRevision"/> (<see cref="NoteRevision.Of"/> of the text the
/// caller read) turns on the conflict guard: the write is refused when the note is not that text any more.
/// <see cref="SealsManagedByEngine"/>: the caller composed the authorship seals with <see cref="AiAuthorship"/> (the
/// Assistente's engine), so the person's seal guard does not apply. <see cref="ExpectedUndoContent"/>: the exact text a
/// verified undo is allowed to replace.
/// </summary>
public sealed record NoteMutation(string Path, string Content, MutationActor Actor, MutationMode Mode = MutationMode.Upsert,
    string? ExpectedRevision = null, bool SealsManagedByEngine = false, string? ExpectedUndoContent = null);

public enum MutationKind { Created, Saved, Trashed }

/// <summary>What happened, as every caller's change is recorded: the same shape whoever asked.</summary>
public sealed record MutationRecord(string Path, string? DocumentId, MutationKind Kind, MutationActor Actor, string Revision, long At, bool VersionKept);

public enum MutationRefusal { ReadOnly, InvalidPath, AlreadyExists, NotFound, StaleRevision, ProtectedAuthorship }

/// <summary>A change that was refused before anything was written (the note on disk is untouched).</summary>
public sealed class NoteMutationException(MutationRefusal reason, string message) : InvalidOperationException(message)
{
    public MutationRefusal Reason { get; } = reason;
}

/// <summary>The identity of a note's text for the conflict guard: SHA-256 of its UTF-8 bytes, in hex.</summary>
public static class NoteRevision
{
    public static string Of(string? content) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content ?? ""))).ToLowerInvariant();
}
