using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Lunet.Client.Ui;
using Lunet.Content;
using Lunet.Core;
using Lunet.Studio.Animation;

namespace Lunet.Client.Views;

/// <summary>
/// Animation Studio as a timeline tool (owner, 02/12): the curves and the dope sheet take the screen, the playhead is
/// dragged on the ruler, keys are diamonds you tap and drag in time, and their values are dragged on the curve. Clip,
/// tracks, the exact key and events live in a collapsible sheet; the JSON stays a file, never the editing surface.
/// </summary>
public sealed class AnimationStudioView : UserControl, ISaveable
{
    private const double Frame = 1d / 60;
    private readonly StudioAssetWorkspace _storage;
    private readonly string _path;
    private readonly Action _close;
    private readonly TimelineEditor _editor;
    private readonly TextBlock _state = LunetUi.Text("", LunetTokens.Type.Caption, LunetTokens.Color.TextTertiary);
    private readonly TextBlock _readout = LunetUi.Text("", LunetTokens.Type.Caption, LunetTokens.Color.TextSecondary);
    private readonly TextBlock _notice = LunetUi.Secondary("");
    private readonly StudioSheet _sheet = new() { Name = "AnimationSheet" };
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly CurveView _curves;
    private readonly TimelineView _timeline;
    private readonly Button _playButton, _undoButton, _redoButton;
    private readonly string? _unreadable;
    private string? _savedSource;
    private long _last;
    private double _elapsed;
    private double _time;
    private int _track = -1;
    private double? _key;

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
        if (_editor.Clip.Tracks.Count > 0) _track = 0;

        _undoButton = LunetUi.IconButton(LunetIcons.Undo, "Desfazer", () => Edit(() => _editor.Undo()), LunetTokens.Color.TextSecondary);
        _redoButton = LunetUi.IconButton(LunetIcons.Redo, "Refazer", () => Edit(() => _editor.Redo()), LunetTokens.Color.TextSecondary);
        var save = LunetUi.IconButton(LunetIcons.Check, "Salvar", () => Save(), LunetTokens.Color.TextSecondary);
        var top = StudioKit.TopBar("Animação", path, () => Close(), _state, _undoButton, _redoButton, save);

        _curves = new CurveView(this) { ClipToBounds = true, Name = "AnimationCurves" };
        AutomationProperties.SetName(_curves, "Curvas da trilha: arraste uma chave para mudar o valor");
        _timeline = new TimelineView(this) { Name = "AnimationTimeline" };
        AutomationProperties.SetName(_timeline, "Linha do tempo: arraste a régua para o tempo, as chaves para movê-las");

        _playButton = LunetUi.IconButton(LunetIcons.Play, "Reproduzir", TogglePlay, LunetTokens.Color.Primary);
        _playButton.Name = "AnimationPlay";
        var transport = StudioKit.Floating(
            LunetUi.IconButton(LunetIcons.Back, "Chave anterior", () => Jump(-1)),
            _playButton,
            LunetUi.IconButton(LunetIcons.Step, "Avançar um quadro", () => { Pause(); SetTime(Math.Min(_time + Frame, Duration)); }),
            LunetUi.IconButton(LunetIcons.ChevronRight, "Próxima chave", () => Jump(1)),
            LunetUi.IconButton(LunetIcons.Stop, "Voltar ao início", () => { Pause(); SetTime(0); }));
        transport.HorizontalAlignment = HorizontalAlignment.Right;
        transport.VerticalAlignment = VerticalAlignment.Top;
        _readout.Margin = new Thickness(LunetTokens.Space.M, LunetTokens.Space.M);
        _readout.FontFamily = LunetTokens.MonoFont;
        _notice.Margin = new Thickness(LunetTokens.Space.M, LunetTokens.Space.S);
        _notice.TextWrapping = TextWrapping.Wrap;
        _notice.VerticalAlignment = VerticalAlignment.Bottom;

        _sheet.Add("Chave", KeyPage);
        _sheet.Add("Clip", ClipPage);
        _sheet.Add("Trilhas", TracksPage);
        _sheet.Add("Eventos", EventsPage);
        _sheet.VerticalAlignment = VerticalAlignment.Bottom;
        _sheet.PropertyChanged += (_, e) => { if (e.Property == HeightProperty) _curves?.InvalidateVisual(); };

