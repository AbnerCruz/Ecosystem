using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Mai.Client;

internal sealed class RoomUnavailable : Exception;

// The session and the encrypted journal use this same complete identity.
internal sealed record MessagesBinding(Uri Origin,string Issuer,string ClientId,string Audience,
    string Subject,string InstanceId,string PrincipalId);

// Product adapter for the participant surface of Mensagens v1. Identity owns
// the HTTP handler and verifies the complete whoami on every acquisition.
internal sealed partial class MessagesInbox : IDisposable
{
    internal sealed record Entry(string Id,string Title,string Participants);
    internal sealed record Work(string ExecutionId,string AgentId,string Agent,string State,bool CanCancel=false);
    private sealed record Capabilities(bool Work,bool Cancel,bool Files,bool Creation,ReplyOffer? Reply=null);
    private Capabilities _caps=new(false,false,false,false);
    private readonly Func<CancellationToken,Task<AuthenticationHeaderValue?>> _authorize;
    private readonly HttpClient _http;
    private readonly CancellationTokenSource _stop=new();
    private readonly Dictionary<string,SharedConversation> _rooms=new(StringComparer.Ordinal);
    private Dictionary<string,(string? Body,string? At,long Sequence)> _summaries=new();
    internal MessagesBinding BoundAccount {get;}
    internal required DraftBook Drafts {get;init;}
    internal CancellationToken Ended {get;}
    internal string Participant=>BoundAccount.PrincipalId;
    internal bool CanReadWork=>_caps.Work;
    internal bool MentionsArtifacts=>_caps.Files;
    internal bool RoomOpeningV1 {get;set;}
    internal bool OffersCreation=>_caps.Creation;
    internal (string? Body,string? At,long Sequence) Preview(string room)=>_summaries.GetValueOrDefault(room);

    internal MessagesInbox(MessagesBinding binding,Func<CancellationToken,Task<AuthenticationHeaderValue?>> authorize,
        HttpMessageHandler transport)
    {
        var endpoint=new Uri($"https://{MaiProfile.Host}/");
        if (binding.Origin!=endpoint || binding.Origin.OriginalString!=endpoint.OriginalString ||
            binding.ClientId!=MaiProfile.Client || binding.Issuer!=MaiProfile.Issuer || binding.Audience!=MaiProfile.Audience ||
            string.IsNullOrWhiteSpace(binding.Subject) || !KeyPart(binding.PrincipalId) || !KeyPart(binding.InstanceId))
            throw new UnauthorizedAccessException();
        BoundAccount=binding;
        _authorize=authorize;
        Ended=_stop.Token;
        _http=new HttpClient(transport,disposeHandler:false) { BaseAddress=new(endpoint,"api/v1/"),
            MaxResponseContentBufferSize=32*1024*1024,Timeout=TimeSpan.FromSeconds(10) };
    }

