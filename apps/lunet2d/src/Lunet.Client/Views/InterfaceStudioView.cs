using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Lunet.Client.Ui;
using Lunet.Core;
using Lunet.Studio.Interface;

namespace Lunet.Client.Views;

/// <summary>
/// Interface Studio as a layout canvas (owner, 02/12): the screen the game will draw takes the view, rendered by the
/// Framework itself. Tap an element to select it, drag it to move (anchored in a panel) or to reorder (in a stack or
/// list), and add elements from icon tools. Properties and the hierarchy live in a collapsible sheet; "Testar" hands
/// the touch to the layout so buttons and sliders answer as in the game; the JSON is a mode, not half the screen.
/// </summary>
public sealed class InterfaceStudioView : UserControl, ISaveable
{
    private readonly StudioAssetWorkspace _storage;
    private readonly string _path;
    private readonly Action _close;
    private readonly CodeSurface _source = new();
    private readonly TextBlock _state = LunetUi.Text("", LunetTokens.Type.Caption, LunetTokens.Color.TextTertiary);
    private readonly TextBlock _notice = LunetUi.Secondary("");
    private readonly StudioSheet _sheet = new() { Name = "InterfaceSheet" };
    private readonly Image _screen = new() { Stretch = Stretch.Uniform };
    private readonly SelectionOverlay _overlay;
    private readonly ContentControl _work = new();
    private readonly Panel _canvas;
    private readonly Button _undoButton, _redoButton, _codeButton, _testButton, _safeButton;
    private readonly List<Button> _devices = [];
    private readonly List<string> _undo = [], _redo = [];
    private InterfacePreviewSession? _session;
    private WriteableBitmap? _bitmap;
    private string _text;
    private string? _saved;
    private string? _selected;
    private int _device;
    private bool _safe = true, _test, _code, _sourceDirty;
    private long? _active;

    public InterfaceStudioView(StudioAssetWorkspace storage, string path, Action close)
    {
        (_storage, _path, _close) = (storage, path, close);
        _saved = storage.Exists(path) ? storage.ReadText(path) : null;
        _text = _saved ?? InterfacePreviewSession.Initial;
        _source.Text = _text;
        _source.Editor.SyntaxHighlighting = CodeSurface.JsonHighlighting();
        AutomationProperties.SetName(_source.Editor.TextArea, "Fonte da interface");

        _undoButton = LunetUi.IconButton(LunetIcons.Undo, "Desfazer", Undo, LunetTokens.Color.TextSecondary);
        _redoButton = LunetUi.IconButton(LunetIcons.Redo, "Refazer", Redo, LunetTokens.Color.TextSecondary);
        _codeButton = LunetUi.IconButton(LunetIcons.Code, "Fonte JSON", () => ShowCode(!_code), LunetTokens.Color.TextSecondary);
        _codeButton.Name = "InterfaceSourceMode";
        var save = LunetUi.IconButton(LunetIcons.Check, "Salvar", () => Save(), LunetTokens.Color.TextSecondary);
        var top = StudioKit.TopBar("Interface", path, () => Close(), _state, _undoButton, _redoButton, _codeButton, save);

        _overlay = new SelectionOverlay(this) { Name = "InterfaceCanvas" };
        AutomationProperties.SetName(_overlay, "Tela da interface: toque para selecionar, arraste para mover");
        // Device, safe area and test mode float over the canvas, where their effect is seen.
        var bar = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (label, name) in new[] { ("9:16", "Telefone vertical"), ("16:9", "Telefone horizontal"), ("Ampla", "Tela ampla") })
        {
            int index = _devices.Count;
            var b = new Button
            {
                Content = LunetUi.Text(label, LunetTokens.Type.Caption, LunetTokens.Color.TextSecondary), MinWidth = 44, MinHeight = LunetTokens.MinTouch,
                Background = LunetTokens.Brush("#00000000"), BorderThickness = new Thickness(0), Padding = new Thickness(8, 0),
                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            };
            AutomationProperties.SetName(b, name);
            b.Click += (_, _) => { _device = index; Rebuild(); };
            _devices.Add(b);
            bar.Children.Add(b);
        }
        _safeButton = LunetUi.IconButton(LunetIcons.Fit, "Área segura", () => { _safe = !_safe; Rebuild(); });
        _safeButton.Name = "InterfaceSafeArea";
        _testButton = LunetUi.IconButton(LunetIcons.Touch, "Testar toques", () => SetTest(!_test));
        _testButton.Name = "InterfaceTest";
        var floating = StudioKit.Floating(bar, _safeButton, _testButton);
        SizeChanged += (_, e) => { foreach (var b in bar.Children.OfType<Button>()) b.MinWidth = e.NewSize.Width <= StudioToolStrip.CompactMaxWidth ? LunetTokens.MinTouch : 44; };
        floating.HorizontalAlignment = HorizontalAlignment.Right;
        floating.VerticalAlignment = VerticalAlignment.Top;
        _notice.Margin = new Thickness(LunetTokens.Space.M, LunetTokens.Space.S);
        _notice.VerticalAlignment = VerticalAlignment.Bottom;
        _notice.TextWrapping = TextWrapping.Wrap;
        _screen.Margin = new Thickness(LunetTokens.Space.M, 72, LunetTokens.Space.M, LunetTokens.Space.Xl);
        _canvas = new Panel { Children = { _screen, _overlay, floating, _notice }, Background = LunetTokens.Brush(LunetTokens.Color.BackgroundSubtle) };
        _work.Content = _canvas;

