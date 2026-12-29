using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using System.Globalization;
using static Mai.Client.Elements;

namespace Mai.Client;

internal sealed record ResourcePlan(string Id,string Mission,string Type,decimal Quantity,string Unit,string Purpose,string Owner,string Due)
{
    internal string Amount=>Quantity.ToString("0.######",CultureInfo.GetCultureInfo("pt-BR"))+" "+Unit;
    internal string Summary=>Type+" · "+Amount;
    internal string Deadline=>DateOnly.ParseExact(Due,"yyyy-MM-dd",CultureInfo.InvariantCulture).ShortDate();
}
internal sealed record UsageLine(string At,string Unit,string Amount,bool Unknown);
internal sealed record MissionRun(string State,string Updated,UsageLine[]? Usage)
{
    internal static string Caption(string state)=>state switch {
        "queued"=>"Na fila","running"=>"Em execução","acquired"=>"Em preparação","waiting"=>"Em espera",
        "paused"=>"Pausada","done" or "completed" or "succeeded"=>"Concluída","cancelled"=>"Cancelada",
        "failed"=>"Falhou",_=>"Estado indisponível"};
    internal static bool Unchanged(MissionRun[]? old,MissionRun[]? current)=>
        old==null || current==null ? old==current :
        old.Length==current.Length && old.Zip(current).All(pair=>
            pair.First.State==pair.Second.State && pair.First.Updated==pair.Second.Updated &&
            (pair.First.Usage==null || pair.Second.Usage==null ? pair.First.Usage==pair.Second.Usage :
             pair.First.Usage.SequenceEqual(pair.Second.Usage)));
}
internal interface IMissionResources
{
    Task<OrgView> ReadResourcesAsync(MessagesBinding binding,string chat,string mission,CancellationToken ct);
}

internal sealed partial class ThreadView
{
    private bool _resources;
    private void ResourcePage(StackPanel body,OrgView data,OrgMission mission,bool writable)
    {
        var plans=data.Plans?.Where(p=>p.Mission==mission.Id).OrderBy(p=>p.Due).ToArray()??[];
        void Change(OrgOp op,ResourcePlan? plan)
        {
            _editing=new(Guid.NewGuid(),data.Controls!.Revision,op,mission.Id,Plan:plan);
            _=NavigateAsync();
        }
        Button Action(string key,string caption,OrgOp op,ResourcePlan? plan,bool primary=false)
        {
            var button=ActionButton(key,caption,primary);
            button.HorizontalAlignment=HorizontalAlignment.Stretch;
            button.Click+=(_,_)=>{
                if(ReferenceEquals(data,_snapshot) && _host.InForeground && button.IsEffectivelyVisible) Change(op,plan);
            };
            return button;
        }
        var heading=Label("Planejado",16,bold:true);
        if(_host.Organization is IMissionHistory)
        {
            var log=ActionButton("OrgResourceHistory","Atividade");
            log.Click+=async (_,_)=>{
                if(!ReferenceEquals(data,_snapshot) || !_host.InForeground) return;
                _timeline=true;
                await NavigateAsync();
            };
            body.Children.Add(Row("*,Auto",heading,log));
        }
        else body.Children.Add(heading);
        if(plans.Length==0) body.Children.Add(Label("Nenhum recurso planejado.",15,Muted));
        foreach(var p in plans)
        {
            var person=data.People.FirstOrDefault(m=>m.Id==p.Owner)?.Name??"Responsável indisponível";
            var card=new StackPanel{Spacing=5,Children={
                Label(p.Summary,16,bold:true,wrap:true),Label(p.Purpose,15,wrap:true),
                Label(person+" · "+p.Deadline,14,Muted,wrap:true)}};
            if(writable)
            {
                var edit=Action("OrgEditResource","Editar",OrgOp.PlanResource,p);
                var remove=Action("OrgRemoveResource","Retirar",OrgOp.RemoveResource,p);
                AutomationProperties.SetName(edit,"Editar "+p.Summary);
                AutomationProperties.SetName(remove,"Retirar "+p.Summary);
                card.Children.Add(Row("*,*",edit,remove));
            }
            body.Children.Add(new Border{Child=card,CornerRadius=new(12),Padding=new(12,10),Background=Avalonia.Media.Brushes.White});
        }
        if(writable) body.Children.Add(Action("OrgPlanResource","Planejar recurso",OrgOp.PlanResource,null,true));
        body.Children.Add(Label("Registros de execução",16,bold:true));
        if(data.Runs==null) body.Children.Add(Label("Sem acesso aos dados de execução.",15,Muted,wrap:true));
        else if(data.Runs.Length==0) body.Children.Add(Label("Nenhuma execução registrada para esta missão.",15,Muted,wrap:true));
        else
        {
            static string When(string at)=>DateTimeOffset.Parse(at,CultureInfo.InvariantCulture).LocalDateTime.ToString("dd/MM/yyyy HH:mm");
            body.Children.Add(Label("Estado na data indicada. A atividade atual não foi confirmada.",14,Muted,wrap:true));
            foreach(var run in data.Runs)
            {
                var state=MissionRun.Caption(run.State);
                body.Children.Add(Label("Execução · "+state+" · "+When(run.Updated),15,bold:true,wrap:true));
                if(run.Usage==null) body.Children.Add(Label("Consumo indisponível.",14,Muted));
                else if(run.Usage.Length==0) body.Children.Add(Label("Sem medição registrada.",14,Muted));
                else foreach(var line in run.Usage)
                {
                    var kind=line.Unknown?"Reserva lançada · consumo desconhecido":line.Unit=="tokens"?"Consumo registrado":"Custo registrado";
                    body.Children.Add(Label(kind+" · "+line.Amount+" "+line.Unit+"\n"+When(line.At),15,wrap:true));
                }
            }
        }
        if(!mission.Closed())
        {
            body.Children.Add(Label("A missão não tem pausa manual.",14,Muted,wrap:true));
            if(writable && data.Controls!.Allowed.Contains(OrgOp.EditMission))
            {
                var change=Action("OrgAdjustPlan","Editar missão e prazo",OrgOp.EditMission,null);
                body.Children.Add(change);
                body.Children.Add(Label("Alterar o prazo mantém a missão ativa.",14,Muted,wrap:true));
            }
        }
    }
}
