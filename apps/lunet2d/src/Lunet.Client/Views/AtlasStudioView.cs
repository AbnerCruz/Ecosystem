using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using AvaloniaEdit.Highlighting;
using Lunet.Client.Shell;
using Lunet.Client.Ui;
using Lunet.Core;
using Lunet.Studio.Atlas;

namespace Lunet.Client.Views;

public sealed class AtlasStudioView : UserControl, ISaveable
{
    private readonly StudioAssetWorkspace _storage;
    private readonly string _path;
    private readonly Action _close;
    private readonly CodeSurface _source = new();
    private readonly ComboBox _assets = new() { PlaceholderText = "Imagem PNG" };
    private readonly ComboBox _pages = new() { PlaceholderText = "Página" };
    private readonly Image _preview = new() { Stretch = Stretch.Uniform };
    private readonly TextBlock _status = LunetUi.Secondary("");
    private (PackedAtlasPage Page, byte[] Png)[] _packed = [];
    private Bitmap? _bitmap;
    private CancellationTokenSource? _packing;
    private string? _saved, _built;

    public AtlasStudioView(StudioAssetWorkspace storage, string path, Action close)
    {
        (_storage, _path, _close) = (storage, path, close);
        _saved = storage.Exists(path) ? storage.ReadText(path) : null;
        _source.Text = _saved ?? AtlasPacking.Initial;
        _source.Editor.SyntaxHighlighting = CodeSurface.JsonHighlighting();
        _assets.ItemsSource = storage.ListFiles().Where(p => p.StartsWith("Content/", StringComparison.Ordinal) &&
            p.EndsWith(".png", StringComparison.OrdinalIgnoreCase)).Select(p => p[8..]).ToArray();

        var root = new DockPanel();
        var header = LunetUi.StudioHeader("Atlas", path, () => Close(), Button("Salvar", () => Save()));
        Add(root, header, Dock.Top);
        var tools = new WrapPanel
        {
            Children =
            {
                LunetUi.Labeled("Imagem", _assets), Button("Adicionar imagem", AddImage), Button("Empacotar", () => _ = Pack()),
                Button("Cancelar", () => _packing?.Cancel()), Button("Exportar páginas", Export)
            }
        };
        Add(root, tools, Dock.Top);
        _status.TextWrapping = TextWrapping.Wrap;
        Add(root, _status, Dock.Bottom);

        var layout = new Grid();
        var preview = new DockPanel { ClipToBounds = true };
        Add(preview, LunetUi.Labeled("Página", _pages), Dock.Top);
        preview.Children.Add(_preview);
        layout.Children.Add(_source.View);
        layout.Children.Add(preview);
        void Layout(bool wide)
        {
            layout.RowDefinitions = new RowDefinitions(wide ? "*" : "3*,2*");
            layout.ColumnDefinitions = new ColumnDefinitions(wide ? "1*,1*" : "*");
            Grid.SetRow(preview, wide ? 0 : 1);
            Grid.SetColumn(preview, wide ? 1 : 0);
        }
        Layout(false);
        root.SizeChanged += (_, e) => Layout(e.NewSize.Width >= 780);
        root.Children.Add(layout);
        Content = new Border { Child = root, Padding = new Thickness(LunetTokens.Space.M, 0) };

        _pages.SelectionChanged += (_, _) => ShowPage();
        _source.TextChanged += () =>
        {
            _packing?.Cancel();
            if (_built is not null) _status.Text = "Fonte alterada. Empacote novamente para atualizar as páginas.";
        };
        DetachedFromVisualTree += (_, _) => Release();
    }

    public static string NewPath(StudioAssetWorkspace storage)
    {
        int number = 1;
        while (storage.Exists($"Content/Atlases/atlas-{number}{ProjectAssetCatalog.AtlasPackingExtension}")) number++;
        return $"Content/Atlases/atlas-{number}{ProjectAssetCatalog.AtlasPackingExtension}";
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
        Release();
        _close();
        return true;
    }

    private void AddImage()
    {
        try
        {
            if (_assets.SelectedItem is not string path) throw new InvalidOperationException("Escolha uma imagem.");
            var doc = AtlasPacking.Parse(_source.Text);
            string stem = Path.GetFileNameWithoutExtension(path), name = stem;
            for (int i = 2; doc.Entries.Any(item => item.Name == name); i++) name = $"{stem}-{i}";
            doc.Entries = [.. doc.Entries, new AtlasEntry(name, path)];
            _source.Replace(0, _source.Text.Length, doc.ToJson(), 0);
            _status.Text = name + " adicionado.";
        }
        catch (Exception ex) when (Known(ex)) { _status.Text = ex.Message; }
    }

