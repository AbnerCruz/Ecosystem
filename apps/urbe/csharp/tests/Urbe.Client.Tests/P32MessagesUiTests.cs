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

    [Fact]
    public async Task P33_ConversationAndArtifactReadAreNotCopyRights()
    {
        var ct = TestContext.Current.CancellationToken;
        var binding = new MessagesBinding(new Uri("https://messages.invalid"), "https://issuer.invalid",
            "numa-fixture", "messages", "subject", "instance", "participant");
        Task<MessagesAccess?> Access(CancellationToken _) => Task.FromResult<MessagesAccess?>(new(binding, "fixture"));
        var row = JsonNode.Parse("""
            {"conversation_id":"conversation","id":"delivery","sender_id":"other","sender_kind":"agent","seq":3,"refs":["art_1"]}
            """)!.AsObject();
        var file = JsonNode.Parse("""
            {"id":"art_1","version":1,"owner_id":"other","source":"principal:other/exec:c","classification":"org",
             "organization_id":"org_1","media_type":"text/plain","content":"nota","size":4,"hash_verified":true,"truncated":false}
            """)!.AsObject();
        file["sha256"] = Core.Mutation.NoteRevision.Of("nota");
        MessagesFixture Server() => new() { WithWork = true, Artifact = file, Delivery = row };
        using var chatOnly = new MessagesInbox(binding, Access, Server());
        await chatOnly.ListAsync(ct);
        Assert.Null(chatOnly.NoteReference(row));

        int decisions = 0;
        using var inbox = new MessagesInbox(binding, Access, Server())
        {
            MayCopyToNotes = (grant, _) => { decisions++; return ValueTask.FromResult(false); }
        };
        await inbox.ListAsync(ct);
        var reference = Assert.IsType<MessagesInbox.Delivery>(inbox.NoteReference(row));
        Task<MessagesInbox.Preview> Review(string request) =>
            inbox.ReviewAsync(reference, new HashSet<string> { request }, "vault", ct);

        await Assert.ThrowsAsync<InvalidDataException>(() => Review("mine"));
        file["content"] = "novo"; // Same byte length, different revision despite the service's hash_verified flag.
        await Assert.ThrowsAsync<InvalidDataException>(() => Review("mine-extra"));
        file["content"] = "nota";
        file["owner_id"] = "unrelated";
        await Assert.ThrowsAsync<InvalidDataException>(() => Review("mine-extra"));
        Assert.Equal(0, decisions);
        file["owner_id"] = "other";
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Review("mine-extra"));
        Assert.Equal(1, decisions);
    }

    [Fact]
    public async Task P32_OpenConversationFollowsRepliesAndOnlyRequestedWorkUntilRevocation() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var binding = new MessagesBinding(new Uri("https://messages.invalid"), "https://issuer.invalid",
                "numa-fixture", "messages", "subject", "instance", "participant");
            var handler = new MessagesFixture { WithWork = true };
            var waits = new Queue<(TimeSpan Delay, TaskCompletionSource Tick)>();
            using var inbox = new MessagesInbox(binding, _ => Task.FromResult<MessagesAccess?>(new(binding, "fixture")), handler)
            {
                WaitForUpdates = (delay, token) =>
                {
                    var tick = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    waits.Enqueue((delay, tick));
                    return tick.Task.WaitAsync(token);
                }
            };
            var view = new MainView { Messages = inbox };
            var window = new Window { Width = 390, Height = 780, Content = view };
            window.Show();
            try
            {
                await view.LoadAsync([]);
                view.ShowNotes();
                var menu = view.ShowNotesMenuAsync();
                T? Find<T>(string name) where T : Control =>
                    view.Dialogs.GetLogicalDescendants().OfType<T>().SingleOrDefault(x => x.Name == name);
                async Task Until(Func<bool> ready)
                {
                    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    while (!ready())
                    {
                        if (menu.IsFaulted) await menu;
                        Dispatcher.UIThread.RunJobs();
                        await Task.Delay(10, deadline.Token);
                    }
                }
                bool Shows(string text) => view.Dialogs.GetLogicalDescendants().OfType<TextBlock>().Any(x => x.Text == text);
                await Until(() => Shows("Mensagens"));
                ClickButtonWithText(view.Dialogs, "Mensagens");
                await Until(() => Shows("Conversa A"));
                ClickButtonWithText(view.Dialogs, "Conversa A");
                await Until(() => Find<TextBox>("MessageDraft")?.IsEnabled == true);
                var draft = Find<TextBox>("MessageDraft")!;
                draft.Text = "em elaboração";
                async Task<TimeSpan> Advance()
                {
                    await Until(() => waits.Count > 0);
                    var (delay, tick) = waits.Dequeue();
                    tick.SetResult();
                    await Until(() => waits.Count > 0 || !draft.IsEnabled);
                    return delay;
                }
                handler.Reply = true;
                var pane = view.Dialogs.GetLogicalDescendants().OfType<ConversationPane>().Single();
                pane.IsVisible = false;
                await Advance();
                Assert.Equal(new long[] { 0 }, handler.Cursors);
                pane.IsVisible = true;
                var first = await Advance();
                Assert.True(Shows("Pessoa · resposta"));
                Assert.DoesNotContain("commands/executions.list", handler.Paths);
                Find<Button>("MessageWork")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Until(() => Shows("Em execução · Agente"));
                handler.Completed = true;
                await Advance();
                Assert.True(Shows("Execução concluída · Agente"));
                await Advance();
                Assert.True(await Advance() > first);
                Assert.Equal(2, handler.Paths.Count(x => x == "commands/executions.list"));
                Assert.Equal(new long[] { 0, 2, 3, 3, 3, 3 }, handler.Cursors);
                Assert.Equal(3, Find<StackPanel>("MessageHistory")!.Children.Count);
                Assert.Equal("em elaboração", draft.Text);
                Assert.True(draft.IsEnabled && !draft.IsReadOnly);
                // A tap racing an automatic read must wait for its membership verdict.
                handler.HoldRead = true;
                waits.Dequeue().Tick.SetResult();
                await Until(() => handler.ReadStarted.Task.IsCompleted);
                Assert.True(draft.IsEnabled);
                draft.Text = "continua editável";
                var send = Find<Button>("MessageSend")!;
                Assert.True(send.IsEnabled);
                send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Empty(handler.Sends);
                handler.DenyChat = true;
                handler.Continue.SetResult();
                await Until(() => Shows("Conversa indisponível para esta conta."));
                Assert.False(draft.IsEnabled);
                Assert.Empty(waits);
                Assert.Empty(Find<StackPanel>("MessageHistory")!.Children);
                Assert.Empty(handler.Sends);
                return true;
            }
            finally { window.Close(); }
        }, TestContext.Current.CancellationToken));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task P32_MenuStopsOnlyAnExplicitlyConfirmedOwnRequest(bool loseReceipt) =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var binding = new MessagesBinding(new Uri("https://messages.invalid"), "https://issuer.invalid",
                "numa-fixture", "messages", "subject", "instance", "participant");
            var handler = new MessagesFixture { WithWork = true, OfferCancel = true, LoseReceipt = loseReceipt };
            using var inbox = new MessagesInbox(binding, _ => Task.FromResult<MessagesAccess?>(new(binding, "fixture")), handler)
                { WaitForUpdates = (_, ct) => Task.Delay(Timeout.Infinite, ct) };
            var view = new MainView { Messages = inbox };
            var window = new Window { Width = 390, Height = 780, Content = view };
            window.Show();
            try
            {
                await view.LoadAsync([]);
                view.ShowNotes();
                var menu = view.ShowNotesMenuAsync();
                T? Find<T>(string name) where T : Control =>
                    view.Dialogs.GetLogicalDescendants().OfType<T>().SingleOrDefault(x => x.Name == name);
                async Task Until(Func<bool> ready)
                {
                    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    while (!ready())
                    {
                        if (menu.IsFaulted) await menu;
                        Dispatcher.UIThread.RunJobs();
                        await Task.Delay(10, deadline.Token);
                    }
                }
                bool Shows(string text) => view.Dialogs.GetLogicalDescendants().OfType<TextBlock>().Any(x => x.Text == text);
                await Until(() => Shows("Mensagens"));
                ClickButtonWithText(view.Dialogs, "Mensagens");
                await Until(() => Shows("Conversa A"));
                ClickButtonWithText(view.Dialogs, "Conversa A");
                await Until(() => Find<TextBox>("MessageDraft")?.IsEnabled == true);
                var draft = Find<TextBox>("MessageDraft")!;
                draft.Text = "preservado";
                async Task Tap(string name)
                {
                    var button = Find<Button>(name);
                    Assert.True(button is { IsEnabled: true, IsEffectivelyVisible: true }, name);
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Until(() => draft.IsEnabled);
                }
                await Tap("MessageWork");
                await Tap("MessageStop");
                await Tap("MessageKeep");
                Assert.Empty(handler.Stops);
                await Tap("MessageStop");
                handler.RefuseCancel = true;
                await Tap("MessageConfirmStop");
                Assert.True(Shows("Em execução · Agente"));
                Assert.False(Shows("Cancelada · Agente"));
                Assert.Null(Find<Button>("MessageStop"));
                Assert.Equal("preservado", draft.Text);

                handler.RefuseCancel = false;
                await Tap("MessageWork");
                await Tap("MessageStop");
                await Tap("MessageConfirmStop");
                Assert.True(Shows("Cancelada · Agente"));
                Assert.Null(Find<Button>("MessageStop"));
                Assert.Equal("preservado", draft.Text);
                Assert.Empty(handler.Sends);
                Assert.Equal(new[] { "numa-stop:mine:a", "numa-stop:mine:a" }, handler.Stops);
                return true;
            }
            finally { window.Close(); }
        }, TestContext.Current.CancellationToken));

    [Fact]
    public async Task P32_MenuKeepsUnsentDraftEditableAndRetriesUncertainSendOnce() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var binding = new MessagesBinding(new Uri("https://messages.invalid"), "https://issuer.invalid",
                "numa-fixture", "messages", "subject", "instance", "participant");
            var handler = new MessagesFixture { WithWork = true };
            using var inbox = new MessagesInbox(binding, _ => Task.FromResult<MessagesAccess?>(new(binding, "fixture")), handler);
            var view = new MainView { Messages = inbox };
            var window = new Window { Width = 390, Height = 780, Content = view };
            window.Show();
            try
            {
                await view.LoadAsync([]);
                view.ShowNotes();
                var menu = view.ShowNotesMenuAsync();
                T? Find<T>(string name) where T : Control =>
                    view.Dialogs.GetLogicalDescendants().OfType<T>().SingleOrDefault(x => x.Name == name);
                async Task Until(Func<bool> ready)
                {
                    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    while (!ready())
                    {
                        if (menu.IsFaulted) await menu;
                        Dispatcher.UIThread.RunJobs();
                        await Task.Delay(10, deadline.Token);
                    }
                }
                bool Shows(string text) => view.Dialogs.GetLogicalDescendants().OfType<TextBlock>().Any(x => x.Text == text);
                await Until(() => Shows("Mensagens"));
                ClickButtonWithText(view.Dialogs, "Mensagens");
                await Until(() => Shows("Conversa A"));
                ClickButtonWithText(view.Dialogs, "Conversa A");
                await Until(() => Find<TextBox>("MessageDraft")?.IsEnabled == true);
                var draft = Find<TextBox>("MessageDraft")!;
                var send = Find<Button>("MessageSend")!;
                async Task Send()
                {
                    await Until(() => send.IsEnabled);
                    send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Until(() => draft.IsEnabled);
                }
                draft.Text = "  primeiro texto  ";
                handler.NoConnection = true;
                await Send();
                Assert.Empty(handler.Sends);
                Assert.False(draft.IsReadOnly);
                Assert.Equal("  primeiro texto  ", draft.Text);
                Assert.True(Shows("Mensagem não enviada. Você pode editar e tentar novamente."));

                handler.NoConnection = false;
                draft.Text = "corrigido";
                await Send(); // The server received the POST, but its receipt was lost.
                Assert.True(draft.IsReadOnly);
                var original = Assert.Single(handler.Sends);
                Assert.Equal("corrigido", original.Body);
                Assert.False(string.IsNullOrWhiteSpace(original.Key));
                handler.NoConnection = true;
                await Send(); // A failed recheck must not unlock an uncertain send.
                Assert.True(draft.IsReadOnly);
                Assert.Single(handler.Sends);
                handler.NoConnection = false;
                await Send();
                Assert.Equal(new[] { original, original }, handler.Sends);
                Assert.True(Shows("Gravada no servidor"));
                Assert.False(draft.IsReadOnly);
                Assert.Equal("", draft.Text);
                return true;
            }
            finally { window.Close(); }
        }, TestContext.Current.CancellationToken));

    private sealed class MessagesFixture : HttpMessageHandler
    {
        internal bool OfferCancel, RefuseCancel, Cancelled, LoseReceipt;
        internal readonly List<string> Stops = [];
        internal bool WithWork, DenyWork, DenyChat, NoConnection, Reply, Completed, HoldRead;
        internal readonly TaskCompletionSource ReadStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly List<(string Key, string Body)> Sends = [];
        internal JsonObject? Artifact, Delivery;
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
            if (path == "commands/messages.list" && HoldRead)
            {
                ReadStarted.TrySetResult();
                await Continue.Task.WaitAsync(ct);
            }
            if ((path == "commands/executions.list" && DenyWork) || (path == "commands/messages.list" && DenyChat))
                return new HttpResponseMessage(HttpStatusCode.Forbidden);
            if (path == "whoami" && NoConnection) return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            if (path == "commands/executions.cancel")
            {
                var data = await request.Content!.ReadFromJsonAsync<JsonObject>(ct);
                var target = Assert.Single(data!);
                Assert.Equal("id", target.Key);
                Assert.Equal("a", target.Value!.GetValue<string>());
                Stops.Add(request.Headers.GetValues("Idempotency-Key").Single());
                if (RefuseCancel) return new HttpResponseMessage(HttpStatusCode.Forbidden);
                Cancelled = true;
                if (LoseReceipt) throw new HttpRequestException("Lost cancellation confirmation");
                return new HttpResponseMessage(HttpStatusCode.OK)
                    { Content = JsonContent.Create(new { data = new { id = "a", cancelled = true } }) };
            }
            if (path == "commands/messages.send")
            {
                var data = await request.Content!.ReadFromJsonAsync<JsonObject>(ct);
                Assert.Equal("conversation", data!["conversation_id"]!.GetValue<string>());
                Sends.Add((request.Headers.GetValues("Idempotency-Key").Single(), data["body"]!.GetValue<string>()));
                if (Sends.Count == 1) throw new HttpRequestException("lost acknowledgment");
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new { data = new { id = "ack", conversation_id = "conversation", seq = 3 } })
                };
            }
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
                "commands/artifacts.read" when Artifact != null => new JsonObject { ["data"] = Artifact.DeepClone() },
                "commands/messages.list" when Delivery != null =>
                    new JsonObject { ["data"] = new JsonObject { ["items"] = new JsonArray(Delivery.DeepClone()), ["has_more"] = false } },
                "commands/messages.list" => await PageAsync(request, ct),
                _ => throw new InvalidOperationException("Request outside the tested history path.")
            };
            if (OfferCancel && path == "openapi.json")
                response["paths"]!["/api/v1/commands/executions.cancel"] = JsonNode.Parse("""{"post":{"operationId":"executions_cancel"}}""");
            if (OfferCancel && path == "catalog")
                response["data"]!.AsArray().Add(JsonNode.Parse("""{"name":"executions.cancel","mode":"mutate","auth":"grant"}"""));
            if (OfferCancel && path == "commands/executions.list")
            {
                response["data"]![0]!["can_cancel"] = !RefuseCancel && !Cancelled;
                if (Cancelled) response["data"]![0]!["state"] = "cancelled";
                response["data"]![1]!["can_cancel"] = true; // Never another participant's request.
            }
            if (Completed && path == "commands/executions.list")
                response["data"]![0]!["state"] = "completed";
            if (WithWork && path == "openapi.json")
                response["paths"]!["/api/v1/commands/executions.list"] = JsonNode.Parse("""{"post":{"operationId":"executions_list"}}""");
            if (WithWork && path == "catalog")
                response["data"]!.AsArray().Add(JsonNode.Parse("""{"name":"executions.list","mode":"query","auth":"self"}"""));
            if (Artifact != null && path == "openapi.json")
                response["paths"]!["/api/v1/commands/artifacts.read"] = JsonNode.Parse("""{"post":{"operationId":"artifacts_read"}}""");
            if (Artifact != null && path == "catalog")
                response["data"]!.AsArray().Add(JsonNode.Parse("""{"name":"artifacts.read","mode":"query","auth":"self"}"""));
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
                if (Reply && cursor == 2)
                    return JsonNode.Parse("""
                        {"data":{"items":[{"id":"answer","conversation_id":"conversation","seq":3,
                        "sender_id":"other","sender_name":"Pessoa","body":"resposta"}],"has_more":false}}
                        """)!;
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
