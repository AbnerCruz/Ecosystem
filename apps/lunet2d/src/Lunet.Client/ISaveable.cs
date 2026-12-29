namespace Lunet.Client;

/// <summary>
/// Anything the shell must flush on Salvar tudo / pause / shutdown. Studios and similar editors implement this so the
/// casca can persist them without knowing each concrete type.
/// </summary>
public interface ISaveable
{
    /// <summary>True when in-memory edits differ from the last successful persist.</summary>
    bool IsDirty { get; }

    /// <summary>
    /// Persist now. True when disk matches memory (or there was nothing to write). False keeps the UI open; the
    /// failure is reported through <see cref="LunetShell.Report"/> (same path as document save failures).
    /// </summary>
    bool TrySave();
}
