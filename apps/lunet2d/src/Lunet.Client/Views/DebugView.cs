using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Lunet.Client.Shell;
using Lunet.Client.Ui;

namespace Lunet.Client.Views;

/// <summary>
/// Painel Depurador (L3c-2 / LUN-R05): controla a sessão embutida, mostra pilha e locais,
/// e abre arquivo:linha ao tocar um frame. Breakpoints na margem do editor ficam para a parte B.
/// </summary>
public sealed class DebugView : UserControl
{
    private readonly LunetShell _shell;
    private readonly TextBlock _status = LunetUi.Text("", LunetTokens.Type.Label, LunetTokens.Color.TextSecondary);
    private readonly StackPanel _details = new() { Spacing = LunetTokens.Space.S };
    private readonly Button _start, _continue, _next, _stepIn, _stepOut, _pause, _stop;
    private string _signature = "";

    public DebugView(LunetShell shell)
    {
        _shell = shell;
        var dbg = shell.Debug;
        var toolbar = new WrapPanel { Orientation = Orientation.Horizontal };
        Button Add(string label, string name, Action action, ButtonKind kind = ButtonKind.Secondary)
        {
            var b = LunetUi.Button(label, kind, null, action);
            AutomationProperties.SetName(b, name);
            b.Margin = new Thickness(0, 0, LunetTokens.Space.Xs, LunetTokens.Space.Xs);
            toolbar.Children.Add(b);
            return b;
        }

        _start = Add("Iniciar depuração", "Iniciar depuração", () => _ = _shell.StartDebug(), ButtonKind.Primary);
        _continue = Add("Continuar", "Continuar a execução", dbg.Continue);
        _pause = Add("Pausar", "Pausar a execução", dbg.Pause);
        _next = Add("Próximo", "Próximo passo", dbg.Next);
        _stepIn = Add("Entrar", "Entrar no método", dbg.StepIn);
        _stepOut = Add("Sair", "Sair do método", dbg.StepOut);
        _stop = Add("Parar", "Parar a depuração", dbg.Stop);

        var body = new StackPanel
        {
            Spacing = LunetTokens.Space.S,
            Margin = new Thickness(LunetTokens.Space.M, 0, LunetTokens.Space.M, LunetTokens.Space.M),
            Children = { _status, toolbar, _details },
        };
        Content = new ScrollViewer { Content = body };

        AttachedToVisualTree += (_, _) =>
        {
            dbg.Changed += OnDebugChanged;
            Refresh();
        };
        DetachedFromVisualTree += (_, _) => dbg.Changed -= OnDebugChanged;
    }

    private void OnDebugChanged() => Avalonia.Threading.Dispatcher.UIThread.Post(Refresh);

    public void Refresh()
    {
        var dbg = _shell.Debug;
        var state = dbg.State;
        var frames = dbg.StackFrames;
        var locals = dbg.Locals;
        var signature = string.Join('|', state, dbg.Message,
            string.Join(',', frames.Select(f => $"{f.Name}@{f.File}:{f.Line}")),
            string.Join(',', locals.Select(l => l.Name + "=" + l.Value)));
        if (signature == _signature) return;
        _signature = signature;

        var label = state switch
        {
            DebugUiState.Idle => "Pronto para depurar",
            DebugUiState.Compiling => "Compilando…",
            DebugUiState.Running => "Em execução",
            DebugUiState.Stopped => "Pausado",
            DebugUiState.Faulted => "Com falha",
            _ => "Encerrado",
        };
        _status.Text = string.IsNullOrWhiteSpace(dbg.Message) || dbg.Message == label || state == DebugUiState.Compiling
            ? label : $"{label} · {dbg.Message}";
        _status.Foreground = LunetTokens.Brush(state == DebugUiState.Faulted ? LunetTokens.Color.Danger : LunetTokens.Color.TextSecondary);

        var active = dbg.IsActive;
        var stopped = state == DebugUiState.Stopped;
        _start.IsVisible = !active;
        _continue.IsVisible = stopped;
        _pause.IsVisible = active && !stopped;
        _pause.IsEnabled = state == DebugUiState.Running;
        foreach (var b in new[] { _next, _stepIn, _stepOut })
        {
            b.IsVisible = active;
            b.IsEnabled = stopped;
            b.Opacity = stopped ? 1 : 0.4;
        }
        _stop.IsVisible = active;

        _details.Children.Clear();
        if (state is DebugUiState.Running or DebugUiState.Stopped)
        {
            _details.Children.Add(Section("Pilha de chamadas", StackList(frames, stopped)));
            _details.Children.Add(Section("Variáveis locais", LocalsList(locals, stopped)));
        }
        else if (!active)
        {
            _details.Children.Add(LunetUi.Text(
                "O jogo roda sem tela numa sessão de depuração. Use Pausar para parar no próximo passo e ver a pilha e as variáveis.",
                LunetTokens.Type.Caption, LunetTokens.Color.TextTertiary));
        }

        var limits = dbg.LastCompile?.Diagnostics.Where(d => d.Id.StartsWith("LUNETDBG", StringComparison.Ordinal)).ToArray() ?? [];
        if (limits.Length > 0)
            _details.Children.Add(LunetUi.Text(
                $"{limits.Length} trecho(s) com depuração parcial ({string.Join(", ", limits.Select(d => d.Id).Distinct())}).",
                LunetTokens.Type.Caption, LunetTokens.Color.Warning));
    }

