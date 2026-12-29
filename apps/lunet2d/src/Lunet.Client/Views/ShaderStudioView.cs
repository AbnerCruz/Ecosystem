using System.Xml;
using Avalonia;
using AvaloniaEdit.Highlighting;
using AvaloniaEdit.Highlighting.Xshd;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Lunet.Client.Ui;
using Lunet.Core;
using Lunet.Graphics;
using Lunet.Studio.Shaders;

namespace Lunet.Client.Views;

public sealed class ShaderStudioView : UserControl, ISaveable
{
    private static readonly IHighlightingDefinition ShaderHighlighting = LoadHighlighting();

    private readonly StudioAssetWorkspace _storage;
    private readonly string _path;
    private readonly Action _close;
    private readonly bool _isMaterial;
    private readonly CodeSurface _source = new();
    private readonly TextBox _vertex = new() { Text = "vs", PlaceholderText = "Entrada vertex", Width = 70 };
    private readonly TextBox _fragment = new() { Text = "fs", PlaceholderText = "Entrada fragment", Width = 70 };
    private readonly TextBlock _status = LunetUi.Secondary("");
    private readonly Image _preview = new() { Stretch = Stretch.Uniform };
    private CancellationTokenSource? _render;
    private Task _gpuWork = Task.CompletedTask;
    private WriteableBitmap? _image;
    private string? _savedSource;
    private bool _closed;

    public bool HasPreviewFrame => _image is not null;

    public ShaderStudioView(StudioAssetWorkspace storage, string path, Action close, Action<string>? openMaterial = null, string? materialShader = null)
    {
        (_storage, _path, _close) = (storage, path, close);
        _isMaterial = path.EndsWith(ProjectAssetCatalog.MaterialExtension, StringComparison.OrdinalIgnoreCase);
        _source.Editor.SyntaxHighlighting = _isMaterial ? CodeSurface.JsonHighlighting() : ShaderHighlighting;
        _savedSource = storage.Exists(path) ? storage.ReadText(path) : null;
        _source.Text = _savedSource ?? (_isMaterial ? ShaderPreview.InitialMaterial(materialShader ?? "") : ShaderPreview.InitialSource);
        AutomationProperties.SetName(_source.Editor.TextArea, _isMaterial ? "Definição JSON de material" : "Código WGSL");
        AutomationProperties.SetName(_vertex, "Ponto de entrada vertex");
        AutomationProperties.SetName(_fragment, "Ponto de entrada fragment");

        var root = new DockPanel();
        var save = LunetUi.Button("Salvar", ButtonKind.Ghost, null, () => Save());
        save.Name = "ShaderSave";
        var header = LunetUi.StudioHeader(_isMaterial ? "Material" : "WGSL", path, () => Close(), save);
        Add(root, header, Dock.Top);

        var editorAndPreview = new Grid();
        var previewPanel = new DockPanel { ClipToBounds = true, Background = LunetTokens.Brush(LunetTokens.Color.Stage) };
        var codePanel = new DockPanel();
        var actions = new WrapPanel { Orientation = Orientation.Horizontal };
        if (!_isMaterial)
        {
            actions.Children.Add(_vertex);
            actions.Children.Add(_fragment);
            if (openMaterial is not null)
                Add(codePanel, LunetUi.Button("Criar material", ButtonKind.Ghost, null, () =>
                {
                    if (!Save()) return;
                    openMaterial(_path.StartsWith("Content/", StringComparison.Ordinal) ? _path[8..] : _path);
                }), Dock.Bottom);
        }
        var run = LunetUi.Button("Executar", ButtonKind.Secondary, null, () => _ = Run());
        run.Name = "ShaderRun";
        actions.Children.Add(run);
        actions.Children.Add(LunetUi.Button("Parar", ButtonKind.Ghost, null, Cancel));
        Add(previewPanel, actions, Dock.Top);
        _status.TextWrapping = TextWrapping.Wrap;
        Add(previewPanel, new ScrollViewer { Content = _status, MaxHeight = 110 }, Dock.Bottom);
        previewPanel.Children.Add(_preview);
        codePanel.Children.Add(_source.View);
        editorAndPreview.Children.Add(codePanel);
        editorAndPreview.Children.Add(previewPanel);
        void Layout(bool wide)
        {
            editorAndPreview.RowDefinitions = new RowDefinitions(wide ? "*" : "5*,4*");
            editorAndPreview.ColumnDefinitions = new ColumnDefinitions(wide ? "3*,2*" : "*");
            Grid.SetRow(previewPanel, wide ? 0 : 1);
            Grid.SetColumn(previewPanel, wide ? 1 : 0);
        }
        Layout(false);
        root.SizeChanged += (_, e) => Layout(e.NewSize.Width >= 780);
        root.Children.Add(editorAndPreview);
        Content = new Border { Child = root, Padding = new Thickness(LunetTokens.Space.M, 0) };
        _status.Text = _isMaterial ? "A prévia usa as texturas, parâmetros e estados definidos no JSON." :
            "A prévia desenha um triângulo com vertex_index e sem bindings.";
        _source.TextChanged += () => _status.Text = _image is null ? "Execute para verificar as alterações." :
            "Código alterado. A imagem mantém o último resultado.";
        DetachedFromVisualTree += (_, _) => ReleasePreview();
    }

    public static string NewPath(StudioAssetWorkspace storage)
    {
        int number = 1;
        while (storage.Exists($"Content/Shaders/shader-{number}.wgsl")) number++;
        return $"Content/Shaders/shader-{number}.wgsl";
    }

