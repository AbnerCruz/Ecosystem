using Institution.Core.Storage;
using Institution.Server;
using Mai.Client;
using Mai.Context;
using System.Text.Json.Nodes;

internal sealed partial class Fixture
{
    internal async Task RosterPages(Func<ManagementFactory,Action,Action,Task> journey)
    {
        PrepareBoard(); AuthorizeBoard();
        ManagementGrant("missions.assign");
        string Add(string op,JsonObject args)=>db.Execute(owner,op,args)!["id"]!.ToString();
        void Role(string id,string role)=>Add("memberships.add",new(){["principal_id"]=id,["organization_id"]=boardOrg,["role"]=role});
        string Member(string name,string role,bool participate=false)
        {
            var id=Add("principals.create_human",new(){["name"]=name});
            Role(id,role);
            if(participate) db.Execute(owner,"conversations.add_participant",new(){["conversation_id"]=orgRoom,["principal_id"]=id});
            return id;
        }
        InstallDirectoryBench();
        // Bulk synthetic history. Only the four real conversation participants
        // are assignment candidates. No grants are fabricated for the bulk rows.
        db.Db.Write((c,tx)=>Db.Exec(c,tx,"""
            WITH RECURSIVE n(i) AS (VALUES(1) UNION ALL SELECT i+1 FROM n WHERE i<1099)
            INSERT INTO principals(id,kind,name,created_at,updated_at)
                SELECT printf('hum_sample%04d',i),'human',printf('Apoio %04d',i),'2026','2026' FROM n;
            INSERT INTO memberships(id,principal_id,organization_id,role,created_by,created_at)
                SELECT 'mem_'||id,id,$o,'Acervo',$me,'2026' FROM principals WHERE id GLOB 'hum_sample*';
            WITH RECURSIVE n(i) AS (VALUES(1) UNION ALL SELECT i+1 FROM n WHERE i<1234)
            INSERT INTO missions(id,title,organization_id,priority,created_by,created_at,updated_at)
                SELECT printf('msn_sample%04d',i),printf('Histórico %04d',i),$o,0,$me,'2026','2026' FROM n;
            UPDATE missions SET state='waiting_dependency' WHERE id='msn_sample0001';
            INSERT INTO mission_deps(mission_id,depends_on) VALUES('msn_sample0001','msn_sample1234');
            """,("$o",boardOrg),("$me",me.PrincipalId)));
        db.Db.Read(c=>{
            foreach(var sql in new[]{ContextQuery.PeopleSql,ContextQuery.WorkSql})
            {
                var rows=Db.Rows(c,null,"EXPLAIN QUERY PLAN "+sql,("$o",boardOrg),("$after","hum_sample0100"),
                    ("$now","2026"),("$n",101),("$created","2026"),("$rank",0));
                var plan=string.Join(" | ",rows.Select(r=>r["detail"]));
                Console.WriteLine(plan);
                Check(plan.Contains("SEARCH") && plan.Contains("_seek") && plan.Contains(sql==ContextQuery.PeopleSql?"principal_id>?":"(mai_rank,created_at,id)>"),"index in use");
            }
            return 0;
        });
        Member("Clara","Produção",true);
        var last=Member("Zélia","Edição",true);
        Add("missions.create",new(){["organization_id"]=boardOrg,["title"]="Conferir catálogo",["assignee_id"]=last});
        ManagementGrant("missions.create");
        var open=db.Execute(me,"missions.create",new(){["organization_id"]=boardOrg,["title"]="Diagramação",["priority"]=100,["description"]="Revisar legenda."})!["id"]!.ToString();
        var binding=Bound(me,"fixture");
        using var read=new CancellationTokenSource();
        using var write=new CancellationTokenSource();
        var (policy,auth)=TestReader(binding,read.Token);
        var reader=new ContextHttpProfile(policy.Policy,new(policy.Policy.Origin,"read"),binding.Issuer,Instance){DirectoryV2=true};
        var endpoint=ContextHttpHandler.Prepare(db,reader,policy,(_,_)=>Task.FromResult<IContextProof?>(auth))!;
        using var channel=new MemoryChannel(reader,auth.Bound.Viewer,read.Token,endpoint);
        var writer=reader with {Policy=new(reader.Policy.Origin,"lab-writer","lab-commands"),Target=new(reader.Policy.Origin,"human")};
        var proof=new ContextHttpHandler.CommandProof(writer,auth.Bound.Viewer,auth,()=>me,()=>auth.Bound,write.Token,true);
        var handle=ContextHttpHandler.PrepareCreation(db,new(reader,writer),policy,
            (_,_)=>Task.FromResult<ContextHttpHandler.CommandProof?>(proof))!;
        using var commands=new MemoryChannel(writer,auth.Bound.Viewer,write.Token,handle);
        var host=new ManagementHost(reader,channel,new(writer,commands,orgRoom,boardOrg,true));
        var session=ContextHttpSession.Prepare(reader,channel)!.Open(auth.Bound.Viewer,read.Token)!;
        var pages=new List<(bool Tasks,int Count,long Bytes)>();
        Action? interrupt=null;
        channel.ObservePage=page=>{
            var count=page.Data.Members.Length+page.Data.Missions.Length;
            Check(count<=100 && page.DirectoryV2!=null && channel.BodyLength<=ContextJson.MaxResponse,"page bound");
            var tasks=page.DirectoryV2!.Missions;
            pages.Add((tasks,count,channel.BodyLength));
            if(tasks && !page.Data.Complete && interrupt!=null) { var change=interrupt; interrupt=null; change(); }
        };
        var before=GC.GetTotalAllocatedBytes(true);
        var first=await session.ReadAsync(orgRoom,default);
        var allocated=GC.GetTotalAllocatedBytes(true)-before;
        Console.WriteLine($"members={first.Members.Length} missions={first.Missions.Length} pages={pages.Count} max rows={pages.Max(p=>p.Count)} max bytes={pages.Max(p=>p.Bytes)} total bytes={pages.Sum(p=>p.Bytes)} allocated bytes (process)={allocated} max handler allocated (same thread)={channel.MaxHandlerAllocated}");
        Check(first.Members.Length==1104 && first.Missions.Length==1238 && pages.Count==25 &&
            pages.Take(12).All(p=>!p.Tasks) && pages.Skip(12).All(p=>p.Tasks) &&
            first.Members[^1].Id==last && first.Members[1099].Name=="Clara" && first.Members[1100].Name=="Clara" &&
            first.Missions.First().Id==open && first.Missions.Single(m=>m.Id=="msn_sample0001").Dependencies.Single()=="msn_sample1234" &&
            first.Missions.Select(m=>m.Id).Distinct().Count()==1238,"no gaps or duplicate keys");
        var expected=db.Db.Read(c=>Db.Rows(c,null,"SELECT id FROM missions WHERE organization_id=$o ORDER BY priority DESC,created_at,id",("$o",boardOrg))
            .Select(r=>(string)r["id"]!).ToArray());
        Check(first.Missions.Select(m=>m.Id).SequenceEqual(expected),"exact indexed ordering");
        var details=await session.GuidanceAsync(orgRoom,open,default);
        Check(details.Missions.Single(m=>m.Id==open).Guidance?.Single().Author==me.PrincipalId,"author on separate page");
        string? added=null;
        interrupt=()=>added=Add("missions.create",new(){["title"]="Nova prioridade",["organization_id"]=boardOrg,["priority"]=100});
        try { await session.ReadAsync(orgRoom,default); throw new Exception("mixed revisions"); }
        catch(InvalidDataException) {}
        var fresh=await session.ReadAsync(orgRoom,default);
        Check(fresh.Missions.Length==1239 && fresh.Missions.Any(m=>m.Id==added) &&
            fresh.Missions.Where(m=>m.Id!=added).Select(m=>m.Id).SequenceEqual(expected),"resume without omissions");
        // Multiple roles still count as one principal.
        Role(last,"Curadoria");
        await journey(ManagementHost.Select(Instance,host)!,()=>Role(last,"Revisão"),()=>interrupt=RevokeBoard);
        Check(channel.LastStatus==403 && commands.DroppedKey==Guid.Empty && Queued==0 &&
            db.Execute(owner,"missions.get",new(){["id"]=open})!["assignee_id"]==null,"revoked between pages, no assignment");
    }
}
