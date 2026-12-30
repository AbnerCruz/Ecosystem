using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Storage;
using Mai.Context;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using System.Text.Json;

namespace Institution.Server;

// Inactive v2. Requires the proposed revision/index schema. Never fall back to
// the full snapshot or use cursor contents as a viewer, organization or grant.
internal sealed partial class ContextQuery
{
    internal const string PeopleSql="""
        SELECT b.principal_id AS id,p.name,group_concat(b.role,' · ' ORDER BY b.role) AS role
        FROM memberships b INDEXED BY mai_member_seek
        CROSS JOIN principals p ON p.id=b.principal_id AND p.state='active'
        WHERE b.organization_id=$o AND b.principal_id>$after AND (b.valid_until IS NULL OR b.valid_until>$now)
          AND (p.kind='human' OR EXISTS (SELECT 1 FROM agents a WHERE a.id=p.id AND a.home_org_id=$o))
        GROUP BY b.principal_id ORDER BY b.principal_id LIMIT $n
        """;
    internal const string WorkSql="""
        SELECT m.id,m.title,m.state,m.assignee_id,m.version,
          EXISTS(SELECT 1 FROM memberships b JOIN principals p ON p.id=b.principal_id AND p.state='active'
            WHERE b.organization_id=$o AND b.principal_id=m.assignee_id AND (b.valid_until IS NULL OR b.valid_until>$now)
            AND (p.kind='human' OR EXISTS (SELECT 1 FROM agents a WHERE a.id=p.id AND a.home_org_id=$o))) AS visible
        FROM missions m INDEXED BY mai_work_seek
        WHERE m.organization_id=$o AND (m.mai_rank,m.created_at,m.id)>($rank,$created,$after)
        ORDER BY m.mai_rank,m.created_at,m.id LIMIT $n
        """;

