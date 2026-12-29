using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Lunet.Client.Shell;
using Lunet.Client.Ui;

namespace Lunet.Client.Views;

/// <summary>
/// Painel Depurador (L3c-2 / LUN-R05): controla a sessão embutida, mostra pilha e locais,
/// e abre arquivo:linha ao tocar um frame. Breakpoints na margem do editor ficam para a parte B.
/// </summary>
public sealed class DebugView : UserControl
{
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromMilliseconds(250);

    private readonly LunetShell _shell;
    private readonly DispatcherTimer _timer = new() { Interval = RefreshInterval };
    private readonly DockPanel _root = new();
    private string _signature = "";

    public DebugView(LunetShell shell)
    {
        _shell = shell;
        _timer.Tick += (_, _) => Refresh();
        AttachedToVisualTree += (_, _) =>
        {
            _shell.Debug.Changed += OnDebugChanged;
            Refresh();
            _timer.Start();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            _timer.Stop();
            _shell.Debug.Changed -= OnDebugChanged;
        };
        Content = _root;
    }

    private void OnDebugChanged() => Avalonia.Threading.Dispatcher.UIThread.Post(Refresh);

    public void Refresh()
    {
        var dbg = _shell.Debug;
        var signature = $"{dbg.State}|{dbg.Message}|{dbg.StackFrames.Count}|{dbg.Locals.Count}|{string.Join(',', dbg.Locals.Select(l => l.Name + l.Value))}";
        if (signature == _signature && _root.Children.Count > 0) return;
        _signature = signature;

        _root.Children.Clear();
        var body = new StackPanel
        {
            Spacing = LunetTokens.Space.S,
            Margin = new Thickness(LunetTokens.Space.M, 0, LunetTokens.Space.M, LunetTokens.Space.M),
        };

        body.Children.Add(StatusLine(dbg));
        body.Children.Add(Toolbar(dbg));

        if (dbg.State == DebugUiState.Idle && _shell.Workspace.Project is null)
        {
            body.Children.Add(LunetUi.EmptyState(LunetIcons.Step, "Nenhum jogo aberto",
                "Abra um jogo e toque em Depurar. A sessão usa o método público Run do seu código."));
        }
        else if (dbg.State is DebugUiState.Idle or DebugUiState.Ended)
        {
            body.Children.Add(LunetUi.Text(
                "Depura o método público Run do jogo (compilação instrumentada). Breakpoints na margem do editor chegam no próximo incremento.",
                LunetTokens.Type.Caption, LunetTokens.Color.TextTertiary));
            body.Children.Add(LunetUi.Button("Iniciar depuração", ButtonKind.Primary, LunetIcons.Play, () => _ = StartAsync()));
        }
        else if (dbg.State == DebugUiState.Faulted)
        {
            body.Children.Add(LunetUi.Text(dbg.Message ?? "Falha na depuração", LunetTokens.Type.Label, LunetTokens.Color.Danger));
            body.Children.Add(LunetUi.Button("Tentar de novo", ButtonKind.Secondary, LunetIcons.Play, () => _ = StartAsync()));
        }
        else if (dbg.State == DebugUiState.Compiling)
        {
            body.Children.Add(LunetUi.Text("Compilando com instrumentação…", LunetTokens.Type.Label, LunetTokens.Color.TextSecondary));
        }
        else
        {
            body.Children.Add(Section("Pilha de chamadas", StackList(dbg)));
            body.Children.Add(Section("Variáveis locais", LocalsList(dbg)));
        }

        _root.Children.Add(new ScrollViewer { Content = body });
    }

    private async Task StartAsync()
    {
        // Compilação fora da UI; a sessão já roda em thread dedicada (DebugSession).
        await Task.Run(() => _shell.Debug.Start());
        _shell.State.ShowPanel(SupportPanel.Debug);
        Refresh();
    }

    private Control StatusLine(DebugController dbg)
    {
        var text = dbg.State switch
        {
            DebugUiState.Idle => "Pronto para depurar",
            DebugUiState.Compiling => "Compilando…",
            DebugUiState.Running => "Em execução",
            DebugUiState.Stopped => "Pausado",
            DebugUiState.Faulted => "Com falha",
            DebugUiState.Ended => "Encerrado",
            _ => dbg.State.ToString(),
        };
        if (!string.IsNullOrWhiteSpace(dbg.Message) && dbg.State is not DebugUiState.Running)
            text += " · " + dbg.Message;
        var block = LunetUi.Text(text, LunetTokens.Type.Label, LunetTokens.Color.TextSecondary);
        AutomationProperties.SetName(block, "Estado da depuração");
        return block;
    }

