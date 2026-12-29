using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using AvaloniaEdit.Highlighting;
using Lunet.Client.Ui;
using Lunet.Client.VectorArt;
using Lunet.Core;

namespace Lunet.Client.Views;

public sealed class VectorStudioView : UserControl, ISaveable
{
    private readonly StudioAssetWorkspace _storage;
    private readonly string _path;
    private readonly Action _close;
    private readonly CodeSurface _source = new();
    private readonly TextBlock _notice = LunetUi.Secondary("");
    private readonly ComboBox _shape = new() { ItemsSource = new[] { "Retângulo", "Elipse", "Linha" }, SelectedIndex = 0 };
    private readonly ComboBox _elements = new() { PlaceholderText = "Elemento" };
    private readonly TextBox _fill = Field("Preenchimento", "#7051df");
    private readonly TextBox _stroke = Field("Traço", "#ffffff");
    private readonly TextBox _strokeWidth = Field("Largura do traço", "2");
    private readonly TextBox _width = Field("Largura PNG", "256");
    private readonly TextBox _height = Field("Altura PNG", "256");
    private readonly Stage _stage = new() { ClipToBounds = true };
    private string? _saved;
    private SvgArtwork? _artwork;
    private Point? _start;
    private long _pointer;

    public VectorStudioView(StudioAssetWorkspace storage, string path, Action close)
    {
        (_storage, _path, _close) = (storage, path, close);
        _saved = storage.Exists(path) ? storage.ReadText(path) : null;
        _source.Text = _saved ?? SvgArtwork.Initial;
        _source.Editor.SyntaxHighlighting = CodeSurface.XmlHighlighting();
        var root = new DockPanel();
        var header = LunetUi.StudioHeader("Vetor SVG", path, () => Close(), Button("Salvar", () => Save()));
        Add(root, header, Dock.Top);
        var tools = new WrapPanel
        {
            Children =
            {
                LunetUi.Labeled("Forma", _shape), _fill, _stroke, _strokeWidth, Button("Atualizar prévia", () => Refresh()),
                Button("Desfazer", _source.Undo), Button("Refazer", _source.Redo)
            }
        };
        Add(root, new ScrollViewer { Content = tools, MaxHeight = 128 }, Dock.Top); // two rows of 56 dp fields
        _notice.TextWrapping = TextWrapping.Wrap;
        Add(root, _notice, Dock.Bottom);

        var grid = new Grid();
        var stagePanel = new DockPanel { ClipToBounds = true };
        var stageTools = new WrapPanel
        {
            Children = { LunetUi.Labeled("Elemento", _elements), Button("Aplicar estilo", ApplyStyle), Button("Agrupar", Group),
                _width, _height, ExportButton() }
        };
        Add(stagePanel, new ScrollViewer { Content = stageTools, MaxHeight = 128 }, Dock.Top);
        stagePanel.Children.Add(_stage);
        grid.Children.Add(stagePanel);
        grid.Children.Add(_source.View);
        void Layout(bool wide)
        {
            grid.RowDefinitions = new RowDefinitions(wide ? "*" : "1*,1*");
            grid.ColumnDefinitions = new ColumnDefinitions(wide ? "1*,1*" : "*");
            Grid.SetRow(_source.View, wide ? 0 : 1);
            Grid.SetColumn(_source.View, wide ? 1 : 0);
        }
        Layout(false);
        root.SizeChanged += (_, e) => Layout(e.NewSize.Width >= 780);
        root.Children.Add(grid);
        Content = new Border { Child = root, Padding = new Thickness(LunetTokens.Space.M, 0) };

        _stage.PointerPressed += (_, e) =>
        {
            if (_artwork is null) return;
            _start = e.GetPosition(_stage);
            _pointer = e.Pointer.Id;
            e.Pointer.Capture(_stage);
            e.Handled = true;
        };
        _stage.PointerCaptureLost += (_, _) => _start = null;
        _stage.PointerReleased += (_, e) =>
        {
            if (_start is not { } begin || e.Pointer.Id != _pointer || _artwork is not { } artwork) return;
            _start = null;
            e.Pointer.Capture(null);
            Point end = e.GetPosition(_stage);
            if (Math.Abs(end.X - begin.X) + Math.Abs(end.Y - begin.Y) > 4)
                Insert(artwork.DocumentPoint(begin, _stage.Bounds.Size), artwork.DocumentPoint(end, _stage.Bounds.Size));
            e.Handled = true;
        };
        _source.TextChanged += () => _notice.Text = "Fonte alterada. Atualize a prévia.";
        Refresh();
    }

    public static string NewPath(StudioAssetWorkspace storage)
    {
        int n = 1;
        while (storage.Exists($"Content/Vectors/vetor-{n}.svg")) n++;
        return $"Content/Vectors/vetor-{n}.svg";
    }

    string ISaveable.DocumentPath => _path;
    bool ISaveable.IsDirty => _saved != _source.Text;
    bool ISaveable.TrySave(out string? error)
    {
        var saved = Save();
        error = saved ? null : _notice.Text;
        return saved;
    }

    public bool Close()
    {
        if (!Save()) return false;
        _close();
        return true;
    }

    private bool Refresh()
    {
        try
        {
            var artwork = SvgArtwork.Parse(_source.Text);
            _artwork = _stage.Art = artwork;
            int current = _elements.SelectedIndex;
            _elements.ItemsSource = Shapes(artwork).Select((e, i) => $"{i + 1} · {e.Name.LocalName}").ToArray();
            if (_elements.ItemCount > 0) _elements.SelectedIndex = Math.Clamp(current, 0, _elements.ItemCount - 1);
            _stage.InvalidateVisual();
            _notice.Text = "";
            return true;
        }
        catch (InvalidDataException ex) { _notice.Text = ex.Message; return false; }
    }

