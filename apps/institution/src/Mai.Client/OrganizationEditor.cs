using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using static Mai.Client.Elements;

namespace Mai.Client;

internal sealed partial class ThreadView
{
    private OrgChange? _editing;
    private CancellationTokenSource? _orgSave;
    private string? _orgNotice;

    private static IEnumerable<OrgMission> Requirements(OrgView data,OrgMission current)
    {
        var unavailable=new MissionDependencies(data.Missions).Successors(current);
        return data.Missions.Where(m=>m.Id!=current.Id && !unavailable.ContainsKey(m.Id) && !current.Dependencies.Contains(m.Id)
            && m.State is not ("failed" or "cancelled"));
    }

    private static void ExplainCycles(StackPanel form,OrgView data,OrgMission mission)
    {
        var previous=new MissionDependencies(data.Missions).Successors(mission);
        var cycle=data.Missions.Where(m=>previous.ContainsKey(m.Id) && !m.Lost()).ToArray();
        if(cycle.Length==0) return;
        var why=ActionButton("OrgCycles",$"Etapas que criariam um ciclo · {cycle.Length}");
        var reasons=new StackPanel{Spacing=6,IsVisible=false};
        why.Click+=(_,_)=>{
            if(reasons.Children.Count==0)
            {
                reasons.Children.Add(Label("Estas etapas já dependem desta missão. Escolher uma delas criaria um ciclo.",15,Muted,wrap:true));
                foreach(var step in cycle)
                    reasons.Children.Add(Label(MissionDependencies.Chain(step,previous,reverse:true),15,wrap:true));
            }
            reasons.IsVisible=!reasons.IsVisible;
        };
        form.Children.Add(why);
        form.Children.Add(reasons);
    }

    private static void MissionInstructions(StackPanel form,OrgMission mission)
    {
        if(string.IsNullOrWhiteSpace(mission.Instructions)) return;
        form.Children.Add(Label("Orientações e restrições",14,Muted,true,true));
        form.Children.Add(Label(mission.Instructions,16,wrap:true));
    }

