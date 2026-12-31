using System.Buffers.Text;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Runtime;
using Institution.Core.Application;
using Institution.Core.Storage;
using Mai.Client;

// Only HTTP/identity are in-process substitutes. Commands, SQL, authorization callbacks,
// idempotent receipts and history are the same implementation used by the app service.
internal sealed partial class Fixture : HttpMessageHandler,IQueueControl,IConversationFiles
{
    internal static byte[] PdfSample()
    {
        var pdf="%PDF-1.4\n";
        var offsets=new List<int>();
        foreach(var item in new[]{"<< /Type /Catalog /Pages 2 0 R >>","<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 10 10] /Resources << >> >>"})
        {
            offsets.Add(pdf.Length);
            pdf+=$"{offsets.Count} 0 obj\n{item}\nendobj\n";
        }
        int start=pdf.Length;
        pdf+="xref\n0 4\n0000000000 65535 f \n";
        foreach(var offset in offsets) pdf+=$"{offset:0000000000} 00000 n \n";
        return Encoding.ASCII.GetBytes(pdf+$"trailer\n<< /Root 1 0 R /Size 4 >>\nstartxref\n{start}\n%%EOF\n");
    }

    private Mai.Client.MessagesBinding Bound(Actor who,string subject)=>new(new Uri("https://"+MaiProfile.Host+"/"),
        MaiProfile.Issuer,MaiProfile.Client,MaiProfile.Audience,subject,Instance,who.PrincipalId);
    private Mai.Local.LocalFiles? files;
    private Mai.Local.LocalFiles Files=>files??=new(db,me,chat,b=>b==Bound(me,"fixture") && !Revoked);
    internal bool LoseFileReceipt,FileOffline;
    internal readonly List<string> PdfKeys=[];
    internal Action AlterPdf()
    {
        var bytes=db.Db.Read(c=>(byte[])Db.Scalar(c,null,"SELECT bytes FROM mai_local_files")!);
        db.Db.Write((c,t)=>Db.Exec(c,t,"UPDATE mai_local_files SET bytes=zeroblob(length(bytes))"));
        return ()=>db.Db.Write((c,t)=>Db.Exec(c,t,"UPDATE mai_local_files SET bytes=$bytes",("$bytes",bytes)));
    }

    internal async Task CheckWrongPdfAccount()
    {
        var wrong=Bound(peer,"recipient");
        try
        {
            await Files.SendAsync(wrong,chat,"PDF · Mapa.pdf",await PdfPart.LoadAsync("Mapa.pdf",
                new MemoryStream(PdfSample()),default),PdfKeys[0],default);
            throw new Exception("foreign receipt");
        }
        catch(UnauthorizedAccessException) {}
    }
    internal int FileCount=>db.Db.Read(c=>Convert.ToInt32(Db.Scalar(c,null,"SELECT COUNT(*) FROM mai_local_files")));
    public Task<FileAudience> AudienceAsync(MessagesBinding b,string room,CancellationToken ct)=>Files.AudienceAsync(b,room,ct);
    public bool Supports(Mai.Client.MessagesBinding b,string room)=>!FileOffline && Files.Supports(b,room);
    public async Task<JsonNode> SendAsync(Mai.Client.MessagesBinding b,string room,string body,PdfPart pdf,string key,CancellationToken ct)
    {
        PdfKeys.Add(key);
        var result=await Files.SendAsync(b,room,body,pdf,key,ct);
        if (LoseFileReceipt) { LoseFileReceipt=false; throw new IOException("receipt"); }
        return result;
    }
    public Task<FileLink[]> ListAsync(Mai.Client.MessagesBinding b,string room,string[] ids,CancellationToken ct)=>LinkOffline ? throw new IOException("offline") : Files.ListAsync(b,room,ids,ct);
    public Task<PdfPart> ReadAsync(Mai.Client.MessagesBinding b,FileLink link,CancellationToken ct)=>Files.ReadAsync(b,link,ct);
    internal bool LinkOffline;
    internal async Task SeedImage(string path)
    {
        var binding=Bound(peer,"recipient");
        var source=new Mai.Local.LocalFiles(db,peer,chat,b=>b==binding);
        await using var stream=File.OpenRead(path);
        var image=await PdfPart.LoadAsync("Roteiro.png",stream,default);
        var scope=await source.AudienceAsync(binding,chat,default);
        await source.SendAsync(binding,chat,"Imagem",image with { Revision=scope.Revision },Guid.NewGuid().ToString("N"),default);
    }

