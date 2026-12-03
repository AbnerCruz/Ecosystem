using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Lunet.Client.Ui;
using Lunet.Content;
using Lunet.Core;
using Lunet.Studio.Animation;

namespace Lunet.Client.Views;

public sealed class AnimationStudioView : UserControl
{
    private readonly StudioAssetWorkspace _storage;
    private readonly string _path;
    private readonly Action _close;
    private readonly TimelineEditor _editor;
    private readonly Slider _time = new() { Minimum = 0, Maximum = 1 };
    private readonly TextBlock _value = LunetUi.Secondary("");
    private readonly TextBlock _notice = LunetUi.Secondary("");
    private readonly TextBox _name = Field("Nome do clip");
    private readonly TextBox _duration = Field("Duração em segundos");
    private readonly ComboBox _wrap = Choices<AnimationWrap>();
    private readonly ComboBox _tracks = new() { PlaceholderText = "Trilha" };
    private readonly ComboBox _keys = new() { PlaceholderText = "Chave" };
    private readonly TextBox _values = Field("Componentes numéricos separados por espaço");
    private readonly TextBox _seconds = Field("Tempo da chave em segundos");
    private readonly ComboBox _ease = Choices<Lunet.Ease>();
    private readonly CheckBox _step = new() { Content = "Degrau" };
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly TrackGraph _graph;
    private long _last;
    private double _elapsed;
    private bool _refreshing;
    private string? _savedSource;
    private readonly string? _unreadable;

