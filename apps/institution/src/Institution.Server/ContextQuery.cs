using System.Text.Json;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Storage;
using Mai.Context;
using Microsoft.Data.Sqlite;

namespace Institution.Server;

// Internal application port only. A future reviewed host must authenticate a dedicated
// session and resolve its live subject binding independently of the conversation DB.
// Never bind this proof, its profile, or a principal from request parameters.
internal interface IContextProof
{
    // Already authenticated by the host. Reading these properties must not perform I/O.
    ConfirmedContext Bound { get; }
    CancellationToken Ended { get; }
    ConfirmedContext? Revalidate();
}

internal sealed record ConfirmedContext(ContextPolicy Profile, ContextPerson Viewer,
    string Session, long BindingRevision, DateTimeOffset Expires);

internal sealed record ContextProfile(ContextPolicy Policy, string Issuer, string Instance,
    string MessagesClient, string MessagesAudience);

internal sealed partial class ContextQuery : IContextSession
{
    private readonly Platform domain;
    private readonly IContextProof authority;

    private readonly ConfirmedContext bound;
    public ContextPolicy Policy => bound.Profile;
    public ContextPerson Viewer => bound.Viewer;
    public CancellationToken Ended { get; }

    private ContextQuery(Platform domain, IContextProof authority,
        ConfirmedContext bound, CancellationToken ended)
        => (this.domain, this.authority, this.bound, Ended) =
            (domain, authority, bound, ended);

    // No profile is registered at startup. Open alone provides only the read session.
    internal static ContextQuery? Open(Platform domain, ContextProfile? profile, IContextProof? authority)
    {
        if (authority == null || profile?.Policy is not { } policy ||
            policy.Origin is not { IsAbsoluteUri: true, Scheme: "https", IsDefaultPort: true,
                UserInfo: "", PathAndQuery: "/", Fragment: "" } ||
            !Uri.TryCreate(profile.Issuer, UriKind.Absolute, out var issuer) ||
            issuer.Scheme != "https" || issuer.UserInfo != "" || issuer.Query != "" || issuer.Fragment != "" ||
            !Id(profile.Instance) || profile.Instance != domain.Setting("instance.id") ||
            !Id(profile.MessagesClient) || !Id(profile.MessagesAudience) || !Id(policy.Client) || !Id(policy.Audience) ||
            policy.Client == profile.MessagesClient || policy.Audience == profile.MessagesAudience ||
            policy.Client == policy.Audience) return null;
        var ended = authority.Ended;
        var bound = authority.Bound;
        if (!ended.CanBeCanceled || ended.IsCancellationRequested || bound?.Viewer is not { } person ||
            bound.Profile != policy || person.Issuer != profile.Issuer || person.Instance != profile.Instance ||
            !Id(person.Subject) || !Id(person.Participant) || !Id(bound.Session) ||
            bound.BindingRevision <= 0 || bound.Expires <= domain.Clock.Now) return null;
        return new ContextQuery(domain, authority, bound, ended);
    }

    private static bool Id(string? id) => id is { Length: > 0 and <= 256 } &&
        !id.Any(char.IsWhiteSpace) && !id.Any(char.IsControl);

    private void RequireCurrent()
    {
        if (authority.Revalidate() != bound ||
            authority.Ended != Ended || Ended.IsCancellationRequested || bound.Expires <= domain.Clock.Now)
            throw new UnauthorizedAccessException();
    }

    public Task<ConversationWork> ReadAsync(string room, CancellationToken ct) => ReadAsync(room, ct, false);

    internal async Task<ConversationWork> ReadAsync(string room, CancellationToken ct, bool candidates, bool versions=false, bool agents=false, bool compare=false, bool guidance=false, string? mission=null, bool results=false, string? resultId=null, string? profile=null)
    {
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(ct, Ended);
        var result = await Task.Run(() => Read(room, pending.Token, candidates, versions, agents, compare, guidance, mission, results, resultId, profile), pending.Token).ConfigureAwait(false);
        pending.Token.ThrowIfCancellationRequested();
        return result;
    }