    internal async Task CheckPrivateImage(byte[] bytes)
    {
        var binding=Bound(peer,"recipient");
        var source=new Mai.Local.LocalFiles(db,peer,chat,b=>b==binding);
        var message=(string)db.Db.Read(c=>Db.Scalar(c,null,"SELECT id FROM messages WHERE conversation_id=$r ORDER BY seq DESC LIMIT 1",("$r",chat)))!;
        var link=(await source.ListAsync(binding,chat,[message],default)).Single();
        var received=await source.ReadAsync(binding,link,default);
        Check(link.Sender==me.PrincipalId && link.Length==bytes.Length && received.Bytes.SequenceEqual(bytes),"canonical author and bytes");
        var oversize=new byte[PdfPart.Limit+1];
        bytes.CopyTo(oversize,0);
        try { await PdfPart.LoadAsync(link.Name,new MemoryStream(oversize),default); throw new Exception("oversize PNG"); }
        catch(InvalidDataException) {}
        var restore=AlterPdf();
        try { await source.ReadAsync(binding,link,default); throw new Exception("altered PNG"); }
        catch(InvalidDataException) {}
        finally { restore(); }
        var old=await source.AudienceAsync(binding,chat,default);
        var late=db.ActorFor(db.Execute(owner,"principals.create_human",new(){["name"]="Clara"})!["id"]!.ToString());
        db.Execute(owner,"conversations.add_participant",new(){["conversation_id"]=chat,["principal_id"]=late.PrincipalId});
        var newcomer=Bound(late,"new");
        var third=new Mai.Local.LocalFiles(db,late,chat,b=>b==newcomer);
        Check((await third.ListAsync(newcomer,chat,[message],default)).Length==0,"no inherited metadata");
        try { await third.ReadAsync(newcomer,link,default); throw new Exception("inherited file"); }
        catch(UnauthorizedAccessException) {}
        try { await source.SendAsync(binding,chat,"Imagem",received with {Revision=old.Revision},Guid.NewGuid().ToString("N"),default);
            throw new Exception("old audience committed"); }
        catch(AudienceChanged) {}
        Check(FileCount==2 && (await source.ReadAsync(binding,link,default)).Bytes.SequenceEqual(bytes),"original audience only");
        using var stop=new CancellationTokenSource();
        stop.Cancel();
        try { await source.ReadAsync(binding,link,stop.Token); throw new Exception("cancelled transfer"); }
        catch(OperationCanceledException) {}
        db.Db.Write((c,t)=>Db.Exec(c,t,"DELETE FROM participants WHERE conversation_id=$r AND principal_id=$p",("$r",chat),("$p",peer.PrincipalId)));
        try { await source.ReadAsync(binding,link,default); throw new Exception("removed participant"); }
        catch(UnauthorizedAccessException) {}
    }

    internal async Task CheckLegacyFileReceipt()
    {
        var key=Guid.NewGuid().ToString("N");
        var binding=Bound(me,"fixture");
        var pdf=await PdfPart.LoadAsync("Anterior.pdf",new MemoryStream(PdfSample()),default);
        const string body="PDF · Anterior.pdf";
        var prior=db.ExecuteMessages(me,"messages.send",new(){["conversation_id"]=chat,["body"]=body},"mai-pdf:"+key,
            x=>Db.Exec(x.C,x.Tx,"INSERT INTO mai_local_files VALUES ($p,$k,$r,$n,$h,$b)",
                ("$p",me.PrincipalId),("$k","mai-pdf:"+key),("$r",chat),("$n",pdf.Name),("$h",pdf.Hash),("$b",pdf.Bytes)))!;
        var ack=await Files.SendAsync(binding,chat,body,pdf,key,default);
        Check(ack["id"]!.ToString()==prior["id"]!.ToString() && Count(body)==1 &&
            (await Files.ListAsync(binding,chat,[ack["id"]!.ToString()],default)).Length==0,"legacy receipt only");
        try { await Files.SendAsync(binding,chat,body,pdf,Guid.NewGuid().ToString("N"),default); throw new Exception("unbound draft"); }
        catch(AudienceChanged) {}
        Check(Count(body)==1,"legacy draft cannot send");
    }

    internal async Task CheckRecipient(byte[] expected)
    {
        var binding=Bound(peer,"recipient");
        var recipient=new Mai.Local.LocalFiles(db,peer,chat,b=>!Revoked && b==binding);
        var message=db.Execute(peer,"messages.list",new(){["conversation_id"]=chat,["limit"]=1,["before_seq"]=999})!["items"]![0]!["id"]!.ToString();
        var link=(await recipient.ListAsync(binding,chat,[message],default)).Single();
        Check((await recipient.ReadAsync(binding,link,default)).Bytes.SequenceEqual(expected),"peer bytes");
        Revoked=true;
        try { await recipient.ReadAsync(binding,link,default); throw new Exception("revoked read"); }
        catch(UnauthorizedAccessException) { }
        Revoked=false;
        db.Db.Write((c,t)=>Db.Exec(c,t,"UPDATE mai_local_files SET bytes=zeroblob(length(bytes))"));
        try { await recipient.ReadAsync(binding,link,default); throw new Exception("bad digest"); }
        catch(InvalidDataException) { }
    }
    readonly string dir = Path.Combine(Path.GetTempPath(),"mai-"+Guid.NewGuid().ToString("N"));
    readonly Platform db;
    readonly Actor me, peer, owner;
    private Actor lia=null!;
    internal bool DuplicateDeclaration, OtherReceipt;
    private string? openingOrg,openingGrant;
    internal bool ContactOffline,DropListAfterCreate;
    internal void PrepareOpening()
    {
        string Add(string name,JsonObject args)=>db.Execute(owner,name,args)!["id"]!.ToString();
        openingOrg=Add("organizations.create",new(){["name"]="Equipe do roteiro"});
        lia=db.ActorFor(Add("principals.create_human",new(){["name"]="Lia"}));
        foreach(var person in new[]{me,peer,lia})
            Add("memberships.add",new(){["principal_id"]=person.PrincipalId,["organization_id"]=openingOrg,["role"]="Equipe"});
        AllowRoom();
        CreationEnabled=true;
    }
    internal void AllowRoom()=>openingGrant=db.Execute(owner,"grants.create",new()
        {["subject_id"]=me.PrincipalId,["action"]="conversations.create",["scope"]="org:"+openingOrg})!["id"]!.ToString();
    internal void DenyOpening()=>db.Execute(owner,"grants.revoke",new(){["id"]=openingGrant});
    internal bool CreationEnabled, HideContact, DropCreation, LargeRoster;
    internal readonly List<string> RoomKeys=[];
    internal int Rooms=>db.Execute(me,"conversations.list",new())!.AsArray().Count;
    internal bool Alter, Offline, RosterUnavailable, BindingUnavailable;
    internal int FileReads;
    internal TaskCompletionSource? HoldFile, HoldOrders;
    internal bool DroppedRoom, WaitingForOrders, DenyRoom;
    internal bool BlockAfterFile;
    private string? readGrant, workGrant, cancelGrant, requestRoom,workerId;
    readonly string chat;
    internal readonly string Instance;
    internal bool Drop, Revoked = false, WrongSubject, WrongCallback;
    internal int SingleRowReads;
    internal bool TamperPrompt,HideWorkAfterRead;
    internal int Visits, Renewals, Revocations, Commands;
    internal readonly List<string> Keys=[];
    internal readonly List<string> CancelKeys=[];
    internal bool DropCancel { get; set; }
    internal bool FailReconciliation { get; set; }
    internal int ReconciliationFailures { get; private set; }
    string? challenge;

