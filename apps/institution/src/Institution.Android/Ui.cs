using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Android.Content;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Text;
using Android.Text.Method;
using Android.Util;
using Android.Views;
using Android.Widget;

namespace Institution.Android;

/// <summary>Semantic palette (light/dark from the system). Roles, not a brand: text, muted, surface, accent, states.</summary>
public sealed class Palette
{
    public Color Bg, Surface, Fg, Muted, Line, Accent, Good, Warn, Bad, AgentTint, HumanTint;
    public static Palette For(Context c)
    {
        var night = (c.Resources!.Configuration!.UiMode & UiMode.NightMask) == UiMode.NightYes;
        return night
            ? new Palette { Bg = Color.ParseColor("#111418"), Surface = Color.ParseColor("#1B2027"), Fg = Color.ParseColor("#E7EBF0"), Muted = Color.ParseColor("#9AA4B2"), Line = Color.ParseColor("#2A313B"), Accent = Color.ParseColor("#6FA3F0"), Good = Color.ParseColor("#5BC28A"), Warn = Color.ParseColor("#E6B450"), Bad = Color.ParseColor("#EF7A7A"), AgentTint = Color.ParseColor("#1E2B3D"), HumanTint = Color.ParseColor("#23282F") }
            : new Palette { Bg = Color.ParseColor("#F7F8FA"), Surface = Color.White, Fg = Color.ParseColor("#16191D"), Muted = Color.ParseColor("#5D6773"), Line = Color.ParseColor("#E3E6EA"), Accent = Color.ParseColor("#2F6FD1"), Good = Color.ParseColor("#1E8A50"), Warn = Color.ParseColor("#9A6A00"), Bad = Color.ParseColor("#C23B3B"), AgentTint = Color.ParseColor("#EAF1FC"), HumanTint = Color.ParseColor("#F0F1F3") };
    }
}

public static class Ui
{
    public static Palette P = null!;
    public static int Dp(Context c, float v) => (int)TypedValue.ApplyDimension(ComplexUnitType.Dip, v, c.Resources!.DisplayMetrics);

    public static TextView Text(Context c, string? s, float sp = 15, bool bold = false, bool muted = false, int maxLines = 0)
    {
        var t = new TextView(c) { Text = s ?? "" };
        t.SetTextSize(ComplexUnitType.Sp, sp);
        t.SetTextColor(muted ? P.Muted : P.Fg);
        if (bold) t.SetTypeface(null, TypefaceStyle.Bold);
        if (maxLines > 0) { t.SetMaxLines(maxLines); t.Ellipsize = TextUtils.TruncateAt.End; }
        return t;
    }

    public static LinearLayout Col(Context c, int padDp = 0) { var l = new LinearLayout(c) { Orientation = global::Android.Widget.Orientation.Vertical }; if (padDp > 0) l.SetPadding(Dp(c, padDp), Dp(c, padDp), Dp(c, padDp), Dp(c, padDp)); return l; }
    public static LinearLayout Row(Context c) => new(c) { Orientation = global::Android.Widget.Orientation.Horizontal };
    public static LinearLayout.LayoutParams Wide(int h = ViewGroup.LayoutParams.WrapContent) => new(ViewGroup.LayoutParams.MatchParent, h);
    public static LinearLayout.LayoutParams Weight(float w = 1) => new(0, ViewGroup.LayoutParams.WrapContent, w);

    /// <summary>Small state label with color by meaning (never only color: the word is always shown).</summary>
    public static TextView Badge(Context c, string state)
    {
        var col = state switch
        {
            "done" or "completed" or "active" or "approved" or "healthy" or "ok" or "tested" => P.Good,
            "failed" or "cancelled" or "rejected" or "suspended" or "disabled" or "error" or "archived" => P.Bad,
            "waiting" or "waiting_dependency" or "waiting_approval" or "review" or "pending" or "blocked" or "queued" or "draft" => P.Warn,
            _ => P.Accent,
        };
        var t = Text(c, Label(state), 12, bold: true);
        t.SetTextColor(col);
        var bg = new GradientDrawable(); bg.SetCornerRadius(Dp(c, 10)); bg.SetStroke(Dp(c, 1), col);
        t.Background = bg; t.SetPadding(Dp(c, 8), Dp(c, 2), Dp(c, 8), Dp(c, 2));
        return t;
    }

    public static string Label(string s) => s switch
    {
        "open" => "aberta", "ready" => "pronta", "in_progress" => "em execução", "waiting_dependency" => "aguardando dependência", "waiting_approval" => "aguardando aprovação",
        "blocked" => "bloqueada", "review" => "em revisão", "done" => "concluída", "failed" => "falhou", "cancelled" => "cancelada", "queued" => "na fila", "acquired" => "adquirida",
        "running" => "trabalhando", "waiting" => "aguardando", "completed" => "concluída", "interrupted" => "interrompida", "active" => "ativo", "suspended" => "suspenso",
        "archived" => "arquivada", "disabled" => "desativado", "pending" => "pendente", "approved" => "aprovada", "rejected" => "rejeitada", "used" => "usada", "draft" => "rascunho", "tested" => "testada",
        _ => s,
    };

