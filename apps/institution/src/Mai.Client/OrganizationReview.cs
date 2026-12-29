using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using static Mai.Client.Elements;

namespace Mai.Client;

internal sealed partial record ReviewDraft(long Version,OrgOp Op,OrgVariant[]? Items,OrgPick[]? Picks,string Detail,
    byte[]?[]? Images=null,AuthorScreen[]? Screens=null,Dictionary<string,byte[]>? Photos=null);

internal sealed partial class ThreadView
{
    private bool _draftsChanged;
    private void StoreReviewDrafts()
    {
        if(!_draftsChanged) return;
        if(_inbox.Drafts.SaveReviews(_room,_reviewDrafts)) _draftsChanged=false;
        else _orgNotice="Não foi possível salvar o rascunho no aparelho. Mantenha a organização aberta.";
    }
    private void RestoreReviewDrafts()
    {
        foreach(var (id,draft) in _inbox.Drafts.Reviews(_room))
        {
            if(draft.Items is {} items && draft.Images is {} images && images.Length==items.Length)
                _reviewDrafts[id]=draft with {Items=items.Select((v,i)=>v with {Upload=images[i]}).ToArray()};
            else _reviewDrafts[id]=draft.Unpack();
        }
    }
    private readonly Dictionary<string,ReviewDraft> _reviewDrafts=new();

    private void PruneDrafts(OrgView data)
    {
        foreach(var (id,draft) in _reviewDrafts.ToArray())
            if(data.Controls is not {} c || !c.Allowed.Contains(draft.Op) ||
                !c.Deliveries.Any(d=>d.Mission==id) ||
                !data.Missions.Any(m=>m.Id==id && m.Version==draft.Version))
            {
                _reviewDrafts.Remove(id);
                _draftsChanged=true;
            }
        StoreReviewDrafts();
    }

    private static void PriorAdjustment(StackPanel form,OrgDelivery delivery)
    {
        if(delivery.Previous.FirstOrDefault() is not {} prior) return;
        form.Children.Add(new Border{Background=Tint,CornerRadius=new(14),Padding=new(12),
            Child=new StackPanel{Spacing=4,Children={
                Label($"Ajuste pedido na entrega {prior.Round}",14,Accent,true,true),
                Label(prior.Note,16,wrap:true)}}});
    }

    private void AdjustmentHistory(StackPanel body,OrgDelivery delivery)
    {
        if(delivery.Previous.Length==0) return;
        var list=new StackPanel{Spacing=8};
        var slot=new Border();
        var toggle=ActionButton("OrgHistory","Ver ajustes anteriores");
        toggle.HorizontalAlignment=HorizontalAlignment.Stretch;
        toggle.Click+=(_,_)=>{
            slot.Child=slot.Child==null?list:null;
            string text=slot.Child!=null?"Ocultar ajustes":"Ver ajustes anteriores";
            toggle.Content=text;
            AutomationProperties.SetName(toggle,text);
        };
        foreach(var item in delivery.Previous)
        {
            list.Children.Add(Label($"Entrega {item.Round} · Ajuste solicitado",14,Muted,true,true));
            list.Children.Add(Label(item.Note,16,wrap:true));
            foreach(var pick in item.Picks??[])
                list.Children.Add(Label(ChoiceText(pick),15,Muted,wrap:true));
            foreach(var variant in delivery.Options?.Where(v=>v.Round==item.Round)??[])
                ShowVariant(list,delivery.Mission,variant);
        }
        body.Children.Add(toggle);
        body.Children.Add(slot);
    }
}

