using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Lunet.Client.Ui;
using Lunet.Core;
using LColor = Lunet.Graphics.Color;
using ParticleDraft = Lunet.Studio.ParticleDraft;
using ParticlePresets = Lunet.Studio.ParticlePresets;

namespace Lunet.Client.Views;

/// <summary>
/// The particles Studio in the shell (A5): the effect runs live with the game's own emitter (ParticleEmitter on the
/// software renderer — what the game will draw), presets to start from, the main knobs, colours, and a tap on the
/// preview bursts it there. Voltar saves the <c>.particles.json</c> the game loads.
/// </summary>
public sealed class ParticleStudioView : UserControl, ISaveable
{
    private const int Size = 240;
    private readonly LunetShell _shell;
    private readonly string _path;
    private readonly Action _close;
    private readonly StudioAssetWorkspace _storage;
    private readonly Lunet.Runtime.SoftwareGraphicsBackend _backend = new(Size, Size);
    private readonly Lunet.Graphics.GraphicsDevice _device;
    private readonly Lunet.Graphics.SpriteBatch _batch;
    private readonly Lunet.Graphics.Texture2D _dot;
    private readonly WriteableBitmap _frame = new(new PixelSize(Size, Size), new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Unpremul);
    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private readonly Avalonia.Threading.DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private StackPanel _knobs = new() { Spacing = 2 };
    private readonly TextBlock _info = LunetUi.Text("", LunetTokens.Type.Caption, LunetTokens.Color.TextSecondary);
    private Lunet.Graphics.ParticleEmitter? _emitter;
    private readonly StudioSheet _sheet = new() { Name = "ParticleSheet" };
    private readonly TextBlock _state = LunetUi.Text("", LunetTokens.Type.Caption, LunetTokens.Color.TextTertiary);
    private readonly EmitterOverlay _overlay;
    private readonly Button _pause;
    private System.Numerics.Vector2 _origin = new(Size / 2f, Size * 0.6f);
    private bool _dirty;
    private bool _paused;

    public ParticleStudioView(LunetShell shell, string path, Action close, StudioAssetWorkspace? storage = null)
    {
        _shell = shell;
        _path = path;
        _close = close;
        // A game's folder, or the standalone Studio folder (Home → Studios) when given.
        _storage = storage ?? new StudioAssetWorkspace(shell.Workspace.Project!.Files);
        _device = new Lunet.Graphics.GraphicsDevice(_backend, Size, Size);
        _device.Resize(Size, Size);
        _batch = new Lunet.Graphics.SpriteBatch(_device);
        _dot = Lunet.Graphics.Texture2D.CreateCircle(_device, 8, LColor.White);
        if (_storage.Exists(path))
        {
            // An effect this Lunet cannot read opens with a preset and a notice, and is never overwritten.
            try
            {
                var json = _storage.ReadText(path);
                Draft = ParticleDraft.From(Lunet.Graphics.ParticleSettings.FromJson(json));
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("EmissionRate", out var rate)) Draft.EmissionRate = rate.GetSingle();
                if (doc.RootElement.TryGetProperty("MaxParticles", out var max)) Draft.MaxParticles = max.GetInt32();
            }
            catch (Exception e) when (e is InvalidDataException or System.Text.Json.JsonException or FormatException or ArgumentException or NotSupportedException) { _unreadable = e.Message; Draft = ParticleDraft.From(ParticlePresets.All[0]); }
        }
        else { Draft = ParticleDraft.From(ParticlePresets.All[0]); _dirty = true; }
        AttachedToVisualTree += (_, _) =>
        {
            if (_unreadable is null) return;
            _info.Text = "Este arquivo não pôde ser aberto: " + _unreadable + " Ele foi preservado sem mudanças; nada será salvo por cima.";
            _info.Foreground = LunetTokens.Brush(LunetTokens.Color.Danger);
        };
        Background = LunetTokens.Brush(LunetTokens.Color.Background);
        RenderOptions.SetBitmapInterpolationMode(_image, BitmapInterpolationMode.LowQuality);
        _image.Source = _frame;
        _overlay = new EmitterOverlay(this) { Name = "ParticleStage" };
        _image.PropertyChanged += (_, e) => { if (e.Property == BoundsProperty) _overlay.InvalidateVisual(); };
        AutomationProperties.SetName(_overlay, "Prévia: toque para explodir, arraste a seta para mirar e a borda do cone para abrir");
        _timer.Tick += (_, _) => { if (!_paused) Step(0.033); };
        AttachedToVisualTree += (_, _) => _timer.Start();
        DetachedFromVisualTree += (_, _) => _timer.Stop();

