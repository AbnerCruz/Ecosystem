using System.Numerics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using AvaloniaEdit.Highlighting;
using Lunet.Client.Ui;
using Lunet.Core;
using Lunet.Physics;
using Lunet.Studio.Physics;

namespace Lunet.Client.Views;

public sealed class PhysicsStudioView : UserControl
{
    private readonly StudioAssetWorkspace _storage;
    private readonly string _path;
    private readonly Action _close;
    private readonly CodeSurface _source = new();
    private readonly ComboBox _bodies = new() { PlaceholderText = "Corpo" };
    private readonly TextBox _id = new() { PlaceholderText = "ID", MinWidth = 72 };
    private readonly ComboBox _bodyType = new() { ItemsSource = Enum.GetValues<PhysicsBodyType>(), SelectedIndex = 2 };
    private readonly ComboBox _shape = new() { ItemsSource = Enum.GetValues<AuthoredShape>(), SelectedIndex = 0 };
    private readonly CheckBox _sensor = new() { Content = "Sensor" };
    private readonly TextBlock _notice = LunetUi.Secondary("");
    private readonly DispatcherTimer _play = new() { Interval = TimeSpan.FromMilliseconds(1000d / 30) };
    private readonly ColliderView _view;
    private PhysicsPreviewSession? _session;
    private Bitmap? _reference;
    private bool _sourceDirty = true;
    private string? _saved;
    private bool _place;
    private float _zoom = 1;

    public PhysicsStudioView(StudioAssetWorkspace storage, string path, Action close)
    {
        (_storage, _path, _close) = (storage, path, close);
        _saved = storage.Exists(path) ? storage.ReadText(path) : null;
        _source.Editor.SyntaxHighlighting = HighlightingManager.Instance.GetDefinitionByExtension(".json");
        _source.Text = _saved ?? PhysicsPreviewSession.Initial;
        AutomationProperties.SetName(_source.Editor.TextArea, "Dados de física");
        _view = new ColliderView(this) { ClipToBounds = true };

        var root = new DockPanel();
        var header = new DockPanel { MinHeight = 56 };
        Add(header, Button("Voltar", () => Close()), Dock.Left);
        Add(header, Button("Salvar", () => Save()), Dock.Right);
        header.Children.Add(LunetUi.Title("Física"));
        Add(root, header, Dock.Top);
        var tools = new WrapPanel
        {
            Children =
            {
                _bodies, _id, _bodyType,
                Button("Novo corpo", () => Modify(text => PhysicsPreviewSession.AddBody(text, Id(), (PhysicsBodyType)_bodyType.SelectedItem!))),
                _shape, _sensor,
                Button("Nova forma", () => Modify(text => PhysicsPreviewSession.AddShape(text, Selected(), Id(), (AuthoredShape)_shape.SelectedItem!, _sensor.IsChecked == true))),
                Button("Posicionar", () => { _place = true; _notice.Text = "Toque no plano para mover o corpo selecionado."; })
            }
        };
        Add(root, new ScrollViewer
        {
            MaxHeight = 142,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            Content = tools
        }, Dock.Top);
        _notice.TextWrapping = TextWrapping.Wrap;
        Add(root, _notice, Dock.Bottom);
        var editorAndPreview = new Grid();
        var preview = new DockPanel { ClipToBounds = true };
        var transport = new WrapPanel
        {
            Children =
            {
                Button("Reiniciar", () => Reset()), Button("Passo", Step), Button("Rodar", () => { if (EnsureSession()) _play.Start(); }),
                Button("Pausar", _play.Stop), Button("−", () => Zoom(0.8f)), Button("+", () => Zoom(1.25f))
            }
        };
        Add(preview, transport, Dock.Top);
        preview.Children.Add(_view);
        editorAndPreview.Children.Add(_source.View);
        editorAndPreview.Children.Add(preview);
        void Layout(bool wide)
        {
            editorAndPreview.RowDefinitions = new RowDefinitions(wide ? "*" : "1*,1*");
            editorAndPreview.ColumnDefinitions = new ColumnDefinitions(wide ? "1*,1*" : "*");
            Grid.SetRow(preview, wide ? 0 : 1);
            Grid.SetColumn(preview, wide ? 1 : 0);
        }
        Layout(false);
        root.SizeChanged += (_, e) => Layout(e.NewSize.Width >= 780);
        root.Children.Add(editorAndPreview);
        Content = root;

        _play.Tick += (_, _) =>
        {
            if (!EnsureSession()) { _play.Stop(); return; }
            _session!.Step();
            _session.Step();
            UpdatePreview();
        };
        _source.TextChanged += () =>
        {
            _sourceDirty = true;
            _play.Stop();
            _notice.Text = "Dados alterados. Use Reiniciar para atualizar a simulação.";
        };
        _view.PointerReleased += (_, e) =>
        {
            if (!_place || _session is null) return;
            _place = false;
            Vector2 at = _view.World(e.GetPosition(_view));
            Modify(text => PhysicsPreviewSession.PlaceBody(text, Selected(), at));
            e.Handled = true;
        };
        DetachedFromVisualTree += (_, _) => Release();
        AttachedToVisualTree += (_, _) => Reset();
    }

