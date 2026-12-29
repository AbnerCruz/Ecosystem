using Avalonia.Controls;
using Avalonia.Layout;
using static Mai.Client.Elements;

namespace Mai.Client;

internal sealed record OrgActivity(long Sequence,string At,string Author,string Label,string Detail,int Round,bool Accepted,bool Reviewed,bool OwnSubmission=false);
internal interface IMissionHistory
{
    Task<OrgView> ReadHistoryAsync(MessagesBinding binding,string chat,string mission,CancellationToken ct);
}

internal sealed partial class ThreadView
{
    private void ShowEvidence(OrgActivity item,OrgDelivery delivery)
    {
        if(_board==null || !_host.InForeground || _board.Children.Count!=1) return;
        var back=Icon("OrgEvidenceBack","Voltar à atividade",BackPath);
        back.Click+=(_,_)=>BoardBack();
        var heading=Row("Auto,*",back,Label($"Entrega {item.Round}"+(item.Accepted?" · Aceita":""),19,bold:true));
        heading.Margin=new(6,8);
        var content=new StackPanel{Spacing=10,Margin=new(16)};
        content.Children.Add(Label(item.Label+" · "+item.Author,15,Muted,wrap:true));
        if(item.Detail!="") content.Children.Add(Label(item.Detail,16,wrap:true));
        var picks=!item.Reviewed?null:item.Round==delivery.Round?delivery.Decision:delivery.Previous.FirstOrDefault(p=>p.Round==item.Round)?.Picks;
        foreach(var group in delivery.Options!.Where(v=>v.Round<=item.Round).GroupBy(v=>v.Item))
        {
            var choice=picks?.FirstOrDefault(p=>p.Item==group.Key);
            var sent=group.Last();
            var shown=item.Accepted && choice!=null?group.Single(v=>v.Round==choice.Round):sent;
            string origin=shown!=sent?" escolhida":shown.Round<item.Round?" mantida":"";
            ShowVariant(content,delivery.Mission,shown,origin);
            if(item.Accepted && choice?.Comment.Length>0) content.Children.Add(Label(choice.Comment,15,wrap:true));
            if(!item.Accepted && choice!=null) content.Children.Add(Label(ChoiceText(choice),14,Accent,wrap:true));
        }
        var page=Column("Auto,*",new Border{Background=Avalonia.Media.Brushes.White,Child=heading},new ScrollViewer{Content=content});
        page.Name="OrgEvidencePage";
        _board.Children[0].IsVisible=false;
        _board.Children.Add(page);
        back.Focus();
    }

    private void ShowActivity(StackPanel body,OrgActivity[] events,OrgDelivery? delivery,bool draft)
    {
        if(draft) body.Children.Add(Label("Rascunho privado neste aparelho · ainda não enviado",14,Muted,wrap:true));
        if(events.Length==0) body.Children.Add(Label("Nenhuma atividade registrada.",15,Muted));
        var feed=new StackPanel{Spacing=12};
        body.Children.Add(feed);
        var adjustments=events.Where(e=>e.Reviewed && !e.Accepted).Select(e=>e.Round).ToHashSet();
        int shown=0;
        var more=ActionButton("OrgOlder","Ver atividades anteriores");
        more.HorizontalAlignment=HorizontalAlignment.Stretch;
        body.Children.Add(more);
        DateOnly? day=null;
        void Append()
        {
            int end=Math.Min(events.Length,shown+12);
            while(shown<end)
            {
                var item=events[shown++];
                var at=DateTimeOffset.Parse(item.At,System.Globalization.CultureInfo.InvariantCulture).LocalDateTime;
                var date=DateOnly.FromDateTime(at);
                if(day!=date)
                {
                    day=date;
                    feed.Children.Add(Label(date==DateOnly.FromDateTime(DateTime.Today)?"Hoje":date.ShortDate(),14,Muted,true));
                }
                var heading=Label(item.Label,16,bold:true,wrap:true);
                heading.Name="OrgEvent";
                var text=new StackPanel{Spacing=3,Children={heading,Label(item.Author+" · "+at.ToString("HH:mm"),14,Muted,wrap:true)}};
                if(item.Detail!="") text.Children.Add(Label(item.Detail,15,wrap:true));
                bool link=item.Round>0 && (item.Reviewed || !adjustments.Contains(item.Round));
                if(link && delivery?.Options?.Any(v=>v.Round==item.Round)==true)
                {
                    string caption=item.Accepted?"Ver composição aceita":$"Ver envio {item.Round}";
                    var open=ActionButton("OrgEvidence",caption);
                    Avalonia.Automation.AutomationProperties.SetName(open,caption+" · "+item.Label);
                    open.Click+=(_,_)=>ShowEvidence(item,delivery);
                    text.Children.Add(open);
                }
                else if(link) text.Children.Add(Label("Evidência indisponível",14,Muted));
                feed.Children.Add(new Border{BorderBrush=Hair,BorderThickness=new(2,0,0,0),Padding=new(12,2),Child=text});
            }
            more.IsVisible=shown<events.Length;
        }
        more.Click+=(_,_)=>Append();
        Append();
    }
}