    private async Task Pack()
    {
        if (_packing is not null) return;
        using var operation = new CancellationTokenSource();
        _packing = operation;
        string text = _source.Text;
        var token = operation.Token;
        _status.Text = "Empacotando imagens…";
        try
        {
            var pages = await Task.Run(() => AtlasPacking.Parse(text)
                .Pack(path => _storage.ReadBytes("Content/" + path), token)
                .Select(page =>
                {
                    token.ThrowIfCancellationRequested();
                    return (Page: page, Png: PngEncoder.Rgba(page.Width, page.Height, page.Rgba));
                }).ToArray(), token);
            token.ThrowIfCancellationRequested();
            _packed = pages;
            _built = text;
            _pages.ItemsSource = pages.Select((p, i) => $"{i + 1} · {p.Page.Width} × {p.Page.Height} · {p.Page.Regions.Count} regiões").ToArray();
            _pages.SelectedIndex = 0;
            _status.Text = $"{pages.Length} página(s) prontas para exportar.";
        }
        catch (OperationCanceledException) { _status.Text = "Empacotamento cancelado."; }
        catch (Exception ex) when (Known(ex)) { _status.Text = ex.Message; }
        finally { _packing = null; }
    }

    private bool Save()
    {
        try
        {
            string text = _source.Text;
            if (text == _saved) return true;
            _ = AtlasPacking.Parse(text);
            CheckSource();
            _storage.WriteText(_path, text);
            _saved = text;
            _status.Text = "Fonte do atlas salva.";
            return true;
        }
        catch (Exception ex) when (Known(ex)) { _status.Text = ex.Message; return false; }
    }

    private void Export()
    {
        try
        {
            if (_packed.Length == 0 || _built != _source.Text) throw new InvalidOperationException("Empacote a fonte atual primeiro.");
            CheckSource();
            string stem = _path[..^ProjectAssetCatalog.AtlasPackingExtension.Length];
            var files = new List<(string Path, byte[] Bytes)> { (_path, Encoding.UTF8.GetBytes(_built)) };
            var index = new List<string>();
            for (int i = 0; i < _packed.Length; i++)
            {
                string png = $"{stem}-p{i + 1}.png";
                string page = $"{stem}-p{i + 1}.atlas.json";
                files.Add((png, _packed[i].Png));
                files.Add((page, _packed[i].Page.Metadata(ContentPath(png))));
                index.Add(ContentPath(page));
            }
            files.Add((stem + ".atlas-set.json", MakeIndex(index)));
            _storage.WriteBundle(files.ToArray());
            _saved = _built;
            _status.Text = $"{_packed.Length} página(s) exportadas.";
        }
        catch (Exception ex) when (Known(ex)) { _status.Text = ex.Message; }
    }

    private void CheckSource()
    {
        if ((_storage.Exists(_path) ? _storage.ReadText(_path) : null) != _saved)
            throw new IOException("A fonte mudou desde que foi aberta.");
    }

    private static byte[] MakeIndex(List<string> pages)
    {
        using var output = new MemoryStream();
        using (var writer = new Utf8JsonWriter(output))
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", 1);
            writer.WriteStartArray("pages");
            foreach (string page in pages) writer.WriteStringValue(page);
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        return output.ToArray();
    }

    private void ShowPage()
    {
        int i = _pages.SelectedIndex;
        if ((uint)i >= (uint)_packed.Length) return;
        using var stream = new MemoryStream(_packed[i].Png, writable: false);
        var next = new Bitmap(stream);
        _preview.Source = next;
        _bitmap?.Dispose();
        _bitmap = next;
    }

    private void Release()
    {
        _packing?.Cancel();
        _preview.Source = null;
        _bitmap?.Dispose();
        _bitmap = null;
        _packed = [];
    }

    private static string ContentPath(string path) => path.StartsWith("Content/", StringComparison.Ordinal) ? path[8..] : path;
    private static bool Known(Exception e) => e is InvalidDataException or IOException or UnauthorizedAccessException or
        ArgumentException or InvalidOperationException or NotSupportedException;
    private static Button Button(string text, Action action) => LunetUi.Button(text, ButtonKind.Ghost, null, action);
    private static void Add(DockPanel panel, Control item, Dock dock) { DockPanel.SetDock(item, dock); panel.Children.Add(item); }
}