    private readonly bool control;
    private string? pauseGrant;
    private IQueueControl? local;
    private QueueOffer? paused;
    private QueueTarget? lastTarget;
    internal async Task PauseElsewhereAsync()
    {
        var fresh=await local!.InspectAsync(lastTarget!,default);
        Check(fresh?.State=="queued","allowed to pause the resumed request");
        await local.ChangeAsync(fresh!,default);
    }
    internal bool DropPause;
    internal int ControlCount=>db.Db.Read(c=>Convert.ToInt32(Db.Scalar(c,null,"SELECT COUNT(*) FROM exec_log WHERE kind IN ('paused','resumed')")));
    internal void WithdrawControl()=>db.Execute(owner,"grants.revoke",new(){["id"]=pauseGrant});
    internal bool Claim() { using var w=new Worker(db,"test_claim"); return w.TryClaim()!=null; }
    public Task<QueueOffer?> InspectAsync(QueueTarget target,CancellationToken token)=>local!.InspectAsync(target,token);
    public async Task ChangeAsync(QueueOffer offer,CancellationToken token,bool cancel=false)
    {
        await local!.ChangeAsync(offer,token,cancel);
        lastTarget=offer.Target;
        if (DropPause) { paused=offer; DropPause=false; throw new IOException("lost"); }
    }
    internal async Task ReplayAsync()
    {
        try { await local!.ChangeAsync(paused!,default); }
        catch(InvalidOperationException) { return; }
        throw new Exception("accepted stale revision");
    }

    internal void AllowOwnDraft()
    {
        foreach(var action in new[]{"missions.assign","missions.submit"})
            db.Execute(owner,"grants.create",new(){["subject_id"]=me.PrincipalId,["action"]=action,["scope"]="instance"});
    }
    internal void ReloadStart()=>Board=new Mai.Local.LocalStart(db,me,Bound(me,"fixture"),()=>!Revoked);
    internal Fixture(bool cancellation=false,bool control=false,bool empty=false,bool solo=false)
    {
        this.control=control;
        db=new Platform(new PlatformOptions{DataDir=dir,AllowOwnMessageCancellation=cancellation},
            sandbox:Institution.Core.Execution.Sandbox.Unavailable("chat only"));
        var bootstrap=db.Bootstrap(File.ReadAllText(db.PrepareInstall()!), "Rita","Test");
        owner=db.ActorFor(bootstrap["owner_id"]!.ToString());
        Instance=bootstrap["instance_id"]!.ToString();
        Actor Human(string name) => db.ActorFor(db.Execute(owner,"principals.create_human",new(){["name"]=name})!["id"]!.ToString());
        me=Human("Davi");
        peer=Human("Clara");
        string Room(string title,Actor other) => db.Execute(owner,"conversations.create",
            new(){["title"]=title,["participants"]=new JsonArray(me.PrincipalId,other.PrincipalId)})!["id"]!.ToString();
        void Last(string title,string person,string body)
        {
            var other=Human(person);
            if(person=="Lia") lia=other;
            var id=Room(title,other);
            db.Execute(other,"messages.send",new(){["conversation_id"]=id,["body"]=body});
        }
        if(solo) { chat=""; lia=peer; return; }
        if(empty)
        {
            chat="";
            lia=Human("Lia");
            CreationEnabled=true;
            foreach(var action in new[]{"organizations.create","conversations.create","memberships.add","organizations.get",
                "missions.read","agents.read","missions.create","agents.create","agents.update"})
                db.Execute(owner,"grants.create",new(){["subject_id"]=me.PrincipalId,["action"]=action,["scope"]="instance"});
            ReloadStart();
            return;
        }
        Last("Clube de leitura","André","O próximo encontro ficou para quarta.");
        Last("Estúdio","Lia","Já tenho as fotos da exposição.");
        chat=Room("Roteiro de viagem",peer);
        for(int n=1;n<=34;n++) Reply($"Anotação {n}");
        Reply("Vi as fotos do centro. Ficaram lindas!");
        Reply("A feira ainda abre no fim de semana?");
        db.Execute(me,"messages.send",new(){["conversation_id"]=chat,["body"]="Sim! Ela fica perto do parque."});
        Reply("Podemos ir a pé.");
        Reply("Separei dois lugares para sábado. Prefere ir cedo?");
        db.Execute(me,"messages.send",new(){["conversation_id"]=chat,["body"]="Vamos de manhã. E o museu?"});
        Reply("Abre às nove. A gente pode tomar café na praça antes.");
    }