    private ConversationWork Read(string room, CancellationToken ct, bool candidates, bool versions, bool agents, bool compare, bool guidance, string? mission, bool results, string? resultId, string? profile)
    {
        ct.ThrowIfCancellationRequested();
        if (!Id(room)) throw new UnauthorizedAccessException();
        RequireCurrent();
        var result = domain.Db.Read(c =>
        {
            using var tx = c.BeginTransaction(deferred: true);
            var (org, name) = Require(c, tx, room, Viewer);
            return Snapshot(c, tx, Viewer, room, org, name, ct, versions);
        });
        result.Validate();
        ct.ThrowIfCancellationRequested();
        // Recheck independently of the first SQLite snapshot and without holding it
        // over a call to the authority. A withdrawn grant must not release stale data.
        RequireCurrent();
        result = domain.Db.Read(c =>
        {
            using var tx = c.BeginTransaction(deferred: true);
            if (Require(c, tx, room, Viewer).Org != result.OrganizationId)
                throw new UnauthorizedAccessException();
            return Enrich(c,tx,result,candidates,agents,compare,guidance,mission,results,resultId,profile);
        });
        if (agents && results && authority is IAgentEvidenceV1 proposal && resultId!=null &&
            result.Missions.Any(m=>m.Id==resultId && m.Parts!=null && result.Members.Any(p=>p.Id==m.Responsible && p.Agent!=null)))
        {
            RequireCurrent();
            domain.Db.Read(c=>{
                using var tx=c.BeginTransaction(deferred:true);
                if(Require(c,tx,room,Viewer).Org!=result.OrganizationId ||
                    !AgentEvidence(c,tx,result,resultId,proposal,false).Missions.Any(m=>m.Id==resultId && m.HasResult))
                    throw new UnauthorizedAccessException();
                return 0;
            });
            RequireCurrent();
        }
        ct.ThrowIfCancellationRequested();
        return result;
    }

