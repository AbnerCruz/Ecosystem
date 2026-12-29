using Institution.Core;
using Institution.Server;
using Mai.Client;
using Mai.Context;

internal sealed partial class Fixture
{
    private string createGrant="";
    private bool revised;
    internal int Dispatches;
    internal bool OfflineCreation;
    internal void WithdrawCreation()=>db.Execute(owner,"grants.revoke",new(){["id"]=createGrant});
    private ResponseLoss? loss;
    internal void IssueCreateGrant() => createGrant=db.Execute(owner,"grants.create",new(){
        ["subject_id"]=me.PrincipalId,["action"]="missions.create",["scope"]="org:"+boardOrg})!["id"]!.ToString();

    internal IOrganizationView? CreationBoard(MessagesBinding binding,CancellationToken ended)
    {
        var (config,auth)=TestReader(binding,ended);
        var reader=ContextQuery.Open(db,config,auth)!;
        // Synthetic participant in the existing lab. Only the response is dropped.
        loss=new ResponseLoss(this,reader.ForCreation(orgRoom,boardOrg,()=>me,
            ()=>revised ? auth.Bound with { BindingRevision=2 } : auth.Bound,ended)) { First=loss?.First??default, Receipt=loss?.Receipt };
        return new ContextAuthority(config.Policy,(_,_)=>loss).Bind(binding,ended);
    }

    private sealed class ResponseLoss(Fixture lab,IOpenMissionSession server) : IOpenMissionSession
    {
        public ContextPolicy Policy=>server.Policy;
        public ContextPerson Viewer=>server.Viewer;
        public CancellationToken Ended=>server.Ended;
        public Task<ConversationWork> ReadAsync(string room,CancellationToken ct)=>server.ReadAsync(room,ct);
        public Task<bool> CanCreateAsync(ConversationWork work,CancellationToken ct)=>server.CanCreateAsync(work,ct);
        internal Guid First;
        internal string? Receipt;
        public async Task<string> CreateAsync(string room,Guid intent,string title,CancellationToken ct)
        {
            lab.Dispatches++;
            if(lab.OfflineCreation) throw new IOException();
            var id=await server.CreateAsync(room,intent,title,ct);
            if(Receipt==null) { First=intent; Receipt=id; throw new IOException("response lost"); }
            Check(intent==First && id==Receipt,"same intent and receipt");
            return id;
        }
    }

    internal async Task VerifyRestored(string title)
    {
        var work=await loss!.ReadAsync(orgRoom,default);
        Check(work.Missions.Length==3 && work.Missions.Single(m=>m.Title==title).Id==loss.Receipt &&
            Queued==0 && Dispatches==3,"original mission only");
    }

    internal async Task CheckOpenMission(string title)
    {
        var channel=loss!;
        var work=await channel.ReadAsync(orgRoom,default);
        var created=work.Missions.Single(m=>m.Title==title);
        Check(created.Id==channel.Receipt && created.Responsible==null && created.State=="open" &&
            work.Missions.Length==3 && Queued==0,"one open mission without execution");
        Task<string> Retry(string text)=>channel.CreateAsync(orgRoom,channel.First,text,default);
        await Task.WhenAll(Retry(title),Retry(title));
        try { await Retry("Outra missão"); throw new Exception("conflicting title accepted"); }
        catch(DomainException e) when(e.Code=="idempotency_conflict") { }
        revised=true;
        try { await channel.CreateAsync(orgRoom,Guid.NewGuid(),"Outra missão",default); throw new Exception("stale binding"); }
        catch(UnauthorizedAccessException) { }
        revised=false;
        db.Execute(owner,"grants.revoke",new(){["id"]=createGrant});
        try { await Retry(title); throw new Exception("receipt after withdrawal"); }
        catch(DomainException e) when(e.Code=="forbidden") { }
        catch(UnauthorizedAccessException) { }
        Check((await channel.ReadAsync(orgRoom,default)).Missions.Length==3 && Queued==0,"read preserved");
    }
}
