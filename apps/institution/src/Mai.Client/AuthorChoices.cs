using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using static Mai.Client.Elements;

namespace Mai.Client;

// Versions here belong only to the author's unsent draft. Never use a draft
// number as a submission round or as a reviewer's decision.
internal sealed record AuthorScreen(OrgVariant[] Versions,int Selected)
{
    internal static readonly AuthorScreen Empty=new([],0);
    internal AuthorScreen Include(OrgVariant input)
    {
        var candidate=input with {Round=0};
        int found=Array.FindIndex(Versions,v=>(v with {Round=0,Upload=null})==(candidate with {Upload=null}));
        if(found>=0) return this with {Selected=found+1};
        return new([..Versions,candidate with {Round=Versions.Length+1}],Versions.Length+1);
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
        var back=Icon("ChoicesBack","Voltar ao rascunho",BackPath);
        back.Click+=(_,_)=>BoardBack();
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
        var page=Column("Auto,*,Auto",header,new ScrollViewer{Content=content},footer);
        page.Name="AuthorChoices";
        int opened=-1;
        Button Card(int index,int version,bool overview)
        {
            var screen=screens[index];
            var v=screen.Versions[version-1];
            var label=overview?$"{v.Item} · v{version}":version==screen.Selected?$"Em uso · v{version}":$"Usar v{version}";
            var card=new StackPanel{Spacing=5,Children={Label(label,15,Accent,true,true)}};
            if(v.Capture!=null) card.Children.Add(Thumbnail(mission.Id,v,overview?194:162));
            if(v.Result!="") card.Children.Add(Label(v.Result,15,wrap:true));
            if(v.Evidence!="") card.Children.Add(Label(v.Evidence,14,Muted,wrap:true));
            if(overview && screen.Versions.Length>1) card.Children.Add(Label("Ver versões",14,Accent,true));
            var b=ActionButton(overview?"MyScreen":"MyVersion",label+" · "+v.Result);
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
                var target=opened<0?grid.Children[index]:alternatives.Children[0];
                target.BringIntoView();
            };
            return b;
        }
        void Render()
        {
            grid.Children.Clear();
            grid.RowDefinitions.Clear();
            for(int i=0;i<screens.Length;i++)
            {
                if(i%2==0) grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var card=Card(i,screens[i].Selected,true);
                Grid.SetColumn(card,i%2);
                Grid.SetRow(card,i/2);
                grid.Children.Add(card);
            }
            alternatives.Children.Clear();
            if(opened<0) return;
            alternatives.Children.Add(Label("Versões · "+items[opened].Item,16,bold:true,wrap:true));
            var pair=new Grid{ColumnDefinitions=new("*,*"),ColumnSpacing=8,RowSpacing=8};
            alternatives.Children.Add(pair);
            int count=screens[opened].Versions.Length;
            for(int i=0;i<count;i++)
            {
                if(i%2==0) pair.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var option=Card(opened,count-i,false);
                Grid.SetColumn(option,i%2);
                Grid.SetRow(option,i/2);
                pair.Children.Add(option);
            }
        }
        save.Click+=(_,_)=>{
            if(_disposed || !_host.InForeground || !ReferenceEquals(_editing,edit) || !page.IsEffectivelyVisible || _orgSave!=null) return;
            var next=new ReviewDraft(mission.Version,OrgOp.Submit,screens.Select(s=>s.Current).ToArray(),null,"",Screens:screens);
            var all=new Dictionary<string,ReviewDraft>(_reviewDrafts){[mission.Id]=next};
            if(!_inbox.Drafts.SaveReviews(_room,all))
            {
                problem.Text="Não foi possível salvar. Tente capturas menores. A cópia anterior continua guardada.";
                problem.IsVisible=true;
                return;
            }
            _reviewDrafts[mission.Id]=next;
            _draftsChanged=false;
            _orgNotice="Escolhas salvas neste aparelho. Entrega não enviada.";
            _editing=null;
            _=NavigateAsync();
        };
        Render();
        _board.Children[0].IsVisible=false;
        _board.Children.Add(page);
        back.Focus();
    }
}