    // Only Mai submissions whose author, native transition, proof and revision
    // still match. Never return the stored JSON, capture hashes or execution logs.
    private static string MemberIds(ConversationWork w)=>JsonSerializer.Serialize(w.Members.Select(m=>m.Id)
        .Concat(w.Missions.Select(m=>m.Responsible).OfType<string>()).Distinct());
    private static string MissionIds(ConversationWork w)=>JsonSerializer.Serialize(w.Missions.Select(m=>m.Id));
    private ConversationWork Enrich(SqliteConnection c,SqliteTransaction tx,ConversationWork result,bool candidates,
        bool agents,bool compare,bool guidance,string? mission,bool results,string? resultId,string? profile)
    {
            if (guidance)
            {
                var guidedIds=Db.Rows(c,tx,"""
                    SELECT m.id,m.version FROM missions m WHERE m.organization_id=$org AND m.id IN (SELECT value FROM json_each($ids)) AND EXISTS
                    (SELECT 1 FROM mission_guidance g WHERE g.mission_id=m.id)
                    """,("$org",result.OrganizationId),("$ids",MissionIds(result))).ToDictionary(r=>(string)r["id"]!,r=>(long)r["version"]!);
                result=result with {Missions=result.Missions.Select(m=>m with {HasGuidance=guidedIds.ContainsKey(m.Id)}).ToArray()};
                if(mission!=null && (!result.AssembledRoster || result.Missions.Any(m=>m.Id==mission)))
                {
                    var target=result.Missions.SingleOrDefault(m=>m.Id==mission);
                    if(target==null || !guidedIds.TryGetValue(mission,out var version)) throw new UnauthorizedAccessException();
                    if(target.Version!=version) throw new DomainException("version_conflict","Mission changed",409);
                    var history=Direct(c,tx,new Actor(Viewer.Participant,false,"human"),"missions.update",result.OrganizationId);
                    bool VisibleAuthor(string author)=>!result.AssembledRoster ? result.Members.Any(p=>p.Id==author) :
                        Db.Scalar(c,tx,"""
                            SELECT 1 FROM memberships b JOIN principals p ON p.id=b.principal_id
                            WHERE b.principal_id=$id AND b.organization_id=$o AND p.state='active'
                              AND (b.valid_until IS NULL OR b.valid_until>$now)
                              AND (p.kind='human' OR EXISTS (SELECT 1 FROM agents a WHERE a.id=p.id AND a.home_org_id=$o))
                            LIMIT 1
                            """,("$id",author),("$o",result.OrganizationId),("$now",Ids.Ts(domain.Clock.Now)))!=null;
                    var items=Db.Rows(c,tx,"""
                        SELECT revision,content,author_id,changed_at FROM mission_guidance
                        WHERE mission_id=$id ORDER BY revision DESC LIMIT $count
                        """,("$id",mission),("$count",history?6:1)).Select(r=>new GuidanceRevision(
                            (long)r["revision"]!,(string)r["content"]!,r["author_id"] is string a && VisibleAuthor(a)?a:null,
                            r["changed_at"] as string)).ToArray();
                    result=result with {Missions=result.Missions.Select(m=>m==target?m with {Guidance=items}:m).ToArray()};
                }
            }
            if(results) result=WithResults(c,tx,result,resultId);
            if (agents) result=AgentStatus(c, tx, result);
            if (agents && results && authority is IAgentEvidenceV1 proposal)
                result=AgentEvidence(c,tx,result,resultId,proposal,true);
            if(agents && Id(profile) && mission==null && resultId==null &&
                result.Members.Any(m=>m.Id==profile && m.Agent!=null) &&
                Direct(c,tx,new Actor(Viewer.Participant,false,"human"),"tools.list",result.OrganizationId))
            {
                // AgentStatus just checked the active principal and current home membership
                // in this same snapshot. Do not return global catalog or shared profiles.
                var raw=Db.Scalar(c,tx,"""
                    SELECT tools FROM agents a WHERE a.id=$id AND a.home_org_id=$o
                      AND NOT EXISTS (SELECT 1 FROM memberships m WHERE m.principal_id=a.id AND m.organization_id<>$o)
                    """,("$id",profile),("$o",result.OrganizationId)) as string;
                if(raw!=null && J.P(raw) is System.Text.Json.Nodes.JsonArray {Count:<=12} items &&
                    items.All(v=>v?.ToString() is "missions.get" or "missions.list" or "organizations.get" or "agents.get"))
                {
                    bool Has(string name)=>items.Any(v=>v?.ToString()==name);
                    var queries=new AgentQueries(Has("missions.get"),Has("missions.list"),Has("organizations.get"),Has("agents.get"));
                    result=result with {Members=result.Members.Select(m=>m.Id==profile && m.Agent is {} setup
                        ? m with {Agent=setup with {Queries=queries}} : m).ToArray()};
                }
            }
            if (!candidates || result.Members.Length==0 ||
                !(result.AssembledRoster ? Db.Scalar(c,tx,"SELECT 1 FROM missions WHERE organization_id=$o AND state='open' AND assignee_id IS NULL LIMIT 1",("$o",result.OrganizationId))!=null :
                    result.Missions.Any(m => m.State == "open" && m.Responsible == null && !m.HiddenResponsible)) ||
                !Direct(c, tx, new Actor(Viewer.Participant, false, "human"), "missions.assign", result.OrganizationId))
                return result;

            // Same human subset as LocalManagement. Only annotate visible members,
            // never return a directory, principal credentials or a command grant.
            var ids = Db.Rows(c, tx, """
                SELECT DISTINCT p.id FROM participants t JOIN principals p ON p.id=t.principal_id
                JOIN memberships m ON m.principal_id=p.id AND m.organization_id=$org
                WHERE t.conversation_id=$room AND t.principal_id IN (SELECT value FROM json_each($ids)) AND p.kind='human' AND p.is_owner=0 AND p.state='active'
                  AND (m.valid_until IS NULL OR m.valid_until>$now)
                """, ("$org",result.OrganizationId), ("$room",result.Room), ("$ids",MemberIds(result)), ("$now",Ids.Ts(domain.Clock.Now)))
                .Select(r => (string)r["id"]!).ToHashSet(StringComparer.Ordinal);
            return result with { Members=result.Members.Select(m=>m with { HumanCandidate=ids.Contains(m.Id),
                Agent=compare && m.Agent is {} setup ? setup with {Compare=true} : m.Agent }).ToArray() };
    }

