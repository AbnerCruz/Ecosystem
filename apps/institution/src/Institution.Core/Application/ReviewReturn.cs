using Institution.Core.Execution;
using System.Text.Json;
using System.Text.Json.Nodes;
using Institution.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Institution.Core.Application;

// Proposed service-only binding. Never derived from prompt text or parent_id alone.
// The host must attest the originating request, delegation and authorization revision.
public sealed record ReviewReturn(string Organization,string Room,string Request,string Manager,
    string Parent,long ParentVersion,string Analyst,string Child,long ChildVersion,string Reviewer,
    string ReviewRun,string AuthorizationRevision);

public sealed partial class Platform
{
    private Func<Ctx,ReviewReturn,bool>? _reviewAuthority;
    public void BindReviewReturns(Func<Ctx,ReviewReturn,bool> current)
    {
        if(LocalMissions==null || _reviewAuthority!=null) throw new InvalidOperationException();
        _reviewAuthority=current ?? throw new ArgumentNullException(nameof(current));
    }

    private static DomainException ReviewUnavailable()=>new("review_return_unavailable","Review binding unavailable",409);

    public void AcceptForSynthesis(Actor manager,ReviewReturn link,Guid intent,bool resume=false)
    {
        if(manager is not {IsOwner:false,Kind:"human",ExecutionId:null} || manager.PrincipalId!=link.Manager ||
           intent==Guid.Empty || link.Analyst==link.Reviewer || link.Parent==link.Child ||
           string.IsNullOrWhiteSpace(link.AuthorizationRevision)) throw ReviewUnavailable();
        var signature="review-return-v1:"+Ids.Sha256(JsonSerializer.Serialize(link));
        void Validate(Ctx x)
        {
            RequireReviewScope(x,link);
            if(!resume) return;
            var run=Db.Scalar(x.C,x.Tx,"""
                SELECT e.id FROM executions e JOIN idempotency i ON i.principal_id=$human
                WHERE i.command=$signature AND i.key=$key AND e.mission_id=$parent
                AND e.state='waiting' AND e.wait_reason='review_return_unavailable'
                AND json_extract(e.checkpoint,'$.review_return')=json($link)
                """,("$human",link.Manager),("$signature",signature),("$key","review-return:"+intent.ToString("N")),
                ("$parent",link.Parent),("$link",JsonSerializer.Serialize(link))) as string;
            if(run!=null)
            {
                ReviewInput(x.C,x.Tx!,run,link);
                ResumeExecution(x.C,x.Tx!,run,"review authority restored");
            }
            else if(Db.Scalar(x.C,x.Tx,"SELECT 1 FROM idempotency WHERE key=$k AND principal_id=$h",
                ("$k","review-return:"+intent.ToString("N")),("$h",link.Manager))==null) throw ReviewUnavailable();
        }
        ExecuteCore(manager,"missions.review",new(){["id"]=link.Child,["expected_version"]=link.ChildVersion,
            ["decision"]="accept"},"review-return:"+intent.ToString("N"),null,
            contextual:(Validate,signature,link.Organization),reviewReturn:link);
    }

