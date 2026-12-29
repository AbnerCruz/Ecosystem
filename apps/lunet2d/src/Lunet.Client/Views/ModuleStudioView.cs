using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using AvaloniaEdit.Highlighting;
using Lunet.Client.Shell;
using Lunet.Client.Ui;
using Lunet.Core;
using Lunet.Studio;
using Lunet.Studio.Modules;

namespace Lunet.Client.Views;

public sealed class ModuleStudioView : UserControl, ISaveable
{
    private readonly StudioAssetWorkspace _storage;
    private readonly string _path;
    private readonly Action _close;
    private readonly Action<string>? _editSprite;
    private readonly CodeSurface _source = new();
    private readonly ComboBox _parts = new() { PlaceholderText = "Sprite fonte" };
    private readonly ComboBox _frames = new() { PlaceholderText = "Quadro montado" };
    private readonly PixelCanvas _canvas = new() { ClipToBounds = true };
    private readonly TextBlock _status = LunetUi.Secondary("");
    private SpriteDocument? _output;
    private string? _lastOutput, _saved;
    private CancellationTokenSource? _assembling;

    public ModuleStudioView(StudioAssetWorkspace storage, string path, Action close, Action<string>? editSprite)
    {
        (_storage, _path, _close, _editSprite) = (storage, path, close, editSprite);
        _saved = storage.Exists(path) ? storage.ReadText(path) : null;
        _source.Text = _saved ?? ModularSprite.Initial;
        _source.Editor.SyntaxHighlighting = CodeSurface.JsonHighlighting();
        _parts.ItemsSource = storage.ListFiles().Where(file => file.StartsWith("Content/", StringComparison.Ordinal) &&
            file.EndsWith(".sprite.json", StringComparison.OrdinalIgnoreCase)).Select(file => file[8..]).ToArray();
        var root = new DockPanel();
        var header = LunetUi.StudioHeader("Peças", path, () => Close(), Button("Salvar", () => Save()));
        Add(root, header, Dock.Top);
        var actions = new WrapPanel
        {
            Children =
            {
                LunetUi.Labeled("Sprite", _parts), Button("Adicionar peça", AddPart),
                Button("Editar peça", () =>
                {
                    if (_parts.SelectedItem is string file && Save()) _editSprite?.Invoke("Content/" + file);
                }),
                Button("Montar", () => _ = Assemble()),
                Button("Cancelar", () => _assembling?.Cancel()),
                Button("Exportar sprite", () => Export(false)),
                Button("Editar montado", () => Export(true))
            }
        };
        Add(root, new ScrollViewer { Content = actions, MaxHeight = 105 }, Dock.Top);
        _status.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
        Add(root, _status, Dock.Bottom);
        var grid = new Grid();
        var preview = new DockPanel { ClipToBounds = true };
        Add(preview, LunetUi.Labeled("Quadro", _frames), Dock.Top);
        preview.Children.Add(_canvas);
        grid.Children.Add(_source.View);
        grid.Children.Add(preview);
        void Layout(bool wide)
        {
            grid.RowDefinitions = new RowDefinitions(wide ? "*" : "3*,2*");
            grid.ColumnDefinitions = new ColumnDefinitions(wide ? "1*,1*" : "*");
            Grid.SetRow(preview, wide ? 0 : 1);
            Grid.SetColumn(preview, wide ? 1 : 0);
        }
        Layout(false);
        root.SizeChanged += (_, e) => Layout(e.NewSize.Width >= 780);
        root.Children.Add(grid);
        Content = new Border { Child = root, Padding = new Thickness(LunetTokens.Space.M, 0) };

        _frames.SelectionChanged += (_, _) => Present();
        _source.TextChanged += () =>
        {
            _assembling?.Cancel();
            if (_output is not null) _status.Text = "Fonte modificada. Monte novamente antes de exportar.";
        };
        DetachedFromVisualTree += (_, _) => _assembling?.Cancel();
    }

    public static string NewPath(StudioAssetWorkspace storage)
    {
        int n = 1;
        while (storage.Exists($"Content/Modules/peças-{n}{ProjectAssetCatalog.ModuleExtension}")) n++;
        return $"Content/Modules/peças-{n}{ProjectAssetCatalog.ModuleExtension}";
    }

    string ISaveable.DocumentPath => _path;
    bool ISaveable.IsDirty => _saved != _source.Text;
    bool ISaveable.TrySave(out string? error)
    {
        var saved = Save();
        error = saved ? null : _status.Text;
        return saved;
    }

