using Android.App;
using Android.Content;
using Android.Text;
using Android.Views;
using Android.Widget;
using static Institution.Android.Ui;

namespace Institution.Android;

/// <summary>An option the app knows: shown by name and description, never typed as an id (docs/ux/CRITERIOS-E-ALTERNATIVAS.md C1).</summary>
public sealed record Choice(string Id, string Name, string? Description = null, string? Badge = null);

/// <summary>Field of a question form. Text only for intent/names; known options are Choice lists; advanced fields hide behind "Mais opções".</summary>
public abstract record Q(string Key, string Label, string? Help = null, bool Optional = false, bool Advanced = false);
public sealed record QText(string Key, string Label, string? Value = null, bool Multi = false, bool Secret = false, string? Help = null, bool Optional = false, bool Advanced = false, string? Example = null) : Q(Key, Label, Help, Optional, Advanced);
public sealed record QOne(string Key, string Label, IReadOnlyList<Choice> Choices, string? Value = null, string? Help = null, bool Optional = false, bool Advanced = false, string? EmptyHelp = null) : Q(Key, Label, Help, Optional, Advanced);
public sealed record QMany(string Key, string Label, IReadOnlyList<Choice> Choices, IReadOnlyList<string>? Value = null, string? Help = null, bool Optional = false, bool Advanced = false) : Q(Key, Label, Help, Optional, Advanced);
public sealed record QToggle(string Key, string Label, bool Value = false, string? Help = null, bool Advanced = false) : Q(Key, Label, Help, true, Advanced);

public static class Forms
{
    /// <summary>
    /// Shows a question form. Values: text → string; one → id; many → comma-joined ids (internal only, never shown); toggle → "true"/"false".
    /// Required fields are validated before submit; errors appear in a summary at the top and next to the field (GOV.UK error summary pattern).
    /// </summary>
    public static void Ask(MainActivity a, string title, IReadOnlyList<Q> qs, Func<Dictionary<string, string>, Task<bool>> submit, string ok = "Salvar", string? intro = null)
    {
        var col = Col(a, 16);
        var summary = Text(a, "", 14, bold: true); summary.SetTextColor(P.Bad); summary.Visibility = ViewStates.Gone; col.AddView(summary);
        if (intro != null) { var it = Text(a, intro, 14, muted: true); it.SetPadding(0, 0, 0, Dp(a, 8)); col.AddView(it); }
        var get = new Dictionary<string, Func<string>>();
        var errs = new Dictionary<string, TextView>();
        var adv = Col(a); adv.Visibility = ViewStates.Gone;
        foreach (var q in qs)
        {
            var host = q.Advanced ? adv : col;
            var lbl = Text(a, q.Label + (q.Optional && q is not QToggle ? " (opcional)" : ""), 15, bold: true); lbl.SetPadding(0, Dp(a, 12), 0, Dp(a, 2));
            if (q is not QToggle) host.AddView(lbl);
            if (q.Help != null) host.AddView(Text(a, q.Help, 13, muted: true));
            var err = Text(a, "", 13, bold: true); err.SetTextColor(P.Bad); err.Visibility = ViewStates.Gone; errs[q.Key] = err; host.AddView(err);
            switch (q)
            {
                case QText t:
                    var e = Field(a, t.Example ?? "", t.Value, t.Multi, t.Secret); e.ContentDescription = t.Label; host.AddView(e, Wide());
                    get[q.Key] = () => e.Text?.Trim() ?? "";
                    break;
                case QOne o:
                    var cur = o.Value;
                    var btn = Selector(a, () => o.Choices.FirstOrDefault(c => c.Id == cur));
                    btn.Click += (_, _) => Pick(a, o.Label, o.Choices, cur == null ? [] : [cur], false, sel => { cur = sel.FirstOrDefault(); Refresh(btn, o.Choices.FirstOrDefault(c => c.Id == cur)); }, o.EmptyHelp);
                    host.AddView(btn, Wide());
                    get[q.Key] = () => cur ?? "";
                    break;
                case QMany m:
                    var set = new List<string>(m.Value ?? []);
                    var mb = Selector(a, () => null); RefreshMany(mb, m.Choices, set);
                    mb.Click += (_, _) => Pick(a, m.Label, m.Choices, set, true, sel => { set.Clear(); set.AddRange(sel); RefreshMany(mb, m.Choices, set); });
                    host.AddView(mb, Wide());
                    get[q.Key] = () => string.Join(",", set);
                    break;
                case QToggle tg:
                    var sw = new Switch(a) { Text = tg.Label, Checked = tg.Value }; sw.SetTextColor(P.Fg); sw.TextSize = 15; sw.SetMinHeight(Dp(a, 48));
                    host.AddView(sw, Wide());
                    get[q.Key] = () => sw.Checked ? "true" : "false";
                    break;
            }
        }
        if (qs.Any(q => q.Advanced))
        {
            var more = Text(a, "Mais opções ›", 15, bold: true); more.SetTextColor(P.Accent); more.SetPadding(0, Dp(a, 16), 0, Dp(a, 8)); more.SetMinHeight(Dp(a, 48));
            more.Click += (_, _) => { var open = adv.Visibility != ViewStates.Visible; adv.Visibility = open ? ViewStates.Visible : ViewStates.Gone; more.Text = open ? "Menos opções ‹" : "Mais opções ›"; };
            col.AddView(more); col.AddView(adv, Wide());
        }
        var scroll = new ScrollView(a); scroll.AddView(col);
        var d = new AlertDialog.Builder(a).SetTitle(title)!.SetView(scroll)!.SetPositiveButton(ok, (EventHandler<DialogClickEventArgs>?)null)!.SetNegativeButton("Cancelar", (_, _) => { })!.Create()!;
        d.Show();
        var okBtn = d.GetButton((int)DialogButtonType.Positive)!;
        okBtn.Click += async (_, _) =>
        {
            var values = get.ToDictionary(k => k.Key, v => v.Value());
            var missing = qs.Where(q => !q.Optional && string.IsNullOrEmpty(values[q.Key])).ToList();
            foreach (var kv in errs) kv.Value.Visibility = ViewStates.Gone;
            if (missing.Count > 0)
            {
                foreach (var q in missing) { errs[q.Key].Text = q is QText ? $"Preencha “{q.Label}”." : $"Escolha “{q.Label}”."; errs[q.Key].Visibility = ViewStates.Visible; }
                if (missing.Any(q => q.Advanced)) adv.Visibility = ViewStates.Visible;
                summary.Text = "Há um problema: " + string.Join("; ", missing.Select(q => q.Label)) + ".";
                summary.Visibility = ViewStates.Visible; scroll.SmoothScrollTo(0, 0); summary.AnnounceForAccessibility(summary.Text);
                return;
            }
            summary.Visibility = ViewStates.Gone;
            okBtn.Enabled = false;
            try { if (await submit(values)) d.Dismiss(); }
            finally { if (d.IsShowing) okBtn.Enabled = true; }
        };
    }

