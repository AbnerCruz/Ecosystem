namespace Mai.Context;

// Application boundary, not a wire format. The separately reviewed host supplies
// an authenticated, read-only session. No Messages token or command API crosses it.
internal interface IContextSession
{
    ContextPolicy Policy {get;}
    ContextPerson Viewer {get;}
    CancellationToken Ended {get;}
    Task<ConversationWork> ReadAsync(string room,CancellationToken ct);
    Task<ConversationWork> ProfileAsync(string room,string agent,CancellationToken ct)=>ReadAsync(room,ct);
    Task<ConversationWork> ResultAsync(string room,string mission,CancellationToken ct) =>
        throw new NotSupportedException();
    Task<ConversationWork> GuidanceAsync(string room,string mission,CancellationToken ct) =>
        throw new NotSupportedException();
}

// Owned by institution. A complete read model only, without transport or administrative commands.
internal sealed record ContextPerson(string Issuer,string Subject,string Instance,string Participant);
internal sealed record ContextPolicy(Uri Origin,string Client,string Audience);
// Exact configured queries only. No patterns, custom names or runtime authorization.
internal sealed record AgentQueries(bool Mission,bool Missions,bool Organization,bool Agent);
internal sealed record AgentSetup(bool Active, bool HasProvider, bool Automatic, int MaxSteps)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public AgentQueries? Queries {get;init;}
    // Scoped comparison only. Never authorizes assignment.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Compare {get;init;}
}
internal sealed record RunObservation(string State, string? Updated, string? Block);
internal sealed record VisibleMember(string Id,string Name,string Role)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public AgentSetup? Agent {get;init;}
    // A read-time hint only. No assignment or execution authority is transferred.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool HumanCandidate {get;init;}
}
internal sealed record ResultPart(string Item,long Round,string Result,string Evidence,bool HasImage,bool Accepted);
internal sealed record GuidanceRevision(long Number,string Text,string? Author,string? At);
internal sealed record VisibleMission(string Id,string Title,string State,string? Responsible,
    bool HiddenResponsible,string[] Dependencies)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long Version {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public RunObservation? Run {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool HasGuidance {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public GuidanceRevision[]? Guidance {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool HasResult {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ResultPart[]? Parts {get;init;}
}
internal sealed record ConversationWork(ContextPerson Viewer,string Room,string OrganizationId,
    string Name,bool Complete,VisibleMember[] Members,VisibleMission[] Missions)
{
    // Never trusted from a response. Set only after assembling a complete roster.
    internal bool AssembledRoster {get;init;}
    internal void Validate()
    {
        static void Require(bool condition)
        {
            if(!condition) throw new InvalidDataException("Consulta incompleta ou inconsistente.");
        }
        static bool Id(string value)=>!string.IsNullOrWhiteSpace(value) && value==value.Trim();
        Require(Complete && Id(OrganizationId) && Id(Room) && !string.IsNullOrWhiteSpace(Name) &&
            Members.Length>0 && (AssembledRoster || Members.Length<=100));
        var names=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var member in Members)
            Require((member.Agent==null || !member.HumanCandidate && member.Agent.MaxSteps>0) && Id(member.Id) && !string.IsNullOrWhiteSpace(member.Name) &&
                !string.IsNullOrWhiteSpace(member.Role) && names.TryAdd(member.Id,member.Name));
        Require(names.ContainsKey(Viewer.Participant));
        var byId=new Dictionary<string,VisibleMission>(StringComparer.Ordinal);
        foreach(var m in Missions)
            Require(Id(m.Id) && byId.TryAdd(m.Id,m) && !string.IsNullOrWhiteSpace(m.Title) &&
                m.State is ("open" or "ready" or "waiting_dependency" or "in_progress" or "waiting_approval" or
                    "blocked" or "failed" or "review" or "done" or "cancelled") &&
                (m.Responsible==null || !m.HiddenResponsible && names.ContainsKey(m.Responsible)));
        var remaining=new Dictionary<string,int>(StringComparer.Ordinal);
        var dependents=new Dictionary<string,List<string>>(StringComparer.Ordinal);
        var queue=new Queue<string>();
        foreach(var m in Missions)
        {
            if(m.Run is {} run)
            {
                Require(Members.Any(p=>p.Id==m.Responsible && p.Agent!=null));
                Require(run.State=="none" ? run.Updated==null && run.Block==null :
                    DateTimeOffset.TryParse(run.Updated,out _) && run.State is
                        "running" or "acquired" or "queued" or "waiting" or "completed" or "failed" or "cancelled" or "unconfirmed");
            }
            if(m.Parts is {} parts)
            {
                Require(m.HasResult && m.State is "review" or "done" && m.Responsible!=null && m.Version>0 &&
                    parts.Length>0 && parts.DistinctBy(p=>(p.Item,p.Round)).Count()==parts.Length &&
                    parts.All(p=>p.Round>0 && p.Item.Length is >0 and <=48 &&
                        p.Result.Length is >0 and <=500 && p.Evidence.Length is >0 and <=300));
                foreach(var group in parts.GroupBy(p=>p.Item))
                    Require(group.Count(p=>p.Accepted)==(m.State=="done"?1:0));
            }
            if(m.Guidance is {} revisions)
            {
                Require(m.HasGuidance && revisions.Length is >0 and <=6);
                for(int i=0;i<revisions.Length;i++)
                {
                    var v=revisions[i];
                    Require(v.Number>0 && (i==0 || revisions[i-1].Number-1==v.Number) && v.Text.Length<=50000 &&
                        (v.Author==null || names.ContainsKey(v.Author)) && (v.At==null || DateTimeOffset.TryParse(v.At,out _)));
                }
            }
            Require(m.Dependencies.Distinct().Count()==m.Dependencies.Length &&
                m.Dependencies.All(id=>id!=m.Id && byId.ContainsKey(id)));
            if(m.State=="ready") Require(m.Dependencies.All(id=>byId[id].State=="done"));
            remaining.Add(m.Id,m.Dependencies.Length);
            if(m.Dependencies.Length==0) queue.Enqueue(m.Id);
            foreach(var id in m.Dependencies)
            {
                if(!dependents.TryGetValue(id,out var next)) dependents[id]=next=[];
                next.Add(m.Id);
            }
        }
        int visited=0;
        while(queue.TryDequeue(out var id))
        {
            visited++;
            if(dependents.TryGetValue(id,out var next))
                foreach(var child in next)
                    if(--remaining[child]==0) queue.Enqueue(child);
        }
        Require(visited==Missions.Length);
    }
}

// Optional, host-bound command capability. Neither the HTTP reader nor Messages
// implements it. The host fixes the participant and scope before rendering the form.
internal interface IOpenMissionSession : IContextSession
{
    Task<bool> CanCreateAsync(ConversationWork work, CancellationToken ct);
    Task<string> CreateAsync(string room, Guid intent, string title, CancellationToken ct);
}

internal sealed record MissionRename(string Mission, long Version, string Title);
internal interface IRenameSession : IContextSession
{
    Task<bool> CanRenameAsync(ConversationWork work, CancellationToken ct);
    Task<string> RenameAsync(string room, Guid key, MissionRename change, CancellationToken ct);
}

internal sealed record HumanAssignment(string Mission, string Person, long Version);
internal interface IHumanAssignmentSession : IContextSession
{
    Task<bool> CanAssignAsync(ConversationWork work, CancellationToken ct);
    Task<string> AssignAsync(string room, Guid key, HumanAssignment choice, CancellationToken ct);
}
