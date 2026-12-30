using System.Text.Json;
using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Storage;
using Mai.Client;

namespace Mai.Local;

internal sealed partial class LocalOrganization
{
    // The kernel permits delegated submission. In this surface only the actual
    // assignee may submit. A reviewer must see exactly that version and proof.
    private static string Proof(OrgMission m,string result,string evidence)=>
        Ids.Sha256(JsonSerializer.Serialize(new {m.Id,m.Person,m.Title,m.Acceptance,m.Dependencies,result,evidence}));

    // Bind every write to its server call, immutable artifact event and settled
    // result. No client-supplied ids, tool inputs or file contents enter the view.
    private string? ArtifactProof(Ctx x,string mission)
    {
        if(Platform.UncertainMissionEffect(x,mission)) return null;
        var calls=Db.Rows(x.C,x.Tx,"""
            SELECT e.id AS run,l.id AS log,i.key,b.id,b.sha256,b.version,t.seq
            FROM executions e JOIN exec_log l ON l.execution_id=e.id AND l.kind='tool_call'
            LEFT JOIN idempotency i ON i.key=json_extract(l.data,'$.key') AND i.principal_id=e.agent_id
              AND i.command='artifacts.create' AND json_extract(l.data,'$.tool')=i.command
              AND substr(i.key,1,length(e.id)+1)=e.id||':'
            LEFT JOIN artifacts b ON b.id=json_extract(i.result,'$.id') AND b.mission_id=e.mission_id
              AND b.owner_id=e.agent_id AND b.organization_id=$org AND b.classification='org'
              AND b.source='principal:'||e.agent_id||'/exec:'||e.id
              AND b.version=json_extract(i.result,'$.version') AND b.sha256=json_extract(i.result,'$.sha256')
            LEFT JOIN events t ON t.type='artifact.created' AND t.subject_id=b.id AND t.organization_id=$org
              AND t.actor_id=b.owner_id AND json_extract(t.payload,'$.mission_id')=$m
              AND json_extract(t.payload,'$.sha256')=b.sha256 AND json_extract(t.payload,'$.version')=b.version
              AND EXISTS(SELECT 1 FROM exec_log r WHERE r.execution_id=e.id AND r.id>l.id AND r.kind='tool_result'
                AND json_extract(r.data,'$.tool')='artifacts.create' AND json_extract(r.data,'$.status')='ok'
                AND json_extract(r.data,'$.output.id')=b.id AND json_extract(r.data,'$.output.sha256')=b.sha256)
            WHERE e.mission_id=$m ORDER BY l.id
            """,("$org",organization),("$m",mission));
        if(calls.Count==0 || calls.Any(r=>r["seq"]==null) || calls.Select(r=>r["id"]).Distinct().Count()!=calls.Count)
            return null;
        var total=Db.Scalar(x.C,x.Tx,"""
            SELECT COUNT(*) FROM executions e JOIN artifacts b ON b.source='principal:'||e.agent_id||'/exec:'||e.id
            WHERE e.mission_id=$m
            """,("$m",mission));
        return (long)total! == calls.Count ? Ids.Sha256(JsonSerializer.Serialize(calls)) : null;
    }