    public AnimationStudioView(StudioAssetWorkspace storage, string path, Action close)
    {
        (_storage, _path, _close) = (storage, path, close);
        _savedSource = storage.Exists(path) ? storage.ReadText(path) : null;
        // A clip this Lunet cannot read (a newer version, a damaged file) opens as a notice, never a crash, and is
        // never overwritten: the file stays as it is for a newer Lunet or for fixing it in the code editor.
        try { _editor = new TimelineEditor(_savedSource ?? TimelineEditor.InitialJson); }
        catch (Exception e) when (e is InvalidDataException or System.Text.Json.JsonException or FormatException or ArgumentException)
        {
            _unreadable = e.Message;
            _editor = new TimelineEditor(TimelineEditor.InitialJson);
        }
        _graph = new TrackGraph(this) { MinHeight = 110, MaxHeight = 260 };
        var root = new DockPanel();
        var header = LunetUi.StudioHeader("Animação", path, CloseAction, Button("Salvar", () => Save()));
        AddDocked(root, header, Dock.Top);
        var transport = new WrapPanel();
        transport.Children.Add(Button("Reproduzir", Play));
        transport.Children.Add(Button("Pausar", _clock.Stop));
        transport.Children.Add(Button("Parar", () => { _clock.Stop(); SetTime(0); }));
        transport.Children.Add(Button("Avançar 1/60 s", () => { _clock.Stop(); SetTime(Math.Min(_time.Value + 1d / 60, _editor.Clip.Duration)); }));
        transport.Children.Add(Button("Desfazer", () => Edit(() => _editor.Undo())));
        transport.Children.Add(Button("Refazer", () => Edit(() => _editor.Redo())));
        AddDocked(root, transport, Dock.Top);
        Avalonia.Automation.AutomationProperties.SetName(_time, "Tempo do clip");
        AddDocked(root, _time, Dock.Top);
        AddDocked(root, _value, Dock.Top);
        AddDocked(root, _graph, Dock.Top);
        _notice.TextWrapping = TextWrapping.Wrap;
        AddDocked(root, _notice, Dock.Bottom);

        var controls = new StackPanel { Spacing = LunetTokens.Space.Xxs, Margin = new Thickness(LunetTokens.Space.S) };
        controls.Children.Add(new WrapPanel
        {
            Children = { _name, _duration, LunetUi.Labeled("Repetição", _wrap), Button("Aplicar clip", () => Edit(() =>
                _editor.Settings(_name.Text ?? "", Parse(_duration), Pick<AnimationWrap>(_wrap)))) }
        });
        var target = Field("ID do alvo");
        var property = Field("Propriedade");
        var type = Choices<AnimationValueType>();
        controls.Children.Add(new WrapPanel
        {
            Children = { target, property, LunetUi.Labeled("Tipo de valor", type), Button("Adicionar trilha", () => Edit(() =>
                _editor.AddTrack(target.Text ?? "", property.Text ?? "", Pick<AnimationValueType>(type)))) }
        });
        controls.Children.Add(new WrapPanel { Children = { LunetUi.Labeled("Trilha", _tracks), Button("Remover trilha", () => Edit(() => _editor.RemoveTrack(SelectedTrack()))) } });
        controls.Children.Add(new WrapPanel { Children = { LunetUi.Labeled("Chave", _keys), Button("Remover chave", () => Edit(() => _editor.RemoveKey(SelectedTrack(), Parse(_seconds)))) } });
        controls.Children.Add(new WrapPanel
        {
            Children =
            {
                _seconds, _values, LunetUi.Labeled("Curva", _ease), _step,
                Button("Usar cursor", () => { _seconds.Text = Number(_time.Value); FillValues(_time.Value); }),
                Button("Gravar chave", () => Edit(() => _editor.SetKey(SelectedTrack(), Parse(_seconds),
                    (_values.Text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                        .Select(s => (float)ParseNumber(s)).ToArray(),
                    _step.IsChecked == true, Pick<Lunet.Ease>(_ease))))
            }
        });
        var eventName = Field("Nome do evento");
        var payload = Field("Dados JSON opcionais");
        controls.Children.Add(new WrapPanel
        {
            Children = { eventName, payload, Button("Marcar evento no cursor", () => Edit(() =>
                _editor.AddEvent(_time.Value, eventName.Text ?? "", payload.Text ?? ""))) }
        });
        root.Children.Add(new ScrollViewer { Content = controls });
        Content = new Border { Child = root, Padding = new Thickness(LunetTokens.Space.M, 0) };

        _time.PropertyChanged += (_, change) =>
        {
            if (change.Property != Slider.ValueProperty) return;
            if (!_clock.IsEnabled) _elapsed = _time.Value;
            Sample();
        };
        _tracks.SelectionChanged += (_, _) => { if (!_refreshing) RefreshKeys(); };
        _keys.SelectionChanged += (_, _) =>
        {
            if (_refreshing || _keys.SelectedItem is not double seconds) return;
            _clock.Stop();
            SetTime(seconds);
            _seconds.Text = Number(seconds);
            FillValues(seconds);
            var curve = _editor.KeyCurve(_tracks.SelectedIndex, seconds);
            _step.IsChecked = curve.Step;
            _ease.SelectedItem = curve.Ease;
        };
        _clock.Tick += (_, _) =>
        {
            long now = Stopwatch.GetTimestamp();
            _elapsed += Stopwatch.GetElapsedTime(_last, now).TotalSeconds;
            _last = now;
            _time.Value = _editor.Clip.LocalTime(_elapsed);
            if (_editor.Clip.Wrap == AnimationWrap.Once && _elapsed >= _editor.Clip.Duration) _clock.Stop();
        };
        DetachedFromVisualTree += (_, _) => _clock.Stop();
        Refresh();
        if (_unreadable is not null)
        {
            transport.IsEnabled = false; controls.IsEnabled = false; _time.IsEnabled = false;
            _notice.Text = "Este clip não pôde ser aberto: " + _unreadable + " O arquivo foi preservado sem mudanças.";
        }
    }

    public static string NewPath(StudioAssetWorkspace storage)
    {
        int n = 1;
        while (storage.Exists($"Content/Animations/clip-{n}{ProjectAssetCatalog.AnimationExtension}")) n++;
        return $"Content/Animations/clip-{n}{ProjectAssetCatalog.AnimationExtension}";
    }

    public bool Close()
    {
        if (!Save()) return false;
        _clock.Stop();
        _close();
        return true;
    }

    private void CloseAction() => Close();

    private bool Save()
    {
        try
        {
            if (_unreadable is not null || _savedSource == _editor.Source) return true; // never overwrite what was not read
            string? onDisk = _storage.Exists(_path) ? _storage.ReadText(_path) : null;
            if (onDisk != _savedSource)
            {
                _notice.Text = "O arquivo mudou desde que foi aberto. Reabra a versão atual antes de salvar.";
                return false;
            }
            _storage.WriteText(_path, _editor.Source);
            _savedSource = _editor.Source;
            _notice.Text = "Salvo em " + _path;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _notice.Text = e.Message;
            return false;
        }
    }

    private void Edit(Action action)
    {
        try
        {
            action();
            Refresh();
            _notice.Text = "";
        }
        catch (Exception e) when (e is ArgumentException or InvalidDataException or FormatException or System.Text.Json.JsonException or InvalidOperationException)
        {
            _notice.Text = e.Message;
        }
    }

    private void Refresh()
    {
        _clock.Stop();
        _refreshing = true;
        _name.Text = _editor.Clip.Name;
        _duration.Text = Number(_editor.Clip.Duration);
        _wrap.SelectedItem = _editor.Clip.Wrap;
        int selected = _tracks.SelectedIndex;
        _tracks.ItemsSource = _editor.Clip.Tracks.Select(track => $"{track.Target} · {track.Property}").ToArray();
        if (_editor.Clip.Tracks.Count > 0) _tracks.SelectedIndex = Math.Clamp(selected, 0, _editor.Clip.Tracks.Count - 1);
        _time.Maximum = _editor.Clip.Duration;
        _refreshing = false;
        RefreshKeys();
    }

    private void RefreshKeys()
    {
        _keys.ItemsSource = _tracks.SelectedIndex >= 0 ? _editor.KeyTimes(_tracks.SelectedIndex) : [];
        _seconds.Text = Number(_time.Value);
        FillValues(_time.Value);
        Sample();
    }

    private void FillValues(double seconds)
    {
        if (_tracks.SelectedIndex < 0) return;
        var track = _editor.Clip.Tracks[_tracks.SelectedIndex];
        Vector4 value = track.Sample(seconds);
        var components = track.Kind switch
        {
            AnimationValueType.Vector2 => 2,
            AnimationValueType.Vector3 => 3,
            AnimationValueType.Vector4 or AnimationValueType.Quaternion => 4,
            _ => 1
        };
        _values.Text = string.Join(' ', Enumerable.Range(0, components).Select(i => Number(value[i])));
    }

    private void Sample()
    {
        int slot = _tracks.SelectedIndex;
        _value.Text = slot < 0 || slot >= _editor.Clip.Tracks.Count ? $"{_time.Value:0.###} s" :
            $"{_time.Value:0.###} s   {_editor.Clip.Tracks[slot].Sample(_time.Value)}";
        _graph.InvalidateVisual();
    }

    private void SetTime(double seconds) { _elapsed = seconds; _time.Value = seconds; }
    private void Play() { _last = Stopwatch.GetTimestamp(); _clock.Start(); }
    private int SelectedTrack() => _tracks.SelectedIndex >= 0 ? _tracks.SelectedIndex : throw new InvalidOperationException("Selecione a trilha.");
    private static double Parse(TextBox box) => ParseNumber(box.Text ?? "");
    private static double ParseNumber(string text) => double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out double value)
        ? value : double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
    private static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    private static string Number(float value) => value.ToString("R", CultureInfo.InvariantCulture);
    private static T Pick<T>(ComboBox box) => (T)box.SelectedItem!;
    private static ComboBox Choices<T>() where T : struct, Enum => new() { ItemsSource = Enum.GetValues<T>(), SelectedIndex = 0 };
    private static TextBox Field(string placeholder) => new() { UseFloatingPlaceholder = true, MinHeight = 56, PlaceholderText = placeholder, MinWidth = 100 };
    private static Button Button(string name, Action execute) => LunetUi.Button(name, ButtonKind.Secondary, null, execute);