    private void RequireReviewScope(Ctx x,ReviewReturn b)
    {
        if(LocalMissions==null || _reviewAuthority?.Invoke(x,b)!=true) throw ReviewUnavailable();
        var analyst=new Actor(b.Analyst,false,"agent");
        var reviewer=new Actor(b.Reviewer,false,"agent");
        foreach(var person in new[]{x.Actor,analyst,reviewer})
        {
            Authz.EnsureActive(x.C,x.Tx,person);
            if(Db.Scalar(x.C,x.Tx,"""
                SELECT 1 FROM memberships m JOIN organizations o ON o.id=m.organization_id
                WHERE m.principal_id=$p AND o.id=$o AND o.state='active'
                AND (m.valid_until IS NULL OR m.valid_until>$now)
                """,("$p",person.PrincipalId),("$o",b.Organization),("$now",x.Now))==null) throw ReviewUnavailable();
        }
        RequireDirectMission(x,b.Organization,"missions.review");
        RequireDirectMission(x,b.Organization,"missions.read");
        RequireDirectMission(new Ctx(this,analyst,x.C,x.Tx),b.Organization,"missions.read");
        if(Db.Scalar(x.C,x.Tx,"""
            SELECT 1 FROM conversations c JOIN messages m ON m.conversation_id=c.id
            JOIN principals h ON h.id=$human AND h.kind='human' AND h.is_owner=0 AND h.state='active'
            JOIN agents a ON a.id=$a AND a.home_org_id=c.organization_id
            JOIN agents r ON r.id=$r AND r.home_org_id=c.organization_id
            WHERE c.id=$room AND c.organization_id=$org AND c.kind='direct'
            AND m.id=$request AND m.sender_id=$human AND m.refs='[]'
            AND (SELECT count(*) FROM participants WHERE conversation_id=c.id)=2
            AND (SELECT count(*) FROM participants WHERE conversation_id=c.id AND principal_id IN ($a,$human))=2
            AND EXISTS(SELECT 1 FROM json_each(a.tools) WHERE value='messages.send')
            """,("$room",b.Room),("$org",b.Organization),("$request",b.Request),("$human",b.Manager),
            ("$a",b.Analyst),("$r",b.Reviewer))==null) throw ReviewUnavailable();
    }

    // Runs after the canonical acceptance and dependency wake, before either commits.
    private void AttachReturn(Ctx x,ReviewReturn b)
    {
        var run=PendingActivation(x,b.Parent,b.Analyst)?["id"] as string ?? throw ReviewUnavailable();
        if(!UnstartedActivations(x,b.Parent,b.Analyst).SequenceEqual(new[]{run}) ||
            Db.Exec(x.C,x.Tx,"""
                UPDATE executions SET checkpoint=json_set(checkpoint,'$.review_return',json($link))
                WHERE id=$run AND state='queued' AND json_extract(checkpoint,'$.input.worker_pin')=$pin
                AND json_type(checkpoint,'$.review_return') IS NULL
                """,("$link",JsonSerializer.Serialize(b)),("$run",run),("$pin",WorkerPin))!=1)
            throw ReviewUnavailable();
        ReviewInput(x.C,x.Tx!,run,b);
    }

    private string ReviewInput(SqliteConnection c,SqliteTransaction tx,string run,ReviewReturn b)
    {
        var human=new Ctx(this,new Actor(b.Manager,false,"human"),c,tx);
        RequireReviewScope(human,b);
        // This first version accepts a completed textual submission only. A file reference,
        // unrelated run, stale review or prior parent effect cannot stand in for that text.
        var text=Db.Scalar(c,tx,"""
            SELECT json_object('request',(SELECT body FROM messages WHERE id=$request AND conversation_id=$room),
                'title',p.title,'proposal',p.description,'criteria',p.acceptance,'review',ch.result) FROM missions ch JOIN missions p ON ch.parent_id=p.id
            JOIN mission_deps d ON d.mission_id=p.id AND d.depends_on=ch.id
            JOIN executions e ON e.mission_id=ch.id AND e.agent_id=ch.assignee_id AND e.state='completed'
            JOIN exec_log l ON l.execution_id=e.id AND l.kind='tool_call' AND json_extract(l.data,'$.tool')='missions.submit'
            JOIN idempotency i ON i.principal_id=e.agent_id AND i.key=json_extract(l.data,'$.key') AND i.command='missions.submit'
            JOIN executions a ON a.mission_id=p.id AND a.agent_id=p.assignee_id
            WHERE p.id=$p AND p.version=$pv AND p.assignee_id=$analyst AND p.state='ready'
              AND p.organization_id=$org AND p.requires_evidence=0 AND p.result IS NULL AND length(trim(ch.result))>0
              AND NOT EXISTS(SELECT 1 FROM executions z WHERE z.mission_id=p.id AND z.id<>a.id)
              AND ch.organization_id=$org AND ch.id=$child AND ch.version=$cv AND ch.assignee_id=$reviewer
              AND ch.state='done' AND ch.requires_human_acceptance=1 AND ch.evidence='[]'
              AND a.id=$run AND e.id=$reviewRun AND json_extract(e.checkpoint,'$.input.worker_pin')=$pin
              AND json_extract(i.result,'$.id')=ch.id AND json_extract(i.result,'$.result')=ch.result
              AND json_extract(i.result,'$.version')=$submitted AND json_extract(i.result,'$.state')='review'
              AND NOT EXISTS(SELECT 1 FROM mission_deps x LEFT JOIN missions m ON m.id=x.depends_on
                  WHERE x.mission_id=p.id AND (m.id IS NULL OR m.state!='done'))
            """,("$request",b.Request),("$room",b.Room),("$p",b.Parent),("$pv",b.ParentVersion+1),("$analyst",b.Analyst),("$org",b.Organization),
            ("$child",b.Child),("$cv",b.ChildVersion+1),("$reviewer",b.Reviewer),("$run",run),
            ("$reviewRun",b.ReviewRun),("$pin",WorkerPin),("$submitted",b.ChildVersion)) as string;
        if(string.IsNullOrWhiteSpace(text) || !CurrentAssignment(c,tx,run) || !CurrentAssignment(c,tx,b.ReviewRun))
            throw ReviewUnavailable();
        return text;
    }

