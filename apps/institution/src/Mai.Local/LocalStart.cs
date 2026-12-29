using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Execution;
using Institution.Core.Storage;
using Mai.Client;

namespace Mai.Local;

// Explicit opt-in host for a local account. Never updates grants or existing chats.
internal sealed class LocalStart(Platform domain,Actor human,MessagesBinding account,Func<bool> live)
    : IOrganizationStart,IOrganizationActions,IMissionHistory,IInstructionHistory,IMissionResources
{
    private static readonly string[] Required=["organizations.create","memberships.add","conversations.create",
        "organizations.get","missions.read","agents.read"];
    private const string Rooms="""
        SELECT c.id,c.organization_id FROM conversations c
        JOIN organizations o ON o.id=c.organization_id AND o.parent_id IS NULL
        JOIN events e ON e.subject_id=c.id AND e.organization_id=o.id AND e.type='mai.organization.started'
        WHERE e.actor_id=$me AND o.created_by=$me AND c.created_by=$me
        """;
    private bool Matches(MessagesBinding b)=>b==account && b.PrincipalId==human.PrincipalId &&
        human.Kind=="human" && !human.IsOwner && live();

    private bool Available(Ctx x,MessagesBinding b)=>Matches(b) &&
        Db.Scalar(x.C,x.Tx,"SELECT value FROM settings WHERE key='instance.id'") as string==b.InstanceId &&
        Db.Scalar(x.C,x.Tx,Rooms,("$me",human.PrincipalId))==null &&
        Db.Scalar(x.C,x.Tx,"SELECT 1 FROM triggers WHERE kind='event' AND enabled=1 LIMIT 1")==null &&
        Required.All(action=>Authz.Find(x.C,x.Tx,domain.Clock,human.PrincipalId,action,null)
            is {Scope:"instance",RequiresApproval:false,ParentId:null} g && g.Action==action &&
            Db.Scalar(x.C,x.Tx,"SELECT limits FROM grants WHERE id=$g",("$g",g.Id)) as string=="{}");

    public bool CanStart(MessagesBinding b)=>domain.Db.Read(c=>{
        using var tx=c.BeginTransaction(deferred:true);
        return Available(new Ctx(domain,human,c,tx),b);
    });

    public Task<string> StartAsync(MessagesBinding b,string name,CancellationToken ct)=>Task.Run(()=>{
        if(!Creation.Printable(name,80)) throw new InvalidDataException();
        var room=domain.Db.Write((c,tx)=>{
            var x=new Ctx(domain,human,c,tx);
            if(!Available(x,b)) throw new UnauthorizedAccessException();
            string Run(string action,string? scope,JsonObject args)
            {
                ct.ThrowIfCancellationRequested();
                var def=domain.Commands[action];
                JsonSchema.Validate(def.Schema,args,"args");
                if(def.Mode!=Mode.Mutate || (action=="conversations.create"?def.Auth!=Auth.Self:
                    def.Auth!=Auth.Grant || def.Target?.Invoke(c,tx,args)!=scope)) throw new UnauthorizedAccessException();
                Authz.Require(c,tx,domain.Clock,human,action,scope);
                var id=def.Handler(x,args)!["id"]!.ToString();
                Journal.Audit(c,tx,domain.Clock,human,action,scope,new JsonObject{["target"]=id},"ok");
                return id;
            }
            var org=Run("organizations.create",null,new(){["name"]=name});
            Run("memberships.add",org,new(){["organization_id"]=org,["principal_id"]=human.PrincipalId});
            var chat=Run("conversations.create",org,new(){["organization_id"]=org,["title"]=name,
                ["kind"]="group",["participants"]=new JsonArray()});
            x.Event("mai.organization.started",chat,org,new JsonObject());
            ct.ThrowIfCancellationRequested();
            if(!Matches(b)) throw new UnauthorizedAccessException();
            return chat;
        });
        domain.NotifyEvents();
        return room;
    },ct);

    private string? Resolve(MessagesBinding b,string chat)=>Matches(b)?domain.Db.Read(c=>
        Db.Row(c,null,Rooms+" AND c.id=$room",("$me",human.PrincipalId),("$room",chat))?["organization_id"] as string):null;
    private LocalOrganization Board(MessagesBinding b,string chat)=>new(domain,human,account,chat,
        Resolve(b,chat)??throw new UnauthorizedAccessException(),live,localRoot:true);
    public bool Supports(MessagesBinding b,string chat)=>Resolve(b,chat)!=null;
    public Task<InstructionRevision[]> InstructionsAsync(MessagesBinding b,string chat,OrgProfile profile,CancellationToken ct)=>
        Board(b,chat).InstructionsAsync(b,chat,profile,ct);
    public Task<OrgView> ReadAsync(MessagesBinding b,string chat,CancellationToken ct)=>Board(b,chat).ReadAsync(b,chat,ct);
    public Task<OrgView> ReadResourcesAsync(MessagesBinding b,string chat,string mission,CancellationToken ct)=>
        Board(b,chat).ReadResourcesAsync(b,chat,mission,ct);
    public Task<OrgView> ReadGuidanceAsync(MessagesBinding b,string chat,string mission,CancellationToken ct)=>
        Board(b,chat).ReadGuidanceAsync(b,chat,mission,ct);
    public Task<OrgView> ReadHistoryAsync(MessagesBinding b,string chat,string mission,CancellationToken ct)=>
        Board(b,chat).ReadHistoryAsync(b,chat,mission,ct);
    public Task<OrgReceipt> ApplyAsync(MessagesBinding b,string chat,OrgChange change,CancellationToken ct)=>
        Board(b,chat).ApplyAsync(b,chat,change,ct);
    public Task<byte[]> CaptureAsync(MessagesBinding b,string chat,string mission,string hash,CancellationToken ct)=>
        Board(b,chat).CaptureAsync(b,chat,mission,hash,ct);
}
