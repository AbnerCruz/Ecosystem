using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Lunet.Client.Shell;
using Lunet.Client.Ui;
using Lunet.Compiler;
using Lunet.Host;

namespace Lunet.Client.Views;

/// <summary>
/// Testes do jogo in the shell: runs the project's <c>Tests/</c> <c>[LunetTest]</c> methods via
/// <see cref="WorkspaceSession.RunUserTests"/> off the UI thread, shows pass/fail/timeout and compile
/// diagnostics, and opens the matching source when a location is known (LUN-R06 UI).
/// </summary>
public sealed class TestsView : UserControl
{
    private static readonly Regex StackLocation = new(
        @"(?:in |em )(?<file>[^\s:(]+\.cs):(?:line |linha )?(?<line>\d+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private const string EmptyExample =
        "Crie Tests/MeuTeste.cs com:\n\n" +
        "using Lunet.Testing;\n\n" +
        "public static class MeuTeste\n" +
        "{\n" +
        "    [LunetTest]\n" +
        "    public static void UmMaisUm() => LunetAssert.Equal(2, 1 + 1);\n" +
        "}";

    private readonly LunetShell _shell;
    private readonly Action _close;
    private readonly StackPanel _page = new() { Spacing = LunetTokens.Space.S };
    private CancellationTokenSource? _cancel;
    private UserTestRunResult? _result;
    private string? _status;
    private string _statusColor = LunetTokens.Color.TextSecondary;

    public TestsView(LunetShell shell, Action close)
    {
        _shell = shell;
        _close = close;
        Background = LunetTokens.Brush(LunetTokens.Color.Background);
        var back = LunetUi.IconButton(LunetIcons.Back, "Voltar", () => Close());
        var bar = new DockPanel { Height = 56, Margin = new Thickness(LunetTokens.Space.Xxs, 0, LunetTokens.Space.M, 0) };
        DockPanel.SetDock(back, Dock.Left);
        bar.Children.Add(back);
        var title = LunetUi.Title("Testes do jogo");
        title.VerticalAlignment = VerticalAlignment.Center;
        bar.Children.Add(title);
        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);
        root.Children.Add(new ScrollViewer
        {
            Content = new Border
            {
                Child = _page,
                MaxWidth = 760,
                Padding = new Thickness(LunetTokens.Space.M, 0, LunetTokens.Space.M, LunetTokens.Space.Xl),
            },
        });
        Content = root;
        Refresh();
    }

    public bool Busy => _cancel is not null;
    public UserTestRunResult? LastResult => _result;
    public string? Status => _status;
    public int FailureCount => _result is null ? 0 : _result.Failed + _result.TimedOut;
    public bool HasTestSources => (_shell.Workspace.Project?.LoadTestSources().Count ?? 0) > 0;

    public bool Close()
    {
        _cancel?.Cancel();
        _close();
        return true;
    }

    public void Cancel() => _cancel?.Cancel();

    /// <summary>Saves open editors, then compiles and runs <c>[LunetTest]</c> off the UI thread.</summary>
    public async Task<UserTestRunResult?> RunAsync()
    {
        if (Busy) return null;
        _cancel = new CancellationTokenSource();
        var ct = _cancel.Token;
        _result = null;
        try
        {
            _shell.SaveAll();
            Say("Rodando testes…", LunetTokens.Color.TextSecondary);
            var session = _shell.Workspace;
            var result = await Task.Run(() => session.RunUserTests(cancellationToken: ct), ct);
            if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
            _result = result;
            Say(Summarize(result), SummaryColor(result));
            return result;
        }
        catch (OperationCanceledException)
        {
            Say("Execução cancelada.", LunetTokens.Color.TextSecondary);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            Say("Não foi possível rodar: " + e.Message, LunetTokens.Color.Danger);
            return null;
        }
        finally
        {
            _cancel?.Dispose();
            _cancel = null;
            Refresh();
        }
    }