    private sealed record Variant(string Item,long Round,string Result,string Evidence,string? Capture);
    private sealed record Pick(string Item,long Round,string Comment);

    private ConversationWork WithResults(SqliteConnection c,SqliteTransaction tx,ConversationWork work,string? selected)
    {
        var viewer=new Actor(Viewer.Participant,false,"human");
        var reviewer=Direct(c,tx,viewer,"missions.review",work.OrganizationId);
        var submitter=Direct(c,tx,viewer,"missions.submit",work.OrganizationId);
        if(!reviewer && !submitter) return work;
        var eligible=Db.Rows(c,tx,"""
            SELECT m.id,m.assignee_id,m.version FROM missions m
            JOIN principals p ON p.id=m.assignee_id AND p.kind='human' AND p.state='active' AND p.is_owner=0
            JOIN participants t ON t.principal_id=p.id AND t.conversation_id=$room
            WHERE m.organization_id=$org AND m.id IN (SELECT value FROM json_each($ids)) AND m.state IN ('review','done')
              AND m.requires_human_acceptance=1 AND m.requires_evidence=1
              AND EXISTS (SELECT 1 FROM memberships b WHERE b.principal_id=p.id AND b.organization_id=$org
                  AND (b.valid_until IS NULL OR b.valid_until>$now))
              AND NOT EXISTS (SELECT 1 FROM executions WHERE mission_id=m.id)
              AND EXISTS (SELECT 1 FROM events e WHERE e.organization_id=$org AND e.subject_id=m.id
                  AND e.type='mai.mission.submitted' AND e.actor_id=p.id AND json_extract(e.payload,'$.format')='items-v1')
            """,("$room",work.Room),("$org",work.OrganizationId),("$ids",MissionIds(work)),("$now",Ids.Ts(domain.Clock.Now)))
            .ToDictionary(r=>(string)r["id"]!);
        return work with {Missions=work.Missions.Select(m=>{
            if(m.Responsible==null || !(m.Responsible==Viewer.Participant?submitter:reviewer) ||
                !eligible.TryGetValue(m.Id,out var row) || row["assignee_id"] as string!=m.Responsible ||
                (long)row["version"]! != m.Version) return m;
            return m with {HasResult=true,Parts=m.Id==selected ? ResultParts(c,tx,work.OrganizationId,m) : null};
        }).ToArray()};
    }

