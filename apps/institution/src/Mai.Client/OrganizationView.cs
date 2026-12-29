using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using static Mai.Client.Elements;

namespace Mai.Client;

// Optional, separate authority. Never synthesize these rows from participants,
// the personal plan or labels in a message.
internal sealed record OrgMember(string Id,string Name,string Role,bool LocalOnly=false);
internal sealed record OrgMission(string Id,string Title,string Acceptance,string State,string Assignee,string[] Dependencies,long Version,string? Person,bool HiddenAssignee,int Priority,string Instructions,string? Reason=null,string? Previous=null,string? Due=null,string? Updated=null,long ClosedSequence=0,string? Parent=null);
internal sealed record OrgView(MessagesBinding Binding,string Room,string Name,OrgMember[] People,OrgMission[] Missions,OrgControls? Controls,OrgActivity[]? Activity=null,ResourcePlan[]? Plans=null,MissionRun[]? Runs=null);

internal interface IOrganizationView
{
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
    private Grid? _board;
    private CancellationTokenRegistration _contextEnd;
    private CancellationTokenSource? _review;
    private OrgView? _snapshot;
    private bool _timeline;
    private readonly Stack<string> _path=new();
    private bool _members;
    private string? _teamId,_personId;
    private bool _allWork;
    private string? _roleId;
    private string _peopleQuery="";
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
            var why=Label(_host.Organization==null?
                "Gestão indisponível nesta sessão. O plano pessoal fica neste aparelho e não inicia execuções.":
                "Sem organização acessível nesta conversa. O plano pessoal é privado.",15,Muted,wrap:true);
            why.Name="ManagementUnavailable";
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
        _path.Clear(); _timeline=false; _resources=false;
        _members=false; _peopleQuery=""; _allWork=false; _teamId=_personId=null;
        _browsers.Clear();
        _info.Children.Remove(_board);
        _reviewDrafts.Clear();
        _board=null;
        _info.Children[0].IsVisible=true;
    }

    private void BoardBack()
    {
        if (_orgSave!=null) return;
        if(_board?.Children.LastOrDefault()?.Name is "OrgEvidencePage" or "AuthorChoices")
        {
            _board.Children.RemoveAt(_board.Children.Count-1);
            _board.Children[0].IsVisible=true;
            return;
        }
        if (_editing!=null) { StoreReviewDrafts(); _editing=null; _=NavigateAsync(); return; }
        if (_snapshot!=null && (_path.Count>0 || _members))
        {
            if(_timeline) _timeline=false;
            else if(_resources) _resources=false;
            else if(_path.Count>0) _path.Pop();
            else if(_allWork) _allWork=false;
            else if(_personId!=null) _personId=null;
            else if(_teamId!=null) _teamId=null;
            else { _members=false; _peopleQuery=""; }
            _=NavigateAsync();
        }
        else
        {
            StoreReviewDrafts();
            if(_draftsChanged) DrawBoard(_snapshot);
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
            var data=_resources && !_timeline && _path.TryPeek(out var resourceMission) && source is IMissionResources resources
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
                !source.Supports(data.Binding,_room) || data.People.Length>100 ||
                data.Missions.DistinctBy(m=>m.Id).Count()!=data.Missions.Length ||
                data.People.DistinctBy(p=>p.Id).Count()!=data.People.Length ||
                data.People.Count(p=>p.Id==data.Binding.PrincipalId)!=1) throw new InvalidDataException();
            if ((_editing!=null || _boardDay==DateOnly.FromDateTime(DateTime.Today)) && _snapshot is {} old && old.Controls?.Revision==data.Controls?.Revision && old.Name==data.Name && old.People.SequenceEqual(data.People) &&
                old.Missions.SequenceEqual(data.Missions,OrgMissionEquality.Instance) &&
                (old.Plans??[]).SequenceEqual(data.Plans??[]) &&
                (_editing!=null || MissionRun.Unchanged(old.Runs,data.Runs)) &&
                (old.Activity??[]).SequenceEqual(data.Activity??[])) return;
            if (_editing is {} edit && edit.Revision!=data.Controls?.Revision)
            {
                _editing=null;
                _orgNotice="A equipe mudou. Confira os dados antes de editar.";
            }
            if(source is IOrganizationActions && _snapshot==null && !_draftsChanged && _reviewDrafts.Count==0) RestoreReviewDrafts();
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
            _path.Clear(); _timeline=false; _resources=false;
            _members=false; _peopleQuery=""; _allWork=false; _teamId=_personId=null;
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
        _board.Children.Clear();
        if (data?.Controls is {} current && _editing is {} edit && current.Allowed.Contains(edit.Op))
        {
            EditBoard(data,current,edit);
            return;
        }
        var back=Icon("BoardBack","Voltar",BackPath);
        back.Click+=(_,_)=>BoardBack();
        var active=data?.Missions.FirstOrDefault(m=>m.Id==_path.FirstOrDefault());
        if (data!=null && active==null) { _path.Clear(); _timeline=false; _resources=false; }
        var team=data?.Controls?.Units.FirstOrDefault(u=>u.Id==_teamId);
        var personView=data?.People.FirstOrDefault(p=>p.Id==_personId);
        if(data!=null && team==null && _teamId!=null) _teamId=_personId=null;
        if(data!=null && personView==null) _roleId=_personId=null;
        if(data!=null && _personId==null) _allWork=false;
        var title=Label(_timeline?"Atividade":_resources?"Recursos":active!=null?"Missão":personView!=null?"Perfil":team!=null?"Subequipe":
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
        if (controls==null || controls.Allowed.Length==0 || _host.Organization is not IOrganizationActions) body.Children.Add(Label("Somente leitura",14,Muted));
        // A mission snapshot has no live presence or run data. Runs are scoped to Resources.
        if(!_resources && !_timeline && active?.Closed()!=true)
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
            if(Planned(m)) return m.State=="waiting_dependency"?"Aguarda etapa · Agente local":"Atribuída a agente local";
            return WorkStatus(m.State);
        }
        bool Planned(OrgMission m)=>m.State is ("ready" or "waiting_dependency") &&
            data.People.Any(p=>p.Id==m.Person && p.LocalOnly);
        OrgUnit? TeamOf(OrgMission m)=>controls?.Units.FirstOrDefault(u=>u.Missions.Contains(m.Id));
        bool Available(OrgMission m)=>(m.State=="open" && m.Person==null && !m.HiddenAssignee ||
            m.State=="ready" && m.Person==data.Binding.PrincipalId) &&
            m.Dependencies.All(id=>data.Missions.Any(d=>d.Id==id && d.State=="done"));
        string Owner(OrgMission m)=>data.People.FirstOrDefault(p=>p.Id==m.Person)?.Name??m.Assignee;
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
        Button PersonCard(OrgMember person,OrgMission[] work)
        {
            var profile=controls?.Profiles.SingleOrDefault(p=>p.Id==person.Id);
            var functions=controls?.Links.Where(l=>l.Person==person.Id).Select(l=>l.Role)??[];
            string caption=string.Join(" · ",functions.Prepend(person.Role).Distinct())+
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
            if(team==null || work.Length>0) caption+="\n"+Progress(work);
            var pending=work.Where(m=>!m.Closed()).ToArray();
            if(pending.Length>0)
            {
                var first=pending.OrderByDescending(NeedsAttention).ThenByDescending(m=>m.State=="review")
                    .ThenByDescending(m=>m.Priority).First();
                caption+="\n"+first.Title+" · "+Status(first);
                if(pending.Length>1) caption+=$" · +{pending.Length-1}";
            }
            return Entry("OrgMember",person.Name,caption,()=>_personId=person.Id);
        }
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
                if(m.Closed() && DateTimeOffset.TryParse(m.Updated,out var at)) caption+=" · "+at.LocalDateTime.ToString("dd/MM/yyyy");
                if(graph.First(m)) context+=(context==""?"":" · ")+(graph.Waiting(m)==1?"1 etapa aguarda":$"{graph.Waiting(m)} etapas aguardam");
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
                body.Children.Add(Label(personView.Role,15,Muted,wrap:true));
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
            var find=Input("OrgFindPerson","Nome, função, missão ou subequipe");
            find.Text=_peopleQuery;
            body.Children.Add(find);
            var people=data.People.Select(p=>{
                var work=data.Missions.Where(m=>m.Person==p.Id).ToArray();
                var roles=controls?.Units.SelectMany(t=>t.Seats.Where(s=>s.Person==p.Id).Select(s=>s.Label))??[];
                return (Card:PersonCard(p,work),string.Join(" ",roles.Concat(work.Where(m=>!m.Closed()).Select(m=>m.Title))));
            }).ToArray();
            var none=Label("Nenhuma pessoa ou agente encontrado.",15,Muted,wrap:true);
            AutomationProperties.SetLiveSetting(none,AutomationLiveSetting.Polite);
            body.Children.Add(none);
            void FindPeople()
            {
                if(!ReferenceEquals(_snapshot,data)) return;
                _peopleQuery=find.Text??"";
                foreach(var (card,roles) in people) card.IsVisible=Matches(AutomationProperties.GetName(card)+" "+roles,_peopleQuery);
                none.IsVisible=!people.Any(b=>b.Card.IsVisible);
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
            body.Children.Add(Label(active.Person==null?active.Assignee:"Responsável · "+Owner(active),15,wrap:true));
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
            MissionInstructions(body,active);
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
                if(active.Person!=data.Binding.PrincipalId && active.State=="review")
                {
                    if(submission.SafeToAccept) Edit(OrgOp.Accept,_reviewDrafts.GetValueOrDefault(active.Id)?.Op==OrgOp.Accept?"Retomar revisão":"Revisar e aceitar",active.Id,true);
                    else body.Children.Add(Label("Aceite bloqueado. Outra missão pode iniciar trabalho fora deste escopo.",15,Error,wrap:true));
                    Edit(OrgOp.Return,_reviewDrafts.GetValueOrDefault(active.Id)?.Op==OrgOp.Return?"Retomar ajuste":"Pedir ajuste",active.Id);
                }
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
            Edit(OrgOp.CreateMission,"Nova missão",primary:true);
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
