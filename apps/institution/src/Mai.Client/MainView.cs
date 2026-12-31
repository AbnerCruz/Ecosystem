using System.Net;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Ecosystem.Identity.Client;
using static Mai.Client.Elements;

namespace Mai.Client;

public sealed partial class MainView : UserControl, IDisposable
{
    private readonly Identity? _identity;
    private readonly CancellationTokenSource _end = new();
    private readonly DispatcherTimer _timer = new();
    private readonly TextBox _search = Input("Search","Buscar conversas e pessoas");
    private readonly StackPanel _rows = new();
    private readonly ScrollViewer _list;
    private readonly Grid _home;
    private readonly Button _refresh = Icon("Reload","Atualizar conversas",Renew);
    private readonly TextBlock _notice = Label("",14,Error,wrap:true);
    private IReadOnlyList<MessagesInbox.Entry> _entries => _inbox?.Entries ?? [];
    private ThreadView? _thread;
    private MessagesInbox? _inbox;
    private bool _active = true, _started, _disposed, _busy;
    private int _delay = 5;
    private bool _reconnecting;
    private bool _rosterReady;
    private readonly Button _retryRoster = ActionButton("RetryRoster","Tentar novamente",true);
    private readonly TextBlock _rosterStatus = Label("",16,Muted,wrap:true);
    private readonly StackPanel _rosterPanel = new() {Margin=new(20,28),Spacing=16};
    private int _reconnectDelay=2;
    private long _generation;

    public MainView(string? instance, IRefreshTokenStore store, Func<Uri,CancellationToken,Task<Uri>> browser)
        : this(instance,store,browser,null) { }

    internal MainView(string? instance, IRefreshTokenStore store, Func<Uri,CancellationToken,Task<Uri>> browser,
        HttpMessageHandler? transport) : this(instance, () => store, browser, transport) { }

    internal MainView(string? instance, Func<IRefreshTokenStore> openStore,
        Func<Uri,CancellationToken,Task<Uri>> browser, HttpMessageHandler? transport = null)
    {
        if (OperatingSystem.IsAndroid()) TopLevel.SetAutoSafeAreaPadding(this,false);
        Background = Brushes.White;
        Foreground = Ink;
        if (instance != null)
        {
            try { _identity = new Identity(instance,openStore(),browser,transport); }
            catch (SessionException e) when (e.Code == "no_private_storage")
            { Content = Welcome("Armazenamento protegido indisponível. Feche e reabra a Mai.",null); }
            catch (Exception e) when (e is not OutOfMemoryException)
            { Content = Welcome("Não foi possível abrir a sessão protegida.",null); }
        }
        var account = Icon("Account","Conta Abi",Person);
        account.Background = Tint;
        account.Click += (_,_) => Account();
        _startRoom.IsVisible=false;
        _startRoom.Background=Tint;
        _startRoom.Click+=async (_,_)=>await NewRoomAsync();
        var header = Row("*,Auto,Auto,Auto",Label("Conversas",24,bold:true),_startRoom,_refresh,account);
        header.Margin = new(20,16,14,14);
        _rosterPanel.Children.Add(Label("Conta Abi conectada",18,bold:true,wrap:true));
        _rosterPanel.Children.Add(_rosterStatus);
        _rosterPanel.Children.Add(_retryRoster);
        _retryRoster.HorizontalAlignment=HorizontalAlignment.Stretch;
        _retryRoster.Click+=async (_,_)=>await RefreshAsync();
        AutomationProperties.SetLiveSetting(_rosterStatus,AutomationLiveSetting.Polite);
        _refresh.Click += async (_,_) => await RefreshAsync();
        _search.Background = Surface;
        _search.Margin = new(16,0,16,10);
        _search.PropertyChanged += (_,e) => { if (e.Property == TextBox.TextProperty) Render(); };
        _list = new ScrollViewer { Content=_rows };
        _notice.Margin = new(20,6);
        _notice.IsVisible = false;
        _filters.Children.Add(_all);
        _filters.Children.Add(_orders);
        _filters.Children.Add(_unsent);
        foreach(var button in new[]{_all,_orders,_unsent}) button.Padding=new(10,6);
        _unsent.Click+=(_,_)=>SelectOrders(false,true);
        _all.Click+=(_,_)=>SelectOrders(false);
        _orders.Click+=(_,_)=>SelectOrders(true);
        _home = Column("Auto,Auto,Auto,Auto,*",header,_search,_filters,_notice,_list);
        _timer.Tick += async (_,_) =>
        {
            _timer.Stop();
            if (_busy || !_active || _disposed) return;
            if (_reconnecting) await ConnectAsync(false);
            else if (_thread != null) await _thread.UpdateAsync();
            else if (Content == _home) await RefreshAsync();
        };
        Loaded += async (_,_) =>
        {
            if (_started || _disposed) return;
            _started=true;
            if (_identity != null) await ConnectAsync(false);
            else Content ??= Welcome("Esta edição ainda não tem uma conexão autorizada com a Conta Abi. Conversas, planos pessoais e gestão de missões estão indisponíveis.",null);
        };
        DetachedFromVisualTree += (_,_) => { StopViewport(); _timer.Stop(); };
        AttachedToVisualTree += (_,_) => { StartViewport(); if (_started) Arm(true); };
    }