        var tools = StudioKit.Strip(
            StudioKit.Tool(LunetIcons.ElementLabel, "Rótulo", () => AddElement(InterfaceElement.Label), "InterfaceAddLabel"),
            StudioKit.Tool(LunetIcons.ElementButton, "Botão", () => AddElement(InterfaceElement.Button), "InterfaceAddButton"),
            StudioKit.Tool(LunetIcons.ElementSlider, "Controle", () => AddElement(InterfaceElement.Slider), "InterfaceAddSlider"),
            StudioKit.Tool(LunetIcons.ElementImage, "Imagem", () => AddElement(InterfaceElement.Image), "InterfaceAddImage"),
            StudioKit.Gap(),
            StudioKit.Tool(LunetIcons.ElementStack, "Pilha", () => AddElement(InterfaceElement.Stack), "InterfaceAddStack"),
            StudioKit.Tool(LunetIcons.ElementPanel, "Painel", () => AddElement(InterfaceElement.Panel), "InterfaceAddPanel"),
            StudioKit.Gap(),
            StudioKit.Tool(LunetIcons.ArrowUp, "Subir", () => Shift(-1), "InterfaceUp"),
            StudioKit.Tool(LunetIcons.ArrowDown, "Descer", () => Shift(1), "InterfaceDown"),
            StudioKit.Tool(LunetIcons.Trash, "Apagar", RemoveSelected, "InterfaceRemove"));

        _sheet.Add("Propriedades", Inspector);
        _sheet.Add("Hierarquia", Hierarchy);

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        var bottom = new StackPanel { Children = { tools, _sheet }, VerticalAlignment = VerticalAlignment.Bottom };
        // The canvas keeps its size when the sheet opens: the screen under the finger never jumps.
        var area = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        var spacer = new Border { Height = LunetTokens.MinTouch * 2 + 8 };
        Grid.SetRow(spacer, 1);
        area.Children.Add(_work);
        area.Children.Add(spacer);
        root.Children.Add(new Panel { Children = { area, bottom } });
        root.SizeChanged += (_, e) => _sheet.OpenHeight = Math.Clamp(e.NewSize.Height * 0.4, 200, 380);
        Content = root;
        Background = LunetTokens.Brush(LunetTokens.Color.Background);

