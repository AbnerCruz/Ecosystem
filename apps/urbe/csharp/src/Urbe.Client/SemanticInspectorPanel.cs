using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Urbe.Client.Ui;
using Urbe.Core.Semantics;

namespace Urbe.Client;

/// <summary>
/// "Inspetor semântico" of the open note (dossier 09 §9 #3, ADR-0056): for a chosen <c>@Nome</c> it shows identity
/// (<c>{noteId}/{marcador}</c>), current value, declaring note, what it depends on, its consumers (note, line, block) and
/// diagnostics (missing, ambiguous, cycle). An explicit edit asks the host to verify and update the declaration. Placed like "Conexões": 360 px at the right of the editor, the whole width minus 8 px
/// on each side up to 600 px.
/// </summary>
public sealed class SemanticInspectorPanel : Border
{
    private readonly StackPanel _body = new();
    private readonly TextBlock _title = UrbeTokens.Type.BodyStrong.Apply(new TextBlock
    {
        Foreground = UrbeTheme.Brush(UrbeTheme.Text), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
    });
    private SemanticIndex? _index;

    /// <summary>What the app remembers about notes out of the index and renames (read-only); null says nothing beyond missing.</summary>
    public SemanticReferenceContext? Context { get; set; }
    private string _noteId = "";
    private readonly Button _close;
    private readonly Dictionary<string, Button> _chipByName = [];
    private IInputElement? _invoker;

    public SemanticInspectorPanel()
    {
        IsVisible = false;
        Margin = new Thickness(UrbeTokens.Space.Xs);
        Background = UrbeTheme.Brush(UrbeTheme.Surface);
        BorderBrush = UrbeTheme.Brush(UrbeTheme.Line2);
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(UrbeTokens.Radius.L);
        BoxShadow = BoxShadows.Parse("0 18 60 0 #8C000000");
        ClipToBounds = true;
        var close = Ui.UrbeMotion.Pressable(new Button
        {
            Content = UrbeTheme.Icon(UrbeTheme.Icons.CloseUi, 20, UrbeTheme.Text),
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(UrbeTokens.Space.Xxs), MinWidth = 44, MinHeight = 44
        });
        ToolTip.SetTip(close, "Fechar");
        AutomationProperties.SetName(close, "Fechar o Inspetor semântico");
        close.Click += (_, _) => Close();
        _close = close;
        AutomationProperties.SetName(this, "Inspetor semântico");
        KeyDown += (_, e) => { if (e.Key == Key.Escape && !e.Handled) { e.Handled = true; Close(); } };
        var header = new DockPanel { Height = 48, Margin = new Thickness(UrbeTokens.Space.S, 0) };
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        header.Children.Add(_title);
        Child = new DockPanel
        {
            Children =
            {
                new Border { Child = header, BorderBrush = UrbeTheme.Brush(UrbeTheme.Line2), BorderThickness = new Thickness(0, 0, 0, 1), [DockPanel.DockProperty] = Dock.Top },
                new ScrollViewer { Content = new Border { Padding = new Thickness(UrbeTokens.Space.S, 0, UrbeTokens.Space.S, 72), Child = _body } }
            }
        };
    }