    private Control Welcome(string? status, string? action)
    {
        var stack = new StackPanel { Spacing=16, MaxWidth=360, Margin=new(28), VerticalAlignment=VerticalAlignment.Center };
        stack.Children.Add(Label("Mai",40,Accent,true));
        stack.Children.Add(Label("Suas conversas",24,bold:true));
        if (status != null) stack.Children.Add(Label(status,16,Muted,wrap:true));
        if (action != null)
        {
            var enter = ActionButton(_reconnecting ? "Reconnect" : "Connect",action,true);
            enter.HorizontalAlignment=HorizontalAlignment.Stretch;
            enter.Click += async (_,_) => await ConnectAsync(!_reconnecting);
            stack.Children.Add(enter);
            if(_reconnecting)
            {
                var leave=ActionButton("LeaveWaiting",_identity!.BoundSession?"Sair neste aparelho":"Cancelar entrada");
                leave.MinHeight=48;
                leave.Click+=async (_,_)=>{
                    if(!InForeground || _busy || !_reconnecting || !leave.IsEffectivelyVisible) return;
                    _timer.Stop();
                    _reconnecting=false;
                    bool loss;
                    try { loss=_identity.HasLocalWork(); }
                    catch(Exception e) when(e is not OutOfMemoryException) { loss=true; }
                    if(!loss) { await ExitAsync(true); return; }
                    var confirm=ActionButton("ConfirmWaitingExit","Apagar e sair");
                    var keep=ActionButton("KeepWaiting","Continuar tentando",true);
                    confirm.MinHeight=keep.MinHeight=48;
                    var review=new ScrollViewer { Name="WaitingExit", Content=new StackPanel {
                        Margin=new(24),Spacing=16,VerticalAlignment=VerticalAlignment.Center,Children={
                            Label("Sair neste aparelho?",23,bold:true),
                            Label("Sair pode apagar rascunhos e outros dados locais. Para conferi-los, aguarde a conexão.",16,wrap:true),
                            keep,confirm } } };
                    keep.Click+=(_,_)=>{ if(InForeground && Content==review) Back(); };
                    confirm.Click+=async (_,_)=>{ if(InForeground && Content==review) await ExitAsync(true); };
                    Content=review;
                };
                stack.Children.Add(leave);
            }
        }
        return new ScrollViewer { Content=stack };
    }

