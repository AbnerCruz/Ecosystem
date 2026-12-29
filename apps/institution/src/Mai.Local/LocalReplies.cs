using System.Text.Json;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Storage;
using Mai.Client;

namespace Mai.Local;

// Disposable host only. One consistent snapshot of the existing worker ledger.
// The account binding and admitted policy come from the host, never from a chat.
internal sealed class LocalReplies(Platform host,Actor actor,MessagesBinding account,
    MessageWorkerProfile policy,Func<bool> current) : IFinalReplies
{
    private readonly string _pin=Ids.Sha256(JsonSerializer.Serialize(policy));

    public bool Supports(QueueTarget target) =>
        target.Binding==account && actor.Kind=="human" && !actor.IsOwner &&
        actor.PrincipalId==account.PrincipalId && account.PrincipalId==policy.Participant &&
        target.Room==policy.Conversation && target.Agent==policy.Agent;

    public Task<FinalReceipt?> LocateAsync(QueueTarget target,CancellationToken token) =>
        Task.Run(()=>host.Db.Read<FinalReceipt?>(c=>
        {
            void RequirePolicy()
            {
                token.ThrowIfCancellationRequested();
                if (!Supports(target) || !current() || policy.Expires<=host.Clock.Now)
                    throw new HttpRequestException("Reply unavailable",null,System.Net.HttpStatusCode.Forbidden);
            }
            RequirePolicy();
            using var tx=c.BeginTransaction(deferred:true);
            Authz.EnsureActive(c,tx,actor);
            var scope="org:"+policy.Organization;
            var grants=Db.Rows(c,tx,"""
                SELECT id FROM grants WHERE subject_id=$p AND action='executions.read'
                  AND scope=$s AND revoked_at IS NULL AND requires_approval=0
                """,("$p",actor.PrincipalId),("$s",scope));
            if (!grants.Any(g=>Authz.GrantValid(c,tx,(string)g["id"]!,Ids.Ts(host.Clock.Now))) ||
                Authz.Require(c,tx,host.Clock,actor,"executions.read",policy.Organization) is not {RequiresApproval:false})
                throw new HttpRequestException("Reply unavailable",null,System.Net.HttpStatusCode.Forbidden);

            var rows=Db.Rows(c,tx,"""
                SELECT m.body AS prompt,r.id,r.seq,r.body
                FROM executions e
                JOIN agents a ON a.id=e.agent_id AND a.state='active'
                JOIN principals p ON p.id=a.id AND p.kind='agent' AND p.state='active'
                JOIN messages m ON e.trigger='message:'||m.id AND m.sender_id=$me
                JOIN conversations c ON c.id=m.conversation_id AND c.organization_id=a.home_org_id
                JOIN participants u ON u.conversation_id=c.id AND u.principal_id=$me
                JOIN participants v ON v.conversation_id=c.id AND v.principal_id=a.id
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
                """,("$me",actor.PrincipalId),("$msg",target.Message),("$chat",policy.Conversation),
                ("$org",policy.Organization),("$pin",_pin),("$exec",target.Execution),("$agent",policy.Agent));
            RequirePolicy();
            if(rows.Count==0) return null;
            if(rows is not [var row]) throw new InvalidDataException();
            return new FinalReceipt(target,(string)row["id"]!,(long)row["seq"]!,
                FinalReceipt.Hash((string)row["prompt"]!),FinalReceipt.Hash((string)row["body"]!));
        }),token);
}
