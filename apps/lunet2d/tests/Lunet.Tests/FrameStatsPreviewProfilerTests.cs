using System.Globalization;
using Lunet.Client.Shell;
using Lunet.Client.Views;
using Lunet.Runtime.Profiling;

namespace Lunet.Tests;

/// <summary>LUN-R08: FrameStats ↔ PreviewProfilerReport unification (no EventListener / dotnet-trace).</summary>
public sealed class FrameStatsPreviewProfilerTests
{
    private static readonly DateTimeOffset CapturedAt = new(2026, 12, 21, 22, 0, 0, TimeSpan.Zero);

    [Fact]
    public void EmptyWindow_ResetAndReport_MatchPreviewCollectingPlaceholder()
    {
        var stats = new FrameStats();
        Assert.Equal(0, stats.Count);
        Assert.Equal(0, stats.FramesPerSecond);
        Assert.Equal(0, stats.Percentile50);
        Assert.Equal(0, stats.Percentile95);
        Assert.Equal(0, stats.OverBudget);
        Assert.Equal(0, stats.OverBudget30);
        Assert.Equal(FrameBudgetStatus.Ok, stats.BudgetStatus);
        Assert.Equal(default(PreviewFrameSnapshot), stats.ToSnapshot());
        Assert.Equal("PROFILER  |  coletando...",
            stats.Report("proj", CapturedAt, managedHeapBytes: 0, gc0: 0, gc1: 0, gc2: 0));

        stats.Add(new FrameSample(16, 4, 5, 1));
        stats.Clear();
        Assert.Equal(0, stats.Count);
        Assert.Equal(0, stats.Recorded);
        Assert.Empty(stats.Samples);
        Assert.Equal("PROFILER  |  coletando...",
            PreviewProfilerReport.Format(stats.ToSnapshot(), CapturedAt, false, 0, 0, 0, 0, 0, 0, 0));
    }

    [Fact]
    public void Aggregation_PercentilesFpsAndBudget_AreDeterministic()
    {
        var stats = new FrameStats();
        // 19 × 10 ms + 1 × 20 ms → mean 10.5 ms; nearest-rank P95 still 10 (1/20 outlier);
        // Max/orçamento capturam o pico (igual orientação Unity: média ≠ hitch).
        for (var i = 0; i < 19; i++) stats.Add(new FrameSample(10, 3, 4, 1));
        stats.Add(new FrameSample(20, 5, 6, 1));

        Assert.Equal(20, stats.Count);
        Assert.Equal(10.5, stats.Average, 5);
        Assert.Equal(1000.0 / 10.5, stats.FramesPerSecond, 5);
        Assert.Equal(10.0, stats.Percentile50, 5);
        Assert.Equal(10.0, stats.Percentile95, 5);
        Assert.Equal(20.0, stats.Max, 5);
        Assert.Equal(1, stats.OverBudget);
        Assert.Equal(0, stats.OverBudget30);
        Assert.Equal(FrameBudgetStatus.Over60, stats.BudgetStatus);

        var snap = stats.ToSnapshot();
        Assert.Equal(20, snap.Samples);
        Assert.Equal(stats.FramesPerSecond, snap.FramesPerSecond, 5);
        Assert.Equal(10.5, snap.FrameMilliseconds, 5);
        Assert.Equal(10.0, snap.P50FrameMilliseconds, 5);
        Assert.Equal(10.0, snap.P95FrameMilliseconds, 5);
        Assert.Equal(20.0, snap.WorstFrameMilliseconds, 5);
        Assert.Equal(1, snap.Budget60Frames);
        Assert.Equal(0, snap.SlowFrames);
        Assert.Equal(1, snap.HitchFrames);
        Assert.Equal(20, snap.PhasedSamples);
        Assert.Equal(3.1, snap.UpdateCpuMilliseconds, 5); // (19*3 + 5) / 20
        Assert.Equal(4.1, snap.DrawCpuMilliseconds, 5);
        Assert.Equal(1.0, snap.UpdateStepsPerFrame, 5);
    }

    [Fact]
    public void BudgetStatus_EscalatesFromOkToOver60ToOver30()
    {
        var stats = new FrameStats();
        stats.Add(new FrameSample(10, 1, 1, 1));
        Assert.Equal(FrameBudgetStatus.Ok, stats.BudgetStatus);
        Assert.Equal("Orçamento: OK — todos os quadros abaixo de 16,7 ms.", PerformanceView.BudgetText(stats));

        stats.Add(new FrameSample(20, 1, 1, 1));
        Assert.Equal(FrameBudgetStatus.Over60, stats.BudgetStatus);
        Assert.Contains("16,7 ms", PerformanceView.BudgetText(stats));

        stats.Add(new FrameSample(40, 1, 1, 1));
        Assert.Equal(FrameBudgetStatus.Over30, stats.BudgetStatus);
        Assert.Contains("33,3 ms", PerformanceView.BudgetText(stats));
    }

