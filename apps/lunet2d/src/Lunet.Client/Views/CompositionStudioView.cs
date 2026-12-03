using System.Globalization;
using System.Numerics;
using Avalonia;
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

public sealed class CompositionStudioView : UserControl
{
    private readonly StudioAssetWorkspace _storage;
    private readonly string _path;
    private readonly Action _close;
    private readonly CompositionEditor _editor;
    private readonly string? _unreadable;
    private readonly ComboBox _objects = new() { PlaceholderText = "Instância" };
    private readonly ComboBox _parent = new() { PlaceholderText = "Grupo pai" };
    private readonly ComboBox _camera = new() { PlaceholderText = "Câmera da prévia" };
    private readonly ComboBox _assets = new() { PlaceholderText = "Recurso Content" };
    private readonly ComboBox _billboard = new() { ItemsSource = new[] { "Plano fixo", "Esférico", "Cilíndrico" }, SelectedIndex = 0 };
    private readonly TextBox _name = Field("Nome");
    private readonly TextBox _position = Field("Posição X Y Z");
    private readonly TextBox _scale = Field("Escala X Y Z");
    private readonly TextBox _rotation = Field("Quaternion X Y Z W");
    private readonly TextBox _pivot = Field("Pivô X Y Z");
    private readonly TextBox _size = Field("Tamanho X Y");
    private readonly TextBox _alphaCutoff = Field("Recorte alfa (opcional)");
    private readonly TextBox _cameraId = Field("ID da câmera");
    private readonly TextBox _eye = Field("Olho X Y Z");
    private readonly TextBox _aim = Field("Alvo X Y Z");
    private readonly TextBox _orthographic = Field("Altura ortográfica (opcional)");
    private readonly CheckBox _hidden = new() { Content = "Oculto" };
    private readonly Image _image = new() { Stretch = Stretch.Uniform, MinHeight = 112, MaxHeight = 340 };
    private readonly TextBlock _notice = LunetUi.Secondary("");
    private string? _saved;
    private bool _changing, _closed;
    private CompositionFrame? _lastFrame;
    private WriteableBitmap? _bitmap;
    private CancellationTokenSource? _pending;
    private Task _work = Task.CompletedTask;
    private (long Pointer, Point Point)? _drag;