    // Deterministic local model for exercising only the app's request and delivery UI.
    // No outside calls. All authorization, queue and file operations are the real core.
    private sealed class Itinerary(string org,string room) : IModelAdapter
    {
        public AdapterCapabilities Capabilities { get; }=new(true,false,false,null,false);
        internal int Calls;
        internal bool FreeText;
        internal string? TrainRequest;
        internal string[]? MissionIds;
        internal string Document="Ficha conferida";
        public Task<ModelReply> CompleteAsync(string model,JsonArray messages,JsonArray? tools,int maxTokens,CancellationToken ct)
        {
            if (FreeText)
            {
                Calls++;
                string answer=messages.Last()!["content"]!.ToString().Contains("trem") ?
                    "O último trem sai às 17h." : "A feira abre às 8h, na praça.";
                return Task.FromResult(new ModelReply(new JsonObject {["role"]="assistant",["content"]=answer},
                    100,20,null,"stop","fixture",1));
            }
            ModelReply Tool(string name,JsonObject args)=>new(new JsonObject
            {
                ["role"]="assistant",["content"]=null,["tool_calls"]=new JsonArray(new JsonObject
                {
                    ["id"]="call_"+Calls,["type"]="function",
                    ["function"]=new JsonObject {["name"]=name,["arguments"]=args.ToJsonString()}
                })
            },100,20,null,"tool_calls","fixture",1);
            Calls++;
            if(MissionIds is {} ids)
            {
                var mission=ids.Single(id=>messages.Any(m=>m?["role"]?.ToString()=="user" &&
                    m["content"]!.ToString().Contains("Mission "+id+":")));
                var results=messages.Where(m=>m?["role"]?.ToString()=="tool").ToArray();
                return Task.FromResult(results.Length switch {
                    0=>Tool("artifacts__create",new(){["mission_id"]=mission,["name"]="Ficha.txt",["content"]=Document}),
                    1=>Tool("messages__send",new(){["conversation_id"]=room,["body"]="Ficha pronta para revisão."}),
                    2=>Tool("missions__submit",new(){["id"]=mission,["result"]="Ficha conferida",
                        ["evidence"]=new JsonArray(JsonNode.Parse(results[0]!["content"]!.ToString())!["id"]!.DeepClone())}),
                    _=>new ModelReply(new JsonObject {["role"]="assistant",["content"]=""},100,20,null,"stop","fixture",1)
                });
            }
            var train=TrainRequest!=null && messages.Any(m=>m?["role"]?.ToString()=="user" &&
                m["content"]!.ToString().StartsWith("Activation: message:"+TrainRequest+".",StringComparison.Ordinal));
            return Task.FromResult(messages.Count(m=>m?["role"]?.ToString()=="tool") switch
            {
                0 when !train => Tool("artifacts__create",new() {["name"]="Roteiro.txt",["organization_id"]=org,["media_type"]="text/plain",
                    ["content"]="08h00   Café na praça\n\n09h00   Visita ao museu\n\n11h30   Feira do parque"}),
                0 => Tool("artifacts__create",new() {["name"]="Trem.txt",["organization_id"]=org,["media_type"]="text/plain",
                    ["content"]="Trem das 17h para o centro."}),
                1 => Tool("messages__send",new() {["conversation_id"]=room,["body"]="Aqui está o roteiro.",
                    ["refs"]=new JsonArray(JsonNode.Parse(messages.Last(m=>m?["role"]?.ToString()=="tool")!["content"]!.ToString())!["id"]!.DeepClone())}),
                2 => new ModelReply(new JsonObject {["role"]="assistant",["content"]=""},100,20,null,"stop","fixture",1),
                _ => throw new InvalidOperationException()
            });
        }
    }
    private Itinerary? script;
    private MessageWorkerProfile? receiptWorker;
    internal IFinalReplies? Receipts {get;private set;}
    internal bool ForgeAnswer;
    internal async Task DeliverAnswersAsync(int expected=2)
    {
        using var worker=new Worker(db,"test_free_text");
        await worker.DrainAsync(8);
        Check(script?.Calls==expected && ExecutionCount("completed")==expected,"two real completed executions");
        Check(ReceiptCount==expected,"transactional receipts");
    }
    internal int ReceiptCount=>db.Db.Read(c=>Convert.ToInt32(Db.Scalar(c,null,
        "SELECT COUNT(*) FROM idempotency WHERE principal_id=$p AND key LIKE '%:final' AND command='messages.send'",("$p",workerId))));
    internal Action CrossReceipt(string prompt)
    {
        var key=db.Db.Read(c=>(string)Db.Scalar(c,null,"""
            SELECT e.id||':final' FROM executions e JOIN messages m ON e.trigger='message:'||m.id WHERE m.body=$prompt
            """,("$prompt",prompt))!);
        var saved=db.Db.Read(c=>Db.Scalar(c,null,"SELECT result FROM idempotency WHERE key=$key",("$key",key)));
        db.Db.Write((c,t)=>Db.Exec(c,t,"""
            UPDATE idempotency SET result=(SELECT result FROM idempotency i
                WHERE i.key LIKE '%:final' AND i.key<>$key LIMIT 1) WHERE key=$key
            """,("$key",key)));
        return ()=>db.Db.Write((c,t)=>Db.Exec(c,t,"UPDATE idempotency SET result=$saved WHERE key=$key",
            ("$saved",saved),("$key",key)));
    }

