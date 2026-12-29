using System.Numerics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Lunet.Client.Ui;
using Lunet.Core;
using Lunet.Physics;
using Lunet.Studio.Physics;

namespace Lunet.Client.Views;

/// <summary>
/// Physics Studio (owner, 02/12: viewport first, direct manipulation). The viewport takes the screen: tap a body to
/// select it, drag it to move it, drag empty space to pan, pinch or wheel to zoom. Tools add bodies and shapes; the
/// selected body's type, shapes and sensors live in a collapsible inspector. The JSON stays the document and is one
/// tap away as a source mode, never half of the screen. The simulation is the runtime's Box2D (PhysicsPreviewSession).
/// </summary>
public sealed class PhysicsStudioView : UserControl, ISaveable
{
    private readonly StudioAssetWorkspace _storage;
    private readonly string _path;
    private readonly Action _close;
    private readonly CodeSurface _source = new();
    private readonly TextBlock _state = LunetUi.Text("", LunetTokens.Type.Caption, LunetTokens.Color.TextTertiary);
    private readonly TextBlock _notice = LunetUi.Text("", LunetTokens.Type.Caption, LunetTokens.Color.TextSecondary);
    private readonly DispatcherTimer _play = new() { Interval = TimeSpan.FromMilliseconds(1000d / 30) };
    private readonly ColliderView _view;
    private readonly ContentControl _work = new();
    private readonly Panel _viewport;
    private readonly StudioSheet _sheet = new() { Name = "PhysicsSheet" };
    private readonly Button _playButton, _codeButton;
    private readonly Button _undoButton, _redoButton;
    private readonly List<string> _undo = [], _redo = [];
    private PhysicsPreviewSession? _session;
    private Bitmap? _reference;
    private bool _sourceDirty = true;
    private string? _saved;
    private float _zoom = 1;
    private Vector2 _pan;
    private string? _selected;
    private (string Body, Vector2 Start, Vector2 Grab, Vector2 Offset)? _drag;
    private (Point Start, Vector2 Pan)? _panning;
    private bool _code;
    private bool _framed;

