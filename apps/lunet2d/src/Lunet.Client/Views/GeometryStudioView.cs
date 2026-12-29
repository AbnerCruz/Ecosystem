using System.Globalization;
using System.Numerics;
using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Lunet.Client.Ui;
using Lunet.Core;
using Lunet.Graphics;
using Lunet.Studio.Geometry;
using NVector2 = System.Numerics.Vector2;

namespace Lunet.Client.Views;

public sealed class GeometryStudioView : UserControl, ISaveable
{
    public const string Extension = ProjectAssetCatalog.GeometrySourceExtension;
    private enum SelectionMode { Object, Vertex, Face, Uv, Material }

    private readonly StudioAssetWorkspace _storage;
    private readonly string _path;
    private readonly Action _close;
    private readonly GeometryEditor _edit;
    private readonly Grid _viewport = new() { Background = LunetTokens.Brush(LunetTokens.Color.Stage), MinHeight = 100, ClipToBounds = true };
    private readonly Image _image = new() { Stretch = Stretch.Fill, IsHitTestVisible = false };
    private readonly TextBlock _notice = LunetUi.Text("", LunetTokens.Type.Caption, LunetTokens.Color.TextSecondary);
    private readonly StackPanel _tools = new() { Spacing = LunetTokens.Space.Xs };
    private readonly GeometryPreview _preview;
    private readonly HashSet<Guid> _vertices = [], _faces = [];
    private readonly Dictionary<long, Point> _touches = [];
    private readonly ViewportOverlay _overlay;
    private readonly StudioSheet _sheet = new() { Name = "GeometrySheet" };
    private readonly TextBlock _state = LunetUi.Text("", LunetTokens.Type.Caption, LunetTokens.Color.TextTertiary);
    private readonly Dictionary<SelectionMode, Button> _modeTools = [];
    private Control? _covering;
    private Button _undoButton = null!, _redoButton = null!, _perspectiveButton = null!, _edgesButton = null!;
    private Guid? _object;
    private Guid? _material;
    private SelectionMode _mode;
    private Camera3D? _camera;
    private WriteableBitmap? _frame;
    private Vector3 _center;
    private float _yaw = 0.45f, _pitch = 0.25f, _distance = 4.5f;
    private bool _perspective = true, _wireframe = true, _moved, _multi, _closed, _saving;
    private long _sequence;
    public GeometryDocument Document => _edit.Document;
    public Control PreviewViewport => _viewport;
    public Control FaceTab { get; } = null!;
    public bool HasPreviewFrame => _frame is not null;
    /// <summary>Where the framed model's centre shows in the view (after the lens shift that keeps it above the sheet), for a tap.</summary>
    public Point ModelPoint()
    {
        if (_camera is null) return new Point(_viewport.Bounds.Width / 2, _viewport.Bounds.Height / 2);
        var p = _camera.Project(_center, Screen());
        return new Point(p.X, p.Y);
    }

    /// <summary>Whether the Faces tools are active, and how many faces are selected (journeys check before acting).</summary>
    public bool FaceMode => _mode == SelectionMode.Face;
    public int SelectedFaces => _faces.Count;

    /// <summary>
    /// Where the first face's centroid shows in the view. Inside one triangle, never on an edge it shares with
    /// another (the model's centre falls on a plane's diagonal, where a tap may pick either half).
    /// </summary>
    public Point FacePoint()
    {
        var obj = Document.Objects.FirstOrDefault(o => o.Mesh is not null);
        if (_camera is null || obj is null) return ModelPoint();
        var mesh = _edit.Mesh(obj.Id);
        var world = _edit.World(obj.Id);
        var face = mesh.Faces[0];
        var at = mesh.Vertices.ToDictionary(v => v.Id, v => Vector3.Transform(v.Position, world));
        var p = _camera.Project((at[face.A] + at[face.B] + at[face.C]) / 3f, Screen());
        return new Point(p.X, p.Y);
    }