    // Partial files remain with the original mission. They never become a
    // human submission merely because responsibility changed.
    private bool RejectedDispatch(Ctx x,OrgMission m,bool recovered,string? proof=null)
    {
        if(recovered) proof=ArtifactProof(x,m.Id);
        if(Platform.UncertainMissionEffect(x,m.Id)) return false;
        var rejected=Db.Scalar(x.C,x.Tx,"""
            SELECT f.seq FROM missions m JOIN events f ON f.subject_id=m.id AND f.type='mission.failed'
              AND f.organization_id=m.organization_id
            JOIN executions e ON e.id=json_extract(f.payload,'$.execution_id') AND e.mission_id=m.id
            WHERE m.id=$id AND m.organization_id=$org AND m.requires_human_acceptance=1 AND m.requires_evidence=1
              AND ($recovered OR (m.assignee_id=e.agent_id AND m.result=e.error AND m.evidence='[]' AND
                EXISTS(SELECT 1 FROM agents a JOIN participants p ON p.principal_id=a.id
                    WHERE a.id=e.agent_id AND a.home_org_id=m.organization_id AND p.conversation_id=$room) AND
                NOT EXISTS(SELECT 1 FROM events t WHERE t.subject_id=m.id AND t.type='mission.assigned' AND t.seq>f.seq)))
              AND NOT EXISTS(SELECT 1 FROM executions r WHERE r.mission_id=m.id AND
                (r.state!='failed' OR ($plain AND r.step!=0) OR r.error IS NULL OR r.error NOT GLOB 'provider_rejected_request:*'
                 OR r.result IS NOT NULL OR json_extract(r.checkpoint,'$.pending') IS NOT NULL
                 OR EXISTS(SELECT 1 FROM approvals v WHERE v.execution_id=r.id)
                 OR $plain AND EXISTS(SELECT 1 FROM artifacts b WHERE b.source='principal:'||r.agent_id||'/exec:'||r.id)
                 OR EXISTS(SELECT 1 FROM tool_invocations i WHERE i.execution_id=r.id)
                 OR EXISTS(SELECT 1 FROM reservations h WHERE h.execution_id=r.id AND h.state='held')
                 OR $plain AND EXISTS(SELECT 1 FROM exec_log l WHERE l.execution_id=r.id AND l.kind='model_reply')))
              AND NOT EXISTS(SELECT 1 FROM events t WHERE t.subject_id=m.id AND t.type='mission.review' AND t.seq<f.seq)
            ORDER BY f.seq DESC LIMIT 1
            """,("$id",m.Id),("$org",organization),("$recovered",recovered),("$plain",proof==null),("$room",room));
        if(rejected==null || !recovered) return rejected!=null;
        return Db.Scalar(x.C,x.Tx,"""
            SELECT 1 FROM events h JOIN events a ON a.seq=json_extract(h.payload,'$.transition')
            WHERE h.type='mai.mission.recovered' AND h.subject_id=$id AND h.organization_id=$org
              AND h.actor_id=$person AND json_extract(h.payload,'$.room')=$room
              AND json_extract(h.payload,'$.artifacts') IS $proof
              AND a.type='mission.assigned' AND a.subject_id=h.subject_id AND a.organization_id=h.organization_id
              AND a.actor_id=h.actor_id AND json_extract(a.payload,'$.assignee_id')=h.actor_id AND a.seq>$failed
              AND NOT EXISTS(SELECT 1 FROM events t WHERE t.subject_id=$id AND t.type='mission.assigned' AND t.seq>a.seq)
              AND NOT EXISTS(SELECT 1 FROM events q JOIN executions r ON r.id=q.subject_id
                  WHERE q.type='execution.queued' AND r.mission_id=$id AND q.seq>a.seq)
            """,("$id",m.Id),("$org",organization),("$person",m.Person),("$room",room),("$failed",rejected),("$proof",proof))!=null;
    }

