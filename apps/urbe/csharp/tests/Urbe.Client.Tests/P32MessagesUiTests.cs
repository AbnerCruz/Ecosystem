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

    [Fact]
    public async Task P32_WorkIsScopedToOwnReceiptsAndDoesNotGrantOrRevokeChat() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var binding = new MessagesBinding(new Uri("https://messages.invalid"), "https://issuer.invalid",
                "numa-fixture", "messages", "subject", "instance", "participant");
            var handler = new MessagesFixture { WithWork = true };
            using var inbox = new MessagesInbox(binding, _ => Task.FromResult<MessagesAccess?>(new(binding, "fixture")), handler);
            var entry = Assert.Single(await inbox.ListAsync(TestContext.Current.CancellationToken));
            var pane = new ConversationPane(inbox.Open(entry), entry, () => { });
            var window = new Window { Width = 390, Height = 780, Content = pane };
            T Named<T>(string name) where T : Control => pane.GetLogicalDescendants().OfType<T>().Single(x => x.Name == name);
            var work = Named<Button>("MessageWork");
            var draft = Named<TextBox>("MessageDraft");
            async Task ClickWork()
            {
                work.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Until(() => work.IsEnabled || !work.IsVisible);
            }
            try
            {
                window.Show();
                await Until(() => work.IsVisible && work.IsEnabled);
                draft.Text = "rascunho";
                await ClickWork();
                var label = Named<TextBlock>("MessageWorkState");
                Assert.True(label.IsVisible);
                Assert.Equal("Em execução · Agente", label.Text);
                handler.DenyWork = true;
                await ClickWork();
                Assert.False(label.IsVisible);
                Assert.True(draft.IsEnabled);
                Assert.Equal("rascunho", draft.Text);
                Assert.Equal("O acompanhamento não está disponível para esta conta.", Named<TextBlock>("MessageStatus").Text);

                // A successful work query cannot override a lost conversation membership.
                handler.DenyWork = false;
                handler.DenyChat = true;
                await ClickWork();
                Assert.False(work.IsVisible);
                Assert.False(draft.IsEnabled);
                Assert.Empty(Named<StackPanel>("MessageHistory").Children);
                Assert.Equal(3, handler.Paths.Count(p => p == "commands/executions.list"));
                Assert.DoesNotContain("commands/messages.send", handler.Paths);
                return true;
            }
            finally { window.Close(); }

            static async Task Until(Func<bool> predicate)
            {
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                while (!predicate())
                {
                    Dispatcher.UIThread.RunJobs();
                    await Task.Delay(10, deadline.Token);
                }
            }
        }, TestContext.Current.CancellationToken));

    private sealed class MessagesFixture : HttpMessageHandler
    {
        internal bool WithWork, DenyWork, DenyChat;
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
            if ((path == "commands/executions.list" && DenyWork) || (path == "commands/messages.list" && DenyChat))
                return new HttpResponseMessage(HttpStatusCode.Forbidden);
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
                "commands/executions.list" when WithWork => JsonNode.Parse("""
                    {"data":[{"trigger":"message:mine","id":"a","state":"running","agent_name":"Agente","agent_id":"agt"},
                    {"trigger":"message:peer","id":"b","state":"failed","agent_name":"Outro","agent_id":"other"},
                    {"trigger":"message:mine-extra","id":"c","state":"completed","agent_name":"Outro","agent_id":"other"}]}
                    """)!,
                "commands/messages.list" => await PageAsync(request, ct),
                _ => throw new InvalidOperationException("Request outside the tested history path.")
            };
            if (WithWork && path == "openapi.json")
                response["paths"]!["/api/v1/commands/executions.list"] = JsonNode.Parse("""{"post":{"operationId":"executions_list"}}""");
            if (WithWork && path == "catalog")
                response["data"]!.AsArray().Add(JsonNode.Parse("""{"name":"executions.list","mode":"query","auth":"self"}"""));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(response) };
        }

        private async Task<JsonNode> PageAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = await request.Content!.ReadFromJsonAsync<JsonObject>(ct);
            Assert.Equal("conversation", body!["conversation_id"]!.GetValue<string>());
            var cursor = body["after_seq"]!.GetValue<long>();
            Cursors.Add(cursor);
            if (WithWork)
            {
                // Equal display names must never select another participant's work.
                return JsonNode.Parse(cursor == 0 ? """
                    {"data":{"items":[
                      {"id":"peer","conversation_id":"conversation","seq":1,"sender_id":"other","sender_name":"Igual","body":"pedido"},
                      {"id":"mine","conversation_id":"conversation","seq":2,"sender_id":"participant","sender_name":"Igual","body":"pedido"}
                    ],"has_more":false}}
                    """ : """{"data":{"items":[],"has_more":false}}""")!;
            }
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