    internal IOrganizationView? Board;
    private string firstMission="", boardOrg="",boardGrant="";
    internal void FillRoster()
    {
        for(int n=0;n<300;n++)
            db.Execute(owner,"conversations.create",new(){["title"]="Outra sala "+n,
                ["participants"]=new JsonArray(me.PrincipalId,peer.PrincipalId)});
    }
    internal void PrepareBoard()
    {
        string Id(string op,JsonObject args)=>db.Execute(owner,op,args)!["id"]!.ToString();
        boardOrg=Id("organizations.create",new(){["name"]="Oficina do bairro"});
        foreach(var actor in new[]{me,peer})
            Id("memberships.add",new(){["principal_id"]=actor.PrincipalId,["organization_id"]=boardOrg,
                ["role"]=actor==me?"Coordenação":"Produção"});
        Id("memberships.add",new(){["principal_id"]=me.PrincipalId,["organization_id"]=boardOrg,["role"]="Curadoria"});
        var group=orgRoom=Id("conversations.create",new(){["title"]="Mostra de fotografia",["organization_id"]=boardOrg,
            ["participants"]=new JsonArray(me.PrincipalId,peer.PrincipalId)});
        var agent=Id("agents.create",new(){["name"]="Revisora",["instructions"]="Conferir a ficha técnica.",
            ["home_org_id"]=boardOrg,["activation"]=new JsonObject{["on_message"]=false,["on_mission"]=false},
            ["tools"]=new JsonArray()});
        firstMission=Id("missions.create",new(){["title"]="Selecionar fotos",["organization_id"]=boardOrg,
            ["acceptance"]="Seis fotos com autorização.",["requires_human_acceptance"]=true,
            ["requires_evidence"]=true,["assignee_id"]=peer.PrincipalId});
        Id("missions.create",new(){["title"]="Revisar legendas",["organization_id"]=boardOrg,
            ["assignee_id"]=agent,["acceptance"]="Uma legenda para cada foto.",["priority"]=5,
            ["depends_on"]=new JsonArray(firstMission)});
        var other=Id("organizations.create",new(){["name"]="Fora do escopo"});
        Id("missions.create",new(){["title"]="Não exibir",["organization_id"]=other});
        Board=new Mai.Local.LocalOrganization(db,me,Bound(me,"fixture"),group,boardOrg,()=>!Revoked);
    }
    internal void AuthorizeBoard()
    {
        foreach(var a in new[]{"organizations.get","agents.read","missions.read"})
            boardGrant=db.Execute(owner,"grants.create",new(){["subject_id"]=me.PrincipalId,["action"]=a,
                ["scope"]="org:"+boardOrg})!["id"]!.ToString();
    }
    internal void ExpireMembership(bool expired)=>db.Db.Write((c,t)=>Db.Exec(c,t,
        "UPDATE memberships SET valid_until=$until WHERE organization_id=$id AND principal_id=$me",
        ("$until",expired ? "2000-01-01T00:00:00Z" : null),("$id",boardOrg),("$me",me.PrincipalId)));
    internal void SubmitPhotos()=>db.Execute(peer,"missions.submit",new(){["id"]=firstMission,
        ["result"]="Fotos selecionadas",["evidence"]=new JsonArray("fichas assinadas")});
    internal void AcceptPhotos()=>db.Execute(owner,"missions.review",new(){["id"]=firstMission,["decision"]="accept"});
    internal void RevokeBoard()=>db.Execute(owner,"grants.revoke",new(){["id"]=boardGrant});

