namespace Mai.Context;

// Application boundary, not a wire format. The separately reviewed host supplies
// an authenticated, read-only session. No Messages token or command API crosses it.
internal interface IContextSession
{
    ContextPolicy Policy {get;}
    ContextPerson Viewer {get;}
    CancellationToken Ended {get;}
    Task<ConversationWork> ReadAsync(string room,CancellationToken ct);
}

// Owned by institution. A complete read model only, without transport or administrative commands.
internal sealed record ContextPerson(string Issuer,string Subject,string Instance,string Participant);
internal sealed record ContextPolicy(Uri Origin,string Client,string Audience);
internal sealed record VisibleMember(string Id,string Name,string Role);
internal sealed record VisibleMission(string Id,string Title,string State,string? Responsible,
    bool HiddenResponsible,string[] Dependencies);
internal sealed record ConversationWork(ContextPerson Viewer,string Room,string OrganizationId,
    string Name,bool Complete,VisibleMember[] Members,VisibleMission[] Missions)
{
    internal void Validate()
    {
        static void Require(bool condition)
        {
            if(!condition) throw new InvalidDataException("Consulta incompleta ou inconsistente.");
        }
        static bool Id(string value)=>!string.IsNullOrWhiteSpace(value) && value==value.Trim();
        Require(Complete && Id(OrganizationId) && Id(Room) && !string.IsNullOrWhiteSpace(Name) &&
            Members.Length is >0 and <=100);
        var names=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var member in Members)
            Require(Id(member.Id) && !string.IsNullOrWhiteSpace(member.Name) &&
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
