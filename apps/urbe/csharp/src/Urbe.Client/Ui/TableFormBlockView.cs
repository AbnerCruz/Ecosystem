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
    private readonly Dictionary<string, TextBox> _boxes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TextBlock> _errors = new(StringComparer.Ordinal);
    private readonly TextBlock _message;
    private readonly Button _save;

    public string? Table => _table;
    public string Message => _message.Text ?? "";
    public bool Available { get; }

    public TableFormBlockView(string code, double size, Func<ITypedDataStore?> store)
    {
        _store = store;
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
            var fields = _store() is { } db ? TableFormBlock.Fields(db, _table) : null;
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
                    var box = new TextBox { PlaceholderText = Hint(f), MinHeight = 40 };
                    Avalonia.Automation.AutomationProperties.SetName(box, f.Name);
                    _boxes[f.Name] = box;
                    // entry ergonomics: Enter goes to the next field, and from the last one it saves (the same Salvar, never anything else)
                    box.KeyDown += (_, e) =>
                    {
                        if (e.Key != Avalonia.Input.Key.Enter) return;
                        e.Handled = true;
                        var order = _boxes.Values.ToList();
                        var at = order.IndexOf(box);
                        if (at >= 0 && at < order.Count - 1) order[at + 1].Focus();
                        else Save();
                    };
                    var error = new TextBlock { IsVisible = false, FontSize = size * .85, TextWrapping = TextWrapping.Wrap, Foreground = UrbeTheme.Brush(UrbeTheme.Danger) };
                    _errors[f.Name] = error;
                    panel.Children.Add(new TextBlock { Text = f.Name + (f.Required ? " *" : ""), FontSize = size * .9, FontWeight = FontWeight.SemiBold, Foreground = UrbeTheme.Brush(UrbeTheme.Text2) });
                    panel.Children.Add(box);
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

    /// <summary>Sets a field's text (what a person typing does); used by the tests.</summary>
    public void SetField(string name, string text) => _boxes[name].Text = text;
    public string? ErrorOf(string name) => _errors.TryGetValue(name, out var e) && e.IsVisible ? e.Text : null;

    /// <summary>What Salvar does.</summary>
    public bool Save()
    {
        if (_store() is not { } db) { Say("O banco de dados não está disponível agora.", danger: true); return false; }
        foreach (var e in _errors.Values) e.IsVisible = false;
        var result = TableFormBlock.Submit(db, _table, _boxes.ToDictionary(b => b.Key, b => b.Value.Text ?? ""));
        foreach (var (field, text) in result.Errors)
            if (_errors.TryGetValue(field, out var label)) { label.Text = text; label.IsVisible = true; }
        if (result.Saved)
        {
            foreach (var box in _boxes.Values) box.Text = "";
            Say("Linha salva em " + _table + ".", danger: false);
            _boxes.Values.FirstOrDefault()?.Focus();   // ready for the next row
        }
        else
        {
            Say(result.Message ?? "Não foi possível salvar.", danger: true);
            if (result.Errors.Keys.FirstOrDefault(k => _boxes.ContainsKey(k)) is { } first) _boxes[first].Focus();   // the first mistake is where the cursor goes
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
