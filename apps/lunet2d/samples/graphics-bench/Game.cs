using System;
using System.Diagnostics;
using System.Numerics;
using Lunet;
using Lunet.Graphics;

/// <summary>
/// Benchmark 2D do protocolo LUNET-547 §5.2. O mesmo código roda nos dois backends: troque apenas
/// "graphicsBackend" em lunet.json ("gles" ou "wgpu"). Cada cenário faz 120 quadros de aquecimento e mede
/// 3 janelas de 300 quadros. A linha "BENCH" do log tem backend, cenário, janela, FPS, P50/P95/P99 do
/// intervalo entre quadros (ms), tempo de CPU de Draw (ms, P95) e coletas do GC. Toque repete a série.
/// </summary>
public sealed class BenchGame : Game
{
    private static readonly (string Name, int Count, bool Sorted, bool Alternate)[] Scenarios =
    [
        ("100", 100, false, false),
        ("2048", 2048, false, false),
        ("2048-alt", 2048, false, true),
        ("2048-sorted", 2048, true, false),
        ("10000", 10000, false, false),
        ("10000-alt-sorted", 10000, true, true),
    ];
    private const int Warmup = 120, Window = 300, Windows = 3;

    private SpriteBatch _batch = null!;
    private Texture2D _a = null!, _b = null!;
    private Vector2[] _positions = [];
    private Vector2[] _velocity = [];
    private readonly double[] _frames = new double[Window];
    private readonly double[] _cpu = new double[Window];
    private int _scenario, _frame, _window;
    private long _last, _gc;
    private string _backend = "?";
    private bool _done;

    protected override void LoadContent()
    {
        _batch = new SpriteBatch(GraphicsDevice);
        _a = Texture2D.CreateCircle(GraphicsDevice, 16, Color.Yellow);
        _b = Texture2D.CreateCircle(GraphicsDevice, 16, Color.CornflowerBlue);
        // Only the Vulkan (wgpu) runtime implements programmable drawing; GLES and software do not.
        _backend = GraphicsDevice.SupportsProgrammableDrawing ? "wgpu" : "gles-or-software";
        Start(0);
    }

    private void Start(int scenario)
    {
        _scenario = scenario; _frame = 0; _window = 0; _done = false; _last = 0;
        var count = Scenarios[scenario].Count;
        var rng = new RandomSource(547);
        _positions = new Vector2[count];
        _velocity = new Vector2[count];
        for (var i = 0; i < count; i++)
        {
            _positions[i] = new Vector2(rng.NextFloat() * GraphicsDevice.VirtualWidth, rng.NextFloat() * GraphicsDevice.VirtualHeight);
            _velocity[i] = new Vector2(rng.NextFloat() - 0.5f, rng.NextFloat() - 0.5f) * 120f;
        }
    }

    protected override void Update(GameTime time)
    {
        if (Input.TryGetPointer(out _) && _done) Start(0);
        var w = GraphicsDevice.VirtualWidth; var h = GraphicsDevice.VirtualHeight;
        for (var i = 0; i < _positions.Length; i++)
        {
            var p = _positions[i] + _velocity[i] * time.DeltaSeconds;
            if (p.X < 0 || p.X > w) _velocity[i].X = -_velocity[i].X;
            if (p.Y < 0 || p.Y > h) _velocity[i].Y = -_velocity[i].Y;
            _positions[i] = p;
        }
    }

    protected override void Draw(GameTime time)
    {
        var now = Stopwatch.GetTimestamp();
        GraphicsDevice.Clear(Color.Black);
        var (name, count, sorted, alternate) = Scenarios[_scenario];
        if (sorted) _batch.BeginSorted(); else _batch.Begin();
        for (var i = 0; i < _positions.Length; i++)
        {
            var texture = alternate && (i & 1) == 1 ? _b : _a;
            if (sorted) _batch.Draw(texture, _positions[i], Color.White, _positions[i].Y);
            else _batch.Draw(texture, _positions[i], Color.White);
        }
        _batch.End();
        var cpu = Stopwatch.GetElapsedTime(now).TotalMilliseconds;
        if (_done) return;

        if (_last != 0 && _frame >= Warmup)
        {
            var i = _frame - Warmup;
            if (i == 0) _gc = GC.CollectionCount(0);
            _frames[i] = Stopwatch.GetElapsedTime(_last, now).TotalMilliseconds;
            _cpu[i] = cpu;
            if (i == Window - 1)
            {
                Report(name, count);
                _window++;
                _frame = Warmup - 1;
                if (_window == Windows)
                {
                    if (_scenario + 1 < Scenarios.Length) Start(_scenario + 1);
                    else { _done = true; Log.Info("BENCH done backend=" + _backend + " (toque para repetir)"); }
                    _last = now;
                    return;
                }
            }
        }
        _last = now;
        _frame++;
    }

    private void Report(string name, int count)
    {
        var sorted = (double[])_frames.Clone();
        Array.Sort(sorted);
        var cpu = (double[])_cpu.Clone();
        Array.Sort(cpu);
        double P(double[] v, double q) => v[Math.Min(v.Length - 1, (int)Math.Ceiling(q * v.Length) - 1)];
        var mean = 0.0;
        foreach (var f in _frames) mean += f;
        mean /= _frames.Length;
        Log.Info(FormattableString.Invariant(
            $"BENCH backend={_backend} scenario={name} sprites={count} window={_window + 1} fps={1000 / mean:F1} p50={P(sorted, 0.5):F2} p95={P(sorted, 0.95):F2} p99={P(sorted, 0.99):F2} cpu_p95={P(cpu, 0.95):F2} gc0={GC.CollectionCount(0) - _gc}"));
    }

    protected override void UnloadContent() { _a?.Dispose(); _b?.Dispose(); }
}