    public PhysicsStudioView(StudioAssetWorkspace storage, string path, Action close)
    {
        (_storage, _path, _close) = (storage, path, close);
        _saved = storage.Exists(path) ? storage.ReadText(path) : null;
        _source.Editor.SyntaxHighlighting = CodeSurface.JsonHighlighting();
        _source.Text = _saved ?? PhysicsPreviewSession.Initial;
        AutomationProperties.SetName(_source.Editor.TextArea, "Fonte do recurso de física");
        _view = new ColliderView(this) { ClipToBounds = true, Name = "PhysicsViewport" };
        AutomationProperties.SetName(_view, "Viewport de física: toque para selecionar, arraste para mover");

        _undoButton = LunetUi.IconButton(LunetIcons.Undo, "Desfazer", Undo, LunetTokens.Color.TextSecondary);
        _redoButton = LunetUi.IconButton(LunetIcons.Redo, "Refazer", Redo, LunetTokens.Color.TextSecondary);
        _codeButton = LunetUi.IconButton(LunetIcons.Code, "Fonte JSON", () => ShowCode(!_code), LunetTokens.Color.TextSecondary);
        _codeButton.Name = "PhysicsSourceMode";
        var save = LunetUi.IconButton(LunetIcons.Check, "Salvar", () => Save(), LunetTokens.Color.TextSecondary);
        var top = StudioKit.TopBar("Física", path, () => Close(), _state, _undoButton, _redoButton, _codeButton, save);

        // Transport and framing float over the viewport: the simulation is watched where it happens.
        _playButton = LunetUi.IconButton(LunetIcons.Play, "Rodar simulação", TogglePlay, LunetTokens.Color.Primary);
        _playButton.Name = "PhysicsPlay";
        var transport = StudioKit.Floating(
            _playButton,
            LunetUi.IconButton(LunetIcons.Step, "Avançar um passo", Step),
            LunetUi.IconButton(LunetIcons.Rotate, "Reiniciar simulação", () => Reset()),
            LunetUi.IconButton(LunetIcons.Fit, "Enquadrar tudo", Frame));
        transport.HorizontalAlignment = HorizontalAlignment.Right;
        transport.VerticalAlignment = VerticalAlignment.Top;
        _notice.Margin = new Thickness(LunetTokens.Space.M, LunetTokens.Space.S);
        _notice.VerticalAlignment = VerticalAlignment.Bottom;
        _notice.TextWrapping = TextWrapping.Wrap;
        _viewport = new Panel { Children = { _view, transport, _notice } };
        _work.Content = _viewport;

        var tools = StudioKit.Strip(
            StudioKit.Tool(LunetIcons.BodyDynamic, "Dinâmico", () => AddBody(PhysicsBodyType.Dynamic), "PhysicsAddDynamic"),
            StudioKit.Tool(LunetIcons.BodyStatic, "Estático", () => AddBody(PhysicsBodyType.Static), "PhysicsAddStatic"),
            StudioKit.Gap(),
            StudioKit.Tool(LunetIcons.ShapeBox, "Caixa", () => AddShape(AuthoredShape.Box), "PhysicsAddBox"),
            StudioKit.Tool(LunetIcons.ShapeCircle, "Círculo", () => AddShape(AuthoredShape.Circle), "PhysicsAddCircle"),
            StudioKit.Tool(LunetIcons.ShapeCapsule, "Cápsula", () => AddShape(AuthoredShape.Capsule), "PhysicsAddCapsule"),
            StudioKit.Gap(),
            StudioKit.Tool(LunetIcons.Trash, "Apagar", RemoveSelected, "PhysicsRemove"));

        _sheet.Add("Propriedades", Inspector);
        _sheet.Add("Elementos", Elements);

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        // Tools and the sheet float over the bottom of the content: opening the inspector never resizes the view (the
        // camera's aspect and the scene under the finger stay put).
        var bottom = new StackPanel { Children = { tools, _sheet }, VerticalAlignment = VerticalAlignment.Bottom };
        root.Children.Add(new Panel { Children = { _work, bottom } });
        root.SizeChanged += (_, e) => _sheet.OpenHeight = Math.Clamp(e.NewSize.Height * 0.38, 180, 360);
        Content = root;
        Background = LunetTokens.Brush(LunetTokens.Color.Background);

        _play.Tick += (_, _) =>
        {
            if (!EnsureSession()) { StopPlay(); return; }
            _session!.Step();
            _session.Step();
            UpdatePreview();
        };
        _source.TextChanged += () =>
        {
            if (!_code) return;
            _sourceDirty = true;
            StopPlay();
            MarkState();
        };
        _view.PointerPressed += OnPressed;
        _view.PointerMoved += OnMoved;
        _view.PointerReleased += OnReleased;
        _view.PointerCaptureLost += (_, _) => { _drag = null; _panning = null; _view.InvalidateVisual(); };
        _view.PointerWheelChanged += (_, e) => { ZoomAt(e.GetPosition(_view), e.Delta.Y > 0 ? 1.15f : 1 / 1.15f); e.Handled = true; };
        _view.GestureRecognizers.Add(new PinchGestureRecognizer());
        _view.AddHandler(InputElement.PinchEvent, (_, e) =>
        {
            _drag = null; _panning = null; // a second finger is navigation, never an edit
            ZoomAt(new Point(_view.Bounds.Width / 2, _view.Bounds.Height / 2), (float)Math.Clamp(e.Scale, 0.9, 1.1));
        });
        DetachedFromVisualTree += (_, _) => Release();
        AttachedToVisualTree += (_, _) => { Reset(); MarkState(); };
        // Open framed: everything in sight once the viewport has its size.
        _view.SizeChanged += (_, e) => { if (!_framed && e.NewSize.Width > 0) { _framed = true; Frame(); } };
    }

