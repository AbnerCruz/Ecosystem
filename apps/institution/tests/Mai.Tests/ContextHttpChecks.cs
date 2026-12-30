using System.Net;
using System.Text.Json;
using Institution.Server;
using Institution.Core.Storage;
using Mai.Client;
using Mai.Context;
using Microsoft.AspNetCore.Http;

internal sealed partial class Fixture
{
    // Only the HTTP boundary is bridged in memory. No listener, DNS, IAM or token.
    private sealed class MemoryChannel(ContextHttpProfile profile, ContextPerson person, CancellationToken ended,
        RequestDelegate handle) : ManagementChannel
    {
        internal override ContextHttpProfile Profile => profile;
        internal override ContextPerson Viewer => person;
        internal override CancellationToken Ended => ended;
        internal int Requests, ProfileRequests;
        internal string? LastRoom;
        internal int LastStatus;
        internal long BodyLength, MaxHandlerAllocated;
        internal bool DropReceipt;
        internal Guid DroppedKey;
        internal Action<ContextResult>? ObservePage;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests++;
            var target = request.RequestUri!;
            Check(target == Profile.Target && request.Headers.Authorization == null &&
                request.Headers.CacheControl?.NoStore == true, "only the dedicated channel is used");
            var input = await request.Content!.ReadAsByteArrayAsync(ct);
            using var body = JsonDocument.Parse(input);
            LastRoom = body.RootElement.EnumerateObject().Count() == 1
                ? body.RootElement.GetProperty("conversation_id").GetString() : null;
            var ctx = new DefaultHttpContext { RequestAborted = ct };
            ctx.Request.Scheme = target.Scheme;
            ctx.Request.Host = new HostString(target.Authority);
            ctx.Request.Path = target.AbsolutePath;
            ctx.Request.QueryString = new QueryString(target.Query);
            ctx.Request.Method = request.Method.Method;
            ctx.Request.ContentType = request.Content.Headers.ContentType!.ToString();
            ctx.Request.ContentLength = input.Length;
            if (request.Headers.TryGetValues(ContextJson.ResultHeader,out var results))
                ctx.Request.Headers[ContextJson.ResultHeader]=results.Single();
            if (request.Headers.TryGetValues(ContextJson.GuidanceHeader,out var guidance))
                ctx.Request.Headers[ContextJson.GuidanceHeader]=guidance.Single();
            if (request.Headers.TryGetValues(ContextJson.CompareHeader, out var comparison))
                ctx.Request.Headers[ContextJson.CompareHeader] = comparison.Single();
            if(request.Headers.TryGetValues(ContextJson.ProfileHeader,out var profileIds))
                { ProfileRequests++; ctx.Request.Headers[ContextJson.ProfileHeader]=profileIds.Single(); }
            if (request.Headers.TryGetValues(ContextJson.AgentHeader, out var agents))
                ctx.Request.Headers[ContextJson.AgentHeader] = agents.Single();
            if (request.Headers.TryGetValues(ContextJson.VersionHeader, out var versions))
                ctx.Request.Headers[ContextJson.VersionHeader] = versions.Single();
            if (request.Headers.TryGetValues(ContextJson.CandidateHeader, out var candidates))
                ctx.Request.Headers[ContextJson.CandidateHeader] = candidates.Single();
            if (request.Headers.TryGetValues("Idempotency-Key", out var keys))
                ctx.Request.Headers["Idempotency-Key"] = keys.Single();
            using var source = new MemoryStream(input);
            using var result = new MemoryStream();
            ctx.Request.Body = source;
            ctx.Response.Body = result;
            var thread=Environment.CurrentManagedThreadId;
            var bytesBefore=GC.GetAllocatedBytesForCurrentThread();
            await handle(ctx);
            if(ObservePage!=null && thread==Environment.CurrentManagedThreadId)
                MaxHandlerAllocated=Math.Max(MaxHandlerAllocated,GC.GetAllocatedBytesForCurrentThread()-bytesBefore);
            LastStatus = ctx.Response.StatusCode;
            BodyLength = result.Length;
            if(ObservePage!=null && LastStatus==200) ObservePage(JsonSerializer.Deserialize(result.ToArray(),ContextJson.Strict.ContextResult)!);
            if(request.Headers.Contains(ContextJson.ProfileHeader))
            {
                var payload=System.Text.Encoding.UTF8.GetString(result.ToArray());
                Check(!payload.Contains("private_") && !payload.Contains("missions.get") && !payload.Contains("Externo"),"redacted response");
            }
            if (DropReceipt && LastStatus == 200 && ctx.Request.Headers.ContainsKey("Idempotency-Key"))
            {
                DroppedKey=Guid.Parse(ctx.Request.Headers["Idempotency-Key"].ToString());
                DropReceipt = false;
                throw new HttpRequestException("receipt lost");
            }
            var reply = new HttpResponseMessage((HttpStatusCode)LastStatus)
                { RequestMessage = request, Content = new ByteArrayContent(result.ToArray()) };
            reply.Headers.Add("Cache-Control", ctx.Response.Headers.CacheControl.ToString());
            if (ctx.Response.ContentType != null) reply.Content.Headers.Add("Content-Type", ctx.Response.ContentType);
            return reply;
        }
    }

    private sealed record InactiveAccess(ContextHttpProfile Profile, ContextPerson Viewer,
        CancellationToken Ended) : IManagementAccess
    {
        public ValueTask<System.Net.Http.Headers.AuthenticationHeaderValue?> CurrentHeaderAsync(CancellationToken ct)
            => ValueTask.FromResult<System.Net.Http.Headers.AuthenticationHeaderValue?>(null);
    }

    internal async Task CheckContextHttp()
    {
        PrepareBoard();
        AuthorizeBoard();
        var binding = Bound(me, "fixture");
        var viewer = new ContextPerson(binding.Issuer, binding.Subject, Instance, me.PrincipalId);
        var policy = new ContextPolicy(new Uri("https://fixture.invalid/"), "lab-reader", "lab-consultation");
        var target = new ContextHttpProfile(policy, new Uri(policy.Origin, "fixture"), binding.Issuer, Instance);
        var config = new ContextProfile(policy, binding.Issuer, Instance, binding.ClientId, binding.Audience);
        using var management = new CancellationTokenSource();
        using var chatSession = new CancellationTokenSource();
        var auth = new TestAuthority(new ConfirmedContext(policy, viewer, "fixture", 1,
            db.Clock.Now.AddMinutes(5)), management.Token);
        var available = true;
        Task<IContextProof?> Resolve(HttpContext _, CancellationToken ct) =>
            Task.FromResult<IContextProof?>(available ? auth : null);
        Check(ContextHttpHandler.Prepare(db, null, config, Resolve) == null &&
            ContextHttpHandler.Prepare(db, target, config, null) == null, "no implicit listener or authority");
        var handler = ContextHttpHandler.Prepare(db, target, config, Resolve)!;
        using var channel = new MemoryChannel(target, viewer, management.Token, handler);
        Check(ContextHttpSession.Prepare(null, channel) == null &&
            ContextHttpSession.Prepare(target, null) == null, "no implicit client");
        using (var inactive = new DirectManagementChannel(new InactiveAccess(target, viewer, management.Token)))
        {
            var closed = ContextHttpSession.Prepare(target, inactive)!.Bind(binding, chatSession.Token)!;
            try { await closed.ReadAsync(binding, orgRoom, default); throw new InvalidOperationException("no credential"); }
            catch (UnauthorizedAccessException) { }
        }
        var factory = ContextHttpSession.Prepare(target, channel)!;
        var view = factory.Bind(binding, chatSession.Token)!;
        Check(channel.Requests == 0, "binding is offline");
        var result = await view.ReadAsync(binding, orgRoom, default);
        Check(channel.Requests == 1 && channel.LastRoom == orgRoom && channel.LastStatus == 200 &&
            result.Missions.Length == 2 && result.Controls == null &&
            result.Missions.Single(m => m.State == "waiting_dependency").Dependencies.SequenceEqual([firstMission]),
            "HTTP JSON round trip over the real domain");
        available = false;
        try { await view.ReadAsync(binding, orgRoom, default); throw new InvalidOperationException("expected withdrawal"); }
        catch (UnauthorizedAccessException) { }
        Check(channel.Requests == 2 && channel.LastStatus == 401 && channel.BodyLength == 0 &&
            !chatSession.IsCancellationRequested, "withdrawal: no data, fallback or chat logout");
        management.Cancel();
        Check(!view.Supports(binding, orgRoom), "management ended");
        Console.WriteLine("PASS context-http: inactive, no credential -> no send, room-only POST, scoped JSON, 401 empty, independent chat");
    }

    internal async Task CheckHttpCreation()
    {
        PrepareBoard();
        AuthorizeBoard();
        var binding = Bound(me, "fixture");
        using var read = new CancellationTokenSource();
        using var write = new CancellationTokenSource();
        using var chat = new CancellationTokenSource();
        var (config, auth) = TestReader(binding, read.Token);
        var viewer = auth.Bound.Viewer;
        var origin = config.Policy.Origin;
        var reader = new ContextHttpProfile(config.Policy, new(origin, "read"), binding.Issuer, Instance);
        var writer = new ContextHttpProfile(new(origin, "lab-write", "lab-open"), new(origin, "open"), binding.Issuer, Instance);
        var port = new CreationPort(reader, writer);
        var proof = new ContextHttpHandler.CommandProof(writer, viewer, auth, ()=>me, ()=>auth.Bound, write.Token);
        int calls = 0;
        bool delayed = false;
        async Task<ContextHttpHandler.CommandProof?> Admit(HttpContext _, CancellationToken ct)
        {
            calls++;
            if (delayed) await Task.Delay(Timeout.Infinite, ct);
            return proof;
        }
        Check(ContextHttpHandler.PrepareCreation(db, new(reader, reader), config, Admit) == null &&
            ContextHttpHandler.PrepareCreation(db, new(reader, writer with {Policy=writer.Policy with {Audience=binding.Audience}}),
                config, Admit) == null, "no reader or Messages as writer");
        using var reads = new MemoryChannel(reader, viewer, read.Token,
            ContextHttpHandler.Prepare(db, reader, config, (_,_)=>Task.FromResult<IContextProof?>(auth))!);
        using var writes = new MemoryChannel(writer, viewer, write.Token,
            ContextHttpHandler.PrepareCreation(db, port, config, Admit)!);
        ContextAuthority Prepare(string room, string org) => ContextHttpSession.PrepareCreation(port, reads, writes, room, org)!;
        var authority = Prepare(orgRoom, boardOrg);
        var view = authority.Bind(binding, chat.Token)!;
        Check(authority.Bind(binding with {Subject="another"}, chat.Token) == null && writes.Requests == 0,
            "other account cannot bind");
        async Task<OrgView> Board() => await view.ReadAsync(binding, orgRoom, chat.Token);
        Check((await Board()).Proposal == null && writes.LastStatus == 403, "read only");
        IssueCreateGrant();
        delayed = true;
        var fallback = await Board();
        Check(fallback.Proposal == null && fallback.Missions.Length == 2 && !chat.IsCancellationRequested,
            "slow optional grant check preserves consultation");
        delayed = false;
        Check((await Board()).Proposal != null && reads.LastRoom == orgRoom, "live grant from chat");
        var commands = (IOpenMissionSession)authority.Open(viewer, chat.Token)!;
        var key = Guid.NewGuid();
        const string title = "Conferir créditos";
        Task<string> Send() => commands.CreateAsync(orgRoom, key, title, chat.Token);
        async Task Denied(Task<string> send)
        {
            try { await send; throw new Exception("unexpected receipt"); }
            catch (UnauthorizedAccessException) { Check(writes.LastStatus == 403 && writes.BodyLength == 0, "empty refusal"); }
        }
        var different = (IOpenMissionSession)Prepare(orgRoom, "other").Open(viewer, chat.Token)!;
        await Denied(different.CreateAsync(orgRoom, Guid.NewGuid(), title, chat.Token));
        proof = proof with { Viewer=viewer with { Subject="another" } };
        await Denied(Send());
        proof = proof with { Viewer=viewer };
        writes.DropReceipt = true;
        try { await Send(); throw new Exception("expected loss"); } catch (HttpRequestException) { }
        var created = (await Board()).Missions.Single(m=>m.Title == title);
        Check(await Send() == created.Id && Queued == 0, "recovered original ID");
        WithdrawCreation();
        await Denied(Send());
        var board = await Board();
        Check(board.Proposal == null && board.Missions.Length == 3 && Queued == 0 &&
            calls == writes.Requests && !chat.IsCancellationRequested, "fresh authority, no duplicate, read retained");
        Console.WriteLine($"PASS HTTP creation: {calls} authorizations, isolated account/org, probe timeout preserved read, dropped receipt, same ID, revoked retry, read preserved, zero jobs");
    }

    internal async Task CheckHost(Func<ManagementFactory, Action, Action, Task> journey)
    {
        PrepareBoard();
        AuthorizeBoard();
        IssueCreateGrant();
        var binding = Bound(me, "fixture");
        using var read = new CancellationTokenSource();
        using var write = new CancellationTokenSource();
        using var chat = new CancellationTokenSource();
        var (policy, auth) = TestReader(binding, read.Token);
        var viewer = auth.Bound.Viewer;
        var origin = policy.Policy.Origin;
        var reader = new ContextHttpProfile(policy.Policy, new(origin, "read"), binding.Issuer, Instance);
        var writer = new ContextHttpProfile(new(origin, "lab-write", "lab-open"), new(origin, "open"), binding.Issuer, Instance);
        var proof = new ContextHttpHandler.CommandProof(writer, viewer, auth, ()=>me, ()=>auth.Bound, write.Token);
        var profile = new ContextEndpoints.Profile(reader, policy, (_,_)=>Task.FromResult<IContextProof?>(auth),
            new(writer, (_,_)=>Task.FromResult<ContextHttpHandler.CommandProof?>(proof)));
        Check(ContextEndpoints.Compose(db, false, ContextEndpoints.Reviewed) is {Read:null,Create:null} &&
            ContextEndpoints.Compose(db, true, profile) is {Read:null,Create:null}, "inactive and Messages host");
        Check(ContextEndpoints.Compose(db, false, profile with {Missions=null}) is {Read:not null,Create:null} &&
            ContextEndpoints.Compose(db, false, profile with {Missions=profile.Missions! with {Writer=reader}})
                is {Read:not null,Create:null}, "missing or shared write configuration");
        var endpoints = ContextEndpoints.Compose(db, false, profile);
        using var reads = new MemoryChannel(reader, viewer, read.Token, endpoints.Read!);
        using var writes = new MemoryChannel(writer, viewer, write.Token, endpoints.Create!);
        var host = new ManagementHost(reader, reads, new(writer, writes, orgRoom, boardOrg));
        var select = ManagementHost.Select(Instance, host)!;
        Check(ManagementHost.Select(Instance, null)==null && ManagementHost.Select("other",host)==null &&
            select(binding with {Subject="other"}, chat.Token)==null &&
            select(binding with {Audience="other"}, chat.Token)==null &&
            reads.Requests==0 && writes.Requests==0, "offline selection and identity");
        var only = ManagementHost.Select(Instance, host with {Missions=null})!(binding,chat.Token)!;
        Check((await only.ReadAsync(binding,orgRoom,chat.Token)).Proposal==null && writes.Requests==0,
            "reader does not probe for commands");
        await journey(select, write.Cancel, read.Cancel);
        Check(writes.Requests>0 && Queued==0, "only a capacity check");
    }

    internal async Task CheckEvidenceScope()
    {
        PrepareBoard();
        DeliveryCase();
        await Respond(OrgOp.Submit,title:"Catálogo",detail:"Ficha da coleção",self:true);
        await Respond(OrgOp.Accept);
        var file=db.Execute(owner,"artifacts.create",new(){["name"]="Ficha de revisão",["content"]="Registro",
            ["organization_id"]=boardOrg})!["id"]!.ToString();
        var task=db.Execute(owner,"missions.create",new(){["title"]="Conferência",["organization_id"]=boardOrg,
            ["assignee_id"]=peer.PrincipalId,["requires_human_acceptance"]=true,["requires_evidence"]=true})!["id"]!.ToString();
        db.Execute(peer,"missions.submit",new(){["id"]=task,["result"]="Ficha conferida",["evidence"]=new System.Text.Json.Nodes.JsonArray(file)});
        const string note="Página de abertura";
        await Respond(OrgOp.Submit,"assigned",items:[new("Capa",0,"Revisão editorial",note)]);
        using var read=new CancellationTokenSource();
        var binding=Bound(me,"fixture");
        var (policy,auth)=TestReader(binding,read.Token);
        var reader=new ContextHttpProfile(policy.Policy,new(policy.Policy.Origin,"read"),binding.Issuer,Instance);
        var handle=ContextHttpHandler.Prepare(db,reader,policy,(_,_)=>Task.FromResult<IContextProof?>(auth))!;
        using var channel=new MemoryChannel(reader,auth.Bound.Viewer,read.Token,handle);
        var session=ContextHttpSession.Prepare(reader,channel)!.Open(auth.Bound.Viewer,read.Token)!;
        var visible=await session.ResultAsync(orgRoom,theirs,default);
        Check(visible.Missions.Single(m=>m.Id==theirs).Parts!.Single().Evidence==note &&
            !JsonSerializer.Serialize(visible).Contains(file),"only contextual evidence");
        ExpireMembership(true);
        try { await session.ResultAsync(orgRoom,theirs,default); throw new Exception("expired membership"); }
        catch(UnauthorizedAccessException) { Check(channel.LastStatus==403 && channel.BodyLength==0,"empty response"); }
        try { db.Execute(me,"missions.review",new(){["id"]=task,["decision"]="accept"}); throw new Exception("expired artifact access"); }
        catch(Institution.Core.DomainException e) when(e.Code=="invalid_evidence") {}
        Check(db.Execute(owner,"missions.get",new(){["id"]=task})!["state"]!.ToString()=="review" && Queued==0,"review preserved");
        ExpireMembership(false);
        db.Execute(me,"missions.review",new(){["id"]=task,["decision"]="accept"});
        await Respond(OrgOp.Accept,"assigned",self:true);
        var accepted=await session.ResultAsync(orgRoom,theirs,default);
        Check(accepted.Missions.Single(m=>m.Id==theirs).Parts!.Single() is {Accepted:true} part &&
            part.Evidence==note && Queued==0,"accepted evidence restored");
        Console.WriteLine("PASS SQLite HTTP evidence, membership expiry, empty 403, review held, restored receipt, zero jobs");
    }

    internal async Task CheckResultReview(Func<ManagementFactory,Action,Task> journey)
    {
        PrepareBoard();
        DeliveryCase();
        await Respond(OrgOp.Submit,title:"Catálogo",detail:"Arquivo de trabalho",self:true);
        await Respond(OrgOp.Accept);
        await Respond(OrgOp.Submit,"assigned",items:[new("Resultado",0,"Índice por autor","Catálogo · página 2"),new("Capa",0,"Título","Catálogo · página 1")]);
        var binding=Bound(me,"fixture");
        var writer=(IOrganizationActions)Board!;
        var before=await writer.ReadAsync(binding,orgRoom,default);
        var change=new OrgChange(Guid.NewGuid(),before.Controls!.Revision,OrgOp.Return,theirs,Detail:"Comparar por data",Picks:[new("Resultado",0,""),new("Capa",0,"")]);
        Task<OrgReceipt> Save(OrgChange action)=>writer.ApplyAsync(binding,orgRoom,action,default);
        var receipt=await Save(change);
        await Respond(OrgOp.Submit,"assigned",items:[new("Resultado",0,"Índice por data","Catálogo · página 4"),new("Capa",0,"Título e data","Catálogo · página 1")]);
        Check(await Save(change)==receipt,"replay has same receipt");
        try { await Save(change with {Key=Guid.NewGuid()}); throw new Exception("stale review"); }
        catch(OrgConflict) {}
        using var read=new CancellationTokenSource();
        var (policy,auth)=TestReader(binding,read.Token);
        var reader=new ContextHttpProfile(policy.Policy,new(policy.Policy.Origin,"read"),binding.Issuer,Instance);
        var handle=ContextHttpHandler.Prepare(db,reader,policy,(_,_)=>Task.FromResult<IContextProof?>(auth))!;
        using var channel=new MemoryChannel(reader,auth.Bound.Viewer,read.Token,handle);
        var grant=db.Db.Read(c=>(string)Db.Scalar(c,null,"SELECT id FROM grants WHERE subject_id=$p AND scope=$o AND action='missions.review'",
            ("$p",me.PrincipalId),("$o","org:"+boardOrg))!);
        void Withdraw()=>db.Execute(owner,"grants.revoke",new(){["id"]=grant});
        await journey(ManagementHost.Select(Instance,new(reader,channel))!,Withdraw);
        try { await Save(change); throw new Exception("revoked replay"); }
        catch(UnauthorizedAccessException) {}
        Check(Queued==0 && db.Db.Read(c=>(long)Db.Scalar(c,null,"SELECT count(*) FROM events WHERE type='mai.mission.reviewed' AND subject_id=$id",("$id",theirs))!)==2,
            "one return, one acceptance, no jobs");
    }

    internal async Task CheckGuidance(Func<ManagementFactory,Action,Action,Task> journey)
    {
        var path=Path.Combine(dir,"old.db");
        using(var c=new Microsoft.Data.Sqlite.SqliteConnection("Data Source="+path+";Pooling=False"))
        {
            c.Open();
            Migrations.Apply(c,path,2,null);
            Db.Exec(c,null,"INSERT INTO missions(id,title,description,created_by,created_at,updated_at,version) VALUES('old','Old','Original','a','t','t',4)");
            Migrations.Apply(c,path);
            Check(Db.Scalar(c,null,"SELECT content FROM mission_guidance WHERE mission_id='old' AND author_id IS NULL AND changed_at IS NULL") as string=="Original"
                && File.Exists(Migrations.PreMigrationBackupPath(path,2,3)),"v2 baseline without invented author");
        }
        PrepareBoard();
        AuthorizeBoard();
        ManagementGrant("missions.create");
        var grant=ManagementGrant("missions.update");
        db.Execute(owner,"grants.create",new(){["subject_id"]=peer.PrincipalId,["scope"]="org:"+boardOrg,["action"]="missions.update"});
        var id=db.Execute(me,"missions.create",new(){["organization_id"]=boardOrg,["title"]="Preparar catálogo",
            ["description"]="Usar as seis fotos aprovadas.",["acceptance"]="Entregar o catálogo em PDF."})!["id"]!.ToString();
        var binding=Bound(me,"fixture");
        var before=await Board!.ReadAsync(binding,orgRoom,default);
        var target=before.Missions.Single(m=>m.Id==id);
        db.Execute(peer,"missions.update",new(){["id"]=id,["expected_version"]=target.Version,["description"]="Usar as seis fotos aprovadas e incluir créditos."});
        try
        {
            await ((IOrganizationActions)Board).ApplyAsync(binding,orgRoom,new(Guid.NewGuid(),before.Controls!.Revision,
                OrgOp.EditMission,id,target.Title,target.Acceptance,Instructions:"Edição desatualizada"),default);
            throw new Exception("stale edit persisted");
        }
        catch(OrgConflict) {}
        using var read=new CancellationTokenSource();
        var (policy,auth)=TestReader(binding,read.Token);
        var reader=new ContextHttpProfile(policy.Policy,new(policy.Policy.Origin,"read"),binding.Issuer,Instance);
        var handle=ContextHttpHandler.Prepare(db,reader,policy,(_,_)=>Task.FromResult<IContextProof?>(auth))!;
        using var channel=new MemoryChannel(reader,auth.Bound.Viewer,read.Token,handle);
        void Withdraw()=>db.Execute(owner,"grants.revoke",new(){["id"]=grant});
        await journey(ManagementHost.Select(Instance,new(reader,channel))!,Withdraw,RevokeBoard);
        Check(channel.LastStatus==403 && Queued==0 &&
            db.Db.Read(c=>Db.Rows(c,null,"SELECT revision FROM mission_guidance WHERE mission_id=$id",("$id",id)).Count)==3,
            "read revoked and three persisted revisions, no jobs");
    }

    internal void AddOtherMission()=>db.Execute(owner,"missions.create",new(){["organization_id"]=boardOrg,["title"]="Outra tarefa"});

    internal async Task CheckCandidates(string scenario, Func<ManagementFactory, Action, Action, Task> journey)
    {
        PrepareBoard();
        AuthorizeBoard();
        db.Execute(owner,"memberships.add",new(){["principal_id"]=lia.PrincipalId,["organization_id"]=boardOrg,["role"]="Produção"});
        bool roster=scenario=="--team-choice";
        string AddClara(string role)
        {
            var id=db.Execute(owner,"principals.create_human",new(){["name"]="Clara"})!["id"]!.ToString();
            db.Execute(owner,"memberships.add",new(){["principal_id"]=id,["organization_id"]=boardOrg,["role"]=role});
            db.Execute(owner,"conversations.add_participant",new(){["conversation_id"]=orgRoom,["principal_id"]=id});
            return id;
        }
        var curator=roster ? AddClara("Pesquisa"):null;
        if(roster)
            foreach(var name in new[]{"Imagem","Texto","Créditos","Arquivo","Som"})
                db.Execute(owner,"agents.create",new(){["name"]=name,["home_org_id"]=boardOrg});
        bool rename=scenario=="--rename-open";
        string? tools=null,runs=null;
        if(scenario=="--agent-workload")
        {
            tools=ManagementGrant("tools.list");
            runs=ManagementGrant("executions.read");
            var agent=db.Db.Read(c=>(string)Db.Scalar(c,null,
                "SELECT assignee_id FROM missions WHERE organization_id=$o AND title='Revisar legendas'",("$o",boardOrg))!);
            foreach(var title in new[]{"Conferir títulos","Conferir autoria"})
                db.Execute(owner,"missions.create",new(){["organization_id"]=boardOrg,["title"]=title,["assignee_id"]=agent});
        }
        if(scenario=="--agent-options")
        {
            string Agent(string name,string org)=>db.Execute(owner,"agents.create",new(){["name"]=name,
                ["home_org_id"]=org,["activation"]=new System.Text.Json.Nodes.JsonObject{["on_mission"]=false,["on_message"]=false}})!["id"]!.ToString();
            var inactive=Agent("Pesquisa",boardOrg);
            db.Db.Write((c,t)=>Db.Exec(c,t,"UPDATE agents SET state='disabled' WHERE id=$i",("$i",inactive)));
            var other=db.Execute(owner,"organizations.create",new(){["name"]="Outra equipe"})!["id"]!.ToString();
            var external=Agent("Externo",other);
            db.Execute(owner,"memberships.add",new(){["principal_id"]=external,["organization_id"]=boardOrg,["role"]="Apoio"});
        }
        db.Execute(owner,"missions.create",new(){["organization_id"]=boardOrg,["title"]="Montar exposição"});
        var binding = Bound(me, "fixture");
        using var read = new CancellationTokenSource();
        var (policy, auth) = TestReader(binding, read.Token);
        var reader = new ContextHttpProfile(policy.Policy, new(policy.Policy.Origin, "read"), binding.Issuer, Instance);
        var endpoint = ContextHttpHandler.Prepare(db, reader, policy, (_,_)=>Task.FromResult<IContextProof?>(auth))!;
        using var channel = new MemoryChannel(reader, auth.Bound.Viewer, read.Token, endpoint);
        string? grant=null;
        void Allow()=>grant=db.Execute(owner,"grants.create",new(){["subject_id"]=me.PrincipalId,
            ["scope"]="org:"+boardOrg,["action"]=rename?"missions.update":"missions.assign"})!["id"]!.ToString();
        void Withdraw()=>db.Execute(owner,"grants.revoke",new(){["id"]=grant});
        if (roster || rename || scenario=="--assign-human")
        {
            using var write = new CancellationTokenSource();
            var writer = reader with { Policy=new(reader.Policy.Origin,"lab-writer","lab-commands"),
                Target=new(reader.Policy.Origin,"human") };
            var proof = new ContextHttpHandler.CommandProof(writer,auth.Bound.Viewer,auth,()=>me,()=>auth.Bound,write.Token,!rename,rename);
            var handle = ContextHttpHandler.PrepareCreation(db,new(reader,writer),policy,
                (_,_)=>Task.FromResult<ContextHttpHandler.CommandProof?>(proof))!;
            using var commands = new MemoryChannel(writer,auth.Bound.Viewer,write.Token,handle){DropReceipt=true};
            var host = new ManagementHost(reader,channel,new(writer,commands,orgRoom,boardOrg,!rename,rename));
            var session=(IHumanAssignmentSession)ContextHttpSession.PrepareCreation(new(reader,writer),channel,commands,
                orgRoom,boardOrg,!rename,rename)!.Open(auth.Bound.Viewer,read.Token)!;
            async Task<VisibleMission> Current(string title)=>
                (await session.ReadAsync(orgRoom,default)).Missions.Single(m=>m.Title==title);
            var before=await Current("Montar exposição");
            if(roster)
            {
                await journey(ManagementHost.Select(Instance,host)!,Allow,()=>AddClara("Produção"));
                var assigned=await Current(before.Title);
                Check(!commands.DropReceipt && assigned.Responsible==curator && assigned.State=="ready" &&
                    db.Db.Read(c=>(long)Db.Scalar(c,null,"SELECT COUNT(*) FROM events WHERE type='mission.assigned' AND subject_id=$m",("$m",before.Id))!)==1 &&
                    Queued==0,"only the confirmed Clara assigned once");
                return;
            }
            await journey(ManagementHost.Select(Instance,host)!,Allow,Withdraw);
            if(rename)
            {
                var edits=(IRenameSession)session;
                var change=new MissionRename(before.Id,before.Version,"Montar mostra");
                var renamed=await Current(change.Title);
                Check(!commands.DropReceipt && renamed.Id==before.Id && renamed.Version==before.Version+1 &&
                    renamed.State=="open" && renamed.Responsible==null && Queued==0,"title only after receipt loss");
                Task<string> Edit(Guid key,MissionRename operation)=>edits.RenameAsync(orgRoom,key,operation,default);
                try { await Edit(commands.DroppedKey,change); throw new Exception("revoked receipt"); }
                catch(UnauthorizedAccessException) { Check(commands.LastStatus==403 && commands.BodyLength==0,"revoked replay"); }
                Allow();
                Check(await Edit(commands.DroppedKey,change)==before.Id && (await Current(change.Title)).Version==renamed.Version,
                    "authorized replay without second update");
                async Task<bool> Attempt(Guid key,MissionRename operation)
                {
                    try { await Edit(key,operation); return true; }
                    catch(InvalidDataException) { return false; }
                }
                Check(!await Attempt(commands.DroppedKey,change with { Title="Outro" }) && commands.LastStatus==409,"key conflict");
                var taken=await Current("Selecionar fotos");
                Check(!await Attempt(Guid.NewGuid(),new(taken.Id,taken.Version,"Outro")) && commands.LastStatus==409,"occupied");
                var nextTitle=change with { Version=renamed.Version,Title="Mostra A" };
                var winners=await Task.WhenAll(Attempt(Guid.NewGuid(),nextTitle),Attempt(Guid.NewGuid(),nextTitle with {Title="Mostra B"}));
                var final=(await session.ReadAsync(orgRoom,default)).Missions.Single(m=>m.Id==before.Id);
                Check(winners.Count(v=>v)==1 && final.Version==renamed.Version+1 && final.Title is "Mostra A" or "Mostra B"
                    && final.Responsible==null && Queued==0,"one title wins, zero jobs");
                return;
            }
            var after=await Current(before.Title);
            Check(!commands.DropReceipt && after.State=="ready" && after.Responsible==peer.PrincipalId &&
                after.Version>before.Version && Queued==0,"confirmed from read after receipt loss");
            var choice=new HumanAssignment(before.Id,peer.PrincipalId,before.Version);
            Task<string> Send(Guid key,HumanAssignment a)=>session.AssignAsync(orgRoom,key,a,default);
            Check(await Send(commands.DroppedKey,choice)==before.Id && (await Current(before.Title)).Version==after.Version,
                "authorized replay");
            async Task Deny(HumanAssignment a, Guid key)
            {
                try { await Send(key,a); throw new Exception("unexpected write"); }
                catch(UnauthorizedAccessException) { Check(commands.LastStatus==403 && commands.BodyLength==0,"empty denial"); }
            }
            Withdraw(); await Deny(choice,commands.DroppedKey);
            Allow();
            db.Execute(owner,"missions.create",new(){["organization_id"]=boardOrg,["title"]="Concorrência"});
            var race=await Current("Concorrência");
            var next=new HumanAssignment(race.Id,me.PrincipalId,race.Version);
            await Deny(next with {Person=lia.PrincipalId},Guid.NewGuid());
            await Deny(next with {Person=(await Current("Revisar legendas")).Responsible!},Guid.NewGuid());
            async Task<bool> Try(HumanAssignment a)
            {
                try { await Send(Guid.NewGuid(),a); return true; }
                catch(InvalidDataException) { return false; }
            }
            Check(!await Try(next with {Version=next.Version+1}) && commands.LastStatus==409,"stale revision");
            var results=await Task.WhenAll(Try(next),Try(next with {Person=peer.PrincipalId}));
            Check(results.Count(v=>v)==1 && (await Current(race.Title)).State=="ready" && Queued==0,"one winner");
            return;
        }
        await journey(ManagementHost.Select(Instance,new(reader,channel))!,Allow,()=>{
            if(tools!=null) RemoveGrant(tools);
            if(runs!=null) RemoveGrant(runs);
            Withdraw();
        });
        if(scenario=="--agent-workload") Check(channel.ProfileRequests>=2 && Keys.Count==0,"explicit profile reads only");
        var work=await ContextQuery.Open(db,policy,auth)!.ReadAsync(orgRoom,default);
        Check(work.Missions.Single(m=>m.Title=="Montar exposição") is { State:"open", Responsible:null } &&
            Queued==0,"consultation never assigns or starts");
    }

    internal async Task<Action> ReturnToAgent()
    {
        var m=db.Db.Read(c=>Db.Row(c,null,"SELECT id,assignee_id FROM missions WHERE organization_id=$o AND title='Revisar legendas'",("$o",boardOrg)))!;
        string id=(string)m["id"]!, agent=(string)m["assignee_id"]!;
        db.Execute(owner,"executions.start",new(){["agent_id"]=agent,["mission_id"]=id,["prompt"]="Conferir"});
        using var worker=new Institution.Core.Runtime.Worker(db);
        var lease=worker.TryClaim()!;
        db.Execute(owner,"missions.assign",new(){["id"]=id,["assignee_id"]=peer.PrincipalId});
        db.Execute(owner,"missions.assign",new(){["id"]=id,["assignee_id"]=agent});
        await new Institution.Core.Runtime.AgentRunner(db).RunStepAsync(lease,default);
        Check(db.Execute(owner,"executions.log",new(){["id"]=lease.ExecutionId})!["state"]!.ToString()=="waiting","prior run retained");
        return ()=>db.Execute(owner,"executions.start",new(){["agent_id"]=agent,["mission_id"]=id,["prompt"]="Nova rodada"});
    }

    // Seed a historical wait without starting an agent. Expiry uses the domain sweep.
    internal Action ApprovalWait()
    {
        var now=Institution.Core.Ids.Ts(db.Clock.Now);
        var agent=db.Db.Write((c,t)=>{
            Db.Exec(c,t,"""
                INSERT INTO executions(id,agent_id,mission_id,trigger,correlation_id,state,created_at,updated_at)
                SELECT 'test_wait',assignee_id,id,'manual','test','waiting',$n,$n
                FROM missions WHERE organization_id=$o AND title='Revisar legendas'
                """,("$o",boardOrg),("$n",now));
            Db.Exec(c,t,"""
                INSERT INTO jobs(id,kind,payload,state,run_at,created_at,updated_at)
                VALUES('held','run_step',json_object('execution_id','test_wait'),'waiting',$n,$n,$n)
                """,("$n",now));
            // The domain uses this historical event to bind expiration to the same assignment.
            Institution.Core.Journal.Event(c,t,db.Clock,"execution.queued",null,"test_wait",boardOrg,new System.Text.Json.Nodes.JsonObject());
            return (string)Db.Scalar(c,t,"SELECT agent_id FROM executions WHERE id='test_wait'")!;
        });
        var id=db.RequestApproval(new(agent,false,"agent","test_wait"),"artifacts.create","org:"+boardOrg,new(),"Nota privada");
        db.Db.Write((c,t)=>{
            Db.Exec(c,t,"UPDATE executions SET wait_reason=$w WHERE id='test_wait'",("$w","approval: waiting for decision on "+id));
            return Db.Exec(c,t,"UPDATE missions SET state='waiting_approval' WHERE id=(SELECT mission_id FROM executions WHERE id='test_wait')");
        });
        return ()=>{
            db.Db.Write((c,t)=>Db.Exec(c,t,"UPDATE approvals SET expires_at=$n WHERE id=$i",("$n",now),("$i",id)));
            Check(db.ExpireDueApprovals()==1 && db.Db.Read(c=>Db.Scalar(c,null,"SELECT state FROM jobs WHERE id='held'")) is "done","approval expired");
        };
    }

    internal async Task QueryProfiles(Func<ManagementFactory,Action,Action,Task> journey)
    {
        PrepareBoard(); AuthorizeBoard();
        string AddAgent(string name,string org,string tool)=>db.Execute(owner,"agents.create",new(){
            ["name"]=name,["home_org_id"]=org,["instructions"]="private_instruction",
            ["tools"]=new System.Text.Json.Nodes.JsonArray("missions.get",tool),
            ["activation"]=new System.Text.Json.Nodes.JsonObject{["on_message"]=false,["on_mission"]=false}})!["id"]!.ToString();
        var agent=AddAgent("Pesquisa",boardOrg,"organizations.get");
        var other=AddAgent("Externo",db.Execute(owner,"organizations.create",new(){["name"]="Externa"})!["id"]!.ToString(),"agents.get");
        var custom=AddAgent("Arquivo",boardOrg,"private_custom");
        var binding=Bound(me,"fixture");
        using var read=new CancellationTokenSource();
        var (policy,auth)=TestReader(binding,read.Token);
        var reader=new ContextHttpProfile(policy.Policy,new(policy.Policy.Origin,"read"),binding.Issuer,Instance);
        var handle=ContextHttpHandler.Prepare(db,reader,policy,(_,_)=>Task.FromResult<IContextProof?>(auth))!;
        using var channel=new MemoryChannel(reader,auth.Bound.Viewer,read.Token,handle);
        var board=(ContextConsultation)ContextHttpSession.Prepare(reader,channel)!.Bind(binding,read.Token)!;
        async Task Hidden(string target)
        {
            var view=await board.ReadProfileAsync(binding,orgRoom,target,default);
            Check(view.People.All(p=>p.Agent?.Queries==null && p.Id!=other),"no unauthorized projection");
        }
        await Hidden(agent);
        var grant=ManagementGrant("tools.list");
        await Hidden(other); await Hidden(custom);
        var profileView=await board.ReadProfileAsync(binding,orgRoom,agent,default);
        Check(profileView.People.Single(p=>p.Agent?.Queries!=null).Id==agent,"only requested agent");
        Check((await board.ReadAsync(binding,orgRoom,default)).People.All(p=>p.Agent?.Queries==null),"no directory exposure");
        int before=channel.ProfileRequests;
        await journey(ManagementHost.Select(Instance,new(reader,channel))!,()=>RemoveGrant(grant),
            ()=>Check(channel.ProfileRequests==before,"human profile sends no agent header"));
        await Hidden(agent);
        Check(Queued==0 && Changes==0 && Keys.Count==0,"read only");
    }
    internal async Task CheckAgentState(bool cycle,bool approval,bool progress,Func<ManagementFactory,Action,Action,Action,Task> journey)
    {
        PrepareBoard();
        AuthorizeBoard();
        var binding=Bound(me,"fixture");
        using var read=new CancellationTokenSource();
        var (policy,auth)=TestReader(binding,read.Token);
        var reader=new ContextHttpProfile(policy.Policy,new(policy.Policy.Origin,"read"),binding.Issuer,Instance);
        var handle=ContextHttpHandler.Prepare(db,reader,policy,(_,_)=>Task.FromResult<IContextProof?>(auth))!;
        using var channel=new MemoryChannel(reader,auth.Bound.Viewer,read.Token,handle);
        string? grant=null;
        void Allow()=>grant=db.Execute(owner,"grants.create",new(){["subject_id"]=me.PrincipalId,
            ["scope"]="org:"+boardOrg,["action"]="executions.read"})!["id"]!.ToString();
        void Withdraw()=>db.Execute(owner,"grants.revoke",new(){["id"]=grant});
        // Historical fixture only. No jobs, provider, worker or active lease.
        void Waiting()=>db.Db.Write((c,t)=>{
            if(progress) Db.Exec(c,t,"UPDATE missions SET state='blocked',result='progress_required' WHERE organization_id=$o AND title='Revisar legendas'",("$o",boardOrg));
            return Db.Exec(c,t,"""
            INSERT INTO executions(id,agent_id,mission_id,trigger,correlation_id,state,wait_reason,created_at,updated_at)
            SELECT 'test_wait',assignee_id,id,'manual','test','waiting',$reason,$n,$n
            FROM missions WHERE organization_id=$o AND title='Revisar legendas'
            """,("$o",boardOrg),("$reason",progress?"progress_required":"budget_required: hard agent tokens"),("$n",Institution.Core.Ids.Ts(db.Clock.Now)));
        });
        Check(ContextQuery.Observe("running",false,"date",null).State=="unconfirmed" &&
            ContextQuery.Observe("running",true,"date",null).State=="running" &&
            ContextQuery.Observe("waiting",false,"date","credentials_missing: private").Block=="provider",
            "lease and redaction rules");
        await journey(ManagementHost.Select(Instance,new(reader,channel))!,Allow,Waiting,Withdraw);
        if(approval) {
            Check(Queued==0 && ExecutionCount("running")==0 && ExecutionCount("failed")==1 && Keys.Count==0,"expired without dispatch");
            return;
        }
        Check(Queued==(cycle?1:0) && ExecutionCount("running")==0 && ExecutionCount("waiting")==1,"one stored wait");
    }
}