    private OrgDelivery[] Deliveries(Ctx x,OrgView data,string[] people,OrgOp[] actions)
    {
        if(!actions.Contains(OrgOp.Submit) && !actions.Contains(OrgOp.Accept)) return [];
        var list=new List<OrgDelivery>();
        foreach(var m in data.Missions)
        {
            bool author=m.Person==human.PrincipalId;
            if (m.Person==null || !people.Contains(m.Person) ||
                m.State is not ("ready" or "in_progress" or "review" or "done") ||
                !actions.Contains(author?OrgOp.Submit:OrgOp.Accept) ||
                m.Dependencies.Any(dep=>!data.Missions.Any(d=>d.Id==dep && d.State=="done"))) continue;
            var row=Db.Row(x.C,x.Tx,"""
                SELECT result,evidence,EXISTS(SELECT 1 FROM executions WHERE mission_id=$id) AS executed FROM missions WHERE id=$id AND organization_id=$o
                 AND requires_human_acceptance=1 AND requires_evidence=1
                """,("$id",m.Id),("$o",organization));
            if(row==null || row["executed"] is 1L && !RejectedDispatch(x,m,true)) continue;
            if(m.State=="ready")
            {
                if(author) list.Add(new(m.Id,"","","",false,0,[]));
                continue;
            }
            // Refuse unrelated submissions, changed bytes and incomplete history.
            if (row["result"] is not string result || row["evidence"] is not string proof ||
                JsonNode.Parse(proof) is not JsonArray {Count:>0} values) continue;
            var last=Db.Row(x.C,x.Tx,"""
                SELECT seq,actor_id,json_extract(payload,'$.format') AS format,json_extract(payload,'$.proof') AS proof,json_extract(payload,'$.revision') AS revision
                FROM events WHERE subject_id=$i AND organization_id=$o AND type='mai.mission.submitted'
                ORDER BY seq DESC LIMIT 1
                """,("$i",m.Id),("$o",organization));
            if(last==null) continue;
            var structured=last["format"] as string=="items-v1";
            var reference=structured?values.ToJsonString():values[0]?.ToString()??"";
            if(!structured && (values.Count!=1 || !MissingDelivery.Valid(result,reference))) continue;
            if(last["actor_id"] as string!=m.Person || last["proof"] as string!=Proof(m,result,reference) ||
                last["revision"] as long?!=m.Version-(m.State=="review"?0:1)) continue;
            string feedback="";
            OrgPick[]? picks=null;
            if(m.State is "in_progress" or "done")
            {
                if(m.State=="in_progress" && !author) continue;
                // Bind the decision to the immediately preceding native transition
                // and to the exact delivery, not to a free-standing feedback string.
                var decision=Db.Row(x.C,x.Tx,"""
                    SELECT t.actor_id,t.type,json_extract(t.payload,'$.note') AS note,
                        json_extract(d.payload,'$.picks') AS picks,json_extract(d.payload,'$.feedback') AS feedback
                    FROM events d JOIN events t ON t.seq=json_extract(d.payload,'$.transition')
                      AND t.subject_id=d.subject_id AND t.organization_id=d.organization_id AND t.actor_id=d.actor_id
                    WHERE d.subject_id=$id AND d.organization_id=$o AND d.type='mai.mission.reviewed'
                      AND t.type=$type AND d.seq>t.seq AND t.seq>$previous AND t.actor_id<>$author
                      AND json_extract(d.payload,'$.submission')=$previous
                      AND json_extract(d.payload,'$.proof')=$proof AND json_extract(d.payload,'$.revision')=$rev
                    ORDER BY d.seq DESC LIMIT 1
                    """,("$id",m.Id),("$o",organization),("$type","mission."+m.State),("$previous",last["seq"]),
                    ("$author",m.Person),("$proof",last["proof"]),("$rev",m.Version));
                if(decision==null || decision["feedback"] as string!=DecisionProof(decision["note"] as string??"",ReadPicks(decision["picks"]))) continue;
                feedback=decision["note"] as string??"";
                picks=ReadPicks(decision["picks"]);
                if(m.State=="in_progress" && !Creation.Printable(feedback,300)) continue;
            }
            // Acceptance calls Refresh on direct dependents. Do not allow
            // propagation outside this board or automatic execution by any agent.
            bool safe=m.State=="review" && !author && Db.Scalar(x.C,x.Tx,"""
                SELECT 1 FROM mission_deps d LEFT JOIN missions n ON n.id=d.mission_id
                LEFT JOIN principals p ON p.id=n.assignee_id
                WHERE d.depends_on=$id AND (n.organization_id IS NOT $org OR
                  (n.assignee_id IS NOT NULL AND p.kind IS NOT 'human') OR
                  EXISTS(SELECT 1 FROM executions e WHERE e.mission_id=n.id)) LIMIT 1
                """,("$id",m.Id),("$org",organization))==null;
            var (round,previous)=ReviewHistory(x,m,(long)last["seq"]!);
            OrgVariant[] options=structured?JsonSerializer.Deserialize<OrgVariant[]>(result)??[]:
                [new("Resultado",round,result,reference)];
            if(options.Length==0 || options[^1].Round!=round) continue;
            var first=options[0].Item;
            var latest=options.Last(v=>v.Item==first);
            list.Add(new(m.Id,latest.Result,latest.Evidence,feedback,safe,round,previous,options,picks));
        }
        return list.ToArray();
    }

