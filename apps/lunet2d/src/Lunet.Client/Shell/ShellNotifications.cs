namespace Lunet.Client.Shell;

/// <summary>
/// One action offered on the global error banner (label in pt-BR, optional automation name).
/// </summary>
public sealed record ShellNotificationAction(string Label, Action Invoke, string? Name = null);

/// <summary>
/// A failure the shell must keep visible until the person dismisses it or takes an action —
/// open/save/draft recovery must not disappear into the Console alone.
/// </summary>
public sealed record ShellError(
    string Title,
    string Detail,
    IReadOnlyList<ShellNotificationAction> Actions,
    string Kind);

/// <summary>
/// Global error notifications for the Avalonia shell (ADD-0036). One current error at a time;
/// publishing replaces the previous banner. Closing clears it without undoing the failure.
/// </summary>
public sealed class ShellNotifications
{
    public const string KindOpen = "open";
    public const string KindSave = "save";
    public const string KindDraft = "draft";
    public const string KindClone = "clone";
    /// <summary>OS secret vault unavailable or migration issue (LUN-R39).</summary>
    public const string KindSecrets = "secrets";

    public ShellError? Current { get; private set; }

    /// <summary>Raised after a publish or <see cref="Dismiss"/> so the banner can rebuild.</summary>
    public event Action? Changed;

    public void Publish(ShellError error)
    {
        Current = error ?? throw new ArgumentNullException(nameof(error));
        Changed?.Invoke();
    }

    public void Publish(string kind, string title, string detail, params ShellNotificationAction[] actions) =>
        Publish(new ShellError(title, detail, actions, kind));

    public void Dismiss()
    {
        if (Current is null) return;
        Current = null;
        Changed?.Invoke();
    }
}