    internal void Invite(bool answers=false)
    {
        string Id(string op,JsonObject args)=>db.Execute(owner,op,args)!["id"]!.ToString();
        var org=Id("organizations.create",new(){["name"]="Viagem"});
        var endpoint=db.Options.AllowOwnMessageCancellation || answers ? "http://127.0.0.1:9999/v1" : "https://fixture.invalid/v1";
        var provider=Id("providers.create",new(){["name"]="Local",["base_url"]=endpoint,
            ["default_model"]="fixture",["cost_policy"]="declared_free"});
        var agent=Id("agents.create",new(){["name"]="Mai",["home_org_id"]=org,["provider_id"]=provider,
            ["tools"]=new JsonArray("artifacts.create","messages.send")});
        var room=Id("conversations.create",new(){["title"]="Planejamento",["organization_id"]=org,
            ["participants"]=new JsonArray(me.PrincipalId,agent,peer.PrincipalId)});
        string Grant(string who,string action)=>Id("grants.create",new()
            { ["subject_id"]=who,["action"]=action,["scope"]="org:"+org });
        Grant(agent,"artifacts.create");
        requestRoom=room;
        workerId=agent;
        workGrant=Grant(me.PrincipalId,"executions.read");
        readGrant=Grant(me.PrincipalId,"artifacts.read");
        if (answers)
        {
            var policy=new MessageWorkerProfile(new string('b',64),me.PrincipalId,1,room,org,agent,
                provider,endpoint,"fixture",12,256,db.Clock.Now.AddMinutes(5));
            db.BindMessageWorker(policy,()=>!Revoked);
            Id("resources.create_account",new(){["scope"]="agent:"+agent,["amount"]="10000",["unit"]="tokens",["hard"]=true});
            if(db.Options.AllowOwnMessageCancellation) cancelGrant=Grant(me.PrincipalId,"executions.cancel");
            receiptWorker=policy;
            Receipts=new Mai.Local.LocalReplies(db,me,Bound(me,"fixture"),policy,()=>!Revoked);
            script=new Itinerary(org,room) {FreeText=true};
            db.ModelAdapterFactory=_=>script;
            return;
        }
        if (db.Options.AllowOwnMessageCancellation)
        {
            // Pin only this participant, agent and room. Real jobs stay queued:
            // no token allowance, background worker or external provider call.
            cancelGrant=Grant(me.PrincipalId,"executions.cancel");
            var profile=new MessageWorkerProfile(new string('a',64),me.PrincipalId,1,room,org,agent,
                provider,endpoint,"fixture",12,256,db.Clock.Now.AddMinutes(5));
            db.BindMessageWorker(profile,()=>!Revoked);
            receiptWorker=profile;
            if(control)
            {
                pauseGrant=Grant(me.PrincipalId,"executions.pause");
                Grant(me.PrincipalId,"executions.resume");
                local=new Mai.Local.LocalQueue(db,me,profile,b=>!Revoked &&
                    b==new Mai.Client.MessagesBinding(new Uri("https://"+MaiProfile.Host+"/"),MaiProfile.Issuer,
                        MaiProfile.Client,MaiProfile.Audience,"fixture",Instance,me.PrincipalId));
            }
            db.ModelAdapterFactory=_=>throw new InvalidOperationException("Unexpected inference");
            return;
        }
        script=new Itinerary(org,room);
        db.ModelAdapterFactory=_=>script;
    }
    internal async Task ExistingRequestAsync()
    {
        var provider=db.Db.Read(c=>(string)Db.Scalar(c,null,"SELECT provider_id FROM agents WHERE id=$a",("$a",workerId))!);
        db.Execute(owner,"providers.update",new(){["id"]=provider,["state"]="disabled"});
        db.Execute(me,"messages.send",new(){["conversation_id"]=requestRoom,["body"]="Organize as fotos da viagem."});
        using var w=new Worker(db,"request_wait");
        await w.DrainAsync();
        Check(ExecutionCount("waiting")==1 && script?.Calls==0,"existing request waiting without dispatch");
    }
    internal Task DeliverAsync() => DeliverManyAsync(1);
    internal async Task DeliverManyAsync(int deliveries)
    {
        if(deliveries==2) script!.TrainRequest=db.Db.Read(c=>(string)Db.Scalar(c,null,
            "SELECT id FROM messages WHERE conversation_id=$r AND sender_id=$p ORDER BY seq DESC LIMIT 1",
            ("$r",requestRoom),("$p",me.PrincipalId))!);
        using var worker=new Worker(db,"test_mai");
        await worker.DrainAsync(10);
        Check(script?.Calls==3*deliveries,"expected deliveries");
    }
    // The worker may lease either job first. Identify the older delivery
    // independently so the lookup has to cross the other execution's file.
    internal string OldestDelivered=>db.Db.Read(c=>(string)Db.Scalar(c,null,"""
        SELECT m.body FROM artifacts f
        JOIN executions e ON f.source='principal:'||e.agent_id||'/exec:'||e.id
        JOIN messages reply ON reply.refs=json_array(f.id)
        JOIN messages m ON e.trigger='message:'||m.id
        WHERE reply.conversation_id=$r ORDER BY reply.seq LIMIT 1
        """,("$r",requestRoom))!);

    internal void Advance(bool peerOnly=false)
    {
        if (peerOnly) db.Execute(owner,"agents.update",new(){["id"]=workerId,["activation"]=new JsonObject {["on_message"]=false}});
        for (int i=1;i<=42;i++) db.Execute(peer,"messages.send",new()
            { ["conversation_id"]=requestRoom, ["body"]="Outro assunto "+i });
    }

    internal void WithdrawWork()=>db.Execute(owner,"grants.revoke",new(){["id"]=workGrant});
    internal void Withdraw() => db.Execute(owner,"grants.revoke",new(){["id"]=readGrant});
    internal void WithdrawCancel()=>db.Execute(owner,"grants.revoke",new(){["id"]=cancelGrant});

    // Check committed effects independently of both the UI and the HTTP response.
    internal bool LoseWorkRead;
    internal int LostReads;
    internal (string Run,string Message,long Sequence) SentWork(string body)=>db.Db.Read(c=>{
        var row=Db.Rows(c,null,"""
            SELECT e.id AS run,m.id AS msg,m.seq FROM messages m
            JOIN executions e ON e.trigger='message:'||m.id
            JOIN idempotency i ON i.principal_id=m.sender_id AND i.command='messages.send'
                AND json_extract(i.result,'$.id')=m.id AND json_extract(i.result,'$.seq')=m.seq
                AND json_extract(i.result,'$.conversation_id')=m.conversation_id
            WHERE m.sender_id=$p AND m.conversation_id=$r AND m.body=$body
            """,("$p",me.PrincipalId),("$r",requestRoom),("$body",body)).Single();
        return ((string)row["run"]!,(string)row["msg"]!,(long)row["seq"]!);
    });
    internal int Queued => ExecutionCount("queued");
    internal int Cancelled => ExecutionCount("cancelled");
    private int ExecutionCount(string state)=>db.Db.Read(c=>Convert.ToInt32(Db.Scalar(c,null,
        "SELECT COUNT(*) FROM executions WHERE state=$state",("$state",state))));
    internal int CancelEffects=>db.Db.Read(c=>Convert.ToInt32(Db.Scalar(c,null,
        "SELECT COUNT(*) FROM exec_log WHERE kind='cancelled'")));
    internal string? StateOf(string body)=>db.Db.Read(c=>Db.Rows(c,null,"""
        SELECT e.state FROM executions e JOIN messages m ON e.trigger='message:'||m.id
        WHERE m.conversation_id=$room AND m.sender_id=$me AND m.body=$body
        """,("$room",requestRoom),("$me",me.PrincipalId),("$body",body)).SingleOrDefault()?["state"] as string);

