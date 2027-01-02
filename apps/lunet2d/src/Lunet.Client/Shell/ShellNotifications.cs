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
    public const string KindGit = "git";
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

    /// <summary>A standing notice that returns whenever another banner is dismissed.</summary>
    public ShellError? Standing { get; private set; }

    /// <summary>True after the person minimized the standing notice to its compact form.</summary>
    public bool StandingMinimized { get; private set; }

    /// <summary>True while the standing notice itself is on screen.</summary>
    public bool IsShowingStanding => Standing is not null && ReferenceEquals(Current, Standing);

    /// <summary>Keeps <paramref name="notice"/> on screen for as long as its condition holds.</summary>
    public void Stand(ShellError notice)
    {
        var previous = Standing;
        Standing = notice ?? throw new ArgumentNullException(nameof(notice));
        StandingMinimized = false;
        // Replace a missing banner or the previous standing (full or compact) with the new notice.
        if (Current is null || ReferenceEquals(Current, previous)) Publish(notice);
    }

    public void Dismiss()
    {
        // Standing notices are only shrunk by Fechar (<see cref="ShrinkStanding"/>), not by OpenProject etc.
        if (Current is null || IsShowingStanding) return;
        Current = Standing;
        Changed?.Invoke();
    }

    /// <summary>Shrinks the standing notice to its compact form (Fechar on the secrets banner).</summary>
    public void ShrinkStanding()
    {
        if (!IsShowingStanding || StandingMinimized || Standing is null) return;
        StandingMinimized = true;
        Standing = new ShellError(CompactTitle(Standing), "", Standing.Actions, Standing.Kind);
        Current = Standing;
        Changed?.Invoke();
    }

    private static string CompactTitle(ShellError notice) =>
        notice.Kind == KindSecrets ? "Segredos só nesta sessão" : notice.Title;
}