    private static string? StringField(JsonObject row,string key)=>
        row[key] is JsonValue value && value.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;
    internal static bool KeyPart(string id)=>id.Length is >0 and <=64 &&
        id.All(c=>char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    private async Task<AuthenticationHeaderValue> AuthorizeAsync(CancellationToken ct)
    {
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(ct,Ended);
        cancel.Token.ThrowIfCancellationRequested();
        return await _authorize(cancel.Token) ?? throw new UnauthorizedAccessException();
    }

    private async Task<JsonObject> RequestAsync(string route,AuthenticationHeaderValue? access,JsonObject? args,
        string? key,CancellationToken ct,Action? dispatching=null)
    {
        // No URL, command, credential or scope is sourced from a catalog or chat.
        var change=route is "commands/mai.reply" or "commands/messages.send" or "commands/conversations.create" or "commands/executions.cancel";
        if (route is not ("openapi.json" or "catalog" or "commands/conversations.list" or
            "commands/conversations.contacts" or "commands/messages.list" or "commands/executions.list" or
            "commands/artifacts.read") && !change || (access==null)!=(route=="openapi.json") ||
            (args!=null)!=route.StartsWith("commands/",StringComparison.Ordinal) ||
            (key!=null)!=change || change && string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException();

        using var lifetime=CancellationTokenSource.CreateLinkedTokenSource(ct,Ended);
        var token=lifetime.Token;
        using var request=new HttpRequestMessage(args==null ? HttpMethod.Get : HttpMethod.Post,route);
        if (args!=null)
        {
            // v1 reads a command body only with a positive Content-Length or transfer coding.
            // HTTP/2 cannot carry chunked encoding. Finish serialization before marking dispatch.
            request.Content=JsonContent.Create(args);
            await request.Content.LoadIntoBufferAsync(token);
        }
        request.Headers.Authorization=access;
        request.Headers.Add("X-Correlation-ID",Guid.NewGuid().ToString("N"));
        if (key!=null) request.Headers.Add("Idempotency-Key",key);
        token.ThrowIfCancellationRequested();
        dispatching?.Invoke();
        using var reply=await _http.SendAsync(request,token);
        reply.EnsureSuccessStatusCode();
        var bytes=await reply.Content.ReadAsByteArrayAsync(token);
        token.ThrowIfCancellationRequested();
        return JsonNode.Parse(bytes,documentOptions:new JsonDocumentOptions {AllowDuplicateProperties=false})
            as JsonObject ?? throw new InvalidDataException();
    }

    private async Task<Capabilities> DiscoverAsync(CancellationToken ct)
    {
        var access=await AuthorizeAsync(ct);
        var schema=await RequestAsync("openapi.json",null,null,null,ct);
        if (schema["info"] is not JsonObject info || StringField(info,"version")!="1" ||
            schema["paths"] is not JsonObject paths) throw new InvalidDataException();
        var catalog=await RequestAsync("catalog",access,null,null,ct);
        if (catalog["data"] is not JsonArray commands) throw new InvalidDataException();
        bool Offers(string name,string mode="query",string auth="self") =>
            paths["/api/v1/commands/"+name] is JsonObject path && path["post"] is JsonObject operation &&
            StringField(operation,"operationId")==name.Replace('.','_') &&
            commands.OfType<JsonObject>().Where(row=>StringField(row,"name")==name).ToArray() is [var spec] &&
            StringField(spec,"mode")==mode && StringField(spec,"auth")==auth;
        if (!Offers("conversations.list") || !Offers("messages.list") || !Offers("messages.send","mutate"))
            throw new InvalidDataException();
        bool work=Offers("executions.list");
        return new(work,work && Offers("executions.cancel","mutate","grant"),work && Offers("artifacts.read"),
            RoomOpeningV1 && StringField(catalog,"room_opening")=="room-opening-v1" &&
            Offers("conversations.contacts") && Offers("conversations.create","mutate"),
            MaiReplies && work ? ReadReplyOffer(catalog) : null);
    }

    internal IReadOnlyList<Entry> Entries {get;private set;}=[];
    internal async Task<IReadOnlyList<Entry>> ListAsync(CancellationToken ct,Func<bool>? current=null)
    {
        var caps=await DiscoverAsync(ct);
        var data=await RequestAsync("commands/conversations.list",await AuthorizeAsync(ct),new(),null,ct);
        if (data["data"] is not JsonArray rows) throw new InvalidDataException();
        var entries=new List<Entry>(rows.Count);
        var summaries=new Dictionary<string,(string?,string?,long)>(StringComparer.Ordinal);
        foreach (var node in rows)
        {
            if (node is not JsonObject row || StringField(row,"id") is not {} id || !KeyPart(id) ||
                StringField(row,"participant_names") is not {} people || summaries.ContainsKey(id))
                throw new InvalidDataException();
            entries.Add(new(id,StringField(row,"title") ?? id,people));
            long last=row["last_seq"]?.GetValue<long>() ?? 0;
            if (last<0) throw new InvalidDataException();
            summaries.Add(id,(StringField(row,"last_body"),StringField(row,"last_at"),last));
        }
        ct.ThrowIfCancellationRequested();
        Ended.ThrowIfCancellationRequested();
        if (current!=null && !current()) throw new OperationCanceledException();
        Entries=entries;
        _summaries=summaries;
        _caps=caps;
        foreach (var lost in _rooms.Keys.Except(summaries.Keys).ToArray())
        {
            _rooms[lost].Clear();
            _rooms.Remove(lost);
        }
        return entries;
    }

    // Hide a denied conversation immediately. Only a subsequent authenticated
    // roster can restore it or determine which room's encrypted state to prune.
    internal void Hide(string room)
    {
        Entries=Entries.Where(e=>e.Id!=room).ToArray();
        _summaries.Remove(room);
    }

    internal SharedConversation Open(Entry entry)
    {
        Ended.ThrowIfCancellationRequested();
        if (!_summaries.ContainsKey(entry.Id)) throw new UnauthorizedAccessException();
        if (!_rooms.TryGetValue(entry.Id,out var room))
            _rooms.Add(entry.Id,room=new(entry.Id,ExecuteAsync,Ended,this));
        return room;
    }

    private async Task<JsonNode?> ExecuteAsync(string command,JsonObject args,string? key,CancellationToken ct,Action? dispatching=null)
    {
        if (command is not ("messages.list" or "messages.send") ||
            StringField(args,"conversation_id") is not {} room || !_summaries.ContainsKey(room))
            throw new UnauthorizedAccessException();
        var access=await AuthorizeAsync(ct);
        try
        {
            var result=await RequestAsync("commands/"+command,access,args,key,ct,dispatching);
            return result["data"];
        }
        catch(HttpRequestException e) when(e.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
        { throw new RoomUnavailable(); }
    }

    internal async Task<Dictionary<string,List<Work>>?> RecentWorkAsync(CancellationToken ct)
    {
        if (!_caps.Work) return null;
        var access=await AuthorizeAsync(ct);
        JsonObject data;
        try { data=await RequestAsync("commands/executions.list",access,new(){["limit"]=100},null,ct); }
        catch (HttpRequestException e) when(e.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound) { return null; }
        if (data["data"] is not JsonArray {Count:<=100} rows) throw new InvalidDataException();
        var ids=new HashSet<string>();
        var live=new Dictionary<string,List<Work>>(StringComparer.Ordinal);
        foreach (var item in rows)
        {
            if (item is not JsonObject row || StringField(row,"trigger") is not {} trigger) throw new InvalidDataException();
            if (!trigger.StartsWith("message:",StringComparison.Ordinal)) continue;
            var message=trigger["message:".Length..];
            if (!KeyPart(message) || StringField(row,"id") is not {} id || !KeyPart(id) || !ids.Add(id) ||
                StringField(row,"agent_id") is not {} agent || !KeyPart(agent) || StringField(row,"state") is not {} state)
                throw new InvalidDataException();
            if (!live.TryGetValue(message,out var runs)) live.Add(message,runs=[]);
            runs.Add(new(id,agent,StringField(row,"agent_name") ?? agent,state,
                _caps.Cancel && state is ("queued" or "acquired" or "running" or "waiting") &&
                row["can_cancel"] is JsonValue flag && flag.TryGetValue<bool>(out var yes) && yes));
        }
        return live;
    }

    internal async Task CancelOwnAsync(string message,Work work,CancellationToken ct)
    {
        if (!_caps.Cancel || !work.CanCancel || !KeyPart(message) || !KeyPart(work.ExecutionId))
            throw new InvalidOperationException();
        // Required wire key for the v1 own-request receipt, independent of app identity.
        var response=await RequestAsync("commands/executions.cancel",await AuthorizeAsync(ct),
            new(){["id"]=work.ExecutionId},$"numa-stop:{message}:{work.ExecutionId}",ct);
        if (response["data"] is not JsonObject receipt || StringField(receipt,"id")!=work.ExecutionId ||
            receipt["cancelled"]?.GetValue<bool>()!=true) throw new InvalidDataException();
    }

    public void Dispose()
    {
        if (Ended.IsCancellationRequested) return;
        ManagementAdapter=null;
        _stop.Cancel();
        _stop.Dispose();
        foreach(var open in _rooms.Values) open.Clear();
        _rooms.Clear();
        Entries=[];
        _summaries.Clear();
        _http.Dispose();
    }
}