    internal TaskCompletionSource<bool>? HoldSend;
    internal string? PostedBody;
    internal void JoinNamesake()
    {
        var other=db.Execute(owner,"principals.create_human",new(){["name"]="Clara"})!["id"]!.ToString();
        db.Execute(owner,"conversations.add_participant",new(){["conversation_id"]=chat,["principal_id"]=other});
        Check(other!=peer.PrincipalId && db.Db.Read(c=>Db.Scalar(c,null,
            "SELECT count(*) FROM participants pp JOIN principals p ON p.id=pp.principal_id WHERE pp.conversation_id=$c AND p.name='Clara'",
            ("$c",chat))) is 2L,"two distinct participants with the same display name");
    }

    internal void AddParticipant() => db.Execute(owner,"conversations.add_participant",
        new(){["conversation_id"]=chat,["principal_id"]=lia.PrincipalId});
    internal void Reply(string text) => db.Execute(peer,"messages.send",new(){["conversation_id"]=chat,["body"]=text});
    internal int Count(string body) => db.Execute(me,"messages.list",new(){["conversation_id"]=chat,["limit"]=200})!["items"]!
        .AsArray().Count(r=>r!["body"]!.ToString()==body);

    static Dictionary<string,string> Args(string s) => s.TrimStart('?').Split('&').Select(pair=>pair.Split('=',2))
        .ToDictionary(k=>k[0],k=>WebUtility.UrlDecode(k[1]));

    internal Task<Uri> Browser(Uri target,CancellationToken ct)
    {
        var args=Args(target.Query);
        Visits++;
        Check(target.GetLeftPart(UriPartial.Path)==MaiProfile.Issuer+"/protocol/openid-connect/auth" &&
            args["client_id"]==MaiProfile.Client && args["scope"]=="openid" && args["code_challenge_method"]=="S256"
            && args["redirect_uri"]==MaiProfile.Callback,"browser scope");
        challenge=args["code_challenge"];
        var state=WrongCallback?"wrong":args["state"];
        return Task.FromResult(new Uri($"{MaiProfile.Callback}?code=fixture&state={state}&iss={Uri.EscapeDataString(MaiProfile.Issuer)}"));
    }

