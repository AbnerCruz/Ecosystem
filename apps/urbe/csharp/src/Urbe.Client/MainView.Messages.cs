using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Urbe.Client.Ui;

namespace Urbe.Client;

public sealed partial class MainView
{
    private readonly MessagesInbox? _injectedInbox;
    public MessagesInbox? Messages
    {
        get
        {
            if (_injectedInbox is not null) return _injectedInbox;
#if NUMA_IDENTITY_PILOT
            return DeviceLogin?.CurrentMessages;
#else
            return null;
#endif
        }
        init => _injectedInbox = value;
    }

    private IReadOnlyList<DialogItem> MessageActions(bool availableOnly = false)
    {
        if (Messages is { Ended.IsCancellationRequested: false } inbox)
            return [new DialogItem("Mensagens", Detail: "Conversas desta conta", Run: () => OpenMessagesAsync(inbox))];
#if NUMA_IDENTITY_PILOT
        if (DeviceLogin is { HasSession: true, HasMessagesRegistration: true, AuthenticatedAccount: { } account } device)
            return [new DialogItem("Mensagens", Detail: "Conversas desta conta", Run: () => OpenRegisteredMessagesAsync(device, account))];
        if (!availableOnly && DeviceLogin?.HasSession == true)
            return [new DialogItem("Mensagens", Detail: "Acesso indisponível para esta conta", Run: () =>
                Dialogs.AlertAsync("Mensagens", "O acesso a Mensagens ainda não está disponível para esta conta."))];
#endif
        return [];
    }

#if NUMA_IDENTITY_PILOT
    private bool _openingMessages;

    private async Task OpenRegisteredMessagesAsync(NumaDeviceLogin device, NumaAccount account)
    {
        if (_openingMessages || device != DeviceLogin || account != device.AuthenticatedAccount) return;
        _openingMessages = true;
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(account.SignedOut);
        void OnDetach(object? sender, VisualTreeAttachmentEventArgs args) => lifetime.Cancel();
        DetachedFromVisualTree += OnDetach;
        try
        {
            await Dialogs.MessagesTransition.WaitAsync(lifetime.Token);
            if (Dialogs.IsOpen || lifetime.IsCancellationRequested || device != DeviceLogin) return;
            MessagesInbox? inbox;
            try { inbox = await device.OpenRegisteredMessagesAsync(account, lifetime.Token); }
            catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or JsonException
                or Ecosystem.Identity.Client.SessionException or OperationCanceledException or TimeoutException)
            { inbox = null; }
            if (lifetime.IsCancellationRequested || device != DeviceLogin || account != device.AuthenticatedAccount || Dialogs.IsOpen) return;
            if (inbox != null) await OpenMessagesAsync(inbox);
            else await Dialogs.AlertAsync("Mensagens", "O acesso a Mensagens ainda não está disponível para esta conta.");
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        finally
        {
            DetachedFromVisualTree -= OnDetach;
            _openingMessages = false;
        }
    }
#endif