    private void ShowWaiting()
    {
        _reconnecting=true;
        var standby=Welcome(_identity!.BoundSession ? "Aguardando conexão. A Mai tentará novamente." :
            "Aguardando conexão para confirmar sua conta. Se fechar a Mai, será preciso entrar de novo.","Tentar agora");
        standby.Name="WaitingForConnection";
        Content=standby;
    }

    private async Task ConnectAsync(bool interactive)
    {
        if (_busy || _identity == null || _disposed) return;
        _timer.Stop();
        _busy = true;
        _reconnecting=false;
        if (Content is not Control { Name:"WaitingForConnection" } waiting)
            Content = Welcome("Conectando…",null);
        else waiting.IsEnabled=false;
        try
        {
            _inbox = await _identity.ConnectAsync(interactive,_end.Token);
            if (_disposed) return;
            _inbox.RoomOpeningV1=RoomOpeningV1;
            _inbox.MaiReplies=MaiReplies;
            _reconnectDelay=2;
            _rosterReady=false;
            _rosterStatus.Text="Carregando conversas…";
            _retryRoster.IsVisible=false;
            Content = _home;
            Render();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            if (_disposed) return;
            // Retry only an existing session. Never reopen the browser, retry a
            // submitted message or show private drafts before fresh authorization.
            if (_identity.HasSession && e is (HttpRequestException { StatusCode: null or HttpStatusCode.RequestTimeout or
                HttpStatusCode.TooManyRequests or >= HttpStatusCode.InternalServerError } or
                OperationCanceledException or SessionException { Code:"issuer_unavailable" }))
            {
                _reconnecting=true;
                if (Content is Control { Name:"WaitingForConnection" } retry) retry.IsEnabled=true;
                else
                {
                    ShowWaiting();
                }
                Arm(false);
                return;
            }
            var status = e switch {
                UnauthorizedAccessException when !interactive => null,
                UnauthorizedAccessException => "A Conta Abi não confirmou acesso a Mensagens.",
                SessionException { Code: "invalid_grant" } => "Sessão encerrada.",
                _ => "Não foi possível conectar. Tente novamente."
            };
            Content=Welcome(status,"Entrar com a Conta Abi");
            return;
        }
        finally { _busy = false; }
        await RefreshAsync();
    }

    private Button SoloPlan(bool fromAccount)
    {
        var inbox=_inbox!;
        var button=ActionButton("SoloPlan",inbox.Drafts.Plan(null)==null?"Criar plano pessoal":"Abrir plano pessoal",
            !fromAccount && !_startRoom.IsVisible);
        button.IsVisible=_rosterReady;
        button.MinHeight=48;
        button.Click+=(_,_)=>{
            if(!InForeground || inbox!=_inbox || inbox.Ended.IsCancellationRequested ||
                !_rosterReady || !button.IsEffectivelyVisible) return;
            _timer.Stop();
            StopSummaries();
            _generation++;
            Planner? page=null;
            bool Current()=>InForeground && Content==page && _inbox==inbox && !inbox.Ended.IsCancellationRequested;
            page=new Planner(inbox.Drafts,null,Current,()=>{
                if(!Current()) return;
                if(fromAccount) Account();
                else { Content=_home; Render(); _=RefreshAsync(); }
            }) { SaveTarget=SaveTarget, SessionEnded=inbox.Ended };
            Content=page;
            page.Start();
        };
        return button;
    }

    private bool OwnSession()
    {
        try { return _identity?.CurrentSession==true; }
        catch(Exception e) when(e is not OutOfMemoryException) { return false; }
    }

    private ScrollViewer? _exitReview;

