using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using static Mai.Client.Elements;

namespace Mai.Client;

// Private to the signed-in session. Nothing typed here enters a chat automatically.
internal sealed partial class Planner(DraftBook drafts,string? room,Func<bool> current,Action close) : ContentControl
{
    private WorkPlan Plan=>drafts.Plan(room) ?? throw new PlanError("Reabra o plano.");
    private Action _back=()=>{};
    private TextBlock _error=new();
    private StackPanel _body=new();
    private bool _dirty;
    private int _generation;
    private readonly Stack<Guid> _trail=new();
    private const string Chevron="M9 5 L16 12 L9 19";

    internal void Start()
    {
        if(drafts.Plan(room)!=null) Home();
        else Organization(true);
    }

    internal void Back()
    {
        if (!_dirty) { _back(); return; }
        var previous=Content;
        var leave=_back;
        var content=_body;
        var warning=_error;
        var generation=_generation;
        Page("Descartar alterações?",Resume);
        _body.Children.Add(Label("As alterações ainda não foram salvas.",16,wrap:true));
        ActionRow("PlanContinue","Continuar editando",Resume,true);
        ActionRow("PlanDiscard","Descartar",leave);
        void Resume()
        {
            _body=content;
            _back=leave;
            _error=warning;
            _generation=generation;
            _dirty=true;
            Content=previous;
        }
    }

    private void Page(string name,Action back)
    {
        _back=back;
        _dirty=false;
        var generation=++_generation;
        var go=Icon("PlanBack","Voltar",BackPath);
        go.Click+=(_,_)=>{if(generation==_generation && current()) Back();};
        var top=Row("Auto,*",go,Label(name,20,bold:true));
        top.Margin=new(6,8);
        _body=new StackPanel {Spacing=12,Margin=new(16,16,16,24)};
        _error=Label("",15,Error,wrap:true);
        _error.Name="PlanError";
        _error.Margin=new(16,8);
        _error.IsVisible=false;
        AutomationProperties.SetLiveSetting(_error,AutomationLiveSetting.Assertive);
        Content=Column("Auto,*,Auto",new Border{Background=Brushes.White,Child=top},
            new ScrollViewer{Content=_body},_error);
    }

    private TextBox Field(string name,string hint,int size,string value="")
    {
        var box=Input(name,hint);
        box.Text=value;
        box.MaxLength=size;
        box.TextWrapping=TextWrapping.Wrap;
        box.MaxLines=4;
        var generation=_generation;
        box.PropertyChanged+=(_,e)=>{if(e.Property==TextBox.TextProperty && _generation==generation) _dirty=true;};
        _body.Children.Add(new StackPanel{Spacing=4,Children={Label(hint,14,Muted,true),box}});
        return box;
    }

    private Button ActionRow(string name,string caption,Action? action,bool primary=false)
    {
        var b=ActionButton(name,caption,primary);
        b.HorizontalAlignment=HorizontalAlignment.Stretch;
        var generation=_generation;
        if(action!=null) b.Click+=(_,_)=>{
            if (_generation!=generation || !current() || !b.IsEffectivelyVisible) return;
            try { action(); }
            catch(Exception e) when(e is not OutOfMemoryException)
            {
                _error.Text=e is PlanError ? e.Message : "Não foi possível salvar no aparelho. Tente novamente.";
                _error.IsVisible=true;
            }
        };
        _body.Children.Add(b);
        return b;
    }

    private void Card(string name,string title,string subtitle,Action open,bool blocked=false)
    {
        var b=ActionRow(name,title+". "+subtitle,open);
        b.Background=Brushes.White;
        b.Padding=new(14,12);
        b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        b.Content=Row("*,Auto",new StackPanel{Spacing=5,Children={
            Label(title,16,bold:true,wrap:true),Label(subtitle,14,blocked?Error:Muted,wrap:true)}},Glyph(Chevron,Muted,16));
    }