        var save = LunetUi.IconButton(LunetIcons.Check, "Salvar", () => { try { Save(); MarkState(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _info.Text = e.Message; } }, LunetTokens.Color.TextSecondary);
        var top = StudioKit.TopBar("Partículas", path, () => Close(), _state, save);

        _pause = LunetUi.IconButton(LunetIcons.Pause, "Pausar", () => SetPaused(!_paused), LunetTokens.Color.Primary);
        _pause.Name = "ParticlePause";
        var burst = LunetUi.IconButton(LunetIcons.Sparkle, "Explosão", () => Burst(_origin), LunetTokens.Color.Primary);
        burst.Name = "Burst";
        var transport = StudioKit.Floating(_pause,
            LunetUi.IconButton(LunetIcons.Step, "Passo", () => { SetPaused(true); Step(1.0 / 30); }),
            LunetUi.IconButton(LunetIcons.Rotate, "Reiniciar", () => Changed(dirty: false)),
            burst);
        transport.HorizontalAlignment = HorizontalAlignment.Right;
        transport.VerticalAlignment = VerticalAlignment.Top;
        _info.Margin = new Thickness(LunetTokens.Space.M, LunetTokens.Space.M);
        _info.TextWrapping = TextWrapping.Wrap;
        _info.MaxWidth = 180;
        _info.HorizontalAlignment = HorizontalAlignment.Left;
        _image.Margin = new Thickness(0, 64, 0, 0);
        var stage = new Panel { Children = { _image, _overlay, _info, transport }, Background = LunetTokens.Brush(LunetTokens.Color.Stage), ClipToBounds = true };

        _sheet.Add("Emissão", () => Page(Emission));
        _sheet.Add("Movimento", () => Page(Motion));
        _sheet.Add("Aparência", () => Page(Look));
        _sheet.Add("Modelos", Presets);
        _sheet.VerticalAlignment = VerticalAlignment.Bottom;
        // The preview fits what the sheet leaves visible, so tuning a knob never hides the effect it tunes.
        _sheet.PropertyChanged += (_, e) => { if (e.Property == HeightProperty) _image.Margin = new Thickness(0, 64, 0, _sheet.Height + 8); };
        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        // The sheet floats over the bottom of the stage; the effect stays where it is when it opens.
        root.Children.Add(new Panel { Children = { stage, _sheet } });
        root.SizeChanged += (_, e) => _sheet.OpenHeight = Math.Clamp(e.NewSize.Height * 0.42, 200, 400);
        Content = root;
        Changed(dirty: _dirty);
    }

    public ParticleDraft Draft { get; private set; }

    /// <summary>Particles alive in the preview now.</summary>
    public int Alive => _emitter?.Count ?? 0;

    /// <summary>Advances and draws the preview (the timer calls it; tests call it directly).</summary>
    public void Step(double seconds)
    {
        if (_emitter is null) return;
        _emitter.Update(seconds);
        _device.Clear(new LColor(0, 0, 0)); // the stage colour: the preview has no visible box
        _batch.Begin(_emitter.Settings.Additive ? Lunet.Graphics.BlendState.Additive : Lunet.Graphics.BlendState.Alpha);
        _emitter.Draw(_batch);
        _batch.End();
        using (var buffer = _frame.Lock())
            unsafe { _backend.CopyScreenRgba(new Span<byte>((void*)buffer.Address, buffer.RowBytes * Size)); }
        _image.InvalidateVisual();
    }