    private static ResultPart[]? ResultParts(SqliteConnection c,SqliteTransaction tx,string org,VisibleMission m)
    {
        var row=Db.Row(c,tx,"""
            SELECT m.result,m.evidence,m.acceptance,s.seq,json_extract(s.payload,'$.proof') AS proof
            FROM missions m JOIN events s ON s.subject_id=m.id AND s.organization_id=m.organization_id
            JOIN events t ON t.seq=json_extract(s.payload,'$.transition') AND t.type='mission.review'
              AND t.actor_id=s.actor_id AND t.subject_id=m.id AND t.organization_id=m.organization_id AND t.seq<s.seq
            WHERE m.id=$id AND m.organization_id=$org AND s.type='mai.mission.submitted' AND s.actor_id=m.assignee_id
              AND json_extract(s.payload,'$.format')='items-v1' AND json_extract(s.payload,'$.revision')=$version
            ORDER BY s.seq DESC LIMIT 1
            """,("$id",m.Id),("$org",org),("$version",m.Version-(m.State=="done"?1:0)));
        if(row==null || row["result"] is not string result || row["evidence"] is not string raw) return null;
        var evidence=System.Text.Json.Nodes.JsonNode.Parse(raw)?.ToJsonString();
        var proof=Ids.Sha256(JsonSerializer.Serialize(new {m.Id,Person=m.Responsible,m.Title,
            Acceptance=(string)row["acceptance"]!,m.Dependencies,result,evidence}));
        if(proof!=row["proof"] as string || JsonSerializer.Deserialize<Variant[]>(result) is not {Length:>0} parts) return null;
        Pick[]? picks=null;
        if(m.State=="done")
        {
            var receipt=Db.Row(c,tx,"""
                SELECT json_extract(d.payload,'$.picks') AS picks,json_extract(d.payload,'$.feedback') AS feedback
                FROM events d JOIN events t ON t.seq=json_extract(d.payload,'$.transition')
                  AND t.subject_id=d.subject_id AND t.organization_id=d.organization_id AND t.actor_id=d.actor_id
                WHERE d.subject_id=$id AND d.organization_id=$org AND d.type='mai.mission.reviewed'
                  AND t.type='mission.done' AND coalesce(json_extract(t.payload,'$.note'),'')=''
                  AND d.seq>t.seq AND t.seq>$sent AND t.actor_id<>$author
                  AND json_extract(d.payload,'$.submission')=$sent AND json_extract(d.payload,'$.proof')=$proof
                  AND json_extract(d.payload,'$.revision')=$version ORDER BY d.seq DESC LIMIT 1
                """,("$id",m.Id),("$org",org),("$sent",row["seq"]),("$author",m.Responsible),
                ("$proof",proof),("$version",m.Version));
            if(receipt==null) return null;
            picks=receipt["picks"] is string json ? JsonSerializer.Deserialize<Pick[]>(json) : null;
            var digest=Ids.Sha256(picks==null?"":JsonSerializer.Serialize(new {note="",picks}));
            if(receipt["feedback"] as string!=digest || (picks==null && parts.Length!=1)) return null;
        }
        return parts.Select(v=>new ResultPart(v.Item,v.Round,v.Result,v.Evidence,v.Capture!=null,
            m.State=="done" && (picks==null || picks.Any(p=>p.Item==v.Item && p.Round==v.Round)))).ToArray();
    }