    static TextView Selector(Context a, Func<Choice?> current)
    {
        var t = Text(a, "", 15); t.SetMinHeight(Dp(a, 48)); t.Gravity = GravityFlags.CenterVertical;
        t.SetPadding(Dp(a, 12), Dp(a, 8), Dp(a, 12), Dp(a, 8));
        var bg = new global::Android.Graphics.Drawables.GradientDrawable(); bg.SetCornerRadius(Dp(a, 10)); bg.SetStroke(Dp(a, 1), P.Line); t.Background = bg;
        t.Clickable = true; Refresh(t, current());
        return t;
    }
    static void Refresh(TextView t, Choice? c) => t.Text = c == null ? "Escolher ›" : c.Name + (c.Badge != null ? $" · {c.Badge}" : "") + "  ›";
    static void RefreshMany(TextView t, IReadOnlyList<Choice> all, List<string> set)
        => t.Text = set.Count == 0 ? "Nenhuma escolhida ›" : string.Join(", ", all.Where(c => set.Contains(c.Id)).Select(c => c.Name).Take(4)) + (set.Count > 4 ? $" e mais {set.Count - 4}" : "") + "  ›";

    /// <summary>Searchable list with names and descriptions; an empty list explains how to create the first option instead of opening blank.</summary>
    public static void Pick(Activity a, string title, IReadOnlyList<Choice> choices, IReadOnlyList<string> selected, bool many, Action<List<string>> done, string? emptyHelp = null)
    {
        if (choices.Count == 0)
        {
            new AlertDialog.Builder(a).SetTitle(title)!.SetMessage(emptyHelp ?? "Ainda não há opções.")!.SetPositiveButton("Entendi", (_, _) => { })!.Show();
            return;
        }
        var sel = new HashSet<string>(selected);
        var col = Col(a, 8);
        var search = Field(a, "Buscar", null); search.ContentDescription = "Buscar";
        if (choices.Count > 7) col.AddView(search, Wide());
        var list = Col(a); var scroll = new ScrollView(a); scroll.AddView(list);
        col.AddView(scroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(a, 360)));
        AlertDialog? d = null;
        void Render()
        {
            list.RemoveAllViews();
            var q = search.Text?.Trim() ?? "";
            var shown = choices.Where(c => q.Length == 0 || Has(c.Name, q) || Has(c.Description, q) || Has(c.Badge, q)).ToList();
            if (shown.Count == 0) list.AddView(Text(a, "Nada encontrado para “" + q + "”.", 14, muted: true));
            foreach (var c in shown)
            {
                var row = Row(a); row.SetPadding(Dp(a, 4), Dp(a, 10), Dp(a, 4), Dp(a, 10)); row.SetMinimumHeight(Dp(a, 48));
                var texts = Col(a);
                texts.AddView(Text(a, (many ? (sel.Contains(c.Id) ? "☑ " : "☐ ") : (sel.Contains(c.Id) ? "● " : "○ ")) + c.Name, 15, bold: sel.Contains(c.Id)));
                if (c.Description != null) texts.AddView(Text(a, c.Description, 13, muted: true, maxLines: 3));
                row.AddView(texts, Weight());
                if (c.Badge != null) row.AddView(Text(a, c.Badge, 12, muted: true));
                row.Clickable = true; Ripple(a, row);
                row.Click += (_, _) =>
                {
                    if (many) { if (!sel.Remove(c.Id)) sel.Add(c.Id); Render(); }
                    else { done([c.Id]); d?.Dismiss(); }
                };
                list.AddView(row, Wide()); list.AddView(Divider(a));
            }
        }
        search.TextChanged += (_, _) => Render();
        Render();
        var b = new AlertDialog.Builder(a).SetTitle(title)!.SetView(col)!.SetNegativeButton("Cancelar", (_, _) => { })!;
        if (many) b.SetPositiveButton("Pronto", (_, _) => done(choices.Where(c => sel.Contains(c.Id)).Select(c => c.Id).ToList()));
        d = b.Show();
    }

    static bool Has(string? s, string q) => s != null && s.Contains(q, StringComparison.OrdinalIgnoreCase);
}