    public GeometryStudioView(StudioAssetWorkspace storage, string path, Action close)
    {
        _storage = storage;
        _path = path;
        _close = close;
        // A model this Lunet cannot read opens as a notice, never a crash, and is never overwritten.
        GeometryDocument document;
        var exists = storage.ListFiles().Contains(path);
        try { document = exists ? GeometryDocument.Parse(storage.ReadText(path)) : GeometryDocument.Empty; }
        catch (Exception e) when (e is InvalidDataException or System.Text.Json.JsonException or FormatException or ArgumentException)
        {
            _unreadable = e.Message;
            document = GeometryDocument.Empty;
        }
        _edit = new GeometryEditor(document);
        if (exists && _unreadable is null) _persisted = Document.ToJson();
        _object = Document.Objects.FirstOrDefault()?.Id;
        _overlay = new ViewportOverlay(this);
        _preview = new GeometryPreview(
            (sequence, pixels) => Avalonia.Threading.Dispatcher.UIThread.Post(() => AcceptFrame(sequence, pixels)),
            (sequence, message) => Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (!_closed && sequence == _sequence) Say(message); }));

        _undoButton = LunetUi.IconButton(LunetIcons.Undo, "Desfazer", () => Apply(() => _edit.Undo()), LunetTokens.Color.TextSecondary);
        _undoButton.Name = "GeometryUndo";
        _redoButton = LunetUi.IconButton(LunetIcons.Redo, "Refazer", () => Apply(() => _edit.Redo()), LunetTokens.Color.TextSecondary);
        _redoButton.Name = "GeometryRedo";
        var save = LunetUi.IconButton(LunetIcons.Check, "Salvar", () => _ = Save(), LunetTokens.Color.TextSecondary);
        save.Name = "GeometrySave";
        var header = StudioKit.TopBar("Geometria", path, () => Close(), _state, _undoButton, _redoButton, save);
        if (header.Children.OfType<Button>().FirstOrDefault(b => b.Name == "StudioBack") is { } back) back.Name = "GeometryBack";

        // The selection mode is the tool: what a tap on the model picks (object, vertex, face) and which actions the sheet offers.
        var modes = new List<Control>();
        foreach (var (mode, label, icon) in new[] { (SelectionMode.Object, "Objetos", LunetIcons.ShapeBox), (SelectionMode.Vertex, "Vértices", LunetIcons.Dropper),
                     (SelectionMode.Face, "Faces", LunetIcons.Select), (SelectionMode.Uv, "UV", LunetIcons.ElementImage), (SelectionMode.Material, "Materiais", LunetIcons.Art) })
        {
            var m = mode;
            var tool = StudioKit.Tool(icon, label, () => { _mode = m; RefreshTools(); _sheet.Open("Ferramentas"); _overlay.InvalidateVisual(); }, "GeometryTab" + mode);
            _modeTools[mode] = tool;
            if (mode == SelectionMode.Face) FaceTab = StudioToolStrip.Pin(tool);
            modes.Add(tool);
        }
        var strip = StudioKit.Strip(modes.ToArray());

        // Framing and display float over the model, where their effect is seen.
        _perspectiveButton = new Button
        {
            Content = LunetUi.Text("Persp", LunetTokens.Type.Caption, LunetTokens.Color.TextPrimary), MinHeight = LunetTokens.MinTouch, MinWidth = 52,
            BorderThickness = new Thickness(0), Padding = new Thickness(6, 0), VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        _perspectiveButton.Click += (_, _) => { _perspective = !_perspective; MarkView(); RequestPreview(); };
        _edgesButton = LunetUi.IconButton(LunetIcons.ElementStack, "Arestas", () => { _wireframe = !_wireframe; MarkView(); _overlay.InvalidateVisual(); });
        var views = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (label, yaw, pitch) in new[] { ("Frente", 0f, 0f), ("Topo", 0f, 1.55f), ("Lado", MathF.PI / 2, 0f) })
        {
            var b = new Button
            {
                Content = LunetUi.Text(label, LunetTokens.Type.Caption, LunetTokens.Color.TextSecondary), MinHeight = LunetTokens.MinTouch, MinWidth = 44,
                Background = LunetTokens.Brush("#00000000"), BorderThickness = new Thickness(0), Padding = new Thickness(6, 0),
                VerticalContentAlignment = VerticalAlignment.Center,
            };
            AutomationProperties.SetName(b, "Vista " + label);
            b.Click += (_, _) => { _yaw = yaw; _pitch = pitch; RequestPreview(); };
            views.Children.Add(b);
        }
        var floating = StudioKit.Floating(LunetUi.IconButton(LunetIcons.Fit, "Enquadrar", FocusSelection), views, _perspectiveButton, _edgesButton);
        floating.HorizontalAlignment = HorizontalAlignment.Right;
        floating.VerticalAlignment = VerticalAlignment.Top;
        _notice.TextWrapping = TextWrapping.Wrap;
        _notice.Margin = new Thickness(LunetTokens.Space.M, LunetTokens.Space.S);
        _notice.VerticalAlignment = VerticalAlignment.Bottom;
        _notice.IsHitTestVisible = false;

        _viewport.Children.Add(_image);
        _viewport.Children.Add(_overlay);
        _viewport.SizeChanged += (_, _) => RequestPreview();
        _viewport.PointerPressed += OnPress;
        _viewport.PointerMoved += OnMove;
        _viewport.PointerReleased += OnRelease;
        _viewport.PointerCaptureLost += (_, e) => _touches.Remove(e.Pointer.Id);
        _viewport.PointerWheelChanged += (_, e) => { ScaleDistance(e.Delta.Y > 0 ? 0.83 : 1.2); e.Handled = true; };

        _sheet.Add("Ferramentas", () => _tools);
        var root = new DockPanel();
        AddDocked(root, header, Dock.Top);
        var bottom = new StackPanel { Children = { strip, _sheet }, VerticalAlignment = VerticalAlignment.Bottom };
        _covering = bottom;
        bottom.PropertyChanged += (_, e) => { if (e.Property == BoundsProperty) RequestPreview(); };
        // The model view keeps its size: the sheet floats over the bottom, the camera's aspect never changes under the finger.
        root.Children.Add(new Panel { Children = { _viewport, floating, _notice, bottom } });
        root.SizeChanged += (_, change) => _sheet.OpenHeight = Math.Clamp(change.NewSize.Height * 0.4, 200, 380);
        root.SizeChanged += (_, change) =>
        {
            bool compact = change.NewSize.Width <= StudioToolStrip.CompactMaxWidth;
            foreach (var b in views.Children.OfType<Button>()) b.MinWidth = compact ? LunetTokens.MinTouch : 44;
            _perspectiveButton.MinWidth = compact ? LunetTokens.MinTouch : 52;
            floating.Margin = new Thickness(compact ? LunetTokens.Space.Xxs : LunetTokens.Space.S);
        };
        Content = root;
        Background = LunetTokens.Brush(LunetTokens.Color.Background);
        _sheet.Expanded = true;
        MarkView();
        if (_unreadable is not null)
        {
            _viewport.IsEnabled = bottom.IsEnabled = floating.IsEnabled = _undoButton.IsEnabled = _redoButton.IsEnabled = false;
            Say("Este modelo não pôde ser aberto: " + _unreadable + " O arquivo foi preservado sem mudanças.");
        }
        DetachedFromVisualTree += (_, _) => DisposePreview();
        RefreshTools();
        FocusSelection();
    }

    public static string NewPath(StudioAssetWorkspace storage)
    {
        var names = storage.ListFiles().ToHashSet(StringComparer.OrdinalIgnoreCase);
        int i = 1;
        string path;
        do { path = $"Content/Models/geometria-{i++}{Extension}"; } while (names.Contains(path));
        return path;
    }

    private string? _persisted;
    private (Task Write, string Json)? _writeInFlight;

    string ISaveable.DocumentPath => _path;
    // Not gated on _closed: closing the desktop window detaches the view before the shell flushes it.
    bool ISaveable.IsDirty => _unreadable is null && Document.ToJson() != _persisted;

    // Synchronous on purpose: the app may be killed right after pausing, and waiting on Save from the UI thread
    // would deadlock on its own continuation.
    bool ISaveable.TrySave(out string? error)
    {
        error = null;
        if (_unreadable is not null) return true;
        try
        {
            if (_writeInFlight is { } inFlight)
            {
                inFlight.Write.GetAwaiter().GetResult();
                _persisted = inFlight.Json;
                _writeInFlight = null;
            }
            var document = Document;
            var json = document.ToJson();
            if (json == _persisted) return true;
            Write(document, json);
            _persisted = json;
            Say("Geometria salva.");
            return true;
        }
        catch (Exception ex) when (SaveError(ex))
        {
            Say("Falha ao salvar: " + ex.Message);
            error = ex.Message;
            return false;
        }
    }

    private void Write(GeometryDocument document, string json) =>
        _storage.WriteBundle((_path, Encoding.UTF8.GetBytes(json)), (_path[..^Extension.Length] + ".glb", document.ExportGlb()));

    private static bool SaveError(Exception ex) =>
        ex is InvalidDataException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or NotSupportedException;

    public bool Close()
    {
        if (!_saving) _ = Save(close: true);
        return true;
    }

    private async Task Save(bool close = false)
    {
        if (_saving || _closed) return;
        if (_unreadable is not null) { if (close) { DisposePreview(); _close(); } return; } // never overwrite what was not read
        _saving = true;
        try
        {
            var document = Document;
            var json = document.ToJson();
            var write = Task.Run(() => Write(document, json));
            _writeInFlight = (write, json);
            await write;
            if (_writeInFlight is not null) _persisted = json;
            Say("Geometria salva.");
            if (close) { DisposePreview(); _close(); }
        }
        catch (Exception ex) when (SaveError(ex))
        {
            Say("Falha ao salvar: " + ex.Message);
        }
        finally { _writeInFlight = null; _saving = false; }
    }

    private void RefreshTools()
    {
        _tools.Children.Clear();
        _undoButton.IsEnabled = _edit.CanUndo && _unreadable is null;
        _redoButton.IsEnabled = _edit.CanRedo && _unreadable is null;
        foreach (var (mode, tool) in _modeTools) StudioKit.Select(tool, mode == _mode);
        _state.Text = _unreadable is not null ? "só leitura" : _saving ? "salvando…" : "";
        _sheet.Refresh();

        var obj = Document.Objects.FirstOrDefault(o => o.Id == _object);
        if (obj is null) _object = null;
        if (_mode == SelectionMode.Object) ObjectTools(obj);
        else if (obj?.Mesh is null) _tools.Children.Add(LunetUi.Secondary("Selecione um objeto com malha."));
        else if (_mode is SelectionMode.Vertex or SelectionMode.Uv) VertexTools(obj);
        else if (_mode == SelectionMode.Face) FaceTools(obj);
        else MaterialTools(obj);
    }

    private void ObjectTools(GeometryObject? obj)
    {
        var shapes = new WrapPanel { ItemHeight = 48 };
        foreach (var (shape, label) in new[] { (GeometryShape.Plane, "Plano"), (GeometryShape.Box, "Caixa"),
                     (GeometryShape.Disk, "Disco"), (GeometryShape.Cylinder, "Cilindro"), (GeometryShape.Sphere, "Esfera") })
            shapes.Children.Add(Action(label, () => Apply(() => Select(_edit.AddShape(shape, label, new Vector3(2)))),
                "Geometry" + shape));
        shapes.Children.Add(Action("Malha vazia", () => Apply(() => Select(_edit.AddEmptyMesh("Malha")))));
        shapes.Children.Add(Action("Grupo", () => Apply(() => Select(_edit.AddGroup("Grupo")))));
        shapes.Children.Add(Action("Importar GLB", () => _ = ImportGlb()));
        shapes.Children.Add(Action("Exportar GLB", () => _ = ExportGlb()));
        _tools.Children.Add(shapes);

        var picker = new ComboBox { ItemsSource = Document.Objects.Select(o => o.Name).ToArray(),
            SelectedIndex = Array.FindIndex(Document.Objects, o => o.Id == _object), MinWidth = 190, MinHeight = 48 };
        AutomationProperties.SetName(picker, "Objeto");
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedIndex < 0 || picker.SelectedIndex >= Document.Objects.Length) return;
            Select(Document.Objects[picker.SelectedIndex].Id);
            RefreshTools();
            RequestPreview();
        };
        _tools.Children.Add(picker);
        if (obj is null) return;

        var transform = new WrapPanel { ItemHeight = 48 };
        transform.Children.Add(Action("Duplicar", () => Apply(() => Select(_edit.Duplicate(obj.Id, false)))));
        transform.Children.Add(Action("Instanciar", () => Apply(() => Select(_edit.Duplicate(obj.Id, true)))));
        transform.Children.Add(StudioToolStrip.Apart(this, Action("Remover", () => Apply(() => { _edit.RemoveObject(obj.Id); _object = null; }))));
        var groups = Document.Objects.Where(o => o.Mesh is null && o.Id != obj.Id).ToArray();
        var parent = new ComboBox { PlaceholderText = "Grupo pai", ItemsSource = new[] { "Sem grupo" }.Concat(groups.Select(g => g.Name)).ToArray() };
        parent.SelectionChanged += (_, _) =>
        {
            int index = parent.SelectedIndex;
            if (index < 0 || index > groups.Length) return;
            Apply(() => _edit.SetParent(obj.Id, index == 0 ? null : groups[index - 1].Id));
        };
        transform.Children.Add(parent);
        _tools.Children.Add(transform);
        _tools.Children.Add(TransformInputs((matrix, isWorld) =>
        {
            var next = obj.Local * matrix;
            if (isWorld && obj.Parent is Guid group)
            {
                var parentWorld = _edit.World(group);
                if (!Matrix4x4.Invert(parentWorld, out var inverse)) throw new InvalidDataException("Grupo com transformação singular.");
                next = obj.Local * parentWorld * matrix * inverse;
            }
            else if (!isWorld) next = matrix * obj.Local;
            _edit.SetLocal(obj.Id, next);
        }));
    }

    private void AddSelectionControl(Panel panel)
    {
        panel.Children.Add(Action(_multi ? "Seleção múltipla" : "Seleção única", () => { _multi = !_multi; RefreshTools(); }));
        panel.Children.Add(Action("Limpar seleção", () => { _vertices.Clear(); _faces.Clear(); RefreshTools(); _overlay.InvalidateVisual(); }));
    }

    private void VertexTools(GeometryObject obj)
    {
        var mesh = _edit.Mesh(obj.Id);
        var actions = new WrapPanel { ItemHeight = 48 };
        AddSelectionControl(actions);
        actions.Children.Add(Action("Selecionar todos", () =>
        {
            _vertices.UnionWith(mesh.Vertices.Select(v => v.Id));
            RefreshTools();
            _overlay.InvalidateVisual();
        }));
        if (_mode == SelectionMode.Vertex)
        {
            actions.Children.Add(StudioToolStrip.Apart(this, Action("Remover vértices", () => Apply(() => { _edit.RemoveVertices(obj.Id, _vertices); _vertices.Clear(); }))));
            actions.Children.Add(Action("Criar face", () => Apply(() =>
            {
                if (_vertices.Count != 3) throw new InvalidDataException("Selecione três vértices na ordem desejada.");
                Guid[] points = _vertices.ToArray();
                _faces.Add(_edit.AddFace(obj.Id, points[0], points[1], points[2]));
            })));
        }
        _tools.Children.Add(actions);
        _tools.Children.Add(ChoiceRow("Vértice", mesh.Vertices.Select((v, i) => (v.Id, $"V{i + 1} · {VectorText(v.Position)}")).ToArray(),
            id => { Toggle(_vertices, id); RefreshTools(); _overlay.InvalidateVisual(); }));
        if (_mode == SelectionMode.Vertex)
        {
            var add = new WrapPanel { ItemHeight = 48 };
            NumericUpDown x = Number("X", 0), y = Number("Y", 0), z = Number("Z", 0), tolerance = Number("Tolerância", 0.01m);
            foreach (var n in new[] { x, y, z }) add.Children.Add(n);
            add.Children.Add(Action("Adicionar vértice", () => Apply(() => Toggle(_vertices, _edit.AddVertex(obj.Id, ToVector(x, y, z), NVector2.Zero)))));
            add.Children.Add(tolerance);
            add.Children.Add(Action("Soldar seleção", () => Apply(() => _edit.Weld(obj.Id, _vertices, Value(tolerance)))));
            _tools.Children.Add(add);
            _tools.Children.Add(TransformInputs((matrix, isWorld) => _edit.TransformVertices(obj.Id, _vertices, matrix, isWorld)));
        }
        else
        {
            var uv = new WrapPanel { ItemHeight = 48 };
            NumericUpDown u = Number("U", 0), v = Number("V", 0), scale = Number("Escala", 1), angle = Number("Giro", 0);
            foreach (var n in new[] { u, v, scale, angle }) uv.Children.Add(n);
            uv.Children.Add(Action("Transformar UV", () => Apply(() => _edit.TransformUv(obj.Id, _vertices,
                Matrix3x2.CreateScale(Value(scale)) * Matrix3x2.CreateRotation(Degrees(angle)) * Matrix3x2.CreateTranslation(Value(u), Value(v))))));
            uv.Children.Add(Action("Projeção planar", () => Apply(() => _edit.ProjectUv(obj.Id, _vertices, false))));
            uv.Children.Add(Action("Projeção cúbica", () => Apply(() => _edit.ProjectUv(obj.Id, _vertices, true))));
            _tools.Children.Add(uv);
        }
    }

    private void FaceTools(GeometryObject obj)
    {
        var mesh = _edit.Mesh(obj.Id);
        var actions = new WrapPanel { ItemHeight = 48 };
        // The modelling actions come first; selection helpers follow (a tap on the model is the main way to pick).
        var distance = Number("Distância", 0.5m);
        distance.Width = 140;
        actions.Children.Add(Action("Extrudir", () => Apply(() =>
        {
            if (_faces.Count != 1) throw new InvalidDataException("Selecione uma face para extrudir.");
            _edit.Extrude(obj.Id, _faces.First(), Value(distance));
        }), "GeometryExtrude"));
        actions.Children.Add(LunetUi.Labeled("Distância", distance));
        AddSelectionControl(actions);
        actions.Children.Add(Action("Selecionar todas", () =>
        {
            _faces.UnionWith(mesh.Faces.Select(f => f.Id));
            RefreshTools();
            _overlay.InvalidateVisual();
        }));
        actions.Children.Add(Action("Subdividir", () => Apply(() => _edit.Subdivide(obj.Id, _faces))));
        actions.Children.Add(StudioToolStrip.Apart(this, Action("Remover faces", () => Apply(() => { _edit.RemoveFaces(obj.Id, _faces); _faces.Clear(); }))));
        _tools.Children.Add(actions);
        _tools.Children.Add(ChoiceRow("Face", mesh.Faces.Select((f, i) => (f.Id, $"Face {i + 1}")).ToArray(),
            id => { Toggle(_faces, id); RefreshTools(); _overlay.InvalidateVisual(); }));
    }

    private void MaterialTools(GeometryObject obj)
    {
        var materials = Document.Materials;
        var selected = materials.FirstOrDefault(m => m.Id == _material);
        var name = new TextBox { Text = selected?.Name ?? "Material", MinHeight = 48, Width = 125 };
        var tint = new TextBox { Text = Hex(selected?.Color ?? Vector4.One), PlaceholderText = "RRGGBBAA", MinHeight = 48, Width = 125 };
        var alpha = new ComboBox { ItemsSource = new[] { "Opaco", "Recorte", "Mistura" },
            SelectedIndex = selected?.Blend == BlendMode.Alpha ? 2 : selected?.AlphaCutoff.HasValue == true ? 1 : 0 };
        var cutoff = Number("Corte", (decimal)(selected?.AlphaCutoff ?? 0.5f));
        var twoSides = new CheckBox { Content = "As duas faces", IsChecked = selected?.DoubleSided ?? true };
        _tools.Children.Add(ChoiceRow("Material", materials.Select(m => (m.Id, m.Name)).ToArray(), id => { _material = id; RefreshTools(); }));
        var actions = new WrapPanel { ItemHeight = 48 };
        foreach (var control in new Control[] { name, tint, alpha, cutoff, twoSides }) actions.Children.Add(control);
        GeometryMaterial Build(byte[]? png) => new(_material ?? Guid.NewGuid(), name.Text?.Trim() ?? "", ParseHex(tint.Text),
            png, alpha.SelectedIndex == 2 ? BlendMode.Alpha : BlendMode.Opaque, twoSides.IsChecked == true,
            alpha.SelectedIndex == 1 ? Value(cutoff) : null);
        actions.Children.Add(Action("Salvar material", () => Apply(() =>
        {
            var material = Build(selected?.Png);
            _edit.SaveMaterial(material);
            _material = material.Id;
        })));
        actions.Children.Add(Action("Usar textura PNG", () => _ = PickTexture(Build)));
        actions.Children.Add(Action("Novo material", () => { _material = null; RefreshTools(); }));
        actions.Children.Add(Action("Aplicar nas faces", () => Apply(() =>
        {
            if (_material is null) throw new InvalidDataException("Selecione um material.");
            var faces = _faces.Count > 0 ? _faces : _edit.Mesh(obj.Id).Faces.Select(f => f.Id).ToHashSet();
            _edit.AssignMaterial(obj.Id, faces, _material);
        })));
        _tools.Children.Add(actions);
    }

    private async Task PickTexture(Func<byte[]?, GeometryMaterial> build)
    {
        var file = await Pick("Textura PNG", "*.png", "image/png");
        if (file is null) return;
        using (file)
        {
            try
            {
                using var input = await file.OpenReadAsync();
                using var output = new MemoryStream();
                byte[] bytes = new byte[32 * 1024];
                int count;
                while ((count = await input.ReadAsync(bytes)) > 0)
                {
                    if (output.Length + count > 16 * 1024 * 1024)
                        throw new InvalidDataException("A textura excede 16 MiB.");
                    output.Write(bytes, 0, count);
                }
                byte[] png = output.ToArray();
                _ = await Task.Run(() => Lunet.Content.PngDecoder.Decode(png));
                Apply(() =>
                {
                    var material = build(png);
                    _edit.SaveMaterial(material);
                    _material = material.Id;
                });
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or NotSupportedException)
            {
                Say(ex.Message);
            }
        }
    }

    private async Task ImportGlb()
    {
        var file = await Pick("Importar GLB ou glTF", "*.glb;*.gltf", "model/gltf-binary");
        if (file is null) return;
        using (file)
        {
            try
            {
                using var input = await file.OpenReadAsync();
                var imported = await Task.Run(() => GeometryDocument.Import(input, name =>
                    new MemoryStream(_storage.ReadBytes("Content/Models/" + name, 64 * 1024 * 1024), writable: false)));
                Apply(() =>
                {
                    _edit.Replace(new GeometryDocument([.. Document.Objects, .. imported.Objects],
                        [.. Document.Meshes, .. imported.Meshes], [.. Document.Materials, .. imported.Materials]));
                    if (imported.Objects.Length > 0) Select(imported.Objects[0].Id);
                    FocusSelection();
                });
                Say("Modelo importado. O arquivo original continua disponível.");
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                Say("Falha ao importar: " + ex.Message);
            }
        }
    }

    private async Task ExportGlb()
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { CanSave: true } provider) return;
        using var file = await provider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Exportar GLB", DefaultExtension = "glb", SuggestedFileName = "geometria.glb",
        });
        if (file is null) return;
        try
        {
            var document = Document;
            byte[] bytes = await Task.Run(document.ExportGlb);
            using var stream = await file.OpenWriteAsync();
            stream.SetLength(0);
            await stream.WriteAsync(bytes);
            Say("GLB exportado.");
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { Say(ex.Message); }
    }

    private async Task<IStorageFile?> Pick(string title, string patterns, string mime)
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { CanOpen: true } provider) return null;
        var files = await provider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            FileTypeFilter = [new FilePickerFileType(title) { Patterns = patterns.Split(';'), MimeTypes = [mime, "application/octet-stream"] }],
        });
        return files.FirstOrDefault();
    }

    private void Select(Guid id)
    {
        if (_object == id) return;
        _object = id;
        _vertices.Clear();
        _faces.Clear();
    }

    private void Apply(Action change)
    {
        if (_saving || _closed) return;
        try
        {
            change();
            if (_object is Guid selected && Document.Objects.All(o => o.Id != selected)) _object = null;
            if (_object is Guid obj && _edit.Object(obj).Mesh is not null)
            {
                var mesh = _edit.Mesh(obj);
                _vertices.IntersectWith(mesh.Vertices.Select(v => v.Id));
                _faces.IntersectWith(mesh.Faces.Select(f => f.Id));
            }
            Say("");
            RefreshTools();
            RequestPreview();
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException or InvalidOperationException or KeyNotFoundException or NotSupportedException)
        {
            Say(ex.Message);
        }
    }

    private void FocusSelection()
    {
        if (_object is Guid id && _edit.Object(id).Mesh is not null)
        {
            var mesh = _edit.Mesh(id);
            var world = _edit.World(id);
            if (mesh.Vertices.Length > 0)
            {
                var min = Vector3.Transform(mesh.Vertices[0].Position, world);
                var max = min;
                foreach (var point in mesh.Vertices)
                {
                    var transformed = Vector3.Transform(point.Position, world);
                    min = Vector3.Min(min, transformed);
                    max = Vector3.Max(max, transformed);
                }
                _center = (min + max) * 0.5f;
                _distance = Math.Clamp((max - min).Length() * 1.6f, 0.25f, 1000);
            }
        }
        RequestPreview();
    }

    private void RequestPreview()
    {
        double width = _viewport.Bounds.Width, height = _viewport.Bounds.Height;
        if (_closed || width < 1 || height < 1) return;
        float aspect = (float)(width / height);
        var offset = new Vector3(MathF.Sin(_yaw) * MathF.Cos(_pitch), MathF.Sin(_pitch), MathF.Cos(_yaw) * MathF.Cos(_pitch));
        var view = Matrix4x4.CreateLookAt(_center + offset * _distance, _center, Vector3.UnitY);
        var projection = _perspective ? Matrix4x4.CreatePerspectiveFieldOfView(1.0f, aspect, 0.02f, 1500) :
            Matrix4x4.CreateOrthographic(_distance * aspect, _distance, 0.02f, 1500);
        // Lens shift: the tools and sheet cover the bottom of the view without resizing it, so the camera centres the
        // part still visible. The overlay projects with the same matrix, so selection stays on the model.
        double covered = Math.Clamp(_covering?.Bounds.Height ?? 0, 0, height * 0.7);
        projection *= Matrix4x4.CreateTranslation(0, (float)(covered / height), 0);
        _camera = new Camera3D(view, projection);
        double scale = Math.Min(1.0, 1200.0 / Math.Max(width, height));
        _preview.Render(Document, _camera, Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)), ++_sequence);
        _overlay.InvalidateVisual();
    }

    private unsafe void AcceptFrame(long sequence, GeometryFrame frame)
    {
        if (_closed || sequence != _sequence) return;
        if (_frame is null || _frame.PixelSize != new PixelSize(frame.Width, frame.Height))
        {
            _frame?.Dispose();
            _frame = new WriteableBitmap(new PixelSize(frame.Width, frame.Height), new Avalonia.Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Unpremul);
            _image.Source = _frame;
        }
        using var target = _frame.Lock();
        Span<byte> bytes = new((void*)target.Address, target.RowBytes * frame.Height);
        for (int y = 0; y < frame.Height; y++)
            frame.Rgba.AsSpan(y * frame.Width * 4, frame.Width * 4).CopyTo(bytes.Slice(y * target.RowBytes, frame.Width * 4));
        _image.InvalidateVisual();
    }

    private void OnPress(object? sender, PointerPressedEventArgs e)
    {
        if (_touches.Count == 0) _moved = false;
        _touches[e.Pointer.Id] = e.GetPosition(_viewport);
        _moved |= _touches.Count > 1;
        e.Pointer.Capture(_viewport);
        e.Handled = true;
    }

    private void OnMove(object? sender, PointerEventArgs e)
    {
        if (!_touches.TryGetValue(e.Pointer.Id, out var old)) return;
        var point = e.GetPosition(_viewport);
        var delta = point - old;
        if (!_moved && Math.Sqrt(delta.X * delta.X + delta.Y * delta.Y) < 5) return;
        _moved = true;
        _touches[e.Pointer.Id] = point;
        if (_touches.Count > 1)
        {
            var other = _touches.First(x => x.Key != e.Pointer.Id).Value;
            double current = Distance(point, other);
            if (current > 4) _distance = Math.Clamp(_distance * (float)(Distance(old, other) / current), 0.2f, 1000);
            var right = new Vector3(MathF.Cos(_yaw), 0, -MathF.Sin(_yaw));
            _center += (right * (float)-delta.X + Vector3.UnitY * (float)delta.Y) * (_distance / 900);
        }
        else
        {
            _yaw -= (float)delta.X / 160;
            _pitch = Math.Clamp(_pitch + (float)delta.Y / 160, -1.55f, 1.55f);
        }
        RequestPreview();
        e.Handled = true;
    }

    private void OnRelease(object? sender, PointerReleasedEventArgs e)
    {
        if (!_touches.Remove(e.Pointer.Id)) return;
        e.Pointer.Capture(null);
        if (!_moved) Pick(e.GetPosition(_viewport));
        e.Handled = true;
    }

    private void Pick(Point point)
    {
        if (_camera is null) return;
        var screen = Screen();
        var ray = _camera.PickingRay(new NVector2((float)point.X, (float)point.Y), screen);
        float nearest = float.PositiveInfinity;
        GeometryObject? selection = null;
        GeometryFace? nearestFace = null;
        foreach (var obj in Document.Objects)
        {
            if (obj.Mesh is null) continue;
            var mesh = _edit.Mesh(obj.Id);
            var world = _edit.World(obj.Id);
            var vertices = mesh.Vertices.ToDictionary(v => v.Id, v => Vector3.Transform(v.Position, world));
            foreach (var face in mesh.Faces)
            {
                if (!Hit(ray, vertices[face.A], vertices[face.B], vertices[face.C], out float distance) || distance >= nearest) continue;
                nearest = distance;
                selection = obj;
                nearestFace = face;
            }
        }
        if (selection is null || nearestFace is null) return;
        Select(selection.Id);
        if (_mode is SelectionMode.Face or SelectionMode.Material) Toggle(_faces, nearestFace.Id);
        if (_mode is SelectionMode.Vertex or SelectionMode.Uv)
        {
            var world = _edit.World(selection.Id);
            var mesh = _edit.Mesh(selection.Id);
            Guid closest = nearestFace.Vertices.MinBy(id =>
            {
                var projected = _camera.Project(Vector3.Transform(mesh.Vertices.Single(v => v.Id == id).Position, world), screen);
                return NVector2.DistanceSquared(new NVector2(projected.X, projected.Y), new NVector2((float)point.X, (float)point.Y));
            });
            Toggle(_vertices, closest);
        }
        RefreshTools();
        _overlay.InvalidateVisual();
    }

    private static bool Hit(Ray3D ray, Vector3 a, Vector3 b, Vector3 c, out float distance)
    {
        var e1 = b - a;
        var e2 = c - a;
        var h = Vector3.Cross(ray.Direction, e2);
        float determinant = Vector3.Dot(e1, h);
        distance = 0;
        if (MathF.Abs(determinant) < 1e-8f) return false;
        var s = ray.Origin - a;
        float u = Vector3.Dot(s, h) / determinant;
        if (u is < 0 or > 1) return false;
        var q = Vector3.Cross(s, e1);
        float v = Vector3.Dot(ray.Direction, q) / determinant;
        if (v < 0 || u + v > 1) return false;
        distance = Vector3.Dot(e2, q) / determinant;
        return distance > 0;
    }

    private void Toggle(HashSet<Guid> set, Guid id)
    {
        if (!_multi) { set.Clear(); set.Add(id); }
        else if (!set.Add(id)) set.Remove(id);
    }
    private static double Distance(Point a, Point b)
    {
        var delta = a - b;
        return Math.Sqrt(delta.X * delta.X + delta.Y * delta.Y);
    }

    private void MarkView()
    {
        _perspectiveButton.Background = LunetTokens.Brush("#00000000");
        if (_perspectiveButton.Content is TextBlock projection) projection.Text = _perspective ? "Persp" : "Orto";
        AutomationProperties.SetName(_perspectiveButton, _perspective ? "Perspectiva (toque para ortográfica)" : "Ortográfica (toque para perspectiva)");
        _edgesButton.Background = LunetTokens.Brush(_wireframe ? LunetTokens.Color.PrimarySoft : "#00000000");
        AutomationProperties.SetName(_edgesButton, _wireframe ? "Arestas visíveis" : "Mostrar arestas");
    }

    private void ScaleDistance(double factor) { _distance = Math.Clamp(_distance * (float)factor, 0.2f, 1000); RequestPreview(); }
    private Viewport Screen() => new(0, 0, Math.Max(1, (int)_viewport.Bounds.Width), Math.Max(1, (int)_viewport.Bounds.Height));
    private void Say(string message) => _notice.Text = message;
    private readonly string? _unreadable;

    private void DisposePreview()
    {
        if (_closed) return;
        _closed = true;
        _preview.Dispose();
        _image.Source = null;
        _frame?.Dispose();
        _frame = null;
    }

    private Control TransformInputs(Action<Matrix4x4, bool> submit)
    {
        var actions = new WrapPanel { ItemHeight = 48 };
        var x = Number("X", 0);
        var y = Number("Y", 0);
        var z = Number("Z", 0);
        var mode = new ComboBox { SelectedIndex = 0, ItemsSource = new[] { "Mover", "Girar °", "Escalar" }, MinHeight = 48 };
        var world = new CheckBox { Content = "Mundo" };
        foreach (var input in new Control[] { mode, x, y, z, world }) actions.Children.Add(input);
        actions.Children.Add(Action("Aplicar transformação", () => Apply(() =>
        {
            var vector = ToVector(x, y, z);
            Matrix4x4 matrix = mode.SelectedIndex switch
            {
                0 => Matrix4x4.CreateTranslation(vector),
                1 => Matrix4x4.CreateFromYawPitchRoll(vector.Y * MathF.PI / 180, vector.X * MathF.PI / 180, vector.Z * MathF.PI / 180),
                _ => Matrix4x4.CreateScale(vector),
            };
            submit(matrix, world.IsChecked == true);
        })));
        return actions;
    }

    private static string VectorText(Vector3 v) => FormattableString.Invariant($"{v.X:0.##}, {v.Y:0.##}, {v.Z:0.##}");
    private static Vector3 ToVector(NumericUpDown x, NumericUpDown y, NumericUpDown z) => new(Value(x), Value(y), Value(z));
    private static float Value(NumericUpDown input) => (float)input.Value.GetValueOrDefault();
    private static float Degrees(NumericUpDown input) => Value(input) * MathF.PI / 180;
    private static NumericUpDown Number(string label, decimal initial)
    {
        var input = new NumericUpDown { Value = initial, Increment = 0.1m, Minimum = -10_000, Maximum = 10_000,
            Width = 112, MinHeight = 48, PlaceholderText = label, FormatString = "0.###" };
        AutomationProperties.SetName(input, label);
        return input;
    }

    private static Button Action(string title, Action action, string? name = null)
    {
        var button = LunetUi.Button(title, ButtonKind.Secondary, onClick: action);
        button.MinHeight = 48;
        button.Name = name;
        return button;
    }

    private static Control ChoiceRow(string title, (Guid Id, string Name)[] entries, Action<Guid> choose)
    {
        var picker = new ComboBox { PlaceholderText = title, ItemsSource = entries.Select(e => e.Name).ToArray(),
            MinWidth = 190, MinHeight = 48, IsEnabled = entries.Length > 0 };
        AutomationProperties.SetName(picker, title);
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedIndex >= 0 && picker.SelectedIndex < entries.Length) choose(entries[picker.SelectedIndex].Id);
        };
        return picker;
    }

    private static void AddDocked(DockPanel panel, Control child, Dock dock)
    {
        DockPanel.SetDock(child, dock);
        panel.Children.Add(child);
    }

    private static Control Horizontal(Control content) => new ScrollViewer
    {
        Content = content,
        HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden,
        VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
    };

    private static string Hex(Vector4 color) => $"{(byte)(color.X * 255):X2}{(byte)(color.Y * 255):X2}{(byte)(color.Z * 255):X2}{(byte)(color.W * 255):X2}";
    private static Vector4 ParseHex(string? value)
    {
        string hex = (value ?? "").Trim().TrimStart('#');
        if (hex.Length == 6) hex += "FF";
        if (hex.Length != 8 || !uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgba))
            throw new InvalidDataException("Informe uma cor RRGGBB ou RRGGBBAA.");
        return new Vector4(rgba >> 24, rgba >> 16 & 255, rgba >> 8 & 255, rgba & 255) / 255f;
    }

    private sealed class ViewportOverlay(GeometryStudioView owner) : Control
    {
        private static readonly Pen Edge = new(new SolidColorBrush(Avalonia.Media.Color.FromArgb(175, 124, 156, 222)), 1);
        private static readonly Pen Selected = new(new SolidColorBrush(Colors.Orange), 2);
        private static readonly IBrush Vertex = new SolidColorBrush(Colors.Orange);
        private static readonly Pen Grid = new(new SolidColorBrush(Avalonia.Media.Color.FromArgb(40, 255, 255, 255)), 1);
        private static readonly Pen GridAxisX = new(new SolidColorBrush(Avalonia.Media.Color.FromArgb(150, 255, 107, 122)), 1.5);
        private static readonly Pen GridAxisZ = new(new SolidColorBrush(Avalonia.Media.Color.FromArgb(150, 124, 179, 255)), 1.5);

        private static bool Visible(Camera3D camera, Vector3 world)
        {
            var clip = Vector4.Transform(new Vector4(world, 1), camera.ViewProjection);
            return clip.W > 0 && clip.Z >= 0 && clip.Z <= clip.W;
        }

        /// <summary>The ground grid (y = 0) and the axis gizmo: orientation on an unlit model, drawn by the editor, not the runtime.</summary>
        private void Guides(DrawingContext context, Camera3D camera, Viewport screen)
        {
            const int half = 5;
            for (int i = -half; i <= half; i++)
            {
                Line(context, camera, screen, new Vector3(i, 0, -half), new Vector3(i, 0, half), i == 0 ? GridAxisZ : Grid);
                Line(context, camera, screen, new Vector3(-half, 0, i), new Vector3(half, 0, i), i == 0 ? GridAxisX : Grid);
            }
            // Gizmo: the view's rotation applied to the unit axes, in the bottom-left corner.
            var origin = new Point(36, Bounds.Height - 36);
            foreach (var (axis, color, name) in new[] { (Vector3.UnitX, LunetTokens.Color.Danger, "X"), (Vector3.UnitY, LunetTokens.Color.Success, "Y"), (Vector3.UnitZ, LunetTokens.Color.Info, "Z") })
            {
                var d = Vector3.TransformNormal(axis, camera.View);
                var tip = new Point(origin.X + d.X * 22, origin.Y - d.Y * 22);
                var pen = new Pen(LunetTokens.Brush(color), 2);
                context.DrawLine(pen, origin, tip);
                context.DrawText(new FormattedText(name, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(LunetTokens.UiFont), 10,
                    LunetTokens.Brush(color)), new Point(tip.X + (d.X >= 0 ? 2 : -9), tip.Y - 6));
            }
        }

        private static void Line(DrawingContext context, Camera3D camera, Viewport screen, Vector3 a, Vector3 b, Pen pen)
        {
            // Clip the segment to the part in front of the camera, so a grid line behind it never wraps across the view.
            const int steps = 10;
            Point? last = null;
            for (int i = 0; i <= steps; i++)
            {
                var p = Vector3.Lerp(a, b, i / (float)steps);
                if (!Visible(camera, p)) { last = null; continue; }
                var v = camera.Project(p, screen);
                var point = new Point(v.X, v.Y);
                if (last is { } l) context.DrawLine(pen, l, point);
                last = point;
            }
        }

        public override void Render(DrawingContext context)
        {
            base.Render(context);
            if (owner._camera is not { } cam) return;
            Guides(context, cam, owner.Screen());
            if (owner._camera is not { } camera || owner._object is not Guid id || owner._edit.Object(id).Mesh is null) return;
            var screen = owner.Screen();
            var mesh = owner._edit.Mesh(id);
            var transform = owner._edit.World(id);
            var points = new Dictionary<Guid, Point>();
            foreach (var vertex in mesh.Vertices)
            {
                var world = Vector3.Transform(vertex.Position, transform);
                var clip = Vector4.Transform(new Vector4(world, 1), camera.ViewProjection);
                if (clip.W <= 0 || clip.Z < 0 || clip.Z > clip.W) continue;
                var v = camera.Project(world, screen);
                points.Add(vertex.Id, new Point(v.X, v.Y));
            }
            foreach (var face in mesh.Faces)
            {
                bool active = owner._faces.Contains(face.Id);
                if (!active && !owner._wireframe) continue;
                if (!points.TryGetValue(face.A, out var a) || !points.TryGetValue(face.B, out var b) || !points.TryGetValue(face.C, out var c)) continue;
                var pen = active ? Selected : Edge;
                context.DrawLine(pen, a, b); context.DrawLine(pen, b, c); context.DrawLine(pen, c, a);
            }
            foreach (var vertex in owner._vertices)
                if (points.TryGetValue(vertex, out var point)) context.DrawEllipse(Vertex, null, point, 4, 4);
        }
    }
}
