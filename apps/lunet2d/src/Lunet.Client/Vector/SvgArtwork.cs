using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Media;

namespace Lunet.Client.VectorArt;

internal sealed class SvgArtwork
{
    internal static readonly XNamespace Svg = "http://www.w3.org/2000/svg";
    internal const string Initial = """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 256 256"></svg>""";
    private static readonly Regex Commands = new(@"^\s*([A-Za-z]+)\s*\(([^()]*)\)\s*,?\s*", RegexOptions.CultureInvariant);
    private static readonly Regex PathSyntax = new(@"^[MmZzLlHhVvCcSsQqTtAaEe\d+.,\-\s]+$", RegexOptions.CultureInvariant);
    private static readonly char[] Separators = [' ', ',', '\n', '\t', '\r'];
    private static readonly HashSet<string> Shared = ["id", "fill", "stroke", "stroke-width", "opacity", "transform", "fill-opacity", "stroke-opacity"];
    private readonly Drawing[] _drawings;
    private sealed record Drawing(Avalonia.Media.Geometry Shape, IBrush? Fill, Pen? Stroke, Matrix Transform, double Opacity);
    private sealed record Style(string Fill, string Stroke, double StrokeWidth, double Opacity, double FillOpacity, double StrokeOpacity);

    private SvgArtwork(XElement root, Rect bounds, Drawing[] drawings)
        => (Root, Bounds, _drawings) = (root, bounds, drawings);
    internal XElement Root { get; }
    internal Rect Bounds { get; }

