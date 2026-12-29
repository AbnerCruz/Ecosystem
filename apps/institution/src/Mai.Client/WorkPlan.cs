using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mai.Client;

// Personal work on this device, not an organization's remote command queue.
// There is deliberately no principal, grant, provider, tool, budget or send path
// in this schema. Only the bound human can record their own work here.
internal sealed class PlanError(string reason) : Exception(reason);

internal sealed record ProfileRevision(string Name,string Brief);
internal sealed record SuggestedRole(Guid Id,bool Agent,ProfileRevision[] History)
{
    [JsonIgnore] internal ProfileRevision Current=>History[^1];
}

internal enum Step { Ready, Underway, Blocked, Review, Accepted, Cancelled }
internal sealed record ReviewEntry(string Result,string Evidence,string? Correction=null);
internal sealed record Mission(Guid Id,string Title,string Acceptance,Guid? Suggested,int Revision,
    Guid[] Needs,Step State=Step.Ready,string? Obstacle=null,ReviewEntry[]? Attempts=null)
{
    [JsonIgnore] internal bool Closed=>State is Step.Accepted or Step.Cancelled;
}

internal sealed record WorkPlan(string Name,SuggestedRole[] Team,Mission[] Missions)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool FromFile {get;init;}
    internal static WorkPlan Create(string name)=>new(Text(name,80),[],[]);
    internal Mission Find(Guid id)=>Missions.SingleOrDefault(m=>m.Id==id) ??
        throw new PlanError("A missão não está neste plano.");
    internal SuggestedRole Role(Guid id)=>Team.SingleOrDefault(p=>p.Id==id) ??
        throw new PlanError("Esse perfil não está nesta equipe.");
    internal IEnumerable<Mission> Waiting(Mission m)=>m.Needs.Select(Find).Where(x=>x.State!=Step.Accepted);

    private static string Text(string? input,int max)
    {
        if (input==null || !Creation.Printable(input.Trim(),max))
            throw new PlanError("Preencha os campos sem quebras de linha ou caracteres invisíveis.");
        return input.Trim();
    }

    internal WorkPlan Configure(Guid? id,bool agent,string name,string brief)
    {
        var next=new ProfileRevision(Text(name,60),Text(brief,600));
        if (Team.Any(p=>p.Id!=id && string.Equals(p.Current.Name,next.Name,StringComparison.OrdinalIgnoreCase)) ||
            string.Equals(next.Name,"Você",StringComparison.OrdinalIgnoreCase))
            throw new PlanError("Use outro nome para distinguir os perfis.");
        if (id is not {} key)
            return (this with {Team=[..Team,new(Guid.NewGuid(),agent,[next])]}).Checked();
        var person=Role(key);
        if (person.Agent!=agent) throw new PlanError("O tipo de perfil não pode mudar.");
        if (next==person.Current) return this;
        return (this with {Team=Team.Select(p=>p.Id==key ? p with {History=[..p.History,next]} : p).ToArray()}).Checked();
    }

    internal WorkPlan Define(Guid? id,string title,string acceptance,Guid? suggested,Guid[] dependencies)
    {
        var item=new Mission(id??Guid.NewGuid(),Text(title,100),Text(acceptance,300),suggested,
            suggested is {} who ? Role(who).History.Length : 0,[..dependencies]);
        if (Missions.Any(m=>m.Id!=id && string.Equals(m.Title,item.Title,StringComparison.OrdinalIgnoreCase)))
            throw new PlanError("Já existe uma missão com esse título.");
        if (dependencies.Any(key=>Find(key).State==Step.Cancelled))
            throw new PlanError("Retire a dependência cancelada antes de salvar.");
        if (id is not {} key) return (this with {Missions=[..Missions,item]}).Checked();
        if (Find(key).State!=Step.Ready) throw new PlanError("Só é possível editar antes de começar.");
        return Replace(item);
    }

    internal WorkPlan Move(Guid id, Step next,string? note=null,string? proof=null)
    {
        var m=Find(id);
        if (m.Closed) throw new PlanError("Esta missão já foi encerrada.");
        if (next==Step.Cancelled) return Replace(m with {State=next,Obstacle=null});
        if (Waiting(m).Any()) throw new PlanError("Conclua as dependências primeiro.");
        if (m.Suggested!=null) throw new PlanError("Assuma a missão para trabalhar nela neste aparelho.");
        var attempts=m.Attempts??[];
        if (m.State==Step.Review && next==Step.Underway && attempts.Length>=30)
            throw new PlanError("O histórico já tem 30 entregas. A revisão foi mantida.");
        var changed=(m.State,next) switch
        {
            (Step.Ready or Step.Blocked,Step.Underway)=>m with {Obstacle=null},
            (Step.Underway,Step.Blocked)=>m with {Obstacle=Text(note,250)},
            (Step.Underway,Step.Review)=>m with {Attempts=[..attempts,new(Text(note,500),Text(proof,300))]},
            (Step.Review,Step.Underway)=>m with {Attempts=[..attempts[..^1],attempts[^1] with {Correction=Text(note,250)}]},
            (Step.Review,Step.Accepted)=>m,
            _=>throw new PlanError("A etapa da missão mudou. Confira o andamento.")
        };
        return Replace(changed with {State=next});
    }

    private WorkPlan Replace(Mission item)=>
        (this with {Missions=Missions.Select(m=>m.Id==item.Id ? item : m).ToArray()}).Checked();

    internal WorkPlan Checked()
    {
        void Need(bool valid)
        {
            if (!valid) throw new PlanError("Revise os dados e o tamanho do plano.");
        }
        Need(Name==Text(Name,80) && Team.Length<=24 && Missions.Length<=60);
        var ids=new HashSet<Guid>{Guid.Empty};
        foreach(var p in Team)
        {
            Need(ids.Add(p.Id) && p.History.Length is >0 and <=32);
            foreach(var v in p.History) Need(v.Name==Text(v.Name,60) && v.Brief==Text(v.Brief,600));
        }
        var path=new HashSet<Guid>();
        var done=new HashSet<Guid>();
        void Visit(Mission m)
        {
            if (done.Contains(m.Id)) return;
            if (!path.Add(m.Id)) throw new PlanError("Dependência circular. Retire uma das etapas ligadas.");
            foreach(var key in m.Needs) Visit(Find(key));
            path.Remove(m.Id);
            done.Add(m.Id);
        }
        foreach(var m in Missions)
        {
            Need(ids.Add(m.Id) && m.Title==Text(m.Title,100) && m.Acceptance==Text(m.Acceptance,300) &&
                m.Needs.Distinct().Count()==m.Needs.Length && Enum.IsDefined(m.State));
            Visit(m);
            if (m.Suggested is {} role)
                Need(m.Revision>0 && m.Revision<=Role(role).History.Length && m.State is Step.Ready or Step.Cancelled);
            else Need(m.Revision==0);
            if (m.State is not (Step.Ready or Step.Cancelled)) Need(!Waiting(m).Any());
            Need(m.State==Step.Blocked ? m.Obstacle==Text(m.Obstacle,250) : m.Obstacle==null);
            var entries=m.Attempts??[];
            Need(entries.Length<=30 && (m.State!=Step.Ready || entries.Length==0));
            if(m.State is Step.Review or Step.Accepted) Need(entries.Length>0 && entries[^1].Correction==null);
            for(int i=0;i<entries.Length;i++)
            {
                var e=entries[i];
                Need(e.Result==Text(e.Result,500) && e.Evidence==Text(e.Evidence,300));
                if(e.Correction!=null) Need(e.Correction==Text(e.Correction,250));
                else Need(i==entries.Length-1 && m.State is Step.Review or Step.Accepted or Step.Cancelled);
            }
        }
        return this;
    }
}

internal sealed partial class DraftBook
{
    private Dictionary<string,WorkPlan> _plans=new();
    // The session plan has no room identifier and survives changes to the roster.
    private WorkPlan? _soloPlan;
    internal bool HasPlans=>_soloPlan!=null || _plans.Count>0;
    internal WorkPlan? Plan(string? room)=>room==null?_soloPlan:_plans.GetValueOrDefault(room);

    internal void CommitPlan(string? room,WorkPlan? original,WorkPlan next)
    {
        if (_items==null || !ReferenceEquals(Plan(room),original))
            throw new PlanError("O plano mudou. Volte e abra novamente.");
        next.Checked();
        var changed=room==null?_plans:new Dictionary<string,WorkPlan>(_plans){[room]=next};
        var solo=room==null?next:_soloPlan;
        if (JsonSerializer.SerializeToUtf8Bytes(changed).Length+
            (solo==null?0:JsonSerializer.SerializeToUtf8Bytes(solo).Length)>256*1024)
            throw new PlanError("Limite de planos no aparelho atingido.");
        var previous=_soloPlan;
        _soloPlan=solo;
        try { Write(_items,Bookmarks,_positions,_pins,changed); }
        catch { _soloPlan=previous; throw; }
        _plans=changed;
    }
}