    internal string? ReviewContext(SqliteConnection c,SqliteTransaction tx,string run,JsonObject cp)
    {
        if(cp["review_return"] is not JsonObject node) return null;
        return ReviewInput(c,tx,run,node.Deserialize<ReviewReturn>()!);
    }

    private ReviewReturn? CheckReturnSubmission(Ctx x,string run,JsonObject args)
    {
        var raw=Db.Scalar(x.C,x.Tx,"SELECT json_extract(checkpoint,'$.review_return') FROM executions WHERE id=$id",("$id",run)) as string;
        if(raw==null) return null;
        var b=JsonSerializer.Deserialize<ReviewReturn>(raw)!;
        if(x.Actor.PrincipalId!=b.Analyst || J.Req(args,"id")!=b.Parent ||
           string.IsNullOrWhiteSpace(J.Req(args,"result")) || args["evidence"] is JsonArray {Count:>0}) throw ReviewUnavailable();
        try { ReviewInput(x.C,x.Tx!,run,b); }
        catch(Exception e) when(e is UnauthorizedAccessException or DomainException or OperationCanceledException)
        { throw ReviewUnavailable(); }
        return b;
    }

    private void DeliverReturn(Ctx x,ReviewReturn b,JsonObject submitted)
    {
        var state=J.Req(submitted,"state");
        if(state is not ("review" or "done")) throw ReviewUnavailable();
        var label=state=="review" ? "Síntese enviada para aceite humano" : "Síntese final";
        var body=label+" · "+J.Req(submitted,"title")+"\n\n"+J.Req(submitted,"result");
        var args=new JsonObject{["conversation_id"]=b.Room,["body"]=body};
        var send=Commands["messages.send"];
        JsonSchema.Validate(send.Schema,args,"args");
        var receipt=send.Handler(x,args)!;
        Journal.Audit(x.C,x.Tx!,Clock,x.Actor,"messages.send",b.Organization,new JsonObject{["conversation_id"]=b.Room,["has_references"]=false},"ok");
        LogExec(x.C,x.Tx!,x.Actor.ExecutionId!,"review_return",new JsonObject {
            ["message"]=receipt["id"]!.ToString(),["request"]=b.Request,["room"]=b.Room,
            ["child"]=b.Child,["revision"]=b.ChildVersion,["parent"]=b.Parent,
            ["submitted"]=submitted["version"]!.DeepClone()},x.Now);
    }
}
