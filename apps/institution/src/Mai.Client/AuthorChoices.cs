using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using static Mai.Client.Elements;

namespace Mai.Client;

// Versions here belong only to the author's unsent draft. Never use a draft
// number as a submission round or as a reviewer's decision.
internal sealed record Refinement(int BasedOn,string Note);
internal sealed record AuthorScreen(OrgVariant[] Versions,int Selected,Refinement[]? Requests=null)
{
    internal static readonly AuthorScreen Empty=new([],0);
    internal AuthorScreen Include(OrgVariant input)
    {
        var candidate=input with {Round=0};
        int found=Array.FindIndex(Versions,v=>(v with {Round=0,Upload=null})==(candidate with {Upload=null}));
        // Editing an artifact adds an option. Only an explicit choice replaces the incumbent.
        if(found>=0) return this;
        return new([..Versions,candidate with {Round=Versions.Length+1}],Selected==0?1:Selected,Requests);
    }
    [System.Text.Json.Serialization.JsonIgnore] internal OrgVariant Current=>Versions[Selected-1] with {Round=0};
}

internal sealed partial record ReviewDraft
{
    // Keep image bytes once per hash, including versions not currently selected.
    internal ReviewDraft Pack()
    {
        if(Screens==null) return this with {Images=Items?.Select(v=>v.Upload).ToArray()};
        var photos=new Dictionary<string,byte[]>();
        foreach(var v in Items!.Concat(Screens.SelectMany(s=>s.Versions)))
            if(v.Capture!=null && v.Upload!=null) photos.TryAdd(v.Capture,v.Upload);
        return this with {Photos=photos,Images=null};
    }

    internal ReviewDraft Unpack()
    {
        if(Screens==null || Photos==null) return this;
        OrgVariant WithPhoto(OrgVariant v)=>v with {Upload=v.Capture==null?null:Photos.GetValueOrDefault(v.Capture)};
        return this with {Items=Items!.Select(WithPhoto).ToArray(),Photos=null,
            Screens=Screens.Select(s=>s with {Versions=s.Versions.Select(WithPhoto).ToArray()}).ToArray()};
    }
}

internal sealed partial class ThreadView
{
    private bool _authorPicker;