    private Control Toolbar(DebugController dbg)
    {
        var row = new WrapPanel { Orientation = Orientation.Horizontal };
        void Add(string label, string name, Action action, bool enabled)
        {
            var b = LunetUi.Button(label, ButtonKind.Ghost, null, action);
            b.IsEnabled = enabled;
            AutomationProperties.SetName(b, name);
            b.Margin = new Thickness(0, 0, LunetTokens.Space.Xs, LunetTokens.Space.Xs);
            row.Children.Add(b);
        }

        var stopped = dbg.IsStopped;
        var active = dbg.IsActive;
        var running = dbg.State == DebugUiState.Running;
        Add("Continuar", "Continuar", () => dbg.Continue(), stopped);
        Add("Próximo", "Próximo", () => dbg.Next(), stopped);
        Add("Entrar", "Entrar", () => dbg.StepIn(), stopped);
        Add("Sair", "Sair", () => dbg.StepOut(), stopped);
        Add("Pausar", "Pausar", () => dbg.Pause(), running);
        Add("Parar", "Parar", () => { dbg.Stop(); Refresh(); }, active || dbg.State is DebugUiState.Faulted or DebugUiState.Ended);
        return row;
    }

    private Control StackList(DebugController dbg)
    {
        if (dbg.StackFrames.Count == 0)
            return LunetUi.Text(dbg.State == DebugUiState.Running ? "Em execução — a pilha aparece na pausa." : "Sem frames.",
                LunetTokens.Type.Caption, LunetTokens.Color.TextTertiary);

        var list = new StackPanel { Spacing = LunetTokens.Space.Xxs };
        for (var i = 0; i < dbg.StackFrames.Count; i++)
        {
            var frame = dbg.StackFrames[i];
            var label = $"{frame.Name} · {System.IO.Path.GetFileName(frame.File)}:{frame.Line}";
            var row = new Button
            {
                Content = LunetUi.Text(label, LunetTokens.Type.Label),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(LunetTokens.Space.S),
                Background = LunetTokens.Brush(LunetTokens.Color.Surface),
                CornerRadius = new CornerRadius(LunetTokens.Radius.S),
            };
            AutomationProperties.SetName(row, $"Abrir {frame.File}:{frame.Line}");
            var captured = frame;
            row.Click += (_, _) => OpenFrame(captured);
            list.Children.Add(row);
        }
        return list;
    }

    private Control LocalsList(DebugController dbg)
    {
        if (dbg.Locals.Count == 0)
            return LunetUi.Text(dbg.IsStopped ? "Nenhuma variável local neste ponto." : "As variáveis aparecem na pausa.",
                LunetTokens.Type.Caption, LunetTokens.Color.TextTertiary);

        var list = new StackPanel { Spacing = 2 };
        foreach (var local in dbg.Locals)
        {
            var line = LunetUi.Text($"{local.Name} = {local.Value}" + (string.IsNullOrEmpty(local.Type) ? "" : $" · {local.Type}"),
                LunetTokens.Type.Label, LunetTokens.Color.TextPrimary);
            AutomationProperties.SetName(line, $"Variável {local.Name}");
            list.Children.Add(line);
        }
        return list;
    }

    private static Control Section(string title, Control content)
    {
        var stack = new StackPanel { Spacing = LunetTokens.Space.Xs };
        stack.Children.Add(LunetUi.Text(title, LunetTokens.Type.Caption, LunetTokens.Color.TextTertiary, FontWeight.SemiBold));
        stack.Children.Add(content);
        return stack;
    }

    private void OpenFrame(DebugStackFrame frame)
    {
        if (string.IsNullOrWhiteSpace(frame.File) || frame.Line <= 0) return;
        var projectFiles = _shell.Workspace.Project?.ListFiles() ?? [];
        var match = projectFiles.FirstOrDefault(f =>
            string.Equals(f, frame.File, StringComparison.OrdinalIgnoreCase)
            || string.Equals(System.IO.Path.GetFileName(f), System.IO.Path.GetFileName(frame.File), StringComparison.OrdinalIgnoreCase));
        _shell.State.SelectTab(WorkspaceTab.Code);
        if (match is not null)
            _shell.WorkspaceView.Code.JumpTo(match, frame.Line, Math.Max(1, frame.Column));
        else
            _shell.WorkspaceView.Code.JumpTo(null, frame.Line, Math.Max(1, frame.Column));
    }
}
