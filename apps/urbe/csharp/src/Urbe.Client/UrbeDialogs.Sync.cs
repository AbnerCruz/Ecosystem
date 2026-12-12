using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Urbe.Core.Sync;

namespace Urbe.Client;

public sealed partial class UrbeDialogs
{
    /// <summary>
    /// "Sincronização" of the open vault: the switch (off by default), the server, the space and the token, the live state, and
    /// "Sincronizar agora". Nothing is sent anywhere until it is turned on with a server. The token field never shows the saved token.
    /// </summary>
    public async Task SyncAsync(INoteSyncSettingsHost host)
    {
        IDisposable? watch = null;
        try
        {
            await Open<bool>(finish =>
            {
                TextBox Field(string value, string placeholder, string name, bool secret = false)
                {
                    var box = new TextBox
                    {
                        Text = value, PlaceholderText = placeholder, MinHeight = 46, Padding = new Thickness(14, 10), CornerRadius = new CornerRadius(12),
                        FontFamily = UrbeTheme.UiFont, FontSize = UrbeTokens.Type.Body.Size, Background = UrbeTheme.Brush(UrbeTheme.Bg), Foreground = UrbeTheme.Brush(UrbeTheme.Text),
                        BorderBrush = UrbeTheme.Brush(UrbeTheme.Line2), BorderThickness = new Thickness(1), CaretBrush = UrbeTheme.Brush(UrbeTheme.Accent),
                        PasswordChar = secret ? '•' : default
                    };
                    box.Resources["TextControlBackgroundFocused"] = UrbeTheme.Brush(UrbeTheme.Bg);
                    box.Resources["TextControlBackgroundPointerOver"] = UrbeTheme.Brush(UrbeTheme.Bg);
                    box.Resources["TextControlBorderBrushFocused"] = UrbeTheme.Brush(UrbeTheme.Accent);
                    AutomationProperties.SetName(box, name);
                    return box;
                }
                TextBlock Label(string text) => new() { Text = text, FontFamily = UrbeTheme.UiFont, FontSize = UrbeTokens.Type.Label.Size, FontWeight = UrbeTokens.Type.Label.Weight, Foreground = UrbeTheme.Brush(UrbeTheme.Text2), Margin = new Thickness(0, 10, 0, 6) };
                TextBlock Note(string text) => new() { Text = text, FontFamily = UrbeTheme.UiFont, FontSize = UrbeTokens.Type.Footnote.Size, LineHeight = UrbeTokens.Type.Footnote.LineHeight, Foreground = UrbeTheme.Brush(UrbeTheme.Text3), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 8, 2, 0) };

                var body = new StackPanel();
                body.Children.Add(Head("Sincronização", "Mantém este vault igual em outros aparelhos, por um servidor que você escolhe. Desligada, nada sai do aparelho.", () => finish(false)));
                var close = Action("Fechar", false);
                close.Click += (_, _) => finish(true);
                if (!host.Available)
                {
                    body.Children.Add(Note("Este vault ou este aparelho ainda não pode sincronizar: é preciso abrir a pasta de um vault que possa ser alterado e cujo aparelho guarde o estado da sincronização."));
                    body.Children.Add(new Border { Margin = new Thickness(0, 20, 0, 0), Child = close });
                    return (body, false, () => finish(true), close);
                }

                var saved = host.Connection;
                var enabled = new Ui.UrbeToggleRow("Sincronizar este vault", host.Enabled);
                var url = Field(saved?.Url ?? "", "https://sync.exemplo.com", "Endereço do servidor");
                var space = Field(saved?.Space ?? "", "nome-do-espaco", "Espaço deste vault no servidor");
                var token = Field("", saved is null ? "Cole o token do servidor" : "Guardado; vazio mantém", "Token de acesso", secret: true);

                var seen = new Ui.UrbeButton("Já vi os conflitos", Ui.ButtonKind.Secondary) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
                var dot = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 5, 0, 0) };
                var statusLabel = new TextBlock { FontFamily = UrbeTheme.UiFont, FontSize = UrbeTokens.Type.Callout.Size, FontWeight = FontWeight.SemiBold, Foreground = UrbeTheme.Brush(UrbeTheme.Text), TextWrapping = TextWrapping.Wrap };
                var statusDetail = new TextBlock { FontFamily = UrbeTheme.UiFont, FontSize = UrbeTokens.Type.Footnote.Size, LineHeight = UrbeTokens.Type.Footnote.LineHeight, Foreground = UrbeTheme.Brush(UrbeTheme.Text2), TextWrapping = TextWrapping.Wrap, IsVisible = false };
                var card = new Border
                {
                    Margin = new Thickness(0, 16, 0, 0), Padding = new Thickness(14, 12), CornerRadius = new CornerRadius(12), Background = UrbeTheme.Brush(UrbeTheme.Surface2),
                    BorderBrush = UrbeTheme.Brush(UrbeTheme.Line2), BorderThickness = new Thickness(1),
                    Child = new Grid
                    {
                        ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 12,
                        Children = { dot, new StackPanel { Spacing = 4, [Grid.ColumnProperty] = 1, Children = { statusLabel, statusDetail, seen } } }
                    }
                };
                var message = new TextBlock { IsVisible = false, FontFamily = UrbeTheme.UiFont, FontSize = UrbeTokens.Type.Footnote.Size, FontWeight = FontWeight.Medium, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 10, 2, 0) };
                var syncNow = Action("Sincronizar agora", false);
                var forget = new Ui.UrbeButton("Esquecer token", Ui.ButtonKind.Secondary) { HorizontalAlignment = HorizontalAlignment.Stretch };
                AutomationProperties.SetName(forget, "Esquecer o token deste aparelho");
                var save = Action("Salvar", true);

