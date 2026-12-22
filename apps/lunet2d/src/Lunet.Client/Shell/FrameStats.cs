using System.Globalization;
using Lunet.Runtime.Profiling;

namespace Lunet.Client.Shell;

/// <summary>One measured frame of the game running in the shell, in CPU milliseconds.</summary>
/// <param name="Total">Update + draw + rasterization of the frame.</param>
/// <param name="Update">The fixed update steps of the frame (zero when none ran).</param>
/// <param name="Draw">The game's Draw call.</param>
/// <param name="Steps">How many fixed update steps ran in the frame.</param>
/// <param name="DrawCalls">GPU draw submissions when <paramref name="HasGpuCounters"/>; otherwise unused.</param>
/// <param name="Triangles">GPU triangles when <paramref name="HasGpuCounters"/>; otherwise unused.</param>
/// <param name="AllocatedBytes">Per-frame allocation counter when <paramref name="HasGpuCounters"/>; otherwise unused.</param>
/// <param name="HasGpuCounters">True when draw/triangle/alloc counters were measured for this frame (no EventListener).</param>
public readonly record struct FrameSample(
    double Total, double Update, double Draw, int Steps,
    int DrawCalls = 0, int Triangles = 0, long AllocatedBytes = 0, bool HasGpuCounters = false);

/// <summary>Frame-budget status for the Desempenho panel (LUN-R08): deterministic vs 60 Hz / 30 Hz targets.</summary>
public enum FrameBudgetStatus
{
    /// <summary>No samples, or every kept frame stays under the 60 Hz budget.</summary>
    Ok,
    /// <summary>At least one frame over 16.7 ms, none over 33.3 ms.</summary>
    Over60,
    /// <summary>At least one frame over 33.3 ms.</summary>
    Over30,
}

/// <summary>
/// The last frames of the game, for the Desempenho panel (M6 / LUN-R08). As in Godot's monitors, the history is kept
/// while the game runs even with the panel closed, so opening it later shows what already happened; a single frame over
/// the budget is a hitch, so the panel shows each frame, not only the average (Unity's profiling guidance). Aggregation
/// mirrors <see cref="PreviewFrameStatistics"/> (nearest-rank percentiles, hitch threshold) and exports through
/// <see cref="PreviewProfilerReport"/> — never EventListener / dotnet-trace.
/// </summary>
public sealed class FrameStats
{
    /// <summary>Frames kept: five seconds at 60 frames per second.</summary>
    public const int Capacity = 300;

    /// <summary>The 60 Hz frame budget.</summary>
    public const double Budget60 = 1000 / 60.0;

    /// <summary>The 30 Hz frame budget.</summary>
    public const double Budget30 = 1000 / 30.0;

    private readonly FrameSample[] _samples = new FrameSample[Capacity];
    private int _next;

    /// <summary>Frames stored (at most <see cref="Capacity"/>).</summary>
    public int Count { get; private set; }

    /// <summary>Frames recorded since the game started, including those no longer kept.</summary>
    public long Recorded { get; private set; }

    public void Add(FrameSample sample)
    {
        if (!double.IsFinite(sample.Total) || sample.Total < 0)
            throw new ArgumentOutOfRangeException(nameof(sample), sample.Total, "Frame total must be a finite non-negative duration in ms.");
        if (!double.IsFinite(sample.Update) || sample.Update < 0)
            throw new ArgumentOutOfRangeException(nameof(sample), sample.Update, "Update ms must be finite and ≥ 0.");
        if (!double.IsFinite(sample.Draw) || sample.Draw < 0)
            throw new ArgumentOutOfRangeException(nameof(sample), sample.Draw, "Draw ms must be finite and ≥ 0.");
        if (sample.Steps < 0) throw new ArgumentOutOfRangeException(nameof(sample), sample.Steps, "Steps must be ≥ 0.");
        if (sample.HasGpuCounters)
        {
            if (sample.DrawCalls < 0) throw new ArgumentOutOfRangeException(nameof(sample), sample.DrawCalls, "DrawCalls must be ≥ 0.");
            if (sample.Triangles < 0) throw new ArgumentOutOfRangeException(nameof(sample), sample.Triangles, "Triangles must be ≥ 0.");
            if (sample.AllocatedBytes < 0) throw new ArgumentOutOfRangeException(nameof(sample), sample.AllocatedBytes, "AllocatedBytes must be ≥ 0.");
        }

        _samples[_next] = sample;
        _next = (_next + 1) % Capacity;
        if (Count < Capacity) Count++;
        Recorded++;
    }

    public void Clear()
    {
        _next = 0;
        Count = 0;
        Recorded = 0;
    }

    /// <summary>The kept frames, oldest first.</summary>
    public IReadOnlyList<FrameSample> Samples
    {
        get
        {
            var result = new FrameSample[Count];
            var start = (_next - Count + Capacity) % Capacity;
            for (var i = 0; i < Count; i++) result[i] = _samples[(start + i) % Capacity];
            return result;
        }
    }

    public double Average => Count == 0 ? 0 : Samples.Average(s => s.Total);
    public double Max => Count == 0 ? 0 : Samples.Max(s => s.Total);

    /// <summary>FPS from the mean frame time of the kept window (0 when empty).</summary>
    public double FramesPerSecond => Count == 0 || Average <= 0 ? 0 : 1000.0 / Average;

    /// <summary>Median frame time (ms), nearest-rank / average-of-two for even counts — same rule as Preview.</summary>
    public double Percentile50 => Percentile(0.50);

    /// <summary>The time 95% of the frames stay under (nearest rank).</summary>
    public double Percentile95 => Percentile(0.95);