    private void EditBoard(OrgView data,OrgControls controls,OrgChange edit)
    {
        var heading=edit.Op switch
        {
            OrgOp.PlanResource=>edit.Plan==null?"Planejar recurso":"Editar estimativa",
            OrgOp.RemoveResource=>"Retirar estimativa",
            OrgOp.CancelMission=>"Cancelar missão",OrgOp.Replan=>"Replanejar missão",
            OrgOp.Join when edit.Target!="" && _teamId!=null=>"Adicionar função",
            OrgOp.Join=>"Adicionar integrante",OrgOp.Leave=>"Remover função",OrgOp.Transfer=>"Transferir função",
            OrgOp.Rename=>"Renomear organização",OrgOp.CreateUnit=>"Nova subequipe",OrgOp.Team=>"Definir equipe",
            OrgOp.Link=>"Vincular função",OrgOp.CreateAgent=>"Novo agente",OrgOp.EditAgent=>"Editar agente",
            OrgOp.CreateChild=>"Nova subtarefa",OrgOp.CreateMission=>"Nova missão",OrgOp.EditMission=>"Editar missão",
            OrgOp.Recover=>"Assumir missão",OrgOp.Assign=>"Atribuir missão",OrgOp.Depend=>"Adicionar dependência",
            OrgOp.Revoke=>"Revogar permissão",OrgOp.RemoveTools=>"Remover ferramentas",
            OrgOp.Submit=>"Entrega",OrgOp.Accept=>"Confirmar aceite",OrgOp.Return=>"Pedir ajuste",
            _=>throw new InvalidOperationException()
        };
        var back=Icon("OrgBack","Voltar",BackPath);
        back.Click+=(_,_)=>BoardBack();
        var header=Row("Auto,*",back,Label(heading,19,bold:true,wrap:true));
        header.Margin=new(6,8);
        var form=new StackPanel {Margin=new(16,14),Spacing=12};
        var preview=new StackPanel();
        bool draftOnly=edit.Op==OrgOp.Submit && controls.Reviewers.Length==0;
        var save=ActionButton("OrgSave",draftOnly?"Guardar rascunho":edit.Op switch {
            OrgOp.PlanResource=>"Salvar estimativa",OrgOp.RemoveResource=>"Retirar do plano",
            OrgOp.Revoke=>"Revogar permissão",OrgOp.RemoveTools=>"Remover todas as ferramentas",
            OrgOp.Submit=>"Enviar para revisão",OrgOp.Accept=>"Aceitar e concluir",OrgOp.Return=>"Pedir ajuste",
            OrgOp.CancelMission=>"Confirmar cancelamento",OrgOp.Replan=>"Cancelar e criar nova missão",
            OrgOp.Join=>"Adicionar",OrgOp.Transfer=>"Transferir",OrgOp.Leave=>"Remover função",
            OrgOp.Recover=>"Confirmar e assumir",OrgOp.Assign=>"Atribuir",OrgOp.Depend=>"Adicionar",OrgOp.Link=>"Vincular",_=>"Salvar"},true);
        save.HorizontalAlignment=HorizontalAlignment.Stretch;

        var error=Label("",15,Error,wrap:true);
        Func<OrgChange,OrgChange>? readDelivery=null;
        error.Name="OrgProblem";
        error.IsVisible=_draftsChanged && edit.Op is (OrgOp.Accept or OrgOp.Return or OrgOp.Submit);
        if(error.IsVisible) error.Text="Rascunho não salvo. Mantenha a revisão aberta e tente guardar novamente ao voltar.";
        AutomationProperties.SetLiveSetting(error,AutomationLiveSetting.Assertive);
        form.Children.Add(Label(data.Name,15,Muted,true,true));

        TextBox Field(string key,string label,int max,string value="",StackPanel? container=null)
        {
            var box=Input(key,label);
            box.MaxLength=max;
            box.Text=value;
            box.TextWrapping=TextWrapping.Wrap;
            box.MaxLines=5;
            (container??form).Children.Add(new StackPanel{Spacing=4,Children={Label(label,14,Muted,true,wrap:true),box}});
            return box;
        }
        Func<string> Choose(string key,string label,IEnumerable<(string Id,string Name)> rows,Action<string>? onSelect=null,string? initialId=null)
        {
            var options=rows.ToArray();
            string Display((string Id,string Name) row)
            {
                var same=options.Where(x=>string.Equals(x.Name,row.Name,StringComparison.OrdinalIgnoreCase)).ToArray();
                if(same.Length==1) return row.Name;
                int length=Math.Min(5,row.Id.Length);
                while(length<row.Id.Length && same.Count(x=>x.Id.EndsWith(row.Id[^length..],StringComparison.Ordinal))>1) length++;
                return "#"+row.Id[^length..]+" · "+row.Name;
            }
            var box=new ComboBox{Name=key,MinHeight=48,HorizontalAlignment=HorizontalAlignment.Stretch,
                ItemsSource=options.Select(Display).ToArray(),PlaceholderText="Selecionar"};
            if(initialId!=null) box.SelectedIndex=Array.FindIndex(options,o=>o.Id==initialId);
            AutomationProperties.SetName(box,label);
            if(onSelect!=null) box.SelectionChanged+=(_,_)=>{
                if(box.SelectedIndex>=0) onSelect(options[box.SelectedIndex].Id);
            };
            form.Children.Add(new StackPanel{Spacing=4,Children={Label(label,14,Muted,true),box}});
            return ()=>{
                if (box.SelectedIndex<0) throw new OrgConflict("Escolha uma opção em "+label+".");
                return options[box.SelectedIndex].Id;
            };
        }
        TextBox? name=null,detail=null,model=null,instructions=null;
        Func<string>? person=null,choice=null;
        Func<int?>? priority=null;
        Func<ResourcePlan>? resource=null;
        Func<string?>? deadline=null;
        var mission=edit.Op==OrgOp.CreateChild?null:data.Missions.FirstOrDefault(m=>m.Id==edit.Target);
        var humans=data.People.Where(m=>controls.Humans.Contains(m.Id))
            .Select(m=>(m.Id,Name:m.Id==data.Binding.PrincipalId ? m.Name+" (você)" : m.Name+" · "+m.Role));
        switch(edit.Op)
        {
            case OrgOp.RemoveResource:
                form.Children.Add(Label(mission!.Title,17,bold:true,wrap:true));
                form.Children.Add(Label(edit.Plan!.Summary,16,bold:true,wrap:true));
                form.Children.Add(Label(edit.Plan.Purpose,15,wrap:true));
                form.Children.Add(Label("A estimativa sai do plano. O histórico e as medições permanecem.",15,Muted,wrap:true));
                break;
            case OrgOp.PlanResource:
            {
                var estimate=edit.Plan;
                form.Children.Add(Label(mission!.Title,17,bold:true,wrap:true));
                form.Children.Add(Label("Estimativa sem reserva ou cobrança.",14,Muted,wrap:true));
                var type=Field("OrgResourceType","Recurso",60,estimate?.Type??"");
                var left=new StackPanel{Margin=new(0,0,5,0)};
                var right=new StackPanel{Margin=new(5,0,0,0)};
                form.Children.Add(Row("4*,5*",left,right));
                var amount=Field("OrgAmount","Quantidade",24,estimate?.Quantity.ToString(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"))??"",left);
                var measure=Field("OrgUnitName","Unidade",20,estimate?.Unit??"",right);
                var purpose=Field("OrgPurpose","Uso previsto",200,estimate?.Purpose??"");
                var responsible=Choose("OrgChoice","Responsável",humans,initialId:estimate?.Owner??mission.Person);
                var dueDate=Field("OrgDue","Prazo · DD/MM/AAAA",10,estimate?.Deadline??mission.Deadline()?.ShortDate()??"");
                resource=()=>{
                    var raw=amount.Text?.Trim().Replace(',','.')??"";
                    if(!decimal.TryParse(raw,System.Globalization.NumberStyles.AllowDecimalPoint,
                        System.Globalization.CultureInfo.InvariantCulture,out var quantity) || quantity<=0 ||
                        raw.Contains('.') && raw.Split('.')[1].Length>6)
                        throw new OrgConflict("Use uma quantidade positiva com até seis casas decimais.");
                    if(!DateOnly.TryParseExact(dueDate.Text?.Trim(),"dd/MM/yyyy",System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None,out var day)) throw new OrgConflict("Use uma data válida em DD/MM/AAAA.");
                    return new(estimate?.Id??"",mission.Id,type.Text?.Trim()??"",quantity,measure.Text?.Trim()??"",
                        purpose.Text?.Trim()??"",responsible(),day.DayKey());
                };
                break;
            }
            case OrgOp.RemoveTools:
            case OrgOp.Revoke:
                var access=controls.Restrictions.Single(r=>r.Op==edit.Op && r.Id==edit.Target);
                form.Children.Add(Label(data.People.Single(p=>p.Id==access.Person).Name,18,bold:true,wrap:true));
                form.Children.Add(Label(access.Label,16,wrap:true));
                form.Children.Add(Label(edit.Op==OrgOp.Revoke ?
                    "Esta permissão deixará de valer aqui e nas subequipes que a herdam. As demais permissões serão mantidas." :
                    "A lista de ferramentas deste perfil ficará vazia. As instruções serão preservadas.",15,Muted,wrap:true));
                break;
            case OrgOp.Submit:
            case OrgOp.Accept:
            case OrgOp.Return:
                var delivery=controls.Deliveries.Single(d=>d.Mission==edit.Target);
                form.Children.Add(Label(mission!.Title,18,bold:true,wrap:true));
                form.Children.Add(Label(mission.Acceptance,15,Muted,wrap:true));
                MissionInstructions(form,mission);
                if(edit.Op is OrgOp.Submit or OrgOp.Accept)
                {
                    var pendingChildren=data.Missions.Where(m=>m.Parent==mission.Id && !m.Closed()).ToArray();
                    if(pendingChildren.Length>0)
                    {
                        form.Children.Add(Label("Continuam abertas após o aceite",15,Muted,true,true));
                        foreach(var child in pendingChildren.Take(3))
                            form.Children.Add(Label(child.Title+" · "+child.Assignee,15,wrap:true));
                        if(pendingChildren.Length>3)
                            form.Children.Add(Label("E mais "+(pendingChildren.Length-3)+" na missão principal.",14,Muted,wrap:true));
                    }
                }
                if(edit.Op==OrgOp.Submit)
                {
                    var reviewers=data.People.Where(p=>controls.Reviewers.Contains(p.Id)).Select(p=>p.Name).ToArray();
                    form.Children.Add(Label(draftOnly?
                        "Ainda não há outra pessoa habilitada para revisar. Guarde o rascunho neste aparelho até haver um revisor.":
                        "Pode revisar · "+string.Join(", ",reviewers.Take(3))+(reviewers.Length>3?$" e mais {reviewers.Length-3}":""),
                        15,draftOnly?Muted:Accent,wrap:true));
                }
                readDelivery=DeliveryForm(form,mission,delivery,edit,error,preview,save);
                if(edit.Op==OrgOp.Accept)
                {
                    var next=data.Missions.Where(m=>m.State=="waiting_dependency" && m.Dependencies.Contains(mission.Id)).ToArray();
                    if(next.Length>0) form.Children.Add(Label("Após o aceite",15,bold:true));
                    foreach(var step in next)
                    {
                        bool waiting=step.Dependencies.Any(id=>id!=mission.Id && !data.Missions.Any(m=>m.Id==id && m.State=="done"));
                        string effect=waiting?"Ainda aguarda outra etapa":step.Person==null?"Aguarda responsável":
                            controls.Profiles.Any(p=>p.Id==step.Person)?"Atribuída a agente local":"Pronta para iniciar";
                        form.Children.Add(Label(step.Title+" · "+effect,15,Muted,wrap:true));
                    }
                }
                break;
            case OrgOp.CreateAgent:
            case OrgOp.EditAgent:
                var profile=controls.Profiles.SingleOrDefault(p=>p.Id==edit.Target);
                var affected=controls.Units.Where(t=>t.Includes(edit.Target)).Select(t=>t.Name).ToArray();
                if(affected.Length>0)
                    form.Children.Add(Label("O perfil é compartilhado por todas as subequipes do agente. "+
                        "Equipes atuais · "+string.Join(", ",affected),15,Muted,wrap:true));
                name=Field("OrgName","Nome",60,data.People.SingleOrDefault(p=>p.Id==edit.Target)?.Name??"");
                detail=Field("OrgDetail","Instruções",800,profile?.Instructions??"");
                if(profile!=null) CompareInstructions(form,profile,detail,edit,save);
                model=Field("OrgModel","Modelo preferido (opcional)",100,profile?.Model??"");
                form.Children.Add(Label("Deixe em branco para retirar a preferência. Sem provedor conectado, o agente não executa missões.",15,Muted,wrap:true));
                if(profile!=null)
                {
                    var impact=Label("",14,Accent,wrap:true);
                    AutomationProperties.SetLiveSetting(impact,AutomationLiveSetting.Polite);
                    form.Children.Add(impact);
                    int open=data.Missions.Count(m=>m.Person==profile.Id && m.State is not ("done" or "failed" or "cancelled"));
                    void Impact()
                    {
                        var version=(detail.Text??"").Trim()==profile.Instructions?profile.Revision:profile.Revision+1;
                        impact.Text=$"Ao salvar · Instruções v{version} · {open} {(open==1?"missão aberta":"missões abertas")}";
                    }
                    detail.PropertyChanged+=(_,e)=>{if(e.Property==TextBox.TextProperty) Impact();};
                    Impact();
                }
                break;
            case OrgOp.Rename:
            case OrgOp.CreateUnit:
                name=Field("OrgName","Nome",80,edit.Op==OrgOp.Rename?data.Name:"");
                break;
            case OrgOp.Link:
                person=Choose("OrgPerson","Pessoa",humans.Where(m=>m.Id!=data.Binding.PrincipalId));
                choice=Choose("OrgChoice","Função",[("coordinates","Coordenação"),("reviews","Revisão"),("supports","Apoio")]);
                form.Children.Add(Label("O vínculo não concede permissões.",15,Muted,wrap:true));
                break;
            case OrgOp.CancelMission:
            case OrgOp.Replan:
                form.Children.Add(Label(mission!.Title,18,bold:true,wrap:true));
                if(data.Plans?.Any(p=>p.Mission==mission.Id)==true)
                    form.Children.Add(Label("As estimativas ficam no histórico da missão original.",15,Muted,wrap:true));
                if(edit.Op==OrgOp.CancelMission)
                {
                    form.Children.Add(Label("O cancelamento é definitivo. A missão fica no histórico.",15,Muted,wrap:true));
                    detail=Field("OrgDetail","Motivo do cancelamento",300);
                }
                else
                {
                    form.Children.Add(Label("A missão “"+mission.Title+"” será cancelada. A nova mantém responsável, equipe, prioridade, orientações e critérios.",15,Muted,wrap:true));
                    name=Field("OrgName","Novo objetivo",100,mission.Title.Length<=88?mission.Title+" (revisado)":"");
                    foreach(var dep in data.Missions.Where(m=>mission.Dependencies.Contains(m.Id)))
                        form.Children.Add(Label((dep.Lost()?"Retirar · ":"Manter · ")+dep.Title+" · "+WorkStatus(dep.State),15,wrap:true));
                    choice=Choose("OrgChoice","Nova dependência",new[]{(Id:"none",Name:"Sem nova dependência")}
                        .Concat(data.Alternatives(mission).Select(m=>(m.Id,m.Title+" · "+WorkStatus(m.State)))));
                }
                if(data.Missions.Any(m=>m.Parent==mission.Id && !m.Closed()))
                    form.Children.Add(Label("As subtarefas abertas continuam vinculadas à missão cancelada.",15,Muted,wrap:true));
                var affectedIds=data.Impact([mission.Id]);
                var downstream=data.Missions.Where(m=>m.Id!=mission.Id && affectedIds.Contains(m.Id)).ToArray();
                if(downstream.Length>0)
                {
                    form.Children.Add(Label("Etapas afetadas · "+downstream.Length,16,bold:true,wrap:true));
                    form.Children.Add(Label("Estas etapas continuarão bloqueadas. Revise cada uma para retomar o trabalho.",15,Muted,wrap:true));
                    foreach(var step in downstream.OrderByDescending(m=>m.Dependencies.Contains(mission.Id)))
                        form.Children.Add(Label(step.Title+(step.Dependencies.Contains(mission.Id)?" · Direta":" · Indireta"),15,wrap:true));
                }
                break;
            case OrgOp.CreateChild:
            case OrgOp.CreateMission:
            case OrgOp.EditMission:
                if(edit.Op==OrgOp.CreateChild)
                {
                    form.Children.Add(Label("Missão principal · "+data.Missions.Single(m=>m.Id==edit.Target).Title,16,bold:true,wrap:true));
                    form.Children.Add(Label("A subtarefa tem aceite próprio. Para bloquear a missão até a conclusão, adicione uma dependência.",15,Muted,wrap:true));
                }
                name=Field("OrgName","Objetivo",100,mission?.Title??"");
                detail=Field("OrgDetail","Critério de aceite",300,mission?.Acceptance??"");
                // Never truncate a longer description created outside this editor.
                if(mission!=null && mission.Instructions!="" && !Creation.Printable(mission.Instructions,800))
                    MissionInstructions(form,mission);
                else
                {
                    instructions=Field("OrgInstructions","Orientações e restrições (opcional)",800,edit.Instructions??mission?.Instructions??"");
                    if(edit.Instructions!=null) form.Children.Add(Label("Versão anterior em rascunho. Confira antes de salvar.",14,Accent,wrap:true));
                }
                var levels=new[]{0,50,100};
                int original=mission?.Priority??0;
                if(!levels.Contains(original)) levels=[original,..levels];
                var priorities=new ComboBox{Name="OrgPriority",ItemsSource=levels.Select(PriorityLabel).ToArray(),
                    HorizontalAlignment=HorizontalAlignment.Stretch,MinHeight=48,SelectedIndex=Array.IndexOf(levels,original)};
                AutomationProperties.SetName(priorities,"Prioridade");
                form.Children.Add(new StackPanel{Spacing=4,Children={Label("Prioridade",14,Muted,true),priorities}});
                priority=()=>priorities.SelectedIndex<0 || levels[priorities.SelectedIndex]==original?
                    null:levels[priorities.SelectedIndex];
                var initial=mission?.Deadline()?.ShortDate()??"";
                var date=Field("OrgDue","Prazo opcional · DD/MM/AAAA",10,initial);
                Button QuickDate(string key,string caption,int? days)
                {
                    var button=ActionButton(key,caption);
                    button.Click+=(_,_)=>date.Text=days==null?"":DateOnly.FromDateTime(DateTime.Today).AddDays(days.Value).ShortDate();
                    return button;
                }
                form.Children.Add(Row("*,*,*",QuickDate("OrgToday","Hoje",0),QuickDate("OrgTomorrow","Amanhã",1),
                    QuickDate("OrgNoDate","Limpar",null)));
                deadline=()=>{
                    var raw=date.Text?.Trim()??"";
                    if(raw==initial) return null;
                    if(raw=="") return "";
                    if(!DateOnly.TryParseExact(raw,"dd/MM/yyyy",System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None,out var day)) throw new OrgConflict("Use uma data válida em DD/MM/AAAA.");
                    return day.DayKey();
                };
                if(mission==null) form.Children.Add(Label("Exige evidência e revisão por outra pessoa.",15,Muted,wrap:true));
                break;
            case OrgOp.Join when edit.Target=="":
                var unit=controls.Units.Single(t=>t.Id==_teamId);
                form.Children.Add(Label(unit.Name,18,bold:true,wrap:true));
                person=Choose("OrgChoice","Pessoa ou agente",data.People.Where(p=>!unit.Includes(p.Id))
                    .Select(p=>(p.Id,p.Name+" · "+p.Role)));
                name=Field("OrgRoleName","Função (opcional)",100);
                choice=()=>unit.Id;
                break;
            case OrgOp.Join:
            case OrgOp.Leave:
            case OrgOp.Transfer:
                var from=edit.Op==OrgOp.Join?null:controls.Units.Single(t=>t.Seats.Any(s=>s.Id==edit.Target));
                var who=from?.Seats.Single(s=>s.Id==edit.Target).Person??edit.Target;
                var member=data.People.Single(p=>p.Id==who);
                form.Children.Add(Label(member.Name,18,bold:true,wrap:true));
                if(from==null) form.Children.Add(Label(member.Role,15,Muted,wrap:true));
                if(from!=null)
                {
                    var selected=from.Seats.Single(s=>s.Id==edit.Target);
                    form.Children.Add(Label((edit.Op==OrgOp.Leave?"Remover ":"Transferir ")+selected.Label+" de "+from.Name,16,bold:true,wrap:true));
                    var remaining=from.Seats.Where(s=>s.Person==who && s.Id!=selected.Id).Select(s=>s.Label).ToArray();
                    form.Children.Add(Label(remaining.Length==0?"Última função. Ao confirmar, "+member.Name+" sai de "+from.Name+".":
                        "Mantém em "+from.Name+" · "+string.Join(", ",remaining),15,wrap:true));
                    var kept=data.Missions.Where(m=>m.Person==who && from.Missions.Contains(m.Id) &&
                        m.State is not ("done" or "cancelled" or "failed")).ToArray();
                    form.Children.Add(Label("O vínculo com a organização e as atribuições continuam iguais.",15,Muted,wrap:true));
                    if(kept.Length>0) form.Children.Add(Label("Missões mantidas em "+from.Name,15,bold:true,wrap:true));
                    foreach(var m in kept) form.Children.Add(Label(m.Title+" · "+WorkStatus(m.State),15,wrap:true));
                }
                if(edit.Op==OrgOp.Join)
                {
                    if(_teamId!=null)
                    {
                        form.Children.Add(Label(controls.Units.Single(t=>t.Id==_teamId).Name,16,bold:true,wrap:true));
                        choice=()=>_teamId;
                        name=Field("OrgRoleName","Nova função",100);
                    }
                    else
                    {
                        choice=Choose("OrgChoice","Subequipe de destino",controls.Units.Where(t=>!t.Includes(who)).Select(t=>(t.Id,t.Name)));
                        name=Field("OrgRoleName","Função (opcional)",100);
                    }
                }
                if(edit.Op==OrgOp.Transfer)
                    choice=Choose("OrgChoice","Subequipe de destino",controls.Units.Where(t=>
                        !t.ContainsRole(who,from!.Seats.Single(s=>s.Id==edit.Target).Role)).Select(t=>(t.Id,t.Name)));
                break;
            case OrgOp.Team:
                form.Children.Add(Label(mission!.Title,18,bold:true,wrap:true));
                choice=Choose("OrgChoice","Equipe que coordena",controls.Units
                    .Where(t=>!t.Missions.Contains(mission.Id)).Select(t=>(t.Id,t.Name)));
                form.Children.Add(Label("O responsável pela entrega continua o mesmo.",15,Muted,wrap:true));
                break;
            case OrgOp.Recover:
                form.Children.Add(Label(mission!.Title,19,bold:true,wrap:true));
                form.Children.Add(Label(mission.Assignee+" → Você",16,Accent,true,true));
                form.Children.Add(Label(controls.PartialFiles.ContainsKey(edit.Target)
                    ? "O arquivo já registrado continua na missão. Você fará uma nova entrega para revisão."
                    : "O modelo recusou o pedido antes de usar ferramentas. Você fará a entrega para outra pessoa revisar.",16,wrap:true));
                form.Children.Add(Label("A troca não reinicia o agente.",14,Muted,wrap:true));
                break;
            case OrgOp.Assign:
                form.Children.Add(Label(mission!.Title,18,bold:true,wrap:true));
                var coordinator=controls.Units.FirstOrDefault(t=>t.Missions.Contains(mission.Id));
                var planned=controls.Profiles.Select(p=>(p.Id,Name:data.People.Single(m=>m.Id==p.Id).Name+" · Agente local"));
                var plan=Label("",15,Muted,wrap:true);
                plan.IsVisible=false;
                AutomationProperties.SetLiveSetting(plan,AutomationLiveSetting.Polite);
                choice=Choose("OrgChoice","Responsável",humans.Concat(planned).Where(m=>m.Id!=mission.Person)
                    .OrderByDescending(m=>coordinator?.Includes(m.Id)==true)
                    .Select(m=>(m.Id,(coordinator?.Includes(m.Id)==true?"Da equipe · ":"")+m.Name)),id=>{
                        var local=controls.Profiles.FirstOrDefault(p=>p.Id==id);
                        plan.IsVisible=local!=null;
                        plan.Text=local?.Summary+"\nSem provedor. A missão ficará atribuída, sem iniciar execução.";
                        save.Content=local==null?"Atribuir":"Atribuir sem executar";
                        AutomationProperties.SetName(save,(string)save.Content);
                    });
                form.Children.Add(plan);
                break;
            case OrgOp.Depend:
                form.Children.Add(Label(mission!.Title,18,bold:true,wrap:true));
                var dependencyEffect=Label("",15,Accent,wrap:true);
                choice=Choose("OrgChoice","Depende de",Requirements(data,mission).Select(m=>(m.Id,m.Title)),id=>{
                    var prerequisite=data.Missions.Single(m=>m.Id==id);
                    dependencyEffect.Text=WorkStatus(prerequisite.State)+" · "+prerequisite.Assignee+"\n"+
                        (prerequisite.State=="done"?"Etapa já concluída. Não cria espera.":
                        data.Blocked().Contains(id)?"Esta etapa está bloqueada e impedirá o avanço da missão.":
                        "A missão aguardará a conclusão desta etapa.");
                });
                form.Children.Add(dependencyEffect);
                ExplainCycles(form,data,mission);
                break;
        }
        if (edit.Op is OrgOp.RemoveResource or OrgOp.Revoke or OrgOp.RemoveTools or OrgOp.Leave or OrgOp.CancelMission or OrgOp.Replan)
        {
            save.Background=Error;
            save.Content=Label((string)save.Content!,16,Brushes.White,true,true);
        }
        var footer=new StackPanel { Margin=new(16,6,16,12),Spacing=6,Children={preview,error,save} };
        if (edit.Op is OrgOp.RemoveResource or OrgOp.Revoke or OrgOp.RemoveTools or OrgOp.Leave or OrgOp.CancelMission or OrgOp.Replan)
        {
            var cancel=ActionButton("KeepAccess",edit.Op is OrgOp.CancelMission or OrgOp.Replan?"Manter missão":"Cancelar");
            cancel.HorizontalAlignment=HorizontalAlignment.Stretch;
            cancel.Click+=(_,_)=>BoardBack();
            footer.Children.Insert(1,cancel);
        }
        if(edit.Op==OrgOp.EditMission && edit.Instructions!=null && instructions!=null)
        {
            var keep=ActionButton("KeepGuidance","Continuar");
            var discard=ActionButton("DiscardGuidance","Descartar");
            var warning=Label("Descartar alterações da missão?",15,wrap:true);
            AutomationProperties.SetLiveSetting(warning,AutomationLiveSetting.Assertive);
            var choices=new StackPanel{Spacing=6,IsVisible=false,Children={warning,Row("*,*",keep,discard)}};
            footer.Children.Add(choices);
            void Ask(bool show)
            {
                save.IsVisible=form.IsEnabled=!show;
                choices.IsVisible=show;
                if(show) keep.Focus(); else instructions.Focus();
            }
            _cancelChoice=()=>Ask(!choices.IsVisible);
            keep.Click+=(_,_)=>Ask(false);
            discard.Click+=(_,_)=>{
                if(!ReferenceEquals(edit,_editing) || !discard.IsEffectivelyVisible) return;
                _cancelChoice=null;
                BoardBack();
            };
        }
        _board!.Children.Add(Column("Auto,*,Auto",new Border{Background=Brushes.White,Child=header},
            new ScrollViewer{Content=form},footer));
        save.Click+=async (_,_)=>{
            if (_orgSave!=null || _disposed || !_host.InForeground || !save.IsEffectivelyVisible ||
                !ReferenceEquals(_snapshot,data) || !ReferenceEquals(_editing,edit) ||
                _host.Organization is not IOrganizationActions source) return;
            if(draftOnly)
            {
                if(!_reviewDrafts.ContainsKey(edit.Target))
                {
                    error.Text="Preencha a entrega para guardar um rascunho.";
                    error.IsVisible=true;
                    return;
                }
                StoreReviewDrafts();
                if(_draftsChanged)
                {
                    error.Text="Não foi possível guardar o rascunho. Confira o tamanho das capturas.";
                    error.IsVisible=true;
                    return;
                }
                _orgNotice="Rascunho guardado neste aparelho. A entrega continua com você.";
                BoardBack();
                return;
            }
            _review?.Cancel();
            _review=null;
            using var pending=CancellationTokenSource.CreateLinkedTokenSource(_close.Token);
            _orgSave=pending;
            pending.CancelAfter(TimeSpan.FromSeconds(12));
            form.IsEnabled=save.IsEnabled=back.IsEnabled=false;
            error.IsVisible=false;
            bool reload=true;
            try
            {
                if(edit.Op==OrgOp.Join && edit.Target!="" && _teamId!=null && string.IsNullOrWhiteSpace(name?.Text))
                    throw new OrgConflict("Informe a nova função.");
                var change=edit with {Instructions=null,Due=deadline?.Invoke(),Priority=priority?.Invoke(),Target=person?.Invoke()??edit.Target,Name=name?.Text?.Trim()??"",
                    Detail=detail?.Text?.Trim()??"",Model=model?.Text?.Trim()??"",Choice=choice?.Invoke()??""};
                if(instructions!=null && (instructions.Text?.Trim()??"")!=(mission?.Instructions??""))
                    change=change with {Instructions=instructions.Text?.Trim()??""};
                if(resource!=null) change=change with {Plan=resource()};
                if(readDelivery!=null) change=readDelivery(change);
                if(edit.Op==OrgOp.EditMission && mission!=null && _reviewDrafts.ContainsKey(mission.Id) &&
                    (change.Name!=mission.Title || change.Detail!=mission.Acceptance || change.Instructions!=null || change.Priority!=null))
                    throw new OrgConflict("Com entrega em rascunho, altere apenas o prazo ou finalize o rascunho.");
                if(!SupportsManagement()) throw new UnauthorizedAccessException();
                var receipt=await source.ApplyAsync(_inbox.BoundAccount,_room,change,pending.Token);
                if (_orgSave!=pending || !_host.InForeground) return;
                if(edit.Op==OrgOp.EditMission && change.Due!=null && mission!=null &&
                    _reviewDrafts.TryGetValue(mission.Id,out var pendingDraft) && pendingDraft.Version==mission.Version)
                {
                    // A date-only update increments the domain version once, leaving the delivery intact.
                    _reviewDrafts[mission.Id]=pendingDraft with {Version=mission.Version+1};
                    _draftsChanged=true;
                    StoreReviewDrafts();
                }
                if (edit.Op is OrgOp.CreateMission or OrgOp.CreateChild) _path.Push(receipt.Id);
                if(edit.Op==OrgOp.Replan) { _path.Pop(); _path.Push(receipt.Id); }
                if(edit.Op is (OrgOp.Submit or OrgOp.Return or OrgOp.Accept) && _reviewDrafts.Remove(edit.Target)) { _draftsChanged=true; StoreReviewDrafts(); }
                bool stays=controls.Units.FirstOrDefault(t=>t.Id==_teamId)?.Seats.Count(s=>s.Person==_personId)>1;
                if(edit.Op is (OrgOp.Leave or OrgOp.Transfer) && !stays) { _personId=null; _allWork=false; }
                if(edit.Op==OrgOp.Return) _resultView=false;
                _orgNotice=edit.Op switch {
                    OrgOp.Join when edit.Target!="" && _teamId!=null=>"Função adicionada.",
                    OrgOp.Join=>"Integrante adicionado a "+controls.Units.Single(t=>t.Id==change.Choice).Name+".",
                    OrgOp.Leave when stays=>"Função removida. Demais vínculos mantidos.",
                    OrgOp.Leave=>"Integrante removido. Missões mantidas.",
                    OrgOp.Transfer=>"Transferência para "+controls.Units.Single(t=>t.Id==change.Choice).Name+" concluída. Missões mantidas.",
                    OrgOp.Recover=>"Você assumiu a missão. Prepare a entrega.",
                    OrgOp.Assign when controls.Profiles.Any(p=>p.Id==change.Choice)=>"Missão atribuída. Nenhuma execução iniciada.",
                    OrgOp.PlanResource=>"Estimativa salva.",
                    OrgOp.RemoveResource=>"Estimativa retirada.",
                    OrgOp.CancelMission=>"Missão cancelada.",
                    OrgOp.Replan=>"Novo plano salvo. Missão anterior cancelada.",
                    OrgOp.RemoveTools=>"Ferramentas removidas. Instruções preservadas.",
                    OrgOp.Team=>"Equipe definida.",
                    OrgOp.Submit=>"Entrega enviada para revisão.",
                    OrgOp.Return=>"Ajuste solicitado.",
                    OrgOp.Accept=>$"Entrega {controls.Deliveries.Single(d=>d.Mission==edit.Target).Round} aceita. Missão concluída.",
                    _=>"Alteração salva."
                };
            }
            catch(UnauthorizedAccessException) when(edit.Op==OrgOp.RemoveTools)
            {
                if(_orgSave==pending) _orgNotice="Remoção não autorizada.";
            }
            catch(OrgConflict ex)
            {

                error.Text=ex.Message;
                error.IsVisible=true;
                reload=false;
            }
            catch(Exception ex) when(ex is not OutOfMemoryException)
            {
                if (_orgSave==pending) _orgNotice="Não foi possível confirmar. Confira o estado atual.";
            }
            finally
            {
                if (_orgSave==pending)
                {
                    _orgSave=null;
                    if (reload)
                    {
                        _editing=null;
                        await NavigateAsync();
                    }
                    else form.IsEnabled=save.IsEnabled=back.IsEnabled=true;
                }
            }
        };
    }
}