    public bool Close()
    {
        if (!Save()) return false;
        _assembling?.Cancel();
        _close();
        return true;
    }

    private void AddPart()
    {
        try
        {
            if (_parts.SelectedItem is not string path) throw new InvalidOperationException("Escolha o sprite de origem.");
            var assembly = ModularSprite.Parse(_source.Text);
            string stem = Path.GetFileName(path)[..^".sprite.json".Length];
            string id = stem;
            for (int n = 2; assembly.Parts.Any(part => part.Id == id); n++) id = $"{stem}-{n}";
            assembly.Parts = [.. assembly.Parts, new ModulePart { Id = id, Source = path }];
            _source.Replace(0, _source.Text.Length, assembly.ToJson(), 0);
            _status.Text = "Peça " + id + " adicionada.";
        }
        catch (Exception ex) when (Known(ex)) { _status.Text = ex.Message; }
    }

    private async Task Assemble()
    {
        if (_assembling is not null) return;
        using var operation = new CancellationTokenSource();
        _assembling = operation;
        var token = operation.Token;
        string text = _source.Text;
        _status.Text = "Montando cels…";
        try
        {
            var result = await Task.Run(() => ModularSprite.Parse(text).Assemble(file => _storage.ReadText("Content/" + file), token), token);
            token.ThrowIfCancellationRequested();
            _output = result;
            _lastOutput = text;
            _frames.ItemsSource = Enumerable.Range(1, result.Frames.Count).Select(frame => $"Quadro {frame}").ToArray();
            _frames.SelectedIndex = 0;
            Present();
            _status.Text = $"{result.Layers.Count} camada(s) · {result.Frames.Count} quadro(s).";
        }
        catch (OperationCanceledException) { _status.Text = "Montagem cancelada."; }
        catch (Exception error) when (Known(error)) { _status.Text = error.Message; }
        finally { _assembling = null; }
    }

    private void Present()
    {
        if (_output is { } result && _frames.SelectedIndex >= 0)
            _canvas.Show(result, _frames.SelectedIndex, false);
    }

    private bool Save()
    {
        try
        {
            string text = _source.Text;
            if (_saved == text) return true;
            _ = ModularSprite.Parse(text);
            CheckSource();
            _storage.WriteText(_path, text);
            _saved = text;
            _status.Text = "Composição de peças salva.";
            return true;
        }
        catch (Exception error) when (Known(error)) { _status.Text = error.Message; return false; }
    }

    private void Export(bool edit)
    {
        try
        {
            if (_output is not { } output || _lastOutput != _source.Text)
                throw new InvalidOperationException("Monte a fonte atual antes de exportar.");
            CheckSource();
            string stem = _path[..^ProjectAssetCatalog.ModuleExtension.Length] + "-montado";
            string outputPath = stem + ".sprite.json";
            if (_storage.Exists(outputPath))
            {
                string suffix = stem;
                for (int n = 2; _storage.Exists(outputPath); n++) outputPath = $"{suffix}-{n}.sprite.json";
                stem = outputPath[..^".sprite.json".Length];
            }
            string png = stem + ".png";
            string texture = png.StartsWith("Content/", StringComparison.Ordinal) ? png[8..] : png;
            _storage.WriteBundle(
                (_path, Encoding.UTF8.GetBytes(_source.Text)),
                (outputPath, Encoding.UTF8.GetBytes(output.ToJson())),
                (png, PngEncoder.Rgba(output.Width * output.Frames.Count, output.Height, output.SheetRgba())),
                (stem + ".sprite-clips.json", output.ClipMetadata(texture)));
            _saved = _source.Text;
            _status.Text = "Sprite exportado em " + outputPath;
            if (edit) _editSprite?.Invoke(outputPath);
        }
        catch (Exception error) when (Known(error)) { _status.Text = error.Message; }
    }

    private void CheckSource()
    {
        if ((_storage.Exists(_path) ? _storage.ReadText(_path) : null) != _saved)
            throw new IOException("A montagem mudou desde que foi aberta.");
    }

    private static bool Known(Exception ex) => ex is InvalidDataException or IOException or ArgumentException or InvalidOperationException or
        UnauthorizedAccessException or OverflowException;
    private static Button Button(string text, Action action) => LunetUi.Button(text, ButtonKind.Ghost, null, action);
    private static void Add(DockPanel panel, Control item, Dock dock) { DockPanel.SetDock(item, dock); panel.Children.Add(item); }
}