    private async Task OpenMessagesAsync(MessagesInbox inbox)
    {
        if (Dialogs.IsOpen || inbox.Ended.IsCancellationRequested || !ReferenceEquals(Messages, inbox)) return;
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(inbox.Ended);
        void OnDetach(object? sender, VisualTreeAttachmentEventArgs args) => lifetime.Cancel();
        DetachedFromVisualTree += OnDetach;
        Task? activeDialog = null;
        using var ended = lifetime.Token.Register(() => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (activeDialog is { IsCompleted: false }) Dialogs.Cancel();
        }));
        try
        {
            // ChooseAsync completes before its queued dialog has relinquished the card.
            // A synchronous list result must not cancel a progress dialog that has yet to open.
            await Dialogs.MessagesTransition.WaitAsync(lifetime.Token);
            if (lifetime.IsCancellationRequested || Dialogs.IsOpen || !ReferenceEquals(Messages, inbox)) return;
            var waiting = Dialogs.AlertAsync("Mensagens", "Consultando conversas desta conta…", "Cancelar");
            activeDialog = waiting;
            var loading = inbox.ListAsync(lifetime.Token);
            await Task.WhenAny(waiting, loading);
            if (waiting.IsCompleted)
            {
                lifetime.Cancel();
                try { await loading; }
                catch (Exception ex) when (ex is OperationCanceledException or HttpRequestException or InvalidDataException or JsonException) { }
                return;
            }
            Dialogs.Cancel();
            await waiting;
            await Dialogs.MessagesTransition.WaitAsync(lifetime.Token);
            var entries = await loading;
            if (lifetime.IsCancellationRequested || Dialogs.IsOpen) return;
            if (entries.Count == 0)
            {
                await (activeDialog = Dialogs.AlertAsync("Mensagens", "Não há conversas disponíveis para esta conta."));
                return;
            }
            var selecting = Dialogs.ChooseAsync("Mensagens", entries.Select(e => new DialogItem(e.Title, Detail: e.Participants)).ToArray());
            activeDialog = selecting;
            var choice = await selecting;
            await Dialogs.MessagesTransition.WaitAsync(lifetime.Token);
            if (choice is not { } index || lifetime.IsCancellationRequested || !ReferenceEquals(Messages, inbox)) return;
            var receive = CaptureNoteDestination(inbox, lifetime.Token);
            var panel = Dialogs.MessagesAsync(inbox.Open(entries[index]), entries[index], receive != null);
            activeDialog = panel;
            if (await panel is { } selected && receive != null)
            {
                await Dialogs.MessagesTransition.WaitAsync(lifetime.Token);
                await receive(selected, dialog => activeDialog = dialog);
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or InvalidDataException or JsonException)
        {
            if (lifetime.IsCancellationRequested || Dialogs.IsOpen) return;
            await (activeDialog = Dialogs.AlertAsync("Mensagens", ex switch
            {
                HttpRequestException { StatusCode: HttpStatusCode.Unauthorized } => "Sessão indisponível. Entre novamente na Conta Abi.",
                HttpRequestException { StatusCode: HttpStatusCode.Forbidden } => "Esta conta não tem acesso a Mensagens.",
                InvalidDataException or JsonException => "O serviço não confirmou o contrato de Mensagens.",
                _ => "Não foi possível consultar as conversas. Tente novamente."
            }));
        }
        finally
        {
            activeDialog = null;
            DetachedFromVisualTree -= OnDetach;
        }
    }
}

public sealed partial class UrbeDialogs
{
    internal Task MessagesTransition => _queue;

    internal Task<NoteSelection?> MessagesAsync(SharedConversation conversation, MessagesInbox.Entry entry, bool canReceive) =>
        Open<NoteSelection?>(finish =>
    {
        var pane = new ConversationPane(conversation, entry, () => finish(null), canReceive ? finish : null);
        void Resize() => pane.Height = Math.Max(184, Bounds.Height * .84 - 62);
        Resize();
        void OnSize(object? sender, SizeChangedEventArgs e) => Resize();
        SizeChanged += OnSize;
        pane.DetachedFromVisualTree += (_, _) => SizeChanged -= OnSize;
        return (pane, null, null, null);
    });
}

// A single in-memory draft for this conversation and session, including across sheet closes.
// The host owns authentication and discovery. Only explicit text and the conversation ID leave here.
internal sealed class SharedConversation
{
    public delegate Task<JsonNode?> Command(string name, JsonObject args, string? idempotencyKey, CancellationToken ct, Action? dispatching = null);
    internal readonly string Id;
    internal readonly Command Call;
    internal readonly MessagesInbox Inbox;
    internal readonly CancellationToken Ended;
    internal string Draft = "";
    internal (string Body, string Key)? Pending;

    internal SharedConversation(string conversationId, Command command, CancellationToken ended, MessagesInbox inbox)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
        Inbox = inbox;
        Ended = ended;
        Id = conversationId;
        Call = command ?? throw new ArgumentNullException(nameof(command));
    }
}

