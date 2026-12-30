using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using static Mai.Client.Elements;

namespace Mai.Client;

// Optional, separate authority. Never synthesize these rows from participants,
// the personal plan or labels in a message.
internal sealed record OrgMember(string Id,string Name,string Role,bool LocalOnly=false,bool HumanCandidate=false,Mai.Context.AgentSetup? Agent=null);
internal sealed record OrgMission(string Id,string Title,string Acceptance,string State,string Assignee,string[] Dependencies,long Version,string? Person,bool HiddenAssignee,int Priority,string Instructions,string? Reason=null,string? Previous=null,string? Due=null,string? Updated=null,long ClosedSequence=0,string? Parent=null,Mai.Context.RunObservation? Observation=null,bool HasGuidance=false,bool HasResult=false);
internal sealed record OrgView(MessagesBinding Binding,string Room,string Name,OrgMember[] People,OrgMission[] Missions,OrgControls? Controls,OrgActivity[]? Activity=null,ResourcePlan[]? Plans=null,MissionRun[]? Runs=null)
{
    internal Mai.Context.ResultPart[]? ResultParts {get;init;}
    internal Mai.Context.GuidanceRevision[]? Guidance {get;init;}
    internal Mai.Context.IRenameSession? Renames {get;init;}
    internal Mai.Context.IHumanAssignmentSession? Assignments {get;init;}
    internal OpenMission? Proposal { get; init; }
}

internal interface IOrganizationView
{
    Task<OrgView> ReadGuidanceAsync(MessagesBinding binding,string room,string mission,CancellationToken ct)=>
        throw new NotSupportedException();
    bool Supports(MessagesBinding binding,string room);
    Task<OrgView> ReadAsync(MessagesBinding binding,string room,CancellationToken ct);
}

// Supplied only by the reviewed host. The factory selects a session adapter
// without I/O. It receives neither a bearer token nor a general command client.
// The adapter owns its authorization and must stop when the inbox ends.
internal delegate IOrganizationView? ManagementFactory(MessagesBinding account,CancellationToken ended);

internal sealed partial class MessagesInbox
{
    internal IOrganizationView? ManagementAdapter {get;private set;}
    internal void ResolveManagement(ManagementFactory? factory)
    {
        if(ManagementAdapter is ContextConsultation previous && previous.Revoked.IsCancellationRequested)
            ManagementAdapter=null;
        if(factory==null || ManagementAdapter!=null || Ended.IsCancellationRequested) return;
        try { ManagementAdapter=factory(BoundAccount,Ended); }
        catch(Exception e) when(e is not OutOfMemoryException) { ManagementAdapter=null; }
    }
}

public sealed partial class MainView
{
    internal ManagementFactory? Management {get;init;}
    internal IOrganizationView? Organization=>_inbox?.ManagementAdapter;
    private IOrganizationStart? CreationFor(MessagesInbox inbox)
    {
        try
        {
            return inbox.ManagementAdapter is IOrganizationStart start &&
                start.CanStart(inbox.BoundAccount)?start:null;
        }
        catch(Exception e) when(e is not OutOfMemoryException) { return null; }
    }
}