    private void Organization(bool first)
    {
        var old=drafts.Plan(room);
        Page(first?"Plano pessoal":room==null?"Editar plano":"Organização",first?close:Home);
        if (first) _body.Children.Add(Label(room==null?
            "Só neste aparelho. Não cria uma organização nem envia mensagens. Sair da conta apaga o plano.":
            "Só neste aparelho. Não é enviado à conversa e será apagado ao sair da conta.",15,Muted,wrap:true));
        var name=Field("PlanName",room==null?"Nome do plano":"Nome da organização",80,old?.Name??"");
        ActionRow("SavePlan",first?"Criar plano":"Salvar",()=>{
            var next=WorkPlan.Create(name.Text??"");
            drafts.CommitPlan(room,old,old==null?next:old with {Name=next.Name});
            Home();
        },true);
    }

    private static string Status(WorkPlan plan,Mission mission)
    {
        var missing=plan.Waiting(mission).FirstOrDefault();
        return mission.State switch
        {
            Step.Accepted=>"Concluída no plano pessoal",
            Step.Cancelled=>"Cancelada",
            Step.Blocked=>"Bloqueada · "+mission.Obstacle,
            Step.Underway=>"Em andamento",
            Step.Review=>"Para revisar",
            _ when missing!=null=>(missing.State==Step.Cancelled?"Dependência cancelada · ":"Aguarda · ")+missing.Title,
            _ when mission.Suggested!=null=>"Sem execução · "+plan.Role(mission.Suggested.Value).History[mission.Revision-1].Name,
            _=>"Pronta para começar"
        };
    }

    private void Home()
    {
        var plan=Plan;
        _trail.Clear();
        Page("Plano pessoal",close);
        Card("Organization",plan.Name,room==null?"Só neste aparelho · Sem execução automática":plan.FromFile?"Restaurado de arquivo · Só neste aparelho":"Organização · Só neste aparelho",()=>Organization(false));
        Card("Team",room==null && plan.Team.Length==0?"Equipe (opcional)":"Equipe",plan.Team.Length==0?"Definir pessoas e agentes":
            string.Join(" · ",plan.Team.Take(3).Select(p=>p.Current.Name))+(plan.Team.Length>3?"…":""),Team);
        if(room==null && (SaveTarget!=null || TopLevel.GetTopLevel(this)?.StorageProvider.CanSave==true))
            ActionRow("PlanExport","Exportar plano",()=>Export(plan));
        _body.Children.Add(Label("Missões",19,bold:true));
        ActionRow("NewMission","Nova missão",()=>EditMission(null),true);
        foreach(var m in plan.Missions.OrderBy(m=>m.Closed).ThenByDescending(m=>m.State==Step.Review))
        {
            var status=Status(plan,m);
            if (m.Suggested is {} role && !m.Closed)
            {
                var r=plan.Role(role);
                var summary=r.History[m.Revision-1].Name+(r.Agent?" · Agente inativo":" · Sem convite");
                status=plan.Waiting(m).Any() ? status+"\n"+summary : summary;
            }
            Card("Mission",m.Title,status,()=>Detail(m.Id),!m.Closed &&
                (m.State==Step.Blocked || plan.Waiting(m).Any(d=>d.State==Step.Cancelled)));
        }
    }

    private void Team()
    {
        var plan=Plan;
        Page("Equipe",Home);
        _body.Children.Add(Label("Perfis locais. Não convidam pessoas nem concedem acesso.",15,Muted,wrap:true));
        ActionRow("NewAgent","Configurar agente",()=>EditRole(null,true),true);
        ActionRow("NewPerson","Adicionar pessoa",()=>EditRole(null,false));
        foreach(var p in plan.Team)
            Card("Profile",p.Current.Name,p.Agent?"Agente · Versão "+p.History.Length+" · Inativo":"Pessoa · "+p.Current.Brief,
                ()=>EditRole(p,p.Agent));
    }

