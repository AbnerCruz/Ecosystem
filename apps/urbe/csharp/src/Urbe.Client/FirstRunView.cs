using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Urbe.Core;

namespace Urbe.Client;

/// <summary>
/// UC-58 (16/10/2026, without the world since ADD-0028): the first opening, in three steps — the notes' folder, how the
/// app looks and the Assistente's model (or later). Each step is skippable and writes nothing before its own choice; it
/// can be done again from Configurações → Configuração inicial.
/// </summary>
public sealed class FirstRunView : Grid
{
    private readonly StackPanel _body = new() { Spacing = 14, MaxWidth = 520, Margin = new Thickness(24, 40), VerticalAlignment = VerticalAlignment.Center };
    private int _step;
    private bool _connecting, _connectionFailed, _picking;
    internal bool IsConnectingAccount => _connecting;

    /// <summary>Escolher pasta: the host opens the folder picker; true when a vault was opened.</summary>
    public Func<Task<bool>>? ChooseFolder { get; set; }
    public Func<Task>? RestoreBackup { get; set; }
    public Func<Task<bool>>? ConnectAccount { get; set; }
    public Func<Task<bool>>? OpenExistingFolder { get; set; }
    public Func<bool>? ConnectionPending { get; set; }
    public Func<bool>? AccountConnected { get; set; }
    public Func<string?>? SelectedFolder { get; set; }
    public Func<Task<bool>>? ChangeFolder { get; set; }
    public bool CreatesManagedFolder { get; set; }
    internal void RefreshAccountSetup()
    {
        if (IsVisible && _step == 1 && !_connecting && ConnectAccount != null) Show(1);
    }
    /// <summary>A theme chosen (its id); the host saves it in Personalização/tema.json.</summary>
    public Func<string, Task>? ChooseTheme { get; set; }
    /// <summary>Done: true when the person asked to connect a model now.</summary>
    public event Action<bool>? Finished;

    /// <summary>The step shown now (0 pasta, 1 aparência, 2 Assistente) — tests.</summary>
    public int Step => _step;

    public FirstRunView()
    {
        IsVisible = false;
        ZIndex = 5;
        Background = UrbeTheme.Brush(UrbeTheme.Bg);
        Children.Add(new ScrollViewer { Content = _body });
    }

    public void Start(int step = 0)
    {
        IsVisible = true;
        _connectionFailed = false;
        Show(step);
    }

