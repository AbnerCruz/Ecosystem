using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Lunet.Client.Shell;
using Lunet.Client.Ui;
using Lunet.Core;
using Lunet.Graphics;
using Lunet.Studio.Composition;

namespace Lunet.Client.Views;

/// <summary>
/// Composition Studio (owner, 02/12: viewport first, direct manipulation). The viewport is the composition seen from
/// its camera: the game's own Vulkan render when the device has it, and always an editing overlay projected by the
/// same camera (outlines, markers, ground grid) so selection and dragging work everywhere — without Vulkan the overlay
/// is labelled a schematic, never sold as a render. Tap selects, drag moves on the object's plane. Tools add sprites,
/// meshes, maps and groups from the game's resources; the selection's transform, the hierarchy, the camera and the
/// scene live in a collapsible sheet. Document and runtime are unchanged (CompositionEditor, SpatialComposition).
/// </summary>
public sealed class CompositionStudioView : UserControl, ISaveable
{
    private readonly StudioAssetWorkspace _storage;
    private readonly string _path;
    private readonly Action _close;
    private readonly CompositionEditor _editor;
    private readonly string? _unreadable;
    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private readonly SceneOverlay _overlay;
    private readonly TextBlock _state = LunetUi.Text("", LunetTokens.Type.Caption, LunetTokens.Color.TextTertiary);
    private readonly TextBlock _notice = LunetUi.Text("", LunetTokens.Type.Caption, LunetTokens.Color.TextSecondary);
    private readonly TextBlock _mode = LunetUi.Text("", LunetTokens.Type.Caption, LunetTokens.Color.TextTertiary);
    private readonly StudioSheet _sheet = new() { Name = "CompositionSheet" };
    private readonly Button _undoButton, _redoButton, _cameraButton;
    private string? _saved, _selected, _camera;
    private CompositionResource _adding = CompositionResource.Sprite;
    private bool _closed;
    private CompositionFrame? _lastFrame;
    private WriteableBitmap? _bitmap;
    private CancellationTokenSource? _pending;
    private Task _work = Task.CompletedTask;
    private (Point Start, Vector3 Origin, string Id)? _drag;
    private Vector3 _dragDelta;

