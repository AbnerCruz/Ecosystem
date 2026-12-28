using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Urbe.Client;

// A trusted host binds a single account to one service. Metadata never selects a destination.
// The issuer's subject and the service's principal need not use the same identifier.
public sealed record MessagesBinding(Uri Origin, string Issuer, string ClientId, string Audience,
    string Subject, string InstanceId, string PrincipalId);

public sealed class MessagesAccess(MessagesBinding binding, string bearer)
{
    internal MessagesBinding Binding { get; } = binding;
    internal AuthenticationHeaderValue Authorization { get; } = new("Bearer", bearer);
}

public sealed partial class MessagesInbox : IDisposable
{
    private readonly MessagesBinding _binding;
    private readonly Func<CancellationToken, Task<MessagesAccess?>> _acquire;
    private readonly HttpClient _http;
    private readonly CancellationTokenSource _ended = new();
    private int _disposed;
    private bool _workQuery, _cancelOwn;
    private readonly ConcurrentDictionary<string, SharedConversation> _open = new(StringComparer.Ordinal);
    internal Func<TimeSpan, CancellationToken, Task> WaitForUpdates { get; init; } = Task.Delay;
    internal CancellationToken Ended => _ended.Token;

    public MessagesInbox(MessagesBinding binding, Func<CancellationToken, Task<MessagesAccess?>> acquire)
        : this(binding, acquire, new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false, UseProxy = false }) { }

    internal MessagesInbox(MessagesBinding binding, Func<CancellationToken, Task<MessagesAccess?>> acquire, HttpMessageHandler handler)
    {
        var root = binding.Origin;
        if (!root.IsAbsoluteUri || root.UserInfo.Length != 0 || root.PathAndQuery != "/" || root.Fragment.Length != 0 ||
            !(root.Scheme == Uri.UriSchemeHttps && root.IsDefaultPort ||
              root.Scheme == Uri.UriSchemeHttp && root.Host == "127.0.0.1") ||
            new[] { binding.Issuer, binding.ClientId, binding.Audience, binding.Subject, binding.InstanceId,
                binding.PrincipalId }.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Incomplete messaging binding");
        _binding = binding;
        _acquire = acquire;
        _http = new HttpClient(handler)
            { BaseAddress = root, Timeout = TimeSpan.FromSeconds(10) };
    }

    public sealed record Entry(string Id, string Title, string Participants);
    public async Task<IReadOnlyList<Entry>> ListAsync(CancellationToken ct)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, Ended);
        var token = linked.Token;
        token.ThrowIfCancellationRequested();
        // Only inspect the locally supported v1 paths. Never follow servers, refs or operation URLs.
        var access = await AuthorizeAsync(token);
        var api = await RequestAsync("openapi.json", null, null, null, token);
        string[] commands = ["conversations.list", "messages.list", "messages.send"];
        if (api["info"] is not JsonObject info || StringField(info, "version") != "1" ||
            api["paths"] is not JsonObject paths) throw new InvalidDataException();

        var catalog = await RequestAsync("catalog", access, null, null, token);
        if (catalog["data"] is not JsonArray entries) throw new InvalidDataException();
        bool Declared(string name) =>
            paths["/api/v1/commands/" + name] is JsonObject path && path["post"] is JsonObject op &&
            StringField(op, "operationId") == name.Replace('.', '_') &&
            entries.OfType<JsonObject>().Count(x => StringField(x, "name") == name &&
                StringField(x, "auth") == (name == "executions.cancel" ? "grant" : "self") &&
                StringField(x, "mode") == (name is "messages.send" or "executions.cancel" ? "mutate" : "query")) == 1;
        if (!commands.All(Declared)) throw new InvalidDataException();
        var response = await RequestAsync("commands/conversations.list", access, new(), null, token);
        if (response["data"] is not JsonArray conversations) throw new InvalidDataException();
        var items = new List<Entry>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in conversations)
        {
            if (node is not JsonObject row || StringField(row, "id") is not { } id || !ids.Add(id))
                throw new InvalidDataException();
            items.Add(new(id, StringField(row, "title") ?? id,
                StringField(row, "participant_names") ?? throw new InvalidDataException()));
        }
        token.ThrowIfCancellationRequested();
        _workQuery = Declared("executions.list");
        _cancelOwn = _workQuery && Declared("executions.cancel");
        _artifactQuery = Declared("artifacts.read");
        foreach (var id in _open.Keys.Where(id => !ids.Contains(id))) _open.TryRemove(id, out _);
        return items;
    }

    internal SharedConversation Open(Entry entry)
    {
        Ended.ThrowIfCancellationRequested();
        return _open.GetOrAdd(entry.Id, id => new SharedConversation(id, ExecuteAsync, Ended, this));
    }

    internal bool CanTrack(string sender) => _workQuery && sender == _binding.PrincipalId;

    internal sealed record Work(string ExecutionId, string AgentId, string Agent, string State, bool CanCancel = false);

    private static bool KeyPart(string id) =>
        id.Length is > 0 and <= 64 && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');

    // A missing reply must never result in a second automatic mutation. The
    // existing work query reconciles the outcome against the original request.
    internal async Task CancelOwnAsync(string message, Work work, CancellationToken ct)
    {
        if (!_cancelOwn || !work.CanCancel || !KeyPart(message) || !KeyPart(work.ExecutionId)) throw new InvalidDataException();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, Ended);
        var access = await AuthorizeAsync(linked.Token);
        var receipt = await RequestAsync("commands/executions.cancel", access, new() { ["id"] = work.ExecutionId },
            $"numa-stop:{message}:{work.ExecutionId}", linked.Token);
        if (receipt["data"] is not JsonObject ack || StringField(ack, "id") != work.ExecutionId ||
            ack["cancelled"] is not JsonValue flag || !flag.TryGetValue<bool>(out var success) || !success)
            throw new InvalidDataException();
    }

    // The server filters recent runs by executions.read. Keep only the message reference
    // and public state for this read. A chat reply isn't proof of execution completion.
    internal async Task<Dictionary<string, List<Work>>?> RecentWorkAsync(CancellationToken ct)
    {
        const int limit = 100;
        if (!_workQuery) return null;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, Ended);
        var token = linked.Token;
        var access = await AuthorizeAsync(token);
        JsonObject response;
        try { response = await RequestAsync("commands/executions.list", access, new() { ["limit"] = limit }, null, token); }
        catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
        {
            // Refusal of this optional query does not decide membership in a conversation.
            return null;
        }
        if (response["data"] is not JsonArray runs || runs.Count > limit) throw new InvalidDataException();

        const string prefix = "message:";
        var result = new Dictionary<string, List<Work>>(StringComparer.Ordinal);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in runs)
        {
            if (item is not JsonObject row || StringField(row, "trigger") is not { } trigger)
                throw new InvalidDataException();
            if (!trigger.StartsWith(prefix, StringComparison.Ordinal)) continue;
            if (StringField(row, "id") is not { } id || !ids.Add(id) ||
                StringField(row, "agent_id") is not { } agent || StringField(row, "state") is not { } state)
                throw new InvalidDataException();
            var message = trigger[prefix.Length..];
            if (!result.TryGetValue(message, out var work)) result.Add(message, work = []);
            var mayCancel = _cancelOwn && KeyPart(message) && KeyPart(id) && state is ("queued" or "acquired" or "running" or "waiting") &&
                row["can_cancel"] is JsonValue v && v.TryGetValue<bool>(out var offered) && offered;
            work.Add(new(id, agent, StringField(row, "agent_name") ?? agent, state, mayCancel));
        }
        return result;
    }

    private async Task<JsonNode?> ExecuteAsync(string command, JsonObject payload, string? key, CancellationToken ct, Action? dispatching = null)
    {
        if (command is not ("messages.send" or "messages.list") ||
            command == "messages.send" && string.IsNullOrWhiteSpace(key)) throw new InvalidDataException();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, Ended);
        var token = linked.Token;
        var access = await AuthorizeAsync(token);
        var result = await RequestAsync("commands/" + command, access, payload, key, token, dispatching);
        return result["data"];
    }

    private async Task<MessagesAccess> AuthorizeAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var access = await _acquire(ct);
        if (access == null || access.Binding != _binding) throw Unauthorized();
        var status = await RequestAsync("whoami", access, null, null, ct);
        if (status["data"] is not JsonObject account || StringField(account, "you") != _binding.PrincipalId ||
            StringField(account, "instance_id") != _binding.InstanceId) throw Unauthorized();
        // v1 lists all conversations for owners, including previews outside their membership.
        if (account["is_owner"] is not JsonValue role || !role.TryGetValue<bool>(out var owner) || owner)
            throw new HttpRequestException("Participant scope required", null, HttpStatusCode.Forbidden);
        return access;
    }

    private async Task<JsonObject> RequestAsync(string path, MessagesAccess? access, JsonObject? body, string? key, CancellationToken ct, Action? dispatching = null)
    {
        ct.ThrowIfCancellationRequested();
        using var request = new HttpRequestMessage(body == null ? HttpMethod.Get : HttpMethod.Post, "/api/v1/" + path);
        if (body != null) request.Content = JsonContent.Create(body);
        request.Headers.Authorization = access?.Authorization;
        request.Headers.Add("X-Correlation-ID", Guid.NewGuid().ToString("N"));
        if (key != null) request.Headers.Add("Idempotency-Key", key);
        try
        {
            ct.ThrowIfCancellationRequested();
            dispatching?.Invoke();
            using var response = await _http.SendAsync(request, ct);
            response.EnsureSuccessStatusCode();
            var data = await response.Content.ReadFromJsonAsync<JsonObject>(ct);
            ct.ThrowIfCancellationRequested();
            return data ?? throw new InvalidDataException();
        }
        catch (ObjectDisposedException) when (ct.IsCancellationRequested)
        {
            throw new OperationCanceledException(ct);
        }
    }

    private static string? StringField(JsonObject item, string key) =>
        item[key] is JsonValue value && value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text) ? text : null;

    private static HttpRequestException Unauthorized() => new("Session unavailable", null, HttpStatusCode.Unauthorized);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _ended.Cancel();
        foreach (var conversation in _open.Values)
        {
            conversation.Draft = "";
            conversation.Pending = null;
        }
        _open.Clear();
        _http.Dispose();
    }
}