    private ConversationWork AgentStatus(SqliteConnection c, SqliteTransaction tx, ConversationWork work)
    {
        var now = Ids.Ts(domain.Clock.Now);
        var org = work.OrganizationId;
        var setups = Db.Rows(c, tx, """
            SELECT a.id,a.state,a.provider_id IS NOT NULL AS configured,a.activation,a.max_steps
            FROM agents a JOIN principals p ON p.id=a.id AND p.kind='agent' AND p.state='active'
            WHERE a.home_org_id=$o AND a.id IN (SELECT value FROM json_each($ids)) AND EXISTS (SELECT 1 FROM memberships b WHERE b.organization_id=$o
                AND b.principal_id=a.id AND (b.valid_until IS NULL OR b.valid_until>$now))
            """, ("$o",org), ("$now",now),("$ids",MemberIds(work))).ToDictionary(r=>(string)r["id"]!, r=>new AgentSetup(
                r["state"] as string=="active", (long)r["configured"]! != 0,
                J.Bool(J.O((string)r["activation"]!), "on_mission", true), checked((int)(long)r["max_steps"]!)));
        if (setups.Count==0) return work;
        var members=work.Members.Select(p=>p with {Agent=setups.GetValueOrDefault(p.Id)}).ToArray();
        if (work.Missions.Length==0 || !Direct(c,tx,new Actor(Viewer.Participant,false,"human"),"executions.read",org))
            return work with { Members=members };

        // Only the current assignee's runs. Prefer a live lease, then the most
        // recently updated record. Never transmit logs, raw reasons or usage.
        var runs=Db.Rows(c,tx,"""
            WITH live AS (
                SELECT json_extract(payload,'$.execution_id') AS id FROM jobs
                WHERE kind='run_step' AND state='leased' AND lease_owner IS NOT NULL AND lease_until>$now
            ), ranked AS (
                SELECT m.id AS mission_id,m.assignee_id AS agent_id,e.state,e.updated_at,e.wait_reason,l.id IS NOT NULL AS leased,
                    ROW_NUMBER() OVER(PARTITION BY m.id ORDER BY
                        (e.state IN ('running','acquired') AND l.id IS NOT NULL) DESC,e.updated_at DESC,e.id DESC) AS n
                FROM missions m JOIN agents a ON a.id=m.assignee_id AND a.home_org_id=$o
                LEFT JOIN executions e ON e.mission_id=m.id AND e.agent_id=m.assignee_id
                  AND NOT EXISTS (SELECT 1 FROM events change
                    WHERE change.type='mission.assigned' AND change.subject_id=m.id
                      AND json_extract(change.payload,'$.assignee_id') IS NOT e.agent_id
                      AND change.seq>COALESCE((SELECT q.seq FROM events q
                        WHERE q.type='execution.queued' AND q.subject_id=e.id ORDER BY q.seq LIMIT 1),0))
                LEFT JOIN live l ON l.id=e.id WHERE m.organization_id=$o AND m.id IN (SELECT value FROM json_each($ids))
            )
            SELECT * FROM ranked WHERE n=1
            """, ("$o",org), ("$now",now),("$ids",MissionIds(work))).ToDictionary(r=>((string)r["mission_id"]!, (string)r["agent_id"]!),
                r=>r["state"]==null ? new RunObservation("none",null,null) : Observe((string)r["state"]!, (long)r["leased"]! != 0, (string)r["updated_at"]!,r["wait_reason"] as string));
        return work with { Members=members, Missions=work.Missions.Select(m=>
            m.Responsible is {} id && setups.ContainsKey(id)
                ? m with {Run=runs.GetValueOrDefault((m.Id,id))}
                : m).ToArray() };
    }

    internal static RunObservation Observe(string state, bool leased, string updated, string? reason)
    {
        var status=state switch {
            "running" or "acquired" when leased=>state,
            "queued" or "waiting" or "failed" or "completed" or "cancelled"=>state,
            _=>"unconfirmed"
        };
        // Only disclose the category of the recorded stop, never approval IDs or parameters.
        var block=status=="failed" && reason?.StartsWith("approval_expired:",StringComparison.Ordinal)==true
            ? "approval_expired" : status!="waiting" ? null : reason?.Split(':',2)[0] switch {
            "approval"=>"approval",
            "progress_required"=>"progress",
            "budget_required" or "budget_unavailable" or "budget_suspended" or "budget_insufficient"=>"budget",
            "no_provider" or "provider_disabled" or "mission_provider" or "no_model" or "credentials_missing"=>"provider",
            "mission_dependency"=>"dependency",
            _=>null
        };
        return new(status,updated,block);
    }

    private (string Org, string Name) Require(SqliteConnection c, SqliteTransaction tx, string room, ContextPerson viewer)
    {
        var row = Db.Row(c, tx, """
            SELECT o.id,o.name FROM conversations r
            JOIN organizations o ON o.id=r.organization_id AND o.state='active'
            JOIN participants p ON p.conversation_id=r.id
            JOIN principals h ON h.id=p.principal_id AND h.kind='human' AND h.is_owner=0 AND h.state='active'
            JOIN memberships m ON m.principal_id=h.id AND m.organization_id=o.id
            WHERE r.id=$room AND h.id=$me AND (m.valid_until IS NULL OR m.valid_until>$now)
              AND (SELECT value FROM settings WHERE key='instance.id')=$instance LIMIT 1
            """, ("$room", room), ("$me", viewer.Participant), ("$now", Ids.Ts(domain.Clock.Now)),
            ("$instance", viewer.Instance)) ?? throw new UnauthorizedAccessException();
        var org = (string)row["id"]!;
        var ancestors = Authz.Ancestors(c, tx, org);
        if (ancestors.Count >= 256 || ancestors.Distinct().Count() != ancestors.Count ||
            ancestors.Any(id => Db.Scalar(c, tx, "SELECT state FROM organizations WHERE id=$id", ("$id", id)) as string != "active"))
            throw new UnauthorizedAccessException();
        var actor = new Actor(viewer.Participant, false, "human");
        foreach (var action in new[] { "organizations.get", "missions.read", "agents.read" })
            if (!Direct(c, tx, actor, action, org)) throw new UnauthorizedAccessException();
        return (org, (string)row["name"]!);
    }

