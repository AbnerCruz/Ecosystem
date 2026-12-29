namespace Lunet.Client;

/// <summary>
/// An editor the shell flushes with the documents on SaveAll (Ctrl+S, the app pausing, the window closing).
/// Each Studio implements it over its own save, so the shell never needs to know the concrete Studio.
/// </summary>
public interface ISaveable
{
    /// <summary>The file this editor writes, named when a save fails.</summary>
    string DocumentPath { get; }

    /// <summary>True while in-memory edits differ from the last successful write.</summary>
    bool IsDirty { get; }

    /// <summary>
    /// Writes the pending edits now, synchronously, and leaves the editor open. False keeps the edits in memory and
    /// sets <paramref name="error"/> to the reason, which the shell reports like a failed document save.
    /// </summary>
    bool TrySave(out string? error);
}
