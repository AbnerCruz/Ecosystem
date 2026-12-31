using System.Text.Json;
using System.Text.Json.Nodes;
using Institution.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Institution.Core.Application;

// Supplied only by the isolated service. These IDs select pre-existing records;
// the profile does not create a provider, authorize a participant or fund a job.
public sealed record MessageWorkerProfile(string AuthoritySha256, string Participant, long Revision,
    string Conversation, string Organization, string Agent, string Provider, string BaseUrl, string Model,
    int MaxSteps, int MaxOutputTokens, DateTimeOffset Expires)
{
    // Omit absent values so existing policy hashes and queued jobs remain valid.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? UnixSocket { get; init; }
}

public sealed partial class Platform
{
    internal MessageWorkerProfile? MessageWorker { get; private set; }
    internal string? WorkerPin { get; private set; }
    private Func<bool>? _current;

    // Explicit participant-room replies. A room receipt is never execution
    // authority. A separately approved in-process adapter has no HTTP fallback.
    internal Runtime.IModelAdapter? LocalReply {get;private set;}

    internal static bool ParticipantRoom(SqliteConnection c,SqliteTransaction? tx,string room) =>
        Db.Scalar(c,tx,"""
            SELECT 1 FROM idempotency WHERE key GLOB 'mai-room-v1:*'
              AND command GLOB 'mai-room-v1:*' AND result=$receipt LIMIT 1
            """,("$receipt",J.S(new JsonObject {["id"]=room})))!=null;

    private bool CurrentDirectRoom(SqliteConnection c,SqliteTransaction? tx,MessageWorkerProfile w)
    {
        var title=Db.Scalar(c,tx,"""
            SELECT c.title FROM conversations c
            JOIN organizations o ON o.id=c.organization_id AND o.state='active'
            JOIN agents a ON a.home_org_id=o.id AND a.id=$agent AND a.state='active' AND a.provider_id=$provider
            WHERE c.id=$room AND c.kind='direct' AND c.created_by=$me AND c.organization_id=$org
              AND (SELECT COUNT(*) FROM participants WHERE conversation_id=c.id)=2
              AND (SELECT COUNT(*) FROM participants b JOIN principals p ON p.id=b.principal_id
                   WHERE b.conversation_id=c.id AND p.id IN ($me,$agent) AND p.state='active' AND p.is_owner=0
                   AND EXISTS(SELECT 1 FROM memberships m WHERE m.organization_id=o.id AND m.principal_id=p.id
                       AND (m.valid_until IS NULL OR m.valid_until>$now)))=2
            """,("$room",w.Conversation),("$agent",w.Agent),("$provider",w.Provider),("$me",w.Participant),
                ("$org",w.Organization),("$now",Ids.Ts(Clock.Now))) as string;
        if(title==null) return false;
        var chain=Authz.Ancestors(c,tx,w.Organization);
        if(chain.Count>=256 || chain.Any(id=>Db.Scalar(c,tx,"SELECT state FROM organizations WHERE id=$id",
            ("$id",id)) as string!="active")) return false;
        var args=new JsonObject {["title"]=title,["kind"]="direct",["organization_id"]=w.Organization,
            ["participants"]=new JsonArray(w.Agent)};
        return Db.Scalar(c,tx,"""
            SELECT 1 FROM idempotency WHERE key GLOB 'mai-room-v1:*' AND principal_id=$me
                AND command=$signature AND result=$receipt LIMIT 1
            """,("$me",w.Participant),("$signature","mai-room-v1:"+Ids.Sha256(J.Canonical(args))),
            ("$receipt",J.S(new JsonObject {["id"]=w.Conversation})))!=null;
    }

    public void BindMessageWorker(MessageWorkerProfile profile, Func<bool> current) =>
        BindMessageWorker(profile,current,null);

    public void BindMessageWorker(MessageWorkerProfile profile, Func<bool> current, Runtime.IModelAdapter? localReply) =>
        BindReply(profile,current,localReply,false);

    // Trusted host opt-in only. No configuration discovery or fallback to the general provider.
    private static readonly Lazy<HttpClient> ReplyClient = new(() =>
        new HttpClient(LocalModelHandler()) { Timeout = TimeSpan.FromSeconds(180) });
    internal bool LoopbackReply { get; private set; }
    public void BindLoopbackReply(MessageWorkerProfile profile, Func<bool> current)
    {
        if (!LocalModelEndpoint(profile.BaseUrl)) throw new InvalidDataException("Local endpoint required");
        BindReply(profile,current,new Runtime.ChatCompletionsAdapter(ReplyClient.Value,profile.BaseUrl,null,false)
            { DirectLocal = true },true);
    }

