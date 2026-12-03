using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using AvaloniaEdit.Highlighting;
using Lunet.Client.Ui;
using Lunet.Core;
using Lunet.Studio.Interface;

namespace Lunet.Client.Views;

public sealed class InterfaceStudioView : UserControl
{
    private readonly StudioAssetWorkspace _storage;
    private readonly string _path;
    private readonly Action _close;
    private readonly CodeSurface _source = new();
    private readonly ComboBox _viewport = new() { ItemsSource = new[] { "Telefone vertical", "Telefone horizontal", "Tela ampla" }, SelectedIndex = 0 };
    private readonly ComboBox _ids = new() { PlaceholderText = "Limites do elemento" };
    private readonly CheckBox _safe = new() { Content = "Área segura", IsChecked = true };
    private readonly TextBlock _status = LunetUi.Secondary("");
    private readonly Image _screen = new() { Stretch = Stretch.Uniform };
    private InterfacePreviewSession? _session;
    private WriteableBitmap? _bitmap;
    private string? _saved;
    private long? _active;

    public InterfaceStudioView(StudioAssetWorkspace storage, string path, Action close)
    {
        (_storage, _path, _close) = (storage, path, close);
        _saved = storage.Exists(path) ? storage.ReadText(path) : null;
        _source.Text = _saved ?? InterfacePreviewSession.Initial;
        _source.Editor.SyntaxHighlighting = CodeSurface.JsonHighlighting();
        var root = new DockPanel();
        var header = LunetUi.StudioHeader("Interface", path, () => Close(), Button("Salvar", () => Save()));
        Add(root, header, Dock.Top);

        var parent = Field("ID do pai", "hud");
        var child = Field("ID do elemento");
        var kind = new ComboBox { ItemsSource = Enum.GetValues<InterfaceElement>(), SelectedIndex = 5 };
        var body = Field("Texto ou caminho do PNG");
        var tools = new WrapPanel { Children = { parent, child, LunetUi.Labeled("Elemento", kind), body, Button("Adicionar", () =>
        {
            try
            {
                string json = InterfacePreviewSession.Add(_source.Text, parent.Text ?? "", child.Text ?? "",
                    (InterfaceElement)kind.SelectedItem!, body.Text);
                _source.Replace(0, _source.Text.Length, json, 0);
                Rebuild();
            }
            catch (Exception ex) when (Known(ex)) { _status.Text = ex.Message; }
        }) } };
        Add(root, new ScrollViewer { Content = tools, MaxHeight = 108 }, Dock.Top);
        _status.TextWrapping = TextWrapping.Wrap;
        Add(root, _status, Dock.Bottom);

        var grid = new Grid();
        var panel = new DockPanel { ClipToBounds = true };
        Add(panel, new WrapPanel { Children = { LunetUi.Labeled("Tela", _viewport), _safe, LunetUi.Labeled("Mostrar limites de", _ids), Button("Atualizar", () => Rebuild()) } }, Dock.Top);
        panel.Children.Add(_screen);
        grid.Children.Add(_source.View);
        grid.Children.Add(panel);
        void Arrange(bool wide)
        {
            grid.RowDefinitions = new RowDefinitions(wide ? "*" : "1*,1*");
            grid.ColumnDefinitions = new ColumnDefinitions(wide ? "1*,1*" : "*");
            Grid.SetRow(panel, wide ? 0 : 1);
            Grid.SetColumn(panel, wide ? 1 : 0);
        }
        Arrange(false);
        root.SizeChanged += (_, e) => Arrange(e.NewSize.Width >= 780);
        root.Children.Add(grid);
        Content = new Border { Child = root, Padding = new Thickness(LunetTokens.Space.M, 0) };

        _ids.SelectionChanged += (_, _) => Present();
        _viewport.SelectionChanged += (_, _) => Rebuild();
        _safe.IsCheckedChanged += (_, _) => Rebuild();
        _source.TextChanged += () => _status.Text = "Atualize a interface para ver as alterações.";
        _screen.PointerPressed += (_, e) =>
        {
            if (_active.HasValue || _session is null) return;
            _active = e.Pointer.Id;
            e.Pointer.Capture(_screen);
            Signal(e.GetPosition(_screen), true, true, false);
            e.Handled = true;
        };
        _screen.PointerMoved += (_, e) =>
        {
            if (_active == e.Pointer.Id) Signal(e.GetPosition(_screen), true, false, false);
        };
        _screen.PointerReleased += (_, e) =>
        {
            if (_active != e.Pointer.Id) return;
            _active = null;
            e.Pointer.Capture(null);
            Signal(e.GetPosition(_screen), false, false, true);
            e.Handled = true;
        };
        _screen.PointerCaptureLost += (_, _) =>
        {
            if (!_active.HasValue) return;
            _active = null;
            _session?.PointerAt(Vector2.Zero, false, false, false);
        };
        AttachedToVisualTree += (_, _) => Rebuild();
        DetachedFromVisualTree += (_, _) => Release();
    }

