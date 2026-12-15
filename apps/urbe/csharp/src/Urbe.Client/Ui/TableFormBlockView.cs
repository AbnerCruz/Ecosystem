using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Urbe.Core.Data;
using Urbe.Core.Data.Typed;

namespace Urbe.Client.Ui;

/// <summary>
/// P23-a (#1113): a ```formulario block in a note — one field per stored field of the named typed table and a Salvar that adds ONE row.
/// Nothing is written until the person taps Salvar; a table that is not there is said, not invented; mistakes are said per field.
/// </summary>
public sealed class TableFormBlockView : Border
{
    private readonly Func<ITypedDataStore?> _store;
    private readonly string _table;
    private readonly ITypedDataStore? _originalStore;
    private readonly Action? _saved;
    private readonly Dictionary<string, TextBox> _boxes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ComboBox> _choices = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FieldDef> _fieldDefs = new(StringComparer.Ordinal);
    private readonly List<Control> _order = [];
    private readonly Dictionary<string, TextBlock> _errors = new(StringComparer.Ordinal);
    private readonly TextBlock _message;
    private readonly Button _save;

    public string? Table => _table;
    public string Message => _message.Text ?? "";
    public bool Available { get; }

    public TableFormBlockView(string code, double size, Func<ITypedDataStore?> store, Action? saved = null)
    {
        _store = store;
        _saved = saved;
        var panel = new StackPanel { Spacing = 8 };
        _message = new TextBlock { FontSize = size * .9, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        _save = new Button { Content = "Salvar", MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Left };
        Avalonia.Automation.AutomationProperties.SetName(_save, "Salvar uma linha");
        if (TableFormBlock.Parse(code) is not { } spec)
        {
            _table = "";
            Say("Diga a tabela: destino: tabela:Nome", danger: true);
            panel.Children.Add(_message);
        }
        else
        {
            _table = spec.Table;
            _originalStore = _store();
            var fields = _originalStore is { } db ? TableFormBlock.Fields(db, _table) : null;
            if (fields is null)
            {
                Say("A tabela “" + _table + "” não está no seu banco de dados; crie-a em Tabela de dados.", danger: true);
                panel.Children.Add(_message);
            }
            else
            {
                Available = true;
                foreach (var f in fields)
                {
                    _fieldDefs[f.Name] = f;
                    Control input;
                    if (f.Kind == FieldKind.Reference)
                    {
                        // P23-b: a reference is CHOSEN from the rows of the other table (stable id stored, readable label shown); never typed, never auto-picked
                        var combo = new ComboBox { MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = f.Required ? "escolha uma linha" : "" };
                        Avalonia.Automation.AutomationProperties.SetName(combo, f.Name);
                        _choices[f.Name] = combo;
                        FillChoices(combo, f, null);
                        combo.DropDownOpened += (_, _) => FillChoices(combo, f, ChosenId(combo));   // the list is read again when opened: rows made meanwhile are there
                        input = combo;
                    }
                    else
                    {
                        var box = new TextBox { PlaceholderText = Hint(f), MinHeight = 40 };
                        Avalonia.Automation.AutomationProperties.SetName(box, f.Name);
                        _boxes[f.Name] = box;
                        // entry ergonomics: Enter goes to the next field, and from the last one it saves (the same Salvar, never anything else)
                        box.KeyDown += (_, e) =>
                        {
                            if (e.Key != Avalonia.Input.Key.Enter) return;
                            e.Handled = true;
                            var at = _order.IndexOf(box);
                            if (at >= 0 && at < _order.Count - 1) _order[at + 1].Focus();
                            else Save();
                        };
                        input = box;
                    }
                    _order.Add(input);
                    var error = new TextBlock { IsVisible = false, FontSize = size * .85, TextWrapping = TextWrapping.Wrap, Foreground = UrbeTheme.Brush(UrbeTheme.Danger) };
                    _errors[f.Name] = error;
                    panel.Children.Add(new TextBlock { Text = f.Name + (f.Required ? " *" : ""), FontSize = size * .9, FontWeight = FontWeight.SemiBold, Foreground = UrbeTheme.Brush(UrbeTheme.Text2) });
                    panel.Children.Add(input);
                    panel.Children.Add(error);
                }
                _save.Click += (_, e) => { e.Handled = true; Save(); };
                panel.Children.Add(_save);
                panel.Children.Add(_message);
            }
        }
        Child = panel;
        Padding = new Thickness(12, 10);
        BorderThickness = new Thickness(1);
        BorderBrush = UrbeTheme.Brush(UrbeTheme.Line2);
        CornerRadius = new CornerRadius(10);
        Avalonia.Automation.AutomationProperties.SetName(this, "Formulário para a tabela " + _table);
    }

    private static string Hint(FieldDef f) => f.Kind switch
    {
        FieldKind.Number => "número", FieldKind.Date => "data (aaaa-mm-dd)", FieldKind.Boolean => "sim ou não", _ => ""
    };

    /// <summary>The first entry is always "nothing chosen" (empty when optional); the rest are the rows, each with its stable id as Tag.</summary>
    private void FillChoices(ComboBox combo, FieldDef f, string? keep)
    {
        var db = _store();
        var items = new List<ComboBoxItem> { new() { Content = f.Required ? "— escolha —" : "— vazio —", Tag = "" } };
        if (db is not null) items.AddRange(TableFormBlock.Options(db, f).Select(o => new ComboBoxItem { Content = o.Label, Tag = o.Id }));
        combo.ItemsSource = items;
        combo.SelectedItem = items.FirstOrDefault(i => (string?)i.Tag == keep) ?? items[0];
    }

    private static string ChosenId(ComboBox c) => (c.SelectedItem as ComboBoxItem)?.Tag as string ?? "";

    /// <summary>The labels offered by a reference field, in order (the first is "nothing chosen"); used by the tests.</summary>
    public IReadOnlyList<string> ChoicesOf(string name) => _choices[name].Items.OfType<ComboBoxItem>().Select(i => i.Content?.ToString() ?? "").ToList();

    /// <summary>Chooses the offered entry at <paramref name="index"/> (what a person picking does); used by the tests.</summary>
    public void Choose(string name, int index)
    {
        var combo = _choices[name];
        combo.SelectedItem = combo.Items.OfType<ComboBoxItem>().ElementAt(index);
    }

    /// <summary>Sets a field's text (what a person typing does); used by the tests.</summary>
    public void SetField(string name, string text) => _boxes[name].Text = text;
    public string? ErrorOf(string name) => _errors.TryGetValue(name, out var e) && e.IsVisible ? e.Text : null;

    /// <summary>What Salvar does.</summary>
    public bool Save()
    {
        if (!Available || _store() is not { } db || !ReferenceEquals(db, _originalStore)) { Say("O banco de dados não está disponível agora.", danger: true); return false; }
        foreach (var e in _errors.Values) e.IsVisible = false;
        var result = TableFormBlock.Submit(db, _table, _boxes.ToDictionary(b => b.Key, b => b.Value.Text ?? "")
            .Concat(_choices.Select(c => new KeyValuePair<string, string>(c.Key, ChosenId(c.Value)))).ToDictionary(k => k.Key, k => k.Value));
        foreach (var (field, text) in result.Errors)
            if (_errors.TryGetValue(field, out var label)) { label.Text = text; label.IsVisible = true; }
        if (result.Saved)
        {
            foreach (var box in _boxes.Values) box.Text = "";
            foreach (var (name, combo) in _choices) FillChoices(combo, _fieldDefs[name], null);
            Say("Linha salva em " + _table + ".", danger: false);
            _saved?.Invoke();
            _order.FirstOrDefault()?.Focus();   // ready for the next row
        }
        else
        {
            Say(result.Message ?? "Não foi possível salvar.", danger: true);
            if (_order.FirstOrDefault(c => result.Errors.ContainsKey(Avalonia.Automation.AutomationProperties.GetName(c) ?? "")) is { } first) first.Focus();   // the first mistake is where the cursor goes
        }
        return result.Saved;
    }

    private void Say(string text, bool danger)
    {
        _message.Text = text;
        _message.Foreground = UrbeTheme.Brush(danger ? UrbeTheme.Danger : UrbeTheme.Ok);
        _message.IsVisible = true;
    }
}