// Adapted from the P32 narrow-screen probe. No local history store.
internal sealed class ConversationPane : Grid
{
    private readonly StackPanel _history = new() { Spacing = 10, Name = "MessageHistory" };
    private readonly TextBox _draft = new() { MinHeight = 48, MaxLines = 3, MaxLength = 100_000, PlaceholderText = "Mensagem",
        TextWrapping = TextWrapping.Wrap, Name = "MessageDraft", IsEnabled = false };
    private readonly Button _send = new UrbeButton("Enviar", ButtonKind.Primary) { MinHeight = 48, Name = "MessageSend", IsEnabled = false };
    private readonly Button _refresh = new UrbeButton("Atualizar") { MinHeight = 48, Name = "MessageRefresh" };
    private readonly Button _work = new UrbeButton("Ver andamento")
        { MinHeight = 48, Name = "MessageWork", IsVisible = false };
    private sealed record StopRequest(string Message, MessagesInbox.Work Work);
    private readonly Dictionary<StopRequest, StackPanel> _offers = [];
    private readonly Dictionary<string, TextBlock> _requests = new(StringComparer.Ordinal);
    private readonly TextBlock _status = new() { Name = "MessageStatus", TextWrapping = TextWrapping.Wrap, Foreground = UrbeTheme.Brush(UrbeTheme.Text2) };
    private readonly CancellationTokenSource _lifetime;
    private readonly CancellationToken _viewToken;
    private readonly SharedConversation _conversation;
    private readonly Action<NoteSelection>? _select;
    private readonly ScrollViewer _scroll;
    private const int PageSize = 50;
    private const int PagesPerRefresh = 4;
    private long _cursor;
    private bool _hasMore;
    private bool _busy, _authorized, _denied, _trackActiveWork;
    private Task _reading = Task.CompletedTask;
    private bool _refreshFailed;
    private CancellationTokenSource? _longWait;