    public static string NewPath(StudioAssetWorkspace storage)
    {
        int n = 1;
        while (storage.Exists($"Content/Interface/interface-{n}{ProjectAssetCatalog.InterfaceExtension}")) n++;
        return $"Content/Interface/interface-{n}{ProjectAssetCatalog.InterfaceExtension}";
    }

    public bool Close()
    {
        if (!Save()) return false;
        Release();
        _close();
        return true;
    }

    private bool Save()
    {
        try
        {
            string text = _source.Text;
            if (_saved == text) return true;
            if ((_storage.Exists(_path) ? _storage.ReadText(_path) : null) != _saved)
                throw new IOException("O layout mudou desde que foi aberto.");
            if (!Rebuild()) return false;
            _storage.WriteText(_path, text);
            _saved = text;
            _status.Text = "Layout salvo.";
            return true;
        }
        catch (Exception ex) when (Known(ex)) { _status.Text = ex.Message; return false; }
    }

    private bool Rebuild()
    {
        try
        {
            var (width, height) = _viewport.SelectedIndex switch { 1 => (640, 360), 2 => (960, 540), _ => (360, 640) };
            var next = new InterfacePreviewSession(_source.Text, width, height, _safe.IsChecked == true, _storage.Exists, _storage.ReadBytes);
            _session?.Dispose();
            _session = next;
            _ids.ItemsSource = next.Ids;
            _status.Text = $"Prévia do Framework · {width} × {height}";
            Present();
            return true;
        }
        catch (Exception ex) when (Known(ex)) { _status.Text = ex.Message; return false; }
    }

    private void Signal(Point point, bool down, bool pressed, bool release)
    {
        if (_session is not { } preview) return;
        double scale = Math.Min(_screen.Bounds.Width / preview.Width, _screen.Bounds.Height / preview.Height);
        if (!(scale > 0)) return;
        var at = new Vector2((float)((point.X - (_screen.Bounds.Width - preview.Width * scale) / 2) / scale),
            (float)((point.Y - (_screen.Bounds.Height - preview.Height * scale) / 2) / scale));
        preview.PointerAt(at, down, pressed, release);
        if (preview.LastEvent is { } name) _status.Text = "Evento: " + name;
        Present();
    }

    private unsafe void Present()
    {
        if (_session is not { } preview) return;
        byte[] rgba = preview.Frame(_ids.SelectedItem as string);
        var size = new PixelSize(preview.Width, preview.Height);
        if (_bitmap is null || _bitmap.PixelSize != size)
        {
            _bitmap?.Dispose();
            _bitmap = new WriteableBitmap(size, new Avalonia.Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Unpremul);
        }
        using (var frame = _bitmap.Lock())
        {
            int row = preview.Width * 4;
            Span<byte> bytes = new((void*)frame.Address, frame.RowBytes * preview.Height);
            for (int y = 0; y < preview.Height; y++) rgba.AsSpan(y * row, row).CopyTo(bytes[(y * frame.RowBytes)..]);
        }
        _screen.Source = _bitmap;
        _screen.InvalidateVisual();
    }

    private void Release()
    {
        _screen.Source = null;
        _session?.Dispose(); _session = null;
        _bitmap?.Dispose(); _bitmap = null;
    }

    private static bool Known(Exception ex) => ex is ArgumentException or InvalidOperationException or InvalidDataException or IOException or
        UnauthorizedAccessException or System.Text.Json.JsonException or OverflowException;
    private static TextBox Field(string label, string? value = null) => new() { UseFloatingPlaceholder = true, MinHeight = 56, PlaceholderText = label, Text = value, MinWidth = 85 };
    private static Button Button(string label, Action action) => LunetUi.Button(label, ButtonKind.Ghost, null, action);
    private static void Add(DockPanel panel, Control item, Dock dock) { DockPanel.SetDock(item, dock); panel.Children.Add(item); }
}
