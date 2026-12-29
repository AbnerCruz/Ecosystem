using Avalonia.Styling;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using static Mai.Client.Elements;

namespace Mai.Client;

// Only IDs and navigation state survive a refresh. The page never owns mission data.
internal sealed class MissionBrowser
{
    internal const int PageSize=15;
    private sealed class Cursor
    {
        internal int Filter,Page;
        internal string Query="";
        internal string? Anchor;
        internal void Reset() { Page=0; Anchor=null; }
    }
    private readonly Cursor _queue=new(),_archive=new();
    private bool _history;

    internal void Draw(StackPanel body,OrgMission[] active,OrgMission[] history,bool main,DateOnly today,
        string me,Func<OrgMission,bool> review,Func<OrgMission,bool> available,Func<OrgMission,bool> planned,
        MissionDependencies graph,Func<OrgMission,bool> blocked,Func<OrgMission,string> searchable,Action<OrgMission,StackPanel> render)
    {
        var queue=ActionButton("OrgQueue",$"Em aberto · {active.Length}");
        var archive=ActionButton("OrgArchive",$"Histórico · {history.Length}");
        queue.HorizontalAlignment=archive.HorizontalAlignment=HorizontalAlignment.Stretch;
        body.Children.Add(Row("*,*",queue,archive));
        var list=new StackPanel{Spacing=10};
        body.Children.Add(list);
        void Select(bool past)
        {
            _history=past;
            queue.Background=past?Brushes.Transparent:Tint;
            archive.Background=past?Tint:Brushes.Transparent;
            queue.FontWeight=past?FontWeight.Normal:FontWeight.Bold;
            archive.FontWeight=past?FontWeight.Bold:FontWeight.Normal;
            AutomationProperties.SetName(queue,queue.Content+(past?"":", selecionada"));
            AutomationProperties.SetName(archive,archive.Content+(past?", selecionado":""));
            list.Children.Clear();
            var cursor=past?_archive:_queue;
            var items=past?history:active;
            (string Label,Func<OrgMission,bool> Match)[] filters=past?
                [("Todas",_=>true),("Concluídas",m=>m.State=="done"),("Canceladas",m=>m.State=="cancelled"),
                 ("Com falha",m=>m.State=="failed")]:
                [("Todas",_=>true),("Minhas",m=>m.Person==me),("Para revisar",review),
                 ("Aguardando etapa",m=>m.State=="waiting_dependency" && !blocked(m)),
                 ("Sem responsável",m=>m.Person==null && !m.HiddenAssignee),
                 ("Disponíveis",available),("Planejadas para agentes locais",planned),("Com bloqueio",blocked),
                 ("Agenda",m=>m.Deadline()!=null),("Em atraso",m=>m.Deadline()<today),("Hoje",m=>m.Deadline()==today),
                 ("Outras etapas aguardam",graph.First),("Em andamento",m=>m.State=="in_progress"),
                 ("Em revisão",m=>m.State=="review")];
            var filter=new ComboBox{Name="OrgFilter",MinHeight=48,HorizontalAlignment=HorizontalAlignment.Stretch,
                ItemsSource=filters.Select(f=>$"{f.Label} · {items.Count(f.Match)}").ToArray(),SelectedIndex=cursor.Filter};
            AutomationProperties.SetName(filter,past?"Filtrar histórico":"Filtrar missões em aberto");
            var search=Input("OrgSearch",past?"Buscar no histórico":"Buscar nas missões em aberto");
            search.Text=cursor.Query;
            var find=Icon("OrgFind",past?"Buscar no histórico":"Buscar nas missões em aberto",Search);
            var clear=Icon("OrgClear","Limpar e fechar busca",Close);
            var queryRow=Row("*,Auto",search,clear);
            queryRow.IsVisible=search.IsVisible=cursor.Query.Length>0;
            var filterRow=Row("*,Auto",filter,find);
            filterRow.IsVisible=items.Length>0 && (main || items.Length>PageSize || cursor.Filter!=0 || cursor.Query!="");
            if(main && !past)
            {
                int reviews=items.Count(m=>m.State=="review");
                if(reviews>0) list.Children.Add(Label($"{reviews} em revisão",15,Accent,true));
                int late=items.Count(filters[9].Match),due=items.Count(filters[10].Match);
                if(late+due>0)
                {
                    var agenda=ActionButton("OrgAgenda",$"Agenda · {late} em atraso · {due} para hoje");
                    agenda.HorizontalAlignment=HorizontalAlignment.Stretch;
                    agenda.Click+=(_,_)=>{search.Text=""; filter.SelectedIndex=8;};
                    list.Children.Add(agenda);
                }
            }
            list.Children.Add(filterRow);
            list.Children.Add(queryRow);
            var cards=new StackPanel{Spacing=10};
            var count=Label("",14,Muted,true,true);
            count.Name="OrgRange";
            count.HorizontalAlignment=HorizontalAlignment.Center;
            AutomationProperties.SetLiveSetting(count,AutomationLiveSetting.Polite);
            var prev=Icon("OrgPrevPage","Página anterior",BackPath);
            var next=Icon("OrgNextPage","Próxima página","M4 12 H20 M13 5 L20 12 L13 19");
            var pager=Row("48,*,48",prev,count,next);
            // Preserve the touch targets without the theme's filled disabled background.
            foreach(var arrow in new[]{prev,next})
            {
                var faint=new Avalonia.Styling.Style(selector=>selector.OfType<Button>().Class(":disabled"));
                faint.Setters.Add(new Avalonia.Styling.Setter(Button.BackgroundProperty,Brushes.Transparent));
                arrow.Styles.Add(faint);
            }
            list.Children.Add(pager);
            list.Children.Add(cards);
            var bottom=ActionButton("OrgMore","Próxima página");
            bottom.HorizontalAlignment=HorizontalAlignment.Stretch;
            list.Children.Add(bottom);
            OrgMission[] matches=[];
            void Show(int page)
            {
                cursor.Page=Math.Clamp(page,0,Math.Max(0,(matches.Length-1)/PageSize));
                int start=cursor.Page*PageSize,end=Math.Min(matches.Length,start+PageSize);
                cursor.Anchor=matches.ElementAtOrDefault(start)?.Id;
                cards.Children.Clear();
                bool multiple=matches.Length>PageSize;
                pager.IsVisible=multiple || (cursor.Query.Length>0 && matches.Length>0);
                prev.IsVisible=next.IsVisible=multiple;
                prev.IsEnabled=start>0;
                bottom.IsVisible=next.IsEnabled=end<matches.Length;
                prev.Opacity=prev.IsEnabled?1:0.25;
                next.Opacity=next.IsEnabled?1:0.25;
                count.Text=multiple?$"{start+1}–{end} de {matches.Length}":
                    matches.Length==1?"1 resultado":$"{matches.Length} resultados";
                if(matches.Length==0)
                    cards.Children.Add(Label(items.Length==0?(past?"Histórico vazio.":"Nenhuma missão em aberto."):"Nenhum resultado neste filtro.",15,Muted,wrap:true));
                for(int i=start;i<end;i++) render(matches[i],cards);
            }
            void Filter()
            {
                if(filter.SelectedIndex<0) return;
                var text=search.Text??"";
                if(cursor.Query!=text || cursor.Filter!=filter.SelectedIndex) cursor.Reset();
                cursor.Query=text;
                cursor.Filter=filter.SelectedIndex;
                IEnumerable<OrgMission> found=items.Where(m=>filters[cursor.Filter].Match(m) &&
                    (text=="" || Matches(searchable(m),text)));
                if(!past && cursor.Filter is >=8 and <=10)
                    found=found.OrderBy(m=>m.Deadline()).ThenByDescending(m=>m.Priority);
                if(!past && cursor.Filter==11)
                    found=found.OrderByDescending(graph.Waiting).ThenByDescending(m=>m.Priority);
                matches=found.ToArray();
                int anchor=Array.FindIndex(matches,m=>m.Id==cursor.Anchor);
                Show(anchor<0?cursor.Page:anchor/PageSize);
            }
            prev.Click+=(_,_)=>Show(cursor.Page-1);
            next.Click+=(_,_)=>Show(cursor.Page+1);
            bottom.Click+=(_,_)=>{Show(cursor.Page+1); count.BringIntoView();};
            filter.SelectionChanged+=(_,_)=>Filter();
            search.PropertyChanged+=(_,e)=>{if(e.Property==TextBox.TextProperty) Filter();};
            find.Click+=(_,_)=>{queryRow.IsVisible=search.IsVisible=true; search.Focus();};
            clear.Click+=(_,_)=>{search.Text=""; queryRow.IsVisible=false; find.Focus();};
            Filter();
        }
        queue.Click+=(_,_)=>Select(false);
        archive.Click+=(_,_)=>Select(true);
        Select(_history);
    }
}