    public static string NewMaterialPath(StudioAssetWorkspace storage)
    {
        int number = 1;
        while (storage.Exists($"Content/Materials/material-{number}{ProjectAssetCatalog.MaterialExtension}")) number++;
        return $"Content/Materials/material-{number}{ProjectAssetCatalog.MaterialExtension}";
    }

    string ISaveable.DocumentPath => _path;
    bool ISaveable.IsDirty => _savedSource != _source.Text;
    bool ISaveable.TrySave(out string? error)
    {
        var saved = Save();
        error = saved ? null : _status.Text;
        return saved;
    }

    public bool Close()
    {
        if (!Save()) return false;
        _closed = true;
        ReleasePreview();
        _close();
        return true;
    }

    private bool Save()
    {
        try
        {
            string edited = _source.Text;
            if (_savedSource == edited) return true;
            string? saved = _storage.Exists(_path) ? _storage.ReadText(_path) : null;
            if (saved != _savedSource)
            {
                _status.Text = "O arquivo mudou desde que foi aberto. Reabra a versão atual antes de salvar.";
                return false;
            }
            _storage.WriteText(_path, edited);
            _savedSource = edited;
            _status.Text = "Salvo em " + _path;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _status.Text = e.Message;
            return false;
        }
    }

    private async Task Run()
    {
        _render?.Cancel();
        using var operation = new CancellationTokenSource();
        _render = operation;
        CancellationToken token = operation.Token;
        string source = _source.Text, vs = _vertex.Text ?? "", fs = _fragment.Text ?? "";
        _status.Text = "Compilando e renderizando…";
        try
        {
            // Serialize previews of this document. Cancelling suppresses delivery even if a driver call is still active.
            Task previous = _gpuWork;
            var work = Task.Run(async () =>
            {
                try { await previous.ConfigureAwait(false); }
                catch (Exception) when (previous.IsCanceled || previous.IsFaulted) { }
                return _isMaterial
                    ? ShaderPreview.RenderMaterial(source, resource => _storage.ReadBytes("Content/" + resource), token)
                    : ShaderPreview.Render(source, vs, fs, token);
            });
            _gpuWork = work;
            var pixels = await work.WaitAsync(token);
            if (_closed || _render != operation) return;
            Accept(pixels);
            _status.Text = "Prévia Vulkan atualizada.";
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is ShaderCompileException or ArgumentException or InvalidOperationException or
            DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or NotSupportedException or TimeoutException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            if (!_closed && _render == operation)
                _status.Text = _image is null ? e.Message : "Exibindo o último resultado válido.\n" + e.Message;
        }
        finally
        {
            if (_render == operation) _render = null;
        }
    }

    private unsafe void Accept(byte[] pixels)
    {
        _image ??= new WriteableBitmap(new PixelSize(ShaderPreview.Width, ShaderPreview.Height),
            new Avalonia.Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Unpremul);
        using (var bitmap = _image.Lock())
        {
            int rowBytes = ShaderPreview.Width * 4;
            Span<byte> destination = new((void*)bitmap.Address, bitmap.RowBytes * ShaderPreview.Height);
            for (int y = 0; y < ShaderPreview.Height; y++)
                pixels.AsSpan(y * rowBytes, rowBytes).CopyTo(destination.Slice(y * bitmap.RowBytes, rowBytes));
        }
        _preview.Source = _image;
        _preview.InvalidateVisual();
    }

    private void Cancel()
    {
        _render?.Cancel();
        _status.Text = "Prévia cancelada.";
    }

    private void ReleasePreview()
    {
        _render?.Cancel();
        _preview.Source = null;
        _image?.Dispose();
        _image = null;
    }

    private static IHighlightingDefinition LoadHighlighting()
    {
        const string definition = """
            <SyntaxDefinition name="WGSL" xmlns="http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008">
              <Color name="Keyword" foreground="#bb9cff"/>
              <Color name="Comment" foreground="#8794ac"/>
              <Color name="Attribute" foreground="#83d2ff"/>
              <Color name="Number" foreground="#f7c97e"/>
              <RuleSet>
                <Span color="Comment" begin="//"/>
                <Span color="Comment" begin="/\*" end="\*/" multiline="true"/>
                <Rule color="Attribute">@[a-zA-Z_][a-zA-Z_0-9]*</Rule>
                <Rule color="Number">\b(?:0[xX][0-9a-fA-F]+|[0-9]+(?:\.[0-9]*)?)(?:[fhiu])?\b</Rule>
                <Keywords color="Keyword">
                  <Word>alias</Word><Word>break</Word><Word>case</Word><Word>const</Word><Word>continue</Word>
                  <Word>discard</Word><Word>else</Word><Word>fn</Word><Word>for</Word><Word>if</Word>
                  <Word>let</Word><Word>loop</Word><Word>override</Word><Word>return</Word><Word>struct</Word>
                  <Word>switch</Word><Word>var</Word><Word>while</Word><Word>true</Word><Word>false</Word>
                  <Word>uniform</Word><Word>storage</Word><Word>read</Word><Word>read_write</Word>
                </Keywords>
              </RuleSet>
            </SyntaxDefinition>
            """;
        using var reader = XmlReader.Create(new StringReader(definition));
        return HighlightingLoader.Load(reader, HighlightingManager.Instance);
    }

    private static void Add(DockPanel panel, Control control, Dock dock)
    {
        DockPanel.SetDock(control, dock);
        panel.Children.Add(control);
    }
}
