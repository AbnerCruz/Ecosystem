namespace Mai.Client;

// Direct requirements determine readiness. A subtask alone never blocks its parent.
internal sealed class MissionDependencies
{
    private readonly Dictionary<string,OrgMission> _byId;
    private readonly ILookup<string,OrgMission> _waiting;

    internal MissionDependencies(OrgMission[] missions)
    {
        _byId=missions.ToDictionary(m=>m.Id);
        _waiting=missions.Where(m=>!m.Closed()).SelectMany(m=>Pending(m).Select(id=>(id,m)))
            .ToLookup(pair=>pair.id,pair=>pair.m);
    }

    private IEnumerable<string> Pending(OrgMission m)=>m.Dependencies.Where(id=>_byId.GetValueOrDefault(id)?.State!="done");
    internal int Completed(OrgMission m)=>m.Dependencies.Length-Pending(m).Count();
    internal int Waiting(OrgMission m)=>_waiting[m.Id].Count();
    internal bool First(OrgMission m)=>!m.Closed() && Waiting(m)>0 && !Pending(m).Any();

    // Cycle prevention includes closed nodes as well. A path explains each omission.
    internal Dictionary<string,OrgMission> Successors(OrgMission mission)
    {
        var edges=_byId.Values.SelectMany(m=>m.Dependencies.Select(id=>(id,m))).ToLookup(x=>x.id,x=>x.m);
        var previous=new Dictionary<string,OrgMission>();
        var queue=new Queue<OrgMission>();
        queue.Enqueue(mission);
        while(queue.TryDequeue(out var current))
            foreach(var next in edges[current.Id])
                if(next!=mission && previous.TryAdd(next.Id,current)) queue.Enqueue(next);
        return previous;
    }

    internal static string Chain(OrgMission step,Dictionary<string,OrgMission> next,bool reverse=false)
    {
        var names=new List<string>{step.Title};
        while(next.TryGetValue(step.Id,out var following))
        {
            names.Add(following.Title);
            step=following;
        }
        if(reverse) names.Reverse();
        return string.Join(" → ",names);
    }

    // One shortest route to each cause. Shared upstream work appears only once.
    internal IEnumerable<(OrgMission Cause,string Path)> Upstream(OrgMission mission)
    {
        var next=new Dictionary<string,OrgMission>();
        var queue=new Queue<OrgMission>();
        queue.Enqueue(mission);
        while(queue.TryDequeue(out var step))
        {
            if(step!=mission && (step.Lost() || step.State=="blocked" || !Pending(step).Any()))
            {
                if(next[step.Id]!=mission) yield return (step,Chain(next[step.Id],next));
                continue;
            }
            foreach(var id in Pending(step))
                if(id!=mission.Id && _byId.TryGetValue(id,out var before) && next.TryAdd(id,step)) queue.Enqueue(before);
        }
    }
}
