using System.Text.Json;

namespace Urbe.Core.Sync;

/// <summary>One native note write, with enough information to check its local bytes after reopening.</summary>
public sealed record NoteSaveAttempt(Guid Id, string Path, string ContentHash, bool Created)
{
    public bool Matches(string content) => ContentHash == SyncRevision.HashContent(content);
}

/// <summary>
/// A private record of a native write that may have succeeded before the account journal committed.
/// Holds only write metadata. The caller verifies the native file and owns delivery to the journal.
/// </summary>
public sealed class AccountNoteSaveIntent
{
    private static readonly object Gate = new();
    private readonly string _directory;
    private readonly string _owner;

    private sealed record IntentFile(string Owner, NoteSaveAttempt[] Attempts);

    public AccountNoteSaveIntent(string queueDirectory, string ownerIdentity)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(queueDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerIdentity);
        _owner = SyncRevision.HashContent(ownerIdentity);
        _directory = Path.Combine(Path.GetFullPath(queueDirectory), "note-save-intents", _owner);
    }

    public NoteSaveAttempt Begin(string path, string content, bool created)
    {
        SyncRevision.Check(path);
        ArgumentNullException.ThrowIfNull(content);
        var attempt = new NoteSaveAttempt(Guid.NewGuid(), path, SyncRevision.HashContent(content), created);
        lock (Gate)
        {
            Directory.CreateDirectory(_directory);
            var file = FileFor(path);
            var current = Read(file)?.Attempts ?? [];
            Write(file, [.. current, attempt]);
        }
        return attempt;
    }

    /// <summary>Newest first for each note. Recover the first match against the bytes in the vault.</summary>
    public IReadOnlyList<NoteSaveAttempt> Pending()
    {
        lock (Gate)
        {
            try
            {
                return Directory.EnumerateFiles(_directory, "*.json")
                    .SelectMany(file => (Read(file)?.Attempts ?? []).Reverse()).ToArray();
            }
            catch (DirectoryNotFoundException) { return []; }
        }
    }

    /// <summary>Remove this attempt and older ones for the same path only after the revision is durable in the journal.</summary>
    public void Complete(NoteSaveAttempt attempt)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        SyncRevision.Check(attempt.Path);
        lock (Gate)
        {
            var file = FileFor(attempt.Path);
            if (Read(file) is not { } current) return;
            var index = Array.FindIndex(current.Attempts, candidate => candidate.Id == attempt.Id);
            if (index < 0) return;
            if (current.Attempts[index] != attempt)
                throw new InvalidDataException("A intenção de gravação não corresponde à tentativa persistida.");
            var newer = current.Attempts[(index + 1)..];
            if (newer.Length == 0) File.Delete(file);
            else Write(file, newer);
        }
    }

    private string FileFor(string path) => Path.Combine(_directory, SyncRevision.HashContent(path) + ".json");

    private IntentFile? Read(string file)
    {
        try
        {
            using var input = File.OpenRead(file);
            var state = JsonSerializer.Deserialize<IntentFile>(input);
            if (state is null || state.Owner != _owner || state.Attempts is not { Length: > 0 } ||
                state.Attempts.Any(attempt => attempt is null || attempt.Id == Guid.Empty || string.IsNullOrEmpty(attempt.Path) ||
                    !IsHash(attempt.ContentHash) || FileFor(attempt.Path) != file) ||
                state.Attempts.Select(attempt => attempt.Id).Distinct().Count() != state.Attempts.Length)
                throw new InvalidDataException("A intenção de gravação da nota está inválida.");
            return state;
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        catch (JsonException e) { throw new InvalidDataException("A intenção de gravação da nota está ilegível.", e); }
    }

    private void Write(string file, NoteSaveAttempt[] attempts)
    {
        var temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(output, new IntentFile(_owner, attempts));
                output.Flush(flushToDisk: true);
            }
            File.Move(temporary, file, overwrite: true);
            if (Read(file) is not { } verified || !verified.Attempts.SequenceEqual(attempts))
                throw new IOException("Não foi possível confirmar a intenção de gravação da nota.");
        }
        finally { File.Delete(temporary); }
    }

    private static bool IsHash(string? hash) => hash is { Length: 64 } &&
        hash.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
}