    private bool Direct(SqliteConnection c, SqliteTransaction tx, Actor actor, string action, string org)
    {
        Authz.GrantRow? grant;
        try { grant = Authz.Require(c, tx, domain.Clock, actor, action, org); }
        catch (DomainException) { return false; }
        return grant is { RequiresApproval: false, ParentId: null } && grant.Action == action &&
            grant.Scope == "org:" + org &&
            Db.Scalar(c, tx, "SELECT limits FROM grants WHERE id=$id", ("$id", grant.Id)) as string == "{}";
    }

    // Host-only binding for one room. currentManager is a live, non-I/O check
    // of a separately authenticated Institution session, never a request identity.
    // localBinding must reflect the current host revision without external I/O.
    internal Creation ForCreation(string room, string org, Func<Actor?> currentManager,
        Func<ConfirmedContext?> localBinding, CancellationToken commandEnded, bool allowAssignment=false, bool allowRename=false) =>
        new Creation(this, room, org, currentManager, localBinding, commandEnded, allowAssignment, allowRename);

    internal sealed class Creation(ContextQuery reader, string room, string org,
        Func<Actor?> currentManager, Func<ConfirmedContext?> localBinding, CancellationToken commandEnded, bool allowAssignment, bool allowRename) : IOpenMissionSession, IHumanAssignmentSession, IRenameSession
    {
        public ContextPolicy Policy => reader.Policy;
        public ContextPerson Viewer => reader.Viewer;
        public CancellationToken Ended => reader.Ended;
        public Task<ConversationWork> ReadAsync(string id, CancellationToken ct) => reader.ReadAsync(id, ct);

        private Actor Manager()
        {
            if (!commandEnded.CanBeCanceled || commandEnded.IsCancellationRequested || Ended.IsCancellationRequested ||
                reader.bound.Expires <= reader.domain.Clock.Now ||
                currentManager() is not { Kind: "human", IsOwner: false, ExecutionId: null } actor ||
                actor.PrincipalId != Viewer.Participant) throw new UnauthorizedAccessException();
            return actor;
        }

        private void Validate(Ctx ctx)
        {
            if (localBinding() != reader.bound || Manager().PrincipalId != ctx.Actor.PrincipalId ||
                reader.Require(ctx.C, ctx.Tx!, room, Viewer).Org != org) throw new UnauthorizedAccessException();
        }

        public Task<bool> CanCreateAsync(ConversationWork work, CancellationToken ct) => Check(work, false, ct);
        public Task<bool> CanAssignAsync(ConversationWork work, CancellationToken ct) => allowAssignment ? Check(work, true, ct) : Task.FromResult(false);
        public Task<bool> CanRenameAsync(ConversationWork work, CancellationToken ct) =>
            allowRename ? Check(work,false,ct,rename:true) : Task.FromResult(false);
        private Task<bool> Check(ConversationWork work, bool assign, CancellationToken ct, bool rename=false) =>
            work.Viewer!=Viewer || work.Room!=room || work.OrganizationId!=org ? Task.FromResult(false) : Probe(assign,ct,rename);
        internal Task<bool> Probe(bool assign,CancellationToken ct,bool rename=false) => Task.Run(() =>
        {
            if(assign && !allowAssignment || rename && !allowRename) return false;
            try
            {
                reader.RequireCurrent();
                return reader.domain.Db.Read(c =>
                {
                    using var tx = c.BeginTransaction(deferred: true);
                    var ctx = new Ctx(reader.domain, Manager(), c, tx);
                    Validate(ctx);
                    if (rename) return reader.Direct(c,tx,ctx.Actor,"missions.update",org);
                    if (assign) return reader.Direct(c, tx, ctx.Actor, "missions.assign", org);
                    reader.domain.RequireMissionCreator(ctx, org);
                    return true;
                });
            }
            catch (Exception e) when (e is UnauthorizedAccessException or DomainException) { return false; }
        }, ct);

        public Task<string> CreateAsync(string id, Guid intent, string title, CancellationToken ct) =>
            Commit(id, ct, (actor, check)=>reader.domain.CreateOpenMission(actor, room, org, intent, title, check));

        public Task<string> AssignAsync(string id, Guid key, HumanAssignment choice, CancellationToken ct) =>
            !allowAssignment ? throw new UnauthorizedAccessException() :
            Commit(id, ct, (actor, check)=>reader.domain.AssignOpenHuman(actor, room, org, key,
                choice.Mission, choice.Version, choice.Person, check));

        public Task<string> RenameAsync(string id, Guid key, MissionRename change, CancellationToken ct) =>
            !allowRename ? throw new UnauthorizedAccessException() :
            Commit(id,ct,(actor,check)=>reader.domain.RenameOpenMission(actor,room,org,key,
                change.Mission,change.Version,change.Title,check));

        private Task<string> Commit(string id, CancellationToken ct, Func<Actor,Action<Ctx>,string> command) => Task.Run(() =>
        {
            if (room != id || !Id(room) || !Id(org)) throw new UnauthorizedAccessException();
            reader.RequireCurrent();
            var result = command(Manager(), ctx =>
            {
                ct.ThrowIfCancellationRequested();
                Validate(ctx);
            });
            ct.ThrowIfCancellationRequested();
            reader.RequireCurrent();
            Manager();
            return result;
        }, ct);
    }