    private void Account(bool confirming=false)
    {
        if (_inbox == null || _disposed) return;
        if(!OwnSession()) { _=ExitAsync(false); return; }
        _timer.Stop();
        StopSummaries();
        _generation++;
        var back = Icon("Back","Voltar",BackPath);
        back.Click += (_,_) => Back();
        var inbox=_inbox;
        string? loss;
        try { loss=inbox.Drafts.ExitWarning(_entries.Any(e=>inbox.Open(e).HasDraft)); }
        catch(Exception e) when(e is not OutOfMemoryException)
        { loss="Não foi possível conferir os dados locais. Sair pode apagar conteúdo não salvo."; }
        confirming &= loss!=null;
        var logout=ActionButton(confirming?"ConfirmLogout":"Logout",confirming?"Apagar e sair":"Sair neste aparelho");
        logout.Foreground=Error;
        logout.MinHeight=48;
        var page=new ScrollViewer();
        var body=new StackPanel { Margin=new(16),Spacing=16 };
        body.Children.Add(Row("Auto,*",back,Label(confirming?"Sair da conta?":"Conta Abi",23,bold:true)));
        if(!confirming) body.Children.Add(SoloPlan(true));
        if(loss!=null)
        {
            body.Children.Add(Label(loss,16,wrap:true));
            if(inbox.Drafts.HasPendingMissions)
                body.Children.Add(Label("Confira se a missão já existe antes de criá-la de novo.",14,Muted,wrap:true));
        }
        if(confirming)
        {
            var keep=ActionButton("KeepSession","Voltar sem sair",true);
            keep.MinHeight=48;
            keep.Click+=(_,_)=>Back();
            body.Children.Add(Label(inbox.Drafts.Plan(null)!=null ?
                "Para guardar uma cópia, volte e abra o plano pessoal." :
                inbox.Drafts.HasMissionFiles ? "Para salvar um anexo, volte e abra a missão." :
                inbox.Drafts.HasPlans || _entries.Any(e=>inbox.Open(e).HasDraft) ?
                    "Para salvar planos e textos, abra Cópias pessoais nos dados da conversa." :
                    "Volte para conferir seus dados antes de sair.",14,Muted,wrap:true));
            body.Children.Add(keep);
        }
        logout.Click+=async (_,_)=>{
            if(!InForeground || Content!=page || _inbox!=inbox || inbox.Ended.IsCancellationRequested) return;
            if(!confirming && loss!=null) { Account(true); return; }
            await ExitAsync(true);
        };
        body.Children.Add(logout);
        page.Content=body;
        _exitReview=confirming?page:null;
        Content=page;
    }

    internal async Task ExitAsync(bool requested)
    {
        if (_disposed || _identity == null || (_inbox == null &&
            (!requested || _busy || Content is not Control { Name:"WaitingForConnection" or "WaitingExit" }))) return;
        _reconnecting=false;
        _generation++;
        _timer.Stop();
        StopSummaries();
        _thread?.Dispose();
        _thread=null;
        _startRoom.IsVisible=false;
        _requests=[];
        _draftsOnly=_ordersOnly=false;
        _search.PlaceholderText="Buscar conversas e pessoas";
        AutomationProperties.SetName(_search,_search.PlaceholderText);
        _rows.Children.Clear();
        _exitReview=null;
        _inbox?.Dispose();
        _inbox=null;
        _search.Text="";
        _notice.IsVisible=false;
        _busy=true;
        Content=Welcome("Encerrando sessão…",null);
        string? reason = requested ? null : "O acesso a Mensagens foi encerrado.";
        if(!OwnSession())
        {
            _identity.Dispose();
            Content=Welcome("A sessão neste aparelho mudou ou está indisponível. Reabra a Mai.",null);
            _busy=false;
            return;
        }
        try { await _identity.SignOutAsync(); }
        catch (SessionException e) when (e.Code=="remote_revocation_unconfirmed")
        { reason="Você saiu neste aparelho. O servidor não confirmou a revogação."; }
        catch (Exception e) when (e is not OutOfMemoryException)
        { reason="Não foi possível confirmar a saída segura."; }
        if (!_disposed) Content=Welcome(reason,"Entrar com a Conta Abi");
        _busy=false;
    }

