using System.Globalization;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Urbe.Core.Data;
using Urbe.Core.Data.Typed;
using C = Urbe.Client.UrbeTokens.Color;

namespace Urbe.Client.Ui;

/// <summary>
/// ADR-0055 / NUM-R06: a minimal table over the typed data store. Create a table with typed columns, add rows, edit a
/// cell (Enter or leaving the field) and see it again after reopening. Every change is a typed <see cref="DataOp"/>
/// committed to the store (the only way data changes); a refusal or a conflict is said in words, never swallowed.
/// Opened from Comandos as "Tabela de dados".
/// </summary>
public sealed class TypedDataTableView : Border
{
    private readonly ITypedDataStore _store;
    private readonly StackPanel _root = new() { Spacing = UrbeTokens.Space.M };
    private readonly TextBlock _error;
    private readonly Dictionary<string, TextBox> _news = [];
    private readonly List<(TextBox Cell, string? Original)> _cells = [];
    internal event Action? CellEditEnded;
    internal bool HasCellDraft => _cells.Any(c => c.Cell.Text != c.Original);
    private readonly TextBox _name, _columns;
    private readonly StackPanel _create;
    private readonly Dictionary<string, Control> _focusable = [];

    /// <summary>The table shown, or null when there is none yet.</summary>
    public string? Selected { get; private set; }
    /// <summary>The last refusal, in words; null after a successful change.</summary>
    public string? Error { get; private set; }

    /// <summary>A typed operation was committed. A note that reads this table can draw again.</summary>
    public event Action? Changed;