    public void Burst(System.Numerics.Vector2 at)
    {
        _emitter?.Burst(Math.Max(1, Draft.Burst), at);
        if (_paused) Step(0);
    }

    private void Changed(bool dirty = true)
    {
        try
        {
            var settings = Draft.Build();
            _emitter = new Lunet.Graphics.ParticleEmitter(_dot, settings, Math.Clamp(Draft.MaxParticles, 1, 10_000)) { Position = _origin, EmissionRate = Draft.EmissionRate };
            if (Draft.EmissionRate > 0) _emitter.Start(); else Burst(_origin);
            _info.Text = $"{Draft.EmissionRate:0}/s · até {Draft.MaxParticles} · vida {Draft.Lifetime:0.0} s";
            _info.Foreground = LunetTokens.Brush(LunetTokens.Color.TextSecondary);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or InvalidDataException)
        {
            _info.Text = e.Message;
            _info.Foreground = LunetTokens.Brush(LunetTokens.Color.Danger);
        }
        if (dirty) _dirty = true;
        if (_paused) Step(0);
        _sheet.Refresh();
        _overlay?.InvalidateVisual();
        MarkState();
    }

    private void SetPaused(bool value)
    {
        _paused = value;
        _pause.Content = LunetIcons.Create(_paused ? LunetIcons.Play : LunetIcons.Pause, LunetTokens.Color.Primary);
        AutomationProperties.SetName(_pause, _paused ? "Continuar" : "Pausar");
    }

    private void MarkState() => _state.Text = _unreadable is not null ? "só leitura" : _dirty ? "● não salvo" : "salvo";

    private Control Page(Action build)
    {
        _knobs = new StackPanel { Spacing = 2 };
        Draft.SizeKeys.Sort((a, b) => a.Position.CompareTo(b.Position));
        build();
        return _knobs;
    }