    private void BindReply(MessageWorkerProfile profile, Func<bool> current, Runtime.IModelAdapter? localReply, bool loopback, bool unix=false)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (WorkerPin != null || profile.Revision < 1 || profile.Expires <= Clock.Now ||
            profile.MaxSteps is < 1 or > 100 || profile.MaxOutputTokens is < 1 or > 2048 ||
            profile.AuthoritySha256.Length != 64 || !profile.AuthoritySha256.All(char.IsAsciiHexDigit) ||
            new[] { profile.Participant, profile.Conversation, profile.Organization, profile.Agent, profile.Provider, profile.Model }
                .Any(string.IsNullOrWhiteSpace) ||
            (unix ? !loopback || profile.UnixSocket==null || profile.BaseUrl!=UnixReplyOrigin :
                profile.UnixSocket!=null || !LocalModelEndpoint(profile.BaseUrl)) || !current())
            throw new InvalidDataException("Invalid Messages worker profile");
        if(localReply!=null && !Db.Read(c=>CurrentDirectRoom(c,null,profile)))
            throw new InvalidDataException("Participant room unavailable");
        LoopbackReply=loopback;
        LocalReply=localReply;
        HttpHandlerFactory = LocalModelHandler;
        _current = current;
        WorkerPin = Ids.Sha256((unix?"unix-reply-v1:":loopback?"loopback-reply-v1:":localReply==null?"":"local-reply-v1:")+JsonSerializer.Serialize(profile));
        MessageWorker = profile;
    }

    private bool CurrentWorker()
    {
        try { return MessageWorker!.Expires > Clock.Now && _current!(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException or InvalidDataException)
        { return false; }
    }

    // Optional hint in the authenticated catalog. Check active membership and
    // current grants before returning even the name, and again for each request.
    public string? ReplyAgentNameV1(Actor actor,MessageWorkerProfile approved,Action<Ctx> validate)
    {
        if(actor is not {Kind:"human",IsOwner:false,ExecutionId:null} || actor.PrincipalId!=approved.Participant)
            return null;
        return Db.Read(c=>{
            using var tx=c.BeginTransaction(deferred:true);
            var x=new Ctx(this,actor,c,tx);
            validate(x);
            var name=RequireReplyRequest(x,approved);
            if(RequireWorkerBudget(c,tx,approved.Agent)!=null) return null;
            validate(x);
            return name;
        });
    }

    // The host supplies the approved profile and
    // revalidates the authenticated binding under the transaction, even on replay.
    // No user-provided field in messages.send v1 can opt in.
    public JsonNode RequestReplyV1(Actor actor,MessageWorkerProfile approved,string body,string key,Action<Ctx> validate)
    {
        ArgumentNullException.ThrowIfNull(approved);
        ArgumentNullException.ThrowIfNull(validate);
        if(actor is not {Kind:"human",IsOwner:false,ExecutionId:null} || actor.PrincipalId!=approved.Participant ||
           !Guid.TryParseExact(key,"N",out var intent) || intent==Guid.Empty || key!=intent.ToString("N") ||
           string.IsNullOrWhiteSpace(body)) throw new UnauthorizedAccessException();
        return ExecuteCore(actor,"messages.send",new(){["conversation_id"]=approved.Conversation,["body"]=body},
            key,null,validate,replyRequest:approved)!;
    }

    private bool CanReadReply(Ctx x,string org)
    {
        if(!DirectGrant(x,"executions.read",org)) return false;
        try { RequireDirectMission(x,org,"executions.read"); return true; }
        catch(Exception e) when(e is DomainException or UnauthorizedAccessException) { return false; }
    }

    private string RequireReplyRequest(Ctx x,MessageWorkerProfile w)
    {
        if(LocalReply==null || MessageWorker!=w || !CurrentWorker() || !CurrentDirectRoom(x.C,x.Tx,w) ||
           !CanReadReply(x,w.Organization) || !DirectGrant(x,"artifacts.read",w.Organization) ||
           !DirectGrant(new Ctx(this,new Actor(w.Agent,false,"agent"),x.C,x.Tx),"artifacts.create",w.Organization))
            throw new UnauthorizedAccessException();
        var provider=Db.Row(x.C,x.Tx,"""
            SELECT p.*, h.name AS display_name FROM providers p
            JOIN agents a ON a.provider_id=p.id AND a.id=$agent AND a.max_steps<=$steps
            JOIN principals h ON h.id=a.id AND h.kind='agent' AND h.state='active'
            WHERE p.id=$p AND COALESCE(a.model,p.default_model)=$model
            """,("$agent",w.Agent),("$steps",w.MaxSteps),("$p",w.Provider),("$model",w.Model));
        if(provider==null || !WorkerProvider(provider,w.Model) || PreviouslyCharged(x.C,x.Tx,w.Provider) ||
            provider["display_name"] is not string name) throw new UnauthorizedAccessException();
        return name;
    }

    private JsonObject ReplyReceipt(Ctx x,JsonObject receipt,JsonNode? prior)
    {
        var w=MessageWorker!;
        var id=J.Req(receipt,"id");
        var run=Db.Scalar(x.C,x.Tx,"""
            SELECT e.id FROM jobs j JOIN executions e ON e.id=json_extract(j.payload,'$.execution_id')
            WHERE j.kind='run_step' AND j.dedupe_key=$key AND e.agent_id=$a AND e.trigger='message:'||$msg
            AND json_extract(e.checkpoint,'$.input.worker_pin')=$pin
            AND json_extract(e.checkpoint,'$.input.message_id')=$msg
            AND json_extract(e.checkpoint,'$.input.conversation_id')=$room
            """,("$key","msg:"+id+":"+w.Agent),("$a",w.Agent),("$msg",id),("$pin",WorkerPin),("$room",w.Conversation)) as string;
        if(run==null || prior==null && WorkBlocked(x.C,x.Tx,run)!=null)
            throw new DomainException("request_unavailable","Explicit reply was not admitted",409);
        if(prior!=null && prior["reply_execution"]?.ToString()!=run) throw MessageRetryConflict();
        receipt["reply_execution"]=run;
        receipt["reply_agent"]=w.Agent;
        receipt["reply_revision"]=w.Revision;
        return receipt;
    }

    // Only the authenticated participant command can mark a new job. Existing
    // requests and jobs from a withdrawn policy cannot acquire the new pin.
    private bool AdmitMessage(Ctx x, string agent, string conversation, JsonObject input)
    {
        if (MessageWorker is not { } w) return !ParticipantRoom(x.C,x.Tx,conversation);
        if (!x.FromMessages || w.Participant != x.Actor.PrincipalId || agent != w.Agent ||
            conversation != w.Conversation || !CurrentWorker()) return false;
        if(LocalReply!=null ? !x.ExplicitReply || !CurrentDirectRoom(x.C,x.Tx,w) : ParticipantRoom(x.C,x.Tx,conversation)) return false;
        input["worker_pin"] = WorkerPin;
        return true;
    }

    private void RequireDeliveryAuthority(SqliteConnection c, SqliteTransaction tx, Actor actor)
    {
        if (MessageWorker != null && actor.Kind == "agent" &&
            (actor.PrincipalId != MessageWorker.Agent || actor.ExecutionId == null || WorkBlocked(c, tx, actor.ExecutionId) != null))
            throw new DomainException("forbidden", "Delivery authority ended", 403);
    }

    internal string? WorkBlocked(SqliteConnection c, SqliteTransaction? tx, string execution)
    {
        if (MessageWorker is not { } w) return null;
        var ctx = new Ctx(this, new Actor(w.Participant, false, "human"), c, tx);
        if (!CurrentWorker() || LocalReply!=null && !CurrentDirectRoom(c,tx,w) || Db.Scalar(c, tx, "SELECT 1 " + RequestedWork + "\n" + """
            JOIN principals sender ON sender.id=m.sender_id AND sender.kind='human' AND sender.is_owner=0
             AND sender.state='active'
            WHERE e.id=$e AND a.id=$agent AND c.id=$chat AND c.organization_id=$org
             AND e.mission_id IS NULL AND e.state NOT IN ('cancelled','failed','completed')
             AND json_extract(e.checkpoint,'$.input.worker_pin')=$pin
             AND json_extract(e.checkpoint,'$.input.conversation_id')=c.id
             AND json_extract(e.checkpoint,'$.input.message_id')=m.id
             AND a.state='active' AND p.state='active' AND a.max_steps<=$max AND a.provider_id=$provider
            """, ("$me", w.Participant), ("$agent", w.Agent), ("$chat", w.Conversation), ("$org", w.Organization),
            ("$e", execution), ("$max", w.MaxSteps), ("$provider", w.Provider), ("$pin", WorkerPin)) == null ||
            !(LocalReply!=null ? CanReadReply(ctx,w.Organization) : DirectGrant(ctx, "executions.read", w.Organization)) || !DirectGrant(ctx, "artifacts.read", w.Organization) ||
            !DirectGrant(new Ctx(this, new Actor(w.Agent, false, "agent"), c, tx), "artifacts.create", w.Organization))
            return "delivery_authority";
        return null;
    }
    // Validate the selected provider snapshot, then require a real hard account
    // in the same transaction as Reserve. The regular worker allows no account.
    internal bool WorkerProvider(Dictionary<string, object?> row, string model)
    {
        if (WorkerPin == null) return true;
        var matches = MessageWorker is { } w
            ? row["id"] as string == w.Provider && model == w.Model && row["base_url"] as string == w.BaseUrl
            : LocalMissions is { } m && row["id"] as string == m.Provider && model == m.Model && row["base_url"] as string == m.BaseUrl;
        // A bound direct reply has an empty tool catalog and rejects tool calls.
        // The mission and legacy delivery paths still need tool support.
        return matches && LocalProviderAllowed(row, textOnly: MessageWorker!=null && LocalReply!=null) &&
            (LocalReply==null || (NoTariff(row["price_in_per_mtok"]) && NoTariff(row["price_out_per_mtok"])));
    }

    // Reject contradictory or ambiguous prices. Decimal rounding must not turn
    // a very small nonzero tariff into zero.
    internal static bool NoTariff(object? price) => price==null || price is string {Length:<=40} s &&
        System.Text.RegularExpressions.Regex.IsMatch(s,@"\A0+(?:\.0+)?\z");

    // Settlement persists the decimal report even after cancellation. A new
    // request or a restart must not clear the hold on this provider.
    private static bool PreviouslyCharged(SqliteConnection c,SqliteTransaction? tx,string provider) =>
        Db.Scalar(c,tx,"""
            SELECT 1 FROM executions WHERE provider_id=$p
              AND (CAST(json_extract(usage,'$.reported_cost') AS REAL)<>0
                   OR json_extract(usage,'$.local_cost_block')=1) LIMIT 1
            """,("$p",provider))!=null;

    private static bool LocalProviderAllowed(Dictionary<string, object?> row, bool textOnly=false) =>
            row["kind"] as string == "openai-chat" &&
            row["cost_policy"] as string == "declared_free" && row["secret_ref"] == null &&
            row["state"] as string == "active" && (textOnly || (long)row["supports_tools"]! == 1);

    internal string? BeforeWorkerCall(SqliteConnection c, SqliteTransaction tx, string execution, long version)
    {
        if (LocalMissions is { } policy) return BeforeMissionCall(c, tx, execution, version, policy);
        if (MessageWorker is not { } w) return null;
        if (WorkBlocked(c, tx, execution) is { } blocked) return blocked;
        // Preserve historical deliveries, but never infer from a pre-intent
        // queued message on a participant-room binding.
        if(LocalReply!=null && Db.Scalar(c,tx,"""
            SELECT 1 FROM executions e JOIN idempotency i ON i.principal_id=$me AND i.command='messages.send'
              AND json_extract(i.result,'$.id')=json_extract(e.checkpoint,'$.input.message_id')
            WHERE e.id=$id AND json_extract(i.result,'$.reply_execution')=e.id
              AND json_extract(i.result,'$.reply_agent')=e.agent_id AND json_extract(i.result,'$.reply_revision')=$rev
            """,("$me",w.Participant),("$id",execution),("$rev",w.Revision))==null) return "reply_intent_required";
        if (Db.Scalar(c, tx, "SELECT 1 FROM providers WHERE id=$p AND version=$v",
            ("$p", w.Provider), ("$v", version)) == null) return "delivery_provider_changed";
        if(LocalReply!=null && PreviouslyCharged(c,tx,w.Provider)) return "delivery_provider";
        return RequireWorkerBudget(c, tx, w.Agent);
    }

    private static string? RequireWorkerBudget(SqliteConnection c, SqliteTransaction tx, string agent)
    {
        var account = Db.Row(c, tx, """
            SELECT state,balance,reserved FROM resource_accounts
             WHERE scope=$scope AND unit='tokens' AND hard=1 AND kind='limit'
            """, ("$scope", "agent:" + agent));
        if (account == null) return "budget_required: hard agent tokens";
        if (account["state"] as string != "active" || Dec(account["balance"]) < Dec(account["reserved"]))
            return "budget_unavailable";
        return null;
    }

    internal bool DeliveryTool(string execution, string command, JsonObject args)
    {
        if (MessageWorker is not { } w) return true;
        if (command == "artifacts.create")
            return args.All(a => a.Key is "name" or "content" or "media_type" or "organization_id") &&
                J.Opt(args, "organization_id") == w.Organization && J.Opt(args, "media_type") == "text/plain" &&
                J.Opt(args, "content") is { Length: > 0 and <= 50000 } &&
                Db.Read(c => Db.Scalar(c, null, "SELECT 1 FROM artifacts WHERE source=$source",
                    ("$source", $"principal:{w.Agent}/exec:{execution}")) == null);
        return command == "messages.send" && args.All(a => a.Key is "conversation_id" or "body" or "refs") &&
            J.Opt(args, "conversation_id") == w.Conversation && args["refs"] is JsonArray { Count: 1 } refs &&
            Db.Read(c => Db.Scalar(c, null, """
                SELECT 1 FROM artifacts WHERE id=$id AND owner_id=$a AND source=$source
                 AND organization_id=$org AND media_type='text/plain' AND classification='org'
                """, ("$id", refs[0]?.ToString()), ("$a", w.Agent), ("$source", $"principal:{w.Agent}/exec:{execution}"),
                ("$org", w.Organization)) != null);
    }
}
