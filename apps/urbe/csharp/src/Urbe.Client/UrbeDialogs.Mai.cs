using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Urbe.Core.Mai;

namespace Urbe.Client;

public sealed partial class UrbeDialogs
{
    private enum MaiNext { Close, Course, Connection }

    /// <summary>"Pedir à Mai": state of the link, the jobs with their chips, and the way to ask for a course or set the connection. Closes into the next screen it opens.</summary>
    public async Task MaiAsync(IMaiHost host, TimeSpan poll)
    {
        for (var next = MaiNext.Close; ;)
        {
            next = await MaiListAsync(host, poll);
            if (next == MaiNext.Course) await MaiCourseAsync(host);
            else if (next == MaiNext.Connection) await MaiConnectionAsync(host);
            else return;
        }
    }

    private static TextBlock MaiText(string text, TextStyleKind kind, string color, double top = 0) => new()
    {
        Text = text, FontFamily = UrbeTheme.UiFont, Foreground = UrbeTheme.Brush(color), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0),
        FontSize = kind switch { TextStyleKind.Label => UrbeTokens.Type.Label.Size, TextStyleKind.Callout => UrbeTokens.Type.Callout.Size, TextStyleKind.Caption => UrbeTokens.Type.Caption.Size, _ => UrbeTokens.Type.Footnote.Size },
        FontWeight = kind switch { TextStyleKind.Label => UrbeTokens.Type.Label.Weight, TextStyleKind.Caption => UrbeTokens.Type.Caption.Weight, _ => FontWeight.Normal }
    };
    private enum TextStyleKind { Label, Callout, Footnote, Caption }

    private static Border MaiChip(string text, string color)
    {
        var dot = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = UrbeTheme.Brush(color), VerticalAlignment = VerticalAlignment.Center };
        var label = MaiText(text, TextStyleKind.Caption, UrbeTheme.Text);
        label.TextWrapping = TextWrapping.NoWrap;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { dot, label } };
        var chip = new Border { Padding = new Thickness(10, 4), CornerRadius = new CornerRadius(12), Background = UrbeTheme.Brush(UrbeTheme.Surface3), BorderBrush = UrbeTheme.Brush(UrbeTheme.Line2), BorderThickness = new Thickness(1), Child = row, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(chip, "Estado: " + text);
        return chip;
    }

    private static string MaiChipColor(MaiJob job) => job.State switch
    {
        MaiJobState.Done => UrbeTheme.Ok,
        MaiJobState.Failed => UrbeTheme.Danger,
        MaiJobState.WaitingApproval => UrbeTheme.Warn,
        MaiJobState.Blocked => UrbeTheme.Warn,
        MaiJobState.Running => UrbeTheme.Accent,
        _ => UrbeTheme.Text3
    };

    private static string MaiJobTitle(MaiJob job)
    {
        var first = job.ExpectedPaths.FirstOrDefault() ?? job.Artifacts.FirstOrDefault()?.Path;
        if (first is null) return "Pedido à Mai";
        var parts = first.Split('/');
        return parts.Length >= 3 ? parts[^2] : "Pedido à Mai";
    }

    private Task<MaiNext> MaiListAsync(IMaiHost host, TimeSpan poll)
    {
        IDisposable? watch = null;
        DispatcherTimer? timer = null;
        return Open<MaiNext>(finish =>
        {
            var body = new StackPanel();
            body.Children.Add(Head("Pedir à Mai", "A Mai faz trabalhos longos mesmo com o Numa fechado e entrega notas comuns, que você edita. Tudo isto é opcional: o Numa funciona por inteiro sem ela.", () => finish(MaiNext.Close)));

            var dot = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 5, 0, 0) };
            var statusLabel = MaiText("", TextStyleKind.Callout, UrbeTheme.Text);
            statusLabel.FontWeight = FontWeight.SemiBold;
            var statusDetail = MaiText("", TextStyleKind.Footnote, UrbeTheme.Text2);
            var statusCard = new Border
            {
                Margin = new Thickness(0, 4, 0, 0), Padding = new Thickness(14, 12), CornerRadius = new CornerRadius(12), Background = UrbeTheme.Brush(UrbeTheme.Surface2),
                BorderBrush = UrbeTheme.Brush(UrbeTheme.Line2), BorderThickness = new Thickness(1),
                Child = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 12, Children = { dot, new StackPanel { Spacing = 4, [Grid.ColumnProperty] = 1, Children = { statusLabel, statusDetail } } } }
            };
            var ask = new Ui.UrbeButton("Pedir um curso", Ui.ButtonKind.Primary) { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 12, 0, 0) };
            AutomationProperties.SetName(ask, "Pedir um curso à Mai");
            ask.Click += (_, _) => finish(MaiNext.Course);
            var connection = new Ui.UrbeButton("Conexão", Ui.ButtonKind.Secondary) { HorizontalAlignment = HorizontalAlignment.Stretch };
            connection.Click += (_, _) => finish(MaiNext.Connection);
            var close = Action("Fechar", false);
            close.Click += (_, _) => finish(MaiNext.Close);
            var message = MaiText("", TextStyleKind.Footnote, UrbeTheme.Danger, 8);
            message.IsVisible = false;
            AutomationProperties.SetLiveSetting(message, AutomationLiveSetting.Polite);
            var jobs = new StackPanel { Spacing = 10, Margin = new Thickness(0, 14, 0, 0) };

            void Say(string? problem, string? confirmation = null)
            {
                message.Foreground = UrbeTheme.Brush(problem is null ? UrbeTheme.Text2 : UrbeTheme.Danger);
                message.Text = problem ?? confirmation ?? "";
                message.IsVisible = problem is not null || confirmation is not null;
            }

            Control JobCard(MaiJob job)
            {
                var card = new StackPanel { Spacing = 8 };
                var title = MaiText(MaiJobTitle(job), TextStyleKind.Callout, UrbeTheme.Text);
                title.FontWeight = FontWeight.SemiBold;
                card.Children.Add(title);
                card.Children.Add(MaiChip(MaiJobWords.Chip(job), MaiChipColor(job)));
                var total = job.ExpectedPaths.Count;
                var delivered = job.DeliveredPaths;
                if (total > 0) card.Children.Add(MaiText(delivered.Count + " de " + total + " notas entregues", TextStyleKind.Footnote, UrbeTheme.Text2));
                if (job.Problem is { } problem) card.Children.Add(MaiText(problem, TextStyleKind.Footnote, job.State == MaiJobState.Failed ? UrbeTheme.Danger : UrbeTheme.Warn));
                if (job.CostLine is { } cost) card.Children.Add(MaiText("Custo até agora: " + cost, TextStyleKind.Footnote, UrbeTheme.Text3));
                foreach (var approval in job.IsFinished ? [] : job.PendingApprovals)   // a finished job (cancelled, failed, done) has nothing left to decide
                {
                    card.Children.Add(MaiText("Aguarda sua aprovação" + (approval.Path is null ? "" : " para escrever “" + System.IO.Path.GetFileNameWithoutExtension(approval.Path) + "”"), TextStyleKind.Footnote, UrbeTheme.Text));
                    var ok = new Ui.UrbeButton("Aprovar", Ui.ButtonKind.Primary) { HorizontalAlignment = HorizontalAlignment.Stretch };
                    var no = new Ui.UrbeButton("Recusar", Ui.ButtonKind.Secondary) { HorizontalAlignment = HorizontalAlignment.Stretch };
                    AutomationProperties.SetName(ok, "Aprovar " + (approval.Path ?? "a ação"));
                    AutomationProperties.SetName(no, "Recusar " + (approval.Path ?? "a ação"));
                    ok.Click += async (_, _) => Say(await host.DecideAsync(approval.Id, true));
                    no.Click += async (_, _) =>
                    {
                        Say(null);
                        Say(await host.DecideAsync(approval.Id, false), "Recusa registrada para esta ação.");
                    };
                    card.Children.Add(new Grid { ColumnDefinitions = new ColumnDefinitions("*,8,*"), Children = { ok, new Border { [Grid.ColumnProperty] = 2, Child = no } } });
                }
                if (delivered.Count > 0)
                {
                    card.Children.Add(MaiText("Notas entregues", TextStyleKind.Label, UrbeTheme.Text2, 4));
                    foreach (var path in delivered.Take(8))
                    {
                        var here = host.HasNote(path);
                        var row = new Ui.UrbeButton(System.IO.Path.GetFileNameWithoutExtension(path) + (here ? "" : " (chega na próxima sincronização)"), Ui.ButtonKind.Secondary)
                        { HorizontalAlignment = HorizontalAlignment.Stretch, IsEnabled = here };
                        AutomationProperties.SetName(row, "Abrir a nota " + System.IO.Path.GetFileNameWithoutExtension(path));
                        row.Click += (_, _) => { finish(MaiNext.Close); host.OpenNote(path); };
                        card.Children.Add(row);
                    }
                    if (delivered.Count > 8) card.Children.Add(MaiText("e mais " + (delivered.Count - 8) + " no vault", TextStyleKind.Footnote, UrbeTheme.Text3));
                    if (delivered.Any(p => !host.HasNote(p)))
                    {
                        if (host.SyncOn)
                        {
                            var sync = new Ui.UrbeButton("Sincronizar agora", Ui.ButtonKind.Secondary) { HorizontalAlignment = HorizontalAlignment.Stretch };
                            sync.Click += async (_, _) => { await host.SyncNowAsync(); Paint(); };
                            card.Children.Add(sync);
                        }
                        else card.Children.Add(MaiText("As notas chegam a este vault pela Sincronização. Ligue-a para recebê-las.", TextStyleKind.Footnote, UrbeTheme.Warn));
                    }
                }
                if (!job.IsFinished)
                {
                    var cancel = new Ui.UrbeButton("Cancelar pedido", Ui.ButtonKind.Ghost) { HorizontalAlignment = HorizontalAlignment.Stretch };
                    cancel.Click += async (_, _) => Say(await host.CancelAsync(job));
                    card.Children.Add(cancel);
                }
                var box = new Border { Padding = new Thickness(14, 12), CornerRadius = new CornerRadius(12), Background = UrbeTheme.Brush(UrbeTheme.Surface2), BorderBrush = UrbeTheme.Brush(UrbeTheme.Line2), BorderThickness = new Thickness(1), Child = card };
                AutomationProperties.SetName(box, MaiJobTitle(job) + ": " + MaiJobWords.Chip(job));
                return box;
            }

            void Paint()
            {
                var state = host.State;
                var (color, label, detail) = state switch
                {
                    MaiLinkState.NotSet => (UrbeTheme.Text3, "A Mai não está conectada", "Conecte a sua Mai em “Conexão” para pedir trabalhos longos, como um curso. Sem ela o Numa continua igual."),
                    MaiLinkState.Off => (UrbeTheme.Text3, "A Mai está desligada neste vault", "Nada sai do aparelho. Ligue em “Conexão” quando quiser pedir um trabalho."),
                    MaiLinkState.Checking => (UrbeTheme.Accent, "Falando com a Mai…", null),
                    MaiLinkState.Online => (UrbeTheme.Ok, "Conectado à Mai", "Os pedidos andam mesmo com o Numa fechado. As notas entregues chegam pela Sincronização."),
                    MaiLinkState.Unreachable => (UrbeTheme.Warn, "Sem resposta da Mai", (host.Message ?? "").TrimEnd('.', ' ') + ". Os pedidos já enviados continuam lá; o Numa segue normal e tenta de novo sozinho."),
                    _ => (UrbeTheme.Danger, "A Mai recusou o acesso", host.Message)
                };
                dot.Background = UrbeTheme.Brush(color);
                statusLabel.Text = label;
                statusDetail.Text = detail ?? "";
                statusDetail.IsVisible = !string.IsNullOrEmpty(detail);
                AutomationProperties.SetName(statusCard, "Estado da Mai: " + label + (string.IsNullOrEmpty(detail) ? "" : ". " + detail));
                ask.IsEnabled = state == MaiLinkState.Online;
                jobs.Children.Clear();
                if (state == MaiLinkState.Online || host.Jobs.Count > 0)
                {
                    if (host.Jobs.Count == 0) jobs.Children.Add(MaiText("Nenhum pedido ainda. Toque em “Pedir um curso”.", TextStyleKind.Footnote, UrbeTheme.Text3));
                    else
                    {
                        jobs.Children.Add(MaiText("Seus pedidos", TextStyleKind.Label, UrbeTheme.Text2));
                        foreach (var job in host.Jobs.Take(12)) jobs.Children.Add(JobCard(job));
                    }
                }
            }

            watch = host.Watch(() => Dispatcher.UIThread.Post(Paint));
            timer = new DispatcherTimer { Interval = poll };
            timer.Tick += async (_, _) => { if (host.State is MaiLinkState.Off or MaiLinkState.NotSet) return; await host.RefreshAsync(); };
            timer.Start();
            _ = host.RefreshAsync();
            Paint();

            body.Children.Add(statusCard);
            body.Children.Add(ask);
            body.Children.Add(message);
            body.Children.Add(jobs);
            var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("*,10,*"), Margin = new Thickness(0, 16, 0, 0) };
            Grid.SetColumn(connection, 2);
            actions.Children.Add(close);
            actions.Children.Add(connection);
            body.Children.Add(actions);
            return (body, MaiNext.Close, null, close);
        }).ContinueWith(t => { watch?.Dispose(); timer?.Stop(); return t.Result; }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private static TextBox MaiField(string value, string placeholder, string name, bool secret = false, bool multiline = false)
    {
        var box = new TextBox
        {
            Text = value, PlaceholderText = placeholder, MinHeight = multiline ? 120 : 46, Padding = new Thickness(14, 10), CornerRadius = new CornerRadius(12),
            FontFamily = UrbeTheme.UiFont, FontSize = UrbeTokens.Type.Body.Size, Background = UrbeTheme.Brush(UrbeTheme.Bg), Foreground = UrbeTheme.Brush(UrbeTheme.Text),
            BorderBrush = UrbeTheme.Brush(UrbeTheme.Line2), BorderThickness = new Thickness(1), CaretBrush = UrbeTheme.Brush(UrbeTheme.Accent),
            PasswordChar = secret ? '•' : default, AcceptsReturn = multiline, TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap
        };
        if (multiline) box.MaxHeight = 220;
        box.Resources["TextControlBackgroundFocused"] = UrbeTheme.Brush(UrbeTheme.Bg);
        box.Resources["TextControlBackgroundPointerOver"] = UrbeTheme.Brush(UrbeTheme.Bg);
        box.Resources["TextControlBorderBrushFocused"] = UrbeTheme.Brush(UrbeTheme.Accent);
        AutomationProperties.SetName(box, name);
        return box;
    }

    private static TextBlock MaiLabel(string text) => new() { Text = text, FontFamily = UrbeTheme.UiFont, FontSize = UrbeTokens.Type.Label.Size, FontWeight = UrbeTokens.Type.Label.Weight, Foreground = UrbeTheme.Brush(UrbeTheme.Text2), Margin = new Thickness(0, 10, 0, 6) };

    /// <summary>The course request sheet: topic, level, outline (one topic per line), an optional cost limit. Sends once; a failed send keeps what was typed.</summary>
    private Task<bool> MaiCourseAsync(IMaiHost host) => Open<bool>(finish =>
    {
        var body = new StackPanel();
        body.Children.Add(Head("Pedir um curso", "A Mai escreve uma nota por tópico do roteiro, em notas comuns que você edita depois. Você pode fechar o Numa enquanto ela trabalha.", () => finish(false)));
        var topic = MaiField("", "Por exemplo: Fotossíntese", "Assunto do curso");
        var outline = MaiField("", "Um tópico por linha:\nO que é a luz\nCloroplastos\nAs duas etapas", "Roteiro esperado, um tópico por linha", multiline: true);
        var budget = MaiField("", "Opcional, por exemplo: 2 USD", "Limite de custo do pedido (opcional)");
        var level = "Iniciante";
        var names = new[] { "Iniciante", "Médio", "Avançado" };
        var levelRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,6,*,6,*") };
        void PaintLevels()
        {
            levelRow.Children.Clear();
            for (var i = 0; i < 3; i++)
            {
                var name = names[i];
                var b = new Ui.UrbeButton(name, name == level ? Ui.ButtonKind.Primary : Ui.ButtonKind.Secondary) { HorizontalAlignment = HorizontalAlignment.Stretch };
                AutomationProperties.SetName(b, "Nível " + name + (name == level ? " (escolhido)" : ""));
                b.Click += (_, _) => { level = name; PaintLevels(); };
                Grid.SetColumn(b, i * 2);
                levelRow.Children.Add(b);
            }
        }
        PaintLevels();
        var where = MaiText("", TextStyleKind.Footnote, UrbeTheme.Text3, 8);
        void PaintWhere()
        {
            var folder = host.Connection?.Folder ?? "Mai/";
            where.Text = "As notas vão para “" + folder + "Curso …/”. O que você já escreveu nelas nunca é sobrescrito.";
        }
        PaintWhere();
        var message = MaiText("", TextStyleKind.Footnote, UrbeTheme.Danger, 8);
        message.IsVisible = false;
        var send = Action("Enviar pedido", true);
        var cancel = Action("Voltar", false);
        cancel.Click += (_, _) => finish(false);
        MaiCourseRequest? request = null;   // kept across retries: the same key means the same job, never two courses
        async void Send()
        {
            var budgetLines = new List<MaiBudgetLine>();
            if (!string.IsNullOrWhiteSpace(budget.Text))
            {
                var parts = budget.Text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length != 2) { message.Text = "Escreva o limite como número e unidade, por exemplo: 2 USD."; message.IsVisible = true; return; }
                budgetLines.Add(new MaiBudgetLine(parts[1], parts[0].Replace(',', '.')));
            }
            var lines = (outline.Text ?? "").Split('\n').Select(l => l.Trim().TrimStart('-', '*', ' ')).Where(l => l.Length > 0);
            var fresh = new MaiCourseRequest(topic.Text ?? "", level, lines, null, budgetLines, request?.Key);
            request = fresh;
            send.IsEnabled = false;
            var problem = await host.SubmitAsync(fresh);
            send.IsEnabled = true;
            if (problem is null) { finish(true); return; }
            message.Text = problem; message.IsVisible = true;
        }
        topic.TextChanged += (_, _) => { message.IsVisible = false; };
        send.Click += (_, _) => Send();
        body.Children.Add(MaiLabel("Assunto")); body.Children.Add(topic);
        body.Children.Add(MaiLabel("Nível")); body.Children.Add(levelRow);
        body.Children.Add(MaiLabel("Roteiro esperado")); body.Children.Add(outline);
        body.Children.Add(MaiLabel("Limite de custo")); body.Children.Add(budget);
        body.Children.Add(where);
        body.Children.Add(message);
        var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("*,10,*"), Margin = new Thickness(0, 16, 0, 0) };
        Grid.SetColumn(send, 2);
        actions.Children.Add(cancel);
        actions.Children.Add(send);
        body.Children.Add(actions);
        return (body, false, null, topic);
    });

    /// <summary>"Conexão" with the Mai: off by default; address, token (never shown), link, agent. The token stays on this device, never in the vault.</summary>
    private Task<bool> MaiConnectionAsync(IMaiHost host) => Open<bool>(finish =>
    {
        var body = new StackPanel();
        body.Children.Add(Head("Conexão com a Mai", "Desligada, nada sai do aparelho e o Numa não muda em nada. O token fica só neste aparelho, nunca no vault.", () => finish(false)));
        var close = Action("Fechar", false);
        close.Click += (_, _) => finish(false);
        if (!host.Available)
        {
            body.Children.Add(MaiText("Abra a pasta de um vault para conectar a Mai.", TextStyleKind.Footnote, UrbeTheme.Text3, 8));
            body.Children.Add(new Border { Margin = new Thickness(0, 20, 0, 0), Child = close });
            return (body, false, null, close);
        }
        var saved = host.Connection;
        var enabled = new Ui.UrbeToggleRow("Usar a Mai neste vault", host.Enabled);
        var url = MaiField(saved?.Url ?? "", "https://mai.exemplo.com", "Endereço da Mai");
        var token = MaiField("", saved is null ? "Cole o token da Mai" : "Guardado; vazio mantém", "Token de acesso da Mai", secret: true);
        var link = MaiField(saved?.LinkId ?? "", "nlk_…", "Vínculo da pasta designada");
        var agent = MaiField(saved?.AgentId ?? "", "agt_…", "Agente que faz o trabalho");
        var folder = MaiField(saved?.Folder ?? "Mai/", "Mai/", "Pasta designada deste vault");
        var message = MaiText("", TextStyleKind.Footnote, UrbeTheme.Danger, 8);
        message.IsVisible = false;
        void Say(string? problem, string? ok = null) { message.IsVisible = problem is not null || ok is not null; message.Text = problem ?? ok ?? ""; message.Foreground = UrbeTheme.Brush(problem is not null ? UrbeTheme.Danger : UrbeTheme.Ok); }
        string? Save()
        {
            var problem = host.Apply(enabled.IsChecked, url.Text ?? "", token.Text ?? "", link.Text ?? "", agent.Text ?? "", folder.Text ?? "");
            if (problem is not null) { Say(problem); return problem; }
            token.Text = ""; token.PlaceholderText = "Guardado; vazio mantém";
            Say(null, enabled.IsChecked ? "Salvo. A Mai está ligada neste vault." : "Salvo. A Mai está desligada.");
            return null;
        }
        var save = Action("Salvar", true);
        save.Click += (_, _) => Save();
        var test = new Ui.UrbeButton("Testar conexão", Ui.ButtonKind.Secondary) { HorizontalAlignment = HorizontalAlignment.Stretch };
        test.Click += async (_, _) =>
        {
            if (Save() is not null) return;
            var problem = await host.TestAsync();
            Say(problem, problem is null ? "Conexão boa: a Mai reconheceu o token e o vínculo." : null);
            folder.Text = host.Connection?.Folder ?? folder.Text;
        };
        var forget = new Ui.UrbeButton("Esquecer conexão", Ui.ButtonKind.Ghost) { HorizontalAlignment = HorizontalAlignment.Stretch, IsVisible = saved is not null };
        forget.Click += (_, _) => { host.Forget(); url.Text = link.Text = agent.Text = ""; folder.Text = "Mai/"; token.PlaceholderText = "Cole o token da Mai"; Say(null, "A conexão foi esquecida neste aparelho."); };
        body.Children.Add(new Border { Margin = new Thickness(0, 4, 0, 0), Child = enabled });
        body.Children.Add(MaiLabel("Endereço da Mai")); body.Children.Add(url);
        body.Children.Add(MaiLabel("Token de acesso")); body.Children.Add(token);
        body.Children.Add(MaiLabel("Vínculo")); body.Children.Add(link);
        body.Children.Add(MaiLabel("Agente")); body.Children.Add(agent);
        body.Children.Add(MaiLabel("Pasta designada")); body.Children.Add(folder);
        body.Children.Add(message);
        var tools = new Grid { ColumnDefinitions = new ColumnDefinitions("*,8,*"), Margin = new Thickness(0, 12, 0, 0) };
        Grid.SetColumn(forget, 2);
        tools.Children.Add(test);
        tools.Children.Add(forget);
        body.Children.Add(tools);
        var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("*,10,*"), Margin = new Thickness(0, 8, 0, 0) };
        Grid.SetColumn(save, 2);
        actions.Children.Add(close);
        actions.Children.Add(save);
        body.Children.Add(actions);
        return (body, false, () => Save(), enabled);
    });
}