    // Old submissions store a digest, not the prior result. Only display notes
    // paired with their native transition and that exact author's submission.
    private (long Round,OrgAdjustment[] Previous) ReviewHistory(Ctx x,OrgMission mission,long current)
    {
        var rows=Db.Rows(x.C,x.Tx,"""
            WITH sent AS (
                SELECT seq,payload,row_number() OVER (ORDER BY seq) AS round,
                    lead(seq) OVER (ORDER BY seq) AS next
                FROM events WHERE organization_id=$org AND subject_id=$id
                    AND type='mai.mission.submitted' AND actor_id=$author AND seq<=$current
            )
            SELECT s.round,json_extract(t.payload,'$.note') AS note,json_extract(d.payload,'$.picks') AS picks,json_extract(d.payload,'$.feedback') AS feedback
            FROM sent s LEFT JOIN events d ON d.organization_id=$org AND d.subject_id=$id
                AND d.type='mai.mission.reviewed' AND d.actor_id<>$author AND d.seq<s.next
                AND json_extract(d.payload,'$.submission')=s.seq
                AND json_extract(d.payload,'$.proof')=json_extract(s.payload,'$.proof')
                AND json_extract(d.payload,'$.revision')=json_extract(s.payload,'$.revision')+1
            LEFT JOIN events t ON t.seq=json_extract(d.payload,'$.transition')
                AND t.subject_id=$id AND t.organization_id=$org AND t.actor_id=d.actor_id
                AND t.type='mission.in_progress' AND t.seq>s.seq AND t.seq<d.seq
            ORDER BY s.seq DESC LIMIT 21
            """,("$org",organization),("$id",mission.Id),("$author",mission.Person),("$current",current));
        var previous=new List<OrgAdjustment>();
        foreach(var row in rows.Skip(1))
        {
            if(row["note"] is not string note || !Creation.Printable(note,300) ||
                row["feedback"] as string!=DecisionProof(note,ReadPicks(row["picks"]))) break;
            previous.Add(new((long)row["round"]!,note,ReadPicks(row["picks"])));
        }
        return ((long)rows[0]["round"]!,previous.ToArray());
    }

    private static string DecisionProof(string note,OrgPick[]? picks)=>
        Ids.Sha256(picks==null?note:JsonSerializer.Serialize(new {note,picks}));

    private static OrgPick[]? ReadPicks(object? json)=>json is string text?
        JsonSerializer.Deserialize<OrgPick[]>(text):null;

    // Only the assignee supplies new content. Rebuild the complete set from the
    // current snapshot so a correction cannot replace earlier options.
    private static JsonObject SubmitItems(OrgMission mission,OrgDelivery review,OrgChange op)
    {
        var items=op.Items??[new("Resultado",0,op.Name,op.Detail)];
        Check(items.Length is >0 and <=8 && items.All(i=>Creation.Printable(i.Item,48)) &&
            items.DistinctBy(i=>i.Item.Normalize(),StringComparer.OrdinalIgnoreCase).Count()==items.Length,
            "Use um nome diferente para cada item.");
        if(items.Any(i=>!MissingDelivery.Valid(i.Result,i.Evidence))) throw new MissingDelivery();
        var existing=review.Latest;
        Check(existing.Length==0 || existing.Select(v=>v.Item).SequenceEqual(items.Select(v=>v.Item)),
            "Confira os itens da entrega original.");
        var options=(review.Options??[]).ToList();
        for(int i=0;i<items.Length;i++)
        {
            var item=items[i] with {Round=review.Round+1,Upload=null};
            if(items[i].Upload is {} bytes)
                Check(CaptureFile.Hash(bytes)==item.Capture,"Escolha a imagem novamente.");
            else Check(item.Capture==null || existing.Length!=0 && item.Capture==existing[i].Capture,
                "Anexe a imagem deste item.");
            Check(existing.Length==0 || existing[i].Capture==null || item.Capture!=null,
                "Mantenha a captura ou escolha uma substituta.");
            if(existing.Length==0 || (existing[i] with {Round=item.Round})!=item) options.Add(item);
        }
        Check(options[^1].Round>review.Round,"Registre o ajuste feito antes de reenviar.");
        var result=JsonSerializer.Serialize(options);
        Check(result.Length<=50000,"O histórico atingiu o limite desta entrega. Reduza o texto da correção.");
        return new(){["id"]=mission.Id,["result"]=result,
            ["evidence"]=JsonSerializer.SerializeToNode(options.Select(v=>v.Evidence).Distinct().ToArray())};
    }