        _source.TextChanged += () => { if (_code) { _sourceDirty = true; MarkState(); } };
        _overlay.PointerPressed += OnPressed;
        _overlay.PointerMoved += OnMoved;
        _overlay.PointerReleased += OnReleased;
        _overlay.PointerCaptureLost += (_, _) =>
        {
            _overlay.Drag = null;
            if (_active.HasValue) { _active = null; _session?.PointerAt(Vector2.Zero, false, false, false); }
            _overlay.InvalidateVisual();
        };
        AttachedToVisualTree += (_, _) => Rebuild();
        DetachedFromVisualTree += (_, _) => Release();
        MarkDevices();
        MarkState();
    }

    public static string NewPath(StudioAssetWorkspace storage)
    {
        int n = 1;
        while (storage.Exists($"Content/Interface/interface-{n}{ProjectAssetCatalog.InterfaceExtension}")) n++;
        return $"Content/Interface/interface-{n}{ProjectAssetCatalog.InterfaceExtension}";
    }

    public string Source => _text;
    public string? Selected => _selected;
    public string? LastEvent => _session?.LastEvent;

    /// <summary>The centre of an element on screen, in view coordinates (tests and accessibility).</summary>
    public Point? PointOf(string id)
    {
        if (_session is null || !_session.Ids.Contains(id)) return null;
        var r = _overlay.ToView(_session.SurfaceBounds(id));
        return _overlay.TranslatePoint(r.Center, this);
    }

    string ISaveable.DocumentPath => _path;
    bool ISaveable.IsDirty => _saved != _text || (_code && _sourceDirty);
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

    private bool Save()
    {
        try
        {
            if (_code && !ApplySource()) return false;
            if (_saved == _text) return true;
            if ((_storage.Exists(_path) ? _storage.ReadText(_path) : null) != _saved)
                throw new IOException("O layout mudou desde que foi aberto.");
            if (!Rebuild()) return false;
            _storage.WriteText(_path, _text);
            _saved = _text;
            MarkState();
            return true;
        }
        catch (Exception ex) when (Known(ex)) { _notice.Text = ex.Message; return false; }
    }

    // ── Document ─────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>One undoable edit: the layout is rebuilt by the Framework, and a refused layout is never kept.</summary>
    private bool Modify(Func<string, string> apply)
    {
        string before = _text;
        try
        {
            string next = apply(_text);
            if (next == before) return true;
            _text = next;
            if (!Rebuild()) { _text = before; Rebuild(); return false; }
            _undo.Add(before);
            if (_undo.Count > 64) _undo.RemoveAt(0);
            _redo.Clear();
            _source.Text = _text;
            _sourceDirty = false;
            _sheet.Refresh();
            MarkState();
            return true;
        }
        catch (Exception ex) when (Known(ex)) { _text = before; _notice.Text = ex.Message; return false; }
    }

    private void Undo() => Restore(_undo, _redo);
    private void Redo() => Restore(_redo, _undo);

    private void Restore(List<string> from, List<string> to)
    {
        if (from.Count == 0) return;
        to.Add(_text);
        _text = from[^1];
        from.RemoveAt(from.Count - 1);
        _source.Text = _text;
        _sourceDirty = false;
        Rebuild();
        _sheet.Refresh();
        MarkState();
    }

    private bool Rebuild()
    {
        try
        {
            var (width, height) = _device switch { 1 => (640, 360), 2 => (960, 540), _ => (360, 640) };
            var next = new InterfacePreviewSession(_text, width, height, _safe, _storage.Exists, _storage.ReadBytes);
            _session?.Dispose();
            _session = next;
            if (_selected is not null && !next.Ids.Contains(_selected)) _selected = null;
            _notice.Text = "";
            MarkDevices();
            Present();
            return true;
        }
        catch (Exception ex) when (Known(ex)) { _notice.Text = ex.Message; return false; }
    }

    private void MarkState()
    {
        bool dirty = _saved != _text || _sourceDirty;
        _state.Text = dirty ? "● não salvo" : _saved is null ? "novo" : "salvo";
        _undoButton.IsEnabled = _undo.Count > 0 && !_code;
        _redoButton.IsEnabled = _redo.Count > 0 && !_code;
    }

    private void MarkDevices()
    {
        _safeButton.Background = LunetTokens.Brush(_safe ? LunetTokens.Color.PrimarySoft : "#00000000");
        AutomationProperties.SetHelpText(_safeButton, _safe ? "Ligada: margens do entalhe e da barra do sistema" : "Desligada: tela inteira");
        for (int i = 0; i < _devices.Count; i++)
        {
            bool on = i == _device;
            _devices[i].Background = LunetTokens.Brush(on ? LunetTokens.Color.PrimarySoft : "#00000000");
            if (_devices[i].Content is TextBlock t)
            {
                t.Foreground = LunetTokens.Brush(on ? LunetTokens.Color.TextPrimary : LunetTokens.Color.TextSecondary);
                t.FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal;
            }
        }
    }

    private void SetTest(bool on)
    {
        _test = on;
        _testButton.Background = LunetTokens.Brush(on ? LunetTokens.Color.PrimarySoft : "#00000000");
        AutomationProperties.SetName(_testButton, on ? "Voltar a editar" : "Testar toques");
        _notice.Text = on ? "Teste: toque nos botões e arraste os controles como no jogo." : "";
        _overlay.InvalidateVisual();
    }

    /// <summary>The JSON as a complementary mode: the same document as text; back to the canvas applies it.</summary>
    public void ShowCode(bool on)
    {
        if (!on && _code && !ApplySource()) return;
        _code = on;
        _work.Content = on ? _source.View : _canvas;
        _codeButton.Background = LunetTokens.Brush(on ? LunetTokens.Color.PrimarySoft : "#00000000");
        MarkState();
    }

    private bool ApplySource()
    {
        if (!_sourceDirty) return true;
        string text = _source.Text;
        _sourceDirty = false;
        if (Modify(_ => text)) return true;
        _sourceDirty = true;
        return false;
    }

    // ── Editing ──────────────────────────────────────────────────────────────────────────────────────────────

    private void AddElement(InterfaceElement kind)
    {
        if (_session is null) return;
        string parent = ContainerFor(_selected);
        string name = kind switch
        {
            InterfaceElement.Label => "rotulo", InterfaceElement.Button => "botao", InterfaceElement.Slider => "controle",
            InterfaceElement.Image => "imagem", InterfaceElement.Stack => "pilha", InterfaceElement.Panel => "painel", _ => "lista"
        };
        string? content = kind switch
        {
            InterfaceElement.Label => "Texto", InterfaceElement.Button => "Botão",
            InterfaceElement.Image => _storage.ListFiles().Where(f => f.StartsWith("Content/", StringComparison.Ordinal) &&
                f.EndsWith(".png", StringComparison.OrdinalIgnoreCase)).Select(f => f[8..]).FirstOrDefault(),
            _ => null
        };
        if (kind == InterfaceElement.Image && content is null)
        {
            _notice.Text = "Nenhuma imagem PNG no jogo. Desenhe um sprite ou importe uma imagem antes.";
            return;
        }
        string id = InterfacePreviewSession.FreeId(_text, name);
        if (!Modify(text =>
        {
            string next = InterfacePreviewSession.Add(text, parent, id, kind, content);
            if (kind is InterfaceElement.Button or InterfaceElement.Slider) next = InterfacePreviewSession.Set(next, id, "event", JsonValue.Create(id));
            if (InterfacePreviewSession.ParentKind(next, id) == "panel") // anchored: a sensible box, not the whole parent
            {
                next = InterfacePreviewSession.Set(next, id, "anchorMax", new JsonArray(0, 0));
                next = InterfacePreviewSession.Set(next, id, "offsetMin", new JsonArray(16, 16));
                next = InterfacePreviewSession.Set(next, id, "offsetMax", new JsonArray(176, 64));
            }
            return next;
        })) return;
        Select(id);
    }

    private string ContainerFor(string? id)
    {
        string root = _session!.Ids[0];
        if (id is null) return root;
        string kind = (InterfacePreviewSession.Properties(_text, id)["kind"]?.GetValue<string>() ?? "panel").ToLowerInvariant();
        if (kind is "panel" or "stack" or "list") return id;
        int at = _session.Ids.ToList().IndexOf(id);
        for (int i = at - 1; i >= 0; i--) // the nearest shallower element before it is its parent
            if (_session.Depths[i] < _session.Depths[at]) return _session.Ids[i];
        return root;
    }

    private void Shift(int direction)
    {
        if (_selected is null || _session is null || _selected == _session.Ids[0]) { _notice.Text = "Selecione um elemento para mudar a ordem."; return; }
        int index = InterfacePreviewSession.IndexOf(_text, _selected);
        Modify(text => InterfacePreviewSession.Reorder(text, _selected, index + direction));
    }

    private void RemoveSelected()
    {
        if (_selected is null || _session is null) { _notice.Text = "Toque num elemento para selecioná-lo."; return; }
        if (_selected == _session.Ids[0]) { _notice.Text = "A raiz da interface não pode ser apagada."; return; }
        string id = _selected;
        if (Modify(text => InterfacePreviewSession.Remove(text, id))) Select(null);
    }

    private void Select(string? id)
    {
        _selected = id;
        if (id is not null && _sheet.Page != "Hierarquia") _sheet.Open("Propriedades"); else _sheet.Refresh();
        _overlay.InvalidateVisual();
    }

    // ── Pointer: edit selects and drags; test forwards to the layout ─────────────────────────────────────────

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_session is null) return;
        var p = e.GetPosition(_overlay);
        if (_test)
        {
            if (_active.HasValue) return;
            _active = e.Pointer.Id;
            e.Pointer.Capture(_overlay);
            Signal(p, true, true, false);
            e.Handled = true;
            return;
        }
        string? hit = _session.Hit(_overlay.ToSurface(p));
        Select(hit);
        if (hit is not null && hit != _session.Ids[0])
        {
            _overlay.Drag = new DragState(hit, InterfacePreviewSession.ParentKind(_text, hit) ?? "panel", p, p);
            e.Pointer.Capture(_overlay);
        }
        e.Handled = true;
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        var p = e.GetPosition(_overlay);
        if (_test) { if (_active == e.Pointer.Id) Signal(p, true, false, false); return; }
        if (_overlay.Drag is { } d) { _overlay.Drag = d with { At = p }; _overlay.InvalidateVisual(); }
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        var p = e.GetPosition(_overlay);
        if (_test)
        {
            if (_active != e.Pointer.Id) return;
            _active = null;
            e.Pointer.Capture(null);
            Signal(p, false, false, true);
            e.Handled = true;
            return;
        }
        // Read the drag before releasing the capture: CaptureLost clears it.
        var drag = _overlay.Drag;
        _overlay.Drag = null;
        e.Pointer.Capture(null);
        if (drag is null || _session is null) return;
        double scale = _overlay.Scale;
        var delta = (p - drag.From) / Math.Max(scale, 1e-6);
        if (Math.Abs(delta.X) < 3 / scale && Math.Abs(delta.Y) < 3 / scale) { _overlay.InvalidateVisual(); return; }
        if (drag.ParentKind == "panel")
            Modify(text => InterfacePreviewSession.Offset(text, drag.Id, (float)delta.X, (float)delta.Y));
        else
        {
            // In a stack or list the order is the layout: drop among the siblings by the centre under the finger.
            var siblings = Siblings(drag.Id);
            bool horizontal = InterfacePreviewSession.Properties(_text, ContainerFor(ParentOf(drag.Id)))["horizontal"]?.GetValue<bool>() == true;
            var surface = _overlay.ToSurface(p);
            int index = siblings.Count(s => s != drag.Id && (horizontal
                ? _session.SurfaceBounds(s) is var r && r.X + r.Width / 2 < surface.X
                : _session.SurfaceBounds(s) is var q && q.Y + q.Height / 2 < surface.Y));
            Modify(text => InterfacePreviewSession.Reorder(text, drag.Id, index));
        }
        Select(drag.Id);
    }

    private string ParentOf(string id)
    {
        int at = _session!.Ids.ToList().IndexOf(id);
        for (int i = at - 1; i >= 0; i--)
            if (_session.Depths[i] < _session.Depths[at]) return _session.Ids[i];
        return _session.Ids[0];
    }

    private List<string> Siblings(string id)
    {
        string parent = ParentOf(id);
        int p = _session!.Ids.ToList().IndexOf(parent);
        var result = new List<string>();
        for (int i = p + 1; i < _session.Ids.Count && _session.Depths[i] > _session.Depths[p]; i++)
            if (_session.Depths[i] == _session.Depths[p] + 1) result.Add(_session.Ids[i]);
        return result;
    }

    private void Signal(Point point, bool down, bool pressed, bool release)
    {
        if (_session is not { } preview) return;
        preview.PointerAt(_overlay.ToSurface(point), down, pressed, release);
        if (preview.LastEvent is { } name) _notice.Text = "Evento: " + name;
        Present();
    }

    private unsafe void Present()
    {
        if (_session is not { } preview) return;
        byte[] rgba = preview.Frame();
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
        _screen.Source = null;
        _screen.Source = _bitmap;
        _screen.InvalidateVisual();
        _overlay.InvalidateVisual();
    }

    private void Release()
    {
        _screen.Source = null;
        _session?.Dispose(); _session = null;
        _bitmap?.Dispose(); _bitmap = null;
    }

    // ── Sheet pages ──────────────────────────────────────────────────────────────────────────────────────────

    private Control Inspector()
    {
        var page = new StackPanel { Spacing = 2 };
        if (_selected is null || _session is null)
        {
            page.Children.Add(LunetUi.Text("Toque num elemento da tela para editar texto, evento, tamanho e cores.",
                LunetTokens.Type.Label, LunetTokens.Color.TextSecondary));
            return page;
        }
        string id = _selected;
        var props = InterfacePreviewSession.Properties(_text, id);
        string kind = (props["kind"]?.GetValue<string>() ?? "panel").ToLowerInvariant();
        string? parentKind = InterfacePreviewSession.ParentKind(_text, id);
        page.Children.Add(LunetUi.Text($"{id} · {KindName(kind)}", LunetTokens.Type.Title, weight: FontWeight.SemiBold));
        page.Children.Add(StudioKit.Property("ID", Text(id, "ID do elemento", v => Modify(t => InterfacePreviewSession.Set(t, id, "id", JsonValue.Create(v))) && Rename(v))));
        if (kind is "label" or "button")
            page.Children.Add(StudioKit.Property("Texto", Text(props["text"]?.ToString() ?? "", "Texto", v => Modify(t => InterfacePreviewSession.Set(t, id, "text", JsonValue.Create(v))))));
        if (kind is "button" or "slider")
            page.Children.Add(StudioKit.Property("Evento", Text(props["event"]?.ToString() ?? "", "Nome do evento", v =>
                Modify(t => InterfacePreviewSession.Set(t, id, "event", v.Length == 0 ? null : JsonValue.Create(v))))));
        if (kind == "slider")
            page.Children.Add(StudioKit.Property("Valor inicial", Number(props["value"], 0.5f, "Valor de 0 a 1", v => Set(id, "value", Math.Clamp(v, 0, 1)))));
        if (kind == "image")
            page.Children.Add(StudioKit.Property("Imagem", Text(props["texture"]?.ToString() ?? "", "PNG relativo a Content", v => Modify(t => InterfacePreviewSession.Set(t, id, "texture", JsonValue.Create(v))))));
        if (parentKind is "stack" or "list")
        {
            page.Children.Add(StudioKit.Property("Tamanho", Number(props["extent"], 48, "Altura (ou largura) na pilha", v => Set(id, "extent", Math.Max(0, v)))));
            page.Children.Add(StudioKit.Property("Ocupar o resto", Toggle(props["flex"]?.GetValue<bool>() == true, "Flexível", "Fixo", v => SetBool(id, "flex", v))));
        }
        if (kind is "stack" or "list")
        {
            page.Children.Add(StudioKit.Property("Direção", Toggle(props["horizontal"]?.GetValue<bool>() == true, "Horizontal", "Vertical", v => SetBool(id, "horizontal", v))));
            page.Children.Add(StudioKit.Property("Espaçamento", Number(props["spacing"], 0, "Espaço entre filhos", v => Set(id, "spacing", Math.Max(0, v)))));
            var align = new ComboBox { ItemsSource = Enum.GetValues<Lunet.UI.UiStackAlignment>(), HorizontalAlignment = HorizontalAlignment.Stretch };
            align.SelectedItem = Enum.TryParse(props["alignment"]?.ToString(), true, out Lunet.UI.UiStackAlignment a) ? a : Lunet.UI.UiStackAlignment.Stretch;
            align.SelectionChanged += (_, _) => Modify(t => InterfacePreviewSession.Set(t, id, "alignment", JsonValue.Create(align.SelectedItem!.ToString())));
            page.Children.Add(StudioKit.Property("Alinhamento", align));
        }
        if (kind is "panel" or "stack" or "list")
            page.Children.Add(StudioKit.Property("Margem interna", Number(props["padding"], 0, "Margem interna", v => Set(id, "padding", Math.Max(0, v)))));
        page.Children.Add(StudioKit.Property("Fundo", Colour(props["background"]?.ToString(), v => Modify(t => InterfacePreviewSession.Set(t, id, "background", v.Length == 0 ? null : JsonValue.Create(v))))));
        if (kind is "label" or "button" or "slider")
        {
            page.Children.Add(StudioKit.Property("Cor do texto", Colour(props["foreground"]?.ToString(), v => Modify(t => InterfacePreviewSession.Set(t, id, "foreground", v.Length == 0 ? null : JsonValue.Create(v))))));
            page.Children.Add(StudioKit.Property("Escala do texto", Number(props["textScale"], 1, "Escala do texto", v => Set(id, "textScale", Math.Max(0.25f, v)))));
        }

        // Anchors and offsets are the full model; most edits are done by dragging, so they stay one tap away.
        var advanced = new StackPanel { Spacing = 2 };
        foreach (var (key, label) in new[] { ("anchorMin", "Âncora mín."), ("anchorMax", "Âncora máx."), ("offsetMin", "Margem mín."), ("offsetMax", "Margem máx.") })
        {
            float x = props[key]?[0]?.GetValue<float>() ?? (key == "anchorMax" ? 1 : 0), y = props[key]?[1]?.GetValue<float>() ?? (key == "anchorMax" ? 1 : 0);
            var k = key;
            advanced.Children.Add(StudioKit.Property(label, Text($"{x.ToString(CultureInfo.InvariantCulture)} {y.ToString(CultureInfo.InvariantCulture)}", label + " (X Y)", v =>
            {
                var parts = v.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(s => float.Parse(s, CultureInfo.InvariantCulture)).ToArray();
                if (parts.Length != 2) { _notice.Text = "Informe dois números: X e Y."; return false; }
                return Modify(t => InterfacePreviewSession.Set(t, id, k, new JsonArray(parts[0], parts[1])));
            })));
        }
        if (kind is "panel" or "stack" or "list")
            advanced.Children.Add(StudioKit.Property("Recortar filhos", Toggle(props["clip"]?.GetValue<bool>() == true, "Sim", "Não", v => SetBool(id, "clip", v))));
        page.Children.Add(new Expander { Header = "Avançado", Content = advanced, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, LunetTokens.Space.S, 0, 0) });
        return page;
    }

    private Control Hierarchy()
    {
        var page = new StackPanel();
        if (_session is null) return page;
        for (int i = 0; i < _session.Ids.Count; i++)
        {
            string id = _session.Ids[i];
            string kind = (InterfacePreviewSession.Properties(_text, id)["kind"]?.GetValue<string>() ?? "panel").ToLowerInvariant();
            bool on = id == _selected;
            var row = new Button
            {
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = LunetTokens.Space.S,
                    Children =
                    {
                        LunetIcons.Create(IconOf(kind), on ? LunetTokens.Color.Primary : LunetTokens.Color.TextSecondary, 18),
                        LunetUi.Text(id, LunetTokens.Type.Label, on ? LunetTokens.Color.TextPrimary : LunetTokens.Color.TextSecondary, on ? FontWeight.SemiBold : FontWeight.Normal),
                        LunetUi.Text(KindName(kind), LunetTokens.Type.Caption, LunetTokens.Color.TextTertiary),
                    }
                },
                MinHeight = LunetTokens.MinTouch, Padding = new Thickness(8 + 20 * _session.Depths[i], 0, 8, 0),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
                VerticalContentAlignment = VerticalAlignment.Center,
                Background = LunetTokens.Brush(on ? LunetTokens.Color.PrimarySoft : "#00000000"), BorderThickness = new Thickness(0),
                Name = "InterfaceNode-" + id,
            };
            AutomationProperties.SetName(row, $"{id}, {KindName(kind)}");
            row.Click += (_, _) => Select(id);
            page.Children.Add(row);
        }
        return page;
    }

    private bool Rename(string next) { _selected = next; return true; }
    private bool Set(string id, string key, float value) => Modify(t => InterfacePreviewSession.Set(t, id, key, JsonValue.Create(MathF.Round(value, 3))));
    private bool SetBool(string id, string key, bool value) => Modify(t => InterfacePreviewSession.Set(t, id, key, value ? JsonValue.Create(true) : null));

    /// <summary>A text field that applies on Enter or when it loses focus (one undo step per change, not per key).</summary>
    private TextBox Text(string value, string placeholder, Func<string, bool> apply)
    {
        var box = new TextBox { Text = value, PlaceholderText = placeholder, MinHeight = LunetTokens.MinTouch };
        string applied = value;
        void Commit()
        {
            string v = (box.Text ?? "").Trim();
            if (v == applied) return;
            try { if (apply(v)) applied = v; }
            catch (Exception ex) when (Known(ex) || ex is FormatException) { _notice.Text = ex.Message; }
        }
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Commit(); e.Handled = true; } };
        box.LostFocus += (_, _) => Commit();
        return box;
    }

    private TextBox Number(JsonNode? node, float fallback, string placeholder, Func<float, bool> apply) =>
        Text((node?.GetValue<float>() ?? fallback).ToString("0.###", CultureInfo.InvariantCulture), placeholder, v =>
            float.TryParse(v.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out float f) ? apply(f) : throw new FormatException("Informe um número."));

    private static ToggleSwitch Toggle(bool on, string onText, string offText, Func<bool, bool> apply)
    {
        var toggle = new ToggleSwitch { IsChecked = on, OnContent = onText, OffContent = offText };
        toggle.IsCheckedChanged += (_, _) => apply(toggle.IsChecked == true);
        return toggle;
    }

    /// <summary>A colour: a swatch of the current value and the hex text (empty uses the layout's default).</summary>
    private Control Colour(string? value, Func<string, bool> apply)
    {
        var swatch = new Border
        {
            Width = 28, Height = 28, CornerRadius = new CornerRadius(LunetTokens.Radius.S), BorderThickness = new Thickness(1),
            BorderBrush = LunetTokens.Brush(LunetTokens.Color.BorderStrong), Margin = new Thickness(0, 0, LunetTokens.Space.S, 0),
            Background = Avalonia.Media.Color.TryParse(value ?? "", out var c) ? new SolidColorBrush(c) : LunetTokens.Brush("#00000000"),
        };
        var box = Text(value ?? "", "#RRGGBB (vazio usa o padrão)", v =>
        {
            if (v.Length > 0 && !Avalonia.Media.Color.TryParse(v, out _)) { _notice.Text = "Cor inválida: use #RRGGBB."; return false; }
            return apply(v);
        });
        var row = new DockPanel();
        DockPanel.SetDock(swatch, Dock.Left);
        row.Children.Add(swatch);
        row.Children.Add(box);
        return row;
    }

    private static string KindName(string kind) => kind switch
    {
        "label" => "rótulo", "button" => "botão", "slider" => "controle deslizante", "image" => "imagem",
        "stack" => "pilha", "list" => "lista", _ => "painel"
    };

    private static string IconOf(string kind) => kind switch
    {
        "label" => LunetIcons.ElementLabel, "button" => LunetIcons.ElementButton, "slider" => LunetIcons.ElementSlider,
        "image" => LunetIcons.ElementImage, "stack" or "list" => LunetIcons.ElementStack, _ => LunetIcons.ElementPanel
    };

    private static bool Known(Exception ex) => ex is ArgumentException or InvalidOperationException or InvalidDataException or IOException or
        UnauthorizedAccessException or System.Text.Json.JsonException or OverflowException or FormatException or KeyNotFoundException;

    private sealed record DragState(string Id, string ParentKind, Point From, Point At);

    // ── Overlay: outlines in edit mode, the selection, and the dragged element's ghost ───────────────────────

    private sealed class SelectionOverlay(InterfaceStudioView owner) : Control
    {
        private readonly Pen _outline = new(LunetTokens.Brush("#33FFFFFF"), 1, DashStyle.Dash);
        private readonly Pen _selected = new(LunetTokens.Brush(LunetTokens.Color.Primary), 2);
        private readonly Pen _ghost = new(LunetTokens.Brush(LunetTokens.Color.Primary), 1.5, DashStyle.Dash);
        private readonly Pen _frame = new(LunetTokens.Brush(LunetTokens.Color.BorderStrong), 1);
        public DragState? Drag { get; set; }

        public double Scale => owner._session is { } s && Screen.Width > 0 ? Screen.Width / s.Width : 1;

        /// <summary>Where the device screen is drawn inside this control (the image is uniform-stretched).</summary>
        private Rect Screen
        {
            get
            {
                if (owner._session is not { } s) return default;
                var area = owner._screen.Bounds;
                double scale = Math.Min(area.Width / s.Width, area.Height / s.Height);
                if (!(scale > 0)) return default;
                return new Rect(area.X + (area.Width - s.Width * scale) / 2, area.Y + (area.Height - s.Height * scale) / 2, s.Width * scale, s.Height * scale);
            }
        }

        public Vector2 ToSurface(Point p)
        {
            var screen = Screen;
            double scale = Scale;
            return new Vector2((float)((p.X - screen.X) / scale), (float)((p.Y - screen.Y) / scale));
        }

        public Rect ToView(Lunet.RectangleF r)
        {
            var screen = Screen;
            double scale = Scale;
            return new Rect(screen.X + r.X * scale, screen.Y + r.Y * scale, r.Width * scale, r.Height * scale);
        }

        public override void Render(DrawingContext context)
        {
            context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size)); // hit-testable everywhere
            if (owner._session is not { } s) return;
            var screen = Screen;
            context.DrawRectangle(null, _frame, screen.Inflate(1), 6, 6);
            if (owner._test) return;
            foreach (string id in s.Ids.Skip(1)) context.DrawRectangle(null, _outline, ToView(s.SurfaceBounds(id)));
            if (owner._selected is { } selected && s.Ids.Contains(selected))
            {
                var r = ToView(s.SurfaceBounds(selected));
                context.DrawRectangle(null, _selected, r);
                foreach (var corner in new[] { r.TopLeft, r.TopRight, r.BottomLeft, r.BottomRight })
                    context.FillRectangle(LunetTokens.Brush(LunetTokens.Color.Primary), new Rect(corner.X - 4, corner.Y - 4, 8, 8));
                var label = new FormattedText(selected, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(LunetTokens.UiFont), 11,
                    LunetTokens.Brush(LunetTokens.Color.OnAccent));
                var tag = new Rect(r.X, Math.Max(screen.Y, r.Y - 18), label.Width + 10, 18);
                context.FillRectangle(LunetTokens.Brush(LunetTokens.Color.Accent), tag);
                context.DrawText(label, new Point(tag.X + 5, tag.Y + 2));
            }
            if (Drag is { } d)
            {
                var r = ToView(s.SurfaceBounds(d.Id));
                context.DrawRectangle(LunetTokens.Brush(LunetTokens.Color.PrimarySoft), _ghost, r.Translate(d.At - d.From));
            }
        }
    }
}
