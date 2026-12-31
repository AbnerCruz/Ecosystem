using System.Text.Json.Nodes;
using Institution.Core.Execution;
using Institution.Core.Runtime;
using Institution.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Institution.Core.Application;

public enum Mode { Mutate, Query, External }
public enum Auth { Grant, Owner, Self }

public sealed class Ctx(Platform p, Actor actor, SqliteConnection c, SqliteTransaction? tx)
{
    internal AgentRunner.Lease? WorkerLease { get; init; }
    internal bool ExplicitReply { get; init; }
    internal bool FromMessages { get; init; }
    public Platform P { get; } = p;
    public Actor Actor { get; } = actor;
    public SqliteConnection C { get; } = c;
    public SqliteTransaction? Tx { get; } = tx;
    public string Now => Ids.Ts(P.Clock.Now);
    public long Event(string type, string? subject, string? org, JsonNode payload) => Journal.Event(C, Tx!, P.Clock, type, Actor, subject, org, payload);
    public void Require(string action, string? org) => Authz.Require(C, Tx, P.Clock, Actor, action, org);
    public bool Allowed(string action, string? org) => Authz.Allowed(C, Tx, P.Clock, Actor, action, org);
}

public sealed record CommandDef(
    string Name, string Description, JsonObject Schema, Mode Mode, Auth Auth,
    Func<Ctx, JsonObject, JsonNode?> Handler,
    Func<SqliteConnection, SqliteTransaction?, JsonObject, string?>? Target = null,
    bool AgentTool = true);

public sealed class PlatformOptions
{
    public required string DataDir { get; init; }
    public bool AllowOwnMessageCancellation { get; init; }
    public int MaxConcurrentRuns { get; set; } = 2;
    public int MaxChainDepth { get; set; } = 6;
    public int MaxFanOutPerRun { get; set; } = 8;
}

/// <summary>
/// The institutional kernel. Humans (API) and agents (tools) call exactly the same commands
/// through <see cref="Execute"/>: central authorization, approvals, idempotency and audit.
/// </summary>
public sealed partial class Platform
{
    public Db Db { get; }
    public IClock Clock { get; }
    public SecretStore Secrets { get; }
    public PlatformOptions Options { get; }
    public Sandbox Sandbox { get; }
    public string ArtifactDir { get; }
    public string WorkspaceRoot { get; }
    public Dictionary<string, CommandDef> Commands { get; } = new(StringComparer.Ordinal);
    public Func<HttpMessageHandler>? HttpHandlerFactory { get; set; }
    /// <summary>Test seam: replaces the cognitive adapter (scripted models are never presented as real AI).</summary>
    public Func<Dictionary<string, object?>, Runtime.IModelAdapter>? ModelAdapterFactory { get; set; }
    public event Action<long>? EventAppended;

