using Mai.Context;
using Mai.Client;

internal static class ContextReadChecks
{
    // Projection only. No provider, session, credential, network or simulated grant.
    internal static void Run()
    {
        var person=new ContextPerson("test","subject","instance","reader");
        var first=new VisibleMission("a","Separar fotos","review","reader",false,[]);
        var next=new VisibleMission("b","Montar álbum","waiting_dependency",null,true,["a"]);
        var work=new ConversationWork(person,"room","org","Ateliê",true,
            [new("reader","Leitora","Integrante")],[first,next]);
        var (_,missions)=ContextConsultation.Project(work);
        Fixture.Check(missions[0].Assignee=="Leitora" && missions[1].HiddenAssignee &&
            missions[1].Person==null && new MissionDependencies(missions).Completed(missions[1])==0,
            "review is pending and hidden assignee stays private");
        void Incomplete(ConversationWork invalid)
        {
            try { ContextConsultation.Project(invalid); }
            catch(InvalidDataException) { return; }
            throw new InvalidOperationException("Unusable snapshot projected");
        }
        using var ended=new CancellationTokenSource();
        var chat=new MessagesBinding(new Uri("https://chat.invalid/"),"test","chat-client","chat-aud","subject","instance","reader");
        var sharedClient=new ContextAuthority(new(new Uri("https://context.invalid/"),chat.ClientId,"read-aud"),
            (_,_)=>throw new InvalidOperationException("Shared client reached session factory"));
        Fixture.Check(sharedClient.Bind(chat,ended.Token)==null,"dedicated management client");
        Incomplete(work with {Missions=[first with {Dependencies=["b"]},next]});
        Incomplete(work with {Complete=false});
        Incomplete(work with {Missions=[next]});
        Incomplete(work with {Missions=[first,first]});
        Incomplete(work with {Members=[work.Members[0],work.Members[0]]});
        Incomplete(work with {Missions=[first with {Responsible="outside"}]});
        Incomplete(work with {Missions=[first,next with {State="ready"}]});
        var (_,updated)=ContextConsultation.Project(work with {
            Missions=[first with {State="done"},next with {State="ready"}]});
        Fixture.Check(new MissionDependencies(updated).Completed(updated[1])==1 &&
            missions[0].State=="review","fresh dependency projection");
        Fixture.Check(typeof(ContextConsultation).GetInterfaces().SequenceEqual([typeof(IOrganizationView)]),
            "context is read-only");
        Console.WriteLine("PASS contextual projection only: visible owner, hidden owner, unique IDs, complete dependencies, review vs done, read-only interface");
    }
}
