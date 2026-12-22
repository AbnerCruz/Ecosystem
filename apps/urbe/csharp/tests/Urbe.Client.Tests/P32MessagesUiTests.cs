using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;

namespace Urbe.Client.Tests;

public sealed partial class HeadlessUiTests
{
    [Fact]
    public async Task P32_MenuLoadsOrderedHistoryOnceAndClosesOnAccountEnd() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var binding = new MessagesBinding(new Uri("https://messages.invalid"), "https://issuer.invalid",
                "numa-fixture", "messages", "subject", "instance", "participant");
            var handler = new MessagesFixture();
            using var inbox = new MessagesInbox(binding, _ => Task.FromResult<MessagesAccess?>(new(binding, "fixture")), handler);
            var view = new MainView { Messages = inbox };
            var window = new Window { Width = 390, Height = 780, Content = view };
            window.Show();
            Task? menu = null;
            try
            {
                await view.LoadAsync([]);
                view.ShowNotes();
                menu = view.ShowNotesMenuAsync();
                await Until(() => HasText("Mensagens"));
                ClickButtonWithText(view.Dialogs, "Mensagens");
                await Until(() => HasText("Conversa A"));
                ClickButtonWithText(view.Dialogs, "Conversa A");
                await Until(() => HasText("Há mais mensagens no histórico."));
                var refresh = view.Dialogs.GetLogicalDescendants().OfType<Button>().Single(b => b.Name == "MessageRefresh");
                Assert.Equal("Carregar mais", refresh.Content);
                Assert.Equal([0L, 1L, 2L, 3L], handler.Cursors);
                refresh.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await handler.FifthStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
                refresh.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                handler.Continue.TrySetResult();
                await Until(() => HasText("Conversa atualizada"));
                Assert.Equal([0L, 1L, 2L, 3L, 4L], handler.Cursors);
                Assert.Equal(Enumerable.Range(1, 5).Select(i => $"Pessoa · mensagem {i}"),
                    view.Dialogs.GetLogicalDescendants().OfType<TextBlock>()
                        .Select(t => t.Text).Where(t => t?.StartsWith("Pessoa · mensagem ") == true));
                inbox.Dispose();
                await Until(() => !view.Dialogs.IsOpen);
                Assert.False(HasText("Pessoa · mensagem 1"));
                return true;
            }
            finally { window.Close(); }

            bool HasText(string text) => view.Dialogs.GetLogicalDescendants().OfType<TextBlock>().Any(t => t.Text == text);

            async Task Until(Func<bool> predicate)
            {
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                while (!predicate())
                {
                    Dispatcher.UIThread.RunJobs();
                    if (menu?.IsFaulted == true) await menu;
                    if (deadline.IsCancellationRequested)
                        throw new TimeoutException("Painel: " + string.Join(" | ",
                            view.Dialogs.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text))
                            + " / consultas: " + string.Join(", ", handler.Paths));
                    await Task.Delay(10);
                }
            }
        }, TestContext.Current.CancellationToken));

    private sealed class MessagesFixture : HttpMessageHandler
    {
        internal readonly List<string> Paths = [];
        internal readonly List<long> Cursors = [];
        internal readonly TaskCompletionSource FifthStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Continue = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            const string root = "/api/v1/";
            var path = request.RequestUri!.AbsolutePath[root.Length..];
            Paths.Add(path);
            Assert.Equal("messages.invalid", request.RequestUri.Host);
            Assert.Equal(path == "openapi.json" ? null : "fixture", request.Headers.Authorization?.Parameter);
            JsonNode response = path switch
            {
                "openapi.json" => JsonNode.Parse("""
                    {"info":{"version":"1"},"paths":{"/api/v1/commands/conversations.list":{"post":{"operationId":"conversations_list"}},
                    "/api/v1/commands/messages.list":{"post":{"operationId":"messages_list"}},
                    "/api/v1/commands/messages.send":{"post":{"operationId":"messages_send"}}}}
                    """)!,
                "whoami" => JsonNode.Parse("""{"data":{"you":"participant","instance_id":"instance","is_owner":false}}""")!,
                "catalog" => JsonNode.Parse("""
                    {"data":[{"name":"conversations.list","auth":"self","mode":"query"},
                    {"name":"messages.list","auth":"self","mode":"query"},{"name":"messages.send","auth":"self","mode":"mutate"}]}
                    """)!,
                "commands/conversations.list" => JsonNode.Parse("""
                    {"data":[{"id":"conversation","title":"Conversa A","participant_names":"Pessoa"}]}
                    """)!,
                "commands/messages.list" => await PageAsync(request, ct),
                _ => throw new InvalidOperationException("Request outside the tested history path.")
            };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(response) };
        }

        private async Task<JsonNode> PageAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = await request.Content!.ReadFromJsonAsync<JsonObject>(ct);
            Assert.Equal("conversation", body!["conversation_id"]!.GetValue<string>());
            var cursor = body["after_seq"]!.GetValue<long>();
            Cursors.Add(cursor);
            if (cursor == 4)
            {
                FifthStarted.TrySetResult();
                await Continue.Task.WaitAsync(ct);
            }

            var item = new JsonObject { ["conversation_id"] = "conversation", ["seq"] = cursor + 1,
                ["sender_id"] = "person", ["sender_name"] = "Pessoa", ["body"] = $"mensagem {cursor + 1}" };
            return new JsonObject { ["data"] = new JsonObject { ["items"] = new JsonArray(item), ["has_more"] = cursor < 4 } };
        }
    }
}