    internal static SvgArtwork Parse(string source)
    {
        try
        {
            using var text = new StringReader(source);
            using var xml = XmlReader.Create(text, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 2_000_000,
                IgnoreComments = false, IgnoreProcessingInstructions = false
            });
            var document = XDocument.Load(xml);
            // Whitespace around the root (a file ending in a newline, as most editors write) is not an instruction;
            // processing instructions and DOCTYPE still are.
            if (document.Nodes().Any(node => node is not (XElement or XComment) && !(node is XText t && string.IsNullOrWhiteSpace(t.Value))))
                throw new InvalidDataException("O SVG contém instruções externas.");
            var root = document.Root;
            if (root?.Name != Svg + "svg") throw new InvalidDataException("O documento precisa de um SVG com namespace padrão.");
            var bounds = root.Attribute("viewBox") is { } viewBox
                ? ViewBox(viewBox.Value)
                : new Rect(0, 0, Number(root, "width", 256), Number(root, "height", 256));
            if (!(bounds.Width > 0 && bounds.Height > 0)) throw new InvalidDataException("Dimensões SVG inválidas.");
            var shapes = new List<Drawing>();
            Visit(root, new Style("black", "none", 1, 1, 1, 1), Matrix.Identity, shapes, 0);
            return new SvgArtwork(root, bounds, shapes.ToArray());
        }
        catch (Exception ex) when (ex is XmlException or FormatException or ArgumentException or NotSupportedException or OverflowException)
        { throw new InvalidDataException("SVG inválido ou fora do subconjunto editável: " + ex.Message, ex); }
    }

    private static void Visit(XElement item, Style inherited, Matrix parent, List<Drawing> shapes, int depth)
    {
        if (item.Name.Namespace != Svg || depth > 32 || shapes.Count >= 4096)
            throw new InvalidDataException("SVG excede os limites ou usa elementos externos.");
        string element = item.Name.LocalName;
        string[] allowed = element switch
        {
            "svg" when depth == 0 => ["viewBox", "width", "height", "version"],
            "g" => [],
            "rect" => ["x", "y", "width", "height", "rx", "ry"],
            "circle" => ["cx", "cy", "r"],
            "ellipse" => ["cx", "cy", "rx", "ry"],
            "line" => ["x1", "y1", "x2", "y2"],
            "polygon" or "polyline" => ["points"],
            "path" => ["d"],
            _ => throw new InvalidDataException($"Elemento SVG fora do subconjunto: {element}.")
        };
        foreach (var attribute in item.Attributes())
        {
            if (attribute.IsNamespaceDeclaration && depth == 0 && attribute.Value == Svg.NamespaceName) continue;
            if (attribute.Name.Namespace != XNamespace.None || (!Shared.Contains(attribute.Name.LocalName) && !allowed.Contains(attribute.Name.LocalName)))
                throw new InvalidDataException($"Atributo SVG fora do subconjunto: {attribute.Name}.");
        }
        if (item.Nodes().Any(node => node is not (XElement or XComment) && node is not XText ||
            node is XText content && !string.IsNullOrWhiteSpace(content.Value)))
            throw new InvalidDataException("Conteúdo SVG fora do subconjunto.");

        double opacity = Unit(Number(item, "opacity", 1));
        // Flattening group opacity would change pixels where children overlap.
        if ((element is "svg" or "g") && opacity != 1)
            throw new InvalidDataException("Opacidade de grupo exige isolamento de composição.");
        var style = new Style((string?)item.Attribute("fill") ?? inherited.Fill,
            (string?)item.Attribute("stroke") ?? inherited.Stroke, Number(item, "stroke-width", inherited.StrokeWidth),
            opacity, Unit(Number(item, "fill-opacity", inherited.FillOpacity)), Unit(Number(item, "stroke-opacity", inherited.StrokeOpacity)));
        if (style.StrokeWidth < 0) throw new InvalidDataException("Traço com largura negativa.");
        Matrix world = Transform((string?)item.Attribute("transform")) * parent;
        if (element is "svg" or "g")
        {
            foreach (var child in item.Elements()) Visit(child, style, world, shapes, depth + 1);
            return;
        }
        if (item.HasElements) throw new InvalidDataException("Uma forma não pode conter outras formas.");
        var geometry = GeometryFor(item);
        var fill = element == "line" ? null : Brush(style.Fill, style.FillOpacity);
        var stroke = Brush(style.Stroke, style.StrokeOpacity);
        shapes.Add(new Drawing(geometry, fill, stroke is null || style.StrokeWidth == 0 ? null : new Pen(stroke, style.StrokeWidth), world, style.Opacity));
    }

    private static Avalonia.Media.Geometry GeometryFor(XElement item)
    {
        double N(string name, double fallback = 0) => Number(item, name, fallback);
        switch (item.Name.LocalName)
        {
            case "rect":
                if (N("width") < 0 || N("height") < 0 || N("rx") < 0 || N("ry") < 0)
                    throw new InvalidDataException("Dimensões negativas no retângulo.");
                var rect = new Rect(N("x"), N("y"), N("width"), N("height"));
                double rx = Math.Min(rect.Width / 2, N("rx", N("ry"))), ry = Math.Min(rect.Height / 2, N("ry", N("rx")));
                if (rx == 0 && ry == 0) return new RectangleGeometry(rect);
                if (Math.Abs(rx - ry) > 1e-9) throw new InvalidDataException("O retângulo arredondado usa raios iguais.");
                return new RectangleGeometry(rect, rx, ry);
            case "circle":
            case "ellipse":
                double x = N("rx", N("r")), y = N("ry", N("r"));
                if (x < 0 || y < 0) throw new InvalidDataException("Raio negativo.");
                return new EllipseGeometry(new Rect(N("cx") - x, N("cy") - y, 2 * x, 2 * y));
            case "line":
                return new LineGeometry(new Point(N("x1"), N("y1")), new Point(N("x2"), N("y2")));
            case "path":
                string d = (string?)item.Attribute("d") ?? "";
                if (d.Length > 100_000 || !PathSyntax.IsMatch(d)) throw new InvalidDataException("Dados de caminho SVG inválidos.");
                return StreamGeometry.Parse("F1 " + d);
            default:
                var points = Values((string?)item.Attribute("points") ?? "");
                if (points.Length < 4 || points.Length % 2 != 0 || points.Length > 8192)
                    throw new InvalidDataException("Lista de pontos SVG inválida.");
                var g = new StreamGeometry();
                using (var p = g.Open())
                {
                    p.SetFillRule(FillRule.NonZero);
                    p.BeginFigure(new Point(points[0], points[1]), true);
                    for (int i = 2; i < points.Length; i += 2) p.LineTo(new Point(points[i], points[i + 1]));
                    p.EndFigure(item.Name.LocalName == "polygon");
                }
                return g;
        }
    }

    private static Matrix Transform(string? value)
    {
        var matrix = Matrix.Identity;
        while (!string.IsNullOrWhiteSpace(value))
        {
            var match = Commands.Match(value);
            if (!match.Success) throw new InvalidDataException("Transformação SVG inválida.");
            var a = Values(match.Groups[2].Value);
            var step = match.Groups[1].Value switch
            {
                "matrix" when a.Length == 6 => new Matrix(a[0], a[1], a[2], a[3], a[4], a[5]),
                "translate" when a.Length is 1 or 2 => Matrix.CreateTranslation(a[0], a.Length > 1 ? a[1] : 0),
                "scale" when a.Length is 1 or 2 => Matrix.CreateScale(a[0], a.Length > 1 ? a[1] : a[0]),
                "rotate" when a.Length == 1 => Matrix.CreateRotation(a[0] * Math.PI / 180),
                "rotate" when a.Length == 3 => Matrix.CreateTranslation(-a[1], -a[2]) * Matrix.CreateRotation(a[0] * Math.PI / 180) *
                    Matrix.CreateTranslation(a[1], a[2]),
                _ => throw new InvalidDataException("Transformação SVG fora do subconjunto.")
            };
            matrix = step * matrix;
            value = value[match.Length..];
        }
        return matrix;
    }

    internal void Draw(DrawingContext context, Size size)
    {
        var fit = Fit(size);
        using var view = context.PushTransform(Matrix.CreateTranslation(-Bounds.X, -Bounds.Y) *
            Matrix.CreateScale(fit.Scale, fit.Scale) * Matrix.CreateTranslation(fit.X, fit.Y));
        foreach (var node in _drawings)
        {
            using var transform = context.PushTransform(node.Transform);
            using var opacity = context.PushOpacity(node.Opacity);
            context.DrawGeometry(node.Fill, node.Stroke, node.Shape);
        }
    }

    internal Point DocumentPoint(Point point, Size canvas)
    {
        var fit = Fit(canvas);
        return new Point(Bounds.X + (point.X - fit.X) / fit.Scale, Bounds.Y + (point.Y - fit.Y) / fit.Scale);
    }

    private (double Scale, double X, double Y) Fit(Size size)
    {
        double scale = Math.Max(0.00001, Math.Min(size.Width / Bounds.Width, size.Height / Bounds.Height));
        return (scale, (size.Width - Bounds.Width * scale) / 2, (size.Height - Bounds.Height * scale) / 2);
    }

    private static IBrush? Brush(string value, double opacity)
    {
        if (value == "none") return null;
        if (value.Contains('(') || value.Contains(':') || !Color.TryParse(value, out var color))
            throw new InvalidDataException("Use cor sólida nomeada ou hexadecimal no SVG.");
        if (value.StartsWith('#') && value.Length is 5 or 9)
        {
            // SVG hexadecimal alpha is at the end, while Avalonia parses ARGB.
            int alpha = value.Length == 5 ? 1 : 2;
            string reordered = "#" + value[^alpha..] + value[1..^alpha];
            color = Color.Parse(reordered);
        }
        return new SolidColorBrush(color, opacity);
    }

    private static Rect ViewBox(string s)
    {
        var a = Values(s);
        if (a.Length != 4) throw new InvalidDataException("viewBox precisa de quatro números.");
        return new Rect(a[0], a[1], a[2], a[3]);
    }

    private static double[] Values(string s) => s.Split(Separators, StringSplitOptions.RemoveEmptyEntries).Select(Scalar).ToArray();
    private static double Number(XElement node, string key, double fallback) => node.Attribute(key) is { } value ? Scalar(value.Value) : fallback;
    private static double Scalar(string text)
    {
        double value = double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
        if (!double.IsFinite(value) || Math.Abs(value) > 1_000_000) throw new InvalidDataException("Número SVG fora do intervalo.");
        return value;
    }
    private static double Unit(double value) => value is >= 0 and <= 1 ? value : throw new InvalidDataException("Opacidade SVG fora de 0 a 1.");
}