    /// <summary>Kept frames over the 60 Hz budget: the hitches a person may feel.</summary>
    public int OverBudget => Samples.Count(s => s.Total > Budget60);

    /// <summary>Kept frames over the 30 Hz budget.</summary>
    public int OverBudget30 => Samples.Count(s => s.Total > Budget30);

    /// <summary>Deterministic budget alert for the panel and export.</summary>
    public FrameBudgetStatus BudgetStatus =>
        Count == 0 ? FrameBudgetStatus.Ok
        : OverBudget30 > 0 ? FrameBudgetStatus.Over30
        : OverBudget > 0 ? FrameBudgetStatus.Over60
        : FrameBudgetStatus.Ok;

    /// <summary>True when any kept sample carried GPU counters (draw calls / tris / alloc).</summary>
    public bool HasGpuCounters => Samples.Any(s => s.HasGpuCounters);

    /// <summary>
    /// Builds the same <see cref="PreviewFrameSnapshot"/> the Preview uses, so
    /// <see cref="PreviewProfilerReport"/> is the single export formatter (LUN-R08 / NN-001).
    /// </summary>
    public PreviewFrameSnapshot ToSnapshot()
    {
        if (Count == 0) return default;
        var samples = Samples;
        Span<double> intervalsSec = stackalloc double[Count];
        double totalMs = 0, update = 0, draw = 0, steps = 0;
        double calls = 0, tris = 0, alloc = 0;
        int slow = 0, budget60 = 0, phased = 0, gpu = 0;
        for (var i = 0; i < Count; i++)
        {
            var s = samples[i];
            intervalsSec[i] = s.Total / 1000.0;
            totalMs += s.Total;
            update += s.Update;
            draw += s.Draw;
            steps += s.Steps;
            phased++;
            if (s.Total > Budget30) slow++;
            if (s.Total > Budget60) budget60++;
            if (s.HasGpuCounters)
            {
                gpu++;
                calls += s.DrawCalls;
                tris += s.Triangles;
                alloc += s.AllocatedBytes;
            }
        }
        intervalsSec.Sort();
        double medianSec = (Count & 1) != 0
            ? intervalsSec[Count / 2]
            : (intervalsSec[Count / 2 - 1] + intervalsSec[Count / 2]) * 0.5;
        int p95Index = Math.Clamp((int)Math.Ceiling(Count * 0.95) - 1, 0, Count - 1);
        const double HitchFactor = 1.75;
        const double HitchSlackSeconds = 0.002;
        double hitchThreshold = Math.Max(medianSec * HitchFactor, medianSec + HitchSlackSeconds);
        int hitches = 0;
        for (var i = 0; i < Count; i++)
            if (intervalsSec[i] > hitchThreshold) hitches++;

        return new PreviewFrameSnapshot(
            Count,
            FramesPerSecond,
            totalMs / Count,
            totalMs / Count,
            gpu == 0 ? 0 : calls / gpu,
            gpu == 0 ? 0 : tris / gpu,
            gpu == 0 ? 0 : alloc / gpu,
            slow,
            phased,
            phased == 0 ? 0 : update / phased,
            phased == 0 ? 0 : draw / phased,
            phased == 0 ? 0 : steps / phased)
        {
            P50FrameMilliseconds = medianSec * 1000,
            P95FrameMilliseconds = intervalsSec[p95Index] * 1000,
            WorstFrameMilliseconds = intervalsSec[Count - 1] * 1000,
            HitchFrames = hitches,
            Budget60Frames = budget60,
        };
    }

    /// <summary>
    /// Plain text of the window via <see cref="PreviewProfilerReport"/> (culture-invariant). Heap/GC are point-in-time
    /// process counters (<see cref="GC.GetTotalMemory"/> / <see cref="GC.CollectionCount"/>), not EventListener.
    /// </summary>
    public string Report(string project, DateTimeOffset? capturedAt = null, bool paused = false,
        long? managedHeapBytes = null, int? gc0 = null, int? gc1 = null, int? gc2 = null)
    {
        var heap = managedHeapBytes ?? GC.GetTotalMemory(false);
        var g0 = gc0 ?? GC.CollectionCount(0);
        var g1 = gc1 ?? GC.CollectionCount(1);
        var g2 = gc2 ?? GC.CollectionCount(2);
        return PreviewProfilerReport.Format(ToSnapshot(), capturedAt ?? DateTimeOffset.Now, paused,
            heap, textureBytes: 0, peakTextureBytes: 0, liveTextures: 0, g0, g1, g2,
            musicUnderruns: null, project: project, budgetStatus: BudgetStatusLabel());
    }

    private string BudgetStatusLabel() => BudgetStatus switch
    {
        FrameBudgetStatus.Over30 => "ALERTA >33,3 ms (alvo 30 fps)",
        FrameBudgetStatus.Over60 => "ALERTA >16,7 ms (alvo 60 fps)",
        _ => "OK",
    };

    private double Percentile(double fraction)
    {
        if (Count == 0) return 0;
        if (fraction <= 0) return Samples.Min(s => s.Total);
        if (fraction >= 1) return Max;
        if (Math.Abs(fraction - 0.50) < 1e-9)
        {
            var sorted = Samples.Select(s => s.Total).OrderBy(t => t).ToArray();
            return (Count & 1) != 0
                ? sorted[Count / 2]
                : (sorted[Count / 2 - 1] + sorted[Count / 2]) * 0.5;
        }
        var ordered = Samples.Select(s => s.Total).OrderBy(t => t).ToArray();
        return ordered[Math.Clamp((int)Math.Ceiling(fraction * ordered.Length) - 1, 0, ordered.Length - 1)];
    }
}
