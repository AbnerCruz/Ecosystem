using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using static Mai.Client.Elements;

namespace Mai.Client;

public sealed partial class MainView
{
    internal bool RoomOpeningV1 {get;init;} // No production installation opts in.
    private readonly Button _startRoom=Icon("NewRoom","Nova conversa",
        "M11 4 H5 Q3 4 3 6 V19 Q3 21 5 21 H18 Q20 21 20 19 V13 M8 16 L9 12 L19 2 L22 5 L12 15 Z");
    private CancellationTokenSource? _creating;

    private void CloseCreation()
    {
        var active=_creating;
        _creating=null;
        active?.Cancel();
        active?.Dispose();
    }

    private async Task NewRoomAsync(bool resumeOrganization=false)
    {
        if (_inbox is not {} inbox || _creating!=null || _disposed || Content!=_home || _busy) return;
        _timer.Stop();
        StopSummaries();
        _generation++;
        var active=CancellationTokenSource.CreateLinkedTokenSource(_end.Token,inbox.Ended);
        _creating=active;
        var ct=active.Token;
        var back=Icon("Back","Voltar às conversas",BackPath);
        back.Click+=(_,_)=>Back();
        var head=Row("Auto,*",back,Label("Nova conversa",21,bold:true));
        head.Margin=new(6,10);
        var title=Input("RoomTitle","Nome do grupo (obrigatório)");
        title.MaxLength=200;
        var query=Input("PeopleSearch","Buscar participante");
        var picks=ActionButton("Picked","Ver selecionados");
        picks.HorizontalAlignment=HorizontalAlignment.Left;
        picks.Padding=new(4,0);
        bool reviewing=false;
        var contacts=new StackPanel { Margin=new(16,8),Spacing=4 };
        var pending=inbox.Drafts.PendingRoom;
        var selected=pending?.People.ToList() ?? new List<Contact>();
        var submit=ActionButton("CreateRoom",pending==null ? "Criar conversa" : "Confirmar criação",true);
        submit.HorizontalAlignment=HorizontalAlignment.Stretch;
        var info=Label("Buscando participantes…",14,Muted,wrap:true);
        info.Name="CreationState";
        var reveal=Icon("RevealSearch","Buscar participante",Search);
        reveal.IsVisible=false;
        var form=new StackPanel { Margin=new(16,2),Spacing=8,Children={title,query,Row("*,Auto",picks,reveal)} };
        var footer=new StackPanel {Margin=new(16,8,16,16),Spacing=8,Children={info,submit}};
        var discard=ActionButton("ForgetRoom","Remover atalho de retomada");
        var reload=ActionButton("ReloadContacts","Tentar novamente");
        reload.IsVisible=false;
        discard.IsVisible=pending!=null;
        footer.Children.Add(reload);
        footer.Children.Add(discard);
        var people=new ScrollViewer { Name="PeopleList",Content=new StackPanel { Children={form,contacts} } };
        Contact[] choices=[];
        bool running=true;
        bool collapsed=false;
        var view=Column("Auto,*,Auto",head,people,footer);
        view.SizeChanged+=(_,args)=>{
            var compact=args.NewSize.Height<420;
            head.Margin=new(6,compact?2:10);
            footer.Margin=new(16,compact?4:8,16,compact?4:16);
            Enable();
        };
        Content=view;
        if(pending==null && CreationFor(inbox) is {} local)
        {
            if(!inbox.OffersCreation || resumeOrganization && inbox.Drafts.OrganizationName!=null)
            {
                StartOrganization(inbox,local,null,ct);
                return;
            }
            string StartLabel()=>inbox.Drafts.OrganizationName==null?"Criar organização":"Retomar organização";
            var start=ActionButton("OrgStart",StartLabel());
            start.HorizontalAlignment=HorizontalAlignment.Stretch;
            start.Click+=(_,_)=>{
                if(CreationFor(inbox) is not {} current) { Back(); return; }
                StartOrganization(inbox,current,()=>{
                    start.Content=StartLabel();
                    AutomationProperties.SetName(start,StartLabel());
                    Content=view;
                },ct);
            };
            form.Children.Insert(0,start);
        }
        title.Text=pending?.Title;

        void Enable()
        {
            discard.IsVisible=pending!=null && !running;
            var frozen=running || pending!=null;
            title.IsVisible=selected.Count>1 && pending?.Room==null;
            title.IsReadOnly=frozen;
            if (selected.Count==0) reviewing=false;
            bool search=!frozen && choices.Length>4 && !reviewing;
            reveal.IsVisible=search && title.IsVisible && collapsed && view.Bounds.Height<420 && string.IsNullOrEmpty(query.Text);
            query.IsVisible=search && !reveal.IsVisible;
            picks.IsVisible=pending==null && choices.Length>4 && selected.Count>0;
            picks.Content=reviewing ? "Todos os participantes" : $"Ver selecionados ({selected.Count})";
            AutomationProperties.SetName(picks,picks.Content.ToString());
            submit.Content=inbox.Drafts.UnsavedRoom ? "Salvar recibo" : pending?.Room!=null ? "Abrir conversa" : pending!=null ? "Confirmar criação" : selected.Count>1 ? "Criar grupo" : "Iniciar conversa";
            AutomationProperties.SetName(submit,submit.Content.ToString());
            submit.IsEnabled=!running && (pending?.Room!=null || selected.Count is >=1 and <=16 && selected.All(choices.Contains) &&
                (selected.Count==1 ||
                    Creation.Printable(title.Text?.Trim() ?? "",200)));
        }
        void RenderPeople()
        {
            contacts.Children.Clear();
            if(pending?.Room!=null) return;
            foreach (var person in choices)
            {
                if (pending!=null || reviewing ? !selected.Contains(person) : !Matches(person.Name,query.Text??"")) continue;
                var chosen=selected.Contains(person);
                var kind=person.Kind=="agent" ? "Agente" : "Pessoa";
                var duplicate=choices.Count(c=>string.Equals(c.Name,person.Name,StringComparison.OrdinalIgnoreCase))>1;
                var caption=duplicate ? kind+" · "+person.Id : kind;
                var pick=ActionButton("PickPerson",person.Name+", "+caption+(chosen ? ", selecionado":""));
                pick.Background=chosen ? Tint : Brushes.Transparent;
                pick.Padding=new(12,8);
                pick.IsEnabled=!running && pending==null && (chosen || selected.Count<16);
                pick.HorizontalAlignment=pick.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                pick.Content=Row("Auto,*,Auto",Avatar(person.Name),new StackPanel{ Children={
                    Label(person.Name,16,bold:true),Label(caption,13,Muted,wrap:duplicate)} },
                    chosen ? Glyph("M4 12 L10 18 L21 5",Accent,18) : new Border {Width=20,Height=20,CornerRadius=new(10),
                        BorderThickness=new(1),BorderBrush=Muted});
                pick.Click+=(_,_)=>{
                    if (running || pending!=null) return;
                    if (!selected.Remove(person) && selected.Count<16) selected.Add(person);
                    Enable();
                    RenderPeople();
                };
                contacts.Children.Add(pick);
            }
            if (contacts.Children.Count==0)
                contacts.Children.Add(Label("Nenhum participante disponível.",15,Muted,wrap:true));
        }

        title.GotFocus+=(_,_)=>{ collapsed=true; Enable(); };
        reveal.Click+=(_,_)=>{ collapsed=false; Enable(); query.Focus(); };
        picks.Click+=(_,_)=>{ reviewing=!reviewing; Enable(); RenderPeople(); people.ScrollToHome(); };
        AutomationProperties.SetLiveSetting(info,AutomationLiveSetting.Polite);
        var confirming=false;
        discard.Click+=(_,_)=>{
            if(ct.IsCancellationRequested || pending==null || running) return;
            if(!confirming)
            {
                confirming=true;
                info.IsVisible=true;
                info.Text=pending.Room!=null ? "A conversa será mantida. Remover apenas o atalho deste aparelho?" :
                    "A conversa pode já existir. Só a retomada neste aparelho será removida.";
                discard.Content="Remover retomada";
                AutomationProperties.SetName(discard,"Remover retomada");
                return;
            }
            try { inbox.Drafts.StoreCreation(null); Back(); }
            catch(Exception e) when(e is not OutOfMemoryException) { info.Text="Não foi possível remover a retomada."; }
        };
        const string unsaved="Conversa criada. Salve o recibo neste aparelho antes de sair.";
        async Task Load()
        {
            if(ct.IsCancellationRequested) return;
            running=true;
            confirming=false;
            discard.Content="Remover atalho de retomada";
            AutomationProperties.SetName(discard,"Remover atalho de retomada");
            reload.IsVisible=false;
            submit.IsVisible=true;
            Enable();
            try
            {
                if(pending?.Room==null) choices=await inbox.ContactsAsync(ct);
                if(ct.IsCancellationRequested) return;
                info.Text=inbox.Drafts.UnsavedRoom ? unsaved : pending?.Room!=null ? "Conversa criada. Confira o acesso para abrir." :
                    pending!=null && !selected.All(choices.Contains) ? "A lista de participantes mudou. Criação suspensa." :
                    pending!=null ? "Criação sem confirmação." : null;
                info.IsVisible=info.Text!=null;
            }
            catch(Exception ex) when(ex is not OutOfMemoryException)
            {
                if(ct.IsCancellationRequested) return;
                if(Denied(ex) && ex is not HttpRequestException {StatusCode:System.Net.HttpStatusCode.Forbidden})
                { CloseCreation(); await ExitAsync(false); return; }
                choices=[];
                info.Text="Não foi possível consultar os participantes.";
                info.IsVisible=reload.IsVisible=true;
                submit.IsVisible=false;
            }
            running=false;
            Enable();
            if(submit.IsVisible) RenderPeople();
        }
        reload.Click+=async (_,_)=>await Load();
        await Load();
        if(ct.IsCancellationRequested) return;
        title.PropertyChanged+=(_,e)=>{ if(e.Property==TextBox.TextProperty) Enable(); };
        query.PropertyChanged+=(_,e)=>{ if(e.Property==TextBox.TextProperty) RenderPeople(); };
        submit.Click+=async (_,_)=>{
            if (running || !submit.IsEnabled || ct.IsCancellationRequested) return;
            running=true;
            confirming=false;
            discard.Content="Remover atalho de retomada";
            AutomationProperties.SetName(discard,"Remover atalho de retomada");
            Enable();
            RenderPeople();
            info.IsVisible=true;
            info.Text=pending?.Room!=null?"Verificando acesso…":"Conferindo participantes…";
            var plan=pending ?? new Creation(selected.Count==1 ? selected.Single().Name :
                title.Text!.Trim(),selected.OrderBy(p=>p.Id,StringComparer.Ordinal).ToArray(),Guid.NewGuid().ToString("N"));
            try
            {
                if(inbox.Drafts.UnsavedRoom)
                {
                    inbox.Drafts.StoreCreation(plan);
                    running=false;
                    info.Foreground=Muted;
                    info.Text="Recibo salvo. Confira o acesso para abrir.";
                    Enable();
                    return;
                }
                var entry=await inbox.CreateAsync(plan,ct);
                ct.ThrowIfCancellationRequested();
                CloseCreation();
                Content=_home;
                _requests=[];
                SelectOrders(false);
                OpenRoom(entry);
            }
            catch(Exception ex) when(ex is not OutOfMemoryException)
            {
                if (ct.IsCancellationRequested) return;
                if (Denied(ex) && ex is not HttpRequestException {StatusCode:System.Net.HttpStatusCode.Forbidden}) { CloseCreation(); await ExitAsync(false); return; }
                pending=inbox.Drafts.PendingRoom;
                running=false;
                info.Foreground=Error;
                if (pending!=null) title.Text=pending.Title;
                info.Text=inbox.Drafts.UnsavedRoom ? unsaved : pending?.Room!=null ? "Conversa criada. Não foi possível confirmar o acesso." :
                    ex is HttpRequestException {StatusCode:System.Net.HttpStatusCode.Forbidden} ? "Criação indisponível. Confira seu acesso." :
                    ex is InvalidOperationException ? "Participantes alterados. Volte e confira." :
                    pending==null ? "Conversa não criada." : "Criação sem confirmação.";
                Enable();
                RenderPeople();
            }
        };
    }
}