    private void AuthorChoices(OrgMission mission,OrgChange edit,OrgVariant[] items,AuthorScreen[] history,TextBlock error)
    {
        if(_board==null || _board.Children.Count!=1 || !ReferenceEquals(_editing,edit) || _orgSave!=null) return;
        if(items.Any(v=>!Creation.Printable(v.Item.Trim(),48)) ||
           items.DistinctBy(v=>v.Item.Trim().Normalize(),StringComparer.OrdinalIgnoreCase).Count()!=items.Length ||
           items.Any(v=>v.Capture==null && string.IsNullOrWhiteSpace(v.Result)))
        {
            error.Text="Dê um nome diferente a cada tela e inclua uma captura ou resultado.";
            error.IsVisible=true;
            return;
        }
        var screens=history.Zip(items,(h,v)=>h.Include(v)).ToArray();
        int opened=-1;
        int refining=-1;
        var note=Input("RefineText","O que deve mudar?");
        note.MaxLength=250;
        note.TextWrapping=TextWrapping.Wrap;
        var back=Icon("ChoicesBack","Voltar ao rascunho",BackPath);
        var header=Row("Auto,*",back,Label("Minhas escolhas",19,bold:true));
        header.Margin=new(6,8);
        var content=new StackPanel{Margin=new(16),Spacing=12};
        content.Children.Add(Label("Só neste aparelho. Salvar não envia nem aprova a entrega.",15,Muted,wrap:true));
        var grid=new Grid{ColumnDefinitions=new(screens.Length>1?"*,*":"*"),ColumnSpacing=8,RowSpacing=12};
        content.Children.Add(grid);
        var alternatives=new StackPanel{Spacing=8};
        content.Children.Add(alternatives);
        var problem=Label("",14,Error,wrap:true);
        problem.IsVisible=false;
        AutomationProperties.SetLiveSetting(problem,AutomationLiveSetting.Assertive);
        var save=ActionButton("SaveChoices","Salvar escolhas",true);
        save.HorizontalAlignment=HorizontalAlignment.Stretch;
        var footer=new StackPanel{Spacing=6,Margin=new(16,6,16,12),Children={problem,save}};
        var scroll=new ScrollViewer{Content=content};
        var page=Column("Auto,*,Auto",header,scroll,footer);
        page.Name="AuthorChoices";
        var initial=screens.Select(s=>s.Selected).ToArray();
        var discard=ActionButton("DropChoices","Descartar mudanças");
        var keep=ActionButton("KeepChoices","Continuar");
        var confirm=Row("*,Auto",discard,keep);
        confirm.IsVisible=false;
        footer.Children.Add(confirm);
        void Ask(bool show)
        {
            confirm.IsVisible=show;
            save.IsVisible=scroll.IsEnabled=!show;
            if(show) keep.Focus(); else back.Focus();
        }
        void CloseRequest()
        {
            refining=-1;
            note.Text="";
            Ask(false);
            Render();
        }
        _cancelChoice=()=>{
            if(refining>=0)
            {
                if(string.IsNullOrWhiteSpace(note.Text)) CloseRequest();
                else Ask(!confirm.IsVisible);
                return;
            }
            if(opened>=0) { opened=-1; Render(); }
            else if(!screens.Select(s=>s.Selected).SequenceEqual(initial)) Ask(!confirm.IsVisible);
            else { _cancelChoice=null; BoardBack(); }
        };
        back.Click+=(_,_)=>BoardBack();
        keep.Click+=(_,_)=>Ask(false);
        discard.Click+=(_,_)=>{ if(refining>=0) CloseRequest(); else { _cancelChoice=null; BoardBack(); } };
        Button Card(int index,int version,bool overview)
        {
            var screen=screens[index];
            var v=screen.Versions[version-1];
            var label=overview?$"{v.Item} · v{version}":version==screen.Selected?$"Escolhida · v{version}":$"Usar v{version}";
            var compare=version!=screen.Versions.Length && screen.Versions.Length>history[index].Versions.Length
                ? $"Comparar com v{screen.Versions.Length}" : "Ver versões";
            var card=new StackPanel{Spacing=5,Children={Label(label,15,Accent,true,true)}};
            if(v.Result!="") card.Children.Add(Label(v.Result,15,wrap:true));
            if(v.Capture!=null) card.Children.Add(Thumbnail(mission.Id,v,overview?194:162));
            if(v.Evidence!="") card.Children.Add(Label(v.Evidence,14,Muted,wrap:true));
            if(overview && screen.Versions.Length>1) card.Children.Add(Label(compare,14,Accent,true,true));
            var b=ActionButton(overview?"MyScreen":"MyVersion",label+" · "+v.Result+(overview && screen.Versions.Length>1?" · "+compare:""));
            b.Content=card;
            b.Padding=new(9);
            b.HorizontalAlignment=b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            b.VerticalContentAlignment=VerticalAlignment.Top;
            b.Background=!overview && version==screen.Selected?Tint:Brushes.White;
            if(overview && screen.Versions.Length==1) b.Focusable=false;
            b.Click+=(_,_)=>{
                if(overview)
                {
                    if(screen.Versions.Length==1) return;
                    opened=opened==index?-1:index;
                }
                else
                {
                    screens[index]=screen with {Selected=version};
                    opened=-1;
                }
                Render();
                if(opened<0) grid.Children[index].BringIntoView();
            };
            return b;
        }
        void UpdateAction()
        {
            problem.IsVisible=false;
            string action=refining<0?"Salvar escolhas":string.IsNullOrWhiteSpace(note.Text)?"Ver conjunto":"Salvar escolhas e pedido";
            save.Content=action;
            AutomationProperties.SetName(save,action);
        }
        note.PropertyChanged+=(_,e)=>{if(e.Property==TextBox.TextProperty) UpdateAction();};
        void Render()
        {
            UpdateAction();
            grid.IsVisible=opened<0 && refining<0;
            discard.Content=refining<0?"Descartar mudanças":"Descartar texto";
            AutomationProperties.SetName(discard,(string)discard.Content);
            scroll.Offset=default;
            AutomationProperties.SetName(back,grid.IsVisible?"Voltar ao rascunho":"Voltar ao conjunto");
            grid.Children.Clear();
            grid.RowDefinitions.Clear();
            for(int i=0;grid.IsVisible && i<screens.Length;i++)
            {
                if(i%2==0) grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                int index=i;
                var refine=ActionButton("Refine",screens[i].Requests is {Length:>0}?"Pedidos · "+screens[i].Requests!.Length:"Refinar");
                AutomationProperties.SetName(refine,$"Refinar {screens[i].Current.Item} v{screens[i].Selected} e ver pedidos");
                refine.Click+=(_,_)=>{refining=index; Render();};
                var card=new StackPanel{Children={Card(i,screens[i].Selected,true),refine}};
                Grid.SetColumn(card,i%2);
                Grid.SetRow(card,i/2);
                grid.Children.Add(card);
            }
            alternatives.Children.Clear();
            if(refining>=0)
            {
                var target=screens[refining];
                var source=target.Current;
                alternatives.Children.Add(Label($"{source.Item} · Refinar v{target.Selected}",17,bold:true,wrap:true));
                alternatives.Children.Add(Label(source.Result+" · "+source.Evidence,14,Muted,wrap:true));
                alternatives.Children.Add(note);
                alternatives.Children.Add(Label("Pedido privado. Nenhum trabalho será iniciado.",14,Muted,wrap:true));
                if(target.Requests is {Length:>0} requests)
                {
                    alternatives.Children.Add(Label("Pedidos salvos neste aparelho",16,bold:true));
                    for(int i=requests.Length-1;i>=0;i--)
                        alternatives.Children.Add(Label($"#{i+1} · Base v{requests[i].BasedOn} · {requests[i].Note}",15,wrap:true));
                }
                return;
            }
            if(opened<0) return;
            var overview=ActionButton("MyOverview","Ver conjunto");
            overview.Click+=(_,_)=>{ opened=-1; Render(); };
            alternatives.Children.Add(Row("*,Auto",Label(items[opened].Item,16,bold:true,wrap:true),overview));
            var pair=new Grid{ColumnDefinitions=new("*,*"),ColumnSpacing=8,RowSpacing=8};
            alternatives.Children.Add(pair);
            var screen=screens[opened];
            int count=screen.Versions.Length;
            var order=Enumerable.Range(1,count).Reverse()
                .OrderByDescending(v=>v==count || v==screen.Selected).ToArray();
            void Add(int i)
            {
                if(i%2==0) pair.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var option=Card(opened,order[i],false);
                Grid.SetColumn(option,i%2);
                Grid.SetRow(option,i/2);
                pair.Children.Add(option);
            }
            for(int i=0;i<Math.Min(3,count);i++) Add(i);
            if(count>3)
            {
                var more=ActionButton("MyOlder","Mais versões");
                more.Click+=(_,_)=>{
                    for(int i=3;i<count;i++) Add(i);
                    more.IsVisible=false;
                };
                alternatives.Children.Add(more);
            }
        }
        save.Click+=(_,_)=>{
            if(_disposed || !_host.InForeground || !ReferenceEquals(_editing,edit) || !page.IsEffectivelyVisible || _orgSave!=null) return;
            var snapshot=screens.ToArray();
            if(refining>=0)
            {
                if(string.IsNullOrWhiteSpace(note.Text)) { CloseRequest(); return; }
                var target=snapshot[refining];
                var request=new Refinement(target.Selected,note.Text?.Trim().Normalize()??"");
                var prior=target.Requests??[];
                if(!Creation.Printable(request.Note,250) || prior.Contains(request))
                {
                    problem.Text=prior.Contains(request)?"Este pedido já está salvo para esta versão.":"Descreva o ajuste em até 250 caracteres.";
                    problem.IsVisible=true;
                    return;
                }
                snapshot[refining]=target with {Requests=[..prior,request]};
            }
            var next=new ReviewDraft(mission.Version,OrgOp.Submit,snapshot.Select(s=>s.Current).ToArray(),null,"",Screens:snapshot);
            var all=new Dictionary<string,ReviewDraft>(_reviewDrafts){[mission.Id]=next};
            if(!_inbox.Drafts.SaveReviews(_room,all))
            {
                problem.Text="Não foi possível salvar. Tente capturas menores. A cópia anterior continua guardada.";
                problem.IsVisible=true;
                return;
            }
            _cancelChoice=null;
            _reviewDrafts[mission.Id]=next;
            _draftsChanged=false;
            _orgNotice=refining<0?"Escolhas salvas neste aparelho. Entrega não enviada.":"Escolhas salvas com pedido local. Nada enviado.";
            _editing=null;
            _=NavigateAsync();
        };
        Render();
        _board.Children[0].IsVisible=false;
        _board.Children.Add(page);
        back.Focus();
    }
}