internal sealed partial class ThreadView
{
    private Action? _cancelChoice;
    private Mai.Context.MissionRename? _renameCheck, _renameDraft;
    private string? _compareMission;
    private string _agentFilter="";
    // Keep only navigation and filter state. Re-read both views under current authority.
    private (string[] Path,string? Comparison)? _profileOrigin;
    private static bool SameLabel(string left,string right)
    {
        static string Clean(string s)=>string.Join(" ",s.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries));
        return System.Globalization.CultureInfo.GetCultureInfo("pt-BR").CompareInfo.Compare(Clean(left),Clean(right),
            System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace)==0;
    }

    private static string MemberName(OrgMember person,OrgMember[] directory)=>
        directory.Any(other=>other.Id!=person.Id && SameLabel(person.Name,other.Name))
            ? person.Name+" · "+person.Role : person.Name;

    private static bool Ambiguous(OrgMember person,OrgMember[] directory)=>directory.Any(other=>
        other.HumanCandidate && other.Id!=person.Id && SameLabel(person.Name,other.Name) && SameLabel(person.Role,other.Role));

    private void InspectAgent(string id,string? comparison=null)
    {
        _profileOrigin=(_path.ToArray(),comparison);
        _path.Clear();
        _members=_agentProfile=true;
        _personId=id;
    }
    private (string Mission,string Person,long Version)? _assignmentCheck;
    private Grid? _board;
    private CancellationTokenRegistration _contextEnd;
    private CancellationTokenSource? _review;
    private OrgView? _snapshot;
    private bool _timeline, _guidance, _resultView;
    private readonly Stack<string> _path=new();
    private bool _members, _agentProfile;
    private string? _teamId,_personId;
    private bool _allWork;
    private string? _roleId;
    private string _peopleQuery="";
    private int _directoryStart;
    private readonly Dictionary<(string? Unit,string? Person,bool All),MissionBrowser> _browsers=new();
    private DateOnly _boardDay;
    private static string PriorityLabel(int priority)=>priority switch
    {
        0=>"Normal",50=>"Alta",100=>"Urgente",_=>$"Prioridade {priority}"
    };

    private readonly StackPanel _managementEntry=new();
    private bool SupportsManagement()
    {
        try
        {
            return !_inbox.Ended.IsCancellationRequested && _inbox.Entries.Any(e=>e.Id==_room) &&
                _host.Organization?.Supports(_inbox.BoundAccount,_room)==true;
        }
        catch(Exception e) when(e is not OutOfMemoryException) { return false; }
    }

    private void OrganizationEntry(bool resolve=true)
    {
        _managementEntry.Children.Clear();
        if(resolve) _inbox.ResolveManagement(_host.Management);
        if(!SupportsManagement())
        {
            var why=Label(_host.Organization is ContextConsultation { Revoked.IsCancellationRequested:true } ?
                "O acesso à gestão foi encerrado. A conversa continua disponível." : _host.Organization==null?
                "Gestão indisponível nesta sessão. O plano pessoal fica neste aparelho e não inicia execuções.":
                "Sem organização acessível nesta conversa. O plano pessoal é privado.",15,Muted,wrap:true);
            why.Name="ManagementUnavailable";
            AutomationProperties.SetLiveSetting(why,AutomationLiveSetting.Polite);
            _managementEntry.Children.Add(why);
            return;
        }
        var open=ActionButton("OrgOpen","Organização");
        open.Background=Brushes.White;
        open.HorizontalAlignment=HorizontalAlignment.Stretch;
        open.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        open.Content=Row("*,Auto",Label("Organização",16,bold:true),Glyph("M9 5 L16 12 L9 19",Muted,16));
        open.Click+=async (_,_)=>{
            if (_board!=null || _planner!=null || _disposed || !_ready || !_host.InForeground || !_info.IsVisible) return;
            await OpenOrganization();
        };
        _managementEntry.Children.Add(open);
    }

    private void CloseBoard()
    {
        if (_board==null) return;
        _directBoard=false;
        _cancelChoice=null;
        _assignmentCheck=null;
        _contextEnd.Dispose();
        StoreReviewDrafts();
        _draftsChanged=false;
        _editing=null;
        _orgNotice=null;
        _orgSave?.Cancel();
        _orgSave=null;
        _review?.Cancel();
        _review=null;
        _snapshot=null;
        _path.Clear(); _resultView=_guidance=_timeline=false; _resources=false;
        _compareMission=null; _renameCheck=_renameDraft=null;
        _profileOrigin=null; _agentFilter=""; _members=false; _peopleQuery=""; _directoryStart=0; _allWork=false; _teamId=_personId=null;
        _browsers.Clear();
        _info.Children.Remove(_board);
        _reviewDrafts.Clear();
        _board=null;
        _info.Children[0].IsVisible=true;
    }

    private void BoardBack()
    {
        if (_orgSave!=null) return;
        if(_cancelChoice is {} cancel) { cancel(); return; }
        if(_board?.Children.LastOrDefault()?.Name is "OrgEvidencePage" or "AuthorChoices")
        {
            _board.Children.RemoveAt(_board.Children.Count-1);
            _board.Children[0].IsVisible=true;
            return;
        }
        if (_editing!=null) { StoreReviewDrafts(); _editing=null; _=NavigateAsync(); return; }
        if (_snapshot!=null && (_path.Count>0 || _members))
        {
            if(_resultView) _resultView=false;
            else if(_guidance) _guidance=false;
            else if(_timeline) _timeline=false;
            else if(_resources) _resources=false;
            else if(_path.Count>0) _path.Pop();
            else if(_profileOrigin is {} origin)
            {
                _profileOrigin=null;
                _personId=null;
                _members=_agentProfile=false;
                _compareMission=origin.Comparison;
                foreach(var id in origin.Path.Reverse()) _path.Push(id);
            }
            else if(_allWork) _allWork=false;
            else if(_personId!=null) _personId=null;
            else if(_teamId!=null) _teamId=null;
            else { _members=false; _peopleQuery=""; _directoryStart=0; }
            _=NavigateAsync();
        }
        else
        {
            StoreReviewDrafts();
            if(_draftsChanged) DrawBoard(_snapshot);
            else if(_directBoard) CloseInfo();
            else CloseBoard();
        }
    }

    private Task NavigateAsync()
    {
        _review?.Cancel();
        _review=null;
        _snapshot=null;
        return ReviewOrganizationAsync();
    }

    private async Task ReviewOrganizationAsync()
    {
        if (_board==null || _orgSave!=null || _review!=null || _disposed || !_host.InForeground ||
            _host.Organization is not {} source) return;
        using var pending=CancellationTokenSource.CreateLinkedTokenSource(_close.Token);
        _review=pending;
        pending.CancelAfter(TimeSpan.FromSeconds(12));
        if (_snapshot==null) DrawBoard(null,loading:true);
        try
        {
            if(!SupportsManagement()) throw new UnauthorizedAccessException();
            var data=_members && _agentProfile && _path.Count==0 && _personId is {} agentId && source is ContextConsultation profiles
                ? await profiles.ReadProfileAsync(_inbox.BoundAccount,_room,agentId,pending.Token)
                : _resultView && _path.TryPeek(out var observed) && source is ContextConsultation consultation
                ? await consultation.ReadResultAsync(_inbox.BoundAccount,_room,observed,pending.Token)
                : _guidance && _path.TryPeek(out var guided)
                ? await source.ReadGuidanceAsync(_inbox.BoundAccount,_room,guided,pending.Token)
                : _resources && !_timeline && _path.TryPeek(out var resourceMission) && source is IMissionResources resources
                ? await resources.ReadResourcesAsync(_inbox.BoundAccount,_room,resourceMission,pending.Token)
                : _timeline && _path.TryPeek(out var subject) && source is IMissionHistory history
                ? await history.ReadHistoryAsync(_inbox.BoundAccount,_room,subject,pending.Token)
                : await source.ReadAsync(_inbox.BoundAccount,_room,pending.Token);
            pending.Token.ThrowIfCancellationRequested();
            if (_review!=pending || !_host.InForeground) return;
            if(_board!=null) _board.IsVisible=true;
            if(_path.TryPeek(out var selected) && !data.Missions.Any(m=>m.Id==selected))
            {
                if(_inbox.Drafts.Location(_room)?.Id==selected) _inbox.Drafts.Remember(_room,null);
                ResumeBar();
                _orgNotice="A missão não está mais disponível.";
            }
            if (data.Binding!=_inbox.BoundAccount || data.Room!=_room || !_inbox.Entries.Any(r=>r.Id==_room) ||
                !source.Supports(data.Binding,_room) || (data.People.Length>100 && source is not ContextConsultation) ||
                data.Missions.DistinctBy(m=>m.Id).Count()!=data.Missions.Length ||
                data.People.DistinctBy(p=>p.Id).Count()!=data.People.Length ||
                data.People.Count(p=>p.Id==data.Binding.PrincipalId)!=1) throw new InvalidDataException();
            if ((_editing!=null || _boardDay==DateOnly.FromDateTime(DateTime.Today)) && _snapshot is {} old && old.Controls?.Revision==data.Controls?.Revision && old.Proposal==data.Proposal && old.Renames==data.Renames && old.Assignments==data.Assignments && old.Name==data.Name && old.People.SequenceEqual(data.People) &&
                old.Missions.SequenceEqual(data.Missions,OrgMissionEquality.Instance) &&
                (old.ResultParts??[]).SequenceEqual(data.ResultParts??[]) &&
                (old.Guidance??[]).SequenceEqual(data.Guidance??[]) &&
                (old.Plans??[]).SequenceEqual(data.Plans??[]) &&
                (_editing!=null || MissionRun.Unchanged(old.Runs,data.Runs)) &&
                (old.Activity??[]).SequenceEqual(data.Activity??[])) return;
            if (_editing is {} edit && edit.Revision!=data.Controls?.Revision)
            {
                _editing=null;
                _orgNotice="A equipe mudou. Confira os dados antes de editar.";
            }
            if(source is IOrganizationActions && _snapshot==null && !_draftsChanged && _reviewDrafts.Count==0) RestoreReviewDrafts();
            if(_renameCheck is {} change)
            {
                _renameCheck=null;
                if(data.Missions.FirstOrDefault(m=>m.Id==change.Mission) is {} current)
                    _orgNotice=current.Version>change.Version && current.Title==change.Title
                        ? "Título confirmado."
                        : current.Version!=change.Version ? "A missão mudou. Confira o título atual."
                        : data.Renames==null ? "Edição indisponível. O título continua o mesmo."
                        : "Título sem confirmação. Confira antes de tentar novamente.";
            }
            if(_assignmentCheck is {} check)
            {
                _assignmentCheck=null;
                if(data.Missions.FirstOrDefault(m=>m.Id==check.Mission) is {} latest)
                {
                    if(latest.Version==check.Version && latest.Person==null && data.Assignments!=null &&
                        data.People.Any(p=>p.Id==check.Person && p.HumanCandidate)) _assignmentCheck=check;
                    _orgNotice=latest.Person==check.Person && latest.Version>check.Version
                        ? "Responsável confirmado · "+MemberName(data.People.Single(p=>p.Id==check.Person),data.People)
                        : latest.Version!=check.Version ? "A missão mudou. Confira os dados atuais."
                        : "Atribuição sem confirmação. Confira a missão antes de tentar novamente.";
                }
            }
            if(source is IOrganizationActions && data.Controls!=null) PruneDrafts(data);
            _boardDay=DateOnly.FromDateTime(DateTime.Today);
            _snapshot=data;
            DrawBoard(data);
        }
        catch(Exception e) when (e is not OutOfMemoryException)
        {
            if (_review!=pending) return;
            _editing=null;
            _snapshot=null;
            _path.Clear(); _resultView=_guidance=_timeline=false; _resources=false;
            _profileOrigin=null; _agentFilter=""; _members=false; _peopleQuery=""; _directoryStart=0; _allWork=false; _teamId=_personId=null;
            StoreReviewDrafts();
            _draftsChanged=false;
            _browsers.Clear();
            _reviewDrafts.Clear();
            if(_board!=null) _board.IsVisible=true;
            DrawBoard(null);
        }
        finally
        {
            if (_review==pending)
            {
                _review=null;
                _host.Arm(false);
            }
        }
    }

    private sealed class OrgMissionEquality : IEqualityComparer<OrgMission>
    {
        internal static readonly OrgMissionEquality Instance=new();
        public bool Equals(OrgMission? x,OrgMission? y)=>x!=null && y!=null &&
            (x with {Dependencies=y.Dependencies})==y && x.Dependencies.SequenceEqual(y.Dependencies);
        public int GetHashCode(OrgMission item)=>item.Id.GetHashCode();
    }

    private static string WorkStatus(string state)=>state switch
    {
        "open"=>"Aberta","ready"=>"Pronta para iniciar","waiting_dependency"=>"Aguarda etapa",
        "in_progress"=>"Em andamento","waiting_approval"=>"Aguarda autorização",
        "blocked"=>"Bloqueada","failed"=>"Falhou","review"=>"Em revisão",
        "done"=>"Concluída","cancelled"=>"Cancelada",_=>"Estado indisponível"
    };

    private void DrawBoard(OrgView? data,bool loading=false)
    {
        if (_board==null) return;
        _cancelChoice=null;
        _board.Children.Clear();
        if (data?.Controls is {} current && _editing is {} edit && current.Allowed.Contains(edit.Op))
        {
            EditBoard(data,current,edit);
            return;
        }
        var back=Icon("BoardBack","Voltar",BackPath);
        back.Click+=(_,_)=>BoardBack();
        var active=data?.Missions.FirstOrDefault(m=>m.Id==_path.FirstOrDefault());
        if(_renameDraft is {} draft && (active?.Id!=draft.Mission || active.Version!=draft.Version ||
            data?.Renames==null || active.State!="open" || active.Person!=null || active.HiddenAssignee))
        {
            _renameDraft=null;
            if(active?.Id==draft.Mission) _orgNotice="A missão ou o acesso mudou. Confira antes de editar.";
        }
        if (data!=null && active==null) { _path.Clear(); _resultView=_guidance=_timeline=false; _resources=false; }
        if(data!=null && (_compareMission!=null && (!_path.Contains(_compareMission) || !data.People.Any(p=>p.Agent?.Compare==true)))) _compareMission=null;
        var team=data?.Controls?.Units.FirstOrDefault(u=>u.Id==_teamId);
        var personView=data?.People.FirstOrDefault(p=>p.Id==_personId);
        if(data!=null && team==null && _teamId!=null) _teamId=_personId=null;
        if(data!=null && personView==null) _roleId=_personId=null;
        if(data!=null && _personId==null) _allWork=false;
        var title=Label(_resultView?"Resultado":_guidance?"Orientações":_timeline?"Atividade":_resources?"Recursos":active!=null?"Missão":personView!=null?"Perfil":team!=null?"Subequipe":
            _members?"Equipe":"Organização",20,bold:true);
        var refresh=Icon("BoardRefresh","Atualizar organização",Renew);
        refresh.IsVisible=!loading;
        refresh.Click+=async (_,_)=>await ReviewOrganizationAsync();
        var header=Row("Auto,*,Auto,Auto",back,title,ConversationShortcut(data,active),refresh);
        header.Margin=new(6,8);
        var body=new StackPanel{Margin=new(16),Spacing=12};
        _board.Children.Add(Column("Auto,*",new Border{Background=Brushes.White,Child=header},new ScrollViewer{Name="OrgScroll",Content=body}));
        if (data==null)
        {
            var message=Label(loading?"Consultando…":"Não foi possível confirmar o acesso à organização.",16,Muted,wrap:true);
            message.Name=loading?"OrgLoading":"OrgUnavailable";
            AutomationProperties.SetLiveSetting(message,AutomationLiveSetting.Polite);
            body.Children.Add(message);
            return;
        }
        Button Entry(string key,string label,string subtitle,Action action,StackPanel? destination=null)
        {
            var button=ActionButton(key,label+". "+subtitle);
            button.HorizontalAlignment=HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            button.Background=Brushes.White;
            button.Content=Row("*,Auto",new StackPanel{Spacing=4,Children={Label(label,16,bold:true,wrap:true),
                Label(subtitle,14,Muted,wrap:true)}},Glyph("M9 5 L16 12 L9 19",Muted,16));
            button.Click+=async (_,_)=>{
                if (_host.InForeground && ReferenceEquals(_snapshot,data) && button.IsEffectivelyVisible)
                { action(); await NavigateAsync(); }
            };
            (destination??body).Children.Add(button);
            return button;
        }
        if(active!=null || !_members || (team==null && personView==null))
            body.Children.Add(Label(data.Name,20,bold:true,wrap:true));
        var controls=data.Controls;
        bool Can(OrgOp op)=>controls!=null && controls.Allowed.Contains(op) && _host.Organization is IOrganizationActions;
        void Edit(OrgOp op,string label,string target="",bool primary=false,StackPanel? container=null)
        {
            if (!Can(op)) return;
            var b=ActionButton("Org"+op,label,primary);
            b.HorizontalAlignment=HorizontalAlignment.Stretch;
            b.Click+=async (_,_)=>{
                if (!_host.InForeground || !ReferenceEquals(_snapshot,data) || !b.IsEffectivelyVisible) return;
                _editing=new(Guid.NewGuid(),controls!.Revision,op,target);
                await NavigateAsync();
            };
            (container??body).Children.Add(b);
        }
        if (_orgNotice!=null)
        {
            var notice=Label(_orgNotice,15,Muted,true,true);
            notice.Name="OrgNotice";
            AutomationProperties.SetLiveSetting(notice,AutomationLiveSetting.Polite);
            body.Children.Add(notice);
            _orgNotice=null;
        }
        void ReviewActions(OrgMission task,OrgDelivery submission)
        {
            if(task.Person!=data.Binding.PrincipalId && task.State=="review")
            {
                if(submission.SafeToAccept) Edit(OrgOp.Accept,_reviewDrafts.GetValueOrDefault(task.Id)?.Op==OrgOp.Accept?"Retomar revisão":"Revisar e aceitar",task.Id,true);
                else body.Children.Add(Label("Aceite bloqueado. Outra missão pode iniciar trabalho fora deste escopo.",15,Error,wrap:true));
                Edit(OrgOp.Return,_reviewDrafts.GetValueOrDefault(task.Id)?.Op==OrgOp.Return?"Retomar ajuste":"Pedir ajuste",task.Id);
            }
        }
        if(_resultView && active!=null)
        {
            var local=controls?.Deliveries.SingleOrDefault(d=>d.Mission==active.Id);
            ResultPage(body,active,local,data.ResultParts);
            if(local?.Options is {Length:>0}) ReviewActions(active,local);
            return;
        }
        if(_guidance && active!=null)
        {
            GuidancePage(body,data,active);
            return;
        }
        if (active?.Person==null && data.Proposal==null && data.Assignments==null && data.Renames==null && (controls==null || controls.Allowed.Length==0 || _host.Organization is not IOrganizationActions))
            body.Children.Add(Label("Somente leitura",14,Muted));
        var assignedAgent=active?.Person is {} assignee ? data.People.FirstOrDefault(p=>p.Id==assignee)?.Agent : null;
        static string Setup(Mai.Context.AgentSetup agent)=>!agent.Active?"Agente inativo":
            !agent.HasProvider?"Sem provedor configurado":"Provedor configurado";
        static string RunText(Mai.Context.RunObservation? run)=>run?.State switch {
            null or "unconfirmed"=>"Execução sem confirmação",
            "none"=>"Nenhuma execução registrada nesta atribuição",
            "waiting" when run.Block=="progress"=>"Sem avanço · Revise o plano fora desta conversa.",
            "waiting" when run.Block=="approval"=>"Execução em espera · A decisão cabe ao titular fora desta conversa.",
            "failed" when run.Block=="approval_expired"=>"Execução encerrada · O pedido de autorização expirou.",
            "waiting" when run.Block=="budget"=>"Última execução em espera por limite de recursos",
            _=>"Execução · "+MissionRun.Caption(run.State)+" na última consulta"+(run.Block switch {
                "dependency"=>" · Dependência pendente",
                "provider"=>" · Provedor indisponível",_=>""})
        };
        static string MissionStart(Mai.Context.AgentSetup agent)=>agent.Automatic?
            "Início automático em missões configurado":"Início automático em missões desativado";
        void AgentDetails(Mai.Context.AgentSetup agent,bool profile=false)
        {
            var note=Label(Setup(agent),15,Muted,wrap:true);
            note.Name="AgentSetup";
            body.Children.Add(note);
            var auto=MissionStart(agent);
            var limit=agent.MaxSteps==1?"1 passo":agent.MaxSteps+" passos";
            body.Children.Add(Label(profile?auto+"\nConfiguração por etapas · "+limit:auto,14,Muted,wrap:true));
        }
        if(!(active?.Person is {} responsible && controls?.Humans.Contains(responsible)==true) &&
            assignedAgent==null && personView?.LocalOnly!=true && !(active==null && data.People.Any(p=>p.Agent!=null)) && !_resources && !_timeline && active?.Closed()!=true)
            body.Children.Add(Label("Atribuições e etapas registradas. Execução atual sem confirmação.",14,Muted,wrap:true));
        string DeadlineText(OrgMission m)
        {
            if(m.Deadline() is not {} day) return "";
            if(m.Closed()) return "Prazo · "+day.ShortDate();
            int days=day.DayNumber-_boardDay.DayNumber;
            return days switch {
                <0=>"Em atraso · "+day.ShortDate(),0=>"Vence hoje",1=>"Vence amanhã",_=>"Prazo · "+day.ShortDate()
            };
        }
        string WorkCaption(OrgMission m)=>Status(m)+(m.Deadline()!=null && !m.Closed()?"\n"+DeadlineText(m):"");
        var graph=new MissionDependencies(data.Missions);
        var blocked=data.Blocked();
        bool NeedsAttention(OrgMission m)=>!m.Closed() && blocked.Contains(m.Id);
        string Status(OrgMission m)
        {
            if(m.State=="review" && m.Dependencies.Any(id=>data.Missions.Any(d=>d.Id==id && d.State!="done")))
                return "Em revisão · Aceite aguarda etapa";
            if(m.State=="blocked" && m.Dependencies.Length>0 &&
                m.Dependencies.All(id=>data.Missions.Any(d=>d.Id==id && d.State=="done")))
                return "Bloqueada · Dependências concluídas";
            if(NeedsAttention(m)) return m.State=="blocked"?"Bloqueada":"Bloqueada por etapa anterior";
            if (_reviewDrafts.TryGetValue(m.Id,out var draft))
                return draft.Op switch {
                    OrgOp.Submit=>"Rascunho de entrega",OrgOp.Accept=>"Em revisão · Escolhas em rascunho",
                    _=>"Em revisão · Rascunho de ajuste"
                };
            if (controls?.Deliveries.FirstOrDefault(d=>d.Mission==m.Id) is {} delivery)
            {
                if(m.State=="in_progress" && delivery.Feedback!="") return "Ajuste solicitado";
                if(m.State=="review" && m.Person!=data.Binding.PrincipalId) return "Aguardando sua revisão";
            }
            if(m.State=="ready" && data.People.Any(p=>p.Id==m.Person && p.Agent!=null)) return m.Dependencies.Length>0?"Atribuída · Dependências concluídas":"Atribuída · Sem dependências";
            if(Planned(m)) return m.State=="waiting_dependency"?"Aguarda etapa · Agente local":"Atribuída a agente local";
            return WorkStatus(m.State);
        }
        bool Planned(OrgMission m)=>m.State is ("ready" or "waiting_dependency") &&
            data.People.Any(p=>p.Id==m.Person && p.LocalOnly);
        OrgUnit? TeamOf(OrgMission m)=>controls?.Units.FirstOrDefault(u=>u.Missions.Contains(m.Id));
        bool Available(OrgMission m)=>(m.State=="open" && m.Person==null && !m.HiddenAssignee ||
            m.State=="ready" && m.Person==data.Binding.PrincipalId) &&
            m.Dependencies.All(id=>data.Missions.Any(d=>d.Id==id && d.State=="done"));
        string Owner(OrgMission m)=>data.People.FirstOrDefault(p=>p.Id==m.Person) is {} p ? MemberName(p,data.People):m.Assignee;
        string Progress(OrgMission[] work)
        {
            if(work.Length==0) return "Sem missões visíveis";
            int waiting=work.Count(m=>m.State=="waiting_dependency" && !NeedsAttention(m));
            int stopped=work.Count(NeedsAttention);
            int review=work.Count(m=>m.State=="review");
            return $"{work.Count(m=>m.State=="done")} de {work.Length} {(work.Length==1?"concluída":"concluídas")}"+
                (stopped>0?$" · {stopped} com bloqueio":"")+(waiting>0?$" · {waiting} em espera":"")+(review>0?$" · {review} em revisão":"");
        }
        string Teams(string id)=>string.Join(", ",controls?.Units.Where(t=>t.Includes(id)).Select(t=>t.Name)??[]);
        OrgRestriction? ToolList(string id)=>Can(OrgOp.RemoveTools)
            ? controls!.Restrictions.SingleOrDefault(r=>r.Op==OrgOp.RemoveTools && r.Person==id) : null;
        string PersonCaption(OrgMember person,OrgMission[] work)
        {
            var profile=controls?.Profiles.SingleOrDefault(p=>p.Id==person.Id);
            var functions=controls?.Links.Where(l=>l.Person==person.Id).Select(l=>l.Role)??[];
            string caption=string.Join(" · ",functions.Prepend(person.Role=="member" ? person.Agent==null?"Integrante":"Agente" : person.Role).Distinct())+
                (profile==null?"":$" · Instruções v{profile.Revision}");
            if(team!=null)
            {
                int total=data.Missions.Count(m=>m.Person==person.Id);
                caption=work.Length switch {
                    0=>total==0?"Sem missões visíveis":$"Nenhuma em {team.Name} · {total} no total",
                    1=>$"1 missão em {team.Name}",
                    _=>$"{work.Length} missões em {team.Name}"
                };
                if(work.Length>0 && total!=work.Length) caption+=$" · {total} no total";
            }
            else if(Teams(person.Id) is {Length:>0} names) caption+="\nSubequipes · "+names;
            if(person.Agent is {} setup) caption+=" · "+Setup(setup);
            if((team==null || work.Length>0) && !(person.Agent!=null && work.Length==1 && !work[0].Closed())) caption+="\n"+Progress(work);
            var pending=work.Where(m=>!m.Closed()).ToArray();
            if(pending.Length>0)
            {
                var first=pending.OrderByDescending(NeedsAttention)
                    .ThenByDescending(m=>m.Observation is {State:"waiting",Block:"budget"})
                    .ThenByDescending(m=>m.State=="review")
                    .ThenByDescending(m=>m.Priority).First();
                caption+="\n"+first.Title+" · "+Status(first);
                if(person.Agent!=null) caption+="\n"+RunText(first.Observation);
                if(pending.Length>1) caption+=$" · +{pending.Length-1}";
            }
            return caption;
        }
        Button PersonCard(OrgMember person,OrgMission[] work,StackPanel? destination=null)=>
            Entry("OrgMember",person.Name,PersonCaption(person,work),()=>{ _personId=person.Id; _agentProfile=person.Agent!=null; },destination);
        void Browse(OrgMission[] missions,bool main)
        {
            var parents=data.Missions.ToDictionary(m=>m.Id,m=>m.Title);
            string ParentTitle(OrgMission m)=>m.Parent!=null?parents.GetValueOrDefault(m.Parent,""):"";
            var key=(_teamId,_personId,_allWork);
            if(!_browsers.TryGetValue(key,out var browser)) _browsers[key]=browser=new();
            bool Review(OrgMission m)=>m.State=="review" && m.Person!=data.Binding.PrincipalId &&
                controls?.Deliveries.Any(d=>d.Mission==m.Id)==true;
            string Caption(OrgMission m)
            {
                string context=main?(TeamOf(m) is {} unit?unit.Name+" · ":"")+Owner(m):
                    personView==null?Owner(m):TeamOf(m)?.Name??(controls==null?"":"Sem equipe definida");
                string caption=(main && !m.Closed() && m.Priority!=0?PriorityLabel(m.Priority)+" · ":"")+WorkCaption(m);
                if(!m.Closed() && data.People.FirstOrDefault(p=>p.Id==m.Person)?.Agent is {} setup)
                    context+=(context==""?"":" · ")+(m.Observation?.State switch {
                        null or "unconfirmed"=>"Execução sem confirmação",
                        "none"=>personView==null && (!setup.Active || !setup.HasProvider)?Setup(setup):"Sem execução registrada",
                        "waiting" when m.Observation.Block=="progress"=>"Sem avanço",
                        "waiting" when m.Observation.Block=="approval"=>"Aguarda decisão",
                        "waiting" when m.Observation.Block=="budget"=>"Aguarda recursos",
                        _=>"Execução · "+MissionRun.Caption(m.Observation.State)
                    });
                if(m.Closed() && DateTimeOffset.TryParse(m.Updated,out var at)) caption+=" · "+at.LocalDateTime.ToString("dd/MM/yyyy");
                if(graph.First(m)) context+=(context==""?"":" · ")+(graph.Waiting(m)==1?"1 etapa depende desta":$"{graph.Waiting(m)} etapas aguardam esta missão");
                return caption+(context==""?"":"\n"+context)+(m.Parent==null?"":"\n↳ "+ParentTitle(m));
            }
            var current=missions.Where(m=>!m.Closed()).OrderByDescending(m=>main && _reviewDrafts.ContainsKey(m.Id))
                .ThenByDescending(m=>main && Review(m)).ThenBy(m=>main?DateOnly.MaxValue:m.Deadline()??DateOnly.MaxValue).ToArray();
            var history=missions.Where(m=>m.Closed()).OrderByDescending(m=>m.Updated,StringComparer.Ordinal)
                .ThenByDescending(m=>m.ClosedSequence).ThenBy(m=>m.Id,StringComparer.Ordinal).ToArray();
            browser.Draw(body,current,history,main,_boardDay,data.Binding.PrincipalId,Review,Available,Planned,graph,NeedsAttention,
                m=>m.Title+" "+m.Assignee+" "+TeamOf(m)?.Name+" "+m.Reason+" "+ParentTitle(m),
                (m,panel)=>Entry(main?"OrgMission":"OrgWork",m.Title,Caption(m),()=>_path.Push(m.Id),panel));
        }
        if (_members && active==null && (team!=null || personView!=null))
        {
            var work=data.Missions.Where(m=>(team==null || _allWork || team.Missions.Contains(m.Id)) &&
                (personView==null || m.Person==personView.Id)).ToArray();
            body.Children.Add(Label(personView?.Name??team!.Name,20,bold:true,wrap:true));
            if(personView!=null)
            {
                if(personView.Agent is {} setup) AgentDetails(setup,profile:true);
                else body.Children.Add(Label(personView.Role,15,Muted,wrap:true));
                // Only the local adapter certifies these restricted profiles. Absence
                // from the projection is not evidence that an agent has no tools.
                if(ToolList(personView.Id) is {} tools)
                {
                    body.Children.Add(Label("Ferramentas do perfil",16,bold:true));
                    body.Children.Add(Label("Uso bloqueado · Sem permissões ativas",14,Muted,wrap:true));
                    foreach(var command in tools.Label.Split(", "))
                        body.Children.Add(Row("Auto,*",Glyph("M6 10 V7 A6 6 0 0 1 18 7 V10 M4 10 H20 V22 H4 Z M12 14 V18",Muted,18),
                            Label(command,15,wrap:true)));
                    Edit(OrgOp.RemoveTools,"Revisar remoção de ferramentas",tools.Id);
                }
                else if(personView.Agent?.Queries is {} configured)
                {
                    var namesOfQueries=new List<string>();
                    if(configured.Mission) namesOfQueries.Add("Consultar missão");
                    if(configured.Missions) namesOfQueries.Add("Listar missões");
                    if(configured.Organization) namesOfQueries.Add("Consultar organização");
                    if(configured.Agent) namesOfQueries.Add("Consultar agente");
                    body.Children.Add(Label(namesOfQueries.Count==0?"Nenhuma ferramenta configurada":"Consultas configuradas",16,bold:true,wrap:true));
                    foreach(var name in namesOfQueries)
                        body.Children.Add(Row("Auto,*",Glyph("M3 4 H21 V20 H3 Z M7 9 H17 M7 14 H13",Muted,18),Label(name,15,wrap:true)));
                    body.Children.Add(Label("Uso e histórico indisponíveis nesta consulta.",14,Muted,wrap:true));
                }
                else if(personView.LocalOnly || personView.Agent!=null)
                    body.Children.Add(Label(Can(OrgOp.RemoveTools) && controls!.Profiles.Any(p=>p.Id==personView.Id)
                        ? "Nenhuma ferramenta configurada" : "Lista de ferramentas indisponível",15,Muted,wrap:true));
                var names=Teams(personView.Id);
                if(controls?.Units.Length>0)
                    body.Children.Add(Label(names==""?"Sem subequipe":"Subequipes · "+names,15,wrap:true));
                if(controls?.Profiles.SingleOrDefault(p=>p.Id==personView.Id) is {} profile && Can(OrgOp.EditAgent))
                {
                    Entry("OrgProfile","Editar perfil",profile.Summary,
                        ()=>_editing=new(Guid.NewGuid(),controls.Revision,OrgOp.EditAgent,personView.Id));
                    if(profile.Instructions.Length>0)
                        body.Children.Add(Label(profile.Instructions,15,wrap:true));
                }
                if(team?.Includes(personView.Id)==true)
                {
                    var roles=team.Seats.Where(s=>s.Person==personView.Id).OrderBy(s=>s.Label).ToArray();
                    var labels=roles.Select(s=>s.Label).ToList();
                    if(Can(OrgOp.Join)) labels.Add("+ Adicionar função");
                    var picker=new ComboBox{Name="OrgRole",ItemsSource=labels,SelectedIndex=Math.Max(0,Array.FindIndex(roles,s=>s.Id==_roleId)),
                        HorizontalAlignment=HorizontalAlignment.Stretch,MinHeight=48};
                    AutomationProperties.SetName(picker,"Função em "+team.Name);
                    body.Children.Add(Label("Função em "+team.Name,14,Muted,true,true));
                    body.Children.Add(picker);
                    var actions=new StackPanel();
                    body.Children.Add(actions);
                    void RoleActions()
                    {
                        actions.Children.Clear();
                        if(picker.SelectedIndex<0) return;
                        if(picker.SelectedIndex==roles.Length)
                        {
                            Edit(OrgOp.Join,"Adicionar função",personView.Id,container:actions);
                            return;
                        }
                        var seat=roles[picker.SelectedIndex];
                        _roleId=seat.Id;
                        if(seat.Until!=null)
                        {
                            actions.Children.Add(Label("Vínculo temporário · "+seat.Until,14,Muted,wrap:true));
                            return;
                        }
                        if(controls!.Units.Any(t=>!t.ContainsRole(personView.Id,seat.Role)))
                            Edit(OrgOp.Transfer,"Transferir função",seat.Id,container:actions);
                        Edit(OrgOp.Leave,"Remover função",seat.Id,container:actions);
                    }
                    picker.SelectionChanged+=(_,_)=>RoleActions();
                    RoleActions();
                }
                else if(team==null && controls?.Units.Any(t=>!t.Includes(personView.Id))==true)
                    Edit(OrgOp.Join,"Adicionar a uma subequipe",personView.Id);
                if(team!=null && data.Missions.Any(m=>m.Person==personView.Id && !team.Missions.Contains(m.Id)))
                    Entry("OrgScope",_allWork?"Ver só "+team.Name:"Ver todas as missões de "+personView.Name,
                        _allWork?"Todas as equipes":"Missões de "+team.Name,()=>_allWork=!_allWork);
            }
            string summary=Progress(work);
            if(team!=null && personView!=null && !_allWork)
            {
                if(work.Length==0) summary="Nenhuma missão em "+team.Name;
                var elsewhere=data.Missions.Where(m=>m.Person==personView.Id && !team.Missions.Contains(m.Id) &&
                    m.State is not ("done" or "failed" or "cancelled")).ToArray();
                if(elsewhere.Length>0)
                {
                    var units=elsewhere.Select(m=>TeamOf(m)?.Name).Distinct().ToArray();
                    string location=units.Length==1 && units[0]!=null?"em "+units[0]:"fora desta subequipe";
                    summary+=$"\n{elsewhere.Length} em aberto {location}";
                }
            }
            body.Children.Add(Label(summary,15,Accent,true,true));
            if(team!=null && personView==null)
            {
                var roster=data.People.Where(p=>team.Includes(p.Id)).ToArray();
                body.Children.Add(Label($"Integrantes · {roster.Length}",16,bold:true));
                if(roster.Length<data.People.Length) Edit(OrgOp.Join,"Adicionar integrante");
                foreach(var member in roster)
                    PersonCard(member,work.Where(m=>m.Person==member.Id).ToArray());
                var others=data.People.Where(p=>!team.Includes(p.Id) && work.Any(m=>m.Person==p.Id)).ToArray();
                if(others.Length>0) body.Children.Add(Label("Responsáveis de fora da subequipe",16,bold:true,wrap:true));
                foreach(var member in others)
                    PersonCard(member,work.Where(m=>m.Person==member.Id).ToArray());
            }
            if(work.Length!=0) Browse(work,false);
            else if(team!=null && personView==null)
                body.Children.Add(Label("Abra uma missão e toque em Definir equipe.",15,Muted,wrap:true));
        }
        else if (_members && active==null)
        {
            if(controls?.Units.Length>0)
            {
                body.Children.Add(Label("Subequipes",16,bold:true));
                foreach(var unit in controls.Units)
                    Entry("OrgUnit",unit.Name,$"Integrantes · {unit.Seats.DistinctBy(s=>s.Person).Count()}\n"+Progress(data.Missions.Where(m=>unit.Missions.Contains(m.Id)).ToArray()),()=>_teamId=unit.Id);
            }
            Edit(OrgOp.CreateUnit,"Criar subequipe");
            body.Children.Add(Label("Pessoas e agentes",16,bold:true));
            var find=Input("OrgFindPerson",controls?.Restrictions.Any(r=>r.Op==OrgOp.RemoveTools)==true
                ? "Nome, função, missão ou ferramenta" : "Nome, função, missão ou estado");
            find.Text=_peopleQuery;
            body.Children.Add(find);
            var workByPerson=data.Missions.ToLookup(m=>m.Person);
            var people=data.People.Select(p=>{
                var work=workByPerson[p.Id].ToArray();
                var roles=controls?.Units.SelectMany(t=>t.Seats.Where(s=>s.Person==p.Id).Select(s=>s.Label))??[];
                var keywords=string.Join(" ",roles.Append(ToolList(p.Id)?.Label??"").Concat(work.Select(m=>m.Title)).Concat(
                    work.Where(m=>p.Agent!=null && !m.Closed()).Select(m=>RunText(m.Observation))));
                return (Person:p,Work:work,Text:p.Name+" "+PersonCaption(p,work)+" "+keywords);
            }).ToArray();
            var directory=new StackPanel{Spacing=8};
            body.Children.Add(directory);
            var visible=data.People.Length>100 ? 20:100;
            void FindPeople()
            {
                if(!ReferenceEquals(_snapshot,data)) return;
                if(_peopleQuery!=(find.Text??"")) _directoryStart=0;
                _peopleQuery=find.Text??"";
                var hits=people.Where(p=>Matches(p.Text,_peopleQuery)).ToArray();
                directory.Children.Clear();
                if(_directoryStart>=hits.Length) _directoryStart=0;
                if(hits.Length==0)
                {
                    var none=Label("Nenhuma pessoa ou agente encontrado.",15,Muted,wrap:true);
                    AutomationProperties.SetLiveSetting(none,AutomationLiveSetting.Polite);
                    directory.Children.Add(none);
                }
                if(hits.Length>visible)
                {
                    var prev=ActionButton("RosterPrev","Anterior");
                    var next=ActionButton("RosterNext","Próxima");
                    prev.IsEnabled=_directoryStart>0;
                    next.IsEnabled=_directoryStart+visible<hits.Length;
                    prev.Click+=(_,_)=>{ _directoryStart-=visible; FindPeople(); };
                    next.Click+=(_,_)=>{ _directoryStart+=visible; FindPeople(); };
                    var range=Label($"{_directoryStart+1}–{Math.Min(hits.Length,_directoryStart+visible)} de {hits.Length}",13,Muted,wrap:true);
                    AutomationProperties.SetLiveSetting(range,AutomationLiveSetting.Polite);
                    directory.Children.Add(Row("Auto,*,Auto",prev,range,next));
                }
                foreach(var hit in hits.Skip(_directoryStart).Take(visible)) PersonCard(hit.Person,hit.Work,directory);
            }
            find.PropertyChanged+=(_,e)=>{if(e.Property==TextBox.TextProperty) FindPeople();};
            FindPeople();
            Edit(OrgOp.CreateAgent,"Novo agente");
            if (controls!=null)
            {
                if (!controls.LinkFull && controls.Humans.Any(h=>h!=data.Binding.PrincipalId)) Edit(OrgOp.Link,"Vincular função");
                if (controls.Restrictions.Length>0)
                {
                    body.Children.Add(Label("Acessos e ferramentas",16,bold:true));
                    foreach(var permission in controls.Restrictions)
                    {
                        var person=data.People.Single(m=>m.Id==permission.Person);
                        Entry("OrgAccess",person.Name,permission.Op==OrgOp.Revoke ? permission.Label : "Ferramentas do perfil",
                            ()=>_editing=new(Guid.NewGuid(),controls.Revision,permission.Op,permission.Id));
                    }
                }
            }
        }
        else if (active!=null)
        {
            body.Children.Add(Label(active.Title,18,bold:true,wrap:true));
            var status=Label(Status(active),15,Accent,true,true);
            status.Name="OrgStatus";
            AutomationProperties.SetLiveSetting(status,AutomationLiveSetting.Polite);
            bool plan=Can(OrgOp.PlanResource) && controls!.Editable.Contains(active.Id) && controls.Humans.Length>0;
            if(_resources && !_timeline)
            {
                ResourcePage(body,data,active,plan);
                return;
            }
            if(_timeline)
            {
                if(_reviewDrafts.ContainsKey(active.Id)) status.Text=WorkStatus(active.State);
                body.Children.Add(status);
                if(MySubmissions(data,active.Id) is {} own)
                {
                    var export=ActionButton("OwnSubmissions","Salvar meus envios");
                    export.Click+=(_,_)=>{ if(ReferenceEquals(data,_snapshot)) PersonalFiles(own,active.Id); };
                    body.Children.Add(export);
                }
                ShowActivity(body,data.Activity??[],controls?.Deliveries.FirstOrDefault(d=>d.Mission==active.Id),_reviewDrafts.ContainsKey(active.Id));
                return;
            }
            if(_host.Organization is IMissionHistory)
            {
                var log=ActionButton("OrgTimeline","Atividade");
                log.Click+=async (_,_)=>{
                    if(!ReferenceEquals(_snapshot,data) || !_host.InForeground) return;
                    _timeline=true;
                    await NavigateAsync();
                };
                body.Children.Add(Row("*,Auto",status,log));
            }
            else body.Children.Add(status);
            if(data.Renames is {} edits && active is { State:"open", Person:null, HiddenAssignee:false, Version:>0 })
            {
                var rename=ActionButton("RenameOpen","Editar título");
                body.Children.Add(rename);
                rename.Click+=(_,_)=>{
                    if(ReferenceEquals(data,_snapshot) && _orgSave==null && rename.IsEffectivelyVisible) EditTitle();
                };
                if(_renameDraft!=null) { EditTitle(); return; }
                void EditTitle()
                {
                    body.Children.Clear();
                    body.Children.Add(Label("Editar título",18,bold:true));
                    var input=Input("NewMissionTitle","Título da missão");
                    AutomationProperties.SetName(input,"Novo título da missão");
                    _renameDraft??=new(active.Id,active.Version,active.Title);
                    input.Text=_renameDraft.Title;
                    var cancel=ActionButton("CancelRename","Cancelar");
                    var save=ActionButton("SaveRename","Salvar título",true);
                    save.IsEnabled=input.Text?.Trim()!=active.Title && Creation.Printable(input.Text?.Trim()??"",100);
                    input.TextChanged+=(_,_)=>{
                        if(!ReferenceEquals(data,_snapshot) || _renameDraft==null || !input.IsEffectivelyVisible) return;
                        _renameDraft=_renameDraft with {Title=input.Text??""};
                        var next=input.Text?.Trim()??"";
                        save.IsEnabled=_orgSave==null && next!=active.Title && Creation.Printable(next,100);
                    };
                    body.Children.Add(input);
                    body.Children.Add(Label("Até 100 caracteres. A missão continuará sem responsável.",14,Muted,wrap:true));
                    body.Children.Add(Row("Auto,*",cancel,save));
                    _cancelChoice=()=>{ _renameDraft=null; DrawBoard(data); };
                    cancel.Click+=(_,_)=>_cancelChoice?.Invoke();
                    save.Click+=async (_,_)=>{
                        var next=input.Text?.Trim()??"";
                        if(_orgSave!=null || !ReferenceEquals(data,_snapshot) || !_host.InForeground ||
                            !SupportsManagement() || !save.IsEffectivelyVisible || !Creation.Printable(next,100) || next==active.Title) return;
                        _review?.Cancel();
                        _review=null;
                        _renameDraft=null;
                        var change=new Mai.Context.MissionRename(active.Id,active.Version,next);
                        var bytes=System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new {edits.Viewer,_room,change});
                        var key=new Guid(System.Security.Cryptography.SHA256.HashData(bytes).AsSpan(0,16));
                        using var saving=CancellationTokenSource.CreateLinkedTokenSource(_close.Token,_inbox.Ended,edits.Ended);
                        saving.CancelAfter(TimeSpan.FromSeconds(12));
                        _orgSave=saving;
                        _cancelChoice=null;
                        input.IsEnabled=save.IsEnabled=cancel.IsEnabled=false;
                        save.Content="Salvando…";
                        try { await edits.RenameAsync(_room,key,change,saving.Token); }
                        catch(Exception e) when(e is not OutOfMemoryException) { /* Read back even on lost reply. */ }
                        finally
                        {
                            if(_orgSave==saving)
                            {
                                _orgSave=null;
                                if(ReferenceEquals(data,_snapshot) && _host.InForeground)
                                {
                                    _renameCheck=change;
                                    await NavigateAsync();
                                }
                            }
                        }
                    };
                    input.Focus();
                }
            }
            if(active.Deadline()!=null) body.Children.Add(Label(DeadlineText(active),15,active.Deadline()<_boardDay && !active.Closed()?Error:Muted,true,true));
            if(active.Closed() && DateTimeOffset.TryParse(active.Updated,out var ended))
                body.Children.Add(Label("Última alteração · "+ended.LocalDateTime.ToString("dd/MM/yyyy HH:mm"),14,Muted,wrap:true));
            if(active.Reason is {Length:>0}) body.Children.Add(Label(active.Reason,15,Muted,wrap:true));
            void HistoryLink(string caption,OrgMission linked)
            {
                if(_path.Contains(linked.Id)) body.Children.Add(Label(caption+" · "+linked.Title,15,Muted,wrap:true));
                else Entry("OrgPlanLink",caption,linked.Title+" · "+Status(linked),()=>_path.Push(linked.Id));
            }
            if(data.Missions.FirstOrDefault(m=>m.Id==active.Previous) is {} previous)
                HistoryLink("Plano anterior",previous);
            if(data.Missions.FirstOrDefault(m=>m.Previous==active.Id) is {} replacement)
                HistoryLink("Plano atual",replacement);
            if(NeedsAttention(active))
            {
                foreach(var cause in data.Missions.Where(m=>active.Dependencies.Contains(m.Id) && m.Lost()))
                    body.Children.Add(Label(cause.Title+" · "+WorkStatus(cause.State)+
                        (cause.Reason is {Length:>0}?"\n"+cause.Reason:""),15,Muted,wrap:true));
                if(data.CanReplace(active)) Edit(OrgOp.Replan,"Replanejar missão",active.Id,true);
                else if(active.State=="waiting_dependency") body.Children.Add(Label("Confira a etapa bloqueada em Depende de.",15,Muted,wrap:true));
            }
            if(active.Priority!=0) body.Children.Add(Label(PriorityLabel(active.Priority),14,Muted,true));
            if(assignedAgent!=null && !_members)
                Entry("AssignedProfile",Owner(active),"Perfil e missões do agente",()=>InspectAgent(active.Person!));
            else body.Children.Add(Label(active.Person==null?active.Assignee:"Responsável · "+Owner(active),15,wrap:true));
            if(controls?.Unconfirmed.Contains(active.Id)==true)
                body.Children.Add(Label("Ação sem confirmação. Retomada bloqueada até verificar o efeito.",15,Error,wrap:true));
            if(controls?.PartialFiles.ContainsKey(active.Id)==true)
                body.Children.Add(Label("Arquivo registrado antes da falha. A entrega continua pendente.",15,Muted,wrap:true));
            if(controls?.Recoverable.Contains(active.Id)==true)
                Edit(OrgOp.Recover,"Assumir missão",active.Id,true);
            if(assignedAgent!=null)
            {
                AgentDetails(assignedAgent);
                var stamp=DateTimeOffset.TryParse(active.Observation?.Updated,out var updated)
                    ? "\nRegistro atualizado em "+updated.LocalDateTime.ToString("dd/MM/yyyy HH:mm"):"";
                var run=Label(RunText(active.Observation)+stamp,15,bold:true,wrap:true);
                run.Name="AgentRun";
                AutomationProperties.SetLiveSetting(run,AutomationLiveSetting.Polite);
                body.Children.Add(run);
                if(active.State=="review" && !active.HasResult && controls==null)
                    body.Children.Add(Label("Revisão indisponível nesta conversa.",14,Muted,wrap:true));
                if(active.State=="blocked" && assignedAgent.Active &&
                    active.Observation is {State:"none"} or {State:"waiting",Block:"dependency"} &&
                    active.Dependencies.Length>0 && active.Dependencies.All(id=>data.Missions.Any(d=>d.Id==id && d.State=="done")))
                {
                    var hint=Label("Agente ativo. A retomada exige reatribuição autorizada.",14,Muted,wrap:true);
                    hint.Name="RecoveryHint";
                    body.Children.Add(hint);
                }
            }
            var agents=data.People.Where(p=>p.Agent?.Compare==true).ToArray();
            if(active.State=="open" && Available(active) && (agents.Length>0 || data.People.Any(p=>p.HumanCandidate)))
            {
                var people=data.People.Where(p=>p.HumanCandidate).ToArray();
                var toggle=ActionButton("OrgCandidates",$"Pessoas · {people.Length}");
                var compare=ActionButton("CompareAgents",$"Agentes · {agents.Length}");
                var comparing=false;
                var list=new StackPanel {Spacing=8,IsVisible=false};
                var assign=active.Version>0 ? data.Assignments : null;
                var hint=Label(assign!=null?"Escolha uma pessoa para confirmar a atribuição.":"Pessoas da conversa com vínculo ativo na organização. A atribuição não está disponível aqui.",14,Muted,wrap:true);
                list.Children.Add(hint);
                var find=Input("FindCandidate","Nome, função ou missão");
                var workByPerson=data.Missions.Where(m=>m.Person!=null && !m.Closed()).ToLookup(m=>m.Person);
                bool Found(OrgMember p)=>Matches(p.Name+" "+p.Role,find.Text??"") ||
                    workByPerson[p.Id].Any(m=>Matches(m.Title,find.Text??""));
                if(Math.Max(people.Length,agents.Length)>5) list.Children.Add(find);
                var rows=new StackPanel {Spacing=10};
                list.Children.Add(rows);
                var humanHint=hint.Text;
                void RenderCandidates()
                {
                    rows.Children.Clear();
                    if(comparing)
                    {
                        foreach(var p in agents.Where(Found))
                        {
                            var setup=p.Agent!;
                            var work=workByPerson[p.Id].ToArray();
                            var count=work.Length switch {0=>"Sem missões abertas aqui",1=>"1 missão aberta aqui",_=>$"{work.Length} missões abertas aqui"};
                            var title=Label(p.Name+" · "+Setup(setup),15,bold:true,wrap:true);
                            title.Name="AgentOption";
                            rows.Children.Add(title);
                            rows.Children.Add(Label(MissionStart(setup),14,Muted,wrap:true));
                            if(!_members)
                            {
                                var waiting=work.Count(m=>m.State=="waiting_dependency" || m.Observation?.State=="waiting");
                                if(waiting>0) count+=$" · {waiting} em espera";
                                var profile=Entry("AgentProfile","Perfil e missões",count,()=>{ _agentFilter=find.Text??""; InspectAgent(p.Id,active.Id); },rows);
                                AutomationProperties.SetName(profile,"Perfil de "+p.Name+". "+count);
                                if(work.Length>1) continue;
                            }
                            else rows.Children.Add(Label(count,14,Muted,wrap:true));
                            foreach(var m in work)
                                Entry("AgentWork",m.Title,Status(m)+"\n"+RunText(m.Observation),
                                    ()=>{ _agentFilter=find.Text??""; _compareMission=active.Id; Follow(m.Id); },rows);
                        }
                        if(rows.Children.Count==0) rows.Children.Add(Label("Nenhum agente encontrado.",15,Muted));
                        return;
                    }
                    var filtered=people.Where(Found).ToArray();
                    hint.Text=assign!=null && filtered.All(p=>Ambiguous(p,people))
                        ? find.Parent!=null ? "Altere a busca para escolher outra pessoa." : "Não há uma escolha inequívoca."
                        : humanHint;
                    if(assign!=null && filtered.Any(p=>Ambiguous(p,people)))
                        rows.Children.Add(Label("Pessoas com o mesmo nome e função não podem ser escolhidas aqui.",14,Muted,wrap:true));
                    foreach(var p in filtered)
                    {
                        var work=workByPerson[p.Id].ToArray();
                        var count=work.Length switch { 0=>"Nenhuma missão aberta aqui",1=>"1 missão aberta aqui",_=>$"{work.Length} missões abertas aqui" };
                        var name=p.Id==data.Binding.PrincipalId?p.Name+" (você)":p.Name;
                        var row=Label(name+" · "+p.Role+"\n"+count+(work.Length>0?" · "+work[0].Title:""),15,wrap:true);
                        row.Name="Candidate";
                        rows.Children.Add(row);
                        var retry=_assignmentCheck is {} pending && pending.Mission==active.Id;
                        if(assign!=null && (!retry || _assignmentCheck?.Person==p.Id) && !Ambiguous(p,people))
                        {
                            var target=MemberName(p,data.People)+(p.Id==data.Binding.PrincipalId?" (você)":"");
                            var choose=ActionButton("ChooseHuman",(retry?"Retomar atribuição a ":"Escolher ")+name);
                            AutomationProperties.SetName(choose,(retry?"Retomar atribuição a ":"Escolher ")+target);
                            choose.Click+=(_,_)=>{
                                rows.Children.Clear();
                                compare.IsVisible=toggle.IsVisible=hint.IsVisible=find.IsVisible=false;
                                var question=Label($"Atribuir “{active.Title}” a {target}?",16,bold:true,wrap:true);
                                AutomationProperties.SetLiveSetting(question,AutomationLiveSetting.Polite);
                                var confirm=ActionButton("ConfirmHuman","Confirmar",true);
                                AutomationProperties.SetName(confirm,"Confirmar atribuição a "+target);
                                var cancel=ActionButton("CancelHuman","Cancelar");
                                _cancelChoice=()=>{
                                    _cancelChoice=null;
                                    compare.IsVisible=agents.Length>0;
                                    toggle.IsVisible=hint.IsVisible=find.IsVisible=true;
                                    RenderCandidates();
                                };
                                cancel.Click+=(_,_)=>_cancelChoice?.Invoke();
                                rows.Children.Add(question);
                                rows.Children.Add(Label("A atribuição permite enviar a entrega. Não concede acesso à gestão.",14,Muted,wrap:true));
                                rows.Children.Add(Row("Auto,*",cancel,confirm));
                                confirm.Click+=async (_,_)=>{
                                    if(_orgSave!=null || _review!=null || !ReferenceEquals(data,_snapshot) ||
                                        !_host.InForeground || !SupportsManagement() || !confirm.IsEffectivelyVisible) return;
                                    using var saving=CancellationTokenSource.CreateLinkedTokenSource(_close.Token,_inbox.Ended,assign.Ended);
                                    saving.CancelAfter(TimeSpan.FromSeconds(12));
                                    _cancelChoice=null;
                                    _orgSave=saving;
                                    confirm.IsEnabled=cancel.IsEnabled=toggle.IsEnabled=false;
                                    question.Text="Conferindo atribuição…";
                                    var attempted=false;
                                    var roleChanged=false;
                                    try
                                    {
                                        // Names and roles only help the human distinguish candidates.
                                        // The command still uses the original principal and mission revision.
                                        var fresh=await assign.ReadAsync(_room,saving.Token);
                                        var directory=ContextConsultation.Project(fresh).People;
                                        roleChanged=directory.Any(other=>other.Id==p.Id && other.HumanCandidate && other.Role!=p.Role);
                                        if(fresh.Viewer!=assign.Viewer || fresh.Room!=_room ||
                                            !directory.Any(other=>other.Id==p.Id && other.HumanCandidate && other.Name==p.Name && other.Role==p.Role) ||
                                            !fresh.Missions.Any(m=>m.Id==active.Id && m.Version==active.Version && m.State=="open" && m.Responsible==null && !m.HiddenResponsible) ||
                                            Ambiguous(p,directory) || MemberName(p,directory)!=MemberName(p,data.People) ||
                                            !ReferenceEquals(data,_snapshot) || !_host.InForeground || !SupportsManagement()) return;
                                        saving.Token.ThrowIfCancellationRequested();
                                        var choice=new Mai.Context.HumanAssignment(active.Id,p.Id,active.Version);
                                        // The same choice against the same revision has one stable key, even after restart.
                                        var bytes=System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new {assign.Viewer,_room,choice});
                                        var key=new Guid(System.Security.Cryptography.SHA256.HashData(bytes).AsSpan(0,16));
                                        attempted=true;
                                        await assign.AssignAsync(_room,key,choice,saving.Token);
                                    }
                                    catch(Exception e) when(e is not OutOfMemoryException) { /* Consult the live mission even after response loss. */ }
                                    finally
                                    {
                                        if(_orgSave==saving)
                                        {
                                            _orgSave=null;
                                            if(ReferenceEquals(data,_snapshot) && _host.InForeground)
                                            {
                                                if(attempted) _assignmentCheck=(active.Id,p.Id,active.Version);
                                                else
                                                {
                                                    _assignmentCheck=null;
                                                    _orgNotice=roleChanged
                                                        ? "Atribuição não enviada. Confira a nova função em Pessoas."
                                                        : "Atribuição não enviada. Confira a equipe e a missão.";
                                                }
                                                await NavigateAsync();
                                            }
                                        }
                                    }
                                };
                            };
                            rows.Children.Add(choose);
                        }
                    }
                    if(rows.Children.Count==0) rows.Children.Add(Label("Nenhuma pessoa encontrada.",15,Muted));
                }
                find.TextChanged+=(_,_)=>RenderCandidates();
                void ShowOptions(bool agent)
                {
                    if(_cancelChoice!=null) return;
                    list.IsVisible=!list.IsVisible || comparing!=agent;
                    _compareMission=null;
                    comparing=agent;
                    hint.Text=agent?"Só consulta. Atribuição a agentes indisponível. Orçamento desta missão sem confirmação.":humanHint;
                    toggle.Content=(list.IsVisible && !agent?"Ocultar pessoas":"Pessoas")+$" · {people.Length}";
                    compare.Content=(list.IsVisible && agent?"Ocultar agentes":"Agentes")+$" · {agents.Length}";
                    AutomationProperties.SetName(toggle,toggle.Content.ToString());
                    AutomationProperties.SetName(compare,compare.Content.ToString());
                    find.Text="";
                    if(list.IsVisible) RenderCandidates();
                }
                if(_compareMission==active.Id && agents.Length>0)
                {
                    ShowOptions(true);
                    if(Math.Max(people.Length,agents.Length)>5) find.Text=_agentFilter;
                    _agentFilter="";
                }
                toggle.Click+=(_,_)=>ShowOptions(false);
                compare.Click+=(_,_)=>ShowOptions(true);
                if(people.Length>0 && agents.Length>0) body.Children.Add(Row("*,*",toggle,compare));
                else body.Children.Add(agents.Length>0?compare:toggle);
                body.Children.Add(list);
            }
            if(TeamOf(active) is {} coordinator)
                body.Children.Add(Label("Equipe da missão · "+coordinator.Name,15,wrap:true));
            if(Planned(active) && controls?.Profiles.FirstOrDefault(p=>p.Id==active.Person) is {} agent && Can(OrgOp.EditAgent))
            {
                Entry("OrgPlan","Perfil de "+Owner(active),agent.Summary,
                    ()=>_editing=new(Guid.NewGuid(),controls.Revision,OrgOp.EditAgent,agent.Id));
                body.Children.Add(Label("Sem provedor conectado. Para prosseguir manualmente, troque o responsável.",15,Muted,wrap:true));
            }
            if (active.Acceptance.Length!=0)
            {
                body.Children.Add(Label("Critério",14,Muted,true));
                body.Children.Add(Label(active.Acceptance,16,wrap:true));
            }
            if(active.HasGuidance) Entry("OpenGuidance","Orientações","Consultar versões",()=>_guidance=true);
            else MissionInstructions(body,active);
            MissionFile(body,data,active.Id);
            if(_host.Organization is IMissionResources)
            {
                int count=data.Plans?.Count(p=>p.Mission==active.Id)??0;
                Entry("OrgResources","Recursos",count>0?$"Estimativas · {count}":plan?"Planejar uso e consultar execução":"Consultar execução",()=>_resources=true);
            }
            void Follow(string id)
            {
                if(!_path.Contains(id)) _path.Push(id);
                else while(_path.Peek()!=id) _path.Pop();
            }
            if(data.Missions.FirstOrDefault(m=>m.Id==active.Parent) is {} parent)
                Entry("OrgParent","Missão principal",parent.Title+" · "+Status(parent),()=>Follow(parent.Id));
            var children=data.Missions.Where(m=>m.Parent==active.Id).OrderBy(m=>m.Closed()).ToArray();
            if(children.Length>0)
            {
                int lost=children.Count(m=>m.Lost());
                int done=children.Count(m=>m.State=="done");
                var summary=lost==children.Length?"":$" · {done} de {children.Length-lost} concluídas";
                if(lost>0) summary+=" · "+lost+" sem conclusão";
                body.Children.Add(Label("Subtarefas"+summary,15,Muted,true,true));
                if(!active.Closed() && children.Any(m=>!m.Closed()))
                    body.Children.Add(Label("A entrega da missão não conclui as subtarefas.",14,Muted,wrap:true));
                var list=new StackPanel{Spacing=4};
                body.Children.Add(list);
                int offset=0;
                var more=ActionButton("OrgMoreChildren","Mais subtarefas");
                void AppendChildren()
                {
                    foreach(var child in children.Skip(offset).Take(4))
                        Entry("OrgChild",child.Title,Status(child)+" · "+Owner(child),()=>Follow(child.Id),list);
                    offset+=4;
                    more.IsVisible=offset<children.Length;
                }
                more.Click+=(_,_)=>AppendChildren();
                AppendChildren();
                body.Children.Add(more);
            }
            if(!active.Closed() && graph.Upstream(active).ToArray() is {Length:>0} causes)
            {
                body.Children.Add(Label("Para liberar "+active.Title,14,Muted,true,true));
                foreach(var (cause,path) in causes)
                    Entry("OrgCause",cause.Title,Status(cause)+" · "+Owner(cause)+"\n→ "+path,()=>Follow(cause.Id));
            }
            if(active.Dependencies.Length>0)
            {
                body.Children.Add(Label($"Dependências diretas concluídas · {graph.Completed(active)} de {active.Dependencies.Length}",14,Muted,true,true));
            }
            foreach(var id in active.Dependencies)
            {
                var dependency=data.Missions.FirstOrDefault(m=>m.Id==id);
                if (dependency==null)
                    body.Children.Add(Label("Etapa indisponível",16,Muted,wrap:true));
                else if(_path.Contains(id)) body.Children.Add(Label(dependency.Title+" · "+Status(dependency),15,Muted,wrap:true));
                else Entry("OrgDependency",dependency.Title,Status(dependency)+" · "+Owner(dependency),()=>_path.Push(id));
            }
            var submission=controls?.Deliveries.SingleOrDefault(d=>d.Mission==active.Id);
            if(active.HasResult || active.State is ("review" or "done") && submission?.Options is {Length:>0} && submission.Round>1)
                Entry("OpenResult","Resultado","Consultar entregas",()=>{_resultPosition=null; _resultView=true;});
            if (submission!=null)
            {
                if(submission.Feedback!="")
                {
                    body.Children.Add(Label(submission.Feedback,16,wrap:true));
                }
                if(submission.Result!="")
                {
                    body.Children.Add(Label($"Entrega {submission.Round}",14,Muted,true));
                    foreach(var part in submission.Latest)
                    {
                        var pick=submission.Decision?.SingleOrDefault(p=>p.Item==part.Item);
                        var selected=active.State=="done" && pick!=null ?
                            submission.Options!.Single(v=>v.Item==part.Item && v.Round==pick.Round):part;
                        ShowVariant(body,active.Id,selected);
                        if(pick!=null && active.State!="done") body.Children.Add(Label(ChoiceText(pick),15,Accent,wrap:true));
                        else if(pick?.Comment.Length>0) body.Children.Add(Label(pick.Comment,15,Muted,wrap:true));
                    }
                }
                if(active.Person==data.Binding.PrincipalId && active.State is "ready" or "in_progress")
                    Edit(OrgOp.Submit,_reviewDrafts.ContainsKey(active.Id)?"Retomar entrega":controls!.Reviewers.Length==0?"Preparar rascunho":active.State=="ready"?"Entregar resultado":"Corrigir entrega",active.Id,true);
                ReviewActions(active,submission);
                if(active.State=="done" && submission.Decision is {} final)
                    body.Children.Add(ExportButton(active,submission,()=>final));
                AdjustmentHistory(body,submission);
            }
            var successors=data.Missions.Where(m=>m.Dependencies.Contains(active.Id)).ToArray();
            if(successors.Length>0)
            {
                body.Children.Add(Label("Próximas etapas",14,Muted,true));
                foreach(var next in successors)
                {
                    if(_path.Contains(next.Id))
                        body.Children.Add(Label(next.Title+" · "+Status(next),15,Muted,wrap:true));
                    else Entry("OrgNext",next.Title,Status(next)+" · "+Owner(next),()=>_path.Push(next.Id));
                }
            }
            if(active.State is not ("done" or "cancelled" or "failed") &&
                controls?.Units.Any(u=>!u.Missions.Contains(active.Id))==true)
                Edit(OrgOp.Team,TeamOf(active)==null?"Definir equipe":"Trocar equipe",active.Id);
            if (controls?.Editable.Contains(active.Id)==true)
            {
                if (controls.Humans.Any(p=>p!=active.Person) || controls.Profiles.Any(p=>p.Id!=active.Person)) Edit(OrgOp.Assign,active.Person==null?"Atribuir":"Trocar responsável",active.Id,active.Person==null);
                Edit(OrgOp.CreateChild,"Nova subtarefa",active.Id);
                if (Requirements(data,active).Any()) Edit(OrgOp.Depend,"Adicionar dependência",active.Id);
                else if(Can(OrgOp.Depend)) ExplainCycles(body,data,active);
                Edit(OrgOp.EditMission,"Editar missão",active.Id);
                if(!_reviewDrafts.ContainsKey(active.Id)) Edit(OrgOp.CancelMission,"Cancelar missão",active.Id);
                else if(Can(OrgOp.CancelMission)) body.Children.Add(Label("Para cancelar, primeiro resolva o rascunho da entrega.",14,Muted,wrap:true));
            }
        }
        else
        {
            Entry("OrgPeople","Equipe",(data.People.Length==1?"1 integrante":data.People.Length+" integrantes")+(controls?.Units.Length>0?" · "+controls.Units.Length+" subequipes":""),()=>_members=true);
            if(data.Proposal is {} proposal) OpenMissionForm(body,data,proposal);
            else Edit(OrgOp.CreateMission,"Nova missão",primary:true);
            Browse(data.Missions,true);
            if (controls?.Resources is {} resources)
            {
                body.Children.Add(Label("Orçamento da organização",16,bold:true));
                if (resources.Length==0) body.Children.Add(Label("Sem orçamento definido",15,Muted,wrap:true));
                foreach(var line in resources) body.Children.Add(Label(line,15,Muted,wrap:true));
            }
            Edit(OrgOp.Rename,"Renomear organização");
        }
    }
}