    public Platform(PlatformOptions options, IClock? clock = null, Sandbox? sandbox = null)
    {
        Options = options;
        Clock = clock ?? new SystemClock();
        Directory.CreateDirectory(options.DataDir);
        // The data directory holds the database, workspaces and artifacts: owner-only on Unix.
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(options.DataDir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Db = new Db(Path.Combine(options.DataDir, "institution.db"));
        Secrets = new SecretStore(Path.Combine(options.DataDir, "secrets.json"));
        ArtifactDir = Path.Combine(options.DataDir, "artifacts");
        WorkspaceRoot = Path.Combine(options.DataDir, "workspaces");
        Directory.CreateDirectory(ArtifactDir);
        Directory.CreateDirectory(WorkspaceRoot);
        Sandbox = sandbox ?? Sandbox.Detect();
        RegisterAll();
        EnsureLocalNode();
    }

    public void NotifyEvents() => EventAppended?.Invoke(LastEventSeq());
    public long LastEventSeq() => Db.Read(c => Convert.ToInt64(Db.Scalar(c, null, "SELECT COALESCE(MAX(seq),0) FROM events")));

    public string? Setting(string key) => Db.Read(c => Db.Scalar(c, null, "SELECT value FROM settings WHERE key=$k", ("$k", key)) as string);
    internal static void SetSetting(SqliteConnection c, SqliteTransaction tx, string key, string value)
        => Db.Exec(c, tx, "INSERT INTO settings(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=$v", ("$k", key), ("$v", value));

    private void Add(CommandDef d) => Commands[d.Name] = d;

    public Actor ActorFor(string principalId, string? executionId = null, string? correlation = null, int depth = 0)
        => Db.Read(c =>
        {
            var r = Db.Row(c, null, "SELECT kind, is_owner FROM principals WHERE id=$i", ("$i", principalId)) ?? throw new DomainException("unknown_principal", "Unknown principal", 401);
            return new Actor(principalId, (long)r["is_owner"]! == 1, (string)r["kind"]!, executionId, correlation ?? Ids.New("cor"), depth);
        });

    /// <summary>Single entry point for every command, from the API or from an agent's tool call.</summary>
    public JsonNode? Execute(Actor actor, string name, JsonObject? args, string? idempotencyKey = null)
        => ExecuteCore(actor, name, args, idempotencyKey, null);

    internal JsonNode? MissionFromWorker(Actor actor, AgentRunner.Lease lease, string command, JsonObject args, string key)
        => ExecuteCore(actor, command, args, key, lease);

    internal JsonNode? SendFinalReply(Actor actor, AgentRunner.Lease lease, string conversationId, string text)
        => ExecuteCore(actor, "messages.send", new() { ["conversation_id"] = conversationId, ["body"] = text },
            $"{lease.ExecutionId}:final", lease);

    public static bool IsMessagesCommand(string name, bool deliveries = false, bool cancelOwn = false) =>
        name is "conversations.list" or "messages.list" or "messages.send" ||
        deliveries && (name is "executions.list" or "artifacts.read" || cancelOwn && name == "executions.cancel");

    public JsonNode? ExecuteMessages(Actor actor, string name, JsonObject args, string? key, Action<Ctx> validate, bool deliveries = false)
    {
        ArgumentNullException.ThrowIfNull(validate);
        if (actor.IsOwner || actor.Kind != "human" || !IsMessagesCommand(name, deliveries, Options.AllowOwnMessageCancellation && MessageWorker != null) ||
            (name == "executions.cancel" && (string.IsNullOrWhiteSpace(key) || args.Count != 1 || !args.ContainsKey("id"))) ||
            (name == "messages.send" && (string.IsNullOrWhiteSpace(key) || !args.ContainsKey("conversation_id") ||
                args.Any(pair => pair.Key is not ("conversation_id" or "body")))) ||
            (name is not ("messages.send" or "executions.cancel") && key != null) ||
            args.ContainsKey("approval_id") || args.ContainsKey("idempotency_key"))
            throw new DomainException("forbidden", "Participant access only", 403);
        return ExecuteCore(actor, name, args, key, null, validate);
    }

    public void RequireMissionCreator(Ctx ctx, string org) => RequireDirectMission(ctx, org, "missions.create");

    private void RequireDirectMission(Ctx ctx, string org, string action)
    {
        var grant = Authz.Require(ctx.C, ctx.Tx, Clock, ctx.Actor, action, org);
        if (grant is not { RequiresApproval: false, ParentId: null } || grant.Action != action ||
            grant.Scope != "org:" + org ||
            Db.Scalar(ctx.C, ctx.Tx, "SELECT limits FROM grants WHERE id=$id", ("$id", grant.Id)) as string != "{}")
            throw new UnauthorizedAccessException();
    }

    // Narrow entry for a separately authenticated manager. No agent activation,
    // assignment, delegated approval or caller-selected command in this path.
    public string CreateOpenMission(Actor manager, string room, string org, Guid intent, string title, Action<Ctx> validate)
    {
        ArgumentNullException.ThrowIfNull(validate);
        if (manager is not { Kind: "human", IsOwner: false, ExecutionId: null } || intent == Guid.Empty ||
            string.IsNullOrWhiteSpace(room) || string.IsNullOrWhiteSpace(org) ||
            string.IsNullOrWhiteSpace(title) || title.Length > 100 || title.Any(char.IsControl))
            throw new UnauthorizedAccessException();
        var key = $"mai-open:{manager.PrincipalId}:{intent:N}";
        var signature = "mai-open:" + Ids.Sha256(J.S(new JsonArray(room, org, title)));
        var result = ExecuteCore(manager, "missions.create", new() { ["organization_id"] = org, ["title"] = title },
            key, null, contextual: (validate, signature, org));
        return result!["id"]!.ToString();
    }

    public string RenameOpenMission(Actor manager, string room, string org, Guid intent, string mission,
        long version, string title, Action<Ctx> validate)
    {
        ArgumentNullException.ThrowIfNull(validate);
        if (manager is not { Kind:"human", IsOwner:false, ExecutionId:null } || intent == Guid.Empty ||
            version <= 0 || string.IsNullOrWhiteSpace(title) || title.Length>100 || title.Any(char.IsControl))
            throw new UnauthorizedAccessException();
        void Check(Ctx ctx)
        {
            validate(ctx);
            if (Db.Scalar(ctx.C,ctx.Tx,"SELECT 1 FROM missions WHERE id=$id AND organization_id=$org",
                ("$id",mission),("$org",org)) == null) throw new UnauthorizedAccessException();
        }
        var signature="mai-rename:"+Ids.Sha256(J.S(new JsonArray(room,org,mission,version,title)));
        var result=ExecuteCore(manager,"missions.update",new(){["id"]=mission,["title"]=title,
            ["expected_version"]=version},$"mai-rename:{manager.PrincipalId}:{intent:N}",null,
            contextual:(Check,signature,org));
        return result!["id"]!.ToString();
    }

    public string AssignOpenHuman(Actor manager, string room, string org, Guid intent, string mission,
        long version, string human, Action<Ctx> validate)
    {
        ArgumentNullException.ThrowIfNull(validate);
        if (manager is not { Kind:"human", IsOwner:false, ExecutionId:null } || intent == Guid.Empty ||
            version <= 0 || string.IsNullOrWhiteSpace(human) || human.StartsWith("agt_", StringComparison.Ordinal))
            throw new UnauthorizedAccessException();
        void Check(Ctx ctx)
        {
            validate(ctx);
            if (Db.Scalar(ctx.C, ctx.Tx, """
                SELECT 1 FROM missions m JOIN conversations r ON r.organization_id=m.organization_id
                JOIN participants t ON t.conversation_id=r.id JOIN principals p ON p.id=t.principal_id
                JOIN memberships b ON b.principal_id=p.id AND b.organization_id=m.organization_id
                WHERE m.id=$m AND m.organization_id=$o AND r.id=$r AND p.id=$p AND p.kind='human'
                  AND p.is_owner=0 AND p.state='active' AND (b.valid_until IS NULL OR b.valid_until>$now)
                """, ("$m",mission), ("$o",org), ("$r",room), ("$p",human), ("$now",ctx.Now)) == null)
                throw new UnauthorizedAccessException();
        }
        var signature = "mai-assign:" + Ids.Sha256(J.S(new JsonArray(room,org,mission,version,human)));
        var result = ExecuteCore(manager, "missions.assign", new() { ["id"]=mission, ["assignee_id"]=human,
            ["expected_version"]=version }, $"mai-assign:{manager.PrincipalId}:{intent:N}", null,
            contextual: (Check, signature, org));
        return result!["id"]!.ToString();
    }

    private JsonNode? ExecuteCore(Actor actor, string name, JsonObject? args, string? idempotencyKey,
        AgentRunner.Lease? finalReplyLease, Action<Ctx>? validateMessages = null,
        (Action<Ctx> Validate, string Signature, string Org)? contextual = null, JsonObject? agenda = null,
        MessageWorkerProfile? replyRequest = null, ReviewReturn? reviewReturn = null)
    {
        args ??= new JsonObject();
        if (!Commands.TryGetValue(name, out var def)) throw new DomainException("unknown_command", $"Unknown command '{name}'", 404);
        var approvalId = J.Opt(args, "approval_id");
        var clean = (JsonObject)args.DeepClone();
        clean.Remove("approval_id");
        clean.Remove("idempotency_key");
        foreach (var k in clean.Where(kv => kv.Value is null).Select(kv => kv.Key).ToList()) clean.Remove(k); // null == absent
        idempotencyKey ??= J.Opt(args, "idempotency_key");
        JsonSchema.Validate(def.Schema, clean, "args");

        var isMessage = name == "messages.send";
        var workerMission = actor.ExecutionId != null && def.Mode == Mode.Mutate &&
            name.StartsWith("missions.", StringComparison.Ordinal);

        // Participant retries must check the live authority before reading even a prior receipt.
        var cancelOwn = validateMessages != null && name == "executions.cancel";
        if (idempotencyKey != null && !isMessage && !workerMission && !cancelOwn && contextual == null && agenda == null)
        {
            var prior = Db.Read(c => Db.Row(c, null, "SELECT command, result FROM idempotency WHERE key=$k AND principal_id=$p", ("$k", idempotencyKey), ("$p", actor.PrincipalId)));
            if (prior != null)
            {
                if ((string)prior["command"]! != name) throw new DomainException("idempotency_conflict", "Key reused for another command", 409);
                var saved = J.P((string)prior["result"]!);
                if (name.StartsWith("missions.", StringComparison.Ordinal) && saved is JsonObject mission)
                    return Db.Read(c => VisibleMission(new Ctx(this, actor, c, null), mission));
                return saved;
            }
        }

        // Central authorization (recomputed on every call, including resumed runs).
        // When a grant requires approval, absence of approval_id raises ApprovalRequiredException here;
        // present approval_id is verified and consumed atomically before Mutate/Query/External (R49).
        var needsApproval = false;
        Db.Read(c =>
        {
            if (cancelOwn)
            {
                // Do not probe an arbitrary execution's organization or start an approval
                // on behalf of a participant. Check the exact grant again in the transaction.
                RequireCancellationGrant(new Ctx(this, actor, c, null));
            }
            else if (contextual is {} port) RequireDirectMission(new Ctx(this, actor, c, null), port.Org, name);
            else if (def.Auth == Auth.Owner) { Authz.EnsureActive(c, null, actor); if (!actor.IsOwner) throw new DomainException("forbidden", "Owner only", 403); }
            else if (def.Auth == Auth.Grant)
            {
                var target = def.Target?.Invoke(c, null, clean);
                var g = Authz.Require(c, null, Clock, actor, name, target);
                if (g is { RequiresApproval: true })
                {
                    needsApproval = true;
                    if (approvalId == null) CheckApprovalRequired(g.Scope, name, clean);
                }
            }
            else Authz.EnsureActive(c, null, actor);
            return 0;
        });

        // Conversation contents and retry IDs belong to the message store, not the command audit.
        var auditArgs = isMessage ? new JsonObject
        {
            ["conversation_id"] = J.Opt(clean, "conversation_id"),
            ["has_references"] = clean["refs"] is JsonArray { Count: > 0 },
        } : clean;

        JsonNode? result;
        try
        {
            result = def.Mode switch
            {
                Mode.Mutate => Db.Write((c, tx) =>
                {
                    var ctx = new Ctx(this, actor, c, tx) { FromMessages = validateMessages != null, ExplicitReply = replyRequest != null };
                    validateMessages?.Invoke(ctx);
                    if (replyRequest!=null) RequireReplyRequest(ctx,replyRequest);
                    RequireDeliveryAuthority(c, tx, actor);
                    var receiptName = contextual?.Signature ?? name;
                    if (agenda != null)
                    {
                        receiptName = "agenda:" + Ids.Sha256(J.Canonical(agenda));
                        var existing = Db.Row(c, tx, "SELECT command,result FROM idempotency WHERE key=$k AND principal_id=$p",
                            ("$k", idempotencyKey), ("$p", actor.PrincipalId));
                        if (existing != null)
                        {
                            if (existing["command"] as string != receiptName)
                                throw new DomainException("idempotency_conflict", "Different mission agenda", 409);
                            var prior = J.O((string)existing["result"]!);
                            var stored = Db.Scalar(c, tx, "SELECT json_extract(checkpoint,'$.agenda') FROM executions WHERE id=$id",
                                ("$id", J.Req(prior, "execution_id"))) as string;
                            if (stored == null || !AgendaCurrent(c, tx, J.O(stored), J.Req(agenda, "agent")))
                                throw new DomainException("agenda_unavailable", "Mission planning unavailable", 403);
                            return prior;
                        }
                    }
                    if (contextual is { } operation)
                    {
                        operation.Validate(ctx);
                        RequireDirectMission(ctx, operation.Org, name);
                        var receipt = Db.Row(c, tx, "SELECT command,result FROM idempotency WHERE key=$k AND principal_id=$p",
                            ("$k", idempotencyKey), ("$p", actor.PrincipalId));
                        if (receipt != null)
                        {
                            if (receipt["command"] as string != operation.Signature)
                                throw new DomainException("idempotency_conflict", "Different mission for this request", 409);
                            return J.P((string)receipt["result"]!);
                        }
                        // Validate the vacancy only on the initial write, after checking
                        // for a receipt. Both commands also check expected_version.
                        if (name=="missions.update" && Db.Scalar(c,tx,
                            "SELECT 1 FROM missions WHERE id=$id AND state='open' AND assignee_id IS NULL",
                            ("$id",J.Req(clean,"id"))) == null)
                            throw new DomainException("version_conflict","Mission no longer open",409);
                        if (name == "missions.assign" && Db.Scalar(c, tx, """
                            SELECT 1 FROM missions m WHERE m.id=$id AND m.state='open' AND m.assignee_id IS NULL
                              AND NOT EXISTS (SELECT 1 FROM mission_deps d LEFT JOIN missions p ON p.id=d.depends_on
                                  WHERE d.mission_id=m.id AND (p.id IS NULL OR p.state!='done'))
                            """, ("$id",J.Req(clean,"id"))) == null)
                            throw new DomainException("version_conflict", "Mission no longer open", 409);
                    }
                    if (cancelOwn && CheckCancellation(ctx, J.Req(clean, "id"), idempotencyKey!) is { } priorReceipt)
                        return priorReceipt;
                    if (isMessage) Authz.EnsureActive(c, tx, actor);
                    if (workerMission && finalReplyLease == null)
                        throw new FenceLostException();
                    if (finalReplyLease is { } lease)
                    {
                        // This runs inside the same immediate transaction as delivery and receipt.
                        RequireWorkerLease(c, tx, actor, lease);
                        if (workerMission && Db.Scalar(c, tx,
                            "SELECT json_extract(checkpoint,'$.agenda') FROM executions WHERE id=$id",
                            ("$id", lease.ExecutionId)) is string storedPlan)
                        {
                            var plan = J.O(storedPlan);
                            if (name != "missions.create" || !AgendaCurrent(c, tx, plan, actor.PrincipalId) ||
                                !JsonNode.DeepEquals(clean, NextMission(plan)))
                                throw new DomainException("agenda_changed", "Mission intent unavailable", 403);
                        }
                        if (!isMessage && Db.Scalar(c, tx,
                            "SELECT 1 FROM executions WHERE id=$i AND mission_id IS NOT NULL",
                            ("$i", lease.ExecutionId)) != null &&
                            !CurrentAssignment(c, tx, lease.ExecutionId))
                            throw new DomainException("assignment_changed", "Mission assignment has changed", 409);
                    }
                    if ((isMessage || workerMission) && idempotencyKey is not null)
                    {
                        // Legacy message receipts remain compatible but use the current message authority.
                        var prior = Db.Row(c, tx, "SELECT command,result FROM idempotency WHERE key=$k AND principal_id=$p",
                            ("$k", idempotencyKey), ("$p", actor.PrincipalId));
                        if (prior is not null)
                        {
                            if ((string)prior["command"]! != name)
                                throw new DomainException("idempotency_conflict", "Key reused for another command", 409);
                            var saved = J.P((string)prior["result"]!);
                            if (workerMission) return saved is JsonObject mission ? VisibleMission(ctx, mission) : saved;
                            var receipt=ConfirmLegacyMessageReceipt(ctx, clean, saved);
                            if ((saved?["reply_execution"]!=null)!=ctx.ExplicitReply) throw MessageRetryConflict();
                            return ctx.ExplicitReply ? ReplyReceipt(ctx,receipt,saved) : receipt;
                        }
                    }
                    // Preserve prior receipts. Refuse impossible new requests before a message,
                    // a job or a token reservation can be created for the local Qwen engine.
                    if (replyRequest is { UnixSocket: not null, Model: "Qwen3-0.6B-Q8_0" } unix &&
                        !ChatCompletionsAdapter.FitsUnixReply(unix.Model, J.Req(clean, "body"), unix.MaxOutputTokens))
                        throw new DomainException("invalid_argument", "Input outside the local reply contract");
                    // R49: consume the single-use approval in this same IMMEDIATE transaction before the effect.
                    if (approvalId != null) ConsumeApproval(c, tx, actor, name, clean, approvalId);
                    var delivery = workerMission && name=="missions.submit" && LocalMissions!=null
                        ? CheckReturnSubmission(ctx,actor.ExecutionId!,clean) : null;
                    var r = def.Handler(ctx, clean);
                    if(reviewReturn!=null) AttachReturn(ctx,reviewReturn);
                    if(delivery!=null) DeliverReturn(ctx,delivery,r!.AsObject());
                    if (ctx.ExplicitReply) r=ReplyReceipt(ctx,r!.AsObject(),null);
                    if (agenda != null) AttachAgenda(ctx, r!["execution_id"]!.ToString(), agenda);
                    if (contextual != null) r = new JsonObject { ["id"] = r!["id"]!.ToString() };
                    if (cancelOwn) r!["id"] = J.Req(clean, "id");
                    Journal.Audit(c, tx, Clock, actor, name, def.Target?.Invoke(c, tx, clean), auditArgs, "ok");
                    if (idempotencyKey != null) Db.Exec(c, tx, "INSERT INTO idempotency(key,principal_id,command,result,at) VALUES($k,$p,$c,$r,$a)",
                        ("$k", idempotencyKey), ("$p", actor.PrincipalId), ("$c", receiptName), ("$r", J.S(r)), ("$a", Ids.Ts(Clock.Now)));
                    return r;
                }),
                Mode.Query => RunQuery(def, actor, clean, approvalId, needsApproval, validateMessages),
                _ => RunExternal(def, actor, clean, approvalId, idempotencyKey, finalReplyLease),
            };
        }
        catch (DomainException ex)
        {
            if (def.Mode != Mode.Query) Db.Write((c, tx) => { Journal.Audit(c, tx, Clock, actor, name, null, auditArgs, "error:" + ex.Code); return 0; });
            throw;
        }
        if (def.Mode != Mode.Query) NotifyEvents();
        return result;
    }

    /// <summary>R49: Query with RequiresApproval consumes the approval in a Write before serving the read.</summary>
    private JsonNode? RunQuery(CommandDef def, Actor actor, JsonObject args, string? approvalId, bool needsApproval, Action<Ctx>? validateMessages)
    {
        if (needsApproval)
            Db.Write((c, tx) => { ConsumeApproval(c, tx, actor, def.Name, args, approvalId!); return 0; });
        return Db.Read(c =>
        {
            var ctx = new Ctx(this, actor, c, null);
            validateMessages?.Invoke(ctx);
            if (validateMessages != null && def.Name is "executions.list" or "artifacts.read")
                return DeliveryQuery(ctx, def, args, validateMessages);
            return def.Handler(ctx, args);
        });
    }

    private void RequireWorkerLease(SqliteConnection c, SqliteTransaction tx, Actor actor, AgentRunner.Lease lease)
    {
        if (actor.ExecutionId != lease.ExecutionId || Db.Scalar(c, tx, """
            SELECT 1 FROM jobs j JOIN executions e ON e.id=$execution
            WHERE j.id=$job AND json_extract(j.payload,'$.execution_id')=e.id
              AND j.state='leased' AND j.lease_owner=$worker AND j.fence=$fence AND j.lease_until>$now
              AND e.agent_id=$agent AND e.state IN ('running','acquired')
            """, ("$execution", lease.ExecutionId), ("$job", lease.JobId),
            ("$worker", lease.Worker), ("$fence", lease.Fence), ("$now", Ids.Ts(Clock.Now)),
            ("$agent", actor.PrincipalId)) == null)
            throw new FenceLostException();
    }

    private JsonNode? RunExternal(CommandDef def, Actor actor, JsonObject args, string? approvalId, string? idem, AgentRunner.Lease? lease)
    {
        // R49: mark the approval used (rowsAffected == 1) before any external side effect.
        if (approvalId != null)
            Db.Write((c, tx) => { ConsumeApproval(c, tx, actor, def.Name, args, approvalId); return 0; });
        using var c = Db.Open();
        var r = def.Handler(new Ctx(this, actor, c, null) { WorkerLease = lease }, args);
        Db.Write((wc, tx) =>
        {
            Journal.Audit(wc, tx, Clock, actor, def.Name, null, args, "ok");
            if (idem != null) Db.Exec(wc, tx, "INSERT OR IGNORE INTO idempotency(key,principal_id,command,result,at) VALUES($k,$p,$c,$r,$a)",
                ("$k", idem), ("$p", actor.PrincipalId), ("$c", def.Name), ("$r", J.S(r)), ("$a", Ids.Ts(Clock.Now)));
            return 0;
        });
        return r;
    }

    private static void CheckApprovalRequired(string scope, string action, JsonObject args)
        => throw new ApprovalRequiredException(action, scope, args, Ids.Sha256(action + "\n" + J.Canonical(args)));

    /// <summary>
    /// Verifies hash/status/expiry and consumes the approval in one UPDATE that must affect exactly one row (R49).
    /// Call inside the same IMMEDIATE transaction as a mutate effect, or in a committed write before an external effect.
    /// </summary>
    private void ConsumeApproval(SqliteConnection c, SqliteTransaction tx, Actor actor, string action, JsonObject args, string approvalId)
    {
        var hash = Ids.Sha256(action + "\n" + J.Canonical(args));
        var now = Ids.Ts(Clock.Now);
        var a = Db.Row(c, tx, "SELECT * FROM approvals WHERE id=$i", ("$i", approvalId));
        if (a == null) throw new DomainException("approval_invalid", "Unknown approval", 403);
        if (a["execution_id"] as string != actor.ExecutionId || (string)a["requester_id"]! != actor.PrincipalId || (string)a["action"]! != action || (string)a["params_hash"]! != hash)
            throw new DomainException("approval_mismatch", "Approval is bound to another execution, identity, action or parameters", 403);
        if (a["used_at"] != null || (string)a["state"]! == "used")
            throw new DomainException("approval_replayed", "Approval already used", 403);
        if ((string)a["state"]! == "expired")
            throw new DomainException("approval_expired", "Approval expired", 403);
        if ((string)a["state"]! != "approved")
            throw new DomainException("approval_pending", $"Approval {approvalId} is {(string)a["state"]!}", 409);
        if (a["expires_at"] is string exp && string.CompareOrdinal(exp, now) <= 0)
            throw new DomainException("approval_expired", "Approval expired", 403);

        // R49: consume only when still approved and unused; NULL expires_at means no deadline (SQLite NULL > now is false).
        // Automatic requests carry the grant scope. Explicit requests may narrow it to the target.
        var def = Commands[action];
        var target = def.Target?.Invoke(c, tx, args);
        var scope = target == null ? "instance" : "org:" + target;
        var grant = def.Auth == Auth.Grant ? Authz.Require(c, tx, Clock, actor, action, target) : null;
        if (a["scope"] as string != scope && a["scope"] as string != grant?.Scope)
            throw new DomainException("approval_mismatch", "Approval scope changed", 403);
        var n = Db.Exec(c, tx, """
            UPDATE approvals SET used_at=$n, state='used'
            WHERE id=$i AND state='approved' AND used_at IS NULL
              AND (expires_at IS NULL OR expires_at > $now)
              AND requester_id=$r AND action=$a AND params_hash=$h AND execution_id IS $ex
            """,
            ("$n", now), ("$i", approvalId), ("$ex", actor.ExecutionId), ("$r", actor.PrincipalId), ("$a", action), ("$h", hash), ("$now", now));
        if (n != 1)
            throw new DomainException("approval_replayed", "Approval already used", 403);
    }

    /// <summary>Marks pending approvals past <c>expires_at</c> as expired and ends their waiting runs (R49).</summary>
    public int ExpireDueApprovals()
    {
        var n = Db.Write(ExpireDueApprovals);
        if (n > 0) NotifyEvents();
        return n;
    }

    /// <summary>Creates (or reuses a pending) approval request bound to exact action+params+identity.</summary>
    public string RequestApproval(Actor actor, string action, string scope, JsonObject args, string reason)
    {
        var id = Db.Write((c, tx) => RequestApproval(c, tx, actor, action, scope, args, reason));
        NotifyEvents();
        return id;
    }

    internal string RequestApproval(SqliteConnection c, SqliteTransaction tx, Actor actor, string action, string scope, JsonObject args, string reason)
    {
        var hash = Ids.Sha256(action + "\n" + J.Canonical(args));
        var existing = Db.Scalar(c, tx, """
            SELECT id FROM approvals WHERE requester_id=$r AND params_hash=$h AND state='pending'
              AND execution_id IS $e AND scope=$s AND (expires_at IS NULL OR expires_at>$n)
            """, ("$r", actor.PrincipalId), ("$h", hash), ("$e", actor.ExecutionId), ("$s", scope), ("$n", Ids.Ts(Clock.Now))) as string;
        if (existing != null) return existing;
        var aid = Ids.New("apr");
        Db.Exec(c, tx, "INSERT INTO approvals(id,requester_id,action,scope,params_hash,params,reason,execution_id,expires_at,created_at) VALUES($i,$r,$a,$s,$h,$p,$re,$e,$x,$n)",
            ("$i", aid), ("$r", actor.PrincipalId), ("$a", action), ("$s", scope), ("$h", hash), ("$p", Journal.Redact(args)), ("$re", reason), ("$e", actor.ExecutionId),
            ("$x", Ids.Ts(Clock.Now.AddDays(7))), ("$n", Ids.Ts(Clock.Now)));
        Journal.Event(c, tx, Clock, "approval.requested", actor, aid, null, new JsonObject { ["action"] = action, ["reason"] = reason, ["execution_id"] = actor.ExecutionId });
        return aid;
    }
}

public sealed class ApprovalRequiredException(string action, string scope, JsonObject args, string hash)
    : Exception($"Action '{action}' requires approval")
{
    public string Action { get; } = action;
    public string Scope { get; } = scope;
    public JsonObject Args { get; } = args;
    public string Hash { get; } = hash;
}
