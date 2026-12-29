using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using static Mai.Client.Elements;

namespace Mai.Client;

internal sealed partial class ThreadView
{
    private static string ChoiceText(OrgPick p)=>p.Item+(p.Round==0?" · Pendente":$" · v{p.Round}")+
        (p.Comment==""?"":" · "+p.Comment);

    private void ShowVariant(StackPanel form,string mission,OrgVariant v,string? origin=null)
    {
        var panel=new StackPanel{Spacing=5,Children={Label($"{v.Item} · v{v.Round}"+origin,15,Accent,true,true)}};
        if(v.Capture!=null) panel.Children.Add(Thumbnail(mission,v,230));
        panel.Children.Add(Label(v.Result,16,wrap:true));
        panel.Children.Add(Label("Evidência · "+v.Evidence,14,Muted,wrap:true));
        form.Children.Add(new Border{Background=Brushes.White,CornerRadius=new(14),Padding=new(12),
            Child=panel});
    }

    private Func<OrgChange,OrgChange> DeliveryForm(StackPanel form,OrgMission mission,OrgDelivery delivery,
        OrgChange edit,TextBlock error,StackPanel preview,Button save)
    {
        var draft=_reviewDrafts.GetValueOrDefault(mission.Id);
        bool author=edit.Op==OrgOp.Submit;
        var hint=Label("Ao voltar, o Mai tenta salvar nesta sessão. Capturas grandes podem exceder o limite.",14,Muted,wrap:true);
        hint.IsVisible=draft!=null;
        AutomationProperties.SetLiveSetting(hint,AutomationLiveSetting.Polite);
        var inputs=new List<(TextBox Item,TextBox Result,TextBox Evidence,Func<OrgVariant> Image)>();
        var versionsByRow=new Dictionary<TextBox,AuthorScreen>();
        AuthorScreen[] History()=>inputs.Select(i=>versionsByRow[i.Item]).ToArray();
        var choices=new Dictionary<string,OrgPick>();
        var summary=Label("",15,Accent,true,true);
        AutomationProperties.SetLiveSetting(summary,AutomationLiveSetting.Polite);
        TextBox? note=null;
        OrgVariant[] Items()=>inputs.Select(i=>i.Image() with {Item=i.Item.Text??"",Round=0,Result=i.Result.Text??"",Evidence=i.Evidence.Text??""}).ToArray();
        OrgPick[] Picks()=>delivery.Latest.Select(v=>choices[v.Item]).ToArray();
        void Update()
        {
            if(!ReferenceEquals(_editing,edit)) return;
            error.IsVisible=false;
            hint.IsVisible=true;
            var reason=note?.Text??draft?.Detail??"";
            _draftsChanged=true;
            _reviewDrafts[mission.Id]=new(mission.Version,edit.Op,author?Items():null,author?null:Picks(),reason,
                Screens:author && draft?.Screens!=null?History():null);
        }
        TextBox Box(string key,string label,string text,int max)
        {
            var box=Input(key,label);
            box.MaxLength=max;
            box.TextWrapping=TextWrapping.Wrap;
            box.MaxLines=5;
            box.Text=text;
            box.PropertyChanged+=(_,e)=>{if(e.Property==TextBox.TextProperty) Update();};
            return box;
        }
        if(author)
        {
            if(delivery.Feedback!="") form.Children.Add(Label("Ajuste · "+delivery.Feedback,16,wrap:true));
            var panel=new StackPanel{Spacing=10};
            form.Children.Add(panel);
            var add=ActionButton("OrgAddItem","+ Adicionar tela ou artefato");
            bool fresh=delivery.Round==0;
            void Add(OrgVariant v,bool restored=false)
            {
                var item=Box("OrgItem","Tela ou artefato",v.Item,48);
                var result=Box("OrgName","Resultado",v.Result,500);
                var proof=Box("OrgDetail","Evidência",v.Evidence,300);
                OrgVariant picture=v;
                OrgVariant GetPicture()=>picture;
                versionsByRow[item]=restored?draft?.Screens?.ElementAtOrDefault(inputs.Count)??AuthorScreen.Empty:AuthorScreen.Empty;
                inputs.Add((item,result,proof,GetPicture));
                var fields=new StackPanel{Spacing=6};
                if(fresh)
                {
                    if(versionsByRow[item].Versions.Length>0) item.IsReadOnly=true;
                    fields.Children.Add(item);
                }
                else
                {
                    fields.Children.Add(Label(v.Item,16,bold:true,wrap:true));
                    if(delivery.Decision?.FirstOrDefault(p=>p.Item==v.Item) is {} pick)
                        fields.Children.Add(Label(ChoiceText(pick),14,Accent,wrap:true));
                }
                fields.Children.Add(Label("Resultado",14,Muted,true));
                fields.Children.Add(result);
                fields.Children.Add(Label("Evidência ou referência ao código",14,Muted,true,true));
                fields.Children.Add(proof);
                var photo=new Border();
                var attach=ActionButton("OrgAttach","Anexar captura");
                attach.HorizontalAlignment=HorizontalAlignment.Stretch;
                void RefreshPhoto()
                {
                    photo.Child=picture.Capture==null?null:Thumbnail(mission.Id,picture,144);
                    string title=picture.Capture==null?"Anexar captura":"Trocar captura";
                    attach.Content=title;
                    AutomationProperties.SetName(attach,title+" · "+item.Text);
                }
                RefreshPhoto();
                attach.Click+=async (_,_)=>{
                    attach.IsEnabled=false;
                    try
                    {
                        _authorPicker=true;
                        var bytes=await OpenReviewFile(false);
                        await AfterPicker();
                        await _reading;
                        if(bytes==null || !ReferenceEquals(_editing,edit) || !attach.IsEffectivelyVisible || _orgSave!=null) return;
                        string hash=CaptureFile.Hash(bytes);
                        using var check=Avalonia.Media.Imaging.Bitmap.DecodeToWidth(new MemoryStream(bytes),120);
                        picture=picture with {Item=item.Text??"",Capture=hash,Upload=bytes};
                        RefreshPhoto(); Update();
                    }
                    catch(Exception e) when(e is not OutOfMemoryException)
                    { error.Text="Escolha uma captura PNG ou JPEG de até 4 MB."; error.IsVisible=true; }
                    finally { _authorPicker=false; attach.IsEnabled=true; }
                };
                fields.Children.Add(photo);
                fields.Children.Add(attach);
                if(fresh && inputs.Count>1)
                {
                    var remove=ActionButton("OrgRemoveItem","Remover item");
                    remove.Click+=(_,_)=>{
                        inputs.Remove((item,result,proof,GetPicture));
                        panel.Children.Remove(fields);
                        add.IsVisible=true;
                        Update();
                    };
                    fields.Children.Add(remove);
                }
                panel.Children.Add(fields);
                add.IsVisible=fresh && inputs.Count<8;
            }
            foreach(var v in draft?.Items??(fresh?[new OrgVariant("",0,"","")]:delivery.Latest)) Add(v,true);
            if(fresh)
            {
                var compare=ActionButton("MyChoices","Minhas escolhas");
                compare.HorizontalAlignment=HorizontalAlignment.Stretch;
                compare.Click+=(_,_)=>AuthorChoices(mission,edit,Items(),History(),error);
                preview.Children.Add(compare);
            }
            add.Click+=(_,_)=>{Add(new("",0,"","")); Update(); inputs[^1].Item.Focus();};
            form.Children.Add(add);
        }
        else
        {
            form.Children.Add(Label(mission.Assignee,15,Muted,wrap:true));
            PriorAdjustment(form,delivery);
            form.Children.Add(Label($"Entrega {delivery.Round}",14,Muted,true));
            var jump=ActionButton("OrgSummary","Conferir escolhas");
            jump.HorizontalAlignment=HorizontalAlignment.Stretch;
            jump.Click+=(_,_)=>summary.BringIntoView();
            var compact=Label("",15,Accent,true,true);
            AutomationProperties.SetLiveSetting(compact,AutomationLiveSetting.Polite);
            preview.Children.Add(compact);
            preview.Children.Add(jump);
            var targets=new Dictionary<string,Button>();
            var nextChoice=ActionButton("OrgNextChoice","Escolher versão",true);
            nextChoice.HorizontalAlignment=HorizontalAlignment.Stretch;
            nextChoice.Click+=(_,_)=>{
                if(Picks().FirstOrDefault(p=>p.Round==0) is not {} missing) return;
                var target=targets[missing.Item];
                target.Focus();
                target.BringIntoView();
            };
            preview.Children.Add(nextChoice);
            void Summarize()
            {
                var picks=Picks();
                int pending=picks.Count(p=>p.Round==0);
                nextChoice.IsVisible=edit.Op==OrgOp.Accept && pending>0;
                save.IsVisible=!nextChoice.IsVisible;
                if(nextChoice.IsVisible)
                {
                    string title="Escolher versão de "+picks.First(p=>p.Round==0).Item;
                    nextChoice.Content=Label(title,15,Brushes.White,true,true);
                    AutomationProperties.SetName(nextChoice,title);
                }
                summary.Text=string.Join("  ·  ",picks.Select(p=>p.Item+(p.Round==0?" pendente":$" v{p.Round}")));
                compact.Text=summary.Text;
                compact.IsVisible=summary.Text.Length<=48;
                jump.IsVisible=!compact.IsVisible;
                summary.IsVisible=jump.IsVisible;
                string text=pending==0?$"Conferir {picks.Length} escolhas":$"Conferir escolhas · {pending} pendente(s)";
                jump.Content=text;
                AutomationProperties.SetName(jump,text);
            }
            var restore=new List<Action>();
            var resume=ActionButton("OrgImport","Retomar composição");
            resume.Click+=async (_,_)=>{
                resume.IsEnabled=false;
                try
                {
                    var restored=await ImportComposition(delivery);
                    if(restored==null || !ReferenceEquals(_editing,edit) || !resume.IsEffectivelyVisible || _orgSave!=null) return;
                    foreach(var p in restored) choices[p.Item]=p;
                    foreach(var render in restore) render();
                    Summarize(); Update();
                    resume.Content="Composição retomada";
                }
                catch(Exception e) when(e is not OutOfMemoryException)
                { error.Text=e is OrgConflict?e.Message:"Não foi possível abrir esta composição."; error.IsVisible=true; }
                finally { resume.IsEnabled=true; }
            };
            form.Children.Add(resume);
            foreach(var current in delivery.Latest)
            {
                string item=current.Item;
                var versions=delivery.Options!.Where(v=>v.Item==item).Reverse().ToArray();
                var prior=delivery.Previous.FirstOrDefault()?.Picks?.FirstOrDefault(p=>p.Item==item);
                long initial=prior!=null && current.Round<delivery.Round?prior.Round:versions.Length==1?current.Round:0;
                choices[item]=draft?.Picks?.FirstOrDefault(p=>p.Item==item)??new(item,initial,
                    current.Round<delivery.Round?prior?.Comment??"":"");
                form.Children.Add(Label(item,17,bold:true,wrap:true));
                if(prior!=null) form.Children.Add(Label("Antes · "+ChoiceText(prior),14,Muted,wrap:true));
                var buttons=new List<(Button Button,TextBlock Caption,OrgVariant Option)>();
                var archive=new StackPanel{Spacing=8,IsVisible=false};
                var history=ActionButton("OrgOlder","Versões anteriores");
                void Archive(bool open)
                {
                    if(archive.IsVisible==open) return;
                    archive.Children.Clear();
                    if(open) foreach(var entry in buttons.Skip(2)) archive.Children.Add(entry.Button);
                    archive.IsVisible=open;
                    history.Content=open?"Ocultar histórico":"Versões anteriores";
                    AutomationProperties.SetName(history,history.Content+" · "+item);
                }
                history.Click+=(_,_)=>Archive(!archive.IsVisible);
                void Highlight()
                {
                    foreach(var (b,caption,v) in buttons)
                    {
                        bool selected=choices[item].Round==v.Round;
                        b.Background=selected?Tint:Brushes.White;
                        string state=selected?$"✓ v{v.Round}":$"Escolher v{v.Round}";
                        caption.Text=state;
                        AutomationProperties.SetName(b,$"{item}. Versão {v.Round}. {(selected?"Escolhida":"Escolher")}. {v.Result}. Evidência {v.Evidence}");
                    }
                    if(versions.Skip(2).Any(v=>v.Round==choices[item].Round))
                        Archive(true);
                }
                bool paired=versions.Length>1 && versions.Take(2).Any(v=>v.Capture!=null);
                var pair=new Grid{ColumnDefinitions=new("*,*"),ColumnSpacing=8};
                if(paired) form.Children.Add(pair);
                foreach(var option in versions)
                {
                    var b=ActionButton("OrgOption",item);
                    b.HorizontalAlignment=HorizontalAlignment.Stretch;
                    b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                    b.VerticalContentAlignment=VerticalAlignment.Top;
                    b.Padding=new(9);
                    var caption=Label("",15,Accent,true,true);
                    var card=new StackPanel{Spacing=5};
                    card.Children.Add(caption);
                    if(option.Capture!=null) card.Children.Add(Thumbnail(mission.Id,option,paired?225:270));
                    card.Children.Add(Label(option.Result,15,wrap:true));
                    card.Children.Add(Label(option.Evidence,14,Muted,wrap:true));
                    b.Content=card;
                    b.Click+=(_,_)=>{
                        choices[item]=choices[item] with {Round=option.Round};
                        Highlight(); Summarize(); Update();
                    };
                    if(buttons.Count<2)
                    {
                        if(paired) {Grid.SetColumn(b,buttons.Count); pair.Children.Add(b);}
                        else form.Children.Add(b);
                    }
                    buttons.Add((b,caption,option));
                }
                targets[item]=buttons[0].Button;
                if(paired)
                {
                    var zoom=ActionButton("OrgZoom","Ampliar capturas");
                    bool expanded=false;
                    zoom.Click+=(_,_)=>{
                        expanded=!expanded;
                        pair.RowDefinitions=new(expanded?"Auto,Auto":"Auto");
                        pair.RowSpacing=8;
                        for(int i=0;i<2;i++)
                        {
                            var card=buttons[i].Button;
                            Grid.SetColumn(card,expanded?0:i);
                            Grid.SetRow(card,expanded?i:0);
                            Grid.SetColumnSpan(card,expanded?2:1);
                            foreach(var image in card.GetLogicalDescendants().OfType<Image>())
                                image.MaxHeight=expanded?650:225;
                        }
                        string title=expanded?"Comparar lado a lado":"Ampliar capturas";
                        zoom.Content=title;
                        AutomationProperties.SetName(zoom,title+" · "+item);
                        Avalonia.Threading.Dispatcher.UIThread.Post(()=>buttons[0].Button.BringIntoView(),
                            Avalonia.Threading.DispatcherPriority.Loaded);
                    };
                    form.Children.Add(zoom);
                }
                if(versions.Length>2) { form.Children.Add(history); form.Children.Add(archive); }
                Highlight();
                if(edit.Op==OrgOp.Return)
                {
                    var pending=ActionButton("OrgPending","Deixar pendente");
                    AutomationProperties.SetName(pending,"Deixar pendente · "+item);
                    pending.Click+=(_,_)=>{
                        choices[item]=choices[item] with {Round=0};
                        Highlight(); Summarize(); Update();
                    };
                    form.Children.Add(pending);
                }
                var comment=Box("OrgComment","Comentário · "+item,choices[item].Comment,200);
                comment.PropertyChanged+=(_,e)=>{
                    if(e.Property!=TextBox.TextProperty) return;
                    choices[item]=choices[item] with {Comment=comment.Text??""};
                    Update();
                };
                form.Children.Add(comment);
                restore.Add(()=>{ comment.Text=choices[item].Comment; Highlight(); });
            }
            if(edit.Op==OrgOp.Return)
            {
                form.Children.Add(Label("O que precisa mudar?",14,Muted,true));
                note=Box("OrgDetail","Pedido de ajuste",draft?.Detail??"",300);
                form.Children.Add(note);
            }
            Summarize();
            form.Children.Add(summary);
            form.Children.Add(ExportButton(mission,delivery,()=>Picks().Select(p=>p with {Comment=p.Comment.Trim()}).ToArray()));
        }
        form.Children.Add(hint);
        if(draft!=null)
        {
            var discard=ActionButton("OrgDiscardDraft","Descartar rascunho");
            discard.Click+=(_,_)=>{
                if(!ReferenceEquals(_editing,edit) || _orgSave!=null) return;
                _reviewDrafts.Remove(mission.Id);
                _draftsChanged=true;
                BoardBack();
            };
            form.Children.Add(discard);
        }
        return change=>{
            if(author)
            {
                var items=Items().Select(i=>i with {Item=i.Item.Trim(),Result=i.Result.Trim(),Evidence=i.Evidence.Trim()}).ToArray();
                if(items.Length==1 && items[0].Item=="") items[0]=items[0] with {Item="Resultado"};
                return change with {Items=items};
            }
            return change with {Picks=Picks().Select(p=>p with {Comment=p.Comment.Trim()}).ToArray(),Detail=note?.Text?.Trim()??""};
        };
    }
}