    private void EditRole(SuggestedRole? role,bool agent)
    {
        var plan=Plan;
        Page(agent?"Agente local":"Pessoa",Team);
        var name=Field("RoleName","Nome",60,role?.Current.Name??"");
        var brief=Field("Brief",agent?"Instruções":"Função",600,role?.Current.Brief??"");
        if(agent) _body.Children.Add(Label("Inativo · Sem modelo, ferramentas ou orçamento.",14,Muted,wrap:true));
        ActionRow("SaveRole","Salvar perfil",()=>{
            drafts.CommitPlan(room,plan,plan.Configure(role?.Id,agent,name.Text??"",brief.Text??""));
            Team();
        },true);
        if(role?.History.Length>1)
        {
            _body.Children.Add(Label("Versões anteriores",16,bold:true));
            for(int i=role.History.Length-2;i>=0;i--)
                _body.Children.Add(Label($"{i+1} · {role.History[i].Name}\n{role.History[i].Brief}",15,Muted,wrap:true));
        }
    }

    private void EditMission(Mission? item)
    {
        var plan=Plan;
        Page(item==null?"Nova missão":"Editar missão",item==null?Home:()=>Detail(item.Id));
        var title=Field("MissionTitle","Objetivo",100,item?.Title??"");
        var acceptance=Field("Acceptance","Como conferir o resultado?",300,item?.Acceptance??"");
        var who=item?.Suggested;
        if(plan.Team.Length>0)
        {
            _body.Children.Add(Label("Responsável sugerido",15,Muted,true));
            var group=Guid.NewGuid().ToString("N");
            void Choice(Guid? id,string name)
            {
                var radio=new RadioButton{Name="ChooseRole",GroupName=group,MinHeight=48,
                    Content=Label(name,15,wrap:true),IsChecked=who==id};
                AutomationProperties.SetName(radio,name);
                radio.IsCheckedChanged+=(_,_)=>{if(radio.IsChecked==true && who!=id){who=id;_dirty=true;}};
                _body.Children.Add(radio);
            }
            Choice(null,"Você");
            foreach(var p in plan.Team) Choice(p.Id,p.Current.Name+(p.Agent?" · Agente inativo":" · Sem convite"));
            if(item?.Suggested is {} role && plan.Role(role).History.Length!=item.Revision)
                _body.Children.Add(Label("Salvar usará a versão atual do perfil.",14,Muted,wrap:true));
        }
        var options=plan.Missions.Where(m=>m.Id!=item?.Id && (m.State!=Step.Cancelled ||
            item?.Needs.Contains(m.Id)==true)).ToArray();
        var dependencies=new List<(Guid Id,CheckBox Box)>();
        if(options.Length>0) _body.Children.Add(Label("Depende de",15,Muted,true));
        foreach(var m in options)
        {
            var text=m.Title+(m.State==Step.Cancelled?" · Cancelada":"");
            var check=new CheckBox{Name="DependsOn",Content=Label(text,15,wrap:true),MinHeight=48,
                IsChecked=item?.Needs.Contains(m.Id)==true};
            AutomationProperties.SetName(check,text);
            check.IsCheckedChanged+=(_,_)=>_dirty=true;
            dependencies.Add((m.Id,check));
            _body.Children.Add(check);
        }
        ActionRow("SaveMission","Salvar missão",()=>{
            var next=plan.Define(item?.Id,title.Text??"",acceptance.Text??"",who,
                dependencies.Where(d=>d.Box.IsChecked==true).Select(d=>d.Id).ToArray());
            drafts.CommitPlan(room,plan,next);
            if(item==null) Home(); else Detail(item.Id);
        },true);
    }