    internal static void Check(bool ok,string label) { if(!ok) throw new InvalidOperationException(label); }
    static HttpResponseMessage Json(object result)=> new(HttpStatusCode.OK){Content=JsonContent.Create(result)};
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct)
    {
        if (Offline) throw new HttpRequestException("offline");
        Check(req.RequestUri!.GetLeftPart(UriPartial.Authority)=="https://"+MaiProfile.Host,"unexpected destination");
        var path=req.RequestUri.AbsolutePath;
        if(path.StartsWith("/realms/",StringComparison.Ordinal))
        {
            var args=Args(await req.Content!.ReadAsStringAsync(ct));
            Check(args["client_id"]==MaiProfile.Client,"cross-client");
            if(path.EndsWith("/revoke")) { Revocations++; return Json(new {}); }
            if(args["grant_type"]=="authorization_code")
                Check(Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(args["code_verifier"])))==challenge,"PKCE");
            else { Check(args["refresh_token"]=="local-"+Renewals,"refresh"); Renewals++; }
            var jwt=JsonSerializer.SerializeToUtf8Bytes(new {iss=MaiProfile.Issuer, sub="fixture",client_id=MaiProfile.Client,
                aud=MaiProfile.Audience, azp=MaiProfile.Client});
            return Json(new {access_token="lab."+Base64Url.EncodeToString(jwt)+".fixture",refresh_token="local-"+Renewals,
                expires_in=240,token_type="Bearer"});
        }
        var methods=db.Commands.Values.Where(c=>Platform.IsMessagesCommand(c.Name,true,cancelGrant!=null)).ToList();
        var caps=methods.Select(c=>new {name=c.Name,auth=c.Auth.ToString().ToLowerInvariant(),mode=c.Mode.ToString().ToLowerInvariant()}).ToList();
        if (CreationEnabled)
        {
            caps.Add(new {name="conversations.contacts",auth="self",mode="query"});
            caps.Add(new {name="conversations.create",auth="self",mode="mutate"});
        }
        if(path=="/api/v1/openapi.json") return Json(new {info=new {version="1"},paths=caps.ToDictionary(
            c=>"/api/v1/commands/"+c.name,c=>new {post=new {operationId=c.name.Replace('.','_')}})});
        if (req.Headers.Authorization?.Scheme!="Bearer" || Revoked) return new(HttpStatusCode.Unauthorized);
        if(path=="/api/v1/whoami" && BindingUnavailable) return new(HttpStatusCode.ServiceUnavailable);
        if(path=="/api/v1/whoami") return Json(new {data=new {origin="https://"+MaiProfile.Host+"/",iss=MaiProfile.Issuer,
            sub=WrongSubject?"other":"fixture",client_id=MaiProfile.Client,aud=MaiProfile.Audience,instance_id=Instance,
            you=me.PrincipalId,is_owner=false}});
        if(path=="/api/v1/catalog")
        {
            if (DuplicateDeclaration) caps.Add(new {name="conversations.create",auth="grant",mode="mutate"});
            return Json(new {data=caps,room_opening=CreationEnabled?"room-opening-v1":null,
                mai_reply=httpWorker==null?null:Institution.Server.MaiReplyHttp.Offer(db,me,registration,httpWorker,CheckSession)});
        }
        if(httpWorker!=null && path=="/api/v1/commands/mai.reply") return await SubmitHttp(req,ct);
        if (RosterUnavailable && path=="/api/v1/commands/conversations.list") return new(HttpStatusCode.ServiceUnavailable);
        var command=path.Split('/').Last();
        var key=req.Headers.TryGetValues("Idempotency-Key",out var values)?values.Single():null;
        // Inspect the header before reading the stream. Reading first could populate a missing length.
        var declared=req.Content!.Headers.ContentLength;
        Check(declared is > 0 && declared == (await req.Content.ReadAsByteArrayAsync(ct)).LongLength,
            "Messages v1 must receive the exact command byte length without chunked encoding");
        var args2=await req.Content.ReadFromJsonAsync<JsonObject>(ct);
        if (DenyRoom && command=="messages.list" && args2?["conversation_id"]?.ToString()==chat)
            return new(HttpStatusCode.Forbidden);
        // Opt-in local contract only. Real v1 ExecuteMessages excludes creation.
        // The core performs room creation, membership, history and idempotency.
        if (CreationEnabled && command is "conversations.contacts" or "conversations.create")
        {
            var people=new[] { new {id=peer.PrincipalId,name="Clara",kind="human"},
                new {id=lia.PrincipalId,name="Lia",kind="human"} }.Take(HideContact?1:2).ToArray();
            if(firstProvider!=null) people=[new {id=workerId!,name="Agenda",kind="agent"}];
            if (LargeRoster) people=people.Concat(Enumerable.Range(1,10).Select(i=>
                new {id="p_"+i,name="Pessoa "+i,kind="human"})).ToArray();
            if (command=="conversations.contacts" && ContactOffline) return new(HttpStatusCode.ServiceUnavailable);
            if (command=="conversations.contacts") return Json(new {data=people});
            if (key==null || args2?.Count!=3 || args2["participants"] is not JsonArray {Count:>0} invited ||
                invited.Any(i=>!people.Any(p=>p.id==i!.GetValue<string>()))) return new(HttpStatusCode.Forbidden);
            RoomKeys.Add(key);
            JsonNode? receipt;
            if(openingOrg!=null)
            {
                Check(key.StartsWith("mai-room:") && key.Length==41,"opaque intent");
                try
                {
                    var room=db.OpenParticipantRoomV1(me,openingOrg,"device-A",Guid.ParseExact(key[9..],"N"),
                        args2["title"]!.ToString(),invited.Select(p=>p!.ToString()).ToArray(),(ctx,ids)=>{
                            if(Revoked || WrongSubject || ctx.Actor!=me || !CreationEnabled ||
                                ids.Any(id=>!people.Any(p=>p.id==id))) throw new UnauthorizedAccessException();
                        });
                    if(firstProvider!=null) requestRoom=room;
                    receipt=new JsonObject {["id"]=room};
                }
                catch(UnauthorizedAccessException) { return new(HttpStatusCode.Forbidden); }
                catch(DomainException ex) { return new((HttpStatusCode)ex.Status); }
                if(DropListAfterCreate) RosterUnavailable=true;
            }
            else receipt=db.Execute(me,command,args2,key);
            if(DropCreation) { DropCreation=false; throw new HttpRequestException("lost"); }
            return Json(new {data=receipt});
        }
        Commands++;
        if(command=="messages.list" && args2!["limit"]?.GetValue<int>()==1) SingleRowReads++;
        if(command=="executions.list" && HoldOrders!=null)
        {
            WaitingForOrders=true;
            await HoldOrders.Task.WaitAsync(ct);
        }
        if(command=="messages.send" && HoldSend is {} barrier)
        {
            PostedBody=args2!["body"]!.ToString();
            await barrier.Task.WaitAsync(ct);
        }
        if(command=="executions.cancel") CancelKeys.Add(key??"");
        if(command=="executions.list" && FailReconciliation && CancelKeys.Count>0)
        {
            ReconciliationFailures++;
            throw new HttpRequestException("Reconciliation unavailable");
        }
        JsonNode? result;
        try { result=db.ExecuteMessages(me,command,args2!,key,x=>Check(!Revoked && x.Actor==me,"grant"),deliveries:true); }
        catch (DomainException e) { return new((HttpStatusCode)e.Status); }
        if(command=="executions.list" && LoseWorkRead && result is JsonArray {Count:>0})
        {
            LostReads++;
            throw new HttpRequestException("lost work response");
        }
        if (command=="conversations.list" && DroppedRoom)
        {
            var list=result!.AsArray();
            list.Remove(list.Single(x=>x!["id"]!.ToString()==chat));
        }
        if (command=="messages.list" && args2!["limit"]?.GetValue<int>()==1)
        {
            if(ForgeAnswer && result!["items"]![0]!["sender_kind"]!.ToString()=="agent")
                result["items"]![0]!["body"]="Outra resposta.";
            if(TamperPrompt) result!["items"]![0]!["sender_id"]=peer.PrincipalId;
            if(HideWorkAfterRead) { HideWorkAfterRead=false; WithdrawWork(); }
        }
        if(command=="executions.cancel" && DropCancel)
        {
            DropCancel=false;
            throw new HttpRequestException("Cancellation receipt lost after commit");
        }
        if(command=="artifacts.read")
        {
            FileReads++;
            if(HoldFile!=null) await HoldFile.Task;
            if(BlockAfterFile) { BlockAfterFile=false; WithdrawWork(); }
        }
        if (command=="artifacts.read" && Alter) result!["content"]="Alterado";
        if(command=="messages.send")
        {
            Keys.Add(key!);
            if (OtherReceipt) result!["conversation_id"]="different_room";
            if(Drop) { Drop=false; throw new HttpRequestException("simulated receipt loss"); }
        }
        return Json(new {data=result});
    }

    protected override void Dispose(bool disposing)
    {
        if(disposing && Directory.Exists(dir)) Directory.Delete(dir,true);
        base.Dispose(disposing);
    }
}