    private sealed record GroupOption(string? Id, string Label) { public override string ToString() => Label; }
    private sealed record AssetOption(CompositionResource Kind, string ContentPath)
    {
        public override string ToString() => ContentPath;
    }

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
        _assets.ItemsSource = storage.ListFiles().Where(file => file.StartsWith("Content/", StringComparison.Ordinal))
            .Select(file => Asset(file[8..])).OfType<AssetOption>().ToArray();
        var root = new DockPanel();
        var header = LunetUi.StudioHeader("Composição", path, () => Close(), ActionButton("Salvar", () => Save()));
        Add(root, header, Dock.Top);
        var previewActions = Row(LunetUi.Labeled("Câmera", _camera), ActionButton("Prévia", () => _ = Preview()), ActionButton("Salvar PNG", ExportFrame));
        Add(root, previewActions, Dock.Top);
        Add(root, _image, Dock.Top);
        _notice.TextWrapping = TextWrapping.Wrap;
        Add(root, _notice, Dock.Bottom);
        root.SizeChanged += (_, change) => _image.Height = Math.Clamp(change.NewSize.Height * 0.30, 112, 340);
        // The camera's view on opening, not an empty black box (edits already refresh it).
        AttachedToVisualTree += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (!_closed && _unreadable is null && _image.Source is null) _ = Preview(); },
            Avalonia.Threading.DispatcherPriority.Background);

        var sections = new StackPanel { Spacing = LunetTokens.Space.Xs, Margin = new Thickness(LunetTokens.Space.S) };
        sections.Children.Add(Row(LunetUi.Labeled("Recurso", _assets), ActionButton("Instanciar", () => Change(() =>
        {
            if (_assets.SelectedItem is not AssetOption asset) throw new InvalidOperationException("Selecione um recurso.");
            var node = _objects.SelectedItem as CompositionItem;
            return _editor.Add(asset.Kind, asset.ContentPath, node?.Kind == CompositionResource.Group ? node.Id : null);
        })), ActionButton("Adicionar grupo", () => Change(() => _editor.Add(CompositionResource.Group, null)))));
        sections.Children.Add(Row(LunetUi.Labeled("Instância", _objects), ActionButton("Duplicar", () => Change(() => _editor.Duplicate(Selected().Id))),
            ActionButton("Remover", () => Change(() => { _editor.Remove(Selected().Id); return null; }))));
        sections.Children.Add(Row(ActionButton("Mover antes", () => Move(-1)), ActionButton("Mover depois", () => Move(1)),
            ActionButton("Desfazer", () => Change(() => { _editor.Undo(); return null; })),
            ActionButton("Refazer", () => Change(() => { _editor.Redo(); return null; }))));
        sections.Children.Add(Row(_name, LunetUi.Labeled("Grupo pai", _parent), _hidden, LunetUi.Labeled("Orientação", _billboard)));
        sections.Children.Add(Row(_position, _scale, _rotation, _pivot, _size, _alphaCutoff, ActionButton("Aplicar instância", Apply)));
        sections.Children.Add(Row(_cameraId, _eye, _aim, _orthographic, ActionButton("Aplicar câmera", ApplyCamera)));
        var color = Field("Fundo R G B A (0–255)");
        sections.Children.Add(Row(color, ActionButton("Aplicar fundo", () => Change(() =>
        {
            int[] rgba = Read(color, 4).Select(value => checked((int)value)).ToArray();
            _editor.SetBackground(rgba[0], rgba[1], rgba[2], rgba[3]);
            return null;
        }))));
        root.Children.Add(new ScrollViewer { Content = sections });
        Content = new Border { Child = root, Padding = new Thickness(LunetTokens.Space.M, 0) };
        if (_unreadable is not null)
        {
            sections.IsEnabled = false; previewActions.IsEnabled = false;
            _notice.Text = "Esta composição não pôde ser aberta: " + _unreadable + " O arquivo foi preservado sem mudanças.";
        }

        _objects.SelectionChanged += (_, _) => { if (!_changing) ShowObject(); };
        _camera.SelectionChanged += (_, _) => { if (!_changing) ShowCamera(); };
        _image.PointerPressed += (_, e) =>
        {
            if (_objects.SelectedItem is not CompositionItem || _lastFrame is null) return;
            _drag = (e.Pointer.Id, e.GetPosition(_image));
            e.Pointer.Capture(_image);
            e.Handled = true;
        };
        _image.PointerCaptureLost += (_, _) => _drag = null;
        _image.PointerReleased += (_, e) =>
        {
            if (_drag is not { } drag || drag.Pointer != e.Pointer.Id) return;
            _drag = null;
            e.Pointer.Capture(null);
            var end = e.GetPosition(_image);
            if (Math.Abs(end.X - drag.Point.X) + Math.Abs(end.Y - drag.Point.Y) >= 5) Drag(drag.Point, end);
            e.Handled = true;
        };
        DetachedFromVisualTree += (_, _) => Release();
        Rebuild();
    }

    private void Drag(Point start, Point end)
    {
        if (_lastFrame is not { } frame) return;
        Change(() =>
        {
            var item = Selected();
            var world = _editor.World(item.Id);
            float z = world.Translation.Z;
            Vector3 a = OnPlane(start), b = OnPlane(end);
            var parent = item.Parent is { } id ? _editor.World(id) : Matrix4x4.Identity;
            if (!Matrix4x4.Invert(parent, out Matrix4x4 inverse))
                throw new InvalidOperationException("O grupo pai tem escala singular.");
            Vector3 newPosition = item.Position + Vector3.TransformNormal(b - a, inverse);
            _editor.Change(item with { Position = newPosition });
            return item.Id;

            Vector3 OnPlane(Point p)
            {
                double scale = Math.Min(_image.Bounds.Width / frame.Image.Width, _image.Bounds.Height / frame.Image.Height);
                if (scale <= 0) throw new InvalidOperationException("A prévia está fora da tela.");
                var pixel = new Vector2((float)((p.X - (_image.Bounds.Width - frame.Image.Width * scale) / 2) / scale),
                    (float)((p.Y - (_image.Bounds.Height - frame.Image.Height * scale) / 2) / scale));
                var ray = frame.Camera.PickingRay(pixel, new Viewport(0, 0, frame.Image.Width, frame.Image.Height));
                if (Math.Abs(ray.Direction.Z) < 1e-5f) throw new InvalidOperationException("A câmera está paralela ao plano XY.");
                return ray.Origin + ray.Direction * ((z - ray.Origin.Z) / ray.Direction.Z);
            }
        });
    }

    public static string NewPath(StudioAssetWorkspace storage)
    {
        int n = 1;
        while (storage.Exists($"Content/Compositions/composição-{n}{ProjectAssetCatalog.CompositionExtension}")) n++;
        return $"Content/Compositions/composição-{n}{ProjectAssetCatalog.CompositionExtension}";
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
            if (_unreadable is not null || _saved == _editor.Source) return true; // never overwrite what was not read
            string? current = _storage.Exists(_path) ? _storage.ReadText(_path) : null;
            if (current != _saved) throw new IOException("O arquivo mudou desde que foi aberto.");
            _storage.WriteText(_path, _editor.Source);
            _saved = _editor.Source;
            _notice.Text = "Composição salva.";
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _notice.Text = ex.Message;
            return false;
        }
    }

    private void ExportFrame()
    {
        if (_lastFrame is not { } frame) { _notice.Text = "Renderize a câmera antes de salvar a imagem."; return; }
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

    private void Move(int step) => Change(() =>
    {
        var node = Selected();
        _editor.Move(node.Id, step);
        return node.Id;
    });

    private void Apply() => Change(() =>
    {
        var item = Selected();
        var rotation = Read(_rotation, 4);
        var size = Read(_size, 2);
        _editor.Change(item with
        {
            Name = _name.Text ?? "", Parent = (_parent.SelectedItem as GroupOption)?.Id,
            Position = Vector(_position), Scale = Vector(_scale), Pivot = Vector(_pivot),
            Rotation = new Quaternion(rotation[0], rotation[1], rotation[2], rotation[3]), Size = new Vector2(size[0], size[1]),
            Hidden = _hidden.IsChecked == true,
            Billboard = _billboard.SelectedIndex > 0 ? (BillboardMode)(_billboard.SelectedIndex - 1) : null,
            AlphaCutoff = string.IsNullOrWhiteSpace(_alphaCutoff.Text) ? null : Read(_alphaCutoff, 1)[0]
        });
        return item.Id;
    });

    private void ApplyCamera() => Change(() =>
    {
        _editor.SetCamera(new CameraItem(_cameraId.Text ?? "", Vector(_eye), Vector(_aim),
            string.IsNullOrWhiteSpace(_orthographic.Text) ? null : Read(_orthographic, 1)[0]));
        return null;
    }, _cameraId.Text);

    private void Change(Func<string?> edit, string? cameraId = null)
    {
        try
        {
            string? selected = edit();
            Rebuild(selected, cameraId);
            _notice.Text = "";
            _ = Preview();
        }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or ArgumentException or FormatException or OverflowException)
        { _notice.Text = ex.Message; }
    }

    private void Rebuild(string? id = null, string? cameraId = null)
    {
        _changing = true;
        id ??= (_objects.SelectedItem as CompositionItem)?.Id;
        cameraId ??= (_camera.SelectedItem as CameraItem)?.Id;
        var items = _editor.Items;
        _objects.ItemsSource = items;
        _objects.SelectedItem = items.FirstOrDefault(item => item.Id == id) ?? items.FirstOrDefault();
        var cameras = _editor.Cameras;
        _camera.ItemsSource = cameras;
        _camera.SelectedItem = cameras.FirstOrDefault(item => item.Id == cameraId) ?? cameras.FirstOrDefault();
        ShowObject();
        ShowCamera();
        _changing = false;
    }

    private void ShowObject()
    {
        if (_objects.SelectedItem is not CompositionItem item) return;
        _name.Text = item.Name;
        _position.Text = Display(item.Position.X, item.Position.Y, item.Position.Z);
        _scale.Text = Display(item.Scale.X, item.Scale.Y, item.Scale.Z);
        _pivot.Text = Display(item.Pivot.X, item.Pivot.Y, item.Pivot.Z);
        _rotation.Text = Display(item.Rotation.X, item.Rotation.Y, item.Rotation.Z, item.Rotation.W);
        _size.Text = Display(item.Size.X, item.Size.Y);
        _hidden.IsChecked = item.Hidden;
        _billboard.SelectedIndex = item.Billboard.HasValue ? (int)item.Billboard.Value + 1 : 0;
        _alphaCutoff.Text = item.AlphaCutoff is float cutoff ? Display(cutoff) : "";
        var groups = new[] { new GroupOption(null, "Raiz") }.Concat(_editor.Items
            .Where(candidate => candidate.Kind == CompositionResource.Group && candidate.Id != item.Id)
            .Select(candidate => new GroupOption(candidate.Id, candidate.ToString()))).ToArray();
        _parent.ItemsSource = groups;
        _parent.SelectedItem = groups.FirstOrDefault(candidate => candidate.Id == item.Parent) ?? groups[0];
    }

    private void ShowCamera()
    {
        if (_camera.SelectedItem is not CameraItem camera) return;
        _cameraId.Text = camera.Id;
        _eye.Text = Display(camera.Eye.X, camera.Eye.Y, camera.Eye.Z);
        _aim.Text = Display(camera.Target.X, camera.Target.Y, camera.Target.Z);
        _orthographic.Text = camera.OrthographicHeight is float height ? Display(height) : "";
    }

    private async Task Preview()
    {
        if (_camera.SelectedItem is not CameraItem camera)
        {
            _notice.Text = "Adicione uma câmera para ver a composição.";
            return;
        }
        _pending?.Cancel();
        using var current = new CancellationTokenSource();
        _pending = current;
        var token = current.Token;
        string source = _editor.Source;
        Task previous = _work;
        _notice.Text = "Renderizando câmera…";
        int width = Math.Clamp((int)_image.Bounds.Width, 128, 1000);
        int height = Math.Clamp((int)_image.Bounds.Height, 112, 540);
        var work = Task.Run(async () =>
        {
            try { await previous.ConfigureAwait(false); }
            catch (Exception) when (previous.IsFaulted || previous.IsCanceled) { }
            return CompositionEditor.Render(source, camera.Id, _storage.Exists, _storage.ReadBytes, width, height, token);
        });
        _work = work;
        try
        {
            var frame = await work.WaitAsync(token);
            if (_closed || _pending != current) return;
            Present(frame);
            _notice.Text = "Câmera " + camera.Id + " renderizada em Vulkan.";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException or
            NotSupportedException or InvalidDataException or KeyNotFoundException or DllNotFoundException or EntryPointNotFoundException or UnauthorizedAccessException)
        {
            if (!_closed && _pending == current)
                _notice.Text = ex is DllNotFoundException or EntryPointNotFoundException
                    ? "Prévia Vulkan indisponível neste ambiente (biblioteca wgpu ausente). A composição continua editável e é salva normalmente."
                    : ex.Message.Split('\n', 2)[0];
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

    private CompositionItem Selected() => _objects.SelectedItem as CompositionItem ??
        throw new InvalidOperationException("Selecione uma instância.");
    private static TextBox Field(string placeholder) => new() { UseFloatingPlaceholder = true, MinHeight = 56, PlaceholderText = placeholder, MinWidth = 116 };
    private static Button ActionButton(string title, Action execute) => LunetUi.Button(title, ButtonKind.Ghost, null, execute);
    private static WrapPanel Row(params Control[] elements)
    {
        var row = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var element in elements) row.Children.Add(element);
        return row;
    }
    private static void Add(DockPanel panel, Control control, Dock dock) { DockPanel.SetDock(control, dock); panel.Children.Add(control); }

    private static float[] Read(TextBox field, int count)
    {
        var words = (field.Text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length != count) throw new FormatException($"Informe {count} números separados por espaços em {field.PlaceholderText}.");
        return words.Select(word => float.TryParse(word, NumberStyles.Float, CultureInfo.CurrentCulture, out float value) ?
            value : float.Parse(word, NumberStyles.Float, CultureInfo.InvariantCulture)).ToArray();
    }
    private static Vector3 Vector(TextBox field) { var v = Read(field, 3); return new Vector3(v[0], v[1], v[2]); }
    private static string Display(params float[] values) => string.Join(' ', values.Select(v => v.ToString("R", CultureInfo.InvariantCulture)));
    private static AssetOption? Asset(string relative)
    {
        if (relative.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) return new(CompositionResource.Sprite, relative);
        if (relative.EndsWith(".glb", StringComparison.OrdinalIgnoreCase)) return new(CompositionResource.Mesh, relative);
        if (relative.EndsWith(".tilemap.json", StringComparison.OrdinalIgnoreCase)) return new(CompositionResource.TileMap, relative);
        return null;
    }
}