    internal async Task LeaveDeniedRoomAsync(ThreadView caller,string room)
    {
        if (_disposed || _thread!=caller || _inbox==null) return;
        _generation++;
        _thread.Dispose();
        _thread=null;
        _inbox.Hide(room);
        _requests=[];
        Content=_home;
        Render();
        await RefreshAsync();
    }

    public bool Back()
    {
        if(!_disposed && !_busy && Content is Control { Name:"WaitingExit" })
        {
            ShowWaiting();
            Arm(false);
            return true;
        }
        if (_disposed || _inbox == null) return false;
        if (Content == _home)
        {
            if (string.IsNullOrEmpty(_search.Text))
            {
                if (!_ordersOnly && !_draftsOnly) return false;
                SelectOrders(false);
                return true;
            }
            _search.Text="";
            return true;
        }
        if(Content==_exitReview && _exitReview!=null) { Account(); return true; }
        if(Content is Planner personal) { personal.Back(); return true; }
        CloseCreation();
        if (_thread?.DismissOverlay()==true) return true;
        _generation++;
        if (_thread?.Checkpoint()==false) return true;
        _thread?.Dispose();
        _thread=null;
        _requests=[];
        Content=_home;
        Render();
        _ = RefreshAsync();
        return true;
    }

    internal bool InForeground => _active && !_disposed;
    internal long LastSequence(string room) => _inbox?.Preview(room).Sequence ?? 0;

    public void SetActive(bool active)
    {
        _active=active;
        if(active && _inbox!=null && !OwnSession()) { _=ExitAsync(false); return; }
        if(active) _thread?.ResumePicker();
        if(active && Content is Planner plan) plan.ResumePicker();
        if (!active) { StopSummaries(); _timer.Stop(); _thread?.Suspend(); }
        else if (_reconnecting) _ = ConnectAsync(false);
        else if (_thread != null) _ = _thread.UpdateAsync();
        else if (Content==_home) _ = RefreshAsync();
    }

    internal void Arm(bool changed,bool reading=false)
    {
        _timer.Stop();
        _delay = reading ? 60 : changed ? 5 : Math.Min(60,_delay*2);
        if (_disposed || !_active || !IsLoaded ||
            (!_reconnecting && (_inbox == null || (_thread==null && Content!=_home)))) return;
        _timer.Interval=TimeSpan.FromSeconds(_reconnecting ? _reconnectDelay : _delay);
        if (_reconnecting) _reconnectDelay=Math.Min(60,_reconnectDelay*2);
        _timer.Start();
    }