    private bool Save()
    {
        if (_saved == _source.Text) return true;
        if (!Refresh()) return false;
        try
        {
            CheckSource();
            if (_saved != _source.Text) _storage.WriteText(_path, _source.Text);
            _saved = _source.Text;
            _notice.Text = "Fonte SVG salva.";
            return true;
        }
        catch (Exception ex) when (Known(ex)) { _notice.Text = ex.Message; return false; }
    }

    private void Export()
    {
        try
        {
            if (!Refresh()) return;
            CheckSource();
            int width = int.Parse(_width.Text ?? "", CultureInfo.InvariantCulture);
            int height = int.Parse(_height.Text ?? "", CultureInfo.InvariantCulture);
            if (width <= 0 || height <= 0 || width > 4096 || height > 4096 || (long)width * height > 4_194_304)
                throw new ArgumentOutOfRangeException(nameof(width), "Use até 4096 pixels por eixo e quatro milhões no total.");
            var stage = new Stage { Art = _artwork };
            var size = new Size(width, height);
            stage.Measure(size);
            stage.Arrange(new Rect(size));
            using var bitmap = new RenderTargetBitmap(new PixelSize(width, height), new Avalonia.Vector(96, 96));
            bitmap.Render(stage);
            using var png = new MemoryStream();
            bitmap.Save(png, PngBitmapEncoderOptions.Default);
            string output = _path[..^4] + ".png";
            _storage.WriteBundle((_path, Encoding.UTF8.GetBytes(_source.Text)), (output, png.ToArray()));
            _saved = _source.Text;
            _notice.Text = "PNG salvo em " + output;
        }
        catch (Exception ex) when (Known(ex)) { _notice.Text = ex.Message; }
    }

    private Button ExportButton()
    {
        var button = Button("Exportar PNG", Export);
        button.Name = "VectorExportPng";
        return button;
    }

    private void CheckSource()
    {
        if ((_storage.Exists(_path) ? _storage.ReadText(_path) : null) != _saved)
            throw new IOException("O SVG mudou desde que foi aberto.");
    }

    private void Insert(Point a, Point b) => Edit(art =>
    {
        double dx = Math.Abs(b.X - a.X), dy = Math.Abs(b.Y - a.Y);
        var item = _shape.SelectedIndex switch
        {
            1 => Element("ellipse", ("cx", (a.X + b.X) / 2), ("cy", (a.Y + b.Y) / 2), ("rx", dx / 2), ("ry", dy / 2)),
            2 => Element("line", ("x1", a.X), ("y1", a.Y), ("x2", b.X), ("y2", b.Y)),
            _ => Element("rect", ("x", Math.Min(a.X, b.X)), ("y", Math.Min(a.Y, b.Y)), ("width", dx), ("height", dy))
        };
        Style(item);
        art.Root.Add(item);
    });

    private void ApplyStyle() => Edit(art => Style(Selected(art)));
    private void Group() => Edit(art =>
    {
        var current = Selected(art);
        var container = new XElement(SvgArtwork.Svg + "g");
        current.AddBeforeSelf(container);
        current.Remove();
        container.Add(current);
    });

    private void Style(XElement item)
    {
        item.SetAttributeValue("fill", _fill.Text);
        item.SetAttributeValue("stroke", _stroke.Text);
        item.SetAttributeValue("stroke-width", _strokeWidth.Text);
    }

    private XElement Selected(SvgArtwork art)
    {
        var shapes = Shapes(art);
        if ((uint)_elements.SelectedIndex >= (uint)shapes.Length) throw new InvalidOperationException("Selecione um elemento.");
        return shapes[_elements.SelectedIndex];
    }

    private void Edit(Action<SvgArtwork> mutate)
    {
        try
        {
            var prior = SvgArtwork.Parse(_source.Text);
            mutate(prior);
            string next = prior.Root.ToString();
            _ = SvgArtwork.Parse(next);
            _source.Replace(0, _source.Text.Length, next, 0);
            Refresh();
        }
        catch (Exception ex) when (Known(ex)) { _notice.Text = ex.Message; }
    }

    private static XElement Element(string kind, params (string Name, double Value)[] attributes) =>
        new(SvgArtwork.Svg + kind, attributes.Select(a => new XAttribute(a.Name, a.Value.ToString("0.######", CultureInfo.InvariantCulture))));
    private static XElement[] Shapes(SvgArtwork art) => art.Root.Descendants().Where(item => item.Name.LocalName != "g").ToArray();
    private static bool Known(Exception ex) => ex is IOException or InvalidDataException or InvalidOperationException or NotSupportedException or
        ArgumentException or UnauthorizedAccessException or FormatException or OverflowException;
    private static TextBox Field(string label, string text) => new() { UseFloatingPlaceholder = true, MinHeight = 56, Text = text, PlaceholderText = label, MinWidth = 72 };
    private static Button Button(string label, Action action) => LunetUi.Button(label, ButtonKind.Ghost, null, action);
    private static void Add(DockPanel panel, Control item, Dock dock) { DockPanel.SetDock(item, dock); panel.Children.Add(item); }

    private sealed class Stage : Control
    {
        public SvgArtwork? Art { get; set; }
        public override void Render(DrawingContext context) => Art?.Draw(context, Bounds.Size);
    }
}