        // Apagar last (and after a Gap): on phones the strip parks it in «⋮», away from Nova chave.
        var tools = StudioKit.Strip(
            StudioKit.Tool(LunetIcons.Star, "Nova chave", AddKeyAtPlayhead, "AnimationAddKey"),
            StudioKit.Gap(),
            StudioKit.Tool(LunetIcons.Plus, "Trilha", () => _sheet.Open("Trilhas"), "AnimationTracks"),
            StudioKit.Tool(LunetIcons.Pulse, "Evento", () => _sheet.Open("Eventos"), "AnimationEvents"),
            StudioKit.Tool(LunetIcons.Fit, "Clip", () => _sheet.Open("Clip"), "AnimationClipSettings"),
            StudioKit.Gap(),
            StudioKit.DestructiveTool("Apagar", DeleteKey, "AnimationDeleteKey"));

        // The curves are the stage; the sheet floats over them, so opening it never shifts the timeline under the finger.
        var stage = new Panel { Children = { _curves, _readout, transport, _notice, _sheet } };
        var timelineScroll = new ScrollViewer
        {
            Content = _timeline, MaxHeight = TimelineView.Ruler + TimelineView.Row * 4.5,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };
        var work = new DockPanel();
        DockPanel.SetDock(tools, Dock.Bottom);
        work.Children.Add(tools);
        DockPanel.SetDock(timelineScroll, Dock.Bottom);
        work.Children.Add(timelineScroll);
        work.Children.Add(stage);
        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        root.Children.Add(work);
        root.SizeChanged += (_, e) => _sheet.OpenHeight = Math.Clamp(e.NewSize.Height * 0.36, 180, 340);
        Content = root;
        Background = LunetTokens.Brush(LunetTokens.Color.Background);

