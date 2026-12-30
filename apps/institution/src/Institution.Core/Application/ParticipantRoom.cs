using System.Text.Json.Nodes;
using Institution.Core.Storage;

namespace Institution.Core.Application;

public sealed partial class Platform
{
    // Proposed room-opening-v1 only. Not registered in ExecuteMessages or HTTP.
    // Organization, device binding and allowed contacts come from the authenticated
    // host. The callback must check the current subject/device and contact policy
    // in this transaction, including on replay. No ownership or worker binding.
    public string OpenParticipantRoomV1(Actor actor,string org,string device,Guid intent,string title,
        IReadOnlyList<string> selected,Action<Ctx,IReadOnlyList<string>> authorize)
    {
        ArgumentNullException.ThrowIfNull(authorize);
        var people=selected.Order(StringComparer.Ordinal).ToArray();
        if(actor is not {Kind:"human",IsOwner:false,ExecutionId:null} || intent==Guid.Empty ||
            string.IsNullOrWhiteSpace(device) || string.IsNullOrWhiteSpace(org) ||
            string.IsNullOrWhiteSpace(title) || title!=title.Trim() || title.Any(char.IsControl) ||
            people.Length==0 || people.Contains(actor.PrincipalId) || people.Any(string.IsNullOrWhiteSpace) ||
            people.Distinct().Count()!=people.Length) throw new UnauthorizedAccessException();
        var kind=people.Length==1?"direct":"group";
        var args=new JsonObject {["title"]=title,["kind"]=kind,["organization_id"]=org,
            ["participants"]=new JsonArray(people.Select(p=>(JsonNode?)p).ToArray())};
        var key="mai-room-v1:"+Ids.Sha256(J.S(new JsonArray(actor.PrincipalId,device,intent.ToString("N"))));
        var signature="mai-room-v1:"+Ids.Sha256(J.Canonical(args));
        void Check(Ctx x)
        {
            authorize(x,Array.AsReadOnly(people));
            var chain=Authz.Ancestors(x.C,x.Tx,org);
            if(chain.Count>=256 || chain.Any(o=>Db.Scalar(x.C,x.Tx,"SELECT state FROM organizations WHERE id=$o",("$o",o)) as string!="active"))
                throw new UnauthorizedAccessException();
            foreach(var id in people.Append(actor.PrincipalId))
                if(Db.Scalar(x.C,x.Tx,"""
                    SELECT 1 FROM principals p JOIN memberships b ON b.principal_id=p.id
                    WHERE p.id=$id AND p.state='active' AND p.is_owner=0 AND b.organization_id=$o
                      AND (b.valid_until IS NULL OR b.valid_until>$now)
                      AND (p.kind='human' OR EXISTS(SELECT 1 FROM agents a WHERE a.id=p.id AND a.home_org_id=$o AND a.state='active'))
                    LIMIT 1
                    """,("$id",id),("$o",org),("$now",x.Now))==null) throw new UnauthorizedAccessException();
            var prior=Db.Row(x.C,x.Tx,"SELECT command,result FROM idempotency WHERE principal_id=$p AND key=$k",
                ("$p",actor.PrincipalId),("$k",key));
            if(prior==null || prior["command"] as string!=signature) return;
            var room=J.Req(J.O((string)prior["result"]!),"id");
            var actual=Db.Rows(x.C,x.Tx,"""
                SELECT p.principal_id FROM participants p JOIN conversations c ON c.id=p.conversation_id
                WHERE c.id=$room AND c.created_by=$me AND c.organization_id=$org AND c.kind=$kind AND c.title=$title
                """,("$room",room),("$me",actor.PrincipalId),("$org",org),("$kind",kind),("$title",title));
            if(!actual.Select(r=>(string)r["principal_id"]!).ToHashSet().SetEquals(people.Append(actor.PrincipalId)))
                throw new UnauthorizedAccessException();
        }
        return ExecuteCore(actor,"conversations.create",args,key,null,contextual:(Check,signature,org))!["id"]!.ToString();
    }
}