    [Fact]
    public void GpuCounters_AggregateOnlyMeasuredFrames_AndAppearInExport()
    {
        var stats = new FrameStats();
        stats.Add(new FrameSample(16, 4, 5, 1)); // CPU-only
        stats.Add(new FrameSample(16, 4, 5, 1, DrawCalls: 10, Triangles: 20, AllocatedBytes: 100, HasGpuCounters: true));
        stats.Add(new FrameSample(16, 4, 5, 1, DrawCalls: 30, Triangles: 40, AllocatedBytes: 300, HasGpuCounters: true));

        Assert.True(stats.HasGpuCounters);
        var snap = stats.ToSnapshot();
        Assert.Equal(20.0, snap.DrawCallsPerFrame, 5); // (10+30)/2
        Assert.Equal(30.0, snap.TrianglesPerFrame, 5);
        Assert.Equal(200.0, snap.AllocatedBytesPerFrame, 5);

        var text = stats.Report("GPU-Game", CapturedAt, managedHeapBytes: 2 * 1048576, gc0: 1, gc1: 0, gc2: 0);
        Assert.Contains("Draw calls: 20.0", text);
        Assert.Contains("Tris: 30", text);
        Assert.Contains("Alloc GL: 200 B/frame", text);
        Assert.Contains("Heap .NET: 2.0 MiB", text);
        Assert.Contains("GC (0/1/2): 1/0/0", text);
    }

    [Fact]
    public void Report_IsCultureInvariant_AndRejectsInvalidSamples()
    {
        var stats = new FrameStats();
        Assert.Throws<ArgumentOutOfRangeException>(() => stats.Add(new FrameSample(-1, 0, 0, 0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => stats.Add(new FrameSample(1, -1, 0, 0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => stats.Add(new FrameSample(1, 0, 0, -1)));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            stats.Add(new FrameSample(1, 0, 0, 0, DrawCalls: -1, HasGpuCounters: true)));
        Assert.Equal(0, stats.Count);

        for (var i = 0; i < 5; i++) stats.Add(new FrameSample(16.666, 2, 3, 1));
        string Format() => stats.Report("x", CapturedAt, managedHeapBytes: 0, gc0: 0, gc1: 0, gc2: 0);
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            var english = Format();
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("pt-BR");
            Assert.Equal(english, Format());
            Assert.Contains("Orçamento: OK", english);
            Assert.Contains("2026-12-21 22:00:00 +00:00", english);
            Assert.Contains("FPS: 60.0", english);
        }
        finally { CultureInfo.CurrentCulture = original; }
    }

    [Fact]
    public void HitchDetection_MatchesPreviewNearestRankRules()
    {
        var stats = new FrameStats();
        for (var i = 0; i < 19; i++) stats.Add(new FrameSample(10, 1, 1, 1));
        stats.Add(new FrameSample(80, 1, 1, 1)); // well above 1.75× median and +2 ms
        var snap = stats.ToSnapshot();
        Assert.Equal(1, snap.HitchFrames);
        Assert.Equal(80.0, snap.WorstFrameMilliseconds, 5);
        Assert.Equal(FrameBudgetStatus.Over30, stats.BudgetStatus);
    }

    [Fact]
    public void GameSession_RecordFrame_OnlyWhileRunningOrPaused()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-r08-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var shell = new Lunet.Client.LunetShell(root);
                Assert.Equal(GameState.Stopped, shell.Game.State);
                shell.Game.RecordFrame(new FrameSample(16, 1, 1, 1));
                Assert.Equal(0, shell.Game.Frames.Count);

                shell.CreateProject();
                shell.RunGame();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.Equal(GameState.Running, shell.Game.State);
                var before = shell.Game.Frames.Count;
                shell.Game.RecordFrame(new FrameSample(18, 2, 3, 1, DrawCalls: 4, Triangles: 8, HasGpuCounters: true));
                Assert.Equal(before + 1, shell.Game.Frames.Count);
                Assert.True(shell.Game.Frames.HasGpuCounters);

                shell.Game.TogglePause();
                Assert.Equal(GameState.Paused, shell.Game.State);
                shell.Game.RecordFrame(new FrameSample(19, 2, 3, 1));
                Assert.Equal(before + 2, shell.Game.Frames.Count);

                shell.StopGame();
                var afterStop = shell.Game.Frames.Count;
                shell.Game.RecordFrame(new FrameSample(20, 1, 1, 1));
                Assert.Equal(afterStop, shell.Game.Frames.Count);
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void Snapshot_RoundTripsThroughPreviewProfilerReport_SameAsDirectFormat()
    {
        var stats = new FrameStats();
        for (var i = 0; i < 30; i++)
            stats.Add(new FrameSample(16.0 + (i == 29 ? 20 : 0), 1.25, 2.5, 1, 5, 10, 64, true));

        var viaStats = stats.Report("Shell", CapturedAt, paused: true, managedHeapBytes: 8 * 1048576, gc0: 5, gc1: 1, gc2: 0);
        var viaPreview = PreviewProfilerReport.Format(stats.ToSnapshot(), CapturedAt, true,
            8 * 1048576, 0, 0, 0, 5, 1, 0, null, "Shell", stats.BudgetStatus == FrameBudgetStatus.Ok ? "OK"
                : stats.BudgetStatus == FrameBudgetStatus.Over30 ? "ALERTA >33,3 ms (alvo 30 fps)"
                : "ALERTA >16,7 ms (alvo 60 fps)");
        Assert.Equal(viaPreview, viaStats);
        Assert.Contains("[PAUSADO]", viaStats);
        Assert.Contains("CPU Update: 1.25 ms", viaStats);
        Assert.Contains("CPU Draw: 2.50 ms", viaStats);
    }
}