    public TypedDataTableView(ITypedDataStore store)
    {
        _store = store;
        _name = Field("Nome da tabela", "Nome da tabela");
        _columns = Field("Colunas", "Item*:texto, Código!:texto, Preço:número, Cliente>Clientes, Total=Preço*Qtd");
        _name.Tag = "create-name"; _columns.Tag = "create-columns";
        _error = UrbeTokens.Type.Footnote.Apply(new TextBlock { Foreground = UrbeTheme.Brush(C.Danger), TextWrapping = TextWrapping.Wrap, IsVisible = false });
        AutomationProperties.SetLiveSetting(_error, AutomationLiveSetting.Assertive);   // a refusal is said to a screen reader without moving the focus
        AutomationProperties.SetName(this, "Tabela de dados");
        Padding = new Thickness(UrbeTokens.Space.L);
        Background = UrbeTheme.Brush(C.Background);
        Child = new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = _root };
        Selected = _store.Types.FirstOrDefault()?.Name;
        _create = BuildCreate();
        Rebuild();
    }

    /// <summary>Shows another existing table.</summary>
    public bool Select(string name)
    {
        if (_store.GetType(name) is null) return false;
        Selected = name; _news.Clear(); Fail(null); Rebuild("chip:" + name);
        return true;
    }

    // ------------------------------------------------------------------ operations (also what the buttons call)

    /// <summary>Creates a table. Columns: <c>Nome:tipo</c> (texto, número, sim/não, data), <c>Nome=expressão</c> (derived), <c>Nome*</c> required, <c>Nome!</c> unique, <c>Nome>Tabela</c> reference.</summary>
    public bool CreateTable(string name, string columnsSpec)
    {
        try
        {
            var fields = ParseColumns(columnsSpec);
            _store.Commit([DataOp.CreateType(new TypeDef(name.Trim(), 1, fields))]);
            Selected = name.Trim();
            Fail(null);
            Rebuild(NewKey());   // the next thing to do is the first row
            Changed?.Invoke();
            return true;
        }
        catch (Exception ex) when (ex is DataStoreException or FormatException) { Fail(ex is DataStoreException d ? Words(d) : ex.Message); Rebuild(); return false; }
    }

    public bool AddRow(IReadOnlyDictionary<string, string> texts)
    {
        if (Selected is null || _store.GetType(Selected) is not { } def) return false;
        try
        {
            _store.Commit([DataOp.Insert(def.Name, ToValues(def, texts))]);
            Fail(null);
            _news.Clear();
            Rebuild(NewKey());   // the button that was pressed is rebuilt: the focus goes to the first field of the next row
            Changed?.Invoke();
            return true;
        }
        catch (Exception ex) when (ex is DataStoreException or FormatException) { Fail(ex is DataStoreException d ? Words(d) : ex.Message); return false; }
    }

    public bool EditCell(string rowId, long revision, string field, string text)
    {
        if (Selected is null || _store.GetType(Selected) is not { } def) return false;
        try
        {
            var values = ToValues(def, new Dictionary<string, string> { [field] = text }, keepEmpty: true);
            _store.Commit([DataOp.Update(def.Name, rowId, revision, values)]);
            Fail(null);
            Refresh();
            Changed?.Invoke();
            return true;
        }
        catch (Exception ex) when (ex is DataStoreException or FormatException)
        {
            Fail(ex is DataStoreException { Code: DataErrorCode.Conflict } ? $"“{field}” mudou em outro lugar; mostrei o valor atual. Edite de novo se ainda quiser." : ex is DataStoreException d ? Words(d) : ex.Message);
            Refresh();
            return false;
        }
    }

    public bool DeleteRow(string rowId, long revision)
    {
        if (Selected is null) return false;
        var was = _store.List(Selected).ToList().FindIndex(r => r.Id == rowId);
        try
        {
            _store.Commit([DataOp.Delete(Selected, rowId, revision)]);
            Fail(null);
            var left = _store.List(Selected).Count;
            Rebuild(left == 0 ? NewKey() : "del:" + Math.Min(Math.Max(was, 0), left - 1));   // the row below, else the one above, else the new row
            Changed?.Invoke();
            return true;
        }
        catch (DataStoreException ex) { Fail(Words(ex)); Rebuild(); return false; }
    }

    // ------------------------------------------------------------------ text <-> typed values

    private static IReadOnlyList<FieldDef> ParseColumns(string spec)
    {
        var fields = new List<FieldDef>();
        foreach (var part in spec.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eq = part.IndexOf('=');
            if (eq > 0) { fields.Add(new FieldDef(part[..eq].Trim(), FieldKind.Derived, Expression: part[(eq + 1)..].Trim())); continue; }
            var gt = part.IndexOf('>');
            if (gt > 0)
            {
                var (rn, rq, ru) = SplitMarks(part[..gt]);
                var target = part[(gt + 1)..].Trim();
                if (rn.Length == 0 || target.Length == 0) throw new FormatException($"Coluna de referência incompleta em “{part}”. Use Cliente>Clientes.");
                fields.Add(new FieldDef(rn, FieldKind.Reference, Required: rq, Unique: ru, RefType: target));
                continue;
            }
            var colon = part.IndexOf(':');
            var (name, required, unique) = SplitMarks(colon > 0 ? part[..colon] : part);
            var kind = colon > 0 ? Fold(part[(colon + 1)..]) : "texto";
            fields.Add(new FieldDef(name, kind switch
            {
                "texto" or "text" => FieldKind.Text,
                "numero" or "number" => FieldKind.Number,
                "sim/nao" or "booleano" or "boolean" => FieldKind.Boolean,
                "data" or "date" => FieldKind.Date,
                _ => throw new FormatException($"Tipo de coluna desconhecido em “{part}”. Use texto, número, sim/não ou data.")
            }, Required: required, Unique: unique));
        }
        if (fields.Count == 0) throw new FormatException("Diga ao menos uma coluna, por exemplo: Item:texto, Preço:número.");
        return fields;
    }

    /// <summary>"Nome*" is required, "Código!" is unique, both marks may be combined.</summary>
    private static (string Name, bool Required, bool Unique) SplitMarks(string raw)
    {
        var name = raw.Trim(); bool req = false, uni = false;
        while (name.Length > 0 && name[^1] is '*' or '!')
        {
            if (name[^1] == '*') req = true; else uni = true;
            name = name[..^1].TrimEnd();
        }
        return (name, req, uni);
    }

    private static string Fold(string s) =>
        string.Concat(s.Trim().Normalize(System.Text.NormalizationForm.FormD).Where(ch => CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)).ToLowerInvariant();

    private Dictionary<string, object?> ToValues(TypeDef def, IReadOnlyDictionary<string, string> texts, bool keepEmpty = false)
    {
        var values = new Dictionary<string, object?>();
        foreach (var (name, raw) in texts)
        {
            var f = def.Fields.First(x => x.Name == name);
            var text = raw.Trim();
            if (f.Kind == FieldKind.Derived) continue;
            if (text.Length == 0) { if (keepEmpty) values[name] = null; continue; }
            values[name] = f.Kind switch
            {
                FieldKind.Number => DataTable.ParseNumber(text) ?? throw new FormatException($"“{name}” espera um número (por exemplo 12,5)."),
                FieldKind.Boolean => DataTable.ParseBool(text) ?? throw new FormatException($"“{name}” espera sim ou não."),
                FieldKind.Date => DataTable.ParseDate(text)?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? throw new FormatException($"“{name}” espera uma data (aaaa-mm-dd ou dd/mm/aaaa)."),
                FieldKind.Reference => ResolveReference(f, text),
                _ => text
            };
        }
        return values;
    }

    /// <summary>The field of the referenced table that names a row for a person: its first text column (else the id).</summary>
    private FieldDef? DisplayField(string refType) => _store.GetType(refType)?.Fields.FirstOrDefault(x => x.Kind == FieldKind.Text);

    private string ResolveReference(FieldDef f, string text)
    {
        var target = f.RefType!;
        var rows = _store.List(target);
        if (rows.Any(r => r.Id == text)) return text;
        var shown = DisplayField(target);
        var hits = shown is null ? [] : rows.Where(r => Fold(Show(shown, r.Values.GetValueOrDefault(shown.Name))) == Fold(text)).ToList();
        if (hits.Count == 1) return hits[0].Id;
        if (hits.Count > 1) throw new FormatException($"Há mais de uma linha “{text}” em {target}; “{f.Name}” precisa de uma só.");
        throw new FormatException($"“{f.Name}”: não achei “{text}” em {target}. Crie essa linha primeiro.");
    }

    private string ShowCell(FieldDef f, JsonNode? v)
    {
        if (f.Kind != FieldKind.Reference || v is not JsonValue j || !j.TryGetValue<string>(out var id)) return Show(f, v);
        var row = _store.Get(f.RefType!, id);
        var shown = DisplayField(f.RefType!);
        return row is not null && shown is not null ? Show(shown, row.Values.GetValueOrDefault(shown.Name)) : id;
    }

    private static string Words(DataStoreException ex) => ex.Code switch
    {
        DataErrorCode.Constraint when ex.Message.Contains("ainda é referenciado por") =>
            "Esta linha ainda é usada em " + ex.Message[(ex.Message.IndexOf("referenciado por", StringComparison.Ordinal) + 17)..].Trim('\'', '.', ' ') + "; troque ou apague essas linhas antes.",
        DataErrorCode.Invalid when ex.Message.Contains("tipo referenciado inexistente") => ex.Message.Replace("tipo referenciado inexistente", "a tabela referenciada não existe; crie-a antes"),
        _ => ex.Message
    };

    private static string Show(FieldDef f, JsonNode? v)
    {
        if (v is not JsonValue j) return "";
        return f.Kind switch
        {
            FieldKind.Number or FieldKind.Derived when j.TryGetValue<double>(out var d) => d.ToString("0.############", DataTable.PtBr),
            FieldKind.Boolean when j.TryGetValue<bool>(out var b) => b ? "sim" : "não",
            _ => j.TryGetValue<string>(out var s) ? s : j.ToJsonString()
        };
    }

    // ------------------------------------------------------------------ drawing

    private void Fail(string? message)
    {
        Error = message;
        _error.Text = message;
        _error.IsVisible = message is not null;
    }

    private static TextBox Field(string accessibleName, string watermark)
    {
        var box = SoftField.Style(new TextBox { PlaceholderText = watermark, MinWidth = 130 });
        AutomationProperties.SetName(box, accessibleName);
        return box;
    }

    private static TextBlock Label(string text, UrbeTokens.TextStyle style, string color = C.TextPrimary) =>
        style.Apply(new TextBlock { Text = text, Foreground = UrbeTheme.Brush(color), TextWrapping = TextWrapping.Wrap });

    /// <summary>The focus key of the first field of the new row (the first column that is not calculated).</summary>
    private string? NewKey() =>
        Selected is not null && _store.GetType(Selected)?.Fields.FirstOrDefault(f => f.Kind != FieldKind.Derived) is { } f ? "new:" + f.Name : null;

    /// <summary>The key of the control of this table that has the keyboard focus, or null when it is elsewhere.</summary>
    private string? FocusKey() => PanelFocus.Current(this) is Control { Tag: string key } c && PanelFocus.Inside(this, c) ? key : null;

    /// <summary>Gives the keyboard focus to the first control of the table: the chosen table's chip, else the name of a new table.</summary>
    public void FocusFirst() => FocusKeyLater(Selected is not null ? "chip:" + Selected : "create-name", force: true);

    /// <summary>
    /// The focus lands on the control with this key once the rebuilt controls are in the tree, but only if it is not already on
    /// something real: a control that was rebuilt (add, delete, edit, choose, create) never leaves it on nothing.
    /// </summary>
    private void FocusKeyLater(string key, bool force = false) => Dispatcher.UIThread.Post(() =>
    {
        if (!IsEffectivelyVisible) return;
        if (!force && PanelFocus.Current(this) is Visual { IsEffectivelyVisible: true } now && TopLevel.GetTopLevel(now) is not null) return;   // already on something real
        if (_focusable.TryGetValue(key, out var target) || _focusable.TryGetValue(NewKey() ?? "", out target) || _focusable.TryGetValue("create-name", out target)) target.Focus();
    }, DispatcherPriority.Input);

    private T Keyed<T>(T control, string key) where T : Control { control.Tag = key; _focusable[key] = control; return control; }

    /// <summary>Shows the store as it is now (another device's changes arrived by sync).</summary>
    public void Refresh()
    {
        var table = Selected;
        var draft = _news.ToDictionary(pair => pair.Key, pair => pair.Value.Text);
        if (Selected is null || _store.GetType(Selected) is null) Selected = _store.Types.FirstOrDefault()?.Name;
        Rebuild();
        if (Selected == table)
            foreach (var (field, text) in draft)
                if (_news.TryGetValue(field, out var box)) box.Text = text;
    }

    private void Rebuild(string? focus = null)
    {
        focus ??= FocusKey();
        _cells.Clear();
        _focusable.Clear();
        _focusable[(string)_name.Tag!] = _name; _focusable[(string)_columns.Tag!] = _columns;
        _root.Children.Clear();
        _root.Children.Add(Label("Tabelas tipadas", UrbeTokens.Type.Title));
        _root.Children.Add(_error);

        // the tables that exist: one chip each
        if (_store.Types.Count > 0)
        {
            var chips = new WrapPanel { Orientation = Orientation.Horizontal };
            foreach (var t in _store.Types)
            {
                var chip = Keyed(new UrbeButton(t.Name, t.Name == Selected ? ButtonKind.Primary : ButtonKind.Secondary) { Margin = new Thickness(0, 0, UrbeTokens.Space.S, UrbeTokens.Space.S) }, "chip:" + t.Name);
                var name = t.Name;
                chip.Click += (_, _) => { Selected = name; _news.Clear(); Fail(null); Rebuild("chip:" + name); };
                chips.Children.Add(chip);
            }
            _root.Children.Add(chips);
        }

        if (Selected is not null && _store.GetType(Selected) is { } def) _root.Children.Add(Grid(def));

        _focusable["create-make"] = (Control)_create.Children[^1];
        _root.Children.Add(_create);
        if (focus is not null) FocusKeyLater(focus);
    }

    private StackPanel BuildCreate()
    {
        var create = new StackPanel { Spacing = UrbeTokens.Space.S };
        create.Children.Add(Label("Nova tabela", UrbeTokens.Type.Label, C.TextSecondary));
        create.Children.Add(_name);
        create.Children.Add(_columns);
        var make = new UrbeButton("Criar tabela", ButtonKind.Secondary, UrbeTheme.Icons.Plus) { HorizontalAlignment = HorizontalAlignment.Left, Tag = "create-make" };
        make.Click += (_, _) => { if (CreateTable(_name.Text ?? "", _columns.Text ?? "")) { _name.Text = ""; _columns.Text = ""; } };
        create.Children.Add(make);
        return create;
    }

    private Control Grid(TypeDef def)
    {
        var rows = _store.List(def.Name);
        var grid = new Grid { RowSpacing = UrbeTokens.Space.Xs, ColumnSpacing = UrbeTokens.Space.Xs };
        for (int c = 0; c < def.Fields.Count; c++) grid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(140)));
        grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        void Place(Control cell, int r, int c) { Avalonia.Controls.Grid.SetRow(cell, r); Avalonia.Controls.Grid.SetColumn(cell, c); grid.Children.Add(cell); }

        for (int r = 0; r < rows.Count + 2; r++) grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (int c = 0; c < def.Fields.Count; c++)
        {
            var f = def.Fields[c];
            var kind = f.Kind switch { FieldKind.Number => "número", FieldKind.Boolean => "sim/não", FieldKind.Date => "data", FieldKind.Derived => "calculado", FieldKind.Reference => "→ " + f.RefType, _ => "texto" };
            if (f.Required) kind += ", obrigatório";
            if (f.Unique) kind += ", único";
            var head = new StackPanel { Margin = new Thickness(4, 0, 0, 4) };
            head.Children.Add(Label(f.Name, UrbeTokens.Type.Label));
            head.Children.Add(Label(kind, UrbeTokens.Type.Caption, C.TextTertiary));
            Place(head, 0, c);
        }
        for (int r = 0; r < rows.Count; r++)
        {
            var row = rows[r];
            for (int c = 0; c < def.Fields.Count; c++)
            {
                var f = def.Fields[c];
                var box = Keyed(Field($"{f.Name}, linha {r + 1}", ""), $"cell:{r}:{f.Name}");
                box.Text = ShowCell(f, row.Values.GetValueOrDefault(f.Name));
                if (f.Kind == FieldKind.Derived) { box.IsReadOnly = true; box.Opacity = .75; }
                else
                {
                    var original = box.Text;
                    _cells.Add((box, original));
                    void Commit()
                    {
                        if (box.Text != original)
                        {
                            original = box.Text;   // one attempt per edit; a refusal rebuilds the row with the stored value
                            EditCell(row.Id, row.Revision, f.Name, box.Text ?? "");
                        }
                        CellEditEnded?.Invoke();
                    }
                    box.KeyDown += (_, e) =>
                    {
                        if (e.Key == Key.Enter) { Commit(); e.Handled = true; }
                        else if (e.Key == Key.Escape && box.Text != original)
                        {
                            box.Text = original;   // first Esc undoes the edit, the next one closes the screen
                            e.Handled = true;
                            CellEditEnded?.Invoke();
                        }
                    };
                    box.LostFocus += (_, _) => Commit();
                }
                Place(box, r + 1, c);
            }
            var del = Keyed(new UrbeIconButton(UrbeTheme.Icons.Close, $"Excluir linha {r + 1}", 18), "del:" + r);
            del.Click += (_, _) => DeleteRow(row.Id, row.Revision);
            Place(del, r + 1, def.Fields.Count);
        }

        // the new row
        _news.Clear();
        for (int c = 0; c < def.Fields.Count; c++)
        {
            var f = def.Fields[c];
            if (f.Kind == FieldKind.Derived) continue;
            var box = Keyed(Field("Novo " + f.Name, "novo"), "new:" + f.Name);
            _news[f.Name] = box;
            Place(box, rows.Count + 1, c);
        }
        var add = Keyed(new UrbeButton("Adicionar linha", ButtonKind.Primary, UrbeTheme.Icons.Plus) { Margin = new Thickness(0, UrbeTokens.Space.S, 0, 0) }, "add");
        add.Click += (_, _) => AddRow(_news.ToDictionary(p => p.Key, p => p.Value.Text ?? ""));

        var panel = new StackPanel { Spacing = UrbeTokens.Space.S };
        panel.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = grid });
        panel.Children.Add(add);
        return panel;
    }
}
