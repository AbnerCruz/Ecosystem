using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Institution.Android;
using Urbe.Client;

// Lab only. The host owns the authorized conversation and transport for the life of this pane.
internal sealed class ConversationPane : UserControl
{
    internal readonly TextBox Draft = new() { MinHeight = 48, PlaceholderText = "Mensagem", MaxLines = 3, TextWrapping = TextWrapping.Wrap };
    internal readonly Button Send = new() { Content = "Enviar", MinHeight = 48, MinWidth = 80, IsEnabled = false };
    internal readonly TextBlock Status = new() { Text = "Carregando…", TextWrapping = TextWrapping.Wrap };
    internal readonly StackPanel History = new() { Spacing = 8 };
    private readonly ConversationComposer composer;
    private long cursor;
    private bool open = true;

    internal ConversationPane(string conversation, CommandCall call)
    {
        composer = new(conversation);
        var row = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8, Children = { Draft, Send } };
        Grid.SetColumn(Send, 1);
        var title = new TextBlock { Text = "Mensagens", FontSize = 20 };
        var footer = new StackPanel { Spacing = 6, Children = { Status, row } };
        var scroll = new ScrollViewer { Content = History };
        DockPanel.SetDock(title, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        Content = new DockPanel { Margin = new Thickness(12), Children = { title, footer, scroll } };
        DetachedFromVisualTree += (_, _) => open = false;
        Send.Click += async (_, _) => await Submit();
        Loaded += async (_, _) =>
        {
            try
            {
                await Read();
                if (!open) return;
                Status.Text = "Conversa aberta";
                Send.IsEnabled = true;
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or InvalidDataException or System.Text.Json.JsonException)
            {
                Status.Text = "Não foi possível abrir a conversa.";
            }
        };

        async Task Read()
        {
            var follow = ChatViewportPolicy.MayAutoFollow(scroll.Extent.Height - scroll.Viewport.Height - scroll.Offset.Y <= 1, false);
            await ConversationHistoryCatchUp.Drain(cursor, async after =>
            {
                var page = await call("messages.list", new JsonObject
                    { ["conversation_id"] = conversation, ["after_seq"] = after, ["limit"] = 1 });
                var parsed = ConversationHistoryCatchUp.ParseOlder(page, long.MaxValue)
                    ?? throw new InvalidDataException();
                if (parsed.Items.Any(m => m!["seq"]!.GetValue<long>() <= after ||
                    m["conversation_id"]?.ToString() != conversation || m["body"] == null))
                    throw new InvalidDataException();
                return page;
            }, item =>
            {
                cursor = item["seq"]!.GetValue<long>();
                History.Children.Add(new TextBlock { Text = $"{item["sender_name"] ?? item["sender_id"]} · {item["body"]}",
                    TextWrapping = TextWrapping.Wrap });
            }, () => open);
            if (open && follow) scroll.ScrollToEnd();
        }

        async Task Submit()
        {
            if (!open || !Send.IsEnabled || string.IsNullOrWhiteSpace(Draft.Text)) return;
            Send.IsEnabled = Draft.IsEnabled = false;
            var attempt = composer.Prepare(Draft.Text);
            Status.Text = "Enviando…";
            var confirmed = false;
            try
            {
                var receipt = await call("messages.send", attempt.Arguments(), attempt.RequestId);
                if (!open || !composer.TryConfirm(attempt, receipt)) return;
                confirmed = true;
                Draft.Text = "";
                Status.Text = "Gravada no servidor";
                await Read();
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or InvalidDataException or System.Text.Json.JsonException)
            {
                if (confirmed) Status.Text = "Gravada. Reabra para atualizar o histórico.";
            }
            finally
            {
                if (!confirmed) Status.Text = "Sem confirmação. Confira ou tente novamente.";
                Send.IsEnabled = Draft.IsEnabled = open;
            }
        }
    }
}