    private void Detail(Guid id)
    {
        var plan=Plan;
        var m=plan.Find(id);
        Page("Missão",()=>{ if(_trail.TryPop(out var previous)) Detail(previous); else Home(); });
        _body.Children.Add(Label(m.Title,21,bold:true,wrap:true));
        _body.Children.Add(Label(Status(plan,m),15,m.State==Step.Blocked?Error:Accent,true,true));
        _body.Children.Add(Label("Critério",14,Muted,true));
        _body.Children.Add(Label(m.Acceptance,16,wrap:true));
        if(m.Suggested is {} key)
        {
            var role=plan.Role(key);
            var profile=role.History[m.Revision-1];
            _body.Children.Add(Label($"{profile.Name} · Versão {m.Revision}\n{profile.Brief}",15,wrap:true));
            _body.Children.Add(Label(role.Agent?"Sem execução autorizada.":"Nenhum convite enviado.",14,Muted,wrap:true));
        }
        if(m.Needs.Length>0)
        {
            _body.Children.Add(Label("Dependências",14,Muted,true));
            foreach(var dep in m.Needs.Select(plan.Find))
                Card("Dependency",dep.Title,Status(plan,dep),()=>{ _trail.Push(id); Detail(dep.Id); });
        }
        void Change(Step next)
        {
            drafts.CommitPlan(room,plan,plan.Move(id,next));
            Detail(id);
        }
        if(m.Attempts is {Length:>0} history)
        {
            void Delivery(StackPanel destination,ReviewEntry a,string title)
            {
                destination.Children.Add(Label(title,14,Muted,true));
                destination.Children.Add(Label(a.Result,16,wrap:true));
                destination.Children.Add(Label("Evidência · "+a.Evidence,15,Muted,wrap:true));
                if(a.Correction!=null) destination.Children.Add(Label("Ajuste · "+a.Correction,15,Accent,wrap:true));
            }
            Delivery(_body,history[^1],history[^1].Correction==null?"Resultado atual":"Último resultado");
            if(history.Length>1)
            {
                var prior=new StackPanel {Spacing=8};
                for(var i=history.Length-2;i>=0;i--) Delivery(prior,history[i],"Entrega "+(i+1));
                _body.Children.Add(new Expander{Name="PastReviews",Header="Histórico de ajustes",
                    HorizontalAlignment=HorizontalAlignment.Stretch,Content=prior});
            }
        }
        if (m.Closed) return;
        switch(m.State)
        {
            case Step.Ready:
                if(m.Suggested!=null)
                    ActionRow("TakeOver","Assumir missão",()=>{
                        drafts.CommitPlan(room,plan,plan.Define(m.Id,m.Title,m.Acceptance,null,m.Needs));
                        Detail(id);
                    },true);
                else if(!plan.Waiting(m).Any()) ActionRow("BeginMission","Começar",()=>Change(Step.Underway),true);
                ActionRow("EditMission","Editar",()=>EditMission(m));
                break;
            case Step.Underway:
                ActionRow("SubmitMission","Registrar resultado",()=>Transition(m,Step.Review),true);
                ActionRow("BlockMission","Marcar impedimento",()=>Transition(m,Step.Blocked));
                break;
            case Step.Blocked:
                ActionRow("ResumeMission","Retomar",()=>Change(Step.Underway),true);
                break;
            case Step.Review:
                ActionRow("AcceptMission","Concluir missão local",()=>Change(Step.Accepted),true);
                if (m.Attempts!.Length<30) ActionRow("ReviseMission","Revisar e ajustar",()=>Transition(m,Step.Underway));
                else _body.Children.Add(Label("Limite de 30 entregas atingido.",14,Muted,wrap:true));
                break;
        }
        ActionRow("CancelMission","Cancelar missão",()=>Transition(m,Step.Cancelled)).Foreground=Error;
    }

    private void Transition(Mission m,Step next)
    {
        var plan=Plan;
        Page(next switch{Step.Cancelled=>"Cancelar missão",Step.Review=>"Resultado",Step.Blocked=>"Impedimento",_=>"Ajuste"},
            ()=>Detail(m.Id));
        _body.Children.Add(Label(m.Title,19,bold:true,wrap:true));
        if (next==Step.Cancelled)
        {
            _body.Children.Add(Label("A missão ficará no histórico. Quem depende dela continuará bloqueado.",15,Muted,wrap:true));
            ActionRow("ConfirmCancel","Confirmar cancelamento",()=>{
                drafts.CommitPlan(room,plan,plan.Move(m.Id,next)); Detail(m.Id);
            }).Foreground=Error;
            return;
        }
        var note=Field("WorkNote",next switch{Step.Review=>"Resultado",Step.Blocked=>"O que impede o avanço?",_=>"O que precisa mudar?"},
            next==Step.Review?500:250);
        var proof=next==Step.Review?Field("Evidence","Evidência",300):null;
        ActionRow("CommitStep",next==Step.Review?"Revisar resultado":"Salvar",()=>{
            drafts.CommitPlan(room,plan,plan.Move(m.Id,next,note.Text,proof?.Text)); Detail(m.Id);
        },true);
    }
}