    private JsonObject ReviewArguments(OrgView data,OrgControls controls,OrgChange op)
    {
        var m=data.Missions.SingleOrDefault(m=>m.Id==op.Target) ?? throw new UnauthorizedAccessException();
        var review=controls.Deliveries.SingleOrDefault(d=>d.Mission==m.Id) ?? throw new UnauthorizedAccessException();
        if(op.Op==OrgOp.Submit)
        {
            if (m.Person!=human.PrincipalId || m.State is not ("ready" or "in_progress")) throw new UnauthorizedAccessException();
            return SubmitItems(m,review,op);
        }
        if(m.State!="review" || m.Person==human.PrincipalId) throw new UnauthorizedAccessException();
        var latest=review.Latest;
        if(op.Picks is {} picks)
        {
            Check(picks.Select(p=>p.Item).SequenceEqual(latest.Select(v=>v.Item)) &&
                picks.All(p=>(p.Comment=="" || Creation.Printable(p.Comment,200)) &&
                    (p.Round==0 && op.Op==OrgOp.Return ||
                    review.Options!.Any(v=>v.Item==p.Item && v.Round==p.Round))),
                "Escolha uma versão para cada item antes do aceite.");
        }
        else Check(review.Options!.Length==1,"Confira as versões de cada item.");
        var args=new JsonObject{["id"]=m.Id,["expected_version"]=m.Version};
        if(op.Op==OrgOp.Accept)
        {
            if(!review.SafeToAccept) throw new UnauthorizedAccessException();
            args["decision"]="accept";
        }
        else
        {
            Check(Creation.Printable(op.Detail,300),"Indique o que precisa mudar.");
            args["decision"]="reject";
            args["feedback"]=op.Detail;
        }
        return args;
    }

    private static void StoreCaptures(Ctx x,string id,OrgChange change)
    {
        foreach(var item in change.Items??[])
        {
            if(item.Upload is not {} upload) continue;
            var bytes=upload.ToArray();
            Check(CaptureFile.Hash(bytes)==item.Capture,"A captura mudou. Escolha novamente.");
            Db.Exec(x.C,x.Tx,"""
                CREATE TABLE IF NOT EXISTS mai_review_images(
                    mission TEXT NOT NULL, hash TEXT NOT NULL, bytes BLOB NOT NULL,
                    PRIMARY KEY(mission,hash))
                """);
            Db.Exec(x.C,x.Tx,"INSERT OR IGNORE INTO mai_review_images VALUES($id,$hash,$data)",
                ("$id",id),("$hash",item.Capture),("$data",bytes));
        }
    }

    public Task<byte[]> CaptureAsync(MessagesBinding binding,string chat,string mission,string hash,CancellationToken ct)
        =>Task.Run(()=>domain.Db.Read(c=>{
            using var tx=c.BeginTransaction(deferred:true);
            var view=Snapshot(c,tx,binding,chat,ct);
            var delivery=view.Controls?.Deliveries.SingleOrDefault(d=>d.Mission==mission);
            if(delivery?.Options?.Any(v=>v.Capture==hash)!=true) throw new UnauthorizedAccessException();
            var bytes=Db.Scalar(c,tx,"SELECT bytes FROM mai_review_images WHERE mission=$id AND hash=$hash",
                ("$id",mission),("$hash",hash)) as byte[]??throw new InvalidDataException();
            if(CaptureFile.Hash(bytes)!=hash || !live()) throw new InvalidDataException();
            ct.ThrowIfCancellationRequested();
            return bytes;
        }),ct);
}