    /// <summary>Closes the panel (button or Escape) and gives the keyboard focus back to what had it when the panel opened.</summary>
    public void Close() => IsVisible = false;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != IsVisibleProperty) return;
        if (change.GetNewValue<bool>())
        {
            var now = PanelFocus.Current(this);
            _invoker = PanelFocus.Inside(this, now) ? _invoker : now;
        }
        else
        {
            var invoker = _invoker;
            _invoker = null;
            PanelFocus.Return(this, invoker);   // also when another side panel hides this one while the focus was inside it
        }
    }

    /// <summary>A consumer or the declaring note was chosen: its path.</summary>
    public event Action<string>? NoteChosen;
    public event Func<SemanticInspection, Task>? EditValueRequested;
    public Func<SemanticInspection, bool>? CanEditValue { get; set; }

    /// <summary>A consumer or the declaring note, as a tap on its row would choose it.</summary>
    public void ChooseNote(string path) => NoteChosen?.Invoke(path);

    /// <summary>What is being inspected (tests).</summary>
    public SemanticInspection? Inspection { get; private set; }

    /// <summary>The names offered for the note (tests).</summary>
    public IReadOnlyList<SemanticNameEntry> Names { get; private set; } = [];

    /// <summary>The lines of the panel as a person would read them (tests).</summary>
    public IEnumerable<string> Lines => _body.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").Where(t => t.Length > 0);

    /// <summary>The panel's width for the editor's width, as "Conexões".</summary>
    public void Place(double width)
    {
        bool narrow = width <= 600;
        HorizontalAlignment = narrow ? HorizontalAlignment.Stretch : HorizontalAlignment.Right;
        Width = narrow ? double.NaN : Math.Min(360, width * .88);
    }

    /// <summary>Inspects <paramref name="name"/> (or, with none, the first name with a problem, else the first) as written in the note.</summary>
    public void Show(SemanticIndex index, string noteId, string? name = null)
    {
        var opening = !IsVisible;
        // a refresh while typing in the note keeps the focus there; one that rebuilds the control the person was on gives it back
        var focusInside = PanelFocus.Inside(this, PanelFocus.Current(this));
        _index = index;
        _noteId = noteId;
        Names = SemanticInspector.NamesIn(index, noteId);
        name ??= (Names.FirstOrDefault(n => n.State != SemanticInspectionState.Resolved) ?? Names.FirstOrDefault())?.Name;
        Inspection = name is null ? null : SemanticInspector.InspectName(index, noteId, name, Context);
        Render();
        IsVisible = true;
        if ((opening && KeyboardFocusPolicy.AutoFocusOnOpen(OperatingSystem.IsAndroid())) || focusInside) FocusSelected();
    }

    /// <summary>The chip of the inspected name (else Fechar) takes the keyboard focus once the rebuilt rows are in the tree.</summary>
    private void FocusSelected() => Dispatcher.UIThread.Post(() =>
    {
        if (!IsVisible) return;
        var target = Inspection is { } i && _chipByName.TryGetValue(i.Name, out var chip) ? chip : _close;
        target.Focus();
    }, DispatcherPriority.Input);

    private void Render()
    {
        _body.Children.Clear();
        _chipByName.Clear();
        _title.Text = Inspection is null ? "Inspetor semântico" : "Inspetor · @" + Inspection.Name;
        if (Names.Count == 0 || Inspection is null)
        {
            _body.Children.Add(Plain("Esta nota não declara nem usa nenhuma referência @Nome. Escreva @Nome = valor numa nota e @Nome em outra.", UrbeTheme.Text2));
            return;
        }
        var chips = new WrapPanel { Margin = new Thickness(0, UrbeTokens.Space.S, 0, UrbeTokens.Space.Xs) };
        foreach (var n in Names) chips.Children.Add(Chip(n));
        _body.Children.Add(chips);
        var i = Inspection;

        foreach (var d in i.Diagnostics) _body.Children.Add(Diagnostic(d));
        if (i.State == SemanticInspectionState.Ambiguous)
        {
            _body.Children.Add(Heading("Declarado em"));
            foreach (var c in i.Candidates) _body.Children.Add(NoteRow(c.Path, "linha " + c.Line, c.Id, c.Path));
        }
        if (i.Identity is null) return;

        _body.Children.Add(Heading("Identidade"));
        _body.Children.Add(Field(i.Identity!, mono: true, name: "Identidade: " + i.Identity));
        if (!i.Anchored) _body.Children.Add(Plain("Provisória: sem marcador ^sym- ainda; renomear ou editar pode trocá-la.", UrbeTheme.Warn));
        _body.Children.Add(Heading("Valor atual"));
        _body.Children.Add(i.Value is not null
            ? Field(i.Value, mono: false, name: "Valor: " + i.Value)
            : Plain("Sem valor: " + i.ValueProblem + ".", UrbeTheme.Warn));
        _body.Children.Add(Heading("Declarada em"));
        _body.Children.Add(NoteRow(i.DeclaringPath!, "linha " + i.DeclaringLine, "Declarada em " + i.DeclaringPath, i.DeclaringPath!));
        if (i.DependsOn.Count > 0)
        {
            _body.Children.Add(Heading("Depende de"));
            _body.Children.Add(Plain(string.Join(", ", i.DependsOn.Select(n => "@" + n)), UrbeTheme.Text));
        }
        _body.Children.Add(Heading("Consumidores · " + i.Consumers.Count));
        if (i.Consumers.Count == 0) _body.Children.Add(Plain("Nenhuma nota usa este valor ainda.", UrbeTheme.Text2));
        foreach (var c in i.Consumers)
            _body.Children.Add(NoteRow(c.Path, "bloco " + c.Block + " · linha " + c.Line + (c.ViaName is null ? "" : " · no valor de @" + c.ViaName), "Consumidor: " + c.Path + ", linha " + c.Line, c.Path, c.Excerpt));
        // the ```calculo blocks that read this value (read-only: the result is computed on reading, never written)
        _body.Children.Add(Heading("Blocos de cálculo · " + i.CalcConsumers.Count));
        if (i.CalcConsumers.Count == 0) _body.Children.Add(Plain("Nenhum bloco ```calculo lê este valor.", UrbeTheme.Text2));
        foreach (var c in i.CalcConsumers)
            _body.Children.Add(NoteRow(c.Path, "bloco de cálculo " + c.Block + " · linha " + c.Line, "Bloco de cálculo " + c.Block + " em " + c.Path + ", linha " + c.Line, c.Path, c.Excerpt));
        if (CanEditValue?.Invoke(i) == true)
        {
            var edit = Ui.UrbeMotion.Pressable(new Button { Content = "Editar valor", MinHeight = 44 });
            AutomationProperties.SetName(edit, "Editar valor de @" + i.Name);
            edit.Click += async (_, _) =>
            {
                if (EditValueRequested is not { } handler) return;
                edit.IsEnabled = false;
                try { await handler(i); }
                finally { edit.IsEnabled = true; }
            };
            _body.Children.Add(edit);
        }
    }

    private TextBlock Plain(string text, string color) => UrbeTokens.Type.Footnote.Apply(new TextBlock
    {
        Text = text, Foreground = UrbeTheme.Brush(color), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(UrbeTokens.Space.Xxs, UrbeTokens.Space.Xxs)
    });

    private static TextBlock Heading(string text) => UrbeTokens.Type.Caption.Apply(new TextBlock
    {
        Text = text.ToUpperInvariant(), LetterSpacing = .88, Foreground = UrbeTheme.Brush(UrbeTheme.Text3), Margin = new Thickness(UrbeTokens.Space.Xxs, UrbeTokens.Space.S, UrbeTokens.Space.Xxs, UrbeTokens.Space.Xxs)
    });

    private static Border Field(string text, bool mono, string name)
    {
        var t = UrbeTokens.Type.Callout.Apply(new TextBlock { Text = text, Foreground = UrbeTheme.Brush(UrbeTheme.Text), TextWrapping = TextWrapping.Wrap });
        if (mono) t.FontFamily = UrbeTheme.MonoFont;
        var b = new Border
        {
            Padding = new Thickness(UrbeTokens.Space.S, UrbeTokens.Space.Xs), CornerRadius = new CornerRadius(UrbeTokens.Radius.S),
            Background = UrbeTheme.Brush(UrbeTheme.Text, .05), Child = t
        };
        AutomationProperties.SetName(b, name);
        return b;
    }

    private Button Chip(SemanticNameEntry n)
    {
        var selected = Inspection is { } i && i.Name == n.Name;
        var color = n.State switch { SemanticInspectionState.Resolved => UrbeTheme.Accent, _ => UrbeTheme.Warn };
        var b = Ui.UrbeMotion.Pressable(new Button
        {
            Content = UrbeTokens.Type.Label.Apply(new TextBlock { Text = (n.Declares ? "= " : "") + "@" + n.Name, Foreground = UrbeTheme.Brush(selected ? UrbeTheme.AccentInk : color) }),
            Background = selected ? UrbeTheme.Brush(color) : UrbeTheme.Brush(color, .12), BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(UrbeTokens.Radius.Pill), Padding = new Thickness(UrbeTokens.Space.S, UrbeTokens.Space.Xs), MinHeight = 44,
            Margin = new Thickness(0, 0, UrbeTokens.Space.Xs, UrbeTokens.Space.Xs)
        });
        AutomationProperties.SetName(b, "Inspecionar @" + n.Name);
        b.Click += (_, _) => { if (_index is not null) Show(_index, _noteId, n.Name); };
        _chipByName[n.Name] = b;
        return b;
    }

    private static Border Diagnostic(SemanticDiagnostic d)
    {
        var text = UrbeTokens.Type.Footnote.Apply(new TextBlock { Text = d.Message, Foreground = UrbeTheme.Brush(UrbeTheme.Text), TextWrapping = TextWrapping.Wrap });
        var kind = d.Code switch
        {
            SemanticDiagnosticCode.Missing => "Ausente",
            SemanticDiagnosticCode.Ambiguous => "Ambígua",
            SemanticDiagnosticCode.Cycle => "Ciclo",
            SemanticDiagnosticCode.CalcNotNumeric => "Não numérico",
            SemanticDiagnosticCode.Trashed => "Na lixeira",
            SemanticDiagnosticCode.Unreadable => "Ilegível",
            SemanticDiagnosticCode.Stale => "Renomeada",
            _ => "Aviso"
        };
        var head = UrbeTokens.Type.Label.Apply(new TextBlock { Text = kind + " · linha " + d.Line, Foreground = UrbeTheme.Brush(d.Severity == SemanticSeverity.Error ? UrbeTheme.Danger : UrbeTheme.Warn) });
        var row = new Border
        {
            Margin = new Thickness(0, UrbeTokens.Space.Xxs), Padding = new Thickness(UrbeTokens.Space.S, UrbeTokens.Space.Xs), CornerRadius = new CornerRadius(UrbeTokens.Radius.S), MinHeight = 48,
            Background = UrbeTheme.Brush(UrbeTheme.Warn, .10), BorderBrush = UrbeTheme.Brush(UrbeTheme.Warn, .45), BorderThickness = new Thickness(1, 0, 0, 0),
            Child = new StackPanel { Children = { head, text } }
        };
        AutomationProperties.SetName(row, "Diagnóstico: " + kind + ". " + d.Message);
        return row;
    }

    private Button NoteRow(string path, string where, string accessibleName, string target, string? excerpt = null)
    {
        var stack = new StackPanel
        {
            Children =
            {
                UrbeTokens.Type.Callout.Apply(new TextBlock { Text = path, Foreground = UrbeTheme.Brush(UrbeTheme.Text), TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeight.Medium }),
                UrbeTokens.Type.Caption.Apply(new TextBlock { Text = where, Foreground = UrbeTheme.Brush(UrbeTheme.Text3), TextTrimming = TextTrimming.CharacterEllipsis })
            }
        };
        if (excerpt is { Length: > 0 })
            stack.Children.Add(UrbeTokens.Type.Footnote.Apply(new TextBlock { Text = excerpt, Foreground = UrbeTheme.Brush(UrbeTheme.Text2), TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis }));
        var b = Ui.UrbeMotion.Pressable(new Button
        {
            Content = stack, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(UrbeTokens.Radius.S),
            Padding = new Thickness(UrbeTokens.Space.S, UrbeTokens.Space.Xs), MinHeight = 48
        });
        AutomationProperties.SetName(b, accessibleName);
        b.Click += (_, _) => NoteChosen?.Invoke(target);
        return b;
    }
}