    private Control Presets()
    {
        var presets = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var preset in ParticlePresets.All)
        {
            var p = preset;
            var b = LunetUi.Button(preset.Name, ButtonKind.Secondary, null, () => { Draft = ParticleDraft.From(p); Changed(); });
            b.MinHeight = 40;
            b.Margin = new Thickness(0, 0, LunetTokens.Space.Xs, LunetTokens.Space.Xs);
            b.Name = "Preset-" + preset.Id;
            presets.Children.Add(b);
        }
        return new StackPanel { Children = { LunetUi.Text("Começar de um modelo substitui os ajustes atuais (Desfazer não existe aqui: salve antes).", LunetTokens.Type.Caption, LunetTokens.Color.TextTertiary), presets } };
    }

    public void Save()
    {
        if (!_dirty) return;
        _storage.WriteText(_path, Draft.ToJson());
        _dirty = false;
    }

    private readonly string? _unreadable;

    string ISaveable.DocumentPath => _path;
    bool ISaveable.IsDirty => _unreadable is null && _dirty;
    bool ISaveable.TrySave(out string? error)
    {
        error = null;
        try
        {
            Save();
            MarkState();
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            _info.Text = "Não foi possível salvar: " + e.Message;
            _info.Foreground = LunetTokens.Brush(LunetTokens.Color.Danger);
            error = e.Message;
            return false;
        }
    }

    public bool Close()
    {
        if (_unreadable is not null) { _timer.Stop(); _close(); return true; } // never overwrite what was not read
        try { Save(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            _info.Text = "Não foi possível salvar: " + e.Message;
            _info.Foreground = LunetTokens.Brush(LunetTokens.Color.Danger);
            return true;
        }
        _timer.Stop();
        _close();
        return true;
    }

    public static string NewPath(LunetShell shell)
    {
        var files = shell.Workspace.Files();
        var n = 1;
        while (files.Contains($"Content/Effects/efeito-{n}.particles.json")) n++;
        return $"Content/Effects/efeito-{n}.particles.json";
    }

    private void Emission()
    {
        Knob("Quantidade por segundo", 0, 400, Draft.EmissionRate, v => Draft.EmissionRate = v, "Rate");
        Knob("Explosão (partículas)", 1, 300, Draft.Burst, v => Draft.Burst = (int)v, "BurstCount");
        Knob("Limite de partículas", 1, 10_000, Draft.MaxParticles, v => Draft.MaxParticles = (int)v, "Capacity");
        BuildShape();
    }

    private void Motion()
    {
        Knob("Velocidade mínima", 0, Math.Max(600, Draft.MaxSpeed), Draft.MinSpeed, v =>
        {
            Draft.MinSpeed = v;
            Draft.MaxSpeed = Math.Max(Draft.MaxSpeed, v);
        }, "MinSpeed");
        Knob("Velocidade máxima", 0, Math.Max(600, Draft.MaxSpeed), Draft.MaxSpeed, v =>
        {
            Draft.MaxSpeed = v;
            Draft.MinSpeed = Math.Min(Draft.MinSpeed, v);
        }, "Speed");
        Knob("Direção (graus)", -180, 180, Draft.Direction, v => Draft.Direction = v, "Direction");
        Knob("Abertura (graus)", 0, 360, Draft.Spread, v => Draft.Spread = v, "Spread");
        Knob("Gravidade X", -600, 600, Draft.GravityX, v => Draft.GravityX = v, "GravityX");
        Knob("Gravidade Y", -600, 600, Draft.GravityY, v => Draft.GravityY = v, "Gravity");
        Knob("Arrasto", 0, 100, Draft.Drag, v => Draft.Drag = v, "Drag");
        Knob("Variação de giro inicial", 0, 360, Draft.RotationVariance, v => Draft.RotationVariance = v, "RotationVariation");
        Knob("Giro mínimo (°/s)", -720, 720, Draft.MinSpin, v =>
        {
            Draft.MinSpin = v;
            Draft.MaxSpin = Math.Max(Draft.MaxSpin, v);
        }, "MinSpin");
        Knob("Giro máximo (°/s)", -720, 720, Draft.MaxSpin, v =>
        {
            Draft.MaxSpin = v;
            Draft.MinSpin = Math.Min(Draft.MinSpin, v);
        }, "MaxSpin");
    }

    private void Look()
    {
        Knob("Vida (s)", 0.05, 5, Draft.Lifetime, v => Draft.Lifetime = v, "Lifetime");
        Knob("Variação de vida (%)", 0, 100, Draft.LifetimeVariance * 100, v => Draft.LifetimeVariance = v / 100, "LifeVariation");
        Knob("Tamanho no início", 0, 48, Draft.StartSize, v => Draft.StartSize = v, "StartSize");
        Knob("Tamanho no fim", 0, 48, Draft.EndSize, v => Draft.EndSize = v, "EndSize");
        Knob("Variação de tamanho (%)", 0, 100, Draft.SizeVariance * 100, v => Draft.SizeVariance = v / 100, "SizeVariation");
        BuildSizeKeys();
        _knobs.Children.Add(Section("Cor"));
        Colors("No início", Draft.StartColor, c => Draft.StartColor = c);
        Colors("No fim", Draft.EndColor, c => Draft.EndColor = c);
        var glow = new ToggleSwitch { MinHeight = LunetTokens.MinTouch, IsChecked = Draft.Additive, OnContent = null, OffContent = null, Name = "Additive" };
        AutomationProperties.SetName(glow, "Brilho somado (fogo, magia)");
        glow.IsCheckedChanged += (_, _) => { Draft.Additive = glow.IsChecked == true; Changed(); };
        var row = new DockPanel { MinHeight = 48 };
        DockPanel.SetDock(glow, Dock.Right);
        row.Children.Add(glow);
        row.Children.Add(LunetUi.Text("Brilho somado (fogo, magia)", LunetTokens.Type.Callout));
        _knobs.Children.Add(row);
    }

    private void BuildShape()
    {
        var shapes = new (Lunet.Graphics.ParticleShape Shape, string Label)[]
        {
            (Lunet.Graphics.ParticleShape.Point, "Ponto"), (Lunet.Graphics.ParticleShape.Circle, "Círculo"),
            (Lunet.Graphics.ParticleShape.Rectangle, "Retângulo"), (Lunet.Graphics.ParticleShape.Line, "Linha"),
        };
        _knobs.Children.Add(Section("Forma da emissão"));
        var row = new WrapPanel();
        foreach (var (shape, label) in shapes)
        {
            row.Children.Add(LunetUi.Button(label, Draft.Shape == shape ? ButtonKind.Selected : ButtonKind.Secondary,
                onClick: () => { Draft.Shape = shape; Changed(); }));
        }
        _knobs.Children.Add(row);
        if (Draft.Shape == Lunet.Graphics.ParticleShape.Point) return;
        Knob(Draft.Shape == Lunet.Graphics.ParticleShape.Circle ? "Raio" : "Largura",
            0, Math.Max(600, Draft.ShapeWidth), Draft.ShapeWidth, v => Draft.ShapeWidth = v, "ShapeWidth");
        if (Draft.Shape == Lunet.Graphics.ParticleShape.Rectangle)
            Knob("Altura", 0, Math.Max(600, Draft.ShapeHeight), Draft.ShapeHeight, v => Draft.ShapeHeight = v, "ShapeHeight");
    }

    private void BuildSizeKeys()
    {
        _knobs.Children.Add(Section("Curva de tamanho"));
        for (int i = 0; i < Draft.SizeKeys.Count; i++)
        {
            int index = i;
            var key = Draft.SizeKeys[i];
            Knob($"Vida do ponto {i + 1} (%)", 1, 99, key.Position * 100, value =>
            {
                double position = Math.Round(value) / 100;
                if (Draft.SizeKeys.Where((_, other) => other != index).All(other => other.Position != position))
                    Draft.SizeKeys[index] = key with { Position = position };
            }, $"SizeKeyPosition{i}");
            Knob($"Tamanho do ponto {i + 1}", 0, Math.Max(48, key.Size), key.Size,
                value => Draft.SizeKeys[index] = key with { Size = value }, $"SizeKeyValue{i}");
            _knobs.Children.Add(StudioToolStrip.Confirming(() => StudioToolStrip.IsCompact(this), $"Remover ponto {i + 1}", "Remover mesmo?", ButtonKind.Secondary, null, () =>
            {
                Draft.SizeKeys.RemoveAt(index);
                Changed();
            }));
        }
        if (Draft.SizeKeys.Count >= 99) return;
        _knobs.Children.Add(LunetUi.Button("Adicionar ponto", ButtonKind.Secondary, null, () =>
        {
            int percent = Enumerable.Range(1, 99).OrderBy(value => Math.Abs(value - 50))
                .First(value => Draft.SizeKeys.All(key => key.Position != value / 100.0));
            double position = percent / 100.0;
            Draft.SizeKeys.Add(new(position, Draft.Build().SizeAt(position)));
            Changed();
        }));
    }

    private void Knob(string label, double min, double max, double value, Action<float> set, string name)
    {
        var slider = new Slider { Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max), MinHeight = 40, Name = name };
        AutomationProperties.SetName(slider, label);
        slider.AddHandler(PointerReleasedEvent, (_, _) => { set((float)slider.Value); Changed(); },
            Avalonia.Interactivity.RoutingStrategies.Tunnel | Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        var t = LunetUi.Text(label, LunetTokens.Type.Caption, LunetTokens.Color.TextSecondary);
        t.Width = 128; t.VerticalAlignment = VerticalAlignment.Center; t.TextWrapping = TextWrapping.Wrap;
        // The number stays visible while dragging: a professional knob shows its value, not only a bar.
        var number = LunetUi.Text(Format(slider.Value), LunetTokens.Type.Caption, LunetTokens.Color.TextPrimary);
        number.Width = 52; number.TextAlignment = TextAlignment.Right; number.VerticalAlignment = VerticalAlignment.Center;
        number.FontFamily = LunetTokens.MonoFont;
        slider.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) number.Text = Format(slider.Value); };
        var row = new DockPanel();
        DockPanel.SetDock(number, Dock.Right);
        row.Children.Add(number);
        DockPanel.SetDock(t, Dock.Left);
        row.Children.Add(t);
        row.Children.Add(slider);
        _knobs.Children.Add(row);
    }

    private void Colors(string label, LColor current, Action<LColor> set)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, LunetTokens.Space.Xxs) };
        var t = LunetUi.Text(label, LunetTokens.Type.Caption, LunetTokens.Color.TextSecondary);
        t.Width = 128; t.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(t);
        foreach (var argb in SpriteStudioView.Palette.Take(12).Append(0x00FFFFFFu))
        {
            var c = new LColor((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb, (byte)(argb >> 24));
            var selected = c.R == current.R && c.G == current.G && c.B == current.B && c.A == current.A;
            // A 28 dp dot inside a 48 dp touch target (UX12).
            var swatch = new Button
            {
                Width = LunetTokens.MinTouch, Height = LunetTokens.MinTouch, Padding = new Thickness(0), Background = LunetTokens.Brush("#00000000"),
                BorderThickness = new Thickness(0),
                Content = new Border
                {
                    Width = 28, Height = 28, CornerRadius = new CornerRadius(14),
                    Background = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Avalonia.Media.Color.FromArgb(c.A == 0 ? (byte)40 : c.A, c.R, c.G, c.B)),
                    BorderBrush = LunetTokens.Brush(selected ? LunetTokens.Color.TextPrimary : LunetTokens.Color.BorderStrong), BorderThickness = new Thickness(selected ? 3 : 1),
                },
            };
            AutomationProperties.SetName(swatch, c.A == 0 ? "Transparente" : $"Cor #{c.R:X2}{c.G:X2}{c.B:X2}");
            swatch.Click += (_, _) => { set(c); Changed(); };
            row.Children.Add(swatch);
        }
        _knobs.Children.Add(new ScrollViewer { Content = row, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
    }

    private static TextBlock Section(string text) => LunetUi.Section(text);
    private static string Format(double v) => Math.Abs(v) >= 100 ? v.ToString("0") : v.ToString("0.##");

    // ── Direct manipulation on the preview: the emitter, its aim and its spread ──────────────────────────────

    private sealed class EmitterOverlay : Control
    {
        private readonly ParticleStudioView _owner;
        private readonly Pen _pen = new(LunetTokens.Brush(LunetTokens.Color.Info), 1.5);
        private readonly Pen _cone = new(LunetTokens.Brush("#667CB3FF"), 1, DashStyle.Dash);
        private readonly Pen _shape = new(LunetTokens.Brush("#557CB3FF"), 1, DashStyle.Dash);
        private enum Grip { None, Origin, Aim, Spread }
        private Grip _grip;
        private Point _down;

        public EmitterOverlay(ParticleStudioView owner)
        {
            _owner = owner;
            PointerPressed += (_, e) =>
            {
                var p = e.GetPosition(this);
                _down = p;
                _grip = Near(p, Pixel(_owner._origin)) ? Grip.Origin : _owner.Draft.Spread < 360 && Near(p, Tip()) ? Grip.Aim
                    : _owner.Draft.Spread < 360 && (Near(p, Edge(-1)) || Near(p, Edge(1))) ? Grip.Spread : Grip.None;
                e.Pointer.Capture(this);
                e.Handled = true;
            };
            PointerMoved += (_, e) =>
            {
                if (_grip == Grip.None) return;
                var p = e.GetPosition(this);
                var o = Pixel(_owner._origin);
                double angle = Math.Atan2(p.Y - o.Y, p.X - o.X) * 180 / Math.PI;
                switch (_grip)
                {
                    case Grip.Origin:
                        _owner._origin = Preview(p);
                        if (_owner._emitter is { } em) em.Position = _owner._origin;
                        break;
                    case Grip.Aim: _owner.Draft.Direction = (float)Math.Round(angle); break;
                    case Grip.Spread:
                        double delta = Math.Abs(((angle - _owner.Draft.Direction) % 360 + 540) % 360 - 180);
                        _owner.Draft.Spread = (float)Math.Clamp(Math.Round(delta * 2), 0, 359);
                        break;
                }
                InvalidateVisual();
            };
            PointerReleased += (_, e) =>
            {
                var grip = _grip;
                _grip = Grip.None;
                e.Pointer.Capture(null);
                var p = e.GetPosition(this);
                if (grip == Grip.None || (grip == Grip.Origin && Math.Abs(p.X - _down.X) + Math.Abs(p.Y - _down.Y) < 6))
                    _owner.Burst(Preview(p));                  // a tap still bursts where the finger is
                else if (grip is Grip.Aim or Grip.Spread) _owner.Changed();
                else _owner._sheet.Refresh();
            };
            PointerCaptureLost += (_, _) => _grip = Grip.None;
        }

        private double Scale => Math.Max(1e-6, Math.Min(_owner._image.Bounds.Width, _owner._image.Bounds.Height) / Size);
        private Point Pixel(System.Numerics.Vector2 v)
        {
            var b = _owner._image.Bounds;
            return new Point(b.X + (b.Width - Size * Scale) / 2 + v.X * Scale, b.Y + (b.Height - Size * Scale) / 2 + v.Y * Scale);
        }
        private System.Numerics.Vector2 Preview(Point p)
        {
            var b = _owner._image.Bounds;
            return new((float)((p.X - b.X - (b.Width - Size * Scale) / 2) / Scale), (float)((p.Y - b.Y - (b.Height - Size * Scale) / 2) / Scale));
        }
        private double Reach => Math.Clamp(Size * Scale * 0.3, 56, 140);
        private Point At(double degrees, double length)
        {
            var o = Pixel(_owner._origin);
            double r = degrees * Math.PI / 180;
            return new Point(o.X + Math.Cos(r) * length, o.Y + Math.Sin(r) * length);
        }
        private Point Tip() => At(_owner.Draft.Direction, Reach);
        private Point Edge(int side) => At(_owner.Draft.Direction + side * _owner.Draft.Spread / 2, Reach * 0.8);
        private static bool Near(Point a, Point b) => Math.Abs(a.X - b.X) <= 24 && Math.Abs(a.Y - b.Y) <= 24;

        /// <summary>The aim handle's position in view coordinates (tests).</summary>
        public Point AimHandle => Tip();

        public override void Render(DrawingContext context)
        {
            context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
            var o = Pixel(_owner._origin);
            var d = _owner.Draft;
            double w = d.ShapeWidth * Scale, h = d.ShapeHeight * Scale;
            switch (d.Shape)
            {
                case Lunet.Graphics.ParticleShape.Circle: context.DrawEllipse(null, _shape, o, w, w); break;
                case Lunet.Graphics.ParticleShape.Rectangle: context.DrawRectangle(null, _shape, new Rect(o.X - w / 2, o.Y - h / 2, w, h)); break;
                case Lunet.Graphics.ParticleShape.Line: context.DrawLine(_shape, new Point(o.X - w / 2, o.Y), new Point(o.X + w / 2, o.Y)); break;
            }
            if (d.Spread < 360)
            {
                context.DrawLine(_cone, o, Edge(-1));
                context.DrawLine(_cone, o, Edge(1));
                context.DrawLine(_pen, o, Tip());
                context.DrawEllipse(LunetTokens.Brush(LunetTokens.Color.Info), null, Tip(), 7, 7);
                context.DrawEllipse(LunetTokens.Brush(LunetTokens.Color.Stage), _pen, Edge(-1), 5, 5);
                context.DrawEllipse(LunetTokens.Brush(LunetTokens.Color.Stage), _pen, Edge(1), 5, 5);
            }
            context.DrawEllipse(null, _pen, o, 9, 9);
            context.DrawLine(_pen, new Point(o.X - 4, o.Y), new Point(o.X + 4, o.Y));
            context.DrawLine(_pen, new Point(o.X, o.Y - 4), new Point(o.X, o.Y + 4));
        }
    }

    /// <summary>The aim handle on screen, for tests driving the drag.</summary>
    public Point AimHandle => _overlay.TranslatePoint(_overlay.AimHandle, this) ?? default;
}