        _clock.Tick += (_, _) =>
        {
            long now = Stopwatch.GetTimestamp();
            _elapsed += Stopwatch.GetElapsedTime(_last, now).TotalSeconds;
            _last = now;
            _time = _editor.Clip.LocalTime(_elapsed);
            if (_editor.Clip.Wrap == AnimationWrap.Once && _elapsed >= Duration) Pause();
            Redraw();
        };
        DetachedFromVisualTree += (_, _) => _clock.Stop();
        Redraw();
        if (_unreadable is not null)
        {
            work.IsEnabled = false;
            _undoButton.IsEnabled = _redoButton.IsEnabled = false;
            _notice.Text = "Este clip não pôde ser aberto: " + _unreadable + " O arquivo foi preservado sem mudanças.";
        }
    }

    public static string NewPath(StudioAssetWorkspace storage)
    {
        int n = 1;
        while (storage.Exists($"Content/Animations/clip-{n}{ProjectAssetCatalog.AnimationExtension}")) n++;
        return $"Content/Animations/clip-{n}{ProjectAssetCatalog.AnimationExtension}";
    }

    /// <summary>The playhead in seconds (tests and the sheet move it; the ruler is the touch path).</summary>
    public double Time { get => _time; set { Pause(); SetTime(value); } }

    public int SelectedTrack => _track;
    public string Source => _editor.Source;
    public double? SelectedKey => _key;

    /// <summary>Where a key's diamond is drawn on the timeline, in view coordinates (for tests and accessibility).</summary>
    public Point? KeyPoint(int track, double seconds) =>
        _timeline.IsVisible && track < _editor.Clip.Tracks.Count ? _timeline.TranslatePoint(_timeline.Diamond(track, seconds), this) : null;

    /// <summary>Where a key's first value sits on the curve view.</summary>
    public Point? CurvePoint(int track, double seconds, int component = 0)
    {
        if (track != _track) return null;
        var value = _editor.Clip.Tracks[track].Sample(seconds);
        return _curves.TranslatePoint(_curves.Pixel(seconds, value[component]), this);
    }

    string ISaveable.DocumentPath => _path;
    bool ISaveable.IsDirty => _unreadable is null && _savedSource != _editor.Source;
    bool ISaveable.TrySave(out string? error)
    {
        var saved = Save();
        error = saved ? null : _notice.Text;
        return saved;
    }

    public bool Close()
    {
        if (!Save()) return false;
        _clock.Stop();
        _close();
        return true;
    }

    private double Duration => Math.Max(_editor.Clip.Duration, 1e-6);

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
            MarkState();
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _notice.Text = e.Message;
            return false;
        }
    }

    private bool Edit(Action action)
    {
        try
        {
            action();
            _notice.Text = "";
            if (_track >= _editor.Clip.Tracks.Count) _track = _editor.Clip.Tracks.Count - 1;
            if (_track < 0 && _editor.Clip.Tracks.Count > 0) _track = 0;
            if (_key is double k && (_track < 0 || !_editor.KeyTimes(_track).Contains(k))) _key = null;
            _time = Math.Min(_time, _editor.Clip.Duration);
            _sheet.Refresh();
            Redraw();
            return true;
        }
        catch (Exception e) when (e is ArgumentException or InvalidDataException or FormatException or System.Text.Json.JsonException or InvalidOperationException or IndexOutOfRangeException)
        {
            _notice.Text = e.Message;
            return false;
        }
    }

    private void MarkState()
    {
        bool dirty = _savedSource != _editor.Source;
        _state.Text = dirty ? "● não salvo" : _savedSource is null ? "novo" : "salvo";
        _undoButton.IsEnabled = _unreadable is null;
        _redoButton.IsEnabled = _unreadable is null;
    }

    private void Redraw()
    {
        MarkState();
        var clip = _editor.Clip;
        string value = _track >= 0 && _track < clip.Tracks.Count ? "   " + Format(clip.Tracks[_track], clip.Tracks[_track].Sample(_time)) : "";
        _readout.Text = $"{_time:0.000} s / {clip.Duration:0.###} s" + (value.Length > 0 ? "\n" + value.Trim() : "");
        if (clip.Tracks.Count == 0 && _unreadable is null)
            _notice.Text = string.IsNullOrEmpty(_notice.Text) ? "Sem trilhas. Toque em Trilha para animar uma propriedade." : _notice.Text;
        else if (_notice.Text?.StartsWith("Sem trilhas", StringComparison.Ordinal) == true) _notice.Text = "";
        _timeline.Height = TimelineView.Ruler + TimelineView.Row * Math.Max(1, clip.Tracks.Count);
        _timeline.InvalidateVisual();
        _curves.InvalidateVisual();
    }

    private void SetTime(double seconds)
    {
        _time = Math.Clamp(seconds, 0, _editor.Clip.Duration);
        _elapsed = _time;
        Redraw();
    }

    private void TogglePlay()
    {
        if (_clock.IsEnabled) { Pause(); return; }
        if (_editor.Clip.Wrap == AnimationWrap.Once && _time >= _editor.Clip.Duration) SetTime(0);
        _elapsed = _time;
        _last = Stopwatch.GetTimestamp();
        _clock.Start();
        SetPlayIcon(true);
    }

    private void Pause()
    {
        _clock.Stop();
        SetPlayIcon(false);
    }

    private void SetPlayIcon(bool playing)
    {
        _playButton.Content = LunetIcons.Create(playing ? LunetIcons.Pause : LunetIcons.Play, LunetTokens.Color.Primary, 20);
        AutomationProperties.SetName(_playButton, playing ? "Pausar" : "Reproduzir");
    }

    private void Jump(int direction)
    {
        Pause();
        var times = _editor.Clip.Tracks.Select((_, i) => _editor.KeyTimes(i)).SelectMany(t => t).Distinct().Order().ToArray();
        double? next = direction > 0 ? times.Where(t => t > _time + 1e-9).Cast<double?>().FirstOrDefault()
            : times.Where(t => t < _time - 1e-9).Cast<double?>().LastOrDefault();
        if (next is double t2) { SetTime(t2); if (_track >= 0 && _editor.KeyTimes(_track).Contains(t2)) SelectKey(_track, t2); }
    }

    private void SelectTrack(int track)
    {
        _track = track;
        if (_key is double k && !_editor.KeyTimes(track).Contains(k)) _key = null;
        _sheet.Refresh();
        Redraw();
    }

    private void SelectKey(int track, double seconds)
    {
        _track = track;
        _key = seconds;
        _sheet.Open("Chave");
        Redraw();
    }

    /// <summary>Records the current (interpolated) value at the playhead: the key starts where the curve already is.</summary>
    private void AddKeyAtPlayhead()
    {
        if (_track < 0) { _notice.Text = "Crie uma trilha antes de gravar chaves."; _sheet.Open("Trilhas"); return; }
        double at = Math.Round(_time / Frame) * Frame;
        var track = _editor.Clip.Tracks[_track];
        var values = Components(track, track.Sample(at));
        if (Edit(() => _editor.SetKey(_track, at, values, false, Lunet.Ease.Linear))) SelectKey(_track, at);
    }

    private void DeleteKey()
    {
        if (_track < 0 || _key is not double k) { _notice.Text = "Toque numa chave da linha do tempo para selecioná-la."; return; }
        if (_editor.KeyTimes(_track).Count <= 1) { _notice.Text = "Uma trilha precisa de ao menos uma chave. Apague a trilha em Trilhas."; return; }
        Edit(() => _editor.RemoveKey(_track, k));
    }

    private void MoveKey(int track, double from, double to, float[] values)
    {
        to = Math.Clamp(Math.Round(to / Frame) * Frame, 0, _editor.Clip.Duration);
        if (to != from && _editor.KeyTimes(track).Contains(to)) to = from; // never drop a key on another one
        if (Edit(() => _editor.MoveKey(track, from, to, values))) SelectKey(track, to);
    }

    // ── Sheet pages ─────────────────────────────────────────────────────────────────────────────────────────────

    private Control KeyPage()
    {
        var page = new StackPanel { Spacing = 2 };
        if (_track < 0) { page.Children.Add(LunetUi.Secondary("Sem trilha selecionada.")); return page; }
        var track = _editor.Clip.Tracks[_track];
        double at = _key ?? Math.Round(_time / Frame) * Frame;
        var seconds = Field("Tempo da chave em segundos", Number(at));
        var values = Field("Componentes numéricos separados por espaço",
            string.Join(' ', Components(track, track.Sample(at)).Select(v => Number(v))));
        var curve = _key is double k ? _editor.KeyCurve(_track, k) : (Step: false, Ease: Lunet.Ease.Linear);
        var ease = new ComboBox { ItemsSource = Enum.GetValues<Lunet.Ease>(), SelectedItem = curve.Ease, HorizontalAlignment = HorizontalAlignment.Stretch };
        var step = new ToggleSwitch { IsChecked = curve.Step, OnContent = "Degrau", OffContent = "Contínua" };
        page.Children.Add(LunetUi.Text($"{track.Target} · {track.Property}", LunetTokens.Type.Label, LunetTokens.Color.TextPrimary, FontWeight.SemiBold));
        page.Children.Add(StudioKit.Property("Tempo (s)", seconds));
        page.Children.Add(StudioKit.Property(Axes(track), values));
        page.Children.Add(StudioKit.Property("Curva", ease));
        page.Children.Add(StudioKit.Property("Interpolação", step));
        page.Children.Add(new WrapPanel
        {
            Children =
            {
                Button("Gravar chave", () =>
                {
                    double target = ParseNumber(seconds.Text ?? "");
                    var parsed = (values.Text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(s => (float)ParseNumber(s)).ToArray();
                    if (_key is double from && from != target)
                    {
                        if (Edit(() => { _editor.MoveKey(_track, from, target, parsed); _editor.SetKey(_track, target, parsed, step.IsChecked == true, Pick(ease)); }))
                            SelectKey(_track, target);
                    }
                    else if (Edit(() => _editor.SetKey(_track, target, parsed, step.IsChecked == true, Pick(ease)))) SelectKey(_track, target);
                }),
                Button("Usar cursor", () => { seconds.Text = Number(Math.Round(_time / Frame) * Frame); values.Text = string.Join(' ', Components(track, track.Sample(_time)).Select(v => Number(v))); }),
            }
        });
        return page;
    }

    private Control ClipPage()
    {
        var clip = _editor.Clip;
        var name = Field("Nome do clip", clip.Name);
        var duration = Field("Duração em segundos", Number(clip.Duration));
        var wrap = new ComboBox { ItemsSource = Enum.GetValues<AnimationWrap>(), SelectedItem = clip.Wrap, HorizontalAlignment = HorizontalAlignment.Stretch };
        return new StackPanel
        {
            Spacing = 2,
            Children =
            {
                StudioKit.Property("Nome", name),
                StudioKit.Property("Duração (s)", duration),
                StudioKit.Property("Repetição", wrap),
                Button("Aplicar clip", () => Edit(() => _editor.Settings(name.Text ?? "", ParseNumber(duration.Text ?? ""), Pick<AnimationWrap>(wrap)))),
            }
        };
    }

    private Control TracksPage()
    {
        var page = new StackPanel { Spacing = 2 };
        var clip = _editor.Clip;
        for (int i = 0; i < clip.Tracks.Count; i++)
        {
            int index = i;
            var track = clip.Tracks[i];
            var select = new Button
            {
                Content = LunetUi.Text($"{track.Target} · {track.Property}   {track.Kind}", LunetTokens.Type.Label,
                    i == _track ? LunetTokens.Color.TextPrimary : LunetTokens.Color.TextSecondary, i == _track ? FontWeight.SemiBold : FontWeight.Normal),
                Background = LunetTokens.Brush(i == _track ? LunetTokens.Color.PrimarySoft : "#00000000"), MinHeight = LunetTokens.MinTouch,
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
            };
            AutomationProperties.SetName(select, $"Trilha {track.Target} {track.Property}");
            select.Click += (_, _) => SelectTrack(index);
            var remove = LunetUi.IconButton(LunetIcons.Trash, $"Apagar trilha {track.Target} {track.Property}", () => Edit(() => _editor.RemoveTrack(index)), LunetTokens.Color.TextSecondary);
            var row = new DockPanel();
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(remove);
            row.Children.Add(select);
            page.Children.Add(row);
        }
        var target = Field("ID do alvo", "");
        var property = Field("Propriedade", "");
        var kind = new ComboBox { ItemsSource = Enum.GetValues<AnimationValueType>(), SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        page.Children.Add(LunetUi.Text("Nova trilha", LunetTokens.Type.Caption, LunetTokens.Color.TextTertiary));
        page.Children.Add(StudioKit.Property("Alvo", target));
        page.Children.Add(StudioKit.Property("Propriedade", property));
        page.Children.Add(StudioKit.Property("Valor", kind));
        page.Children.Add(Button("Adicionar trilha", () =>
        {
            int before = _editor.Clip.Tracks.Count;
            if (Edit(() => _editor.AddTrack(target.Text ?? "", property.Text ?? "", Pick<AnimationValueType>(kind))) && _editor.Clip.Tracks.Count > before)
                SelectTrack(_editor.Clip.Tracks.Count - 1);
        }));
        return page;
    }

    private Control EventsPage()
    {
        var page = new StackPanel { Spacing = 2 };
        foreach (var e in _editor.Clip.EventsBetween(-1, _editor.Clip.Duration + 1))
            page.Children.Add(LunetUi.Secondary($"{e.Seconds:0.###} s · {e.Name}"));
        var name = Field("Nome do evento", "");
        var payload = Field("Dados JSON opcionais", "");
        page.Children.Add(StudioKit.Property("Nome", name));
        page.Children.Add(StudioKit.Property("Dados", payload));
        page.Children.Add(Button("Marcar evento no cursor", () => Edit(() => _editor.AddEvent(_time, name.Text ?? "", payload.Text ?? ""))));
        return page;
    }

    // ── Helpers ──────────────────────────────────────────────────────────────────────────────────────────────────

    private static int Count(AnimationValueType kind) => kind switch
    {
        AnimationValueType.Vector2 => 2,
        AnimationValueType.Vector3 => 3,
        AnimationValueType.Vector4 or AnimationValueType.Quaternion => 4,
        _ => 1
    };
    private static float[] Components(AnimationTrack track, Vector4 value) => Enumerable.Range(0, Count(track.Kind)).Select(i => value[i]).ToArray();
    private static string Axes(AnimationTrack track) => Count(track.Kind) switch { 1 => "Valor", 2 => "X Y", 3 => "X Y Z", _ => "X Y Z W" };
    private static string Format(AnimationTrack track, Vector4 value)
    {
        var parts = Components(track, value).Select(v => v.ToString("0.###", CultureInfo.InvariantCulture)).ToArray();
        return parts.Length == 1 ? parts[0] : string.Join("  ", parts.Select((v, i) => "XYZW"[i] + " " + v));
    }
    private static double ParseNumber(string text) => double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out double value)
        ? value : double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
    private static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    private static string Number(float value) => value.ToString("R", CultureInfo.InvariantCulture);
    private static T Pick<T>(ComboBox box) => (T)box.SelectedItem!;
    private static Lunet.Ease Pick(ComboBox box) => (Lunet.Ease)box.SelectedItem!;
    private static TextBox Field(string placeholder, string text) => new() { PlaceholderText = placeholder, Text = text, MinHeight = LunetTokens.MinTouch };
    private static Button Button(string name, Action execute) => LunetUi.Button(name, ButtonKind.Secondary, null, execute);

    private static readonly string[] ComponentColors = [LunetTokens.Color.Danger, LunetTokens.Color.Success, LunetTokens.Color.Info, LunetTokens.Color.Warning];

    // ── Dope sheet: ruler + one row per track ──────────────────────────────────────────────────────────────────

    private sealed class TimelineView : Control
    {
        public const double Ruler = 32, Row = 48, Label = 108, Pad = 16;
        private readonly AnimationStudioView _owner;
        private readonly Pen _tick = new(LunetTokens.Brush(LunetTokens.Color.Border), 1);
        private readonly Pen _head = new(LunetTokens.Brush(LunetTokens.Color.Primary), 2);
        private readonly Pen _diamondEdge = new(LunetTokens.Brush(LunetTokens.Color.Background), 1.5);
        private readonly Pen _selectedEdge = new(LunetTokens.Brush(LunetTokens.Color.TextPrimary), 2);
        private (int Track, double From, double At)? _drag;
        private bool _scrub;

        public TimelineView(AnimationStudioView owner)
        {
            _owner = owner;
            PointerPressed += OnPressed;
            PointerMoved += OnMoved;
            PointerReleased += OnReleased;
            PointerCaptureLost += (_, _) => { _drag = null; _scrub = false; InvalidateVisual(); };
        }

        private double Width0 => Math.Max(1, Bounds.Width - Label - Pad * 2);
        public double X(double seconds) => Label + Pad + seconds / _owner.Duration * Width0;
        private double Seconds(double x) => Math.Clamp((x - Label - Pad) / Width0 * _owner.Duration, 0, _owner._editor.Clip.Duration);
        public Point Diamond(int track, double seconds) => new(X(seconds), Ruler + Row * track + Row / 2);

        private void OnPressed(object? sender, PointerPressedEventArgs e)
        {
            var p = e.GetPosition(this);
            if (p.Y < Ruler) { _scrub = true; _owner.Time = Seconds(p.X); }
            else
            {
                int track = (int)((p.Y - Ruler) / Row);
                if (track >= _owner._editor.Clip.Tracks.Count) return;
                if (p.X < Label) { _owner.SelectTrack(track); e.Handled = true; return; }
                // The nearest diamond within a finger's reach; otherwise the tap scrubs and picks the row.
                var hit = _owner._editor.KeyTimes(track).Select(t => (t, d: Math.Abs(X(t) - p.X))).Where(h => h.d <= 22)
                    .OrderBy(h => h.d).Select(h => (double?)h.t).FirstOrDefault();
                if (hit is double key) { _owner.SelectKey(track, key); _drag = (track, key, key); }
                else { _owner.SelectTrack(track); _scrub = true; _owner.Time = Seconds(p.X); }
            }
            e.Pointer.Capture(this);
            e.Handled = true;
        }

        private void OnMoved(object? sender, PointerEventArgs e)
        {
            var p = e.GetPosition(this);
            if (_scrub) _owner.Time = Seconds(p.X);
            else if (_drag is { } d) { _drag = d with { At = Math.Round(Seconds(p.X) / Frame) * Frame }; InvalidateVisual(); }
        }

        private void OnReleased(object? sender, PointerReleasedEventArgs e)
        {
            // Read the drag before releasing the capture: CaptureLost clears it.
            var drag = _drag;
            _drag = null;
            _scrub = false;
            e.Pointer.Capture(null);
            if (drag is { } d && Math.Abs(d.At - d.From) > 1e-9)
            {
                var track = _owner._editor.Clip.Tracks[d.Track];
                _owner.MoveKey(d.Track, d.From, d.At, Components(track, track.Sample(d.From)));
            }
            InvalidateVisual();
        }

        public override void Render(DrawingContext context)
        {
            var clip = _owner._editor.Clip;
            context.FillRectangle(LunetTokens.Brush(LunetTokens.Color.Surface), new Rect(Bounds.Size));
            context.FillRectangle(LunetTokens.Brush(LunetTokens.Color.BackgroundSubtle), new Rect(0, 0, Bounds.Width, Ruler));
            // Ruler: a tick per tenth, a label per second (or per tenth on short clips).
            double step = clip.Duration <= 1.5 ? 0.25 : clip.Duration <= 6 ? 1 : Math.Ceiling(clip.Duration / 6);
            for (double t = 0; t <= clip.Duration + 1e-9; t += step / 4)
            {
                bool major = Math.Abs(t / step - Math.Round(t / step)) < 1e-6;
                double x = X(t);
                context.DrawLine(_tick, new Point(x, major ? Ruler - 12 : Ruler - 6), new Point(x, major ? Bounds.Height : Ruler));
                if (major)
                    context.DrawText(Text(t.ToString("0.##", CultureInfo.InvariantCulture) + "s", LunetTokens.Color.TextTertiary, 10), new Point(x + 3, 4));
            }
            for (int i = 0; i < clip.Tracks.Count; i++)
            {
                var track = clip.Tracks[i];
                double y = Ruler + Row * i;
                if (i == _owner._track) context.FillRectangle(LunetTokens.Brush(LunetTokens.Color.PrimarySoft), new Rect(0, y, Bounds.Width, Row));
                context.DrawLine(_tick, new Point(0, y + Row), new Point(Bounds.Width, y + Row));
                context.DrawText(Text(track.Target, i == _owner._track ? LunetTokens.Color.TextPrimary : LunetTokens.Color.TextSecondary, 12, Label - 12), new Point(10, y + 7));
                context.DrawText(Text(track.Property, LunetTokens.Color.TextTertiary, 11, Label - 12), new Point(10, y + 25));
                var times = _owner._editor.KeyTimes(i);
                for (int k = 1; k < times.Count; k++) // a hold bar between keys, as in a dope sheet
                    context.FillRectangle(LunetTokens.Brush(LunetTokens.Color.Hairline), new Rect(X(times[k - 1]), y + Row / 2 - 2, X(times[k]) - X(times[k - 1]), 4));
                foreach (double t in times)
                {
                    double at = _drag is { } d && d.Track == i && d.From == t ? d.At : t;
                    bool selected = i == _owner._track && _owner._key == t;
                    var (step2, _) = _owner._editor.KeyCurve(i, t);
                    DrawKey(context, new Point(X(at), y + Row / 2), selected, step2);
                }
            }
            foreach (var e in clip.EventsBetween(-1, clip.Duration + 1))
                context.DrawRectangle(LunetTokens.Brush(LunetTokens.Color.Warning), null, new Rect(X(e.Seconds) - 3, Ruler - 6, 6, 6));
            context.FillRectangle(LunetTokens.Brush(LunetTokens.Color.Hairline), new Rect(Label, Ruler, 1, Math.Max(0, Bounds.Height - Ruler)));
            double head = X(_owner._time);
            context.DrawLine(_head, new Point(head, 0), new Point(head, Bounds.Height));
            var cap = new StreamGeometry();
            using (var g = cap.Open()) { g.BeginFigure(new Point(head - 6, 0), true); g.LineTo(new Point(head + 6, 0)); g.LineTo(new Point(head, 9)); g.EndFigure(true); }
            context.DrawGeometry(LunetTokens.Brush(LunetTokens.Color.Primary), null, cap);
        }

        private void DrawKey(DrawingContext context, Point c, bool selected, bool step)
        {
            double r = selected ? 8 : 6.5;
            var shape = new StreamGeometry();
            using (var g = shape.Open())
            {
                // A diamond for a smooth key, a square for a step (hold) key: the shape tells it, not only colour.
                if (step) { g.BeginFigure(new Point(c.X - r * .8, c.Y - r * .8), true); g.LineTo(new Point(c.X + r * .8, c.Y - r * .8)); g.LineTo(new Point(c.X + r * .8, c.Y + r * .8)); g.LineTo(new Point(c.X - r * .8, c.Y + r * .8)); }
                else { g.BeginFigure(new Point(c.X, c.Y - r), true); g.LineTo(new Point(c.X + r, c.Y)); g.LineTo(new Point(c.X, c.Y + r)); g.LineTo(new Point(c.X - r, c.Y)); }
                g.EndFigure(true);
            }
            context.DrawGeometry(LunetTokens.Brush(selected ? LunetTokens.Color.Primary : LunetTokens.Color.TextSecondary), selected ? _selectedEdge : _diamondEdge, shape);
        }

        private static FormattedText Text(string text, string color, double size, double max = double.PositiveInfinity) =>
            new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(LunetTokens.UiFont), size, LunetTokens.Brush(color))
            { MaxTextWidth = max, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
    }

    // ── Curve editor: the selected track's components over time; keys drag in time and value ─────────────────────

    private sealed class CurveView : Control
    {
        private const double Pad = 28;
        private readonly AnimationStudioView _owner;
        private readonly Pen _grid = new(LunetTokens.Brush(LunetTokens.Color.Hairline), 1);
        private readonly Pen _zero = new(LunetTokens.Brush(LunetTokens.Color.Border), 1);
        private readonly Pen _head = new(LunetTokens.Brush(LunetTokens.Color.Primary), 1.5);
        private (double Min, double Max) _range = (0, 1);
        private (double From, int Component, double At, float Value)? _drag;

        public CurveView(AnimationStudioView owner)
        {
            _owner = owner;
            PointerPressed += OnPressed;
            PointerMoved += OnMoved;
            PointerReleased += OnReleased;
            PointerCaptureLost += (_, _) => { _drag = null; InvalidateVisual(); };
        }

        // Same time axis as the dope sheet: a key on the curve sits straight above its diamond.
        private double Left => TimelineView.Label + TimelineView.Pad;
        private double Right => Math.Max(Left + 1, Bounds.Width - TimelineView.Pad);
        private double Top => 84; // under the floating transport
        // The curve fits what the sheet leaves visible: an open inspector never hides the keys being edited.
        private double Bottom => Math.Max(Top + 40, Bounds.Height - (_owner._sheet.Expanded ? _owner._sheet.OpenHeight : LunetTokens.MinTouch) - Pad);
        public Point Pixel(double seconds, double value) => new(Left + seconds / _owner.Duration * (Right - Left),
            Bottom - (value - _range.Min) / Math.Max(1e-9, _range.Max - _range.Min) * (Bottom - Top));
        private double Seconds(double x) => Math.Clamp((x - Left) / (Right - Left) * _owner.Duration, 0, _owner._editor.Clip.Duration);
        private double Value(double y) => _range.Min + (Bottom - y) / (Bottom - Top) * (_range.Max - _range.Min);

        private void OnPressed(object? sender, PointerPressedEventArgs e)
        {
            int slot = _owner._track;
            if (slot < 0) return;
            var p = e.GetPosition(this);
            var track = _owner._editor.Clip.Tracks[slot];
            (double t, int c, double d)? best = null;
            foreach (double t in _owner._editor.KeyTimes(slot))
                for (int c = 0; c < Count(track.Kind); c++)
                {
                    var at = Pixel(t, track.Sample(t)[c]);
                    double d = Math.Sqrt(Math.Pow(at.X - p.X, 2) + Math.Pow(at.Y - p.Y, 2));
                    if (d <= 24 && (best is null || d < best.Value.d)) best = (t, c, d);
                }
            if (best is { } b) { _owner.SelectKey(slot, b.t); _drag = (b.t, b.c, b.t, track.Sample(b.t)[b.c]); }
            else _owner.Time = Seconds(p.X);
            e.Pointer.Capture(this);
            e.Handled = true;
        }

        private void OnMoved(object? sender, PointerEventArgs e)
        {
            var p = e.GetPosition(this);
            if (_drag is { } d) { _drag = d with { At = Math.Round(Seconds(p.X) / Frame) * Frame, Value = (float)Value(p.Y) }; InvalidateVisual(); }
            else if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && _owner._track >= 0) _owner.Time = Seconds(p.X);
        }

        private void OnReleased(object? sender, PointerReleasedEventArgs e)
        {
            var drag = _drag;
            _drag = null;
            e.Pointer.Capture(null);
            if (drag is not { } d || _owner._track < 0) return;
            var track = _owner._editor.Clip.Tracks[_owner._track];
            var values = Components(track, track.Sample(d.From));
            if (Math.Abs(values[d.Component] - d.Value) < 1e-6 && Math.Abs(d.At - d.From) < 1e-9) return;
            values[d.Component] = (float)Math.Round(d.Value, 3);
            _owner.MoveKey(_owner._track, d.From, d.At, values);
        }

        public override void Render(DrawingContext context)
        {
            var size = Bounds.Size;
            context.FillRectangle(LunetTokens.Brush(LunetTokens.Color.Stage), new Rect(size));
            var clip = _owner._editor.Clip;
            int slot = _owner._track;
            if (slot < 0 || slot >= clip.Tracks.Count || size.Width <= 0 || size.Height <= 0) return;
            var track = clip.Tracks[slot];
            int n = Count(track.Kind);
            const int samples = 160;
            double min = double.PositiveInfinity, max = double.NegativeInfinity;
            for (int i = 0; i <= samples; i++)
            {
                var v = track.Sample(clip.Duration * i / samples);
                for (int c = 0; c < n; c++) { min = Math.Min(min, v[c]); max = Math.Max(max, v[c]); }
            }
            if (_drag is { } dd) { min = Math.Min(min, dd.Value); max = Math.Max(max, dd.Value); }
            if (max - min < 1e-6) { min -= 1; max += 1; }
            double pad = (max - min) * 0.12;
            // While dragging, the range only grows: the curve never rescales away from the finger.
            _range = _drag is null ? (min - pad, max + pad) : (Math.Min(_range.Min, min - pad), Math.Max(_range.Max, max + pad));

            for (int i = 0; i <= 4; i++)
            {
                double y = Top + (Bottom - Top) * i / 4;
                context.DrawLine(_grid, new Point(Left - 8, y), new Point(Right, y));
                double v = Value(y);
                context.DrawText(new FormattedText(v.ToString("0.##", CultureInfo.InvariantCulture), CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    new Typeface(LunetTokens.MonoFont), 10, LunetTokens.Brush(LunetTokens.Color.TextTertiary)), new Point(12, y - 6));
            }
            if (_range.Min < 0 && _range.Max > 0) context.DrawLine(_zero, Pixel(0, 0), Pixel(clip.Duration, 0));
            for (int c = 0; c < n; c++)
            {
                var pen = new Pen(LunetTokens.Brush(n == 1 ? LunetTokens.Color.Primary : ComponentColors[c]), 2);
                var line = new StreamGeometry();
                using (var g = line.Open())
                {
                    for (int i = 0; i <= samples; i++)
                    {
                        double t = clip.Duration * i / samples;
                        var at = Pixel(t, track.Sample(t)[c]);
                        if (i == 0) g.BeginFigure(at, false); else g.LineTo(at);
                    }
                    g.EndFigure(false);
                }
                context.DrawGeometry(null, pen, line);
                foreach (double t in _owner._editor.KeyTimes(slot))
                {
                    var at = _drag is { } d && d.From == t && d.Component == c ? Pixel(d.At, d.Value) : Pixel(t, track.Sample(t)[c]);
                    bool selected = _owner._key == t;
                    context.DrawEllipse(LunetTokens.Brush(selected ? LunetTokens.Color.TextPrimary : LunetTokens.Color.Stage), pen, at, selected ? 7 : 5.5, selected ? 7 : 5.5);
                }
            }
            double head = Pixel(_owner._time, 0).X;
            context.DrawLine(_head, new Point(head, Top - 8), new Point(head, Bottom));
        }
    }
}
