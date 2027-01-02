namespace Lunet.Client.Shell;

/// <summary>The two fixed levels of the shell (ADR 0013): the Home, and the workspace of one game.</summary>
public enum ShellLevel { Home, Workspace }

/// <summary>The views of the same game, one touch apart (owner's wish 1: "fluxo contínuo").</summary>
public enum WorkspaceTab { Code, Game, Art, Map, Sound, Notes }

/// <summary>Support panels: a bottom sheet on a phone, a side column on a wide screen. Never a modal dialog.</summary>
/// <remarks>Explorer is the game's file tree: a drawer on a phone, the side column on a wide screen.</remarks>
public enum SupportPanel { None, Console, Problems, More, Commands, Ai, Inspector, Performance, Docs, Objectives, Explorer, Debug }

/// <summary>How the workspace is laid out for the current width (Material 3 canonical layouts: compact vs. expanded).</summary>
public enum ShellLayout { Compact, Expanded }

/// <summary>
/// The navigation state of the Lunet shell, with no UI dependency so it is tested directly. Rules:
/// <list type="bullet">
/// <item>Leaving a game and coming back restores the tab you were on (per game), never resets to a default.</item>
/// <item>Back from Preview returns to Code. In the rest of the workspace it closes support, returns through visited tabs, then goes Home.</item>
/// <item>The expanded editor has room for an idle game view beside Code.</item>
/// </list>
/// </summary>
public sealed class ShellState
{
    /// <summary>Width (dp) from which the workspace shows code and game side by side (Material 3 "expanded").</summary>
    public const double ExpandedMinWidth = 840;

    /// <summary>
    /// Height (dp) at or below which an expanded workspace prioritises the editor: support docks beside (never under)
    /// the code, and the keyboard collapses chrome instead of covering the caret (phone landscape ~360–480).
    /// </summary>
    public const double ShortHeightMax = 480;

    private readonly Dictionary<string, WorkspaceTab> _lastTab = new(StringComparer.Ordinal);
    // Tabs visited in this game, so Back returns to where the person was before (owner, 25/11: "voltar para o estado anterior").
    private readonly Stack<WorkspaceTab> _tabHistory = new();

    public ShellLevel Level { get; private set; } = ShellLevel.Home;
    public string? Project { get; private set; }
    public WorkspaceTab Tab { get; private set; } = WorkspaceTab.Code;
    public SupportPanel Panel { get; private set; } = SupportPanel.None;
    public bool AiExpanded { get; private set; }
    public ShellLayout Layout { get; private set; } = ShellLayout.Compact;

    /// <summary>True when the available height is a low landscape band (see <see cref="ShortHeightMax"/>).</summary>
    public bool ShortHeight { get; private set; }

    /// <summary>Raised after any change, so a view re-renders only what it shows.</summary>
    public event Action? Changed;

    /// <summary>True when the code and the running game are both on screen.</summary>
    public bool CodeAndGameSideBySide => Layout == ShellLayout.Expanded && Tab == WorkspaceTab.Code;

    /// <summary>
    /// Expanded support (Console, Problemas, Depurador, IA…) docks to the right when the window is short or wider than
    /// tall; otherwise under the editor. Compact layouts never use this (drawer / bottom sheet stay as they are).
    /// </summary>
    public bool SupportBeside(double width, double height) =>
        Layout == ShellLayout.Expanded
        && ((height > 0 && height <= ShortHeightMax) || height <= 0 || width > height);

    public void OpenProject(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Project = name;
        Level = ShellLevel.Workspace;
        Tab = _lastTab.GetValueOrDefault(name, WorkspaceTab.Code);
        SetPanel(SupportPanel.None);
        _tabHistory.Clear();
        Changed?.Invoke();
    }

    /// <summary>Puts a just-opened game back on its saved tab and panel, as one change and with no Back history.</summary>
    public void Restore(WorkspaceTab tab, SupportPanel panel)
    {
        if (Level != ShellLevel.Workspace || Project is null) return;
        if (tab == Tab && panel == Panel) return;
        Tab = tab;
        _lastTab[Project] = tab;
        _tabHistory.Clear();
        SetPanel(panel);
        Changed?.Invoke();
    }

    public void GoHome()
    {
        if (Level == ShellLevel.Home) return;
        Level = ShellLevel.Home;
        SetPanel(SupportPanel.None);
        Changed?.Invoke();
    }

    public void SelectTab(WorkspaceTab tab)
    {
        if (Level != ShellLevel.Workspace || Project is null) return;
        if (tab != Tab && Tab != WorkspaceTab.Game) _tabHistory.Push(Tab);
        Tab = tab;
        _lastTab[Project] = tab;
        Changed?.Invoke();
    }

    /// <summary>Opens the game over the editor as a single navigation change.</summary>
    public void OpenPreview()
    {
        if (Level != ShellLevel.Workspace) return;
        Tab = WorkspaceTab.Game;
        SetPanel(SupportPanel.None);
        Changed?.Invoke();
    }

    /// <summary>Leaves the Preview at the code editor, with the Home as the next Back destination.</summary>
    public bool ClosePreview()
    {
        if (Level != ShellLevel.Workspace || Tab != WorkspaceTab.Game) return false;
        Tab = WorkspaceTab.Code;
        SetPanel(SupportPanel.None);
        _tabHistory.Clear();
        if (Project is not null) _lastTab[Project] = Tab;
        Changed?.Invoke();
        return true;
    }

    /// <summary>Opens a support panel, or closes it when it is already the open one.</summary>
    public void TogglePanel(SupportPanel panel)
    {
        ShowPanel(Panel == panel ? SupportPanel.None : panel);
    }

    public void ShowPanel(SupportPanel panel)
    {
        if (Panel == panel) return;
        SetPanel(panel);
        Changed?.Invoke();
    }

    private void SetPanel(SupportPanel panel)
    {
        Panel = panel;
        if (panel != SupportPanel.Ai) AiExpanded = false;
    }

    /// <summary>Changes the presentation of the current chat without starting a different conversation.</summary>
    public bool ToggleAiSize()
    {
        if (Panel != SupportPanel.Ai) return false;
        AiExpanded = !AiExpanded;
        Changed?.Invoke();
        return true;
    }

    public bool ReduceAi() => AiExpanded && ToggleAiSize();

    /// <summary>Updates the layout for a new available size; returns true when compact/expanded or short-height flipped.</summary>
    public bool Resize(double width, double height = double.NaN)
    {
        var layout = width >= ExpandedMinWidth ? ShellLayout.Expanded : ShellLayout.Compact;
        var shortHeight = layout == ShellLayout.Expanded
            && !double.IsNaN(height) && height > 0 && height <= ShortHeightMax;
        if (layout == Layout && shortHeight == ShortHeight) return false;
        Layout = layout;
        ShortHeight = shortHeight;
        Changed?.Invoke();
        return true;
    }

    /// <summary>The system Back gesture/key. Returns false when the shell has nothing to close (the app may exit).</summary>
    public bool Back(Func<bool>? canLeaveWorkspace = null)
    {
        if (ReduceAi() || ClosePreview()) return true;
        if (Panel != SupportPanel.None) { ShowPanel(SupportPanel.None); return true; }
        if (Level == ShellLevel.Workspace && _tabHistory.TryPop(out var previous))
        {
            Tab = previous;
            if (Project is not null) _lastTab[Project] = previous;
            Changed?.Invoke();
            return true;
        }
        if (Level == ShellLevel.Workspace)
        {
            if (canLeaveWorkspace?.Invoke() != false) GoHome();
            return true;
        }
        return false;
    }
}