    internal byte[] Page(ContextRequest request,string cursor,IHeaderDictionary headers,CancellationToken ct)
    {
        var room=request.ConversationId;
        if(!Id(room) || authority is IAgentEvidenceV1) throw new UnauthorizedAccessException();
        var profile=headers[ContextJson.ProfileHeader].ToString();
        bool Flag(string header)=>headers[header].ToString()=="1";
        var candidates=Flag(ContextJson.CandidateHeader);
        var agents=Flag(ContextJson.AgentHeader);
        var compare=Flag(ContextJson.CompareHeader);
        var guidance=Flag(ContextJson.GuidanceHeader);
        var results=Flag(ContextJson.ResultHeader);
        if(!Flag(ContextJson.VersionHeader)) throw new InvalidDataException();
        string Scope(SqliteConnection c,SqliteTransaction tx,string org,string name)
        {
            var now=Ids.Ts(domain.Clock.Now);
            var revision=Db.Scalar(c,tx,"SELECT revision FROM mai_directory WHERE org=$o",("$o",org));
            var expiry=Db.Scalar(c,tx,"SELECT MIN(valid_until) FROM memberships WHERE organization_id=$o AND valid_until>$now",
                ("$o",org),("$now",now));
            var viewer=new Actor(Viewer.Participant,false,"human");
            bool Granted(string op)=>Direct(c,tx,viewer,op,org);
            var runs=Granted("executions.read");
            var lease=agents && runs ? Db.Scalar(c,tx,"""
                SELECT j.lease_until FROM jobs j INDEXED BY mai_live
                CROSS JOIN executions e ON e.id=json_extract(j.payload,'$.execution_id')
                CROSS JOIN missions m ON m.id=e.mission_id
                WHERE j.kind='run_step' AND j.state='leased' AND j.lease_owner IS NOT NULL
                    AND j.lease_until>$now AND m.organization_id=$o ORDER BY j.lease_until LIMIT 1
                """,("$now",now),("$o",org)) : null;
            return Ids.Sha256(JsonSerializer.Serialize(new {v=2,lease,bound.Session,bound.BindingRevision,Viewer,room,org,name,
                revision,expiry,profile,candidates,agents,compare,guidance,results,request.ResultMission,request.GuidanceMission,
                assign=Granted("missions.assign"),runs,tools=Granted("tools.list"),
                review=Granted("missions.review"),submit=Granted("missions.submit"),update=Granted("missions.update")}));
        }
        ct.ThrowIfCancellationRequested();
        RequireCurrent();
        string? stamp=null;
        var response=domain.Db.Read(c=>{
            using var tx=c.BeginTransaction(deferred:true);
            var (org,name)=Require(c,tx,room,Viewer);
            stamp=Scope(c,tx,org,name);
            // The seal binds position to the current authenticated session. All SQL
            // still scopes by the independently validated organization.
            string Seal(string position)=>Ids.Sha256(J.S(new System.Text.Json.Nodes.JsonArray(bound.Session,stamp,position)));
            var stage="p"; var start=0; var after="";
            if(cursor!="")
            {
                var fields=cursor.Split('.',4);
                if(fields.Length!=4 || fields[1] is not ("p" or "m") || !int.TryParse(fields[2],out start) || start<0 ||
                    fields[0]!=Seal(cursor[(fields[0].Length+1)..])) throw new InvalidDataException();
                stage=fields[1]; after=fields[3];
            }
            var tasks=stage=="m";
            var now=Ids.Ts(domain.Clock.Now);
            var size=DirectoryPageV2.Size;
            var args=new (string,object?)[]{("$o",org),("$now",now),("$after",after),("$n",size+1)};
            VisibleMember[] people=[];
            VisibleMission[] missions=[];
            bool more;
            if(!tasks)
            {
                var rows=Db.Rows(c,tx,PeopleSql,args);
                more=rows.Count>size;
                people=rows.Take(size).Select(r=>new VisibleMember((string)r["id"]!,(string)r["name"]!,(string)r["role"]!)).ToArray();
                if(people.Length==0) throw new InvalidDataException();
            }
            else
            {
                var anchor=after=="" ? null : Db.Row(c,tx,"SELECT -priority AS rank,created_at FROM missions WHERE organization_id=$o AND id=$id",
                    ("$o",org),("$id",after)) ?? throw new InvalidDataException();
                var rows=Db.Rows(c,tx,WorkSql,[..args,("$rank",anchor?["rank"]??long.MinValue),("$created",anchor?["created_at"]??"")]);
                more=rows.Count>size;
                var ids=JsonSerializer.Serialize(rows.Take(size).Select(r=>r["id"]));
                var deps=Db.Rows(c,tx,"""
                    SELECT d.mission_id,d.depends_on,p.organization_id FROM mission_deps d
                    LEFT JOIN missions p ON p.id=d.depends_on
                    WHERE d.mission_id IN (SELECT value FROM json_each($ids)) ORDER BY d.mission_id,d.depends_on
                    """,("$ids",ids));
                if(deps.Any(d=>d["organization_id"] as string!=org)) throw new InvalidDataException();
                var links=deps.ToLookup(r=>(string)r["mission_id"]!,r=>(string)r["depends_on"]!);
                missions=rows.Take(size).Select(r=>{
                    var id=(string)r["id"]!;
                    var who=r["assignee_id"] as string;
                    bool hidden=who!=null && r["visible"] is not 1L;
                    return new VisibleMission(id,(string)r["title"]!,(string)r["state"]!,hidden?null:who,hidden,
                        links[id].ToArray()){Version=(long)r["version"]!};
                }).ToArray();
            }
            var work=new ConversationWork(Viewer,room,org,name,false,people,missions){AssembledRoster=true};
            var page=Enrich(c,tx,work,candidates,agents,compare,guidance,request.GuidanceMission,results,request.ResultMission,profile);
            int length=tasks?missions.Length:people.Length;
            while(true)
            {
                ct.ThrowIfCancellationRequested();
                string? next=null;
                if(more || !tasks)
                {
                    var position=more ? $"{stage}.{checked(start+length)}.{(tasks?missions[length-1].Id:people[length-1].Id)}" : "m.0.";
                    next=Seal(position)+"."+position;
                }
                var data=page with {Complete=next==null,Members=page.Members.Take(length).ToArray(),Missions=page.Missions.Take(length).ToArray()};
                var bytes=JsonSerializer.SerializeToUtf8Bytes(new ContextResult(data){DirectoryV2=new(stamp,tasks,start,next)},ContextJson.Strict.ContextResult);
                if(bytes.Length<=ContextJson.MaxResponse) return bytes;
                if(length<=1) throw new InvalidDataException();
                length/=2; more=true;
            }
        });
        RequireCurrent();
        domain.Db.Read(c=>{
            using var tx=c.BeginTransaction(deferred:true);
            var (org,name)=Require(c,tx,room,Viewer);
            if(Scope(c,tx,org,name)!=stamp) throw new InvalidDataException();
            return 0;
        });
        RequireCurrent();
        ct.ThrowIfCancellationRequested();
        return response;
    }
}
