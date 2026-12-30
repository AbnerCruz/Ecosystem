using Institution.Core.Storage;

namespace Institution.Core.Application;

// Inactive proposal. No registration in the command catalog, HTTP or production host.
// A single pinned worker has one canonical msg:<message>:<agent> job per message.
public sealed record OwnWorkItem(string Message,long Sequence,string Execution,string State);
public sealed record OwnWorkPage(OwnWorkItem[] Items,OwnWorkCursor? Next);
public sealed class OwnWorkCursor
{
    internal OwnWorkCursor(Platform source,string pin,long before) =>
        (Source,Pin,Before)=(source,pin,before);
    internal Platform Source {get;}
    internal string Pin {get;}
    internal long Before {get;}
}

public sealed partial class Platform
{
    public OwnWorkPage ReadOwnWorkV1(Actor actor,MessageWorkerProfile approved,string room,
        Action<Ctx> validate,CancellationToken token,OwnWorkCursor? cursor=null,
        (string Message,long Sequence)? exact=null)
    {
        if(actor is not {Kind:"human",IsOwner:false,ExecutionId:null} || validate==null ||
            MessageWorker is not {} w || w!=approved || WorkerPin is not {} pin ||
            actor.PrincipalId!=w.Participant || room!=w.Conversation ||
            cursor!=null && (cursor.Source!=this || cursor.Pin!=pin || exact!=null) ||
            exact is {} key && (key.Sequence<1 || string.IsNullOrWhiteSpace(key.Message)))
            throw new UnauthorizedAccessException();

        // Bound the number of message index entries visited even in sparse rooms.
        // A continuation can therefore follow an empty page. Never scan another room.
        const int batch=100;
        long? upper=exact?.Sequence ?? (cursor==null ? null : cursor.Before-1);
        OwnWorkPage Read()=>Db.Read(c=>{
            token.ThrowIfCancellationRequested();
            using var tx=c.BeginTransaction(deferred:true);
            var x=new Ctx(this,actor,c,tx);
            validate(x);
            if(!CurrentWorker() || LocalReply!=null && !CurrentDirectRoom(c,tx,w) || !DirectGrant(x,"executions.read",w.Organization) ||
                Authz.Require(c,tx,Clock,actor,"executions.read",w.Organization) is not
                    {Action:"executions.read",RequiresApproval:false,ParentId:null} grant ||
                grant.Scope!="org:"+w.Organization ||
                Db.Scalar(c,tx,"SELECT limits FROM grants WHERE id=$g",("$g",grant.Id)) as string!="{}")
                throw new UnauthorizedAccessException();
            var last=Db.Scalar(c,tx,"""
                SELECT c.last_seq FROM conversations c
                JOIN participants u ON u.conversation_id=c.id AND u.principal_id=$me
                JOIN participants v ON v.conversation_id=c.id AND v.principal_id=$agent
                JOIN principals h ON h.id=u.principal_id AND h.state='active' AND h.kind='human' AND h.is_owner=0
                JOIN principals p ON p.id=v.principal_id AND p.state='active' AND p.kind='agent'
                JOIN agents a ON a.id=p.id AND a.state='active' AND a.home_org_id=c.organization_id
                WHERE c.id=$room AND c.organization_id=$org
                """,("$room",room),("$me",w.Participant),("$agent",w.Agent),("$org",w.Organization));
            if(last is not long tail) throw new UnauthorizedAccessException();
            upper??=tail;
            var high=upper.Value;
            var low=exact==null ? Math.Max(1,high-batch+1) : high;
            var rows=Db.Rows(c,tx,"""
                SELECT m.id,m.seq,e.id AS run,e.state
                FROM messages m INDEXED BY ix_messages_conv
                CROSS JOIN jobs j ON j.dedupe_key='msg:'||m.id||':'||$agent AND j.kind='run_step'
                CROSS JOIN executions e ON e.id=json_extract(j.payload,'$.execution_id')
                WHERE m.conversation_id=$room AND m.seq BETWEEN $lo AND $hi AND m.sender_id=$me
                  AND ($message IS NULL OR m.id=$message)
                  AND e.agent_id=$agent AND e.mission_id IS NULL AND e.trigger='message:'||m.id
                  AND json_extract(e.checkpoint,'$.input.worker_pin')=$pin
                  AND json_extract(e.checkpoint,'$.input.message_id')=m.id
                  AND json_extract(e.checkpoint,'$.input.conversation_id')=m.conversation_id
                ORDER BY m.seq DESC
                """,("$room",room),("$lo",low),("$hi",high),("$agent",w.Agent),
                ("$me",w.Participant),("$message",exact?.Message),("$pin",pin));
            validate(x);
            token.ThrowIfCancellationRequested();
            if(!CurrentWorker()) throw new UnauthorizedAccessException();
            return new OwnWorkPage(rows.Select(r=>new OwnWorkItem((string)r["id"]!,(long)r["seq"]!,
                (string)r["run"]!,(string)r["state"]!)).ToArray(),
                exact==null && low>1 ? new OwnWorkCursor(this,pin,low) : null);
        });
        // Recheck the same window with fresh membership and authority. A concurrent
        // insertion above the first high-water mark belongs to the next refresh.
        var initial=Read();
        var current=Read();
        if(!initial.Items.Select(i=>(i.Message,i.Sequence,i.Execution))
            .SequenceEqual(current.Items.Select(i=>(i.Message,i.Sequence,i.Execution))))
            throw new UnauthorizedAccessException();
        return current;
    }
}