    private Control StackList(IReadOnlyList<DebugStackFrame> frames, bool stopped)
    {
        if (frames.Count == 0)
            return LunetUi.Text(stopped ? "Sem frames." : "Em execução — a pilha aparece na pausa.",
                LunetTokens.Type.Caption, LunetTokens.Color.TextTertiary);

        var list = new StackPanel { Spacing = LunetTokens.Space.Xxs };
        foreach (var frame in frames)
        {
            var row = new Button
            {
                Name = "DebugFrame",
                Content = LunetUi.Text($"{frame.Name} · {Path.GetFileName(frame.File)}:{frame.Line}", LunetTokens.Type.Label),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                VerticalContentAlignment = VerticalAlignment.Center,
                MinHeight = LunetTokens.MinTouch,
                Padding = new Thickness(LunetTokens.Space.S, 0),
                Background = LunetTokens.Brush(LunetTokens.Color.Surface),
                CornerRadius = new CornerRadius(LunetTokens.Radius.S),
            };
            AutomationProperties.SetName(row, $"Abrir {frame.File}:{frame.Line}");
            row.Click += (_, _) => OpenFrame(frame);
            list.Children.Add(row);
        }
        return list;
    }

    private static Control LocalsList(IReadOnlyList<DebugLocal> locals, bool stopped)
    {
        if (locals.Count == 0)
            return LunetUi.Text(stopped ? "Nenhuma variável local neste ponto." : "As variáveis aparecem na pausa.",
                LunetTokens.Type.Caption, LunetTokens.Color.TextTertiary);

        var list = new StackPanel { Spacing = 2 };
        foreach (var local in locals)
        {
            var line = LunetUi.Text($"{local.Name} = {local.Value}" + (string.IsNullOrEmpty(local.Type) ? "" : $" · {local.Type}"),
                LunetTokens.Type.Label, LunetTokens.Color.TextPrimary);
            line.FontFamily = LunetTokens.MonoFont;
            list.Children.Add(line);
        }
        return list;
    }

    private static Control Section(string title, Control content) => new StackPanel
    {
        Spacing = LunetTokens.Space.Xs,
        Children =
        {
            LunetUi.Text(title, LunetTokens.Type.Caption, LunetTokens.Color.TextTertiary, FontWeight.SemiBold),
            content,
        },
    };

    private void OpenFrame(DebugStackFrame frame)
    {
        if (string.IsNullOrWhiteSpace(frame.File) || frame.Line <= 0) return;
        var file = frame.File.Replace('\\', '/');
        var files = _shell.Workspace.Project?.ListFiles() ?? [];
        var match = files.FirstOrDefault(f => string.Equals(f, file, StringComparison.OrdinalIgnoreCase))
            ?? files.FirstOrDefault(f => string.Equals(Path.GetFileName(f), Path.GetFileName(file), StringComparison.OrdinalIgnoreCase));
        if (match is null) return;
        _shell.State.SelectTab(WorkspaceTab.Code);
        _shell.WorkspaceView.Code.JumpTo(match, frame.Line, Math.Max(1, frame.Column));
    }
}