    /// <summary>The selected body (tests, inspector).</summary>
    public string? Selected => _selected;

    /// <summary>Where a body is drawn in the viewport now, in the viewport's coordinates (tests touch what a person sees).</summary>
    public Point? PointOf(string body)
    {
        var outline = _session?.Overlays().Where(o => o.Body == body).SelectMany(o => o.Outline).ToArray();
        if (outline is null || outline.Length == 0) return null;
        var center = outline.Aggregate(Vector2.Zero, (a, b) => a + b) / outline.Length;
        return _view.PixelOf(center);
    }

    /// <summary>The viewport (tests: where pointer input goes).</summary>
    public Control Viewport => _view;

    /// <summary>The document text (tests).</summary>
    public string Source => _source.Text;

    public static string NewPath(StudioAssetWorkspace storage)
    {
        int n = 1;
        while (storage.Exists($"Content/Physics/colisores-{n}{ProjectAssetCatalog.PhysicsExtension}")) n++;
        return $"Content/Physics/colisores-{n}{ProjectAssetCatalog.PhysicsExtension}";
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
        Release();
        _close();
        return true;
    }

    // ---------- document ----------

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
            MarkState();
            return true;
        }
        catch (Exception error) when (DocumentError(error)) { Say(error.Message); return false; }
    }

    private void Modify(Func<string, string> apply)
    {
        try
        {
            string before = _source.Text;
            string next = apply(before);
            if (next == before) return;
            _undo.Add(before);
            _redo.Clear();
            SetText(next);
        }
        catch (Exception error) when (DocumentError(error)) { Say(error.Message); }
    }

    private void SetText(string text)
    {
        _source.Replace(0, _source.Text.Length, text, 0);
        Reset();
        MarkState();
        _sheet.Refresh();
    }

    private void Undo()
    {
        if (_undo.Count == 0) return;
        _redo.Add(_source.Text);
        var text = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        SetText(text);
    }

    private void Redo()
    {
        if (_redo.Count == 0) return;
        _undo.Add(_source.Text);
        var text = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        SetText(text);
    }

    private void MarkState()
    {
        _state.Text = _source.Text == _saved ? "· salvo" : "· não salvo";
        _undoButton.IsEnabled = _undo.Count > 0;
        _redoButton.IsEnabled = _redo.Count > 0;
        _undoButton.Opacity = _undoButton.IsEnabled ? 1 : 0.35;
        _redoButton.Opacity = _redoButton.IsEnabled ? 1 : 0.35;
    }

    private IReadOnlyList<PhysicsPreviewSession.BodyInfo> Bodies()
    {
        try { return PhysicsPreviewSession.Describe(_source.Text); }
        catch (System.Text.Json.JsonException) { return []; }
    }

    // ---------- editing ----------

    /// <summary>Adds a body at the centre of the view, named by the Studio, and selects it.</summary>
    public void AddBody(PhysicsBodyType type)
    {
        string id = PhysicsPreviewSession.FreeId(Bodies().Select(b => b.Id), type == PhysicsBodyType.Static ? "chão" : "corpo");
        var center = _view.World(new Point(_view.Bounds.Width / 2, _view.Bounds.Height / 2));
        Modify(text =>
        {
            text = PhysicsPreviewSession.AddBody(text, id, type);
            text = PhysicsPreviewSession.AddShape(text, id, "forma-1", type == PhysicsBodyType.Static ? AuthoredShape.Box : AuthoredShape.Circle, false);
            return PhysicsPreviewSession.PlaceBody(text, id, float.IsFinite(center.X) ? center : Vector2.Zero);
        });
        Select(id);
    }

    /// <summary>Adds a shape to the selected body.</summary>
    public void AddShape(AuthoredShape shape)
    {
        if (_selected is not { } body) { Say("Toque num corpo para receber a forma."); return; }
        var info = Bodies().FirstOrDefault(b => b.Id == body);
        string id = PhysicsPreviewSession.FreeId(info?.Fixtures.Select(f => f.Id) ?? [], "forma");
        Modify(text => PhysicsPreviewSession.AddShape(text, body, id, shape, false));
    }

    private void RemoveSelected()
    {
        if (_selected is not { } body) { Say("Toque num corpo para apagar."); return; }
        Modify(text => PhysicsPreviewSession.RemoveBody(text, body));
        Select(null);
    }

    public void Select(string? body)
    {
        _selected = body;
        _view.InvalidateVisual();
        if (body is not null && _sheet.Page != "Elementos") _sheet.Open("Propriedades");
        else _sheet.Refresh();
    }

    // ---------- viewport input ----------

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        var at = e.GetPosition(_view);
        var hit = Pick(at);
        if (hit is not null)
        {
            StopPlay();
            Select(hit);
            var info = Bodies().FirstOrDefault(b => b.Id == hit);
            _drag = (hit, info?.Position ?? Vector2.Zero, _view.World(at), Vector2.Zero);
        }
        else
        {
            _panning = (at, _pan);
            if (e.ClickCount == 1 && _selected is not null) Select(null);
        }
        e.Pointer.Capture(_view);
        e.Handled = true;
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        var at = e.GetPosition(_view);
        if (_drag is { } drag)
        {
            _drag = drag with { Offset = _view.World(at) - drag.Grab };
            _view.InvalidateVisual();
        }
        else if (_panning is { } pan)
        {
            var unit = _view.Unit;
            _pan = pan.Pan + new Vector2((float)((at.X - pan.Start.X) / unit), (float)(-(at.Y - pan.Start.Y) / unit));
            _view.InvalidateVisual();
        }
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_drag is { } drag)
        {
            _drag = null;
            // A tap (no real movement) only selects; a drag commits one undoable move.
            if (drag.Offset.Length() * _view.Unit > 4)
            {
                var to = drag.Start + drag.Offset;
                Modify(text => PhysicsPreviewSession.PlaceBody(text, drag.Body, to));
            }
            _view.InvalidateVisual();
        }
        _panning = null;
        e.Pointer.Capture(null);
    }

    /// <summary>The body under a point: inside a closed outline, or within a finger's reach of a segment.</summary>
    private string? Pick(Point at)
    {
        if (_session is null) return null;
        var world = _view.World(at);
        float reach = (float)(16 / _view.Unit);
        string? best = null;
        foreach (var shape in _session.Overlays())
        {
            var p = shape.Outline;
            if (p.Length > 2 && Inside(p, world)) best = shape.Body;
            else if (Near(p, world, reach)) best ??= shape.Body;
        }
        return best;
    }

    private static bool Inside(Vector2[] polygon, Vector2 point)
    {
        bool inside = false;
        for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
            if ((polygon[i].Y > point.Y) != (polygon[j].Y > point.Y) &&
                point.X < (polygon[j].X - polygon[i].X) * (point.Y - polygon[i].Y) / (polygon[j].Y - polygon[i].Y) + polygon[i].X)
                inside = !inside;
        return inside;
    }

    private static bool Near(Vector2[] line, Vector2 point, float reach)
    {
        for (int i = 1; i < line.Length; i++)
        {
            var a = line[i - 1]; var b = line[i];
            var ab = b - a;
            float t = ab.LengthSquared() == 0 ? 0 : Math.Clamp(Vector2.Dot(point - a, ab) / ab.LengthSquared(), 0, 1);
            if (Vector2.Distance(a + t * ab, point) <= reach) return true;
        }
        return false;
    }

    private void ZoomAt(Point at, float factor)
    {
        var before = _view.World(at);
        _zoom = Math.Clamp(_zoom * factor, 0.125f, 16f);
        var after = _view.World(at);
        _pan += after - before; // the point under the fingers stays put
        _view.InvalidateVisual();
    }

    private void Frame()
    {
        _view.Pin();
        if (_session is null) return;
        var points = _session.Overlays().SelectMany(o => o.Outline).ToArray();
        if (points.Length == 0) { _pan = Vector2.Zero; _zoom = 1; _view.InvalidateVisual(); return; }
        var min = points.Aggregate(Vector2.Min); var max = points.Aggregate(Vector2.Max);
        _pan = -(min + max) / 2;
        float span = Math.Max(max.X - min.X, max.Y - min.Y) + 1;
        _zoom = Math.Clamp(7f / span, 0.125f, 16f);
        _view.InvalidateVisual();
    }

    // ---------- simulation ----------

    private bool EnsureSession() => (_session is not null && !_sourceDirty) || Reset();

    private bool Reset()
    {
        StopPlay();
        try
        {
            var next = new PhysicsPreviewSession(_source.Text);
            _session?.Dispose();
            _session = next;
            _sourceDirty = false;
            if (_selected is not null && !next.Bodies.Contains(_selected)) _selected = null;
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
        catch (Exception error) when (DocumentError(error)) { Say(error.Message); return false; }
    }

    private void TogglePlay()
    {
        if (_play.IsEnabled) { StopPlay(); return; }
        if (!EnsureSession()) return;
        _play.Start();
        SetPlayIcon(true);
    }

    private void StopPlay() { _play.Stop(); SetPlayIcon(false); }

    private void SetPlayIcon(bool playing)
    {
        _playButton.Content = LunetIcons.Create(playing ? LunetIcons.Pause : LunetIcons.Play, LunetTokens.Color.Primary);
        AutomationProperties.SetName(_playButton, playing ? "Pausar simulação" : "Rodar simulação");
    }

    private void Step()
    {
        StopPlay();
        if (!EnsureSession()) return;
        _session!.Step();
        UpdatePreview();
    }

    private void UpdatePreview()
    {
        if (_session is null) return;
        _notice.Text = _session.Steps == 0 ? "" :
            $"Box2D · {_session.Steps} passos · {_session.Contacts} contatos · {_session.SensorEntries} entradas em sensor";
        _view.InvalidateVisual();
    }

    private void Say(string text) => _notice.Text = text;

    // ---------- source mode ----------

    /// <summary>The JSON as a complementary mode: the same document, edited as text; back to the viewport applies it.</summary>
    public void ShowCode(bool on)
    {
        _code = on;
        StopPlay();
        _work.Content = on ? _source.View : _viewport;
        _codeButton.Background = LunetTokens.Brush(on ? LunetTokens.Color.PrimarySoft : "#00000000");
        if (!on && _sourceDirty) { Reset(); _sheet.Refresh(); }
    }

    // ---------- inspector ----------

    private Control Inspector()
    {
        var panel = new StackPanel { Spacing = LunetTokens.Space.Xs };
        var info = _selected is null ? null : Bodies().FirstOrDefault(b => b.Id == _selected);
        if (info is null)
        {
            panel.Children.Add(LunetUi.Text("Toque num corpo no viewport para editar o tipo, as formas e os sensores.",
                LunetTokens.Type.Label, LunetTokens.Color.TextSecondary));
            return panel;
        }
        panel.Children.Add(LunetUi.Text(info.Id, LunetTokens.Type.Title, weight: FontWeight.SemiBold));
        var types = new WrapPanel();
        foreach (var (type, label) in new[] { (PhysicsBodyType.Dynamic, "Dinâmico"), (PhysicsBodyType.Static, "Estático"), (PhysicsBodyType.Kinematic, "Cinemático") })
        {
            bool on = string.Equals(info.Type, type.ToString(), StringComparison.OrdinalIgnoreCase);
            var b = LunetUi.Button(label, on ? ButtonKind.Primary : ButtonKind.Ghost, null,
                () => Modify(text => PhysicsPreviewSession.SetBodyType(text, info.Id, type)));
            b.Name = "PhysicsType-" + type;
            b.MinHeight = 40; b.Padding = new Thickness(LunetTokens.Space.M, 0); b.Margin = new Thickness(0, 0, 4, 4);
            types.Children.Add(b);
        }
        panel.Children.Add(StudioKit.Property("Tipo", types));
        panel.Children.Add(StudioKit.Property("Posição", LunetUi.Text($"{info.Position.X:0.##}, {info.Position.Y:0.##}  (arraste no viewport)",
            LunetTokens.Type.Label, LunetTokens.Color.TextPrimary)));
        panel.Children.Add(LunetUi.Section("Formas"));
        foreach (var fixture in info.Fixtures)
        {
            var sensor = new ToggleSwitch { IsChecked = fixture.Sensor, OnContent = "Sensor", OffContent = "Sólida", Name = "PhysicsSensor-" + fixture.Id };
            AutomationProperties.SetName(sensor, $"Sensor em {fixture.Id}");
            var f = fixture;
            sensor.IsCheckedChanged += (_, _) => Modify(text => PhysicsPreviewSession.SetSensor(text, info.Id, f.Id, sensor.IsChecked == true));
            var remove = LunetUi.IconButton(LunetIcons.Trash, "Apagar " + fixture.Id,
                () => Modify(text => PhysicsPreviewSession.RemoveShape(text, info.Id, f.Id)), LunetTokens.Color.TextSecondary);
            var row = new DockPanel { MinHeight = LunetTokens.MinTouch };
            StudioToolStrip.Apart(this, remove, last: true);
            DockPanel.SetDock(remove, Dock.Right);
            DockPanel.SetDock(sensor, Dock.Right);
            row.Children.Add(remove);
            row.Children.Add(sensor);
            var label = LunetUi.Text($"{fixture.Id} · {KindName(fixture.Kind)}", LunetTokens.Type.Label);
            label.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(label);
            panel.Children.Add(row);
        }
        if (info.Fixtures.Count == 0)
            panel.Children.Add(LunetUi.Text("Sem formas: use Caixa, Círculo ou Cápsula na barra.", LunetTokens.Type.Label, LunetTokens.Color.TextSecondary));
        return panel;
    }

    private Control Elements()
    {
        var list = new StackPanel();
        foreach (var body in Bodies())
        {
            var id = body.Id;
            var row = LunetUi.Row(id, $"{TypeName(body.Type)} · {body.Fixtures.Count} forma(s)", null, null, () => Select(id));
            row.Name = "PhysicsElement-" + id;
            if (id == _selected) row.Background = LunetTokens.Brush(LunetTokens.Color.PrimarySoft);
            list.Children.Add(row);
        }
        return list;
    }

    private static string TypeName(string type) => type.ToLowerInvariant() switch
    {
        "static" => "Estático", "kinematic" => "Cinemático", _ => "Dinâmico",
    };

    private static string KindName(string kind) => kind.ToLowerInvariant() switch
    {
        "box" => "caixa", "circle" => "círculo", "capsule" => "cápsula", "segment" => "segmento", "polygon" => "polígono", _ => kind,
    };

    private void Release()
    {
        StopPlay();
        _session?.Dispose();
        _session = null;
        _reference?.Dispose();
        _reference = null;
    }

    private static bool DocumentError(Exception error) => error is IOException or InvalidDataException or ArgumentException or
        InvalidOperationException or UnauthorizedAccessException or System.Text.Json.JsonException or NotSupportedException;

    private sealed class ColliderView(PhysicsStudioView owner) : Control
    {
        private readonly Pen _solid = new(LunetTokens.Brush(LunetTokens.Color.Info), 2);
        private readonly Pen _sensor = new(LunetTokens.Brush(LunetTokens.Color.Warning), 2, DashStyle.Dash);
        private readonly Pen _selected = new(LunetTokens.Brush(LunetTokens.Color.Primary), 3);
        private readonly Pen _joint = new(LunetTokens.Brush(LunetTokens.Color.Primary), 1.5);
        private readonly Pen _grid = new(LunetTokens.Brush(LunetTokens.Color.Hairline), 1);
        private readonly Pen _axis = new(LunetTokens.Brush(LunetTokens.Ink.I6), 1);
        private readonly IBrush _fill = LunetTokens.Brush("#1F6E56F8");

        // The view is anchored to the height it had when framed: opening or closing the inspector under it covers the
        // bottom, it never makes the scene jump under the finger.
        private double _anchor;
        private double Anchor => _anchor > 0 ? _anchor : Bounds.Height;
        public void Pin() => _anchor = Bounds.Height;
        public double Unit => Math.Max(1, Math.Min(Bounds.Width, Anchor) * owner._zoom / 7);
        public Point PixelOf(Vector2 world) => Pixel(world);
        private Point Pixel(Vector2 world) => new(Bounds.Width / 2 + (world.X + owner._pan.X) * Unit, Anchor / 2 - (world.Y + owner._pan.Y) * Unit);

        public Vector2 World(Point point) => new((float)((point.X - Bounds.Width / 2) / Unit) - owner._pan.X,
            (float)((Anchor / 2 - point.Y) / Unit) - owner._pan.Y);

        public override void Render(DrawingContext context)
        {
            context.FillRectangle(LunetTokens.Brush(LunetTokens.Color.Stage), new Rect(Bounds.Size));
            // A one-metre grid, then the axes: scale is readable without numbers.
            var min = World(new Point(0, Bounds.Height)); var max = World(new Point(Bounds.Width, 0));
            if (Unit >= 12)
            {
                for (int x = (int)MathF.Floor(min.X); x <= max.X; x++) context.DrawLine(_grid, Pixel(new(x, min.Y)), Pixel(new(x, max.Y)));
                for (int y = (int)MathF.Floor(min.Y); y <= max.Y; y++) context.DrawLine(_grid, Pixel(new(min.X, y)), Pixel(new(max.X, y)));
            }
            context.DrawLine(_axis, Pixel(new(0, min.Y)), Pixel(new(0, max.Y)));
            context.DrawLine(_axis, Pixel(new(min.X, 0)), Pixel(new(max.X, 0)));
            if (owner._reference is { } bitmap)
            {
                const double defaultWidth = 4;
                double width = defaultWidth * Unit, height = width * bitmap.Size.Height / bitmap.Size.Width;
                var c = Pixel(Vector2.Zero);
                context.DrawImage(bitmap, new Rect(c.X - width / 2, c.Y - height / 2, width, height));
            }
            if (owner._session is not { } scene) return;
            foreach (var joint in scene.Joints())
                context.DrawLine(_joint, Pixel(joint.A), Pixel(joint.B));
            foreach (var shape in scene.Overlays())
            {
                bool selected = shape.Body == owner._selected;
                var offset = owner._drag is { } d && d.Body == shape.Body ? d.Offset : Vector2.Zero;
                var points = shape.Outline;
                if (points.Length > 2)
                {
                    var geometry = new StreamGeometry();
                    using (var g = geometry.Open())
                    {
                        g.BeginFigure(Pixel(points[0] + offset), true);
                        for (int i = 1; i < points.Length; i++) g.LineTo(Pixel(points[i] + offset));
                        g.EndFigure(true);
                    }
                    context.DrawGeometry(selected ? _fill : null, selected ? _selected : shape.Sensor ? _sensor : _solid, geometry);
                }
                else
                    for (int i = 1; i < points.Length; i++)
                        context.DrawLine(selected ? _selected : shape.Sensor ? _sensor : _solid, Pixel(points[i - 1] + offset), Pixel(points[i] + offset));
            }
        }
    }
}
