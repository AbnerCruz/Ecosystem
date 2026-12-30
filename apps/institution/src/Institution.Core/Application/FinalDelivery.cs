using Institution.Core.Storage;

namespace Institution.Core.Application;

// Read-only projection. Only the existing final send of the pinned Messages worker
// is eligible. No general access to run output, tool calls or the idempotency ledger.
public sealed record FinalDelivery(string Message,long Sequence,string PromptHash,string ReplyHash);

public sealed partial class Platform
{
    public FinalDelivery? ReadOwnFinal(Actor actor,MessageWorkerProfile approved,string room,string message,string execution,string agent,
        Action<Ctx> validate,CancellationToken token)
    {
        if(actor is not {Kind:"human",IsOwner:false,ExecutionId:null} ||
            MessageWorker is not {} policy || policy!=approved || actor.PrincipalId!=policy.Participant ||
            room!=policy.Conversation || agent!=policy.Agent || validate==null)
            throw new UnauthorizedAccessException();

        FinalDelivery? Read()=>Db.Read<FinalDelivery?>(c=>
        {
            token.ThrowIfCancellationRequested();
            using var tx=c.BeginTransaction(deferred:true);
            var x=new Ctx(this,actor,c,tx);
            validate(x);
            Authz.EnsureActive(c,tx,actor);
            if(!CurrentWorker() || LocalReply!=null && !CurrentDirectRoom(c,tx,policy) || !DirectGrant(x,"executions.read",policy.Organization) ||
                Authz.Require(c,tx,Clock,actor,"executions.read",policy.Organization) is not
                    { Action:"executions.read", RequiresApproval:false, ParentId:null } grant ||
                grant.Scope!="org:"+policy.Organization ||
                Db.Scalar(c,tx,"SELECT limits FROM grants WHERE id=$id",("$id",grant.Id)) as string!="{}")
                throw new UnauthorizedAccessException();

            var rows=Db.Rows(c,tx,"""
                SELECT m.body AS prompt,r.id,r.seq,r.body
                FROM executions e
                JOIN agents a ON a.id=e.agent_id AND a.state='active'
                JOIN principals p ON p.id=a.id AND p.kind='agent' AND p.state='active'
                JOIN messages m ON e.trigger='message:'||m.id AND m.sender_id=$me
                JOIN conversations c ON c.id=m.conversation_id AND c.organization_id=a.home_org_id
                JOIN participants u ON u.conversation_id=c.id AND u.principal_id=$me
                JOIN participants v ON v.conversation_id=c.id AND v.principal_id=a.id
                JOIN principals h ON h.id=u.principal_id AND h.kind='human' AND h.state='active' AND h.is_owner=0
                JOIN jobs j ON j.dedupe_key='msg:'||m.id||':'||a.id AND j.kind='run_step'
                  AND json_extract(j.payload,'$.execution_id')=e.id AND j.state='done' AND j.fence>0
                JOIN idempotency i ON i.key=e.id||':final' AND i.command='messages.send' AND i.principal_id=a.id
                JOIN messages r ON r.id=json_extract(i.result,'$.id') AND r.sender_id=a.id
                  AND r.seq=json_extract(i.result,'$.seq') AND r.conversation_id=json_extract(i.result,'$.conversation_id')
                WHERE e.id=$exec AND e.state='completed' AND e.mission_id IS NULL AND a.id=$agent
                  AND m.id=$msg AND c.id=$chat AND c.organization_id=$org
                  AND json_extract(e.checkpoint,'$.input.worker_pin')=$pin
                  AND json_extract(e.checkpoint,'$.input.message_id')=m.id
                  AND json_extract(e.checkpoint,'$.input.conversation_id')=c.id
                  AND json_type(e.checkpoint,'$.replied') IS NULL
                  AND json_extract(e.checkpoint,'$.final_reply')=e.result
                  AND r.conversation_id=c.id AND r.seq>m.seq AND r.refs='[]'
                  AND r.body=e.result AND r.correlation_id=e.correlation_id
                  AND NOT EXISTS(SELECT 1 FROM idempotency other
                      WHERE other.command=i.command AND other.principal_id=i.principal_id
                        AND other.key<>i.key AND other.key LIKE '%:final'
                        AND json_extract(other.result,'$.id')=r.id)
                  AND NOT EXISTS(SELECT 1 FROM exec_log l WHERE l.execution_id=e.id AND l.kind='error'
                      AND json_type(l.data,'$.reply_failed') IS NOT NULL)
                """,("$me",actor.PrincipalId),("$msg",message),("$chat",policy.Conversation),
                ("$org",policy.Organization),("$pin",WorkerPin),("$exec",execution),("$agent",policy.Agent));
            validate(x);
            token.ThrowIfCancellationRequested();
            if(!CurrentWorker()) throw new UnauthorizedAccessException();
            if(rows.Count==0) return null;
            if(rows is not [var row]) throw new InvalidDataException();
            return new((string)row["id"]!,(long)row["seq"]!,
                Ids.Sha256((string)row["prompt"]!),Ids.Sha256((string)row["body"]!));
        });

        // Never serve a receipt if membership, authority or its evidence changed
        // while the initial snapshot was held.
        var result=Read();
        if(result!=null && Read()!=result) throw new UnauthorizedAccessException();
        return result;
    }
}
