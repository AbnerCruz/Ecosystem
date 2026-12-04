using Lunet.Compiler;
using Lunet.Content;
using Lunet.Core;
using Lunet.Runtime;

namespace Lunet.Tests;

/// <summary>
/// samples/graphics-bench (LUNET-547 §5.2): the benchmark project compiles with the production compiler, runs on
/// the recording host and reports one BENCH line per measured window, through every scenario. It proves the
/// harness, not a speed: numbers come only from runs on a real backend (emulator or device).
/// </summary>
public sealed class GraphicsBenchSampleTests
{
    [Fact]
    public void TheBenchmark_RunsEveryScenario_AndReportsPercentiles()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "samples", "graphics-bench"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var project = new ProjectStore(Path.Combine(dir!.FullName, "samples")).Open("graphics-bench");
        Assert.Equal("gles", project.Manifest.GraphicsBackend);

        var compilation = new GameCompiler(new LoadedAssembliesReferenceProvider(typeof(Game).Assembly))
            .Compile("graphics_bench", project.LoadSources().Select(s => new SourceFile(s.Path, s.Text)).ToList());
        Assert.True(compilation.Success, string.Join(Environment.NewLine, compilation.Diagnostics));

        using var loaded = GameLoader.Load(compilation.Assembly!, compilation.Symbols);
        var logs = new List<string>();
        loaded.Game.Log.Written += (_, line) => logs.Add(line);
        var host = new GameHost(loaded.Game, new RecordingBackend(), new DirectoryContentSource(Path.Combine(project.Directory, "Content")));
        Assert.True(host.Start(720, 1280), host.Fault?.ToString());
        // 6 scenarios × (120 warm-up + 3 × 300) frames.
        for (var i = 0; i < 6 * (120 + 900) + 10 && !logs.Any(l => l.Contains("BENCH done", StringComparison.Ordinal)); i++) host.Tick(1d / 60);
        Assert.False(host.IsFaulted, host.Fault?.ToString());
        host.Stop();

        var lines = logs.Where(l => l.Contains("BENCH backend=", StringComparison.Ordinal) && l.Contains("window=", StringComparison.Ordinal)).ToList();
        Assert.Equal(18, lines.Count);
        Assert.All(lines, l => Assert.Matches(@"fps=\d+\.\d p50=\d+\.\d\d p95=\d+\.\d\d p99=\d+\.\d\d cpu_p95=\d+\.\d\d gc0=\d+", l));
        Assert.Contains(lines, l => l.Contains("scenario=10000-alt-sorted sprites=10000 window=3", StringComparison.Ordinal));
        Assert.Contains(logs, l => l.Contains("BENCH done", StringComparison.Ordinal));
    }
}