    internal ConversationPane(SharedConversation conversation, MessagesInbox.Entry entry, Action close,
        Action<NoteSelection>? select = null)
    {
        _select = select;
        _conversation = conversation;
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(conversation.Ended);
        _viewToken = _lifetime.Token;
        RowDefinitions = new("Auto,Auto,*,Auto,Auto");
        RowSpacing = 6;
        var back = new UrbeIconButton(UrbeTheme.Icons.Close, "Fechar mensagens")
            { MinHeight = 48, MinWidth = 48, Name = "MessageClose" };
        back.Click += (_, _) => close();
        var header = new Grid { ColumnDefinitions = new("*,Auto,Auto"), Children =
            { new TextBlock { Text = entry.Title, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeight.SemiBold, FontSize = 17,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, Foreground = UrbeTheme.Brush(UrbeTheme.Text) }, _refresh, back } };
        SetColumn(_refresh, 1);
        SetColumn(back, 2);
        _scroll = new ScrollViewer { Content = _history };
        var row = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 6, Children = { _draft, _send } };
        SetColumn(_send, 1);
        Children.Add(header);
        Children.Add(_scroll);
        Children.Add(_status);
        Children.Add(row);
        var members = new TextBlock { Text = "Participantes · " + entry.Participants, Name = "MessageParticipants",
            TextWrapping = TextWrapping.Wrap, Foreground = UrbeTheme.Brush(UrbeTheme.Text2) };
        var context = new ScrollViewer { MaxHeight = 48, Content = members };
        var details = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 6, Children = { context, _work } };
        SetColumn(_work, 1);
        Children.Add(details);
        SetRow(details, 1);
        SetRow(_scroll, 2);
        SetRow(_status, 3);
        SetRow(row, 4);
        AutomationProperties.SetName(_draft, "Mensagem");
        _draft.TextChanged += (_, _) =>
        {
            if (conversation.Ended.IsCancellationRequested || !_authorized || _conversation.Pending != null || _viewToken.IsCancellationRequested) return;
            conversation.Draft = _draft.Text ?? "";
            _send.IsEnabled = !_busy && !string.IsNullOrWhiteSpace(conversation.Draft);
        };
        bool detached = false;
        DetachedFromVisualTree += (_, _) =>
        {
            if (detached) return;
            detached = true;
            if (_authorized && !conversation.Ended.IsCancellationRequested && conversation.Pending == null) conversation.Draft = _draft.Text ?? "";
            _lifetime.Cancel();
            _lifetime.Dispose();
        };
        Loaded += FollowWhileOpen;
        _refresh.Click += async (_, _) => await RunAsync(false);
        _work.Click += async (_, _) => await RunAsync(false, track: true);
        _send.Click += async (_, _) => await RunAsync(true);
    }

    private async void FollowWhileOpen(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Loaded -= FollowWhileOpen;
        await RunAsync(false);
        var seconds = 5;
        try
        {
            while (!_denied && !_viewToken.IsCancellationRequested)
            {
                using var wait = CancellationTokenSource.CreateLinkedTokenSource(_viewToken);
                _longWait = seconds > 5 ? wait : null;
                try { await _conversation.Inbox.WaitForUpdates(TimeSpan.FromSeconds(seconds), wait.Token); }
                catch (OperationCanceledException) when (wait.IsCancellationRequested)
                {
                    seconds = 5;
                    continue;
                }
                finally { _longWait = null; }
                if (_viewToken.IsCancellationRequested || _denied) return;
                // Keep older pages explicit. Never start a background send, login or task.
                if (_busy || !_authorized || _hasMore || !IsEffectivelyVisible ||
                    TopLevel.GetTopLevel(this) is Window { IsActive: false } ||
                    (OperatingSystem.IsAndroid() && UrbeApp.ActiveView is not { TableResumePaused: false }))
                {
                    seconds = 5;
                    continue;
                }
                var before = _cursor;
                _reading = RunAsync(false, track: _trackActiveWork, automatic: true);
                await _reading;
                seconds = before != _cursor ? 5 : Math.Min(seconds * 2, _trackActiveWork ? 15 : 60);
            }
        }
        catch (OperationCanceledException) when (_viewToken.IsCancellationRequested) { }
    }

    private void OfferStop(StopRequest target, TextBlock label)
    {
        if (_offers.ContainsKey(target)) return;
        var stop = new UrbeButton("Cancelar pedido") { Name = "MessageStop" };
        var confirm = new UrbeButton("Confirmar cancelamento", ButtonKind.Danger) { Name = "MessageConfirmStop" };
        var keep = new UrbeButton("Manter pedido") { Name = "MessageKeep" };
        var choice = new StackPanel { Spacing = 4, Children = { confirm, keep }, IsVisible = false };
        var panel = new StackPanel { Children = { stop, choice } };
        _offers.Add(target, panel);
        ((StackPanel)label.Parent!).Children.Add(panel);
        stop.Click += (_, _) => { stop.IsVisible = false; choice.IsVisible = true; };
        keep.Click += (_, _) => { choice.IsVisible = false; stop.IsVisible = true; };
        confirm.Click += async (_, _) =>
        {
            if (_busy || !choice.IsEffectivelyVisible || _offers.GetValueOrDefault(target) != panel) return;
            choice.IsVisible = false;
            stop.IsVisible = true;
            await RunAsync(false, track: true, stop: target);
        };
    }

    private async Task RunAsync(bool sending, bool track = false, bool automatic = false, StopRequest? stop = null)
    {
        if (_busy || _denied || _viewToken.IsCancellationRequested) return;
        var body = _draft.Text?.Trim();
        if (sending && (!_authorized || string.IsNullOrEmpty(body))) return;
        var ct = _viewToken;
        var confirmed = false;
        string? stopStatus = null;
        var before = _cursor;
        try
        {
            if (!automatic)
            {
                _busy = true;
                _send.IsEnabled = _refresh.IsEnabled = _work.IsEnabled = _draft.IsEnabled = false;
                // Serialize a tap behind the outstanding authenticated read. Never cancel
                // token renewal or drop a tap because a quiet refresh was in flight.
                await _reading;
                _longWait?.Cancel();
                if (_denied || ct.IsCancellationRequested) return;
                if (stop != null && (!_authorized || !_offers.ContainsKey(stop))) return;
                _status.Text = sending ? "Enviando…" : track ? "Consultando trabalhos…" : "Buscando mensagens…";
            }
            if (stop != null)
            {
                _status.Text = "Cancelando pedido…";
                try
                {
                    await _conversation.Inbox.CancelOwnAsync(stop.Message, stop.Work, ct);
                    stopStatus = "Cancelamento confirmado.";
                }
                catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound
                    or HttpStatusCode.Conflict)
                {
                    stopStatus = "O pedido não pôde ser cancelado. Confira o andamento.";
                }
                catch (Exception ex) when (!ct.IsCancellationRequested &&
                    (ex is HttpRequestException { StatusCode: not HttpStatusCode.Unauthorized } or InvalidDataException
                        or OperationCanceledException or JsonException))
                {
                    stopStatus = "Sem confirmação do cancelamento. Confira o andamento.";
                }
                ct.ThrowIfCancellationRequested();
            }
            if (sending)
            {
                if (_conversation.Pending is { } pending && pending.Body != body) throw new InvalidDataException();
                var key = _conversation.Pending?.Key ?? Guid.NewGuid().ToString("N");
                // An unavailable identity check leaves the original text editable. Once
                // dispatch starts, even a failed recheck on retry must keep the same key.
                var receipt = await _conversation.Call("messages.send", new JsonObject
                    { ["conversation_id"] = _conversation.Id, ["body"] = body }, key, ct,
                    () =>
                    {
                        _conversation.Draft = body!;
                        _conversation.Pending = (body!, key);
                    });
                ct.ThrowIfCancellationRequested();
                if (receipt is not JsonObject ack || !Matches(ack) || !Text(ack, "id", out _) || Sequence(ack) <= 0)
                    throw new InvalidDataException();
                confirmed = true;
                _conversation.Pending = null;
                _draft.Text = _conversation.Draft = "";
            }
            Dictionary<string, List<MessagesInbox.Work>>? work = null;
            if (track)
            {
                try { work = await _conversation.Inbox.RecentWorkAsync(ct); }
                catch (HttpRequestException ex) when (ex.StatusCode == null || (int)ex.StatusCode >= 500)
                {
                    // A temporarily unavailable optional query must not stall chat.
                }
                ct.ThrowIfCancellationRequested();
                // On temporary chat failure, retry only work still visible by grant.
                _trackActiveWork = work != null && _trackActiveWork;
                foreach (var label in _requests.Values)
                {
                    label.IsVisible = false;
                    label.Text = "";
                }
            }
            // Recheck membership and session against the conversation before showing any run.
            await ReadAsync(ct);
            ct.ThrowIfCancellationRequested();
            if (track)
            {
                foreach (var (target, panel) in _offers.ToArray())
                {
                    if (work != null && work.TryGetValue(target.Message, out var current) &&
                        current.Count == 1 && current[0] == target.Work) continue;
                    ((StackPanel)panel.Parent!).Children.Remove(panel);
                    _offers.Remove(target);
                }
            }
            var matched = false;
            if (work != null)
            {
                _trackActiveWork = false;
                foreach (var (id, tasks) in work)
                {
                    if (!_requests.TryGetValue(id, out var label)) continue;
                    matched = true;
                    _trackActiveWork |= tasks.Any(t => t.State is "queued" or "acquired" or "running" or "waiting");
                    label.Text = string.Join("\n", tasks.Select(WorkText));
                    label.IsVisible = true;
                    if (tasks is [{ CanCancel: true } task])
                    {
                        OfferStop(new(id, task), label);
                    }
                    if (stop?.Message == id && tasks.Any(t => t.ExecutionId == stop.Work.ExecutionId && t.State == "cancelled"))
                        stopStatus = "Pedido cancelado.";
                }
            }
            if (!_authorized) _draft.Text = _conversation.Draft;
            _authorized = true;
            if (automatic && !track && before == _cursor && !_refreshFailed) return;
            _refreshFailed = false;
            _status.Text = _conversation.Pending != null ? "Sem confirmação. Confira antes de reenviar."
                : stopStatus != null ? stopStatus
                : track && work == null ? "O acompanhamento não está disponível para esta conta."
                : work != null ? (matched
                ? "Andamento dos pedidos recentes na conversa." : "Nenhum trabalho recente visível para estes pedidos.")
                : confirmed ? "Gravada no servidor" : _hasMore ? "Há mais mensagens no histórico." : _cursor == 0 ? "Ainda não há mensagens." : "Conversa atualizada";
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
        {
            _authorized = false;
            _denied = true;
            _history.Children.Clear();
            _requests.Clear();
            _offers.Clear();
            _draft.Text = ""; // Retain only in this session until access is checked again.
            _status.Text = ex.StatusCode == HttpStatusCode.Unauthorized ? "Sessão encerrada." : "Conversa indisponível para esta conta.";
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or InvalidDataException or JsonException)
        {
            if (track)
            {
                foreach (var panel in _offers.Values) ((StackPanel)panel.Parent!).Children.Remove(panel);
                _offers.Clear();
            }
            _refreshFailed = !sending;
            _status.Text = _conversation.Pending != null ? "Sem confirmação. Tente enviar novamente."
                : stopStatus != null ? stopStatus
                : confirmed ? "Gravada. Toque em Atualizar para consultar o histórico."
                : !sending ? "Não foi possível atualizar. Tente novamente."
                : "Mensagem não enviada. Você pode editar e tentar novamente.";
        }
        finally
        {
            if (!automatic) _busy = false;
            _work.IsVisible = _requests.Count != 0;
            _work.IsEnabled = _refresh.IsEnabled = !_busy && !_denied && !ct.IsCancellationRequested;
            _draft.IsReadOnly = _conversation.Pending != null;
            _draft.IsEnabled = !_busy && _authorized && !ct.IsCancellationRequested;
            _send.IsEnabled = _draft.IsEnabled && !string.IsNullOrWhiteSpace(_draft.Text);
        }
    }

    private static string WorkText(MessagesInbox.Work work)
    {
        var state = work.State switch
        {
            "queued" => "Na fila",
            "acquired" => "Em preparação",
            "running" => "Em execução",
            "waiting" => "Aguardando",
            "completed" => "Execução concluída",
            "cancelled" => "Cancelada",
            "failed" => "Falhou",
            _ => "Estado desconhecido"
        };
        return $"{state} · {work.Agent}";
    }

    private async Task ReadAsync(CancellationToken ct)
    {
        for (var pageIndex = 0; pageIndex < PagesPerRefresh; pageIndex++)
        {
            var response = await _conversation.Call("messages.list", new JsonObject
                { ["conversation_id"] = _conversation.Id, ["after_seq"] = _cursor, ["limit"] = PageSize }, null, ct);
            ct.ThrowIfCancellationRequested();
            if (response is not JsonObject page || page["items"] is not JsonArray items || items.Count > PageSize ||
                page["has_more"] is not JsonValue flag || !flag.TryGetValue<bool>(out var more) || (more && items.Count == 0))
                throw new InvalidDataException();
            var next = _cursor;
            var rows = new List<(string Text, string? Request, MessagesInbox.Delivery? Delivery)>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var node in items)
            {
                if (node is not JsonObject message || !Matches(message) || Sequence(message) <= next ||
                    !Text(message, "sender_id", out var sender) || !Text(message, "body", out var text))
                    throw new InvalidDataException();
                next = Sequence(message);
                var author = Text(message, "sender_name", out var name) ? name : sender;
                if (Text(message, "sender_kind", out var kind) && kind == "agent") author += " (agente)";
                string? request = null;
                if (_conversation.Inbox.CanTrack(sender))
                {
                    if (!Text(message, "id", out var id) || !ids.Add(id) || _requests.ContainsKey(id))
                        throw new InvalidDataException();
                    request = id;
                }
                rows.Add(($"{author} · {text}", request, _select == null ? null : _conversation.Inbox.NoteReference(message)));
            }
            var follow = ChatViewportPolicy.MayAutoFollow(_scroll.Extent.Height - _scroll.Viewport.Height - _scroll.Offset.Y <= 1, false);
            foreach (var (text, request, delivery) in rows)
            {
                var line = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = UrbeTheme.Brush(UrbeTheme.Text) };
                if (delivery != null && _select != null && _requests.Count > 0)
                {
                    var review = new UrbeButton("Revisar nota") { MinHeight = 48, Name = "MessageReviewNote" };
                    review.Click += (_, _) =>
                    {
                        if (!_busy && _authorized && !_denied && !_viewToken.IsCancellationRequested)
                            _select(new(delivery, _requests.Keys.ToHashSet(StringComparer.Ordinal)));
                    };
                    _history.Children.Add(new StackPanel { Spacing = 4, Children = { line, review } });
                }
                else if (request == null) _history.Children.Add(line);
                else
                {
                    var label = new TextBlock { Name = "MessageWorkState", IsVisible = false,
                        TextWrapping = TextWrapping.Wrap, Foreground = UrbeTheme.Brush(UrbeTheme.Text2) };
                    _requests.Add(request, label);
                    _history.Children.Add(new StackPanel { Spacing = 4, Children = { line, label } });
                }
            }
            _cursor = next;
            _hasMore = more;
            _refresh.Content = more ? "Carregar mais" : "Atualizar";
            if (follow && rows.Count > 0) _scroll.ScrollToEnd();
            if (!more) return;
        }
    }

    private bool Matches(JsonObject item) => Text(item, "conversation_id", out var id) && id == _conversation.Id;
    private static long Sequence(JsonObject item) => item["seq"] is JsonValue n && n.TryGetValue<long>(out var seq) ? seq : 0;
    private static bool Text(JsonObject item, string field, out string value)
    {
        value = item[field] is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";
        return !string.IsNullOrWhiteSpace(value);
    }
}