                void Paint()
                {
                    var s = host.Status;
                    var (color, label) = s.Phase switch
                    {
                        NoteSyncPhase.Off => (UrbeTheme.Text3, s.Label),
                        NoteSyncPhase.Syncing => (UrbeTheme.Accent, s.Label),
                        NoteSyncPhase.UpToDate => (UrbeTheme.Ok, s.Label),
                        NoteSyncPhase.Conflict => (UrbeTheme.Warn, s.Label),
                        NoteSyncPhase.NeedsReview => (UrbeTheme.Warn, s.Label),
                        NoteSyncPhase.Error => (UrbeTheme.Danger, s.Label),
                        _ => (UrbeTheme.Text3, s.Label)
                    };
                    dot.Background = UrbeTheme.Brush(color);
                    statusLabel.Text = label;
                    var detail = host.Enabled ? s.Explanation : null;
                    statusDetail.Text = detail ?? "";
                    statusDetail.IsVisible = !string.IsNullOrEmpty(detail);
                    syncNow.IsEnabled = host.Enabled && s.Phase is not (NoteSyncPhase.Syncing or NoteSyncPhase.NeedsReview) && host.Connection is not null;
                    seen.IsVisible = s.Phase == NoteSyncPhase.Conflict;
                    forget.IsVisible = host.Connection is not null;
                    AutomationProperties.SetName(card, "Estado da sincronização: " + label + (string.IsNullOrEmpty(detail) ? "" : ". " + detail));
                }
                var problemShown = false;
                void Say(string? problem, string? ok = null)
                {
                    problemShown = problem is not null;
                    message.IsVisible = problem is not null || ok is not null;
                    message.Text = problem ?? ok ?? "";
                    message.Foreground = UrbeTheme.Brush(problem is not null ? UrbeTheme.Danger : UrbeTheme.Ok);
                }
                void Save()
                {
                    var problem = host.Apply(enabled.IsChecked, url.Text ?? "", space.Text ?? "", token.Text ?? "");
                    if (problem is not null) { Say(problem); return; }
                    token.Text = "";
                    token.PlaceholderText = "Guardado; vazio mantém";
                    Say(null, enabled.IsChecked ? "Salvo. A sincronização está ligada." : "Salvo. A sincronização está desligada.");
                    Paint();
                }
                url.TextChanged += (_, _) => { if (problemShown) Say(null); };
                space.TextChanged += (_, _) => { if (problemShown) Say(null); };
                token.TextChanged += (_, _) => { if (problemShown) Say(null); };
                enabled.Changed += _ => { if (problemShown) Say(null); };
                save.Click += (_, _) => Save();
                syncNow.Click += async (_, _) => { Say(null); await host.SyncNowAsync(); Paint(); };
                seen.Click += (_, _) => host.AcknowledgeConflicts();
                forget.Click += (_, _) => { host.ForgetConnection(); url.Text = space.Text = ""; token.PlaceholderText = "Cole o token do servidor"; Say(null, "O token deste aparelho foi esquecido."); Paint(); };
                watch = host.WatchStatus(Paint);
                Paint();

                card.Margin = new Thickness(0, 12, 0, 0);
                body.Children.Add(card);
                body.Children.Add(new Border { Margin = new Thickness(0, 4, 0, 0), Child = enabled });
                body.Children.Add(Label("Endereço do servidor")); body.Children.Add(url);
                body.Children.Add(Label("Espaço deste vault")); body.Children.Add(space);
                body.Children.Add(Label("Token de acesso")); body.Children.Add(token);
                body.Children.Add(Note("O token fica só neste aparelho, nunca no vault. Prefira endereços https."));
                // the message, "Sincronizar agora"/"Esquecer token" and Fechar/Salvar stay in view under the fields (a phone sheet is shorter than the form)
                var footer = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
                footer.Children.Add(message);
                var tools = new Grid { ColumnDefinitions = new ColumnDefinitions("*,8,Auto"), Margin = new Thickness(0, 12, 0, 0) };
                Grid.SetColumn(forget, 2);
                tools.Children.Add(syncNow);
                tools.Children.Add(forget);
                footer.Children.Add(tools);
                var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("*,10,*"), Margin = new Thickness(0, 8, 0, 0) };
                Grid.SetColumn(save, 2);
                actions.Children.Add(close);
                actions.Children.Add(save);
                footer.Children.Add(actions);
                return (new StickyFooterBody(body, footer), false, Save, enabled);
            });
        }
        finally { watch?.Dispose(); }
    }
}
