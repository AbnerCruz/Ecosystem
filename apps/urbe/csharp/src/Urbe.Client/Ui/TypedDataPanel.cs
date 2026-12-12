using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Urbe.Core.Data;
using Urbe.Core.Data.Typed;
using Urbe.Core.Sync;
using C = Urbe.Client.UrbeTokens.Color;

namespace Urbe.Client.Ui;

/// <summary>
/// "Tabela de dados" (ADR-0055 / NUM-R06): the screen that opens the <see cref="TypedDataTableView"/> over the vault's typed-data
/// store, with a Voltar. It writes nothing by itself: every change is the table view's typed operation on the store.
/// </summary>
public sealed class TypedDataPanel : Grid
{
    public TypedDataTableView Table { get; }

    /// <summary>Voltar.</summary>
    public event Action? Closed;

    private IInputElement? _invoker;
    private readonly TextBlock _where;

    public const string LocalText = "Fora do vault. Vai para seus outros aparelhos quando a sincronização das notas está ligada.";

    /// <summary>Opening remembers who had the keyboard focus and moves it into the table; closing (Voltar, Esc, system Back, another vault) gives it back.</summary>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != IsVisibleProperty) return;
        if (change.GetNewValue<bool>())
        {
            var now = PanelFocus.Current(this);
            _invoker = PanelFocus.Inside(this, now) ? _invoker : now;
            if (KeyboardFocusPolicy.AutoFocusOnOpen(OperatingSystem.IsAndroid())) Table.FocusFirst();
        }
        else
        {
            var invoker = _invoker;
            _invoker = null;
            PanelFocus.Return(this, invoker);
        }
    }

    public TypedDataPanel(ITypedDataStore store)
    {
        Table = new TypedDataTableView(store);
        IsVisible = false;
        AutomationProperties.SetName(this, "Tabela de dados");
        KeyDown += (_, e) => { if (e.Key == Key.Escape && !e.Handled) { e.Handled = true; Close(); } };
        Background = UrbeTheme.Brush(C.Background);
        RowDefinitions = new RowDefinitions("Auto,*");
        var back = new UrbeIconButton(UrbeTheme.Icons.Back, "Voltar", 20);
        back.Click += (_, _) => Close();
        var title = new StackPanel { Spacing = UrbeTokens.Space.Xxs, VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(UrbeTokens.Type.BodyStrong.Apply(new TextBlock { Text = "Tabela de dados", Foreground = UrbeTheme.Brush(C.TextPrimary) }));
        _where = UrbeTokens.Type.Caption.Apply(new TextBlock
        {
            Text = LocalText, Foreground = UrbeTheme.Brush(C.TextTertiary), TextWrapping = Avalonia.Media.TextWrapping.Wrap
        });
        title.Children.Add(_where);
        var head = new DockPanel { Margin = new Thickness(UrbeTokens.Space.S, UrbeTokens.Space.S, UrbeTokens.Space.M, 0) };
        DockPanel.SetDock(back, Dock.Left);
        head.Children.Add(back);
        head.Children.Add(title);
        Children.Add(head);
        SetRow(Table, 1);
        Children.Add(Table);
    }

    /// <summary>What the caption says now (tests read it).</summary>
    public string SyncText => _where.Text ?? "";

    /// <summary>
    /// After a sync: the table shows the data as it is now, and the caption says, in words, a change that could not enter because
    /// another device changed the same data first (never dropped in silence, NUM-R06).
    /// </summary>
    public void ShowSync(int pending, IReadOnlyList<TypedSyncNotice> notices, bool otherSpace = false)
    {
        Table.Refresh();
        ShowWaiting(pending, notices, otherSpace);
    }

    /// <summary>
    /// Only the caption, after a change made here: what waits to go is said at once, also with no connection (the table itself is already
    /// up to date on this device, so it is not rebuilt).
    /// </summary>
    public void ShowWaiting(int pending, IReadOnlyList<TypedSyncNotice> notices, bool otherSpace = false)
    {
        var text = LocalText;
        if (pending > 0) text = pending == 1 ? "1 alteração esperando para ir aos outros aparelhos." : pending + " alterações esperando para ir aos outros aparelhos.";
        if (notices.Count > 0)
            text = (notices.Count == 1 ? "1 alteração não entrou" : notices.Count + " alterações não entraram") + " porque outro aparelho mudou o mesmo dado antes. Última: " + notices[^1].Message;
        if (otherSpace) text = "Estas tabelas estão ligadas a outro servidor ou espaço de sincronização e não vão para este. Continuam guardadas neste aparelho.";
        _where.Text = text;
    }

    public void Close()
    {
        IsVisible = false;
        Closed?.Invoke();
    }
}