    private ConversationWork Snapshot(SqliteConnection c, SqliteTransaction tx, ContextPerson viewer,
        string room, string org, string name, CancellationToken ct, bool versions)
    {
        var people = Db.Rows(c, tx, """
            SELECT p.id,p.name,group_concat(m.role, ' · ' ORDER BY m.role) AS role
            FROM memberships m JOIN principals p ON p.id=m.principal_id AND p.state='active'
            LEFT JOIN agents a ON a.id=p.id AND a.home_org_id=$org
            WHERE m.organization_id=$org AND (m.valid_until IS NULL OR m.valid_until>$now)
              AND (p.kind='human' OR a.id IS NOT NULL)
            GROUP BY p.id,p.name ORDER BY p.name,p.id LIMIT 101
            """, ("$org", org), ("$now", Ids.Ts(domain.Clock.Now)))
            .Select(r => new VisibleMember((string)r["id"]!, (string)r["name"]!, (string)r["role"]!)).ToArray();
        if (people.Length > 100) throw new InvalidDataException();
        var visible = people.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        ct.ThrowIfCancellationRequested();
        var dependencies = Db.Rows(c, tx, """
            SELECT d.mission_id,d.depends_on FROM mission_deps d JOIN missions m ON m.id=d.mission_id
            WHERE m.organization_id=$org ORDER BY d.mission_id,d.depends_on
            """, ("$org", org)).ToLookup(r => (string)r["mission_id"]!, r => (string)r["depends_on"]!);
        var missions = Db.Rows(c, tx, """
            SELECT id,title,state,assignee_id,version FROM missions WHERE organization_id=$org
            ORDER BY priority DESC,created_at,id
            """, ("$org", org)).Select(r =>
            {
                ct.ThrowIfCancellationRequested();
                var id = (string)r["id"]!;
                var person = r["assignee_id"] as string;
                var hidden = person != null && !visible.Contains(person);
                return new VisibleMission(id, (string)r["title"]!, (string)r["state"]!,
                    hidden ? null : person, hidden, dependencies[id].ToArray()) { Version=versions ? (long)r["version"]! : 0 };
            }).ToArray();
        return new(viewer, room, org, name, true, people, missions);
    }
}