    public static string NewPath(StudioAssetWorkspace storage)
    {
        int n = 1;
        while (storage.Exists($"Content/Physics/colisores-{n}{ProjectAssetCatalog.PhysicsExtension}")) n++;
        return $"Content/Physics/colisores-{n}{ProjectAssetCatalog.PhysicsExtension}";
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
            string edited = _source.Text;
            if (edited == _saved) return true;
            PhysicsPreviewSession.Validate(edited);
            string? current = _storage.Exists(_path) ? _storage.ReadText(_path) : null;
            if (current != _saved) throw new IOException("O arquivo mudou desde que foi aberto.");
            _storage.WriteText(_path, edited);
            _saved = edited;
            _notice.Text = "Recurso de física salvo.";
            return true;
        }
        catch (Exception error) when (DocumentError(error)) { _notice.Text = error.Message; return false; }
    }

    private bool EnsureSession() => (_session is not null && !_sourceDirty) || Reset();

    private bool Reset()
    {
        _play.Stop();
        try
        {
            var next = new PhysicsPreviewSession(_source.Text);
            _session?.Dispose();
            _session = next;
            _sourceDirty = false;
            var selected = _bodies.SelectedItem as string;
            _bodies.ItemsSource = next.Bodies;
            _bodies.SelectedItem = next.Bodies.FirstOrDefault(body => body == selected) ?? next.Bodies.FirstOrDefault();
            _reference?.Dispose();
            _reference = null;
            if (next.Reference is { Length: > 0 } path)
            {
                using var stream = new MemoryStream(_storage.ReadBytes("Content/" + path, 4 * 1024 * 1024), writable: false);
                _reference = new Bitmap(stream);
            }
            UpdatePreview();
            return true;
        }
        catch (Exception error) when (DocumentError(error)) { _notice.Text = error.Message; return false; }
    }

    private void Step()
    {
        _play.Stop();
        if (!EnsureSession()) return;
        _session!.Step();
        UpdatePreview();
    }

    private void UpdatePreview()
    {
        if (_session is null) return;
        _notice.Text = $"Box2D • {_session.Steps} passos • {_session.Contacts} contatos • {_session.SensorEntries} entradas";
        if (_session.SpatialShapes.Count != 0) _notice.Text += $" • {_session.SpatialShapes.Count} formas 3D descritivas";
        _view.InvalidateVisual();
    }

    private void Modify(Func<string, string> apply)
    {
        try
        {
            string next = apply(_source.Text);
            _source.Replace(0, _source.Text.Length, next, 0);
            Reset();
        }
        catch (Exception error) when (DocumentError(error)) { _notice.Text = error.Message; }
    }

    private string Selected() => _bodies.SelectedItem as string ?? throw new InvalidOperationException("Selecione um corpo.");
    private string Id() => string.IsNullOrWhiteSpace(_id.Text) ? throw new ArgumentException("Informe um ID.") : _id.Text.Trim();
    private void Zoom(float factor) { _zoom = Math.Clamp(_zoom * factor, 0.125f, 16f); _view.InvalidateVisual(); }
    private void Release()
    {
        _play.Stop();
        _session?.Dispose();
        _session = null;
        _reference?.Dispose();
        _reference = null;
    }

    private static bool DocumentError(Exception error) => error is IOException or InvalidDataException or ArgumentException or
        InvalidOperationException or UnauthorizedAccessException or System.Text.Json.JsonException or NotSupportedException;
    private static Button Button(string name, Action action) => LunetUi.Button(name, ButtonKind.Ghost, null, action);
    private static void Add(DockPanel panel, Control child, Dock dock) { DockPanel.SetDock(child, dock); panel.Children.Add(child); }

    private sealed class ColliderView(PhysicsStudioView owner) : Control
    {
        private readonly Pen _solid = new(LunetTokens.Brush(LunetTokens.Color.Info), 2);
        private readonly Pen _sensor = new(LunetTokens.Brush(LunetTokens.Color.Warning), 2, DashStyle.Dash);
        private readonly Pen _joint = new(LunetTokens.Brush(LunetTokens.Color.Primary), 1.5);
        private readonly Pen _axis = new(LunetTokens.Brush(LunetTokens.Ink.I5), 1);
        private double Unit => Math.Max(1, Math.Min(Bounds.Width, Bounds.Height) * owner._zoom / 7);
        private Point Pixel(Vector2 world) => new(Bounds.Width / 2 + world.X * Unit, Bounds.Height / 2 - world.Y * Unit);

        public Vector2 World(Point point) => new((float)((point.X - Bounds.Width / 2) / Unit), (float)((Bounds.Height / 2 - point.Y) / Unit));

        public override void Render(DrawingContext context)
        {
            context.FillRectangle(LunetTokens.Brush(LunetTokens.Color.Stage), new Rect(Bounds.Size));
            if (owner._reference is { } bitmap)
            {
                const double defaultWidth = 4;
                double width = defaultWidth * Unit, height = width * bitmap.Size.Height / bitmap.Size.Width;
                context.DrawImage(bitmap, new Rect((Bounds.Width - width) / 2, (Bounds.Height - height) / 2, width, height));
            }
            context.DrawLine(_axis, new Point(Bounds.Width / 2, 0), new Point(Bounds.Width / 2, Bounds.Height));
            context.DrawLine(_axis, new Point(0, Bounds.Height / 2), new Point(Bounds.Width, Bounds.Height / 2));
            if (owner._session is not { } scene) return;
            foreach (var joint in scene.Joints())
                context.DrawLine(_joint, Pixel(joint.A), Pixel(joint.B));
            foreach (var shape in scene.Overlays())
            {
                Pen pen = shape.Sensor ? _sensor : _solid;
                Vector2[] points = shape.Outline;
                for (int i = 1; i < points.Length; i++)
                    context.DrawLine(pen, Pixel(points[i - 1]), Pixel(points[i]));
                if (points.Length > 2) context.DrawLine(pen, Pixel(points[^1]), Pixel(points[0]));
            }
        }
    }
}