internal sealed partial class ThreadView
{
    private ResultPosition? _resultPosition;
    private void ResultPage(StackPanel body,OrgMission mission,OrgDelivery? local,Mai.Context.ResultPart[]? remote)
    {
        body.Children.Add(Label(mission.Title,18,bold:true,wrap:true));
        var options=local?.Options??remote?.Select(p=>new OrgVariant(p.Item,p.Round,p.Result,p.Evidence)).ToArray();
        if(options is not {Length:>0} || mission.State is not ("review" or "done"))
        {
            var unavailable=Label("Resultado indisponível. Confira o acesso e a etapa da missão.",15,Muted,wrap:true);
            unavailable.Name="ResultUnavailable";
            body.Children.Add(unavailable);
            return;
        }
        var done=mission.State=="done";
        var agent=remote!=null && _snapshot?.People.Any(p=>p.Id==mission.Person && p.Agent!=null)==true;
        var pending=agent && mission.Dependencies.Any(id=>_snapshot!.Missions.Any(d=>d.Id==id && d.State!="done"));
        var status=Label(done ? agent ? $"Entrega aceita por você · Revisão {mission.Version}" : "Entrega aceita"
            : pending ? "Em revisão · Aceite aguarda etapa" : "Em revisão",15,Accent,true,true);
        status.Name="ResultStatus";
        body.Children.Add(status);
        body.Children.Add(Label("Responsável pela entrega · "+mission.Assignee,14,Muted,wrap:true));
        if(remote!=null) body.Children.Add(Label("Somente leitura",14,Muted));
        var groups=options.GroupBy(v=>v.Item).ToArray();
        var saved=_resultPosition?.Version==mission.Version?_resultPosition:null;
        var item=new ComboBox{Name="ResultItem",ItemsSource=groups.Select(g=>g.Key).ToArray(),
            SelectedIndex=saved!=null && (uint)saved.Item<groups.Length?saved.Item:0,
            HorizontalAlignment=HorizontalAlignment.Stretch,MinHeight=48};
        AutomationProperties.SetName(item,"Item da entrega");
        if(groups.Length>1) body.Children.Add(item);
        var area=new StackPanel{Spacing=10};
        body.Children.Add(area);
        void Show(StackPanel panel,OrgVariant v,string origin)
        {
            ShowVariant(panel,mission.Id,v," · "+origin);
            if(remote?.Any(p=>p.Item==v.Item && p.Round==v.Round && p.HasImage)==true)
                panel.Children.Add(Label("Captura disponível apenas na origem.",14,Muted,wrap:true));
        }
        void Compare()
        {
            area.Children.Clear();
            if(item.SelectedIndex<0) return;
            var versions=groups[item.SelectedIndex].OrderByDescending(v=>v.Round).ToArray();
            var current=done ? versions.First(v=>remote!=null
                ? remote.Any(p=>p.Item==v.Item && p.Round==v.Round && p.Accepted)
                : local!.Decision?.Any(p=>p.Item==v.Item && p.Round==v.Round)??versions.Length==1) : versions[0];
            Show(area,current,done?"Aceita":"Atual");
            var others=versions.Where(v=>v!=current).ToArray();
            if(others.Length==0)
            {
                _resultPosition=new(mission.Version,item.SelectedIndex,0);
                return;
            }
            var pick=new ComboBox{Name="ResultCompare",HorizontalAlignment=HorizontalAlignment.Stretch,MinHeight=48,
                ItemsSource=others.Select(v=>$"Comparar com v{v.Round}").ToArray()};
            AutomationProperties.SetName(pick,"Versão para comparar");
            var other=new StackPanel{Spacing=6};
            void Update()
            {
                other.Children.Clear();
                if(pick.SelectedIndex>=0)
                {
                    var v=others[pick.SelectedIndex];
                    _resultPosition=new(mission.Version,item.SelectedIndex,v.Round);
                    Show(other,v,v==versions[0]?"Última enviada":"Anterior");
                }
            }
            pick.SelectedIndex=saved?.Item==item.SelectedIndex?Math.Max(0,Array.FindIndex(others,v=>v.Round==saved.Round)):0;
            pick.SelectionChanged+=(_,_)=>Update();
            area.Children.Add(pick);
            area.Children.Add(other);
            Update();
        }
        item.SelectionChanged+=(_,_)=>Compare();
        Compare();
    }
}