    public static string WaitLabel(string? reason)
    {
        if (string.IsNullOrEmpty(reason)) return "";
        var k = reason.Split(':')[0];
        var human = k switch
        {
            "no_provider" => "sem provedor de modelo", "provider_auth" => "credencial do provedor recusada", "provider_no_credits" => "provedor sem créditos",
            "rate_limited" or "rate_limited (429)" => "limite do provedor (429), nova tentativa agendada", "credentials_missing" => "segredo do provedor não configurado",
            "budget_insufficient" => "orçamento insuficiente", "budget_suspended" => "orçamento suspenso", "cost_unknown" => "custo do provedor não declarado",
            "approval" => "aguardando aprovação", "agent_suspended" => "agente suspenso", "org_suspended" => "organização suspensa", "suspended" => "instância suspensa",
            "provider_transient" => "falha temporária do provedor", "unknown_outcome" => "resultado incerto do provedor; reconciliando", "no_model" => "modelo não selecionado",
            _ => k,
        };
        return human;
    }

    public static View Divider(Context c) { var v = new View(c); v.SetBackgroundColor(P.Line); v.LayoutParameters = Wide(Math.Max(1, Dp(c, 0.7f))); return v; }

    public static LinearLayout ListRow(Context c, string title, string? subtitle, string? badge = null, Action? onTap = null, Action? onLong = null)
    {
        var row = Row(c); row.SetPadding(Dp(c, 16), Dp(c, 12), Dp(c, 16), Dp(c, 12)); row.SetGravity(GravityFlags.CenterVertical);
        var col = Col(c);
        col.AddView(Text(c, title, 16, maxLines: 2));
        if (!string.IsNullOrEmpty(subtitle)) col.AddView(Text(c, subtitle, 13, muted: true, maxLines: 2));
        row.AddView(col, Weight());
        if (badge != null) row.AddView(Badge(c, badge));
        if (onTap != null) { row.Clickable = true; row.Click += (_, _) => onTap(); Ripple(c, row); }
        if (onLong != null) row.LongClick += (_, _) => onLong();
        return row;
    }

    public static void Ripple(Context c, View v)
    {
        var tv = new TypedValue();
        c.Theme!.ResolveAttribute(global::Android.Resource.Attribute.SelectableItemBackground, tv, true);
        v.SetBackgroundResource(tv.ResourceId);
    }

    public static TextView Section(Context c, string s)
    {
        var t = Text(c, s.ToUpperInvariant(), 12, bold: true, muted: true);
        t.SetPadding(Dp(c, 16), Dp(c, 18), Dp(c, 16), Dp(c, 6));
        t.LetterSpacing = 0.06f;
        return t;
    }

    public static Button Action(Context c, string label, Action a, bool primary = false)
    {
        var b = new Button(c) { Text = label };
        b.SetAllCaps(false);
        if (primary) { b.SetTextColor(Color.White); var d = new GradientDrawable(); d.SetCornerRadius(Dp(c, 20)); d.SetColor(P.Accent); b.Background = d; b.SetPadding(Dp(c, 18), 0, Dp(c, 18), 0); }
        b.Click += (_, _) => a();
        return b;
    }

    public static EditText Field(Context c, string hint, string? value = null, bool multi = false, bool secret = false, InputTypes? type = null)
    {
        var e = new EditText(c) { Hint = hint, Text = value ?? "" };
        e.SetTextColor(P.Fg); e.SetHintTextColor(P.Muted);
        e.InputType = type ?? (secret ? InputTypes.ClassText | InputTypes.TextVariationPassword | InputTypes.TextFlagNoSuggestions : multi ? InputTypes.ClassText | InputTypes.TextFlagMultiLine | InputTypes.TextFlagCapSentences : InputTypes.ClassText | InputTypes.TextFlagCapSentences);
        if (secret) e.ImportantForAutofill = ImportantForAutofill.NoExcludeDescendants;
        if (multi) { e.SetMinLines(2); e.SetMaxLines(8); e.Gravity = GravityFlags.Top | GravityFlags.Start; }
        return e;
    }

    /// <summary>Minimal Markdown → styled text: headings, bold, italics, inline code, links, bullet lists.</summary>
    public static void SetMarkdown(TextView t, string md)
    {
        var h = WebUtility.HtmlEncode(md);
        h = Regex.Replace(h, @"^#{1,6}\s*(.+)$", "<b>$1</b>", RegexOptions.Multiline);
        h = Regex.Replace(h, @"\*\*(.+?)\*\*", "<b>$1</b>");
        h = Regex.Replace(h, @"(?<![\*\w])\*(?!\s)(.+?)\*(?!\w)", "<i>$1</i>");
        h = Regex.Replace(h, @"`([^`]+)`", "<tt>$1</tt>");
        h = Regex.Replace(h, @"\[([^\]]+)\]\((https?://[^\s)]+)\)", "<a href=\"$2\">$1</a>");
        h = Regex.Replace(h, @"^\s*[-*]\s+", "• ", RegexOptions.Multiline);
        h = h.Replace("\n", "<br>");
        t.TextFormatted = Html.FromHtml(h, FromHtmlOptions.ModeCompact);
        t.MovementMethod = LinkMovementMethod.Instance;
        t.SetLinkTextColor(P.Accent);
    }

    public static string When(string? iso)
    {
        if (iso == null || !DateTimeOffset.TryParse(iso, out var d)) return "";
        var local = d.ToLocalTime();
        return local.Date == DateTimeOffset.Now.Date ? local.ToString("HH:mm") : local.ToString("dd/MM HH:mm");
    }

    public static string S(JsonNode? n, string k) => n?[k]?.ToString() ?? "";
}
