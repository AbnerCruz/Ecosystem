using System.Text.Json;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Storage;
using Mai.Client;

namespace Mai.Local;

// Local host adapter, compiled only into the disposable host. No connection
// string, service credentials, provider or storage engine in the mobile client.
// One SQLite writer serializes claims, revocations, state, journal and events.
internal sealed class LocalQueue(Platform host,Actor actor,MessageWorkerProfile profile,
    Func<MessagesBinding,bool> current) : IQueueControl
{
    private readonly string pin=Ids.Sha256(JsonSerializer.Serialize(profile));
    private const string Paused="mai.manual-pause";

    private QueueOffer? Current(Ctx x,QueueTarget t)
    {
        if (!current(t.Binding) || actor.IsOwner || actor.Kind!="human" ||
            profile.Expires<=host.Clock.Now || profile.Participant!=actor.PrincipalId ||
            t.Binding.PrincipalId!=actor.PrincipalId || t.Room!=profile.Conversation ||
            t.Agent!=profile.Agent) return null;
        Authz.EnsureActive(x.C,x.Tx,actor);
        bool Granted(string action)
        {
            return Db.Rows(x.C,x.Tx,"""
                SELECT id FROM grants WHERE subject_id=$p AND action=$a AND scope=$s
                    AND revoked_at IS NULL AND requires_approval=0
                """,("$p",actor.PrincipalId),("$a",action),("$s","org:"+profile.Organization))
                .Any(g=>Authz.GrantValid(x.C,x.Tx,(string)g["id"]!,x.Now)) &&
                Authz.Require(x.C,x.Tx,host.Clock,actor,action,profile.Organization) is {RequiresApproval:false};
        }
        if (!Granted("executions.read") || !Granted("executions.pause") || !Granted("executions.resume")) return null;
        var row=Db.Rows(x.C,x.Tx,"""
            SELECT e.state,e.version FROM executions e JOIN messages m ON e.trigger='message:'||m.id
            JOIN agents a ON a.id=e.agent_id JOIN conversations c ON m.conversation_id=c.id
            JOIN participants u ON u.conversation_id=c.id AND u.principal_id=m.sender_id
            JOIN participants v ON v.conversation_id=c.id AND v.principal_id=e.agent_id
            JOIN jobs j ON json_extract(j.payload,'$.execution_id')=e.id
            WHERE e.id=$exec AND e.agent_id=$agent AND e.mission_id IS NULL
              AND c.id=$chat AND c.organization_id=$org AND a.home_org_id=$org
              AND m.sender_id=$me AND m.id=$msg
              AND json_extract(e.checkpoint,'$.input.worker_pin')=$pin
              AND json_extract(e.checkpoint,'$.input.conversation_id')=c.id
              AND json_extract(e.checkpoint,'$.input.message_id')=m.id
              AND e.step=0 AND j.attempts=0 AND j.fence=0 AND j.lease_owner IS NULL AND j.lease_until IS NULL
              AND ((e.state='queued' AND j.state='queued' AND e.wait_reason IS NULL)
                  OR (e.state='paused' AND j.state='mai-paused' AND e.wait_reason=$reason))
            """,("$exec",t.Execution),("$agent",t.Agent),("$chat",t.Room),("$org",profile.Organization),
            ("$me",actor.PrincipalId),("$msg",t.Message),("$pin",pin),("$reason",Paused)).SingleOrDefault();
        return row==null ? null : new(t,(string)row["state"]!,Convert.ToInt64(row["version"]),pin,
            row["state"] is "paused" && host.Options.AllowOwnMessageCancellation && Granted("executions.cancel"));
    }

    public Task<QueueOffer?> InspectAsync(QueueTarget target,CancellationToken token)=>Task.Run(()=>
        host.Db.Read(c=>Current(new Ctx(host,actor,c,null),target)),token);

    public Task ChangeAsync(QueueOffer offer,CancellationToken token,bool cancel=false)=>Task.Run(()=>host.Db.Write((c,tx)=>{
        token.ThrowIfCancellationRequested();
        var x=new Ctx(host,actor,c,tx);
        if (Current(x,offer.Target)!=offer || cancel && !offer.CanCancelPaused) throw new InvalidOperationException();
        var pause=offer.State=="queued";
        var id=offer.Target.Execution;
        // Never use 'waiting': updating a provider can wake those jobs automatically.
        // Neither run_at nor a retry, approval, hold, lease or model budget is touched.
        if (Db.Exec(c,tx,"""
            UPDATE jobs SET state=$next, updated_at=$now WHERE json_extract(payload,'$.execution_id')=$id
                AND state=$prior AND lease_owner IS NULL AND attempts=0 AND fence=0
            """,("$next",cancel?"cancelled":pause?"mai-paused":"queued"),("$now",x.Now),("$id",id),("$prior",pause?"queued":"mai-paused"))!=1 ||
            Db.Exec(c,tx,"""
            UPDATE executions SET state=$next,wait_reason=$reason,updated_at=$now,version=version+1
                WHERE id=$id AND state=$prior AND version=$v
            """,("$next",cancel?"cancelled":pause?"paused":"queued"),("$reason",pause?Paused:null),("$now",x.Now),
            ("$id",id),("$prior",offer.State),("$v",offer.Revision))!=1)
            throw new InvalidOperationException();
        string action=cancel?"cancelled":pause?"paused":"resumed";
        Db.Exec(c,tx,"INSERT INTO exec_log(execution_id,kind,data,at) VALUES($id,$a,'{}',$n)",
            ("$id",id),("$a",action),("$n",x.Now));
        x.Event("execution."+action,id,profile.Organization,new System.Text.Json.Nodes.JsonObject{["revision"]=offer.Revision+1});
        if (!current(offer.Target.Binding) || profile.Expires<=host.Clock.Now) throw new UnauthorizedAccessException();
        token.ThrowIfCancellationRequested();
        return true;
    }),token);
}