    private static void AddDocked(DockPanel panel, Control child, Dock dock)
    {
        DockPanel.SetDock(child, dock);
        panel.Children.Add(child);
    }

    private sealed class TrackGraph(AnimationStudioView owner) : Control
    {
        private readonly Pen _curve = new(LunetTokens.Brush(LunetTokens.Color.Primary), 1.5);
        private readonly Pen _cursor = new(LunetTokens.Brush(LunetTokens.Color.Info), 1.5);

        public override void Render(DrawingContext context)
        {
            var size = Bounds.Size;
            context.FillRectangle(LunetTokens.Brush(LunetTokens.Color.Stage), new Rect(size));
            var clip = owner._editor.Clip;
            int slot = owner._tracks.SelectedIndex;
            if (slot < 0 || slot >= clip.Tracks.Count || size.Width <= 0 || size.Height <= 0) return;
            var track = clip.Tracks[slot];
            Span<float> samples = stackalloc float[97];
            double min = double.PositiveInfinity, max = double.NegativeInfinity;
            for (int i = 0; i < samples.Length; i++)
            {
                float value = samples[i] = track.Sample(clip.Duration * i / (samples.Length - 1)).X;
                min = Math.Min(min, value);
                max = Math.Max(max, value);
            }
            double PointY(float v) => max - min <= 1e-10 ? size.Height / 2 :
                8 + (1 - (v - min) / (max - min)) * Math.Max(1, size.Height - 16);
            for (int i = 1; i < samples.Length; i++)
                context.DrawLine(_curve, new Point(size.Width * (i - 1) / (samples.Length - 1), PointY(samples[i - 1])),
                    new Point(size.Width * i / (samples.Length - 1), PointY(samples[i])));
            double x = size.Width * owner._time.Value / clip.Duration;
            context.DrawLine(_cursor, new Point(x, 0), new Point(x, size.Height));
        }
    }
}
