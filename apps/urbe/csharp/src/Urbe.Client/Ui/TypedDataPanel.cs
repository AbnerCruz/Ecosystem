using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Urbe.Core.Data;
using Urbe.Core.Data.Typed;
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

    public TypedDataPanel(ITypedDataStore store)
    {
        Table = new TypedDataTableView(store);
        IsVisible = false;
        Background = UrbeTheme.Brush(C.Background);
        RowDefinitions = new RowDefinitions("Auto,*");
        var back = new UrbeIconButton(UrbeTheme.Icons.Back, "Voltar", 20);
        back.Click += (_, _) => Close();
        var title = new StackPanel { Spacing = UrbeTokens.Space.Xxs, VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(UrbeTokens.Type.BodyStrong.Apply(new TextBlock { Text = "Tabela de dados", Foreground = UrbeTheme.Brush(C.TextPrimary) }));
        title.Children.Add(UrbeTokens.Type.Caption.Apply(new TextBlock
        {
            Text = "Guardada só neste aparelho, uma por vault.", Foreground = UrbeTheme.Brush(C.TextTertiary), TextWrapping = Avalonia.Media.TextWrapping.Wrap
        }));
        var head = new DockPanel { Margin = new Thickness(UrbeTokens.Space.S, UrbeTokens.Space.S, UrbeTokens.Space.M, 0) };
        DockPanel.SetDock(back, Dock.Left);
        head.Children.Add(back);
        head.Children.Add(title);
        Children.Add(head);
        SetRow(Table, 1);
        Children.Add(Table);
    }

    public void Close()
    {
        IsVisible = false;
        Closed?.Invoke();
    }
}
