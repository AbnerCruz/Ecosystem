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