    public CompositionStudioView(StudioAssetWorkspace storage, string path, Action close)
    {
        (_storage, _path, _close) = (storage, path, close);
        _saved = storage.Exists(path) ? storage.ReadText(path) : null;
        // A composition this Lunet cannot read opens as a notice, never a crash, and is never overwritten.
        try { _editor = new CompositionEditor(_saved ?? CompositionEditor.Initial); }
        catch (Exception e) when (e is InvalidDataException or System.Text.Json.JsonException or FormatException or ArgumentException)
        {
            _unreadable = e.Message;
            _editor = new CompositionEditor(CompositionEditor.Initial);
        }
        _camera = _editor.Cameras.FirstOrDefault()?.Id;
        _overlay = new SceneOverlay(this) { Name = "CompositionViewport" };
        AutomationProperties.SetName(_overlay, "Viewport da composição: toque para selecionar, arraste para mover");

        _undoButton = LunetUi.IconButton(LunetIcons.Undo, "Desfazer", () => Change(() => { _editor.Undo(); return _selected; }), LunetTokens.Color.TextSecondary);
        _redoButton = LunetUi.IconButton(LunetIcons.Redo, "Refazer", () => Change(() => { _editor.Redo(); return _selected; }), LunetTokens.Color.TextSecondary);
        var export = LunetUi.IconButton(LunetIcons.Download, "Salvar imagem da câmera", ExportFrame, LunetTokens.Color.TextSecondary);
        var save = LunetUi.IconButton(LunetIcons.Check, "Salvar", () => Save(), LunetTokens.Color.TextSecondary);
        var top = StudioKit.TopBar("Composição", path, () => Close(), _state, _undoButton, _redoButton, export, save);

        _cameraButton = LunetUi.Button("", ButtonKind.Ghost, LunetIcons.Fit, NextCamera);
        _cameraButton.Name = "CompositionCamera";
        var cameraFloat = StudioKit.Floating(_cameraButton);
        cameraFloat.HorizontalAlignment = HorizontalAlignment.Right;
        cameraFloat.VerticalAlignment = VerticalAlignment.Top;
        _mode.Margin = new Thickness(LunetTokens.Space.M, LunetTokens.Space.S);
        _mode.VerticalAlignment = VerticalAlignment.Top;
        _notice.Margin = new Thickness(LunetTokens.Space.M, LunetTokens.Space.S);
        _notice.VerticalAlignment = VerticalAlignment.Bottom;
        _notice.TextWrapping = TextWrapping.Wrap;
        var viewport = new Panel
        {
            Background = LunetTokens.Brush(LunetTokens.Color.Stage), ClipToBounds = true,
            Children = { _image, _overlay, _mode, cameraFloat, _notice },
        };

        var tools = StudioKit.Strip(
            StudioKit.Tool(LunetIcons.Art, "Sprite", () => StartAdding(CompositionResource.Sprite), "CompositionAddSprite"),
            StudioKit.Tool(LunetIcons.ShapeBox, "Malha", () => StartAdding(CompositionResource.Mesh), "CompositionAddMesh"),
            StudioKit.Tool(LunetIcons.Map, "Mapa", () => StartAdding(CompositionResource.TileMap), "CompositionAddMap"),
            StudioKit.Tool(LunetIcons.Folder, "Grupo", () => Change(() => _editor.Add(CompositionResource.Group, null, GroupOfSelection())), "CompositionAddGroup"),
            StudioKit.Gap(),
            StudioKit.Tool(LunetIcons.Copy, "Duplicar", () => Change(() => _editor.Duplicate(Need())), "CompositionDuplicate"),
            StudioKit.Gap(),
            StudioKit.DestructiveTool("Apagar", () => Change(() => { _editor.Remove(Need()); return null; }), "CompositionRemove"));

        _sheet.Add("Propriedades", Inspector);
        _sheet.Add("Hierarquia", Hierarchy);
        _sheet.Add("Recursos", ResourcePicker);
        _sheet.Add("Câmera", CameraPage);
        _sheet.Add("Cena", ScenePage);

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        // Tools and the sheet float over the bottom of the content: opening the inspector never resizes the view (the
        // camera's aspect and the scene under the finger stay put).
        var bottom = new StackPanel { Children = { tools, _sheet }, VerticalAlignment = VerticalAlignment.Bottom };
        root.Children.Add(new Panel { Children = { viewport, bottom } });
        root.SizeChanged += (_, e) => _sheet.OpenHeight = Math.Clamp(e.NewSize.Height * 0.4, 200, 380);
        Content = root;
        Background = LunetTokens.Brush(LunetTokens.Color.Background);

        _overlay.PointerPressed += OnPressed;
        _overlay.PointerMoved += OnMoved;
        _overlay.PointerReleased += OnReleased;
        _overlay.PointerCaptureLost += (_, _) => { _drag = null; _dragDelta = default; _overlay.InvalidateVisual(); };
        DetachedFromVisualTree += (_, _) => Release();
        // The camera's view on opening, not an empty black box (edits refresh it).
        AttachedToVisualTree += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (!_closed && _unreadable is null && _image.Source is null) _ = Preview();
        }, Avalonia.Threading.DispatcherPriority.Background);
        if (_unreadable is not null)
        {
            tools.IsEnabled = false; _sheet.IsEnabled = false; _overlay.IsHitTestVisible = false;
            _notice.Text = "Esta composição não pôde ser aberta: " + _unreadable + " O arquivo foi preservado sem mudanças.";
        }
        Refresh();
    }

    /// <summary>The selected instance (tests, inspector).</summary>
    public string? Selected => _selected;

    /// <summary>The editor (tests read the document through it).</summary>
    public CompositionEditor Editor => _editor;

    /// <summary>The viewport (tests: where pointer input goes).</summary>
    public Control Viewport => _overlay;

    /// <summary>Where an instance is drawn now, in viewport coordinates (tests touch what a person sees).</summary>
    public Point? PointOf(string id) => _overlay.Anchor(id);

    public static string NewPath(StudioAssetWorkspace storage)
    {
        int n = 1;
        while (storage.Exists($"Content/Compositions/composição-{n}{ProjectAssetCatalog.CompositionExtension}")) n++;
        return $"Content/Compositions/composição-{n}{ProjectAssetCatalog.CompositionExtension}";
    }

    string ISaveable.DocumentPath => _path;
    bool ISaveable.IsDirty => _unreadable is null && _saved != _editor.Source;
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
            if (_unreadable is not null || _saved == _editor.Source) return true; // never overwrite what was not read
            string? current = _storage.Exists(_path) ? _storage.ReadText(_path) : null;
            if (current != _saved) throw new IOException("O arquivo mudou desde que foi aberto.");
            _storage.WriteText(_path, _editor.Source);
            _saved = _editor.Source;
            Refresh();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _notice.Text = ex.Message;
            return false;
        }
    }

    private void Change(Func<string?> edit)
    {
        try
        {
            _selected = edit();
            _notice.Text = "";
            Refresh();
            _ = Preview();
        }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or ArgumentException or FormatException or OverflowException or KeyNotFoundException)
        { _notice.Text = ex.Message; }
    }

    private void Refresh()
    {
        if (_selected is not null && _editor.Items.All(i => i.Id != _selected)) _selected = null;
        if (_camera is null || _editor.Cameras.All(c => c.Id != _camera)) _camera = _editor.Cameras.FirstOrDefault()?.Id;
        _state.Text = _editor.Source == _saved ? "· salvo" : "· não salvo";
        _undoButton.IsEnabled = _editor.CanUndo; _undoButton.Opacity = _editor.CanUndo ? 1 : 0.35;
        _redoButton.IsEnabled = _editor.CanRedo; _redoButton.Opacity = _editor.CanRedo ? 1 : 0.35;
        _cameraButton.Content = LunetUi.Text(_camera ?? "sem câmera", LunetTokens.Type.Label);
        AutomationProperties.SetName(_cameraButton, "Câmera da vista: " + (_camera ?? "nenhuma") + " (toque para trocar)");
        _mode.Text = _lastFrame is null ? "Esquema pela câmera · sem prévia Vulkan" : "";
        _overlay.InvalidateVisual();
        _sheet.Refresh();
    }

    private string Need() => _selected ?? throw new InvalidOperationException("Toque numa instância no viewport ou na Hierarquia.");

    private string? GroupOfSelection() =>
        _selected is { } id && _editor.Items.FirstOrDefault(i => i.Id == id) is { } item
            ? item.Kind == CompositionResource.Group ? item.Id : item.Parent
            : null;

    public void Select(string? id)
    {
        _selected = id;
        _overlay.InvalidateVisual();
        if (id is not null && _sheet.Page is null or "Recursos") _sheet.Open("Propriedades");
        else _sheet.Refresh();
    }

    private void NextCamera()
    {
        var cameras = _editor.Cameras;
        if (cameras.Count == 0) return;
        int index = cameras.ToList().FindIndex(c => c.Id == _camera);
        _camera = cameras[(index + 1) % cameras.Count].Id;
        Refresh();
        _ = Preview();
    }

    // ---------- adding ----------

    private void StartAdding(CompositionResource kind)
    {
        _adding = kind;
        _sheet.Open("Recursos");
    }

    /// <summary>Adds a resource instance (from the Recursos page), inside the selected group, and selects it.</summary>
    public void AddResource(CompositionResource kind, string contentPath)
    {
        Change(() => _editor.Add(kind, contentPath, GroupOfSelection()));
        if (_selected is not null) _sheet.Open("Propriedades"); // what was just placed is what one adjusts next
    }

    private Control ResourcePicker()
    {
        var panel = new StackPanel();
        var kinds = new WrapPanel { Margin = new Thickness(0, 0, 0, LunetTokens.Space.Xs) };
        foreach (var (kind, label) in new[] { (CompositionResource.Sprite, "Sprites"), (CompositionResource.Mesh, "Malhas GLB"), (CompositionResource.TileMap, "Mapas") })
        {
            var k = kind;
            var b = LunetUi.Button(label, kind == _adding ? ButtonKind.Primary : ButtonKind.Ghost, null, () => { _adding = k; _sheet.Refresh(); });
            b.MinHeight = 40; b.Margin = new Thickness(0, 0, 4, 4);
            kinds.Children.Add(b);
        }
        panel.Children.Add(kinds);
        var assets = _storage.ListFiles().Where(f => f.StartsWith("Content/", StringComparison.Ordinal))
            .Select(f => f[8..]).Where(f => KindOf(f) == _adding).ToArray();
        if (assets.Length == 0)
            panel.Children.Add(LunetUi.Text(_adding switch
            {
                CompositionResource.Mesh => "Nenhum modelo GLB no jogo. Crie um na Geometria ou importe um .glb.",
                CompositionResource.TileMap => "Nenhum mapa no jogo. Crie um no Studio de Mapa.",
                _ => "Nenhuma imagem PNG no jogo. Desenhe um sprite ou importe uma imagem.",
            }, LunetTokens.Type.Label, LunetTokens.Color.TextSecondary));
        foreach (var asset in assets)
        {
            var a = asset;
            var row = LunetUi.Row(System.IO.Path.GetFileName(a), System.IO.Path.GetDirectoryName(a)?.Replace('\\', '/') ?? "", null, null,
                () => AddResource(_adding, a));
            row.Name = "CompositionAsset-" + a;
            panel.Children.Add(row);
        }
        return panel;
    }

    private static CompositionResource? KindOf(string relative)
    {
        if (relative.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) return CompositionResource.Sprite;
        if (relative.EndsWith(".glb", StringComparison.OrdinalIgnoreCase)) return CompositionResource.Mesh;
        if (relative.EndsWith(".tilemap.json", StringComparison.OrdinalIgnoreCase)) return CompositionResource.TileMap;
        return null;
    }

    // ---------- inspector ----------

    private Control Inspector()
    {
        var panel = new StackPanel { Spacing = 2 };
        var item = _editor.Items.FirstOrDefault(i => i.Id == _selected);
        if (item is null)
        {
            panel.Children.Add(LunetUi.Text("Toque numa instância no viewport ou na Hierarquia para editar posição, rotação, escala e aparência.",
                LunetTokens.Type.Label, LunetTokens.Color.TextSecondary));
            return panel;
        }
        var name = new TextBox { Text = item.Name, PlaceholderText = item.Id, Name = "CompositionName" };
        Commit(name, () => _editor.Change(item with { Name = name.Text ?? "" }));
        panel.Children.Add(StudioKit.Property("Nome", name));
        panel.Children.Add(LunetUi.Text(KindName(item.Kind) + (item.Resource is { } r ? " · " + r : ""), LunetTokens.Type.Caption, LunetTokens.Color.TextTertiary));
        panel.Children.Add(StudioKit.Property("Posição", Axes("Position", [item.Position.X, item.Position.Y, item.Position.Z],
            v => _editor.Change(item with { Position = new Vector3(v[0], v[1], v[2]) }))));
        var euler = ToEulerDegrees(item.Rotation);
        panel.Children.Add(StudioKit.Property("Rotação °", Axes("Rotation", [euler.X, euler.Y, euler.Z],
            v => _editor.Change(item with { Rotation = FromEulerDegrees(new Vector3(v[0], v[1], v[2])) }))));
        panel.Children.Add(StudioKit.Property("Escala", Axes("Scale", [item.Scale.X, item.Scale.Y, item.Scale.Z],
            v => _editor.Change(item with { Scale = new Vector3(v[0], v[1], v[2]) }))));
        if (item.Kind == CompositionResource.Sprite)
        {
            panel.Children.Add(StudioKit.Property("Tamanho", Axes("Size", [item.Size.X, item.Size.Y],
                v => _editor.Change(item with { Size = new Vector2(v[0], v[1]) }))));
            var faces = new WrapPanel();
            foreach (var (mode, label) in new (BillboardMode?, string)[] { (null, "Fixo"), (BillboardMode.Spherical, "Olha a câmera"), (BillboardMode.Cylindrical, "Gira em Y") })
            {
                var m = mode;
                var b = LunetUi.Button(label, item.Billboard == mode ? ButtonKind.Primary : ButtonKind.Ghost, null,
                    () => Change(() => { _editor.Change(item with { Billboard = m }); return item.Id; }));
                b.MinHeight = 40; b.Margin = new Thickness(0, 0, 4, 4);
                faces.Children.Add(b);
            }
            panel.Children.Add(StudioKit.Property("Orientação", faces));
        }
        var hidden = new ToggleSwitch { IsChecked = !item.Hidden, OnContent = "Visível", OffContent = "Oculto", Name = "CompositionVisible" };
        hidden.IsCheckedChanged += (_, _) => Change(() => { _editor.Change(item with { Hidden = hidden.IsChecked != true }); return item.Id; });
        panel.Children.Add(StudioKit.Property("No jogo", hidden));

        // Advanced, on demand: pivot and alpha cut-off.
        var advanced = new Expander { Header = "Avançado", Name = "CompositionAdvanced" };
        var more = new StackPanel { Spacing = 2 };
        more.Children.Add(StudioKit.Property("Pivô", Axes("Pivot", [item.Pivot.X, item.Pivot.Y, item.Pivot.Z],
            v => _editor.Change(item with { Pivot = new Vector3(v[0], v[1], v[2]) }))));
        var cutoff = new TextBox { Text = item.AlphaCutoff?.ToString("0.###", CultureInfo.InvariantCulture) ?? "", PlaceholderText = "sem recorte", Name = "CompositionCutoff" };
        Commit(cutoff, () => _editor.Change(item with { AlphaCutoff = string.IsNullOrWhiteSpace(cutoff.Text) ? null : Number(cutoff.Text) }));
        more.Children.Add(StudioKit.Property("Recorte alfa", cutoff));
        var groups = new ComboBox { Name = "CompositionParent" };
        var options = new List<(string? Id, string Label)> { (null, "Raiz") };
        options.AddRange(_editor.Items.Where(c => c.Kind == CompositionResource.Group && c.Id != item.Id).Select(c => ((string?)c.Id, c.ToString())));
        groups.ItemsSource = options.Select(o => o.Label).ToArray();
        groups.SelectedIndex = Math.Max(0, options.FindIndex(o => o.Id == item.Parent));
        groups.SelectionChanged += (_, _) =>
        {
            if (groups.SelectedIndex < 0) return;
            var parent = options[groups.SelectedIndex].Id;
            if (parent != item.Parent) Change(() => { _editor.Change(item with { Parent = parent }); return item.Id; });
        };
        more.Children.Add(StudioKit.Property("Grupo", groups));
        advanced.Content = more;
        panel.Children.Add(advanced);
        return panel;
    }

    /// <summary>One small field per axis; a value is applied when the field loses focus or Enter is pressed.</summary>
    private Control Axes(string name, float[] values, Action<float[]> apply)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        var boxes = new TextBox[values.Length];
        string[] axes = ["X", "Y", "Z"];
        for (int i = 0; i < values.Length; i++)
        {
            var box = new TextBox
            {
                Text = values[i].ToString("0.###", CultureInfo.InvariantCulture), Width = 76, Name = $"Composition{name}{axes[i]}",
                InnerLeftContent = LunetUi.Text(axes[i], LunetTokens.Type.Caption, LunetTokens.Color.TextTertiary),
            };
            AutomationProperties.SetName(box, $"{name} {axes[i]}");
            boxes[i] = box;
            row.Children.Add(box);
        }
        foreach (var box in boxes)
            Commit(box, () => apply(boxes.Select(b => Number(b.Text)).ToArray()));
        return row;
    }

    private void Commit(TextBox box, Action apply)
    {
        string? original = box.Text;
        void Run()
        {
            if (box.Text == original) return;
            original = box.Text;
            Change(() => { apply(); return _selected; });
        }
        box.LostFocus += (_, _) => Run();
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Run(); } };
    }

    private static float Number(string? text) =>
        float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) || float.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out v)
            ? v : throw new FormatException($"\"{text}\" não é um número.");

    private Control Hierarchy()
    {
        var list = new StackPanel();
        var items = _editor.Items;
        void Add(string? parent, int depth)
        {
            foreach (var item in items.Where(i => i.Parent == parent))
            {
                var id = item.Id;
                var line = new DockPanel { Margin = new Thickness(depth * 16, 0, 0, 0) };
                var order = new StackPanel { Orientation = Orientation.Horizontal };
                order.Children.Add(LunetUi.IconButton(LunetIcons.ChevronDown, "Desenhar antes " + item, () => Change(() => { _editor.Move(id, 1); return id; }), LunetTokens.Color.TextTertiary));
                DockPanel.SetDock(order, Dock.Right);
                line.Children.Add(order);
                var row = LunetUi.Row(item.ToString() + (item.Hidden ? " (oculto)" : ""), KindName(item.Kind), null, null, () => Select(id));
                row.Name = "CompositionNode-" + id;
                if (id == _selected) row.Background = LunetTokens.Brush(LunetTokens.Color.PrimarySoft);
                line.Children.Add(row);
                list.Children.Add(line);
                if (item.Kind == CompositionResource.Group) Add(id, depth + 1);
            }
        }
        Add(null, 0);
        if (items.Count == 0)
            list.Children.Add(LunetUi.Text("Vazia. Use Sprite, Malha, Mapa ou Grupo na barra.", LunetTokens.Type.Label, LunetTokens.Color.TextSecondary));
        return list;
    }

    private Control CameraPage()
    {
        var panel = new StackPanel { Spacing = 2 };
        var camera = _editor.Cameras.FirstOrDefault(c => c.Id == _camera);
        if (camera is null) { panel.Children.Add(LunetUi.Text("Sem câmera.", LunetTokens.Type.Label, LunetTokens.Color.TextSecondary)); return panel; }
        panel.Children.Add(LunetUi.Text(camera.Id, LunetTokens.Type.Title, weight: FontWeight.SemiBold));
        panel.Children.Add(StudioKit.Property("Olho", Axes("Eye", [camera.Eye.X, camera.Eye.Y, camera.Eye.Z],
            v => _editor.SetCamera(camera with { Eye = new Vector3(v[0], v[1], v[2]) }))));
        panel.Children.Add(StudioKit.Property("Alvo", Axes("Target", [camera.Target.X, camera.Target.Y, camera.Target.Z],
            v => _editor.SetCamera(camera with { Target = new Vector3(v[0], v[1], v[2]) }))));
        var projection = new WrapPanel();
        foreach (var (ortho, label) in new[] { (false, "Perspectiva"), (true, "Ortográfica") })
        {
            bool o = ortho;
            var b = LunetUi.Button(label, (camera.OrthographicHeight is not null) == ortho ? ButtonKind.Primary : ButtonKind.Ghost, null,
                () => Change(() => { _editor.SetCamera(camera with { OrthographicHeight = o ? camera.OrthographicHeight ?? 6 : null }); return _selected; }));
            b.MinHeight = 40; b.Margin = new Thickness(0, 0, 4, 4);
            b.Name = "CompositionProjection-" + label;
            projection.Children.Add(b);
        }
        panel.Children.Add(StudioKit.Property("Projeção", projection));
        return panel;
    }

    private Control ScenePage()
    {
        var panel = new StackPanel();
        var color = new TextBox { PlaceholderText = "R G B A (0–255)", Name = "CompositionBackground" };
        Commit(color, () =>
        {
            var parts = (color.Text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(p => (int)Number(p)).ToArray();
            if (parts.Length != 4) throw new FormatException("Informe quatro números de 0 a 255.");
            _editor.SetBackground(parts[0], parts[1], parts[2], parts[3]);
        });
        panel.Children.Add(StudioKit.Property("Fundo", color));
        return panel;
    }

    private static string KindName(CompositionResource kind) => kind switch
    {
        CompositionResource.Group => "Grupo", CompositionResource.Mesh => "Malha", CompositionResource.TileMap => "Mapa", _ => "Sprite",
    };

    private static Vector3 ToEulerDegrees(Quaternion q)
    {
        // Yaw (Y), pitch (X), roll (Z), the order of Quaternion.CreateFromYawPitchRoll.
        q = Quaternion.Normalize(q);
        float sinp = 2 * (q.W * q.X - q.Y * q.Z);
        float pitch = MathF.Abs(sinp) >= 1 ? MathF.CopySign(MathF.PI / 2, sinp) : MathF.Asin(sinp);
        float yaw = MathF.Atan2(2 * (q.W * q.Y + q.X * q.Z), 1 - 2 * (q.X * q.X + q.Y * q.Y));
        float roll = MathF.Atan2(2 * (q.W * q.Z + q.X * q.Y), 1 - 2 * (q.X * q.X + q.Z * q.Z));
        const float d = 180f / MathF.PI;
        return new Vector3(pitch * d, yaw * d, roll * d);
    }

    private static Quaternion FromEulerDegrees(Vector3 degrees)
    {
        const float r = MathF.PI / 180f;
        return Quaternion.CreateFromYawPitchRoll(degrees.Y * r, degrees.X * r, degrees.Z * r);
    }

    // ---------- viewport input ----------

    private Camera3D? ViewCamera()
    {
        if (_camera is null || _overlay.Bounds.Width <= 0 || _overlay.Bounds.Height <= 0) return null;
        try { return _editor.CameraFor(_camera, (float)(_overlay.Bounds.Width / _overlay.Bounds.Height)); }
        catch (Exception e) when (e is KeyNotFoundException or ArgumentException) { return null; }
    }

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        var at = e.GetPosition(_overlay);
        var hit = _overlay.Pick(at);
        Select(hit);
        if (hit is not null && _editor.Items.FirstOrDefault(i => i.Id == hit) is { } item && item.Kind != CompositionResource.Group)
        {
            _drag = (at, _editor.World(hit).Translation, hit);
            _dragDelta = default;
            e.Pointer.Capture(_overlay);
        }
        e.Handled = true;
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (_drag is not { } drag || ViewCamera() is not { } camera) return;
        var a = OnPlane(camera, drag.Start, drag.Origin.Z);
        var b = OnPlane(camera, e.GetPosition(_overlay), drag.Origin.Z);
        if (a is { } from && b is { } to) { _dragDelta = to - from; _overlay.InvalidateVisual(); }
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_drag is not { } drag) return;
        // Read the move before releasing the capture: releasing raises CaptureLost at once, which clears the drag.
        var delta = _dragDelta;
        _drag = null;
        _dragDelta = default;
        e.Pointer.Capture(null);
        if (ViewCamera() is not { } camera) return;
        // A tap only selects; a drag commits one undoable move (expressed in the parent's space).
        var a = camera.Project(drag.Origin, ViewportOf());
        var b = camera.Project(drag.Origin + delta, ViewportOf());
        if (Vector2.Distance(new(a.X, a.Y), new(b.X, b.Y)) < 4) { _overlay.InvalidateVisual(); return; }
        Change(() =>
        {
            var item = _editor.Items.First(i => i.Id == drag.Id);
            var parent = item.Parent is { } id ? _editor.World(id) : Matrix4x4.Identity;
            if (!Matrix4x4.Invert(parent, out Matrix4x4 inverse)) throw new InvalidOperationException("O grupo pai tem escala singular.");
            _editor.Change(item with { Position = item.Position + Vector3.TransformNormal(delta, inverse) });
            return item.Id;
        });
    }

    private Viewport ViewportOf() => new(0, 0, (int)Math.Max(1, _overlay.Bounds.Width), (int)Math.Max(1, _overlay.Bounds.Height));

    private Vector3? OnPlane(Camera3D camera, Point p, float z)
    {
        var ray = camera.PickingRay(new Vector2((float)p.X, (float)p.Y), ViewportOf());
        if (Math.Abs(ray.Direction.Z) < 1e-5f) return null; // the camera is edge-on to the plane: no move rather than a jump
        return ray.Origin + ray.Direction * ((z - ray.Origin.Z) / ray.Direction.Z);
    }

    // ---------- Vulkan preview (unchanged pipeline) ----------

    private void ExportFrame()
    {
        if (_lastFrame is not { } frame) { _notice.Text = "Sem prévia Vulkan neste ambiente: não há imagem renderizada para salvar."; return; }
        try
        {
            string stem = _path[..^ProjectAssetCatalog.CompositionExtension.Length];
            string path = stem + ".png";
            for (int n = 2; _storage.Exists(path); n++) path = $"{stem}-{n}.png";
            _storage.WriteBytes(path, PngEncoder.Rgba(frame.Image.Width, frame.Image.Height, frame.Image.Rgba));
            _notice.Text = "Imagem salva em " + path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { _notice.Text = ex.Message; }
    }

    private async Task Preview()
    {
        if (_camera is not { } cameraId) return;
        _pending?.Cancel();
        using var current = new CancellationTokenSource();
        _pending = current;
        var token = current.Token;
        string source = _editor.Source;
        Task previous = _work;
        int width = Math.Clamp((int)_overlay.Bounds.Width, 128, 1000);
        int height = Math.Clamp((int)_overlay.Bounds.Height, 112, 1000);
        var work = Task.Run(async () =>
        {
            try { await previous.ConfigureAwait(false); }
            catch (Exception) when (previous.IsFaulted || previous.IsCanceled) { }
            return CompositionEditor.Render(source, cameraId, _storage.Exists, _storage.ReadBytes, width, height, token);
        });
        _work = work;
        try
        {
            var frame = await work.WaitAsync(token);
            if (_closed || _pending != current) return;
            Present(frame);
            Refresh();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException or
            NotSupportedException or InvalidDataException or KeyNotFoundException or DllNotFoundException or EntryPointNotFoundException or UnauthorizedAccessException)
        {
            if (_closed || _pending != current) return;
            _lastFrame = null;
            _image.Source = null;
            // Without Vulkan the overlay is the working view; say it once, in one line.
            if (ex is not (DllNotFoundException or EntryPointNotFoundException)) _notice.Text = ex.Message.Split('\n', 2)[0];
            Refresh();
        }
        finally { if (_pending == current) _pending = null; }
    }

    private unsafe void Present(CompositionFrame frame)
    {
        var pixels = frame.Image;
        _lastFrame = frame;
        if (_bitmap is null || _bitmap.PixelSize != new PixelSize(pixels.Width, pixels.Height))
        {
            _bitmap?.Dispose();
            _bitmap = new WriteableBitmap(new PixelSize(pixels.Width, pixels.Height), new Avalonia.Vector(96, 96),
                PixelFormat.Rgba8888, AlphaFormat.Unpremul);
        }
        using (var target = _bitmap.Lock())
        {
            Span<byte> rows = new((void*)target.Address, target.RowBytes * pixels.Height);
            for (int y = 0; y < pixels.Height; y++)
                pixels.Rgba.AsSpan(y * pixels.Width * 4, pixels.Width * 4).CopyTo(rows[(y * target.RowBytes)..]);
        }
        _image.Source = _bitmap;
        _image.InvalidateVisual();
    }

    private void Release()
    {
        _closed = true;
        _pending?.Cancel();
        _image.Source = null;
        _bitmap?.Dispose();
        _bitmap = null;
        _lastFrame = null;
    }

    /// <summary>
    /// The editing layer: each instance projected by the composition's camera (sprites as their quad, meshes and maps
    /// as markers, groups as rings), the ground grid, the selection and the live drag.
    /// </summary>
    private sealed class SceneOverlay(CompositionStudioView owner) : Control
    {
        private readonly Pen _grid = new(LunetTokens.Brush(LunetTokens.Color.Hairline), 1);
        private readonly Pen _outline = new(LunetTokens.Brush(LunetTokens.Color.Info), 1.5);
        private readonly Pen _selected = new(LunetTokens.Brush(LunetTokens.Color.Primary), 2.5);
        private readonly Pen _group = new(LunetTokens.Brush(LunetTokens.Ink.I9), 1.5, DashStyle.Dash);
        private readonly IBrush _fill = LunetTokens.Brush("#226E56F8");

        public override void Render(DrawingContext context)
        {
            context.FillRectangle(LunetTokens.Brush("#00000001"), new Rect(Bounds.Size)); // hit-testable everywhere
            if (owner.ViewCamera() is not { } camera) return;
            var viewport = owner.ViewportOf();
            Point? P(Vector3 w)
            {
                var s = camera.Project(w, viewport);
                return s.Z is < 0 or > 1 || !float.IsFinite(s.X) ? null : new Point(s.X, s.Y);
            }
            // Ground grid on y = 0 (only what is in front of the camera), so depth and direction read without a render.
            var eye = Matrix4x4.Invert(camera.View, out var inverseView) ? inverseView.Translation : Vector3.Zero;
            float near = MathF.Min(10, eye.Z - 0.5f);
            for (int i = -10; i <= 10; i++)
            {
                if (P(new(i, 0, -10)) is { } a1 && P(new(i, 0, near)) is { } b1) context.DrawLine(_grid, a1, b1);
                if (i <= near && P(new(-10, 0, i)) is { } a2 && P(new(10, 0, i)) is { } b2) context.DrawLine(_grid, a2, b2);
            }
            // Far first: what is nearer covers what is behind, as in the game.
            var ordered = owner._editor.Items.OrderBy(item => Vector3.Transform(owner._editor.World(item.Id).Translation, camera.View).Z).ToArray();
            bool schematic = owner._lastFrame is null;
            foreach (var item in ordered)
            {
                if (item.Hidden) continue;
                bool selected = item.Id == owner._selected;
                var offset = owner._drag is { } d && d.Id == item.Id ? owner._dragDelta : Vector3.Zero;
                var world = owner._editor.World(item.Id) * Matrix4x4.CreateTranslation(offset);
                var shape = Outline(item, world, P);
                // Without the Vulkan render, the sprite's own image fills its projected quad: the scene is recognisable.
                if (schematic && item.Kind == CompositionResource.Sprite && shape is { Length: 4 } && item.Resource is { } resource && Bitmap(resource) is { } bitmap)
                {
                    double minX = shape.Min(p => p.X), maxX = shape.Max(p => p.X), minY = shape.Min(p => p.Y), maxY = shape.Max(p => p.Y);
                    using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
                        context.DrawImage(bitmap, new Rect(minX, minY, maxX - minX, maxY - minY));
                }
                if (shape is { Length: > 2 })
                {
                    var geometry = new StreamGeometry();
                    using (var g = geometry.Open())
                    {
                        g.BeginFigure(shape[0], true);
                        foreach (var p in shape.Skip(1)) g.LineTo(p);
                        g.EndFigure(true);
                    }
                    context.DrawGeometry(selected ? _fill : null, selected ? _selected : item.Kind == CompositionResource.Group ? _group : _outline, geometry);
                }
                if (selected && Anchor(item.Id) is { } at)
                {
                    var label = new FormattedText(item.ToString(), CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                        new Typeface(LunetTokens.UiFont), LunetTokens.Type.Caption, LunetTokens.Brush(LunetTokens.Color.TextPrimary));
                    var box = new Rect(at.X + 10, at.Y - 26, label.Width + 12, label.Height + 6);
                    context.FillRectangle(LunetTokens.Brush(LunetTokens.Color.Primary), box, 6);
                    context.DrawText(label, new Point(box.X + 6, box.Y + 3));
                }
            }
        }

        private readonly Dictionary<string, Bitmap?> _bitmaps = new(StringComparer.Ordinal);

        private Bitmap? Bitmap(string resource)
        {
            if (_bitmaps.TryGetValue(resource, out var cached)) return cached;
            Bitmap? bitmap = null;
            try
            {
                if (owner._storage.Exists("Content/" + resource))
                {
                    using var stream = new MemoryStream(owner._storage.ReadBytes("Content/" + resource, 8 * 1024 * 1024), writable: false);
                    bitmap = new Bitmap(stream);
                }
            }
            catch (Exception e) when (e is IOException or ArgumentException or InvalidDataException or NotSupportedException) { }
            return _bitmaps[resource] = bitmap;
        }

        private static Point[]? Outline(CompositionItem item, Matrix4x4 world, Func<Vector3, Point?> project)
        {
            Vector3[] local = item.Kind switch
            {
                CompositionResource.Sprite => Quad(item.Size.X / 2, item.Size.Y / 2),
                CompositionResource.Group => Ring(0.35f),
                _ => Quad(0.3f, 0.3f),
            };
            var points = local.Select(v => project(Vector3.Transform(v, world))).ToArray();
            return points.Any(p => p is null) ? null : points.Select(p => p!.Value).ToArray();
        }

        private static Vector3[] Quad(float hx, float hy) => [new(-hx, -hy, 0), new(hx, -hy, 0), new(hx, hy, 0), new(-hx, hy, 0)];
        private static Vector3[] Ring(float r) => Enumerable.Range(0, 16).Select(i => new Vector3(MathF.Cos(i * MathF.Tau / 16) * r, MathF.Sin(i * MathF.Tau / 16) * r, 0)).ToArray();

        public Point? Anchor(string id)
        {
            if (owner.ViewCamera() is not { } camera) return null;
            var s = camera.Project(owner._editor.World(id).Translation, owner.ViewportOf());
            return float.IsFinite(s.X) ? new Point(s.X, s.Y) : null;
        }

        /// <summary>The instance under a point: inside its projected outline, or the nearest marker within a finger.</summary>
        public string? Pick(Point at)
        {
            if (owner.ViewCamera() is not { } camera) return null;
            var viewport = owner.ViewportOf();
            Point? P(Vector3 w) { var s = camera.Project(w, viewport); return s.Z is < 0 or > 1 ? null : new Point(s.X, s.Y); }
            string? inside = null, nearest = null;
            double best = 28;
            foreach (var item in owner._editor.Items)
            {
                if (item.Hidden) continue;
                var world = owner._editor.World(item.Id);
                if (Outline(item, world, P) is { Length: > 2 } shape && Contains(shape, at)) inside = item.Id;
                if (Anchor(item.Id) is { } a && Math.Abs(a.X - at.X) + Math.Abs(a.Y - at.Y) is var distance && distance < best) { best = distance; nearest = item.Id; }
            }
            return inside ?? nearest;
        }

        private static bool Contains(Point[] polygon, Point p)
        {
            bool inside = false;
            for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
                if ((polygon[i].Y > p.Y) != (polygon[j].Y > p.Y) &&
                    p.X < (polygon[j].X - polygon[i].X) * (p.Y - polygon[i].Y) / (polygon[j].Y - polygon[i].Y) + polygon[i].X)
                    inside = !inside;
            return inside;
        }
    }
}