    internal static bool Denied(Exception e) => e is UnauthorizedAccessException or SessionException { Code: "invalid_grant" or "local_session_clear_failed" or "local_session_write_failed" } or
        HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden };

    internal async Task RefreshAsync()
    {
        if (_busy || _inbox == null || _disposed || Content != _home) return;
        _startRoom.IsEnabled=false;
        _timer.Stop();
        _retryRoster.IsEnabled=_refresh.IsEnabled=false;
        var generation = _generation;
        _busy=true;
        var changed=false;
        try
        {
            var prior=_entries;
            var previous=prior.Select(e=>_inbox!.Preview(e.Id)).ToArray();
            var entries=await _inbox.ListAsync(_end.Token,()=>generation==_generation && !_disposed && Content==_home);
            if (generation != _generation || _disposed) return;
            // Discard stale cards before the next await, even if the secondary
            // task-status query is slow. Card clicks also check current membership.
            bool rosterChanged=!prior.SequenceEqual(entries);
            if (rosterChanged) { StopSummaries(); _requests=[]; }
            _inbox.Drafts.Restore(_inbox,entries);
            bool first=!_rosterReady;
            _rosterReady=true;
            _inbox.ResolveManagement(Management);
            var canStart=_inbox.Drafts.PendingRoom!=null || _inbox.OffersCreation || CreationFor(_inbox)!=null;
            bool creationChanged=_startRoom.IsVisible!=canStart;
            _startRoom.IsVisible=canStart;
            AutomationProperties.SetName(_startRoom,_inbox.Drafts.PendingRoom!=null?"Retomar criação":_inbox.OffersCreation?"Nova conversa":"Criar organização");
            if (first || rosterChanged && prior.Count>0) Render();
            Request[] orders=[];
            bool failed=false;
            try { orders=await CurrentAsync(_inbox,entries,_end.Token); }
            catch(Exception e) when(!Denied(e) && e is not OutOfMemoryException) { failed=true; }
            if (generation != _generation || _disposed) return;
            changed = creationChanged || !orders.SequenceEqual(_requests) || rosterChanged ||
                !previous.SequenceEqual(entries.Select(e=>_inbox!.Preview(e.Id)));
            if (!orders.SequenceEqual(_requests)) StopSummaries();
            if (!failed) _inbox.Drafts.RetainVisible(orders.Select(r=>r.Update));
            _requests=orders;
            _notice.IsVisible=failed;
            if (failed) _notice.Text="Não foi possível atualizar os pedidos.";
            if (changed || _rows.Children.Count==0) Render();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            if (_disposed || generation != _generation) return;
            if (Denied(e)) await ExitAsync(false);
            else if (!_rosterReady)
            {
                _rosterStatus.Text=e switch {
                    HttpRequestException {StatusCode:>=HttpStatusCode.InternalServerError} => "O serviço de conversas está indisponível no momento.",
                    HttpRequestException {StatusCode:null} or OperationCanceledException => "Confira sua conexão para carregar as conversas.",
                    _ => "Não foi possível carregar as conversas."
                };
                _retryRoster.IsVisible=true;
                Render();
            }
            else
            {
                StopSummaries();
                _requests=[];
                Render();
                _notice.Text="Não foi possível atualizar as conversas.";
                _notice.IsVisible=true;
            }
        }
        finally
        {
            if (_inbox != null && !_disposed)
            {
                _busy=false;
                _startRoom.IsEnabled=true;
                _retryRoster.IsEnabled=_refresh.IsEnabled=true;
                if (Content==_home) Arm(changed || _requests.Any(r=>Request.Active(r.Run.State)));
            }
        }
    }

    private void Render()
    {
        if (_inbox == null || Content != _home) return;
        _rows.Children.Clear();
        _search.IsVisible=_refresh.IsVisible=_rosterReady;
        if (!_rosterReady)
        {
            // No roster yet is not an empty roster or a capability decision.
            _filters.IsVisible=_startRoom.IsVisible=_notice.IsVisible=false;
            _rows.Children.Add(_rosterPanel);
            return;
        }
        ShowFilters();
        if (_ordersOnly) { RenderOrders(); return; }
        var unseen=_requests.Where(_inbox.Drafts.Unseen).ToLookup(r=>r.Entry.Id);
        foreach (var entry in _entries.OrderByDescending(e=>_inbox.Drafts.Pinned(e.Id)))
        {
            var state = _inbox.Open(entry);
            var preview = _inbox.Preview(entry.Id);

            var draft = state.HasDraft;
            if (_draftsOnly && !draft) continue;
            bool pinned=_inbox.Drafts.Pinned(entry.Id);
            var summary=state.Pdf?.Name ?? (string.IsNullOrWhiteSpace(state.Draft) ? state.Quote?.Body : state.Draft);
            var body = draft ? (state.Pending != null ? "Sem confirmação · " : "Rascunho · ")+summary :
                state.Last != null && state.Last.Sequence >= preview.Sequence ? state.Last.Body : preview.Body ?? entry.Participants;
            if (!Matches(entry.Title+" "+entry.Participants+" "+body,_search.Text ?? "")) continue;
            var count = state.Seen>0 ? Math.Max(0,preview.Sequence-state.Seen) : 0;
            var newer=count>0;
            var title=Label(entry.Title,17,bold:true);
            var time=Label(When(preview.At),13,newer ? Accent : Muted,newer);
            var snippet=Label(SharedConversation.Excerpt(body),15,draft || newer ? Accent : Muted);
            var badge = new Border {Name="NewCount",Background=Accent,CornerRadius=new(11),
                MinWidth=22,Padding=new(6,2),IsVisible=newer,
                Child=Label(count>99 ? "99+" : count.ToString(),12,Brushes.White,true)};
            var head=pinned ? Row("Auto,*,Auto",Glyph(PinPath,Accent,14),title,time) : Row("*,Auto",title,time);
            var lines = new StackPanel { Spacing=4,Children={head,Row("*,Auto",snippet,badge)} };
            var updates = newer ? count==1 ? "Uma nova mensagem. " : count+" novas mensagens. " : "";
            if (unseen[entry.Id].FirstOrDefault() is {} fresh)
            {
                var total=unseen[entry.Id].Count();
                var notice=total>1 ? "Pedidos atualizados" :
                    fresh.Run.State is "completed" or "succeeded" ? Request.Status(fresh.Run.State) :
                    "Pedido "+Request.Status(fresh.Run.State).ToLowerInvariant();
                var update=Label(notice,13,total==1 && fresh.Run.State=="failed" ? Error : Accent,true);
                update.Name="OrderNotice";
                lines.Children.Add(update);
                updates+=total>1 ? $"{total} pedidos atualizados. " : notice+". ";
            }
            var open = ActionButton("Conversation",entry.Title+". "+(pinned ? "Fixada. " : "")+updates+snippet.Text);
            open.HorizontalAlignment=HorizontalAlignment.Stretch;
            open.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            open.Padding=new(18,14);
            open.Content=Row("Auto,*",Avatar(entry.Title), lines);
            open.Click += (_,_) => OpenRoom(entry);
            _rows.Children.Add(open);
        }
        if (_rows.Children.Count==0)
        {
            var text=_entries.Count==0 ? "As conversas em que você participar aparecerão aqui." :
                _draftsOnly ? "Nenhum rascunho encontrado." : "Nenhuma conversa encontrada.";
            var empty=Label(text,16,Muted,wrap:true);
            empty.Margin=new(20,30);
            _rows.Children.Add(empty);
            if(_entries.Count==0 && !_startRoom.IsVisible && !_draftsOnly && string.IsNullOrWhiteSpace(_search.Text))
                empty.Text="Sem conversas por enquanto. Você pode planejar seu trabalho neste aparelho.";
            if(_entries.Count==0 && !_draftsOnly && string.IsNullOrWhiteSpace(_search.Text) && _startRoom.IsVisible)
            {
                var resume=_inbox.Drafts.OrganizationName!=null && _inbox.Drafts.PendingRoom==null && CreationFor(_inbox)!=null;
                var start=ActionButton("EmptyNewRoom",_inbox.Drafts.PendingRoom!=null?"Retomar criação":resume?"Retomar organização":_inbox.OffersCreation?"Nova conversa":"Criar organização",true);
                start.Margin=new(20,0);
                start.MinHeight=48;
                start.Click+=async (_,_)=>await NewRoomAsync(resume);
                _rows.Children.Add(start);
            }
            if(_entries.Count==0 && !_draftsOnly && string.IsNullOrWhiteSpace(_search.Text))
            {
                var personal=SoloPlan(false);
                personal.Margin=new(20,8);
                _rows.Children.Add(personal);
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed=true;
        StopViewport();
        CloseCreation();
        StopSummaries();
        _timer.Stop();
        _thread?.Checkpoint();
        _thread?.Dispose();
        _end.Cancel();
        _identity?.Dispose();
        _startRoom.IsVisible=false;
        _requests=[];
        _draftsOnly=_ordersOnly=false;
        _search.PlaceholderText="Buscar conversas e pessoas";
        AutomationProperties.SetName(_search,_search.PlaceholderText);
        _rows.Children.Clear();
        Content=null;
        _end.Dispose();
    }
}