    /// <summary>Opens the test source when a file/line can be resolved from the stack or <c>Tests/</c>.</summary>
    public bool OpenTest(UserTestCaseResult test)
    {
        if (ResolveTestLocation(test) is not { } loc) return false;
        OpenAt(loc.File, loc.Line);
        return true;
    }

    /// <summary>Opens a compile diagnostic that names a file.</summary>
    public bool OpenDiagnostic(LunetDiagnostic diagnostic)
    {
        if (string.IsNullOrEmpty(diagnostic.FilePath)) return false;
        var file = NormalizeProjectPath(diagnostic.FilePath) ?? diagnostic.FilePath;
        OpenAt(file, Math.Max(1, diagnostic.Line));
        return true;
    }

    internal (string File, int Line)? ResolveTestLocation(UserTestCaseResult test)
    {
        if (test.StackTrace is { Length: > 0 } stack)
        {
            foreach (Match match in StackLocation.Matches(stack))
            {
                var file = NormalizeProjectPath(match.Groups["file"].Value);
                if (file is not null && int.TryParse(match.Groups["line"].Value, out var line) && line > 0)
                    return (file, line);
            }
        }

        if (_shell.Workspace.Project is not { } project) return null;
        var method = MethodHint(test.Name);
        foreach (var source in project.LoadTestSources())
        {
            var lines = source.Text.Replace("\r\n", "\n").Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (method.Length > 0 && line.Contains(method, StringComparison.Ordinal)
                    && (line.Contains("void ", StringComparison.Ordinal) || line.Contains("[LunetTest", StringComparison.Ordinal)))
                    return (source.Path, i + 1);
                if (line.Contains($"Name = \"{test.Name}\"", StringComparison.Ordinal)
                    || line.Contains($"Name=\"{test.Name}\"", StringComparison.Ordinal))
                    return (source.Path, i + 1);
            }
        }
        return null;
    }

    private void OpenAt(string file, int line)
    {
        _close();
        _shell.State.SelectTab(WorkspaceTab.Code);
        _shell.WorkspaceView.Code.JumpTo(file, line, 1);
    }

    private string? NormalizeProjectPath(string raw)
    {
        if (_shell.Workspace.Project is not { } project) return null;
        var path = raw.Replace('\\', '/');
        var files = project.ListFiles();
        if (files.Contains(path)) return path;
        var name = Path.GetFileName(path);
        return files.FirstOrDefault(f =>
            f.Equals(path, StringComparison.OrdinalIgnoreCase)
            || f.EndsWith("/" + name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(Path.GetFileName(f), name, StringComparison.OrdinalIgnoreCase));
    }

    private static string MethodHint(string name)
    {
        var dot = name.LastIndexOf('.');
        return dot >= 0 && dot < name.Length - 1 ? name[(dot + 1)..] : name;
    }

    private void Say(string text, string color)
    {
        _status = text;
        _statusColor = color;
        Refresh();
    }

    private void Refresh()
    {
        _page.Children.Clear();
        _page.Children.Add(LunetUi.Secondary(
            "Roda os testes do próprio jogo (pasta Tests/, métodos [LunetTest]) no aparelho, sem internet."));

        var run = Busy
            ? LunetUi.Button("Cancelar", ButtonKind.Secondary, LunetIcons.Close, Cancel)
            : LunetUi.Button("Rodar testes", ButtonKind.Primary, LunetIcons.Play, () => _ = RunAsync());
        run.Name = "RunTests";
        run.MinHeight = 56;
        run.HorizontalAlignment = HorizontalAlignment.Stretch;
        run.Margin = new Thickness(0, LunetTokens.Space.S, 0, LunetTokens.Space.S);
        _page.Children.Add(run);

        if (_status is { } status)
            _page.Children.Add(LunetUi.Notice(status, _statusColor));

        if (_result is { Compiled: false } failedCompile)
        {
            _page.Children.Add(LunetUi.Section("Compilação falhou"));
            _page.Children.Add(LunetUi.Notice(
                "O jogo ou os testes não compilam. Corrija os erros abaixo — não é \"0 testes\".",
                LunetTokens.Color.Danger));
            foreach (var d in failedCompile.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Take(20))
            {
                var diagnostic = d;
                var label = string.IsNullOrEmpty(diagnostic.FilePath)
                    ? diagnostic.Message
                    : $"{diagnostic.FilePath} · linha {diagnostic.Line}: {diagnostic.Message}";
                if (string.IsNullOrEmpty(diagnostic.FilePath))
                    _page.Children.Add(LunetUi.Notice(label, LunetTokens.Color.Danger));
                else
                {
                    var row = LunetUi.Row(label, $"erro {diagnostic.Id}",
                        LunetUi.Tile(LunetIcons.Problems, LunetTokens.Color.Danger),
                        onClick: () => OpenDiagnostic(diagnostic));
                    row.Name = "Diagnostic:" + (diagnostic.FilePath ?? "") + ":" + diagnostic.Line;
                    _page.Children.Add(row);
                }
            }
            return;
        }

        if (!HasTestSources && _result is null)
        {
            _page.Children.Add(LunetUi.EmptyState(
                LunetIcons.Check,
                "Ainda não há testes neste jogo",
                EmptyExample));
            return;
        }

        if (_result is { } result)
        {
            if (result.Total == 0)
            {
                _page.Children.Add(LunetUi.EmptyState(
                    LunetIcons.Check,
                    "Nenhum [LunetTest] encontrado",
                    EmptyExample));
                return;
            }

            _page.Children.Add(LunetUi.Section($"Resultados ({result.Total})"));
            foreach (var test in result.Tests)
            {
                var caseResult = test;
                var (icon, color, detail) = caseResult.Outcome switch
                {
                    UserTestOutcome.Passed => (LunetIcons.Check, LunetTokens.Color.Success, FormatDuration(caseResult.Duration)),
                    UserTestOutcome.Timeout => (LunetIcons.Problems, LunetTokens.Color.Warning,
                        FormatDuration(caseResult.Duration) + (caseResult.Message is { } tm ? " · " + tm : "")),
                    _ => (LunetIcons.Problems, LunetTokens.Color.Danger,
                        FormatDuration(caseResult.Duration) + (caseResult.Message is { } fm ? " · " + fm : "")),
                };
                var row = LunetUi.Row(caseResult.Name, detail, LunetUi.Tile(icon, color),
                    onClick: () => OpenTest(caseResult));
                row.Name = "Test:" + caseResult.Name;
                AutomationProperties.SetName(row, caseResult.Name + ", " + detail);
                _page.Children.Add(row);
            }
        }
    }

    public static string Summarize(UserTestRunResult result)
    {
        if (!result.Compiled)
        {
            var errors = result.Diagnostics.Count(d => d.Severity == DiagnosticSeverity.Error);
            return $"Compilação falhou: {errors} erro(s).";
        }
        if (result.Total == 0) return "Nenhum teste encontrado.";
        var failures = result.Failed + result.TimedOut;
        var parts = new List<string>
        {
            $"{result.Total} teste(s)",
            $"{result.Passed} passou(aram)",
        };
        if (failures > 0) parts.Add($"{failures} falhou(aram)");
        if (result.TimedOut > 0) parts.Add($"{result.TimedOut} timeout");
        parts.Add(FormatDuration(result.Duration));
        return string.Join(" · ", parts);
    }

    private static string SummaryColor(UserTestRunResult result)
    {
        if (!result.Compiled) return LunetTokens.Color.Danger;
        if (result.Failed + result.TimedOut > 0) return LunetTokens.Color.Danger;
        if (result.Total == 0) return LunetTokens.Color.Warning;
        return LunetTokens.Color.Success;
    }

    private static string FormatDuration(TimeSpan duration) =>
        duration.TotalSeconds >= 1
            ? $"{duration.TotalSeconds:0.###}s"
            : $"{Math.Max(1, (int)duration.TotalMilliseconds)}ms";
}