    private void Show(int step)
    {
        _step = step;
        _body.Children.Clear();
        _body.Children.Add(new TextBlock { Text = "Passo " + (step + 1) + " de " + (ConnectAccount is null ? 3 : 2), FontSize = UrbeTokens.Type.Footnote.Size, Foreground = UrbeTheme.Brush(UrbeTheme.Text3) });
        switch (step)
        {
            case 0:
                Title("Bem-vindo ao Numa");
                Text(ConnectAccount is null ? "Escolha uma pasta para suas notas Markdown. Os arquivos são seus e podem ser abertos em outros programas." : CreatesManagedFolder ? "Escolha onde guardar seus arquivos. O Numa criará Numa/Local nesse local." : "Escolha onde guardar seus arquivos. Eles ficam no aparelho.");
                async Task PickFolder()
                {
                    if (_picking || ChooseFolder is not { } choose) return;
                    _picking = true; Show(0);
                    bool chosen = false;
                    try { chosen = await choose(); }
                    finally { _picking = false; }
                    Show(chosen ? 1 : 0);
                }
                if (_picking) Text("Aguardando escolha da pasta…");
                if (ConnectAccount is null) Buttons(("Escolher pasta", true, PickFolder), ("Agora não", false, () => { Finish(false); return Task.CompletedTask; }));
                else
                {
                    Buttons(("Escolher pasta", true, PickFolder));
                    if (OpenExistingFolder is { } existing)
                    {
                        Text("Já tem arquivos Numa? Abra a pasta anterior sem vincular o conteúdo à conta.");
                        Buttons(("Abrir pasta existente (somente local)", false, async () =>
                        {
                            if (await existing()) Finish(false);
                        }));
                    }
                }
                if (RestoreBackup is { } restore)
                {
                    Text("Já usa outra versão? Mantenha a pasta original e restaure o ZIP em uma pasta vazia.");
                    Buttons(("Restaurar backup (.zip)", false, restore));
                }
                break;
            case 1 when ConnectAccount is not null:
                Title("Conectar à Conta Abi");
                if (SelectedFolder?.Invoke() is { Length: > 0 } location) FolderCard(location);
                Text("Use a mesma Conta Abi. A sincronização é automática e você pode editar offline.");
                Text("O que você criou antes de conectar fica em Local. Você escolhe se quer copiar.");
                if (_connecting) Text("Conectando…");
                else if (ConnectionPending?.Invoke() == true)
                    Text("Conta conectada. O cofre será preparado automaticamente assim que o serviço estiver disponível.");
                else if (_connectionFailed)
                    Text(AccountConnected?.Invoke() == true
                        ? "Conta conectada, mas o cofre não foi confirmado. Seus arquivos continuam locais."
                        : "Não foi possível conectar. Seus arquivos continuam na pasta escolhida.");
                if (ConnectionPending?.Invoke() != true)
                    Buttons(("Conectar", true, ConnectAsync), ("Continuar offline", false, () => { if (!_connecting) Finish(false); return Task.CompletedTask; }));
                else Buttons(("Continuar offline", true, () => { Finish(false); return Task.CompletedTask; }));


                break;
            case 1:
                Title("Aparência");
                Text("Escolha um tema. Ele fica em Personalização/tema.json, na sua pasta, e dá para mudar tudo depois em Personalização.");
                var themes = new WrapPanel { Orientation = Orientation.Horizontal };
                foreach (var (id, name, light, colors) in LegacyCustomizeTheme.PresetData)
                {
                    var bg = colors.First(c => c.Key == "fundo").Hex;
                    var accent = colors.First(c => c.Key == "destaque").Hex;
                    var text = colors.First(c => c.Key == "texto").Hex;
                    var chip = new Button
                    {
                        Content = new StackPanel
                        {
                            Orientation = Orientation.Horizontal, Spacing = 8,
                            Children = { new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), Background = UrbeTheme.Brush(accent) }, new TextBlock { Text = name, Foreground = UrbeTheme.Brush(text), VerticalAlignment = VerticalAlignment.Center } }
                        },
                        Background = UrbeTheme.Brush(bg), BorderBrush = UrbeTheme.Brush(UrbeTheme.Line2), BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 8), Margin = new Thickness(0, 0, 8, 8), MinHeight = 48
                    };
                    AutomationProperties.SetName(chip, "Tema " + name);
                    var theme = id;
                    chip.Click += async (_, _) => { if (ChooseTheme is not null) await ChooseTheme(theme); Show(2); };
                    themes.Children.Add(chip);
                }
                _body.Children.Add(themes);
                Buttons(("Manter o atual", false, () => { Show(2); return Task.CompletedTask; }));
                break;
            default:
                Title("Assistente");
                Text("O Assistente pesquisa, escreve e organiza suas notas com um modelo de IA que você escolhe. A chave fica só neste aparelho, nunca na pasta das notas.");
                Buttons(("Conectar um modelo", true, () => { Finish(true); return Task.CompletedTask; }),
                    ("Deixar para depois", false, () => { Finish(false); return Task.CompletedTask; }));
                break;
        }
    }

    private async Task ConnectAsync()
    {
        if (_connecting || ConnectAccount is not { } connect) return;
        _connecting = true;
        _connectionFailed = false;
        Show(1);
        bool ready = false;
        try { ready = await connect(); }
        catch (OperationCanceledException) { }
        finally { _connecting = false; }
        if (ready) Finish(false);
        else { _connectionFailed = true; Show(1); }
    }

    internal void CompleteAccountSetup()
    {
        if (IsVisible && !_connecting) Finish(false);
    }

    private void Finish(bool connect)
    {
        IsVisible = false;
        Finished?.Invoke(connect);
    }

    private void Title(string text) =>
        _body.Children.Add(new TextBlock { Text = text, FontSize = 30, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.Bold, Foreground = UrbeTheme.Brush(UrbeTheme.Text) });

    private void Text(string text) =>
        _body.Children.Add(new TextBlock { Text = text, FontSize = UrbeTokens.Type.Body.Size, TextWrapping = TextWrapping.Wrap, Foreground = UrbeTheme.Brush(UrbeTheme.Text2), LineHeight = 24 });

    private void FolderCard(string location)
    {
        var caption = new TextBlock { Text = "Pasta escolhida no aparelho", FontSize = UrbeTokens.Type.Footnote.Size, FontWeight = FontWeight.SemiBold,
            Foreground = UrbeTheme.Brush(UrbeTheme.Text2) };
        var path = new TextBlock { Text = location, FontSize = UrbeTokens.Type.Callout.Size, TextWrapping = TextWrapping.Wrap,
            Foreground = UrbeTheme.Brush(UrbeTheme.Text) };
        var content = new StackPanel { Spacing = 6, Children = { caption, path } };
        if (ChangeFolder is { } change && AccountConnected?.Invoke() != true && ConnectionPending?.Invoke() != true)
        {
            var link = new Button
            {
                Content = new TextBlock { Text = "Escolher outra pasta", FontSize = UrbeTokens.Type.Footnote.Size, Foreground = UrbeTheme.Brush(UrbeTheme.Accent) },
                IsEnabled = !_picking && !_connecting, Height = 44, Padding = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Left, Background = Brushes.Transparent, BorderThickness = new Thickness(0)
            };
            AutomationProperties.SetName(link, "Escolher outra pasta");
            link.Click += async (_, _) =>
            {
                if (_picking || _connecting) return;
                _picking = true; Show(1);
                try { await change(); }
                finally { _picking = false; Show(1); }
            };
            content.Children.Add(link);
        }
        _body.Children.Add(new Border { Background = UrbeTheme.Brush(UrbeTheme.Surface), CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14), Child = content });
    }

    private void Buttons(params (string Label, bool Primary, Func<Task> Run)[] buttons)
    {
        var row = new StackPanel { Spacing = 8, Margin = new Thickness(0, 8, 0, 0) };
        foreach (var (label, primary, run) in buttons)
        {
            var b = new Ui.UrbeButton(label, primary ? Ui.ButtonKind.Primary : Ui.ButtonKind.Ghost)
            {
                IsEnabled = !_connecting && !_picking, HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            b.Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
                Foreground = b.Foreground, Margin = new Thickness(0, 8) };
            b.Click += async (_, _) => await run();
            row.Children.Add(b);
        }
        _body.Children.Add(row);
    }
}
