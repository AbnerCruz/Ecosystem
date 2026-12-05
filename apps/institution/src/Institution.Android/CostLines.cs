using System.Text.Json.Nodes;
using Android.Views;
using static Institution.Android.Ui;

namespace Institution.Android;

public static class CostLines
{
    /// <summary>Cost of the whole mission tree with its source; unknown parts make it "parcial", never a fake zero.</summary>
    public static List<View> Build(MainActivity A, JsonObject? c)
    {
        var o = new List<View>();
        var t = CostText.Build(c);
        if (t == null) return o;
        o.Add(Section(A, "Consumo"));
        o.Add(Kv(A, "Uso", t.Usage));
        o.Add(Kv(A, "Custo", t.Cost));
        foreach (var d in t.Divergences) { var w = Text(A, "⚠ " + d, 14, bold: true); w.SetTextColor(P.Warn); w.SetPadding(Dp(A, 16), Dp(A, 4), Dp(A, 16), Dp(A, 4)); o.Add(w); }
        return o;
    }

    static View Kv(MainActivity a, string k, string v)
    {
        var c = Col(a); c.SetPadding(Dp(a, 16), Dp(a, 6), Dp(a, 16), Dp(a, 6));
        c.AddView(Text(a, k, 12, muted: true)); c.AddView(Text(a, v, 15));
        return c;
    }
}
