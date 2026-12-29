using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Mai.Client;

internal static class Elements
{
    internal static readonly IBrush Ink = Brush.Parse("#17233A"), Muted = Brush.Parse("#54647A"),
        Accent = Brush.Parse("#5245BD"), Surface = Brush.Parse("#F5F6FA"), Tint = Brush.Parse("#EAE7FF"),
        Error = Brush.Parse("#A03140"), Hair = Brush.Parse("#E2E6EF");
    internal const string PinPath = "M8 3 H16 M9 3 V10 L5 14 H19 L15 10 V3 M12 14 V21";
    internal const string BackPath = "M 20 12 H4 M 11 5 L4 12 L11 19";
    internal const string Renew = "M20 5 V11 H14 M20 11 A8 8 0 1 0 19 16";
    internal const string Person = "M16 8 A4 4 0 1 1 8 8 A4 4 0 1 1 16 8 M4 21 C4 13 20 13 20 21";
    internal const string Search = "M17 10 A7 7 0 1 1 3 10 A7 7 0 1 1 17 10 M15 15 L21 21";
    internal const string Close = "M5 5 L19 19 M5 19 L19 5";
    internal const string Reply = "M10 5 L3 12 L10 19 M3 12 H13 Q21 12 21 20";
    internal const string Send = "M12 21 V3 M4 11 L12 3 L20 11";

    internal static TextBlock Label(string text, double size=15, IBrush? color=null, bool bold=false, bool wrap=false)
        => new() { Text=text, FontSize=size, Foreground=color ?? Ink,
            FontWeight=bold ? FontWeight.SemiBold : FontWeight.Normal,
            TextWrapping=wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            TextTrimming=wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
            VerticalAlignment=VerticalAlignment.Center };

    internal static Grid Row(string columns, params Control[] items)
    {
        var grid = new Grid { ColumnDefinitions=new(columns), ColumnSpacing=8 };
        for (int i=0; i<items.Length; i++) { Grid.SetColumn(items[i],i); grid.Children.Add(items[i]); }
        return grid;
    }

    internal static Grid Column(string rows, params Control[] items)
    {
        var grid = new Grid { RowDefinitions=new(rows) };
        for (int i=0; i<items.Length; i++) { Grid.SetRow(items[i],i); grid.Children.Add(items[i]); }
        return grid;
    }

    internal static Button ActionButton(string name, string text, bool primary=false)
    {
        var b = new Button { Name=name, Content=text, MinHeight=48, MinWidth=48,
            HorizontalContentAlignment=HorizontalAlignment.Center, VerticalContentAlignment=VerticalAlignment.Center,
            Background=primary ? Accent : Brushes.Transparent, Foreground=primary ? Brushes.White : Accent,
            BorderThickness=new(0), Padding=new(14,6), CornerRadius=new(18), FontWeight=FontWeight.SemiBold };
        AutomationProperties.SetName(b,text);
        return b;
    }

    internal static Control Glyph(string data, IBrush? brush=null, double size=20) =>
        new Avalonia.Controls.Shapes.Path { Data=Geometry.Parse(data), Stroke=brush ?? Ink, StrokeThickness=2,
            StrokeLineCap=PenLineCap.Round, StrokeJoin=PenLineJoin.Round, Stretch=Stretch.Uniform,
            Width=size, Height=size, HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center };

    internal static Button Icon(string name, string label, string path, bool primary=false)
    {
        var b = ActionButton(name,label,primary);
        b.Content=Glyph(path,primary ? Brushes.White : Ink);
        b.CornerRadius=new(24);
        b.Padding=new(0);
        b.Width=b.Height=48;
        ToolTip.SetTip(b,label);
        return b;
    }

    internal static TextBox Input(string name,string hint)
    {
        var box = new TextBox { Name=name, PlaceholderText=hint, PlaceholderForeground=Muted, MinHeight=48, Padding=new(14,10),
            VerticalContentAlignment=VerticalAlignment.Center, CornerRadius=new(18), BorderBrush=Hair,
            Background=Brushes.White, Foreground=Ink, FontSize=16, MaxLength=200 };
        AutomationProperties.SetName(box,hint);
        return box;
    }

    internal static bool Matches(string text,string query) =>
        CultureInfo.GetCultureInfo("pt-BR").CompareInfo.IndexOf(text,query.Trim(),
            CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace)>=0;

    internal static string When(string? date) => DateTimeOffset.TryParse(date,CultureInfo.InvariantCulture,
        DateTimeStyles.AssumeUniversal,out var t) ? t.ToLocalTime().ToString(
        t.LocalDateTime.Date==DateTime.Today ? "HH:mm" : "dd/MM",CultureInfo.InvariantCulture) : "";

    internal static Border Avatar(string title)
    {
        var name = title.Trim();
        var initial = name.Length==0 ? "?" : StringInfo.GetNextTextElement(name).ToUpperInvariant();
        return new Border { Width=46, Height=46, Background=Tint, CornerRadius=new(16),
            Child=new TextBlock { Text=initial, FontSize=19, FontWeight=FontWeight.SemiBold, Foreground=Accent,
                HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center } };
    }
}
